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
/// What the engineers asked for on 16 Dec, walked on the real window and the live catalogue as an engineer sees it (the
/// walk takes this user out of every role, whoever runs it). Read only. Each step is rendered to walk-*.png to look at, in
/// %TEMP%\kor-standard-details-live. Like StandardDetailsLiveRenderTests it passes doing nothing without the installed app.
///
/// Each walk runs alone in its process (--filter one). Covers: the thumbnails appear, only those in view are built, the end of the list shows its own, and a click selects; Back
/// returns from a detail to its sheet with the same chip, search, sheet and place in the list, and goes away when a tab is clicked; an
/// engineer reads no status in the list, the count or the pane, and a date on every detail and sheet; a gatekeeper reads both;
/// each reads the words meant for them; empty General and Steel sheets lead to the details; "Opened ..." goes when another is opened.
/// Does not cover: how it looks (look at the pictures).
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

    [Fact]
    public void Back_to_the_sheet() => Walk("back", window =>
    {
        var chips = ((Panel)window.ChipAll.Parent).Children.OfType<RadioButton>().ToList();
        window.SheetsTab.IsChecked = true;
        StandardDetailsLiveRenderTests.Pump(() => window.DocumentsGrid.Items.Count == 57, TimeSpan.FromSeconds(30));
        chips.Single(x => (string?)x.Content == "Concrete").IsChecked = true;
        StandardDetailsLiveRenderTests.Pump(() => window.DocumentsGrid.Items.Count == 27, TimeSpan.FromSeconds(30));
        window.SearchBox.Text = "typ";
        StandardDetailsLiveRenderTests.Pump(() => window.DocumentsGrid.Items.Count is > 0 and < 27, TimeSpan.FromSeconds(10));
        window.Height = 640; // a short list still scrolls
        window.KindFilterCombo.SelectedIndex = 3; // Note / schedule
        StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromSeconds(2));
        var listed = window.DocumentsGrid.Items.Count;
        Say($"{listed} sheets match Concrete, Note / schedule and \"typ\"");
        var sheet = window.DocumentsGrid.Items[^1]; // the end of the list, so there is a place to come back to
        var name = (string)Value(sheet, "ListId")!;
        window.DocumentsGrid.SelectedItem = sheet;
        window.DocumentsGrid.ScrollIntoView(sheet);
        StandardDetailsLiveRenderTests.Pump(() => window.SheetDetailsWrap.Children.Count > 0 && window.PreviewImage.Source is not null, TimeSpan.FromSeconds(30));
        var place = Find<ScrollViewer>(window.DocumentsGrid).First().VerticalOffset;
        var number = (string)Value(sheet, "DetailNumber")!;

        var detail = (Button)window.SheetDetailsWrap.Children[0];
        detail.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        StandardDetailsLiveRenderTests.Pump(() => (string?)Value(window.DocumentsGrid.SelectedItem, "DetailNumber") == (string)detail.Tag && window.PreviewImage.Source is not null, TimeSpan.FromSeconds(30));
        Assert.Equal(Visibility.Visible, window.BackToSheetButton.Visibility);
        Assert.True(place > 0);
        Assert.EndsWith(" " + name, window.BackToSheetText.Text);
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-back.png"));

        window.BackToSheetButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        StandardDetailsLiveRenderTests.Pump(() => (string?)Value(window.DocumentsGrid.SelectedItem, "DetailNumber") == number && window.SheetDetailsWrap.Children.Count > 0 && window.PreviewImage.Source is not null, TimeSpan.FromSeconds(30));
        Say($"back on {number}, {window.DocumentsGrid.Items.Count} of {listed} sheets listed, scrolled {Find<ScrollViewer>(window.DocumentsGrid).First().VerticalOffset:0} of {place:0}");
        Assert.Equal(number, Value(window.DocumentsGrid.SelectedItem, "DetailNumber"));
        Assert.Equal(listed, window.DocumentsGrid.Items.Count);
        Assert.Equal(3, window.KindFilterCombo.SelectedIndex);
        Assert.Equal("typ", window.SearchBox.Text);
        Assert.Equal("Concrete", chips.Single(x => x.IsChecked == true).Content);
        Assert.True(window.SheetsTab.IsChecked);
        Assert.Equal(place, Find<ScrollViewer>(window.DocumentsGrid).First().VerticalOffset, 1.0);
        Assert.Equal(Visibility.Collapsed, window.BackToSheetButton.Visibility);
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-back-on-sheet.png"));

        ((Button)window.SheetDetailsWrap.Children[0]).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        StandardDetailsLiveRenderTests.Pump(() => window.BackToSheetButton.Visibility == Visibility.Visible, TimeSpan.FromSeconds(30));
        Assert.Equal(Visibility.Visible, window.BackToSheetButton.Visibility);
        window.PartsTab.IsChecked = true;
        Assert.Equal(Visibility.Collapsed, window.BackToSheetButton.Visibility);
    });

    [Fact]
    public void Plain_words() => Walk("words", window =>
    {
        Assert.Equal(StandardDetailsWindow.Purpose(mayDecide: false), window.PurposeText.Text);
        Assert.False(window.ApproveButton.IsEnabled);
        Assert.Equal("Only a gatekeeper can approve or reject.", window.ApproveButton.ToolTip);
        Assert.True(ToolTipService.GetShowOnDisabled(window.ApproveButton) && ToolTipService.GetShowOnDisabled(window.RejectButton));

        var chips = ((Panel)window.ChipAll.Parent).Children.OfType<RadioButton>().ToList();
        foreach (var (discipline, picture) in new[] { ("Steel", ""), ("General", "walk-empty-sheets.png") })
        {
            window.SheetsTab.IsChecked = true;
            chips.Single(x => (string?)x.Content == discipline).IsChecked = true;
            StandardDetailsLiveRenderTests.Pump(() => window.EmptySheetsPanel.IsVisible && window.EmptySheetsText.Text.Contains(discipline), TimeSpan.FromSeconds(30));
            Assert.True(window.EmptySheetsPanel.IsVisible);
            Say(window.EmptySheetsText.Text);
            if (picture != "") StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, picture));
            window.GoToDetailsButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            StandardDetailsLiveRenderTests.Pump(() => window.DocumentsGrid.Items.Count > 0, TimeSpan.FromSeconds(30));
            Assert.Contains($" {window.DocumentsGrid.Items.Count} {discipline} detail", window.EmptySheetsText.Text);
            Assert.False(window.EmptySheetsPanel.IsVisible);
        }

        chips.Single(x => (string?)x.Content == "Concrete").IsChecked = true;
        window.SheetsTab.IsChecked = true;
        StandardDetailsLiveRenderTests.Pump(() => window.DocumentsGrid.Items.Count == 27, TimeSpan.FromSeconds(30));
        window.DocumentsGrid.SelectedItem = window.DocumentsGrid.Items[0];
        StandardDetailsLiveRenderTests.Pump(() => window.SheetDetailsWrap.Children.Count > 0, TimeSpan.FromSeconds(30));
        ((Button)window.SheetDetailsWrap.Children[0]).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        StandardDetailsLiveRenderTests.Pump(() => window.ActivityMessageText.Text.StartsWith("Opened", StringComparison.Ordinal), TimeSpan.FromSeconds(30));
        Assert.StartsWith("Opened KOR-D-", window.ActivityMessageText.Text);
        window.DocumentsGrid.SelectedItem = window.DocumentsGrid.Items[0];
        Assert.Equal("Ready.", window.ActivityMessageText.Text);
    });

    // Both in one walk: WPF allows one Application a process, and it belongs to the thread that made it.
    [Fact]
    public void The_status_and_the_date() => Walk("status", window =>
    {
        ReadStatuses(window, gatekeeper: false);
        window.Close();
        SetRoles(new[] { "*", "nobody", "nobody" });
        var theirs = Open();
        try { ReadStatuses(theirs, gatekeeper: true); }
        finally { theirs.Close(); }
    });

    private void ReadStatuses(StandardDetailsWindow window, bool gatekeeper)
    {
        foreach (var tab in new[] { window.DetailsTab, window.SheetsTab })
        {
            tab.IsChecked = true;
            var rows = tab == window.DetailsTab ? 631 : 57;
            StandardDetailsLiveRenderTests.Pump(() => window.DocumentsGrid.Items.Count == rows, TimeSpan.FromSeconds(30));
            window.DocumentsGrid.SelectedItem = window.DocumentsGrid.Items[1];
            StandardDetailsLiveRenderTests.Pump(() => window.PreviewImage.Source is not null, TimeSpan.FromSeconds(30));
            var all = window.DocumentsGrid.Items.Cast<object>().ToList();
            Say($"{tab.Content}: {all.Count(x => (string)Value(x, "CapturedDay")! != "")} of {all.Count} have a date; {all.Count(x => (bool)Value(x, "ShowsStatus")!)} show a status; \"{window.HeroSummaryText.Text}\"; \"{window.DetailSubtitleText.Text}\"");
            Assert.Equal(rows, all.Count);
            Assert.All(all, x => Assert.NotEqual("", Value(x, "CapturedDay")));
            var words = string.Join("|", Find<TextBlock>(window).Where(x => x.IsVisible).Select(x => x.Text));
            foreach (var status in new[] { "Approved", "approved", "Pending", "pending" })
                if (!gatekeeper) Assert.DoesNotContain(status, words);
            if (gatekeeper) Assert.Contains("Pending", words);
            Assert.Equal(StandardDetailsWindow.Purpose(gatekeeper), window.PurposeText.Text);
            if (tab == window.DetailsTab) StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, $"walk-{(gatekeeper ? "gatekeeper" : "engineer")}.png"));
        }
    }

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

    private static StandardDetailsWindow Open()
    {
        var window = new StandardDetailsWindow
        {
            Left = -20000, Top = -20000, Width = 1600, Height = 1000,
            ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
        };
        window.Show();
        StandardDetailsLiveRenderTests.Pump(() => window.DocumentsGrid.Items.Count > 0 && window.ActivityMessageText.Text == "Ready.", TimeSpan.FromSeconds(60));
        return window;
    }

    private void Walk(string name, Action<StandardDetailsWindow> steps)
    {
        if (!File.Exists(StandardDetailsLiveRenderTests.InstalledConfig)) return;
        Directory.CreateDirectory(_pictures);
        Exception? failure = null;
        var usual = StandardDetailsView.StatePath; // never the choice of whoever runs the test
        StandardDetailsView.StatePath = Path.Combine(Path.GetTempPath(), $"kor-sd-view-{Guid.NewGuid():N}.json");
        var usualRoles = SetRoles(new[] { "nobody", "nobody", "nobody" });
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
                var window = Open();
                try { steps(window); }
                catch { StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, $"walk-{name}-failed.png")); throw; }
                finally { window.Close(); }
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        var ended = thread.Join(TimeSpan.FromMinutes(4));
        SetRoles(usualRoles);
        File.Delete(StandardDetailsView.StatePath);
        StandardDetailsView.StatePath = usual;
        File.WriteAllLines(Path.Combine(_pictures, $"walk-{name}.txt"), _said);
        Assert.True(ended, "The walk did not finish.");
        Assert.True(failure is null, $"The walk failed: {failure}");
    }

    // As StandardDetailsUiHostTests does it: the roles are read from the process's own settings, which are read-only.
    private static string?[] SetRoles(string?[] members)
    {
        var keys = new[] { "Approvers", "Publishers", "Admins" }.Select(x => $"SecurityGroup.StandardDetails{x}.Members").ToArray();
        var settings = System.Configuration.ConfigurationManager.AppSettings;
        typeof(System.Collections.Specialized.NameObjectCollectionBase)
            .GetProperty("IsReadOnly", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(settings, false);
        var before = keys.Select(x => settings[x]).ToArray();
        for (var i = 0; i < keys.Length; i++) settings.Set(keys[i], members[i] ?? ""); // an empty list lets nobody in, as a missing one does
        return before;
    }
}
