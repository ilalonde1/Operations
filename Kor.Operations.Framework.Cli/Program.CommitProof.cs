using System.Text.Json;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): kor enforce refuses a commit or push that runs after a failed step, and a kor_review of HEAD
/// (<see cref="CommitProofGuard"/>, which states the rules, the Framework-only scope and what it does not see). --only commit-proof
/// runs this guard alone (the replay); --no-log writes no row, nor does a payload without hook_event_name. A fault in deciding is
/// logged and allows.
/// </summary>
public static partial class Program
{
    /// <summary>True when it answered (deny, and one GuardRefusal row).</summary>
    private static bool CommitProofRefusal(Options o, string module, string tool, string input, string? cwd, string? session, string? hookEvent,
        TextWriter output, bool hook, BrainDb? board, Action<Exception> log)
    {
        if (!module.Equals(CommitProofGuard.Module, StringComparison.OrdinalIgnoreCase)) return false;
        CommitProofGuard.Refusal? r;
        try { r = CommitProofGuard.Decide(tool, input, cwd); }
        catch (Exception e) { log(e); return false; }
        if (r is null) return false;
        if (o.Get("--no-log") is null && !string.IsNullOrEmpty(hookEvent))
            LogCwdGuardRefusal(CommitProofGuard.GuardName, r.Rule, $"{tool}: {Clip(r.Why, 380)}", session, cwd, board, log);
        var reason = CommitProofGuard.Says(r);
        output.WriteLine(hook
            ? JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "deny", permissionDecisionReason = reason } })
            : "deny: " + reason);
        return true;
    }
}
