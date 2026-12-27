namespace Kor.Operations.Framework.Recall;

/// <summary>
/// Board row 9680 (plan item C8): the recall hook's design variants, one code path for the live hook (<c>kor recall --hook --variant V</c>)
/// and the replay (<c>kor recall --replay ... --variant V</c>), so a variant measured is the variant that would run.
///   base         the hook before 26 Dec (<c>--variant base</c>): the top <c>--top</c> results over the floor on 3+ shared words, plus the job fix list.
///   current      a word result is shown only when one of its shared words NAMES a thing (<see cref="BrainRecall.Names"/>: a row, a job, a
///                record id, 150k) that the session's own prompts named before this moment (the current job or row).
///   cited        a record is shown only when an open board row cites it (#id in its What or DoneWhen); open board rows themselves as base.
///   prompt-only  nothing on PreToolUse at all (word results and job lists), only on UserPromptSubmit. Loses traps A and D by
///                construction (both are Bash moments) and the job fix list of a worked job (a Bash or Write moment).
///   specific     THE LIVE HOOK'S DEFAULT since 26 Dec (<see cref="RecallVariants.HookDefault"/>): a word result is shown only when it
///                shares 3+ RARE words with the moment (each in at most 40 indexed docs; a year is not one) and, a record, was written
///                (or last updated) within a day of the moment; open board rows need the rare words only.
///   specific-week the same within 7 days. Both chosen on the tuning part only (<see cref="SpecificWords"/>).
/// Job fix lists (<see cref="JobAsks"/>; since D9 only the standing-asks line on the hook) are not word results and are kept by every
/// variant but prompt-only.
/// </summary>
public enum RecallVariant { Base, Current, Cited, PromptOnly, Specific, SpecificWeek }

public static class RecallVariants
{
    public static readonly string[] Names = { "base", "current", "cited", "prompt-only", "specific", "specific-week" };

    public static RecallVariant Parse(string? s) => (s ?? "base").Trim().ToLowerInvariant() switch
    {
        "" or "base" => RecallVariant.Base,
        "current" => RecallVariant.Current,
        "cited" => RecallVariant.Cited,
        "prompt-only" => RecallVariant.PromptOnly,
        "specific" => RecallVariant.Specific,
        "specific-week" => RecallVariant.SpecificWeek,
        var x => throw new ArgumentException($"--variant takes one of {string.Join(", ", Names)}, not '{x}'"),
    };

    public static string Name(RecallVariant v) => Names[(int)v];

    /// <summary>What <c>kor recall --hook</c> runs with no <c>--variant</c> - the one place the live hook's variant is chosen, so no repo's
    /// settings.json changes. Row 9680 (Ian 26 Dec 18:2x "as recommended"): specific, measured 41 of 86 relevant on held-back (48%) against the
    /// logged base 9 of 112 (8%), at the cost of traps A and D (pinned in RecallVariantTrapTests) and recall 2 of 45 against 9 of 45.
    /// <c>--variant base</c> is the old hook. The replay (<c>--replay --variant</c>) names its variants and does not read this. Only the
    /// UserPromptSubmit/PreToolUse word results change: the Stop push-back reads no variant, and job fix lists are kept by specific.</summary>
    public const RecallVariant HookDefault = RecallVariant.Specific;

    /// <summary>The hook's variant: <paramref name="given"/> (<c>--variant</c>) when present, else <see cref="HookDefault"/>.</summary>
    public static RecallVariant ForHook(string? given) => given is null ? HookDefault : Parse(given);

    /// <summary>The words of a prompt that a "current" result must share: the ones that name one thing.</summary>
    public static IEnumerable<string> ContextWords(string prompt) => BrainRecall.Words(prompt ?? "").Where(BrainRecall.Names).Distinct(StringComparer.Ordinal);

    /// <summary>The ranked word results this variant lets through, in rank order (the floor and the ledger are applied after, by
    /// <see cref="BrainRecall.HookText"/>). <paramref name="context"/>: the session's named words so far (current); <paramref name="cited"/>:
    /// whether an open board row cites a record id (cited).</summary>
    public static List<BrainRecall.Ranked> Keep(RecallVariant v, string ev, IReadOnlyList<BrainRecall.Ranked> ranked, IReadOnlySet<string> context, Func<int, bool> cited,
                                                BrainRecall.Index? ix = null, DateTime? at = null) => v switch
    {
        RecallVariant.PromptOnly when ev == "PreToolUse" => new List<BrainRecall.Ranked>(),
        RecallVariant.Current => ranked.Where(r => r.Hit.Any(w => BrainRecall.Names(w) && context.Contains(w))).ToList(),
        RecallVariant.Cited => ranked.Where(r => r.Doc.Board || cited(r.Doc.Id)).ToList(),
        RecallVariant.Specific => ranked.Where(r => IsSpecific(r, ix!, at ?? DateTime.UtcNow, SpecificAgeDays)).ToList(),
        RecallVariant.SpecificWeek => ranked.Where(r => IsSpecific(r, ix!, at ?? DateTime.UtcNow, SpecificWeekAgeDays)).ToList(),
        _ => ranked.ToList(),
    };

