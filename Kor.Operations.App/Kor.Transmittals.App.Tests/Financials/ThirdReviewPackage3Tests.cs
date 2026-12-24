#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Kor.Operations.App.Options;
using Kor.Operations.App.Tests.PMTools;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Kor.Operations.Services;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;
using Page = Kor.Operations.Financials.ProjectFinancialDetailWindow;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// The rows of the third Codex review (23 Dec 2026) in package 3: the Overview, Clients, Forecast and the job page. Each test names its
/// row; the overlapping loads are in ClassChecks/OneLoadOneSelectionTests, the hours dated ahead in ClassChecks/OneClockInSqlTests.
/// COMPARES: the figure or the words of each row on built inputs, through the code the screen uses; the store's SQL on LocalDB.
/// DOES NOT COMPARE: the two timesheet drill queries as Deltek runs them (their text is read), nor anything drawn.
/// A same-class fault it would NOT catch: a new receivables tooltip that is not in ArWording.
/// </summary>
public sealed class ThirdReviewPackage3Tests(ITestOutputHelper output)
{
    private static readonly DateTime Today = new(2026, 12, 23);

    private static string Src(params string[] parts) => File.ReadAllText(Path.Combine(new[] { XamlStaticResourceOrderTests.GetRepoRoot() }.Concat(parts).ToArray())).ReplaceLineEndings("\n");
    private static string Def(string key) { Assert.True(FinancialMetricDefinitions.TryGet(key, out var d)); return d!.Description; }

    private static (ClientProjectRow, string, string, double) Job(string wbs1, string client, double fee = 0, double billed = 0, DateTime? invoiced = null)
        => (new ClientProjectRow { Wbs1 = wbs1, Name = wbs1, Fee = fee, FeeBilled = billed, FirstInvoiceDate = invoiced }, client, "Client " + client, 1.0);
    private static ArInvoiceOutstandingRow Open(string wbs1, string invoice, string client, double balance, DateTime? issued, DateTime? due = null)
        => new(wbs1, "", "", invoice, client, "Client " + client, issued, due, (due ?? issued) is DateTime d ? (int)(Today - d).TotalDays : 0, balance);

    // ── Clients ──
    [Fact]
    public void AClientWhoseItemsNetToZero_IsListed()   // D12, 2-14, 2-35f
    {
        var (rows, left) = FinancialsService.RollUpClientsCounted(
            new[]
            {
                Job("1", "AR"), Job("2", "CREDITED", invoiced: Today.AddYears(-1)), Job("3", "TWOJOBS", billed: 100), Job("4", "TWOJOBS", billed: -100), Job("5", "NOTHING"),
            },
            new[] { Open("1", "a", "AR", 100, Today.AddDays(-10)), Open("1", "b", "AR", -100, Today.AddDays(-10)) }, null, Today);
        Assert.Equal(new[] { "AR", "CREDITED", "TWOJOBS" }, rows.Select(r => r.ClientId).OrderBy(x => x, StringComparer.Ordinal));
        Assert.Equal(new ClientsLeftOut(1, 1, 0), left);
        Assert.All(rows, r => Assert.Equal((0.0, 0.0), (r.LifetimeBilled, r.Outstanding)));   // no dollar moves
    }

