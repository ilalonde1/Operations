using System.Text.RegularExpressions;
using Kor.Operations.Framework.Stall;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): Operations tools/claude_sql_schema_guard.py ported, NARROWED to SQL that actually runs (Ian's
/// yes to the keep-or-cut list, #154294: "fire only when SQL actually runs, not on SQL words in text"; 17 of 17 judged refusals
/// since 21 Nov were wrong, every one SQL words in a grep pattern, a heredoc body, a message or a --note).
/// ORIGIN (2026-10-08): an INSERT into opportunities.JobTriggerRequests used NEWID() for a bigint IDENTITY column ("Operand type
/// clash"), assumed by analogy from a sibling table; four seconds of sys.columns would have prevented it.
/// REFUSES: a DML statement (INSERT INTO / UPDATE / DELETE FROM / MERGE [INTO]) against a schema-qualified table (schema.table or
/// db.schema.table) in SQL the command RUNS - read by <see cref="SqlWriteCutGuard.SqlRuns"/> (sqlcmd / Invoke-Sqlcmd -Q/-i,
/// oq.py -q/-Q/-i, Invoke-KorSqlScript -Path; strings and comments stripped by SqlIdentifiers) - when nothing in this session
/// inspected that table's columns.
/// ALSO REFUSES (row 10355, Ian 17 Dec 12:3x: "YOU FUCKING GUESSED THE COLUMN NAMES??????? ... HOW DOES THAT MAKE IT THROUGH OUR
/// FRAMEWORK"; the lead's sqlcmd SELECT on KorTransmittals.dbo.Transmittals named CreatedUtc / SentUtc copied from C# parameter
/// names, Msg 207): a SELECT statement in SQL that runs which reads a schema-qualified table (FROM / JOIN) and names ANY column
/// anywhere in that statement (select list, WHERE, ORDER BY, GROUP BY, ON - judged per statement: split at ';', GO, and a second
/// top-level SELECT no UNION / EXCEPT / INTERSECT joins), when that table was not inspected - the same evidence and the same
/// cannot-know allows as the writes. `SELECT * ... WHERE Id = N` names a column and is judged. The rule is "the TABLE was
/// inspected", not "these columns were": inspection marks names coarsely, so any column of an inspected table passes, and a
/// table whose name was merely mentioned after a dot in a text that also holds sys.columns counts as inspected.
/// MEASURED (kor sql-schema selects --since 2026-12-18, 25 Dec, Framework / Operations / StandardDetails transcripts): 145 of 439
/// answered column-naming SELECT calls would have been refused; 11 of the 145 judged wrong (every refused table had been seen by
/// a SELECT * or a CREATE TABLE / VIEW read the rule does not count), 134 right (5 of them answered Msg 207). The hook now reads
/// the transcript on such SELECTs: median 48 ms, worst 285 ms per call (judgement plus the transcript read).
/// INSPECTION (generous, as the Python: a false allow costs a loud run-time error, a false deny a blocked command): a text holding
/// sys.columns, INFORMATION_SCHEMA.COLUMNS or sp_help marks every 'quoted' word and every name after a dot in it as inspected. The
/// texts read: this command and the SQL it runs; every earlier Bash / PowerShell command of the caller's own transcript, and of
/// the PARENT's when the caller is a helper (agent_id); the SQL files those commands ran (-i), as the transcript's own Write of
/// that file gave it or else as on disk; any file the transcript wrote whose name an earlier command names. A table the same
/// script CREATEs before writing it is inspected.
/// ALLOWS: temp tables and table variables, unqualified names, SQL as text (a heredoc body written to a file, a commit message,
/// echo / printf, a grep pattern, a --says / --note, a SendMessage), a SELECT naming no column (SELECT [TOP n] [DISTINCT] * or
/// COUNT(*) FROM one table [alias] [WITH (NOLOCK)], nothing after), reads of sys.* and INFORMATION_SCHEMA.* (that IS the
/// inspection), a statement with no SELECT, table-valued functions; and when it cannot know - an input it cannot read
/// (a missing file, a .sql the same command writes before it runs it, -Q $var), no transcript, or a transcript longer than
/// <see cref="StallTranscript.TailBytes"/> (the session's early inspections may lie beyond what a hook reads).
/// WIDER THAN THE PYTHON: the SQL of an -i file is read (the Python left -i out, its header lines 32-33).
/// DOES NOT: prove the columns were UNDERSTOOD; see SQL run by a program it does not read (python x.py with SqlClient, a stored
/// procedure, dynamic SQL, oqwide.py); see an INSERT without INTO, a DELETE without FROM, or db..T. History limits that can
/// refuse wrongly (review 5334): an earlier command's relative -i path is resolved from THIS call's cwd; a transcript Write
/// is read as written (clipped at 20,000 characters, later Edits not applied) in preference to the disk copy.
/// SELECTS IT DOES NOT SEE: a column of an unqualified table (FROM Transmittals), of a table listed after a comma in FROM
/// (FROM a.T, b.U: only a.T), or of the joined tables of an UPDATE ... FROM / DELETE ... FROM (no SELECT keyword); a wrong column
/// of an inspected table; a SELECT run through oqwide.py or a program. It does not count as inspection a SELECT * whose output
/// showed the columns, or a read of the migration's CREATE TABLE (the replay's star / ddl evidence) - those are refused.
/// SAME-CLASS FAULT IT WOULD MISS: `python -I tools/SqlQuery/oqwide.py -q "UPDATE x.T SET ..."` (oqwide.py is not read); for
/// SELECTs, `python -I tools/SqlQuery/oqwide.py -q "SELECT t.CreatedUtc FROM dbo.Transmittals t"` - the 17 Dec guess through
/// oqwide.py instead of sqlcmd passes.
/// </summary>
public static class SqlSchemaGuard
{
    public const string GuardName = "sql_schema";
    /// <summary>The kor enforce --only name.</summary>
    public const string OnlyName = "sql-schema";

    public sealed record Call(string Command, string Tool, string? Cwd, string? Transcript, string? Session, string? Agent);

    public sealed record Refusal(IReadOnlyList<string> Tables, string Reason)
    {
        public string Rule => Reason.Split('\n')[0];
    }

    private static readonly TimeSpan T = TimeSpan.FromSeconds(1);
    private const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Name = @"(?<name>[A-Za-z_]\w*(?:\s*\.\s*[A-Za-z_]\w*){1,3})(?![\w.])";
    private const string Top = @"(?:TOP\s*\([^)]*\)\s*(?:PERCENT\s+)?)?";
    private static readonly Regex Dml = new(@"\b(?:INSERT\s+" + Top + @"INTO|UPDATE\s+" + Top + @"|DELETE\s+" + Top + @"FROM|MERGE\s+" + Top + @"(?:INTO\s+)?)\s*" + Name, O, T);
    private static readonly Regex Create = new(@"\bCREATE\s+TABLE\s+" + Name, O, T);
    private static readonly Regex Inspects = new(@"sys\.columns|INFORMATION_SCHEMA\.COLUMNS|sp_help\b", O, T);
    private static readonly Regex Quoted = new(@"'([A-Za-z_]\w*)'", O, T);
    private static readonly Regex AfterDot = new(@"\.\s*\[?([A-Za-z_]\w*)", O, T);

    /// <summary>The refusal for this call, or null (allow). Reads the caller's transcript (and its parent's) only when the
    /// command runs a write to a table not inspected in the command itself.</summary>
    public static Refusal? Decide(Call c) => Judge(c.Tool, c.Command, c.Cwd, () => History(c), null);

    /// <summary>The decision on <paramref name="command"/> with its earlier calls from <paramref name="history"/> (null = no
    /// readable or whole history: allow). <paramref name="read"/> (replays) gives a file's text as it was then.</summary>
    public static Refusal? Judge(string tool, string command, string? cwd, Func<IReadOnlyList<StallCall>?> history, Func<string, string?>? read)
    {
        if (tool is not ("Bash" or "PowerShell") || string.IsNullOrWhiteSpace(command)) return null;
        // no fast path on the command's words: a script the command runs (bash apply.sh) is read by SqlRuns (review 5334)
        var runs = SqlWriteCutGuard.SqlRuns(tool, command, cwd, read);
        if (runs is null) return null;
        var writes = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // table -> schema.table as written
        var reads = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);    // row 10355: a SELECT naming its columns
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Inspected(command, known);
        foreach (var run in runs)
        {
            if (run.Sql is null) continue;
            if (run.File is not null && WrittenHere(command, run.File)) continue;   // its disk copy is not what will run
            Inspected(run.Sql, known);
            foreach (var (table, shown) in Targets(run.Sql)) writes.TryAdd(table, shown);
            foreach (var (table, shown) in Reads(run.Sql)) reads.TryAdd(table, shown);
        }
        var openWrites = writes.Where(w => !known.Contains(w.Key)).ToList();
        var openReads = reads.Where(w => !known.Contains(w.Key) && !writes.ContainsKey(w.Key)).ToList();
        if (openWrites.Count == 0 && openReads.Count == 0) return null;
        if (history() is not { } calls) return null;
        foreach (var text in Texts(calls, cwd, read)) Inspected(text, known);
        openWrites = openWrites.Where(w => !known.Contains(w.Key)).ToList();
        openReads = openReads.Where(w => !known.Contains(w.Key)).ToList();
        if (openWrites.Count == 0 && openReads.Count == 0) return null;
        var written = openWrites.Select(w => w.Value).ToList();
        var named = openReads.Select(w => w.Value).ToList();
        var lines = new List<string>();
        if (written.Count > 0)
            lines.Add("SCHEMA NOT CHECKED: this writes to " + string.Join(", ", written) + " and nothing in this session has read its columns.");
        if (named.Count > 0)
            lines.Add("SCHEMA NOT CHECKED: this SELECT names columns of " + string.Join(", ", named) + " and nothing in this session has read its columns.");
        if (written.Count > 0)
            lines.Add("On 2026-10-08 NEWID() was written into a bigint IDENTITY column because a SIMILAR table used a GUID -- assumed by analogy, " +
                      "failed at run time.");
        if (named.Count > 0)
            lines.Add("On 17 Dec 2026 (board row 10355) a SELECT on KorTransmittals.dbo.Transmittals named CreatedUtc and SentUtc, copied from C# " +
                      "parameter names and never read from the table, and SQL refused it (Msg 207). Ian: \"YOU FUCKING GUESSED THE COLUMN NAMES??????? " +
                      "... HOW DOES THAT MAKE IT THROUGH OUR FRAMEWORK\".");
        lines.Add("Read that table's columns first (sys.columns), then re-issue the " + (written.Count > 0 ? "write" : "SELECT") + ":");
        return new Refusal(written.Concat(named).ToList(), string.Join("\n", lines) + "\n" +
            "  SELECT c.name, t2.name AS type, c.is_nullable, c.is_identity\n" +
            "  FROM sys.columns c\n" +
            "  JOIN sys.tables t ON t.object_id = c.object_id\n" +
            "  JOIN sys.types t2 ON t2.user_type_id = c.user_type_id\n" +
            "  WHERE t.name = '<Table>' ORDER BY c.column_id;\n" +
            (named.Count > 0 ? "(SELECT * or COUNT(*) naming no column, and reads of sys.* / INFORMATION_SCHEMA.*, are never refused.)\n" : "") +
            "(kor enforce, sql_schema: only SQL that runs is judged - sqlcmd / Invoke-Sqlcmd -Q/-i, oq.py -q/-i, Invoke-KorSqlScript.)");
    }

    private static readonly Regex Source = new(@"\b(?:FROM|JOIN)\s+" + Name + @"(?!\s*\()", O, T);
    private static readonly Regex DeleteBefore = new(@"\bDELETE\s+" + Top + @"\z", O, T);
    private static readonly Regex SelectWord = new(@"\bSELECT\b", O, T);
    private static readonly Regex SetOp = new(@"\b(?:UNION|ALL|EXCEPT|INTERSECT)\s*\z", O, T);
    private const string Plain = @"[A-Za-z_]\w*(?:\s*\.\s*[A-Za-z_]\w*){1,3}";
    /// <summary>A SELECT that names no column: SELECT [TOP n] [DISTINCT] * | COUNT(*) [AS x] FROM one table [alias] [WITH (NOLOCK)], nothing after.</summary>
    private static readonly Regex Bare = new(@"\A\s*SELECT\s+(?:TOP\s*\(?\s*\d+\s*\)?\s+(?:PERCENT\s+)?)?(?:DISTINCT\s+)?(?:\*|COUNT\s*\(\s*\*\s*\)(?:\s+(?:AS\s+)?[A-Za-z_]\w*)?)\s+FROM\s+"
                                             + Plain + @"(?:\s+(?:AS\s+)?[A-Za-z_]\w*)?(?:\s+WITH\s*\(\s*NOLOCK\s*\))?\s*\z", O, T);

    /// <summary>(table, schema.table) of each schema-qualified table a SELECT in <paramref name="sql"/> reads (FROM / JOIN) while
    /// naming columns somewhere in that statement (row 10355). Not judged: a statement with no SELECT, a SELECT * / COUNT(*)
    /// naming no column, sys.* and INFORMATION_SCHEMA.*, a DELETE's own target, table-valued functions.</summary>
    public static IEnumerable<(string Table, string Shown)> Reads(string sql)
    {
        var code = SqlWriteCutGuard.SqlIdentifiers(sql);
        foreach (var statement in Statements(code))
        {
            var first = FirstTopSelect(statement);
            if (first < 0) continue;
            if (Bare.IsMatch(statement[first..])) continue;
            foreach (Match m in Source.Matches(statement))
            {
                var parts = Parts(m.Groups["name"].Value);
                if (parts[..^1].Any(p => p.Equals("sys", StringComparison.OrdinalIgnoreCase) || p.Equals("INFORMATION_SCHEMA", StringComparison.OrdinalIgnoreCase))) continue;
                if (m.Value.StartsWith("FROM", StringComparison.OrdinalIgnoreCase) && DeleteBefore.IsMatch(statement[..m.Index])) continue;
                yield return (parts[^1], parts[^2] + "." + parts[^1]);
            }
        }
    }

    /// <summary>The statements of identifier-only SQL: split at ';', at a GO line, and before a second depth-0 SELECT that no
    /// UNION / EXCEPT / INTERSECT joins to the first (T-SQL needs no ';' between statements).</summary>
    private static IEnumerable<string> Statements(string code)
    {
        foreach (var batch in Regex.Split(code, @"^\s*GO\s*$|;", RegexOptions.Multiline | O, T))
        {
            var start = 0;
            var depth = 0;
            var seen = false;
            for (var i = 0; i < batch.Length; i++)
            {
                if (batch[i] == '(') depth++;
                else if (batch[i] == ')') depth--;
                else if (depth == 0 && (i == 0 || !(char.IsLetterOrDigit(batch[i - 1]) || batch[i - 1] is '_' or '@' or '#'))
                         && string.Compare(batch, i, "SELECT", 0, 6, StringComparison.OrdinalIgnoreCase) == 0
                         && (i + 6 >= batch.Length || !(char.IsLetterOrDigit(batch[i + 6]) || batch[i + 6] == '_')))
                {
                    if (seen && !SetOp.IsMatch(batch[start..i]))
                    {
                        yield return batch[start..i];
                        start = i;
                    }
                    seen = true;
                }
            }
            yield return batch[start..];
        }
    }

    /// <summary>Index of the first SELECT at depth 0 (else of any SELECT), -1 when the statement has none.</summary>
    private static int FirstTopSelect(string statement)
    {
        var depth = 0;
        foreach (Match m in SelectWord.Matches(statement))
        {
            depth = statement[..m.Index].Count(ch => ch == '(') - statement[..m.Index].Count(ch => ch == ')');
            if (depth == 0) return m.Index;
        }
        return SelectWord.Match(statement) is { Success: true } any ? any.Index : -1;
    }

    /// <summary>(table, schema.table) of each DML target in <paramref name="sql"/> that this script did not CREATE before it.</summary>
    internal static IEnumerable<(string Table, string Shown)> Targets(string sql)
    {
        var code = SqlWriteCutGuard.SqlIdentifiers(sql);
        var created = Create.Matches(code).Select(m => (m.Index, Table: Parts(m.Groups["name"].Value)[^1])).ToList();
        foreach (Match m in Dml.Matches(code))
        {
            var parts = Parts(m.Groups["name"].Value);
            var table = parts[^1];
            if (created.Any(c => c.Index < m.Index && c.Table.Equals(table, StringComparison.OrdinalIgnoreCase))) continue;
            yield return (table, parts[^2] + "." + table);
        }
    }

    private static string[] Parts(string name) => Regex.Replace(name, @"\s+", "").Split('.');

    /// <summary>When <paramref name="text"/> inspects columns, every 'quoted' word and every name after a dot in it.</summary>
    private static void Inspected(string text, HashSet<string> known)
    {
        if (!Inspects.IsMatch(text)) return;
        foreach (Match m in Quoted.Matches(text)) known.Add(m.Groups[1].Value);
        foreach (Match m in AfterDot.Matches(text)) known.Add(m.Groups[1].Value);
    }

    /// <summary>The same command writes <paramref name="file"/> (a redirect, tee, Out-File, Set-Content, Add-Content naming it).</summary>
    internal static bool WrittenHere(string command, string file)
    {
        var leaf = Path.GetFileName(file.Replace('\\', '/'));
        if (leaf.Length == 0) return false;
        return Regex.IsMatch(command, @"(?:>>?|\btee\b|\bOut-File\b|\bSet-Content\b|\bAdd-Content\b)[^\n;|&]*?" + Regex.Escape(leaf) + @"(?![\w.])", O, T);
    }

    /// <summary>The texts an earlier call may have inspected in: each shell command, the SQL files it ran, and the files the
    /// transcript wrote that a command names.</summary>
    private static IEnumerable<string> Texts(IReadOnlyList<StallCall> calls, string? cwd, Func<string, string?>? read)
    {
        var written = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // full path -> latest Write content so far
        foreach (var call in calls)
        {
            if (call.Tool == "Write" && call.Content is not null && call.Text.Length > 0)
            {
                written[Full(call.Text)] = call.Content;
                continue;
            }
            if (call.Tool is not ("Bash" or "PowerShell") || call.Text.Length == 0) continue;
            yield return call.Text;
            foreach (var (path, content) in written)
                if (call.Text.Contains(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)) yield return content;
            if (!Inspects.IsMatch(call.Text) && (call.Text.Contains("-i", StringComparison.OrdinalIgnoreCase) || call.Text.Contains("-path", StringComparison.OrdinalIgnoreCase)))
            {
                var snapshot = new Dictionary<string, string>(written, StringComparer.OrdinalIgnoreCase);
                var runs = SqlWriteCutGuard.SqlRuns(call.Tool, call.Text, cwd, p => snapshot.TryGetValue(Full(p), out var w) ? w : read?.Invoke(p));
                foreach (var run in runs ?? new()) if (run.Sql is not null) yield return run.Sql;
            }
        }
    }

    public static string Full(string path)
    {
        try { return Path.GetFullPath(Capture.CommandSegments.ResolvePath(path, Environment.CurrentDirectory) ?? path); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return path; }
    }

    /// <summary>The caller's earlier calls: its own transcript (a helper's own file), then the parent's when it is a helper.
    /// Null - allow - when there is none, or one is longer than a hook reads (the history is cut).</summary>
    private static IReadOnlyList<StallCall>? History(Call c)
    {
        var own = StallTranscript.PathFor(c.Transcript, c.Session, c.Agent);
        if (own is null || !File.Exists(own)) return null;
        var files = new List<string> { own };
        if (!string.IsNullOrWhiteSpace(c.Agent) && c.Transcript is not null && File.Exists(c.Transcript)
            && !Path.GetFullPath(c.Transcript).Equals(Path.GetFullPath(own), StringComparison.OrdinalIgnoreCase))
            files.Insert(0, c.Transcript);
        var calls = new List<StallCall>();
        foreach (var f in files)
        {
            if (new FileInfo(f).Length > StallTranscript.TailBytes) return null;
            calls.AddRange(StallTranscript.ReadTail(f));
        }
        return calls;
    }
}
