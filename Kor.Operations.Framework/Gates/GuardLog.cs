using System.Data;
using Microsoft.Data.SqlClient;

namespace Kor.Operations.Framework.Gates;

/// <summary>One row of oversight.vw_GuardWeek (migration 167): per guard, refusals in the last 7 days.</summary>
public sealed record GuardWeekRow(string? Guard, int? Refusals, int? JudgedRight, int? JudgedWrong, int? Unjudged);

/// <summary>One oversight.GuardRefusal row as kor gates counts it (Matched and Session are never read).</summary>
public sealed record RefusalRow(string Guard, string? Rule, string? Repo, string? Judgement, DateTimeOffset RefusedAt);

/// <summary>
/// The reads of oversight.GuardRefusal, as the Board login, in one place: the 7-day view the Framework board shows
/// (<see cref="Week"/>, shared with <see cref="Start.BoardState"/> - one query, not a port of guard_log.py's) and the
/// rows of any window for kor gates (<see cref="Since"/>, then <see cref="Counted"/>).
/// THE WINDOW: RefusedAtUtc is a datetimeoffset written by SYSDATETIMEOFFSET() on the server, so it holds LOCAL time with
/// its offset (-07:00 since BC's 1 Nov change; the oldest rows +00:00), not UTC, whatever the column name says. A window is therefore an INSTANT (now minus N
/// days, any offset) compared by instant: DateTimeOffset's own comparison in C#, and SQL Server's datetimeoffset
/// comparison (also by UTC instant) in the pre-filter. Comparing the clock reading (DateTime, offset dropped) would move
/// the edge by 7 hours.
/// Test rows are left out exactly as vw_GuardWeek leaves them out: a Guard or Repo starting 'zz-test' (case ignored).
/// DOES NOT: read Matched or judge anything; see a refusal a guard failed to log.
/// </summary>
public static class GuardLog
{
    public const string WeekView = "oversight.vw_GuardWeek";
    public const string TestPrefix = "zz-test";

    /// <summary>The view's rows; <paramref name="wrongOnly"/> = only guards with a wrong refusal (the board's guards line).
    /// Ordered as the board shows them: most wrong first, then by name.</summary>
    public static IReadOnlyList<GuardWeekRow> Week(BrainDb db, bool wrongOnly)
    {
        using var c = db.Command("SELECT Guard, Refusals, JudgedRight, JudgedWrong, Unjudged FROM " + WeekView +
                                 (wrongOnly ? " WHERE JudgedWrong > 0" : "") + " ORDER BY JudgedWrong DESC, Guard", 120);
        using var r = c.ExecuteReader();
        var l = new List<GuardWeekRow>();
        while (r.Read()) l.Add(new GuardWeekRow(S(r, 0), I(r, 1), I(r, 2), I(r, 3), I(r, 4)));
        return l;
    }

    /// <summary>Every row refused at or after <paramref name="since"/> - read with a day's margin before it, then cut by
    /// <see cref="Counted"/> in C#, so the edge is decided in one tested place.</summary>
    public static IReadOnlyList<RefusalRow> Since(BrainDb db, DateTimeOffset since)
    {
        using var c = db.Command("SELECT Guard, [Rule], Repo, Judgement, RefusedAtUtc FROM oversight.GuardRefusal WHERE RefusedAtUtc >= @margin", 120);
        c.Parameters.Add("@margin", SqlDbType.DateTimeOffset).Value = since.AddDays(-1);
        using var r = c.ExecuteReader();
        var l = new List<RefusalRow>();
        while (r.Read()) l.Add(new RefusalRow(r.GetString(0), S(r, 1), S(r, 2), S(r, 3), r.GetDateTimeOffset(4)));
        return l;
    }

    /// <summary>Every guard name ever logged (any age, test rows included - the caller decides), for "logs nothing".</summary>
    public static IReadOnlySet<string> NamesEver(BrainDb db)
    {
        using var c = db.Command("SELECT DISTINCT Guard FROM oversight.GuardRefusal", 120);
        using var r = c.ExecuteReader();
        var s = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (r.Read()) s.Add(r.GetString(0));
        return s;
    }

    /// <summary>The start of an N-day window ending now: an instant, so its offset does not matter.</summary>
    public static DateTimeOffset WindowStart(DateTimeOffset now, int days) => now.AddDays(-days);

    /// <summary>Is the row counted: refused at or after <paramref name="since"/> (by instant), and not a test row.</summary>
    public static bool Counted(RefusalRow row, DateTimeOffset since) =>
        row.RefusedAt >= since && !IsTest(row.Guard) && !IsTest(row.Repo);

    public static bool IsTest(string? s) => s is not null && s.StartsWith(TestPrefix, StringComparison.OrdinalIgnoreCase);

    private static string? S(SqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    private static int? I(SqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt32(i);
}
