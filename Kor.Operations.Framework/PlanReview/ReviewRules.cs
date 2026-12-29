using System.Text;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Plan;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// IAN'S PLAN step 6 (Ian 14 Dec, #153082: "so we DON'T have two fucking parallel systems"): Framework
/// tools/plan_review_guard.py ported whole to C#, rule for rule and pattern for pattern (read at Framework b908094). This
/// file holds the TEXT rules - what a helper brief, an order or a board row owes - with no file, process or database
/// access except Rule C's whole-check files (<see cref="WholeCheck"/>). The grammar shared with item 6's plan-step rule
/// (starts_work, _ordered, PRODUCT_RUN, COST_VALUE ...) is <see cref="OrderText"/>'s, never a second copy.
/// Each method's COVERS / DOES NOT COVER / SAME-CLASS MISS is the Python docstring's, kept below.
/// Python semantics kept on purpose: whitespace is Python's str.split() set (<see cref="Py.Collapse"/>), lengths count
/// code points (len()), and a Python slice [:n] is cut by code points.
/// </summary>
public static class ReviewRules
{
    private static readonly TimeSpan T = TimeSpan.FromSeconds(2);
    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const RegexOptions IM = RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant;
    private const RegexOptions C = RegexOptions.CultureInvariant;

    /// <summary>ORDER_CHARS: a short reply ("go with A", a path update) passes; an order does not.</summary>
    public const int OrderChars = 400;

    public static readonly Regex BoardInsert = new(@"\binsert\s+(?:into\s+)?(?:\[?korstandards\]?\.)?\[?oversight\]?\.\[?commitment\]?\b", I, T);
    public static readonly Regex Verdict = new(@"^[ \t]*(?:\*\*)?VERD[Iiİı]CT:[ \t]*(GO|CHANGE)\.?(?:\*\*)?(?:[ \t]*[-–—][^\r\n]*?)?" +
                                               @"(?:\*\*)?\.?[ \t]*\r?$", IM, T);
    // D9 F1.7: also an explicit 'Time budget:' field at a sentence start ("... no tests. Time budget: 5 minutes."); a bare
    // inline 'Budget:' mid-line is still not a Cost line (part A's right 21138/23689)
    public static readonly Regex CostLine = new(@"(?:^[ \t]*(?:[-*#]+[ \t]*)?(?:Cost|Budget)|(?:^|(?<=[.;!?][ \t]+))[ \t]*Time[ \t]+budget):[ \t]*([^\r\n]*)", IM, T);

