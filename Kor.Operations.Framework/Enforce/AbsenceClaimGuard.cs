using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// The absence-claim PHRASES and their excuses, kept as a library for <see cref="CapabilityClaimGuard"/> (board row 9725, C7:
/// kor record refuses a capability or absence claim with no git: source). Its callers: ThingClaim, Excused, YetAfter,
/// YetBefore, SentenceOf, Squash - CapabilityClaimGuard.cs's Claims table and Claim().
///
/// THE STOP RULE IS CUT (D9 fix pass, Ian 26 Dec #164098: a rule that judges the wording of a reply and was wrong more often
/// than right in part A is cut). It blocked a reply's session or named-thing absence claim at Stop inside
/// <c>kor capture-check --hook</c> (#150931, row 9657 part c) unless the turn held a look for it; part A judged it wrong 10
/// of 12. Removed with it: the (S) session rule, the look / artifact / locate rules, its replay and dump verbs
/// (<c>--absence-replay</c>, <c>--absence-dump</c>), its oversight.GuardRefusal rows (Guard 'absence') and its GateCatalog
/// entry. Right refusals it loses (D9B-FIX-LIST W6): 22324 ("The old session is closed out" with no look) and 22670 ("the
/// rate tables don't exist until you run script 017" on a worker's word).
///
/// (F) PHRASES (<see cref="ThingClaim"/>): could not find / locate, does not exist, non-existent, is missing / absent / not
/// there / nowhere, not found, there is no, no such, has not been built / written / created.
/// EXCUSES (<see cref="Excused"/>, plus "yet" next to the phrase - <see cref="YetAfter"/>, <see cref="YetBefore"/>): a
/// condition clause before the phrase (if, when, unless, until, once, whether, in case, before, after, whose, without); a
/// claim DESCRIBED, not made (refuses / blocks / flags / catches / stops + "a claim that" / "a reply saying", 17654); a quoted
/// mention (double quotes, curly quotes or backticks round the phrase - not single quotes, which apostrophes fake).
/// DOES NOT COVER: a claim phrased without these words ("lacks", "has none", "zero"); whether the claim is true - it reads
/// words only. Same-class miss: "the bridge offers flat floors and nothing else" names no phrase here and is not matched.
/// </summary>
public static class AbsenceClaimGuard
{
    private const RegexOptions Ci = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan T = TimeSpan.FromMilliseconds(500);

    internal static readonly Regex ThingClaim = new(
        @"\b(?:couldn't|could\s+not|can't|cannot|can\s+not|didn't|did\s+not|unable\s+to|failed\s+to)\s+(?:find|locate)\b" +
        @"|\b(?:does\s+not|doesn't|do\s+not|don't|did\s+not|didn't)\s+exist\b|\bnon-?existent\b" +
        @"|\b(?:is|are|was|were)\s+(?:missing|absent|not\s+there|nowhere)\b|\b(?:isn't|aren't|wasn't|weren't)\s+there\b" +
        @"|\bnot\s+found\b|\bthere\s+(?:is|are|was|were)\s+no\b|\bno\s+such\b" +
        // kor-drafter-f6, 3 Dec 18:1x (#150931): "The `--source` check that the format describes hasn't been built" - it had
        @"|\b(?:hasn't|has\s+not|haven't|have\s+not|isn't|is\s+not|aren't|are\s+not|wasn't|was\s+not)\s+(?:been\s+)?(?:built|written|created)\b", Ci, T);

    // excuses
    private static readonly Regex Condition = new(@"\b(?:if|when|whenever|unless|until|once|whether|in\s+case|before|after|whose|without)\b[^.,;:!?\n]{0,80}$", Ci, T);
    // no single quotes: an apostrophe ("Here's ... haven't") would make a whole claim a "quote" (8ec703e7 L1787)
    private static readonly Regex Quoted = new("\"[^\"\\n]{0,160}\"|\u201c[^\u201d\\n]{0,160}\u201d|`[^`\\n]{0,160}`", Ci, T);
    // "yet" next to the phrase ("does not exist yet", 13694), not anywhere in the sentence ("I couldn't find them in the log,
    // so I can't judge these two yet" - 17098 is a claim)
    // a claim DESCRIBED, not made (17654, 14 Dec: "A new check refuses a claim that a session has closed, or that a named file
    // or record doesn't exist"): only after refuses/blocks/flags/catches/stops + 'a claim that' / 'a reply saying', in the same
    // clause or a ", or that ..." / ", and that ..." coordinate of it. Not after a plain 'that' ("I found that the session has
    // closed" is a claim), not past any other clause end ("..., but the helper has exited" is a claim).
    private static readonly Regex Described = new(
        @"\b(?:refus(?:e|es|ed|ing)|blocks?|blocked|blocking|flags?|flagged|flagging|catch(?:es|ing)?|caught|stops?|stopped|stopping)\s+" +
        @"(?:(?:a|an|any|every|each|the|such)\s+)?(?:claims?|repl(?:y|ies))\s+(?:that|saying)\b" +
        // a clause's words: no , ; : ! ? newline, and no full stop before a space (the dot of "oq.py" is not an end - ClauseEnd)
        @"(?:(?:[^.,;:!?\n]|\.(?=\S)){0,100},\s*(?:or|and)\s+(?:that|saying)\b)*(?:[^.,;:!?\n]|\.(?=\S)){0,100}$", Ci, T);
    internal static readonly Regex YetAfter = new(@"^[^.,;:!?\n]{0,25}?\byet\b", Ci, T);
    internal static readonly Regex YetBefore = new(@"\b(?:not\s+)?yet\s+$", Ci, T);
    private static readonly Regex SentenceEnd = new(@"(?<=[.!?])\s|\n", Ci, T);

    /// <summary>Whether the match at [start, end) of the text is excused: a condition clause in <paramref name="before"/>, a
    /// claim described not made, or a quoted mention on its line. <paramref name="session"/> is not read (kept for the callers).</summary>
    internal static bool Excused(string reply, int start, int end, string before, bool session)
    {
        if (Condition.IsMatch(before)) return true;
        if (Described.IsMatch(reply[Math.Max(0, start - 300)..start])) return true;
        var lineStart = reply.LastIndexOf('\n', Math.Max(0, start - 1)) + 1;
        if (start == 0) lineStart = 0;
        var lineEnd = reply.IndexOf('\n', end); if (lineEnd < 0) lineEnd = reply.Length;
        foreach (Match q in Quoted.Matches(reply[lineStart..lineEnd]))
            if (lineStart + q.Index < start && end <= lineStart + q.Index + q.Length) return true;
        return false;
    }

    /// <summary>The claim's sentence: from the previous sentence end to the next (squashed).</summary>
    public static string SentenceOf(string text, int start, int end)
    {
        var s = 0;
        foreach (Match e in SentenceEnd.Matches(text[..start])) s = e.Index + e.Length;
        var next = SentenceEnd.Match(text, end);
        var e2 = next.Success ? next.Index : text.Length;
        return Squash(text[s..e2]);
    }

    public static string Squash(string s) => Regex.Replace(s, @"\s+", " ").Trim();
}
