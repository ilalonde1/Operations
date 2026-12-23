#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using ClosedXML.Excel;
using Kor.Operations.Core;
using Kor.Operations.Data;
using Kor.Operations.App.Options;
using Kor.Operations.App.Views;
namespace Kor.Operations.Financials
{
    public partial class FinancialsWindow : Window
    {
        private readonly FinancialsViewModel _vm;
        private CancellationTokenSource? _cts;
        // N1 (row 2451): a hot-list toggle's 30 s wait ends when the window closes, not when a Refresh
        // replaces the refresh token.
        private readonly CancellationTokenSource _closingCts = new();

        public FinancialsWindow(FinancialsViewModel vm)
        {
            _vm = vm ?? throw new ArgumentNullException(nameof(vm));
            InitializeComponent();
            DataContext = _vm;

#if DEBUG
            DumpDeltekSchemaMenuItem.Visibility = Visibility.Visible;
#endif

            var contextBuilder = Kor.Operations.Services.AppServices.Get<Kor.Operations.Services.AppAiContextBuilder>();
            contextBuilder.Register(_vm);
            contextBuilder.Register(_vm.ExecutiveSummary);
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            _ = ApplyHeaderAsync();

            // Respect "prefer cached display"; only load on open if nothing is loaded yet.
            if (_vm.HasData)
                return;

            _cts = new CancellationTokenSource();
            await _vm.RefreshAsync(forceRefresh: false, _cts.Token);
        }

        private async Task ApplyHeaderAsync()
        {
            try { await global::Kor.Operations.HeaderLoader.ApplyAsync(HeaderBar); } catch (Exception ex) { Serilog.Log.Warning(ex, "Header load failed."); }
        }

        private async void RefreshBtn_Click(object sender, RoutedEventArgs e)
        {
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            await _vm.RefreshAsync(forceRefresh: true, _cts.Token);
        }

        private async void RecalculateBtn_Click(object sender, RoutedEventArgs e)
        {
            // D05 (Codex 20 Dec): a zero, negative or non-number rate is refused here. A zero rate used to collapse
            // every budget, and a bad target silently fell back to the configured one.
            // R4f: text that is not a number never reaches the view model, which keeps the last good rate; the box knows.
            if (Validation.GetHasError(EngRateBox) || Validation.GetHasError(DraftRateBox) || Validation.GetHasError(TargetRateBox)
                || !IsUsableRate(_vm.EngRate) || !IsUsableRate(_vm.DraftRate) || !IsUsableRate(_vm.TargetBilling))
            {
                MessageBox.Show(this,
                    "Each rate must be a number above zero: fee per engineering hour, fee per drafting hour and target fee per hour. Nothing was recalculated.",
                    "Financials — Budget assumptions", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (_vm._odbcOptions != null)
            {
                _vm._odbcOptions.EngRate = _vm.EngRate;
                _vm._odbcOptions.DraftRate = _vm.DraftRate;
                _vm._odbcOptions.TargetBillingRate = _vm.TargetBilling;
                _vm._odbcOptions.UseTargetRateBudget = _vm.IsTargetRateBudgetMode;
            }
            _cts?.Cancel();
            var cts = _cts = new CancellationTokenSource();
            await _vm.RefreshAsync(forceRefresh: true, cts.Token);
            // Item 4 (row 10464): an open Analytics window rereads on its own when the rates settle (BudgetRatesSettled, raised at the
            // end of the refresh above), as PM Tools does; it used to be told to close and reopen.
        }

        internal static bool IsUsableRate(double rate) => double.IsFinite(rate) && rate > 0;

        private async void ScopeWatchlist_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.ShowWatchlistOnly) return;
            _vm.ShowWatchlistOnly = true;
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            await _vm.RefreshAsync(forceRefresh: true, _cts.Token);
        }

        private async void ScopeAllActive_Click(object sender, RoutedEventArgs e)
        {
            if (!_vm.ShowWatchlistOnly) return;
            _vm.ShowWatchlistOnly = false;
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            await _vm.RefreshAsync(forceRefresh: true, _cts.Token);
        }

        private void MetricDictionaryBtn_Click(object sender, RoutedEventArgs e)
        {
            var win = new FinancialMetricDictionaryWindow { Owner = this };
            win.Show();
        }

        private void PnLReportBtn_Click(object sender, RoutedEventArgs e)
        {
            _vm.SectionIndex = 2;
        }

        private async void DumpDeltekSchemaBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Run off UI thread; this can take a while and may require VPN/Deltek connectivity.
                var result = await DeltekSchemaDumper.DumpAsync(CancellationToken.None).ConfigureAwait(true);

