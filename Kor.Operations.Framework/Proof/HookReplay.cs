using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Records;

namespace Kor.Operations.Framework.Proof;

/// <summary>
/// Hook protocol adapter. The command, JSON pointer of its settings entry and guard identity form one mechanism.
/// Only audited replay profiles may execute; unknown live-state dependencies refuse before starting a process.
/// Installed hooks without the no-log/fixture protocol refuse; a development build never substitutes for them.
/// </summary>
public static class HookReplay
{
    public const string Protocol = "kor-hook-replay/v1";
    public static string Mechanism(string command, string setting, string guard) => command + "\n" + setting + "\n" + guard;

    public static string? RefusalIdentity(string ev, string output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        using var doc = JsonDocument.Parse(output);
        var root = doc.RootElement;
        if (ev == "PreToolUse")
        {
            if (!root.TryGetProperty("hookSpecificOutput", out var protocol))
                throw new RecordRefusedException("hook returned no recognized decision protocol");
            if (protocol.TryGetProperty("permissionDecision", out var permission) && permission.GetString() is not ("deny" or "allow"))
                throw new RecordRefusedException("manual or unknown permission decision cannot prove allow");
            if (!protocol.TryGetProperty("permissionDecision", out _) && !protocol.TryGetProperty("additionalContext", out _) && !protocol.TryGetProperty("updatedInput", out _))
                throw new RecordRefusedException("hook returned no recognized allow payload");
        }
        else if (ev == "Stop" && (!root.TryGetProperty("decision", out var stop) || stop.GetString() != "block"))
            throw new RecordRefusedException("unknown Stop decision");
        string? reason = null;
        if (ev == "PreToolUse" && root.TryGetProperty("hookSpecificOutput", out var h) &&
            h.TryGetProperty("permissionDecision", out var d) && d.GetString() == "deny")
            reason = h.GetProperty("permissionDecisionReason").GetString();
        if (ev == "Stop" && root.TryGetProperty("decision", out var s) && s.GetString() == "block")
            reason = root.GetProperty("reason").GetString();
        if (reason is null) return null;
        if (Regex.IsMatch(reason, @"(?i)coordinator[ -]role")) return "coordinator-role";
        if (Regex.IsMatch(reason, @"(?i)kor[ -]whole") && Regex.IsMatch(reason, @"\bW3\b")) return "kor-whole/W3";
        if (reason.Contains("piped without pipefail", StringComparison.OrdinalIgnoreCase)) return "bash/rule-8";
        throw new RecordRefusedException("hook refused under a different or unsupported guard: " + reason);
    }

    public static void RequireFixture(string guard, string? fixture)
    {
        if (guard is not ("bash/rule-8" or "kor-whole/W3" or "coordinator-role"))
            throw new RecordRefusedException("unsupported replay guard; live state has no audited fixture adapter");
        if (fixture is null) throw new RecordRefusedException(guard + " requires its recorded state fixture");
        using var d = JsonDocument.Parse(fixture);
        var r = d.RootElement;
        if (!r.TryGetProperty("guard", out var declared) || declared.GetString() != guard)
            throw new RecordRefusedException("fixture belongs to another guard");
        if (!r.TryGetProperty("schema", out var schema) || schema.GetString() != Protocol)
            throw new RecordRefusedException("unsupported replay fixture schema");
        if (guard == "bash/rule-8" && (!r.TryGetProperty("processes", out var p) || p.ValueKind != JsonValueKind.Array))
            throw new RecordRefusedException("bash rule-8 requires the KOR_GUARD_PROCS process fixture, including for GOOD");
        if (guard == "coordinator-role" && (!r.TryGetProperty("role", out _) || !r.TryGetProperty("checks", out _) || !r.TryGetProperty("atUtc", out _)))
            throw new RecordRefusedException("coordinator-role requires role, live checks and clock fixtures");
        if (guard == "kor-whole/W3" && (!r.TryGetProperty("compactSettings", out _) || !r.TryGetProperty("atUtc", out _)))
            throw new RecordRefusedException("kor context requires compact settings and clock fixtures");
    }

    public static void VerifyFiles(string filesJson)
    {
        var files = JsonSerializer.Deserialize<Dictionary<string, string>>(filesJson);
        if (files is null || files.Count == 0) throw new RecordRefusedException("receipt has no installed files");
        foreach (var f in files)
            if (!Path.IsPathFullyQualified(f.Key) || !File.Exists(f.Key) || CloseProof.FileHash(f.Key) != f.Value)
                throw new RecordRefusedException("installed bytes or settings changed: " + f.Key);
    }

    public sealed record Decision(string Outcome, string? Guard, string InputSha256, string TranscriptSha256, string FixtureSha256, string Output);
    public sealed record Prepared(string Event, string Tool, string Input, string Transcript, string Session, string Cwd);

