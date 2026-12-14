using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Start;

namespace Kor.Operations.Framework.Plan;

/// <summary>
/// Board row 9657, IAN'S PLAN item 6 (4 Dec reopened part: "an order that names no step of THIS block is refused"; lessons
/// #150952 "Every coordinator GO names the plan step it serves" and #150953: on 3-4 Dec each GO answered the newest result
/// and a night of real work drifted). Part of <c>kor plan-review --hook</c> for Agent and SendMessage (moved from kor enforce 14 Dec: enforce's matcher has no Agent/SendMessage).
///
/// WHERE. Only in a session started in the Framework folder: the project dir (CLAUDE_PROJECT_DIR) or the hook's cwd is the
/// Framework checkout or one of its worktrees (<see cref="Git.ModuleOf"/> is "Framework"). Every other repo is unchanged.
///
/// WHAT IS JUDGED. A helper brief (Agent/Task prompt) unless the helper type is read-only (<see cref="OrderText.ReadOnlyBrief"/>);
/// a SendMessage that is an order (<see cref="OrderText.OrderTarget"/>) and starts work (<see cref="OrderText.StartsWork"/>).
///
/// WHAT PASSES. A "Serves:" line (at a line start or after a sentence end) that names, in that line, 'step N' for a numbered
/// step of THE PLAN, 'item N' for a numbered item of the 15 issues, or 'row N' / 'rows N, M' for a board row the section
/// cites - read from docs/HANDOVER.md "## IAN'S PLAN" at every call (<see cref="ReadPlan"/>). Nothing else lifts it: no
/// ledger, no approval, so an identical retry is refused again. A record number (#N) or a row the plan does not cite does not pass.
///
/// HOW THE PLAN IS READ. The section's numbered lines (<see cref="PlanSteps.Numbered"/>) form lists; a number seen twice
/// starts the next list. The first list is THE PLAN's steps (1, 5, 2, 3, 4, 6 on 14 Dec), the second the 15-issues items
/// (1-11); later lists are ignored. Rows: <see cref="PlanSteps.RowsIn"/> over the whole section. Open now (for the
/// refusal text only): the steps whose first line has no DONE, and each "- Item N" / "- Step N" bullet (the 4 DEC block).
///
/// WHAT IT DOES NOT DO. It does not judge whether the work really serves the step it names: "Serves: IAN'S PLAN step 4" on
/// an unrelated order passes (and so does 'step 4' meaning another plan's step 4). An order to a peer session counts only
/// when the sender is the coordinator (its cached role, else the Framework default, coordinator); a worker's order to a peer
/// is not judged. An order not starting work by StartsWork's grammar ('Go ahead with step C', 'continue row 9640') is not
/// judged. A plan that cannot be read (file missing, heading renamed, no numbered list) lets everything through and the
/// caller logs it - kor start's '!! PLAN NOT READ' line shows the same fault at session start.
/// KNOWN OVERREACH (review 5230): "Serves: row 9657" passes ANY order, because 9657 is the plan's own umbrella row and the
/// plan cites it. A folder outside any repo whose name is "Framework" counts as the Framework checkout (Git.ModuleOf falls
/// back to the folder name; the tests rely on it).
/// </summary>
public static class PlanStepGate
{
    public const string GuardName = "plan-step";
    public const string RuleName = "an order names no IAN'S PLAN step (row 9657, IAN'S PLAN item 6)";
    public const string PlanFile = "docs/HANDOVER.md";
    public const string PlanHeading = "IAN'S PLAN";
    public const string FrameworkModule = "Framework";

    public sealed record PlanText(IReadOnlyList<int> Steps, IReadOnlyList<int> Items, IReadOnlySet<int> Rows, IReadOnlyList<string> Open);

    /// <summary>What a call is when it is judged: "helper brief" or an order, and the text that must name the step.</summary>
    public sealed record Judged(string What, string Text);