                MessageBox.Show(
                    this,
                    $"Deltek schema dump completed.\n\nFolder:\n{result.OutputDirectory}\n\nTables: {result.TableCount:N0}\nColumns: {result.ColumnCount:N0}",
                    "Financials — Deltek Schema Dump",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    $"Deltek schema dump failed.\n\n{ex.Message}",
                    "Financials — Deltek Schema Dump",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

        private void ShowCommandCenter_Click(object sender, RoutedEventArgs e)
        {
            _vm.SectionIndex = 0;
        }

        private void ShowExecutiveSummary_Click(object sender, RoutedEventArgs e)
        {
            // B8 (row 10464): the view model decides; during a scope switch it shows nothing of the scope before.
            _ = _vm.ShowExecutiveSummaryAsync();
        }

        private void UtilizationGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (UtilizationGrid.SelectedItem is not UtilizationRow row)
                return;

            if (e.OriginalSource is DependencyObject d)
            {
                DependencyObject? cur = d;
                while (cur != null && cur is not DataGridRow)
                    cur = VisualTreeHelper.GetParent(cur);
                if (cur is not DataGridRow)
                    return;
            }

            var win = new ProjectFinancialDetailWindow(row.Project) { Owner = this };
            win.Show();
        }

        private void DraftUtilizationGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (DraftUtilizationGrid.SelectedItem is not DraftUtilizationRow row)
                return;

            if (e.OriginalSource is DependencyObject d)
            {
                DependencyObject? cur = d;
                while (cur != null && cur is not DataGridRow)
                    cur = VisualTreeHelper.GetParent(cur);
                if (cur is not DataGridRow)
                    return;
            }

            var win = new ProjectFinancialDetailWindow(row.Project) { Owner = this };
            win.Show();
        }

        private void ShowPartnerFinancials_Click(object sender, RoutedEventArgs e)
        {
            _vm.SectionIndex = 3;
        }

        private void ShowClients_Click(object sender, RoutedEventArgs e)
        {
            _vm.SectionIndex = 4;
        }

        private void ShowForecast_Click(object sender, RoutedEventArgs e)
        {
            _vm.SectionIndex = 5;
        }

        // Sensitive-data launchers relocated from PM Tools. Each opens a standalone window
        // with Financials as Owner so focus returns cleanly on close.
        private void StaffUtilizationBtn_Click(object sender, RoutedEventArgs e)
            => new Kor.Operations.PMTools.StaffUtilizationWindow(_vm._odbcOptions!, _vm._financialsOptions!) { Owner = this }.Show();

        private void HistoricalAnalyticsBtn_Click(object sender, RoutedEventArgs e)
            => new Kor.Operations.PMTools.HistoricalAnalyticsWindow(_vm._odbcOptions!) { Owner = this }.Show();

        private void CollectionsBtn_Click(object sender, RoutedEventArgs e)
        {
            var win = Kor.Operations.Services.AppServices.Get<CollectionsWindow>();
            win.Owner = this;
            // R2b-d (second review 21 Dec): a case saved there moves AR between active and in collections on the Clients page.
            win.Closed += async (_, _) =>
            {
                if (!win.CaseSaved || _closingCts.IsCancellationRequested) return;
                _cts?.Cancel();
                _cts = new CancellationTokenSource();
                await _vm.RefreshAsync(forceRefresh: true, _cts.Token);
            };
            win.Show();
        }

        private async void OpenClientCollectionsBtn_Click(object sender, RoutedEventArgs e)
        {
            // D52 (Codex 20 Dec): the ID and the name are taken together before the await (the selection can change
            // while the lookup runs); a failed lookup stops here instead of opening a second case in new-case mode.
            var selected = _vm.SelectedClient;
            if (selected is null) return;
            var clientId = selected.ClientId;
            var clientName = selected.ClientName;
            if (string.IsNullOrWhiteSpace(clientId)) return;

            // If the client already has an active case, open it for editing;
            // otherwise the case window opens in new-case mode for that client.
            long? caseId;
            try
            {
                var client = Kor.Operations.Services.AppServices.Get<Kor.Operations.Services.CollectionsClient>();
                var actives = await client.GetActiveAsync(default).ConfigureAwait(true);
                var existing = actives.FirstOrDefault(c => string.Equals(c.clientID, clientId, StringComparison.Ordinal));
                caseId = existing?.id;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    $"Could not check whether {clientName} already has a collections case, so none was opened.\n\n{ex.Message}",
                    "Collections", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var caseWin = Kor.Operations.Services.AppServices.Get<CollectionsCaseWindow>();
            caseWin.Initialize(clientId, clientName, caseId);
            caseWin.Owner = this;
            if (caseWin.ShowDialog() == true)
            {
                // D52: a saved case changes this client's active / in-collections split; read it again.
                _cts?.Cancel();
                _cts = new CancellationTokenSource();
                await _vm.RefreshAsync(forceRefresh: true, _cts.Token);
            }
        }

        private void ShowEngineeringCapacityRisk_Click(object sender, RoutedEventArgs e)
        {
            _vm.CapacityRiskViewIndex = 0;
        }

        private void ShowDraftingCapacityRisk_Click(object sender, RoutedEventArgs e)
        {
            _vm.CapacityRiskViewIndex = 1;
        }

        private async void ExportUtilizationBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!_vm.CanExportUtilization)
                return;

