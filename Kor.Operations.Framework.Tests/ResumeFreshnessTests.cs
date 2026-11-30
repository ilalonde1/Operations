using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Microsoft.Data.SqlClient;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.Framework.Tests;

/// <summary>Row 1560: real server-clock rows, exclusively in rollback-only transactions. Replay is offline.
/// The reflection bridges let this exact file compile and run red against 7713e44b, before the new seams exist.</summary>
[Collection(LiveDb.Name)]
public class ResumeFreshnessTests(ITestOutputHelper output)
{
    private const string Module = "zz-test-resume-freshness";
    private const string Stale = "kor capture-check: your resume";
    private static string Session() => "zz-resume-" + Guid.NewGuid().ToString("N");

    private static void Save(BrainDb db, string session, int minutes, string writer = "test kor state", string lane = Module)
    {
        using var c = db.Command("INSERT brain.LaneState (Lane, ResumeBlock, WrittenBy, Session, WrittenAtUtc) " +
            "VALUES (@m, 'resume test', @w, @s, DATEADD(minute, -@age, SYSDATETIMEOFFSET()));");
        c.Parameters.AddWithValue("@m", lane);
        c.Parameters.AddWithValue("@w", writer);
        c.Parameters.AddWithValue("@s", session);
        c.Parameters.AddWithValue("@age", minutes);
        c.ExecuteNonQuery();
    }

    private static void Start(BrainDb db, string session, int minutes)
    {
        using var c = db.Command("INSERT brain.Event (Module, Kind, Actor, Session, AtUtc) " +
            "VALUES (@m, 'session-start', 'test', @s, DATEADD(minute, -@age, SYSDATETIMEOFFSET()));");
        c.Parameters.AddWithValue("@m", Module);
        c.Parameters.AddWithValue("@s", session);
        c.Parameters.AddWithValue("@age", minutes);
        c.ExecuteNonQuery();
    }

    private static DateTimeOffset Now(BrainDb db)
    {
        using var c = db.Command("SELECT SYSDATETIMEOFFSET()");
        return (DateTimeOffset)c.ExecuteScalar()!;
    }

    private static TurnCapture.Turn Turn(BrainDb db, bool work = true, string entry = "cli") => new(
        new(1, Now(db).AddMinutes(-1), "human", null, "Status?", entry), null,
        Array.Empty<TurnCapture.ToolCall>(), Array.Empty<TurnCapture.Notification>(),
        work ? "The root cause was a missing input file." : "All quiet.", 2, 2);

    private static ClaudeCapture.HookInput Hook(string? session, bool active = false, string? transcript = "test.jsonl") =>
        ClaudeCapture.Parse(JsonSerializer.Serialize(new { session_id = session, transcript_path = transcript, stop_hook_active = active }));

    private static SessionCapture.Decision Check(BrainDb db, string session, bool work = true, string entry = "cli") =>
        SessionCapture.Check(db, Hook(session), Module, readTurn: _ => Turn(db, work, entry));

    private static void AssertStale(SessionCapture.Decision d, bool stale)
    {
        Assert.True(d.Block, d.Why);
        Assert.Equal(stale, d.Reason!.Contains(Stale, StringComparison.Ordinal));
        if (stale) Assert.Contains($"state --module \"{Module}\" --file <file>", d.Reason);
    }

    [Theory]
    [InlineData(16, true)]
    [InlineData(14, false)]
    public void SaveAgeAddsTheLineOnlyAfterFifteenMinutes(int age, bool stale)
    {
        using var db = BrainDb.OpenRolledBack();
        var s = Session();
        Save(db, s, age);
        var d = Check(db, s);
        AssertStale(d, stale);
        if (stale) Assert.Contains("last saved 16 min ago", d.Reason);
    }

    [Fact]
    public void NoWorkStaysSilentEvenWithASixtyMinuteOldResume()
    {
        using var db = BrainDb.OpenRolledBack();
        var s = Session();
        Save(db, s, 60);
        var d = Check(db, s, work: false);
        Assert.False(d.Block);
        Assert.Null(d.AskEventId);
        Assert.Null(d.Reason);
    }

    [Theory]
    [InlineData("test kor state", 0, false)]
    [InlineData("test kor state", 16, true)]
    [InlineData("test kor-brain", 1, false)]
    [InlineData("test kor-brain", 16, true)]
    public void NewestSaveOfThisSessionClearsThenAgesAgain(string writer, int age, bool stale)
    {
        using var db = BrainDb.OpenRolledBack();
        var s = Session();
        Save(db, s, 60);
        Save(db, s, age, writer, lane: Module + "-other"); // session, not module, owns the save
        AssertStale(Check(db, s), stale);
    }

