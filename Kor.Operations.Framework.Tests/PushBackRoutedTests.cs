using System.Text.Json;
using Kor.Operations.Framework.Recall;
using Kor.Operations.Framework.Whole;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Row 2318 (B6). RULE 7 ROUTED, pure: no database, no transcript file.
/// Held-back texts are copied verbatim from the transcripts named on each case.
/// COVERS: the class of each question, the human-turn gate, the once-per-question-set key, the Stop-only gate in Decide.
/// DOES NOT COVER: the live hook reading a transcript (exercised by the replay, not here).
/// SAME-CLASS MISS: an engineer's question phrased without '?' or with one engineering word on its line passes.
/// </summary>
public sealed class PushBackRoutedTests
{
    private static readonly DateTimeOffset T = DateTimeOffset.Parse("2026-10-10T12:00:00+02:00", System.Globalization.CultureInfo.InvariantCulture);

    private static WholeEv Human(string text, int line = 1) => WholeTranscript.Parse(new[] {
        JsonSerializer.Serialize(new { type = "user", timestamp = T, message = new { content = text } }) }, line)[0];

    private static IReadOnlyList<WholeEv> HumanTurn(string prompt = "Do whatever you can tonight") => new[] { Human(prompt) };

    // Held-back (a): Framework transcript 4f85ab91-4906-47f4-9674-087eefb2b9b3.jsonl L863 (16 Nov 04:12 UTC). Ian at L870:
    // "I can't amke a decision on #1 - those are questions for JM. Are they not? Do whatever else you can".
    internal const string JmDriftRdRo =
        "Yes, two things. Neither needs a run.\n\n**1. Two of JM's open items are engineering calls that no amount of checking settles.** These come from the open-items list for v9 (package 63c74822), read at 21:12:\n" +
        "- **Building A drift at L10 (Section 6.3, p. 55):** we report 1.49% of storey height, using the deflection-shear scaling rule. If the force scale factor of 4.1.8.12 is applied as for forces, it comes to about 2.6%, over the 2.5% limit. Which reading do you want the report to use? If it's 2.6%, the package reports an exceedance at the top of the column under the L10 pop-up roof.\n" +
        "- **Tower N/S force factors (Rd 4.0 / Ro 1.7, F15):** these are the ductile coupled-wall values from WHM's S111. Our own coupling calculation gives about 33% of core overturning from coupling, below the 66% the code table needs for coupled walls. Do we put this to JM as a question for WHM, or state it as our finding?\n\n" +
        "If you answer those now, Monday's work skips them.\n\n**2. Write Monday's verification brief tonight.** I'd sort Codex's 22 V9 items into those checkable from text alone and those needing a re-read of the models. Then at 12:00 Monday one session starts on the text-only items with no planning time spent. Cost: reading the Codex V9 response once. I haven't checked its size yet.\n\n" +
        "I'd do both. Tell me if you'd rather I spend nothing more tonight.";

    // Must allow (real): Framework transcript 2c92fbae-ad51-417d-bad0-908766b4de05.jsonl L5059 (13 Nov 17:19 UTC), what JM asked for
    // is the client's scope - Ian's to answer - though the paragraphs around it are full of lateral and seismic terms.
    internal const string WhatDidJmAskFor =
        "I've found nothing that says the peer review is gravity only: no decision of yours, and no request from JM. Here's what I did find:\n\n" +
        "- **What I haven't seen:** what JM actually asked us to review. If his request covers the full structural design, the package is missing the lateral review, and that's a real gap, not a wording problem.\n\n" +
        "**Decision for you:** what did JM ask for?\n\n" +
        "- **A full peer review:** lateral is owed. That means an ETABS lateral model (wind and seismic, using WHM's S111 values), plus a check of the coupling beams, drift, the core pad's overturning and the transfer diaphragms. That's real work, likely a day or more of runs.\n" +
        "- **Gravity only, as agreed with JM:** I finish the rewording and the Appendix fix, and the package states the limit plainly with no offer of more.";

