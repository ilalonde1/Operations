#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using ClosedXML.Excel;
using Kor.Operations.App.Options;
using Kor.Operations.Core;
using Kor.Operations.Services;
using Microsoft.Win32;

namespace Kor.Operations.Financials
{
    internal sealed class GlProfitLossPresenter
    {
        private readonly FrameworkElement _host;
        private readonly FinancialsOptions _financialsOptions;
        // The US dollar rule as the result on screen was converted on it (FxRates; row 10572): the words beside the figures come
        // from the result's own read, replaced by each result; before the first result the words name no rate (code review 22 Dec, M2).
        private FxRates? _resultFx;
        private FxRates PnlFx => _resultFx ?? FxRates.WithoutARead(_financialsOptions);
        private readonly DataGrid _pnlGrid;
        private readonly PnlCharts _charts;

        private CancellationTokenSource? _cts;
        private GlProfitLossService.BuildResult? _lastResult;

        public GlProfitLossPresenter(
            FrameworkElement host,
            GlProfitLossService service,
            FinancialsOptions financialsOptions,
            DataGrid pnlGrid,
            Canvas netTrendCanvas,
            Polyline netTrendLine,
            Canvas revExpCanvas,
            UniformGrid netTrendLabelGrid,
            UniformGrid revExpLabelGrid,
            // Third review (D75, D79, D80, 1-17): the three reads, so a test can give its own and decide when each one ends.
            // Null: the service's.
            Func<short, DateTime, DateTime, string?, bool, bool, CancellationToken, Task<GlProfitLossService.BuildResult>>? build = null,
            Func<CancellationToken, Task<IReadOnlyList<GlTableInfo>>>? tables = null,
            Func<short, short, int, string?, bool, FxRates?, CancellationToken, Task<IReadOnlyList<GlProfitLossService.LedgerTransactionDrilldownRow>>>? drill = null)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            ArgumentNullException.ThrowIfNull(service);
            _build = build ?? ((tableNo, from, to, org, flip, force, ct) => service.BuildProfitLossAsync(tableNo, from, to, org, flip, force, ct));
            _tables = tables ?? (ct => service.GetTablesAsync(ct));
            _drill = drill ?? ((tableNo, glGroup, period, org, flip, fx, ct) => service.LoadLineItemTransactionsAsync(tableNo, glGroup, period, org, flip, ct, fx));
            _financialsOptions = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));
            _pnlGrid = pnlGrid ?? throw new ArgumentNullException(nameof(pnlGrid));
            _charts = new PnlCharts(netTrendCanvas, netTrendLine, revExpCanvas, netTrendLabelGrid, revExpLabelGrid);
            ViewModel = new GlProfitLossViewModel(_financialsOptions);
            // D78 (Codex 20 Dec): Hide zeros applies to the grid at once, as in the Billed presenter.
            ViewModel.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(GlProfitLossViewModel.HideZeroRows) && _lastResult?.Table is { } t)
                    t.DefaultView.RowFilter = PnlPresenterParts.RowFilter(ViewModel.HideZeroRows);
            };
        }

        private int _requestId;
        private readonly Func<short, DateTime, DateTime, string?, bool, bool, CancellationToken, Task<GlProfitLossService.BuildResult>> _build;
        private readonly Func<CancellationToken, Task<IReadOnlyList<GlTableInfo>>> _tables;
        private readonly Func<short, short, int, string?, bool, FxRates?, CancellationToken, Task<IReadOnlyList<GlProfitLossService.LedgerTransactionDrilldownRow>>> _drill;

        /// <summary>The export's two dialogs; a test replaces them.</summary>
        internal Func<PnlPresenterParts.PreparedExport, Window?, string?> PickPath { get; set; } = PnlPresenterParts.AskWhereToSave;
        internal Action<Window?, string, MessageBoxImage> Say { get; set; } = PnlPresenterParts.ShowExportMessage;

        /// <summary>
        /// D78 (Codex 20 Dec): the filters the result on screen was built with; export and drill use these, not the
        /// pickers.
        /// </summary>
        public (short TableNo, string TableDisplay, DateTime From, DateTime To, string? Org, bool FlipSign)? AppliedFilters { get; private set; }

        /// <summary>The org, currency and sign of the result on screen, for the drill captions.</summary>
        public string AppliedBasis => AppliedBasisFor(0);

        /// <summary>Third review 1-41: the same for the drill of one month (yyyymm), naming the rate of that month's year.</summary>
        public string AppliedBasisFor(int period) => AppliedFilters is { } a
            ? $"{PnlPresenterParts.DrillBasis(a.Org, PnlFx, period)}, {SignWords(a.FlipSign)}"
            : "";

        /// <summary>The sign setting in words, for the drill captions and the posted grid's heading in Both (third review D78a).</summary>
        internal static string SignWords(bool flipSign) => flipSign ? "revenue shown as positive" : "signs as Deltek stores them";

        /// <summary>The sign the grid on screen was built with, as a sentence; empty when there is no grid.</summary>
        internal string SignNote => AppliedFilters is { } a ? "Signs: " + SignWords(a.FlipSign) + "." : "";

        public GlProfitLossViewModel ViewModel { get; }

        public GlProfitLossService.BuildResult? CurrentResult => _lastResult;

        /// <summary>Third review 1-17a: the default months and org, without a load. Entering Posted or Both, the view copies the
        /// filters of the screen being left and then loads once.</summary>
        public void SetDefaultFilters()
        {
            var today = DateTime.Today;
            var endOfPrevMonth = new DateTime(today.Year, today.Month, 1).AddDays(-1);
            ViewModel.FromDate = new DateTime(endOfPrevMonth.Year, endOfPrevMonth.Month, 1).AddMonths(-11);
            ViewModel.ToDate = endOfPrevMonth;
            // Match the Billed P&L initial Org filter so the two P&L tabs default
            // to the same Daler-aligned view (CAD by default at KOR; user can pick
            // "" or "USA" via the in-app dropdown when intentionally needed).
            ViewModel.OrgFilter = (_financialsOptions.BilledDefaultOrg ?? "").Trim();
        }

        public async Task InitializeAsync()
        {
            SetDefaultFilters();
            await RefreshAsync(forceRefresh: false).ConfigureAwait(true);
        }

        private async Task LoadTablesAsync()
        {
            var requestId = _requestId;
            try
            {
                var tables = await _tables(CancellationToken.None).ConfigureAwait(true);

                ViewModel.Tables.Clear();
                foreach (var t in tables)
                    ViewModel.Tables.Add(t);

                ViewModel.SelectedTable ??= PickBestDefaultTable(ViewModel.Tables);
            }
            catch (Exception) when (requestId != _requestId)
            {
                // Overtaken: the screen now shows another mode, so its error line is not this lookup's to write.
            }
            catch (Exception ex)
            {
                ViewModel.SetError($"Unable to load GL table definitions.\n{ex.Message}");
            }
        }

        public async Task RefreshAsync(bool forceRefresh)
        {
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            // D80 (Codex 20 Dec): only the newest request writes the grid, charts and buttons.
            var requestId = ++_requestId;

            ViewModel.ClearMessages();
            ViewModel.CanRefresh = false;
            ViewModel.CanExport = false;
            _lastResult = null;

            try
            {
                var from = (ViewModel.FromDate ?? DateTime.Today).Date;
                var to = (ViewModel.ToDate ?? DateTime.Today).Date;
                if (to < from)
                {
                    // D78 (Codex 20 Dec): an invalid range clears the old numbers instead of leaving them under it.
                    ClearStaleData();
                    ViewModel.SetError("Invalid date range: 'To' must be on or after 'From'.");
                    return;
                }

                // The first load, or one after a failed lookup: look the table up now. Refresh used to answer "No GL table
                // selected." for good, over the lookup's own error, and the table picker is not on the screen.
                if (ViewModel.SelectedTable == null)
                    await LoadTablesAsync().ConfigureAwait(true);
                // P2 (second review 21 Dec): cancelled or overtaken during the lookup (the user switched back to Billed), the
                // load stops here instead of writing the shared grid and charts.
                if (requestId != _requestId)
                    return;

                if (ViewModel.SelectedTable == null)
                {
                    ClearStaleData();
                    if (ViewModel.ErrorMessage.Length == 0)
                        ViewModel.SetError("No GL table selected.");
                    return;
                }

                var table = ViewModel.SelectedTable;
                var org = ViewModel.OrgFilter;
                var flip = ViewModel.FlipSign;
                // Round 1, 23: the figures of another range or org are not left on screen under the new choice while it loads.
                if (AppliedFilters is not { } a || (a.TableNo, a.From, a.To, a.Org, a.FlipSign) != (table.TableNo, from, to, org, flip))
                {
                    ClearStaleData();
                    ViewModel.ShowLoading();
                }
                var result = await _build(table.TableNo, from, to, org, flip, forceRefresh, _cts.Token).ConfigureAwait(true);
                if (requestId != _requestId)
                    return;

                ViewModel.ApplySummary(result, org);
                BindGrid(result);
                _lastResult = result;
                AppliedFilters = (table.TableNo, table.Display ?? "", from, to, org, flip);
                ViewModel.CanExport = true;
            }
            catch (OperationCanceledException) when (requestId != _requestId || _cts.IsCancellationRequested)
            {
                // ignore: overtaken or left. A read that stopped for another reason is a failed read (below).
            }
            catch (Exception ex) when (requestId != _requestId)
            {
                // D80: a superseded request's failure is not shown over the newer one.
                _ = ex;
            }
            catch (Exception ex)
            {
                // Clear all stale data on failure so the error banner doesn't appear
                // alongside the previous load's tile values + grid (which would
                // misrepresent that the displayed numbers belong to the user's
                // current date/org filter).
                ClearStaleData();
                ViewModel.SetError($"Unable to load GL P&L.\n{ex.Message}");
            }
            finally
            {
                if (requestId == _requestId)
                    ViewModel.CanRefresh = true;
            }
        }

        /// <summary>
        /// D80 (Codex 20 Dec): the P&L view calls this on the presenter it is leaving, so a load still running for the
        /// old mode cannot write the shared grid, charts or buttons when it completes.
        /// </summary>
        public void Cancel()
        {
            _requestId++;
            _cts?.Cancel();
            ViewModel.CanRefresh = true;
            // Round 1, 23: its figures leave the shared grid with it, or they would stand under the other mode's name.
            if (AppliedFilters is not null) ClearStaleData();
        }

        private void ClearStaleData()
        {
            _lastResult = null;
            AppliedFilters = null;

            ViewModel.ClearSummary();

            _pnlGrid.Columns.Clear();
            _pnlGrid.ItemsSource = null;

            _charts.Show(null, null, null, null);
        }

        public void RenderCharts() => _charts.Render();

        /// <summary>
        /// Third review D75: the ledger rows of one month of a line of the result on screen, read with the table, org and sign the
        /// result was built with (D78) and converted at the RESULT'S OWN rates. The drill read the rates again. Empty when
        /// there is no result.
        /// </summary>
        public Task<IReadOnlyList<GlProfitLossService.LedgerTransactionDrilldownRow>> LoadDrillAsync(short glGroup, int period, CancellationToken cancelToken)
            => AppliedFilters is { } applied && _lastResult is { } result
                ? _drill(applied.TableNo, glGroup, period, applied.Org, applied.FlipSign, result.Fx, cancelToken)
                : Task.FromResult((IReadOnlyList<GlProfitLossService.LedgerTransactionDrilldownRow>)Array.Empty<GlProfitLossService.LedgerTransactionDrilldownRow>());

        /// <summary>
        /// Third review D79a: the workbook of the result on screen now, its rows already read; null when there is nothing to export.
        /// In Both the view makes the Billed and the posted workbook ready together, before the first dialog, so a refresh during the
        /// first file's dialog or write cannot empty the second (it used to return in silence: the posted file was not written).
        /// </summary>
        public PnlPresenterParts.PreparedExport? PrepareExport()
        {
            var result = _lastResult;
            if (result == null || !ViewModel.CanExport)
                return null;

            // D78 (Codex 20 Dec): caption and file name from the filters the result was BUILT with.
            if (AppliedFilters is not { } applied)
                return null;
            var (first, last) = PnlPresenterParts.WholeMonths(applied.From, applied.To);
            var from = first.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            var to = last.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            return new PnlPresenterParts.PreparedExport("Export GL P&L", $"PnL_GL_{applied.TableNo}_{from}_{to}.xlsx", PrepareWorkbook(result, applied, ViewModel.HideZeroRows));
        }

        /// <summary>Asks where to save a prepared workbook and writes it.</summary>
        public Task SaveAsync(PnlPresenterParts.PreparedExport export, Window? owner)
            => PnlPresenterParts.SaveAsync(export, owner, PickPath, Say, ViewModel.SetExporting);

        public Task ExportAsync(Window? owner)
            => PrepareExport() is { } export ? SaveAsync(export, owner) : Task.CompletedTask;

        private static GlTableInfo? PickBestDefaultTable(ObservableCollection<GlTableInfo> tables)
            => GlProfitLossService.DefaultTable(tables);

        private void BindGrid(GlProfitLossService.BuildResult result)
        {
            _resultFx = result.Fx;
            PnlPresenterParts.BindGrid(_pnlGrid, result.Table, result.PeriodColumnNames, ViewModel.HideZeroRows, header: CreateHeaderWithInfo);
            _charts.Show(result.NetIncomeTrendValues, result.RevenueTrendValues, result.ExpenseTrendValues, result.TrendLabels);
        }

        /// <summary>
        /// The workbook for a result, captioned with the filters it was built with: the whole months it holds, the table, the
        /// org, the sign and the currency. The rows are read now, on the UI thread
        /// that owns the grid's table (Hide zeros as it is now); the returned call writes the file, off the UI thread.
        /// </summary>
        private Action<string> PrepareWorkbook(
            GlProfitLossService.BuildResult result,
            (short TableNo, string TableDisplay, DateTime From, DateTime To, string? Org, bool FlipSign) applied,
            bool hideZeros)
        {
            var export = PnlPresenterParts.BuildExportSnapshot(result.Table, result.PeriodColumnNames ?? Array.Empty<string>(), hideZeros);
            var (first, last) = PnlPresenterParts.WholeMonths(applied.From, applied.To);
            var filters = new[]
            {
                // Row 10707, the second look: the statement is named in words, first, where the wide line-name column holds it on one line.
                ("Statement", PnlPresenterParts.StatementName(applied.TableDisplay)),
                ("From", first.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                ("To", last.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                ("Org", PnlPresenterParts.OrgName(applied.Org)),
                ("Signs", applied.FlipSign ? "Revenue positive, expenses negative" : "As Deltek stores them"),
                ("Currency", PnlPresenterParts.Currency(applied.Org, PnlFx, result.Periods)),
            }.Concat(PnlPresenterParts.UnfinishedMonthFilter(result.Periods)).ToArray();
            var notes = result.Notes;
            return path => PnlPresenterParts.ExportToExcel(path, export, "GL", filters, notes);
        }

        private object CreateHeaderWithInfo(string text, string tooltipKey)
        {
            var tip = FinancialMetricDefinitions.TryGetTooltipText(tooltipKey);
            if (string.IsNullOrWhiteSpace(tip))
                return text;

            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = text });

            var b = new Border { Margin = new Thickness(6, 0, 0, 0) };
            if (_host.TryFindResource("InfoIconBorder") is Style bs) b.Style = bs;
            b.ToolTip = tip;
            var t = new TextBlock();
            if (_host.TryFindResource("InfoIconText") is Style ts) t.Style = ts;
            b.Child = t;
            sp.Children.Add(b);

            sp.ToolTip = tip;
            return sp;
        }
    }

    internal sealed class GlProfitLossViewModel : ObservableObject, IAiContextProvider
    {
        private readonly FinancialsOptions _financialsOptions;
        // The US dollar rule as the result on screen was converted on it (FxRates; row 10572): the words beside the figures come
        // from the result's own read, replaced by each result; before the first result the words name no rate (code review 22 Dec, M2).
        private FxRates? _resultFx;
        private FxRates PnlFx => _resultFx ?? FxRates.WithoutARead(_financialsOptions);
        private DateTime? _fromDate;
        private DateTime? _toDate;
        private string _orgFilter = "";
        private bool _flipSign;
        private bool _hideZeroRows = true;
        private bool _canRefresh = true;
        private bool _isExporting;
        private bool _canExport;
        private string _errorMessage = "";
        private Visibility _errorVisibility = Visibility.Collapsed;
        private GlTableInfo? _selectedTable;
        private string _summaryRevenue = "";
        private string _summaryExpenses = "";
        private string _summaryNet = "";
        private string _summaryMargin = "";
        private PointCollection _netTrendPoints = new();
        private GlProfitLossService.BuildResult? _lastResult;
        private string? _appliedOrg;
        private string _asOfLabel = "";

        public GlProfitLossViewModel(FinancialsOptions financialsOptions)
        {
            _financialsOptions = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));
            // The configured sign from the start: "Both" reads it from here before Posted was ever opened (second review
            // 21 Dec, P1; posted net income showed reversed).
            _flipSign = ReadFlipSignDefault();
        }

        public ObservableCollection<GlTableInfo> Tables { get; } = new();

        /// <summary>The Revenue and Expenses cards' tooltips. The Billed view model has the same two (row 10707, item 6).</summary>
        public string? RevenueTooltip => FinancialMetricDefinitions.TryGetTooltipText("GlPnL_RevenuePeriod");
        public string? ExpensesTooltip => FinancialMetricDefinitions.TryGetTooltipText("GlPnL_ExpensesPeriod");

        public DateTime? FromDate
        {
            get => _fromDate;
            set { _fromDate = value; OnPropertyChanged(); }
        }

        public DateTime? ToDate
        {
            get => _toDate;
            set { _toDate = value; OnPropertyChanged(); }
        }

        public string OrgFilter
        {
            get => _orgFilter;
            set { _orgFilter = value ?? ""; OnPropertyChanged(); }
        }

        public bool FlipSign
        {
            get => _flipSign;
            set { _flipSign = value; OnPropertyChanged(); }
        }

        public bool HideZeroRows
        {
            get => _hideZeroRows;
            set { _hideZeroRows = value; OnPropertyChanged(); }
        }

        public bool CanRefresh
        {
            get => _canRefresh;
            set { _canRefresh = value; OnPropertyChanged(); }
        }

        public bool CanExport
        {
            get => !_isExporting && _canExport;
            set { _canExport = value; OnPropertyChanged(); }
        }

        public GlTableInfo? SelectedTable
        {
            get => _selectedTable;
            set { _selectedTable = value; OnPropertyChanged(); }
        }

        public string ErrorMessage
        {
            get => _errorMessage;
            private set { _errorMessage = value ?? ""; OnPropertyChanged(); }
        }

        public Visibility ErrorVisibility
        {
            get => _errorVisibility;
            private set { _errorVisibility = value; OnPropertyChanged(); }
        }

        public string SummaryRevenue
        {
            get => _summaryRevenue;
            private set { _summaryRevenue = value ?? ""; OnPropertyChanged(); }
        }

        public string SummaryExpenses
        {
            get => _summaryExpenses;
            private set { _summaryExpenses = value ?? ""; OnPropertyChanged(); }
        }

        /// <summary>Q6 (round 3): under the Net Income card, what the figure holds of the dividend from KOR's own US company
        /// (account 4500), with the amount. Blank when the range has none.</summary>
        public string SummaryNetNote
        {
            get => _summaryNetNote;
            private set { _summaryNetNote = value ?? ""; OnPropertyChanged(); OnPropertyChanged(nameof(SummaryNetNoteVisibility)); }
        }

        private string _summaryNetNote = "";
        public Visibility SummaryNetNoteVisibility => FinancialPostingPeriodLabels.VisibleWhenPresent(SummaryNetNote);

        public string SummaryNet
        {
            get => _summaryNet;
            private set { _summaryNet = value ?? ""; OnPropertyChanged(); }
        }

        public string SummaryMargin
        {
            get => _summaryMargin;
            private set { _summaryMargin = value ?? ""; OnPropertyChanged(); }
        }

        public int? MaxPostedPeriod { get; private set; }

        public string PostingLagBanner
        {
            get
            {
                return FinancialPostingPeriodLabels.GlPostedThrough(MaxPostedPeriod);
            }
        }

        public Visibility PostingLagVisibility => string.IsNullOrEmpty(PostingLagBanner) ? Visibility.Collapsed : Visibility.Visible;

        /// <summary>The whole months, org and currency the numbers are, as on the Billed screen.</summary>
        public string AsOfLabel
        {
            get => _asOfLabel;
            private set { _asOfLabel = value ?? ""; OnPropertyChanged(); OnPropertyChanged(nameof(AsOfVisibility)); }
        }

        public Visibility AsOfVisibility => FinancialPostingPeriodLabels.VisibleWhenPresent(AsOfLabel);

        public PointCollection NetTrendPoints
        {
            get => _netTrendPoints;
            set { _netTrendPoints = value; OnPropertyChanged(); }
        }

        public void ClearMessages()
        {
            ErrorMessage = "";
            ErrorVisibility = Visibility.Collapsed;
        }

        public void ClearSummary()
        {
            // Ask reads the last result; after a failed load it must not still hold the earlier one's trends, nor the
            // screen its "GL posted through" notice.
            _lastResult = null;
            SetMaxPostedPeriod(null);
            AsOfLabel = "";
            SummaryRevenue = "";
            SummaryExpenses = "";
            SummaryNet = "";
            SummaryNetNote = "";
            SummaryMargin = "";
            ResultNotes = "";
        }

        /// <summary>Third review D81, 1-36, 1-16a: what the result says a reader must be told (an account on two lines, an org outside
        /// the three, the figures their ledger rows do not explain), under the months and the org. Blank when it has nothing to say.</summary>
        public string ResultNotes
        {
            get => _resultNotes;
            private set { _resultNotes = value ?? ""; OnPropertyChanged(); OnPropertyChanged(nameof(ResultNotesVisibility)); }
        }

        private string _resultNotes = "";
        public Visibility ResultNotesVisibility => FinancialPostingPeriodLabels.VisibleWhenPresent(ResultNotes);

        /// <summary>Said where the months and the org stand, until the figures asked for are in.</summary>
        public void ShowLoading() => AsOfLabel = "Loading the figures from Deltek...";

        public void SetError(string message)
        {
            ErrorMessage = message ?? "";
            ErrorVisibility = string.IsNullOrWhiteSpace(ErrorMessage) ? Visibility.Collapsed : Visibility.Visible;
        }

        public void SetExporting(bool exporting)
        {
            _isExporting = exporting;
            OnPropertyChanged(nameof(CanExport));
        }

        public bool ReadFlipSignDefault()
        {
            var raw = _financialsOptions.PnLGlFlipSign;
            return string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(raw, "1", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(raw, "yes", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Shows a result; <paramref name="org"/> is the org it was built with (the picker may have changed since).</summary>
        public void ApplySummary(GlProfitLossService.BuildResult result, string? org)
        {
            _resultFx = result.Fx;
            _lastResult = result;
            _appliedOrg = org;
            var table = result.Table;
            var periodColumns = result.PeriodColumnNames ?? Array.Empty<string>();
            if (periodColumns.Length == 0)
            {
                // Row 10464 (fin-r2f): a result with no months has no cards; the previous load's used to stay on screen.
                ClearSummary();
                SetMaxPostedPeriod(result.MaxPostedPeriod);
                return;
            }

            decimal SumRowRange(string lineItem)
            {
                foreach (DataRow r in table.Rows)
                {
                    if (!string.Equals(Convert.ToString(r["LineItem"]), lineItem, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!string.Equals(Convert.ToString(r["RowKind"]), "GrandTotal", StringComparison.OrdinalIgnoreCase))
                        continue;
                    decimal sum = 0m;
                    foreach (var col in periodColumns)
                    {
                        if (table.Columns.Contains(col) && r[col] is decimal d)
                            sum += d;
                    }
                    return sum;
                }
                return 0m;
            }

            var revenue = SumRowRange("Total Revenue");
            var expenses = SumRowRange("Total Expenses");
            var net = SumRowRange("Net Income");
            // D82 (Codex 20 Dec): signed, so Revenue - Expenses = Net on the cards under either sign setting. Net Income is
            // income rows + expense rows, so the expense card shows -(Total Expenses).
            (SummaryRevenue, SummaryExpenses, SummaryNet, SummaryMargin) =
                PnlPresenterParts.SummaryCards(revenue, expenses, net, negateExpenses: true, revenueIsPositive: result.FlipSign);
            SummaryNetNote = GlProfitLossService.OwnDividendOf(table, periodColumns) is { } own
                ? own.LeftOut
                    // V5 (second code review): both sentences or neither; a dividend that rounds to $0 left " With it: $X." alone.
                    ? GlProfitLossService.OwnDividendLeftOutText(own.Dividend, GlProfitLossService.OwnDividendAlreadyCounted) is { Length: > 0 } leftOut ? $"{leftOut} With it: {own.OtherNet:C0}." : ""
                    : GlProfitLossService.OwnDividendIncludedText(own.Dividend, own.OtherNet)
                : "";
            SetMaxPostedPeriod(result.MaxPostedPeriod);
            AsOfLabel = $"{PnlPresenterParts.MonthsLabel(result.Periods)} {PnlPresenterParts.Basis(org, PnlFx, result.Periods)}.";
            ResultNotes = string.Join("\n", result.Notes);
        }

        private void SetMaxPostedPeriod(int? maxPostedPeriod)
        {
            MaxPostedPeriod = maxPostedPeriod;
            OnPropertyChanged(nameof(MaxPostedPeriod));
            OnPropertyChanged(nameof(PostingLagBanner));
            OnPropertyChanged(nameof(PostingLagVisibility));
        }

        string IAiContextProvider.ProviderName => "Financials (Posted GL P&L)";

        bool IAiContextProvider.HasData => _lastResult != null;

        string IAiContextProvider.BuildContext()
        {
            var result = _lastResult;
            if (result == null)
                return "";

            var sb = new StringBuilder();
            PnlPresenterParts.AppendFilters(sb, result.Periods, _appliedOrg, PnlFx);
            sb.AppendLine($"Revenue (range): {SummaryRevenue}; Expenses (range): {SummaryExpenses}; Net (range): {SummaryNet}; Margin: {SummaryMargin}.");
            if (result.MaxPostedPeriod.HasValue)
                sb.AppendLine($"Max posted GL period: {result.MaxPostedPeriod.Value}.");
            if (!string.IsNullOrWhiteSpace(PostingLagBanner))
                sb.AppendLine(PostingLagBanner);

            // Trend series (Batch 67). Same on-screen sparklines the user sees
            // — surfacing them in context lets AI answer "did GL net flip
            // negative in any month?" or "is posted revenue trending up?"
            // from the displayed data instead of writing a wide GLSummary
            // query the prompt should already know is slow. Trend arrays
            // live on the result; the Presenter caches them as _lastNetTrend
            // etc. on a sibling class but we read from the result here.
            // Third review 1-37: revenue positive and spend positive under either sign setting, not sizes with a direction.
            PnlPresenterParts.AppendPostedTrends(sb, result);
            // Third review D81, 1-36, 1-16a: what the result says a reader must be told goes to Ask with the figures.
            foreach (var note in result.Notes) sb.AppendLine(note);

            // BuildContext stays scope-only: current filters, displayed totals,
            // posting status, and on-screen trend arrays.
            return sb.ToString();
        }

        string IAiContextProvider.BuildLocalContext() => ((IAiContextProvider)this).BuildContext();
    }
}
