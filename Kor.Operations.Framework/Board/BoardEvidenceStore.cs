using System.Data;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Board;

/// <summary>
/// Appends one line, preserving existing Evidence, and checks that exactly one board row changed, on the caller's unit.
/// And the board's read-only SELECT (<see cref="ReadBoard"/>). Does not change State or decide who may report. Same-class miss: false evidence supplied by a caller is still stored.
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

    /// <summary>Rows of a SELECT against the board: each row a column -> value map (Id an int, text a string, NULL null).</summary>
    public delegate IReadOnlyList<IReadOnlyDictionary<string, object?>> BoardReader(string select);

    /// <summary>The live board reader: the SELECT in a read-only unit of work (rolled back) as the Board login, 3 s to connect.</summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> ReadBoard(string select)
    {
        using var db = BrainDb.OpenRead(KorStandardsConnection.Login.Board, snapshot: false, connectTimeoutSeconds: 3);
        return ReadRows(db, select);
    }

    /// <summary>The SELECT's rows on an open connection (its transaction: a test's rolled-back rows are seen).</summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> ReadRows(BrainDb db, string select, int commandTimeoutSeconds = 10)
    {
        using var c = db.Command(select, commandTimeoutSeconds);
        using var r = c.ExecuteReader();
        var rows = new List<IReadOnlyDictionary<string, object?>>();
        while (r.Read())
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (var i = 0; i < r.FieldCount; i++) row[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }
}
