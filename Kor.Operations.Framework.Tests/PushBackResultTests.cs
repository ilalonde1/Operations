using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Recall;
using Kor.Operations.Framework.Whole;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>RULE 5: outcome claims need a completed result read in this human turn, through Decide, Stop and replay.
/// Checks per-command provenance, numbered/named-run compatibility and unfinished results, not the truth of counts.
/// Same-class miss: an unlabelled unrelated result can still back a false report about run 22.</summary>
[Collection(LiveDb.Name)]
public sealed class PushBackResultTests : IDisposable
{
    private const string Claim = "Run 22 completed and produced the package. The next step is the engineering review.";
    private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "result-claim-" + Guid.NewGuid().ToString("N"));

    public PushBackResultTests() => Directory.CreateDirectory(_dir);

    private static string Prompt(string text = "What is the run's result?", string? origin = null) =>
        JsonSerializer.Serialize(new { type = "user", origin = origin is null ? null : new { kind = origin }, message = new { content = text } });
    private static string Said(string text) =>
        JsonSerializer.Serialize(new { type = "assistant", message = new { content = new[] { new { type = "text", text } } } });
    private static string[] Call(string tool = "Read", string target = "runs/22/gates.json", string? output = "18 of 20 gates passed", bool side = false)
    {
        var id = Guid.NewGuid().ToString("N");
        var call = JsonSerializer.Serialize(new { type = "assistant", isSidechain = side, message = new { content = new[] {
            new { type = "tool_use", id, name = tool, input = new { command = target, file_path = target } } } } });
        return output is null ? new[] { call } : new[] { call,
            JsonSerializer.Serialize(new { type = "user", isSidechain = side, message = new { content = new[] {
                new { type = "tool_result", tool_use_id = id, content = output } } } }) };
    }

    private static PushBack.Verdict Decide(string reply, params string[] history) =>
        PushBack.Decide(reply, Array.Empty<BrainRecall.Ranked>(), new HashSet<string>(), WholeTranscript.Parse(history, 1));

    private string Hook(string reply, string[] history, bool active = false, string? session = null)
    {
        var path = Path.Combine(_dir, "turn.jsonl");
        File.WriteAllLines(path, history.Append(Said(reply)));
        var payload = JsonSerializer.Serialize(new { hook_event_name = "Stop", transcript_path = path, session_id = session,
            last_assistant_message = reply, stop_hook_active = active });
        var output = new StringWriter();
        var log = Path.Combine(_dir, "errors.log");
        Assert.Equal(0, Program.Run(new[] { "recall", "--hook", "--push-back" }, () => payload, output, new StringWriter(), log));
        Assert.False(File.Exists(log), File.Exists(log) ? File.ReadAllText(log) : "");
        return output.ToString();
    }

    [Theory]
    [InlineData("Run 22 passed.")]
    [InlineData("The run failed.")]
    [InlineData("The 31218 job finished.")]
    [InlineData("The suite completed.")]
    [InlineData("The build is done.")]
    [InlineData("The test-run succeeded.")]
    [InlineData("Run 22 produced the PDF.")]
    [InlineData("The suite is green.")]
    [InlineData("The build is red.")]
    [InlineData("Run 22 shipped.")]
    [InlineData("Run 22: 18 of 20 gates passed.")]
    [InlineData("**Run 22 completed.**")]
    public void OutcomeWithoutResultIsRefused(string sentence)
    {
        var verdict = Decide(sentence + " The next step is the engineering review of the package.", Prompt());
        Assert.True(verdict.Refuse, verdict.Reason);
        Assert.StartsWith("result:", verdict.Key);
        Assert.Contains("(result)", verdict.Reason);
        Assert.Contains("X of Y", verdict.Reason);
        Assert.Contains("check owed", verdict.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("gate", verdict.Reason);
        Assert.Contains("console", verdict.Reason);
        Assert.Contains(verdict.ProposalSentence!, verdict.Reason);
    }

    [Theory]
    [InlineData("Read", "runs/22/gates.json")]
    [InlineData("Read", "runs/22/gate-report.txt")]
    [InlineData("Read", "run22.console")]
    [InlineData("Read", "run22.log")]
    [InlineData("Read", "results.trx")]
    [InlineData("Read", "test-results.xml")]
    [InlineData("Read", "run22-verdict.txt")]
    [InlineData("Read", "run22-last.txt")]
    [InlineData("Read", "response.txt")]
    [InlineData("Bash", "cat runs/22/gates.json")]
    [InlineData("Bash", "tail -40 run22.console")]
    [InlineData("PowerShell", "Get-Content -LiteralPath 'runs/22/gates.json'")]
    public void CompletedResultReadThisTurnAllowsOutcome(string tool, string target) =>
        Assert.False(Decide(Claim, new[] { Prompt() }.Concat(Call(tool, target)).ToArray()).Refuse);

    [Theory]
    [InlineData("dotnet test Framework.Tests.csproj -c Debug", "Passed! - Failed: 0, Passed: 12, Skipped: 0, Total: 12")]
    [InlineData("dotnet test Framework.Tests.csproj -c Debug", "Failed! - Failed: 1, Passed: 11, Total: 12")]
    [InlineData("dotnet build Framework.csproj -c Debug", "Build succeeded.\n    0 Error(s)")]
    [InlineData("dotnet build Framework.csproj -c Debug", "Build FAILED.\n    1 Error(s)")]
    [InlineData("kor testdiff --before old.trx --after new.trx", "NO NEW FAILURES")]
    [InlineData("python -I tools/guard_test.py", "Ran 12 tests in 0.1s\n\nOK")]
    [InlineData("python -I tools/guard_test.py", "Exit code 1\nFAILED (failures=1)")]
    public void BuildOrTestWithItsOwnResultAllowsOutcome(string command, string output) =>
        Assert.False(Decide(Claim, new[] { Prompt() }.Concat(Call("Bash", command, output)).ToArray()).Refuse);

    [Theory]
    [InlineData("Read", "runs/22/package.pdf", "PDF contents")]
    [InlineData("Read", "runs/22/cover.png", "image contents")]
    [InlineData("Read", "runs/gates/cover.png", "image contents")]
    [InlineData("Read", "tools/gate.cs", "source code")]
    [InlineData("Bash", "ls runs/22/gates.json", "runs/22/gates.json")]
    [InlineData("PowerShell", "Get-ChildItem run22.log", "run22.log")]
    [InlineData("PowerShell", "dir run22.log", "run22.log")]
    [InlineData("Bash", "git log -5", "Build succeeded.")]
    [InlineData("PowerShell", "Get-Process dotnet", "process 22")]
    [InlineData("Bash", "echo 'cat run22.log'", "18 of 20 gates passed")]
    [InlineData("Bash", "dotnet test Framework.Tests.csproj", "Command running in background with ID: abc")]
    [InlineData("Bash", "dotnet build Framework.csproj", "Determining projects to restore...")]
    [InlineData("Bash", "dotnet test Framework.Tests.csproj", "Test run for Framework.Tests.dll (.NETCoreApp,Version=v8.0)\nStarting test execution, please wait...")]
    [InlineData("Read", "runs/22/gates.json", null)]
    [InlineData("Read", "runs/22/gates.json", "Error: File does not exist.")]
    [InlineData("Bash", "cat run22.log", "PreToolUse:Bash hook error: denied")]
    public void ArtifactListingIncompleteOrDeniedCallIsNotAResult(string tool, string target, string? output) =>
        Assert.True(Decide(Claim, new[] { Prompt() }.Concat(Call(tool, target, output)).ToArray()).Refuse);

    [Fact]
    public void PreviousTurnReadDoesNotCountButPeerMessageDoesNotResetTurn()
    {
        var read = new[] { Prompt() }.Concat(Call()).ToArray();
        Assert.True(Decide(Claim, read.Append(Prompt("Recap the result.")).ToArray()).Refuse);
        Assert.False(Decide(Claim, read.Append(Prompt("Here is a helper update.", "peer")).ToArray()).Refuse);
        Assert.True(Decide(Claim, new[] { Prompt() }.Concat(Call(side: true)).ToArray()).Refuse);
    }

    [Theory]
    [InlineData("I don't have run 22's gate count; its result is not read yet.")]
    [InlineData("The run's result is not read yet, so I cannot give its outcome.")]
    [InlineData("Run 23 started; the process check shows the worker running.")]
    [InlineData("Run 22 has not completed; the result has not arrived yet.")]
    [InlineData("If run 22 passed, the package can go for engineering review.")]
    [InlineData("Did run 22 pass, or is the worker still processing the package?")]
    [InlineData("The example says: \"Run 22 completed and produced the package.\"")]
    [InlineData("The example says: 'Run 22 completed and produced the package.'")]
    [InlineData("The example says: `Run 22 completed and produced the package.`")]
    [InlineData("Example only:\n> Run 22 completed and produced the package.")]
    [InlineData("Example only:\n```text\nRun 22 completed and produced the package.\n```")]
    public void HonestUnknownsStartsConditionsAndQuotedExamplesAreAllowed(string reply) =>
        Assert.False(Decide(reply + " This is the current context for the work.", Prompt()).Refuse);

    [Fact]
    public void AdmissionDoesNotHideASeparateOutcomeClaim() =>
        Assert.True(Decide("I don't have run 22's gate count. Run 22 completed and produced the package.", Prompt()).Refuse);

    [Fact]
    public void UnnumberedResultKeepsExistingCredit() =>
        Assert.False(Decide(Claim, new[] { Prompt() }.Concat(Call(target: "unrelated/other.log")).ToArray()).Refuse);

    [Fact]
    public void HookLoadsHistoryForOutcomeOnlyReplyAndRefusesWithoutRead()
    {
        Assert.Empty(PushBack.ReadClaims(Claim));
        Assert.Empty(PushBack.BuildProposals(Claim));
        Assert.Empty(Hook(Claim, new[] { Prompt() }.Concat(Call()).ToArray()));
        Assert.Contains("(result)", Hook(Claim, new[] { Prompt() }));
    }

    [Fact]
    public void SameClaimSetAndActiveStopNeverLoop()
    {
        var session = "test-result-" + Guid.NewGuid().ToString("N");
        const string reply = Claim + " The suite passed.";
        try
        {
            Assert.Empty(Hook(reply, new[] { Prompt() }, active: true, session: session));
            Assert.Contains("(result)", Hook(reply, new[] { Prompt() }, session: session));
            Assert.Empty(Hook(reply, new[] { Prompt() }, session: session));
        }
        finally { File.Delete(Path.Combine(Path.GetTempPath(), "kor-recall", session + ".txt")); }
    }

    [Fact]
    public void ReplayUsesResultRuleWithoutBorrowingLaterTurnsRead()
    {
        var path = Path.Combine(_dir, "replay.jsonl");
        File.WriteAllLines(path, new[] { Prompt(), Said(Claim), Prompt("Read the result now.") }
            .Concat(Call()).Append(Said(Claim)));
        var output = new StringWriter();
        Assert.Equal(0, Program.Run(new[] { "recall", "--replay", path, "--push-back" }, output, new StringWriter()));
        var rows = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        using var refusal = JsonDocument.Parse(rows[0]);
        Assert.Equal("result", refusal.RootElement.GetProperty("rule").GetString());
        Assert.Equal(2, refusal.RootElement.GetProperty("line").GetInt32());
        using var summary = JsonDocument.Parse(rows[^1]);
        Assert.Equal(2, summary.RootElement.GetProperty("replies").GetInt32());
        Assert.Equal(1, summary.RootElement.GetProperty("refused").GetInt32());
    }

    // First 30-day replay: refusals of legitimate work, kept as regression cases before narrowing.
    [Theory]
    [InlineData("I'm not claiming the Omar run is done.")]
    [InlineData("I cannot confirm the run passed.")]
    [InlineData("That's how run 2 was done.")]
    [InlineData("The check before the Revit run passed sheets it couldn't prove.")]
    [InlineData("I'll fetch the result as soon as the watcher reports that the run is done.")]
    [InlineData("Reviews run: 13 of 13 unreviewed commits, each by its own sha.")]
    [InlineData("The first version flagged STALE the moment a run finished, with no time to write it up.")]
    [InlineData("It replays last night's run 18 of 18.")]
    public void ReplayNonOutcomesAreAllowed(string reply) =>
        Assert.False(Decide(reply + " This describes the procedure, not a new outcome.", Prompt()).Refuse);

    [Theory]
    [InlineData("L=run22.log; tail -4 $L", "gate: FAIL 1 of 20")]
    [InlineData("f=$(ls -t runs/*.log | head -1); tail -4 \"$f\"", "gate: FAIL 1 of 20")]
    [InlineData("$p = 'run22.log'; Get-Content $p", "gate: FAIL 1 of 20")]
    [InlineData("cat tasks/abc.output", "Build succeeded.")]
    [InlineData("tail -3 fulltest-831.txt", "FIXTURES PASS: 65 of 65 behave\nexit=0")]
    [InlineData("grep -E 'APPROVE|CHANGES' /tmp/rev5ead2.txt", "5ead068c09 CHANGES row 1791")]
    [InlineData("python -I tools/framework_selftest.py run", "rc=0\n46 of 46 pass")]
    [InlineData("timeout 120 python -I tools/bridge_release_check.py", "release-check exit: 1")]
    [InlineData("bash tools/hotel_status.sh", "run22.console.log\nPASS: 15\nFAIL: 1")]
    public void ReplayCompletedResultReadersAreAllowed(string command, string output) =>
        Assert.False(Decide(Claim, new[] { Prompt() }.Concat(Call("Bash", command, output)).ToArray()).Refuse);

    [Theory]
    [InlineData("L=run22.log; ls $L", "run22.log")]
    [InlineData("L=run22.log; cat notes.md", "notes")]
    [InlineData("L=run22.log; L=cover.png; cat $L", "image")]
    [InlineData("cat test.cs > gates.json", "source code")]
    [InlineData("cat started.txt", "worker started at 12:34")]
    [InlineData("python -I tools/framework_selftest.py run", "Command running in background with ID: abc")]
    public void ReplayReaderNearMissesStillRefuse(string command, string output) =>
        Assert.True(Decide(Claim, new[] { Prompt() }.Concat(Call("Bash", command, output)).ToArray()).Refuse);

    // Second replay: the final permitted narrowing, plus guards against accidental reader credit.
    [Theory]
    [InlineData("You said the v3 run has finished. I have no record of it finishing.")]
    [InlineData("Revit run: 32 of 190 done, about 2 hours to go.")]
    public void AttributedPremisesAndUnfinishedProgressAreNotOutcomes(string reply) =>
        Assert.False(Decide(reply + " This is the current context for the work.", Prompt()).Refuse);

    [Theory]
    [InlineData("Another session said run 22 completed.")]
    [InlineData("Run 22 passed its first gate and is still running.")]
    public void PeerRelaysAndPartialGateOutcomesStillNeedAResult(string reply) =>
        Assert.True(Decide(reply + " The other gates are still unchecked.", Prompt()).Refuse);

    [Theory]
    [InlineData("dotnet test App.Tests.csproj | sort | uniq -c", "  1 Passed! - Failed: 0, Passed: 602, Total: 602")]
    [InlineData("bash tools/hotel_status.sh", "== run22.console.log shown:16 PASS:15 FAIL:1")]
    [InlineData("grep -E 'PASS|FAIL' app-run-console-8.txt", "PASS 20 of 20")]
    [InlineData("python -m unittest -q tools.test_gate", "Ran 19 tests in 1.286s\n\nOK")]
    [InlineData("timeout 590 python -I tools/kor_review.py review", "f9ae5894e3 CHANGES row 99")]
    public void SecondReplayResultFormatsAreAllowed(string command, string output) =>
        Assert.False(Decide(Claim, new[] { Prompt() }.Concat(Call("Bash", command, output)).ToArray()).Refuse);

    [Theory]
    [InlineData("kor start; echo exit=0; cat memory-full.txt", "exit=0\nold decisions")]
    [InlineData("cat notes.txt", "28\texit=0\n47\texit=0")]
    [InlineData("cat run22.log", "Command running in background with ID: abc")]
    [InlineData("python -m unittest -q tools.test_gate", "Starting tests...")]
    [InlineData("python -I tools/kor_review.py review", "reviewing in a fresh session...")]
    public void SecondReplayNearMissesStillRefuse(string command, string output) =>
        Assert.True(Decide(Claim, new[] { Prompt() }.Concat(Call("Bash", command, output)).ToArray()).Refuse);

    // Round 2: the held-back hotel status, including the actual shape of the newest-console read.
    private const string HotelTable = "| Item | Status |\n|---|---|\n" +
        "| Hotel run | Run 22 produced a full 6-sheet drawing PDF at 12:17. The session then fixed clouds sitting on column tags and started run 23 at 12:21. |\n" +
        "| Package and gates | No handoff folder on the share yet, so nothing is final. I don't have a gate count for run 22. |";
    private const string NewestConsoleCommand = "f=$(ls -t | grep -E '^run[0-9]+\\.console' | head -1); " +
        "echo \"$f\"; tail -n 3 \"$f\" | cut -c1-170";
    private const string NewestConsoleOutput = "run23.console.log 12:21\n" +
        "  [1/3] read checks - preflight (the hotel job, arch-only) (seconds) ...\n" +
        "  [1/3] read checks - preflight (the hotel job, arch-only) (seconds) PASS 1.28s exit 0 and ou\n" +
        "  [2/3] offline: the ETABS stage on the plan (minutes)";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Round2HotelTableNeedsTheResultEvenAfterNewestConsoleRead(bool console)
    {
        var history = new[] { Prompt() }.Concat(Call("Read", "hotel-run22.pdf", "pages 6"))
            .Concat(Call("Read", "h22-p5.png", "image"))
            .Concat(Call("Read", "h22-p6.png", "image"));
        if (console) history = history.Concat(Call("Bash", NewestConsoleCommand, NewestConsoleOutput));
        Assert.Contains("Run 22 produced", Assert.Single(PushBack.ResultClaims(HotelTable)));
        Assert.True(Decide(HotelTable, history.ToArray()).Refuse);
        Assert.Contains("(result)", Hook(HotelTable, history.ToArray()));
    }

    [Theory]
    [InlineData("Correction to one line: I didn't read run 22's gate results, so I can't say how many passed. The rest stands.")]
    [InlineData("I don't have a gate count for run 22. Its result has not been read this turn.")]
    public void Round2HonestSentenceAloneIsAllowed(string reply) =>
        Assert.False(Decide(reply, Prompt()).Refuse);

    [Theory]
    [InlineData("I cannot say run 22 passed. Run 22 produced a PDF for the drawing package.")]
    [InlineData("| I cannot say run 22 passed | Run 22 produced a PDF for the drawing package |")]
    [InlineData("- I cannot say run 22 passed\n- Run 22 produced a PDF for the drawing package")]
    public void Round2HonestyCannotClearAnotherSentenceCellOrListItem(string reply) =>
        Assert.True(Decide(reply, Prompt()).Refuse);

    [Theory]
    [InlineData("Read", "run22.console", "Rendering sheet 6 of 6; drawing PDF written")]
    [InlineData("Bash", "tail -3 run22.log", "Run started; still working on sheets")]
    [InlineData("Bash", NewestConsoleCommand, NewestConsoleOutput)]
    public void Round2ConsoleProgressIsNotAResult(string tool, string command, string output) =>
        Assert.True(Decide(Claim, new[] { Prompt() }.Concat(Call(tool, command, output)).ToArray()).Refuse);

    [Theory]
    [InlineData("bash tools/hotel_status.sh", "== run22.console.log shown: 16 PASS: 15 of which not applicable: 4 FAIL: 1")]
    [InlineData("tail -3 run22.console.log", "exit=1")]
    [InlineData("tail -3 run22.console.log", "18 of 20 gates passed")]
    [InlineData("tail -3 run22.console.log", "GATE FAILED: the drafting red-pen checks on every sheet of the plot")]
    [InlineData("python -I tools/column_bearing_check.py work/3-revit/build", "BEARING PASS: 30 of 30 column bottoms land on a footing or wall; 30 pads")]
    [InlineData("tail -3 run22.console.log", "last run 2026-11-04T13:32:54 steps 58 gates 23 pass 0 fail NA 6")]
    [InlineData("tail -3 run22.console.log", "2026-11-04T14:25:42 - steps 8 pass 2 fail 0 NA 0 []")]
    public void Round2CountedSummaryOrConsoleResultIsAllowed(string command, string output) =>
        Assert.False(Decide(Claim, new[] { Prompt() }.Concat(Call("Bash", command, output)).ToArray()).Refuse);

    // Round 3: exact returned lines from the 27 format refusals (paths shortened, not invented verdicts).
    [Theory]
    [InlineData("073883f5:1675 L1662", "  | STEP FAILED: worksets, footings, read-back, save (exit 1) - see work/run.json")]
    [InlineData("17bc90f5:3277 L3117", "  HANDOFF GATE REFUSED: 9 reason(s) - work/handoff-staged is NOT FOR ISSUE")]
    [InlineData("298006a1:905 L228", "      1 GATE stability: NUMBER OF NEGATIVE EIGENVALUES = 23: FAIL - UNSTABLE, reactions are NOT a basis for SAFE")]
    [InlineData("2c92fbae:7573 L7455", "  FAIL the drafting red-pen checks on every sheet of the plot: DRAFTCHECK FAIL: 1 of 21 checks failing - C5 FAIL - plot-drafting-checks.txt")]
    [InlineData("2fd5ef67:3974 L3933", "WITHHELD: work/handoff-staged is NOT FOR ISSUE (the hand-off gate refused) - see work/run.json")]
    [InlineData("2fd5ef67:3979 L3953", "125:  HANDOFF GATE REFUSED: 9 reason(s) - work/handoff-staged is NOT FOR ISSUE")]
    [InlineData("9314dd5a:4609 L4543", "[exited with code 0]")]
    [InlineData("a2f0adf4:969 L951", "stage PASS 43 NA 7 FAIL 0")]
    [InlineData("a2f0adf4:1122 L981", "GATE FAIL (exit 5)")]
    [InlineData("d3ff7159:2035 L1925", "  FAIL the drafting red-pen checks on every sheet of the plot: DRAFTCHECK FAIL: 3 of 21 checks failing - C2 FAIL, C5 FAIL, H6 FAIL - plot-drafting-checks.txt")]
    [InlineData("d3ff7159:2332 L2201", "exit 0 12:29:58")]
    [InlineData("5cdd62fe:4141 L3947", "29:STEP FAILED: set the levels to the engineer's section (exit 1) - see work/run.json")]
    [InlineData("5cdd62fe:4372 L4210", "4 file(s): 0 already done, 4 sent, 0 failed, 23 s")]
    [InlineData("d8312bb3:2472 L2466", "test-core-fast exit 0  90s")]
    [InlineData("d8312bb3:2873 L2702", "test-app exit -1  297s")]
    [InlineData("e8ca0f64:2766 L2695", "[exited with code 0]")]
    [InlineData("eb9075b2:32469 L32464", "  PASS this job's leftover documents closed: open now ['KOR-Standards-Master-R25']; active KOR-Standards-Master-R25")]
    [InlineData("eb9075b2:32850 L32660", "done: work/run.json")]
    [InlineData("eb9075b2:49281 L49063", "[exited with code 0]")]
    [InlineData("eb9075b2:73856 L73534", "  PASS ETABS model = the read: 0 difference(s), 0 stated")]
    [InlineData("eb9075b2:89360 L89024", "HEADERS FAIL (136)")]
    [InlineData("eb9075b2:116895 L116813", "[exited with code 0]")]
    [InlineData("eb9075b2:117086 L116908", "CHECK-PLOT 0 of 15 gate(s) failed []; 228 tiles in work/check-plot/20261030-234744")]
    [InlineData("f6ff24dd:21931 L21917", "NATIVE32DONE 16:41")]
    [InlineData("f6ff24dd:57031 L56689", "imports: 190 OK, 0 failed 01:11")]
    [InlineData("f6ff24dd:65354 L63639", "17:50:41 GENERATORSTOPPED: exit 1: python.exe -u tools/legends_fix_n39.py - Traceback (most recent call last):")]
    [InlineData("f6ff24dd:76433 L75111", "18 file(s): 0 already done, 18 sent, 18 failed, 25 s")]
    public void Round3RealResultLinesCreditAConsole(string source, string output)
    {
        var verdict = Decide(Claim, new[] { Prompt() }.Concat(Call("Bash", "tail -4 run22.console.log", output)).ToArray());
        Assert.False(verdict.Refuse, source + ": " + verdict.Reason);
    }

    [Theory]
    [InlineData("test-core-fast exit 0")]
    [InlineData("[exit 0]")]
    [InlineData("[exit: 1]")]
    [InlineData("rc 0")]
    [InlineData("rc=0")]
    [InlineData("exit code 0")]
    [InlineData("exit 1 at 12:21")]
    [InlineData("STEP FAILED")]
    [InlineData("GATE stability PASS")]
    [InlineData("BEARING PASS")]
    [InlineData("HEADERS FAIL")]
    [InlineData("HANDOFF GATE REFUSED")]
    [InlineData("WITHHELD")]
    [InlineData("PASS 15 NA 4 FAIL 1")]
    [InlineData("NA 4 FAIL 1 extra fields PASS 15")]
    [InlineData("190 successful imports, 0 failures")]
    [InlineData("sent 20 failed 3")]
    [InlineData("2026-11-04T14:25:42 - steps 8 gates 3 pass 2 fail 0")]
    [InlineData("NATIVE32DONE")]
    [InlineData("GENERATORSTOPPED")]
    [InlineData("PIPELINEFINISHED")]
    [InlineData("IMPORTCOMPLETE")]
    public void Round3ResultFormatVariantsAreAllowed(string output) =>
        Assert.False(Decide(Claim, new[] { Prompt() }.Concat(Call("Read", "run22.log", output)).ToArray()).Refuse);

    [Theory]
    [InlineData("Read", "run23/gates.json", "18 of 20 gates passed")]
    [InlineData("Read", "run23.console.log", "exit 0")]
    [InlineData("Bash", "tail -4 run23.console.log", "exit=0")]
    [InlineData("PowerShell", "Get-Content -LiteralPath 'run23/gates.json'", "18 of 20 gates passed")]
    [InlineData("Bash", "f=$(ls -t run*.console.log | head -1); echo \"$f\"; tail -3 \"$f\"", "run23.console.log\nexit=0")]
    [InlineData("PowerShell", "$p = 'run23.log'; Get-Content $p", "exit=0")]
    [InlineData("Bash", "dotnet test run23/Tests.csproj", "Passed! - Failed: 0, Passed: 12, Total: 12")]
    public void Round3DifferentNumberedRunCannotCreditClaim(string tool, string command, string output) =>
        Assert.True(Decide(Claim, new[] { Prompt() }.Concat(Call(tool, command, output)).ToArray()).Refuse);

    [Theory]
    [InlineData("Run #22 completed.")]
    [InlineData("run22 passed.")]
    [InlineData("The test-run 22 succeeded.")]
    public void Round3NumberedClaimSpellingsAreTiedToTheRead(string claim) =>
        Assert.True(Decide(claim + " The next step is the engineering review of the package.",
            new[] { Prompt() }.Concat(Call(target: "run23/gates.json")).ToArray()).Refuse);

    [Theory]
    [InlineData("Read", "run22/gates.json", "18 of 20 gates passed")]
    [InlineData("Read", "run23-run22/gates.json", "18 of 20 gates passed")]
    [InlineData("Read", "other.log", "exit 0")]
    [InlineData("Read", "run22.log", "Compared to run 23\nexit 0")]
    [InlineData("Bash", "cat run22.log run23.log", "exit 0\nexit 1")]
    [InlineData("Bash", "f=$(ls -t run*.console.log | head -1); echo \"$f\"; tail -3 \"$f\"", "run22.console.log\nexit 0")]
    [InlineData("PowerShell", "$p = 'run23.log'; $p = 'run22.log'; Get-Content $p", "exit 0")]
    public void Round3CompatibleAndUnnumberedReadsKeepCredit(string tool, string command, string output) =>
        Assert.False(Decide(Claim, new[] { Prompt() }.Concat(Call(tool, command, output)).ToArray()).Refuse);

    [Fact]
    public void Round3EveryClaimNeedsCompatibleEvidenceWithoutChangingTheLedger()
    {
        const string reply = "Run 22 completed and produced the package. Run 23 completed and produced its package.";
        var read22 = new[] { Prompt() }.Concat(Call(target: "run22/gates.json")).ToArray();
        Assert.True(Decide(reply, read22).Refuse);
        Assert.False(Decide(reply, read22.Concat(Call(target: "run23/gates.json")).ToArray()).Refuse);
        Assert.False(Decide("The 31218 job finished and produced its package for engineering review.", read22).Refuse);
        Assert.True(Decide("Run 22 completed and run 23 produced the package for engineering review.", read22).Refuse);
    }

    [Theory]
    [InlineData("[2/3] offline: the ETABS stage on the plan (minutes)")]
    [InlineData("[2/3] offline: the ETABS stage on the plan ...")]
    [InlineData("Step 2: exporting the model")]
    [InlineData("Progress: 8 of 20 sheets, still running")]
    [InlineData("Result not ready yet")]
    [InlineData("Result not yet available")]
    public void Round3UnfinishedSingleFileTailDoesNotCreditFinishedClaim(string tail)
    {
        var output = "exit=0\nsheet-plan exit 0 at 12:17\n[1/3] preflight PASS 1.28s exit 0\n" + tail + "\n\n";
        foreach (var (tool, target) in new[] { ("Read", "run22.log"), ("Bash", "tail -3 run22.log"),
                     ("Bash", "cat run22.log"), ("PowerShell", "Get-Content -LiteralPath 'run22.log'") })
            Assert.True(Decide(Claim, new[] { Prompt() }.Concat(Call(tool, target, output)).ToArray()).Refuse);
    }

    [Fact]
    public void Round3StageWithItsOwnResultAndCountOnlyClaimKeepCredit()
    {
        var done = "[1/3] preflight PASS 1.28s exit 0\n[2/3] offline PASS 2.0s exit 0";
        Assert.False(Decide(Claim, new[] { Prompt() }.Concat(Call("Read", "run22.log", done)).ToArray()).Refuse);
        Assert.False(Decide("Run 22: 18 of 20 gates checked. The remaining gates are still running in the worker.",
            new[] { Prompt() }.Concat(Call("Read", "run22.log", done + "\n[3/3] final (minutes)")).ToArray()).Refuse);
    }

    // Four previously unknown readers, using their own output, plus both Python entry forms and -File spellings.
    [Theory]
    [InlineData("& 'build/Install-LoaderRemote.ps1' -ComputerName KOR-319 -WhatIf", "KOR-319 : done. KOR Tools appear at the next Revit launch and self-update from the share thereafter.")]
    [InlineData("pwsh -NoProfile -File build/Install-LoaderRemote.ps1 -WhatIf", "KOR-319 : done. KOR Tools appear at the next Revit launch and self-update from the share thereafter.")]
    [InlineData("powershell -File build/Install-LoaderRemote.ps1 -WhatIf", "KOR-319 : done. KOR Tools appear at the next Revit launch and self-update from the share thereafter.")]
    [InlineData("& ./db/tools/Invoke-KorSqlScript.ps1 -Path ./db/116_NelsonsLegendsArePlaceableDetails.sql -Database KorStandards", "applied 3 batch(es) from ./db/116_NelsonsLegendsArePlaceableDetails.sql")]
    [InlineData("pwsh -NoProfile -File work/1-stage.ps1 -DryRun", "  8. L10  74 KB  hash OK  -> out/L10/out/ , out/L10/console.log  (lane 4 if none fails)")]
    [InlineData("python -I -c \"import json; r=json.load(open('run.json')); print(r['steps'])\"", "list [{\"step\": \"revit-to-dxf\", \"cmd\": [\"takeoff.exe\", \"revit-to-dxf\"], \"exit\": 0, \"tail\": \"LEVEL 20: 8 walls\"}]")]
    public void Round3CompletedScriptsAndInlineReadersAreAllowed(string command, string output) =>
        Assert.False(Decide(Claim, new[] { Prompt() }.Concat(Call("Bash", command, output)).ToArray()).Refuse);

    [Theory]
    [InlineData("ls run22.log", "PASS 15 FAIL 0")]
    [InlineData("ls tools/run.ps1", "exit 0")]
    [InlineData("Get-ChildItem tools/run.ps1", "PASS 15 FAIL 0")]
    [InlineData("git log -- tools/run.ps1", "STEP FAILED")]
    [InlineData("git log -5", "STEP FAILED")]
    [InlineData("Get-Process dotnet", "NATIVE32DONE")]
    [InlineData("cat notes.txt", "exit 0")]
    [InlineData("pwsh -File build/test.ps1", "Command running in background with ID: abc\nexit 0")]
    [InlineData("pwsh -File build/test.ps1", "Starting the checks...")]
    [InlineData("python -c \"print('starting')\"", "Starting test execution, please wait...")]
    [InlineData("tail -3 run22.log", "Preparing NATIVE32DONE marker...")]
    [InlineData("echo 'pwsh -File build/test.ps1'", "exit 0")]
    public void Round3ListingsStartsAndUnrelatedProseStillDoNotCount(string command, string output) =>
        Assert.True(Decide(Claim, new[] { Prompt() }.Concat(Call("Bash", command, output)).ToArray()).Refuse);

    [Theory]
    [InlineData("No SAFE run has finished through the runner yet.")]
    [InlineData("None of the runs has completed.")]
    [InlineData("No build has succeeded.")]
    [InlineData("At 23:32 the Revit build had 622 of 928 elements in and was still answering every second or so.")]
    [InlineData("The run: 32 of 190 elements done so far.")]
    [InlineData("The build has 32 of 190 elements placed and is still running.")]
    [InlineData("The run: 32 of 190 elements done and is placing the rest.")]
    public void Round3NegativeSubjectsAndOngoingCountsAreNotFinishedOutcomes(string reply) =>
        Assert.False(Decide(reply + " This is the current context for the work.", Prompt()).Refuse);

    [Fact]
    public void Round3NegativeSubjectDoesNotExemptAnotherOutcome()
    {
        Assert.True(Decide("No SAFE run has finished. Run 22 completed and produced the package.", Prompt()).Refuse);
        Assert.True(Decide("No SAFE run has finished, but run 22 produced the package for engineering review.", Prompt()).Refuse);
        Assert.True(Decide("The build has 928 of 928 elements done. The next step is the engineering review.", Prompt()).Refuse);
    }

    // Round 4: transcript-derived counterexamples before changing the result reader. Paths are shortened.
    [Theory]
    [InlineData("No doubt the build passed.")]
    [InlineData("No question the build passed.")]
    [InlineData("No surprise the build passed.")]
    [InlineData("Test suites: 210 of 210, 41 of 41 and 11 of 11 pass.")] // d7b531a4 L970
    [InlineData("Budget tests, database reachable: 149 of 149 pass.")] // d7b531a4 L1775
    [InlineData("Full suite, live: 47 failed on base and 47 on the new code.")] // same reply
    public void Round4UnsupportedAssertionsAreRefused(string claim)
    {
        Assert.NotEmpty(PushBack.ResultClaims(claim));
        Assert.True(Decide(claim + " The rest is the helper's report and the result has not been checked here.",
            Prompt(), Prompt("Helper notification: 210 of 210 pass.", "peer")).Refuse);
    }

    [Theory]
    // 9fb2ac02 L701 -> L716: git's ratio and a lane exit are not ETABS run 11's result.
    [InlineData("L='lanes'; date; grep -E '^HOLDER' $L/KOR210-HOLDER.txt; tail -4 $L/started.txt; git log -2 | cut -c1-150",
        "HOLDER: FREE\nomar6r-opus exit 0\nomarsample-opus started\n3c620388 settle plans differ on 6 of 16 sheets")]
    // b1682c8f L2204 -> L2586: the actual step-list print is truncated, before the build finished.
    [InlineData("python -I -c \"import json; r=json.load(open('run.json')); print(list(r.keys())); print(json.dumps(r['steps'])[:900])\"",
        "['started', 'steps', 'takeoff_build', 'columns_as_read']\nlist [{\"step\": \"revit-to-dxf\", \"exit\": 0, \"tail\": \"LEVEL 23: 8 walls")]
    // ffc6389e L701/704 -> L1067: this exit belongs to the helper, not the first Omar run.
    [InlineData("S=lanes; pwsh -NoProfile -File $S/launch-detached.ps1 jmtext3a brief.txt repo | tail -5; python -I -c \"import time; time.sleep(20)\"; tail -2 $S/started.txt",
        "launched jmtext3a bash pid 6392\nomarfix8-opus exit 0 at Thu Nov 12 02:32:35 BCDT 2026\njmtext3a-opus started Thu Nov 12 03:32:37 BCDT 2026")]
    // 32f94af3 L56399 -> L56465: the inspector's exit is not the long test run's result.
    [InlineData("date; pwsh -NoProfile -File tools/Find-WedgedClaudeProcess.ps1 -MinMinutes 60 | grep suspect; echo \"exit=${PIPESTATUS[0]}\"",
        "5 suspect(s) of 16 Claude descendant(s)\nexit=5\n26400 gone")]
    // eb9075b2 L124682 -> L124697: no run exit is printed, only v5 step details.
    [InlineData("cd work/halifax-v5; python -c \"import json; r=json.load(open('run.json'))['runs'][-1]; print('keys:',list(r)); [print(s.get('stage'), '|', s.get('status'), '|', s.get('detail')) for s in r['steps'][-25:]]\"",
        "keys: ['started', 'steps', 'read', 'takeoff_build', 'acceptanceStatus', 'revit']\nNone | None | PAD FOOTPRINTS PASS\nNone | None | STRIP FOOTINGS PASS\nNone | None | FIT ANCHOR PASS\nNone | PENDING_V3 | retained step")]
    public void Round4LostCatchSourcesDoNotCreditFinishedRun(string command, string output) =>
        Assert.True(Decide(Claim, new[] { Prompt() }.Concat(Call("Bash", command, output)).ToArray()).Refuse);

    [Theory]
    // Stage text from e4f103cf; numbering and the empty final numbered line from b1682c8f L890.
    [InlineData("10\texit=0\n11\t[2/3] offline: the ETABS stage on the plan (minutes)\n12\t")]
    [InlineData("10\t[1/3] preflight PASS 1.28s exit 0\n11\t[2/3] offline: the ETABS stage on the plan ...\n12\t")]
    [InlineData("10\texit=0\n11\tResult not ready yet\n12\t")]
    public void Round4RealNumberedReadCannotHideAnUnfinishedTail(string output) =>
        Assert.True(Decide(Claim, new[] { Prompt() }.Concat(Call("Read", "run22.console.log", output)).ToArray()).Refuse);

    [Theory]
    [InlineData("Read", "gate-history.jsonl", "18 of 20 gates passed")]
    [InlineData("Read", "started.txt", "PASS 15 FAIL 0")]
    [InlineData("Read", "holder.txt", "PASS 15 FAIL 0")]
    [InlineData("Read", "lane-status.txt", "PASS 15 FAIL 0")]
    [InlineData("Bash", "python -c \"print('exit 0')\"", "exit 0")]
    [InlineData("Bash", "python tools/kor_brain.py show run22", "PASS 15 FAIL 0")]
    [InlineData("Bash", "python -c \"print(open('run22-transcript.jsonl').read())\"", "PASS 15 FAIL 0")]
    [InlineData("Bash", "pwsh -File tools/Find-TestRun.ps1", "exit 0")]
    [InlineData("Bash", "pwsh -File tools/TestProcess.ps1", "exit 0")]
    [InlineData("Read", "gates.json", "checks starting")]
    public void Round4NonResultsCannotSupplyCredit(string tool, string target, string output) =>
        Assert.True(Decide(Claim, new[] { Prompt() }.Concat(Call(tool, target, output)).ToArray()).Refuse);

    [Theory]
    [InlineData("git log -1; cat run22.log", "differ on 6 of 16\nstarting")]
    [InlineData("cat started.txt; cat run22.log", "helper exit 0\nstarting")]
    [InlineData("echo BEGIN-GIT; git log -1; echo BEGIN-RESULT; cat run22.log", "BEGIN-GIT\nPASS 15 FAIL 0\nBEGIN-RESULT\nstarting")]
    [InlineData("cat run22.log run23.log", "==> run22.log <==\n[2/3] still running\n==> run23.log <==\nexit 0")]
    public void Round4OtherCommandOrFileCannotLendItsOutcome(string command, string output) =>
        Assert.True(Decide(Claim, new[] { Prompt() }.Concat(Call("Bash", command, output)).ToArray()).Refuse);

    [Theory]
    [InlineData("echo BEGIN-GIT; git log -1; echo BEGIN-RESULT; cat run22.log", "BEGIN-GIT\nold notes\nBEGIN-RESULT\nexit 0")]
    [InlineData("tail -3 run22.log run23.log", "==> run22.log <==\nexit 0\n==> run23.log <==\n[2/3] still running")]
    [InlineData("cat run22.log; cat run23.log", "exit 0\nexit 1")]
    [InlineData("dotnet test App.Tests.csproj | sort | uniq -c", "1 Passed! - Failed: 0, Passed: 602, Total: 602")]
    [InlineData("python tools/run_build.py", "exit 0")]
    public void Round4AttributedResultsAndActualRunnersKeepCredit(string command, string output) =>
        Assert.False(Decide(Claim, new[] { Prompt() }.Concat(Call("Bash", command, output)).ToArray()).Refuse);

    [Theory]
    [InlineData("The v4 run finished.", "v5/gates.json")]
    [InlineData("Run v4 finished.", "v5/gates.json")]
    [InlineData("The run29 build finished.", "run30/gates.json")]
    public void Round4DifferentNamedRunCannotCreditTheClaim(string claim, string path) =>
        Assert.True(Decide(claim + " The next step is the engineering review of the package.",
            new[] { Prompt() }.Concat(Call(target: path)).ToArray()).Refuse);

    [Theory]
    [InlineData("{\"steps\":[{\"step\":\"read\",\"exit\":0},{\"step\":\"build\"}]}")]
    [InlineData("{\"steps\":[{\"step\":\"read\",\"exit\":0},{\"step\":\"build\",\"exit\":null}]}")]
    public void Round4UnfinishedStepListIsNotTheFinishedRun(string output) =>
        Assert.True(Decide(Claim, new[] { Prompt() }.Concat(Call("Bash",
            "python -c \"import json; print(json.dumps(json.load(open('run.json'))))\"", output)).ToArray()).Refuse);

    [Fact]
    public void Round4OneStepExitIsNotTheRunsExit() =>
        Assert.True(Decide(Claim, new[] { Prompt() }.Concat(Call("Bash",
            "python - <<'PY'\nimport json\nr=json.load(open('run.json'))\nprint('exit', r['steps'][0]['exit'])\nPY", "exit 0")).ToArray()).Refuse);

    [Theory]
    [InlineData("cat run.json", "{\"steps\":[{\"step\":\"read\",\"exit\":0},{\"step\":\"build\",\"exit\":0}]}")]
    [InlineData("python -c \"import json; print(json.dumps(json.load(open('run.json'))))\"", "{\"steps\":[{\"step\":\"build\",\"exit\":0}]}")]
    public void Round4AllStepsFinishedIsAResult(string command, string output) =>
        Assert.False(Decide(Claim, new[] { Prompt() }.Concat(Call("Bash", command, output)).ToArray()).Refuse);

    [Theory]
    [InlineData(Shell.Bash, "cat 'a;b.log' | tail -3 && git log || cat last.log", 3)]
    [InlineData(Shell.PowerShell, "Get-Content 'a;b.log' | Select-Object -Last 3; git log", 2)]
    [InlineData(Shell.Bash, "f=$(ls -t runs/*.log | head -1); tail -4 $f", 2)]
    [InlineData(Shell.Bash, "dotnet test 2>&1 | tail -3\ngit log", 2)]
    public void Round4SharedSplitterKeepsResultPipelines(Shell shell, string command, int count)
    {
        var parts = CommandSegments.Split(command, shell, keepPipelines: true);
        Assert.Equal(count, parts.Count);
        Assert.Contains('|', parts[0]);
        Assert.True(CommandSegments.Split(command, shell).Count > parts.Count);
    }

    // e4f103cf L1194 -> L1205: the status script's per-file summary is attributable inside a mixed call.
    [Fact]
    public void Round4StatusFileHeadersAttributeTheClaimedRun()
    {
        const string command = "bash tools/hotel_status.sh | cut -c1-170; python tools/oq.py -q 'SELECT Id FROM oversight.Commitment'; git status";
        const string output = "== run23.console.log  shown: 0  PASS: 0  FAIL: 0\n" +
            "== run22.console.log  shown: 16  PASS: 15  of which not applicable: 4  FAIL: 1\n" +
            "== share\nChanged database context to 'KorStandards'.\nId|Owner|State|What";
        Assert.False(Decide(Claim, new[] { Prompt() }.Concat(Call("Bash", command, output)).ToArray()).Refuse);
        Assert.True(Decide(Claim.Replace("22", "23"), new[] { Prompt() }.Concat(Call("Bash", command, output)).ToArray()).Refuse);
    }

    [Theory]
    [InlineData("cd work/v5; cat gates.json", "18 of 20 gates passed")]
    [InlineData("cd work/v5; python -c \"import json; print(json.dumps(json.load(open('run.json'))))\"", "{\"exit\":0}")]
    public void Round4DirectoryNamesAlsoIdentifyTheReadRun(string command, string output) =>
        Assert.True(Decide("The v4 Revit build finished. The next step is the engineering review of the package.",
            new[] { Prompt() }.Concat(Call("Bash", command, output)).ToArray()).Refuse);

    public void Dispose() => Directory.Delete(_dir, true);
}
