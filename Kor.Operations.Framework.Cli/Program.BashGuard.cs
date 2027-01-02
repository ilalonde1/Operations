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
}
