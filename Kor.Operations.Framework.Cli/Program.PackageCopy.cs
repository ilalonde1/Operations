using System.Text.Json;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.Cli;

/// <summary>Board row 2136: kor enforce refuses a package copy with no gate pass (<see cref="PackageCopyGuard"/>, which states the
/// rule and what it does not see). A fault while looking for such a copy is logged and allows; once one is found, a fault refuses.
/// Until the Drafter's live event exists the call goes through with a warning. A refusal, a warning and a lift each write one
/// GuardRefusal row (not for a payload with no hook_event_name: a replay).</summary>
public static partial class Program
{
    /// <summary>True when it answered (deny).</summary>
    private static bool PackageCopyRefusal(Options o, string tool, string input, string? cwd, string? session, string? transcript, string? hookEvent, TextWriter output, bool hook,
        BrainDb? db, BrainDb? board, Action<Exception> log, Action<string> warn)
    {
        IReadOnlyList<PackageCopyGuard.Leaving> leaving;
        try { leaving = PackageCopyGuard.Find(tool, input, cwd); }
        catch (Exception e) { log(e); return false; }
        var until = DateTime.UtcNow + PackageCopyGuard.HashLimit;
        PackageCopyGuard.StoreAnswer Ask(string? sha, string? folder) =>
            db is not null ? PackageCopyGuard.Ask(db, sha, folder) : BrainDb.Read3s(d => PackageCopyGuard.Ask(d, sha, folder));
        foreach (var copy in leaving)
        {
            if (PackageCopyGuard.Judge(copy, Ask, until - DateTime.UtcNow) is not { } r) continue;
            void Row(string what) { if (!string.IsNullOrEmpty(hookEvent)) LogCwdGuardRefusal(PackageCopyGuard.GuardName, PackageCopyGuard.RuleName,
                $"{tool}: {what}: {copy.Job} {copy.Package}: {Clip(r.Why, 300)}", session, cwd, board, log); }
            var says = PackageCopyGuard.Says(r);
            if (!r.Live)
            {
                Row("warned");
                warn("WARN (not refused yet: the Drafter's SAFE gate is not live) " + says);
                continue;
            }
            if (PackageCopyGuard.Approved(copy, session, DateTimeOffset.UtcNow, db, transcript, o.Get("--cache-dir") ?? CheckCache.DefaultDir, log))
            {
                Row("lifted by Ian's typed line");
                continue;
            }
            Row("refused");
            output.WriteLine(hook
                ? JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "deny", permissionDecisionReason = says } })
                : "deny: " + says);
            return true;
        }
        return false;
    }
}
