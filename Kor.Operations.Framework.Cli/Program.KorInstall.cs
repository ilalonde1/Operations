using System.Text.Json;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): kor enforce refuses a kor install that would lose the checks (<see cref="KorInstallGuard"/>, which
/// states the rule and what it does not see). --only kor-install runs this guard alone (the replay); --installed-sha gives the
/// installed kor's commit, for a kor that is not the installed one (a replay, a worktree build; default: this kor's own version);
/// --no-log writes no row, nor does a payload without hook_event_name. Unlike the other guards here, a fault once an install is
/// recognised DENIES (KorInstallGuard.Decide returns it as a refusal); only a fault before that is logged and allows.
/// </summary>
public static partial class Program
{
    /// <summary>True when it answered (deny, and one GuardRefusal row).</summary>
    private static bool KorInstallRefusal(Options o, string tool, string input, string? cwd, string? session, string? hookEvent,
        TextWriter output, bool hook, BrainDb? board, Action<Exception> log)
    {
        KorInstallGuard.Refusal? r;
        try { r = KorInstallGuard.Decide(tool, input, cwd, o.Get("--installed-sha") ?? VersionText()); }
        catch (Exception e) { log(e); return false; }
        if (r is null) return false;
        if (o.Get("--no-log") is null && !string.IsNullOrEmpty(hookEvent))
            LogCwdGuardRefusal(KorInstallGuard.GuardName, r.Rule, $"{tool}: {Clip(r.Why, 380)}", session, cwd, board, log);
        var reason = KorInstallGuard.Says(r);
        output.WriteLine(hook
            ? JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "deny", permissionDecisionReason = reason } })
            : "deny: " + reason);
        return true;
    }
}
