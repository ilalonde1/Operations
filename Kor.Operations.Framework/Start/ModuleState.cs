using System.Data;
using System.Data.Common;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Records;
using Microsoft.Data.SqlClient;

namespace Kor.Operations.Framework.Start;

/// <summary>A live record as the start reads it (brain.vw_ModuleState / vw_OpenIssues). Body is read only for the
/// records rendered whole: <c>_five-questions</c> and a lane's <c>_index</c>.</summary>
public sealed record StartRecord(int Id, string Lane, string Name, string Kind, string Description, string? Body, string Status,
                                 string? SourceKind, string? SourceRepo, string? SourceCommit, string? SourcePath, string? SourceRef,
                                 string? CheckKind, string? CheckRef, int? RegressionOf)
{
    /// <summary>When the decision/record was recorded in the database; null when the read did not supply it.</summary>
    public DateTimeOffset? CreatedAtUtc { get; init; }

    /// <summary>Membership in brain.vw_LiveCheck by MemoryId; null when not asked or the read failed.</summary>
    public bool? HasLiveCheck { get; init; }

    /// <summary>
    /// A Claude Code memory file moved into the DB, known by WHAT IT CITES, never by a field beside it (3 Nov: the
    /// rule was "SourceKind is null", so 121 Framework rows imported after 168 - written 'session' - were in no section):
    /// SourceKind 'file' with SourceRef a .md directly in a <c>.claude\projects\&lt;project&gt;\memory</c> folder (what
    /// kor_brain_import.py writes from 3 Nov, with the file's SHA-256 - K5 marks it stale when the file changes), or no
    /// source at all (imported before 168). On the MEMORY part, never among the record part's sourced records.
    /// Not covered: a 'session' row the importer wrote between 168 and the fix (re-import the lane - it supersedes them).
    /// </summary>
    public bool FromFileMemory => SourceKind is null || (SourceKind == "file" && IsMemoryFile(SourceRef));

    /// <summary>A path to a .md directly in a <c>.claude\projects\&lt;project&gt;\memory</c> folder (either separator, any case).</summary>
    public static bool IsMemoryFile(string? path) => path is not null && MemoryFile.IsMatch(path);

    private static readonly System.Text.RegularExpressions.Regex MemoryFile = new(
        @"[\\/]\.claude[\\/]projects[\\/][^\\/]+[\\/]memory[\\/][^\\/]+\.md$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>"Repo:path@commit7" for a git source, "kind: ref" otherwise.</summary>
    public string Where => SourceKind == "git"
        ? $"{SourceRepo}:{SourcePath}@{(SourceCommit is { Length: >= 7 } c ? c[..7] : SourceCommit)}"
        : SourceKind is null ? "imported, no source" : $"{SourceKind}: {SourceRef}";
}

/// <summary>A brain.LaneState row offered as a resume. <see cref="Session"/> is the column, or - for a compaction written
/// before 171 filled it - the id in "compaction &lt;id&gt;". <see cref="DidWork"/>: that session has a commit, record or push
/// event in this module, or the row is a <c>state</c> write (the lead's state writes count as work).</summary>
public sealed record ResumeRow(int Id, string ResumeBlock, string WrittenBy, DateTimeOffset WrittenAtUtc, string? Session,
                               bool IsCompaction, bool SessionDidWork)
{
    public bool Eligible => !IsCompaction || SessionDidWork;
}

/// <summary>THE resume and why, plus the other recent ones (listed one line each, never shown as the resume).</summary>
public sealed record ResumeChoice(ResumeRow? Chosen, string Why, IReadOnlyList<ResumeRow> Others);

/// <summary>Side-part reads, including RESUME's shared choice and last session-end. No freshness writes or query checks.
/// Independent parts can read different snapshots; a concurrent LaneState insert can still change the chosen row.</summary>
public sealed record StartSide(string Module, DateTimeOffset ReadAt, IReadOnlyList<StartRecord> Records, HandoverState? Handover)
{
    public IReadOnlyList<StartRecord> Office { get; init; } = Array.Empty<StartRecord>();
    public ResumeChoice Resume { get; init; } = new(null, "not read", Array.Empty<ResumeRow>());
    public StoredEvent? LastSessionEnd { get; init; }
}

/// <summary>Everything the record part renders, read in one korbrain_app unit of work.</summary>
public sealed record ModuleState(string Module, DateTimeOffset ReadAt, FreshnessReport Fresh, IReadOnlyList<StartRecord> Records,
                                 IReadOnlyList<StartRecord> OpenIssues, IReadOnlyList<StartRecord> Office, ResumeChoice Resume,
                                 StoredEvent? LastSessionEnd, IReadOnlyList<StoredEvent> Events, IReadOnlyList<string> CheckLines)
{
    public const string FiveQuestionsName = "_five-questions";
    public const string IndexName = "_index";
    public const string OfficeLane = "Office";

    /// <summary>The handover's STATE NOW section at HEAD (null: not read - a test's hand-built state).</summary>
    public HandoverState? Handover { get; init; }

    /// <summary>Query checks run in the read phase and not yet recorded: <see cref="Record"/> writes them.</summary>
    public IReadOnlyList<(StoredRecord Issue, CheckResult Result)> PendingChecks { get; init; } = Array.Empty<(StoredRecord, CheckResult)>();

    /// <summary>Row 1793: one line per live brain.Job of the module, then of Office (JobStore.Line), read in the batch.</summary>
    public IReadOnlyList<string> JobLines { get; init; } = Array.Empty<string>();

    /// <summary>The module's open loops (all modules' for Framework), as <see cref="Loop.LoopMachine"/> reads their steps.</summary>
    public IReadOnlyList<Loop.LoopState> Loops { get; init; } = Array.Empty<Loop.LoopState>();

    /// <summary>Why the loops could not be read; the rest of the page stands without them.</summary>
    public string? LoopsUnread { get; init; }

    /// <summary>Resolutions <see cref="Record"/> wrote at this start (after the read: not among <see cref="Records"/>).</summary>
    public int ResolvedAtStart { get; init; }

    /// <summary>The session-start hook's view: which session is starting, and how (startup|resume|clear|compact|fork),
    /// and its transcript (the hook input's transcript_path).</summary>
    public sealed record Start(string? SessionId, string? Source, string? TranscriptPath = null);

    /// <summary>A compaction summary as the session's own transcript holds it.</summary>
    public sealed record TranscriptSummary(string Text, DateTimeOffset At, string Path);

    /// <summary>
    /// The NEWEST compaction summary in a Claude Code transcript (a JSONL line with "isCompactSummary": true, its
    /// message.content a string or text blocks), or null. Found live 3 Nov 02:45 on Claude Code 2.1.317: the compacted
    /// session's own SessionStart (source compact) runs BEFORE its PostCompact hook stores the summary as a LaneState
    /// (record part done 09:44:59.58, capture-compact done 09:45:00.32), but the transcript already holds the summary
    /// (written 09:44:58.35). The file is being written by Claude Code: it is opened for shared read.
    /// </summary>
    public static TranscriptSummary? NewestCompactSummary(string? transcriptPath)
    {
        if (string.IsNullOrWhiteSpace(transcriptPath) || !File.Exists(transcriptPath)) return null;
        var candidates = new List<string>();
        try
        {
            using var fs = new FileStream(transcriptPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs);
            for (var line = sr.ReadLine(); line is not null; line = sr.ReadLine())
                if (line.Contains("\"isCompactSummary\"", StringComparison.Ordinal)) candidates.Add(line);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        // newest first; a candidate is skipped unless it is a top-level "isCompactSummary": true entry with non-blank text
        // that parses (a false or nested flag, blank content, a torn line - review row 206)
        for (var i = candidates.Count - 1; i >= 0; i--)
            if (ParseCompactSummary(candidates[i], transcriptPath) is { } s) return s;
        return null;
    }

    private static TranscriptSummary? ParseCompactSummary(string last, string transcriptPath)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(last);
            var root = doc.RootElement;
            if (!root.TryGetProperty("isCompactSummary", out var flag) || flag.ValueKind != System.Text.Json.JsonValueKind.True) return null;
            if (!root.TryGetProperty("message", out var msg) || !msg.TryGetProperty("content", out var content)) return null;
            var text = content.ValueKind == System.Text.Json.JsonValueKind.String ? content.GetString()
                : content.ValueKind == System.Text.Json.JsonValueKind.Array
                    ? string.Join("\n", content.EnumerateArray()
                        .Where(b => b.ValueKind == System.Text.Json.JsonValueKind.Object && b.TryGetProperty("text", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.String)
                        .Select(b => b.GetProperty("text").GetString()))
                    : null;
            if (string.IsNullOrWhiteSpace(text)) return null;
            var at = root.TryGetProperty("timestamp", out var ts) && ts.ValueKind == System.Text.Json.JsonValueKind.String
                     && DateTimeOffset.TryParse(ts.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                                                System.Globalization.DateTimeStyles.AssumeUniversal, out var t0) ? t0 : File.GetLastWriteTimeUtc(transcriptPath);
            return new TranscriptSummary(Capture.Redact.Text(text)!, at, transcriptPath);
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>
    /// K6 - known at start, on ONE unit of work (a test's rolled-back one): <see cref="Read"/> then <see cref="Record"/>.
    /// The installed kor.exe runs the two on separate units of work (Program.Start): the read in a SNAPSHOT transaction that
    /// writes nothing, so a start never waits on, nor deadlocks with, another session's open transaction (migration 174).
    /// </summary>
    public static ModuleState Load(BrainDb db, string module, Start start, string? fromDir = null, TimeSpan? freshnessCap = null,
                                   TimeSpan? checkCap = null, Freshness.HeadReader? reader = null) =>
        Record(db, Read(db, module, start, fromDir, freshnessCap, checkCap, reader), start.SessionId);

    /// <summary>
    /// The READ phase - it writes nothing. The module's open query-kind issues are run (K5b, at most
    /// <paramref name="checkCap"/> in all, each in its own rolled-back connection) and kept as <see cref="PendingChecks"/>;
    /// K5 freshness is computed (one read, git) but not written; then ONE batch of reads: live records, open issues
    /// (vw_OpenIssues), the Office lane, the resume candidates, the last session-end and the last 10 events; then the
    /// handover's STATE NOW at HEAD (git, no DB). A record's Status is the freshness verdict where one was reached (the
    /// read may precede the write that records it).
    /// </summary>
    public static ModuleState Read(BrainDb db, string module, Start start, string? fromDir = null, TimeSpan? freshnessCap = null,
                                   TimeSpan? checkCap = null, Freshness.HeadReader? reader = null)
    {
        StartTrace.Mark($"connected ({db.Isolation})");
        var (checkLines, pending) = RunQueryChecks(db, module, fromDir, checkCap ?? TimeSpan.FromSeconds(2));
        StartTrace.Mark("query checks");
        var fresh = Freshness.CheckModule(db, module, fromDir, reader, freshnessCap, write: false);
        StartTrace.Mark("freshness");
        using var c = db.Command(Batch, 30);
        c.Parameters.Add("@m", SqlDbType.NVarChar, 60).Value = module;
        c.Parameters.Add("@office", SqlDbType.NVarChar, 60).Value = OfficeLane;
        c.Parameters.Add("@me", SqlDbType.NVarChar, 64).Value = (object?)start.SessionId ?? DBNull.Value;
        using var r = c.ExecuteReader();
        var records = ReadRecords(r, issues: false);
        r.NextResult();
        var open = ReadRecords(r, issues: true);
        r.NextResult();
        var office = ReadRecords(r, issues: false);
        r.NextResult();
        var resume = ReadResume(r, start);
        r.NextResult();
        var end = ReadEvents(r).FirstOrDefault();
        r.NextResult();
        var events = ReadEvents(r);
        r.NextResult();
        var jobs = new List<string>();
        while (r.Read())
            jobs.Add(Jobs.JobStore.Line(r.GetInt32(0), r.GetString(1), r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetInt32(4), r.GetString(5), r.GetString(6)));
        r.NextResult();
        IReadOnlyList<Loop.LoopState> loops = Array.Empty<Loop.LoopState>();
        string? loopsUnread = null;
        try { loops = Loop.SqlLoopStore.Group(r); }
        catch (InvalidOperationException e) { loopsUnread = e.Message; }
        StartTrace.Mark("batch read");
        var verdicts = fresh.Rows.Where(x => x.Verdict != Verdict.Unverifiable)
                            .ToDictionary(x => x.Id, x => x.Verdict == Verdict.Current ? "current" : "stale");
        StartRecord AsChecked(StartRecord x) =>
            verdicts.TryGetValue(x.Id, out var v) && x.Status is "current" or "stale" && x.Status != v ? x with { Status = v } : x;
        var five = records.FirstOrDefault(x => x.Name == FiveQuestionsName);
        var handover = HandoverState.Read(five, module, fromDir);
        StartTrace.Mark("handover read");
        return new ModuleState(module, DateTimeOffset.Now, fresh, records.Select(AsChecked).ToList(), open, office,
                               resume, end, events, checkLines)
        {
            Handover = handover,
            PendingChecks = pending,
            JobLines = jobs,
            Loops = loops,
            LoopsUnread = loopsUnread,
        };
    }

    /// <summary>
    /// The WRITE phase: freshness verdicts (one idempotent UPDATE) and each pending query check (its event, and a pass
    /// resolves / a fail of a resolved issue opens its regression). An issue resolved here leaves the open list. The
    /// caller commits (kor.exe, through the start gate) or never does (a test).
    /// </summary>
    public static ModuleState Record(BrainDb db, ModuleState read, string? session)
    {
        Freshness.Write(db, read.Fresh.Rows);
        StartTrace.Mark("freshness written");
        if (read.PendingChecks.Count == 0) return read with { Fresh = read.Fresh with { Written = true } };
        var actor = BrainStore.Clip(RecordStore.Actor() + " (kor start)", 100)!;
        var lines = read.CheckLines.ToList();
        var resolved = new HashSet<int>();
        foreach (var (issue, result) in read.PendingChecks)
        {
            var o = IssueResolver.CheckAndRecord(db, issue, result, actor, session);
            if (o.ResolutionId is not null) resolved.Add(issue.Id);
            lines.Add(o.Line);
        }
        StartTrace.Mark("query checks recorded");
        return read with
        {
            Fresh = read.Fresh with { Written = true },
            CheckLines = lines,
            OpenIssues = read.OpenIssues.Where(i => !resolved.Contains(i.Id)).ToList(),
            ResolvedAtStart = resolved.Count,
            PendingChecks = Array.Empty<(StoredRecord, CheckResult)>(),
        };
    }

    /// <summary>
    /// The read phase stands alone when the write phase could not run (a lock timeout or a deadlock against another
    /// session's open transaction): nothing was recorded, and the page says so - the view itself is the snapshot's.
    /// </summary>
    public static ModuleState NotRecorded(ModuleState read, string why) => read with
    {
        CheckLines = read.CheckLines
            .Concat(read.PendingChecks.Select(p => $"#{p.Issue.Id} {p.Issue.Name}: {p.Result.Outcome} - NOT recorded ({why})"))
            .Append($"freshness verdicts NOT recorded ({why}) - kor fresh --module \"{read.Module}\" records them")
            .ToList(),
        PendingChecks = Array.Empty<(StoredRecord, CheckResult)>(),
    };

    /// <summary>
    /// On a compact start, an own compaction row younger than this is THIS compaction's summary, already stored. Measured
    /// against this PC's clock (DateTimeOffset.Now) while WrittenAtUtc is KOR-APP01's SYSDATETIMEOFFSET: a clock difference
    /// between the two shifts the window by that much (review row 207).
    /// </summary>
    public static readonly TimeSpan JustCompacted = TimeSpan.FromMinutes(2);

    /// <summary>
    /// WHICH RESUME (spec K6, found live 2 Nov 23:14): chosen by SESSION, never newest-in-lane. Rows newest first.
    /// <list type="bullet">
    /// <item>source compact (SessionStart:compact runs BEFORE PostCompact stores the summary - live 3 Nov 03:02):
    /// (1) the summary in this session's transcript, when it is there and newer than any stored own row; (2) else this
    /// session's own compaction row if PostCompact already stored it (as new as the transcript's, or younger than
    /// <see cref="JustCompacted"/>); (3) else NO row - the summary just made is already at the top of the session's
    /// context. Never another session's row, never this session's own OLDER row.</item>
    /// <item>source resume: the newest row written by THIS session (its compaction summary or a state it wrote), else as startup.</item>
    /// <item>startup, clear, fork: the newest row from a session that did work in this module.</item>
    /// </list>
    /// </summary>
    public static ResumeChoice ChooseResume(IReadOnlyList<ResumeRow> rows, Start start, TranscriptSummary? transcript = null)
    {
        // a TEST state (kor state --test) is never the resume nor listed as one (row 2059; the SQL leaves it out too)
        var ordered = rows.Where(x => !BrainStore.IsTestState(x.WrittenBy)).GroupBy(x => x.Id).Select(g => g.First())
                          .OrderByDescending(x => x.WrittenAtUtc).ThenByDescending(x => x.Id).ToList();
        ResumeRow? chosen = null;
        string why;
        var own = start.SessionId is { Length: > 0 } me ? ordered.FirstOrDefault(x => x.Session == me) : null;
        // source compact: this session's NEWEST compaction summary is in its own transcript before PostCompact stores it
        // (see NewestCompactSummary) - it is the resume unless a stored row of its own is at least as new. Id 0 = not stored.
        if (start.Source == "compact" && transcript is not null && (own is null || own.WrittenAtUtc < transcript.At))
        {
            chosen = new ResumeRow(0, transcript.Text, "this session's compaction (read from its transcript)", transcript.At,
                                   start.SessionId, IsCompaction: true, SessionDidWork: true);
            why = "this session's own compaction summary (source compact), read from its transcript - its PostCompact hook " +
                  "stores it as a LaneState just after this start";
        }
        else if (start.Source == "compact" && own is { IsCompaction: true }
                 && (transcript is not null ? own.WrittenAtUtc >= transcript.At : DateTimeOffset.Now - own.WrittenAtUtc < JustCompacted))
        {
            // PostCompact already stored THIS compaction's summary (as new as its transcript's, or written moments ago)
            chosen = own;
            why = "this session's own compaction summary, just stored (source compact)";
        }
        else if (start.Source == "compact")
        {
            // Live 3 Nov 03:02 (Claude Code 2.1.317, session 0d73f0e7): SessionStart:compact runs BEFORE PostCompact stores
            // the summary, and the transcript did not yet hold it when this hook read it. The summary just made IS in this
            // session's context (Claude Code puts it there), so THE resume is that one: never another session's row, and
            // never this session's own OLDER row (written before this compaction). The lane's rows are listed below.
            chosen = null;
            why = "this session was just compacted - its own resume is the compaction summary already at the top of your context " +
                  "(its PostCompact hook stores it as a LaneState just after this start). No other session's resume is yours; " +
                  "the lane's recent ones are listed below";
        }
        else if (start.Source == "resume" && own is not null)
        {
            chosen = own;
            why = $"this session's own ({(own.IsCompaction ? "its compaction summary" : "a state it wrote")}; source {start.Source})";
        }
        else
        {
            // every compact start was decided above: only resume, startup, clear and fork reach here
            chosen = ordered.FirstOrDefault(x => x.Eligible);
            var because = start.Source == "resume"
                ? $"source {start.Source}, but this session wrote none - so"
                : $"source {start.Source ?? "not given"}:";
            why = chosen is null ? "none - no resume from a session that did work in this module"
                : $"{because} the newest from a session that did work in this module ({(chosen.IsCompaction ? "a compaction of a session with commit/record/push events here" : "a state write")})";
        }
        var others = ordered.Where(x => chosen is null || x.Id != chosen.Id).Take(5).ToList();
        return new ResumeChoice(chosen, why, others);
    }

    private const string RecordColumns =
        "Id, Module, Name, Kind, Description, CASE WHEN Name IN (N'_five-questions', N'_index') THEN Body END AS Body, Status, " +
        "SourceKind, SourceRepo, SourceCommit, SourcePath, SourceRef, CheckKind, CheckRef, RegressionOf, CreatedAtUtc";

    private const string EventColumns = "Id, AtUtc, Module, Kind, Repo, [Commit], Ref, Outcome, Detail, Actor, Session, IssueId";

    /// <summary>
    /// The READ of a side part (STATE NOW, LEGACY MEMORY - board row 1198): the lane's live non-issue records (bodies of
    /// <c>_five-questions</c> and <c>_index</c>) and, when <paramref name="handover"/>, the handover's STATE NOW at HEAD
    /// (git). It writes nothing and runs no check: freshness and query checks are the record part's.
    /// When start is supplied (RESUME), run the same candidate/end batch and transcript-aware chooser as Read.
    /// Does not coordinate snapshots between hooks; a new row between their reads can still produce different choices.
    /// </summary>
    public static StartSide ReadSide(BrainDb db, string module, string? fromDir, bool handover, bool readChecks = false, Start? start = null)
    {
        using var c = db.Command(
            $"SELECT {RecordColumns} FROM brain.vw_ModuleState WHERE Module = @m AND Kind <> N'issue' ORDER BY Kind, Name; " +
            $"SELECT {RecordColumns} FROM brain.vw_ModuleState WHERE Module = @office AND @m <> @office AND Kind <> N'issue' ORDER BY Kind, Name;" +
            (readChecks ? OfficeChecksSql : "") + (start is null ? "" : ResumeBatch), 30);
        c.Parameters.Add("@m", SqlDbType.NVarChar, 60).Value = module;
        c.Parameters.Add("@office", SqlDbType.NVarChar, 60).Value = OfficeLane;
        if (start is not null) c.Parameters.Add("@me", SqlDbType.NVarChar, 64).Value = (object?)start.SessionId ?? DBNull.Value;
        List<StartRecord> records, office;
        var resume = new ResumeChoice(null, "not read", Array.Empty<ResumeRow>());
        StoredEvent? end = null;
        using (var r = c.ExecuteReader())
        {
            records = ReadRecords(r, issues: false);
            r.NextResult();
            office = ReadRecords(r, issues: false);
            if (readChecks) office = ReadOfficeChecks(office, () =>
            {
                if (!r.NextResult()) return null;
                var ids = new List<int>();
                while (r.Read())
                {
                    if (r.IsDBNull(0)) return null;
                    ids.Add(r.GetInt32(0));
                }
                return ids;
            });
            if (start is not null)
            {
                r.NextResult();
                resume = ReadResume(r, start);
                r.NextResult();
                end = ReadEvents(r).FirstOrDefault();
            }
        }
        var h = handover ? HandoverState.Read(records.FirstOrDefault(x => x.Name == FiveQuestionsName), module, fromDir) : null;
        return new StartSide(module, DateTimeOffset.Now, records, h) { Office = office, Resume = resume, LastSessionEnd = end };
    }

    // Both record and resume side reads consume the same result shape and use the same session/source/transcript path.
    private static ResumeChoice ReadResume(DbDataReader r, Start start)
    {
        var rows = new List<ResumeRow>();
        while (r.Read())
            rows.Add(new ResumeRow(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetFieldValue<DateTimeOffset>(3),
                r.IsDBNull(4) ? null : r.GetString(4), r.GetInt32(5) == 1, r.GetInt32(6) == 1));
        var transcript = start.Source == "compact" ? NewestCompactSummary(start.TranscriptPath) : null;
        if (start.Source == "compact") StartTrace.Mark("transcript read");
        return ChooseResume(rows, start, transcript);
    }

    // One extra result set on the same connection, only for the opt-in index. The inner SELECT compiles at a
    // lower scope so even a missing view/denied login is caught without losing the preceding record sets.
    // NULL is NOT READ; an empty successful set means no checks. MemoryLane is the record's lane, not the
    // check's Module (which says where it applies). Liveness belongs entirely to the view.
    private const string OfficeChecksSql =
        " BEGIN TRY EXEC sys.sp_executesql N'SELECT DISTINCT MemoryId FROM brain.vw_LiveCheck WHERE MemoryLane = @office;', " +
        "N'@office nvarchar(60)', @office = @office; END TRY " +
        "BEGIN CATCH SELECT CAST(NULL AS int) AS MemoryId; END CATCH;";

    /// <summary>Consume the whole read before setting any flag: a failed/partial read is unknown for every row.</summary>
    internal static List<StartRecord> ReadOfficeChecks(IReadOnlyList<StartRecord> office, Func<IEnumerable<int>?> read)
    {
        HashSet<int>? ids;
        try { ids = read()?.ToHashSet(); }
        catch (Exception) { ids = null; } // the records remain usable even when the optional check read fails
        return office.Select(row => row with { HasLiveCheck = ids is null ? null : ids.Contains(row.Id) }).ToList();
    }

    /// <summary>The resume candidates: the 12 newest of the lane, and this session's newest, each with its session and whether
    /// that session did work here (a commit, record or push event under it in this module). @m, @me. A TEST state (WrittenBy
    /// ending <see cref="BrainStore.TestStateWrittenBy"/>) is never a candidate, nor listed among the others (row 2059).</summary>
    private const string ResumeSql =
        "WITH c AS (SELECT a.Id FROM (SELECT TOP (12) Id FROM brain.LaneState WHERE Lane = @m AND WrittenBy NOT LIKE N'%" + BrainStore.TestStateWrittenBy + "' " +
        "                 ORDER BY WrittenAtUtc DESC, Id DESC) a " +
        "           UNION SELECT b.Id FROM (SELECT TOP (1) Id FROM brain.LaneState WHERE Lane = @m AND @me IS NOT NULL " +
        "                 AND WrittenBy NOT LIKE N'%" + BrainStore.TestStateWrittenBy + "' " +
        "                 AND (Session = @me OR WrittenBy = N'compaction ' + @me) ORDER BY WrittenAtUtc DESC, Id DESC) b) " +
        "SELECT s.Id, s.ResumeBlock, s.WrittenBy, s.WrittenAtUtc, x.Sess, x.IsCompaction, " +
        "       CASE WHEN x.Sess IS NOT NULL AND EXISTS (SELECT 1 FROM brain.Event e WHERE e.Session = x.Sess AND e.Module = @m " +
        "            AND e.Kind IN (N'commit', N'record', N'push')) THEN 1 ELSE 0 END AS DidWork " +
        "FROM brain.LaneState s JOIN c ON c.Id = s.Id " +
        "CROSS APPLY (SELECT CASE WHEN s.WrittenBy LIKE N'compaction %' THEN 1 ELSE 0 END AS IsCompaction, " +
        "             COALESCE(s.Session, CASE WHEN s.WrittenBy LIKE N'compaction %' THEN LTRIM(RTRIM(SUBSTRING(s.WrittenBy, 12, 64))) END) AS Sess) x " +
        "ORDER BY s.WrittenAtUtc DESC, s.Id DESC; ";

    // ONE shared pair of SELECTs for the record and RESUME side part, including the session's own candidate.
    private const string ResumeBatch = ResumeSql +
        $"SELECT TOP (1) {EventColumns} FROM brain.Event WHERE Module = @m AND Kind = N'session-end' ORDER BY Id DESC; ";

    /// <summary>One round trip, eight result sets (see <see cref="Load"/>).</summary>
    internal const string Batch =
        // 1. live records of the lane (not issues: those come from vw_OpenIssues), as kor_brain lists them: Kind, Name
        $"SELECT {RecordColumns} FROM brain.vw_ModuleState WHERE Module = @m AND Kind <> N'issue' ORDER BY Kind, Name; " +
        // 2. open issues
        "SELECT Id, Module, Name, N'issue' AS Kind, Description, CAST(NULL AS nvarchar(max)) AS Body, Status, SourceKind, SourceRepo, " +
        "SourceCommit, SourcePath, SourceRef, CheckKind, CheckRef, RegressionOf FROM brain.vw_OpenIssues WHERE Module = @m ORDER BY Id; " +
        // 3. the Office lane (every KOR lead gets it; never onto itself)
        $"SELECT {RecordColumns} FROM brain.vw_ModuleState WHERE Module = @office AND @m <> @office AND Kind <> N'issue' ORDER BY Kind, Name; " +
        // 4/5. resume candidates and last session-end (also read by the RESUME side part)
        ResumeBatch +
        // 6. the last 10 events of the module
        $"SELECT TOP (10) {EventColumns} FROM brain.Event WHERE Module = @m ORDER BY Id DESC; " +
        // 7. row 1793: the live repeatable jobs of the module and of Office (brain.Job, migration 196) - in this batch, so
        // the start page gains no process and no round trip (StartLiveTests' budget)
        "SELECT Id, Module, Name, Command, OwedRow, InputKind, Owner FROM brain.Job WHERE RetiredAtUtc IS NULL " +
        "AND Module IN (@m, @office) ORDER BY CASE WHEN Module = @m THEN 0 ELSE 1 END, Name; " +
        // 8. the open loops, whole (row 9103): in this batch for the same reason
        Loop.SqlLoopStore.OpenSql;

    private static List<StartRecord> ReadRecords(SqlDataReader r, bool issues)
    {
        var list = new List<StartRecord>();
        while (r.Read())
            list.Add(new StartRecord(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), S(r, 5), r.GetString(6),
                                     S(r, 7), S(r, 8), S(r, 9)?.Trim(), S(r, 10), S(r, 11), S(r, 12), S(r, 13),
                                     r.IsDBNull(14) ? null : r.GetInt32(14))
            {
                // vw_OpenIssues has its own 15-column projection; only the record sets carry the added timestamp.
                CreatedAtUtc = issues || r.IsDBNull(15) ? null : r.GetDateTimeOffset(15),
            });
        return list;
    }

    private static List<StoredEvent> ReadEvents(SqlDataReader r)
    {
        var list = new List<StoredEvent>();
        while (r.Read())
            list.Add(new StoredEvent(r.GetInt32(0), r.GetDateTimeOffset(1), r.GetString(2), r.GetString(3), S(r, 4), S(r, 5)?.Trim(),
                                     S(r, 6), S(r, 7), S(r, 8), r.GetString(9), S(r, 10), r.IsDBNull(11) ? null : r.GetInt32(11)));
        return list;
    }

    private static string? S(SqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    /// <summary>
    /// K5b at start: the module's OPEN query-kind issues, each run (its own rolled-back connection, before anything is
    /// written, so none can wait on our locks). The results are recorded by <see cref="Record"/>. Past the cap the rest
    /// are named, not run.
    /// </summary>
    private static (List<string> Lines, List<(StoredRecord Issue, CheckResult Result)> Pending) RunQueryChecks(
        BrainDb db, string module, string? fromDir, TimeSpan cap)
    {
        var issues = RecordStore.IssuesToCheck(db, module, resolved: false, new[] { "query" });
        var lines = new List<string>();
        var results = new List<(StoredRecord Issue, CheckResult Result)>();
        if (issues.Count == 0) return (lines, results);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var heads = new IssueCheck.HeadCache();   // row 9605: the lane's folder and HEAD read once for all its query issues
        foreach (var i in issues)
        {
            var left = cap - clock.Elapsed;
            if (left <= TimeSpan.Zero) { lines.Add($"#{i.Id} {i.Name}: not checked - the {Freshness.Secs(cap)} s start cap was spent"); continue; }
            results.Add((i, IssueCheck.Run(i, left < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : left, fromDir, heads: heads)));
        }
        return (lines, results);
    }
}
