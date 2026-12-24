#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;
using Synth = Kor.Operations.Tests.Financials.Executive.SyntheticDeltekData;

namespace Kor.Operations.App.Tests.Financials.ClassChecks;

/// <summary>
/// Class check C1 (board row 10469, office rule 11): EVERY DRILL-DOWN ADDS UP TO THE FIGURE IT OPENS FROM. The class: a
/// detail list opened from a figure is built by a second read or a second rule, so its rows do not add up to the figure
/// the user clicked (Codex 20 Dec: D43 D61 D63 D65 D72 D75 D81 D84 D85 D86 D88).
///
/// ENUMERATES (from the code, so a new one fails the list test until it is given a relation here): the Window types in
/// Kor.Operations.Financials / Kor.Operations.PMTools named *Detail* or *Drill*; GlProfitLossView's *_MouseDoubleClick
/// handlers; every (card, detail list) pair ExecutiveSummaryService.Build fills for a fixture that fills them all, and
/// every MetricDetailVm *Rows parameter; PartnerFinancialsViewModel's grids of PartnerFinancialsFlatRow; the P&amp;L
/// total rows of a synthetic GL table.
///
/// COMPARES, through the production code: Sum - the rows add up to the figure (to the cent, the figure's currency):
/// Executive AR / AR over 60 / backlog / billings / cash accounts / utilization hours / revenue and billing trend rows;
/// the GL P&amp;L section and grand-total drill (BuildContributorRows over the service's own totals); each Partner
/// header against its expanded projects (total, last two months, YoY, every month) and each chart month against the
/// source rows. Count - the rows are as many as the figure says (delivery risk, over budget). Members - the burn alert
/// lists the one project of a one-project portfolio that fires it (D65). Share - NOT a sum: each discipline / team share
/// is of the grid's own total (D85, D88). Period - NOT a sum: the staff drills read the row's [start, end) (D43), the
/// Billed reconciliation covers the selected months (D84, live). Disclosed - rows and figure are at different as-of
/// dates by design and the card says so (cash history, AR trend rows): checked for the saying only.
///
/// DOES NOT COMPARE: the Deltek SQL behind each figure and its drill (a second read can drift from the first; only the
/// P&amp;L Billed and GL month drills are compared live, in DrillSumsToParentLiveTests); the fee breakdown's tie to the
/// Overview row (the window reads Deltek; only its own totals and the hours are checked, D86); the staff drills' SQL and
/// their share base (_staff.PeriodHrs, read in code); the card view models and MetricDetailVm paging (read in code: they
/// pass the lists through unchanged); WPF rendering. A detail list empty or null for this fixture is not enumerated.
///
/// SAME-CLASS FAULTS IT WOULD NOT CATCH: a second Deltek read for a drill that filters differently from the figure's
/// read (e.g. the Executive AR invoice list read with another age rule than the AR totals) - the synthetic data feeds
/// both from one input; a USD row converted at another rate in the Partner chart than in the grid (the chart fixture is
/// CAD only); a drill opened from a control that is neither a *Detail*/*Drill* window, a P&amp;L double-click handler, an
/// Executive card nor a Partner grid (e.g. a new double-click in HistoricalAnalyticsWindow).
///
/// SECOND-READ MODE (class K3 of the third review, 23 Dec 2026: D75, 1-18a, 1-18c, 1-19a). EveryPnlDrill_AfterItsSourceChanged builds
/// each P&amp;L figure on source 1, changes the source (other rates; one more row) and then opens the month: the rows add up to the
/// figure, or the window says they do not. COMPARES the two P&amp;L month drills, and every P&amp;L total of a statement with two
/// sections of one name. DOES NOT COMPARE the pairs of other screens (rows D66b, D86, D87, 3-32a, 1-7, 3-7, 3-10a and 3-10b, in the files
/// of packages 3, 5 and 6: their own row tests hold them). WOULD NOT CATCH a drill whose SQL leaves out a row its figure holds, when
/// both reads leave it out.
/// </summary>
public sealed class DrillSumsToParentTests
{
    // ── 1. The entry points, from the code ──────────────────────────────────────────────────────────────────────────

    /// <summary>Every detail window and the relation this check holds it to.</summary>
    private static readonly IReadOnlyDictionary<string, string> DetailWindows = new Dictionary<string, string>
    {
        ["MetricDetailWindow"] = "Executive cards: ExecutiveDetailLists",
        ["ProjectFinancialDetailWindow"] = "Overview row: D85 shares, D88 team shares, D86 fee breakdown",
        ["StaffHoursDetailWindow"] = "Staff row: D43 period, weeks add up",
        ["ProjectWeekDrillDownWindow"] = "Staff project row: D43 period",
    };

    /// <summary>The P&amp;L double-click handlers (GlProfitLossView) and what checks them.</summary>
    private static readonly IReadOnlyDictionary<string, string> PnlHandlers = new Dictionary<string, string>
    {
        ["BilledPnLGrid_MouseDoubleClick"] = "Billed line -> month -> LoadLedgerTransactionsAsync: live (D75)",
        ["PnLGrid_MouseDoubleClick"] = "GL total -> contributors: offline (D81); GL line -> month -> LoadLineItemTransactionsAsync: live",
    };

