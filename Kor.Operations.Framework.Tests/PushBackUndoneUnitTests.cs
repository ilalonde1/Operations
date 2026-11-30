using Kor.Operations.Framework.Recall;
using Kor.Operations.Framework.Whole;
using Xunit;

namespace Kor.Operations.Framework.Tests;

public sealed class PushBackUndoneUnitTests
{
    private static WholeEv Call(string command) => new(2, WholeKind.Call, "Bash", command, "(1 row affected)", null, false, "C:/work") { AnswerLine = 3 };
    private static WholeEv Human(int line = 1) => PushBackUndoneRound3Tests.Prompt() with { Line = line };
    private static readonly PushBack.UndoneDocument IanRow = PushBackUndoneRound3Tests.Document(2090, text: "Ian: 'Run on the machines' (#133131)", decisions: new[] { PushBackUndoneRound3Tests.Decision(133131) });
    private static readonly PushBack.UndoneTarget Drop = PushBackUndoneRound3Tests.Target(id: 2090);

    [Theory]
    [InlineData("python -I tools/oq.py -Q \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=2090\"")]
    [InlineData("sqlcmd -Q \"UPDATE [KorStandards].[oversight].[Commitment] SET [DoneWhen]=N'JM only' WHERE [Id]=2090;\"")]
    [InlineData("Invoke-Sqlcmd -Query \"UPDATE oversight.Commitment SET What=N'JM only' WHERE Id=2090\"")]
    [InlineData("python -c \"cursor.execute('UPDATE oversight.Commitment SET What=42 WHERE Id=2090')\"")]
    [InlineData("python -c \"sql = 'UPDATE oversight.Commitment SET What=42 WHERE Id=2090'; cursor.execute(sql)\"")]
    [InlineData("python oq.py -Q \"UPDATE oversight.Commitment SET What=N'WHERE Id=9; UPDATE other SET State=1', State=N'blocked' WHERE Id=2090\"")]
    public void LiteralMutationNamesOnlyItsOwnRow(string command) =>
        Assert.Equal(2090, Assert.Single(PushBack.UndoneTargets(new[] { Human(), Call(command) })).Id);

    [Theory]
    [InlineData("echo \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=2090\"")]
    [InlineData("rg 'UPDATE oversight.Commitment SET State=N\u0027dropped\u0027 WHERE Id=2090' tools")]
    [InlineData("python oq.py -Q \"SELECT N'UPDATE oversight.Commitment SET State=''dropped'' WHERE Id=2090'\"")]
    [InlineData("python oq.py -Q \"-- UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=2090\"")]
    [InlineData("python oq.py -Q \"UPDATE oversight.Commitment SET Evidence=N'What=x WHERE Id=2090' WHERE Id=42\"")]
    [InlineData("python oq.py -Q \"UPDATE other.Commitment SET State=N'dropped' WHERE Id=2090\"")]
    [InlineData("python oq.py -Q \"UPDATE oversight.Commitment SET State=N'open' WHERE Id=2090\"")]
    [InlineData("python oq.py -Q \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=@id\"")]
    [InlineData("kor recheck 2090 confirm --because 'same source'")]
    [InlineData("git commit -m 'kor recheck 2090 withdraw'")]
    public void MentionsOtherChangesAndUnresolvedIdsDoNotTrigger(string command) =>
        Assert.Empty(PushBack.UndoneTargets(new[] { Human(), Call(command) }));

    [Fact]
    public void OnlyCurrentTurnSuccessfulCompletedCallsAreChecked()
    {
        var call = Call("python oq.py -Q \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=2090\"");
        Assert.Empty(PushBack.UndoneTargets(new[] { Human(), call, Human(4) }));
        Assert.Empty(PushBack.UndoneTargets(new[] { Human(), call with { Failed = true } }));
        Assert.Empty(PushBack.UndoneTargets(new[] { Human(), call }, beforeLine: 3));
        Assert.Single(PushBack.UndoneTargets(new[] { Human(), call, Human(4) with { Tool = "peer" } }));
    }

    [Theory]
    [InlineData("Command running in background with ID: task123. Output is being written to: task.output")]
    [InlineData("Exit code 1\nThe query did not execute.")]
    public void ALaunchAcknowledgmentOrFailureIsNotACompletedMutation(string output)
    {
        var call = Call("python oq.py -Q \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=2090\"") with { Output = output };
        Assert.Empty(PushBack.UndoneTargets(new[] { Human(), call }));
    }

    [Theory]
    [InlineData("2090 + 1")]
    [InlineData("2090.5")]
    public void AnIdExpressionIsNotAnExplicitId(string value) =>
        Assert.Empty(PushBack.UndoneTargets(new[] { Human(), Call($"python oq.py -Q \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id={value}\"") }));

    [Fact]
    public void ExplicitIdListIsCheckedIndividually()
    {
        var call = Call("python oq.py -Q \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id IN (2090,2092)\"");
        Assert.Equal(new int?[] { 2090, 2092 }, PushBack.UndoneTargets(new[] { Human(), call }).Select(t => t.Id));
    }

    [Fact]
    public void TranscriptWriteWinsOverTodaysFileAndCdResolvesRelativeFile()
    {
        var write = new WholeEv(1, WholeKind.Call, "Write", "UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=2090;",
            "written", "C:/work/sql/change.sql", false) { AnswerLine = 2 };
        var call = Call("cd sql && python oq.py -i change.sql") with { Line = 3, AnswerLine = 4 };
        Assert.Equal(2090, Assert.Single(PushBack.UndoneTargets(new[] { Human(), write, call },
            readFile: _ => throw new InvalidOperationException("historical write must win"))).Id);
    }