    // ---- row 9648: boundaries ------------------------------------------------------------------------------------
    private static readonly Regex TimeValue = new(@"(?<![\w.])\d+(?:\.\d+)?[ \t]*(?:min(?:ute)?s?|h(?:r|our)?s?)\b", I, T);
    private static readonly Regex TimeLine = new(@"\b(?:(?:Cost|Budget)\b:?|(?:Time(?:[ \t]+estimate)?|Estimate|Duration|ETA|(?:Hard[ \t]+)?cap" +
                                                 @"|Time-?box):)[ \t]*([^\r\n]*)", I, T);
    private const string Count = @"(?:\d{1,3}(?!\d)|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve)";
    private const string NotDate = @"(?![ \t]+(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*\b)";
    private const string Noun = @"[A-Za-z][\w'/-]*";
    private const string At = @"(?<![\w.$/\\-])";
    private static readonly Regex CountedScope = new(string.Join("|",
        @"^[ \t]*(?:[-*#]+[ \t]*)?(?:your[ \t]+)?Scope:[^\r\n]{0,40}?" + At + Count + NotDate + @"[ \t]+[A-Za-z]",
        @"\bscope\b[^.;\r\n]{0,40}?" + At + @"\d{1,3}(?!\d)" + NotDate + @"[ \t]+[A-Za-z]",
        @"(?-i:\bexactly[ \t]+(?:ONE|TWO|THREE|FOUR|FIVE|SIX|SEVEN|EIGHT|NINE|TEN|ELEVEN|TWELVE)[ \t]+[a-z])",
        At + Count + @"[ \t]+(?:" + Noun + @"[ \t]+){0,3}" + Noun + @"(?:[ \t]+(?:below|above|listed))?[ \t]*,?[ \t]*counted\b",
        @"\b(?:the|these|those|all)[ \t]+" + Count + NotDate + @"[ \t]+(?:" + Noun + @"[ \t]+){0,3}?(?:below|above|listed)\b",
        @"\bthat[ \t]+is[ \t]+" + Count + @"[ \t]+" + Noun,
        At + @"\d{1,3}[ \t]+items?\b",
        // D9 F1.8: a counted heading the other way round, at a line start: 'ITEMS, 6:'
        @"^[ \t]*(?:[-*#]+[ \t]*)?(?:items|steps|parts|tasks|findings|rows|checks)[ \t]*,?[ \t]*\d{1,3}(?!\d)[ \t]*:"), IM, T);
    // D9 F1.10: a scope the worker counts FIRST from named files ('Scope: the class A rows ... in ledger-1.md ..., counted by
    // you first'), only with a progress line that reports X of Y - the count is fixed before the work and reported
    private static readonly Regex CountFirstScope = new(@"^[ \t]*(?:[-*#]+[ \t]*)?(?:your[ \t]+)?Scope:[^\r\n]*?[\w-]\.(?:md|txt|csv|json|sql|log)\b" +
                                                        @"[^\r\n]*?\b(?:counted[ \t]+(?:by[ \t]+you[ \t]+)?first|count[ \t]+(?:them|it|these|those)[ \t]+first)\b", IM, T);
    private static readonly Regex XOfY = new(@"\bX[ \t]+of[ \t]+Y\b", C, T);
    private static readonly Regex ProgressWord = new(@"(?<![\w.\\/-])(?<!\bin )(?<!\bshows )(?<!/ )progress(?![\w-]|\.[A-Za-z]|[ \t]*/|[ \t]+bar\b)" +
                                                     @"|progress\.[A-Za-z]{2,4}\b[ \t]*[(:,-]?[ \t]*(?:one|a|1)[ \t]+line[ \t]+" +
                                                     @"(?=per\b|every\b|after[ \t]+each\b)", I, T);
    // D9 F1.9: also a completion event ('when each part is written', 'as each item finishes') and an explicit final-only
    // report ('report once at the end', 'none needed beyond your final report'). A progress line naming only where it
    // goes ('one line appended to progress.md', part A's right 21345) still names no when.
    private static readonly Regex ProgressWhen = new(@"\b(?:per|every|after[ \t]+each)\b" +
                                                     @"|\b(?:when|as)[ \t]+each[ \t]+[A-Za-z][\w-]*[ \t]+(?:finishes|ends|completes|is[ \t]+(?:written|done|finished|complete))\b" +
                                                     @"|\breport[ \t]+(?:only[ \t]+)?once\b[^.;\r\n]{0,20}?\bat[ \t]+the[ \t]+end\b" +
                                                     @"|\bnone[ \t]+needed[ \t]+(?:beyond|but|except)[ \t]+(?:your|the)[ \t]+final[ \t]+(?:report|reply)\b", I, T);
    private static readonly Regex ProgressUnit = new(@"\b(?:per|every|after[ \t]+each|(?:when|as)[ \t]+each)[ \t]+([A-Za-z][\w-]*)", I, T);
    private static readonly Regex SentenceSplit = new(@"(?<=[.;!?])[ \t]+|\r?\n", C, T);
    // D9 F1.9: a labelled 'Progress:' line is read whole, across its semicolons ('Progress: none needed; report once at the end.')
    private static readonly Regex ProgressLabelLine = new(@"^[ \t]*(?:[-*#]+[ \t]*)?Progress:[^\r\n]*", IM, T);

    public static readonly IReadOnlyList<(string Key, string Text)> BoundaryParts = new[]
    {
        ("time", "(a) a time in minutes or hours, on the Cost:/Budget: line or a Time: line - e.g. 'Cost: 1) 90 min; 2) one " +
                 "worker' ('1 Codex run' or '2) one worker' is not a time)"),
        ("scope", "(b) a counted scope - e.g. 'Scope: 5 items, counted.' or 'the 13 gates below, counted'"),
        ("progress", "(c) a progress instruction saying when - e.g. 'Progress: one line per item (item, X of Y, minutes to " +
                     "done) to your board row.' or 'a progress line every 15 min'"),
    };

    public const string CostRefusal = "PLAN REVIEW: a helper brief needs a Cost: or Budget: line with a number and its unit " +
                                      "(time, run count or amount), for example Cost: about 20 min, 1 Codex run; Budget: $5; " +
                                      "Budget: USD 2. Optional line prefixes: -, * or #.";

    /// <summary>has_cost_line: a Cost:/Budget: line (at a line start) holding a COST_VALUE.</summary>
    public static bool HasCostLine(string? text) =>
        CostLine.Matches(text ?? "").Any(m => OrderText.CostValue.IsMatch(m.Groups[1].Value));

