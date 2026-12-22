#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Round 2, the sceptical partner, P7 (row 10464; the lead's ruling of 21 Dec, WAITING FOR IAN'S YES, in commits of its
/// own): estimation accuracy, 30% of the PM and DM grade, ranks the error as a percent of the hours estimated (total
/// absolute error over total estimated hours, closed jobs), not in hours. Ranked in hours, a manager of large jobs lost for
/// their size: an 88% error on 613-hour jobs ranked below an 82% error on 91-hour jobs, and far below.
/// COMPARES, on fixed rows, for both views: the percent, the rank and the score of a manager of large jobs and of small
/// jobs with the same proportional error; that the hours figure is still held, unranked; and the words in the tools.
/// DOES NOT COMPARE: any figure read from Deltek (DeltekProofLiveTests S9 does, by the raw rows), or the two other parts
/// of the grade that also rest on the estimate. A same-class fault it would NOT catch: delivery health (another 30%)
/// counting a job over budget by the fixed factor 1.35 whatever its size; that is not a ranking in hours and is not P7.
/// </summary>
public sealed class Round2PartnerP7Tests
{
    private static HistoricalProjectRow Job(string manager, double estimate, double hours) => new()
    {
        Wbs1 = Guid.NewGuid().ToString("N")[..8], Name = "J", Pm = manager, DraftingManager = manager, Status = "C", Fee = 1_000, FeeBilled = 1_000,
        EngHrs = hours, DraftHrs = hours, EstEngBudget = estimate, EstDraftBudget = estimate,
    };

    public static IEnumerable<object[]> Views => new[]
    {
        new object[] { (Func<IReadOnlyList<HistoricalProjectRow>, List<PmPerformanceSummaryRow>>)PmPerformanceService.Build },
        new object[] { (Func<IReadOnlyList<HistoricalProjectRow>, List<PmPerformanceSummaryRow>>)DmPerformanceService.Build },
    };

    [Theory]
    [MemberData(nameof(Views))]
    public void TheErrorIsRankedAsAPercentOfTheEstimate_SoTheSizeOfTheJobsDoesNotCount(Func<IReadOnlyList<HistoricalProjectRow>, List<PmPerformanceSummaryRow>> build)
    {
        // Big: two 600-hour jobs, 60 hours out each (10%). Small: two 100-hour jobs, 30 out each (30%). Mid: two 100-hour jobs, 20 out (20%).
        var rows = build(new[]
        {
            Job("Big", 600, 660), Job("Big", 600, 540),
            Job("Small", 100, 130), Job("Small", 100, 70),
            Job("Mid", 100, 120), Job("Mid", 100, 80),
        }).ToDictionary(r => r.Pm);
        Assert.Equal(0.10, rows["Big"].RankedEstimationError.Error, 9);
        Assert.Equal(0.30, rows["Small"].RankedEstimationError.Error, 9);
        Assert.Equal(0.20, rows["Mid"].RankedEstimationError.Error, 9);
        Assert.Equal(2, rows["Big"].RankedEstimationError.Jobs);
        // The best estimator has the top rank. In hours (60 against 30 and 20) Big was the worst of the three, 0.
        Assert.Equal((100.0, 50.0, 0.0), (rows["Big"].EstimationAccuracyScore, rows["Mid"].EstimationAccuracyScore, rows["Small"].EstimationAccuracyScore));
        // The hours are still held, for the detail; nothing ranks them.
        var hours = rows["Big"].ScoredOnDrafting ? rows["Big"].MeanAbsDraftError : rows["Big"].MeanAbsEngError;
        Assert.Equal(60.0, hours, 9);
    }

    [Theory]
    [MemberData(nameof(Views))]
    public void ThePercentIsTotalErrorOverTotalEstimate_NotTheMeanOfEachJobsPercent(Func<IReadOnlyList<HistoricalProjectRow>, List<PmPerformanceSummaryRow>> build)
    {
        // One 900-hour job 90 out (10%) and one 100-hour job 100 out (100%): total 190 of 1,000 = 19%; the mean of the two percents is 55%.
        var row = build(new[] { Job("A", 900, 990), Job("A", 100, 200), Job("B", 100, 100) }).Single(r => r.Pm == "A");
        Assert.Equal(0.19, row.RankedEstimationError.Error, 9);
        Assert.Equal(0.55, row.ScoredOnDrafting ? row.MeanJobDraftErrorPct : row.MeanJobEngErrorPct, 9);
    }

    [Fact]
    public void TheWordsSayPercent_WhereverTheScoreIsExplained()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "Kor.Operations.Business"))) root = root.Parent;
        string Src(params string[] parts) => File.ReadAllText(Path.Combine(new[] { root!.FullName }.Concat(parts).ToArray()));
        Assert.Contains("inverted percentile of engErrorPct", Src("Kor.Operations.Mcp", "Tools", "PmPerformanceTool.cs"));
        Assert.Contains("inverted percentile of draftErrorPct", Src("Kor.Operations.Mcp", "Tools", "DmPerformanceTool.cs"));
        var ask = Src("Kor.Operations.Mcp", "Ai", "AskService.cs");
        Assert.Contains("percentile rank of engErrorPct", ask);
        Assert.DoesNotContain("percentile rank of meanAbsEngError", ask);
        var vm = Src("Kor.Operations.App", "PMTools", "HistoricalAnalyticsViewModel.cs");
        Assert.Contains("(total absolute error ÷ total estimated hours)", vm);
        Assert.DoesNotContain("(the mean absolute per-job error)", vm);
    }
}
