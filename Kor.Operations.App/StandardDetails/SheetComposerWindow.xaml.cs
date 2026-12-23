#nullable enable
using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Kor.Operations.StandardDetails;

public partial class SheetComposerWindow : Window
{
    private const double TitleBlockWidthMm = ProjectSheetFrame.PanelMm;
    private const double DefaultPlacementWidthMm = 155;
    private const double MinPlacementWidthMm = 45;
    private const double SnapGridMm = 5;

    // The sheet being composed. A new sheet is the 914.4 x 609.6 composer sheet with the 185 mm panel inside it; an
    // opened project sheet keeps its stored size, and an office sheet keeps its whole shell as drawing area (ProjectSheetFrame).
    private ProjectSheetFrame _frame = ProjectSheetFrame.DefaultJob;
    private double SheetWidthMm => _frame.PaperWidthMm;
    private double SheetHeightMm => _frame.PaperHeightMm;
    private double MaxPlacementWidthMm => _frame.Office ? _frame.DrawingWidthMm : _frame.DrawingWidthMm - 40;
    private static readonly TimeSpan OccupancyCheckTimeout = TimeSpan.FromSeconds(8);

    private readonly KorStandardsReadRepository _catalogRepository;
    // Read-only use of the AUTHORING model: which details are already on a sheet (Check master sheet assignments).
    private readonly StandardDetailsSheetComposer? _composer;
    private readonly bool _canPublish;
    // The catalogue read, as a field so a test can stand in for the database (as _retireProjectSet below).
    private readonly Func<string, Task<System.Collections.Generic.IReadOnlyList<SheetComposerDetailRow>>> _loadDetails;
    // The yes/no question before the canvas is replaced, the other reads and the one write of a set: fields for the same reason.
    private readonly Func<string, bool> _ask;
    private readonly Action<string, string, MessageBoxImage> _tell;
    // A question with two named answers (question, first, second): true for the first, the one that loses nothing (board row 10595).
    private readonly Func<string, string, string, bool> _askEither;
    private readonly Func<string, Task<byte[]?>> _loadArt;
    private readonly Func<string, string, Task<System.Collections.Generic.IReadOnlyList<ProjectSetRow>>> _loadSets;
    private readonly Func<int, Task<ProjectSetContent>> _loadSetContent;
    // A detail's stored drawing for a PDF (Create PDF sheet, Combine PDF); a field so a test prints without a database, as the fields beside it.
    private readonly Func<string, Task<ProjectDrawing?>> _loadProjectDrawing;
    private readonly Func<ProjectSetSave?, int?, ProjectSheetSave, string, Task<ProjectSheetSaveResult>> _saveSetAndSheet;
    // F01 (audit 18 Dec): an office placement names the MASTER view it shows (its occurrence). The MASTER's file name (every occurrence is
    // recorded under it), the read of a detail's views there, and the question when there is more than one: fields so a test stands in.
    private readonly string? _officeDocument;
    private readonly Func<string, Task<System.Collections.Generic.IReadOnlyList<DetailOccurrenceChoice>>> _loadOccurrences;
    private readonly Func<string, System.Collections.Generic.IReadOnlyList<string>, int?> _choose;
    // The approved details Find details lists now (by number), and every approved detail (read when a tick names one not listed).
    private System.Collections.Generic.Dictionary<string, SheetComposerDetailRow> _listed = new(StringComparer.OrdinalIgnoreCase);
    private System.Collections.Generic.Dictionary<string, SheetComposerDetailRow>? _allApproved;
    private readonly ObservableCollection<ComposerPlacementDisplayRow> _placements = new();
    private double _sheetPxPerMm = 1;
    private bool _syncingPlacementFields;

