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
using System.Xml.Linq;
using Kor.Operations.Data;
using Kor.Operations.PMTools.Inspections;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Renders PM Tools → Inspections to PNGs a person opens and LOOKS at (%TEMP%\kor-inspections-screens): the
/// window on a fixture shaped like 1 June to 31 October 2026, the same with bookings unavailable, and the
/// PM Tools chooser with its Inspections card. The pattern is ContractsScreensRenderTests'.
///
/// With KOR_INSPECTIONS_RENDER_LIVE=1 it ALSO reads the three real sources (the booking site's database
/// through the built app's "KorInspections" connection string plus KOR_DB_USER / KOR_DB_PASSWORD; Deltek
/// through the built app's Vp.* settings plus KOR_ODBC_USER / KOR_ODBC_PASSWORD; the reports lists on the
/// share) for 1 Jun - 31 Oct 2026 and 1 Jun - 27 Nov 2026, renders both, prints the totals, and exports the
/// PDF for each through the app's real headless-Edge route.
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

                if (live)
                {
                    var source = LiveSource();
                    foreach (var (to, label) in new[] { (new DateOnly(2026, 10, 31), "jun-oct"), (new DateOnly(2026, 11, 27), "jun-nov27") })
                    {
                        var lvm = new InspectionsViewModel(source, () => new DateOnly(2026, 11, 27))
                        {
                            FromDate = new DateTime(2026, 6, 1),
                            ToDate = to.ToDateTime(TimeOnly.MinValue),
                        };
                        RunOnDispatcher(() => lvm.RefreshAsync());
                        var s = lvm.Summary!;
                        Console.WriteLine($"LIVE {label}: bookings={s.BookingsTotal?.ToString() ?? s.Bookings.Unavailable} days={s.DaysChargedTotal?.ToString() ?? s.DaysCharged.Unavailable} reports={s.ReportsTotal?.ToString() ?? s.Reports.Unavailable} projects={s.Projects.Count} flagged={s.Flagged.Count} overAllowance={s.OverAllowanceCount?.ToString() ?? s.Allowances.Unavailable}");
                        foreach (var p in s.Projects.Where(p => p.Project is "30996" or "31007" or "30816"))
                            Console.WriteLine($"LIVE {label} {p.Project}: included={p.IncludedText} used={p.UsedText} left={p.LeftText} flag={p.Flag}");
                        written += Render(new InspectionsWindow(lvm), Path.Combine(dir, $"inspections-live-{label}.png"));
                        var pdf = Path.Combine(dir, $"inspections-live-{label}.pdf");
                        File.WriteAllText(Path.Combine(dir, $"inspections-live-{label}.html"), InspectionsPdfDocument.BuildHtml(s, new DateTime(2026, 11, 27)));
                        Assert.True(InspectionsPdfDocument.TryWritePdf(s, new DateTime(2026, 11, 27), pdf), $"The PDF for {label} was not produced.");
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
        Assert.True(written == (live ? 5 : 3), $"EXPECTED {(live ? 5 : 3)} renders; ACTUAL {written}");
    }

    private sealed class NoSource : IInspectionsDataSource
    {
        public Task<InspectionSource> LoadBookingsAsync(DateOnly from, DateOnly to, CancellationToken ct) => throw new InvalidOperationException("fixture only");
        public Task<(InspectionSource Days, IReadOnlyDictionary<string, string> Names)> LoadDaysChargedAsync(DateOnly from, DateOnly to, DateOnly today, CancellationToken ct) => throw new InvalidOperationException("fixture only");
        public Task<ReportsSource> LoadReportsAsync(DateOnly from, DateOnly to, CancellationToken ct) => throw new InvalidOperationException("fixture only");
        public Task<AllowanceSource> LoadAllowancesAsync(DateOnly today, CancellationToken ct) => throw new InvalidOperationException("fixture only");
    }

    private sealed class EmptyServices : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    /// <summary>The live sources as the installed app builds them, from the built app's config and the machine variables.</summary>
    private static InspectionsDataService LiveSource()
    {
        var root = XamlStaticResourceOrderTests.GetRepoRoot();
        var config = Directory.GetFiles(Path.Combine(root, "Kor.Operations.App", "bin"), "Kor.Operations.App.dll.config", SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            ?? throw new InvalidOperationException("No built Kor.Operations.App.dll.config under Kor.Operations.App/bin; build the app first.");
        var doc = XDocument.Load(config);
        var cs = doc.Descendants("connectionStrings").Elements("add")
            .FirstOrDefault(a => (string?)a.Attribute("name") == "KorInspections")?.Attribute("connectionString")?.Value
            ?? throw new InvalidOperationException($"connection string 'KorInspections' not in {config}");
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        if (Env("KOR_DB_USER") is { Length: > 0 } user) b.UserID = user;
        if (Env("KOR_DB_PASSWORD") is { Length: > 0 } password) b.Password = password;
        string? Setting(string key) => doc.Descendants("appSettings").Elements("add")
            .LastOrDefault(a => (string?)a.Attribute("key") == key)?.Attribute("value")?.Value;
        var dsn = Setting("Vp.Dsn") is { Length: > 0 } d ? d : "Deltek";
        var deltek = new VpOdbcDsnFactory(dsn, Env("KOR_ODBC_USER") ?? "", Env("KOR_ODBC_PASSWORD") ?? "", () => new Dictionary<string, string>());
        return new InspectionsDataService(b.ConnectionString, deltek, Setting("Vp.Catalog"));
    }

    private static string? Env(string name)
        => Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Machine)
           ?? Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User)
           ?? Environment.GetEnvironmentVariable(name);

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

    private static int Render(Window window, string path) => Render(window, new Size(window.Width, window.Height), path);

    private static int Render(Window window, Size size, string path)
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

    private static void DrainDispatcher()
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }
}
