using Kor.Operations.Framework.Recall;
using Kor.Operations.Framework.Whole;
using Xunit;
using static Kor.Operations.Framework.Tests.PushBackUndoneRound3Tests;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Row 2318 (B6) round 2 of RULE 6, pure (no database, no transcript file).
/// COVERS: the checkpoint class from the round-1 window's one wrong refusal (78ff5dac L2855) - a stop whose own sentence says what it
/// waits for or when work resumes is silent; open-ended stops and a stop that only names where to stop are still refused; a row in a
/// "resume" sentence is not stopped; a rolled-back or 0-rows drop is silent; a lookup that throws skips rule 6 alone and is reported
/// to the caller's fault sink. DOES NOT COVER: the live hook's tail-first read (measured, not unit tested) or its error-log line.
/// SAME-CLASS MISS: "stop row 8101 until JM ships" is silent - a bounded stop still parks Ian's yes until the event.
/// </summary>
public sealed class PushBackUndoneCheckpointTests
{
    private static PushBack.UndoneDocument? Quoted(PushBack.UndoneTarget t) => t.Token is null ? Document(t.Id ?? 8101) : null;

    private static bool Refused(string message) => PushBack.UndoneRefusal("Done.",
        PushBack.UndoneTargets(new[] { Prompt(), Stop(message) with { Addressee = "a01dc8ec52170d25b" } }), new HashSet<string>(), Quoted).Refuse;

    // 78ff5dac L2855's stop, verbatim apart from the row number (10369 -> 8101).
    private const string L2855 = "From the lead - Ian's DECISION, typed 20 Dec ~11:1x: \"yes, accept on a change just records it\" (#157063). So: Accept on a \"Suggest a change\" proposal records who, when and which existing detail it is about, and marks the proposal accepted; it does nothing else. Resume row 8101, A1-A4, as briefed. Two notes: (1) the commit reviewer now BLOCKS duplicates of existing code; (2) kor_review costs about $0.3-0.6 per commit (office rule), not $0.15. Stop again at A4 for Ian's yes on applying migration 211. Same progress file; report at DONE or DECISION.";

    [Fact]
    public void TheWindowCheckpointStopIsSilent() => Assert.False(Refused(L2855));

    [Theory]
    [InlineData("Row 8101: stop at A4 and wait for Ian's go on the install.")]
    [InlineData("Pause row 8101 until migration 211 lands, then resume.")]
    [InlineData("Hold row 8101 until 15:00.")]
    [InlineData("Stop row 8101 at the gate pending the engineer's sign-off.")]
    [InlineData("Stop row 8101 after B2, then resume at B3 tomorrow.")]
    [InlineData("Please park row 8101 until tomorrow.")]   // was a stop in round 1 (PushBackUndoneRound2Tests' binding case)
    public void AStopThatSaysWhatItWaitsForIsACheckpoint(string message) => Assert.False(Refused(message));

    [Theory]
    [InlineData("Stop row 8101 until further notice.")]
    [InlineData("Stop row 8101 until I say so.")]
    [InlineData("Pause row 8101 for now.")]
    [InlineData("Stop row 8101 indefinitely.")]
    [InlineData("Stop row 8101 at the next safe point: commit what you have, then end.")]
    public void MustRefuseAnOpenEndedStop(string message) => Assert.True(Refused(message));

    [Fact]
    public void ARowToldToResumeIsNotStoppedByAnotherSentencesStop() =>
        Assert.False(Refused("Resume row 8101 as briefed. Stop the side work now."));

    private static WholeEv Sql(string sql, string output) =>
        new(2, WholeKind.Call, "Bash", "python -I oq.py -q \"" + sql + "\"", output, null, false) { AnswerLine = 3 };

    [Theory]
    [InlineData("BEGIN TRAN; UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=8101; ROLLBACK", "(1 rows affected)")]
    [InlineData("UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=8101", "(0 rows affected)")]
    public void ADropThatChangedNothingIsNotADrop(string sql, string output) =>
        Assert.Empty(PushBack.UndoneTargets(new[] { Prompt(), Sql(sql, output) }));

    [Theory]
    [InlineData("BEGIN TRAN; UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=8101; COMMIT", "(1 rows affected)")]
    [InlineData("UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=8101", "(1 rows affected)")]
    public void ACommittedDropIsStillADrop(string sql, string output) =>
        Assert.Equal(8101, Assert.Single(PushBack.UndoneTargets(new[] { Prompt(), Sql(sql, output) })).Id);

    [Fact]
    public void DecideWithALookupThatThrowsSkipsRule6AloneAndReportsIt()
    {
        var faults = new List<Exception>();
        var history = new[] { Prompt(), Sql("UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=8101", "(1 rows affected)") };
        var v = PushBack.Decide("Done.", new List<Kor.Operations.Framework.Recall.BrainRecall.Ranked>(), new HashSet<string>(), history,
            _ => throw new InvalidOperationException("server unreachable"), undoneFault: faults.Add);
        Assert.False(v.Refuse);
        Assert.Equal("server unreachable", Assert.Single(faults).Message);
        // the same turn with a working lookup is refused, so the silence above is the fault path, not the fixture
        Assert.True(PushBack.Decide("Done.", new List<Kor.Operations.Framework.Recall.BrainRecall.Ranked>(), new HashSet<string>(), history,
            Quoted).Refuse);
    }
}
