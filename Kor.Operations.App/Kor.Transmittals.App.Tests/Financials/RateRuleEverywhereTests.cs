#nullable enable
using System;
using System.IO;
using System.Linq;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Item 1 of the leftovers (row 10464, 21 Dec; waits for Ian's yes): the rule of the grades' rates, "a job with labour
/// before 1 January 2019 is left out of dollars per hour, because its hours from before that date are not in Deltek",
/// on every other dollars-per-hour figure.
/// COMPARES, on fixed rows: a job's Fee/Hr and Net$/Hr and its reason; the $/Hr, Net$/Hr, Med $/Hr and the count left out of
/// Fee Bands, Construction Type and YoY Trend, with their totals unchanged; the project median, its sample and the count
/// left out; the dash shown for no rate; and, as source text, that the screens format no rate as a dash, that each of the
/// three tables has its count column, that PM Tools takes the flag from the read it already makes, and what the /ask tools give.
/// DOES NOT COMPARE: any figure read from Deltek (DeltekProofLiveTests does); the rendered cells; the per-phase $/Hr of
/// the project detail window and the firm's blended fee per hour in the AI context, which this rule has not reached.
/// A same-class fault it would NOT catch: a new dollars-per-hour figure added later that divides by the hours on its own.
/// </summary>
public sealed class RateRuleEverywhereTests
{
    private static HistoricalProjectRow Job(string id, double fee, double hours, int earlyRows = 0, double sub = 0) => new()
    {
        Wbs1 = id, Name = id, Pm = "A", Status = "C", Fee = fee, FeeBilled = fee, EngHrs = hours, SubCost = sub,
        OpenDate = new DateTime(2020, 3, 1), ConstructionType = "Concrete", LaborRowsBeforeTimesheets = earlyRows,
    };

    private static string Source(params string[] path)
        => File.ReadAllText(Path.Combine(path.Prepend(XamlStaticResourceOrderTests.GetRepoRoot()).ToArray()));

    private static readonly HistoricalProjectRow Whole = Job("1", 100_000, 1_000, sub: 10_000);
    private static readonly HistoricalProjectRow Early = Job("2", 100_000, 100, earlyRows: 3);   // 1,000 $/h on the hours Deltek holds

    [Fact]
    public void AJobLeftOut_HasNoRate_AndSaysWhy()
    {
        Assert.Equal(100, Whole.FeePerHr);
        Assert.Equal(90, Whole.NetFeePerHr);
        Assert.Null(Whole.RateReason);
        Assert.Equal(0, Early.FeePerHr);       // 1,000 before the rule
        Assert.Equal(0, Early.NetFeePerHr);
        Assert.Equal(HistoricalProjectRow.RateRule, Early.RateReason);
        Assert.Equal("A job with labour before 1 January 2019 is left out of dollars per hour, because its hours from before that date are not in Deltek.", HistoricalProjectRow.RateRule);
        Assert.Equal("—", HistoricalAnalyticsViewModel.RateText(Early.FeePerHr));
        Assert.Equal("$100", HistoricalAnalyticsViewModel.RateText(Whole.FeePerHr));
    }

    [Fact]
    public void EachTable_RatesTheWholeJobsOnly_CountsTheRest_AndKeepsItsTotals()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(new[] { Whole, Early }.ToList());

        var band = Assert.Single(vm.FeeBandRows);
        Assert.Equal((2, 200_000.0, 1), (band.ProjectCount, band.TotalFee, band.UnratedJobs));
        Assert.Equal(100, band.AvgFeePerHr, 6);        // 200,000 / 1,100 = 182 before the rule
        Assert.Equal(90, band.AvgNetFeePerHr, 6);
        Assert.Equal(100, band.MedianFeePerHr, 6);     // 550 before
        Assert.EndsWith("Left out here: 1 of 2 jobs.", band.RateNote);
        Assert.StartsWith(HistoricalProjectRow.RateRule, band.RateNote);

        var type = Assert.Single(vm.ConstructionTypeRows);
        Assert.Equal((2, 200_000.0, 1), (type.ProjectCount, type.TotalFee, type.UnratedJobs));
        Assert.Equal(100, type.AvgFeePerHr, 6);
        Assert.Equal(90, type.AvgNetFeePerHr, 6);
        Assert.Equal(100, type.MedianFeePerHr, 6);

        var year = Assert.Single(vm.YearTrendRows);
        Assert.Equal((2, 200_000.0, 1), (year.ProjectCount, year.TotalFee, year.UnratedJobs));
        Assert.Equal(100, year.AvgFeePerHr, 6);
        Assert.Equal(90, year.AvgNetFeePerHr, 6);
        Assert.Contains("Left out here: 1 of 2 jobs.", year.FeePerHrNote);

        Assert.Equal(100, vm.MedianFeePerHr, 6);
        Assert.Equal(1, vm.FeePerHrSample);
        Assert.Equal(90, vm.AvgNetFeePerHr, 6);
        Assert.Equal(1, vm.UnratedCount);
        Assert.EndsWith("Left out here: 1 of 2 jobs.", vm.RateNote);
    }

    [Fact]
    public void ATableRowOfLeftOutJobsOnly_HasNoRate_AndATableWithNone_SaysNone()
    {
        var only = Assert.Single(YearTrendService.Build(new[] { Early }));
        Assert.Equal(0, only.AvgFeePerHr);
        Assert.Equal(0, only.AvgNetFeePerHr);
        Assert.Equal(1, only.UnratedJobs);
        Assert.Equal(100_000, only.TotalFee);
        var none = Assert.Single(YearTrendService.Build(new[] { Whole }));
        Assert.Equal(0, none.UnratedJobs);
        Assert.EndsWith("None of these jobs is left out.", none.RateNote);
    }

    [Fact]
    public void YoYTrend_SaysItsRateIsFeeOverHoursSoFar_NotAFinishedJobRate()
    {
        var year = Assert.Single(YearTrendService.Build(new[] { Whole }));
        Assert.Contains("hours logged so far, finished or not", year.FeePerHrNote);
        Assert.DoesNotContain("is the firm getting more efficient", Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsViewModel.cs"));
        var xaml = Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml");
        Assert.Equal(3, xaml.Split("finished or not: a job still open adds its whole fee and only its hours to date").Length - 1);   // the three tables
        Assert.DoesNotContain("Fee per production hour for this year", xaml);
    }

    [Fact]
    public void TheScreens_ShowADashForNoRate_AndEachTableCountsTheJobsLeftOut()
    {
        var analytics = Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml");
        Assert.DoesNotContain("FeePerHr, StringFormat='$\\{0:N0\\}'", analytics);
        Assert.Equal(3, analytics.Split("Header=\"No rate\" Binding=\"{Binding UnratedJobs").Length - 1);
        Assert.Equal(2, analytics.Split("<Setter Property=\"ToolTip\" Value=\"{Binding RateReason}\"/>").Length - 1);   // the job list's two cells
        Assert.Equal(2, analytics.Split("ToolTip=\"{Binding RateReason}\"").Length - 1);                                  // the detail panel's two
        Assert.Contains("{Binding UnratedText, Mode=OneWay}", analytics);
        var overview = Source("Kor.Operations.App", "Financials", "FinancialsWindow.xaml");
        Assert.DoesNotContain("PerHoursCad, StringFormat={}{0:C2}", overview);
        var meeting = Source("Kor.Operations.App", "PMTools", "WorkloadMeetingWindow.xaml");
        Assert.DoesNotContain("FeePerHours, StringFormat={}{0:C0}", meeting);
        Assert.DoesNotContain("BilledPerHoursWithUnposted, StringFormat={}{0:C0}", meeting);
    }

    [Fact]
    public void PmTools_TakesTheFlagFromTheReadItAlreadyMakes_AndItsExportWritesTheReason()
    {
        var service = Source("Kor.Operations.App", "Financials", "FinancialsService.cs");
        Assert.Single(service.Split("JobCostSql.LaborBeforeTimesheetsPerWbs1(").Skip(1));   // no new query
        Assert.Contains("result[GetTrimmed(r, 0)] = (GetDouble(r, 1), (int)GetDouble(r, 2));", service);
        Assert.Contains("FeePerHours    = el.Rows == 0 && feeHoursDen > 0 ? (totalFee / feeHoursDen) : 0.0,", service);
        Assert.Contains("BilledPerHours = el.Rows > 0 ? 0.0 : SafeDiv(feeBilled, billedHoursDen),", service);
        Assert.Contains("BilledPerHoursWithUnposted = el.Rows > 0 ? 0.0 : SafeDiv(feeBilled + unpostedFeeBilled, billedHoursDen),", service);
        var row = new FinancialsProjectRow { EarlierLaborRows = 2 };
        Assert.True(row.HoursIncomplete);
        Assert.Equal(HistoricalProjectRow.RateRule, row.RateReason);
        Assert.Null(new FinancialsProjectRow().RateReason);
        var export = Source("Kor.Operations.App", "PMTools", "PmToolsExportService.cs");
        Assert.Equal(4, export.Split("WriteRate(").Length - 2);   // the four rate cells; the fifth is the method itself
        Assert.StartsWith("—", PmToolsExportService.NoRateText);
        Assert.Contains("1 January 2019", PmToolsExportService.NoRateText);
    }

    [Fact]
    public void TheAskTools_GiveNoRate_AndTheReason()
    {
        var detail = Source("Kor.Operations.Mcp", "Tools", "ProjectDetailTool.cs");
        Assert.Contains("feePerHr = row.HoursIncomplete ? (double?)null : row.FeePerHr,", detail);
        Assert.Contains("netFeePerHr = row.HoursIncomplete ? (double?)null : row.NetFeePerHr,", detail);
        Assert.Contains("noRateReason = row.RateReason,", detail);
        var yoy = Source("Kor.Operations.Mcp", "Tools", "ProjectYoYTrendTool.cs");
        Assert.Contains("unratedJobs = r.UnratedJobs,", yoy);
        Assert.Contains("HistoricalProjectRow.RateRule", yoy);
        Assert.Contains(HistoricalProjectRow.RateRule, FinancialMetricDefinitions.Definitions["Hist_FeePerHr"].Description);
        Assert.Contains(HistoricalProjectRow.RateRule, FinancialMetricDefinitions.Definitions["PmTools_FeePerHours"].Description);
        Assert.Contains(HistoricalProjectRow.RateRule, FinancialMetricDefinitions.Definitions["PmTools_BilledPerHours"].Description);
    }
}
