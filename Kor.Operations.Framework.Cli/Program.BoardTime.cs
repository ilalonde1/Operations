using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.PlanReview;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): Framework tools/board_time_guard.py ported whole (<see cref="BoardTimeGuard"/>).
///   kor enforce --hook        Bash | PowerShell | Write | Edit | MultiEdit (and a SendMessage, where no kor plan-review line sends it)
///   kor plan-review --hook    SendMessage: the message's times and ids, before the plan review
///   kor board-time audit [--owner NAME]          the Python's --audit: "N of M closed rows carry a dated time after their close", exit 1 when N &gt; 0
///   kor board-time decide &lt;hooks.jsonl&gt; [--w7]   one line per hook payload (with "now", local ISO, and "until", UTC ISO), no log;
///                                                W7 off unless --w7 (today's board is not the board then)
///   kor board-time emit &lt;refusals.json&gt; [--projects-dir D]   per oversight.GuardRefusal row (FOR JSON: Id, Rule, Session, At,
///                                                Judgement, Matched) the full tool call from its session's transcripts, as a hook
///                                                payload line for decide - found the way the Python's --replay finds it
/// --only board-time (kor enforce, kor plan-review) runs this guard alone; --now ISO-local sets its clock (replays, tests);
/// --no-log writes no oversight.GuardRefusal row. A refusal is logged as the Python's guard_log did: only for a payload carrying
/// hook_event_name, Guard 'board_time', Rule = the reason's first line, Repo = the cwd's repo folder; nothing for a personal repo.
/// </summary>
public static partial class Program
{
    private static DateTime BoardTimeNow(Options o) =>
        o.Get("--now") is { } now ? DateTime.Parse(now, CultureInfo.InvariantCulture, DateTimeStyles.None) : DateTime.Now;

