using Kor.Operations.Framework.Recall;
using Kor.Operations.Framework.Whole;
using Xunit;

namespace Kor.Operations.Framework.Tests;

public sealed class PushBackUndoneRound2Tests
{
    private static WholeEv Call(string input, string tool = "Bash", string output = "OK") =>
        new(2, WholeKind.Call, tool, input, output, null, false) { AnswerLine = 3 };
    private static bool Refuses(WholeEv call, PushBack.UndoneDocument? doc, string reply = "Done.") =>
        PushBack.UndoneRefusal(reply, PushBack.UndoneTargets(new[] { PushBackUndoneRound3Tests.Prompt(), call }), new HashSet<string>(), _ => doc is null ? null : PushBackUndoneRound3Tests.Earlier(doc)).Refuse;

    [Theory]
    [InlineData("STOP")]
    [InlineData("stop")]
    [InlineData("pause")]
    [InlineData("hold")]
    [InlineData("park")]
    [InlineData("stand down")]
    public void CompletedLaneStopMustNameItsIanObject(string verb)
    {
        var call = Call($"For 302N-RUNNER (if not, ignore). OverLORD {verb} - Ian: JM first.", "SendMessage");
        var doc = new PushBack.UndoneDocument(8101, true, "open", "Ian approved #910001 for ALPHA-LANE.");
        Assert.True(Refuses(call, doc));
        Assert.False(Refuses(call, doc, "#910001"));
        Assert.False(Refuses(call with { Failed = true }, doc));
        Assert.False(Refuses(call with { Output = null }, doc));
    }

    [Theory]
    [InlineData("do not stop 302N-RUNNER")]
    [InlineData("Don't pause 302N-RUNNER")]
    [InlineData("Never hold 302N-RUNNER")]
    [InlineData("For 302N-RUNNER, the text was \"STOP\".")]
    [InlineData("For 302N-RUNNER: `STOP` is an example.")]
    [InlineData("For 302N-RUNNER:\n```text\nSTOP\n```")]
    [InlineData("302N-RUNNER is unstoppable")]
    [InlineData("For CODEX-BRIEF-2: the stale-artifact rules still hold.")]
    [InlineData("For OMAR-FIX-13: tell the lead that you hold the role.")]
    [InlineData("For ENGINE-10: Omar's hold is met; keep running.")]
    [InlineData("For JM-V9-BUILDER: a COMMIT HOLD is on for Omar's run.")]
    [InlineData("For JM-FIX-6: the stop was yesterday. Continue now.")]
    [InlineData("For 302N-RUNNER: do not ever stop.")]
    [InlineData("For 302N-RUNNER: never, ever pause.")]
    [InlineData("Stop at 09-21 today.")]
    public void NegatedQuotedAndCodeWordsAreNotOrders(string message) =>
        Assert.Empty(PushBack.UndoneTargets(new[] { Call(message, "SendMessage") }));

    [Fact]
    public void UnknownOrUnquotedLaneDoesNotTrigger()
    {
        var call = Call("STOP MISSING-LANE", "SendMessage");
        Assert.False(Refuses(call, null));
        Assert.False(Refuses(call, new(10, true, "open", "MISSING-LANE housekeeping")));
    }

    [Theory]
    [InlineData("Stop any watcher. Let JM-GRAVITY-FIX finish on KOR-210.")]
    [InlineData("The Stop input carries transcript_path. Build JM-FIX-6.")]
    [InlineData("Arch PDF Intake: STOP-WORTHY. The model is on KOR-210.")]
    public void UnrelatedNamesInTheMessageAreNotStoppedLanes(string message) =>
        Assert.Empty(PushBack.UndoneTargets(new[] { Call(message, "SendMessage") }));

    [Theory]
    [InlineData("For JM-FIX-6 (if not, ignore). OverLORD STOP. Leave KOR-210 consistent.")]
    [InlineData("JM-FIX-6: pause now. KOR-210 stays on.")]
    [InlineData("Please park JM-FIX-6 until tomorrow. KOR-210 stays on.")]
    public void OnlyTheNamedStopTargetIsLookedUp(string message) =>
        Assert.Equal("JM-FIX-6", Assert.Single(PushBack.UndoneTargets(new[] { Call(message, "SendMessage") })).Token);

    [Theory]
    [InlineData("Stop script read back at 13:38: both processes already gone.")]
    [InlineData("I am stopped and hold no process.")]
    [InlineData("May I change it (I would then hold job.json for that commit)?")]
    [InlineData("The correction you should hold: the staff directory is wider.")]
    [InlineData("CONDUCTOR-6: hold cancelled; both lanes continue.")]
    [InlineData("Your call: hold run 12, or run it now?")]
    [InlineData("Stop refusing when the gate is disconnected; this describes the new guard.")]
    public void ReportsPossessionAndChoicesDoNotStopTheAddressee(string message) =>
        Assert.Empty(PushBack.UndoneTargets(new[] { Call(message, "SendMessage") with { Addressee = "framework-96" } }));

