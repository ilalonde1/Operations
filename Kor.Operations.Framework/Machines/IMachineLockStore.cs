using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Machines;

/// <summary>
/// Migration 195's existing machine rows plus their brain.Event audit. Atomic encloses the conditional mutation and
/// event together; failed work restores both. No insert/delete of machines, expiry, or process control. Same-class
/// miss: callers that start a run without asking this store are not excluded by the lock.
/// </summary>
public interface IMachineLockStore
{
    void Atomic(Action work);
    MachineLockRow? TryTake(string machine, string holder, string purpose, string session, string takenBy);
    MachineLockRow? TryFree(string machine, string? purpose, string? session, bool force);
    IReadOnlyList<MachineLockRow> Read(string? machine);
    void InsertEvent(BrainEvent entry);
}

/// <summary>A complete database row, including the removed holder returned by free. Does not infer liveness;
/// same-class miss: a dead holder remains held until explicitly freed (no expiry by design).</summary>
public sealed record MachineLockRow(string Machine, string Runs, string? Holder, string? HolderSession,
    string? Purpose, DateTimeOffset? TakenAtUtc, string? TakenBy);

/// <summary>Buffered verdict emitted only after the store finishes its transaction. Does not guarantee delivery to
/// stdout; same-class miss: a process killed after commit but before printing has taken the machine without a line.</summary>
public sealed record MachineLockResult(int Exit, IReadOnlyList<string> Lines);
