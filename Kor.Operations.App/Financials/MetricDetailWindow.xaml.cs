#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Kor.Operations.Financials;

public partial class MetricDetailWindow : Window
{
    private readonly FinancialsService _financialsService;

    public MetricDetailWindow(MetricDetailVm vm, FinancialsService financialsService)
    {
        _financialsService = financialsService ?? throw new ArgumentNullException(nameof(financialsService));
        InitializeComponent();
        DataContext = vm ?? throw new ArgumentNullException(nameof(vm));
        // Row 10572, part 10: a billed-to-date total opened here also shows its US dollars by the year invoiced, read now.
        Loaded += async (_, _) =>
        {
            if (vm.BilledSplitJobs.Count == 0) return;
            try { vm.FxSplitText = await _financialsService.BilledSplitTextAsync(vm.BilledSplitJobs, System.Threading.CancellationToken.None); }
            catch (OperationCanceledException) { }
        };
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void CopySummary_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        // D68 (Codex 20 Dec): a clipboard held by another program threw out of the click handler.
        try
        {
            Clipboard.SetText(vm.ToClipboardText());
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            MessageBox.Show(this, $"The clipboard is in use by another program, so nothing was copied. Try again.\n\n{ex.Message}",
                "Copy summary", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void PreviousProjectPage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        vm.GoToPreviousProjectPage();
    }

    private void NextProjectPage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        vm.GoToNextProjectPage();
    }

    private void PreviousArPage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        vm.GoToPreviousArPage();
    }

    private void NextArPage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        vm.GoToNextArPage();
    }

    private void PreviousArInvoicePage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        vm.GoToPreviousArInvoicePage();
    }

    private void NextArInvoicePage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        vm.GoToNextArInvoicePage();
    }

    private void PreviousBacklogPage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        vm.GoToPreviousBacklogPage();
    }

    private void NextBacklogPage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        vm.GoToNextBacklogPage();
    }

    private void PreviousBillingsPage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        vm.GoToPreviousBillingsPage();
    }

    private void NextBillingsPage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        vm.GoToNextBillingsPage();
    }

    private void PreviousBudgetBurnPage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        vm.GoToPreviousBudgetBurnPage();
    }

    private void NextBudgetBurnPage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        vm.GoToNextBudgetBurnPage();
    }

    private void PreviousUtilizationPage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        vm.GoToPreviousUtilizationPage();
    }

    private void NextUtilizationPage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        vm.GoToNextUtilizationPage();
    }

    private void PreviousDeliveryRiskPage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        vm.GoToPreviousDeliveryRiskPage();
    }

    private void NextDeliveryRiskPage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        vm.GoToNextDeliveryRiskPage();
    }

    private void PreviousTrendPayerPage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        vm.GoToPreviousTrendPayerPage();
    }

    private void NextTrendPayerPage_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MetricDetailVm vm) return;
        vm.GoToNextTrendPayerPage();
    }

    private async void ProjectRowGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid)
            return;

        if (!IsDataGridRowDoubleClick(e))
            return;

        var wbs1 = GetSelectedWbs1(grid.SelectedItem);
        if (string.IsNullOrWhiteSpace(wbs1))
            return;

        // D67 (Codex 20 Dec): the project is looked up on the hot list AND on all active projects (the hot-list default
        // snapshot alone missed every "All active" job), and a project that is not found, or a failed lookup, says so
        // instead of doing nothing.
        try
        {
            FinancialsProjectRow? Find(FinancialsSnapshot s)
                => s.Rows.FirstOrDefault(r => string.Equals((r.Wbs1 ?? string.Empty).Trim(), wbs1, StringComparison.OrdinalIgnoreCase));

            var project = Find(await _financialsService.GetSnapshotAsync(forceRefresh: false, CancellationToken.None, watchlistOnly: true))
                ?? Find(await _financialsService.GetSnapshotAsync(forceRefresh: false, CancellationToken.None, watchlistOnly: false));
            if (project == null)
            {
                MessageBox.Show(this,
                    $"{wbs1} is not an active project (it may be closed or a firm-wide AR line), so it has no project detail window.",
                    "Project detail", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var win = new ProjectFinancialDetailWindow(project) { Owner = this };
            win.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"The project detail for {wbs1} could not be opened: {ex.Message}",
                "Project detail", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // D16 (row 2451): the one hit test, shared.
    private static bool IsDataGridRowDoubleClick(MouseButtonEventArgs e) => Kor.Operations.Shared.DataGridHitTest.IsRowClick(e);

    private static string GetSelectedWbs1(object? selectedItem)
    {
        if (selectedItem == null)
            return string.Empty;

        var prop = selectedItem.GetType().GetProperty("Wbs1");
        if (prop?.PropertyType != typeof(string))
            return string.Empty;

        return ((string?)prop.GetValue(selectedItem) ?? string.Empty).Trim();
    }

}
