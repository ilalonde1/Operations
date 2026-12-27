using System.Text.Json;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): kor enforce refuses a commit or push that runs after a failed step, and a kor_review of HEAD
/// (<see cref="CommitProofGuard"/>, which states the rules and what it does not see); row 10474: a kor_review per commit (R5,
/// CommitProofGuard.Once.cs). All three in every module's sessions since row 10824 (R3/R4 were Framework only until then); the
/// module argument is kept for the callers. --only commit-proof runs this guard alone (the replay);
/// --no-log writes no row, nor does a payload without hook_event_name. A fault in deciding is logged and allows; so is R5's git or
/// board read failing (with an override too: the failure is logged, never an override row). R5's override is allowed, and logged as
/// its own row ('R5 OVERRIDE (allowed)') only when R5 would have refused without it.
/// </summary>
public static partial class Program
{
    /// <summary>Test seam: R5's git, board and clock (null = live: git, the Board login - the caller's board when it has one - and now).</summary>
    internal static readonly AsyncLocal<CommitProofGuard.ReviewWorld?> CommitProofWorld = new();

    /// <summary>True when it answered (deny, and one GuardRefusal row).</summary>
    private static bool CommitProofRefusal(Options o, string module, string tool, string input, string? cwd, string? session, string? hookEvent,
        TextWriter output, bool hook, BrainDb? board, Action<Exception> log, string? transcript = null)
    {
        CommitProofGuard.Refusal? r = null;
        var logs = o.Get("--no-log") is null && !string.IsNullOrEmpty(hookEvent);
        try { r = CommitProofGuard.Decide(tool, input, cwd, CommitProofWorld.Value); }   // R3, R4: every module (row 10824)
        catch (Exception e) { log(e); return false; }
        if (r is null)
        {
            CommitProofGuard.Once? once;
            // the transcript is the caller's OWN (kor enforce passes StallTranscript.PathFor: a worker's subagents/ file); a test seam
            // that fakes no ShellCalls still reads it, so the hook path is tested end to end (review 7279)
            var seam = CommitProofWorld.Value;
            if (seam is { ShellCalls: null } && !string.IsNullOrEmpty(transcript))
                seam = seam with { ShellCalls = since => Capture.TurnCapture.ShellCallsSince(transcript, since) };
            try { once = CommitProofGuard.ReviewOnce(tool, input, cwd, seam ?? CommitProofGuard.ReviewWorld.Live(board is null ? null : s => BoardTimeGuard.ReadRows(board, s), transcript)); }
            catch (Exception e) { log(e); return false; }
            // D9 GA item 4: a lead's decision that let a third review run is logged under its own rule (its text opens with the
            // line, so the next review of that line counts from it)
            if (once?.Decision is { } decision && logs)
                LogCwdGuardRefusal(CommitProofGuard.GuardName, CommitProofGuard.DecisionRule, $"{tool}: {Clip(decision, 380)}", session, cwd, board, log);
            if (once?.Override is { } why)
            {
                if (logs) LogCwdGuardRefusal(CommitProofGuard.GuardName, CommitProofGuard.OverrideRule, $"{tool}: {Clip(why, 380)}", session, cwd, board, log);
                return false;
            }
            r = once?.Refusal;
        }
        if (r is null) return false;
        if (logs) LogCwdGuardRefusal(CommitProofGuard.GuardName, r.Rule, $"{tool}: {Clip(r.Why, 380)}", session, cwd, board, log);
        var reason = CommitProofGuard.Says(r);
        output.WriteLine(hook
            ? JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "deny", permissionDecisionReason = reason } })
            : "deny: " + reason);
        return true;
    }
}
