using System.Text.Json;
using System.Text.Json.Serialization;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Start;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// K6 - known at start (Framework docs/KNOWLEDGE-IDE-SPEC-K5-K6.md). It replaces board_render.py and kor_brain.py render
/// in every KOR repo's SessionStart:
/// <c>kor start --module M [--owner O]... [--no-helpers] [--tag T] [--part record|resume|state|memory|records|board|all] [--resume-part] [--page N --pages M] [--newest N] [--hook | --text] [--dir D]
/// [--session S] [--start-source startup|resume|clear|compact|fork] [--cache-dir D]</c>.
/// <c>--hook</c> reads the SessionStart JSON on stdin (session_id, source; garbage is ignored) and prints ONE part's
/// SessionStart JSON (additionalContext at most 9,900 chars; the record part adds watchPaths). Without it, plain text, uncut.
/// Board row 1198 (3 Nov): Claude Code caps EACH hook's additionalContext at 10,000 chars, separately, so the hook's
/// record part leaves STATE NOW and LEGACY MEMORY to parts of their own: <c>--part state</c> (the handover's STATE NOW
/// whole) and <c>--part memory --page N --pages M</c> (the lane's imported memory index, split at whole lines; a page past
/// the content prints nothing). 3 Nov: <c>--part records --page N --pages M</c> carries the module's records the same way
/// (the record part names them with their counts); with <c>--text</c> and a --page it prints that one page, without one
/// every record. <c>--text</c> and <c>--part all</c> stay one page with every section.
/// <c>--newest N</c> is records-only and cannot be paged. Explicit board pages preserve full rows before COMPACT;
/// <c>--text --part board --page N --pages M</c> shows that page, while unpaged board text stays whole.
/// Pre-read validation is shared with enrollment; exceptions reach HookFailure's missing-page JSON. Read failures
/// handled by StartPart still use its UNREADABLE/cache fallback. Neither path repairs or proves shell hook execution.
/// Newest summaries and board pages have distinct cache entries; near-full warnings are saved with the live render.
/// Injected reads/deadline exercise this CLI path without SQL. A hook not wired cannot run or report its warning;
/// a board row longer than a page still requires the renderer's compact fallback.
/// --resume-part moves the split record's resume to the read-only RESUME part, using the same Start and chooser.
/// Its cache is session-specific; record's existing module-only cache is unchanged. Text stays whole. This cannot
/// prove the side hook runs, and a resume over 9,900 is still cut even with a page of its own.
/// </summary>
public static partial class Program
{
    /// <summary>kor start's write phase waits at most this long for any one lock (SET LOCK_TIMEOUT), then records nothing.</summary>
    internal static readonly TimeSpan StartWriteLockWait = TimeSpan.FromSeconds(2);

