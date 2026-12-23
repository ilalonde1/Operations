#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Kor.Operations.StandardDetails;

/// <summary>
/// The Details browser (Griffin review, row 10472, W2 item 0): search, discipline chips, type filter, the list, the thumbnails with
/// their size, and the ticks, as one control. The Standard Details window hosts it, and the composer's Find details hosts the
/// same control with the window's <see cref="Session"/>, so the ticks are one set in both. The host reads the catalogue
/// (<see cref="Reload"/>, which puts the rows in <see cref="Rows"/>), fills the slots around the list, and answers what the browser
/// raises (<see cref="ViewChanged"/>, <see cref="SuggestChange"/>); the browser keeps the filters, the Thumbnails or Individual choice, and
/// the thumbnails themselves.
/// The Details tab as large thumbnails (Griffin, 16 Dec: "look at dozens of them at a time") shows the same rows as the list and
/// selects in the list, so the host's pane follows it unchanged. WPF has no wrapping panel that builds only what is in view, so the
/// tiles are cut into rows and the rows are a plain virtualised list.
/// </summary>
public partial class DetailsBrowser : UserControl
{
    private const double TileGap = 10;          // the tile's own right and bottom margin, in the markup
    private const double TileScrollBar = 24;

    private DetailsBrowserSession _session = new();
    private bool _watching;
    private DetailThumbnails? _pictures;
    private List<ThumbnailTile> _tiles = new();
    private int _tilesAcross;
    private bool _compact; // MakeCompact: the composer's Find details
    private SearchAsYouType? _search;