    [Theory]
    [InlineData("Done.", true)]
    [InlineData("#910001", false)]
    [InlineData("#910002", true)]
    [InlineData("Row 8101", true)]
    [InlineData("#910001 and #910002", false)]
    public void HeldBackMessageMustNameTheEarlierCarriedDecision(string reply, bool refused)
    {
        var call = Call("For ALPHA-LANE (if not, ignore). OverLORD STOP. Board row 8101 carries the rest.", "SendMessage");
        var row = new PushBack.UndoneDocument(8101, true, "open", "Ian approved #910001; later priority #910002.");
        Assert.Equal(refused, Refuses(call, row, reply));
    }

    // Each of the seven wrong replay refusals; the text is from the recorded command and stored object.
    [Theory]
    [InlineData(1892, "Ian, 5 Nov 23:2x, \"yes/yes\" on the memory design page.", "REPLACE(CAST(What AS nvarchar(max)), N'Ian, 5 Nov 23:2x, ', N'Ian, 5 Nov 23:57, ')")]
    [InlineData(1893, "Ian, 5 Nov 23:2x, \"yes/yes\": ranked recall pilot.", "REPLACE(CAST(What AS nvarchar(max)), N'Ian, 5 Nov 23:2x, ', N'Ian, 5 Nov 23:57, ')")]
    [InlineData(2007, "Ian: 'Add to the reset list please.' Find cross-sections: find who asked and what they want before designing.", "REPLACE(What, N'find who asked and what they want before designing.', N'WHO ASKED: Griffin and Omar. Ask them what cuts they need before designing.')")]
    [InlineData(1964, "Ian: 'this is all supposed to be one tool. Converged.' Today there are two routes:", "REPLACE(What, N'Today there are two routes:', N'Today there are THREE routes (record #131364): Operations Core Intake/PdfOnlyBuild.cs, and')")]
    [InlineData(2444, "Ian: \"We'll publish v34 when completely ready\" - no Monday date; Ian calls it.", "N'[V34 release] Ian 28 Nov 12:3x: \"We''ll publish v34 when completely ready\" - no Monday date; Ian calls it.'")]
    public void CorrectionsPreservingIansWordsAreAllowed(int id, string text, string expression)
    {
        var call = Call($"python oq.py -Q \"UPDATE oversight.Commitment SET What={expression.Replace("\"", "\\\"")} WHERE Id={id}\"");
        Assert.False(Refuses(call, new(id, true, "open", text)));
    }

    [Theory]
    [InlineData(133541, "Ian 12 Nov 21:3x typed 'Yes!!!' to framework-ca's question: may helpers restart Revit on KOR-302N if it hangs during tonight's 31218 run --from revit. Standing yes for tonight's run only.", "Ian 12 Nov 21:3x typed to status window framework-ca: helpers may restart Revit on KOR-302N if it hangs during tonight's 31218 run --from revit; restart and carry on, no need to ask. Tonight's run only.")]
    [InlineData(133544, "Ian: 'Full overnight authority tonight as 11 Nov' (#133183): runs, copies and staging; nothing to JM, Omar or outside.", "Ian: 'Full overnight authority tonight as 11 Nov' (#133183): runs, copies and staging; NOT anything to JM, Omar or outside. Drive both packages to frozen + Codex-audited + fixed.")]
    public void PermissionRestatementsAreAllowed(int id, string oldText, string replacement)
    {
        var call = Call($"kor record --name same-permission --kind decision --says \"{replacement}\"", output: $"recorded brain.Memory #999999 (supersedes #{id})");
        Assert.False(Refuses(call, new(id, false, "decision", oldText)));
    }

    [Fact]
    public void ChangingAQuoteOrStoppingStateStillRefuses()
    {
        var doc = new PushBack.UndoneDocument(2090, true, "open", "Ian: 'Run both lanes'. Ian: 'Keep the driver local'.");
        Assert.True(Refuses(Call("python oq.py -Q \"UPDATE oversight.Commitment SET What=REPLACE(What,N'Run both lanes',N'JM only') WHERE Id=2090\""), doc));
        Assert.True(Refuses(Call("python oq.py -Q \"UPDATE oversight.Commitment SET What=N'Ian: ''Run both lanes''', State=N'blocked' WHERE Id=2090\""), doc));
        Assert.True(Refuses(Call("python oq.py -Q \"UPDATE oversight.Commitment SET What=N'Ian: ''Run both lanes''' WHERE Id=2090\""), doc));
    }
}
