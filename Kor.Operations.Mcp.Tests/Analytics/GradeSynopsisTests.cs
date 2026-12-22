#nullable enable
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.Mcp.Tests.Analytics;

/// <summary>
/// The bold one-line synopsis above each person's grade explanation (Ian 19 Dec 2026: "add a succinct synopsis - even
/// one line in bold that states that at the top of the explanation"; row 10365). It must agree with the two measured
/// parts: more / less / about the typical on each, and "but" only when one is more and the other less.
/// </summary>
public sealed class GradeSynopsisTests
{
    private static EmployeeSummaryRow Row(double billablePart, double valuePart, string band, double score, double exposure = 40) => new()
    {
        EmployeeName = "Test Person",
        GradeRole = "Engineering",
        HasGrade = true,
        BillableRateScore = billablePart,
        EfficiencyScore = valuePart,
        Band = band,
        ProductivityScore = score,
        ValueExposure = exposure,
    };

    [Fact]
    public void BothAbove_SaysMoreAndMore()
        => Assert.Equal("Above typical (87): more time on projects than the typical engineer, and an estimated effect on what their jobs bill per hour that is above typical.",
            GradeSynopsis(Row(105, 112, "Above typical", 87)));

    [Fact]
    public void BusyButLowEarning_SaysBut()
        => Assert.Equal("Typical (74): more time on projects than the typical engineer, but an estimated effect on what their jobs bill per hour that is below typical.",
            GradeSynopsis(Row(109, 92, "Typical", 74)));

    [Fact]
    public void WithinThreeOfTypical_SaysAbout()
        => Assert.Equal("Below typical (56): about as much project time as the typical engineer, and an estimated effect on what their jobs bill per hour that is below typical.",
            GradeSynopsis(Row(98, 70, "Below typical", 56)));

    /// <summary>Review 5735: "about" is not a direction, so a mixed about + more/less line joins with "and".</summary>
    [Fact]
    public void AboutAndMore_JoinsWithAnd()
        => Assert.Equal("Typical (77): more time on projects than the typical engineer, and an estimated effect on what their jobs bill per hour that is about typical.",
            GradeSynopsis(Row(106, 101, "Typical", 77)));

    [Fact]
    public void AboveBandWithBothAbout_StillReadsPlainly()
        => Assert.Equal("Above typical (78): about as much project time as the typical engineer, and an estimated effect on what their jobs bill per hour that is about typical.",
            GradeSynopsis(Row(102, 102, "Above typical", 78)));

    [Fact]
    public void AboutTypicalOnBoth_SaysTheTypicalRate()
        => Assert.Equal("Typical (75): about as much project time as the typical engineer, and an estimated effect on what their jobs bill per hour that is about typical.",
            GradeSynopsis(Row(101, 99, "Typical", 75)));

    /// <summary>Seen live 19 Dec: "Typical (87)" read as a contradiction. A Typical band 5+ points off 75 says why.</summary>
    [Fact]
    public void TypicalBandButScoreWellOff75_SaysOnTheEstimate()
    {
        Assert.StartsWith("Above typical on the estimate (87), but the range still reaches typical: ",
            GradeSynopsis(Row(101, 120, "Typical", 87)));
        Assert.StartsWith("Below typical on the estimate (64), but the range still reaches typical: ",
            GradeSynopsis(Row(104, 80, "Typical", 64)));
        Assert.StartsWith("Typical (78): ", GradeSynopsis(Row(100, 105, "Typical", 78)));
    }

    [Fact]
    public void ThinEvidence_IsSaid()
        => Assert.EndsWith(" Thin evidence.", GradeSynopsis(Row(100, 100, "Typical", 75, exposure: 4)));

    [Fact]
    public void NoGrade_SaysWhy()
        => Assert.Equal("No grade: Under 500 production hours in the last 24 months.",
            GradeSynopsis(new EmployeeSummaryRow { HasGrade = false, NoGradeReason = "Under 500 production hours in the last 24 months" }));

    [Fact]
    public void GradeTooltip_PutsTheSynopsisFirst()
    {
        var r = Row(105, 112, "Above typical", 87);
        r.Reasoning = "Test: the reasoning.";
        r.Synopsis = GradeSynopsis(r);
        Assert.StartsWith(r.Synopsis + "\n\n", r.GradeTooltip);
        Assert.EndsWith("Test: the reasoning.", r.GradeTooltip);
    }

    /// <summary>Ian 19 Dec, on the paragraph: "make this more readable - maybe some bullet points?". One point per line,
    /// and the "brought the overall down" total is the sum of the points as shown (seen live: −2 and −17 read "18").</summary>
    [Fact]
    public void Reasoning_IsBullets_AndTheTotalAddsUpAsShown()
    {
        // −1.6 pts and −16.6 pts: shown as −2 and −17, which add to 19; the unrounded total 18.2 would print 18 (review 5742).
        var r = Row(96, 100 - 16.6 / 0.6, "Below typical", 57);
        r.ScoreLow = 50; r.ScoreHigh = 66; r.ValueLow = 0.6; r.ValueHigh = 0.85;
        var text = GradeReasoning.Write(r, typicalBillable: 0.90, typicalValue: 0.92);
        var lines = text.Split('\n');
        Assert.All(lines, l => Assert.StartsWith("• ", l));
        Assert.StartsWith("• Score 57 (D+), below typical for an engineer", lines[0]);
        Assert.Contains(lines, l => l.Contains("(−1.6 pts)"));
        Assert.Contains(lines, l => l.Contains("(−16.6 pts)"));
        Assert.Contains("• Together the points shown come to −18.2 on the typical 75: a score of 57.", lines);   // round 3, Q2: every point shown, to one decimal, as in the equation beside it
    }

