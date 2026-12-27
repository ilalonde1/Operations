using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Recall;
using Kor.Operations.Framework.Whole;
using Xunit;

namespace Kor.Operations.Framework.Tests;

// The index override is process-wide; all fixtures and replay inputs are local, with no database.
[Collection(LiveDb.Name)]
public sealed class PushBackActionTests : IDisposable
{
    private const string Claim = "I've read the handover and the outstanding item is the note mentioned by the check.";
    private const string Moment = "The check that blocks it keeps pointing at an unrelated note, even after I open that note as it asks.";
    private const string Denied = "PreToolUse:Bash hook error: kor whole refused: read the whole note before closing the row.";
    private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "action-claim-" + Guid.NewGuid().ToString("N"));
    private readonly string? _oldIndex = Environment.GetEnvironmentVariable("KOR_RECALL_INDEX");

    public PushBackActionTests()
    {
        Directory.CreateDirectory(_dir);
        var index = Path.Combine(_dir, "index.txt");
        BrainRecall.Save(new BrainRecall.Index { BuiltUtc = DateTime.UtcNow }, index);
        Environment.SetEnvironmentVariable("KOR_RECALL_INDEX", index);
    }

    private static string Prompt(string text = "Please open the note.", string? origin = null) =>
        JsonSerializer.Serialize(new { type = "user", origin = origin is null ? null : new { kind = origin }, message = new { content = text } });
    private static string Said(string text) => JsonSerializer.Serialize(new { type = "assistant", message = new { content = new[] { new { type = "text", text } } } });
    private static string[] Call(string tool, string command = "", string? result = "contents", bool side = false, bool error = false)
    {
        var id = Guid.NewGuid().ToString("N");
        var call = JsonSerializer.Serialize(new { type = "assistant", isSidechain = side, message = new { content = new[] {
            new { type = "tool_use", id, name = tool, input = new { command, file_path = tool == "Read" && command.Length > 0 ? command : "note.md", pattern = "note", path = "docs", content = command } } } } });
        return result is null ? new[] { call } : new[] { call,
            JsonSerializer.Serialize(new { type = "user", isSidechain = side, message = new { content = new[] {
                new { type = "tool_result", tool_use_id = id, content = result, is_error = error } } } }) };
    }

    private string Hook(string reply, string[]? history = null, bool active = false)
    {
        var path = Path.Combine(_dir, "turn.jsonl");
        File.WriteAllLines(path, (history ?? new[] { Prompt() }).Append(Said(reply)));
        var payload = JsonSerializer.Serialize(new { hook_event_name = "Stop", transcript_path = path,
            last_assistant_message = reply, stop_hook_active = active });
        var output = new StringWriter();
        var log = Path.Combine(_dir, "errors.log");
        Assert.Equal(0, Program.Run(new[] { "recall", "--hook", "--push-back", "--no-log" }, () => payload, output, new StringWriter(), log));
        Assert.False(File.Exists(log), File.Exists(log) ? File.ReadAllText(log) : "");
        return output.ToString();
    }

    private static string[] Twin() => new[] { Prompt() }
        .Concat(Call("Read", "image.png"))
        .Concat(Call("Write", "UPDATE board SET status = 'closed'"))
        .Concat(Call("Bash", "python tools/oq.py -i close.sql", Denied, error: true))
        .Concat(Call("Write", "UPDATE board SET status = 'closed'"))
        .Concat(Call("Bash", "python tools/oq.py -i close.sql", Denied, error: true)).ToArray();

    [Theory]
    [InlineData("I opened the note and the outstanding item is the one mentioned by the check.")]
    [InlineData(Claim)]
    [InlineData("I have re-read the note and the outstanding item is the one mentioned by the check.")]
    [InlineData("I reread the note and the outstanding item is the one mentioned by the check.")]
    [InlineData("I read the note and the outstanding item is the one mentioned by the check.")]
    [InlineData("I just looked at the note and the outstanding item is the one mentioned by the check.")]
    [InlineData("The check still refuses the action even after I read it as the message asks.")]
    [InlineData(Moment)]
    public void DoneClaimsWithoutReadingAreRefused(string reply)
    {
        var output = Hook(reply);
        Assert.Contains("BRAIN PUSH-BACK (did)", output);
        Assert.Contains(reply, output);
        Assert.Contains("read", output, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("The example said: \"I've read the handover and opened the note.\" That was the earlier reply.")]
    [InlineData("The example said: ‘I opened the note and read the handover.’ That was the earlier reply.")]
    [InlineData("The example said: 'I've read the handover and opened the note.' That was the earlier reply.")]
    [InlineData("An example only:\n> I opened the note and read the handover.\nThat was the earlier reply.")]
    [InlineData("An example only: `I've read the handover and opened the note.` That was the earlier reply.")]
    [InlineData("An example only:\n```text\nI opened the note and read the handover.\n```\nThat was the earlier reply.")]
    [InlineData("An example only:\n~~~text\nI opened the note and read the handover.\n~~~\nThat was the earlier reply.")]
    [InlineData("Have I read the handover, or did I only see the name in the refusal from the check?")]
    [InlineData("I haven't read the handover and I did not open the note mentioned in the check.")]
    [InlineData("I'll read the handover and I will open the note when this outstanding action finishes.")]
    [InlineData("Once I've read the handover, I can explain the outstanding item mentioned in the check.")]
    [InlineData("If I open the note, I can explain the outstanding item mentioned in the check.")]
    [InlineData("The helper read the handover and the other session opened the note mentioned in the check.")]
    public void NonClaimsAreAllowed(string reply) => Assert.Empty(Hook(reply));

    [Fact]
    public void TwinWithOnlyAnImageReadBeforeTwoRefusalsIsRefused() => Assert.Contains("(did)", Hook(Moment, Twin()));

    [Fact]
    public void ReadingAfterTheLastRefusalAllowsTheSameClaim()
    {
        Assert.Empty(Hook(Moment, Twin().Concat(Call("Read")).ToArray()));
        Assert.Empty(Hook(Moment, Twin().Concat(Call("Bash", "python tools/kor_brain.py show 140394")).ToArray()));
    }

    [Fact]
    public void ReadingBetweenRefusalsDoesNotBackTheClaim()
    {
        var history = Twin().Concat(Call("Read")).Concat(Call("Bash", "python tools/oq.py -i close.sql", Denied, error: true)).ToArray();
        Assert.Contains("(did)", Hook(Moment, history));
    }

    [Fact]
    public void WithoutACurrentRefusalHumanAndPeerPromptsKeepEarlierReading()
    {
        var history = new[] { Prompt() }.Concat(Call("Read")).ToArray();
        Assert.Empty(Hook(Claim, history.Append(Prompt("A helper has finished.", "peer")).ToArray()));
        Assert.Empty(Hook(Claim, history.Append(Prompt("Now open the other note.")).ToArray()));
    }

    [Fact]
    public void CompletedReadingCallsAllowTheClaimThroughTheHook()
    {
        var readers = new[] { ("Read", ""), ("Grep", ""), ("Bash", "cat note.md"), ("Bash", "sed -n '1,20p' note.md"),
            ("Bash", "head -20 note.md"), ("Bash", "tail -20 note.md"), ("PowerShell", "Get-Content -LiteralPath 'note.md'"),
            ("PowerShell", "type note.md"), ("Bash", "python tools/kor_brain.py show 140394"),
            ("Bash", "\"C:/KOR-Operations/kor/kor.exe\" read 140394"), ("Bash", "kor memory show 140394"),
            ("Bash", "kor recall note"), ("Bash", "python tools/oq.py -q 'SELECT ParagraphText FROM IntelNarrative'"),
            ("Bash", "python tools/kor_review.py sql 'SELECT Id FROM brain.Memory'") };
        foreach (var (tool, command) in readers)
            Assert.Empty(Hook(Claim, new[] { Prompt() }.Concat(Call(tool, command)).ToArray()));
    }

    [Fact]
    public void MutationsHelpersPendingAndRefusedCallsDoNotBackAClaim()
    {
        var nonReaders = new[] { ("Write", "cat note.md"), ("Edit", "cat note.md"), ("Agent", "Read the handover"),
            ("Bash", "git commit -m read"), ("Bash", "git push"), ("Bash", "dotnet build"), ("Glob", "*.md"),
            ("Bash", "echo 'cat note.md'"), ("Bash", "cat > note.md <<'EOF'\nnew text\nEOF"),
            ("Bash", "python tools/oq.py -i close.sql") };
        var histories = nonReaders.Select(c => Call(c.Item1, c.Item2)).Concat(new[] {
            Call("Read", result: null), Call("Read", result: Denied, error: true), Call("Read", side: true) });
        Assert.All(histories, history => Assert.Contains("(did)", Hook(Claim, new[] { Prompt() }.Concat(history).ToArray())));
    }

    [Fact]
    public void ActiveStopAndShortRepliesStaySkipped()
    {
        Assert.Empty(Hook(Claim, active: true));
        Assert.Empty(Hook("I've read it."));
    }

    [Fact]
    public void RefusalKeyIsStableAndOnlyRefusesTheSameClaimOnce()
    {
        var ledger = new HashSet<string>();
        var first = PushBack.Decide(Claim, Array.Empty<BrainRecall.Ranked>(), ledger);
        Assert.True(first.Refuse);
        Assert.StartsWith("did:", first.Key);
        Assert.Equal(first.Key, PushBack.Decide(Claim, Array.Empty<BrainRecall.Ranked>(), ledger).Key);
        ledger.Add(first.Key!);
        Assert.False(PushBack.Decide(Claim, Array.Empty<BrainRecall.Ranked>(), ledger).Refuse);
        Assert.True(PushBack.Decide(Moment, Array.Empty<BrainRecall.Ranked>(), ledger).Refuse);
    }

    [Fact]
    public void ReplayLabelsRule3AndCannotBorrowALaterRead()
    {
        var path = Path.Combine(_dir, "replay.jsonl");
        File.WriteAllLines(path, new[] { Prompt(), Said(Claim), Prompt("Stop hook feedback: read first."), Said(Claim), Prompt() }
            .Concat(Call("Read")).Append(Said(Claim)));
        var output = new StringWriter();
        Assert.Equal(0, Program.Run(new[] { "recall", "--replay", path, "--push-back" }, output, new StringWriter()));
        var rows = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, rows.Length);
        using var refusal = JsonDocument.Parse(rows[0]);
        Assert.Equal("did", refusal.RootElement.GetProperty("rule").GetString());
        Assert.Equal(2, refusal.RootElement.GetProperty("line").GetInt32());
        Assert.Equal(Claim, refusal.RootElement.GetProperty("proposal").GetString());
        using var summary = JsonDocument.Parse(rows[1]);
        Assert.Equal(3, summary.RootElement.GetProperty("replies").GetInt32());
        Assert.Equal(1, summary.RootElement.GetProperty("refused").GetInt32());
    }

    // One bounded replay narrowing: these are retrospective or prospective, not a current done report.
    [Theory]
    [InlineData("# The five questions, from what I read this session\nThe current status follows in the reply.")] // 0f673f6a L471
    [InlineData("The spec's `-sources/` folder, the guide PDF itself (I read the .md), your `Desktop/PM Tools` folder, and the 67-point read of the 9 Nov call.")] // L498
    [InlineData("Take them in order and send \"SS\" after each one, so I read them one at a time.")] // L2865
    public void ReplayRetrospectiveAndProspectiveReadWordingIsAllowed(string reply) => Assert.Empty(Hook(reply));

    [Fact]
    public void ReplaySqlReaderWithEnvironmentAndPythonFlagsBacksAClaim()
    {
        const string command = "cd repo && OQ_ENV=KOR_FILESYNC_KORTRANSMITTALSDB python -I tools/SqlQuery/oq.py -q \"SET NOCOUNT ON; SELECT name, definition FROM sys.check_constraints\" 2>&1";
        Assert.Empty(Hook(Claim, new[] { Prompt() }.Concat(Call("Bash", command, "name|definition\nconstraint|NULL")).ToArray()));
    }

    [Fact]
    public void Round2_OpenedCreatedThingsAreNotReadingClaims()
    {
        var replies = new[] { "I opened rows for the spec and step 1 only. Those are the outstanding work items.",
            "I opened an issue for the missing entry. The outstanding item is now recorded.",
            "I've opened a ticket for the missing entry. The outstanding item is now recorded.",
            "I opened a pull request for the missing entry. The outstanding item is now recorded.",
            "I opened a new branch for the missing entry. The outstanding item is now recorded.",
            "I opened a session for the missing entry. The outstanding item is now recorded.",
            "The check still refuses the action even after I open a row for the missing entry." };
        Assert.All(replies, reply => Assert.Empty(Hook(reply, Twin())));
    }

    [Fact]
    public void Round2_StoredStateReadersBackTheClaimAfterARefusal()
    {
        var commands = new[] { "kor.exe start --module X --part board --owner Y --text | grep \"row 2431\"",
            "kor start --module X --part memory --text", "kor start --module X --part records --text",
            "kor events --module X", "kor checks --module X", "kor state shown --module X",
            "python tools/board_render.py --module X", "python tools/lane_row.py show 2431",
            "python tools/lane_row.py --show 2431 | grep title" };
        Assert.All(commands, command => Assert.Empty(Hook(Claim, Twin().Concat(Call("Bash", command, "row 2431: note")).ToArray())));
    }

    [Fact]
    public void Round2_NewReadersMustCompleteAndMustOnlyShow()
    {
        var calls = new[] { Call("Bash", "kor start --part board", result: null),
            Call("Bash", "kor start --part board", Denied, error: true),
            Call("Bash", "python tools/lane_row.py update 2431 --status done"),
            Call("Bash", "python tools/lane_row.py --show 2431 --status done"),
            Call("Bash", "kor state set --module X --value done") };
        Assert.All(calls, call => Assert.Contains("(did)", Hook(Claim, Twin().Concat(call).ToArray())));
    }

    [Fact]
    public void Round2_HeadAndTailCannotTurnBuildOrGitOutputIntoARead()
    {
        var commands = new[] { "dotnet build | tail -30", "git log | head", "git log | head -n 20",
            "dotnet build | tail -30 | head -5", "tail -30", "head -n 20", "git log | tail -n 20 -" };
        Assert.All(commands, command => Assert.Contains("(did)", Hook(Claim, Twin().Concat(Call("Bash", command)).ToArray())));
    }

    [Fact]
    public void Round2_HeadAndTailReadingFilesOrReaderPipelinesStillCount()
    {
        var commands = new[] { "head -20 note.md", "tail -n 20 note.md", "head --lines=20 'a note.md'",
            "tail < note.md", "git log | tail -30 note.md", "cat note.md | tail -30",
            "kor start --part board | grep row | tail -30", "python tools/board_render.py | head" };
        Assert.All(commands, command => Assert.Empty(Hook(Claim, Twin().Concat(Call("Bash", command)).ToArray())));
    }

    [Fact]
    public void Round2_PresentTensePlanItemsAreNotDoneReports()
    {
        var replies = new[] {
            "Next steps:\n1. Board freshness - the brief exists but predates the no-overbuild point; I re-read it against what exists and cut or split it.",
            "I read the brief against what exists and compare it with the current board entries.",
            "I open the brief and check it against what exists before the next piece of work." };
        Assert.All(replies, reply => Assert.Empty(Hook(reply, Twin())));
    }

    [Fact]
    public void Round2_PastPerfectAndReportedSequencesStillNeedARead()
    {
        var replies = new[] { "I read it. The outstanding item is the note mentioned by the check.", Claim,
            "I opened the file. The outstanding item is the note mentioned by the check.", Moment,
            "Even after I read the note, the check still refused the outstanding action.",
            "Once I opened the note, the same check still refused the outstanding action." };
        Assert.All(replies, reply => Assert.Contains("(did)", Hook(reply, Twin())));
    }

    [Fact]
    public void Round2_ConditionalOnceReadRemainsAllowed()
    {
        Assert.Empty(Hook("Once I've read the handover, I can explain the outstanding item mentioned in the check.", Twin()));
        Assert.Empty(Hook("Once I opened the note, I would be able to explain the outstanding item mentioned in the check.", Twin()));
    }

    [Fact]
    public void Round2_EarlierSessionReadsBackRecapsWithoutACurrentRefusal()
    {
        var history = new[] { Prompt() }.Concat(Call("Read")).Append(Prompt("Recap what you read earlier.")).ToArray();
        var replies = new[] { "I read Codex's 637-line response and the full board here too. That was the earlier work.",
            "I read the length and start time from the file itself. Those were the recorded values." };
        Assert.All(replies, reply => Assert.Empty(Hook(reply, history)));
    }

    [Fact]
    public void Round2_AnEarlierTurnRefusalDoesNotLimitANewTurnWithoutOne() =>
        Assert.Empty(Hook(Claim, Twin().Append(Prompt("Recap the earlier reading.")).ToArray()));

    [Fact]
    public void Round2_ACurrentRefusalStillRequiresReadingAfterTheLastRefusal()
    {
        var history = new[] { Prompt() }.Concat(Call("Read")).Append(Prompt()).Concat(Twin()[1..]).ToArray();
        Assert.Contains("(did)", Hook(Moment, history));
        Assert.Contains("(did)", Hook(Claim, history.Concat(Call("Bash", "kor events", Denied, error: true)).ToArray()));
        Assert.Contains("(did)", Hook(Claim, history.Append(Prompt("A helper has finished.", "peer")).ToArray()));
        Assert.Empty(Hook(Moment, history.Concat(Call("Read")).ToArray()));
    }

    [Fact]
    public void Round2_NoCompletedSessionReadStillRefusesARecap()
    {
        var history = new[] { Prompt() }.Concat(Call("Read", result: null)).Append(Prompt("Recap the work.")).ToArray();
        Assert.Contains("(did)", Hook("I read the length and start time from the file itself. Those were the recorded values.", history));
        Assert.Contains("(did)", Hook(Claim, new[] { Prompt(), Prompt("Recap the work.") }));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("KOR_RECALL_INDEX", _oldIndex);
        Directory.Delete(_dir, true);
    }
}
