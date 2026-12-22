#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using Kor.Operations.App.Tests.PMTools;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Kor.Operations.Services;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Row 10464: draws the Financials window's Overview, Clients and Forecast pages, the PM Capacity window and a project detail
/// on fixture rows, to PNGs a person opens and LOOKS at (%TEMP%\kor-financials-window-screens). COVERS: each window builds
/// on its real view model and lays out non-blank. DOES NOT COVER: whether it looks right (open the PNGs), a live load, or any
/// click. A same-class fault it would NOT catch: a binding to a name that does not exist, which draws blank.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class FinancialsWindowRenderTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private sealed class OnlyAiContext : IServiceProvider
    {
        private readonly AppAiContextBuilder _builder = new();
        public object? GetService(Type serviceType) => serviceType == typeof(AppAiContextBuilder) ? _builder
            : serviceType == typeof(GlProfitLossService) ? new GlProfitLossService(NoSource, Fin)
            : serviceType == typeof(BilledFinancialsService) ? new BilledFinancialsService(NoSource, Fin)
            : serviceType == typeof(Kor.Operations.App.Options.FinancialsOptions) ? Fin
            : null;
        private static readonly Kor.Operations.App.Options.FinancialsOptions Fin = new();
        private static readonly Kor.Operations.App.Options.DeltekOdbcOptions NoSource = new() { Dsn = "kor-test-no-such-dsn", Catalog = "NoSuchCatalog" };
    }

    [Fact]
    public void Overview_clients_forecast_capacity_and_detail_draw()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kor-financials-window-screens");
        Directory.CreateDirectory(dir);
        Exception? failure = null;
        var written = 0;
        var thread = new Thread(() =>
        {
            var provider = typeof(AppServices).GetField("_provider", Any)!;
            var before = provider.GetValue(null);
            try
            {
                if (Application.Current is null) _ = new Application();
                if (!Application.Current!.Resources.Contains("UnpostedBillingCellStyle"))
                    Application.Current.Resources.MergedDictionaries.Add(ProjectFinancialDetailWindowRenderTests.AppXamlResources());
                AppServices.Initialize(new OnlyAiContext());

                var vm = FinancialsR3OverviewTests.NewVm(out _);
                var window = new FinancialsWindow(vm);
                foreach (var (section, name) in new[] { (0, "overview-not-loaded"), (4, "clients-not-loaded"), (5, "forecast-not-loaded") })
                {
                    vm.SectionIndex = section;
                    written += InspectionsWindowRenderTests.Render(window, new Size(1650, 900), Path.Combine(dir, name + ".png"));
                }

                Fill(vm);
                foreach (var (section, name) in new[] { (0, "overview"), (4, "clients"), (5, "forecast") })
                {
                    vm.SectionIndex = section;
                    written += InspectionsWindowRenderTests.Render(window, new Size(1650, 1100), Path.Combine(dir, name + ".png"));
                }

                var pm = new PmToolsViewModel(new FinancialsService(new Kor.Operations.App.Options.DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn" }, new Kor.Operations.App.Options.FinancialsOptions()));
                foreach (var r in Jobs())
                {
                    pm.ProjectRows.Add(PmProjectRow.FromProject(r, 1.36));
                    pm.UtilizationRows.Add(UtilizationRow.FromProject(r));
                }
                typeof(PmToolsViewModel).GetMethod("RecalcKpis", Any)!.Invoke(pm, null);
                typeof(PmToolsViewModel).GetField("_shownWatchlistOnly", Any)!.SetValue(pm, (bool?)true);   // as after a load, or the figures stay hidden
                written += InspectionsWindowRenderTests.Render(new PmCapacityWindow(pm), new Size(1500, 900), Path.Combine(dir, "capacity.png"));
                written += InspectionsWindowRenderTests.Render(new ProjectFinancialDetailWindow(Jobs()[3]), Path.Combine(dir, "detail-no-budget.png"));
            }
            catch (Exception ex) { failure = ex; }
            finally { provider.SetValue(null, before); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(2)), "Drawing the Financials window did not finish in time.");
        Assert.True(failure is null, $"The Financials window failed to build or draw: {failure}");
        Assert.Equal(8, written);
    }

    /// <summary>Row 10464: the REAL windows, laid out at the sizes people use. COVERS the drawn width of the client and
    /// employee name columns, and that Staff Utilization's last column can be reached at 1200. NOT the text in a cell.</summary>
    [Fact]
    public void TheNameColumns_OfClientsAndStaffUtilization_AreReadable() => WithTheApp(() =>
    {
        var dir = Directory.CreateTempSubdirectory("kor-name-columns-").FullName;
        var vm = FinancialsR3OverviewTests.NewVm(out var odbc);
        Fill(vm);
        vm.SectionIndex = 4;
        foreach (var width in new[] { 1400, 1650 })
        {
            var financials = new FinancialsWindow(vm);
            InspectionsWindowRenderTests.Render(financials, new Size(width, 900), Path.Combine(dir, $"clients-{width}.png"));
            var client = ((System.Windows.Controls.DataGrid)financials.FindName("ClientsGrid")).Columns[0].ActualWidth;
            Assert.True(client >= 220, $"EXPECTED Client >= 220 px at {width}; ACTUAL {client}");
        }
        foreach (var width in new[] { 1200, 1650 })
        {
            var staff = new StaffUtilizationWindow(odbc, new Kor.Operations.App.Options.FinancialsOptions());
            var grid = (System.Windows.Controls.DataGrid)staff.FindName("UtilGrid");
            InspectionsWindowRenderTests.Render(staff, new Size(width, 700), Path.Combine(dir, $"staff-{width}.png"));
            Assert.True(grid.Columns[0].ActualWidth >= 160, $"EXPECTED Employee >= 160 px at {width}; ACTUAL {grid.Columns[0].ActualWidth}");
            var total = grid.Columns.Sum(c => c.ActualWidth);
            Assert.True(total <= grid.ActualWidth || grid.HorizontalScrollBarVisibility != System.Windows.Controls.ScrollBarVisibility.Disabled,
                $"at {width} the columns need {total:0} px, the grid has {grid.ActualWidth:0} and cannot scroll");
        }
    });

    /// <summary>Row 10464: each P&amp;L chart is as wide as the month labels under it, so a month's bar is over its own label
    /// (January's revenue bar was over "Apr"). COVERS the left edge and width of both charts; NOT the bars inside them.</summary>
    [Fact]
    public void ThePnlCharts_LineUpWithTheirMonthLabels() => WithTheApp(() =>
    {
        var view = new GlProfitLossView();
        view.Measure(new Size(1590, 900));
        view.Arrange(new Rect(0, 0, 1590, 900));
        view.UpdateLayout();
        foreach (var (chart, labels) in new[] { ("NetTrendCanvas", "NetTrendLabelGrid"), ("RevExpCanvas", "RevExpLabelGrid") })
        {
            var (c, l) = ((FrameworkElement)view.FindName(chart), (FrameworkElement)view.FindName(labels));
            Assert.True(c.ActualWidth > 100, $"{chart} is {c.ActualWidth} px wide");
            Assert.Equal((l.TranslatePoint(new Point(), view).X, l.ActualWidth), (c.TranslatePoint(new Point(), view).X, c.ActualWidth));
        }
    });

    internal static void WithTheApp(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var provider = typeof(AppServices).GetField("_provider", Any)!;
            var before = provider.GetValue(null);
            try
            {
                if (Application.Current is null) _ = new Application();
                if (!Application.Current!.Resources.Contains("UnpostedBillingCellStyle"))
                    Application.Current.Resources.MergedDictionaries.Add(ProjectFinancialDetailWindowRenderTests.AppXamlResources());
                AppServices.Initialize(new OnlyAiContext());
                GridColumnFloor.Register();
                GridHeadingTooltip.Register();
                body();
            }
            catch (Exception ex) { failure = ex; }
            finally { provider.SetValue(null, before); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(2)), "Laying out the windows did not finish in time.");
        Assert.True(failure is null, $"{failure}");
    }

    private static List<FinancialsProjectRow> Jobs()
    {
        var jobs = new List<FinancialsProjectRow>
        {
            new() { Wbs1 = "31001-01", Name = "Critical job", Pm = "Pat", Org = "CAD", Fee = 100_000, FeeBilled = 20_000, EngBudget = 300, EngHrs = 290, DraftBudget = 200, DraftHrs = 150 },
            new() { Wbs1 = "90002-01", Name = "Critical USA job", Pm = "Pat", Org = "USA", Fee = 100_000, FeeBilled = 20_000, EngBudget = 300, EngHrs = 290, DraftBudget = 200, DraftHrs = 150 },
            new() { Wbs1 = "31003-01", Name = "Healthy job", Pm = "Lee", Org = "CAD", Fee = 80_000, FeeBilled = 40_000, UnpostedFeeBilled = 10_000, EngBudget = 300, EngHrs = 100, DraftBudget = 200, DraftHrs = 80, BudgetSource = BudgetSources.TargetRate },
            new() { Wbs1 = "31004-01", Name = "Job with no fee", Pm = "Lee", Org = "CAD", EngHrs = 20 },
        };
        foreach (var j in jobs) j.DeliveryResult = DeliveryConfidenceCalculator.Compute(j);
        return jobs;
    }

    internal static void Fill(FinancialsViewModel vm)
    {
        void Set(string property, object? value) => typeof(FinancialsViewModel).GetProperty(property, Any)!.SetValue(vm, value);
        object? Call(string method, params object?[] args) => typeof(FinancialsViewModel).GetMethod(method, Any)!.Invoke(vm, args);
        var jobs = Jobs();
        typeof(FinancialsViewModel).GetField("_hasLoaded", Any)!.SetValue(vm, true);
        Set("LastSnapshot", new FinancialsSnapshot { UsdToCadRate = 1.36 });
        Set("Headline", FinancialsHeadlineCalculator.Compute(jobs, 1.36));
        foreach (var j in jobs)
        {
            vm.Rows.Add(j);
            vm.UtilizationRows.Add(UtilizationRow.FromProject(j));
            vm.DraftUtilizationRows.Add(DraftUtilizationRow.FromProject(j));
        }
        Call("RecalcPortfolio");
        vm.ClientRows.Add(new ClientRollupRow { ClientId = "A", ClientName = "Client A", ProjectCount = 3, ActiveProjectCount = 1, LifetimeFee = 500_000, LifetimeBilled = 300_000, LifetimeUnpostedBilled = 20_000, LifetimeDirectLaborCost = 90_000, Outstanding = 40_000, Outstanding90Plus = 10_000 });
        vm.ClientRows.Add(new ClientRollupRow { ClientId = "B", ClientName = "Client B", ProjectCount = 0, Outstanding = 5_000 });
        Set("ClientsCollectionsSplitUnknownReason", PausedFeatures.Collections ? null : "the collections lookup failed");
        vm.ClientView.Refresh();
        var history = Enumerable.Range(0, 24).Select(i => new RevenueMonthRow { MonthStart = new DateTime(2024, 10, 1).AddMonths(i), Revenue = i == 9 ? -40_000 : 300_000 + 5_000 * (i % 7), IsActual = true }).ToList();
        Call("RecomputeForecast", history, jobs, 1.36, true);
        Call("NotifyLoadState");
        foreach (var p in typeof(FinancialsViewModel).GetProperties().Where(p => p.Name.StartsWith("Clients", StringComparison.Ordinal) || p.Name.StartsWith("ClientCount", StringComparison.Ordinal) || p.Name == "PortfolioVisibility" || p.Name.StartsWith("BudgetMode", StringComparison.Ordinal)))
            Call("OnPropertyChanged", p.Name);
    }
}