    [Theory]
    [InlineData("cli")]
    [InlineData("sdk-cli")]
    public void CommitAndTurnShareOneBlockAndOneMarkerIncludingClaudePrint(string entry)
    {
        using var db = BrainDb.OpenRolledBack();
        var s = Session();
        Save(db, s, 16);
        BrainStore.Insert(new BrainEvent(Module, "commit", "test", new string('a', 40), "file.cs", null, null, "test", s), db);
        var d = Check(db, s, entry: entry);
        AssertStale(d, true);
        Assert.Equal(1, d.Reason!.Split(Stale).Length - 1);
        Assert.Single(BrainStore.SessionEventsSince(s, new[] { "capture-ask" }, Now(db).AddMinutes(-5), db));
        Assert.Equal(entry == "cli", d.TurnReasons!.Count > 0);
        Assert.Single(d.Commits);
    }

    [Fact]
    public void ContinuationWithoutTranscriptAndMissingSessionNeverTouchTheDatabase()
    {
        Assert.False(SessionCapture.Check(null!, Hook("s", active: true, transcript: null), Module).Block);
        Assert.False(SessionCapture.Check(null!, Hook(null), Module).Block);
        Assert.False(SessionCapture.Check(null!, Hook("s", active: true), Module, readTurn: _ => null).Block);
    }

    [Fact]
    public void ASecondStopAllowsDespiteTheStaleResume()
    {
        using var db = BrainDb.OpenRolledBack();
        var s = Session();
        Save(db, s, 16);
        AssertStale(Check(db, s), true);
        Assert.False(Check(db, s).Block);
        Assert.False(SessionCapture.Check(db, Hook(s, active: true), Module, readTurn: _ => Turn(db)).Block);
        Assert.Single(BrainStore.SessionEventsSince(s, new[] { "capture-ask" }, Now(db).AddMinutes(-5), db));
    }

    [Theory]
    [InlineData(16, true)]
    [InlineData(14, false)]
    [InlineData(-1, false)]
    public void NeverSavedUsesTheOldestSessionStartOrStaysSilent(int age, bool stale)
    {
        using var db = BrainDb.OpenRolledBack();
        var s = Session();
        if (age >= 0) { Start(db, s, age); Start(db, s, 1); }
        var d = Check(db, s);
        AssertStale(d, stale);
        if (stale) Assert.Contains("never saved, session started 16 min ago", d.Reason);
    }

    [Theory]
    [InlineData("test kor state TEST", false)]
    [InlineData("compaction abc", false)]
    [InlineData("test kor state", true)]
    public void TestCompactionAndOtherSessionSavesDoNotClearStaleness(string writer, bool otherSession)
    {
        using var db = BrainDb.OpenRolledBack();
        var s = Session();
        Save(db, s, 16);
        Save(db, otherSession ? Session() : s, 1, writer);
        AssertStale(Check(db, s), true);
    }

