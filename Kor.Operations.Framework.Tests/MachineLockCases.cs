using System.Collections;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Executable contract on the pre-change assembly: missing API fails assertions, not compilation.
/// Covers ownership, audit, validation and bounded polling. Does not prove SQL locking; a store that lies about
/// its transaction would pass these cases (same-class miss); MachineLockLiveTests exercise the real adapter.
/// </summary>
public sealed class MachineLockCases
{
    [Fact]
    public void TakeFreeIsTakenWithOneGateEvent()
    {
        var f = new MachineFixture();
        var r = f.Take();
        Assert.Equal(0, r.Exit);
        Assert.Equal("TAKEN: KOR-302N by lane for set one", r.Text);
        var e = Assert.Single(f.Memory.Events);
        Assert.Equal("gate", e.Kind);
        Assert.Equal("machine-take", e.Outcome);
        Assert.Equal("machine KOR-302N", e.Ref);
        Assert.Equal("session-one", e.Session);
        using var detail = JsonDocument.Parse(e.Detail!);
        Assert.Equal("set one", detail.RootElement.GetProperty("purpose").GetString());
        Assert.Equal("lane", detail.RootElement.GetProperty("holder").GetString());
        Assert.Equal("session-one", detail.RootElement.GetProperty("session").GetString());
        Assert.Equal("user", MachineFixture.Get<string>(f.Memory.Row!, "TakenBy"));
    }

    [Fact]
    public void TakeHeldReportsOriginalHolderWithoutAnEventOrChange()
    {
        var f = new MachineFixture(); f.Take();
        var original = f.Memory.Row;
        var r = f.Take(holder: "other");
        Assert.Equal(4, r.Exit);
        Assert.Equal("HELD: KOR-302N by lane (session-one) for set one since 12:00 (0 min)", r.Text);
        Assert.Same(original, f.Memory.Row);
        Assert.Single(f.Memory.Events);
    }

    [Fact]
    public void HeldSinceIsPrintedInTheReadersLocalTimeNotUtc()
    {
        // second reader 1 Dec 22:16 BCDT: a live HELD line said "since 05:16" (UTC) - the office reads local time
        var f = new MachineFixture(); f.Take();
        f.Clock.Zone = TimeZoneInfo.CreateCustomTimeZone("BC-7", TimeSpan.FromHours(-7), "BC-7", "BC-7");
        var r = f.Take(holder: "other");
        Assert.Equal("HELD: KOR-302N by lane (session-one) for set one since 05:00 (0 min)", r.Text);
    }

    [Theory]
    [InlineData("set one", null)]
    [InlineData(null, "session-one")]
    public void MatchingPurposeOrSessionFreesAndRecordsRemovedHolder(string? purpose, string? session)
    {
        var f = new MachineFixture(); f.Take();
        var r = f.Free(purpose, session);
        Assert.Equal(0, r.Exit);
        Assert.Equal("FREED: KOR-302N", r.Text);
        Assert.Null(MachineFixture.Get<string?>(f.Memory.Row!, "Holder"));
        var e = f.Memory.Events.Last();
        Assert.Equal("machine-free", e.Outcome);
        using var d = JsonDocument.Parse(e.Detail!);
        Assert.False(d.RootElement.GetProperty("forced").GetBoolean());
        Assert.Equal("lane", d.RootElement.GetProperty("holder").GetString());
        Assert.Equal("set one", d.RootElement.GetProperty("purpose").GetString());
        Assert.Equal("session-one", d.RootElement.GetProperty("session").GetString());
    }

    [Theory]
    [InlineData("wrong", null)]
    [InlineData(null, "wrong")]
    public void WrongOwnershipKeyDoesNotFreeOrRecord(string? purpose, string? session)
    {
        var f = new MachineFixture(); f.Take();
        var original = f.Memory.Row;
        var r = f.Free(purpose, session);
        Assert.Equal(4, r.Exit);
        Assert.Contains("NOT FREED: KOR-302N is held by lane", r.Text);
        Assert.Same(original, f.Memory.Row);
        Assert.Single(f.Memory.Events);
    }

    [Fact]
    public void FreeWithoutAKeyIsUsageAndDoesNotTouchStore()
    {
        var f = new MachineFixture();
        Assert.Equal(2, f.Free().Exit);
        Assert.Equal(0, f.Memory.FreeCalls);
        Assert.Empty(f.Memory.Events);
    }

    [Fact]
    public void ForceWithTenCharacterReasonIsRefused()
    {
        var f = new MachineFixture(); f.Take();
        Assert.Equal(2, f.Free(force: true, because: "1234567890").Exit);
        Assert.Equal(0, f.Memory.FreeCalls);
        Assert.Single(f.Memory.Events);
    }

    [Fact]
    public void ForceWithReasonNamesRemovedHolderAndReason()
    {
        var f = new MachineFixture(); f.Take();
        const string reason = "The original runner has stopped.";
        Assert.Equal(0, f.Free(force: true, because: reason).Exit);
        using var d = JsonDocument.Parse(f.Memory.Events.Last().Detail!);
        Assert.True(d.RootElement.GetProperty("forced").GetBoolean());
        Assert.Equal("lane", d.RootElement.GetProperty("holder").GetString());
        Assert.Equal(reason, d.RootElement.GetProperty("because").GetString());
    }

