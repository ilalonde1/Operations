using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.Plan;

/// <summary>
/// Board row 9657, IAN'S PLAN item 6: which helper brief and which SendMessage is an ORDER, ported from Framework
/// tools/plan_review_guard.py (read 14 Dec at Framework e4cc792) so the C# rule and the Python review gate read one grammar:
/// READ_ONLY_AGENTS (decide()'s read-only-brief test), HELPER_ID and order_target() (who a message can order), and
/// starts_work() with _ordered(), STARTS_WORK, NEW_BOARD_ROW, GO_ORDER, INLINE_COST, COST_VALUE, IMPERATIVE_HEAD,
/// PRODUCT_RUN, STOP_ORDER, NEGATION and ZERO_COUNT, pattern for pattern. This is now the ONLY copy: Framework retired
/// plan_review_guard.py at 45e5809 (IAN'S PLAN step 6), so a change is made here and nowhere else.
/// D9 (26 Dec): web-fetch is a read-only type (its tool list is WebFetch only); an example after an optional clause
/// ("your workers can cut the waste by hand: run ...") is advice, not an order (<see cref="AdvisoryExample"/>).
/// NOT PORTED: send_decision()'s 400-character floor - that floor decides whether an order owes a GO REVIEW; an order of
/// any length owes the step it serves. Nor the Python's role lookup (kor role): the caller gives the sender's role.
/// </summary>
public static class OrderText
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);
    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const RegexOptions C = RegexOptions.CultureInvariant;

    /// <summary>READ_ONLY_AGENTS: a helper of one of these types cannot start work, so its brief is never judged.
    /// D9 F1.11: web-fetch added - its agent definition lists one tool, WebFetch (the Agent tool's type list, read 26 Dec).
    /// SAME-CLASS MISS: a writable custom agent named web-fetch would pass; the set trusts type names, not tool lists.</summary>
    public static readonly IReadOnlySet<string> ReadOnlyAgents = new HashSet<string>(StringComparer.Ordinal) { "explore", "claude-code-guide", "statusline-setup", "web-fetch" };

    public static bool ReadOnlyBrief(string? subagentType) => ReadOnlyAgents.Contains((subagentType ?? "").ToLowerInvariant());

    public static readonly Regex HelperId = new(@"^a[0-9a-f]{16}$", C, Timeout);
    public static readonly Regex StopOrder = new(@"^\s*STOP\b", C, Timeout);
    public static readonly Regex StartsWorkWords = new(@"\b(?:re)?run\b(?!-)|\b(?:build|deploy|push|migrate|delete|commit|edit)\b(?!-)" +
                                                        @"|\b(?:KOR-)?302N\b|\bKOR-210\b", I, Timeout);
    public static readonly Regex NewBoardRow = new(@"\b(?:add|open|put|file|write|raise)\b[^.;:!?\r\n]{0,20}\bboard\s+row\b(?!\s*#?\d)", I, Timeout);
    public static readonly Regex GoOrder = new(@"(?<!VERDICT: )(?<!\b[Tt]he )(?<!\b[Aa] )(?<!\breview )(?<!\d\d:\d\d )\bGO\b(?!-)", C, Timeout);
    public static readonly Regex InlineCost = new(@"\b(?:Cost|Budget):[ \t]*([^\r\n]*)", I, Timeout);
    public static readonly Regex CostValue = new(@"(?<![\w.])(?:\d+(?:\.\d+)?[ \t]*(?:min(?:ute)?s?|h(?:r|our)?s?|(?:Codex[ \t]+)?runs?)\b" +
                                                  @"|\$[ \t]*\d+(?:\.\d+)?\b|USD[ \t]+\d+(?:\.\d+)?\b)", I, Timeout);
    public static readonly Regex ImperativeHead = new(@"(?:^|[.;:!?][""'\u201d)]*|[\r\n]|\s[-\u2013\u2014]|\(\w{1,2}\)|\b\d{1,2}[.)]|--machine|(?<![-\w])then(?=\s))" +
                                                       @"\s*(?:[-*]\s*)?(?:(?:please|now|then|and|first|also|only|so|just)\b[\s,]*)*$", I, Timeout);
    public static readonly Regex ProductRun = new(
        @"(?:virtual_drafter(?:\.py)?|\bkor-drafter(?:\.exe)?)\s+(?:run|check-plot)\b" +
        @"|(?<![\w-])--sample\b" +
        @"|\b(?:run|start|launch|fire|do)\s+(?:a\s+|one\s+|the\s+)?send-set\b|\bsend-set(?:\.ps1)?\s+-" +
        @"|\bsend-set\s+(?:the|a|all|one|both|\d+)\s" +
        @"|\b(?:Revit|ETABS|SAFE)\s+(?:sample\s+|full\s+)?runs?\b(?!-)" +
        @"|\brun\b(?!-)[^.\r\n]{0,60}?\bin\s+(?:Revit|ETABS|SAFE)\b", I, Timeout);
    public static readonly Regex Negation = new(@"\b(?:no|not|never|without|cancel(?:led)?|nor|don't|stop)\b", I, Timeout);
    public static readonly Regex ZeroCount = new(@"(?<![\w.])(?:0|zero)[ \t]+(?:[A-Za-z0-9-]+[ \t]*/[ \t]*)*$", I, Timeout);
    public static readonly Regex SentenceEnd = new(@"[.;:!?\r\n]", C, Timeout);
    public static readonly Regex Aside = new(@"\([^()\r\n]*\)", C, Timeout);

    /// <summary>order_target(): what a SendMessage is when it can be an order - to a running helper (a subagent id), or a
    /// coordinator's message to another session except 'main' that does not open with STOP; else null.
    /// <paramref name="role"/> is asked only for a message to another session.</summary>
    public static string? OrderTarget(string message, string to, Func<string?> role)
    {
        if (to == "main") return null;
        if (HelperId.IsMatch(to)) return "order to a running helper";
        if (!StopOrder.IsMatch(message) && role() == "coordinator") return "coordinator's order to another session";
        return null;
    }

    /// <summary>starts_work(): the phrase that shows a message STARTS real work, else null. Its COVERS / DOES NOT COVER /
    /// SAME-CLASS MISS are the Python docstring's (plan_review_guard.py starts_work).</summary>
    public static string? StartsWork(string? text)
    {
        text ??= "";
        foreach (Match m in InlineCost.Matches(text))
            if (CostValue.IsMatch(m.Groups[1].Value))
            {
                var s = m.Value.Trim();
                return s.Length <= 40 ? s : s[..40];
            }
        foreach (Match m in StartsWorkWords.Matches(text))
            if (ImperativeHead.IsMatch(text[..m.Index]) && Ordered(text, m) && !AdvisoryExample(text, m.Index))
                return m.Value;
        foreach (var pattern in new[] { GoOrder, NewBoardRow, ProductRun })
            foreach (Match m in pattern.Matches(text))
                if (Ordered(text, m))
                    return m.Value;
        return null;
    }

    private static readonly Regex OptionalClause = new(@"\b(?:you|your[ \t]+[\w-]+|they|we|workers?|helpers?|leads?)[ \t]+(?:can|could|may|might)\b", I, Timeout);

    /// <summary>D9 F1.21 (part A's 21506): a work word right after a colon whose clause is optional advice ("Until then your
    /// workers can cut the waste by hand: run kor_review.py ...") is an example, not an order. Only that construction: the
    /// clause before the colon (back to its sentence start) holds "you/your X/they/we/workers can|could|may|might".
    /// SAME-CLASS MISS: "For later reference: run kor_review.py ..." still reads as an order.</summary>
    public static bool AdvisoryExample(string text, int index)
    {
        var head = text[..index].TrimEnd();
        if (!head.EndsWith(':')) return false;
        var clause = SentenceEnd.Split(head[..^1])[^1];
        return OptionalClause.IsMatch(clause);
    }

    /// <summary>_ordered(): a match is an ORDER unless its own sentence negates it within 30 characters before it, a zero
    /// count precedes it ("0 Revit runs"), or it sits inside an open parenthesis on its line.</summary>
    public static bool Ordered(string text, Match m)
    {
        var head = text[..m.Index];
        var parts = SentenceEnd.Split(head);
        var sentence = Aside.Replace(parts[^1], "");
        if (sentence.Length > 30) sentence = sentence[^30..];
        if (Negation.IsMatch(sentence)) return false;
        if (ZeroCount.IsMatch(head)) return false;
        var line = head.Split('\n')[^1];
        return line.Count(c => c == '(') <= line.Count(c => c == ')');
    }
}
