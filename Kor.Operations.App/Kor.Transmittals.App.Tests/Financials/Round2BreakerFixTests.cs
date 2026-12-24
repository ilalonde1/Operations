#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using ClosedXML.Excel;
using Kor.Operations.App.Options;
using Kor.Operations.App.Tests.PMTools;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Row 10464, round 2, the breaker's nine findings (B1 to B9), each as the state the reviewer put the screens in
/// (probes: R2BreakerTests in worktree Operations-r2c). Members added by the fixes are reached by name, so the file also
/// builds on the code before the fixes and fails there.
/// COVERS: the view models, the label and export helpers and the workbook cells. DOES NOT COVER: the XAML bindings, the
/// message boxes, the GL drill's SQL (PostSeq is read live by DrillSumsToParentLiveTests) or the clipboard itself.
/// Same-class fault it would miss: another window that keeps budgets built at earlier rates (Analytics warns instead).
/// </summary>
public sealed class Round2BreakerFixTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static object? Call(object target, string name, params object?[] args)
    {
        var type = target as Type ?? target.GetType();
        var m = type.GetMethods(Any).FirstOrDefault(x => x.Name == name && x.GetParameters().Length == args.Length);
        Assert.True(m != null, $"{type.Name}.{name}({args.Length} arguments) is not there");
        return m!.Invoke(m.IsStatic ? null : target, args);
    }

    private static object? Get(object target, string name)
    {
        var p = target.GetType().GetProperty(name, Any);
        Assert.True(p != null, $"{target.GetType().Name}.{name} is not there");
        return p!.GetValue(target);
    }

    private static void Init(object target, string name, object? value)
    {
        var p = target.GetType().GetProperty(name, Any);
        Assert.True(p != null, $"{target.GetType().Name}.{name} is not there");
        p!.SetValue(target, value);
    }

    private static DeltekOdbcOptions NoSource() => new() { Dsn = "kor-test-no-such-dsn", OdbcDsn = "kor-test-no-such-dsn", Catalog = "NoSuchCatalog" };

    private static FinancialsProjectRow Job(string w, string pm, double eng = 10, double budget = 100)
        => new() { Wbs1 = w, Name = "Job " + w, Pm = pm, Org = "CAD", Fee = 1000, EngHrs = eng, EngBudget = budget, DraftBudget = 50, ConstructionType = "Wood" };

    private static FinancialsSnapshot Snap(params FinancialsProjectRow[] rows)
        => new() { RefreshedAt = DateTimeOffset.Now, UsdToCadRate = 1.36, Rows = rows.ToList(), Headline = new() { Projects = rows.Length } };

    /// <summary>Puts a snapshot in the Financials service's cache, as a read of that scope at the rates in force would.</summary>
    private static void Cache(FinancialsService svc, DeltekOdbcOptions odbc, bool hot, FinancialsSnapshot snap)
    {
        void Set(string f, object? v) => svc.GetType().GetField(f, Any)?.SetValue(svc, v);
        Set("_cache", snap); Set("_cacheWatchlistOnly", (bool?)hot); Set("_cacheTargetMode", (bool?)odbc.UseTargetRateBudget);
        Set("_cacheRates", (odbc.EngRate, odbc.DraftRate, odbc.TargetBillingRate, odbc.UseTargetRateBudget));
    }

    private static FinancialsService ServiceOf(FinancialsViewModel vm) => (FinancialsService)typeof(FinancialsViewModel).GetField("_svc", Any)!.GetValue(vm)!;

    private static string TempFile(string name) => Path.Combine(Directory.CreateTempSubdirectory("r2b-").FullName, name);

    private static string CellsOf(string path)
    {
        using var wb = new XLWorkbook(path);
        return string.Join("\n", wb.Worksheet(1).RowsUsed().Select(r => string.Join(" | ", r.CellsUsed().Select(c => c.GetFormattedString()))));
    }

    // ── B7 ──────────────────────────────────────────────────────────────────────────────────────────────────────

    private static GlProfitLossService.LedgerTransactionDrilldownRow Ledger(string document, decimal amount, int postSeq)
    {
        var row = new GlProfitLossService.LedgerTransactionDrilldownRow("AR", 202612, null, document, "", "4001.00", "IN", "", amount, 1);
        Init(row, "PostSeq", postSeq);
        return row;
    }

    /// <summary>Revenue, CAD, December 2026 as Deltek held it on 21 Dec (LedgerAR 4001.00, sign flipped as the screen shows it):
    /// GLSummary 21,100; four ledger rows adding to -2,400; the 23,500 between them is invoice 00043191, posting run 101,
    /// which GLSummary (the runs to 96) did not hold yet.</summary>
    [Fact]
    public void B7_TheGlDrill_NamesTheLedgerRowsThePostedLineDoesNotHoldYet()
    {
        var rows = new[] { Ledger("00043198", 3000m, 69), Ledger("00043196", 1000m, 64), Ledger("00043191", -23500m, 101), Ledger("00043197", 17100m, 66) };
        var tie = Call(typeof(GlProfitLossService), "TieToPostedLine", rows, 21100m)!;
        var shown = ((IEnumerable)Get(tie, "Rows")!).Cast<GlProfitLossService.LedgerTransactionDrilldownRow>().ToList();
        string Posted(GlProfitLossService.LedgerTransactionDrilldownRow r) => (string)Get(r, "Posted")!;
        Assert.True((bool)Get(tie, "Explained")!);
        Assert.Equal(4, shown.Count);
        Assert.Equal(21100m, shown.Where(r => Posted(r).Length == 0).Sum(r => r.Amount));          // the rows of the posted line tie to the cell
        var later = Assert.Single(shown, r => Posted(r).Length > 0);
        Assert.Equal("00043191", later.DocumentNo);
        Assert.Contains("not yet in the posted GL", Posted(later), StringComparison.Ordinal);
        Assert.Equal(-23500m, (decimal)Get(tie, "NotYetPosted")!);
        var words = (string)Get(tie, "Summary")!;
        Assert.Contains("Posted GL line", words, StringComparison.Ordinal);
        Assert.Contains("not yet in the posted GL", words, StringComparison.Ordinal);
        Assert.Same(later, shown[^1]);                                                             // listed after the posted rows

        // A line whose ledger rows add up to it says nothing more than before.
        var whole = Call(typeof(GlProfitLossService), "TieToPostedLine", rows, -2400m)!;
        Assert.Equal(0, (int)Get(whole, "NotYetPostedRows")!);
        Assert.StartsWith("4 grouped entries add up to the posted GL line | Total", (string)Get(whole, "Summary")!, StringComparison.Ordinal);

        // No posting run splits the rows to the line: the difference is said, never hidden.
        var broken = Call(typeof(GlProfitLossService), "TieToPostedLine", rows, 5m)!;
        Assert.False((bool)Get(broken, "Explained")!);
        Assert.Contains("NOT EXPLAINED", (string)Get(broken, "Summary")!, StringComparison.Ordinal);

        // A line with nothing posted yet (GLSummary 0, every row in a later run), as 6110.00 USA was.
        var none = Call(typeof(GlProfitLossService), "TieToPostedLine", new[] { Ledger("a", 500m, 99), Ledger("b", 234.05m, 102) }, 0m)!;
        Assert.True((bool)Get(none, "Explained")!);
        Assert.Equal(2, (int)Get(none, "NotYetPostedRows")!);
    }

    // ── B1 and B5 ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void B1B5_AfterRecalculate_PmToolsRereads_AndTheRatesBoxShowsTheRatesInUse() => UiThread.Run(async _ =>
    {
        var odbc = NoSource();
        var reads = 0;
        var vm = new PmToolsViewModel(new FinancialsService(odbc, new FinancialsOptions()),
            (_, _, _) => { reads++; return Task.FromResult(Snap(Job("1", "Pat", 1, 1000 / odbc.TargetBillingRate))); })
        { EngRate = odbc.EngRate, DraftRate = odbc.DraftRate, TargetBilling = odbc.TargetBillingRate };   // as AppModule fills the box
        await vm.ReloadAsync(false);
        Assert.Equal(1, reads);

        (odbc.EngRate, odbc.DraftRate, odbc.TargetBillingRate) = (400, 500, 100);   // a Recalculate in the Financials window succeeded
        await vm.ReloadAsync(false);                                                 // PM Capacity is opened again
        Assert.Equal(2, reads);
        Assert.Equal(10.0, vm.ProjectRows[0].EngBudget, 1);
        Assert.Equal((400d, 500d, 100d), (vm.EngRate, vm.DraftRate, vm.TargetBilling));

        await vm.ReloadAsync(false);                                                 // nothing changed: no read
        Assert.Equal(2, reads);

        odbc.TargetBillingRate = 250;                                                // the next Recalculate, with the window open
        Call(odbc, "RaiseBudgetRatesSettled");
        for (var i = 0; i < 200 && reads < 3; i++) await Task.Delay(20);
        await vm.ReloadAsync(false);
        Assert.Equal(3, reads);
        Assert.Equal(250d, vm.TargetBilling);
        Assert.Equal(4.0, vm.ProjectRows[0].EngBudget, 1);
    });

    [Fact]
    public void B1B5_AFailedRecalculate_LeavesPmToolsAtTheEarlierRates() => UiThread.Run(async _ =>
    {
        var fin = FinancialsR3OverviewTests.NewVm(out var odbc);
        var reads = 0;
        var pm = new PmToolsViewModel(new FinancialsService(odbc, new FinancialsOptions()), (_, _, _) => { reads++; return Task.FromResult(Snap(Job("1", "Pat"))); });
        await pm.ReloadAsync(false);
        odbc.TargetBillingRate = 250;                                 // the Recalculate click writes the typed rate
        await fin.RefreshAsync(forceRefresh: true, CancellationToken.None);
        Assert.NotEqual("", fin.ErrorMessage);                         // the read failed; R4c puts 185 back
        await Task.Delay(100);
        await pm.ReloadAsync(false);
        Assert.Equal(1, reads);
        Assert.Equal(185d, pm.TargetBilling);
    }, timeoutSeconds: 120);

    [Fact]
    public async Task B1B5_ACachedSnapshot_IsNotReusedAtOtherRates()
    {
        var odbc = NoSource();
        var svc = new FinancialsService(odbc, new FinancialsOptions());
        var cached = Snap(Job("1", "Pat"));
        Cache(svc, odbc, true, cached);
        Assert.Same(cached, await svc.GetSnapshotAsync(false, CancellationToken.None, watchlistOnly: true));
        odbc.TargetBillingRate = 100;
        await Assert.ThrowsAnyAsync<Exception>(() => svc.GetSnapshotAsync(false, CancellationToken.None, watchlistOnly: true));   // it goes to Deltek, which is not there
    }

    // ── B8 and B4 ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void B8B4_DuringAScopeSwitch_TheSummaryTabShowsNothingOfTheScopeBefore_AndNothingIsCopied() => UiThread.Run(async _ =>
    {
        var vm = FinancialsR3OverviewTests.NewVm(out var odbc);
        Cache(ServiceOf(vm), odbc, true, Snap(Job("1", "Pat")));
        await vm.RefreshAsync(false, CancellationToken.None);
        Assert.Single(vm.Rows);
        vm.ShowWatchlistOnly = false;
        var load = vm.RefreshAsync(true, CancellationToken.None);

        // The Executive Summary button is pressed while All active is being read.
        Task tab;
        if (vm.GetType().GetMethod("ShowExecutiveSummaryAsync", Any) is { } show) tab = (Task)show.Invoke(vm, null)!;
        else
        {   // what FinancialsWindow.ShowExecutiveSummary_Click did before the fix
            vm.SectionIndex = 1;
            vm.ExecutiveSummary.SetScope(vm.ShownScopeLabel, vm.Rows.Count);
            tab = vm.ExecutiveSummary.RefreshAsync(false, vm.LastSnapshot, vm.PortfolioTrend.ToArray(), vm.UtilizationRows.ToArray(), CancellationToken.None, vm.ShownScopeKey);
        }
        Assert.Equal(1, vm.SectionIndex);
        Assert.True(vm.IsAllActive);
        Assert.Equal(Visibility.Collapsed, vm.ExecutiveSummary.FiguresVisibility);
        Assert.DoesNotContain("Hot list", vm.ExecutiveSummary.ScopeEcho, StringComparison.Ordinal);

        // B4: Copy Summary has no figures to copy, and its text never states a count nobody read.
        Assert.DoesNotContain("0 projects", vm.ExecutiveSummary.BuildMarkdownSummary(), StringComparison.Ordinal);
        Assert.Null(Call(vm.ExecutiveSummary, "MarkdownSummaryToCopy"));

        await load; await tab;
        // The read failed (no Deltek): the button and the summary are the hot list's again, and it can be copied.
        Assert.False(vm.IsAllActive);
        Assert.Contains("Hot list", vm.ExecutiveSummary.ScopeEcho, StringComparison.Ordinal);
    }, timeoutSeconds: 120);

    [Fact]
    public void B4_ACopiedScopedTile_NamesTheScopeOfItsFigure()
    {
        var summary = FinancialsR3OverviewTests.NewVm(out _).ExecutiveSummary;
        summary.SetScope("Hot list", 1);
        var hot = (string)Call(summary, "ScopeLineFor", "Scoped")!;
        summary.SetScope("All Active", 2);
        var all = (string)Call(summary, "ScopeLineFor", "Scoped")!;
        Assert.Contains("hot list", hot, StringComparison.Ordinal);
        Assert.Contains("1 project)", hot, StringComparison.Ordinal);
        Assert.Contains("all active jobs (2 projects)", all, StringComparison.Ordinal);
        Assert.Equal("", (string)Call(summary, "ScopeLineFor", "")!);          // a firm-wide tile names no scope

        var detail = new MetricDetailVm(MetricKind.Kpi, "Backlog", "$1,000", "", "", "2026-12-21 20:00:00");
        Init(detail, "ScopeLine", hot);
        var copied = detail.ToClipboardText().Split('\n').Select(l => l.TrimEnd()).ToList();
        Assert.Equal(hot, copied[1]);                                          // straight under "KPI: Backlog", above the amount
    }

    // ── B3 ──────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void B3_AnExportOfAFilteredList_SaysTheFilterAndBothCounts() => UiThread.Run(async _ =>
    {
        var jobs = new[] { Job("1", "Pat"), Job("2", "Pat"), Job("3", "Sam"), Job("4", "Lee") };
        var vm = AdversarialRound1StateTests.PmTools(_ => Task.FromResult(Snap(jobs)));
        vm.ShowWatchlistOnly = false;
        await vm.ReloadAsync(true);
        Assert.Equal(vm.ScopeText, (string)Call(typeof(PmToolsExportService), "ScopeLine", (bool?)false, 4)!);   // one helper, one wording
        Assert.DoesNotContain("Filtered", (string)Call(vm, "ExportBasisFor", 4, Get(vm, "UtilizationFilterWords"))!, StringComparison.Ordinal);

        vm.SelectedUtilizationPm = "Sam";
        var listed = vm.UtilizationView.Cast<UtilizationRow>().ToList();
        Assert.Single(listed);
        var basis = (string)Call(vm, "ExportBasisFor", listed.Count, Get(vm, "UtilizationFilterWords"))!;
        Assert.StartsWith("All active jobs: 4. Filtered (PM Sam): 1 of the 4 jobs in scope listed here.", basis, StringComparison.Ordinal);
        var path = TempFile("capacity.xlsx");
        PmToolsExportService.ExportUtilization(path, "Engineering", true, listed, null, vm.UsdToCadRate, basis);
        Assert.Contains("Filtered (PM Sam): 1 of the 4 jobs in scope listed here.", CellsOf(path), StringComparison.Ordinal);

        // PM Groups and the meeting workbook, with My Projects on.
        vm.CurrentUserName = "Lee";
        vm.ShowMyProjectsOnly = true;
        var groups = (string)Get(vm, "GroupsExportBasis")!;
        Assert.Contains("my projects only, PM Lee", groups, StringComparison.Ordinal);
        Assert.Contains("1 of the 4 jobs in scope listed here.", groups, StringComparison.Ordinal);

        // The Financials window's capacity export.
        var fin = FinancialsR3OverviewTests.NewVm(out var odbc);
        fin.ShowWatchlistOnly = false;
        Cache(ServiceOf(fin), odbc, false, Snap(jobs));
        await fin.RefreshAsync(false, CancellationToken.None);
        fin.SelectedUtilizationPm = "Sam";
        var finBasis = (string)Call(fin, "ExportBasisFor", fin.UtilizationView.Cast<UtilizationRow>().Count())!;
        Assert.StartsWith("All active jobs: 4. Filtered (PM Sam): 1 of the 4 jobs in scope listed here.", finBasis, StringComparison.Ordinal);
    }, timeoutSeconds: 120);

    // ── B6 ──────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void B6_ARangeWithTheUnfinishedMonth_SaysSo_WithTheDate_AndIsNeverCalledWholeMonths()
    {
        var today = (DateTime?)new DateTime(2026, 12, 21);
        string Label(params int[] periods) => (string)Call(typeof(PnlPresenterParts), "MonthsLabel", periods, today)!;
        Assert.Equal("Months Oct 2026 - Dec 2026. Dec 2026 is not finished: its figures run to 21 Dec 2026 and will change.", Label(202610, 202611, 202612));
        Assert.Equal("Months Dec 2026 - Dec 2026. Dec 2026 is not finished: its figures run to 21 Dec 2026 and will change.", Label(202612));
        Assert.Equal("Whole months Oct 2026 - Nov 2026.", Label(202610, 202611));
        Assert.Equal("Months Jan 2027 - Feb 2027. These months have not begun.", Label(202701, 202702));
        Assert.Equal("Months Nov 2026 - Jan 2027. Dec 2026 is not finished: its figures run to 21 Dec 2026 and will change. The months after it have not begun.", Label(202611, 202612, 202701));

        // Today's month, on today's clock, through the label both presenters call.
        var now = (DateTime.Today.Year * 100) + DateTime.Today.Month;
        Assert.DoesNotContain("Whole months", (string)Call(typeof(PnlPresenterParts), "MonthsLabel", new[] { now }, null)!, StringComparison.Ordinal);

        // The workbook: one more cell in the filter row, only when the range is not all finished months.
        var filter = ((IEnumerable<(string, string)>)Call(typeof(PnlPresenterParts), "UnfinishedMonthFilter", new[] { 202612 }, today)!).ToList();
        Assert.Equal(("Not whole months", "Dec 2026 is not finished: its figures run to 21 Dec 2026 and will change."), Assert.Single(filter));
        Assert.Empty((IEnumerable<(string, string)>)Call(typeof(PnlPresenterParts), "UnfinishedMonthFilter", new[] { 202611 }, today)!);
        var path = TempFile("pnl.xlsx");
        PnlPresenterParts.ExportToExcel(path, new PnlPresenterParts.ExportSnapshot(), "Billed", new[] { ("From", "2026-12-01"), ("To", "2026-12-31") }.Concat(filter).ToArray());
        Assert.Contains("From | 2026-12-01 | To | 2026-12-31 | Not whole months | Dec 2026 is not finished: its figures run to 21 Dec 2026 and will change.", CellsOf(path), StringComparison.Ordinal);

        // The dictionary no longer calls every range "whole months".
        var words = FinancialMetricDefinitions.TryGetTooltipText("GlPnL_DateRange") ?? "";
        Assert.Contains("only when every month in the range has ended", words, StringComparison.Ordinal);
    }

    // ── B2 ──────────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("PmTools_EngHoursRemaining")]
    [InlineData("PmTools_DraftHoursRemaining")]
    public void B2_HoursRemaining_NamesTheScopeInForce_NotAllActiveProjects(string key)
    {
        var text = FinancialMetricDefinitions.TryGetTooltipText(key);
        Assert.NotNull(text);
        Assert.DoesNotContain("across all active projects", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("across all projects", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("hot-list", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("All active", text, StringComparison.Ordinal);
    }

    // ── B9 ──────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void B9_BilledPnl_AMonthNotBegunIsBlank_AndNoPercentOnAPriorMonthOfZeroOrLess()
    {
        static int P(DateTime d) => (d.Year * 100) + d.Month;
        var t = DateTime.Today;
        int before = P(t.AddMonths(-2)), last = P(t.AddMonths(-1)), now = P(t), next = P(t.AddMonths(1));
        var names = new[] { "M-2", "M-1", "M", "M+1" };
        BilledFinancialsResult Result(decimal feesNextMonth) => new(new[] { before, last, now, next }, names, new List<BilledLine>
        {
            new("Revenue", "Fees", "Detail", 10, 1, new Dictionary<int, decimal> { [before] = 100m, [last] = 150m, [now] = 50m, [next] = feesNextMonth }, "4001.00"),
            new("Summary", "Total Revenue", "GrandTotal", -1, 1, new Dictionary<int, decimal> { [before] = 100m, [last] = 150m, [now] = 50m, [next] = feesNextMonth }),
            new("Summary", "Net Income", "GrandTotal", -1, 2, new Dictionary<int, decimal> { [before] = -50m, [last] = -100m, [now] = -20m, [next] = 0m }),
        }, new[] { 0m, 0m, 0m, 0m }, new[] { 0m, 0m, 0m, 0m }, new[] { 0m, 0m, 0m, 0m }, names, now, null!);
        var presenter = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(BilledFinancialsPresenter));
        typeof(BilledFinancialsPresenter).GetField("_financialsOptions", Any)!.SetValue(presenter, new FinancialsOptions());
        DataTable Table(BilledFinancialsResult r) => (DataTable)typeof(BilledFinancialsPresenter).GetMethod("BuildDataTable", Any)!.Invoke(presenter, new object[] { r })!;

        var table = Table(Result(0m));
        var rows = table.Rows.Cast<DataRow>().ToList();
        Assert.All(rows, r => Assert.Equal(DBNull.Value, r["M+1"]));           // not begun, nothing in it: no $0
        Assert.All(rows, r => Assert.IsType<decimal>(r["M"]));                 // the month in progress keeps its figures
        var fees = rows.Single(r => (string)r["LineItem"] == "Fees");
        var net = rows.Single(r => (string)r["LineItem"] == "Net Income");
        Assert.Equal(150m, fees["Current"]);                                   // Current is the last finished month
        Assert.Equal(0.5m, fees["MoMPct"]);
        Assert.Equal(-50m, net["MoM"]);
        Assert.Equal(DBNull.Value, net["MoMPct"]);                             // a loss of 100 after a loss of 50 read +100.0%

        var path = TempFile("billed.xlsx");
        PnlPresenterParts.ExportToExcel(path, PnlPresenterParts.BuildExportSnapshot(table, names, false), "Billed", new[] { ("From", "x") });
        using (var wb = new XLWorkbook(path))
        {
            var ws = wb.Worksheet(1);
            var head = ws.CellsUsed().Single(c => c.GetString() == "M+1");
            for (var r = 1; r <= 3; r++)
                Assert.Equal("—", ws.Cell(head.Address.RowNumber + r, head.Address.ColumnNumber).GetString());
            Assert.Equal(50d, ws.Cell(head.Address.RowNumber + 1, head.Address.ColumnNumber - 1).GetDouble());
        }

        // An amount dated in a month not begun is still shown.
        Assert.All(Table(Result(25m)).Rows.Cast<DataRow>(), r => Assert.IsType<decimal>(r["M+1"]));
    }
}
