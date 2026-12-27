using System.Globalization;
using System.Text;
using System.Text.Json;
using Kor.Operations.Framework.Recall;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// Board row 9680 (plan item C8): <c>kor recall --replay PATHS --logged --seed S [--sample N] [--since YYYY-MM-DD --days D]
/// [--variant V,V,...] [--judged judged.jsonl] [--exclude-sessions FILE] [--held-back-all] --out DIR</c> (V: <see cref="RecallVariants.Names"/>). PATHS: a transcript, a folder (its top-level *.jsonl,
/// main transcripts only) or @list (one path a line); several joined with ';'.
///   1. logged.jsonl - every injection the hook MADE in the window (<see cref="RecallReplayLog"/>), and sample.jsonl - N of them at random
///      (seed S) with a split by session (held-back / tuning).
///   2. With --variant: each transcript's moments replayed in order through <see cref="RecallHookCore.Say"/> (the live hook's code) per
///      variant, one in-memory ledger per session, on an AS-OF index per UTC day (BrainRecall.Build as of the day's end) with every result
///      written after its moment dropped; replay.jsonl; the base variant's agreement with the logged injections; precision samples per
///      variant and split; a recall pool on a fixed sample of calls (calls with no injection included): the top 3 of the raw ranking, every
///      variant's injections at the call and the logged ones, pooled. need-judging.jsonl lists every pair not yet judged, shuffled, with no
///      variant name.
///   3. With --judged (lines {"pair","relevant","why"}): the report - baseline X of Y relevant with a 95% Wilson interval, per split; per
///      variant and split precision (relevant of judged injected) and recall (relevant pooled pairs it injected, of relevant pooled pairs).
/// WHAT IT DOES NOT DO: judge (a fresh reader does); rebuild the index as it was (an as-of build is today's text of older rows, minus
/// rows retired or closed since); replay the Stop push-back (plain --replay does).
/// </summary>
public static partial class Program
{
    private const int TuningPrecisionSample = 30, HeldPrecisionSample = 100, TuningRecallCalls = 20, HeldRecallCalls = 40, PoolRawTop = 3;

