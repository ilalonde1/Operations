#nullable enable
using System;
using System.ComponentModel;
using System.Windows;
using Kor.Operations.App.Options;
using Kor.Operations.App.Services;
using Kor.Operations.Core;
using Microsoft.Extensions.DependencyInjection;

namespace Kor.Operations.PMTools
{
    public partial class HistoricalAnalyticsWindow : Window
    {
        private readonly HistoricalAnalyticsViewModel _vm;
        private readonly HistoricalAnalyticsService _svc;
        /// <summary>The Deltek read behind the screen. Tests put a held one here.</summary>
        internal Func<System.Collections.Generic.IReadOnlyDictionary<string, string>?, Task<(System.Collections.Generic.List<HistoricalProjectRow> Rows, FirmUtilizationStats Utilization, System.Collections.Generic.List<EmployeeProjectHours> EmployeeHours, System.Collections.Generic.List<EmployeeWeeklyHours> WeeklyUtilization, System.Collections.Generic.List<EmployeeRate> EmployeeRates)>> ReadDeltek { get; set; }

        /// <summary>Staff grades are for the members of SecurityGroup.StaffGrades.Members (Ian 24 Dec 2026, #161023), apart from who may open
        /// Financials; with no list, or no service to ask, nobody sees one.</summary>
        public HistoricalAnalyticsWindow(DeltekOdbcOptions odbcOptions)
            : this(odbcOptions, Kor.Operations.Services.AppServices.GetOptional<IAuthorizationService>()?.IsInGroup(KnownRoles.StaffGrades) == true) { }

        internal HistoricalAnalyticsWindow(DeltekOdbcOptions odbcOptions, bool canSeeStaffGrades)
        {
            _vm = new HistoricalAnalyticsViewModel(canSeeStaffGrades);
            var financialsOptions = Kor.Operations.Services.AppServices.GetOptional<FinancialsOptions>();
            _svc = new HistoricalAnalyticsService(odbcOptions ?? throw new ArgumentNullException(nameof(odbcOptions)), financialsOptions);
            ReadDeltek = links => _svc.LoadAsync(approvedLinks: links);
            InitializeComponent();
            DataContext = _vm;
            _vm.SetOptions(odbcOptions);
            _vm.PropertyChanged += OnVmPropertyChanged;
            // Item 4 (row 10464, 21 Dec): when the Financials window's Recalculate has settled the rates, this window rereads, as PM
            // Tools does (B1). It used to keep the budgets of the earlier rates until it was closed and opened again.
            _rateOptions = odbcOptions;
            _rateOptions.BudgetRatesSettled += OnBudgetRatesSettled;

            var contextBuilder = Kor.Operations.Services.AppServices.Get<Kor.Operations.Services.AppAiContextBuilder>();
            contextBuilder.Register(_vm);
        }

