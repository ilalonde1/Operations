using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

/// <summary>Append-only role history in brain.Event. No migration, LaneState column, or change to kor_handover's writer.
/// Explicit role events and handover opened events compete by AtUtc then Id. The handover's Session column belongs to
/// the outgoing session; its opened Detail has no session key. An unrelated/free-form role is not guessed into worker.
/// </summary>
public static class SessionRoles
{
    public sealed record Role(string Name, string Source, int? EventId = null, DateTimeOffset? AtUtc = null);
    public static bool ValidSession(string? s)
    {
        // Same ASCII predicate, used on every capture call; no cold regex initialization for an offset lookup.
        if (s is null || s.Length is < 1 or > 64) return false;
        foreach (var c in s)
            if (c is not (>= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-')) return false;
        return true;
    }
    public static string? DefaultRole(string? startFolder) => startFolder is not null
        && Regex.IsMatch(startFolder.Replace('\\', '/').TrimEnd('/'), @"/Framework(?:/.*)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
        ? "coordinator" : null;

    internal const string SelectSql = """
        SELECT TOP (1) Id, AtUtc, Ref, Outcome,
          JSON_VALUE(CASE WHEN ISJSON(Detail)=1 THEN Detail ELSE N'{}' END, '$.role') AS Role
        FROM brain.Event
        WHERE Kind=N'gate'
          AND (Session=@roleSession OR JSON_VALUE(CASE WHEN ISJSON(Detail)=1 THEN Detail ELSE N'{}' END, '$.session')=@roleSession)
          AND (Ref IN (N'role:worker', N'role:coordinator')
            OR (Outcome=N'opened' AND Ref LIKE N'handover %'
              AND COALESCE(JSON_VALUE(CASE WHEN ISJSON(Detail)=1 THEN Detail ELSE N'{}' END, '$.test'), N'false') <> N'true'
              AND LOWER(JSON_VALUE(CASE WHEN ISJSON(Detail)=1 THEN Detail ELSE N'{}' END, '$.role')) IN (N'worker',N'coordinator',N'framework coordinator')))
        ORDER BY AtUtc DESC, Id DESC;
        """;

    public static Role? Read(BrainDb db, string session)
    {
        if (!ValidSession(session)) throw new ArgumentException("role needs a session id of 1-64 letters, digits, underscores or hyphens");
        using var command = db.Command(SelectSql, 5);
        command.Parameters.Add("@roleSession", SqlDbType.NVarChar, 64).Value = session;
        using var reader = command.ExecuteReader();
        return ReadRow(reader);
    }

    /// <summary>Row 2092 item 3: the folder a session STARTED in, from its OLDEST session-start brain.Event (Detail.cwd,
    /// written by capture at SessionStart), instead of the first line of a transcript on this PC. Null when the session
    /// has no such event (its capture hook was not installed) - callers then fall back to the hook's own cwd.
    /// DOES NOT COVER a session whose start event was never written. Same-class miss: a session resumed from another
    /// folder keeps the folder it first started in, as the transcript reader did.</summary>
    public static string? Origin(BrainDb db, string session)
    {
        if (!ValidSession(session)) return null;
        using var command = db.Command("""
            SELECT TOP (1) JSON_VALUE(CASE WHEN ISJSON(Detail)=1 THEN Detail END, '$.cwd')
            FROM brain.Event WHERE Session=@s AND Kind=N'session-start' ORDER BY Id
            """, 5);
        command.Parameters.Add("@s", SqlDbType.NVarChar, 64).Value = session;
        return command.ExecuteScalar() as string;
    }

    public static IReadOnlyList<Role> History(BrainDb db, string session)
    {
        if (!ValidSession(session)) throw new ArgumentException("Invalid session id");
        using var command = db.Command(SelectSql.Replace("TOP (1) ", "", StringComparison.Ordinal)
            .Replace("ORDER BY AtUtc DESC, Id DESC", "ORDER BY AtUtc, Id", StringComparison.Ordinal), 5);
        command.Parameters.Add("@roleSession", SqlDbType.NVarChar, 64).Value = session;
        using var reader = command.ExecuteReader();
        var history = new List<Role>();
        while (ReadRow(reader) is { } role) history.Add(role);
        return history;
    }

    internal static Role? ReadRow(SqlDataReader reader)
    {
        if (!reader.Read()) return null;
        var reference = reader.GetString(2);
        var explicitRole = reference.StartsWith("role:", StringComparison.Ordinal);
        var role = explicitRole ? reference[5..] : reader.GetString(4).ToLowerInvariant();
        if (role == "framework coordinator") role = "coordinator";
        return new Role(role, $"brain.Event #{reader.GetInt32(0)} ({(explicitRole ? reference : "handover opened")})", reader.GetInt32(0), reader.GetDateTimeOffset(1));
    }

    public static int Set(BrainDb db, string session, string role, string? because)
    {
        if (!ValidSession(session)) throw new ArgumentException("role needs a valid --session id");
        if (role is not ("worker" or "coordinator")) throw new ArgumentException("role set takes worker or coordinator");
        return BrainStore.Insert(new BrainEvent("Framework", "gate", null, null, "role:" + role, "set",
            JsonSerializer.Serialize(new { session, role, because }), "kor role", session), db);
    }

    public static int LogLift(BrainDb db, string session, DateTimeOffset approval, CoordinatorRoleGuard.Decision decision)
    {
        // The caller's transaction holds the range lock through insertion/commit, including concurrent hook processes.
        using var command = db.Command("""
            SELECT TOP (1) Id FROM brain.Event WITH (UPDLOCK, HOLDLOCK)
            WHERE Session=@s AND Ref=N'role:lift'
              AND JSON_VALUE(CASE WHEN ISJSON(Detail)=1 THEN Detail ELSE N'{}' END, '$.approvedAtUtc')=@at
            """);
        command.Parameters.AddWithValue("@s", session);
        command.Parameters.AddWithValue("@at", JsonSerializer.SerializeToElement(approval).GetString()!);
        if (command.ExecuteScalar() is int id) return id;
        return BrainStore.Insert(new BrainEvent("Framework", "gate", null, null, "role:lift", "lifted",
            JsonSerializer.Serialize(new { session, approvedAtUtc = approval, expiresAtUtc = approval.AddHours(12), decision.Rule, decision.Target }),
            "kor enforce coordinator-role", session), db);
    }
}
