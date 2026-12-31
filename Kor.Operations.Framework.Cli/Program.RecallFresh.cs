using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Context;
using Kor.Operations.Framework.PlanReview;
using Kor.Operations.Framework.Recall;
using Kor.Operations.Framework.Spend;
using Kor.Operations.Framework.Whole;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// RULE 8 of <c>kor recall --hook --push-back</c> (<see cref="PushBack.FreshRefusal"/>, D9 rule 2): the Stop hook's fresh reader on
/// a reply that tells Ian something is done or asks him a question, in a turn he opened. Runs after rules 1-7 passed, inside the
/// same hook line (no new hook line, no new verb). Skipped in a reviewer's own session (KOR_REVIEWER_SESSION=1, so the reader
/// cannot recurse) and when KOR_FRESH_READER=off (the test assembly sets it, so no test of another rule starts a real reader).
/// Every outcome - refused, passed, skipped for time, failed open - is one line in <see cref="FreshLogName"/> beside the hook error
/// log (time, session, outcome, ms, cost), so live timeouts and spend are a count. A refusal is one oversight.GuardRefusal row
/// under <see cref="PushBack.FreshGuardName"/> (not with --no-log).
/// RULES 9 AND 10 (<see cref="PushBack.OneQuestionRules"/>, 30 Dec): in the same call, each on its own readers and its own time limit beside
/// rule 8's, on a reply its trigger matches. When several refuse there is one block with every reason, and a row and a log line for each.
/// <c>kor recall --replay &lt;transcript.jsonl | folder[;folder]&gt; --fresh [--since yyyy-MM-dd] [--handover | --rule KEY [--alone]] [--cases SESSION:LINE,...] [--from yyyy-MM-dd] [--until yyyy-MM-dd] [--dry-run] [--sample N --seed S]
/// [--line L] [--timeout SECONDS] [--out DIR]</c>: the same rule over real transcripts (a folder: every *.jsonl written on or
/// after --since). Each turn-final reply of a turn Ian opened, with a done claim, a question or a trigger of rules 9 and 10, is a candidate (Y);
/// --rule KEY keeps those that rule's trigger matches, in interactive sessions only (not claude -p's); --alone then runs that rule and no
/// other; --handover keeps those that name a handover; --from and --until (its day left out) those sent between two local days; --dry-run
/// lists them and starts no reader; --cases keeps the replies named by a session's first letters and a line; --sample N picks N of them with a seeded shuffle (stated in the output); --line runs one;
/// --out writes each reader prompt and answer there. Decisions are the index built now, filtered to records written before the
/// reply; pointers are checked as they are now. One JSON line per judged reply, then a summary line.
/// </summary>
public static partial class Program
{
    public const string FreshLogName = "kor-fresh-reader.log";
    public const string FreshOffEnv = "KOR_FRESH_READER";
    /// <summary>Below this much time left in the hook's inner deadline no reader is started (the reply passes, logged).</summary>
    private static readonly TimeSpan FreshMinReaderTime = TimeSpan.FromSeconds(4);
    /// <summary>All SQL of the live pointer check together (<see cref="SqlBound"/>); with its git part's 2 s + 2 s the check never passes 6 s.</summary>
    internal static readonly TimeSpan FreshSqlTime = TimeSpan.FromSeconds(2);

    internal static bool FreshSkipped() => FreshSkipped(Environment.GetEnvironmentVariable);

    internal static bool FreshSkipped(Func<string, string?> env) =>
        env(ReadGuard.ReviewerEnv) == "1"
        || string.Equals(env(FreshOffEnv), "off", StringComparison.OrdinalIgnoreCase);