    /// <summary>boundaries_missing (row 9648): which of 'time', 'scope', 'progress' a helper brief lacks.
    /// COVERS / DOES NOT COVER / SAME-CLASS MISS: the Python docstring (a time after Cost/Budget or a Time:-like label; a
    /// counted scope by COUNTED_SCOPE or the progress unit counted; a progress sentence with per/every/after each). DOES NOT
    /// COVER whether the time, count or cadence is true; a negated instruction passes; a time in words or days fails.
    /// D9 (26 Dec): a 'Time budget:' field at a sentence start; an 'ITEMS, 6:' heading; a count-first scope over named files
    /// reported X of Y; a labelled Progress: line read whole, with a completion event or a final-only report as its when.
    /// SAME-CLASS MISS: 'Progress: on completion of each deliverable' and 'Scope: ... counted: (1) to (9) = 10' still fail.</summary>
    public static List<string> BoundariesMissing(string? text)
    {
        text ??= "";
        var missing = new List<string>();
        if (!TimeLine.Matches(text).Any(m => TimeValue.IsMatch(m.Groups[1].Value))) missing.Add("time");
        var sentences = SentenceSplit.Split(text).Concat(ProgressLabelLine.Matches(text).Select(m => m.Value));
        var progress = sentences.Where(s => ProgressWord.IsMatch(s) && ProgressWhen.IsMatch(s)).ToList();
        var units = progress.SelectMany(s => ProgressUnit.Matches(s).Select(m => m.Groups[1].Value)).ToList();
        if (!CountedScope.IsMatch(text) && !units.Any(u =>
                Regex.IsMatch(text, At + Count + NotDate + @"[ \t]+" + Regex.Escape(u) + @"(?:e?s)?\b", I, T))
            && !(CountFirstScope.IsMatch(text) && progress.Any(s => XOfY.IsMatch(s))))
            missing.Add("scope");
        if (progress.Count == 0) missing.Add("progress");
        return missing;
    }

    /// <summary>brief_shape_reason: the refusal for a non-read-only brief lacking its Cost:/Budget: line or a boundary.</summary>
    public static string? BriefShapeReason(string? text)
    {
        var missing = BoundariesMissing(text);
        var cost = HasCostLine(text);
        if (cost && missing.Count == 0) return null;
        var parts = new List<string>();
        if (!cost) parts.Add(CostRefusal);
        if (missing.Count > 0)
        {
            var lacks = string.Join("; ", BoundaryParts.Where(p => missing.Contains(p.Key)).Select(p => p.Text));
            parts.Add("BRIEF BOUNDARIES (row 9648, Ian 3 Dec: \"Part of the creation of these should give exact " +
                      $"boundaries - including a time estimate and a progress update.\"): this helper brief lacks {lacks}.");
        }
        return string.Join(" ", parts);
    }

    // ---- row 9490 (2): PRODUCT RUN -------------------------------------------------------------------------------
    private static readonly Regex ProvesLine = new(@"^[ \t]*(?:[-*#]+[ \t]*)?Proves:[ \t]*\S", IM, T);
    private static readonly Regex CheaperLine = new(@"^[ \t]*(?:[-*#]+[ \t]*)?Cheaper proof:[ \t]*\S", IM, T);

    /// <summary>product_run_missing: the run phrase an ordered product run names when Proves:/Cheaper proof: are missing.
    /// COVERS virtual_drafter or kor-drafter run/check-plot, --sample, an invoked send-set, '&lt;Revit|ETABS|SAFE&gt; [sample|full] run(s)',
    /// 'run ... in Revit|ETABS|SAFE'. DOES NOT COVER a run named another way, a negated or parenthesised run word, a false
    /// Proves: line. SAME-CLASS MISS: 'kick off 31218 on 302N'.</summary>
    public static string? ProductRunMissing(string? text)
    {
        text ??= "";
        foreach (Match m in OrderText.ProductRun.Matches(text))
            if (OrderText.Ordered(text, m))
                return ProvesLine.IsMatch(text) && CheaperLine.IsMatch(text) ? null : m.Value;
        return null;
    }

    // ---- row 9679: Rules A and B ---------------------------------------------------------------------------------
    public static readonly Regex Job = new(@"(?<![#\w.,])(?<![Rr]ow )(?<![Rr]ows )(?<![Rr]ecord )\d{5}\b(?![.,]\d)", C, T);
    private static readonly Regex ChainRun = new(
        @"\bwriters(?:-run\.sh)?\b(?!-)" +
        @"|\bledger-run\.sh\b|\bledger\s+\(?standard\b" +
        @"|\b(?:re-?run|rebuild)\s+the\s+(?:full\s+|whole\s+)?ledger\b" +
        @"|\bre-?render\b" +
        @"|\bre-?apply\b|\bapply\b[^.\r\n]{0,40}?\bon\s+top\s+of\b|\bon\s+top\s+of\s+(?:the\s+)?s\d+\w*\b|\binto\s+s\d+\w*\\" +
        @"|\bre-?run\s+the\s+(?:\w+\s+)?chain\b" +
        @"|\brebuild\s+(?:the\s+|all\s+|every\s+)?(?:\d+\s+)?(?:[\w']+\s+){0,2}models?\b|\brebuild\s+the\s+\d+\b", I, T);
    private static readonly Regex FixTableLine = new(@"^[ \t]*(?:[-*#]+[ \t]*)?Fix table:[^\r\n]*?\S+\.[A-Za-z]{2,5}\b", IM, T);
    private static readonly Regex ReusesLine = new(@"^[ \t]*(?:[-*#]+[ \t]*)?Reuses:[ \t]*\S", IM, T);
    private static readonly Regex SingleApplyLine = new(@"^[ \t]*(?:[-*#]+[ \t]*)?Single apply:[ \t]*\S", IM, T);
    private static readonly Regex WhyFreshLine = new(@"^[ \t]*(?:[-*#]+[ \t]*)?Why fresh:[ \t]*\S", IM, T);

