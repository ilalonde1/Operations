using System.Data;
using Kor.Operations.Framework.Capture;
using Microsoft.Data.SqlClient;

namespace Kor.Operations.Framework.Machines;

/// <summary>
/// BrainDb adapter: each take is one conditional UPDATE; free returns DELETED ownership for the audit. Mutation and
/// BrainStore.Insert share one unit, rolled back together on failure. Does not provision rows or stop programs.
/// Same-class miss: a direct SQL writer can update the row without this adapter's event. No expiry by design.
/// </summary>
public sealed class SqlMachineLockStore(BrainDb? db = null) : IMachineLockStore
{
    private BrainDb? active;
    private BrainDb Writer => active ?? throw new InvalidOperationException("machine writes require Atomic");
    private const string Columns = "Machine,Runs,Holder,HolderSession,Purpose,TakenAtUtc,TakenBy";
    private const string OutputTable = """
        DECLARE @changed TABLE (Machine nvarchar(64),Runs nvarchar(200),Holder nvarchar(200),
            HolderSession nvarchar(128),Purpose nvarchar(400),TakenAtUtc datetimeoffset,TakenBy nvarchar(200));
        """;

    public void Atomic(Action work)
    {
        if (active is not null) throw new InvalidOperationException("machine Atomic scopes cannot nest");
        BrainDb.Use(db, d =>
        {
            const string savepoint = "machine_lock_operation";
            d.Tx.Save(savepoint);
            active = d;
            try { work(); return 0; }
            catch
            {
                // Restore a caller-owned transaction as well as our own. A doomed transaction cannot roll back to a
                // savepoint; its owner must dispose it, and BrainDb.Use always does so for our own unit.
                if (d.Cn.State == ConnectionState.Open && d.Tx.Connection is not null)
                {
                    using var state = d.Command("SELECT XACT_STATE()");
                    if (Convert.ToInt32(state.ExecuteScalar()) == 1) d.Tx.Rollback(savepoint);
                }
                throw;
            }
            finally { active = null; }
        });
    }

    public MachineLockRow? TryTake(string machine, string holder, string purpose, string session, string takenBy)
    {
        using var c = Writer.Command(OutputTable + """
            UPDATE brain.MachineLock
            SET Holder=@h,HolderSession=@s,Purpose=@p,TakenAtUtc=SYSDATETIMEOFFSET(),TakenBy=@by
            OUTPUT INSERTED.Machine,INSERTED.Runs,INSERTED.Holder,INSERTED.HolderSession,
                   INSERTED.Purpose,INSERTED.TakenAtUtc,INSERTED.TakenBy INTO @changed
            WHERE Machine=@m AND Holder IS NULL;
            SELECT * FROM @changed;
            """);
        Bind(c, "@m", machine, 64); Bind(c, "@h", holder, 200); Bind(c, "@s", session, 128);
        Bind(c, "@p", purpose, 400); Bind(c, "@by", takenBy, 200);
        using var r = c.ExecuteReader();
        return r.Read() ? Row(r) : null;
    }

    public MachineLockRow? TryFree(string machine, string? purpose, string? session, bool force)
    {
        using var c = Writer.Command(OutputTable + """
            UPDATE brain.MachineLock
            SET Holder=NULL,HolderSession=NULL,Purpose=NULL,TakenAtUtc=NULL,TakenBy=NULL
            OUTPUT DELETED.Machine,DELETED.Runs,DELETED.Holder,DELETED.HolderSession,
                   DELETED.Purpose,DELETED.TakenAtUtc,DELETED.TakenBy INTO @changed
            WHERE Machine=@m AND Holder IS NOT NULL AND (@force=1
                OR (Purpose COLLATE Latin1_General_100_BIN2=@p AND DATALENGTH(Purpose)=DATALENGTH(@p))
                OR (HolderSession COLLATE Latin1_General_100_BIN2=@s AND DATALENGTH(HolderSession)=DATALENGTH(@s)));
            SELECT * FROM @changed;
            """);
        Bind(c, "@m", machine, 64); Bind(c, "@p", purpose, 400); Bind(c, "@s", session, 128);
        c.Parameters.Add("@force", SqlDbType.Bit).Value = force;
        using var r = c.ExecuteReader();
        return r.Read() ? Row(r) : null;
    }

    public IReadOnlyList<MachineLockRow> Read(string? machine)
    {
        IReadOnlyList<MachineLockRow> ReadRows(BrainDb d)
        {
            using var c = d.Command("SELECT " + Columns + " FROM brain.MachineLock WHERE (@m IS NULL OR Machine=@m) ORDER BY Machine");
            Bind(c, "@m", machine, 64);
            using var r = c.ExecuteReader();
            var rows = new List<MachineLockRow>();
            while (r.Read()) rows.Add(Row(r));
            return rows;
        }
        var caller = active ?? db;
        return caller is null ? BrainDb.Read(KorStandardsConnection.Login.Brain, ReadRows) : ReadRows(caller);
    }

    public void InsertEvent(BrainEvent entry) => BrainStore.Insert(entry, Writer);

    private static void Bind(SqlCommand command, string name, string? value, int size) =>
        command.Parameters.Add(name, SqlDbType.NVarChar, size).Value = (object?)value ?? DBNull.Value;

    private static MachineLockRow Row(SqlDataReader r) => new(r.GetString(0), r.GetString(1),
        r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
        r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetDateTimeOffset(5),
        r.IsDBNull(6) ? null : r.GetString(6));
}
