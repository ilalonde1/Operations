using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Recall;
using Kor.Operations.Framework.Whole;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>RULE 5: outcome claims need a completed result read in this human turn, through Decide, Stop and replay.
/// Does not establish that the file belongs to the named run or that the claimed numbers agree with it.
/// Same-class miss: reading run 21's gate can still back a false report about run 22.</summary>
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
    public void ResultIdentityIsDeliberatelyNotMatched() =>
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

    public void Dispose() => Directory.Delete(_dir, true);
}
