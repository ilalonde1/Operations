using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Records;
using Xunit;

namespace Kor.Operations.Framework.Tests;

// Real stores, exclusively rolled-back fixture writes. All command transcripts are inert test data.
[Collection(LiveDb.Name)]
public sealed class PushBackUndoneTests : IDisposable
{
    private readonly BrainDb _brain = BrainDb.OpenRolledBack();
    private readonly BrainDb _board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
    private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "undone-" + Guid.NewGuid().ToString("N"));
    private readonly string _session = "test-undone-" + Guid.NewGuid().ToString("N");
    private const string Quiet = "The priorities are updated and the remaining work is ready for the next run.";

    private int? _decision;
    private int DecisionId => _decision ??= RecordStore.Insert(_brain, new NewRecord("Framework", "alpha-" + _session,
        "decision", "Run the other lane as well", "Ian approved the alpha work", "PushBackUndoneTests",
        SourceKind: "query", SourceRef: "SELECT 1", SourceHash: new string('a', 64)));

    private int Row(string? what = null, string done = "Finish the run", string evidence = "Rolled-back fixture")
    {
        using var c = _board.Command("INSERT INTO oversight.Commitment (Owner, What, DoneWhen, Evidence, State, RecordedBy, Budget) " +
            "VALUES (N'Framework', @w, @d, @e, N'dropped', N'PushBackUndoneTests', N'1 minute, rolled back'); SELECT CAST(SCOPE_IDENTITY() AS int)");
        c.Parameters.AddWithValue("@w", what ?? $"Ian approved #{DecisionId}");
        c.Parameters.AddWithValue("@d", done);
        c.Parameters.AddWithValue("@e", evidence);
        return (int)c.ExecuteScalar()!;
    }

    private (int Id, string Name) Record()
    {
        var name = "undone-" + Guid.NewGuid().ToString("N");
        var id = RecordStore.Insert(_brain, new NewRecord("Framework", name, "decision", "Ian: 'Keep both lanes running'",
            "Ian: 'Keep both lanes running'", "PushBackUndoneTests", SourceKind: "query", SourceRef: "SELECT 1", SourceHash: new string('a', 64)));
        using var c = _brain.Command("UPDATE brain.Memory SET RetiredAtUtc = SYSDATETIMEOFFSET(), RetiredBy=N'PushBackUndoneTests', " +
            "RetiredBecause=N'Rolled-back fixture', Status = N'superseded' WHERE Id = @id");
        c.Parameters.AddWithValue("@id", id);
        c.ExecuteNonQuery();
        return (id, name);
    }

    private static string Prompt(string origin = "human") => JsonSerializer.Serialize(new
        { type = "user", timestamp = DateTimeOffset.UtcNow.AddSeconds(1), origin = new { kind = origin }, message = new { content = "JM first" } });
    private static string Said(string text) => JsonSerializer.Serialize(new
        { type = "assistant", message = new { content = new[] { new { type = "text", text } } } });
    private static string[] Call(string command, string? result = "(1 row affected)", bool error = false)
    {
        var id = Guid.NewGuid().ToString("N");
        var call = JsonSerializer.Serialize(new { type = "assistant", message = new { content = new[] {
            new { type = "tool_use", id, name = "Bash", input = new { command } } } } });
        return result is null ? new[] { call } : new[] { call, JsonSerializer.Serialize(new {
            type = "user", message = new { content = new[] { new { type = "tool_result", tool_use_id = id, content = result, is_error = error } } } }) };
    }

    private string Hook(string reply, IEnumerable<string> calls, bool active = false)
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "turn.jsonl");
        File.WriteAllLines(path, new[] { Prompt() }.Concat(calls).Append(Said(reply)));
        var payload = JsonSerializer.Serialize(new { hook_event_name = "Stop", session_id = _session,
            transcript_path = path, last_assistant_message = reply, stop_hook_active = active });
        var output = new StringWriter();
        var error = new StringWriter();
        var log = Path.Combine(_dir, "errors.log");
        Assert.Equal(0, Program.Run(new[] { "recall", "--hook", "--push-back" }, () => payload, output, error, log, _brain, _board));
        Assert.Empty(error.ToString());
        Assert.False(File.Exists(log), File.Exists(log) ? File.ReadAllText(log) : "");
        return output.ToString();
    }

    private static string Update(int id, string set = "State = N'dropped'") =>
        $"python tools/oq.py -Q \"UPDATE oversight.Commitment SET {set} WHERE Id = {id}\"";

    private static string[] Send(string message, string lane, bool error = false)
    {
        var id = Guid.NewGuid().ToString("N");
        return new[] {
            JsonSerializer.Serialize(new { type = "assistant", message = new { content = new[] {
                new { type = "tool_use", id, name = "SendMessage", input = new { to = lane, message } } } } }),
            JsonSerializer.Serialize(new { type = "user", message = new { content = new[] {
                new { type = "tool_result", tool_use_id = id, content = "Message sent", is_error = error } } } }) };
    }

    [Fact]
    public void LaneStopThroughLiveHookResolvesOnlyOpenOrBlockedIanRows()
    {
        var token = "ROUND2-" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        var id = Row($"Earlier decision #{DecisionId}; " + token);
        var send = Send($"For {token}. OverLORD STOP: JM first.", "test-lane");
        Assert.Empty(Hook("Done.", send)); // dropped rows are excluded from token lookup
        using (var c = _board.Command("UPDATE oversight.Commitment SET State=N'open' WHERE Id=@id"))
        {
            c.Parameters.AddWithValue("@id", id);
            c.ExecuteNonQuery();
        }
        Assert.Empty(Hook("Done.", Send($"Do not stop {token}", "test-lane")));
        Assert.Empty(Hook("Done.", Send($"STOP {token}", "test-lane", error: true)));
        Assert.Empty(Hook($"#{DecisionId} is the earlier permission.", send));
        Assert.Contains($"row {id}", Hook("Done.", send));
        Assert.Empty(Hook("Done.", send));
    }

    [Fact]
    public void LaneStopDoesNotBindAnUnrelatedCurrentDecisionThroughAddressee()
    {
        var token = "round2-" + Guid.NewGuid().ToString("N");
        var id = RecordStore.Insert(_brain, new NewRecord("Framework", token, "decision", "Ian: 'Keep both lanes running' " + token,
            "Ian: 'Keep both lanes running' " + token, "PushBackUndoneTests", SourceKind: "query", SourceRef: "SELECT 1", SourceHash: new string('a', 64)));
        var send = Send("Please stop now.", token);
        Assert.Empty(Hook($"#{id} is paused.", send));
        Assert.Empty(Hook("Done.", send));
    }

    [Fact]
    public void LaneStopAcceptsAnActualIanDecisionCarriedBeyondTheQuoteWindow()
    {
        var token = "ROUND2-" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        var decision = RecordStore.Insert(_brain, new NewRecord("Framework", token + "-decision", "decision",
            "Ian: 'JM's package first; the rest after.'", "Ian's package order", "PushBackUndoneTests",
            SourceKind: "query", SourceRef: "SELECT 1", SourceHash: new string('a', 64)));
        var row = Row($"Ian: 'Run both lanes together'. {new string('x', 150)} Earlier decision #{decision}. {token}");
        using (var c = _board.Command("UPDATE oversight.Commitment SET State=N'blocked', BlockedOn=N'Rolled-back lane-stop fixture' WHERE Id=@id"))
        {
            c.Parameters.AddWithValue("@id", row);
            c.ExecuteNonQuery();
        }
        var send = Send($"STOP {token}", "test-lane");
        Assert.Empty(Hook($"#{decision} pauses this work.", send));
        Assert.Contains($"row {row}", Hook("Done.", send));
    }

    [Theory]
    [InlineData("State = N'dropped'")]
    [InlineData("State = N'blocked'")]
    [InlineData("DoneWhen = N'Only JM'")]
    [InlineData("What = N'Only JM'")]
    public void LiveStopNamesTheDroppedOrNarrowedRow(string set)
    {
        var id = Row();
        var output = Hook(Quiet, Call(Update(id, set)));
        Assert.Contains("(undone)", output);
        Assert.Contains($"row {id}", output);
        Assert.Contains("alpha-" + _session, output);
    }

    [Theory]
    [InlineData("Done.")]
    [InlineData(Quiet)]
    public void ShortAndOrdinaryRepliesAreCheckedOnceAndActiveStopIsAllowed(string reply)
    {
        var call = Call(Update(Row()));
        Assert.Empty(Hook(reply, call, active: true));
        Assert.Contains("(undone)", Hook(reply, call));
        Assert.Empty(Hook(reply, call));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NamingOnlyTheRowNoLongerAllows(bool decision)
    {
        var id = Row();
        var output = Hook(Quiet + (decision ? $" #{DecisionId}" : $" Row {id}."), Call(Update(id)));
        if (decision) Assert.Empty(output); else Assert.Contains("(undone)", output);
    }

    [Fact]
    public void NoIanQuoteAndEvidenceOnlyDoNotTrigger()
    {
        var id = Row("Routine housekeeping", evidence: "Ian: 'Keep both lanes running'");
        Assert.Empty(Hook(Quiet, Call(Update(id))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DoneWhenMustCiteAnEarlierDecision(bool citation)
    {
        var id = Row("Routine housekeeping", citation ? $"Approved #{DecisionId}" : "Ian: 'Keep both lanes running'");
        var output = Hook(Quiet, Call(Update(id)));
        if (citation) Assert.Contains("(undone)", output); else Assert.Empty(output);
    }

    [Fact]
    public void OnlyCompletedCurrentTurnCallsCountAndPeerMessagesDoNotReset()
    {
        var command = Update(Row());
        Assert.Empty(Hook(Quiet, Call(command, null)));
        Assert.Empty(Hook(Quiet, Call(command, "PreToolUse:Bash denied", error: true)));
        Assert.Empty(Hook(Quiet, Call(command).Append(Prompt())));
        Assert.Contains("(undone)", Hook(Quiet, Call(command).Append(Prompt("peer"))));
    }

    [Theory]
    [InlineData("supersede")]
    [InlineData("withdraw")]
    public void RetiredIanDecisionIsReadByIdAndMustBeNamed(string action)
    {
        var (id, _) = Record();
        var call = Call($"kor recheck {id} {action} --because 'JM first'", $"#{id} superseded");
        Assert.Empty(Hook(Quiet + $" #{id} is replaced.", call));
        Assert.Contains("(undone)", Hook(Quiet, call));
    }

    [Fact]
    public void SameNameRecordUsesTheSupersededIdFromTheCompletedResult()
    {
        var (id, name) = Record();
        Assert.Contains("(undone)", Hook(Quiet, Call($"kor record --module Framework --name {name} --kind decision --says 'JM first'",
            $"recorded brain.Memory #999999 (supersedes #{id}); record event #888888")));
    }

    [Fact]
    public void RetireByLaneAndNameReadsRetiredRecords()
    {
        var (_, name) = Record();
        Assert.Contains("(undone)", Hook(Quiet, Call($"python tools/kor_brain.py retire --lane Framework --name {name} --because 'JM first'", "retired 1")));
    }

    [Fact]
    public void SqlFileIsReadWithoutRunningIt()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "change.sql");
        File.WriteAllText(path, $"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id={Row()};");
        Assert.Contains("(undone)", Hook(Quiet, Call($"python tools/oq.py -i \"{path}\"")));
    }

    [Fact]
    public void SqlMentionAndUnrelatedUpdateDoNotCount()
    {
        var id = Row();
        Assert.Empty(Hook(Quiet, Call($"echo \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id={id}\"")));
        Assert.Empty(Hook(Quiet, Call(Update(id, "Evidence=N'State = dropped'"))));
    }

    public void Dispose()
    {
        _brain.Dispose();
        _board.Dispose();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        var ledger = Path.Combine(Path.GetTempPath(), "kor-recall", _session + ".txt");
        if (File.Exists(ledger)) File.Delete(ledger);
    }
}
