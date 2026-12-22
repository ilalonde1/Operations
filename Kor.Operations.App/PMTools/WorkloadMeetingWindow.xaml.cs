#nullable enable
using System;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using Kor.Operations.App.Options;
using Kor.Operations.App.PMTools;
using Kor.Operations.Financials;

namespace Kor.Operations.PMTools
{
    internal partial class WorkloadMeetingWindow : Window, IPmToolsReloadParticipant
    {
        private readonly PmToolsViewModel _vm;
        private readonly WorkloadMeetingPanelViewModel _meetingPanel;
        // N1 (row 2451): the window's own token, cancelled on close - the hot-list toggle's 30 s wait and
        // the deadline read use it. Reloads have the view model's coordinator and their own tokens.
        private readonly CancellationTokenSource _closingCts = new();
        private bool _isSyncingMeetingPriorities;

        // Round 52d/52e: both VMs are singletons and this window is transient —
        // every handler subscribed to their events must be stored and
        // unsubscribed in Window_Closing or each open/close cycle leaks the
        // window (audit T1.001 class). Worse than memory: a leaked window's
        // sync handler keeps mutating the shared PmProjectRows under ITS OWN
        // _isSyncingMeetingPriorities guard, so a live window's priority
        // ComboBoxes see those mutations as user edits and fire phantom
        // UpsertPriorityFromUiAsync calls.
        private PropertyChangedEventHandler? _meetingPanelPropertyChangedHandler;
        private System.Collections.Specialized.NotifyCollectionChangedEventHandler? _currentProjectsChangedHandler;
        private Action<string, string>? _projectNotesUpdatedHandler;

        // Round 38a: both VMs now arrive from DI as singletons so the upcoming
        // PM Tools window split can share them across two windows. EngRate /
        // DraftRate / TargetBilling are applied in AppModule's VM factory, no
        // longer here. Ctor is `internal` because PmToolsViewModel is internal
        // (its members reference internal types like BulkObservableCollection
        // and PmProjectRow). DI's ActivatorUtilities calls internal ctors in
        // the same assembly without trouble.
        internal WorkloadMeetingWindow(PmToolsViewModel vm, WorkloadMeetingPanelViewModel meetingPanel)
        {
            _vm = vm ?? throw new ArgumentNullException(nameof(vm));
            _meetingPanel = meetingPanel ?? throw new ArgumentNullException(nameof(meetingPanel));
            InitializeComponent();
            DataContext = _vm;

            // Round 52: hand the meeting VM to the column-visibility proxy.
            // DataGrid columns live outside the visual tree, so Meeting Mode
            // bindings reach IsMeetingMode through this Freezable instead of
            // ElementName/RelativeSource.
            ((Kor.Operations.Converters.BindingProxy)Resources["MeetingPanelProxy"]).Data = _meetingPanel;
            ((Kor.Operations.Converters.BindingProxy)Resources["PmToolsProxy"]).Data = _vm;   // row 2434: PM column hides when grouped by PM

            var contextBuilder = Kor.Operations.Services.AppServices.Get<Kor.Operations.Services.AppAiContextBuilder>();
            contextBuilder.Register(_vm);

            // Row 2437 (Jim 27 Nov): switching Meeting view / $ Detail no longer opens or closes the
            // sections; BuildPmGroups keeps whichever were open across every rebuild.
            _meetingPanelPropertyChangedHandler = (_, e) =>
            {
                if (e.PropertyName is nameof(WorkloadMeetingPanelViewModel.CurrentProjects)
                                    or nameof(WorkloadMeetingPanelViewModel.SelectedMeeting))
                    SyncMeetingPrioritiesToRows();
            };
            _meetingPanel.PropertyChanged += _meetingPanelPropertyChangedHandler;
            _currentProjectsChangedHandler = (_, _) => SyncMeetingPrioritiesToRows();
            _meetingPanel.CurrentProjects.CollectionChanged += _currentProjectsChangedHandler;

            // Round 52f (review finding 4): mirror notes edits from any surface
            // (board, grid, orphan panel) onto the matching grid row. The
            // sync guard stops the row's TextChanged from echoing the
            // programmatic write back as a user edit; same-value sets no-op in
            // the MeetingNotes setter, so the grid-originated echo is inert.
            _projectNotesUpdatedHandler = (wbs1, notes) =>
            {
                var row = _vm.ProjectRows.FirstOrDefault(r => string.Equals(r.Wbs1, wbs1, StringComparison.OrdinalIgnoreCase));
                if (row == null) return;
                _isSyncingMeetingPriorities = true;
                try { row.MeetingNotes = notes; }
                finally { _isSyncingMeetingPriorities = false; }
            };
            _meetingPanel.ProjectNotesUpdated += _projectNotesUpdatedHandler;
        }

