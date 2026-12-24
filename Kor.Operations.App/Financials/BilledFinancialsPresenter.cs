#nullable enable
using System;
using System.Collections.Generic;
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
    internal sealed class BilledFinancialsPresenter
    {
        private readonly Func<DateTime, DateTime, string?, bool, CancellationToken, Task<BilledFinancialsResult>> _build;
        private readonly Func<string, int, string?, string?, FxRates?, CancellationToken, Task<IReadOnlyList<BilledLedgerTransaction>>> _drill;
        private readonly FinancialsOptions _financialsOptions;
        // The US dollar rule as the result on screen was converted on it (FxRates; row 10572): the words beside the figures come
        // from the result's own read, replaced by each result; before the first result the words name no rate (code review 22 Dec, M2).
        private FxRates? _resultFx;
        private FxRates PnlFx => _resultFx ?? FxRates.WithoutARead(_financialsOptions);
        private readonly DataGrid _pnlGrid;
        private readonly PnlCharts _charts;

        private CancellationTokenSource? _cts;
        private BilledFinancialsResult? _lastResult;

        public BilledFinancialsPresenter(
            BilledFinancialsService service,
            FinancialsOptions financialsOptions,
            DataGrid pnlGrid,
            Canvas netTrendCanvas,
            Polyline netTrendLine,
            Canvas revExpCanvas,
            UniformGrid netTrendLabelGrid,
            UniformGrid revExpLabelGrid,
            // Third review (D75, D79, D80, 1-17): the two reads, so a test can give its own and decide when each one ends.
            // Null: the service's.
            Func<DateTime, DateTime, string?, bool, CancellationToken, Task<BilledFinancialsResult>>? build = null,
            Func<string, int, string?, string?, FxRates?, CancellationToken, Task<IReadOnlyList<BilledLedgerTransaction>>>? drill = null)
        {
            ArgumentNullException.ThrowIfNull(service);
            _build = build ?? ((from, to, org, force, ct) => service.BuildAsync(from, to, org, force, ct));
            _drill = drill ?? ((account, period, org, section, fx, ct) => service.LoadLedgerTransactionsAsync(account, period, org, section, ct, fx));
            _financialsOptions = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));
            _pnlGrid = pnlGrid ?? throw new ArgumentNullException(nameof(pnlGrid));
            _charts = new PnlCharts(netTrendCanvas, netTrendLine, revExpCanvas, netTrendLabelGrid, revExpLabelGrid);
            ViewModel = new BilledFinancialsViewModel(_financialsOptions);
            // D78 (Codex 20 Dec): Hide zeros applies to the grid at once (it used to wait for the next load while the
            // export already used the new setting).
            ViewModel.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(BilledFinancialsViewModel.HideZeroRows) && _boundTable != null)
                    _boundTable.DefaultView.RowFilter = PnlPresenterParts.RowFilter(ViewModel.HideZeroRows);
            };
        }

        private DataTable? _boundTable;
        private int _requestId;

        /// <summary>
        /// D78 (Codex 20 Dec): the filters the result on screen was built with. Export captions and the drill use these,
        /// not the pickers, which may have been edited since without a refresh.
        /// </summary>
        public (DateTime From, DateTime To, string? Org)? AppliedFilters { get; private set; }

        /// <summary>The org and currency of the result on screen, for the drill captions.</summary>
        public string AppliedBasis => AppliedBasisFor(0);

        /// <summary>Third review 1-41: the same for the drill of one month (yyyymm), naming the rate of that month's year.</summary>
        public string AppliedBasisFor(int period) => AppliedFilters is { } a ? PnlPresenterParts.DrillBasis(a.Org, PnlFx, period) : "";

        /// <summary>The export's two dialogs; a test replaces them.</summary>
        internal Func<PnlPresenterParts.PreparedExport, Window?, string?> PickPath { get; set; } = PnlPresenterParts.AskWhereToSave;
        internal Action<Window?, string, MessageBoxImage> Say { get; set; } = PnlPresenterParts.ShowExportMessage;

        /// <summary>
        /// Third review D75: the ledger rows of one month of a line of the result on screen, read with the org the result was built
        /// with (D78) and converted at the RESULT'S OWN rates. The drill read the rates again, so a rate that changed, or a read that
        /// failed, between the grid and the drill made it miss the figure clicked. Empty when there is no result.
        /// </summary>
        public Task<IReadOnlyList<BilledLedgerTransaction>> LoadDrillAsync(string account, int period, string? section, CancellationToken ct)
            => AppliedFilters is { } applied && _lastResult is { } result
                ? _drill(account, period, applied.Org, section, result.Fx, ct)
                : Task.FromResult((IReadOnlyList<BilledLedgerTransaction>)Array.Empty<BilledLedgerTransaction>());

        public BilledFinancialsViewModel ViewModel { get; }

        public BilledFinancialsResult? CurrentResult => _lastResult;

        public async Task InitializeAsync()
        {
            var today = DateTime.Today;
            var endOfPrevMonth = new DateTime(today.Year, today.Month, 1).AddDays(-1);
            var fyStartMonth = Math.Clamp(ReadInt(_financialsOptions.FiscalYearStartMonth, 1), 1, 12);
            var startYear = endOfPrevMonth.Month >= fyStartMonth ? endOfPrevMonth.Year : endOfPrevMonth.Year - 1;

            ViewModel.FromDate = new DateTime(startYear, fyStartMonth, 1);
            ViewModel.ToDate = endOfPrevMonth;
            ViewModel.OrgFilter = (_financialsOptions.BilledDefaultOrg ?? "").Trim();
            await RefreshAsync(forceRefresh: false).ConfigureAwait(true);
        }

        public async Task RefreshAsync(bool forceRefresh)
        {
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            // D80 (Codex 20 Dec): only the newest request may write the grid, charts and buttons; an earlier one that
            // completes late is dropped.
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

                var org = string.IsNullOrWhiteSpace(ViewModel.OrgFilter) ? null : ViewModel.OrgFilter.Trim();
                // Round 1, 23: the figures of another range or org are not left on screen under the new choice while it loads.
                if (AppliedFilters != (from, to, org))
                {
                    ClearStaleData();
                    ViewModel.ShowLoading();
                }
                var result = await _build(from, to, org, forceRefresh, _cts.Token).ConfigureAwait(true);
                if (requestId != _requestId)
                    return;

                ViewModel.ApplySummary(result, org);
                BindGrid(result);
                _lastResult = result;
                AppliedFilters = (from, to, org);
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
                // Clear all stale data on failure — see GlProfitLossPresenter.ClearStaleData
                // for full rationale: without this the error banner appears alongside the
                // previous load's tile values + grid, making them look like they belong
                // to the user's current filter when they don't.
                ClearStaleData();
                ViewModel.SetError($"Unable to load Billed P&L.\n{ex.Message}");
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
            _boundTable = null;

            ViewModel.ClearSummary();

            _pnlGrid.Columns.Clear();
            _pnlGrid.ItemsSource = null;

            _charts.Show(null, null, null, null);
        }

        public void RenderCharts() => _charts.Render();

        /// <summary>
        /// Third review D79a: the workbook of the result on screen now, its rows already read; null when there is nothing to export.
        /// In Both the view makes the Billed and the posted workbook ready together, before the first dialog.
        /// </summary>
        public PnlPresenterParts.PreparedExport? PrepareExport()
        {
            var result = _lastResult;
            if (result == null || !ViewModel.CanExport)
                return null;

            // D78 (Codex 20 Dec): the caption and file name are the filters the result was BUILT with, not the pickers.
            if (AppliedFilters is not { } applied)
                return null;
            var (first, last) = PnlPresenterParts.WholeMonths(applied.From, applied.To);
            var from = first.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            var to = last.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            return new PnlPresenterParts.PreparedExport("Export Billed P&L", $"PnL_Billed_{from}_{to}.xlsx", PrepareWorkbook(result, applied, ViewModel.HideZeroRows));
        }

        /// <summary>Asks where to save a prepared workbook and writes it. The Export button is off while the file is written, and
        /// comes back on only for the load it was made from: a refresh started meanwhile keeps its own state of the button.</summary>
        public Task SaveAsync(PnlPresenterParts.PreparedExport export, Window? owner)
        {
            var request = _requestId;
            return PnlPresenterParts.SaveAsync(export, owner, PickPath, Say, exporting =>
            {
                if (request == _requestId) ViewModel.CanExport = !exporting;
            });
        }

        public Task ExportAsync(Window? owner)
            => PrepareExport() is { } export ? SaveAsync(export, owner) : Task.CompletedTask;

        /// <summary>
        /// The workbook for a result, captioned with the filters it was built with: the whole months it holds, the org and
        /// the currency. The rows are read now (Hide zeros as it is now); the returned call writes the file, off the UI
        /// thread.
        /// </summary>
        private Action<string> PrepareWorkbook(BilledFinancialsResult result, (DateTime From, DateTime To, string? Org) applied, bool hideZeros)
        {
            var export = PnlPresenterParts.BuildExportSnapshot(BuildDataTable(result), result.PeriodColumnNames, hideZeros);
            var (first, last) = PnlPresenterParts.WholeMonths(applied.From, applied.To);
            var filters = new[]
            {
                ("From", first.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                ("To", last.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                ("Org", PnlPresenterParts.OrgName(applied.Org)),
                ("Currency", PnlPresenterParts.Currency(applied.Org, PnlFx, result.Periods)),
            }.Concat(PnlPresenterParts.UnfinishedMonthFilter(result.Periods)).ToArray();
            var notes = result.Notes;
            return path => PnlPresenterParts.ExportToExcel(path, export, "Billed", filters, notes);
        }

        /// <summary>
        /// D83 (Codex 20 Dec): a comparison the grid leaves blank (no prior, zero denominator, partial window) is a blank
        /// cell in the workbook, not 0 / 0%. Used by both P&amp;L workbooks (Billed and GL).
        /// </summary>
        internal static void SetNullable(IXLCell cell, decimal? value)
        {
            if (value.HasValue)
                cell.Value = value.Value;
        }

        private void BindGrid(BilledFinancialsResult result)
        {
            _resultFx = result.Fx;
            var table = BuildDataTable(result);
            _boundTable = table;
            PnlPresenterParts.BindGrid(_pnlGrid, table, result.PeriodColumnNames, ViewModel.HideZeroRows, header: (text, _) => text);
            _charts.Show(result.NetIncomeTrendValues, result.RevenueTrendValues, result.ExpenseTrendValues, result.TrendLabels);
        }

        private DataTable BuildDataTable(BilledFinancialsResult result)
        {
            var dt = new DataTable("BilledPnL");
            dt.Columns.Add("Section", typeof(string));
            dt.Columns.Add("LineItem", typeof(string));
            dt.Columns.Add("RowKind", typeof(string));
            dt.Columns.Add("Account", typeof(string));
            dt.Columns.Add("SectionSort", typeof(int));
            dt.Columns.Add("LineSort", typeof(int));
            dt.Columns.Add("IsAllZero", typeof(bool));

            foreach (var col in result.PeriodColumnNames)
                dt.Columns.Add(col, typeof(decimal));

            dt.Columns.Add("Current", typeof(decimal));
            dt.Columns.Add("Prior", typeof(decimal));
            dt.Columns.Add("MoM", typeof(decimal));
            dt.Columns.Add("MoMPct", typeof(decimal));
            dt.Columns.Add("YTD", typeof(decimal));
            dt.Columns.Add("TTM", typeof(decimal));
            dt.Columns.Add("PctOfRevenue", typeof(decimal));

            // B9 (row 10464, 21 Dec): a month that has not begun and holds no amount on any line is blank (a dash on screen and in
            // the workbook), not $0; the label beside the totals says the months have not begun.
            var notBegun = NotBegunMonths(result, DateTime.Today);
            foreach (var line in result.Lines)
            {
                var row = dt.NewRow();
                row["Section"] = line.Section;
                row["LineItem"] = line.LineItem;
                row["RowKind"] = line.RowKind;
                row["Account"] = (object?)line.Account ?? DBNull.Value;
                row["SectionSort"] = line.SectionSort;
                row["LineSort"] = line.LineSort;
                for (var i = 0; i < result.Periods.Length; i++)
                {
                    var period = result.Periods[i];
                    row[result.PeriodColumnNames[i]] = notBegun[i] ? DBNull.Value : line.AmountsByPeriod.TryGetValue(period, out var amount) ? amount : 0m;
                }

                dt.Rows.Add(row);
            }

            ComputeExecutiveColumns(dt, result);
            return dt;
        }

        /// <summary>B9: true for each month of the result after <paramref name="today"/>'s month in which no line has an amount.</summary>
        internal static bool[] NotBegunMonths(BilledFinancialsResult result, DateTime today)
        {
            var now = (today.Year * 100) + today.Month;
            return result.Periods.Select(p => p > now && result.Lines.All(l => !l.AmountsByPeriod.TryGetValue(p, out var a) || a == 0m)).ToArray();
        }

        private void ComputeExecutiveColumns(DataTable dt, BilledFinancialsResult result)
        {
            if (result.Periods.Length == 0)
                return;

            // D77 (Codex 20 Dec): the same comparison windows as the GL P&L (one rule, GlProfitLossService.ExecutiveWindow):
            // TTM is the 12 months ending at Current, not the last 12 displayed; YTD / TTM / Prior are blank when the range
            // does not hold them, instead of a partial sum or an assumed zero prior.
            var fyStartMonth = Math.Clamp(ReadInt(_financialsOptions.FiscalYearStartMonth, 1), 1, 12);
            // Findings 4 and 5: Current is a complete month; the unfinished one keeps its own column.
            var window = GlProfitLossService.ExecutiveWindow(result.Periods, PrSummaryPeriod.LastComplete(result.MaxBilledPeriod, DateTime.Today), fyStartMonth);
            var curIdx = window.CurrentIndex;
            var priorIdx = window.PriorIndex;
            if (curIdx < 0)
            {
                // Row 10574 (22 Dec 2026): no month of the range is complete, so there is no Current to show or compare. A range of
                // months not begun read Current 0, Prior 0 and YTD 0; December to January read Current 0 and Prior -360.
                foreach (DataRow row in dt.Rows)
                    row["IsAllZero"] = result.PeriodColumnNames.All(c => ReadDecimal(row, c) == 0m);
                return;
            }
            var curCol = result.PeriodColumnNames[curIdx];
            var priorCol = priorIdx >= 0 ? result.PeriodColumnNames[priorIdx] : null;
            var revenueCurrent = FindGrandValue(dt, "Total Revenue", curCol);

            foreach (DataRow row in dt.Rows)
            {
                var cur = ReadDecimal(row, curCol);
                row["Current"] = cur;
                if (priorCol != null)
                {
                    var prior = ReadDecimal(row, priorCol);
                    var mom = cur - prior;
                    row["Prior"] = prior;
                    row["MoM"] = mom;
                    // B9: no percent on a prior month of zero or less (a loss of 100 after a loss of 50 read as +100%).
                    if (prior > 0m)
                        row["MoMPct"] = mom / prior;
                }
                if (window.YtdIndexes != null) row["YTD"] = Sum(row, window.YtdIndexes.ToList(), result.PeriodColumnNames);
                if (window.TtmIndexes != null) row["TTM"] = Sum(row, window.TtmIndexes.ToList(), result.PeriodColumnNames);
                if (GlProfitLossService.ShareOfRevenue(cur, revenueCurrent) is { } share)
                    row["PctOfRevenue"] = share;
                row["IsAllZero"] = result.PeriodColumnNames.All(c => ReadDecimal(row, c) == 0m);
            }
        }

        private static decimal FindGrandValue(DataTable dt, string lineItem, string column)
        {
            foreach (DataRow row in dt.Rows)
            {
                if (!string.Equals(Convert.ToString(row["LineItem"]), lineItem, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.Equals(Convert.ToString(row["RowKind"]), "GrandTotal", StringComparison.OrdinalIgnoreCase))
                    continue;
                return ReadDecimal(row, column);
            }

            return 0m;
        }

        private static decimal Sum(DataRow row, IReadOnlyList<int> indexes, IReadOnlyList<string> columns)
            => indexes.Sum(i => ReadDecimal(row, columns[i]));

        private static decimal ReadDecimal(DataRow row, string column)
            => row.Table.Columns.Contains(column) && row[column] is decimal value ? value : 0m;

        private static int ReadInt(string raw, int fallback)
        {
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                return value;
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.CurrentCulture, out value))
                return value;
            return fallback;
        }
    }

    internal sealed class BilledFinancialsViewModel : ObservableObject, IAiContextProvider
    {
        private readonly FinancialsOptions _financialsOptions;
        // The US dollar rule as the result on screen was converted on it (FxRates; row 10572): the words beside the figures come
        // from the result's own read, replaced by each result; before the first result the words name no rate (code review 22 Dec, M2).
        private FxRates? _resultFx;
        private FxRates PnlFx => _resultFx ?? FxRates.WithoutARead(_financialsOptions);
        private DateTime? _fromDate;
        private DateTime? _toDate;
        private string _orgFilter = "";
        private bool _hideZeroRows = true;
        private bool _canRefresh = true;
        private bool _canExport;
        private string _errorMessage = "";
        private Visibility _errorVisibility = Visibility.Collapsed;
        private string _summaryRevenue = "";
        private string _summaryExpenses = "";
        private string _summaryNet = "";
        private string _summaryMargin = "";
        private string _summaryOtherIncome = "";
        private string _reconciliationBanner = "";
        private string _asOfLabel = "";
        private Brush _reconciliationBrush = PnlPresenterParts.FrozenBrush("#FF065F46");
        private BilledFinancialsResult? _lastResult;
        private string? _appliedOrg;

        public BilledFinancialsViewModel(FinancialsOptions financialsOptions)
        {
            _financialsOptions = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));
        }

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
            get => _canExport;
            set { _canExport = value; OnPropertyChanged(); }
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

        /// <summary>The Net Income card's second line, "includes Other Income $10": Net is Revenue + Other Income -
        /// Expenses, and no card shows Other Income. Blank when it rounds to $0.</summary>
        public string SummaryOtherIncome
        {
            get => _summaryOtherIncome;
            private set { _summaryOtherIncome = value ?? ""; OnPropertyChanged(); OnPropertyChanged(nameof(SummaryOtherIncomeVisibility)); }
        }

        public Visibility SummaryOtherIncomeVisibility => FinancialPostingPeriodLabels.VisibleWhenPresent(SummaryOtherIncome);

        public string ReconciliationBanner
        {
            get => _reconciliationBanner;
            private set { _reconciliationBanner = value ?? ""; OnPropertyChanged(); OnPropertyChanged(nameof(ReconciliationVisibility)); }
        }

        public string AsOfLabel
        {
            get => _asOfLabel;
            private set { _asOfLabel = value ?? ""; OnPropertyChanged(); OnPropertyChanged(nameof(AsOfVisibility)); }
        }

        public Brush ReconciliationBrush
        {
            get => _reconciliationBrush;
            private set { _reconciliationBrush = value; OnPropertyChanged(); }
        }

        public Visibility ReconciliationVisibility => string.IsNullOrWhiteSpace(ReconciliationBanner) ? Visibility.Collapsed : Visibility.Visible;
        public Visibility AsOfVisibility => FinancialPostingPeriodLabels.VisibleWhenPresent(AsOfLabel);

        public string ReconciliationTooltip =>
            "Billed = invoices issued, which matches the accounting team's invoice register. The second figure is the same five billing accounts (4001, 4003, 4210, 4220, 4240) in Deltek's posted general ledger. " +
            // Third review 1-33b: "which is larger" was not computed; a loss on one of those accounts makes it smaller.
            "It is NOT the GL P&L tab's Total Revenue, which differs: that also holds the income accounts that are not billing (" + GlIncomeNotBilling + "). " + FinancialCaveats.AssumeLabourCostingUnderRevenue + " " +
            FinancialPostingPeriodLabels.PostedSummaryRunsBehind;

        /// <summary>The Revenue and Expenses cards' tooltips, without the labour costing assumption: it is about Posted GL (row 10707, item 6).</summary>
        public string? RevenueTooltip => FinancialMetricDefinitions.BilledCardTooltip("GlPnL_RevenuePeriod");
        public string? ExpensesTooltip => FinancialMetricDefinitions.BilledCardTooltip("GlPnL_ExpensesPeriod");

        /// <summary>The banner's name for its second figure.</summary>
        public const string PostedBillingAccountsLabel = "Same 5 billing accounts posted to GL";

        /// <summary>The GL income accounts that the Billed P&L does not hold (read live 21 Dec 2026, see the round 3 report).</summary>
        public const string GlIncomeNotBilling = "read live 21 Dec 2026: the Job Cost Variance line, which Deltek's statement table puts under Revenue and which nets labour costing accounts in the 6000s and 7000s; Dividend Income, account 4500, from KOR's own US company; Unrealized Gain and Loss, 7970.01; Interest Revenue, 8310";

        public void ClearMessages()
        {
            ErrorMessage = "";
            ErrorVisibility = Visibility.Collapsed;
        }

        public void ClearSummary()
        {
            // Ask reads the last result; after a failed load it must not still hold the earlier one's trends.
            _lastResult = null;
            SummaryOtherIncome = "";
            SummaryRevenue = "";
            SummaryExpenses = "";
            SummaryNet = "";
            SummaryNetNote = "";
            SummaryMargin = "";
            ReconciliationBanner = "";
            AsOfLabel = "";
            _ownNotes = "";
            _postedSideNotes = "";   // in Both, the posted notes of the load before stood beside "Loading the figures"
            OnPropertyChanged(nameof(ResultNotes));
            OnPropertyChanged(nameof(ResultNotesVisibility));
        }

        /// <summary>Third review 1-36, and in Both D81 and 1-16a: what the results on screen say a reader must be told, under the months
        /// and the org: the Billed result's own notes, then the posted grid's (Both shows this view model beside both grids).</summary>
        public string ResultNotes => string.Join("\n", new[] { _ownNotes, _postedSideNotes.Length == 0 ? "" : "Posted GL P&L: " + _postedSideNotes }.Where(t => t.Length > 0));
        public Visibility ResultNotesVisibility => FinancialPostingPeriodLabels.VisibleWhenPresent(ResultNotes);
        private string _ownNotes = "";
        private string _postedSideNotes = "";

        /// <summary>In Both: the notes of the posted grid shown beside this screen's; blank in Billed alone.</summary>
        public void SetPostedSideNotes(string notes)
        {
            _postedSideNotes = notes ?? "";
            OnPropertyChanged(nameof(ResultNotes));
            OnPropertyChanged(nameof(ResultNotesVisibility));
        }

        /// <summary>Said where the months and the org stand, until the figures asked for are in.</summary>
        public void ShowLoading() => AsOfLabel = "Loading the figures from Deltek...";

        public void SetError(string message)
        {
            ErrorMessage = message ?? "";
            ErrorVisibility = string.IsNullOrWhiteSpace(ErrorMessage) ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>Shows a result; <paramref name="org"/> is the org it was built with (the picker may have changed since).</summary>
        public void ApplySummary(BilledFinancialsResult result, string? org)
        {
            _resultFx = result.Fx;
            _lastResult = result;
            _appliedOrg = org;

            var revenue = SumLineRange(result, "Total Revenue");
            var expenses = SumLineRange(result, "Total Expenses");
            var net = SumLineRange(result, "Net Income");
            // D82 (Codex 20 Dec): signed, as Net Income is (Revenue + Other Income - Expenses): the Billed Total Expenses
            // is the spend, shown as it is.
            (SummaryRevenue, SummaryExpenses, SummaryNet, SummaryMargin) =
                PnlPresenterParts.SummaryCards(revenue, expenses, net, negateExpenses: false);
            var otherIncome = SumLineRange(result, "Total Other Income");
            SummaryOtherIncome = Math.Round(otherIncome) == 0m ? "" : $"includes Other Income {otherIncome:C0}";
            // Q6 (round 3): the Billed Net Income never holds the dividend; the amount of the same months and org is named.
            SummaryNetNote = GlProfitLossService.OwnDividendLeftOutText(result.Reconciliation.OwnDividend, GlProfitLossService.OwnDividendNotBilling);
            // D84 (Codex 20 Dec): the label says which whole months the report covers (a one-day range is its whole
            // month), the org and the currency; "billed through" is the last month in the range with billing.
            AsOfLabel = string.Join(" ", new[]
            {
                FinancialPostingPeriodLabels.BilledThrough(BilledThroughInRange(result)),
                PnlPresenterParts.MonthsLabel(result.Periods),
                PnlPresenterParts.Basis(org, PnlFx, result.Periods) + ".",
            }.Where(p => p.Length > 0));

            var rec = result.Reconciliation;
            var recWindow = rec.FromPeriod > 0 && rec.ToPeriod > 0
                ? $" ({PrSummaryPeriod.Label(rec.FromPeriod.ToString(CultureInfo.InvariantCulture))} - {PrSummaryPeriod.Label(rec.ToPeriod.ToString(CultureInfo.InvariantCulture))})"
                : "";
            // Q6 (round 3): "Posted to GL" read as the GL P&L's Total Revenue, which it is not: it is the five billing accounts.
            ReconciliationBanner = $"Billed (range){recWindow}: {rec.BilledRangeCad:C0} | {PostedBillingAccountsLabel}: {rec.PostedRangeCad:C0} | Δ {rec.DeltaCad:C0}";
            ReconciliationBrush = PnlPresenterParts.FrozenBrush(rec.PostedRangeCad > rec.BilledRangeCad ? "#FFB91C1C" : "#FF065F46");
            _ownNotes = string.Join("\n", result.Notes);
            OnPropertyChanged(nameof(ResultNotes));
            OnPropertyChanged(nameof(ResultNotesVisibility));
        }

        string IAiContextProvider.ProviderName => "Financials (Billed P&L)";

        bool IAiContextProvider.HasData => _lastResult != null;

        string IAiContextProvider.BuildContext()
        {
            var result = _lastResult;
            if (result == null)
                return "";

            var sb = new StringBuilder();
            // Methodology prose removed in Batch 93c - canonical methodology
            // lives in get_billed_pnl [Description] + system prompt KPI block
            // (both server-cached). BuildContext stays scope-only.
            PnlPresenterParts.AppendFilters(sb, result.Periods, _appliedOrg, PnlFx);
            sb.AppendLine($"Revenue (range): {SummaryRevenue}; Other Income (range): {SumLineRange(result, "Total Other Income"):C0}; Expenses (range): {SummaryExpenses}; Net (range): {SummaryNet} (Revenue + Other Income - Expenses); Margin: {SummaryMargin}.");
            sb.AppendLine($"Reconciliation: Billed (range) {result.Reconciliation.BilledRangeCad:C0}; Posted GL (range) {result.Reconciliation.PostedRangeCad:C0}; Delta {result.Reconciliation.DeltaCad:C0}.");
            if (result.MaxBilledPeriod.HasValue)
                sb.AppendLine($"Max billed period: {result.MaxBilledPeriod.Value}.");
            if (result.Reconciliation.MaxPostedPeriod.HasValue)
                sb.AppendLine($"Max posted GL period: {result.Reconciliation.MaxPostedPeriod.Value}.");

            // Trend series (Batch 67). Same on-screen sparklines the user sees
            // — surfacing them in context lets AI answer "is revenue rising?"
            // / "did net flip negative in any period?" from the displayed
            // data, instead of writing a wide query against LedgerAR. The
            // trend arrays live on the BilledFinancialsResult (the
            // Presenter class also caches them as _lastNetTrend etc. for
            // chart rendering, but those private fields are on a sibling
            // class — we read from the result here instead).
            PnlPresenterParts.AppendTrendBlock(sb, "Net trend", result.NetIncomeTrendValues, result.TrendLabels);
            PnlPresenterParts.AppendTrendBlock(sb, "Revenue trend", result.RevenueTrendValues, result.TrendLabels);
            PnlPresenterParts.AppendTrendBlock(sb, "Expense trend", result.ExpenseTrendValues, result.TrendLabels);
            foreach (var note in result.Notes) sb.AppendLine(note);   // third review 1-36

            // Methodology emission removed in Batch 92c — MCP get_billed_pnl
            // tool description + system prompt carry the canonical methodology
            // (LedgerAR predicate, account whitelist, FX bucketing). Cached
            // server-side after the first /ask in a 5-min window.
            return sb.ToString();
        }

        string IAiContextProvider.BuildLocalContext() => ((IAiContextProvider)this).BuildContext();

        /// <summary>The last billed month, or, when billing goes on after the range, the last month in the range with any
        /// revenue (none: null). Capping at the range's last month named a month with no billing.</summary>
        private static int? BilledThroughInRange(BilledFinancialsResult result)
        {
            if (result.MaxBilledPeriod is not { } max || result.Periods.Length == 0 || max <= result.Periods[^1])
                return result.MaxBilledPeriod;
            // Third review D84b: the last month with an invoice line, read off the rows. A month whose invoice was reversed on its own
            // account nets to 0 and was skipped by the test on the sums below, which stays for a result built without the rows.
            if (result.LastInvoicedPeriodInRange is { } invoiced)
                return invoiced;
            var billed = result.Lines
                .Where(l => l.Section == "Revenue" || l.LineItem == "Total Revenue")
                .SelectMany(l => l.AmountsByPeriod)
                .Where(a => a.Value != 0m)
                .Select(a => (int?)a.Key);
            return billed.Max();
        }

        private static decimal SumLineRange(BilledFinancialsResult result, string lineItem)
        {
            var line = result.Lines.FirstOrDefault(l => string.Equals(l.LineItem, lineItem, StringComparison.OrdinalIgnoreCase));
            if (line == null)
                return 0m;
            return line.AmountsByPeriod.Sum(kvp => kvp.Value);
        }
    }
}