    private static readonly JsonSerializerOptions HookJson = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>The start verb's existing payload and serializer, shared by success and HookFailure; no hand-built JSON.</summary>
    private static void WriteStartHook(TextWriter output, string context, IReadOnlyList<string>? watch = null)
    {
        var payload = new
        {
            hookSpecificOutput = new
            {
                hookEventName = "SessionStart",
                additionalContext = context,
                watchPaths = watch,
            },
        };
        output.WriteLine(JsonSerializer.Serialize(payload, HookJson));
    }
    private static int StartVerb(Options o, Func<string?> stdin, TextWriter output, bool hook, BrainDb? db, string hookErrorLog,
                                 Func<StartSide>? readSide = null, Func<BoardState>? readBoard = null, TimeSpan? readDeadline = null)
    {
        if (StartOptions.Validate(o.Arguments, hook) is { } reason) throw new ArgumentException(reason);
        StartTrace.Mark("begin");
        var module = o.Get("--module")!;
        var part = o.Get("--part") ?? "all";
        var plans = o.All("--plan");
        var index = o.Get("--index") is not null;
        var pages = o.Int("--pages") ?? 1;
        var page = o.Int("--page") ?? 1;
        var paged = o.Get("--page") is not null || o.Get("--pages") is not null;
        var newest = o.Int("--newest");
        string? session = o.Get("--session"), source = o.Get("--start-source"), transcript = null;
        var dir = o.Get("--dir");
        if (hook && stdin() is { } raw)
        {
            try
            {
                var h = ClaudeCapture.Parse(raw);
                session ??= h.SessionId;
                source ??= h.Source;
                transcript = h.TranscriptPath;
                if (dir is null && h.Cwd is { } cwd && Directory.Exists(cwd)) dir = cwd;
            }
            catch (JsonException) { /* not the hook's JSON: start with no session (the startup rule) */ }
        }
        var cacheDir = o.Get("--cache-dir") ?? StartCache.DefaultDir;
        int? budget = hook ? StartRender.HookBudget : null;
        // A caller's unit of work (a test) is always waited out; the installed kor.exe gives each part 8 s.
        var deadline = readDeadline ?? (db is not null ? Timeout.InfiniteTimeSpan : StartPart.Deadline);
        void Log(Exception e) => LogHookError(hookErrorLog, o, e);
        var texts = new List<string>();
        IReadOnlyList<string>? watch = null;
        var exe = (Environment.ProcessPath ?? "kor").Replace('\\', '/');
        var start = new ModuleState.Start(session, source, transcript);
        if (part is "record" or "all")
        {
            if (source == "compact" && session is not null)
            {
                StartDocs.Rearm(cacheDir, session);   // ... and the start docs (W1/W6)
            }
            (string, IReadOnlyList<string>) Show(ModuleState s)
            {
                // the hook's record part is split (board row 1198): STATE NOW and LEGACY MEMORY are their own parts
                var rendered = (StartRender.Record(s, budget, split: hook, exe, resumePart: o.Get("--resume-part") is not null), StartRender.WatchPaths(s.Fresh));
                StartTrace.Mark("rendered");
                return rendered;
            }
            // The installed kor: (1) READS in a SNAPSHOT transaction that writes nothing (BrainDb.Read: READ COMMITTED if
            // the database refuses snapshot) - found 3 Nov: while a kor test suite held rolled-back transactions, starts
            // came back PART LATE and "UNREADABLE: deadlocked"; (2) WRITES the freshness verdicts and query-check results in
            // a unit of work of its own that waits at most WriteLockWait for a lock, and commits ONLY through the gate - a
            // part the deadline already called late rolls back (review row 193). A write that meets another session's open
            // transaction records nothing and the page says so; the page is the read's either way.
            // A caller's unit of work (a test) does both on it and is never committed.
            var r = StartPart.Run(gate =>
                {
                    if (db is not null) return Show(ModuleState.Load(db, module, start, dir, freshnessCap: TimeSpan.FromSeconds(5)));
                    var read = BrainDb.Read(KorStandardsConnection.Login.Brain,
                                            d => ModuleState.Read(d, module, start, dir, freshnessCap: TimeSpan.FromSeconds(5)));
                    ModuleState shown;
                    try
                    {
                        shown = BrainDb.RetryOnceOnDeadlock(() =>
                        {
                            using var w = BrainDb.Open();
                            w.SetLockTimeout((int)StartWriteLockWait.TotalMilliseconds);
                            var s = ModuleState.Record(w, read, start.SessionId);
                            if (!gate.TryCommit(w.Commit)) throw new OperationCanceledException("kor start: the record part was late - rolled back");
                            return s;
                        }, BrainDb.IsDeadlock, Thread.Sleep);
                    }
                    catch (Exception e) when (BrainDb.IsBlockedWrite(e))
                    {
                        Log(e);
                        shown = ModuleState.NotRecorded(read, $"another session's open transaction held a lock: SQL {((Microsoft.Data.SqlClient.SqlException)e).Number}");
                    }
                    return Show(shown);
                },
                StartCache.PathFor(cacheDir, module, "record", hook), budget, deadline,
                $"read the record by hand: \"{exe}\" memory --module \"{module}\" and kor events --module \"{module}\"", () => DateTime.Now, Log);
            texts.Add(SecretGuard.Mask(r.Text)!);   // mistake 138: a page from the cache, written before the guard, is masked too
            watch = r.WatchPaths;
        }
        if (part is "state" or "memory" or "records" or "resume")
        {
            // board row 1198: a side part - its own hook entry, its own 9,900 - only READS (SNAPSHOT, never committed)
            var state = part == "state";
            var resume = part == "resume";
            // records (the lead, 3 Nov): paged at the hook's 9,900 in the hook AND in --text when --page/--pages is given (one page
            // as the session reads it); --text without them prints every record
            var records = part == "records";
            int? pageBudget = budget ?? (records && paged ? StartRender.HookBudget : null);
            string Render(StartSide side)
            {
                if (state) return StartRender.State(side, budget);
                if (resume) return StartRender.Resume(side, budget);
                if (!records) return StartRender.Memory(side, page, pages, budget, exe, index);
                if (newest is { } n) return StartRender.RecordsNewest(side, n, budget, exe);
                var text = StartRender.RecordsPage(side, page, pages, pageBudget, exe);
                return paged ? StartRender.NearFull(text, "records", page, pages, budget,
                    text.Contains($"are past page {pages} of the session start", StringComparison.Ordinal)) : text;
            }
            var r = StartPart.Run(() => (readSide is not null ? Render(readSide())
                                         : db is not null ? Render(ModuleState.ReadSide(db, module, dir, state, readChecks: index, start: resume ? start : null))
                                         : Render(BrainDb.Read(KorStandardsConnection.Login.Brain, d => ModuleState.ReadSide(d, module, dir, state, readChecks: index, start: resume ? start : null))),
                                         (IReadOnlyList<string>)Array.Empty<string>()),
                resume ? StartCache.ResumePathFor(cacheDir, module, session, hook)
                    : StartCache.PathFor(cacheDir, module, state ? "state" : records ? newest is { } n ? $"records-newest{n}"
                    : $"records{page}of{pages}{(paged ? "" : "all")}" : $"memory{page}of{pages}{(index ? "-index" : "")}", hook), budget, deadline,
                state ? $"read the handover's STATE NOW by hand (kor start --module \"{module}\" --part state --text)"
                      : resume ? $"read the resume by hand: kor start --module \"{module}\" --part resume --text"
                      : records ? $"read the lane's records by hand: kor start --module \"{module}\" --part records --text (or \"{exe}\" memory --module \"{module}\")"
                      : $"read the lane's memory by hand: kor start --module \"{module}\" --part memory{(index ? " --index" : "")} --text", () => DateTime.Now, Log);
            texts.Add(SecretGuard.Mask(r.Text)!);
        }
        if (part is "board" or "all")
        {
            var noHelpers = o.Get("--no-helpers") is not null;
            // --tag T with --owner: only the owners' rows tagged T (BoardState.Tagged), the header saying so with the full open
            // count. --tag T with NO --owner (the lead, 3 Nov: one product owner, tag-filtered board): every open row of ANY
            // owner tagged T, and no owner named (BoardState.LoadTagged) - the confidentiality wall's board.
            var tag = o.Get("--tag") is { } t ? (string.IsNullOrWhiteSpace(t) ? throw new ArgumentException("--tag needs a name") : t) : null;
            var tagOnly = tag is not null && o.Owners.Count == 0;
            if (tagOnly && noHelpers) throw new ArgumentException("--no-helpers belongs with --owner: --tag alone reads every owner's tagged rows");
            var owners = o.Owners.Count > 0 ? o.Owners : tagOnly ? new List<string>() : new List<string> { module };
            var command = BoardRender.FullBoardCommand(module, BoardState.Distinct(owners), noHelpers, tag);
            var boardClock = System.Diagnostics.Stopwatch.StartNew();
            TimeSpan WaitRemaining() => StartPart.Deadline - TimeSpan.FromMilliseconds(250) - boardClock.Elapsed;
            var r = StartPart.Run(() =>
                {
                    // the board is only READ: SNAPSHOT (READ COMMITTED if refused), never committed
                    var state = readBoard is not null ? readBoard() : BrainDb.Read(KorStandardsConnection.Login.Board, b =>
                    {
                        var loaded = tagOnly ? BoardState.LoadTagged(b, tag!, WaitRemaining, dir)
                            : BoardState.Load(b, owners, withHelpers: !noHelpers, WaitRemaining, dir);
                        return plans.Count == 0 ? loaded : loaded with { PlanLines = PlanSteps.Load(plans, dir, ids => PlanSteps.ExistingRows(b, ids)) };
                    });
                    if (tag is not null && !tagOnly) state = state.FilterByTag(tag);
                    return (BoardRender.Render(state, DateTime.Now, budget, command, paged ? page : null, pages, warn: hook && paged),
                        (IReadOnlyList<string>)Array.Empty<string>());
                },
                // review row 311: a tag-only board has its own cache and its own by-hand line (never the whole vw_Board)
                StartCache.PathFor(cacheDir, module, BoardRender.CachePart(tag, tagOnly, plans, paged ? page : null, pages), hook), budget, deadline,
                BoardRender.ByHand(tag, tagOnly, command), () => DateTime.Now, Log);
            texts.Add(SecretGuard.Mask(r.Text)!);   // mistake 138: a page from the cache, written before the guard, is masked too
        }
        // a memory page past the lane's content has nothing to say: the hook prints nothing (Claude Code adds no context).
        // After every part, so it reads the one part this hook ran (review row 247: placed before the board block it threw
        // on --part board, whose failure a hook logs and exits 0 on - THE BOARD would have vanished from every start).
        if (hook && part is "memory" or "records" or "board" && texts.Count == 1 && texts[0].Length == 0) return 0;
        if (hook) WriteStartHook(output, texts[0], part == "record" && watch is { Count: > 0 } ? watch : null);
        else output.WriteLine(string.Join("\n\n", texts));
        return 0;
    }

