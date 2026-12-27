using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Kor.Operations.Framework.Board;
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
/// <c>kor recall --replay &lt;transcript.jsonl | folder&gt; --fresh [--since yyyy-MM-dd] [--dry-run] [--sample N --seed S]
/// [--line L] [--timeout SECONDS] [--out DIR]</c>: the same rule over real transcripts (a folder: every *.jsonl written on or
/// after --since). Each turn-final reply of a turn Ian opened, with a done claim or a question, is a candidate (Y); --dry-run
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

    internal static bool FreshSkipped() =>
        Environment.GetEnvironmentVariable(ReadGuard.ReviewerEnv) == "1"
        || string.Equals(Environment.GetEnvironmentVariable(FreshOffEnv), "off", StringComparison.OrdinalIgnoreCase);

    /// <summary>The Stop hook's rule 8. Never throws: any fault is logged and the reply passes.</summary>
    internal static void FreshStop(Options o, string text, string? session, string? transcript, string? cwd, TextWriter output, BrainDb? db,
                                   BrainDb? board, string hookErrorLog, Reviewer.RunProcess run, Stopwatch hookClock, BoardClose.IResolver? resolver = null)
    {
        string outcome;
        PushBack.FreshAnswer? answer = null;
        try
        {
            var shape = PushBack.FreshShape(text);
            if (!shape.Any || string.IsNullOrEmpty(transcript) || !File.Exists(transcript)) return;
            var lines = ReadSharedLines(transcript);
            var history = WholeTranscript.Parse(lines, 1);
            var current = history.FindLastIndex(e => e.Kind == WholeKind.Text && e.Input == text);
            var replyLine = current >= 0 ? history[current].Line : lines.Count + 1;
            if (current >= 0) history.RemoveRange(current, history.Count - current);
            var opener = PushBack.TurnOpenerAt(lines, replyLine);
            if (!PushBack.JudgedOpener(opener.Kind)) return;
            IReadOnlyList<BrainRecall.Doc> decisions = new List<BrainRecall.Doc>();
            if (shape.Asks.Count > 0)
            {
                var ix = HookIndex(BrainRecall.QueryWords(text), db, board);
                decisions = PushBack.Decisions(ix, BrainRecall.Rank(text, ix));
            }
            resolver ??= new BoardCloseResolver(localDeadline: TimeSpan.FromSeconds(2), fs01Deadline: TimeSpan.FromSeconds(2));
            var turn = PushBack.TurnText(opener.Kind, opener.Text, opener.Line, history);
            var o8 = PushBack.FreshRefusal(text, turn, decisions, ReadLedger(session, "refuse "), r => PushBack.ReplyPointers(r, resolver), prompt =>
            {
                var left = PushBack.FreshDeadline - hookClock.Elapsed;
                return left < FreshMinReaderTime
                    ? new PushBack.FreshAnswer(null, null, 0, $"timeout: only {left.TotalSeconds:0.0} s left of the hook's {PushBack.FreshDeadline.TotalSeconds:0} s before the reader")
                    : PushBack.AskReader(prompt, run, left);
            });
            answer = o8.Answer;
            if (o8.Verdict.Refuse)
            {
                BlockStop(o, o8.Verdict, PushBack.FreshGuardName, session, cwd, output, board, hookErrorLog);
                outcome = "REFUSED " + OneLine(o8.Verdict.Reason);
            }
            else outcome = (o8.Verdict.Reason.StartsWith("fail open", StringComparison.Ordinal) ? "FAILOPEN " : "PASS ") + o8.Verdict.Reason;
        }
        catch (Exception e)
        {
            LogHookError(hookErrorLog, o, e);
            outcome = "FAILOPEN " + e.GetType().Name;
        }
        try
        {
            File.AppendAllText(Path.Combine(Path.GetDirectoryName(hookErrorLog) ?? Path.GetTempPath(), FreshLogName),
                $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} session={session} ms={hookClock.ElapsedMilliseconds} reader_ms={answer?.Ms.ToString(CultureInfo.InvariantCulture) ?? "-"} " +
                $"cost={answer?.CostUsd?.ToString("0.0000", CultureInfo.InvariantCulture) ?? "-"} {OneLine(outcome)}{Environment.NewLine}");
        }
        catch { /* a hook never fails on its own log */ }
    }

    private static List<string> ReadSharedLines(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(fs, new UTF8Encoding(false));
        var lines = new List<string>();
        for (string? l; (l = r.ReadLine()) is not null;) lines.Add(l);
        return lines;
    }

    private sealed record FreshCandidate(string Path, int At, int Line, DateTimeOffset? Time, string Text, PushBack.FreshCase Shape, string Turn);

    private static int RecallFreshReplay(string target, Options o, TextWriter output, BrainDb? db, BrainDb? board)
    {
        var files = Directory.Exists(target)
            ? Directory.EnumerateFiles(target, "*.jsonl", SearchOption.TopDirectoryOnly)
                .Where(f => o.Get("--since") is not { } s || File.GetLastWriteTime(f) >= DateTime.Parse(s, CultureInfo.InvariantCulture)).Order(StringComparer.Ordinal).ToList()
            : File.Exists(target) ? new List<string> { target } : throw new ArgumentException($"no transcript or folder at {target}");
        var dry = o.Get("--dry-run") is not null;
        var line = o.Int("--line");
        var outDir = o.Get("--out");
        if (outDir is not null) Directory.CreateDirectory(outDir);
        var timeout = TimeSpan.FromSeconds(o.Int("--timeout") ?? (int)PushBack.FreshDeadline.TotalSeconds);
        var candidates = new List<FreshCandidate>();
        var events = new Dictionary<string, List<WholeEv>>();
        var replies = 0;
        foreach (var f in files)
        {
            var lines = ReadSharedLines(f);
            var evs = WholeTranscript.Parse(lines, 1);
            events[f] = evs;
            for (var at = 0; at < evs.Count; at++)
            {
                // a turn's last reply: no call or text follows it before the next prompt of ANY kind (WholeTranscript keeps no
                // task-notification prompt, so the raw lines are read for one between this reply and the next event)
                if (evs[at].Kind != WholeKind.Text) continue;
                if (at + 1 < evs.Count && evs[at + 1].Kind != WholeKind.Prompt
                    && PushBack.TurnOpenerAt(lines, evs[at + 1].Line).Line <= evs[at].Line) continue;
                var text = evs[at].Input;
                replies++;
                if (line is not null && evs[at].Line != line) continue;
                var shape = PushBack.FreshShape(text);
                if (!shape.Any || (shape.Done.Count == 0 && text.Length < PushBack.MinReplyChars)) continue;
                var opener = PushBack.TurnOpenerAt(lines, evs[at].Line);
                if (!PushBack.JudgedOpener(opener.Kind)) continue;
                candidates.Add(new FreshCandidate(f, at, evs[at].Line, PushBack.LineTime(lines, evs[at].Line), text, shape,
                    PushBack.TurnText(opener.Kind, opener.Text, opener.Line, evs.GetRange(0, at))));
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
        int refused = 0, passed = 0, failed = 0, timeouts = 0;
        double cost = 0;
        long ms = 0;
        foreach (var c in picked)
        {
            if (dry)
            {
                output.WriteLine(JsonSerializer.Serialize(new { transcript = Path.GetFileName(c.Path), line = c.Line, time = c.Time, done = c.Shape.Done.Count,
                    asks = c.Shape.Asks.Count, first = BrainRecall.FirstSentence(c.Shape.Done.FirstOrDefault() ?? c.Shape.Asks[0], 200) }, RecallJson));
                continue;
            }
            var decisions = c.Shape.Asks.Count > 0 ? PushBack.Decisions(ix!, BrainRecall.Rank(c.Text, ix!), c.Time) : new List<BrainRecall.Doc>();
            string? prompt = null;
            var o8 = PushBack.FreshRefusal(c.Text, c.Turn, decisions, new HashSet<string>(), r => PushBack.ReplyPointers(r, resolver),
                p => { prompt = p; return PushBack.AskReader(p, PushBack.FreshRun, timeout); });
            var a = o8.Answer;
            if (o8.Verdict.Refuse) refused++;
            else if (o8.Verdict.Reason.StartsWith("fail open", StringComparison.Ordinal)) { failed++; if (a?.Fault?.StartsWith("timeout", StringComparison.Ordinal) == true) timeouts++; }
            else passed++;
            cost += a?.CostUsd ?? 0;
            ms += a?.Ms ?? 0;
            var id = $"{Path.GetFileNameWithoutExtension(c.Path)[..8]}-L{c.Line}";
            if (outDir is not null)
                File.WriteAllText(Path.Combine(outDir, $"rule2-{id}.txt"),
                    $"VERDICT: {(o8.Verdict.Refuse ? "REFUSE" : "PASS")} ({o8.Verdict.Reason})\n\n=== READER ANSWER ===\n{a?.Text}\n\n=== PROMPT ===\n{prompt ?? "(no reader: " + o8.Verdict.Reason + ")"}\n",
                    new UTF8Encoding(false));
            output.WriteLine(JsonSerializer.Serialize(new { id, transcript = Path.GetFileName(c.Path), line = c.Line, time = c.Time, refuse = o8.Verdict.Refuse,
                reason = o8.Verdict.Reason, ms = a?.Ms, cost = a?.CostUsd, done = c.Shape.Done.Count, asks = c.Shape.Asks.Count,
                first = BrainRecall.FirstSentence(c.Shape.Done.FirstOrDefault() ?? c.Shape.Asks[0], 200) }, RecallJson));
        }
        var judged = dry ? 0 : picked.Count;
        output.WriteLine(JsonSerializer.Serialize(new { transcripts = files.Count, replies, candidates = candidates.Count, judged, seed, sample = o.Int("--sample"),
            refused, passed, failopen = failed, timeouts, cost_usd = Math.Round(cost, 4), mean_cost_usd = judged == 0 ? 0 : Math.Round(cost / judged, 4),
            mean_reader_ms = judged == 0 ? 0 : ms / judged, timeout_s = timeout.TotalSeconds }, RecallJson));
        return 0;
    }
}
