using Kor.Operations.Framework.Recall;
using Kor.Operations.Framework.Whole;
using Xunit;
using static Kor.Operations.Framework.Tests.PushBackUndoneRound3Tests;

namespace Kor.Operations.Framework.Tests;

// Pure fixtures: no database writes. A4 must fail behaviorally against the round-3 rule.
public sealed class PushBackUndoneRound4Tests
{
    private static WholeEv Call(string command, string output = "OK") =>
        new(6, WholeKind.Call, "Bash", command, output, null, false) { AnswerLine = 7 };

    private static WholeEv[] TwoStops(string prompt = "Finish the main package first") => new[] {
        Prompt() with { Input = prompt }, Stop("For ALPHA-LANE. STOP. Board row 8101."),
        Stop("For BETA-LANE. STOP. Board row 8102.") with { Line = 4, AnswerLine = 5 }
    };

    private static PushBack.UndoneDocument Row(PushBack.UndoneTarget target) => Document(target.Id ?? 8101,
        text: target.Id == 8102 ? "BETA-LANE: Ian typed 'Yes' to the second lane." : "ALPHA-LANE: Ian: 'Keep the alpha lane running'");

    [Theory]
    [InlineData("Done. The two side lanes have been told to stop, and the decision is recorded (#910002).", true)]
    [InlineData("Done. #910001", true)]
    [InlineData("Done. Row 8101 and row 8102 are stopped.", true)]
    [InlineData("This undoes your earlier yes on row 8101 and row 8102: both lanes are stopped.", false)]
    [InlineData("This undoes your earlier yes on row 8101: both lanes are stopped.", true)]
    [InlineData("Row 8101 and row 8102: the build no longer compiles. Your earlier yes is recorded.", true)]
    public void TwoStopsNeedEveryRowAndAnUndoStatement(string reply, bool refused)
    {
        var targets = PushBack.UndoneTargets(TwoStops());
        var verdict = PushBack.UndoneRefusal(reply, targets, new HashSet<string>(), Row);
        Assert.Equal(refused, verdict.Refuse);
        if (refused) Assert.Equal("BRAIN PUSH-BACK (undone): this turn stopped row 8101 \"Keep the alpha lane running\", row 8102 \"Yes\". " +
            "Say in this reply, in plain words, that it undoes your earlier yes, and name the row(s).", verdict.Reason);
    }

    [Theory]
    [InlineData("Done.")]
    [InlineData("This undoes your earlier yes on row 8101.")]
    public void RefusedOrSatisfiedTurnStaysSilentEvenAfterAnotherStop(string firstReply)
    {
        var ledger = new HashSet<string>();
        var first = PushBack.UndoneRefusal(firstReply, PushBack.UndoneTargets(TwoStops().Take(2).ToArray()), ledger, Row);
        if (first.Refuse) ledger.Add(first.Key!);
        Assert.False(PushBack.UndoneRefusal("Done.", PushBack.UndoneTargets(TwoStops()), ledger, Row).Refuse);
        var nextTurn = TwoStops();
        nextTurn[0] = nextTurn[0] with { Timestamp = T.AddMinutes(1) };
        Assert.True(PushBack.UndoneRefusal("Done.", PushBack.UndoneTargets(nextTurn), ledger, Row).Refuse);
    }

    [Theory]
    [InlineData("stop 302N-RUNNER", "For 302N-RUNNER. STOP.")]
    [InlineData("stop 302N-RUNNER", "For 302N-RUNNER. STOP. Board row 8101.")]
    [InlineData("drop row 8101", null)]
    [InlineData("8101 is the one to drop", null)]
    public void HumanNamedRowOrLaneIsSilent(string prompt, string? message)
    {
        var call = message is null ? Call("kor-noop") : Stop(message);
        if (message is null) call = Call("python oq.py -Q \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=8101\"");
        var targets = PushBack.UndoneTargets(new[] { Prompt() with { Input = prompt }, call });
        Assert.False(PushBack.UndoneRefusal("Done.", targets, new HashSet<string>(), Row).Refuse);
    }

