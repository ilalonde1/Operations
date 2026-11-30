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
    // SendMessage: word-bounded stop/pause/hold/park/stand down in imperative position; excludes quotes, code, negations,
    // cancelled holds, possession, choices, report headings and described/proposed guards. A row number in the message wins;
    // otherwise named targets (For TOKEN, TOKEN: stop, stop TOKEN) and a hyphenated addressee bind OPEN/BLOCKED rows by What.
    // Records merely sharing a lane token never bind. One message's matches form one touched-object group.
    // T is the last human prompt's DateTimeOffset (peers do not reset it). Objects and decisions must strictly predate T.
    // Missing T is silent. Board What/DoneWhen citations resolve by #id to Kind=decision with case-sensitive whole-word Ian
    // anywhere in that decision's Description/Body. The row needs no Ian quote or proximity to its cited id.
    // A touched decision record uses that same Ian test and names itself. Read by id, including dropped/retired/superseded objects;
    // name-only retire resolves the most recently retired matching lane/name. Replay uses TODAY'S database text and named
    // files when their transcript contents are unavailable; this is not reconstruction of the historical database.
    // SATISFIED only by #id of an eligible earlier decision. Refusal lists at most five names, newest first, with the true count.
    // No earlier decision means no refusal; usage-limit errors are not replies. Once per object key.
    // Replay narrowing: self-assignment and literal suffixes via field + text or CONCAT(field, text), including
    // CAST(field AS nvarchar(max)), preserve the old words and are not treated as rewrites. State stops still count.
    // Literal rewrites retaining EVERY Ian-quoted span/reference, and literal REPLACE outside those spans, are corrections.
    // Same-name kor record restatements retain every span, or replace a bare quoted Yes with the entire permission question
    // as an affirmative clause, retaining its tonight-only limit. Other retire/withdraw commands still count.
    // DOES NOT COVER: unread command shapes (dynamic SQL/ids, UPDATE aliases, wrappers), TaskStop, Stop-Process, STOP lane files,
    // indirect stop/target syntax (e.g. "I need you to stop", "stop work relating to TOKEN"), or token-bound rows closed TODAY;
    // uncited decisions (including the actual #133131 permission on 11 Nov), or an id-only reply that never explains the undo.
    // A stop without a row number or a lane token in any row is unseen. Unrecognised reports may still look like orders.
    // SAME-CLASS MISSES: rewriting What to remove its only decision citation cannot be detected from today's row text;
    // preserving a quote while appending 'but only JM now' can still narrow its meaning. Today's text can match later accounts.

    public sealed record UndoneTarget(bool Board, int? Id, string Action, string? Lane = null, string? Name = null,
        string? Token = null, string? Replacement = null, IReadOnlyList<UndoneRewrite>? Rewrites = null, DateTimeOffset? AsOfUtc = null);
    public sealed record UndoneRewrite(string Field, string Expression);
    public sealed record UndoneDocument(int Id, bool Board, string Kind, string Text,
        string? What = null, string? DoneWhen = null, IReadOnlyList<UndoneDocument>? Matches = null, IReadOnlyList<int>? DecisionIds = null,
        DateTimeOffset? CreatedAtUtc = null, string? Name = null, IReadOnlyList<UndoneDocument>? Decisions = null);
    private static readonly Regex IanDecision = new(@"\bIan\b[^\r\n]{0,120}?#(?<id>\d{6,})\b", RegexOptions.CultureInvariant);
    private static readonly Regex SqlTokens = new(@"--[^\r\n]*|/\*[\s\S]*?\*/|N?'(?:''|[^'])*'|\[(?:\]\]|[^\]])*\]|[A-Za-z_]\w*|\d+|[^\s]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static Verdict UndoneRefusal(string reply, IEnumerable<UndoneTarget> targets, ISet<string> alreadyRefused,
        Func<UndoneTarget, UndoneDocument?> lookup)
    {
        if (Regex.IsMatch(reply, @"^\s*(?:You['’]re out of usage credits\b|You['’]ve hit your (?:usage )?limit\b|Usage limit (?:reached|exceeded)\b)", RegexOptions.IgnoreCase))
            return new Verdict(false, null, "usage-limit error, not a reply");
        foreach (var target in targets.Distinct())
        {
            if (target.AsOfUtc is not { } cut) continue;
            if (target.Id is { } known && alreadyRefused.Contains(UndoneKey(target.Board, known))) continue;
            var found = lookup(target);
            if (found is null) continue;
            var docs = (found.Matches ?? new[] { found }).Where(d => d.CreatedAtUtc < cut &&
                (target.Token is null || d.Board) && !PreservesIan(target, d)).ToArray();
            if (docs.Length == 0) continue;
            IEnumerable<UndoneDocument> Earlier(UndoneDocument d) =>
                (d.Board ? d.Decisions ?? Array.Empty<UndoneDocument>() : new[] { d }).Where(x => IsIanDecision(x) && x.CreatedAtUtc < cut);
            docs = docs.Where(d => Earlier(d).Any()).ToArray();
            var decisions = docs.SelectMany(Earlier).DistinctBy(d => d.Id)
                .OrderByDescending(d => d.CreatedAtUtc).ThenByDescending(d => d.Id).ToArray();
            if (decisions.Length == 0 || decisions.Any(d => NamesUndone(reply, d))) continue;
            var doc = docs[0];
            var key = UndoneKey(doc.Board, doc.Id);
            if (alreadyRefused.Contains(key)) continue;
            var label = (doc.Board ? "row " : "record #") + doc.Id;
            var names = string.Join(", ", decisions.Take(5).Select(d => $"#{d.Id} {Cut(d.Name ?? "(unnamed decision)", 120)}"));
            var count = decisions.Length == 1 ? "decision " : $"decisions ({decisions.Length} decisions; showing {Math.Min(5, decisions.Length)}) ";
            var through = doc.Board ? " (through " + (docs.Length == 1 ? "row " : "rows ") + string.Join(", ", docs.Select(d => d.Id)) + ")" : "";
            return new Verdict(true, key,
                $"BRAIN PUSH-BACK (undone): this undoes Ian's earlier {count}{names}{through}: say so and name it.", label);
        }
        return new Verdict(false, null, "no unnamed undo of Ian's words");
    }

    private static string UndoneKey(bool board, int id) => "undone:" + (board ? "row:" : "record:") + id;

    private static bool IsIanDecision(UndoneDocument d) => !d.Board && d.Kind == "decision" && Regex.IsMatch(d.Text, @"\bIan\b");

    private static bool NamesUndone(string reply, UndoneDocument d) =>
        Regex.IsMatch(reply, @"(?<![\w#])#" + d.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) + @"(?![\w])");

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

    /// <summary>SELECT only. By-id includes closed/retired objects; tokens bind open/blocked rows. Evidence is absent.</summary>
    public static UndoneDocument? ReadUndone(UndoneTarget target, BrainDb brain, BrainDb board)
    {
        if (target.AsOfUtc is not { } cut) return null;
        if (target.Token is { } tokens)
        {
            var matches = new List<UndoneDocument>();
            foreach (var token in tokens.Split('\n'))
            {
                using var query = board.Command(
                    "SELECT Id, State, What, DoneWhen, RecordedAtUtc FROM oversight.Commitment " +
                    "WHERE State IN (N'open',N'blocked') AND RecordedAtUtc < @asOf AND CHARINDEX(@token,What)>0 ORDER BY Id", 3);
                query.Parameters.Add("@token", SqlDbType.NVarChar, 120).Value = token;
                query.Parameters.Add("@asOf", SqlDbType.DateTime2).Value = cut.UtcDateTime;
                using var reader = query.ExecuteReader();
                while (reader.Read())
                {
                    string Cell(int i) => reader.IsDBNull(i) ? "" : reader.GetString(i);
                    var d = new UndoneDocument(reader.GetInt32(0), true, Cell(1), Cell(2) + "\n" + Cell(3), Cell(2), Cell(3), CreatedAtUtc: UndoneInstant(reader, 4));
                    if (Regex.IsMatch(Cell(2), @"(?<![\w-])" + Regex.Escape(token) + @"(?![\w-])", RegexOptions.IgnoreCase)) matches.Add(d);
                }
            }
            if (matches.Count == 0) return null;
            var docs = CarriedDecisions(matches.DistinctBy(d => d.Id).ToArray(), brain, cut);
            return docs[0] with { Matches = docs };
        }
        using var c = (target.Board ? board : brain).Command(target.Board
            ? "SELECT Id, State, What, DoneWhen, RecordedAtUtc, NULL FROM oversight.Commitment WHERE Id=@id AND RecordedAtUtc < @asOf"
            : target.Id is not null
                ? "SELECT Id, Kind, Description, Body, CreatedAtUtc, Name FROM brain.Memory WHERE Id=@id AND CreatedAtUtc < @asOf"
                : "SELECT TOP (1) Id, Kind, Description, Body, CreatedAtUtc, Name FROM brain.Memory WHERE Lane=@lane AND Name=@name " +
                  "AND CreatedAtUtc < @asOf AND RetiredAtUtc IS NOT NULL ORDER BY RetiredAtUtc DESC, Id DESC", 3);
        c.Parameters.Add("@id", SqlDbType.Int).Value = (object?)target.Id ?? DBNull.Value;
        c.Parameters.Add("@asOf", SqlDbType.DateTime2).Value = cut.UtcDateTime;
        if (!target.Board && target.Id is null)
        {
            c.Parameters.Add("@lane", SqlDbType.NVarChar, 60).Value = target.Lane!;
            c.Parameters.Add("@name", SqlDbType.NVarChar, 120).Value = target.Name!;
        }
        UndoneDocument found;
        using (var r = c.ExecuteReader())
        {
            if (!r.Read()) return null;
            string S(int i) => r.IsDBNull(i) ? "" : r.GetString(i);
            found = new UndoneDocument(r.GetInt32(0), target.Board, S(1), S(2) + "\n" + S(3), S(2), S(3),
                CreatedAtUtc: UndoneInstant(r, 4), Name: S(5));
        }
        // Close the first reader before resolving citations on this same connection (MARS is not required).
        return CarriedDecisions(new[] { found }, brain, cut)[0];
    }

    private static DateTimeOffset UndoneInstant(IDataRecord reader, int column) => reader.GetValue(column) switch
    {
        DateTimeOffset offset => offset,
        DateTime utc => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)),
        _ => throw new InvalidOperationException("Undone object has no creation instant")
    };

    // Citations are ids, not proximity to Ian's name in the row. Both lookup paths use the same strict prompt cut.
    private static UndoneDocument[] CarriedDecisions(UndoneDocument[] docs, BrainDb brain, DateTimeOffset cut)
    {
        int[] Refs(string text) => Regex.Matches(text, @"#(\d+)\b").Select(m => int.TryParse(m.Groups[1].Value, out var id) ? id : 0)
            .Where(id => id > 0).Distinct().ToArray();
        var ids = docs.Where(d => d.Board).SelectMany(d => Refs(d.Text)).Distinct().ToArray();
        if (ids.Length == 0) return docs;
        // Numeric ids only, parsed above; parameters keep historical text entirely out of the SQL syntax.
        using var c = brain.Command("SELECT Id, Description, Body, Name, CreatedAtUtc FROM brain.Memory WHERE Kind=N'decision' AND CreatedAtUtc < @asOf AND Id IN (" +
            string.Join(",", ids.Select((_, i) => "@d" + i)) + ")", 3);
        c.Parameters.Add("@asOf", SqlDbType.DateTime2).Value = cut.UtcDateTime;
        for (var i = 0; i < ids.Length; i++) c.Parameters.Add("@d" + i, SqlDbType.Int).Value = ids[i];
        var decisions = new Dictionary<int, UndoneDocument>();
        using var r = c.ExecuteReader();
        while (r.Read())
        {
            string S(int i) => r.IsDBNull(i) ? "" : r.GetString(i);
            var decision = new UndoneDocument(r.GetInt32(0), false, "decision", S(1) + "\n" + S(2),
                CreatedAtUtc: UndoneInstant(r, 4), Name: S(3));
            if (IsIanDecision(decision)) decisions.Add(decision.Id, decision);
        }
        return docs.Select(d => d with { Decisions = Refs(d.Text).Where(decisions.ContainsKey).Select(id => decisions[id]).ToArray(),
            DecisionIds = Refs(d.Text).Where(decisions.ContainsKey).ToArray() }).ToArray();
    }

    public static IReadOnlyList<UndoneTarget> UndoneTargets(IReadOnlyList<WholeEv> history, int beforeLine = int.MaxValue,
        Func<string, string?>? readFile = null, IDictionary<WholeEv, IReadOnlyList<UndoneTarget>>? callCache = null)
    {
        var start = 0;
        DateTimeOffset? cut = null;
        for (var i = history.Count - 1; i >= 0; i--)
            if (history[i].Line < beforeLine && history[i].Kind == WholeKind.Prompt && history[i].Tool == "human")
            { start = i + 1; cut = history[i].Timestamp; break; }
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
                var text = StopProse(call.Input);
                var hasOrder = Regex.Matches(text, StopVerb, RegexOptions.IgnoreCase).Any(m => IsStopOrder(text, m));
                var rows = hasOrder ? Regex.Matches(text, @"\b(?:board\s+)?row\s+#?(?<id>\d+)\b", RegexOptions.IgnoreCase)
                    .Select(m => int.TryParse(m.Groups["id"].Value, out var id) ? id : 0).Where(id => id > 0).Distinct().ToArray() : Array.Empty<int>();
                var stops = rows.Length > 0 ? rows.Select(id => new UndoneTarget(true, id, "stopped")).ToArray() :
                    tokens.Length == 0 ? Array.Empty<UndoneTarget>() : new[] { new UndoneTarget(true, null, "stopped", Token: string.Join("\n", tokens)) };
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
        return targets.Select(t => t with { AsOfUtc = cut }).Distinct().ToArray();
    }

    private static string Unquote(string value) => value.Length >= 2 && value[0] is '\'' or '"' && value[^1] == value[0] ? value[1..^1] : value;

    private const string StopVerb = @"(?<![\w-])(?:stop|pause|hold|park|stand[ -]down)(?![\w-])";
    // Mask quoted prose and code before looking for a directive. Apostrophes within words are not quote delimiters.
    private static string StopProse(string text) => Regex.Replace(text,
        "```[\\s\\S]*?```|~~~[\\s\\S]*?~~~|`[^`]*`|\"[^\"]*\"|“[^”]*”|‘[^’]*’|(?<!\\w)'[^'\\r\\n]*'(?!\\w)", " ");

    private static IEnumerable<string> LaneStops(WholeEv call)
    {
        var text = StopProse(call.Input);
        var orders = Regex.Matches(text, StopVerb, RegexOptions.IgnoreCase)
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
        // A clock-qualified stop in a past report, a numbered execution report, and procedure branches are not orders.
        if (Regex.IsMatch(before, @"\b\d{1,2}:\d{2}\s*$") ||
            Regex.IsMatch(after, @"^\s*:\s*\S+(?:\s+\S+)?\s+\d{1,2}:\d{2}:\d{2}\b") ||
            Regex.IsMatch(before, @"\b(?:briefed|described)\b[^\r\n]*\borders?\s*:\s*$", RegexOptions.IgnoreCase) ||
            Regex.IsMatch(before, @"\bExit\s+\d+\s*\([^)]*\)\s*:\s*$", RegexOptions.IgnoreCase)) return false;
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
