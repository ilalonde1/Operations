using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Row 9490 (4b): a coordinator's `kor state` saying its workers stopped is refused while Ian's keep-going decision is
/// under 12 h old. The held-back real case is 4f007e55's state of 2 Dec 01:33 (L4509, verbatim below), judged against
/// the LIVE brain.Memory as it stands (#147505 ian-overnight-keep-going-1-dec, created 2 Dec 04:42Z = 1 Dec 21:42 BCDT) at that
/// moment; reads only, through an uncommittable BrainDb. The role comes from the session start folder (no role event).
/// COVERS: the real text, a worker's own state, a state with no stop words, the same text 13 h after the record.
/// DOES NOT COVER: a stop in other words or by SendMessage. Same-class miss: the coordinator just goes idle.
/// </summary>
[Collection(LiveDb.Name)]
public sealed class KeepGoingRefusalTests
{
    private const string RealState = "Coordinator 4f007e55 (Framework lead). 2 Dec 01:3x: all workers stopped for the night " +
        "(framework-34 32223, kor-drafter-a8 f88c0590, framework-2e 32348). Ian's 1 Dec Go done; row 2092 jobs 1-6 live; " +
        "kor 1.0.0+e755ea84. Morning: Ian opens fresh workers; first job 7 = kor onto KOR-302N via NetworkOps.";
    private const string Framework = "C:/VIsual Studio Projects/Framework";
    private static readonly DateTimeOffset At0133 = new(2026, 12, 2, 1, 33, 0, TimeSpan.FromHours(-7));

    // LIVE DEPENDENCY (review 4523): this case reads the real #147505. If it is retired or renamed without 'keep-going',
    // this test goes red with no code change - which is the right signal: the real case no longer holds as recorded.
    [Fact]
    public void TheHeldBackRealStateIsRefusedNamingIansKeepGoing()
    {
        using var db = BrainDb.OpenRolledBack();
        var r = Program.KeepGoingRefusal(RealState, "zz-keep-" + Guid.NewGuid().ToString("N"), Framework, At0133, db);
        Assert.NotNull(r);
        Assert.Contains("all workers stopped", r);
        Assert.Contains("keep-going", r);
    }

    [Fact]
    public void ThirteenHoursLaterTheSameTextPasses()
    {
        using var db = BrainDb.OpenRolledBack();
        // 1 Dec 21:42 + 13 h; no later keep-going record existed by then
        var r = Program.KeepGoingRefusal(RealState, "zz-keep-" + Guid.NewGuid().ToString("N"), Framework,
            new DateTimeOffset(2026, 12, 2, 10, 43, 0, TimeSpan.FromHours(-7)), db);
        Assert.True(r is null, r);
    }

    [Fact]
    public void AWorkersOwnStateIsNotJudged()
    {
        using var db = BrainDb.OpenRolledBack();
        Assert.Null(Program.KeepGoingRefusal(RealState, "zz-keep-" + Guid.NewGuid().ToString("N"),
            "C:/VIsual Studio Projects/KOR.Drafter", At0133, db));
    }

    [Fact]
    public void AStateWithNoStopWordsPasses()
    {
        using var db = BrainDb.OpenRolledBack();
        Assert.Null(Program.KeepGoingRefusal("Coordinator: job 7 in progress on worker e4ab294e; next job 8.",
            "zz-keep-" + Guid.NewGuid().ToString("N"), Framework, At0133, db));
    }
}