    internal SheetComposerWindow(
        KorStandardsReadRepository catalogRepository,
        StandardDetailsSheetComposer? composer,
        bool canPublish,
        KorStandardsPromoterRepository? projectSetWriter = null,
        bool canContribute = false,
        string? actorIdentity = null,
        string? officeDocument = null,
        DetailsBrowserSession? session = null)
    {
        _officeDocument =string.IsNullOrWhiteSpace(officeDocument) ? null : officeDocument.Trim();
        _loadOccurrences = number => _catalogRepository!.LoadOccurrencesAsync(number, _officeDocument!);
        _choose = (question, choices) => ChooseOne(question, choices);
        _projectSetWriter = projectSetWriter;
        _retireProjectSet = (id, reason, by) => _projectSetWriter!.RetireProjectSetAsync(id, reason, by);
        _renameProjectSet = async (set, by) =>
        {
            var (ok, message, _) = await _projectSetWriter!.SaveProjectSetAsync(set, by);
            return (ok, message);
        };
        _askText = (question, start) => TextPrompt.Ask(this, ProjectSetCaption, question, "Rename", ProjectSetPayload.MaxName, initial: start);
        _removeProjectSheet = (id, by) => _projectSetWriter!.RemoveProjectSheetAsync(id, by);
        _canContribute = canContribute;
        _actorIdentity = string.IsNullOrWhiteSpace(actorIdentity) ? Environment.UserName : actorIdentity.Trim();
        _catalogRepository = catalogRepository ?? throw new ArgumentNullException(nameof(catalogRepository));
        _loadDetails = _catalogRepository.LoadSheetComposerDetailsAsync;
        _loadArt = number => _catalogRepository.LoadRenderedImageAsync("detail", number);
        _ask = question => MessageBox.Show(this, question, ProjectSetCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        _tell = (message, title, image) => MessageBox.Show(this, message, title, MessageBoxButton.OK, image);
        _askEither = (question, first, second) => EitherPrompt.AskFirst(this, ProjectSetCaption, question, first, second);
        _loadSets = _catalogRepository.LoadProjectSetsAsync;
        _loadSetContent = _catalogRepository.LoadProjectSetContentAsync;
        _loadProjectDrawing = _catalogRepository.LoadProjectDrawingAsync;
        _saveSetAndSheet = (set, existingId, sheet, by) => _projectSetWriter!.SaveSetAndSheetAsync(set, existingId, sheet, by);
        _composer = composer;
        _canPublish = canPublish;
        InitializeComponent();
        MasterAssignmentsCheckBox.Visibility = canPublish ? Visibility.Visible : Visibility.Collapsed;
        HostFindBrowser(session);
        PlacementsGrid.ItemsSource = _placements;
        PlacementArt.ItemsSource = _placements;
        PlacementItems.ItemsSource = _placements;
        PlacementLabels.ItemsSource = _placements;
        _placements.CollectionChanged += Placements_CollectionChanged;
        SetSheetsList.ItemsSource = _setSheets;
        // Hidden, not greyed: someone who cannot build a project set never sees the controls (Ian #151076: contributors
        // and up). The office standard sheets are the gatekeeper's alone (#151079).
        var projectSets = _projectSetWriter is not null && ProjectSetAccess.CanSeeProjectSets(canContribute, canPublish);
        ProjectSetPanel.Visibility = projectSets ? Visibility.Visible : Visibility.Collapsed;
        OfficeSetsCheckBox.Visibility = projectSets && ProjectSetAccess.CanSeeOfficeSets(canPublish) ? Visibility.Visible : Visibility.Collapsed;
        FindSetsButton.Visibility = ProjectSetPanel.Visibility;
        NewSetSheetButton.Visibility = SaveToProjectRing.Visibility = CombinePdfRing.Visibility = ProjectSetPanel.Visibility; // the bottom bar's set actions
        if (!projectSets)
        {
            ProjectSetTitleText.Text = "Job";
            // Beside the Project # box, which this person fills in too (every sheet names its job): what the box is for first, then why
            // the set's controls are not here - on its own that reason read as "you may not use this box" (cold look 22 Dec).
            ProjectSetJobText.Text = "Printed on the PDF. " + (ProjectSetAccess.Refusal(ProjectSetAccess.JobOwner, canContribute, canPublish)
                ?? "Project sets need the KorStandards promoter connection.");
        }
        ApplySetChoices(Array.Empty<ProjectSetRow>(), null);
        ToggleBusy(false);
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateSheetCanvas();
        try
        {
            await LoadDetailsAsync();
            await AddTickedAsync();
        }
        finally
        {
            _firstLoad.TrySetResult();
        }

        UpdatePlacementSummary();
    }

    // The catalogue's first read, done: Use on this job, asked of a composer just opened, waits for it rather than share the busy state.
    private readonly TaskCompletionSource _firstLoad = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // ------------------------------------------------------------------------------ Find details (Griffin 3.2, row 10472, W3 items 2-3)
    // The main window's Details browser, hosted here with the main window's session (DetailsBrowserSession): the same search, chips,
    // type, List or Thumbnails and ticks, not a copy. The ticks and this sheet's details are kept the same both ways while this window is
    // open: a person's tick (here or in the main window) adds the detail, an untick takes it off; whatever puts a detail on or off the
    // sheet here (Add, double-click, x, Remove detail, Edit sheet, Use on this job, New sheet) ticks or unticks it. Ticked sheets are not
    // this window's business. A detail that cannot be placed (not approved, no view) stays ticked and is not added; the line says why.

    /// <summary>The search box and the list of Find details: the browser's own (the names tests and the guide have used).</summary>
    internal TextBox SearchBox => FindBrowser.SearchBox;

    internal DataGrid DetailsGrid => FindBrowser.DocumentsGrid;

    private DetailPicks Picks => FindBrowser.Session.Picks;

    private bool _syncingTicks; // this window is ticking or unticking for its own sheet: not a person's tick
    private System.Collections.Generic.HashSet<string> _onSheetTicked = new(StringComparer.OrdinalIgnoreCase);

    private void HostFindBrowser(DetailsBrowserSession? session)
    {
        if (session is not null) FindBrowser.Session = session;
        FindBrowser.IsReady = false;
        FindBrowser.CompactTickTip = "Tick to put it on this sheet (and tick it in the main window); untick to take it off.";
        FindBrowser.MakeCompact(); // under the job set there is little height: no margins, List / Thumbnails beside the filters
        FindBrowser.DetailPaneColumn.Width = new GridLength(0); // no pane beside the list here: the sheet is the preview
        FindBrowser.CatalogListColumn.MinWidth = 0;
        FindBrowser.ListStatusColumn.Visibility = Visibility.Collapsed; // every detail here is approved; "Check master sheet assignments" shows it
        FindBrowser.ListStatusColumn.Header = "CURRENT SHEET";
        FindBrowser.Reload = LoadDetailsAsync;
        FindBrowser.LoadArt = number => _loadArt(number);
        FindBrowser.ShowSessionView(); // the view the main window holds - never read again from the file (RestoreView is the window's)
        FindBrowser.ApplyView();
        FindBrowser.IsReady = true;
        DetailsGrid.SelectionChanged += DetailsGrid_SelectionChanged;
        DetailsGrid.MouseDoubleClick += DetailsGrid_MouseDoubleClick;
        Picks.Ticked += Picks_Ticked;
        Picks.Changed += Picks_Changed;
        Closed += (_, _) => { Picks.Ticked -= Picks_Ticked; Picks.Changed -= Picks_Changed; }; // the session outlives this window
        FindBrowser.ThumbnailList.PreviewMouseLeftButtonDown += Thumbnails_DoubleClick;
    }

    /// <summary>The picks changed without a person's tick (the main window's Clear, a pick no longer listed): the sheet is not emptied by
    /// that bookkeeping - its details are ticked again, once the change and any tick that came with it have been handled (review 6085).</summary>
    private bool _reticking;

    private void Picks_Changed(string? number)
    {
        if (_syncingTicks || _reticking) return;
        _reticking = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _reticking = false;
            if (!_saving) RetickSheet(); // during a save: done when the save has finished (SaveToProject_Click)
        }));
    }

    /// <summary>Every detail on the sheet ticked again (after a Clear elsewhere).</summary>
    private void RetickSheet()
    {
        _syncingTicks = true;
        try
        {
            foreach (var detail in _placements.Select(p => p.DetailNumber).Where(n => !Picks.Contains(n)).ToList()) Picks.Tick(RowFor(detail), true);
        }
        finally
        {
            _syncingTicks = false;
        }
    }

    /// <summary>A double-click on a thumbnail places it, as on a row of the list (its first click selected it).</summary>
    private void Thumbnails_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        // On a tile (a Button) only: not its tick box, the scroll bar or the space between tiles (review 6090).
        if (e.ClickCount != 2 || _busy || e.OriginalSource is not DependencyObject source || FindParent<CheckBox>(source) is not null
            || FindParent<Button>(source) is null) return;
        if (DetailsGrid.SelectedItem is DocumentRow) Add_Click(sender, new RoutedEventArgs());
    }

    /// <summary>A person ticked or unticked a row in a browser of the session (here or the main window). Also called by
    /// SaveToProject_Click, for each tick it held while Add to set was in flight.</summary>
    // async-void OK: the handler of the pick session's Ticked event (its own delegate, not an EventHandler) and a plain call after a save, on the UI thread with
    // nothing to await it; AddDetailAsync catches its own failures and says them.
    private async void Picks_Ticked(DocumentRow row, bool on)
    {
        if (_syncingTicks || row.IsSheet || row.IsPart) return;
        if (_saving)
        {
            _heldTicks.Add((row, on)); // applied when Add to set has finished (review 6085)
            return;
        }

        var onSheet =_placements.FirstOrDefault(p => string.Equals(p.DetailNumber, row.DetailNumber, StringComparison.OrdinalIgnoreCase));
        if (!on)
        {
            if (onSheet is not null) RemovePlacement(onSheet);
            return;
        }

        if (onSheet is null) await AddDetailAsync(row.DetailNumber, fromTick: true);
    }

    /// <summary>The sheet's details are the ticked ones: ticks what came onto the sheet, unticks what left it (by number, against what this
    /// window last ticked for it, so a detail ticked elsewhere and never on this sheet is left alone).</summary>
    private void SyncTicksToSheet()
    {
        var now = _placements.Select(p => p.DetailNumber).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _syncingTicks = true;
        try
        {
            foreach (var gone in _onSheetTicked.Where(n => !now.Contains(n)).ToList())
                if (Picks.Contains(gone)) Picks.Tick(RowFor(gone), false);
            foreach (var came in now.Where(n => !_onSheetTicked.Contains(n)).ToList())
                if (!Picks.Contains(came)) Picks.Tick(RowFor(came), true);
        }
        finally
        {
            _syncingTicks = false;
        }

        _onSheetTicked = now;
    }

    /// <summary>The list's row for a number, or a row made for the tick (the main window's picks and Make PDF read the row).</summary>
    private DocumentRow RowFor(string number)
        => FindBrowser.Rows.FirstOrDefault(r => string.Equals(r.DetailNumber, number, StringComparison.OrdinalIgnoreCase))
           ?? new DocumentRow
           {
               DetailNumber = number, IsDetail = true, Picks = Picks,
               Title = _placements.FirstOrDefault(p => string.Equals(p.DetailNumber, number, StringComparison.OrdinalIgnoreCase))?.Title ?? string.Empty,
           };

    /// <summary>Ticked details (not sheets) not on the sheet yet, added once the list is first read: the ticks were made in the main window
    /// before this window opened.</summary>
    private async Task AddTickedAsync()
    {
        // Review 6090: these ticks may have been made for Make PDF; one that does not fit is not a box each, and stays ticked.
        var failed = new System.Collections.Generic.List<string>();
        foreach (var number in Picks.InOrder.Where(r => !r.IsSheet && !r.IsPart).Select(r => r.DetailNumber).ToList())
        {
            if (!_placements.Any(p => string.Equals(p.DetailNumber, number, StringComparison.OrdinalIgnoreCase))) await AddDetailAsync(number, fromTick: true, failed);
        }

        if (failed.Count > 0)
            SummaryText.Text = $"{StandardDetailsWindow.Plural(failed.Count, "ticked detail")} did not go on the sheet and stay ticked: {string.Join("; ", failed.Take(3))}{(failed.Count > 3 ? "; …" : "")}";
    }

    /// <summary>The composer's own Refresh, kept (row 10472, lead's (c)): the shared browser reads the list again only on a search, a chip or
    /// the type, so a detail approved since is listed after Refresh (or a new search); Refresh also reads the drawings and the subject
    /// groups again (ledger row 31: a detail moved to another group stayed under its old heading until the main window re-read).</summary>
    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        _allApproved = null;
        FindBrowser.ForgetPictures();
        FindBrowser.Session.ForgetGroups();
        await LoadDetailsAsync();
    }

    /// <summary>Reads the approved details for Find details: the search typed, then the browser's chip and type (the composer's read takes
    /// only the text, so those two filter what it returns). The host's read for the shared browser (DetailsBrowser.Reload).</summary>
    internal async Task LoadDetailsAsync()
    {
        // Load the catalogue first, then annotate occupancy without delaying the usable list.
        var generation = ++_loadGeneration;

        ToggleBusy(true);
        var search = SearchBox.Text?.Trim() ?? string.Empty;
        FindBrowser.Search.Loaded(search); // a pause in typing with this same text then searches nothing more
        SummaryText.Text = "Loading approved details…";
        var listed = new System.Collections.Generic.List<DocumentRow>();
        try
        {
            var rows = await _loadDetails(search);
            // Row 10472 W4: the subject groups the main window reads, shared through the session (none read: the list is plain).
            var groups = await FindBrowser.Session.GroupsAsync();

            if (generation != _loadGeneration) return;
            if (search.Length == 0) _allApproved = rows.GroupBy(r => r.DetailNumber, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var (discipline, kind) = (FindBrowser.Discipline, FindBrowser.Kind);
            _listed = new(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows.Where(r => (discipline is null || string.Equals(r.Discipline, discipline, StringComparison.OrdinalIgnoreCase))
                                                && (kind is null || string.Equals(r.Kind, kind, StringComparison.OrdinalIgnoreCase))))
            {
                if (!_listed.TryAdd(row.DetailNumber, row)) continue;
                var shown = new DocumentRow
                {
                    Picks = Picks, IsDetail = true, DetailNumber = row.DetailNumber, Title = row.Title, Discipline = row.Discipline, Kind = row.Kind,
                    GroupName = string.IsNullOrWhiteSpace(row.Discipline) ? "Ungrouped" : row.Discipline,
                };
                Picks.Refresh(row.DetailNumber, shown); // a pick of this number now reads this row, as the main window's list does
                listed.Add(shown);
            }

            FindBrowser.Rows = listed;
            // Griffin 3.2: the same list as the Details tab - in its groups under each discipline, a search or a type opening what it found.
            FindBrowser.ShowSections(groups, search.Length > 0 || kind is not null ? $"{search}|{kind}|{discipline}" : ""); // the chip too: changed during a search, what it newly found is opened
            var filtered = search.Length > 0 || discipline is not null || kind is not null;
            _listedSummary = ListedSummary(listed.Count, _allApproved?.Count, filtered);
            // Ledger row 33: an empty list says so where the list is, not only in the line at the top of the window.
            var nothing = NothingListed(listed.Count, search, filtered);
            FindEmptyText.Text = nothing ?? string.Empty;
            FindEmptyText.Visibility = nothing is null ? Visibility.Collapsed : Visibility.Visible;
            SummaryText.Text = (nothing is not null && filtered ? nothing : _listedSummary)
                + (_catalogRepository.LastComposerRowsSkipped > 0
                    ? $" {StandardDetailsWindow.Plural(_catalogRepository.LastComposerRowsSkipped, "catalogue row")} skipped: no detail number or no view to place."
                    : "");
        }
        catch (Exception ex)
        {
            if (generation != _loadGeneration) return;
            SummaryText.Text = "Sheet composer unavailable.";
            MessageBox.Show(this, ex.Message, "Standard Details - Sheet Composer", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        finally
        {
            ToggleBusy(false); // always: busy is a count, and this read's ToggleBusy(true) is its own
        }

        if (listed.Count > 0 && MasterAssignmentsCheckBox.IsChecked == true) await AnnotateOccupancyAsync(generation);
    }

    private string _listedSummary = "";

    /// <summary>What the line over Find details says of the list read (polish item 18: "1 approved detail(s) loaded" counted a search's
    /// matches as if they were all that was loaded). Unfiltered: how many approved details were loaded. Filtered (a search, a chip, a type):
    /// how many match, and of how many loaded when the whole list has been read.</summary>
    internal static string ListedSummary(int listed, int? loaded, bool filtered)
    {
        if (!filtered) return $"{StandardDetailsWindow.Plural(listed, "approved detail")} loaded.";
        // One form for any count (cold look: "1 of 572 ... matches" beside "21 of 572 ... match").
        return loaded is { } all
            ? $"Matches: {listed} of {StandardDetailsWindow.Plural(all, "approved detail")}."
            : $"Matches: {StandardDetailsWindow.Plural(listed, "approved detail")}.";
    }

    /// <summary>What an empty Find details says, in the list's place and (for a search, a chip or a type) in the line at the top; null
    /// when something is listed.</summary>
    internal static string? NothingListed(int listed, string search, bool filtered)
        => listed > 0 ? null
            : search.Length > 0 ? $"No approved detail matches \"{search}\"."
            : filtered ? "No approved detail of that discipline or type."
            : "No approved detail to list.";

    private async void MasterAssignments_Checked(object sender, RoutedEventArgs e)
    {
        if (FindBrowser.Rows.Count > 0) await AnnotateOccupancyAsync(_loadGeneration);
    }

    /// <summary>
    /// Marks the details already on a sheet in the AUTHORING model (a read). Only the gatekeeper is offered it, so for
    /// everybody else it is skipped rather than waited on. The window is already usable by the time this runs; a failure
    /// leaves every row addable. Shown in the browser's last column, titled CURRENT SHEET here.
    /// </summary>
    private async Task AnnotateOccupancyAsync(int generation)
    {
        if (!_canPublish || _composer is null) return;

        var rows = FindBrowser.ListedRows; // a detail listed in several groups shows its sheet in each (row 10472 W4)
        SummaryText.Text = $"{_listedSummary} Checking which are already on a sheet…";
        try
        {
            var occupied = await _composer.LoadOccupiedDetailsAsync(OccupancyCheckTimeout);
            if (generation != _loadGeneration) return; // a newer search replaced this list

            foreach (var row in rows)
            {
                var occupancy = FindOccupancy(row.DetailNumber, _listed.TryGetValue(row.DetailNumber, out var d) ? d.CanonicalViewName : string.Empty, occupied);
                row.CapturedDay = occupancy is null ? "" : $"{occupancy.SheetNumber} - {occupancy.SheetName}";
            }

            FindBrowser.ListStatusColumn.Visibility = Visibility.Visible; // empty and hidden until this check has filled it
            DetailsGrid.Items.Refresh();
            SummaryText.Text = $"{_listedSummary} Current Sheet shows where AUTHORING already has a detail; any detail can be used in a project PDF.";
        }
        catch
        {
            if (generation != _loadGeneration) return;
            SummaryText.Text = $"{_listedSummary} Occupancy check unavailable - open the AUTHORING model to see which details are already on a sheet.";
        }
    }

    /// <summary>
    /// Double-clicking a detail places it, which is what a list of things you are choosing from should
    /// do. Routed to the same handler as Add so there is one path, not two. Ignores double-clicks on
    /// the header and on empty space below the rows.
    /// </summary>
    private void DetailsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_busy) return;
        if (DetailsGrid.SelectedItem is not DocumentRow) return;
        if (e.OriginalSource is DependencyObject source && FindParent<DataGridRow>(source) is null) return;

        Add_Click(sender, new RoutedEventArgs());
    }

    private static T? FindParent<T>(DependencyObject from) where T : DependencyObject
    {
        for (DependencyObject? node = from; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is T hit) return hit;
        }

        return null;
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (DetailsGrid.SelectedItem is not DocumentRow detail)
        {
            _tell("Select a detail first.", "Standard Details - Sheet Composer", MessageBoxImage.Information);
            return;
        }

        if (_placements.Any(x => string.Equals(x.DetailNumber, detail.DetailNumber, StringComparison.OrdinalIgnoreCase)))
        {
            _tell($"{detail.DetailNumber} is already on this composed sheet.", "Standard Details - Sheet Composer", MessageBoxImage.Information);
            return;
        }

        await AddDetailAsync(detail.DetailNumber, fromTick: false);
    }

    // One add at a time: ticks made quickly (or in both windows) queue rather than look for room at the same moment.
    private readonly System.Threading.SemaphoreSlim _adding = new(1, 1);

    // Ledger row 28: ticks that an OFFICE sheet refused (no MASTER known, no view recorded), said in one line - not a box each. They
    // gather while adds are still queued (a group ticked at its heading is many ticks at once) and start again with the next add after.
    private readonly System.Collections.Generic.List<string> _tickRefusals = new();
    private int _addsQueued;

    /// <summary>The one line for the ticks an office sheet refused.</summary>
    internal static string TickRefusalLine(System.Collections.Generic.IReadOnlyList<string> refused)
        => $"{StandardDetailsWindow.Plural(refused.Count, "ticked detail")} {(refused.Count == 1 ? "was" : "were")} not added and {(refused.Count == 1 ? "is" : "are")} unticked: "
            + $"{string.Join("; ", refused.Take(3))}{(refused.Count > 3 ? "; …" : "")}";

    /// <summary>Says why an office sheet cannot take a detail, by the route the add came by: a tick made before the window opened joins
    /// <paramref name="quietly"/> (one line after them all, AddTickedAsync); a tick made since joins the one line of refused ticks; Add
    /// or a double-click, the person's own act on that detail, gets the box.</summary>
    private void RefuseForOffice(string number, string inShort, string inFull, bool fromTick, System.Collections.Generic.List<string>? quietly)
    {
        if (quietly is not null) quietly.Add($"{number}: {inShort}");
        else if (fromTick)
        {
            _tickRefusals.Add($"{number}: {inShort}");
            SummaryText.Text = TickRefusalLine(_tickRefusals);
        }
        else _tell(inFull, "Standard Details - Add Detail", MessageBoxImage.Warning);
    }

    /// <summary>Puts an approved detail on the sheet: fitted, else into free space (Add, a double-click, or a tick). A tick that cannot be
    /// placed (no room, no view chosen, refused) is taken back, so the ticks stay what is on the sheet; one that is not an approved detail
    /// with a view stays ticked, and the line says so.</summary>
    /// <param name="quietly">Given by AddTickedAsync only, for the ticks made before this window opened: what goes wrong is added to this
    /// list instead of shown in a box, the tick is left as it was, and the caller says them all in one line.</param>
    private async Task AddDetailAsync(string number, bool fromTick, System.Collections.Generic.List<string>? quietly = null)
    {
        if (_addsQueued++ == 0) _tickRefusals.Clear();
        await _adding.WaitAsync();
        var added = false;
        ToggleBusy(true);
        try
        {
            if (_placements.Any(x => string.Equals(x.DetailNumber, number, StringComparison.OrdinalIgnoreCase))) { added = true; return; }
            if (!_listed.TryGetValue(number, out var detail))
            {
                // Read again when the number is not in what was read before: it may have been approved since (review 6085).
                if (_allApproved is null || !_allApproved.ContainsKey(number))
                    _allApproved = (await _loadDetails(string.Empty)).GroupBy(r => r.DetailNumber, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                if (!_allApproved.TryGetValue(number, out detail))
                {
                    added = true; // not taken back: a tick of a detail this sheet cannot hold stays the person's
                    SummaryText.Text = $"{number} is ticked but not on this sheet: only approved details with a view to place go on a sheet.";
                    return;
                }
            }

            // F01 (audit 18 Dec): on an office sheet the placement names the MASTER view it shows; with more than one, the person is asked.
            DetailOccurrenceChoice? view = null;
            if (OfficeMode)
            {
                if (_officeDocument is null)
                {
                    RefuseForOffice(number, "this PC does not know the MASTER file (tell Ian)", NoMasterForOfficeSheet, fromTick, quietly);
                    return;
                }

                var views = await _loadOccurrences(detail.DetailNumber);
                if (views.Count == 0)
                {
                    RefuseForOffice(detail.DetailNumber, $"no view recorded in the MASTER ({_officeDocument})",
                        $"{detail.DetailNumber} has no view recorded in the MASTER ({_officeDocument}), so it cannot go on an office sheet. Nothing was added.", fromTick, quietly);
                    return;
                }

                if (views.Count == 1) view = views[0];
                else if (_choose($"{detail.DetailNumber} is drawn in {views.Count} views of the MASTER. Which one does this office sheet show?",
                             views.Select(v => v.ToString()).ToList()) is { } picked && picked >= 0 && picked < views.Count)
                    view = views[picked];
                else
                {
                    SummaryText.Text = $"{detail.DetailNumber} was not added: no view was chosen.";
                    return;
                }
            }

            var thumbnail = await LoadDetailThumbnailAsync(detail.DetailNumber);
            var row = new ComposerPlacementDisplayRow
            {
                DetailNumber = detail.DetailNumber,
                Title = detail.Title,
                OccurrenceId = view?.OccurrenceId,
                CanonicalViewName = view?.ViewName ?? detail.CanonicalViewName,
                Thumbnail = thumbnail,
                ImageAspect = thumbnail is null || thumbnail.PixelHeight == 0
                    ? 4.0 / 3.0
                    : (double)thumbnail.PixelWidth / thumbnail.PixelHeight
            };

            // Fitted before it goes on, so it is never seen small first. If the fit cannot keep the drawings readable, nothing has
            // moved and the new one goes where there is room.
            var fitted = FitsItself && TryFitLayout(_placements.Append(row).ToList());
            if (!fitted)
            {
                var size = ComputePlacementSizeMm(row);
                var spot = FindFreeSpot(size.Width, size.Height);
                SetPlacementCenter(row, spot.X, spot.Y, updateText: true);
            }

            _placements.Add(row);
            added = true;
            PlacementsGrid.SelectedItem = row;
            PlacementsGrid.ScrollIntoView(row);
            SummaryText.Text = !fitted && FitsItself
                ? $"Fit layout cannot keep more drawings readable on this sheet, so {row.DetailNumber} went into free space. Start a new sheet for more."
                : $"Added {row.DetailNumber}." + (_tickRefusals.Count > 0 ? " " + TickRefusalLine(_tickRefusals) : ""); // the refused ticks of the same burst stay said
        }
        catch (Exception ex)
        {
            if (quietly is not null) quietly.Add($"{number}: {ex.Message}"); // the ticks made before opening: one line, after (review 6090)
            else _tell(ex.Message, "Standard Details - Add Detail", MessageBoxImage.Error);
        }
        finally
        {
            if (!added && fromTick && quietly is null && Picks.Contains(number))
            {
                _syncingTicks = true;
                try { Picks.Tick(RowFor(number), false); }
                finally { _syncingTicks = false; }
            }

            ToggleBusy(false);
            _addsQueued--;
            _adding.Release();
        }
    }

    internal const string NoMasterForOfficeSheet = "This PC does not know the MASTER file (StandardDetails.MasterPath), so an office sheet cannot name the view "
        + "each detail shows. Nothing was added. Tell Ian.";

    /// <summary>F01: one choice out of several, or null when the person cancels. A plain list in a small box over this window.</summary>
    private int? ChooseOne(string question, System.Collections.Generic.IReadOnlyList<string> choices)
    {
        var list = new ListBox { ItemsSource = choices, SelectedIndex = -1, Margin = new Thickness(0, 8, 0, 8), MinHeight = 120 };
        var ok = new Button { Content = "Use this view", IsDefault = true, MinWidth = 110, Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90 };
        list.SelectionChanged += (_, _) => ok.IsEnabled = list.SelectedIndex >= 0;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var panel = new DockPanel { Margin = new Thickness(16) };
        var text = new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(text, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(text);
        panel.Children.Add(buttons);
        panel.Children.Add(list);
        var box = new Window
        {
            Owner = this, Title = "Standard Details - Which view?", Content = panel, Width = 520, Height = 340,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.CanResize,
        };
        ok.Click += (_, _) => box.DialogResult = true;
        return box.ShowDialog() == true && list.SelectedIndex >= 0 ? list.SelectedIndex : null;
    }

    private void FitLayout_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _placements.Count == 0) return;
        if (_frame.Office)
        {
            SummaryText.Text = OfficeKeepsItsLayout;
            return;
        }

        if (!TryFitLayout(_placements))
        {
            _tell("Too many drawings to fit legibly on this sheet. Prepare another sheet for the remaining details.",
                "Standard Details — Fit Layout", MessageBoxImage.Information);
            return;
        }

        _placedByHand = false; // asked for the fitted layout: the next detail added is fitted too
        RefreshActionStates(); // the layout changed: a saved sheet has something to save again
    }

    /// <summary>Adding to a job's sheet fits the whole sheet (Ian, 16 Dec) until someone places a detail by hand. An office
    /// sheet's viewports are where the master has them: never.</summary>
    private bool FitsItself => !_placedByHand && !_frame.Office;

    private const double FitGapMm = 20;

    /// <summary>The fitted width of each detail, or null when one would be narrower than can be read (TryFitLayout's rule, untouched).</summary>
    private double[]? FitWidths(System.Collections.Generic.IReadOnlyList<ComposerPlacementDisplayRow> details)
    {
        var (columns, cellWidth, cellHeight) = FitCells(details.Count);
        var widths = details.Select(row => Math.Min(cellWidth, cellHeight * row.ImageAspect)).ToArray();
        return widths.Any(width => width < MinPlacementWidthMm) ? null : widths;
    }

    private (int Columns, double CellWidth, double CellHeight) FitCells(int count)
    {
        var columns = count == 1 ? 1 : count <= 6 ? 2 : 3;
        var rows = (int)Math.Ceiling((double)count / columns);
        return (columns, (SheetWidthMm - TitleBlockWidthMm - FitGapMm * (columns + 1)) / columns, (SheetHeightMm - FitGapMm * (rows + 1)) / rows);
    }

    /// <summary>The one layout: even cells in the drawing area, each detail as big as its cell allows. False, and nothing is
    /// touched, when a detail would be narrower than can be read.</summary>
    private bool TryFitLayout(System.Collections.Generic.IReadOnlyList<ComposerPlacementDisplayRow> details)
    {
        if (FitWidths(details) is not { } widths) return false;
        var (columns, cellWidth, cellHeight) = FitCells(details.Count);
        const double gap = FitGapMm;
        _fitting = true; // its sizes are not typed ones
        try
        {
            for (var i = 0; i < details.Count; i++)
            {
                var row = details[i];
                row.FixedSizeMm = null; // a stored box gives way even when its Size number happens to stay the same
                row.ScaleText = ((int)Math.Ceiling(DefaultPlacementWidthMm * 100 / widths[i])).ToString(CultureInfo.InvariantCulture);
                SetPlacementCenter(row, gap + (i % columns) * (cellWidth + gap) + cellWidth / 2,
                    gap + (i / columns) * (cellHeight + gap) + cellHeight / 2, updateText: true);
            }
        }
        finally
        {
            _fitting = false;
        }

        return true;
    }

    private static readonly Brush RoomBrush = Frozen(Color.FromRgb(0x1E, 0x6B, 0x3A));
    private static readonly Brush NoRoomBrush = Frozen(Color.FromRgb(0xA3, 0x3B, 0x12));

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (PlacementsGrid.SelectedItem is ComposerPlacementDisplayRow row) RemovePlacement(row);
    }

    /// <summary>The x on a row (Griffin 1.2 / 3.3): that row, whichever is selected.</summary>
    private void RemovePlacementRow_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || sender is not FrameworkElement { DataContext: ComposerPlacementDisplayRow row }) return;
        PlacementsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        RemovePlacement(row);
    }

    private void RemovePlacement(ComposerPlacementDisplayRow row)
    {
        if (!_placements.Remove(row)) return;
        if (_placements.Count == 0) _placedByHand = false; // nothing placed by hand is left
        SummaryText.Text = $"Took {row.DetailNumber} off this sheet.";
    }

    // ------------------------------------------------------------------------------ order of the details (Griffin 3.3, row 10472)
    // Dragging a row moves it in the list; the list's order is the order Add to set stores (db 208 SaveProjectSheet numbers the placements
    // by their place in the array). Nothing on the canvas moves. A drag starting in a cell being edited, or on the x, is not a move.

    private Point? _dragFrom;
    private ComposerPlacementDisplayRow? _dragRow;

    private void PlacementsGrid_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragFrom = null;
        _dragRow = null;
        if (_busy || e.OriginalSource is not DependencyObject source || FindParent<ButtonBase>(source) is not null || FindParent<TextBox>(source) is not null) return;
        if (FindParent<DataGridRow>(source) is { Item: ComposerPlacementDisplayRow row })
        {
            _dragFrom = e.GetPosition(PlacementsGrid);
            _dragRow = row;
        }
    }

    private void PlacementsGrid_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragFrom is not { } from || _dragRow is not { } row) return;
        var at = e.GetPosition(PlacementsGrid);
        if (Math.Abs(at.Y - from.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragFrom = null;
        DragDrop.DoDragDrop(PlacementsGrid, new DataObject(typeof(ComposerPlacementDisplayRow), row), DragDropEffects.Move);
        _dragRow = null;
    }

    private void PlacementsGrid_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(ComposerPlacementDisplayRow)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void PlacementsGrid_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(ComposerPlacementDisplayRow)) is not ComposerPlacementDisplayRow row) return;
        var target = e.OriginalSource is DependencyObject source && FindParent<DataGridRow>(source) is { Item: ComposerPlacementDisplayRow over }
            ? _placements.IndexOf(over)
            : _placements.Count - 1; // below the last row: to the end
        MovePlacement(_placements.IndexOf(row), target);
        e.Handled = true;
    }

    /// <summary>Moves the detail at <paramref name="from"/> to <paramref name="to"/> in the list (and so in the stored order). Internal for
    /// the tests, which cannot run a real drag.</summary>
    internal void MovePlacement(int from, int to)
    {
        if (_busy || from < 0 || from >= _placements.Count || to < 0 || to >= _placements.Count || from == to) return;
        var row = _placements[from];
        _placements.Move(from, to);
        PlacementsGrid.SelectedItem = row;
        SummaryText.Text = $"Moved {row.DetailNumber} to place {to + 1} of {_placements.Count}.";
        RefreshActionStates(); // the order is part of the sheet: a saved sheet has something to save again
    }

    /// <summary>The sheet on the canvas as the PDF prints it (Create PDF sheet): every detail where it is, with its number in the list's
    /// order and its title for this job, so the PDF matches the window (Griffin 3.4). Internal so a test prints what the window shows.</summary>
    internal async Task<CustomSheetSpec> BuildCanvasPdfSpecAsync(DateTime generatedUtc)
    {
        // An office standard sheet is no job's: it prints no job note and no instruction pages. Its set's own Instructions sit in the
        // (hidden) box while it is open and are not the drafter's (review 6416).
        var office = IsOfficeSheet;
        if (NeedsProjectNumber) throw new InvalidOperationException(CustomPdfSheetComposer.ProjectNumberFirst);
        var placements = new System.Collections.Generic.List<CustomSheetPlacementSpec>();
        // A copy, with each detail's number taken now: a tick in the main window may change the sheet while this awaits (review 6090),
        // and the numbers printed are those of the list as it stood when the PDF was asked for (cold look 22 Dec).
        foreach (var (row, sheetNumber) in _placements.Select(r => (r, r.SheetNumber)).ToList())
        {
            var center = ReadPlacementCenter(row);
            var size = ComputePlacementSizeMm(row);
            var drawing = await _loadProjectDrawing(row.DetailNumber)
                ?? throw new InvalidOperationException($"{row.DetailNumber} is no longer approved. Refresh the catalogue before preparing the project PDF.");
            var detailPdf = drawing.Pdf;
            if (detailPdf is not { Length: > 0 })
            {
                detailPdf = null;
            }

            placements.Add(new CustomSheetPlacementSpec(
                row.DetailNumber,
                detailPdf,
                center.X - (size.Width / 2),
                center.Y - (size.Height / 2),
                size.Width,
                size.Height,
                drawing.Title,
                office ? string.Empty : row.Instructions,
                CaptureSource(drawing.CapturedAtUtc),
                KeptAsSaved: KeptAsStored(row.StoredBox, ToProjectPayload(row)),
                SheetDetailNumber: sheetNumber, // as the list and the tag showed it (null on an office sheet)
                JobTitle: row.JobTitle));
        }

        return new CustomSheetSpec(
            SheetWidthMm,
            SheetHeightMm,
            "", // a composed sheet's PDF has no master sheet number
            SheetNameBox.Text.Trim(),
            Environment.UserName,
            generatedUtc,
            placements,
            // An office sheet is no job's: no Project #, so no project panel, no instruction pages and no overlap refusal (review 4873/4874).
            office ? null : ProjectNumberBox.Text.Trim(),
            office ? string.Empty : ProjectInstructionsBox.Text.Trim(),
            CheckLayout: _frame.Clamps);
    }

    /// <summary>The sheet on the canvas is an office standard sheet: the office sets are open, or the frame is an office sheet's. It has
    /// no job by design; every other sheet is an engineer's and names its job.</summary>
    private bool IsOfficeSheet => OfficeMode || _frame.Office;

    /// <summary>Ian 22 Dec (Griffin 3.1): every sheet an engineer makes carries its Project #, a PDF as much as a saved sheet.</summary>
    private bool NeedsProjectNumber => !IsOfficeSheet && string.IsNullOrWhiteSpace(ProjectNumberBox.Text);

    private async void CreatePdfSheet_Click(object sender, RoutedEventArgs e)
    {
        if (NeedsProjectNumber)
        {
            _tell(CustomPdfSheetComposer.ProjectNumberFirst, "Standard Details - Create PDF Sheet", MessageBoxImage.Information);
            GoToStep(ComposeStep.Job); // the job line opens and the cursor is in the Project # box
            return;
        }

        if (!HasSheetName)
        {
            MessageBox.Show(this, "Give the sheet a name first.", "Standard Details - Create PDF Sheet", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_placements.Count == 0)
        {
            MessageBox.Show(this, "Add at least one detail to the sheet.", "Standard Details - Create PDF Sheet", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        ToggleBusy(true);
        try
        {
            PlacementsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            PlacementsGrid.CommitEdit(DataGridEditingUnit.Row, true);
            SummaryText.Text = "Building project PDF and drafting instructions...";
            var generatedUtc = DateTime.UtcNow;
            var spec = await BuildCanvasPdfSpecAsync(generatedUtc);

            var result = CustomPdfSheetComposer.BuildWithReport(spec);
            if (result.ArtIssues.Count > 0 && !ConfirmMissingCustomPdfArt(result.ArtIssues.Select(x => x.DetailNumber + ": " + x.Reason).ToList()))
            { SummaryText.Text = "Project PDF cancelled."; return; }
            var bytes = result.Pdf;
            var path = PromptForCustomSheetPath(generatedUtc);
            if (string.IsNullOrWhiteSpace(path))
            {
                SummaryText.Text = "Project PDF cancelled.";
                return;
            }

            await File.WriteAllBytesAsync(path, bytes);
            try
            {
                Kor.Operations.Shared.ShellOpen.Path(path);
                SummaryText.Text = $"Created project PDF: {path}. Add drawing markups in your PDF application and send the package to the drafter.";
            }
            catch (Exception openEx)
            {
                SummaryText.Text = $"Created project PDF: {path}";
                MessageBox.Show(
                    this,
                    $"The PDF was saved at:{Environment.NewLine}{path}{Environment.NewLine}{Environment.NewLine}It could not be opened automatically:{Environment.NewLine}{openEx.Message}",
                    "Standard Details - Create PDF Sheet",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            SummaryText.Text = "The project PDF could not be created.";
            MessageBox.Show(this, ex.Message, "Standard Details - Create PDF Sheet Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ToggleBusy(false);
        }
    }

    private bool ConfirmMissingCustomPdfArt(System.Collections.Generic.IReadOnlyList<string> missing)
    {
        var shown = missing.Take(20).ToList();
        var message = "These details have no captured art and will appear as labelled placeholders:"
                      + Environment.NewLine
                      + string.Join(Environment.NewLine, shown.Select(x => $"- {x}"));
        if (missing.Count > shown.Count)
        {
            message += Environment.NewLine + $"- ... {missing.Count - shown.Count} more";
        }

        message += Environment.NewLine + Environment.NewLine + "Continue?";
        return MessageBox.Show(this, message, "Standard Details - Missing PDF Art", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
    }

    // What the PDFs print and are named by is the user's own date and time; a zone is passed only by tests.
    internal static string CustomSheetFileName(DateTime generatedUtc, TimeZoneInfo? zone = null)
        => $"KOR-Custom-Sheet-{StandardDetailsWindow.LocalTime(generatedUtc, zone):yyyyMMdd-HHmmss}.pdf";

    internal static string CombinedPdfFileName(string jobNumber, string setName, DateTime generatedUtc, TimeZoneInfo? zone = null)
        => $"{SanitizeFileName(jobNumber)}-{SanitizeFileName(setName)}-{StandardDetailsWindow.LocalTime(generatedUtc, zone):yyyyMMdd-HHmm}.pdf";

    internal static string CaptureSource(DateTime? capturedAtUtc, TimeZoneInfo? zone = null)
        => capturedAtUtc is { } captured ? $"KOR catalogue drawing captured {StandardDetailsWindow.LocalTime(captured, zone):yyyy-MM-dd HH:mm}" : "No captured drawing";

    private string? PromptForCustomSheetPath(DateTime generatedUtc)
    {
        var fileName = CustomSheetFileName(generatedUtc);
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var dialog = new SaveFileDialog
        {
            Filter = "PDF|*.pdf",
            DefaultExt = ".pdf",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = fileName,
            InitialDirectory = Directory.Exists(documents) ? documents : string.Empty
        };

        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private void SheetHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateSheetCanvas();
    }

    private void PlacementThumb_DragStarted(object sender, DragStartedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ComposerPlacementDisplayRow row })
        {
            PlacementsGrid.SelectedItem = row;
        }
    }

    private void PlacementThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ComposerPlacementDisplayRow row })
        {
            return;
        }

        _placedByHand = true;
        var center = ReadPlacementCenter(row);
        var size = ComputePlacementSizeMm(row);
        var x = center.X + PixelsToMm(e.HorizontalChange);
        var y = center.Y + PixelsToMm(e.VerticalChange);
        if (SnapCheckBox.IsChecked == true)
        {
            x = Snap(x);
            y = Snap(y);
        }

        (x, y) = ClampCentre(x, y, size);
        SetPlacementCenter(row, x, y, updateText: true);
    }

    /// <summary>Keeps a job sheet's detail inside the drawing area. An office sheet's viewports are never moved by the
    /// composer: the published master has some crossing the edge, and they must save back where they were.</summary>
    private (double X, double Y) ClampCentre(double x, double y, (double Width, double Height) size)
        => _frame.Clamps
            ? (Clamp(x, size.Width / 2, SheetWidthMm - TitleBlockWidthMm - (size.Width / 2)),
               Clamp(y, size.Height / 2, SheetHeightMm - (size.Height / 2)))
            : (x, y);

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ComposerPlacementDisplayRow row })
        {
            return;
        }

        e.Handled = true;
        if (_frame.Office) return; // the corner is hidden there; a drag already under way changes nothing
        PlacementsGrid.SelectedItem = row;

        var size = ComputePlacementSizeMm(row);
        var verticalWidthDelta = PixelsToMm(e.VerticalChange) * row.ImageAspect;
        var horizontalWidthDelta = PixelsToMm(e.HorizontalChange);
        var widthDelta = Math.Abs(verticalWidthDelta) > Math.Abs(horizontalWidthDelta)
            ? verticalWidthDelta
            : horizontalWidthDelta;
        var width = Clamp(size.Width + widthDelta, MinPlacementWidthMm, MaxPlacementWidthMm);
        var scale = ClampInt((int)Math.Round(DefaultPlacementWidthMm * 100 / width), 1, 24000);
        var center = ReadPlacementCenter(row);
        row.FixedSizeMm = null; // resized by hand: from here on the composer's size rule applies
        _placedByHand = true;

        _syncingPlacementFields = true;
        try
        {
            row.ScaleText = scale.ToString(CultureInfo.InvariantCulture);
            SetPlacementCenter(row, center.X, center.Y, updateText: true);
        }
        finally
        {
            _syncingPlacementFields = false;
        }

        UpdatePlacementFromFields(row);
    }

    private async Task<BitmapSource?> LoadDetailThumbnailAsync(string detailNumber)
    {
        byte[]? bytes;
        try
        {
            bytes = await _loadArt(detailNumber);
        }
        catch
        {
            return null;
        }

        return DecodeArt(bytes);
    }

    /// <summary>A stored drawing's picture, decoded no wider than asked; null when there is none or it cannot be read. Also
    /// decodes the Details tab's thumbnails, off the screen's thread.</summary>
    internal static BitmapSource? DecodeArt(byte[]? bytes, int? width = null)
    {
        if (bytes is not { Length: > 0 }) return null;
        try
        {
            var bmp = new BitmapImage();
            using (var ms = new MemoryStream(bytes))
            {
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                if (width is { } pixels) bmp.DecodePixelWidth = pixels;
                bmp.StreamSource = ms;
                bmp.EndInit();
            }

            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private void Placements_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (ComposerPlacementDisplayRow row in e.OldItems)
            {
                row.PropertyChanged -= Placement_PropertyChanged;
            }
        }

        if (e.NewItems is not null)
        {
            foreach (ComposerPlacementDisplayRow row in e.NewItems)
            {
                row.PropertyChanged += Placement_PropertyChanged;
                UpdatePlacementFromFields(row);
            }
        }

        RenumberPlacements(); // Griffin 3.3: added, removed or moved - the sheet's details are 1..N in the list's order
        SyncTicksToSheet(); // Griffin 3.2: what is on the sheet is what is ticked
        UpdatePlacementSummary();
    }

    /// <summary>Row 10472 (Ian 22 Dec #159021): each detail on a JOB sheet has the number of its place in the list, 1..N - the order
    /// Add to set stores and the PDF prints. Office standard sheets are not numbered.</summary>
    private void RenumberPlacements()
    {
        for (var i = 0; i < _placements.Count; i++) _placements[i].SetSheetNumber(i + 1, numbered: !_frame.Office);
    }

    /// <summary>What the save is told when the database kept fewer job titles than were sent; null when it kept them all. A database
    /// without db 213 keeps none and its result row has no count (<paramref name="stored"/> null).</summary>
    internal static string? JobTitlesNotKept(int sent, int? stored)
        => sent == 0 || stored == sent ? null
            : stored is null
                ? $"The sheet is saved, but its {StandardDetailsWindow.Plural(sent, "job title")} {(sent == 1 ? "was" : "were")} not: this database does not hold job titles yet. "
                  + "They are still on the canvas, and Create PDF sheet prints them. Tell the Standard Details gatekeeper."
                : $"The sheet is saved, but the database kept {stored} of its {StandardDetailsWindow.Plural(sent, "job title")}. Open the sheet again (Edit sheet) to see what was kept.";

    private void Placement_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_syncingPlacementFields || sender is not ComposerPlacementDisplayRow row)
        {
            return;
        }

        if (e.PropertyName is nameof(ComposerPlacementDisplayRow.Instructions) or nameof(ComposerPlacementDisplayRow.JobTitle)) RefreshActionStates(); // a note or a job title was written
        if (e.PropertyName is nameof(ComposerPlacementDisplayRow.ScaleText))
        {
            row.FixedSizeMm = null; // a size typed (or Fit layout) replaces the stored box
        }

        if (e.PropertyName is nameof(ComposerPlacementDisplayRow.XmmText)
            or nameof(ComposerPlacementDisplayRow.YmmText)
            or nameof(ComposerPlacementDisplayRow.ScaleText))
        {
            _placedByHand |= !_fitting; // typed: drags and the fit's own positions are written under the sync guard
            UpdatePlacementFromFields(row);
        }
    }

    private void UpdateSheetCanvas()
    {
        var availableWidth = Math.Max(1, SheetHost.ActualWidth - 4);
        var availableHeight = Math.Max(1, SheetHost.ActualHeight - 4);
        _sheetPxPerMm = Math.Min(availableWidth / SheetWidthMm, availableHeight / SheetHeightMm);

        var width = SheetWidthMm * _sheetPxPerMm;
        var height = SheetHeightMm * _sheetPxPerMm;
        SheetCanvas.Width = width;
        SheetCanvas.Height = height;
        foreach (var layer in new FrameworkElement[] { PlacementArt, PlacementItems, PlacementLabels })
        {
            layer.Width = width;
            layer.Height = height;
        }

        SheetPaper.Width = width;
        SheetPaper.Height = height;
        Canvas.SetLeft(SheetPaper, 0);
        Canvas.SetTop(SheetPaper, 0);

        var titleWidth = MmToPixels(TitleBlockWidthMm);
        TitleBlockRegion.Width = titleWidth;
        TitleBlockRegion.Height = height;
        Canvas.SetLeft(TitleBlockRegion, width - titleWidth);
        Canvas.SetTop(TitleBlockRegion, 0);

        PositionTitleBlockLine(TitleBlockTopLine, width - titleWidth, height * 0.68, width, height * 0.68);
        PositionTitleBlockLine(TitleBlockMiddleLine, width - titleWidth, height * 0.78, width, height * 0.78);
        PositionTitleBlockLine(TitleBlockBottomLine, width - titleWidth, height * 0.9, width, height * 0.9);

        foreach (var row in _placements)
        {
            UpdatePlacementFromFields(row);
        }
    }

    private static void PositionTitleBlockLine(System.Windows.Shapes.Line line, double x1, double y1, double x2, double y2)
    {
        line.X1 = x1;
        line.Y1 = y1;
        line.X2 = x2;
        line.Y2 = y2;
    }

    private void UpdatePlacementFromFields(ComposerPlacementDisplayRow row)
    {
        var center = ReadPlacementCenter(row);
        var size = ComputePlacementSizeMm(row);
        var (x, y) = ClampCentre(center.X, center.Y, size);
        SetPlacementCenter(row, x, y, updateText: x != center.X || y != center.Y);
    }

    private (double X, double Y) ReadPlacementCenter(ComposerPlacementDisplayRow row)
    {
        var x = TryParseDouble(row.XmmText, out var parsedX) ? parsedX : SheetWidthMm / 2;
        var y = TryParseDouble(row.YmmText, out var parsedY) ? parsedY : SheetHeightMm / 2;
        return (x, y);
    }

    private void SetPlacementCenter(ComposerPlacementDisplayRow row, double xMm, double yMm, bool updateText)
    {
        var size = ComputePlacementSizeMm(row);
        (xMm, yMm) = ClampCentre(xMm, yMm, size);

        _syncingPlacementFields = true;
        try
        {
            if (updateText)
            {
                row.XmmText = FormatMm(xMm);
                row.YmmText = FormatMm(yMm);
            }

            row.SetCanvasRect(
                MmToPixels(xMm - (size.Width / 2)),
                MmToPixels(yMm - (size.Height / 2)),
                MmToPixels(size.Width),
                MmToPixels(size.Height));
        }
        finally
        {
            _syncingPlacementFields = false;
        }
    }

    private (double Width, double Height) ComputePlacementSizeMm(ComposerPlacementDisplayRow row)
    {
        // A placement opened from a project set keeps its stored box exactly until the user resizes it: the composer's
        // size rule (155 mm at 100, aspect from the thumbnail, at most 90% of the height) would otherwise move every
        // office viewport on open and save it back changed.
        if (row.FixedSizeMm is { } fixedSize) return fixedSize;
        var scale = TryParseScale(row.ScaleText) ?? 100;
        var width = Clamp(DefaultPlacementWidthMm * 100 / scale, MinPlacementWidthMm, MaxPlacementWidthMm);
        var height = width / Math.Max(0.2, row.ImageAspect);
        if (height > SheetHeightMm * 0.9)
        {
            height = SheetHeightMm * 0.9;
            width = height * row.ImageAspect;
        }

        return (width, height);
    }

    private (double X, double Y) FindFreeSpot(double widthMm, double heightMm)
    {
        if (TryFindFreeSpot(widthMm, heightMm, out var spot)) return spot;
        throw new InvalidOperationException(_frame.Office || FitsItself // Fit layout is not the answer: it would move the master's viewports, or it has just refused
            ? "This sheet has no free space for that drawing. Resize or remove a drawing, or prepare another sheet."
            : "This sheet has no free space for that drawing. Click Fit layout to make room, then add it again, or start a new sheet.");
    }

    private bool TryFindFreeSpot(double widthMm, double heightMm, out (double X, double Y) spot)
    {
        var margin = 20;
        var step = 25;
        for (var y = margin + (heightMm / 2); y <= SheetHeightMm - (heightMm / 2); y += step)
        {
            for (var x = margin + (widthMm / 2); x <= SheetWidthMm - TitleBlockWidthMm - (widthMm / 2) - margin; x += step)
            {
                if (!_placements.Any(p => Overlaps(x, y, widthMm, heightMm, p)))
                {
                    spot = (x, y);
                    return true;
                }
            }
        }

        spot = default;
        return false;
    }

    /// <summary>Griffin 1.2 (row 10472): whether Add would find room for one more detail of the usual size (155 mm wide, 4:3, the
    /// size Add gives a detail with no drawing) - the same rule Add follows: the whole sheet refitted while it fits itself, else a
    /// free spot (FindFreeSpot). A real drawing of another shape may still not fit; Add then says so and adds nothing.</summary>
    private bool HasRoomForAnother()
    {
        if (_placements.Count == 0) return true;
        var probe = new ComposerPlacementDisplayRow();
        if (FitsItself && FitWidths(_placements.Append(probe).ToList()) is not null) return true;
        var size = ComputePlacementSizeMm(probe);
        return TryFindFreeSpot(size.Width, size.Height, out _);
    }

    /// <summary>The words beside "Details on this sheet": nothing while the sheet is empty, otherwise whether another detail fits.</summary>
    internal static string RoomSign(bool room, int placements) => placements == 0 ? string.Empty
        : room ? "✓ Room for another" : "✕ Sheet full";

    /// <summary>The sign's whole sentence, when pointed at.</summary>
    internal static string RoomSignTip(bool room) => room
        ? "Add will find room for another detail of the usual size on this sheet."
        : "No room for another detail of the usual size: Fit layout may make room, or start a new sheet for more.";

    private bool Overlaps(double xMm, double yMm, double widthMm, double heightMm, ComposerPlacementDisplayRow row)
    {
        var center = ReadPlacementCenter(row);
        var size = ComputePlacementSizeMm(row);
        var left = xMm - (widthMm / 2);
        var right = xMm + (widthMm / 2);
        var top = yMm - (heightMm / 2);
        var bottom = yMm + (heightMm / 2);
        var rowLeft = center.X - (size.Width / 2);
        var rowRight = center.X + (size.Width / 2);
        var rowTop = center.Y - (size.Height / 2);
        var rowBottom = center.Y + (size.Height / 2);
        return left < rowRight && right > rowLeft && top < rowBottom && bottom > rowTop;
    }

    private double MmToPixels(double mm) => mm * _sheetPxPerMm;

    private double PixelsToMm(double pixels) => pixels / Math.Max(0.0001, _sheetPxPerMm);

    /// <summary>A centre kept inside [min, max] once written to 0.1 mm (FormatMm): rounded up from below min, down from above max.</summary>
    private static double Inside(double value, double min, double max)
        => value < min + 0.05 ? Math.Ceiling(min * 10) / 10 : value > max - 0.05 ? Math.Floor(max * 10) / 10 : value;

    private static double Snap(double value) => Math.Round(value / SnapGridMm) * SnapGridMm;

    private static double Clamp(double value, double min, double max) => Math.Min(Math.Max(value, min), max);

    private static int ClampInt(int value, int min, int max) => Math.Min(Math.Max(value, min), max);

    private static string FormatMm(double value) => Math.Round(value, 1).ToString("0.#", CultureInfo.InvariantCulture);

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        var cleaned = new string(value.Trim()
            .Select(ch => invalid.Contains(ch) ? '-' : ch)
            .ToArray());
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"\s+", "-");
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, "-{2,}", "-").Trim('-', '.');
        return string.IsNullOrWhiteSpace(cleaned) ? "KOR-Custom-Sheet" : cleaned;
    }

    private static bool TryParseDouble(string text, out double value)
        => double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static int? TryParseScale(string text)
    {
        return int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= 1
            ? value
            : null;
    }

    private static SheetComposerOccupiedDetail? FindOccupancy(
        string detailNumber,
        string canonicalViewName,
        System.Collections.Generic.IReadOnlyDictionary<string, SheetComposerOccupiedDetail> occupied)
    {
        if (occupied.TryGetValue(detailNumber, out var byNumber))
        {
            return byNumber;
        }

        return occupied.Values.FirstOrDefault(x => string.Equals(x.ViewName, canonicalViewName, StringComparison.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------------------------ project detail sets (row 9666)
    // A job's own sheets of approved details, saved in KorStandards through the db 197/198/200 procedures; the office
    // standard sheets are the same thing with Owner 'office', for the gatekeeper only. Nothing here touches the MASTER
    // (Ian #124982: a project set never saves to MASTER) - and nothing in this window writes a Revit file.

    private const string NewSetChoice = "New set…";
    private const string ProjectSetCaption = "Standard Details - Project set";
    private readonly KorStandardsPromoterRepository? _projectSetWriter;
    private readonly bool _canContribute;
    private readonly string _actorIdentity;
    // detail.RetireProjectSet through the promoter writer; a field so a UI test can stand in for the database (row 9672).
    private readonly Func<int, string, string, Task<(bool ok, string message)>> _retireProjectSet;
    // Rename set (detail.SaveProjectSet with the set's id) and the box that asks for the name: fields so a test stands in for both.
    private readonly Func<ProjectSetSave, string, Task<(bool ok, string message)>> _renameProjectSet;
    private readonly Func<string, string, string?> _askText;
    // detail.RemoveProjectSheet (Remove sheet and a sheet row's x); a field for the same reason.
    private readonly Func<int, string, Task<(bool ok, string message)>> _removeProjectSheet;
    private readonly ObservableCollection<ProjectSheetRow> _setSheets = new();
    private string _loadedSetInstructions = string.Empty;
    private bool _instructionsFromSet; // the instructions box holds a chosen set's instructions, not the user's own
    private string _loadedSetName = string.Empty; // the set _loadedSetInstructions was read from, for the question that names it
    // Row 10595: the two reloads that never ask about typed instructions. After a save the set's own are shown (the save decided what
    // the set holds); after Rename set or Remove sheet what was typed stays (review 6078) - for THAT set only (ledger row 24): when it
    // is gone from the list (retired by someone else meanwhile) and another set is chosen in its place, the question is asked as ever.
    private bool _reloadTakesTheSets;
    private int? _reloadKeepsTypedFor;
    // Ledger row 23: the set the person last answered "Keep what I typed" over, with that set's instructions as they were then. While
    // it stays the chosen set and its instructions stay those, listing the sets again (Find sets) does not ask the same question again.
    // Forgotten when another set, "New set…" or the set's own text takes the box, and so after a save.
    private (int SetId, string SetText)? _keptTypedOver;
    private int? _openSheetId;
    private int? _openSheetSetId;
    // F23 (db 208): the version each sheet was opened (or last saved) at, by sheet id - what its next save names as @ExpectedRowVersion.
    private readonly System.Collections.Generic.Dictionary<int, byte[]?> _openedAtVersion = new();
    private string _jobNumberBeforeOffice = string.Empty;
    private string _jobInstructionsBeforeOffice = string.Empty;
    private bool _jobInstructionsFromSetBeforeOffice;
    private (string Instructions, string Name) _jobLoadedSetBeforeOffice = (string.Empty, string.Empty); // row 10595: what "edited" is judged against
    private string _jobSheetNameBeforeOffice = string.Empty;
    private (System.Collections.Generic.List<ComposerPlacementDisplayRow> Rows, ProjectSheetFrame Frame, int? OpenSheetId, int? OpenSetId)? _jobCanvasBeforeOffice;
    private (string? SavedSheet, bool NotesSkipped, bool NewSheetStarted, bool PlacedByHand) _jobGuideBeforeOffice;
    private bool _applyingSets;
    private bool _keepingOfficeOpen; // the office switch is being put back on after the person said no to leaving

    internal const string LeaveOfficeQuestion = "Leave the office standard sheets? The office sheet on the canvas has changes that are not saved, and they are lost.";

    private bool OfficeMode => OfficeSetsCheckBox.IsChecked == true && _canPublish;
    private string CurrentOwner => OfficeMode ? ProjectSetAccess.OfficeOwner : ProjectSetAccess.JobOwner;
    private string CurrentJobNumber => OfficeMode ? ProjectSetAccess.OfficeJobNumber : ProjectNumberBox.Text.Trim();
    private ProjectSetRow? ChosenSet => SetCombo.SelectedItem as ProjectSetRow;

    private bool RefuseProjectSetAction()
    {
        var refusal = _projectSetWriter is null
            ? "Project sets need the KorStandards promoter connection (App.config: KorStandardsPromoterDb)."
            : ProjectSetAccess.Refusal(CurrentOwner, _canContribute, _canPublish);
        if (refusal is null) return false;
        MessageBox.Show(this, refusal, ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Information);
        return true;
    }

    private void ProjectNumberBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) JudgeField();
        if (e.Key == Key.Enter && !_busy && ProjectSetPanel.Visibility == Visibility.Visible)
        {
            e.Handled = true;
            FindSets_Click(sender, new RoutedEventArgs());
        }
    }

    private void ProjectSetInput_Changed(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox typed && ReferenceEquals(typed, _focusedField)) _typing = true;
        // A set belongs to one job: a different Project # must not leave the old job's set chosen for Save.
        if (ReferenceEquals(sender, ProjectNumberBox) && ChosenSet is { } chosen
            && !string.Equals(chosen.JobNumber, CurrentJobNumber, StringComparison.OrdinalIgnoreCase))
        {
            _setsFoundFor = null; // the list is emptied: typing the number back does not fill it
            ApplySetChoices(Array.Empty<ProjectSetRow>(), null);
            return;
        }

        RefreshActionStates();
    }

    private async void FindSets_Click(object sender, RoutedEventArgs e) => await LoadSetsAsync(selectId: null);

    private async void OfficeSets_Changed(object sender, RoutedEventArgs e)
    {
        if (_keepingOfficeOpen) return;
        // F22 (O-A leftover, 18 Dec): switching the office sheets off drops the office sheet on the canvas, so it asks first when that
        // sheet has changes not saved (as Edit sheet does); on "no" the switch goes back on and nothing is touched.
        if (!OfficeMode && _canPublish && _frame.Office
            && AsksBeforeOpening(_placements.Count, sameSheet: true, _savedSheet, SheetSnapshot(office: true))
            && !_ask(LeaveOfficeQuestion))
        {
            _keepingOfficeOpen = true;
            try
            {
                OfficeSetsCheckBox.IsChecked = true;
            }
            finally
            {
                _keepingOfficeOpen = false;
            }

            return;
        }

        // The job's whole sheet - number, instructions, name, the details on the canvas, its frame and which saved sheet it
        // is - is put aside while the office sets are open, and comes back after. Nothing of a job's sheet can be added to
        // an office set by switching.
        var restoreOpen = ((int?)null, (int?)null);
        if (OfficeMode)
        {
            _jobNumberBeforeOffice = ProjectNumberBox.Text;
            _jobInstructionsBeforeOffice = ProjectInstructionsBox.Text;
            _jobInstructionsFromSetBeforeOffice = _instructionsFromSet;
            _jobLoadedSetBeforeOffice = (_loadedSetInstructions, _loadedSetName);
            _instructionsFromSet = false; // the box is emptied for the office sets just below
            _jobSheetNameBeforeOffice = SheetNameBox.Text;
            // Review 6085: whether the sheet put aside has unsaved changes, judged now (its snapshot needs it on the canvas), for closing.
            _jobAsideUnsaved = HasUnsavedChanges(_placements.Count, _savedSheet, SheetSnapshot(office: false));
            _jobCanvasBeforeOffice = (_placements.ToList(), _frame, _openSheetId, _openSheetSetId);
            _jobGuideBeforeOffice = (_savedSheet, _notesSkipped, _newSheetStarted, _placedByHand);
            (_notesSkipped, _newSheetStarted) = (false, false);
            ProjectNumberBox.Text = ProjectSetAccess.OfficeJobNumber;
            ProjectInstructionsBox.Text = string.Empty;
            SheetNameBox.Text = string.Empty;
            _placements.Clear();
        }
        else
        {
            ProjectNumberBox.Text = _jobNumberBeforeOffice;
            ProjectInstructionsBox.Text = _jobInstructionsBeforeOffice;
            // Back with whatever it held: a set's instructions stay marked as the set's, so the emptied choices below
            // ("New set…" until Find sets) clear them rather than let Add to set give them to a new set (review 4935).
            _instructionsFromSet = _jobInstructionsFromSetBeforeOffice;
            // Row 10595: with the text of the job's set they were read from, not the office set's shown meanwhile - the choices emptied
            // below clear the set's own text and ask about an edited one.
            (_loadedSetInstructions, _loadedSetName) = _jobLoadedSetBeforeOffice;
            SheetNameBox.Text = _jobSheetNameBeforeOffice;
            _placements.Clear();
            if (_jobCanvasBeforeOffice is { } kept)
            {
                SetFrame(kept.Frame);
                foreach (var row in kept.Rows) _placements.Add(row);
                restoreOpen = (kept.OpenSheetId, kept.OpenSetId);
                _jobCanvasBeforeOffice = null;
            }
        }

        // An office sheet is no job's handoff: no Project # to type over, no project instructions, and no master number
        // (its number is its shell's, in the panel). The panel is titled for what is open.
        var jobOnly = OfficeMode ? Visibility.Collapsed : Visibility.Visible;
        ProjectHandoffRow.Visibility = jobOnly;
        ProjectInstructionsLabel.Visibility = jobOnly;
        ProjectInstructionsBox.Visibility = jobOnly;
        ProjectSetTitleText.Text = OfficeMode ? "Office standard sheets" : "Job set";
        ProjectNumberBox.IsReadOnly = OfficeMode;
        ShellNumberLabel.Visibility = OfficeMode ? Visibility.Visible : Visibility.Collapsed;
        ShellSheetNumberBox.Visibility = ShellNumberLabel.Visibility;

        ForgetOpenSheet();
        if (_placements.Count == 0) SetFrame(OfficeMode ? new ProjectSheetFrame(ProjectSheetFrame.DefaultWidthMm, ProjectSheetFrame.DefaultHeightMm, true) : ProjectSheetFrame.DefaultJob);
        ApplySetChoices(Array.Empty<ProjectSetRow>(), null);
        // Back on the job: the sheet that was open stays the one Update in set replaces, once its set is found again.
        (_openSheetId, _openSheetSetId) = restoreOpen;
        if (!OfficeMode) (_savedSheet, _notesSkipped, _newSheetStarted, _placedByHand) = _jobGuideBeforeOffice;
        SummaryText.Text = OfficeMode
            ? "Office standard sheets: pick a set (Find sets), or name a new one. The job's sheet is put aside."
            : $"Back on project {ProjectNumberBox.Text.Trim()}: its sheet is back on the canvas. Find sets to pick its set again.";
        JudgeField(); // the boxes were just filled here, not typed in
        // Data loads once the window is up, as the catalogue does (Window_Loaded); a window built but not yet shown reads nothing.
        if (OfficeMode && IsLoaded) await LoadSetsAsync(selectId: null);
    }

    private async Task LoadSetsAsync(int? selectId)
    {
        if (RefuseProjectSetAction()) return;
        var job = CurrentJobNumber;
        if (string.IsNullOrWhiteSpace(job))
        {
            MessageBox.Show(this, CustomPdfSheetComposer.ProjectNumberFirst, ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        ToggleBusy(true);
        try
        {
            var sets = await _loadSets(job, CurrentOwner);
            _setsFoundFor = job;
            ApplySetChoices(sets, selectId);
            SummaryText.Text = sets.Count == 0
                ? OfficeMode ? $"No sets saved for {job} yet. Name a new set to start one." : $"No sets saved for {job} yet. Add to set starts a new set (named on the Job set line)."
                : $"{StandardDetailsWindow.Plural(sets.Count, "set")} saved for {job}. Picked \"{ChosenSet?.Name}\": choose another in the Set list, or New set to name one.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ToggleBusy(false);
        }

        if (ChosenSet is { } chosen) await LoadSetSheetsAsync(chosen.Id);
    }

    private void ApplySetChoices(IReadOnlyList<ProjectSetRow> sets, int? selectId)
    {
        _applyingSets = true;
        try
        {
            var choices = new System.Collections.Generic.List<object>(sets);
            choices.Add(NewSetChoice);
            SetCombo.ItemsSource = choices;
            SetCombo.SelectedItem = sets.FirstOrDefault(s => s.Id == selectId) ?? (object?)sets.FirstOrDefault() ?? NewSetChoice;
        }
        finally
        {
            _applyingSets = false;
        }

        ApplyChosenSet();
    }

    private async void SetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_applyingSets) return;
        var wasOpen = JobSetOverlay.Visibility == Visibility.Visible;
        _newSheetStarted = false;
        ApplyChosenSet();
        // Ledger row 25 (reviews 6103-6104): "New set…" picked in the open job set moves the step on (a job's new set needs no name),
        // which shut the box before a name could be typed. It stays open until the next step.
        if (wasOpen && ChosenSet is null) HoldJobSet(true, CurrentProjectSetState());
        if (ChosenSet is { } chosen) await LoadSetSheetsAsync(chosen.Id);
    }

    // Board row 10595 (Ian: nothing a person typed is dropped silently): the words of the question asked before a set's instructions,
    // or an empty box, replace general project instructions the person typed. One source for the window and its pictures.
    internal const string KeepWhatITyped = "Keep what I typed";
    internal const string UseTheSets = "Use the set's instructions";
    internal const string ClearTheBox = "Clear the box";

    /// <summary>A set is chosen and the box holds the person's own words, not that set's.</summary>
    internal static string KeepTypedQuestion(string setName, bool setHasInstructions)
        => (setHasInstructions
                ? $"You typed general project instructions, and the set \"{setName}\" has its own. Keep what you typed, or use the set's? "
                : $"You typed general project instructions, and the set \"{setName}\" has none. Keep what you typed, or clear the box? ")
            + "What you keep is saved as the set's instructions the next time you save a sheet to it.";

    /// <summary>No set is chosen any more ("New set…", another Project #) and the box holds the left set's instructions, edited.</summary>
    internal static string KeepEditedQuestion(string leftSetName)
        => $"You changed the general project instructions of the set \"{leftSetName}\", and that set is no longer the one chosen. "
            + "Keep what you typed for a new set, or clear the box?";

    private void ApplyChosenSet()
    {
        var chosen = ChosenSet;
        var isNew = chosen is null;
        NewSetNameLabel.Visibility = isNew ? Visibility.Visible : Visibility.Collapsed;
        NewSetNameBox.Visibility = NewSetNameLabel.Visibility;
        NewSetDefaultText.Visibility = isNew && !OfficeMode ? Visibility.Visible : Visibility.Collapsed;
        // A long set name is trimmed in the box (the sheet count stays); the whole name is in the tooltip.
        SetCombo.ToolTip = chosen is null ? "The sets of this project. Pick one, or New set to name another." : $"{chosen.Name} ({chosen.SheetCountText})";
        _setSheets.Clear();
        // Board row 10595: what the box holds is the PERSON'S when it is not empty and not the text of the set being left - typed before
        // any set was shown, or that set's text edited. Nothing of theirs is replaced without a question. An office set's instructions
        // are never typed here (the box is hidden while the office sets are open), so nothing is asked there.
        var typed = ProjectInstructionsBox.Text.Trim();
        var leftText = _instructionsFromSet ? _loadedSetInstructions.Trim() : string.Empty;
        var theirs = !OfficeMode && typed.Length > 0 && !string.Equals(typed, leftText, StringComparison.Ordinal);
        if (chosen is not null)
        {
            var incoming = chosen.Instructions ?? string.Empty;
            // Asked only when the set's text differs from theirs (the sets are listed again after every save: equal text is not asked
            // about). Not asked after a save (the save, or its own question, already decided what the set holds), after a rename or a
            // sheet removed when this is that same set (kept), or when "Keep what I typed" was already the answer over this set's text.
            var setText = incoming.Trim();
            var quiet = _reloadKeepsTypedFor == chosen.Id;
            var answered = _keptTypedOver is { } kept && kept.SetId == chosen.Id && string.Equals(kept.SetText, setText, StringComparison.Ordinal);
            var keep = theirs && !string.Equals(typed, setText, StringComparison.Ordinal) && !_reloadTakesTheSets
                && (quiet || answered || _askEither(KeepTypedQuestion(chosen.Name, setText.Length > 0), KeepWhatITyped,
                    setText.Length > 0 ? UseTheSets : ClearTheBox));
            _loadedSetInstructions = incoming; // what the set holds: the next save sends the box's text when it differs
            _loadedSetName = chosen.Name;
            if (keep)
            {
                // Theirs, with this set chosen: "New set…" afterwards leaves it, and another set asks again. Kept without a question
                // (a rename, a sheet removed) it stays what it was: the set's text edited is still asked about when the set is left.
                if (!quiet)
                {
                    _instructionsFromSet = false;
                    _keptTypedOver = (chosen.Id, setText);
                }
            }
            else
            {
                ProjectInstructionsBox.Text = incoming;
                _keptTypedOver = null;
                _instructionsFromSet = true;
            }
        }
        else if (_instructionsFromSet)
        {
            // "New set…" after a set was shown (walk 2, 8 Dec): the box held THAT set's instructions, and Add to set would have
            // saved them with the new set. Cleared when they are as the set has them; edited, the person is asked (row 10595) and
            // what they keep is their own. Instructions typed before any set was shown are the user's and stay.
            if (!(theirs && _askEither(KeepEditedQuestion(_loadedSetName), KeepWhatITyped, ClearTheBox))) ProjectInstructionsBox.Text = string.Empty;
            _loadedSetInstructions = string.Empty;
            _instructionsFromSet = false;
        }

        if (chosen is null) _keptTypedOver = null;
        if (chosen is null || chosen.Id != _openSheetSetId) ForgetOpenSheet();
        RefreshActionStates();
    }

    private async Task LoadSetSheetsAsync(int setId, int? selectSheetId = null)
    {
        ToggleBusy(true);
        try
        {
            var content = await _loadSetContent(setId);
            _setSheets.Clear();
            foreach (var sheet in content.Sheets) _setSheets.Add(sheet);
            MarkSheetOnCanvas();
            if (selectSheetId is { } id) SetSheetsList.SelectedItem = _setSheets.FirstOrDefault(s => s.Id == id);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ToggleBusy(false);
        }
    }

    private void SetSheetsList_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshActionStates();

    private void SetSheetsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && FindParent<ListBoxItem>(source) is null) return;
        OpenSetSheet_Click(sender, new RoutedEventArgs());
    }

    // Review 6085: while Add to set is in flight (its reads and the save) the sheet does not change under it - ticks made meanwhile, here or
    // in the main window, are held and applied after - and what is recorded as saved is what was sent.
    private bool _saving;
    private readonly System.Collections.Generic.List<(DocumentRow Row, bool On)> _heldTicks = new();

    private async void SaveToProject_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _saving) return;
        _saving = true;
        try
        {
            await SaveToProjectAsync();
        }
        finally
        {
            _saving = false;
            var held = _heldTicks.ToList();
            _heldTicks.Clear();
            foreach (var (row, on) in held) Picks_Ticked(row, on);
            RetickSheet(); // a Clear made elsewhere during the save (review 6090)
        }
    }

    private async Task SaveToProjectAsync()
    {
        if (RefuseProjectSetAction()) return;
        PlacementsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        PlacementsGrid.CommitEdit(DataGridEditingUnit.Row, true);

        ProjectSetSave? setSave;
        ProjectSheetSave sheetSave;
        var chosen = ChosenSet;
        var reused = false;
        System.Collections.Generic.List<ComposerPlacementDisplayRow> sent;
        ProjectSheetSaveResult result;
        // Busy from the first read (review 6078): a second click while the set is looked up must not save the sheet twice.
        ToggleBusy(true);
        try
        {
            if (chosen is null && !OfficeMode && !string.IsNullOrWhiteSpace(CurrentJobNumber))
            {
                // Griffin 3.1 (row 10472): "New set…" with no name typed is the job's "Details" set. A live set of that name (or of the name
                // typed) is the job's already - one live name per job (UX_ProjectSet_LiveName, db 197) - so the sheet goes into it.
                try
                {
                    var name = NewSetName();
                    chosen = (await _loadSets(CurrentJobNumber, ProjectSetAccess.JobOwner))
                        .FirstOrDefault(s => string.Equals(s.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));
                    reused = chosen is not null;
                }
                catch (Exception ex)
                {
                    _tell(ex.Message, ProjectSetCaption + " - not saved", MessageBoxImage.Warning);
                    return;
                }
            }

            sent = _placements.ToList(); // in the order BuildProjectSave writes them
            try
            {
                (setSave, sheetSave) = BuildProjectSave(chosen, reused);
            }
            catch (InvalidOperationException ex)
            {
                _tell(ex.Message, ProjectSetCaption, MessageBoxImage.Information);
                return;
            }

            try
            {
                result = await _saveSetAndSheet(setSave, chosen?.Id, sheetSave, _actorIdentity);
            }
            catch (Exception ex)
            {
                result = new ProjectSheetSaveResult(false, ex.Message, null, null);
            }
        }
        finally
        {
            ToggleBusy(false);
        }

        if (!result.Ok)
        {
            // The database's own words (e.g. 51974: the details that are not approved), unchanged; F23's stale save in words to act on.
            _tell(result.Message, ProjectSetCaption + " - not saved", MessageBoxImage.Warning);
            return;
        }

        if (result.ProjectSheetId is { } savedId) _openedAtVersion[savedId] = result.RowVersion; // F23: the next save names this version
        // Review 5606: what was just saved is now each detail's saved box, so F21's edge check compares a later move with it, not with
        // the box the sheet was opened with.
        foreach (var (row, saved) in sent.Zip(sheetSave.Placements))
            row.StoredBox = ((double)saved.LeftMm, (double)saved.TopMm, (double)saved.WidthMm, (double)saved.HeightMm);
        _openSheetId = result.ProjectSheetId;
        _openSheetSetId = result.ProjectSetId;
        NewSetNameBox.Text = string.Empty;
        SummaryText.Text = result.Message;
        _reloadTakesTheSets = true; // row 10595: the box shows what the set now holds, with no second question
        try
        {
            await LoadSetsAsync(result.ProjectSetId);
        }
        finally
        {
            _reloadTakesTheSets = false;
        }

        if (result.ProjectSetId is { } setId) await LoadSetSheetsAsync(setId, result.ProjectSheetId);
        _openSheetId = result.ProjectSheetId;
        _openSheetSetId = result.ProjectSetId;
        MarkSheetOnCanvas();
        // Saved as it was sent (review 6085: a tick held during the save comes after), with the instructions the set now holds (review 6090:
        // a reused set keeps its own unless replaced): the next step is the PDF.
        (_newSheetStarted, _savedSheet) = (false, SheetSnapshot(OfficeMode, sent));
        SummaryText.Text = result.Message; // not the set count the reload left there
        // db 213: the procedure counts the job titles it stored; fewer than were sent is said, never left to be found on reopening.
        if (JobTitlesNotKept(sheetSave.Placements.Count(p => p.JobTitle is not null), result.JobTitles) is { } notKept)
        {
            SummaryText.Text = notKept;
            _tell(notKept, ProjectSetCaption, MessageBoxImage.Warning);
        }
        RefreshActionStates();
    }

    /// <summary>What Add to set / Update in set sends: the set (only when new or its instructions changed) and this sheet, every
    /// placement in the stored frame. Refuses here, before the database, what the database would refuse less clearly.</summary>
    /// <param name="reused">The job's live set of the new set's name, found by Add to set: its own instructions stay unless some were typed
    /// here, and then they replace them only when the person says so.</param>
    private (ProjectSetSave? Set, ProjectSheetSave Sheet) BuildProjectSave(ProjectSetRow? chosen, bool reused)
    {
        var job = CurrentJobNumber;
        if (string.IsNullOrWhiteSpace(job)) throw new InvalidOperationException(CustomPdfSheetComposer.ProjectNumberFirst);
        if (job.Length > ProjectSetPayload.MaxJobNumber) throw new InvalidOperationException($"The Project # is longer than {ProjectSetPayload.MaxJobNumber} characters.");
        var sheetName = SheetNameBox.Text.Trim();
        if (sheetName.Length == 0) throw new InvalidOperationException("Give the sheet a name first.");
        if (sheetName.Length > ProjectSetPayload.MaxName) throw new InvalidOperationException($"The sheet name is longer than {ProjectSetPayload.MaxName} characters.");
        if (_placements.Count == 0) throw new InvalidOperationException("Add at least one detail to the sheet.");
        var shellNumber = OfficeMode ? ShellSheetNumberBox.Text.Trim() : null;
        if (OfficeMode && string.IsNullOrWhiteSpace(shellNumber)) throw new InvalidOperationException("An office sheet needs its shell's sheet number.");
        if (shellNumber is { Length: > ProjectSetPayload.MaxSheetNumber }) throw new InvalidOperationException($"The sheet number is longer than {ProjectSetPayload.MaxSheetNumber} characters.");
        var instructions = ProjectInstructionsBox.Text.Trim();
        if (instructions.Length > ProjectSetPayload.MaxSetInstructions) throw new InvalidOperationException($"The set instructions are longer than {ProjectSetPayload.MaxSetInstructions} characters.");

        ProjectSetSave? set = null;
        if (chosen is null)
        {
            var name = NewSetName();
            if (name.Length == 0) throw new InvalidOperationException("Name the new set, or pick one of this project's sets.");
            if (name.Length > ProjectSetPayload.MaxName) throw new InvalidOperationException($"The set name is longer than {ProjectSetPayload.MaxName} characters.");
            set = new ProjectSetSave(null, job, name, instructions, CurrentOwner);
        }
        else if (reused)
        {
            if (instructions.Length > 0 && !string.Equals(instructions, chosen.Instructions.Trim(), StringComparison.Ordinal)
                && _ask(string.IsNullOrWhiteSpace(chosen.Instructions)
                    ? $"This job already has a set called \"{chosen.Name}\": the sheet goes into it. Save your general project instructions with it?"
                    : $"This job already has a set called \"{chosen.Name}\", with its own general project instructions: the sheet goes into it. Replace its instructions with yours?"))
                set = new ProjectSetSave(chosen.Id, chosen.JobNumber, chosen.Name, instructions, chosen.Owner);
        }
        else if (!string.Equals(instructions, _loadedSetInstructions.Trim(), StringComparison.Ordinal))
        {
            set = new ProjectSetSave(chosen.Id, chosen.JobNumber, chosen.Name, instructions, chosen.Owner);
        }

        // F01 (audit 18 Dec, db 208 52045): every placement on an office sheet names its MASTER view, or the publish cannot build it.
        if (OfficeMode && _placements.Where(p => p.OccurrenceId is null).Select(p => p.DetailNumber).ToList() is { Count: > 0 } noView)
            throw new InvalidOperationException($"An office sheet names the MASTER view of every detail on it, and {string.Join(", ", noView)} "
                + $"{(noView.Count == 1 ? "has" : "have")} none. Remove {(noView.Count == 1 ? "it" : "them")} and add {(noView.Count == 1 ? "it" : "them")} again, then save.");

        var payload = new System.Collections.Generic.List<ProjectPlacementPayload>();
        foreach (var row in _placements)
        {
            if (!TryParseDouble(row.XmmText, out _) || !TryParseDouble(row.YmmText, out _))
                throw new InvalidOperationException($"{row.DetailNumber}: X mm and Y mm must be numbers.");
            if ((row.Instructions?.Trim().Length ?? 0) > ProjectSetPayload.MaxPlacementInstructions)
                throw new InvalidOperationException($"{row.DetailNumber}: the instruction is longer than {ProjectSetPayload.MaxPlacementInstructions} characters, the most a project sheet keeps.");
            if (row.JobTitle.Length > ProjectSetPayload.MaxJobTitle)
                throw new InvalidOperationException($"{row.DetailNumber}: the title for this job is longer than {ProjectSetPayload.MaxJobTitle} characters, the most a project sheet keeps.");
            payload.Add(ToProjectPayload(row));
        }

        // A job sheet must be printable: the combined PDF refuses overlapping or out-of-area details, so refuse them now. An office
        // sheet (F21, audit 18 Dec) is checked against its shell's edges only, and only for a detail moved or resized since it was
        // saved; its overlaps and its saved edge cases are kept (ProjectSheetFrame).
        var rows = _placements.ToList();
        CustomPdfSheetComposer.CheckProjectLayout(new CustomSheetSpec(
                _frame.Office ? _frame.ShellWidthMm : _frame.PaperWidthMm, _frame.Office ? _frame.ShellHeightMm : _frame.PaperHeightMm, null, sheetName,
                _actorIdentity, DateTime.UtcNow,
                payload.Select(p => new CustomSheetPlacementSpec(p.DetailNumber, null, (double)p.LeftMm, (double)p.TopMm, (double)p.WidthMm, (double)p.HeightMm)).ToList(),
                job),
            office: _frame.Office,
            keptAsStored: i => KeptAsStored(rows[i].StoredBox, payload[i]));

        var sheetId = chosen is not null && chosen.Id == _openSheetSetId ? _openSheetId : null;
        var expected = sheetId is { } open && _openedAtVersion.TryGetValue(open, out var version) ? version : null;
        return (set, new ProjectSheetSave(sheetId, sheetName, shellNumber, _frame.ShellWidthMm, _frame.ShellHeightMm, payload, expected));
    }

    /// <summary>The name a new set is saved under: what was typed, else for a job "Details" (Griffin 3.1); an office set is always named.</summary>
    private string NewSetName()
    {
        var typed = NewSetNameBox.Text.Trim();
        return typed.Length > 0 || OfficeMode ? typed : ProjectSetUiState.DefaultJobSetName;
    }

    /// <summary>F22 (audit 18 Dec): Edit sheet asks before it replaces the canvas whenever work would be lost - another sheet over details
    /// on the canvas (as before), and now also the SAME sheet when the canvas changed since it was opened or saved (a move, a resize, a
    /// detail removed, even the last one). Nothing on the canvas and nothing changed: it does not ask.</summary>
    internal static bool AsksBeforeOpening(int placements, bool sameSheet, string? savedSnapshot, string snapshotNow)
        => (placements > 0 && !sameSheet) || HasUnsavedChanges(placements, savedSnapshot, snapshotNow);

    /// <summary>The canvas changed since it was opened or saved (never saved: anything on it). F22 and N08 ask the same question.</summary>
    internal static bool HasUnsavedChanges(int placements, string? savedSnapshot, string snapshotNow)
        => savedSnapshot is null ? placements > 0 : !string.Equals(savedSnapshot, snapshotNow, StringComparison.Ordinal);

    /// <summary>N08 (audit 18 Dec): Up/Down rewrites the order of every sheet in the set (db 197 ReorderProjectSheets), which moves every sheet's
    /// version, so the open sheet's next save was refused as stale (52046) and its unsaved changes lost. Refused while the canvas has unsaved
    /// changes; null = allowed.</summary>
    internal static string? ReorderRefusal(int placements, string? savedSnapshot, string snapshotNow)
        => HasUnsavedChanges(placements, savedSnapshot, snapshotNow) ? ReorderNeedsSavedCanvas : null;

    internal const string ReorderNeedsSavedCanvas = "The canvas has unsaved changes. Save them first (Add to set or Update in set), or open the sheet again to drop them, "
        + "then move the sheet up or down. Moving a sheet changes every sheet of the set, so changes still on the canvas could not be saved after it. Nothing was moved.";

    /// <summary>F21: a placement is "as saved" when its box is within the bridge's 0.5 mm of the box it was opened with (the stored values
    /// go through the canvas's centre arithmetic and back, so exact equality is not expected).</summary>
    internal static bool KeptAsStored((double Left, double Top, double Width, double Height)? stored, ProjectPlacementPayload now)
        => stored is { } s
           && Math.Abs(s.Left - (double)now.LeftMm) <= CustomPdfSheetComposer.OfficeEdgeToleranceMm
           && Math.Abs(s.Top - (double)now.TopMm) <= CustomPdfSheetComposer.OfficeEdgeToleranceMm
           && Math.Abs(s.Width - (double)now.WidthMm) <= CustomPdfSheetComposer.OfficeEdgeToleranceMm
           && Math.Abs(s.Height - (double)now.HeightMm) <= CustomPdfSheetComposer.OfficeEdgeToleranceMm;

    private ProjectPlacementPayload ToProjectPayload(ComposerPlacementDisplayRow row)
    {
        var centre = ReadPlacementCenter(row);
        var size = ComputePlacementSizeMm(row);
        var (left, top) = ProjectSheetFrame.ToStored(centre.X, centre.Y, size.Width, size.Height);
        // The view's 1:N scale. Opened and not resized: as stored. Resized: the scale that shows the same view extents in
        // the new box (extent = width x scale). Placed here: the composer's own Size value (100 = 155 mm wide).
        int? scale = row.LoadedScale is { } loaded
            ? row.FixedSizeMm is not null || row.LoadedWidthMm <= 0 ? loaded : Math.Max(1, (int)Math.Round(loaded * row.LoadedWidthMm / size.Width))
            : TryParseScale(row.ScaleText);
        var instructions = row.Instructions?.Trim();
        return new ProjectPlacementPayload(row.DetailNumber, ProjectSetPayload.Mm(left), ProjectSetPayload.Mm(top),
            ProjectSetPayload.Mm(size.Width), ProjectSetPayload.Mm(size.Height), string.IsNullOrEmpty(instructions) ? null : instructions,
            row.OccurrenceId, scale, ProjectSetPayload.Mm(row.LabelOffsetXmm), ProjectSetPayload.Mm(row.LabelOffsetYmm),
            ProjectSetPayload.Mm(row.LabelLineMm), row.ViewportType,
            _frame.Office ? null : JobSheetTitle.Stored(row.JobTitle, row.Title));
    }

    private async void OpenSetSheet_Click(object sender, RoutedEventArgs e)
    {
        if (RefuseProjectSetAction()) return;
        if (SetSheetsList.SelectedItem is not ProjectSheetRow sheet || ChosenSet is not { } set) return;
        var sameSheet = _openSheetId == sheet.Id;
        if (AsksBeforeOpening(_placements.Count, sameSheet, _savedSheet, SheetSnapshot())
            && !_ask(sameSheet
                ? $"Open \"{sheet.SheetName}\" again as it was saved? The changes made on the canvas since are lost."
                : $"Replace the {StandardDetailsWindow.Plural(_placements.Count, "detail")} on the canvas with \"{sheet.SheetName}\"? Unsaved changes are lost."))
        {
            return;
        }

        ToggleBusy(true);
        try
        {
            var content = await _loadSetContent(set.Id);
            var stored = content.PlacementsOf(sheet.Id);
            var thumbnails = new System.Collections.Generic.Dictionary<string, BitmapSource?>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in stored)
            {
                if (!thumbnails.ContainsKey(p.DetailNumber)) thumbnails[p.DetailNumber] = await LoadDetailThumbnailAsync(p.DetailNumber);
            }

            ShowSheetOnCanvas(set, sheet, stored, thumbnails);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ToggleBusy(false);
        }
    }

    /// <summary>Puts a stored sheet on the canvas exactly as stored (Edit sheet, after its rows and art are read). Internal so
    /// the render test shows the state the app shows, through the same code, without a database.</summary>
    internal void ShowSheetOnCanvas(ProjectSetRow set, ProjectSheetRow sheet, System.Collections.Generic.IReadOnlyList<ProjectPlacementRow> stored,
        System.Collections.Generic.IReadOnlyDictionary<string, BitmapSource?> thumbnails)
    {
        {
            var rows = RowsAsStored(stored, thumbnails);
            _placements.Clear();
            SetFrame(new ProjectSheetFrame(sheet.WidthMm, sheet.HeightMm, set.IsOffice));
            foreach (var row in rows) _placements.Add(row);
            SheetNameBox.Text = sheet.SheetName;
            ShellSheetNumberBox.Text = sheet.SheetNumber ?? string.Empty;
            _openSheetId = sheet.Id;
            _openSheetSetId = set.Id;
            _openedAtVersion[sheet.Id] = sheet.RowVersion;
            MarkSheetOnCanvas();
            (_newSheetStarted, _notesSkipped, _placedByHand, _savedSheet) = (false, false, true, SheetSnapshot());
            SummaryText.Text = $"Opened \"{sheet.SheetName}\" of {set.Name}: {StandardDetailsWindow.Plural(rows.Count, "detail")}. Update in set replaces this sheet.";
            RefreshActionStates();
        }
    }

    /// <summary>A stored sheet's placements as canvas rows, each held at its stored box (Edit sheet, and a job's copy of an office sheet).</summary>
    private static System.Collections.Generic.List<ComposerPlacementDisplayRow> RowsAsStored(System.Collections.Generic.IReadOnlyList<ProjectPlacementRow> stored,
        System.Collections.Generic.IReadOnlyDictionary<string, BitmapSource?> thumbnails)
    {
        var rows = new System.Collections.Generic.List<ComposerPlacementDisplayRow>();
        foreach (var p in stored)
        {
            var (cx, cy) = ProjectSheetFrame.FromStored(p.LeftMm, p.TopMm, p.WidthMm, p.HeightMm);
            rows.Add(new ComposerPlacementDisplayRow
            {
                DetailNumber = p.DetailNumber,
                Title = p.Title,
                CanonicalViewName = p.OccurrenceViewName ?? string.Empty,
                Thumbnail = thumbnails.TryGetValue(p.DetailNumber, out var art) ? art : null,
                ImageAspect = p.WidthMm / p.HeightMm,
                FixedSizeMm = (p.WidthMm, p.HeightMm),
                OccurrenceId = p.OccurrenceId,
                LoadedScale = p.Scale,
                LoadedWidthMm = p.WidthMm,
                LabelOffsetXmm = p.LabelOffsetXmm,
                LabelOffsetYmm = p.LabelOffsetYmm,
                LabelLineMm = p.LabelLineMm,
                ViewportType = p.ViewportType,
                StoredBox = (p.LeftMm, p.TopMm, p.WidthMm, p.HeightMm),
                Instructions = p.Instructions,
                JobTitle = p.JobTitle ?? string.Empty,
                XmmText = cx.ToString("0.###", CultureInfo.InvariantCulture),
                YmmText = cy.ToString("0.###", CultureInfo.InvariantCulture),
                ScaleText = ((int)Math.Max(1, Math.Round(DefaultPlacementWidthMm * 100 / p.WidthMm))).ToString(CultureInfo.InvariantCulture),
            });
        }

        return rows;
    }

    // ------------------------------------------------------------------------------ Use on this job (Griffin 1.2, row 10472)
    // What existed before (read 21 Dec at cbe8f104): an office sheet opened only in the gatekeeper's office mode, where Update in set
    // changes the OFFICE set; switching back to the job put the job's own canvas back. Nothing copied an office sheet into a job set.
    // This puts a COPY on the canvas as a new, unsaved sheet of the job: Add to set adds it to the job's set (never the office set - no
    // office sheet id is kept), and nothing here can write the office sheet or the MASTER.

    internal const string CopyWhileBusy = "Compose Sheet is still working (a search or a save). Click Use on this job again when it has finished.";

    internal const string CopyNeedsJobMode = "A job's copy is made outside the office standard sheets. Untick \"Edit the office standard sheets\" first, then click Use on this job again.";

    /// <summary>Puts a copy of the office standard sheet <paramref name="sheetNumber"/> (of the collection <paramref name="collection"/>,
    /// the office set of that name; any office set holding the number when it is not there) on the canvas for the job. False, with the
    /// reason told, when there is no such office sheet or the person keeps what is on the canvas.</summary>
    internal async Task<bool> UseOfficeSheetAsync(string collection, string sheetNumber)
    {
        if (IsVisible && !_firstLoad.Task.IsCompleted) await _firstLoad.Task; // a window just shown: its catalogue read goes first
        if (_busy)
        {
            _tell(CopyWhileBusy, ProjectSetCaption, MessageBoxImage.Information);
            return false;
        }
        if (OfficeMode)
        {
            _tell(CopyNeedsJobMode, ProjectSetCaption, MessageBoxImage.Information);
            return false;
        }

        if (AsksBeforeOpening(_placements.Count, sameSheet: false, _savedSheet, SheetSnapshot())
            && !_ask($"Replace the {StandardDetailsWindow.Plural(_placements.Count, "detail")} on the canvas with a copy of {sheetNumber}? Unsaved changes are lost."))
        {
            return false;
        }

        ToggleBusy(true);
        try
        {
            var offices = await _loadSets(ProjectSetAccess.OfficeJobNumber, ProjectSetAccess.OfficeOwner);
            foreach (var office in offices.OrderBy(s => string.Equals(s.Name.Trim(), collection.Trim(), StringComparison.OrdinalIgnoreCase) ? 0 : 1))
            {
                var content = await _loadSetContent(office.Id);
                if (content.Sheets.FirstOrDefault(s => string.Equals(s.SheetNumber?.Trim(), sheetNumber.Trim(), StringComparison.OrdinalIgnoreCase)) is not { } sheet)
                    continue;
                // Review 6085: a sheet of that number found in ANOTHER office set is copied only on a yes.
                if (!string.Equals(office.Name.Trim(), collection.Trim(), StringComparison.OrdinalIgnoreCase)
                    && !_ask($"{sheetNumber} is not in the office set \"{collection}\"; \"{office.Name}\" has a sheet {sheetNumber} ({sheet.SheetName}). Copy that one?"))
                    return false;
                var stored = content.PlacementsOf(sheet.Id);
                var thumbnails = new System.Collections.Generic.Dictionary<string, BitmapSource?>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in stored)
                {
                    if (!thumbnails.ContainsKey(p.DetailNumber)) thumbnails[p.DetailNumber] = await LoadDetailThumbnailAsync(p.DetailNumber);
                }

                CopyOntoCanvas(office, sheet, stored, thumbnails);
                return true;
            }

            _tell($"{sheetNumber} ({collection}) is not among the office standard sheets kept in KorStandards, so there is no layout to copy. "
                + "Compose the job's sheet with Add instead.", ProjectSetCaption, MessageBoxImage.Information);
            return false;
        }
        catch (Exception ex)
        {
            _tell(ex.Message, ProjectSetCaption, MessageBoxImage.Error);
            return false;
        }
        finally
        {
            ToggleBusy(false);
        }
    }

    /// <summary>The copy itself: the office sheet's details at their stored boxes on a job sheet whose drawing area is the office shell
    /// (the paper is the shell plus the job's 185 mm panel, as the office sheet is drawn here), a new sheet of the job (no sheet id: Add to
    /// set adds it). Each box is taken as saved, so the master's overlapping boxes are kept (CustomSheetPlacementSpec.KeptAsSaved); a
    /// detail moved or added is checked as on any job sheet. Internal so a test drives it without a database.</summary>
    internal void CopyOntoCanvas(ProjectSetRow office, ProjectSheetRow sheet, System.Collections.Generic.IReadOnlyList<ProjectPlacementRow> stored,
        System.Collections.Generic.IReadOnlyDictionary<string, BitmapSource?> thumbnails)
    {
        var rows = RowsAsStored(stored, thumbnails);
        foreach (var row in rows) (row.Instructions, row.JobTitle) = (string.Empty, string.Empty); // an office sheet carries no job's notes or titles
        _placements.Clear();
        ForgetOpenSheet(); // nothing on the canvas is a saved sheet of any set now
        SetFrame(new ProjectSheetFrame(sheet.WidthMm + ProjectSheetFrame.PanelMm, sheet.HeightMm, false));
        foreach (var row in rows) _placements.Add(row);
        // A box clamped to the edge is held at a centre written to 0.1 mm, which can put it up to 0.05 mm past the edge the PDF check
        // allows (review 6090): such a centre is moved inward to the next 0.1 mm.
        foreach (var row in rows)
        {
            var (x, y) = ReadPlacementCenter(row);
            var size = ComputePlacementSizeMm(row);
            var (nx, ny) = (Inside(x, size.Width / 2, SheetWidthMm - TitleBlockWidthMm - (size.Width / 2)), Inside(y, size.Height / 2, SheetHeightMm - (size.Height / 2)));
            if (nx != x || ny != y) SetPlacementCenter(row, nx, ny, updateText: true);
        }

        // A box the job's drawing area moved inside (7 of 61 live office sheets reach past the shell's edge, 21 Dec) is kept where it landed.
        foreach (var row in rows)
        {
            var at = ToProjectPayload(row);
            row.StoredBox = ((double)at.LeftMm, (double)at.TopMm, (double)at.WidthMm, (double)at.HeightMm);
        }

        SheetNameBox.Text = sheet.SheetName;
        ShellSheetNumberBox.Text = string.Empty; // a job's sheet number is given later, if at all (Griffin 3.1)
        (_newSheetStarted, _notesSkipped, _placedByHand, _savedSheet) = (false, false, true, null);
        SummaryText.Text = $"A copy of {sheet.SheetNumber} {sheet.SheetName} ({office.Name}): {StandardDetailsWindow.Plural(rows.Count, "detail")}. Take off what the job does not need (x) "
            + (ProjectSetPanel.Visibility == Visibility.Visible
                ? "and add what it does; Add to set keeps it in the job's set. The office sheet and the MASTER are not changed."
                : "and add what it does; Create PDF sheet makes it your PDF. The office sheet and the MASTER are not changed."); // cold look: no set rights, no Add to set
        RefreshActionStates();
    }

    private void NewSetSheet_Click(object sender, RoutedEventArgs e)
    {
        if (_placements.Count > 0
            && !_ask($"Clear the {StandardDetailsWindow.Plural(_placements.Count, "detail")} on the canvas to start another sheet? Unsaved changes are lost."))
        {
            return;
        }

        _placements.Clear();
        ForgetOpenSheet();
        SheetNameBox.Text = string.Empty;
        ShellSheetNumberBox.Text = string.Empty;
        SetFrame(OfficeMode ? new ProjectSheetFrame(ProjectSheetFrame.DefaultWidthMm, ProjectSheetFrame.DefaultHeightMm, true) : ProjectSheetFrame.DefaultJob);
        (_newSheetStarted, _notesSkipped, _placedByHand, _typing) = (true, false, false, false);
        SummaryText.Text = "A new, empty sheet.";
        RefreshActionStates();
    }

    private async void RemoveSetSheet_Click(object sender, RoutedEventArgs e)
    {
        if (SetSheetsList.SelectedItem is ProjectSheetRow sheet) await RemoveSetSheetAsync(sheet);
    }

    /// <summary>The x at the end of a sheet's row (Griffin 1.2): that sheet, as Remove sheet takes the selected one.</summary>
    private async void RemoveSheetRow_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy && sender is FrameworkElement { DataContext: ProjectSheetRow sheet }) await RemoveSetSheetAsync(sheet);
    }

    private async Task RemoveSetSheetAsync(ProjectSheetRow sheet)
    {
        if (RefuseProjectSetAction()) return;
        if (ChosenSet is not { } set) return;
        if (!_ask($"Take \"{sheet.SheetName}\" out of {set.Name}? It stays in the record but is no longer printed."))
        {
            return;
        }

        ToggleBusy(true);
        (bool ok, string message) result;
        try { result = await _removeProjectSheet(sheet.Id, _actorIdentity); }
        catch (Exception ex) { result = (false, ex.Message); } // async void: anything not caught here would escape to the app
        finally { ToggleBusy(false); }
        if (!result.ok)
        {
            _tell(result.message, ProjectSetCaption, MessageBoxImage.Warning);
            return;
        }

        if (_openSheetId == sheet.Id) ForgetOpenSheet();
        SummaryText.Text = $"Removed \"{sheet.SheetName}\" from {set.Name}.";
        await ReloadSetsKeepingTypedAsync(set.Id); // row 10595: removing a sheet changes no instructions, so what was typed stays, unasked
    }

    /// <summary>The job's sets read again after something that changes no instructions (Rename set, Remove sheet): general project
    /// instructions the person typed and has not saved stay in the box, and nothing is asked - while <paramref name="setId"/> is still the
    /// set chosen after the read. Gone from the list, another set (or none) is chosen and its question is asked.</summary>
    private async Task ReloadSetsKeepingTypedAsync(int setId)
    {
        _reloadKeepsTypedFor = setId;
        try
        {
            await LoadSetsAsync(setId);
        }
        finally
        {
            _reloadKeepsTypedFor = null;
        }
    }

    private async void RetireSet_Click(object sender, RoutedEventArgs e)
    {
        if (ChosenSet is not { } set) return;
        if (RetireSetRefusal(set) is { } refusal)
        {
            MessageBox.Show(this, refusal, ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = RetireDetailWindow.ForProjectSet(set);
        dialog.Owner = this;
        if (dialog.ShowDialog() != true) return;
        var (ok, message) = await RetireSetAsync(set, dialog.Reason);
        if (!ok)
        {
            MessageBox.Show(this, message, ProjectSetCaption + " - not retired", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // Another set of the job is now chosen: list its sheets, as choosing it in the box would.
        if (ChosenSet is { } next) await LoadSetSheetsAsync(next.Id);
    }

    /// <summary>Griffin 3.1 (row 10472): a set (a job's "Details", say) gets another name. detail.SaveProjectSet with the set's id writes the
    /// name (db 200: UPDATE ... Name = @Name, refusing a name another live set of the job has); its instructions are sent unchanged. Who may:
    /// the same as Retire set.</summary>
    private async void RenameSet_Click(object sender, RoutedEventArgs e)
    {
        if (ChosenSet is not { } set) return;
        if (RetireSetRefusal(set) is { } refusal)
        {
            _tell(refusal, ProjectSetCaption, MessageBoxImage.Information);
            return;
        }

        if (_askText($"A new name for the set \"{set.Name}\":", set.Name) is not { } typed) return;
        var name = typed.Trim();
        if (name.Length == 0 || string.Equals(name, set.Name, StringComparison.Ordinal)) return;
        if (name.Length > ProjectSetPayload.MaxName)
        {
            _tell($"The set name is longer than {ProjectSetPayload.MaxName} characters.", ProjectSetCaption, MessageBoxImage.Information);
            return;
        }

        ToggleBusy(true);
        (bool ok, string message) result;
        try
        {
            // The set's instructions as they are now (review 6090: someone may have changed them since the list was read), sent unchanged.
            var now = (await _loadSets(set.JobNumber, set.Owner)).FirstOrDefault(s => s.Id == set.Id);
            result = now is null
                ? (false, $"The set \"{set.Name}\" is no longer listed: it was retired while this window was open. Find sets again.")
                : await _renameProjectSet(new ProjectSetSave(now.Id, now.JobNumber, name, now.Instructions, now.Owner), _actorIdentity);
        }
        catch (Exception ex) { result = (false, ex.Message); } // reached from async void: report, never escape
        finally { ToggleBusy(false); }
        if (!result.ok)
        {
            _tell(result.message, ProjectSetCaption + " - not renamed", MessageBoxImage.Warning);
            return;
        }

        // Reloading the sets puts the set's stored instructions in the box: instructions typed and not yet saved stay (review 6078),
        // and are not asked about (row 10595: a rename changes no instructions).
        var typedInstructions = ProjectInstructionsBox.Text;
        var instructionsEdited = !string.Equals(typedInstructions.Trim(), _loadedSetInstructions.Trim(), StringComparison.Ordinal);
        await ReloadSetsKeepingTypedAsync(set.Id);
        if (instructionsEdited && ChosenSet?.Id == set.Id) ProjectInstructionsBox.Text = typedInstructions; // another set chosen: the question was asked, its answer stands
        SummaryText.Text = $"Renamed the set \"{set.Name}\" to \"{name}\". Its sheets are unchanged.";
    }

    /// <summary>Null when this user may retire the set; the writer must exist and the role must fit the SET's owner.</summary>
    private string? RetireSetRefusal(ProjectSetRow set)
        => _projectSetWriter is null
            ? "Project sets need the KorStandards promoter connection (App.config: KorStandardsPromoterDb)."
            : ProjectSetAccess.RetireRefusal(set, _canContribute, _canPublish);

    /// <summary>Retires the set through detail.RetireProjectSet and, once the database has said yes, takes it out of the set
    /// list (the procedure succeeding is what proves it is gone; the list is not re-read). Returns the procedure's words on a
    /// refusal and changes nothing. The next set chosen (the first left, or "New set…") forgets any open sheet of the retired one
    /// (ApplyChosenSet). Its sheets are listed by the click, after this returns. Separate from the click so a test can drive it
    /// without the modal dialog or a database read.</summary>
    internal async Task<(bool ok, string message)> RetireSetAsync(ProjectSetRow set, string reason)
    {
        if (RetireSetRefusal(set) is { } refusal) return (false, refusal);
        ToggleBusy(true);
        (bool ok, string message) result;
        try { result = await _retireProjectSet(set.Id, reason, _actorIdentity); }
        catch (Exception ex) { result = (false, ex.Message); } // reached from async void Retire set: report, never escape
        finally { ToggleBusy(false); }
        if (!result.ok) return result;

        var remaining = SetCombo.Items.OfType<ProjectSetRow>().Where(s => s.Id != set.Id).ToList();
        ApplySetChoices(remaining, null);
        var listedFor = set.IsOffice ? "the office standard sheets" : $"project {set.JobNumber}";
        SummaryText.Text = $"Retired the set \"{set.Name}\": it is no longer listed for {listedFor}. Its sheets stay in the record.";
        return result;
    }

    private async void SheetUp_Click(object sender, RoutedEventArgs e) => await MoveSheetAsync(-1);

    private async void SheetDown_Click(object sender, RoutedEventArgs e) => await MoveSheetAsync(+1);

    private async Task MoveSheetAsync(int step)
    {
        if (RefuseProjectSetAction()) return;
        if (SetSheetsList.SelectedItem is not ProjectSheetRow sheet || ChosenSet is not { } set) return;
        if (ReorderRefusal(_placements.Count, _savedSheet, SheetSnapshot()) is { } unsaved)
        {
            _tell(unsaved, ProjectSetCaption, MessageBoxImage.Information);
            return;
        }

        var order = _setSheets.Select(s => s.Id).ToList();
        var from = order.IndexOf(sheet.Id);
        var to = from + step;
        if (from < 0 || to < 0 || to >= order.Count) return;
        (order[from], order[to]) = (order[to], order[from]);

        ToggleBusy(true);
        (bool ok, string message) result;
        try { result = await _projectSetWriter!.ReorderProjectSheetsAsync(set.Id, order, _actorIdentity); }
        catch (Exception ex) { result = (false, ex.Message); } // reached from async void Up/Down: report, never escape
        finally { ToggleBusy(false); }
        if (!result.ok)
        {
            MessageBox.Show(this, result.message, ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        await LoadSetSheetsAsync(set.Id, sheet.Id);
    }

    private async void CombinePdf_Click(object sender, RoutedEventArgs e)
    {
        if (RefuseProjectSetAction()) return;
        if (ChosenSet is not { } set) return;

        ToggleBusy(true);
        try
        {
            SummaryText.Text = $"Combining every sheet of {set.Name}…";
            var content = await _loadSetContent(set.Id);
            if (content.Sheets.Count == 0)
            {
                MessageBox.Show(this, "This set has no saved sheets yet. Save a sheet to it first.", ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var generatedUtc = DateTime.UtcNow;
            var drawings = new System.Collections.Generic.Dictionary<string, ProjectDrawing?>(StringComparer.OrdinalIgnoreCase);
            var specs = new System.Collections.Generic.List<CustomSheetSpec>();
            foreach (var sheet in content.Sheets)
            {
                var placements = new System.Collections.Generic.List<CustomSheetPlacementSpec>();
                var place = 0; // the detail's number: its place among the sheet's stored placements, as the list numbers them on reopening
                foreach (var p in content.PlacementsOf(sheet.Id))
                {
                    if (!drawings.TryGetValue(p.DetailNumber, out var drawing))
                    {
                        drawing = await _loadProjectDrawing(p.DetailNumber);
                        drawings[p.DetailNumber] = drawing;
                    }

                    placements.Add(new CustomSheetPlacementSpec(p.DetailNumber, drawing?.Pdf is { Length: > 0 } pdf ? pdf : null,
                        p.LeftMm, p.TopMm, p.WidthMm, p.HeightMm, drawing?.Title ?? p.Title, p.Instructions,
                        drawing is null ? "No longer an approved catalogue detail - check before drafting"
                            : CaptureSource(drawing.CapturedAtUtc),
                        KeptAsSaved: true, // as saved: Add to set checked each one moved or added (a job's copy of an office sheet keeps its overlaps)
                        SheetDetailNumber: set.IsOffice ? null : ++place, JobTitle: set.IsOffice ? string.Empty : p.JobTitle ?? string.Empty));
                }

                var frame = new ProjectSheetFrame(sheet.WidthMm, sheet.HeightMm, set.IsOffice);
                specs.Add(new CustomSheetSpec(frame.PaperWidthMm, frame.PaperHeightMm, sheet.SheetNumber ?? string.Empty, sheet.SheetName,
                    _actorIdentity, generatedUtc, placements, set.JobNumber, set.Instructions, CheckLayout: frame.Clamps));
            }

            var result = CustomPdfSheetComposer.BuildSetWithReport(specs);
            if (result.ArtIssues.Count > 0 && !ConfirmMissingCustomPdfArt(result.ArtIssues.Select(x => x.DetailNumber + ": " + x.Reason).ToList()))
            {
                SummaryText.Text = "Combined PDF cancelled.";
                return;
            }

            var dialog = new SaveFileDialog
            {
                Filter = "PDF|*.pdf",
                DefaultExt = ".pdf",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = CombinedPdfFileName(set.JobNumber, set.Name, generatedUtc),
            };
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (Directory.Exists(documents)) dialog.InitialDirectory = documents;
            if (dialog.ShowDialog(this) != true)
            {
                SummaryText.Text = "Combined PDF cancelled.";
                return;
            }

            await File.WriteAllBytesAsync(dialog.FileName, result.Pdf);
            SummaryText.Text = $"Combined {StandardDetailsWindow.Plural(content.Sheets.Count, "sheet")} of {set.Name}: {dialog.FileName}";
            try { Kor.Operations.Shared.ShellOpen.Path(dialog.FileName); }
            catch (Exception openEx)
            {
                MessageBox.Show(this, $"The PDF was saved at:{Environment.NewLine}{dialog.FileName}{Environment.NewLine}{Environment.NewLine}It could not be opened automatically:{Environment.NewLine}{openEx.Message}",
                    ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            SummaryText.Text = "Combined PDF could not be created.";
            MessageBox.Show(this, ex.Message, ProjectSetCaption + " - Combine PDF failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ToggleBusy(false);
        }
    }

    private void ForgetOpenSheet()
    {
        _savedSheet = null;
        _openSheetId = null;
        _openSheetSetId = null;
        MarkSheetOnCanvas();
        RefreshActionStates();
    }

    /// <summary>Marks the list row whose sheet is on the canvas, keeping the user's selection.</summary>
    private void MarkSheetOnCanvas()
    {
        var selectedId = (SetSheetsList.SelectedItem as ProjectSheetRow)?.Id;
        for (var i = 0; i < _setSheets.Count; i++)
        {
            var onCanvas = _setSheets[i].Id == _openSheetId && ChosenSet?.Id == _openSheetSetId;
            if (_setSheets[i].OnCanvas != onCanvas) _setSheets[i] = _setSheets[i] with { OnCanvas = onCanvas };
        }

        if (selectedId is { } id) SetSheetsList.SelectedItem = _setSheets.FirstOrDefault(s => s.Id == id);
    }

    /// <summary>Each detail on the canvas: its box in sheet millimetres from the sheet's top-left (as held) and in canvas
    /// pixels (as drawn), so a test can hold the drawing to the stored values. Internal for SheetComposerCanvasTests.</summary>
    internal IReadOnlyList<(string DetailNumber, Rect Mm, Rect Px)> CanvasPlacements()
        => _placements.Select(row =>
        {
            var centre = ReadPlacementCenter(row);
            var size = ComputePlacementSizeMm(row);
            return (row.DetailNumber,
                new Rect(centre.X - (size.Width / 2), centre.Y - (size.Height / 2), size.Width, size.Height),
                new Rect(row.CanvasLeft, row.CanvasTop, row.CanvasWidth, row.CanvasHeight));
        }).ToList();

    /// <summary>Canvas pixels per sheet millimetre at the current size of the drawing area.</summary>
    internal double CanvasPixelsPerMm => _sheetPxPerMm;

    private void SetFrame(ProjectSheetFrame frame)
    {
        _frame = frame;
        // An office sheet's viewports keep the MASTER's places and sizes (O-A leftover, 18 Dec): no Fit layout, no resize corner, no Size typed.
        RefreshFitLayout();
        PlacementItems.Tag = frame.Office ? Visibility.Collapsed : Visibility.Visible;
        SizeColumn.IsReadOnly = frame.Office;
        // Row 10472: a JOB sheet's details are numbered and may be titled for the job; an office standard sheet's are neither.
        SheetNumberColumn.Visibility = frame.Office ? Visibility.Collapsed : Visibility.Visible;
        TitleColumn.IsReadOnly = frame.Office;
        RenumberPlacements();
        UpdateSheetCanvas();
    }

    /// <summary>Fit layout: whether it can be pressed and what it says when pointed at, by one rule for both places that set it (a
    /// sheet's frame set, and every refresh of the states - ledger row 30: the frame's own copy of the rule left a greyed button on an
    /// empty sheet saying what it does, not why it is greyed, until the next refresh).</summary>
    private void RefreshFitLayout()
    {
        FitLayoutButton.IsEnabled = !_busy && !_frame.Office && _placements.Count > 0;
        FitLayoutButton.ToolTip = FitLayoutTip(_frame.Office, _placements.Count);
    }

    internal static string FitLayoutTip(bool office, int placements)
        => office ? OfficeKeepsItsLayout : placements > 0 ? "Arrange the sheet's details evenly in the drawing area." : "No detail on this sheet to arrange.";

    internal const string CreatePdfTip = "Creates a project PDF with source detail references and your instructions for the drafter. Opens for drawing markups in your PDF application.";

    internal const string OfficeKeepsItsLayout = "An office sheet keeps each detail at the size the MASTER has it: Fit layout and resizing are off. Drag a detail to move it.";

    private ProjectSetUiState CurrentProjectSetState()
        => new(_busy, OfficeMode, !string.IsNullOrWhiteSpace(CurrentJobNumber), ChosenSet is not null,
            !string.IsNullOrWhiteSpace(NewSetNameBox.Text), HasSheetName, _placements.Count,
            !string.IsNullOrWhiteSpace(ShellSheetNumberBox.Text), _setSheets.Count, SetSheetsList.SelectedIndex,
            IsUpdate: _openSheetId is not null && ChosenSet is { } chosen && chosen.Id == _openSheetSetId,
            SetsFound: string.Equals(_setsFoundFor, CurrentJobNumber, StringComparison.OrdinalIgnoreCase),
            HasNotes: _placements.Any(p => !string.IsNullOrWhiteSpace(p.Instructions))
                || !string.Equals(ProjectInstructionsBox.Text.Trim(), _instructionsFromSet ? _loadedSetInstructions.Trim() : string.Empty, StringComparison.Ordinal),
            NotesSkipped: _notesSkipped,
            ChangedSinceSave: !string.Equals(_savedSheet, SheetSnapshot(), StringComparison.Ordinal),
            NewSheetStarted: _newSheetStarted,
            DetailPicked: DetailsGrid.SelectedItem is not null,
            CanSaveSets: ProjectSetPanel.Visibility == Visibility.Visible);

    private void RefreshProjectSetActions()
    {
        if (ProjectSetPanel.Visibility != Visibility.Visible) return;
        var state = CurrentProjectSetState();
        SaveToProjectButton.IsEnabled = state.CanSave;
        CombinePdfButton.IsEnabled = state.CanCombine;
        OpenSetSheetButton.IsEnabled = state.CanOpen;
        RemoveSetSheetButton.IsEnabled = state.CanRemove;
        RetireSetButton.IsEnabled = state.CanRetire && ChosenSet is { } chosen && RetireSetRefusal(chosen) is null;
        RenameSetButton.IsEnabled = RetireSetButton.IsEnabled;
        SheetUpButton.IsEnabled = state.CanMoveUp;
        SheetDownButton.IsEnabled = state.CanMoveDown;
        FindSetsButton.IsEnabled = !_busy;
        NewSetSheetButton.IsEnabled = !_busy;
        SetCombo.IsEnabled = !_busy;
        SetSheetsList.IsEnabled = !_busy;
        NewSetNameBox.IsEnabled = !_busy;
        ShellSheetNumberBox.IsEnabled = !_busy;
        OfficeSetsCheckBox.IsEnabled = !_busy;
        ProjectSetHintText.Text = state.Describe();
        // In the bottom bar, away from the job set's line of reasons: a greyed button says why when pointed at.
        SaveToProjectButton.ToolTip = state.SaveReason() ?? "Stores this composed sheet in the set (KorStandards). Never writes the master.";
        CombinePdfButton.ToolTip = state.CombineReason()
            ?? "One PDF of every saved sheet of the set, in order, each followed by its instructions: the handoff to the drafter.";
        // The open sheet of the chosen set is replaced; anything else is added as a new sheet.
        SaveToProjectButton.Content = state.SaveLabel; // the same state the hint text is written from
    }

    // ------------------------------------------------------------------------------ the guide (row 9677, Ian 15 Dec)
    // The step bar, its sentence and the one highlight. ProjectSetUiState decides all three from the facts; this only hands it
    // the facts and draws the answer. It never blocks: no control is enabled, disabled or skipped because of the step.

    private TextBox? _focusedField;  // the guide's text box the cursor is in
    private bool _typing;            // text there changed since the cursor came in or Enter: the guide holds still until it is judged
    private string? _setsFoundFor;   // the job number Find sets last listed
    private bool _notesSkipped;      // "Skip notes", or going to Save or PDF with no note; New sheet and Edit sheet reset it
    private bool _newSheetStarted;   // New sheet was clicked: the next step is naming it, not combining what is saved
    private bool _placedByHand;      // a detail of this sheet was dragged, resized or typed into place, or the sheet was opened as saved
    private bool _fitting;           // TryFitLayout is writing the sizes
    private string? _savedSheet;     // SheetSnapshot as last saved or opened; null when the sheet on the canvas is not a saved one

    /// <summary>What a person can change on the sheet, as text (names, notes, instructions, which details, where and how big), so
    /// "changed since the save" is one comparison. The scale, labels and ids a placement carries follow from those. Compared,
    /// not flagged from TextChanged: opening a sheet raises the same events as typing.</summary>
    private string SheetSnapshot() => SheetSnapshot(OfficeMode);

    /// <param name="office">Whether the sheet on the canvas is an office sheet: the office switch has already moved when it asks.</param>
    private string SheetSnapshot(bool office) => SheetSnapshot(office, _placements);

    /// <param name="rows">The details to take: those on the canvas, or (after Add to set) those that were sent.</param>
    private string SheetSnapshot(bool office, System.Collections.Generic.IEnumerable<ComposerPlacementDisplayRow> rows)
        => string.Join("\u001f", new[] { SheetNameBox.Text.Trim(), office ? ShellSheetNumberBox.Text.Trim() : string.Empty, ProjectInstructionsBox.Text.Trim() }
            .Concat(rows.SelectMany(row =>
            {
                var size = ComputePlacementSizeMm(row);
                return new[] { row.DetailNumber, row.XmmText.Trim(), row.YmmText.Trim(), FormattableString.Invariant($"{size.Width:0.##}x{size.Height:0.##}"), row.Instructions.Trim(), row.JobTitle };
            })));

    private FrameworkElement ControlOf(GuideTarget target) => target switch
    {
        GuideTarget.JobNumber => ProjectNumberBox,
        GuideTarget.FindSets => FindSetsButton,
        GuideTarget.SetChoice => SetCombo,
        GuideTarget.NewSetName => NewSetNameBox,
        GuideTarget.SavedSheets => SetSheetsList,
        GuideTarget.EditSheet => OpenSetSheetButton,
        GuideTarget.SheetName => SheetNameBox,
        GuideTarget.ShellNumber => ShellSheetNumberBox,
        GuideTarget.Search => FindBrowser, // the whole of Find details is lit: its search box sits inside the shared browser
        GuideTarget.AddDetail => AddButton,
        GuideTarget.Canvas => SheetHost,
        GuideTarget.Notes => PlacementsGrid,
        GuideTarget.Save => SaveToProjectButton,
        GuideTarget.Combine => CombinePdfButton,
        _ => CreatePdfSheetButton,
    };

    private void DrawGuide()
    {
        if (_busy || _typing) return; // what is drawn stays until the work is done, or the field being typed in is left
        var state = CurrentProjectSetState();
        var steps = state.Steps();
        if (GuideBar.ItemsSource is not System.Collections.Generic.IEnumerable<GuideStep> drawn || !drawn.SequenceEqual(steps)) GuideBar.ItemsSource = steps;
        GuideText.Text = state.Sentence();
        GuideAsideText.Text = state.Aside();
        SkipNotesButton.Visibility = state.CurrentStep() == ComposeStep.Notes ? Visibility.Visible : Visibility.Collapsed;
        foreach (var target in Enum.GetValues<GuideTarget>())
        {
            if (ControlOf(target).Parent is Border ring) ring.Tag = target == state.CurrentTarget ? "Current" : null;
        }

        UpdateJobSetFold(state);
    }

    // ------------------------------------------------------------------------------ the job set, one line (row 10472, W3, lead's review)
    // The job set's controls and Find details share the left column and never squeeze each other: the job set is one line saying what set
    // the sheet goes into and how many sheets it has; its controls take the column (in place of Find details) on the steps that are its own -
    // the job number, the set, an office sheet's name, a saved sheet to open - or on Show, until Hide or the next step. Add to set, Combine
    // PDF and New sheet are in the bottom bar, so saving never needs them open.

    private bool? _foldOverride;
    private ComposeStep? _foldStep;

    private static bool IsJobSetTarget(GuideTarget target) => target is GuideTarget.JobNumber or GuideTarget.FindSets or GuideTarget.SetChoice
        or GuideTarget.NewSetName or GuideTarget.SavedSheets or GuideTarget.EditSheet or GuideTarget.ShellNumber;

    private void UpdateJobSetFold(ProjectSetUiState state)
    {
        var step = state.CurrentStep();
        if (_foldStep != step) (_foldOverride, _foldStep) = (null, step);
        // Also open with only saved work listed (the next thing is a saved sheet or Combine PDF, picked from the set's list): review 6103.
        var open = _foldOverride ?? (IsJobSetTarget(state.CurrentTarget) || (state.CurrentTarget == GuideTarget.Combine && _placements.Count == 0 && _setSheets.Count > 0));
        JobSetOverlay.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        FindGroup.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        // Ledger row 22: the button names what it shows or hides (a bare "Show" beside the line did not say of what).
        var canSaveSets = ProjectSetPanel.Visibility == Visibility.Visible;
        JobSetFoldButton.Content = FoldWords(open, canSaveSets, OfficeMode);
        JobSetFoldButton.ToolTip = canSaveSets
            ? "Show or hide the job set's controls: the job, its sets and their sheets."
            : "Show or hide the Project # box.";
        JobSetSummaryText.Text = JobSetLine();
    }

    /// <summary>The words on the button at the end of the job set's line: what it shows or hides.</summary>
    internal static string FoldWords(bool open, bool canSaveSets, bool office)
        => $"{(open ? "Hide" : "Show")} {(!canSaveSets ? "Project #" : office ? "office sheets" : "job set")}"; // the line's own title words (cold look 22 Dec: "office sets" beside "Office standard sheets" read as two things)

    /// <summary>The person asked for the job set open or shut (Show or Hide, a step of the bar, "New set…" picked in it): held until the
    /// step moves on. The step is taken as it is NOW - against a remembered step gone stale (the guide is not redrawn while a field is
    /// being typed in) the hold was dropped by the very call that made it, and the first click did nothing (ledger row 27, review 6105).</summary>
    private void HoldJobSet(bool open, ProjectSetUiState state)
    {
        (_foldOverride, _foldStep) = (open, state.CurrentStep());
        UpdateJobSetFold(state);
    }

    /// <summary>The job set's one line: the set the sheet goes into (as Add to set will name it) and its sheets first, the job after.</summary>
    internal string JobSetLine()
    {
        if (ProjectSetPanel.Visibility != Visibility.Visible)
            return string.IsNullOrWhiteSpace(ProjectNumberBox.Text) ? "no job yet" : $"job {ProjectNumberBox.Text.Trim()}  ·  {PdfOnly}";
        var job = CurrentJobNumber;
        var set = ChosenSet is { } chosen
            ? $"{chosen.Name}, {_setSheets.Count} sheet{(_setSheets.Count == 1 ? "" : "s")}"
            : OfficeMode
                ? string.IsNullOrWhiteSpace(NewSetNameBox.Text) ? "no set yet" : $"new set \"{NewSetNameBox.Text.Trim()}\""
                : $"new set \"{NewSetName()}\"";
        return OfficeMode ? set : string.IsNullOrWhiteSpace(job) ? $"{set}  ·  no job yet" : $"{set}  ·  job {job}";
    }

    /// <summary>What the job line says after the job of someone who may not save sets (ledger row 22: "a PDF only" did not say of what).</summary>
    internal const string PdfOnly = "this sheet is made as a PDF, not saved to a set";

    private void JobSetFold_Click(object sender, RoutedEventArgs e) => HoldJobSet(JobSetOverlay.Visibility != Visibility.Visible, CurrentProjectSetState());

    private void GuideField_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _focusedField = sender as TextBox;
        _typing = false;
    }

    private void GuideField_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _focusedField = null;
        JudgeField();
    }

    private void GuideField_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) JudgeField();
    }

    /// <summary>The field is finished (left, or Enter): the guide may move on.</summary>
    private void JudgeField()
    {
        _typing = false;
        RefreshActionStates();
    }

    private void PlacementsGrid_BeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        // Row 10472: a title is changed for the job by a double-click (or F2), as its tooltip says - never by a second single click on the
        // cell a row is dragged by, nor by a stray key on it, which would become a job title and print (cold look 22 Dec).
        if (e?.Column is { } column && ReferenceEquals(column, TitleColumn) && !TitleEditAsked(e.EditingEventArgs)) { e.Cancel = true; return; }
        _typing = true;
    }

    internal static bool TitleEditAsked(RoutedEventArgs? how)
        // F2 and a programmatic BeginEdit reach BeginningEdit with no event (DataGrid's BeginEditCommand), a double-click with its
        // mouse event; a second single click and a typed character come with theirs and are not an ask.
        => how is null or MouseButtonEventArgs { ClickCount: >= 2 } or KeyEventArgs { Key: Key.F2 };

    private void PlacementsGrid_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        // Project changes writes as it is typed, so the note is already in its row here; a title is written when its cell is left, and
        // its change refreshes the states then (Placement_PropertyChanged).
        JudgeField();
    }

    private void PlacementThumb_DragCompleted(object sender, DragCompletedEventArgs e) => RefreshActionStates();

    private void PlacementsGrid_GotFocus(object sender, KeyboardFocusChangedEventArgs e) => _typing = e.NewFocus is TextBox;

    private void PlacementsGrid_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Leaving the grid with a cell still open (a click on a button elsewhere) ends nothing in WPF, so judge it here too.
        if (!PlacementsGrid.IsKeyboardFocusWithin) JudgeField();
    }

    private void DetailsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => DrawGuide();

    private void SkipNotes_Click(object sender, RoutedEventArgs e) => SkipNotes();

    private void SkipNotes()
    {
        _notesSkipped = true;
        RefreshActionStates();
    }

    private void GuideStep_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy && sender is FrameworkElement { DataContext: GuideStep step }) GoToStep(step.Step);
    }

    /// <summary>Puts the cursor in a step's field. Going on to Save or PDF from Notes is how someone passes on writing a note.</summary>
    internal void GoToStep(ComposeStep step)
    {
        if (step > ComposeStep.Notes && CurrentProjectSetState().CurrentStep() == ComposeStep.Notes) SkipNotes();
        var state = CurrentProjectSetState();
        var target = state.TargetOf(step);
        // A button that cannot be pressed yet takes no cursor: go to what it is waiting for.
        if (!ControlOf(target).IsEnabled) target = state.CurrentTarget;
        // Review 6103: a step of the job set opens it before its box takes the cursor. Review 6105 and ledger row 26: Add details clicked
        // while the set is open shows Find details again - also when a row is already picked there and the step's control is Add.
        if (IsJobSetTarget(target) && JobSetOverlay.Visibility != Visibility.Visible) HoldJobSet(true, state);
        else if (target is GuideTarget.Search or GuideTarget.AddDetail && JobSetOverlay.Visibility == Visibility.Visible) HoldJobSet(false, state);
        if (target is GuideTarget.Notes or GuideTarget.Canvas)
        {
            PlacementsGrid.Focus();
            if (target != GuideTarget.Notes || _placements.Count == 0) return;
            var row = PlacementsGrid.SelectedItem ?? _placements[0];
            PlacementsGrid.SelectedItem = row;
            PlacementsGrid.CurrentCell = new DataGridCellInfo(row, ProjectChangesColumn);
            PlacementsGrid.BeginEdit();
            return;
        }

        ControlOf(target).Focus();
    }

    private void More_Changed(object sender, RoutedEventArgs e)
    {
        var more = MoreCheckBox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        MorePanel.Visibility = more; // the master check inside keeps its own rule: the gatekeeper only
        foreach (var column in new[] { XmmColumn, YmmColumn, SizeColumn }) column.Visibility = more;
    }

    private bool _busy;

    // Bumped on every list load so a slow occupancy check cannot annotate a list that has moved on.
    private int _loadGeneration;

    private bool HasSheetName => !string.IsNullOrWhiteSpace(SheetNameBox.Text);

    // Review 6085: work can now overlap (a main-window tick, a search as it is typed, a save), so busy is a count: the window is free again
    // when the last piece of work ends, not the first. Every ToggleBusy(true) is paired with a ToggleBusy(false) in a finally.
    private int _busyCount;

    private void ToggleBusy(bool busy)
    {
        _busyCount = Math.Max(0, _busyCount + (busy ? 1 : -1));
        busy = _busyCount > 0;
        _busy = busy;
        _typing = false; // work started or finished: whatever was being typed is in its box
        // A visible cue, not just dead controls: the window said nothing at all while it worked.
        Mouse.OverrideCursor = busy ? Cursors.Wait : null;
        // The search box stays usable: Find details searches as it is typed in (the shared browser), and a box that went grey under the
        // cursor at each read would drop the typing.
        AddButton.IsEnabled = !busy;
        DetailsGrid.IsEnabled = !busy;
        FindBrowser.ThumbnailList.IsEnabled = !busy;
        PlacementsGrid.IsEnabled = !busy;
        SheetCanvas.IsEnabled = !busy;
        SheetNameBox.IsEnabled = !busy;
        ProjectNumberBox.IsEnabled = !busy;
        ProjectInstructionsBox.IsEnabled = !busy;
        MasterAssignmentsCheckBox.IsEnabled = !busy;
        RefreshActionStates();
    }

    private void RefreshActionStates()
    {
        CreatePdfSheetButton.IsEnabled = CanCreatePdfSheet(_busy, HasSheetName, _placements.Count);
        // Row 10472 (lead): nothing to act on, nothing to press - and the button says why.
        CreatePdfSheetButton.ToolTip = CreatePdfSheetButton.IsEnabled ? CreatePdfTip : DescribeActionState(_busy, HasSheetName, _placements.Count);
        RemoveDetailButton.IsEnabled = !_busy && _placements.Count > 0;
        RemoveDetailButton.ToolTip = _placements.Count > 0 ? "Take the detail picked below off this sheet." : "No detail on this sheet to take off.";
        RefreshFitLayout();
        ActionHintText.Text = DescribeActionState(_busy, HasSheetName, _placements.Count, NeedsProjectNumber);
        var officeOpen = ProjectSetPanel.Visibility == Visibility.Visible && OfficeMode;
        // Office sheets carry no job instructions: no "Project changes" column for them.
        ProjectChangesColumn.Visibility = officeOpen || _frame.Office ? Visibility.Collapsed : Visibility.Visible;
        SheetEmptyHint.Visibility = _placements.Count == 0 ? Visibility.Visible : Visibility.Collapsed; // polish item 17
        var room = HasRoomForAnother();
        RoomText.Text = RoomSign(room, _placements.Count);
        RoomText.Foreground = room ? RoomBrush : NoRoomBrush;
        RoomText.ToolTip = _placements.Count == 0 ? null : RoomSignTip(room);
        RefreshProjectSetActions();
        DrawGuide(); // outside RefreshProjectSetActions, which stops when the set controls are hidden
    }

    private void SheetNameBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (ReferenceEquals(sender, _focusedField)) _typing = true;
        RefreshActionStates();
    }

    /// <summary>The PDF is stamped with the sheet's name, so it needs one. The same for everyone: the composer writes no
    /// Revit file (Save to master was removed 8 Dec 2026), so no output here needs publisher permission.</summary>
    internal static bool CanCreatePdfSheet(bool busy, bool hasSheetName, int placements) => !busy && hasSheetName && placements > 0; // row 10472: and a detail

    /// <summary>
    /// The line beside Create PDF sheet: what that button still needs. What to do next is the guide's (ProjectSetUiState.Sentence).
    /// </summary>
    internal static string DescribeActionState(bool busy, bool hasSheetName, int placementCount, bool needsProjectNumber = false)
    {
        if (busy) return "Working…";
        if (placementCount == 0 && !hasSheetName) return "Create PDF sheet needs a sheet name and a detail.";
        if (placementCount == 0) return "Create PDF sheet needs a detail on the sheet.";
        if (!hasSheetName) return "Create PDF sheet needs a sheet name.";
        if (needsProjectNumber) return "Create PDF sheet needs the Project #.";
        return "Create PDF sheet: this page only, no set needed.";
    }

    /// <summary>The count beside the heading "Details on this sheet": the details ON the sheet, not a selection (the 8 Dec walk).</summary>
    internal static string PlacementSummary(int count) => StandardDetailsWindow.Plural(count, "detail"); // "1 detail", "3 details" (polish item 15)

    private void UpdatePlacementSummary()
    {
        PlacementSummaryText.Text = PlacementSummary(_placements.Count);
        // The hint reads on the placement count too, so it has to move when details come and go.
        RefreshActionStates();
    }

    /// <summary>The window is not a dialog any more (Ian 21 Dec, row 10472: the main window stays usable while composing), so Cancel
    /// closes it; setting DialogResult would throw on a window opened with Show.</summary>
    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    internal const string CloseWithUnsavedWork = "Close Compose Sheet? The sheet on the canvas has changes that are not saved in a set, and they are lost.";

    /// <summary>Review 6078: the dialog used to block closing the main window; now the composer closes with it (<see cref="ShowBeside"/>),
    /// or by its own Cancel or x. Whichever, a sheet with unsaved changes is not dropped without a yes.</summary>
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_closeConfirmed) return;
        var unsaved = HasUnsavedChanges(_placements.Count, _savedSheet, SheetSnapshot())
                      || (OfficeMode && _jobCanvasBeforeOffice is not null && _jobAsideUnsaved); // the job's sheet put aside for the office sets
        if (unsaved && !_ask(CloseWithUnsavedWork)) e.Cancel = true;
        else _closeConfirmed = true;
    }

    private bool _jobAsideUnsaved;

    // The question is asked as the main window, or a window that owns it, starts to close (a no keeps them all open); once the main
    // window has closed, this closes without asking again.
    private bool _closeConfirmed;
    private Window? _host;
    private bool _gone; // this window has closed

    private void Host_Closing(object? sender, CancelEventArgs e)
    {
        if (e.Cancel || _closeConfirmed) return;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Window_Closing(this, e);
        // A yes holds only for the close it was given to: if that close is called off after it (another window's own question, say)
        // and this window is still open once it is over, the next close asks again.
        if (_closeConfirmed)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (!_gone) _closeConfirmed = false; }));
    }

    private void Host_Closed(object? sender, EventArgs e)
    {
        _closeConfirmed = true; // the main window is gone: asked as it began to close, or nothing was unsaved then
        Close();
    }

    /// <summary>Griffin 3.2-2 (row 10472, the final walk's one FAIL): opens the composer as a window of its own beside
    /// <paramref name="host"/> (the main Standard Details window). It is not owned by it - Windows draws an owned window over its owner
    /// always - so either can be put in front of or behind the other, and it has its own place on the taskbar. It still opens centred on
    /// the main window, kept within that screen (WPF's own CenterOwner placing: the owner is set only until the window's handle exists,
    /// before anything is shown), and still closes with the main window, which asks about unsaved work first.
    /// The same question is asked when a window that OWNS the main window starts to close (in the app the Home window owns it): WPF
    /// closes an owned window without asking it, so by the time the main window hears of it a no could keep nothing (ledger row 32).
    /// The owners are those the main window has now. Not covered: Application.Shutdown and the end of the Windows session.</summary>
    internal void ShowBeside(Window host)
    {
        _host = host;
        host.Closing += Host_Closing;
        host.Closed += Host_Closed;
        var owners = new System.Collections.Generic.List<Window>();
        for (var owner = host.Owner; owner is not null && !owners.Contains(owner); owner = owner.Owner) owners.Add(owner);
        foreach (var owner in owners) owner.Closing += Host_Closing;
        Closed += (_, _) =>
        {
            _gone = true;
            host.Closing -= Host_Closing;
            host.Closed -= Host_Closed;
            foreach (var owner in owners) owner.Closing -= Host_Closing;
        };
        Owner = host; // for the placing only: let go in OnSourceInitialized
        Show();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (_host is null) return;
        Owner = null; // placed (CenterOwner); from here a window of its own
        if (PretendWorkArea is { } area) // tests only: the same placing on a screen that is nowhere near the real desktop
            (Left, Top) = CentredOver(new Rect(_host.Left, _host.Top, _host.ActualWidth, _host.ActualHeight), new Size(Width, Height), area);
    }

    /// <summary>Tests only (null in the app, where WPF's own CenterOwner placing stands untouched): a screen to place the composer on
    /// in <see cref="ShowBeside"/>, so a test can keep both windows far off the real desktop - WPF itself would move a composer whose
    /// main window is off the screen onto the nearest real monitor (measured 22 Dec).</summary>
    internal Rect? PretendWorkArea { get; set; }

    /// <summary>Where a window of <paramref name="size"/> goes over <paramref name="host"/>: centred on it, then kept within
    /// <paramref name="area"/> (its left and top edges win when it is larger than the area).</summary>
    internal static (double Left, double Top) CentredOver(Rect host, Size size, Rect area)
    {
        var left = Math.Max(area.Left, Math.Min(host.Left + (host.Width - size.Width) / 2, area.Right - size.Width));
        var top = Math.Max(area.Top, Math.Min(host.Top + (host.Height - size.Height) / 2, area.Bottom - size.Height));
        return (left, top);
    }


    private sealed class ComposerPlacementDisplayRow : INotifyPropertyChanged
    {
        private string _xmmText = string.Empty;
        private string _ymmText = string.Empty;
        private string _scaleText = string.Empty;
        private string _instructions = string.Empty;
        private double _canvasLeft;
        private double _canvasTop;
        private double _canvasWidth;
        private double _canvasHeight;

        public event PropertyChangedEventHandler? PropertyChanged;

        public string DetailNumber { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string CanonicalViewName { get; init; } = string.Empty;
        /// <summary>The whole title and the whole view name, for the row's tooltip (polish items 16 and 19: the list keeps 5 rows, so a long
        /// title or view name is cut there). A title given for this job names the master's under it.</summary>
        public string FullTitle => (HasJobTitle ? $"{ShownTitle}\nTitle for this job. Master title: {Title}" : Title)
            + (string.IsNullOrWhiteSpace(CanonicalViewName) ? "" : $"\nView: {CanonicalViewName}");

        // ---- Row 10472 (Ian 22 Dec #159021; Griffin 3.3): the detail's number on its JOB sheet and its title for this job ----
        private int _sheetNumber;
        private bool _numbered;
        private string _jobTitle = string.Empty;

        /// <summary>The detail's place in the list, 1..N (what SaveProjectSheet stores as SortOrder). Set by the window whenever the
        /// list changes; <paramref name="numbered"/> is false on an office sheet, whose details are not numbered.</summary>
        public void SetSheetNumber(int number, bool numbered)
        {
            if (_sheetNumber == number && _numbered == numbered) return;
            (_sheetNumber, _numbered) = (number, numbered);
            Raise(nameof(SheetNumber));
            Raise(nameof(SheetNumberText));
            Raise(nameof(TagText));
        }

        public int? SheetNumber => _numbered ? _sheetNumber : null;
        public string SheetNumberText => _numbered ? _sheetNumber.ToString(CultureInfo.InvariantCulture) : string.Empty;

        /// <summary>The tag on the sheet preview: the sheet detail number on a job sheet (the KOR number stays in the list beside it),
        /// the KOR number on an office sheet.</summary>
        public string TagText => _numbered ? SheetNumberText : DetailNumber;

        /// <summary>The title the engineer gave this detail for this job; empty = the master's. The master detail is never renamed.</summary>
        public string JobTitle
        {
            get => _jobTitle;
            set
            {
                var stored = JobSheetTitle.Stored(value, Title) ?? string.Empty;
                if (stored == _jobTitle) return;
                _jobTitle = stored;
                Raise(nameof(JobTitle));
                Raise(nameof(ShownTitle));
                Raise(nameof(HasJobTitle));
                Raise(nameof(FullTitle));
            }
        }

        public bool HasJobTitle => _jobTitle.Length > 0;

        /// <summary>What the Title cell shows and takes: typing a title gives the detail a job title; clearing it (or typing the
        /// master's own) goes back to the master's.</summary>
        public string ShownTitle
        {
            get => JobSheetTitle.Shown(Title, _jobTitle);
            set => JobTitle = value;
        }

        private void Raise(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
        public BitmapSource? Thumbnail { get; init; }
        public double ImageAspect { get; init; } = 4.0 / 3.0;

        // Carried from a project-set placement and written back unchanged (db 198 fields). LoadedScale is the view's
        // 1:N scale at LoadedWidthMm; a resized box writes the scale that keeps the same view extents.
        public (double Width, double Height)? FixedSizeMm { get; set; }
        public Guid? OccurrenceId { get; init; }
        public int? LoadedScale { get; init; }
        public double LoadedWidthMm { get; init; }
        public double? LabelOffsetXmm { get; init; }
        public double? LabelOffsetYmm { get; init; }
        public double? LabelLineMm { get; init; }
        public string? ViewportType { get; init; }
        /// <summary>F21: the box as saved (stored left, top, width, height, mm), for a placement opened from a set and after each save of this
        /// sheet, job or office (review 5606; only an office sheet's edge check reads it); null when placed here and not saved yet.</summary>
        public (double Left, double Top, double Width, double Height)? StoredBox { get; set; }
        public Visibility ThumbnailVisibility => Thumbnail is null ? Visibility.Collapsed : Visibility.Visible;
        public Visibility PlaceholderVisibility => Thumbnail is null ? Visibility.Visible : Visibility.Collapsed;

        public string Instructions
        {
            get => _instructions;
            set => SetField(ref _instructions, value ?? string.Empty);
        }

        public string XmmText
        {
            get => _xmmText;
            set => SetField(ref _xmmText, value ?? string.Empty);
        }

        public string YmmText
        {
            get => _ymmText;
            set => SetField(ref _ymmText, value ?? string.Empty);
        }

        public string ScaleText
        {
            get => _scaleText;
            set => SetField(ref _scaleText, value ?? string.Empty);
        }

        public double CanvasLeft
        {
            get => _canvasLeft;
            private set => SetField(ref _canvasLeft, value);
        }

        public double CanvasTop
        {
            get => _canvasTop;
            private set => SetField(ref _canvasTop, value);
        }

        public double CanvasWidth
        {
            get => _canvasWidth;
            private set => SetField(ref _canvasWidth, value);
        }

        public double CanvasHeight
        {
            get => _canvasHeight;
            private set => SetField(ref _canvasHeight, value);
        }

        public void SetCanvasRect(double left, double top, double width, double height)
        {
            CanvasLeft = left;
            CanvasTop = top;
            CanvasWidth = width;
            CanvasHeight = height;
        }

        private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
        {
            if (Equals(field, value))
            {
                return;
            }

            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
