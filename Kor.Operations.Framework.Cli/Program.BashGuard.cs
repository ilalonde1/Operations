using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Records;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// IAN'S PLAN step 6: claude_bash_guard.py's kept rules inside kor enforce (<see cref="BashGuard"/>). Refusals log to
/// oversight.GuardRefusal under Guard 'bash' and the Python rule's first sentence, so the history stays comparable. When
/// every guard allows, the two things the Python hook did that are not refusals: rule 7's description fill (updatedInput) and
/// W8's run records (remembered) with their overdue warnings (additionalContext).
/// Replay: <c>kor enforce --emit-bash-replay rows.jsonl [--timeouts] [--projects-dir D]</c> writes, per GuardRefusal row
/// (Id, Rule, Session, Matched, RefusedAtUtc, Judgement - one JSON object a line), the hook JSON Claude Code sent for that
/// call, its full command recovered from the session's own transcripts (Matched is clipped at 400); with --timeouts, every
/// Bash/PowerShell call over two minutes in those sessions' transcripts instead; with --loops [--since ISO], every Bash call
/// holding until/while and sleep (row 9645's dry run; rows need only a Session). Pipe each line back into
/// <c>kor enforce --hook --only bash --no-log</c> (no GuardRefusal row is written).
/// </summary>
public static partial class Program
{
    /// <summary>The bash guard: true when it answered (deny, one GuardRefusal row unless --no-log). A fault in deciding is
    /// logged and allows.</summary>
    private static bool BashRefusal(Options o, string tool, string input, string? cwd, string? session, string? transcript, TextWriter output, bool hook,
        BrainDb? board, Action<Exception> log, RunRecords? runs, RunGate? gate = null)
    {
        BashGuard.Refusal? r;
        try { r = BashGuard.Decide(tool, input, new BashGuard.Context(cwd, session, transcript, runs, gate)); }
        catch (Exception e) { log(e); return false; }
        if (gate?.Again is { } again && o.Get("--no-log") is null) LogCwdGuardRefusal(BashGuard.GuardName, BashGuard.AgainRule, $"{tool}: {Clip(again, 380)}", session, cwd, board, log);
        if (r is null) return false;
        var reason = "kor enforce (bash guard): " + r.Reason;
        int? logged = null;
        if (o.Get("--no-log") is null)
        {
            try
            {
                var repo = cwd is not null && Directory.Exists(cwd) && Git.TopLevelFast(cwd) is { } top ? Git.ModuleOf(top) : null;
                logged = board is not null
                    ? Stall.StallStore.LogGuardRefusal(board, BashGuard.GuardName, r.Rule, session, repo, r.Matched)
                    : BrainDb.Use3s(KorStandardsConnection.Login.Board, b => Stall.StallStore.LogGuardRefusal(b, BashGuard.GuardName, r.Rule, session, repo, r.Matched));
            }
            catch (Exception e) { log(e); }   // the refusal stands whether or not it was logged
        }
        output.WriteLine(hook
            ? JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "deny", permissionDecisionReason = reason } })
            : $"deny{(logged is null ? " (not logged)" : $" (oversight.GuardRefusal #{logged})")}: {reason}");
        return true;
    }

    /// <summary>What the bash part adds to an allow: the filled input (rule 7) and the overdue warnings; and the run record of a
    /// dotnet build/test/publish this call starts. Faults are logged and add nothing.</summary>
    private static (JsonObject? Fill, string? Warnings) BashAllow(string tool, string input, JsonElement? toolInput, string? cwd, RunRecords? runs, Action<Exception> log,
        string? toolUseId = null, TreeState? before = null)
    {
        if (tool is not ("Bash" or "PowerShell")) return (null, null);
        JsonObject? fill = null;
        string? warnings = null;
        try { if (toolInput is { } ti) fill = BashGuard.DescriptionFill(ti); }
        catch (Exception e) { log(e); }
        if (runs is null) return (fill, null);
        try
        {
            var w = runs.Warnings();
            if (w.Count > 0) warnings = string.Join("\n", w);
            var shell = tool == "PowerShell" ? Shell.PowerShell : Shell.Bash;
            if (BashGuard.RunsDotnet(input, tool) && toolInput is { } ti)
            {
                var desc = ti.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                double? timeout = ti.TryGetProperty("timeout", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetDouble() : null;
                var bg = ti.TryGetProperty("run_in_background", out var b) && b.ValueKind == JsonValueKind.True;
                runs.Remember(input, shell, desc, timeout, bg, toolUseId, before);
            }
        }
        catch (Exception e) { log(e); }
        return (fill, warnings);
    }

    // ---- the replay emitter -------------------------------------------------------------------------------------------------

    private static int EmitBashReplay(string rowsFile, string? projectsDir, bool timeouts, TextWriter output, TextWriter error,
        bool loops = false, string? since = null)
    {
        var projects = projectsDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");
        var rows = File.ReadLines(rowsFile).Where(l => l.TrimStart().StartsWith('{')).Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
        var calls = new Dictionary<string, List<(string File, DateTimeOffset At, string? Cwd, JsonObject Line, JsonObject Use)>>(StringComparer.OrdinalIgnoreCase);
        List<(string File, DateTimeOffset At, string? Cwd, JsonObject Line, JsonObject Use)> CallsOf(string session)
        {
            if (calls.TryGetValue(session, out var c)) return c;
            c = new();
            foreach (var dir in Directory.EnumerateDirectories(projects))
            {
                var files = new List<string>();
                var main = Path.Combine(dir, session + ".jsonl");
                if (File.Exists(main)) files.Add(main);
                var sub = Path.Combine(dir, session, "subagents");
                if (Directory.Exists(sub)) files.AddRange(Directory.EnumerateFiles(sub, "*.jsonl"));
                foreach (var f in files)
                    foreach (var line in File.ReadLines(f))
                    {
                        if (!line.Contains("\"tool_use\"", StringComparison.Ordinal)) continue;
                        JsonObject? j;
                        try { j = JsonNode.Parse(line) as JsonObject; } catch (JsonException) { continue; }
                        if (j?["message"]?["content"] is not JsonArray content) continue;
                        var at = DateTimeOffset.TryParse(j["timestamp"]?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var ts) ? ts : DateTimeOffset.MinValue;
                        foreach (var u in content.OfType<JsonObject>())
                            if (u["type"]?.ToString() == "tool_use" && u["name"]?.ToString() is "Bash" or "PowerShell" && u["input"]?["command"] is JsonValue)
                                c.Add((f, at, j["cwd"]?.ToString(), j, u));
                    }
            }
            calls[session] = c;
            return c;
        }
        string Hook(JsonObject use, string? cwd, string session, string file, JsonObject? row) =>
            new JsonObject
            {
                ["refusal_id"] = row?["Id"]?.DeepClone(), ["judgement"] = row?["Judgement"]?.DeepClone(), ["rule"] = row?["Rule"]?.DeepClone(),
                ["hook_event_name"] = "PreToolUse", ["tool_name"] = use["name"]!.ToString(), ["tool_input"] = use["input"]!.DeepClone(),
                ["cwd"] = cwd, ["session_id"] = session, ["transcript_path"] = file,
            }.ToJsonString();
        var found = 0;
        var missing = new List<string>();
        if (loops)
        {
            // row 9645's dry run: every Bash call in those sessions whose command holds an until/while and a sleep word, at or
            // after --since (ISO UTC) - the only calls the wait-loop rule can refuse
            var from = since is not null && DateTimeOffset.TryParse(since, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var s) ? s : DateTimeOffset.MinValue;
            var sessions = rows.Select(r => r["Session"]?.ToString()).Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var session in sessions)
                foreach (var c in CallsOf(session!).Where(c => c.At >= from && c.Use["name"]?.ToString() == "Bash"
                                                              && System.Text.RegularExpressions.Regex.IsMatch(c.Use["input"]!["command"]!.ToString(), @"\b(?:until|while)\b[\s\S]*\bsleep\b")))
                {
                    output.WriteLine(Hook(c.Use, c.Cwd, session!, c.File, null));
                    found++;
                }
            error.WriteLine($"emit --loops: {found} Bash call(s) holding until/while and sleep since {(since ?? "the start")} in the transcripts of {sessions.Count} session(s)");
            return 0;
        }
        if (timeouts)
        {
            foreach (var session in rows.Select(r => r["Session"]?.ToString()).Where(s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (var c in CallsOf(session!).Where(c => c.Use["input"]?["timeout"] is JsonValue t && t.TryGetValue<double>(out var ms) && ms > BashGuard.LongTimeoutMs))
                {
                    output.WriteLine(Hook(c.Use, c.Cwd, session!, c.File, null));
                    found++;
                }
            error.WriteLine($"emit --timeouts: {found} call(s) over {BashGuard.LongTimeoutMs} ms in the transcripts of {rows.Select(r => r["Session"]?.ToString()).Distinct().Count()} session(s)");
            return 0;
        }
        foreach (var row in rows)
        {
            var session = row["Session"]?.ToString();
            var matched = row["Matched"]?.ToString() ?? "";
            var whole = matched.Length < 400;
            if (matched.StartsWith("owner session ", StringComparison.Ordinal) && matched.IndexOf("; ", StringComparison.Ordinal) is var semi and > 0)
                matched = matched[(semi + 2)..];
            var prefix = matched;
            var red = prefix.IndexOf("[redacted]", StringComparison.Ordinal);
            if (red >= 0) prefix = prefix[..Math.Max(0, red - 12)];
            var refusedAt = DateTimeOffset.TryParse(row["RefusedAtUtc"]?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var ra) ? ra : DateTimeOffset.MaxValue;
            // the whole Matched text (it is the command clipped at 400, or the command itself), and the call made before the
            // refusal - a corrected retry minutes later shares a long prefix (14742, 11822 picked the retry at 200 characters)
            var hit = string.IsNullOrEmpty(session) || prefix.Length == 0 ? default : CallsOf(session)
                .Where(c => c.Use["input"]!["command"]!.ToString() is var cmd && (red < 0 && whole ? cmd == matched : cmd.StartsWith(prefix, StringComparison.Ordinal))
                            && c.At <= refusedAt.AddSeconds(5))
                .OrderByDescending(c => c.At).FirstOrDefault();
            if (hit.Use is null) { missing.Add(row["Id"]?.ToString() ?? "?"); continue; }
            output.WriteLine(Hook(hit.Use, hit.Cwd, session!, hit.File, row));
            found++;
        }
        error.WriteLine($"emit: {found} of {rows.Count} refusal(s) found in their session's transcripts; not found: {(missing.Count == 0 ? "none" : string.Join(", ", missing))}");
        return 0;
    }
}