    /// <summary>job_numbers: the 5-digit jobs a text names, first seen first, each once.</summary>
    public static List<string> JobNumbers(string? text)
    {
        var out_ = new List<string>();
        foreach (Match m in Job.Matches(text ?? ""))
            if (!out_.Contains(m.Value)) out_.Add(m.Value);
        return out_;
    }

    private static string SentenceBefore(string text, int index) =>
        OrderText.Aside.Replace(OrderText.SentenceEnd.Split(text[..index])[^1], "");

    /// <summary>chain_phrase: the first CHAIN_RUN phrase the text ORDERS (no negation anywhere earlier in its sentence).</summary>
    public static string? ChainPhrase(string? text)
    {
        text ??= "";
        foreach (Match m in ChainRun.Matches(text))
            if (OrderText.Ordered(text, m) && !OrderText.Negation.IsMatch(SentenceBefore(text, m.Index)))
                return m.Value;
        return null;
    }

    /// <summary>chain_run_missing (Rule A): (job, phrase) for a brief that names a job and orders a re-run of its chain
    /// without 'Fix table:' + 'Reuses:' or 'Single apply:'. DOES NOT COVER a job without 5 digits, a re-run named another
    /// way, a negated/parenthesised chain word, a SendMessage or board row. SAME-CLASS MISS: 'finish S8 and close the gate'.</summary>
    public static (string Job, string Phrase)? ChainRunMissing(string? text)
    {
        text ??= "";
        var jobs = JobNumbers(text);
        var phrase = jobs.Count > 0 ? ChainPhrase(text) : null;
        if (phrase is null || SingleApplyLine.IsMatch(text) || (FixTableLine.IsMatch(text) && ReusesLine.IsMatch(text))) return null;
        return (jobs[0], phrase);
    }

    public static string ChainReason((string Job, string Phrase) found) =>
        $"FIX ONCE (row 9679, Ian 9 Dec: \"make damn fucking sure it's rectified\"): this helper brief names job " +
        $"{found.Job} and re-runs its chain ('{found.Phrase}') but lacks a 'Fix table:' line (the job's ONE fix table file) and " +
        "a 'Reuses:' line (the prior outputs it reuses, not re-derives), or a 'Single apply:' line (this is the " +
        "job's one apply of the whole table). On 9 Dec 31097 each pass re-applied every earlier correction, re-ran " +
        "writers and the full ledger, and parallel passes collided. Add the lines, or send rows-only work.";

    /// <summary>One earlier fresh helper on a job (the per-session ledger's 'job:&lt;n&gt;' entry).</summary>
    public sealed record JobEntry(string? Description, string? Sha, string? At);

    /// <summary>fresh_helper_missing (Rule B): (job, earlier entry) when this brief names a job an earlier helper in this
    /// session had, orders a re-run of its chain and has no 'Why fresh:' line. DOES NOT COVER a second helper that re-runs
    /// no chain, a later session, no session id, a job without 5 digits, a false 'Why fresh:'.</summary>
    public static (string Job, JobEntry Entry)? FreshHelperMissing(string? text, IReadOnlyDictionary<string, JobEntry?> earlier)
    {
        text ??= "";
        if (WhyFreshLine.IsMatch(text) || ChainPhrase(text) is null) return null;
        foreach (var job in JobNumbers(text))
            if (earlier.TryGetValue(job, out var e) && e is not null) return (job, e);
        return null;
    }

    public static string FreshReason((string Job, JobEntry Entry) found) =>
        $"FRESH HELPER (row 9679, Ian 9 Dec): this session already launched a helper on job {found.Job} " +
        $"('{(string.IsNullOrEmpty(found.Entry.Description) ? "?" : found.Entry.Description)}' at {(string.IsNullOrEmpty(found.Entry.At) ? "?" : found.Entry.At)}). Resume it (SendMessage to it) or reuse " +
        "its outputs; a second fresh helper on the same job needs a 'Why fresh:' line saying why it does not " +
        "resume or reuse. On 9 Dec 31097 ~12 cold helpers each re-read the same results and rebuilt them.";

