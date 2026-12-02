using System.Globalization;
using System.Text.Json;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Machines;

/// <summary>
/// Ownership rules, audit content and bounded 15-second polling over the existing machine table. Each attempt finishes
/// its atomic scope before sleeping; it never frees to take. A dead holder keeps the machine until a --force free:
/// no expiry by design. Does not stop a run started by hand or a script that bypasses take (same-class miss).
/// DB time stamps the take; skew between hosts affects only printed minutes, never ownership or the monotonic wait.
/// </summary>
public sealed class MachineLockService(IMachineLockStore store, TimeProvider? clock = null, Action<TimeSpan>? sleep = null)
{
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly Action<TimeSpan> delay = sleep ?? Thread.Sleep;

    public MachineLockResult Take(string machine, string holder, string purpose, string session, string takenBy, int waitSeconds = 0)
    {
        try
        {
            Text(machine, "--machine", 64); Text(holder, "--holder", 200); Text(purpose, "--purpose", 400);
            Text(session, "session", 128); Text(takenBy, "user", 200);
            if (waitSeconds < 0) throw new ArgumentException("--wait-seconds must be a nonnegative integer");
        }
        catch (ArgumentException e) { return Result(2, e.Message); }

        try
        {
            var start = time.GetTimestamp();
            var budget = TimeSpan.FromSeconds(waitSeconds);
            while (true)
            {
                MachineLockRow? taken = null;
                store.Atomic(() =>
                {
                    taken = store.TryTake(machine, holder, purpose, session, takenBy);
                    if (taken is not null)
                        store.InsertEvent(Event("machine-take", taken.Machine, takenBy, session,
                            new { machine = taken.Machine, holder, purpose, session }));
                });
                if (taken is not null) return Result(0, $"TAKEN: {taken.Machine} by {holder} for {purpose}");
                var current = store.Read(machine).SingleOrDefault();
                if (current is null) return Missing(machine);
                var remaining = budget - time.GetElapsedTime(start);
                if (remaining <= TimeSpan.Zero) return Held(current);
                delay(remaining < TimeSpan.FromSeconds(15) ? remaining : TimeSpan.FromSeconds(15));
                if (time.GetElapsedTime(start) >= budget)
                {
                    current = store.Read(machine).SingleOrDefault();
                    return current is null ? Missing(machine) : Held(current);
                }
            }
        }
        catch (Exception e) when (BrainDb.IsBlockedWrite(e))
        { return Result(4, $"NOT TAKEN {machine}: database lock timeout or deadlock; no take committed"); }
        catch (Exception e) { return Failure(e); }
    }

    public MachineLockResult Free(string machine, string? purpose, string? session, bool force, string? because,
        string actor, string eventSession)
    {
        try
        {
            Text(machine, "--machine", 64); Text(actor, "user", 200); Text(eventSession, "session", 128);
            if (force)
            {
                if (purpose is not null || session is not null)
                    throw new ArgumentException("--force cannot be combined with --purpose or --session");
                if (string.IsNullOrWhiteSpace(because) || because.Trim().Length < 20)
                    throw new ArgumentException("--force requires --because with at least 20 characters");
            }
            else
            {
                if ((purpose is null) == (session is null))
                    throw new ArgumentException("free requires exactly one of --purpose or --session, or --force --because");
                if (because is not null) throw new ArgumentException("--because requires --force");
                if (purpose is not null) Text(purpose, "--purpose", 400);
                if (session is not null) Text(session, "--session", 128);
            }
        }
        catch (ArgumentException e) { return Result(2, e.Message); }

        try
        {
            MachineLockRow? removed = null;
            store.Atomic(() =>
            {
                removed = store.TryFree(machine, purpose, session, force);
                if (removed is not null)
                    store.InsertEvent(Event("machine-free", removed.Machine, actor, eventSession,
                        new { machine = removed.Machine, holder = removed.Holder, purpose = removed.Purpose,
                            session = removed.HolderSession, forced = force, because, takenBy = removed.TakenBy,
                            takenAtUtc = removed.TakenAtUtc }));
            });
            if (removed is not null) return Result(0, $"FREED: {removed.Machine}");
            var current = store.Read(machine).SingleOrDefault();
            return current is null ? Missing(machine) : Result(4,
                $"NOT FREED: {current.Machine} is {(current.Holder is null ? "free" : "held " + Owner(current))}");
        }
        catch (Exception e) { return Failure(e); }
    }

    public MachineLockResult Show(string? machine = null)
    {
        try { if (machine is not null) Text(machine, "--machine", 64); }
        catch (ArgumentException e) { return Result(2, e.Message); }
        try
        {
            var rows = store.Read(machine);
            if (machine is not null && rows.Count == 0) return Missing(machine);
            return new(0, rows.Select(r => $"{r.Machine} {(r.Holder is null ? "FREE" : "HELD " + Owner(r))} - {r.Runs}").ToArray());
        }
        catch (Exception e) { return Failure(e); }
    }

    private MachineLockResult Held(MachineLockRow row) => row.Holder is null
        ? Result(4, $"NOT TAKEN {row.Machine}: now free; retry take")
        : Result(4, $"HELD: {row.Machine} {Owner(row)}");

    private string Owner(MachineLockRow row)
    {
        var at = row.TakenAtUtc!.Value;
        var minutes = Math.Max(0, Math.Floor((time.GetUtcNow() - at).TotalMinutes));
        return $"by {row.Holder} ({row.HolderSession}) for {row.Purpose} since "
            // the reader's local time (the office reads BCDT; 22:16 printed as 05:16 UTC misled, second reader 1 Dec 22:16)
            + TimeZoneInfo.ConvertTime(at, time.LocalTimeZone).ToString("HH:mm", CultureInfo.InvariantCulture)
            + $" ({minutes.ToString("0", CultureInfo.InvariantCulture)} min)";
    }

    private static BrainEvent Event(string outcome, string machine, string actor, string session, object detail) =>
        new("Framework", "gate", null, null, "machine " + machine, outcome, JsonSerializer.Serialize(detail), actor, session);

    private static void Text(string? value, string name, int max)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > max || value.Any(char.IsControl))
            throw new ArgumentException($"{name} must contain 1 to {max} characters on one line");
    }

    private static MachineLockResult Missing(string machine) => Result(2, $"no machine {machine} in brain.MachineLock");
    private static MachineLockResult Failure(Exception e) => Result(1,
        "machine database operation failed: " + Redact.Text(SecretGuard.Mask(e.Message))?.ReplaceLineEndings(" "));
    private static MachineLockResult Result(int exit, string line) => new(exit, new[] { line });
}
