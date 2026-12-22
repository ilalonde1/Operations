#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Kor.Operations.App.Options;
using Kor.Operations.Services;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace Kor.Operations.StandardDetails;

public partial class StandardDetailsWindow : Window
{
    private const byte StatusDraft = 0;
    private const byte StatusSubmitted = 1;
    private const byte StatusApproved = 2;
    private const byte StatusRejected = 3;
    private const byte StatusPublished = 4;
    private readonly Guid _actorUserId = CreateStableUserGuid(Environment.UserName);
    private long? _selectedGroupId;
    private int _groupCount;
    private List<VersionRow> _versionSnapshot = new();
    private bool _groupSchemaAvailable = true;
    private bool _filterRecordsBySelectedGroup;
    private StandardDetailsRepository? _repo;
    private KorStandardsReadRepository? _korStandardsRepo;
    private KorStandardsPromoterRepository? _promoterRepo;
    // Build 3 (#156970): the reason a Reject asks for (null = cancelled, nothing rejected); a field so a UI test can answer it.
    private Func<string, string?> _askRejectReason;
    private StandardDetailsAccessPolicy? _policy;
    private string _userIdentity = "operations";
    private bool _syncingTypeUi;           // guards programmatic type-combo updates
    private bool _partsMode;               // true = Parts tab
    private bool _sheetsMode;              // true = Sheets tab
    private bool _openingCatalogPdf;       // guards against re-entering the catalog PDF export
    private bool _exportingCad;            // guards against re-entering Export to CAD (one bridge: Open PDF waits too)
    private bool _openingReviewSet;        // guards against re-entering the review-set build
    private int _previewToken;             // guards against a slow image load landing after the selection moved on
    private StandardDetailsFileStore? _fileStore;
    private StandardDetailsMasterPublishOptions? _masterPublishOptions;
    private enum BannerTone { Info, Success, Warning, Error }

    // ---- the Details browser (DetailsBrowser.xaml, row 10472 W2 item 0): its state, and its parts by the names they had here ----
    private List<DocumentRow> CatalogRows { get => Browser.Rows; set => Browser.Rows = value; }
    private string? SelectedDiscipline { get => Browser.Discipline; set => Browser.Discipline = value; }   // null = All disciplines
    private string? SelectedKind { get => Browser.Kind; set => Browser.Kind = value; }                     // null = All detail types
    // true after Loaded — chip/tab Checked events fire during XAML init and must no-op until then
    private bool UiReady { get => Browser.IsReady; set => Browser.IsReady = value; }
    private DetailPicks Picks => Browser.Session.Picks;
    private StandardDetailsView SavedView => Browser.Session.View;
    internal DataGrid DocumentsGrid => Browser.DocumentsGrid;
    internal TextBox SearchBox => Browser.SearchBox;
    internal RadioButton ChipAll => Browser.ChipAll;
    internal ComboBox KindFilterCombo => Browser.KindFilterCombo;
    internal ListBox ThumbnailList => Browser.ThumbnailList;
    internal Slider ThumbnailSizeSlider => Browser.ThumbnailSizeSlider;
    internal RadioButton IndividualSwitch => Browser.IndividualSwitch;
    internal RadioButton ThumbnailsSwitch => Browser.ThumbnailsSwitch;
    internal ColumnDefinition CatalogListColumn => Browser.CatalogListColumn;
    internal ColumnDefinition DetailPaneColumn => Browser.DetailPaneColumn;
    internal DataGridTemplateColumn ListPickColumn => Browser.ListPickColumn;
    internal DataGridTextColumn ListIdColumn => Browser.ListIdColumn;
    internal DataGridTextColumn ListGroupColumn => Browser.ListGroupColumn;
    internal DataGridTemplateColumn ListStatusColumn => Browser.ListStatusColumn;

    public StandardDetailsWindow()
    {
        InitializeComponent();
        ShowRefusal =(message, caption, icon) => MessageBox.Show(this, message, caption, MessageBoxButton.OK, icon);
        _askRejectReason = what => RejectReason.Ask(this, what);
        // This window's parts around the browser's list (written in BrowserParts in the markup).
        Browser.ToolbarRight = HeroSummaryText;
        Browser.Tabs = CatalogTabs;
        Browser.ListActions = ListActionsPanel;
        Browser.ListOverlay = EmptySheetsPanel;
        Browser.ListFooter = PickBar;
        Browser.Side = DetailPane;
        Browser.ListTop = CreateSheetButton;
        Browser.PaneBarRight = BackToSheetButton; // beside the switch, not over the title: it took the drawing's height in a small window
        // A chip, the type or a search reads the whole list again, not the picked ones.
        Browser.Reload = () => { _showPicked = false; return LoadDocumentsUiAsync(); };
        Browser.ViewChanged += () => ApplyCatalogModeLayout(DocumentsGrid.SelectedItem as DocumentRow);
        Browser.SuggestChange += async row => await SuggestChangeAsync(row); // a click's handler: what it throws goes to the app's handler
        Picks.Ticked += Picked;
        Browser.GroupPdf += async (collection, button) => await OpenCollectionPdfAsync(collection, button); // a click's handler
        DocumentsGrid.SelectionChanged += DocumentsGrid_SelectionChanged; // after the browser's own (its thumbnails follow first)
        DocumentsGrid.SizeChanged += DocumentsGrid_SizeChanged; // the discipline column only where it has the room (polish item 1)
        _previewZoom = new PreviewZoomPan(PreviewImage, PreviewSurface);
        // Hidden, not collapsed: its strip under the drawing keeps its height, so the drawing does not jump as Fit comes and goes.
        _previewZoom.Changed += () => FitPreviewButton.Visibility = _previewZoom.IsFitted ? Visibility.Hidden : Visibility.Visible;
        Closed += (_, _) => _closed = true;
        Loaded += StandardDetailsWindow_Loaded;
    }

