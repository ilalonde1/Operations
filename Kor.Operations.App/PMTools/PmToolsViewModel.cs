#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using Kor.Operations.Core;
using Kor.Operations.Financials;

namespace Kor.Operations.PMTools
{
    // Round 38a: stays internal (its property types include internal helpers
    // like BulkObservableCollection&lt;T&gt;, PmProjectRow, PmGroupViewModel —
    // promoting the VM would cascade through all of them). The PM Tools window
    // ctors take this type via internal-modifier ctors so DI in the same
    // assembly resolves cleanly without leaking these internals.
    /// <summary>A window taking part in every <see cref="PmToolsViewModel.ReloadAsync"/> (C01/N2).</summary>
    internal interface IPmToolsReloadParticipant
    {
        /// <summary>The rows are in (new or kept); put the window's state on them before the groups are built.</summary>
        void OnRowsLoaded();

        /// <summary>After the groups are built, once per completed reload (the deadline read).</summary>
        Task AfterGroupsBuiltAsync(CancellationToken ct);
    }

    internal sealed class PmToolsViewModel : ObservableObject, Kor.Operations.Services.IAiContextProvider
    {
        private readonly FinancialsService _svc;
        private bool _isLoading;
        private bool _isExporting;
        private string _errorMessage = "";
        private string _myProjectsWarning = "";
        private DateTimeOffset? _lastRefreshed;
        private string _selectedPhase = "All";
        private bool _showMyProjectsOnly;
        private bool _showWatchlistOnly = true;
        private string _selectedConstructionType = "All";
        private string _currentUserName = "";
        private string _projectSearchText = "";
        private string _selectedUtilizationPm = "All";
        private string _selectedUtilizationRisk = "All";
        private string _utilizationSearchText = "";
        private int _capacityRiskViewIndex;
        private int _pmGroupSortMode = 4;
        private bool _groupByDraftingManager;
        private bool _groupByDrafter;
        private double _engRate = 474;
        private double _draftRate = 655;
        private double _targetBilling = 185;
        private static readonly TimeSpan StalenessThreshold = TimeSpan.FromMinutes(90);

        // Debounce timers — lazily initialised on first use (must be on UI thread)
        private DispatcherTimer? _projectSearchDebounce;
        private DispatcherTimer? _utilizationSearchDebounce;

        public int TotalProjects { get; private set; }
        public int AtRiskOrCriticalCount { get; private set; }
        public double TotalEngHoursRemaining { get; private set; }
        public double TotalDraftHoursRemaining { get; private set; }
        /// <summary>Round 3 (C5, Q4), the one rule HoursLeftOver: the two Remaining figures are the hours LEFT on the jobs under their budget; the hours
        /// over, on the jobs past it, are these two; a job with no budget is in neither and is counted in the notes.</summary>
        public double TotalEngHoursOver { get; private set; }
        public double TotalDraftHoursOver { get; private set; }
        public string EngHoursLeftOverNote { get; private set; } = "";
        public string DraftHoursLeftOverNote { get; private set; } = "";
        public double TotalFeeRemaining { get; private set; }
        public int OverEngBudgetCount { get; private set; }
        public int OverDraftBudgetCount { get; private set; }
        public int PortfolioCriticalCount { get; private set; }
        public int PortfolioAtRiskCount { get; private set; }
        public int PortfolioWatchCount { get; private set; }
        public int PortfolioHighConfidenceCount { get; private set; }

        public double PortfolioCriticalPct { get; private set; }
        public double PortfolioAtRiskPct { get; private set; }
        public double PortfolioWatchPct { get; private set; }
        public double PortfolioHighConfidencePct { get; private set; }
        public double PortfolioRiskExposureFee { get; private set; }
        /// <summary>"2 with no budget (not rated)"; empty when none.</summary>
        public string PortfolioNoBudgetNote { get; private set; } = "";
        /// <summary>The method the budgets on screen were built with, in the Overview's words (it was a fixed "Peer Median",
        /// though Target Rate is the default). Empty before a load.</summary>
        public string BudgetMethodLabel { get; private set; } = "";
        public string BudgetMethodTooltip { get; private set; } = "";

        // BulkObservableCollection fires one Reset notification on ReplaceAll instead of N Add events
        public BulkObservableCollection<PmProjectRow>      ProjectRows       { get; } = new();
        public BulkObservableCollection<PmGroupViewModel>  PmGroups          { get; } = new();
        public BulkObservableCollection<UtilizationRow>    UtilizationRows   { get; } = new();
        public BulkObservableCollection<DraftUtilizationRow> DraftUtilizationRows { get; } = new();
        public ObservableCollection<string> UtilizationPmOptions { get; } = new();
        public ObservableCollection<string> UtilizationRiskOptions { get; } = new() { "All", "Over budget", "At risk", "Healthy", "No budget" };

        public ICollectionView ProjectView { get; }
        public ICollectionView UtilizationView { get; }
        public ICollectionView DraftUtilizationView { get; }

        public string ErrorMessage
        {
            get => _errorMessage;
            private set
            {
                _errorMessage = value ?? "";
                OnPropertyChanged();
                OnPropertyChanged(nameof(ErrorVisibility));
            }
        }

        public Visibility ErrorVisibility => string.IsNullOrWhiteSpace(ErrorMessage) ? Visibility.Collapsed : Visibility.Visible;
        public string MyProjectsWarning
        {
            get => _myProjectsWarning;
            private set { _myProjectsWarning = value ?? ""; OnPropertyChanged(); OnPropertyChanged(nameof(MyProjectsWarningVisibility)); }
        }
        public Visibility MyProjectsWarningVisibility => string.IsNullOrWhiteSpace(_myProjectsWarning) ? Visibility.Collapsed : Visibility.Visible;
        public bool HasData => ProjectRows.Count > 0;

