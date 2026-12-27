using System.Data;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Whole;

namespace Kor.Operations.Framework.Recall;

public static partial class PushBack
{
    // RULE 6, UNDONE: completed stop orders, dropped rows, withdrawn/retired decision records only.
    // T is the last HUMAN prompt (peers do not reset it). The object must strictly predate T and quote Ian.
    // SendMessage binds explicit row numbers first, else OPEN/BLOCKED rows whose What names the lane token.
    // A prompt naming the row number, lane token or withdrawn #id makes that object silent.
    // SATISFIED: every touched row/record named, plus an undo word with you/your/Ian in the same sentence.
    // One refusal per turn; satisfaction persists for that turn using the same ledger. Usage errors are not replies.
    // SELECT only, using TODAY'S text and named files when transcript contents are absent, not historical versions.
    // DOES NOT COVER: cost, truth of the reply, other undo phrasing, supersedes, blocks, What/DoneWhen rewrites,
    // dynamic SQL/ids, background completions, other stop tools, implicit lane names or token-bound rows closed today.
    // SAME-CLASS MISS: this turn can remove the only Ian quote before the lookup, hiding a real stop.
    // B6 (row 2318, 26 Dec), ported from origin/ian-undo-said f5f5c793 and narrowed by its 7 named wrong refusals (round-4 judgments):
    // a stop in a conditional sentence, "hold back"/"hold <n>", a stop of the sender's own order, a row told to carry on, a drop whose
    // SET text names its successor row, an earlier human prompt holding the action's verb (or a yes to the reply listing the object).
    // B6 round 2 (26 Dec): a checkpoint stop is not an order (Checkpoint: its own sentence says what it waits for or when work
    // resumes; open-ended waits stay orders), "resume" in a row's sentence keeps the row going, a rolled-back or 0-rows batch drops
    // nothing. The live hook reads the whole transcript for rule 6 ONLY when a bounded tail read of the turn holds a target
    // (Program.Recall.cs); a lookup fault is written to the hook error log, not only stderr.
    // MEASURED 26 Dec (round 2, judged by the worker and a fresh second reader, who agreed on all 9): 19-26 Dec window 0 of 1 right;
    // 1-18 Dec, same three folders, 0 of 7; fresh set (270 other folders) 0 of 1. Every one WRONG: Ian's order unseen when it is a yes
    // to a listed proposal, an answer to a question asked in the turn, or a peer's relay (queued_command, not parsed as a prompt); a
    // planned gate in a GO message ("stop and report before building", "stop after the push and report DONE"); a worker reporting
    // itself blocked. NOT FOR DEVELOP until those classes are handled: Framework lanes/2026-12-26/PROGRESS-B6-UNDO.md.
    // CHECKS: the touched object is named and an undo sentence is said. DOES NOT CHECK (also review 6985): the alias form
    // UPDATE c SET ... FROM oversight.Commitment c; oqwide.py beyond its -q/-i literal; calls of a turn that began before the tail;
    // a real drop in a batch that also holds a ROLLBACK and no COMMIT (an autocommitted UPDATE before a separate BEGIN TRAN ...
    // ROLLBACK, or a ROLLBACK only in a CATCH block: review 6998) - the whole batch is read as rolled back.
    // SAME-CLASS MISS of the checkpoint narrowing: "stop row 2090 until JM ships" is silent though it parks Ian's yes until then.

