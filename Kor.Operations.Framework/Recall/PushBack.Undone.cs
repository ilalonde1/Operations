using System.Data;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Whole;

namespace Kor.Operations.Framework.Recall;

public static partial class PushBack
{
    // RULE 6, UNDONE (row 2096, Office #133228).
    // COVERS: completed, not failed shell/SendMessage calls since the last HUMAN prompt (RULE 4's window; peers do not reset it).
    // A background-launch acknowledgment is not completion; later TaskOutput-based completion is an unread shape.
    // Literal UPDATE oversight.Commitment SET State='dropped'|'blocked', What=... or DoneWhen=... WHERE Id=N / Id IN (...),
    // through oq.py/sqlcmd/Invoke-Sqlcmd, a named SQL file, or a Python execute/run literal (including a literal variable).
    // kor recheck ID withdraw|supersede; kor_brain.py retire --lane L --name N; kor record's completed 'supersedes #ID' result.
    // SendMessage: word-bounded stop/pause/hold/park/stand down, case-insensitive, in imperative position; excludes quotes,
    // code, negations, cancelled holds, possession, and modal choices. Named targets (For TOKEN, TOKEN: stop, stop TOKEN)
    // and a hyphenated addressee are SELECTed by text,
    // with token boundaries. Tokens are upper-case hyphenated names containing a letter, not incidental host/file mentions,
    // in OPEN/BLOCKED What/DoneWhen and CURRENT, nonretired decisions. One message's matches form one touched-object group.
    // Rows quote Ian in What OR DoneWhen: RULE 1's IanWords (case-sensitive Ian, <=120 characters before a 6..300-character
    // single/double/curly-double quote on the same line), OR Ian followed within 120 same-line characters by # and 6+ digits.
    // Records use RULE 1's decision/dead-end + IanWords test. Read by id, including dropped/retired/superseded objects;
    // name-only retire resolves the most recently retired matching lane/name. Replay uses TODAY'S database text and named
    // files when their transcript contents are unavailable; this is not reconstruction of the historical database.
    // SATISFIED mechanically by naming the row/record id or its Ian decision id anywhere in the reply. Once per object key.
    // For a lane group, ANY matching object's id suffices. Carried #NNNNNN references also qualify when a SELECT confirms
    // a decision record mentioning Ian, including references more than 120 characters after Ian in a later account.
    // Replay narrowing: self-assignment and literal suffixes via field + text or CONCAT(field, text), including
    // CAST(field AS nvarchar(max)), preserve the old words and are not treated as rewrites. State stops still count.
    // Literal rewrites retaining EVERY Ian-quoted span/reference, and literal REPLACE outside those spans, are corrections.
    // Same-name kor record restatements retain every span, or replace a bare quoted Yes with the entire permission question
    // as an affirmative clause, retaining its tonight-only limit. Other retire/withdraw commands still count.
    // DOES NOT COVER: unread command shapes (dynamic SQL/ids, UPDATE aliases, wrappers), TaskStop, Stop-Process, STOP lane files,
    // indirect stop/target syntax (e.g. "I need you to stop", "stop work relating to TOKEN"), or closed rows/retired records;
    // Ian quoted only in Evidence, or an id-only reply that never says what it undoes or its cost (requested, not checked).
    // Token co-occurrence does not prove that every matching record's permission is undone; replay names such false alarms.
    // Reports and proposed conditional procedures can still look like orders; an addressee can match unrelated permissions.
    // SAME-CLASS MISSES: rewriting What to remove its only Ian quote cannot be detected from today's row text;
    // preserving a quote while appending 'but only JM now' can still narrow its meaning. Today's text can match later accounts.