    public DetailsBrowser()
    {
        InitializeComponent();
        DocumentsGrid.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(DocumentsGrid_ScrollChanged));
        DocumentsGrid.SizeChanged += DocumentsGrid_SizeChanged;
        Loaded += (_, _) =>
        {
            Watch(true);
            DocumentsGrid.LayoutUpdated -= DocumentsGrid_LayoutUpdated; // Loaded may come twice (a host that moves the browser)
            DocumentsGrid.LayoutUpdated += DocumentsGrid_LayoutUpdated;
        };
        Unloaded += (_, _) =>
        {
            Watch(false);
            DocumentsGrid.LayoutUpdated -= DocumentsGrid_LayoutUpdated;
        };
    }

    // ---- what the host fills: the slots around the list ----

    /// <summary>Right of the filters (the window: the count of what is listed).</summary>
    public object? ToolbarRight { get => ToolbarRightSlot.Content; set => ToolbarRightSlot.Content = Detached(value); }

    /// <summary>Left above the list (the window: Sheets, Details, Parts).</summary>
    public object? Tabs { get => TabsSlot.Content; set => TabsSlot.Content = Detached(value); }

    /// <summary>Right above the list (the window: Open list as PDF, Sheet groups).</summary>
    public object? ListActions { get => ListActionsSlot.Content; set => ListActionsSlot.Content = Detached(value); }

    /// <summary>Over the list, for what an empty list says.</summary>
    public object? ListOverlay { get => ListOverlaySlot.Content; set => ListOverlaySlot.Content = Detached(value); }

    /// <summary>Under the list (the window: the bar of picks and Make PDF).</summary>
    public object? ListFooter { get => ListFooterSlot.Content; set => ListFooterSlot.Content = Detached(value); }

    /// <summary>Right of the list (the window: the selected detail's pane).</summary>
    public object? Side { get => SideSlot.Content; set => SideSlot.Content = Detached(value); }

    /// <summary>Right of the Thumbnails / Individual switch, over the right pane (the window: Back to the sheet).</summary>
    public object? PaneBarRight { get => PaneBarSlot.Content; set => PaneBarSlot.Content = Detached(value); }

    /// <summary>Over the list, inside its box (the window, on Sheets: + Create New Sheet).</summary>
    public object? ListTop { get => ListTopSlot.Content; set => ListTopSlot.Content = Detached(value); }

    // A host writes its parts in its own markup, in a panel of its own (named parts cannot be written inside this control: MC3093),
    // and hands them over: each leaves that panel for its slot.
    private static object? Detached(object? part)
    {
        if (part is UIElement element && LogicalTreeHelper.GetParent(element) is Panel holder) holder.Children.Remove(element);
        return part;
    }

    /// <summary>What a tick says under the pointer: on a thumbnail in every host, and on a list row in a compact one (the composer: a tick
    /// puts the detail on the sheet, not in a PDF). Set before <see cref="MakeCompact"/> and before the browser is shown. Public: the
    /// thumbnail's markup binds to it, and WPF binds to public properties only (as internal, no thumbnail's tick had a tooltip).</summary>
    public string CompactTickTip { get; set; } = "Tick to add it to your PDF";

    /// <summary>What the line under a row's status says under the pointer. The window's list shows the day the drawing was captured there;
    /// a compact host (the composer) shows the sheet the detail is on now, and <see cref="MakeCompact"/> changes the words to say so.
    /// Public for the same reason as <see cref="CompactTickTip"/>.</summary>
    public string DayTip { get; set; } = "The day this drawing was last captured from Revit. Publishing captures it again, changed or not.";

    /// <summary>For a host with little room (row 10472, W3: the composer's Find details, under its job set): no outer margins, a narrower
    /// search box, and List / Thumbnails in the filters' row instead of a row of its own. The same controls, only laid out tighter. Call
    /// once, before the browser is shown, and only where the host fills neither <see cref="Tabs"/> nor <see cref="ListActions"/>.</summary>
    internal void MakeCompact()
    {
        DayTip = "The sheet this detail is on now in the authoring model."; // the composer's CURRENT SHEET column, not a capture day
        ToolbarGrid.Margin = new Thickness(0, 0, 0, 4);
        ContentGrid.Margin = new Thickness(0, 2, 0, 0);
        SearchFrame.Width = 200;
        SearchFrame.Height = 34; // as tall as a chip: the filters' rows no taller than they must be
        SearchBox.Width = 140;
        SearchHint.Text = "Number or title"; // the whole hint, in the narrower box
        KindFilterCombo.Width = 140; // the filters in two rows, not three, at the composer's least width
        DocumentsGrid.Margin = new Thickness(2, 2, 2, 2);
        // The filters' one row (cut off where it is too narrow, as the main window has it) becomes rows that wrap, in the room there is.
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var part in ToolbarRow.Children.Cast<UIElement>().ToList())
        {
            ToolbarRow.Children.Remove(part);
            wrap.Children.Add(part);
        }

        if (LogicalTreeHelper.GetParent(ViewSwitchPanel) is Panel row) row.Children.Remove(ViewSwitchPanel);
        ViewSwitchPanel.Margin = new Thickness(0, 2, 0, 2);
        wrap.Children.Add(ViewSwitchPanel);
        ToolbarGrid.Children.Remove(ToolbarRow);
        ToolbarGrid.Children.Add(wrap);
        ToolbarGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star); // a WrapPanel in an Auto column never wraps
        ToolbarGrid.ColumnDefinitions[1].Width = GridLength.Auto;
        ListHeaderRow.Visibility = Visibility.Collapsed;
        _compact = true;
        // No pane of its own here: the switch is List and Thumbnails, as it was (review 6153).
        IndividualSwitch.Content = "List";
        IndividualSwitch.ToolTip = "One line for each detail";
        // Rows as tall as their words (a one-line title 34 px, not the Details tab's 48): more of the list in the room there is.
        var rows = new Style(typeof(DataGridRow), DocumentsGrid.RowStyle);
        rows.Setters.Add(new Setter(MinHeightProperty, 34.0));
        DocumentsGrid.RowStyle = rows;
        // The tick's cell: the Details tab's 14 px above and below the box made every row 48 px tall; here 6 (a row of one line is 34 px).
        var tick = new FrameworkElementFactory(typeof(Border));
        tick.SetValue(Border.BackgroundProperty, System.Windows.Media.Brushes.Transparent);
        tick.SetValue(Border.PaddingProperty, new Thickness(10, 6, 4, 6));
        tick.SetValue(CursorProperty, Cursors.Hand);
        tick.SetValue(ToolTipProperty, CompactTickTip);
        tick.AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(Tick_MouseDown));
        var box = new FrameworkElementFactory(typeof(CheckBox));
        box.SetValue(StyleProperty, FindResource("TickBox"));
        box.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new System.Windows.Data.Binding(nameof(DocumentRow.IsPicked)) { Mode = System.Windows.Data.BindingMode.TwoWay });
        // Its name for a screen reader, as the window's own tick has it in the markup ("Pick KOR-D-01234").
        box.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty, new System.Windows.Data.Binding(nameof(DocumentRow.DetailNumber)) { StringFormat = "Pick {0}" });
        tick.AppendChild(box);
        ListPickColumn.CellTemplate = new DataTemplate { VisualTree = tick };

        // The title has the room the discipline had: wrapped onto a second line a row is half as tall again. The chips say the discipline.
        ListGroupColumn.Visibility = Visibility.Collapsed;
        ListIdColumn.Width = 98; // KOR-D-01234 and its margins, no wider
        ListIdColumn.MinWidth = 98; // and no narrower: with every group closed the grid squeezes each column to its least (row 10472 W4 cold look)
    }

    // ---- state ----

    /// <summary>The ticks and the saved view, shared by every browser of one window. A second host is handed the first one's.</summary>
    internal DetailsBrowserSession Session
    {
        get => _session;
        set
        {
            if (ReferenceEquals(value, _session)) return;
            var watching = _watching;
            Watch(false);
            _session = value ?? throw new ArgumentNullException(nameof(value));
            if (watching) Watch(true);
        }
    }

    internal StandardDetailsView View => _session.View;

    /// <summary>The rows shown, as the host read them: each detail once.</summary>
    internal List<DocumentRow> Rows
    {
        get => _rows;
        set { _rows = value; _listed = null; }
    }

    private List<DocumentRow> _rows = new();
    private List<DocumentRow>? _listed;

    /// <summary>Every line of the list: <see cref="Rows"/>, and where the list is in subgroups (<see cref="ShowSections"/>) a detail once in
    /// each group it is in (row 10472 W4).</summary>
    internal IReadOnlyList<DocumentRow> ListedRows => _listed ?? _rows;

    /// <summary>The chip chosen; null = All.</summary>
    internal string? Discipline { get; set; }

    /// <summary>The type chosen; null = All types.</summary>
    internal string? Kind { get; set; }

    /// <summary>False until the host has loaded: a chip's or a switch's Checked fires while the markup is read, and must do nothing then.
    /// A host also sets it false while it sets the filters itself.</summary>
    internal bool IsReady { get; set; }

    /// <summary>False where the host lists what has no thumbnails (the window's Sheets and Parts): the Thumbnails / Individual switch goes.</summary>
    internal bool ThumbnailsAllowed { get; set; } = true;

    internal bool ShowsThumbnails => _showsThumbnails && ThumbnailsAllowed;

    /// <summary>Reads the list again with the filters as they are now; the host's own read (a chip, the type, a search).</summary>
    internal Func<Task> Reload { get; set; } = () => Task.CompletedTask;

    /// <summary>A detail's stored drawing by its number, for the thumbnails; none = no thumbnails.</summary>
    internal Func<string, Task<byte[]?>>? LoadArt { get; set; }

    /// <summary>Thumbnails or Individual was chosen: the host lays out its columns before the list is shown again.</summary>
    internal event Action? ViewChanged;

    /// <summary>A detail's right-click, Suggest a change: the row, or null when it was not a detail's.</summary>
    internal event Action<DocumentRow?>? SuggestChange;

    // ---- the filters ----

    // Filters as you type (8 Dec walk: it filtered only on Enter, with no hint). Created on first use: the dispatcher is
    // the control's, and the first keystroke always comes after it is built.
    internal SearchAsYouType Search => _search ??= new SearchAsYouType(SearchAsYouType.DefaultDelay, () => SearchBox.Text ?? string.Empty, () => Reload(), Dispatcher);

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsReady) Search.TextChanged();
    }

    private async void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await Search.NowAsync();
    }

    private async void DisciplineChip_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsReady || sender is not RadioButton rb) return;
        var label = rb.Content as string;
        Discipline = string.Equals(label, "All", StringComparison.OrdinalIgnoreCase) ? null : label;
        await Reload(); // the person filters the whole list again
    }

    private async void KindFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsReady) return;
        Kind = SelectedKindValue(KindFilterCombo);
        await Reload();
    }

    private static string? SelectedKindValue(ComboBox combo)
    {
        if (combo.SelectedItem is not ComboBoxItem item || item.Tag is not string value)
        {
            return null;
        }

        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    // ---- the ticks ----

    // Handled before the row or the thumbnail sees it: a grid cell selects its row on any press that reaches it.
    private void Tick_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var at = (sender as FrameworkElement)?.DataContext;
        if ((at is ThumbnailTile tile ? tile.Row : at) is DocumentRow row) row.IsPicked = !row.IsPicked;
    }

    /// <summary>While shown, this browser's boxes follow the ticks made anywhere in its session (another browser, Clear, a sheet group).</summary>
    private void Watch(bool on)
    {
        if (on == _watching) return;
        _watching = on;
        if (on)
        {
            _session.Picks.Changed += PicksChanged;
            PicksChanged(null); // what changed while this one was not shown
        }
        else _session.Picks.Changed -= PicksChanged;
    }

    private void PicksChanged(string? number)
    {
        foreach (var row in ListedRows.Where(x => number is null || string.Equals(x.DetailNumber, number, StringComparison.OrdinalIgnoreCase))) row.PickChanged();
        foreach (var box in _groupTicks) ShowGroupTick(box);
    }

    private void SuggestChange_Click(object sender, RoutedEventArgs e)
        => SuggestChange?.Invoke((sender as FrameworkElement)?.DataContext switch
        {
            DocumentRow r => r,
            ThumbnailTile t => t.Row as DocumentRow,
            _ => null,
        });

    // ---- Thumbnails or Individual ----

    // Two decode sizes, so moving the slider does not read every drawing again at each step.
    private int ThumbnailPixels => View.TileWidth <= 240 ? 320 : 640;

    /// <summary>This person's last view (Thumbnails or Individual, and the size), read from their view file into the session. For the
    /// session's owner (the window), once: a second host handed that session calls <see cref="ShowSessionView"/> instead, so the
    /// view and sheet groups the window holds are never swapped for a fresh read.</summary>
    internal void RestoreView()
    {
        _session.View = StandardDetailsView.Load();
        ShowSessionView();
    }

    /// <summary>Sets the switch and the size to the session's view, as it is now. Before <see cref="IsReady"/>: nothing is saved.</summary>
    internal void ShowSessionView()
    {
        ThumbnailSizeSlider.Value = View.TileWidth;
        _showsThumbnails = View.Thumbnails;
        (View.Thumbnails ? ThumbnailsSwitch : IndividualSwitch).IsChecked = true;
    }

    // What the right pane shows now. The person's choice on the switch is also saved (View.Thumbnails); a detail shown on its own by a
    // double-click or a jump from a sheet is not their choice, and saves nothing.
    private bool _showsThumbnails = true;
    private bool _notChosen;

    private void ViewSwitch_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsReady) return;
        _showsThumbnails = ReferenceEquals(sender, ThumbnailsSwitch);
        if (!_notChosen)
        {
            View.Thumbnails = _showsThumbnails;
            View.Save();
        }

        ViewChanged?.Invoke();
        ApplyView();
    }

    private void ThumbnailSize_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsReady) return;
        var pixels = ThumbnailPixels;
        View.TileWidth = e.NewValue;
        View.Save();
        if (pixels != ThumbnailPixels) BuildTiles(); else LayTiles(always: false);
    }

    private void ThumbnailList_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) LayTiles(always: false);
    }

    private void Thumbnail_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ThumbnailTile tile }) return;
        if (IsSelected(tile)) return; // that detail is selected already (in whichever group the person chose it)
        DocumentsGrid.SelectedItem = tile.Row;
        DocumentsGrid.ScrollIntoView(tile.Row); // the list beside shows where it is
    }

    // A double-click on a drawing shows that one detail, with its pane (Open PDF, the zoom, Approve).
    private void Thumbnail_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Not a double right-click (the menu); not in a compact host, where a double-click places the detail (the composer's own handler).
        if (_compact || e.ChangedButton != MouseButton.Left || sender is not FrameworkElement { DataContext: ThumbnailTile tile }) return;
        // A tile is the detail once, and its row is the detail's line in its first group: a detail already chosen in another of its groups
        // stays chosen there (the selection does not jump to the first group), as a single click leaves it.
        if (!IsSelected(tile)) DocumentsGrid.SelectedItem = tile.Row;
        ShowIndividual();
    }

    // The list and the thumbnails are side by side: a row picked in the list is brought into view among the thumbnails.
    private void DocumentsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DocumentsGrid.SelectedItem is DocumentRow row && !_selectingQuietly)
        {
            ScrollToRow(row); // a row chosen (here, a tile, a jump or Back) is shown: its group open, and in view (nothing moves for a row clicked)
            _selectedWasInView = true;
        }
        else if (DocumentsGrid.SelectedItem is null) _selectedWasInView = false;
        ShowSelectedTile(scroll: !_selectingQuietly);
    }

    private bool _selectingQuietly;

    /// <summary>The row selected again after the list was read again by itself (the window's minute): its group is left as the person
    /// left it (closed stays closed) and nothing scrolls; the host puts the list back where it was (polish item 6).</summary>
    internal void SelectKeepingGroups(DocumentRow row)
    {
        _selectingQuietly = true;
        try { DocumentsGrid.SelectedItem = row; }
        finally { _selectingQuietly = false; }
        // Swapping the rows cleared the selection, and with it "was in view"; a quiet selection does not set it, and the host's putting the
        // list back makes no scroll where the list had not moved. So it is read once the host has put the list back (it waits for the layout
        // first: this runs after that), or a resize after the minute's read left the selected row out of view.
        Dispatcher.BeginInvoke(() =>
        {
            if (ReferenceEquals(DocumentsGrid.SelectedItem, row)) _selectedWasInView = SelectedRowInView();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    // Polish item 4: after a resize the selected row stays in view, if it was in view before it (one the person scrolled away from is
    // left where they put it). "In view" is kept up by selections and by scrolls that were not a resize's.
    private bool _selectedWasInView;

    private void DocumentsGrid_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ViewportHeightChange != 0 || e.ViewportWidthChange != 0 || e.ExtentHeightChange != 0) return; // a resize's or a re-read's, not a scroll
        _selectedWasInView = SelectedRowInView();
    }

    private void DocumentsGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) RefitColumns(); // a no-op where the grid shared the new width out itself
        if (!_selectedWasInView || DocumentsGrid.SelectedItem is not DocumentRow row) return;
        // After the new size is laid out (rows wrap again at a new width): only then is it known where the row is.
        Dispatcher.BeginInvoke(() =>
        {
            if (ReferenceEquals(DocumentsGrid.SelectedItem, row) && !SelectedRowInView()) DocumentsGrid.ScrollIntoView(row);
            _selectedWasInView = true;
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Whether the selected row is wholly within the list's box now.</summary>
    internal bool SelectedRowInView()
    {
        // The row as built, wherever it is: a grouped grid's own generator holds its groups, not their rows (row 10472 W4: it found none there).
        return DocumentsGrid.SelectedItem is DocumentRow item && RowInView(item);
    }

    /// <summary>One detail in the right pane (the host's pane), as the Individual switch shows it, without saving it as the person's choice:
    /// a double-click on a drawing or a detail opened from a sheet. The saved view stays as they chose it.</summary>
    internal void ShowIndividual()
    {
        _notChosen = true;
        try { IndividualSwitch.IsChecked = true; }
        finally { _notChosen = false; }
    }

    /// <summary>The person went back (Back to the sheet, another tab): the switch shows their saved choice again, not the one detail a jump
    /// from a sheet showed (polish item 7: Details stayed on Individual for the session though Thumbnails was saved). Saves nothing.</summary>
    internal void ReturnToSavedView()
    {
        if (ThumbnailsSwitch.IsChecked == View.Thumbnails) return;
        _notChosen = true;
        try { (View.Thumbnails ? ThumbnailsSwitch : IndividualSwitch).IsChecked = true; }
        finally { _notChosen = false; }
    }

    /// <summary>The thumbnails or the host's pane on the right, whichever is chosen. The list stays on the left either way (Griffin
    /// 2.2); where there are no thumbnails (the window's Sheets and Parts) the switch goes and the host's pane takes its place.</summary>
    internal void ApplyView()
    {
        PaneBar.Visibility = ThumbnailsAllowed ? Visibility.Visible : Visibility.Collapsed;
        ThumbnailSizeSlider.Visibility = ShowsThumbnails ? Visibility.Visible : Visibility.Collapsed;
        ThumbnailsPane.Visibility = ShowsThumbnails ? Visibility.Visible : Visibility.Collapsed;
        SideSlot.Visibility = ShowsThumbnails ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetRow(SideSlot, ThumbnailsAllowed ? 1 : 0);
        Grid.SetRowSpan(SideSlot, ThumbnailsAllowed ? 1 : 2);
        if (_compact)
        {
            // A compact host (the composer) has no pane of its own: the thumbnails take the list's place, as before row 10472 W2 item 3.
            CatalogListColumn.MinWidth = 0;
            CatalogListColumn.Width = new GridLength(ShowsThumbnails ? 0 : 1, GridUnitType.Star);
            DetailPaneColumn.MinWidth = 0;
            DetailPaneColumn.Width = new GridLength(ShowsThumbnails ? 1 : 0, GridUnitType.Star);
            PaneDivider.Visibility = Visibility.Collapsed;
            PaneBar.Visibility = Visibility.Collapsed; // its switch went to the filters' row (MakeCompact)
            ThumbnailsPane.Margin = new Thickness(0);
        }
        BuildTiles();
    }

    /// <summary>The drawings may have changed (a publish captures them again): read them again when next shown.</summary>
    internal void ForgetPictures() => _pictures?.Clear();

    /// <summary>Only the pictures that could not be read, asked for again (the window's minute). The tiles are built again so each asks
    /// for its picture; the pane stays where the person had scrolled it (it went back to its top, or to the selected one, each minute
    /// while a picture stayed unread).</summary>
    internal void ForgetUnreadPictures()
    {
        if ((_pictures?.ForgetUnread() ?? 0) == 0) return;
        var place = Descendant<ScrollViewer>(ThumbnailList)?.VerticalOffset;
        BuildTiles(keepPlace: true);
        if (place is not { } offset || !ShowsThumbnails) return;
        ThumbnailList.UpdateLayout(); // the new rows laid out: only then can the pane be put back
        Descendant<ScrollViewer>(ThumbnailList)?.ScrollToVerticalOffset(offset);
    }

    internal void BuildTiles(bool keepPlace = false)
    {
        if (!ShowsThumbnails || LoadArt is not { } loadArt)
        {
            _tiles = new();
            ThumbnailList.ItemsSource = null;
            return;
        }

        _pictures ??= new DetailThumbnails(loadArt);
        _tiles = Rows.Select(x => new ThumbnailTile(x, x.DetailNumber, x.Title, _pictures, () => ThumbnailPixels)).ToList();
        LayTiles(always: true, showSelected: !keepPlace);
    }

    private void LayTiles(bool always, bool showSelected = true)
    {
        if (!ShowsThumbnails) return;
        if (ThumbnailList.ActualWidth <= 0) return;
        var across = TilesAcross(ThumbnailList.ActualWidth, View.TileWidth);
        // The markup takes a tile's width and its drawing's height from here: the row is filled, so a tile is a little wider than asked.
        var width = Math.Max(View.TileWidth * 0.5, Math.Floor((ThumbnailList.ActualWidth - TileScrollBar) / across) - TileGap);
        ThumbnailList.Tag = new Size(width, Math.Round(width * 0.7));
        if (!always && across == _tilesAcross) return;
        _tilesAcross = across;
        ThumbnailList.ItemsSource = _tiles.Chunk(across).ToList();
        ShowSelectedTile(scroll: showSelected);
    }

    internal static int TilesAcross(double listWidth, double tileWidth)
        => Math.Max(1, (int)((listWidth - TileScrollBar) / (tileWidth + TileGap)));

    private void ShowSelectedTile(bool scroll)
    {
        foreach (var tile in _tiles.Where(x => x.IsSelected != IsSelected(x))) tile.IsSelected = !tile.IsSelected;
        if (scroll && ThumbnailList.ItemsSource is List<ThumbnailTile[]> rows && rows.FirstOrDefault(x => x.Any(t => t.IsSelected)) is { } row)
            ThumbnailList.ScrollIntoView(row);
    }

    // A tile is the detail, once; it is selected when that detail is, in whichever group of the list it was chosen.
    private bool IsSelected(ThumbnailTile tile)
        => ReferenceEquals(tile.Row, DocumentsGrid.SelectedItem)
           || (DocumentsGrid.SelectedItem is DocumentRow { Subgroup: not null } chosen && string.Equals(chosen.DetailNumber, tile.Number, StringComparison.Ordinal));

    /// <summary>Brings a row into view in the list, and in the thumbnails when they are shown. Nothing moves when the list shows it already.</summary>
    internal void ScrollToRow(DocumentRow row)
    {
        OpenGroupOf(row); // a row in a closed group is not shown
        DocumentsGrid.UpdateLayout();
        if (!RowInView(row))
        {
            DocumentsGrid.ScrollIntoView(row);
            // Row 10472 W4: in a list of groups the grid's ScrollIntoView reaches a row in a group just opened only over a few layout passes
            // (seen in the walks: a detail opened from a sheet was not shown); it is asked again until the row is built, then shown whole.
            if (BuiltRow(row) is { } built) built.BringIntoView(); else _ = BringIntoViewSoonAsync(row);
        }

        ShowSelectedTile(scroll: true);
    }

    private int _scrollGeneration;

    private async System.Threading.Tasks.Task BringIntoViewSoonAsync(DocumentRow row)
    {
        var mine = ++_scrollGeneration; // a later ScrollToRow takes over
        for (var i = 0; i < 40 && mine == _scrollGeneration; i++)
        {
            await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            if (mine != _scrollGeneration) return;
            DocumentsGrid.ScrollIntoView(row);
            if (BuiltRow(row) is { } built)
            {
                built.BringIntoView();
                return;
            }
        }
    }

    /// <summary>Whether a row is built and wholly within the list's box now, under the column headings.</summary>
    private bool RowInView(DocumentRow row)
    {
        if (BuiltRow(row) is not { } line) return false;
        var top = line.TranslatePoint(new Point(0, 0), DocumentsGrid).Y;
        var headings = Descendant<System.Windows.Controls.Primitives.DataGridColumnHeadersPresenter>(DocumentsGrid) is { IsVisible: true } presenter
            ? presenter.TranslatePoint(new Point(0, presenter.ActualHeight), DocumentsGrid).Y : 0;
        return WhollyInView(top, line.ActualHeight, headings, DocumentsGrid.ActualHeight);
    }

    /// <summary>A row is in view when all of it is between the foot of the column headings and the foot of the list: the headings are
    /// drawn over the top of the list's box, so a row that starts under them is partly hidden (it counted as in view, and a resize did
    /// not bring it back). Distances are from the top of the list's box.</summary>
    internal static bool WhollyInView(double rowTop, double rowHeight, double headingsFoot, double listHeight)
        => rowTop >= headingsFoot - 0.5 && rowTop + rowHeight <= listHeight + 0.5;

    // The row's line where the grid has built it (a grouped grid's own generator holds the groups, not their rows).
    private DataGridRow? BuiltRow(DocumentRow row)
    {
        var pending = new Stack<System.Windows.DependencyObject>();
        pending.Push(DocumentsGrid);
        while (pending.Count > 0)
        {
            var at = pending.Pop();
            if (at is DataGridRow line && ReferenceEquals(line.Item, row)) return line.IsVisible ? line : null;
            for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(at); i++) pending.Push(System.Windows.Media.VisualTreeHelper.GetChild(at, i));
        }

        return null;
    }

    private static T? Descendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T found) return found;
            if (Descendant<T>(child) is { } deeper) return deeper;
        }

        return null;
    }

}

