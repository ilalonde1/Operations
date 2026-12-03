using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Board row 1793: a fleet job's script is kept in its module (NetopsScratchGuard). Decide: the forms seen in real
/// transcripts (a scratchpad path written out, one held in a variable the same command sets, $env:TEMP, a temp folder,
/// --direct) are found, each with the path it judged; near-misses (a kept tools/NetworkOpsMaint script whose --out is the
/// scratchpad, other netops verbs, a mention, a variable set in an earlier call) pass. The guard REFUSES (the 2 Dec replay
/// judged 0 of its findings wrong); <see cref="TheGuardRefuses"/> holds that, and kor enforce's deny in NetopsScratchEnforceTests.
/// DOES NOT COVER: a variable assigned in an earlier tool call. Same-class miss: `pwsh -File` of a scratchpad script on
/// the dev PC - see <see cref="AScratchpadScriptRunOnTheDevPcPassesKnownMiss"/>.
/// </summary>
public sealed class NetopsScratchGuardTests
{
    private const string Pad = "C:/Users/ilalonde/AppData/Local/Temp/claude/5102428d3890278f/2255a788-e5fc-4909-be60-6f64860f0fa5/scratchpad";

    [Theory]
    // real: session 2255a788 L1643, 12 Nov (Bash; the path set in the same command, netops by its full path)
    [InlineData("Bash", "S=\"" + Pad + "/p.ps1\"; printf '%s\\n' 'hostname' > \"$S\"; C:/KOR-Operations/cli/netops.exe run --script \"$S\" --hosts KOR-210 --timeout 60", "scratchpad")]
    // real shape: session 17bc90f5 (a scratchpad path written out)
    [InlineData("Bash", "netops run --script \"C:/Users/ilalonde/AppData/Local/Temp/claude/5102428d3890278f/17bc90f5-eff2-4702-8ba3-085ff6ce2db8/scratchpad/safe210.ps1\" --hosts KOR-210", "scratchpad")]
    // real: session a9b98b04 L622, 12 Nov (--direct, a temp folder that is not the scratchpad)
    [InlineData("Bash", "timeout 200 netops run --direct --script \"C:/Users/ilalonde/AppData/Local/Temp/jmfix11/check-210.ps1\" --hosts KOR-210 2>&1 | cut -c1-250", "temp")]
    // real shape: kor-claude's temp in 8.3 form, PowerShell variable set in the same command
    [InlineData("PowerShell", "$s = 'C:\\Users\\KOR-CL~1\\AppData\\Local\\Temp\\claude\\abc\\def\\scratchpad'; netops run --script \"$s\\k207-verify.ps1\" --hosts KOR-207 --purpose 'read'", "scratchpad")]
    [InlineData("PowerShell", "netops run --script $env:TEMP\\stage-read.ps1 --hosts KOR-APP01", "temp")]
    [InlineData("PowerShell", "& netops run --script=\"" + Pad + "/x.ps1\" --hosts KOR-319", "scratchpad")]
    [InlineData("Bash", "bash -c 'netops run --script " + Pad + "/x.ps1 --hosts KOR-319'", "scratchpad")]
    // replay misses, 2 Dec: real session 4a6d43c2 L2741 (netops held in a variable), 3e2826cb L460 (output assigned),
    // 86f7e6a6 L16377 ('..' inside the scratchpad)
    [InlineData("PowerShell", "$netops='C:\\VIsual Studio Projects\\Operations\\Kor.Operations.NetworkOps.Cli\\bin\\Release\\net8.0-windows\\netops.exe'; $d='" + Pad + "\\rollout'\n& $netops run --hosts all --script \"$d\\probe-newerforma.ps1\" --timeout 180 --out \"$d\\probe\"", "scratchpad")]
    [InlineData("PowerShell", "$f=\"" + Pad + "\\copy205-status.ps1\"; $o = netops run --script $f --hosts KOR-205 --timeout 90 2>&1 | Out-String -Width 400", "scratchpad")]
    [InlineData("Bash", "S=\"" + Pad + "/upd/wol\" && mkdir -p \"$S\" && Kor.Operations.NetworkOps.Cli/bin/Debug/net8.0-windows/netops.exe run --script \"$S/../wol.ps1\" --hosts all --out \"$S\"", "scratchpad")]
    public void AScriptThatIsNotKeptIsFound(string tool, string command, string where)
    {
        var f = NetopsScratchGuard.Decide(tool, command);
        Assert.NotNull(f);
        Assert.Equal(where, f!.Where);
    }

    [Theory]
    // real: session 97167662 L294, 5 Nov (kept script; only its --out is the scratchpad)
    [InlineData("PowerShell", "$o = '" + Pad + "\\netops-319'; netops run --script 'C:\\VIsual Studio Projects\\Operations\\tools\\NetworkOpsMaint\\revit-cache-state.ps1' --hosts KOR-319 --timeout 60 --purpose \"Read-only\" --out $o")]
    [InlineData("Bash", "netops run --script tools/NetworkOpsMaint/revit-cache-state.ps1 --hosts KOR-319")]
    [InlineData("Bash", "netops check --hosts KOR-210")]
    [InlineData("Bash", "netops knowledge --search \"KOR Tools\"")]
    [InlineData("Bash", "git commit -m \"netops run --script " + Pad + "/x.ps1 was a scratch run\"")]
    [InlineData("Bash", "echo 'netops run --script " + Pad + "/x.ps1'")]
    [InlineData("Bash", "grep -n 'netops run --script' notes.txt")]
    // a variable set in an EARLIER call cannot be judged: it passes (DOES NOT COVER)
    [InlineData("Bash", "netops run --script \"$S/probe-210.ps1\" --hosts KOR-210")]
    // a '..' that climbs OUT of the scratchpad into a kept folder is not the scratchpad
    [InlineData("Bash", "netops run --script \"" + Pad + "/../../../../../../../../VIsual Studio Projects/Operations/tools/NetworkOpsMaint/x.ps1\" --hosts KOR-210")]
    public void NearMissesPass(string tool, string command) => Assert.Null(NetopsScratchGuard.Decide(tool, command));

