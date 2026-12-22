using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Controls;
using Kor.Operations;
using Xunit;

namespace Kor.Operations.App.Tests;

/// <summary>
/// Fixed-width DataGrid columns were cut to a sliver when a grid ran short of room ("$5,70(", a missing Prov. column,
/// "2026-10-2"; 2026-10-22). Covers: a pixel-width column gets its width as its floor; a star column and a column with
/// its own MinWidth are untouched; and the registered handler applies it to a real grid on first layout, so its fixed
/// column keeps its width in a grid narrower than its columns. Does NOT cover: a column added to a grid after its first
/// layout, or text wider than its column's stated width (that is still cut; the XAML width is the decision).
/// </summary>
public sealed class GridColumnFloorTests
{
    [Fact]
    public void AFixedColumnKeepsItsWidthAndOthersAreLeftAlone()
    {
        RunSta(() =>
        {
            var grid = new DataGrid();
            var fixedCol = new DataGridTextColumn { Width = 110 };
            var star = new DataGridTextColumn { Width = new DataGridLength(1, DataGridLengthUnitType.Star) };
            var own = new DataGridTextColumn { Width = 200, MinWidth = 150 };
            grid.Columns.Add(fixedCol);
            grid.Columns.Add(star);
            grid.Columns.Add(own);

            GridColumnFloor.Apply(grid);

            Assert.Equal(110, fixedCol.MinWidth);
            Assert.Equal(DataGridColumn.MinWidthProperty.DefaultMetadata.DefaultValue, star.MinWidth);
            Assert.Equal(150, own.MinWidth);
        });
    }

    [Fact]
    public void ARegisteredGridShorterThanItsColumnsDoesNotSqueezeAFixedColumn()
    {
        RunSta(() =>
        {
            GridColumnFloor.Register();
            var cost = new DataGridTextColumn { Header = "Cost", Width = 110 };
            var grid = new DataGrid { Width = 300, Height = 200 };
            grid.Columns.Add(new DataGridTextColumn { Header = "Project", Width = new DataGridLength(3, DataGridLengthUnitType.Star), MinWidth = 220 });
            grid.Columns.Add(cost);
            grid.Columns.Add(new DataGridTextColumn { Header = "Stage", Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 100 });
            var w = new Window { Content = grid, Width = 400, Height = 300, ShowInTaskbar = false, ShowActivated = false };
            try
            {
                w.Show();
                w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                Assert.True(cost.ActualWidth >= 110, $"EXPECTED Cost >= 110 px; ACTUAL {cost.ActualWidth}");
            }
            finally
            {
                w.Close();
            }
        });
    }

    /// <summary>
    /// Row 10464: a star column with no MinWidth shrinks to 20 px when its grid is short of room, so the P&amp;L line names,
    /// client names and project names were cut to a letter. Draws EVERY grid of the Financials and PM Tools XAML that has a
    /// star column, with the widths, floors and scroll mode its file gives it, at three grid widths: a side panel, a 1200
    /// window and a 1650 window. COVERS the drawn width of each star column. Does NOT cover: the cell template inside the
    /// column, a grid whose columns are built in code (the P&amp;L has its own test below), or text longer than the floor.
    /// </summary>
    [Theory]
    [InlineData(620)]
    [InlineData(1140)]
    [InlineData(1590)]
    public void EveryStarColumnOfTheFinancialsAndPmToolsGrids_StaysWideEnoughToRead(double gridWidth)
    {
        RunSta(() =>
        {
            GridColumnFloor.Register();
            var narrow = new List<string>();
            var grids = 0;
            foreach (var (name, xaml) in XamlGrids().Where(g => Columns(g.Grid).Any(c => Width(c).IsStar)))
            {
                grids++;
                var grid = new DataGrid { AutoGenerateColumns = false, HorizontalScrollBarVisibility = Scroll(xaml) };
                foreach (var c in Columns(xaml))
                {
                    var column = new DataGridTextColumn { Header = (string?)c.Attribute("Header") ?? "", Width = Width(c) };
                    if ((string?)c.Attribute("MinWidth") is { } min) column.MinWidth = double.Parse(min, CultureInfo.InvariantCulture);
                    grid.Columns.Add(column);
                }
                Draw(grid, gridWidth, () => narrow.AddRange(grid.Columns.Where(c => c.Width.IsStar && c.ActualWidth < 90)
                    .Select(c => $"{name} '{c.Header}' is {c.ActualWidth:0} px")));
            }
            Assert.True(grids >= 20, $"only {grids} grids with a star column were found");
            Assert.True(narrow.Count == 0, $"{narrow.Count} name columns too narrow at {gridWidth}: {string.Join("; ", narrow)}");
        });
    }

