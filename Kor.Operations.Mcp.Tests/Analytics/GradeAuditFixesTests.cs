#nullable enable
using System.Collections.Generic;
using System.Linq;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.Mcp.Tests.Analytics;

/// <summary>
/// Codex whole audit of 20 Dec, grades (D28, D30, D31, D32, D33). Compares: that an older job feeds the value fit at less weight, who is
/// graded, signed netting before the 500-hour test, the career billable base, and a grade with no value estimate, on
/// fixed rows. Does NOT compare: the Deltek SQL (EMCompany read once per ID, future dates cut; read in code and the
/// live before/after run) or the ID links (approved list, separate tests). Same-class fault it would miss: a second
/// place that reads lifetime hours into the grade (only Build and ContributionModel are exercised).
/// </summary>
public sealed class GradeAuditFixesTests
{
    private static HistoricalProjectRow Project(string wbs1, double fee, double billed, double prodHrs)
        => new() { Wbs1 = wbs1, Name = wbs1, Fee = fee, FeeBilled = billed, EngHrs = prodHrs };

    private static EmployeeProjectHours Hours(string id, string wbs1, double recentEng, double lifetimeEng, bool gradable = true)
        => new()
        {
            EmployeeId = id, SourceEmployeeId = id, EmployeeName = id, Wbs1 = wbs1,
            EngHrs = lifetimeEng, TotalHrs = lifetimeEng, BillableHrs = lifetimeEng,
            RecentEngHrs = recentEng, RecentTotalHrs = recentEng, RecentBillableHrs = recentEng,
            IsGradable = gradable,
        };

    /// <summary>It was the reverse until 23 Dec (D28, #157824): a job of before the review period was not in the fit. Ian's "switch" (#160720) puts it back, at less
    /// weight; the weights themselves are tested in the App tests (GradeValueSince2020Tests).</summary>
    [Fact]
    public void AJobOfBeforeTheReviewPeriod_MovesTheValueFit_LessThanARecentOne()
    {
        var projects = new Dictionary<string, HistoricalProjectRow>
        {
            ["P1"] = Project("P1", 100_000, 100_000, 1000),
            ["P2"] = Project("P2", 100_000, 100_000, 1000),
            ["GOOD"] = Project("GOOD", 100_000, 100_000, 500),   // twice the rate of the other two
        };
        ContributionEstimate A(int goodJobsYear) => ContributionModel.Fit(projects, new[] { Dated.Row("A", "P1", 2026, 4, 600), Dated.Row("B", "P2", 2026, 4, 600), Dated.Row("A", "GOOD", goodJobsYear, 4, 500) },
            new Dictionary<string, string>(), EmployeePerformanceService.BandMedians(projects.Values))["A"];
        Assert.True(1 < A(2021).Effect && A(2021).Effect < A(2026).Effect);
        Assert.Equal(2, A(2021).Projects);
    }

    [Fact]
    public void D30_AFormerColleague_CountsInTheTeam_ButIsNotGraded()
    {
        var projects = new List<HistoricalProjectRow> { Project("P1", 100_000, 100_000, 1000), Project("P2", 100_000, 100_000, 1000) };
        var hours = new List<EmployeeProjectHours>
        {
            Hours("A", "P1", 300, 300), Hours("A", "P2", 300, 300),
            Hours("C", "P1", 300, 300), Hours("C", "P2", 300, 300),
            Hours("LEAVER", "P1", 900, 900, gradable: false),
        };
        var rows = Dated.Build(projects, hours, new List<string>());
        Assert.DoesNotContain(rows, r => r.EmployeeId == "LEAVER");
        var fit = Dated.Fit(projects.ToDictionary(p => p.Wbs1), hours);
        Assert.True(fit.ContainsKey("LEAVER")); // in P1's team, so A's share of P1 is 300 of 1,500, not 300 of 600
    }

    [Fact]
    public void D31_ACorrectionOnAnotherJob_IsNettedBeforeThe500HourTest()
    {
        var projects = new List<HistoricalProjectRow> { Project("P1", 100_000, 100_000, 1000), Project("P2", 100_000, 100_000, 100) };
        var hours = new List<EmployeeProjectHours> { Hours("A", "P1", 510, 510), Hours("A", "P2", -20, -20) };
        var row = Assert.Single(Dated.Build(projects, hours, new List<string>()));
        Assert.Equal(490, row.TotalEngHrs, 6);
        Assert.False(row.HasGrade);
    }

    [Fact]
    public void D32_CareerBillable_LeavesLeaveOut()
    {
        var projects = new List<HistoricalProjectRow> { Project("P1", 100_000, 100_000, 1000) };
        var hours = new List<EmployeeProjectHours>
        {
            Hours("A", "P1", 80, 80),
            new() { EmployeeId = "A", SourceEmployeeId = "A", EmployeeName = "A", Wbs1 = "99999-05", TotalHrs = 20, LeaveHrs = 20, RecentTotalHrs = 20, RecentLeaveHrs = 20 },
        };
        var row = Assert.Single(Dated.Build(projects, hours, new List<string>()));
        Assert.Equal(1.0, row.CareerBillablePct, 6); // 80 of 80 available, as in the period
    }

    [Fact]
    public void D33_NoRecentProduction_IsNotAJobTitle()
    {
        var projects = new List<HistoricalProjectRow> { Project("P1", 100_000, 100_000, 1000) };
        var hours = new List<EmployeeProjectHours> { Hours("A", "P1", 0, 2000) };
        var row = Assert.Single(Dated.Build(projects, hours, new List<string>()));
        Assert.Equal("No recent production", row.GradeRole);
        Assert.False(row.HasGrade);
    }
}
