using System.Data;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Board;

/// <summary>
/// Appends one line, preserving existing Evidence, and checks that exactly one board row changed, on the caller's unit.
/// Does not change State or decide who may report. Same-class miss: false evidence supplied by a caller is still stored.
/// </summary>
public static class BoardEvidenceStore
{
    // Public for lane_row.py's eventual kor adapter: keep the CASE/NCHAR append in this one place.
    public static void Append(BrainDb db, int row, string line)
    {
        if (row <= 0) throw new ArgumentException("row must be positive");
        if (string.IsNullOrWhiteSpace(line) || line.Any(char.IsControl))
            throw new ArgumentException("Evidence must be one nonempty line");
        var safe = Redact.Text(SecretGuard.Mask(line))!;
        using var c = db.Command("""
            UPDATE oversight.Commitment
            SET Evidence = CASE WHEN Evidence IS NULL OR Evidence = N'' THEN @line
                                ELSE Evidence + NCHAR(10) + @line END,
                UpdatedAtUtc = SYSDATETIMEOFFSET()
            WHERE Id = @row;
            SELECT @@ROWCOUNT;
            """);
        c.Parameters.Add("@row", SqlDbType.Int).Value = row;
        c.Parameters.Add("@line", SqlDbType.NVarChar, -1).Value = safe;
        if (Convert.ToInt32(c.ExecuteScalar()) != 1)
            throw new InvalidOperationException($"board row {row} Evidence was not updated (expected exactly one row)");
    }
}
