#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Kor.Operations.StandardDetails;

/// <summary>
/// The Details tab as large thumbnails (Griffin, 16 Dec: "look at dozens of them at a time"). It shows the same rows as the
/// list and selects in the list, so the drawing pane, Open PDF, Approve and the rest follow it unchanged. WPF has no wrapping
/// panel that builds only what is in view, so the tiles are cut into rows and the rows are a plain virtualised list.
/// </summary>
public partial class StandardDetailsWindow
{
    private const double TileGap = 10;          // the tile's own right and bottom margin, in the markup
    private const double TileScrollBar = 24;

    private StandardDetailsView _view = new();
    private DetailThumbnails? _thumbnailPictures;
    private List<ThumbnailTile> _tiles = new();
    private int _tilesAcross;

    private bool ShowsThumbnails => _view.Thumbnails && !_partsMode && !_sheetsMode;

    // Two decode sizes, so moving the slider does not read every drawing again at each step.
    private int ThumbnailPixels => _view.TileWidth <= 240 ? 320 : 640;

    private void RestoreView()
    {
        _view = StandardDetailsView.Load();
        ThumbnailSizeSlider.Value = _view.TileWidth;
        (_view.Thumbnails ? ThumbnailsSwitch : ListSwitch).IsChecked = true;
    }

    private void ViewSwitch_Checked(object sender, RoutedEventArgs e)
    {
        if (!_uiReady) return;
        _view.Thumbnails = ReferenceEquals(sender, ThumbnailsSwitch);
        _view.Save();
        ApplyCatalogModeLayout(DocumentsGrid.SelectedItem as DocumentRow);
        ApplyDocumentsView();
    }

    private void ThumbnailSize_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_uiReady) return;
        var pixels = ThumbnailPixels;
        _view.TileWidth = e.NewValue;
        _view.Save();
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

    /// <summary>The list or the thumbnails, whichever this tab shows now.</summary>
    private void ApplyDocumentsView()
    {
        ViewSwitchPanel.Visibility = _partsMode || _sheetsMode ? Visibility.Collapsed : Visibility.Visible;
        ThumbnailSizeSlider.Visibility = ShowsThumbnails ? Visibility.Visible : Visibility.Collapsed;
        ThumbnailList.Visibility = ShowsThumbnails ? Visibility.Visible : Visibility.Collapsed;
        DocumentsGrid.Visibility = ShowsThumbnails ? Visibility.Collapsed : Visibility.Visible;
        BuildTiles();
    }

    private void BuildTiles()
    {
        if (!ShowsThumbnails || _korStandardsRepo is not { } repository)
        {
            _tiles = new();
            ThumbnailList.ItemsSource = null;
            return;
        }

        _thumbnailPictures ??= new DetailThumbnails(number => repository.LoadRenderedImageAsync("detail", number));
        _tiles = _documentSnapshot.Select(x => new ThumbnailTile(x, x.DetailNumber, x.Title, _thumbnailPictures, () => ThumbnailPixels)).ToList();
        LayTiles(always: true);
    }

    private void LayTiles(bool always)
    {
        if (!ShowsThumbnails) return;
        if (ThumbnailList.ActualWidth <= 0) return;
        var across = TilesAcross(ThumbnailList.ActualWidth, _view.TileWidth);
        // The markup takes a tile's width and its drawing's height from here: the row is filled, so a tile is a little wider than asked.
        var width = Math.Max(_view.TileWidth * 0.5, Math.Floor((ThumbnailList.ActualWidth - TileScrollBar) / across) - TileGap);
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
    private void ScrollToRow(DocumentRow row)
    {
        DocumentsGrid.ScrollIntoView(row);
        ShowSelectedTile(scroll: true);
    }
}
