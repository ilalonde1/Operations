#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.App.Tests.PMTools;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Row 10464, round 3, the six screen and wording faults (K1, K2, Q6, C6, C9, Q8). Each test failed before its fix.
/// COVERS: the row the GL P&amp;L view builds for a month and the posted line it passes to the drill; the PM Tools box and
/// budgets after a read that crossed a Recalculate and after a failed reread; the dividend (account 4500) line, the second
/// net row, the drill's membership and the words under the Net Income card on the GL and Billed presenters; the YoY part
/// year; the posting-lag texts; the GST sentence on the receivables tooltips.
/// DOES NOT COVER: the XAML as drawn (bindings are read as text), the Deltek reads themselves (the live proof does), the
/// export workbook (it writes the grid's rows, which are tested here), CRM's AR tab, Compensation and Collections.
/// A same-class fault it would NOT catch: a new screen that shows a net income or sets AR beside billing with words of its
/// own; these tests name the places that exist today.
/// </summary>
public sealed class Round3WordsTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly string Root = FindRoot();
    private readonly ITestOutputHelper _out;
    public Round3WordsTests(ITestOutputHelper output) => _out = output;

    private static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "Kor.Operations.Business"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    private static string Src(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root }.Concat(parts).ToArray()));

    /// <summary>A static method, property or constant that this round added: "not there" is the red state.</summary>
    private static object? Static(Type type, string name, params object?[] args)
    {
        if (type.GetMethods(Any).FirstOrDefault(x => x.Name == name && x.GetParameters().Length == args.Length) is { } m) return m.Invoke(null, args);
        if (args.Length == 0 && type.GetField(name, Any) is { } f) return f.GetValue(null);
        if (args.Length == 0 && type.GetProperty(name, Any) is { } p) return p.GetValue(null);
        throw new Xunit.Sdk.XunitException($"{type.Name}.{name} is not there");
    }

    private static object? Get(object target, string name)
        => (target.GetType().GetProperty(name, Any) ?? throw new Xunit.Sdk.XunitException($"{target.GetType().Name}.{name} is not there")).GetValue(target);

    private static string Def(string key) => FinancialMetricDefinitions.Definitions[key].Description;

    // ── K1: the GL P&L drill's month row ──────────────────────────────────────────────────────────────────────────────
    private static GlProfitLossService.LedgerTransactionDrilldownRow Ledger(string document, decimal amount, int postSeq, int period = 202611)
        => new("AR", period, null, document, "", "4001.00", "IN", "", amount, 1) { PostSeq = postSeq };

    [Fact]
    public void K1_TheMonthRowTheViewBuilds_CarriesItsCell_SoAPostedMonthIsNotCalledUnposted()
    {
        // The row GlProfitLossView.BuildPeriodRows builds for a month, and the value OpenPeriodDetailDrilldownAsync passes on.
        var t = typeof(GlProfitLossView).GetNestedType("PnLPeriodAmountRow", BindingFlags.NonPublic)!;
        var row = t.GetConstructors(Any).Single().Invoke(new object?[] { "Revenue", "Nov 2026", 202611, (short?)1, 250000m });
        var raw = (decimal)t.GetProperty("AmountRaw", Any)!.GetValue(row)!;
        Assert.Equal(250000m, raw);
        Assert.Contains("GlProfitLossService.TieToPostedLine(detail, row.AmountRaw)", Src("Kor.Operations.App", "Financials", "GlProfitLossView.xaml.cs"));

        var tie = GlProfitLossService.TieToPostedLine(new[] { Ledger("INV-1", 100000m, 40), Ledger("INV-2", 150000m, 41) }, raw);
        Assert.Equal(250000m, tie.PostedLine);
        Assert.Equal(0, tie.NotYetPostedRows);
        Assert.All(tie.Rows, r => Assert.DoesNotContain("not yet", r.Posted, StringComparison.OrdinalIgnoreCase));
    }

    // ── Q6: the dividend from KOR's own US company (account 4500) and the three net incomes ──────────────────────────
    private static readonly string[] Months = { "May", "Jun" };
    private static Dictionary<int, string> Cols() => new() { [202605] = "May", [202606] = "Jun" };

    /// <summary>A statement with one revenue line (May 100,000, Jun 50,000) and one expense line (20,000 a month).</summary>
    private static DataTable Statement(IReadOnlyList<GlProfitLossService.OffStatementLine> dividend)
    {
        var dt = new DataTable();
        foreach (var (name, type) in new[] { ("Section", typeof(string)), ("LineItem", typeof(string)), ("RowKind", typeof(string)), ("LineGroupCode", typeof(short)),
                     ("SectionSort", typeof(int)), ("SectionGroupType", typeof(short)), ("LineSort", typeof(int)), ("May", typeof(decimal)), ("Jun", typeof(decimal)) })
            dt.Columns.Add(name, type);
        dt.Rows.Add("Revenue", "Fees and other income", "Detail", (short)1, 10, (short)4, 1, 100_000m, 50_000m);
        dt.Rows.Add("Indirect Expenses", "Rent", "Detail", (short)2, 20, (short)7, 1, -20_000m, -20_000m);
        GlProfitLossService.AddOffStatementLines(dt, dividend, Cols(), new() { 4, 8 }, new() { 5, 6, 7 });
        typeof(GlProfitLossService).GetMethod("AddGrandTotals", Any)!.Invoke(null, new object[] { dt, Months, new HashSet<short> { 4, 8 }, new HashSet<short> { 5, 6, 7 } });
        Static(typeof(GlProfitLossService), "AddOwnDividendNet", dt, Months, Cols(), dividend);
        return dt;
    }

    private static List<GlProfitLossService.OffStatementLine> Dividend(bool allOrgs)
        => (List<GlProfitLossService.OffStatementLine>)Static(typeof(GlProfitLossService), "OwnDividendLines",
            new[] { ("4500.00", "Dividend Income", 202605, "CAD", -30_000m) }, true, allOrgs, Kor.Operations.Financials.FxRates.FixedForTests(1.36))!;

    private static decimal Grand(DataTable dt, string item, string col)
        => (decimal)dt.Rows.Cast<DataRow>().Single(r => (string)r["RowKind"] == "GrandTotal" && (string)r["LineItem"] == item)[col];

    [Fact]
    public void Q6_GlPnl_OneOrg_NamesTheDividendAgain_CountsItOnce_AndGivesNetIncomeWithoutIt()
    {
        var line = Assert.Single(Dividend(allOrgs: false));
        Assert.Equal((short)-4500, line.Code);
        Assert.Equal("Dividend from KOR's own US company (4500.00)", line.LineItem);
        Assert.Equal(Static(typeof(GlProfitLossService), "OwnDividendInTotalsSection"), line.Section);
        Assert.Equal(30_000m, line.ByPeriod[202605]);

        var dt = Statement(new[] { line });
        // The CAD totals are as they were: the dividend is inside the statement's revenue line, and is not added a second time.
        Assert.Equal(100_000m, Grand(dt, "Total Revenue", "May"));
        Assert.Equal(80_000m, Grand(dt, "Net Income", "May"));
        var named = dt.Rows.Cast<DataRow>().Single(r => r["LineGroupCode"] is short c && c == -4500);
        Assert.Equal((short)0, named["SectionGroupType"]);
        Assert.True(named[GlProfitLossService.TotalBucketColumn] is DBNull or "", "the named line is in no total");
        var without = (string)Static(typeof(GlProfitLossService), "NetWithoutOwnDividend")!;
        Assert.Equal("Net Income without the dividend from KOR's own US company (account 4500)", without);
        Assert.Equal(50_000m, Grand(dt, without, "May"));
        Assert.Equal(30_000m, Grand(dt, without, "Jun"));   // no dividend in June: the same as Net Income
        Assert.Equal(Grand(dt, "Net Income", "Jun"), Grand(dt, without, "Jun"));

        // The card under Net Income (Range), through the presenter the screen binds.
        var vm = new GlProfitLossViewModel(new FinancialsOptions());
        vm.ApplySummary(new GlProfitLossService.BuildResult(dt, new[] { 202605, 202606 }, Months, Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<string>(), 202606), "CAD");
        var note = (string)Get(vm, "SummaryNetNote")!;
        Assert.Contains("Includes the dividend of", note);
        Assert.Contains("30,000", note);
        Assert.Contains("account 4500", note);
        Assert.Contains("Without it:", note);
        Assert.Contains("80,000", note);   // 110,000 less 30,000
        Assert.Contains("{Binding SummaryNetNote}", Src("Kor.Operations.App", "Financials", "GlProfitLossView.xaml"));
    }

    [Fact]
    public void Q6_GlPnl_AllOrgs_LeavesTheDividendOut_AndGivesNetIncomeWithIt()
    {
        var line = Assert.Single(Dividend(allOrgs: true));
        Assert.Equal(GlProfitLossService.LeftOutSection, line.Section);
        // Over all orgs the statement lines are read without 4500, so the revenue line here is the other income alone.
        var dt = Statement(new[] { line });
        Assert.Equal(100_000m, Grand(dt, "Total Revenue", "May"));
        Assert.Equal(80_000m, Grand(dt, "Net Income", "May"));
        var with = (string)Static(typeof(GlProfitLossService), "NetWithOwnDividend")!;
        Assert.Equal(110_000m, Grand(dt, with, "May"));

        var vm = new GlProfitLossViewModel(new FinancialsOptions());
        vm.ApplySummary(new GlProfitLossService.BuildResult(dt, new[] { 202605, 202606 }, Months, Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<string>(), 202606), null);
        var note = (string)Get(vm, "SummaryNetNote")!;
        Assert.Contains("Left out: the dividend of", note);
        Assert.Contains("30,000", note);
        Assert.Contains("whose profit is already counted", note);
        Assert.Contains("With it:", note);
        Assert.Contains("140,000", note);   // 110,000 and 30,000

        // A range with no dividend has no second row and no note.
        var none = Statement(Array.Empty<GlProfitLossService.OffStatementLine>());
        Assert.Equal(3, none.Rows.Cast<DataRow>().Count(r => (string)r["RowKind"] == "GrandTotal"));
        vm.ApplySummary(new GlProfitLossService.BuildResult(none, new[] { 202605, 202606 }, Months, Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<string>(), 202606), null);
        Assert.Equal("", Get(vm, "SummaryNetNote"));
    }

    [Fact]
    public void Q6_TheDividendLineDrills_ByItsAccountAlone_UnderOneOrgToo_AndIsInNoOtherDrillTwice()
    {
        string Sql(short group, bool allOrgs) => (string)Static(typeof(GlProfitLossService), "DrillMembershipSql", "Cat", group, allOrgs)!;
        // The named line, under one org and over all: the ledger rows of account 4500 (the org is a separate clause).
        Assert.Equal("LEFT(LTRIM(l.Account), 4) = ?", Sql(-4500, false));
        Assert.Equal("LEFT(LTRIM(l.Account), 4) = ?", Sql(-4500, true));
        // A statement line: over all orgs it leaves 4500 out (it is the left-out line's); under one org it keeps it (it is
        // in that line's amount), and the named line repeats it outside the totals.
        Assert.Contains("<> '4500'", Sql(12, true));
        Assert.DoesNotContain("4500", Sql(12, false));
        // An account on no statement line is still asked to be on none.
        Assert.Contains("NOT EXISTS", Sql(-7955, false));
        var gl = Src("Kor.Operations.Business", "GlProfitLossService.cs");
        Assert.Contains("var isOwnDividend = IsOwnDividendLine(glGroup);", gl);
        Assert.Contains("var membership = DrillMembershipSql(catalog, glGroup, convertUsaToCad);", gl);
        // One org's read adds the named line whatever the org; a line that is already there by that code is not added again.
        Assert.Contains(".Where(d => !offStatement.Any(l => l.Code == d.Code))", gl);
    }

    private static BilledFinancialsResult Billed(decimal ownDividend)
    {
        var ctor = typeof(BilledPostedReconciliation).GetConstructors().Single();
        var args = ctor.GetParameters().Select(p => p.Name switch
        {
            "BilledRangeCad" => (object?)3_999_181m, "PostedRangeCad" => 3_999_181m, "DeltaCad" => 0m, "MaxPostedPeriod" => (int?)202611,
            "FromPeriod" => 202601, "ToPeriod" => 202611, "OwnDividend" => ownDividend, _ => throw new Xunit.Sdk.XunitException("new field " + p.Name),
        }).ToArray();
        Assert.True(ctor.GetParameters().Any(p => p.Name == "OwnDividend"), "the Billed result does not carry the dividend it leaves out");
        return new BilledFinancialsResult(
            Periods: [202611], PeriodColumnNames: ["Nov 26"],
            Lines:
            [
                new BilledLine("Summary", "Total Revenue", "GrandTotal", -1, 10, new Dictionary<int, decimal> { [202611] = 3_999_181m }),
                new BilledLine("Summary", "Total Expenses", "GrandTotal", -1, 20, new Dictionary<int, decimal> { [202611] = 3_142_439m }),
                new BilledLine("Summary", "Net Income", "GrandTotal", -1, 30, new Dictionary<int, decimal> { [202611] = 856_742m }),
            ],
            NetIncomeTrendValues: [], RevenueTrendValues: [], ExpenseTrendValues: [], TrendLabels: [], MaxBilledPeriod: 202611,
            Reconciliation: (BilledPostedReconciliation)ctor.Invoke(args));
    }

    [Fact]
    public void Q6_BilledPnl_SaysUnderNetIncomeThatTheDividendIsLeftOut_AndTheBannerNamesItsFiveAccounts()
    {
        var vm = new BilledFinancialsViewModel(new FinancialsOptions());
        vm.ApplySummary(Billed(375_194m), "CAD");
        var note = (string)Get(vm, "SummaryNetNote")!;
        Assert.Contains("Left out: the dividend of", note);
        Assert.Contains("375,194", note);
        Assert.Contains("account 4500", note);
        Assert.Contains("not billing", note);
        // The banner's second figure is the five billing accounts in the posted GL, not the GL P&L's Total Revenue.
        Assert.Contains("Same 5 billing accounts posted to GL:", vm.ReconciliationBanner);
        Assert.DoesNotContain("| Posted to GL:", vm.ReconciliationBanner);
        Assert.Contains("4001, 4003, 4210, 4220, 4240", vm.ReconciliationTooltip);
        Assert.Contains("NOT the GL P&L tab's Total Revenue", vm.ReconciliationTooltip);
        Assert.DoesNotContain("TODO", vm.ReconciliationTooltip);
        Assert.DoesNotContain("The lag is normal", vm.ReconciliationTooltip);

        vm.ApplySummary(Billed(0m), "USA");
        Assert.Equal("", Get(vm, "SummaryNetNote"));
        vm.ClearSummary();
        Assert.Equal("", Get(vm, "SummaryNetNote"));
    }

    [Fact]
    public void Q6_TheDictionaryAndTheToolsSayWhichNetIncome()
    {
        Assert.DoesNotContain(FinancialMetricDefinitions.Definitions.Values, d => d.Description.Contains("It is the number that goes on a P&L report", StringComparison.Ordinal));
        foreach (var key in new[] { "Billed_Net", "GlPnL_NetIncomePeriod" }) Assert.Contains("account 4500", Def(key));
        Assert.Contains("named under the figure with its amount", string.Join("\n", FinancialMetricDefinitions.Definitions.Values.Where(d => d.DisplayName == "Net Income (T12mo)").Select(d => d.Description)));
        Assert.Contains("netWithoutDividend", Src("Kor.Operations.Mcp", "Tools", "GlPnLTool.cs"));
        Assert.Contains("ownDividendLeftOut = result.Reconciliation.OwnDividend", Src("Kor.Operations.Mcp", "Tools", "BilledPnLTool.cs"));
        Assert.Contains("THREE figures are called Net Income", Src("Kor.Operations.Mcp", "Ai", "AskService.cs"));
        // The export writes the grid's rows, and the second net row is a row of the grid.
        Assert.Contains("AddOwnDividendNet(dt, periodColumnNames, colByPeriod, offStatement);", Src("Kor.Operations.Business", "GlProfitLossService.cs"));
    }

    // ── K2: PM Tools after a read that crossed a Recalculate, and after a failed reread ───────────────────────────────
    private static FinancialsProjectRow Job(double budget)
        => new() { Wbs1 = "1", Name = "Job 1", Pm = "Pat", Org = "CAD", Fee = 1000, EngHrs = 1, EngBudget = budget, DraftBudget = 50, ConstructionType = "Wood", Phase = "CD" };

    private static FinancialsSnapshot Snap(double budget)
        => new() { RefreshedAt = DateTimeOffset.Now, UsdToCadRate = 1.36, Rows = new List<FinancialsProjectRow> { Job(budget) }, Headline = new() { Projects = 1 } };

    /// <summary>The loader stands in for FinancialsService.GetSnapshotAsync, which builds budgets from the rates as they are
    /// when the rows come back, not as they were when the read began.</summary>
    [Fact]
    public void K2_APmToolsReadThatCrossesAFailedRecalculate_EndsWithBoxAndBudgetsAtTheSameRate() => UiThread.Run(async _ =>
    {
        // A Refresh is in flight when Recalculate (185 to 250) is pressed; its rows land; the recalculation then fails.
        var fin = FinancialsR3OverviewTests.NewVm(out var odbc);
        var start = odbc.TargetBillingRate;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = false;
        var pm = new PmToolsViewModel(new FinancialsService(odbc, new FinancialsOptions()), async (_, _, _) => { if (slow) await gate.Task; return Snap(1000 / odbc.TargetBillingRate); });
        await pm.ReloadAsync(false);
        Assert.Equal(1000 / start, pm.ProjectRows[0].EngBudget, 6);
        slow = true;
        var refresh = pm.ReloadAsync(true);
        await Task.Delay(100);
        odbc.TargetBillingRate = 250;
        gate.SetResult(); await refresh;
        Assert.Equal(1000 / pm.TargetBilling, pm.ProjectRows[0].EngBudget, 6);          // while the recalculation runs
        await fin.RefreshAsync(forceRefresh: true, CancellationToken.None);               // it fails and puts the old rate back
        for (var i = 0; i < 100 && (bool)Get(pm, "RatesChanged")!; i++) await Task.Delay(20);
        await Task.Delay(200);
        Assert.Equal(start, odbc.TargetBillingRate);
        Assert.Equal(odbc.TargetBillingRate, pm.TargetBilling);
        Assert.Equal(1000 / pm.TargetBilling, pm.ProjectRows[0].EngBudget, 6);

        // The mirror: the PM Tools read begins after the press and lands after the failure.
        var fin2 = FinancialsR3OverviewTests.NewVm(out var odbc2);
        var gate2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow2 = false;
        var pm2 = new PmToolsViewModel(new FinancialsService(odbc2, new FinancialsOptions()), async (_, _, _) => { if (slow2) await gate2.Task; return Snap(1000 / odbc2.TargetBillingRate); });
        await pm2.ReloadAsync(false);
        slow2 = true;
        odbc2.TargetBillingRate = 250;
        var reopen = pm2.ReloadAsync(false);
        await Task.Delay(100);
        await fin2.RefreshAsync(forceRefresh: true, CancellationToken.None);
        gate2.SetResult(); await reopen; await Task.Delay(300);
        Assert.Equal(odbc2.TargetBillingRate, pm2.TargetBilling);
        Assert.Equal(1000 / pm2.TargetBilling, pm2.ProjectRows[0].EngBudget, 6);
    }, timeoutSeconds: 120);

    [Fact]
    public void K2_AFailedRereadAfterAGoodRecalculate_KeepsBoxAndBudgetsTogether_AndSaysWhereFinancialsIs() => UiThread.Run(async _ =>
    {
        var odbc = new DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn", Catalog = "NoSuchCatalog" };
        var start = odbc.TargetBillingRate;
        var reads = 0;
        var pm = new PmToolsViewModel(new FinancialsService(odbc, new FinancialsOptions()), (_, _, _) =>
        {
            reads++;
            return reads == 1 ? Task.FromResult(Snap(1000 / odbc.TargetBillingRate)) : Task.FromException<FinancialsSnapshot>(new InvalidOperationException("ODBC connection failed."));
        });
        await pm.ReloadAsync(false);
        odbc.TargetBillingRate = 250;
        typeof(DeltekOdbcOptions).GetMethod("RaiseBudgetRatesSettled", Any)!.Invoke(odbc, null);   // Financials recalculated at 250
        for (var i = 0; i < 100 && reads < 2; i++) await Task.Delay(20);
        await Task.Delay(200);
        Assert.Equal(2, reads);
        Assert.Equal(start, pm.TargetBilling);
        Assert.Equal(1000 / start, pm.ProjectRows[0].EngBudget, 6);
        Assert.Contains("Unable to load data from Deltek", pm.ErrorMessage);
        Assert.Contains("The budgets shown here are still at", pm.ErrorMessage);
        Assert.Contains($"The Financials window is now at", pm.ErrorMessage);
        Assert.Contains("target billing $250/h", pm.ErrorMessage);
        Assert.Contains(FormattableString.Invariant($"target billing ${start:0.##}/h"), pm.ErrorMessage);
    }, timeoutSeconds: 60);

    // ── C6: the YoY Trend's first year is part of a year ──────────────────────────────────────────────────────────────
    [Fact]
    public void C6_YoyTrend_MarksTheFirstYearAsItsMonths_AndSaysWhy()
    {
        HistoricalProjectRow Row(string w, DateTime? opened) => new() { Wbs1 = w, Pm = "Pat", Status = "A", Fee = 100_000, FeeBilled = 50_000, OpenDate = opened };
        // As live on 21 Dec 2026, in small: one stray job dated 2014, then the dates begin in November 2021 (5 jobs or more a month).
        var jobs = new List<HistoricalProjectRow> { Row("90", new DateTime(2014, 7, 30)), Row("3", new DateTime(2022, 3, 1)), Row("4", null), Row("5", null), Row("2", new DateTime(2021, 12, 3)) };
        jobs.AddRange(Enumerable.Range(10, 5).Select(i => Row(i.ToString(), new DateTime(2021, 11, i))));
        var h = new HistoricalAnalyticsViewModel();
        h.SetIdentityLinks(new Dictionary<string, string>(), "", null, true);
        h.SetUtilization(null);
        h.SetRows(jobs);
        h.ApplyQuickPick("everything");
        h.ViewMode = "YoY Trend";
        var first = h.YearTrendRows.Single(r => r.Year == 2021);
        Assert.Equal(2, Get(first, "MonthsCovered"));
        Assert.Equal("2021 (2 mo)", Get(first, "YearText"));
        Assert.Contains("Only 2 months of 2021", (string)Get(first, "YearNote")!);
        Assert.Equal("2022", Get(h.YearTrendRows.Single(r => r.Year == 2022), "YearText"));
        Assert.Contains("The year rows start at November 2021, the first month with 5 or more dated jobs. The opening date is empty on 2 of all 10 client jobs", h.FilterCountText);   // 3-20 (third review)
        Assert.Contains("A row before 2021 is not that year's jobs: 1 job carries an earlier date.", h.FilterCountText);
        var stray = h.YearTrendRows.Single(r => r.Year == 2014);
        Assert.Equal("2014 (stray)", Get(stray, "YearText"));
        Assert.Contains("Deltek holds no opening dates for 2014: this row is only the 1 job that happens to carry one", (string)Get(stray, "YearNote")!);
        Assert.Contains("the 2021 row is 2 months of jobs, not a year", h.FilterCountText);
        // A filter cannot move the first month: with the 2021 jobs filtered to one, the row is still two months.
        h.SearchText = "12";
        Assert.All(h.YearTrendRows.Where(r => r.Year == 2021), r => Assert.Equal(2, Get(r, "MonthsCovered")));
        Assert.Contains("Binding=\"{Binding YearText}\" SortMemberPath=\"Year\"", Src("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml"));
        var tool = Src("Kor.Operations.Mcp", "Tools", "ProjectYoYTrendTool.cs");
        Assert.Contains("openDateCoverage = YearTrendService.OpenDateCoverageNote(projectRows)", tool);
        Assert.Contains("monthsCovered = r.MonthsCovered", tool);
    }

    // ── C9: no "posting lag" text is left ─────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void C9_ThePostingTextsSayWhatTheLiveReadFound()
    {
        const string found = "runs behind its ledgers only inside the running month";
        foreach (var monthsBack in new[] { 2, 3, 5 })
            foreach (var normal in new[] { false, true })
            {
                var label = FinancialPostingPeriodLabels.DeltekPostedThrough(DateTime.Today.AddMonths(-monthsBack), normal);
                Assert.Contains(found, label);
                Assert.Contains($"{monthsBack} months back", label);
                Assert.DoesNotContain("posting lag", label);
                Assert.DoesNotContain("normal close lag", label);
            }
        Assert.Equal("", FinancialPostingPeriodLabels.DeltekPostedThrough(DateTime.Today.AddMonths(-1)));
        Assert.DoesNotContain("GL posting lags", Def("Billed_Net"));
        Assert.Contains("for the running month, because some of it is not yet posted in Deltek", Def("Billed_Net"));   // third review 1-38: a definition holds no dated reading, so it no longer states one as a standing fact
        var window = Src("Kor.Operations.App", "Financials", "FinancialsWindow.xaml");
        Assert.DoesNotContain("Posting runs behind", window);
        Assert.Contains(found, window);
        // Fourth code review, item 3: the forecast bar's tooltip still gave posting as the reason a month is left out of the baseline.
        foreach (var gone in new[] { "being posted", "being-posted", "posting lag", "posting-lag" })   // the whole file, any case: no third copy
            Assert.DoesNotContain(gone, window, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Text=\"⚠ Not fully invoiced yet — excluded from baseline\"", window);
        Assert.DoesNotContain("3-month posting lag at KOR", Src("Kor.Operations.App", "Financials", "Loaders", "RevenueLoader.cs"));
        // 22 Dec: two comments still gave the lag as the reason, and /ask denied it and then called a figure months out of date.
        Assert.DoesNotContain("3 month lag", Src("Kor.Operations.App", "Financials", "Loaders", "RevenueLoader.cs"));
        Assert.DoesNotContain("billing lag", Src("Kor.Operations.App", "Financials", "FinancialsViewModel.cs"));
        var ask = Src("Kor.Operations.Mcp", "Ai", "AskService.cs");
        Assert.DoesNotContain("months out of date", ask);
        Assert.Contains("will miss the overlay: the entries of the current month that GLSummary does not hold yet.", ask);
        Assert.DoesNotContain("~3 months of posting lag", Src("Kor.Operations.Business", "CashFinancialsService.cs"));
        Assert.Contains(found, new BilledFinancialsViewModel(new FinancialsOptions()).ReconciliationTooltip);
    }

    // ── Q8: receivables include GST, said wherever AR sits beside billing ─────────────────────────────────────────────
    [Fact]
    public void Q8_TheGstSentenceIsOnEveryReceivablesTooltip()
    {
        const string gst = "The balances include the GST on the invoices; billings do not.";
        Assert.Equal(gst, Static(typeof(FinancialCaveats), "ArIncludesGstShort"));
        foreach (var tip in new[] { ArWording.HeadlineTip, ArWording.ClientColumnTip, ArWording.ClientTip, ArWording.AgedTip, ArWording.ProjectColumnTip, (string)Static(typeof(ArWording), "Aged90ColumnTip")! })
            Assert.EndsWith(gst, tip);
        var clients = Src("Kor.Operations.App", "Financials", "FinancialsWindow.xaml");
        Assert.Equal(2, clients.Split("{x:Static fin:ArWording.Aged90ColumnTip}").Length - 1);
        Assert.DoesNotContain("ToolTip=\"AR more than 90 days old.", clients);
        Assert.DoesNotContain("Value=\"Open AR more than 90 days old", clients);
        var analytics = Src("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml");
        foreach (var tip in new[] { "Money clients owe us that hasn't been collected yet.", "on this PM's client jobs. Days are counted from the invoice date: no open invoice in Deltek has a due date (one that had would be counted from it).",
                     "on this drafting manager's client jobs. Days are counted from the invoice date: no open invoice in Deltek has a due date (one that had would be counted from it).",
                     "Total outstanding unpaid invoices.", "Total unpaid invoice balances for this project." })
            Assert.Contains(tip + " " + gst, analytics);
        Assert.Contains("Header=\"AR Outstanding\" Binding=\"{Binding ArOutstandingText}\" Width=\"120\" ToolTipService.ToolTip=\"{x:Static finb:FinancialCaveats.ArIncludesGstShort}\"", Src("Kor.Operations.App", "Financials", "MetricDetailWindow.xaml"));
        Assert.Contains("The balances include the GST on the invoices; billings do not", Src("Kor.Operations.Mcp", "Tools", "ArTool.cs"));
    }

    // ── Q6, the banner: read-only, live, opt-in. Prints the GL income accounts of a range and org, by account. ────────
    [LiveFinancialsFact]
    [Trait("Speed", "Slow")]
    [Trait("Kind", "Report")]
    public async Task Live_Q6_TheGlIncomeAccountsBehindTheRevenueTile_ByAccount()
    {
        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var db = $"[{DeltekCatalogValidator.ResolveCatalog(sp.GetRequiredService<DeltekOdbcOptions>().Catalog)}].dbo";
        using var cn = sp.GetRequiredService<VpOdbcDsnFactory>().Create();
        cn.Open();
        var lines = new List<string> { $"LIVE {DateTime.Now:yyyy-MM-dd HH:mm} GLSummary, org CAD, 202601..202611, accounts 4xxx and 8xxx, revenue positive" };
        void Ask(string title, string sql)
        {
            lines.Add("--- " + title);
            try
            {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = 180;
            cmd.CommandText = sql;
            using var r = cmd.ExecuteReader();
            while (r.Read()) lines.Add("    " + string.Join(" | ", Enumerable.Range(0, r.FieldCount).Select(i => Convert.ToString(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)?.Trim())));
            }
            catch (Exception ex) { lines.Add("    NOT CHECKED: " + ex.Message); }
        }
        Ask("account | name | amount", $"SELECT s.Account, MAX(COALESCE(ca.Name, '')), CAST(SUM(-s.Amount) AS decimal(18,2)) FROM {db}.GLSummary s LEFT JOIN {db}.CA ca ON ca.Account = s.Account WHERE s.Period BETWEEN 202601 AND 202611 AND s.Org = 'CAD' AND (LTRIM(s.Account) LIKE '4%' OR LTRIM(s.Account) LIKE '8%') GROUP BY s.Account HAVING SUM(s.Amount) <> 0 ORDER BY s.Account");
        Ask("the five billing accounts | the rest of 4xxx | 8xxx", $"SELECT CAST(SUM(CASE WHEN LEFT(LTRIM(Account),4) IN ('4001','4003','4210','4220','4240') THEN -Amount ELSE 0 END) AS decimal(18,2)), CAST(SUM(CASE WHEN LTRIM(Account) LIKE '4%' AND LEFT(LTRIM(Account),4) NOT IN ('4001','4003','4210','4220','4240') THEN -Amount ELSE 0 END) AS decimal(18,2)), CAST(SUM(CASE WHEN LTRIM(Account) LIKE '8%' THEN -Amount ELSE 0 END) AS decimal(18,2)) FROM {db}.GLSummary WHERE Period BETWEEN 202601 AND 202611 AND Org = 'CAD'");
        Ask("statement table 1500, lines 120, 75, 76, 78: line | account | name | amount (CAD, 202601..202611)", $"SELECT gd.GLGroup, s.Account, MAX(COALESCE(ca.Name, '')), CAST(SUM(-s.Amount) AS decimal(18,2)) FROM {db}.GLSummary s JOIN {db}.GLGroupDetail gd ON gd.TableNo = 1500 AND gd.GLGroup IN (120, 75, 76, 78) AND RIGHT(REPLICATE('0', 13) + s.Account, 13) >= RIGHT(REPLICATE('0', 13) + gd.StartAccount, 13) AND RIGHT(REPLICATE('0', 13) + s.Account, 13) <= RIGHT(REPLICATE('0', 13) + gd.EndAccount, 13) LEFT JOIN {db}.CA ca ON ca.Account = s.Account WHERE s.Period BETWEEN 202601 AND 202611 AND s.Org = 'CAD' GROUP BY gd.GLGroup, s.Account HAVING SUM(s.Amount) <> 0 ORDER BY 1, 2");
        Ask("C6: client jobs' opening dates: first | last | with none | all (PR, WBS2 blank)", $"SELECT MIN(OpenDate), MAX(OpenDate), SUM(CASE WHEN OpenDate IS NULL THEN 1 ELSE 0 END), COUNT(*) FROM {db}.PR WHERE WBS2 = ' ' OR WBS2 = ''");
        // The app's own GL P&L for the same range and org: the lines its Total Revenue counts, and the grand totals.
        try
        {
            var odbc = sp.GetRequiredService<DeltekOdbcOptions>();
            var fin = sp.GetRequiredService<FinancialsOptions>();
            var gl = new GlProfitLossService(odbc, fin);
            var table = GlProfitLossService.DefaultTable(await gl.GetTablesAsync(CancellationToken.None))!;
            foreach (short no in new[] { table.TableNo })
            {
                var res = await gl.BuildProfitLossAsync(no, new DateTime(2026, 1, 1), new DateTime(2026, 11, 1), "CAD", flipSign: true, forceRefresh: true, CancellationToken.None);
                lines.Add($"--- GL P&L tab, table {no}, CAD 202601..202611: section (type) | code line | amount | bucket");
                foreach (DataRow r in res.Table.Rows.Cast<DataRow>().Where(r => (string)r["RowKind"] == "GrandTotal" || Convert.ToString(r[GlProfitLossService.TotalBucketColumn]) == "Income" || (r["LineGroupCode"] is short c && c < 0)))
                    lines.Add($"    {r["RowKind"]} | {r["Section"]} ({r["SectionGroupType"]}) | {r["LineGroupCode"]} {r["LineItem"]} | {res.PeriodColumnNames.Sum(c => r[c] is decimal d ? d : 0m):N2} | {r[GlProfitLossService.TotalBucketColumn]}");
            }
            var jobs = new ProjectAnalyticsService(odbc, fin).LoadProjectRowsSync(CancellationToken.None);
            var cover = YearTrendService.OpenDateCoverage(jobs);
            lines.Add($"--- C6, the app's own Analytics rows: {jobs.Count} jobs; first opening date {cover.Begin:yyyy-MM-dd}; with none {cover.Undated}");
            lines.Add("    " + YearTrendService.OpenDateCoverageNote(jobs));
            foreach (var y in YearTrendService.Build(jobs, null, cover.Begin).OrderBy(y => y.Year)) lines.Add($"    {y.YearText}: {y.ProjectCount} jobs, fee {y.TotalFee:N0}");
            foreach (var g in jobs.Where(j => j.OpenDate.HasValue).GroupBy(j => j.OpenDate!.Value.ToString("yyyy-MM")).OrderBy(g => g.Key).Take(4)) lines.Add($"    first months: {g.Key} {g.Count()} jobs");
        }
        catch (Exception ex) { lines.Add("    NOT CHECKED: " + ex); }
        foreach (var l in lines) _out.WriteLine(l);
        if (Environment.GetEnvironmentVariable("KOR_R3Y_OUT") is { Length: > 0 } path) File.WriteAllLines(path, lines);
    }
}
