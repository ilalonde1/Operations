using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// Board row 9725 (plan item C7; Ian 12 Dec: "We get tripped up by SO many old/bad comments"): a record that says what the
/// system CANNOT do, or that something does NOT EXIST, must cite the code it is about. <c>kor record</c> (a new record and the
/// restate of a live name - both go through Program.Record) refuses such a claim unless its source is <c>git:path</c>, so
/// freshness marks it stale the day that file changes. Instance: #151047 (run-sourced, 5 Dec) "newfloor slopes one flat
/// plane only; no bridge verb cuts a wall opening" - newfloor had slope_arrow since bridge 1.0.67 and a later brief marked a
/// ramp NO FIX on it.
///
/// CHECKS: the record's --says and body (before a lesson's CHECK line is added), when the kind is not 'decision' and the
/// source is not git: or query:. A claim is one of (each in <see cref="Claim"/>):
/// (cannot) cannot / can't / can not / is|are unable to / no way to, not after I, we, you, he, she or they; (support) not supported / unsupported / does not support /
/// has no support; (no-verb) "no [two words] verb|command|flag|option|switch|parameter|endpoint|api|mode"; (only) a
/// capability verb with "only" in reach ("slopes one flat plane only", "only accepts", "supports only"); (absence)
/// AbsenceClaimGuard's (F) phrases reused as they are (does not exist, there is no, no such, not found, is missing,
/// couldn't find, hasn't been built). Excused, as AbsenceClaimGuard excuses them: a condition clause before the phrase (if,
/// when, unless ...), a claim described not made ("refuses a claim that"), double-quoted or backticked text, "yet" next to
/// the phrase.
/// ALLOWED: --kind decision (Ian's words, run-sourced by design: what he said is the fact); query: (a SELECT is valid proof a
/// row is absent, and its hash is rechecked); git: (the point). Refused: run: (a run proves what one run saw, not what the
/// code can do).
///
/// DOES NOT CHECK: a claim phrased without these words ("lacks", "has none", "zero verbs", "is limited to", a bare "unable
/// to" with no is/are before it); a query: source's SELECT - this rule takes the prefix as it is, never runs the query nor
/// asks whether it is about the claim or returns no row (kor record's source read, Program.Knowledge.cs QueryHash, runs it
/// once in a rolled-back session and stores a hash of what it returns - nothing more);
/// whether the cited git file is the code the claim is about (any tracked file passes - a wrong but real path satisfies it); claims in
/// board rows, briefs, handovers or SendMessages (only kor record); records written by any other writer (kor issue,
/// capture, a direct INSERT); records already stored (the row's sweep, lanes/2026-12-26/SWEEP-C7.md, read them once). Same-
/// class miss: "the bridge has no way to slope a floor" is refused, but "the bridge offers flat floors and nothing else" is
/// not, though it is the same claim.
/// DRY RUN (26 Dec 16:2x, `kor record-claims --since 2026-12-19T00:00:00-07:00 --days 8`): would refuse 4 of 708 records
/// written 19-26 Dec (28 of 708 not git/query-sourced and not a decision); judged right 3 of 4 (#157895 "no API found",
/// #159181 kor_review "cannot start", #159634 the extractor "reads page 1 only"), wrong 1 of 4 (#157889 a registry value
/// that "was absent" - a machine's state the run then fixed, not code). SWEEP (`--current`): 128 of 3170 current records,
/// after the person-pronoun, hyphen and past-tense 'read' excuses took 22 of the first 150.
/// </summary>
public static class CapabilityClaimGuard
{
    public const string BoardRow = "9725";

    /// <param name="Class">cannot | support | no-verb | only | absence.</param>
    public sealed record Hit(string Class, string Phrase, string Sentence);

    private const RegexOptions Ci = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan T = TimeSpan.FromMilliseconds(500);

