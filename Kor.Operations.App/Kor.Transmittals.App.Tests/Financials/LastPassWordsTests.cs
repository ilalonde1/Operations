#nullable enable
using System.IO;
using System.Linq;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Items 7 and 8 of the last pass (row 10464). 7: the Executive Summary tile read only "Projects Over Budget"; it counts jobs
/// over the engineering hours budget. 8: the rule that waits for Ian's yes (C3: a job with labour before 1 January 2019 is
/// left out of delivery, estimation and Budget Accuracy) was said on the dollars-per-hour tooltips and the Help only.
/// COMPARES: the title shown for the tile and its alert, other titles unchanged; the rule's sentence on Delivery Health,
/// Estimation Accuracy, the estimate error line and the Budget Accuracy card. DOES NOT COMPARE: the rendered screens.
/// A same-class fault it would NOT catch: a fifth place that shows one of these figures without the sentence.
/// </summary>
public sealed class LastPassWordsTests
{
    private static string Source(params string[] path)
        => File.ReadAllText(Path.Combine(path.Prepend(XamlStaticResourceOrderTests.GetRepoRoot()).ToArray()));

    [Fact]
    public void TheOverBudgetTile_NamesTheBudgetItCounts()
    {
        Assert.Equal("Projects Over Budget (engineering hours)", OverBudgetNames.ShownTitle("Projects Over Budget"));
        Assert.Equal("Backlog", OverBudgetNames.ShownTitle("Backlog"));
        Assert.Equal("Projects Over Budget (engineering hours)", new AlertVm("Projects Over Budget", "x").DisplayTitle);
        Assert.Equal("Projects Over Budget", new AlertVm("Projects Over Budget", "x").Title);   // the drill and the dictionary key on it
        var view = Source("Kor.Operations.App", "Financials", "ExecutiveSummaryView.xaml");
        Assert.Equal(3, view.Split("Text=\"{Binding DisplayTitle}\"").Length - 1);
        Assert.DoesNotContain("Text=\"{Binding Title}\"", view);
    }

    [Fact]
    public void TheWaitingRule_IsSaidOnDeliveryEstimationTheErrorLineAndTheBudgetAccuracyCard()
    {
        var vm = new HistoricalAnalyticsViewModel();
        Assert.EndsWith(HistoricalProjectRow.HoursIncompleteRule, vm.BudgetAccuracyCardTooltip);
        Assert.Contains("ToolTip=\"{Binding BudgetAccuracyCardTooltip, Mode=OneTime}\"", Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml"));
        var manager = PmPerformanceService.Build(new[] { new HistoricalProjectRow { Wbs1 = "1", Pm = "A", Status = "C", Fee = 100_000, FeeBilled = 100_000, EngHrs = 1_000, EstEngBudget = 900 } }).Single();
        vm.SetPmSummaryDetail(manager);
        foreach (var label in new[] { "Delivery Health", "Estimation Accuracy", "Eng Estimate Error" })
            Assert.EndsWith(HistoricalProjectRow.HoursIncompleteRule, vm.DetailMetrics.Single(m => m.Label == label).Tooltip);
    }

    /// <summary>22 Dec 2026, items 13, 15 and 17: the places that show a rate or an accuracy and did not say what the rule leaves out.</summary>
    [Fact]
    public void TheWaitingRule_IsSaidToTheAssistant_OnFeePerHours_AndForEveryAccuracyInTheHelp()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SelectedRow = new HistoricalProjectRow { Wbs1 = "20001-01", Name = "Old job", Pm = "A", Status = "C", Fee = 100_000, EngHrs = 100, LaborRowsBeforeTimesheets = 2 };
        var told = ((Kor.Operations.Services.IAiContextProvider)vm).BuildLocalContext();
        Assert.Contains("$/Hr: —,", told);
        Assert.DoesNotContain("$/Hr: $0", told);
        vm.SelectedRow = new HistoricalProjectRow { Wbs1 = "30001-01", Name = "New job", Pm = "A", Status = "C", Fee = 100_000, EngHrs = 100 };
        Assert.Contains("$/Hr: $1,000,", ((Kor.Operations.Services.IAiContextProvider)vm).BuildLocalContext());

        var tip = System.Xml.Linq.XDocument.Load(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", "Financials", "FinancialsWindow.xaml")).Descendants()
            .Single(e => e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == "ColFeePerHours")).Attributes().Single(a => a.Name.LocalName == "ToolTipService.ToolTip").Value;
        Assert.Contains("labour before 1 January 2019", tip);

        Assert.Contains("the accuracy of the Fee Bands and Construction Type tables", HistoricalProjectRow.HoursIncompleteRule);
        var help = Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsHelpWindow.xaml").Split('\n');
        foreach (var start in new[] { "Budget accuracy is only measured against", "Of closed projects with 50+ production hours, what % had" })
            Assert.Contains("labour before 1 January 2019 is left out too", help.Single(l => l.Contains(start)));
    }
}