    /// <summary>The Stop hook's rules 8, 9 and 10. Never throws: any fault is logged and the reply passes.</summary>
    internal static void FreshStop(Options o, string text, string? session, string? transcript, string? cwd, TextWriter output, BrainDb? db,
                                   BrainDb? board, string hookErrorLog, Reviewer.RunProcess run, Stopwatch hookClock, BoardClose.IResolver? resolver = null,
                                   Func<DateTimeOffset, IReadOnlyList<TypedLines.Line>>? hisLines = null)
    {
        PushBack.FreshOutcome? o8 = null;
        PushBack.Verdict? v8 = null;
        var asked = new List<(PushBack.OneQuestion Rule, Task<(PushBack.Verdict Verdict, IReadOnlyList<PushBack.FreshAnswer> Answers)> Run)>();
        var judged = new List<(PushBack.OneQuestion Rule, PushBack.Verdict Verdict, IReadOnlyList<PushBack.FreshAnswer> Answers)>();
        PushBack.FreshAnswer Ask(string prompt, string[] args, TimeSpan deadline)
        {
            var left = deadline - hookClock.Elapsed;
            return left < FreshMinReaderTime
                ? new PushBack.FreshAnswer(null, null, 0, $"timeout: only {left.TotalSeconds:0.0} s left of the hook's {deadline.TotalSeconds:0} s before the reader")
                : PushBack.AskReader(prompt, run, left, args: args);
        }
        try
        {
            var shape = PushBack.FreshShape(text);
            var named = PushBack.OneQuestionRules.All.Where(r => r.Named(text)).ToList();
            if ((!shape.Any && named.Count == 0) || string.IsNullOrEmpty(transcript) || !File.Exists(transcript)) return;
            var history = WholeTranscript.ReadAll(transcript);
            var turns = TurnCapture.Turns(transcript);
            var current = history.FindLastIndex(e => e.Kind == WholeKind.Text && e.Input == text);
            var replyLine = current >= 0 ? history[current].Line : int.MaxValue;
            if (current >= 0) history.RemoveRange(current, history.Count - current);
            var opener = PushBack.OpenerOf(turns, replyLine);
            shape = PushBack.Judged(opener.Kind, shape);
            var refusedBefore = ReadLedger(session, "refuse ");
            if (named.Count > 0 && PushBack.JudgedOpener(opener.Kind))   // started first: they run beside rule 8's lookups and reader
            {
                var input = new PushBack.RuleInput(text, PushBack.MessageBefore(history), session ?? "", () => (hisLines ?? HisLinesNow)(DateTimeOffset.Now));
                foreach (var rule in named) asked.Add((rule, Task.Run(() => rule.Judge(input, refusedBefore, (p, args) => Ask(p, args, rule.Deadline)))));
            }
            if (shape.Any)
            {
                IReadOnlyList<BrainRecall.Doc> decisions = new List<BrainRecall.Doc>();
                if (shape.Asks.Count > 0)
                {
                    var ix = HookIndex(BrainRecall.QueryWords(text), db, board);
                    decisions = PushBack.Decisions(ix, BrainRecall.Rank(text, ix));
                }
                resolver = new SqlBound(resolver ?? new BoardCloseResolver(localDeadline: TimeSpan.FromSeconds(2), fs01Deadline: TimeSpan.FromSeconds(2)), FreshSqlTime);
                var turn = PushBack.TurnText(opener.Kind, opener.Text, opener.Line, history);
                o8 = PushBack.FreshRefusal(text, turn, decisions, refusedBefore, r => PushBack.ReplyPointers(r, resolver), p => Ask(p, PushBack.FreshArgs, PushBack.FreshDeadline), shape);
                v8 = o8.Verdict;
            }
        }
        catch (Exception e)
        {
            LogHookError(hookErrorLog, o, e);
            v8 = new PushBack.Verdict(false, null, "fail open: " + e.GetType().Name);
        }
        foreach (var (rule, task) in asked)
        {
            try
            {
                var (v, answers) = task.GetAwaiter().GetResult();
                judged.Add((rule, v, answers));
            }
            catch (Exception e)
            {
                LogHookError(hookErrorLog, o, e);
                judged.Add((rule, new PushBack.Verdict(false, null, "fail open: " + e.GetType().Name), Array.Empty<PushBack.FreshAnswer>()));
            }
        }
        try
        {
            var refusals = judged.Where(x => x.Verdict.Refuse).Select(x => (x.Verdict, x.Rule.Guard)).ToList();
            if (v8 is { Refuse: true }) refusals.Insert(0, (v8, PushBack.FreshGuardName));
            if (refusals.Count > 0)   // one block with every reason; each refusal keeps its own row
            {
                var (first, guard) = refusals[0];
                BlockStop(o, first with { Reason = string.Join("\n\nAND: ", refusals.Select(r => r.Verdict.Reason)) }, guard, session, cwd, output, board, hookErrorLog);
                foreach (var (v, g) in refusals.Skip(1)) LogStop(o, v, g, session, cwd, board, hookErrorLog);
            }
        }
        catch (Exception e) { LogHookError(hookErrorLog, o, e); }
        if (v8 is not null) LogFresh("", v8, o8?.Answer?.Ms, o8?.Answer?.CostUsd);
        foreach (var (rule, v, answers) in judged) LogFresh(rule.Key.ToUpperInvariant() + " ", v, Ms(answers), Cost(answers));

        void LogFresh(string rule, PushBack.Verdict v, long? readerMs, double? cost)
        {
            var outcome = v.Refuse ? "REFUSED " : v.Reason.StartsWith("fail open", StringComparison.Ordinal) ? "FAILOPEN " : "PASS ";
            try
            {
                File.AppendAllText(Path.Combine(Path.GetDirectoryName(hookErrorLog) ?? Path.GetTempPath(), FreshLogName),
                    $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} session={session} ms={hookClock.ElapsedMilliseconds} reader_ms={readerMs?.ToString(CultureInfo.InvariantCulture) ?? "-"} " +
                    $"cost={cost?.ToString("0.0000", CultureInfo.InvariantCulture) ?? "-"} {rule}{outcome}{OneLine(v.Reason)}{Environment.NewLine}");
            }
            catch { /* a hook never fails on its own log */ }
        }
    }

    /// <summary>What Ian typed in the days before, from the file kept beside the recall index.</summary>
    private static IReadOnlyList<TypedLines.Line> HisLinesNow(DateTimeOffset now) =>
        TypedLines.Before(TypedLines.Read(SpendMeter.DefaultProjectsRoot, now.AddDays(-TypedLines.Days), now, Path.Combine(Path.GetDirectoryName(IndexPath)!, "ian-typed.json")), now);

    /// <summary>The wall time of a rule's readers, asked one after the other; null when none was started.</summary>
    private static long? Ms(IReadOnlyList<PushBack.FreshAnswer> answers) => answers.Count == 0 ? null : answers.Sum(a => a.Ms);

    private static double? Cost(IReadOnlyList<PushBack.FreshAnswer> answers) => answers.Any(a => a.CostUsd is not null) ? answers.Sum(a => a.CostUsd ?? 0) : null;

    /// <summary>A resolver whose database lookups share one time budget: BoardCloseResolver allows each 3 s to connect and 10 s to
    /// read, up to four in a row, which would outlast the 15 s hook line. A lookup still running when the budget ends is left behind
    /// and reported "could not check"; Commits passes through (the inner resolver has its own git deadlines).</summary>
    internal sealed class SqlBound(BoardClose.IResolver inner, TimeSpan budget) : BoardClose.IResolver
    {
        private TimeSpan _left = budget;

        private T Within<T>(Func<T> read)
        {
            if (_left <= TimeSpan.Zero) throw new BoardClose.CouldNotCheck("out of time");
            var clock = Stopwatch.StartNew();
            var task = Task.Run(read);
            var done = Task.WaitAny(new Task[] { task }, _left) == 0;
            _left -= clock.Elapsed;
            return done ? task.GetAwaiter().GetResult() : throw new BoardClose.CouldNotCheck("out of time");
        }

        public IReadOnlyDictionary<string, bool> Commits(IReadOnlyList<(string Sha, string? Repo)> shas) => inner.Commits(shas);
        public IReadOnlyDictionary<int, BoardClose.RecordState> Records(IReadOnlyList<int> ids) => Within(() => inner.Records(ids));
        public IReadOnlySet<int> Existing(BoardClose.Kind kind, IReadOnlyList<int> ids) => Within(() => inner.Existing(kind, ids));
        public IReadOnlyDictionary<int, string?> StoredEvidence(IReadOnlyList<int> rows) => Within(() => inner.StoredEvidence(rows));
    }

    /// <param name="Rules">the one-question rules that judge this reply.</param>
    /// <param name="Before">the message before it, for those rules.</param>
    private sealed record FreshCandidate(string Path, int Line, DateTimeOffset? Time, string Text, PushBack.FreshCase Shape, string Turn,
        IReadOnlyList<PushBack.OneQuestion> Rules, string Before)
    {
        public string First => BrainRecall.FirstSentence(Shape.Done.FirstOrDefault() ?? Shape.Asks.FirstOrDefault() ?? Text, 200);
    }

    /// <summary>A transcript of a claude -p session: its first line that names an entrypoint says so.</summary>
    private static bool Headless(string path) =>
        Start.StartGate.ReadLines(path).Take(50).FirstOrDefault(l => l.Contains("\"entrypoint\":\"", StringComparison.Ordinal))?.Contains("\"entrypoint\":\"sdk", StringComparison.Ordinal) == true;

    private static Dictionary<int, DateTimeOffset> TimesOf(string path, IReadOnlySet<int> lines) =>
        Start.StartGate.ReadLines(path).Select((text, i) => (text, Line: i + 1)).Where(l => lines.Contains(l.Line)).ToDictionary(l => l.Line, l =>
        {
            using var d = JsonDocument.Parse(l.text);
            return DateTimeOffset.Parse(d.RootElement.GetProperty("timestamp").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        });

    private static int RecallFreshReplay(string target, Options o, TextWriter output, BrainDb? db, BrainDb? board)
    {
        var folders = target.Split(';');
        var files = folders.All(Directory.Exists)
            ? folders.SelectMany(d => Directory.EnumerateFiles(d, "*.jsonl", SearchOption.TopDirectoryOnly))
                .Where(f => o.Get("--since") is not { } s || File.GetLastWriteTime(f) >= DateTime.Parse(s, CultureInfo.InvariantCulture)).Order(StringComparer.Ordinal).ToList()
            : File.Exists(target) ? new List<string> { target } : throw new ArgumentException($"no transcript or folder at {target}");
        var dry = o.Get("--dry-run") is not null;
        var line = o.Int("--line");
        var outDir = o.Get("--out");
        if (outDir is not null) Directory.CreateDirectory(outDir);
        var timeout = TimeSpan.FromSeconds(o.Int("--timeout") ?? (int)PushBack.FreshDeadline.TotalSeconds);
        var key = o.Get("--rule") ?? (o.Get("--handover") is not null ? PushBack.OneQuestionRules.Handover.Key : null);
        var only = key is null ? null : PushBack.OneQuestionRules.All.FirstOrDefault(r => r.Key == key)
            ?? throw new ArgumentException($"no one-question rule '{key}': {string.Join(", ", PushBack.OneQuestionRules.All.Select(r => r.Key))}");
        var alone = o.Get("--alone") is not null && only is not null;
        var cases = o.Get("--cases")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool Asked(string f, int at) => cases is null || cases.Any(c => c.Split(':') is [var s, var l] && Path.GetFileName(f).StartsWith(s, StringComparison.Ordinal) && l == at.ToString(CultureInfo.InvariantCulture));
        if (cases is not null) files = files.Where(f => cases.Any(c => Path.GetFileName(f).StartsWith(c.Split(':')[0], StringComparison.Ordinal))).ToList();
        DateTime? Day(string flag) => o.Get(flag) is { } d ? DateTime.Parse(d, CultureInfo.InvariantCulture) : null;
        var (from, to) = (Day("--from"), Day("--until"));
        var none = new PushBack.FreshCase(Array.Empty<string>(), Array.Empty<string>());
        var candidates = new List<FreshCandidate>();
        int replies = 0, headless = 0;
        foreach (var f in files)
        {
            if (o.Get("--rule") is not null && Headless(f)) { headless++; continue; }   // a script's prompt, never Ian's
            var evs = WholeTranscript.ReadAll(f);
            var turns = TurnCapture.Turns(f);
            for (var i = 0; i < turns.Count; i++)
            {
                // the reply the turn's FIRST Stop saw (a rewrite after a Stop hook's refusal is never judged live): the turn's last
                // event, when it is a text, before that hook's feedback or the next turn
                var t = turns[i];
                var end = t.FirstStopLine ?? (i + 1 < turns.Count ? turns[i + 1].Start.Line : int.MaxValue);
                var at = evs.FindLastIndex(e => e.Line < end);
                if (at < 0 || evs[at].Line <= t.Start.Line || evs[at].Kind != WholeKind.Text) continue;
                var text = evs[at].Input;
                replies++;
                if (line is not null && evs[at].Line != line || !Asked(f, evs[at].Line)) continue;
                var time = t.FirstStopAt ?? t.EndAt;
                if ((from is not null && !(time?.LocalDateTime >= from)) || (to is not null && !(time?.LocalDateTime < to))) continue;
                var opener = PushBack.OpenerOf(turns, evs[at].Line);
                var shape = PushBack.Judged(opener.Kind, PushBack.FreshShape(text));
                if (shape.Done.Count == 0 && text.Length < PushBack.MinReplyChars) shape = none;
                var named = PushBack.JudgedOpener(opener.Kind) ? PushBack.OneQuestionRules.All.Where(r => r.Named(text)).ToList() : new List<PushBack.OneQuestion>();
                if (only is null ? named.Count == 0 && !shape.Any : !named.Contains(only)) continue;
                if (alone) (shape, named) = (none, new List<PushBack.OneQuestion> { only! });
                var history = evs.GetRange(0, at);
                candidates.Add(new FreshCandidate(f, evs[at].Line, time, text, shape, PushBack.TurnText(opener.Kind, opener.Text, opener.Line, history),
                    named, PushBack.MessageBefore(history)));
            }
        }
        var seed = o.Int("--seed") ?? 20261227;
        var picked = candidates;
        if (o.Int("--sample") is { } n && n < candidates.Count)
        {
            var rng = new Random(seed);
            picked = candidates.OrderBy(_ => rng.Next()).Take(n).OrderBy(c => c.Path, StringComparer.Ordinal).ThenBy(c => c.Line).ToList();
        }
        BrainRecall.Index? ix = dry || alone ? null : WithStores((b, w) => BrainRecall.Build(b, w), db, board, 15);
        var resolver = new BoardCloseResolver();
        int refused = 0, passed = 0, failed = 0, timeouts = 0;
        var tally = PushBack.OneQuestionRules.All.ToDictionary(r => r.Key, _ => new int[3]);   // refused, passed, failed open
        double cost = 0;
        long ms = 0;
        // his lines as they stood before each reply: read once for the whole span, and only what was typed before the reply itself is used
        var saidAt = picked.GroupBy(c => c.Path).ToDictionary(g => g.Key, g => TimesOf(g.Key, g.Select(c => c.Line).ToHashSet()));
        DateTimeOffset SaidAt(FreshCandidate c) => saidAt[c.Path][c.Line];
        var his = new Lazy<IReadOnlyList<TypedLines.Line>>(() => TypedLines.Read(SpendMeter.DefaultProjectsRoot,
            picked.Min(SaidAt).AddDays(-TypedLines.Days), DateTimeOffset.Now, null));
        if (!dry && picked.Any(c => c.Rules.Contains(PushBack.OneQuestionRules.Said))) _ = his.Value;   // before the first clock starts
        foreach (var c in picked)
        {
            if (dry)
            {
                output.WriteLine(JsonSerializer.Serialize(new { transcript = Path.GetFileName(c.Path), line = c.Line, time = c.Time, done = c.Shape.Done.Count,
                    asks = c.Shape.Asks.Count, rules = c.Rules.Select(r => r.Key), first = c.First }, RecallJson));
                continue;
            }
            var decisions = c.Shape.Asks.Count > 0 ? PushBack.Decisions(ix!, BrainRecall.Rank(c.Text, ix!), c.Time) : new List<BrainRecall.Doc>();
            string? prompt = null;
            var clock = Stopwatch.StartNew();   // every rule side by side, as in the hook; a rule's readers share one time limit
            var runs = c.Rules.Select(rule =>
            {
                var prompts = new List<string>();
                return (Rule: rule, Prompts: prompts, Task: Task.Run(() => rule.Judge(new PushBack.RuleInput(c.Text, c.Before, Path.GetFileNameWithoutExtension(c.Path), () => TypedLines.Before(his.Value, SaidAt(c))), new HashSet<string>(), (p, args) =>
                {
                    prompts.Add(p);
                    var left = (o.Get("--timeout") is null ? rule.Deadline : timeout) - clock.Elapsed;
                    return left < FreshMinReaderTime ? new PushBack.FreshAnswer(null, null, 0, $"timeout: only {left.TotalSeconds:0.0} s left before the reader")
                        : PushBack.AskReader(p, PushBack.FreshRun, left, args: args);
                })));
            }).ToList();
            var o8 = PushBack.FreshRefusal(c.Text, c.Turn, decisions, new HashSet<string>(), r => PushBack.ReplyPointers(r, resolver),
                p => { prompt = p; return PushBack.AskReader(p, PushBack.FreshRun, timeout); }, c.Shape);
            var ruled = runs.Select(r => (r.Rule, r.Prompts, r.Task.GetAwaiter().GetResult().Verdict, r.Task.Result.Answers)).ToList();
            clock.Stop();
            var a = o8.Answer;
            foreach (var r in ruled)
                tally[r.Rule.Key][r.Verdict.Refuse ? 0 : r.Verdict.Reason.StartsWith("fail open", StringComparison.Ordinal) ? 2 : 1]++;
            if (!c.Shape.Any) { }   // a one-question rule alone judged it
            else if (o8.Verdict.Refuse) refused++;
            else if (o8.Verdict.Reason.StartsWith("fail open", StringComparison.Ordinal)) { failed++; if (a?.Fault?.StartsWith("timeout", StringComparison.Ordinal) == true) timeouts++; }
            else passed++;
            cost += (a?.CostUsd ?? 0) + ruled.Sum(r => Cost(r.Answers) ?? 0);
            ms += a?.Ms ?? 0;
            var name = Path.GetFileNameWithoutExtension(c.Path);
            var id = $"{name[..Math.Min(8, name.Length)]}-L{c.Line}";
            if (outDir is not null)
                File.WriteAllText(Path.Combine(outDir, $"rule2-{id}.txt"),
                    $"VERDICT: {(o8.Verdict.Refuse ? "REFUSE" : "PASS")} ({o8.Verdict.Reason})\n\n=== READER ANSWER ===\n{a?.Text}\n\n=== PROMPT ===\n{prompt ?? "(no reader: " + o8.Verdict.Reason + ")"}\n" +
                    string.Concat(ruled.Select(r => $"\n=== RULE {r.Rule.Key} ===\nVERDICT: {(r.Verdict.Refuse ? "REFUSE" : "PASS")} ({r.Verdict.Reason})\n" +
                        string.Concat(r.Prompts.Select((p, n) => $"\n=== {r.Rule.Key} READER {n + 1} ANSWER ===\n{r.Answers[n].Text}\n\n=== {r.Rule.Key} READER {n + 1} PROMPT ===\n{p}\n")))),
                    new UTF8Encoding(false));
            output.WriteLine(JsonSerializer.Serialize(new { id, transcript = Path.GetFileName(c.Path), line = c.Line, time = c.Time, refuse = o8.Verdict.Refuse,
                reason = o8.Verdict.Reason, ms = a?.Ms, cost = a?.CostUsd, rules = ruled.ToDictionary(r => r.Rule.Key, r => new { refuse = r.Verdict.Refuse,
                    reason = r.Verdict.Reason, readers = r.Answers.Count, ms = Ms(r.Answers), cost = Cost(r.Answers) }),
                all_ms = clock.ElapsedMilliseconds, done = c.Shape.Done.Count, asks = c.Shape.Asks.Count, first = c.First }, RecallJson));
        }
        var judged = dry ? 0 : picked.Count;
        output.WriteLine(JsonSerializer.Serialize(new { transcripts = files.Count, replies, headless_transcripts_left_out = headless, candidates = candidates.Count, judged, seed, sample = o.Int("--sample"),
            refused, passed, failopen = failed, timeouts, rules = tally.ToDictionary(t => t.Key, t => new { refused = t.Value[0], passed = t.Value[1], failopen = t.Value[2] }),
            cost_usd = Math.Round(cost, 4), mean_cost_usd = judged == 0 ? 0 : Math.Round(cost / judged, 4),
            mean_reader_ms = judged == 0 ? 0 : ms / judged, timeout_s = timeout.TotalSeconds }, RecallJson));
        return 0;
    }
}
