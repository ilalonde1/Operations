#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kor.Operations.Financials;
using Kor.Operations.Mcp.Tests.Analytics;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Round 2, accountant, A3 (row 10464; the lead's ruling of 21 Dec, waiting for Ian's yes): Deltek's timesheets begin on
/// 1 January 2019 and its billing does not, so a job with labour before that date has all its billing and only part of its
/// hours. Such a job is left out of the dollars-per-hour rates of the PM, DM and staff grades, and stays in the other parts.
/// COMPARES, on fixed rows: the job's own rate, the fee-band medians, the value index, the fee credited and the career
/// rate of a person; a manager's fee, billed and internal rate per hour, with the totals and the delivery part unchanged;
/// the reason given to a person left with no rated job; and, as source text, that the one query counts the ROWS that hold
/// labour, not their sum. DOES NOT COMPARE: any figure read from Deltek (DeltekProofLiveTests does), the rates of the
/// Analytics project grid, its Fee Bands, Construction Type and YoY tabs, or PM Tools' Billed/Hours, which still divide
/// by the hours Deltek has. A same-class fault it would NOT catch: a job whose early labour was posted with no
/// PRSummaryMain row at all.
/// </summary>
public sealed class Round2AccountantA3Tests
{
    private static HistoricalProjectRow Job(string id, double billed, double hours, int earlyRows = 0, string pm = "A", double estimate = 0, double sub = 0) => new()
    {
        Wbs1 = id, Name = id, Pm = pm, Status = "C", Fee = billed, FeeBilled = billed, EngHrs = hours, EstEngBudget = estimate, SubCost = sub,
        LaborRowsBeforeTimesheets = earlyRows,
    };

    private static EmployeeProjectHours H(string id, string job, double hours) => new()
    {
        EmployeeId = id, SourceEmployeeId = id, EmployeeName = id, Wbs1 = job, EngHrs = hours, TotalHrs = hours, BillableHrs = hours,
        RecentEngHrs = hours, RecentTotalHrs = hours, RecentBillableHrs = hours,
    };

    [Fact]
    public void AJobWithLabourBefore2019_HasNoRate_AndSetsNoMedian()
    {
        var whole = Job("1", 100_000, 1_000);
        var early = Job("2", 100_000, 100, earlyRows: 3);   // 1,000 $/h on the hours Deltek holds
        Assert.False(whole.HoursIncomplete);
        Assert.True(early.HoursIncomplete);
        Assert.Equal(100, EmployeePerformanceService.BilledPerHour(whole));
        Assert.Equal(0, EmployeePerformanceService.BilledPerHour(early));
        var medians = EmployeePerformanceService.BandMedians(new[] { whole, early });
        Assert.Equal(100, medians[EmployeePerformanceService.FeeBandOf(whole)]);   // 550 with the early job in
        Assert.Null(EmployeePerformanceService.ProjectIndex(early, medians));
        Assert.Equal(1.0, EmployeePerformanceService.ProjectIndex(whole, medians));
    }

    [Fact]
    public void APersonsRates_LeaveTheJobOut_AndKeepItsHours()
    {
        var jobs = new[] { Job("1", 100_000, 1_000), Job("2", 100_000, 100, earlyRows: 1), Job("3", 100_000, 1_000) };
        var hours = new[] { H("A", "1", 600), H("A", "2", 100), H("B", "1", 400), H("B", "3", 1_000) };
        var a = Dated.Build(jobs, hours, new List<string>()).Single(r => r.EmployeeId == "A");
        Assert.Equal(700, a.TotalEngHrs);                 // the hours stay
        Assert.Equal(100, a.UnratedProductionHrs);
        Assert.Equal(60_000, a.AttributedFee, 3);         // 600 h at 100; 160,000 with job 2 at 1,000 $/h
        Assert.Equal(100, a.FeePerHr, 3);
        Assert.Equal(100, a.CareerFeePerHr, 3);
        var line = Assert.Single(a.Working, w => w.Wbs1 == "2");
        Assert.True(line.HoursIncomplete);
        Assert.Equal(0, line.BandMedianPerHour);
    }

    [Fact]
    public void APersonLeftWithNoRatedJob_IsNotMeasured_NotGivenANeutralScore()
    {
        var jobs = new[] { Job("2", 100_000, 2_000, earlyRows: 1), Job("3", 100_000, 1_000) };
        var hours = new[] { H("A", "2", 600), H("C", "2", 600), H("B", "3", 600), H("D", "3", 400) };
        var a = Dated.Build(jobs, hours, new List<string>()).Single(r => r.EmployeeId == "A");
        Assert.False(a.HasGrade);
        Assert.Contains("labour before 2019", a.NoGradeReason);
        Assert.Equal(0, a.FeePerHr);
    }

