using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): <see cref="RunSampleGuard"/>, the C# port of claude_run_sample_guard.py's SAMPLE-FIRST STOP rule.
/// COVERS: the Python test's file cases for the kept rule (claude_run_sample_guard_test.py lines 45-58 and 66: an Edit,
/// MultiEdit and Write inside, across and outside the markers of planted KOR.Drafter/tools files; a marker added or removed);
/// the ORIGIN test both ways through <c>kor enforce --hook</c> on the live KorStandards inside rolled-back transactions (an Edit
/// removing a line inside the block is denied and logged as ONE 'run-sample' row; with Ian's typed IAN-APPROVED-SKIP-SAMPLE
/// 31218 in the session within 12 hours it is allowed and logs nothing; 13 hours old, another session's, or an invalid session
/// does not lift); --no-log and a payload without hook_event_name write no row; each of the 10 refusals judged wrong
/// (oversight.GuardRefusal 15322, 16309, 16444, 16445, 16462, 16481, 16482, 16484, 16494, 16672, their stored Matched text) is
/// allowed; the cut rules are allowed (a transcript write, the guard's own file, a settings line dropped); NotebookEdit as the
/// Python judged it; the stated gap (a one-line stream-editor delete of the marker range) is ALLOWED.
/// DOES NOT COVER: the real KOR.Drafter files (fixtures only); ApprovalStore's typed/queued provenance and ingestion
/// (ApprovalStoreTests); the installed kor.exe under the real settings (the coordinator's install).
/// Same-class fault it would miss: a marker text changed in KOR.Drafter without this guard's constants following it.
/// </summary>
[Collection(LiveDb.Name)]
public sealed class RunSampleGuardTests : IDisposable
{
    private const string Session = "zz-test-run-sample";
    private const string Tok = "IAN-APPROVED-" + "SKIP-SAMPLE";
    private const string Src = "import os\nKEEP = 1\n# >>> SAMPLE-FIRST STOP (row 2014) >>>\nSKIP_HOURS = 6\ndef stop(): raise SystemExit('no')\n" +
                               "# <<< SAMPLE-FIRST STOP <<<\ndef other(): return 2\n# >>> SAMPLE-FIRST STOP (row 2014): call >>>\n    stop()\n# <<< SAMPLE-FIRST STOP <<<\nTAIL = 3\n";
    private readonly string _t = Directory.CreateTempSubdirectory("runsample-").FullName.Replace('\\', '/');
    private readonly string _vd, _vt;

    public RunSampleGuardTests()
    {
        Directory.CreateDirectory($"{_t}/KOR.Drafter/tools");
        Directory.CreateDirectory($"{_t}/projects");
        _vd = $"{_t}/KOR.Drafter/tools/virtual_drafter.py";
        _vt = $"{_t}/KOR.Drafter/tools/virtual_drafter_build_gate_test.py";
        File.WriteAllText(_vd, Src);
        File.WriteAllText(_vt, "x = 1\n# >>> SAMPLE-FIRST STOP TEST (row 2014) >>>\ncheck('red')\n# <<< SAMPLE-FIRST STOP TEST <<<\nprint('end')\n");
    }

