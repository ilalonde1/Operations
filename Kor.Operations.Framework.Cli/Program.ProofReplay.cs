using System.Text.Json;
using Kor.Operations.Framework.Context;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Proof;
using Kor.Operations.Framework.Records;
using Kor.Operations.Framework.Whole;

namespace Kor.Operations.Framework.Cli;

public static partial class Program
{
    // Explicit no-log entry BEFORE any cache/DB/clock access. Same decision functions, supplied state.
    // Unknown commands and profiles refuse; replay must never fall through to live hook execution.
    private static int ReplayInstalledHook(Options o, Func<string?> stdin, TextWriter output)
    {
        var fixture = File.ReadAllText(Environment.GetEnvironmentVariable("KOR_PROOF_REPLAY_FIXTURE")
            ?? throw new RecordRefusedException("replay fixture missing"));
        using var f = JsonDocument.Parse(fixture);
        var guard = f.RootElement.GetProperty("guard").GetString()!;
        HookReplay.RequireFixture(guard, fixture);
        var raw = stdin() ?? throw new RecordRefusedException("replay input missing");
        using var d = JsonDocument.Parse(raw);
        var r = d.RootElement;
        var ev = Str(r, "hook_event_name");
        var tool = Str(r, "tool_name");
        var cwd = Str(r, "cwd");
        var path = Str(r, "transcript_path")!;
        var input = r.GetProperty("tool_input");
        string? reason;
        if (guard == "coordinator-role" && o.Positional[0] == "enforce" && ev == "PreToolUse")
        {
            // Nonempty DB checks require their own replay profile: never silently ignore them.
            if (f.RootElement.GetProperty("checks").GetArrayLength() != 0)
                throw new RecordRefusedException("coordinator replay currently requires an explicitly empty live-check fixture");
            if (f.RootElement.TryGetProperty("approval", out var approval) && approval.ValueKind != JsonValueKind.Null)
                throw new RecordRefusedException("coordinator approval replay is not supported");
            var role = f.RootElement.GetProperty("role");
            var verdict = CoordinatorRoleGuard.Evaluate(raw, role.ValueKind == JsonValueKind.Null ? null : role.GetString(),
                f.RootElement.GetProperty("startFolder").GetString());
            reason = verdict.Refuse ? CoordinatorRoleGuard.Says(verdict) : null;
        }
        else if (guard == "kor-whole/W3" && o.Positional[0] == "context" && ev is "PreToolUse" or "Stop")
        {
            var compact = f.RootElement.GetProperty("compactSettings").Deserialize<CompactSettings>()
                ?? throw new RecordRefusedException("compact settings fixture missing");
            var context = ContextTranscript.ReadFile(path, compact);
            if (ev == "PreToolUse")
            {
                var contextDecision = ContextGuard.Decide(context, tool!, ContextGuard.TextOf(tool!, input), null, false, o.Get("--module"), compact);
                if (contextDecision.Deny) throw new RecordRefusedException("another guard (kor-context) decides this moment");
            }
            else if (ContextGuard.DecideStop(context, false, false, o.Get("--module"), compact).Deny)
                throw new RecordRefusedException("another guard (kor-context) blocks this Stop moment");
            if (tool == "Read") throw new RecordRefusedException("file-size state for the context Read guard is not replayable by this profile");
            var ledger = new WholeLedger();
            foreach (var item in WholeTranscript.ReadTail(path)) ledger.Add(item);
            string? ReadFixture(string name) => f.RootElement.TryGetProperty("sqlFiles", out var files) && files.TryGetProperty(name, out var file)
                ? file.GetString() : throw new RecordRefusedException("SQL file read requires its recorded contents: " + name);
            var door = ev == "Stop" ? new WholeGate.Door(WholeGate.DoorKind.Reply, ledger.TurnText, true, false, false)
                : WholeGate.DoorOf(tool!, WholeTranscript.InputOf(tool!, input), Str(input, "file_path"), ReadFixture);
            if (ev != "Stop") door = door with { Text = ledger.Narration + "\n" + door.Text };
            var verdict = ledger.Decide(door);
            reason = verdict.Refuse ? verdict.Reason : null;
        }
        else throw new RecordRefusedException("wired command does not support this replay profile");
        if (reason is not null) output.WriteLine(WholeJson(ev, reason));
        return 0;
    }
}
