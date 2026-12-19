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

    internal RegistersWindow(
        KorStandardsReadRepository korRepo,
        StandardDetailsRepository txRepo,
        KorStandardsPromoterRepository? promoter,
        bool canApproveReject,
        string actorIdentity,
        StandardDetailsMasterPublishOptions? approvalOptions = null)
    {
        _approvalOptions = approvalOptions; // N01: where an Approve reads the drawing it approves; none set up = Approve refuses
        _korRepo = korRepo ?? throw new ArgumentNullException(nameof(korRepo));
        _txRepo = txRepo ?? throw new ArgumentNullException(nameof(txRepo));
        _promoter = promoter;
        _canApproveReject = canApproveReject;
        _actorIdentity = string.IsNullOrWhiteSpace(actorIdentity) ? "operations" : actorIdentity;
        AskRejectReason = what => RejectReason.Ask(this, what);
        InitializeComponent();

        var canAct = _canApproveReject && _promoter != null;
        SubtitleText.Text = Subtitle(canAct);
        ApproveButton.Visibility = canAct ? Visibility.Visible : Visibility.Collapsed;
        RejectButton.Visibility = canAct ? Visibility.Visible : Visibility.Collapsed;
        ApprovalHint.Text = canAct
            ? "Select a detail, then Approve (sets human-confirmed) or Reject."
            : "Read-only — approve/reject needs the Approver, Publisher, or Admin role.";
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        await LoadDetailsAsync(string.Empty);
        await LoadComponentsAsync(string.Empty);
        await LoadReviewHistoryAsync();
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
                : "Latest 1,000 catalogue changes. Individual approval history is not available in this view; current confidence is shown in the Details Register.";
        }
        catch (Exception ex)
        {
            ReviewHistoryGrid.ItemsSource = null;
            ReviewHistoryHint.Text = "Catalogue history unavailable: " + ex.Message;
        }
    }

    /// <summary>The line under the title. It said "Read-only view" above Approve and Reject (walk 9 Dec, row 9677); it says
    /// read-only only when the buttons are not there.</summary>
    internal static string Subtitle(bool canApproveReject) => canApproveReject
        ? "Both registers the engineer governs: the KOR-D details and the canonical components. You can approve or reject a detail here; nothing else is edited."
        : "Read-only view of both registers the engineer governs: the KOR-D details and the canonical components.";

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
    }

    private sealed class HistoryTimeConverter : System.Windows.Data.IValueConverter
    {
        internal static readonly HistoryTimeConverter Instance = new();
        public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => HistoryTime(value);
        public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => System.Windows.Data.Binding.DoNothing;
    }

    private async void DetailSearch_Click(object sender, RoutedEventArgs e) => await LoadDetailsAsync(DetailSearchBox.Text?.Trim() ?? string.Empty);
    private async void ComponentSearch_Click(object sender, RoutedEventArgs e) => await LoadComponentsAsync(ComponentSearchBox.Text?.Trim() ?? string.Empty);

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await LoadDetailsAsync(DetailSearchBox.Text?.Trim() ?? string.Empty);
        await LoadComponentsAsync(ComponentSearchBox.Text?.Trim() ?? string.Empty);
        await LoadReviewHistoryAsync();
    }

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