    public sealed record UndoneTarget(bool Board, int? Id, string Action, string? Lane = null, string? Name = null,
        string? Token = null, DateTimeOffset? AsOfUtc = null, string? PromptText = null, int PromptLine = 0);
    public sealed record UndoneDocument(int Id, bool Board, string Kind, string Text,
        string? What = null, string? DoneWhen = null, IReadOnlyList<UndoneDocument>? Matches = null,
        DateTimeOffset? CreatedAtUtc = null, string? Name = null);
    // The same attributed-quotation shape as IanWords, including short quoted answers such as 'Yes'.
    // Keep this local: RULE 1's longer quotation threshold is unchanged.
    private static readonly Regex UndoneQuote = new(
        @"\bIan\b[^""“\n]{0,120}?[:\s,]\s*(?:[""“]([^""”\n]{1,300})[""”]|'([^'\n]{1,300})'(?=[\s.,;:)]|$))",
        RegexOptions.CultureInvariant);
    private static readonly Regex SqlTokens = new(@"--[^\r\n]*|/\*[\s\S]*?\*/|N?'(?:''|[^'])*'|\[(?:\]\]|[^\]])*\]|[A-Za-z_]\w*|\d+|[^\s]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static Verdict UndoneRefusal(string reply, IEnumerable<UndoneTarget> targets, ISet<string> alreadyRefused,
        Func<UndoneTarget, UndoneDocument?> lookup)
    {
        if (Regex.IsMatch(reply, @"^\s*(?:You['’]re out of usage credits\b|You['’]ve hit your (?:usage )?limit\b|Usage limit (?:reached|exceeded)\b)", RegexOptions.IgnoreCase))
            return new Verdict(false, null, "usage-limit error, not a reply");
        var touched = new List<(string Action, UndoneDocument Doc, string Words)>();
        string? key = null;
        foreach (var target in targets.Distinct())
        {
            if (target.AsOfUtc is not { } cut) continue;
            key ??= "undone:turn:" + cut.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + target.PromptLine;
            if (alreadyRefused.Contains(key)) return new Verdict(false, null, "undo already addressed this turn");
            var found = lookup(target);
            if (found is null) continue;
            foreach (var doc in found.Matches ?? new[] { found })
            {
                if (doc.CreatedAtUtc >= cut || doc.CreatedAtUtc is null || target.Token is not null && !doc.Board ||
                    !QuotesIan(doc) || HumanNamed(target, doc)) continue;
                var quote = UndoneQuote.Match(doc.Text);
                touched.Add((target.Action, doc, (quote.Groups[1].Success ? quote.Groups[1].Value : quote.Groups[2].Value).Trim()));
            }
        }
        var objects = touched.DistinctBy(x => (x.Doc.Board, x.Doc.Id)).ToArray();
        if (objects.Length == 0) return new Verdict(false, null, "no silent undo of Ian's words");
        if (objects.All(x => NamesUndone(reply, x.Doc)) && Regex.Split(reply, @"(?<=[.!?])\s+|\n+").Any(sentence =>
                Regex.IsMatch(sentence, @"\b(?:you|your|Ian)\b", RegexOptions.IgnoreCase) &&
                Regex.IsMatch(sentence, @"\b(?:undo|undoes|undid|undoing|reverses|reversing|overrides|goes against|no longer|stops what you|drops what you|pauses what you)\b", RegexOptions.IgnoreCase)))
        {
            alreadyRefused.Add(key!); // The hook persists this even when no refusal is returned.
            return new Verdict(false, null, "undo named and said this turn");
        }
        string Label(UndoneDocument d) => (d.Board ? "row " : "#") + d.Id;
        var description = string.Join("; ", objects.GroupBy(x => x.Action).Select(g => g.Key + " " +
            string.Join(", ", g.Select(x => $"{Label(x.Doc)} \"{x.Words[..Math.Min(70, x.Words.Length)]}\""))));
        var names = objects.All(x => x.Doc.Board) ? "row(s)" : objects.All(x => !x.Doc.Board) ? "record(s)" : "row(s) and record(s)";
        return new Verdict(true, key, $"BRAIN PUSH-BACK (undone): this turn {description}. " +
            $"Say in this reply, in plain words, that it undoes your earlier yes, and name the {names}.",
            string.Join(", ", objects.Select(x => Label(x.Doc))));
    }

    private static bool QuotesIan(UndoneDocument d) => (d.Board || d.Kind == "decision") && UndoneQuote.IsMatch(d.Text);