    [Fact]
    public void TheDetailWindowsAreTheOnesThisCheckCovers()
    {
        var found = typeof(FinancialsProjectRow).Assembly.GetTypes()
            .Where(t => typeof(System.Windows.Window).IsAssignableFrom(t))
            .Where(t => t.Namespace is "Kor.Operations.Financials" or "Kor.Operations.PMTools")
            .Where(t => t.Name.Contains("Detail", StringComparison.Ordinal) || t.Name.Contains("Drill", StringComparison.Ordinal))
            .Select(t => t.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(DetailWindows.Keys.OrderBy(n => n, StringComparer.Ordinal).ToArray(), found);
    }

    [Fact]
    public void ThePnlDrillHandlersAreTheOnesThisCheckCovers()
    {
        var found = typeof(GlProfitLossView).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName && m.Name.EndsWith("_MouseDoubleClick", StringComparison.Ordinal))
            .Select(m => m.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(PnlHandlers.Keys.OrderBy(n => n, StringComparer.Ordinal).ToArray(), found);
    }

    [Fact]
    public void EveryMetricDetailList_IsOneTheExecutiveCardsCarry()
    {
        // MetricDetailVm's *Rows parameters are the lists a card can open; each must be a list the cards carry, so the
        // Executive enumeration below (which reads the cards) sees it.
        var vmLists = typeof(MetricDetailVm).GetConstructors().SelectMany(c => c.GetParameters())
            .Select(p => p.Name!).Where(n => n.EndsWith("Rows", StringComparison.Ordinal))
            .Select(n => char.ToUpperInvariant(n[0]) + n[1..]).ToHashSet(StringComparer.Ordinal);
        var cardLists = new[] { typeof(ExecutiveKpi), typeof(ExecutiveTrend), typeof(ExecutiveAlert) }
            .SelectMany(t => t.GetProperties()).Where(IsRowList).Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Empty(vmLists.Except(cardLists));
        Assert.Empty(cardLists.Except(vmLists));
    }

    [Fact]
    public void ThePartnerGridsAreTheOnesThisCheckCovers()
    {
        var grids = typeof(PartnerFinancialsViewModel).GetProperties()
            .Where(p => p.PropertyType == typeof(ObservableCollection<PartnerFinancialsFlatRow>))
            .Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "CadRows", "CombinedRows", "UsdRows" }, grids);
    }

    // ── 2. Executive Summary: every card's detail list against its figure (D61, D63, D65) ────────────────────────────

    private sealed record Ctx(ExecutiveSummaryResult R, FinancialsSnapshot Snap, ExecutiveSummaryDeltekData D, UtilizationRow[] Util);

    /// <summary>"Kind|Title|List" -> (relation, finding, check returning the failure or null).</summary>
    private static readonly IReadOnlyDictionary<string, (string Relation, string Finding, Func<Ctx, string?> Check)> ExecutiveDetailLists =
        new Dictionary<string, (string, string, Func<Ctx, string?>)>
        {
            ["Kpi|Cash Position|CashAccountRows"] = ("Sum", "", c => Near(c.D.CashCombinedCadEquivalent,
                Kpi(c, "Cash Position").CashAccountRows!.Sum(a => IsUsa(a.Currency) ? a.Balance * c.D.CashUsdToCadRate : a.Balance))),
            ["Kpi|Cash Position|CashHistoryRows"] = ("Disclosed", "D59", c =>
                Kpi(c, "Cash Position").SubText.Contains("History rows show what the GL summary holds up to each month, without what is only in the ledgers", StringComparison.Ordinal) ? null
                    : "the history rows hold the GL summary only, not the tile; the card does not say so"),
            ["Kpi|AR Outstanding|ArOutstandingRows"] = ("Sum", "", c => Near(c.D.ArFirmwideOutstanding, Kpi(c, "AR Outstanding").ArOutstandingRows!.Sum(r => r.Total))),
            ["Kpi|AR Outstanding|ArInvoiceRows"] = ("Sum", "", c => Near(c.D.ArFirmwideOutstanding, Kpi(c, "AR Outstanding").ArInvoiceRows!.Sum(r => r.Balance))),
            ["Kpi|AR > 60 Days|ArOutstandingRows"] = ("Sum", "D61", c => Near(c.D.ArFirmwideOver60, Kpi(c, "AR > 60 Days").ArOutstandingRows!.Sum(r => r.Total))),
            ["Kpi|AR > 60 Days|ArInvoiceRows"] = ("Sum", "D61", c => Near(c.D.ArFirmwideOver60, Kpi(c, "AR > 60 Days").ArInvoiceRows!.Sum(r => r.Balance))),
            ["Kpi|Backlog|BacklogRows"] = ("Sum", "", c => Near(c.Snap.Headline.TotalUnbilled, Kpi(c, "Backlog").BacklogRows!.Sum(r => r.Backlog))),
            ["Kpi|Billings To Date|BillingsRows"] = ("Sum", "", c => Near(c.Snap.Headline.TotalFeeBilledWithUnposted, Kpi(c, "Billings To Date").BillingsRows!.Sum(r => r.FeeBilledWithUnposted))),
            ["Kpi|Portfolio Delivery Risk|DeliveryRiskRows"] = ("Count", "", c => SameCount(Kpi(c, "Portfolio Delivery Risk").ValueText, Kpi(c, "Portfolio Delivery Risk").DeliveryRiskRows!.Count)),
            ["Kpi|Projects Over Budget|ProjectDrilldownRows"] = ("Count", "", c => SameCount(Kpi(c, "Projects Over Budget").ValueText, Kpi(c, "Projects Over Budget").ProjectDrilldownRows!.Count)),
            ["Kpi|Utilization|UtilizationRows"] = ("Sum", "D58", c =>
                Near(c.D.UtilizationBillableHours30, Kpi(c, "Utilization").UtilizationRows!.Sum(r => r.BillableHours), "billable hours")
                ?? Near(c.D.UtilizationTotalHours30, Kpi(c, "Utilization").UtilizationRows!.Sum(r => r.TotalHours), "total hours")),
            ["Trend|Billings (Invoiced) (latest 1 / 3 periods)|TrendPayerRows"] = ("Sum", "D63", c =>
                Near(c.D.Billed90, Trend(c, "Billings (Invoiced) (latest 1 / 3 periods)").TrendPayerRows!.Sum(r => r.BilledAmount ?? double.NaN), "invoiced, last 3 periods")),
            ["Trend|AR Outstanding (Recent Months)|TrendPayerRows"] = ("Disclosed", "D63", c =>
                Trend(c, "AR Outstanding (Recent Months)").StatusMessage.Contains("as of today", StringComparison.Ordinal) ? null
                    : "the chart is the period-end balance and the rows are open AR today; the card does not say so"),
            ["Trend|Delivery Risk (Critical Count)|DeliveryRiskRows"] = ("Count", "D66", c =>
                Trend(c, "Delivery Risk (Critical Count)").DeliveryRiskRows!.Count == c.Util.Count(u => u.ConfidenceLevel == DeliveryConfidenceLevel.Critical)
                    ? null : "the rows are not the projects critical now"),
            ["Alert|AR > 60 Days|ArOutstandingRows"] = ("Sum", "D61", c => Near(c.D.ArOver60, Alert(c, "AR > 60 Days").ArOutstandingRows!.Sum(r => r.Total))),
            ["Alert|AR > 60 Days|ArInvoiceRows"] = ("Sum", "D61", c => Near(c.D.ArOver60, Alert(c, "AR > 60 Days").ArInvoiceRows!.Sum(r => r.Balance))),
            ["Alert|Projects Over Budget|ProjectDrilldownRows"] = ("Count", "", c => SameCount(Alert(c, "Projects Over Budget").Message, Alert(c, "Projects Over Budget").ProjectDrilldownRows!.Count)),
            ["Alert|Backlog Trend|BacklogRows"] = ("Sum", "", c => Near(c.Snap.Headline.TotalUnbilled, Alert(c, "Backlog Trend").BacklogRows!.Sum(r => r.Backlog), "against the Backlog tile (the alert has no figure)")),
            ["Alert|Billing Lagging Burn|BudgetBurnRows"] = ("Members", "D65", BurnAlertListsTheProjectThatFiresIt),
        };

    [Fact]
    public void EveryExecutiveDetailList_IsInTheTable()
    {
        var c = RichExecutive();
        var found = Pairs(c.R).OrderBy(k => k, StringComparer.Ordinal).ToArray();
        Assert.Equal(ExecutiveDetailLists.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray(), found);
    }

    [Fact]
    public void EveryExecutiveDetailList_AddsUpToItsFigure()
    {
        var c = RichExecutive();
        var present = Pairs(c.R).ToHashSet(StringComparer.Ordinal);
        var failures = new List<string>();
        foreach (var (key, (relation, finding, check)) in ExecutiveDetailLists)
        {
            if (!present.Contains(key)) { failures.Add($"{key} [{relation}] {finding}: the card does not carry this list"); continue; }
            string? why;
            try { why = check(c); }
            catch (Exception ex) { why = ex.GetType().Name + ": " + ex.Message; }
            if (why != null) failures.Add($"{key} [{relation}] {finding}: {why}");
        }
        Assert.True(failures.Count == 0, $"{failures.Count} of {ExecutiveDetailLists.Count} Executive detail lists do not add up:\n" + string.Join("\n", failures));
    }

    // ── 3. GL P&L: every section and grand total against the lines its drill lists (D81) ────────────────────────────

    [Fact]
    public void EveryGlTotal_DrillsToLinesThatAddUpToIt()
    {
        // A revenue group named "Fees" (no "revenue" in its name), an expense, and an unclassified line (type 0).
        var dt = GlTable(
            ("Revenue", 4, "Fees A", 1_000m),
            ("Fees", 4, "Consulting", 500m),
            ("Other Income", 8, "Interest", 20m),
            ("Expenses", 5, "Rent", -300m),
            ("Overhead", 6, "Software", -45m),
            ("Unclassified", 0, "Suspense", 50m));
        GlTotals(dt);

        var totals = dt.Rows.Cast<DataRow>()
            .Where(r => (string)r["RowKind"] is "SectionTotal" or "GrandTotal").ToList();
        Assert.True(totals.Count >= 3, "the service added no total rows");
        var failures = new List<string>();
        foreach (var t in totals)
        {
            var kind = (string)t["RowKind"];
            var line = (string)t["LineItem"];
            var section = (string)t["Section"];
            var drill = GlContributors(dt, kind, line, section);
            var figure = (decimal)t["Current"];
            if (drill != figure)
                failures.Add($"D81 {kind} '{section} / {line}': figure {figure:N2}, drill rows {drill:N2}");
        }
        Assert.True(failures.Count == 0, $"{failures.Count} of {totals.Count} GL total drills do not add up:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void EveryGlTotal_WithTwoSectionsOfOneName_ListsItsOwnLines()   // 1-19a
    {
        var dt = GlTable(("Direct Costs", 5, "Labour", -100m), ("Revenue", 4, "Fees", 900m), ("DC", 6, "Printing", -7m));
        dt.Rows[2]["Section"] = "Direct Costs";       // the same name at another place in the statement
        GlTotals(dt);
        var view = GlView(dt);
        var click = typeof(GlProfitLossView).GetMethod("ContributorRows", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var failures = new List<string>();
        var totals = dt.Rows.Cast<DataRow>().Where(r => (string)r["RowKind"] is "SectionTotal" or "GrandTotal").ToList();
        Assert.Equal(6, totals.Count);
        foreach (var t in totals)
        {
            var rows = ((IEnumerable)click.Invoke(view, new object?[] { t["RowKind"], t["LineItem"], t["Section"], t["SectionSort"] as int? })!).Cast<object>().ToList();
            var sum = rows.Sum(r => (decimal)r.GetType().GetProperty("CurrentRaw")!.GetValue(r)!);
            if (sum != (decimal)t["Current"]) failures.Add($"{t["Section"]} / {t["LineItem"]}: figure {t["Current"]}, its {rows.Count} lines {sum}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
        Assert.Contains("ContributorRows(rowKind, lineItem, section, row[\"SectionSort\"] as int?)", ViewSource(), StringComparison.Ordinal);
    }

    [Fact]
    public void EveryPnlDrill_AfterItsSourceChanged_AddsUpToItsFigure_OrSaysItDoesNot() => FinancialsWindowRenderTests.WithTheApp(() =>   // D75, 1-18a, 1-18c
    {
        var fin = new FinancialsOptions();
        var (first, later) = (FxRates.FixedForTests(1.40), FxRates.FixedForTests(1.50));
        var source = first;                           // what a read of the rates gives now
        var extra = 0m;                               // a row entered after the grid was read
        decimal Cad(FxRates? given) => (100m + extra) * (given ?? source).ForYear(2026).Rate;
        static System.Windows.Controls.DataGrid Grid() => new();
        static System.Windows.Controls.Canvas Canvas() => new();
        static System.Windows.Controls.Primitives.UniformGrid Labels() => new();
        static void Run(System.Threading.Tasks.Task t) { Assert.True(t.IsCompleted, "the fakes end at once"); t.GetAwaiter().GetResult(); }

        var billed = new BilledFinancialsPresenter(new BilledFinancialsService(new DeltekOdbcOptions(), fin), fin, Grid(), Canvas(), new System.Windows.Shapes.Polyline(), Canvas(), Labels(), Labels(),
            build: (_, _, _, _, _) => System.Threading.Tasks.Task.FromResult(new BilledFinancialsResult(new[] { 202611 }, new[] { "Nov" },
                new[] { new BilledLine("Revenue", "Fees", "Detail", 0, 0, new Dictionary<int, decimal> { [202611] = Cad(source) }) }, Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<string>(), 202611,
                new BilledPostedReconciliation(0m, 0m, 0m, 202611)) { Fx = source }),
            drill: (_, _, _, _, fx, _) => System.Threading.Tasks.Task.FromResult((IReadOnlyList<BilledLedgerTransaction>)new[] { BilledRow(Cad(fx)) }));
        Run(billed.RefreshAsync(false));
        Assert.Equal("", billed.ViewModel.ErrorMessage);
        var figure = billed.CurrentResult!.Lines[0].AmountsByPeriod[202611];

        string Opened()
        {
            var rows = billed.LoadDrillAsync("4001", 202611, "Revenue", default).GetAwaiter().GetResult();
            return GlProfitLossView.BilledDrillSubtitle(rows.Count, rows.Sum(r => r.Amount), figure, "CAD");
        }
        Assert.DoesNotContain("NOT EXPLAINED", Opened(), StringComparison.Ordinal);
        source = later;                               // the rate tables changed after the grid was built
        Assert.DoesNotContain("NOT EXPLAINED", Opened(), StringComparison.Ordinal);
        extra = 10m;                                  // and a row was entered
        Assert.Contains($"opened from is {140m:C2}: a difference of {-14m:C2} NOT EXPLAINED", Opened(), StringComparison.Ordinal);
        Assert.Contains("BilledDrillSubtitle(detail.Count, total, periodRow.AmountRaw, basis)", ViewSource(), StringComparison.Ordinal);

        // The posted month: the presenter gives the drill the result's own rates, and the tie says what does not add up (B7).
        FxRates? given = null;
        var posted = new GlProfitLossPresenter(new System.Windows.Controls.Border(), new GlProfitLossService(new DeltekOdbcOptions(), fin), fin, Grid(), Canvas(), new System.Windows.Shapes.Polyline(), Canvas(), Labels(), Labels(),
            drill: (_, _, _, _, _, fx, _) => { given = fx; return System.Threading.Tasks.Task.FromResult((IReadOnlyList<GlProfitLossService.LedgerTransactionDrilldownRow>)new[] { new GlProfitLossService.LedgerTransactionDrilldownRow("AR", 202611, null, "", "", "", "", "", Cad(fx), 1) }); });
        const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var filters = typeof(GlProfitLossPresenter).GetProperty("AppliedFilters", any)!;
        filters.SetValue(posted, Activator.CreateInstance(Nullable.GetUnderlyingType(filters.PropertyType)!, (short)1500, "Income Statement", new DateTime(2026, 11, 1), new DateTime(2026, 11, 30), "", true));
        typeof(GlProfitLossPresenter).GetField("_lastResult", any)!.SetValue(posted, new GlProfitLossService.BuildResult(new DataTable(), new[] { 202611 }, new[] { "Nov" }, Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<string>(), 202611) { Fx = first });
        extra = 0m;
        GlProfitLossService.PostedTie Tie() => GlProfitLossService.TieToPostedLine(posted.LoadDrillAsync(1, 202611, default).GetAwaiter().GetResult(), 140m);
        Assert.True(Tie().Explained, Tie().Summary);
        Assert.Same(first, given);
        extra = 10m;
        Assert.Contains("NOT EXPLAINED", Tie().Summary, StringComparison.Ordinal);
    });

    private static BilledLedgerTransaction BilledRow(decimal amount)
    {
        var ctor = typeof(BilledLedgerTransaction).GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        return (BilledLedgerTransaction)ctor.Invoke(ctor.GetParameters().Select(p => p.Name == "Amount" ? amount
            : p.ParameterType == typeof(string) ? "" : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray());
    }

    private static string ViewSource()
    {
        for (var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = System.IO.Path.Combine(dir.FullName, "Kor.Operations.App", "Financials", "GlProfitLossView.xaml.cs");
            if (System.IO.File.Exists(path)) return System.IO.File.ReadAllText(path);
        }
        throw new System.IO.FileNotFoundException("GlProfitLossView.xaml.cs");
    }

    // ── 4. Partner Financials: each header against its projects, each chart month against the source (D72) ─────────

    [Fact]
    public void EveryPartnerHeader_ExpandsToProjectsThatAddUpToIt()
    {
        var y = DateTime.Today.Year;
        var vm = PartnerVm();
        vm.ApplyRows(new[]
        {
            P("E1", "Pat Smith", "30001", y * 100 + 3, 500m),
            P("E1", "Pat Smith", "30002", y * 100 + 4, 250m),
            P("E1", "Pat Smith", "30002", (y - 1) * 100 + 4, 80m),
            P("E1", "Pat Smith", "30009", y * 100 + 1, 100m),
            P("E1", "Pat Smith", "30009", y * 100 + 2, -100m),   // net-zero project
            P("E2", "Lee Wong", "30003", y * 100 + 5, 300m),
            P("E2", "Lee Wong", "30003", (y - 1) * 100 + 5, 400m),
            P("E3", "Sam Usa", "40001", y * 100 + 6, 1_000m, "USA"),
            P("E3", "Sam Usa", "40002", y * 100 + 6, -50m, "USA"),
        });

        var failures = new List<string>();
        var checkedHeaders = 0;
        foreach (var grid in typeof(PartnerFinancialsViewModel).GetProperties()
                     .Where(p => p.PropertyType == typeof(ObservableCollection<PartnerFinancialsFlatRow>)))
        {
            var rows = (ObservableCollection<PartnerFinancialsFlatRow>)grid.GetValue(vm)!;
            foreach (var header in rows.Where(r => r.IsHeader).ToList())
            {
                if (!header.IsExpanded) vm.TogglePartner(header);
                var idx = rows.IndexOf(header);
                var details = rows.Skip(idx + 1).TakeWhile(r => !r.IsHeader).ToList();
                checkedHeaders++;
                void Cmp(string what, double figure, double drill)
                {
                    if (Math.Abs(figure - drill) > 0.005)
                        failures.Add($"{grid.Name} '{header.Label}' {what}: header {figure:N2}, projects {drill:N2}");
                }
                Cmp("total", header.TotalBilled, details.Sum(d => d.TotalBilled));
                Cmp("last month", header.LastMo, details.Sum(d => d.LastMo));
                Cmp("two months ago", header.TwoMoAgo, details.Sum(d => d.TwoMoAgo));
                Cmp("YoY delta", header.YoyDelta, details.Sum(d => d.YoyDelta));
                for (var m = 0; m < header.MonthlyBilled.Length; m++)
                    Cmp("month " + (m + 1), header.MonthlyBilled[m], details.Sum(d => d.MonthlyBilled[m]));
                vm.TogglePartner(header);
            }
        }
        Assert.True(checkedHeaders >= 3, $"only {checkedHeaders} partner headers were found to check");
        Assert.True(failures.Count == 0, $"{failures.Count} partner drills do not add up:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void EveryPartnerChartMonth_AddsUpToItsSourceRows()
    {
        var y = DateTime.Today.Year;
        var vm = PartnerVm();
        var rows = new[]
        {
            P("E1", "Pat Smith", "30001", y * 100 + 3, 500m),
            P("E2", "Pat Smith", "30002", y * 100 + 3, 200m),        // a second ID with the same name
            P("E3", "Lee Gone", "20001", (y - 3) * 100 + 4, 300m),   // a partner active only three years ago
            P("E1", "Pat Smith", "30001", (y - 2) * 100 + 2, 100m),
            P("E4", "Kim Net", "30005", (y - 1) * 100 + 7, 100m),
            P("E4", "Kim Net", "30005", (y - 1) * 100 + 8, -100m),   // net zero over the year, active each month
        };
        vm.ApplyRows(rows);

        var failures = new List<string>();
        var shown = new HashSet<int>();
        foreach (var bar in vm.MonthBars)
        {
            var period = int.Parse(DateTime.ParseExact(bar.PeriodLabel, "MMM yy", CultureInfo.InvariantCulture).ToString("yyyyMM", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            shown.Add(period);
            var source = (double)rows.Where(r => r.Period == period).Sum(r => r.Amount);
            if (Math.Abs(bar.TotalBilled - source) > 0.005)
                failures.Add($"D72 {bar.PeriodLabel}: chart {bar.TotalBilled:N2}, source rows {source:N2}");
        }
        var first = shown.Count == 0 ? int.MaxValue : shown.Min();
        foreach (var missing in rows.Where(r => r.Period >= first && !shown.Contains(r.Period)).Select(r => r.Period).Distinct())
            failures.Add($"D72 {missing}: billed in the source, no chart month");
        Assert.True(vm.MonthBars.Count > 0, "no chart months");
        Assert.True(failures.Count == 0, $"{failures.Count} chart months do not add up:\n" + string.Join("\n", failures));
    }

    // ── 5. Project detail (from the Overview row): shares of the grid's own total (D85, D88), the fee breakdown (D86) ─

    [Fact]
    public void D85_EveryDisciplineShare_IsOfTheHoursInTheGrid()
    {
        var vmType = typeof(ProjectFinancialDetailWindow).GetNestedType("ProjectFinancialDetailVm", BindingFlags.Public | BindingFlags.NonPublic)!;
        var vm = Activator.CreateInstance(vmType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
            new object[] { new FinancialsProjectRow { EngHrs = 60, DraftHrs = 40, InspHrs = 20 } }, CultureInfo.InvariantCulture)!;
        var rows = ((IEnumerable)vmType.GetProperty("Disciplines")!.GetValue(vm)!).Cast<object>().ToList();
        double Get(object o, string p) => (double)o.GetType().GetProperty(p)!.GetValue(o)!;
        var grid = rows.Sum(r => Get(r, "Hours"));
        Assert.True(grid > 0, "no discipline hours in the grid");
        var failures = rows
            .Where(r => Math.Abs(Get(r, "PercentOfTotal") - Get(r, "Hours") / grid) > 1e-9)
            .Select(r => $"{r.GetType().GetProperty("Discipline")!.GetValue(r)}: {Get(r, "PercentOfTotal"):P1} shown, {Get(r, "Hours") / grid:P1} of the grid's {grid:N1} h")
            .ToList();
        Assert.True(failures.Count == 0, "D85 shares are not of the grid's own total:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void D88_EveryTeamShare_IsOfTheTeamRowsTotal()
    {
        var m = typeof(ProjectFinancialDetailWindow).GetMethod("TeamShares", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.True(m != null, "D88: no TeamShares rule; the team shares are computed inline against the Overview row's total (another read)");
        var rows = ((IEnumerable)m!.Invoke(null, new object[] { new[] { ("Pat Lee", 60.0), ("Pat Lee", 40.0), ("Ann Roe", 25.0) } })!).Cast<object>().ToList();
        double Get(object o, string p) => (double)o.GetType().GetProperty(p)!.GetValue(o)!;
        var total = rows.Sum(r => Get(r, "TotalHours"));
        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.Equal(Get(r, "TotalHours") / total, Get(r, "PercentOfProject"), 9));
    }

    [Fact]
    public void D86_TheFeeBreakdown_KeepsEveryHourAndItsHourlyRowsAddUpToItsHourlyFigure()
    {
        var m = typeof(ProjectFinancialDetailWindow).GetMethod("ClassifyFeeElements", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.True(m != null, "D86: no ClassifyFeeElements rule; the breakdown is classified inline in LoadFeeElementsAsync (Deltek only)");
        var pr = new List<(string Wbs2, string Wbs3, string ChargeType, string RevMethod, double Fee, string Name)>
        {
            ("1.PD", "", "", "", 1_000, "Phase"), ("1.PD", "01", "", "", 0, "Phase task"),
            ("2.CA", "05", "", "", 0, "Ordinary hourly task"), ("X.1", "", "", "", 300, "X header with fee"),
            ("X.1", "01", "", "", 0, "X task, no fee"), ("X.2", "01", "", "", 0, "X hourly"), ("X.2", "02", "", "", 0, "X credit"),
        };
        var rev = new Dictionary<(string, string), double> { [("2.CA", "05")] = 500, [("X.2", "01")] = 200, [("X.2", "02")] = -50 };
        var hrs = new Dictionary<(string, string), double> { [("1.PD", "")] = 3, [("1.PD", "01")] = 10, [("X.2", "01")] = 5, [("", "")] = 7 };
        var t = (ITuple)m!.Invoke(null, new object[] { pr, rev, hrs, 185.0 })!;
        var lists = Enumerable.Range(0, 4).Select(i => ((IEnumerable)t[i]!).Cast<FeeBreakdownRow>().ToList()).ToList();
        var hourlyFigure = (double)t[4]!;
        var hourlyRows = lists[3].Sum(r => r.Revenue);
        Assert.True(Math.Abs((hourlyRows > 0 ? hourlyRows : 0) - hourlyFigure) < 0.005, $"D86 hourly rows {hourlyRows:N2} vs the hourly figure {hourlyFigure:N2}");
        Assert.Equal(rev.Values.Sum(), hourlyRows, 6);   // every hourly task's billing is listed, the credit included
        Assert.Equal(hrs.Values.Sum(), lists.Sum(l => l.Sum(r => r.Hours)), 6);
    }

    // ── 6. Staff Utilization: the drills read the row's period and their weeks add up (D43) ─────────────────────────

    [Fact]
    public void D43_BothStaffDrills_ReadTheRowsPeriod()
    {
        var row = new StaffUtilizationRow { PeriodStart = new DateTime(2026, 11, 21) };
        var end = typeof(StaffUtilizationRow).GetProperty("PeriodEnd");
        Assert.True(end != null, "D43: the staff row has no PeriodEnd; the drills read from PeriodStart to whatever date the data runs to");
        end!.SetValue(row, new DateTime(2026, 12, 19));
        var periodOf = typeof(StaffHoursDetailWindow).GetMethod("PeriodOf", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.True(periodOf != null, "D43: no PeriodOf; each drill picks its own window");
        var (start, endBefore) = ((DateTime, DateTime))periodOf!.Invoke(null, new object[] { row })!;
        Assert.Equal((row.PeriodStart, (DateTime)end.GetValue(row)!), (start, endBefore));
    }

    [Fact]
    public void D43_TheWeeksAddUpToTheHoursInTheRowsPeriod()
    {
        var byWeek = typeof(WeekDetailRow).GetMethod("ByWeek", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.True(byWeek != null, "D43: no shared week bucketing; each drill buckets its own way");
        var start = new DateTime(2026, 11, 21);
        var endBefore = new DateTime(2026, 12, 19);
        var days = new[]
        {
            (new DateTime(2026, 11, 20), 9.0, 0.0),   // before the period
            (new DateTime(2026, 11, 25), 4.0, 0.0),
            (new DateTime(2026, 12, 9), 5.0, 1.0),
            (new DateTime(2026, 12, 14), -2.0, 0.0),  // a correction
            (new DateTime(2026, 12, 19), 8.0, 0.0),   // the end is exclusive
        };
        var weeks = (List<WeekDetailRow>)byWeek!.Invoke(null, new object[] { days, start, endBefore, true })!;
        var inPeriod = days.Where(d => d.Item1 >= start && d.Item1 < endBefore).Sum(d => d.Item2 + d.Item3);
        Assert.Equal(inPeriod, weeks.Sum(w => w.TotalHrs), 6);
    }

    // ── helpers (production code only; the fixtures are the existing SyntheticDeltekData) ──────────────────────────

    private static bool IsRowList(PropertyInfo p)
        => p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)
           && p.Name.EndsWith("Rows", StringComparison.Ordinal);

    private static IEnumerable<string> Pairs(ExecutiveSummaryResult r)
    {
        IEnumerable<string> Of(string kind, object card, string title)
            => card.GetType().GetProperties().Where(IsRowList)
                .Where(p => p.GetValue(card) is ICollection { Count: > 0 })
                .Select(p => $"{kind}|{title}|{p.Name}");
        return r.Kpis.SelectMany(k => Of("Kpi", k, k.Title))
            .Concat(r.Trends.SelectMany(t => Of("Trend", t, t.Title)))
            .Concat(r.Alerts.SelectMany(a => Of("Alert", a, a.Title)));
    }

    private static ExecutiveKpi Kpi(Ctx c, string title) => c.R.Kpis.Single(k => k.Title == title);
    private static ExecutiveTrend Trend(Ctx c, string title) => c.R.Trends.Single(t => t.Title == title);
    private static ExecutiveAlert Alert(Ctx c, string title) => c.R.Alerts.Single(a => a.Title == title);
    private static bool IsUsa(string? s) => string.Equals(s?.Trim(), "USA", StringComparison.OrdinalIgnoreCase);

    private static string? Near(double figure, double rows, string what = "")
        => Math.Abs(figure - rows) < 0.005 ? null : $"figure {figure:N2}, rows {rows:N2} {what}".TrimEnd();

    private static string? SameCount(string figureText, int rows)
    {
        var digits = new string(figureText.TrimStart().TakeWhile(ch => char.IsDigit(ch) || ch == ',').Where(char.IsDigit).ToArray());
        if (digits.Length == 0) return $"the figure '{figureText}' states no count";
        var figure = int.Parse(digits, CultureInfo.InvariantCulture);
        return figure == rows ? null : $"figure says {figure}, {rows} rows";
    }

    private static FinancialsProjectRow Project(string wbs1, string org, double fee, double billed, double unposted,
        double engHrs, double engBudget, double draftHrs, double draftBudget)
        => new()
        {
            Wbs1 = wbs1, Name = "Project " + wbs1, Pm = "PM", Org = org, Fee = fee, FeeBilled = billed, UnpostedFeeBilled = unposted,
            EngHrs = engHrs, EngBudget = engBudget, DraftHrs = draftHrs, DraftBudget = draftBudget,
            PercentBilled = fee > 0.004 ? billed / fee : 0.0,
        };

    private static FinancialsSnapshot Snapshot(params FinancialsProjectRow[] rows)
        => new()
        {
            RefreshedAt = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero),
            Rows = rows.ToList(),
            UsdToCadRate = 1.36,
            Headline = FinancialsHeadlineCalculator.Compute(rows.ToList(), 1.36),
        };

    /// <summary>A fixture that fills every detail list: a USA project, an over-budget one, a critical one, a credit, AR
    /// with a mixed-age project (D61), 251 revenue projects and a billed-only one (D63).</summary>
    private static Ctx RichExecutive()
    {
        var snap = Snapshot(
            Project("P001", "CAD", 100_000, 20_000, 0, 10, 50, 80, 50),      // 90% burn, 20% billed (D65)
            Project("P002", "USA", 50_000, 10_000, 5_000, 120, 100, 0, 0),   // over budget, USD
            Project("P003", "CAD", 1_000, 0, 0, 20, 100, 100, 100),          // critical delivery risk
            Project("P004", "CAD", 80_000, -5_000, 0, 5, 10, 0, 0));          // a credit
        var util = snap.Rows.Select(UtilizationRow.FromProject).ToArray();
        var ar = new[]
        {
            new ArProjectOutstandingRow("P001", "One", "PM", 100, 30, 0, 0, 70, null),
            new ArProjectOutstandingRow("P002", "Two", "PM", 50, 50, 0, 0, 0, null),
        };
        var today = DateTime.Today;
        var invoices = new[]
        {
            new ArInvoiceOutstandingRow("P001", "One", "PM", "I1", "C1", "Client", today.AddDays(-120), today.AddDays(-91), 91, 70),
            new ArInvoiceOutstandingRow("P001", "One", "PM", "I2", "C1", "Client", today.AddDays(-30), today.AddDays(-1), 1, 30),
            new ArInvoiceOutstandingRow("P002", "Two", "PM", "I3", "C2", "Client", today.AddDays(-20), today.AddDays(-10), 10, 50),
        };
        var revenueRows = Enumerable.Range(0, 251).Select(i => new TrendPayerAmountRow($"Q{i:000}", $"Payer {i:000}", 100)).ToList();
        var billedRows = Enumerable.Range(0, 251).Select(i => new TrendPayerAmountRow($"Q{i:000}", $"Payer {i:000}", 80))
            .Append(new TrendPayerAmountRow("Q999", "Billed only", 50)).ToList();
        var deltek = Synth.Default(arProjectRows: ar, arInvoiceRows: invoices, arScopedOutstanding: 150,
                revenue90: revenueRows.Sum(r => r.Amount), billed90: billedRows.Sum(r => r.Amount))
            with { RevenuePayerRows = revenueRows, BilledPayerRows = billedRows };
        var trend = new[]
        {
            new PortfolioTrendPoint(today.AddDays(-14), 2, 1, 1, 4),
            new PortfolioTrendPoint(today.AddDays(-7), 2, 1, 1, 4),
        };
        return new Ctx(ExecutiveSummaryService.Build(snap, trend, util, deltek), snap, deltek, util);
    }

    /// <summary>D65 Members: a one-project portfolio that fires the burn alert must list that project.</summary>
    private static string? BurnAlertListsTheProjectThatFiresIt(Ctx _)
    {
        var snap = Snapshot(Project("P001", "CAD", 100_000, 20_000, 0, 10, 50, 80, 50));
        var r = ExecutiveSummaryService.Build(snap, null, snap.Rows.Select(UtilizationRow.FromProject).ToArray(), Synth.Default());
        var alert = r.Alerts.SingleOrDefault(a => a.Title == "Billing Lagging Burn");
        if (alert == null) return "the one-project portfolio did not fire the alert (fixture)";
        return alert.BudgetBurnRows?.Any(b => b.Wbs1 == "P001") == true
            ? null
            : $"the alert fired on the portfolio of P001 alone but lists {alert.BudgetBurnRows?.Count ?? 0} rows, not P001";
    }

    private static DataTable GlTable(params (string Section, short GroupType, string Line, decimal Current)[] lines)
    {
        var dt = new DataTable("PnL");
        dt.Columns.Add("Section", typeof(string));
        dt.Columns.Add("LineItem", typeof(string));
        dt.Columns.Add("RowKind", typeof(string));
        dt.Columns.Add("LineGroupCode", typeof(short));
        dt.Columns.Add("SectionSort", typeof(int));
        dt.Columns.Add("SectionGroupType", typeof(short));
        dt.Columns.Add("LineSort", typeof(int));
        dt.Columns.Add("IsAllZero", typeof(bool));
        dt.Columns.Add("Current", typeof(decimal));   // the one month column: the totals and the drill both read it
        foreach (var extra in new[] { "Prior", "YTD", "TTM", "PctOfRevenue" })
            dt.Columns.Add(extra, typeof(decimal));
        short code = 1;
        var sections = lines.Select(l => l.Section).Distinct().ToList();
        foreach (var l in lines)
        {
            var r = dt.NewRow();
            r["Section"] = l.Section;
            r["LineItem"] = l.Line;
            r["RowKind"] = "Detail";
            r["LineGroupCode"] = code++;
            r["SectionSort"] = sections.IndexOf(l.Section);
            r["SectionGroupType"] = l.GroupType;
            r["LineSort"] = code;
            r["Current"] = l.Current;
            dt.Rows.Add(r);
        }
        return dt;
    }

    /// <summary>The service's own section and grand totals, with its default income / expense group types.</summary>
    private static void GlTotals(DataTable dt)
    {
        const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        var svc = typeof(GlProfitLossService);
        var income = svc.GetField("DefaultIncomeGroupTypes", S)!.GetValue(null)!;
        var expense = svc.GetField("DefaultExpenseGroupTypes", S)!.GetValue(null)!;
        var cols = new[] { "Current" };
        svc.GetMethod("AddSectionTotals", S)!.Invoke(null, new object[] { dt, cols });
        svc.GetMethod("AddGrandTotals", S)!.Invoke(null, new[] { dt, cols, income, expense });
    }

    /// <summary>The GL view's own contributor drill (BuildContributorRows) over <paramref name="dt"/>, summed.</summary>
    private static decimal GlContributors(DataTable dt, string rowKind, string lineItem, string section)
    {
        const BindingFlags I = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var rows = (IEnumerable)typeof(GlProfitLossView).GetMethod("BuildContributorRows", I)!.Invoke(GlView(dt), new object[] { rowKind, lineItem, section })!;
        return rows.Cast<object>().Sum(r => (decimal)r.GetType().GetProperty("CurrentRaw")!.GetValue(r)!);
    }

    /// <summary>The GL view, not laid out, whose posted drill reads <paramref name="dt"/>.</summary>
    private static object GlView(DataTable dt)
    {
        const BindingFlags I = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var presenter = RuntimeHelpers.GetUninitializedObject(typeof(GlProfitLossPresenter));
        typeof(GlProfitLossPresenter).GetField("_lastResult", I)!.SetValue(presenter,
            new GlProfitLossService.BuildResult(dt, new[] { 202611 }, new[] { "Current" }, Array.Empty<decimal>(),
                Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<string>(), 202611));
        var view = RuntimeHelpers.GetUninitializedObject(typeof(GlProfitLossView));
        // The drill reads the presenter of the grid clicked (_postedDrillPresenter since D79; _presenter before).
        var field = typeof(GlProfitLossView).GetField("_postedDrillPresenter", I) ?? typeof(GlProfitLossView).GetField("_presenter", I)!;
        field.SetValue(view, presenter);
        return view;
    }

    private static PartnerFinancialsViewModel PartnerVm()
        => new(new BilledFinancialsService(new DeltekOdbcOptions(), new FinancialsOptions()), new FinancialsOptions());

    private static BilledFinancialsService.PartnerBilledRevenueRow P(string id, string name, string wbs1, int period, decimal amount, string org = "CAD")
        => new(id, name, wbs1, "Project " + wbs1, period, org, amount);
}

/// <summary>
/// Class check C1, LIVE half (read-only; runs only with KOR_FINANCIALS_RENDER_LIVE=1, one class per run, each test with
/// its own timeout so it fails rather than hangs). The P&amp;L month drills are SQL only Deltek can run, so: for the last
/// closed month (Billed) or each org's latest month with GL lines (GL, which lags), all orgs and each org (CAD, USA, BCC - the P&amp;L org picker's values), every P&amp;L line equals the sum
/// of the rows its month drill returns, through the services the views call (BilledFinancialsService.BuildAsync /
/// LoadLedgerTransactionsAsync with the line's account and section; GlProfitLossService.BuildProfitLossAsync /
/// LoadLineItemTransactionsAsync with the line's group, on the table the presenter picks by default, sign as stored).
/// The drill is compared with the line as built, so it holds whichever sign Other Income takes (D76, not built yet).
/// Also D84: the Billed reconciliation covers the months selected. N1 (row 10464, the all-orgs GL month drill) is fixed
/// and fails like any other mismatch.
/// DOES NOT COMPARE: flipped-sign GL, other GL tables, months other than the last closed one, the Executive and staff
/// drills' SQL. Same-class fault it would miss: a drill that agrees in the last closed month and not in an older one
/// (e.g. a re-posted period).
/// </summary>
[Trait("Kind", "Live")]
[Trait("Speed", "Slow")]
public sealed class DrillSumsToParentLiveTests
{
    private static readonly string?[] Orgs = { null, "CAD", "USA", "BCC" };
    private readonly Xunit.Abstractions.ITestOutputHelper _out;
    public DrillSumsToParentLiveTests(Xunit.Abstractions.ITestOutputHelper output) => _out = output;


    private static (DateTime From, DateTime To, int Period) LastClosedMonth()
    {
        var first = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-1);
        return (first, first.AddMonths(1).AddDays(-1), (first.Year * 100) + first.Month);
    }

    private static T Service<T>(IServiceProvider sp) where T : notnull
        => Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<T>(sp);

    [LiveFinancialsFact]
    public async System.Threading.Tasks.Task LiveBilledPnl_EveryLineEqualsItsMonthDrill()
    {
        using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(10));
        using var sp = Kor.Operations.App.Tests.PMTools.InspectionsWindowRenderTests.BuiltAppServices();
        var svc = Service<BilledFinancialsService>(sp);
        var (from, to, period) = LastClosedMonth();
        var failures = new List<string>();
        var checkedLines = 0;
        foreach (var org in Orgs)
        {
            var result = await svc.BuildAsync(from, to, org, forceRefresh: true, cts.Token);
            foreach (var line in result.Lines.Where(l => l.RowKind == "Detail" && !string.IsNullOrWhiteSpace(l.Account)))
            {
                var figure = line.AmountsByPeriod.TryGetValue(period, out var a) ? a : 0m;
                if (figure == 0m) continue;
                var drill = (await svc.LoadLedgerTransactionsAsync(line.Account!, period, org, line.Section, cts.Token)).Sum(t => t.Amount);
                checkedLines++;
                if (Math.Abs(drill - figure) >= 0.01m)
                    failures.Add($"{org ?? "all orgs"} {period} {line.Section} / {line.LineItem} ({line.Account}): line {figure:N2}, drill {drill:N2}");
            }
        }
        _out.WriteLine($"LIVE Billed P&L {period}, {Orgs.Length} org choices: {checkedLines} lines drilled, {failures.Count} do not add up. Run {DateTime.Now:yyyy-MM-dd HH:mm}.");
        failures.ForEach(_out.WriteLine);
        Kor.Operations.App.Tests.PMTools.LiveReport.RequireSample("Billed P&L lines with an amount in the last closed month", checkedLines, 5);
        Assert.True(failures.Count == 0, $"{failures.Count} of {checkedLines} Billed P&L lines do not equal their month drill (D75 class):\n" + string.Join("\n", failures));
    }

    /// <summary>
    /// P2 (21 Dec): the lines whose ledger rows are unusual - expense and other-income accounts LedgerAR holds (7520, 7970, 7975,
    /// 7995, 8300, 8310) and every USA line, where Deltek keeps second copies it does not post - in every closed month of the
    /// year, not only the last. The other CAD lines are drilled in the last closed month, above.
    /// </summary>
    [LiveFinancialsFact]
    public async System.Threading.Tasks.Task LiveBilledPnl_TheLinesP2Changed_EqualTheirDrillInEveryMonth()
    {
        using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(10));
        using var sp = Kor.Operations.App.Tests.PMTools.InspectionsWindowRenderTests.BuiltAppServices();
        var svc = Service<BilledFinancialsService>(sp);
        var (_, to, _) = LastClosedMonth();
        var from = new DateTime(to.Year, 1, 1);
        var fromLedgerAr = new HashSet<string> { "7520", "7970", "7975", "7995", "8300", "8310" };
        var failures = new List<string>();
        var drilled = 0;
        foreach (var org in new[] { "USA", "CAD" })
        {
            var result = await svc.BuildAsync(from, to, org, forceRefresh: true, cts.Token);
            foreach (var line in result.Lines.Where(l => l.RowKind == "Detail" && !string.IsNullOrWhiteSpace(l.Account) && (org == "USA" || fromLedgerAr.Contains(l.Account![..4]))))
                foreach (var (period, figure) in line.AmountsByPeriod.Where(a => a.Value != 0m))
                {
                    var drill = (await svc.LoadLedgerTransactionsAsync(line.Account!, period, org, line.Section, cts.Token)).Sum(t => t.Amount);
                    drilled++;
                    if (Math.Abs(drill - figure) >= 0.01m) failures.Add($"{org} {period} {line.Section} / {line.LineItem}: line {figure:N2}, drill {drill:N2}");
                }
        }
        _out.WriteLine($"LIVE Billed P&L {from:yyyy-MM} to {to:yyyy-MM}: {drilled} line-months drilled, {failures.Count} do not add up. Run {DateTime.Now:yyyy-MM-dd HH:mm}.");
        Kor.Operations.App.Tests.PMTools.LiveReport.RequireSample("Billed P&L line-months", drilled, 50);
        Assert.True(failures.Count == 0, $"{failures.Count} of {drilled} line-months do not equal their drill:\n" + string.Join("\n", failures));
    }

    /// <summary>P3 (21 Dec): an account on no statement line is a line of the GL P&amp;L, and its month drill adds up to it in every
    /// month of the last 12 closed. When Daler adds 7955 in Deltek there is no such line, and the test says so and passes.</summary>
    [LiveFinancialsFact]
    public async System.Threading.Tasks.Task LiveGlPnl_AnAccountOnNoStatementLine_EqualsItsDrill()
    {
        using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(10));
        using var sp = Kor.Operations.App.Tests.PMTools.InspectionsWindowRenderTests.BuiltAppServices();
        var svc = Service<GlProfitLossService>(sp);
        var table = GlProfitLossService.DefaultTable(await svc.GetTablesAsync(cts.Token))!;
        var (_, to, _) = LastClosedMonth();
        var from = new DateTime(to.Year, to.Month, 1).AddMonths(-11);
        var failures = new List<string>();
        var drilled = 0;
        foreach (var org in new[] { null, "USA" })
        {
            var r = await svc.BuildProfitLossAsync(table.TableNo, from, to, org, flipSign: true, forceRefresh: true, cts.Token);
            foreach (var row in r.Table.Rows.Cast<DataRow>().Where(x => (string)x["RowKind"] == "Detail" && x["LineGroupCode"] is short and < 0))
                for (var i = 0; i < r.Periods.Length; i++)
                {
                    if (row[r.PeriodColumnNames[i]] is not decimal figure || figure == 0m) continue;
                    var drill = (await svc.LoadLineItemTransactionsAsync(table.TableNo, (short)row["LineGroupCode"], r.Periods[i], org, true, cts.Token)).Sum(t => t.Amount);
                    drilled++;
                    _out.WriteLine($"{org ?? "all orgs"} {r.Periods[i]} {row["Section"]} / {row["LineItem"]}: line {figure:N2}, drill {drill:N2}");
                    if (Math.Abs(drill - figure) >= 0.01m) failures.Add($"{org ?? "all orgs"} {r.Periods[i]} {row["LineItem"]}: line {figure:N2}, drill {drill:N2}");
                }
        }
        _out.WriteLine($"LIVE GL P&L: {drilled} months of accounts on no statement line drilled{(drilled == 0 ? " (every account is on a line)" : "")}.");
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    /// <summary>
    /// Ian 21 Dec (#157864): the Billed P&amp;L with no org chosen is CAD + USA (converted at the line's rate) + BCC, every
    /// line in each of the last 12 closed months. It used to add the ledgers' Org-NULL rows (LedgerAP payroll 'PP'), which
    /// no org choice shows. Prints the 12-month Total Expenses and Net Income both ways, and every line that differs.
    /// </summary>
    [LiveFinancialsFact]
    public async System.Threading.Tasks.Task LiveBilledPnl_AllOrgsIsTheSumOfTheThreeOrgs()
    {
        using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(10));
        using var sp = Kor.Operations.App.Tests.PMTools.InspectionsWindowRenderTests.BuiltAppServices();
        var svc = Service<BilledFinancialsService>(sp);
        var rate = (decimal)OrgFx.ParseUsdToCadRate(Service<FinancialsOptions>(sp).BilledUsdToCadRate);
        var (_, to, _) = LastClosedMonth();
        var from = new DateTime(to.Year, to.Month, 1).AddMonths(-11);
        static string Key(BilledLine l) => $"{l.Section} / {l.RowKind} / {(l.RowKind == "Detail" ? l.Account : l.LineItem)}";
        var all = await svc.BuildAsync(from, to, null, forceRefresh: true, cts.Token);
        var sum = new Dictionary<string, (string Label, decimal Amount)[]>();
        foreach (var org in Orgs.Where(o => o != null))
        {
            var factor = org == "USA" ? rate : 1m;
            var r = await svc.BuildAsync(from, to, org, forceRefresh: true, cts.Token);
            foreach (var line in r.Lines)
            {
                if (!sum.TryGetValue(Key(line), out var acc))
                    sum[Key(line)] = acc = all.Periods.Select(_ => (line.LineItem, 0m)).ToArray();
                for (var i = 0; i < all.Periods.Length; i++)
                    acc[i].Amount += (line.AmountsByPeriod.TryGetValue(all.Periods[i], out var a) ? a : 0m) * factor;
            }
        }
        var failures = new List<string>();
        var keys = all.Lines.Select(Key).Union(sum.Keys).Distinct().ToList();
        foreach (var key in keys)
        {
            var allLine = all.Lines.FirstOrDefault(l => Key(l) == key);
            var total12All = 0m; var total12Sum = 0m;
            for (var i = 0; i < all.Periods.Length; i++)
            {
                total12All += allLine != null && allLine.AmountsByPeriod.TryGetValue(all.Periods[i], out var a) ? a : 0m;
                total12Sum += sum.TryGetValue(key, out var s) ? s[i].Amount : 0m;
            }
            if (key.EndsWith("/ GrandTotal / Total Expenses", StringComparison.Ordinal) || key.EndsWith("/ GrandTotal / Net Income", StringComparison.Ordinal))
                _out.WriteLine($"{key}, {all.Periods.First()}-{all.Periods.Last()}: all orgs {total12All:N2}; CAD + USA x {rate} + BCC {total12Sum:N2}");
            for (var i = 0; i < all.Periods.Length; i++)
            {
                var fa = allLine != null && allLine.AmountsByPeriod.TryGetValue(all.Periods[i], out var a) ? a : 0m;
                var fs = sum.TryGetValue(key, out var s) ? s[i].Amount : 0m;
                if (Math.Abs(fa - fs) >= 0.01m)
                {
                    failures.Add($"{key} ({allLine?.LineItem}): 12 months all orgs {total12All:N2}, three orgs {total12Sum:N2}");
                    break;
                }
            }
        }
        _out.WriteLine($"LIVE Billed P&L {all.Periods.First()}-{all.Periods.Last()}: {keys.Count} lines compared, {failures.Count} where all orgs is not CAD + USA + BCC. Run {DateTime.Now:yyyy-MM-dd HH:mm}.");
        failures.ForEach(_out.WriteLine);
        Kor.Operations.App.Tests.PMTools.LiveReport.RequireSample("Billed P&L lines in the last 12 closed months", keys.Count, 5);
        Assert.True(failures.Count == 0, $"{failures.Count} of {keys.Count} Billed P&L lines: all orgs is not CAD + USA + BCC:\n" + string.Join("\n", failures));
    }

    [LiveFinancialsFact]
    public async System.Threading.Tasks.Task LiveGlPnl_EveryLineEqualsItsMonthDrill()
    {
        using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(10));
        using var sp = Kor.Operations.App.Tests.PMTools.InspectionsWindowRenderTests.BuiltAppServices();
        var svc = Service<GlProfitLossService>(sp);
        var tables = new ObservableCollection<GlTableInfo>(await svc.GetTablesAsync(cts.Token));
        var pick = typeof(GlProfitLossPresenter).GetMethod("PickBestDefaultTable", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
        var table = (GlTableInfo)pick.Invoke(null, new object[] { tables })!;
        // Orgs post through different months (21 Dec 2026, GLSummary MAX(Period): CAD and USA 202612, BCC 202206, so a
        // one-month read of 202611 for BCC is refused "GL is posted through 2022-06", correctly), so the month is each
        // org's latest month with GL lines in a five-year read ending at the last closed month.
        var (_, to, _) = LastClosedMonth();
        var from = new DateTime(to.Year, to.Month, 1).AddYears(-5);
        var failures = new List<string>();
        var checkedLines = 0;
        var period = 0;
        foreach (var org in Orgs)
        {
            GlProfitLossService.BuildResult result;
            try { result = await svc.BuildProfitLossAsync(table.TableNo, from, to, org, flipSign: false, forceRefresh: true, cts.Token); }
            catch (InvalidOperationException ex) { _out.WriteLine($"{org ?? "all orgs"}: no posted GL in {from:yyyy-MM} - {to:yyyy-MM}: {ex.Message}"); continue; }
            var detail = result.Table.Rows.Cast<DataRow>().Where(r => (string)r["RowKind"] == "Detail").ToList();
            var latest = Enumerable.Range(0, result.Periods.Length).Reverse()
                .FirstOrDefault(i => detail.Any(r => r[result.PeriodColumnNames[i]] is decimal v && v != 0m), -1);
            _out.WriteLine($"{org ?? "all orgs"}: service's last posted period {result.MaxPostedPeriod}; latest month with GL lines {(latest < 0 ? "none" : result.Periods[latest])}");
            if (latest < 0) continue;
            period = result.Periods[latest];
            var col = result.PeriodColumnNames[latest];
            foreach (var row in result.Table.Rows.Cast<DataRow>().Where(r => (string)r["RowKind"] == "Detail" && r["LineGroupCode"] is short))
            {
                var figure = row[col] is decimal d ? d : 0m;
                if (figure == 0m) continue;
                var group = (short)row["LineGroupCode"];
                var rows = await svc.LoadLineItemTransactionsAsync(table.TableNo, group, period, org, false, cts.Token);
                var drill = rows.Sum(t => t.Amount);
                checkedLines++;
                if (Math.Abs(drill - figure) < 0.01m) continue;
                // Where it breaks: the drill by ledger, and (all orgs) the three single-org drills added up.
                var bySource = string.Join(", ", rows.GroupBy(t => t.Source).Select(g => $"{g.Key} {g.Sum(t => t.Amount):N2}"));
                var perOrg = org != null ? "" : "; CAD+USA+BCC drills " + (await System.Threading.Tasks.Task.WhenAll(Orgs.Where(o => o != null)
                    .Select(o => svc.LoadLineItemTransactionsAsync(table.TableNo, group, period, o, false, cts.Token)))).Sum(x => x.Sum(t => t.Amount)).ToString("N2", CultureInfo.InvariantCulture) + " (USA unconverted)";
                failures.Add($"{org ?? "all orgs"} {period} {row["Section"]} / {row["LineItem"]} (group {group}): line {figure:N2}, drill {drill:N2} [{bySource}{perOrg}]");
            }
        }
        _out.WriteLine($"LIVE GL P&L table {table.Display}, {Orgs.Length} org choices: {checkedLines} lines drilled, {failures.Count} do not add up. Run {DateTime.Now:yyyy-MM-dd HH:mm}.");
        // N1 (row 10464, fixed 21 Dec 2026): the all-orgs drill used to read the ledgers' Org-NULL rows (LedgerAP payroll
        // 'PP' rows), which GLSummary never carries, so 9 lines read double. Every org choice now fails on any mismatch.
        failures.ForEach(_out.WriteLine);
        Kor.Operations.App.Tests.PMTools.LiveReport.RequireSample("GL P&L lines with an amount in each org's latest month", checkedLines, 5);
        Assert.True(failures.Count == 0, $"{failures.Count} of {checkedLines} GL P&L lines do not equal their month drill (D81 class):\n" + string.Join("\n", failures));
    }

    /// <summary>
    /// B7 (row 10464, round 2, 21 Dec 2026): the month in progress and the two before it, flip sign on, as the screen opens.
    /// Every non-zero cell is its ledger rows, or its ledger rows up to a posting run with the later rows named
    /// (<see cref="GlProfitLossService.TieToPostedLine"/>): on 21 Dec GLSummary 202612 was the ledgers' posting runs to 96 for
    /// 85 of 85 account-orgs, and the ledgers ran to 103. A cell no posting run explains fails.
    /// DOES NOT COMPARE: cells of 0 whose ledger rows are all in later runs (nothing to click), flip sign off, BCC.
    /// </summary>
    [LiveFinancialsFact]
    public async System.Threading.Tasks.Task LiveGlPnl_TheRunningMonth_EveryCellIsItsLedgerRowsUpToAPostingRun()
    {
        using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(10));
        using var sp = Kor.Operations.App.Tests.PMTools.InspectionsWindowRenderTests.BuiltAppServices();
        var svc = Service<GlProfitLossService>(sp);
        var table = GlProfitLossService.DefaultTable(await svc.GetTablesAsync(cts.Token))!;
        var first = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var running = (first.Year * 100) + first.Month;
        var failures = new List<string>();
        foreach (var org in new[] { null, "CAD", "USA" })
        {
            var r = await svc.BuildProfitLossAsync(table.TableNo, first.AddMonths(-2), first.AddMonths(1).AddDays(-1), org, flipSign: true, forceRefresh: true, cts.Token);
            int outright = 0, named = 0, cells = 0, runningCells = 0, runningTied = 0;
            foreach (var row in r.Table.Rows.Cast<DataRow>().Where(x => (string)x["RowKind"] == "Detail" && x["LineGroupCode"] is short))
                for (var i = 0; i < r.Periods.Length; i++)
                {
                    if (row[r.PeriodColumnNames[i]] is not decimal figure || figure == 0m) continue;
                    cells++;
                    var tie = GlProfitLossService.TieToPostedLine(
                        await svc.LoadLineItemTransactionsAsync(table.TableNo, (short)row["LineGroupCode"], r.Periods[i], org, true, cts.Token), figure);
                    if (r.Periods[i] == running) { runningCells++; if (tie.Explained) runningTied++; }
                    if (!tie.Explained)
                        failures.Add($"{org ?? "all orgs"} {r.Periods[i]} {row["LineItem"]}: cell {figure:N2}, ledger rows {tie.LedgerTotal:N2}, no posting run explains the {figure - tie.LedgerTotal:N2}");
                    else if (tie.NotYetPostedRows == 0) outright++;
                    else
                    {
                        named++;
                        var later = tie.Rows.Where(x => x.Posted.Length > 0).ToList();
                        _out.WriteLine($"  {org ?? "all orgs"} {r.Periods[i]} {row["LineItem"]}: cell {figure:N2} = posted rows; {later.Count} later entries {tie.NotYetPosted:N2} named (posting runs {later.Min(x => x.PostSeq)}-{later.Max(x => x.PostSeq)}: {string.Join(", ", later.Select(x => x.DocumentNo).Distinct().Take(6))})");
                    }
                }
            _out.WriteLine($"LIVE GL P&L {org ?? "all orgs"} {r.Periods.First()}-{r.Periods.Last()}: {outright + named} of {cells} cells tie ({outright} outright, {named} with the later ledger rows named); month in progress {running}: {runningTied} of {runningCells}. Run {DateTime.Now:yyyy-MM-dd HH:mm}.");
        }
        failures.ForEach(_out.WriteLine);
        Assert.True(failures.Count == 0, $"{failures.Count} GL P&L cells are not their ledger rows up to a posting run:\n" + string.Join("\n", failures));
    }

    [LiveFinancialsFact]
    public async System.Threading.Tasks.Task D84_LiveBilledReconciliation_CoversTheMonthsSelected()
    {
        using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(5));
        using var sp = Kor.Operations.App.Tests.PMTools.InspectionsWindowRenderTests.BuiltAppServices();
        var (_, to, _) = LastClosedMonth();
        var from = new DateTime(to.Year, to.Month, 1).AddMonths(-2);
        var result = await Service<BilledFinancialsService>(sp).BuildAsync(from, to, null, forceRefresh: true, cts.Token);
        var rec = result.Reconciliation;
        int Read(string p) => rec.GetType().GetProperty(p) is { } pi ? (int)pi.GetValue(rec)! : 0;
        _out.WriteLine($"LIVE Billed reconciliation for {result.Periods.Min()}-{result.Periods.Max()}: {Read("FromPeriod")}-{Read("ToPeriod")}");
        Assert.True(Read("FromPeriod") == result.Periods.Min() && Read("ToPeriod") == result.Periods.Max(),
            $"D84: the reconciliation covers {Read("FromPeriod")}-{Read("ToPeriod")}, the selection {result.Periods.Min()}-{result.Periods.Max()}");
    }
}
