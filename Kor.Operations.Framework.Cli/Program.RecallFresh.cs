using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Context;
using Kor.Operations.Framework.PlanReview;
using Kor.Operations.Framework.Recall;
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
/// RULE 9, HANDOVER TEXT (<see cref="PushBack.HandoverRefusal"/>, 30 Dec): in the same call, a reader of its own beside rule 8's, on a
/// reply that names a handover. When both refuse there is one block with both reasons, and a row and a log line for each.
/// <c>kor recall --replay &lt;transcript.jsonl | folder[;folder]&gt; --fresh [--since yyyy-MM-dd] [--handover] [--from yyyy-MM-dd] [--until yyyy-MM-dd] [--dry-run] [--sample N --seed S]
/// [--line L] [--timeout SECONDS] [--out DIR]</c>: the same rule over real transcripts (a folder: every *.jsonl written on or
/// after --since). Each turn-final reply of a turn Ian opened, with a done claim, a question or a handover named, is a candidate (Y);
/// --handover keeps those that name a handover, --from and --until (its day left out) those sent between two local days; --dry-run
/// lists them and starts no reader; --sample N picks N of them with a seeded shuffle (stated in the output); --line runs one;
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

    /// <summary>The Stop hook's rules 8 and 9. Never throws: any fault is logged and the reply passes.</summary>
    internal static void FreshStop(Options o, string text, string? session, string? transcript, string? cwd, TextWriter output, BrainDb? db,
                                   BrainDb? board, string hookErrorLog, Reviewer.RunProcess run, Stopwatch hookClock, BoardClose.IResolver? resolver = null)
    {
        PushBack.FreshOutcome? o8 = null;
        PushBack.Verdict? v8 = null, v9 = null;
        PushBack.FreshAnswer? a9 = null;
        Task<(PushBack.Verdict Verdict, PushBack.FreshAnswer? Answer)>? handover = null;
        PushBack.FreshAnswer Ask(string prompt, string[] args)
        {
            var left = PushBack.FreshDeadline - hookClock.Elapsed;
            return left < FreshMinReaderTime
                ? new PushBack.FreshAnswer(null, null, 0, $"timeout: only {left.TotalSeconds:0.0} s left of the hook's {PushBack.FreshDeadline.TotalSeconds:0} s before the reader")
                : PushBack.AskReader(prompt, run, left, args: args);
        }
        try
        {
            var shape = PushBack.FreshShape(text);
            var named = PushBack.HandoverNamed(text);
            if ((!shape.Any && !named) || string.IsNullOrEmpty(transcript) || !File.Exists(transcript)) return;
            var history = WholeTranscript.ReadAll(transcript);
            var turns = TurnCapture.Turns(transcript);
            var current = history.FindLastIndex(e => e.Kind == WholeKind.Text && e.Input == text);
            var replyLine = current >= 0 ? history[current].Line : int.MaxValue;
            if (current >= 0) history.RemoveRange(current, history.Count - current);
            var opener = PushBack.OpenerOf(turns, replyLine);
            shape = PushBack.Judged(opener.Kind, shape);
            var refusedBefore = ReadLedger(session, "refuse ");
            if (named && PushBack.JudgedOpener(opener.Kind))   // started first: it runs beside rule 8's lookups and reader
            {
                var before = PushBack.MessageBefore(history);
                handover = Task.Run(() => PushBack.HandoverRefusal(text, before, refusedBefore, p => Ask(p, PushBack.HandoverArgs)));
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
                o8 = PushBack.FreshRefusal(text, turn, decisions, refusedBefore, r => PushBack.ReplyPointers(r, resolver), p => Ask(p, PushBack.FreshArgs), shape);
                v8 = o8.Verdict;
            }
        }
        catch (Exception e)
        {
            LogHookError(hookErrorLog, o, e);
            v8 = new PushBack.Verdict(false, null, "fail open: " + e.GetType().Name);
        }
        if (handover is not null)
        {
            try { (v9, a9) = handover.GetAwaiter().GetResult(); }
            catch (Exception e)
            {
                LogHookError(hookErrorLog, o, e);
                v9 = new PushBack.Verdict(false, null, "fail open: " + e.GetType().Name);
            }
        }
        try
        {
            if (v8 is { Refuse: true } && v9 is { Refuse: true })   // one block with both reasons; each keeps its own row
            {
                BlockStop(o, v8 with { Reason = v8.Reason + "\n\nAND: " + v9.Reason }, PushBack.FreshGuardName, session, cwd, output, board, hookErrorLog);
                LogStop(o, v9, PushBack.HandoverGuardName, session, cwd, board, hookErrorLog);
            }
            else if (v8 is { Refuse: true }) BlockStop(o, v8, PushBack.FreshGuardName, session, cwd, output, board, hookErrorLog);
            else if (v9 is { Refuse: true }) BlockStop(o, v9, PushBack.HandoverGuardName, session, cwd, output, board, hookErrorLog);
        }
        catch (Exception e) { LogHookError(hookErrorLog, o, e); }
        if (v8 is not null) LogFresh("", v8, o8?.Answer);
        if (v9 is not null) LogFresh("HANDOVER ", v9, a9);

        void LogFresh(string rule, PushBack.Verdict v, PushBack.FreshAnswer? a)
        {
            var outcome = v.Refuse ? "REFUSED " : v.Reason.StartsWith("fail open", StringComparison.Ordinal) ? "FAILOPEN " : "PASS ";
            try
            {
                File.AppendAllText(Path.Combine(Path.GetDirectoryName(hookErrorLog) ?? Path.GetTempPath(), FreshLogName),
                    $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} session={session} ms={hookClock.ElapsedMilliseconds} reader_ms={a?.Ms.ToString(CultureInfo.InvariantCulture) ?? "-"} " +
                    $"cost={a?.CostUsd?.ToString("0.0000", CultureInfo.InvariantCulture) ?? "-"} {rule}{outcome}{OneLine(v.Reason)}{Environment.NewLine}");
            }
            catch { /* a hook never fails on its own log */ }
        }
    }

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

    /// <param name="Before">the message before it, for rule 9; null when rule 9 does not judge this reply.</param>
    private sealed record FreshCandidate(string Path, int Line, DateTimeOffset? Time, string Text, PushBack.FreshCase Shape, string Turn, string? Before)
    {
        public string First => BrainRecall.FirstSentence(Shape.Done.FirstOrDefault() ?? Shape.Asks.FirstOrDefault() ?? Text, 200);
    }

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
        var handoverOnly = o.Get("--handover") is not null;
        DateTime? Day(string flag) => o.Get(flag) is { } d ? DateTime.Parse(d, CultureInfo.InvariantCulture) : null;
        var (from, to) = (Day("--from"), Day("--until"));
        var none = new PushBack.FreshCase(Array.Empty<string>(), Array.Empty<string>());
        var candidates = new List<FreshCandidate>();
        var replies = 0;
        foreach (var f in files)
        {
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
                if (line is not null && evs[at].Line != line) continue;
                var time = t.FirstStopAt ?? t.EndAt;
                if ((from is not null && !(time?.LocalDateTime >= from)) || (to is not null && !(time?.LocalDateTime < to))) continue;
                var opener = PushBack.OpenerOf(turns, evs[at].Line);
                var shape = PushBack.Judged(opener.Kind, PushBack.FreshShape(text));
                if (shape.Done.Count == 0 && text.Length < PushBack.MinReplyChars) shape = none;
                var named = PushBack.HandoverNamed(text) && PushBack.JudgedOpener(opener.Kind);
                if (!named && (handoverOnly || !shape.Any)) continue;
                var history = evs.GetRange(0, at);
                candidates.Add(new FreshCandidate(f, evs[at].Line, time, text, shape, PushBack.TurnText(opener.Kind, opener.Text, opener.Line, history),
                    named ? PushBack.MessageBefore(history) : null));
            }
        }
        var seed = o.Int("--seed") ?? 20261227;
        var picked = candidates;
        if (o.Int("--sample") is { } n && n < candidates.Count)
        {
            var rng = new Random(seed);
            picked = candidates.OrderBy(_ => rng.Next()).Take(n).OrderBy(c => c.Path, StringComparer.Ordinal).ThenBy(c => c.Line).ToList();
        }
        BrainRecall.Index? ix = dry ? null : WithStores((b, w) => BrainRecall.Build(b, w), db, board, 15);
        var resolver = new BoardCloseResolver();
        int refused = 0, passed = 0, failed = 0, timeouts = 0, refused9 = 0, passed9 = 0, failed9 = 0;
        double cost = 0;
        long ms = 0;
        foreach (var c in picked)
        {
            if (dry)
            {
                output.WriteLine(JsonSerializer.Serialize(new { transcript = Path.GetFileName(c.Path), line = c.Line, time = c.Time, done = c.Shape.Done.Count,
                    asks = c.Shape.Asks.Count, handover = c.Before is not null, first = c.First }, RecallJson));
                continue;
            }
            var decisions = c.Shape.Asks.Count > 0 ? PushBack.Decisions(ix!, BrainRecall.Rank(c.Text, ix!), c.Time) : new List<BrainRecall.Doc>();
            string? prompt = null, prompt9 = null;
            var clock = Stopwatch.StartNew();   // both rules, side by side as in the hook
            var handover = c.Before is null ? null : Task.Run(() => PushBack.HandoverRefusal(c.Text, c.Before, new HashSet<string>(),
                p => { prompt9 = p; return PushBack.AskReader(p, PushBack.FreshRun, timeout, args: PushBack.HandoverArgs); }));
            var o8 = PushBack.FreshRefusal(c.Text, c.Turn, decisions, new HashSet<string>(), r => PushBack.ReplyPointers(r, resolver),
                p => { prompt = p; return PushBack.AskReader(p, PushBack.FreshRun, timeout); }, c.Shape);
            var (v9, a9) = handover?.GetAwaiter().GetResult() ?? (null, null);
            clock.Stop();
            var a = o8.Answer;
            if (v9 is null) { }
            else if (v9.Refuse) refused9++;
            else if (v9.Reason.StartsWith("fail open", StringComparison.Ordinal)) failed9++;
            else passed9++;
            if (!c.Shape.Any) { }   // rule 9 alone judged it
            else if (o8.Verdict.Refuse) refused++;
            else if (o8.Verdict.Reason.StartsWith("fail open", StringComparison.Ordinal)) { failed++; if (a?.Fault?.StartsWith("timeout", StringComparison.Ordinal) == true) timeouts++; }
            else passed++;
            cost += (a?.CostUsd ?? 0) + (a9?.CostUsd ?? 0);
            ms += a?.Ms ?? 0;
            var name = Path.GetFileNameWithoutExtension(c.Path);
            var id = $"{name[..Math.Min(8, name.Length)]}-L{c.Line}";
            if (outDir is not null)
                File.WriteAllText(Path.Combine(outDir, $"rule2-{id}.txt"),
                    $"VERDICT: {(o8.Verdict.Refuse ? "REFUSE" : "PASS")} ({o8.Verdict.Reason})\n\n=== READER ANSWER ===\n{a?.Text}\n\n=== PROMPT ===\n{prompt ?? "(no reader: " + o8.Verdict.Reason + ")"}\n" +
                    (v9 is null ? "" : $"\n=== RULE 9 ===\nVERDICT: {(v9.Refuse ? "REFUSE" : "PASS")} ({v9.Reason})\n{a9?.Text}\n\n=== RULE 9 PROMPT ===\n{prompt9}\n"),
                    new UTF8Encoding(false));
            output.WriteLine(JsonSerializer.Serialize(new { id, transcript = Path.GetFileName(c.Path), line = c.Line, time = c.Time, refuse = o8.Verdict.Refuse,
                reason = o8.Verdict.Reason, ms = a?.Ms, cost = a?.CostUsd, handover_refuse = v9?.Refuse, handover_reason = v9?.Reason, handover_ms = a9?.Ms,
                handover_cost = a9?.CostUsd, both_ms = clock.ElapsedMilliseconds, done = c.Shape.Done.Count, asks = c.Shape.Asks.Count, first = c.First }, RecallJson));
        }
        var judged = dry ? 0 : picked.Count;
        output.WriteLine(JsonSerializer.Serialize(new { transcripts = files.Count, replies, candidates = candidates.Count, judged, seed, sample = o.Int("--sample"),
            refused, passed, failopen = failed, timeouts, handover_refused = refused9, handover_passed = passed9, handover_failopen = failed9,
            cost_usd = Math.Round(cost, 4), mean_cost_usd = judged == 0 ? 0 : Math.Round(cost / judged, 4),
            mean_reader_ms = judged == 0 ? 0 : ms / judged, timeout_s = timeout.TotalSeconds }, RecallJson));
        return 0;
    }
}
