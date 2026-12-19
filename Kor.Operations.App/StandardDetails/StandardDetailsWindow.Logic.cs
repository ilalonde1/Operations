#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Data.SqlClient;
using Microsoft.Win32;
using Serilog;

namespace Kor.Operations.StandardDetails;

public partial class StandardDetailsWindow
{
    private async Task EnsureGroupSchemaStateAsync()
    {
        if (_repo == null)
            return;

        var result = await _repo.EnsureGroupSchemaAsync();
        _groupSchemaAvailable = result.GroupSchemaAvailable;
        if (_groupSchemaAvailable)
            return;

        _selectedGroupId = null;
        if (result.PermissionDenied)
        {
            SetActivityMessage("Group setup skipped due to SQL permissions. Records/revisions remain available.", BannerTone.Warning);
            Log.Warning("Standard Details: group schema bootstrap skipped (SQL permission).");
        }
        else if (result.SchemaMismatch)
        {
            SetActivityMessage("Group features unavailable due to database schema mismatch.", BannerTone.Warning);
            Log.Warning("Standard Details: group features unavailable (database schema mismatch).");
        }
        else
        {
            SetActivityMessage("Grouping is disabled until DB schema is installed by an administrator.", BannerTone.Warning);
            Log.Warning("Standard Details: group schema not present; runtime creation disabled.");
        }
    }

    private async Task LoadGroupsUiAsync()
    {
        var (expandedGroupIds, allRootExpanded) = SnapshotGroupTreeState();
        if (!_groupSchemaAvailable)
        {
            GroupsTree.ItemsSource = new[] { new GroupNode { GroupId = null, ParentGroupId = null, Name = "All Records" } };
            _selectedGroupId = null;
            _groupCount = 0;
            UpdateHeroMetrics();
            UpdateActionStates();
            return;
        }

        if (_repo == null)
            return;

        IReadOnlyList<StandardDetailsGroupRow> items;
        try
        {
            items = await _repo.LoadGroupsAsync();
        }
        catch (SqlException ex) when (ex.Number is 208 or 207)
        {
            _groupSchemaAvailable = false;
            _selectedGroupId = null;
            SetActivityMessage("Grouping disabled because required DB objects are missing.", BannerTone.Warning);
            Log.Warning(ex, "Standard Details: group schema missing while loading groups.");
            await LoadGroupsUiAsync();
            return;
        }

        var map = items.ToDictionary(x => x.GroupId, x => new GroupNode { GroupId = x.GroupId, ParentGroupId = x.ParentGroupId, Name = x.Name });
        var roots = new ObservableCollection<GroupNode>();
        foreach (var g in items)
        {
            if (g.ParentGroupId.HasValue && map.TryGetValue(g.ParentGroupId.Value, out var parent))
            {
                parent.Children.Add(map[g.GroupId]);
            }
            else
            {
                roots.Add(map[g.GroupId]);
            }
        }

        var allRoot = new GroupNode { GroupId = null, ParentGroupId = null, Name = "All Groups" };
        foreach (var root in roots.OrderBy(x => x.Name))
        {
            allRoot.Children.Add(root);
        }

        ApplyGroupExpansionState(allRoot, expandedGroupIds);
        allRoot.IsExpanded = allRootExpanded;
        if (_selectedGroupId.HasValue && FindGroupNode(allRoot, _selectedGroupId.Value) is { } selectedNode)
        {
            selectedNode.IsSelected = true;
            EnsureGroupAncestorsExpanded(allRoot, _selectedGroupId.Value);
        }

        GroupsTree.ItemsSource = new[] { allRoot };
        if (_selectedGroupId.HasValue && !items.Any(x => x.GroupId == _selectedGroupId.Value))
        {
            _selectedGroupId = null;
        }

        _groupCount = items.Count;
        UpdateHeroMetrics();
        UpdateActionStates();
    }

    private (HashSet<long> ExpandedGroupIds, bool AllRootExpanded) SnapshotGroupTreeState()
    {
        var expanded = new HashSet<long>();
        var allRootExpanded = true;
        if (GroupsTree.ItemsSource is not IEnumerable<GroupNode> roots)
        {
            return (expanded, allRootExpanded);
        }

        foreach (var root in roots)
        {
            if (root.GroupId is null)
                allRootExpanded = root.IsExpanded;
            CollectExpandedGroupIds(root, expanded);
        }

        return (expanded, allRootExpanded);
    }

    private static void CollectExpandedGroupIds(GroupNode node, ISet<long> expanded)
    {
        if (node.GroupId.HasValue && node.IsExpanded)
        {
            expanded.Add(node.GroupId.Value);
        }
        foreach (var child in node.Children)
        {
            CollectExpandedGroupIds(child, expanded);
        }
    }

    private static void ApplyGroupExpansionState(GroupNode node, ISet<long> expanded)
    {
        if (node.GroupId.HasValue)
        {
            node.IsExpanded = expanded.Contains(node.GroupId.Value);
        }
        foreach (var child in node.Children)
        {
            ApplyGroupExpansionState(child, expanded);
        }
    }

    private static GroupNode? FindGroupNode(GroupNode node, long groupId)
    {
        if (node.GroupId == groupId)
        {
            return node;
        }
        foreach (var child in node.Children)
        {
            if (FindGroupNode(child, groupId) is { } match)
            {
                return match;
            }
        }
        return null;
    }

    private static bool EnsureGroupAncestorsExpanded(GroupNode node, long groupId)
    {
        foreach (var child in node.Children)
        {
            if (child.GroupId == groupId || EnsureGroupAncestorsExpanded(child, groupId))
            {
                node.IsExpanded = true;
                return true;
            }
        }
        return false;
    }

    private int _catalogLoadGeneration;

    private async Task LoadDocumentsUiAsync()
    {
        var generation = ++_catalogLoadGeneration;
        var partsMode = _partsMode;
        var sheetsMode = _sheetsMode;
        var discipline = _selectedDiscipline;
        var kind = _selectedKind;
        var q = SearchBox.Text?.Trim() ?? string.Empty;
        if (partsMode) _showPicked = false;
        var showPicked = _showPicked; // it leaves the filters and the search out, and they are as they were after it
        EmptySheetsPanel.Visibility = Visibility.Collapsed;
        Search.Loaded(q); // a pause in typing with this same text then searches nothing more

        // The main list IS the standard details — the governed content the engineer approves — read
        // live from KorStandards. (Document records were an empty file-wrapper; the details are the point.)
        if (_korStandardsRepo != null)
        {
            try
            {
                if (partsMode)
                {
                    // Parts = the Quick Insert catalog: governed, placeable, on the SAME confidence ladder
                    // as details. Palettes (Fasteners/Reinforcing/Symbols/...) are not the structural
                    // disciplines, so the discipline chips don't filter parts — only search does.
                    var parts = await _korStandardsRepo.LoadQuickInsertPartsAsync(q);
                    if (generation != _catalogLoadGeneration) return;
                    _documentSnapshot = parts.Select(p => new DocumentRow
                    {
                        DocumentId = 0,
                        IsDetail = false,
                        IsPart = true,
                        FamilyName = p.FamilyName,
                        TypeName = p.TypeName,
                        DetailNumber = string.IsNullOrWhiteSpace(p.Label) ? p.FamilyName : p.Label,
                        Title = string.IsNullOrWhiteSpace(p.TypeName) ? p.FamilyName : p.TypeName,
                        GroupName = p.Palette,
                        StatusLabel = PartStatusLabel(p),
                        ShowsStatus = SeesStatus(MayDecide, isPart: true),
                        RightSubtitle = $"{p.FamilyName}  ·  {p.Palette}  ·  {StatusWord(PartStatusLabel(p))}"
                    }).ToList();
                }
                else
                {
                    var details = showPicked
                        ? await _korStandardsRepo.LoadPaletteDetailsAsync("", isSheet: sheetsMode)
                        : await _korStandardsRepo.LoadPaletteDetailsAsync(q, discipline, kind, isSheet: sheetsMode, orderByViewGroup: sheetsMode);
                    var elsewhere = !showPicked && sheetsMode && details.Count == 0 ? (await _korStandardsRepo.LoadPaletteDetailsAsync(q, discipline, kind, isSheet: false)).Count : 0;
                    if (generation != _catalogLoadGeneration) return;
                    if (!showPicked && sheetsMode && details.Count == 0) ShowEmptySheets(elsewhere, discipline, q, kind is not null);
                    _documentSnapshot = details.Select(d => (d, status: SeesStatus(MayDecide, isPart: false) ? $"  ·  {StatusWord(DetailStatusLabel(d))}" : "")).Select(x =>
                    {
                        var (d, status) = x;
                        return new DocumentRow
                        {
                        DocumentId = 0,
                        IsDetail = true,
                        Host = this,
                        IsSheet = d.IsSheet,
                        Title = d.Title,
                        DetailNumber = d.DetailNumber,
                        Kind = d.Kind,
                        Discipline = d.Discipline ?? string.Empty,
                        ViewGroup = d.ViewGroup,
                        GroupName = sheetsMode ? SheetCollectionDisplay(d.ViewGroup) : string.IsNullOrWhiteSpace(d.Discipline) ? "Ungrouped" : d.Discipline,
                        CurrentOfficialText = d.IsPlaceable ? "Yes" : (d.VariantsDiverge ? "Diverges" : "No"),
                        LatestStatusText = string.IsNullOrWhiteSpace(d.Confidence) ? "unverified" : d.Confidence,
                        StatusLabel = DetailStatusLabel(d),
                        ShowsStatus = SeesStatus(MayDecide, isPart: false),
                        NotReadyText = NotReady(MayDecide, isPart: false, d.IsSheet, DetailStatusLabel(d)),
                        CapturedDay = Day(d.CapturedAtUtc),
                        RightSubtitle = sheetsMode
                            ? $"{d.DetailNumber}  ·  {SheetCollectionDisplay(d.ViewGroup)}{status}"
                            : $"{d.DetailNumber}  ·  {(string.IsNullOrWhiteSpace(d.Discipline) ? "Ungrouped" : d.Discipline)}  ·  {DetailTypeDisplay(d.Kind, d.IsSheet)}{status}"
                        };
                    }).ToList();
                    foreach (var row in _documentSnapshot) _picks.Refresh(row.DetailNumber, row);
                    if (showPicked)
                    {
                        _documentSnapshot = PickedRows(_documentSnapshot, sheetsMode);
                        if (_picks.Count == 0) { _showPicked = false; await LoadDocumentsUiAsync(); return; }
                        if (_documentSnapshot.Count == 0) ShowNonePickedHere();
                    }
                }
                _versionSnapshot = new List<VersionRow>();
                ShowPickBar();
                UpdateHeroMetrics();
                ApplyDocumentsItemsSource();
                VersionsGrid.ItemsSource = null;
                UpdateDetailPane(null);
                UpdateSelectionSummary();
                return;
            }
            catch (Exception ex)
            {
                if (generation != _catalogLoadGeneration) return;
                SetActivityMessage(_partsMode ? "Could not load parts from KorStandards." : "Could not load standard details from KorStandards.", BannerTone.Warning);
                Log.Warning(ex, "Standard Details: loading {Mode} from KorStandards failed.", partsMode ? "parts" : "details");
                _documentSnapshot.Clear();
                ShowPickBar();
                UpdateHeroMetrics();ApplyDocumentsItemsSource();UpdateDetailPane(null);
                return;
            }
        }

        if (_repo == null)
        {
            MessageBox.Show(this, "Missing connection string 'KorTransmittalsDb' in App.config", "Standard Details — Configuration", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var effectiveGroupId = _filterRecordsBySelectedGroup ? _selectedGroupId : null;

        IReadOnlyList<StandardDetailsDocumentRow> data;
        try
        {
            data = await _repo.LoadDocumentsAsync(_groupSchemaAvailable, q, effectiveGroupId);
        }
        catch (SqlException ex) when (_groupSchemaAvailable && ex.Number is 208 or 207)
        {
            _groupSchemaAvailable = false;
            _selectedGroupId = null;
            SetActivityMessage("Grouping disabled because required DB objects are missing.", BannerTone.Warning);
            Log.Warning(ex, "Standard Details: group schema missing while loading documents.");
            await LoadGroupsUiAsync();
            await LoadDocumentsUiAsync();
            return;
        }

        if (generation != _catalogLoadGeneration) return;
        _documentSnapshot = data.Select(r => new DocumentRow
        {
            DocumentId = r.DocumentId,
            Title = r.Title,
            DetailNumber = r.DetailNumber ?? string.Empty,
            GroupName = r.GroupName,
            CurrentOfficialText = r.CurrentOfficialText,
            LatestStatusText = ToStatusText(r.LatestStatus)
        }).ToList();
        _versionSnapshot = new List<VersionRow>();
        UpdateHeroMetrics();
        ApplyDocumentsItemsSource();
        VersionsGrid.ItemsSource = null;
        UpdateSelectionSummary();
    }

    private async Task LoadVersionsUiAsync(long documentId)
    {
        if (_repo == null)
            return;

        _versionSnapshot = (await _repo.LoadVersionsAsync(documentId)).Select(r => new VersionRow
        {
            DocumentVersionId = r.DocumentVersionId,
            DocumentId = r.DocumentId,
            DocumentVariantId = r.DocumentVariantId,
            VariantKey = r.VariantKey,
            VersionNumber = r.VersionNumber,
            VersionLabel = $"v{r.VersionNumber}",
            Status = r.Status,
            StatusText = ToStatusText(r.Status),
            IsCurrentOfficial = r.IsCurrentOfficial,
            CreatedUtc = r.CreatedUtc,
            CreatedUtcDisplay = r.CreatedUtc.ToString("u"),
            OriginalFileName = r.OriginalFileName,
            FileSizeKb = Math.Round(r.ContentLengthBytes / 1024.0, 1),
            StoragePath = r.StoragePath,
            RowVersion = r.RowVersion
        }).ToList();
        UpdateHeroMetrics();
        VersionsGrid.ItemsSource = _versionSnapshot;
        ApplyVersionSummaryToSelectedDocument(_versionSnapshot);
        UpdateActionStates();
    }

    private void ApplyVersionSummaryToSelectedDocument(IReadOnlyList<VersionRow> versions)
    {
        if (DocumentsGrid.SelectedItem is not DocumentRow doc)
            return;

        doc.LatestStatusText = versions.FirstOrDefault()?.StatusText ?? "None";
        doc.CurrentOfficialText = versions.Select(x => x.DocumentVariantId).Distinct().Count() > 1
            ? "(per variant)"
            : versions.FirstOrDefault(x => x.IsCurrentOfficial)?.VersionLabel ?? "None";
        DocumentsGrid.Items.Refresh();
        UpdateHeroMetrics();
    }

    private static string ToStatusText(byte? status)
        => status switch
        {
            StatusDraft => "Draft",
            StatusSubmitted => "Submitted",
            StatusApproved => "Approved",
            StatusRejected => "Rejected",
            StatusPublished => "Published",
            5 => "Archived",
            _ => "None"
        };

    private void ShowEmptySheets(int details, string? discipline, string search, bool ofOneType)
    {
        (EmptySheetsText.Text, GoToDetailsText.Text) = EmptySheets(details, discipline, search, ofOneType);
        GoToDetailsButton.Visibility = details > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptySheetsPanel.Visibility = Visibility.Visible;
    }

    internal static (string Text, string Button) EmptySheets(int details, string? discipline, string search, bool ofOneType)
    {
        var of = discipline is null ? "" : discipline + " ";
        var matching = search.Length == 0 ? "" : $" matching \"{search}\"";
        if (ofOneType) matching += " of the chosen type";
        var none = $"There are no {of}sheets{matching}.";
        if (details == 0) return ($"{none} No details match either.", "");
        return ($"{none} {Plural(details, $"{of}detail")} {(details == 1 ? "is" : "are")} on the Details tab.", $"Show the {Plural(details, "detail")}");
    }

    // The same filters and search, or the picked items, on the other tab.
    private void GoToDetails_Click(object sender, RoutedEventArgs e) => (_sheetsMode ? DetailsTab : SheetsTab).IsChecked = true;

    private async void Search_Click(object sender, RoutedEventArgs e) => await LoadDocumentsUiAsync();
    private async void Refresh_Click(object sender, RoutedEventArgs e) { _thumbnailPictures?.Clear(); await LoadGroupsUiAsync(); await LoadDocumentsUiAsync(); }

    private void ToolsButton_Click(object sender, RoutedEventArgs e)
    {
        if (ToolsButton.ContextMenu is { } menu)
        {
            menu.PlacementTarget = ToolsButton;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    // Filters as you type (8 Dec walk: it filtered only on Enter, with no hint). Created on first use: the dispatcher is
    // the window's, and the first keystroke always comes after the window is built.
    private SearchAsYouType? _searchAsYouType;
    private SearchAsYouType Search => _searchAsYouType ??= new SearchAsYouType(SearchAsYouType.DefaultDelay,
        () => SearchBox.Text ?? string.Empty, () => { _showPicked = false; return LoadDocumentsUiAsync(); }, Dispatcher);

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_uiReady) Search.TextChanged();
    }

    private async void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await Search.NowAsync();
    }

    private async void DisciplineChip_Checked(object sender, RoutedEventArgs e)
    {
        if (!_uiReady || sender is not RadioButton rb) return;
        var label = rb.Content as string;
        _selectedDiscipline = string.Equals(label, "All", StringComparison.OrdinalIgnoreCase) ? null : label;
        _showPicked = false; // the person filters the whole list again
        await LoadDocumentsUiAsync();
    }

    private async void KindFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady)
        {
            return;
        }

