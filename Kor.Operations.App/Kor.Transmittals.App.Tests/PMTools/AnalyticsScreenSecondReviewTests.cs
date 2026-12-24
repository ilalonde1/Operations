#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Kor.Operations.App.Tests;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Codex second review of 21 Dec (row 10464, fin-r3k): what Analytics, Performance Summary and Staff Utilization SAY.
/// COMPARES: view-model values and texts on fixed rows (a dash for an empty sample, posted-only labels, the trend's state,
/// staff with no time, the year to date), and as source text the windows' bindings and wording.
/// DOES NOT COMPARE: how WPF draws them, the saved-quarter texts (they need the app database) or anything live.
/// A same-class fault it would NOT catch: a new figure added with 0 standing for "no sample".
/// </summary>
public sealed class AnalyticsScreenSecondReviewTests
{
    private static string Source(params string[] parts)
        => File.ReadAllText(Path.Combine(new[] { XamlStaticResourceOrderTests.GetRepoRoot() }.Concat(parts).ToArray()));
    private static string Window() => Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml");
    private static string Help() => Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsHelpWindow.xaml");

    private static HistoricalProjectRow Job(string wbs1, string status, double fee, double eng, double est = 0, double sub = 0) => new()
    {
        Wbs1 = wbs1, Name = wbs1, Status = status, OpenDate = new DateTime(2025, 1, 1), Fee = fee, EngHrs = eng, EstEngBudget = est, SubCost = sub,
    };

    /// <summary>The figure has no value (null, shown as a dash), not a 0.</summary>
    private static void Unknown(object? figure) => Assert.Null(figure);

    private static DetailMetric Metric(HistoricalAnalyticsViewModel vm, string label) => vm.DetailMetrics.First(m => m.Label == label);