    [Fact]
    public void AManagersRates_LeaveTheJobOut_TotalsKeepIt()
    {
        var jobs = new[]
        {
            Job("1", 100_000, 1_000, estimate: 1_000, sub: 10_000),
            Job("2", 300_000, 100, earlyRows: 2, estimate: 50, sub: 30_000),   // over budget on the hours Deltek holds
        };
        var row = Assert.Single(PmPerformanceService.Build(jobs));
        Assert.Equal(2, row.ProjectCount);
        Assert.Equal(1, row.UnratedJobs);
        Assert.Equal(400_000, row.TotalFee);
        Assert.Equal(1_100, row.TotalEngHrs);
        Assert.Equal(100, row.BilledPerHr, 6);        // 363.64 with the early job in
        Assert.Equal(100, row.AvgFeePerHr, 6);
        Assert.Equal(90, row.InternalFeePerHr, 6);
        Assert.Equal(100, row.DeliveryHealthScore);   // round 3, C3: the early job is out of delivery too (1 of 1; it was 1 of 2, 50)
    }

    // Round 3, C3 (waits for Ian's yes): the same job, whose hours are incomplete, is also out of delivery, estimation and Budget Accuracy.
    [Fact]
    public void C3_AManagersDeliveryAndEstimation_LeaveTheJobOut()
    {
        var jobs = new[]
        {
            Job("1", 100_000, 1_000, estimate: 1_000),
            Job("2", 300_000, 100, earlyRows: 2, estimate: 50),   // 100 h on record against 50 estimated: the rest of its hours are not in Deltek
        };
        var row = Assert.Single(PmPerformanceService.Build(jobs));
        Assert.Equal(100, row.DeliveryHealthScore);
        Assert.Equal(1, row.EstimatedEngJobs);          // 2 with the early job in
        Assert.Equal(0, row.EngErrorPct, 6);            // 50 of 1,050 estimated hours with it in
        Assert.Equal(2, row.ProjectCount);              // still in every total
        Assert.Contains("delivery and estimation parts of the PM and drafting manager grades", HistoricalProjectRow.HoursIncompleteRule);
        Assert.Contains("Budget Accuracy", HistoricalProjectRow.HoursIncompleteRule);
        var vm = File.ReadAllText(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", "PMTools", "HistoricalAnalyticsViewModel.cs"));
        Assert.Contains("r.TotalEngDraft >= MinProdHrs && isClosed && !r.HoursIncomplete", vm);   // the Budget Accuracy card
        var own = File.ReadAllText(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", "Kor.Transmittals.App.Tests", "Financials", "DeltekProof", "Independent.People.cs"));
        // the proof's own side: delivery, estimation and Budget Accuracy from the raw rows
        Assert.Contains("g.Where(x => !x.Early).Select(scored)", own);
        Assert.Contains("g.Where(x => !x.Early && !x.J.M.Active).Select(scored)", own);
        Assert.Contains("sample.Where(x => !x.Early && !x.J.M.Active", own);
    }

    [Fact]
    public void AManagerWithNoSuchJob_IsUnchanged()
    {
        var row = Assert.Single(PmPerformanceService.Build(new[] { Job("1", 100_000, 1_000), Job("3", 50_000, 250) }));
        Assert.Equal(0, row.UnratedJobs);
        Assert.Equal(120, row.BilledPerHr, 6);
    }

    [Fact]
    public void TheOneQuery_CountsTheRowsThatHoldLabour_NotTheirSum()
    {
        var sql = JobCostSql.LaborBeforeTimesheetsPerWbs1("Cat");
        Assert.Contains("SUM(CASE WHEN COALESCE(LaborCost, 0) <> 0 THEN 1 ELSE 0 END) AS LaborRows", sql);
        Assert.Contains("Period < 201901", sql);
        var service = File.ReadAllText(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.Business", "Analytics", "ProjectAnalyticsService.cs"));
        Assert.Contains("ISNULL(earlier.LaborRows, 0) AS LaborRowsBeforeTimesheets", service);
        Assert.Single(service.Split("LaborBeforeTimesheetsPerWbs1").Skip(1));   // read once: no second query
    }

    [Fact]
    public void TheRuleIsSaid_WhereverAGradeIsExplained()
    {
        Assert.Contains("1 January 2019", HistoricalProjectRow.HoursIncompleteRule);
        Assert.Contains("not in Deltek", HistoricalProjectRow.HoursIncompleteRule);
        Assert.EndsWith(HistoricalProjectRow.HoursIncompleteRule, EmployeePerformanceService.PeriodRule);
        var row = Assert.Single(PmPerformanceService.Build(new[] { Job("1", 100_000, 1_000), Job("2", 100_000, 100, earlyRows: 1) }));
        Assert.Contains("Left out here: 1 of 2 jobs.", HistoricalAnalyticsViewModel.UnratedNote(row));
        Assert.True(FinancialMetricDefinitions.TryGet("Hist_PM_FeePerHr", out var definition));
        Assert.Contains(HistoricalProjectRow.HoursIncompleteRule, definition.Description);
    }
}