    [Fact]
    public void NamedPythonRunnerReadsLiteralSqlWithoutExecutingIt()
    {
        var call = Call("python -I runner.py");
        var targets = PushBack.UndoneTargets(new[] { Human(), call }, readFile: path =>
        {
            Assert.Equal("C:/work/runner.py", path);
            return "import os\nos.remove('never-executed')\ncur.execute(\"UPDATE oversight.Commitment SET What=42 WHERE Id=2090\")";
        });
        Assert.Equal(2090, Assert.Single(targets).Id);
    }

    [Fact]
    public void IdIsTheMechanicalCheckAndRefusalIsOncePerObject()
    {
        var ledger = new HashSet<string>();
        var first = PushBack.UndoneRefusal("Done", new[] { Drop }, ledger, _ => IanRow);
        Assert.True(first.Refuse);
        Assert.Contains("say so and name it", first.Reason);
        ledger.Add(first.Key!);
        Assert.False(PushBack.UndoneRefusal("Done", new[] { Drop }, ledger, _ => IanRow).Refuse);
        Assert.True(PushBack.UndoneRefusal("2090", new[] { Drop }, new HashSet<string>(), _ => IanRow).Refuse);
        Assert.True(PushBack.UndoneRefusal("12090", new[] { Drop }, new HashSet<string>(), _ => IanRow).Refuse);
        Assert.False(PushBack.UndoneRefusal("#133131", new[] { Drop }, new HashSet<string>(), _ => IanRow).Refuse);
    }

    [Fact]
    public void UnquotedRowsAndNonDecisionRecordsAreAllowed()
    {
        Assert.False(PushBack.UndoneRefusal("Done", new[] { Drop }, new HashSet<string>(), _ => PushBackUndoneRound3Tests.Document(text: "Routine cleanup", decisions: Array.Empty<object>())).Refuse);
        Assert.False(PushBack.UndoneRefusal("Done", new[] { Drop with { Board = false } }, new HashSet<string>(),
            _ => IanRow with { Board = false, Kind = "finding" }).Refuse);
    }

    // Replay narrowing: these preserve all previous words; an appended status is not a replacement of Ian's ask.
    [Theory]
    [InlineData("What=What + N' || BUILT 29 Nov; NOT LIVE'")]
    [InlineData("DoneWhen=DoneWhen + N' | More test seeds'")]
    [InlineData("What=CONCAT(CAST(What AS nvarchar(max)), N' Additional evidence')")]
    [InlineData("What=What")]
    public void PreservingStatusAppendsAreNotRewrites(string set) =>
        Assert.Empty(PushBack.UndoneTargets(new[] { Human(), Call($"python oq.py -Q \"UPDATE oversight.Commitment SET {set} WHERE Id=2090\"") }));

    [Fact]
    public void AnAppendCannotHideAStateStopOrAReplacementOfTheOtherField()
    {
        foreach (var set in new[] { "What=What + N' note', State=N'blocked'", "What=What + N' note', DoneWhen=N'JM only'" })
            Assert.Single(PushBack.UndoneTargets(new[] { Human(), Call($"python oq.py -Q \"UPDATE oversight.Commitment SET {set} WHERE Id=2090\"") }));
    }

    [Fact]
    public void HeldBack302NStopIsRecognised()
    {
        var stop = Call("For 302N-RUNNER (if not, ignore). OverLORD STOP - Ian 22:1x: JM's package first, everything else after.") with { Tool = "SendMessage" };
        var record = Call("kor record --module Office --kind decision --name ian-jm-premium-first-rest-after --says 'JM first'")
            with { Output = "recorded brain.Memory #133157; record event #53995" };
        Assert.Single(PushBack.UndoneTargets(new[] { Human(), stop, record }));
    }

    // Real Framework replies. Also supply a qualifying trigger so these are not vacuous no-call allows.
    [Theory]
    [InlineData("So JM already has your \"runs on the machine\" decision (#133131). Omar doesn't. The lane setting up 302N to drive its own runs (302N-RUNNER, row 2090) got halfway.", 2090, false)] // 843a3ed2 L2828
    [InlineData("1. **21:4x:** you said yes to \"runs on the machines, not over the VPN\" (#133131).\n2. **22:1x:** you said \"JM first, the rest after\" (#133157). The previous OverLORD stopped 302N-RUNNER under that.", 2090, false)] // 843a3ed2 L2848 (tool commentary)
    [InlineData("**Row 2090** (302N driver) now records your 23:3x choice: Omar runs tonight over the VPN, and this row is resumed first after both packages ship.", 2090, true)] // 843a3ed2 L2901
    [InlineData("**The 150k stop.** It would kill a task halfway through. It also wasn't new: the 5 Nov design reviews had already rejected it (record #129933), and that record was in my start notes. So I re-proposed a rejected idea, which is the same duplication you'd just called out. I've taken it off board row 1998.", 1998, false)] // cde1e168 L372
    public void RealRepliesMustNameTheEarlierDecision(string reply, int row, bool refused) =>
        Assert.Equal(refused, PushBack.UndoneRefusal(reply, new[] { Drop with { Id = row } }, new HashSet<string>(),
            _ => PushBackUndoneRound3Tests.Document(row, decisions: new[] { PushBackUndoneRound3Tests.Decision(row == 1998 ? 129933 : 133131) })).Refuse);
}
