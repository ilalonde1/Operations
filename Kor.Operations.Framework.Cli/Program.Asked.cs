using System.Text.Json;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): Operations tools/claude_asked_guard.py ported, all five remote-action rules
/// (<see cref="AskedGuard"/>, which states its origin, what it covers, what passes and what it misses). kor enforce --hook on
/// Bash | PowerShell; --only asked joins bash (the personal folders run the two together); --no-log writes no
/// row. It reads the session's OWN transcript, the hook payload's transcript_path, and only when a rule matched. A refusal is
/// logged only for a payload carrying hook_event_name: Guard 'asked', Rule = the reason's first 200 characters, Matched = the
/// tool and the command's head, Repo = the cwd's repo folder; nothing for a personal repo. The Python logged nothing.
/// </summary>
public static partial class Program
{
    /// <summary>True when it answered (deny). A fault reading the transcript is a refusal, decided in the guard.</summary>
    private static bool AskedRefusal(Options o, string tool, string input, string? cwd, string? session, string? transcript,
        string? hookEvent, TextWriter output, bool hook, BrainDb? board, Action<Exception> log)
    {
        var reason = AskedGuard.Decide(tool, input, session, transcript, cwd, DateTimeOffset.UtcNow, log, out var passes);
        if (!hook && passes.Count > 0) output.WriteLine("asked passes: " + string.Join(", ", passes));
        if (reason is null) return false;
        if (o.Get("--no-log") is null && !string.IsNullOrEmpty(hookEvent))
            LogCwdGuardRefusal(AskedGuard.GuardName, Clip(reason, 200), $"{tool}: {Clip(input, 380)}", session, cwd, board, log);
        output.WriteLine(hook
            ? JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "deny", permissionDecisionReason = reason } })
            : "deny: " + reason);
        return true;
    }

    /// <summary>One GuardRefusal row as guard_log.record wrote it: Repo = the folder holding .git at or above the cwd; nothing
    /// for a personal repo (its CLAUDE.md imports PersonalFramework/RULES.md, row 9587). The refusal stands whether or not it
    /// was logged.</summary>
    private static void LogCwdGuardRefusal(string guard, string rule, string matched, string? session, string? cwd, BrainDb? board, Action<Exception> log)
    {
        try
        {
            string? repo = null;
            if (!string.IsNullOrEmpty(cwd))
            {
                var root = RepoRoot(cwd) ?? Path.GetFullPath(cwd);
                var md = Path.Combine(root, "CLAUDE.md");
                if (File.Exists(md) && PersonalImport.IsMatch(File.ReadAllText(md))) return;
                repo = Path.GetFileName(root.TrimEnd('\\', '/'));
            }
            if (board is not null) CheckStore.LogGuardRefusal(board, guard, rule, session, repo, matched);
            else BrainDb.Use3s(KorStandardsConnection.Login.Board, b => CheckStore.LogGuardRefusal(b, guard, rule, session, repo, matched));
        }
        catch (Exception e) { log(e); }
    }
}
