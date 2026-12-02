using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Covers Board-login event/Evidence writes and CLI dispatch on the real tables, with before/after rollback read-back.
/// Does not test a production commit or launch Claude. Same-class miss: a killed launcher never records its exit.
/// </summary>
[Collection(LiveDb.Name)]
public sealed class LaneLiveTests(ITestOutputHelper log)
{
    private static (int Events, long Length) Counts(BrainDb db)
    {
        using var c = db.Command("SELECT (SELECT COUNT(*) FROM brain.Event WHERE Kind='gate' AND Outcome LIKE 'lane-%'), "
            + "(SELECT LEN(ISNULL(Evidence,N'')) FROM oversight.Commitment WHERE Id=2092)");
        using var r = c.ExecuteReader();
        Assert.True(r.Read());
        return (r.GetInt32(0), r.GetInt64(1));
    }

    [Fact]
    public void StartExitReadBackAsBoardInOneUnitAndRollbackLeavesNothing()
    {
        // Assert API before touching the database: this case is RED on the unchanged base too.
        var type = LaneFixture.Api("SqlLaneStore");
        var lane = "lane-live-" + Guid.NewGuid().ToString("N");
        (int Events, long Length) before;
        using (var db = BrainDb.OpenRead(KorStandardsConnection.Login.Board, snapshot: true)) before = Counts(db);
        log.WriteLine($"before: lane gate events={before.Events}; row 2092 Evidence length={before.Length}");
        int startId;
        int exitId;
        using (var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board))
        using (var f = new LaneFixture(Activator.CreateInstance(type, db)!))
        {
            f.CommitBrief();
            using var permission = db.Command("SELECT HAS_PERMS_BY_NAME('brain.Event','OBJECT','INSERT')");
            Assert.Equal(1, permission.ExecuteScalar());
            // Lock the existing open row; preserve its complete evidence, then compare exact appended lines.
            using var row = db.Command("SELECT State, ISNULL(Evidence,N'') FROM oversight.Commitment WITH (UPDLOCK,HOLDLOCK) WHERE Id=2092");
            string evidence;
            using (var reader = row.ExecuteReader())
            {
                Assert.True(reader.Read());
                Assert.DoesNotContain(reader.GetString(0), new[] { "done", "dropped" });
                evidence = reader.GetString(1);
            }
            (int Code, string Text) Run(params string[] args)
            {
                using var output = new StringWriter();
                using var error = new StringWriter();
                var code = Cli.Program.Run(args, () => null, output, error, Path.Combine(f.Root, "hook-errors.txt"), board: db);
                return (code, output.ToString() + error);
            }
            var started = Run("lane", "--hook", "start", "--name", lane, "--row", "2092", "--brief", f.Brief, "--cwd", f.Root);
            Assert.True(started.Code == 0, started.Text);
            Assert.Contains("RUNNING", Run("lane", "show", "--row", "2092").Text);
            var exited = Run("lane", "exit", "--name", lane, "--row", "2092", "--rc", "8");
            Assert.True(exited.Code == 0, exited.Text);
            using var events = db.Command("SELECT Id, Outcome, Detail FROM brain.Event WHERE Ref=@ref AND Kind='gate' ORDER BY Id");
            events.Parameters.AddWithValue("@ref", $"lane {lane} row 2092");
            using (var r = events.ExecuteReader())
            {
                Assert.True(r.Read()); startId = r.GetInt32(0);
                Assert.Equal("lane-started", r.GetString(1));
                using var start = JsonDocument.Parse(r.GetString(2));
                Assert.Equal(40, start.RootElement.GetProperty("brief").GetProperty("commit").GetString()!.Length);
                Assert.True(start.RootElement.GetProperty("pid").GetInt32() > 0);
                Assert.NotEqual(Environment.ProcessId, start.RootElement.GetProperty("pid").GetInt32());
                Assert.True(r.Read()); exitId = r.GetInt32(0);
                Assert.Equal("lane-exited", r.GetString(1));
                using var exit = JsonDocument.Parse(r.GetString(2));
                Assert.Equal(startId, exit.RootElement.GetProperty("startedEventId").GetInt32());
                Assert.False(r.Read());
            }
            using var read = db.Command("SELECT Evidence FROM oversight.Commitment WHERE Id=2092");
            var afterEvidence = (string)read.ExecuteScalar()!;
            Assert.StartsWith(evidence, afterEvidence);
            var appended = afterEvidence[evidence.Length..].TrimStart('\n').Split('\n');
            Assert.Equal(2, appended.Length);
            Assert.Contains($"lane {lane} started from", appended[0]);
            Assert.EndsWith($"(event #{startId})", appended[0]);
            Assert.EndsWith($"lane {lane} exited rc=8 (event #{exitId})", appended[1]);
            Assert.DoesNotContain(lane, Run("lane", "show", "--running").Text);
            log.WriteLine($"inside: events #{startId}, #{exitId}; two appended lines; {Counts(db)}");
        }
        using (var db = BrainDb.OpenRead(KorStandardsConnection.Login.Board, snapshot: true))
        {
            var after = Counts(db);
            log.WriteLine($"after: lane gate events={after.Events}; row 2092 Evidence length={after.Length}");
            Assert.Equal(before, after);
            Assert.Null(BrainStore.EventById(startId, db));
            Assert.Null(BrainStore.EventById(exitId, db));
        }
    }

    [Fact]
    public void EvidenceFailureRollsBackTheEventWithinTheCallersUnit()
    {
        using var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var store = Activator.CreateInstance(LaneFixture.Api("SqlLaneStore"), db)!;
        var reference = "lane rollback-" + Guid.NewGuid().ToString("N");
        var entry = new BrainEvent("Framework", "gate", null, null, reference, "lane-exited", "{}", "lane test");
        var exception = Assert.Throws<System.Reflection.TargetInvocationException>(() =>
            store.GetType().GetMethod("Record")!.Invoke(store, [entry, 2092, "invalid\nEvidence"]));
        Assert.IsType<ArgumentException>(exception.InnerException);
        using var c = db.Command("SELECT COUNT(*) FROM brain.Event WHERE Ref=@ref");
        c.Parameters.AddWithValue("@ref", reference);
        Assert.Equal(0, c.ExecuteScalar());
    }

    [Fact]
    public void ShowClosedDatabaseReturnsOneEvenWithHook()
    {
        using var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        db.Cn.Close();
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = Cli.Program.Run(["lane", "show", "--hook"], () => null, output, error,
            Path.Combine(BudgetStopTests.Repo(), "obj", "lane-errors.txt"), board: db);
        Assert.Equal(1, code);
        Assert.Equal("", output.ToString());
        Assert.Contains("connection", error.ToString(), StringComparison.OrdinalIgnoreCase);
    }
}
