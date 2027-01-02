using System.Text.Json;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// ONE PLAN REVIEW BY A FRESH READER BEFORE WORK STARTS (Ian 31 Dec, #168665: "cut it down to the five"), the PreToolUse decision
/// of <c>kor plan-review --hook</c>. Ian 14 Nov 2026: "It catches and refines your PLAN before you do anything".
/// An Agent launch is refused, but for the read-only kinds (<see cref="ReadOnlyAgents"/>), when its exact prompt holds no GO (a reader's, or an accept) and hands over no brief that
/// holds one: 'your brief is &lt;file&gt;', the file's current text (<see cref="ReviewStore.DesignatedBrief"/>). With a GO it still waits for Ian's ok to the lead's list, as every
/// other call that writes does (<see cref="WriteLock"/>). It only reads a stored verdict; the reader runs in <c>kor plan-review review</c>.
/// DOES NOT COVER: a prompt that names a passed brief and adds work of its own (accepted, 31 Dec); a SendMessage; a board row; a
/// plan put to Ian in chat; a reader that says GO on a bad plan. SAME-CLASS MISS: a writable custom agent named as a read-only kind.
/// </summary>
public static class PlanReviewGate
{
    public const string GuardName = "plan_review";

    /// <summary>A helper of one of these types cannot start work, so its brief is never judged (web-fetch has one tool, WebFetch; statusline-setup edits one settings line, so it waits for his ok).</summary>
    public static readonly IReadOnlySet<string> ReadOnlyAgents = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "explore", "claude-code-guide", "statusline-setup", "web-fetch" };

    private static string S(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    /// <summary>The refusal of one PreToolUse payload, or null = allow. <paramref name="verdict"/>: a text's stored verdict (tests give a stand-in).</summary>
    public static string? Decide(JsonElement payload, Func<string, string?>? verdict = null, WriteLock.Facts? facts = null)
    {
        verdict ??= ReviewStore.StoredVerdict;
        if (S(payload, "tool_name") != "Agent") return WriteLock.Refuse(payload, facts ?? WriteLock.Live());
        var input = payload.TryGetProperty("tool_input", out var ti) ? ti : default;
        if (ReadOnlyAgents.Contains(S(input, "subagent_type")))
            return S(input, "subagent_type").Equals("statusline-setup", StringComparison.OrdinalIgnoreCase) ? WriteLock.RefuseHelper(payload, facts ?? WriteLock.Live()) : null;   // it holds Edit
        var prompt = S(input, "prompt");
        var said = verdict(prompt);
        if (said == "GO") return WriteLock.RefuseHelper(payload, facts ?? WriteLock.Live());
        ReviewStore.NamedBrief? brief = null;
        try { brief = ReviewStore.DesignatedBrief(prompt, S(payload, "cwd"), verdict); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }   // no brief read, no GO
        if (brief?.Verdict == "GO") return WriteLock.RefuseHelper(payload, facts ?? WriteLock.Live());
        var what = brief is null ? "this helper brief" : brief.Path;
        var file = brief?.Path ?? "<file>";
        if ((brief is null ? said : brief.Verdict) == "CHANGE")
            return $"PLAN REVIEW: the second reader said CHANGE on {what} (read {ReviewStore.ReviewFile(brief?.Text ?? prompt)}). " +
                   $"Change it as the review says, run {ReviewStore.AcceptStep(file)}, and launch the helper again.";
        return $"PLAN REVIEW: {what} has not been reviewed by a fresh second reader. " +
               (brief is null ? "Save its exact text to a file, run kor plan-review review <file>, and when it says GO launch the helper with that text or with 'Your brief is <file>'."
                              : $"Run kor plan-review review \"{file}\", and launch the helper again when it says GO.");
    }
}