        private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(HistoricalAnalyticsViewModel.SelectedRow))
            {
                if (_vm.SelectedRow != null)
                {
                    // Project selected — clear summary detail, show project detail
                    _vm.DetailMetrics.ReplaceAll(System.Array.Empty<DetailMetric>());
                    _vm.DetailTitle = "";
                    _vm.DetailSubtitle = "";
                    // Defer visibility update so DataContext binding propagates first
                    Dispatcher.BeginInvoke(UpdateDetailVisibility, System.Windows.Threading.DispatcherPriority.DataBind);
                }
                else
                {
                    // SelectedRow cleared (by filter, view change, or summary handler).
                    // If no summary detail is pending, show empty state.
                    // If a summary handler is about to populate, it will call UpdateDetailVisibility after.
                    if (_vm.DetailMetrics.Count == 0)
                        UpdateDetailVisibility();
                }
            }
            else if (e.PropertyName == nameof(HistoricalAnalyticsViewModel.GradeSaveStatus) && _vm.GradeSaveStatus.Length > 0)
            {
                StatusText.Text = _vm.GradeSaveStatus;
            }
            else if (e.PropertyName == nameof(HistoricalAnalyticsViewModel.ViewMode))
            {
                // View mode changed — clear both selections
                _vm.SelectedRow = null;
                _vm.ClearSelectedEmployee();   // no person open: the review-sheet button hides
                _vm.DetailMetrics.ReplaceAll(System.Array.Empty<DetailMetric>());
                _vm.DetailTitle = "";
                _vm.DetailSubtitle = "";
                UpdateDetailVisibility();
            }
        }

        private void UpdateDetailVisibility()
        {
            var hasProject = _vm.SelectedRow != null;
            var hasSummary = _vm.DetailMetrics.Count > 0;
            EmptyStateText.Visibility = (hasProject || hasSummary) ? Visibility.Collapsed : Visibility.Visible;
            EmptyStateText.Text = _vm.EmptyDetailText;   // Performance Summary says where to start (Ian 20 Dec, "idiot proof")
            DetailContent.Visibility = hasProject ? Visibility.Visible : Visibility.Collapsed;
            SummaryDetailContent.Visibility = (!hasProject && hasSummary) ? Visibility.Visible : Visibility.Collapsed;
        }

        private static Task<EmployeeIdentityLinkStore.Result> LoadApprovedIdentityLinksAsync()
            => EmployeeIdentityLinkStore.LoadOrExplainAsync(
                Kor.Operations.Services.AppServices.Get<App.Options.DatabaseOptions>().KorTransmittalsDb,
                ex => Serilog.Log.Warning(ex, "Approved employee ID links did not load."),
                System.Threading.CancellationToken.None);

        private readonly DeltekOdbcOptions _rateOptions;
        /// <summary>The rates and method the rows on screen were budgeted with; null before the first load.</summary>
        private (double Eng, double Draft, double Target, bool TargetMode)? _rowsRates;
        internal static (double Eng, double Draft, double Target, bool TargetMode) RatesOf(DeltekOdbcOptions o) => (o.EngRate, o.DraftRate, o.TargetBillingRate, o.UseTargetRateBudget);
        /// <summary>True when the rows on screen were budgeted at other rates than the ones now in use.</summary>
        internal static bool RatesChanged((double Eng, double Draft, double Target, bool TargetMode)? rows, DeltekOdbcOptions now) => rows is { } r && r != RatesOf(now);

        private void OnBudgetRatesSettled()
        {
            // A load in flight is left to finish: LoadAsync itself reads again when the rates moved during it (V1).
            if (!RatesChanged(_rowsRates, _rateOptions)) return;
            _ = Dispatcher.InvokeAsync(async () => { if (!_vm.IsLoading && RatesChanged(_rowsRates, _rateOptions)) await LoadAsync(reread: true); });
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e) => await LoadAsync(reread: false);

        internal async Task LoadAsync(bool reread)
        {
            _vm.IsLoading = true;
            _vm.ErrorMessage = "";
            StatusText.Text = reread ? "The budget rates changed: reading again from Deltek at the new rates..." : "Loading historical data from Deltek...";
            var rates = RatesOf(_rateOptions);
            var version = _rateOptions.RatesVersion;
            try
            {
                // D29 (Codex 20 Dec; Ian #157824): earlier Deltek IDs are combined with a current one only through the
                // list Ian approves; same-name pairs are shown on the person's details as suggestions, never applied.
                _vm.BeginLoad();   // D36: the trend of the load before does not stand while this one runs, nor if it fails
                var links = await LoadApprovedIdentityLinksAsync();
                var readAt = DateTime.Now;   // D35: the quarter a grade is saved under is that of the read, not of the save
                var (rows, utilization, employeeHours, weeklyHours, employeeRates) = await ReadDeltek(links.Links);
                try { _vm.SetIdentityLinks(links.Links, links.Status, await _svc.SuggestIdentityLinksAsync(), links.ListUnread, links.ListAbsent); }
                catch (Exception sex) { Serilog.Log.Warning(sex, "Same-name ID suggestions did not load."); _vm.SetIdentityLinks(links.Links, links.Status, null, links.ListUnread, links.ListAbsent); }
                _vm.SetUtilization(utilization);
                _vm.SetEmployeeHours(employeeHours);
                _vm.SetEmployeeWeeklyHours(weeklyHours);
                _vm.SetRows(rows, readAt);
                _rowsRates = rates;   // the rates read before the load: a change during it is read again below
                HistGrid.ItemsSource = _vm.Rows;
                // D26 (Codex 20 Dec): the visible count is the filter bar's live line; this one-off text no longer
                // carries a "visible" number that later filters would leave stale.
                StatusText.Text = $"Loaded {rows.Count:N0} projects from Deltek." + (reread ? " Read again at the new budget rates." : "") + (!links.WasRead && _vm.CanSeeStaffGrades ? " " + links.Status + " These grades are not saved." : "") + (_vm.CanSeeStaffGrades && _vm.UnknownStatusText.Length > 0 ? " " + _vm.UnknownStatusText : "") + (_vm.GradeSaveStatus.Length > 0 ? " " + _vm.GradeSaveStatus : "");
                // The hours by quarter since 2020, loaded after the screen is up so they do not slow the first view: the staff grades (their
                // value of work, #160720) and the billable-time trend (#157085) are built when they are in. A failure says so, never a wrong figure.
                if (_vm.CanSeeStaffGrades) try
                {
                    _vm.SetQuarterlyHours(await Task.Run(() => _svc.LoadQuarterlyEmployeeHoursSync(System.Threading.CancellationToken.None)));
                }
                catch (Exception qex)
                {
                    // D36 (Codex 20 Dec): a failed trend load says so; it used to leave "loading" on screen for good.
                    Serilog.Log.Warning(qex, "Quarterly hours for the Performance Summary grades and trend did not load.");
                    await _vm.SetQuarterlyHoursFailed();
                    StatusText.Text += " The hours by quarter could not be read, so there are no staff grades.";
                    UpdateDetailVisibility();
                }
            }
            catch (Exception ex)
            {
                _vm.ErrorMessage = "Analytics could not be read. Close this window and open it again to retry. " + ex.Message;   // 3-44's fault: the exception's words stood alone
                StatusText.Text = "Analytics could not be read. " + ex.Message;
                await _vm.SetQuarterlyHoursFailed();   // D36: the load is over, so the trend does not say "loading"
            }
            finally
            {
                _vm.IsLoading = false;
            }
            // V1 (second code review, 22 Dec 2026): a Recalculate that settled during this load was dropped, so the budgets, deltas
            // and accuracy stayed at the earlier rates with no warning. One more read for each time the rates move during one.
            if (!_closed && version != _rateOptions.RatesVersion) await LoadAsync(reread: true);
        }

        private bool _closed;

        private void PmGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            _vm.SetPmSummaryDetail(PmGrid.SelectedItem as PmPerformanceSummaryRow, "Project Manager");
            _vm.SelectedRow = null;
            UpdateDetailVisibility();
        }

        private void DmGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            _vm.SetPmSummaryDetail(DmGrid.SelectedItem as PmPerformanceSummaryRow, "Drafting Manager");
            _vm.SelectedRow = null;
            UpdateDetailVisibility();
        }

        private async void EmployeeGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            // Cleared before the read: a project picked while it runs must stay selected when it lands.
            _vm.SelectedRow = null;
            await _vm.SetEmployeeSummaryDetail(EmployeeGrid.SelectedItem as EmployeeSummaryRow);
            UpdateDetailVisibility();
        }

        private void FeeBandGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            _vm.SetFeeBandDetail(FeeBandGrid.SelectedItem as FeeBandSummaryRow);
            _vm.SelectedRow = null;
            UpdateDetailVisibility();
        }

        private void ConstTypeGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            _vm.SetConstructionTypeDetail(ConstTypeGrid.SelectedItem as ConstructionTypeSummaryRow);
            _vm.SelectedRow = null;
            UpdateDetailVisibility();
        }

        private void YoYGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            _vm.SetYearTrendDetail(YoYGrid.SelectedItem as YearTrendRow);
            _vm.SelectedRow = null;
            UpdateDetailVisibility();
        }

        /// <summary>The open person's review sheet (Ian 20 Dec, #157092): written to Documents\KOR Review Sheets and opened.</summary>
        private async void ReviewSheet_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.SelectedEmployee is not { } person) return;
            var folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "KOR Review Sheets");
            StatusText.Text = $"Writing {person.EmployeeName}'s review sheet...";
            string? error = null;
            var dataAsOf = _vm.LoadedAt;
            var warning = _vm.GradesMayBeSaved ? "" : _vm.IdentityLinkStatus;   // 3-3: the sheet says what the status line says
            string? path;
            ReviewSheetBtn.IsEnabled = false;   // D37: one sheet at a time
            try { path = await System.Threading.Tasks.Task.Run(() => GradeReviewSheet.WritePdf(person, folder, out error, dataAsOf, warning)); }
            finally { ReviewSheetBtn.IsEnabled = true; }
            if (path is null)
            {
                StatusText.Text = "The review sheet was not written.";
                MessageBox.Show(this, $"The review sheet was not written: {error}", "Review sheet", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            StatusText.Text = $"Review sheet saved: {path}";
            Kor.Operations.Shared.ShellOpen.Path(path);
        }

        private void HelpBtn_Click(object sender, RoutedEventArgs e)
            => new HistoricalAnalyticsHelpWindow { Owner = this, DataContext = _vm }.Show();   // the grading method binds to the view model
        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

        // The filter bar (Ian 19 Dec): a quick pick sets the filters, a tag's × removes its filter, Clear all resets them.
        private void QuickPick_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is string key) _vm.ApplyQuickPick(key);
        }
        private void ClearChip_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is string key) _vm.ClearFilter(key);
        }
        private void ClearAllFilters_Click(object sender, RoutedEventArgs e) => _vm.ClearAllFilters();

        protected override void OnClosed(EventArgs e)
        {
            _closed = true;
            _rateOptions.BudgetRatesSettled -= OnBudgetRatesSettled;
            OnClosedCore(e);
        }

        private void OnClosedCore(EventArgs e)
        {
            Kor.Operations.Services.AppServices.Get<Kor.Operations.Services.AppAiContextBuilder>().Unregister(_vm);
            base.OnClosed(e);
        }

    }
}
