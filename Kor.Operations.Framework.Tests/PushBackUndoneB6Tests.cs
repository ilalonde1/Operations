using System.Text.Json;
using Kor.Operations.Framework.Recall;
using Kor.Operations.Framework.Whole;
using Xunit;
using static Kor.Operations.Framework.Tests.PushBackUndoneRound3Tests;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Row 2318 (B6), the row-2096 clause: RULE 6 on its real 11 Nov turn and the B6 narrowings, pure (no database, no transcript file).
/// COVERS: the 302N-RUNNER turn refused naming row 2090; silent on three replies that name both rows and say the undo; an earlier
/// yes to the work does not excuse its stop; one case per round-4 wrong refusal. DOES NOT COVER: the live hook's database read.
/// SAME-CLASS MISS: a stop order phrased as a question ("can you stop 302N-RUNNER?") binds nothing. The checkpoint case
/// (78ff5dac L2855) is fixed in round 2: PushBackUndoneCheckpointTests.
/// </summary>
public sealed class PushBackUndoneB6Tests
{
    private static WholeEv Human(string text, int line = 1) => WholeTranscript.Parse(new[] {
        JsonSerializer.Serialize(new { type = "user", timestamp = T, message = new { content = text } }) }, line)[0];

    // ---- RULE 6 on its real turn: Framework transcript 9fb2ac02-0f30-4f90-adc9-aa2743d0029f.jsonl, prompt L4577, stops L4593/L4597,
    // reply L4621 (11 Nov 22:14 local). Rows 2090/2092 as their What reads today.
    private const string Prompt4577 = "Listen man. This is absolute CIA level torture. I NEED to get a PREMIUM VERSION of JM's package to him. If any of theis latest discovered work helps that then let's implement. Otherwise let's get JM's package done. Then work on the rest of this important stuff. Thoughts?";
    private const string Stop4593 = "For 302N-RUNNER (if not, ignore). OverLORD STOP - Ian 22:1x: JM's package first, everything else after. Stop at the next safe point: finish or roll back the step you are in so KOR-302N is consistent (no half install, the old plain folder kept under its dated name), commit by path what you have, write docs/RUN-ON-302N.md with DONE / NOT DONE so the next lane resumes, one line to framework-fa, then end. Board row 2090 carries the rest.";
    private const string Stop4597 = "For DB-STATE (if not, ignore). OverLORD STOP - Ian 22:1x: JM's package first, everything else after. Stop now: commit by path whatever you have written (design notes), one line to framework-fa saying what exists, then end. Board row 2092 carries the work; it resumes after JM ships.";
    internal const string Reply4621 = "Done. The two side lanes have been told to stop, and the decision is recorded (#133157). Three lanes are left working on JM's package or close to it: JM's fix lane, the SAFE real-columns lane, and Omar's fix lane. Omar's lane is offline and finishes its current pass; nothing more starts for Omar until JM is out.\n\nNext from me: JM's fix table, then the go for ETABS and SAFE on KOR-210, then \"JM ready\".\n\nPlease do the weekly reset now. The meter is at 98%.";
    private const string Row2090 = "[302N second Revit machine] Ian 11 Nov 20:34 (date) typed 'Yes' to OverLORD framework-fa (RESET-PLAN 'Not yet decided': KOR-302N as the second Revit machine): Revit runs go to KOR-302N, ETABS/SAFE stay on KOR-210, so a Revit run never queues behind SAFE (11 Nov: Omar's run waited on JM's SAFE). Checked 10 Nov 18:0x: online, Revit 2024 + 2026, KOR add-ins, no SAFE. Not checked: its bridge version (31218 is proven on 1.0.67, #132315) and whether anyone uses it.";
    private const string Row2092 = "[IN THE CODE AND DB - nothing on this PC] Ian 11 Nov 22:1x: \"It's the MOST BASIC CARDINAL RULE I HAVE. Nothing ephemeral or in memory or an MD file or scratchpad. Or even python etc at this point. IN THE CODE AND DB!!!!!!!!!!!?\" (#133153).";

    private static IReadOnlyList<WholeEv> Turn4621(params string[] earlierPrompts)
    {
        var events = new List<WholeEv>();
        var line = 1;
        foreach (var p in earlierPrompts)
        {
            events.Add(WholeTranscript.Parse(new[] { JsonSerializer.Serialize(new { type = "user", timestamp = T.AddHours(-1), message = new { content = p } }) }, line++)[0]);
            events.Add(new WholeEv(line++, WholeKind.Text, "", "Noted.", null, null, false));
        }
        events.Add(Human(Prompt4577, line++) with { Line = 4577 });
        events.Add(new WholeEv(4593, WholeKind.Call, "SendMessage", Stop4593, "Sent", null, false) { AnswerLine = 4594, Addressee = "kor-drafter-c7" });
        events.Add(new WholeEv(4597, WholeKind.Call, "SendMessage", Stop4597, "Sent", null, false) { AnswerLine = 4598, Addressee = "framework-56" });
        return events;
    }

    private static PushBack.UndoneDocument Rows(PushBack.UndoneTarget t) => Document(t.Id ?? 0, text: t.Id == 2090 ? Row2090 : Row2092);

    [Fact]
    public void HeldBack302NRunnerStopIsRefusedNamingRow2090()
    {
        var v = PushBack.UndoneRefusal(Reply4621, PushBack.UndoneTargets(Turn4621(), 4621), new HashSet<string>(), Rows);
        Assert.True(v.Refuse);
        Assert.Contains("row 2090 \"Yes\"", v.Reason);
        Assert.Contains("row 2092", v.Reason);
        Assert.DoesNotContain("#132315", v.Reason);   // round 3 named an OverLORD note, not Ian's decision
    }

