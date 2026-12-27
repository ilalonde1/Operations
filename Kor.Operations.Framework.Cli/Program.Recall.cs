using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Kor.Operations.Framework.Recall;
using Kor.Operations.Framework.Whole;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// Board row 1893. <c>kor recall --module M "task" [--budget tokens]</c>: the pilot, one module's whole sections (<see cref="MemoryRecall"/>).
/// <c>kor recall "text" [--top N] [--as-of ISO-UTC] [--proposal] [--explain]</c>: the brain-wide ranking (<see cref="BrainRecall"/>) - every
/// lane's live records and every owner's open board rows - with score and shared words, read fresh from the database.
/// <c>kor recall --hook</c>: the moment-of-action hook. On UserPromptSubmit (the prompt) and PreToolUse (Bash, PowerShell, Write, Agent,
/// SendMessage: <see cref="BrainRecall.MomentText"/>) it adds the top <c>--top</c> (default 3) results over the floor as additionalContext,
/// each once per session; nothing over the floor, nothing added. With <c>--push-back</c> on Stop it runs <see cref="PushBack"/> on the reply
/// and blocks once per key. The hook reads the LOCAL index file (<see cref="IndexPath"/>), never the database on the call: a file older than
/// <see cref="IndexFreshFor"/> is still used, and a detached <c>kor recall --rebuild</c> is started to refresh it (so a record or board row is
/// seen by the hook up to about ten minutes after it is written; with no file at all the call builds one and waits).
/// <c>kor recall --replay transcript.jsonl [--last N]</c>: a dry run of both over a real transcript on the same index - bytes added per call,
/// time per call, and every push-back it would have made (read them for false alarms). Hook mode fails OPEN: an error adds nothing, logged.
/// Add <c>--push-back</c> to replay DID, SEARCHED, ROUTED (rule 7, turn-final replies only) and UNDONE (rule 6: reads touched rows and records by
/// SELECT, TODAY'S text, not historical versions; a database fault fails the replay), printing each refusal's rule, file, line and sentence.
/// The once-per-session ledger is a file per session under %TEMP%\kor-recall (lines "deliver REF" / "refuse KEY").
/// </summary>
public static partial class Program
{
    private const int HookTop = 3;
    private const int HookLeadChars = 240;
    internal static readonly TimeSpan IndexFreshFor = TimeSpan.FromMinutes(10);

    /// <summary>Quotes and apostrophes as themselves, not 6-byte escapes: every byte here is re-sent with the context.</summary>
    private static readonly JsonSerializerOptions RecallJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The index file; KOR_RECALL_INDEX overrides it (tests of the lock and the fallback use their own temporary file).</summary>
    internal static string IndexPath => Environment.GetEnvironmentVariable("KOR_RECALL_INDEX") is { Length: > 0 } p ? p : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KOR", "kor-recall", "index.txt");

    private static int RecallVerb(Options o, Func<string?> stdin, TextWriter output, bool hook, BrainDb? db, BrainDb? board, string? hookErrorLog = null)
    {
        if (o.Get("--module") is not null) return ModuleRecallVerb(o, output, db);
        if (o.Positional.ElementAtOrDefault(1) == "--rebuild" || o.Get("--rebuild") is not null) return RecallRebuild(output, db, board);
        if (o.Get("--replay") is { } replay)
            return o.Get("--logged") is not null ? RecallLogged(replay, o, output, db, board)
                : o.Get("--push-back") is not null ? RecallSearchReplay(replay, o.Int("--last"), output, db, board)
                : RecallReplay(replay, o.Int("--last"), o.Int("--floor") ?? BrainRecall.MinScore, output, db, board);
        if (o.Get("--job") is { } job) return RecallJob(job, output, db, board);
        if (hook) return RecallHook(o, stdin, output, db, board, hookErrorLog);
        var text = o.Positional.ElementAtOrDefault(1);
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("recall needs the text: kor recall \"<what you are about to do>\" [--top N], or --module M for the pilot");
        var top = o.Get("--top") is null ? 10 : o.Int("--top") ?? throw new ArgumentException($"--top takes a whole number, not '{o.Get("--top")}'");
        DateTime? asOf = o.Get("--as-of") is { } a ? DateTime.Parse(a, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal) : null;
        if (o.Get("--proposal") is not null) text = PushBack.ProposalText(text);
        var clock = Stopwatch.StartNew();
        var ix = WithStores((b, w) => BrainRecall.Build(b, w, asOf), db, board, 15);
        var built = clock.ElapsedMilliseconds;
        var ranked = BrainRecall.Rank(text, ix);
        output.WriteLine($"KOR RECALL - every lane's live records ({ix.Docs.Count(d => !d.Board)}, copies kept once) + every owner's open board rows ({ix.Docs.Count(d => d.Board)}); " +
                         $"BM25 on shared words; {(asOf is null ? "now" : "as of " + asOf.Value.ToString("O", CultureInfo.InvariantCulture))}.");
        output.WriteLine($"WORDS: {string.Join(" ", BrainRecall.QueryWords(text).Take(40))}");
        output.WriteLine($"RESULTS: {ranked.Count} matched; top {Math.Min(top, ranked.Count)} below. The hook shows only score >= {BrainRecall.MinScore} on >= {BrainRecall.MinTermsHit} words.");
        foreach (var r in ranked.Take(top))
            output.WriteLine($"{r.Score.ToString("0.0", CultureInfo.InvariantCulture)} [{string.Join(",", r.Hit.Take(10))}] {BrainRecall.Line(r, 600)[2..]}");
        if (o.Get("--explain") is not null) output.WriteLine($"TIME: index built from the database {built} ms, ranked {clock.ElapsedMilliseconds - built} ms.");
        return 0;
    }

