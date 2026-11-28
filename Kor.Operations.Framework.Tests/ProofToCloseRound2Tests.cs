using System.Reflection;
using System.Text.Json;
using Kor.Operations.Framework.Proof;
using Kor.Operations.Framework.Records;
using Kor.Operations.Framework.Start;
using Xunit;

namespace Kor.Operations.Framework.Tests;

// Frozen before round-two implementation. No private transcript or installed payload in these unit cases.
// Covers declared scope, guard identity, fail-closed replay state and close-time hash mutation.
// Does not establish installed deployment or authenticity of a supplied historical fixture.
public class ProofToCloseRound2Tests
{
    [Fact]
    public void OverflowRowCitationIsARefusalBeforeAnyDatabaseRead() =>
        Assert.Throws<RecordRefusedException>(() => ProofStore.Lesson(null!, "row:99999999999"));

    [Fact]
    public void NullFinishLineIsAPlainRefusal() =>
        Assert.Throws<RecordRefusedException>(() => CloseProof.Subject("Framework", "build a guard", null!));

    [Fact]
    public void WorkNamingACheckIsFlaggedOnTheBoardWithoutRefusingIt()
    {
        var row = JsonSerializer.Deserialize<BoardRow>("""{"Id":7,"Owner":"Framework","State":"open","What":"run the existing tests","DoneWhen":"results read","RowKind":"work"}""")!;
        var state = new BoardState(new[] { "Framework" }, new[] { row }, false, Array.Empty<OwedRow>(), "live", Array.Empty<GuardRow>(), "live");
        var text = BoardRender.Render(state, new DateTime(2026, 11, 28), null, "kor start --part board");
        Assert.Contains("WORK ROWS THAT NAME A CHECK", text);
        Assert.Contains("7", text);
    }

    private static object? Call(string method, params object?[] args)
    {
        var type = typeof(CloseProof).Assembly.GetType("Kor.Operations.Framework.Proof.HookReplay");
        Assert.NotNull(type);
        var m = type.GetMethod(method, BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(m);
        try { return m.Invoke(null, args); }
        catch (TargetInvocationException e) when (e.InnerException is not null) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    }

    [Theory]
    [InlineData("PreToolUse", "{\"hookSpecificOutput\":{\"permissionDecision\":\"deny\",\"permissionDecisionReason\":\"kor whole W3: unopened\"}}", "kor-whole/W3")]
    [InlineData("Stop", "{\"decision\":\"block\",\"reason\":\"kor whole W3: unopened\"}", "kor-whole/W3")]
    public void HookDecisionIdentifiesTheGuardNotJustTheSharedCommand(string ev, string output, string guard) =>
        Assert.Equal(guard, Call("RefusalIdentity", ev, output));

    [Theory]
    [InlineData("bash/rule-8")]
    [InlineData("coordinator-role")]
    [InlineData("unknown-live-db-guard")]
    public void StatefulReplayWithoutItsFixtureIsRefused(string guard) =>
        Assert.Throws<RecordRefusedException>(() => Call("RequireFixture", guard, null));

    [Fact]
    public void SameCommandDoesNotMakeTwoDifferentGuardsTheSameMechanism()
    {
        Assert.NotEqual(Call("Mechanism", "kor context --hook", "/hooks/PreToolUse/0/hooks/0", "kor-whole/W3"),
                        Call("Mechanism", "kor context --hook", "/hooks/PreToolUse/0/hooks/0", "kor-context/G5"));
    }

    [Fact]
    public void ActualCoordinatorDecisionUsesSpacesInItsGuardName() =>
        Assert.Equal("coordinator-role", Call("RefusalIdentity", "PreToolUse",
            """{"hookSpecificOutput":{"permissionDecision":"deny","permissionDecisionReason":"Coordinator role refuses product run: send-set.ps1"}}"""));

    [Theory]
    [InlineData("{\"error\":\"replay failed\"}")]
    [InlineData("{\"hookSpecificOutput\":{\"permissionDecision\":\"ask\"}}")]
    public void AnErrorOrManualDecisionCannotBecomeAnAllow(string output) =>
        Assert.Throws<RecordRefusedException>(() => Call("RefusalIdentity", "PreToolUse", output));

    [Fact]
    public void AChangedInstalledFileRefusesCloseEvenWhenSettingsAreUnchanged()
    {
        var dir = Path.Combine(Path.GetTempPath(), "proof2-case-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "guard.py");
            File.WriteAllText(file, "working");
            var expected = CloseProof.FileHash(file);
            File.WriteAllText(file, "removed");
            Assert.Throws<RecordRefusedException>(() => Call("VerifyFiles", JsonSerializer.Serialize(new Dictionary<string, string> { [file] = expected })));
        }
        finally { Directory.Delete(dir, true); }
    }
}