        public WorkloadMeetingPanelViewModel MeetingPanel => _meetingPanel;

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            _ = PmToolsWindowHeader.ApplyAsync(HeaderBar, _vm, "Workload Meeting");
            // C01/N2: every reload of the shared view model - this window's or PM Capacity's Refresh -
            // puts the meeting's priorities and the deadlines back on the new rows.
            _vm.AddReloadParticipant(this);
            _meetingPanel.ShowDraftingDetail = _vm.GroupByDraftingManager || _vm.GroupByDrafter;   // both VMs outlive the window
            LoadRecentDraftersInBackground();
            // Row 2437 (Jim 27 Nov): open with every section closed - including when the singleton VM
            // still holds the groups a previous window left open. Rebuilds keep this state.
            _vm.CollapseAllSections();

            await _meetingPanel.LoadAsync();
            // Spec R17: start the staff-directory email read now so "Email the report" does not wait on it.
            _ = EmployeeEmails().ContinueWith(t => Serilog.Log.Warning(t.Exception, "Workload Meeting: background email read failed."),
                                              TaskContinuationOptions.OnlyOnFaulted);
            await ReloadAsync(forceRefresh: false);
        }

        /// <summary>
        /// Row 2437 / C01 (row 2451): opening the window, Refresh and both scope buttons all go through
        /// the view model's ONE reload (PmToolsViewModel.ReloadAsync), where the newest request wins and
        /// the priorities, the group build and the one deadline read happen once, for the request that
        /// completes (this window's <see cref="IPmToolsReloadParticipant"/> steps). The listings' scroll
        /// position is put back here, only by the request that completed.
        /// </summary>
        private async Task ReloadAsync(bool forceRefresh)
        {
            // Superseded: the newer one restores. The restore is queued after the rebuilt groups have laid out,
            // or the offset is clamped to the old extent (WorkloadMeetingWindowFlow tests the decision, not the layout).
            await WorkloadMeetingWindowFlow.ReloadKeepingScrollAsync(
                () => ListingsScroll.VerticalOffset,
                () => _vm.ReloadAsync(forceRefresh),
                offset => Dispatcher.BeginInvoke(new Action(() => ListingsScroll.ScrollToVerticalOffset(offset)),
                                                 System.Windows.Threading.DispatcherPriority.Loaded));
        }

        void IPmToolsReloadParticipant.OnRowsLoaded() => SyncMeetingPrioritiesToRows();

