#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace Kor.Operations.StandardDetails;

public partial class RegistersWindow : Window
{
    private readonly KorStandardsReadRepository _korRepo;
    private readonly StandardDetailsRepository _txRepo;
    private readonly KorStandardsPromoterRepository? _promoter;
    private readonly bool _canApproveReject;
    private readonly string _actorIdentity;
    private readonly StandardDetailsMasterPublishOptions? _approvalOptions;

    /// <summary>Build 3: the reason a Reject asks for (null = cancelled, nothing rejected). Settable so a UI test can answer it.</summary>
    internal Func<string, string?> AskRejectReason { get; set; }

    /// <summary>Row 10369: the reason a proposal's Decline asks for (null = cancelled, nothing declined). Settable so a UI test can answer it.</summary>
    internal Func<string, string?> AskDeclineReason { get; set; }

    /// <summary>Row 10369: Accept on a NEW proposal runs the existing Add detail (the owner's), given the proposal so it opens filled in (Ian #157077), and gets the number it minted (null = none
    /// added, the proposal stays open). Null when the owner cannot add (then a new proposal cannot be accepted from here).</summary>
    private readonly Func<ProposalRow, Task<string?>>? _addDetailForProposal;
    private readonly bool _showProposals;

    /// <summary>Ian 22 Dec (Griffin 4): the window as its Proposals tab alone - asked for (Tools > My proposals), or because the person is
    /// not a gatekeeper: the Details Register, the Components Register and the Catalogue history are the gatekeeper's, so no caller can
    /// show them to anyone else. Those three are then not shown and not loaded.</summary>
    internal bool ProposalsOnly { get; }

    internal RegistersWindow(
        KorStandardsReadRepository korRepo,
        StandardDetailsRepository txRepo,
        KorStandardsPromoterRepository? promoter,
        bool canApproveReject,
        string actorIdentity,
        StandardDetailsMasterPublishOptions? approvalOptions = null,
        Func<ProposalRow, Task<string?>>? addDetailForProposal = null,
        bool showProposals = false,
        bool proposalsOnly = false)
    {
        _addDetailForProposal = addDetailForProposal;
        _showProposals = showProposals;
        ProposalsOnly = proposalsOnly || !canApproveReject;
        AskDeclineReason = what => RejectReason.AskDecline(this, what);
        _approvalOptions = approvalOptions; // N01: where an Approve reads the drawing it approves; none set up = Approve refuses
        _korRepo = korRepo ?? throw new ArgumentNullException(nameof(korRepo));
        _txRepo = txRepo ?? throw new ArgumentNullException(nameof(txRepo));
        _promoter = promoter;
        _canApproveReject = canApproveReject;
        _actorIdentity = string.IsNullOrWhiteSpace(actorIdentity) ? "operations" : actorIdentity;
        AskRejectReason = what => RejectReason.Ask(this, what);
        InitializeComponent();

        var canAct = _canApproveReject && _promoter != null;
        Title = TitleText.Text = Heading(ProposalsOnly);
        SubtitleText.Text = Subtitle(canAct, ProposalsOnly);
        ApproveButton.Visibility = canAct ? Visibility.Visible : Visibility.Collapsed;
        RejectButton.Visibility = canAct ? Visibility.Visible : Visibility.Collapsed;
        ApprovalHint.Text = canAct
            ? "Select a detail, then Approve (sets human-confirmed) or Reject."
            : "Read-only — approve/reject needs the Approver, Publisher, or Admin role.";

        // Row 10369: a gatekeeper decides proposals; everyone else sees only their own (My proposals).
        AcceptProposalButton.Visibility = canAct ? Visibility.Visible : Visibility.Collapsed;
        DeclineProposalButton.Visibility = canAct ? Visibility.Visible : Visibility.Collapsed;
        ShowOpenItem.Visibility = canAct ? Visibility.Visible : Visibility.Collapsed;
        ShowAllItem.Visibility = canAct ? Visibility.Visible : Visibility.Collapsed;
        _loadingProposals = true;
        ProposalsShowCombo.SelectedIndex = canAct && !proposalsOnly ? 0 : 1; // My proposals starts on the person's own, a gatekeeper's too
        ProposalsShowCombo.Visibility = canAct ? Visibility.Visible : Visibility.Collapsed; // one choice is no choice: the heading says whose they are
        _loadingProposals = false;
        ProposalHint.Text = ProposalsHint(canAct);
        if (ProposalsOnly)
        {
            // A collapsed tab loses its header only: Proposals, selected, still shows its content, under the window's own heading.
            foreach (var tab in new[] { DetailsTab, ComponentsTab, HistoryTab, ProposalsTab }) tab.Visibility = Visibility.Collapsed;
        }

        if (_showProposals || ProposalsOnly) ProposalsTab.IsSelected = true;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e) => await LoadShownAsync();