    /// <summary>The window's mode, and whether its browser offers thumbnails there (Details only).</summary>
    private void SetCatalogMode(bool parts, bool sheets)
    {
        // Row 10472 (Ian 22 Dec #159021, ruling 4): Parts is the gatekeeper's Approve / Reject of the Quick Insert families, so only a
        // gatekeeper has it. Refused HERE, the one place parts mode is set, so no route to it (a tab, a way back, one added later) gets past.
        _partsMode = parts && MayDecide;
        _sheetsMode = sheets;
        Browser.ThumbnailsAllowed = !_partsMode && !sheets;
        Browser.GroupPdfShown = sheets; // a collection's whole set (row 10472 W2 item 1)
        CreateSheetButton.Visibility = sheets ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void StandardDetailsWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try { await HeaderLoader.ApplyAsync(HeaderBar); }
        catch (Exception ex) { Log.Warning(ex, "Standard Details: header loader failed."); }

        var databaseOptions = Kor.Operations.Services.AppServices.Get<DatabaseOptions>();
        var connectionString = databaseOptions.KorTransmittalsDb;
        if (!string.IsNullOrWhiteSpace(connectionString))
            _repo = new StandardDetailsRepository(connectionString);
        if (!string.IsNullOrWhiteSpace(databaseOptions.KorStandardsDb))
        {
            var catalogue = _korStandardsRepo = new KorStandardsReadRepository(databaseOptions.KorStandardsDb);
            Browser.LoadArt = number => catalogue.LoadRenderedImageAsync("detail", number);
            Browser.Session.LoadGroups = catalogue.LoadDetailGroupsAsync; // row 10472 W4: shared with the composer through the session
        }
        if (!string.IsNullOrWhiteSpace(databaseOptions.KorStandardsPromoterDb))
            _promoterRepo = new KorStandardsPromoterRepository(databaseOptions.KorStandardsPromoterDb);
        var storageOptions = Kor.Operations.Services.AppServices.Get<StorageOptions>();
        var storageRoot = StandardDetailsFileStore.NormalizeStorageRoot(storageOptions.StandardDetailsFileStorageRootPath);
        _fileStore = new StandardDetailsFileStore(storageRoot);
        _masterPublishOptions = new StandardDetailsMasterPublishOptions(
            storageOptions.StandardDetailsAuthoringPath,
            storageOptions.StandardDetailsMasterPath,
            storageOptions.StandardDetailsBridgeRoot);
        _ = CheckCadFolderOnceAsync(storageOptions.StandardDetailsBridgeRoot); // #156977: off the UI thread; the window does not wait for it
        _userIdentity = StandardDetailsAccessPolicy.ResolveCurrentUserIdentity(Kor.Operations.Services.AppServices.Get<UserOptions>(), HeaderBar?.UserEmail);
        _policy = new StandardDetailsAccessPolicy(_userIdentity);
        ShowForRole();
        _filterRecordsBySelectedGroup = FilterByGroupCheckBox.IsChecked == true;
        Browser.RestoreView();
        await EnsureGroupSchemaStateAsync();
        ApplyCatalogModeLayout(null);
        await LoadGroupsUiAsync();
        await LoadDocumentsUiAsync();
        UpdateActionStates();
        UiReady = true;
        await ShowProposalCountAsync(); // row 10369: open proposals on the Gatekeeper button
        StartCatalogueWatch(); // row 10472 W2 item 4
        SetActivityMessage("Ready.", BannerTone.Info);
    }

    /// <summary>The buttons this person can use (16 Dec call: engineers met grey Approve and Reject, and asked how to approve). Each is
    /// shown by the right its own handler asks for, so nobody is offered what they would be refused: approving for most, publishing
    /// for Publish and Save layout. Tools is for everyone; the gatekeeper's tasks are under their own button (row 10370, StandardDetailsMenu).</summary>
    private void ShowForRole()
    {
        PurposeText.Text = Purpose(MayDecide);
        // Parts and Open list as PDF: by the same test as Approve / Reject (row 10472; Ian 22 Dec on Griffin 1.3 - an engineer has Make PDF
        // and each collection's Open PDF, the whole list as one PDF is the gatekeeper's review set).
        Show(MayDecide, AddDetailButton, RejectButton, ApproveButton, PartsTab, OpenReviewSetButton);
        SheetGroupsButton.Margin = new Thickness(MayDecide ? 8 : 0, 0, 0, 0); // alone at the right for an engineer: no gap beside a button that is not there
        ShowMenusFor(StandardDetailsMenu.Rights(_policy).MayApprove, CanSeeSaveLayout(_policy));
    }

    /// <summary>The Gatekeeper button and its publisher section for these rights (StandardDetailsMenu). Internal so a UI test sets each role
    /// on a built window and reads the lines shown.</summary>
    internal void ShowMenusFor(bool mayApprove, bool mayPublish)
    {
        Show(StandardDetailsMenu.ShowsGatekeeper(mayApprove, mayPublish), GatekeeperButton);
        Show(StandardDetailsMenu.ShowsPublisherSection(mayPublish), PublisherSeparator, PublishMenuItem, SaveLayoutMenuItem);
        GatekeeperButton.ToolTip = mayPublish
            ? "The gatekeeper's tasks: proposals, edit, retire, reconcile, the registers, publish to the MASTER"
            : "The gatekeeper's tasks: proposals, edit, retire, reconcile, the registers";
    }

    private static void Show(bool shown, params UIElement[] elements)
    {
        foreach (var element in elements) element.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
    }

