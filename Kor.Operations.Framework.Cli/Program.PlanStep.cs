using System.Globalization;
using System.Text.Json;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Plan;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// Board row 9657, IAN'S PLAN item 6: <see cref="PlanStepGate"/> inside <c>kor plan-review --hook</c> for Agent, Task and
/// SendMessage (moved there from kor enforce on 14 Dec - enforce's matcher has no Agent/SendMessage; plan review note (h)).
/// A Serves: line citing one of Ian's decision records (brain.Memory Kind 'decision', Name 'ian-...') also passes (note (i)).
/// And the replay feed: <c>kor plan-review --emit-hook &lt;transcript.jsonl | list.txt&gt; [--since ISO-UTC] [--oq]</c> prints,
/// per Agent/Task/SendMessage call (and with --oq per Bash/PowerShell call naming oq.py), the PreToolUse hook JSON Claude
/// Code would have sent (plus tool_use_id and at), one per line, to pipe back into <c>kor plan-review --hook --no-log</c>
/// or <c>kor plan-review decide</c> (job #76). Reads only. The JSON carries no hook_event_name, so a Python guard fed it logs nothing.
/// Options: --project-dir D stands in for CLAUDE_PROJECT_DIR (tests, replay); --no-log writes no oversight.GuardRefusal row.
/// </summary>
public static partial class Program
{
    /// <summary>The plan-step refusal for one Agent/Task/SendMessage call, else null; one GuardRefusal row ('plan-step')
    /// unless --no-log. A fault in deciding (plan unreadable, regex timeout) is logged and allows.</summary>
    private static string? PlanStepRefusal(Options o, string tool, JsonElement input, string? cwd, string? session, BrainDb? board, Action<Exception> log)
    {
        PlanStepGate.Refusal? r;
        try
        {
            var root = PlanStepGate.FrameworkRoot(o.Get("--project-dir") ?? Environment.GetEnvironmentVariable("CLAUDE_PROJECT_DIR"), cwd);
            if (root is null) return null;
            var call = PlanStepGate.Judge(tool, input, () =>
                (SessionRoles.ValidSession(session) ? CheckCache.LoadRole(o.Get("--cache-dir") ?? CheckCache.DefaultDir, session!)?.Role?.Name : null)
                // no cached role: coordinator for every Framework root, worktrees included (wider than SessionRoles.DefaultRole,
                // which matches only a path ending in /Framework) - so a worker in a worktree with a cold cache is judged as one (review 5230)
                ?? "coordinator");
            if (call is null) return null;
            var plan = PlanStepGate.ReadPlanFile(root)
                ?? throw new InvalidOperationException($"kor plan-review plan-step: {PlanStepGate.PlanFile}#{PlanStepGate.PlanHeading} has no numbered steps under {root} - nothing judged (fails open)");
            r = PlanStepGate.Decide(call, plan, ids => IanDecisions(ids, log));
            if (r is null) return null;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log(e);
            return null;
        }
        if (o.Get("--no-log") is null)
        {
            var matched = Clip($"{tool}: {r.What}: {r.Found}", 300);
            try
            {
                if (board is not null) Stall.StallStore.LogGuardRefusal(board, PlanStepGate.GuardName, PlanStepGate.RuleName, session, PlanStepGate.FrameworkModule, matched);
                else BrainDb.Use3s(KorStandardsConnection.Login.Board, b => Stall.StallStore.LogGuardRefusal(b, PlanStepGate.GuardName, PlanStepGate.RuleName, session, PlanStepGate.FrameworkModule, matched));
            }
            catch (Exception e) { log(e); }   // the refusal stands whether or not it was logged
        }
        return r.Reason;
    }

    /// <summary>Which of <paramref name="ids"/> are Ian's decision records (brain.Memory Kind 'decision', Name starting
    /// 'ian-'). A read failure is logged and returns none, so the order is judged as before (refused unless it names a step).</summary>
    internal static IReadOnlySet<int> IanDecisions(IReadOnlyList<int> ids, Action<Exception>? log = null)
    {
        if (ids.Count == 0) return new HashSet<int>();
        try
        {
            return BrainDb.Read3s(d =>
            {
                using var c = d.Command("SELECT m.Id FROM brain.Memory m JOIN OPENJSON(@j) WITH (Id int '$') j ON j.Id = m.Id " +
                                        "WHERE m.Kind = N'decision' AND m.Name LIKE N'ian-%'", 3);
                c.Parameters.AddWithValue("@j", JsonSerializer.Serialize(ids.Take(50)));
                var found = new HashSet<int>();
                using var rd = c.ExecuteReader();
                while (rd.Read()) found.Add(rd.GetInt32(0));
                return (IReadOnlySet<int>)found;
            });
        }
        catch (Exception e) when (e is not OutOfMemoryException) { log?.Invoke(e); return new HashSet<int>(); }
    }

    /// <summary><c>--emit-hook</c>: the hook JSON of every Agent/Task/SendMessage call in the transcripts (or the .txt list of
    /// them), at or after --since; with <paramref name="oq"/> also each Bash/PowerShell call whose command names oq.py. A line
    /// that is not JSON is skipped and counted on stderr's last line.</summary>
    private static int EmitHook(string what, string? sinceText, TextWriter output, TextWriter? error = null, bool oq = false)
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
            var seen = new HashSet<string>(StringComparer.Ordinal);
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
                        if (c.ValueKind != JsonValueKind.Object || Str(c, "type") != "tool_use") continue;
                        var name = Str(c, "name");
                        if (!c.TryGetProperty("input", out var input)) continue;
                        var shell = oq && name is "Bash" or "PowerShell" && input.ValueKind == JsonValueKind.Object
                                    && (Str(input, "command") ?? "").Contains("oq.py", StringComparison.OrdinalIgnoreCase);
                        if (name is not ("Agent" or "Task" or "SendMessage") && !shell) continue;
                        if (Str(c, "id") is { } id && !seen.Add(id)) continue;
                        calls++;
                        output.WriteLine(JsonSerializer.Serialize(new
                        {
                            session_id = Str(root, "sessionId"),
                            cwd = Str(root, "cwd"),
                            transcript_path = file,
                            tool_name = name,
                            tool_input = input,
                            tool_use_id = Str(c, "id"),
                            at,
                        }));
                    }
                }
                catch (Exception e) when (e is JsonException or FormatException) { bad++; }
            }
        }
        error?.WriteLine($"emit-hook: {files.Count} transcript(s) ({unread} not read), {calls} call(s), {bad} line(s) not read");
        return 0;
    }
}
