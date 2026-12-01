using System.Data;

namespace Kor.Operations.Framework.Board;

public sealed record AddedBoardRow(int Id, string Owner, string State, string What);

/// <summary>One INSERT then SELECT by the new Id, in the Board unit of work. Never commits a caller's transaction.</summary>
public static class BoardAddStore
{
    public static AddedBoardRow Add(BrainDb db, BoardAddRequest request)
    {
        if (db.Cn.State != ConnectionState.Open) throw new InvalidOperationException("Board database connection is not open");
        // A read-back failure also removes the INSERT in a caller-owned transaction.
        const string savepoint = "kor_board_add";
        db.Tx.Save(savepoint);
        try
        {
            int id;
            using (var insert = db.Command("INSERT INTO oversight.Commitment (Owner, What, DoneWhen, Budget, State, BlockedOn, Evidence, RecordedBy) " +
                "VALUES (@Owner, @What, @DoneWhen, @Budget, @State, @BlockedOn, @Evidence, @RecordedBy); SELECT CONVERT(int, SCOPE_IDENTITY());"))
            {
                foreach (var key in BoardAddRequest.Keys)
                    // No sized input parameter may silently truncate text, even if a later caller misses validation.
                    insert.Parameters.Add("@" + key, SqlDbType.NVarChar, -1).Value =
                        request.Fields.TryGetValue(key, out var value) ? value : DBNull.Value;
                id = (int)insert.ExecuteScalar()!;
            }
            using var read = db.Command("SELECT Owner, What, DoneWhen, Budget, State, BlockedOn, Evidence, RecordedBy " +
                "FROM oversight.Commitment WHERE Id=@id");
            read.Parameters.Add("@id", SqlDbType.Int).Value = id;
            using var row = read.ExecuteReader();
            if (!row.Read()) throw new InvalidOperationException($"board row {id} could not be read back");
            foreach (var key in BoardAddRequest.Keys)
            {
                var actual = row[key] == DBNull.Value ? null : (string)row[key];
                if (actual != request.Fields.GetValueOrDefault(key))
                    throw new InvalidOperationException($"board row {id} {key} differs on read-back");
            }
            return new(id, (string)row["Owner"], (string)row["State"], (string)row["What"]);
        }
        catch
        {
            try { db.Tx.Rollback(savepoint); }
            catch (Exception e) when (e is InvalidOperationException or Microsoft.Data.SqlClient.SqlException)
            { /* Closed connection/deadlock/doomed transaction: no commit is possible; the owner disposes it. */ }
            throw;
        }
    }
}