    [Fact]
    public void TheTypicalError_WithNoClosedJob_IsUnknown_NotZero()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(new List<HistoricalProjectRow> { Job("1", "A", 10_000, 100, est: 100) });
        Unknown(vm.MedianAbsError);
    }

    [Fact]
    public void RedRows_CompareNetWithNet()
    {
        Assert.Contains("DataContext.P25NetFeePerHr", Window(), StringComparison.Ordinal);
        Assert.DoesNotContain("DataContext.P25FeePerHr", Window(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheYearDetail_SaysTheSplitIsOverTheJobsLife()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetYearTrendDetail(new YearTrendRow { Year = 2024, WeightedEngPct = 0.6, WeightedDraftPct = 0.4 });
        Assert.Contains("whole life", Metric(vm, "Eng / Draft Split").Tooltip, StringComparison.Ordinal);
    }

    [Fact]
    public async System.Threading.Tasks.Task AnUnmeasuredValue_IsADash()
    {
        var vm = new HistoricalAnalyticsViewModel();
        await vm.SetEmployeeSummaryDetail(new EmployeeSummaryRow { EmployeeId = "E1", EmployeeName = "A", HasGrade = false, ValueProjects = 0 });
        Assert.StartsWith("—", Metric(vm, "Value (Own Effect)").Value, StringComparison.Ordinal);
    }

    [Fact]
    public async System.Threading.Tasks.Task AFailedQuarterlyRead_IsNotCalledTooFewHours()
    {
        var vm = new HistoricalAnalyticsViewModel();
        var row = new EmployeeSummaryRow { EmployeeId = "E1", EmployeeName = "A" };
        await vm.SetEmployeeSummaryDetail(row);
        Assert.Contains("loading", Metric(vm, "Billable Time Trend").Tooltip, StringComparison.OrdinalIgnoreCase);
        await vm.SetQuarterlyHoursFailed();
        await vm.SetEmployeeSummaryDetail(row);
        Assert.Contains("could not be read", Metric(vm, "Billable Time Trend").Tooltip, StringComparison.Ordinal);
    }

    /// <summary>Row 10464: a job whose time corrections net to zero or less is not a project worked on; the count agrees with
    /// "Projects Worked On", and its hours are said, so the lines still add up to the person's total.</summary>
    [Fact]
    public async System.Threading.Tasks.Task TheWorking_CountsOnlyJobsWithHours_AndSaysWhatIsLeftOut()
    {
        var row = new EmployeeSummaryRow
        {
            EmployeeId = "E1", EmployeeName = "A", HasGrade = true, ProjectCount = 2, TotalEngHrs = 88,
            Working = new[]
            {
                new GradeWorkingLine("30001-01", "Job 1", "A", 60, 150, 1, "$25K - $50K", 160, 0.9),
                new GradeWorkingLine("30002-01", "Job 2", "A", 40, 150, 1, "$25K - $50K", 160, 0.9),
                new GradeWorkingLine("30003-01", "Job 3", "A", -12, 150, 1, "$25K - $50K", 160, 0.9),
            },
        };
        var vm = new HistoricalAnalyticsViewModel();
        await vm.SetEmployeeSummaryDetail(row);
        Assert.Contains(vm.DetailMetrics, m => m.Label.StartsWith("THE WORKING: 2 PROJECTS", StringComparison.Ordinal));
        Assert.DoesNotContain(vm.DetailMetrics, m => m.Label.StartsWith("30003-01", StringComparison.Ordinal));
        Assert.Equal("-12 h", Metric(vm, "Not counted as projects").Value);

        var sheet = GradeReviewSheet.Html(row, new DateTime(2026, 12, 21));
        Assert.DoesNotContain("30003-01", sheet, StringComparison.Ordinal);
        Assert.Contains("1 job whose time corrections net to -12 h", sheet, StringComparison.Ordinal);
    }

    [Fact]
    public void OnPerformanceSummary_TheAiIsNotGivenTheHiddenProjectTotals()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(new List<HistoricalProjectRow> { Job("1", "C", 10_000, 100, est: 100) });
        Assert.Contains("Projects on screen", AnalyticsAiService.BuildContext(vm), StringComparison.Ordinal);
        vm.ViewMode = HistoricalAnalyticsViewModel.PerformanceSummaryView;
        var people = AnalyticsAiService.BuildContext(vm);
        Assert.DoesNotContain("Projects on screen", people, StringComparison.Ordinal);
        Assert.DoesNotContain("Total Fee (filtered)", people, StringComparison.Ordinal);
        Assert.DoesNotContain("Budget Accuracy", people, StringComparison.Ordinal);
    }

    [Fact]
    public void AMedianWithNoSample_IsADash()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetFeeBandDetail(new FeeBandSummaryRow { Band = "x", ProjectCount = 1 });
        Assert.Equal("—", Metric(vm, "Median Fee Per Hour").Value);
        vm.SetConstructionTypeDetail(new ConstructionTypeSummaryRow { ConstructionType = "x", ProjectCount = 1 });
        Assert.Equal("—", Metric(vm, "Median Fee Per Hour").Value);
        var xaml = Window();
        Assert.DoesNotMatch(new Regex(@"Run Text=""\{Binding (WeightedEngPct|WeightedDraftPct|EngPct|DraftPct|MedianFeePerHr|P25FeePerHr|P75FeePerHr), [^""]*(:P0|:N0)\\\}"), xaml);
    }

    [Fact]
    public void BillingVelocity_CountsAnUnpostedInvoice()
    {
        // 3-1 (third review, 23 Dec): the test was named "posted only", the opposite of the rule since P5, and passed on the word "posted".
        var unposted = new HistoricalProjectRow
        {
            Wbs1 = "9", Pm = "B", Status = "C", OpenDate = new DateTime(2025, 1, 1), Fee = 200, EngHrs = 10, FeeBilled = 0, UnpostedFeeBilled = 100,
            RevenueTimeline = new List<PeriodRevenue> { new("202502", 100) },
        };
        var row = Assert.Single(PmPerformanceService.Build(new[] { unposted }));
        Assert.Equal((1.0, 0.5), (row.AvgMonthsToFirstBill, row.PctBilledWithin6Months));
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetPmSummaryDetail(new PmPerformanceSummaryRow { Pm = "A", ProjectCount = 1, TotalFee = 100 });
        Assert.All(new[] { "Avg Months to First Bill", "% Billed Within 6 Months" },
            l => Assert.Matches(new Regex("Every (other )?invoice counts, whether or not Deltek has posted its month"), Metric(vm, l).Tooltip));
        // No job with an estimate: nothing to average, so not "0 hrs".
        Assert.StartsWith("—", Metric(vm, "Avg Eng Delta").Value, StringComparison.Ordinal);
        Assert.StartsWith("—", Metric(vm, "Avg Draft Delta").Value, StringComparison.Ordinal);
    }

    [Fact]
    public void Typical_IsTheMiddle_NotExactlyHalfAboveAndHalfBelow()
    {
        var vm = new HistoricalAnalyticsViewModel();
        Assert.DoesNotContain("half of them are above", vm.GradeLegendTypical, StringComparison.Ordinal);
        Assert.DoesNotContain("half of them are above", Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsViewModel.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheShortTrustPoints_SayWhichVersionWasTested()
        => Assert.Contains(GradeTrust.MeasuredOn, GradeTrust.ShortPoints);

    [Fact]
    public void BudgetTexts_SayTheFormulaIsTheDefault()
    {
        var xaml = Window();
        Assert.DoesNotContain("(peer-based)", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("±50%", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("used to estimate the budget above", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("These are the same projects the system used", Help(), StringComparison.Ordinal);
        Assert.DoesNotContain("Primary: Peer", Source("Kor.Operations.App", "Financials", "MetricDefinitions", "Definitions.Historical.cs"), StringComparison.Ordinal);
    }

    // ── Staff Utilization ───────────────────────────────────────────────────────────────────────

    private static StaffUtilizationRow Staff(StaffUtilizationPeriod p, DateTime asOf, double reg, double billable, bool hasEntries, double leave = 0)
        => StaffUtilizationRow.Build(p, asOf, "E1", "Ann", 0, 0, reg, 0, billable, leave, 0, 0, 0, hasEntries);

    [Fact]
    public void AStaffMemberWithNoTime_HasNoBillablePercentOrCost()
    {
        var asOf = new DateTime(2026, 12, 21);
        var row = Staff(StaffUtilizationPeriod.Weeks12, asOf, 0, 0, hasEntries: false);
        Unknown(row.BillablePct);
        Unknown(row.CostPerBillableHr);
        Assert.NotEqual("Low", row.BillableStatus);
        var ai = StaffUtilizationWindow.BuildContextText(new[] { row }, 1);
        Assert.DoesNotContain("Avg hours vs target 0", ai, StringComparison.Ordinal);   // round 2, P12: the figure's own name
        Assert.Contains("Avg hours vs target n/a", ai, StringComparison.Ordinal);
        var summary = StaffHoursDetailWindow.BuildSummary(row);
        Assert.Contains("Hours vs target: No time", summary, StringComparison.Ordinal);
        Assert.Contains("Billable: —", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void AllHoursNonBillable_IsZeroPercent_AndNoCostPerBillableHour()
    {
        var row = Staff(StaffUtilizationPeriod.Weeks12, new DateTime(2026, 12, 21), 450, 0, hasEntries: true);
        Assert.Equal(0.0, (double?)row.BillablePct);
        Assert.Equal("Low", row.BillableStatus);
        Unknown(row.CostPerBillableHr);
    }

    [Fact]
    public void TheYearToDate_StartsOnTheFirstOfJanuary_WhenTheWindowWasOpenedYesterday()
    {
        var ytd = StaffUtilizationPeriod.Options(new DateTime(2026, 12, 20)).Single(o => o.ShortLabel == "YTD");
        var row = Staff(ytd, new DateTime(2026, 12, 21), 100, 100, hasEntries: true);
        Assert.Equal(new DateTime(2026, 1, 1), row.PeriodStart);
    }

    [Fact]
    public void StaffTexts_SayWhatIsCounted()
    {
        var def = Source("Kor.Operations.App", "Financials", "MetricDefinitions", "Definitions.StaffUtilization.cs");
        Assert.DoesNotContain("healthy billable workload", def, StringComparison.Ordinal);
        Assert.Contains("SUM(tkDetail.OvtHrs + SpecialOvtHrs)", def, StringComparison.Ordinal);
        var drill = Source("Kor.Operations.App", "PMTools", "StaffHoursDetailWindow.xaml.cs");
        Assert.DoesNotContain("{projectRows.Count} projects", drill, StringComparison.Ordinal);
        Assert.Contains("pick {period.Label} again to retry", Source("Kor.Operations.App", "PMTools", "StaffUtilizationWindow.xaml.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("if (Math.Abs(totalHours) < 0.005) continue;", Source("Kor.Operations.App", "PMTools", "CalendarHeatmapPanel.xaml.cs"), StringComparison.Ordinal);
    }
}