    /// <summary>Reads what this view shows (on opening, and Refresh): the proposals, and the three registers only where they are shown.</summary>
    private async Task LoadShownAsync()
    {
        if (!ProposalsOnly)
        {
            await LoadDetailsAsync(DetailSearchBox.Text?.Trim() ?? string.Empty);
            await LoadComponentsAsync(ComponentSearchBox.Text?.Trim() ?? string.Empty);
            await LoadReviewHistoryAsync();
        }

        await LoadProposalsAsync();
    }

    // -------------------------------------------------------------------------- proposals (row 10369, db 211)

    private bool _loadingProposals;

    /// <summary>What the Proposals tab shows: "open" (a gatekeeper's list), "mine" or "all".</summary>
    internal string ProposalsShowing => (ProposalsShowCombo.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as string ?? "mine";

    internal static string ProposalsHint(bool canDecide) => canDecide
        ? "Accept on a new detail opens Add detail; on a change it records that you accept it (redraw the detail in AUTHORING as usual). Decline needs a reason."
        : "You see your own proposals and how each was decided. Propose one under Tools, or right-click a detail and Suggest a change.";


    internal static string KindText(ProposalRow row) => row.Kind == "change" ? $"Change {row.DetailNumber}" : "New detail";

    /// <summary>The outcome as the proposer reads it.</summary>
    internal static string OutcomeText(ProposalRow row) => row.Status switch
    {
        "accepted" => $"Accepted by {row.DecidedBy} {When(row.DecidedAtUtc)}" + (row.ResultDetailNumber.Length > 0 ? $" - added as {row.ResultDetailNumber}" : ""),
        "declined" => $"Declined by {row.DecidedBy} {When(row.DecidedAtUtc)}: {row.DecidedBecause}",
        _ => "Open - waiting for the gatekeeper",
    };

    private static string When(DateTimeOffset? at) => at is { } t ? t.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : "";

    /// <summary>The line beside the list: how many, of what.</summary>
    internal static string ProposalsSummaryText(string showing, IReadOnlyList<ProposalRow> rows)
    {
        var open = rows.Count(r => r.Status == "open");
        return showing switch
        {
            "open" => open == 1 ? "1 proposal to decide" : $"{open} proposals to decide",
            "mine" => $"{rows.Count} of yours · {open} open",
            _ => $"{rows.Count} proposals · {open} open",
        };
    }

    private async Task LoadProposalsAsync()
    {
        IReadOnlyList<ProposalRow>? rows;
        try
        {
            var showing = ProposalsShowing;
            rows = await _korRepo.LoadProposalsAsync(openOnly: showing == "open", proposedBy: showing == "mine" ? _actorIdentity : null);
        }
        catch (Exception ex)
        {
            ProposalsGrid.ItemsSource = null;
            ProposalsSummary.Text = "Proposals unavailable: " + ex.Message;
            return;
        }

        if (rows is null)
        {
            ProposalsGrid.ItemsSource = null;
            ProposalsSummary.Text = KorStandardsReadRepository.ProposalsNotInstalled;
            return;
        }

        ProposalsGrid.ItemsSource = rows.Select(r => new ProposalDisplayRow(r)).ToList();
        ProposalsSummary.Text = ProposalsSummaryText(ProposalsShowing, rows);
    }

    private async void ProposalsShow_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_loadingProposals || !IsLoaded) return;
        await LoadProposalsAsync();
    }

    private void ProposalsGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        var open = _canApproveReject && _promoter != null && ProposalsGrid.SelectedItem is ProposalDisplayRow { Row.Status: "open" };
        AcceptProposalButton.IsEnabled = open;
        DeclineProposalButton.IsEnabled = open;
        ProposalsGrid_CanOpenDrawing();
    }

    private async void AcceptProposal_Click(object sender, RoutedEventArgs e)
    {
        if (_promoter is null || !_canApproveReject || ProposalsGrid.SelectedItem is not ProposalDisplayRow { Row: var row }) return;
        const string Caption = "Standards Registers - Accept a proposal";
        string? added = null;
        if (row.Kind == "change")
        {
            if (MessageBox.Show(this, $"Accept the change to {row.DetailNumber}: {row.Title}?" + Environment.NewLine + Environment.NewLine
                    + "This records that you accept it. Redraw the detail in AUTHORING as usual: a changed drawing goes back to pending until it is approved again.",
                    Caption, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        }
        else
        {
            if (_addDetailForProposal is null)
            {
                MessageBox.Show(this, "A new detail is accepted by adding it: open the Registers from Standard Details' Gatekeeper > Proposals.", Caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (MessageBox.Show(this, $"Accept \"{row.Title}\"?" + Environment.NewLine + Environment.NewLine
                    + $"Bring the drawing into AUTHORING first ({AttachedDrawingWords(row)}). Add detail opens next, filled in from the proposal: pick the drawing there and it gets its number. "
                    + "If you add nothing, the proposal stays open.", Caption, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            added = await _addDetailForProposal(row);
            if (added is null)
            {
                ProposalsSummary.Text = "Nothing was added, so the proposal is still open.";
                return;
            }
        }

        await DecideAsync(row, accept: true, reason: null, added, Caption);
    }

    private async void DeclineProposal_Click(object sender, RoutedEventArgs e)
    {
        if (_promoter is null || !_canApproveReject || ProposalsGrid.SelectedItem is not ProposalDisplayRow { Row: var row }) return;
        const string Caption = "Standards Registers - Decline a proposal";
        var reason = AskDeclineReason($"\"{row.Title}\"");
        if (reason is null) return;
        if (reason.Length < MinDeclineReason)
        {
            MessageBox.Show(this, $"Say a little more: a reason of at least {MinDeclineReason} characters. Nothing was declined.", Caption, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        await DecideAsync(row, accept: false, reason, null, Caption);
    }

    /// <summary>Where the proposal's drawing is, in the Accept message's words (Ian #157077: the attached file, not a typed location).</summary>
    internal static string AttachedDrawingWords(ProposalRow row)
        => StandardDetailsFileStore.IsSharedPath(row.DrawingAt)
            ? $"the proposer attached it: {System.IO.Path.GetFileName(row.DrawingAt)}, opened with Open the drawing, and from Add detail"
            : $"it is at: {row.DrawingAt}";

    private void ProposalsGrid_CanOpenDrawing() =>
        OpenProposalDrawingButton.IsEnabled = ProposalsGrid.SelectedItem is ProposalDisplayRow { Row: var r } && StandardDetailsFileStore.IsSharedPath(r.DrawingAt);

    /// <summary>Ian #157077: any proposal with a file on the share opens it (proposer and gatekeeper alike).</summary>
    private void OpenProposalDrawing_Click(object sender, RoutedEventArgs e)
    {
        if (ProposalsGrid.SelectedItem is not ProposalDisplayRow { Row: var row } || !StandardDetailsFileStore.IsSharedPath(row.DrawingAt)) return;
        if (!System.IO.File.Exists(row.DrawingAt))
        {
            MessageBox.Show(this, $"The attached drawing is not there any more:{Environment.NewLine}{row.DrawingAt}", ProposalsOnly ? Title : "Standards Registers - Proposals", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Kor.Operations.Shared.ShellOpen.Path(row.DrawingAt);
    }

    /// <summary>The shortest decline reason detail.DecideProposal takes (db 211).</summary>
    internal const int MinDeclineReason = 10;

    private async Task DecideAsync(ProposalRow row, bool accept, string? reason, string? added, string caption)
    {
        AcceptProposalButton.IsEnabled = false;
        DeclineProposalButton.IsEnabled = false;
        var (ok, message) = await _promoter!.DecideProposalAsync(row.Id, accept, reason, added, _actorIdentity);
        // Review 5772: Add detail has already committed its number; if the decision then fails, say the detail is in the catalogue.
        if (!ok) MessageBox.Show(this, message + (added is null ? "" : Environment.NewLine + Environment.NewLine
                + $"{added} was added to the catalogue; the proposal is still open and does not name it."), caption, MessageBoxButton.OK, MessageBoxImage.Warning);
        await LoadProposalsAsync();
        if (ok) ProposalsSummary.Text = message + " " + ProposalsSummary.Text;
    }

    private sealed class ProposalDisplayRow
    {
        public ProposalDisplayRow(ProposalRow row) => Row = row;
        public ProposalRow Row { get; }
        public string KindText => RegistersWindow.KindText(Row);
        public string Title => Row.Title;
        public string SetName => Row.SetName;
        public string DrawingAt => Row.DrawingAt;
        public string Why => Row.Why;
        public string ProposedBy => Row.ProposedBy;
        public string ProposedText => When(Row.ProposedAtUtc);
        public string OutcomeText => RegistersWindow.OutcomeText(Row);
    }

    private async Task LoadDetailsAsync(string query)
    {
        try
        {
            var details = await _korRepo.LoadPaletteDetailsAsync(query);
            var links = await _txRepo.LoadLinkedDetailNumbersAsync();
            var byNumber = links
                .GroupBy(l => l.DetailNumber, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var rows = details.Select(d =>
            {
                byNumber.TryGetValue(d.DetailNumber, out var link);
                return new DetailRegisterDisplayRow
                {
                    DetailNumber = d.DetailNumber,
                    Title = d.Title,
                    Discipline = d.Discipline,
                    Confidence = d.Confidence,
                    IsSheet = d.IsSheet,
                    PlaceableText = d.IsPlaceable ? "Yes" : "No",
                    DivergesText = d.VariantsDiverge ? "Yes" : "No",
                    LinkedDocument = link?.DocumentTitle ?? string.Empty,
                    DocStatus = link is null ? string.Empty : StatusText(link.LatestStatus)
                };
            }).ToList();

            DetailsGrid.ItemsSource = rows;
            var placeable = rows.Count(r => r.PlaceableText == "Yes");
            var linked = rows.Count(r => r.LinkedDocument.Length > 0);
            // Walk 9 Dec (row 9677): KorTransmittals holds no document carrying a KOR-D number since the 23 Oct purge (010), so
            // both columns were blank on every row and the summary said "0 linked". They show again when one is linked.
            var showLinks = linked > 0;
            LinkedDocumentColumn.Visibility = showLinks ? Visibility.Visible : Visibility.Collapsed;
            DocStatusColumn.Visibility = showLinks ? Visibility.Visible : Visibility.Collapsed;
            DetailSummary.Text = $"{rows.Count} details · {placeable} placeable" + (showLinks ? $" · {linked} linked" : "");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Standards Registers - Details", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task LoadComponentsAsync(string query)
    {
        try
        {
            var components = await _korRepo.LoadComponentRegisterAsync(query);
            var rows = components.Select(c => new ComponentRegisterDisplayRow
            {
                Palette = c.Palette,
                Label = c.Label,
                FamilyName = c.FamilyName,
                TypeName = c.TypeName,
                Origin = c.Origin,
                RetiredText = c.IsRetired ? "Yes" : "No",
                InstanceCount = c.InstanceCount,
                UsedInDetails = c.UsedInDetails
            }).ToList();

            ComponentsGrid.ItemsSource = rows;
            var retired = rows.Count(r => r.RetiredText == "Yes");
            // Walk 9 Dec (row 9677): Instances and Used In were 0 on 410 of 410 because detail.DetailComponentUsage has had no
            // row since the 23 Oct purge (105), not because no detail uses a part. Zeros are only shown once a usage is observed.
            var usageObserved = rows.Any(r => r.InstanceCount > 0 || r.UsedInDetails > 0);
            InstancesColumn.Visibility = usageObserved ? Visibility.Visible : Visibility.Collapsed;
            UsedInColumn.Visibility = usageObserved ? Visibility.Visible : Visibility.Collapsed;
            ComponentSummary.Text = $"{rows.Count} components · {retired} retired" + (usageObserved || rows.Count == 0 ? "" : " · usage not observed yet");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Standards Registers - Components", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string StatusText(byte? status) => status switch
    {
        0 => "Draft",
        1 => "Submitted",
        2 => "Approved",
        3 => "Rejected",
        4 => "Published",
        5 => "Archived",
        _ => "None"
    };

    private async Task LoadReviewHistoryAsync()
    {
        try
        {
            var history = await _korRepo.LoadReviewHistoryAsync();
            ReviewHistoryGrid.ItemsSource = history.DefaultView;
            ReviewHistoryHint.Text = history.TableName == "Reviews"
                ? "Latest 1,000 recorded review decisions."
                : "Latest 1,000 catalogue changes. Individual approval history is not available in this view; current confidence is shown in the Details Register. "
                  + PublishLineNote;
        }
        catch (Exception ex)
        {
            ReviewHistoryGrid.ItemsSource = null;
            ReviewHistoryHint.Text = "Catalogue history unavailable: " + ex.Message;
        }
    }

    /// <summary>Why a publish line's count is not the Details list's (polish item 20, read 21 Dec: the 19 Dec publish captured 572 approved
    /// details and 56 sheets, 628; the list showed 630, those 572 and 58 not approved).</summary>
    internal const string PublishLineNote = "A Publish line counts the drawings that publish captured again: the approved details and the sheets. "
        + "Details not approved are not captured, so its count is not the Details list's.";

    /// <summary>The line under the title. It said "Read-only view" above Approve and Reject (walk 9 Dec, row 9677); it says
    /// read-only only when the buttons are not there.</summary>
    internal static string Subtitle(bool canApproveReject, bool proposalsOnly = false) => proposalsOnly
        ? canApproveReject
            ? "What people proposed for the catalogue. It opens on your own; the box above the list changes it to the open ones to decide, or all of them."
            : "What you proposed for the catalogue. The gatekeeper decides each one."
        : canApproveReject
            ? "Both registers the engineer governs: the KOR-D details and the canonical components. You can approve or reject a detail here; nothing else is edited."
            : "Read-only view of both registers the engineer governs: the KOR-D details and the canonical components.";

    /// <summary>The window's title and heading: the name of the menu line that opens it (review 6434) - Gatekeeper > Registers and catalogue
    /// history for the registers (it said "Standards Registers", a name no menu has: cleanup before V42, ledger row 56), Tools > My proposals
    /// for the Proposals tab alone.</summary>
    internal static string Heading(bool proposalsOnly) => proposalsOnly ? "My proposals" : "Registers and catalogue history";

    /// <summary>Catalogue history headers in words, not the query's field names (walk 9 Dec, row 9677: DetailNumber,
    /// FromValue, ChangedAtUtc). A name not listed here keeps its own name.</summary>
    internal static string HistoryHeader(string column) => column switch
    {
        "DetailNumber" => "Detail #",
        "ToConfidence" => "Set to",
        "Field" => "What",
        "FromValue" => "From",
        "ToValue" => "To",
        "ChangedBy" => "Changed by",
        "ChangedAtUtc" => "Changed (local time)",
        "Basis" => "Why",
        _ => column
    };

    /// <summary>A history time as the viewer's local wall time. Both ChangedAtUtc columns are datetimeoffset (an exact instant,
    /// stored with the server's -07:00/-08:00 offset), so the grid showed "12/8/2026 10:32 AM -07:00" under a header saying UTC.</summary>
    internal static string HistoryTime(object? value) => value switch
    {
        DateTimeOffset at => at.ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture),
        // Not returned today (both columns read datetimeoffset in sys.columns, 9 Dec); a bare time under a *Utc name is UTC.
        DateTime at => (at.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : at).ToLocalTime()
            .ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture),
        null or DBNull => string.Empty,
        _ => value.ToString() ?? string.Empty
    };

    private void ReviewHistoryGrid_AutoGeneratingColumn(object? sender, System.Windows.Controls.DataGridAutoGeneratingColumnEventArgs e)
    {
        e.Column.Header = HistoryHeader(e.PropertyName);
        if (e.PropertyType == typeof(DateTimeOffset) || e.PropertyType == typeof(DateTime))
        {
            e.Column = new System.Windows.Controls.DataGridTextColumn
            {
                Header = HistoryHeader(e.PropertyName),
                Binding = new System.Windows.Data.Binding(e.PropertyName) { Converter = HistoryTimeConverter.Instance },
                SortMemberPath = e.PropertyName
            };
        }
        // Polish item 21: From and To sized to their longest value ran the grid past its right edge ("To" cut, Changed by off screen). The free
        // text shares the room the other columns leave; every other column has a width of its own it is never squeezed below (in a narrow window
        // the auto-sized ones were squeezed to "Di", "W"); a long value is trimmed and whole in its tooltip. Too narrow for all: it scrolls.
        if (e.Column is not System.Windows.Controls.DataGridTextColumn column) return;
        var width = HistoryColumnWidth(e.PropertyName);
        column.Width = width is { } fixedWidth
            ? new System.Windows.Controls.DataGridLength(fixedWidth)
            : new System.Windows.Controls.DataGridLength(1, System.Windows.Controls.DataGridLengthUnitType.Star);
        column.MinWidth = width ?? 110;
        if (column.Binding is System.Windows.Data.Binding { Converter: null }) column.ElementStyle = (Style)FindResource("TrimmedCell");
    }

    /// <summary>A history column's own width, never squeezed; null for the free text (From, To, Why, Title), which shares the rest.</summary>
    internal static double? HistoryColumnWidth(string column) => column switch
    {
        "DetailNumber" => 100,
        "Field" => 210,
        "ToConfidence" => 110,
        "ChangedBy" => 170,
        "ChangedAtUtc" => 125,
        _ => null,
    };

    private sealed class HistoryTimeConverter : System.Windows.Data.IValueConverter
    {
        internal static readonly HistoryTimeConverter Instance = new();
        public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => HistoryTime(value);
        public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => System.Windows.Data.Binding.DoNothing;
    }

    private async void DetailSearch_Click(object sender, RoutedEventArgs e) => await LoadDetailsAsync(DetailSearchBox.Text?.Trim() ?? string.Empty);
    private async void ComponentSearch_Click(object sender, RoutedEventArgs e) => await LoadComponentsAsync(ComponentSearchBox.Text?.Trim() ?? string.Empty);

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadShownAsync();

    private void DetailsGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        var enable = _canApproveReject && _promoter != null && DetailsGrid.SelectedItem is DetailRegisterDisplayRow;
        ApproveButton.IsEnabled = enable;
        RejectButton.IsEnabled = enable;
    }

    private async void Approve_Click(object sender, RoutedEventArgs e) => await DecideSelectedDetailAsync("human-confirmed", "Approve");

    private async void Reject_Click(object sender, RoutedEventArgs e) => await DecideSelectedDetailAsync("rejected", "Reject");

    private async Task DecideSelectedDetailAsync(string toConfidence, string verb)
    {
        if (_promoter is null || !_canApproveReject)
        {
            return;
        }

        if (DetailsGrid.SelectedItem is not DetailRegisterDisplayRow row)
        {
            MessageBox.Show(this, "Select a detail first.", "Standards Registers", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Build 3 (#156970): a Reject asks why (required) and the reason goes into DetailHistory.Basis, shown under Reviews.
        string? reason = null;
        if (toConfidence == "rejected")
        {
            if ((reason = AskRejectReason($"{row.DetailNumber} — {row.Title}")) is null) return;
        }
        else if (MessageBox.Show(
                this,
                $"{verb} {row.DetailNumber} — {row.Title}?" + Environment.NewLine + Environment.NewLine
                    + $"This sets its confidence to '{toConfidence}' in KorStandards and journals a DetailHistory row.",
                $"Standards Registers — {verb}",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            return;
        }

        ApproveButton.IsEnabled = false;
        RejectButton.IsEnabled = false;
        try
        {
            var basis = reason is null
                ? $"Set to {toConfidence} in Standard Details Registers by {_actorIdentity}"
                : RejectReason.Basis("Standard Details Registers", _actorIdentity, reason);
            // N01 (audit 18 Dec): an approval here names the drawing it approves, through the same signer as Standard Details' Approve.
            var (signature, refusal) = await StandardDetailsSheetComposer.SignApprovalAsync(row.DetailNumber, toConfidence, row.IsSheet,
                _approvalOptions, _korRepo, TimeSpan.FromMinutes(5));
            if (refusal is not null)
            {
                MessageBox.Show(this, refusal, $"Standards Registers — {verb}", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var (ok, message) = await _promoter.PromoteAsync(row.DetailNumber, toConfidence, basis, _actorIdentity, signature);
            if (!ok)
            {
                MessageBox.Show(this, message, $"Standards Registers — {verb}", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            await LoadDetailsAsync(DetailSearchBox.Text?.Trim() ?? string.Empty);
            await LoadReviewHistoryAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, $"Standards Registers — {verb}", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private sealed class DetailRegisterDisplayRow
    {
        public string DetailNumber { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Discipline { get; init; } = string.Empty;
        public string Confidence { get; init; } = string.Empty;
        public bool IsSheet { get; init; }
        public string PlaceableText { get; init; } = "No";
        public string DivergesText { get; init; } = "No";
        public string LinkedDocument { get; init; } = string.Empty;
        public string DocStatus { get; init; } = string.Empty;
    }

    private sealed class ComponentRegisterDisplayRow
    {
        public string Palette { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
        public string FamilyName { get; init; } = string.Empty;
        public string TypeName { get; init; } = string.Empty;
        public string Origin { get; init; } = string.Empty;
        public string RetiredText { get; init; } = "No";
        public int InstanceCount { get; init; }
        public int UsedInDetails { get; init; }
    }
}
