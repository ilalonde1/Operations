#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Kor.Operations.App.Options;
using Kor.Operations.Services;
using Serilog;

namespace Kor.Operations.Financials
{
    public partial class GlProfitLossView : UserControl
    {
        private readonly BilledFinancialsPresenter _billedPresenter;
        private readonly GlProfitLossPresenter _presenter;
        private readonly GlProfitLossPresenter _sideBySidePostedPresenter;
        private GlProfitLossPresenter _postedDrillPresenter = null!;
        private int _modeSwitchId;
        private int _refreshId;
        // The posted view model Ask reads now: the one of the posted grid on screen (third review D78b).
        private GlProfitLossViewModel? _askPosted;
        private bool _leftTheScreen;
        private bool _initialized;
        private bool _billedInitialized;
        private bool _postedInitialized;
        private bool _sideBySideInitialized;
        private PnlViewMode _currentMode = PnlViewMode.Billed;

        public GlProfitLossView()
            : this(
                Kor.Operations.Services.AppServices.Get<GlProfitLossService>(),
                Kor.Operations.Services.AppServices.Get<BilledFinancialsService>(),
                Kor.Operations.Services.AppServices.Get<FinancialsOptions>())
        {
        }

        public GlProfitLossView(
            GlProfitLossService glProfitLossService,
            BilledFinancialsService billedFinancialsService,
            FinancialsOptions financialsOptions)
            : this(glProfitLossService, billedFinancialsService, financialsOptions, null, null, null)
        {
        }

        /// <summary>A test gives its own reads, so it decides when each one ends (third review D80, 1-17). Null: the services'.</summary>
        internal GlProfitLossView(
            GlProfitLossService glProfitLossService,
            BilledFinancialsService billedFinancialsService,
            FinancialsOptions financialsOptions,
            Func<DateTime, DateTime, string?, bool, CancellationToken, Task<BilledFinancialsResult>>? billedBuild,
            Func<short, DateTime, DateTime, string?, bool, bool, CancellationToken, Task<GlProfitLossService.BuildResult>>? postedBuild,
            Func<CancellationToken, Task<IReadOnlyList<GlTableInfo>>>? postedTables)
        {
            InitializeComponent();
            var options = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));

            _billedPresenter = new BilledFinancialsPresenter(
                billedFinancialsService ?? throw new ArgumentNullException(nameof(billedFinancialsService)),
                options,
                PnLGrid,
                NetTrendCanvas,
                NetTrendLine,
                RevExpCanvas,
                NetTrendLabelGrid,
                RevExpLabelGrid,
                build: billedBuild);

            _presenter = new GlProfitLossPresenter(
                this,
                glProfitLossService ?? throw new ArgumentNullException(nameof(glProfitLossService)),
                options,
                PnLGrid,
                NetTrendCanvas,
                NetTrendLine,
                RevExpCanvas,
                NetTrendLabelGrid,
                RevExpLabelGrid,
                build: postedBuild,
                tables: postedTables);

            _sideBySidePostedPresenter = new GlProfitLossPresenter(
                this,
                glProfitLossService,
                options,
                PostedPnLGrid,
                // In Both the charts on screen are the Billed ones. This side draws on its own, never shown: on the shared ones, a posted
                // load starting or ending emptied or redrew the Billed charts under the Billed cards.
                new Canvas { Width = 300, Height = 100 },   // a size of their own: never laid out, they would have none to draw to
                new System.Windows.Shapes.Polyline(),
                new Canvas { Width = 300, Height = 100 },
                new System.Windows.Controls.Primitives.UniformGrid(),
                new System.Windows.Controls.Primitives.UniformGrid(),
                build: postedBuild,
                tables: postedTables);

