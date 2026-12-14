using System.Text;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

public static partial class SqlWriteCutGuard
{
    public sealed record BudgetRefusal(string Sql, int? Row, string Reason)
    {
        /// <summary>An inspection warning allows and must fall through to the remaining enforce guards.</summary>
        public bool IsWarning { get; init; }
        /// <summary>Board row 9728: an UPDATE/MERGE of oversight.Commitment that does not pin its row(s) by literal Id.</summary>
        public bool Unpinned { get; init; }
    }
    private const RegexOptions BudgetRegex = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Identifier = @"\w+(?:\s*\.\s*\w+)*";

    /// <summary>
    /// The budget extension to this SQL action guard. Reads literal sqlcmd/Invoke-Sqlcmd queries and input files,
    /// Invoke-KorSqlScript -Path, and oq.py -q/-i; shell wrappers use the existing CommandSegments walker.
    /// UPDATE/MERGE setting oversight.Commitment.Budget needs a row-specific typed approval. INSERT stays allowed.
    /// Unknown row sets fail closed: narrow to a literal target Id before seeking approval. SQL strings/comments do
    /// not count as writes. Does not interpret arbitrary application code, stored procedures, dynamic SQL or SQLCMD
    /// includes/variables. A Python SqlClient write or a stored procedure raising Budget still escapes this hook.
    /// Uninspectable inputs warn; scanning continues, and any readable Budget refusal wins over those warnings.
    /// ROW PIN (board row 9728, finding #151621 - on 8 Dec one `UPDATE oversight.Commitment SET Evidence = CONCAT(...)`
    /// with no WHERE, run through oq.py -i, appended row 1628's inventory to 700 of 721 rows): ANY UPDATE or MERGE of
    /// oversight.Commitment, whatever column it sets, is refused unless it pins its rows by literal Id - a WHERE (MERGE:
    /// its ON) whose top-level AND terms include `[alias.]Id = N` or `[alias.]Id IN (N1, N2, ...)` (a literal list of any
    /// length), with no top-level OR. Refused: no WHERE, WHERE on other columns, a variable, a subquery, a range, a JOIN
    /// as the only scope, an updatable CTE or unbound alias over the board, MERGE ... NOT MATCHED BY SOURCE. A MERGE with
    /// no WHEN MATCHED (insert-only) passes, as INSERT does. No override token: a bulk repair lists its literal Ids.
    /// The pin rule inherits the warn-only exits above: a non-literal -Q $var, a missing or unreadable file, a write made
    /// by a program the hook does not read (Python SqlClient, a stored procedure, dynamic SQL) is not refused.
    /// SAME-CLASS FAULT IT WOULD MISS: `EXEC sp_executesql N'UPDATE oversight.Commitment SET ...'` - the write is a string;
    /// also a pin qualified by another table that is itself named Commitment (x.Commitment.Id = 5 in a join), since a
    /// qualifier ending in Commitment is taken as the board. Safe-side limit: a ';'-less script whose pinned WHERE runs
    /// into a statement keyword not in StatementStart (WAITFOR, a WITH without ';') is refused as unpinned; add the ';'.
    /// </summary>
    public static BudgetRefusal? DecideBudget(string tool, string command, string? cwd, Func<int, bool> approved)
    {
        if (tool is not ("Bash" or "PowerShell") || string.IsNullOrWhiteSpace(command)) return null;
        var warnings = new List<string>();
        void Warn(string segment, string input, string why) => warnings.Add(
            $"Budget guard could not check {input} in segment [{segment}] for a Budget write or an unpinned board UPDATE (row 9728): {why}. " +
            "Use a literal path to a readable .sql file, or a literal -Q query.");
        BudgetRefusal? Warning() => warnings.Count == 0 ? null : new(command, null, string.Join(" ", warnings)) { IsWarning = true };
        IReadOnlyList<CommandSegment> segments;
        try
        {
            segments = CommandSegments.Of(command, tool == "PowerShell" ? Shell.PowerShell : Shell.Bash, cwd);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or RegexMatchTimeoutException or NotSupportedException)
        {
            Warn(command, "the command's SQL inputs", "SQL command inspection failed");
            return Warning();
        }
        var dir = cwd;
        foreach (var seg in segments)
        {
            try
            {
                var (words, _) = DrafterPythonGuard.Parse(seg.Text, seg.Shell);
                if (words.Count == 0) continue;
                if (words[0] == "&" && words.Count > 1) words.RemoveAt(0);
                var program = Path.GetFileNameWithoutExtension(words[0].Replace('\\', '/')).ToLowerInvariant();
                if (program is "cd" or "set-location" or "sl" or "pushd" && words.Count > 1)
                {
                    dir = CommandSegments.ResolvePath(words[^1], dir ?? Environment.CurrentDirectory);
                    continue;
                }
                var sqlClient = program is "sqlcmd" or "invoke-sqlcmd";
                var oqStart = program is "python" or "python3" or "py" ? OqArgumentsStart(words) : -1;
                var oq = oqStart >= 0;
                var script = program == "invoke-korsqlscript" || program is "powershell" or "pwsh" && words.Skip(1).Any(w => Path.GetFileNameWithoutExtension(w.Replace('\\', '/')).Equals("Invoke-KorSqlScript", StringComparison.OrdinalIgnoreCase));
                if (!sqlClient && !oq && !script) continue;
                for (var i = oq ? oqStart : 1; i < words.Count; i++)
                {
                    // sqlcmd (also oq.py's forwarded arguments) is case-sensitive: -I is a switch, -i is a file.
                    // PowerShell parameter names remain case-insensitive.
                    var sqlcmdFlags = program == "sqlcmd" || oq;
                    var flag = sqlcmdFlags ? words[i] : words[i].ToLowerInvariant();
                    var file = sqlcmdFlags ? flag == "-i" : flag is "-i" or "-inputfile" || script && flag == "-path";
                    var query = sqlcmdFlags ? flag is "-q" or "-Q" : flag is "-q" or "-query";
                    if (!file && !query) continue;
                    if (++i >= words.Count) { Warn(seg.Text, flag, "SQL input is missing"); continue; }
                    var input = $"{flag} {words[i]}";
                    try
                    {
                        string sql;
                        if (file)
                        {
                            var path = CommandSegments.ResolvePath(words[i], dir ?? Environment.CurrentDirectory);
                            if (path is null || !File.Exists(path) || new FileInfo(path).Length > CommandSegments.MaxScriptBytes)
                            { Warn(seg.Text, input, "SQL input file cannot be inspected"); continue; }
                            sql = File.ReadAllText(path);
                        }
                        else
                        {
                            sql = words[i];
                            if (sql.StartsWith('$') || sql.StartsWith('@'))
                            { Warn(seg.Text, input, "SQL input is not literal"); continue; }
                        }
                        if (BudgetSql(sql, approved) is { } refusal) return refusal;
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or RegexMatchTimeoutException or NotSupportedException)
                    {
                        Warn(seg.Text, input, "SQL inspection failed");
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or RegexMatchTimeoutException or NotSupportedException)
            {
                Warn(seg.Text, "the segment's SQL inputs", "SQL segment inspection failed");
            }
        }
        return Warning();
    }

    private static int OqArgumentsStart(IReadOnlyList<string> words)
    {
        var i = 1;
        for (; i < words.Count; i++)
        {
            var arg = words[i];
            if (arg == "--") { i++; break; }
            // -c and -m execute code/modules, not a script named by a later argument.
            if (arg is "-" or "-c" or "-m" || arg.StartsWith("-c", StringComparison.Ordinal) || arg.StartsWith("-m", StringComparison.Ordinal)) return -1;
            if (arg is "-X" or "-W" or "--check-hash-based-pycs") { i++; continue; }
            if (arg.StartsWith('-')) continue; // -I, -u, -Xutf8, py -3, etc.
            break;
        }
        return i < words.Count && Path.GetFileName(words[i].Replace('\\', '/')).Equals("oq.py", StringComparison.OrdinalIgnoreCase)
            ? i + 1 : -1;
    }

    private static BudgetRefusal? BudgetSql(string sql, Func<int, bool> approved)
    {
        var neutral = SqlIdentifiers(sql);
        foreach (var statement in neutral.Split(';'))
        {
            var merge = Regex.Match(statement, @"\bMERGE\s+(?:INTO\s+)?(?<target>" + Identifier + @")\b", BudgetRegex, TimeSpan.FromSeconds(1));
            var updates = Regex.Matches(statement, @"\bUPDATE\s+(?:TOP\s*\([^)]*\)\s*(?:PERCENT\s+)?)?(?<target>" + Identifier + @")(?:\s+WITH\s*\([^)]*\))?\s+SET\b", BudgetRegex, TimeSpan.FromSeconds(1));
            var update = updates.Count == 0 ? Match.Empty : updates[0];
            var target = merge.Success ? merge.Groups["target"].Value : update.Groups["target"].Value;
            if (target.Length == 0) continue;
            var table = Regex.Replace(target, @"\s+", "");
            var board = table.Equals("oversight.Commitment", StringComparison.OrdinalIgnoreCase) || table.EndsWith(".oversight.Commitment", StringComparison.OrdinalIgnoreCase);
            if (!board && update.Success)
            {
                // UPDATE c SET ... FROM [db.]oversight.Commitment [AS] c
                board = Regex.IsMatch(statement, @"\b(?:FROM|JOIN)\s+(?:\w+\s*\.\s*)?oversight\s*\.\s*Commitment\s+(?:AS\s+)?" + Regex.Escape(table) + @"\b", BudgetRegex, TimeSpan.FromSeconds(1));
            }
            // An updatable CTE or a more complex alias: recognise the protected table but never guess its row scope.
            var uncertainTarget = !board && update.Success && Regex.IsMatch(statement, @"\boversight\s*\.\s*Commitment\b", BudgetRegex, TimeSpan.FromSeconds(1));
            board |= uncertainTarget;
            if (!board) continue;
            // Row 9728: every board UPDATE/MERGE pins its rows, before the Budget-only filter below.
            if (UnpinnedBoardWrite(statement) is { } unpinned) return new(sql, null, unpinned) { Unpinned = true };
            var sets = Regex.Matches(statement, @"\bSET\s+", BudgetRegex, TimeSpan.FromSeconds(1));
            if (!sets.Any(m => Regex.IsMatch(Assignments(statement[(m.Index + m.Length)..]), @"(?:^|,|=)\s*(?:\w+\s*\.\s*)?Budget\s*(?:=|\+=)", BudgetRegex, TimeSpan.FromSeconds(1)))) continue;
            int? row = null;
            if (update.Success && !merge.Success && !uncertainTarget && updates.Count == 1)
            {
                var where = Regex.Match(statement, @"\bWHERE\s+(?:(?<qualifier>\w+)\s*\.\s*)?Id\s*=\s*(?<row>\d+)\s*$", BudgetRegex, TimeSpan.FromSeconds(1));
                var qualified = where.Groups["qualifier"].Success;
                var targetName = table.Split('.')[^1];
                var qualifierIsTarget = qualified ? where.Groups["qualifier"].Value.Equals(targetName, StringComparison.OrdinalIgnoreCase)
                    : !Regex.IsMatch(statement, @"\bFROM\b", BudgetRegex, TimeSpan.FromSeconds(1));
                if (where.Success && qualifierIsTarget && int.TryParse(where.Groups["row"].Value, out var id) && id > 0) row = id;
            }
            else if (merge.Success && !Regex.IsMatch(statement, @"\bNOT\s+MATCHED\s+BY\s+SOURCE\b", BudgetRegex, TimeSpan.FromSeconds(1)))
            {
                var alias = Regex.Match(statement[(merge.Index + merge.Length)..], @"^\s+(?:AS\s+)?(?<alias>\w+)\s+USING\b", BudgetRegex, TimeSpan.FromSeconds(1));
                var targetName = alias.Success ? alias.Groups["alias"].Value : table.Split('.')[^1];
                var on = Regex.Match(statement, @"\bON\s+(?<qualifier>\w+)\s*\.\s*Id\s*=\s*(?<row>\d+)\s+WHEN\b", BudgetRegex, TimeSpan.FromSeconds(1));
                if (on.Success && on.Groups["qualifier"].Value.Equals(targetName, StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(on.Groups["row"].Value, out var id) && id > 0) row = id;
            }
            if (row is null || !approved(row.Value))
                return new(sql, row, row is null ? "the affected row set is not a single literal target Id; narrow the write first" : "Ian has not typed approval for this row's Budget change");
        }
        return null;
    }

    // Keywords that start a new T-SQL statement at paren depth 0 (scripts often omit ';'). Not SET (it belongs to UPDATE),
    // not END/ELSE (CASE ... END sits inside an assignment); those end a WHERE instead (WhereEnd).
    private static readonly Regex StatementStart = new(
        @"\b(?:UPDATE|INSERT|DELETE|MERGE|SELECT|GO|PRINT|DECLARE|IF|WHILE|EXEC|EXECUTE|COMMIT|ROLLBACK|BEGIN|RETURN|RAISERROR|THROW|TRUNCATE)\b",
        BudgetRegex, TimeSpan.FromSeconds(1));
    private static readonly Regex WhereEnd = new(@"\b(?:SET|OPTION|END|ELSE|OUTPUT)\b", BudgetRegex, TimeSpan.FromSeconds(1));
    private static readonly Regex PinTerm = new(
        @"\A(?:(?<q>\w+(?:\s*\.\s*\w+)*)\s*\.\s*)?Id\s*(?:=\s*\d+|IN\s*\(\s*\d+(?:\s*,\s*\d+)*\s*\))\z", BudgetRegex, TimeSpan.FromSeconds(1));

    /// <summary>Row 9728: why this ';' statement's UPDATE/MERGE of oversight.Commitment does not pin its rows, or null.</summary>
    private static string? UnpinnedBoardWrite(string statement)
    {
        foreach (var piece in Pieces(statement))
        {
            var text = piece.Trim();
            if (Regex.IsMatch(text, @"\AWITH\b", BudgetRegex, TimeSpan.FromSeconds(1)))
            {
                // A CTE statement: judge the DML after its definitions (the CTE body stays out of the alias checks).
                var dml = DepthZero(text, @"\b(?:UPDATE|MERGE|INSERT|DELETE|SELECT)\b", 0);
                if (dml < 0) continue;
                text = text[dml..];
            }
            var shown = Regex.Replace(text, @"\s+", " ");
            shown = shown.Length <= 160 ? shown : shown[..157] + "...";
            var merge = Regex.Match(text, @"\AMERGE\s+(?:TOP\s*\([^)]*\)\s*(?:PERCENT\s+)?)?(?:INTO\s+)?(?<target>" + Identifier + @")", BudgetRegex, TimeSpan.FromSeconds(1));
            if (merge.Success)
            {
                var table = Regex.Replace(merge.Groups["target"].Value, @"\s+", "");
                if (!IsBoard(table)) continue;
                if (Regex.IsMatch(text, @"\bNOT\s+MATCHED\s+BY\s+SOURCE\b", BudgetRegex, TimeSpan.FromSeconds(1)))
                    return $"`{shown}` uses WHEN NOT MATCHED BY SOURCE, which reaches rows outside any Id list";
                if (!Regex.IsMatch(text, @"\bWHEN\s+MATCHED\b", BudgetRegex, TimeSpan.FromSeconds(1))) continue;   // insert-only
                var alias = Regex.Match(text[merge.Length..], @"\A\s+(?:WITH\s*\([^)]*\)\s*)?(?:AS\s+)?(?<alias>\w+)\s+USING\b", BudgetRegex, TimeSpan.FromSeconds(1));
                var on = DepthZero(text, @"\bON\b", merge.Length);
                if (on < 0) return $"`{shown}` has no ON clause naming a literal Id";
                var when = DepthZero(text, @"\bWHEN\b", on);
                var cond = text[(on + 2)..(when < 0 ? text.Length : when)];
                if (!Pinned(cond, [alias.Success ? alias.Groups["alias"].Value : table.Split('.')[^1], "Commitment"]))
                    return $"`{shown}` matches on no literal Id (ON must include Id = N or Id IN (N, ...) with no OR)";
                continue;
            }
            var update = Regex.Match(text, @"\AUPDATE\s+(?:TOP\s*\([^)]*\)\s*(?:PERCENT\s+)?)?(?<target>" + Identifier + @")(?:\s+WITH\s*\([^)]*\))?\s+SET\b", BudgetRegex, TimeSpan.FromSeconds(1));
            if (!update.Success) continue;
            var target = Regex.Replace(update.Groups["target"].Value, @"\s+", "");
            var names = new List<string> { target.Split('.')[^1], "Commitment" };
            if (!IsBoard(target))
            {
                // UPDATE c SET ... FROM [db.]oversight.Commitment [AS] c : the alias names the board.
                var aliased = Regex.IsMatch(text, @"\b(?:FROM|JOIN)\s+(?:\w+\s*\.\s*)?oversight\s*\.\s*Commitment\s+(?:AS\s+)?" + Regex.Escape(target) + @"\b", BudgetRegex, TimeSpan.FromSeconds(1));
                if (!aliased)
                {
                    if (!Regex.IsMatch(statement, @"\boversight\s*\.\s*Commitment\b", BudgetRegex, TimeSpan.FromSeconds(1))) continue;
                    // Another table: a temp table, a schema-qualified name, or an alias bound to something else.
                    if (target.StartsWith('#') || target.StartsWith('@') || target.Contains('.')) continue;
                    if (Regex.IsMatch(text, @"\b(?:FROM|JOIN)\s+[#@\w.]+\s+(?:AS\s+)?" + Regex.Escape(target) + @"\b", BudgetRegex, TimeSpan.FromSeconds(1))
                        || Regex.IsMatch(text, @"\bFROM\s+" + Regex.Escape(target) + @"\b", BudgetRegex, TimeSpan.FromSeconds(1)))
                        continue;
                    return $"`{shown}` updates `{target}` over oversight.Commitment (a CTE or unbound alias); write UPDATE oversight.Commitment ... WHERE Id = N directly";
                }
            }
            var where = DepthZero(text, @"\bWHERE\b", update.Length);
            if (where < 0) return $"`{shown}` has no WHERE";
            var rest = text[(where + 5)..];
            if (Regex.IsMatch(rest, @"\A\s*CURRENT\s+OF\b", BudgetRegex, TimeSpan.FromSeconds(1)))
                return $"`{shown}` updates through a cursor (WHERE CURRENT OF)";
            var end = DepthZero(rest, WhereEnd.ToString(), 0);
            if (!Pinned(end < 0 ? rest : rest[..end], names))
                return $"`{shown}` has a WHERE with no literal Id pin (it must include Id = N or Id IN (N, ...), ANDed, with no OR)";
        }
        return null;
    }

    private static bool IsBoard(string table) =>
        table.Equals("oversight.Commitment", StringComparison.OrdinalIgnoreCase) || table.EndsWith(".oversight.Commitment", StringComparison.OrdinalIgnoreCase);

    /// <summary>A condition pins the rows when no top-level OR joins it and one top-level AND term is a literal Id pin.</summary>
    private static bool Pinned(string condition, IReadOnlyList<string> names)
    {
        var c = condition.Trim();
        while (c.Length > 1 && c[0] == '(' && Closing(c, 0) == c.Length - 1) c = c[1..^1].Trim();
        if (DepthZero(c, @"\bOR\b", 0) >= 0) return false;
        var terms = new List<string>();
        var start = 0;
        for (var at = DepthZero(c, @"\bAND\b", 0); at >= 0; at = DepthZero(c, @"\bAND\b", start))
        {
            terms.Add(c[start..at]);
            start = at + 3;
        }
        terms.Add(c[start..]);
        foreach (var raw in terms)
        {
            var term = raw.Trim();
            if (term.Length > 1 && term[0] == '(' && Closing(term, 0) == term.Length - 1)
            {
                if (Pinned(term, names)) return true;
                continue;
            }
            var m = PinTerm.Match(term);
            if (!m.Success) continue;
            if (!m.Groups["q"].Success) return true;   // a bare Id binds to the board (or is ambiguous, an error)
            var last = Regex.Replace(m.Groups["q"].Value, @"\s+", "").Split('.')[^1];
            if (names.Any(n => n.Equals(last, StringComparison.OrdinalIgnoreCase))) return true;
        }
        return false;
    }

    /// <summary>The first match of <paramref name="pattern"/> at paren depth 0 from <paramref name="from"/>, or -1.</summary>
    private static int DepthZero(string text, string pattern, int from)
    {
        foreach (Match m in Regex.Matches(text, pattern, BudgetRegex, TimeSpan.FromSeconds(1)))
        {
            if (m.Index < from) continue;
            var depth = 0;
            for (var i = 0; i < m.Index; i++) depth += text[i] == '(' ? 1 : text[i] == ')' ? -1 : 0;
            if (depth == 0) return m.Index;
        }
        return -1;
    }

    private static int Closing(string text, int open)
    {
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            if (text[i] == '(') depth++;
            else if (text[i] == ')' && --depth == 0) return i;
        }
        return -1;
    }

    /// <summary>A ';' statement cut at depth-0 statement keywords. A MERGE runs to its ';'; a CTE statement is one piece.</summary>
    private static IEnumerable<string> Pieces(string statement)
    {
        if (Regex.IsMatch(statement, @"\A\s*WITH\b", BudgetRegex, TimeSpan.FromSeconds(1))) { yield return statement; yield break; }
        var start = 0;
        var depth = 0;
        var inMerge = false;
        var depths = new int[statement.Length + 1];
        for (var i = 0; i < statement.Length; i++) { depths[i] = depth; depth += statement[i] == '(' ? 1 : statement[i] == ')' ? -1 : 0; }
        foreach (Match m in StatementStart.Matches(statement))
        {
            if (depths[m.Index] != 0 || inMerge) continue;
            if (m.Index > start) yield return statement[start..m.Index];
            start = m.Index;
            inMerge = m.Value.Equals("MERGE", StringComparison.OrdinalIgnoreCase);
        }
        yield return statement[start..];
    }

    private static string Assignments(string text)
    {
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '(') depth++;
            else if (text[i] == ')') depth--;
            else if (depth == 0 && (i == 0 || !char.IsLetterOrDigit(text[i - 1]))
                     && Regex.IsMatch(text[i..], @"\A(?:FROM|WHERE|WHEN|OUTPUT|OPTION)\b", BudgetRegex, TimeSpan.FromSeconds(1)))
                return text[..i];
        }
        return text;
    }

