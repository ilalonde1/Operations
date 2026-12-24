#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// The per-person review sheet (Ian 20 Dec #157092). COVERS: the page is built from the row (grade, range, reasons,
/// actions, trend, working, the score line adding up), names are escaped, the trust points appear, a person with no grade
/// gets the reason. DOES NOT COVER: the Edge PDF render (looked at on screen) or the button. A same-class fault it would
/// NOT catch: a reason line the grade writer (GradeReasoning) gets wrong - the sheet only repeats it.
/// </summary>
public sealed class GradeReviewSheetTests
{
    private static EmployeeSummaryRow Kevin(List<GradeWorkingLine>? working = null) => new()
    {
        EmployeeId = "E0099", EmployeeName = "Kevin <Test> & Co", GradeRole = "Engineering", RoleGroupSize = 13,
        TotalEngHrs = 2500, TotalDraftHrs = 64, TotalAllHrs = 3852, LeaveHrs = 488, ProjectCount = 75, AttributedFee = 398154,
        TotalBillableHrs = 2619,
        BillableRateScore = 75, EfficiencyScore = 92, ProductivityScore = 60.2, ScoreLow = 51, ScoreHigh = 71,
        Synopsis = "Below typical (60): less time on projects than the typical engineer.",
        Reasoning = "• Score 60 (C-), below typical for an engineer.\n• Weaker on billable time: 68% of available hours.",
        Actions = "• Billable time: about 35 more project hours a month would bring it to the typical 90%.",
        BillableTrend = EmployeeTrend.Improving, BillableEarlierVsTypical = 71, BillableRecentVsTypical = 83, TrendBand = 3.1,
        Working = working ?? Enumerable.Range(1, 10).Select(i => new GradeWorkingLine($"3000{i}-01", $"Job {i}", "A", 100 - i, 150, 15000, "$25K - $50K", 160, 0.9)).ToList(),
    };

    [Fact]
    public void TheSheetCarriesTheRowsGradeReasonsActionsTrendAndTrust()
    {
        var html = GradeReviewSheet.Html(Kevin(), new DateTime(2026, 12, 20));

        Assert.Contains("Kevin &lt;Test&gt; &amp; Co", html);            // escaped, never raw markup
        Assert.DoesNotContain("Kevin <Test>", html);
        Assert.Contains("C- (60)", html);
        Assert.Contains("51 to 71", html);
        Assert.Contains("Typical engineer (13 graded)", html);
        Assert.Contains("Weaker on billable time: 68% of available hours.", html);
        Assert.DoesNotContain("• Weaker", html);                          // bullets come from the list, not the text
        Assert.Contains("about 35 more project hours a month", html);
        Assert.Contains("Trend: Improving (not part of the score)", html);
        Assert.Contains("71 in the 4 quarters before, 83 in the last 4 quarters", html);
        Assert.Contains(GradeTrust.Heading, html);
        Assert.All(GradeTrust.Points, p => Assert.Contains(System.Net.WebUtility.HtmlEncode(p), html));
        Assert.Contains("…and 2 more projects", html);                    // 8 jobs listed, the rest counted
        Assert.Contains("Billable time: the last 24 months to 20 Dec 2026. Value of work: jobs since 2020, older ones counting less", html);
    }

    /// <summary>22 Dec 2026: a job with labour before 2019 has no rate; its placeholder index of 1 was printed as "1.00 × the typical rate".</summary>
    [Fact]
    public void AJobWithLabourBefore2019_IsNotRated_OnTheSheetAsInThePanel()
    {
        var r = Kevin(new()
        {
            new GradeWorkingLine("20001-01", "Old job", "A", 120, 0, 0, "$25K - $50K", 0, 1.0, HoursIncomplete: true),
            new GradeWorkingLine("30001-01", "New job", "A", 80, 150, 12000, "$25K - $50K", 160, 0.94),
        });
        var html = System.Net.WebUtility.HtmlDecode(GradeReviewSheet.Html(r, new DateTime(2026, 12, 20)));
        Assert.Contains("20001-01 Old job: 120 h, not rated", html);
        Assert.DoesNotContain("1.00 × the typical rate", html);
        Assert.Contains("30001-01 New job: 80 h; the job earns 0.94 × the typical rate for its size ($25K - $50K).", html);
        Assert.Contains(HistoricalProjectRow.HoursIncompleteRule, html);   // what "not rated" means, once
    }

    [Fact]
    public void TheScoreLineAddsUpToTheScoreShown()
    {
        var r = Kevin();
        var expected = PerformanceScoring.TypicalScore + PerformanceScoring.BillableWeight * (r.BillableRateScore - 100)
                       + PerformanceScoring.EfficiencyWeight * (r.EfficiencyScore - 100);
        Assert.Equal(Math.Round(r.ProductivityScore), Math.Round(expected));   // the fixture is consistent: 75 - 10 - 4.8 = 60.2

        var html = GradeReviewSheet.Html(r, new DateTime(2026, 12, 20));

        Assert.Contains(System.Net.WebUtility.HtmlEncode("Score = 75 − 10 for billable time − 5 for value of work = 60."), html);
    }