            var sfd = new SaveFileDialog
            {
                Title = "Export Utilization",
                Filter = "Excel Workbook|*.xlsx",
                FileName = $"UtilizationReport_{DateTime.Now:yyyyMMdd}.xlsx",
                AddExtension = true,
                OverwritePrompt = true
            };

            if (sfd.ShowDialog(this) != true)
                return;

            var exportEngineering = _vm.IsEngineeringCapacitySelected;

            _vm.SetExporting(true);
            try
            {
                var path = sfd.FileName;
                var engRows = exportEngineering ? _vm.UtilizationView.Cast<UtilizationRow>().ToList() : null;
                var draftRows = exportEngineering ? null : _vm.DraftUtilizationView.Cast<DraftUtilizationRow>().ToList();
                var usdToCadRate = _vm.LastSnapshot?.UsdToCadRate ?? FxRates.UnloadedRate;
                var basis = _vm.ExportBasisFor(engRows?.Count ?? draftRows!.Count);
                await Task.Run(() => WriteUtilizationWorkbook(path, engRows, draftRows, usdToCadRate, basis)).ConfigureAwait(true);

                MessageBox.Show(this, "Export completed.", "Financials — Export To Excel", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Export failed:\n{ex.Message}", "Financials — Export To Excel", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _vm.SetExporting(false);
            }
        }

        /// <summary>Row 10571, item 9: the heading of the hidden column the row colours are worked from (it was "SeverityScore").
        /// Row 10707, fault 21: every value of DeliveryConfidenceLevel, since the column holds each; 2 and 4 have no fill.</summary>
        internal const string ColourKeyHeading = "Row colour key (0 Critical red, 1 At Risk amber, 2 Watch no colour, 3 High Confidence green, 4 No budget no colour)";