/// <summary>A group's header: its name and count, a click opens or closes it.</summary>
public sealed class GroupToggle : System.Windows.Controls.Primitives.ToggleButton
{
}

/// <summary>The list's groups (the Sheets tab's collections; row 10472 W2 item 1, Griffin 1.1 and 1.3): each opens and closes, closed
/// at first, and stays as the person left it while the list is read again (kept by the group's name); a search opens what it found
/// once, and when it is cleared the groups are as they were before it; its box ticks or unticks every row of it and shows whether
/// all, some or none are ticked; Open PDF is raised for the host. The header is laid out in the rows' own columns.</summary>
public partial class DetailsBrowser
{
    private readonly HashSet<string> _openGroups = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<GroupToggle> _groupToggles = new();
    private readonly HashSet<CheckBox> _groupTicks = new();

    /// <summary>One tab's search (or type) while it is on: the groups open before it, the groups it opened, and those the person opened or
    /// closed by hand during it (or opened by selecting a row in them) - kept when it is cleared (polish item 6, the person's latest
    /// choice wins). Kept per tab: one set of open groups serves both tabs' lists, and one search state for both let a search cleared on
    /// Sheets close the groups a type had opened on Details.</summary>
    private sealed class SearchGroups
    {
        internal SearchGroups(IEnumerable<string> openBefore) => OpenBefore = new HashSet<string>(openBefore, StringComparer.OrdinalIgnoreCase);