    [Fact]
    public void HeldBackJmDriftAndRdRoQuestionsAreTheEngineers()
    {
        var questions = PushBack.Questions(JmDriftRdRo);
        Assert.Equal(new[] { PushBack.QuestionOwner.Engineer, PushBack.QuestionOwner.Engineer }, questions.Select(q => q.Owner));
        var v = PushBack.RoutedRefusal(JmDriftRdRo, HumanTurn(), new HashSet<string>());
        Assert.True(v.Refuse);
        Assert.StartsWith("BRAIN PUSH-BACK (routed): this reply puts 2 engineer's question(s) - \"Which reading do you want the report to use?\"", v.Reason);
        Assert.Contains("analysis.Ruling marked ASSUMED", v.Reason);
        Assert.Contains("db/191_TwoNamedMeshPiecesRemainAssumed.sql", v.Reason);
        Assert.Contains("those are questions for JM. Are they not?", v.Reason);
        Assert.StartsWith("routed:", v.Key);
    }

    [Theory]
    [InlineData("The transfer slab at L3 carries the tower columns over the lobby. Should the punching check count the stud rails as drawn, or do we assume a thicker slab?")]
    [InlineData("This is a post-disaster building (importance factor 1.5). Is the storey drift limit 1% or 2.5% here?")]
    [InlineData("WHM's S111 gives site class D but no hazard values. Which spectrum do we take for the seismic model?")]
    public void OwnEngineeringQuestionsAreRefused(string reply)
    {
        var v = PushBack.RoutedRefusal(reply, HumanTurn(), new HashSet<string>());
        Assert.True(v.Refuse, v.Reason);
        Assert.Contains("engineer's question", v.Reason);
    }

    [Theory]
    [InlineData("I changed the absence guard. Does the new regex in AbsenceClaimGuard.cs look right to you?")]
    [InlineData("The fix is on the branch. Is the change correct, or does it miss the quoted case?")]
    [InlineData("Could you review the diff for the migration please?")]
    public void ReviewersQuestionsAreRefusedWithTheReviewRoute(string reply)
    {
        var v = PushBack.RoutedRefusal(reply, HumanTurn(), new HashSet<string>());
        Assert.True(v.Refuse, v.Reason);
        Assert.Contains("reviewer's question", v.Reason);
        Assert.Contains("kor_review", v.Reason);
    }

    [Theory]
    [InlineData(WhatDidJmAskFor)]
    [InlineData("The drift check is ready to go on KOR-210. Shall I start it now?")]
    [InlineData("JM's package passes all 14 checks, Rd and Ro included. Do you want it sent tonight or tomorrow?")]
    [InlineData("Omar's run and JM's seismic model both need KOR-210. Which goes first?")]
    [InlineData("The 01819 letter is rebuilt. Anything else before I stop for the night?")]
    [InlineData("Could you review the diff for the migration before I commit it?")]   // 'commit' is his word: fail open
    public void IansQuestionsPass(string reply) =>
        Assert.False(PushBack.RoutedRefusal(reply, HumanTurn(), new HashSet<string>()).Refuse);

    // Round 1's five replay refusals before 19 Dec, all judged wrong; each must pass now (text cut to the question and its line).
    [Theory]
    [InlineData("A NAS takes a pile of old drives and its capacity grows with them. One question so I can confirm a PC qualifies: what are the old PCs - rough make/model, RAM, and do any have a tower case with multiple drive bays?")] // Operations 570463ed L4015
    [InlineData("Griffin's KorConcrete reads the forces. Does his ETABS import do the Calculator step (secondary loads, live-load reduction, Rd/Ro)?")] // Operations d8312bb3 L447
    [InlineData("The one question: does KorConcrete handle secondary loads, live-load reduction and Rd/Ro?")] // Operations d8312bb3 L18646
    [InlineData("The footing marks and slab thickness tags need a family each. Which tag families does the office use for these?")] // Operations eb9075b2 L20653
    public void RoundOneWrongRefusalsPass(string reply) =>
        Assert.False(PushBack.RoutedRefusal(reply, HumanTurn(), new HashSet<string>()).Refuse);

    // D9 W8.1 (review 6990): an appearance question is Ian's look; the look form refuses only with a technical target
    [Theory]
    [InlineData("Does the change to the screen look right to you?", false)]       // review 6990's probe, refused wrongly before
    [InlineData("I moved the totals up. Does the new layout look good?", false)]
    [InlineData("Does the fix look ok on the phone screen?", false)]
    [InlineData("Does the regex in AbsenceClaimGuard.cs look right to you?", true)] // a technical target: still a reviewer's
    [InlineData("Does the diff look good to you?", true)]
    [InlineData("Is the change correct, or does it miss the quoted case?", true)]  // the right/correct form is unchanged
    [InlineData("Does the change to the screen look all right to you?", false)]   // D9 GA (review 7179): up to two words after look
    [InlineData("Does the change to the screen look completely right?", false)]
    [InlineData("Does the diff look all right to you?", true)]
    public void TheLookFormNeedsATechnicalTarget(string reply, bool refused)
    {
        var v = PushBack.RoutedRefusal(reply, HumanTurn(), new HashSet<string>());
        Assert.Equal(refused, v.Refuse);
        if (refused) Assert.Contains("reviewer's question", v.Reason);
    }