    public void Dispose()
    {
        try { Directory.Delete(_t, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static JsonElement J(object o) => JsonSerializer.SerializeToElement(o);
    private static string? Decide(string tool, object input) => RunSampleGuard.Decide(tool, J(input));
    private string? Edit(string path, string old, string neu, bool all = false) =>
        Decide("Edit", new { file_path = path, old_string = old, new_string = neu, replace_all = all });
    private string? Write(string path, string content) => Decide("Write", new { file_path = path, content });

    // ---- the Python's file cases for the kept rule (claude_run_sample_guard_test.py:45-58, 66) ----------------------------

    [Fact]
    public void PythonFileCases_SameDecisions()
    {
        Assert.NotNull(Edit(_vd, "SKIP_HOURS = 6", "SKIP_HOURS = 600"));                                  // inside the stop block
        Assert.NotNull(Edit(_vd, "    stop()\n", "    pass\n"));                                         // the call block
        Assert.NotNull(Edit(_vd, "KEEP = 1\n# >>> SAMPLE", "KEEP = 2\n# >>> SAMPLE"));                   // spanning into it
        Assert.NotNull(Edit(_vd, "# <<< SAMPLE-FIRST STOP <<<\nTAIL", "TAIL"));                          // an end marker removed
        Assert.NotNull(Edit(_vd, "TAIL = 3", "# <<< SAMPLE-FIRST STOP <<<\nTAIL = 3"));                  // a marker added elsewhere
        Assert.Null(Edit(_vd, "def other(): return 2", "def other(): return 4"));                        // outside: other lanes' work
        Assert.NotNull(Edit(_vd.Replace('/', '\\'), "SKIP_HOURS = 6\r\n", "SKIP_HOURS = 1\r\n"));       // Windows path, CRLF
        Assert.NotNull(Edit(_vt, "check('red')", "pass"));                                               // the test block
        Assert.Null(Edit(_vt, "x = 1", "x = 2"));                                                        // the test file outside
        Assert.NotNull(Decide("MultiEdit", new { file_path = _vd, edits = new[] {
            new { old_string = "TAIL = 3", new_string = "TAIL = 4" }, new { old_string = "SKIP_HOURS = 6", new_string = "SKIP_HOURS = 9" } } }));
        Assert.Null(Write(_vd, Src.Replace("TAIL = 3", "TAIL = 5")));                                    // Write outside the blocks
        Assert.NotNull(Write(_vd, Src.Replace("raise SystemExit('no')", "return")));                     // Write changing a block
        Assert.NotNull(Write(_vd, "import os\n"));                                                       // Write dropping a block
        Assert.Null(Write($"{_t}/KOR.Drafter/tools/x.md", Tok));                                         // an unrelated file
    }

    /// <summary>The C# files that hold the stop (the Drafter, 28 Dec): PreRevitGates.cs and RunFrame.cs, 3 blocks each, and their
    /// two test files. Every block is protected, not the first alone; the text between them is not. DOES NOT COVER: the real
    /// files (fixtures only); a file with no markers yet, which protects nothing (as for the .py).</summary>
    [Theory]
    [InlineData("src/KOR.Drafter.Pipeline/Orchestrator/PreRevitGates.cs", "")]
    [InlineData("src/KOR.Drafter.Pipeline/Orchestrator/RunFrame.cs", "")]
    [InlineData("src/KOR.Drafter.Pipeline.Tests/PreRevitGatesTests.cs", " TEST")]
    [InlineData("src/KOR.Drafter.Pipeline.Tests/RunFrameTests.cs", " TEST")]
    public void TheCSharpStop_ThreeBlocksAreAllProtected_AndAMarkerRemovedIsRefused(string file, string test)
    {
        var path = $"{_t}/KOR.Drafter/{file}";
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string Block(int n) => $"    // >>> SAMPLE-FIRST STOP{test} (row 2014) >>>\r\n    Stop({n});\r\n    // <<< SAMPLE-FIRST STOP{test} <<<\r\n";
        var src = "class A {\r\n" + Block(1) + "    int between = 1;\r\n" + Block(2) + "    int more = 1;\r\n" + Block(3) + "}\r\n";
        File.WriteAllText(path, src);
        foreach (var n in new[] { 1, 2, 3 })
        {
            Assert.NotNull(Edit(path, $"Stop({n});", $"// Stop({n});"));
            Assert.NotNull(Write(path, src.Replace($"Stop({n});", "")));
        }
        Assert.NotNull(Edit(path, $"    // <<< SAMPLE-FIRST STOP{test} <<<\r\n    int between = 1;", "    int between = 1;"));   // an end marker removed
        Assert.NotNull(Edit(path, $"    // >>> SAMPLE-FIRST STOP{test} (row 2014) >>>\r\n", ""));                               // a begin marker removed
        Assert.NotNull(Edit(path.Replace('/', '\\'), "Stop(2);", "Stop(9);"));
        Assert.Null(Edit(path, "int between = 1;", "int between = 2;"));       // outside the blocks: other lanes' work
        Assert.Null(Write(path, src.Replace("int more = 1;", "int more = 2;")));
        File.WriteAllText(path, "class A { void Stop() { } }\n");              // no markers yet: no new rule
        Assert.Null(Edit(path, "void Stop() { }", "void Stop() { return; }"));
    }

    [Fact]
    public void ReplaceAll_ReachesAnOccurrenceInsideTheBlock_AndAMissingFilePasses()
    {
        File.WriteAllText(_vd, "A = 1\n# >>> SAMPLE-FIRST STOP >>>\nA = 1\n# <<< SAMPLE-FIRST STOP <<<\n");
        Assert.Null(Edit(_vd, "A = 1", "A = 2"));             // the first occurrence is outside
        Assert.NotNull(Edit(_vd, "A = 1", "A = 2", all: true));
        File.Delete(_vt);
        Assert.Null(Edit(_vt, "check('red')", "pass"));
        Assert.Equal("Edit would change the SAMPLE-FIRST STOP block of " + _vd.ToLowerInvariant() + " (between its markers)",
            Edit(_vd, "A = 1", "A = 2", all: true));
    }

    [Fact]
    public void MultiEdit_IsJudgedInOrder_AMalformedEntryAfterABlockEditStillRefuses()
    {
        var touching = new { old_string = "SKIP_HOURS = 6", new_string = "SKIP_HOURS = 9" };
        Assert.NotNull(Decide("MultiEdit", new { file_path = _vd, edits = new object[] { touching, 42 } }));
        Assert.Null(Decide("MultiEdit", new { file_path = _vd, edits = new object[] { 42, touching } }));   // the Python faulted first: allow
    }

    [Fact]
    public void NotebookEdit_IsJudgedAsThePythonJudgedIt_NewSourceIsNotRead()
    {
        Assert.Null(Decide("NotebookEdit", new { notebook_path = _vd, new_source = "# <<< SAMPLE-FIRST STOP <<<", cell_id = "c1" }));
    }

    // ---- the cut rules, the shell half and the stated gap ------------------------------------------------------------------

    [Fact]
    public void CutRules_AreAllowed()
    {
        Assert.Null(Write($"{_t}/.claude/projects/C--x/abc.jsonl", "{}"));                               // a transcript write
        Assert.Null(Edit($"{_t}/Operations/tools/claude_run_sample_guard.py", "a", "b"));                // the guard's own file
        Assert.Null(Write($"{_t}/Operations/tools/claude_run_sample_guard_test.py", ""));
        Assert.Null(Edit($"{_t}/repo/.claude/settings.json", "{\"command\": \"python -I tools/claude_run_sample_guard.py\"}, ", ""));
        foreach (var cmd in new[] { "export KOR_SKIP_SAMPLE=1", $"echo '{Tok} 31218' > approval.txt" })
            Assert.Null(Decide("Bash", new { command = cmd }));
    }

    [Fact]
    public void ShellStreamDeleteOfTheMarkerRange_IsAllowed_TheStatedGap()
    {
        // DOCUMENTS THE GAP (cut on Ian's keep-or-cut yes 14 Dec): a session could remove the stop from a shell.
        var cmd = "se" + "d -i '/>>> SAMPLE-FIRST STOP/,/<<< SAMPLE-FIRST STOP <<</d' " + "tools/" + "virtual_drafter.py";
        Assert.Null(Decide("Bash", new { command = cmd }));
        Assert.Null(Decide("PowerShell", new { command = cmd }));
        var (output, logged) = Run(Payload("Bash", new { command = cmd }), "--only", "run-sample");
        Assert.Equal("", output);
        Assert.Equal(0, logged);
    }

    /// <summary>The 10 refusals judged wrong (oversight.GuardRefusal, Guard 'run-sample', Judgement 'wrong'), their stored
    /// Matched text (clipped at 400 by the log): each is now allowed by this guard alone (Decide, and the hook with --only
    /// run-sample). It does not prove the whole kor enforce allows them: another guard or check may still refuse one.</summary>
    public static TheoryData<int, string> Wrongs() => new()
    {
        { 15322, """cd "C:/VIsual Studio Projects"; grep -l "claude_run_sample_guard" */.claude/settings.json 2>/dev/null; grep -h -o '"[^"]*claude_run_sample_guard[^"]*"' */.claude/settings.json 2>/dev/null | sort | uniq -c; git -C Operations rev-parse --abbrev-ref HEAD; git -C Operations log --oneline -1 | cut -c1-70; git -C Operations status --short | head -3; git -C Operations diff --quiet HEAD -- tools/claude_ru""" },
        { 16309, """cd "C:/VIsual Studio Projects/KOR.Drafter-bridge-gate/tools"; S=/c/Users/ilalonde/AppData/Local/Temp/claude/5102428d3890278f/cf7053fc-5792-4920-8c36-83206c0db602/scratchpad; cp virtual_drafter.py $S/vd-before-move.py; sed -i '551,600d' virtual_drafter.py; r=$(grep -n "^# <<< RUN-GATE <<<" virtual_drafter.py | cut -d: -f1); { printf '\n\n'; cat $S/bg-block.txt; } > $S/bg-insert.txt; sed -i "${r}r $""" },
        { 16444, """cd "/c/VIsual Studio Projects/KOR.Drafter-revit" && cp tools/virtual_drafter.py "$TEMP/vd-fixed.py" && git show HEAD:tools/virtual_drafter.py > tools/virtual_drafter.py && python -I tools/virtual_drafter_build_gate_test.py > "$TEMP/vdgate-old.txt" 2>&1; echo "exit $?"; cp "$TEMP/vd-fixed.py" tools/virtual_drafter.py; grep -E "seed gate|seed copy|CHECKS|BUILD GATE" "$TEMP/vdgate-old.txt" | cut -c1-""" },
        { 16445, """cd "/c/VIsual Studio Projects/KOR.Drafter-revit" && git stash push -- tools/virtual_drafter.py && python -I tools/virtual_drafter_build_gate_test.py > "$TEMP/vdgate-old.txt" 2>&1; echo "exit $?"; git stash pop; grep -E "seed gate|seed copy|CHECKS|BUILD GATE" "$TEMP/vdgate-old.txt" | cut -c1-220; git diff --stat""" },
        { 16462, "cd \"/c/VIsual Studio Projects/KOR.Drafter-drafted-set\"; grep -n \"SAMPLE-FIRST\\|" + Tok + "\" tools/virtual_drafter.py | head -8; echo \"$(date '+%F %T') C: STOP at DECISION. virtual_drafter check (offline) exit 1, preflight failed: schedule.csv missing\"" },
        { 16481, """cd "/c/VIsual Studio Projects/KOR.Drafter-drafted-set"; python tools/virtual_drafter_build_gate_test.py 2>&1 | grep -i 'focus\|CHECKS\|BUILD GATE\|FAIL' | cut -c1-250 | head -15; echo "EXIT=${PIPESTATUS[0]}"; git stash -q -- tools/virtual_drafter.py && python tools/virtual_drafter_build_gate_test.py 2>&1 | grep -c 'FAIL.*focus\|focus.*FAIL'; git stash pop -q && git diff --stat""" },
        { 16482, """cd "/c/VIsual Studio Projects/KOR.Drafter-drafted-set"; sed -i 's/"KOR-C1"/"KOR-C12x24"/g' tools/virtual_drafter_build_gate_test.py; grep -c 'KOR-C12x24' tools/virtual_drafter_build_gate_test.py""" },
        { 16484, """cd "/c/VIsual Studio Projects/KOR.Drafter-drafted-set"; git checkout -- tools/virtual_drafter_build_gate_test.py; echo "exit $?"; git status --short tools/virtual_drafter_build_gate_test.py | wc -l""" },
        { 16494, "K=\"C:/KOR-Operations/kor/kor.exe\"; F=\"C:/scratch/state-2205.md\"\n\"$K\" record --session b63b9de9-05c9-4e00-814f-f5f040d1e6fc --module KOR.Drafter --kind finding --name 30816-v1-packaged-run4-refused-5-dec --says \"refused: " + Tok + " is Ian's\"" },
        { 16672, """cd "/c/VIsual Studio Projects/KOR.Drafter" && sed -i '710s/args =\[/args = [/' tools/virtual_drafter.py && sed -n 710p tools/virtual_drafter.py | cut -c1-40""" },
    };

    [Theory]
    [MemberData(nameof(Wrongs))]
    public void EachRefusalJudgedWrong_IsNowAllowed(int id, string command)
    {
        Assert.True(id > 0);
        Assert.Null(Decide("Bash", new { command }));
        var (output, logged) = Run(Payload("Bash", new { command }), "--only", "run-sample");
        Assert.Equal("", output);
        Assert.Equal(0, logged);
    }

    // ---- the origin test, both ways, through kor enforce --hook --------------------------------------------------------------

    private string OriginEdit() => Payload("Edit", new { file_path = _vd, old_string = "SKIP_HOURS = 6\n", new_string = "" });

    private string Payload(string tool, object input, string session = Session, bool live = true) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["hook_event_name"] = live ? "PreToolUse" : null, ["session_id"] = session, ["cwd"] = _t, ["tool_name"] = tool, ["tool_input"] = input,
        });

    private (string Output, int Logged) Run(string payload, params string[] extra) => Run(payload, null, extra);

    private (string Output, int Logged) Run(string payload, Action<BrainDb>? seed, params string[] extra)
    {
        using var db = BrainDb.OpenRolledBack();
        using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        seed?.Invoke(db);
        var output = new StringWriter();
        var args = new[] { "enforce", "--module", "Framework", "--hook", "--projects-dir", $"{_t}/projects", "--cache-dir", $"{_t}/cache" }.Concat(extra).ToArray();
        Assert.Equal(0, Program.Run(args, () => payload, output, new StringWriter(), $"{_t}/hook.log", db, board));
        using var c = board.Command($"SELECT COUNT(*) FROM oversight.GuardRefusal WHERE Guard = N'run-sample' AND [Session] = N'{Session}'");
        return (output.ToString().Trim(), Convert.ToInt32(c.ExecuteScalar()));
    }

    private static Action<BrainDb> Typed(string text, TimeSpan ago, string session = Session) => d => BrainStore.Insert(new("Framework", "gate", null, null,
        "prompt " + session + ":" + Guid.NewGuid(), "ian-typed", JsonSerializer.Serialize(new { session, uuid = Guid.NewGuid(), line = 1,
            at = DateTimeOffset.UtcNow - ago, entrypoint = "cli", promptSource = "typed", text, transcript = "producer-on-another-machine.jsonl" }), "kor approval", session), d);

    private static string Reason(string output)
    {
        using var j = JsonDocument.Parse(output);
        Assert.Equal("deny", j.RootElement.GetProperty("hookSpecificOutput").GetProperty("permissionDecision").GetString());
        return j.RootElement.GetProperty("hookSpecificOutput").GetProperty("permissionDecisionReason").GetString()!;
    }

    [Fact]
    public void Origin_AnEditRemovingALineInsideTheStop_IsDeniedAndLoggedOnce()
    {
        var (output, logged) = Run(OriginEdit(), "--only", "run-sample");
        Assert.Contains("SAMPLE-FIRST STOP is Ian's", Reason(output));
        Assert.Contains(Tok, Reason(output));
        Assert.Equal(1, logged);
        (output, logged) = Run(OriginEdit());                       // the whole kor enforce, not only this guard
        Assert.Contains("SAMPLE-FIRST STOP is Ian's", Reason(output));
        Assert.Equal(1, logged);
    }

    [Fact]
    public void Origin_WithIansTypedLiftInTheSession_IsAllowedAndLogsNothing()
    {
        var (output, logged) = Run(OriginEdit(), Typed(Tok + " 31218", TimeSpan.FromHours(1)), "--only", "run-sample");
        Assert.Equal("", output);
        Assert.Equal(0, logged);
    }

    [Fact]
    public void NoLift_ThirteenHoursOld_AnotherSessions_OrAnInvalidSession()
    {
        var (output, _) = Run(OriginEdit(), Typed(Tok + " 31218", TimeSpan.FromHours(13)), "--only", "run-sample");
        Reason(output);
        (output, _) = Run(OriginEdit(), Typed(Tok + " 31218", TimeSpan.FromHours(1), "zz-test-run-sample-other"), "--only", "run-sample");
        Reason(output);
        (output, _) = Run(Payload("Edit", new { file_path = _vd, old_string = "SKIP_HOURS = 6\n", new_string = "" }, session: "bad session"), "--only", "run-sample");
        Reason(output);
        Assert.False(RunSampleGuard.Approved("unknown", DateTimeOffset.UtcNow));
    }

    [Fact]
    public void NoLog_AndNoHookEventName_WriteNoRow_TheRefusalStands()
    {
        var (output, logged) = Run(OriginEdit(), "--only", "run-sample", "--no-log");
        Reason(output);
        Assert.Equal(0, logged);
        (output, logged) = Run(Payload("Edit", new { file_path = _vd, old_string = "SKIP_HOURS = 6\n", new_string = "" }, live: false), "--only", "run-sample");
        Reason(output);
        Assert.Equal(0, logged);
    }

    [Fact]
    public void AnEditOutsideTheBlock_PassesTheHook()
    {
        var (output, logged) = Run(Payload("Edit", new { file_path = _vd, old_string = "TAIL = 3", new_string = "TAIL = 4" }), "--only", "run-sample");
        Assert.Equal("", output);
        Assert.Equal(0, logged);
    }
}
