using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Kor.Operations.Framework.Plan;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// Plan review guard (G3 second reader + G4 read before acting; board rows 1310, 1311), the PreToolUse decision of
/// <c>kor plan-review --hook</c>: plan_review_guard.py's decide(), rule for rule, in its order.
/// Ian 14 Nov 2026: "this is supposed to also be the framework's function. It catches and refines your PLAN before you do
/// anything".
/// WHAT IT BLOCKS:
///  * Agent (not Explore / claude-code-guide / statusline-setup): a numbered Cost:/Budget: line and row 9648's time,
///    counted scope and progress (<see cref="ReviewRules.BriefShapeReason"/>); then Rule A (FIX ONCE), Rule B (FRESH
///    HELPER, per-session job ledger), Rule C (WHOLE CHECK FIRST); then item 6's plan step (Framework sessions only, the
///    caller's <c>planStep</c>); then PRODUCT RUN's Proves:/Cheaper proof:; then a VERDICT: GO stored for THIS EXACT TEXT -
///    or (D9 F1.1, 26 Dec) a hand-over: the prompt says 'your brief is &lt;file&gt;' for a .md/.txt file whose current text holds
///    a GO (that ONE file, <see cref="ReviewStore.DesignatedBrief"/>, D9 GA 27 Dec: no other GO'd file it names lends its GO),
///    its shape and its plan step read from prompt and brief together (the brief's Serves: line counts), and it adds no work of its
///    own (<see cref="ReviewRules.WrapperAddsWork"/>: it names the brief before any boundary line of its own, no time above
///    the brief's, no run count the brief lacks, no work word, board row or product run).
///  * SendMessage: ASSIGN FIRST (row 9153, a coordinator's message to a live session with no role event); Rule C on a long
///    order; item 6's plan step; a long (&gt;400 chars) order that STARTS work owes a GO review - unless it is a FOLLOW-UP
///    inside a job whose brief already holds a GO (row 10368, Ian #157387: to a helper this session launched on a GO'd
///    prompt, or naming a brief file whose text holds a GO; at most 2000 chars; no Cost:/Budget: number; no new board
///    row); a short order or a follow-up naming a product run owes Proves:/Cheaper proof:.
///  * Bash/PowerShell: oq.py -i &lt;file&gt; whose file inserts a board row needs a GO review of the file's text (<see cref="Oq"/>),
///    and (D9 rule 2) one whose file CLOSES a board row - State done or dropped - too (<see cref="CloseReview"/>);
///    a command that also runs plan-review accept is told to run the accept as its own call (D9 F1.6).
/// WHAT IT DOES NOT COVER (the Python's, unchanged): a short message that changes a helper's plan; a long order phrased
/// outside starts_work(); a helper addressed by a name; a plan put to Ian in chat; a board row written by another route;
/// a reviewer that says GO on a bad plan (the guard proves a second reader ran, not that it was right).
/// </summary>
public static class PlanReviewGate
{
    public const string GuardName = "plan_review";

    /// <summary>One judged call: the refusal (null = allow) and an allow-time warning.</summary>
    public sealed record Decision(string? Reason, string? Warning);

    /// <summary>The live lookups decide() makes; replay and tests pass stand-ins.</summary>
    public sealed class Lookups
    {
        /// <summary>session_role(): this session's role, or null (fails open).</summary>
        public Func<string?> RoleOf { get; init; } = () => null;
        /// <summary>unassigned_target(to): ("deny"|"warn", text) or null.</summary>
        public Func<string, (string Kind, string Text)?> Assign { get; init; } = _ => null;
        /// <summary>item 6's plan-step refusal for this call, or null (not a Framework session, or it names its step).</summary>
        public Func<string, JsonElement, string?> PlanStep { get; init; } = (_, _) => null;
        /// <summary>false: no job ledger read or written (replay).</summary>
        public bool Ledger { get; init; } = true;
        /// <summary>stored_verdict(text); replay may pass "no verdicts".</summary>
        public Func<string, string?> Verdict { get; init; } = ReviewStore.StoredVerdict;
        /// <summary>row 10368: (to, message, transcript_path, cwd) -> what shows the order's job brief holds a GO (a helper this
        /// session launched on a GO'd prompt, or a named brief file whose text holds a GO), or null.</summary>
        public Func<string, string, string?, string?, string?> GoBrief { get; init; } = ReviewStore.GoBriefOf;
    }