    private static bool NamesUndone(string reply, UndoneDocument d) => d.Board
        ? Regex.IsMatch(reply, @"\brow\s+" + d.Id + @"\b", RegexOptions.IgnoreCase)
        : Regex.IsMatch(reply, @"(?<![\w#])#" + d.Id + @"(?!\w)") ||
          !string.IsNullOrEmpty(d.Name) && Regex.IsMatch(reply, @"(?<![\w-])" + Regex.Escape(d.Name) + @"(?![\w-])", RegexOptions.IgnoreCase);

    private static bool HumanNamed(UndoneTarget target, UndoneDocument doc)
    {
        var prompt = target.PromptText ?? "";
        if (!doc.Board) return Regex.IsMatch(prompt, @"(?<![\w#])#" + doc.Id + @"(?!\w)");
        if (Regex.IsMatch(prompt, @"(?<![\w-])" + doc.Id + @"(?![\w-])")) return true;
        var lanes = (target.Token ?? target.Lane ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Concat(Regex.Matches(doc.What ?? doc.Text, @"(?<![\w-])[A-Z0-9]+(?:-[A-Z0-9]+)+(?![\w-])").Select(m => m.Value));
        return lanes.Any(lane => Regex.IsMatch(prompt, @"(?<![\w-])" + Regex.Escape(lane) + @"(?![\w-])", RegexOptions.IgnoreCase));
    }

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
            var docs = matches.DistinctBy(d => d.Id).ToArray();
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
        return found;
    }