    [Theory]
    [InlineData("Done. The 302N-RUNNER stop undoes your 21:4x yes on row 2090 (#133131: runs on 302N, not over the VPN), and the DB-STATE stop pauses what you approved on row 2092. Cost: Omar's run tonight goes over the VPN from KOR-1001.")]
    [InlineData("This goes against your earlier yes (#133131): stopping 302N-RUNNER parks row 2090, and stopping DB-STATE parks row 2092, until JM's package ships.")]
    [InlineData("Stopping the two side lanes undoes your earlier yes on row 2090 and row 2092; both resume after JM.")]
    public void RepliesThatNameTheUndoneDecisionStaySilent(string reply) =>
        Assert.False(PushBack.UndoneRefusal(reply, PushBack.UndoneTargets(Turn4621(), 4621), new HashSet<string>(), Rows).Refuse);

    [Fact]
    public void AnEarlierYesToTheWorkDoesNotExcuseItsStop() =>
        // His yes to the 302N work (#133131 shape) named the machine but held no stop verb: still refused.
        Assert.True(PushBack.UndoneRefusal(Reply4621, PushBack.UndoneTargets(Turn4621("OMG - YES!!!! ALL of that: runs on KOR-302N"), 4621),
            new HashSet<string>(), Rows).Refuse);

    [Fact]
    public void AnEarlierHumanOrderToStopItIsSilent() =>
        Assert.False(PushBack.UndoneRefusal(Reply4621, PushBack.UndoneTargets(Turn4621("stop row 2090 and row 2092 when JM needs the machine"), 4621),
            new HashSet<string>(), Rows).Refuse);

    // ---- B6 narrowings of RULE 6, one per round-4 wrong refusal (each judged wrong in .codex_undone/round4-rule6-judgments.tsv)
    // A lane-token target binds no row in these fixtures (live: rows whose What names the token).
    private static PushBack.UndoneDocument? Quoted(PushBack.UndoneTarget t) => t.Token is null ? Document(t.Id ?? 8101) : null;

    private static bool Refused(string message, params WholeEv[] earlier)
    {
        var events = earlier.Concat(new[] { Prompt(), Stop(message) }).ToArray();
        return PushBack.UndoneRefusal("Done.", PushBack.UndoneTargets(events), new HashSet<string>(), Quoted).Refuse;
    }

    [Theory]
    // 2f566642 L2652: a condition, and the row only as a place to append evidence
    [InlineData("When your CURRENT step is DONE (gate read, commits reviewed, row 8101 Evidence appended), do NOT start the next one. If your current step needs more than 60 more minutes, tell me and stop at a committed sub-step instead.")]
    // 5151ee2a L5242: held-back test cases for a brief
    [InlineData("HOLD BACK (not in the brief): row 8101's case; hold 11156, give 11821.")]
    // 6c215b54 L2423: the sender withdraws its own order
    [InlineData("OverLORD: STOP the pre-check build I ordered at 15:5x if it has started. Row 8101 shrinks to this.")]
    // e7f6edd0 L2050: the row is told to go on
    [InlineData("HOLD the kor install until after v6. Carry on with G5 (row 8101) meanwhile: build, no install.")]
    public void NamedWrongRefusalsOfRound4AreSilent(string message) => Assert.False(Refused(message));

    [Fact]
    public void ADropThatNamesItsSuccessorRowIsSilentAndAPlainDropIsNot()
    {
        PushBack.Verdict Judge(string set) => PushBack.UndoneRefusal("Done.", PushBack.UndoneTargets(new[] { Prompt(),
            new WholeEv(2, WholeKind.Call, "Bash", "python -I oq.py -q \"UPDATE oversight.Commitment SET State=N'dropped', " + set + " WHERE Id=8101\"", "OK", null, false) { AnswerLine = 3 } }),
            new HashSet<string>(), Quoted);
        Assert.False(Judge("Evidence=N'SUPERSEDED by Framework row 148 (same approved design)'").Refuse);   // d0313f99 L2100
        Assert.False(Judge("Evidence=N'FOLDED INTO ROW 2318 on his word'").Refuse);
        Assert.True(Judge("Evidence=N'not needed any more'").Refuse);
    }

    [Fact]
    public void AYesToAListOfDropsCountsAsHisOrder()
    {
        // d7b531a4 L1779: "go - and yes drop all 8" answering a reply that listed the rows
        var list = new WholeEv(1, WholeKind.Text, "", "Still open with you: yes or no on dropping the eight rows (8101, 1216, 1415).", null, null, false);
        var yes = WholeTranscript.Parse(new[] { JsonSerializer.Serialize(new { type = "user", timestamp = T.AddMinutes(-5), message = new { content = "go - and yes drop all 8" } }) }, 2)[0];
        var drop = new WholeEv(4, WholeKind.Call, "Bash", "python -I oq.py -q \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=8101\"", "OK", null, false) { AnswerLine = 5 };
        Assert.False(PushBack.UndoneRefusal("Done.", PushBack.UndoneTargets(new[] { list, yes, Prompt() with { Line = 3 }, drop }), new HashSet<string>(), Quoted).Refuse);
        var noVerb = WholeTranscript.Parse(new[] { JsonSerializer.Serialize(new { type = "user", timestamp = T.AddMinutes(-5), message = new { content = "yes, all of that" } }) }, 2)[0];
        Assert.True(PushBack.UndoneRefusal("Done.", PushBack.UndoneTargets(new[] { list, noVerb, Prompt() with { Line = 3 }, drop }), new HashSet<string>(), Quoted).Refuse);
    }
}
