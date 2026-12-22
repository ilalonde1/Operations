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
using Microsoft.Win32;
using Kor.Operations.App.Options;
using Kor.Operations.App.PMTools;
using Kor.Operations.Financials;

namespace Kor.Operations.PMTools
{
    /// <summary>
    /// Round 48 — PM Capacity & Risk window. Per-discipline engineering /
    /// drafting capacity-risk view only. The workload meeting board and the
    /// PM-by-PM project listings live in <see cref="WorkloadMeetingWindow"/>;
    /// this window deliberately has neither — no <c>WorkloadMeetingPanelViewModel</c>
    /// dependency, no priority sync, no hotlist toggle. Just the two risk
    /// DataGrids (Engineering tab + Drafting tab) backed by the shared
    /// singleton <see cref="PmToolsViewModel"/>.
    /// </summary>
    internal partial class PmCapacityWindow : Window
    {
        private readonly PmToolsViewModel _vm;

        internal PmCapacityWindow(PmToolsViewModel vm)
        {
            _vm = vm ?? throw new ArgumentNullException(nameof(vm));
            InitializeComponent();
            DataContext = _vm;

            var contextBuilder = Kor.Operations.Services.AppServices.Get<Kor.Operations.Services.AppAiContextBuilder>();
            contextBuilder.Register(_vm);
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            _ = PmToolsWindowHeader.ApplyAsync(HeaderBar, _vm, "PM Capacity & Risk");
            // N2 (row 2451): the same one reload as the Workload Meeting window, on the shared singleton
            // view model - a load already running there is superseded, not raced. It loads only when no
            // rows are held or they are stale.
            await _vm.ReloadAsync(forceRefresh: false);
        }

        private async void RefreshBtn_Click(object sender, RoutedEventArgs e) => await _vm.ReloadAsync(forceRefresh: true);

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

        private void KpiDictionaryBtn_Click(object sender, RoutedEventArgs e)
            => new Financials.FinancialMetricDictionaryWindow { Owner = this }.Show();

        private void ShowEngineeringCapacityRisk_Click(object sender, RoutedEventArgs e)
            => _vm.CapacityRiskViewIndex = 0;

        private void ShowDraftingCapacityRisk_Click(object sender, RoutedEventArgs e)
            => _vm.CapacityRiskViewIndex = 1;

        private void UtilizationGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (UtilizationGrid.SelectedItem is not UtilizationRow row || !Kor.Operations.Shared.DataGridHitTest.IsRowClick(e))
                return;
            var win = new Financials.ProjectFinancialDetailWindow(row.Project) { Owner = this };
            win.Show();
        }

        private void DraftUtilizationGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (DraftUtilizationGrid.SelectedItem is not DraftUtilizationRow row || !Kor.Operations.Shared.DataGridHitTest.IsRowClick(e))
                return;
            var win = new Financials.ProjectFinancialDetailWindow(row.Project) { Owner = this };
            win.Show();
        }

        private async void ExportUtilizationBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!_vm.CanExportUtilization) return;

            var exportEng = _vm.IsEngineeringCapacitySelected;
            var label = exportEng ? "Engineering" : "Drafting";

            var sfd = new SaveFileDialog
            {
                Title = "Export Utilization",
                Filter = "Excel Workbook|*.xlsx",
                FileName = $"PmUtilization_{DateTime.Now:yyyyMMdd}.xlsx",
                AddExtension = true,
                OverwritePrompt = true,
            };
            if (sfd.ShowDialog(this) != true) return;

            _vm.SetExporting(true);
            try
            {
                var path = sfd.FileName;
                var engRows = exportEng ? _vm.UtilizationView.Cast<UtilizationRow>().ToList() : null;
                var draftingRows = !exportEng ? _vm.DraftUtilizationView.Cast<DraftUtilizationRow>().ToList() : null;
                var usdToCadRate = _vm.UsdToCadRate;
                var basis = _vm.ExportBasisFor(engRows?.Count ?? draftingRows!.Count, _vm.UtilizationFilterWords);
                await Task.Run(() => PmToolsExportService.ExportUtilization(path, label, exportEng, engRows, draftingRows, usdToCadRate, basis)).ConfigureAwait(true);
                MessageBox.Show(this, "Export completed.", "PM Capacity & Risk — Export to Excel", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Export failed:\n{ex.Message}", "PM Capacity & Risk — Export to Excel", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _vm.SetExporting(false);
            }
        }

        private void Window_Closing(object? sender, CancelEventArgs e)
        {
            // A reload this window started is left to finish: the view model is shared with the
            // Workload Meeting window, which may be waiting on the same reload.
            Kor.Operations.Services.AppServices.Get<Kor.Operations.Services.AppAiContextBuilder>().Unregister(_vm);
        }
    }
}