    private static List<string> ReplayFiles(string spec) =>
        spec.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).SelectMany(p =>
            p.StartsWith('@') ? File.ReadAllLines(p[1..]).Select(l => l.Trim()).Where(l => l.Length > 0)
            : Directory.Exists(p) ? Directory.EnumerateFiles(p, "*.jsonl", SearchOption.TopDirectoryOnly)
            : File.Exists(p) ? new[] { p } : throw new ArgumentException($"no transcript or folder at {p}"))
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();

    private sealed record Pair(string Key, string Ref, string Event, string Tool, string Call, string Shown, string Split);

    private static string PairId(string key, string r) => key + "|" + r;

    private static int RecallLogged(string spec, Options o, TextWriter output, BrainDb? db, BrainDb? board)
    {
        var outDir = o.Get("--out") ?? throw new ArgumentException("--replay --logged needs --out DIR");
        var seed = o.Int("--seed") ?? throw new ArgumentException("--replay --logged needs --seed N: the sample must be redrawn the same");
        var n = o.Int("--sample") ?? 200;
        var since = o.Get("--since") is { } s ? DateTime.SpecifyKind(DateTime.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture), DateTimeKind.Utc) : DateTime.MinValue;
        // --as-of ISO-UTC ends the window at a fixed instant: live transcripts keep growing, and a sample must be redrawn from the same population
        var until = o.Get("--as-of") is { } end ? DateTime.Parse(end, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal)
            : since == DateTime.MinValue ? DateTime.MaxValue : since.AddDays(o.Int("--days") ?? 8);
        var variants = (o.Get("--variant") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(RecallVariants.Parse).Distinct().ToList();
        Directory.CreateDirectory(outDir);
        var files = ReplayFiles(spec);
        var reads = files.Select(RecallReplayLog.Read).ToList();
        bool In(DateTime t) => t >= since && t < until;
        // review 6965: a call in two transcripts (a copied or forked session) is one call, its first transcript's
        var (allMoments, allLogged, repeated) = RecallReplayLog.Merge(reads);
        // round 2: --exclude-sessions FILE (one session id a line) drops sessions already measured; --held-back-all makes every session
        // held-back (a fresh window with no tuning part)
        var excluded = o.Get("--exclude-sessions") is { } xs ? File.ReadAllLines(xs).Select(l => l.Trim()).Where(l => l.Length > 0).ToHashSet(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
        var allHeld = o.Get("--held-back-all") is not null;
        // --tuning-sample N: how many of each variant's tuning injections to judge (round 2 judges them all); held-back stays 100
        var tuningSample = o.Int("--tuning-sample") ?? TuningPrecisionSample;
        if (allHeld && o.Get("--explain") is not null) throw new ArgumentException("--explain designs on tuning pairs; a --held-back-all window has none and is never explained");
        var excludedSeen = allMoments.Select(m => m.Session).Concat(allLogged.Select(l => l.Session)).Where(excluded.Contains).Distinct(StringComparer.Ordinal).Count();
        allMoments = allMoments.Where(m => !excluded.Contains(m.Session)).ToList();
        allLogged = allLogged.Where(l => !excluded.Contains(l.Session)).ToList();
        if (excluded.Count > 0) output.WriteLine($"EXCLUDED: {excludedSeen} of {excluded.Count} listed sessions appear in these transcripts and are left out.");
        var logged = allLogged.Where(l => In(l.Ts)).ToList();
        var attachments = reads.Sum(r => r.Attachments);
        var unjoined = reads.Sum(r => r.Unjoined);
        WriteJsonl(Path.Combine(outDir, "logged.jsonl"), logged.Select(l => new { pair = PairId(l.Key, l.Ref), l.Session, l.File, l.Line, ts = l.Ts.ToString("O", CultureInfo.InvariantCulture), l.Event, l.Tool, l.Ref, l.Source, l.Shown }));
        var sample = RecallReplayLog.SampleSplit(logged, l => l.Session, n, seed);
        if (allHeld) sample = sample.Select(x => (x.Item, "held-back")).ToList();
        var split = sample.GroupBy(x => x.Item.Session).ToDictionary(g => g.Key, g => g.First().Split, StringComparer.Ordinal);
        string SplitOf(string session) => allHeld ? "held-back" : split.GetValueOrDefault(session, "tuning");
        WriteJsonl(Path.Combine(outDir, "sample.jsonl"), sample.Select(x => new { pair = PairId(x.Item.Key, x.Item.Ref), split = x.Split, x.Item.Session, x.Item.Event, x.Item.Tool, x.Item.Ref, x.Item.Source }));
        output.WriteLine($"LOGGED: {files.Count} transcripts, {attachments} recall attachments ({unjoined} not joined to a call), " +
                         $"{repeated} moments repeated in an earlier transcript (counted once), {logged.Count} injected refs in " +
                         $"[{(since == DateTime.MinValue ? "start" : since.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))}, {(until == DateTime.MaxValue ? "end" : until.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))}) UTC, " +
                         $"{logged.Select(l => l.Key).Distinct().Count()} calls, {logged.Select(l => l.Session).Distinct().Count()} sessions; sample {sample.Count} (seed {seed}): " +
                         $"{sample.Count(x => x.Split == "held-back")} held-back in {split.Count(kv => kv.Value == "held-back")} sessions, {sample.Count(x => x.Split == "tuning")} tuning.");
        var judged = o.Get("--judged") is { } jp && File.Exists(jp) ? ReadJudged(jp) : new Dictionary<string, bool>(StringComparer.Ordinal);
        var need = new Dictionary<string, Pair>(StringComparer.Ordinal);
        var needSets = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        void Need(Pair p, string set)
        {
            var id = PairId(p.Key, p.Ref);
            if (judged.ContainsKey(id)) return;
            need.TryAdd(id, p);
            if (!needSets.TryGetValue(id, out var sets)) needSets[id] = sets = new HashSet<string>(StringComparer.Ordinal);
            sets.Add(set + ":" + p.Split);
        }
        foreach (var (l, sp) in sample) Need(new Pair(l.Key, l.Ref, l.Event, l.Tool, l.Call, l.Shown, sp), "baseline");
        Report(output, "BASELINE (logged, sample)", sample.Select(x => (x.Split, PairId(x.Item.Key, x.Item.Ref))), judged);

        if (variants.Count > 0)
        {
            // the moments that could add context, per transcript, in order
            var created = WithStores((b, w) => CreatedTimes(b, w), db, board, 15);
            var indexes = new Dictionary<DateTime, BrainRecall.Index>();
            BrainRecall.Index IndexFor(DateTime t)
            {
                var day = (t < since ? since : t).Date;
                if (!indexes.TryGetValue(day, out var ix)) indexes[day] = ix = WithStores((b, w) => BrainRecall.Build(b, w, day.AddDays(1)), db, board, 15);
                return ix;
            }
            var shown = new Dictionary<(RecallVariant, string), List<(string Ref, string Shown, string Source)>>();
            var rows = new List<object>();
            // the sessions with a moment in the window, every moment of theirs before its end (an earlier one fills the session's ledger)
            var live = allMoments.Where(m => In(m.Ts)).Select(m => m.Session).ToHashSet(StringComparer.Ordinal);
            var moments = allMoments.Where(m => m.Ts < until && live.Contains(m.Session)).ToList();
            foreach (var group in moments.GroupBy(m => m.Session))
                foreach (var v in variants)
                {
                    var delivered = new HashSet<string>(StringComparer.Ordinal);
                    var jobs = new HashSet<string>(StringComparer.Ordinal);
                    var context = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var m in group.OrderBy(m => m.Ts).ThenBy(m => m.Line))
                    {
                        if (m.Event == "UserPromptSubmit") context.UnionWith(RecallVariants.ContextWords(m.Text));
                        var ix = IndexFor(m.Ts);
                        var said = RecallHookCore.Say(m.Event, m.Text, m.JobText, ix, delivered, jobs, HookTop, HookLeadChars, v, context,
                                                      id => RecallVariants.CitedByOpenRow(ix, id), r => Existed(created, r.Doc.Ref, m.Ts), m.Ts);
                        if (said is null) continue;
                        delivered.UnionWith(said.Delivered);
                        jobs.UnionWith(said.JobKeys);
                        if (!In(m.Ts)) continue;
                        shown[(v, m.Key)] = said.Shown;
                        foreach (var x in said.Shown)
                            rows.Add(new { variant = RecallVariants.Name(v), pair = PairId(m.Key, x.Ref), split = SplitOf(m.Session), m.Session, m.Event, m.Tool, x.Ref, x.Source });
                    }
                }
            WriteJsonl(Path.Combine(outDir, "replay.jsonl"), rows);
            var inWindow = moments.Where(m => In(m.Ts)).ToList();
            var byKey = inWindow.ToDictionary(m => m.Key, StringComparer.Ordinal);

            // agreement of the base replay with what was logged
            if (variants.Contains(RecallVariant.Base))
            {
                var loggedBy = logged.GroupBy(l => l.Key).ToDictionary(g => g.Key, g => g.Select(l => l.Ref).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
                var replayBy = shown.Where(kv => kv.Key.Item1 == RecallVariant.Base).ToDictionary(kv => kv.Key.Item2, kv => kv.Value.Select(x => x.Ref).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
                var keys = loggedBy.Keys.Union(replayBy.Keys).ToList();
                int same = keys.Count(k => loggedBy.TryGetValue(k, out var a) && replayBy.TryGetValue(k, out var b) && a.SetEquals(b));
                int lRefs = loggedBy.Sum(kv => kv.Value.Count), lKept = loggedBy.Sum(kv => replayBy.TryGetValue(kv.Key, out var b) ? kv.Value.Count(b.Contains) : 0);
                int rRefs = replayBy.Sum(kv => kv.Value.Count);
                output.WriteLine($"AGREEMENT (base replay on the as-of index vs logged): {same} of {keys.Count} calls with any injection show the same set; " +
                                 $"{lKept} of {lRefs} logged refs reproduced; {lKept} of {rRefs} replayed refs were logged; calls injected: logged {loggedBy.Count}, replay {replayBy.Count}.");
            }

            // the hook-eligible calls in the window, and the samples to judge
            var eligible = inWindow.Where(m => BrainRecall.QueryWords(m.Text).Count >= BrainRecall.MinTermsHit).ToList();
            foreach (var v in variants)
                foreach (var part in new[] { "tuning", "held-back" })
                {
                    var injected = shown.Where(kv => kv.Key.Item1 == v && byKey.TryGetValue(kv.Key.Item2, out var m) && SplitOf(m.Session) == part)
                                        .SelectMany(kv => kv.Value.Select(x => (Moment: byKey[kv.Key.Item2], x.Ref, x.Shown))).OrderBy(x => x.Moment.Key, StringComparer.Ordinal).ThenBy(x => x.Ref, StringComparer.Ordinal).ToList();
                    var rng = new Random(seed + 10 + (int)v * 2 + (part == "tuning" ? 0 : 1));
                    var take = injected.OrderBy(_ => rng.Next()).Take(part == "tuning" ? tuningSample : HeldPrecisionSample).ToList();
                    foreach (var x in take) Need(new Pair(x.Moment.Key, x.Ref, x.Moment.Event, x.Moment.Tool, x.Moment.Text, x.Shown, part), "precision-" + RecallVariants.Name(v));
                    var calls = eligible.Count(m => SplitOf(m.Session) == part);
                    var callsWith = shown.Count(kv => kv.Key.Item1 == v && byKey.TryGetValue(kv.Key.Item2, out var m) && SplitOf(m.Session) == part);
                    output.WriteLine($"VARIANT {RecallVariants.Name(v)} [{part}]: {injected.Count} refs injected on {callsWith} of {calls} eligible calls; precision sample {take.Count}.");
                    Report(output, $"  precision {RecallVariants.Name(v)} [{part}]", take.Select(x => (part, PairId(x.Moment.Key, x.Ref))), judged);
                }
            // the recall pool: a fixed sample of eligible calls per split, with or without an injection
            var poolRows = new List<object>();
            foreach (var part in new[] { "tuning", "held-back" })
            {
                var rng = new Random(seed + 100 + (part == "tuning" ? 0 : 1));
                var calls = eligible.Where(m => SplitOf(m.Session) == part).OrderBy(m => m.Key, StringComparer.Ordinal).OrderBy(_ => rng.Next())
                                    .Take(part == "tuning" ? TuningRecallCalls : HeldRecallCalls).ToList();
                var pooled = new List<(string Pair, RecallReplayLog.Moment M)>();
                foreach (var m in calls)
                {
                    var ix = IndexFor(m.Ts);
                    var refs = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var r in BrainRecall.Rank(m.Text, ix).Where(r => Existed(created, r.Doc.Ref, m.Ts)).Take(PoolRawTop)) refs.TryAdd(r.Doc.Board ? r.Doc.Ref : "record " + r.Doc.Ref, BrainRecall.Line(r, HookLeadChars));   // the shown form, as RefsIn reads it
                    foreach (var v in variants)
                        if (shown.TryGetValue((v, m.Key), out var said)) foreach (var x in said) refs.TryAdd(x.Ref, x.Shown);
                    foreach (var l in logged.Where(l => l.Key == m.Key)) refs.TryAdd(l.Ref, l.Shown);
                    foreach (var (r, line) in refs)
                    {
                        Need(new Pair(m.Key, r, m.Event, m.Tool, m.Text, line, part), "pool");
                        pooled.Add((PairId(m.Key, r), m));
                        poolRows.Add(new { split = part, pair = PairId(m.Key, r), m.Session, m.Event, m.Tool, @ref = r });
                    }
                }
                var relevant = pooled.Where(p => judged.TryGetValue(p.Pair, out var y) && y).Select(p => p.Pair).ToHashSet(StringComparer.Ordinal);
                var unjudgedPool = pooled.Count(p => !judged.ContainsKey(p.Pair));
                output.WriteLine($"RECALL POOL [{part}]: {calls.Count} calls ({calls.Count(m => variants.Any(v => shown.ContainsKey((v, m.Key))))} with any injection), {pooled.Count} pooled pairs, " +
                                 $"{relevant.Count} judged relevant, {unjudgedPool} not judged yet.");
                foreach (var v in variants)
                {
                    var got = relevant.Count(p => shown.TryGetValue((v, p[..p.LastIndexOf('|')]), out var said) && said.Any(x => x.Ref == p[(p.LastIndexOf('|') + 1)..]));
                    var (lo, hi) = RecallReplayLog.Wilson(got, relevant.Count);
                    output.WriteLine($"  recall {RecallVariants.Name(v)} [{part}]: {got} of {relevant.Count} relevant pooled records injected ({Pct(got, relevant.Count)}, 95% {lo:0}-{hi:0}%).");
                }
            }
            WriteJsonl(Path.Combine(outDir, "pool.jsonl"), poolRows);
            // --explain: each judged TUNING pair's ranking features at its moment, to design on (held-back pairs are never written)
            if (o.Get("--explain") is not null)
            {
                var feats = new List<object>();
                var tuningPairs = judged.Keys.Select(p => (Pair: p, Key: p[..p.LastIndexOf('|')], Ref: p[(p.LastIndexOf('|') + 1)..]))
                                        .Where(p => byKey.TryGetValue(p.Key, out var m) && SplitOf(m.Session) == "tuning").ToList();
                foreach (var (pair, key, r) in tuningPairs)
                {
                    var m = byKey[key];
                    var ix = IndexFor(m.Ts);
                    var ranked = BrainRecall.Rank(m.Text, ix).Where(x => Existed(created, x.Doc.Ref, m.Ts)).ToList();
                    var at = ranked.FindIndex(x => (x.Doc.Board ? x.Doc.Ref : "record " + x.Doc.Ref) == r);
                    var cut = m.Text.IndexOf('\n');
                    var intent = cut > 0 ? BrainRecall.Words(m.Text[..cut]).ToHashSet(StringComparer.Ordinal) : new HashSet<string>();
                    if (at < 0) { feats.Add(new { pair, relevant = judged[pair], rank = -1 }); continue; }
                    var x = ranked[at];
                    var df = x.Hit.ToDictionary(w => w, w => ix.Postings.TryGetValue(w, out var l) ? l.Count : 0);
                    feats.Add(new
                    {
                        pair, relevant = judged[pair], rank = at + 1, score = Math.Round(x.Score, 1), top = Math.Round(ranked[0].Score, 1), second = ranked.Count > 1 ? Math.Round(ranked[1].Score, 1) : 0, hits = x.Hit.Count,
                        named = x.Hit.Where(BrainRecall.Names).ToArray(), intentHits = x.Hit.Count(intent.Contains), minDf = df.Values.DefaultIfEmpty(0).Min(),
                        rare = x.Hit.Count(w => df[w] <= 20), kind = x.Doc.Kind, board = x.Doc.Board, lane = x.Doc.Where,
                        ageDays = created.TryGetValue(x.Doc.Ref, out var made) ? Math.Round((m.Ts - made).TotalDays, 1) : (double?)null, m.Event, m.Tool, words = x.Hit.ToArray(), dfs = x.Hit.Select(w => df[w]).ToArray(),
                    });
                }
                WriteJsonl(Path.Combine(outDir, "features-tuning.jsonl"), feats);
                output.WriteLine($"FEATURES: {feats.Count} judged tuning pairs ({Path.Combine(outDir, "features-tuning.jsonl")}).");
            }
            output.WriteLine($"AS-OF INDEXES: {indexes.Count} (one per UTC day, as of the day's end; a result written after its moment is dropped).");
        }
        var rngNeed = new Random(seed + 1000);
        WriteJsonl(Path.Combine(outDir, "need-judging.jsonl"), need.Values.OrderBy(p => PairId(p.Key, p.Ref), StringComparer.Ordinal).OrderBy(_ => rngNeed.Next())
            .Select(p => new { pair = PairId(p.Key, p.Ref), moment = p.Event == "UserPromptSubmit" ? "prompt" : p.Tool + " call", call = Cut(p.Call, 1500), record = p.Shown }));
        // which sample asked for each pair (baseline / precision / pool, and the split): kept apart so the reader never sees it
        WriteJsonl(Path.Combine(outDir, "need-index.jsonl"), needSets.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new { pair = kv.Key, sets = kv.Value.OrderBy(x => x, StringComparer.Ordinal).ToArray() }));
        output.WriteLine($"NEED JUDGING: {need.Count} pairs ({Path.Combine(outDir, "need-judging.jsonl")}, which sample asked: need-index.jsonl); judged so far {judged.Count}; " +
                         string.Join(", ", needSets.SelectMany(kv => kv.Value).GroupBy(x => x).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}")) + ".");
        return 0;
    }

    private static string Cut(string s, int most) => s.Length <= most ? s : s[..most] + " [...]";

    private static string Pct(int x, int n) => n == 0 ? "-" : (100.0 * x / n).ToString("0", CultureInfo.InvariantCulture) + "%";

    private static void Report(TextWriter output, string what, IEnumerable<(string Split, string Pair)> pairs, IReadOnlyDictionary<string, bool> judged)
    {
        var list = pairs.ToList();
        foreach (var part in new[] { "all", "tuning", "held-back" })
        {
            var these = list.Where(p => part == "all" || p.Split == part).ToList();
            if (these.Count == 0 || part == "all" && these.Select(p => p.Split).Distinct().Count() == 1) continue;
            var j = these.Where(p => judged.ContainsKey(p.Pair)).ToList();
            var x = j.Count(p => judged[p.Pair]);
            var (lo, hi) = RecallReplayLog.Wilson(x, j.Count);
            output.WriteLine($"{what} [{part}]: {x} of {j.Count} judged relevant ({Pct(x, j.Count)}, 95% {lo:0}-{hi:0}%); {these.Count - j.Count} of {these.Count} not judged yet.");
        }
    }

    private static Dictionary<string, bool> ReadJudged(string path)
    {
        var d = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(path))
        {
            if (line.Trim().Length == 0) continue;
            using var doc = JsonDocument.Parse(line);
            var r = doc.RootElement;
            d[r.GetProperty("pair").GetString()!] = r.GetProperty("relevant").GetBoolean();
        }
        return d;
    }

    private static void WriteJsonl<T>(string path, IEnumerable<T> rows)
    {
        using var w = new StreamWriter(path, false, new UTF8Encoding(false));
        foreach (var r in rows) w.WriteLine(JsonSerializer.Serialize(r, RecallJson));
    }

    /// <summary>When each record and board row was written: a result written after the replayed moment is not shown (as-of within a day).</summary>
    private static Dictionary<string, DateTime> CreatedTimes(BrainDb brain, BrainDb board)
    {
        var d = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        using (var c = brain.Command("SELECT Id, CreatedAtUtc FROM brain.Memory;", 60))
        using (var r = c.ExecuteReader())
            while (r.Read()) d[$"#{r.GetInt32(0)}"] = Utc(r.GetValue(1));
        using (var c = board.Command("SELECT Id, RecordedAtUtc FROM oversight.Commitment;", 60))
        using (var r = c.ExecuteReader())
            while (r.Read()) d[$"board row {r.GetInt32(0)}"] = Utc(r.GetValue(1));
        return d;
    }

    private static DateTime Utc(object v) => v switch
    {
        DateTimeOffset o => o.UtcDateTime,
        DateTime t => DateTime.SpecifyKind(t, DateTimeKind.Utc),
        _ => DateTime.MinValue,
    };

    private static bool Existed(IReadOnlyDictionary<string, DateTime> created, string docRef, DateTime at) =>
        !created.TryGetValue(docRef, out var t) || t <= at;
}
