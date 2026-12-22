#nullable enable

namespace Kor.Operations.StandardDetails;

/// <summary>
/// Row 10472 W2 item 4 (Griffin 4: "refresh automatically"; Ian: Tools > Refresh goes only if nothing else needs it): the window reads
/// the catalogue's mark (<see cref="KorStandardsReadRepository.LoadCatalogueStampAsync"/>) every minute, and this says when it moved
/// since the last read, so the list, its drawings and the proposals are read again by themselves after a publish or a decision anywhere.
/// The first mark read is where it starts: nothing is due for it. A poll of the database, not a watch on the share: a publish writes
/// the database (catalogue history, drawings), and decisions are only there.
/// Covers (StandardDetailsPicksTests): the first mark, a same mark, a moved mark, a mark that could not be read, a failed re-read seen again. Does not cover: the
/// timer, or what the window reads again.
/// </summary>
internal sealed class CatalogueWatch
{
    private string? _seen, _before;

    /// <summary>True when <paramref name="stamp"/> differs from the last mark read; null (could not be read) changes nothing.</summary>
    internal bool Moved(string? stamp)
    {
        if (stamp is null) return false;
        if (_seen is null)
        {
            _seen = stamp;
            return false;
        }

        if (string.Equals(stamp, _seen, System.StringComparison.Ordinal)) return false;
        _before = _seen;
        _seen = stamp;
        return true;
    }

    /// <summary>The read the last move asked for failed: the mark before it stands, so the next read sees the move again.</summary>
    internal void Unsee()
    {
        if (_before is not null) _seen = _before;
    }
}