    /// <summary>The board time guard on one hook payload: true when it answered (deny, and one GuardRefusal row). A fault in
    /// deciding is logged and allows.</summary>
    private static bool BoardTimeRefusal(Options o, JsonElement payload, TextWriter output, bool hook, BrainDb? board, Action<Exception> log,
                                         Action<string>? warn = null)
    {
        var tool = Str(payload, "tool_name");
        if (!BoardTimeGuard.Judges(tool) || !payload.TryGetProperty("tool_input", out var ti) || ti.ValueKind != JsonValueKind.Object) return false;
        var cwd = Str(payload, "cwd");
        BoardTimeGuard.Refusal? r;
        try
        {
            r = BoardTimeGuard.Decide(tool!, ti, new BoardTimeGuard.Context(BoardTimeNow(o), cwd, Str(payload, "transcript_path"), Str(payload, "agent_id"),
                                                                            Log: log, Warn: warn));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { log(e); return false; }
        if (r is null) return false;
        if (o.Get("--no-log") is null && !string.IsNullOrEmpty(Str(payload, "hook_event_name")))
            LogCwdGuardRefusal(BoardTimeGuard.GuardName, r.Rule, r.Matched, Str(payload, "session_id"), cwd, board, log);
        output.WriteLine(hook
            ? JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "deny", permissionDecisionReason = r.Reason } })
            : "deny: " + r.Reason);
        return true;
    }

    /// <summary>One GuardRefusal row as guard_log.record wrote it: Repo = the folder holding .git at or above the cwd; nothing
    /// for a personal repo (its CLAUDE.md imports PersonalFramework/RULES.md, row 9587). The refusal stands whether or not it
    /// was logged.</summary>
    private static void LogCwdGuardRefusal(string guard, string rule, string matched, string? session, string? cwd, BrainDb? board, Action<Exception> log)
    {
        try
        {
            string? repo = null;
            if (!string.IsNullOrEmpty(cwd))
            {
                var root = RepoRoot(cwd) ?? Path.GetFullPath(cwd);
                var md = Path.Combine(root, "CLAUDE.md");
                if (File.Exists(md) && PersonalImport.IsMatch(File.ReadAllText(md))) return;
                repo = Path.GetFileName(root.TrimEnd('\\', '/'));
            }
            if (board is not null) Stall.StallStore.LogGuardRefusal(board, guard, rule, session, repo, matched);
            else BrainDb.Use3s(KorStandardsConnection.Login.Board, b => Stall.StallStore.LogGuardRefusal(b, guard, rule, session, repo, matched));
        }
        catch (Exception e) { log(e); }
    }

    private static int BoardTimeVerb(Options o, TextWriter output, TextWriter error)
    {
        switch (o.Positional.ElementAtOrDefault(1))
        {
            case "audit":
                if (o.Owners.Count > 1) throw new ArgumentException("board-time audit takes at most one --owner NAME");
                try { return BoardTimeGuard.Audit(o.Owners.FirstOrDefault(), output); }
                catch (Exception e) when (e is Microsoft.Data.SqlClient.SqlException or InvalidOperationException)
                {
                    error.WriteLine($"kor board-time audit: board not readable: {OneLine(e.Message)}");
                    return 2;
                }
            case "decide":
                return BoardTimeDecide(o.Positional.ElementAtOrDefault(2) ?? throw new ArgumentException("board-time decide needs <hooks.jsonl>"), o.Get("--w7") is not null, output);
            case "emit":
                return BoardTimeEmit(o.Positional.ElementAtOrDefault(2) ?? throw new ArgumentException("board-time emit needs <refusals.json>"), o.Get("--projects-dir"), output, error);
            case "close-check":
                return BoardCloseCheck(o.Positional.Skip(2).ToList(), output);
            default:
                throw new ArgumentException("board-time takes audit [--owner NAME], decide <hooks.jsonl> [--w7], emit <refusals.json> [--projects-dir D] or close-check <file.sql>...");
        }
    }

    /// <summary>close-check (D9 rule 3's replay, read-only): per board close in each SQL file (Board/BoardClose.cs's detector),
    /// one line - file | rows | state | pointers read | pass/REFUSED and why - against the live board, brain and git; then
    /// "X of Y closes would pass". Exit 0 always (a replay, not a gate).</summary>
    private static int BoardCloseCheck(List<string> files, TextWriter output)
    {
        if (files.Count == 0) throw new ArgumentException("board-time close-check needs <file.sql> [more files]");
        var resolve = new Kor.Operations.Framework.Board.BoardCloseResolver();
        int n = 0, pass = 0;
        foreach (var f in files)
        {
            var closes = Kor.Operations.Framework.Board.BoardClose.InSql(File.ReadAllText(f));
            if (closes.Count == 0) { output.WriteLine($"{Path.GetFileName(f)} | - | - | no close"); continue; }
            foreach (var c in closes)
            {
                n++;
                var ps = Kor.Operations.Framework.Board.BoardClose.Pointers(string.Join("\n", c.Evidence));
                string? warned = null;
                var why = Kor.Operations.Framework.Board.BoardClose.Judge(c, resolve, w => warned = w);
                if (why is null) pass++;
                output.WriteLine($"{Path.GetFileName(f)} | rows {string.Join(",", c.Rows)} | {c.State} | {ps.Count} pointers: " +
                                 string.Join(" ", ps.Select(p => $"{p.Kind}:{p.Id}{(p.History ? "(history)" : "")}")) +
                                 $" | {(why is null ? (warned is null ? "pass" : "pass, WARNING: " + OneLine(warned)) : "REFUSED: " + OneLine(why))}");
            }
        }
        output.WriteLine($"{pass} of {n} closes would pass");
        return 0;
    }

    /// <summary>decide: one line per payload - refusal_id | judgement | tool | allow/deny | the reason's head. No log, no ledger.</summary>
    private static int BoardTimeDecide(string file, bool w7, TextWriter output)
    {
        int n = 0, denied = 0;
        foreach (var line in File.ReadLines(file))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            JsonElement p;
            try { using var doc = JsonDocument.Parse(line); p = doc.RootElement.Clone(); } catch (JsonException) { continue; }
            var id = p.TryGetProperty("refusal_id", out var rid) ? rid.ToString() : "-";
            var judged = Str(p, "judgement") ?? "-";
            if (Str(p, "skip") is { } skip)
            {
                output.WriteLine($"{id} | {judged} | {Str(p, "tool_name") ?? "-"} | skipped | {skip}");
                continue;
            }
            var now = DateTime.Parse(Str(p, "now") ?? throw new ArgumentException($"line {n + 1}: no \"now\""), CultureInfo.InvariantCulture, DateTimeStyles.None);
            var tool = Str(p, "tool_name") ?? "";
            string? why;
            try
            {
                why = p.TryGetProperty("tool_input", out var ti) && ti.ValueKind == JsonValueKind.Object
                    ? BoardTimeGuard.Decide(tool, ti, new BoardTimeGuard.Context(now, Str(p, "cwd"), Str(p, "transcript_path"), Str(p, "agent_id"),
                                                                                 Str(p, "until"), w7 ? null : BoardTimeGuard.NoBoard))?.Reason
                    : null;
            }
            catch (Exception e) when (e is not OutOfMemoryException) { why = "ERROR " + e.GetType().Name + ": " + e.Message; }
            n++;
            if (why is not null) denied++;
            output.WriteLine($"{id} | {judged} | {tool} | {(why is null ? "allow" : "deny")} | {Py.Head(Py.Collapse(why ?? ""), 160)}");
        }
        output.WriteLine($"decide: {n} payload(s), {denied} denied");
        return 0;
    }

    private static readonly Regex QuotedTokenInRule = new(@"'([^']{2,40})' \(means", RegexOptions.CultureInvariant);
    private static readonly Regex IdInRule = new(@"holds it\): '([0-9a-f]{7,40})", RegexOptions.CultureInvariant);
    private static readonly Regex OqSqlArg = new(@"oq\.py""?\s+(?:--wide\s+)?-i\s+""([^""]+\.sql)""", RegexOptions.CultureInvariant);

    /// <summary>emit: the Python replay's finder (board_time_guard_test.py replay()), writing hook payload lines: the call whose
    /// collapsed text starts with the collapsed first 150 characters of Matched on the refusal's UTC date, preferring the one
    /// that holds every token the refusal quoted, else the last one up to the refusal. Write / Edit / MultiEdit (the Python's
    /// replay never found them: it compared their absent command) are found by the file path on Matched's first line. W7 rows
    /// and rows whose .sql file changed after the refusal are written with "skip", as the Python skipped them.</summary>
    private static int BoardTimeEmit(string refusalsJson, string? projectsDir, TextWriter output, TextWriter error)
    {
        var projects = projectsDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");
        var rows = JsonNode.Parse(File.ReadAllText(refusalsJson))!.AsArray().OfType<JsonObject>()
            .Where(r => r["Guard"]?.ToString() == BoardTimeGuard.GuardName).ToList();
        int found = 0;
        foreach (var r in rows)
        {
            var session = r["Session"]?.ToString() ?? "";
            var rule = r["Rule"]?.ToString() ?? "";
            var at = r["At"]?.ToString() ?? "";
            JsonObject Line(string? skip) => new()
            {
                ["refusal_id"] = r["Id"]?.DeepClone(), ["judgement"] = r["Judgement"]?.DeepClone(), ["skip"] = skip,
                ["tool_name"] = null, ["tool_input"] = null,
            };
            if (rule.StartsWith("W7", StringComparison.Ordinal)) { output.WriteLine(Line("W7 - judged by the 3b cases (board then), not today's board").ToJsonString()); continue; }
            var main = session.Length == 0 || !Directory.Exists(projects) ? null
                : Directory.EnumerateDirectories(projects).Select(d => Path.Combine(d, session + ".jsonl")).FirstOrDefault(File.Exists);
            if (main is null) { output.WriteLine(Line("transcript not found").ToJsonString()); continue; }
            var matched = r["Matched"]?.ToString() ?? "";
            var head = Py.Collapse(Py.Head(matched, 150));
            var path0 = matched.Split('\n')[0];
            var quoted = QuotedTokenInRule.Matches(rule).Select(m => m.Groups[1].Value).ToList();
            if (quoted.Count == 0) quoted = IdInRule.Matches(rule).Select(m => m.Groups[1].Value).ToList();
            var files = new List<string> { main };
            var sub = Path.Combine(Path.ChangeExtension(main, null)!, "subagents");
            if (Directory.Exists(sub)) files.AddRange(Directory.EnumerateFiles(sub, "*.jsonl").OrderBy(f => f, StringComparer.Ordinal));
            (string? Aid, string Name, JsonNode Input, bool Holds, string? Cwd)? hit = null;
            foreach (var f in files)
                foreach (var l in File.ReadLines(f))
                {
                    if (!l.Contains("\"tool_use\"", StringComparison.Ordinal)) continue;
                    JsonObject? e;
                    try { e = JsonNode.Parse(l) as JsonObject; } catch (JsonException) { continue; }
                    if (e?["message"]?["content"] is not JsonArray content) continue;
                    var ts = e["timestamp"]?.ToString() ?? "";
                    foreach (var c in content.OfType<JsonObject>())
                    {
                        if (c["type"]?.ToString() != "tool_use" || c["input"] is not JsonObject ti) continue;
                        var name = c["name"]?.ToString() ?? "";
                        bool match;
                        string text;
                        if (name is "Write" or "Edit" or "MultiEdit")
                        {
                            // the edit made before the refusal: its corrected retry names the same file and the same quoted token
                            // (17652: '23:52' refused, then '13 Dec 23:52' written)
                            text = ti["file_path"]?.ToString() ?? "";
                            match = text.Length > 0 && text == path0 && string.CompareOrdinal(ts, at) <= 0;
                        }
                        else
                        {
                            text = (name == "SendMessage" ? (ti["message"] as JsonValue)?.ToString() : (ti["command"] as JsonValue)?.ToString()) ?? "";
                            match = head.Length > 0 && Py.Collapse(text).StartsWith(head, StringComparison.Ordinal);
                        }
                        if (!match || ts.Length < 10 || at.Length < 10 || ts[..10] != at[..10]) continue;
                        var whole = name is "Write" or "Edit" or "MultiEdit" ? ti.ToJsonString() : text;
                        var holds = quoted.All(q => whole.Contains(q, StringComparison.Ordinal));
                        if (holds || string.CompareOrdinal(ts, at) <= 0)
                            if (holds || hit is not { Holds: true })
                                hit = (f == main ? null : Path.GetFileName(f)[6..^6], name, ti.DeepClone(), holds, e["cwd"]?.ToString());
                    }
                }
            if (hit is not { } h) { output.WriteLine(Line("tool call not found").ToJsonString()); continue; }
            var atUtc = DateTimeOffset.Parse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
            var now = atUtc.ToLocalTime().DateTime;
            var sqls = OqSqlArg.Matches(h.Input["command"]?.ToString() ?? "").Select(m => m.Groups[1].Value).ToList();
            var line = new JsonObject
            {
                ["refusal_id"] = r["Id"]?.DeepClone(), ["judgement"] = r["Judgement"]?.DeepClone(),
                ["hook_event_name"] = "PreToolUse", ["tool_name"] = h.Name, ["tool_input"] = h.Input,
                ["cwd"] = h.Cwd, ["session_id"] = session, ["transcript_path"] = main, ["agent_id"] = h.Aid,
                ["now"] = now.ToString("yyyy-MM-ddTHH:mm:ss.ffffff", CultureInfo.InvariantCulture), ["until"] = at,
            };
            if (sqls.Any(p => !File.Exists(p) || File.GetLastWriteTime(p) > now)) line["skip"] = "its .sql file is gone or changed since - not replayable";
            output.WriteLine(line.ToJsonString());
            found++;
        }
        error.WriteLine($"emit: {found} of {rows.Count} board_time refusal(s) found in their session's transcripts");
        return 0;
    }
}
