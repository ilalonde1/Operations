using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Whole;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Row 2318 (B6) round 2, review 6998: the live Stop hook's rule-6 control flow through <c>kor recall --hook --push-back</c>.
/// COVERS: the tail read grows past 256 KB to find the turn's prompt; a whole file with only peer prompts is not logged as a cut
/// read; a cut read is reported as cut; a short question with no stop is not judged live (the ee96514e length gate); a short "Done."
/// after a stop, 300 KB into the turn, is refused naming the row (live board, SELECT only: row 2090 quotes Ian's 'Yes').
/// DOES NOT COVER: the timing (measured, see the B6 progress file); a lookup fault's log line (PushBackUndoneCheckpointTests covers
/// Decide's fault sink). SAME-CLASS MISS: a turn whose prompt sits more than 8 MB back is judged on the tail alone.
/// </summary>
[Collection(LiveDb.Name)]
public sealed class PushBackUndoneHookTests : IDisposable
{
    private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "undone-hook-" + Guid.NewGuid().ToString("N"));
    private readonly string? _oldIndex = Environment.GetEnvironmentVariable("KOR_RECALL_INDEX");

    public PushBackUndoneHookTests()
    {
        Directory.CreateDirectory(_dir);
        var index = Path.Combine(_dir, "index.txt");
        Kor.Operations.Framework.Recall.BrainRecall.Save(new Kor.Operations.Framework.Recall.BrainRecall.Index { BuiltUtc = DateTime.UtcNow }, index);
        Environment.SetEnvironmentVariable("KOR_RECALL_INDEX", index);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("KOR_RECALL_INDEX", _oldIndex);
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static string Prompt(string text, string? origin = null) => JsonSerializer.Serialize(new { type = "user",
        timestamp = DateTimeOffset.UtcNow.ToString("O"), origin = origin is null ? null : new { kind = origin }, message = new { content = text } });
    private static string Said(string text) => JsonSerializer.Serialize(new { type = "assistant", message = new { content = new[] { new { type = "text", text } } } });
    private static string[] Send(string message)
    {
        var id = Guid.NewGuid().ToString("N");
        return new[]
        {
            JsonSerializer.Serialize(new { type = "assistant", message = new { content = new[] { new { type = "tool_use", id, name = "SendMessage", input = new { to = "helper-x", message } } } } }),
            JsonSerializer.Serialize(new { type = "user", message = new { content = new[] { new { type = "tool_result", tool_use_id = id, content = "Message sent" } } } }),
        };
    }
    private static IEnumerable<string> Padding(int kb) => Enumerable.Range(0, kb).Select(i => Said($"Working, step {i}. " + new string('x', 1000)));

    private (string Output, string? Log) Hook(string reply, IEnumerable<string> lines)
    {
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".jsonl");
        File.WriteAllLines(path, lines.Append(Said(reply)));
        var payload = JsonSerializer.Serialize(new { hook_event_name = "Stop", session_id = "zz-test-" + Guid.NewGuid().ToString("N"),
            transcript_path = path, last_assistant_message = reply, stop_hook_active = false });
        var output = new StringWriter();
        var log = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".log");
        Assert.Equal(0, Program.Run(new[] { "recall", "--hook", "--push-back" }, () => payload, output, new StringWriter(), log));
        return (output.ToString(), File.Exists(log) ? File.ReadAllText(log) : null);
    }

    [Fact]
    public void TheTailGrowsPast256KbToFindTheTurnsPrompt()
    {
        var path = Path.Combine(_dir, "grow.jsonl");
        File.WriteAllLines(path, new[] { Prompt("Work row 8101.") }.Concat(Padding(600)));
        var (events, cut) = Program.TurnTail(path);
        Assert.Contains(events, e => e.Kind == WholeKind.Prompt && e.Tool == "human");
        Assert.False(cut);   // the 2 MB read reached the start of a 600 KB file
    }

    [Fact]
    public void ACutReadIsReportedAsCut()
    {
        var path = Path.Combine(_dir, "big.jsonl");
        File.WriteAllLines(path, new[] { Prompt("Work row 8101.") }.Concat(Padding(9 * 1024)));
        var (events, cut) = Program.TurnTail(path);
        Assert.True(cut);
        Assert.DoesNotContain(events, e => e.Kind == WholeKind.Prompt && e.Tool == "human");
    }

    [Fact]
    public void AWholeFileWithOnlyPeerPromptsIsNotLogged() =>
        Assert.Null(Hook("Done.", new[] { Prompt("Another Claude session sent a message: carry on.", "peer") }).Log);

    [Fact]
    public void AShortQuestionWithNoStopIsNotJudgedLive()
    {
        var (output, log) = Hook("Is the drift limit 2.5% for Rd 4.0?", new[] { Prompt("Check the drift.") });
        Assert.Equal("", output);
        Assert.Null(log);
    }

    [Fact]
    public void LiveAShortDoneAfterAStopDeepInTheTurnIsRefusedNamingTheRow()
    {
        var lines = new[] { Prompt("Get JM's package done first.") }.Concat(Padding(300))
            .Concat(Send("For 302N-RUNNER. OverLORD STOP now. Board row 2090 carries the rest."));
        var (output, log) = Hook("Done.", lines);
        Assert.Null(log);
        Assert.Contains("\"decision\":\"block\"", output);
        Assert.Contains("row 2090", output);
    }
}
