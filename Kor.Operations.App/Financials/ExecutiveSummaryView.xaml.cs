#nullable enable
using System.Windows;
using System.Windows.Controls;

namespace Kor.Operations.Financials
{
    public partial class ExecutiveSummaryView : UserControl
    {
        public ExecutiveSummaryView()
        {
            InitializeComponent();
        }

        private void KpiCard_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe) return;
            if (fe.DataContext is not KpiCardVm kpi) return;

            var lastUpdated = (DataContext as ExecutiveSummaryViewModel)?.LastUpdatedDisplay ?? string.Empty;
            var owner = Window.GetWindow(this);
            var dlg = new MetricDetailWindow(new MetricDetailVm(
                kind: MetricKind.Kpi,
                title: kpi.Title,
                valueText: kpi.ValueText,
                subText: kpi.SubText,
                statusMessage: kpi.StatusMessage,
                lastUpdatedDisplay: lastUpdated,
                trendValues: null,
                projectDrilldownRows: kpi.ProjectDrilldownRows,
                cashHistoryRows: kpi.CashHistoryRows,
                cashAccountRows: kpi.CashAccountRows,
                arOutstandingRows: kpi.ArOutstandingRows,
                arInvoiceRows: kpi.ArInvoiceRows,
                backlogRows: kpi.BacklogRows,
                billingsRows: kpi.BillingsRows,
                budgetBurnRows: kpi.BudgetBurnRows,
                deliveryRiskRows: kpi.DeliveryRiskRows,
                utilizationRows: kpi.UtilizationRows) { ScopeLine = ScopeLineOf(kpi.ScopeBadgeText) }, Kor.Operations.Services.AppServices.Get<FinancialsService>())
            {
                Owner = owner
            };
            dlg.ShowDialog();
        }

        private void TrendCard_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe) return;
            if (fe.DataContext is not TrendCardVm t) return;

            var lastUpdated = (DataContext as ExecutiveSummaryViewModel)?.LastUpdatedDisplay ?? string.Empty;
            var owner = Window.GetWindow(this);
            var dlg = new MetricDetailWindow(new MetricDetailVm(
                kind: MetricKind.Trend,
                title: t.Title,
                valueText: t.ValueText,
                subText: string.Empty,
                statusMessage: t.StatusMessage,
                lastUpdatedDisplay: lastUpdated,
                trendValues: t.Values,
                trendPayerRows: t.TrendPayerRows,
                deliveryRiskRows: t.DeliveryRiskRows) { ScopeLine = ScopeLineOf(t.ScopeBadgeText) }, Kor.Operations.Services.AppServices.Get<FinancialsService>())
            {
                Owner = owner
            };
            dlg.ShowDialog();
        }

        /// <summary>B4 (row 10464): the scope a scoped tile's figure covers, for its Copy summary text.</summary>
        private string ScopeLineOf(string scopeBadgeText) => (DataContext as ExecutiveSummaryViewModel)?.ScopeLineFor(scopeBadgeText) ?? "";

        private void CopySummaryBtn_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is not ExecutiveSummaryViewModel vm) return;
            try
            {
                // B4 (row 10464): while a scope switch is running (or the read failed) there are no figures to copy.
                if (vm.MarkdownSummaryToCopy() is not { } md)
                {
                    MessageBox.Show(Window.GetWindow(this), "Nothing was copied. " + vm.FiguresMessage, "Financials — Copy Summary", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                Clipboard.SetText(md);
                MessageBox.Show(
                    Window.GetWindow(this),
                    "Executive Summary copied. Paste it into an email or Teams.",
                    "Financials — Copy Summary",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (System.Exception ex)
            {
                MessageBox.Show(
                    Window.GetWindow(this),
                    $"Could not copy to clipboard: {ex.Message}",
                    "Financials — Copy Summary",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private void AlertCard_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe) return;
            if (fe.DataContext is not AlertVm a) return;

            var lastUpdated = (DataContext as ExecutiveSummaryViewModel)?.LastUpdatedDisplay ?? string.Empty;
            var owner = Window.GetWindow(this);
            var dlg = new MetricDetailWindow(new MetricDetailVm(
                kind: MetricKind.Alert,
                title: a.Title,
                valueText: string.Empty, // the message below says what the alert found, which may be nothing
                subText: a.Message,
                statusMessage: string.Empty,
                lastUpdatedDisplay: lastUpdated,
                trendValues: null,
                projectDrilldownRows: a.ProjectDrilldownRows,
                arOutstandingRows: a.ArOutstandingRows,
                arInvoiceRows: a.ArInvoiceRows,
                backlogRows: a.BacklogRows,
                budgetBurnRows: a.BudgetBurnRows) { ScopeLine = ScopeLineOf(a.Scoped ? "Scoped" : "") }, Kor.Operations.Services.AppServices.Get<FinancialsService>())
            {
                Owner = owner
            };
            dlg.ShowDialog();
        }
    }
}