    // 'read' only as "reads" (the sweep, 26 Dec: "it read only the first 40 lines", "Claude read only a crop" are what a session
    // read, not what code can do); never after a hyphen ("Read-only check", "dry-run only" - 6 of 150 sweep hits)
    private const string CapVerb =
        @"(?<![\w-])(?:reads|(?:support|accept|handle|take|write|work|build|slope|draw|create|return|know|see|cover|model|place|cut|run|parse|emit|match|check)(?:s|es)?)";

    private static readonly (string Class, Regex Rx)[] Claims =
    {
        // not after a person pronoun ("I cannot see", "We can't have a wall", "you cannot look it up" - the sweep, 26 Dec)
        ("cannot", new Regex(@"(?<!\b(?:I|we|you|he|she|they)\s+)\b(?:cannot|can't|can\s+not|(?:is|are)\s+unable\s+to|no\s+way\s+to)\b", Ci, T)),
        ("support", new Regex(@"\bnot\s+supported\b|\bunsupported\b|\b(?:does\s+not|doesn't|do\s+not|don't)\s+support\b|\bhas\s+no\s+support\b", Ci, T)),
        ("no-verb", new Regex(@"\bno\s+(?:[\w-]+\s+){0,2}?(?:verbs?|commands?|flags?|options?|switch(?:es)?|parameters?|endpoints?|apis?|modes?)\b", Ci, T)),
        // #151047 "newfloor slopes one flat plane only"; "only accepts", "supports only"
        ("only", new Regex($@"(?<![\w-])only\s+{CapVerb}\b|{CapVerb}\s+(?:[\w-]+\s+){{0,4}}?only\b(?!-)", Ci, T)),
        ("absence", AbsenceClaimGuard.ThingClaim),
    };

    /// <summary>Whether a record of this kind and source must cite git for a capability/absence claim.</summary>
    public static bool Applies(string kind, string? sourceKind) => kind != "decision" && sourceKind is not ("git" or "query");

    /// <summary>The first unexcused claim in the text, or null.</summary>
    public static Hit? Claim(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            Hit? first = null;
            var at = int.MaxValue;
            foreach (var (cls, rx) in Claims)
                foreach (Match m in rx.Matches(text))
                {
                    if (m.Index >= at) break;
                    var before = text[Math.Max(0, m.Index - 120)..m.Index];
                    if (AbsenceClaimGuard.Excused(text, m.Index, m.Index + m.Length, before, session: false)) continue;
                    var after = text[(m.Index + m.Length)..Math.Min(text.Length, m.Index + m.Length + 40)];
                    if (AbsenceClaimGuard.YetAfter.IsMatch(after) || AbsenceClaimGuard.YetBefore.IsMatch(before)) continue;
                    first = new Hit(cls, AbsenceClaimGuard.Squash(m.Value), AbsenceClaimGuard.SentenceOf(text, m.Index, m.Index + m.Length));
                    at = m.Index;
                    break;
                }
            return first;
        }
        catch (RegexMatchTimeoutException) { return null; }
    }

    /// <summary>The refusal for this record, or null when it may be written.</summary>
    public static Hit? Refusal(string kind, string? sourceKind, string text) => Applies(kind, sourceKind) ? Claim(text) : null;

    /// <summary>The refusal text. The record's own words are MASKED (SecretGuard) before they are clipped and printed: the
    /// sentence quoted may hold a credential value (row 9725 review).</summary>
    public static string Reason(Hit h, string? sourceKind) =>
        $"kor record (board row {BoardRow}): \"{Clip(SecretGuard.Mask(h.Phrase)!, 40)}\" in \"{Clip(SecretGuard.Mask(h.Sentence)!, 160)}\" is a capability or absence claim " +
        $"({h.Class}), and the source is {sourceKind ?? "none"}: - a run shows what one run saw, not what the code can do. Cite the code " +
        "the claim is about: --source git:<path of that code>[@rev] (freshness then marks the record stale when that file changes). " +
        "Ian's words go in as --kind decision; a DB row's absence is proved by --source query:SELECT ... . If it is not a claim about " +
        "the code, say what the run showed (\"the run of X returned no Y\") instead.";

    private static string Clip(string s, int n) => s.Length <= n ? s : s[..(n - 3)] + "...";
}