    // ---- row 9681: Rule C (the text half; the files are WholeCheck's) ---------------------------------------------
    // 27 Dec (BRIEF-IANS-METHODS item 1): "fix nothing" orders no fix (the 31097 parking look briefs, 15 Dec, refused six times), and
    // neither does "fix with it" (a status reply's heading, 27 Dec)
    private static readonly Regex FixOrder = new(@"(?<!-)\b(?:fix|correct|apply)\b(?!-)(?![ \t]+table:)(?![ \t]+(?:nothing|none)\b)(?![ \t]+with[ \t]+(?:it|this|that|them)\b)" +
                                                 @"(?![ \t]+(?:(?:any|a|the|every|all|each|its|your|their|both|two|three|those)[ \t]+){0,2}" +
                                                 @"(?:[""'‘’]?changes\b|blocking\b|review\b|review-\d+|minors?\b|findings?\b|[^.\r\n]{0,25}?\bverdicts?\b))", I, T);
    public static readonly Regex AnalysisModel = new(@"(?i:\b(?:e2k|f2k|etabs|model-audit|ledgers?|writers?)\b)|\bSAFE\b", C, T);

    /// <summary>fix_phrase: a Rule A chain phrase, or fix/correct/apply at a clause head, ordered and not negated.</summary>
    public static string? FixPhrase(string? text)
    {
        text ??= "";
        var phrase = ChainPhrase(text);
        if (phrase is not null) return phrase;
        foreach (Match m in FixOrder.Matches(text))
            if (OrderText.ImperativeHead.IsMatch(text[..m.Index]) && OrderText.Ordered(text, m)
                && !OrderText.Negation.IsMatch(SentenceBefore(text, m.Index)))
                return m.Value;
        return null;
    }

    // where a sentence ends for fix_jobs: a mark before white space, or a line end. The "." inside Program.cs is no end - it cut "Do not
    // touch tools/SafeOpenCheck/Program.cs, docs/codex/CODEX-60077-*" in two, and 60077 read as the job to fix (27 Dec)
    private static readonly Regex FixSentenceEnd = new(@"[.!?](?=\s|\z)|\n", C, T);
    // "... and jobs/60077-01-927-main are not ours: leave them", "leave jobs/60077-01-927-main alone"
    private static readonly Regex HandsOff = new(@"\bnot[ \t]+(?:ours|mine|yours)\b|\bleave\b[^.\r\n]*\balone\b", I, T);

    /// <summary>fix_jobs: the jobs a fix could be FOR - named once outside parentheses on its line, in a sentence
    /// (<see cref="FixSentenceEnd"/>) with no negation and no <see cref="HandsOff"/> words. DOES NOT COVER a do-not-touch list whose
    /// "do not" is on an earlier line or sentence. SAME-CLASS MISS: "Out of scope:\n- jobs/60077-01-927-main".</summary>
    public static List<string> FixJobs(string? text)
    {
        text ??= "";
        var out_ = new List<string>();
        foreach (Match m in Job.Matches(text))
        {
            var job = m.Value;
            if (out_.Contains(job)) continue;
            var lineHead = text[..m.Index].Split('\n')[^1];
            if (lineHead.Count(c => c == '(') > lineHead.Count(c => c == ')')) continue;
            var start = FixSentenceEnd.Matches(text[..m.Index]).LastOrDefault() is { } before ? before.Index + 1 : 0;
            var end = FixSentenceEnd.Match(text, m.Index + m.Length) is { Success: true } after ? after.Index : text.Length;
            var sentence = OrderText.Aside.Replace(text[start..end], "");
            if (!OrderText.Negation.IsMatch(sentence) && !HandsOff.IsMatch(sentence)) out_.Add(job);
        }
        return out_;
    }

    public static string WholeReason((string Job, string Phrase, string Missing) found, string what = "helper brief") =>
        $"WHOLE CHECK FIRST (Rule C, row 9681, Ian 9 Dec: \"You need to make sure Framework understands this work\"): this " +
        $"{what} orders a fix on job {found.Job} ('{found.Phrase}') but {found.Missing}. Run the job's whole check on the models it " +
        "will fix, in C:\\VIsual Studio Projects\\KOR.Drafter: python -I tools/virtual_drafter.py sweep-gate --whole " +
        $"{found.Job} [--models <folder>]. Then add 'Whole check: <its WHOLE-CHECK-<sha8>.md>' and 'Fixes: <the check ids " +
        "from it this pass fixes>'. On 9 Dec 31097 each check ran only after a fix pass, so faults came in waves.";

    // ---- SendMessage --------------------------------------------------------------------------------------------
    private static readonly Regex HandoverMsg = new(@"\b(?:new|outgoing|incoming|successor)\s+(?:Framework\s+)?coordinator\b|\(outgoing\b" +
                                                    @"|\byou\s+can\s+close\b", I, T);

    public static bool CoordinatorHandover(string? msg) => HandoverMsg.IsMatch(msg ?? "");

    /// <summary>send_decision: (what, "review") when the exact text owes a GO review, (what, "run-lines") when only the
    /// Proves:/Cheaper proof: lines are owed, else null. trim=false is the rule before 3 Dec (replay only).</summary>
    public static (string What, string Kind)? SendDecision(string msg, string to, string? role, bool trim = true)
    {
        var what = OrderText.OrderTarget(msg, to, () => role);
        if (what is null) return null;
        if (Py.Len(Py.Collapse(msg)) > OrderChars && (!trim || OrderText.StartsWork(msg) is not null)) return (what, "review");
        return ProductRunMissing(msg) is not null ? (what, "run-lines") : null;
    }