            _postedDrillPresenter = _presenter;
            PostedPnLGrid.MouseDoubleClick += PnLGrid_MouseDoubleClick;
            // "Both" shows one Hide zeros box (the Billed one) over two grids: the posted grid and its export follow it at once.
            _billedPresenter.ViewModel.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(BilledFinancialsViewModel.HideZeroRows))
                    _sideBySidePostedPresenter.ViewModel.HideZeroRows = _billedPresenter.ViewModel.HideZeroRows;
            };

            DataContext = _billedPresenter.ViewModel;

            AppServices.GetOptional<AppAiContextBuilder>()?.Register(_billedPresenter.ViewModel);
            GiveAskTheShownPostedGrid();
            Unloaded += (_, _) =>
            {
                var builder = AppServices.GetOptional<AppAiContextBuilder>();
                builder?.Unregister(_billedPresenter.ViewModel);
                if (_askPosted is { } posted) builder?.Unregister(posted);
                _askPosted = null;
                _leftTheScreen = true;   // a load that ends after this gives Ask nothing
            };
        }

        /// <summary>Third review D78b: Ask reads the posted result that is on screen: in Both the side-by-side grid's, else the Posted
        /// tab's. The side-by-side one was never given to it. The two have one name, so the one given last is the one Ask holds.</summary>
        private void GiveAskTheShownPostedGrid()
        {
            if (_leftTheScreen) return;
            var shown = (IsSideBySideMode ? _sideBySidePostedPresenter : _presenter).ViewModel;
            if (ReferenceEquals(shown, _askPosted)) return;
            var builder = AppServices.GetOptional<AppAiContextBuilder>();
            if (_askPosted is { } before) builder?.Unregister(before);
            builder?.Register(shown);
            _askPosted = shown;
        }

        private bool IsPostedMode => PostedViewRadio.IsChecked == true;

        private bool IsSideBySideMode => SideBySideViewRadio.IsChecked == true;

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (_leftTheScreen)
            {
                // Back on the tab: Ask was told to forget both when it was left.
                _leftTheScreen = false;
                AppServices.GetOptional<AppAiContextBuilder>()?.Register(_billedPresenter.ViewModel);
                GiveAskTheShownPostedGrid();
            }
            var firstLoad = !_initialized;
            var modeBefore = GetSelectedMode();
            await _billedPresenter.InitializeAsync().ConfigureAwait(true);
            _billedInitialized = true;
            _initialized = true;
            // Third review D80b: a mode picked while Billed first loaded was thrown away (its click was ignored and Billed set over it).
            // It is opened now. On a later load of the tab the click has already been followed by ViewMode_Checked.
            if (GetSelectedMode() != modeBefore)
            {
                if (firstLoad)
                    await SwitchToTheSelectedModeAsync().ConfigureAwait(true);
                return;
            }
            BilledViewRadio.IsChecked = true;
            _currentMode = PnlViewMode.Billed;
            ApplyViewMode();
        }

        private async void ViewMode_Checked(object sender, RoutedEventArgs e)
        {
            if (!_initialized)
                return;
            await SwitchToTheSelectedModeAsync().ConfigureAwait(true);
        }

        private async Task SwitchToTheSelectedModeAsync()
        {
            // D80 (Codex 20 Dec): one mode switch at a time. Each switch is numbered; a switch overtaken by a newer click
            // stops after its await, and the presenters of the other modes are cancelled so a late completion cannot
            // write the shared grid, charts or buttons.
            var switchId = ++_modeSwitchId;
            var nextMode = GetSelectedMode();
            if (nextMode == PnlViewMode.Posted)
            {
                _billedPresenter.Cancel();
                _sideBySidePostedPresenter.Cancel();
            }
            else
            {
                _presenter.Cancel();
                if (nextMode == PnlViewMode.Billed)
                    _sideBySidePostedPresenter.Cancel();
            }

            await EnsureModeInitializedAsync(nextMode).ConfigureAwait(true);
            if (switchId != _modeSwitchId)
                return;
            CopyFilters(_currentMode, nextMode);
            _currentMode = nextMode;
            ApplyViewMode();
            await RefreshActiveAsync(forceRefresh: false).ConfigureAwait(true);
        }

        private void ApplyViewMode()
        {
            GiveAskTheShownPostedGrid();
            if (IsPostedMode)
            {
                DataContext = _presenter.ViewModel;
                BilledExpander.Header = "Posted GL P&L (from the general ledger)";
                BilledExpander.IsExpanded = true;
                BilledExpander.Visibility = Visibility.Visible;
                PostedExpander.Visibility = Visibility.Collapsed;
                // TableFilterPanel stays hidden — the presenter auto-picks the best Income
                // Statement table; users shouldn't see GLTable internals in the toolbar.
                FlipSignCheckBox.Visibility = Visibility.Visible;
                ReconciliationPanel.Visibility = Visibility.Collapsed;
                PostedLagPanel.Visibility = _presenter.ViewModel.PostingLagVisibility;
                PnLGrid.MouseDoubleClick -= BilledPnLGrid_MouseDoubleClick;
                PnLGrid.MouseDoubleClick -= PnLGrid_MouseDoubleClick;
                PnLGrid.MouseDoubleClick += PnLGrid_MouseDoubleClick;
                _presenter.RenderCharts();
                return;
            }

            DataContext = _billedPresenter.ViewModel;
            // "Both": the cards and charts above the grids are the Billed ones, and the posted grid carries its own months,
            // org, currency and "GL posted through" notice (its unposted months read $0).
            BilledExpander.Header = IsSideBySideMode
                ? "Billed P&L (from invoices). The cards and charts above are Billed."
                : "Billed P&L (from invoices)";
            ShowThePostedSidesWords();
            BilledExpander.Visibility = Visibility.Visible;
            // D79 (Codex 20 Dec): "Both" shows both grids open; it used to start with both collapsed.
            BilledExpander.IsExpanded = true;
            PostedExpander.Visibility = IsSideBySideMode ? Visibility.Visible : Visibility.Collapsed;
            PostedExpander.IsExpanded = IsSideBySideMode;
            FlipSignCheckBox.Visibility = Visibility.Collapsed;
            ReconciliationPanel.Visibility = _billedPresenter.ViewModel.ReconciliationVisibility;
            PostedLagPanel.Visibility = Visibility.Collapsed;
            PnLGrid.MouseDoubleClick -= PnLGrid_MouseDoubleClick;
            PnLGrid.MouseDoubleClick -= BilledPnLGrid_MouseDoubleClick;
            PnLGrid.MouseDoubleClick += BilledPnLGrid_MouseDoubleClick;
            _billedPresenter.RenderCharts();
        }

        /// <summary>In Both, the words of the posted grid: its heading, and its notes above both grids.</summary>
        private void ShowThePostedSidesWords(string loading = "")
        {
            var posted = _sideBySidePostedPresenter.ViewModel;
            PostedExpander.Header = string.Join(" ",
                // Third review D78a: the sign the posted grid was built with; its box is not on show in Both.
                new[] { "Posted GL P&L (from the general ledger).", loading, posted.PostingLagBanner, posted.AsOfLabel, _sideBySidePostedPresenter.SignNote }.Where(t => t.Length > 0));
            // Third review D81: the posted grid's own notes stand above both grids, named as its.
            _billedPresenter.ViewModel.SetPostedSideNotes(IsSideBySideMode ? posted.ResultNotes : "");
        }

        private void SyncFiltersFromActive()
        {
            if (IsPostedMode)
            {
                _billedPresenter.ViewModel.FromDate = _presenter.ViewModel.FromDate;
                _billedPresenter.ViewModel.ToDate = _presenter.ViewModel.ToDate;
                _billedPresenter.ViewModel.OrgFilter = _presenter.ViewModel.OrgFilter;
                _billedPresenter.ViewModel.HideZeroRows = _presenter.ViewModel.HideZeroRows;
                _sideBySidePostedPresenter.ViewModel.FromDate = _presenter.ViewModel.FromDate;
                _sideBySidePostedPresenter.ViewModel.ToDate = _presenter.ViewModel.ToDate;
                _sideBySidePostedPresenter.ViewModel.OrgFilter = _presenter.ViewModel.OrgFilter;
                _sideBySidePostedPresenter.ViewModel.HideZeroRows = _presenter.ViewModel.HideZeroRows;
                // D79 (Codex 20 Dec): the side-by-side posted grid follows the posted sign setting.
                _sideBySidePostedPresenter.ViewModel.FlipSign = _presenter.ViewModel.FlipSign;
                return;
            }

            _presenter.ViewModel.FromDate = _billedPresenter.ViewModel.FromDate;
            _presenter.ViewModel.ToDate = _billedPresenter.ViewModel.ToDate;
            _presenter.ViewModel.OrgFilter = _billedPresenter.ViewModel.OrgFilter;
            _presenter.ViewModel.HideZeroRows = _billedPresenter.ViewModel.HideZeroRows;
            _sideBySidePostedPresenter.ViewModel.FromDate = _billedPresenter.ViewModel.FromDate;
            _sideBySidePostedPresenter.ViewModel.ToDate = _billedPresenter.ViewModel.ToDate;
            _sideBySidePostedPresenter.ViewModel.OrgFilter = _billedPresenter.ViewModel.OrgFilter;
            _sideBySidePostedPresenter.ViewModel.HideZeroRows = _billedPresenter.ViewModel.HideZeroRows;
            _sideBySidePostedPresenter.ViewModel.FlipSign = _presenter.ViewModel.FlipSign;
        }

        private void CopyFilters(PnlViewMode fromMode, PnlViewMode toMode)
        {
            if (fromMode == toMode)
                return;

            if (fromMode == PnlViewMode.Posted && toMode != PnlViewMode.Posted)
            {
                _billedPresenter.ViewModel.FromDate = _presenter.ViewModel.FromDate;
                _billedPresenter.ViewModel.ToDate = _presenter.ViewModel.ToDate;
                _billedPresenter.ViewModel.OrgFilter = _presenter.ViewModel.OrgFilter;
                _billedPresenter.ViewModel.HideZeroRows = _presenter.ViewModel.HideZeroRows;
                return;
            }

            if (fromMode != PnlViewMode.Posted && toMode == PnlViewMode.Posted)
            {
                _presenter.ViewModel.FromDate = _billedPresenter.ViewModel.FromDate;
                _presenter.ViewModel.ToDate = _billedPresenter.ViewModel.ToDate;
                _presenter.ViewModel.OrgFilter = _billedPresenter.ViewModel.OrgFilter;
                _presenter.ViewModel.HideZeroRows = _billedPresenter.ViewModel.HideZeroRows;
            }
        }

        private PnlViewMode GetSelectedMode()
        {
            if (PostedViewRadio.IsChecked == true)
                return PnlViewMode.Posted;
            if (SideBySideViewRadio.IsChecked == true)
                return PnlViewMode.SideBySide;
            return PnlViewMode.Billed;
        }

        private async Task RefreshActiveAsync(bool forceRefresh)
        {
            // A mode switch during any of these loads leaves the screen to the newer mode's own refresh: this one stops, so
            // it neither starts the other grid's load nor writes its error on the new screen.
            // Third review D80a, 1-17: and a newer refresh in the same mode does the same. Only mode changes were numbered, so in Both a
            // refresh overtaken while Billed loaded went on to start its own posted load and to write over the newer one.
            var switchId = _modeSwitchId;
            var refreshId = ++_refreshId;
            bool Overtaken() => switchId != _modeSwitchId || refreshId != _refreshId;
            await EnsureModeInitializedAsync(_currentMode).ConfigureAwait(true);
            if (Overtaken())
                return;
            SyncFiltersFromActive();
            if (IsPostedMode)
            {
                await _presenter.RefreshAsync(forceRefresh).ConfigureAwait(true);
            }
            else if (IsSideBySideMode)
            {
                // 1-17: the posted grid of the load before leaves the screen now, not after the Billed one is in: the two grids and the
                // cards are never of two loads.
                _sideBySidePostedPresenter.Cancel();
                ShowThePostedSidesWords("It loads after the Billed P&L.");
                await _billedPresenter.RefreshAsync(forceRefresh).ConfigureAwait(true);
                if (Overtaken())
                    return;
                // 1-17b: the one Refresh button of Both is the Billed one's, and it came back on while Posted still loaded.
                _billedPresenter.ViewModel.CanRefresh = false;
                try
                {
                    await _sideBySidePostedPresenter.RefreshAsync(forceRefresh).ConfigureAwait(true);
                }
                finally
                {
                    if (!Overtaken())
                        _billedPresenter.ViewModel.CanRefresh = true;
                }
                if (Overtaken())
                    return;
                // D79 (Codex 20 Dec): the screen shows the Billed view model, so a posted failure was invisible. Show it.
                var postedError = _sideBySidePostedPresenter.ViewModel.ErrorMessage;
                if (!string.IsNullOrWhiteSpace(postedError))
                {
                    var billedError = _billedPresenter.ViewModel.ErrorMessage;
                    _billedPresenter.ViewModel.SetError(string.IsNullOrWhiteSpace(billedError)
                        ? "Posted GL P&L: " + postedError
                        : billedError + "\nPosted GL P&L: " + postedError);
                }
            }
            else
            {
                await _billedPresenter.RefreshAsync(forceRefresh).ConfigureAwait(true);
            }

            if (Overtaken())
                return;
            ApplyViewMode();
        }

        private async Task EnsureModeInitializedAsync(PnlViewMode mode)
        {
            if (!_billedInitialized)
            {
                await _billedPresenter.InitializeAsync().ConfigureAwait(true);
                _billedInitialized = true;
            }

            // Third review 1-17a: the first time, the defaults only. The caller copies the filters of the screen being left and loads
            // once; a load here showed the default 12 months and org until that one was in.
            if (mode == PnlViewMode.Posted && !_postedInitialized)
            {
                _presenter.SetDefaultFilters();
                _postedInitialized = true;
            }

            if (mode == PnlViewMode.SideBySide && !_sideBySideInitialized)
            {
                _sideBySidePostedPresenter.SetDefaultFilters();
                _sideBySideInitialized = true;
            }
        }

        private async void RefreshBtn_Click(object sender, RoutedEventArgs e)
        {
            await RefreshActiveAsync(forceRefresh: true).ConfigureAwait(true);
        }

        private void MetricDictionaryBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var win = new FinancialMetricDictionaryWindow { Owner = Window.GetWindow(this) };
                win.ShowDialog();
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to open Financial metric dictionary.");
            }
        }

        private void NetTrendCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (IsPostedMode)
                _presenter.RenderCharts();
            else
                _billedPresenter.RenderCharts();
        }

        private void RevExpCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (IsPostedMode)
                _presenter.RenderCharts();
            else
                _billedPresenter.RenderCharts();
        }

        private async void ExportBtn_Click(object sender, RoutedEventArgs e)
        {
            if (IsPostedMode)
            {
                await _presenter.ExportAsync(Window.GetWindow(this)).ConfigureAwait(true);
                return;
            }

            if (IsSideBySideMode)
            {
                // D79 (Codex 20 Dec): "Both" exports both, each to its own named workbook (PnL_Billed_..., PnL_GL_...).
                // The button is enabled by the Billed result; it used to write only the posted one.
                // With no posted result to export, say so first instead of writing one file of the two in silence.
                if (_sideBySidePostedPresenter.CurrentResult == null)
                {
                    MessageBox.Show(
                        Window.GetWindow(this) ?? Application.Current?.MainWindow,
                        "The Posted GL P&L is still loading or could not be loaded, so only the Billed P&L will be exported (PnL_Billed_...). The posted workbook (PnL_GL_...) will not be written.",
                        "Financials — Export To Excel",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    await _billedPresenter.ExportAsync(Window.GetWindow(this)).ConfigureAwait(true);
                    return;
                }

                // Third review D79a: both workbooks are made ready before the first dialog. A refresh while the first was being saved used
                // to empty the second, and the posted file was not written, in silence.
                var billedExport = _billedPresenter.PrepareExport();
                var postedExport = _sideBySidePostedPresenter.PrepareExport();
                if (billedExport is not null) await _billedPresenter.SaveAsync(billedExport, Window.GetWindow(this)).ConfigureAwait(true);
                if (postedExport is not null) await _sideBySidePostedPresenter.SaveAsync(postedExport, Window.GetWindow(this)).ConfigureAwait(true);
                return;
            }

            await _billedPresenter.ExportAsync(Window.GetWindow(this)).ConfigureAwait(true);
        }

        private enum PnlViewMode
        {
            Billed,
            Posted,
            SideBySide
        }

        private void BilledPnLGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (PnLGrid.SelectedItem is not DataRowView rowView)
                return;
            if (!IsDataGridRowDoubleClick(e))
                return;

            var row = rowView.Row;
            var rowKind = Convert.ToString(row["RowKind"]) ?? string.Empty;
            if (!string.Equals(rowKind, "Detail", StringComparison.OrdinalIgnoreCase))
                return;

            var account = row.Table.Columns.Contains("Account") && row["Account"] is string a
                ? a
                : string.Empty;
            if (string.IsNullOrWhiteSpace(account))
                return;

            var lineItem = Convert.ToString(row["LineItem"]) ?? string.Empty;
            // Section ("Revenue" / "Expenses" / "Other Income") restricts the drilldown
            // to the same ledger sources the section's total uses, so Σ rows ties out.
            var section = row.Table.Columns.Contains("Section")
                ? Convert.ToString(row["Section"]) ?? string.Empty
                : string.Empty;
            var result = _billedPresenter.CurrentResult;
            if (result == null || result.PeriodColumnNames == null || result.PeriodColumnNames.Length == 0)
                return;

            var periods = BilledPeriodRows(row, account, result.PeriodColumnNames, result.Periods);
            var title = $"{lineItem} - Period Breakdown";
            var subtitle = BilledPeriodSubtitle(row, result.PeriodColumnNames, _billedPresenter.AppliedBasis);
            ShowDrilldownWindow(
                title,
                subtitle,
                periods,
                onRowDoubleClick: pr => _ = ExecuteBilledDrilldownAsync(lineItem, section, pr));
        }

        /// <summary>The line over a Billed line's months. A range with no figure in any month (none begun) has no total: the grid's dash, not $0.</summary>
        internal static string BilledPeriodSubtitle(DataRow row, string[] columns, string basis)
        {
            var figures = columns.Select(c => ReadNullable(row, c)).Where(v => v.HasValue).Select(v => v!.Value).ToList();
            return $"Range total {FigureOrDash(figures.Count == 0 ? null : figures.Sum())} | {basis} | Double-click a month to see invoices/transactions";
        }

        /// <summary>The line over a posted line's months. Current is the grid's cell: a dash when no month of the range is complete, not $0.
        /// No YTD in the grid (the range does not reach back to the fiscal year's start): none here either.</summary>
        internal static string PostedPeriodSubtitle(decimal? current, decimal? ytd, string basis)
            => $"Current {FigureOrDash(current)} | {(ytd is { } y ? $"YTD {y:C0} | " : "")}{basis} | Double-click a month to drill into supporting entries";

        private static string FigureOrDash(decimal? amount) => amount?.ToString("C0", CultureInfo.CurrentCulture) ?? PnlPresenterParts.NoFigure;

        /// <summary>The months of a Billed line's breakdown, from the cells of its grid row.</summary>
        internal static List<BilledPeriodRow> BilledPeriodRows(DataRow row, string account, string[] columns, int[] periods)
            => columns.Select((col, i) => new BilledPeriodRow(account, PnlPresenterParts.MonthHeading(col), i < periods.Length ? periods[i] : 0, ReadNullable(row, col))).ToList();

        private async Task ExecuteBilledDrilldownAsync(string lineItem, string section, BilledPeriodRow periodRow)
        {
            if (periodRow.PeriodInt <= 0 || string.IsNullOrWhiteSpace(periodRow.Account))
                return;

            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                // D78 (Codex 20 Dec): drill with the org the grid was built with, not an edited-but-not-refreshed picker; D75 (third
                // review): and at the grid's own rates.
                if (_billedPresenter.AppliedFilters is null)
                    return;
                var basis = _billedPresenter.AppliedBasisFor(periodRow.PeriodInt);
                var detail = await _billedPresenter.LoadDrillAsync(periodRow.Account, periodRow.PeriodInt, section, CancellationToken.None).ConfigureAwait(true);

                if (detail == null || detail.Count == 0)
                {
                    MessageBox.Show(
                        Window.GetWindow(this) ?? Application.Current?.MainWindow,
                        NoRowsText("No supporting transactions were found for this account and period.", periodRow.AmountRaw),
                        "Financials — Billed P&L Drilldown",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }

                var rows = detail
                    .Select(d => new BilledLedgerDisplayRow(d))
                    .ToList();
                var total = detail.Sum(d => d.Amount);
                var title = $"{lineItem} - {periodRow.PeriodLabel}";
                ShowDrilldownWindow(title, BilledDrillSubtitle(detail.Count, total, periodRow.AmountRaw, basis), rows);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    Window.GetWindow(this) ?? Application.Current?.MainWindow,
                    $"Unable to load supporting transactions.\n{ex.Message}",
                    "Financials — Billed P&L Drilldown",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        /// <summary>Third review 1-18c: the line over a Billed month's ledger rows. The rows are a second read of Deltek, so they are compared
        /// with the figure they were opened from, to the cent, and a difference is said (it gave the rows' own total only).</summary>
        internal static string BilledDrillSubtitle(int entries, decimal total, decimal figure, string basis)
            => Math.Abs(total - figure) < 0.01m
                ? $"{entries:N0} grouped entries | Total {total:C0} | {basis}"
                : $"{entries:N0} grouped entries | Total {total:C2} | The figure this was opened from is {figure:C2}: a difference of {figure - total:C2} NOT EXPLAINED by these entries. Refresh, then open the month again | {basis}";

        /// <summary>Third review 1-16d: the message of a month with no ledger rows. When the grid holds a figure for the month, the message
        /// says that figure is not explained; it said only that no rows were found.</summary>
        internal static string NoRowsText(string none, decimal figure)
            => figure == 0m ? none : $"{none} The grid holds {figure:C2} for this month, so that figure is NOT EXPLAINED by any ledger row.";

        internal sealed class BilledPeriodRow
        {
            [Browsable(false)]
            public string Account { get; }
            public string Period { get; }
            public string Amount { get; }
            [Browsable(false)]
            public string PeriodLabel { get; }
            [Browsable(false)]
            public int PeriodInt { get; }
            [Browsable(false)]
            public decimal AmountRaw { get; }

            /// <param name="amount">Null for a month the grid leaves blank (not begun): a dash here too (V4, second code review).</param>
            public BilledPeriodRow(string account, string periodLabel, int period, decimal? amount)
            {
                Account = account ?? string.Empty;
                PeriodLabel = periodLabel ?? string.Empty;
                PeriodInt = period;
                Period = periodLabel ?? string.Empty;
                Amount = amount?.ToString("C0", CultureInfo.CurrentCulture) ?? PnlPresenterParts.NoFigure;
                AmountRaw = amount ?? 0m;
            }
        }

        private sealed class BilledLedgerDisplayRow
        {
            public string Source { get; }
            public string Date { get; }
            [DisplayName("Document")]   // row 10571, item 12: the heading was the property's name
            public string DocumentNo { get; }
            public string Counterparty { get; }
            public string Account { get; }
            public string Description { get; }
            public string Amount { get; }
            public int Entries { get; }

            public BilledLedgerDisplayRow(BilledLedgerTransaction t)
            {
                Source = t.Source ?? "";
                Date = t.TransDate.HasValue
                    ? t.TransDate.Value.ToString("yyyy-MM-dd", CultureInfo.CurrentCulture)
                    : "";
                DocumentNo = t.DocumentNo ?? "";
                Counterparty = t.Counterparty ?? "";
                Account = t.Account ?? "";
                Description = t.Description ?? "";
                Amount = t.Amount.ToString("C0", CultureInfo.CurrentCulture);
                Entries = t.EntryCount;
            }
        }

        private void PnLGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            // D79 (Codex 20 Dec): the side-by-side posted grid drills too (it had no handler); the drill reads the
            // presenter of the grid that was clicked.
            if (sender is not DataGrid grid || grid.SelectedItem is not DataRowView rowView)
                return;
            _postedDrillPresenter = ReferenceEquals(grid, PostedPnLGrid) ? _sideBySidePostedPresenter : _presenter;

            if (!IsDataGridRowDoubleClick(e))
                return;

            var row = rowView.Row;
            var rowKind = Convert.ToString(row["RowKind"]) ?? string.Empty;
            var lineItem = Convert.ToString(row["LineItem"]) ?? string.Empty;
            var section = Convert.ToString(row["Section"]) ?? string.Empty;

            if (string.Equals(rowKind, "SectionTotal", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(rowKind, "GrandTotal", StringComparison.OrdinalIgnoreCase))
            {
                var contributors = ContributorRows(rowKind, lineItem, section, row["SectionSort"] as int?);
                if (contributors.Count == 0)
                    return;

                var title = $"{GlProfitLossService.ShownLineItem(row)} Breakdown";
                var ownRevenue = _postedDrillPresenter.CurrentResult is { } shown ? OtherNetsRevenueNote(shown, lineItem) : "";
                var subtitle = $"{contributors.Count:N0} contributing line items{ownRevenue} | {_postedDrillPresenter.AppliedBasis}";
                ShowDrilldownWindow(title, subtitle, contributors);
                return;
            }

            if (string.Equals(rowKind, "Detail", StringComparison.OrdinalIgnoreCase))
            {
                var periods = BuildPeriodRows(row);
                if (periods.Count == 0)
                    return;

                var current = ReadNullable(row, "Current");
                var title = $"{lineItem} Period Breakdown";
                var subtitle = PostedPeriodSubtitle(current, ReadNullable(row, "YTD"), _postedDrillPresenter.AppliedBasis);
                ShowDrilldownWindow(
                    title,
                    subtitle,
                    periods,
                    onRowDoubleClick: periodRow => _ = ExecuteDrilldownAsync(periodRow));
            }
        }

        // D16 (row 2451): the one hit test, shared.
        private static bool IsDataGridRowDoubleClick(MouseButtonEventArgs e) => Kor.Operations.Shared.DataGridHitTest.IsRowClick(e);

        private static bool IsOwnDividendRow(DataRow r) => r["LineGroupCode"] is short code && GlProfitLossService.IsOwnDividendLine(code);

        /// <summary>The revenue the second net row (with, or without, the dividend) is a share of; null for every other row.</summary>
        private static decimal? OtherNetsRevenue(GlProfitLossService.BuildResult result, string lineItem)
        {
            if (lineItem is not (GlProfitLossService.NetWithOwnDividend or GlProfitLossService.NetWithoutOwnDividend)) return null;
            // Row 10571, item 15: with no complete month in the range the totals hold no Current figure (the cells are dashes). A
            // missing figure read as 0, so the drill said "% Rev is of $0" above dashes. No figure, no revenue to be a share of.
            decimal? Total(string line) => result.Table.Rows.Cast<DataRow>()
                .Where(r => Convert.ToString(r["RowKind"]) == "GrandTotal" && Convert.ToString(r["LineItem"]) == line)
                .Select(r => ReadNullable(r, "Current")).FirstOrDefault();
            return Total("Total Revenue") is { } revenue && Total(lineItem) is { } otherNet && Total("Net Income") is { } net
                ? GlProfitLossService.RevenueOnTheOtherNetsBasis(revenue, otherNet, net) : null;
        }

        /// <summary>The part of the second net row's drill subtitle that says what its % Rev is a share of; empty for every other row.</summary>
        internal static string OtherNetsRevenueNote(GlProfitLossService.BuildResult result, string lineItem)
            => lineItem is not (GlProfitLossService.NetWithOwnDividend or GlProfitLossService.NetWithoutOwnDividend) ? ""
                : OtherNetsRevenue(result, lineItem) is { } revenue ? $" | % Rev is of {revenue:C0}, the revenue on this row's basis"
                : " | % Rev is not shown: no month in the range is complete";

        private List<PnLContributorRow> BuildContributorRows(string rowKind, string lineItem, string section)
            => ContributorRows(rowKind, lineItem, section, null);

        /// <summary>The lines a total adds. Third review 1-19a: a section is its name AND its place in the statement
        /// (<paramref name="sectionSort"/>), as the service groups its totals (AddSectionTotals): by the name alone, the total of one of
        /// two sections of one name listed the lines of both. Null: by the name (the callers that have no row).</summary>
        private List<PnLContributorRow> ContributorRows(string rowKind, string lineItem, string section, int? sectionSort)
        {
            var result = _postedDrillPresenter.CurrentResult;
            if (result == null)
                return new List<PnLContributorRow>();

            var detailRows = result.Table.Rows.Cast<DataRow>()
                .Where(r => string.Equals(Convert.ToString(r["RowKind"]), "Detail", StringComparison.OrdinalIgnoreCase))
                .ToList();

            // D81 (Codex 20 Dec): the grand-total drill lists the lines the total actually counts (the service tags each
            // with its bucket by group type), not lines whose section NAME contains "revenue" / "expense".
            string BucketOf(DataRow r)
                => r.Table.Columns.Contains(GlProfitLossService.TotalBucketColumn)
                    ? Convert.ToString(r[GlProfitLossService.TotalBucketColumn]) ?? string.Empty
                    : string.Empty;

            // The second net row is a share of the revenue on its own basis (GlProfitLossService.RevenueOnTheOtherNetsBasis), so its lines are too:
            // as shares of Total Revenue they added up to another percent in a month with a dividend.
            var ownBasis = OtherNetsRevenue(result, lineItem);
            decimal? Share(DataRow r) => ownBasis is { } revenue ? GlProfitLossService.ShareOfRevenue(ReadDecimal(r, "Current"), revenue, result.FlipSign) : ReadNullable(r, "PctOfRevenue");

            IEnumerable<DataRow> src = detailRows;
            if (string.Equals(rowKind, "SectionTotal", StringComparison.OrdinalIgnoreCase))
            {
                src = detailRows.Where(r => string.Equals(Convert.ToString(r["Section"]) ?? string.Empty, section, sectionSort is null ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                                            && (sectionSort is null || (r["SectionSort"] is int sort ? sort : 0) == sectionSort));
            }
            else if (string.Equals(rowKind, "GrandTotal", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(lineItem, "Total Revenue", StringComparison.OrdinalIgnoreCase))
                    src = detailRows.Where(r => BucketOf(r) == "Income");
                else if (string.Equals(lineItem, "Total Expenses", StringComparison.OrdinalIgnoreCase))
                    src = detailRows.Where(r => BucketOf(r) == "Expense");
                else if (string.Equals(lineItem, GlProfitLossService.NetWithOwnDividend, StringComparison.Ordinal))
                    // Q6 (round 3): the lines Net Income counts, and the dividend line it leaves out.
                    src = detailRows.Where(r => BucketOf(r) is "Income" or "Expense" || IsOwnDividendRow(r));
                else if (string.Equals(lineItem, GlProfitLossService.NetWithoutOwnDividend, StringComparison.Ordinal))
                {
                    // Net Income, less the dividend its statement line holds.
                    static decimal? Neg(decimal? v) => v is decimal d ? -d : null;
                    var net = result.Table.Rows.Cast<DataRow>().Where(r => Convert.ToString(r["RowKind"]) == "GrandTotal" && Convert.ToString(r["LineItem"]) == "Net Income")
                        .Select(r => new PnLContributorRow("Net Income", ReadNullable(r, "Current"), ReadNullable(r, "Prior"), ReadNullable(r, "YTD"), ReadNullable(r, "TTM"), Share(r)));
                    var less = detailRows.Where(IsOwnDividendRow)
                        .Select(r => new PnLContributorRow("Less: " + Convert.ToString(r["LineItem"]), Neg(ReadNullable(r, "Current")), Neg(ReadNullable(r, "Prior")), Neg(ReadNullable(r, "YTD")), Neg(ReadNullable(r, "TTM")), Neg(Share(r))));
                    return net.Concat(less).ToList();
                }
                else
                    src = detailRows.Where(r => BucketOf(r) is "Income" or "Expense");
            }

            return src
                .Select(r => new PnLContributorRow(
                    lineItem: Convert.ToString(r["LineItem"]) ?? string.Empty,
                    current: ReadNullable(r, "Current"),
                    prior: ReadNullable(r, "Prior"),
                    ytd: ReadNullable(r, "YTD"),
                    ttm: ReadNullable(r, "TTM"),
                    pctRev: Share(r)))
                .OrderByDescending(r => Math.Abs(r.CurrentRaw))
                .ToList();
        }

        private List<PnLPeriodAmountRow> BuildPeriodRows(DataRow row)
        {
            var result = _postedDrillPresenter.CurrentResult;
            if (result == null || result.PeriodColumnNames == null || result.PeriodColumnNames.Length == 0)
                return new List<PnLPeriodAmountRow>();
            return PostedPeriodRows(row, result.PeriodColumnNames, result.Periods);
        }

        /// <summary>The months of a GL line's breakdown, from the cells of its grid row.</summary>
        internal static List<PnLPeriodAmountRow> PostedPeriodRows(DataRow row, string[] columns, int[] periods)
        {
            var rows = new List<PnLPeriodAmountRow>(columns.Length);
            var lineItem = Convert.ToString(row["LineItem"]) ?? string.Empty;
            var lineGroupCode = row.Table.Columns.Contains("LineGroupCode") && row["LineGroupCode"] is short s ? (short?)s : null;
            for (var i = 0; i < columns.Length; i++)
            {
                var periodCol = columns[i];
                var period = i < periods.Length ? periods[i] : 0;
                var amount = ReadNullable(row, periodCol);
                rows.Add(new PnLPeriodAmountRow(lineItem, PnlPresenterParts.MonthHeading(periodCol), period, lineGroupCode, amount));
            }
            return rows;
        }

        private static decimal ReadDecimal(DataRow row, string col) => ReadNullable(row, col) ?? 0m;

        /// <summary>A comparison the grid leaves blank (Prior, YTD, TTM, % of revenue the range does not hold) is null, not 0.</summary>
        private static decimal? ReadNullable(DataRow row, string col)
            => row.Table.Columns.Contains(col) && row[col] is decimal d ? d : null;

        /// <summary>The breakdown windows' grid, its columns made from the row type's properties. (22 Dec 2026: WPF pays no attention
        /// to [Browsable(false)], so PeriodLabel, PeriodInt and AmountRaw stood beside Period and Amount, AmountRaw with a 0 where
        /// the Amount is a dash. A property so marked now makes no column, and [DisplayName] is the heading.)</summary>
        internal static DataGrid DrilldownGrid(System.Collections.IEnumerable rows)
        {
            var grid = new DataGrid
            {
                AutoGenerateColumns = true,
                IsReadOnly = true,
                CanUserAddRows = false,
                CanUserDeleteRows = false,
                CanUserReorderColumns = false,
                CanUserResizeRows = false,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                Margin = new Thickness(0, 8, 0, 0)
            };
            grid.AutoGeneratingColumn += (_, e) =>
            {
                if (e.PropertyDescriptor is not PropertyDescriptor property) return;
                if (property.IsBrowsable) e.Column.Header = property.DisplayName;
                else e.Cancel = true;
                // Row 10707, F6: a date read "11/30/2026 12:00:00 AM" and an amount "34200.00". Written as the Billed rows write them; the
                // column still sorts on the date or the amount.
                if (e.Column is DataGridTextColumn { Binding: System.Windows.Data.Binding binding } column)
                {
                    if (e.PropertyType == typeof(DateTime?) || e.PropertyType == typeof(DateTime)) binding.StringFormat = "yyyy-MM-dd";
                    else if (e.PropertyType == typeof(decimal))
                    {
                        binding.StringFormat = "C0";
                        column.ElementStyle = RightAligned();
                    }
                }
            };
            grid.ItemsSource = rows;
            return grid;
        }

        private static Style RightAligned()
        {
            var style = new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
            style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(2, 0, 6, 0)));
            return style;
        }

        private void ShowDrilldownWindow<T>(string title, string subtitle, IReadOnlyList<T> rows, Action<T>? onRowDoubleClick = null)
            => DrilldownWindow(Window.GetWindow(this), title, subtitle, rows, onRowDoubleClick).ShowDialog();

        /// <summary>The width a ledger list (its columns from Source to Posted) needs; the short lists keep the narrower window.</summary>
        internal const double LedgerDrillWidth = 1280;

        internal static Window DrilldownWindow<T>(Window? owner, string title, string subtitle, IReadOnlyList<T> rows, Action<T>? onRowDoubleClick)
        {
            var grid = DrilldownGrid(rows);
            var columns = TypeDescriptor.GetProperties(typeof(T)).Cast<PropertyDescriptor>().Count(p => p.IsBrowsable);
            if (onRowDoubleClick != null)
            {
                grid.MouseDoubleClick += (_, e) =>
                {
                    if (!IsDataGridRowDoubleClick(e))
                        return;
                    if (grid.SelectedItem is T item)
                        onRowDoubleClick(item);
                };
            }

            var panel = new Grid { Margin = new Thickness(12) };
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            panel.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold
            });

            var subtitleBlock = new TextBlock
            {
                Text = subtitle,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#64748B"))
            };
            Grid.SetRow(subtitleBlock, 1);
            panel.Children.Add(subtitleBlock);

            Grid.SetRow(grid, 2);
            panel.Children.Add(grid);

            var closeBtn = new Button
            {
                Content = "Close",
                MinWidth = 90,
                Margin = new Thickness(0, 10, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                IsDefault = true
            };
            Grid.SetRow(closeBtn, 3);
            panel.Children.Add(closeBtn);

            var win = new Window
            {
                Title = "Line Item Details",
                Owner = owner,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = columns >= 8 ? LedgerDrillWidth : 900,
                Height = 620,
                MinWidth = 760,
                MinHeight = 460,
                Content = panel,
                Background = Application.Current?.TryFindResource("App.Background") as Brush ?? Brushes.White
            };
            closeBtn.Click += (_, __) => win.Close();
            return win;
        }

        private async Task ExecuteDrilldownAsync(PnLPeriodAmountRow periodRow)
        {
            try
            {
                await OpenPeriodDetailDrilldownAsync(periodRow);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to open period detail drilldown");
            }
        }

        private async Task OpenPeriodDetailDrilldownAsync(PnLPeriodAmountRow row)
        {
            // D78 (Codex 20 Dec): drill with the table, org and sign the grid was built with, not the edited pickers.
            if (row == null || row.LineGroupCode == null || row.Period <= 0 || _postedDrillPresenter.AppliedFilters is null)
                return;

            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                var basis = _postedDrillPresenter.AppliedBasisFor(row.Period);
                var detail = await _postedDrillPresenter.LoadDrillAsync(row.LineGroupCode.Value, row.Period, CancellationToken.None).ConfigureAwait(true);

                if (detail == null || detail.Count == 0)
                {
                    MessageBox.Show(
                        Window.GetWindow(this) ?? Application.Current?.MainWindow,
                        NoRowsText("No supporting transaction rows were found for this line item and period.", row.AmountRaw),
                        "Financials — P&L Drilldown",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }

                // B7 (row 10464): the cell is the posted GL line; the ledger rows it does not hold yet are marked and totalled.
                var tie = GlProfitLossService.TieToPostedLine(detail, row.AmountRaw);
                var title = $"{row.LineItem} - {row.PeriodLabel}";
                var subtitle = $"{tie.Summary} | {basis}";
                ShowDrilldownWindow(title, subtitle, tie.Rows);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    Window.GetWindow(this) ?? Application.Current?.MainWindow,
                    $"Unable to load supporting transaction rows.\n{ex.Message}",
                    "Financials — P&L Drilldown",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        private sealed class PnLContributorRow
        {
            [DisplayName("Line Item")]
            public string LineItem { get; }
            public string Current { get; }
            public string Prior { get; }
            public string YTD { get; }
            public string TTM { get; }
            [DisplayName("% Rev")]
            public string PercentOfRevenue { get; }

            [Browsable(false)]
            public decimal CurrentRaw { get; }

            /// <param name="current">Null when the grid's Current is blank (no complete month in the range): a dash here too.</param>
            public PnLContributorRow(string lineItem, decimal? current, decimal? prior, decimal? ytd, decimal? ttm, decimal? pctRev)
            {
                LineItem = lineItem ?? string.Empty;
                CurrentRaw = current ?? 0m;
                Current = FigureOrDash(current);
                Prior = prior?.ToString("C0", CultureInfo.CurrentCulture) ?? "";
                YTD = ytd?.ToString("C0", CultureInfo.CurrentCulture) ?? "";
                TTM = ttm?.ToString("C0", CultureInfo.CurrentCulture) ?? "";
                PercentOfRevenue = pctRev is { } share ? PercentText.Of(share, "P1") : "";
            }
        }

        internal sealed class PnLPeriodAmountRow
        {
            [Browsable(false)]
            public string LineItem { get; }
            [DisplayName("Period")]
            public string PeriodLabel { get; }
            public string Amount { get; }
            [Browsable(false)]
            public int Period { get; }
            [Browsable(false)]
            public short? LineGroupCode { get; }
            [Browsable(false)]
            public decimal AmountRaw { get; }

            /// <param name="amount">Null for a month the grid leaves blank (not begun): a dash here too (V4, second code review).</param>
            public PnLPeriodAmountRow(string lineItem, string periodLabel, int period, short? lineGroupCode, decimal? amount)
            {
                LineItem = lineItem ?? string.Empty;
                PeriodLabel = periodLabel ?? string.Empty;
                Period = period;
                LineGroupCode = lineGroupCode;
                // K1 (round 3): never set, so every drill was told its posted line was $0.
                AmountRaw = amount ?? 0m;
                Amount = amount?.ToString("C0", CultureInfo.CurrentCulture) ?? PnlPresenterParts.NoFigure;
            }
        }
    }
}
