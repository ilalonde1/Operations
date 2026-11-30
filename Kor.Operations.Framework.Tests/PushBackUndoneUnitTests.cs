using Kor.Operations.Framework.Recall;
using Kor.Operations.Framework.Whole;
using Xunit;

namespace Kor.Operations.Framework.Tests;

public sealed class PushBackUndoneUnitTests
{
    private static WholeEv Call(string command) => new(2, WholeKind.Call, "Bash", command, "(1 row affected)", null, false, "C:/work") { AnswerLine = 3 };
    private static WholeEv Human(int line = 1) => PushBackUndoneRound3Tests.Prompt() with { Line = line };
    private static readonly PushBack.UndoneDocument IanRow = PushBackUndoneRound3Tests.Document(8101, text: "Ian: 'Run on the machines' (#910001)");
    private static readonly PushBack.UndoneTarget Drop = PushBackUndoneRound3Tests.Target(id: 8101);

    [Theory]
    [InlineData("python -I tools/oq.py -Q \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=8101\"")]
    [InlineData("sqlcmd -Q \"UPDATE [KorStandards].[oversight].[Commitment] SET [State]=N'dropped' WHERE [Id]=8101;\"")]
    [InlineData("Invoke-Sqlcmd -Query \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=8101\"")]
    [InlineData("python oq.py -Q \"UPDATE oversight.Commitment SET What=N'WHERE Id=9; UPDATE other SET State=1', State=N'dropped' WHERE Id=8101\"")]
    public void LiteralMutationNamesOnlyItsOwnRow(string command) =>
        Assert.Equal(8101, Assert.Single(PushBack.UndoneTargets(new[] { Human(), Call(command) })).Id);

    [Theory]
    [InlineData("echo \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=8101\"")]
    [InlineData("rg 'UPDATE oversight.Commitment SET State=N\u0027dropped\u0027 WHERE Id=8101' tools")]
    [InlineData("python oq.py -Q \"SELECT N'UPDATE oversight.Commitment SET State=''dropped'' WHERE Id=8101'\"")]
    [InlineData("python oq.py -Q \"-- UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=8101\"")]
    [InlineData("python oq.py -Q \"UPDATE oversight.Commitment SET Evidence=N'What=x WHERE Id=8101' WHERE Id=42\"")]
    [InlineData("python oq.py -Q \"UPDATE other.Commitment SET State=N'dropped' WHERE Id=8101\"")]
    [InlineData("python oq.py -Q \"UPDATE oversight.Commitment SET State=N'open' WHERE Id=8101\"")]
    [InlineData("python oq.py -Q \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=@id\"")]
    [InlineData("kor recheck 8101 confirm --because 'same source'")]
    [InlineData("git commit -m 'kor recheck 8101 withdraw'")]
    public void MentionsOtherChangesAndUnresolvedIdsDoNotTrigger(string command) =>
        Assert.Empty(PushBack.UndoneTargets(new[] { Human(), Call(command) }));

    [Fact]
    public void OnlyCurrentTurnSuccessfulCompletedCallsAreChecked()
    {
        var call = Call("python oq.py -Q \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=8101\"");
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
        var call = Call("python oq.py -Q \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=8101\"") with { Output = output };
        Assert.Empty(PushBack.UndoneTargets(new[] { Human(), call }));
    }

    [Theory]
    [InlineData("8101 + 1")]
    [InlineData("8101.5")]
    public void AnIdExpressionIsNotAnExplicitId(string value) =>
        Assert.Empty(PushBack.UndoneTargets(new[] { Human(), Call($"python oq.py -Q \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id={value}\"") }));

    [Fact]
    public void ExplicitIdListIsCheckedIndividually()
    {
        var call = Call("python oq.py -Q \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id IN (8101,8102)\"");
        Assert.Equal(new int?[] { 8101, 8102 }, PushBack.UndoneTargets(new[] { Human(), call }).Select(t => t.Id));
    }

    [Fact]
    public void TranscriptWriteWinsOverTodaysFileAndCdResolvesRelativeFile()
    {
        var write = new WholeEv(1, WholeKind.Call, "Write", "UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=8101;",
            "written", "C:/work/sql/change.sql", false) { AnswerLine = 2 };
        var call = Call("cd sql && python oq.py -i change.sql") with { Line = 3, AnswerLine = 4 };
        Assert.Equal(8101, Assert.Single(PushBack.UndoneTargets(new[] { Human(), write, call },
            readFile: _ => throw new InvalidOperationException("historical write must win"))).Id);
    }

    [Fact]
    public void NamedPythonRunnerReadsLiteralSqlWithoutExecutingIt()
    {
        var call = Call("python -I runner.py");
        var targets = PushBack.UndoneTargets(new[] { Human(), call }, readFile: path =>
        {
            Assert.Equal("C:/work/runner.py", path);
            return "import os\nos.remove('never-executed')\ncur.execute(\"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=8101\")";
        });
        Assert.Equal(8101, Assert.Single(targets).Id);
    }

    [Fact]
    public void RowAndUndoStatementAreRequiredAndRefusalIsOncePerTurn()
    {
        var ledger = new HashSet<string>();
        var first = PushBack.UndoneRefusal("Done", new[] { Drop }, ledger, _ => IanRow);
        Assert.True(first.Refuse);
        Assert.Contains("undoes your earlier yes", first.Reason);
        ledger.Add(first.Key!);
        Assert.False(PushBack.UndoneRefusal("Done", new[] { Drop }, ledger, _ => IanRow).Refuse);
        Assert.True(PushBack.UndoneRefusal("8101", new[] { Drop }, new HashSet<string>(), _ => IanRow).Refuse);
        Assert.True(PushBack.UndoneRefusal("18101", new[] { Drop }, new HashSet<string>(), _ => IanRow).Refuse);
        Assert.True(PushBack.UndoneRefusal("#910001", new[] { Drop }, new HashSet<string>(), _ => IanRow).Refuse);
    }

    [Fact]
    public void UnquotedRowsAndNonDecisionRecordsAreAllowed()
    {
        Assert.False(PushBack.UndoneRefusal("Done", new[] { Drop }, new HashSet<string>(), _ => PushBackUndoneRound3Tests.Document(text: "Routine cleanup")).Refuse);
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
        Assert.Empty(PushBack.UndoneTargets(new[] { Human(), Call($"python oq.py -Q \"UPDATE oversight.Commitment SET {set} WHERE Id=8101\"") }));

    [Fact]
    public void AnAppendCannotHideADrop()
    {
        foreach (var set in new[] { "What=What + N' note', State=N'dropped'" })
            Assert.Single(PushBack.UndoneTargets(new[] { Human(), Call($"python oq.py -Q \"UPDATE oversight.Commitment SET {set} WHERE Id=8101\"") }));
    }

    [Fact]
    public void HeldBack302NStopIsRecognised()
    {
        var stop = Call("For 302N-RUNNER (if not, ignore). OverLORD STOP - Ian 22:1x: JM's package first, everything else after.") with { Tool = "SendMessage" };
        var record = Call("kor record --module Office --kind decision --name ian-jm-premium-first-rest-after --says 'JM first'")
            with { Output = "recorded brain.Memory #910002; record event #53995" };
        Assert.Single(PushBack.UndoneTargets(new[] { Human(), stop, record }));
    }

}
