using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// The commit scope guard's ORIGIN incidents end to end (lesson #154579: a port must still refuse the incident its rule exists
/// for), each through the hook verb that now carries it (<c>kor enforce --hook</c>, the live KorStandards inside a rolled-back
/// transaction): mistake 4 (27 Oct, b09e61c: a bare `git commit` swept another session's staged move) and mistake 143 (9 Nov,
/// KOR.Drafter cc61417: `git add` of 2 files then a plain `git commit` carried 92 files another lead had staged). Each is DENIED
/// and logged as ONE oversight.GuardRefusal row, Guard 'commit_scope'; its by-path twin passes and logs nothing. Also: the
/// 14 Dec helper case through the hook (agent_id in the payload), --no-log, no hook_event_name = no row (guard_log's rule), and
/// the first-edit warning arriving as additionalContext on a Write.
/// DOES NOT COVER: the rules one by one (CommitScopeGuardTests); the installed kor.exe under the real settings (the coordinator's install).
/// </summary>
[Collection(LiveDb.Name)]
public sealed class CommitScopeHookTests : IDisposable
{
    private const string Session = "zz-test-commit-scope";
    private readonly CommitScopeGuardTests _fx = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("commit-scope-hook-").FullName.Replace('\\', '/');

    public void Dispose()
    {
        _fx.Dispose();
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static string Payload(string tool, object input, string cwd, string transcript, string? agent = null, bool live = true) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["hook_event_name"] = live ? "PreToolUse" : null, ["session_id"] = Session, ["cwd"] = cwd, ["transcript_path"] = transcript,
            ["agent_id"] = agent, ["tool_use_id"] = "now", ["tool_name"] = tool, ["tool_input"] = input,
        });

    private (string Output, int Logged) Run(string payload, params string[] extra)
    {
        var log = Path.Combine(_dir, $"hook-{Guid.NewGuid():N}.log");
        using var db = BrainDb.OpenRolledBack();
        using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var output = new StringWriter();
        var args = new[] { "enforce", "--module", "Framework", "--hook", "--dirty-state-dir", $"{_dir}/state" }.Concat(extra).ToArray();
        Assert.Equal(0, Program.Run(args, () => payload, output, new StringWriter(), log, db, board));
        using var c = board.Command($"SELECT COUNT(*) FROM oversight.GuardRefusal WHERE Guard = N'commit_scope' AND [Session] = N'{Session}'");
        return (output.ToString(), Convert.ToInt32(c.ExecuteScalar()));
    }

    private static string Reason(string output)
    {
        using var j = JsonDocument.Parse(output);
        Assert.Equal("deny", j.RootElement.GetProperty("hookSpecificOutput").GetProperty("permissionDecision").GetString());
        return j.RootElement.GetProperty("hookSpecificOutput").GetProperty("permissionDecisionReason").GetString()!;
    }

    private string Main(string name, IEnumerable<(string, object)> calls) => CommitScopeGuardTests.WriteCalls($"{_dir}/projects/p/{name}.jsonl", calls);

    [Fact]
    public void Mistake143_92StagedByAnotherLead_IsDeniedAndLogged_ByPathPasses()
    {
        var r = _fx.FreshRepo();
        Directory.CreateDirectory($"{r}/engine");
        for (var i = 0; i < 92; i++) File.WriteAllText($"{r}/engine/moved_{i}.cs", "x\n");
        CommitScopeGuardTests.Sh(r, "add", "engine");
        CommitScopeGuardTests.MineChanged(r);
        var tr = Main("m143", new (string, object)[] { ("Write", new { file_path = $"{r}/mine/a.py" }), ("Edit", new { file_path = $"{r}/mine/b.py" }) });
        var (output, logged) = Run(Payload("Bash", new { command = "git add mine/a.py mine/b.py && git commit -m \"gravity check\"" }, r, tr));
        Assert.Contains("92 of 92 carried path(s)", Reason(output));
        Assert.Equal(1, logged);
        (output, logged) = Run(Payload("Bash", new { command = "git commit -m \"gravity check\" -- mine/a.py mine/b.py" }, r, tr));
        Assert.False(output.Contains("\"deny\""), output);
        Assert.Equal(0, logged);
    }

    [Fact]
    public void Mistake4_AnotherSessionsStagedMove_IsDeniedAndLogged_ThroughPowerShellToo()
    {
        var r = _fx.FreshRepo();
        CommitScopeGuardTests.Sh(r, "mv", "theirs/old_place.txt", "theirs/new_place.txt");
        CommitScopeGuardTests.MineChanged(r);
        CommitScopeGuardTests.Sh(r, "add", "mine/a.py");
        var tr = Main("m4", new (string, object)[] { ("Write", new { file_path = $"{r}/mine/a.py" }) });
        var (output, logged) = Run(Payload("Bash", new { command = "git commit -m \"my work\"" }, r, tr));
        Assert.Contains("theirs/new_place.txt", Reason(output));
        Assert.Equal(1, logged);
        (output, logged) = Run(Payload("PowerShell", new { command = $"Set-Location '{r}'; git commit -m 'my work'" }, _dir, tr));
        Assert.Contains("theirs/new_place.txt", Reason(output));
        Assert.Equal(1, logged);
        // --no-log, and a payload without hook_event_name (a fixture): the same refusal, no row
        (output, logged) = Run(Payload("Bash", new { command = "git commit -m \"my work\"" }, r, tr), "--no-log");
        Assert.Contains("theirs/new_place.txt", Reason(output));
        Assert.Equal(0, logged);
        (output, logged) = Run(Payload("Bash", new { command = "git commit -m \"my work\"" }, r, tr, live: false));
        Assert.Contains("theirs/new_place.txt", Reason(output));
        Assert.Equal(0, logged);
    }

    [Fact]
    public void Dec14_AHelperCommittingItsOwnFilesPassesTheHook_AMissingOwnTranscriptIsDenied()
    {
        var r = _fx.FreshRepo();
        CommitScopeGuardTests.MineChanged(r);
        CommitScopeGuardTests.Sh(r, "add", "mine");
        var main = Main(Session, new (string, object)[] { ("Agent", new { prompt = "port it" }) });
        CommitScopeGuardTests.WriteCalls($"{_dir}/projects/p/{Session}/subagents/agent-af0aa25b.jsonl",
            new (string, object)[] { ("Write", new { file_path = $"{r}/mine/a.py" }), ("Write", new { file_path = $"{r}/mine/b.py" }) }, sidechain: true);
        var (output, logged) = Run(Payload("Bash", new { command = $"cd \"{r}\" && git commit -q -F msg.txt -- mine/a.py mine/b.py" }, r, main, agent: "af0aa25b"));
        Assert.False(output.Contains("\"deny\""), output);
        Assert.Equal(0, logged);
        (output, logged) = Run(Payload("Bash", new { command = $"cd \"{r}\" && git commit -q -F msg.txt -- mine/a.py mine/b.py" }, r, main, agent: "gone"));
        Assert.Contains("own transcript could not be read", Reason(output));
        Assert.Equal(1, logged);
    }

    [Fact]
    public void TheFirstEditWarningArrivesAsContextOnAWrite_NeverADenial()
    {
        var r = _fx.FreshRepo();
        File.WriteAllText($"{r}/shared/notes.md", "another session's change\n");
        var tr = Main("edit", Array.Empty<(string, object)>());
        var (output, logged) = Run(Payload("Write", new { file_path = $"{r}/mine/a.py", content = "x" }, r, tr));
        using (var j = JsonDocument.Parse(output))
        {
            var hso = j.RootElement.GetProperty("hookSpecificOutput");
            Assert.False(hso.TryGetProperty("permissionDecision", out _));
            Assert.Contains("DIRTY CHECKOUT WARNING", hso.GetProperty("additionalContext").GetString());
            Assert.Contains("shared/notes.md (owner unknown)", hso.GetProperty("additionalContext").GetString());
        }
        Assert.Equal(0, logged);
        (output, _) = Run(Payload("Edit", new { file_path = $"{r}/mine/b.py", old_string = "v1", new_string = "v2" }, r, tr));
        Assert.DoesNotContain("DIRTY CHECKOUT WARNING", output);
    }
}
