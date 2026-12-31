using System.Diagnostics;
using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>Real machine rows and events, always in rollback-only units. Covers atomic take/free, audit and two-connection
/// contention. Does not start Revit or ETABS; a manual run bypassing take is a same-class miss. No test commits.</summary>
[Collection(LiveDb.Name)]
public sealed class MachineLockLiveTests
{
    private static object Store(BrainDb db) => Activator.CreateInstance(MachineFixture.Api("SqlMachineLockStore"), db)!;
    private static string Session() => "machine-test-" + Guid.NewGuid().ToString("N");
    private static int Events(BrainDb db, string session)
    {
        using var c = db.Command("SELECT COUNT(*) FROM brain.Event WHERE Kind='gate' AND Outcome LIKE 'machine-%' AND Session=@s");
        c.Parameters.AddWithValue("@s", session);
        return (int)c.ExecuteScalar()!;
    }
    private static void WhollyFree(BrainDb db)
    {
        using var c = db.Command("SELECT COUNT(*) FROM brain.MachineLock WHERE Machine='KOR-302N' AND Holder IS NULL AND HolderSession IS NULL AND Purpose IS NULL AND TakenAtUtc IS NULL AND TakenBy IS NULL");
        Assert.Equal(1, (int)c.ExecuteScalar()!);
    }
    private static void NothingKept(string session)
    {
        using var db = BrainDb.OpenRead(KorStandardsConnection.Login.Brain, snapshot: true);
        WhollyFree(db); Assert.Equal(0, Events(db, session));
    }

    private static StoredEvent Newest(BrainDb db, string session)
    {
        using var c = db.Command("SELECT MAX(Id) FROM brain.Event WHERE Session=@s AND Kind=N'gate'");
        c.Parameters.AddWithValue("@s", session);
        return BrainStore.EventById((int)c.ExecuteScalar()!, db)!;
    }

    [Fact]
    public void TakeSecondTakeAndFreeShareTheCallerUnitAndLeaveNothing()
    {
        var session = Session();
        using (var db = BrainDb.OpenRolledBack())
        {
            WhollyFree(db);
            var f = new MachineFixture(Store(db));
            Assert.Equal(0, f.Call("Take", "KOR-302N", "test lane", "test purpose", session, "test user", 0).Exit);
            using (var c = db.Command("SELECT Holder,HolderSession,Purpose,TakenAtUtc,TakenBy FROM brain.MachineLock WHERE Machine='KOR-302N'"))
            using (var r = c.ExecuteReader())
            {
                Assert.True(r.Read()); Assert.Equal("test lane", r.GetString(0)); Assert.Equal(session, r.GetString(1));
                Assert.Equal("test purpose", r.GetString(2)); Assert.False(r.IsDBNull(3)); Assert.Equal("test user", r.GetString(4));
            }
            var take = Newest(db, session);
            Assert.Equal("machine-take", take.Outcome); Assert.Equal("machine KOR-302N", take.Ref);
            Assert.Equal(1, Events(db, session));
            using (var observer = BrainDb.OpenRead(KorStandardsConnection.Login.Brain, snapshot: true))
            { WhollyFree(observer); Assert.Equal(0, Events(observer, session)); }
            Assert.Equal(4, f.Call("Take", "KOR-302N", "other", "other", "other", "other", 0).Exit);
            Assert.Equal(1, Events(db, session));
            Assert.Contains("test lane", f.Call("Show", "KOR-302N").Text);
            Assert.Equal(4, f.Call("Free", "KOR-302N", "wrong", null, false, null, "test user", session).Exit);
            Assert.Equal(0, f.Call("Free", "KOR-302N", "test purpose", null, false, null, "test user", session).Exit);
            WhollyFree(db); Assert.Equal(2, Events(db, session));
            var freed = Newest(db, session);
            Assert.Equal("machine-free", freed.Outcome);
            using var detail = JsonDocument.Parse(freed.Detail!);
            Assert.Equal("test lane", detail.RootElement.GetProperty("holder").GetString());
            Assert.False(detail.RootElement.GetProperty("forced").GetBoolean());
        }
        NothingKept(session);
    }

