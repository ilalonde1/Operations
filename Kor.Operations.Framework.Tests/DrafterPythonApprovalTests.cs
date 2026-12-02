using System.Text.Json.Nodes;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Row 2092 item 3: the IAN-APPROVED-PYTHON lift is read from brain.Event (ApprovalStore), not from the machine-local
/// claude_prompt_recorder file. Prompts go through the real capture path into an uncommittable BrainDb on the live DB.
/// COVERS: a lane brief (sdk) and a peer message (meta) holding the words do not lift; Ian's typed line lifts; another
/// session's typed line does not; one over an hour old does not; a database failure does not lift.
/// DOES NOT COVER the token typed mid-line. Same-class miss: one typed lift serves every new .py for an hour.
/// </summary>
[Collection(LiveDb.Name)]
public sealed class DrafterPythonApprovalTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "py-lift-" + Guid.NewGuid().ToString("N"));
    private readonly string _session = "zz-pylift-" + Guid.NewGuid().ToString("N");
    private readonly BrainDb _db = BrainDb.OpenRolledBack();
    private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;

    public DrafterPythonApprovalTests() => Directory.CreateDirectory(_root);

    private string Prompt(string session, string text, string variant = "typed", DateTimeOffset? at = null)
    {
        var fixture = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "approval-prompts.jsonl"));
        var p = JsonNode.Parse(fixture[0])!.AsObject();
        p["sessionId"] = session;
        p["uuid"] = Guid.NewGuid().ToString();
        p["timestamp"] = (at ?? _now.AddMinutes(-2)).ToString("O");
        p["message"]!["content"] = text;
        if (variant == "sdk") { p["entrypoint"] = "sdk-cli"; p["promptSource"] = "sdk"; }
        if (variant == "meta") { p["isMeta"] = true; p["promptSource"] = "system"; }
        var path = Path.Combine(_root, session + ".jsonl");
        File.AppendAllText(path, p.ToJsonString() + "\n");
        return path;
    }

    private bool Lifted(string transcript) =>
        DrafterPythonGuard.Approved(_session, _now, _db, transcript, Path.Combine(_root, "cache"));

    [Fact]
    public void IansTypedLineLifts() => Assert.True(Lifted(Prompt(_session, "IAN-APPROVED-PYTHON for the one probe")));

    [Fact]
    public void ALaneBriefHoldingTheWordsDoesNotLift()
    {
        Assert.False(Lifted(Prompt(_session, "IAN-APPROVED-PYTHON", "sdk")));
        Assert.True(Lifted(Prompt(_session, "IAN-APPROVED-PYTHON")));   // control: the same fixture DOES lift when typed
    }

    [Fact]
    public void APeerMessageHoldingTheWordsDoesNotLift()
    {
        Assert.False(Lifted(Prompt(_session, "IAN-APPROVED-PYTHON", "meta")));
        Assert.True(Lifted(Prompt(_session, "IAN-APPROVED-PYTHON")));   // control
    }

    [Fact]
    public void ALineOverAnHourOldDoesNotLift()
    {
        Assert.False(Lifted(Prompt(_session, "IAN-APPROVED-PYTHON", at: _now.AddMinutes(-61))));
        Assert.True(Lifted(Prompt(_session, "IAN-APPROVED-PYTHON")));   // control
    }

    [Fact]
    public void AnotherSessionsTypedLineDoesNotLiftThisOne()
    {
        var other = "zz-pylift-other-" + Guid.NewGuid().ToString("N");
        var path = Prompt(other, "IAN-APPROVED-PYTHON");
        ApprovalStore.Ingest(other, path, _now, Path.Combine(_root, "cache2"), _db);
        Assert.False(Lifted(Prompt(_session, "carry on")));
        Assert.True(Lifted(Prompt(_session, "IAN-APPROVED-PYTHON")));   // control
    }

    [Fact]
    public void ADatabaseFailureDoesNotLift()
    {
        var path = Prompt(_session, "IAN-APPROVED-PYTHON");
        var broken = BrainDb.OpenRolledBack();
        broken.Dispose();                                            // every read on it throws
        Exception? logged = null;
        Assert.False(DrafterPythonGuard.Approved(_session, _now, broken, path, Path.Combine(_root, "cache"), e => logged = e));
        Assert.NotNull(logged);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }
}