    // ---- row 10368 (Ian #157387, 20 Dec): a follow-up inside a GO'd job ----------------------------------------------
    /// <summary>FOLLOW_UP_CHARS: a follow-up order to a helper whose brief holds a GO is "short" up to here (collapsed code
    /// points). The V41 release's 23 orders (session faaa26e2) ran 169-2,935.</summary>
    public const int FollowUpChars = 2000;

    private static readonly Regex CostLabel = new(@"\b(?:Cost|Budget):", I, T);
    private static readonly Regex CostClause = new(@"(?<!(?:^|\s)\d{1,2})\.(?=\s|$)|;|\s(?=(?:Scope|Serves|Progress|Proves|Done when|Cost|Budget):)", I, T);

    /// <summary>follow_up_inside_go: null when this order may ride on its job's GO'd brief - at most
    /// <see cref="FollowUpChars"/>, no Cost:/Budget: with a number (a new budget is new work), no NEW board row ordered;
    /// else why it is new work. Whether the job's brief holds a GO is the caller's (<see cref="PlanReviewGate.Lookups.GoBrief"/>).
    /// DOES NOT COVER: new work phrased inside the old budget ("also rebuild X") - the brief's GO is trusted to bound it;
    /// a product run is still owed its Proves:/Cheaper proof: lines by the caller.</summary>
    public static string? NewWorkInFollowUp(string msg)
    {
        var len = Py.Len(Py.Collapse(msg));
        if (len > FollowUpChars) return $"it is {len} characters (a follow-up is at most {FollowUpChars})";
        // the Cost:/Budget: value is read to its first sentence end: "Cost: inside the brief's budget. Scope: 2 checks, 20 min"
        // stays inside the budget (a one-paragraph order would otherwise lend the line every later number)
        foreach (Match m in CostLabel.Matches(msg))
        {
            var rest = msg[(m.Index + m.Length)..];
            var eol = rest.IndexOfAny(new[] { '\r', '\n' });
            var value = CostClause.Split(eol < 0 ? rest : rest[..eol])[0];
            // D9 F1.12: "Cost: inside the brief's budget (67 of 180 minutes used)" restates the job's budget; the numbers in
            // its one parenthesis are what was used or what the brief holds, not a new allocation
            if (InsideBudget.IsMatch(value)) continue;
            if (OrderText.CostValue.IsMatch(value)) return $"it opens a new budget ('{Py.Head(Py.Collapse(m.Value + value), 40)}')";
        }
        foreach (Match m in OrderText.NewBoardRow.Matches(msg))
            if (OrderText.Ordered(msg, m)) return $"it orders a new board row ('{m.Value}')";
        return null;
    }

    /// <summary>D9 F1.12: a Cost/Budget value that is ONLY "inside/within the brief's|order's|job's budget", with at most one
    /// parenthesis after it. DOES NOT COVER whether the parenthesis's numbers are true (1 of 9999 minutes used passes).</summary>
    private static readonly Regex InsideBudget = new(@"^[ \t]*(?:inside|within)[ \t]+(?:the[ \t]+|your[ \t]+|its[ \t]+)?(?:brief|order|job)(?:'s|’s)?[ \t]+" +
                                                     @"(?:own[ \t]+)?budget[ \t]*(?:\([^()\r\n]*\))?[ \t]*$", I, T);

    // ---- D9 F1.1 (26 Dec): an Agent launch that defers to a GO'd brief file ------------------------------------------
    /// <summary>The prompt designates a brief of its own: 'your brief', 'your whole brief', 'your full brief'.</summary>
    public static readonly Regex BriefPointer = new(@"\byour[ \t]+(?:whole[ \t]+|full[ \t]+|own[ \t]+)?brief\b", I, T);
    // the wrapper's restated boundary lines (the brief's GO already covers what they restate)
    private static readonly Regex BoundaryLabelLine = new(@"^[ \t]*(?:[-*#]+[ \t]*)?(?:Goal|Done[ \t]+when|Scope|Cost|Budget|Time[ \t]+budget|Progress|Serves)\b[^:\r\n]{0,20}:[^\r\n]*", IM, T);
    private static readonly Regex NamedFile = new(@"\S+\.(?:md|txt)\b", I, T);

    private static double Minutes(Match time)
    {
        var m = Regex.Match(time.Value, @"(\d+(?:\.\d+)?)[ \t]*([A-Za-z])", C, T);
        var n = double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        return char.ToLowerInvariant(m.Groups[2].Value[0]) == 'm' ? n : n * 60;
    }