    [Fact]
    public void UnknownMachineIsExitTwoInsideRollbackOnlyUnit()
    {
        using var db = BrainDb.OpenRolledBack(); var session = Session();
        var f = new MachineFixture(Store(db));
        var r = f.Call("Take", "KOR-ABSENT-" + Guid.NewGuid().ToString("N"), "lane", "purpose", session, "user", 0);
        Assert.Equal(2, r.Exit); Assert.Contains("no machine", r.Text); Assert.Equal(0, Events(db, session));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExactKeysAndForceKeepTheRemovedOwnershipInTheEvent(bool force)
    {
        var session = Session();
        using (var db = BrainDb.OpenRolledBack())
        {
            WhollyFree(db); var f = new MachineFixture(Store(db));
            Assert.Equal(0, f.Call("Take", "KOR-302N", "original lane", "Exact set", session, "user", 0).Exit);
            foreach (var wrong in new[] { "exact set", "Exact set ", "Exact" })
                Assert.Equal(4, f.Call("Free", "KOR-302N", wrong, null, false, null, "user", session).Exit);
            Assert.Equal(4, f.Call("Free", "KOR-302N", null, session + " ", false, null, "user", session).Exit);
            Assert.Equal(1, Events(db, session));
            const string reason = "Confirmed that the original run has stopped.";
            Assert.Equal(0, f.Call("Free", "KOR-302N", null, force ? null : session, force,
                force ? reason : null, "user", session).Exit);
            WhollyFree(db); Assert.Equal(2, Events(db, session));
            var freed = Newest(db, session);
            using var detail = JsonDocument.Parse(freed.Detail!);
            Assert.Equal(force, detail.RootElement.GetProperty("forced").GetBoolean());
            Assert.Equal("original lane", detail.RootElement.GetProperty("holder").GetString());
            Assert.Equal("Exact set", detail.RootElement.GetProperty("purpose").GetString());
            if (force) Assert.Equal(reason, detail.RootElement.GetProperty("because").GetString());
        }
        NothingKept(session);
    }

    [Fact]
    public void TwoConnectionsCannotTakeTheSameRowAndBothRollBack()
    {
        var session = Session();
        // Open both before taking; only the bounded conflicting requests hold A's row lock.
        using (var a = BrainDb.OpenRolledBack())
        using (var b = BrainDb.OpenRolledBack())
        {
            a.SetLockTimeout(500); b.SetLockTimeout(500); WhollyFree(a);
            var fa = new MachineFixture(Store(a)); var sb = Store(b);
            var timer = Stopwatch.StartNew();
            Assert.Equal(0, fa.Call("Take", "KOR-302N", "race A", "race purpose", session, "user", 0).Exit);
            var e = Assert.Throws<SqlException>(() => MachineFixture.Invoke(sb, "Atomic", (Action)(() =>
                MachineFixture.Invoke(sb, "TryTake", "KOR-302N", "race B", "race B", session, "user"))));
            Assert.Equal(1222, e.Number);
            var output = new StringWriter(); var error = new StringWriter();
            var exit = Cli.Program.Run(new[] { "machine", "take", "--machine", "KOR-302N", "--holder", "race B",
                "--purpose", "race B", "--hook" }, () => null, output, error, "unused-machine-test-log", b);
            Assert.Equal(4, exit);
            Assert.Contains("NOT TAKEN", output.ToString() + error);
            Assert.Contains("lock", output.ToString() + error, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("TAKEN:", output.ToString());
            Assert.True(timer.Elapsed < TimeSpan.FromSeconds(2), "A held open for " + timer.Elapsed);
        }
        NothingKept(session);
    }

    [Fact]
    public void AtomicEventFailureRestoresTheMachineWithinTheCallerTransaction()
    {
        var session = Session();
        using (var db = BrainDb.OpenRolledBack())
        {
            WhollyFree(db); var store = Store(db);
            Assert.Throws<ArgumentException>(() => MachineFixture.Invoke(store, "Atomic", (Action)(() =>
            {
                Assert.NotNull(MachineFixture.Invoke(store, "TryTake", "KOR-302N", "lane", "purpose", session, "user"));
                // BrainStore must reject this event, after the row has changed, inside the same atomic scope.
                MachineFixture.Invoke(store, "InsertEvent", new BrainEvent("Framework", "invalid-kind", null, null,
                    "machine KOR-302N", "machine-take", "{}", "user", session));
            })));
            WhollyFree(db); Assert.Equal(0, Events(db, session));
        }
        NothingKept(session);
    }

    [Fact]
    public void CliTakeUsesCurrentSessionOrTerminalAndFreeBySession()
    {
        using var db = BrainDb.OpenRolledBack(); WhollyFree(db);
        var output = new StringWriter(); var error = new StringWriter();
        int Run(params string[] args) => Cli.Program.Run(args, () => null, output, error, "unused-machine-test-log", db);
        Assert.Equal(0, Run("machine", "take", "--machine", "KOR-302N", "--holder", "cli lane", "--purpose", "cli purpose"));
        var session = BrainStore.CurrentSession() ?? "terminal:" + Environment.UserName;
        using (var c = db.Command("SELECT HolderSession,TakenBy FROM brain.MachineLock WHERE Machine='KOR-302N'"))
        using (var r = c.ExecuteReader())
        { Assert.True(r.Read()); Assert.Equal(session, r.GetString(0)); Assert.Equal(Environment.UserName, r.GetString(1)); }
        Assert.Equal(0, Run("machine", "free", "--machine", "KOR-302N", "--session", session));
        Assert.Equal("", error.ToString()); WhollyFree(db);
    }
}