        internal HashSet<string> OpenBefore { get; }
        internal HashSet<string> Found { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, bool> Chosen { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly Dictionary<string, SearchGroups> _searches = new(StringComparer.Ordinal);
    private string _tab = ""; // the tab whose list is shown: the one OpenForFilters was last called for
    private bool _showingOpen;

    /// <summary>Each group shows an Open PDF (the window: on the Sheets tab, a collection's whole set).</summary>
    internal bool GroupPdfShown { get; set; }

    /// <summary>A group's Open PDF: its name, and the button (the host shows its progress on it).</summary>
    internal event Action<string, Button>? GroupPdf;

    /// <summary>The groups open now, by name.</summary>
    internal IReadOnlyCollection<string> OpenGroups => _openGroups;

    // A subgroup is kept open or closed by its discipline and name (Slabs under Concrete is not Slabs under General).
    private static string GroupName(object? group) => (group as CollectionViewGroup)?.Name switch
    {
        ListSubgroup subgroup => subgroup.Key,
        var name => name?.ToString() ?? "",
    };

    private static IEnumerable<DocumentRow> GroupRows(object? group) => (group as CollectionViewGroup)?.Items.OfType<DocumentRow>() ?? Enumerable.Empty<DocumentRow>();

    /// <summary>The groups that hold rows: the collections on Sheets, the subject groups on Details. Both lists have one level of groups
    /// today (a discipline is a heading drawn over its first group, not a group of groups); a view of groups in groups would be walked
    /// down to the ones that hold the rows.</summary>
    private static IEnumerable<CollectionViewGroup> Leaves(IEnumerable<object> groups)
        => groups.OfType<CollectionViewGroup>().SelectMany(g => g.IsBottomLevel ? new[] { g } : Leaves(g.Items));

    private void ShowOpen(GroupToggle toggle)
    {
        _showingOpen = true; // set from the kept state, not a click
        try { toggle.IsChecked = _openGroups.Contains(GroupName(toggle.DataContext)); }
        finally { _showingOpen = false; }
    }

    private void GroupToggle_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not GroupToggle toggle) return;
        _groupToggles.Add(toggle);
        ShowOpen(toggle);
    }

