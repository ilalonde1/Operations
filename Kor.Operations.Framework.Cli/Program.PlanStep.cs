using System.Globalization;
using System.Text.Json;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Plan;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// Board row 9657, IAN'S PLAN item 6: <see cref="PlanStepGate"/> inside <c>kor enforce --hook</c> for Agent, Task and
/// SendMessage (those tools reach no other enforce guard). And its replay feed: <c>kor enforce --module M --emit-hook
/// &lt;transcript.jsonl | list.txt&gt; [--since ISO-UTC]</c> prints, per Agent/Task/SendMessage call, the PreToolUse hook JSON
/// Claude Code would have sent (plus tool_use_id and at), one per line, to pipe back into <c>kor enforce --hook --no-log</c>
/// (job #76). Reads only.
/// Options: --project-dir D stands in for CLAUDE_PROJECT_DIR (tests, replay); --no-log writes no oversight.GuardRefusal row.
/// </summary>
public static partial class Program
{
    /// <summary>The plan-step verdict for one Agent/Task/SendMessage call: deny JSON (hook) or one line, and one GuardRefusal
    /// row unless --no-log. A fault in deciding (plan unreadable, regex timeout) is logged and allows.</summary>
    private static void PlanStepVerdict(Options o, string tool, JsonElement input, string? cwd, string? session, TextWriter output,
        bool hook, BrainDb? board, Action<Exception> log)
    {
        PlanStepGate.Refusal? r;
        string? root;
        try
        {
            root = PlanStepGate.FrameworkRoot(o.Get("--project-dir") ?? Environment.GetEnvironmentVariable("CLAUDE_PROJECT_DIR"), cwd);
            if (root is null) { if (!hook) output.WriteLine("allow: not a Framework-started session (plan-step judges only Framework)"); return; }
            var call = PlanStepGate.Judge(tool, input, () =>
                (SessionRoles.ValidSession(session) ? CheckCache.LoadRole(o.Get("--cache-dir") ?? CheckCache.DefaultDir, session!)?.Role?.Name : null)
                // no cached role: coordinator for every Framework root, worktrees included (wider than SessionRoles.DefaultRole,
                // which matches only a path ending in /Framework) - so a worker in a worktree with a cold cache is judged as one (review 5230)
                ?? "coordinator");
            if (call is null) { if (!hook) output.WriteLine($"allow: this {tool} is not a non-read-only brief or a work-starting order"); return; }
            var plan = PlanStepGate.ReadPlanFile(root)
                ?? throw new InvalidOperationException($"kor enforce plan-step: {PlanStepGate.PlanFile}#{PlanStepGate.PlanHeading} has no numbered steps under {root} - nothing judged (fails open)");
            r = PlanStepGate.Decide(call, plan);
            if (r is null) { if (!hook) output.WriteLine($"allow: the {call.What} names a step, item or row of IAN'S PLAN"); return; }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log(e);
            if (!hook) output.WriteLine($"allow: plan-step could not decide - {OneLine(e.Message)} (logged)");
            return;
        }
        int? logged = null;
        if (o.Get("--no-log") is null)
        {
            var matched = Clip($"{tool}: {r.What}: {r.Found}", 300);
            try
            {
                logged = board is not null
                    ? Stall.StallStore.LogGuardRefusal(board, PlanStepGate.GuardName, PlanStepGate.RuleName, session, PlanStepGate.FrameworkModule, matched)
                    : BrainDb.Use3s(KorStandardsConnection.Login.Board, b => Stall.StallStore.LogGuardRefusal(b, PlanStepGate.GuardName, PlanStepGate.RuleName, session, PlanStepGate.FrameworkModule, matched));
            }
            catch (Exception e) { log(e); }   // the refusal stands whether or not it was logged
        }
        output.WriteLine(hook
            ? JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "deny", permissionDecisionReason = r.Reason } })
            : $"deny{(logged is null ? " (not logged)" : $" (oversight.GuardRefusal #{logged})")}: {r.Reason}");
    }

    /// <summary><c>--emit-hook</c>: the hook JSON of every Agent/Task/SendMessage call in the transcripts (or the .txt list of
    /// them), at or after --since. A line that is not JSON is skipped and counted on stderr's last line.</summary>
    private static int EmitHook(string what, string? sinceText, TextWriter output, TextWriter? error = null)
    {
        var files = what.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
            ? File.ReadAllLines(what).Select(l => l.Trim()).Where(l => l.Length > 0).ToList()
            : new List<string> { what };
        DateTimeOffset? since = sinceText is null ? null : DateTimeOffset.Parse(sinceText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        int calls = 0, bad = 0;
        var unread = 0;
        foreach (var file in files)
        {
            IEnumerable<string> lines;
            try { lines = File.ReadLines(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { unread++; error?.WriteLine($"emit-hook: not read: {file} ({e.Message})"); continue; }
            foreach (var line in lines)
            {
                if (!line.Contains("\"tool_use\"", StringComparison.Ordinal)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    if (Str(root, "type") != "assistant" || !root.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object
                        || !msg.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) continue;
                    var at = Str(root, "timestamp");
                    if (since is not null && (at is null || DateTimeOffset.Parse(at, CultureInfo.InvariantCulture) < since)) continue;
                    foreach (var c in content.EnumerateArray())
                    {
                        if (c.ValueKind != JsonValueKind.Object || Str(c, "type") != "tool_use" || Str(c, "name") is not ("Agent" or "Task" or "SendMessage")) continue;
                        if (!c.TryGetProperty("input", out var input)) continue;
                        calls++;
                        output.WriteLine(JsonSerializer.Serialize(new
                        {
                            hook_event_name = "PreToolUse",
                            session_id = Str(root, "sessionId"),
                            cwd = Str(root, "cwd"),
                            transcript_path = file,
                            tool_name = Str(c, "name"),
                            tool_input = input,
                            tool_use_id = Str(c, "id"),
                            at,
                        }));
                    }
                }
                catch (Exception e) when (e is JsonException or FormatException) { bad++; }
            }
        }
        error?.WriteLine($"emit-hook: {files.Count} transcript(s) ({unread} not read), {calls} Agent/Task/SendMessage call(s), {bad} line(s) not read");
        return 0;
    }
}
