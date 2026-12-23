#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using ClosedXML.Excel;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Kor.Operations.Services;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Row 10464 (fin-r2f, Ian 21 Dec #157864): what the Billed and the GL P&amp;L presenters produce, for fixed synthetic
/// results, compared line by line with a golden text written from the code BEFORE the two presenters were merged
/// (fin-audit-fixes 0ae462b8). The merge may change how the presenters are built, not what they show. Since then the golden
/// text changed only where Ian or round 3 of the audit (fin-r3i, 21 Dec) changed what is shown: the bars' opacity; the net
/// line's points (on the bars' scale); the org, currency, whole months, Other Income and the signs named in the labels, the
/// Ask-AI text and the workbook's second row; and, 22 Dec 2026 (row 10464), what could not be read: the names wrap, the month
/// columns are 128 wide on screen and 19 in the workbook, and the workbook's headings are white on slate; and (row 10707) the
/// workbook's notes stand under the table, with one line above the headings that says so; (row 10707) a month is headed "Jan-26"
/// without the period number, so its workbook column is 14 wide, and the workbook's assumptions are one to a line; and (row 10707,
/// F14) the MoM % and % Rev cells are written by PercentText, so a share that rounds to nothing is not "-0.0%"; and (row 10707,
/// the second look, 23 Dec) the GL workbook's second row names the statement first, in words, and "Signs" in place of "Flip Sign".
///
/// COMPARES, per presenter, for three results (mixed signs over four months; a flat trend; a one-month zero trend) and
/// then after the stale-data clear: the summary cards and labels (ApplySummary); the Ask-AI context text with its trend
/// blocks (AppendTrendBlock); the grid's columns (header text, the info icon's tooltip key and styles, width, every
/// cell template's element tree: alignment, margin, trimming, each binding's path, StringFormat and converter), the
/// converters' output on sample values, the grouping, sorting and Hide-zeros filter, and every row and cell of the
/// view in order (BindGrid, the Billed table and its executive columns); every child of the two trend canvases (type,
/// left, top, width, height, radii, fill colour, brush and element opacity, z-order; the sparkline's points); the two
/// label grids (column count, text, size, colour, alignment, margin); the Excel workbook with Hide zeros on and off
/// (sheet name, frozen rows, every cell of the used range: value, bold, size, fill, bottom border, number format; the
/// table's range and theme; the widths of the money columns).
/// DOES NOT COMPARE: anything WPF layout decides (no window is shown; ActualWidth is set by one Arrange on the net-trend
/// canvas and left 0 on the other), whether a brush is frozen, the AdjustToContents widths of workbook columns 1-2, the
/// save dialog's file name and the message boxes (read in code), the async load, Cancel and mode switching (read in code).
/// A same-class fault it would NOT catch: a style resource that changes how a header looks without changing which style
/// is set, or a difference that only shows at a canvas width other than the two used here.
/// </summary>
public sealed class PnlPresenterDifferentialTests
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [Fact]
    public void TheBilledPresenter_ShowsWhatItShowedBeforeTheMerge() => CompareWithGolden("billed", OnSta(() => DumpBilled(withWorkbooks: true)));

    [Fact]
    public void TheGlPresenter_ShowsWhatItShowedBeforeTheMerge() => CompareWithGolden("gl", OnSta(() => DumpGl(withWorkbooks: true)));

    /// <summary>The one change the merge makes, Ian 21 Dec (#157864): the Billed net-trend bars at the GL screen's 0.55
    /// opacity (they were 1.0). The golden billed.txt changed in exactly those lines, nothing else.</summary>
    [Fact]
    public void TheNetTrendBars_AreAt055Opacity_OnBothScreens()
    {
        foreach (var (name, dump) in new[] { ("billed", OnSta(() => DumpBilled(withWorkbooks: false))), ("gl", OnSta(() => DumpGl(withWorkbooks: false))) })
        {
            var bars = NetTrendBars(dump);
            Assert.True(bars.Count >= 7, $"{name}: only {bars.Count} net-trend bars drawn (the scenarios draw 4 + 3)");
            var wrong = bars.Where(b => !b.Contains("@0.55 ", StringComparison.Ordinal)).ToList();
            Assert.True(wrong.Count == 0, $"{name}: {wrong.Count} of {bars.Count} net-trend bars are not at 0.55 opacity, e.g. {wrong.FirstOrDefault()}");
        }
    }

    // ── row 10464 follow-ups (fin-r2f, the lead 21 Dec: Ian's yes to clearing the stale bars, and the four smaller findings) ──

    /// <summary>Ian 21 Dec: a failed load or an invalid range clears the trend bars with the cards and the grid (D78's
    /// class). They used to stay drawn: both chart methods returned on an empty series before clearing.</summary>
    [Fact]
    public void AClear_RemovesTheTrendBars_OnBothScreens()
    {
        string Cleared(bool billed) => OnSta(() =>
        {
            var s = new Screen();
            object p = billed ? NewBilled(s) : NewGl(s);
            Invoke(p, "BindGrid", billed ? BilledResult(Scenarios[0].T, mixed: true) : GlResult(Scenarios[0].T, mixed: true));
            Invoke(p, "ClearStaleData");
            return $"net: {string.Join(",", s.NetCanvas.Children.Cast<UIElement>().Select(e => e.GetType().Name))} ({s.NetLine.Points.Count} points); " +
                   $"revexp: {s.RevExpCanvas.Children.Count} children";
        });
        Assert.Equal("net: Polyline (0 points); revexp: 0 children", Cleared(billed: true));
        Assert.Equal("net: Polyline (0 points); revexp: 0 children", Cleared(billed: false));
    }

    /// <summary>Codex second review 21 Dec: the net line ran on its own scale (lowest month at the bottom), so 100 then 110
    /// started at the bottom although both were gains. It now passes through the end of each month's bar.</summary>
    [Fact]
    public void TheNetLine_RunsThroughTheEndOfEachBar()
    {
        var faults = OnSta(() =>
        {
            var s = new Screen();
            var values = new[] { 100m, 110m, -60m };
            new PnlCharts(s.NetCanvas, s.NetLine, s.RevExpCanvas, s.NetLabels, s.RevExpLabels).Show(values, values, values, new[] { "a", "b", "c" });
            var bars = s.NetCanvas.Children.OfType<Rectangle>().ToList();
            var list = new List<string>();
            for (var i = 0; i < bars.Count; i++)
            {
                var edge = values[i] >= 0 ? Canvas.GetTop(bars[i]) : Canvas.GetTop(bars[i]) + bars[i].Height;
                var centre = Canvas.GetLeft(bars[i]) + (bars[i].Width / 2);
                var at = s.NetLine.Points[i];
                if (Math.Abs(at.X - centre) > 0.001 || Math.Abs(at.Y - edge) > 0.001)
                    list.Add($"{V(values[i])}: line {N(at.X)},{N(at.Y)} bar {N(centre)},{N(edge)}");
            }
            return bars.Count + " bars; " + string.Join("; ", list);
        });
        Assert.Equal("3 bars; ", faults);
    }

    /// <summary>Codex second review 21 Dec, P1: "Both" copies the sign from the Posted screen's view model. Before Posted was
    /// ever opened that was false, not the configured sign, so posted net income showed reversed.</summary>
    [Theory]
    [InlineData("true", true)]
    [InlineData("", false)]
    public void TheGlSign_IsTheConfiguredOne_BeforeTheScreenIsOpened(string setting, bool expected)
        => Assert.Equal(expected, new GlProfitLossViewModel(new FinancialsOptions { PnLGlFlipSign = setting }).FlipSign);

    /// <summary>Codex second review 21 Dec, P2: a first load cancelled during the table lookup (the user switched back to
    /// Billed) went on to load and write the shared grid. Cancelled, it now stops and says nothing. Offline the lookup
    /// fails, so this sees the writes after it, not a real late result.</summary>
    [Fact]
    public void AFirstGlLoad_CancelledDuringTheTableLookup_WritesNothing()
    {
        var error = OnSta(() =>
        {
            var p = NewGl(new Screen());
            var load = p.InitializeAsync();
            p.Cancel();
            try { load.GetAwaiter().GetResult(); } catch (Exception ex) { return "threw " + ex.GetType().Name; }
            return p.ViewModel.ErrorMessage;
        });
        Assert.Equal("", error);
    }

    /// <summary>A GL result with no months leaves no cards from the previous load (ApplySummary returned before setting them).</summary>
    [Fact]
    public void GlCards_FromThePreviousLoad_AreCleared_WhenAResultHasNoMonths()
    {
        var cards = OnSta(() =>
        {
            var vm = new GlProfitLossViewModel(new FinancialsOptions());
            vm.ApplySummary(GlResult(Scenarios[0].T, mixed: true), "CAD");
            var empty = GlResult(Scenarios[0].T, mixed: true) with { Periods = Array.Empty<int>(), PeriodColumnNames = Array.Empty<string>(), MaxPostedPeriod = 202604 };
            vm.ApplySummary(empty, "CAD");
            return $"[{vm.SummaryRevenue}] [{vm.SummaryExpenses}] [{vm.SummaryNet}] [{vm.SummaryMargin}] posted={vm.MaxPostedPeriod}";
        });
        Assert.Equal("[] [] [] [] posted=202604", cards);
    }

    /// <summary>With no billed month the Billed as-of label starts with its months, not a space.</summary>
    [Fact]
    public void BilledAsOfLabel_HasNoLeadingSpace_WhenNothingIsBilled()
    {
        var label = OnSta(() =>
        {
            var vm = new BilledFinancialsViewModel(new FinancialsOptions());
            vm.ApplySummary(BilledResult(Scenarios[1].T, mixed: false), "CAD");
            return vm.AsOfLabel;
        });
        Assert.Equal("Whole months Jan 2026 - Jan 2026. Org CAD, amounts in CAD.", label);
    }

    /// <summary>A second load on the same grid shows its rows in SectionSort, LineSort order, as the first did. The GL
    /// table below holds its rows out of that order on purpose; the Billed lines are reversed.</summary>
    [Fact]
    public void ASecondLoad_ShowsTheRowsInSectionAndLineOrder_OnBothScreens()
    {
        const string sorted = "Fees,Total Revenue,Salaries,Total Salaries,Total Expenses,Net Income";
        string Order(bool billed) => OnSta(() =>
        {
            var s = new Screen();
            object p = billed ? NewBilled(s) : NewGl(s);
            Invoke(p, "BindGrid", billed ? BilledResult(Scenarios[1].T, mixed: false) : GlResult(Scenarios[1].T, mixed: false));
            object second = billed
                ? BilledResult(Scenarios[0].T, mixed: true) is var b ? b with { Lines = b.Lines.Reverse().ToArray() } : null!
                : GlResult(Scenarios[0].T, mixed: true);
            Invoke(p, "BindGrid", second);
            var view = (ICollectionView)s.Grid.ItemsSource;
            return string.Join(",", view.Cast<object>().OfType<DataRowView>().Select(r => r["LineItem"]));
        });
        Assert.Equal(sorted, Order(billed: true));
        Assert.Equal(sorted, Order(billed: false));
    }

    // ── the inputs ──────────────────────────────────────────────────────────────────────────────────────────────

    private static readonly int[] Months4 = { 202601, 202602, 202603, 202604 };
    private static readonly string[] Names4 = { "Jan-26 (202601)", "Feb-26 (202602)", "Mar-26 (202603)", "Apr-26 (202604)" };

    private sealed record Trends(decimal[] Net, decimal[] Rev, decimal[] Exp, string[] Labels);

    private static readonly (string Name, Trends T)[] Scenarios =
    {
        ("mixed", new Trends(new[] { 60m, 70m, -60m, -10m }, new[] { 100m, 120m, 0m, -10m }, new[] { 40m, 50m, 60m, 0m }, new[] { "Jan", "Feb", "Mar", "Apr" })),
        ("flat", new Trends(new[] { 5m, 5m, 5m }, new[] { 0m, 0m, 0m }, new[] { 0m, 0m, 0m }, new[] { "A", "B", "C" })),
        ("one-zero", new Trends(new[] { 0m }, new[] { 7m }, new[] { 3m }, new[] { "May" })),
    };

    private static Dictionary<int, decimal> By(params decimal[] v)
    {
        var d = new Dictionary<int, decimal>();
        for (var i = 0; i < v.Length; i++) d[Months4[i]] = v[i];
        return d;
    }

    private static BilledFinancialsResult BilledResult(Trends t, bool mixed) => new(
        Periods: mixed ? Months4 : new[] { 202601 },
        PeriodColumnNames: mixed ? Names4 : new[] { Names4[0] },
        Lines: mixed
            ? new[]
            {
                new BilledLine("Revenue", "Fees", "Detail", 0, 0, By(100m, 120m, 0m, -10m), "4001"),
                new BilledLine("Revenue", "Total Revenue", "GrandTotal", 0, 99, By(100m, 120m, 0m, -10m)),
                new BilledLine("Expenses", "Salaries", "Detail", 1, 0, By(40m, 50m, 60m, 0m), "6000"),
                new BilledLine("Expenses", "Unused", "Detail", 1, 1, By(0m, 0m, 0m, 0m), "6100"),
                new BilledLine("Expenses", "Total Salaries", "SectionTotal", 1, 50, By(40m, 50m, 60m, 0m)),
                new BilledLine("Expenses", "Total Expenses", "GrandTotal", 1, 99, By(40m, 50m, 60m, 0m)),
                new BilledLine("Net", "Net Income", "GrandTotal", 2, 0, By(60m, 70m, -60m, -10m)),
            }
            : new[]
            {
                new BilledLine("Revenue", "Total Revenue", "GrandTotal", 0, 99, By(50m)),
                new BilledLine("Expenses", "Total Expenses", "GrandTotal", 1, 99, By(50m)),
                new BilledLine("Net", "Net Income", "GrandTotal", 2, 0, By(0m)),
            },
        NetIncomeTrendValues: t.Net,
        RevenueTrendValues: t.Rev,
        ExpenseTrendValues: t.Exp,
        TrendLabels: t.Labels,
        MaxBilledPeriod: mixed ? 202603 : null,
        Reconciliation: mixed ? new BilledPostedReconciliation(210m, 200m, 10m, 202603, 202601, 202604) : new BilledPostedReconciliation(0m, 0m, 0m, null));

    private static GlProfitLossService.BuildResult GlResult(Trends t, bool mixed)
    {
        var names = mixed ? Names4 : new[] { Names4[0] };
        var dt = new DataTable("GlPnL");
        dt.Columns.Add("Section", typeof(string));
        dt.Columns.Add("LineItem", typeof(string));
        dt.Columns.Add("RowKind", typeof(string));
        dt.Columns.Add("LineGroupCode", typeof(short));
        dt.Columns.Add("SectionSort", typeof(int));
        dt.Columns.Add("SectionGroupType", typeof(short));
        dt.Columns.Add("LineSort", typeof(int));
        dt.Columns.Add("IsAllZero", typeof(bool));
        foreach (var n in names) dt.Columns.Add(n, typeof(decimal));
        foreach (var c in new[] { "Current", "Prior", "MoM", "MoMPct", "YTD", "TTM", "PctOfRevenue" }) dt.Columns.Add(c, typeof(decimal));

        void Row(string section, string item, string kind, short group, int sectionSort, int lineSort, decimal[] amounts, decimal?[] exec)
        {
            var r = dt.NewRow();
            r["Section"] = section; r["LineItem"] = item; r["RowKind"] = kind; r["LineGroupCode"] = group;
            r["SectionSort"] = sectionSort; r["SectionGroupType"] = (short)1; r["LineSort"] = lineSort;
            r["IsAllZero"] = amounts.All(a => a == 0m);
            for (var i = 0; i < names.Length; i++) r[names[i]] = amounts[i];
            var cols = new[] { "Current", "Prior", "MoM", "MoMPct", "YTD", "TTM", "PctOfRevenue" };
            for (var i = 0; i < cols.Length; i++) r[cols[i]] = exec[i].HasValue ? exec[i]!.Value : DBNull.Value;
            dt.Rows.Add(r);
        }

        if (mixed)
        {
            // Out of display order on purpose: the view sorts by SectionSort, LineSort.
            Row("Expenses", "Salaries", "Detail", 6000, 1, 0, new[] { -40m, -50m, -60m, 0m }, new decimal?[] { -60m, -50m, -10m, 0.2m, -150m, null, -60m });
            Row("Revenue", "Fees", "Detail", 4001, 0, 0, new[] { 100m, 120m, 0m, -10m }, new decimal?[] { 0m, 120m, -120m, -1m, 220m, null, null });
            Row("Revenue", "Total Revenue", "GrandTotal", 0, 0, 99, new[] { 100m, 120m, 0m, -10m }, new decimal?[] { 0m, 120m, -120m, -1m, 220m, null, null });
            Row("Expenses", "Unused", "Detail", 6100, 1, 1, new[] { 0m, 0m, 0m, 0m }, new decimal?[] { 0m, 0m, 0m, null, 0m, null, null });
            Row("Expenses", "Total Salaries", "SectionTotal", 0, 1, 50, new[] { -40m, -50m, -60m, 0m }, new decimal?[] { -60m, -50m, -10m, 0.2m, -150m, null, null });
            Row("Expenses", "Total Expenses", "GrandTotal", 0, 1, 99, new[] { -40m, -50m, -60m, 0m }, new decimal?[] { -60m, -50m, -10m, 0.2m, -150m, null, null });
            Row("Net", "Net Income", "GrandTotal", 0, 2, 0, new[] { 60m, 70m, -60m, -10m }, new decimal?[] { -60m, 70m, -130m, -1.857142857142857142857142857m, 70m, null, null });
        }
        else
        {
            Row("Revenue", "Total Revenue", "GrandTotal", 0, 0, 99, new[] { 50m }, new decimal?[] { 50m, null, null, null, 50m, null, 1m });
            Row("Expenses", "Total Expenses", "GrandTotal", 0, 1, 99, new[] { -50m }, new decimal?[] { -50m, null, null, null, -50m, null, -1m });
            Row("Net", "Net Income", "GrandTotal", 0, 2, 0, new[] { 0m }, new decimal?[] { 0m, null, null, null, 0m, null, 0m });
        }

        return new GlProfitLossService.BuildResult(dt, mixed ? Months4 : new[] { 202601 }, names, t.Net, t.Rev, t.Exp, t.Labels, mixed ? 202603 : null);
    }

    // ── the screens ─────────────────────────────────────────────────────────────────────────────────────────────

    private sealed class Screen
    {
        public readonly DataGrid Grid = new();
        public readonly Canvas NetCanvas = new() { Height = 44 };
        public readonly Polyline NetLine = new();
        public readonly Canvas RevExpCanvas = new() { Height = 56 };
        public readonly UniformGrid NetLabels = new() { Columns = 12 };
        public readonly UniformGrid RevExpLabels = new() { Columns = 12 };
        public readonly Border Host = new();
        public readonly Style InfoIconBorder = new(typeof(Border));
        public readonly Style InfoIconText = new(typeof(TextBlock));

        public Screen()
        {
            // As in GlProfitLossView.xaml: the line is a child of the net-trend canvas, above the bars.
            Panel.SetZIndex(NetLine, 1);
            NetCanvas.Children.Add(NetLine);
            NetCanvas.Measure(new Size(300, 44));
            NetCanvas.Arrange(new Rect(0, 0, 300, 44));
            // The host's own resources, so the header styles found do not depend on another test's Application.
            Host.Resources["InfoIconBorder"] = InfoIconBorder;
            Host.Resources["InfoIconText"] = InfoIconText;
        }
    }

    private static BilledFinancialsPresenter NewBilled(Screen s)
    {
        var opts = new FinancialsOptions();
        return new BilledFinancialsPresenter(new BilledFinancialsService(new DeltekOdbcOptions(), opts), opts,
            s.Grid, s.NetCanvas, s.NetLine, s.RevExpCanvas, s.NetLabels, s.RevExpLabels);
    }

    private static GlProfitLossPresenter NewGl(Screen s)
    {
        var opts = new FinancialsOptions();
        return new GlProfitLossPresenter(s.Host, new GlProfitLossService(new DeltekOdbcOptions(), opts), opts,
            s.Grid, s.NetCanvas, s.NetLine, s.RevExpCanvas, s.NetLabels, s.RevExpLabels);
    }

    private static string DumpBilled(bool withWorkbooks)
    {
        var s = new Screen();
        var p = NewBilled(s);
        var vm = p.ViewModel;
        vm.FromDate = new DateTime(2026, 1, 1);
        vm.ToDate = new DateTime(2026, 4, 30);
        vm.OrgFilter = "CAD";
        var sb = new StringBuilder();
        foreach (var (name, t) in Scenarios)
        {
            var result = BilledResult(t, mixed: name == "mixed");
            sb.AppendLine($"=== scenario {name}");
            vm.ApplySummary(result, "CAD");
            Invoke(p, "BindGrid", result);
            DumpSummary(sb, vm, "SummaryRevenue", "SummaryExpenses", "SummaryNet", "SummaryMargin", "AsOfLabel", "AsOfVisibility",
                "ReconciliationBanner", "ReconciliationBrush", "ReconciliationVisibility");
            sb.AppendLine("context:").AppendLine(((IAiContextProvider)vm).BuildContext());
            DumpScreen(sb, s);
            if (withWorkbooks && name == "mixed")
                foreach (var hide in new[] { true, false })
                    DumpWorkbook(sb, $"billed-hide{hide}", path => BilledWorkbook(p, result, hide, path));
        }
        sb.AppendLine("=== after ClearStaleData");
        Invoke(p, "ClearStaleData");
        DumpSummary(sb, vm, "SummaryRevenue", "SummaryExpenses", "SummaryNet", "SummaryMargin", "AsOfLabel", "ReconciliationBanner");
        DumpScreen(sb, s);
        return sb.ToString();
    }

    private static string DumpGl(bool withWorkbooks)
    {
        var s = new Screen();
        var p = NewGl(s);
        var vm = p.ViewModel;
        vm.FromDate = new DateTime(2026, 1, 1);
        vm.ToDate = new DateTime(2026, 4, 30);
        vm.OrgFilter = "CAD";
        var sb = new StringBuilder();
        foreach (var (name, t) in Scenarios)
        {
            var result = GlResult(t, mixed: name == "mixed");
            sb.AppendLine($"=== scenario {name}");
            vm.ApplySummary(result, "CAD");
            Invoke(p, "BindGrid", result);
            DumpSummary(sb, vm, "SummaryRevenue", "SummaryExpenses", "SummaryNet", "SummaryMargin", "MaxPostedPeriod", "PostingLagBanner", "PostingLagVisibility");
            sb.AppendLine("context:").AppendLine(((IAiContextProvider)vm).BuildContext());
            DumpScreen(sb, s, s);
            if (withWorkbooks && name == "mixed")
                foreach (var hide in new[] { true, false })
                    DumpWorkbook(sb, $"gl-hide{hide}", path => GlWorkbook(p, result, hide, path));
        }
        sb.AppendLine("=== after ClearStaleData");
        Invoke(p, "ClearStaleData");
        DumpSummary(sb, vm, "SummaryRevenue", "SummaryExpenses", "SummaryNet", "SummaryMargin");
        DumpScreen(sb, s, s);
        return sb.ToString();
    }

    // ── HOW THE TEST REACHES THE EXPORT: the only code here that changed with the merge (the expected text did not) ──
    // Before the merge (3a52943c) each presenter's own BuildExportSnapshot and ExportToExcel were called with the caption
    // strings "2026-01-01", "2026-04-30", ["Income Statement",] "CAD". Since the merge each presenter's PrepareWorkbook is
    // called with the applied filters those strings come from, so the presenter's own choice of captions is compared too.

    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static void BilledWorkbook(BilledFinancialsPresenter p, BilledFinancialsResult result, bool hide, string path)
        => PrepareWorkbook(p, result, hide, new DateTime(2026, 1, 1), new DateTime(2026, 4, 30), "CAD")(path);

    private static void GlWorkbook(GlProfitLossPresenter p, GlProfitLossService.BuildResult result, bool hide, string path)
        => PrepareWorkbook(p, result, hide, (short)7, "Income Statement", new DateTime(2026, 1, 1), new DateTime(2026, 4, 30), "CAD", false)(path);

    private static Action<string> PrepareWorkbook(object presenter, object result, bool hide, params object?[] applied)
    {
        var m = presenter.GetType().GetMethod("PrepareWorkbook", Any)!;
        var filters = Activator.CreateInstance(m.GetParameters()[1].ParameterType, applied)!;
        return (Action<string>)m.Invoke(m.IsStatic ? null : presenter, new[] { result, filters, hide })!;
    }

    /// <summary>The net-trend canvas's bars in a dump (its Rect lines).</summary>
    private static List<string> NetTrendBars(string dump)
    {
        var bars = new List<string>();
        var inNet = false;
        foreach (var line in dump.Replace("\r\n", "\n").Split('\n'))
        {
            if (!line.StartsWith("  ", StringComparison.Ordinal)) inNet = line.StartsWith("canvas net:", StringComparison.Ordinal);
            else if (inNet && line.StartsWith("  Rect ", StringComparison.Ordinal)) bars.Add(line);
        }
        return bars;
    }

    // ── the dump ────────────────────────────────────────────────────────────────────────────────────────────────

    private static object? Invoke(object target, string method, params object[] args)
    {
        try { return target.GetType().GetMethod(method, Any)!.Invoke(target, args); }
        catch (TargetInvocationException ex) { ExceptionDispatchInfo.Capture(ex.InnerException!).Throw(); throw; }
    }

    private static string N(double d) => double.IsNaN(d) ? "NaN" : Math.Round(d, 4).ToString("0.####", Inv);
    private static string T(Thickness t) => $"{N(t.Left)},{N(t.Top)},{N(t.Right)},{N(t.Bottom)}";
    private static string Col(Brush? b) => b is SolidColorBrush s ? $"{s.Color}@{N(s.Opacity)}" : b?.GetType().Name ?? "null";

    private static string V(object? v) => v switch
    {
        null => "null",
        DBNull => "-",
        decimal d => d.ToString(Inv),
        Brush b => Col(b),
        IFormattable f => f.ToString(null, Inv),
        _ => v.ToString() ?? "",
    };

    private static void DumpSummary(StringBuilder sb, object vm, params string[] props)
    {
        foreach (var name in props)
            sb.AppendLine($"vm.{name} = {V(vm.GetType().GetProperty(name, Any)!.GetValue(vm))}");
    }

    private static void DumpScreen(StringBuilder sb, Screen s, Screen? withStyles = null)
    {
        DumpGrid(sb, s.Grid, withStyles);
        DumpCanvas(sb, "net", s.NetCanvas);
        DumpCanvas(sb, "revexp", s.RevExpCanvas);
        DumpLabels(sb, "net", s.NetLabels);
        DumpLabels(sb, "revexp", s.RevExpLabels);
    }

    private static void DumpCanvas(StringBuilder sb, string name, Canvas c)
    {
        sb.AppendLine($"canvas {name}: {c.Children.Count} children");
        foreach (UIElement e in c.Children)
        {
            switch (e)
            {
                case Polyline p:
                    sb.AppendLine($"  Polyline z={Panel.GetZIndex(p)} points={string.Join(" ", p.Points.Select(pt => N(pt.X) + "," + N(pt.Y)))}");
                    break;
                case Rectangle r:
                    sb.AppendLine($"  Rect L={N(Canvas.GetLeft(r))} T={N(Canvas.GetTop(r))} W={N(r.Width)} H={N(r.Height)} R={N(r.RadiusX)},{N(r.RadiusY)} fill={Col(r.Fill)} opacity={N(r.Opacity)} z={Panel.GetZIndex(r)}");
                    break;
                default:
                    sb.AppendLine("  " + e.GetType().Name);
                    break;
            }
        }
    }

    private static void DumpLabels(StringBuilder sb, string name, UniformGrid g)
    {
        sb.AppendLine($"labels {name}: columns={g.Columns} children={g.Children.Count}");
        foreach (UIElement e in g.Children)
        {
            if (e is TextBlock t)
                sb.AppendLine($"  '{t.Text}' size={N(t.FontSize)} fg={Col(t.Foreground)} align={t.TextAlignment} margin={T(t.Margin)}");
            else
                sb.AppendLine("  " + e.GetType().Name);
        }
    }

    private static readonly string[] TooltipKeys =
        { "GlPnL_LineItem", "GlPnL_PeriodColumn", "GlPnL_Current", "GlPnL_Prior", "GlPnL_MoM", "GlPnL_MoMPct", "GlPnL_YTD", "GlPnL_TTM", "GlPnL_PctOfRevenue" };

    private static string Tip(object? tip)
    {
        if (tip is null) return "none";
        if (tip is not string text) return tip.GetType().Name;
        var keys = TooltipKeys.Where(k => FinancialMetricDefinitions.TryGetTooltipText(k) == text).ToList();
        return keys.Count == 0 ? "text not from the dictionary" : "dictionary:" + string.Join("|", keys);
    }

    private static string StyleName(Style? style, Screen? s) =>
        style is null ? "none" : s is not null && ReferenceEquals(style, s.InfoIconBorder) ? "InfoIconBorder"
        : s is not null && ReferenceEquals(style, s.InfoIconText) ? "InfoIconText" : "other";

    private static string Header(object? h, Screen? s) => h switch
    {
        null => "null",
        string text => $"'{text}'",
        StackPanel sp => $"[panel {sp.Orientation} tip={Tip(sp.ToolTip)}: " + string.Join("; ", sp.Children.Cast<UIElement>().Select(c => c switch
        {
            TextBlock tb => $"text '{tb.Text}' style={StyleName(tb.Style, s)}",
            Border b => $"border margin={T(b.Margin)} style={StyleName(b.Style, s)} tip={Tip(b.ToolTip)} child=" +
                        (b.Child is TextBlock ct ? $"TextBlock '{ct.Text}' style={StyleName(ct.Style, s)}" : b.Child?.GetType().Name ?? "none"),
            _ => c.GetType().Name,
        })) + "]",
        _ => h.GetType().Name,
    };

    private static string BindingText(DependencyObject d, DependencyProperty p)
    {
        var b = BindingOperations.GetBinding(d, p);
        if (b is null)
        {
            var local = d.ReadLocalValue(p);
            return "local " + (local == DependencyProperty.UnsetValue ? "unset" : local is Thickness th ? T(th) : V(local));
        }
        return $"bind '{b.Path?.Path}' format='{b.StringFormat}' converter={b.Converter?.GetType().Name ?? "none"}";
    }

    private static void DumpTree(StringBuilder sb, DependencyObject d, string indent)
    {
        switch (d)
        {
            case StackPanel sp:
                sb.AppendLine($"{indent}StackPanel {sp.Orientation} valign={sp.VerticalAlignment} children={sp.Children.Count}");
                foreach (UIElement c in sp.Children) DumpTree(sb, c, indent + "  ");
                break;
            case TextBlock tb:
                sb.AppendLine($"{indent}TextBlock align={tb.TextAlignment} trim={tb.TextTrimming} text=[{BindingText(tb, TextBlock.TextProperty)}] " +
                              $"fg=[{BindingText(tb, TextBlock.ForegroundProperty)}] margin=[{BindingText(tb, FrameworkElement.MarginProperty)}]");
                break;
            default:
                sb.AppendLine(indent + d.GetType().Name);
                break;
        }
    }

    private static void DumpGrid(StringBuilder sb, DataGrid grid, Screen? s)
    {
        sb.AppendLine($"grid: {grid.Columns.Count} columns");
        IValueConverter? sign = null, indent = null;
        foreach (var col in grid.Columns)
        {
            var w = col.Width;
            sb.AppendLine($"  column {col.GetType().Name} header={Header(col.Header, s)} width={N(w.Value)}{w.UnitType}");
            if (col is DataGridTemplateColumn tc && tc.CellTemplate is { } tpl)
            {
                if (!tpl.IsSealed) tpl.Seal();   // the grid seals it when it first shows a cell
                var root = tpl.LoadContent();
                DumpTree(sb, root, "    ");
                foreach (var tb in Descendants(root).OfType<TextBlock>())
                {
                    sign ??= BindingOperations.GetBinding(tb, TextBlock.ForegroundProperty)?.Converter;
                    indent ??= BindingOperations.GetBinding(tb, FrameworkElement.MarginProperty)?.Converter;
                }
            }
        }

        if (sign is not null)
            sb.AppendLine("  sign colours: " + string.Join(", ", new object?[] { 1m, -1m, 0m, DBNull.Value, null, "abc", 2.5 }
                .Select(v => $"{V(v)}->{V(sign.Convert(v!, typeof(Brush), null!, Inv))}")));
        if (indent is not null)
            sb.AppendLine("  indents: " + string.Join(", ", new object?[] { "Detail", "detail", "SectionTotal", "GrandTotal", null }
                .Select(v => $"{V(v)}->{V(indent.Convert(v!, typeof(Thickness), null!, Inv) is Thickness th ? T(th) : "?")}")));

        if (grid.ItemsSource is not ICollectionView view)
        {
            sb.AppendLine($"  items: {(grid.ItemsSource is null ? "none" : grid.ItemsSource.GetType().Name)}");
            return;
        }

        sb.AppendLine("  group by: " + string.Join(", ", view.GroupDescriptions.OfType<PropertyGroupDescription>().Select(g => g.PropertyName)));
        sb.AppendLine("  sort by: " + string.Join(", ", view.SortDescriptions.Select(d => $"{d.PropertyName} {d.Direction}")));
        var rows = view.Cast<object>().OfType<DataRowView>().ToList();
        if (rows.Count > 0) sb.AppendLine($"  filter: '{rows[0].DataView.RowFilter}'");
        sb.AppendLine($"  rows: {rows.Count}");
        foreach (var r in rows)
            sb.AppendLine("    " + string.Join(" | ", r.Row.Table.Columns.Cast<DataColumn>().Select(c => $"{c.ColumnName}={V(r.Row[c])}")));
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject d)
    {
        yield return d;
        if (d is Panel p)
            foreach (UIElement c in p.Children)
                foreach (var x in Descendants(c))
                    yield return x;
    }

    private static void DumpWorkbook(StringBuilder sb, string name, Action<string> write)
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "kor-pnl-presenter-diff");
        Directory.CreateDirectory(dir);
        var path = System.IO.Path.Combine(dir, name + ".xlsx");
        if (File.Exists(path)) File.Delete(path);
        write(path);

        using var wb = new XLWorkbook(path);
        sb.AppendLine($"workbook {name}: {wb.Worksheets.Count} sheet(s)");
        foreach (var ws in wb.Worksheets)
        {
            sb.AppendLine($"  sheet '{ws.Name}' frozen rows={ws.SheetView.SplitRow}");
            var last = ws.LastCellUsed();
            if (last is null) continue;
            for (var r = 1; r <= last.Address.RowNumber; r++)
            {
                var cells = new List<string>();
                for (var c = 1; c <= ws.LastColumnUsed()!.ColumnNumber(); c++)
                {
                    var cell = ws.Cell(r, c);
                    var v = cell.Value;
                    var text = v.IsBlank ? "" : v.IsNumber ? v.GetNumber().ToString("R", Inv) : v.IsText ? "'" + v.GetText() + "'" : v.ToString(Inv);
                    var st = cell.Style;
                    cells.Add($"{text}{{{(st.Font.Bold ? "b " : "")}{N(st.Font.FontSize)} fill={st.Fill.BackgroundColor} border={st.Border.BottomBorder}/{st.Border.BottomBorderColor} fmt={st.NumberFormat.Format}}}");
                }
                sb.AppendLine($"    r{r}: " + string.Join(" | ", cells));
            }
            foreach (var t in ws.Tables)
                sb.AppendLine($"  table {t.Name} range={t.RangeAddress} theme={t.Theme} header={t.ShowHeaderRow} totals={t.ShowTotalsRow}");
            for (var c = 3; c <= ws.LastColumnUsed()!.ColumnNumber(); c++)
                sb.AppendLine($"  column {c} width={N(ws.Column(c).Width)}");
        }
    }

    // ── running and comparing ───────────────────────────────────────────────────────────────────────────────────

    private static string OnSta(Func<string> body)
    {
        string? result = null;
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Thread.CurrentThread.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            try { result = body(); }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
            finally { System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(60))) throw new TimeoutException("the presenter dump did not finish in 60 s");
        failure?.Throw();
        return result!;
    }

    private static void CompareWithGolden(string name, string actual, [CallerFilePath] string here = "")
    {
        var outDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "kor-pnl-presenter-diff");
        Directory.CreateDirectory(outDir);
        var actualPath = System.IO.Path.Combine(outDir, name + ".actual.txt");
        File.WriteAllText(actualPath, actual);

        var golden = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(here)!, "PnlPresenterGolden", name + ".txt");
        Assert.True(File.Exists(golden), $"no golden text {golden}; this run's output is {actualPath}");
        var want = File.ReadAllText(golden).Replace("\r\n", "\n").Split('\n');
        var got = actual.Replace("\r\n", "\n").Split('\n');
        var differ = new List<int>();
        for (var i = 0; i < Math.Max(want.Length, got.Length); i++)
            if (i >= want.Length || i >= got.Length || want[i] != got[i]) differ.Add(i);
        if (differ.Count == 0) return;
        var first = differ[0];
        Assert.Fail($"{name}: {differ.Count} of {Math.Max(want.Length, got.Length)} lines differ from the golden text. First, line {first + 1}:\n" +
                    $"  golden: {(first < want.Length ? want[first] : "(none)")}\n  now:    {(first < got.Length ? got[first] : "(none)")}\n" +
                    $"Full output: {actualPath}");
    }
}