        // Round 1, 21 and 23: the scope of the rows on screen (null before the first load that finished). While another
        // scope loads its figures are not shown under the new scope's button, and a failed switch goes back to it.
        private bool? _shownWatchlistOnly;
        internal bool HasLoaded => _shownWatchlistOnly is not null;
        internal bool IsSwitchingScope => _isLoading && _shownWatchlistOnly is bool shown && shown != _showWatchlistOnly;
        public Visibility FiguresVisibility => _shownWatchlistOnly is null || IsSwitchingScope ? Visibility.Collapsed : Visibility.Visible;
        /// <summary>What the windows say instead of figures; empty when the figures are shown.</summary>
        public string DataStateMessage =>
            _isLoading && FiguresVisibility != Visibility.Visible ? (_showWatchlistOnly ? "Loading the hot-list projects from Deltek..." : "Loading all active projects from Deltek...")
            : _shownWatchlistOnly is null ? (_errorMessage.Length == 0 ? "Not loaded yet." : "Not loaded: see the message above, then Refresh.")
            : "";
        public Visibility DataStateVisibility => DataStateMessage.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        /// <summary>Round 1, 18: which jobs the figures cover, said in both windows and in every export.</summary>
        public string ScopeText => PmToolsExportService.ScopeLine(_shownWatchlistOnly, ProjectRows.Count);
        public string ProjectCountLabel => _shownWatchlistOnly == true ? "Hot-List Projects" : "Active Projects";
        /// <summary>The line under the title of the PM Tools workbooks: the scope and the currency.</summary>
        internal string ExportBasis => PmToolsExportService.Basis(_shownWatchlistOnly, ProjectRows.Count, UsdToCadRate, fxNote: FxNote);
        /// <summary>B3 (row 10464): the line for a workbook of a filtered list: the filter, the jobs listed and the jobs in scope.</summary>
        internal string ExportBasisFor(int listed, string filter) => PmToolsExportService.Basis(_shownWatchlistOnly, ProjectRows.Count, UsdToCadRate, listed, filter, FxNote);
        /// <summary>Row 10572: the snapshot's rate in words (year, rate, and for a provisional one the days and the last date); "" before a load.</summary>
        internal string FxNote { get; private set; } = "";
        internal string UtilizationFilterWords => PmToolsExportService.FilterWords(("PM", _selectedUtilizationPm), ("risk", _selectedUtilizationRisk), ("search", _utilizationSearchText));
        internal string GroupsFilterWords => PmToolsExportService.FilterWords(("phase", _selectedPhase), ("construction type", _selectedConstructionType),
            ("my projects only, PM", _showMyProjectsOnly && !string.IsNullOrEmpty(_currentUserName) ? _currentUserName : null), ("search", _projectSearchText));
        /// <summary>The PM Groups and meeting workbooks: the jobs in the groups shown (a job under two drafters counts once).</summary>
        internal string GroupsExportBasis => ExportBasisFor(PmGroups.SelectMany(g => g.Projects).Select(p => p.Wbs1).Distinct(StringComparer.OrdinalIgnoreCase).Count(), GroupsFilterWords);

        private void NotifyDataState()
        {
            OnPropertyChanged(nameof(FiguresVisibility));
            OnPropertyChanged(nameof(DataStateMessage));
            OnPropertyChanged(nameof(DataStateVisibility));
            OnPropertyChanged(nameof(ScopeText));
            OnPropertyChanged(nameof(ProjectCountLabel));
        }

        public bool CanRefresh => !_isLoading;
        public bool CanExportUtilization =>
            !_isLoading &&
            !_isExporting &&
            (IsEngineeringCapacitySelected ? UtilizationRows.Count > 0 : DraftUtilizationRows.Count > 0);
        public bool CanExportPmGroups => !_isLoading && !_isExporting && PmGroups.Count > 0;

        public string LastRefreshedDisplay =>
            _lastRefreshed.HasValue ? _lastRefreshed.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss") : "Not yet";

        public bool IsDataStale =>
            _lastRefreshed.HasValue &&
            (DateTimeOffset.Now - _lastRefreshed.Value) > StalenessThreshold;

        public string StalenessWarning =>
            IsDataStale
                ? $"Data is {(int)(DateTimeOffset.Now - _lastRefreshed!.Value).TotalHours}h old — consider refreshing"
                : "";

        public string StatusHint => _isLoading ? "Loading..." : "";