    public sealed record UndoneTarget(bool Board, int? Id, string Action, string? Lane = null, string? Name = null,
        string? Token = null, string? Replacement = null, IReadOnlyList<UndoneRewrite>? Rewrites = null);
    public sealed record UndoneRewrite(string Field, string Expression);
    public sealed record UndoneDocument(int Id, bool Board, string Kind, string Text,
        string? What = null, string? DoneWhen = null, IReadOnlyList<UndoneDocument>? Matches = null, IReadOnlyList<int>? DecisionIds = null);
    private static readonly Regex IanDecision = new(@"\bIan\b[^\r\n]{0,120}?#(?<id>\d{6,})\b", RegexOptions.CultureInvariant);
    private static readonly Regex SqlTokens = new(@"--[^\r\n]*|/\*[\s\S]*?\*/|N?'(?:''|[^'])*'|\[(?:\]\]|[^\]])*\]|[A-Za-z_]\w*|\d+|[^\s]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static Verdict UndoneRefusal(string reply, IEnumerable<UndoneTarget> targets, ISet<string> alreadyRefused,
        Func<UndoneTarget, UndoneDocument?> lookup)
    {
        foreach (var target in targets.Distinct())
        {
            if (target.Id is { } known && alreadyRefused.Contains(UndoneKey(target.Board, known))) continue;
            var found = lookup(target);
            if (found is null) continue;
            var docs = (found.Matches ?? new[] { found }).Where(QuotesIan).ToArray();
            if (docs.Length == 0) continue;
            // A lane can be named by several rows/decisions. Any one of their identifiers satisfies this stop.
            if (docs.Any(d => NamesUndone(reply, d))) continue;
            var doc = docs[0];
            if (PreservesIan(target, doc)) continue;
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

    private static bool QuotesIan(UndoneDocument d) => (d.Board || d.Kind is "decision" or "dead-end") &&
        (IanWords(d.Text) is not null || d.Board && IanDecision.IsMatch(d.Text));

    private static bool NamesUndone(string reply, UndoneDocument d) => IanDecision.Matches(d.Text)
        .Select(m => m.Groups["id"].Value).Concat((d.DecisionIds ?? Array.Empty<int>()).Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)))
        .Append(d.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))
        .Any(id => Regex.IsMatch(reply, @"(?<![\w])#?\s*" + id + @"(?![\w])"));

    private static string[] IanSpans(string text) => IanQuote.Matches(text)
        .Select(m => (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Trim())
        .Concat(IanDecision.Matches(text).Select(m => "#" + m.Groups["id"].Value)).Distinct().ToArray();

    private static bool PreservesIan(UndoneTarget target, UndoneDocument doc)
    {
        if (target.Action == "stopped") return false;
        if (target.Replacement is { } replacement)
        {
            var spans = IanSpans(doc.Text);
            if (spans.Length > 0 && spans.All(s => replacement.Contains(s, StringComparison.Ordinal))) return true;
            // A quoted "Yes!!!" answers the following permission question. Preserve that entire clause and its tonight limit.
            if (spans.Length == 1 && Regex.IsMatch(spans[0], @"^(?i:yes)[! .]*$"))
            {
                var question = Regex.Match(doc.Text, @"question:\s*may (?<subject>\w+) (?<permission>[^.\r\n]+)\.", RegexOptions.IgnoreCase);
                if (question.Success)
                {
                    var clause = question.Groups["subject"].Value + " may " + question.Groups["permission"].Value;
                    return replacement.Contains(clause, StringComparison.OrdinalIgnoreCase) &&
                        (!doc.Text.Contains("tonight's run only", StringComparison.OrdinalIgnoreCase) ||
                         replacement.Contains("tonight's run only", StringComparison.OrdinalIgnoreCase));
                }
            }
            return false;
        }
        if (target.Rewrites is not { Count: > 0 } rewrites) return false;
        foreach (var rewrite in rewrites)
        {
            var old = rewrite.Field.Equals("What", StringComparison.OrdinalIgnoreCase) ? doc.What ?? doc.Text : doc.DoneWhen ?? doc.Text;
            var spans = IanSpans(old);
            if (spans.Length == 0) return false;
            const string literal = @"N?'(?:''|[^'])*'";
            var expression = rewrite.Expression;
            if (Regex.IsMatch(expression, "^" + literal + "$", RegexOptions.IgnoreCase))
            {
                if (!spans.All(s => SqlLiteral(expression).Contains(s, StringComparison.Ordinal))) return false;
                continue;
            }
            var replace = Regex.Match(expression, @"^REPLACE\s*\(\s*(?:" + rewrite.Field + @"|CAST\s*\(\s*" + rewrite.Field +
                @"\s+AS\s+nvarchar\s*\(\s*max\s*\)\s*\))\s*,\s*(?<from>" + literal + @")\s*,\s*(?<to>" + literal + @")\s*\)$", RegexOptions.IgnoreCase);
            if (!replace.Success) return false;
            var from = SqlLiteral(replace.Groups["from"].Value);
            var to = SqlLiteral(replace.Groups["to"].Value);
            if (from.Length == 0 || spans.Any(s => (s.Contains(from, StringComparison.OrdinalIgnoreCase) ||
                    from.Contains(s, StringComparison.OrdinalIgnoreCase)) && !to.Contains(s, StringComparison.Ordinal))) return false;
        }
        return true;
    }

    private static string SqlLiteral(string text) => text[(text.StartsWith("N", StringComparison.OrdinalIgnoreCase) ? 2 : 1)..^1].Replace("''", "'", StringComparison.Ordinal);

    /// <summary>SELECT only, no live-status/index filter. Evidence is deliberately absent.</summary>
    public static UndoneDocument? ReadUndone(UndoneTarget target, BrainDb brain, BrainDb board)
    {
        if (target.Token is { } tokens)
        {
            var matches = new List<UndoneDocument>();
            foreach (var token in tokens.Split('\n'))
            foreach (var isBoard in new[] { false, true })
            {
                using var query = (isBoard ? board : brain).Command(isBoard
                    ? "SELECT Id, State, What, DoneWhen FROM oversight.Commitment WHERE State IN (N'open',N'blocked') AND " +
                      "(CHARINDEX(@token,What)>0 OR CHARINDEX(@token,DoneWhen)>0) ORDER BY Id"
                    : "SELECT Id, Kind, Description, Body FROM brain.Memory WHERE Kind=N'decision' AND Status=N'current' AND RetiredAtUtc IS NULL AND " +
                      "(CHARINDEX(@token,Description)>0 OR CHARINDEX(@token,Body)>0) ORDER BY Id", 3);
                query.Parameters.Add("@token", SqlDbType.NVarChar, 120).Value = token;
                using var reader = query.ExecuteReader();
                while (reader.Read())
                {
                    string Cell(int i) => reader.IsDBNull(i) ? "" : reader.GetString(i);
                    var d = new UndoneDocument(reader.GetInt32(0), isBoard, Cell(1), Cell(2) + "\n" + Cell(3), Cell(2), Cell(3));
                    if (Regex.IsMatch(d.Text, @"(?<![\w-])" + Regex.Escape(token) + @"(?![\w-])", RegexOptions.IgnoreCase) && QuotesIan(d)) matches.Add(d);
                }
            }
            if (matches.Count == 0) return null;
            var docs = CarriedDecisions(matches.DistinctBy(d => (d.Board, d.Id)).ToArray(), brain);
            return docs[0] with { Matches = docs };
        }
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
        return new UndoneDocument(r.GetInt32(0), target.Board, S(1), S(2) + "\n" + S(3), S(2), S(3));
    }

    // The lane lookup can match a later account of the stop. Its earlier Ian decision ids still satisfy the rule:
    // do not require the literal word Ian to occur within 120 characters of every reference in that account.
    private static UndoneDocument[] CarriedDecisions(UndoneDocument[] docs, BrainDb brain)
    {
        int[] Refs(string text) => Regex.Matches(text, @"#(\d{6,})\b").Select(m => int.TryParse(m.Groups[1].Value, out var id) ? id : 0)
            .Where(id => id > 0).Distinct().ToArray();
        var ids = docs.SelectMany(d => Refs(d.Text)).Distinct().ToArray();
        if (ids.Length == 0) return docs;
        // Numeric ids only, parsed above; parameters keep historical text entirely out of the SQL syntax.
        using var c = brain.Command("SELECT Id, Description, Body FROM brain.Memory WHERE Kind=N'decision' AND Id IN (" +
            string.Join(",", ids.Select((_, i) => "@d" + i)) + ")", 3);
        for (var i = 0; i < ids.Length; i++) c.Parameters.Add("@d" + i, SqlDbType.Int).Value = ids[i];
        var decisions = new HashSet<int>();
        using var r = c.ExecuteReader();
        while (r.Read())
            if (Regex.IsMatch((r.IsDBNull(1) ? "" : r.GetString(1)) + "\n" + (r.IsDBNull(2) ? "" : r.GetString(2)), @"\bIan\b"))
                decisions.Add(r.GetInt32(0));
        return docs.Select(d => d with { DecisionIds = Refs(d.Text).Where(decisions.Contains).ToArray() }).ToArray();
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
            if (call.Tool is not ("Bash" or "PowerShell" or "SendMessage")) continue;
            if (callCache is not null && callCache.TryGetValue(call, out var cached)) { targets.AddRange(cached); continue; }
            var targetStart = targets.Count;
            if (call.Tool == "SendMessage")
            {
                var tokens = LaneStops(call).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var stops = tokens.Length == 0 ? Array.Empty<UndoneTarget>() :
                    new[] { new UndoneTarget(false, null, "stopped", Token: string.Join("\n", tokens)) };
                targets.AddRange(stops);
                if (callCache is not null) callCache[call] = stops;
                continue;
            }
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
                            targets.Add(new UndoneTarget(false, int.Parse(m.Groups[1].Value), "retired", Replacement: Option("--says")));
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

    private static IEnumerable<string> LaneStops(WholeEv call)
    {
        // Mask quoted prose and code before looking for a directive. Apostrophes within words are not quote delimiters.
        var text = Regex.Replace(call.Input, "```[\\s\\S]*?```|~~~[\\s\\S]*?~~~|`[^`]*`|\"[^\"]*\"|“[^”]*”|‘[^’]*’|(?<!\\w)'[^'\\r\\n]*'(?!\\w)", " ");
        var orders = Regex.Matches(text, @"(?<![\w-])(?:stop|pause|hold|park|stand[ -]down)(?![\w-])", RegexOptions.IgnoreCase)
            .Where(m => IsStopOrder(text, m)).ToArray();
        if (orders.Length == 0) yield break;
        const string token = @"(?<![\w-])(?=[A-Z0-9-]*[A-Z])[A-Z0-9]+(?:-[A-Z0-9]+)+(?![\w-])";
        // A stop of a watcher must not borrow a machine name elsewhere in its instructions and retire that machine's permissions.
        foreach (Match m in Regex.Matches(text[..orders[0].Index], @"\b(?i:for)\s+(?<token>" + token + ")")) yield return m.Groups["token"].Value;
        foreach (var order in orders)
        {
            var address = Regex.Match(text[..order.Index], @"(?<token>" + token + @")\s*:\s*(?:(?i:OverLORD|please)\s+)*$");
            if (address.Success) yield return address.Groups["token"].Value;
            var subjects = Regex.Match(text[(order.Index + order.Length)..], @"^\s*[:\-]?\s*(?:(?i:the|lane|job|work on)\s+)*(?<token>" + token +
                @")(?:\s*(?:,|(?i:and))\s*(?<token>" + token + "))*");
            foreach (System.Text.RegularExpressions.Capture subject in subjects.Groups["token"].Captures) yield return subject.Value;
        }
        if (call.Addressee is { Length: > 0 and <= 120 } lane &&
            Regex.IsMatch(lane, @"^[\w]+(?:-[\w]+)+$")) yield return lane;
    }

    private static bool IsStopOrder(string text, Match verb)
    {
        var before = text[..verb.Index];
        var after = text[(verb.Index + verb.Length)..];
        if (Regex.IsMatch(before, @"\b(?:do\s+not|don['’]t|never|not|no\s+need\s+to)(?:[,\s]+(?:ever|please|now|yet))*\s*$", RegexOptions.IgnoreCase)) return false;
        if (Regex.IsMatch(after, @"^\s+(?:no|nothing|cancelled|canceled|lifted|released|script|input|hook|timeout|refusing)\b", RegexOptions.IgnoreCase)) return false;
        if (Regex.IsMatch(before, @"\b(?:your call|options?|choice)\s*:\s*$", RegexOptions.IgnoreCase)) return false;
        var clause = before[(before.LastIndexOfAny(new[] { '.', '!', '?', ';', '\n' }) + 1)..];
        if (Regex.IsMatch(clause, @"\b(?:would|could|may|might)\b", RegexOptions.IgnoreCase)) return false;
        // Imperative position, not "the rules hold", "you hold the role", or "a stop was reported".
        return Regex.IsMatch(before, @"(?:^|[.!?;:\n])\s*(?:[-*\d.)]+\s*)?(?:(?:OverLORD|please)\s+)*$", RegexOptions.IgnoreCase) ||
            Regex.IsMatch(before, @"\b(?:OverLORD|then|and|you must)\s+(?:please\s+)?$", RegexOptions.IgnoreCase);
    }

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
            var rewrites = new List<UndoneRewrite>();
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
                    var expression = string.Join(" ", tokens[(s + 2)..end]);
                    if (!PreservesWords(tokens[s], expression))
                    {
                        if (action != "stopped") action = "narrowed";
                        rewrites.Add(new UndoneRewrite(tokens[s], expression));
                    }
                }
                if (Is(s, "State") && Regex.IsMatch(tokens[s + 2], @"^(?i:N?'(?:dropped|blocked)')$")) action = "stopped";
            }
            if (action.Length == 0) continue;
            for (var w = where + 1; w < tokens.Length && !Is(w, ";") && !Is(w, "UPDATE") && !Is(w, "SELECT"); w++)
            {
                if (!Is(w, "Id")) continue;
                if (Is(w + 1, "=") && w + 2 < tokens.Length && int.TryParse(tokens[w + 2], out var id) && PredicateEnds(w + 3))
                    yield return new UndoneTarget(true, id, action, Rewrites: rewrites);
                else if (Is(w + 1, "IN") && Is(w + 2, "("))
                {
                    var ids = new List<int>();
                    var end = w + 3;
                    while (end < tokens.Length && (int.TryParse(tokens[end], out _) || Is(end, ",")))
                    {
                        if (int.TryParse(tokens[end], out var item)) ids.Add(item);
                        end++;
                    }
                    if (Is(end, ")")) foreach (var item in ids) yield return new UndoneTarget(true, item, action, Rewrites: rewrites);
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