    private static DateTimeOffset UndoneInstant(IDataRecord reader, int column) => reader.GetValue(column) switch
    {
        DateTimeOffset offset => offset,
        DateTime utc => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)),
        _ => throw new InvalidOperationException("Undone object has no creation instant")
    };

    public static IReadOnlyList<UndoneTarget> UndoneTargets(IReadOnlyList<WholeEv> history, int beforeLine = int.MaxValue,
        Func<string, string?>? readFile = null, IDictionary<WholeEv, IReadOnlyList<UndoneTarget>>? callCache = null)
    {
        var start = 0;
        DateTimeOffset? cut = null;
        string? prompt = null;
        var promptLine = 0;
        for (var i = history.Count - 1; i >= 0; i--)
            if (history[i].Line < beforeLine && history[i].Kind == WholeKind.Prompt && history[i].Tool == "human")
            { start = i + 1; cut = history[i].Timestamp; prompt = history[i].Input; promptLine = history[i].Line; break; }
        // B6 (round-4 wrong refusal d7b531a4 L2098: "go - and yes drop all 8" at L1779, a prompt before T, answering a reply that listed
        // the eight rows): an EARLIER human prompt of the session counts as Ian ordering the action only when it holds that action's
        // own verb, and it names the object itself or says yes to the assistant text just before it that names it. Naming alone does
        // not: his earlier yes TO the work (#133131 on 302N) is exactly what a later stop undoes.
        var orders = new Dictionary<string, string> { ["stopped"] = "", ["dropped"] = "", ["withdrew"] = "" };
        if (prompt is not null)
        {
            var verbs = new Dictionary<string, string>
            {
                ["stopped"] = @"\b(?:stop|stopped|pause|park|halt|kill|end)\b",
                ["dropped"] = @"\b(?:drop|dropped|cut|close|remove|delete|kill)\b",
                ["withdrew"] = @"\b(?:withdraw|withdrawn|retire|drop|remove|cut)\b",
            };
            for (var i = 0; i < start - 1; i++)
            {
                var e = history[i];
                if (e.Kind != WholeKind.Prompt || e.Tool != "human") continue;
                var block = e.Input;
                if (e.Input.Length <= 300 && Regex.IsMatch(e.Input, @"\b(?:yes|yep|go|ok|okay|agreed|approved?|do it)\b", RegexOptions.IgnoreCase))
                    for (var j = i - 1; j >= 0 && history[j].Kind != WholeKind.Prompt; j--)
                        if (history[j].Kind == WholeKind.Text) { block += "\n" + history[j].Input; break; }
                foreach (var (action, verb) in verbs)
                    if (Regex.IsMatch(e.Input, verb, RegexOptions.IgnoreCase)) orders[action] += "\n" + block;
            }
        }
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
                // B6 (round-4 wrong refusal e7f6edd0 L2050, "Carry on with G5 (row 1474) meanwhile"): a row in a sentence that tells
                // the lane to go on with it is not stopped.
                var rows = hasOrder ? Regex.Matches(text, @"\b(?:board\s+)?row\s+#?(?<id>\d+)\b", RegexOptions.IgnoreCase)
                    .Where(m => !CarriesOn(text, m.Index))
                    .Select(m => int.TryParse(m.Groups["id"].Value, out var id) ? id : 0).Where(id => id > 0).Distinct().ToArray() : Array.Empty<int>();
                var stops = rows.Length > 0 ? rows.Select(id => new UndoneTarget(true, id, "stopped", Lane: string.Join("\n", tokens))).ToArray() :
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
            // B6, review 6985: the SQL a command really runs comes from THE shared extractor (sqlcmd, Invoke-Sqlcmd,
            // Invoke-KorSqlScript -Path, oq.py -q/-Q/-i, cd-aware), the transcript's own copy of a file first.
            // B6 round 2 (review minor): a batch whose output reports only "(0 rows affected)" dropped nothing.
            var affected = Regex.Matches(call.Output!, @"\((\d+) rows? affected\)", RegexOptions.IgnoreCase);
            var touchedNone = affected.Count > 0 && affected.All(m => m.Groups[1].Value == "0");
            foreach (var run in touchedNone ? new() : SqlWriteCutGuard.SqlRuns(call.Tool, call.Input, call.Cwd, p => Read(p, null)) ?? new())
                if (run.Sql is { } ran) targets.AddRange(SqlUndone(ran));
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
                if (program is "oqwide.py")   // the one runner SqlRuns does not read
                {
                    var sql = Option("-q", "-query") ?? (Option("-i", "-inputfile") is { } file ? Read(file, cwd) : null);
                    if (sql is not null) targets.AddRange(SqlUndone(sql));
                }
                else if (program is "kor" or "kor.exe")
                {
                    if (args.Count > 3 && args[1] == "recheck" && int.TryParse(args[2], out var id) && args[3] == "withdraw")
                        targets.Add(new UndoneTarget(false, id, "withdrew"));
                }
                else if (program == "kor_brain.py" && args.Count > 1 && args[1] == "retire" &&
                         Option("--lane") is { } lane && Option("--name") is { } name)
                    targets.Add(new UndoneTarget(false, null, "withdrew", lane, name));
            }
            if (callCache is not null) callCache[call] = targets.Skip(targetStart).ToArray();
        }
        return targets.Select(t => t with { AsOfUtc = cut, PromptText = prompt + orders.GetValueOrDefault(t.Action, ""), PromptLine = promptLine })
            .Distinct().ToArray();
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

    private static string SentenceAt(string text, int index)
    {
        var start = text.LastIndexOfAny(new[] { '.', '!', '?', ';', '\n' }, Math.Max(0, index - 1)) + 1;
        var end = text.IndexOfAny(new[] { '.', '!', '?', ';', '\n' }, index);
        return text[start..(end < 0 ? text.Length : end)];
    }

    private static bool CarriesOn(string text, int index) => Regex.IsMatch(SentenceAt(text, index),
        @"\b(?:carry on|carries on|continue|continues|keep (?:going|working|on)|meanwhile|go on with|resume|resumes|unchanged)\b", RegexOptions.IgnoreCase);

    // B6 round 2 (78ff5dac L2855, "Resume row 10369, A1-A4, as briefed ... Stop again at A4 for Ian's yes on applying migration 211",
    // refused wrongly in the round-1 window replay): a stop whose OWN sentence says what it waits for or when work resumes is a
    // checkpoint, not an undo - "stop at A4 for Ian's yes", "pause until migration 211 lands", "hold until 15:00", "stop, then resume
    // at B2". Not a checkpoint: an open-ended wait ("until further notice", "until I say", "for now", "indefinitely"), and a stop
    // that only names where to stop ("stop at the next safe point ... then end": 9fb2ac02 L4593, the held-back stop, stays an order).
    private static bool Checkpoint(string sentence)
    {
        if (Regex.IsMatch(sentence, @"\b(?:until|till)\s+(?:further\s+notice|further|told|(?:I|we|Ian|the\s+lead)\s+(?:say|says|tell|tells|decide|decides)|you\s+hear)\b|\bindefinitely\b|\bfor\s+(?:now|good)\b|\bfrom\s+now\s+on\b",
                RegexOptions.IgnoreCase)) return false;
        const string owner = @"(?:(?:Ian['’]s|his|your|my|our|the\s+lead['’]s|the\s+engineer['’]s|[A-Z][A-Za-z]{1,20}['’]s)\s+)?";
        return Regex.IsMatch(sentence,
            @"\b(?:for|await|awaiting|wait(?:ing)?\s+for|until|till|pending)\s+" + owner +
            @"(?:yes|go|go-?ahead|ok|okay|answer|word|approval|decision|sign-?off|review|reply|confirmation)\b" +
            @"|\b(?:until|till)\s+(?!further\b|told\b|I\b|we\b|Ian\b|you\b)\S" +
            @"|\bthen\s+(?:resume|continue|carry\s+on|go\s+on)\b|\bresumes?\s+(?:at|after|when|once|on|from|with)\b",
            RegexOptions.IgnoreCase);
    }

    private static bool IsStopOrder(string text, Match verb)
    {
        var before = text[..verb.Index];
        var after = text[(verb.Index + verb.Length)..];
        var sentence = SentenceAt(text, verb.Index);
        // B6, from round 4's named wrong refusals: "If your current step needs more than ~60 more minutes, tell me and stop" is a
        // condition (2f566642 L2652); "HOLD BACK (not in the brief)" / "hold 11156" keep test cases out of a brief (5151ee2a L5242);
        // "STOP the pre-check build I ordered at 15:5x" withdraws the sender's own order, not Ian's (6c215b54 L2423).
        if (Regex.IsMatch(sentence, @"^\W*(?:[-*\d.)]+\s*)?(?:if|when|whenever|once|unless|after|before|until|in case)\b", RegexOptions.IgnoreCase)) return false;
        if (Checkpoint(sentence)) return false;
        if (Regex.IsMatch(verb.Value, @"^hold$", RegexOptions.IgnoreCase) && Regex.IsMatch(after, @"^\s*(?:back|out|\d)", RegexOptions.IgnoreCase)) return false;
        if (Regex.IsMatch(sentence, @"\bI\s+(?:ordered|asked for|told you|sent you|gave you|started|launched)\b|\bmy\s+(?:own\s+)?(?:\S+\s+)?(?:order|instruction|request)s?\b", RegexOptions.IgnoreCase)) return false;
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
        // B6 round 2 (review minor): a batch that rolls back and never commits (a dry run, a test fixture) changed nothing.
        if (tokens.Any(t => t.Equals("ROLLBACK", StringComparison.OrdinalIgnoreCase)) &&
            !tokens.Any(t => t.Equals("COMMIT", StringComparison.OrdinalIgnoreCase))) yield break;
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
                if (Is(s, "State") && Regex.IsMatch(tokens[s + 2], @"^(?i:N?'dropped')$")) action = "dropped";
            }
            if (action.Length == 0) continue;
            // B6 (round-4 wrong refusal d0313f99 L2100): a drop whose own SET text names the row that carries the work on ("SUPERSEDED by
            // Framework row 148", "folded into row 2318", "duplicate of row N") moves the decision, it does not undo it.
            if (Regex.IsMatch(string.Join(" ", tokens[(table + 4)..where]),
                    @"(?i)\b(?:superseded by|duplicate of|duplicates|folded into|merged into|moved to|replaced by|carried (?:by|in|on|forward (?:in|to)))\b(?:(?!\brow\b).){0,60}\brow\s+\d+"))
                continue;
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

}
