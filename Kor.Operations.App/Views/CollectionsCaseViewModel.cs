#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Kor.Operations.App;
using Kor.Operations.App.Crm;
using Kor.Operations.Core;
using Kor.Operations.Services;

namespace Kor.Operations.App.Views;

internal sealed class CollectionsCaseViewModel : ObservableObject
{
    private readonly CollectionsClient _client;
    private readonly IDeltekLookupService _lookup;
    private string _clientId = "";
    private string _clientName = "";
    private long? _caseId;
    private string _windowTitle = "Collections Case";
    private string _status = "Open";
    private decimal? _legalAmount;
    private string? _notes;
    private DateTime? _lienExpiryDate;
    private bool _isBusy;
    private string? _errorMessage;

    public CollectionsCaseViewModel(CollectionsClient client, IDeltekLookupService lookup)
    {
        _client = client;
        _lookup = lookup;
        SelectAllCommand = new AsyncRelayCommand(_ =>
        {
            foreach (var row in Invoices)
            {
                if (row.IsEnabled)
                {
                    row.IsChecked = true;
                }
            }

            return Task.CompletedTask;
        });
        SelectNoneCommand = new AsyncRelayCommand(_ =>
        {
            // Only rows the user can tick: a paid invoice of this case stays on it (second review 21 Dec, R1).
            foreach (var row in Invoices)
            {
                if (row.IsEnabled)
                {
                    row.IsChecked = false;
                }
            }

            return Task.CompletedTask;
        });
        // SaveCommand takes an optional target-status string as CommandParameter.
        // null  = save with current status (e.g. the plain "Save" button keeps Open on a new case).
        // "Lien" / "Foreclosure" / "WriteOff" / "Resolved" = set status to that value, then save.
        // D46 (Codex 20 Dec): nothing is saved from a list that failed to load. D48: Resolve needs no ticked
        // invoice (a fully paid case keeps its invoices as "no longer open" and can be resolved).
        // D54: Cancel is off while a save is running, so the window cannot close on a write still in flight.
        SaveCommand = new AsyncRelayCommand(p => SaveAsync(p as string), _ => !IsBusy && !_loadFailed && HasSelection);
        ResolveCommand = new AsyncRelayCommand(_ => SaveAsync("Resolved"), _ => !IsBusy && !_loadFailed && IsEditMode && !string.Equals(_status, "Resolved", StringComparison.OrdinalIgnoreCase));
        Invoices.CollectionChanged += OnInvoicesCollectionChanged;
        CancelCommand = new AsyncRelayCommand(_ =>
        {
            RaiseClose(false);
            return Task.CompletedTask;
        }, _ => !IsBusy);
    }

    public event EventHandler<bool>? RequestClose;

    public ObservableCollection<InvoicePickerRow> Invoices { get; } = new();


    public string ClientID
    {
        get => _clientId;
        private set => SetField(ref _clientId, value);
    }

    public string ClientName
    {
        get => _clientName;
        private set
        {
            if (SetField(ref _clientName, value))
            {
                OnPropertyChanged(nameof(ClientDisplay));
                OnPropertyChanged(nameof(WindowTitle));
            }
        }
    }

    private bool _nameLookupDone;

    /// <summary>The client's name; "(loading…)" only while the lookup is in flight, then the client ID when it found no name.</summary>
    public string ClientDisplay => !string.IsNullOrWhiteSpace(_clientName) ? _clientName
        : _nameLookupDone ? $"{_clientId} (name not found)" : "(loading…)";

    public string WindowTitle
    {
        get => _windowTitle;
        private set => SetField(ref _windowTitle, value);
    }

    public bool IsEditMode => _caseId.HasValue;

    public string Status
    {
        get => _status;
        set
        {
            if (SetField(ref _status, value))
            {
                OnPropertyChanged(nameof(ResolveButtonVisibility));
                OnPropertyChanged(nameof(LienExpiryVisibility));
            }
        }
    }

    public decimal? LegalAmount
    {
        get => _legalAmount;
        set => SetField(ref _legalAmount, value);
    }

    public string? Notes
    {
        get => _notes;
        set => SetField(ref _notes, value);
    }

    public DateTime? LienExpiryDate
    {
        get => _lienExpiryDate;
        set => SetField(ref _lienExpiryDate, value);
    }

