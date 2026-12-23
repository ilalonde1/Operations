#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Kor.Operations.App.Tests.PMTools;
using Kor.Operations.Financials;
using Xunit;
using static Kor.Operations.App.Tests.PMTools.InspectionsWindowRenderTests;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Row 10707 step 6: the nine layout and format faults of the look at 2fbbc96a (F6, F7, F9, F11 to F16), each on the real window or
/// view, drawn on made-up rows to PNGs a person opens (%TEMP%\kor-fin-layout). COVERS: the text a cell shows, and where the named
/// elements stand, at the sizes given. DOES NOT COVER: a live load, a real tooltip popup, or another window's text. A same-class fault
/// it would NOT catch: a percent on a screen that is not listed here, or a column cut off at a width not drawn.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class LayoutAndFormatsRow10707Tests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const string Dash = "—";
    private static readonly string Dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "kor-fin-layout")).FullName;

    // ── what is on the screen ────────────────────────────────────────────────────────────────────────────────────────────
    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var below in All<T>(child)) yield return below;
        }
    }

    private static string TextOf(TextBlock t) => t.Inlines.Count == 0 ? t.Text : new System.Windows.Documents.TextRange(t.ContentStart, t.ContentEnd).Text;

    private static double Left(FrameworkElement e, UIElement of) => e.TranslatePoint(new Point(), of).X;

    /// <summary>The text a grid's column shows for a row, by the column's own binding or template.</summary>
    private static string Cell(DataGridColumn column, object row)
    {
        FrameworkElement element;
        if (column is DataGridBoundColumn bound)
        {
            element = new TextBlock { DataContext = row };
            element.SetBinding(TextBlock.TextProperty, bound.Binding);
        }
        else
        {
            element = (FrameworkElement)((DataGridTemplateColumn)column).CellTemplate.LoadContent();
            element.DataContext = row;
        }
        var host = new ContentControl { Content = element };
        host.Measure(new Size(400, 60));
        host.Arrange(new Rect(0, 0, 400, 60));
        host.UpdateLayout();
        DrainDispatcher();
        return element is TextBlock one ? one.Text : string.Join("|", All<TextBlock>(element).Select(TextOf));
    }

    private static string HeaderOf(DataGridColumn c) => c.Header as string ?? (c.Header is Panel p ? string.Join(" ", p.Children.OfType<TextBlock>().Select(t => t.Text)) : "");

    private static DataGridColumn Column(DataGrid grid, string header) => grid.Columns.Single(c => HeaderOf(c) == header);

    private static DataGrid GridWith(DependencyObject root, params string[] headers)
        => All<DataGrid>(root).First(g => headers.All(h => g.Columns.Any(c => HeaderOf(c) == h)));

    private static FinancialsProjectRow NoFee() => new() { Wbs1 = "31004-01", Name = "Job with no fee", Pm = "Lee", Org = "CAD" };

    /// <summary>A job whose loss is a fifth of a percent of its billing, with nothing billed yet of a small part of its fee.</summary>
    private static FinancialsProjectRow SmallLoss() => new()
    {
        Wbs1 = "31005-01", Name = "Job with a small loss", Pm = "Lee", Org = "CAD", Fee = 100_000, FeeBilled = 100_000,
        EngLaborCost = 100_200 / 2.65, OverheadRate = 1.65, EngBudget = 300, EngHrs = 100, DraftBudget = 200, DraftHrs = 80,
    };

    // ── F6 ───────────────────────────────────────────────────────────────────────────────────────────────────────────────
    private static List<GlProfitLossService.LedgerTransactionDrilldownRow> Ledger() => Enumerable.Range(0, 30).Select(i =>
        new GlProfitLossService.LedgerTransactionDrilldownRow("AR", 202611, new DateTime(2026, 11, 30), $"000{43000 + i}", "Example (West Tower) Developments Limited Partnership",
            "4001.00", "IN", "Invoice Posting", i == 1 ? -12000m : 34200m, 1) { PostSeq = i < 25 ? 1 : 2 }).ToList();

    [Fact]
    public void F6_TheLedgerDrill_ShowsDatesAndAmounts_AndNothingIsCutOff() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var rows = Ledger();
        var tie = GlProfitLossService.TieToPostedLine(rows, rows.Where(r => r.PostSeq == 1).Sum(r => r.Amount));
        var plain = GlProfitLossView.DrilldownGrid(tie.Rows);
        plain.Measure(new Size(1200, 400));
        Assert.Equal("2026-11-30", Cell(Column(plain, "Date"), rows[0]));
        Assert.Equal(34200m.ToString("C0"), Cell(Column(plain, "Amount"), rows[0]));
        Assert.Equal(("TransDate", "Amount"), (Column(plain, "Date").SortMemberPath, Column(plain, "Amount").SortMemberPath));

        var make = typeof(GlProfitLossView).GetMethod("DrilldownWindow", Any);
        Assert.True(make != null, "the drill window cannot be drawn without being shown");
        var subtitle = $"{tie.Summary} | Org CAD, amounts in CAD";
        var window = (Window)make!.MakeGenericMethod(typeof(GlProfitLossService.LedgerTransactionDrilldownRow))
            .Invoke(null, new object?[] { null, "Revenue - Nov-26 (202611)", subtitle, tie.Rows, null })!;
        Render(window, Path.Combine(Dir, "f6-gl-drill.png"));
        var root = (FrameworkElement)window.Content;
        var words = All<TextBlock>(root).Single(t => t.Text == subtitle);
        Assert.Equal(TextWrapping.Wrap, words.TextWrapping);
        Assert.True(words.ActualHeight > 25, $"the subtitle is on one line ({words.ActualHeight:0} px high)");
        var grid = All<DataGrid>(root).Single();
        var needed = grid.Columns.Sum(c => c.ActualWidth);
        Assert.True(needed <= grid.ActualWidth, $"the columns need {needed:0} px, the grid has {grid.ActualWidth:0}");
    });

    // ── F7 ───────────────────────────────────────────────────────────────────────────────────────────────────────────────
    private static DataTable Statement()
    {
        var dt = new DataTable();
        foreach (var (name, type) in new[] { ("Section", typeof(string)), ("LineItem", typeof(string)), ("RowKind", typeof(string)), ("SectionSort", typeof(int)), ("LineSort", typeof(int)), ("IsAllZero", typeof(bool)), (GlProfitLossService.TotalBucketColumn, typeof(string)), ("LineGroupCode", typeof(short)) })
            dt.Columns.Add(name, type);
        foreach (var name in new[] { "Feb-26 (202602)", "Current", "Prior", "MoM", "MoMPct", "YTD", "TTM", "PctOfRevenue" }) dt.Columns.Add(name, typeof(decimal));
        void Add(string section, string line, string kind, int sort, int lineSort, string bucket, decimal amount, decimal? pct = null)
            => dt.Rows.Add(section, line, kind, sort, lineSort, false, bucket, DBNull.Value, amount, amount, DBNull.Value, DBNull.Value, (object?)pct ?? DBNull.Value, DBNull.Value, DBNull.Value, (object?)pct ?? DBNull.Value);
        Add("Summary", "Total Revenue", "GrandTotal", -1, 1, "", 541_000m, 1m);
        Add("Summary", "Total Expenses", "GrandTotal", -1, 2, "", -272_000m);
        Add("Summary", "Net Income", "GrandTotal", -1, 3, "", 269_000m, -0.0002m);
        Add("Revenue", "Revenue", "Detail", 1, 1, "Income", 439_000m);
        Add("Revenue", "Total", "SectionTotal", 1, 9, "", 439_000m);
        Add("Other Income", "Dividend Income", "Detail", 2, 1, "Income", 102_000m);
        Add("Other Income", "Total", "SectionTotal", 2, 9, "", 102_000m);
        Add("Expenses", "Rent", "Detail", 3, 1, "Expense", -272_000m);
        Add("Expenses", "Total", "SectionTotal", 3, 9, "", -272_000m);
        return dt;
    }

    [Fact]
    public void F7_EachTotalOfTheLedgerGrid_IsNamedByWhatItHolds_AndKeepsItsKey() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var table = Statement();
        var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, IsReadOnly = true, FontSize = 12 };
        PnlPresenterParts.BindGrid(grid, table, new[] { "Feb-26 (202602)" }, false, (text, _) => text);
        Render(new Window { Content = grid }, new Size(1250, 420), Path.Combine(Dir, "f7-gl-grid.png"));
        var shown = grid.Items.Cast<DataRowView>().ToDictionary(r => $"{r["Section"]}/{r["LineItem"]}", r => Cell(grid.Columns[0], r));
        Assert.Equal("Total Revenue (Revenue + Other Income)", shown["Summary/Total Revenue"]);
        Assert.Equal("Total Expenses", shown["Summary/Total Expenses"]);   // one section, and its name says it
        Assert.Equal("Net Income", shown["Summary/Net Income"]);
        Assert.Equal("Revenue section total", shown["Revenue/Total"]);
        Assert.Equal("Other Income section total", shown["Other Income/Total"]);
        Assert.Equal("Dividend Income", shown["Other Income/Dividend Income"]);

        // The key the cards, the trends and the drills find the rows by has not moved, and the drill still adds up to its total.
        Assert.Equal(541_000m, table.Rows.Cast<DataRow>().Single(r => (string)r["LineItem"] == "Total Revenue")["Current"]);
        var drill = FourthReviewFixesTests.TotalDrill(table, "GrandTotal", "Total Revenue");
        Assert.Equal(541_000m, drill.Sum(r => (decimal)r.GetType().GetProperty("CurrentRaw")!.GetValue(r)!));

        // The workbook reads as the screen.
        var export = PnlPresenterParts.BuildExportSnapshot(table, new[] { "Feb-26 (202602)" }, false);
        Assert.Contains(export.Rows, r => r.LineItem == "Total Revenue (Revenue + Other Income)");

        // F14 on this grid: a share that rounds to nothing.
        Assert.Equal(0m.ToString("P1"), Cell(Column(grid, "% Rev"), grid.Items.Cast<DataRowView>().Single(r => (string)r["LineItem"] == "Net Income")));
        Assert.Equal("", Cell(Column(grid, "% Rev"), grid.Items.Cast<DataRowView>().Single(r => (string)r["LineItem"] == "Rent")));
    });

    // ── F9 ───────────────────────────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void F9_EveryMetricTooltip_FitsAScreen768High_Whole() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var texts = FinancialMetricDefinitions.Definitions.Keys.Select(k => (Key: k, Text: FinancialMetricDefinitions.TryGetTooltipText(k) ?? "")).Where(t => t.Text.Length > 0).ToList();
        Assert.True(texts.Count > 100, $"only {texts.Count} tooltips");
        var tall = new List<string>();
        foreach (var (key, text) in texts)
        {
            var tip = new ToolTip { Content = text };
            tip.RaiseEvent(new RoutedEventArgs(ToolTip.OpenedEvent));
            var drawn = (TextBlock)tip.ContentTemplate.LoadContent();
            drawn.Text = text;
            drawn.FontFamily = SystemFonts.StatusFontFamily;
            drawn.FontSize = SystemFonts.StatusFontSize;
            drawn.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Assert.True(double.IsPositiveInfinity(drawn.MaxHeight), key + " is cut off");
            if (drawn.DesiredSize.Height > 700 || drawn.DesiredSize.Width > 1010) tall.Add($"{key} {drawn.DesiredSize.Width:0} x {drawn.DesiredSize.Height:0}");
            if (key == "GlPnL_NetIncomePeriod")
                Render(new Window { Content = new Border { Child = drawn, Padding = new Thickness(6) } }, new Size(1024, 768), Path.Combine(Dir, "f9-net-income-tip.png"));
        }
        Assert.True(tall.Count == 0, $"{tall.Count} of {texts.Count} do not fit: " + string.Join("; ", tall));
    });

    // ── F11 ──────────────────────────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void F11_BothNotesUnderNetIncome_StartAtTheSameEdge() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        const string note = "Left out: the dividend of $100,000 from KOR's own US company (account 4500), which is not billing; the GL P&L shows it as its own line.";
        var view = new GlProfitLossView();
        view.DataContext = new { SummaryNet = "$865,000", SummaryNetNote = note, SummaryNetNoteVisibility = Visibility.Visible, ErrorVisibility = Visibility.Collapsed, ReconciliationVisibility = Visibility.Collapsed };
        Render(new Window { Content = view }, new Size(1590, 700), Path.Combine(Dir, "f11-notes.png"));
        var first = All<TextBlock>(view).Single(t => t.Text == FinancialCaveats.BadDebtNote);
        var second = All<TextBlock>(view).Single(t => t.Text == note);
        Assert.Equal(Left(first, view), Left(second, view), 1);
    });

    // ── F12 ──────────────────────────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void F12_TheTrendWord_StandsBesideItsChart_AndNoChangeReadsMinusZero() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        Assert.Equal(0.0.ToString("P0"), new PartnerFinancialsYoyRow("Feb", 465_038, 464_743).ChangePercentText);
        Assert.Equal((-0.32).ToString("P0"), new PartnerFinancialsYoyRow("May", 100, 68).ChangePercentText);
        Assert.Equal("-", new PartnerFinancialsYoyRow("Jun", 0, 68).ChangePercentText);
        // Second look, fault 17: the difference is of the two figures as shown: 100.4 to 99.5 reads $100, $100 and +$0 (it read -$1).
        var rounded = new PartnerFinancialsYoyRow("Jul", 100.4, 99.5);
        Assert.Equal("+" + 0.ToString("C0"), rounded.DifferenceText);

        var view = new PartnerFinancialsView();
        var trends = All<DataGrid>(Laid(view, 1850, 900)).Concat(Logical<DataGrid>(view)).Distinct().Where(g => g.Columns.Any(c => c.Header is "TREND")).ToList();
        Assert.Equal(3, trends.Count);
        foreach (var column in trends.Select(g => g.Columns.Single(c => c.Header is "TREND")))
        {
            var cell = (Grid)((DataGridTemplateColumn)column).CellTemplate.LoadContent();
            cell.DataContext = new { PlottedMonths = new double[] { 9, 5, 7, 2, 4, 1 }, SparklineColor = "#FFEF4444", TrendArrow = "Down" };
            RenderSmall(new Window { Content = new Border { Child = cell, Width = column.Width.Value, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.White } },
                new Size(1400, 60), Path.Combine(Dir, "f12-trend.png"), 0);
            var word = cell.Children.OfType<TextBlock>().Single();
            var line = cell.Children.OfType<System.Windows.Shapes.Polyline>().Single();
            Assert.Equal(6, line.Points.Count);
            Assert.True(word.TranslatePoint(new Point(), cell).X >= line.Points.Max(p => p.X) + 2, "the word is drawn over the end of the line");
            Assert.True(cell.Width <= column.Width.Value, "the cell is wider than its column");
        }
    });

    private static FrameworkElement Laid(FrameworkElement e, double width, double height)
    {
        e.Measure(new Size(width, height));
        e.Arrange(new Rect(0, 0, width, height));
        e.UpdateLayout();
        DrainDispatcher();
        return e;
    }

    private static IEnumerable<T> Logical<T>(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T t) yield return t;
            foreach (var below in Logical<T>(child)) yield return below;
        }
    }

    /// <summary>As the shared renderer, for a picture too small for its "not blank" floor.</summary>
    private static void RenderSmall(Window window, Size size, string path, long floor)
    {
        try { InspectionsWindowRenderTests.Render(window, size, path); }
        catch (Xunit.Sdk.TrueException) when (new FileInfo(path).Length > floor) { }
    }

    // ── F13 ──────────────────────────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void F13_TheClientsPage_ShowsNoIds_NoGaps_AndTheReceivablesColumns() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        const string id = "0123456789ABCDEF0123456789ABCDEF";
        var vm = FinancialsR3OverviewTests.NewVm(out _);
        FinancialsWindowRenderTests.Fill(vm);
        vm.SectionIndex = 4;
        vm.ClientRows.Clear();
        for (var i = 0; i < 1200; i++)
            vm.ClientRows.Add(new ClientRollupRow { ClientId = id + i, ClientName = $"Client {i:0000} Developments Ltd.", ProjectCount = 1 + (i % 2), ActiveProjectCount = 1, LifetimeFee = 500_000 - i, LifetimeBilled = 385_000, LifetimeDirectLaborCost = 90_000, Outstanding = 40_000, Outstanding90Plus = 10_000,
                Projects = { new ClientProjectRow { Wbs1 = "31001-01", Name = "Example tower", Phase = "4.CD", IsActive = true, Fee = 500_000, FeeBilled = 385_000, Outstanding = 40_000, Outstanding90Plus = 10_000 } } });
        typeof(FinancialsViewModel).GetProperty("ClientsLeftOut", Any)!.SetValue(vm, new ClientsLeftOut(340, 5867, 180));
        foreach (var p in typeof(FinancialsViewModel).GetProperties().Where(p => p.Name.StartsWith("Client", StringComparison.Ordinal)))
            typeof(FinancialsViewModel).GetMethod("OnPropertyChanged", Any)!.Invoke(vm, new object[] { p.Name });
        vm.ClientView.Refresh();
        vm.SelectedClient = vm.ClientRows[1];

        foreach (var width in new[] { 1900, 1400 })
        {
            var window = new FinancialsWindow(vm);
            Render(window, new Size(width, 1000), Path.Combine(Dir, $"f13-clients-{width}.png"));
            var root = (FrameworkElement)window.Content;
            var texts = All<TextBlock>(root).Where(t => t.IsVisible || t.ActualWidth > 0).Select(TextOf).ToList();
            Assert.DoesNotContain(texts, t => t.Contains(id, StringComparison.Ordinal));
            Assert.Contains($"600 repeat ({0.5:P0} of the {1200:N0} with a fee or a billing)", texts);
            Assert.Contains($"{385_000:C0} ({(385_000 / 499_999.0):P0})", texts);
            Assert.Contains($"{1200:N0} of the {1540:N0} clients with a project in Deltek; the other 340 are not listed, because their {5867:N0} projects (180 active) have no fee, no billing and no open AR", texts);

            var cut = All<TextBlock>(root).Where(t => t.ActualWidth > 0 && TextOf(t).Contains(" repeat (", StringComparison.Ordinal) && t.TextWrapping == TextWrapping.NoWrap).ToList();
            Assert.True(cut.Count == 0, "the repeat line is cut off on a narrow card");

            var grid = (DataGrid)window.FindName("ClientsGrid");
            var names = All<TextBlock>(grid).Where(t => t.Text.EndsWith("Developments Ltd.", StringComparison.Ordinal)).Select(t => Math.Round(Left(t, grid), 1)).Distinct().ToList();
            Assert.True(names.Count == 1, "the names start at " + string.Join(", ", names));

            foreach (var g in new[] { grid, GridWith(root, "Project #", "90+") })
            {
                var last = g.Columns.Single(c => HeaderOf(c).StartsWith("90+", StringComparison.Ordinal));
                var right = g.Columns.Where(c => c.Visibility == Visibility.Visible && c.DisplayIndex <= last.DisplayIndex).Sum(c => c.ActualWidth);
                if (width == 1900 || ReferenceEquals(g, grid))
                    Assert.True(right <= g.ActualWidth - SystemParameters.VerticalScrollBarWidth, $"at {width} the receivables end at {right:0} of {g.ActualWidth:0} px ({(ReferenceEquals(g, grid) ? "clients" : "jobs")})");
            }
        }
    });

    // ── F14 ──────────────────────────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void F14_NothingToDivideBy_IsADash_AndRoundedToNothing_IsZeroWithoutASign() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var (none, small) = (NoFee(), SmallLoss());
        Assert.InRange(small.Margin, -0.0049, -0.0001);   // the case: "P0" writes it "-0%"
        var vm = FinancialsR3OverviewTests.NewVm(out _);
        FinancialsWindowRenderTests.Fill(vm);
        foreach (var j in new[] { none, small }) { vm.Rows.Add(j); vm.UtilizationRows.Add(UtilizationRow.FromProject(j)); vm.DraftUtilizationRows.Add(DraftUtilizationRow.FromProject(j)); }
        vm.SectionIndex = 0;
        var window = new FinancialsWindow(vm);
        Render(window, new Size(2900, 1300), Path.Combine(Dir, "f14-overview.png"));

        var (zero, full) = (0.0.ToString("P0"), 1.0.ToString("P0"));
        var jobs = GridWith((FrameworkElement)window.Content, "Supplier Costs", "% Billed", "Eng Budget");
        Assert.Equal((Dash, full), (Cell(Column(jobs, "% Billed"), none), Cell(Column(jobs, "% Billed"), small)));
        Assert.Equal(zero, Cell(Column(jobs, "Margin"), small));
        Assert.Equal(Dash, Cell(Column(jobs, "Margin"), none));
        Assert.Equal((Dash, Dash), (Cell(Column(jobs, "Eng Budget"), none), Cell(Column(jobs, "Draft Budget"), none)));
        Assert.Equal(300.0.ToString("N1"), Cell(Column(jobs, "Eng Budget"), small));
        var nothingBilled = new FinancialsProjectRow { Fee = 1000 };
        Assert.Equal(zero, Cell(Column(jobs, "% Billed"), nothingBilled));   // a fee with nothing billed is a real 0%
        Assert.Equal(("PercentBilledWithUnposted", "Margin", "EngBudget", "DraftBudget"),
            (Column(jobs, "% Billed").SortMemberPath, Column(jobs, "Margin").SortMemberPath, Column(jobs, "Eng Budget").SortMemberPath, Column(jobs, "Draft Budget").SortMemberPath));

        foreach (var (row, budget) in new (object, string)[] { (UtilizationRow.FromProject(none), "Eng Budget"), (DraftUtilizationRow.FromProject(none), "Draft Budget") })
        {
            var grid = Logical<DataGrid>(window).First(g => g.Columns.Any(c => HeaderOf(c) == budget) && g.Columns.All(c => HeaderOf(c) != "Supplier Costs"));
            Assert.Equal((Dash, Dash), (Cell(Column(grid, budget), row), Cell(Column(grid, "% Billed"), row)));
        }

        var page = new ProjectFinancialDetailWindow(none);
        Render(page, Path.Combine(Dir, "f14-job-no-fee.png"));
        string Under(string label) => All<StackPanel>((FrameworkElement)page.Content).Where(p => p.Children.Count >= 2 && All<TextBlock>(p.Children[0]).Append(p.Children[0] as TextBlock).Any(t => t?.Text == label))
            .Select(p => p.Children[1]).OfType<TextBlock>().First().Text;
        Assert.Equal((Dash, Dash, Dash, "no budget"), (Under("% Billed"), Under("Backlog %"), Under("Hours Budgeted"), Under("Hours Remaining")));
        Assert.Equal(Dash, Cell(Column(GridWith((FrameworkElement)page.Content, "Discipline"), "% of Total"), ((System.Collections.IEnumerable)page.DataContext.GetType().GetProperty("Disciplines")!.GetValue(page.DataContext)!).Cast<object>().First()));

        Assert.Equal((Dash, Dash), (new BacklogRowVm("1", "a", "p", 0, 0, 0, 0, 0, 0, false).PercentBilledWithUnpostedText, new BillingsRowVm("1", "a", "p", 0, 0, 0, 0, 0, 0, false).PercentBilledWithUnpostedText));
    });

    // ── F15 ──────────────────────────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void F15_TheYearsOfAUsJob_StandUnderTheFigures_AndPushNoneAside() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        double Place(string? years, string file)
        {
            var page = new ProjectFinancialDetailWindow(new FinancialsProjectRow { Wbs1 = "31006-01", Name = "Example US job", Pm = "Lee", Org = "USA", Fee = 400_000, FeeBilled = 300_000, SubconsultantCost = 200, EngBudget = 300, EngHrs = 100 });
            var block = (TextBlock)page.FindName("FxSplitText");
            if (years != null) { block.Text = years; block.Visibility = Visibility.Visible; }
            Render(page, Path.Combine(Dir, file));
            var root = (FrameworkElement)page.Content;
            var supplier = All<TextBlock>(root).Single(t => t.Text == "Supplier Costs");
            if (years != null) Assert.True(block.ActualHeight > 40 && Left(block, root) < 60, $"the years stand at {Left(block, root):0}, {block.ActualHeight:0} px high");
            return Left(supplier, root);
        }
        var lines = string.Join("\n", new[] { "US dollars in this total, by the year invoiced:" }.Concat(Enumerable.Range(2021, 6).Select(y => $"{y}: USD 50,000.00 x 1.36 (provisional) = CAD 68,000.00")).Append("In the total shown: USD 300,000.00 x 1.36, the 2026 rate (provisional) = CAD 408,000.00"));
        Assert.Equal(Place(null, "f15-job-plain.png"), Place(lines, "f15-job-years.png"), 1);
    });

    // ── F16 ──────────────────────────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void F16_TheReceivablesRows_NameTheProjectManager_WithoutTheCode_UnlessTwoShareIt()
    {
        KpiArOutstandingRow Row(string job, string pm) => new(job, "Example", pm, 100, 100, 0, 0, 0, new DateTime(2026, 11, 1));
        var ar = new[] { Row("1", "Pat Example (P0002)"), Row("2", "Lee Same (P0010)"), Row("3", "Lee Same (P0011)"), Row("4", "P0099"), Row("5", "Sam Example (Jr)"), Row("6", "") };
        var invoices = new[] { new KpiArInvoiceRow("1", "Example", "Pat Example (P0002)", "42", "C", "Client", null, null, 3, 100) };
        var ctor = typeof(MetricDetailVm).GetConstructors(Any).OrderByDescending(c => c.GetParameters().Length).First();
        var vm = (MetricDetailVm)ctor.Invoke(ctor.GetParameters().Select(p => p.Name switch
        {
            "arOutstandingRows" => ar,
            "arInvoiceRows" => invoices,
            _ => p.HasDefaultValue ? p.DefaultValue : p.ParameterType == typeof(string) ? "" : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null,
        }).ToArray());
        Assert.Equal(new[] { "1=Pat Example", "2=Lee Same (P0010)", "3=Lee Same (P0011)", "4=P0099", "5=Sam Example (Jr)", "6=" }, vm.PagedArOutstandingRows.Select(r => $"{r.Wbs1}={r.Pm}").OrderBy(s => s, StringComparer.Ordinal));
        Assert.Equal("Pat Example", Assert.Single(vm.PagedArInvoiceRows).Pm);
        Assert.DoesNotContain("P0002", vm.ToClipboardText(), StringComparison.Ordinal);
    }

    // ── The second look (23 Dec 2026): what the first nine left, drawn at the look's laptop size ─────────────────────────────────────
    private static readonly Size Laptop = new(1554, 978);

    private static string Shown(DependencyObject root, string label)
    {
        var texts = All<TextBlock>(root).ToList();
        return texts[texts.FindIndex(t => t.Text == label) + 1].Text;
    }

    /// <summary>Fault 17: the Partner year-over-year difference is the difference of the two figures shown (each to the dollar, then
    /// subtracted). COVERS the DIFF cell of a month and the Difference under the table, read off the drawn YoY tab, against the LY and CY
    /// drawn beside them. NOT the CHANGE percent (still from the unrounded figures), nor the grids' YOY column, whose prior year is not
    /// shown. Would miss a difference on another screen taken from the cents.</summary>
    [Fact]
    public void Look2_Item3_ThePartnerDifference_IsTheDifferenceOfTheTwoFiguresShown() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        double Dollars(string text) => double.Parse(new string(text.Where(char.IsDigit).ToArray()), System.Globalization.CultureInfo.InvariantCulture);
        var options = new Kor.Operations.App.Options.FinancialsOptions();
        var vm = new PartnerFinancialsViewModel(new BilledFinancialsService(new Kor.Operations.App.Options.DeltekOdbcOptions(), options), options);
        vm.YoyRows.Add(new PartnerFinancialsYoyRow("Jan", 5_211_352.4, 4_523_901.6));   // shown 5,211,352 and 4,523,902: 687,450, not the 687,451 of the cents
        vm.YoyRows.Add(new PartnerFinancialsYoyRow("Feb", 1_000.4, 2_000.4));
        typeof(PartnerFinancialsViewModel).GetField("_shownYear", Any)!.SetValue(vm, (int?)vm.SelectedYear);   // as after a load, or the tables stay hidden

        var view = new PartnerFinancialsView { DataContext = vm };
        var window = new Window { Content = view };
        var tabs = Logical<TabControl>(view).First(t => t.Items.OfType<TabItem>().Any(i => i.Header is "YoY"));
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(i => i.Header is "YoY");
        Render(window, Laptop, Path.Combine(Dir, "look2-item3-partner-yoy.png"));

        var grid = All<DataGrid>(view).Single(g => g.Columns.Any(c => c.Header is "DIFF"));
        foreach (var row in vm.YoyRows)
        {
            var (ly, cy, diff) = (Cell(Column(grid, "LY"), row), Cell(Column(grid, "CY"), row), Cell(Column(grid, "DIFF"), row));
            Assert.Equal(Math.Abs(Dollars(cy) - Dollars(ly)), Dollars(diff));
            Assert.Equal(Dollars(cy) >= Dollars(ly) ? '+' : '-', diff[0]);
        }
        Assert.Equal("-" + 687_450.ToString("C0"), vm.YoyRows[0].DifferenceText);
        Assert.Equal(Math.Abs(Dollars(Shown(view, "CY Total")) - Dollars(Shown(view, "LY Total"))), Dollars(Shown(view, "Difference")));
        Assert.Equal("-" + 686_451.ToString("C0"), Shown(view, "Difference"));   // 5,212,353 (from 5,212,352.8) less 4,525,902: of the totals as shown
    });

    private static Rect BoxOf(FrameworkElement e, UIElement of) => new(e.TranslatePoint(new Point(), of), new Size(e.ActualWidth, e.ActualHeight));

    /// <summary>New 1: PM Capacity at laptop width: the search box of the totals strip stands clear of the Fee Remaining label and its
    /// info icon, inside the window, and still wide enough to type in. COVERS that one pair at 1520 wide (the room the look's 1554
    /// window left its content beside the scroll bar) and at 1900, on made-up jobs whose figures are as long as the live ones. NOT the
    /// other tiles of the strip against each other, nor a width under 1520.</summary>
    [Theory]
    [InlineData(1520)]
    [InlineData(1900)]
    public void Look2_Item4_TheCapacitySearchBox_StandsClearOfFeeRemaining(int width) => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var pm = new Kor.Operations.PMTools.PmToolsViewModel(new FinancialsService(new Kor.Operations.App.Options.DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn" }, new Kor.Operations.App.Options.FinancialsOptions()));
        for (var i = 0; i < 60; i++)
        {
            var (over, none) = (i % 4 == 0, i % 10 == 9);
            var job = new FinancialsProjectRow
            {
                Wbs1 = $"31{i:000}-01", Name = "Made-up job " + i, Pm = "Lee", Org = "CAD", Fee = 400_000, FeeBilled = 348_000,
                EngBudget = none ? 0 : 400, EngHrs = over ? 560 : 160, DraftBudget = none ? 0 : 300, DraftHrs = over ? 430 : 125,
            };
            job.DeliveryResult = DeliveryConfidenceCalculator.Compute(job);
            pm.ProjectRows.Add(Kor.Operations.PMTools.PmProjectRow.FromProject(job, 1.36));
            pm.UtilizationRows.Add(UtilizationRow.FromProject(job));
        }
        typeof(Kor.Operations.PMTools.PmToolsViewModel).GetMethod("RecalcKpis", Any)!.Invoke(pm, null);
        typeof(Kor.Operations.PMTools.PmToolsViewModel).GetField("_shownWatchlistOnly", Any)!.SetValue(pm, (bool?)true);   // as after a load, or the figures stay hidden

        var window = new Kor.Operations.PMTools.PmCapacityWindow(pm);
        Render(window, new Size(width, 978), Path.Combine(Dir, $"look2-item4-capacity-{width}.png"));
        var root = (FrameworkElement)window.Content;
        var fee = BoxOf((FrameworkElement)VisualTreeHelper.GetParent(All<TextBlock>(root).Single(t => t.Text == "Fee Remaining")), root);
        var label = All<TextBlock>(root).Where(t => t.Text == "Search").OrderBy(t => BoxOf(t, root).Top).First();
        var box = BoxOf(All<TextBox>((DependencyObject)VisualTreeHelper.GetParent(label)).Single(), root);
        Assert.True(BoxOf(label, root).Left >= fee.Right + 16, $"\"Search\" starts at {BoxOf(label, root).Left:0}; Fee Remaining and its icon end at {fee.Right:0}");
        Assert.True(box.Left >= fee.Right + 16, $"the search box starts at {box.Left:0}; Fee Remaining and its icon end at {fee.Right:0}");
        Assert.True(box.Right <= root.ActualWidth, $"the search box ends at {box.Right:0} in a window {root.ActualWidth:0} wide");
        Assert.True(box.Width >= 140, $"the search box is {box.Width:0} wide");
        if (width == 1900) Assert.Equal(220, box.Width, 1);
    });

    private static T Above<T>(DependencyObject e) where T : DependencyObject
    {
        for (var up = VisualTreeHelper.GetParent(e); up != null; up = VisualTreeHelper.GetParent(up)) if (up is T t) return t;
        throw new InvalidOperationException($"no {typeof(T).Name} above the element");
    }

    /// <summary>New 2: the Workload Meeting at laptop height: the priorities show four jobs or more whole, and the listings keep their
    /// filters and room for a PM under them. The real window and panel on a made-up store (one meeting, eight prioritised jobs, none
    /// with a deadline read). COVERS 1554 x 930, the room the look's picture gave the window's content. NOT a meeting whose jobs have
    /// deadlines read, a note of several lines (its row grows), or a height under 930.</summary>
    [Fact]
    public void Look2_Item5_TheMeetingsPriorities_ShowFourJobsWhole_AndTheListingsKeepTheirRoom() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var meeting = new Kor.Operations.Data.WorkloadMeeting { Id = Guid.NewGuid(), MeetingDate = DateTime.Today, CreatedAt = DateTime.UtcNow, CreatedBy = "made-up" };
        var store = new Moq.Mock<Kor.Operations.Data.IWorkloadMeetingStore>();
        store.SetupGet(s => s.AllowsNotesWithoutPriority).Returns(true);
        store.Setup(s => s.EnsureTablesAsync(Moq.It.IsAny<System.Threading.CancellationToken>())).Returns(System.Threading.Tasks.Task.CompletedTask);
        store.Setup(s => s.GetAllMeetingsAsync(Moq.It.IsAny<System.Threading.CancellationToken>())).Returns(() => System.Threading.Tasks.Task.FromResult<IReadOnlyList<Kor.Operations.Data.WorkloadMeeting>>(new[] { meeting }));
        store.Setup(s => s.GetProjectsForMeetingAsync(Moq.It.IsAny<Guid>(), Moq.It.IsAny<System.Threading.CancellationToken>())).Returns(() => System.Threading.Tasks.Task.FromResult<IReadOnlyList<Kor.Operations.Data.WorkloadMeetingProject>>(Enumerable.Range(0, 8).Select(i =>
            new Kor.Operations.Data.WorkloadMeetingProject { Id = Guid.NewGuid(), MeetingId = meeting.Id, Wbs1 = $"31{i:000}-01", Priority = i % 5 + 1, Notes = i % 3 == 0 ? "Made-up note: confirm the revised schedule." : null }).ToArray()));
        var panel = new Kor.Operations.App.PMTools.WorkloadMeetingPanelViewModel(store.Object, "look@example.test",
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Kor.Operations.App.PMTools.WorkloadMeetingPanelViewModel>.Instance, System.Windows.Threading.Dispatcher.CurrentDispatcher);
        var load = panel.LoadAsync();
        for (var i = 0; i < 500 && !load.IsCompleted; i++) { DrainDispatcher(); System.Threading.Thread.Sleep(10); }   // its reads come back on another thread
        Assert.True(load.IsCompletedSuccessfully, $"the made-up meeting did not load: {load.Exception}");
        Assert.Equal(8, panel.NoDeadlineProjects.Count);

        var pm = new Kor.Operations.PMTools.PmToolsViewModel(new FinancialsService(new Kor.Operations.App.Options.DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn" }, new Kor.Operations.App.Options.FinancialsOptions()));
        var window = new Kor.Operations.PMTools.WorkloadMeetingWindow(pm, panel);
        Render(window, new Size(1554, 930), Path.Combine(Dir, "look2-item5-meeting.png"));

        var jobs = (ItemsControl)window.FindName("NoDeadlineListItems");
        var scroll = Above<ScrollViewer>(jobs);
        var rows = Enumerable.Range(0, jobs.Items.Count).Select(i => BoxOf((FrameworkElement)jobs.ItemContainerGenerator.ContainerFromIndex(i), scroll)).ToList();
        var whole = rows.Count(r => r.Height > 20 && r.Top >= 0 && r.Bottom <= scroll.ViewportHeight + 0.5);
        Assert.True(whole >= 4, $"{whole} of {rows.Count} prioritised jobs are whole in a list {scroll.ViewportHeight:0} high (rows {rows[0].Height:0} high, the first at {rows[0].Top:0})");

        var listings = (ScrollViewer)window.FindName("ListingsScroll");
        Assert.True(listings.ActualHeight >= 240, $"the listings are {listings.ActualHeight:0} high");
        Assert.True(listings.ActualHeight >= 0.4 * (listings.ActualHeight + scroll.ViewportHeight), $"the listings have {listings.ActualHeight:0} against the priorities' {scroll.ViewportHeight:0}");
        panel.Dispose();
    });

    /// <summary>New 5: the total row of the dividend's "named again" section said only "Total". COVERS the name on the ledger grid and
    /// in the workbook's rows, and that the row keeps its key. NOT another section named by a whole sentence (it keeps "Total").</summary>
    [Fact]
    public void Look2_Item6_TheTotalOfTheLinesNamedAgain_IsNamedByWhatItHolds_OnTheScreenAndInTheWorkbook() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var table = Statement();
        var section = GlProfitLossService.OwnDividendInTotalsSection;
        var like = table.Rows.Cast<DataRow>().Single(r => (string)r["Section"] == "Other Income" && (string)r["RowKind"] == "SectionTotal");
        foreach (var (line, kind, lineSort) in new[] { ("Dividend from KOR's own US company (4500.00)", "Detail", 1), ("Total", "SectionTotal", 9) })
        {
            var row = table.Rows.Add(like.ItemArray);
            (row["Section"], row["LineItem"], row["RowKind"], row["SectionSort"], row["LineSort"]) = (section, line, kind, 8, lineSort);
        }
        var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, IsReadOnly = true, FontSize = 12 };
        PnlPresenterParts.BindGrid(grid, table, new[] { "Feb-26 (202602)" }, false, (text, _) => text);
        Render(new Window { Content = grid }, new Size(1250, 480), Path.Combine(Dir, "look2-item6-gl-grid.png"));
        var total = grid.Items.Cast<DataRowView>().Single(r => (string)r["Section"] == section && (string)r["RowKind"] == "SectionTotal");
        Assert.Equal("Total of account 4500, named again", Cell(grid.Columns[0], total));
        Assert.Equal("Total", total["LineItem"]);   // the key has not moved

        var export = PnlPresenterParts.BuildExportSnapshot(table, new[] { "Feb-26 (202602)" }, false);
        Assert.Equal(new[] { "Dividend from KOR's own US company (4500.00)", "Total of account 4500, named again" }, export.Rows.Where(r => r.Section == section).Select(r => r.LineItem).ToArray());
        Assert.DoesNotContain(export.Rows, r => r.LineItem == "Total");
    });

    /// <summary>Where the character at <paramref name="index"/> of a text block's text is drawn.</summary>
    private static Rect CharBox(TextBlock block, int index)
    {
        for (var p = block.ContentStart; p != null; p = p.GetNextContextPosition(System.Windows.Documents.LogicalDirection.Forward))
        {
            if (p.GetPointerContext(System.Windows.Documents.LogicalDirection.Forward) != System.Windows.Documents.TextPointerContext.Text) continue;
            var run = p.GetTextInRun(System.Windows.Documents.LogicalDirection.Forward);
            if (index < run.Length) return p.GetPositionAtOffset(index)!.GetCharacterRect(System.Windows.Documents.LogicalDirection.Forward);
            index -= run.Length;
        }
        throw new InvalidOperationException("the text block holds no such character");
    }

    /// <summary>New 8: the client detail at laptop width: a line of the US dollar split that is too long wraps between amounts, and no
    /// amount is parted from its currency (it broke as "= CAD" and, under it, the amount). COVERS every USD and CAD amount of the split
    /// drawn in the client detail at 1554 wide, on a made-up client. NOT the same text in the job detail and the tile detail (other
    /// text blocks, wider), nor the text copied from them.</summary>
    [Fact]
    public void Look2_Item7_TheClientsSplit_KeepsEachAmountOnOneLineWithItsCurrency() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var vm = FinancialsR3OverviewTests.NewVm(out _);
        FinancialsWindowRenderTests.Fill(vm);
        vm.SectionIndex = 4;
        vm.ClientRows.Clear();
        for (var i = 0; i < 12; i++)
            vm.ClientRows.Add(new ClientRollupRow { ClientId = "C" + i, ClientName = $"Client {i:0000} Developments Ltd.", ProjectCount = 1, ActiveProjectCount = 1, LifetimeFee = 500_000 - i, LifetimeBilled = 385_000, LifetimeDirectLaborCost = 90_000,
                Projects = { new ClientProjectRow { Wbs1 = "31001-01", Name = "Example tower", Phase = "4.CD", IsActive = true, Fee = 500_000, FeeBilled = 385_000, Outstanding = 40_000, Outstanding90Plus = 10_000 } } });
        vm.ClientView.Refresh();
        vm.SelectedClient = vm.ClientRows[1];
        // The opened client's own read (no Deltek here) answers first, with its "could not be read" line; the made-up text goes in after it.
        for (var i = 0; i < 500 && vm.SelectedClientFxSplit.Length == 0; i++) { DrainDispatcher(); System.Threading.Thread.Sleep(10); }
        Assert.Contains("could not be read", vm.SelectedClientFxSplit, StringComparison.Ordinal);
        var split = string.Join("\n", new[] { "US dollars in this total, by the year invoiced:" }
            .Concat(Enumerable.Range(2021, 6).Select(y => $"{y}: USD 150,000.00 x 1.36 (provisional) = CAD 204,000.00"))
            .Append("Sum of the years: USD 1,352,177.29 = CAD 1,838,961.11")
            .Append("In the total shown: USD 1,352,177.29 x 1.36, the 2026 rate (provisional) = CAD 1,838,961.11"));
        typeof(FinancialsViewModel).GetProperty(nameof(FinancialsViewModel.SelectedClientFxSplit))!.SetValue(vm, split);

        var window = new FinancialsWindow(vm);
        Render(window, Laptop, Path.Combine(Dir, "look2-item7-client-detail.png"));
        var block = All<TextBlock>((FrameworkElement)window.Content).Single(t => System.Windows.Automation.AutomationProperties.GetName(t) == "US dollars by year");
        var text = TextOf(block);
        Assert.Contains("In the total shown", text, StringComparison.Ordinal);
        var last = text.LastIndexOf("In the total shown", StringComparison.Ordinal);
        Assert.True(CharBox(block, text.TrimEnd().Length - 1).Top > CharBox(block, last).Top + 5, "the long line did not wrap at this width, so this drawing proves nothing");

        var amounts = System.Text.RegularExpressions.Regex.Matches(text, @"(USD|CAD)\s[0-9,]+\.[0-9]{2}");
        Assert.Equal(16, amounts.Count);
        foreach (System.Text.RegularExpressions.Match amount in amounts)
            Assert.True(Math.Abs(CharBox(block, amount.Index).Top - CharBox(block, amount.Index + amount.Length - 1).Top) < 1,
                $"\"{amount.Value.Replace('\u00A0', ' ')}\" at {amount.Index} is drawn on two lines");
    });

    /// <summary>The last look, fault 2: the client's detail (the Clients section) at laptop size showed half a row of its job table, cut
    /// by the window's bottom edge. The job table holds four whole rows or more, and it is either whole inside the detail card or the
    /// detail scrolls as one to bring it there; at 1900 x 1032 nothing scrolls and the table still fills the card. Drawn with the split's
    /// real lines (FxYearSplit.Lines, the 2025 line among them) on a made-up client of six jobs. COVERS: 1554 x 978 and 1900 x 1032,
    /// a US client with six years of billing. NOT: a split of more years, another width, the other sections, or what a wheel over the
    /// job table scrolls. A same-class fault it would NOT catch: a table cut at a height between or below these two.</summary>
    [Theory]
    [InlineData(1554, 978)]
    [InlineData(1900, 1032)]
    public void Look3_Item2_TheClientsJobTable_ShowsFourRowsWhole_OrTheDetailScrollsAsOne(int width, int height) => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var vm = FinancialsR3OverviewTests.NewVm(out _);
        FinancialsWindowRenderTests.Fill(vm);
        vm.SectionIndex = 4;
        vm.ClientRows.Clear();
        for (var i = 0; i < 12; i++)
        {
            var client = new ClientRollupRow { ClientId = "C" + i, ClientName = $"Client {i:0000} Developments Ltd.", ProjectCount = 6, ActiveProjectCount = 2, LifetimeFee = 3_000_000 - i, LifetimeBilled = 2_310_000, LifetimeDirectLaborCost = 540_000 };
            for (var j = 0; j < 6; j++)
                client.Projects.Add(new ClientProjectRow { Wbs1 = $"3100{j}-01", Name = "Example tower " + (j + 1), Phase = "4.CD", IsActive = j < 2, Fee = 500_000, FeeBilled = 385_000, Outstanding = 40_000, Outstanding90Plus = 10_000 });
            vm.ClientRows.Add(client);
        }
        vm.ClientView.Refresh();
        vm.SelectedClient = vm.ClientRows[1];
        for (var i = 0; i < 500 && vm.SelectedClientFxSplit.Length == 0; i++) { DrainDispatcher(); System.Threading.Thread.Sleep(10); }
        // The split's own lines, from the builder the window uses: made-up US dollars, 2025 at the entered final rate.
        var rates = FxRates.Build(new[] { new FxDailyRate(new DateOnly(2026, 12, 21), 1.393639m) }, new[] { new FxYearFinalRate(2025, 1.3985m, "made up") },
            FxConfiguredRates.From(new Kor.Operations.App.Options.FinancialsOptions { BilledUsdToCadRate = "1.36", UsdToCadRateByYear = "2021:1.253526,2022:1.301267,2023:1.349669,2024:1.369795" }), new DateOnly(2026, 12, 22));
        var split = FxYearSplit.Build(rates, Enumerable.Range(2021, 6).Select(y => (y, 150_000m + y)), FxConfiguredUse.ByYear)!.ToText();
        typeof(FinancialsViewModel).GetProperty(nameof(FinancialsViewModel.SelectedClientFxSplit))!.SetValue(vm, split);
        // The Total Clients tile's note of the clients not listed, as the live page carries it: it takes height from the detail.
        typeof(FinancialsViewModel).GetProperty(nameof(FinancialsViewModel.ClientsLeftOut))!.SetValue(vm, new ClientsLeftOut(340, 5_867, 180));

        var window = new FinancialsWindow(vm);
        Render(window, new Size(width, height), Path.Combine(Dir, $"look3-item2-client-detail-{width}.png"));
        var root = (FrameworkElement)window.Content;
        var grid = GridWith(root, "Project #", "Opened");
        var card = All<Border>(root).Last(b => b.IsAncestorOf(grid) && !grid.IsAncestorOf(b) && b.Padding == new Thickness(0) && b.ActualHeight > grid.ActualHeight + 100);
        var rowsArea = All<ScrollContentPresenter>(grid).First();
        var rows = All<DataGridRow>(grid).ToList();
        var whole = rows.Count(r => BoxOf(r, rowsArea).Top >= -0.5 && BoxOf(r, rowsArea).Bottom <= rowsArea.ActualHeight + 0.5);
        Assert.True(whole >= 4, $"the job table shows {whole} of its 6 rows whole (it is {grid.ActualHeight:N0} high) at {width} x {height}");

        // Whole inside the card as drawn, or the detail scrolls as one and its scroll reaches the table's foot.
        var scroll = All<ScrollViewer>(card).FirstOrDefault(s => s.IsAncestorOf(grid));
        var below = BoxOf(grid, root).Bottom - BoxOf(card, root).Bottom;
        if (width >= 1900)
        {
            Assert.True(scroll is null || scroll.ScrollableHeight < 0.5, $"at {width} x {height} the detail scrolls by {scroll?.ScrollableHeight:N0}: it fitted whole before");
            Assert.InRange(-below, 0, 14);   // the table still fills the card to its foot
        }
        else
            Assert.True(below <= 0.5 || (scroll is not null && scroll.ScrollableHeight >= below), $"the job table runs {below:N0} past the card's foot and the detail scrolls by {scroll?.ScrollableHeight:N0} at {width} x {height}");
        Assert.True(BoxOf(card, root).Bottom <= root.ActualHeight + 0.5, "the detail card runs past the window's foot");
    });
}
