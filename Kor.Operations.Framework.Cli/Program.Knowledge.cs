using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Records;
using Kor.Operations.Framework.Stall;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// K4 (capture-start, capture-check, record, memory) and K5b (issue, check, resolve) - Framework
/// docs/KNOWLEDGE-IDE-SPEC-K4-K7.md and KNOWLEDGE-IDE-SPEC-K5-K6.md. Every record write goes through RecordStore; every
/// write of a record also writes a 'record' event, which is the K4 marker capture-check measures from.
/// </summary>
public static partial class Program
{
    public static readonly string[] RecordKinds = { "finding", "decision", "dead-end", "lesson", "reference" };   // reference: K6 _five-questions (CK_Memory_Kind allows it since 162)

    // ---- K4: capture-start / capture-check ---------------------------------------------------------------------------
    private static int CaptureStart(Options o, Func<string?> stdin, TextWriter output, bool hook, BrainDb? db)
    {
        var h = ClaudeCapture.Parse(stdin() ?? throw new ArgumentException("capture-start reads the SessionStart JSON on stdin"));
        var e = SessionCapture.Start(h, o.Get("--module"));
        var id = BrainStore.Insert(e, db);
        if (!hook) output.WriteLine($"recorded brain.Event {id}: {e.Module} session-start {e.Session} {e.Ref}");
        return 0;
    }

    /// <summary>
    /// Stop hook. stop_hook_active with no transcript to read -> allow before ANY database call (a continuation whose turn
    /// can be read is judged - SessionCapture.Check). Otherwise one unit of work: read the marker and the
    /// commits, write the capture-ask, commit; only then print the block. Any failure allows (hook mode exits 0 silent).
    /// </summary>
    private static int CaptureCheck(Options o, Func<string?> stdin, TextWriter output, bool hook, BrainDb? db, string hookErrorLog,
                                    Func<string, BrainDb, (int AgeSeconds, bool NeverSaved)?>? readResumeAge = null)
    {
        if (o.Get("--replay") is { } replay) return CaptureCheckReplay(replay, o.Get("--since"), output);
        var h = ClaudeCapture.Parse(stdin() ?? throw new ArgumentException("capture-check reads the Stop JSON on stdin"));
        // row 1393: a continuation Stop is judged too (SessionCapture.Check) - only with no transcript to read is it allowed
        // here without a database call
        if (h.StopHookActive && string.IsNullOrWhiteSpace(h.TranscriptPath))
        {
            if (!hook) output.WriteLine("allow: stop_hook_active - no database call");
            return 0;
        }
        // the turn is read ONCE, here (the absence Stop rule that shared it, #150931, is cut: D9, Ian 26 Dec #164098)
        TurnCapture.Turn? turn = null;
        try { turn = TurnCapture.LastTurn(h.TranscriptPath); } catch (Exception) { turn = null; }
        if (turn is not null && h.LastAssistantMessage is { Length: > 0 } last) turn = turn with { FinalReply = last };
        var d = BrainDb.Use(db, x => SessionCapture.Check(x, h, o.Get("--module"), readTurn: _ => turn, readResumeAge: readResumeAge));
        if (d.FreshnessError is { } fault) LogHookError(hookErrorLog, o, fault);
        if (d.Block)
        {
            // D9 item (d): the block is one oversight.GuardRefusal row, after the ask is committed; a caller's own brain session
            // (tests: rolled back) means a test - never logged to the live table. Logging never changes the block.
            if (db is null)
                try { BrainDb.Use3s(KorStandardsConnection.Login.Board, b => LogCaptureAsk(b, h, d)); }
                catch (Exception e) when (e is not OutOfMemoryException) { LogHookError(hookErrorLog, o, e); }
            output.WriteLine(hook ? SessionCapture.BlockJson(d.Reason!) : $"block (capture-ask brain.Event {d.AskEventId}): {d.Reason}");
        }
        else if (!hook) output.WriteLine($"allow: {d.Why}");
        return 0;
    }

