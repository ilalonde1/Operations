#nullable enable
using System.IO;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// D13 (row 2451): the "Total Inspections" definition lives once, in FinancialMetricDefinitions
/// (Hist_TotalInspections); the four windows that show the count bind their tooltip to it through
/// FinancialMetricTooltip instead of each carrying a copy of the wording.
/// Covers: the four XAML files bind the key and carry no inline copy; the key resolves to text.
/// Does NOT cover: other inspection tooltips (Last Month, Insp hours) or the Inspections page.
/// A same-class fault it would miss: a fifth window that adds its own inline wording.
/// </summary>
public sealed class InspectionTooltipSourceTests
{
    [Theory]
    [InlineData("Financials", "FinancialsWindow.xaml")]
    [InlineData("Financials", "ProjectFinancialDetailWindow.xaml")]
    [InlineData("PMTools", "HistoricalAnalyticsWindow.xaml")]
    [InlineData("PMTools", "WorkloadMeetingWindow.xaml")]
    public void TheTotalInspectionsTooltip_IsTheOneDefinition(string folder, string file)
    {
        var xaml = File.ReadAllText(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", folder, file));
        Assert.Contains("{fin:FinancialMetricTooltip Key=Hist_TotalInspections}", xaml);
        Assert.DoesNotContain("each date counts once", xaml);
        Assert.False(string.IsNullOrWhiteSpace(Kor.Operations.Financials.FinancialMetricDefinitions.TryGetTooltipText("Hist_TotalInspections")));
    }
}
