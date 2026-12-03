using System.Data;
using Kor.Operations.Framework.Records;

namespace Kor.Operations.Framework.Jobs;

/// <summary>
/// Board row 1793 (Ian 5 Nov: "I should not have to search high and low"; #127890 "it MUST be C#/SQL based"; #131049 "we
/// ADD a new tool to the knowledge store (db)"): brain.Job, migration 196 - one row per repeatable job of a module, read and
/// written through korbrain_app (brain_rw: no DELETE, a job is retired).
/// COVERS: add (the Command's program must be one of <see cref="IssueCheck.GateAllowlist"/>, or the job is OWED and names
/// an existing board row that builds its verb), list, show, retire (who + a 20-character reason, optional successor).
/// DOES NOT COVER: whether a Command still runs or its arguments are current (only its program word is checked); a job
/// nobody adds. Same-class miss: a Command whose first word is an allowed program but which runs a script through it
/// (`dotnet script x.csx`, `netops run --script x.ps1`) passes the program check.
/// </summary>
public static class JobStore
{
    public static readonly string[] InputKinds = { "machine", "job", "repo", "file", "none" };

    public sealed record Job(int Id, string Module, string Name, string? Command, int? OwedRow, string InputKind, string Owner,
        string Description, int? MemoryId, int? KnowledgeCardId, string CreatedBy, DateTimeOffset CreatedAt,
        DateTimeOffset? RetiredAt, string? RetiredBy, string? RetiredBecause, int? SupersededBy);

    /// <summary>Why a Command is refused, or null: its first word (a path's leaf, .exe dropped) must be an allowed C# program.</summary>
    public static string? ProgramRefusal(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return "the command is empty";
        var argv = IssueCheck.SplitArgs(command.Trim());
        // review 4602: only '.exe' is dropped - tools/kor.ps1, x/netops.py or takeoff.cmd are scripts named like a program
        var leaf = argv.Count == 0 ? "" : Path.GetFileName(argv[0]).ToLowerInvariant();
        var exe = leaf.EndsWith(".exe", StringComparison.Ordinal) ? leaf[..^4] : leaf;
        return IssueCheck.GateAllowlist.Contains(exe) ? null
            : $"'{argv.FirstOrDefault()}' is not a C# program this office runs ({string.Join(", ", IssueCheck.GateAllowlist)}); " +
              "row 1793 (Ian 5 Nov): a job's command is a C# verb, never a script - port it first, or add it OWED with --owed-row <the board row that builds it>";
    }

    public static int Add(BrainDb db, string module, string name, string? command, int? owedRow, string inputKind, string owner,
        string description, int? memoryId, int? cardId, string createdBy)
    {
        // OUTPUT ... INTO a table variable: a plain OUTPUT is refused once a trigger exists (FreshnessTests)
        using var c = db.Command("""
            DECLARE @id TABLE (Id int);
            INSERT brain.Job (Module, Name, Command, OwedRow, InputKind, Owner, Description, MemoryId, KnowledgeCardId, CreatedBy)
            OUTPUT INSERTED.Id INTO @id VALUES (@m, @n, @c, @o, @k, @w, @d, @mem, @card, @by);
            SELECT Id FROM @id;
            """);
        c.Parameters.Add("@m", SqlDbType.NVarChar, 120).Value = module;
        c.Parameters.Add("@n", SqlDbType.NVarChar, 120).Value = name;
        c.Parameters.Add("@c", SqlDbType.NVarChar, 800).Value = (object?)command ?? DBNull.Value;
        c.Parameters.Add("@o", SqlDbType.Int).Value = (object?)owedRow ?? DBNull.Value;
        c.Parameters.Add("@k", SqlDbType.NVarChar, 20).Value = inputKind;
        c.Parameters.Add("@w", SqlDbType.NVarChar, 120).Value = owner;
        c.Parameters.Add("@d", SqlDbType.NVarChar, 800).Value = description;
        c.Parameters.Add("@mem", SqlDbType.Int).Value = (object?)memoryId ?? DBNull.Value;
        c.Parameters.Add("@card", SqlDbType.Int).Value = (object?)cardId ?? DBNull.Value;
        c.Parameters.Add("@by", SqlDbType.NVarChar, 200).Value = createdBy;
        return (int)c.ExecuteScalar()!;
    }

