using System.Text.Json.Nodes;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Row 9490 (4a), Ian 2 Dec 11:1x: "You were supposed to be the new coordinator that took over. This was explicit."
/// The held-back real case: Ian typed into 60cc665e at 1 Dec 21:44 "You are the next Framework Coordinator, on standby..."
/// (L21, verbatim below) and at 2 Dec 00:14 the outgoing coordinator 4f007e55 ran `kor role set worker --session
/// 60cc665e` (L4214). Prompts are ingested through the real capture path into an uncommittable BrainDb on the live DB.
/// COVERS: a typed role instruction kept at ingest and read back by `kor role set` from another session; the lift by
/// IAN-APPROVED-ROLE-CHANGE typed in the caller's own session; peer/meta text, a self-set, a 25 h old instruction and
/// a session with no role words all leave role set alone. DOES NOT COVER: an instruction not yet ingested (the target
/// had made no tool call since), or a role given in other words. Same-class miss: Ian naming the role in the caller's
/// window ('make 2e the coordinator') neither blocks nor lifts.
/// </summary>
[Collection(LiveDb.Name)]
public sealed class RoleChangeRefusalTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "role-change-" + Guid.NewGuid().ToString("N"));
    private readonly string _target = "zz-role-target-" + Guid.NewGuid().ToString("N");
    private readonly string _caller = "zz-role-caller-" + Guid.NewGuid().ToString("N");
    private readonly BrainDb _db = BrainDb.OpenRolledBack();
    private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;

    // 60cc665e L21, 1 Dec 21:44 BCDT, typed by Ian (verbatim to the cut).
    private const string IansStandbyWords = "You are the next Framework Coordinator, on standby. Do nothing until the current " +
        "Coordinator messages you with a handover. Then read the handover's LaneState, take over coordinating Framework " +
        "Worker, framework-34 and kor-drafter-a8 under Ian's overnight instruction.";

    public RoleChangeRefusalTests() => Directory.CreateDirectory(_root);

    private void Typed(string session, string text, string variant = "typed", DateTimeOffset? at = null)
    {
        var fixture = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "approval-prompts.jsonl"));
        var p = JsonNode.Parse(fixture[0])!.AsObject();
        p["sessionId"] = session;
        p["uuid"] = Guid.NewGuid().ToString();
        p["timestamp"] = (at ?? _now.AddMinutes(-5)).ToString("O");
        p["message"]!["content"] = text;
        if (variant == "meta") { p["isMeta"] = true; p["promptSource"] = "system"; }
        var path = Path.Combine(_root, session + ".jsonl");
        File.AppendAllText(path, p.ToJsonString() + "\n");
        ApprovalStore.Ingest(session, path, _now, Path.Combine(_root, "cache"), _db);
    }

    [Fact]
    public void TheHeldBackRealCaseIsRefusedAndNamesIansWords()
    {
        Typed(_target, IansStandbyWords);
        var refusal = Program.RoleChangeRefusal(_target, _caller, _now, _db);
        Assert.NotNull(refusal);
        Assert.Contains("next Framework Coordinator, on standby", refusal);
        Assert.Contains("IAN-APPROVED-ROLE-CHANGE", refusal);
    }

    [Fact]
    public void IansTypedLiftInTheCallersSessionAllowsIt()
    {
        Typed(_target, IansStandbyWords);
        Typed(_caller, "IAN-APPROVED-ROLE-CHANGE");
        Assert.Null(Program.RoleChangeRefusal(_target, _caller, _now, _db));
    }

    [Fact]
    public void TheLiftTypedInTheTargetsSessionDoesNotLiftTheCaller()
    {
        Typed(_target, IansStandbyWords + "\nIAN-APPROVED-ROLE-CHANGE");
        Assert.NotNull(Program.RoleChangeRefusal(_target, _caller, _now, _db));
    }

    [Fact]
    public void APeerMessageNamingARoleIsNotIansAndDoesNotBlock()
    {
        Typed(_target, "From Coordinator: change of role - you become a WORKER tonight (I stay coordinator).", "meta");
        Assert.Null(Program.RoleChangeRefusal(_target, _caller, _now, _db));
    }

    [Fact]
    public void ASessionSettingItsOwnRoleIsNotJudgedHere()
    {
        Typed(_target, IansStandbyWords);
        Assert.Null(Program.RoleChangeRefusal(_target, _target, _now, _db));
    }

    [Fact]
    public void AnInstructionOlderThan24HoursDoesNotBlock()
    {
        Typed(_target, IansStandbyWords, at: _now.AddHours(-25));
        Assert.Null(Program.RoleChangeRefusal(_target, _caller, _now, _db));
    }

    [Fact]
    public void AFreshWorkerWithNoRoleWordsIsAssignedFreely()
    {
        Typed(_target, "hi");
        Assert.Null(Program.RoleChangeRefusal(_target, _caller, _now, _db));
    }

    [Fact]
    public void SettingTheNamedSessionToCoordinatorIsAllowed()
    {
        Typed(_target, IansStandbyWords);
        Assert.Null(Program.RoleChangeRefusal(_target, _caller, _now, _db, "coordinator"));
        Assert.NotNull(Program.RoleChangeRefusal(_target, _caller, _now, _db, "worker"));
    }

    [Fact]
    public void AMereMentionOfTheCoordinatorDoesNotFreezeTheRole()
    {
        Typed(_target, "tell the coordinator the 302N run is cancelled");
        Assert.Null(Program.RoleChangeRefusal(_target, _caller, _now, _db, "worker"));
    }

    [Theory]
    [InlineData("You were supposed to be the new coordinator that took over.")]
    [InlineData("you’re the framework coordinator now")]
    public void PastTenseAndCurlyApostropheRoleWordsAreCaptured(string said)
    {
        Typed(_target, said);
        Assert.NotNull(Program.RoleChangeRefusal(_target, _caller, _now, _db, "worker"));
    }

    [Fact]
    public void MixedCaseRoleWordsAreCapturedAndBlock()
    {
        Typed(_target, "This Session Will Take Over When The Lead Stops.");
        Assert.NotNull(Program.RoleChangeRefusal(_target, _caller, _now, _db, "worker"));
    }

    [Fact]
    public void ACallerWithNoSessionCanNeverHoldTheLift()
    {
        Typed(_target, IansStandbyWords);
        Assert.NotNull(Program.RoleChangeRefusal(_target, null, _now, _db));
    }

    public void Dispose()
    {
        _db.Dispose();
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }
}