    // Preserve identifiers and punctuation; remove string values and comments before looking for assignments/row IDs.
    private static string SqlIdentifiers(string sql)
    {
        var result = new StringBuilder();
        for (var i = 0; i < sql.Length; i++)
        {
            if (sql[i] == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            { while (i < sql.Length && sql[i] != '\n') i++; result.Append(' '); continue; }
            if (sql[i] == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                var depth = 1; i += 2;
                while (i < sql.Length && depth > 0)
                {
                    if (i + 1 < sql.Length && sql[i] == '/' && sql[i + 1] == '*') { depth++; i += 2; }
                    else if (i + 1 < sql.Length && sql[i] == '*' && sql[i + 1] == '/') { depth--; i += 2; }
                    else i++;
                }
                i--; result.Append(' '); continue;
            }
            if (sql[i] == '\'')
            {
                result.Append(" __literal__ ");
                for (i++; i < sql.Length; i++)
                    if (sql[i] == '\'') { if (i + 1 < sql.Length && sql[i + 1] == '\'') i++; else break; }
                continue;
            }
            if (sql[i] is '[' or '"')
            {
                var end = sql[i] == '[' ? ']' : '"';
                for (i++; i < sql.Length && sql[i] != end; i++) result.Append(sql[i]);
                continue;
            }
            result.Append(sql[i]);
        }
        return result.ToString();
    }

    public static string SaysBudget(BudgetRefusal r) => r.Unpinned
        ? $"Board write refused (board row 9728, a board write names its row): {r.Reason}. Every UPDATE or MERGE of " +
          "oversight.Commitment must pin its rows by literal Id: WHERE Id = N for one row, WHERE Id IN (N1, N2, ...) for a bulk change " +
          "(a literal list of any length), ANDed with any other condition, never OR. A variable, a subquery, a range, a JOIN or a column " +
          "such as State or Owner is not a pin: list the Ids. On 8 Dec one unpinned UPDATE appended one row's note to 700 of 721 rows' " +
          "Evidence (finding #151621)."
        : $"Budget change refused on oversight.Commitment{(r.Row is { } row ? $" row {row}" : "")}: {r.Reason}. " +
        $"Ian must type IAN-APPROVED-BUDGET {(r.Row is { } id ? id.ToString(System.Globalization.CultureInfo.InvariantCulture) : "<row>")} as its own line in this session (valid for 12 hours). New-row INSERT budgets are allowed.";
}