    private static Guid CreateStableUserGuid(string input)
    {
        var hash = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(input ?? "unknown"));
        var bytes = new byte[16];
        Array.Copy(hash, bytes, 16);
        return new Guid(bytes);
    }

    private bool EnsureCanContribute(string action) => EnsureAllowed(_policy?.CanContribute() == true, $"You do not have permission to {action}.", "Permission");
    private bool EnsureCanApproveReject(string action) => EnsureAllowed(_policy?.CanApproveOrReject() == true, $"You do not have permission to {action}.", "Permission");
    /// <summary>Save layout writes the office sets from the MASTER, so only the gatekeeper (publishers and admins) sees it (row 9671).</summary>
    internal static bool CanSeeSaveLayout(StandardDetailsAccessPolicy? policy) => policy?.CanPublish() == true;

    private bool EnsureCanPublishAction() => EnsureAllowed(_policy?.CanPublish() == true, "You do not have permission to publish versions.", "Permission");
    private bool EnsureCanManageGroupAction(string action) => EnsureAllowed(_policy?.CanManageGroups() == true, $"You do not have permission to {action}.", "Permission");
    private bool EnsureGroupFeatureAvailable() => EnsureAllowed(_groupSchemaAvailable, "Group features are unavailable for this database login.", "Group Features Unavailable", "Group features are unavailable with the current database permissions. Core record and revision workflow is still available.", MessageBoxImage.Information);

    /// <summary>The box that says an action was refused; a test reads the words instead, since the box waits for a person.</summary>
    internal Action<string, string, MessageBoxImage> ShowRefusal { get; set; }

    private bool EnsureAllowed(bool allowed, string message, string caption, string? dialogMessage = null, MessageBoxImage icon = MessageBoxImage.Warning)
    {
        if (allowed) return true;
        SetActivityMessage(message, BannerTone.Warning);
        ShowRefusal(dialogMessage ?? message, $"Standard Details — {caption}", icon);
        return false;
    }

    private void SetActivityMessage(string message, BannerTone tone)
    {
        ActivityMessageText.Text = message;
        ActivityMessageText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(tone switch
        {
            BannerTone.Success => "#FF1E6B3A",
            BannerTone.Warning => "#FF8A5A00",
            BannerTone.Error => "#FF9D1C1C",
            _ => "#FF5E7185"
        }));
    }

    private string? _longRunning;

    /// <summary>Starts the busy band for a long Tools action: a moving bar, what is running, the latest step under it, and the
    /// Tools menu and Add detail off until <see cref="EndLongRunning"/>. Internal so a render test shows the state without
    /// running the action (Publish and Save layout write the MASTER and the office sets).</summary>
    internal void ShowLongRunning(string what)
    {
        _longRunning = what;
        LongRunningText.Text = what;
        LongRunningPanel.Visibility = Visibility.Visible;
        StatusStrip.Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF6, 0xEE));
        UpdateActionStates();
    }

    internal void EndLongRunning()
    {
        _longRunning = null;
        LongRunningPanel.Visibility = Visibility.Collapsed;
        StatusStrip.Background = new SolidColorBrush(Color.FromRgb(0xF6, 0xF7, 0xF9));
        Browser.ForgetPictures(); // a publish captures the drawings again
        Browser.BuildTiles();
        UpdateActionStates();
    }

    internal bool IsLongRunning => _longRunning is not null;

    // ---- row 10472 W2 item 4: the list, its drawings and the proposals read again by themselves when the catalogue moves ----

    internal static readonly TimeSpan CatalogueEvery = TimeSpan.FromMinutes(1);
    private readonly CatalogueWatch _catalogueWatch = new();

    /// <summary>Internal so a render test can set where it starts and see a move read the list again.</summary>
    internal CatalogueWatch CatalogueWatch => _catalogueWatch;
    private System.Windows.Threading.DispatcherTimer? _catalogueTimer;
    private bool _readingCatalogue;
    private bool _closed;
    private bool _catalogueLoadFailed; // the last list read failed (LoadDocumentsUiAsync)

    private void StartCatalogueWatch()
    {
        if (_closed || _korStandardsRepo is null || _catalogueTimer is not null) return; // closed while it loaded: no timer (review 6153)
        _ = CatalogueTickAsync(); // where it starts
        _catalogueTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, Dispatcher) { Interval = CatalogueEvery };
        _catalogueTimer.Tick += async (_, _) => await CatalogueTickAsync(); // a timer's handler: what it throws goes to the app's handler
        _catalogueTimer.Start();
        Closed += (_, _) => _catalogueTimer?.Stop();
    }

    /// <summary>One read of the catalogue's mark; the proposals are counted again every time. Left for the next minute while the
    /// window is busy (a PDF, a CAD export, a publish) or a dialog of its own is open (a MessageBox is not one: the list may be read again
    /// behind it; a decision there acts on the row it was asked about). Every window this one owns is such a dialog, opened with
    /// ShowDialog; Compose Sheet is not owned (SheetComposerWindow.ShowBeside), so the check goes on while it is open and the person
    /// browses this window beside it (final walk, 4-2's first limit). Not covered: a window owned and opened with Show would stop the check.</summary>
    internal async Task CatalogueTickAsync()
    {
        if (_korStandardsRepo is not { } catalogue || _readingCatalogue || IsLongRunning || _openingReviewSet || _openingCatalogPdf || _exportingCad
            || OwnedWindows.Count > 0) return;
        _readingCatalogue = true;
        try
        {
            string? stamp = null;
            try { stamp = await catalogue.LoadCatalogueStampAsync(); }
            catch (Exception ex) { Log.Warning(ex, "Standard Details: the catalogue's mark was not read."); }
            await ShowProposalCountAsync();
            // A move of the catalogue, or a list read that failed (at the start, a filter, a tab): read the list again. Pictures that could
            // not be read are asked for again either way. What Tools > Refresh did, each minute.
            var retry = _catalogueLoadFailed;
            var moved = _catalogueWatch.Moved(stamp);
            // Busy again since the reads began (a dialog, a PDF, a publish): left for the next minute (the move is seen again then).
            if ((moved || retry) && (IsLongRunning || _openingReviewSet || _openingCatalogPdf || _exportingCad || OwnedWindows.Count > 0))
            {
                if (moved) _catalogueWatch.Unsee();
            }
            else if (moved || retry) await ReadCatalogueAgainAsync(moved);
            else Browser.ForgetUnreadPictures();
        }
        finally { _readingCatalogue = false; }
    }

    /// <summary>The list read again as it is filtered now, the drawings read again when shown, the same row selected and the list where it was.
    /// One rule (polish item 6): the person's latest choice wins. The row and the place put back are those the person had when the rows were
    /// swapped (a row picked while it read is kept, not snapped back); a read of the person's own that started meanwhile (a chip, a search, a
    /// tab) overtakes this one, which then puts nothing back; and the row's collection is left open or closed as the person left it.</summary>
    private async Task ReadCatalogueAgainAsync(bool moved)
    {
        var said = ActivityMessageText.Text;
        var mode = (_partsMode, _sheetsMode);
        Browser.ForgetPictures();
        // The minute's check has already taken the move (CatalogueWatch.Moved), so the list's own read below does not see one and would keep
        // the groups it has: they are forgotten here and read again with the list (the composer's Find details reads them at its next read).
        if (moved) Browser.Session.ForgetGroups();
        var generation = _catalogLoadGeneration + 1; // LoadDocumentsUiAsync takes the next one before it first waits
        await LoadDocumentsUiAsync();
        if (generation != _catalogLoadGeneration) return; // overtaken by the person's own read: what it shows is theirs
        if (_catalogueLoadFailed)
        {
            _catalogueWatch.Unsee(); // tried again at the next minute; the read's own words stay
            return;
        }

        if (mode != (_partsMode, _sheetsMode)) return; // the person went to another tab meanwhile: that tab is theirs
        var selected = _chosenAtSwap;
        var scrolled = _scrolledAtSwap;
        // A part by its family and type (its label may repeat); a detail or sheet by its number.
        // A detail listed in several groups (row 10472 W4): the same detail in the same group the person had chosen it in.
        if (selected is not null && (selected.IsPart
                ? CatalogRows.FirstOrDefault(x => x.IsPart && x.FamilyName == selected.FamilyName && x.TypeName == selected.TypeName)
                : Browser.SameLine(selected)) is { } row)
            Browser.SelectKeepingGroups(row); // a collection the person closed is not opened again for it
        // The collections open again as their headers load (as Back to the sheet waits): only then is the list as tall as it was.
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
        if (generation != _catalogLoadGeneration) return;
        DocumentsGrid.UpdateLayout();
        if (scrolled is { } offset) ListScroller()?.ScrollToVerticalOffset(offset);
        if (ActivityMessageText.Text == said) // the read said nothing of its own (picks no longer listed)
            SetActivityMessage(moved ? "The catalogue changed (a publish, a decision or an edit): the list and its drawings were read again." : "The list could be read again.", BannerTone.Info);
    }

    /// <summary>"1 sheet", "2 sheets" (walk 2: "1 sheets · 1 collections").</summary>
    internal static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

    /// <summary>The count over the list breaks only between its parts, after a dot (cold look 21 Dec: at 1060 it read "572 / approved"
    /// and "5 collections / · 0 approved"): the words of a part are held together, and the dot stays at the end of the line it ends.</summary>
    internal static string BreaksOnlyBetween(string summary)
    {
        // One break at most, after the first part: "630 details" over "572 approved · 58 pending" (two lines within the chips' 38).
        var parts = summary.Split("  ·  ").Select(part => part.Replace(' ', '\u00A0')).ToList();
        return parts.Count == 1 ? parts[0] : parts[0] + "\u00A0\u00A0·  " + string.Join("\u00A0\u00A0·\u00A0\u00A0", parts.Skip(1));
    }

    /// <summary>The Parts header. A part is labelled Approved, Held, Pending or Rejected (PartStatusLabel), never "Retired", so
    /// the old "N parts · A approved · 0 retired" left the rest unaccounted for (walk 9 Dec, row 9677: 313 parts, 288 approved,
    /// 25 nowhere). Held counts as pending, as it does for details; rejected is shown only when there is one.</summary>
    internal static string PartsSummary(IEnumerable<string?> statusLabels)
    {
        var labels = statusLabels.ToList();
        if (labels.Count == 0) return "No parts";
        var approved = labels.Count(x => string.Equals(x, "Approved", StringComparison.Ordinal));
        var rejected = labels.Count(x => string.Equals(x, "Rejected", StringComparison.Ordinal));
        var pending = labels.Count - approved - rejected;
        return $"{Plural(labels.Count, "part")}  ·  {approved} approved  ·  {pending} pending" + (rejected > 0 ? $"  ·  {rejected} rejected" : "");
    }

    /// <summary>Who sees Approved, Pending and the rest: the people who decide it. An engineer sees when the drawing was captured
    /// instead (Jim, 16 Dec). Parts keep their status for everyone: nothing records when a part was drawn.</summary>
    internal static bool SeesStatus(bool mayDecide, bool isPart) => mayDecide || isPart;

    /// <summary>What someone who does not decide reads on a detail that is pending or on hold (Griffin, 16 Dec: "how is it in the library if
    /// it's pending?"). The rest say nothing: an approved one still waits for a publish, so none is called ready. Nor does a sheet:
    /// all 57 were pending on 16 Dec, and a mark on every one says nothing.</summary>
    /// F07 (audit 18 Dec): a REJECTED detail or sheet is never left unmarked for an engineer: it says so in the list and on its PDF page.
    internal static string NotReady(bool mayDecide, bool isPart, bool isSheet, string statusLabel)
        => SeesStatus(mayDecide, isPart) ? ""
            : statusLabel == "Rejected" ? RejectedWarning
            : !isSheet && statusLabel is "Pending" or "Held" ? "Not ready yet" : "";

    /// <summary>What an engineer reads on a rejected detail or sheet, in the list and on its PDF page.</summary>
    internal const string RejectedWarning = "Rejected: not a standard";

    private bool MayDecide => _policy?.CanApproveOrReject() == true;

    /// <summary>A day as the list, the pane and the PDFs write it, in the reader's own calendar.</summary>
    internal static string Day(DateTime? utc, TimeZoneInfo? zone = null)
        => utc is { } at ? LocalTime(at, zone).ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture) : "";

    /// <summary>The line beside the buttons. A drafter can place a detail only once it is approved AND published (16 Dec call:
    /// "approve it and it goes into the drafters' palette" was not so).</summary>
    internal static string DetailHint(bool mayDecide) => mayDecide
        ? "Approving does not give it to drafters yet: they can place it after the next Publish to Master."
        : "Open PDF to mark this detail up. Its number and title are on the page.";

    /// <summary>The line under the window's name, for what this person is here to do.</summary>
    internal static string Purpose(bool mayDecide) => mayDecide
        ? "Approve the details drafters are allowed to place."
        : "Find a detail or a sheet, open it as a PDF and mark it up.";

    /// <summary>What Approve or Reject says under the pointer: what it does, or why it is grey.</summary>
    internal static string DecideTip(bool approve, bool enabled, bool mayDecide, bool hasPromoter, string? statusLabel, bool isPart, bool isSheet)
    {
        if (enabled)
        {
            if (isSheet) return approve ? "Approve this sheet as a standard sheet." : "Reject: it is not a standard sheet.";
            if (!approve) return "Reject: it is not a standard, and drafters can never place it.";
            return isPart ? "Approve: the part goes into the Quick Insert palette." : "Approve: drafters can place it after the next Publish to Master.";
        }

        if (!mayDecide) return "Only a gatekeeper can approve or reject.";
        if (statusLabel is null) return "Choose something in the list first.";
        if (!hasPromoter) return "This PC cannot save a decision: its connection to the catalogue only reads.";
        return approve && statusLabel == "Approved" ? "This is already approved." : "There is nothing here to approve or reject.";
    }

    private void UpdateHeroMetrics()
    {
        var n = CatalogRows.Count;
        if (_partsMode)
        {
            HeroSummaryText.Text = BreaksOnlyBetween(PartsSummary(CatalogRows.Select(x => x.StatusLabel)));
        }
        else if (_sheetsMode)
        {
            var collections = CatalogRows.Select(x => x.ViewGroup).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var approved = CatalogRows.Count(x => string.Equals(x.StatusLabel, "Approved", StringComparison.Ordinal));
            HeroSummaryText.Text = BreaksOnlyBetween(n == 0 ? "No sheets" : $"{Plural(n, "sheet")}  ·  {Plural(collections, "collection")}" + (MayDecide ? $"  ·  {approved} approved" : ""));
        }
        else
        {
            var approved = CatalogRows.Count(x => string.Equals(x.StatusLabel, "Approved", StringComparison.Ordinal));
            var pending = CatalogRows.Count(x => string.Equals(x.StatusLabel, "Pending", StringComparison.Ordinal) || string.Equals(x.StatusLabel, "Held", StringComparison.Ordinal));
            HeroSummaryText.Text = BreaksOnlyBetween(n == 0 ? "No details" : Plural(n, "detail") + (MayDecide ? $"  ·  {approved} approved  ·  {pending} pending" : ""));
        }
    }

    // Drives the right-hand pane from the selected row: title, subtitle, status pill, drawing (details
    // only), and which action affordances make sense. Parts have no standalone drawing and no approve
    // action — the pane says so rather than showing dead buttons.
    // Sets the text/status/action side of the pane synchronously. The drawing itself is loaded
    // asynchronously from the DB store by LoadPreviewAsync (details AND parts are approvable and both
    // carry art now), so this shows a placeholder and lets the image arrive.
    private void UpdateDetailPane(DocumentRow? row)
    {
        ApplyCatalogModeLayout(row);
        if (row is null)
        {
            DetailTitleText.Text = _partsMode ? "Select a part" : _sheetsMode ? "Select a sheet" : "Select a detail";
            DetailSubtitleText.Text = _partsMode ? "Pick a part on the left to review it." : _sheetsMode ? "Pick a sheet on the left to review it." : "Pick a detail on the left to review it.";
            DetailStatusPill.Visibility = Visibility.Collapsed;
            ActionHintText.Text = _partsMode
                ? MayDecide ? "Approve a part and it goes into the Quick Insert palette." : "These are the parts of the Quick Insert palette."
                : _sheetsMode
                    ? "Sheets are reviewed in the larger pane and can be opened as PDFs."
                    : DetailHint(MayDecide);
            DrawingFootnote.Visibility = Visibility.Collapsed;
            SetDetailTypeControl((string?)null, false);
            ShowPreviewEmpty(_partsMode ? "Select a part to see it." : _sheetsMode ? "Select a sheet to see it." : "Select a detail to see its drawing.");
            return;
        }

        DetailTitleText.Text = string.IsNullOrWhiteSpace(row.Title) ? row.DetailNumber : row.Title;
        DetailSubtitleText.Text = row.RightSubtitle;
        if (row.ShowsStatus) ApplyStatusPill(row.StatusLabel);
        // An engineer reads "Not ready yet" (or the rejected warning) beside the title too, not only in the list (cold look 21 Dec).
        else if (row.NotReadyText != "") ApplyStatusPill(row.StatusLabel == "Rejected" ? "Rejected" : "Held", row.NotReadyText);
        else DetailStatusPill.Visibility = Visibility.Collapsed;
        ActionHintText.Text = row.IsPart
            ? MayDecide ? "Approve → the part goes into the Quick Insert palette.  Reject → it never does." : "An approved part is in the Quick Insert palette."
            : row.IsSheet
                ? MayDecide ? "Open its PDF, approve it as a standard sheet, or reject it." : "Open PDF to print this sheet or mark it up."
                : DetailHint(MayDecide);
        DrawingFootnote.Visibility = Visibility.Collapsed;
        SetDetailTypeControl(row, row.IsDetail);
        // a sheet's type is not a detail type, and only a gatekeeper changes one: the Change Type picker goes, Open PDF (same flag above) stays
        if (row.IsSheet || !MayDecide) DetailTypePanel.Visibility = Visibility.Collapsed;
        ShowPreviewEmpty(row.IsPart ? "Loading part image…" : "Loading drawing…");
    }

    // Loads art only from the governed DB store (detail.RenderedImage), keyed by identity.
    // A token guards against a slow load landing after the selection moved on.
    private async Task LoadPreviewAsync(DocumentRow? row)
    {
        var token = ++_previewToken;
        if (row is null) return;

        if (_korStandardsRepo is not null)
        {
            var kind = row.IsDetail ? "detail" : "component";
            var key = row.IsDetail ? row.DetailNumber : $"{row.FamilyName}|{row.TypeName}";
            byte[]? bytes = null;
            try { bytes = await _korStandardsRepo.LoadRenderedImageAsync(kind, key); }
            catch (Exception ex) { Log.Warning(ex, "Standard Details: rendered image load failed for {Kind} {Key}.", kind, key); }
            if (token != _previewToken) return;
            if (bytes is { Length: > 0 })
            {
                ShowPreviewBytes(bytes, $"{kind}|{key}");
                if (row.IsDetail)
                {
                    (DateTime? CapturedAtUtc, string? Source)? provenance = null;
                    var failed = false;
                    try { provenance = await _korStandardsRepo.LoadDrawingProvenanceAsync(row.DetailNumber); }
                    catch (Exception ex) { failed = true; Log.Warning(ex, "Standard Details: capture information unavailable for {Number}.", row.DetailNumber); }
                    if (token != _previewToken) return;
                    DrawingFootnote.Text = failed ? "Capture date unavailable." : CaptureCaption(provenance?.CapturedAtUtc);
                    DrawingFootnote.ToolTip = provenance?.Source; // the capture's machine line, for whoever needs it
                    DrawingFootnote.Visibility = Visibility.Visible;
                }
                return;
            }
        }

        if (token != _previewToken) return;
        ShowPreviewEmpty(row.IsDetail
            ? "No drawing stored for this detail yet."
            : "No picture of this part is stored."); // nothing renders part pictures since Sync Part Images was cut (19 Dec, 638661f4)
    }

    /// <summary>A stored or generated UTC time as the reader's own wall time, for the capture caption and the composed
    /// PDFs, their save names and their source text (15 Dec walk: after 5 pm in Vancouver they carried tomorrow's date). Null zone = this PC's; tests pass theirs.</summary>
    internal static DateTime LocalTime(DateTime utc, TimeZoneInfo? zone = null)
        => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone ?? TimeZoneInfo.Local);

    /// <summary>The line under a drawing: "captured 30 Oct 2026", in the reader's own calendar day (8 Dec walk: it read
    /// "R24 sheet D1.05 v15059045 Rvt2026 bw · captured 2026-10-30T21:59:38.76849252").</summary>
    internal static string CaptureCaption(DateTime? capturedAtUtc, TimeZoneInfo? zone = null)
    {
        if (capturedAtUtc is not { } utc) return "No captured drawing.";
        return "captured " + Day(utc, zone);
    }

    // The drawing shown (what and its bytes), and the zoom it had when the pane was emptied for a new selection: the same drawing shown
    // again at once - the list read again by itself (row 10472 W2 item 4) - keeps its zoom; any other is shown whole.
    private string? _shownDrawing;
    private (string Drawing, Matrix View)? _keptView;

    private void ShowPreviewBytes(byte[] png, string what)
    {
        try
        {
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            using (var ms = new MemoryStream(png))
            {
                bmp.BeginInit();
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
            }
            bmp.Freeze();
            PreviewImage.Source = bmp;
            PreviewImage.Visibility = Visibility.Visible;
            var drawing = what + ":" + Convert.ToHexString(SHA256.HashData(png));
            if (_keptView is { } kept && kept.Drawing == drawing) _previewZoom.Show(kept.View); else _previewZoom.Fit(); // a new drawing is shown whole
            _shownDrawing = drawing;
            _keptView = null;
            PreviewEmpty.Visibility = Visibility.Collapsed;
        }
        catch
        {
            ShowPreviewEmpty("Could not load the image.");
        }
    }

    private readonly PreviewZoomPan _previewZoom;

    /// <summary>The drawing pane's zoom; internal so a render test zooms it as the wheel would.</summary>
    internal PreviewZoomPan PreviewZoom => _previewZoom;

    private void FitPreview_Click(object sender, RoutedEventArgs e) => _previewZoom.Fit();

    private void ShowPreviewEmpty(string message)
    {
        // Kept from the drawing last shown zoomed; an empty pane between (the list read again, then the row selected again) keeps it.
        if (PreviewImage.Visibility == Visibility.Visible && _shownDrawing is { } shown) _keptView = _previewZoom.IsFitted ? null : (shown, _previewZoom.Matrix);
        PreviewImage.Source = null;
        PreviewImage.Visibility = Visibility.Collapsed;
        _previewZoom.Fit();
        PreviewEmpty.Text = message;
        PreviewEmpty.Visibility = Visibility.Visible;
    }

    // In a short window the links of a sheet leave more of the pane to its drawing: two rows of chips, three in the usual one.
    private void DetailPane_SizeChanged(object sender, SizeChangedEventArgs e)
        => SheetDetailsScroll.MaxHeight = ChipStripHeight(e.NewSize.Height);

    /// <summary>The links of a sheet show whole rows of chips (a one-line chip and its gap: 32), two at least, three at most; the rest
    /// scroll (cold look 21 Dec: the last row was cut in half).</summary>
    internal static double ChipStripHeight(double paneHeight) => Math.Clamp(Math.Floor(paneHeight * 0.24 / ChipRow), 2, 3) * ChipRow;

    internal const double ChipRow = 32;

    private void ApplyStatusPill(string label, string? words = null)
    {
        string bg, fg;
        var text = label switch
        {
            "Approved" => "Approved",
            "Pending" => "Pending", // one word everywhere: the list, the count and this pill (polish item 10)
            "Held" => "On hold",
            "Rejected" => "Rejected",
            "Active" => "Active",
            "Retired" => "Retired",
            _ => label
        };
        switch (label)
        {
            case "Approved":
            case "Active":
                bg = "#FFE7F4EA"; fg = "#FF2C7A3F"; break;
            case "Pending":
            case "Held":
                bg = "#FFFBF3E2"; fg = "#FF8A6D1F"; break;
            case "Rejected":
                bg = "#FFFBECEB"; fg = "#FFB23A2E"; break;
            default:
                bg = "#FFEFF1F3"; fg = "#FF5B636D"; break;
        }
        DetailStatusPill.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(bg));
        DetailStatusDot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fg));
        DetailStatusPillText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fg));
        DetailStatusPillText.Text = words ?? text;
        DetailStatusPill.Visibility = Visibility.Visible;
    }

    private void UpdateActionStates()
    {
        var selectedGroup = GroupsTree.SelectedItem as GroupNode;
        var selectedDoc = DocumentsGrid.SelectedItem as DocumentRow;
        var selectedVersion = VersionsGrid.SelectedItem as VersionRow;
        var canManageGroups = (_policy?.CanManageGroups() == true) && _groupSchemaAvailable;
        var canContribute = _policy?.CanContribute() == true;
        var canAssignToSelectedGroup = selectedGroup is not null && (selectedGroup.GroupId is not null || string.Equals(selectedGroup.Name, "All Records", StringComparison.OrdinalIgnoreCase));

        AddGroupButton.IsEnabled = canManageGroups; AddSubgroupButton.IsEnabled = canManageGroups && selectedGroup?.GroupId is not null; RenameGroupButton.IsEnabled = canManageGroups && selectedGroup?.GroupId is not null; RemoveGroupButton.IsEnabled = canManageGroups && selectedGroup?.GroupId is not null;
        CreateRecordButton.IsEnabled = canContribute; UploadVersionButton.IsEnabled = canContribute && selectedDoc is { IsDetail: false }; LinkDetailButton.IsEnabled = canContribute && selectedDoc is { IsDetail: false } && _korStandardsRepo is not null; RegistersButton.IsEnabled = _korStandardsRepo is not null; PublishToMasterButton.IsEnabled = _korStandardsRepo is not null && (_policy?.CanPublish() == true); ComposeSheetButton.IsEnabled = _korStandardsRepo is not null; AssignRecordButton.IsEnabled = canContribute && selectedDoc is { IsDetail: false } && _groupSchemaAvailable && canAssignToSelectedGroup; DeleteRecordButton.IsEnabled = canContribute && selectedDoc is { IsDetail: false };
        OpenFileButton.IsEnabled = selectedVersion is not null; SubmitButton.IsEnabled = canContribute && selectedVersion is not null && selectedVersion.Status == StatusDraft; ApproveButton.IsEnabled = CanApprove(_policy?.CanApproveOrReject() == true, _promoterRepo is not null, selectedDoc is { IsDetail: true } or { IsPart: true }, selectedDoc?.StatusLabel, selectedVersion is not null && selectedVersion.Status == StatusSubmitted); RejectButton.IsEnabled = (_policy?.CanApproveOrReject() == true) && (((selectedDoc is { IsDetail: true } or { IsPart: true }) && _promoterRepo is not null) || (selectedVersion is not null && selectedVersion.Status == StatusSubmitted)); PublishButton.IsEnabled = (_policy?.CanPublish() == true) && selectedVersion is not null && selectedVersion.Status == StatusApproved;
        ApproveButton.ToolTip = DecideTip(true, ApproveButton.IsEnabled, MayDecide, _promoterRepo is not null, selectedDoc?.StatusLabel, selectedDoc?.IsPart == true, selectedDoc?.IsSheet == true);
        RejectButton.ToolTip = DecideTip(false, RejectButton.IsEnabled, MayDecide, _promoterRepo is not null, selectedDoc?.StatusLabel, selectedDoc?.IsPart == true, selectedDoc?.IsSheet == true);
        DetailTypeCombo.IsEnabled = selectedDoc is { IsDetail: true } && _promoterRepo is not null && _policy?.CanApproveOrReject() == true;
        OpenSheetPdfButton.IsEnabled = selectedDoc is { IsDetail: true } && _korStandardsRepo is not null && !_openingCatalogPdf && !_exportingCad;
        UpdateExportCadButton();
        // While Publish or Save layout runs, no second Tools action and no Add detail can start (both go to the one bridge).
        ToolsButton.IsEnabled = !IsLongRunning;
        GatekeeperButton.IsEnabled = !IsLongRunning;
        AddDetailButton.IsEnabled = !IsLongRunning;
    }

    /// <summary>Approve is for something not yet approved: an approved detail, sheet or part has nothing to approve (8 Dec walk:
    /// it stayed enabled). A sheet row is a catalogue detail (IsDetail with IsSheet, LoadDocumentsUiAsync), so it takes the same
    /// path. A legacy document version is approvable while submitted.</summary>
    internal static bool CanApprove(bool mayDecide, bool hasPromoter, bool isDetailOrPart, string? statusLabel, bool versionSubmitted)
        => mayDecide && ((isDetailOrPart && hasPromoter && !string.Equals(statusLabel, "Approved", StringComparison.Ordinal)) || versionSubmitted);

    private bool? _sheetLayout; // the layout last given to the columns: a sheet's or not

    private void ApplyCatalogModeLayout(DocumentRow? row)
    {
        var sheetLayout = _sheetsMode || row?.IsSheet == true;
        // The widths only when the kind of layout changes (a sheet's, a detail's): set on every selection they would undo the divider a
        // person dragged (row 10472 W2 item 3).
        if (_sheetLayout != sheetLayout)
        {
            _sheetLayout = sheetLayout;
            // 470, as the sheets: a detail number takes at most two lines (at 460 KOR-D-01618 took three, cold look 21 Dec; at 1060 the list was 467 before the
            // divider, and 480 cost the gatekeeper's drawing its least height there). Narrower, the DataGrid squeezes
            // the number column until KOR-D-01618 takes five lines (seen dragged to 1.2* in the thumbnails walk, 21 Dec).
            CatalogListColumn.MinWidth = 470;
            CatalogListColumn.Width = new GridLength(sheetLayout ? 1.65 : 2.6, GridUnitType.Star);
            DetailPaneColumn.Width = new GridLength(sheetLayout ? 4 : 3, GridUnitType.Star);
        }
        // A part's name ("1 Ply Parallam 3 1/2") is longer than a KOR-D number; it wraps either way.
        ListStatusColumn.Header = _partsMode ? "STATUS" : MayDecide ? "STATUS, CAPTURED" : "DRAWING CAPTURED";
        ListPickColumn.Visibility = _partsMode || _korStandardsRepo is null ? Visibility.Collapsed : Visibility.Visible;
        ListIdColumn.Width = new DataGridLength(_partsMode ? 150 : _sheetsMode ? 76 : 104);
        // Polish item 1: a detail number on one line ("KOR-D-01001", not "KOR- / D-01001" at 1060 or three pieces at the list's least width):
        // its column is never squeezed below the number (98, as the composer's), and the discipline gives way instead (FitListColumns).
        ListIdColumn.MinWidth = _partsMode ? 0 : _sheetsMode ? 60 : DetailNumberWidth;
        ListGroupColumn.Width = new DataGridLength(_partsMode ? 140 : 96); // a palette ("Fasteners / Bolts") reads whole (cold look 21 Dec), wrapping
        ListStatusColumn.Width = new DataGridLength(_partsMode || MayDecide ? 142 : 128); // an engineer's: a date or "Not ready yet" (112 emptied that pill)
        ListStatusColumn.MinWidth = 112; // "Approved" and its dot whole in the pill (polish item 2)
        // The foot of the margin is the band of Fit and the capture date (PreviewFooter, 30 high): a fitted drawing ends above it (polish item 5).
        PreviewImage.Margin = sheetLayout ? new Thickness(10, 10, 10, 32) : new Thickness(26, 26, 26, 32);
        PreviewEmpty.MaxWidth = sheetLayout ? 520 : 360;
        FitListColumns();
    }

    /// <summary>"KOR-D-01234" at the list's size with its margins: the number column's least width.</summary>
    internal const double DetailNumberWidth = 98;

    /// <summary>The least the list needs with its discipline column: the tick, the number, a title of two words a line, the discipline, the
    /// status and the scroll bar.</summary>
    internal static double WidthWithDiscipline(double statusWidth) => 36 + DetailNumberWidth + 140 + 96 + statusWidth + 18;

    /// <summary>The DISCIPLINE column, on Details, only where the list has the room for it beside a whole number and a readable title (the
    /// chips and the pane's subtitle say the discipline too). Sheets have none (their collection is the group); Parts keep their palette.</summary>
    private void FitListColumns()
    {
        var wanted = !_sheetsMode;
        var room = _partsMode || DocumentsGrid.ActualWidth <= 0 || DocumentsGrid.ActualWidth >= WidthWithDiscipline(ListStatusColumn.Width.Value);
        var visibility = wanted && room ? Visibility.Visible : Visibility.Collapsed;
        if (ListGroupColumn.Visibility != visibility) ListGroupColumn.Visibility = visibility;
    }

    private void DocumentsGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // After the layout pass, never inside it: a column shown or hidden while the DataGrid arranges its cells throws (DataGridCellsPanel,
        // index out of range - seen in the live walk). The grid's own width does not change with it, so this does not come round again.
        if (e.WidthChanged) Dispatcher.BeginInvoke(FitListColumns, System.Windows.Threading.DispatcherPriority.Loaded);
    }


}
