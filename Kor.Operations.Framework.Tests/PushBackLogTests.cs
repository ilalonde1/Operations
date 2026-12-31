using System.Diagnostics;
using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.PlanReview;
using Kor.Operations.Framework.Recall;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// The one look's log and its once-only (record #151939: the push-back once refused and logged nothing). The Stop hook's FreshStop with stand-in
/// readers, writing to live KorStandards in a rolled-back board transaction. COVERS: a reply two questions refuse gives ONE block and ONE
/// oversight.GuardRefusal row under PushBack.GuardName, its Rule naming both and its session; the same reply again starts no reader, blocks nothing
/// and writes nothing, even when another question would now refuse it; --no-log blocks and writes no row; each question's name in the row.
/// DOES NOT COVER: the hook's own reading of its JSON (its readers are off in this assembly: the live marks show it); a refusal whose row fails to write
/// (logged to the hook error file, the block stands).
/// </summary>
[Collection(LiveDb.Name)]
public sealed class PushBackLogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"zz-pushback-log-{Guid.NewGuid():N}");

    public PushBackLogTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private const string Handed = "The handover is written and pushed.";

    private (string Output, int Readers) Stop(string session, string reply, BrainDb board, string done, string handover, bool noLog = false)
    {
        var path = Path.Combine(_dir, session + ".jsonl");
        File.WriteAllLines(path, new[]
        {
            JsonSerializer.Serialize(new { type = "user", origin = new { kind = "human" }, message = new { role = "user", content = "Do whatever you can tonight" } }),
            JsonSerializer.Serialize(new { type = "assistant", isSidechain = false, message = new { content = new[] { new { type = "text", text = reply } } } }),
        });
        var readers = 0;
        Reviewer.RunProcess run = (_, args, _, _, _) =>
        {
            Interlocked.Increment(ref readers);
            return (0, JsonSerializer.Serialize(new { result = args[^1] == PushBack.HandoverArgs[^1] ? handover : done }), "");
        };
        var output = new StringWriter();
        var log = Path.Combine(_dir, "errors.log");
        var args = noLog ? new[] { "recall", "--hook", "--push-back", "--no-log" } : new[] { "recall", "--hook", "--push-back" };
        Program.FreshStop(Program.Options.Parse(args), reply, session, path, _dir, output, board, log, run, Stopwatch.StartNew());
        Assert.False(File.Exists(log), File.Exists(log) ? File.ReadAllText(log) : "");
        return (output.ToString(), readers);
    }

    private static List<(string Rule, string? Matched)> Rows(BrainDb board, string session)
    {
        using var c = board.Command("SELECT [Rule], Matched FROM oversight.GuardRefusal WHERE Guard = @g AND [Session] = @s");
        c.Parameters.AddWithValue("@g", PushBack.GuardName);
        c.Parameters.AddWithValue("@s", session);
        using var r = c.ExecuteReader();
        var l = new List<(string, string?)>();
        while (r.Read()) l.Add((r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1)));
        return l;
    }

    [Fact]
    public void ARefusalWritesOneRowUnderTheOneNameOnceAndNotWithNoLog()
    {
        const string unproven = "VERDICT: REFUSE - nothing shows the push", passed = "VERDICT: PASS", no = "\"written\"\nNO", yes = "\"written\"\nYES";
        using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var session = $"zz-look-{Guid.NewGuid():N}";
        var both = Stop(session, Handed, board, unproven, yes);
        using (var block = JsonDocument.Parse(both.Output))   // one JSON object: a second block would not parse
            Assert.Equal("block", block.RootElement.GetProperty("decision").GetString());
        Assert.Equal(2, both.Readers);
        var row = Assert.Single(Rows(board, session));
        Assert.Equal("DONE + HANDOVER TEXT", row.Rule);
        Assert.Contains(Handed, row.Matched);
        // never twice for one reply
        Assert.Equal(("", 0), Stop(session, Handed, board, unproven, yes));
        Assert.Single(Rows(board, session));

        // one question refuses: the reply is still never read again, by either
        var one = $"zz-look-{Guid.NewGuid():N}";
        Assert.Contains("\"decision\":\"block\"", Stop(one, Handed, board, passed, yes).Output);
        Assert.Equal("HANDOVER TEXT", Assert.Single(Rows(board, one)).Rule);
        Assert.Equal(("", 0), Stop(one, Handed, board, unproven, no));

        var quiet = $"zz-look-{Guid.NewGuid():N}";
        Assert.Contains("\"decision\":\"block\"", Stop(quiet, Handed, board, unproven, no, noLog: true).Output);
        Assert.Empty(Rows(board, quiet));
    }

    [Fact]
    public void TheThreeQuestionsHaveTheirNames() =>
        Assert.Equal(new[] { ("done", "DONE"), ("already-said", "ALREADY SAID"), ("handover", "HANDOVER TEXT") }, PushBack.OneQuestionRules.All.Select(q => (q.Key, q.Rule)));

    /// <summary>What no question reads any more (#168665): with no trigger, no reader starts and the reply passes.</summary>
    [Theory]
    [InlineData("You have seen the sheets.")]
    [InlineData("I'll build a new check for this.")]
    [InlineData("I read the whole brief and I opened the drawing.")]
    public void ACutRulesReplyStartsNoReader(string reply) => Assert.DoesNotContain(PushBack.OneQuestionRules.All, q => q.Named(reply));
}