    /// <summary>
    /// Lien expiry date is only relevant for a lien — shown when the case is a Lien, or when Mark Lien was pressed
    /// without a date (D53: the date is asked for BEFORE the status changes, not after).
    /// </summary>
    public Visibility LienExpiryVisibility =>
        string.Equals(_status, "Lien", StringComparison.OrdinalIgnoreCase)
        || string.Equals(_pendingStatus, "Lien", StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible : Visibility.Collapsed;

    private string? _pendingStatus;
    private bool _loadFailed;

    /// <summary>D54: set by the window; true while a typed field (the legal amount) holds text that is not a number.</summary>
    internal Func<bool>? HasInputErrors { get; set; }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetField(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(BusyVisibility));
                OnPropertyChanged(nameof(EmptyPickerVisibility));
            }
        }
    }

    public Visibility BusyVisibility => IsBusy ? Visibility.Visible : Visibility.Collapsed;

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetField(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(ErrorVisibility));
                OnPropertyChanged(nameof(EmptyPickerVisibility));
            }
        }
    }

    public Visibility ErrorVisibility => string.IsNullOrWhiteSpace(ErrorMessage) ? Visibility.Collapsed : Visibility.Visible;

    public Visibility EmptyPickerVisibility =>
        !IsBusy && Invoices.Count == 0 && string.IsNullOrWhiteSpace(ErrorMessage)
            ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ResolveButtonVisibility =>
        IsEditMode && !string.Equals(_status, "Resolved", StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible : Visibility.Collapsed;

    public ICommand SelectAllCommand { get; }

    public ICommand SelectNoneCommand { get; }

    public ICommand SaveCommand { get; }

    public ICommand ResolveCommand { get; }

    public ICommand CancelCommand { get; }

    public int SelectedCount => CollectionsInvoicePicker.ToSave(Invoices).Count;
    public bool HasSelection => SelectedCount > 0;

    /// <summary>D50: one total per currency (CAD and USD were added into one "$" figure).</summary>
    public string SelectionSummary => CollectionsInvoicePicker.Summary(Invoices);

    private void OnInvoicesCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (InvoicePickerRow r in e.OldItems) r.PropertyChanged -= OnRowChanged;
        }
        if (e.NewItems is not null)
        {
            foreach (InvoicePickerRow r in e.NewItems) r.PropertyChanged += OnRowChanged;
        }
        NotifySelectionChanged();
    }

    private void OnRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InvoicePickerRow.IsChecked))
        {
            NotifySelectionChanged();
        }
    }

    private void NotifySelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectionSummary));
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    internal void Initialize(string clientId, string? clientName, long? caseId)
    {
        _clientId = clientId;
        _caseId = caseId;
        ClientID = clientId;
        ClientName = clientName ?? "";
        UpdateWindowTitle();
        OnPropertyChanged(nameof(IsEditMode));
        OnPropertyChanged(nameof(ResolveButtonVisibility));
    }

    private void UpdateWindowTitle()
    {
        var who = ClientDisplay;
        WindowTitle = _caseId.HasValue
            ? $"Collections Case — {who} (#{_caseId})"
            : $"Collections Case — {who} (new)";
    }

    internal async Task LoadAsync(CancellationToken ct = default)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        _loadFailed = false;
        try
        {
            // If we don't already have a friendly name (e.g. the case window was opened
            // by double-clicking a row in the read-only list — which only carries ClientID),
            // resolve it via the Deltek client master so the title and field show the name.
            if (string.IsNullOrWhiteSpace(_clientName) && !string.IsNullOrWhiteSpace(_clientId))
            {
                try
                {
                    var resolved = await _lookup.FindClientByIdAsync(_clientId, ct).ConfigureAwait(true);
                    if (resolved is not null)
                    {
                        ClientName = resolved.Name;
                    }
                }
                catch
                {
                    // Name resolution is cosmetic — fall through to ID-only display.
                }

                _nameLookupDone = true;
                OnPropertyChanged(nameof(ClientDisplay));
                UpdateWindowTitle();
            }

            IReadOnlyList<CollectionsCaseInvoiceDto> onThisCase = Array.Empty<CollectionsCaseInvoiceDto>();
            if (_caseId.HasValue)
            {
                var detail = await _client.GetDetailAsync(_caseId.Value, ct).ConfigureAwait(true);
                if (detail is null)
                {
                    _loadFailed = true;
                    ErrorMessage = $"Case #{_caseId} not found.";
                    return;
                }

                _status = detail.header.status;
                OnPropertyChanged(nameof(Status));
                OnPropertyChanged(nameof(ResolveButtonVisibility));
                OnPropertyChanged(nameof(LienExpiryVisibility));
                LegalAmount = detail.header.legalAmount;
                Notes = detail.header.notes;
                LienExpiryDate = detail.header.lienExpiryDate;
                onThisCase = detail.invoices;
            }

            var ar = await _client.GetArByClientAsync(_clientId, ct).ConfigureAwait(true);

            Invoices.Clear();
            foreach (var row in CollectionsInvoicePicker.Build(ar, onThisCase, _caseId))
            {
                Invoices.Add(row);
            }
        }
        catch (Exception ex)
        {
            // D46: a list that did not load is not a list to save from.
            _loadFailed = true;
            ErrorMessage = $"{ex.Message} Nothing can be saved until the case loads; close and open it again.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SaveAsync(string? targetStatus = null)
    {
        if (IsBusy)
        {
            return;
        }

        // Confirm destructive / operationally-significant transitions before
        // persisting. Plain "Save" with no targetStatus skips this guard
        // because it doesn't change status — only the targeted-status buttons
        // (Mark Lien / Mark Foreclosure / Write Off / Resolve) trigger it.
        if (_loadFailed)
        {
            return;
        }

        // D54 (Codex 20 Dec): a legal amount that is not a number blocks the save; it used to save the last good value.
        if (HasInputErrors?.Invoke() == true)
        {
            ErrorMessage = "The legal amount is not a number. Correct it, or clear it, before saving.";
            return;
        }

        // D53: the new status is worked out, confirmed and validated FIRST, and only shown once the server has it.
        // It used to change on screen before the lien date was asked for, and stay changed when the save failed.
        var newStatus = string.IsNullOrWhiteSpace(targetStatus) ? _status : targetStatus;
        var isLien = string.Equals(newStatus, "Lien", StringComparison.OrdinalIgnoreCase);

        // Validation: when persisting under Status=Lien, an expiry date is
        // required. BC builders' liens lapse one year after filing unless
        // extended; saving a Lien with no expiry date defeats the
        // LienExpiryRule alert that's supposed to flag the deadline.
        if (isLien && !_lienExpiryDate.HasValue)
        {
            _pendingStatus = "Lien";
            OnPropertyChanged(nameof(LienExpiryVisibility));
            MessageBox.Show(
                "Set the lien expiry date (now shown below), then press Mark Lien again — it's how the alert system warns you before the lien lapses.",
                "Collections — Lien expiry date required",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        if (!string.IsNullOrWhiteSpace(targetStatus) &&
            !ConfirmStatusTransition(targetStatus))
        {
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        var saved = false;
        try
        {
            var picked = CollectionsInvoicePicker.ToSave(Invoices, keepAllMembers: string.Equals(targetStatus, "Resolved", StringComparison.OrdinalIgnoreCase));

            // Only persist LienExpiryDate when status is actually Lien — clears stale dates if you escalate to Foreclosure or back.
            var lienExpiry = isLien ? _lienExpiryDate : null;

            if (_caseId.HasValue)
            {
                var req = new UpdateCollectionsCaseRequestDto(newStatus, _legalAmount, _notes, picked, lienExpiry);
                await _client.UpdateCaseAsync(_caseId.Value, req, CancellationToken.None).ConfigureAwait(true);
            }
            else
            {
                var req = new OpenCollectionsCaseRequestDto(_clientId, newStatus, _legalAmount, _notes, picked, lienExpiry);
                _caseId = await _client.OpenCaseAsync(req, CancellationToken.None).ConfigureAwait(true);
            }

            _pendingStatus = null;
            Status = newStatus;
            saved = true;
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or OperationCanceledException)
        {
            Serilog.Log.Warning(ex, "Collections case save got no answer; its outcome is unknown.");
            // Second review 21 Dec (D53): the request went out and no answer came back, so the server may have saved it.
            ErrorMessage = "The save could not be confirmed: the server did not answer. Close this case and open it again to see what was saved before changing anything else.";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Not saved: {ex.Message} The case still reads {_status}.";
        }
        finally
        {
            IsBusy = false;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }

        // Closed only after IsBusy is off: the window refuses to close while a save is running (D54).
        if (saved)
        {
            RaiseClose(true);
        }
    }

    private void RaiseClose(bool success) => RequestClose?.Invoke(this, success);

    /// <summary>
    /// Operationally-significant status transitions get a confirmation prompt.
    /// Plain Save (no target status) is unguarded — it doesn't change state.
    /// Returns true to proceed, false to cancel the save.
    /// </summary>
    private bool ConfirmStatusTransition(string targetStatus)
    {
        var label = string.IsNullOrWhiteSpace(_clientName) ? _clientId : _clientName;
        string message;
        MessageBoxImage icon;
        switch (targetStatus.ToUpperInvariant())
        {
            case "LIEN":
                message =
                    $"Mark this case as Lien for {label}?\n\n" +
                    "Status will move to Lien and the case will be excluded from regular AR aging. " +
                    "Make sure the lien has actually been filed before confirming.";
                icon = MessageBoxImage.Warning;
                break;

            case "FORECLOSURE":
                message =
                    $"Mark this case as Foreclosure for {label}?\n\n" +
                    "Foreclosure proceedings should be underway with legal counsel. " +
                    "The case will stay excluded from regular AR aging until Resolved.";
                icon = MessageBoxImage.Warning;
                break;

            case "WRITEOFF":
                message =
                    $"Write off this case for {label}?\n\n" +
                    "WriteOff marks the AR as uncollectable and locks the invoices to this case so they don't reappear in AR aging. " +
                    "This is hard to undo cleanly — only confirm if accounting has signed off on writing the balance off.";
                icon = MessageBoxImage.Stop;
                break;

            case "RESOLVED":
                message =
                    $"Mark this case as Resolved for {label}?\n\n" +
                    "Use this when the case is paid, settled, or otherwise closed. " +
                    "Any remaining unpaid invoices return to the regular AR aging stream.";
                icon = MessageBoxImage.Question;
                break;

            default:
                return true;
        }

        var result = MessageBox.Show(
            message,
            $"Collections — Confirm {targetStatus}",
            MessageBoxButton.OKCancel,
            icon,
            MessageBoxResult.Cancel);
        return result == MessageBoxResult.OK;
    }
}
