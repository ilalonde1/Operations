#nullable enable
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.Mcp.Tests.Analytics;

public sealed class PerformanceScoringTests
{
    [Fact]
    public void ScorePmDmGroups_ComputesPercentilesAndComposite()
    {
        var rows = new List<PmPerformanceSummaryRow>
        {
            PmRow(avgEngDelta: 0.10, feePerHour: 100),
            PmRow(avgEngDelta: 0.20, feePerHour: 200),
            PmRow(avgEngDelta: 0.40, feePerHour: 300),
        };

        PerformanceScoring.ScorePmDmGroups(rows);

        Assert.Equal(100.0, rows[0].EstimationAccuracyScore, 6);
        Assert.Equal(50.0, rows[1].EstimationAccuracyScore, 6);
        Assert.Equal(0.0, rows[2].EstimationAccuracyScore, 6);
        Assert.Equal(0.0, rows[0].RevenueEfficiencyScore, 6);
        Assert.Equal(50.0, rows[1].RevenueEfficiencyScore, 6);
        Assert.Equal(100.0, rows[2].RevenueEfficiencyScore, 6);
        Assert.Equal(74.0, rows[0].PerformanceScore, 6);
        Assert.Equal(69.0, rows[1].PerformanceScore, 6);
        Assert.Equal(64.0, rows[2].PerformanceScore, 6);
    }

    [Fact]
    public void ScorePmDmGroups_AZeroErrorRanksBest_AndNoEstimatedJobIsNotRanked()
    {
        // D22 (Codex 20 Dec, round 2): a perfect estimate (error 0) used to be left unranked at 50, as if unmeasured.
        var rows = new List<PmPerformanceSummaryRow>
        {
            PmRow(avgEngDelta: 0.0, feePerHour: 100),
            PmRow(avgEngDelta: 10.0, feePerHour: 100),
            PmRow(avgEngDelta: -20.0, feePerHour: 100),
            PmRow(avgEngDelta: 0.0, feePerHour: 100, estimatedJobs: 0),   // no estimated job: unmeasured
        };

        PerformanceScoring.ScorePmDmGroups(rows);

        Assert.Equal(100.0, rows[0].EstimationAccuracyScore, 6);
        Assert.Equal(50.0, rows[1].EstimationAccuracyScore, 6);
        Assert.Equal(0.0, rows[2].EstimationAccuracyScore, 6);
        Assert.Equal(50.0, rows[3].EstimationAccuracyScore, 6);   // the neutral start value, not ranked
    }

    [Fact]
    public void ScoreWithinRole_ComparesEachPartWithTheTypicalPersonInTheRole()
    {
        // Row 10365: no ranking. Typical = the median graded person of the same role; 100 = typical;
        // score = 75 + 0.8 x (billable - 100) + 1.2 x (value - 100).
        var rows = new List<EmployeeSummaryRow>
        {
            Employee("E1", feePerHour: 100, constructionType: "Tower", value: 0.9),
            Employee("E2", feePerHour: 200, constructionType: "Tower", value: 1.0),
            Employee("E3", feePerHour: 300, constructionType: "Tower", value: 1.1, billable: 0.88),
            Employee("D1", feePerHour: 400, constructionType: "Retail", value: 1.3, role: "Drafting"),
        };
        PerformanceScoring.ScoreEmployeesSecondPass(rows);

        Assert.Equal(90.0, rows[0].EfficiencyScore, 6);
        Assert.Equal(100.0, rows[1].EfficiencyScore, 6);
        Assert.Equal(110.0, rows[2].EfficiencyScore, 6);
        Assert.Equal(110.0, rows[2].BillableRateScore, 6);   // 88% against a typical 80%
        Assert.Equal(63.0, rows[0].ProductivityScore, 6);     // 75 + 1.2 x -10
        Assert.Equal(75.0, rows[1].ProductivityScore, 6);     // exactly typical = B
        Assert.Equal(95.0, rows[2].ProductivityScore, 6);     // 75 + 0.8 x 10 + 1.2 x 10
        Assert.Equal(3, rows[0].RoleGroupSize);
        // D104 (Codex 20 Dec): alone in a role there is nobody to compare with, so no grade (it used to be its own
        // typical person and score exactly 75 whatever the work).
        Assert.False(rows[3].HasGrade);
        Assert.Equal(0.0, rows[3].ProductivityScore, 6);
        Assert.Contains("to compare with", rows[3].NoGradeReason);
    }

    [Fact]
    public void ScoreWithinRole_UngradedRowsScoreZeroAndDoNotMoveTheTypical()
    {
        var rows = new List<EmployeeSummaryRow>
        {
            Employee("E1", feePerHour: 100, constructionType: "", value: 1.0),
            Employee("E2", feePerHour: 100, constructionType: "", value: 1.2),
            Employee("E3", feePerHour: 100, constructionType: "", value: 9.0, graded: false),
        };

        PerformanceScoring.ScoreEmployeesSecondPass(rows);

        Assert.Equal(0.0, rows[2].ProductivityScore, 6);
        Assert.Equal("n/a", rows[2].ProductivityGrade);
        Assert.Equal(2, rows[0].RoleGroupSize);
        // Typical value = median of 1.0 and 1.2 = 1.1, unmoved by the ungraded 9.0.
        Assert.Equal(1.0 / 1.1 * 100, rows[0].EfficiencyScore, 6);
    }

