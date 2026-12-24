#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Kor.Operations.Tests.Financials.Executive;
using Xunit;
using DetailVm = Kor.Operations.Financials.ProjectFinancialDetailWindow.ProjectFinancialDetailVm;
using PartnerRow = Kor.Operations.Financials.BilledFinancialsService.PartnerBilledRevenueRow;
using T = Kor.Operations.Tests.Financials.Executive.ExecutiveSummaryTestSupport;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// The first adversarial round, 21 Dec 2026 (row 10464), findings 1 to 9 and 12 to 17: figures that matched Deltek and were still
/// wrong in meaning. COVERS, offline: the rules, the words on the tiles, and that the screens bind the fixed figure. What a rule
/// added is reached by reflection, so this file also builds on the code before the fix, where 27 of the 28 fail (the other guards a finished year).
/// DOES NOT COVER: the amounts Deltek returns for the new SQL (DeltekProofLiveTests does), or how WPF draws any of it.
/// A same-class fault it would NOT catch: another figure whose arithmetic is right and whose name is wrong.
/// </summary>
public sealed class AdversarialRound1FiguresTests
{
    private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static string Root
    {
        get
        {
            var dir = AppContext.BaseDirectory;
            while (!Directory.Exists(Path.Combine(dir, "Kor.Operations.App"))) dir = Directory.GetParent(dir)!.FullName;
            return dir;
        }
    }

    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(path.Prepend(Root).ToArray()));

    private static MethodInfo Method(Type type, string name)
        => type.GetMethod(name, Any) ?? throw new Xunit.Sdk.XunitException($"{type.Name} has no {name}");

    private static ExecutiveSummaryDeltekData With(ExecutiveSummaryDeltekData d, string property, object value)
    {
        var p = typeof(ExecutiveSummaryDeltekData).GetProperty(property) ?? throw new Xunit.Sdk.XunitException("no " + property);
        var copy = d with { };
        p.SetValue(copy, value);
        return copy;
    }

    // ---- 1: the dividend from KOR's own US company ----

    [Fact]
    public void F1_OverAllOrgs_TheDividendIsANamedLine_ThatNoTotalCounts()
    {
        var line = typeof(GlProfitLossService).GetNestedType("OffStatementLine")!;
        var ctor = line.GetConstructors().Single(c => c.GetParameters().Length >= 3);
        Assert.True(ctor.GetParameters().Length == 5, "a line that is shown but not counted cannot be made");   // Q6 (round 3): and InTotals, for one org
        var dividend = (GlProfitLossService.OffStatementLine)ctor.Invoke(new object[] { "4500.00", "Dividend from KOR's own US company", new Dictionary<int, decimal> { [202605] = 204_651m }, true, false });

        var dt = new DataTable();
        foreach (var (name, type) in new[] { ("Section", typeof(string)), ("LineItem", typeof(string)), ("RowKind", typeof(string)), ("LineGroupCode", typeof(short)),
                     ("SectionSort", typeof(int)), ("SectionGroupType", typeof(short)), ("LineSort", typeof(int)), ("May", typeof(decimal)) })
            dt.Columns.Add(name, type);
        dt.Rows.Add("Revenue", "Fees", "Detail", (short)1, 10, (short)4, 1, 100_000m);
        GlProfitLossService.AddOffStatementLines(dt, new[] { dividend }, new() { [202605] = "May" }, new() { 4, 8 }, new() { 5, 6, 7 });
        Method(typeof(GlProfitLossService), "AddGrandTotals").Invoke(null, new object[] { dt, new[] { "May" }, new HashSet<short> { 4, 8 }, new HashSet<short> { 5, 6, 7 } });

        var rows = dt.Rows.Cast<DataRow>().ToList();
        Assert.Equal(100_000m, rows.Single(r => (string)r["LineItem"] == "Net Income")["May"]);
        var shown = rows.Single(r => ((string)r["LineItem"]).Contains("Dividend", StringComparison.Ordinal));
        Assert.Equal(204_651m, shown["May"]);
        Assert.StartsWith("Left out of All orgs", (string)shown["Section"], StringComparison.Ordinal);
        Assert.Equal((short)-4500, shown["LineGroupCode"]);
    }

    [Fact]
    public void F1_EveryAllOrgsRead_LeavesTheDividendOut_AndTheTileNamesIt()
    {
        var gl = Source("Kor.Operations.Business", "GlProfitLossService.cs");
        // The statement lines, the lines on no statement line, the drill of a line, and the check of every line against its ledger rows (1-16a).
        Assert.Equal(4, Regex.Matches(gl, @"(convertUsaToCad|allOrgs) \? .{0,12}IsNotOwnDividend\(").Count);
        var d = With(SyntheticDeltekData.Default() with { GlPnlDataLoaded = true, GlPnlFromPeriod = 202512, GlPnlToPeriod = 202611, GlNetIncome12Mo = 414_955 }, "GlOwnDividend12Mo", 386_592.0);
        Assert.Contains("386,592 from KOR's own US company", T.Kpi(T.Build(deltek: d), "Net Income (T12mo)").SubText, StringComparison.Ordinal);
        // Q6 (round 3): the caption is read only in the drill-in; the tile itself says it under the figure.
        Assert.Equal("Left out: the dividend of " + 386_592.ToString("C0", System.Globalization.CultureInfo.CurrentCulture) + " from KOR's own US company (account 4500), whose profit is already counted.",
            T.Kpi(T.Build(deltek: d), "Net Income (T12mo)").InlineSubText);
    }

    // ---- 2: supplier costs ----

    [Fact]
    public void F2_SupplierCosts_AreTheLedgersExpenseLines_NotApDetail()
    {
        foreach (var f in new[] { new[] { "Kor.Operations.App", "Financials", "FinancialsService.cs" }, new[] { "Kor.Operations.Business", "Analytics", "ProjectAnalyticsService.cs" } })
        {
            var src = Source(f);
            Assert.DoesNotContain("dbo.apDetail", src, StringComparison.Ordinal);
            Assert.Contains("JobCostSql.SuppliersPerWbs1(", src, StringComparison.Ordinal);
        }
        var sql = (string)Method(typeof(BillingSql).Assembly.GetType("Kor.Operations.Financials.JobCostSql")!, "SuppliersPerWbs1").Invoke(null, new object?[] { "CAT", "?, ?" })!;
        foreach (var t in new[] { "LedgerAP", "LedgerEX", "LedgerMisc" }) Assert.Contains($"[CAT].dbo.{t} l", sql, StringComparison.Ordinal);
        Assert.Equal(3, Regex.Matches(sql, Regex.Escape("l.WBS1 IN (?, ?)")).Count);          // bound once per ledger
        Assert.Equal(3, Regex.Matches(sql, Regex.Escape("LIKE '[5-8][0-9][0-9][0-9]%'")).Count);   // 2005.01, client refunds, is not a cost
        Assert.Equal(3, Regex.Matches(sql, Regex.Escape("(COALESCE(l.SkipGL, '') <> 'Y' OR l.TransType = 'HE')")).Count);
        foreach (var a in new[] { "5070", "5080", "6070", "6930" }) Assert.Contains($"'{a}'", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void F2_NoScreenCallsThem_Subconsultants()
    {
        var files = new[] { "Financials", "PMTools" }.SelectMany(d => Directory.GetFiles(Path.Combine(Root, "Kor.Operations.App", d), "*.*", SearchOption.AllDirectories))
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".xaml", StringComparison.Ordinal)).ToList();
        Assert.True(files.Count > 50);
        Assert.Empty(files.SelectMany(f => Regex.Matches(File.ReadAllText(f), @"(?i:\bsubconsultants?\b|\bsub costs?\b|\boutside firms?\b)|Sub/AP|""Sub%""").Select(m => $"{Path.GetFileName(f)}: {m.Value}")));
    }

    [Fact]
    public void TheLineOfJobsWithNoManager_HoldsTheSameFigures()
    {
        var jobs = new[] { 1, 2 }.Select(i => new HistoricalProjectRow { Wbs1 = $"{i}", Fee = 0, FeeBilled = 50_000, SubCost = 5_000, OpenDate = new DateTime(2026, 1, 1), RevenueTimeline = new List<PeriodRevenue> { new("202602", 50_000) } }).ToList();
        var line = Assert.Single(PmPerformanceService.Build(jobs));
        Assert.False(line.IsNamed);
        Assert.Equal((100_000.0, 10_000.0, 0.1, 1.0), (line.TotalFee, line.TotalSubCost, line.SubPctOfFee, line.PctBilledWithin6Months));
    }

    // ---- 3: no earned figure ----

    [Fact]
    public void F3_TheExecutiveSummary_ShowsNoEarnedRevenue_AndNoUnbilledGap()
    {
        var result = T.Build(deltek: SyntheticDeltekData.Default());
        Assert.DoesNotContain(result.Trends, t => t.Title.Contains("Earned", StringComparison.Ordinal));
        foreach (var t in result.Trends)
        {
            var copied = new MetricDetailVm(MetricKind.Trend, t.Title, t.ValueText, "", t.StatusMessage, trendPayerRows: t.TrendPayerRows).ToClipboardText();
            Assert.DoesNotMatch("(?i)earned|unbilled gap", t.ValueText + t.StatusMessage + copied);
        }
        Assert.DoesNotContain("Unbilled Gap", Source("Kor.Operations.App", "Financials", "MetricDetailWindow.xaml"), StringComparison.Ordinal);
        Assert.False(FinancialMetricDefinitions.TryGet("Exec_Revenue3090", out _));
        Assert.False(FinancialMetricDefinitions.TryGet("Exec_UnbilledGap3090", out _));
        Assert.DoesNotContain("Header=\"Earned\"", Source("Kor.Operations.App", "PMTools", "WorkloadMeetingWindow.xaml"), StringComparison.Ordinal);
    }

    // ---- 4 and 14: partners ----

    private static PartnerRow Bill(int period, decimal amount, string wbs1 = "30001") => new("E1", "Pat", wbs1, "Project", period, "CAD", amount);

    private static PartnerFinancialsViewModel Partners(DateTime today, IEnumerable<PartnerRow> rows, int year)
    {
        var vm = new PartnerFinancialsViewModel(new BilledFinancialsService(new DeltekOdbcOptions(), new FinancialsOptions()), new FinancialsOptions(),
            (_, _, _) => System.Threading.Tasks.Task.FromResult<IReadOnlyList<PartnerRow>>(Array.Empty<PartnerRow>()), () => today);
        vm.ApplyRows(rows.ToList(), year);
        return vm;
    }

    [Fact]
    public void F4_AnUnfinishedMonth_IsShown_ButComparesNothing()
    {
        var rows = Enumerable.Range(1, 12).Select(m => Bill(202500 + m, 100m)).Concat(Enumerable.Range(1, 11).Select(m => Bill(202600 + m, 100m))).Append(Bill(202612, -5m)).ToList();
        var vm = Partners(new DateTime(2026, 12, 21), rows, 2026);
        var header = vm.CombinedRows.Single(r => r.IsHeader);
        Assert.Equal(0.0, header.YoyDelta, 6);                 // it was 1,095 against all of 2025: -105
        Assert.Equal(1_095.0, header.TotalBilled, 6);          // the current month stays in the total
        Assert.Equal(-5.0, header.MonthlyBilled[11], 6);
        Assert.Equal(11, header.Streak);
        Assert.Equal(100.0, header.LastMo, 6);
        Assert.Equal("Nov 26", vm.LastMoPeriodLabel);
        Assert.Equal((1_100.0, 1_100.0), (vm.YoyLastYearTotal, vm.YoyCurrentYearTotal));
        Assert.Contains("Jan-Nov 2026", vm.YoyBasisText, StringComparison.Ordinal);
        Assert.Contains("Dec 2026 is not finished", vm.YoyBasisText, StringComparison.Ordinal);
    }

    [Fact]
    public void F4_TheFirstOfTheNextMonth_MakesTheMonthCount()
    {
        var rows = new[] { Bill(202512, 100m), Bill(202612, 40m) };
        Assert.Equal(-60.0, Partners(new DateTime(2027, 1, 1), rows, 2026).CombinedRows.Single(r => r.IsHeader).YoyDelta, 6);
    }

    [Fact]
    public void F14_PartnerFinancials_IsClientJobsOnly_AndSaysWhomABillingIsCreditedTo()
    {
        var sql = Source("Kor.Operations.Business", "BilledFinancialsService.cs");
        var partner = sql[sql.IndexOf("AS PartnerEmployeeId", StringComparison.Ordinal)..sql.IndexOf("ORDER BY l.Period, OrgBucket", StringComparison.Ordinal)];
        foreach (var prefix in new[] { "[A-Z]%", "9[A-Z]%", "99%" }) Assert.Contains($"l.WBS1 NOT LIKE '{prefix}'", partner, StringComparison.Ordinal);
        var text = (string)(typeof(PartnerFinancialsViewModel).GetProperty("ScopeText")?.GetValue(null) ?? "");
        Assert.Contains("Client jobs only", text, StringComparison.Ordinal);
        Assert.Contains("partner on the job in Deltek today", text, StringComparison.Ordinal);
        Assert.Contains("ScopeText", Source("Kor.Operations.App", "Financials", "PartnerFinancialsView.xaml"), StringComparison.Ordinal);
    }

    // ---- 5: complete months ----

    [Theory]
    [InlineData(2026, 12, 21, 202612, 202611)]   // December is posted in part
    [InlineData(2026, 12, 21, 202609, 202609)]   // Deltek lags the calendar
    [InlineData(2027, 1, 1, 202612, 202612)]     // the day after the month ends
    public void F5_AMonthIsComplete_WhenItIsBeforeTheCurrentOne(int y, int m, int d, int posted, int expected)
    {
        var rule = typeof(PrSummaryPeriod).GetMethod("LastComplete", new[] { typeof(int?), typeof(DateTime) }) ?? throw new Xunit.Sdk.XunitException("there is no rule for a complete month");
        Assert.Equal(expected, rule.Invoke(null, new object?[] { posted, new DateTime(y, m, d) }));
        Assert.Contains("PrSummaryPeriod.LastComplete(maxPosted, DateTime.Today)", Source("Kor.Operations.App", "Financials", "Loaders", "GlPnlT12moLoader.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void F5_TheTile_SaysTwelveCompleteMonths()
    {
        var d = SyntheticDeltekData.Default() with { GlPnlDataLoaded = true, GlPnlFromPeriod = 202512, GlPnlToPeriod = 202611 };
        // Third review 1-26: the months are those before the current one, as posted; whether each is complete is not checked, so it is not said.
        Assert.StartsWith("The 12 months Dec 2025 - Nov 2026, as posted:", T.Kpi(T.Build(deltek: d), "Net Income (T12mo)").SubText, StringComparison.Ordinal);
    }

    // ---- 6 and 16: what the tiles say ----

    [Fact]
    public void F6_Liquidity_SaysHowOldTheArIs_AndWhatTheBooksAllow()
    {
        var d = With(SyntheticDeltekData.Default(arFirmwide: 1_000, arOver60: 710), "ArDoubtfulAllowance", 1_284_466.0);
        var text = T.Kpi(T.Build(deltek: d), "Liquidity (Cash + AR)").SubText;
        Assert.DoesNotContain("30-60 days", text, StringComparison.Ordinal);
        Assert.Contains("71%", text.Replace(" %", "%", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("allowance of $1,284,466", text, StringComparison.Ordinal);
        Assert.Contains("could not be read", T.Kpi(T.Build(deltek: SyntheticDeltekData.Default()), "Liquidity (Cash + AR)").SubText, StringComparison.Ordinal);
        Assert.DoesNotContain("settles within", Source("Kor.Operations.App", "Financials", "MetricDefinitions", "Definitions.Executive.cs"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Net Multiplier")]
    [InlineData("Labor Margin (T12mo)")]
    public void F16_NetServiceRevenue_SaysItHoldsReimbursedExpenses_AndWhichUsdRates(string tile)
    {
        var text = T.Kpi(T.Build(deltek: SyntheticDeltekData.Default()), tile).SubText;
        Assert.Contains("reimbursed expenses", text, StringComparison.Ordinal);
        Assert.Contains("rate of the day", text, StringComparison.Ordinal);
    }

    // ---- 7: CAD on every row ----

    [Fact]
    public void F7_AUsaJob_IsShownInCad_InTheGridAndTheDetail()
    {
        var usa = new FinancialsProjectRow { Org = "USA", Fee = 100_000, FeeBilled = 50_000, SubconsultantCost = 1_000, EngLaborCost = 10_000 };
        var vm = new DetailVm(usa);
        Assert.Equal((136_000.0, 68_000.0, 1_360.0), (Math.Round(vm.Fee, 6), Math.Round(vm.FeeBilledWithUnposted, 6), Math.Round(vm.SubconsultantCost, 6)));
        Assert.Equal(usa.ProfitDollars * 1.36, vm.ProfitDollars, 6);
        Assert.Equal(0.5, vm.PercentBilledWithUnposted, 6);
        Assert.Equal(100_000.0, new DetailVm(new FinancialsProjectRow { Org = "CAD", Fee = 100_000 }).Fee, 6);

        var grid = Source("Kor.Operations.App", "Financials", "FinancialsWindow.xaml");
        grid = grid[grid.IndexOf("x:Name=\"ColFee\"", StringComparison.Ordinal)..grid.IndexOf("x:Name=\"ColBilledPerHours\"", StringComparison.Ordinal)];
        Assert.DoesNotContain("{Binding Fee, ", Source("Kor.Operations.App", "Financials", "FinancialsWindow.xaml"), StringComparison.Ordinal);   // the two hours grids
        foreach (var raw in new[] { "TotalFee,", "FeeBilledWithUnposted,", "SubconsultantCost,", "ProfitDollars,", "FeePerHours," })
            Assert.DoesNotContain("{Binding " + raw, grid, StringComparison.Ordinal);
    }

    // ---- 8: the fee band ----

    [Fact]
    public void F8_AJobsFeeBand_IsOnItsTotalFee()
    {
        Assert.Equal("$100K–250K", Band(new HistoricalProjectRow { Fee = 0, FeeBilled = 181_297 }));   // 60058-24, "$0-25K" before
        Assert.Equal("$100K–250K", Band(new HistoricalProjectRow { Fee = 120_000, FeeBilled = 10_000 }));
        static string Band(HistoricalProjectRow p) => EmployeePerformanceService.FeeBandOf(p).Replace(" ", "", StringComparison.Ordinal).Replace("–$", "–", StringComparison.Ordinal);
    }

    // ---- 9: the months of a job ----

    [Fact]
    public void F9_TheMonthsOfAJob_AreItsInvoices()
    {
        var src = Source("Kor.Operations.Business", "Analytics", "ProjectAnalyticsService.cs");
        var load = src[src.IndexOf("LoadRevenueTimelineSync(", StringComparison.Ordinal)..src.IndexOf("AttachRevenueTimelines(", StringComparison.Ordinal)];
        Assert.Contains("BillingSql.BilledPerPeriodAndWbs1(", load, StringComparison.Ordinal);
        Assert.DoesNotContain("BillingSql.Earned(", load, StringComparison.Ordinal);
        Assert.DoesNotContain("{Binding Revenue,", Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml"), StringComparison.Ordinal);
    }

    // ---- 12: one margin ----

    [Theory]
    [InlineData("CAD", 1.0)]
    [InlineData("USA", 1.36)]
    public void F12_AnalyticsAndTheOverview_GiveOneMarginForOneJob(string org, double fx)
    {
        // Billed 100,000, labour 30,000, suppliers 25,000, overhead 49,500: a loss of 4,500 that Analytics showed as +70,000.
        var overview = new FinancialsProjectRow { Org = org, FeeBilled = 100_000, EngLaborCost = 20_000, DraftLaborCost = 10_000, SubconsultantCost = 25_000 };
        var analytics = new HistoricalProjectRow { Org = org, FeeBilled = 100_000 * fx, SubCost = 25_000 * fx };
        (typeof(HistoricalProjectRow).GetProperty("LaborCost") ?? throw new Xunit.Sdk.XunitException("Analytics has no labour cost from the timesheets")).SetValue(analytics, 30_000 * fx);
        Assert.Equal(-4_500 * fx, analytics.Margin, 6);
        Assert.Equal(overview.ProfitDollars * fx, analytics.Margin, 6);
        Assert.Equal(overview.Margin, analytics.MarginPct, 9);
        Assert.Equal(analytics.FeeBilledWithUnposted - analytics.TotalCost, analytics.Margin, 6);
    }

    // ---- 13: what the grade summary says ----

    [Theory]
    [InlineData(100)]
    [InlineData(112)]
    [InlineData(88)]
    public void F13_TheGradeSummary_SaysAnEstimatedEffect_NotWhatTheJobsEarn(double value)
    {
        var text = GradeReasoning.Synopsis(new EmployeeSummaryRow { EmployeeId = "E1", EmployeeName = "Pat Lee", GradeRole = "Engineering", Band = "Typical", BillableRateScore = 100, EfficiencyScore = value, ProductivityScore = 75, ValueExposure = 20 });
        Assert.DoesNotContain("jobs that earn", text, StringComparison.Ordinal);
        Assert.Contains("estimated effect", text, StringComparison.Ordinal);
    }

    // ---- 15: wording ----

    [Fact]
    public void F15_AJobOverItsHours_IsOver_NotRunningLow()
    {
        var p = new FinancialsProjectRow { Fee = 100_000, FeeBilled = 100_000, EngBudget = 1_873, DraftBudget = 5_000, EngHrs = 2_566 };
        var summary = DeliveryConfidenceCalculator.Compute(p).Summary;
        Assert.DoesNotContain("-693", summary, StringComparison.Ordinal);
        Assert.Contains("693 over budget (37", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void F15_ASmallOverage_IsInDollars_NotZeroPercent()
    {
        var vm = new DetailVm(new FinancialsProjectRow { Fee = 100_000, FeeBilled = 100_100, EngBudget = 100, EngHrs = 50 });
        var text = Assert.Single(vm.RiskDrivers, r => r.Contains("past the fixed fee", StringComparison.Ordinal));
        Assert.Contains("$100", text, StringComparison.Ordinal);
        Assert.DoesNotContain("0%", text, StringComparison.Ordinal);
    }

    [Fact]
    public void F15_TheTwoBillableShares_NameTheirBase()
    {
        Assert.Contains("Billable % (all hours)", Source("Kor.Operations.App", "PMTools", "StaffUtilizationWindow.xaml"), StringComparison.Ordinal);
        Assert.Contains("Billable (less leave)", Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml"), StringComparison.Ordinal);
    }

    // ---- 17: a share of no revenue ----

    [Fact]
    public void F17_ALossOnNegativeRevenue_HasNoMargin_AnywhereItIsShown()
    {
        Assert.Equal("", PnlPresenterParts.SummaryCards(-2_400m, 173_314m, -175_714m, negateExpenses: false).Margin);   // December 2026, CAD: 7,321.4%
        Assert.Equal("", PnlPresenterParts.SummaryCards(0m, 1m, -1m, negateExpenses: false).Margin);
        Assert.NotEqual("", PnlPresenterParts.SummaryCards(100m, 40m, 60m, negateExpenses: false).Margin);
        var credit = new FinancialsProjectRow { FeeBilled = -100, EngLaborCost = 50 };
        Assert.Equal((0.0, "NoData"), (credit.Margin, credit.MarginTier));
        Assert.Equal(0.0, new HistoricalProjectRow { FeeBilled = -100 }.MarginPct);
        Assert.Equal(0.0, new ClientRollupRow { LifetimeBilled = -100, LifetimeDirectLaborCost = 5 }.LifetimeMargin);
    }

    [Fact]
    public void F17_ThePercentOfRevenueColumn_IsBlankToo_AndSoInTheWorkbook()
    {
        var lines = new List<BilledLine>
        {
            new("Revenue", "Fees", "Detail", 10, 1, new Dictionary<int, decimal> { [202601] = -2_400m }, "4001.00"),
            new("Summary", "Total Revenue", "GrandTotal", -1, 1, new Dictionary<int, decimal> { [202601] = -2_400m }),
        };
        var result = new BilledFinancialsResult(new[] { 202601 }, new[] { "Jan-26 (202601)" }, lines, new[] { 0m }, new[] { 0m }, new[] { 0m }, new[] { "Jan" }, 202601, null!);
        var presenter = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(BilledFinancialsPresenter));
        typeof(BilledFinancialsPresenter).GetField("_financialsOptions", Any)!.SetValue(presenter, new FinancialsOptions());
        var table = (DataTable)Method(typeof(BilledFinancialsPresenter), "BuildDataTable").Invoke(presenter, new object[] { result })!;
        Assert.All(table.Rows.Cast<DataRow>(), r => Assert.Equal(DBNull.Value, r["PctOfRevenue"]));
        Assert.All(PnlPresenterParts.BuildExportSnapshot(table, result.PeriodColumnNames, false).Rows, r => Assert.Null(r.PctOfRevenue));
    }
}