    [Fact]
    public void AlreadyFreeDoesNotCreateAFreeEventEvenWithForce()
    {
        var f = new MachineFixture();
        Assert.Equal((4, "NOT FREED: KOR-302N is free"), f.Free("set one"));
        Assert.Equal(4, f.Free(force: true, because: "The original runner has stopped.").Exit);
        Assert.Empty(f.Memory.Events);
    }

    [Fact]
    public void ShowDatabaseErrorIsExitOneAndNeverFree()
    {
        var f = new MachineFixture(); f.Memory.ReadError = true;
        var r = f.Call("Show", (object?)null);
        Assert.Equal(1, r.Exit);
        Assert.Contains("database unavailable", r.Text);
        Assert.DoesNotContain("FREE", r.Text);
    }

    [Fact]
    public void ShowPrintsRunsAndHeldAgeWithoutExpiringTheHolder()
    {
        var f = new MachineFixture();
        Assert.Equal((0, "KOR-302N FREE - Revit"), f.Call("Show", (object?)null));
        f.Take(); f.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal((0, "KOR-302N HELD by lane (session-one) for set one since 12:00 (2880 min) - Revit"),
            f.Call("Show", "KOR-302N"));
        Assert.Equal(0, f.Memory.FreeCalls);
    }

    [Fact]
    public void WaitRetriesAtFifteenSecondsAndTakesAfterExternalFree()
    {
        var f = new MachineFixture(); f.Take();
        f.Clock.OnSleep = () => f.Memory.Row = MachineFixture.Row();
        var r = f.Take(holder: "next", wait: 30);
        Assert.Equal(0, r.Exit);
        Assert.Equal(new[] { TimeSpan.FromSeconds(15) }, f.Clock.Sleeps);
        Assert.Equal(3, f.Memory.TakeCalls);
        Assert.Equal(0, f.Memory.FreeCalls);
        Assert.Equal(2, f.Memory.Events.Count);
        Assert.False(f.Memory.InAtomic);
    }

    [Fact]
    public void WaitStopsAtDeadlineWithoutOversleepOrFree()
    {
        var f = new MachineFixture(); f.Take();
        var r = f.Take(wait: 20);
        Assert.Equal(4, r.Exit);
        Assert.Equal(new[] { TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(5) }, f.Clock.Sleeps);
        Assert.Equal(0, f.Memory.FreeCalls);
        Assert.Single(f.Memory.Events);
    }

    [Fact]
    public void AMachineFreedDuringTheFinalSleepIsStillTaken()
    {
        // review 4435: the loop returned HELD after the last sleep without one more take
        var f = new MachineFixture(); f.Take();
        var sleeps = 0;
        f.Clock.OnSleep = () => { if (++sleeps == 2) f.Memory.Row = MachineFixture.Row(); };
        var r = f.Take(holder: "next", wait: 20);
        Assert.Equal(0, r.Exit);
        Assert.Equal(new[] { TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(5) }, f.Clock.Sleeps);
        Assert.Equal(2, f.Memory.Events.Count);
    }

    [Fact]
    public void UnknownMachineIsUsageWithoutWaitingOrEvents()
    {
        var f = new MachineFixture(); f.Memory.Row = null;
        Assert.Equal((2, "no machine KOR-302N in brain.MachineLock"), f.Take(wait: 30));
        Assert.Empty(f.Clock.Sleeps);
        Assert.Empty(f.Memory.Events);
    }

    [Fact]
    public void EventFailureRollsBackTakeAndFree()
    {
        var f = new MachineFixture(); f.Memory.EventError = true;
        Assert.Equal(1, f.Take().Exit);
        Assert.Null(MachineFixture.Get<string?>(f.Memory.Row!, "Holder"));
        f.Memory.EventError = false; f.Take(); f.Memory.EventError = true;
        Assert.Equal(1, f.Free("set one").Exit);
        Assert.Equal("lane", MachineFixture.Get<string>(f.Memory.Row!, "Holder"));
        Assert.Single(f.Memory.Events);
    }

    [Theory]
    [InlineData("", "set one", "session-one", "user", 0)]
    [InlineData("lane", " ", "session-one", "user", 0)]
    [InlineData("lane", "set one", "", "user", 0)]
    [InlineData("lane", "set one", "session-one", "", 0)]
    [InlineData("lane", "set one", "session-one", "user", -1)]
    public void InvalidTakeDoesNotReachStore(string holder, string purpose, string session, string user, int wait)
    {
        var f = new MachineFixture();
        Assert.Equal(2, f.Call("Take", "KOR-302N", holder, purpose, session, user, wait).Exit);
        Assert.Equal(0, f.Memory.TakeCalls);
    }
}