    private const string Columns = "Id, Module, Name, Command, OwedRow, InputKind, Owner, Description, MemoryId, KnowledgeCardId, " +
                                   "CreatedBy, CreatedAtUtc, RetiredAtUtc, RetiredBy, RetiredBecause, SupersededBy";

    /// <summary>Live jobs (not retired), for one module or all, ordered by module then name.</summary>
    public static IReadOnlyList<Job> List(BrainDb db, string? module = null)
    {
        using var c = db.Command($"SELECT {Columns} FROM brain.Job WHERE RetiredAtUtc IS NULL AND (@m IS NULL OR Module = @m) ORDER BY Module, Name");
        c.Parameters.Add("@m", SqlDbType.NVarChar, 120).Value = (object?)module ?? DBNull.Value;
        return Read(c);
    }

    public static Job? Show(BrainDb db, int id)
    {
        using var c = db.Command($"SELECT {Columns} FROM brain.Job WHERE Id = @id");
        c.Parameters.Add("@id", SqlDbType.Int).Value = id;
        return Read(c).FirstOrDefault();
    }

    /// <summary>Retires a live job; 1 = retired, 0 = no live job with that id.</summary>
    public static int Retire(BrainDb db, int id, string by, string because, int? supersededBy)
    {
        using var c = db.Command("""
            UPDATE brain.Job SET RetiredAtUtc = SYSDATETIMEOFFSET(), RetiredBy = @by, RetiredBecause = @why, SupersededBy = @s
            WHERE Id = @id AND RetiredAtUtc IS NULL
            """);
        c.Parameters.Add("@id", SqlDbType.Int).Value = id;
        c.Parameters.Add("@by", SqlDbType.NVarChar, 200).Value = by;
        c.Parameters.Add("@why", SqlDbType.NVarChar, 800).Value = because;
        c.Parameters.Add("@s", SqlDbType.Int).Value = (object?)supersededBy ?? DBNull.Value;
        return c.ExecuteNonQuery();
    }

    /// <summary>One line per job, as kor jobs list and the session start print it.</summary>
    public static string Line(Job j) => Line(j.Id, j.Module, j.Name, j.Command, j.OwedRow, j.InputKind, j.Owner);

    /// <summary>The same line from the fields it uses (the start page reads only these - review 4602).</summary>
    public static string Line(int id, string module, string name, string? command, int? owedRow, string inputKind, string owner) =>
        $"#{id} [{module}] {name}: " + (command ?? $"COMMAND OWED - board row {owedRow} builds it") +
        $"  (input {inputKind}; owner {owner})";

    /// <summary>Who did it, in one format for CreatedBy and RetiredBy: '&lt;user&gt; session &lt;id&gt;' or the user.</summary>
    public static string By(string user, string? session) => session is null ? user : $"{user} session {session}";

    private static List<Job> Read(Microsoft.Data.SqlClient.SqlCommand c)
    {
        using var r = c.ExecuteReader();
        var list = new List<Job>();
        string? S(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        int? I(int i) => r.IsDBNull(i) ? null : r.GetInt32(i);
        while (r.Read())
            list.Add(new Job(r.GetInt32(0), r.GetString(1), r.GetString(2), S(3), I(4), r.GetString(5), r.GetString(6), r.GetString(7),
                I(8), I(9), r.GetString(10), r.GetDateTimeOffset(11), r.IsDBNull(12) ? null : r.GetDateTimeOffset(12), S(13), S(14), I(15)));
        return list;
    }
}
