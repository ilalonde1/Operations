using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using Kor.Operations.Services;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// What the engineers asked for on 16 Dec, walked on the real window and the live catalogue as an engineer sees it (no role is
/// set in a testhost, so this user may not approve). Read only. Each step is rendered to walk-*.png to look at, in
/// %TEMP%\kor-standard-details-live. Like StandardDetailsLiveRenderTests it passes doing nothing without the installed app.
///
/// Covers: the thumbnails appear, only those in view are built, the end of the list shows its own, and a click selects.
/// Does not cover: how it looks (look at the pictures), or a gatekeeper's view.
/// A same-class fault it would NOT catch: a thumbnail showing another detail's drawing.
/// </summary>
[Trait("Speed", "Slow")]
[Collection("One WPF Application per test process")]
public sealed class StandardDetailsEngineerWalkTests
{
    private readonly string _pictures = Path.Combine(Path.GetTempPath(), "kor-standard-details-live");
    private readonly List<string> _said = new();

    [Fact]
    public void Thumbnails() => Walk("thumbnails", window =>
    {
        var clock = Stopwatch.StartNew();
        window.ThumbnailsSwitch.IsChecked = true;
        StandardDetailsLiveRenderTests.Pump(() => Shown(window).Count > 0 && Shown(window).All(x => x.Picture is not null), TimeSpan.FromSeconds(30));
        var first = Shown(window);
        Say($"{first.Count} thumbnails of {window.DocumentsGrid.Items.Count} built, all with pictures after {clock.ElapsedMilliseconds} ms");
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-thumbnails.png"));
        Assert.InRange(first.Count, 4, 80);
        Assert.All(first, x => Assert.NotNull(x.Picture));

        window.ThumbnailSizeSlider.Value = 140;
        StandardDetailsLiveRenderTests.Pump(() => Shown(window).Count > first.Count && Shown(window).All(x => x.Picture is not null), TimeSpan.FromSeconds(30));
        Assert.True(Shown(window).Count > first.Count);
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-thumbnails-small.png"));

        clock.Restart();
        Find<ScrollViewer>(window.ThumbnailList).First().ScrollToEnd();
        var last = (string)Value(window.DocumentsGrid.Items[^1], "DetailNumber")!;
        StandardDetailsLiveRenderTests.Pump(() => Shown(window).Any(x => x.Number == last) && Shown(window).All(x => x.Picture is not null), TimeSpan.FromSeconds(30));
        Say($"the end of the list after {clock.ElapsedMilliseconds} ms");
        Assert.Contains(Shown(window), x => x.Number == last);

        var button = Find<Button>(window.ThumbnailList).First(x => x.DataContext is ThumbnailTile tile && tile.Number == last);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        StandardDetailsLiveRenderTests.Pump(() => window.PreviewImage.Source is not null, TimeSpan.FromSeconds(30));
        Assert.Equal(last, Value(window.DocumentsGrid.SelectedItem, "DetailNumber"));
        Assert.True(Shown(window).Single(x => x.Number == last).IsSelected);
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-thumbnail-chosen.png"));
        Assert.True(StandardDetailsView.Load().Thumbnails);
    });

    private void Say(string line) => _said.Add(line);

    private static object? Value(object? row, string property) => row?.GetType().GetProperty(property)?.GetValue(row);

    /// <summary>The thumbnails built now: a recycled row that is out of view is not one of them.</summary>
    private static List<ThumbnailTile> Shown(StandardDetailsWindow window)
        => Find<Button>(window.ThumbnailList).Where(x => x.IsVisible).Select(x => x.DataContext).OfType<ThumbnailTile>().ToList();

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var below in Find<T>(child)) yield return below;
        }
    }

    private void Walk(string name, Action<StandardDetailsWindow> steps)
    {
        if (!File.Exists(StandardDetailsLiveRenderTests.InstalledConfig)) return;
        Directory.CreateDirectory(_pictures);
        Exception? failure = null;
        var usual = StandardDetailsView.StatePath; // never the choice of whoever runs the test
        StandardDetailsView.StatePath = Path.Combine(Path.GetTempPath(), $"kor-sd-view-{Guid.NewGuid():N}.json");
        var thread = new Thread(() =>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                if (Application.Current is null) _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });
                AppServices.Initialize(StandardDetailsLiveRenderTests.BuildServices(XDocument.Load(StandardDetailsLiveRenderTests.InstalledConfig)));
                var window = new StandardDetailsWindow
                {
                    Left = -20000, Top = -20000, Width = 1600, Height = 1000,
                    ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
                };
                window.Show();
                StandardDetailsLiveRenderTests.Pump(() => window.DocumentsGrid.Items.Count > 0 && window.ActivityMessageText.Text == "Ready.", TimeSpan.FromSeconds(60));
                try { steps(window); }
                catch { StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, $"walk-{name}-failed.png")); throw; }
                finally { window.Close(); }
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        var ended = thread.Join(TimeSpan.FromMinutes(4));
        File.Delete(StandardDetailsView.StatePath);
        StandardDetailsView.StatePath = usual;
        File.WriteAllLines(Path.Combine(_pictures, $"walk-{name}.txt"), _said);
        Assert.True(ended, "The walk did not finish.");
        Assert.True(failure is null, $"The walk failed: {failure}");
    }
}