    /// <summary>The capture-ask block's oversight.GuardRefusal row (Guard <see cref="SessionCapture.GuardName"/>): the rule names
    /// its brain.Event ask, Matched is the reason's start (masked by LogGuardRefusal). Returns the row id.</summary>
    internal static int LogCaptureAsk(BrainDb board, ClaudeCapture.HookInput h, SessionCapture.Decision d)
    {
        var repo = h.Cwd is not null && Directory.Exists(h.Cwd) && Git.TopLevelFast(h.Cwd) is { } top ? Git.ModuleOf(top) : null;
        return StallStore.LogGuardRefusal(board, SessionCapture.GuardName, $"row 1393 capture-ask brain.Event #{d.AskEventId}", h.SessionId, repo,
                                          d.Reason ?? "");   // ForGuardLog masks, then cuts to 400 (review 7064)
    }

    /// <summary>
    /// Row 1393's dry run: <c>kor capture-check --replay &lt;transcript.jsonl | list.txt&gt; [--since 2026-10-04T07:00Z]</c>.
    /// Every turn of each transcript (a .txt names one transcript per line) through the SAME rules the Stop hook uses
    /// (<see cref="TurnCapture.Evaluate"/>); "recorded" is read off the turn's own commands (a kor record / kor issue /
    /// kor_brain.py note that did not fail), because the DB rows of an old turn are not tied to it by time here. One JSON
    /// line per turn at or after --since, then one summary line. Reads only; writes nothing anywhere. The commit ask is not
    /// replayed (it is unchanged, and keyed on DB events). Resume freshness is an ESTIMATE from completed non-test save
    /// results and transcript timestamps, not evidence that a LaneState row exists; live Stop reads only the database.
    /// </summary>
    private static int CaptureCheckReplay(string what, string? sinceText, TextWriter output)
    {
        var files = what.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
            ? File.ReadAllLines(what).Select(l => l.Trim()).Where(l => l.Length > 0).ToList()
            : new List<string> { what };
        DateTimeOffset? since = sinceText is null ? null : DateTimeOffset.Parse(sinceText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        int turns = 0, asked = 0, recorded = 0, unreadable = 0, staleResumes = 0;
        var byKind = new Dictionary<string, int>();
        foreach (var f in files)
        {
            List<TurnCapture.Turn> all;
            // a transcript that is not there is unreadable, not "no turns" (review row 364)
            if (!File.Exists(f)) { unreadable++; output.WriteLine(JsonSerializer.Serialize(new { transcript = f, error = "not found" })); continue; }
            try { all = TurnCapture.Turns(f); }
            catch (Exception e) { unreadable++; output.WriteLine(JsonSerializer.Serialize(new { transcript = f, error = e.Message })); continue; }
            var launches = all.SelectMany(t => t.Tools).GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
            var startedAt = all.Select(t => t.Start.At).FirstOrDefault(at => at is not null);
            DateTimeOffset? lastSavedAt = null;
            foreach (var whole in all)
            {
                var previousSave = lastSavedAt;
                lastSavedAt = TurnCapture.ReplayResumeSavedAt(whole, previousSave); // keep history before --since too
                if (since is { } s && (whole.Start.At is null || whole.Start.At < s)) continue;
                // as the live hook sees it: first at the turn's FIRST Stop (what was done and said up to the first Stop-hook
                // feedback); if nothing is asked there and another hook blocked, again at the continuation's Stop, over the
                // whole turn (its replies at both Stops). Asked at most once either way.
                var t = whole.AtFirstStop();
                turns++;
                var runs = TurnCapture.ForegroundRuns(t).Concat(TurnCapture.BackgroundRuns(t, launches)).ToList();
                var reasons = TurnCapture.Evaluate(t, runs);
                var rec = TurnCapture.RecordedInTranscript(t);
                if (reasons.Count == 0 && whole.FirstStopLine is not null)
                {
                    t = whole with { FinalReply = (whole.FirstStopReply ?? "") + "\n" + whole.FinalReply };
                    runs = TurnCapture.ForegroundRuns(t).Concat(TurnCapture.BackgroundRuns(t, launches)).ToList();
                    reasons = TurnCapture.Evaluate(t, runs);
                    rec = TurnCapture.RecordedInTranscript(t);
                }
                if (rec) recorded++;
                var asks = reasons.Count > 0 && !rec;
                var savedAtStop = TurnCapture.ReplayResumeSavedAt(t, previousSave);
                var resumeFrom = savedAtStop ?? startedAt;
                var resumeStale = asks && t.EndAt is { } stopAt && resumeFrom is { } from && stopAt - from > SessionCapture.ResumeStaleAfter;
                if (resumeStale) staleResumes++;
                if (asks)
                {
                    asked++;
                    foreach (var k in reasons.Select(r => r.Kind).Distinct()) byKind[k] = byKind.GetValueOrDefault(k) + 1;
                }
                output.WriteLine(JsonSerializer.Serialize(new
                {
                    transcript = f, line = t.Start.Line, end = t.EndLine, at = t.Start.At, origin = t.Start.Origin, peer = t.Start.PeerName, entry = t.Start.Entrypoint,
                    asks, recorded = rec, resume_stale = resumeStale, resume_clock = "transcript",
                    // masked like the prompt and reply heads: a replay prints transcript text, never a credential value
                    reasons = reasons.Select(r => new { kind = r.Kind, line = r.Line, text = SecretGuard.Mask(r.Text) }),
                    prompt = Head(t.Start.Text, 300), reply = Head(t.FinalReply, 300), runs = runs.Count,
                }, ReplayJson));
            }
        }
        output.WriteLine($"replay: {files.Count} transcript(s), {unreadable} unreadable; {turns} turn(s){(since is null ? "" : $" since {since:O}")}; " +
                         $"asked {asked} of {turns}; stale resume {staleResumes} (transcript clock estimate); {recorded} recorded something themselves; by reason (a turn can have several): " +
                         string.Join(", ", byKind.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}")));
        return 0;
    }

    private static readonly JsonSerializerOptions ReplayJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string Head(string s, int n)
    {
        var t = s.ReplaceLineEndings(" ").Trim();
        return SecretGuard.Mask(t.Length <= n ? t : t[..(n - 3)] + "...")!;
    }

    // ---- K4: kor record / kor memory --------------------------------------------------------------------------------
    /// <summary>
    /// kor record --module M --kind finding|decision|dead-end|lesson|reference --name N --says D --source git:path[@rev] | run:&lt;event id&gt;
    /// | query:[brain:|board:]SELECT ... [--session S] [--body-file F] [--dir D]. The same live name is superseded. Writes a
    /// 'record' event (the K4 marker) in the same unit of work. Issues and resolutions are refused: they need a check.
    /// </summary>
    private static int Record(Options o, TextWriter output, TextWriter error, BrainDb? db, BrainDb? board)
    {
        var lane = o.Get("--module") ?? throw new ArgumentException("record needs --module <lane>");
        var where = o.Get("--dir") ?? Environment.CurrentDirectory;
        if (Enroll.EnrollCheck.WorktreeModule(lane, where) is { } main)
        {
            error.WriteLine($"--module {lane} is a worktree of {main}: use --module \"{main}\"");
            return 1;
        }
        var kind = o.Get("--kind") ?? throw new ArgumentException("record needs --kind finding|decision|dead-end|lesson|reference");
        if (kind is "issue" or "resolution")
            throw new RecordRefusedException($"kind '{kind}' is not written by kor record: an issue is written by `kor issue` " +
                                             "(it needs its check: --check test|gate|query|source --check-ref ...), and closed only by evidence (`kor check`, `kor resolve`)");
        if (!RecordKinds.Contains(kind)) throw new ArgumentException($"record kind '{kind}' is not finding|decision|dead-end|lesson|reference");
        var name = o.Get("--name") ?? throw new ArgumentException("record needs --name <slug>");
        var says = o.Get("--says") ?? throw new ArgumentException("record needs --says \"...\"");
        var body = o.Get("--body-file") is { } f ? File.ReadAllText(f) : says;
        var src = o.Get("--source") ?? throw new ArgumentException("record needs --source git:path[@rev] | run:<event id> | query:SELECT ...");
        var session = o.Get("--session") ?? BrainStore.CurrentSession();
        var by = Who(session);
        // row 9725: a capability/absence claim cites the code it is about - before any DB read, and before a lesson's CHECK
        // line is added; this one path covers a new record and the restate of a live name below
        var srcKind = src.StartsWith("git:", StringComparison.Ordinal) ? "git" : src.StartsWith("query:", StringComparison.Ordinal) ? "query"
                    : src.StartsWith("run:", StringComparison.Ordinal) ? "run" : null;
        if (Enforce.CapabilityClaimGuard.Refusal(kind, srcKind, says + "\n" + body) is { } claim)
            throw new RecordRefusedException(Enforce.CapabilityClaimGuard.Reason(claim, srcKind));
        if (kind == "lesson")
        {
            // row 1997, Office #131857: the check is named and proven to exist BEFORE anything is written; it lands on the record
            var check = LessonCheck(o.Get("--check"), where, db, board);
            body = body.TrimEnd() + "\nCHECK: " + check;
            var tag = $" [check: {check}]";
            if (says.Length + tag.Length <= 400) says += tag;
        }
        var line = BrainDb.Use(db, d =>
        {
            var s = SourceOf(d, src, where);
            var rec = new NewRecord(lane, name, kind, says, body, by, s.Git, s.Kind, s.Ref, s.Hash, SourceCommit: s.Commit);
            var live = RecordStore.LiveByName(d, lane, name);
            var id = live is null ? RecordStore.Insert(d, rec) : RecordStore.Supersede(d, live.Id, rec, by, "restated by kor record");
            var ev = RecordEvent(d, lane, id, $"{kind} {name}", session, by);
            return ($"recorded brain.Memory #{id}: {lane} {kind} {name} - {Describe(rec)}" +
                             (live is null ? "" : $" (supersedes #{live.Id})") + $"; record event #{ev}");
        });
        output.WriteLine(line);   // after the commit (review row 165)
        return 0;
    }

    /// <summary>
    /// Board row 1997, Office decision #131857 ("a lesson ships with its check"; Ian 10 Nov: "why are we filling up the DB with this if
    /// the mechanism doesnt work"). <c>--check</c> names what enforces the lesson, and kor proves it exists before writing:
    /// <c>row:N</c> (or "board row N") - an oversight.Commitment row, the row that builds the check (read as the Board login);
    /// <c>check:N</c> - a live brain.Check (brain.vw_LiveCheck); otherwise a path (absolute, or under <c>--dir</c>) to a file git
    /// tracks: the hook, guard, gate or test. Returns the citation stored on the record ("board row N", "brain.Check #N",
    /// "Repo:path"). Does NOT judge that the row or file actually enforces the lesson - a wrong but existing citation passes; a
    /// direct INSERT into brain.Memory bypasses kor record (no trigger: that is a migration).
    /// </summary>
    internal static string LessonCheck(string? check, string where, BrainDb? db, BrainDb? board)
    {
        if (string.IsNullOrWhiteSpace(check))
            throw new RecordRefusedException("a lesson ships with its check (Office decision #131857, board row 1997): add --check row:<the board " +
                                             "row that builds it> | check:<live brain.Check id> | <path of the hook, guard, gate or test that enforces it>. " +
                                             "A lesson with none is text that is read and skipped; if nothing will enforce it, record it as a finding.");
        var c = check.Trim();
        var row = Regex.Match(c, @"^(?:board\s+)?row\s*[:#]?\s*(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (row.Success)
        {
            var id = int.Parse(row.Groups[1].Value, CultureInfo.InvariantCulture);
            static object? Find(BrainDb b, int id)
            {
                using var q = b.Command("SELECT State FROM oversight.Commitment WHERE Id = @id", 10);
                q.Parameters.AddWithValue("@id", id);
                return q.ExecuteScalar();
            }
            var state = board is not null ? Find(board, id) : BrainDb.Read(KorStandardsConnection.Login.Board, b => Find(b, id));
            if (state is null or DBNull) throw new RecordRefusedException($"--check row:{id} - there is no board row {id}");
            return $"board row {id}";
        }
        var chk = Regex.Match(c, @"^(?:brain\.)?check\s*[:#]?\s*(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (chk.Success)
        {
            var id = int.Parse(chk.Groups[1].Value, CultureInfo.InvariantCulture);
            var live = BrainDb.Use(db, d =>
            {
                using var q = d.Command("SELECT COUNT(*) FROM brain.vw_LiveCheck WHERE Id = @id", 10);
                q.Parameters.AddWithValue("@id", id);
                return Convert.ToInt32(q.ExecuteScalar(), CultureInfo.InvariantCulture);
            });
            if (live == 0) throw new RecordRefusedException($"--check check:{id} - there is no live brain.Check #{id}");
            return $"brain.Check #{id}";
        }
        var full = Path.GetFullPath(Path.IsPathRooted(c) ? c : Path.Combine(where, c));
        if (!File.Exists(full))
            throw new RecordRefusedException($"--check {c} is not a file ({full}): name the hook, guard, gate or test that enforces the lesson, " +
                                             "row:<board row> that builds it, or check:<brain.Check id>");
        var dir = Path.GetDirectoryName(full)!;
        var top = Git.TopLevelChecked(dir, c, "index") ?? throw new RecordRefusedException($"--check {c} is not in a git repo: a check is code the office keeps");
        var rel = Path.GetRelativePath(top, full).Replace('\\', '/');
        var tracked = Git.Exec(top, Git.DefaultTimeout, "ls-files", "--error-unmatch", "--", rel);
        if (!tracked.Ok)
        {
            if (tracked is { Expired: false, ExitCode: 1, Stdout: "" } && tracked.Stderr?.ReplaceLineEndings("\n") ==
                $"error: pathspec '{rel}' did not match any file(s) known to git\nDid you forget to 'git add'?\n")
                throw new RecordRefusedException($"--check {c} is not tracked by git in {top}: commit the check, then cite it");
            throw Git.CouldNotCheck(top, rel, "index", tracked, Git.DefaultTimeout);
        }
        if (string.IsNullOrWhiteSpace(tracked.Stdout)) throw Git.CouldNotCheck(top, rel, "index", tracked, Git.DefaultTimeout);
        return $"{Git.Leaf(top) ?? top}:{rel}";
    }

    private sealed record Src(GitSource? Git, string? Kind, string? Ref, string? Hash, string? Commit);

    /// <summary>git:path[@rev] (verified, refused if untracked at that commit or dirty at HEAD) | run:&lt;id&gt; | query:...</summary>
    private static Src SourceOf(BrainDb db, string src, string where)
    {
        if (src.StartsWith("git:", StringComparison.Ordinal))
        {
            var (path, rev) = SplitGitSource(src[4..], TrackedIn(where));
            var g = RecordStore.At(where, path, rev);
            var raw = Git.CheckedOutput(g.RepoDir, g.Path, "HEAD", Git.DefaultTimeout, "rev-parse", "HEAD");
            var head = RecordStore.Lower(raw);
            if (head is null) throw Git.CouldNotCheck(g.RepoDir, g.Path, "HEAD", new Git.Result(0, raw, false), Git.DefaultTimeout);
            if (g.Commit == head && !string.IsNullOrWhiteSpace(Git.CheckedOutput(g.RepoDir, g.Path, g.Commit, Git.DefaultTimeout, "status", "--porcelain", "--", g.Path)))
                throw new RecordRefusedException($"{g.Path} has uncommitted changes - commit it, then cite the commit");
            return new Src(g, null, null, null, null);
        }
        if (src.StartsWith("run:", StringComparison.Ordinal))
        {
            if (!int.TryParse(src[4..].TrimStart('#'), NumberStyles.None, CultureInfo.InvariantCulture, out var ev))
                throw new RecordRefusedException("a run source is run:<brain.Event id>");
            var e = BrainStore.EventById(ev, db) ?? throw new RecordRefusedException($"run:{ev} - there is no brain.Event #{ev}");
            return new Src(null, "run", $"brain.Event #{ev} ({e.Kind} {e.Outcome})", null, e.Commit);
        }
        if (src.StartsWith("query:", StringComparison.Ordinal))
        {
            var text = src[6..].Trim();
            var (login, sql) = IssueCheck.ParseQueryRef(text.StartsWith("brain:", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("board:", StringComparison.OrdinalIgnoreCase) ? text : "brain:" + text);
            if (sql is null || sql.Contains(';')) throw new RecordRefusedException("a query source is ONE SELECT or WITH statement");
            if (text.Length > 400) throw new RecordRefusedException("a query source is at most 400 characters (it is stored as the record's SourceRef)");
            return new Src(null, "query", text, QueryHash(login, sql), null);
        }
        throw new RecordRefusedException($"source '{src}' is not git:path[@rev], run:<event id> or query:SELECT ...");
    }

    /// <summary>Runs the query in a transaction that is rolled back (10 s) and hashes its rows (SHA-256, lowercase hex).</summary>
    internal static string QueryHash(KorStandardsConnection.Login login, string sql)
    {
        using var q = BrainDb.OpenRolledBack(login);
        using var c = q.Command(sql, 10);
        using var r = c.ExecuteReader();
        var sb = new StringBuilder();
        while (r.Read())
        {
            for (var i = 0; i < r.FieldCount; i++)
                sb.Append(r.IsDBNull(i) ? "␀" : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture)).Append('\u001f');
            sb.Append('\u001e');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant();
    }

    /// <summary>
    /// Row 9725's dry run and sweep, read-only: <c>kor record-claims --since D [--days N]</c> - every record of a kor record kind
    /// written in the window, through the SAME rule kor record now applies (<see cref="Enforce.CapabilityClaimGuard"/>);
    /// <c>kor record-claims --current</c> - every current, live record of those kinds. One line per record that would be
    /// refused (id, kind, lane, source, class, phrase, sentence), then "X of Y would refuse". Writes nothing.
    /// </summary>
    private static int RecordClaims(Options o, TextWriter output, BrainDb? db)
    {
        var current = o.Get("--current") is not null;
        var since = o.Get("--since");
        if (!current && since is null) throw new ArgumentException("record-claims needs --since <date> [--days N] or --current");
        DateTimeOffset? from = since is null ? null : DateTimeOffset.Parse(since, CultureInfo.InvariantCulture);
        DateTimeOffset? until = o.Int("--days") is { } days && from is { } f0 ? f0.AddDays(days) : null;
        var rows = BrainDb.Use(db, d =>
        {
            using var c = d.Command(
                "SELECT Id, Lane, Kind, ISNULL(SourceKind, N''), Description, Body, Status, CreatedAtUtc FROM brain.Memory WHERE Kind IN " +
                "(SELECT value FROM OPENJSON(@k)) AND " +
                (current ? "Status = N'current' AND RetiredAtUtc IS NULL" : "CreatedAtUtc >= @s AND (@u IS NULL OR CreatedAtUtc < @u)") +
                " ORDER BY Id", 60);
            c.Parameters.AddWithValue("@k", JsonSerializer.Serialize(RecordKinds));
            c.Parameters.AddWithValue("@s", from is null ? DBNull.Value : from.Value);
            c.Parameters.AddWithValue("@u", until is null ? DBNull.Value : until.Value);
            var list = new List<(int Id, string Lane, string Kind, string Source, string Says, string Body)>();
            using var r = c.ExecuteReader();
            while (r.Read()) list.Add((r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5)));
            return list;
        });
        var refused = 0;
        var applies = 0;
        foreach (var r in rows)
        {
            var sk = r.Source.Length == 0 ? null : r.Source;
            if (Enforce.CapabilityClaimGuard.Applies(r.Kind, sk)) applies++;
            if (Enforce.CapabilityClaimGuard.Refusal(r.Kind, sk, r.Says + "\n" + r.Body) is not { } h) continue;
            refused++;
            output.WriteLine(SecretGuard.Mask($"#{r.Id}\t{r.Kind}\t{r.Lane}\t{sk ?? "none"}\t{h.Class}\t{h.Phrase}\t{Head(h.Sentence, 220)}"));
        }
        output.WriteLine($"record-claims: {refused} of {rows.Count} would refuse ({applies} of {rows.Count} not git/query-sourced and not a decision; " +
                         $"kinds {string.Join("|", RecordKinds)}; {(current ? "current and live" : $"written {from:O} to {(until is null ? "now" : until.Value.ToString("O"))}")})");
        return 0;
    }

    /// <summary>The 'record' event: the K4 marker (capture-check asks only about commits after it).</summary>
    private static int RecordEvent(BrainDb db, string lane, int memoryId, string what, string? session, string by) =>
        BrainStore.Insert(new BrainEvent(lane, "record", null, null, BrainStore.Clip($"brain.Memory #{memoryId} {what}", 400), "recorded",
                                         JsonSerializer.Serialize(new { memory = memoryId }), by, session), db);

    private static string Who(string? session) =>
        session is null ? RecordStore.Actor() : BrainStore.Clip($"kor ({Environment.UserName}) session {session}", 100)!;

    private static string Describe(NewRecord r) => r.Git is { } g
        ? $"{g.Repo}:{g.Path}@{g.Commit[..7]} blob {g.Blob[..7]}"
        : $"{r.SourceKind}: {r.SourceRef}" + (r.SourceHash is null ? "" : $" sha256 {r.SourceHash[..12]}");

    /// <summary>kor memory --module M [--last N]: the lane's live records, newest first, each with its source.</summary>
    private static int Memory(Options o, TextWriter output, BrainDb? db)
    {
        var lane = o.Get("--module") ?? throw new ArgumentException("memory needs --module <lane>");
        var rows = BrainDb.Use(db, d => RecordStore.Recent(d, lane, o.Int("--last") ?? 20));
        output.WriteLine($"{rows.Count} live record(s) in {lane}, newest first");
        foreach (var r in rows)
        {
            var src = r.SourceKind switch
            {
                "git" => $"source=git {r.SourceRepo}:{r.SourcePath} commit={r.SourceCommit} blob={r.SourceBlob}",
                null => "source=none (imported)",
                _ => $"source={r.SourceKind} {r.SourceRef}" + (r.SourceCommit is null ? "" : $" commit={r.SourceCommit}"),
            };
            var check = r.CheckKind is null ? "" : $" check={r.CheckKind}:{r.CheckRef}";
            output.WriteLine(SecretGuard.Mask($"#{r.Id} {r.Kind} {r.Name} [{r.Status}]{check}"));
            output.WriteLine(SecretGuard.Mask($"   {src}"));
            output.WriteLine(SecretGuard.Mask($"   {r.Description}"));   // mistake 138
        }
        return 0;
    }

    // ---- K5b: kor issue / kor check / kor resolve --------------------------------------------------------------------
    /// <summary>
    /// kor issue --module M --name N --description D --check test|gate|query|source --check-ref R [--source-path P]
    /// [--body-file F] [--restates ID] [--session S] [--dir D].
    /// </summary>
    private static int Issue(Options o, TextWriter output, BrainDb? db)
    {
        var lane = o.Get("--module") ?? throw new ArgumentException("issue needs --module <lane>");
        var name = o.Get("--name") ?? throw new ArgumentException("issue needs --name <slug>");
        var description = o.Get("--description") ?? throw new ArgumentException("issue needs --description \"...\"");
        var check = o.Get("--check") ?? throw new RecordRefusedException("an issue carries its check: --check test|gate|query|source");
        var checkRef = o.Get("--check-ref") ?? throw new RecordRefusedException("an issue carries its check: --check-ref <what proves it fixed>");
        var body = o.Get("--body-file") is { } f ? File.ReadAllText(f) : description;
        var session = o.Get("--session") ?? BrainStore.CurrentSession();
        var by = Who(session);
        var where = o.Get("--dir") ?? Environment.CurrentDirectory;
        GitSource? git = null;
        if (o.Get("--source-path") is { } p)
        {
            git = RecordStore.AtHead(where, p);
            if (!string.IsNullOrWhiteSpace(Git.CheckedOutput(git.RepoDir, git.Path, git.Commit, Git.DefaultTimeout, "status", "--porcelain", "--", git.Path)))
                throw new RecordRefusedException($"{git.Path} has uncommitted changes - commit it, then cite the commit");
        }
        var issue = new NewRecord(lane, name, "issue", description, body, by, git,
            git is null ? "session" : null, git is null ? BrainStore.Clip($"kor issue, {(session is null ? by : "session " + session)}", 400) : null,
            CheckKind: check, CheckRef: checkRef);
        var line = BrainDb.Use(db, d =>
        {
            var id = o.Int("--restates") is { } old ? RecordStore.RestateIssue(d, old, issue) : RecordStore.InsertIssue(d, issue);
            var ev = RecordEvent(d, lane, id, $"issue {name}", session, by);
            return ($"recorded issue #{id}: {lane} {name} - check {check}: {checkRef}" +
                             (o.Int("--restates") is { } r ? $" (restates #{r})" : "") + $"; record event #{ev}");
        });
        output.WriteLine(line);   // after the commit (review row 165)
        return 0;
    }

    /// <summary>
    /// kor check --module M [--issue N] [--resolved] [--kinds test,gate,query] [--timeout S] [--hook]
    /// kor check --commit-hook [--dir D] [--hook]: the issues named "#issue N" in HEAD's message.
    /// Exit (without --hook): 0 when every check run passed, 1 when any did not.
    /// </summary>
    private static int Check(Options o, TextWriter output, bool hook, BrainDb? db)
    {
        var timeout = TimeSpan.FromSeconds(o.Int("--timeout") ?? 120);
        var where = o.Get("--dir") ?? Environment.CurrentDirectory;
        List<int> ids;
        if (o.Get("--commit-hook") is not null)
        {
            ids = IssuesNamedInHead(where);
            if (ids.Count == 0) { if (!hook) output.WriteLine("kor check: HEAD names no #issue"); return 0; }
        }
        else if (o.Int("--issue") is { } one) ids = new List<int> { one };
        else
        {
            var lane = o.Get("--module") ?? throw new ArgumentException("check needs --module <lane>, --issue N or --commit-hook");
            var kinds = (o.Get("--kinds") ?? "test,gate,query").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            ids = BrainDb.Use(db, d => RecordStore.IssuesToCheck(d, lane, o.Get("--resolved") is not null, kinds).Select(i => i.Id).ToList());
            if (ids.Count == 0) { output.WriteLine($"kor check: {lane} has no issue to check"); return 0; }
        }
        var allPassed = true;
        foreach (var id in ids)
        {
            var issue = BrainDb.Use(db, d => RecordStore.Get(d, id));
            if (issue is null || issue.Kind != "issue") { output.WriteLine($"#{id}: not an issue"); allPassed = false; continue; }
            if (issue.CheckKind == "source") { output.WriteLine($"#{id} {issue.Name}: a source-checked issue - `kor resolve --issue {id}` once its file changed"); continue; }
            var r = IssueCheck.Run(issue, timeout, where);
            var session = o.Get("--session") ?? BrainStore.CurrentSession();
            var line = BrainDb.Use(db, d => IssueResolver.CheckAndRecord(d, issue, r, Who(session), session)).Line;
            output.WriteLine(line);
            if (r.Outcome != "pass") allPassed = false;
        }
        return hook || allPassed ? 0 : 1;
    }

    private static readonly Regex IssueTag = new(@"#issue\s+#?(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The issue ids named "#issue N" in a commit message (any number of them, each once).</summary>
    public static List<int> IssueIds(string? message) =>
        message is null ? new List<int>() : IssueTag.Matches(message).Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).Distinct().ToList();

    private static List<int> IssuesNamedInHead(string dir) =>
        IssueIds(Git.CheckedOutput(dir, "commit message", "HEAD", Git.DefaultTimeout, "log", "-1", "--format=%B", "HEAD"));

    /// <summary>kor resolve --issue N --because "..." [--session S] [--dir D]: a source-checked issue, by its changed file.</summary>
    private static int Resolve(Options o, TextWriter output, BrainDb? db)
    {
        var id = o.Int("--issue") ?? throw new ArgumentException("resolve needs --issue N");
        var because = o.Get("--because") ?? throw new ArgumentException("resolve needs --because \"...\"");
        var session = o.Get("--session") ?? BrainStore.CurrentSession();
        var by = Who(session);
        var line = BrainDb.Use(db, d =>
        {
            var issue = RecordStore.Get(d, id) ?? throw new RecordRefusedException($"no record #{id}");
            var res = RecordStore.ResolveBySource(d, id, by, because, o.Get("--dir"));
            var ev = RecordEvent(d, issue.Lane, res, $"resolution of #{id}", session, by);
            return ($"#{id} {issue.Name} RESOLVED by #{res} (its file changed); record event #{ev}");
        });
        output.WriteLine(line);   // after the commit (review row 165): never a line for a write that did not land
        return 0;
    }

    /// <summary>post-commit: the issues named "#issue N" in the commit are checked now (capped), never failing the commit.</summary>
    internal static string? CommitHookCheck(string dir, BrainDb? db, TimeSpan cap)
    {
        if (IssuesNamedInHead(dir).Count == 0) return null;
        var output = new StringWriter();
        var o = Options.Parse(new[] { "check", "--commit-hook", "--dir", dir, "--timeout", ((int)cap.TotalSeconds).ToString(CultureInfo.InvariantCulture) });
        var run = Task.Run(() => Check(o, output, hook: true, db));
        return run.Wait(db is not null ? Timeout.InfiniteTimeSpan : cap + TimeSpan.FromSeconds(10))
            ? output.ToString().TrimEnd()
            : $"kor check --commit-hook: over {Secs(cap)} s - not waited for";
    }
}