    public sealed record Refusal(string What, string Found, string Reason);

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);
    private static readonly Regex ServesLine = new(@"(?:^|(?<=[.;!?)]\s))[ \t]*(?:[-*#>]+[ \t]*)?(?:\*\*)?Serves:(?:\*\*)?(?<v>[^\r\n]*)",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex StepRef = new(@"\bsteps?\s+(?<n>[0-9]+)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex ItemRef = new(@"\bitems?\s+(?<n>[0-9]+)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex OpenPart = new(@"^-\s+((?:Item|Step)\s+[0-9]+.*)$", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex RecordRef = new(@"#(?<n>[0-9]{3,9})\b", RegexOptions.CultureInvariant, Timeout);

    /// <summary>The Framework checkout a session belongs to: the first of <paramref name="folders"/> (project dir, then cwd)
    /// whose module is Framework, as its repository top; null when none is.</summary>
    public static string? FrameworkRoot(params string?[] folders)
    {
        foreach (var f in folders)
        {
            if (string.IsNullOrWhiteSpace(f) || !Directory.Exists(f)) continue;
            if (!string.Equals(Git.ModuleOf(f), FrameworkModule, StringComparison.OrdinalIgnoreCase)) continue;
            return Git.TopLevelFast(f) ?? f;
        }
        return null;
    }

    /// <summary>The plan from the handover text; null when the heading or its numbered steps are missing.</summary>
    public static PlanText? ReadPlan(string handover)
    {
        var lines = PlanSteps.Section(handover, PlanHeading);
        if (lines is null) return null;
        var lists = new List<List<(int N, string Line)>> { new() };
        foreach (var line in lines.Skip(1))
        {
            var m = PlanSteps.Numbered.Match(line);
            if (!m.Success) continue;
            var digits = new string(m.Groups[1].Value.TakeWhile(char.IsAsciiDigit).ToArray());
            if (!int.TryParse(digits, out var n)) continue;
            if (lists[^1].Any(x => x.N == n)) lists.Add(new());
            lists[^1].Add((n, line));
        }
        if (lists[0].Count == 0) return null;
        var steps = lists[0];
        var items = lists.Count > 1 ? lists[1].Select(x => x.N).ToList() : new List<int>();
        var rows = PlanSteps.RowsIn(string.Join("\n", lines)).ToHashSet();
        var open = steps.Where(s => !PlanSteps.Done.IsMatch(s.Line)).Select(s => "step " + Short(s.Line.Trim(), 70)).ToList();
        foreach (var line in lines)
            if (OpenPart.Match(line) is { Success: true } p) open.Add(Short(p.Groups[1].Value, 70));
        return new PlanText(steps.Select(s => s.N).ToList(), items, rows, open);
    }

    /// <summary>Reads <see cref="PlanFile"/> under <paramref name="root"/> (at most 1 MiB, as kor start's plan reader).</summary>
    public static PlanText? ReadPlanFile(string root)
    {
        var file = Path.Combine(root, PlanFile);
        if (new FileInfo(file).Length > 1024 * 1024) throw new IOException(PlanFile + " is over 1 MiB");
        return ReadPlan(File.ReadAllText(file, Encoding.UTF8));
    }

    /// <summary>The call when it is judged, else null. <paramref name="role"/> is asked only for a SendMessage to another session.</summary>
    public static Judged? Judge(string? tool, JsonElement input, Func<string?> role)
    {
        if (input.ValueKind != JsonValueKind.Object) return null;
        string? S(string n) => input.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        switch (tool)
        {
            case "Agent" or "Task":
                if (OrderText.ReadOnlyBrief(S("subagent_type"))) return null;
                var prompt = S("prompt");
                return string.IsNullOrWhiteSpace(prompt) ? null : new Judged("helper brief", prompt);
            case "SendMessage":
                var msg = S("message") ?? (input.TryGetProperty("message", out var mv) ? mv.GetRawText() : "");
                var to = S("to") ?? "";
                var what = OrderText.OrderTarget(msg, to, role);
                if (what is null || OrderText.StartsWork(Mentions(msg)) is null) return null;
                return new Judged($"{what} ({Short(to, 40)})", msg);
            default:
                return null;
        }
    }

    private static readonly Regex CommitSha = new(@"\b(commit)(?=\s+(?=[0-9a-f]{7,40}\b)[0-9a-f]*[0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex MidLineCost = new(@"(?<=[^\s.;:!?(\[\-–—][ \t]*)\b(Cost|Budget):", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Timeout);

    /// <summary>The message as StartsWork reads it for THIS rule: two mentions that are not orders are made inert first. The
    /// 7-day replay (14 Dec, 73 calls) refused two status notices on them: "KOR.Drafter: commit 8ef2bd2f on ..." (a commit
    /// NAMED by its sha is a noun, not the verb) and "A numbered Cost: line at the start of a line (e.g. "Cost: 1) 30 min")"
    /// (a Cost:/Budget: inside a sentence or a quote describes one; an order's own sits at a line start, after a sentence end,
    /// a dash or an open bracket). plan_review_guard.py's starts_work (and <see cref="OrderText"/>, its port) still reads both.
    /// SAME-CLASS MISS: "commit 8ef2bd2f to fs01" meant as an order, and "one worker, Cost: 2 h" mid-sentence, are not read.</summary>
    internal static string Mentions(string text) => MidLineCost.Replace(CommitSha.Replace(text, "$1-"), "$1=");

    /// <summary>The refusal, or null when the text's Serves: line names a step, item or row of <paramref name="plan"/>, or
    /// (coordinator note (i), 14 Dec) one of Ian's decision records: a #N that <paramref name="ianDecisions"/> returns
    /// (brain.Memory Kind 'decision' whose Name starts 'ian-', e.g. #151626, #151649). Ian's direct asks outside IAN'S PLAN
    /// (the 13 Dec C:\ cleanup, the 12 Dec board repair, row 9728's brief) are his to give. Any other record number still
    /// does not pass; with no lookup (or one that failed and returned none) a record never passes.</summary>
    public static Refusal? Decide(Judged call, PlanText plan, Func<IReadOnlyList<int>, IReadOnlySet<int>>? ianDecisions = null)
    {
        var named = new List<string>();
        var serves = ServesLine.Matches(call.Text).Select(m => m.Groups["v"].Value).ToList();
        var records = serves.SelectMany(v => RecordRef.Matches(v).Select(m => int.Parse(m.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture)))
            .Distinct().ToList();
        if (records.Count > 0 && ianDecisions is not null && ianDecisions(records).Count > 0) return null;
        foreach (var v in serves)
        {
            foreach (Match m in StepRef.Matches(v))
            {
                var n = int.Parse(m.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);
                if (plan.Steps.Contains(n)) return null;
                named.Add("step " + n);
            }
            foreach (Match m in ItemRef.Matches(v))
            {
                var n = int.Parse(m.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);
                if (plan.Items.Contains(n)) return null;
                named.Add("item " + n);
            }
            foreach (var r in PlanSteps.RowsIn(v))
            {
                if (plan.Rows.Contains(r)) return null;
                named.Add("row " + r);
            }
        }
        var found = serves.Count == 0 ? "It has no Serves: line"
            : named.Count == 0 ? $"Its Serves: line names no step, item or row: \"{Short(serves[0].Trim(), 120)}\""
            : $"Its Serves: line names {string.Join(", ", named.Distinct().Take(6))} - none of them in the plan";
        var reason =
            $"kor plan-review plan-step (row 9657, IAN'S PLAN item 6; Ian 4 Dec: \"I CARE ABOUT DRIFT\", #150952/#150953): this {call.What} names no step of " +
            $"IAN'S PLAN ({PlanFile}). {found}.\n" +
            "Add a line such as\n  Serves: IAN'S PLAN item 6 (row 9657) - <what this does for it>\n" +
            $"(or one of Ian's decision records, '#N' of a brain.Memory 'decision' named ian-...) " +
            $"naming a step ({string.Join(", ", plan.Steps.Order())}), an item ({string.Join(", ", plan.Items)}) or a row the plan cites " +
            $"({string.Join(", ", plan.Rows.Order())}).\n" +
            $"Open now: {(plan.Open.Count == 0 ? "none listed" : string.Join("; ", plan.Open))}.\n" +
            (call.What == "helper brief" ? "A read-only look goes to an Explore helper, which is not judged. " : "") +
            "The plan is read at every call; the same text is refused again. Work that serves no step is a question for Ian, not a new step written here.";
        return new Refusal(call.What, found, reason);
    }

    private static string Short(string s, int max)
    {
        s = Regex.Replace(s, @"\s+", " ");
        return s.Length <= max ? s : s[..(max - 3)] + "...";
    }
}
