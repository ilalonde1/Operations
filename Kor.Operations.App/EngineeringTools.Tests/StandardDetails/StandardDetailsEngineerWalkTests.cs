using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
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
/// ticks outlast search, tabs and the thumbnails, are shown alone and go into one PDF in the order ticked; a tick does not select;
/// an engineer reads "Not ready yet" on the pending details, in the list, under the thumbnail and on the PDF's strip, and on no sheet;
/// only a gatekeeper sees Approve, Reject, Add detail and Change Type; an engineer, a contributor, an approver and a publisher each see
/// the Tools they have the right to use, and Reconcile refuses who may not approve; in a small window nothing over the list or beside the drawing, and no heading, is cut or covered, and the drawing keeps a usable height; each reads the words meant for them; empty General and Steel sheets lead to the details; "Opened ..." goes when another is opened.
/// Does not cover: how it looks (look at the pictures); in a small window, the search box, the words on the chips, and the bar of picks.
/// A same-class fault it would NOT catch: a thumbnail showing another detail's drawing.
/// </summary>
[Trait("Speed", "Slow")]
[Collection("One WPF Application per test process")]
public sealed class StandardDetailsEngineerWalkTests
{
    private readonly string _pictures = Path.Combine(Path.GetTempPath(), "kor-standard-details-live");
    private readonly List<string> _said = new();
    private readonly string _bridge = Path.Combine(Path.GetTempPath(), $"kor-sd-bridge-{Guid.NewGuid():N}"); // no walk can reach the Revit computer

