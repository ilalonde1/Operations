#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Ian, 21 Dec 2026, on findings 10 and 11 (row 10464): estimation accuracy counts closed jobs only, and the revenue part ranks
/// billed dollars per production hour. COVERS both rules for PMs and drafting managers, and the neutral 50 without a closed job.
/// DOES NOT COVER: the words of the Help or the tools. A same-class fault it would NOT catch: a wrong job status in Deltek.
/// </summary>
public sealed class ManagerScoreRulingTests
{
    private static HistoricalProjectRow Job(string who, string status, double hours, double fee = 100_000, double billed = 50_000) => new()
    {
        Wbs1 = Guid.NewGuid().ToString("N"), Pm = who, DraftingManager = who, Status = status, Fee = fee, FeeBilled = billed,
        EngHrs = hours, DraftHrs = hours, EstEngBudget = 100, EstDraftBudget = 100,
    };

    public static IEnumerable<object[]> Views => new[]
    {
        new object[] { (Func<IReadOnlyList<HistoricalProjectRow>, List<PmPerformanceSummaryRow>>)PmPerformanceService.Build },
        new object[] { (Func<IReadOnlyList<HistoricalProjectRow>, List<PmPerformanceSummaryRow>>)DmPerformanceService.Build },
    };

    [Theory]
    [MemberData(nameof(Views))]
    public void Estimation_CountsClosedJobsOnly(Func<IReadOnlyList<HistoricalProjectRow>, List<PmPerformanceSummaryRow>> build)
    {
        // Ann's closed job is exact; her running job has 90 of 100 hours still to spend. Bob's closed job is 20 out. Cy has none closed.
        var rows = build(new[] { Job("Ann", "I", 100), Job("Ann", " a ", 10), Job("Bob", "D", 120), Job("Cy", "A", 100) }).ToDictionary(r => r.Pm);
        Assert.Equal((0.0, 1), rows["Ann"].RankedEstimationError);
        Assert.Equal((100.0, 0.0, 50.0), (rows["Ann"].EstimationAccuracyScore, rows["Bob"].EstimationAccuracyScore, rows["Cy"].EstimationAccuracyScore));
        Assert.Equal(0, rows["Cy"].RankedEstimationError.Jobs);
    }

    [Theory]
    [MemberData(nameof(Views))]
    public void Revenue_RanksWhatIsBilled_NotTheFee(Func<IReadOnlyList<HistoricalProjectRow>, List<PmPerformanceSummaryRow>> build)
    {
        var rows = build(new[] { Job("Big fee", "I", 100, fee: 500_000, billed: 10_000), Job("Billed", "I", 100, fee: 100_000, billed: 90_000) }).ToDictionary(r => r.Pm);
        Assert.True(rows["Big fee"].AvgFeePerHr > rows["Billed"].AvgFeePerHr);
        Assert.Equal((0.0, 100.0), (rows["Big fee"].RevenueEfficiencyScore, rows["Billed"].RevenueEfficiencyScore));
    }
}