        /// <summary>The utilization workbook, one discipline (the other list null). Fee is in CAD, a USA job's converted at the
        /// snapshot's rate, as PmToolsExportService.ExportUtilization does; it used to be written in USD, and the header now names the currency.</summary>
        internal static void WriteUtilizationWorkbook(string path, IReadOnlyList<UtilizationRow>? engRows, IReadOnlyList<DraftUtilizationRow>? draftRows, double usdToCadRate, string basis)
        {
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("Utilization");
            Kor.Operations.PMTools.PmToolsExportService.WriteTitle(ws, $"{(engRows is not null ? "Engineering" : "Drafting")} Utilization — {DateTime.Now:MMM d, yyyy}", 5, basis);

            var headers = engRows is not null
                ? new[]
                {
                    "Project",
                    DisplayTerms.ProjectNumber,
                    "PM",
                    "Phase",
                    "Eng Budget",
                    "Eng Hours",
                    "Remaining Eng Hours",
                    "% Eng Used",
                    "Fee (CAD)",
                    "% Billed",
                    "Delivery Risk",
                    ColourKeyHeading
                }
                : new[]
                {
                    "Project",
                    DisplayTerms.ProjectNumber,
                    "PM",
                    "Phase",
                    "Draft Budget",
                    "Draft Hours",
                    "Remaining Draft Hours",
                    "% Draft Used",
                    "Fee (CAD)",
                    "% Billed",
                    "Delivery Risk",
                    ColourKeyHeading
                };

            for (var c = 0; c < headers.Length; c++)
            {
                var cell = ws.Cell(3, c + 1);
                cell.Value = headers[c];
                cell.Style.Font.Bold = true;
            }

            ws.SheetView.FreezeRows(3);

            var xlRed = XLColor.FromHtml("#FEE2E2");
            var xlYellow = XLColor.FromHtml("#FEF3C7");
            var xlGreen = XLColor.FromHtml("#DCFCE7");

            if (engRows is not null)
            {
                var rowIndex = 4;
                foreach (var r in engRows)
                {
                    ws.Cell(rowIndex, 1).Value = r.ProjectName;
                    ws.Cell(rowIndex, 2).Value = r.Wbs1;
                    ws.Cell(rowIndex, 3).Value = r.Pm;
                    ws.Cell(rowIndex, 4).Value = r.Phase;

                    if (r.EngBudget > 0) ws.Cell(rowIndex, 5).Value = r.EngBudget; else Kor.Operations.PMTools.PmToolsExportService.WriteDash(ws.Cell(rowIndex, 5));   // second look, F14: a dash beside "no budget", as on the screen; a budget stays a number
                    ws.Cell(rowIndex, 5).Style.NumberFormat.Format = "0.0";

                    ws.Cell(rowIndex, 6).Value = r.EngHours;
                    ws.Cell(rowIndex, 6).Style.NumberFormat.Format = "0.0";

                    Kor.Operations.PMTools.PmToolsExportService.WriteRemaining(ws.Cell(rowIndex, 7), r.EngBudget, r.EngHours);   // Q4: "no budget", not the hours as a negative
                    ws.Cell(rowIndex, 7).Style.NumberFormat.Format = "0.0";

                    if (r.HasBudget) ws.Cell(rowIndex, 8).Value = r.PercentEngUsed; else ws.Cell(rowIndex, 8).Value = r.PercentEngUsedText;   // P2: a dash with no budget
                    ws.Cell(rowIndex, 8).Style.NumberFormat.Format = "0.0%";

                    ws.Cell(rowIndex, 9).Value = r.Fee * (OrgFx.IsUsaOrg(r.Project.Org) ? usdToCadRate : 1.0);
                    ws.Cell(rowIndex, 9).Style.NumberFormat.Format = "$#,##0";

                    if (System.Math.Abs(r.Fee) > AnalyticsThresholds.RoundingDollarFloor) ws.Cell(rowIndex, 10).Value = r.PercentBilledWithUnposted; else Kor.Operations.PMTools.PmToolsExportService.WriteDash(ws.Cell(rowIndex, 10));   // second look, F14: no fee, no share (PercentText.Share); a real 0% stays a number
                    ws.Cell(rowIndex, 10).Style.NumberFormat.Format = "0.0%";

                    // Round 3, Q3: the Delivery Risk the screen shows, from the row (it wrote the hours-against-budget status under "Risk":
                    // 33 jobs Critical, At Risk or Watch on screen read "Healthy" in the workbook).
                    ws.Cell(rowIndex, 11).Value = r.ConfidenceDisplay;
                    ws.Cell(rowIndex, 12).Value = (int)r.ConfidenceLevel;

                    rowIndex++;
                }
            }
            else
            {
                var rowIndex = 4;
                foreach (var r in draftRows ?? new List<DraftUtilizationRow>())
                {
                    ws.Cell(rowIndex, 1).Value = r.ProjectName;
                    ws.Cell(rowIndex, 2).Value = r.Wbs1;
                    ws.Cell(rowIndex, 3).Value = r.Pm;
                    ws.Cell(rowIndex, 4).Value = r.Phase;

                    if (r.DraftBudget > 0) ws.Cell(rowIndex, 5).Value = r.DraftBudget; else Kor.Operations.PMTools.PmToolsExportService.WriteDash(ws.Cell(rowIndex, 5));   // second look, F14: a dash beside "no budget", as on the screen; a budget stays a number
                    ws.Cell(rowIndex, 5).Style.NumberFormat.Format = "0.0";

                    ws.Cell(rowIndex, 6).Value = r.DraftHours;
                    ws.Cell(rowIndex, 6).Style.NumberFormat.Format = "0.0";

                    Kor.Operations.PMTools.PmToolsExportService.WriteRemaining(ws.Cell(rowIndex, 7), r.DraftBudget, r.DraftHours);   // Q4
                    ws.Cell(rowIndex, 7).Style.NumberFormat.Format = "0.0";

                    if (r.HasBudget) ws.Cell(rowIndex, 8).Value = r.PercentDraftUsed; else ws.Cell(rowIndex, 8).Value = r.PercentDraftUsedText;   // P2: a dash with no budget
                    ws.Cell(rowIndex, 8).Style.NumberFormat.Format = "0.0%";

                    ws.Cell(rowIndex, 9).Value = r.Fee * (OrgFx.IsUsaOrg(r.Project.Org) ? usdToCadRate : 1.0);
                    ws.Cell(rowIndex, 9).Style.NumberFormat.Format = "$#,##0";

                    if (System.Math.Abs(r.Fee) > AnalyticsThresholds.RoundingDollarFloor) ws.Cell(rowIndex, 10).Value = r.PercentBilledWithUnposted; else Kor.Operations.PMTools.PmToolsExportService.WriteDash(ws.Cell(rowIndex, 10));   // second look, F14: no fee, no share (PercentText.Share); a real 0% stays a number
                    ws.Cell(rowIndex, 10).Style.NumberFormat.Format = "0.0%";

                    // Round 3, Q3: the Delivery Risk the screen shows, from the row (it wrote the hours-against-budget status under "Risk":
                    // 33 jobs Critical, At Risk or Watch on screen read "Healthy" in the workbook).
                    ws.Cell(rowIndex, 11).Value = r.ConfidenceDisplay;
                    ws.Cell(rowIndex, 12).Value = (int)r.ConfidenceLevel;

                    rowIndex++;
                }
            }

            var rowCount = ws.LastRowUsed()?.RowNumber() ?? 1;
            if (rowCount > 3)
            {
                // V2 (second code review): the table begins at the headings in row 3. Built from the used range, its header row was the title.
                PnlPresenterParts.MakeTable(ws.Range(3, 1, rowCount, headers.Length));

                var severityCol = headers.Length; // the colour key (ColourKeyHeading)
                var dataColsEnd = headers.Length - 1; // the colour key is not in the range that is coloured
                var severityLetter = XLHelper.GetColumnLetterFromNumber(severityCol);
                var visibleRange = ws.Range(4, 1, rowCount, dataColsEnd);

                visibleRange.AddConditionalFormat()
                    .WhenIsTrue($"=${severityLetter}4=0")
                    .Fill.SetBackgroundColor(xlRed);

                visibleRange.AddConditionalFormat()
                    .WhenIsTrue($"=${severityLetter}4=1")
                    .Fill.SetBackgroundColor(xlYellow);

                visibleRange.AddConditionalFormat()
                    .WhenIsTrue($"=${severityLetter}4=3")
                    .Fill.SetBackgroundColor(xlGreen);

            }

            ws.Columns(1, headers.Length).AdjustToContents();
            // Row 10571, item 9: the column the row colours are worked from is hidden whether or not there are rows (with none it
            // stood in view), and its heading is words, not "SeverityScore"; the basis line under the title wraps.
            ws.Column(headers.Length).Hide();
            Kor.Operations.PMTools.PmToolsExportService.FitBasis(ws);
            wb.SaveAs(path);
        }

