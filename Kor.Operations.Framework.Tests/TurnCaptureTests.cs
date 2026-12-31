using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Board row 1393: pipeline runs are events, and a background run is one when its result ends a turn.
/// Pure tests read transcripts written here (the shapes are the real ones: origin.kind human / peer / task-notification,
/// isMeta Stop-hook feedback, tool_result with toolUseResult.backgroundTaskId); the Live tests run
/// the whole verb (kor capture-check, a real transcript file, the live KorStandards inside a rolled-back transaction).
/// Covers: the pipeline classifier (virtual_drafter verbs, *_check.py, outcomes, gate lines, "0 FAIL", grep / py_compile
/// not runs); a background launch is not an event at PostToolUse; turn boundaries (Stop-hook feedback continues the turn,
/// peers and notifications start one, batched notifications); a background run recorded once from its notification and output file;
/// a Stop is silent, whatever the turn held.
/// Does NOT cover: a SubagentStop (not wired).
/// </summary>
public class TurnCaptureTests
{
    // ---- transcript lines, in the real shapes ----------------------------------------------------------------------------
    internal static string At(int minutesAgo) => DateTimeOffset.UtcNow.AddMinutes(-minutesAgo).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

    internal static string User(string text, string? origin = "human", string entry = "cli", int minutesAgo = 1, bool meta = false, string? peer = null) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["type"] = "user", ["isSidechain"] = false, ["isMeta"] = meta ? true : null, ["timestamp"] = At(minutesAgo), ["entrypoint"] = entry,
            ["origin"] = origin is null ? null : new Dictionary<string, object?> { ["kind"] = origin, ["name"] = peer },
            ["message"] = new { role = "user", content = text },
        }.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value));

    internal static string Say(string text, int minutesAgo = 1) => JsonSerializer.Serialize(new
    {
        type = "assistant", isSidechain = false, timestamp = At(minutesAgo), entrypoint = "cli",
        message = new { role = "assistant", content = new object[] { new { type = "text", text } } },
    });

    internal static string Tool(string id, string command, bool background = false, string cwd = @"C:\x", string name = "Bash") => JsonSerializer.Serialize(new
    {
        type = "assistant", isSidechain = false, timestamp = At(1), entrypoint = "cli", cwd,
        message = new { role = "assistant", content = new object[] { new { type = "tool_use", id, name, input = new { command, run_in_background = background } } } },
    });

    internal static string Result(string id, string output, bool error = false, string? backgroundTask = null) => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["type"] = "user", ["isSidechain"] = false, ["timestamp"] = At(1),
        ["message"] = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = id, content = output, is_error = error } } },
        ["toolUseResult"] = backgroundTask is null ? null : new { stdout = "", backgroundTaskId = backgroundTask },
    }.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value));

    internal static string NoteBlock(string task, string toolUseId, int exit, string? outputFile = null) =>
        $"<task-notification>\n<task-id>{task}</task-id>\n<tool-use-id>{toolUseId}</tool-use-id>\n" +
        $"<output-file>{outputFile ?? @"C:\none\x.output"}</output-file>\n<status>{(exit == 0 ? "completed" : "failed")}</status>\n" +
        $"<summary>Background command \"run\" completed (exit code {exit})</summary>\n</task-notification>";

    internal static string Feedback() => User("Stop hook feedback:\nkor capture-check: ...", origin: null, meta: true);

    internal static string Write(params string[] lines)
    {
        var p = Path.Combine(Path.GetTempPath(), $"kor-1393-{Guid.NewGuid():N}.jsonl");
        File.WriteAllText(p, string.Join("\n", lines) + "\n");
        return p;
    }

    // ---- part 1: pipeline runs -----------------------------------------------------------------------------------------
    [Theory]
    [InlineData("cd \"/c/VIsual Studio Projects/KOR.Drafter\" && python -I tools/virtual_drafter.py run jobs/x/job.json --from read",
                "== read\n  PASS read gate: ok\n  FAIL plan text: 3 tags\nGATE FAILED: plan text", null, "virtual_drafter run jobs/x/job.json --from read", "fail")]
    [InlineData("python tools/virtual_drafter.py check-plot jobs/x/job.json", "  PASS cover: ok\n  PASS dims: ok", null, "virtual_drafter check-plot jobs/x/job.json", "pass")]
    [InlineData("python tools/virtual_drafter.py run jobs/x/job.json", "run refused before writing anything - 1 reason(s):\n  promoted", 1, "virtual_drafter run jobs/x/job.json", "refused")]
    [InlineData("python -I tools/plot_dim_text_check.py a.pdf", "DIMTEXT FAIL: 1 finding(s) over 702 dimension values", 1, "plot_dim_text_check.py a.pdf", "fail")]
    [InlineData("python tools/copies_check.py", "copies: 12 PASS, 0 FAIL", null, "copies_check.py", "pass")]
    public void APipelineRunIsAGateEventWithItsOutcomeAndGateLines(string command, string output, int? exit, string reference, string outcome)
    {
        var e = ToolClassifier.Classify(command, output, exit)!;
        Assert.Equal(("gate", reference, outcome), (e.Kind, e.Ref, e.Outcome));
        using var d = JsonDocument.Parse(e.Detail);
        Assert.True(d.RootElement.TryGetProperty("pipeline", out _));
        var gates = d.RootElement.GetProperty("gates").EnumerateArray().Select(g => g.GetString()!).ToList();
        if (outcome == "fail") Assert.Matches("FAIL", gates[0]);   // the failing lines come first
    }

    [Theory]
    [InlineData("grep -n \"virtual_drafter.py run\" docs/notes.md")]
    [InlineData("python -m py_compile tools/plan_text_check.py")]
    [InlineData("sed -n 1,20p tools/plan_text_check.py")]
    [InlineData("git commit -m \"python tools/virtual_drafter.py run is faster\"")]
    public void MentioningAPipelineIsNotRunningIt(string command) => Assert.Null(ToolClassifier.Classify(command, "  FAIL x: y", 1));

    // ---- kor-drafter, the C# of virtual_drafter (28 Dec) ----------------------------------------------------------------
    // lines of C:/kor-suite/chunk4/live-31218-cs-full.log (28 Dec 18:36): the PASS line holds a check's own "DIMTEXT FAIL"
    private const string KdPassLine = "  PASS no dimension text on other linework, and none run together, on the plan sheets: DIMTEXT FAIL: 2 finding(s) over 1215 dimension values; 2 stated in known_differences.dim_text_touching - plot-dim-text.txt\n";
    private const string KdStopped = "000-closedoc.json   ERROR closedoc REFUSED: '31218-01' has unsaved changes\n\n" +
        "  FAIL stage drafting stopped: STEP FAILED: docs-close-1 (exit 1) - see run.json\nRUN FAILED: 1 fault(s), all of them:\n  stage drafting stopped\nexit 1\n";

    /// <summary>COVERS: how a kor-drafter gate run is typed (bare, by path, .exe, quoted, behind env / NAME=value / timeout,
    /// dotnet run) and its outcome from its own lines. DOES NOT COVER: the .dll run by dotnet, a run inside a script.
    /// SAME-CLASS MISS: a finished run whose last line changes from "done: " reads 'unknown', not 'pass'.</summary>
    [Theory]
    [InlineData("kor-drafter run jobs/x/job.json --sample", "== read\n  PASS read gate: ok\ndone: run.json", null, "kor-drafter run jobs/x/job.json --sample", "pass")]
    [InlineData("cd /c/x && src/KOR.Drafter.Pipeline/bin/Release/net8.0/kor-drafter.exe run j.json", KdPassLine + "done: run.json", null, "kor-drafter run j.json", "pass")]
    [InlineData("KOR_REVIT_RUN_OK=31218-01 kor-drafter run j.json", KdPassLine + KdStopped, null, "kor-drafter run j.json", "fail")]
    [InlineData("env -u KOR_REVIT_RUN_OK timeout 560 bin/kor-drafter.exe run j.json --to etabs > a.log 2>&1", "", null, "kor-drafter run j.json --to etabs", "unknown")]
    [InlineData("& \"C:\\VIsual Studio Projects\\KOR.Drafter\\bin\\kor-drafter.exe\" check-plot j.json", "CHECK-PLOT 0 of 9 gate(s) failed []; 40 tiles in d", null, "kor-drafter check-plot j.json", "pass")]
    [InlineData("kor-drafter check-plot j.json", "  FAIL plan text: 3 tags\nCHECK-PLOT 1 of 9 gate(s) failed ['plan text']; 40 tiles in d", null, "kor-drafter check-plot j.json", "fail")]
    [InlineData("kor-drafter check j.json", "preflight: 0 missing field(s) []", null, "kor-drafter check j.json", "unknown")]
    [InlineData("kor-drafter promote j.json", "promote refused: x", 1, "kor-drafter promote j.json", "fail")]
    [InlineData("kor-drafter run j.json", "  PASS read gate: ok\nSAMPLE-FIRST STOP (row 2014, #132764): this full run may not enter Revit", null, "kor-drafter run j.json", "unknown")]   // stopped before its end: never a pass
    [InlineData("dotnet run --project src/KOR.Drafter.Pipeline/KOR.Drafter.Pipeline.csproj -c Release -- run j.json", "RUN FAILED: 1 fault(s), all of them:", null, "kor-drafter run j.json", "fail")]
    [InlineData("dotnet run -c Release --project \"C:/VIsual Studio Projects/KOR.Drafter/src/KOR.Drafter.Pipeline\" -- check-plot j.json", "", 1, "kor-drafter check-plot j.json", "fail")]
    public void AKorDrafterRunIsTheSameGateEvent(string command, string output, int? exit, string reference, string outcome)
    {
        var e = ToolClassifier.Classify(command, output, exit)!;
        Assert.Equal(("gate", reference, outcome), (e.Kind, e.Ref, e.Outcome));
        using var d = JsonDocument.Parse(e.Detail);
        Assert.Equal(string.Join(' ', reference.Split(' ').Take(2)), d.RootElement.GetProperty("pipeline").GetString());
        if (output.Contains("  FAIL ")) Assert.StartsWith("FAIL ", d.RootElement.GetProperty("gates")[0].GetString());   // not the PASS line that quotes a FAIL
    }

    /// <summary>A stop (STEP / GATE FAILED, preflight failed) is a fail with or without an exit code; a refusal is refused, as
    /// virtual_drafter's are. No ']' and no comment among these cases: kor_review's red measure does not read a theory that holds one.</summary>
    [Theory]
    [InlineData("kor-drafter run j.json", "  PASS read gate: ok\nSTEP FAILED: x (exit 1) - see run.json", null, "kor-drafter run j.json", "fail")]
    [InlineData("kor-drafter check-plot j.json", "  PASS cover: ok\nGATE FAILED: plan text", null, "kor-drafter check-plot j.json", "fail")]
    [InlineData("kor-drafter run j.json", "preflight failed - nothing run", null, "kor-drafter run j.json", "fail")]
    [InlineData("kor-drafter run j.json", "run refused before writing anything - 1 reason(s):\n  promoted", 1, "kor-drafter run j.json", "refused")]
    [InlineData("kor-drafter promote j.json", "promote refused before writing anything - 1 reason(s):\n  x", null, "kor-drafter promote j.json", "refused")]
    [InlineData("kor-drafter check-plot", "check-plot REFUSED: it needs a job.json", 2, "kor-drafter check-plot", "refused")]
    [InlineData("kor-drafter run j.json", "RUN REFUSED: the etabs stage is not given to the frame", 1, "kor-drafter run j.json", "refused")]
    public void AKorDrafterStopIsAFailAndARefusalIsRefused(string command, string output, int? exit, string reference, string outcome)
    {
        var e = ToolClassifier.Classify(command, output, exit)!;
        Assert.Equal(("gate", reference, outcome), (e.Kind, e.Ref, e.Outcome));
    }

    [Theory]
    [InlineData("kor-drafter release j.json")]
    [InlineData("kor-drafter revise j.json")]
    [InlineData("kor-drafter place j.json KOR-D-1 --sheet S1")]
    [InlineData("kor-drafter verify x")]
    [InlineData("kor-drafter covers x")]
    [InlineData("kor-drafter drafted-set x")]
    [InlineData("kor-drafter requests-check x")]
    [InlineData("grep -n \"kor-drafter run\" docs/notes.md")]
    [InlineData("git commit -m \"x; kor-drafter run is faster\"")]
    [InlineData("dotnet run --project src/KOR.Drafter.Pipeline.Tests -- run j.json")]
    [InlineData("dotnet run --project src/KOR.Drafter.Pipeline -- release j.json")]
    public void AnotherKorDrafterVerbOrAMentionIsNoGateRun(string command) => Assert.Null(ToolClassifier.Classify(command, "  FAIL x: y", 1));

    [Fact]
    public void AKorDrafterRunIsCitedToItsProjectOrProgram_ABareNameToNothing()
    {
        var root = Directory.CreateTempSubdirectory("kd-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "KOR.Drafter.Pipeline.csproj"), "<Project/>");
            string? Cited(string cmd) => SourceResolver.Resolve(cmd, "bash", root, ToolClassifier.Classify(cmd, "", null)!, SourceResolver.Probe.Real).Path;
            Assert.Equal(Path.Combine(root, "KOR.Drafter.Pipeline.csproj"), Cited("dotnet run --project ./KOR.Drafter.Pipeline.csproj -- run j.json"));
            Assert.Null(Cited("kor-drafter run j.json"));
            var exe = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "bin")).FullName, "kor-drafter.exe");
            File.WriteAllText(exe, "");
            Assert.Equal(exe, Cited("bin/kor-drafter.exe run j.json"));
            Assert.Equal(exe, Cited($"\"{exe.Replace('\\', '/')}\" run j.json"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void ABackgroundLaunchIsNotAnEventAtPostToolUse()
    {
        var launch = ClaudeCapture.Parse(JsonSerializer.Serialize(new
        {
            session_id = "s", cwd = @"C:\x", hook_event_name = "PostToolUse", tool_name = "Bash",
            tool_input = new { command = "python tools/virtual_drafter.py run jobs/x/job.json", run_in_background = true },
            tool_response = new { stdout = "", stderr = "", backgroundTaskId = "b123" },
        }));
        Assert.Equal("b123", launch.BackgroundTaskId);
        Assert.Null(ClaudeCapture.Tool(launch, "zz"));
    }

    [Fact]
    public void ABackgroundRunIsReadFromItsNotificationAndOutputFile()
    {
        var turns = TurnCapture.Turns(Write(
            User("Run it."), Tool("t1", "python tools/virtual_drafter.py run jobs/x/job.json", background: true), Result("t1", "Command running in background with ID: b77", backgroundTask: "b77"),
            Say("Started."),
            User(NoteBlock("b77", "t1", 1, @"C:\out\b77.output"), origin: "task-notification"), Say("It stopped.")));
        var launches = turns.SelectMany(x => x.Tools).ToDictionary(x => x.Id, x => x);
        var runs = TurnCapture.BackgroundRuns(turns[^1], launches, f => f == @"C:\out\b77.output" ? "== drafting\nSTEP FAILED: drafted set (exit 1) - see run.json" : null);
        var r = Assert.Single(runs);
        Assert.Equal(("gate", "fail", "b77"), (r.Event.Kind, r.Event.Outcome, r.Note.TaskId));
    }

    // review row 364: no exit code is invented - a run stopped from outside (no code in its summary) is no outcome
    [Fact]
    public void ABackgroundRunStoppedWithNoExitCodeIsNoOutcome()
    {
        var killed = "<task-notification>\n<task-id>bk1</task-id>\n<tool-use-id>t1</tool-use-id>\n<output-file>C:\\o\\bk1.output</output-file>\n" +
                     "<status>killed</status>\n<summary>Background command \"run\" was stopped</summary>\n</task-notification>";
        var turns = TurnCapture.Turns(Write(
            User("Run it."), Tool("t1", "python tools/virtual_drafter.py run jobs/x/job.json", background: true), Result("t1", "started", backgroundTask: "bk1"),
            Say("Started."), User(killed, origin: "task-notification"), Say("Stopped.")));
        var launches = turns.SelectMany(x => x.Tools).ToDictionary(x => x.Id, x => x);
        Assert.Empty(TurnCapture.BackgroundRuns(turns[^1], launches, _ => "GATE FAILED: x"));
        Assert.Null(Assert.Single(turns[^1].Notifications).ExitCode);
        // a notification that says FAILED, with no code, is a failure even when its output reads PASS (review row 370)
        var failed = killed.Replace("<status>killed</status>", "<status>failed</status>").Replace("was stopped", "failed");
        var t2 = TurnCapture.Turns(Write(
            User("Run it."), Tool("t1", "python tools/virtual_drafter.py run jobs/x/job.json", background: true), Result("t1", "started", backgroundTask: "bk1"),
            Say("Started."), User(failed, origin: "task-notification"), Say("It failed.")));
        var l2 = t2.SelectMany(x => x.Tools).ToDictionary(x => x.Id, x => x);
        Assert.Equal("fail", Assert.Single(TurnCapture.BackgroundRuns(t2[^1], l2, _ => "  PASS read: ok")).Event.Outcome);
    }

    /// <summary>Review rows 375/376: WITH an exit code a background run is classified exactly as a foreground one - a test
    /// reads its output's verdict first (the code may be a later step's), a pipeline lets a non-zero code beat PASS.</summary>
    [Theory]
    [InlineData("dotnet test x.csproj; grep -c foo bar.txt", "Passed!  - Failed: 0, Passed: 3", "pass")]
    [InlineData("python tools/virtual_drafter.py run jobs/x/job.json", "  PASS read: ok", "fail")]
    public void ABackgroundRunWithAnExitCodeIsClassifiedAsAForegroundOne(string command, string output, string outcome)
    {
        var turns = TurnCapture.Turns(Write(
            User("Run it."), Tool("t1", command, background: true), Result("t1", "started", backgroundTask: "bk1"),
            Say("Started."), User(NoteBlock("bk1", "t1", 1), origin: "task-notification"), Say("Done.")));
        var launches = turns.SelectMany(x => x.Tools).ToDictionary(x => x.Id, x => x);
        Assert.Equal(outcome, Assert.Single(TurnCapture.BackgroundRuns(turns[^1], launches, _ => output)).Event.Outcome);
        Assert.Equal(outcome, ToolClassifier.Classify(command, output, 1)!.Outcome);   // the same as in the foreground
    }

    [Fact]
    public void ARunWritingToAFileIsReadFromThatFile()
    {
        Assert.Equal(Path.GetFullPath(@"C:\repo\work\v5.log"),
                     TurnCapture.RedirectTarget("cd \"/c/repo\" && python -I tools/stage_gate.py run g.json > work/v5.log 2>&1", @"C:\elsewhere"));
        Assert.Null(TurnCapture.RedirectTarget("python x.py 2>/dev/null", @"C:\x"));
    }

    // ---- turns ----------------------------------------------------------------------------------------------------------
    [Fact]
    public void StopHookFeedbackContinuesTheTurnAndPeersAndNotificationsStartOne()
    {
        var turns = TurnCapture.Turns(Write(
            User("Go."), Say("Done."), Feedback(), Say("Recorded nothing - nothing new."),
            User("Another Claude session sent a message:\n<cross-session-message from=\"x\">hi</cross-session-message>", origin: "peer", meta: true, peer: "OverLORD"),
            Say("ok"),
            User(NoteBlock("a1", "t9", 0) + "\n" + NoteBlock("a2", "t8", 2), origin: "task-notification"), Say("two finished")));
        Assert.Equal(new[] { "human", "peer", "task-notification" }, turns.Select(t => t.Start.Origin));
        Assert.Equal("Recorded nothing - nothing new.", turns[0].FinalReply);
        Assert.Equal("OverLORD", turns[1].Start.PeerName);
        Assert.Equal(new[] { ("a1", 0), ("a2", 2) }, turns[2].Notifications.Select(n => (n.TaskId, n.ExitCode ?? -1)));
    }

    // ---- part 2: a refused command, and the line reader --------------------------------------------------------------------
    [Fact]
    public void TranscriptReadLinesAllowsAnOpenWriterAndPreservesWholeLines()
    {
        var transcript = Write();
        using var writer = new FileStream(transcript, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        writer.Write(System.Text.Encoding.UTF8.GetBytes("first\r\nsecond\nlast"));
        writer.Flush();
        Assert.Equal(new[] { "first", "second", "last" }, Whole.WholeTranscript.ReadLines(transcript));
    }

    [Fact]
    public void ACommandAHookRefusedIsNoRun()
    {
        const string refused = "PreToolUse:Bash hook error: A dotnet build/test/publish piped without pipefail";
        Assert.True(ToolClassifier.IsHookRefusal(refused));
        // capture-tool records nothing for it (it was recorded as a failed build before row 1393)
        Assert.Null(ClaudeCapture.Tool(ClaudeCapture.Parse(JsonSerializer.Serialize(new
        {
            session_id = "s", cwd = @"C:\x", hook_event_name = "PostToolUseFailure", tool_name = "Bash",
            tool_input = new { command = "dotnet build x.csproj | tail -3" }, error = refused,
        })), "zz"));
        // a quiet build that says 0 Error(s) passed, whatever a later step's exit code
        Assert.Equal("pass", ToolClassifier.Classify("dotnet build x.csproj -v q; grep foo bar", "    0 Warning(s)\n    0 Error(s)", 1)!.Outcome);
    }

}

/// <summary>Row 1393, live: the whole Stop verb on a real transcript file, against KorStandards in a rolled-back transaction.</summary>
[Collection(LiveDb.Name)]
public class BackgroundRunLiveTests
{
    private static readonly string Module = $"zz-test-1393-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}";

    private static string NewSession() => "zz-1393-" + Guid.NewGuid().ToString("N");

    private static (string Out, string Err) Stop(BrainDb db, string session, string transcript, bool active = false, string? last = null)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var json = JsonSerializer.Serialize(new
        {
            session_id = session, transcript_path = transcript, cwd = Path.GetTempPath(), hook_event_name = "Stop", stop_hook_active = active,
            last_assistant_message = last,
        });
        Program.Run(new[] { "capture-check", "--module", Module, "--hook" }, () => json, o, e, Path.Combine(Path.GetTempPath(), $"kor-1393-{Guid.NewGuid():N}.log"), db);
        return (o.ToString(), e.ToString());
    }

    private static IReadOnlyList<StoredEvent> Events(BrainDb db, string session) => BrainStore.Last(Module, 50, null, db).Where(e => e.Session == session).ToList();

    [Fact]
    public void LiveABackgroundRunIsRecordedOnceWhenItsResultArrivesAndTheStopIsSilent()
    {
        using var db = BrainDb.OpenRolledBack();
        var s = NewSession();
        var outFile = Path.Combine(Path.GetTempPath(), $"kor-1393-{Guid.NewGuid():N}.output");
        File.WriteAllText(outFile, "== drafting\n  PASS cover: ok\n  FAIL plan text: 3 tags\nGATE FAILED: plan text\n");
        var t = TurnCaptureTests.Write(
            TurnCaptureTests.User("Run v5.", minutesAgo: 30),
            TurnCaptureTests.Tool("t1", "python tools/virtual_drafter.py run jobs/x/job.json", background: true),
            TurnCaptureTests.Result("t1", "Command running in background with ID: bq1", backgroundTask: "bq1"),
            TurnCaptureTests.Say("Started.", 30),
            TurnCaptureTests.User(TurnCaptureTests.NoteBlock("bq1", "t1", 1, outFile), origin: "task-notification"),
            TurnCaptureTests.Say("v5 stopped on plan text."));
        Assert.Equal(("", ""), Stop(db, s, t));
        var run = Assert.Single(Events(db, s));
        Assert.Equal(("gate", "fail", "virtual_drafter run jobs/x/job.json"), (run.Kind, run.Outcome, run.Ref));
        Assert.Contains("\"task\":\"bq1\"", run.Detail);
        Assert.Contains("GATE FAILED: plan text", run.Detail);
        Assert.Equal(("", ""), Stop(db, s, t, active: true));   // a second Stop in the same turn
        Assert.Single(Events(db, s));
    }

    // review row 364: a repeated or missing tool_use id in the turn must not lose the run
    [Fact]
    public void LiveARepeatedToolIdDoesNotLoseTheRun()
    {
        using var db = BrainDb.OpenRolledBack();
        var s = NewSession();
        var t = TurnCaptureTests.Write(
            TurnCaptureTests.User("Run it."),
            TurnCaptureTests.Tool("bg", "dotnet test x.csproj", background: true), TurnCaptureTests.Result("bg", "started", backgroundTask: "bz9"),
            TurnCaptureTests.User(TurnCaptureTests.NoteBlock("bz9", "bg", 0), origin: "task-notification"),
            TurnCaptureTests.Tool("dup", "git status"), TurnCaptureTests.Result("dup", "clean"),
            TurnCaptureTests.Tool("dup", "git log -1"), TurnCaptureTests.Tool("", "git log -2"),
            TurnCaptureTests.Say("done"));
        Assert.Equal(("", ""), Stop(db, s, t));
        Assert.Contains("\"task\":\"bz9\"", Assert.Single(Events(db, s)).Detail);
    }

    /// <summary>What a Stop asked about until 31 Dec (#168665): a failed run, a commit nobody recorded, a decision of Ian's, a cause in the reply.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LiveAStopAsksNothingAndWritesNothing(bool active)
    {
        using var db = BrainDb.OpenRolledBack();
        var s = NewSession();
        BrainStore.Insert(new BrainEvent(Module, "session-start", null, null, "startup", null, "{}", "test", s), db);
        BrainStore.Insert(new BrainEvent(Module, "commit", "Operations", new string('a', 40), "x.cs", null, "{\"message\":\"a fix\"}", "test", s), db);
        var t = TurnCaptureTests.Write(
            TurnCaptureTests.User("Yes - let's use v4 as the base."),
            TurnCaptureTests.Tool("t1", "python -I tools/plot_dim_text_check.py a.pdf"),
            TurnCaptureTests.Result("t1", "DIMTEXT FAIL: 1 finding(s) over 702 dimension values", error: true),
            TurnCaptureTests.Tool("t2", "git -C \"C:/VIsual Studio Projects/Operations\" commit -q -m \"a fix\""), TurnCaptureTests.Result("t2", ""),
            TurnCaptureTests.Say("The root cause was a missing input file."));
        Assert.Equal(("", ""), Stop(db, s, t, active, "The root cause was a missing input file."));
        Assert.Equal(new[] { "commit", "session-start" }, Events(db, s).Select(e => e.Kind).Order());
    }
}
