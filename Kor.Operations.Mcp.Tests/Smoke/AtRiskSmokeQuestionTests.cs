#nullable enable
using Kor.Operations.Mcp.Smoke;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.Mcp.Tests.Smoke;

/// <summary>
/// H1 (second code review, row 10464): the at-risk smoke question asked for the jobs over their engineering budget while its
/// calibrator expects the count of DeliveryGapRule's "At Risk" level.
/// COMPARES: the question's words with the tool's field and the rule's two levels. DOES NOT COMPARE: the live answer.
/// A same-class fault it would NOT catch: another question whose calibrator counts something else.
/// </summary>
public sealed class AtRiskSmokeQuestionTests
{
    [Fact]
    public void TheQuestion_AsksForTheCountTheCalibratorExpects()
    {
        var question = TestCases.All.Single(c => c.Id == "At-risk project count").Question;
        // The calibrator counts Level == DeliveryGapRule.AtRisk; the tool returns that as atRiskCount, beside criticalCount and overBudgetCount.
        Assert.Contains("atRiskCount", question, StringComparison.Ordinal);
        Assert.Contains($"\"{DeliveryGapRule.AtRisk}\"", question, StringComparison.Ordinal);
        Assert.Contains($"not counting the ones rated \"{DeliveryGapRule.Critical}\"", question, StringComparison.Ordinal);
        Assert.DoesNotContain("budget", question, StringComparison.OrdinalIgnoreCase);
    }
}
