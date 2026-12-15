using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): Operations tools/claude_run_sample_guard.py ported, the SAMPLE-FIRST STOP rule only
/// (<see cref="RunSampleGuard"/>, which states what it covers and the shell writes it does not). kor enforce --hook on Write |
/// Edit | MultiEdit | NotebookEdit; --only run-sample runs this guard alone (the replay); --no-log writes no row. A refusal is
/// logged as the Python's guard_log did: only for a payload carrying hook_event_name, Guard 'run-sample', Rule = the reason's
/// first 200 characters, Matched = the reason, Repo = the cwd's repo folder, nothing for a personal repo. The lift is read
/// only after a refusal is decided.
/// </summary>
public static partial class Program
{
    /// <summary>True when it answered (deny). A fault in deciding allows; a fault reading the lift does not lift.</summary>
    private static bool RunSampleRefusal(Options o, string tool, JsonElement? toolInput, string? cwd, string? session, string? transcript,
        string? hookEvent, TextWriter output, bool hook, BrainDb? db, BrainDb? board, Action<Exception> log)
    {
        if (!RunSampleGuard.Tools.Contains(tool)) return false;
        var why = RunSampleGuard.Decide(tool, toolInput);
        if (why is null) return false;
        if (RunSampleGuard.Approved(session, DateTimeOffset.UtcNow, db, transcript, o.Get("--cache-dir"), o.Get("--projects-dir"), log))
        {
            if (!hook) output.WriteLine($"allow: {RunSampleGuard.Approval} typed by Ian in this session within 12 hours lifts: {why}");
            return false;
        }
        if (o.Get("--no-log") is null && !string.IsNullOrEmpty(hookEvent))
            LogCwdGuardRefusal(RunSampleGuard.GuardName, why.Length <= 200 ? why : why[..200], why, session, cwd, board, log);
        var reason = RunSampleGuard.Says(why);
        output.WriteLine(hook
            ? JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "deny", permissionDecisionReason = reason } })
            : "deny: " + reason);
        return true;
    }
}
