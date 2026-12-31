using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.PlanReview;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// IAN'S PLAN step 6 (Ian 14 Dec, #153082): <c>kor plan-review</c>, Framework tools/plan_review_guard.py ported whole, the
/// SAME command surface and the SAME store:
///   kor plan-review --hook                                  PreToolUse (Agent|Bash|PowerShell|SendMessage), its own hook line
///   kor plan-review review &lt;file&gt; [--module M]              a fresh claude -p second reader; exit 0 GO, 3 CHANGE, 2 none, 4 already, 5 a board close whose pointers fail (no reviewer started)
///   kor plan-review accept &lt;file&gt; --because "..."            certify reviewed or edited text (8+ words)
///   kor plan-review replay &lt;transcripts|list.txt&gt; [--role R] [--full]   the Python's dry-run table, reads only
///   kor plan-review decide &lt;hook.jsonl&gt; [--role R]          decide() per emitted hook payload (no ledger, no log): the port's diff
///   kor plan-review --emit-hook &lt;transcripts|list.txt&gt; [--since ISO] [--oq]   hook JSON per Agent/Task/SendMessage call
///                                                           (and with --oq each Bash/PowerShell call naming oq.py)
/// Its OWN hook (not inside kor enforce) because enforce's matcher has no Agent/SendMessage (plan review note (a), 14 Dec).
/// Item 6's plan-step rule (row 9657, <see cref="Plan.PlanStepGate"/>) runs inside it for Framework-started sessions, after
/// Rules A-C and before the review, so a brief is edited once, then reviewed. --only plan-step|review runs one of the two
/// (tests); --no-log writes no oversight.GuardRefusal row; --project-dir stands in for CLAUDE_PROJECT_DIR.
/// A refusal is logged as the Python's guard_log did: Guard 'plan_review', Rule = the reason up to its first ':', Repo = the
/// cwd's repo folder name; nothing is written for a personal repo (its CLAUDE.md imports PersonalFramework/RULES.md).
/// Hook mode never fails the session: a fault in deciding is logged to the hook error log and allows.
/// </summary>
public static partial class Program
{
    public const string KorExe = "C:/KOR-Operations/kor/kor.exe";

    private static int PlanReviewVerb(Options o, Func<string?> stdin, TextWriter output, TextWriter error, bool hook, BrainDb? board, string hookErrorLog)
    {
        if (o.Get("--emit-hook") is { } emit) return EmitHook(emit, o.Get("--since"), output, error, o.Get("--oq") is not null);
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
            case "replay":
            {
                var files = o.Positional.Skip(2).ToList();
                if (files.Count == 0) throw new ArgumentException("plan-review replay needs <transcript.jsonl ...|list.txt>");
                return ReviewReplay.Replay(files, o.Get("--role"), o.Get("--full") is not null, output, s => RoleShow(s).Role);
            }
            case "decide":
                return DecideFile(o.Positional.ElementAtOrDefault(2) ?? throw new ArgumentException("plan-review decide needs <hook.jsonl>"), o.Get("--role"), output);
            case null when hook || o.Get("--dry-run") is not null:
                return PlanReviewHook(o, stdin, output, hook, board, hookErrorLog);
            default:
                throw new ArgumentException("plan-review takes --hook, review <file> [--module M], accept <file> --because \"...\", replay <transcripts>, decide <hook.jsonl> or --emit-hook <transcripts>");
        }
    }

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
        var me = Environment.GetEnvironmentVariable("CLAUDE_CODE_SESSION_ID") is { Length: > 0 } s ? s : null;
        var only = o.Get("--only");
        void Log(Exception e) => LogHookError(hookErrorLog, o, e);
        PlanReviewGate.Decision d;
        try
        {
            var look = new PlanReviewGate.Lookups
            {
                RoleOf = () => me is null ? null : RoleShow(me).Role,
                PlanStep = (tool, input) => only == "review" ? null : PlanStepRefusal(o, tool, input, cwd, hookSession, board, Log),
            };
            if (only == "plan-step")
            {
                var tool = Str(payload, "tool_name") ?? "";
                var input = payload.TryGetProperty("tool_input", out var ti) ? ti : default;
                d = new PlanReviewGate.Decision(tool is "Agent" or "Task" or "SendMessage" ? PlanStepRefusal(o, tool, input, cwd, hookSession, board, Log) : null);
            }
            else d = PlanReviewGate.Decide(payload, look);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Log(e);
            if (!hook) output.WriteLine($"allow: plan-review could not decide - {OneLine(e.Message)} (logged)");
            return 0;
        }
        if (d.Reason is not null)
        {
            // a plan-step refusal is logged by PlanStepRefusal under its own guard name
            if (o.Get("--no-log") is null && !d.Reason.StartsWith("kor plan-review plan-step", StringComparison.Ordinal))
                LogPlanReviewRefusal(d.Reason, hookSession, cwd, board, Log);
            output.WriteLine(hook
                ? JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "deny", permissionDecisionReason = d.Reason } })
                : "deny: " + d.Reason);
            return 0;
        }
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

    /// <summary>A session's role and where it is read from (<see cref="BrainStore.RoleOf"/>, else its start folder), or (null, null) when it
    /// cannot be read.</summary>
    internal static (string? Role, string? Source) RoleShow(string? session)
    {
        if (!BrainStore.ValidSession(session)) return (null, null);
        try
        {
            var (stored, start) = BrainDb.Read3s(d => (BrainStore.RoleOf(d, session!), BrainStore.StartFolder(d, session!)));
            var role = stored?.Name ?? BrainStore.DefaultRole(start) ?? "none";
            var source = stored?.Source ?? (start is null ? "origin unknown; no role event" : "session start " + start);
            var m = Regex.Match(role, "^[A-Za-z-]+");
            return m.Success ? (m.Value.ToLowerInvariant(), source.Trim()) : (null, null);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return (null, null); }
    }

    /// <summary>decide(): one line per hook payload in a JSONL file (no ledger, no log, no assign lookup, the given role).</summary>
    private static int DecideFile(string file, string? role, TextWriter output)
    {
        int n = 0, denied = 0;
        foreach (var line in File.ReadLines(file))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            JsonElement p;
            try { using var doc = JsonDocument.Parse(line); p = doc.RootElement.Clone(); } catch (JsonException) { continue; }
            string? why;
            try { why = PlanReviewGate.Decide(p, new PlanReviewGate.Lookups { RoleOf = () => role, Ledger = false }).Reason; }
            catch (Exception e) when (e is not OutOfMemoryException) { why = "ERROR " + e.GetType().Name + ": " + e.Message; }
            n++;
            if (why is not null) denied++;
            output.WriteLine($"{Str(p, "tool_use_id")} | {Str(p, "tool_name")} | {(why is null ? "allow" : "deny")} | {Py.Head(Py.Collapse(why ?? ""), 100)}");
        }
        output.WriteLine($"decide: {n} payload(s), {denied} denied");
        return 0;
    }
}
