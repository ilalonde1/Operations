using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Recall;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// D9 W8.3 (record #151939: kor recall --push-back refused and logged nothing; row 2318's live judging needs rows). The Stop hook,
/// driven with real hook JSON, a transcript on disk and a fixture index file, writing to live KorStandards in a rolled-back board
/// transaction. COVERS: a refusal writes ONE oversight.GuardRefusal row under PushBack.GuardName with its rule
/// (RULE 7 routed here) and session; the second Stop on the same reply (the ledger's once) writes none; --no-log writes none;
/// RuleOf names each rule's key prefix. DOES NOT COVER: rules 1-4 through the hook (their Decide paths are PushBack*Tests'; the
/// log line is the same for every key); a refusal whose row fails to write (logged to the hook error file, the block stands).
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

    private string Stop(string session, string reply, BrainDb board, bool noLog = false)
    {
        var path = Path.Combine(_dir, session + ".jsonl");
        File.WriteAllLines(path, new[]
        {
            JsonSerializer.Serialize(new { type = "user", message = new { content = "Do whatever you can tonight" } }),
            JsonSerializer.Serialize(new { type = "assistant", isSidechain = false, message = new { content = new[] { new { type = "text", text = reply } } } }),
        });
        var payload = JsonSerializer.Serialize(new { hook_event_name = "Stop", session_id = session, transcript_path = path, cwd = _dir,
                                                     last_assistant_message = reply, stop_hook_active = false });
        var output = new StringWriter();
        var log = Path.Combine(_dir, "errors.log");
        var args = noLog ? new[] { "recall", "--hook", "--push-back", "--no-log" } : new[] { "recall", "--hook", "--push-back" };
        Assert.Equal(0, Program.Run(args, () => payload, output, new StringWriter(), log, null, board));
        Assert.False(File.Exists(log), File.Exists(log) ? File.ReadAllText(log) : "");
        return output.ToString();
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
    public void ARefusalWritesOneRowUnderTheGuardNameOnceAndNotWithNoLog()
    {
        // the index from a one-row fixture file (KOR_RECALL_INDEX is process-wide: BrainRecallTests, RecallVariantTrapTests,
        // PushBackActionTests and PushBackSearchTests, its other users, share this LiveDb collection); no brain read, so the only
        // transaction is the board's
        var index = Path.Combine(_dir, "index.txt");
        BrainRecall.Save(new BrainRecall.Index
        {
            BuiltUtc = DateTime.UtcNow,
            Docs = new() { new("board row 1", 1, true, "open", "Framework", "", "an unrelated row", "", null) },
            Len = new[] { 3 }, AvgLen = 3,
            Postings = new() { ["unrelated"] = new() { (0, 1) } },
        }, index);
        var before = Environment.GetEnvironmentVariable("KOR_RECALL_INDEX");
        Environment.SetEnvironmentVariable("KOR_RECALL_INDEX", index);
        try
        {
            using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
            var session = $"zz-pushback-{Guid.NewGuid():N}";
            Assert.Contains("\"decision\":\"block\"", Stop(session, PushBackRoutedTests.JmDriftRdRo, board));
            var row = Assert.Single(Rows(board, session));
            Assert.Equal("RULE 7 routed", row.Rule);
            Assert.Contains("Engineer: Which reading do you want the report to use?", row.Matched);
            // the ledger refuses once per question set: the second Stop says nothing and writes nothing
            Assert.DoesNotContain("block", Stop(session, PushBackRoutedTests.JmDriftRdRo, board));
            Assert.Single(Rows(board, session));

            var quiet = $"zz-pushback-{Guid.NewGuid():N}";
            Assert.Contains("\"decision\":\"block\"", Stop(quiet, PushBackRoutedTests.JmDriftRdRo, board, noLog: true));
            Assert.Empty(Rows(board, quiet));
        }
        finally { Environment.SetEnvironmentVariable("KOR_RECALL_INDEX", before); }
    }

    [Theory]
    [InlineData("record:131858", "RULE 1 decided (record:131858)")]
    [InlineData("seen:ABCD", "RULE 2 seen")]
    [InlineData("did:ABCD", "RULE 3 did")]
    [InlineData("searched:ABCD", "RULE 4 searched")]
    [InlineData("routed:ABCD", "RULE 7 routed")]
    [InlineData("handover:ABCD", "RULE 9 handover text")]
    [InlineData("already-said:ABCD", "RULE 10 already said")]
    [InlineData("other", "push-back other")]
    [InlineData(null, "push-back (no key)")]
    public void EachRuleIsNamedByItsKey(string? key, string rule) => Assert.Equal(rule, PushBack.RuleOf(key));
}