    private static string S(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString() ?? "", JsonValueKind.Null or JsonValueKind.False => "", _ => v.ToString() }
            : "";

    /// <summary>needs(): the PRODUCT RUN lines, then a VERDICT: GO stored for this exact text.</summary>
    public static string? Needs(string text, string what, Func<string, string?>? verdict = null)
    {
        var run = ReviewRules.RunReason(ReviewRules.ProductRunMissing(text), what);
        if (run is not null) return run;
        var v = (verdict ?? ReviewStore.StoredVerdict)(text);
        if (v == "GO") return null;
        var sha = Kor.Operations.Framework.Board.BoardReview.TextSha(text);
        if (v == "CHANGE")
            return $"PLAN REVIEW: the second reader said CHANGE on this {what} (review {sha[..12]}). Change it as the review says, " +
                   $"then run {ReviewStore.AcceptStep("<path>")}. A second review of the same target in the same session is refused " +
                   $"when CLAUDE_CODE_SESSION_ID is set. Read: {Path.Combine(ReviewStore.Directory_(), sha + ".txt")}";
        return $"PLAN REVIEW (G3/G4, rows 1310/1311): this {what} has not been reviewed by a fresh second reader. Save the " +
               "exact text to a file and run: kor plan-review review <file> [--module <lane>]. Act on its answer; only a VERDICT: GO " +
               "on the exact text passes. Ian 14 Nov: \"It catches and refines your PLAN before you do anything.\"";
    }

