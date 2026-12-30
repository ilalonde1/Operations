using System.Data;
using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.Loop;

/// <summary>Where the loops' steps are kept. Now is the store's own clock.</summary>
public interface ILoopStore
{
    (LoopState? Loop, DateTimeOffset Now) Find(string id);

    /// <summary>The open loops of a module, of every module for null or Framework; and a line for each that holds a step nobody can read.</summary>
    (IReadOnlyList<LoopState> Loops, IReadOnlyList<string> Unread, DateTimeOffset Now) Open(string? module);

    /// <summary>Judges one step and keeps it, with no other step of the loop in between; the refusal, or null when it is kept.
    /// <paramref name="module"/> owns a loop being opened; a loop that is there keeps its own.</summary>
    string? Take(string id, string module, string verb, LoopStep step);

    /// <summary>The role on record for a session, as kor enforce reads it. A session can set its own, so it is no proof of who it is.</summary>
    string? RoleOf(string? session);
}

/// <summary>
/// The loops in brain.Event, no table of their own: Kind 'gate', Ref 'loop:ID', Outcome the step, Detail the step as JSON. Read by Ref,
/// never through the module's newest 1,000 (<see cref="BrainStore.Last"/>), so an old open loop is never lost.
/// REFUSES a step whose text the secret guard would change: a masked Detail would not read back as what was said.
/// DOES NOT COVER: a row someone writes another way with the same Ref.
/// </summary>
public sealed class SqlLoopStore(BrainDb? db = null, string? session = null) : ILoopStore
{
    private const string Prefix = "loop:";
    private const string Columns = "SELECT e.AtUtc, e.Module, e.Ref, e.Outcome, e.Detail, e.Id FROM brain.Event e WHERE e.Kind = N'gate' AND e.Ref ";

    /// <summary>The open loops of @m, whole (every module's for NULL or Framework, a scan). Also a result set of the start page's batch.</summary>
    internal const string OpenSql = Columns + $"LIKE N'{Prefix}%' AND (@m IS NULL OR @m = N'Framework' OR e.Module = @m) " +
        "AND NOT EXISTS (SELECT 1 FROM brain.Event x WHERE x.Module = e.Module AND x.Kind = N'gate' AND x.Ref = e.Ref AND x.Outcome IN (N'in', N'rule-stop')) ORDER BY e.Id OPTION (RECOMPILE);";

    private T Read<T>(Func<BrainDb, T> work) => db is not null ? work(db) : BrainDb.Read(KorStandardsConnection.Login.Brain, work);

    public (LoopState? Loop, DateTimeOffset Now) Find(string id) => Read(d => One(d, id));

    private static (LoopState?, DateTimeOffset) One(BrainDb d, string id)
    {
        using var clock = d.Command("SELECT SYSDATETIMEOFFSET()");
        var now = (DateTimeOffset)clock.ExecuteScalar()!;
        using var c = d.Command(Columns + "= @r ORDER BY e.Id");
        c.Parameters.Add("@r", SqlDbType.NVarChar, 400).Value = Prefix + id;
        using var r = c.ExecuteReader();
        var (loops, unread) = Group(r);
        return unread.Count > 0 ? throw new InvalidOperationException(unread[0]) : (loops.FirstOrDefault(), now);
    }

    public (IReadOnlyList<LoopState> Loops, IReadOnlyList<string> Unread, DateTimeOffset Now) Open(string? module) => Read(d =>
    {
        using var c = d.Command(OpenSql);
        c.Parameters.Add("@m", SqlDbType.NVarChar, 60).Value = (object?)module ?? DBNull.Value;
        using var r = c.ExecuteReader();
        var (loops, unread) = Group(r);
        return ((IReadOnlyList<LoopState>)loops, (IReadOnlyList<string>)unread, DateTimeOffset.Now);
    });

    /// <summary>Rows of <see cref="Columns"/>, oldest first, as loops; a loop with a step that cannot be read is a line naming it, and no loop.</summary>
    internal static (List<LoopState> Loops, List<string> Unread) Group(IDataReader r)
    {
        var rows = new List<(string Id, string Module, LoopEvent Event)>();
        var unread = new Dictionary<(string, string), string>();
        while (r.Read())
        {
            var id = r.GetString(2)[Prefix.Length..];
            try { rows.Add((id, r.GetString(1), new((DateTimeOffset)r.GetValue(0), r.IsDBNull(3) ? "" : r.GetString(3), LoopStep.Parse(r.IsDBNull(4) ? null : r.GetString(4))))); }
            catch (JsonException) { unread.TryAdd((id, r.GetString(1)), $"loop {id}: brain.Event #{r.GetInt32(5)} cannot be read, so where the loop stands is not known"); }
        }
        return (rows.GroupBy(x => (x.Id, x.Module)).Where(g => !unread.ContainsKey(g.Key)).Select(g => LoopMachine.Read(g.Key.Id, g.Key.Module, g.Select(x => x.Event))!).ToList(), unread.Values.ToList());
    }

    public string? Take(string id, string module, string verb, LoopStep step)
    {
        if (db is not null) return Work(db);
        using var own = BrainDb.Open();
        var refusal = Work(own);
        if (refusal is null) own.Commit();
        return refusal;

        string? Work(BrainDb d)
        {
            using (var l = d.Command("DECLARE @r int; EXEC @r = sys.sp_getapplock @Resource = @n, @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 10000; SELECT @r;"))
            {
                l.Parameters.Add("@n", SqlDbType.NVarChar, 255).Value = "kor-" + Prefix + id;
                if (Convert.ToInt32(l.ExecuteScalar()) < 0) return $"another session is writing loop {id}; try again";
            }
            var (s, now) = One(d, id);
            if (LoopMachine.Refuses(s, verb, step, now) is { } why) return why;
            var e = new BrainEvent(s?.Module ?? module, "gate", s?.Module ?? module, step.Commit, Prefix + id, verb, step.ToJson(), "kor loop", session);
            if (BrainStore.Fit(e) is var f && (f.Detail != e.Detail || f.Module != e.Module)) return "its text holds something shaped like a password or a key; say it without that";
            BrainStore.Insert(e, d);
            return null;
        }
    }

    public string? RoleOf(string? who) => !SessionRoles.ValidSession(who) ? null
        : Read(d => SessionRoles.Read(d, who!)?.Name ?? SessionRoles.DefaultRole(SessionRoles.Origin(d, who!)));
}