        _selectedKind = SelectedKindValue(KindFilterCombo);
        _showPicked = false;
        await LoadDocumentsUiAsync();
    }

    private async void CatalogTab_Checked(object sender, RoutedEventArgs e)
    {
        if (!_uiReady || _switchingTab) return;
        SetWayBack(null); // the person has gone elsewhere on their own
        await SwitchCatalogModeAsync(ReferenceEquals(sender, PartsTab), ReferenceEquals(sender, SheetsTab));
    }

    private bool _switchingTab;

    // A sheet's "details on this sheet" button: back to Details, the list reloaded, that detail selected.
    // Clear filters before opening a sheet-linked detail.
    private async Task JumpToDetailAsync(string detailNumber)
    {
        SetWayBack(null);
        var wayBack = DocumentsGrid.SelectedItem is DocumentRow { IsSheet: true } sheet && _sheetsMode
            ? new WayBack(sheet.DetailNumber, sheet.ListId, _selectedDiscipline, _selectedKind, SearchBox.Text ?? "", ListScroller()?.VerticalOffset ?? 0, _showPicked)
            : null;
        _showPicked = false;
        _uiReady = false;
        _selectedDiscipline = null; _selectedKind = null;
        ChipAll.IsChecked = true; KindFilterCombo.SelectedIndex = 0; SearchBox.Text = "";
        _uiReady = true;
        _switchingTab = true;
        try { DetailsTab.IsChecked = true; }
        finally { _switchingTab = false; }
        if (_partsMode || _sheetsMode) await SwitchCatalogModeAsync(false, false);
        else await LoadDocumentsUiAsync();
        var row = _documentSnapshot.FirstOrDefault(x => string.Equals(x.DetailNumber, detailNumber, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            SearchBox.Text = detailNumber;
            await LoadDocumentsUiAsync();
            row = _documentSnapshot.FirstOrDefault(x => string.Equals(x.DetailNumber, detailNumber, StringComparison.OrdinalIgnoreCase));
        }

        if (row is null)
        {
            SetActivityMessage($"{detailNumber} is not in the catalogue list.", BannerTone.Warning);
            return;
        }

        DocumentsGrid.SelectedItem = row;
        ScrollToRow(row);
        SetWayBack(wayBack); // only now: Back pressed while the list still loaded would race it
        _openedMessage = $"Opened {detailNumber}. The filters on the list were changed to show it.";
        SetActivityMessage(_openedMessage, BannerTone.Info);
    }

    private string? _openedMessage;

    /// <summary>The sheet a detail was opened from, and how the sheet list stood then.</summary>
    private sealed record WayBack(string SheetNumber, string SheetName, string? Discipline, string? Kind, string Search, double Scrolled, bool Picked);

    private WayBack? _wayBack;

    private void SetWayBack(WayBack? wayBack)
    {
        _wayBack = wayBack;
        BackToSheetButton.Visibility = wayBack is null ? Visibility.Collapsed : Visibility.Visible;
        BackToSheetText.Text = wayBack is null ? "" : $"\u2039  Back to sheet {wayBack.SheetName}";
    }

    // Jim, 16 Dec (2-006): after opening a detail from a sheet there was no way back. The same filters, the same place, that sheet.
    private async void BackToSheet_Click(object sender, RoutedEventArgs e)
    {
        if (_wayBack is not { } back) return;
        SetWayBack(null);
        _uiReady = false;
        _selectedDiscipline = back.Discipline;
        _selectedKind = back.Kind;
        ((Panel)ChipAll.Parent).Children.OfType<RadioButton>().First(x => (string?)x.Content == (back.Discipline ?? "All")).IsChecked = true;
        KindFilterCombo.SelectedItem = KindFilterCombo.Items.OfType<ComboBoxItem>().First(x => (string?)x.Tag == (back.Kind ?? ""));
        SearchBox.Text = back.Search;
        _showPicked = back.Picked && _picks.Count > 0;
        _uiReady = true;
        _switchingTab = true;
        try { SheetsTab.IsChecked = true; }
        finally { _switchingTab = false; }
        await SwitchCatalogModeAsync(false, true);
        if (_documentSnapshot.FirstOrDefault(x => string.Equals(x.DetailNumber, back.SheetNumber, StringComparison.OrdinalIgnoreCase)) is not { } row) return;
        DocumentsGrid.SelectedItem = row;
        DocumentsGrid.UpdateLayout();
        ListScroller()?.ScrollToVerticalOffset(back.Scrolled);
        DocumentsGrid.UpdateLayout();
        ScrollToRow(row); // moves nothing when that place already shows it
    }

    private ScrollViewer? ListScroller()
    {
        DependencyObject? at = DocumentsGrid;
        while (at is not null and not ScrollViewer) at = VisualTreeHelper.GetChildrenCount(at) > 0 ? VisualTreeHelper.GetChild(at, 0) : null;
        return at as ScrollViewer;
    }

    private async Task SwitchCatalogModeAsync(bool parts, bool sheets)
    {
        if (!_uiReady || (parts == _partsMode && sheets == _sheetsMode)) return;
        _partsMode = parts;
        _sheetsMode = sheets;
        ListIdColumn.Header = _partsMode ? "PART" : _sheetsMode ? "SHEET" : "DETAIL #";
        ListGroupColumn.Header = _partsMode ? "PALETTE" : _sheetsMode ? "COLLECTION" : "DISCIPLINE";
        // sheets are grouped under their collection's header, so the column would only repeat it and squeeze the title
        ListGroupColumn.Visibility = _sheetsMode ? Visibility.Collapsed : Visibility.Visible;
        KindFilterCombo.IsEnabled = !_partsMode;
        SheetGroupsButton.Visibility = _sheetsMode && _korStandardsRepo is not null ? Visibility.Visible : Visibility.Collapsed; // build 1
        ApplyCatalogModeLayout(null);
        await LoadDocumentsUiAsync();
    }

    private void PreviewImage_Click(object sender, MouseButtonEventArgs e)
    {
        if (PreviewImage.Source is null) return;
        var zoom = new DetailZoomWindow(PreviewImage.Source, DetailTitleText.Text) { Owner = this };
        zoom.ShowDialog();
    }

    // Tools ▸ Sync Part Images: reads every Quick Insert thumbnail (fastener/bolt .png + QuickPick .bmp)
    // and upserts it into the DB art store the app shows. Production Quick Insert reads the files, not the
    // store, so this never touches production — it just refreshes what reviewers see.
    private async void SyncPartImages_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureCanPublishAction()) return;
        if (_korStandardsRepo == null || _promoterRepo == null)
        {
            MessageBox.Show(this, "KorStandards is not fully configured (reader + promoter required).", "Standard Details — Sync Part Images", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (MessageBox.Show(this, "Re-sync all Quick Insert part thumbnails into the image store?" + Environment.NewLine + Environment.NewLine + "Reads the current thumbnails and refreshes the DB store the app shows. Production Quick Insert is not affected.", "Standard Details — Sync Part Images", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;

        SetActivityMessage("Syncing part images...", BannerTone.Info);
        ShowLongRunning("Syncing part images into the image store.");
        try
        {
            var (total, done, missing, failed) = await Task.Run(SyncPartImagesCoreAsync);
            SetActivityMessage($"Part images synced: {done} updated, {missing} missing, {failed} failed (of {total}).", failed > 0 ? BannerTone.Warning : BannerTone.Success);
            if (_partsMode) await LoadDocumentsUiAsync();
        }
        catch (Exception ex)
        {
            SetActivityMessage("Part image sync failed.", BannerTone.Error);
            Log.Warning(ex, "Standard Details: part image sync failed.");
            MessageBox.Show(this, ex.Message, "Standard Details — Sync Part Images Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            EndLongRunning();
        }
    }

    private async Task<(int total, int done, int missing, int failed)> SyncPartImagesCoreAsync()
    {
        var root = string.IsNullOrWhiteSpace(_partImageRoot) ? @"\\Kor-fs01\Drafting\2026\QuickPick\BMP" : _partImageRoot;
        var refs = await _korStandardsRepo!.LoadComponentImageRefsAsync();
        int done = 0, missing = 0, failed = 0;
        foreach (var cr in refs)
        {
            try
            {
                var path = System.IO.Path.IsPathRooted(cr.ImageFile) ? cr.ImageFile : System.IO.Path.Combine(root, cr.ImageFile);
                if (!System.IO.File.Exists(path)) { missing++; continue; }
                var (png, w, h) = LoadImageAsPng(path);
                if (png.Length == 0) { failed++; continue; }
                var (ok, _) = await _promoterRepo!.SetRenderedImageAsync("component", $"{cr.FamilyName}|{cr.TypeName}", png, w, h, "sync-thumb", _userIdentity, "Sync Part Images");
                if (ok) done++; else failed++;
            }
            catch (Exception ex)
            {
                failed++;
                Log.Warning(ex, "Standard Details: sync image failed for {Family}/{Type}.", cr.FamilyName, cr.TypeName);
            }
        }
        return (refs.Count, done, missing, failed);
    }

    // Loads any WPF-decodable image (BMP/PNG/…) and re-encodes it as PNG bytes for the store.
    private static (byte[] png, int w, int h) LoadImageAsPng(string path)
    {
        var bytes = System.IO.File.ReadAllBytes(path);
        using var ms = new System.IO.MemoryStream(bytes);
        var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(ms, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(frame));
        using var outMs = new System.IO.MemoryStream();
        encoder.Save(outMs);
        return (outMs.ToArray(), frame.PixelWidth, frame.PixelHeight);
    }

    // Parts ride the same confidence ladder as details, so the same status vocabulary applies.
    private static string PartStatusLabel(QuickInsertPartRow p)
    {
        if (string.Equals(p.Confidence, "rejected", StringComparison.OrdinalIgnoreCase)) return "Rejected";
        if (p.IsPlaceable) return "Approved";
        if (string.Equals(p.Confidence, "content-verified", StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.Confidence, "human-confirmed", StringComparison.OrdinalIgnoreCase)) return "Held";
        return "Pending";
    }

    private static string StatusWord(string label) => label switch
    {
        "Approved" => "Approved",
        "Pending" => "Pending",
        "Held" => "On hold",
        "Rejected" => "Rejected",
        _ => label
    };

    private async void GroupsTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        _selectedGroupId = (GroupsTree.SelectedItem as GroupNode)?.GroupId;
        if (_filterRecordsBySelectedGroup) { await LoadDocumentsUiAsync(); return; }
        if (DocumentsGrid.SelectedItem is DocumentRow selectedDoc && GroupsTree.SelectedItem is GroupNode selectedGroup)
            SetActivityMessage(selectedGroup.GroupId.HasValue ? $"Target group set to '{selectedGroup.Name}' for record '{selectedDoc.Title}'. Click Assign Record to apply." : "Target set to 'All Records'. Click Assign Record to move record to Ungrouped.", BannerTone.Info);
        else
            SetActivityMessage("Target group selected. Select a record and click Move Selected Record.", BannerTone.Info);
        UpdateActionStates();
    }

    private async void FilterByGroupCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        _filterRecordsBySelectedGroup = FilterByGroupCheckBox.IsChecked == true;
        await LoadDocumentsUiAsync();
        SetActivityMessage(_filterRecordsBySelectedGroup ? "Group filter is ON. Records list now follows tree selection." : "Group filter is OFF. Tree selection sets assignment target without filtering records.", BannerTone.Info);
    }

    private async void DocumentsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var selected = DocumentsGrid.SelectedItem as DocumentRow;
        ShowSelectedTile(scroll: false);
        if (_openedMessage is not null && ActivityMessageText.Text == _openedMessage) SetActivityMessage("Ready.", BannerTone.Info); // it was about the one before
        _openedMessage = null;
        // Only the legacy document-record rows (real DocumentId) have version history; details and parts
        // do not, so don't fire a spurious version query for them.
        if (selected is { IsDetail: false, DocumentId: > 0 } record)
        {
            await LoadVersionsUiAsync(record.DocumentId);
        }
        else
        {
            _versionSnapshot = new List<VersionRow>();
            VersionsGrid.ItemsSource = null;
            UpdateActionStates();
        }

        UpdateDetailPane(selected);
        await LoadPreviewAsync(selected);
        await LoadSheetDetailsAsync(selected);
        UpdateSelectionSummary();
    }

    // A selected SHEET lists the details printed on it (DetailOccurrence.OnSheet); anything else hides the panel.
    private async Task LoadSheetDetailsAsync(DocumentRow? row)
    {
        SheetDetailsWrap.Children.Clear();
        SheetDetailsPanel.Visibility = Visibility.Collapsed;
        if (row is not { IsSheet: true } || _korStandardsRepo is null) return;

        IReadOnlyList<(string DetailNumber, string Title)> details;
        try { details = await _korStandardsRepo.LoadDetailsOnSheetAsync(row.DetailNumber); }
        catch (Exception ex)
        {
            Log.Warning(ex, "Standard Details: details on sheet {Sheet} failed to load.", row.DetailNumber);
            return;
        }

        if (!ReferenceEquals(DocumentsGrid.SelectedItem, row)) return;   // the selection moved on
        SheetDetailsHeader.Text = details.Count == 0
            ? "No catalogued details are recorded on this sheet."
            : $"Details on this sheet ({details.Count}) - click one to open it";
        foreach (var (number, title) in details)
        {
            // The whole title (walk 2: cut at 45 characters). A chip too long for the pane wraps inside itself.
            var button = new Button
            {
                // A WrapPanel measures its children unbounded, so the text needs its own limit to wrap at all.
                Content = new TextBlock { Text = $"{number}  {title}", TextWrapping = TextWrapping.Wrap, MaxWidth = 500 },
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Tag = number,
                ToolTip = $"{number}  {title}",
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(9, 4, 9, 4),
                FontSize = 12,
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromRgb(0xF1, 0xF3, 0xF5)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xE1, 0xE4, 0xE8)),
            };
            button.Click += async (_, _) => await JumpToDetailAsync(number);
            SheetDetailsWrap.Children.Add(button);
        }

        SheetDetailsPanel.Visibility = Visibility.Visible;
    }

    private void VersionsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelectionSummary();

    private void UpdateSelectionSummary()
    {
        // Selection detail now lives in the grids themselves; just refresh action states.
        UpdateActionStates();
    }

    private void ApplyDocumentsItemsSource()
    {
        if (_sheetsMode && !_partsMode && !_showPicked) // the picked ones stand in the order ticked
        {
            var view = CollectionViewSource.GetDefaultView(_documentSnapshot);
            view.GroupDescriptions.Clear();
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(DocumentRow.GroupName)));
            DocumentsGrid.ItemsSource = view;
            ApplyDocumentsView();
            return;
        }

        DocumentsGrid.ItemsSource = _documentSnapshot;
        ApplyDocumentsView();
    }

    private async void AddGroup_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureGroupFeatureAvailable() || !EnsureCanManageGroupAction("manage groups")) return;
        var dlg = new GroupEditWindow("Add Group", "Create a new top-level group.") { Owner = this };
        if (dlg.ShowDialog() != true || _repo == null) return;
        await _repo.AddGroupAsync(dlg.GroupName, _actorUserId); await LoadGroupsUiAsync();
    }

    private async void AddSubgroup_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureGroupFeatureAvailable() || !EnsureCanManageGroupAction("manage groups")) return;
        if (GroupsTree.SelectedItem is not GroupNode selected || selected.GroupId is null) { MessageBox.Show(this, "Select a parent group first.", "Standard Details — Add Subgroup", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        var dlg = new GroupEditWindow("Add Subgroup", $"Create a subgroup under '{selected.Name}'.") { Owner = this };
        if (dlg.ShowDialog() != true || _repo == null) return;
        await _repo.AddSubgroupAsync(selected.GroupId.Value, dlg.GroupName, _actorUserId); await LoadGroupsUiAsync();
    }

    private async void RenameGroup_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureGroupFeatureAvailable() || !EnsureCanManageGroupAction("rename groups")) return;
        if (GroupsTree.SelectedItem is not GroupNode selected || selected.GroupId is null) { MessageBox.Show(this, "Select a group to rename.", "Standard Details — Rename Group", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        var dlg = new GroupEditWindow("Rename Group", "Update group name.", selected.Name) { Owner = this };
        if (dlg.ShowDialog() != true || _repo == null) return;
        await _repo.RenameGroupAsync(selected.GroupId.Value, dlg.GroupName, _actorUserId); await LoadGroupsUiAsync(); await LoadDocumentsUiAsync();
    }

    private async void RemoveGroup_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureGroupFeatureAvailable() || !EnsureCanManageGroupAction("remove groups")) return;
        if (GroupsTree.SelectedItem is not GroupNode selected || selected.GroupId is null) { MessageBox.Show(this, "Select a group to remove.", "Standard Details — Remove Group", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (_repo == null) return;
        if (await _repo.GetActiveChildGroupCountAsync(selected.GroupId.Value) > 0) { MessageBox.Show(this, "This group has subgroups. Remove or move subgroups first.", "Standard Details — Remove Group", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (await _repo.GetDocumentCountForGroupAsync(selected.GroupId.Value) > 0) { MessageBox.Show(this, "This group has document records. Reassign or ungroup records before removing.", "Standard Details — Remove Group", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (MessageBox.Show(this, $"Remove group '{selected.Name}'?", "Standard Details — Confirm Remove", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await _repo.RemoveGroupAsync(selected.GroupId.Value); _selectedGroupId = null; await LoadGroupsUiAsync(); await LoadDocumentsUiAsync();
    }

    private async void AssignRecordToGroup_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureGroupFeatureAvailable() || !EnsureCanContribute("assign records to groups")) return;
        if (DocumentsGrid.SelectedItem is not DocumentRow doc) { SetActivityMessage("Choose a document record first, then assign it to a group.", BannerTone.Info); MessageBox.Show(this, "Select a document record first.", "Standard Details — Assign Record", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (GroupsTree.SelectedItem is not GroupNode selectedGroup) { MessageBox.Show(this, "Select a target group first. Choose 'All Records' to ungroup the record.", "Standard Details — Assign Record", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (selectedGroup.GroupId is null && !string.Equals(selectedGroup.Name, "All Records", StringComparison.OrdinalIgnoreCase)) { MessageBox.Show(this, "Select a specific group. To remove a group assignment, select 'All Records'.", "Standard Details — Assign Record", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (_repo == null) return;
        await _repo.AssignRecordToGroupAsync(doc.DocumentId, selectedGroup.GroupId, _actorUserId); await LoadDocumentsUiAsync();
        SetActivityMessage(selectedGroup.GroupId.HasValue ? $"Record '{doc.Title}' assigned to group '{selectedGroup.Name}'." : $"Record '{doc.Title}' moved to Ungrouped.", BannerTone.Success);
    }

    private async void CreateDocument_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureCanContribute("create records")) return;
        var dlg = new CreateStandardDocumentWindow { Owner = this };
        if (dlg.ShowDialog() != true) return;
        try { if (_repo == null) return; await _repo.CreateDocumentAsync(dlg.DocumentTitle, dlg.DocumentDescription, _groupSchemaAvailable, _selectedGroupId, _actorUserId); await LoadDocumentsUiAsync(); SetActivityMessage($"Created record '{dlg.DocumentTitle}'.", BannerTone.Success); }
        catch (Exception ex) { SetActivityMessage("Could not create the record. Please review the error and try again.", BannerTone.Error); MessageBox.Show(this, ex.Message, "Standard Details — Create Record Failed", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void UploadVersion_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureCanContribute("upload versions")) return;
        if (DocumentsGrid.SelectedItem is not DocumentRow doc) { SetActivityMessage("Choose a document record first, then upload a revision file.", BannerTone.Info); MessageBox.Show(this, "Select a document record first.", "Standard Details — Add Revision", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        var picker = new OpenFileDialog { Title = "Select version file", Filter = "Allowed files (*.pdf;*.dwg;*.docx)|*.pdf;*.dwg;*.docx" };
        if (picker.ShowDialog(this) != true) return;
        var ext = System.IO.Path.GetExtension(picker.FileName).ToLowerInvariant();
        if (ext != ".pdf" && ext != ".dwg" && ext != ".docx") { SetActivityMessage("Upload blocked: only PDF, DWG, and DOCX files are supported.", BannerTone.Warning); MessageBox.Show(this, "Only PDF, DWG, DOCX are allowed.", "Standard Details — Add Revision", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        try { if (_repo == null || _fileStore == null) return; var nextVersion = await _repo.UploadVersionAsync(doc.DocumentId, doc.Title, picker.FileName, ext, _fileStore, _actorUserId); await LoadVersionsUiAsync(doc.DocumentId); SetActivityMessage($"Uploaded revision v{nextVersion} for '{doc.Title}'.", BannerTone.Success); }
        catch (Exception ex) { SetActivityMessage("Upload failed. The file was not added.", BannerTone.Error); MessageBox.Show(this, ex.Message, "Standard Details — Add Revision Failed", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void LinkDetail_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureCanContribute("link details")) return;
        if (DocumentsGrid.SelectedItem is not DocumentRow doc) { SetActivityMessage("Choose a document record first, then link it to a standard detail.", BannerTone.Info); MessageBox.Show(this, "Select a document record first.", "Standard Details — Link Detail", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (_korStandardsRepo == null) { SetActivityMessage("KorStandards catalog is not configured.", BannerTone.Info); MessageBox.Show(this, "KorStandards catalog is not configured.", "Standard Details — Link Detail", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        var dlg = new LinkDetailWindow(_korStandardsRepo) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        try
        {
            if (_repo == null) return;
            var detailNumber = dlg.ClearRequested ? null : dlg.SelectedDetailNumber;
            await _repo.SetDocumentDetailNumberAsync(doc.DocumentId, detailNumber, _actorUserId);
            await LoadDocumentsUiAsync();
            SetActivityMessage(dlg.ClearRequested ? $"Removed detail link from '{doc.Title}'." : $"Linked '{doc.Title}' to {detailNumber}.", BannerTone.Success);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            SetActivityMessage("That detail is already linked to another record.", BannerTone.Warning);
            MessageBox.Show(this, "That detail (KOR-D-#####) is already linked to another record.", "Standard Details — Link Detail", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            SetActivityMessage("Could not update the detail link. Please review the error and try again.", BannerTone.Error);
            MessageBox.Show(this, ex.Message, "Standard Details — Link Detail Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void PromotionQueue_Click(object sender, RoutedEventArgs e)
    {
        if (_repo == null)
        {
            MessageBox.Show(this, "Missing connection string 'KorTransmittalsDb' in App.config", "Standard Details — Promotion Queue", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var dlg = new PromotionQueueWindow(_repo, ProcessPendingPromotionsAsync) { Owner = this };
        dlg.ShowDialog();
    }

    private async void PublishToMaster_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureCanPublishAction())
        {
            return;
        }

        await PublishToMasterAsync();
    }

    private void ComposeSheet_Click(object sender, RoutedEventArgs e)
    {
        if (_korStandardsRepo == null)
        {
            SetActivityMessage("Standard Details sheet composer is not configured.", BannerTone.Warning);
            MessageBox.Show(this, "The Standard Details catalog must be configured.", "Standard Details - Sheet Composer", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        StandardDetailsSheetComposer? composer = null;
        if (_masterPublishOptions is { IsConfigured: true } options)
        {
            var bridge = new DrafterBridgeClient(options.BridgeRoot);
            composer = new StandardDetailsSheetComposer(bridge, options);
        }

        // The composer writes no Revit file (its "Save to master" was removed 8 Dec 2026): it keeps sheets in the project
        // and office sets (KorStandards) and makes PDFs, so nothing in this catalogue list changes when it closes.
        var dlg = new SheetComposerWindow(_korStandardsRepo, composer, _policy?.CanPublish() == true,
            projectSetWriter: _promoterRepo, canContribute: _policy?.CanContribute() == true, actorIdentity: _userIdentity,
            officeDocument: string.IsNullOrWhiteSpace(_masterPublishOptions?.MasterPath) ? null : Path.GetFileName(_masterPublishOptions.MasterPath)) { Owner = this }; // F01
        dlg.ShowDialog();
    }

    // ------------------------------------------------------------------------------------ intake
    // Until migration 102 the app could curate the catalogue but never add to it: all 612 rows came
    // from one migration in August, and the seven procedures it could call all edited rows that
    // already existed. These four handlers are the missing verbs.

    private async void AddDetail_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureCanApproveReject("add a standard detail")) return;
        if (_promoterRepo == null) { MessageBox.Show(this, "KorStandards promoter is not configured (App.config: KorStandardsPromoterDb).", "Standard Details — Add detail", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (_masterPublishOptions is not { IsConfigured: true } options)
        {
            MessageBox.Show(this, "App.config must define StandardDetails.AuthoringPath, StandardDetails.MasterPath and StandardDetails.BridgeRoot before a detail can be added — the number is bound to a Revit view, so the model has to be reachable.", "Standard Details — Add detail", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_korStandardsRepo == null) { MessageBox.Show(this, "KorStandards catalog is not configured.", "Standard Details — Add detail", MessageBoxButton.OK, MessageBoxImage.Warning); return; }

        var intake = new DetailIntake(new DrafterBridgeClient(options.BridgeRoot), options);
        var dlg = new AddDetailWindow(_promoterRepo, _korStandardsRepo, intake, _userIdentity) { Owner = this };
        dlg.ShowDialog();

        if (dlg.AddedDetailNumbers.Count > 0)
        {
            SetActivityMessage(dlg.AddedDetailNumbers.Count == 1
                ? $"Added {dlg.AddedDetailNumbers[0]}. Open its PDF to check the drawing, approve it, then publish to the master."
                : $"Added {dlg.AddedDetailNumbers.Count} details: {string.Join(", ", dlg.AddedDetailNumbers)}.", BannerTone.Success);
            await LoadDocumentsUiAsync();
        }
    }

    private async void EditDetail_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureCanApproveReject("edit a detail")) return;
        if (_promoterRepo == null) { MessageBox.Show(this, "KorStandards promoter is not configured.", "Standard Details — Edit", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (DocumentsGrid.SelectedItem is not DocumentRow { IsDetail: true } detail || string.IsNullOrWhiteSpace(detail.DetailNumber))
        {
            MessageBox.Show(this, "Select a detail first.", "Standard Details — Edit", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new EditDetailWindow(detail.DetailNumber, detail.Title, detail.Discipline) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        var (ok, message) = await _promoterRepo.SetDetailTitleDisciplineAsync(
            detail.DetailNumber, dlg.NewTitle, dlg.NewDiscipline, _userIdentity, dlg.Why);

        SetActivityMessage(message, ok ? BannerTone.Success : BannerTone.Error);
        if (!ok) { MessageBox.Show(this, message, "Standard Details — Edit", MessageBoxButton.OK, MessageBoxImage.Error); return; }
        await LoadDocumentsUiAsync();
    }

    private async void RetireDetail_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureCanApproveReject("retire a detail")) return;
        if (_promoterRepo == null) { MessageBox.Show(this, "KorStandards promoter is not configured.", "Standard Details — Retire", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (DocumentsGrid.SelectedItem is not DocumentRow { IsDetail: true } detail || string.IsNullOrWhiteSpace(detail.DetailNumber))
        {
            MessageBox.Show(this, "Select a detail first.", "Standard Details — Retire", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // The reason is required by detail.RetireDetail, not merely requested here. KOR-D-00003 was
        // retired by a hand-edit with no reason recorded and nobody can now say why.
        var dlg = new RetireDetailWindow(detail.DetailNumber, detail.Title) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        var (ok, message) = await _promoterRepo.RetireDetailAsync(detail.DetailNumber, dlg.Reason, _userIdentity);
        SetActivityMessage(message, ok ? BannerTone.Success : BannerTone.Error);
        if (!ok) { MessageBox.Show(this, message, "Standard Details — Retire", MessageBoxButton.OK, MessageBoxImage.Error); return; }
        await LoadDocumentsUiAsync();
    }

    private async void Reconcile_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureCanApproveReject("compare the catalogue with the model")) return;
        if (_korStandardsRepo == null) { MessageBox.Show(this, "KorStandards catalog is not configured.", "Standard Details — Reconcile", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (_masterPublishOptions is not { IsConfigured: true } options)
        {
            MessageBox.Show(this, "App.config must define StandardDetails.BridgeRoot before the catalogue can be compared with the model.", "Standard Details — Reconcile", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SetActivityMessage("Opening the authoring file on the Revit computer and comparing it with the catalogue. This can take a few minutes...", BannerTone.Info);
        try
        {
            var intake = new DetailIntake(new DrafterBridgeClient(options.BridgeRoot), options);
            var report = await DetailReconciler.CompareAsync(intake, _korStandardsRepo, TimeSpan.FromMinutes(5));

            SetActivityMessage(report.Headline, report.IsClean ? BannerTone.Success : BannerTone.Warning);
            MessageBox.Show(this, report.ToText(), "Standard Details — Reconcile", MessageBoxButton.OK,
                report.IsClean ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            SetActivityMessage("Reconcile could not read the model. Nothing was changed.", BannerTone.Error);
            Log.Warning(ex, "Standard Details: reconcile failed.");
            MessageBox.Show(this, ex is AuthoringFileException ? ex.Message : "The catalogue could not be read. Nothing was changed.",
                "Standard Details — Reconcile", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task PublishToMasterAsync()
    {
        if (_korStandardsRepo == null)
        {
            SetActivityMessage("KorStandards catalog is not configured.", BannerTone.Warning);
            MessageBox.Show(this, "KorStandards catalog is not configured.", "Standard Details - Publish to Master", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_masterPublishOptions is not { IsConfigured: true } options)
        {
            SetActivityMessage("Publish-to-master settings are incomplete.", BannerTone.Warning);
            MessageBox.Show(this, "App.config must define StandardDetails.AuthoringPath, StandardDetails.MasterPath, and StandardDetails.BridgeRoot.", "Standard Details - Publish to Master", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_promoterRepo == null)
        {
            // F24: the publisher refuses this too; said here before anything starts.
            SetActivityMessage("Publish to Master needs the KorStandards promoter connection. Nothing was published.", BannerTone.Warning);
            MessageBox.Show(this, MasterPublisher.NoPromoter, "Standard Details - Publish to Master", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(
            this,
            $"Rebuild MASTER from approved AUTHORING details?\n\nAUTHORING:\n{options.AuthoringPath}\n\nMASTER:\n{options.MasterPath}\n\n"
            + PublishConfirmChecks,
            "Standard Details - Publish to Master",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        // The band ends before each result box (a box over a moving bar reads as still working), and again in finally for
        // every other way out (EndLongRunning is idempotent).
        ShowLongRunning($"Publishing to MASTER: {PublishDuration}. Revit and the bridge are busy until it ends.");
        SetActivityMessage("Publishing approved details to MASTER...", BannerTone.Info);

        try
        {
            var bridge = new DrafterBridgeClient(options.BridgeRoot);
            var publisher = new MasterPublisher(
                bridge,
                _korStandardsRepo,
                options,
                _promoterRepo,
                message => Dispatcher.Invoke(() => SetActivityMessage(message, BannerTone.Info)));
            MasterPublishResult result;
            MasterPublishLayoutRefusal? leaveOut = null;
            var allowPdfCaptureFailures = false;
            while (true)
            {
                try
                {
                    result = await publisher.PublishAsync(TimeSpan.FromMinutes(15), _userIdentity, allowPdfCaptureFailures, leaveOut);
                    break;
                }
                catch (MasterPublishLayoutRefusedException ex) when (leaveOut is null)
                {
                    // F01 (audit 18 Dec): the office placements the connector cannot build are shown; "layoutSkipRefused" is sent only on a yes.
                    EndLongRunning();
                    var without = MessageBox.Show(this, ex.Message + "\n\n" + LayoutLeaveOutQuestion, "Standard Details - Office Sheets Cannot Be Built",
                        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                    if (without != MessageBoxResult.Yes || !EnsureCanPublishAction())
                    {
                        SetActivityMessage("Publish stopped: some office sheet placements cannot be built. Nothing was published.", BannerTone.Warning);
                        return;
                    }

                    leaveOut = ex.Refusal;
                    ShowLongRunning($"Publishing to MASTER: {PublishDuration}. Revit and the bridge are busy until it ends.");
                }
                catch (MasterPublishPdfCaptureException ex) when (!allowPdfCaptureFailures)
                {
                    EndLongRunning(); // review 5641: no busy band under the question
                    var publishAnyway = MessageBox.Show(
                        this,
                        ex.Message + "\n\nRetry and publish anyway, allowing incomplete PDF capture? Some stored PDFs may remain stale.",
                        "Standard Details - PDF Capture Incomplete",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning,
                        MessageBoxResult.No);
                    if (publishAnyway != MessageBoxResult.Yes || !EnsureCanPublishAction())
                    {
                        SetActivityMessage("Publish refused because PDF capture is incomplete. MASTER was not replaced.", BannerTone.Warning);
                        return;
                    }

                    allowPdfCaptureFailures = true;
                    ShowLongRunning($"Publishing to MASTER: {PublishDuration}. Revit and the bridge are busy until it ends.");
                }
            }

            if (result.NothingToPublish is { } nothing)
            {
                SetActivityMessage("Nothing to publish: the MASTER already holds the approved details and the office layout.", BannerTone.Info);
                EndLongRunning();
                MessageBox.Show(this, nothing, "Standard Details - Publish to Master", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // The Bluebeam tool sets follow the publish from the same approved list. Their failure is reported here and never undoes
            // or fails the publish: the MASTER is already replaced.
            SetActivityMessage("Published. Writing the Bluebeam tool sets beside the MASTER...", BannerTone.Info);
            // F13: a detail this publish could not capture (published anyway) keeps its old stored drawing: no tool for it, named.
            var bluebeam = await WriteBluebeamToolSetsAsync(options, (result.PdfCapture.NotCaptured ?? Array.Empty<string>()).ToHashSet(StringComparer.OrdinalIgnoreCase));
            var summary = BuildMasterPublishSummary(result) + "\n\n" + bluebeam.Summary();
            var clean = result.PdfCaptureComplete && result.BuildRecordFailure is null && bluebeam.Failure is null;

            SetActivityMessage($"Published MASTER: verified {result.MasterDetailCount} detail view(s); captured {result.PdfCapture.CapturedCount}/{result.PdfCapture.TargetCount} PDF(s)."
                + (result.PdfCaptureComplete ? "" : " PDF capture is incomplete; review failed details.")
                + (result.BuildRecordFailure is null ? "" : " The build was NOT recorded; read the summary.")
                + (bluebeam.Failure is null ? "" : " The Bluebeam tool sets were NOT updated; read the summary."),
                clean ? BannerTone.Success : BannerTone.Warning);
            EndLongRunning();
            MessageBox.Show(this, summary, "Standard Details - Publish to Master", MessageBoxButton.OK,
                clean ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (MasterPublishBindingRefusedException ex)
        {
            // F05 (audit 18 Dec): a renamed or deleted drawing stops the publish, named; a renamed one is offered its re-bind.
            SetActivityMessage($"Publish stopped: {ex.Refusals.Count} drawing(s) were renamed or deleted in the authoring file. Nothing was published.", BannerTone.Warning);
            Log.Warning("Standard Details: publish stopped by renamed or deleted bindings. {Refusals}", ex.Message);
            EndLongRunning();
            var reBindable = ex.Refusals.Where(r => r.CanReBind).ToList();
            if (reBindable.Count == 0 || _promoterRepo is null)
            {
                MessageBox.Show(this, ex.Message + "\n\n" + BindingRefusalAdvice, "Standard Details - Publish to Master Stopped", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (MessageBox.Show(this, ex.Message + "\n\n" + ReBindQuestion(reBindable, reBindable.Count < ex.Refusals.Count), "Standard Details - Publish to Master Stopped",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            var lines = new List<string>();
            foreach (var r in reBindable)
            {
                try
                {
                    var (ok, message) = await _promoterRepo.RecordOccurrenceAsync(r.DocumentName, r.ViewId, r.NameInFile!, r.KindInFile!, r.DetailNumber, _userIdentity, ReBindBasis);
                    lines.Add($"{r.DetailNumber}: {(ok ? $"re-bound to \"{r.NameInFile}\"" : "NOT re-bound - " + message)}");
                }
                catch (Exception rebindFailure)
                {
                    Log.Warning(rebindFailure, "Standard Details: re-bind of {DetailNumber} failed", r.DetailNumber);
                    lines.Add($"{r.DetailNumber}: NOT re-bound - {rebindFailure.Message}");
                }
            }

            MessageBox.Show(this, string.Join("\n", lines) + "\n\nNothing was published. Publish to Master again to publish with the drawings as they are now named.",
                "Standard Details - Re-bind", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (MasterPublishDriftException ex)
        {
            SetActivityMessage($"Publish stopped: the MASTER differs from the last build in {ex.Findings.Count} place(s). Nothing was published.", BannerTone.Warning);
            Log.Warning("Standard Details: publish stopped by the MASTER drift check. {Findings}", ex.Message);
            EndLongRunning();
            MessageBox.Show(this, BuildMasterDriftSummary(ex), "Standard Details - Publish to Master Stopped", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            SetActivityMessage("Publish to MASTER failed. Review the error before retrying.", BannerTone.Error);
            Log.Warning(ex, "Standard Details: publish to MASTER failed.");
            EndLongRunning();
            MessageBox.Show(this, ex.Message, "Standard Details - Publish to Master Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            EndLongRunning();
        }
    }

    /// <summary>F05: what the person is asked before the renamed drawings are re-bound (detail.RecordOccurrence, under the name each has now).</summary>
    internal static string ReBindQuestion(IReadOnlyList<MasterPublishBindingRefusal> reBindable, bool anyNotReBindable = false)
        => $"Re-bind {Plural(reBindable.Count, "detail")} to the view as it is now named in the authoring file?\n"
           + string.Join("\n", reBindable.Select(r => $"- {r.DetailNumber}: \"{r.BoundName}\" becomes \"{r.NameInFile}\""))
           + "\n\nAnswer No if a view was renamed by mistake: name it back in the authoring file, save it, then publish again."
           + (anyNotReBindable ? "\n" + BindingRefusalAdvice : "");

    internal const string BindingRefusalAdvice = "For a deleted drawing, or a renamed view that is not a drafting view or legend, use Add detail (or Reconcile) to bind the detail to the view that shows it now, then publish again.";

    /// <summary>F01: the question before a publish leaves the office placements it cannot build out of the MASTER's sheets.</summary>
    internal const string LayoutLeaveOutQuestion = "Publish without these placements? They are left off the MASTER's sheets, and each is named in the summary. "
        + "Answer No to fix them first (open the office sheet in Compose sheet, remove the detail and add it again).";

    /// <summary>F33: why Approve does nothing on a PC that cannot reach the Revit computer.</summary>
    internal const string ApprovalNeedsRevit = "Approving a detail reads its drawing on the Revit computer, so the approval names the drawing approved. "
        + "This PC is not set up to reach it (StandardDetails.BridgeRoot). Nothing was approved. Tell Ian.";

    internal const string ReBindBasis = "Re-bound at Publish to Master: the view was renamed in the authoring file (F05)";

    /// <summary>The four tool sets into the Bluebeam folder beside the MASTER's (BluebeamToolSets). Never throws: a failure is in the result.</summary>
    private async Task<BluebeamToolSetsResult> WriteBluebeamToolSetsAsync(StandardDetailsMasterPublishOptions options, IReadOnlySet<string>? stale = null)
    {
        string folder;
        try { folder = BluebeamToolSets.FolderBesideMaster(options.MasterPath); }
        catch (ArgumentException ex) { return new BluebeamToolSetsResult(options.MasterPath, null, Array.Empty<BluebeamToolSetWritten>(), ex.Message); }

        var source = BluebeamToolSetSource.From(_korStandardsRepo!);
        var result = await Task.Run(() => BluebeamToolSets.WriteFolderAsync(source, folder, stale));
        if (result.Failure is null) Log.Information("Standard Details: Bluebeam tool sets written. {Summary}", result.Summary());
        else Log.Warning("Standard Details: Bluebeam tool sets not written. {Summary}", result.Summary());
        return result;
    }

    private async void UpdateBluebeam_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureCanPublishAction()) return;
        if (_korStandardsRepo == null || _masterPublishOptions is not { IsConfigured: true } options)
        {
            MessageBox.Show(this, "Update Bluebeam tool sets needs the KorStandards catalogue and StandardDetails.MasterPath in App.config.",
                "Standard Details - Bluebeam tool sets", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        UpdateBluebeamMenuItem.IsEnabled = false;
        ShowLongRunning("Writing the four Bluebeam tool sets from the approved details: about a minute.");
        try
        {
            var result = await WriteBluebeamToolSetsAsync(options);
            SetActivityMessage(result.Failure is null ? $"Bluebeam tool sets written: {result.Files.Sum(f => f.Tools)} tool(s)." : "Bluebeam tool sets were NOT updated.",
                result.Failure is null ? BannerTone.Success : BannerTone.Warning);
            EndLongRunning();
            MessageBox.Show(this, result.Summary(), "Standard Details - Bluebeam tool sets", MessageBoxButton.OK,
                result.Failure is null ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        finally
        {
            UpdateBluebeamMenuItem.IsEnabled = true;
            EndLongRunning();
        }
    }

    /// <summary>
    /// "Add KOR details to my Bluebeam", for everyone: the sets this person lacks are imported with Bluebeam's own switch (Revu.exe /s
    /// /btximport, Revu 21 Deployment Guide), the ones they have that are older are replaced by the office's, both only once Bluebeam is
    /// closed: the button asks and waits, and changes nothing while it is open (BluebeamProfile).
    /// </summary>
    private void AddToMyBluebeam_Click(object sender, RoutedEventArgs e)
    {
        const string Caption = "Standard Details - Add KOR details to my Bluebeam";
        try
        {
            if (_masterPublishOptions is not { MasterPath.Length: > 0 } options)
            {
                MessageBox.Show(this, "StandardDetails.MasterPath is not set in App.config, so the office's tool sets cannot be found.", Caption, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var shared = BluebeamToolSets.FolderBesideMaster(options.MasterPath);
            var missing = BluebeamToolSets.Disciplines.Select(BluebeamToolSets.FileName).Where(f => !File.Exists(Path.Combine(shared, f))).ToList();
            if (missing.Count > 0)
            {
                MessageBox.Show(this, $"The office's tool sets are not in {shared} yet ({string.Join(", ", missing)}). They are written by Publish to Master.",
                    Caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (BluebeamProfile.Find() is not { } install)
            {
                MessageBox.Show(this, "Bluebeam Revu is not installed for you on this PC (no Revu.exe with a profile folder).", Caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var states = BluebeamProfile.Compare(shared, install.ProfileFolder);
            if (states.All(s => s.State == BluebeamSetState.Current))
            {
                MessageBox.Show(this, "Your Bluebeam already has the office's four KOR Standard Details tool sets, up to date.", Caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            while (BluebeamProfile.IsRunning())
            {
                var go = MessageBox.Show(this,
                    "Bluebeam is open. Save your work and close Bluebeam, then click OK.\n\nNothing is changed while Bluebeam is open: it keeps its tool sets in memory and would write over the update when it closes.",
                    Caption, MessageBoxButton.OKCancel, MessageBoxImage.Information);
                if (go != MessageBoxResult.OK) return;
                states = BluebeamProfile.Compare(shared, install.ProfileFolder);
            }

            var refreshed = BluebeamProfile.Refresh(states, BluebeamProfile.IsRunning);
            var toAdd = states.Where(s => s.State == BluebeamSetState.NotAdded).ToList();
            if (toAdd.Count > 0)
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(install.RevuExe, BluebeamProfile.ImportArguments(toAdd.Select(s => s.SharedPath)))
                {
                    UseShellExecute = false,
                });
            }

            Log.Information("Standard Details: Bluebeam sets for {User}: {Added} added, {Refreshed} refreshed, from {Shared}.", Environment.UserName, toAdd.Count, refreshed, shared);
            MessageBox.Show(this,
                (toAdd.Count > 0 ? $"Bluebeam is starting and adds {toAdd.Count} set(s): {string.Join(", ", toAdd.Select(s => BluebeamToolSets.SetTitle(s.Discipline)))}.\n" : "")
                + (refreshed > 0 ? $"{refreshed} set(s) you had were brought up to date.\n" : "")
                + "\nIn Bluebeam, open the Tool Chest panel and search a detail by its number.",
                Caption, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log.Warning(ex, "Standard Details: Add KOR details to my Bluebeam failed.");
            MessageBox.Show(this, ex.Message, Caption, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // Each timed once (walk 2, 8 Dec): Save layout 12:08:35-12:14:04 = 5.5 min on a freshly opened MASTER (a later run in the
    // same Revit session may be quicker); Publish to Master 10:12-10:32 = 20 min. Re-time and change here if they drift.
    internal const string SaveLayoutDuration = "about 5-6 minutes";
    internal const string PublishDuration = "about 20 minutes";

    /// <summary>F03 (audit 18 Dec): what the publish checks on the MASTER, exactly. It used to say "any edit made to it in Revit stops the
    /// publish", while only the standard sheets' viewports and titles are compared; every other edit saved into the MASTER is replaced.</summary>
    internal const string PublishConfirmChecks =
        "The MASTER is rebuilt from AUTHORING. Before that, the positions of the details and their titles on the standard sheets in the "
        + "MASTER are compared with what the last publish built: a difference there stops the publish (Save layout keeps a move). "
        + "ANY OTHER EDIT saved into the MASTER - a drawing, a note, a view off the sheets - is NOT checked and is replaced.\n\n"
        + "The MASTER file is read again just before it is replaced: if it was saved while the publish ran, it is not replaced.\n\n"
        + "The standard sheets are built from the office layout in the database, and the live MASTER file is replaced only after "
        + "verification succeeds.";

    private async void SaveLayout_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureCanPublishAction())
        {
            return;
        }

        if (_korStandardsRepo == null || _promoterRepo == null || _masterPublishOptions is not { IsConfigured: true } options)
        {
            MessageBox.Show(this, "Save layout needs the KorStandards catalogue and promoter connections and StandardDetails.MasterPath and StandardDetails.BridgeRoot in App.config.",
                "Standard Details - Save layout", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(
            this,
            $"Bring the layout of the MASTER back into the office sets?\n\nMASTER:\n{options.MasterPath}\n\n"
            + "Every catalogue viewport and title you moved on the MASTER in Revit (and saved) is written to the office sets, so the next "
            + "publish builds them where they are now. Nothing changes in Revit. Only moves are saved: a viewport added, removed or moved to "
            + "another sheet stops it, and nothing is written.\n\nSave layout takes " + SaveLayoutDuration + " (timed on a freshly opened MASTER).",
            "Standard Details - Save layout",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        SaveLayoutMenuItem.IsEnabled = false;
        // As in Publish: the band ends before each result box, and again in finally.
        ShowLongRunning($"Saving the MASTER's layout to the office sets: {SaveLayoutDuration}. Nothing changes in Revit.");
        SetActivityMessage("Saving the MASTER's layout to the office sets...", BannerTone.Info);
        try
        {
            var publisher = new MasterPublisher(new DrafterBridgeClient(options.BridgeRoot), _korStandardsRepo, options, _promoterRepo,
                message => Dispatcher.Invoke(() => SetActivityMessage(message, BannerTone.Info)));
            var result = await publisher.SaveLayoutAsync(TimeSpan.FromMinutes(15), _userIdentity);
            SetActivityMessage($"Saved layout: {result.Plan.Changed} placement(s) on {result.Plan.Sheets.Count} sheet(s); build {result.BuildId} recorded.", BannerTone.Success);
            EndLongRunning();
            MessageBox.Show(this, BuildSaveLayoutSummary(result), "Standard Details - Save layout", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (MasterLayoutSaveRefusedException ex)
        {
            SetActivityMessage($"Save layout stopped: {ex.Refusals.Count} edit(s) on the MASTER are not moves. Nothing was saved.", BannerTone.Warning);
            Log.Warning("Standard Details: Save layout refused. {Refusals}", ex.Message);
            EndLongRunning();
            MessageBox.Show(this, BuildListSummary(MasterLayoutSaveRefusedException.Instruction, ex.Refusals), "Standard Details - Save layout Stopped",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            SetActivityMessage("Save layout failed. Review the error before retrying.", BannerTone.Error);
            Log.Warning(ex, "Standard Details: Save layout failed.");
            EndLongRunning();
            MessageBox.Show(this, ex.Message, "Standard Details - Save layout Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SaveLayoutMenuItem.IsEnabled = true;
            EndLongRunning();
        }
    }

    /// <summary>Save layout's result for the message box: what was read, what moved (up to 40 named; all are in the log), the build.</summary>
    internal static string BuildSaveLayoutSummary(MasterLayoutSaveResult result)
    {
        var heading = $"Read {result.Read.Count} catalogue viewport(s) from the MASTER; office sets hold {result.Plan.Office}. "
            + (result.Plan.Changed == 0
                ? "Nothing had moved: the office sets already match the MASTER."
                : $"Saved {result.Plan.Changed} moved placement(s) on {result.Plan.Sheets.Count} sheet(s).")
            + $" Recorded as build {result.BuildId}, so the next publish's check compares the MASTER with it.";
        Log.Information("Standard Details: Save layout build {Build}. {Changes}", result.BuildId, string.Join("; ", result.Plan.Changes));
        return BuildListSummary(heading, result.Plan.Changes);
    }

    /// <summary>A heading and its items, at most 40 shown (a message box cannot scroll); the rest are counted.</summary>
    internal static string BuildListSummary(string heading, IReadOnlyList<string> items)
    {
        const int shown = 40;
        var text = new StringBuilder();
        text.AppendLine(heading);
        if (items.Count > 0) text.AppendLine();
        foreach (var item in items.Take(shown))
            text.AppendLine($"- {item}");
        if (items.Count > shown)
            text.AppendLine($"... and {items.Count - shown} more (all are in the app log).");
        return text.ToString().TrimEnd();
    }

    /// <summary>The drift check's stop, for the message box: the instruction, counts by kind, then the findings. A message box
    /// cannot scroll, so past 40 the rest are counted here and every one is in the log (the exception's message lists all).</summary>
    internal static string BuildMasterDriftSummary(MasterPublishDriftException drift)
    {
        const int shown = 40;
        var text = new StringBuilder();
        text.AppendLine(MasterPublishDriftException.Instruction);
        text.AppendLine();
        text.AppendLine($"Compared with build {drift.LastBuild.Id} ({drift.LastBuild.Kind}, {drift.LastBuild.BuiltAtUtc:yyyy-MM-dd HH:mm} UTC, by {drift.LastBuild.BuiltBy}): "
            + $"{drift.Findings.Count} difference(s) - "
            + string.Join(", ", drift.Findings.GroupBy(f => f.Kind).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}")) + ".");
        text.AppendLine();
        foreach (var finding in drift.Findings.Take(shown))
            text.AppendLine($"- {finding.Describe()}");
        if (drift.Findings.Count > shown)
            text.AppendLine($"- ... {drift.Findings.Count - shown} more; every difference is listed in the Operations log.");
        return text.ToString();
    }

    internal static string BuildMasterPublishSummary(MasterPublishResult result)
    {
        if (result.NothingToPublish is { } nothing)
            return nothing;
        var text = new StringBuilder();
        text.AppendLine("MASTER publish completed.");
        text.AppendLine();
        // Leads the summary: the MASTER is replaced but the next publish's drift check has nothing current to compare with.
        if (result.BuildRecordFailure is { } recordFailure)
        {
            text.AppendLine("WARNING - THE BUILD WAS NOT RECORDED:");
            text.AppendLine(recordFailure);
            text.AppendLine();
        }

        if (result.LayoutLeftOut is { Count: > 0 } leftOut)
        {
            // F01: what the person agreed to leave out, every one named.
            text.AppendLine($"OFFICE PLACEMENTS LEFT OFF THE SHEETS (you agreed): {leftOut.Count}");
            foreach (var row in leftOut) text.AppendLine($"- {row}");
            text.AppendLine();
        }

        if (result.SheetBuild is { } sheets)
        {
            text.AppendLine(sheets.CheckSkippedByHash
                ? $"MASTER unchanged since build {sheets.CheckedAgainstBuildId} ({sheets.CheckedAgainstKind}): its file hash equals the one recorded, so it was not opened in Revit to be checked."
                : $"MASTER checked against build {sheets.CheckedAgainstBuildId} ({sheets.CheckedAgainstKind}): "
                    + $"{sheets.CheckedPlacements} placement(s) compared, {sheets.CheckFindings} difference(s).");
            text.AppendLine($"Standard sheets built from the office layout: {sheets.LayoutPlacements} placement(s) on {sheets.LayoutSheets} sheet(s); {sheets.BuiltPlacements} read back.");
            text.AppendLine(sheets.Moves.Count == 0
                ? "Changes to the sheets: none (they already matched the layout)."
                : "Changes to the sheets: " + string.Join(", ", sheets.ActionCounts.Select(x => $"{x.Action} {x.Count}")) + ".");
            if (sheets.Findings.Count > 0)
                text.AppendLine("Differences the build resolved: " + string.Join(", ", sheets.Findings.GroupBy(f => f.Kind)
                    .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}")) + ".");
            if (sheets.RecordedBuildId is { } buildId)
                text.AppendLine($"Recorded as build {buildId}.");
            foreach (var move in sheets.Moves.Take(20))
                text.AppendLine($"- {move.Describe()}");
            if (sheets.Moves.Count > 20)
                text.AppendLine($"- ... {sheets.Moves.Count - 20} more");
            text.AppendLine();
        }

        text.AppendLine($"Approved details: {result.ApprovedCount}");
        text.AppendLine($"AUTHORING KOR-D views: {result.AuthoringDetailCount}");
        text.AppendLine($"Removed non-approved KOR-D views: {result.RemovedViews.Count}");
        text.AppendLine($"MASTER KOR-D views after verification: {result.MasterDetailCount}");
        text.AppendLine($"Verified: {result.Verified}");
        text.AppendLine($"Previous MASTER backup: {result.BackupPath ?? "None (first publish)"}");
        if (result.TempBackups is { } tempBackups)
        {
            text.AppendLine($"Revit backups of the temporary file removed beside the MASTER: {tempBackups.Deleted.Count}"
                + (tempBackups.Deleted.Count == 0 ? "" : $" ({string.Join(", ", tempBackups.Deleted)})"));
            foreach (var failure in tempBackups.Failures)
                text.AppendLine($"- NOT removed: {failure}");
        }
        text.AppendLine($"PDF capture complete: {result.PdfCaptureComplete}");
        text.AppendLine($"PDFs captured: {result.PdfCapture.CapturedCount} of {result.PdfCapture.TargetCount}");
        text.AppendLine($"PDFs skipped: {result.PdfCapture.SkippedCount}");
        text.AppendLine($"PDF capture failures: {result.PdfCapture.FailedCount}");
        if (result.SheetCapture is { } sheetCapture)
        {
            // F06: the built sheets' own PDFs, stored with the details.
            text.AppendLine($"Sheet PDFs captured: {sheetCapture.Captured.Count}");
            if (sheetCapture.NotInCatalogue.Count > 0)
                text.AppendLine($"Built sheets that are not catalogue sheets, so their PDF was not stored: {string.Join(", ", sheetCapture.NotInCatalogue)}");
        }

        if (result.RemovedViews.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("Removed:");
            foreach (var view in result.RemovedViews.Take(20))
            {
                text.AppendLine($"- {view.DetailNumber} ({view.ViewId}) {view.ViewName}");
            }

            if (result.RemovedViews.Count > 20)
            {
                text.AppendLine($"- ... {result.RemovedViews.Count - 20} more");
            }
        }

        if (result.ApprovedMissingFromAuthoring.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("Approved but not found in AUTHORING:");
            foreach (var detailNumber in result.ApprovedMissingFromAuthoring.Take(20))
            {
                text.AppendLine($"- {detailNumber}");
            }

            if (result.ApprovedMissingFromAuthoring.Count > 20)
            {
                text.AppendLine($"- ... {result.ApprovedMissingFromAuthoring.Count - 20} more");
            }
        }

        if (result.PdfCapture.Failures.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("PDF capture issues:");
            foreach (var failure in result.PdfCapture.Failures)
            {
                text.AppendLine($"- {failure}");
            }

        }

        return text.ToString();
    }

    private void Registers_Click(object sender, RoutedEventArgs e)
    {
        if (_repo == null || _korStandardsRepo == null)
        {
            MessageBox.Show(this, "KorStandards catalog is not configured; the registers are unavailable.", "Standard Details — Registers", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new RegistersWindow(_korStandardsRepo, _repo, _promoterRepo, _policy?.CanApproveOrReject() == true, _userIdentity, _masterPublishOptions) { Owner = this };
        dlg.ShowDialog();
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        if (VersionsGrid.SelectedItem is not VersionRow version) { SetActivityMessage("Select a revision to open its file.", BannerTone.Info); MessageBox.Show(this, "Select a version first.", "Standard Details — Open File", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (_fileStore == null) return;
        // A published, detail-linked revision opens stamped TYPICAL + its KOR-D number.
        var linkedDetailNumber = (DocumentsGrid.SelectedItem as DocumentRow)?.DetailNumber;
        var result = _fileStore.OpenVersionFile(version.StoragePath, version.Status, version.StatusText, linkedDetailNumber);
        if (result.FileMissing) { SetActivityMessage("File could not be opened because it is missing from storage.", BannerTone.Warning); MessageBox.Show(this, "File not found in storage.", "Standard Details — Open File", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        SetActivityMessage(string.IsNullOrWhiteSpace(result.Note) ? $"Opened file '{version.OriginalFileName}'." : result.Note, string.IsNullOrWhiteSpace(result.Note) ? BannerTone.Success : BannerTone.Warning);
    }

    private async void Submit_Click(object sender, RoutedEventArgs e) { if (!EnsureCanContribute("submit versions")) return; await SubmitSelectedVersionAsync(StatusDraft, StatusSubmitted, true); }
    private async void Approve_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureCanApproveReject("approve")) return;
        if (DocumentsGrid.SelectedItem is DocumentRow { IsDetail: true } detail) { await DecideSelectedDetailAsync(detail, "human-confirmed", "Approve"); return; }
        if (DocumentsGrid.SelectedItem is DocumentRow { IsPart: true } part) { await DecideSelectedComponentAsync(part, "human-confirmed", "Approve"); return; }
        await DecideSelectedVersionAsync(StatusApproved, 1);
    }

    private async void Reject_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureCanApproveReject("reject")) return;
        if (DocumentsGrid.SelectedItem is DocumentRow { IsDetail: true } detail) { await DecideSelectedDetailAsync(detail, "rejected", "Reject"); return; }
        if (DocumentsGrid.SelectedItem is DocumentRow { IsPart: true } part) { await DecideSelectedComponentAsync(part, "rejected", "Reject"); return; }
        await DecideSelectedVersionAsync(StatusRejected, 2);
    }

    private async void DetailTypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady || _syncingTypeUi)
        {
            return;
        }

        if (DocumentsGrid.SelectedItem is not DocumentRow { IsDetail: true } detail)
        {
            return;
        }

        DetailTypeSavedText.Visibility = Visibility.Collapsed;

        if (!EnsureCanApproveReject("classify details"))
        {
            SetDetailTypeControl(detail, true);
            return;
        }

        if (_promoterRepo == null)
        {
            SetActivityMessage("KorStandards promoter is not configured.", BannerTone.Warning);
            MessageBox.Show(this, "KorStandards promoter is not configured (App.config: KorStandardsPromoterDb).", "Standard Details - Detail Type", MessageBoxButton.OK, MessageBoxImage.Warning);
            SetDetailTypeControl(detail, true);
            return;
        }

        var detailType = SelectedDetailTypeValue(DetailTypeCombo);
        var typeFields = DetailTypeFields(detailType);
        if (string.Equals(detail.Kind, typeFields.Kind, StringComparison.OrdinalIgnoreCase) && detail.IsSheet == typeFields.IsSheet)
        {
            return;
        }

        try
        {
            var (ok, message) = await _promoterRepo.SetDetailTypeAsync(detail.DetailNumber, detailType, _userIdentity, "Type set in Operations Standard Details");
            if (!ok)
            {
                SetActivityMessage(message, BannerTone.Error);
                MessageBox.Show(this, message, "Standard Details - Detail Type", MessageBoxButton.OK, MessageBoxImage.Error);
                SetDetailTypeControl(detail, true);
                return;
            }

            SetActivityMessage(message, BannerTone.Success);
            var detailNumber = detail.DetailNumber;
            if (typeFields.IsSheet != _sheetsMode || _partsMode)
            {
                _partsMode = false;
                _sheetsMode = typeFields.IsSheet;
                DetailsTab.IsChecked = !typeFields.IsSheet;
                SheetsTab.IsChecked = typeFields.IsSheet;
                ListIdColumn.Header = _sheetsMode ? "SHEET" : "DETAIL #";
                ListGroupColumn.Header = _sheetsMode ? "COLLECTION" : "DISCIPLINE";
                KindFilterCombo.IsEnabled = true;
                ApplyCatalogModeLayout(null);
            }

            await LoadDocumentsUiAsync();
            var refreshed = _documentSnapshot.FirstOrDefault(x => x.IsDetail && string.Equals(x.DetailNumber, detailNumber, StringComparison.OrdinalIgnoreCase));
            if (refreshed is not null)
            {
                DocumentsGrid.SelectedItem = refreshed;
                ScrollToRow(refreshed);
            }

            DetailTypeSavedText.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            SetActivityMessage("Detail type update failed. No changes were committed.", BannerTone.Error);
            Log.Warning(ex, "Standard Details: detail type update failed for {DetailNumber}.", detail.DetailNumber);
            MessageBox.Show(this, ex.Message, "Standard Details - Detail Type", MessageBoxButton.OK, MessageBoxImage.Error);
            SetDetailTypeControl(detail, true);
        }
    }

    private async void OpenSheetPdf_Click(object sender, RoutedEventArgs e)
    {
        if (_openingCatalogPdf || _exportingCad)
        {
            return;
        }

        if (DocumentsGrid.SelectedItem is not DocumentRow { IsDetail: true } detail)
        {
            MessageBox.Show(this, "Select a detail or sheet first.", "Standard Details - Open PDF", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_korStandardsRepo is null)
        {
            SetActivityMessage("KorStandards catalog is not configured.", BannerTone.Warning);
            MessageBox.Show(this, "KorStandards catalog is not configured.", "Standard Details - Open PDF", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var options = _masterPublishOptions ?? new StandardDetailsMasterPublishOptions("", "", "");
        var bridgeRoot = string.IsNullOrWhiteSpace(options.BridgeRoot) ? "." : options.BridgeRoot;
        _openingCatalogPdf = true;
        OpenSheetPdfButton.IsEnabled = false;
        ExportCadButton.IsEnabled = false;
        OpenSheetPdfButtonText.Text = "Generating…";
        try
        {
            SetActivityMessage($"Generating PDF for {detail.DetailNumber}...", BannerTone.Info);
            var composer = new StandardDetailsSheetComposer(new DrafterBridgeClient(bridgeRoot), options);
            await composer.OpenDetailPdfAsync(PdfItem(detail), detail.IsSheet, _korStandardsRepo, TimeSpan.FromMinutes(5));
            SetActivityMessage($"Opened PDF for {detail.DetailNumber}.", BannerTone.Success);
        }
        catch (Exception ex)
        {
            SetActivityMessage("Catalog PDF could not be opened.", BannerTone.Error);
            Log.Warning(ex, "Standard Details: catalog PDF open failed for {DetailNumber}.", detail.DetailNumber);
            ShowScrollableMessage("Standard Details - Open PDF Failed", ex.Message, MessageBoxImage.Error);
        }
        finally
        {
            _openingCatalogPdf = false;
            OpenSheetPdfButtonText.Text = "Open PDF";
            UpdateActionStates();
            SetActivityMessage("Ready.", BannerTone.Info);
        }
    }

    /// <summary>
    /// The whole filtered list as ONE PDF for Bluebeam markup, built from the store at the moment of the
    /// click. Never saved anywhere but the viewer's temp folder, so there is no package to keep current:
    /// every engineer who clicks gets the set as it is right now. Decisions still go through Approve /
    /// Reject here; the marked-up PDF is what the gatekeeper works from in Revit.
    /// </summary>
    private async void OpenReviewSet_Click(object sender, RoutedEventArgs e)
    {
        var rows = _documentSnapshot.Where(x => x.IsDetail).ToList();
        if (rows.Count == 0)
        {
            MessageBox.Show(this, "Nothing to open: this list has no details or sheets. Parts carry no PDF art.", "Standard Details - Open list as PDF", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var tab = _sheetsMode ? "Sheets" : "Details";
        var discipline = _showPicked ? "Picked" : _selectedDiscipline ?? "All";
        var filter = _showPicked ? "the picked items, in the order ticked" : string.Join(" · ", new[]
        {
            _selectedDiscipline ?? "All disciplines",
            _selectedKind ?? "all types",
            string.IsNullOrWhiteSpace(SearchBox.Text) ? "" : $"search \"{SearchBox.Text.Trim()}\""
        }.Where(x => !string.IsNullOrWhiteSpace(x)));
        await OpenAsOnePdfAsync(OpenReviewSetButton, OpenReviewSetButtonText, rows, $"KOR Standard Details — {tab} — {discipline}", filter, $"ReviewSet-{tab}-{discipline}", cover: true);
    }

    /// <summary>These rows as one PDF, for Open list as PDF (with its cover) and Make PDF (straight to the drawings). One at a time:
    /// both buttons are off until it has opened.</summary>
    private async Task OpenAsOnePdfAsync(Button button, TextBlock label, IReadOnlyList<DocumentRow> rows, string title, string filter, string fileName, bool cover)
    {
        if (_openingReviewSet || rows.Count == 0)
        {
            return;
        }

        var name = label.Text;
        var what = cover ? "review set" : "PDF";
        if (_korStandardsRepo is null)
        {
            SetActivityMessage("KorStandards catalog is not configured.", BannerTone.Warning);
            MessageBox.Show(this, "KorStandards catalog is not configured.", $"Standard Details - {name}", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _openingReviewSet = true;
        OpenReviewSetButton.IsEnabled = MakePdfButton.IsEnabled = false;
        button.MinWidth = button.ActualWidth; // its shorter words must not let the row over the list close up and open again
        label.Text = "Building…";
        try
        {
            var items = new List<ReviewSetItem>(rows.Count);
            foreach (var row in rows)
            {
                var (pdf, capturedAtUtc) = await _korStandardsRepo.LoadRenderedPdfAndDateAsync("detail", row.DetailNumber);
                items.Add(PdfItem(row) with { Pdf = pdf, CapturedAtUtc = capturedAtUtc });
                if (items.Count % 25 == 0 || items.Count == rows.Count)
                {
                    SetActivityMessage($"Building {what}… {items.Count} of {rows.Count}", BannerTone.Info);
                    label.Text = $"{items.Count} of {rows.Count}";
                }
            }

            var spec = new ReviewSetSpec(title, filter, _userIdentity, DateTime.UtcNow, items, Cover: cover);
            var result = await Task.Run(() => ReviewSetComposer.BuildWithReport(spec));
            var bytes = result.Pdf;
            var path = StandardDetailsSheetComposer.CopyPdfBytesToTempAndOpen(bytes, fileName);
            var missing = result.ArtIssues.Count;
            var opened = cover ? $"{items.Count} detail(s)" : Counted(items.Count(x => !x.IsSheet), items.Count(x => x.IsSheet));
            SetActivityMessage(
                missing == 0
                    ? $"Opened {opened} as one PDF."
                    : $"Opened {opened} as one PDF; {missing} had missing or unreadable art (placeholder pages): {string.Join(", ", result.ArtIssues.Select(x => x.DetailNumber))}.",
                missing == 0 ? BannerTone.Success : BannerTone.Warning);
            Log.Information("Standard Details: {What} opened, {Count} details, {Missing} without art, {Path}", what, items.Count, missing, path);
        }
        catch (Exception ex)
        {
            SetActivityMessage($"{(cover ? "Review set" : "The PDF")} could not be built.", BannerTone.Error);
            Log.Warning(ex, "Standard Details: {What} failed.", what);
            ShowScrollableMessage($"Standard Details - {name}", ex.Message, MessageBoxImage.Error);
        }
        finally
        {
            _openingReviewSet = false;
            label.Text = name;
            button.ClearValue(MinWidthProperty);
            OpenReviewSetButton.IsEnabled = MakePdfButton.IsEnabled = true;
        }
    }

    /// <summary>What a detail's PDF page says of it. The drawing and its date are read when the page is made, not taken from the list.</summary>
    private static ReviewSetItem PdfItem(DocumentRow row)
        => new(row.DetailNumber, row.Title, row.IsSheet ? row.ViewGroup : row.Discipline, row.IsSheet ? "sheet" : row.Kind, row.ShowsStatus ? row.StatusLabel : row.NotReadyText, null);

    private void ShowScrollableMessage(string title, string message, MessageBoxImage icon)
    {
        _ = icon;
        var dialog = new Window
        {
            Owner = this,
            Title = title,
            Width = 760,
            Height = 360,
            MinWidth = 560,
            MinHeight = 260,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.CanResize
        };

        var grid = new Grid { Margin = new Thickness(16) };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var text = new TextBox
        {
            Text = string.IsNullOrWhiteSpace(message) ? "The PDF could not be opened." : message,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(8)
        };
        Grid.SetRow(text, 0);
        grid.Children.Add(text);

        var okButton = new Button
        {
            Content = "OK",
            Width = 90,
            Height = 30,
            IsDefault = true,
            IsCancel = true,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        okButton.Click += (_, _) => dialog.Close();
        Grid.SetRow(okButton, 1);
        grid.Children.Add(okButton);

        dialog.Content = grid;
        dialog.ShowDialog();
    }

    private async Task DecideSelectedDetailAsync(DocumentRow detail, string toConfidence, string verb)
    {
        if (_promoterRepo == null) { MessageBox.Show(this, "KorStandards promoter is not configured (App.config: KorStandardsPromoterDb).", "Standard Details — Approval", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (string.IsNullOrWhiteSpace(detail.DetailNumber)) return;
        // Build 3 (#156970): a Reject asks why (required); the reason goes into DetailHistory.Basis. The reason box is the confirmation.
        string? reason = null;
        if (toConfidence == "rejected")
        {
            if ((reason = _askRejectReason($"{detail.DetailNumber} — {detail.Title}")) is null) return;
        }
        else if (MessageBox.Show(this, $"{verb} {detail.DetailNumber} — {detail.Title}?" + Environment.NewLine + Environment.NewLine + $"Sets its confidence to '{toConfidence}' in KorStandards, journaled to DetailHistory.", $"Standard Details — {verb}", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        try
        {
            // F33 (audit 18 Dec, db 210): approving a detail names the drawing approved - read on the Revit computer first; without it, no approval.
            // N01: through the one signer the Registers and the outbox also use (StandardDetailsSheetComposer.SignApprovalAsync).
            if (StandardDetailsSheetComposer.ApprovalNeedsSignature(toConfidence, detail.IsSheet) && _masterPublishOptions is { IsConfigured: true } && _korStandardsRepo is not null)
                SetActivityMessage($"Reading the drawing of {detail.DetailNumber} on the Revit computer...", BannerTone.Info);
            var (signature, refusal) = await StandardDetailsSheetComposer.SignApprovalAsync(detail.DetailNumber, toConfidence, detail.IsSheet,
                _masterPublishOptions, _korStandardsRepo, TimeSpan.FromMinutes(5));
            if (refusal is not null)
            {
                MessageBox.Show(this, refusal, $"Standard Details — {verb}", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var basis = reason is null ? $"Set to {toConfidence} in Standard Details by {_userIdentity}" : RejectReason.Basis("Standard Details", _userIdentity, reason);
            var (ok, message) = await _promoterRepo.PromoteAsync(detail.DetailNumber, toConfidence, basis, _userIdentity, signature);
            if (!ok)
            {
                SetActivityMessage(message, BannerTone.Error);
                MessageBox.Show(this, message, $"Standard Details — {verb}", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            SetActivityMessage(message, BannerTone.Success);
            await LoadDocumentsUiAsync();
        }
        catch (Exception ex)
        {
            SetActivityMessage("Approval failed. No changes were committed.", BannerTone.Error);
            Log.Warning(ex, "Standard Details: detail promotion failed for {DetailNumber}.", detail.DetailNumber);
            MessageBox.Show(this, ex.Message, $"Standard Details — {verb}", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // Parts approve/reject through the SAME confidence ladder as details — detail.PromoteComponent,
    // keyed on family + type, journaled to ComponentHistory.
    private async Task DecideSelectedComponentAsync(DocumentRow part, string toConfidence, string verb)
    {
        if (_promoterRepo == null) { MessageBox.Show(this, "KorStandards promoter is not configured (App.config: KorStandardsPromoterDb).", "Standard Details — Approval", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (string.IsNullOrWhiteSpace(part.FamilyName)) return;
        var label = string.IsNullOrWhiteSpace(part.TypeName) ? part.FamilyName : $"{part.FamilyName} / {part.TypeName}";
        string? reason = null; // build 3: a Reject asks why; the reason goes into ComponentHistory's Basis
        if (toConfidence == "rejected")
        {
            if ((reason = _askRejectReason(label)) is null) return;
        }
        else if (MessageBox.Show(this, $"{verb} {label}?" + Environment.NewLine + Environment.NewLine + $"Sets its confidence to '{toConfidence}' in KorStandards, journaled to ComponentHistory.", $"Standard Details — {verb}", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        try
        {
            var basis = reason is null ? $"Set to {toConfidence} in Standard Details by {_userIdentity}" : RejectReason.Basis("Standard Details", _userIdentity, reason);
            var (ok, message) = await _promoterRepo.PromoteComponentAsync(part.FamilyName, part.TypeName, toConfidence, basis, _userIdentity);
            if (!ok)
            {
                SetActivityMessage(message, BannerTone.Error);
                MessageBox.Show(this, message, $"Standard Details — {verb}", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            SetActivityMessage(message, BannerTone.Success);
            await LoadDocumentsUiAsync();
        }
        catch (Exception ex)
        {
            SetActivityMessage("Approval failed. No changes were committed.", BannerTone.Error);
            Log.Warning(ex, "Standard Details: component promotion failed for {Family}/{Type}.", part.FamilyName, part.TypeName);
            MessageBox.Show(this, ex.Message, $"Standard Details — {verb}", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void Publish_Click(object sender, RoutedEventArgs e) { if (!EnsureCanPublishAction()) return; await PublishSelectedVersionAsync(); }

    private async void DeleteRecord_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureCanContribute("delete document records")) return;
        if (DocumentsGrid.SelectedItem is not DocumentRow doc) { SetActivityMessage("Select a document record first.", BannerTone.Info); MessageBox.Show(this, "Select a document record first.", "Standard Details — Delete Record", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (MessageBox.Show(this, $"Delete record '{doc.Title}' and all associated revisions?\n\nThis cannot be undone.", "Standard Details — Delete Record", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        if (MessageBox.Show(this, "Final confirmation: this will permanently remove record metadata, revision history, and approval/publication history.", "Standard Details — Confirm Permanent Delete", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        StandardDetailsDeleteResult result;
        try { if (_repo == null) return; result = await _repo.DeleteRecordAsync(doc.DocumentId, doc.Title, _actorUserId); }
        catch (Exception ex) { SetActivityMessage("Delete failed. No changes were committed.", BannerTone.Error); MessageBox.Show(this, ex.Message, "Standard Details — Delete Record Failed", MessageBoxButton.OK, MessageBoxImage.Error); return; }
        if (result.EntityMissing) { SetActivityMessage("Selected record no longer exists. Refreshing list.", BannerTone.Warning); MessageBox.Show(this, "Selected record no longer exists.", "Standard Details — Delete Record", MessageBoxButton.OK, MessageBoxImage.Warning); await LoadDocumentsUiAsync(); return; }
        _fileStore?.DeleteFiles(result.DeletedStoragePaths); await LoadDocumentsUiAsync(); VersionsGrid.ItemsSource = null; SetActivityMessage($"Record '{doc.Title}' was deleted.", BannerTone.Success);
    }

    private async Task SubmitSelectedVersionAsync(byte expected, byte next, bool writeAudit)
    {
        if (VersionsGrid.SelectedItem is not VersionRow v) { SetActivityMessage("Select a revision first.", BannerTone.Info); MessageBox.Show(this, "Select a version first.", "Standard Details — Status", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (_repo == null) return;
        var result = await _repo.UpdateStatusAsync(v.DocumentVersionId, v.DocumentId, v.RowVersion, _actorUserId, expected, next, writeAudit);
        if (result.RowsAffected == 0) { await HandleStateChangeFailureAsync(v.DocumentId, result, expected, "Status", "Selected version is not in the expected state for this action.", "This action is not available for the selected revision status."); return; }
        await LoadVersionsUiAsync(v.DocumentId); SetActivityMessage(next == StatusSubmitted ? "Revision submitted for approval." : $"Revision moved to {ToStatusText(next)}.", BannerTone.Success);
    }

    private async Task DecideSelectedVersionAsync(byte targetStatus, int decision)
    {
        if (VersionsGrid.SelectedItem is not VersionRow v) { SetActivityMessage("Select a revision first.", BannerTone.Info); MessageBox.Show(this, "Select a version first.", "Standard Details — Approval", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (_repo == null) return;
        string? reason = null; // build 3: a Reject asks why; the reason goes into ApprovalRecords.Comment
        if (decision != 1 && (reason = _askRejectReason(DocumentsGrid.SelectedItem is DocumentRow { Title.Length: > 0 } doc ? $"revision {v.VersionLabel} of {doc.Title}" : $"revision {v.VersionLabel}")) is null) return;
        StandardDetailsStateChangeResult result;
        try
        {
            result = await _repo.DecideAsync(v.DocumentVersionId, v.DocumentId, v.RowVersion, _actorUserId, Environment.UserName, targetStatus, decision,
                reason is null ? null : RejectReason.VersionComment(reason));
            if (result.RowsAffected == 0) { await HandleStateChangeFailureAsync(v.DocumentId, result, StatusSubmitted, "Approval", "Approve/Reject requires Submitted status.", "Approve/Reject is only available when status is Submitted."); return; }
        }
        catch (SqlException ex)
        {
            SetActivityMessage("Approval failed. No changes were committed.", BannerTone.Error);
            Log.Warning(ex, "Standard Details: approval decision failed for document version {DocumentVersionId}.", v.DocumentVersionId);
            MessageBox.Show(this, "Approval failed. No changes were committed.", "Standard Details - Approval", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        catch (Exception ex)
        {
            SetActivityMessage("Approval failed. No changes were committed.", BannerTone.Error);
            Log.Warning(ex, "Standard Details: approval decision failed for document version {DocumentVersionId}.", v.DocumentVersionId);
            MessageBox.Show(this, "Approval failed. No changes were committed.", "Standard Details - Approval", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        await LoadVersionsUiAsync(v.DocumentId);
        if (decision != 1)
        {
            SetActivityMessage("Revision rejected.", BannerTone.Success);
            return;
        }

        try
        {
            var promotionSummary = await ProcessPendingPromotionsAsync();
            var tone = promotionSummary.Contains("failed", StringComparison.OrdinalIgnoreCase) || promotionSummary.Contains("not configured", StringComparison.OrdinalIgnoreCase)
                ? BannerTone.Warning
                : BannerTone.Success;
            SetActivityMessage($"Revision approved. {promotionSummary}", tone);
        }
        catch (Exception ex)
        {
            SetActivityMessage("Revision approved, but promotion processing failed. Review the Promotion Queue.", BannerTone.Warning);
            Log.Warning(ex, "Standard Details: promotion processing failed after approval.");
        }
    }

    private async Task<string> ProcessPendingPromotionsAsync()
    {
        if (_repo == null)
        {
            return "Promotion queue is unavailable.";
        }

        if (_promoterRepo == null)
        {
            return "Promotion not configured; pending requests remain in queue.";
        }

        var pending = await _repo.LoadPendingOutboxAsync();
        var processed = 0;
        var failed = 0;

        foreach (var row in pending)
        {
            try
            {
                var requestedBy = string.IsNullOrWhiteSpace(row.RequestedByUserName) ? "operations" : row.RequestedByUserName!;
                var basis = $"Approved in Operations Standard Details by {requestedBy}";
                // N01 (audit 18 Dec): an approval from the outbox names the drawing it approves, through the same signer as Approve;
                // without a signature the row fails with the reason and nothing is approved.
                var isSheet = StandardDetailsSheetComposer.ApprovalNeedsSignature(row.TargetConfidence, isSheet: false)
                    && _korStandardsRepo is not null && await _korStandardsRepo.IsSheetAsync(row.DetailNumber);
                var (signature, refusal) = await StandardDetailsSheetComposer.SignApprovalAsync(row.DetailNumber, row.TargetConfidence, isSheet,
                    _masterPublishOptions, _korStandardsRepo, TimeSpan.FromMinutes(5));
                if (refusal is not null)
                {
                    await _repo.MarkOutboxFailedAsync(row.PromotionOutboxId, refusal);
                    failed++;
                    continue;
                }

                var result = await _promoterRepo.PromoteAsync(row.DetailNumber, row.TargetConfidence, basis, requestedBy, signature);
                if (result.ok)
                {
                    await _repo.MarkOutboxDoneAsync(row.PromotionOutboxId, result.message);
                    processed++;
                }
                else
                {
                    await _repo.MarkOutboxFailedAsync(row.PromotionOutboxId, result.message);
                    failed++;
                }
            }
            catch (Exception ex)
            {
                failed++;
                Log.Warning(ex, "Standard Details: promotion outbox row {PromotionOutboxId} failed.", row.PromotionOutboxId);
                try
                {
                    await _repo.MarkOutboxFailedAsync(row.PromotionOutboxId, ex.Message);
                }
                catch (Exception markEx)
                {
                    Log.Warning(markEx, "Standard Details: failed to mark promotion outbox row {PromotionOutboxId} failed.", row.PromotionOutboxId);
                }
            }
        }

        return $"Promotion processing: processed {processed}, failed {failed}.";
    }

    private async Task PublishSelectedVersionAsync()
    {
        if (VersionsGrid.SelectedItem is not VersionRow v) { SetActivityMessage("Select a revision first.", BannerTone.Info); MessageBox.Show(this, "Select a version first.", "Standard Details — Publish", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (_repo == null) return;
        try
        {
            var result = await _repo.PublishAsync(v.DocumentVersionId, v.DocumentId, v.RowVersion, v.IsCurrentOfficial, _actorUserId);
            if (result.RowsAffected == 0) { await HandleStateChangeFailureAsync(v.DocumentId, result, StatusApproved, "Publish", "Publish requires Approved status.", "Publish is only available when status is Approved."); return; }
            await LoadVersionsUiAsync(v.DocumentId); SetActivityMessage("Revision published and set as the official version.", BannerTone.Success);
        }
        catch (SqlException ex)
        {
            SetActivityMessage("Publish failed. Try refreshing and publishing again.", BannerTone.Error);
            MessageBox.Show(this, ex.Message, "Standard Details — Publish Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task HandleStateChangeFailureAsync(long documentId, StandardDetailsStateChangeResult result, byte expectedStatus, string caption, string wrongStateMessage, string bannerMessage)
    {
        if (result.EntityMissing)
        {
            SetActivityMessage("Selected revision no longer exists. Refreshing list.", BannerTone.Warning);
            MessageBox.Show(this, "Selected revision no longer exists.", $"Standard Details — {caption}", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        else if (result.CurrentStatus != expectedStatus)
        {
            SetActivityMessage(bannerMessage, BannerTone.Warning);
            MessageBox.Show(this, wrongStateMessage, $"Standard Details — {caption}", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        else
        {
            SetActivityMessage("Revision changed by another user. Refresh and retry.", BannerTone.Warning);
            MessageBox.Show(this, "Revision was updated by another user. Reload and try again.", "Standard Details — Concurrency Conflict", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        await LoadVersionsUiAsync(documentId);
    }

    internal static string DetailStatusLabel(PaletteDetailRow d)
    {
        // F07 (audit 18 Dec): a sheet's review is its ReviewStatus (db 209), never IsPlaceable - 0 for every sheet by design, which made an
        // approved sheet read "Held" and kept Approve offered.
        if (d.IsSheet)
            return d.ReviewStatus switch { "Approved" => "Approved", "Held" => "Held", "Rejected" => "Rejected", _ => "Pending" };
        if (string.Equals(d.Confidence, "rejected", StringComparison.OrdinalIgnoreCase)) return "Rejected";
        if (d.IsPlaceable) return "Approved";
        if (string.Equals(d.Confidence, "content-verified", StringComparison.OrdinalIgnoreCase)
            || string.Equals(d.Confidence, "human-confirmed", StringComparison.OrdinalIgnoreCase)) return "Held";
        return "Pending";
    }

    private static string DetailTypeDisplay(string? kind, bool isSheet)
        => DetailTypeFields(DetailTypeValue(kind, isSheet)).Display;

    private static string SheetCollectionDisplay(string? viewGroup)
        => string.IsNullOrWhiteSpace(viewGroup) ? "Uncollected" : viewGroup;

    private static string? SelectedKindValue(ComboBox combo)
    {
        if (combo.SelectedItem is not ComboBoxItem item || item.Tag is not string value)
        {
            return null;
        }

        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static string SelectedDetailTypeValue(ComboBox combo)
    {
        if (combo.SelectedItem is not ComboBoxItem item || item.Tag is not string value)
        {
            return "typical";
        }

        return string.IsNullOrWhiteSpace(value) ? "typical" : value;
    }

    private static string DetailTypeValue(DocumentRow detail)
        => DetailTypeValue(detail.Kind, detail.IsSheet);

    private static string DetailTypeValue(string? kind, bool isSheet)
    {
        if (isSheet)
        {
            return "note-schedule";
        }

        return string.Equals(kind, "custom", StringComparison.OrdinalIgnoreCase) ? "custom" : "typical";
    }

    private static (string Kind, bool IsSheet, string Display) DetailTypeFields(string type)
        => type switch
        {
            "custom" => ("custom", false, "Custom detail"),
            "note-schedule" => ("general-note", true, "Note / schedule"),
            _ => ("typical", false, "Typical detail")
        };

    private void SetDetailTypeControl(DocumentRow? detail, bool visible)
        => SetDetailTypeControl(detail is null ? null : DetailTypeValue(detail), visible);

    private void SetDetailTypeControl(string? detailType, bool visible)
    {
        _syncingTypeUi = true;
        try
        {
            DetailTypePanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            DetailTypeSavedText.Visibility = Visibility.Collapsed;
            foreach (var item in DetailTypeCombo.Items.OfType<ComboBoxItem>())
            {
                var value = item.Tag as string ?? string.Empty;
                if (string.Equals(value, detailType ?? "typical", StringComparison.OrdinalIgnoreCase))
                {
                    DetailTypeCombo.SelectedItem = item;
                    break;
                }
            }
            OpenSheetPdfButton.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _syncingTypeUi = false;
        }

        DetailTypeCombo.IsEnabled = visible && _promoterRepo != null && _policy?.CanApproveOrReject() == true;
        OpenSheetPdfButton.IsEnabled = visible && _korStandardsRepo != null && !_openingCatalogPdf && !_exportingCad;
        UpdateExportCadButton();
    }

    /// <summary>Export to CAD is shown beside Open PDF for a detail (not a sheet: the office sheets are in the MASTER, not the authoring
    /// file it exports from) where the app is set up to reach the Revit computer - the same StandardDetails.BridgeRoot Open PDF needs to
    /// make a PDF. No permission of its own: someone without access to the Revit computer's folder is refused in plain words.</summary>
    private void UpdateExportCadButton()
    {
        var show = ShowsExportCad(OpenSheetPdfButton.Visibility == Visibility.Visible, DocumentsGrid.SelectedItem is DocumentRow { IsDetail: true, IsSheet: false },
            _masterPublishOptions?.BridgeRoot, _cadFolderWritable);
        ExportCadButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ExportCadButton.IsEnabled = show && _korStandardsRepo != null && !_exportingCad && !_openingCatalogPdf;
    }

    /// <summary>#156977 (Ian 18 Dec): also only where this PC can write the Revit computer's export folder, checked once when the window
    /// opens (<see cref="StandardDetailsSheetComposer.CanWriteCadFolderAsync"/>); until that answers, or when it cannot tell, it is hidden.</summary>
    internal static bool ShowsExportCad(bool openPdfShown, bool isDetailNotSheet, string? bridgeRoot, bool cadFolderWritable)
        => openPdfShown && isDetailNotSheet && !string.IsNullOrWhiteSpace(bridgeRoot) && cadFolderWritable;

    /// <summary>How long the one write check of the export folder may take before Export to CAD stays hidden.</summary>
    internal static readonly TimeSpan CadFolderCheckTimeout = TimeSpan.FromSeconds(3);

    private bool _cadFolderWritable;

    private async Task CheckCadFolderOnceAsync(string? bridgeRoot)
    {
        _cadFolderWritable = await StandardDetailsSheetComposer.CanWriteCadFolderAsync(bridgeRoot, CadFolderCheckTimeout);
        Log.Information("Standard Details: the Revit computer's CAD export folder is {Writable} from this PC; Export to CAD is {Shown}.",
            _cadFolderWritable ? "writable" : "not writable (or did not answer)", _cadFolderWritable ? "offered" : "hidden");
        UpdateExportCadButton();
    }

    private async void ExportCad_Click(object sender, RoutedEventArgs e)
    {
        if (_exportingCad || _openingCatalogPdf)
        {
            return;
        }

        if (DocumentsGrid.SelectedItem is not DocumentRow { IsDetail: true, IsSheet: false } detail)
        {
            MessageBox.Show(this, "Select a detail first. A sheet cannot be exported to CAD from here.", "Standard Details - Export to CAD", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_korStandardsRepo is null || _masterPublishOptions is not { IsConfigured: true } options)
        {
            SetActivityMessage("Export to CAD is not set up on this PC.", BannerTone.Warning);
            MessageBox.Show(this, "Export to CAD needs the KorStandards catalogue and StandardDetails.AuthoringPath, MasterPath and BridgeRoot in App.config. Tell Ian.",
                "Standard Details - Export to CAD", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = $"Export {detail.DetailNumber} to CAD",
            Filter = "AutoCAD drawing (*.dwg)|*.dwg",
            DefaultExt = ".dwg",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = StandardDetailsSheetComposer.CadFileName(detail.DetailNumber, detail.Title),
            InitialDirectory = Directory.Exists(documents) ? documents : string.Empty
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        _exportingCad = true;
        ExportCadButton.IsEnabled = false;
        OpenSheetPdfButton.IsEnabled = false;
        ExportCadButtonText.Text = "Exporting…";
        try
        {
            SetActivityMessage($"Exporting {detail.DetailNumber} to CAD on the Revit computer...", BannerTone.Info);
            var composer = new StandardDetailsSheetComposer(new DrafterBridgeClient(options.BridgeRoot), options);
            var saved = await composer.ExportCadAsync(detail.DetailNumber, _korStandardsRepo, dialog.FileName, TimeSpan.FromMinutes(5));
            SetActivityMessage($"Saved {detail.DetailNumber} as {saved}.", BannerTone.Success);
            Log.Information("Standard Details: {DetailNumber} exported to CAD as {Saved}.", detail.DetailNumber, saved);
        }
        catch (Exception ex)
        {
            SetActivityMessage("The CAD file could not be made.", BannerTone.Error);
            Log.Warning(ex, "Standard Details: Export to CAD failed for {DetailNumber}.", detail.DetailNumber);
            ShowScrollableMessage("Standard Details - Export to CAD Failed", ex.Message, MessageBoxImage.Error);
        }
        finally
        {
            _exportingCad = false;
            ExportCadButtonText.Text = "Export to CAD";
            UpdateActionStates();
        }
    }

    private sealed class DocumentRow : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        /// <summary>The window whose picks a detail or sheet can join; null for a part or an old document record.</summary>
        internal StandardDetailsWindow? Host { get; set; }
        public bool IsPicked
        {
            get => Host?._picks.Contains(DetailNumber) == true;
            set
            {
                if (Host is null || value == IsPicked) return;
                Host.Pick(this, value);
                PickChanged();
            }
        }

        internal void PickChanged() => PropertyChanged?.Invoke(this, new(nameof(IsPicked)));

        public long DocumentId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string DetailNumber { get; set; } = string.Empty;
        public string GroupName { get; set; } = "Ungrouped";
        public string CurrentOfficialText { get; set; } = "None";
        public string LatestStatusText { get; set; } = "None";
        public string StatusLabel { get; set; } = "";
        public string RightSubtitle { get; set; } = "";
        public string Kind { get; set; } = string.Empty;
        // Carried so Edit can show the current discipline. GroupName holds it too, but only as a
        // display bucket — it reads "Ungrouped" when the discipline is null, and in sheets mode it
        // is the sheet collection instead. Editing off that would write the wrong value.
        public string Discipline { get; set; } = string.Empty;
        public bool IsSheet { get; set; }
        public bool ShowsStatus { get; set; }
        public string NotReadyText { get; set; } = string.Empty;
        public string CapturedDay { get; set; } = string.Empty;
        // What the list's first two columns show. A sheet's catalogue title is "<sheet number> <name>" (db 153);
        // its list row shows the sheet number and the name - the KOR-D number stays the row's identity (preview,
        // details on the sheet, jump) and is in the subtitle. Everything else shows its number and title.
        public string ListId => IsSheet && Title.IndexOf(' ') > 0 ? Title[..Title.IndexOf(' ')] : DetailNumber;
        public string ListTitle => IsSheet && Title.IndexOf(' ') > 0 ? Title[(Title.IndexOf(' ') + 1)..] : Title;
        public string ViewGroup { get; set; } = string.Empty;
        public bool IsDetail { get; set; }
        public bool IsPart { get; set; }
        public string FamilyName { get; set; } = string.Empty;
        public string TypeName { get; set; } = string.Empty;
    }

    private sealed class VersionRow
    {
        public long DocumentVersionId { get; init; }
        public long DocumentId { get; init; }
        public long DocumentVariantId { get; init; }
        public string VariantKey { get; init; } = string.Empty;
        public int VersionNumber { get; init; }
        public string VersionLabel { get; init; } = string.Empty;
        public byte Status { get; init; }
        public string StatusText { get; init; } = string.Empty;
        public bool IsCurrentOfficial { get; init; }
        public DateTime CreatedUtc { get; init; }
        public string CreatedUtcDisplay { get; init; } = string.Empty;
        public string OriginalFileName { get; init; } = string.Empty;
        public double FileSizeKb { get; init; }
        public string StoragePath { get; init; } = string.Empty;
        public byte[] RowVersion { get; init; } = Array.Empty<byte>();
    }

    private sealed class GroupNode
    {
        public long? GroupId { get; init; }
        public long? ParentGroupId { get; init; }
        public string Name { get; init; } = string.Empty;
        public ObservableCollection<GroupNode> Children { get; } = new();
        public bool IsExpanded { get; set; }
        public bool IsSelected { get; set; }
    }
}
