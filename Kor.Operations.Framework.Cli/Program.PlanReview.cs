using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Enroll;
using Kor.Operations.Framework.PlanReview;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// <c>kor plan-review</c>: one plan review by a fresh reader before work starts (Ian, #168665; first ported from Framework
/// tools/plan_review_guard.py on 14 Dec, #153082, and the SAME store):
///   kor plan-review --hook                                  PreToolUse on Agent (<see cref="PlanReviewGate"/>) and on a lead's own changes (<see cref="WriteLock"/>)
///   kor plan-review list &lt;file&gt;                         keep a job's list for Ian's ok (<see cref="JobList"/>) and count its sources (<see cref="Sources"/>); exit 0 kept, 2 refused
///   kor plan-review review &lt;file&gt; [--module M]              a fresh claude -p second reader; exit 0 GO, 3 CHANGE, 2 none
///   kor plan-review accept &lt;file&gt; --because "..."            certify reviewed or edited text (8+ words)
/// --no-log writes no oversight.GuardRefusal row.
/// A refusal is logged as the Python's guard_log did: Guard 'plan_review', Rule = the reason up to its first ':', Repo = the
/// cwd's repo folder name; nothing is written for a personal repo (its CLAUDE.md imports PersonalFramework/RULES.md).
/// Hook mode never fails the session: a fault in deciding, or one over <see cref="PlanReviewLimit"/>, is logged. A list that waits for his ok, or for its sources to be read, then stays shut; any other call goes
/// through, and the session is told it was not looked at.
/// </summary>
public static partial class Program
{
    public const string KorExe = "C:/KOR-Operations/kor/kor.exe";

    private static int PlanReviewVerb(Options o, Func<string?> stdin, TextWriter output, bool hook, BrainDb? board, string hookErrorLog)
    {
        var verb = o.Positional.ElementAtOrDefault(1);
        switch (verb)
        {
            case "review":
            {
                var file = o.Positional.ElementAtOrDefault(2) ?? throw new ArgumentException("plan-review review needs <file>");
                return Reviewer.Review(file, o.Get("--module") ?? "Framework", output, Environment.ProcessPath ?? KorExe);
            }
            case "accept":
            {
                var file = o.Positional.ElementAtOrDefault(2) ?? throw new ArgumentException("plan-review accept needs <file> --because \"...\"");
                return Reviewer.Accept(file, o.Get("--because") ?? "", output);
            }
            case "list":
                return JobList.Put(o.Positional.ElementAtOrDefault(2) ?? throw new ArgumentException("plan-review list needs <file>"), output);
            case null when hook || o.Get("--dry-run") is not null:
                return PlanReviewHook(o, stdin, output, hook, board, hookErrorLog);
            default:
                throw new ArgumentException("plan-review takes --hook, list <file>, review <file> [--module M] or accept <file> --because \"...\"");
        }
    }

    /// <summary>Inside the 20 s its settings line gives it.</summary>
    private static readonly TimeSpan PlanReviewLimit = TimeSpan.FromSeconds(10);

    private static int PlanReviewHook(Options o, Func<string?> stdin, TextWriter output, bool hook, BrainDb? board, string hookErrorLog)
    {
        var raw = stdin();
        if (string.IsNullOrWhiteSpace(raw)) { if (!hook) output.WriteLine("allow: no hook input"); return 0; }
        JsonElement payload;
        try { using var doc = JsonDocument.Parse(raw); payload = doc.RootElement.Clone(); }
        catch (JsonException) { if (!hook) output.WriteLine("allow: the input is not JSON"); return 0; }
        if (payload.ValueKind != JsonValueKind.Object) { if (!hook) output.WriteLine("allow: the input is not a JSON object"); return 0; }
        var cwd = Str(payload, "cwd");
        var hookSession = Str(payload, "session_id");
        void Log(Exception e) => LogHookError(hookErrorLog, o, e);
        string? reason;
        try
        {
            var look = Task.Run(() => PlanReviewGate.Decide(payload, facts: WriteLock.Live(o.Get("--sandbox"))));
            reason = look.Wait(PlanReviewLimit) ? look.Result : throw new TimeoutException($"over {PlanReviewLimit.TotalSeconds:0} s");
        }
        catch (Exception thrown) when (thrown is not OutOfMemoryException)
        {
            var e = thrown is AggregateException { InnerException: { } inner } ? inner : thrown;
            Log(e);
            // a list without his ok, or with sources unread, stays shut; else the call goes through, and the session is told it was not looked at
            if ((reason = WriteLock.WhenItCannotLook(payload)) is null && hook) output.WriteLine(PreToolEntry.NoticeJson(PreToolEntry.ToolEvent, $"kor plan-review let this call through and it was NOT looked at: {OneLine(e.Message)} (logged). Whether the plan was passed, or Ian has typed ok, is not known."));
            if (reason is null && !hook) output.WriteLine($"allow: plan-review could not decide - {OneLine(e.Message)} (logged)");
            if (reason is null) return 0;
        }
        if (reason is not null)
        {
            if (o.Get("--no-log") is null)
                LogPlanReviewRefusal(reason, hookSession, cwd, board, Log);
            output.WriteLine(hook
                ? JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "deny", permissionDecisionReason = reason } })
                : "deny: " + reason);
            return 0;
        }
        // everything is read: Ian gets his one line from kor itself, and the session the same
        if (hook && !string.IsNullOrEmpty(hookSession) && Str(payload, "agent_id") is null or "" && JobList.Tell(hookSession) is { } line)
            output.WriteLine(JsonSerializer.Serialize(new { systemMessage = line, hookSpecificOutput = new { hookEventName = "PreToolUse", additionalContext = $"Sources: {line}. Say this line to Ian in your next reply." } }));
        if (!hook) output.WriteLine("allow");
        return 0;
    }

    private static readonly Regex PersonalImport = new(@"^@.*PersonalFramework/RULES\.md\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>guard_log.repo_root: the nearest folder at or above holding .git (a folder or a worktree's file).</summary>
    private static string? RepoRoot(string path)
    {
        var d = Path.GetFullPath(path);
        while (true)
        {
            if (Directory.Exists(Path.Combine(d, ".git")) || File.Exists(Path.Combine(d, ".git"))) return d;
            var up = Path.GetDirectoryName(d);
            if (up is null || up == d) return null;
            d = up;
        }
    }

    private static void LogPlanReviewRefusal(string reason, string? session, string? cwd, BrainDb? board, Action<Exception> log)
    {
        try
        {
            string? repo = null;
            if (!string.IsNullOrEmpty(cwd))
            {
                var root = RepoRoot(cwd) ?? Path.GetFullPath(cwd);
                var md = Path.Combine(root, "CLAUDE.md");
                if (File.Exists(md) && PersonalImport.IsMatch(File.ReadAllText(md))) return;   // row 9587: nothing to KorStandards
                repo = Path.GetFileName(root.TrimEnd('\\', '/'));
            }
            var rule = Py.Head(reason.Split(':')[0], 200);
            if (board is not null) CheckStore.LogGuardRefusal(board, PlanReviewGate.GuardName, rule, session, repo, "");
            else BrainDb.Use3s(KorStandardsConnection.Login.Board, b => CheckStore.LogGuardRefusal(b, PlanReviewGate.GuardName, rule, session, repo, ""));
        }
        catch (Exception e) { log(e); }   // the refusal stands whether or not it was logged
    }
}
