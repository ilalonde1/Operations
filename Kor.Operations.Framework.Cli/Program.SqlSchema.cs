using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.PlanReview;
using Kor.Operations.Framework.Stall;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): Operations tools/claude_sql_schema_guard.py ported (<see cref="SqlSchemaGuard"/>), narrowed to
/// SQL that actually runs.
///   kor enforce --hook        Bash | PowerShell: the refusal (Guard 'sql_schema'); --only sql-schema runs it alone, and
///                             --only bash,sql-schema runs it with the bash guard (the personal folders' line)
///   kor sql-schema emit &lt;refusals.json&gt; --out DIR [--projects-dir D]   per oversight.GuardRefusal row (FOR JSON: Id, Session,
///                             Judgement, Matched, At) the refused call found in its session's transcripts (the one whose result
///                             carries the refusal), as one hook payload line (no hook_event_name, so nothing logs) whose
///                             transcripts are copies cut at the call's time under DIR/&lt;Id&gt;
///   kor sql-schema decide &lt;hooks.jsonl&gt;     one line per payload: id | judgement | allow/deny | the reason's head
///   kor sql-schema widen [--days N] [--projects-dir D]   every ALLOWED sqlcmd / Invoke-Sqlcmd / oq.py / Invoke-KorSqlScript
///                             run of an input FILE in the last N days (default 7) of transcripts, judged on its own history and
///                             the file as the transcript last wrote it (else the disk): the ones the port would now refuse
///   kor sql-schema selects --since yyyy-MM-dd [--folders Framework,Operations,StandardDetails] [--projects-dir D]   row 10355's
///                             replay: every answered run whose SQL holds a column-naming SELECT, the would-refuse lines, X of Y,
///                             and the median / worst time per call (the hook's transcript read included). Does not apply the
///                             hook's 8 MB transcript cut (a refusal there may have been an allow), so an upper bound on refusals
/// A refusal is logged as the Python's guard_log did: only for a payload carrying hook_event_name, never under --no-log, Guard
/// 'sql_schema', Rule = the reason's first line, Repo = the cwd's repo folder, nothing for a personal repo.
/// </summary>
public static partial class Program
{
    /// <summary>The sql_schema refusal on one Bash / PowerShell call: true when it answered (deny). A fault in deciding is
    /// logged and allows.</summary>
    private static bool SqlSchemaRefusal(Options o, string tool, string input, string? cwd, string? session, string? transcript, string? agent,
        string? hookEvent, TextWriter output, bool hook, BrainDb? board, Action<Exception> log)
    {
        if (tool is not ("Bash" or "PowerShell")) return false;
        SqlSchemaGuard.Refusal? r;
        try { r = SqlSchemaGuard.Decide(new SqlSchemaGuard.Call(input, tool, cwd, transcript, session, agent)); }
        catch (Exception e) when (e is not OutOfMemoryException) { log(e); return false; }
        if (r is null) return false;
        if (o.Get("--no-log") is null && !string.IsNullOrEmpty(hookEvent))
            LogCwdGuardRefusal(SqlSchemaGuard.GuardName, r.Rule, input, session, cwd, board, log);
        output.WriteLine(hook
            ? JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "deny", permissionDecisionReason = r.Reason } })
            : "deny: " + r.Reason);
        return true;
    }

    private static int SqlSchemaVerb(Options o, TextWriter output, TextWriter error) => o.Positional.ElementAtOrDefault(1) switch
    {
        "emit" => SqlSchemaEmit(o.Positional.ElementAtOrDefault(2) ?? throw new ArgumentException("sql-schema emit needs <refusals.json>"),
                                o.Get("--out") ?? throw new ArgumentException("sql-schema emit needs --out DIR"), o.Get("--projects-dir"), output, error),
        "decide" => SqlSchemaDecide(o.Positional.ElementAtOrDefault(2) ?? throw new ArgumentException("sql-schema decide needs <hooks.jsonl>"), output),
        "widen" => SqlSchemaWiden(o.Int("--days") ?? 7, o.Get("--projects-dir"), output),
        "selects" => SqlSchemaSelects(o.Get("--since") ?? throw new ArgumentException("sql-schema selects needs --since yyyy-MM-dd"),
                                      o.Get("--folders") ?? "Framework,Operations,StandardDetails", o.Get("--projects-dir"), output),
        _ => throw new ArgumentException("sql-schema takes emit <refusals.json> --out DIR [--projects-dir D], decide <hooks.jsonl>, widen [--days N] [--projects-dir D], or selects --since yyyy-MM-dd [--folders A,B] [--projects-dir D]"),
    };

    /// <summary>
    /// Row 10355's friction replay: every ANSWERED sqlcmd / Invoke-Sqlcmd / oq.py / Invoke-KorSqlScript call since --since (UTC)
    /// in the transcripts of the project folders C--VIsual-Studio-Projects-&lt;folder&gt;[-*] whose SQL holds a column-naming SELECT
    /// of a schema-qualified table (<see cref="SqlSchemaGuard.Reads"/>), judged on its own earlier history (the parent's for a
    /// helper) and the files as the transcript wrote them. One REFUSE line per would-refuse (with 'Invalid column name' when the
    /// call's own output carried SQL's Msg 207), then X of Y and the per-call time: the judgement plus a read of the transcript
    /// file(s) as the hook does (the file as it is NOW, so an upper bound on what the hook read then). Reads only; logs nothing.
    /// </summary>
    private static int SqlSchemaSelects(string sinceText, string folders, string? projectsDir, TextWriter output)
    {
        var projects = ProjectsDir(projectsDir);
        var since = DateTimeOffset.Parse(sinceText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        var prefixes = folders.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(f => "C--VIsual-Studio-Projects-" + f).ToList();
        int selects = 0, refused = 0, files = 0;
        var ms = new List<double>();
        var dirs = Directory.EnumerateDirectories(projects)
            .Where(d => prefixes.Any(p => Path.GetFileName(d).Equals(p, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(d).StartsWith(p + "-", StringComparison.OrdinalIgnoreCase)));
        foreach (var main in dirs.SelectMany(d => Directory.EnumerateFiles(d, "*.jsonl")).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var parent = new List<StallCall>();
            foreach (var f in CommitScopeGuard.Family(main))
            {
                if (File.GetLastWriteTimeUtc(f) < since.UtcDateTime) continue;
                List<StallCall> calls;
                try { calls = StallTranscript.ReadAll(f); }
                catch (IOException) { continue; }
                files++;
                if (f == main) parent = calls;
                for (var i = 0; i < calls.Count; i++)
                {
                    var c = calls[i];
                    if (c.Tool is not ("Bash" or "PowerShell") || c.At is null || c.At < since || !c.Answered) continue;
                    var cwd = CwdOf(f, c.Line);
                    var extracted = SqlWriteCutGuard.SqlRuns(c.Tool, c.Text, cwd);
                    if (extracted is null || !extracted.Any(r => r.Sql is not null && SqlSchemaGuard.Reads(r.Sql).Any())) continue;
                    selects++;
                    var before = calls.Take(i).ToList();
                    if (f != main) before.InsertRange(0, parent.Where(p => p.At is not null && p.At <= c.At));
                    var written = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var w in before.Where(w => w.Tool == "Write" && w.Content is not null && w.Text.Length > 0))
                        written[SqlSchemaGuard.Full(w.Text)] = w.Content!;
                    var family = f == main ? new[] { f } : new[] { main, f };
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var r = SqlSchemaGuard.Judge(c.Tool, c.Text, cwd, () =>
                    {
                        foreach (var t in family) _ = StallTranscript.ReadTail(t);   // the hook's read, timed; the judged history is the cut one
                        return before;
                    }, p => written.TryGetValue(SqlSchemaGuard.Full(p), out var t) ? t : null);
                    ms.Add(clock.Elapsed.TotalMilliseconds);
                    if (r is null) continue;
                    refused++;
                    var invalid = c.Output!.Contains("Invalid column name", StringComparison.Ordinal) ? "Invalid column name" : "-";
                    output.WriteLine($"REFUSE | {Path.GetFileName(Path.GetDirectoryName(main))}/{Path.GetFileName(f)} | {c.At:yyyy-MM-dd HH:mm} | {invalid} | {string.Join(", ", r.Tables)} | {Evidence(before, r.Tables)} | {Py.Head(Py.Collapse(string.Join(" // ", extracted.Where(x => x.Sql is not null && SqlSchemaGuard.Reads(x.Sql).Any()).Select(x => x.Sql))), 400)}");
                }
            }
        }
        // what the history shows of each refused table, for judging a refusal by hand (the rule does not count any of these):
        // star = an earlier answered SELECT * of it (its output shows the columns), ddl = an earlier call whose output holds a
        // CREATE TABLE / VIEW naming it (a migration read), ok = earlier answered shell calls naming it with no Msg 207 in the output
        static string Evidence(List<StallCall> before, IReadOnlyList<string> tables) => string.Join("; ", tables.Select(shown =>
        {
            var t = System.Text.RegularExpressions.Regex.Escape(shown.Split('.')[^1]);
            var word = new System.Text.RegularExpressions.Regex(@"\b" + t + @"\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var star = new System.Text.RegularExpressions.Regex(@"SELECT\s+(?:TOP\s*\(?\s*\d+\s*\)?\s+)?\*\s+FROM\s+[\w.\[\]]*" + t + @"\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var ddl = new System.Text.RegularExpressions.Regex(@"CREATE\s+(?:OR\s+ALTER\s+)?(?:TABLE\s+[\w.\[\]]*" + t + @"\]?\s*\(|VIEW\s+[\w.\[\]]*" + t + @"\]?\s+(?:WITH\s+\w+\s+)?AS\b)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            int s = 0, d = 0, ok = 0;
            foreach (var b in before)
            {
                if (b.Output is { } o && ddl.IsMatch(o)) d++;
                if (b.Tool is not ("Bash" or "PowerShell") || b.Output is null || !word.IsMatch(b.Text)) continue;
                if (b.Output.Contains("Invalid column name", StringComparison.Ordinal)) continue;
                ok++;
                if (star.IsMatch(b.Text)) s++;
            }
            return $"{shown.Split('.')[^1]} star={s} ddl={d} ok={ok}";
        }));
        ms.Sort();
        var median = ms.Count == 0 ? 0 : ms[ms.Count / 2];
        output.WriteLine($"selects: {refused} of {selects} answered column-naming SELECT call(s) in {files} transcript(s) since {since:yyyy-MM-dd} would now be refused; " +
                         $"time per call (judge + the hook's transcript read): median {median:F0} ms, worst {(ms.Count == 0 ? 0 : ms[^1]):F0} ms");
        return 0;
    }

    private static string ProjectsDir(string? given) =>
        given ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");

    private static int SqlSchemaDecide(string file, TextWriter output)
    {
        int n = 0, denied = 0;
        foreach (var line in File.ReadLines(file))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            var p = doc.RootElement;
            var id = p.TryGetProperty("refusal_id", out var rid) ? rid.ToString() : "-";
            var judged = Str(p, "judgement") ?? "-";
            if (Str(p, "skip") is { } skip) { output.WriteLine($"{id} | {judged} | skipped | {skip}"); continue; }
            var tool = Str(p, "tool_name") ?? "";
            var command = p.TryGetProperty("tool_input", out var ti) && ti.ValueKind == JsonValueKind.Object ? Str(ti, "command") ?? "" : "";
            string? why;
            try
            {
                why = SqlSchemaGuard.Decide(new SqlSchemaGuard.Call(command, tool, Str(p, "cwd"), Str(p, "transcript_path"), Str(p, "session_id"), Str(p, "agent_id")))?.Rule;
            }
            catch (Exception e) when (e is not OutOfMemoryException) { why = "ERROR " + e.GetType().Name + ": " + e.Message; }
            n++;
            if (why is not null) denied++;
            output.WriteLine($"{id} | {judged} | {(why is null ? "allow" : "deny")} | {Py.Head(Py.Collapse(why ?? ""), 200)}");
        }
        output.WriteLine($"decide: {n} payload(s), {denied} denied");
        return 0;
    }

    private static int SqlSchemaEmit(string refusalsJson, string outDir, string? projectsDir, TextWriter output, TextWriter error)
    {
        var projects = ProjectsDir(projectsDir);
        var rows = JsonNode.Parse(File.ReadAllText(refusalsJson))!.AsArray().OfType<JsonObject>().ToList();
        int found = 0;
        foreach (var r in rows)
        {
            var id = r["Id"]?.ToString() ?? "?";
            JsonObject Skip(string why) => new() { ["refusal_id"] = r["Id"]?.DeepClone(), ["judgement"] = r["Judgement"]?.DeepClone(), ["skip"] = why };
            var session = r["Session"]?.ToString() ?? "";
            var at = DateTimeOffset.Parse(r["At"]?.ToString() ?? "", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
            var main = session.Length == 0 || !Directory.Exists(projects) ? null
                : Directory.EnumerateDirectories(projects).Select(d => Path.Combine(d, session + ".jsonl")).FirstOrDefault(File.Exists);
            if (main is null) { output.WriteLine(Skip("transcript not found").ToJsonString()); continue; }
            var head = Py.Collapse(Py.Head(r["Matched"]?.ToString() ?? "", 150));
            // the call whose result carries the refusal; else (another hook's denial was shown, a probe) the nearest same command
            (string File, StallCall Call)? hit = null;
            (bool, long) Rank(StallCall c) => (c.Output?.Contains("SCHEMA NOT CHECKED", StringComparison.Ordinal) != true, Math.Abs((c.At!.Value - at).Ticks));
            foreach (var f in CommitScopeGuard.Family(main))
                foreach (var c in StallTranscript.ReadAll(f))
                {
                    if (c.Tool is not ("Bash" or "PowerShell") || c.At is null) continue;
                    if (head.Length == 0 || !Py.Collapse(c.Text).StartsWith(head, StringComparison.Ordinal)) continue;
                    if (Math.Abs((c.At.Value - at).TotalMinutes) > 5) continue;
                    if (hit is null || Rank(c).CompareTo(Rank(hit.Value.Call)) < 0) hit = (f, c);
                }
            if (hit is not { } h) { output.WriteLine(Skip("refused call not found in the session's transcripts").ToJsonString()); continue; }
            var caseDir = Path.Combine(outDir, id);
            if (Directory.Exists(caseDir)) Directory.Delete(caseDir, true);
            Directory.CreateDirectory(caseDir);
            var transcript = CutTranscripts(main, caseDir, h.Call.At!.Value);
            var agent = string.Equals(h.File, main, StringComparison.OrdinalIgnoreCase) ? null : Path.GetFileNameWithoutExtension(h.File)["agent-".Length..];
            output.WriteLine(new JsonObject
            {
                ["refusal_id"] = r["Id"]?.DeepClone(), ["judgement"] = r["Judgement"]?.DeepClone(),
                ["tool_name"] = h.Call.Tool, ["tool_input"] = new JsonObject { ["command"] = h.Call.Text }, ["cwd"] = CwdOf(h.File, h.Call.Line),
                ["session_id"] = session, ["transcript_path"] = transcript, ["agent_id"] = agent, ["tool_use_id"] = h.Call.Id,
            }.ToJsonString());
            found++;
        }
        error.WriteLine($"emit: {found} of {rows.Count} sql_schema refusal(s) found in their session's transcripts");
        return 0;
    }

    private static int SqlSchemaWiden(int days, string? projectsDir, TextWriter output)
    {
        var projects = ProjectsDir(projectsDir);
        var since = DateTimeOffset.UtcNow.AddDays(-days);
        int runs = 0, refused = 0, files = 0;
        foreach (var main in Directory.EnumerateDirectories(projects).SelectMany(d => Directory.EnumerateFiles(d, "*.jsonl")).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var parent = new List<StallCall>();
            foreach (var f in CommitScopeGuard.Family(main))
            {
                if (File.GetLastWriteTimeUtc(f) < since.UtcDateTime) continue;
                List<StallCall> calls;
                try { calls = StallTranscript.ReadAll(f); }
                catch (IOException) { continue; }
                files++;
                if (f == main) parent = calls;
                for (var i = 0; i < calls.Count; i++)
                {
                    var c = calls[i];
                    if (c.Tool is not ("Bash" or "PowerShell") || c.At is null || c.At < since || !c.Answered) continue;
                    if (c.Output!.Contains("SCHEMA NOT CHECKED", StringComparison.Ordinal)) continue;   // refused by the Python: not an allowed run
                    var cwd = CwdOf(f, c.Line);
                    var extracted = SqlWriteCutGuard.SqlRuns(c.Tool, c.Text, cwd);
                    if (extracted is null || !extracted.Any(r => r.File is not null)) continue;
                    runs++;
                    var before = calls.Take(i).ToList();
                    if (f != main) before.InsertRange(0, parent.Where(p => p.At is not null && p.At <= c.At));
                    var written = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var w in before.Where(w => w.Tool == "Write" && w.Content is not null && w.Text.Length > 0))
                        written[SqlSchemaGuard.Full(w.Text)] = w.Content!;
                    var r = SqlSchemaGuard.Judge(c.Tool, c.Text, cwd, () => before, p => written.TryGetValue(SqlSchemaGuard.Full(p), out var t) ? t : null);
                    if (r is null) continue;
                    refused++;
                    output.WriteLine($"REFUSE | {Path.GetFileName(f)} | {c.At:yyyy-MM-dd HH:mm} | {string.Join(", ", r.Tables)} | {Py.Head(Py.Collapse(c.Text), 300)}");
                }
            }
        }
        output.WriteLine($"widen: {refused} of {runs} allowed input-file run(s) in {files} transcript(s) of the last {days} day(s) would now be refused");
        return 0;
    }
}