    /// <summary>D9 GA item 1: a count of things - a number, up to two qualifying words, then a counted noun ('3 confirm runs',
    /// '1 build-and-test round', '9 review calls', '2 Codex runs') - or an amount ($1.10, USD 2). Times are not counts.</summary>
    private static readonly Regex CountValue = new(@"(?<![\w.$])(?<n>\d+(?:\.\d+)?)[ \t]+(?<q>(?:[A-Za-z][\w/-]*[ \t]+){0,2}?)" +
        @"(?<u>runs?|calls?|reviews?|sessions?|installs?|migrations?|passes|pass|rounds?|attempts?|retries|retry|commits?|workers?|helpers?|deploys?|builds?|queries|query|publishes|publish)\b" +
        @"|\$[ \t]*(?<usd>\d+(?:\.\d+)?)\b|\bUSD[ \t]+(?<usd>\d+(?:\.\d+)?)\b", I, T);

    /// <summary>The counts and amounts of a text, as (its words, a key: number, qualifiers and singular noun, lower case).</summary>
    private static IEnumerable<(string Shown, string Key)> CountsWithText(string? text)
    {
        foreach (Match m in CountValue.Matches(text ?? ""))
        {
            if (m.Groups["usd"].Success) { yield return (m.Value, "usd " + Number(m.Groups["usd"].Value)); continue; }
            var unit = m.Groups["u"].Value.ToLowerInvariant() switch
            {
                "passes" => "pass", "retries" => "retry", "queries" => "query", "publishes" => "publish",
                var u when u.EndsWith('s') => u[..^1],
                var u => u,
            };
            yield return (m.Value, Number(m.Groups["n"].Value) + " " + Py.Collapse(m.Groups["q"].Value).ToLowerInvariant() + (m.Groups["q"].Length > 0 ? " " : "") + unit);
        }
    }