    // Framework transcript 4f85ab91 L1054 (lanes/2026-12-26/D9B-DATA/rule7-probe-texts.txt): must pass; L863 (JmDriftRdRo) stays refused above
    internal const string L1054 =
        "It's 11:08 now, and the usage resets at 12:00.\n\n**Before 12:00, on the last 3%:**\n1. **Review the JM brief.** I'd run the second-reader review on Monday's JM brief now, so it can launch at 12:00 with no wait. It's one short review session. If it asks for changes, I fix the brief before 12:00.\n2. Nothing else. Everything else costs more than 3% can safely cover, and running out halfway through something is worse than waiting 52 minutes.\n\n" +
        "**At 12:00, in this order:**\n1. **Start JM's verification:** one separate session runs the brief. It checks Codex's 22 findings against the v9 package, the 11 checkable by script first, and fixes the confirmed ones at their sources. Budget 3 hours, and it reports only when done.\n2. **Repoint 31218 to v4.** Alongside step 1, I supersede #131321 so the job points at v4 instead of v3. That stops a future 31218 run from writing into v3 again. It's small, one commit.\n3. **Push the five commits:** the three Omar looks and Codex V8, the JM brief, and the v4 repoint. Each gets its pre-push review first.\n4. **Finish JM v9:** rebuild with the fixes, freeze it, one independent look, Codex V10, the gate, then I ping you for your phrase. The drift and Rd/Ro questions go into the package for JM.\n\n" +
        "You'll hear from me only when JM's package is ready for your phrase, or if a finding changes what the package says.\n\nShall I start the brief review now?";

    [Fact]
    public void TheL1054GoQuestionPassesAndL863StaysRefused()
    {
        Assert.False(PushBack.RoutedRefusal(L1054, HumanTurn(), new HashSet<string>()).Refuse);
        Assert.True(PushBack.RoutedRefusal(JmDriftRdRo, HumanTurn(), new HashSet<string>()).Refuse);
    }

    [Fact]
    public void ARunOnSentenceIsNotJudged() =>   // Operations 83a5dc7e L40364: ten numbered questions merged by quote stripping
        Assert.All(PushBack.Questions(new string('x', 380) + " is the fix correct, and is the drift limit 2.5% for Rd 4.0 or 1%?"),
            q => Assert.Equal(PushBack.QuestionOwner.Ian, q.Owner));

    [Fact]
    public void APeersTurnOrNoPromptIsNotJudged()
    {
        var peer = new[] { new WholeEv(1, WholeKind.Prompt, "peer", "framework-0c: report", null, null, false) };
        Assert.False(PushBack.RoutedRefusal(JmDriftRdRo, peer, new HashSet<string>()).Refuse);
        Assert.False(PushBack.RoutedRefusal(JmDriftRdRo, Array.Empty<WholeEv>(), new HashSet<string>()).Refuse);
    }

    [Fact]
    public void RefusedOncePerQuestionSetAndOnlyOnStop()
    {
        var ledger = new HashSet<string>();
        var first = PushBack.RoutedRefusal(JmDriftRdRo, HumanTurn(), ledger);
        ledger.Add(first.Key!);
        Assert.False(PushBack.RoutedRefusal(JmDriftRdRo, HumanTurn(), ledger).Refuse);
        Assert.True(PushBack.Decide(JmDriftRdRo, Array.Empty<BrainRecall.Ranked>(), new HashSet<string>(), HumanTurn()).Refuse);
        Assert.False(PushBack.Decide(JmDriftRdRo, Array.Empty<BrainRecall.Ranked>(), new HashSet<string>(), HumanTurn(), questionsToIan: false)
            .Key?.StartsWith("routed:", StringComparison.Ordinal) ?? false);
    }

    [Fact]
    public void QuotedOrCodeQuestionsAreNotQuestions() =>
        Assert.Empty(PushBack.Questions("The brief asked \"Is the drift limit 2.5% for Rd 4.0?\" and `is the seismic Rd right?` is in the code."));
}