    public static Prepared Prepare(string moment, string ev, string scratch)
    {
        if (ev is not ("PreToolUse" or "Stop")) throw new RecordRefusedException("replay supports PreToolUse and Stop decisions only");
        var (path, line) = CloseProof.ParseMoment(moment);
        var lines = File.ReadAllLines(path);
        if (line > lines.Length) throw new RecordRefusedException("transcript line missing");
        using var doc = JsonDocument.Parse(lines[line - 1]);
        var r = doc.RootElement;
        if (r.TryGetProperty("isSidechain", out var side) && side.ValueKind == JsonValueKind.True || r.TryGetProperty("agentId", out _))
            throw new RecordRefusedException("replay needs a main-thread moment");
        var session = r.GetProperty("sessionId").GetString() ?? throw new RecordRefusedException("moment has no session id");
        var cwd = r.GetProperty("cwd").GetString() ?? throw new RecordRefusedException("moment has no cwd");
        var content = r.GetProperty("message").GetProperty("content");
        var calls = content.EnumerateArray().Where(b => b.TryGetProperty("type", out var t) && t.GetString() == "tool_use").ToArray();
        if (ev == "PreToolUse" && calls.Length != 1) throw new RecordRefusedException("moment must contain exactly one tool call");
        var tool = ev == "Stop" ? "" : calls[0].GetProperty("name").GetString()!;
        var cut = Path.Combine(scratch, Guid.NewGuid().ToString("N") + ".jsonl");
        // A PreToolUse call has not executed: include the selected line's narration but no later tool result.
        File.WriteAllText(cut, string.Join("\n", lines.Take(line)) + "\n", new UTF8Encoding(false));
        var input = JsonSerializer.Serialize(new { hook_event_name = ev, tool_name = tool,
            tool_input = ev == "Stop" ? JsonSerializer.SerializeToElement(new { }) : calls[0].GetProperty("input"),
            session_id = session, cwd, transcript_path = cut, stop_hook_active = false });
        return new Prepared(ev, tool, input, cut, session, cwd);
    }

    public static (string Command, string Event, string Matcher) Wired(string settings, string pointer)
    {
        var parts = pointer.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5 || parts[0] != "hooks" || parts[3] != "hooks" ||
            !int.TryParse(parts[2], out var group) || !int.TryParse(parts[4], out var hook))
            throw new RecordRefusedException("settings identity is /hooks/<event>/<group>/hooks/<hook>");
        var root = JsonNode.Parse(settings)!;
        var g = root["hooks"]?[parts[1]]?[group] ?? throw new RecordRefusedException("settings entry missing");
        var h = g["hooks"]?[hook] ?? throw new RecordRefusedException("settings hook missing");
        return (h["command"]!.GetValue<string>(), parts[1], g["matcher"]?.GetValue<string>() ?? "*");
    }

    public static Decision Run(string settingsPath, string pointer, string guard, string moment, string fixture, TimeSpan timeout)
    {
        RequireFixture(guard, fixture);
        var settings = File.ReadAllText(settingsPath);
        var wired = Wired(settings, pointer);
        var args = IssueCheck.SplitArgs(wired.Command);
        if (args.Count == 0) throw new RecordRefusedException("empty installed command");
        var scratch = Path.Combine(Path.GetTempPath(), "kor-hook-replay-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            var p = Prepare(moment, wired.Event, scratch);
            if (p.Event == "PreToolUse" && wired.Matcher != "*" && !Regex.IsMatch(p.Tool, "^(?:" + wired.Matcher + ")$"))
                throw new RecordRefusedException("settings matcher does not wire this moment's tool");
            var env = new Dictionary<string,string> { ["TEMP"] = scratch, ["TMP"] = scratch, ["LOCALAPPDATA"] = scratch,
                ["KOR_PROOF_REPLAY"] = "1", ["KOR_PROOF_REPLAY_FIXTURE"] = Path.Combine(scratch, "fixture.json") };
            File.WriteAllText(env["KOR_PROOF_REPLAY_FIXTURE"], fixture);
            // Nonempty invalid values prevent both process-environment and registry credential fallback BEFORE connecting.
            foreach (var name in new[] { "KOR_ENGINEERINGTOOLS_STANDARDSDB", "KORBRAIN_SQL", "KOR_OPPORTUNITIES_OPPORTUNITIESDB", "KOR_PROOF_SQL", "KOR_PROOF_APPROVAL_SQL" })
                env[name] = "REPLAY-NO-DATABASE";
            if (guard == "bash/rule-8")
            {
                using var f = JsonDocument.Parse(fixture);
                env["KOR_GUARD_PROCS"] = Path.Combine(scratch, "processes.json");
                File.WriteAllText(env["KOR_GUARD_PROCS"], f.RootElement.GetProperty("processes").GetRawText());
                env["KOR_GUARD_SLOT"] = Path.Combine(scratch, "absent-slot");
                // The installed Python imports guard_log. Refuse older versions, which have no no-log contract.
                var script = args.FirstOrDefault(a => a.EndsWith("claude_bash_guard.py", StringComparison.OrdinalIgnoreCase));
                if (script is null || !File.ReadAllText(script).Contains("KOR_PROOF_REPLAY", StringComparison.Ordinal))
                    throw new RecordRefusedException("installed bash guard lacks the replay no-log protocol; install the reviewed change before replay");
            }
            else
            {
                var cap = IssueCheck.RunProcess(args[0], new[] { "--proof-replay-capabilities" }, p.Cwd, timeout, null, env);
                if (cap is not { Exit: 0 } || cap.Value.Output.Trim() != Protocol)
                    throw new RecordRefusedException("installed kor lacks the replay no-log/fixture protocol; install the reviewed change before replay");
            }
            var result = IssueCheck.RunProcess(args[0], args.Skip(1).ToArray(), p.Cwd, timeout, p.Input, env);
            if (result is not { Exit: 0 }) throw new RecordRefusedException("hook failed or timed out; no decision inferred");
            var identity = RefusalIdentity(p.Event, result.Value.Output);
            if (identity is not null && identity != guard) throw new RecordRefusedException("different guard refused this moment");
            return new Decision(identity is null ? "allowed" : "refused", identity, CloseProof.Hash(Encoding.UTF8.GetBytes(p.Input)),
                CloseProof.FileHash(p.Transcript), CloseProof.Hash(Encoding.UTF8.GetBytes(fixture)), result.Value.Output);
        }
        finally { Directory.Delete(scratch, true); }
    }
}
