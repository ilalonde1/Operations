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

    public void Dispose() => Directory.Delete(_dir, true);
}