    [Fact]
    public void Thumbnails() => Walk("thumbnails", window =>
    {
        var clock = Stopwatch.StartNew();
        window.ThumbnailsSwitch.IsChecked = true;
        StandardDetailsLiveRenderTests.Pump(() => Shown(window).Count > 0 && Shown(window).All(x => x.Picture is not null), TimeSpan.FromSeconds(30));
        var first = Shown(window);
        Say($"{first.Count} thumbnails of {window.Browser.Rows.Count} built, all with pictures after {clock.ElapsedMilliseconds} ms");
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-thumbnails.png"));
        Assert.InRange(first.Count, 4, 80);
        Assert.All(first, x => Assert.NotNull(x.Picture));

        window.ThumbnailSizeSlider.Value = 140;
        StandardDetailsLiveRenderTests.Pump(() => Shown(window).Count > first.Count && Shown(window).All(x => x.Picture is not null), TimeSpan.FromSeconds(30));
        Assert.True(Shown(window).Count > first.Count);
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-thumbnails-small.png"));

        clock.Restart();
        StandardDetailsLiveRenderTests.Descendants<ScrollViewer>(window.ThumbnailList).First().ScrollToEnd();
        var last = (string)Value(window.Browser.Rows[^1], "DetailNumber")!;
        StandardDetailsLiveRenderTests.Pump(() => Shown(window).Any(x => x.Number == last) && Shown(window).All(x => x.Picture is not null), TimeSpan.FromSeconds(30));
        Say($"the end of the list after {clock.ElapsedMilliseconds} ms");
        Assert.Contains(Shown(window), x => x.Number == last);

        var button = StandardDetailsLiveRenderTests.Descendants<Button>(window.ThumbnailList).First(x => x.DataContext is ThumbnailTile tile && tile.Number == last);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        StandardDetailsLiveRenderTests.Pump(() => window.PreviewImage.Source is not null, TimeSpan.FromSeconds(30));
        Assert.Equal(last, Value(window.DocumentsGrid.SelectedItem, "DetailNumber"));
        Assert.True(Shown(window).Single(x => x.Number == last).IsSelected);
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-thumbnail-chosen.png"));
        Assert.True(StandardDetailsView.Load().Thumbnails);

        // Row 10472 W2 item 3: the list stays beside the thumbnails; a divider dragged stays when another detail is picked; a double-click
        // shows that detail on its own without changing the saved choice.
        Assert.True(window.DocumentsGrid.IsVisible && window.ThumbnailList.IsVisible);
        window.CatalogListColumn.Width = new GridLength(1.2, GridUnitType.Star); // as the divider leaves it
        window.DocumentsGrid.SelectedItem = window.Browser.Rows[0];
        StandardDetailsLiveRenderTests.Pump(() => window.PreviewImage.Source is not null, TimeSpan.FromSeconds(30));
        Assert.Equal(new GridLength(1.2, GridUnitType.Star), window.CatalogListColumn.Width);
        var top = (string)Value(window.Browser.Rows[0], "DetailNumber")!; // brought into view among the thumbnails by its selection
        StandardDetailsLiveRenderTests.Pump(() => Shown(window).Any(x => x.Number == top), TimeSpan.FromSeconds(30));
        button = StandardDetailsLiveRenderTests.Descendants<Button>(window.ThumbnailList).First(x => x.IsVisible && x.DataContext is ThumbnailTile tile && tile.Number == top);
        button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right) { RoutedEvent = Control.MouseDoubleClickEvent });
        Assert.True(window.ThumbnailsSwitch.IsChecked == true, "a double right-click showed the detail on its own");
        button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent });
        StandardDetailsLiveRenderTests.Pump(() => window.PreviewImage.Source is not null && window.PreviewImage.IsVisible, TimeSpan.FromSeconds(30));
        Assert.True(window.IndividualSwitch.IsChecked == true && !window.ThumbnailList.IsVisible && window.DocumentsGrid.IsVisible);
        Assert.Equal(top, Value(window.DocumentsGrid.SelectedItem, "DetailNumber"));
        Assert.True(StandardDetailsView.Load().Thumbnails, "showing one detail by a double-click saved it as the person's choice");
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-thumbnail-double-clicked.png"));
    });

    /// <summary>Row 10472 W4 (Griffin 2.1, db 212): the Details list in subject groups under each discipline, closed at first; every detail
    /// read is listed (in each of its groups, or under Other details); a group opened stays open when the list is read again by itself; a
    /// search opens what it found and, cleared, leaves the groups as they were; the thumbnails show each detail once.</summary>
    [Fact]
    public void Subgroups() => Walk("groups", window =>
    {
        window.IndividualSwitch.IsChecked = true;
        StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count == _detailRows && window.DocumentsGrid.Items.Count > _detailRows, TimeSpan.FromSeconds(30));
        var view = (System.ComponentModel.ICollectionView)window.DocumentsGrid.ItemsSource;
        var groups = view.Groups!.Cast<CollectionViewGroup>().Select(g => (ListSubgroup)g.Name).ToList();
        var lines = window.DocumentsGrid.Items.Cast<DocumentRow>().ToList();
        var headed = groups.Where(g => g.SectionHeading is not null).ToList();
        Say($"{_detailRows} details in {lines.Count} lines, {groups.Count} groups; headings: {string.Join("; ", headed.Select(g => $"{g.SectionHeading} over {g.Name}"))}");
        Assert.Equal(new[] { "Concrete", "Steel", "General", "Wood Frame" }, headed.Select(g => g.Discipline)); // a heading over each discipline's first group
        Assert.All(headed, g => Assert.Same(g, groups.First(x => x.Discipline == g.Discipline)));
        Assert.Equal(_detailRows, lines.Select(x => x.DetailNumber).Distinct().Count()); // every detail read is in the list
        // "Other details" is last under a discipline, where it has any (General has none: db 212's measure, 0 of 125 in no group).
        Assert.All(groups.Where(g => g.Name == ListSubgroup.Other), g => Assert.Same(g, groups.Last(x => x.Discipline == g.Discipline)));
        Assert.Equal(3, groups.Count(g => g.Name == ListSubgroup.Other));
        StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
        var toggles = StandardDetailsLiveRenderTests.Descendants<GroupToggle>(window.DocumentsGrid).Where(x => x.IsVisible).ToList();
        Assert.NotEmpty(toggles);
        Assert.All(toggles, x => Assert.False(x.IsChecked == true, "a group is open at first"));
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-groups-closed.png"));
        // Ledger row 47: with every group closed (no row built) the headings are all there and the columns fill the list.
        Assert.Empty(CutHeadings(window));
        var headingsRow = StandardDetailsLiveRenderTests.Descendants<DataGridColumnHeadersPresenter>(window.DocumentsGrid).First().ActualWidth;
        var columns = window.DocumentsGrid.Columns.Where(x => x.Visibility == Visibility.Visible).Sum(x => x.ActualWidth);
        Say(FormattableString.Invariant($"every group closed: columns {columns:0} of {headingsRow:0} wide"));
        Assert.InRange(columns, headingsRow - 2, headingsRow + 2);

        // A group opened by the person stays open while the list is read again by itself (the catalogue moved).
        var slabs = toggles.First(x => ((ListSubgroup)((CollectionViewGroup)x.DataContext).Name).Name == "Slabs");
        slabs.IsChecked = true;
        StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-groups-slabs-open.png"));
        // The groups themselves are read again with the list when the catalogue moved (final walk, minor 3: the minute's check takes the
        // move, so the list's own read saw none and kept the groups it had).
        var groupReads = 0;
        var readGroups = window.Browser.Session.LoadGroups!;
        window.Browser.Session.LoadGroups = () => { groupReads++; return readGroups(); };
        window.CatalogueWatch.Moved("another mark the catalogue never has");
        var again = window.CatalogueTickAsync();
        StandardDetailsLiveRenderTests.Pump(() => again.IsCompleted, TimeSpan.FromSeconds(60));
        StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
        var open = StandardDetailsLiveRenderTests.Descendants<GroupToggle>(window.DocumentsGrid).Where(x => x.IsVisible && x.IsChecked == true)
            .Select(x => ((ListSubgroup)((CollectionViewGroup)x.DataContext).Name).Key).ToList();
        Say($"after the list was read again: open {string.Join(", ", open)}");
        Assert.Equal(new[] { "Concrete / Slabs" }, open);
        Assert.Equal(1, groupReads);

        // A search finds a detail whatever is closed: what it found is shown; cleared, the groups are as before it.
        window.SearchBox.Text = "pile cap";
        StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count is > 0 and < 30, TimeSpan.FromSeconds(30));
        StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
        var found = StandardDetailsLiveRenderTests.Descendants<GroupToggle>(window.DocumentsGrid).Where(x => x.IsVisible).ToList();
        Say($"\"pile cap\": {window.Browser.Rows.Count} details in {found.Count} groups, {found.Count(x => x.IsChecked == true)} open");
        Assert.All(found, x => Assert.True(x.IsChecked == true, "a group the search found is closed"));
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-groups-search.png"));

        // A chip changed during a search finds anew: the groups it newly found are opened too (final walk, minor 4).
        RadioButton Chip(string name) => ((Panel)window.ChipAll.Parent).Children.OfType<RadioButton>().First(x => (string?)x.Content == name);
        bool Only(string discipline) => window.Browser.Rows.Count > 0 && window.Browser.Rows.Cast<DocumentRow>().All(x => x.Discipline == discipline);
        Chip("Concrete").IsChecked = true;
        StandardDetailsLiveRenderTests.Pump(() => Only("Concrete"), TimeSpan.FromSeconds(30));
        window.SearchBox.Text = "wall";
        StandardDetailsLiveRenderTests.Pump(() => Only("Concrete") && window.Browser.Rows.Count < 200, TimeSpan.FromSeconds(30));
        Chip("Wood Frame").IsChecked = true;
        StandardDetailsLiveRenderTests.Pump(() => Only("Wood Frame"), TimeSpan.FromSeconds(30));
        StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
        var wood = StandardDetailsLiveRenderTests.Descendants<GroupToggle>(window.DocumentsGrid).Where(x => x.IsVisible).ToList();
        Say($"\"wall\", Concrete then Wood Frame: {window.Browser.Rows.Count} details, {wood.Count} groups in view, {wood.Count(x => x.IsChecked == true)} open");
        Assert.NotEmpty(wood);
        Assert.All(wood, x => Assert.Equal("Wood Frame", ((ListSubgroup)((CollectionViewGroup)x.DataContext).Name).Discipline));
        Assert.All(wood, x => Assert.True(x.IsChecked == true, "a group found after the chip changed is closed"));
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-groups-search-chip.png"));
        window.ChipAll.IsChecked = true;
        window.SearchBox.Text = "";
        StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count == _detailRows, TimeSpan.FromSeconds(30));
        StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
        Assert.Equal(new[] { "Concrete / Slabs" }, window.Browser.OpenGroups.Where(x => x.Contains(" / ")).ToArray());

        // Thumbnails: each detail once; a tile chosen selects that detail in the list.
        window.ThumbnailsSwitch.IsChecked = true;
        StandardDetailsLiveRenderTests.Pump(() => Shown(window).Count > 0 && Shown(window).All(x => x.Picture is not null), TimeSpan.FromSeconds(30));
        Assert.Equal(Shown(window).Count, Shown(window).Select(x => x.Number).Distinct().Count());
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-groups-thumbnails.png"));

        // A double-click on a tile shows that detail on its own and leaves the selection where the person chose it: a detail chosen in its
        // second group is not moved to its first (final walk, minor 5).
        var second = window.DocumentsGrid.Items.Cast<DocumentRow>().GroupBy(x => x.DetailNumber).First(x => x.Count() > 1).Last();
        window.DocumentsGrid.SelectedItem = second;
        StandardDetailsLiveRenderTests.Pump(() => Shown(window).Any(x => x.Number == second.DetailNumber && x.IsSelected), TimeSpan.FromSeconds(30));
        var chosen = StandardDetailsLiveRenderTests.Descendants<Button>(window.ThumbnailList).First(x => x.IsVisible && x.DataContext is ThumbnailTile tile && tile.Number == second.DetailNumber);
        Assert.NotSame(second, ((ThumbnailTile)chosen.DataContext).Row); // the tile's own row is the detail's line in its first group
        chosen.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent });
        StandardDetailsLiveRenderTests.Pump(() => window.IndividualSwitch.IsChecked == true && window.PreviewImage.Source is not null, TimeSpan.FromSeconds(30));
        Assert.True(window.IndividualSwitch.IsChecked == true);
        Say($"double-clicked {second.DetailNumber} chosen in {second.Subgroup?.Key}: selected in {(window.DocumentsGrid.SelectedItem as DocumentRow)?.Subgroup?.Key}");
        Assert.Same(second, window.DocumentsGrid.SelectedItem);
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-groups-double-clicked.png"));
    });

    /// <summary>Ledger row 54 (the chip changed during a search was walked on Details only): on Sheets too, a chip changed while a search
    /// is on finds anew and the collections it newly found are open, not counted under closed headings; with the search cleared they are
    /// closed again, as before it. Not covered: the composer's Find details (its own tests).</summary>
    [Fact]
    public void A_chip_changed_during_a_search_on_Sheets_opens_what_it_newly_found() => Walk("sheets-chip", window =>
    {
        RadioButton Chip(string name) => ((Panel)window.ChipAll.Parent).Children.OfType<RadioButton>().First(x => (string?)x.Content == name);
        bool Only(string collections) => window.Browser.Rows.Count > 0 && window.Browser.Rows.All(x => x.IsSheet && x.GroupName.StartsWith(collections, StringComparison.OrdinalIgnoreCase));
        List<GroupToggle> Headings() => StandardDetailsLiveRenderTests.Descendants<GroupToggle>(window.DocumentsGrid).Where(x => x.IsVisible).ToList();
        window.SheetsTab.IsChecked = true;
        StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count == _sheetRows, TimeSpan.FromSeconds(30));
        StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
        Assert.NotEmpty(Headings());
        Assert.All(Headings(), x => Assert.False(x.IsChecked == true, "a collection is open at first"));

        Chip("Concrete").IsChecked = true;
        StandardDetailsLiveRenderTests.Pump(() => Only("Concrete") && window.Browser.Rows.Count < _sheetRows, TimeSpan.FromSeconds(30));
        var concrete = window.Browser.Rows.Count;
        window.SearchBox.Text = "typical";
        StandardDetailsLiveRenderTests.Pump(() => Only("Concrete") && window.Browser.Rows.Count < concrete, TimeSpan.FromSeconds(30));
        StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
        Say($"\"typical\", Concrete: {window.Browser.Rows.Count} of {concrete} sheets, {Headings().Count} collections in view, {Headings().Count(x => x.IsChecked == true)} open");
        Assert.True(Only("Concrete") && window.Browser.Rows.Count < concrete, "the search did not narrow the Concrete sheets");
        Assert.All(Headings(), x => Assert.True(x.IsChecked == true, "a collection the search found is closed"));

        Chip("Wood Frame").IsChecked = true;
        StandardDetailsLiveRenderTests.Pump(() => Only("Wood"), TimeSpan.FromSeconds(30));
        StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
        var wood = Headings();
        Say($"\"typical\", Concrete then Wood Frame: {window.Browser.Rows.Count} sheets, {wood.Count} collections in view, {wood.Count(x => x.IsChecked == true)} open");
        Assert.True(Only("Wood"), "the chip did not change what the search found");
        Assert.NotEmpty(wood);
        Assert.All(wood, x => Assert.True(x.IsChecked == true, "a collection found after the chip changed is closed"));
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-sheets-search-chip.png"));

        window.SearchBox.Text = "";
        StandardDetailsLiveRenderTests.Pump(() => Only("Wood") && window.Browser.Rows.Count > 0 && Headings().All(x => x.IsChecked != true), TimeSpan.FromSeconds(30));
        Say($"the search cleared: {Headings().Count(x => x.IsChecked == true)} of {Headings().Count} collections open");
        Assert.All(Headings(), x => Assert.False(x.IsChecked == true, "a collection stayed open after the search was cleared"));
    });

    [Fact]
    public void Back_to_the_sheet() => Walk("back", window =>
    {
        var chips = ((Panel)window.ChipAll.Parent).Children.OfType<RadioButton>().ToList();
        window.SheetsTab.IsChecked = true;
        StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count == _sheetRows, TimeSpan.FromSeconds(30));
        chips.Single(x => (string?)x.Content == "Concrete").IsChecked = true;
        StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count == 27, TimeSpan.FromSeconds(30));
        window.SearchBox.Text = "typ";
        StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count is > 0 and < 27, TimeSpan.FromSeconds(10));
        window.Height = 640; // a short list still scrolls
        window.KindFilterCombo.SelectedIndex = 3; // Note / schedule
        StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromSeconds(2));
        // Every collection opened, as a person browsing them would (closed at first since row 10472 W2 item 1); they stay open after Back.
        foreach (var group in StandardDetailsLiveRenderTests.Descendants<GroupToggle>(window.DocumentsGrid).ToList()) group.IsChecked = true;
        StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
        var listed = window.Browser.Rows.Count;
        Say($"{listed} sheets match Concrete, Note / schedule and \"typ\"");
        var sheet = window.Browser.Rows[^1]; // the end of the list, so there is a place to come back to
        var name = (string)Value(sheet, "ListId")!;
        window.DocumentsGrid.SelectedItem = sheet;
        window.DocumentsGrid.ScrollIntoView(sheet);
        StandardDetailsLiveRenderTests.Pump(() => window.SheetDetailsWrap.Children.Count > 0 && window.PreviewImage.Source is not null, TimeSpan.FromSeconds(30));
        var place = StandardDetailsLiveRenderTests.Descendants<ScrollViewer>(window.DocumentsGrid).First().VerticalOffset;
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
        Say($"back on {number}, {window.Browser.Rows.Count} of {listed} sheets listed, scrolled {StandardDetailsLiveRenderTests.Descendants<ScrollViewer>(window.DocumentsGrid).First().VerticalOffset:0} of {place:0}");
        Assert.Equal(number, Value(window.DocumentsGrid.SelectedItem, "DetailNumber"));
        Assert.Equal(listed, window.Browser.Rows.Count);
        Assert.Equal(3, window.KindFilterCombo.SelectedIndex);
        Assert.Equal("typ", window.SearchBox.Text);
        Assert.Equal("Concrete", chips.Single(x => x.IsChecked == true).Content);
        Assert.True(window.SheetsTab.IsChecked);
        Assert.Equal(place, StandardDetailsLiveRenderTests.Descendants<ScrollViewer>(window.DocumentsGrid).First().VerticalOffset, 1.0);
        Assert.Equal(Visibility.Collapsed, window.BackToSheetButton.Visibility);
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-back-on-sheet.png"));

        ((Button)window.SheetDetailsWrap.Children[0]).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        StandardDetailsLiveRenderTests.Pump(() => window.BackToSheetButton.Visibility == Visibility.Visible, TimeSpan.FromSeconds(30));
        Assert.Equal(Visibility.Visible, window.BackToSheetButton.Visibility);
        window.SheetsTab.IsChecked = true; // (an engineer has no Parts tab since row 10472's rulings)
        Assert.Equal(Visibility.Collapsed, window.BackToSheetButton.Visibility);
    });

    /// <summary>Real presses, through WPF's input: what a person ticks, then one click for the PDF. The PDF is read, not opened.</summary>
    [Fact]
    public void Tick_and_go() => Walk("picks", window =>
    {
        string? made = null;
        var usual = StandardDetailsSheetComposer.OpenTempPdf;
        StandardDetailsSheetComposer.OpenTempPdf = path => made = path;
        try
        {
            StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count == _detailRows, TimeSpan.FromSeconds(30));
            Assert.Equal(Visibility.Collapsed, window.PickBar.Visibility);

            // The harness does press: a title selects its row. A tick does not.
            Show(window, 4);
            Press(StandardDetailsLiveRenderTests.Descendants<TextBlock>(window.DocumentsGrid).First(x => x.IsVisible && x.Text == (string)Value(window.Browser.Rows[4], "ListTitle")!));
            Assert.Same(window.Browser.Rows[4], window.DocumentsGrid.SelectedItem);
            Tick(window, window.DocumentsGrid, 2);
            Assert.Same(window.Browser.Rows[4], window.DocumentsGrid.SelectedItem);
            var first = Number(window, 2);
            Assert.Equal("1 detail picked", window.PickCountText.Text);
            Tick(window, window.DocumentsGrid, 0);
            var second = Number(window, 0);
            StandardDetailsLiveRenderTests.Pump(() => window.PreviewImage.Source is not null, TimeSpan.FromSeconds(30));
            StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-picks-list.png"));

            // Search, then a thumbnail: the tick beside it does not select, and pressing the drawing does not tick.
            window.SearchBox.Text = "beam";
            StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count is var n && n > 0 && n < _detailRows, TimeSpan.FromSeconds(30));
            window.ThumbnailsSwitch.IsChecked = true;
            StandardDetailsLiveRenderTests.Pump(() => Shown(window).Count > 2 && Shown(window).All(x => x.Picture is not null), TimeSpan.FromSeconds(30));
            var listed = window.Browser.Rows.Count;
            var at = Enumerable.Range(0, Shown(window).Count).First(x => Number(window, x) != first && Number(window, x) != second);
            Tick(window, window.ThumbnailList, at);
            var third = Number(window, at);
            Assert.Null(window.DocumentsGrid.SelectedItem);
            Assert.Equal("3 details picked", window.PickCountText.Text);
            StandardDetailsLiveRenderTests.Descendants<Button>(window.ThumbnailList).First().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal("3 details picked", window.PickCountText.Text);
            Assert.NotNull(window.DocumentsGrid.SelectedItem);
            StandardDetailsLiveRenderTests.Pump(() => window.PreviewImage.Source is not null, TimeSpan.FromSeconds(30));
            StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-picks-thumbnails.png"));

            window.SheetsTab.IsChecked = true;
            window.SearchBox.Text = "";
            StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count == _sheetRows, TimeSpan.FromSeconds(30));
            window.Browser.OpenGroupOf((DocumentRow)window.Browser.Rows[1]); // its collection is closed at first (row 10472 W2 item 1)
            StandardDetailsLiveRenderTests.Pump(() => true, TimeSpan.Zero);
            Tick(window, window.DocumentsGrid, 1);
            var sheet = Number(window, 1);
            Assert.Equal("3 details, 1 sheet picked", window.PickCountText.Text);

            // Show picked, on both tabs; the search is left out, and is there again after it.
            window.DetailsTab.IsChecked = true;
            window.SearchBox.Text = "beam";
            StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count == listed, TimeSpan.FromSeconds(30));
            Click(window.ShowPickedButton);
            StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count == 3 && Shown(window).Count == 3 && Shown(window).All(x => x.Picture is not null), TimeSpan.FromSeconds(30));
            Assert.Equal(new[] { first, second, third }, Enumerable.Range(0, window.Browser.Rows.Count).Select(x => Number(window, x)));
            var rows = window.Browser.Rows.Cast<object>().ToList();
            Assert.Equal("1 sheet is on the Sheets tab.", window.PickNoteText.Text);
            StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-picks-shown.png"));
            window.SheetsTab.IsChecked = true;
            StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count == 1, TimeSpan.FromSeconds(30));
            Assert.Equal(sheet, Number(window, 0));
            Tick(window, window.DocumentsGrid, 0); // off again: the tab is empty and says where the rest are
            Assert.Empty(window.Browser.Rows);
            Assert.Equal("No sheets are picked. 3 details are on the Details tab.", window.EmptySheetsText.Text);
            StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-picks-none-here.png"));
            (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
            StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
            Assert.True(window.ListPickColumn.ActualWidth >= 36, "the tick boxes are cut");
            StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-picks-smallest.png"));
            (window.Width, window.Height) = (1600, 1000);
            Click(window.GoToDetailsButton);
            StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count == 3, TimeSpan.FromSeconds(30));
            Click(window.ShowPickedButton);
            StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count == listed, TimeSpan.FromSeconds(30));
            Assert.Equal(listed, window.Browser.Rows.Count);
            Assert.Equal("beam", window.SearchBox.Text);

            // Row 10472 (Ian 22 Dec): an engineer has no Parts tab; were it checked all the same, the list stays the details and the ticks stay.
            Assert.False(window.PartsTab.IsVisible);
            window.PartsTab.IsChecked = true;
            StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromMilliseconds(400));
            Assert.True(window.DetailsTab.IsChecked);
            Assert.Equal(listed, window.Browser.Rows.Count);
            Assert.Equal(Visibility.Visible, window.ListPickColumn.Visibility);
            Assert.Equal("3 details picked", window.PickCountText.Text);
            window.SearchBox.Text = "";
            window.SheetsTab.IsChecked = true;
            StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count == _sheetRows, TimeSpan.FromSeconds(30));
            window.Browser.OpenGroupOf((DocumentRow)window.Browser.Rows[1]); // its collection is closed at first (row 10472 W2 item 1)
            StandardDetailsLiveRenderTests.Pump(() => true, TimeSpan.Zero);
            Tick(window, window.DocumentsGrid, 1);

            var clock = Stopwatch.StartNew();
            Click(window.MakePdfButton);
            Assert.False(window.OpenReviewSetButton.IsEnabled || window.MakePdfButton.IsEnabled);
            StandardDetailsLiveRenderTests.Pump(() => made is not null && window.MakePdfButton.IsEnabled, TimeSpan.FromSeconds(60));
            Say($"Make PDF: {window.PickCountText.Text}, {clock.ElapsedMilliseconds} ms, {made}");
            Assert.NotNull(made);
            Assert.True(window.OpenReviewSetButton.IsEnabled);
            Assert.Equal("Make PDF", window.MakePdfButtonText.Text);
            Assert.Equal("Opened 3 details, 1 sheet as one PDF.", window.ActivityMessageText.Text);
            using (var pdf = UglyToad.PdfPig.PdfDocument.Open(made!))
            {
                var pages = pdf.GetPages().ToList();
                Say(string.Join("; ", pages.Select(x => $"{x.Width:0} x {x.Height:0}")));
                Assert.Equal(4, pages.Count);
                foreach (var (row, page) in rows.Zip(pages))
                {
                    var words = string.Join(" ", page.GetWords());
                    Assert.Contains((string)Value(row, "DetailNumber")!, words);
                    Assert.Equal((string)Value(row, "NotReadyText")! != "", words.Contains("Not ready yet"));
                }

                Assert.Contains(rows, x => (string)Value(x, "NotReadyText")! != "");
            }

            File.Copy(made!, Path.Combine(_pictures, "walk-picks.pdf"), overwrite: true);
            File.Delete(made!);

            Click(window.ClearPicksButton);
            Assert.Equal(Visibility.Collapsed, window.PickBar.Visibility);
            Assert.DoesNotContain(StandardDetailsLiveRenderTests.Descendants<CheckBox>(window.DocumentsGrid), x => x.IsChecked == true);
        }
        finally { StandardDetailsSheetComposer.OpenTempPdf = usual; }
    });

    /// <summary>Ian 22 Dec (Griffin 1.3): Open list as PDF is shown to gatekeepers only, by the role test that shows Approve / Reject.
    /// COMPARES, live: an engineer has no such button on either tab and a click raised all the same makes no PDF; Sheet groups stays on the
    /// Sheets tab, alone at the right with no gap beside it; a gatekeeper has the button, and where the row over the list only just needs
    /// two lines it stays where it is while the button counts, and the PDF is the list with its cover.
    /// DOES NOT: read Make PDF or a collection's Open PDF (Tick_and_go, Subgroups: the builder they share is untouched).
    /// Same-class fault it would miss: another button added later that reaches OpenAsOnePdfAsync with the cover for an engineer.</summary>
    [Fact]
    public void Open_list_as_PDF_is_the_gatekeepers_and_Sheet_groups_stays() => Walk("list-pdf", window =>
    {
        string? made = null;
        var usual = StandardDetailsSheetComposer.OpenTempPdf;
        StandardDetailsSheetComposer.OpenTempPdf = path => made = path;
        try
        {
            Assert.Equal(Visibility.Collapsed, window.ApproveButton.Visibility);
            Assert.Equal(Visibility.Collapsed, window.OpenReviewSetButton.Visibility);
            Click(window.OpenReviewSetButton);
            StandardDetailsLiveRenderTests.Pump(() => made is not null, TimeSpan.FromSeconds(2));
            Assert.Null(made);
            Assert.False(window.SheetGroupsButton.IsVisible); // Details: the row over the list holds the tabs alone
            window.SheetsTab.IsChecked = true;
            StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count == _sheetRows, TimeSpan.FromSeconds(30));
            Assert.False(window.OpenReviewSetButton.IsVisible);
            Assert.True(window.SheetGroupsButton.IsVisible);
            Assert.Equal(0, window.SheetGroupsButton.Margin.Left);
            foreach (var (width, height) in new[] { (1600.0, 1000.0), (1320.0, 800.0), (window.MinWidth, 720.0) })
            {
                (window.Width, window.Height) = (width, height);
                StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromMilliseconds(200));
                // Alone, it ends where the row over the list ends, on the tabs' own line.
                var row = window.Browser.ListHeaderRow;
                var right = window.SheetGroupsButton.TranslatePoint(new Point(window.SheetGroupsButton.ActualWidth, 0), row).X;
                Say($"engineer, Sheets at {width:0}: Sheet groups ends {row.ActualWidth - right:0.#} from the row's right edge, {ActionsTop(window, window.SheetGroupsButton):0} under the tabs' top");
                Assert.InRange(row.ActualWidth - right, -0.5, 0.5);
                StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, $"walk-engineer-sheets-no-open-list-{width:0}.png"));
            }

            window.Close();
            SetRoles(new[] { "*", "nobody", "nobody" });
            var theirs = Open();
            try
            {
                Assert.True(theirs.OpenReviewSetButton.IsVisible);
                theirs.SheetsTab.IsChecked = true;
                StandardDetailsLiveRenderTests.Pump(() => theirs.Browser.Rows.Count == _sheetRows, TimeSpan.FromSeconds(30));
                Assert.True(theirs.OpenReviewSetButton.IsVisible && theirs.SheetGroupsButton.IsVisible);
                Assert.Equal(8, theirs.SheetGroupsButton.Margin.Left);
                StandardDetailsLiveRenderTests.Render(theirs, Path.Combine(_pictures, "walk-gatekeeper-sheets-open-list.png"));

                // Where the row over the list only just needs two lines, it stays as it is while the button counts.
                theirs.DetailsTab.IsChecked = true;
                theirs.SearchBox.Text = "beam";
                theirs.IndividualSwitch.IsChecked = true;
                StandardDetailsLiveRenderTests.Pump(() => theirs.Browser.Rows.Count > 0 && theirs.Browser.Rows.Count < _detailRows, TimeSpan.FromSeconds(30));
                // Searched down to the least width (1060) for where Open list as PDF first goes under the tabs (row 10472 W2 item 3: the List / Thumbnails
                // switch, which was the middle of this row, moved to the right pane); at the least width if it never does.
                theirs.Width = Enumerable.Range(0, 131).Select(x => 1320.0 - (x * 2)).FirstOrDefault(x => { theirs.Width = x; theirs.UpdateLayout(); return ActionsTop(theirs) > 20; }, theirs.MinWidth);
                var top = ActionsTop(theirs);
                Click(theirs.OpenReviewSetButton);
                var tops = new HashSet<double>();
                StandardDetailsLiveRenderTests.Pump(() => { theirs.UpdateLayout(); tops.Add(ActionsTop(theirs)); return made is not null && theirs.OpenReviewSetButton.IsEnabled; }, TimeSpan.FromSeconds(60));
                Assert.Equal(new[] { top }, tops);
                Say($"gatekeeper, Open list as PDF at {theirs.Width:0}: Open list as PDF stayed at {top:0}");
                using (var list = UglyToad.PdfPig.PdfDocument.Open(made!)) Assert.Contains("CURRENT-CONTENT REVIEW", string.Join(" ", list.GetPage(1).GetWords()));
                File.Delete(made!);
            }
            finally { theirs.Close(); }
        }
        finally { StandardDetailsSheetComposer.OpenTempPdf = usual; }
    });

    private static double ActionsTop(StandardDetailsWindow window, FrameworkElement? of = null) => Math.Round((of ?? window.OpenReviewSetButton).TranslatePoint(new Point(), window.CatalogTabs).Y);

    private static string Number(StandardDetailsWindow window, int row) => (string)Value(window.Browser.Rows[row], "DetailNumber")!;

    /// <summary>The detail read at this place, shown in the list: its group opened (closed at first, row 10472 W4) and laid out.</summary>
    private static void Show(StandardDetailsWindow window, int row)
    {
        var line = window.Browser.Rows[row];
        window.Browser.OpenGroupOf(line);
        var name = "Pick " + line.DetailNumber;
        StandardDetailsLiveRenderTests.Pump(() =>
        {
            window.Browser.ScrollToRow(line); // the app's own way to a row (a jump from a sheet uses it)
            return StandardDetailsLiveRenderTests.Descendants<CheckBox>(window.DocumentsGrid).Any(x => x.IsVisible && System.Windows.Automation.AutomationProperties.GetName(x) == name);
        }, TimeSpan.FromSeconds(5));
        var toggles = StandardDetailsLiveRenderTests.Descendants<GroupToggle>(window.DocumentsGrid).Where(x => x.IsVisible).Select(x => $"{((CollectionViewGroup)x.DataContext).Name}={x.IsChecked}");
        Assert.True(StandardDetailsLiveRenderTests.Descendants<CheckBox>(window.DocumentsGrid).Any(x => x.IsVisible && System.Windows.Automation.AutomationProperties.GetName(x) == name),
            $"{line.DetailNumber} in {line.Subgroup?.Key} not shown; open {string.Join(", ", window.Browser.OpenGroups)}; toggles {string.Join(", ", toggles)}");
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static void Tick(StandardDetailsWindow window, DependencyObject list, int row)
    {
        var name = "Pick " + Number(window, row);
        if (ReferenceEquals(list, window.DocumentsGrid)) Show(window, row); // its group is closed at first (row 10472 W4)
        // A detail in several open groups has a box in each (row 10472 W4): the first is pressed; they are one tick.
        Press(StandardDetailsLiveRenderTests.Descendants<CheckBox>(list).First(x => x.IsVisible && System.Windows.Automation.AutomationProperties.GetName(x) == name));
        StandardDetailsLiveRenderTests.Pump(() => true, TimeSpan.Zero);
    }

    // WPF's own input queue decides whether a press that was taken goes on to the second event, which a grid cell acts on even
    // when it is marked handled. The pointer is not over this window, so that second event is sent to the element here.
    private static void Press(UIElement on)
    {
        static MouseButtonEventArgs Down(RoutedEvent kind, object on) => new(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = kind, Source = on };
        var goesOn = false;
        void Watch(object sender, PreProcessInputEventArgs e) => goesOn |= e.StagingItem.Input.RoutedEvent == Mouse.MouseDownEvent;
        InputManager.Current.PreProcessInput += Watch;
        try { InputManager.Current.ProcessInput(Down(Mouse.PreviewMouseDownEvent, on)); }
        finally { InputManager.Current.PreProcessInput -= Watch; }
        if (goesOn) on.RaiseEvent(Down(Mouse.MouseDownEvent, on));
    }

    [Fact]
    public void Plain_words() => Walk("words", window =>
    {
        Assert.Equal(StandardDetailsWindow.Purpose(mayDecide: false), window.PurposeText.Text);
        Assert.False(window.ApproveButton.IsEnabled);
        Assert.Equal((Visibility.Collapsed, Visibility.Collapsed), (window.ApproveButton.Visibility, window.RejectButton.Visibility));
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
            StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count > 0, TimeSpan.FromSeconds(30));
            Assert.Contains($" {window.Browser.Rows.Count} {discipline} detail", window.EmptySheetsText.Text);
            Assert.False(window.EmptySheetsPanel.IsVisible);
        }

        chips.Single(x => (string?)x.Content == "Concrete").IsChecked = true;
        window.SheetsTab.IsChecked = true;
        StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count == 27, TimeSpan.FromSeconds(30));
        window.DocumentsGrid.SelectedItem = window.Browser.Rows[0];
        StandardDetailsLiveRenderTests.Pump(() => window.SheetDetailsWrap.Children.Count > 0, TimeSpan.FromSeconds(30));
        ((Button)window.SheetDetailsWrap.Children[0]).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        StandardDetailsLiveRenderTests.Pump(() => window.ActivityMessageText.Text.StartsWith("Opened", StringComparison.Ordinal), TimeSpan.FromSeconds(30));
        Assert.StartsWith("Opened KOR-D-", window.ActivityMessageText.Text);
        window.DocumentsGrid.SelectedItem = window.Browser.Rows[0];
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

    /// <summary>Row 10472 (Ian 22 Dec #159021, ruling 4): Parts is the gatekeeper's Approve / Reject of the Quick Insert families, so the tab
    /// is shown to gatekeepers only - by the same role test as Approve / Reject. Everyone else has no tab and no other way in: checking the
    /// hidden tab lands on Details with the details listed; the person's saved view (the only state the window keeps) holds no tab; the
    /// window has no key binding. A gatekeeper has the tab and it lists the parts.
    /// Same-class fault it would miss: a route added later that shows parts WITHOUT parts mode (parts mode itself is refused in one place).</summary>
    [Fact]
    public void Parts_is_the_gatekeepers_and_nobody_else_reaches_it() => Walk("parts", window =>
    {
        Assert.False(window.PartsTab.IsVisible);
        Assert.Equal(Visibility.Collapsed, window.ApproveButton.Visibility);
        window.PartsTab.IsChecked = true; // as a remembered tab or a shortcut would
        StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromMilliseconds(600));
        Assert.True(window.DetailsTab.IsChecked);
        Assert.False(window.PartsTab.IsChecked);
        Assert.Equal(_detailRows, window.Browser.Rows.Count);
        Assert.DoesNotContain(window.Browser.Rows.Cast<object>(), x => (bool)Value(x, "IsPart")!);
        Assert.Equal("DETAIL #", window.ListIdColumn.Header);
        Assert.Equal(new[] { "SheetGroups", "Thumbnails", "TileWidth" },
            typeof(StandardDetailsView).GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public).Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Empty(window.InputBindings);
        Assert.Empty(window.CommandBindings);
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, "walk-engineer-no-parts-tab.png"));
        window.Close();

        SetRoles(new[] { "*", "nobody", "nobody" });
        var theirs = Open();
        try
        {
            Assert.True(theirs.PartsTab.IsVisible);
            Assert.Equal(Visibility.Visible, theirs.ApproveButton.Visibility); // its own setting: the pane it sits in shows with a row chosen
            theirs.PartsTab.IsChecked = true;
            StandardDetailsLiveRenderTests.Pump(() => theirs.Browser.Rows.Count > 0 && theirs.Browser.Rows.Cast<object>().All(x => (bool)Value(x, "IsPart")!), TimeSpan.FromSeconds(30));
            Assert.All(theirs.Browser.Rows.Cast<object>(), x => Assert.True((bool)Value(x, "IsPart")!));
            Assert.Equal("PART", theirs.ListIdColumn.Header);
            StandardDetailsLiveRenderTests.Render(theirs, Path.Combine(_pictures, "walk-gatekeeper-parts-tab.png"));
        }
        finally { theirs.Close(); }
    });

    /// <summary>The smallest window, two between and the usual one, for both roles, with each kind of thing chosen and with nothing: the
    /// filters and counts, the row over the list, the title and its label, the drawing and the buttons under it are whole.</summary>
    [Fact]
    public void Nothing_is_cut_in_a_small_window() => Walk("small", window =>
    {
        var faults = SmallWindows(window, "engineer");
        window.Close();
        SetRoles(new[] { "*", "nobody", "nobody" });
        var theirs = Open();
        try { faults.AddRange(SmallWindows(theirs, "gatekeeper")); }
        finally { theirs.Close(); }
        Assert.True(faults.Count == 0, $"{faults.Count} fault(s): {string.Join("; ", faults)}");
    });

    /// <summary>The least height left for a drawing. A sheet is 36 x 24 in: in 120 it shows 150 px wide, enough to tell which one it
    /// is and to click for the zoom. A detail has wider margins round it, so it needs 150 to show about 100 px high.</summary>
    private const double LeastSheetHeight = 120, LeastDetailHeight = 150;

    private List<string> SmallWindows(StandardDetailsWindow window, string who)
    {
        var faults = new List<string>();
        window.IndividualSwitch.IsChecked = true; // the one before left its choice
        StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
        Tick(window, window.DocumentsGrid, 0);
        var usual = (window.Width, window.Height);
        foreach (var show in who == "gatekeeper" ? new[] { "list", "thumbnails", "sheets", "parts" } : new[] { "list", "thumbnails", "sheets" }) // Parts: gatekeepers only (row 10472)
        {
            (window.Width, window.Height) = usual;
            (show switch { "sheets" => window.SheetsTab, "parts" => window.PartsTab, "thumbnails" => window.ThumbnailsSwitch, _ => window.IndividualSwitch }).IsChecked = true;
            StandardDetailsLiveRenderTests.Pump(() => show switch
            {
                "sheets" => window.Browser.Rows.Count == _sheetRows,
                "parts" => window.ListPickColumn.Visibility == Visibility.Collapsed && window.Browser.Rows.Count is var n && n > 0 && n != _sheetRows && n != _detailRows,
                _ => window.Browser.Rows.Count == _detailRows,
            }, TimeSpan.FromSeconds(30));
            var items = window.Browser.Rows.Cast<object>().ToList();
            var choices = show switch
            {
                "sheets" => new[] { ("nothing", null), ("D1.02", items.Single(x => (string)Value(x, "ListId")! == "D1.02")), ("S1.03, 30 links", items.First(x => (string)Value(x, "ListId")! == "S1.03")) },
                "parts" => new[] { ("nothing", null), ("a part", items[1]) },
                _ => new[] { ("nothing", null), ("approved", items.First(x => (string)Value(x, "StatusLabel")! == "Approved")), ("pending", (object?)items.First(x => (string)Value(x, "StatusLabel")! == "Pending")) },
            };
            foreach (var (chosen, row) in choices)
            {
                window.SheetDetailsWrap.Children.Clear(); // the links of the one before are not what is waited for
                window.DocumentsGrid.SelectedItem = row;
                StandardDetailsLiveRenderTests.Pump(() => Loaded(show, row), TimeSpan.FromSeconds(30));
                Assert.True(Loaded(show, row), $"{who}, {show}, {chosen}: the drawing or the links did not load");
                Sizes(show, chosen, row is not null);
            }

            if (show != "sheets") continue;

            // A detail opened from a sheet has Back to the sheet beside the Thumbnails / Individual switch (it took the drawing's height over the title).
            window.SheetDetailsWrap.Children.Clear();
            window.DocumentsGrid.SelectedItem = choices[1].Item2;
            StandardDetailsLiveRenderTests.Pump(() => window.SheetDetailsWrap.Children.Count > 0, TimeSpan.FromSeconds(30));
            Click((Button)window.SheetDetailsWrap.Children[0]);
            StandardDetailsLiveRenderTests.Pump(() => window.BackToSheetButton.IsVisible && window.PreviewImage.Source is not null, TimeSpan.FromSeconds(30));
            Assert.True(window.BackToSheetButton.IsVisible && window.PreviewImage.Source is not null);
            Assert.True(window.IndividualSwitch.IsChecked == true && StandardDetailsView.Load().Thumbnails, "a detail opened from a sheet is shown on its own, and Thumbnails, the choice before, stays saved");
            Sizes("list", "opened from a sheet", true); // opened from a sheet, a detail is shown on its own (row 10472 W2 item 3)
        }

        return faults;

        bool Loaded(string show, object? row) => row is null || (window.PreviewImage.Source is not null && (show != "sheets" || window.SheetDetailsWrap.Children.Count > 0));

        void Sizes(string show, string chosen, bool any)
        {
            foreach (var (width, height) in new[] { (window.MinWidth, window.MinHeight), (1140, window.MinHeight), (1230, window.MinHeight), (1320, window.MinHeight), (1320, 800) })
            {
                (window.Width, window.Height) = (width, height);
                StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromMilliseconds(150));
                if (show == "thumbnails") StandardDetailsLiveRenderTests.Pump(() => Shown(window).Count > 0 && Shown(window).All(x => x.Picture is not null), TimeSpan.FromSeconds(30));
                var name = $"{who}, {show}, {chosen}, {width:0} x {height:0}";
                if (width <= window.MinWidth || height >= 800) StandardDetailsLiveRenderTests.Render(window, Path.Combine(_pictures, $"walk-{who}-{width:0}-{show}-{chosen.Split(',')[0].Replace(' ', '-')}.png"));
                faults.AddRange(SmallWindowFaults(window, show, any, name, oneRow: width >= 1320).Select(x => $"{name}: {x}"));
            }
        }
    }

    private List<string> SmallWindowFaults(StandardDetailsWindow window, string show, bool chosen, string name, bool oneRow)
    {
        var root = (FrameworkElement)window.Content;
        var over = new FrameworkElement[] { window.SheetsTab, window.DetailsTab, window.PartsTab, window.IndividualSwitch, window.ThumbnailsSwitch, window.ThumbnailSizeSlider, window.OpenReviewSetButton }
            .Where(x => x.IsVisible).ToList();
        Assert.Equal(show switch { "list" => 6, "thumbnails" => 7, _ => 4 } - (window.PartsTab.IsVisible ? 0 : 2), over.Count); // an engineer has no Parts tab and no Open list as PDF
        var decide = new[] { window.RejectButton, window.ApproveButton }.Where(x => x.IsVisible).ToList();
        var all = over.Concat(((Panel)window.ChipAll.Parent).Children.OfType<RadioButton>())
            .Concat(new FrameworkElement[] { window.KindFilterCombo, window.HeroSummaryText, window.BackToSheetButton, window.DetailTitleText, window.DetailStatusPill, window.DetailTypeCombo, window.OpenSheetPdfButton, window.ActionHintText })
            .Concat(decide).Where(x => x.IsVisible).ToList();
        var found = LogicalTree.CutOrCovered(root, all.Where(x => x is not RadioButton || over.Contains(x))); // the chips are round, with nothing at their corners
        found.AddRange(LogicalTree.CutOrCovered(root, decide.Append(window.OpenSheetPdfButton).Where(x => x.IsVisible).Select(x => (FrameworkElement)x.Content)).Select(x => "the words of a button: " + x));

        Rect Box(FrameworkElement of) => of.TransformToAncestor(root).TransformBounds(new Rect(of.RenderSize));
        for (var i = 0; i < all.Count; i++)
            for (var j = i + 1; j < all.Count; j++)
                if (Rect.Intersect(Box(all[i]), Box(all[j])) is { IsEmpty: false, Width: > 0.5, Height: > 0.5 }) found.Add($"{all[i].Name} {(all[i] as RadioButton)?.Content} and {all[j].Name} overlap");

        // Reject and Approve are as tall as Open PDF's own words make a button, whatever the hint needs.
        found.AddRange(decide.Where(x => x.ActualHeight is < 34 or > 42).Select(x => $"{x.Name} is {x.ActualHeight:0} tall"));
        if (!Equals(window.DetailTitleText.ToolTip, window.DetailTitleText.Text)) found.Add("the title's full words are not under the pointer");
        // Row 10472 W2 item 3: with Thumbnails the right pane holds the thumbnails, not the drawing; the list stays beside them.
        var drawing = show == "thumbnails" ? window.ThumbnailList : (FrameworkElement)((FrameworkElement)window.PreviewImage.Parent).Parent;
        var least = show is "list" or "thumbnails" ? LeastDetailHeight : LeastSheetHeight;
        if (drawing.ActualHeight < least) found.Add($"the {(show == "thumbnails" ? "thumbnails have" : "drawing has")} {drawing.ActualHeight:0} of {least:0}");
        else if (chosen) found.AddRange(LogicalTree.CutOrCovered(root, new[] { drawing }));
        found.AddRange(CutHeadings(window)); // the list is beside the thumbnails too (row 10472 W2 item 3)
        // Row 10472 (office rule 11): the one layout check both windows share - its list rule is the composer's; here the list keeps the
        // rule this walk always had (the drawing's height above), so only text and controls are checked.
        found.AddRange(LayoutFaults.Of(root, MainWindowRules));
        var twoRows = over.Any(x => Box(x).Top > Box(over[0]).Bottom);
        Say($"{name}: drawing {drawing.ActualHeight:0} high, hint {window.ActionHintText.ActualHeight:0}, {(twoRows ? 2 : 1)} row(s) over the list, {found.Count} fault(s)");
        if (oneRow && twoRows) found.Add("the row over the list broke at the usual width");
        return found;
    }

    /// <summary>The main window under the shared check: its list's own rule stays this walk's. DetailTitleText may be cut: a long title is
    /// trimmed by design, with its full words under the pointer (checked above: "the title's full words are not under the pointer"). So may a sheet's
    /// detail chips (SheetDetailsWrap): one line each since polish item 3, a long title trimmed and whole in the chip's tooltip.</summary>
    private static readonly LayoutRules MainWindowRules = new() { CheckLists = false, CutAllowed = new HashSet<string> { "DetailTitleText", "SheetDetailsWrap" } };

    // A heading is cut when a word of it is wider than the room it has, or when its column leaves the list.
    private static IEnumerable<string> CutHeadings(StandardDetailsWindow window)
    {
        // Every shown column that has a heading shows it (cleanup before V42: a list with no row built drew no headings at all once its
        // title column had a width in pixels, and nothing here looked for a heading that is not there).
        var shown = StandardDetailsLiveRenderTests.Descendants<DataGridColumnHeader>(window.DocumentsGrid).Where(x => x.IsVisible && x.ActualWidth > 0 && x.Content is string { Length: > 0 }).Select(x => (string)x.Content).ToList();
        foreach (var column in window.DocumentsGrid.Columns.Where(x => x.Visibility == Visibility.Visible && x.Header is string { Length: > 0 }))
            if (!shown.Contains((string)column.Header)) yield return $"the heading {column.Header} is not shown";
        foreach (var heading in StandardDetailsLiveRenderTests.Descendants<DataGridColumnHeader>(window.DocumentsGrid).Where(x => x.IsVisible && x.Content is string { Length: > 0 }))
        {
            var text = StandardDetailsLiveRenderTests.Descendants<TextBlock>(heading).Single();
            var right = heading.TranslatePoint(new Point(heading.ActualWidth, 0), window.DocumentsGrid).X;
            if (right > window.DocumentsGrid.ActualWidth + 0.5) yield return $"the heading {text.Text} leaves the list";
            foreach (var word in text.Text.Split(' '))
            {
                var alone = new TextBlock { Text = word, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
                alone.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                var room = heading.ActualWidth - heading.Padding.Left - heading.Padding.Right;
                if (alone.DesiredSize.Width > room + 0.5) yield return $"the heading {text.Text} is cut ({room:0} of {alone.DesiredSize.Width:0})";
            }
        }
    }

    private void ReadStatuses(StandardDetailsWindow window, bool gatekeeper)
    {
        foreach (var tab in new[] { window.DetailsTab, window.SheetsTab })
        {
            tab.IsChecked = true;
            window.IndividualSwitch.IsChecked = true; // the pane is read: one detail, not the thumbnails (the default since row 10472)
            var rows = tab == window.DetailsTab ? _detailRows : _sheetRows;
            StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count == rows, TimeSpan.FromSeconds(30));
            window.DocumentsGrid.SelectedItem = window.Browser.Rows[1];
            StandardDetailsLiveRenderTests.Pump(() => window.PreviewImage.Source is not null, TimeSpan.FromSeconds(30));
            var all = window.Browser.Rows.Cast<object>().ToList();
            Say($"{tab.Content}: {all.Count(x => (string)Value(x, "CapturedDay")! != "")} of {all.Count} have a date; {all.Count(x => (bool)Value(x, "ShowsStatus")!)} show a status; \"{window.HeroSummaryText.Text}\"; \"{window.DetailSubtitleText.Text}\"");
            Assert.Equal(rows, all.Count);
            Assert.All(all, x => Assert.NotEqual("", Value(x, "CapturedDay")));
            var words = string.Join("|", StandardDetailsLiveRenderTests.Descendants<TextBlock>(window).Where(x => x.IsVisible).Select(x => x.Text));
            foreach (var status in new[] { "Approved", "approved", "Pending", "pending" })
                if (!gatekeeper) Assert.DoesNotContain(status, words);
            if (gatekeeper) Assert.Contains("Pending", words);
            var marked = all.Where(x => (string)Value(x, "NotReadyText")! != "").ToList();
            Say($"{marked.Count} of {all.Count} say \"Not ready yet\"");
            Assert.All(marked, x => Assert.Contains((string)Value(x, "StatusLabel")!, new[] { "Pending", "Held" }));
            Assert.Equal(!gatekeeper && tab == window.DetailsTab, marked.Count > 0);
            Assert.Equal(marked.Count > 0, words.Contains("Not ready yet"));
            Assert.Equal(StandardDetailsWindow.Purpose(gatekeeper), window.PurposeText.Text);
            ReadButtons(window, gatekeeper, sheet: tab == window.SheetsTab);
            var picture = Path.Combine(_pictures, $"walk-{(gatekeeper ? "gatekeeper" : "engineer")}");
            if (tab == window.SheetsTab) StandardDetailsLiveRenderTests.Pump(() => window.SheetDetailsWrap.Children.Count > 0, TimeSpan.FromSeconds(30));
            StandardDetailsLiveRenderTests.Render(window, picture + (tab == window.DetailsTab ? ".png" : "-sheets.png"));
            if (tab == window.SheetsTab) continue;
            Tick(window, window.DocumentsGrid, 0);
            (window.Width, window.Height) = (1320, 800);
            window.ThumbnailsSwitch.IsChecked = true;
            StandardDetailsLiveRenderTests.Pump(() => Shown(window).Count > 2 && Shown(window).All(x => x.Picture is not null), TimeSpan.FromSeconds(30));
            Assert.Equal(!gatekeeper, StandardDetailsLiveRenderTests.Descendants<TextBlock>(window.ThumbnailList).Any(x => x.IsVisible && x.Text == "Not ready yet"));
            StandardDetailsLiveRenderTests.Render(window, picture + "-thumbnails.png");
            (window.Width, window.Height) = (1600, 1000);
            window.ThumbnailsSwitch.IsChecked = false;
            window.IndividualSwitch.IsChecked = true;
        }
    }

    /// <summary>The Tools and Gatekeeper menus each person sees, line by line: a line for every right they have and none they would be refused
    /// (row 10370: the gatekeeper's tasks under their own button, shown only to approvers, publishers and admins).</summary>
    private void CheckMenu(StandardDetailsWindow window, string who)
    {
        var tools = Lines(window.ToolsButton);
        var gatekeeper = window.GatekeeperButton.Visibility == Visibility.Visible ? Lines(window.GatekeeperButton) : new List<string>();
        Say($"{who} Tools: {string.Join(" | ", tools)}; Gatekeeper: {string.Join(" | ", gatekeeper)}");
        RenderMenu(window.ToolsButton.ContextMenu!, Path.Combine(_pictures, $"walk-menu-{who}-tools.png"));
        if (gatekeeper.Count > 0) RenderMenu(window.GatekeeperButton.ContextMenu!, Path.Combine(_pictures, $"walk-menu-{who}-gatekeeper.png"));
        Assert.Equal(new[] { "Compose Sheet", "-", "Add KOR details to my Bluebeam", "-", "Propose a detail", "My proposals" }, tools); // Ian 22 Dec: the registers are the gatekeeper's
        Assert.Equal(who switch
        {
            "publisher" => new[] { "Proposals", "-", "Edit title / discipline", "Retire detail", "-", "Reconcile with the model", "-", "Registers and catalogue history", "-", "Publish to Master", "Save layout from Master" },
            "approver" => new[] { "Proposals", "-", "Edit title / discipline", "Retire detail", "-", "Reconcile with the model", "-", "Registers and catalogue history" },
            _ => Array.Empty<string>(),
        }, gatekeeper);
        Assert.Equal(who == "publisher", ((string)window.GatekeeperButton.ToolTip).Contains("publish", StringComparison.OrdinalIgnoreCase));

        // A menu's own picture, laid out off the screen and never opened: a popup would show on the desk of whoever runs the walk.
        static void RenderMenu(ContextMenu menu, string path)
        {
            menu.ApplyTemplate();
            menu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            menu.Arrange(new Rect(menu.DesiredSize));
            menu.UpdateLayout();
            var picture = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Max(menu.ActualWidth, 1), (int)Math.Max(menu.ActualHeight, 1), 96, 96, PixelFormats.Pbgra32);
            picture.Render(menu);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(picture));
            using var stream = File.Create(path);
            encoder.Save(stream);
        }

        static List<string> Lines(Button button) => button.ContextMenu!.Items.Cast<Control>().Where(x => x.Visibility == Visibility.Visible)
            .Select(x => x is MenuItem item ? ((string)item.Header).TrimEnd('.') : "-").ToList();
    }

    private static readonly (string Who, string[] Roles)[] People =
    {
        // Approvers, Publishers, Admins, Contributors: "*" is everybody, so this user
        ("engineer", new[] { "nobody", "nobody", "nobody", "nobody" }),
        ("contributor", new[] { "nobody", "nobody", "nobody", "*" }),
        ("publisher", new[] { "nobody", "*", "nobody", "nobody" }),
        ("approver", new[] { "*", "nobody", "nobody", "nobody" }), // last: the request it makes is never answered
    };

    /// <summary>Reconcile opens a file on the Revit computer. Without the right to approve it is refused, in the window's own words, and
    /// nothing is asked of the bridge; the approver's press, after it, proves that a request would have been seen.</summary>
    [Fact]
    public void Each_role_may_do_what_its_menu_offers() => Walk("roles", first =>
    {
        first.Close();
        foreach (var (who, roles) in People)
        {
            SetRoles(roles);
            var window = Open();
            try
            {
                var refused = new List<string>();
                CheckMenu(window, who);
                window.ShowRefusal = (message, _, _) => refused.Add(message);
                if (who == "publisher") continue; // asks as the approver does
                window.ReconcileMenuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var may = who == "approver";
                StandardDetailsLiveRenderTests.Pump(() => may && Requests().Any(), TimeSpan.FromSeconds(may ? 20 : 2));
                Say($"{who}, Reconcile: {Requests().Count()} request(s) to the bridge; refused: \"{string.Join("|", refused)}\"");
                Assert.Equal(may ? Array.Empty<string>() : new[] { "You do not have permission to compare the catalogue with the model." }, refused);
                Assert.Equal(may, Requests().Any());
            }
            finally { window.Close(); }
        }

        IEnumerable<string> Requests() => Directory.Exists(_bridge) ? Directory.EnumerateFiles(_bridge, "*", SearchOption.AllDirectories) : Array.Empty<string>();
    });

    /// <summary>With something selected: what each sees, off the window itself.</summary>
    private void ReadButtons(StandardDetailsWindow window, bool gatekeeper, bool sheet)
    {
        foreach (var button in new[] { window.ApproveButton, window.RejectButton, window.AddDetailButton }) Assert.Equal(gatekeeper, button.IsVisible);
        Assert.True(window.OpenSheetPdfButton.IsVisible && window.OpenSheetPdfButton.IsEnabled);
        Assert.Equal(gatekeeper && !sheet, window.DetailTypePanel.IsVisible);
        CheckMenu(window, gatekeeper ? "approver" : "engineer");
    }

    private void Say(string line) => _said.Add(line);

    private static object? Value(object? row, string property) => row?.GetType().GetProperty(property)?.GetValue(row);

    /// <summary>The thumbnails built now: a recycled row that is out of view is not one of them.</summary>
    private static List<ThumbnailTile> Shown(StandardDetailsWindow window)
        => StandardDetailsLiveRenderTests.Descendants<Button>(window.ThumbnailList).Where(x => x.IsVisible).Select(x => x.DataContext).OfType<ThumbnailTile>().ToList();

    private static StandardDetailsWindow Open()
    {
        var window = new StandardDetailsWindow
        {
            Left = -20000, Top = -20000, Width = 1600, Height = 1000,
            ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
        };
        window.Show();
        StandardDetailsLiveRenderTests.Pump(() => window.Browser.Rows.Count > 0 && window.ActivityMessageText.Text == "Ready.", TimeSpan.FromSeconds(60));
        return window;
    }

    private int _detailRows, _sheetRows;

    private void Walk(string name, Action<StandardDetailsWindow> steps)
    {
        if (!File.Exists(StandardDetailsLiveRenderTests.InstalledConfig)) return;
        Directory.CreateDirectory(_pictures);

        // The rows the window lists, read from the same store with the same calls (StandardDetailsWindow.Logic: the Details list is
        // LoadPaletteDetailsAsync("", isSheet: false), the Sheets list the same with isSheet and orderByViewGroup). Never typed in: the
        // catalogue moves (16 Dec 22:20, KOR-D-01388 retired, 631 rows became 630, and the Parts wait below took the Details list for Parts).
        var catalogue = new KorStandardsReadRepository(XDocument.Load(StandardDetailsLiveRenderTests.InstalledConfig).Descendants("connectionStrings").Elements("add")
            .First(x => (string?)x.Attribute("name") == "KorStandardsDb").Attribute("connectionString")!.Value);
        // sync-over-async OK: read on the xUnit worker thread before the STA window thread starts; no synchronization context here
        _detailRows = catalogue.LoadPaletteDetailsAsync("", isSheet: false).GetAwaiter().GetResult().Count;
        _sheetRows = catalogue.LoadPaletteDetailsAsync("", isSheet: true, orderByViewGroup: true).GetAwaiter().GetResult().Count;
        Assert.True(_detailRows > 0 && _sheetRows > 0, $"The catalogue lists {_detailRows} detail(s) and {_sheetRows} sheet(s).");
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
                var config = XDocument.Load(StandardDetailsLiveRenderTests.InstalledConfig);
                config.Descendants("appSettings").Elements("add").Single(x => (string?)x.Attribute("key") == AppConfigKeys.StandardDetailsBridgeRoot).SetAttributeValue("value", _bridge);
                AppServices.Initialize(StandardDetailsLiveRenderTests.BuildServices(config));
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
        try { if (Directory.Exists(_bridge)) Directory.Delete(_bridge, recursive: true); } catch (IOException) { /* the unanswered request is still watched for; the next run uses a fresh folder */ }
        File.WriteAllLines(Path.Combine(_pictures, $"walk-{name}.txt"), _said);
        Assert.True(ended, "The walk did not finish.");
        Assert.True(failure is null, $"The walk failed: {failure}");
    }

    // As StandardDetailsUiHostTests does it: the roles are read from the process's own settings, which are read-only.
    internal static string?[] SetRoles(string?[] members)
    {
        var keys = new[] { "Approvers", "Publishers", "Admins", "Contributors" }.Select(x => $"SecurityGroup.StandardDetails{x}.Members").ToArray();
        var settings = System.Configuration.ConfigurationManager.AppSettings;
        typeof(System.Collections.Specialized.NameObjectCollectionBase)
            .GetProperty("IsReadOnly", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(settings, false);
        var before = keys.Select(x => settings[x]).ToArray();
        for (var i = 0; i < keys.Length; i++) settings.Set(keys[i], (i < members.Length ? members[i] : null) ?? ""); // an empty list lets nobody in, as a missing one does
        return before;
    }
}
