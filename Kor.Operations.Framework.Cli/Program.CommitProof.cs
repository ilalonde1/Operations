using System.Text.Json;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): kor enforce refuses a commit or push that runs after a failed step, and a kor_review of HEAD
/// (<see cref="CommitProofGuard"/>, which states the rules, the Framework-only scope of R3/R4 and what it does not see); row 10474:
/// in every module, a kor_review per commit (R5, CommitProofGuard.Once.cs). --only commit-proof runs this guard alone (the replay);
/// --no-log writes no row, nor does a payload without hook_event_name. A fault in deciding is logged and allows; so is R5's git or
/// board read failing. R5's override is allowed and logged as its own row ('R5 OVERRIDE (allowed)').
/// </summary>
public static partial class Program
{
    /// <summary>Test seam: R5's git, board and clock (null = live: git, the Board login - the caller's board when it has one - and now).</summary>
    internal static readonly AsyncLocal<CommitProofGuard.ReviewWorld?> CommitProofWorld = new();

    /// <summary>True when it answered (deny, and one GuardRefusal row).</summary>
    private static bool CommitProofRefusal(Options o, string module, string tool, string input, string? cwd, string? session, string? hookEvent,
        TextWriter output, bool hook, BrainDb? board, Action<Exception> log)
    {
        CommitProofGuard.Refusal? r = null;
        var logs = o.Get("--no-log") is null && !string.IsNullOrEmpty(hookEvent);
        if (module.Equals(CommitProofGuard.Module, StringComparison.OrdinalIgnoreCase))
        {
            try { r = CommitProofGuard.Decide(tool, input, cwd); }
            catch (Exception e) { log(e); return false; }
        }
        if (r is null)
        {
            CommitProofGuard.Once? once;
            try { once = CommitProofGuard.ReviewOnce(tool, input, cwd, CommitProofWorld.Value ?? CommitProofGuard.ReviewWorld.Live(board is null ? null : BoardRows(board))); }
            catch (Exception e) { log(e); return false; }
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

    /// <summary>A board reader on the caller's own connection (its transaction, so a test's rolled-back rows are seen).</summary>
    private static BoardTimeGuard.BoardReader BoardRows(BrainDb board) => select =>
    {
        using var c = board.Command(select, 10);
        using var rd = c.ExecuteReader();
        var rows = new List<IReadOnlyDictionary<string, object?>>();
        while (rd.Read())
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (var i = 0; i < rd.FieldCount; i++) row[rd.GetName(i)] = rd.IsDBNull(i) ? null : rd.GetValue(i);
            rows.Add(row);
        }
        return rows;
    };
}