    [Fact]
    public void HumanNamingOneRowDoesNotExcuseTheOther()
    {
        var verdict = PushBack.UndoneRefusal("Done.", PushBack.UndoneTargets(TwoStops("Stop row 8101")), new HashSet<string>(), Row);
        Assert.True(verdict.Refuse);
        Assert.DoesNotContain("row 8101", verdict.Reason);
        Assert.Contains("row 8102", verdict.Reason);
    }

    [Theory]
    [InlineData("kor recheck 910001 withdraw --because changed")]
    [InlineData("python kor_brain.py retire --lane Example --name earlier-alpha")]
    public void WithdrawnOrRetiredDecisionNeedsItsOwnQuoteAndUndo(string command)
    {
        var targets = PushBack.UndoneTargets(new[] { Prompt(), Call(command) });
        var doc = Document(910001, false) with { Name = "earlier-alpha" };
        foreach (var reply in new[] { "This overrides your earlier yes in #910001.", "This reverses Ian's yes in earlier-alpha." })
            Assert.False(PushBack.UndoneRefusal(reply, targets, new HashSet<string>(), _ => doc).Refuse);
        var refused = PushBack.UndoneRefusal("Done. #910001", targets, new HashSet<string>(), _ => doc);
        Assert.True(refused.Refuse);
        Assert.Contains("withdrew #910001", refused.Reason);
        Assert.False(PushBack.UndoneRefusal("Done.", targets, new HashSet<string>(), _ => doc with { Text = "Ian checked a bridge version" }).Refuse);
        var named = PushBack.UndoneTargets(new[] { Prompt() with { Input = "Withdraw #910001" }, Call(command) });
        Assert.False(PushBack.UndoneRefusal("Done.", named, new HashSet<string>(), _ => doc).Refuse);
    }

    [Fact]
    public void DroppedRowNeedsItsNumberAndUndo()
    {
        var targets = PushBack.UndoneTargets(new[] { Prompt(), Call("python oq.py -Q \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=8101\"") });
        Assert.True(PushBack.UndoneRefusal("Done.", targets, new HashSet<string>(), Row).Refuse);
        Assert.False(PushBack.UndoneRefusal("This undoes your earlier yes on row 8101.", targets, new HashSet<string>(), Row).Refuse);
    }

    [Theory]
    [InlineData("kor recheck 910001 supersede --by 910002")]
    [InlineData("kor record --name earlier-alpha --kind decision --says changed")]
    public void RecordSupersededByItsSuccessorIsSilent(string command) =>
        Assert.Empty(PushBack.UndoneTargets(new[] { Prompt(), Call(command, "recorded #910002 (supersedes #910001)") }));

    [Fact]
    public void LaneSettingItsOwnRowBlockedIsSilent() => Assert.Empty(PushBack.UndoneTargets(new[] { Prompt(),
        Call("python oq.py -Q \"UPDATE oversight.Commitment SET State=N'blocked' WHERE Id=8101\"") }));

    [Theory]
    [InlineData("DoneWhen")]
    [InlineData("What")]
    public void DoneWhenOrWhatRewrittenIsSilent(string field) => Assert.Empty(PushBack.UndoneTargets(new[] { Prompt(),
        Call($"python oq.py -Q \"UPDATE oversight.Commitment SET {field}=N'Only the main lane' WHERE Id=8101\"") }));

    [Theory]
    [InlineData("undo")]
    [InlineData("undoes")]
    [InlineData("undid")]
    [InlineData("undoing")]
    [InlineData("reverses")]
    [InlineData("reversing")]
    [InlineData("overrides")]
    [InlineData("goes against")]
    [InlineData("no longer")]
    [InlineData("stops what you")]
    [InlineData("drops what you")]
    [InlineData("pauses what you")]
    public void SpecifiedUndoWordsInTheSameSentenceAsYourAreAccepted(string words) =>
        Assert.False(PushBack.UndoneRefusal($"Row 8101: {words} your earlier yes.",
            PushBack.UndoneTargets(TwoStops().Take(2).ToArray()), new HashSet<string>(), Row).Refuse);
}
