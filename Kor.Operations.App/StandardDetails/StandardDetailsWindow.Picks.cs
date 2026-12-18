#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using Serilog;

namespace Kor.Operations.StandardDetails;

/// <summary>What a person has ticked, in the order they ticked it, keyed by number: the rows on screen are replaced by every
/// filter, search and tab, and the ticks must not go with them.</summary>
internal sealed class PickList<T> where T : class
{
    private readonly List<string> _order = new();
    private readonly Dictionary<string, T> _items = new(StringComparer.OrdinalIgnoreCase);

    internal int Count => _order.Count;

    internal IEnumerable<T> InOrder => _order.Select(x => _items[x]);

    internal bool Contains(string number) => _items.ContainsKey(number);

    /// <summary>Ticked again after it was unticked, an item goes last.</summary>
    internal void Set(string number, T item, bool on)
    {
        if (on && _items.TryAdd(number, item)) _order.Add(number);
        if (!on && _items.Remove(number)) _order.RemoveAll(x => string.Equals(x, number, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The list was read again: keep what it says now, in the same place.</summary>
    internal void Refresh(string number, T item)
    {
        if (_items.ContainsKey(number)) _items[number] = item;
    }

    internal void Clear()
    {
        _order.Clear();
        _items.Clear();
    }
}

/// <summary>
/// Tick and go (Jim, 16 Dec: "go straight to Bluebeam and markup in a PDF that they generate in 5 seconds"): tick details and
/// sheets while searching and changing tabs, then Make PDF puts them in one file, in the order ticked. The ticks last as long as
/// the window.
/// </summary>
public partial class StandardDetailsWindow
{
    private readonly PickList<DocumentRow> _picks = new();
    private bool _showPicked;

    internal static string PickedText(int details, int sheets) => Counted(details, sheets) + " picked";

    internal static string Counted(int details, int sheets)
        => string.Join(", ", new[] { details > 0 ? Plural(details, "detail") : "", sheets > 0 ? Plural(sheets, "sheet") : "" }.Where(x => x != ""));

    /// <summary>While the picked items are shown, what this tab leaves out.</summary>
    internal static string PickedElsewhere(int details, int sheets, bool onSheets)
    {
        var (count, word, tab) = onSheets ? (details, "detail", "Details") : (sheets, "sheet", "Sheets");
        return count == 0 ? "" : $"{Plural(count, word)} {(count == 1 ? "is" : "are")} on the {tab} tab.";
    }

    private (int Details, int Sheets) PickedCount()
    {
        var sheets = _picks.InOrder.Count(x => x.IsSheet);
        return (_picks.Count - sheets, sheets);
    }

    // Handled before the row or the thumbnail sees it: a grid cell selects its row on any press that reaches it.
    private void Tick_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var at = (sender as FrameworkElement)?.DataContext;
        if ((at is ThumbnailTile tile ? tile.Row : at) is DocumentRow row) row.IsPicked = !row.IsPicked;
    }

    private void Pick(DocumentRow row, bool on)
    {
        _picks.Set(row.DetailNumber, row, on);
        if (!on && _showPicked) TakeOffPickedList(row);
        ShowPickBar();
    }

    private void TakeOffPickedList(DocumentRow row)
    {
        if (_picks.Count == 0)
        {
            _showPicked = false;
            _ = LoadDocumentsUiAsync();
            return;
        }

        _documentSnapshot.Remove(row);
        DocumentsGrid.Items.Refresh();
        BuildTiles();
        UpdateHeroMetrics();
        if (_documentSnapshot.Count == 0) ShowNonePickedHere();
    }

    private void ShowPickBar()
    {
        var (details, sheets) = PickedCount();
        PickBar.Visibility = _picks.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        PickCountText.Text = PickedText(details, sheets);
        PickNoteText.Text = _showPicked ? PickedElsewhere(details, sheets, _sheetsMode) : "";
        PickNoteText.Visibility = PickNoteText.Text == "" ? Visibility.Collapsed : Visibility.Visible;
        ShowPickedButtonText.Text = _showPicked ? "Back to the list" : "Show picked";
        ShowPickedButton.Visibility = _partsMode ? Visibility.Collapsed : Visibility.Visible; // a part cannot be picked
    }

    private void ShowNonePickedHere()
    {
        var (details, sheets) = PickedCount();
        EmptySheetsText.Text = $"No {(_sheetsMode ? "sheets" : "details")} are picked. {PickedElsewhere(details, sheets, _sheetsMode)}";
        GoToDetailsText.Text = _sheetsMode ? $"Show the {Plural(details, "detail")}" : $"Show the {Plural(sheets, "sheet")}";
        GoToDetailsButton.Visibility = Visibility.Visible;
        EmptySheetsPanel.Visibility = Visibility.Visible;
    }

    /// <summary>The picked rows of this tab as the catalogue has them now. One it no longer lists here (retired, or made a sheet)
    /// comes off the picks, and the person is told.</summary>
    private List<DocumentRow> PickedRows(List<DocumentRow> catalogue, bool sheets)
    {
        var listed = catalogue.Select(x => x.DetailNumber).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var gone = _picks.InOrder.Where(x => x.IsSheet == sheets && !listed.Contains(x.DetailNumber)).ToList();
        foreach (var row in gone) _picks.Set(row.DetailNumber, row, false);
        if (gone.Count > 0)
            SetActivityMessage($"No longer in the {(sheets ? "Sheets" : "Details")} list, so taken off your picks: {string.Join(", ", gone.Select(x => x.DetailNumber))}.", BannerTone.Warning);
        return _picks.InOrder.Where(x => x.IsSheet == sheets).ToList();
    }

    private async void ShowPicked_Click(object sender, RoutedEventArgs e)
    {
        _showPicked = !_showPicked;
        await LoadDocumentsUiAsync();
    }

    private async void ClearPicks_Click(object sender, RoutedEventArgs e)
    {
        var wasShown = _showPicked;
        _picks.Clear();
        _showPicked = false;
        foreach (var row in _documentSnapshot) row.PickChanged();
        ShowPickBar();
        if (wasShown) await LoadDocumentsUiAsync();
    }

    /// <summary>F11 (audit 18 Dec): the picks the catalogue still lists, in the order ticked, and the ones it no longer lists on their
    /// tab (retired, or a detail made a sheet), read again at the moment Make PDF is clicked - a pick retired in another window since
    /// it was ticked was otherwise still put in the PDF.</summary>
    internal static (IReadOnlyList<string> Keep, IReadOnlyList<string> Gone) StillListed(
        IEnumerable<(string Number, bool IsSheet)> picked, IEnumerable<string> details, IEnumerable<string> sheets)
    {
        var listedDetails = details.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var listedSheets = sheets.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var keep = new List<string>();
        var gone = new List<string>();
        foreach (var (number, isSheet) in picked)
            ((isSheet ? listedSheets : listedDetails).Contains(number) ? keep : gone).Add(number);
        return (keep, gone);
    }

    private async void MakePdf_Click(object sender, RoutedEventArgs e)
    {
        if (_korStandardsRepo is null || _picks.Count == 0)
        {
            await OpenAsOnePdfAsync(MakePdfButton, MakePdfButtonText, _picks.InOrder.ToList(), "KOR Standard Details — picked", "", "Picked", cover: false);
            return;
        }

        if (_openingReviewSet) return;
        // Off at once, as Open list as PDF does: the picks are read again first. Review 5608: every way out of this handler turns
        // both back on in the one finally below, unless a PDF build is still running - that build's own finally turns them on.
        OpenReviewSetButton.IsEnabled = MakePdfButton.IsEnabled = false;
        try
        {
            IReadOnlyList<string> gone;
            try
            {
                // Both tabs read again now: the picks are kept across tabs, and the rows they hold were read when they were shown.
                var details = await _korStandardsRepo.LoadPaletteDetailsAsync("", isSheet: false);
                var sheets = await _korStandardsRepo.LoadPaletteDetailsAsync("", isSheet: true);
                (_, gone) = StillListed(_picks.InOrder.Select(x => (x.DetailNumber, x.IsSheet)), details.Select(d => d.DetailNumber), sheets.Select(d => d.DetailNumber));
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Standard Details: the picks could not be read again before Make PDF.");
                SetActivityMessage("The catalogue could not be read, so the picks could not be checked. No PDF was made.", BannerTone.Error);
                return;
            }

            foreach (var number in gone)
                if (_picks.InOrder.FirstOrDefault(x => string.Equals(x.DetailNumber, number, StringComparison.OrdinalIgnoreCase)) is { } row) { _picks.Set(number, row, false); row.PickChanged(); }
            ShowPickBar();
            if (gone.Count > 0)
            {
                var text = $"No longer in the catalogue's lists (retired, or moved to the other tab), so taken off your picks and left out of the PDF: {string.Join(", ", gone)}.";
                SetActivityMessage(text, BannerTone.Warning);
                MessageBox.Show(this, text, "Standard Details - Make PDF", MessageBoxButton.OK, MessageBoxImage.Warning);
                if (_showPicked) await LoadDocumentsUiAsync();
                if (_picks.Count == 0) return;
            }

            await OpenAsOnePdfAsync(MakePdfButton, MakePdfButtonText, _picks.InOrder.ToList(), "KOR Standard Details — picked", "", "Picked", cover: false);
        }
        finally
        {
            if (!_openingReviewSet) OpenReviewSetButton.IsEnabled = MakePdfButton.IsEnabled = true;
        }
    }
}