        private static string Csv(string? s)
        {
            s ??= "";
            if (s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0)
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        private void FinancialsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (FinancialsGrid.SelectedItem is not FinancialsProjectRow row)
                return;

            if (e.OriginalSource is DependencyObject d)
            {
                DependencyObject? cur = d;
                while (cur != null && cur is not DataGridRow)
                    cur = VisualTreeHelper.GetParent(cur);
                if (cur is not DataGridRow)
                    return;
            }

            var win = new ProjectFinancialDetailWindow(row) { Owner = this };
            win.Show();
        }

        private void Window_Closing(object? sender, CancelEventArgs e)
        {
            var contextBuilder = Kor.Operations.Services.AppServices.Get<Kor.Operations.Services.AppAiContextBuilder>();
            contextBuilder.Unregister(_vm);
            contextBuilder.Unregister(_vm.ExecutiveSummary);
            _cts?.Cancel();
            _closingCts.Cancel();
        }

        // D03 (row 2451): the toggle is HotlistToggle, shared with the Workload Meeting window; this
        // window only shows its message. The TwoWay binding has already flipped IsOnHotlist.
        private async void HotlistCheckbox_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not CheckBox cb || cb.DataContext is not FinancialsProjectRow row)
                return;

            var result = await HotlistToggle.ToggleAsync(row, _closingCts.Token);
            if (result.Message is not null)
                MessageBox.Show(this, result.Message, "Financials — " + result.Caption, MessageBoxButton.OK,
                    result.Outcome == HotlistToggle.Outcome.Unavailable ? MessageBoxImage.Warning : MessageBoxImage.Error);

            // D10 (Codex 20 Dec): a confirmed change moves the job in or out of the hot list, so the list, its count
            // and its fees are read again; they used to stay as they were until someone pressed Refresh.
            if (result.Outcome == HotlistToggle.Outcome.Applied)
            {
                _cts?.Cancel();
                _cts = new CancellationTokenSource();
                await _vm.RefreshAsync(forceRefresh: true, _cts.Token);
            }
        }
    }
}