    [Theory]
    [InlineData(74.6, 91.6, 59.8, "Score = 75 − 10 for billable time − 5 for value of work = 60.")]   // parts round on their own (−10.16, −5.04)
    [InlineData(150, 150, 100, "Score = 75 + 20 for billable time + 30 for value of work = 125, held within 0 to 100 at 100.")]   // held at 100
    [InlineData(99.9, 100, 75, "Score = 75 + 0 for billable time + 0 for value of work = 75.")]   // never "-0"
    [InlineData(0, 0, 0, "Score = 75 − 40 for billable time − 60 for value of work = −25, held within 0 to 100 at 0.")]   // held at 0
    [InlineData(100, 100, 75, "Score = 75 + 0 for billable time + 0 for value of work = 75.")]
    public void TheScorePointsAlwaysAddUpToTheScorePrinted(double billable, double value, double score, string expected)
    {
        var r = Kevin();
        r.BillableRateScore = billable; r.EfficiencyScore = value; r.ProductivityScore = score;
        Assert.Equal(expected, GradeReviewSheet.ScoreLine(r));
    }

    [Fact]
    public void TheFileNameHasNoCharacterWindowsRefuses()
    {
        var name = GradeReviewSheet.FileName("A/B: C*D?", "E0062", new DateTime(2026, 12, 20, 9, 5, 0));
        Assert.Equal("Review sheet - A_B_ C_D_ (E0062) - 2026-12-20 0905.pdf", name);
        Assert.Equal("Review sheet - unnamed - 2026-12-20 0905.pdf", GradeReviewSheet.FileName("  ", "", new DateTime(2026, 12, 20, 9, 5, 0)));
        // D37 (Codex 20 Dec): two people whose names print the same get two files.
        Assert.NotEqual(GradeReviewSheet.FileName("Jo Smith", "E1", new DateTime(2026, 12, 20)),
                        GradeReviewSheet.FileName("Jo Smith", "E2", new DateTime(2026, 12, 20)));
    }

    /// <summary>Codex second review 21 Dec (D37): the name's time came from DateTime.Today, always 0000, so a second sheet
    /// on one day overwrote the first. A sheet already there is never the path given out again.</summary>
    [Fact]
    public void ASecondSheetOnTheSameDay_GetsItsOwnFile()
    {
        var dir = System.IO.Directory.CreateTempSubdirectory("kor-sheet-").FullName;
        try
        {
            var now = new DateTime(2026, 12, 20, 9, 5, 0);
            var first = GradeReviewSheet.NewSheetPath(dir, Kevin(), now);
            System.IO.File.WriteAllText(first, "first");
            var second = GradeReviewSheet.NewSheetPath(dir, Kevin(), now);
            Assert.EndsWith("0905.pdf", first, StringComparison.Ordinal);
            Assert.NotEqual(first, second);
            Assert.False(System.IO.File.Exists(second));
        }
        finally { System.IO.Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void APersonWithNoGradeGetsTheReasonAndNoScoreLine()
    {
        var r = Kevin();
        r.HasGrade = false;
        r.NoGradeReason = "under 500 production hours";

        var html = GradeReviewSheet.Html(r, new DateTime(2026, 12, 20));

        Assert.Contains("No grade is given: under 500 production hours.", html);
        Assert.DoesNotContain("Score = ", html);
        // D38 (Codex 20 Dec): no grade, so no claims about how far to trust one.
        Assert.DoesNotContain(GradeTrust.Heading, html);
    }

    [Fact]
    public void TheTrustPointsAreFourInFull_AndFourOnScreenWithWhenTheyWereMeasured()
    {
        Assert.Equal(5, GradeTrust.Points.Count);   // round 2, P8: the fifth says the four are of the own work grade, and names the other grade
        Assert.Equal(5, GradeTrust.ShortPoints.Count);
        Assert.Equal(GradeTrust.MeasuredOn, GradeTrust.ShortPoints[4]);
        Assert.Contains("0.90", GradeTrust.Points[0]);   // the measured figures (#157897, #157047)
        Assert.Contains("0.73", GradeTrust.Points[0]);    // measured on 23 Dec, on the rule of 23 Dec (#160720)
        Assert.Contains("0.81", GradeTrust.Points[1]);
        Assert.Contains("0.52", GradeTrust.Points[1]);
        Assert.Contains("0.84 vs 0.83", GradeTrust.Points[2]);
    }
}
