#nullable enable
using System;
using System.ComponentModel;
using System.Windows;
using Kor.Operations.App.Options;
using Microsoft.Extensions.DependencyInjection;

namespace Kor.Operations.PMTools
{
    public partial class HistoricalAnalyticsWindow : Window
    {
        private readonly HistoricalAnalyticsViewModel _vm = new();
        private readonly HistoricalAnalyticsService _svc;

        public HistoricalAnalyticsWindow(DeltekOdbcOptions odbcOptions)
        {
            var financialsOptions = Kor.Operations.Services.AppServices.GetOptional<FinancialsOptions>();
            _svc = new HistoricalAnalyticsService(odbcOptions ?? throw new ArgumentNullException(nameof(odbcOptions)), financialsOptions);
            InitializeComponent();
            DataContext = _vm;
            _vm.SetOptions(odbcOptions);
            _vm.PropertyChanged += OnVmPropertyChanged;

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

        private static async Task<EmployeeIdentityLinkStore.Result> LoadApprovedIdentityLinksAsync()
        {
            var empty = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var cs = Kor.Operations.Services.AppServices.Get<App.Options.DatabaseOptions>().KorTransmittalsDb;
            if (string.IsNullOrWhiteSpace(cs))
                return new EmployeeIdentityLinkStore.Result(empty, "The approved-ID list cannot be read (no KorTransmittals connection), so every Deltek ID is graded on its own.");
            try { return await new EmployeeIdentityLinkStore(cs).LoadAsync(System.Threading.CancellationToken.None); }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Approved employee ID links did not load.");
                return new EmployeeIdentityLinkStore.Result(empty, "The approved-ID list could not be read, so every Deltek ID is graded on its own and these grades are not saved.", ListUnread: true);
            }
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            _vm.IsLoading = true;
            _vm.ErrorMessage = "";
            StatusText.Text = "Loading historical data from Deltek...";
            try
            {
                // D29 (Codex 20 Dec; Ian #157824): earlier Deltek IDs are combined with a current one only through the
                // list Ian approves; same-name pairs are shown on the person's details as suggestions, never applied.
                var links = await LoadApprovedIdentityLinksAsync();
                var (rows, utilization, employeeHours, weeklyHours, employeeRates) = await _svc.LoadAsync(approvedLinks: links.Links);
                try { _vm.SetIdentityLinks(links.Links, links.Status, await _svc.SuggestIdentityLinksAsync(), links.ListUnread); }
                catch (Exception sex) { Serilog.Log.Warning(sex, "Same-name ID suggestions did not load."); _vm.SetIdentityLinks(links.Links, links.Status, null, links.ListUnread); }
                _vm.SetUtilization(utilization);
                _vm.SetEmployeeHours(employeeHours);
                _vm.SetEmployeeWeeklyHours(weeklyHours);
                _vm.SetEmployeeRates(employeeRates);
                _vm.SetRows(rows);
                HistGrid.ItemsSource = _vm.Rows;
                // D26 (Codex 20 Dec): the visible count is the filter bar's live line; this one-off text no longer
                // carries a "visible" number that later filters would leave stale.
                StatusText.Text = $"Loaded {rows.Count:N0} projects from Deltek." + (links.ListUnread ? " " + links.Status : "") + (_vm.GradeSaveStatus.Length > 0 ? " " + _vm.GradeSaveStatus : "");
                // The billable-time trend on Performance Summary (Ian 20 Dec #157085): quarterly hours, loaded after the screen
                // is up so it does not slow the first view; a failure leaves the trend at "loading", never a wrong figure.
                try
                {
                    _vm.SetQuarterlyHours(await Task.Run(() => _svc.LoadQuarterlyEmployeeHoursSync(System.Threading.CancellationToken.None)));
                    // A person's details already open get their trend card now, not on the next click (review 5797).
                    if (_vm.IsPerformanceSummaryView && EmployeeGrid.SelectedItem is EmployeeSummaryRow open)
                    {
                        try { await _vm.SetEmployeeSummaryDetail(open); UpdateDetailVisibility(); }
                        catch (Exception pex) { Serilog.Log.Warning(pex, "The open person's details did not refresh with the trend (the trend itself loaded)."); }
                    }
                }
                catch (Exception qex)
                {
                    // D36 (Codex 20 Dec): a failed trend load says so; it used to leave "loading" on screen for good.
                    Serilog.Log.Warning(qex, "Quarterly hours for the Performance Summary trend did not load.");
                    _vm.SetQuarterlyHoursFailed();
                }
            }
            catch (Exception ex)
            {
                _vm.ErrorMessage = ex.Message;
                StatusText.Text = $"Error: {ex.Message}";
            }
            finally
            {
                _vm.IsLoading = false;
            }
        }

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
            var path = await System.Threading.Tasks.Task.Run(() => GradeReviewSheet.WritePdf(person, folder, out error, dataAsOf));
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
            Kor.Operations.Services.AppServices.Get<Kor.Operations.Services.AppAiContextBuilder>().Unregister(_vm);
            base.OnClosed(e);
        }

    }
}