    /// <summary>
    /// W1/W6: <c>kor start-docs --doc P [--doc P ...] --hook</c> on PreToolUse, every tool. The rules, what it reads and what it
    /// does not are <see cref="StartDocs"/>'s header. Relative --doc paths resolve against the hook's cwd. Bad input, a subagent,
    /// no transcript, KOR_START_GATE=off, a reading tool: allow. Exit 0 always in hook mode; never reads the database, and a
    /// refusal writes one oversight.GuardRefusal row (<see cref="LogStartRefusal"/>, 3 s cap, a failure never changes the decision).
    /// </summary>
    private static int StartDocsVerb(Options o, Func<string?> stdin, TextWriter output, bool hook, BrainDb? board = null,
                                     string? hookErrorLog = null)
    {
        void Say(string text) { if (!hook) output.WriteLine(text); }
        var docArgs = o.All("--doc");
        if (docArgs.Count == 0) throw new ArgumentException("start-docs needs --doc <path> (one or more)");
        if (StartGate.Lifted(Environment.GetEnvironmentVariable)) { Say("allow: KOR_START_GATE=off"); return 0; }
        var raw = stdin();
        if (string.IsNullOrWhiteSpace(raw)) { Say("allow: no hook input"); return 0; }
        string? tool, session, transcript, agent, cwd;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { Say("allow: the input is not a JSON object"); return 0; }
            tool = Str(root, "tool_name");
            session = Str(root, "session_id");
            transcript = Str(root, "transcript_path");
            agent = Str(root, "agent_id");
            cwd = Str(root, "cwd");
        }
        catch (JsonException) { Say("allow: the input is not JSON"); return 0; }
        if (tool is null || session is null || agent is not null || transcript is null || !File.Exists(transcript)) { Say("allow: no session transcript, or a subagent"); return 0; }
        if (StartDocs.ReadingTools.Contains(tool)) { Say($"allow: {tool} only reads"); return 0; }
        var cacheDir = o.Get("--cache-dir") ?? StartCache.DefaultDir;
        var open = StartDocs.OpenMarker(cacheDir, session);
        if (File.Exists(open)) { Say("allow: this session's start docs are read"); return 0; }
        // relative docs belong to the PROJECT, not wherever the session has cd'd to (review 2291: a session in a subfolder
        // would find the doc 'not on disk' and pass without the read); Claude Code sets CLAUDE_PROJECT_DIR for hooks
        var projectRoot = Environment.GetEnvironmentVariable("CLAUDE_PROJECT_DIR") is { Length: > 0 } pd ? pd : cwd;
        var docs = docArgs.Select(a => StartDocs.ParseDoc(a, projectRoot)).ToList();
        var d = StartDocs.Decide(docs, StartDocs.Scan(StartGate.ReadLines(transcript), docs), p => File.Exists(p) ? File.ReadAllLines(p) : null);
        var deniedPath = StartDocs.DeniedMarker(cacheDir, session);
        void Mark(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        if (d.Allow)
        {
            Mark(open, d.Reason);
            Say("allow: " + d.Reason);
            return 0;
        }
        var denied = File.Exists(deniedPath) && int.TryParse(File.ReadAllText(deniedPath), out var n) ? n : 0;
        if (denied >= StartGate.MaxDenials)
        {
            Mark(open, "gave up: " + d.Reason);
            var text = $"START DOCS GATE OPENED after {denied} refusals WITHOUT the read it asks for: {d.Reason} What those docs hold is NOT read: answer it 'not checked'.";
            output.WriteLine(hook ? JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", additionalContext = text } }) : "allow: " + text);
            return 0;
        }
        var lastAt = File.Exists(deniedPath) ? File.GetLastWriteTime(deniedPath) : (DateTime?)null;
        var next = StartGate.NextDenied(denied, lastAt, DateTime.Now);
        if (next != denied || lastAt is null) Mark(deniedPath, next.ToString(System.Globalization.CultureInfo.InvariantCulture));
        output.WriteLine(hook
            ? JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "deny", permissionDecisionReason = d.Reason } })
            : "deny: " + d.Reason);
        if (hook) LogStartRefusal(board, hookErrorLog, o, StartDocs.GuardName, "start docs unread", session, cwd, d.Reason);
        return 0;
    }

    /// <summary>
    /// W7 (Framework handover 19 Nov): a start gate's refusal is one oversight.GuardRefusal row, so a guard row can close citing a
    /// live refusal. Hook mode only (a by-hand run is a test, not a refusal). The decision stands whether or not it is logged:
    /// any failure goes to the hook error log. Pattern: Program.Context.cs LogRefusal.
    /// </summary>
    private static void LogStartRefusal(BrainDb? board, string? hookErrorLog, Options o, string guard, string rule, string? session,
                                        string? cwd, string reason)
    {
        try
        {
            var repo = cwd is not null && Directory.Exists(cwd) && Git.TopLevelFast(cwd) is { } top ? Git.ModuleOf(top) : null;
            if (board is not null) CheckStore.LogGuardRefusal(board, guard, rule, session, repo, reason);
            else BrainDb.Use3s(KorStandardsConnection.Login.Board, b => CheckStore.LogGuardRefusal(b, guard, rule, session, repo, reason));
        }
        catch (Exception e) { if (hookErrorLog is not null) LogHookError(hookErrorLog, o, e); }
    }

}
