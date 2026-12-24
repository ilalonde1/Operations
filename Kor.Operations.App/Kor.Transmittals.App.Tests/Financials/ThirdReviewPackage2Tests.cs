#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Kor.Operations.App.Options;
using Kor.Operations.App.Tests.Financials;
using Kor.Operations.Financials;
using Kor.Operations.Services;
using Xunit;

namespace Kor.Operations.Tests.Financials;

/// <summary>
/// The rows of package 2 of the third Codex review (P&amp;L and Partner Financials) that were still open after 23 Dec 2026 20:14. Each test
/// names its row; the drills' rows (1-18a, 1-18c, 1-19a) are in ClassChecks/DrillSumsToParentTests, the tool's (1-19c, 1-44c) in
/// ThirdReviewPackage2ToolTests.
/// COMPARES: the P&amp;L screen itself, with reads that end when the test says so (which grid holds which load, what Ask is given, what the
/// Refresh button does), the words, and the Partner table through its own bindings.
/// DOES NOT COMPARE: anything read from Deltek, nor how the screens look.
/// A same-class fault it would NOT catch: two loads mixed on another screen that has two presenters of its own.
/// </summary>
public sealed class ThirdReviewPackage2Tests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    // ── the P&L screen with reads that end when the test says so ─────────────────────────────────────────────────────
    private sealed class Screen
    {
        internal sealed record Call<T>(DateTime From, string Org, TaskCompletionSource<T> Read);
        internal readonly List<Call<BilledFinancialsResult>> Billed = new();
        internal readonly List<Call<GlProfitLossService.BuildResult>> Posted = new();
        internal readonly GlProfitLossView View;

        internal Screen()
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var o = new FinancialsOptions { BilledDefaultOrg = "CAD", PnLGlFlipSign = "true" };
            var none = new DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn", Catalog = "NoSuchCatalog" };
            View = new GlProfitLossView(new GlProfitLossService(none, o), new BilledFinancialsService(none, o), o,
                (from, _, org, _, _) => { Billed.Add(new(from, org ?? "", new())); return Billed[^1].Read.Task; },
                (_, from, _, org, _, _, _) => { Posted.Add(new(from, org ?? "", new())); return Posted[^1].Read.Task; },
                _ => Task.FromResult((IReadOnlyList<GlTableInfo>)new[] { new GlTableInfo { TableNo = 1500, TableName = "Income Statement" } }));
        }

        internal static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        internal void Open() { View.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent)); Settle(); }
        internal void Pick(string radio) { ((RadioButton)View.FindName(radio)).IsChecked = true; Settle(); }
        internal void Click(string handler) { typeof(GlProfitLossView).GetMethod(handler, Any)!.Invoke(View, new object?[] { null, new RoutedEventArgs() }); Settle(); }
        internal void EndBilled(int i) { Billed[i].Read.TrySetResult(BilledOf(1_000 + i)); Settle(); }
        internal void EndPosted(int i) { Posted[i].Read.TrySetResult(PostedOf(2_000 + i)); Settle(); }
        internal T Presenter<T>(string field) => (T)typeof(GlProfitLossView).GetField(field, Any)!.GetValue(View)!;
        internal BilledFinancialsPresenter BilledSide => Presenter<BilledFinancialsPresenter>("_billedPresenter");
        internal GlProfitLossPresenter PostedSide => Presenter<GlProfitLossPresenter>("_sideBySidePostedPresenter");
        internal string? BilledOrg => BilledSide.AppliedFilters is { } a ? a.Org ?? "" : null;
        internal string? PostedOrg => PostedSide.AppliedFilters is { } a ? a.Org ?? "" : null;
        internal bool PostedGridIsEmpty => ((DataGrid)View.FindName("PostedPnLGrid")).ItemsSource is null;
        internal string PostedHeading => (string)((Expander)View.FindName("PostedExpander")).Header;
    }

    private static BilledFinancialsResult BilledOf(decimal revenue) => new(new[] { 202611 }, new[] { "Nov-26 (202611)" },
        new[] { new BilledLine("Revenue", "Total Revenue", "GrandTotal", 0, 0, new Dictionary<int, decimal> { [202611] = revenue }) },
        new[] { 1m, 2m }, new[] { 3m, 4m }, new[] { 2m, 2m }, new[] { "Oct", "Nov" }, 202611, new BilledPostedReconciliation(revenue, revenue, 0m, 202611));

    private static GlProfitLossService.BuildResult PostedOf(decimal revenue)
    {
        const string month = "Nov-26 (202611)";
        var dt = new DataTable("PnL");
        foreach (var c in new[] { "Section", "LineItem", "RowKind" }) dt.Columns.Add(c, typeof(string));
        dt.Columns.Add("LineGroupCode", typeof(short));
        dt.Columns.Add("SectionSort", typeof(int));
        dt.Columns.Add("LineSort", typeof(int));
        dt.Columns.Add("IsAllZero", typeof(bool));
        foreach (var c in new[] { month, "Current", "Prior", "MoM", "MoMPct", "YTD", "TTM", "PctOfRevenue" }) dt.Columns.Add(c, typeof(decimal));
        dt.Rows.Add("Summary", "Total Revenue", "GrandTotal", DBNull.Value, -1, 1, false, revenue, revenue);
        return new GlProfitLossService.BuildResult(dt, new[] { 202611 }, new[] { month }, new[] { 5m, -7m }, new[] { 9m, 8m }, new[] { 4m, 15m }, new[] { "Aug", "Sep" }, 202611);
    }

    [Fact]
    public void Both_FirstOpened_LoadsPostedOnce_WithTheFiltersOfTheScreen() => FinancialsWindowRenderTests.WithTheApp(() =>   // 1-17a
    {
        var s = new Screen();
        s.Open();
        s.EndBilled(0);
        s.BilledSide.ViewModel.OrgFilter = "USA";
        s.BilledSide.ViewModel.FromDate = new DateTime(2026, 9, 1);
        s.Pick("SideBySideViewRadio");
        Assert.Empty(s.Posted);                       // it read the default 12 months of CAD first
        s.EndBilled(1);
        var only = Assert.Single(s.Posted);
        Assert.Equal((new DateTime(2026, 9, 1), "USA"), (only.From, only.Org));
        s.EndPosted(0);
        Assert.Equal(("USA", "USA", false), (s.BilledOrg, s.PostedOrg, s.PostedGridIsEmpty));
    });

    /// <summary>1-17b, 1-40 and the parent 1-17: whatever ends first, the two grids are never of two loads.</summary>
    [Fact]
    public void Both_SecondRefreshWhilePostedLoads_NeverShowsTwoChoices() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var s = InBoth("USA");
        s.Click("RefreshBtn_Click");
        Assert.True(s.PostedGridIsEmpty, "the posted grid of the load before stands beside the Billed load that is running");
        Assert.DoesNotContain("Signs:", s.PostedHeading, StringComparison.Ordinal);
        s.EndBilled(2);
        Assert.False(s.BilledSide.ViewModel.CanRefresh, "Refresh is back on while Posted still loads");
        s.BilledSide.ViewModel.OrgFilter = "CAD";
        s.Click("RefreshBtn_Click");                  // pressed all the same: the newer refresh owns the screen
        s.EndPosted(1);                               // the overtaken posted load ends late
        Assert.True(s.PostedGridIsEmpty);
        s.EndBilled(3);
        s.EndPosted(2);
        Assert.Equal(("CAD", "CAD", true), (s.BilledOrg, s.PostedOrg, s.BilledSide.ViewModel.CanRefresh));
        Assert.Equal((4, 3), (s.Billed.Count, s.Posted.Count));
    });

    [Fact]
    public void Both_TwoRefreshes_ReversedCompletion_ShowsOneLoad() => FinancialsWindowRenderTests.WithTheApp(() =>   // D80a
    {
        var s = InBoth("USA");
        s.Click("RefreshBtn_Click");
        s.BilledSide.ViewModel.OrgFilter = "CAD";
        s.Click("RefreshBtn_Click");
        s.EndBilled(3);                               // the newer one ends first
        s.EndBilled(2);
        Assert.Equal(2, s.Posted.Count);              // the one of the first load, and one for the newer refresh: none for the overtaken
        Assert.Equal("CAD", s.Posted[1].Org);
        s.EndPosted(1);
        Assert.Equal(("CAD", "CAD"), (s.BilledOrg, s.PostedOrg));
    });

    [Fact]
    public void StartUp_KeepsAModePickedDuringTheFirstLoad() => FinancialsWindowRenderTests.WithTheApp(() =>   // D80b
    {
        var s = new Screen();
        s.Open();
        s.Pick("PostedViewRadio");
        s.EndBilled(0);
        Assert.True(((RadioButton)s.View.FindName("PostedViewRadio")).IsChecked);
        Assert.Equal("CAD", Assert.Single(s.Posted).Org);
        s.EndPosted(0);
        Assert.Same(s.Presenter<GlProfitLossPresenter>("_presenter").ViewModel, s.View.DataContext);

        var plain = new Screen();
        plain.Open();
        plain.EndBilled(0);
        Assert.Equal((true, 0), (((RadioButton)plain.View.FindName("BilledViewRadio")).IsChecked == true, plain.Posted.Count));
    });

    [Fact]
    public void Both_AskContext_IsTheShownPostedResult() => FinancialsWindowRenderTests.WithTheApp(() =>   // D78b
    {
        var ask = AppServices.GetOptional<AppAiContextBuilder>()!;
        var s = InBoth("USA");
        Assert.Contains($"Revenue (range): {2_000m:C0}", ask.BuildFullContext(), StringComparison.Ordinal);
        Assert.Contains("FINANCIALS (POSTED GL P&L)", ask.BuildFullContext(), StringComparison.Ordinal);
        s.Pick("PostedViewRadio");
        s.EndPosted(1);
        Assert.Contains($"Revenue (range): {2_001m:C0}", ask.BuildFullContext(), StringComparison.Ordinal);
        Assert.DoesNotContain($"Revenue (range): {2_000m:C0}", ask.BuildFullContext(), StringComparison.Ordinal);
        s.Click("RefreshBtn_Click");
        s.View.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        s.EndPosted(2);                               // ends after the tab was left
        Assert.DoesNotContain("P&L", ask.BuildFullContext(), StringComparison.Ordinal);
        s.Open();                                     // and back on it: Billed, as the tab opens
        s.EndBilled(s.Billed.Count - 1);
        s.EndBilled(s.Billed.Count - 1);
        Assert.Contains("FINANCIALS (BILLED P&L)", ask.BuildFullContext(), StringComparison.Ordinal);
        s.Pick("SideBySideViewRadio");
        s.EndBilled(s.Billed.Count - 1);
        s.EndPosted(s.Posted.Count - 1);
        Assert.Contains("FINANCIALS (POSTED GL P&L)", ask.BuildFullContext(), StringComparison.Ordinal);
    });

    /// <summary>In Both the charts are the Billed ones: a posted load, starting or ending, does not touch them (review of 10a2be29).</summary>
    [Fact]
    public void Both_APostedLoad_LeavesTheBilledChartsAlone() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var s = InBoth("USA");
        var labels = (System.Windows.Controls.Primitives.UniformGrid)s.View.FindName("NetTrendLabelGrid");
        string Months() => string.Join(",", labels.Children.OfType<TextBlock>().Select(t => t.Text));
        Assert.Equal("Oct,Nov", Months());
        s.Click("RefreshBtn_Click");
        s.EndBilled(2);
        Assert.Equal("Oct,Nov", Months());            // Posted is loading: the Billed charts stand
        s.EndPosted(1);
        Assert.Equal("Oct,Nov", Months());
    });

    /// <summary>1-17c is D79a: the fix is of commit 7779627c/ec95812e, where the test read the source text; this one presses Export.</summary>
    [Fact]
    public void Both_Export_RefreshDuringFirstWrite_SecondFileIsTheSameLoad() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var dir = Directory.CreateTempSubdirectory("fin-both-").FullName;
        try
        {
            var s = InBoth("USA");
            var asked = new List<string>();
            string? Path(PnlPresenterParts.PreparedExport e, Window? _) { asked.Add(e.ToString()!); return System.IO.Path.Combine(dir, asked.Count + ".xlsx"); }
            s.BilledSide.PickPath = (e, w) => { s.Click("RefreshBtn_Click"); return Path(e, w); };
            s.PostedSide.PickPath = Path;
            s.BilledSide.Say = s.PostedSide.Say = (_, _, _) => { };
            s.Click("ExportBtn_Click");
            for (var wait = 0; asked.Count < 2 && wait < 200; wait++) { Thread.Sleep(25); Screen.Settle(); }
            for (var wait = 0; Directory.GetFiles(dir).Length < 2 && wait < 200; wait++) { Thread.Sleep(25); Screen.Settle(); }
            Assert.Equal(2, Directory.GetFiles(dir).Length);
            Screen.Settle();
            // The figures of the load that was on screen: Billed read 1 and Posted read 0.
            foreach (var (file, figure) in new[] { ("1.xlsx", 1_001.0), ("2.xlsx", 2_000.0) })
            {
                using var wb = new ClosedXML.Excel.XLWorkbook(System.IO.Path.Combine(dir, file));
                Assert.Contains(figure, wb.Worksheet(1).CellsUsed(c => c.Value.IsNumber).Select(c => c.GetDouble()));
            }
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    });

    /// <summary>Both, with the first load of each side in: Billed reads 0 and 1, Posted read 0.</summary>
    private static Screen InBoth(string org)
    {
        var s = new Screen();
        s.Open();
        s.EndBilled(0);
        s.BilledSide.ViewModel.OrgFilter = org;
        s.Pick("SideBySideViewRadio");
        s.EndBilled(1);
        s.EndPosted(s.Posted.Count - 1);
        Assert.Equal((org, org), (s.BilledOrg, s.PostedOrg));
        return s;
    }

    // ── the words ────────────────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void Drill_NoRows_NonZeroLine_SaysUnexplained()   // 1-16d
    {
        Assert.Equal("No rows.", GlProfitLossView.NoRowsText("No rows.", 0m));
        Assert.Contains($"{-120.55m:C2} for this month, so that figure is NOT EXPLAINED", GlProfitLossView.NoRowsText("No rows.", -120.55m), StringComparison.Ordinal);
        var view = Source("Kor.Operations.App", "Financials", "GlProfitLossView.xaml.cs");
        Assert.Equal(2, view.Split("NoRowsText(\"No supporting").Length - 1);   // both drills' messages
    }

    private static string Text(string key) => FinancialMetricDefinitions.Definitions[key].Description;

    [Fact]
    public void TheReconciliationEntry_DoesNotContradictItself()   // 1-33a
    {
        Assert.DoesNotContain("invoices issued but not yet posted", Text("Billed_Reconciliation"), StringComparison.Ordinal);
        Assert.Contains("more was invoiced than is posted on the same accounts", Text("Billed_Reconciliation"), StringComparison.Ordinal);
    }

    [Theory]   // 1-34: the entry says what ShareOfRevenue does
    [InlineData(-100, false)]
    [InlineData(0, false)]
    [InlineData(0.01, false)]
    [InlineData(100, true)]
    public void MarginDefinition_MatchesShareOfRevenue(double revenue, bool shown)
    {
        Assert.Equal(shown, GlProfitLossService.ShareOfRevenue(-5m, (decimal)revenue).HasValue);
        Assert.Contains("Blank when Billed Revenue is not above zero", Text("Billed_Margin"), StringComparison.Ordinal);
        Assert.DoesNotContain("between -$0.01", Text("Billed_Margin"), StringComparison.Ordinal);
    }

    [Fact]
    public void ThePostingDelayWords_OpenWithTheDayTheyWereRead()   // 1-38
    {
        Assert.StartsWith("As read on 21 Dec 2026,", FinancialPostingPeriodLabels.PostedSummaryRunsBehind, StringComparison.Ordinal);
        foreach (var key in new[] { "Billed_Net", "Billed_Reconciliation" })
            Assert.DoesNotContain("only inside the running month", Text(key), StringComparison.Ordinal);
    }

    [Fact]
    public void TheExportEntry_SaysWhenBothWritesOneWorkbook()   // 1-40, the dictionary half
        => Assert.Contains("writes the Billed one alone", Text("GlPnL_Export"), StringComparison.Ordinal);

    // ── the accounts in the 8000s on no statement line (1-46a) ───────────────────────────────────────────────────────
    [Fact]
    public void OffStatement_8200_SameSideAsBilled()
    {
        static List<GlProfitLossService.OffStatementLine> Lines(params string[] accounts) => GlProfitLossService.GroupOffStatement(
            accounts.Select(a => (a, "Name", 202611, "CAD", 100m)), flipSign: true, convertUsaToCad: false, FxRates.FixedForTests(1.4));
        var lines = Lines("8200.00", "8300.00", "8100.00", "4999.00");
        Assert.Equal(new[] { "4999.00 True", "8100.00 True", "8200.00 False", "8300.00 False" }, lines.Select(l => $"{l.Account} {l.IsIncome}"));
        Assert.Equal("Expenses on no statement line", lines.Single(l => l.Account == "8200.00").Section);
        Assert.Contains(FinancialCaveats.NotConfirmedByPartners, GlProfitLossService.UnmappedExpenseNote(lines), StringComparison.Ordinal);
        Assert.Equal("", GlProfitLossService.UnmappedExpenseNote(Lines("8100.00", "7955.00")));
        Assert.Contains("UnmappedExpenseNote(offStatement) is", Source("Kor.Operations.Business", "GlProfitLossService.cs"), StringComparison.Ordinal);
    }

    // ── Partner Financials ───────────────────────────────────────────────────────────────────────────────────────────
    private static readonly FxRates Fx = FxRates.Build(
        new[] { new FxDailyRate(new DateOnly(2024, 6, 3), 1.37m), new FxDailyRate(new DateOnly(2025, 6, 2), 1.40m), new FxDailyRate(new DateOnly(2026, 6, 2), 1.39m) },
        new[] { new FxYearFinalRate(2024, 1.37m, "test"), new FxYearFinalRate(2025, 1.3985m, "test") }, FxConfiguredRates.From(new FinancialsOptions { BilledUsdToCadRate = "1.36" }), new DateOnly(2026, 12, 22));

    private static PartnerFinancialsViewModel Partner(int year, DateTime today, params (int Period, decimal Amount, string Org)[] rows)
    {
        var o = new FinancialsOptions();
        var vm = new PartnerFinancialsViewModel(new BilledFinancialsService(new DeltekOdbcOptions(), o), o, (_, _, _) => Task.FromResult((IReadOnlyList<BilledFinancialsService.PartnerBilledRevenueRow>)Array.Empty<BilledFinancialsService.PartnerBilledRevenueRow>()), () => today);
        vm.SelectedYear = year;
        typeof(PartnerFinancialsViewModel).GetField("_fx", Any)!.SetValue(vm, Fx);
        typeof(PartnerFinancialsViewModel).GetMethod("ResolveFx", Any)!.Invoke(vm, null);   // as a load does with its own read
        vm.ApplyRows(rows.Select(r => new BilledFinancialsService.PartnerBilledRevenueRow("E1", "Pat", "30001", "Project 30001", r.Period, r.Org, r.Amount)).ToArray(), year);
        return vm;
    }

    [Fact]
    public void FinalYear_StillShowsItsRates() => FinancialsWindowRenderTests.WithTheApp(() =>   // D73, 3-36
    {
        var today = new DateTime(2026, 12, 22);
        (Border Badge, PartnerFinancialsViewModel Vm) Shown(int year, params (int, decimal, string)[] rows)
        {
            var vm = Partner(year, today, rows);
            var view = new PartnerFinancialsView { DataContext = vm };
            view.Measure(new Size(1600, 900));
            view.Arrange(new Rect(0, 0, 1600, 900));
            view.UpdateLayout();
            Screen.Settle();
            return ((Border)view.FindName("FxBadge"), vm);
        }
        string Colour(Border b) => ((SolidColorBrush)b.BorderBrush).Color.ToString();

        var (final, vm2025) = Shown(2025, (202503, 100m, "USA"), (202403, 50m, "USA"));
        Assert.Equal((Visibility.Visible, "FX rates", "#FFCBD5E1"), (final.Visibility, vm2025.FxBadgeText, Colour(final)));
        Assert.Contains(FinancialCaveats.UsRateAwaitingNote, (string)final.ToolTip, StringComparison.Ordinal);
        Assert.DoesNotContain("While the rate is provisional", (string)final.ToolTip, StringComparison.Ordinal);

        var (running, vm2026) = Shown(2026, (202603, 100m, "USA"), (202203, 50m, "USA"));
        Assert.Equal((Visibility.Visible, "FX provisional", "#FFF59E0B"), (running.Visibility, vm2026.FxBadgeText, Colour(running)));
        Assert.Contains("2022 ", (string)running.ToolTip, StringComparison.Ordinal);   // the chart's own first year with US dollars
        Assert.Contains("While the rate is provisional", (string)running.ToolTip, StringComparison.Ordinal);

        var (none, _) = Shown(2026, (202603, 100m, "CAD"));
        Assert.Equal(Visibility.Collapsed, none.Visibility);
    });

    /// <summary>The text a column of the YoY tab gives a row, through the column's own binding.</summary>
    private static string Cell(PartnerFinancialsView view, string header, object row)
    {
        var column = Logical(view).OfType<DataGrid>().SelectMany(g => g.Columns).OfType<DataGridTextColumn>().Single(c => c.Header is string h && h == header && g_IsYoy(c));
        var text = new TextBlock { DataContext = row };
        BindingOperations.SetBinding(text, TextBlock.TextProperty, column.Binding);
        return text.Text;
        static bool g_IsYoy(DataGridTextColumn c) => c.Width.Value is 120;
    }

    private static IEnumerable<object> Logical(DependencyObject of)
        => LogicalTreeHelper.GetChildren(of).OfType<DependencyObject>().SelectMany(c => new object[] { c }.Concat(Logical(c)));

    [Fact]
    public void Difference_AtAHalfDollar() => FinancialsWindowRenderTests.WithTheApp(() =>   // 3-12a
    {
        var view = new PartnerFinancialsView();
        foreach (var (last, now) in new[] { (100.0, 100.5), (100.5, 101.5), (0.0, -0.4), (687_449.5, 687_450.5), (99.5, 100.4) })
        {
            var row = new PartnerFinancialsYoyRow("Jan", last, now);
            double Dollars(string t) => double.Parse(t, System.Globalization.NumberStyles.Currency);
            var (ly, cy, diff) = (Cell(view, "LY", row), Cell(view, "CY", row), Cell(view, "DIFF", row));
            Assert.Equal(Dollars(cy) - Dollars(ly), Dollars(diff.TrimStart('+')));
        }
        Assert.Equal(0.ToString("C0"), new PartnerFinancialsYoyRow("Jan", 0, -0.4).CurrentYearText);   // not "-$0"
    });

    [Fact]
    public void NoCompleteMonth_FooterIsBlank() => FinancialsWindowRenderTests.WithTheApp(() =>   // 3-34
    {
        var vm = Partner(2026, new DateTime(2026, 1, 20), (202601, 100m, "CAD"), (202503, 50m, "CAD"));
        Assert.Empty(vm.YoyRows);
        Assert.Equal(("-", "-", "-"), (vm.YoyLastYearTotalText, vm.YoyCurrentYearTotalText, vm.YoyDifferenceTotalText));
        var bound = Logical(new PartnerFinancialsView()).OfType<TextBlock>().Select(t => BindingOperations.GetBinding(t, TextBlock.TextProperty)?.Path.Path).ToList();
        foreach (var path in new[] { "YoyLastYearTotalText", "YoyCurrentYearTotalText", "YoyDifferenceTotalText" }) Assert.Contains(path, bound);
        var some = Partner(2026, new DateTime(2026, 2, 20), (202601, 100m, "CAD"), (202501, 50m, "CAD"));
        Assert.Equal((50.ToString("C0"), 100.ToString("C0"), "+" + 50.ToString("C0")), (some.YoyLastYearTotalText, some.YoyCurrentYearTotalText, some.YoyDifferenceTotalText));
    });

    private static string Source(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            if (File.Exists(path)) return File.ReadAllText(path).Replace("\r\n", "\n");
        }
        throw new FileNotFoundException(string.Join("/", parts));
    }
}