        async Task IPmToolsReloadParticipant.AfterGroupsBuiltAsync(CancellationToken ct)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _closingCts.Token);
            _jobNames.TryAgain();   // a reload may retry names a failed read left out
            await LoadDeadlinesAsync(linked.Token);
        }

        // Round 1, 22: names, PMs and drafting managers of the meeting's jobs that are not in the grid (off the hot list,
        // or no longer active), read by job number.
        private readonly MeetingJobNames _jobNames = new((wbs1s, ct) =>
            Kor.Operations.Services.AppServices.Get<FinancialsService>().GetJobNamesAsync(wbs1s, ct));

        // async-void OK: started from the grid-loaded step on the UI thread with nothing to await it; MeetingJobNames.ReadAsync
        // catches its own read failures and says them in Error, and a closing window cancels it.
        private async void ReadMissingJobNames(System.Collections.Generic.IReadOnlyDictionary<string, PmProjectRow> inGrid)
        {
            // Not before the grid has loaded: until then every job would look missing.
            if (!_vm.HasLoaded && _vm.ErrorMessage.Length == 0) return;
            var missing = _meetingPanel.CurrentProjects.Select(p => p.Wbs1).Where(w => !inGrid.ContainsKey(w)).ToList();
            if (await _jobNames.ReadAsync(missing, _closingCts.Token) && !_closingCts.IsCancellationRequested)
                SyncMeetingPrioritiesToRows();
        }

        private async void RefreshBtn_Click(object sender, RoutedEventArgs e) => await ReloadAsync(forceRefresh: true);

        // Spec R2/R4: next deadline per project from Deltek Projects_Deadlines, for the top list.
        // A failed read leaves every prioritised project under "No deadline in Deltek" and says why.
        private async Task LoadDeadlinesAsync(CancellationToken ct)
        {
            try
            {
                var svc = Kor.Operations.Services.AppServices.Get<FinancialsService>();
                var deadlines = await svc.GetDeadlinesAsync(ct);
                _meetingPanel.SetDeadlines(deadlines);
            }
            catch (OperationCanceledException)
            {
                return;   // superseded or closing: the newer reload reads and syncs
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Workload Meeting: Deltek deadline read failed.");
                _meetingPanel.SetDeadlines(null, "Could not read deadlines from Deltek: " + ex.Message);
            }
            // Row 2433: the top list and every grid row take the new map in one pass.
            SyncMeetingPrioritiesToRows();
        }

        private async void DeleteMeetingBtn_Click(object sender, RoutedEventArgs e)
        {
            var meeting = _meetingPanel.SelectedMeeting;
            if (meeting == null) return;

            var label = meeting.MeetingDate.ToString("MMM d, yyyy");
            var result = MessageBox.Show(
                this,
                $"Delete the meeting from {label} and all its priority data?\n\nThis cannot be undone.",
                "PM Tools — Delete Meeting",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes) return;

            await _meetingPanel.DeleteMeetingAsync();
            SyncMeetingPrioritiesToRows();
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
        private void KpiDictionaryBtn_Click(object sender, RoutedEventArgs e)
            => new Financials.FinancialMetricDictionaryWindow { Owner = this }.Show();
        // Staff Utilization and Analytics & Insights launchers were relocated to the
        // Financials window (sensitive-data access centralized there).

        private async void ScopeWatchlist_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.ShowWatchlistOnly) return;
            _vm.ShowWatchlistOnly = true;
            await ReloadAsync(forceRefresh: true);
        }

        private async void ScopeAllActive_Click(object sender, RoutedEventArgs e)
        {
            if (!_vm.ShowWatchlistOnly) return;
            _vm.ShowWatchlistOnly = false;
            await ReloadAsync(forceRefresh: true);
        }

        private void PhaseAll_Click(object sender, RoutedEventArgs e) => _vm.SelectedPhase = "All";
        private void PhaseSD_Click(object sender, RoutedEventArgs e) => _vm.SelectedPhase = "SD";
        private void PhaseDD_Click(object sender, RoutedEventArgs e) => _vm.SelectedPhase = "DD";
        private void PhaseCD_Click(object sender, RoutedEventArgs e) => _vm.SelectedPhase = "CD";
        private void PhaseCA_Click(object sender, RoutedEventArgs e) => _vm.SelectedPhase = "CA";
        private void SortByFee_Click(object sender, RoutedEventArgs e) => _vm.PmGroupSortMode = 0;
        private void SortByUnbilled_Click(object sender, RoutedEventArgs e) => _vm.PmGroupSortMode = 3;
        private void SortByName_Click(object sender, RoutedEventArgs e) => _vm.PmGroupSortMode = 1;
        private void SortByAtRisk_Click(object sender, RoutedEventArgs e) => _vm.PmGroupSortMode = 2;

        // Spec R10: clicking it again re-sorts, picking up priorities set since the last sort
        // (priority edits deliberately do not re-sort, so the list does not jump mid-meeting).
        private void SortByPrioritisedUnbilled_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.IsSortPrioritisedUnbilled) _vm.RebuildPmGroups();
            else _vm.PmGroupSortMode = 4;
        }

        // Spec R14: the drafters' pass - the same lists, grouped by drafting manager.
        private void GroupByPm_Click(object sender, RoutedEventArgs e)
        {
            _vm.GroupByDraftingManager = false;
            _vm.GroupByDrafter = false;
            _meetingPanel.ShowDraftingDetail = false;
        }

        private void GroupByDraftingManager_Click(object sender, RoutedEventArgs e)
        {
            _vm.GroupByDraftingManager = true;
            _meetingPanel.ShowDraftingDetail = true;   // spec R15: draft budget / remaining visible for the drafters
        }

        // Ian 27 Nov: the drafters' pass by person, from who booked drafting hours in the last 4 weeks.
        private async void GroupByDrafter_Click(object sender, RoutedEventArgs e)
        {
            _meetingPanel.ShowDraftingDetail = true;
            if (_recentDraftersTask is null || _recentDraftersTask.IsFaulted) LoadRecentDraftersInBackground();
            await WorkloadMeetingWindowFlow.GroupByDrafterAsync(_vm, () => _recentDraftersTask!);
        }

        private Task<System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Generic.IReadOnlyList<string>>>? _recentDraftersTask;

        private void LoadRecentDraftersInBackground()
        {
            _recentDraftersTask = Kor.Operations.Services.AppServices.Get<FinancialsService>()
                .GetRecentDraftersAsync(PmToolsViewModel.RecentDraftersDays, CancellationToken.None);
            _ = _recentDraftersTask.ContinueWith(t => Serilog.Log.Warning(t.Exception, "Workload Meeting: background drafters read failed."),
                                                 TaskContinuationOptions.OnlyOnFaulted);
        }

        private void ProjectGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is not DataGrid { SelectedItem: PmProjectRow row } || !Kor.Operations.Shared.DataGridHitTest.IsRowClick(e))
                return;

            // Interactive columns (Hotlist 0, Priority 1, Notes 2) — don't treat
            // their double-click as a row open. Pre-Round-52 this only excluded
            // index 0; the comment claimed Priority but Hotlist holds that slot.
            if (Kor.Operations.Shared.DataGridHitTest.ClickedCell(e)?.Column.DisplayIndex is 0 or 1 or 2)
                return;

            var win = new Financials.ProjectFinancialDetailWindow(row.Source) { Owner = this };
            win.Show();
        }

        // Round 48: PmGroupExpand_Click was accidentally stripped by the
        // PowerShell-driven legacy-template extraction (adjacent one-liner
        // Show*CapacityRisk_Click methods threw off the brace-depth counter
        // and ate the next multi-line method). Restored to match legacy.
        private void PmGroupExpand_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: PmGroupViewModel group })
                group.IsExpanded = !group.IsExpanded;
        }




        private async void ExportPmGroupsBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!_vm.CanExportPmGroups) return;

            var sfd = new SaveFileDialog
            {
                Title = "Export PM Groups",
                Filter = "Excel Workbook|*.xlsx",
                FileName = $"PmGroups_{DateTime.Now:yyyyMMdd}.xlsx",
                AddExtension = true,
                OverwritePrompt = true,
            };
            if (sfd.ShowDialog(this) != true) return;

            _vm.SetExporting(true);
            try
            {
                var path = sfd.FileName;
                var groups = _vm.PmGroups.ToList();
                var byDm = _vm.GroupByDraftingManager;
                var byDrafter = _vm.GroupByDrafter;
                var basis = _vm.GroupsExportBasis;
                await WorkloadMeetingWindowFlow.ExportThenOpenAsync(
                    () => Task.Run(() => PmToolsExportService.ExportPmGroups(path, groups, basis, byDm, byDrafter)),
                    () => OpenExportedWorkbook(path),
                    ShowExportFailed);
            }
            finally
            {
                _vm.SetExporting(false);
            }
        }

        // Spec R17: the end-of-meeting report as an UNSENT Outlook draft to the PMs and drafting
        // managers of the prioritised jobs. Built from the meeting's prioritised rows (the top
        // list's source), so the grid filters do not change it. Jim reviews and presses Send.
        // Emails are read from the staff directory (opportunities.BdStaff) once, in the background,
        // when the window opens (R17: the Deltek read this replaced took 20-30 s with nothing on
        // screen, Ian 26 Nov 17:2x). The click awaits it only if it has not finished yet.
        private Task<System.Collections.Generic.IReadOnlyDictionary<string, string>>? _employeeEmailsTask;

        private Task<System.Collections.Generic.IReadOnlyDictionary<string, string>> EmployeeEmails()
            => _employeeEmailsTask ??= LoadEmployeeEmailsAsync();

        // Staff directory table (opportunities.BdStaff), not Deltek: a local read (Ian 27 Nov).
        private static async Task<System.Collections.Generic.IReadOnlyDictionary<string, string>> LoadEmployeeEmailsAsync()
        {
            var staff = await Kor.Operations.Services.AppServices.Get<Kor.Opportunities.Data.Crm.IBdStaffDirectory>()
                .GetAllAsync(CancellationToken.None).ConfigureAwait(false);
            return WorkloadMeetingReport.EmailsByName(staff);
        }

        private async void EmailReportBtn_Click(object sender, RoutedEventArgs e)
        {
            var meeting = _meetingPanel.SelectedMeeting;
            if (meeting == null || sender is not Button button) return;

            var originalContent = button.Content;
            button.IsEnabled = false;
            button.Content = "Preparing the email...";
            Mouse.OverrideCursor = Cursors.Wait;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                await WorkloadMeetingWindowFlow.DraftReportAsync(_meetingPanel.ReportRefusal,
                    () => OpenReportDraftAsync(meeting, button, clock),
                    reason => MessageBox.Show(this, reason, "Email the report", MessageBoxButton.OK, MessageBoxImage.Warning));
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Workload Meeting: could not open the report in Outlook after {Ms} ms.", clock.ElapsedMilliseconds);
                MessageBox.Show(this, "Could not open the report in Outlook: " + ex.Message, "Email the report",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                Mouse.OverrideCursor = null;
                button.Content = originalContent;
                button.IsEnabled = true;
            }
        }

        private async Task OpenReportDraftAsync(Kor.Operations.Data.WorkloadMeeting meeting, Button button, System.Diagnostics.Stopwatch clock)
        {
                var jobs = _meetingPanel.PriorityProjects.ToList().Select(p =>
                {
                    // The top list's own row: its name, PM and drafting manager are the grid's, or read for a job outside it.
                    return new WorkloadMeetingReport.Job(
                        p.Wbs1, p.ProjectName, p.Priority, p.PmName, p.DraftingManagerName,
                        p.NextDeadline?.Date, p.NextDeadline?.What ?? "", p.Notes);
                }).ToList();

                var emailsByName = (System.Collections.Generic.IReadOnlyDictionary<string, string>)
                    new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var directoryRead = true;
                try
                {
                    emailsByName = await EmployeeEmails();
                }
                catch (Exception ex)
                {
                    _employeeEmailsTask = null;   // try again next click
                    directoryRead = false;
                    Serilog.Log.Warning(ex, "Workload Meeting: employee email read failed; report opens with no recipients.");
                }
                var emailMs = clock.ElapsedMilliseconds;

                var (emails, unmatched) = WorkloadMeetingReport.Recipients(jobs, emailsByName);
                var html = WorkloadMeetingReport.Html(meeting.MeetingDate, DateTime.Today, _meetingPanel.LookAheadWeeks,
                                                      jobs, _meetingPanel.MeetingNotes, unmatched, directoryRead);
                var to = string.Join("; ", emails);
                var subject = WorkloadMeetingReport.Subject(meeting.MeetingDate);
                button.Content = "Opening Outlook...";
                await Task.Run(() => Kor.Operations.App.BusinessDevelopment.Director.OutlookDraft.OpenHtml(to, subject, html)).ConfigureAwait(true);
                Serilog.Log.Information("Workload Meeting: report draft opened; emails ready at {EmailMs} ms, Outlook open at {TotalMs} ms, {To} recipients.",
                    emailMs, clock.ElapsedMilliseconds, emails.Count);
        }

        private async void ExportMeetingBtn_Click(object sender, RoutedEventArgs e)
        {
            var meeting = _meetingPanel.SelectedMeeting;
            if (meeting == null)
                return;

            // Round 1, 23: the rows are another scope's until its load is in.
            if (_vm.FiguresVisibility != Visibility.Visible)
            {
                MessageBox.Show(this, "The projects are not loaded yet, so there is nothing to export. " + _vm.DataStateMessage,
                    "PM Tools — Export To Excel", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Warn the user if any filter is active — the export only includes visible projects.
            var warning = WorkloadMeetingWindowFlow.ExportFilterWarning(WorkloadMeetingWindowFlow.ActiveExportFilters(
                _vm.ShowWatchlistOnly, _vm.SelectedPhase, _vm.SelectedConstructionType, _vm.ShowMyProjectsOnly, _vm.ProjectSearchText));
            if (warning != null)
            {
                var result = MessageBox.Show(this, warning, "PM Tools — Export Filters Active",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (result != MessageBoxResult.Yes)
                    return;
            }

            var sfd = new SaveFileDialog
            {
                Title = "Export Workload Meeting",
                Filter = "Excel Workbook|*.xlsx",
                FileName = WorkloadMeetingWindowFlow.MeetingExportFileName(meeting.MeetingDate),
                AddExtension = true,
                OverwritePrompt = true,
            };

            if (sfd.ShowDialog(this) != true)
                return;

            var dateLabel = WorkloadMeetingWindowFlow.MeetingDateLabel(meeting.MeetingDate);
            var priorityByWbs1 = WorkloadMeetingWindowFlow.PriorityByWbs1(_meetingPanel.PriorityProjects.ToList());

            var groups = _vm.PmGroups.ToList();
            var notes = _meetingPanel.MeetingNotes ?? string.Empty;
            var basis = _vm.GroupsExportBasis;
            var path = sfd.FileName;

            await WorkloadMeetingWindowFlow.ExportThenOpenAsync(
                () => Task.Run(() => PmToolsExportService.ExportMeeting(path, dateLabel, groups, priorityByWbs1, notes, basis)),
                () => OpenExportedWorkbook(path),
                ShowExportFailed);
        }

        private void ShowExportFailed(Exception ex)
            => MessageBox.Show(this, $"Export failed:\n{ex.Message}", "PM Tools — Export To Excel", MessageBoxButton.OK, MessageBoxImage.Error);

        // Row 2441 (Jim 27 Nov): the saved workbook opens, instead of an "Export completed." box.
        private void OpenExportedWorkbook(string path)
        {
            var message = WorkloadMeetingWindowFlow.OpenSavedWorkbook(path);
            if (message != null)
                MessageBox.Show(this, message, "PM Tools — Export To Excel", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private async void Window_Closing(object? sender, CancelEventArgs e)
        {
            Kor.Operations.Services.AppServices.Get<Kor.Operations.Services.AppAiContextBuilder>().Unregister(_vm);
            _vm.RemoveReloadParticipant(this);
            // Round 52d/52e: detach every handler from the singleton VMs so the
            // closed window isn't kept alive and its handlers stop firing.
            if (_meetingPanelPropertyChangedHandler != null)
            {
                _meetingPanel.PropertyChanged -= _meetingPanelPropertyChangedHandler;
                _meetingPanelPropertyChangedHandler = null;
            }
            if (_currentProjectsChangedHandler != null)
            {
                _meetingPanel.CurrentProjects.CollectionChanged -= _currentProjectsChangedHandler;
                _currentProjectsChangedHandler = null;
            }
            if (_projectNotesUpdatedHandler != null)
            {
                _meetingPanel.ProjectNotesUpdated -= _projectNotesUpdatedHandler;
                _projectNotesUpdatedHandler = null;
            }
            _closingCts.Cancel();
            try
            {
                // Small yield so any in-flight priority ComboBox SelectionChanged can reach UpsertPriorityFromUiAsync
                // before we start the flush. Without this, a change made <600ms before close can be lost.
                await Task.Delay(100).ConfigureAwait(true);
                using var flushCts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(5));
                await _meetingPanel.ForceSaveAllAsync(flushCts.Token);
            }
            catch (Exception ex) { Serilog.Log.Warning(ex, "Failed to save meeting data on window close."); }
            // Round 38a: meetingPanel is a Singleton in DI now, so the DI
            // container disposes it on app shutdown. Disposing here would kill
            // the VM for any other window (chooser, future Workload Meeting /
            // PM Capacity windows) that still wants to use it.
        }

        // The grid's rows by WBS1, for the top list's names and the report. Round 52g: a duplicate
        // WBS1 in the Deltek snapshot must not crash the window; first occurrence wins.
        private System.Collections.Generic.Dictionary<string, PmProjectRow> ProjectsByWbs1()
        {
            var projects = new System.Collections.Generic.Dictionary<string, PmProjectRow>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in _vm.ProjectRows) projects.TryAdd(r.Wbs1, r);
            return projects;
        }

        private void SyncMeetingPrioritiesToRows()
        {
            _isSyncingMeetingPriorities = true;
            try
            {
                // Round 52g (review finding 10): tolerant builds — CurrentProjects
                // is DB-unique on (MeetingId, Wbs1) but ProjectRows relies on an
                // unenforced Deltek snapshot invariant; a duplicate Wbs1 must not
                // crash the window. First occurrence wins.
                var lookup = new System.Collections.Generic.Dictionary<string, (int Priority, string Notes)>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in _meetingPanel.CurrentProjects)
                    lookup.TryAdd(p.Wbs1, (p.Priority, p.Notes ?? string.Empty));
                foreach (var row in _vm.ProjectRows)
                {
                    // Row 2433: the next deliverable, from the deadline map read once per window.
                    row.NextDeadline = _meetingPanel.NextDeadlineFor(row.Wbs1);
                    row.PastNotCompletedCount = _meetingPanel.PastNotCompletedFor(row.Wbs1);
                    var hasMeetingRow = lookup.TryGetValue(row.Wbs1, out var m);
                    row.MeetingPriority = hasMeetingRow ? m.Priority : 0;
                    row.MeetingNotes = hasMeetingRow ? m.Notes : string.Empty;
                }

                // The top list's rows are built in ONE place, the meeting VM, named from the grid rows.
                var projects = ProjectsByWbs1();
                _meetingPanel.RefreshPriorityProjects(wbs1 =>
                    projects.TryGetValue(wbs1, out var proj) ? (proj.Name, proj.Pm, proj.DraftingManager) : _jobNames.For(wbs1));
                ReadMissingJobNames(projects);
                _meetingPanel.JobNamesError = _jobNames.Error;   // after it: with nothing left to read it ends an old failure at once
                _meetingPanel.JobNamesReading = _jobNames.Reading;

                // Spec R9: refresh each group's prioritised totals in place (no rebuild, no jump).
                foreach (var group in _vm.PmGroups)
                    group.RecomputePrioritised();
            }
            finally
            {
                _isSyncingMeetingPriorities = false;
            }
        }

        // D03 (row 2451): the toggle is HotlistToggle, shared with the Financials window. N1: it waits on
        // this window's own token, so a reload (its own success reload included) never cuts it short.
        private async void HotlistCheckbox_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not CheckBox cb || cb.DataContext is not PmProjectRow pmRow)
                return;

            var result = await HotlistToggle.ToggleAsync(pmRow.Source, _closingCts.Token);
            if (result.Message is not null)
                MessageBox.Show(this, result.Message, "PM Tools — " + result.Caption, MessageBoxButton.OK,
                    result.Outcome == HotlistToggle.Outcome.Unavailable ? MessageBoxImage.Warning : MessageBoxImage.Error);
            if (result.Outcome == HotlistToggle.Outcome.Applied)
                await _vm.OnHotlistAppliedAsync();   // row 2439: the Watchlist scope reloads through the one path
        }
        private async void PriorityComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (sender is not ComboBox cb) return;
            if (cb.DataContext is not PmProjectRow row) return;
            if (_isSyncingMeetingPriorities) return;
            // Round 52g (review finding 6): SelectionChanged also fires for
            // binding-driven changes — container realization (group expand,
            // Meeting Mode expand-all) and re-binds after column sorts. Only a
            // dropdown pick or a keyboard change on a focused combo is a user
            // edit; everything else fired a phantom upsert + full meeting
            // reload per realized row.
            if (!cb.IsDropDownOpen && !cb.IsKeyboardFocusWithin) return;
            if (!_meetingPanel.IsCurrentMeeting || _meetingPanel.SelectedMeeting == null) return;
            var priority = cb.SelectedIndex; // 0=unset,1=P1,...,5=P5
            if (priority < 0 || priority > 5)
            {
                Serilog.Log.Warning("PM Tools: invalid priority value {Priority} for {Wbs1}; ignoring.", priority, row.Wbs1);
                return;
            }

            // Round 39b (T2.002): the ComboBox two-way binding has already updated
            // row.MeetingPriority before this handler ran. If the store rejects the
            // save, roll the row back so the grid doesn't keep showing a priority
            // the database refused. Snapshot the previous value from the meeting
            // VM's CurrentProjects (the canonical source) before awaiting.
            // (This fix lived in PmCapacityWindow's handler and was dropped when
            // Round 48b moved the meeting board here — restored verbatim.)
            var previous = _meetingPanel.CurrentProjects
                .FirstOrDefault(p => string.Equals(p.Wbs1, row.Wbs1, StringComparison.OrdinalIgnoreCase));
            var previousPriority = previous?.Priority ?? 0;
            var attemptedPriority = priority;

            // Spec R16 fault: a job's meeting note is stored on its priority row. On the old
            // 1-5 CHECK clearing the priority deletes the row and the note with it, so ask
            // first. With migration 013 (row 2440) the job keeps its note at Priority 0 and
            // there is nothing to ask.
            // Read the live row first: a note typed in the last moments may not have reached
            // CurrentProjects yet (notes save on a debounce), and must still be protected.
            var noteAtRisk = !string.IsNullOrWhiteSpace(row.MeetingNotes) ? row.MeetingNotes : previous?.Notes;
            if (priority == 0 && previousPriority > 0 && !string.IsNullOrWhiteSpace(noteAtRisk)
                && !_meetingPanel.AllowsNotesWithoutPriority)
            {
                var answer = MessageBox.Show(this,
                    $"{row.Wbs1} has a meeting note:\n\n\"{noteAtRisk!.Trim()}\"\n\n" +
                    "Clearing its priority removes the job from this meeting and deletes the note. Clear it?",
                    "Clear priority and delete the note?",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes)
                {
                    // Revert after this SelectionChanged unwinds: setting the bound source
                    // while the ComboBox is still pushing its own value would be overwritten.
                    _ = Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _isSyncingMeetingPriorities = true;
                        try { row.MeetingPriority = previousPriority; }
                        finally { _isSyncingMeetingPriorities = false; }
                    }), System.Windows.Threading.DispatcherPriority.Background);
                    return;
                }
            }

            var ok = await _meetingPanel.UpsertPriorityFromUiAsync(row.Wbs1, priority);
            if (!ok)
            {
                // Round 40 (R4-T2.002): if the user changed priority again before
                // our failure landed, the row has moved on — reverting would
                // clobber a later successful save. Log the stale failure and
                // leave the UI alone.
                if (row.MeetingPriority != attemptedPriority)
                {
                    Serilog.Log.Information(
                        "PM Tools: priority save for {Wbs1} failed (attempted {Attempted}) but row has moved to {Current}; skipping revert.",
                        row.Wbs1, attemptedPriority, row.MeetingPriority);
                    return;
                }
                _isSyncingMeetingPriorities = true;
                try { row.MeetingPriority = previousPriority; }
                finally { _isSyncingMeetingPriorities = false; }
                MessageBox.Show(this,
                    $"Failed to save priority for {row.Wbs1}.\n\n{_meetingPanel.MeetingError ?? "See logs for details."}",
                    "Workload Meeting — Priority Save Failed",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        // Round 52L: chip click — scroll the (filter-independent) priority list
        // to the first project at the clicked priority. The old version searched
        // the FILTERED PM grid, so a P-level whose projects were hidden by the
        // Watchlist/Phase filter found nothing and silently no-op'd. The
        // priority list contains every prioritized project, so this always hits.
        private void PriorityChip_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { DataContext: Kor.Operations.App.PMTools.WorkloadMeetingPriorityChip chip }) return;

            // Spec R1: the top list is now split into "due in the window" and "no deadline";
            // a project due later than the window is in neither, so jump to the first
            // listed one at this priority, due list first.
            var target = _meetingPanel.DueProjects.FirstOrDefault(p => p.Priority == chip.Priority);
            var list = PriorityListItems;
            if (target == null)
            {
                target = _meetingPanel.NoDeadlineProjects.FirstOrDefault(p => p.Priority == chip.Priority);
                list = NoDeadlineListItems;
            }
            if (target == null) return;

            // The ItemsControls are not virtualized, so their containers are
            // realized — bring the row into view directly.
            if (list.ItemContainerGenerator.ContainerFromItem(target) is FrameworkElement fe)
                fe.BringIntoView();
        }

        // Round 52: toggles the row-details meeting-notes editor for the
        // clicked row. Walking up to the DataGridRow (instead of binding
        // DetailsVisibility) keeps the toggle local to the physical row.
        private void MeetingNotesToggle_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn) return;
            if (Kor.Operations.Shared.DataGridHitTest.Ancestor<DataGridRow>(btn) is { } row)
                row.DetailsVisibility = row.DetailsVisibility == Visibility.Visible
                    ? Visibility.Collapsed
                    : Visibility.Visible;
        }

        // Round 52: write path for the grid notes editor. The TextBox binding
        // already pushed the text onto PmProjectRow.MeetingNotes; this routes
        // it into the meeting VM's per-Wbs1 debounce. _isSyncingMeetingPriorities
        // guards against programmatic sync writes re-entering as user edits
        // (binding target updates fire TextChanged synchronously inside the
        // sync loop, so the flag is still set).
        private void MeetingNotesTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isSyncingMeetingPriorities) return;
            if (sender is not TextBox tb || tb.DataContext is not PmProjectRow row) return;
            if (!_meetingPanel.IsCurrentMeeting || _meetingPanel.SelectedMeeting == null) return;
            _meetingPanel.QueueProjectNotesSaveFromUi(row.Wbs1, tb.Text, row.MeetingPriority);
        }

    }
}