/// <summary>Reflection bridge keeps commit A runnable at the old production code. Does not type-check the new API;
/// a same-class miss is a public member that exists but is unused by these calls.</summary>
internal sealed class MachineFixture
{
    public MachineMemory Memory { get; }
    public MachineClock Clock { get; } = new();
    private readonly object service;
    public MachineFixture(object? store = null)
    {
        Memory = (MachineMemory)DispatchProxy.Create(Api("IMachineLockStore"), typeof(MachineMemory));
        Memory.Row = Row(); Memory.Clock = Clock;
        Clock.BeforeSleep = () => Assert.False(Memory.InAtomic);
        service = Activator.CreateInstance(Api("MachineLockService"), store ?? Memory, Clock, (Action<TimeSpan>)Clock.Sleep)!;
    }
    public static Type Api(string name) => typeof(BrainDb).Assembly.GetType("Kor.Operations.Framework.Machines." + name)
        ?? throw new Xunit.Sdk.XunitException("Missing machine-lock API: " + name);
    public static T Get<T>(object row, string property) => (T)row.GetType().GetProperty(property)!.GetValue(row)!;
    public static object Row(string? holder = null, string? purpose = null, string? session = null,
        DateTimeOffset? at = null, string? by = null) => Activator.CreateInstance(Api("MachineLockRow"),
            "KOR-302N", "Revit", holder, session, purpose, at, by)!;
    public static object? Invoke(object target, string method, params object?[] args)
    {
        try { return target.GetType().GetMethod(method)!.Invoke(target, args); }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    }
    public (int Exit, string Text) Call(string method, params object?[] args)
    {
        var r = Invoke(service, method, args)!;
        return (Get<int>(r, "Exit"), string.Join("\n", Get<IReadOnlyList<string>>(r, "Lines")));
    }
    public (int Exit, string Text) Take(string holder = "lane", int wait = 0) =>
        Call("Take", "KOR-302N", holder, "set one", "session-one", "user", wait);
    public (int Exit, string Text) Free(string? purpose = null, string? session = null, bool force = false, string? because = null) =>
        Call("Free", "KOR-302N", purpose, session, force, because, "freer", "free-session");
}

/// <summary>In-memory store models atomic mutations and rollback, not service rules. Does not model SQL isolation;
/// a collation mismatch is a same-class fault it can miss and needs live cases.</summary>
public class MachineMemory : DispatchProxy
{
    public object? Row;
    public MachineClock Clock = null!;
    public readonly List<BrainEvent> Events = new();
    public bool ReadError, EventError, InAtomic;
    public int TakeCalls, FreeCalls;
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        var a = args!;
        switch (method!.Name)
        {
            case "Atomic":
                var before = Row; var count = Events.Count; InAtomic = true;
                try { ((Action)a[0]!)(); }
                catch { Row = before; Events.RemoveRange(count, Events.Count - count); throw; }
                finally { InAtomic = false; }
                return null;
            case "Read":
                if (ReadError) throw new InvalidOperationException("database unavailable");
                var rows = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(MachineFixture.Api("MachineLockRow")))!;
                if (Row is not null && (a[0] is null || (string)a[0]! == "KOR-302N")) rows.Add(Row);
                return rows;
            case "TryTake":
                Assert.True(InAtomic); TakeCalls++;
                if (Row is null || MachineFixture.Get<string?>(Row, "Holder") is not null) return null;
                return Row = MachineFixture.Row((string)a[1]!, (string)a[2]!, (string)a[3]!, Clock.GetUtcNow(), (string)a[4]!);
            case "TryFree":
                Assert.True(InAtomic); FreeCalls++;
                if (Row is null || MachineFixture.Get<string?>(Row, "Holder") is null) return null;
                if (!(bool)a[3]! && !((a[1] is not null && (string)a[1]! == MachineFixture.Get<string>(Row, "Purpose"))
                    || (a[2] is not null && (string)a[2]! == MachineFixture.Get<string>(Row, "HolderSession")))) return null;
                var old = Row; Row = MachineFixture.Row(); return old;
            case "InsertEvent":
                Assert.True(InAtomic);
                if (EventError) throw new InvalidOperationException("event storage failed");
                Events.Add((BrainEvent)a[0]!); return null;
            default: throw new InvalidOperationException("Unexpected store operation: " + method.Name);
        }
    }
}

/// <summary>Manual wall and monotonic clocks for polling; no real sleeping. Does not reproduce scheduling latency;
/// same-class miss: a host suspended during a wait may resume later than this clock models.</summary>
public sealed class MachineClock : TimeProvider
{
    private TimeSpan elapsed;
    public List<TimeSpan> Sleeps { get; } = new();
    public Action? OnSleep, BeforeSleep;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => elapsed.Ticks;
    public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero) + elapsed;
    // printed "since" times are the reader's LOCAL time: the fixture pins the zone (UTC unless a case sets another), so the
    // expected text never depends on the PC that runs the tests
    public TimeZoneInfo Zone { get; set; } = TimeZoneInfo.Utc;
    public override TimeZoneInfo LocalTimeZone => Zone;
    public void Advance(TimeSpan time) => elapsed += time;
    public void Sleep(TimeSpan time) { BeforeSleep?.Invoke(); Sleeps.Add(time); Advance(time); OnSleep?.Invoke(); }
}