    [Fact]
    public void ARecordSuppressesTheTurnAskButDoesNotRefreshTheResumeForACommit()
    {
        using var db = BrainDb.OpenRolledBack();
        var s = Session();
        Save(db, s, 16);
        BrainStore.Insert(new BrainEvent(Module, "record", null, null, "test", null, null, "test", s), db);
        Assert.False(Check(db, s).Block);
        BrainStore.Insert(new BrainEvent(Module, "commit", "test", new string('b', 40), "file.cs", null, null, "test", s), db);
        var d = Check(db, s);
        AssertStale(d, true);
        Assert.Empty(d.TurnReasons!);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RealSqlFailureOrTimeoutKeepsTheBaseAskWritesItsMarkerAndLogs(bool timeout)
    {
        using var db = BrainDb.OpenRolledBack();
        var s = Session();
        Save(db, s, 16);
        var path = TurnCaptureTests.Write(TurnCaptureTests.User("Status?"), TurnCaptureTests.Say("The root cause was a missing input file."));
        var log = Path.ChangeExtension(path, ".log");
        var stdout = new StringWriter();
        var stdin = new Func<string?>(() => JsonSerializer.Serialize(new { session_id = s, transcript_path = path }));
        SqlException? fault = null;
        Func<string, BrainDb, (int AgeSeconds, bool NeverSaved)?> read = (_, sameDb) =>
        {
            Assert.Same(db, sameDb);
            using var cmd = sameDb.Command(timeout ? "WAITFOR DELAY '00:00:03'; SELECT 1" : "SELECT * FROM brain.zz_resume_missing_table", 1);
            try { cmd.ExecuteScalar(); }
            catch (SqlException e) { fault = e; throw; }
            throw new InvalidOperationException("the SQL fault did not happen");
        };
        try
        {
            var method = typeof(Program).GetMethod("CaptureCheck", BindingFlags.Static | BindingFlags.NonPublic)!;
            // Pre-fix method has no read seam: exercise the original verb and fail on the missing fault/log.
            if (method.GetParameters().Length == 7)
                method.Invoke(null, new object?[] { Program.Options.Parse(new[] { "capture-check", "--module", Module }), stdin, stdout, true, db, log, read });
            else
                Program.Run(new[] { "capture-check", "--module", Module, "--hook" }, stdin, stdout, new StringWriter(), log, db);
            Assert.NotNull(fault);
            Assert.Equal(timeout ? -2 : 208, fault.Number);
            using var state = db.Command("SELECT XACT_STATE()");
            Assert.Equal(1, Convert.ToInt32(state.ExecuteScalar()));
            var ask = Assert.Single(BrainStore.SessionEventsSince(s, new[] { "capture-ask" }, Now(db).AddMinutes(-5), db));
            var turn = TurnCapture.LastTurn(path)!;
            var expected = SessionCapture.Reason(Array.Empty<StoredEvent>(), s,
                TurnCapture.Evaluate(turn, TurnCapture.ForegroundRuns(turn)), Array.Empty<StoredEvent>(), ask.Id, Module);
            using var block = JsonDocument.Parse(stdout.ToString());
            Assert.Equal(expected, block.RootElement.GetProperty("reason").GetString());
            Assert.Contains("capture-check", File.ReadAllText(log));
            Assert.Contains("SqlException", File.ReadAllText(log));
        }
        finally { File.Delete(path); File.Delete(log); }
    }

    [Fact]
    public void RealFreshnessQueryUsesTheCallerRowsAndReportsItsTiming()
    {
        using var db = BrainDb.OpenRolledBack();
        var s = Session();
        Save(db, s, 16);
        var method = typeof(BrainStore).GetMethod("ResumeAge");
        Assert.NotNull(method);
        var read = (Func<string, BrainDb, (int AgeSeconds, bool NeverSaved)?>)method.CreateDelegate(typeof(Func<string, BrainDb, (int, bool)?>));
        var timings = new List<double>();
        for (var i = 0; i < 20; i++)
        {
            var watch = Stopwatch.StartNew();
            var age = read(s, db);
            timings.Add(watch.Elapsed.TotalMilliseconds);
            Assert.NotNull(age);
            Assert.InRange(age.Value.AgeSeconds, 960, 970);
            Assert.False(age.Value.NeverSaved);
        }
        timings.Sort();
        output.WriteLine($"ResumeAge: 20 reads, median {(timings[9] + timings[10]) / 2:F3} ms; min {timings[0]:F3}; max {timings[^1]:F3}");
    }

    private static string Stamp(string json, int minute)
    {
        var node = JsonNode.Parse(json)!;
        node["timestamp"] = new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero).AddMinutes(minute).ToString("O");
        return node.ToJsonString();
    }

    [Theory]
    [InlineData("kor state --module x --file x", "saved", false, false)]
    [InlineData("python tools/kor_brain.py state --module x --file x", "Saved state #1", false, false)]
    [InlineData("kor state --module x --file x", "failed", true, true)]
    [InlineData("kor state --test --module x --file x", "saved", false, true)]
    [InlineData("echo 'kor state --file x'", "kor state --file x", false, true)]
    [InlineData("kor state --module x --file x", "Exit code 1", false, true)]
    public void ReplayCountsStaleAsksFromTranscriptTimeAndSuccessfulRealSaveCommands(string command, string result, bool failed, bool stale)
    {
        var path = TurnCaptureTests.Write(Stamp(TurnCaptureTests.User("Status?"), 0), Stamp(TurnCaptureTests.Say("Quiet."), 0),
            Stamp(TurnCaptureTests.User("Status?"), 16), Stamp(TurnCaptureTests.Tool("save", command), 16),
            Stamp(TurnCaptureTests.Result("save", result, failed), 16), Stamp(TurnCaptureTests.Say("The root cause was a missing input file."), 17));
        try
        {
            var stdout = new StringWriter();
            Assert.Equal(0, Program.Run(new[] { "capture-check", "--replay", path }, stdout, new StringWriter()));
            var lines = stdout.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            using var row = JsonDocument.Parse(lines[1]);
            Assert.True(row.RootElement.GetProperty("asks").GetBoolean());
            Assert.True(row.RootElement.TryGetProperty("resume_stale", out var value), "replay lacks the freshness count");
            Assert.Equal(stale, value.GetBoolean());
            Assert.Contains($"stale resume { (stale ? 1 : 0) }", lines[^1]);
        }
        finally { File.Delete(path); }
    }
}
