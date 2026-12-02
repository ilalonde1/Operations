using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Lanes;

/// <summary>
/// Lane history in brain.Event and Evidence on the existing board. SQL operations share a caller-owned Board unit;
/// Record saves both writes or neither. No operation commits the caller's transaction or adds another history store.
/// </summary>
public interface ILaneStore
{
    string? RowState(int row);
    int? NewestStart(string lane, int row);
    int Record(BrainEvent entry, int row, string? evidencePrefix);
    IReadOnlyList<StoredEvent> ReadEvents(int? row);
}
