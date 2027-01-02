using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Context;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.PlanReview;
using Kor.Operations.Framework.Recall;
using Kor.Operations.Framework.Spend;
using Kor.Operations.Framework.Whole;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// THE ONE LOOK at the message before Ian sees it, <c>kor recall --hook --push-back</c> on Stop: the three questions of
/// <see cref="PushBack.OneQuestionRules"/> whose trigger the reply matches, side by side in this one hook call, each on its own readers and its
/// own time limit. When any refuse there is ONE block with every reason, one ledger line for the reply and one oversight.GuardRefusal row under
/// <see cref="PushBack.GuardName"/>, its Rule naming the questions (not with --no-log). Skipped in a reviewer's own session
/// (KOR_REVIEWER_SESSION=1, so a reader cannot recurse) and when KOR_FRESH_READER=off (the test assembly sets it).
/// Every question's outcome - refused, passed, failed open - is one line in <see cref="FreshLogName"/> beside the hook error log (time, session,
/// ms, cost, the question), so live timeouts and spend are a count.
/// <c>kor recall --replay &lt;transcript.jsonl | folder[;folder]&gt; --fresh [--since yyyy-MM-dd] [--handover | --rule KEY [--alone]] [--cases SESSION:LINE,...] [--from yyyy-MM-dd] [--until yyyy-MM-dd] [--dry-run] [--sample N --seed S]
/// [--line L] [--timeout SECONDS] [--out DIR]</c>: the same look over real transcripts (a folder: every *.jsonl written on or
/// after --since). Each turn-final reply the hook would judge that matches a trigger is a candidate;
/// --rule KEY (done, already-said, handover) keeps those that question's trigger matches, in interactive sessions only (not claude -p's); --alone
/// then asks that question and no other; --handover keeps those that name a handover; --from and --until (its day left out) those sent between
/// two local days; --dry-run lists them and starts no reader; --cases keeps the replies named by a session's first letters and a line; --sample N
/// picks N of them with a seeded shuffle (stated in the output); --line runs one; --out writes each reader's prompt and answer there. Pointers
/// are checked as they are now. One JSON line per judged reply, then a summary line.
/// </summary>
public static partial class Program
{
    public const string FreshLogName = "kor-fresh-reader.log";
    public const string FreshOffEnv = "KOR_FRESH_READER";
    /// <summary>Below this much time left in the hook's inner deadline no reader is started (the reply passes, logged).</summary>
    private static readonly TimeSpan FreshMinReaderTime = TimeSpan.FromSeconds(4);
    /// <summary>All SQL of the live pointer check together (<see cref="SqlBound"/>); with its git part's 2 s + 2 s the check never passes 6 s.</summary>
    internal static readonly TimeSpan FreshSqlTime = TimeSpan.FromSeconds(2);

    /// <summary>No look at all: a Stop hook already sent this message back (so it cannot loop), a reader's own session, or the off switch.</summary>
    internal static bool FreshSkipped(bool stopActive, Func<string, string?> env) =>
        stopActive || env(PushBack.ReviewerEnv) == "1" || string.Equals(env(FreshOffEnv), "off", StringComparison.OrdinalIgnoreCase);