    [Fact]
    public void AnInvoiceWithNoDate_IsCountedAsOfUnknownAge()   // 2-13
    {
        var rows = FinancialsService.RollUpClients(new[] { Job("1", "A") },
            new[] { Open("1", "a", "A", 250, null), Open("1", "b", "", 50, null), Open("1", "c", "A", 100, Today.AddDays(-200)), Open("1", "d", "B", 70, null) }, null, Today);
        var (a, b) = (rows.Single(r => r.ClientId == "A"), rows.Single(r => r.ClientId == "B"));
        Assert.Equal((2, 300.0, 100.0), (a.UndatedOpenInvoiceCount, a.UndatedOpenAr, a.Outstanding90Plus));
        Assert.Equal((1, 70.0), (b.UndatedOpenInvoiceCount, b.UndatedOpenAr));
        var vm = FinancialsR3OverviewTests.NewVm(out _);
        Assert.Equal(Visibility.Collapsed, vm.ClientsUndatedArNoteVisibility);
        foreach (var r in rows) vm.ClientRows.Add(r);
        Assert.StartsWith($"3 open invoices ({370:C0}) have no due date and no invoice date", vm.ClientsUndatedArNote, StringComparison.Ordinal);
        Assert.Contains(vm.ClientsUndatedArNote, ((IAiContextProvider)vm).BuildContext(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheAgeWords_SayTheRule_AndEveryReceivablesTipCarriesTheAssumption()   // 2-13, 2-35d
    {
        foreach (var aged in new[] { ArWording.AgedTip, ArWording.Aged90ColumnTip, ArWording.AtRiskClientsTip, ArWording.ArRiskBadgeTip })
            Assert.Contains("from the invoice's due date, or from its invoice date when it has no due date", aged, StringComparison.Ordinal);
        foreach (var tip in new[] { ArWording.HeadlineTip, ArWording.ClientColumnTip, ArWording.ClientTip, ArWording.AgedTip, ArWording.ProjectColumnTip, ArWording.Aged90ColumnTip, ArWording.AtRiskClientsTip, ArWording.ArRiskBadgeTip })
        {
            Assert.EndsWith(FinancialCaveats.AssumeLedgerOnlyInvoicesNotOwed + " " + FinancialCaveats.ArIncludesGstShort, tip, StringComparison.Ordinal);
            Assert.DoesNotContain("no open invoice in Deltek has a due date", tip, StringComparison.Ordinal);
        }
        var xaml = Src("Kor.Operations.App", "Financials", "FinancialsWindow.xaml");
        Assert.DoesNotContain("since invoiced", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("no open invoice in Deltek has a due date", xaml, StringComparison.Ordinal);
        var vm = FinancialsR3OverviewTests.NewVm(out _);
        var ai = (IAiContextProvider)vm;
        Assert.Contains(ArWording.Basis.Trim(), ai.BuildContext(), StringComparison.Ordinal);
        typeof(FinancialsViewModel).GetField("_selectedClient", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(vm, new ClientRollupRow { ClientName = "A" });
        Assert.Contains(ArWording.Basis.Trim(), ai.BuildLocalContext(), StringComparison.Ordinal);
    }

    [Fact]
    public void AClientWithNoActivityDate_IsCold_AndTheHelpSaysItIsAnAssumption()   // 2-37
    {
        Assert.True(new ClientRollupRow { LifetimeBilled = 10 }.IsCold);
        Assert.EndsWith(FinancialCaveats.NoActivityDateIsCold, ClientRollupRow.ColdRule, StringComparison.Ordinal);
    }

    // ── the job page ──
    private static readonly Dictionary<(string, string), double> None = new();

    [Theory]
    [InlineData(100, 80, 20)]
    [InlineData(60, 80, -20)]
    public void AHeaderAboveItsTasks_ShowsTheRest(double header, double task, double rest)   // D86
    {
        var c = Page.ClassifyFeeElements(new[] { ("X.1", "", "", "", header, "Extra"), ("X.1", "01", "", "", task, "Task") }, None, new Dictionary<(string, string), double> { [("X.1", "")] = 3 }, 185);
        Assert.Equal(header, c.FixedExtras.Sum(r => r.Fee));
        var line = c.FixedExtras.Single(r => r.Wbs3.Length == 0);
        Assert.Equal((rest, 3.0), (line.Fee, line.Hours));
        Assert.EndsWith("(the phase's fee, less its tasks' fees)", line.Name, StringComparison.Ordinal);
        Assert.Empty(c.Absorbed);   // the header's own hours are on its line, once
    }

    [Fact]
    public void AHeaderThatIsItsTasks_HasNoExtraLine()   // D86
        => Assert.Equal(80, Assert.Single(Page.ClassifyFeeElements(new[] { ("X.1", "", "", "", 80.0, "Extra"), ("X.1", "01", "", "", 80.0, "Task") }, None, None, 185).FixedExtras).Fee);

    [Fact]
    public void TheJobPage_UsesTheRateOfItsRow()   // D87
    {
        Assert.Equal(185, Page.TargetRateFor(185, 250));
        Assert.Equal(250, Page.TargetRateFor(0, 250));     // a row built by hand carries none
        Assert.Equal(AnalyticsThresholds.DefaultTargetBillingRate, Page.TargetRateFor(0, 0));
        Assert.Contains("TargetRateFor(_rowTargetRate, options.TargetBillingRate)", Src("Kor.Operations.App", "Financials", "ProjectFinancialDetailWindow.xaml.cs"), StringComparison.Ordinal);
        Assert.Contains("TargetBillingRate = rates.Target,", Src("Kor.Operations.App", "Financials", "FinancialsService.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void ACategoryWithALeadingSpace_DrillsToItsEntries()   // D89
    {
        var page = Src("Kor.Operations.App", "Financials", "ProjectFinancialDetailWindow.xaml.cs");
        var raw = Regex.Matches(page, @"(?<!LTRIM\(RTRIM\()COALESCE\((?:tk\.)?Category,''\)").Count;
        Assert.True(raw == 0, $"{raw} uses of the category as Deltek stores it, beside a list that shows it trimmed");
        Assert.Equal(4, Regex.Matches(page, @"LTRIM\(RTRIM\(COALESCE\((?:tk\.)?Category,''\)\)\)").Count);   // both selects, the group, the match
    }

    [Fact]
    public void NullAndBlankTaskKeys_AddTheirHours()   // 2-17
    {
        var hours = new Dictionary<(string, string), double>();
        Page.AddTo(hours, "1.PD", "", 4);
        Page.AddTo(hours, "1.PD ", null, 5);
        Assert.Equal(9, Assert.Single(hours).Value);
        Assert.DoesNotMatch(@"(?:hrsLookup|revLookup)\[\(wbs2, wbs3\)\] =", Src("Kor.Operations.App", "Financials", "ProjectFinancialDetailWindow.xaml.cs"));
    }

    [Theory]
    [InlineData(-500, Visibility.Visible)]
    [InlineData(500, Visibility.Visible)]
    [InlineData(0, Visibility.Collapsed)]
    public void ASupplierCredit_IsShown(double cost, Visibility shown)   // 2-17
        => Assert.Equal(shown, new Page.ProjectFinancialDetailVm(new FinancialsProjectRow { SubconsultantCost = cost }).SubconsultantCostVisibility);

    [Fact]
    public void TheClosedLine_NamesEveryPartOfItsTotal_AndASmallDifferenceIsNamed()   // 2-17
    {
        Assert.Equal("Fixed: $1,000  +  Hourly: $200 (3.0 hrs)  +  Billed past the fee: $50", Page.CollapsedSummary(1000, 200, 3, 50));
        Assert.Equal("Fixed: $1,000", Page.CollapsedSummary(1000, 0, 0, 0));
        Assert.Equal("  (Overview: $1,001)", Page.OverviewDiffersNote(1000, 1000.8));
        Assert.Equal("", Page.OverviewDiffersNote(1000, 1000.3));
    }

    [Fact]
    public void AnAllowanceThatCouldNotBeRead_SaysSo_OnTheJobPageOnly()   // 2-18
    {
        Assert.Equal("could not be read", new Page.ProjectFinancialDetailVm(new FinancialsProjectRow()).InspectionsIncludedText);
        Assert.Equal("n/a", Kor.Operations.PMTools.InspectionAllowanceRules.IncludedText(null));
    }

    // ── rates and periods ──
    [Fact]
    public void ADecimalComma_RejectsTheYearItBroke_AndNoOther()   // D90
    {
        var table = OrgFx.ParseUsdToCadRateTable("2024:1.3698,2025:1,36,2026:1.39", out var rejected);
        Assert.Equal(new[] { 2024, 2026 }, table.Keys.OrderBy(y => y));
        Assert.Equal(new[] { "2025:1", "36" }, rejected);
        Assert.Equal(2, OrgFx.ParseUsdToCadRateTable("2025:1;2026:1.39", out var none).Count);   // a rate of 1 that was meant
        Assert.Empty(none);
        var said = FinancialsViewModel.FxConfigProblems(new FinancialsOptions { UsdToCadRateByYear = "2025:1,36" });
        Assert.Contains("\"2025:1\", \"36\" could not be read", said, StringComparison.Ordinal);
        Assert.Contains("takes the rate named in the US dollar rate note", said, StringComparison.Ordinal);
    }

    [Fact]
    public void PeriodZero_IsNotOneOfTheTwelveMonths()   // D93
    {
        var rows = Enumerable.Range(1, 12).Select(m => new ImpactLedgerRow(202500 + m, "CAD", 100, 0, 0)).Prepend(new ImpactLedgerRow(0, "CAD", 5_000, 0, 0)).ToList();
        var fx = FxRates.FixedForTests(1.36);
        Assert.All(ImpactHistory.Build(rows.Take(12), fx, 1_000, 202512), m => Assert.False(m.DsoKnown));   // eleven months and the opening line
        var last = ImpactHistory.Build(rows, fx, 1_000, 202512)[^1];
        Assert.True(last.DsoKnown);
        Assert.Equal(1_000 / 1_200.0 * 365.0, last.Dso, 6);
    }

    [Fact]
    public void APeriodThatNamesNoYear_IsSaidOnTheForecast()   // 2-3
    {
        var fx = FxRates.FixedForTests(1.36);
        var byPeriod = FinancialsService.ClientRevenueByPeriod(new[] { ("2025xx", "31000-01", "USA", 100.0), ("202501", "31000-01", "USA", 100.0), ("0", "31000-01", "USA", 1.0) }, fx);
        Assert.Equal(3, byPeriod.Count);
        var note = FinancialsService.RevenueHistoryNote(true, new Dictionary<string, double>(), null, fx.PeriodsNotReadNote());   // the calendar placed it
        Assert.Contains("1 amount(s) are in a period that cannot be read as a year (\"2025xx\"): each is converted at this year's rate", note, StringComparison.Ordinal);
        Assert.Null(FinancialsService.RevenueHistoryNote(true, new Dictionary<string, double>(), null, FxRates.FixedForTests(1.36).PeriodsNotReadNote()));
        Assert.Contains("RevenueHistoryNote(calendarRead, unmapped, fallbackEndUsed, fx.PeriodsNotReadNote())", Src("Kor.Operations.App", "Financials", "FinancialsService.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void AnEmptyScope_CarriesTheRatesItUsed()   // 2-1: the empty branch of the load reads Deltek, so its text is read
    {
        var service = Src("Kor.Operations.App", "Financials", "FinancialsService.cs");
        var from = service.IndexOf("RevenueHistoryNote = emptyHistoryTask.Result.Note,", StringComparison.Ordinal);
        var empty = service[from..service.IndexOf("};", from, StringComparison.Ordinal)];
        Assert.Contains("UsdToCadRate = usdToCad,", empty, StringComparison.Ordinal);
        Assert.Contains("Fx = fx,", empty, StringComparison.Ordinal);
    }

    // ── hours and words ──
    [Fact]
    public void ABudgetIsOneTest_AndATinyNegativeReadsZeroPercent()   // 2-9
    {
        static string Eng(double budget, double hours) => UtilizationRow.FromProject(new FinancialsProjectRow { EngBudget = budget, EngHrs = hours }).PercentEngUsedText;
        static string Draft(double budget, double hours) => DraftUtilizationRow.FromProject(new FinancialsProjectRow { DraftBudget = budget, DraftHrs = hours }).PercentDraftUsedText;
        foreach (var text in new Func<double, double, string>[] { Eng, Draft })
        {
            Assert.Equal(0.0.ToString("P1"), text(100, -0.001));
            Assert.Equal(UtilizationRow.NoBudgetDash, text(-100, 10));
            Assert.Equal(0.5.ToString("P1"), text(0.002, 0.001));   // rated, so it has a percent
        }
        Assert.Equal("", UtilizationRow.RiskOf(-100, 10).ColorName);
        Assert.Equal(0.0.ToString("P0"), new FinancialsProjectRow { EngBudget = 100, EngPercent = -0.00001 }.EngPercentText);
    }

    [Fact]
    public void TheWords_SayWhatEachFigureRestsOn()   // D96, 2-35a, 2-6
    {
        var multiplier = Def("ProjectMultiplier");
        Assert.DoesNotContain("reconcile", multiplier, StringComparison.Ordinal);
        Assert.Contains("trailing twelve months", multiplier, StringComparison.Ordinal);
        Assert.Contains("invoices to date over its direct labor to date", multiplier, StringComparison.Ordinal);
        var margin = Def("ProjectMargin");
        Assert.DoesNotContain("actual P&L margin", margin, StringComparison.Ordinal);
        Assert.Contains("overhead is not booked to jobs", margin, StringComparison.Ordinal);
        var xaml = Src("Kor.Operations.App", "Financials", "FinancialsWindow.xaml");
        Assert.Contains("Fee ÷ engineering (checking included) and drafting hours.", xaml, StringComparison.Ordinal);
        Assert.Contains("divided by ALL hours charged to the project", Def("PmTools_BilledPerHours"), StringComparison.Ordinal);
    }

    [Fact]
    public void APendingCredit_IsMarkedAndSaid()   // 2-7
    {
        var row = new FinancialsProjectRow { Wbs1 = "1", Org = "CAD", Fee = 100, FeeBilled = 40, UnpostedFeeBilled = -20 };
        Assert.True(row.HasUnpostedBilling);
        Assert.True(new ClientProjectRow { UnpostedFeeBilled = -20 }.HasUnpostedBilling);
        Assert.True(new ClientRollupRow { LifetimeUnpostedBilled = -20 }.HasUnpostedBilling);
        var headline = FinancialsHeadlineCalculator.Compute(new List<FinancialsProjectRow> { row });
        Assert.True(headline.HasUnpostedBilling);
        var vm = FinancialsR3OverviewTests.NewVm(out _);
        typeof(FinancialsViewModel).GetProperty("Headline")!.SetValue(vm, headline);
        vm.Rows.Add(row);
        vm.SelectedProject = row;
        var ai = (IAiContextProvider)vm;
        Assert.Contains("$40 in posted months, $20 in all, including a credit of $20 issued but not yet posted", ai.BuildContext(), StringComparison.Ordinal);
        Assert.Contains("all-in (-$20 unposted)", ai.BuildContext(), StringComparison.Ordinal);
        Assert.Contains("all-in $20 (20%) including a credit of $20 issued but not yet posted", ai.BuildLocalContext().Replace("20 %", "20%", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void TheTwoBillingRules_AreSaidWhereTheFiguresAre()   // 1-12a, 1-12c, 2-37
    {
        Assert.Contains("labour alone included", FinancialCaveats.PostedMeansAnySummaryRow, StringComparison.Ordinal);
        Assert.Contains(FinancialCaveats.PostedMeansAnySummaryRow, Def("TotalFeeBilled"), StringComparison.Ordinal);
        Assert.EndsWith(FinancialCaveats.PostedMeansAnySummaryRow, ArWording.BilledColumnTip, StringComparison.Ordinal);
        Assert.Contains(FinancialCaveats.NegativeHourlyBillingLeftOut, Def("TotalFees"), StringComparison.Ordinal);
        Assert.EndsWith(FinancialCaveats.NegativeHourlyBillingLeftOut, ArWording.HourlyExtrasTip, StringComparison.Ordinal);
        Assert.Contains("{x:Static fin:ArWording.BilledColumnTip}", Src("Kor.Operations.App", "Financials", "FinancialsWindow.xaml"), StringComparison.Ordinal);
        Assert.Contains("{x:Static fin:ArWording.HourlyExtrasTip}", Src("Kor.Operations.App", "Financials", "ProjectFinancialDetailWindow.xaml"), StringComparison.Ordinal);
        Assert.Contains(FinancialCaveats.HoursAheadNotCounted, Def("HoursSpent"), StringComparison.Ordinal);   // 2-5b
        // The behaviour the words describe has not moved.
        Assert.Contains("HAVING SUM(-l.Amount) > 0", BillingSql.HourlyPerWbs1("Cat"), StringComparison.Ordinal);
        Assert.Contains("SELECT DISTINCT WBS1, Period", BillingSql.BilledPerWbs1("Cat"), StringComparison.Ordinal);
    }

    [Fact]
    public void WeeklySeries_SameLengthOnBothScreens()   // D66b
    {
        var days = Enumerable.Range(0, 13).Select(i => new SqlFinancialPortfolioSnapshotStore.SnapshotRow(new DateTime(2026, 9, 28).AddDays(7 * i), 1, 0, 0, i));
        var weeks = SqlFinancialPortfolioSnapshotStore.LastPerWeek(days);
        Assert.Equal(12, weeks.Count);
        Assert.Equal((1, 12), (weeks[0].TotalProjects, weeks[^1].TotalProjects));   // the newest twelve
        Assert.DoesNotContain("TakeLast(12))", Src("Kor.Operations.App", "Financials", "FinancialsViewModel.cs").Split("PersistSnapshotAndLoadTrendAsync(string scope")[1], StringComparison.Ordinal);
    }

    // ── the store's SQL, on LocalDB ──
    [StandDownFact]
    [Trait("Category", "Integration")]
    public async Task Snapshot_OlderCapture_DoesNotOverwriteNewer()   // D66a, D01
    {
        const string master = @"Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=True;Connect Timeout=30;Pooling=False";
        var canRun = true;
        try { await using var probe = new SqlConnection(master); await probe.OpenAsync(); } catch (SqlException) { canRun = false; }
        StandDown.Unless(canRun, "LocalDB (MSSQLLocalDB) did not open, so the store's SQL was not run.");
        var db = "KorSnapshotTest_" + Guid.NewGuid().ToString("N");
        async Task Exec(string sql) { await using var cn = new SqlConnection(master); await cn.OpenAsync(); await using var cmd = new SqlCommand(sql, cn); await cmd.ExecuteNonQueryAsync(); }
        await Exec($"CREATE DATABASE [{db}];");
        try
        {
            var store = new SqlFinancialPortfolioSnapshotStore(master.Replace("Database=master", "Database=" + db, StringComparison.Ordinal));
            await store.EnsureSchemaAsync();
            var day = DateTime.Today;
            var read = DateTime.UtcNow.AddMinutes(-10);
            async Task<int> After(int total, DateTime? captured)
            {
                await store.TryInsertSnapshotAsync(day, PortfolioSnapshotScope.AllActive, total, 0, 0, total, default, captured);
                return Assert.Single(await store.LoadSnapshotsAsync(day, PortfolioSnapshotScope.AllActive)).TotalProjects;
            }
            Assert.Equal(1, await After(1, read));                       // read at 0 s, saved ten minutes later
            Assert.Equal(2, await After(2, read.AddSeconds(3)));         // read 3 s after it: newer, though the first save's own time is later
            Assert.Equal(2, await After(9, read.AddSeconds(1)));         // read before it, saved after it
            Assert.Equal(3, await After(3, DateTime.UtcNow.AddHours(5))); // a PC whose clock is ahead
            await Task.Delay(20);
            Assert.Equal(4, await After(4, null));                       // does not shut the next one out
        }
        finally { await Exec($"ALTER DATABASE [{db}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{db}];"); }
    }

    // ── what moves on the live screens (read-only) ──
    [LiveFinancialsFact]
    [Trait("Kind", "Report")]
    [Trait("Speed", "Slow")]
    public async Task Live_WhatTheRowsMove()
    {
        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = sp.GetRequiredService<DeltekOdbcOptions>();
        var db = $"[{DeltekCatalogValidator.ResolveCatalog(odbc.Catalog)}].dbo";
        var svc = new FinancialsService(odbc, sp.GetRequiredService<FinancialsOptions>());
        var snap = await svc.GetSnapshotAsync(true, CancellationToken.None, watchlistOnly: false);
        var clients = snap.ClientRollups;
        static bool Zero(double v) => Math.Abs(v) <= AnalyticsThresholds.RoundingDollarFloor;
        var nets = clients.Where(c => Zero(c.LifetimeFee) && Zero(c.LifetimeBilled) && Zero(c.LifetimeUnpostedBilled) && Zero(c.Outstanding) && Zero(c.Outstanding90Plus)).ToList();
        output.WriteLine($"LIVE {DateTime.Now:yyyy-MM-dd HH:mm}; {snap.Rows.Count} active jobs, {clients.Count} clients listed");
        output.WriteLine($"D12: listed now and not before {nets.Count}, of them with a project {nets.Count(c => c.ProjectCount > 0)}, cold {nets.Count(c => c.IsCold)}; Total Clients {clients.Count(c => c.ProjectCount > 0)}; left out now {snap.ClientsLeftOut}");
        output.WriteLine($"2-13: open invoices with no date {clients.Sum(c => c.UndatedOpenInvoiceCount)}, {clients.Sum(c => c.UndatedOpenAr):N2}");
        output.WriteLine($"2-17: active jobs with a supplier credit {snap.Rows.Count(r => r.SubconsultantCost < -AnalyticsThresholds.RoundingDollarFloor)}");
        output.WriteLine($"2-9: jobs with a budget above 0 and under 0.005 h, or below 0: {snap.Rows.Count(r => (r.EngBudget != 0 && r.EngBudget < 0.005) || (r.DraftBudget != 0 && r.DraftBudget < 0.005))}");
        output.WriteLine($"2-3 and D16: {snap.RevenueHistoryNote ?? "no note"}");
        output.WriteLine($"OVERVIEW all active: hours spent {snap.Headline.HoursSpent:N2}, left {snap.Headline.HoursLeft:N2}, over {snap.Headline.HoursOver:N2}, jobs with no budget {snap.Headline.JobsWithNoBudget}");
        using var cn = sp.GetRequiredService<VpOdbcDsnFactory>().Create();
        cn.Open();
        int Print(string title, string sql)
        {
            output.WriteLine("--- " + title);
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = 120;
            cmd.CommandText = sql;
            using var r = cmd.ExecuteReader();
            var n = 0;
            while (r.Read()) { n++; output.WriteLine(string.Join(" | ", Enumerable.Range(0, r.FieldCount).Select(i => Convert.ToString(r.GetValue(i))))); }
            return n;
        }
        var ahead = $"t.TransDate >= DATEADD(day, 1, {JobCostSql.Today(DateTime.Today)}) AND COALESCE(t.LineItemApprovalStatus,'') <> 'R'";
        const string hrs = "COALESCE(t.RegHrs,0) + COALESCE(t.OvtHrs,0) + COALESCE(t.SpecialOvtHrs,0)";
        var master = $"JOIN {db}.PR p ON p.WBS1 = t.WBS1 AND LTRIM(RTRIM(COALESCE(p.WBS2,''))) = '' AND LTRIM(RTRIM(COALESCE(p.WBS3,''))) = ''";
        Print("2-5b: hours dated after today: status | labour code | lines | jobs | hours | charge-out", $"SELECT p.Status, t.LaborCode, COUNT(*), COUNT(DISTINCT t.WBS1), SUM({hrs}), SUM(COALESCE(t.BillExt,0)) FROM {db}.tkDetail t {master} WHERE {ahead} GROUP BY p.Status, t.LaborCode ORDER BY p.Status, t.LaborCode");
        var aheadByJob = new List<(string Job, int Code, double Hours, double ChargeOut)>();
        using (var cmd = cn.CreateCommand())
        {
            cmd.CommandText = $"SELECT t.WBS1, t.LaborCode, SUM({hrs}), SUM(COALESCE(t.BillExt,0)) FROM {db}.tkDetail t WHERE {ahead} GROUP BY t.WBS1, t.LaborCode";
            using var r = cmd.ExecuteReader();
            while (r.Read()) aheadByJob.Add((r.GetString(0).Trim(), Convert.ToInt32(r.GetValue(1)), Convert.ToDouble(r.GetValue(2)), Convert.ToDouble(r.GetValue(3))));
        }
        foreach (var (scope, jobs) in new[] { ("all active", snap.Rows), ("hot list", snap.Rows.Where(x => x.IsOnHotlist).ToList()) })
        {
            var on = aheadByJob.Join(jobs, a => a.Job, j => j.Wbs1, (a, j) => (a, j), StringComparer.OrdinalIgnoreCase).ToList();
            var production = on.Where(x => x.a.Code is 10 or 20 or 30).ToList();
            output.WriteLine($"2-5b {scope}: jobs shown with time dated ahead {on.Where(x => x.a.Hours != 0).Select(x => x.j.Wbs1).Distinct().Count()} of {jobs.Count}; Hours Spent was higher by {production.Sum(x => x.a.Hours):N2}, on jobs with a budget {production.Where(x => x.j.EngBudget + x.j.DraftBudget > 0).Sum(x => x.a.Hours):N2}; all hours {on.Sum(x => x.a.Hours):N2}; charge-out {on.Sum(x => x.a.ChargeOut):N2}");
        }
        Print("2-5b: timesheet lines with no date: lines | hours", $"SELECT COUNT(*), SUM({hrs}) FROM {db}.tkDetail t WHERE t.TransDate IS NULL");
        Print("2-17: jobs with a task key both blank and null in the timesheets", $"SELECT COUNT(*) FROM (SELECT t.WBS1 FROM {db}.tkDetail t GROUP BY t.WBS1, LTRIM(RTRIM(COALESCE(t.WBS2,''))), LTRIM(RTRIM(COALESCE(t.WBS3,''))) HAVING COUNT(DISTINCT CASE WHEN t.WBS3 IS NULL THEN 1 ELSE 2 END) + COUNT(DISTINCT CASE WHEN t.WBS2 IS NULL THEN 1 ELSE 2 END) > 2) q");
        Print("D89: timesheet lines whose category starts with a space", $"SELECT COUNT(*) FROM {db}.tkDetail t WHERE t.Category LIKE ' %'");
        LiveReport.RequireSample("extras", Print("D86: extras whose tasks carry fees that do not add up to the header's: extras | active jobs | sum of the differences", $@"SELECT COUNT(*), COUNT(DISTINCT CASE WHEN p.Status = 'A' THEN h.WBS1 END), SUM(h.Fee - q.Fee) FROM {db}.PR h
JOIN (SELECT WBS1, WBS2, SUM(COALESCE(Fee,0)) AS Fee, SUM(CASE WHEN COALESCE(Fee,0) <> 0 THEN 1 ELSE 0 END) AS N FROM {db}.PR WHERE LTRIM(WBS2) LIKE 'X%' AND LTRIM(RTRIM(COALESCE(WBS3,''))) <> '' GROUP BY WBS1, WBS2) q ON q.WBS1 = h.WBS1 AND q.WBS2 = h.WBS2
JOIN {db}.PR p ON p.WBS1 = h.WBS1 AND LTRIM(RTRIM(COALESCE(p.WBS2,''))) = '' AND LTRIM(RTRIM(COALESCE(p.WBS3,''))) = ''
WHERE LTRIM(h.WBS2) LIKE 'X%' AND LTRIM(RTRIM(COALESCE(h.WBS3,''))) = '' AND COALESCE(h.Fee,0) <> 0 AND q.N > 0 AND ABS(h.Fee - q.Fee) > 0.004"), 1);
    }
}
