using System.Data;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Whole;

namespace Kor.Operations.Framework.Recall;

public static partial class PushBack
{
    // RULE 6, UNDONE (row 2096, Office #133228).
    // COVERS: completed, not failed shell calls since the last HUMAN prompt (RULE 4's window; peers do not reset it).
    // A background-launch acknowledgment is not completion; later TaskOutput-based completion is an unread shape.
    // Literal UPDATE oversight.Commitment SET State='dropped'|'blocked', What=... or DoneWhen=... WHERE Id=N / Id IN (...),
    // through oq.py/sqlcmd/Invoke-Sqlcmd, a named SQL file, or a Python execute/run literal (including a literal variable).
    // kor recheck ID withdraw|supersede; kor_brain.py retire --lane L --name N; kor record's completed 'supersedes #ID' result.
    // Rows quote Ian in What OR DoneWhen: RULE 1's IanWords (case-sensitive Ian, <=120 characters before a 6..300-character
    // single/double/curly-double quote on the same line), OR Ian followed within 120 same-line characters by # and 6+ digits.
    // Records use RULE 1's decision/dead-end + IanWords test. Read by id, including dropped/retired/superseded objects;
    // name-only retire resolves the most recently retired matching lane/name. Replay uses TODAY'S database text and named
    // files when their transcript contents are unavailable; this is not reconstruction of the historical database.
    // SATISFIED mechanically by naming the row/record id or its Ian decision id anywhere in the reply. Once per object key.
    // Replay narrowing: self-assignment and literal suffixes via field + text or CONCAT(field, text), including
    // CAST(field AS nvarchar(max)), preserve the old words and are not treated as rewrites. State stops still count.
    // DOES NOT COVER: unread command shapes (dynamic SQL/ids, UPDATE aliases, wrappers), SendMessage, TaskStop, Stop-Process, STOP lane files,
    // Ian quoted only in Evidence, or an id-only reply that never says what it undoes or its cost (requested, not checked).
    // It cannot distinguish a cosmetic rewrite or permission restatement from a substantive undo; replay reports those false alarms.
    // SAME-CLASS MISSES: rewriting What to remove its only Ian quote cannot be detected from today's row text;
    // appending 'but only JM now' preserves the old words but can still narrow their meaning.

