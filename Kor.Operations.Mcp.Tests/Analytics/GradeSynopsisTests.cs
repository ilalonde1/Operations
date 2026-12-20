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
        => Assert.Equal("Above typical (87): more time on projects than the typical engineer, and jobs that earn more per hour than typical.",
            GradeSynopsis(Row(105, 112, "Above typical", 87)));

    [Fact]
    public void BusyButLowEarning_SaysBut()
        => Assert.Equal("Typical (74): more time on projects than the typical engineer, but jobs that earn less per hour than typical.",
            GradeSynopsis(Row(109, 92, "Typical", 74)));

    [Fact]
    public void WithinThreeOfTypical_SaysAbout()
        => Assert.Equal("Below typical (56): about as much project time as the typical engineer, and jobs that earn less per hour than typical.",
            GradeSynopsis(Row(98, 70, "Below typical", 56)));

    /// <summary>Review 5735: "about" is not a direction, so a mixed about + more/less line joins with "and".</summary>
    [Fact]
    public void AboutAndMore_JoinsWithAnd()
        => Assert.Equal("Typical (77): more time on projects than the typical engineer, and jobs that earn about the typical rate per hour.",
            GradeSynopsis(Row(106, 101, "Typical", 77)));

    [Fact]
    public void AboveBandWithBothAbout_StillReadsPlainly()
        => Assert.Equal("Above typical (78): about as much project time as the typical engineer, and jobs that earn about the typical rate per hour.",
            GradeSynopsis(Row(102, 102, "Above typical", 78)));

    [Fact]
    public void AboutTypicalOnBoth_SaysTheTypicalRate()
        => Assert.Equal("Typical (75): about as much project time as the typical engineer, and jobs that earn about the typical rate per hour.",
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
        Assert.Contains(lines, l => l.Contains("(−2 pts)"));
        Assert.Contains(lines, l => l.Contains("(−17 pts)"));
        Assert.Contains("• Together that brought the overall down by 19 points.", lines);
    }

    private static string GradeSynopsis(EmployeeSummaryRow r) => GradeReasoning.Synopsis(r);
}