    /// <summary>Chosen on the TUNING part of the 19-26 Dec measurement (row 9680; held-back not read): of 344 judged tuning pairs, a result
    /// sharing at least <see cref="SpecificWords"/> words that each appear in at most <see cref="SpecificDf"/> indexed docs (a year such as
    /// 2026 is not one), from a record written within a day of the moment, was relevant 16 of 18 (board rows, whose index line carries no
    /// date, exempt from the age test); within 7 days 19 of 25. A word in hundreds of docs (review, commit, kor, row) is what made 89% of
    /// the baseline's injections noise. THAT ESTIMATE DID NOT HOLD when the variant ran (filtering lets lower-ranked results into the top
    /// 3): judged as run, specific was 11 of 21 on tuning and 41 of 86 on held-back (48%), specific-week 42 of 98 held-back; recall on the
    /// held-back pool fell from base 9 of 45 to 2 of 45; traps A and D lost (both targets match on common words). The live hook's default
    /// since 26 Dec (<see cref="HookDefault"/>); row 9680 stays open toward 80% and traps A and D.</summary>
    public const int SpecificWords = 3, SpecificDf = 40;
    public const double SpecificAgeDays = 1, SpecificWeekAgeDays = 7;

    private static bool IsYear(string w) => w.Length == 4 && (w.StartsWith("19", StringComparison.Ordinal) || w.StartsWith("20", StringComparison.Ordinal)) && w.All(char.IsDigit);

    /// <summary>The specific rule for one result: enough rare shared words, and (a record) written recently. Needs the hit words' postings.</summary>
    public static bool IsSpecific(BrainRecall.Ranked r, BrainRecall.Index ix, DateTime at, double maxAgeDays)
    {
        var rare = r.Hit.Count(w => !IsYear(w) && ix.Postings.TryGetValue(w, out var l) && l.Count <= SpecificDf);
        if (rare < SpecificWords) return false;
        if (r.Doc.Board || r.Doc.AsOf is not { } written) return true;
        return (at - written.UtcDateTime).TotalDays <= maxAgeDays;
    }

    public static bool JobListsOn(RecallVariant v, string ev) => !(v == RecallVariant.PromptOnly && ev == "PreToolUse");

    /// <summary>Whether an open board row in <paramref name="ix"/> cites record <paramref name="id"/>: the id's postings (a 4+ digit number
    /// is a word, <see cref="BrainRecall.Words"/>) hold a board doc. Needs the id's postings loaded.</summary>
    public static bool CitedByOpenRow(BrainRecall.Index ix, int id) =>
        ix.Postings.TryGetValue(id.ToString(System.Globalization.CultureInfo.InvariantCulture), out var list) && list.Any(p => ix.Docs[p.Doc].Board);
}

/// <summary>The hook's word-and-job decision for one moment, shared by the live hook and the replay (row 9680): what it says, which refs
/// it shows, and the ledger keys it adds. The ledgers are the caller's (a file per session live, a set per session in the replay).</summary>
public static class RecallHookCore
{
    public sealed record Said(string Text, List<string> Delivered, List<string> JobKeys, List<(string Ref, string Shown, string Source)> Shown);

    public const string StandingKey = "standing";

    public static (HashSet<string> Terms, List<string> Worked) TermsFor(string text, string jobText)
    {
        var terms = BrainRecall.QueryWords(text);
        var worked = JobAsks.WorkedJobs(jobText ?? "");
        terms.UnionWith(JobAsks.TermsFor(worked));
        return (terms, worked);
    }

    public static Said? Say(string ev, string text, string jobText, BrainRecall.Index ix, ISet<string> delivered, ISet<string> jobsListed, int top, int leadChars,
                            RecallVariant variant, IReadOnlySet<string> context, Func<int, bool> cited, Func<BrainRecall.Ranked, bool>? existed = null,
                            DateTime? at = null)
    {
        var parts = new List<string>();
        var newDelivered = new List<string>();
        var jobKeys = new List<string>();
        if (BrainRecall.QueryWords(text).Count >= BrainRecall.MinTermsHit)
        {
            IEnumerable<BrainRecall.Ranked> all = BrainRecall.Rank(text, ix);
            if (existed is not null) all = all.Where(existed);
            var kept = RecallVariants.Keep(variant, ev, all.ToList(), context, cited, ix, at);
            var say = BrainRecall.HookText(kept, delivered, top, leadChars, out var refs);
            if (say is not null) { newDelivered.AddRange(refs); parts.Add(say); }
        }
        if (RecallVariants.JobListsOn(variant, ev))
        {
            var standingShown = jobsListed.Contains(StandingKey);
            foreach (var job in JobAsks.WorkedJobs(jobText ?? "").Where(j => !jobsListed.Contains(j)))
            {
                var say = JobAsks.HookText(JobAsks.For(job, ix), !standingShown);
                if (say is null) continue;
                parts.Add(say);
                jobKeys.Add(job);
                if (!standingShown && say.Contains("IAN'S STANDING ASKS", StringComparison.Ordinal)) { jobKeys.Add(StandingKey); standingShown = true; }
            }
        }
        if (parts.Count == 0) return null;
        var all2 = string.Join("\n", parts);
        return new Said(all2, newDelivered, jobKeys, RecallReplayLog.RefsIn(all2));
    }
}