    [Fact]
    public void ScoreFromParts_IsHeldWithinZeroAndOneHundred()
    {
        Assert.Equal(75.0, PerformanceScoring.ScoreFromParts(100, 100), 6);
        Assert.Equal(100.0, PerformanceScoring.ScoreFromParts(150, 200), 6);
        Assert.Equal(0.0, PerformanceScoring.ScoreFromParts(0, 0), 6);
    }

    /// <summary>Ian, 24 Dec 2026: "make the grade spreads larger". Every score moves twice as far from typical; the parts keep their 40 and
    /// 60 shares of it, and the likely range widens by the same two times.</summary>
    [Fact]
    public void ScoreFromParts_MovesTwiceAsFarFromTypical()
    {
        Assert.Equal(95.0, PerformanceScoring.ScoreFromParts(110, 110), 6);   // 10 points above on both parts; it was 85
        Assert.Equal(83.0, PerformanceScoring.ScoreFromParts(110, 100), 6);   // 40% of the 20
        Assert.Equal(87.0, PerformanceScoring.ScoreFromParts(100, 110), 6);   // 60% of the 20
        Assert.Equal(55.0, PerformanceScoring.ScoreFromParts(90, 90), 6);

        var rows = new List<EmployeeSummaryRow>
        {
            Employee("E1", feePerHour: 100, constructionType: "Tower", value: 1.0),
            Employee("E2", feePerHour: 100, constructionType: "Tower", value: 1.0),
        };
        rows[0].ValueLow = 0.9; rows[0].ValueHigh = 1.05;
        PerformanceScoring.ScoreEmployeesSecondPass(rows);
        Assert.Equal((63.0, 81.0), (rows[0].ScoreLow, rows[0].ScoreHigh));   // 75 - 12 to 75 + 6; it was 69 to 78
    }

    [Fact]
    public void ScoreMethods_EmptyInputs_DoNotThrow()
    {
        PerformanceScoring.ScorePmDmGroups([]);
        PerformanceScoring.ScoreEmployeesSecondPass([]);
    }

    [Fact]
    public void ScoreEmployeesSecondPass_ComputesPeerComparison()
    {
        var rows = new List<EmployeeSummaryRow>
        {
            Employee("E1", feePerHour: 100, constructionType: "Tower"),
            Employee("E2", feePerHour: 200, constructionType: "Tower"),
            Employee("E3", feePerHour: 300, constructionType: "Tower"),
            Employee("E4", feePerHour: 400, constructionType: "Retail"),
        };

        PerformanceScoring.ScoreEmployeesSecondPass(rows);

        Assert.Equal(250.0, rows[0].PeerGroupMedianFeePerHr, 6);
        Assert.Equal(40.0, rows[0].VsPeerPct, 6);
        Assert.Equal(2, rows[0].PeerCount);
        Assert.Equal(200.0, rows[1].PeerGroupMedianFeePerHr, 6);
        Assert.Equal(100.0, rows[1].VsPeerPct, 6);
        Assert.Equal(2, rows[1].PeerCount);
        Assert.Equal(0.0, rows[3].PeerGroupMedianFeePerHr, 6);
        Assert.Equal(0, rows[3].PeerCount);
    }

    [Fact]
    public void Median_HandlesEmptyOddAndEvenInputs()
    {
        Assert.Equal(0.0, PerformanceScoring.Median([]), 6);
        Assert.Equal(3.0, PerformanceScoring.Median([5.0, 1.0, 3.0]), 6);
        Assert.Equal(4.0, PerformanceScoring.Median([8.0, 2.0, 6.0, 2.0]), 6);
    }

    // D22 round 2: estimation ranks the mean absolute per-job error over the estimated jobs, so the helper sets those
    // (one estimated job, its error the given delta's size); AvgEngDelta is kept as the signed figure the detail shows.
    private static PmPerformanceSummaryRow PmRow(double avgEngDelta, double feePerHour, int estimatedJobs = 1)
        => new()
        {
            TotalFee = feePerHour * 10.0,
            TotalFeeBilled = feePerHour * 10.0,   // billed in full: the revenue part ranks billed per hour (Ian 21 Dec)
            TotalEngHrs = 10.0,
            AvgEngDelta = avgEngDelta,
            MeanAbsEngError = Math.Abs(avgEngDelta),
            EstimatedEngJobs = estimatedJobs,
            DeliveryHealthScore = 80.0,
            ArManagementScore = 100.0,
        };

    private static EmployeeSummaryRow Employee(string id, double feePerHour, string constructionType,
        double value = 1.0, double billable = 0.80, string role = "Engineering", bool graded = true)
        => new()
        {
            EmployeeId = id,
            TotalEngHrs = 10.0,
            AttributedFee = feePerHour * 10.0,
            TotalBillableHrs = billable * 100.0,
            TotalAllHrs = 100.0,
            ValueIndex = value,
            GradeRole = role,
            HasGrade = graded,
            ProjectHealthScore = 80.0,
            PrimaryConstructionType = constructionType,
        };
}