    public sealed record UndoneTarget(bool Board, int? Id, string Action, string? Lane = null, string? Name = null);
    public sealed record UndoneDocument(int Id, bool Board, string Kind, string Text);
    private static readonly Regex IanDecision = new(@"\bIan\b[^\r\n]{0,120}?#(?<id>\d{6,})\b", RegexOptions.CultureInvariant);
    private static readonly Regex SqlTokens = new(@"--[^\r\n]*|/\*[\s\S]*?\*/|N?'(?:''|[^'])*'|\[(?:\]\]|[^\]])*\]|[A-Za-z_]\w*|\d+|[^\s]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static Verdict UndoneRefusal(string reply, IEnumerable<UndoneTarget> targets, ISet<string> alreadyRefused,
        Func<UndoneTarget, UndoneDocument?> lookup)
    {
        foreach (var target in targets.Distinct())
        {
            if (target.Id is { } known && alreadyRefused.Contains(UndoneKey(target.Board, known))) continue;
            var doc = lookup(target);
            if (doc is null || !doc.Board && doc.Kind is not ("decision" or "dead-end")) continue;
            var words = IanWords(doc.Text);
            var decisions = IanDecision.Matches(doc.Text).Select(m => m.Groups["id"].Value).ToArray();
            if (words is null && (!doc.Board || decisions.Length == 0)) continue;
            var key = UndoneKey(doc.Board, doc.Id);
            if (alreadyRefused.Contains(key)) continue;
            if (decisions.Append(doc.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Any(id => Regex.IsMatch(reply, @"(?<![\w])#?\s*" + id + @"(?![\w])"))) continue;
            var label = (doc.Board ? "row " : "record #") + doc.Id;
            return new Verdict(true, key,
                $"BRAIN PUSH-BACK (undone): This turn {target.Action} {label} which carries Ian's words \"{Cut(words ?? "Ian decision #" + decisions[0], 120)}\"; " +
                "tell him in one line what it undoes and its cost, naming it.", label);
        }
        return new Verdict(false, null, "no unnamed undo of Ian's words");
    }

    private static string UndoneKey(bool board, int id) => "undone:" + (board ? "row:" : "record:") + id;

    /// <summary>SELECT only, no live-status/index filter. Evidence is deliberately absent.</summary>
    public static UndoneDocument? ReadUndone(UndoneTarget target, BrainDb brain, BrainDb board)
    {
        using var c = (target.Board ? board : brain).Command(target.Board
            ? "SELECT Id, State, What, DoneWhen FROM oversight.Commitment WHERE Id=@id"
            : target.Id is not null
                ? "SELECT Id, Kind, Description, Body FROM brain.Memory WHERE Id=@id"
                : "SELECT TOP (1) Id, Kind, Description, Body FROM brain.Memory WHERE Lane=@lane AND Name=@name " +
                  "AND RetiredAtUtc IS NOT NULL ORDER BY RetiredAtUtc DESC, Id DESC", 3);
        c.Parameters.Add("@id", SqlDbType.Int).Value = (object?)target.Id ?? DBNull.Value;
        if (!target.Board && target.Id is null)
        {
            c.Parameters.Add("@lane", SqlDbType.NVarChar, 60).Value = target.Lane!;
            c.Parameters.Add("@name", SqlDbType.NVarChar, 120).Value = target.Name!;
        }
        using var r = c.ExecuteReader();
        if (!r.Read()) return null;
        string S(int i) => r.IsDBNull(i) ? "" : r.GetString(i);
        return new UndoneDocument(r.GetInt32(0), target.Board, S(1), S(2) + "\n" + S(3));
    }

    public static IReadOnlyList<UndoneTarget> UndoneTargets(IReadOnlyList<WholeEv> history, int beforeLine = int.MaxValue,
        Func<string, string?>? readFile = null, IDictionary<WholeEv, IReadOnlyList<UndoneTarget>>? callCache = null)
    {
        var start = 0;
        for (var i = history.Count - 1; i >= 0; i--)
            if (history[i].Kind == WholeKind.Prompt && history[i].Tool == "human") { start = i + 1; break; }
        var targets = new List<UndoneTarget>();
        for (var i = start; i < history.Count; i++)
        {
            var call = history[i];
            if (call.Kind != WholeKind.Call || !call.Answered || call.Failed || call.AnswerLine >= beforeLine ||
                HookRefused.IsMatch(call.Output!) || Regex.IsMatch(call.Output!,
                    @"(?im)^\s*(?:Exit code\s*:?\s*[1-9]|Error:|Traceback \(|Msg \d+, Level|retired 0\b|Command running in background\b|Script running with cell ID\b|Process running with session ID\b)")) continue;
            if (call.Tool is not ("Bash" or "PowerShell")) continue;
            if (callCache is not null && callCache.TryGetValue(call, out var cached)) { targets.AddRange(cached); continue; }
            var targetStart = targets.Count;
            string? Read(string path, string? cwd)
            {
                var key = WholeTranscript.PathKey(path, cwd);
                if (key.IndexOfAny(new[] { '$', '`', '*', '?' }) >= 0) return null;
                // Prefer the transcript's content, even if a temporary SQL/script file has since been removed.
                for (var j = i; j >= 0; j--)
                {
                    var e = history[j];
                    if (!e.Answered || e.Failed || e.AnswerLine >= beforeLine) continue;
                    if (e.FilePath is not null && WholeTranscript.PathKey(e.FilePath, e.Cwd).Equals(key, StringComparison.OrdinalIgnoreCase))
                    {
                        if (e.Tool == "Write") return e.Input;
                        if (e.Tool is "Edit" or "MultiEdit") return null; // a patch is not a complete file
                    }
                    if (e.Tool is "Bash" or "PowerShell" && e.Input.Contains("<<'", StringComparison.Ordinal))
                        foreach (var (file, body) in WholeGate.WrittenHeredocs(e.Input, e.Cwd))
                            if (file.Equals(key, StringComparison.OrdinalIgnoreCase)) return body;
                }
                try { return readFile is not null ? readFile(key) : File.Exists(key) ? File.ReadAllText(key) : null; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
            }
            foreach (var (stage, cwd) in WholeGate.ResolvedStages(call.Input, call.Cwd) ?? new())
            {
                var args = WholeGate.ShellSplit(stage.StartsWith("& ", StringComparison.Ordinal) ? stage[2..] : stage, words: true);
                if (args is null || args.Count == 0) continue;
                args = args.Select(Unquote).ToList();
                string ProgramName(string a) => Path.GetFileName(a.Replace('\\', '/')).ToLowerInvariant();
                var program = ProgramName(args[0]);
                if (program is "python" or "python3" or "python.exe" or "py" or "py.exe")
                {
                    var script = 1;
                    while (script < args.Count && args[script] is "-I" or "-u" or "-B") script++;
                    if (script >= args.Count) continue;
                    if (args[script] == "-c" && script + 1 < args.Count)
                    {
                        targets.AddRange(PythonSql(args[script + 1]).SelectMany(SqlUndone));
                        continue;
                    }
                    if (args[script].StartsWith('-')) continue;
                    program = ProgramName(args[script]);
                    args = args.Skip(script).ToList();
                    if (program.EndsWith(".py", StringComparison.Ordinal) && program is not ("oq.py" or "oqwide.py" or "kor_brain.py"))
                    {
                        if (Read(args[0], cwd) is { } source) targets.AddRange(PythonSql(source).SelectMany(SqlUndone));
                        continue;
                    }
                }
                string? Option(params string[] names)
                {
                    var at = args.FindIndex(a => names.Contains(a, StringComparer.OrdinalIgnoreCase));
                    return at >= 0 && at + 1 < args.Count ? args[at + 1] : null;
                }
                if (program is "oq.py" or "oqwide.py" or "sqlcmd" or "sqlcmd.exe" or "invoke-sqlcmd")
                {
                    var sql = Option("-q", "-query") ?? (Option("-i", "-inputfile") is { } file ? Read(file, cwd) : null);
                    if (sql is not null) targets.AddRange(SqlUndone(sql));
                }
                else if (program is "kor" or "kor.exe")
                {
                    if (args.Count > 3 && args[1] == "recheck" && int.TryParse(args[2], out var id) && args[3] is "withdraw" or "supersede")
                        targets.Add(new UndoneTarget(false, id, "retired"));
                    else if (args.Count > 1 && args[1] == "record")
                        foreach (Match m in Regex.Matches(call.Output!, @"\(supersedes #(\d+)\)"))
                            targets.Add(new UndoneTarget(false, int.Parse(m.Groups[1].Value), "retired"));
                }
                else if (program == "kor_brain.py" && args.Count > 1 && args[1] == "retire" &&
                         Option("--lane") is { } lane && Option("--name") is { } name)
                    targets.Add(new UndoneTarget(false, null, "retired", lane, name));
            }
            if (callCache is not null) callCache[call] = targets.Skip(targetStart).ToArray();
        }
        return targets.Distinct().ToArray();
    }

    private static string Unquote(string value) => value.Length >= 2 && value[0] is '\'' or '"' && value[^1] == value[0] ? value[1..^1] : value;

    // Only literal SQL passed to an execute/run call, directly or through a literal variable. No eval/import or execution.
    private static IEnumerable<string> PythonSql(string source)
    {
        const string literal = "(?:\"\"\"[\\s\\S]*?\"\"\"|'''[\\s\\S]*?'''|\"(?:[^\"\\\\]|\\\\.)*\"|'(?:[^'\\\\]|\\\\.)*')";
        string Body(string s) => s.StartsWith("\"\"\"", StringComparison.Ordinal) || s.StartsWith("'''", StringComparison.Ordinal) ? s[3..^3] : Unquote(s);
        foreach (Match m in Regex.Matches(source, @"\.(?:execute|executemany|run)\(\s*(?<sql>" + literal + @")\s*[,)]")) yield return Body(m.Groups["sql"].Value);
        foreach (Match m in Regex.Matches(source, @"(?m)^\s*(?<name>\w+)\s*=\s*(?<sql>" + literal + @")\s*(?:$|;)"))
            if (Regex.IsMatch(source[(m.Index + m.Length)..], @"\.(?:execute|executemany|run)\(\s*" + Regex.Escape(m.Groups["name"].Value) + @"\s*[,)]"))
                yield return Body(m.Groups["sql"].Value);
    }

    private static IEnumerable<UndoneTarget> SqlUndone(string sql)
    {
        // Tokenise strings and comments BEFORE identifying SQL syntax: quoted examples cannot become UPDATEs or WHERE ids.
        var tokens = SqlTokens.Matches(sql).Select(m => m.Value).Where(t => !t.StartsWith("--", StringComparison.Ordinal) && !t.StartsWith("/*", StringComparison.Ordinal))
            .Select(t => t.StartsWith('[') ? t[1..^1] : t).ToArray();
        bool Is(int i, string s) => i < tokens.Length && tokens[i].Equals(s, StringComparison.OrdinalIgnoreCase);
        bool PredicateEnds(int i) => i >= tokens.Length || Regex.IsMatch(tokens[i], @"^(?i:AND|OR|SELECT|UPDATE|INSERT|DELETE|COMMIT|ROLLBACK|END|GO|OPTION|;|\))$");
        for (var i = 0; i < tokens.Length; i++)
        {
            if (!Is(i, "UPDATE")) continue;
            var table = i + 1;
            if (Is(table, "KorStandards") && Is(table + 1, ".")) table += 2;
            if (!Is(table, "oversight") || !Is(table + 1, ".") || !Is(table + 2, "Commitment") || !Is(table + 3, "SET")) continue;
            var where = table + 4;
            while (where < tokens.Length && !Is(where, "WHERE") && !Is(where, ";")) where++;
            if (!Is(where, "WHERE")) continue;
            var action = "";
            for (var s = table + 4; s + 2 < where; s++)
            {
                if (s != table + 4 && !Is(s - 1, ",")) continue;
                if (!Is(s + 1, "=")) continue;
                if (Is(s, "What") || Is(s, "DoneWhen"))
                {
                    var end = s + 2;
                    var depth = 0;
                    while (end < where)
                    {
                        if (depth == 0 && (Is(end, ",") || Is(end, "OUTPUT"))) break;
                        if (Is(end, "(")) depth++;
                        if (Is(end, ")")) depth--;
                        end++;
                    }
                    if (!PreservesWords(tokens[s], string.Join(" ", tokens[(s + 2)..end]))) action = "narrowed";
                }
                if (Is(s, "State") && Regex.IsMatch(tokens[s + 2], @"^(?i:N?'(?:dropped|blocked)')$")) action = "stopped";
            }
            if (action.Length == 0) continue;
            for (var w = where + 1; w < tokens.Length && !Is(w, ";") && !Is(w, "UPDATE") && !Is(w, "SELECT"); w++)
            {
                if (!Is(w, "Id")) continue;
                if (Is(w + 1, "=") && w + 2 < tokens.Length && int.TryParse(tokens[w + 2], out var id) && PredicateEnds(w + 3))
                    yield return new UndoneTarget(true, id, action);
                else if (Is(w + 1, "IN") && Is(w + 2, "("))
                {
                    var ids = new List<int>();
                    var end = w + 3;
                    while (end < tokens.Length && (int.TryParse(tokens[end], out _) || Is(end, ",")))
                    {
                        if (int.TryParse(tokens[end], out var item)) ids.Add(item);
                        end++;
                    }
                    if (Is(end, ")")) foreach (var item in ids) yield return new UndoneTarget(true, item, action);
                }
            }
        }
    }

    private static bool PreservesWords(string field, string expression)
    {
        var original = @"(?:" + field + @"|CAST\s*\(\s*" + field + @"\s+AS\s+nvarchar\s*\(\s*max\s*\)\s*\))";
        const string literal = @"N?'(?:''|[^'])*'";
        return Regex.IsMatch(expression, @"^\s*(?:" + original + @"(?:\s*\+\s*" + literal + @")*|CONCAT\s*\(\s*" + original +
            @"(?:\s*,\s*" + literal + @")+\s*\))\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
