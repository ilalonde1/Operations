#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kor.Operations.Data;
using Kor.Operations.PMTools.Inspections;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Renders PM Tools → Inspections to PNGs a person opens and LOOKS at (%TEMP%\kor-inspections-screens): the
/// window on a fixture shaped like 1 June to 31 October 2026, the same with bookings unavailable, and the
/// PM Tools chooser with its Inspections card. The pattern is ContractsScreensRenderTests'.
///
/// With KOR_INSPECTIONS_RENDER_LIVE=1 it ALSO reads the three real sources through the app's OWN path (review T05):
/// the process is pointed at the built app's config, EnvironmentSecretOverrides.Apply() adds the machine
/// sign-ins as at startup, the Deltek factory comes from FinancialsModule's registration and the source from
/// InspectionsDataService.FromAppConfig, as AppModule wires it. It reads 1 Jun - 31 Oct 2026, 1 Jun - 27 Nov 2026
/// and 1 Jul - 31 Oct 2025 (August 2025 has no list), renders each, prints the totals, and exports each PDF
/// through the app's real headless-Edge route.
///
/// WHAT IT COVERS: the window constructs on its real view model; every StaticResource resolves; the totals,
/// month chart, month table and project grid lay out non-blank; an unavailable source shows its reason and
/// "n/a", not zero; the chooser lays out four cards.
/// WHAT IT DOES NOT COVER: whether it looks GOOD (open the PNGs); the Loaded handler (header avatar, the
/// first refresh); the Save dialog. A same-class fault it would NOT catch: a grid column clipped only at a
/// width other than the window's default.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class InspectionsWindowRenderTests
{
    [Fact]
    public void Inspections_window_builds_and_renders()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kor-inspections-screens");
        Directory.CreateDirectory(dir);
        Exception? failure = null;
        var written = 0;
        var live = Environment.GetEnvironmentVariable("KOR_INSPECTIONS_RENDER_LIVE") == "1";
        // Before anything reads configuration: the live run reads the built app's config, as the app does.
        var source = live ? LiveSource() : null;

        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application();
                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });

                var fixture = InspectionCountRulesTests.FixtureSummary();
                var vm = new InspectionsViewModel(new NoSource(), () => new DateOnly(2026, 11, 27));
                vm.Apply(fixture);
                Assert.Equal("953", vm.BookingsTotalText);
                Assert.Equal("978", vm.DaysChargedTotalText);
                Assert.Equal("947", vm.ReportsTotalText);
                written += Render(new InspectionsWindow(vm), Path.Combine(dir, "inspections-fixture.png"));

                var missing = InspectionsSummary.Build(fixture.From, fixture.To,
                    InspectionSource.Missing("Bookings unavailable: this PC has no sign-in for the booking site's database."),
                    fixture.DaysCharged, fixture.Reports, null);
                var vmMissing = new InspectionsViewModel(new NoSource(), () => new DateOnly(2026, 11, 27));
                vmMissing.Apply(missing);
                Assert.Equal("n/a", vmMissing.BookingsTotalText);
                Assert.True(vmMissing.HasUnavailable);
                written += Render(new InspectionsWindow(vmMissing), Path.Combine(dir, "inspections-bookings-unavailable.png"));

                var chooser = new Kor.Operations.PMTools.PmToolsChooserWindow(new EmptyServices());
                written += Render(chooser, new Size(chooser.Width, 420), Path.Combine(dir, "pm-tools-chooser.png"));

                if (source is not null)
                {
                    foreach (var (from, to, label) in new[]
                             {
                                 (new DateOnly(2026, 6, 1), new DateOnly(2026, 10, 31), "jun-oct"),
                                 (new DateOnly(2026, 6, 1), new DateOnly(2026, 11, 27), "jun-nov27"),
                                 (new DateOnly(2025, 7, 1), new DateOnly(2025, 10, 31), "jul-oct-2025"),
                             })
                    {
                        var lvm = new InspectionsViewModel(source, () => new DateOnly(2026, 11, 27))
                        {
                            FromDate = from.ToDateTime(TimeOnly.MinValue),
                            ToDate = to.ToDateTime(TimeOnly.MinValue),
                        };
                        RunOnDispatcher(() => lvm.RefreshAsync());
                        var s = lvm.Summary!;
                        Console.WriteLine($"LIVE {label}: bookings={s.BookingsTotal?.ToString() ?? s.Bookings.Unavailable} days={s.DaysChargedTotal?.ToString() ?? s.DaysCharged.Unavailable} reports={s.ReportsTotal?.ToString() ?? s.Reports.Unavailable} projects={s.Projects.Count} flagged={s.Flagged.Count} overAllowance={s.OverAllowanceCount?.ToString() ?? s.Allowances.Unavailable}");
                        Console.WriteLine($"LIVE {label} months: {string.Join(" | ", s.Months.Select(m => $"{m.MonthLabel} b={m.Bookings} d={m.DaysCharged} r={m.ReportsText}"))}");
                        Console.WriteLine($"LIVE {label} reports note: {s.Reports.Unavailable ?? s.ReportsCoverageNote ?? "(none)"}");
                        foreach (var p in s.Projects.Where(p => p.Project is "30996" or "31007" or "30816"))
                            Console.WriteLine($"LIVE {label} {p.Project}: included={p.IncludedText} used={p.UsedText} left={p.LeftText} flag={p.Flag}");
                        written += Render(new InspectionsWindow(lvm), Path.Combine(dir, $"inspections-live-{label}.png"));
                        var pdf = Path.Combine(dir, $"inspections-live-{label}.pdf");
                        File.WriteAllText(Path.Combine(dir, $"inspections-live-{label}.html"), InspectionsPdfDocument.BuildHtml(s, new DateTime(2026, 11, 27)));
                        var result = InspectionsPdfDocument.WritePdf(s, new DateTime(2026, 11, 27), pdf, out var pdfError);
                        Assert.True(result == Kor.Operations.App.BusinessDevelopment.Briefs.HtmlBriefPdfGenerator.PdfRenderResult.Written, $"The PDF for {label} was not produced: {result} {pdfError}");
                    }
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromMinutes(live ? 6 : 2)), "Rendering the Inspections window did not finish in time.");
        Assert.True(failure is null, $"The Inspections window failed to build or render: {failure}");
        Assert.True(written == (live ? 6 : 3), $"EXPECTED {(live ? 6 : 3)} renders; ACTUAL {written}");
    }

    private sealed class NoSource : IInspectionsDataSource
    {
        public Task<InspectionSource> LoadBookingsAsync(DateOnly from, DateOnly to, CancellationToken ct) => throw new InvalidOperationException("fixture only");
        public Task<DeltekInspections> LoadDeltekAsync(DateOnly from, DateOnly to, DateOnly today, CancellationToken ct) => throw new InvalidOperationException("fixture only");
        public Task<ReportsSource> LoadReportsAsync(DateOnly from, DateOnly to, DateOnly today, CancellationToken ct) => throw new InvalidOperationException("fixture only");
    }

    private sealed class EmptyServices : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    /// <summary>
    /// The live sources through the app's own path (review T05): this process reads the built app's config (the
    /// newest Kor.Operations.App.dll.config under bin, set before configuration is first read), the app's startup
    /// secret overrides run on it, and the pieces are the ones the app's composition registers. Nothing here copies
    /// a connection string or a credential.
    /// </summary>
    private static InspectionsDataService LiveSource()
    {
        using var sp = BuiltAppServices();
        return InspectionsDataService.FromAppConfig(
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<VpOdbcDsnFactory>(sp),
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp),
            new Kor.Operations.App.FileSync.FileSyncControlPlaneReader(Kor.Operations.CompositionHelpers.GetDatabaseOptions().KorTransmittalsDb));
    }

    /// <summary>
    /// The built app's configuration and startup secret overrides on this process, and FinancialsModule's
    /// registrations (the Deltek ODBC factory and options) - shared with ProjectFinancialDetailWindowRenderTests'
    /// live run (row 2454). Call before anything reads configuration.
    /// </summary>
    internal static Microsoft.Extensions.DependencyInjection.ServiceProvider BuiltAppServices()
    {
        var root = XamlStaticResourceOrderTests.GetRepoRoot();
        var config = Directory.GetFiles(Path.Combine(root, "Kor.Operations.App", "bin"), "Kor.Operations.App.dll.config", SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            ?? throw new InvalidOperationException("No built Kor.Operations.App.dll.config under Kor.Operations.App/bin; build the app first.");
        Console.WriteLine($"LIVE config: {config}");
        AppDomain.CurrentDomain.SetData("APP_CONFIG_FILE", config);
        if (System.Configuration.ConfigurationManager.ConnectionStrings[Kor.Operations.Services.AppConfigKeys.ConnectionStrings.KorInspections] is null)
            throw new InvalidOperationException($"This process did not take {config} as its configuration (it was read before the live run pointed at it).");
        Kor.Operations.Services.EnvironmentSecretOverrides.Apply();
        var services = Kor.Operations.FinancialsModule.AddFinancialsServices(new Microsoft.Extensions.DependencyInjection.ServiceCollection());
        return Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
    }

    /// <summary>Runs an async UI-thread operation to completion while pumping this STA thread's dispatcher.</summary>
    private static void RunOnDispatcher(Func<Task> work)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        Exception? error = null;
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(async () =>
        {
            try { await work(); }
            catch (Exception ex) { error = ex; }
            finally { frame.Continue = false; }
        }));
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        if (error is not null) throw new InvalidOperationException("The live refresh failed.", error);
    }

    internal static int Render(Window window, string path) => Render(window, new Size(window.Width, window.Height), path);

    /// <summary>Lays the window's content out at <paramref name="size"/> and writes it as a PNG; also used by
    /// ProjectFinancialDetailWindowRenderTests (row 2454) rather than a fifth copy.</summary>
    internal static int Render(Window window, Size size, string path)
    {
        var root = window.Content as FrameworkElement
                   ?? throw new InvalidOperationException($"{window.GetType().Name} has no FrameworkElement content to render.");
        if (root is FrameworkElement fe && window.DataContext is not null && fe.DataContext is null) fe.DataContext = window.DataContext;
        for (var pass = 0; pass < 2; pass++)
        {
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            DrainDispatcher();
        }
        var target = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(window.Background ?? Brushes.White, null, new Rect(size));
        }
        target.Render(visual);
        target.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using (var stream = File.Create(path)) encoder.Save(stream);
        Assert.True(new FileInfo(path).Length > 10_000, $"{path} is suspiciously small: the window may have rendered blank.");
        return 1;
    }

    internal static void DrainDispatcher()
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }
}