    private static T WithStores<T>(Func<BrainDb, BrainDb, T> work, BrainDb? db, BrainDb? board, int connectSeconds)
    {
        if (db is not null && board is not null) return work(db, board);
        return BrainDb.ReadWithFallback(snapshot =>
        {
            using var b = db is null ? BrainDb.OpenRead(KorStandardsConnection.Login.Brain, snapshot, connectSeconds) : null;
            using var w = board is null ? BrainDb.OpenRead(KorStandardsConnection.Login.Board, snapshot, connectSeconds) : null;
            return work(db ?? b!, board ?? w!);
        }, BrainDb.IsSnapshotRefused, BrainDb.IsDeadlock, Thread.Sleep);
    }

    /// <summary><c>kor recall --rebuild</c>: the index from the database to <see cref="IndexPath"/>. One at a time: a lock file younger than two
    /// minutes means another rebuild is running, and this one does nothing.</summary>
    private static int RecallRebuild(TextWriter output, BrainDb? db, BrainDb? board)
    {
        var lockPath = IndexPath + ".lock";
        Directory.CreateDirectory(Path.GetDirectoryName(lockPath)!);
        // CreateNew fails when a live rebuild holds the lock (review row 1248: check-then-write let two start). A lock older than two
        // minutes is a dead rebuild's and is deleted first; two processes taking over the same dead lock at once can both rebuild
        // (review row 1250). That race is accepted: each rebuild writes its own tmp file and replaces the index whole (Save), so the
        // cost is one extra rebuild, never a broken file.
        static bool Busy(Exception e) => e is IOException or UnauthorizedAccessException;
        try
        {
            if (File.Exists(lockPath) && DateTime.UtcNow - File.GetLastWriteTimeUtc(lockPath) >= TimeSpan.FromMinutes(2)) File.Delete(lockPath);
        }
        catch (Exception e) when (Busy(e)) { return 0; }
        try
        {
            using var held = new FileStream(lockPath, FileMode.CreateNew, FileAccess.Write);
            held.Write(Encoding.ASCII.GetBytes(Environment.ProcessId.ToString(CultureInfo.InvariantCulture)));   // who holds it
        }
        catch (Exception e) when (Busy(e)) { return 0; }
        try
        {
            var ix = WithStores((b, w) => BrainRecall.Build(b, w), db, board, 15);
            BrainRecall.Save(ix, IndexPath);
            output.WriteLine($"kor recall: index rebuilt, {ix.Docs.Count} docs, {ix.Postings.Count} words, {IndexPath}");
        }
        finally { try { File.Delete(lockPath); } catch (Exception e) when (Busy(e)) { } }
        return 0;
    }