    /// <summary>Round 3, Q2: a strong point and a weak one. It read "+3 pts", "−3 pts" and "brought the overall down by 3 points" at a score of 76.</summary>
    [Fact]
    public void Reasoning_TheSumUsesEveryPointShown_GoodAndWeak()
    {
        var r = Row(100 + 3.4 / 0.4, 100 - 2.7 / 0.6, "Typical", 76);
        r.ScoreLow = 70; r.ScoreHigh = 80; r.ValueLow = 0.8; r.ValueHigh = 1.0;
        var lines = GradeReasoning.Write(r, typicalBillable: 0.90, typicalValue: 0.92).Split('\n');
        Assert.Contains(lines, l => l.Contains("(+3.4 pts)"));
        Assert.Contains(lines, l => l.Contains("(−2.7 pts)"));
        Assert.Contains("• Together the points shown come to +0.7 on the typical 75: a score of 76.", lines);
        Assert.DoesNotContain(lines, l => l.Contains("brought the overall down"));
    }

    /// <summary>Ian 19 Dec: "Can we add some bullet points for improvement - specific?". Below typical on billable time:
    /// the hours a month that close the gap, the points it is worth, and where the non-billable time went.</summary>
    [Fact]
    public void Improvements_BillableGap_GivesHoursAMonthPointsAndWhereTheTimeWent()
    {
        var r = new EmployeeSummaryRow
        {
            EmployeeName = "Test Person", GradeRole = "Engineering", HasGrade = true, Band = "Typical", ProductivityScore = 72,
            BillableRateScore = 79 / 0.9, EfficiencyScore = 100, ValueExposure = 40,
            TotalAllHrs = 3000, TotalBillableHrs = 2370,                       // 79% against a typical 90%
            TopNonBillable = new List<(string, double)> { ("general overhead (99999-00)", 480) },
        };
        var list = GradeReasoning.Improvements(r, 0.90, Array.Empty<(string, double, double)>(), Array.Empty<GradeWorkingLine>());
        var line = Assert.Single(list);
        // (90% - 79%) x 3000 h / 24 months = 13.75 h a month -> "14"; 0.4 x (100 - 87.8) = 4.9 -> "5".
        Assert.StartsWith("Billable time: about 14 more project hours a month would bring it from 79% to the typical 90%, worth about 5 points.", line);
        Assert.Contains("general overhead (99999-00) (about 20 h a month)", line);
    }

    [Fact]
    public void Improvements_AtOrAboveTypicalOnBoth_SaysHoldIt()
    {
        var r = Row(104, 106, "Typical", 79);
        var list = GradeReasoning.Improvements(r, 0.90, Array.Empty<(string, double, double)>(), Array.Empty<GradeWorkingLine>());
        Assert.Equal("About typical or above on both measures: the aim is to hold it.", Assert.Single(list));
    }

    [Fact]
    public void Actions_AreTheirOwnBullets_NotInTheExplanation()
    {
        // Ian 19 Dec: "the things to improve should have a bold heading - they're actionable steps to improve": the actions
        // are their own text (shown in their own box under "Actions to improve"), and the explanation no longer holds them.
        var r = new EmployeeSummaryRow
        {
            EmployeeName = "Test Person", GradeRole = "Engineering", HasGrade = true, Band = "Below typical", ProductivityScore = 60,
            BillableRateScore = 96, EfficiencyScore = 80, ValueExposure = 40, TotalAllHrs = 3000, TotalBillableHrs = 2592,
        };
        var actions = GradeReasoning.WriteActions(r, typicalBillable: 0.90);
        Assert.All(actions.Split('\n'), l => Assert.StartsWith("• ", l));
        Assert.Contains("Value of work:", actions);
        Assert.DoesNotContain("Value of work:", GradeReasoning.Write(r, typicalBillable: 0.90, typicalValue: 1.0));
        r.Reasoning = "x"; r.Actions = actions;
        Assert.Contains("\n\nACTIONS TO IMPROVE\n• ", r.GradeTooltip);
        Assert.Equal("", GradeReasoning.WriteActions(new EmployeeSummaryRow { HasGrade = false }, 0.9));
    }

    [Fact]
    public void Actions_ProjectHoursNoteAppearsOnlyForPeopleWhoBookBd()
    {
        var r = new EmployeeSummaryRow
        {
            EmployeeName = "Test Person", GradeRole = "Engineering", HasGrade = true, Band = "Typical", ProductivityScore = 70,
            BillableRateScore = 85, EfficiencyScore = 100, ValueExposure = 40, TotalAllHrs = 3000, TotalBillableHrs = 2295, BdHrs = 120,
        };
        Assert.Contains("of a project hour, so this is project time", GradeReasoning.WriteActions(r, 0.90));
        var noBd = new EmployeeSummaryRow
        {
            EmployeeName = "Test Person", GradeRole = "Engineering", HasGrade = true, Band = "Typical", ProductivityScore = 70,
            BillableRateScore = 85, EfficiencyScore = 100, ValueExposure = 40, TotalAllHrs = 3000, TotalBillableHrs = 2295, BdHrs = 0,
        };
        var actions = GradeReasoning.WriteActions(noBd, 0.90);
        Assert.Contains("Billable time:", actions);
        Assert.DoesNotContain("so this is project time", actions);   // review 5747: the note is only for people who book BD
    }

    private static string GradeSynopsis(EmployeeSummaryRow r) => GradeReasoning.Synopsis(r);
}