    // A recycled group header may be given another group without being loaded again (review 6092): it shows that group's state.
    private void GroupToggle_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is GroupToggle toggle && _groupToggles.Contains(toggle)) ShowOpen(toggle);
    }

    private void GroupToggle_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is GroupToggle toggle) _groupToggles.Remove(toggle);
    }

    private void GroupToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is not GroupToggle toggle) return;
        var name = GroupName(toggle.DataContext);
        if (toggle.IsChecked == true) _openGroups.Add(name); else _openGroups.Remove(name);
        if (!_showingOpen && _searches.TryGetValue(_tab, out var search)) search.Chosen[name] = toggle.IsChecked == true;
        if (toggle.IsChecked == true) RefitColumns(); // its rows may be the first the grid can measure; a no-op where the columns fit (row 10472 W4)
    }

    private void ShowOpenGroups()
    {
        foreach (var toggle in _groupToggles) ShowOpen(toggle);
    }

    /// <summary>A search on the tab shown: every group it found is opened, once (what it found is shown, not only counted under closed
    /// headers). A group the person closes during the search stays closed while the list is read again; the groups open before the search
    /// come back with <see cref="EndSearchGroups"/>.</summary>
    internal void OpenAllGroups()
    {
        if (DocumentsGrid.ItemsSource is not System.ComponentModel.ICollectionView { Groups: { } groups }) return;
        if (!_searches.TryGetValue(_tab, out var search)) _searches[_tab] = search = new SearchGroups(_openGroups);
        foreach (var name in Leaves(groups).Select(GroupName))
        {
            search.Found.Add(name);
            _openGroups.Add(name);
        }

        ShowOpenGroups();
    }

    /// <summary>The search on the tab shown was cleared: its groups as they were before it, with what the person opened or closed during it
    /// kept. Only the groups that search found or the person chose during it are put back: the other tab's groups, which its own search or
    /// type may still hold open, stay as they are.</summary>
    internal void EndSearchGroups()
    {
        if (!_searches.Remove(_tab, out var search)) return;
        var after = AfterSearch(search.OpenBefore, search.Chosen);
        foreach (var name in search.Found.Concat(search.Chosen.Keys).ToList())
            if (after.Contains(name)) _openGroups.Add(name); else _openGroups.Remove(name);
        ShowOpenGroups();
    }

    /// <summary>The groups open after a search is cleared: those open before it, then each the person opened or closed during it, as
    /// they left it (the latest choice wins).</summary>
    internal static HashSet<string> AfterSearch(IEnumerable<string> openBefore, IReadOnlyDictionary<string, bool> chosenDuring)
    {
        var open = new HashSet<string>(openBefore, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, isOpen) in chosenDuring)
            if (isOpen) open.Add(name); else open.Remove(name);
        return open;
    }

    /// <summary>Opens the group a row is in, so selecting or scrolling to it shows it.</summary>
    internal void OpenGroupOf(DocumentRow row)
    {
        if (DocumentsGrid.ItemsSource is not System.ComponentModel.ICollectionView { Groups: { } groups }) return;
        var group = Leaves(groups).FirstOrDefault(g => GroupRows(g).Contains(row));
        if (group is null) return;
        _openGroups.Add(GroupName(group));
        if (_searches.TryGetValue(_tab, out var search)) search.Chosen[GroupName(group)] = true; // the row the person chose stays shown after the search
        ShowOpenGroups();
    }

    private void GroupTick_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox box) return;
        _groupTicks.Add(box);
        ShowGroupTick(box);
    }

    private void GroupTick_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is CheckBox box && _groupTicks.Contains(box)) ShowGroupTick(box);
    }

    private void GroupTick_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox box) _groupTicks.Remove(box);
    }

    // All ticked -> untick them all; otherwise tick the rest, in the list's order.
    private void GroupTick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox box) return;
        var rows = GroupRows(box.DataContext).Where(x => x.Picks is not null).ToList();
        var on = !rows.All(x => x.IsPicked);
        foreach (var row in rows.Where(x => x.IsPicked != on)) row.IsPicked = on;
        ShowGroupTick(box);
    }

    /// <summary>Ticked when every row of the group is, empty when none is, half when some are; gone where rows cannot be ticked.</summary>
    internal static bool? GroupTickState(IReadOnlyCollection<bool> picked)
        => picked.Count == 0 || picked.All(x => !x) ? false : picked.All(x => x) ? true : null;

    private static void ShowGroupTick(CheckBox box)
    {
        var rows = GroupRows(box.DataContext).Where(x => x.Picks is not null).ToList();
        box.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        box.IsChecked = GroupTickState(rows.Select(x => x.IsPicked).ToList());
    }

    private void GroupPdf_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button button) button.Visibility = GroupPdfShown ? Visibility.Visible : Visibility.Collapsed;
    }

    private void GroupPdf_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: var group } button) GroupPdf?.Invoke(GroupName(group), button);
    }
}

