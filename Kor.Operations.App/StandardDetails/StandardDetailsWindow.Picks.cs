#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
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

/// <summary>Build 1 (#156970): one sheet of a named group as it was when the group was saved.</summary>
internal sealed record SheetGroupEntry(string Number, string Title, DateTime? CapturedAtUtc, string? ReviewStatus);

/// <summary>Named sheet groups: a pick list of sheets saved under a name and picked again later. What is saved is each sheet's number
/// with its title, drawing date and review status, so a load can say which sheets left the list and which changed since.</summary>
internal static class SheetGroups
{
    internal const int MaxName = 80;

    /// <summary>The picked sheets as the catalogue lists them now, in pick order; a pick no longer listed is not saved.</summary>
    internal static List<SheetGroupEntry> Snapshot(IEnumerable<string> pickedSheets, IReadOnlyList<PaletteDetailRow> sheetsNow)
    {
        var now = sheetsNow.GroupBy(s => s.DetailNumber, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        return pickedSheets.Where(now.ContainsKey).Select(n => now[n]).Select(s => new SheetGroupEntry(s.DetailNumber, s.Title, s.CapturedAtUtc, s.ReviewStatus)).ToList();
    }

    /// <summary>A saved group against the Sheets list now: the sheets still listed (in the saved order), the ones gone, and one line for each
    /// listed sheet whose title, drawing or review status changed since the group was saved.</summary>
    internal static (IReadOnlyList<string> Keep, IReadOnlyList<string> Gone, IReadOnlyList<string> Changed) Compare(
        IReadOnlyList<SheetGroupEntry> saved, IReadOnlyList<PaletteDetailRow> sheetsNow)
    {
        var now = sheetsNow.GroupBy(s => s.DetailNumber, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var keep = new List<string>();
        var gone = new List<string>();
        var changed = new List<string>();
        foreach (var entry in saved)
        {
            if (!now.TryGetValue(entry.Number, out var sheet)) { gone.Add($"{entry.Number} — {entry.Title}"); continue; }
            keep.Add(sheet.DetailNumber);
            var what = new List<string>();
            if (!string.Equals(sheet.Title, entry.Title, StringComparison.Ordinal)) what.Add($"its title is now \"{sheet.Title}\" (was \"{entry.Title}\")");
            if (sheet.CapturedAtUtc != entry.CapturedAtUtc)
                what.Add(sheet.CapturedAtUtc is not { } at ? "it has no stored drawing now"
                    : entry.CapturedAtUtc is null ? $"its drawing was captured on {at.ToLocalTime():yyyy-MM-dd}"
                    : $"its drawing was captured again on {at.ToLocalTime():yyyy-MM-dd}");
            if (!string.Equals(sheet.ReviewStatus ?? "", entry.ReviewStatus ?? "", StringComparison.OrdinalIgnoreCase))
                what.Add($"it is now {(string.IsNullOrEmpty(sheet.ReviewStatus) ? "not reviewed" : sheet.ReviewStatus)} (was {(string.IsNullOrEmpty(entry.ReviewStatus) ? "not reviewed" : entry.ReviewStatus)})");
            if (what.Count > 0) changed.Add($"{sheet.DetailNumber}: {string.Join("; ", what)}");
        }

        return (keep, gone, changed);
    }

    /// <summary>What a load tells the person; null when every sheet is there as saved.</summary>
    internal static string? LoadNote(string name, IReadOnlyList<string> gone, IReadOnlyList<string> changed)
    {
        if (gone.Count == 0 && changed.Count == 0) return null;
        var lines = new List<string> { $"Sheet group \"{name}\":" };
        if (gone.Count > 0) lines.Add($"No longer in the Sheets list, so not picked ({gone.Count}):\n" + string.Join("\n", gone.Select(g => "- " + g)));
        if (changed.Count > 0) lines.Add($"Changed since the group was saved ({changed.Count}), picked as they are now:\n" + string.Join("\n", changed.Select(c => "- " + c)));
        return string.Join("\n\n", lines);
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

    // ---- build 1 (#156970): named sheet groups, kept in this person's view file (StandardDetailsView.SheetGroups) ----

    private const string SheetGroupsCaption = "Standard Details - Sheet groups";

    private void SheetGroups_Click(object sender, RoutedEventArgs e)
    {
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = SheetGroupsButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var picked = _picks.InOrder.Count(x => x.IsSheet);
        var save = new System.Windows.Controls.MenuItem { Header = picked == 0 ? "Save picked sheets as a group (tick sheets first)" : $"Save the {Plural(picked, "picked sheet")} as a group…", IsEnabled = picked > 0 };
        save.Click += async (_, _) => await SaveSheetGroupAsync();
        menu.Items.Add(save);
        if (_view.SheetGroups.Count > 0) menu.Items.Add(new System.Windows.Controls.Separator());
        foreach (var (name, entries) in _view.SheetGroups.OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var pick = new System.Windows.Controls.MenuItem { Header = $"Pick \"{name}\" ({Plural(entries.Count, "sheet")})" };
            pick.Click += async (_, _) => await PickSheetGroupAsync(name);
            menu.Items.Add(pick);
        }

        if (_view.SheetGroups.Count > 0)
        {
            var remove = new System.Windows.Controls.MenuItem { Header = "Delete a group" };
            foreach (var name in _view.SheetGroups.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                var item = new System.Windows.Controls.MenuItem { Header = name };
                item.Click += (_, _) =>
                {
                    if (MessageBox.Show(this, $"Delete the sheet group \"{name}\"? The sheets are not changed.", SheetGroupsCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                    var kept = _view.SheetGroups[name];
                    _view.SheetGroups.Remove(name);
                    if (_view.Save()) SetActivityMessage($"Sheet group \"{name}\" deleted.", BannerTone.Info);
                    else
                    {
                        _view.SheetGroups[name] = kept;
                        SetActivityMessage($"Sheet group \"{name}\" could not be deleted: {StandardDetailsView.StatePath} could not be written.", BannerTone.Error);
                    }
                };
                remove.Items.Add(item);
            }

            menu.Items.Add(remove);
        }

        menu.IsOpen = true;
    }

    private async Task SaveSheetGroupAsync()
    {
        if (_korStandardsRepo is null) return;
        var name = TextPrompt.Ask(this, SheetGroupsCaption, "Name this group of sheets. Picking the group later ticks these sheets again, in this order.", "Save", SheetGroups.MaxName);
        if (name is null) return;
        var existing = _view.SheetGroups.Keys.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null && MessageBox.Show(this, $"A group named \"{existing}\" is already saved. Replace it?", SheetGroupsCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            var sheets = await _korStandardsRepo.LoadPaletteDetailsAsync("", isSheet: true);
            var picked = _picks.InOrder.Where(x => x.IsSheet).Select(x => x.DetailNumber).ToList();
            var entries = SheetGroups.Snapshot(picked, sheets);
            var dropped = picked.Where(p => !entries.Any(e => string.Equals(e.Number, p, StringComparison.OrdinalIgnoreCase))).ToList();
            if (entries.Count == 0)
            {
                SetActivityMessage("None of the picked sheets is in the Sheets list now, so no group was saved.", BannerTone.Warning);
                return;
            }

            var before = existing is not null ? _view.SheetGroups[existing] : null;
            if (existing is not null) _view.SheetGroups.Remove(existing);
            _view.SheetGroups[name] = entries;
            if (!_view.Save())
            {
                _view.SheetGroups.Remove(name);
                if (existing is not null) _view.SheetGroups[existing] = before!;
                SetActivityMessage($"Sheet group \"{name}\" could not be written to {StandardDetailsView.StatePath}, so it was not saved.", BannerTone.Error);
                return;
            }

            SetActivityMessage($"Sheet group \"{name}\" saved: {Plural(entries.Count, "sheet")}."
                + (dropped.Count == 0 ? "" : $" Not in the Sheets list now, so left out: {string.Join(", ", dropped)}."), dropped.Count == 0 ? BannerTone.Success : BannerTone.Warning);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Standard Details: a sheet group could not be saved.");
            SetActivityMessage("The Sheets list could not be read, so the group was not saved.", BannerTone.Error);
        }
    }

    private async Task PickSheetGroupAsync(string name)
    {
        if (_korStandardsRepo is null || !_view.SheetGroups.TryGetValue(name, out var saved)) return;
        IReadOnlyList<PaletteDetailRow> sheets;
        try { sheets = await _korStandardsRepo.LoadPaletteDetailsAsync("", isSheet: true); }
        catch (Exception ex)
        {
            Log.Warning(ex, "Standard Details: a sheet group could not be checked.");
            SetActivityMessage("The Sheets list could not be read, so the group was not picked.", BannerTone.Error);
            return;
        }

        var (keep, gone, changed) = SheetGroups.Compare(saved, sheets);
        var byNumber = sheets.GroupBy(s => s.DetailNumber, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        // The group's sheets go last, in the group's order: one already picked is unticked first, so it takes its place in the group.
        foreach (var number in keep)
            if (_picks.InOrder.FirstOrDefault(x => x.IsSheet && string.Equals(x.DetailNumber, number, StringComparison.OrdinalIgnoreCase)) is { } already) _picks.Set(number, already, on: false);
        foreach (var number in keep)
        {
            // A plain row: the list read just below gives the pick its full row (PickList.Refresh).
            var sheet = byNumber[number];
            _picks.Set(number, new DocumentRow { Host = this, IsDetail = true, IsSheet = true, DetailNumber = sheet.DetailNumber, Title = sheet.Title }, on: true);
        }

        if (SheetGroups.LoadNote(name, gone, changed) is { } note)
        {
            SetActivityMessage($"Sheet group \"{name}\": {keep.Count} picked; {gone.Count} gone, {changed.Count} changed since it was saved.", BannerTone.Warning);
            ShowScrollableMessage(SheetGroupsCaption, note, MessageBoxImage.Warning);
        }
        else SetActivityMessage($"Sheet group \"{name}\": {Plural(keep.Count, "sheet")} picked.", BannerTone.Success);

        _showPicked = keep.Count > 0;
        await LoadDocumentsUiAsync();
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