        public string SelectedPhase
        {
            get => _selectedPhase;
            set
            {
                _selectedPhase = value ?? "All";
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsPhaseAll));
                OnPropertyChanged(nameof(IsPhaseSD));
                OnPropertyChanged(nameof(IsPhasDD));
                OnPropertyChanged(nameof(IsPhaseCD));
                OnPropertyChanged(nameof(IsPhaseCA));
                ProjectView.Refresh();
                BuildPmGroups();
            }
        }

        public bool ShowMyProjectsOnly
        {
            get => _showMyProjectsOnly;
            set
            {
                _showMyProjectsOnly = value;
                OnPropertyChanged();
                ProjectView.Refresh();
                BuildPmGroups();
                UpdateMyProjectsWarning();
            }
        }

        public bool ShowWatchlistOnly
        {
            get => _showWatchlistOnly;
            set { if (SetField(ref _showWatchlistOnly, value)) { OnPropertyChanged(nameof(IsWatchlistOnly)); OnPropertyChanged(nameof(IsAllActive)); } }
        }

        public bool IsWatchlistOnly => _showWatchlistOnly;
        public bool IsAllActive => !_showWatchlistOnly;

        public ObservableCollection<string> ConstructionTypeOptions { get; } = new() { "All" };

        public string SelectedConstructionType
        {
            get => _selectedConstructionType;
            set
            {
                _selectedConstructionType = value ?? "All";
                OnPropertyChanged();
                ProjectView?.Refresh();
                BuildPmGroups();
            }
        }

        public string CurrentUserName
        {
            get => _currentUserName;
            set
            {
                _currentUserName = value ?? "";
                OnPropertyChanged();
                if (_showMyProjectsOnly)
                {
                    ProjectView.Refresh();
                    BuildPmGroups();
                }
                UpdateMyProjectsWarning();
            }
        }

        public string ProjectSearchText
        {
            get => _projectSearchText;
            set
            {
                _projectSearchText = value ?? "";
                OnPropertyChanged();
                // Debounce: wait 300 ms of no further typing before re-filtering
                if (_projectSearchDebounce == null)
                {
                    _projectSearchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                    _projectSearchDebounce.Tick += (_, _) =>
                    {
                        _projectSearchDebounce.Stop();
                        ProjectView.Refresh();
                        BuildPmGroups();
                    };
                }
                _projectSearchDebounce.Stop();
                _projectSearchDebounce.Start();
            }
        }

        /// <summary>The loaded snapshot's rate, for a figure still in its job's own currency (the capacity export).</summary>
        internal double UsdToCadRate { get; private set; } = FxRates.UnloadedRate;

        public string SelectedUtilizationPm
        {
            get => _selectedUtilizationPm;
            set
            {
                _selectedUtilizationPm = value ?? "All";
                OnPropertyChanged();
                UtilizationView.Refresh();
                DraftUtilizationView.Refresh();
            }
        }

        public string SelectedUtilizationRisk
        {
            get => _selectedUtilizationRisk;
            set
            {
                _selectedUtilizationRisk = value ?? "All";
                OnPropertyChanged();
                UtilizationView.Refresh();
                DraftUtilizationView.Refresh();
            }
        }

        public string UtilizationSearchText
        {
            get => _utilizationSearchText;
            set
            {
                _utilizationSearchText = value ?? "";
                OnPropertyChanged();
                // Debounce: wait 300 ms of no further typing before re-filtering
                if (_utilizationSearchDebounce == null)
                {
                    _utilizationSearchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                    _utilizationSearchDebounce.Tick += (_, _) =>
                    {
                        _utilizationSearchDebounce.Stop();
                        UtilizationView.Refresh();
                        DraftUtilizationView.Refresh();
                    };
                }
                _utilizationSearchDebounce.Stop();
                _utilizationSearchDebounce.Start();
            }
        }

        public int CapacityRiskViewIndex
        {
            get => _capacityRiskViewIndex;
            set
            {
                var v = Math.Clamp(value, 0, 1);
                if (_capacityRiskViewIndex == v)
                    return;

                _capacityRiskViewIndex = v;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsEngineeringCapacitySelected));
                OnPropertyChanged(nameof(IsDraftingCapacitySelected));
                OnPropertyChanged(nameof(CapacityRiskTitle));
                OnPropertyChanged(nameof(CapacityRiskSubtitle));
                OnPropertyChanged(nameof(CanExportUtilization));
                OnPropertyChanged(nameof(CanExportPmGroups));
            }
        }

        public bool IsEngineeringCapacitySelected => CapacityRiskViewIndex == 0;
        public bool IsDraftingCapacitySelected => CapacityRiskViewIndex == 1;
        public string CapacityRiskTitle => IsEngineeringCapacitySelected ? "Engineering Capacity Risk" : "Drafting Capacity Risk";
        public string CapacityRiskSubtitle => IsEngineeringCapacitySelected
            ? "Highlights projects consuming engineering hours faster than planned. " + UtilizationRow.TwoSignalsNote("engineering")
            : "Highlights projects consuming drafting hours faster than planned. " + UtilizationRow.TwoSignalsNote("drafting");
        public int PmGroupSortMode
        {
            get => _pmGroupSortMode;
            set
            {
                var v = Math.Clamp(value, 0, 4);
                if (_pmGroupSortMode == v) return;
                _pmGroupSortMode = v;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsSortFee));
                OnPropertyChanged(nameof(IsSortUnbilled));
                OnPropertyChanged(nameof(IsSortName));
                OnPropertyChanged(nameof(IsSortAtRisk));
                OnPropertyChanged(nameof(IsSortPrioritisedUnbilled));
                BuildPmGroups();
            }
        }
        public bool IsSortFee => _pmGroupSortMode == 0;
        public bool IsSortUnbilled => _pmGroupSortMode == 3;
        public bool IsSortName => _pmGroupSortMode == 1;
        public bool IsSortAtRisk => _pmGroupSortMode == 2;
        /// <summary>Spec R10 / D4 (Jim 9 Nov 0:06:05): PMs ordered by the unbilled fee of their
        /// prioritised jobs. The default.</summary>
        public bool IsSortPrioritisedUnbilled => _pmGroupSortMode == 4;

        /// <summary>Spec R14 / D5 (Jim 9 Nov 0:03:28, asked for by JM and Griffin): the drafters'
        /// pass - the same lists grouped by drafting manager instead of PM.</summary>
        public bool GroupByDraftingManager
        {
            get => _groupByDraftingManager;
            set
            {
                if (_groupByDraftingManager == value) return;
                _groupByDraftingManager = value;
                if (value) _groupByDrafter = false;
                OnGroupingChanged();
            }
        }

        /// <summary>Ian 27 Nov: the drafters' pass by PERSON - each drafter who booked drafting hours to a
        /// job in the last <see cref="RecentDraftersDays"/> days, because the drafting manager is not always
        /// in Deltek. A job two drafters work on is listed under both.</summary>
        public bool GroupByDrafter
        {
            get => _groupByDrafter;
            set
            {
                if (_groupByDrafter == value) return;
                _groupByDrafter = value;
                if (value) _groupByDraftingManager = false;
                OnGroupingChanged();
            }
        }

        private void OnGroupingChanged()
        {
            OnPropertyChanged(nameof(GroupByDraftingManager));
            OnPropertyChanged(nameof(GroupByDrafter));
            OnPropertyChanged(nameof(IsGroupByPm));
            BuildPmGroups();
        }

        public bool IsGroupByPm => !_groupByDraftingManager && !_groupByDrafter;

        internal const int RecentDraftersDays = 28;
        internal const string NoRecentDrafterLabel = "(No drafting hours in 4 weeks)";

        /// <summary>Round 1, 19: the group every job is under while the drafting hours have not been read; a failed read
        /// must not say that nobody drafted.</summary>
        internal const string DraftersUnreadLabel = "(Drafting hours could not be read from Deltek)";

        /// <summary>Null = not read (never, or the last read failed).</summary>
        private IReadOnlyDictionary<string, IReadOnlyList<string>>? _recentDrafters;

        /// <summary>Install the WBS1 -> recent drafters map (read from Deltek timesheets) and regroup if shown.</summary>
        /// <param name="map">Null when the read failed: every job is then under <see cref="DraftersUnreadLabel"/>.</param>
        internal void SetRecentDrafters(IReadOnlyDictionary<string, IReadOnlyList<string>>? map)
        {
            _recentDrafters = map;
            if (_groupByDrafter) BuildPmGroups();
        }

        internal static IEnumerable<(string Key, PmProjectRow Row)> DrafterKeys(
            PmProjectRow r, IReadOnlyDictionary<string, IReadOnlyList<string>>? map)
            => map is null ? new[] { (DraftersUnreadLabel, r) }
                : map.TryGetValue(r.Wbs1, out var names) && names.Count > 0
                ? names.Select(n => (n, r))
                : new[] { (NoRecentDrafterLabel, r) };

        /// <summary>Re-sort the groups on demand (e.g. once meeting priorities are known after a
        /// load). Not called on every priority edit, so the list does not jump mid-meeting.</summary>
        internal void RebuildPmGroups() => BuildPmGroups();

        internal const string NoDraftingManagerLabel = "(No drafting manager)";

        /// <summary>The group for jobs with no PM in Deltek, in the grid and in the emailed report.</summary>
        internal const string NoPmLabel = "(No PM)";

        internal static string GroupKey(PmProjectRow r, bool byDraftingManager)
        {
            var key = ((byDraftingManager ? r.DraftingManager : r.Pm) ?? string.Empty).Trim();
            if (key.Length > 0) return key;
            return byDraftingManager ? NoDraftingManagerLabel : NoPmLabel;
        }

        /// <summary>Rows 2435 (Jim 27 Nov): the "nobody" groups - no PM, no drafting manager, no drafting
        /// hours in 4 weeks - are not people, so they go after every named group whatever the sort.</summary>
        internal static bool IsPlaceholderKey(string? key)
            => string.Equals(key, NoPmLabel, StringComparison.OrdinalIgnoreCase)
            || string.Equals(key, NoDraftingManagerLabel, StringComparison.OrdinalIgnoreCase)
            || string.Equals(key, NoRecentDrafterLabel, StringComparison.OrdinalIgnoreCase)
            || string.Equals(key, DraftersUnreadLabel, StringComparison.OrdinalIgnoreCase);

        internal static bool IsPrioritised(PmProjectRow r) => IsPrioritised(r.MeetingPriority);

        /// <summary>The one P1-P5 rule: 0 is "no priority" (a job can carry a note without one).
        /// The grid, the top list, the chips, the report and the Excel export all ask here.</summary>
        internal static bool IsPrioritised(int priority) => priority >= 1 && priority <= 5;

        /// <summary>The P1-P5 accent (row stripe, top-list chip, toolbar chips, report chip, Excel cell),
        /// from the one descriptor (PriorityPalette, D07); null for no priority.</summary>
        internal static string? PriorityColorHex(int priority) => Kor.Operations.App.PMTools.PriorityPalette.For(priority)?.AccentHex;

        public double EngRate { get => _engRate; set { if (SetField(ref _engRate, value)) OnPropertyChanged(nameof(CombinedRate)); } }
        public double DraftRate { get => _draftRate; set { if (SetField(ref _draftRate, value)) OnPropertyChanged(nameof(CombinedRate)); } }
        public double CombinedRate => (_engRate > 0 && _draftRate > 0) ? System.Math.Round(1.0 / (1.0 / _engRate + 1.0 / _draftRate), 0) : 0;
        public double TargetBilling { get => _targetBilling; set => SetField(ref _targetBilling, value); }

        public bool IsPhaseAll => SelectedPhase == "All";
        public bool IsPhaseSD => SelectedPhase == "SD";
        public bool IsPhasDD => SelectedPhase == "DD";
        public bool IsPhaseCD => SelectedPhase == "CD";
        public bool IsPhaseCA => SelectedPhase == "CA";

        public PmToolsViewModel(FinancialsService svc)
            : this(svc, null)
        {
        }

        /// <param name="loadSnapshot">Tests: stands in for FinancialsService.GetSnapshotAsync
        /// (forceRefresh, watchlistOnly, ct).</param>
        internal PmToolsViewModel(FinancialsService svc, Func<bool, bool, CancellationToken, Task<FinancialsSnapshot>>? loadSnapshot)
        {
            _svc = svc ?? throw new ArgumentNullException(nameof(svc));
            _loadSnapshot = loadSnapshot ?? ((force, watchlistOnly, ct) => _svc.GetSnapshotAsync(force, ct, watchlistOnly: watchlistOnly));
            // B1/B5 (row 10464): when the Financials window's Recalculate has settled the rates, the rows here are reread.
            _svc.RateOptions.BudgetRatesSettled += () => { if (HasData && RatesChanged) _ = ReloadAsync(forceRefresh: false); };
            ProjectView = CollectionViewSource.GetDefaultView(ProjectRows);
            ProjectView.Filter = ProjectFilter;

            UtilizationView = CollectionViewSource.GetDefaultView(UtilizationRows);
            UtilizationView.Filter = UtilizationFilter;

            DraftUtilizationView = CollectionViewSource.GetDefaultView(DraftUtilizationRows);
            DraftUtilizationView.Filter = DraftUtilizationFilter;

            // ProjectView: Critical/AtRisk first, then highest fee.
            // DeliveryConfidenceLevel enum: Critical=0, AtRisk=1, Watch=2, HighConfidence=3, NoBudget=4 — so Ascending puts Critical first.
            ProjectView.SortDescriptions.Add(new SortDescription(nameof(PmProjectRow.ConfidenceLevel), ListSortDirection.Ascending));
            ProjectView.SortDescriptions.Add(new SortDescription(nameof(PmProjectRow.Fee), ListSortDirection.Descending));

            // Utilization: worst burn-rate first
            UtilizationView.SortDescriptions.Add(new SortDescription(nameof(UtilizationRow.PercentEngUsed), ListSortDirection.Descending));
            DraftUtilizationView.SortDescriptions.Add(new SortDescription(nameof(DraftUtilizationRow.PercentDraftUsed), ListSortDirection.Descending));

            UtilizationPmOptions.Add("All");
        }

        internal void SetExporting(bool exporting)
        {
            _isExporting = exporting;
            OnPropertyChanged(nameof(CanExportUtilization));
            OnPropertyChanged(nameof(CanExportPmGroups));
        }

        private readonly Func<bool, bool, CancellationToken, Task<FinancialsSnapshot>> _loadSnapshot;
        private readonly LatestWinsRunner _reloads = new();
        private readonly List<IPmToolsReloadParticipant> _reloadParticipants = new();
        private bool _forceOwed;
        // B1/B5: the rates the rows on screen were budgeted with. Recalculate in the Financials window changes the shared rates;
        // rows at other rates are reread on the next reload (an open or reopened window), not kept for 90 minutes.
        private (double Eng, double Draft, double Target, bool TargetMode)? _rowsRates;
        internal bool RatesChanged => _rowsRates is { } r && r != _svc.BudgetRates;

        internal static string RatesWords((double Eng, double Draft, double Target, bool TargetMode) r)
            => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"engineering ${r.Eng:0.##}/h, drafting ${r.Draft:0.##}/h, target billing ${r.Target:0.##}/h{(r.TargetMode ? " (budgets from the target rate)" : "")}");

        /// <summary>A window that must re-apply its own state to the rows after every reload, whichever
        /// window asked for it (the Workload Meeting's priorities and deadlines; PM Capacity's Refresh
        /// replaces the same singleton's rows).</summary>
        internal void AddReloadParticipant(IPmToolsReloadParticipant participant)
        {
            if (!_reloadParticipants.Contains(participant)) _reloadParticipants.Add(participant);
        }

        internal void RemoveReloadParticipant(IPmToolsReloadParticipant participant) => _reloadParticipants.Remove(participant);

        /// <summary>
        /// C01/N2 (row 2451): the ONE reload, for both PM Tools windows (open, Refresh, both scope buttons,
        /// a hot-list toggle on the Watchlist scope). The newest request wins (<see cref="LatestWinsRunner"/>):
        /// an older one is cancelled and finished before the new one starts, so the snapshot is read for
        /// the scope shown NOW and a cancelled request never publishes. Then, once, for the winner: each
        /// participant's <see cref="IPmToolsReloadParticipant.OnRowsLoaded"/> (priorities onto the rows),
        /// the groups built (D10: their one owner on a reload, after the priorities are known, spec R10),
        /// and each participant's <see cref="IPmToolsReloadParticipant.AfterGroupsBuiltAsync"/> (the one
        /// deadline read). A force asked for by a request that was superseded is still owed to the winner.
        /// Returns true when this request was the one that completed.
        /// </summary>
        internal Task<bool> ReloadAsync(bool forceRefresh)
        {
            _forceOwed |= forceRefresh;
            return _reloads.RunAsync(async ct =>
            {
                var force = _forceOwed;
                if (force || !HasData || IsDataStale || RatesChanged)
                {
                    if (await LoadSnapshotAsync(force, ct).ConfigureAwait(true))
                        _forceOwed = false;
                }
                ct.ThrowIfCancellationRequested();
                foreach (var p in _reloadParticipants.ToList()) p.OnRowsLoaded();
                BuildPmGroups();
                foreach (var p in _reloadParticipants.ToList())
                {
                    ct.ThrowIfCancellationRequested();
                    await p.AfterGroupsBuiltAsync(ct).ConfigureAwait(true);
                }
            });
        }

        /// <summary>Row 2439 (N1): a toggle that Deltek applied changes which jobs the Watchlist scope
        /// lists, so reload through the one path; on All Active the row is already right in place.</summary>
        internal Task OnHotlistAppliedAsync() => _showWatchlistOnly ? ReloadAsync(forceRefresh: true) : Task.CompletedTask;

        /// <summary>The Deltek snapshot onto the rows. Only <see cref="ReloadAsync"/> calls it, so one runs
        /// at a time; a result that arrives after its request was cancelled is dropped, never shown.
        /// True when the rows were replaced.</summary>
        private async Task<bool> LoadSnapshotAsync(bool forceRefresh, CancellationToken ct)
        {
            _isLoading = true;
            ErrorMessage = "";
            var watchlistOnly = _showWatchlistOnly;
            var rates = _svc.BudgetRates;
            NotifyDataState();
            OnPropertyChanged(nameof(CanRefresh));
            OnPropertyChanged(nameof(StatusHint));
            OnPropertyChanged(nameof(CanExportUtilization));
            OnPropertyChanged(nameof(CanExportPmGroups));

            try
            {
                // K2 (round 3): the service budgets the rows with the rates as they are when Deltek answers, so rates that
                // changed during the read (Recalculate pressed, or put back after it failed) leave rows at rates nobody
                // can name. They are never shown: the read is made again at the rates of now.
                FinancialsSnapshot snap;
                for (var attempt = 1; ; attempt++)
                {
                    rates = _svc.BudgetRates;
                    var version = _svc.RateOptions.RatesVersion;   // not the rates alone: they can be changed and put back within one read
                    snap = await _loadSnapshot(forceRefresh, watchlistOnly, ct).ConfigureAwait(true);
                    ct.ThrowIfCancellationRequested();
                    if (version == _svc.RateOptions.RatesVersion) break;
                    if (attempt >= 3) throw new InvalidOperationException("The budget rates changed three times while Deltek answered.");
                }
                ct.ThrowIfCancellationRequested();   // superseded while Deltek answered: drop it

                // ReplaceAll fires one Reset notification instead of N Add events (Fix 2)
                // Pass the snapshot's UsdToCadRate so PmTools rollups (PM groups, totals,
                // remaining fee, sort order) are in CAD-equivalent dollars.
                var fxRate = snap.UsdToCadRate;
                UsdToCadRate = fxRate;
                FxNote = snap.Fx.PositionNote();
                ProjectRows.ReplaceAll(snap.Rows.Select(p => PmProjectRow.FromProject(p, fxRate)));
                UtilizationRows.ReplaceAll(snap.Rows.Select(UtilizationRow.FromProject));
                DraftUtilizationRows.ReplaceAll(snap.Rows.Select(DraftUtilizationRow.FromProject));
                _shownWatchlistOnly = watchlistOnly;
                // The box shows the rates these rows were built with (it was filled once, at start-up: B1).
                _rowsRates = rates;
                (EngRate, DraftRate, TargetBilling) = (rates.Eng, rates.Draft, rates.Target);

                _lastRefreshed = snap.RefreshedAt;
                RecalcKpis();
                BuildUtilizationPmOptions(snap.Rows);
                BuildConstructionTypeOptions(snap.Rows);
                // The groups are built by ReloadAsync once the participants have put their state on
                // the new rows (D10: one owner), not here as well.
                ProjectView.Refresh();
                UtilizationView.Refresh();
                DraftUtilizationView.Refresh();

                OnPropertyChanged(nameof(LastRefreshedDisplay));
                OnPropertyChanged(nameof(IsDataStale));
                OnPropertyChanged(nameof(StalenessWarning));
                OnPropertyChanged(nameof(HasData));
                OnPropertyChanged(nameof(CanExportUtilization));
                OnPropertyChanged(nameof(CanExportPmGroups));
                return true;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;   // ReloadAsync's runner ends the superseded request
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Unable to load data from Deltek. Try Refresh.\n\n{ex.GetType().Name}: {ex.Message}";
                // K2 (round 3): the rows and the rate boxes still on screen agree with each other; say when the Financials
                // window has moved to other rates, so nobody reads these budgets as being at them.
                if (_rowsRates is { } shownRates && shownRates != _svc.BudgetRates)
                    ErrorMessage += $"\n\nThe budgets shown here are still at {RatesWords(shownRates)}. The Financials window is now at {RatesWords(_svc.BudgetRates)}.";
                // Round 1, 21: the button goes back to the scope of the rows still on screen, as in the Financials window,
                // so an export asks about the scope it will really write.
                if (_shownWatchlistOnly is bool shown && shown != _showWatchlistOnly)
                {
                    ShowWatchlistOnly = shown;
                    ErrorMessage += $"\n\nThe window still shows the {(shown ? "hot list" : "all active")} projects.";
                }
                return false;
            }
            finally
            {
                _isLoading = false;
                NotifyDataState();
                OnPropertyChanged(nameof(CanRefresh));
                OnPropertyChanged(nameof(StatusHint));
                OnPropertyChanged(nameof(CanExportUtilization));
                OnPropertyChanged(nameof(CanExportPmGroups));
            }
        }

        private void RecalcKpis()
        {
            // Single pass instead of 9 separate LINQ enumerations
            var atRiskOrCritical = 0;
            var overEngBudget    = 0;
            var overDraftBudget  = 0;
            var critical         = 0;
            var atRisk           = 0;
            var watch            = 0;
            var highConfidence   = 0;
            var noBudget         = 0;
            var feeRemaining     = 0.0;
            var riskExposureFee  = 0.0;

            foreach (var r in ProjectRows)
            {
                var cl = r.ConfidenceLevel;
                if (cl == DeliveryConfidenceLevel.Critical)
                {
                    critical++;
                    atRiskOrCritical++;
                    riskExposureFee += r.Fee;
                }
                else if (cl == DeliveryConfidenceLevel.AtRisk)    { atRisk++;         atRiskOrCritical++; }
                else if (cl == DeliveryConfidenceLevel.Watch)    watch++;
                else if (cl == DeliveryConfidenceLevel.HighConfidence) highConfidence++;
                else if (cl == DeliveryConfidenceLevel.NoBudget) noBudget++;

                if (r.IsEngOverBudget) overEngBudget++;
                if (r.IsDraftOverBudget) overDraftBudget++;

                feeRemaining   += r.FeeRemaining;
            }

            var total = ProjectRows.Count;
            TotalProjects            = total;
            AtRiskOrCriticalCount    = atRiskOrCritical;
            var engHours = HoursLeftOver.Total(ProjectRows.Select(r => (r.EngBudget, r.EngHrs)));
            var draftHours = HoursLeftOver.Total(ProjectRows.Select(r => (r.DraftBudget, r.DraftHrs)));
            TotalEngHoursRemaining   = engHours.Left;
            TotalEngHoursOver        = engHours.Over;
            EngHoursLeftOverNote     = engHours.Note("engineering");
            TotalDraftHoursRemaining = draftHours.Left;
            TotalDraftHoursOver      = draftHours.Over;
            DraftHoursLeftOverNote   = draftHours.Note("drafting");
            TotalFeeRemaining        = feeRemaining;
            OverEngBudgetCount       = overEngBudget;
            OverDraftBudgetCount     = overDraftBudget;
            PortfolioCriticalCount   = critical;
            PortfolioAtRiskCount     = atRisk;
            PortfolioWatchCount     = watch;
            PortfolioHighConfidenceCount = highConfidence;

            // Shares are of the rated jobs; a job with no hours budget is said apart, as on the Overview.
            var rated = total - noBudget;
            PortfolioNoBudgetNote      = PortfolioHealthCounts.NoBudgetNote(noBudget);
            PortfolioCriticalPct       = rated > 0 ? (double)critical / rated : 0.0;
            PortfolioAtRiskPct         = rated > 0 ? (double)atRisk / rated : 0.0;
            PortfolioWatchPct         = rated > 0 ? (double)watch / rated : 0.0;
            PortfolioHighConfidencePct = rated > 0 ? (double)highConfidence / rated : 0.0;
            PortfolioRiskExposureFee   = riskExposureFee;

            OnPropertyChanged(nameof(TotalProjects));
            OnPropertyChanged(nameof(AtRiskOrCriticalCount));
            OnPropertyChanged(nameof(TotalEngHoursRemaining));
            OnPropertyChanged(nameof(TotalDraftHoursRemaining));
            OnPropertyChanged(nameof(TotalEngHoursOver));
            OnPropertyChanged(nameof(TotalDraftHoursOver));
            OnPropertyChanged(nameof(EngHoursLeftOverNote));
            OnPropertyChanged(nameof(DraftHoursLeftOverNote));
            OnPropertyChanged(nameof(TotalFeeRemaining));
            OnPropertyChanged(nameof(OverEngBudgetCount));
            OnPropertyChanged(nameof(OverDraftBudgetCount));
            OnPropertyChanged(nameof(PortfolioCriticalCount));
            OnPropertyChanged(nameof(PortfolioAtRiskCount));
            OnPropertyChanged(nameof(PortfolioWatchCount));
            OnPropertyChanged(nameof(PortfolioHighConfidenceCount));
            var byTargetRate = ProjectRows.Any(r => r.Source.BudgetSource == BudgetSources.TargetRate);
            BudgetMethodLabel = total == 0 ? "" : byTargetRate ? "Fee ÷ target rate" : "Similar past jobs";
            BudgetMethodTooltip = (byTargetRate
                ? "Budgets are the fee ÷ the target fee per hour, split between engineering and drafting."
                : "Budgets are the median hours of similar closed projects, or fee ÷ target rate where fewer than 3 were found.")
                + " " + BudgetSources.FeeBasis + " To change the method, use Budget assumptions in the Financials window.";
            OnPropertyChanged(nameof(BudgetMethodLabel));
            OnPropertyChanged(nameof(BudgetMethodTooltip));
            OnPropertyChanged(nameof(PortfolioNoBudgetNote));
            OnPropertyChanged(nameof(PortfolioCriticalPct));
            OnPropertyChanged(nameof(PortfolioAtRiskPct));
            OnPropertyChanged(nameof(PortfolioWatchPct));
            OnPropertyChanged(nameof(PortfolioHighConfidencePct));
            OnPropertyChanged(nameof(PortfolioRiskExposureFee));
            UpdateMyProjectsWarning();
        }

        private void UpdateMyProjectsWarning()
        {
            if (!_showMyProjectsOnly)
            { MyProjectsWarning = ""; return; }
            if (string.IsNullOrWhiteSpace(_currentUserName))
            {
                // "My Projects" is ON but we couldn't resolve the user — the filter is effectively a no-op.
                // Without this warning the user sees all projects and thinks the filter is working.
                MyProjectsWarning = "\"My Projects\" is ON, but your display name couldn't be resolved. The filter is not active — you're seeing all projects.";
                return;
            }
            var hasMatch = ProjectRows.Any(r => string.Equals(r.Pm, _currentUserName, StringComparison.OrdinalIgnoreCase));
            MyProjectsWarning = hasMatch ? "" : $"Your display name \"{_currentUserName}\" doesn't match any PM in Deltek. \"My Projects\" may show no results.";
        }

        private void BuildUtilizationPmOptions(List<FinancialsProjectRow> rows)
            => UtilizationRow.RebuildPmOptions(UtilizationPmOptions, rows, SelectedUtilizationPm, pm => SelectedUtilizationPm = pm);

        private void BuildConstructionTypeOptions(List<FinancialsProjectRow> rows)
        {
            var keep = _selectedConstructionType;
            var types = rows
                .Select(r => (r.ConstructionType ?? "").Trim())
                .Where(s => s.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // In place, like the PM list: cleared and refilled, the Type box showed blank after a refresh (row 10464).
            UtilizationRow.SyncOptions(ConstructionTypeOptions, types, keep, type =>
            {
                _selectedConstructionType = type;
                OnPropertyChanged(nameof(SelectedConstructionType));
            });
        }

        private void BuildPmGroups()
        {
            var byDm = _groupByDraftingManager;
            var visible = ProjectView.Cast<PmProjectRow>().ToList();
            var grouped = _groupByDrafter
                ? visible.SelectMany(r => DrafterKeys(r, _recentDrafters))
                         .GroupBy(x => x.Key, x => x.Row, StringComparer.OrdinalIgnoreCase)
                : visible.GroupBy(r => GroupKey(r, byDm), StringComparer.OrdinalIgnoreCase);

            // Row 2437 / C02 (row 2451): the open sections are kept PER GROUPING MODE, by group key, apart
            // from what is shown - so PM -> drafting manager -> PM, or a scope where a PM has no rows and back,
            // finds them open again, and a drafting manager who shares a PM's name does not inherit it.
            RememberOpenSections();
            var mode = GroupingMode;
            var open = OpenSectionsFor(mode);
            PmGroups.ReplaceAll(OrderGroups(grouped, _pmGroupSortMode)
                .Select(g => new PmGroupViewModel(g.Key, g) { IsExpanded = open.Contains(g.Key.Trim()) }));
            _shownGroupingMode = mode;
            OnPropertyChanged(nameof(CanExportPmGroups));
        }

        private readonly Dictionary<string, HashSet<string>> _openSections = new(StringComparer.Ordinal);
        private string? _shownGroupingMode;

        /// <summary>The grouping the sections are keyed under: by PM, by drafting manager or by drafter.</summary>
        internal string GroupingMode => _groupByDrafter ? "drafter" : _groupByDraftingManager ? "dm" : "pm";

        private HashSet<string> OpenSectionsFor(string mode)
        {
            if (!_openSections.TryGetValue(mode, out var set))
                _openSections[mode] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return set;
        }

        /// <summary>Fold the shown sections' open/closed state into their mode's set. Groups not shown
        /// (no rows in this scope or filter) keep whatever they had.</summary>
        private void RememberOpenSections()
        {
            if (_shownGroupingMode is null) return;
            var set = OpenSectionsFor(_shownGroupingMode);
            foreach (var g in PmGroups)
            {
                var key = g.PmName.Trim();
                if (g.IsExpanded) set.Add(key); else set.Remove(key);
            }
        }

        /// <summary>Row 2437: the window opens with every section closed, in every grouping - including
        /// when this singleton still holds what a previous window left open.</summary>
        internal void CollapseAllSections()
        {
            _openSections.Clear();
            foreach (var g in PmGroups) g.IsExpanded = false;
        }

        /// <summary>The group order for each sort mode (0 fee, 1 name, 2 at risk, 3 unbilled,
        /// 4 prioritised unbilled). Placeholder groups (<see cref="IsPlaceholderKey"/>) come last in
        /// every mode (row 2435); the mode orders the named groups and, among themselves, the placeholders.</summary>
        internal static IEnumerable<IGrouping<string, PmProjectRow>> OrderGroups(
            IEnumerable<IGrouping<string, PmProjectRow>> grouped, int sortMode)
        {
            var named = grouped.OrderBy(g => IsPlaceholderKey(g.Key));
            return sortMode switch
            {
                4 => named
                    .ThenByDescending(g => g.Where(IsPrioritised).Sum(r => r.FeeRemaining))
                    .ThenByDescending(g => g.Sum(r => r.FeeRemaining))
                    .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase),
                1 => named.ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase),
                2 => named
                    .ThenByDescending(g => g.Count(r => r.ConfidenceLevel == DeliveryConfidenceLevel.Critical || r.ConfidenceLevel == DeliveryConfidenceLevel.AtRisk))
                    .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase),
                3 => named
                    .ThenByDescending(g => g.Sum(r => r.FeeRemaining))
                    .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase),
                _ => named
                    .ThenByDescending(g => g.Sum(r => r.Fee))
                    .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase),
            };
        }

        private bool ProjectFilter(object obj)
        {
            if (obj is not PmProjectRow r)
                return false;

            if (!string.IsNullOrEmpty(_selectedPhase) &&
                _selectedPhase != "All" &&
                r.Phase.IndexOf(_selectedPhase, StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }

            if (!string.IsNullOrEmpty(_selectedConstructionType) &&
                _selectedConstructionType != "All" &&
                !string.Equals(r.ConstructionType, _selectedConstructionType, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (_showMyProjectsOnly &&
                !string.IsNullOrEmpty(_currentUserName) &&
                !string.Equals(r.Pm, _currentUserName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var q = (_projectSearchText ?? "").Trim();
            if (q.Length > 0 &&
                r.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                r.Wbs1.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                r.Pm.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }

            return true;
        }

        private bool UtilizationFilter(object obj)
        {
            if (obj is not UtilizationRow r)
                return false;

            return MatchesUtilizationFilters(r.Pm, r.RiskStatus, r.ProjectName, r.Wbs1);
        }

        private bool DraftUtilizationFilter(object obj)
        {
            if (obj is not DraftUtilizationRow r)
                return false;

            return MatchesUtilizationFilters(r.Pm, r.RiskStatus, r.ProjectName, r.Wbs1);
        }

        private bool MatchesUtilizationFilters(string pmValue, string riskValue, string projectName, string wbs1)
            => UtilizationRow.MatchesFilters(_selectedUtilizationPm, _selectedUtilizationRisk, _utilizationSearchText, pmValue, riskValue, projectName, wbs1);

        // ── IAiContextProvider ──────────────────────────────────────────

        string Services.IAiContextProvider.ProviderName => "PM Tools (Active Delivery)";
        bool Services.IAiContextProvider.HasData => ProjectRows.Count > 0;

        string Services.IAiContextProvider.BuildContext()
        {
            // Snapshot the BulkObservableCollection<T> properties once.
            // AppAiContextBuilder runs BuildContext off-thread while
            // PmTools refreshes mutate these on the UI thread; without the
            // snapshot a refresh mid-Ask races prompt construction and the
            // builder's try/catch silently drops this section (Batch 102
            // audit pattern).
            var projects = ProjectRows.ToArray();
            var groups = PmGroups.ToArray();

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"Scope: {ScopeText}");
            sb.AppendLine($"Projects: {projects.Length}, At Risk/Critical: {AtRiskOrCriticalCount}");
            sb.AppendLine();

            if (groups.Length > 0)
            {
                sb.AppendLine("--- PM WORKLOAD ---");
                foreach (var g in groups)
                {
                    sb.Append($"  {g.PmName} | {g.ProjectCount} projects | ${g.TotalFee:N0} | ");
                    sb.Append($"At Risk: {g.AtRiskOrCriticalCount} | ");
                    sb.Append($"Eng: {g.TotalEngHrs:N0}/{g.TotalEngBudget:N0} | Draft: {g.TotalDraftHrs:N0}/{g.TotalDraftBudget:N0}");
                    sb.AppendLine();
                }
                sb.AppendLine();
            }

            sb.AppendLine("--- ACTIVE PROJECT DETAIL ---");
            foreach (var p in projects.Take(150))
            {
                sb.Append($"  {p.Wbs1} {p.Name} | PM: {p.Pm} | DM: {p.DraftingManager} | ");
                var pBilled = p.HasUnpostedBilling
                    ? $"Billed: {p.PercentBilledText} posted, {p.PercentBilledWithUnpostedText} all-in ({p.UnpostedFeeBilled.ToString("+$#,##0;-$#,##0")} unposted)"
                    : $"Billed: {p.PercentBilledText}";
                sb.Append($"Fee: ${p.Fee:N0} | {pBilled} | ");
                sb.Append($"Eng: {p.EngHrs:N1}/{p.EngBudget:N1} ({p.EngPercentText}) | ");
                sb.Append($"Risk: {p.DeliveryRisk}");
                sb.AppendLine();
            }

            // Methodology emission removed in Batch 92c — MCP tool descriptions
            // + system prompt carry KOR PM methodology canonically (will be
            // expanded for Arc 2 people/project tools).
            return sb.ToString();
        }

        string Services.IAiContextProvider.BuildLocalContext()
        {
            // Filter state is the closest analog to "what row is the user
            // looking at" for PmTools — the user narrows by phase /
            // construction type / PM and asks questions about that slice
            // ("are these on track?", "what's the utilization?"). Surface
            // any non-default filter so AI's answer reflects the slice.
            var sb = new System.Text.StringBuilder();
            void Add(string label, string value)
            {
                if (!string.IsNullOrWhiteSpace(value)
                    && !string.Equals(value, "All", System.StringComparison.OrdinalIgnoreCase))
                {
                    sb.AppendLine($"  {label}: {value}");
                }
            }
            Add("Phase", SelectedPhase);
            Add("Construction type", SelectedConstructionType);
            Add("Utilization view PM", SelectedUtilizationPm);
            Add("Utilization view risk", SelectedUtilizationRisk);

            if (sb.Length == 0) return "";
            return "Active filters on PM Tools (user is asking about this slice):\n" + sb.ToString();
        }
    }
}