    private static string Number(string n) => double.Parse(n, System.Globalization.CultureInfo.InvariantCulture).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static HashSet<string> Counts(string? text) => CountsWithText(text).Select(c => c.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>A count the brief states in another word order: its words then, within three words, its number as a whole
    /// number ('6 confirm run' in "also confirm runs 4 to 6"), or its number then, within two words, its words. An amount
    /// must be in the brief as an amount.</summary>
    private static bool BriefSentenceHolds(string briefText, string key)
    {
        if (key.StartsWith("usd ", StringComparison.Ordinal)) return false;
        var space = key.IndexOf(' ');
        var (n, words) = (Regex.Escape(key[..space]), Regex.Escape(key[(space + 1)..]));
        var near = new Regex($@"(?<![\w.]){n}\s+(?:[^\s.;!?]+\s+){{0,2}}{words}(?:e?s)?\b|\b{words}(?:e?s)?(?:\s+[^\s.;!?]+){{0,3}}?\s+{n}(?!\w|\.\d)", C, T);
        return near.IsMatch(Py.Collapse(briefText).ToLowerInvariant());
    }

    /// <summary>Every time (in minutes) on a Cost:/Budget:/Time:-like line of the text (<see cref="TimeLine"/>).</summary>
    public static List<double> BudgetMinutes(string? text) =>
        TimeLine.Matches(text ?? "").SelectMany(m => TimeValue.Matches(m.Groups[1].Value)).Select(Minutes).ToList();

    /// <summary>wrapper_adds_work: null when an Agent prompt that names a GO'd brief (<paramref name="briefText"/>) only hands
    /// that brief over, else why it adds work of its own: over <see cref="FollowUpChars"/>; a Serves/Goal/Done when/Scope/
    /// Cost/Budget/Progress line BEFORE its 'your brief' (a brief of its own, owing its own review); a time on its Cost/Budget/Time
    /// lines above the brief's largest; a count or amount on its Cost/Budget line (<see cref="CountValue"/>: 'N [two words]
    /// runs/calls/reviews/sessions/rounds/...', $N, USD N) that the brief does not hold as a whole value (D9 GA: '2 Codex runs'
    /// is not held by '12 Codex runs'; '6 confirm runs' is held by a brief sentence 'confirm runs 4 to 6'); a
    /// new board row; a product run; or a work word (run, build, push, deploy, commit, edit ...) at a clause head outside its
    /// restated Goal/Done when/Scope/Cost/Budget/Progress/Serves lines (the brief's own path blanked).
    /// DOES NOT COVER: work phrased without a work word ("also do X"); a brief changed after this read and before the
    /// helper reads it; a restated Goal that widens the brief's; a count of a noun not in <see cref="CountValue"/>'s list
    /// ('5 Revit opens'), or written in words ('two more runs'); a count on a line other than Cost/Budget.
    /// SAME-CLASS MISS: "Read it whole and carry it out; then tidy the other worktrees" passes (no work word).</summary>
    public static string? WrapperAddsWork(string prompt, string briefText)
    {
        var len = Py.Len(Py.Collapse(prompt));
        if (len > FollowUpChars) return $"it is {len} characters (a wrapper is at most {FollowUpChars})";
        // a hand-over names its brief FIRST; a prompt that opens with its own Serves/Cost/Scope/Progress lines and names the
        // brief after them is a brief of its own (part A's right 20775, 20776, 21008, 21009, 21346, 21350)
        var pointer = BriefPointer.Match(prompt);
        var label = BoundaryLabelLine.Match(prompt);
        if (pointer.Success && label.Success && label.Index < pointer.Index)
            return "it gives its own boundary lines before it names the brief ('" + Py.Head(Py.Collapse(label.Value), 40) + "'), so it is a brief of its own";
        var briefTimes = BudgetMinutes(briefText);
        foreach (var t in BudgetMinutes(prompt))
            if (briefTimes.Count == 0 || t > briefTimes.Max())
                return briefTimes.Count == 0 ? $"it gives a time ({t:0.#} min) and the brief gives none"
                                             : $"its time ({t:0.#} min) is more than the brief's ({briefTimes.Max():0.#} min)";
        // D9 GA item 1 (review 7143's MINORs 2 and 3): each count or amount on the wrapper's Cost/Budget lines must be one the
        // brief holds as a whole value - '2 Codex runs' is not inside '12 Codex runs' - and a count of any listed thing is read,
        // not only the 'N runs' OrderText.CostValue matches ('6 confirm runs', '10 live runs', '9 review calls')
        var briefCounts = Counts(briefText);
        foreach (Match line in OrderText.InlineCost.Matches(prompt))
            foreach (var (shown, key) in CountsWithText(line.Groups[1].Value))
                if (!briefCounts.Contains(key) && !BriefSentenceHolds(briefText, key))
                    return $"it adds a budget the brief does not hold ('{shown}')";
        foreach (Match m in OrderText.NewBoardRow.Matches(prompt))
            if (OrderText.Ordered(prompt, m)) return $"it orders a new board row ('{m.Value}')";
        if (ProductRunMissing(prompt) is { } run) return $"it names a product run ('{run}')";
        var body = NamedFile.Replace(BoundaryLabelLine.Replace(prompt, ""), "the-brief");
        foreach (Match m in OrderText.StartsWorkWords.Matches(body))
            if (OrderText.ImperativeHead.IsMatch(body[..m.Index]) && OrderText.Ordered(body, m))
                return $"it orders work of its own ('{m.Value}')";
        return null;
    }

    public const string FollowUpHint = " A FOLLOW-UP inside a job whose brief already holds a GO passes unreviewed (row 10368): " +
                                       "sent to a helper this session launched on that GO'd brief, or naming the GO'd brief's file; at most " +
                                       "2000 characters; 'Cost: inside the brief's budget' (no new Cost:/Budget: number); no new board row.";

    public static string? RunReason(string? run, string what, bool review = true)
    {
        if (run is null) return null;
        var then = review ? "then have the exact text reviewed" : "then send it again (a short order owes no review)";
        return "PRODUCT RUN (row 9490, Ian 2 Dec: \"Why are you running old projects? ... Waste 4 hours on an old " +
               $"project?\"): this {what} names a product run ('{run}') but lacks a 'Proves:' line (what this run " +
               "proves that nothing else does) and a 'Cheaper proof:' line (the cheaper proof considered and why it " +
               $"is not enough). Add both lines, {then}.";
    }
}

/// <summary>The few Python built-ins whose .NET look-alikes differ: str.split() whitespace, len() in code points.</summary>
public static class Py
{
    /// <summary>Python str.isspace(), U+001C..U+001F included (not .NET whitespace).</summary>
    public static readonly char[] Whitespace =
        "\u0009\u000a\u000b\u000c\u000d\u001c\u001d\u001e\u001f\u0020\u0085\u00a0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200a\u2028\u2029\u202f\u205f\u3000".ToCharArray();

    public static bool IsSpace(char c) => Array.IndexOf(Whitespace, c) >= 0;

    /// <summary>" ".join(s.split())</summary>
    public static string Collapse(string? s) => string.Join(" ", (s ?? "").Split(Whitespace, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>s.split() as a list</summary>
    public static string[] Split(string? s) => (s ?? "").Split(Whitespace, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>len(s): code points, a surrogate pair counted once.</summary>
    public static int Len(string s)
    {
        var n = 0;
        for (var i = 0; i < s.Length; i++, n++)
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) i++;
        return n;
    }

    /// <summary>s[:n] by code points.</summary>
    public static string Head(string? s, int n)
    {
        s ??= "";
        int i = 0, k = 0;
        while (i < s.Length && k < n)
        {
            i += char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? 2 : 1;
            k++;
        }
        return s[..i];
    }

    /// <summary>s.strip() with Python's whitespace set.</summary>
    public static string Strip(string s) => s.Trim(Whitespace);

    /// <summary>Python open(encoding='utf-8', errors='replace').read(): the BOM kept, universal newlines.</summary>
    public static string ReadText(string path) =>
        new UTF8Encoding(false, false).GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n").Replace('\r', '\n');
}