    /// <summary>decide(): (refusal or null, warning or null) for one PreToolUse payload.</summary>
    public static Decision Decide(JsonElement payload, Lookups? look = null)
    {
        look ??= new Lookups();
        var tool = S(payload, "tool_name");
        var inp = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("tool_input", out var ti) && ti.ValueKind == JsonValueKind.Object ? ti : default;
        if (tool == "Agent")
        {
            if (OrderText.ReadOnlyBrief(S(inp, "subagent_type"))) return new(null, null);
            var prompt = S(inp, "prompt");
            // D9 F1.1: a prompt that says 'your brief is <file>' and names a .md/.txt file whose CURRENT text holds a GO is read
            // with that brief: its shape from the two together, its GO from the brief when the prompt adds no work of its own
            var cwd = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("cwd", out var pc) && pc.ValueKind == JsonValueKind.String ? pc.GetString() : null;
            // D9 GA item 1: the GO is the one file the prompt CALLS its brief (ReviewStore.DesignatedBrief), not any GO'd file it names
            ReviewStore.NamedBrief? brief = null;
            try { brief = ReviewStore.DesignatedBrief(prompt, cwd, look.Verdict) is { Verdict: "GO" } b ? b : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { brief = null; }
            if (ReviewRules.BriefShapeReason(brief is null ? prompt : prompt + "\n\n" + brief.Text) is { } shape) return new(shape, null);
            if (ReviewRules.ChainRunMissing(prompt) is { } chain) return new(ReviewRules.ChainReason(chain), null);
            var jobs = ReviewRules.JobNumbers(prompt);
            if (jobs.Count > 0 && ReviewRules.FreshHelperMissing(prompt, look.Ledger ? ReviewStore.JobLedger(jobs) : new()) is { } fresh)
                return new(ReviewRules.FreshReason(fresh), null);
            if (WholeCheck.Missing(prompt) is { } whole) return new(ReviewRules.WholeReason(whole), null);
            var adds = brief is null ? null : ReviewRules.WrapperAddsWork(prompt, brief.Text);
            // D9 GA item 1 (install probe (d)): a hand-over that adds no work is judged by plan-step with its brief's text, so
            // the brief's own Serves: line names the step ('Your brief is BRIEF-X.md' alone was refused for no Serves: line)
            if (look.PlanStep(tool, brief is not null && adds is null ? WithPrompt(inp, prompt + "\n\n" + brief.Text) : inp) is { } step) return new(step, null);
            // a hand-over that adds no work rides on the brief's GO (WrapperAddsWork has already refused a product run in it)
            if ((brief is null || adds is not null) && Needs(prompt, "helper brief", look.Verdict) is { } reason)
                return new(adds is null ? reason : reason + $" (The brief it names, {brief!.Path}, holds a GO, but this prompt adds work of its own: {adds}. " +
                                                           "Hand the brief over with no new work, or have this prompt reviewed.)", null);
            if (jobs.Count > 0 && look.Ledger)
                ReviewStore.JobLedger(jobs, new ReviewRules.JobEntry(Py.Head(S(inp, "description"), 80), BoardReviewSha(prompt)[..12],
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
            return new(null, null);
        }
        if (tool == "SendMessage")
        {
            var msg = S(inp, "message");
            var to = S(inp, "to");
            var peer = to != "main" && !OrderText.HelperId.IsMatch(to);
            var role = peer ? look.RoleOf() : null;
            string? warning = null;
            if (peer && role == "coordinator" && !OrderText.StopOrder.IsMatch(msg) && !ReviewRules.CoordinatorHandover(msg))
            {
                (string Kind, string Text)? found;
                try { found = look.Assign(to); }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    found = ("warn", $"ROLE NOT CHECKED (row 9153): the target lookup failed ({e.GetType().Name}: {e.Message}); the message goes unchecked.");
                }
                if (found is { Kind: "deny" }) return new(found.Value.Text, null);
                warning = found?.Text;
            }
            if (SendWholeCheck(msg, to, role) is { } wholeSend) return new(wholeSend, warning);
            if (look.PlanStep(tool, inp) is { } step) return new(step, warning);
            if (ReviewRules.SendDecision(msg, to, role) is { } decision)
            {
                string? reason;
                if (decision.Kind == "review" && FollowUp(msg, to, payload, look)) reason = ReviewRules.RunReason(ReviewRules.ProductRunMissing(msg), decision.What, review: false);
                else
                {
                    reason = decision.Kind == "review"
                        ? Needs(msg, decision.What, look.Verdict)
                        : ReviewRules.RunReason(ReviewRules.ProductRunMissing(msg), decision.What, review: false);
                    if (reason is not null && decision.Kind == "review" && reason.StartsWith("PLAN REVIEW (G3/G4", StringComparison.Ordinal))
                        reason += ReviewRules.FollowUpHint + (ReviewRules.NewWorkInFollowUp(msg) is { } why ? $" This one is new work: {why}." : "");
                }
                if (reason is not null) return new(reason, warning);
            }
            return new(null, warning);
        }
        if (tool is "Bash" or "PowerShell")
        {
            try
            {
                var cwd = payload.TryGetProperty("cwd", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                var command = S(inp, "command");
                foreach (var text in Oq.BoardFiles(command, string.IsNullOrEmpty(cwd) ? null : cwd))
                    if (Needs(text, "board row", look.Verdict) is { } reason)
                        return new(AcceptInSameCall.IsMatch(command) ? reason + AcceptRoute : reason, null);
                // D9 rule 2: a board close (done or dropped) through oq.py -i needs a GO on its file too (CloseReview.cs)
                foreach (var text in CloseReview.Files(command, string.IsNullOrEmpty(cwd) ? null : cwd))
                    if (CloseReview.Needs(text, look.Verdict) is { } reason)
                        return new(AcceptInSameCall.IsMatch(command) ? reason + AcceptRoute : reason, null);
            }
            catch (InputNotChecked e) { return new(e.Message, null); }
        }
        return new(null, null);
    }

    private static string BoardReviewSha(string text) => Kor.Operations.Framework.Board.BoardReview.TextSha(text);

    /// <summary>The tool input with its prompt replaced (the other fields kept), for plan-step's read of a hand-over.</summary>
    private static JsonElement WithPrompt(JsonElement input, string prompt)
    {
        var node = input.ValueKind == JsonValueKind.Object ? System.Text.Json.Nodes.JsonNode.Parse(input.GetRawText())!.AsObject() : new System.Text.Json.Nodes.JsonObject();
        node["prompt"] = prompt;
        return JsonSerializer.SerializeToElement(node);
    }

    // D9 F1.6: an accept and the oq.py run in ONE call can never pass - this hook reads the stored verdict before the command
    // (and so the accept) runs. Part A's 21006, 21461, 22206, 23679 stay refused by design; the refusal now names the route.
    private static readonly System.Text.RegularExpressions.Regex AcceptInSameCall = new(@"\bplan-review[ \t]+accept\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
    public const string AcceptRoute = " This command also runs kor plan-review accept, but this check reads the stored verdict BEFORE the command " +
                                      "runs, so an accept and the oq.py run in one call is always refused: run the accept as its own call, then oq.py in the next.";

    /// <summary>row 10368: an order that owes a review rides on its job's GO instead when it is a follow-up (no new work,
    /// <see cref="ReviewRules.NewWorkInFollowUp"/>) and the job's brief holds a GO (<see cref="Lookups.GoBrief"/>). A lookup
    /// fault is no GO (the review stays owed).</summary>
    private static bool FollowUp(string msg, string to, JsonElement payload, Lookups look)
    {
        if (ReviewRules.NewWorkInFollowUp(msg) is not null) return false;
        try
        {
            var cwd = payload.TryGetProperty("cwd", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
            var transcript = payload.TryGetProperty("transcript_path", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            return look.GoBrief(to, msg, transcript, cwd) is not null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>send_whole_check: Rule C on a LONG order (order_target, over 400 characters), whether or not it starts work.</summary>
    public static string? SendWholeCheck(string msg, string to, string? role)
    {
        var what = OrderText.OrderTarget(msg, to, () => role);
        if (what is null || Py.Len(Py.Collapse(msg)) <= ReviewRules.OrderChars) return null;
        return WholeCheck.Missing(msg) is { } found ? ReviewRules.WholeReason(found, what) : null;
    }

    // ---- row 9153: ASSIGN FIRST ------------------------------------------------------------------------------------
    public sealed record LiveSession(string SessionId, string? Name, long Pid, string? Cwd);

    /// <summary>~/.claude/sessions (USERPROFILE first, as Python's expanduser).</summary>
    public static string Registry() => Path.Combine(
        Environment.GetEnvironmentVariable("USERPROFILE") is { Length: > 0 } h ? h : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "sessions");

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr h);

    /// <summary>pid_alive: a JSON integer pid in 1..0xFFFFFFFF whose process is still active; anything else is not alive.</summary>
    public static bool PidAlive(JsonElement pid) =>
        pid.ValueKind == JsonValueKind.Number && pid.TryGetInt64(out var p) && PidAlive(p);

    public static bool PidAlive(long pid)
    {
        if (pid <= 0 || pid > 0xFFFFFFFF || !OperatingSystem.IsWindows()) return false;
        var h = OpenProcess(0x1000, false, (uint)pid);
        if (h == IntPtr.Zero) return false;
        try { return GetExitCodeProcess(h, out var code) && code == 259; }
        finally { CloseHandle(h); }
    }

    /// <summary>find_sessions_to: the live registry entries a SendMessage `to` names - the messaging pipe (uds:&lt;path&gt;), a
    /// session id, or the name (case-insensitive, a trailing ' [ref]' dropped). DOES NOT resolve a Remote Control / cloud
    /// session, or a [ref] that alone picks one of two same-named sessions.</summary>
    public static List<LiveSession> FindSessionsTo(string? to, string? registry = null, Func<JsonElement, bool>? alive = null)
    {
        alive ??= PidAlive;
        var want = System.Text.RegularExpressions.Regex.Replace(Py.Strip(to ?? ""), @"\s*\[[^\]]*\]\s*$", "");
        string? pipe = want.StartsWith("uds:", StringComparison.OrdinalIgnoreCase) ? want[4..] : null;
        var found = new List<LiveSession>();
        if (want.Length == 0 || pipe == "") return found;
        var dir = registry ?? Registry();
        if (!Directory.Exists(dir)) return found;
        foreach (var path in Directory.EnumerateFiles(dir, "*.json"))
        {
            JsonDocument doc;
            try { doc = JsonDocument.Parse(File.ReadAllText(path)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { continue; }
            using (doc)
            {
                var d = doc.RootElement;
                if (d.ValueKind != JsonValueKind.Object) continue;
                var sid = S(d, "sessionId");
                if (sid.Length == 0) continue;
                var name = d.TryGetProperty("name", out var nv) && nv.ValueKind is not (JsonValueKind.Null or JsonValueKind.False) ? (nv.ValueKind == JsonValueKind.String ? nv.GetString() : nv.GetRawText()) : null;
                var hit = pipe is not null
                    ? S(d, "messagingSocketPath") == pipe
                    : sid == want || Py.Strip(name ?? "").ToLowerInvariant() == want.ToLowerInvariant();
                var pidEl = d.TryGetProperty("pid", out var pv) ? pv : default;
                if (hit && alive(pidEl))
                    found.Add(new LiveSession(sid, name, pidEl.ValueKind == JsonValueKind.Number && pidEl.TryGetInt64(out var pp) ? pp : 0, S(d, "cwd")));
            }
        }
        return found;
    }

    /// <summary>unassigned_target (row 9153, GuardRefusal 14270): ("deny", text) when the one live session `to` names reads
    /// coordinator ONLY by its start folder (no role event); ("warn", text) when `to` names no live session or two, or its
    /// role cannot be read; null otherwise. DOES NOT COVER a Remote Control or cloud session (warned), a target started
    /// outside Framework with no role event (passes), a coordinator whose own role reads wrong.</summary>
    public static (string Kind, string Text)? UnassignedTarget(string to, Func<string, List<LiveSession>> find,
        Func<string, (string? Role, string? Source)> show, string? me)
    {
        var hits = find(to).Where(h => h.SessionId != me).ToList();
        if (hits.Count != 1)
            return ("warn", $"ROLE NOT CHECKED (row 9153): '{to}' names {hits.Count} live sessions on this PC, so its role " +
                            "was not read. If it is a worker you are ordering, make sure `kor role set worker --session " +
                            "<its id>` has run.");
        var sid = hits[0].SessionId;
        var name = string.IsNullOrEmpty(hits[0].Name) ? to : hits[0].Name;
        var (role, source) = show(sid);
        if (role is null) return ("warn", $"ROLE NOT CHECKED (row 9153): kor could not read the role of {name} (session {sid}).");
        if (role == "coordinator" && (source ?? "").StartsWith("session start", StringComparison.Ordinal))
            return ("deny", $"ASSIGN FIRST (row 9153, GuardRefusal 14270): {name} (session {sid}) has no role event; kor " +
                            $"reads it as coordinator only by its start folder ({source}), so its first write would be " +
                            "refused. The assigning step comes before the first message: run " +
                            $"kor role set worker --session {sid} --because \"<order or row>\" and send again. If that session " +
                            $"is your successor coordinator, run kor role set coordinator --session {sid} instead (setting " +
                            "a session TO coordinator is allowed: Operations RoleChangeRefusalTests." +
                            "SettingTheNamedSessionToCoordinatorIsAllowed).");
        return null;
    }
}