/// <summary>Row 10472 W4 (Griffin 2.1): the Details list in subject groups under each discipline. A discipline is a heading; under it each
/// group (db 212) opens and closes, closed at first, kept open or closed as the person left it while the list is read again; a detail is
/// listed once in every group it is in, and one in no group under "Other details" last, so every detail of the read is in the list.
/// Both hosts (the window's Details tab, the composer's Find details) call <see cref="ShowSections"/> with the rows they read.</summary>
public partial class DetailsBrowser
{
    private readonly Dictionary<string, string> _filtersOpened = new(StringComparer.Ordinal);

    /// <summary>The order of the discipline headings: the chips' order, then any other.</summary>
    private static readonly string[] DisciplineOrder = { "Concrete", "Steel", "General", "Wood Frame" };

    /// <summary>Every line of the list in sections: by discipline (the chips' order), then each group in its order (db 212's SortOrder) and
    /// "Other details" last, each detail in the order read. A detail's first group lists the row read, each further group a copy of it
    /// (<see cref="DocumentRow.ListedIn"/>). Pure: the tests call it with rows and memberships of their own.</summary>
    internal static List<DocumentRow> Sectioned(IReadOnlyList<DocumentRow> rows, IReadOnlyList<DetailGroupMembership> groups)
    {
        var byNumber = groups.GroupBy(g => g.DetailNumber, StringComparer.OrdinalIgnoreCase)
                             .ToDictionary(g => g.Key, g => g.OrderBy(x => x.SortOrder).ThenBy(x => x.GroupName, StringComparer.Ordinal).ToList(), StringComparer.OrdinalIgnoreCase);
        List<DetailGroupMembership> GroupsOf(DocumentRow row) => byNumber.TryGetValue(row.DetailNumber, out var m) && m.Count > 0
            ? m : new List<DetailGroupMembership> { new(row.DetailNumber, ListSubgroup.Other, int.MaxValue) };
        var lines = new List<(int Discipline, string DisciplineName, int Group, string GroupName, int Read, DocumentRow Row)>();
        foreach (var discipline in rows.Select((row, i) => (row, i)).GroupBy(x => DisciplineOf(x.row), StringComparer.OrdinalIgnoreCase))
        {
            var order = Array.FindIndex(DisciplineOrder, d => string.Equals(d, discipline.Key, StringComparison.OrdinalIgnoreCase));
            var section = new ListSection(discipline.Key, discipline.Count());
            // The discipline's heading is drawn over its first group (one level of groups: the list's columns stay as wide as the list).
            var firstGroup = discipline.SelectMany(x => GroupsOf(x.row)).OrderBy(x => x.SortOrder).ThenBy(x => x.GroupName, StringComparer.Ordinal).First();
            foreach (var (row, i) in discipline)
            {
                var first = true;
                foreach (var group in GroupsOf(row))
                {
                    var heads = group.SortOrder == firstGroup.SortOrder && string.Equals(group.GroupName, firstGroup.GroupName, StringComparison.Ordinal);
                    var subgroup = new ListSubgroup(discipline.Key, group.GroupName, group.SortOrder) { SectionHeading = heads ? section.ToString() : null };
                    DocumentRow line;
                    if (first)
                    {
                        line = row;
                        line.Section = section;
                        line.Subgroup = subgroup;
                        first = false;
                    }
                    else line = row.ListedIn(section, subgroup);
                    lines.Add((order < 0 ? DisciplineOrder.Length : order, discipline.Key, group.SortOrder, group.GroupName, i, line));
                }
            }
        }

        return lines.OrderBy(x => x.Discipline).ThenBy(x => x.DisciplineName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(x => x.Group).ThenBy(x => x.GroupName, StringComparer.Ordinal).ThenBy(x => x.Read)
                    .Select(x => x.Row).ToList();
    }

    private static string DisciplineOf(DocumentRow row) => string.IsNullOrWhiteSpace(row.Discipline) ? "Ungrouped" : row.Discipline;

    /// <summary>Lists <see cref="Rows"/> in sections when the groups could be read (else as one plain list, as before 212), and opens every
    /// group once for a new search or type (what it found is shown, not counted under closed headings); with them cleared, the groups are
    /// as the person had them. <paramref name="filters"/> is what the host looked for as one text - the search, the type and the discipline
    /// chip (a chip changed during a search finds anew) - and "" for none.</summary>
    internal void ShowSections(IReadOnlyList<DetailGroupMembership>? groups, string filters)
    {
        if (groups is null || groups.Count == 0)
        {
            foreach (var row in _rows) { row.Section = null; row.Subgroup = null; }
            DocumentsGrid.ItemsSource = _rows;
            ApplyView();
            return;
        }

        _listed = Sectioned(_rows, groups);
        var view = new ListCollectionView(_listed);
        view.MoveCurrentToPosition(-1); // nothing chosen at first (the grid does not follow the current line either: DetailsBrowser.xaml)
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(DocumentRow.Subgroup)));
        DocumentsGrid.ItemsSource = view;
        OpenForFilters("details", filters);
        RefitColumns();
        ApplyView();
    }

    /// <summary>The list's columns fitted to its width again (row 10472 W4; both ways and the closed list: cleanup before V42, ledger rows
    /// 47 and 48). Two faults of the grid's own sharing-out of the width, one check for both:
    /// (1) a grid whose groups are all closed has built no row, and without a row it does not know how wide it is: it sets every column to
    /// its least (the title squeezed, the right of the list empty). While no row is built the title is given its width here, in pixels -
    /// the list's width less the other shown columns - and with no star column the grid shows the others at their own widths;
    /// (2) once a row is built the title is a star column again, and where the grid's sharing-out is stale - short of the list, or past it
    /// after the list was made narrower (the last column pushed out of the list) - the star set again makes it share the width out anew.
    /// A no-op where the columns already fill the headings' row. Asked for by the hosts where they read the list, and by the browser itself
    /// after any layout that leaves the columns off the list's width (DocumentsGrid_LayoutUpdated); it runs after the layout, once for many asks.
    /// Not covered: columns whose least widths together are wider than the list (the window drops DISCIPLINE before that).</summary>
    internal void RefitColumns()
    {
        if (_fitQueued) return;
        _fitQueued = true;
        Dispatcher.BeginInvoke(() =>
        {
            _fitQueued = false;
            FitColumns();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private bool _fitQueued;
    private (double Room, double Used)? _fitTried; // the widths the columns were last fitted at: the same widths are not tried twice
    private System.Windows.Controls.Primitives.DataGridColumnHeadersPresenter? _headings;

    private double HeadingsWidth()
        => (_headings ??= Descendant<System.Windows.Controls.Primitives.DataGridColumnHeadersPresenter>(DocumentsGrid))?.ActualWidth ?? 0;

    private double ColumnsWidth() => DocumentsGrid.Columns.Where(x => x.Visibility == Visibility.Visible).Sum(x => x.ActualWidth);

    /// <summary>After any layout: where the shown columns do not fill the headings' row, they are fitted again (<see cref="RefitColumns"/>).
    /// This is what sees a host change a column by itself (the composer shows its CURRENT SHEET column after a check; the window drops
    /// DISCIPLINE in a narrow list) and the list read again under another tab - none of them calls the browser. Cheap (a sum over the
    /// columns), and it asks once for the same widths: columns that cannot fill the row (least widths wider than the list) are left.
    /// Hooked while the browser is loaded only: the layout's own list of handlers would keep an unloaded browser alive.</summary>
    private void DocumentsGrid_LayoutUpdated(object? sender, EventArgs e)
    {
        if (_fitQueued || !DocumentsGrid.IsVisible) return;
        var room = HeadingsWidth();
        if (room <= 0) return;
        var used = ColumnsWidth();
        if (Math.Abs(used - room) <= 1 || (_fitTried is { } tried && tried.Room == room && tried.Used == used)) return;
        RefitColumns();
    }

    private void FitColumns()
    {
        var room = HeadingsWidth();
        if (room <= 0 || ListTitleColumn.Visibility != Visibility.Visible) return;
        var used = ColumnsWidth();
        _fitTried = (room, used);
        if (Descendant<DataGridRow>(DocumentsGrid) is null)
        {
            var others = DocumentsGrid.Columns.Where(x => x.Visibility == Visibility.Visible && !ReferenceEquals(x, ListTitleColumn))
                .Sum(x => x.Width.IsAbsolute ? Math.Max(x.Width.Value, x.MinWidth) : x.ActualWidth);
            var width = Math.Floor(room - others);
            if (width < ListTitleColumn.MinWidth)
            {
                // Not even the least widths fit: left to the grid, which squeezes every column to its least (as before this rule).
                if (!ListTitleColumn.Width.IsStar) ListTitleColumn.Width = new DataGridLength(1, DataGridLengthUnitType.Star);
                return;
            }

            if (!ListTitleColumn.Width.IsAbsolute || Math.Abs(ListTitleColumn.Width.Value - width) > 0.5) ListTitleColumn.Width = new DataGridLength(width);
            return;
        }

        if (ListTitleColumn.Width.IsStar && Math.Abs(used - room) <= 1) return;
        ListTitleColumn.Width = new DataGridLength(ListTitleColumn.MinWidth);
        ListTitleColumn.Width = new DataGridLength(1, DataGridLengthUnitType.Star);
    }

    /// <summary>A new search (or type) opens every group it found, once; the same one read again leaves the person's closing alone; cleared,
    /// the groups are as before it. Kept per tab (<paramref name="tab"/>): a search on one tab says nothing of the other's (the Sheets tab's
    /// rule before row 10472 W4), and clearing one tab's search puts back that tab's groups only. <paramref name="filters"/> is the host's
    /// search, type and chip as one text, "" for none. The tab named is the one shown from here on: a group opened or closed by hand
    /// during a search is kept for that tab's search.</summary>
    internal void OpenForFilters(string tab, string filters)
    {
        _tab = tab;
        if (_filtersOpened.TryGetValue(tab, out var was) ? was == filters : filters.Length == 0) return;
        if (filters.Length > 0) OpenAllGroups(); else EndSearchGroups();
        _filtersOpened[tab] = filters;
    }


    /// <summary>The line to select again after the list was read again: the same detail in the same group, else the same detail.</summary>
    internal DocumentRow? SameLine(DocumentRow was)
        => ListedRows.FirstOrDefault(x => string.Equals(x.DetailNumber, was.DetailNumber, StringComparison.OrdinalIgnoreCase) && Equals(x.Subgroup, was.Subgroup))
           ?? ListedRows.FirstOrDefault(x => string.Equals(x.DetailNumber, was.DetailNumber, StringComparison.OrdinalIgnoreCase));
}
