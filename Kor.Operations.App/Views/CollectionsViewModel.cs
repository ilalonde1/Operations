#nullable enable
using System;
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

internal sealed class CollectionsViewModel : ObservableObject
{
    private readonly CollectionsClient _client;
    private readonly IDeltekLookupService _lookup;
    private CancellationTokenSource? _searchCts;
    private string _header = "Collections — All Cases";
    private string _lastUpdated = "";
    private bool _isBusy;
    private bool _activeOnly;
    private string? _errorMessage;
    private string _clientSearchText = "";
    private DeltekClientCandidate? _selectedClientCandidate;
    private bool _isClientSearchPopupOpen;

    public CollectionsViewModel(CollectionsClient client, IDeltekLookupService lookup)
    {
        _client = client;
        _lookup = lookup;
        RefreshCommand = new AsyncRelayCommand(_ => RefreshAsync());
    }

    public ObservableCollection<CollectionsCaseDto> Cases { get; } = new();

    public bool ActiveOnly
    {
        get => _activeOnly;
        set
        {
            if (SetField(ref _activeOnly, value))
            {
                _ = RefreshAsync();
            }
        }
    }

    public string Header
    {
        get => _header;
        private set => SetField(ref _header, value);
    }

    public string LastUpdated
    {
        get => _lastUpdated;
        private set => SetField(ref _lastUpdated, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetField(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(BusyVisibility));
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
            }
        }
    }

    public Visibility ErrorVisibility => string.IsNullOrWhiteSpace(ErrorMessage) ? Visibility.Collapsed : Visibility.Visible;

    public ICommand RefreshCommand { get; }

    public ObservableCollection<DeltekClientCandidate> ClientSearchResults { get; } = new();

    public string ClientSearchText
    {
        get => _clientSearchText;
        set
        {
            if (SetField(ref _clientSearchText, value))
            {
                // D52 (Codex 20 Dec): typing something else drops the earlier pick, so New Case cannot open the
                // previous client while the new search is still running.
                if (_selectedClientCandidate is not null
                    && !string.Equals(_selectedClientCandidate.Name, value, StringComparison.Ordinal))
                {
                    _selectedClientCandidate = null;
                    OnPropertyChanged(nameof(SelectedClientCandidate));
                    OnPropertyChanged(nameof(CanCreateCase));
                }

                _ = SearchClientsAsync(value);
            }
        }
    }

    public DeltekClientCandidate? SelectedClientCandidate
    {
        get => _selectedClientCandidate;
        set
        {
            if (SetField(ref _selectedClientCandidate, value))
            {
                OnPropertyChanged(nameof(CanCreateCase));
                if (value is not null)
                {
                    // Show the picked name in the textbox without re-triggering a search
                    // (silent backing-field assign + manual notify).
                    _searchCts?.Cancel();
                    _clientSearchText = value.Name;
                    OnPropertyChanged(nameof(ClientSearchText));
                    IsClientSearchPopupOpen = false;
                }
            }
        }
    }

    public bool CanCreateCase => _selectedClientCandidate is not null;

    public bool IsClientSearchPopupOpen
    {
        get => _isClientSearchPopupOpen;
        set => SetField(ref _isClientSearchPopupOpen, value);
    }

    internal void ClearClientSearch()
    {
        _searchCts?.Cancel();
        ClientSearchResults.Clear();
        _selectedClientCandidate = null;
        OnPropertyChanged(nameof(SelectedClientCandidate));
        OnPropertyChanged(nameof(CanCreateCase));
        _clientSearchText = "";
        OnPropertyChanged(nameof(ClientSearchText));
        IsClientSearchPopupOpen = false;
    }

    private async Task SearchClientsAsync(string query)
    {
        _searchCts?.Cancel();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        if (string.IsNullOrWhiteSpace(query) || query.Length < 2)
        {
            ClientSearchResults.Clear();
            IsClientSearchPopupOpen = false;
            return;
        }

        try
        {
            // Light debounce so we don't query Deltek on every keystroke.
            await Task.Delay(180, ct).ConfigureAwait(true);
            // Substring search filtered to clients with actual open AR — no point
            // listing clients who owe nothing.
            var results = await _lookup.SearchClientsAsync(query, 20, ct, requireOpenAr: true).ConfigureAwait(true);
            if (ct.IsCancellationRequested) return;

            ClientSearchResults.Clear();
            foreach (var r in results)
            {
                ClientSearchResults.Add(r);
            }
            IsClientSearchPopupOpen = ClientSearchResults.Count > 0;
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer keystroke — ignore.
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Client search failed: {ex.Message}";
        }
    }

    private int _loadVersion;
    private bool? _shownActiveOnly;   // the filter of the list on screen; null before the first load

    /// <summary>
    /// D51 (Codex 20 Dec): every request runs, and only the newest one is shown, with the header of the filter it
    /// was asked with. It used to drop a request made while another was loading, so ticking Active only during an
    /// all-cases load showed the old rows under the new header.
    /// D46: a failed read keeps the last list on screen and says it is out of date; it used to clear to "0 cases".
    /// </summary>
    private async Task RefreshAsync(CancellationToken ct = default)
    {
        var version = ++_loadVersion;
        var activeOnly = ActiveOnly;
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            if (!_client.IsConfigured)
            {
                ErrorMessage = "MCP server is not configured. Set McpServer.ServiceUrl/Username/Password in App.config.";
                return;
            }

            var rows = activeOnly
                ? await _client.GetActiveAsync(ct).ConfigureAwait(true)
                : await _client.GetAllAsync(ct).ConfigureAwait(true);
            if (version != _loadVersion) return;

            _shownActiveOnly = activeOnly;
            Cases.Clear();
            foreach (var row in rows.OrderByDescending(r => r.openedAt))
            {
                Cases.Add(row);
            }

            Header = activeOnly ? $"Collections  Active ({Cases.Count})" : $"Collections  All ({Cases.Count})";
            LastUpdated = $"Loaded {DateTime.Now:yyyy-MM-dd HH:mm}";
        }
        catch (Exception ex)
        {
            if (version != _loadVersion) return;
            ErrorMessage = Cases.Count > 0
                ? $"{ex.Message} The list below is from the last successful load ({LastUpdated})."
                : ex.Message;
            if (_shownActiveOnly is bool shown && shown != _activeOnly)
            {
                // The tick goes back to the list on screen, without asking for it again.
                _activeOnly = shown;
                OnPropertyChanged(nameof(ActiveOnly));
            }
        }
        finally
        {
            if (version == _loadVersion) IsBusy = false;
        }
    }
}
