#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Kor.Operations.App.Options;
using Kor.Operations.App.Views;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Kor.Operations.Services;
using Xunit;
using Vm = Kor.Operations.Financials.ProjectFinancialDetailWindow.ProjectFinancialDetailVm;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Codex second review of 21 Dec, round 3 (row 10464, worker fin-r3j): the Overview, Clients, Forecast, project detail and
/// Collections figures and labels that read wrong. COMPARES: view-model figures and sentences on fixed rows, and what a
/// failed load leaves behind (a Deltek source that does not exist, so nothing live is read). DOES NOT COMPARE: the windows'
/// XAML as drawn, the Deltek reads, or the exports written inside FinancialsWindow's click handler (read in code). A
/// same-class fault it would NOT catch: a label in XAML that binds the right figure under the wrong words.
/// </summary>
public sealed class FinancialsR3OverviewTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    internal static FinancialsViewModel NewVm(out DeltekOdbcOptions odbc)
    {
        odbc = new DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn", Catalog = "NoSuchCatalog" };
        var fin = new FinancialsOptions();
        var svc = new FinancialsService(odbc, fin);
        // No trend database, by connection text that cannot be parsed and not by a server that does not answer: that SqlException
        // counts in the app's one static circuit breaker (RetryPolicy.Pipeline), which then refuses the SQL of whatever test class runs
        // next (22 Dec, row 10464: WorkloadMeetingStoreGuardTests and SqlTransmittalsStoreTests, 9 failures in the full run).
        var store = new SqlFinancialPortfolioSnapshotStore("not a connection string");
        return new FinancialsViewModel(svc, store,
            new ExecutiveSummaryViewModel(new ExecutiveSummaryService(svc, store, new ExecutiveSummaryDeltekLoader(odbc, fin))),
            new PartnerFinancialsViewModel(new BilledFinancialsService(odbc, fin), fin), odbc, fin);
    }

    private static void Set(object o, string property, object? value) => o.GetType().GetProperty(property, Any)!.SetValue(o, value);
    private static object? Call(object o, string method, params object?[] args) => o.GetType().GetMethod(method, Any)!.Invoke(o, args);
    private static string Text(object o, string property)
        => Assert.IsType<string>((o.GetType().GetProperty(property, Any) ?? throw new Xunit.Sdk.XunitException("no " + property)).GetValue(o));

    private static FinancialsProjectRow Critical(string wbs1, string org, double fee = 100) => new()
    {
        Wbs1 = wbs1, Org = org, Fee = fee, EngBudget = 100, EngHrs = 100,
    };

    [Fact]
    public void D08_RiskExposure_AddsUsdJobsAtTheUsdToCadRate()
    {
        var vm = NewVm(out _);
        Set(vm, "LastSnapshot", new FinancialsSnapshot { UsdToCadRate = 1.36 });
        vm.UtilizationRows.Add(UtilizationRow.FromProject(Critical("1", "CAD")));
        vm.UtilizationRows.Add(UtilizationRow.FromProject(Critical("2", "USA")));
        Call(vm, "RecalcPortfolio");
        Assert.Equal(2, vm.PortfolioCriticalCount);
        Assert.Equal(236, vm.PortfolioRiskExposureFee, 6);
    }

    [Fact]
    public void Clients_Headline_CountsClientsWithProjects_AndBilledIncludesUnposted()
    {
        var vm = NewVm(out _);
        vm.ClientRows.Add(new ClientRollupRow { ClientId = "A", ClientName = "A", ProjectCount = 2, LifetimeBilled = 100, LifetimeUnpostedBilled = 20 });
        vm.ClientRows.Add(new ClientRollupRow { ClientId = "B", ClientName = "B", ProjectCount = 1, LifetimeBilled = 50 });
        vm.ClientRows.Add(new ClientRollupRow { ClientId = "C", ClientName = "C", ProjectCount = 0, Outstanding = 500 });
        Assert.Equal(170, vm.ClientsLifetimeBilled, 6);
        Assert.Equal(2, vm.ClientsTotalCount);
        Assert.Equal(0.5, vm.ClientsRepeatPercent, 6);
        Assert.StartsWith("2 clients", vm.ClientCountDisplay, StringComparison.Ordinal);
    }

    [Fact]
    public void Forecast_TilesNameTheMonthsTheyCover()
    {
        var vm = NewVm(out _);
        var history = Enumerable.Range(0, 24).Select(i => new RevenueMonthRow { MonthStart = new DateTime(2024, 10, 1).AddMonths(i), Revenue = 100, IsActual = true }).ToList();
        Call(vm, "RecomputeForecast", history, Array.Empty<FinancialsProjectRow>(), 1.36, true);
        // Posted through September 2026: the next three are October to December, whatever today is.
        Assert.Equal("Oct 2026 to Dec 2026", Text(vm, "ForecastNext3Span"));
        Assert.Equal("Oct 2026 to Sep 2027", Text(vm, "ForecastNext12Span"));
    }

    [Fact]
    public void AiContext_SaysWhichJobs_WhichBilling_AndWhichCurrency()
    {
        var vm = NewVm(out _);
        var usa = Critical("90001", "USA", 1_000);
        vm.Rows.Add(usa);
        vm.SelectedProject = usa;
        Set(vm, "Headline", new FinancialsHeadlineKpis { TotalFees = 100, TotalFeeBilled = 40, TotalUnpostedFeeBilled = 20, PercentFeeUnbilled = 0.4 });
        var ai = (IAiContextProvider)vm;
        var text = ai.BuildContext();
        Assert.DoesNotContain("unbilled posted", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Active Portfolio:", text, StringComparison.Ordinal);
        Assert.Contains("Hot list: the Deltek hot list only", text, StringComparison.Ordinal);       // the default scope is the hot list
        Assert.Contains("Fee: $1,360 CAD", text, StringComparison.Ordinal);
        Assert.Contains("Fee: $1,360 CAD", ai.BuildLocalContext(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task R4c_AFailedRecalculate_PutsTheOldRatesBack()
    {
        var vm = NewVm(out var odbc);
        vm.TargetBilling = 250;
        odbc.TargetBillingRate = 250;                       // what the Recalculate button does before the load
        odbc.UseTargetRateBudget = false;
        await vm.RefreshAsync(forceRefresh: true, CancellationToken.None);
        Assert.NotEqual("", vm.ErrorMessage);               // the load failed
        Assert.Equal(185, odbc.TargetBillingRate);          // project detail reads this one
        Assert.True(odbc.UseTargetRateBudget);
        Assert.Equal(250, vm.TargetBilling);                // the typed rate stays in the box
    }

    [Fact]
    public async Task R3a_AfterAFailedFirstLoad_TheScopeIsTheOnePicked()
    {
        var vm = NewVm(out _);
        vm.ShowWatchlistOnly = false;
        await vm.RefreshAsync(forceRefresh: true, CancellationToken.None);
        Assert.Equal(PortfolioSnapshotScope.AllActive, vm.ShownScopeKey);
        Assert.Equal("All Active", vm.ShownScopeLabel);
    }

    [Fact]
    public void R6f_TheInCollections90PlusFigure_IsUnknownWhenTheSplitIs()
    {
        var vm = NewVm(out _);
        Set(vm, "ClientsCollectionsSplitUnknownReason", "the lookup failed");
        Assert.Equal("unknown", Text(vm, "ClientsOutstanding90PlusInCollectionsDisplay"));
    }

    // ---- D07: a job with no hours budget ----

    [Theory]
    [InlineData(20, 0)]     // read "Watch, engineering hours running low (-20 left)"
    [InlineData(0, 20)]     // read green "On track"
    [InlineData(0, 0)]
    public void D07_NoBudget_IsItsOwnLabel_WithNoColour_AndIsNotCounted(double eng, double draft)
    {
        var p = new FinancialsProjectRow { EngHrs = eng, DraftHrs = draft };
        var dc = DeliveryConfidenceCalculator.Compute(p);
        Assert.Equal("No budget", dc.Status);
        Assert.Equal("", dc.ColorName);
        var row = UtilizationRow.FromProject(p);
        Assert.Equal("No budget", row.RiskStatus);
        Assert.Equal("", row.RiskColorName);
        Assert.Equal("No budget", DraftUtilizationRow.FromProject(p).RiskStatus);

        var rated = UtilizationRow.FromProject(new FinancialsProjectRow { Fee = 100, FeeBilled = 50, EngBudget = 100, EngHrs = 40 });
        var counts = PortfolioHealthCounts.From(new[] { row, rated });
        Assert.Equal((1, 0, 0, 1), (counts.Healthy, counts.Watch, counts.Critical, counts.Total));

        var vm = NewVm(out _);
        vm.UtilizationRows.Add(row);
        vm.UtilizationRows.Add(rated);
        Call(vm, "RecalcPortfolio");
        Assert.Equal(1, vm.PortfolioHighConfidenceCount);
        Assert.Equal(1.0, vm.PortfolioHighConfidencePct, 6);
        Assert.Equal(0, vm.PortfolioWatchCount);
        Assert.Contains("1 with no budget", Text(vm, "PortfolioNoBudgetNote"), StringComparison.Ordinal);
    }

    [Fact]
    public void D07_PmTools_NoBudget_IsLeftOutOfTheCountsAndTheOverBudgetJobs()
    {
        var vm = new PmToolsViewModel(new FinancialsService(new DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn" }, new FinancialsOptions()));
        vm.ProjectRows.Add(PmProjectRow.FromProject(new FinancialsProjectRow { Wbs1 = "1", EngHrs = 20 }, 1.36));
        vm.ProjectRows.Add(PmProjectRow.FromProject(new FinancialsProjectRow { Wbs1 = "2", Fee = 100, FeeBilled = 50, EngBudget = 100, EngHrs = 40 }, 1.36));
        Call(vm, "RecalcKpis");
        Assert.Equal(1.0, vm.PortfolioHighConfidencePct, 6);
        Assert.Equal(0, vm.PortfolioWatchCount);
        Assert.Equal(0, vm.OverEngBudgetCount);
        Assert.Contains("1 with no budget", Text(vm, "PortfolioNoBudgetNote"), StringComparison.Ordinal);
        Assert.False(vm.ProjectRows[0].IsEngOverBudget);
    }

    /// <summary>Third review, class K8: a credit not yet posted, in the text PM Tools gives Ask, read "+$-20 unposted".</summary>
    [Theory]
    [InlineData(-20, "(-$20 unposted)")]
    [InlineData(20, "(+$20 unposted)")]
    public void PmTools_AskText_WritesAPendingCreditWithOneSign(double pending, string said)
    {
        var vm = new PmToolsViewModel(new FinancialsService(new DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn" }, new FinancialsOptions()));
        vm.ProjectRows.Add(PmProjectRow.FromProject(new FinancialsProjectRow { Wbs1 = "1", Org = "CAD", Fee = 100, FeeBilled = 50, UnpostedFeeBilled = pending }, 1.36));
        var text = ((IAiContextProvider)vm).BuildContext();
        Assert.Contains(said, text, StringComparison.Ordinal);
        Assert.DoesNotContain("$-", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Target Rate", "Fee ÷ target rate")]
    [InlineData("Peers (4)", "Similar past jobs")]
    public void PmCapacity_NamesTheMethodThatBuiltTheBudgets(string source, string label)
    {
        var vm = new PmToolsViewModel(new FinancialsService(new DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn" }, new FinancialsOptions()));
        vm.ProjectRows.Add(PmProjectRow.FromProject(new FinancialsProjectRow { Wbs1 = "1", Fee = 100, EngBudget = 100, BudgetSource = source }, 1.36));
        Call(vm, "RecalcKpis");
        Assert.Equal(label, Text(vm, "BudgetMethodLabel"));
    }

    [Fact]
    public void D07_Detail_NoBudget_IsNotOverBudget_AndSaysWhy()
    {
        var vm = new Vm(new FinancialsProjectRow { EngHrs = 20 });
        Assert.Equal("No budget", vm.DeliveryConfidence);
        Assert.Equal(Visibility.Collapsed, vm.OverBudgetVisibility);
        Assert.Contains("no hours budget", vm.DeliveryConfidenceSummary, StringComparison.OrdinalIgnoreCase);
    }

    // ---- Project detail ----

    [Fact]
    public void R10a_APhaseRow_CarriesEveryTaskItsHoursCameFrom()
    {
        var pr = new List<(string Wbs2, string Wbs3, string ChargeType, string RevMethod, double Fee, string Name)>
        {
            ("1.PD", "", "", "", 1_000, "Phase"), ("1.PD", "01", "", "", 0, "Task"), ("1.PD", "02", "", "", 0, "Hourly task"),
        };
        var rev = new Dictionary<(string, string), double> { [("1.PD", "02")] = 500 };
        var hrs = new Dictionary<(string, string), double> { [("1.PD", "")] = 3, [("1.PD", "01")] = 10, [("1.PD", "02")] = 4 };
        var phase = ProjectFinancialDetailWindow.ClassifyFeeElements(pr, rev, hrs, 185).Initial.Single();
        Assert.Equal(13, phase.Hours);
        var keys = Assert.IsAssignableFrom<IReadOnlyList<string>>((typeof(FeeBreakdownRow).GetProperty("Wbs3Keys")
            ?? throw new Xunit.Sdk.XunitException("the row holds one WBS3, so it opens on 3 of its 13 hours")).GetValue(phase));
        Assert.Equal(phase.Hours, keys.Sum(k => hrs[("1.PD", k)]));
    }

    [Theory]
    [InlineData(60, 50, false)]  // 10 points ahead: the badge says nothing, and neither does this flag
    [InlineData(70, 50, true)]
    public void R11b_BurnRisk_ShowsOnlyWhenTheDeliveryBadgeDoes(double hoursPct, double billedPct, bool shown)
    {
        var vm = new Vm(new FinancialsProjectRow { Fee = 100, FeeBilled = billedPct, EngBudget = 100, EngHrs = hoursPct });
        Assert.Equal(shown ? Visibility.Visible : Visibility.Collapsed, vm.BurnRiskVisibility);
        Assert.Equal(shown, vm.RiskDrivers.Count > 0);
    }

    [Fact]
    public void R11a_AUsaPhase_IsHeldAgainstTheCadTarget_InCad()
    {
        // Finding 7: the window reads a USA job's fees in CAD, so USD 150/h is CAD 204/h, above the 185 target.
        Assert.False(new FeeBreakdownRow { Fee = 1_500 * 1.36, Hours = 10, TargetRate = 185 }.IsBelowTarget);
        Assert.True(new FeeBreakdownRow { Fee = 1_500, Hours = 10, TargetRate = 185 }.IsBelowTarget);
    }

    [Fact]
    public void R10ef_ACredit_AndNegativeHours_AreShown()
    {
        var row = new FeeBreakdownRow { Fee = -50, Hours = -2 };
        Assert.Contains("50", row.DisplayAmount, StringComparison.Ordinal);
        Assert.Contains("2.0", row.DisplayHours, StringComparison.Ordinal);
        Assert.Equal(Visibility.Visible, row.HasHoursVisibility);
        Assert.Equal("", new FeeBreakdownRow().DisplayHours);
    }

    [Fact]
    public void R10g_HourlyCreditsLeftOutOfTheTotal_AreSaid()
    {
        var m = typeof(ProjectFinancialDetailWindow).GetMethod("HourlyLeftOutNote", Any)
            ?? throw new Xunit.Sdk.XunitException("a total of $1,000 over $1,000 and $-50 with nothing said");
        Assert.Contains("-50", (string)m.Invoke(null, new object[] { -50.0, 0.0 })!, StringComparison.Ordinal);
        Assert.Equal("", (string)m.Invoke(null, new object[] { 200.0, 200.0 })!);
    }

    // ---- Collections ----

    private static CollectionsClient Client(Func<string, (HttpStatusCode, string)> answer)
        => new(new McpServerOptions { ServiceUrl = "http://mcp.test", Username = "u", Password = "p" }, new HttpClient(new Handler(answer)));

    [Fact]
    public async Task R2ba_AFailedFilter_PutsTheTickBackToTheListShown()
    {
        var fail = false;
        var vm = new CollectionsViewModel(Client(_ => fail ? (HttpStatusCode.InternalServerError, "boom") : (HttpStatusCode.OK, "[]")), null!);
        await (Task)Call(vm, "RefreshAsync", CancellationToken.None)!;
        Assert.StartsWith("Collections  All", vm.Header, StringComparison.Ordinal);
        fail = true;
        typeof(CollectionsViewModel).GetField("_activeOnly", Any)!.SetValue(vm, true);   // the tick, without its own load
        await (Task)Call(vm, "RefreshAsync", CancellationToken.None)!;
        Assert.NotNull(vm.ErrorMessage);
        Assert.False(vm.ActiveOnly);
        Assert.StartsWith("Collections  All", vm.Header, StringComparison.Ordinal);
    }

    [Fact]
    public async Task S5_AClientWhoseNameCannotBeRead_ShowsItsId_NotLoadingForever()
    {
        var vm = new CollectionsCaseViewModel(Client(_ => (HttpStatusCode.OK, "[]")), null!);   // null lookup: the read fails
        vm.Initialize("CL00439", null, null);
        Assert.Contains("loading", vm.ClientDisplay, StringComparison.Ordinal);
        await vm.LoadAsync();
        Assert.Contains("CL00439", vm.ClientDisplay, StringComparison.Ordinal);
        Assert.DoesNotContain("loading", vm.ClientDisplay + vm.WindowTitle, StringComparison.Ordinal);
    }

    private sealed class Handler(Func<string, (HttpStatusCode, string)> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var (status, body) = answer(request.RequestUri!.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