    /// <summary>The one look on a Stop: true = the reply is sent back to the session. Never throws: any fault is logged and the reply passes.</summary>
    internal static bool FreshStop(Options o, string text, string? session, string? transcript, string? cwd, TextWriter output,
                                   BrainDb? board, string hookErrorLog, Reviewer.RunProcess run, Stopwatch hookClock, BoardClose.IResolver? resolver = null,
                                   Func<DateTimeOffset, IReadOnlyList<TypedLines.Line>>? hisLines = null)
    {
        var sent = false;
        try
        {
            var named = PushBack.OneQuestionRules.All.Where(q => q.Named(text)).ToList();
            if (named.Count == 0 || string.IsNullOrEmpty(transcript) || !File.Exists(transcript) || ReadLedger(session, "refuse ").Contains(PushBack.ReplyKey(text))) return false;
            var history = WholeTranscript.ReadAll(transcript);
            var current = history.FindLastIndex(e => e.Kind == WholeKind.Text && e.Input == text);
            var opener = PushBack.OpenerOf(TurnCapture.Turns(transcript), current >= 0 ? history[current].Line : int.MaxValue);
            if (!PushBack.JudgedOpener(opener.Kind)) return false;
            if (current >= 0) history.RemoveRange(current, history.Count - current);
            var bound = new SqlBound(resolver ?? new BoardCloseResolver(localDeadline: TimeSpan.FromSeconds(2), fs01Deadline: TimeSpan.FromSeconds(2)), FreshSqlTime);
            var input = new PushBack.RuleInput(text, PushBack.MessageBefore(history), session ?? "", PushBack.TurnText(opener.Kind, opener.Text, opener.Line, history),
                r => PushBack.ReplyPointers(r, bound), () => (hisLines ?? HisLinesNow)(DateTimeOffset.Now));
            var asked = named.Select(q => (Question: q, Run: Task.Run(() => Judge(q, input, run, hookClock, q.Deadline, e => LogHookError(hookErrorLog, o, e))))).ToList();
            var judged = asked.Select(a => (a.Question, a.Run.GetAwaiter().GetResult().Verdict, a.Run.Result.Answers)).ToList();
            var refused = judged.Where(j => j.Verdict.Refuse).ToList();
            if (refused.Count > 0)
            {
                output.WriteLine(JsonSerializer.Serialize(new { decision = "block", reason = string.Join("\n\nAND: ", refused.Select(j => j.Verdict.Reason)) }, RecallJson));
                sent = true;
            }
            foreach (var (q, v, answers) in judged) LogFresh(q, v, answers);
            if (refused.Count == 0) return false;
            AddLedger(session, "refuse ", new[] { PushBack.ReplyKey(text) });
            LogRefusal(o, string.Join(" + ", refused.Select(j => j.Question.Rule)), string.Join(" | ", refused.Select(j => j.Verdict.Matched ?? j.Verdict.Reason)), session, cwd, board, hookErrorLog);
            return true;
        }
        catch (Exception e) { LogHookError(hookErrorLog, o, e); return sent; }   // a block already said stands

        void LogFresh(PushBack.OneQuestion q, PushBack.Verdict v, IReadOnlyList<PushBack.FreshAnswer> answers)
        {
            var outcome = v.Refuse ? "REFUSED " : v.Reason.StartsWith("fail open", StringComparison.Ordinal) ? "FAILOPEN " : "PASS ";
            try
            {
                File.AppendAllText(Path.Combine(Path.GetDirectoryName(hookErrorLog) ?? Path.GetTempPath(), FreshLogName),
                    $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} session={session} ms={hookClock.ElapsedMilliseconds} reader_ms={Ms(answers)?.ToString(CultureInfo.InvariantCulture) ?? "-"} " +
                    $"cost={Cost(answers)?.ToString("0.0000", CultureInfo.InvariantCulture) ?? "-"} {q.Key.ToUpperInvariant()} {outcome}{OneLine(v.Reason)}{Environment.NewLine}");
            }
            catch { /* a hook never fails on its own log */ }
        }
    }

    /// <summary>One question on one reply: its readers share <paramref name="deadline"/> on <paramref name="clock"/>. Any fault passes the reply.</summary>
    private static (PushBack.Verdict Verdict, IReadOnlyList<PushBack.FreshAnswer> Answers) Judge(PushBack.OneQuestion question, PushBack.RuleInput input,
        Reviewer.RunProcess run, Stopwatch clock, TimeSpan deadline, Action<Exception> fault, Action<string>? prompted = null)
    {
        try
        {
            return question.Judge(input, (prompt, args) =>
            {
                prompted?.Invoke(prompt);
                var left = deadline - clock.Elapsed;
                return left < FreshMinReaderTime
                    ? new PushBack.FreshAnswer(null, null, 0, $"timeout: only {left.TotalSeconds:0.0} s left of {deadline.TotalSeconds:0} s before the reader")
                    : PushBack.AskReader(prompt, run, left, args: args);
            });
        }
        catch (Exception e)
        {
            fault(e);
            return (new PushBack.Verdict(false, "fail open: " + e.GetType().Name), Array.Empty<PushBack.FreshAnswer>());
        }
    }

    /// <summary>The refusal's oversight.GuardRefusal row - not with --no-log; the block stands whether or not it is logged.</summary>
    private static void LogRefusal(Options o, string rule, string matched, string? session, string? cwd, BrainDb? board, string hookErrorLog)
    {
        if (o.Get("--no-log") is not null) return;
        try
        {
            var repo = cwd is not null && Directory.Exists(cwd) && Git.TopLevelFast(cwd) is { } top ? Git.ModuleOf(top) : null;
            if (board is not null) CheckStore.LogGuardRefusal(board, PushBack.GuardName, rule, session, repo, matched);
            else BrainDb.Use3s(KorStandardsConnection.Login.Board, b => CheckStore.LogGuardRefusal(b, PushBack.GuardName, rule, session, repo, matched));
        }
        catch (Exception e) { LogHookError(hookErrorLog, o, e); }
    }

    /// <summary>What Ian typed in the days before, from the file kept beside the recall index.</summary>
    private static IReadOnlyList<TypedLines.Line> HisLinesNow(DateTimeOffset now) =>
        TypedLines.Before(TypedLines.Read(SpendMeter.DefaultProjectsRoot, now.AddDays(-TypedLines.Days), now, Path.Combine(Path.GetDirectoryName(IndexPath)!, "ian-typed.json")), now);

    /// <summary>The wall time of a question's readers, asked one after the other; null when none was started.</summary>
    private static long? Ms(IReadOnlyList<PushBack.FreshAnswer> answers) => answers.Count == 0 ? null : answers.Sum(a => a.Ms);

    private static double? Cost(IReadOnlyList<PushBack.FreshAnswer> answers) => answers.Any(a => a.CostUsd is not null) ? answers.Sum(a => a.CostUsd ?? 0) : null;

    /// <summary>A resolver whose database lookups share one time budget: BoardCloseResolver allows each 3 s to connect and 10 s to
    /// read, up to four in a row, which would outlast DONE's 11 s. A lookup still running when the budget ends is left behind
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
    }

    /// <param name="Questions">the questions whose trigger this reply matches.</param>
    /// <param name="Before">the message before it.</param>
    private sealed record FreshCandidate(string Path, int Line, DateTimeOffset? Time, string Text, string Turn, IReadOnlyList<PushBack.OneQuestion> Questions, string Before)
    {
        public string First => BrainRecall.FirstSentence(PushBack.DoneClaims(Text).FirstOrDefault() ?? Text, 200);
    }

    /// <summary>A transcript of a claude -p session: its first line that names an entrypoint says so.</summary>
    private static bool Headless(string path) =>
        Whole.WholeTranscript.ReadLines(path).Take(50).FirstOrDefault(l => l.Contains("\"entrypoint\":\"", StringComparison.Ordinal))?.Contains("\"entrypoint\":\"sdk", StringComparison.Ordinal) == true;

    private static Dictionary<int, DateTimeOffset> TimesOf(string path, IReadOnlySet<int> lines) =>
        Whole.WholeTranscript.ReadLines(path).Select((text, i) => (text, Line: i + 1)).Where(l => lines.Contains(l.Line)).ToDictionary(l => l.Line, l =>
        {
            using var d = JsonDocument.Parse(l.text);
            return DateTimeOffset.Parse(d.RootElement.GetProperty("timestamp").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        });

    private static int RecallFreshReplay(string target, Options o, TextWriter output)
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
        var timeout = o.Int("--timeout") is { } seconds ? TimeSpan.FromSeconds(seconds) : (TimeSpan?)null;   // null: each question's own
        var key = o.Get("--rule") ?? (o.Get("--handover") is not null ? PushBack.OneQuestionRules.Handover.Key : null);
        var only = key is null ? null : PushBack.OneQuestionRules.All.FirstOrDefault(r => r.Key == key)
            ?? throw new ArgumentException($"no question '{key}': {string.Join(", ", PushBack.OneQuestionRules.All.Select(r => r.Key))}");
        var alone = o.Get("--alone") is not null && only is not null;
        var cases = o.Get("--cases")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool Asked(string f, int at) => cases is null || cases.Any(c => c.Split(':') is [var s, var l] && Path.GetFileName(f).StartsWith(s, StringComparison.Ordinal) && l == at.ToString(CultureInfo.InvariantCulture));
        if (cases is not null) files = files.Where(f => cases.Any(c => Path.GetFileName(f).StartsWith(c.Split(':')[0], StringComparison.Ordinal))).ToList();
        DateTime? Day(string flag) => o.Get(flag) is { } d ? DateTime.Parse(d, CultureInfo.InvariantCulture) : null;
        var (from, to) = (Day("--from"), Day("--until"));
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
                if (!PushBack.JudgedOpener(opener.Kind)) continue;
                var named = PushBack.OneQuestionRules.All.Where(q => q.Named(text)).ToList();
                if (only is null ? named.Count == 0 : !named.Contains(only)) continue;
                if (alone) named = new List<PushBack.OneQuestion> { only! };
                var history = evs.GetRange(0, at);
                candidates.Add(new FreshCandidate(f, evs[at].Line, time, text, PushBack.TurnText(opener.Kind, opener.Text, opener.Line, history), named, PushBack.MessageBefore(history)));
            }
        }
        var seed = o.Int("--seed") ?? 20261227;
        var picked = candidates;
        if (o.Int("--sample") is { } n && n < candidates.Count)
        {
            var rng = new Random(seed);
            picked = candidates.OrderBy(_ => rng.Next()).Take(n).OrderBy(c => c.Path, StringComparer.Ordinal).ThenBy(c => c.Line).ToList();
        }
        var resolver = new BoardCloseResolver();
        var tally = PushBack.OneQuestionRules.All.ToDictionary(q => q.Key, _ => new int[3]);   // refused, passed, failed open
        int refused = 0;
        double cost = 0;
        // his lines as they stood before each reply: read once for the whole span, and only what was typed before the reply itself is used
        var saidAt = picked.GroupBy(c => c.Path).ToDictionary(g => g.Key, g => TimesOf(g.Key, g.Select(c => c.Line).ToHashSet()));
        DateTimeOffset SaidAt(FreshCandidate c) => saidAt[c.Path][c.Line];
        var his = new Lazy<IReadOnlyList<TypedLines.Line>>(() => TypedLines.Read(SpendMeter.DefaultProjectsRoot,
            picked.Min(SaidAt).AddDays(-TypedLines.Days), DateTimeOffset.Now, null));
        if (!dry && picked.Any(c => c.Questions.Contains(PushBack.OneQuestionRules.Said))) _ = his.Value;   // before the first clock starts
        foreach (var c in picked)
        {
            if (dry)
            {
                output.WriteLine(JsonSerializer.Serialize(new { transcript = Path.GetFileName(c.Path), line = c.Line, time = c.Time, rules = c.Questions.Select(q => q.Key), first = c.First }, RecallJson));
                continue;
            }
            var input = new PushBack.RuleInput(c.Text, c.Before, Path.GetFileNameWithoutExtension(c.Path), c.Turn, r => PushBack.ReplyPointers(r, resolver),
                () => TypedLines.Before(his.Value, SaidAt(c)));
            var clock = Stopwatch.StartNew();   // side by side, as in the hook
            var runs = c.Questions.Select(q =>
            {
                var prompts = new List<string>();
                return (Question: q, Prompts: prompts, Task: Task.Run(() => Judge(q, input, PushBack.FreshRun, clock, timeout ?? q.Deadline, _ => { }, prompts.Add)));
            }).ToList();
            var judged = runs.Select(r => (r.Question, r.Prompts, r.Task.GetAwaiter().GetResult().Verdict, r.Task.Result.Answers)).ToList();
            clock.Stop();
            foreach (var j in judged)
                tally[j.Question.Key][j.Verdict.Refuse ? 0 : j.Verdict.Reason.StartsWith("fail open", StringComparison.Ordinal) ? 2 : 1]++;
            if (judged.Any(j => j.Verdict.Refuse)) refused++;
            cost += judged.Sum(j => Cost(j.Answers) ?? 0);
            var name = Path.GetFileNameWithoutExtension(c.Path);
            var id = $"{name[..Math.Min(8, name.Length)]}-L{c.Line}";
            if (outDir is not null)
                File.WriteAllText(Path.Combine(outDir, $"look-{id}.txt"), string.Concat(judged.Select(j => $"=== {j.Question.Rule} ===\nVERDICT: {(j.Verdict.Refuse ? "REFUSE" : "PASS")} ({j.Verdict.Reason})\n" +
                    string.Concat(j.Answers.Select((a, n) => $"\n=== READER {n + 1} ANSWER ===\n{a.Text}\n\n=== READER {n + 1} PROMPT ===\n{j.Prompts[n]}\n")) + "\n")), new UTF8Encoding(false));
            output.WriteLine(JsonSerializer.Serialize(new { id, transcript = Path.GetFileName(c.Path), line = c.Line, time = c.Time, refuse = judged.Any(j => j.Verdict.Refuse), reason = string.Join(" | ", judged.Select(j => j.Verdict.Reason)),
                rules = judged.ToDictionary(j => j.Question.Key, j => new { refuse = j.Verdict.Refuse, reason = j.Verdict.Reason, readers = j.Answers.Count, ms = Ms(j.Answers), cost = Cost(j.Answers) }),
                all_ms = clock.ElapsedMilliseconds, first = c.First }, RecallJson));
        }
        output.WriteLine(JsonSerializer.Serialize(new { transcripts = files.Count, replies, headless_transcripts_left_out = headless, candidates = candidates.Count, judged = dry ? 0 : picked.Count, seed, sample = o.Int("--sample"),
            refused, rules = tally.ToDictionary(t => t.Key, t => new { refused = t.Value[0], passed = t.Value[1], failopen = t.Value[2] }), cost_usd = Math.Round(cost, 4) }, RecallJson));
        return 0;
    }
}
