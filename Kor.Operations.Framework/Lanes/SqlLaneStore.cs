using System.Data;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Lanes;

/// <summary>
/// Existing tables, one Board-login transaction for events and Evidence (no migration). Row locks serialize lifecycle
/// writes on a row, including newest-start selection. Does not commit or reap lanes. Same-class miss: external writers
/// ignoring this lock/order can still supply misleading lifecycle events.
/// </summary>
public sealed class SqlLaneStore(BrainDb db) : ILaneStore
{
    public string? RowState(int row)
    {
        using var c = db.Command("SELECT State FROM oversight.Commitment WITH (UPDLOCK,HOLDLOCK) WHERE Id=@row");
        c.Parameters.Add("@row", SqlDbType.Int).Value = row;
        return c.ExecuteScalar() as string;
    }

    public int? NewestStart(string lane, int row)
    {
        using var c = db.Command("""
            SELECT TOP (1) Id FROM brain.Event
            WHERE Kind='gate' AND Outcome='lane-started' AND Ref COLLATE Latin1_General_100_BIN2 = @ref
            ORDER BY Id DESC;
            """);
        c.Parameters.Add("@ref", SqlDbType.NVarChar, 400).Value = $"lane {lane} row {row}";
        return c.ExecuteScalar() is int id ? id : null;
    }

    public int Record(BrainEvent entry, int row, string? evidencePrefix)
    {
        const string savepoint = "kor_lane_record";
        db.Tx.Save(savepoint);
        try
        {
            var id = BrainStore.Insert(entry, db);
            if (evidencePrefix is not null) BoardEvidenceStore.Append(db, row, evidencePrefix + $" (event #{id})");
            return id;
        }
        catch
        {
            try { db.Tx.Rollback(savepoint); }
            catch (Exception e) when (e is InvalidOperationException or Microsoft.Data.SqlClient.SqlException)
            { /* A doomed transaction cannot commit; its owner must dispose it. */ }
            throw;
        }
    }

    public IReadOnlyList<StoredEvent> ReadEvents(int? row)
    {
        using var c = db.Command("""
            SELECT Id, AtUtc, Module, Kind, Repo, [Commit], Ref, Outcome, Detail, Actor, Session
            FROM brain.Event
            WHERE Kind='gate' AND Outcome IN ('lane-started','lane-exited')
              AND (@row IS NULL OR TRY_CONVERT(int, JSON_VALUE(CASE WHEN ISJSON(Detail)=1 THEN Detail ELSE N'{}' END, '$.row'))=@row)
            ORDER BY Id;
            """);
        c.Parameters.Add("@row", SqlDbType.Int).Value = (object?)row ?? DBNull.Value;
        using var r = c.ExecuteReader();
        var result = new List<StoredEvent>();
        string? Text(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        while (r.Read()) result.Add(new StoredEvent(r.GetInt32(0), r.GetDateTimeOffset(1), r.GetString(2), r.GetString(3),
            Text(4), Text(5), Text(6), Text(7), Text(8), r.GetString(9), Text(10)));
        return result;
    }
}