    /// <summary>The index for a hook call: the local file with only <paramref name="terms"/> loaded; when it is stale a detached rebuild is
    /// started (ShellExecute, no inherited handles, so Claude Code does not wait on it); when there is none, built here.</summary>
    private static BrainRecall.Index HookIndex(IReadOnlySet<string> terms, BrainDb? db, BrainDb? board)
    {
        if (db is not null && board is not null) return BrainRecall.Build(db, board);   // tests: the database they pass
        var ix = BrainRecall.Load(IndexPath, terms);
        if (ix is null)
        {
            RecallRebuild(TextWriter.Null, null, null);
            // another process held the rebuild lock: build in memory for this call rather than fail (review row 1248)
            return BrainRecall.Load(IndexPath, terms) ?? WithStores((b, w) => BrainRecall.Build(b, w), null, null, 3);
        }
        // only the installed kor.exe starts a rebuild: under 'dotnet kor.dll' or a test host ProcessPath is dotnet/testhost (review row 1240)
        if (DateTime.UtcNow - ix.BuiltUtc > IndexFreshFor && Environment.ProcessPath is { } exe
            && string.Equals(Path.GetFileName(exe), "kor.exe", StringComparison.OrdinalIgnoreCase))
        {
            var lockPath = IndexPath + ".lock";
            if (!File.Exists(lockPath) || DateTime.UtcNow - File.GetLastWriteTimeUtc(lockPath) > TimeSpan.FromMinutes(2))
            {
                // ShellExecute starts it without inheriting this process's handles, so the hook's stdout pipe closes when this process
                // exits and Claude Code does not wait on the rebuild (review row 1240: CreateProcess with inheritance could hold it open)
                var psi = new ProcessStartInfo(exe, "recall --rebuild") { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
                using var _ = Process.Start(psi);
            }
        }
        return ix;
    }

    private static string LedgerPath(string session) =>
        Path.Combine(Path.GetTempPath(), "kor-recall", string.Concat(session.Where(c => char.IsLetterOrDigit(c) || c == '-')) + ".txt");

    private static HashSet<string> ReadLedger(string? session, string prefix)
    {
        if (string.IsNullOrEmpty(session)) return new HashSet<string>();
        var p = LedgerPath(session);
        return File.Exists(p) ? File.ReadAllLines(p).Where(l => l.StartsWith(prefix, StringComparison.Ordinal)).Select(l => l[prefix.Length..]).ToHashSet() : new HashSet<string>();
    }

    private static void AddLedger(string? session, string prefix, IEnumerable<string> keys)
    {
        if (string.IsNullOrEmpty(session)) return;
        var p = LedgerPath(session);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.AppendAllLines(p, keys.Select(k => prefix + k));
    }

    private static int RecallHook(Options o, Func<string?> stdin, TextWriter output, BrainDb? db, BrainDb? board, string? hookErrorLog = null)
    {
        var raw = stdin();
        if (string.IsNullOrWhiteSpace(raw)) return 0;
        string? ev, session, text, jobText, transcript;
        bool stopActive;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return 0;
            string? S(string n) => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            ev = S("hook_event_name");
            session = S("session_id");
            transcript = S("transcript_path");
            stopActive = root.TryGetProperty("stop_hook_active", out var sa) && sa.ValueKind == JsonValueKind.True;
            text = ev switch
            {
                "UserPromptSubmit" => S("prompt"),
                "PreToolUse" => root.TryGetProperty("tool_input", out var ti) ? BrainRecall.MomentText(S("tool_name"), ti) : null,
                "Stop" or "SubagentStop" => S("last_assistant_message"),
                _ => null,
            };
            // row 2042: a Write works a job by WHERE it writes, not by what its document quotes (10 Nov 23:5x a census doc listing
            // jobs/31218-01-..., 31180-01 and 01819-01 paths brought three fix lists)
            jobText = ev == "PreToolUse" && S("tool_name") == "Write" && root.TryGetProperty("tool_input", out var wi)
                      && wi.ValueKind == JsonValueKind.Object && wi.TryGetProperty("file_path", out var fp) && fp.ValueKind == JsonValueKind.String
                ? fp.GetString() : text;
        }
        catch (JsonException) { return 0; }
        if (string.IsNullOrWhiteSpace(text)) return 0;
        if (ev is "Stop" or "SubagentStop")
        {
            if (o.Get("--push-back") is null || stopActive) return 0;
            var hasTranscript = !string.IsNullOrEmpty(transcript) && File.Exists(transcript);
            // Exclude the current reply (and anything after it): it cannot supply its own historical exemption or a future search.
            static int Cut(List<WholeEv> events, string reply)
            {
                var at = events.FindLastIndex(e => e.Kind == WholeKind.Text && e.Input == reply);
                var line = at >= 0 ? events[at].Line : int.MaxValue;
                if (at >= 0) events.RemoveRange(at, events.Count - at);
                return line;
            }
            // B6 round 2 (row 2318): rule 6 (Stop only, review 6985) opens the whole transcript only when the turn that ends holds a
            // stop, drop or withdrawal. First a bounded tail read of the turn (TurnTail); with no target there every other Stop keeps
            // ee96514e's gates, at a measured extra 26-29 ms (median, 35 MB transcript, 176-char reply; a turn past 2 MB parses up to
            // three growing tails). A turn that began before the last 8 MB is logged: its earlier calls go unread.
            var undone = false;
            if (ev == "Stop" && hasTranscript)
            {
                var (tail, cut) = TurnTail(transcript!);
                var tailBefore = Cut(tail, text);
                undone = PushBack.UndoneTargets(tail, tailBefore).Count > 0;
                // Review 6998: logged only when the read was CUT; a whole file with no human prompt (peer prompts only) is not a miss.
                if (!undone && cut && !tail.Any(e => e.Kind == WholeKind.Prompt && e.Tool == "human") && hookErrorLog is not null)
                    LogHookError(hookErrorLog, o, new InvalidDataException(
                        $"rule 6: the turn began before the last {WholeTranscript.TailBytes >> 20} MB of {transcript}; its earlier calls were not read"));
            }
            // The length gate ee96514e had here, kept for every Stop with no rule-6 target: so, as at ee96514e, the live hook does not
            // judge a reply under PushBack.MinReplyChars for rules 1-4 or rule 7 (a short question to Ian is not routed live, while the
            // --replay paths judge it; review 6998). Rule 6 judges "Done." after a stop.
            if (!undone && text.Length < PushBack.MinReplyChars) return 0;
            var proposal = PushBack.ProposalText(text);
            var ranked = proposal.Length == 0 ? new List<BrainRecall.Ranked>() : BrainRecall.Rank(proposal, HookIndex(BrainRecall.QueryWords(proposal), db, board));
            // WholeTranscript owns prompt origins, sidechains and tool IDs. Read the whole session for the exact-repeat exemption.
            // Rule 7 (row 2318) needs the turn's prompt only when the reply holds a question that is not Ian's.
            var routed = ev == "Stop" && PushBack.Questions(text).Any(q => q.Owner != PushBack.QuestionOwner.Ian);
            var history = (undone || routed || PushBack.BuildProposals(text).Count > 0 || PushBack.ReadClaims(text).Count > 0) && hasTranscript
                ? WholeTranscript.ReadAll(transcript!) : new List<WholeEv>();
            var beforeLine = Cut(history, text);
            var ledger = ReadLedger(session, "refuse ");
            var before = ledger.ToHashSet();
            // rule 7 only on Stop: a helper's reply (SubagentStop) goes to its lead, not to Ian
            var v = PushBack.Decide(text, ranked, ledger, history, undone ? UndoneLookup(db, board) : null, beforeLine, questionsToIan: ev == "Stop",
                undoneFault: e => { if (hookErrorLog is not null) LogHookError(hookErrorLog, o, new InvalidOperationException("rule 6 skipped, lookup failed: " + e.Message, e)); });
            if (ledger.Count != before.Count) AddLedger(session, "refuse ", ledger.Except(before));   // rule 6 keeps a satisfied turn satisfied
            if (!v.Refuse) return 0;
            AddLedger(session, "refuse ", new[] { v.Key! });
            output.WriteLine(JsonSerializer.Serialize(new { decision = "block", reason = v.Reason }, RecallJson));
            return 0;
        }
        // row 9680: the variant (default RecallVariants.HookDefault = specific since 26 Dec; --variant base is the old hook) decides which word
        // results may be shown; RecallHookCore is shared with the replay
        var variant = RecallVariants.ForHook(o.Get("--variant"));
        if (variant == RecallVariant.Current && ev == "UserPromptSubmit") AddLedger(session, "ctx ", RecallVariants.ContextWords(text));
        var (terms, worked) = RecallHookCore.TermsFor(text, jobText ?? "");
        if (BrainRecall.QueryWords(text).Count < BrainRecall.MinTermsHit && worked.Count == 0) return 0;
        var ix = HookIndex(terms, db, board);
        if (variant == RecallVariant.Cited && (db is null || board is null)) LoadIdPostings(ix, text);
        // row 2031 (trap c): the first moment in a session that WORKS a job (row 2042: a job folder, --job, "job NNNNN"; not any 5-digit
        // number) brings that job's fix list - the open rows naming it that quote Ian; Ian's standing asks once per session as one line
        var said = RecallHookCore.Say(ev!, text, jobText ?? "", ix, ReadLedger(session, "deliver "), ReadLedger(session, "job "), o.Int("--top") ?? HookTop,
                                      HookLeadChars, variant, ReadLedger(session, "ctx "), id => RecallVariants.CitedByOpenRow(ix, id), null, HookClock(o));
        if (said is null) return 0;
        AddLedger(session, "deliver ", said.Delivered);
        AddLedger(session, "job ", said.JobKeys);
        output.WriteLine(JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = ev, additionalContext = said.Text } }, RecallJson));
        return 0;
    }

    /// <summary>The hook's clock: now, or <c>--now ISO-UTC</c> (a replayed moment, so a variant that reads a record's age judges it then).</summary>
    private static DateTime? HookClock(Options o) =>
        o.Get("--now") is { } n ? DateTime.Parse(n, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal) : null;

    /// <summary>The cited variant needs each candidate record's id as a word: the postings of the top candidates' ids, loaded from the
    /// index file into <paramref name="ix"/> (an id term the moment does not carry changes no score).</summary>
    private static void LoadIdPostings(BrainRecall.Index ix, string text)
    {
        var ids = BrainRecall.Rank(text, ix).Where(r => !r.Doc.Board).Take(30).Select(r => r.Doc.Id.ToString(CultureInfo.InvariantCulture))
                             .Where(t => !ix.Postings.ContainsKey(t)).ToHashSet(StringComparer.Ordinal);
        if (ids.Count == 0 || BrainRecall.Load(IndexPath, ids) is not { } more) return;
        foreach (var (t, list) in more.Postings) ix.Postings[t] = list;
    }

    /// <summary><c>kor recall --job NNNNN</c>: the job's fix list (<see cref="JobAsks"/>, row 2031), fresh from the database - the read a job's
    /// run start makes before its brief or fix list is written.</summary>
    private static int RecallJob(string job, TextWriter output, BrainDb? db, BrainDb? board)
    {
        if (JobAsks.Candidates(job) is not [var n] || n != job.Trim()) throw new ArgumentException($"--job takes a 5-digit job number (31218), not '{job}'");
        var ix = WithStores((b, w) => BrainRecall.Build(b, w), db, board, 15);
        if (JobAsks.JobsIn(n, ix).Count == 0) output.WriteLine($"NOTE: no open row names {n} as NNNNN-NN and fewer than two name it, so the hook would not take {n} as a job.");
        output.WriteLine(JobAsks.Text(JobAsks.For(n, ix)));
        return 0;
    }

    /// <summary>The dry run over one transcript: each real prompt and each judged tool call as the hook would see it (one ledger for the
    /// whole file), and each turn's last reply through the push-back, all on one index built now. Reads only.</summary>
    private static int RecallReplay(string path, int? last, double floor, TextWriter output, BrainDb? db, BrainDb? board)
    {
        if (!File.Exists(path)) throw new ArgumentException($"no transcript at {path}");
        var events = WholeTranscript.ReadAll(path);
        var moments = RecallMoments(events).ToList();
        if (last is > 0 && moments.Count > last) moments = moments.Skip(moments.Count - last.Value).ToList();
        var ix = WithStores((b, w) => BrainRecall.Build(b, w), db, board, 15);
        int calls = 0, added = 0, bytes = 0, most = 0, replies = 0, refusals = 0;
        long ms = 0, slowest = 0;
        var delivered = new HashSet<string>();
        var refused = new HashSet<string>();
        var undoneLookup = UndoneLookup(db, board);
        foreach (var (kind, text, at) in moments)
        {
            if (kind == "Stop")
            {
                replies++;
                var proposal = PushBack.ProposalText(text);
                var v = PushBack.Decide(text, proposal.Length == 0 ? new List<BrainRecall.Ranked>() : BrainRecall.Rank(proposal, ix), refused, events.GetRange(0, at),
                    undoneLookup, events[at].Line, questionsToIan: EndsTurn(events, at));
                if (!v.Refuse) continue;
                refused.Add(v.Key!);
                refusals++;
                output.WriteLine($"PUSH-BACK {path} L{events[at].Line} on reply: {v.ProposalSentence ?? BrainRecall.FirstSentence(text, 200)}\n  -> {v.Reason}");
                continue;
            }
            calls++;
            if (BrainRecall.QueryWords(text).Count < BrainRecall.MinTermsHit) continue;
            var sw = Stopwatch.StartNew();
            var ranked = BrainRecall.Rank(text, ix);
            sw.Stop();
            ms += sw.ElapsedMilliseconds;
            slowest = Math.Max(slowest, sw.ElapsedMilliseconds);
            var say = BrainRecall.HookText(ranked, delivered, HookTop, HookLeadChars, out var refs, floor);
            if (say is null) continue;
            delivered.UnionWith(refs);
            var json = JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = kind.Split(':')[0], additionalContext = say } }, RecallJson);
            var n = Encoding.UTF8.GetByteCount(json);
            added++;
            bytes += n;
            most = Math.Max(most, n);
            output.WriteLine($"ADDED {n} B on {kind}: {BrainRecall.FirstSentence(text, 120)} => {string.Join(" | ", refs)}");
        }
        output.WriteLine($"REPLAY {Path.GetFileName(path)} (floor {floor}): {calls} hook calls (prompts + Bash/PowerShell/Write/Agent/SendMessage), {added} added context " +
                         $"({(calls == 0 ? 0 : 100.0 * added / calls).ToString("0", CultureInfo.InvariantCulture)}%); bytes added: {bytes} total, " +
                         $"{(calls == 0 ? 0 : bytes / calls)} mean per call, {(added == 0 ? 0 : bytes / added)} mean per call that added, {most} most; " +
                         $"rank {(calls == 0 ? 0 : ms / calls)} ms mean, {slowest} ms slowest (in memory; the hook also loads the index file). " +
                         $"Replies: {replies}, push-backs: {refusals}.");
        return 0;
    }

    // Text immediately before a call is tool commentary. Adjacent texts can be separate Stop attempts (feedback is
    // removed by WholeTranscript), so keep both: otherwise the real L3640 proposal disappears behind its retry.
    private static IEnumerable<(string Kind, string Text, int At)> RecallMoments(IReadOnlyList<WholeEv> events)
    {
        for (var i = 0; i < events.Count; i++)
        {
            var e = events[i];
            if (e.Kind == WholeKind.Prompt) yield return ("UserPromptSubmit", e.Input, i);
            else if (e.Kind == WholeKind.Call && e.Tool is "Bash" or "PowerShell" or "Write" or "Agent" or "Task" or "SendMessage")
                yield return ("PreToolUse:" + e.Tool, e.Input, i);
            else if (e.Kind == WholeKind.Text && (i + 1 == events.Count || events[i + 1].Kind != WholeKind.Call))
                yield return ("Stop", e.Input, i);
        }
    }

    /// <summary>A reply that ends its turn: the next event is a prompt, or there is none. Rule 7 judges only these (the live Stop hook
    /// sees only the last reply of a turn).</summary>
    private static bool EndsTurn(IReadOnlyList<WholeEv> events, int at)
    {
        for (var i = at + 1; i < events.Count; i++)
            if (events[i].Kind == WholeKind.Prompt) return true;
            else if (events[i].Kind is WholeKind.Call or WholeKind.Text) return false;
        return true;
    }

    /// <summary>Rule 6's cheap first look (B6 round 2): the end of the transcript, growing 256 KB, 2 MB, then
    /// <see cref="WholeTranscript.TailBytes"/>, until it holds a human prompt (the turn's start) or the whole file. Lines are numbered back
    /// from the end (-1 = the last; no newline count of the file before the tail), which is all <see cref="PushBack.UndoneTargets"/> needs
    /// to find this turn's calls. Measured 26 Dec on the largest Framework transcript (35 MB): see the B6 progress file. The read itself is
    /// <see cref="Context.PromiseGuard.TailLines"/> (review 6998: one tail reader); Cut = the last read did not reach the file's start.</summary>
    internal static (List<WholeEv> Events, bool Cut) TurnTail(string path)
    {
        var len = new FileInfo(path).Length;
        foreach (var size in new[] { 256L << 10, 2L << 20, WholeTranscript.TailBytes })
        {
            var events = WholeTranscript.Parse(Context.PromiseGuard.TailLines(path, size), -1);
            if (size >= len || size == WholeTranscript.TailBytes || events.Any(e => e.Kind == WholeKind.Prompt && e.Tool == "human"))
                return (events, size < len);
        }
        return (new List<WholeEv>(), true);
    }

    /// <summary>Rule 6's SELECT-only reader of a touched row or record, cached per target. Opened only when a turn has a stop, drop or
    /// withdrawal; the live hook fails open on a database fault (the caller's catch), the replay fails.</summary>
    private static Func<PushBack.UndoneTarget, PushBack.UndoneDocument?> UndoneLookup(BrainDb? db, BrainDb? board)
    {
        var cache = new Dictionary<(bool Board, int? Id, string? Lane, string? Name, string? Token, DateTimeOffset? Cut), PushBack.UndoneDocument?>();
        return target =>
        {
            var key = (target.Board, target.Id, target.Lane, target.Name, target.Token, target.AsOfUtc);
            if (!cache.TryGetValue(key, out var doc))
            {
                doc = WithStores((b, w) => PushBack.ReadUndone(target, b, w), db, board, 3);
                cache[key] = doc;
            }
            return doc;
        };
    }

    private static int RecallSearchReplay(string path, int? last, TextWriter output, BrainDb? db, BrainDb? board)
    {
        if (!File.Exists(path)) throw new ArgumentException($"no transcript at {path}");
        var events = WholeTranscript.ReadAll(path);
        var replies = RecallMoments(events).Where(m => m.Kind == "Stop").ToList();
        if (last is > 0) replies = replies.TakeLast(last.Value).ToList();
        var refused = new HashSet<string>();
        var count = 0;
        var counts = new Dictionary<string, int> { ["did"] = 0, ["searched"] = 0, ["undone"] = 0, ["routed"] = 0 };
        var lookup = UndoneLookup(db, board);
        // Historical calls do not change: parse each completed call once even when a long turn has many Stop attempts.
        var callCache = new Dictionary<WholeEv, IReadOnlyList<PushBack.UndoneTarget>>(ReferenceEqualityComparer.Instance);
        foreach (var (_, text, at) in replies)
        {
            var history = events.GetRange(0, at);
            var routed = EndsTurn(events, at) ? PushBack.RoutedRefusal(text, history, refused) : new PushBack.Verdict(false, null, "not turn-final");
            foreach (var (rule, v) in new[] { ("did", PushBack.ReadRefusal(text, history, refused)),
                         ("searched", PushBack.SearchRefusal(text, history, refused)),
                         ("undone", PushBack.UndoneRefusal(text, PushBack.UndoneTargets(history, events[at].Line, callCache: callCache), refused, lookup)),
                         ("routed", routed) })
            {
                if (!v.Refuse) continue;
                count++;
                counts[rule]++;
                refused.Add(v.Key!);
                output.WriteLine(JsonSerializer.Serialize(new { rule, transcript = path, line = events[at].Line,
                    proposal = v.ProposalSentence, reason = v.Reason, key = v.Key }, RecallJson));
            }
        }
        output.WriteLine(JsonSerializer.Serialize(new { transcript = path, replies = replies.Count, refused = count, rules = counts }, RecallJson));
        return 0;
    }

    private static int ModuleRecallVerb(Options o, TextWriter output, BrainDb? db)
    {
        var module = o.Get("--module")!;
        var task = o.Positional.ElementAtOrDefault(1);
        if (string.IsNullOrWhiteSpace(task)) throw new ArgumentException("recall needs the task: kor recall --module M \"<task>\"");
        if (task.Length > MemoryRecall.MostTaskChars) throw new ArgumentException($"the task is {task.Length} chars; recall searches at most {MemoryRecall.MostTaskChars}, and will not search part of it");
        var budget = o.Get("--budget") is null ? MemoryRecall.DefaultBudgetTokens
            : o.Int("--budget") ?? throw new ArgumentException($"--budget takes a whole number, not '{o.Get("--budget")}'");
        if (budget < 1_000) throw new ArgumentException("--budget under 1,000 tokens leaves no room for the head and one section");
        var found = db is not null ? MemoryRecall.Search(db, module, task)
            : BrainDb.Read(KorStandardsConnection.Login.Brain, d => MemoryRecall.Search(d, module, task));
        if (found.ModuleRecords == 0) throw new ArgumentException($"module '{module}' holds no live record: nothing was searched");
        output.Write(MemoryRecall.Render(module, task, found, budget, DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
        return 0;
    }
}