    [Fact]
    public void TheHooksScratchpadDirIsUsed()
    {
        // a scratchpad_dir outside the temp folder (the hook names it) is still the scratchpad
        var f = NetopsScratchGuard.Decide("Bash", "netops run --script D:/pads/s1/probe.ps1 --hosts KOR-210", null, "D:/pads/s1");
        Assert.Equal("scratchpad", f?.Where);
        Assert.Null(NetopsScratchGuard.Decide("Bash", "netops run --script D:/pads/s1/probe.ps1 --hosts KOR-210"));   // control
    }

    [Fact]
    public void ANetopsCallInsideAScriptTheCommandRunsIsFound()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "netops-script-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "go.ps1"), "netops run --script '" + Pad + "/x.ps1' --hosts KOR-210\n");
            Assert.Equal("scratchpad", NetopsScratchGuard.Decide("PowerShell", "& ./go.ps1", dir)?.Where);
            File.WriteAllText(Path.Combine(dir, "go.ps1"), "netops check --hosts KOR-210\n");
            Assert.Null(NetopsScratchGuard.Decide("PowerShell", "& ./go.ps1", dir));   // control: the same run, no scratch script
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void AScratchpadScriptRunOnTheDevPcPassesKnownMiss()
    {
        // DOES NOT COVER, said in NetopsScratchGuard's summary: no netops in the call, so the guard cannot see the job
        Assert.Null(NetopsScratchGuard.Decide("Bash", "pwsh -NoProfile -File \"" + Pad + "/check-kor-tools.ps1\""));
    }

    [Fact]
    public void TheGuardRefuses() => Assert.True(NetopsScratchGuard.Refuses);

    [Fact]
    public void TheAnswerNamesTheFix()
    {
        var says = NetopsScratchGuard.Says(new NetopsScratchGuard.Finding(Pad + "/x.ps1", "scratchpad", "`netops run`"));
        Assert.Contains("kor jobs list", says);
        Assert.Contains("NetworkOpsMaint", says);
        Assert.Contains("kor jobs add", says);
        Assert.Contains(Pad + "/x.ps1", says);
    }
}

/// <summary>Row 1793: kor enforce's own answer for a scratchpad netops run - the deny JSON naming the fix and ONE
/// oversight.GuardRefusal row, on uncommittable BrainDbs (the DrafterPythonGuardTests pattern); a kept script is allowed
/// and writes no row.</summary>
[Collection(LiveDb.Name)]
public sealed class NetopsScratchEnforceTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "netops-enforce-" + Guid.NewGuid().ToString("N"));
    private readonly string _session = "zz-netops-" + Guid.NewGuid().ToString("N");

    public NetopsScratchEnforceTests() => Directory.CreateDirectory(_root);

    private string Enforce(string command, BrainDb db, BrainDb board)
    {
        var stdin = System.Text.Json.JsonSerializer.Serialize(new { session_id = _session, cwd = _root, hook_event_name = "PreToolUse",
            tool_name = "Bash", tool_input = new { command } , scratchpad_dir = _root + "/pad" });
        var o = new StringWriter();
        Assert.Equal(0, Kor.Operations.Framework.Cli.Program.Run(["enforce", "--module", "zz-test-netops", "--hook", "--cache-dir", _root, "--prompts-dir", _root],
            () => stdin, o, new StringWriter(), Path.Combine(_root, "hook.log"), db, board));
        return o.ToString();
    }

    [Fact]
    public void AScratchpadRunIsDeniedWithTheFixAndOneRow()
    {
        using var db = BrainDb.OpenRolledBack();
        using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        int Rows()
        {
            using var c = board.Command("SELECT COUNT(*) FROM oversight.GuardRefusal WHERE Guard = @g AND [Session] = @s");
            c.Parameters.AddWithValue("@g", NetopsScratchGuard.GuardName);
            c.Parameters.AddWithValue("@s", _session);
            return Convert.ToInt32(c.ExecuteScalar());
        }
        var denied = Enforce($"netops run --script \"{_root}/pad/probe.ps1\" --hosts KOR-210", db, board);
        using (var j = System.Text.Json.JsonDocument.Parse(denied))
        {
            var h = j.RootElement.GetProperty("hookSpecificOutput");
            Assert.Equal("deny", h.GetProperty("permissionDecision").GetString());
            Assert.Contains("kor jobs list", h.GetProperty("permissionDecisionReason").GetString());
        }
        Assert.Equal(1, Rows());
        var kept = Enforce("netops run --script tools/NetworkOpsMaint/revit-cache-state.ps1 --hosts KOR-319", db, board);
        Assert.DoesNotContain("kor jobs list", kept);
        Assert.Equal(1, Rows());
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
