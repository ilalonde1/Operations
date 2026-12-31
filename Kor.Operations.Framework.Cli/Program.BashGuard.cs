using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Records;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// The three commands of <see cref="BashGuard"/> inside kor enforce. Refusals log to oversight.GuardRefusal under Guard 'bash' and
/// the reason's first sentence. When every guard allows, a dotnet test is remembered with the tree it starts from
/// (<see cref="RunRecords"/>), so capture-tool can store its result.
/// Replay: <c>kor enforce --emit-bash-replay rows.jsonl [--projects-dir D]</c> writes, per GuardRefusal row
/// (Id, Rule, Session, Matched, RefusedAtUtc, Judgement - one JSON object a line), the hook JSON Claude Code sent for that
/// call, its full command recovered from the session's own transcripts (Matched is clipped at 400). Pipe each line back into
/// <c>kor enforce --hook --only bash --no-log</c> (no GuardRefusal row is written).
/// </summary>
public static partial class Program
{
    /// <summary>The bash guard: true when it answered (deny, one GuardRefusal row unless --no-log). A fault in deciding is
    /// logged and allows.</summary>
    private static bool BashRefusal(Options o, string tool, string input, string? cwd, string? session, string? transcript, TextWriter output, bool hook,
        BrainDb? board, Action<Exception> log)
    {
        BashGuard.Refusal? r;
        try { r = BashGuard.Decide(tool, input, new BashGuard.Context(cwd, session, transcript)); }
        catch (Exception e) { log(e); return false; }
        if (r is null) return false;
        var reason = "kor enforce (bash guard): " + r.Reason;
        int? logged = null;
        if (o.Get("--no-log") is null)
        {
            try
            {
                var repo = cwd is not null && Directory.Exists(cwd) && Git.TopLevelFast(cwd) is { } top ? Git.ModuleOf(top) : null;
                logged = board is not null
                    ? CheckStore.LogGuardRefusal(board, BashGuard.GuardName, r.Rule, session, repo, r.Matched)
                    : BrainDb.Use3s(KorStandardsConnection.Login.Board, b => CheckStore.LogGuardRefusal(b, BashGuard.GuardName, r.Rule, session, repo, r.Matched));
            }
            catch (Exception e) { log(e); }   // the refusal stands whether or not it was logged
        }
        output.WriteLine(hook
            ? JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "deny", permissionDecisionReason = reason } })
            : $"deny{(logged is null ? " (not logged)" : $" (oversight.GuardRefusal #{logged})")}: {reason}");
        return true;
    }

    /// <summary>A dotnet build/test/publish let through: the test run whose result may be stored is remembered with the tree it starts
    /// from. A fault is logged and only loses that record.</summary>
    private static void RememberTestRun(string tool, string input, JsonElement? toolInput, string? cwd, string? session, string? toolUseId, Action<Exception> log)
    {
        if (tool is not ("Bash" or "PowerShell")) return;
        try
        {
            var shell = Rules.ShellOf(tool);
            if (!RunProof.RunsDotnet(input, shell)) return;
            var before = !string.IsNullOrEmpty(toolUseId) && RunProof.TestCalls(input, shell, cwd) is [{ Unmatched: null } one] ? TreeState.Read(one.Top!) : null;
            var background = toolInput is { } ti && ti.TryGetProperty("run_in_background", out var b) && b.ValueKind == JsonValueKind.True;
            RunRecords.Remember(input, shell, cwd, session, background, toolUseId, before, TestRunsDir.Value);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { log(e); }
    }

    // ---- the replay emitter -------------------------------------------------------------------------------------------------

    private static int EmitBashReplay(string rowsFile, string? projectsDir, TextWriter output, TextWriter error)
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
        foreach (var row in rows)
        {
            var session = row["Session"]?.ToString();
            var matched = row["Matched"]?.ToString() ?? "";
            var whole = matched.Length < 400;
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
