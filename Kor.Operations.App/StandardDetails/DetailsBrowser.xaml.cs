#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Kor.Operations.StandardDetails;

/// <summary>
/// The Details browser (Griffin review, row 10472, W2 item 0): search, discipline chips, type filter, the list, the thumbnails with
/// their size, and the ticks, as one control. The Standard Details window hosts it; the composer's Find details is meant to host the
/// same control with the window's <see cref="Session"/>, so the ticks are one set in both. The host reads the catalogue
/// (<see cref="Reload"/>, which puts the rows in <see cref="Rows"/>), fills the slots around the list, and answers what the browser
/// raises (<see cref="ViewChanged"/>, <see cref="SuggestChange"/>); the browser keeps the filters, the List or Thumbnails choice, and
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
    private SearchAsYouType? _search;

    public DetailsBrowser()
    {
        InitializeComponent();
        Loaded += (_, _) => Watch(true);
        Unloaded += (_, _) => Watch(false);
    }

    // ---- what the host fills: the slots around the list ----

    /// <summary>Right of the filters (the window: the count of what is listed).</summary>
    public object? ToolbarRight { get => ToolbarRightSlot.Content; set => ToolbarRightSlot.Content = Detached(value); }

    /// <summary>Left above the list, before List / Thumbnails (the window: Sheets, Details, Parts).</summary>
    public object? Tabs { get => TabsSlot.Content; set => TabsSlot.Content = Detached(value); }

    /// <summary>Right above the list (the window: Open list as PDF, Sheet groups).</summary>
    public object? ListActions { get => ListActionsSlot.Content; set => ListActionsSlot.Content = Detached(value); }

    /// <summary>Over the list, for what an empty list says.</summary>
    public object? ListOverlay { get => ListOverlaySlot.Content; set => ListOverlaySlot.Content = Detached(value); }

    /// <summary>Under the list (the window: the bar of picks and Make PDF).</summary>
    public object? ListFooter { get => ListFooterSlot.Content; set => ListFooterSlot.Content = Detached(value); }

    /// <summary>Right of the list (the window: the selected detail's pane).</summary>
    public object? Side { get => SideSlot.Content; set => SideSlot.Content = Detached(value); }

    // A host writes its parts in its own markup, in a panel of its own (named parts cannot be written inside this control: MC3093),
    // and hands them over: each leaves that panel for its slot.
    private static object? Detached(object? part)
    {
        if (part is UIElement element && LogicalTreeHelper.GetParent(element) is Panel holder) holder.Children.Remove(element);
        return part;
    }

    /// <summary>For a host with little room (row 10472, W3: the composer's Find details, under its job set): no outer margins, a narrower
    /// search box, and List / Thumbnails in the filters' row instead of a row of its own. The same controls, only laid out tighter. Call
    /// once, before the browser is shown, and only where the host fills neither <see cref="Tabs"/> nor <see cref="ListActions"/>.</summary>
    /// <summary>What the tick says in a compact host (the composer: a tick puts the detail on the sheet, not in a PDF).</summary>
    internal string CompactTickTip { get; set; } = "Tick to add it to your PDF";

    internal void MakeCompact()
    {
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
        tick.AppendChild(box);
        ListPickColumn.CellTemplate = new DataTemplate { VisualTree = tick };

        // The title has the room the discipline had: wrapped onto a second line a row is half as tall again. The chips say the discipline.
        ListGroupColumn.Visibility = Visibility.Collapsed;
        ListIdColumn.Width = 98; // KOR-D-01234 and its margins, no wider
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

    /// <summary>The rows shown, as the host read them.</summary>
    internal List<DocumentRow> Rows { get; set; } = new();

    /// <summary>The chip chosen; null = All.</summary>
    internal string? Discipline { get; set; }

    /// <summary>The type chosen; null = All types.</summary>
    internal string? Kind { get; set; }

    /// <summary>False until the host has loaded: a chip's or a switch's Checked fires while the markup is read, and must do nothing then.
    /// A host also sets it false while it sets the filters itself.</summary>
    internal bool IsReady { get; set; }

    /// <summary>False where the host lists what has no thumbnails (the window's Sheets and Parts): the List / Thumbnails switch goes.</summary>
    internal bool ThumbnailsAllowed { get; set; } = true;

    internal bool ShowsThumbnails => View.Thumbnails && ThumbnailsAllowed;

    /// <summary>Reads the list again with the filters as they are now; the host's own read (a chip, the type, a search).</summary>
    internal Func<Task> Reload { get; set; } = () => Task.CompletedTask;

    /// <summary>A detail's stored drawing by its number, for the thumbnails; none = no thumbnails.</summary>
    internal Func<string, Task<byte[]?>>? LoadArt { get; set; }

    /// <summary>List or Thumbnails was chosen: the host lays out its columns before the list is shown again.</summary>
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
        foreach (var row in Rows.Where(x => number is null || string.Equals(x.DetailNumber, number, StringComparison.OrdinalIgnoreCase))) row.PickChanged();
    }

    private void SuggestChange_Click(object sender, RoutedEventArgs e)
        => SuggestChange?.Invoke((sender as FrameworkElement)?.DataContext switch
        {
            DocumentRow r => r,
            ThumbnailTile t => t.Row as DocumentRow,
            _ => null,
        });

    // ---- List or Thumbnails ----

    // Two decode sizes, so moving the slider does not read every drawing again at each step.
    private int ThumbnailPixels => View.TileWidth <= 240 ? 320 : 640;

    /// <summary>This person's last view (List or Thumbnails, and the size), read from their view file into the session. For the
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
        (View.Thumbnails ? ThumbnailsSwitch : ListSwitch).IsChecked = true;
    }

    private void ViewSwitch_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsReady) return;
        View.Thumbnails = ReferenceEquals(sender, ThumbnailsSwitch);
        View.Save();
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
        if (sender is FrameworkElement { DataContext: ThumbnailTile tile }) DocumentsGrid.SelectedItem = tile.Row;
    }

    private void DocumentsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowSelectedTile(scroll: false);

    /// <summary>The list or the thumbnails, whichever is shown now.</summary>
    internal void ApplyView()
    {
        ViewSwitchPanel.Visibility = ThumbnailsAllowed ? Visibility.Visible : Visibility.Collapsed;
        ThumbnailSizeSlider.Visibility = ShowsThumbnails ? Visibility.Visible : Visibility.Collapsed;
        ThumbnailList.Visibility = ShowsThumbnails ? Visibility.Visible : Visibility.Collapsed;
        DocumentsGrid.Visibility = ShowsThumbnails ? Visibility.Collapsed : Visibility.Visible;
        BuildTiles();
    }

    /// <summary>The drawings may have changed (a publish captures them again): read them again when next shown.</summary>
    internal void ForgetPictures() => _pictures?.Clear();

    internal void BuildTiles()
    {
        if (!ShowsThumbnails || LoadArt is not { } loadArt)
        {
            _tiles = new();
            ThumbnailList.ItemsSource = null;
            return;
        }

        _pictures ??= new DetailThumbnails(loadArt);
        _tiles = Rows.Select(x => new ThumbnailTile(x, x.DetailNumber, x.Title, _pictures, () => ThumbnailPixels)).ToList();
        LayTiles(always: true);
    }

    private void LayTiles(bool always)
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
        ShowSelectedTile(scroll: true);
    }

    internal static int TilesAcross(double listWidth, double tileWidth)
        => Math.Max(1, (int)((listWidth - TileScrollBar) / (tileWidth + TileGap)));

    private void ShowSelectedTile(bool scroll)
    {
        foreach (var tile in _tiles.Where(x => x.IsSelected != ReferenceEquals(x.Row, DocumentsGrid.SelectedItem))) tile.IsSelected = !tile.IsSelected;
        if (scroll && ThumbnailList.ItemsSource is List<ThumbnailTile[]> rows && rows.FirstOrDefault(x => x.Any(t => t.IsSelected)) is { } row)
            ThumbnailList.ScrollIntoView(row);
    }

    /// <summary>Brings a row into view in the list, and in the thumbnails when they are shown.</summary>
    internal void ScrollToRow(DocumentRow row)
    {
        DocumentsGrid.ScrollIntoView(row);
        ShowSelectedTile(scroll: true);
    }
}