    /// <summary>Row 10464: these grids are wider than their window at its smallest size, so they must scroll sideways; Staff
    /// Utilization hid Billable %, Projects, Utilization % and Status at its default width.</summary>
    [Theory]
    [InlineData("PMTools/StaffUtilizationWindow.xaml", "UtilGrid")]
    [InlineData("PMTools/PmCapacityWindow.xaml", "UtilizationGrid")]
    [InlineData("PMTools/PmCapacityWindow.xaml", "DraftUtilizationGrid")]
    [InlineData("Financials/FinancialsWindow.xaml", "UtilizationGrid")]
    [InlineData("Financials/FinancialsWindow.xaml", "DraftUtilizationGrid")]
    [InlineData("Financials/FinancialsWindow.xaml", "ClientsGrid")]
    public void AGridWiderThanItsWindow_CanScrollSideways(string file, string grid)
        => Assert.NotEqual(ScrollBarVisibility.Disabled, Scroll(XamlGrids().Single(g => g.Name == $"{file} {grid}").Grid));

    /// <summary>The P&amp;L grid as the screen builds it (BindGrid), 11 months, after the grid is already on screen: the line
    /// names and every month keep their width at the 1400 and 1650 window sizes.</summary>
    [Theory]
    [InlineData(1290)]
    [InlineData(1540)]
    public void ThePnlGrid_KeepsItsLineNamesAndMonthsReadable(double gridWidth)
    {
        RunSta(() =>
        {
            GridColumnFloor.Register();
            var months = Enumerable.Range(1, 11).Select(m => $"{new DateTime(2026, m, 1).ToString("MMM-yy", CultureInfo.InvariantCulture)} (2026{m:00})").ToArray();
            var table = new DataTable();
            foreach (var c in new[] { "Section", "LineItem", "RowKind" }) table.Columns.Add(c, typeof(string));
            foreach (var c in new[] { "SectionSort", "LineSort" }) table.Columns.Add(c, typeof(int));
            table.Columns.Add("IsAllZero", typeof(bool));
            foreach (var c in months.Concat(new[] { "Current", "Prior", "MoM", "MoMPct", "YTD", "TTM", "PctOfRevenue" })) table.Columns.Add(c, typeof(decimal));
            var row = table.NewRow();
            (row["Section"], row["LineItem"], row["RowKind"], row["SectionSort"], row["LineSort"], row["IsAllZero"]) = ("Expenses", "Professional Registration & Dues (7720.00)", "Detail", 0, 0, false);
            table.Rows.Add(row);

            var grid = new DataGrid { AutoGenerateColumns = false };
            Draw(grid, gridWidth, () =>
            {
                Kor.Operations.Financials.PnlPresenterParts.BindGrid(grid, table, months, false, (text, _) => text);
                grid.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                var name = grid.Columns[0].ActualWidth;
                Assert.True(name >= 300, $"EXPECTED Line Item >= 300 px; ACTUAL {name}");
                var cut = grid.Columns.Skip(1).Where(c => c.ActualWidth < c.Width.Value - 0.5).Select(c => $"{c.Header} {c.ActualWidth:0}").ToList();
                Assert.True(cut.Count == 0, $"squeezed below their width: {string.Join(", ", cut)}");
            });
        });
    }

    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static IEnumerable<(string Name, XElement Grid)> XamlGrids()
    {
        var app = Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App");
        foreach (var folder in new[] { "Financials", "PMTools" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(app, folder), "*.xaml", SearchOption.AllDirectories))
                foreach (var grid in XDocument.Load(file, LoadOptions.SetLineInfo).Descendants(Wpf + "DataGrid"))
                    yield return ($"{Path.GetRelativePath(app, file).Replace('\\', '/')} {(string?)grid.Attribute(X + "Name") ?? "line " + ((System.Xml.IXmlLineInfo)grid).LineNumber}", grid);
    }

    private static List<XElement> Columns(XElement grid)
        => grid.Elements(Wpf + "DataGrid.Columns").Elements().Where(e => e.Name.LocalName.StartsWith("DataGrid", StringComparison.Ordinal)).ToList();

    private static DataGridLength Width(XElement column)
        => (DataGridLength)new DataGridLengthConverter().ConvertFromInvariantString((string?)column.Attribute("Width") ?? "Auto")!;

    private static ScrollBarVisibility Scroll(XElement grid)
        => Enum.Parse<ScrollBarVisibility>((string?)grid.Attribute("HorizontalScrollBarVisibility") ?? (string?)grid.Attribute("ScrollViewer.HorizontalScrollBarVisibility") ?? "Auto");

    private static void Draw(DataGrid grid, double width, Action check)
    {
        (grid.Width, grid.Height) = (width, 200);
        var w = new Window { Content = grid, Width = width + 60, Height = 300, Left = -20000, Top = -20000, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            w.Show();
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            check();
        }
        finally { w.Close(); }
    }

    private static void RunSta(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { failure = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }
}
