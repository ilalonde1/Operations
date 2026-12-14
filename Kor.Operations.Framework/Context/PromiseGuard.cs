using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.Context;

/// <summary>
/// The promise check, ported from Framework tools/claude_promise_guard.py (IAN'S PLAN step 6, row 9657; Ian's yes to the
/// keep-or-cut list #154294: "promise to act now" KEPT whole, the unmeasured-duration rule NARROWED). It runs INSIDE
/// <c>kor context --hook</c> on Stop (one more branch after the whole-source gate), so no settings line is added. Blocks ONCE:
/// a Stop with stop_hook_active is never judged. A kor_review reviewer session (KOR_REVIEWER_SESSION=1) is never judged.
/// Every block is one oversight.GuardRefusal row, Guard 'promise', Rule = the rule's name, Matched = the reason.
///
/// RULE 1, PROMISE TO ACT NOW (Ian 18 Nov 21:0x, after a reply ended "I'm starting the 10-minute check now" and no command
/// followed: "I DON'T WANT SLIPS"). The last two paragraphs of the final assistant text (code spans, quoted lines and
/// "quoted" words removed) for "I'm/I am &lt;verb&gt;ing ... now", "&lt;verb&gt;ing it/that/this/them/the X now", "I'll/I will
/// &lt;verb&gt; ... now", "on it now", "starting now". Not judged: a conditional sentence (if/when/once/after/should/unless/say/
/// reply ...), an offer ("if you want"), a hypothetical after it ("would mean"), "What I'm doing now:", the STATE NOW heading,
/// and (added in the port, 12068 judged wrong) a negated one ("I'm not starting it now"). KEPT when a tool call that RAN (a
/// result that is not an error and not "REFUSED by") follows the text in the same turn - a read verb only by Read/Grep/Glob -
/// or a helper (Agent/Task) was launched in the turn. Same as the Python, so third person with no launch stays refused
/// ("The lead is reading this now", 16359/16385 judged right; 15661 judged wrong is kept refused by the Python's decision).
///
/// RULE 2, UNMEASURED DURATION (row 9673, Ian #151113, lesson #151125: on 8 Dec row 1628 was told to Ian as "several days",
/// then "about 1 working day", neither measured). The whole reply (code spans, fenced blocks, quoted words, '&gt;' lines,
/// Cost:/Budget:/Spend: lines removed) for N min|h|hours|days|working days|weeks|months, N a number, range, one..ten,
/// several, a few, a couple of, half an, "an hour". Passes as in the Python (header of claude_promise_guard.py: "not
/// measured" anywhere; the sentence cites a measurement or a named source; an interval, limit, age, label, cap, timer, cost
/// tuple or a date gap; a numeric figure the session's own tool output holds in a measured form).
/// NARROWED in the port, n1-n6 (the 14 Dec judging: 28 right / 56 wrong; each class below is a judged-WRONG Note, and none of the
/// 11 judged-right refusals nor the 8 Dec origin is in one) - a duration is also not judged when it is:
///   (n1) a precise reading: a single figure with a decimal ("6.7 min", 16902) or with a sub-unit ("19 min 23 s", "2h 15m",
///        16617/16656); a guess is never written that way;
///   (n2) time already elapsed in a run, said in the past or as a point in it: "finished in", "stalled for", "built, in",
///        "merged in", "cancelled ... after", "after (about) N", "N into its run" (16856, 17033, 17067, 17011, 17064, 17083,
///        17029, 17045) - not when will/would/should/could/'ll sits just before it;
///   (n3) a rate or a figure derived from one: "N each", "N per &lt;thing&gt;", "N a model", "N at ... per" (16900, 17068,
///        16827, 17063), and a count over a period, "5.6 points in 35 minutes" (17009);
///   (n4) a figure whose sentence, or the sentence before it, holds a clock reading it was read from ("at 13:09:50, about
///        four minutes before I looked", 17101; "since 01:00", 16827; "started at 01:00:12 ... So P1 takes at least about 2
///        hours", 16828) - a forecast clock time ("by 17:00", "around 21:40") is not a reading;
///   (n5) a past run named before it ("this morning's 20 min", 16641), a labelled check ("its 2-minute check", 17031), a
///        timer the session set ("Checking again in 9 minutes", 16839), a sample window ("lookups from 7 days", 16673).
///   (n6) a saving, the difference of two figures: "That saves about 35-40 minutes" (17203), "it saves about 4 hours of
///        waiting" (17063) - the figures it is the difference of are elsewhere in the reply and are not checked.
///   Still refused, as judged right: a hedged figure with none of those ("about an hour", "roughly 5 minutes", "~25
///   minutes", "almost 3 hours after I asked", "probably ... about 90-100 minutes", "on a guess"), a rule told as fact
///   ("ends a model when it writes nothing for 15 minutes"), word-number spans ("Three weeks of fix passes", "in two weeks
///   later"), and the origin ("several days of work", "about 1 working day").
/// DOES NOT: check that a cited run, clock reading or rate exists or holds that number (the words are trusted); see a
/// duration without a unit ("by tonight"); judge seconds; read more than the transcript's last <see cref="TailBytes"/> live
/// (an older tool output that measured the figure is not seen, so (b) refuses more, never less).
/// SAME-CLASS FAULTS IT WOULD MISS: "It finished in about 2 hours last time, so the same again." (an estimate dressed as an
/// elapsed run, n2); "about 3 hours at the usual 2 min per sheet" where the rate was never measured (n3); "At 14:00 I
/// think it needs about 2 hours" (n4: any clock reading in the sentence or the one before); "That saves about 2 days" as a
/// guess (n6); "I'm starting the fix now" after an unrelated Bash call that ran.
/// </summary>
public static class PromiseGuard
{
    public const string GuardName = "promise";
    public const string PromiseRule = "promise to act now";
    public const string DurationRule = "unmeasured duration";
    public const string ReviewerEnv = "KOR_REVIEWER_SESSION";
    public const string ReviewerPrompt = "You are an independent code reviewer with a fresh context.";
    public const long TailBytes = 8L << 20;

    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const RegexOptions C = RegexOptions.CultureInvariant;

    /// <summary>What the session did and saw (the Python's session_context): calls that ran after the final text (names),
    /// whether a helper was launched in the turn, every tool result and task notification received up to the text, and
    /// whether the first prompt is kor_review's (replay only; live the env var decides).</summary>
    public sealed record Ctx(IReadOnlyList<string> ToolsAfter, bool Launched, string ToolOutput, bool Reviewer)
    {
        public static readonly Ctx None = new(Array.Empty<string>(), false, "", false);
    }

    public sealed record Verdict(string Rule, string Phrase, string Reason);

    // ---- rule 1 ----------------------------------------------------------------------------------------------------------
    private const string Verbs = @"(?:start|do|run|build|check|fix|writ|read|look|launch|pull|copy|push|send|kick|open|creat|updat|record|" +
                                 @"rebuild|rerun|test|verify|verif|work|wir|commit|publish|install|fetch|search|go)";
    private static readonly Regex Promise = new(
        @"\b(?:I'?m|I am)\s+(?:now\s+)?" + Verbs + @"\w*ing\b[^.!?\n]{0,80}?\bnow\b" +
        @"|\b" + Verbs + @"\w*ing\s+(?:it|that|this|them|the \w+)\s+now\b" +
        @"|\b(?:I'?ll|I will)\s+" + Verbs + @"\w*\b[^.!?\n]{0,80}?\bnow\b" +
        @"|\b(?:on it|starting) now\b", I);
    private static readonly Regex Conditional = new(@"^\W*(?:if|when|once|after|should|unless|say|reply)\b", I);
    private static readonly Regex Offer = new(@"\bif\s+you\s+(?:want|would\s+like|'d\s+like|’d\s+like|prefer)\b", I);
    private static readonly Regex HypotheticalAfter = new(@"^\s+(?:would|could|might|means?|meant)\b", I);
    private static readonly Regex WhatBefore = new(@"\bwhat\s+$", I);
    private static readonly Regex ColonAfter = new(@"^\s*:", C);
    // port (12068 judged wrong: "I'm not starting it now, because you said to let Codex finish first")
    private static readonly Regex NegatedBefore = new(@"\b(?:not|n['’]t|never)\s+(?:\w+\s+){0,1}$", I);
    private static readonly Regex NegatedInside = new(@"^(?:I'?m|I am)\s+not\b", I);
    private static readonly Regex ReadVerb = new(@"\b(?:read|look|check)\w*", I);
    private static readonly HashSet<string> ReadTools = new(StringComparer.Ordinal) { "Read", "Grep", "Glob" };
    private static readonly Regex Fence = new(@"```.*?```", RegexOptions.Singleline | C);
    private static readonly Regex Span = new(@"`[^`\n]*`", C);
    private static readonly Regex ParaBreak = new(@"\n\s*\n", C);
    private static readonly Regex SentenceSplit = new(@"(?<=[.!?])\s+|\n", C);
    private static readonly Regex LineSplit = new(@"\r\n|\n|\r", C);

    /// <summary>The closing part of a reply: its last two non-empty paragraphs, code spans and quoted lines removed.</summary>
    public static string TailText(string text)
    {
        text = Span.Replace(Fence.Replace(text, " "), " ");
        var paras = ParaBreak.Split(text).Where(p => p.Trim().Length > 0).ToList();
        var last = string.Join("\n", paras.Skip(Math.Max(0, paras.Count - 2)));
        return string.Join("\n", LineSplit.Split(last).Where(l => !l.TrimStart().StartsWith('>')));
    }

    /// <summary>The first unconditional promise in the closing text, or null.</summary>
    public static Match? PromiseIn(string? text)
    {
        var t = Quoted.Replace(TailText(text ?? ""), " ").Replace("STATE NOW", "STATEHEADING", StringComparison.Ordinal);
        foreach (var sentence in SentenceSplit.Split(t))
        {
            if (Conditional.IsMatch(sentence) || Offer.IsMatch(sentence)) continue;
            foreach (Match m in Promise.Matches(sentence))
            {
                var after = sentence[(m.Index + m.Length)..];
                var before = sentence[..m.Index];
                if (HypotheticalAfter.IsMatch(after) || (WhatBefore.IsMatch(before) && ColonAfter.IsMatch(after))) continue;
                if (NegatedBefore.IsMatch(before) || NegatedInside.IsMatch(m.Value)) continue;
                return m;
            }
        }
        return null;
    }

    /// <summary>True when a call that ran came after the promising text in the same turn, of a kind the verb asks for; or,
    /// for any verb but a read, a helper was launched in the turn.</summary>
    public static bool PromiseKept(Match m, Ctx? ctx)
    {
        var tools = ctx?.ToolsAfter ?? Array.Empty<string>();
        if (ReadVerb.IsMatch(m.Value)) return tools.Any(ReadTools.Contains);
        return tools.Count > 0 || (ctx?.Launched ?? false);
    }

    // ---- rule 2 ----------------------------------------------------------------------------------------------------------
    private const string Num = @"(?:\d+(?:[.,]\d+)?(?:[ \t]*(?:-|–|to)[ \t]*\d+(?:[.,]\d+)?)?|one|two|three|four|five|six|seven|eight|nine|ten|" +
                               @"several|a[ \t]+few|few|a[ \t]+couple[ \t]+of|couple[ \t]+of|half[ \t]+an?|an(?=[ \t]+hour))";
    private const string Unit = @"(?:min(?:ute)?s?|h|hrs?|hours?|(?:working[ \t]+|work[ \t]+)?days?|weeks?|months?)";
    private static readonly Regex Duration = new(@"(?<![\w:./])" + Num + @"[ \t-]*" + Unit + @"(?![\w/])", I);
    private static readonly Regex Measured = new(
        @"\b(?:took|measured|timed|elapsed|stopwatch|outbox|logged|(?:the|its|run|build|test|console|runner(?:['’]s)?)[ \t]+logs?|" +
        @"wall[- ]?clock|Measure-Command|ran[ \t]+(?:for|in)" +
        @"|(?:it|they|the[ \t]+(?:worker|helper|lead|run|job|suite|check))[ \t]+reported" +
        @"|(?:its|their|the[ \t]+\w+['’]s)[ \t]+(?:own[ \t]+)?(?:figures?|report|numbers?)" +
        @"|according[ \t]+to[ \t]+(?:the|its|their)[ \t]+(?:\w+['’]s[ \t]+)?(?:run|log|outbox|report|worker|helper|lead)\w*" +
        @"|(?:from|per)[ \t]+(?:the|its)[ \t]+(?:run['’]s[ \t]+)?(?:run|log|outbox|report)\w*(?:[ \t]+line)?)\b", I);
    private static readonly Regex NotMeasured = new(@"\bnot[ \t]+measured\b|\bunmeasured\b", I);
    private static readonly Regex NotWorkBefore = new(
        @"\b(?:every|each|per|once|twice|timeout|floor|cap|limit|budget|allowance|resets?|since|kept|keep|retained|retention|says|said|" +
        @"for[ \t]+the[ \t]+last|in[ \t]+the[ \t]+last|last)\b[^.!?\n]{0,20}$", I);
    private static readonly Regex NotWorkAfter = new(
        @"^[ \t]*(?:ago|old|earlier|away|stale|late|budget|timeout|window|cap|floor|limit|before[ \t]+(?:that|it|this))\b", I);
    private static readonly Regex ElapsedBefore = new(
        @"\b(?:has|have|had)[ \t]+(?:run|been|sat|waited|worked|gone|stood)\b[^.!?\n]{0,25}?\bfor(?:[ \t]+(?:over|more[ \t]+than|about|nearly|almost))?[ \t]+$", I);
    private static readonly Regex Quoted = new("\"[^\"\\n]{1,200}\"|“[^”\\n]{1,200}”|‘[^’\\n]{1,200}’|(?<!\\w)'[^'\\n]{1,200}'(?!\\w)", C);
    private static readonly Regex BudgetLine = new(@"^[ \t]*(?:[-*#>]+[ \t]*)?(?:\*\*)?(?:Cost|Budget|Spend)\b", I);
    private static readonly Regex LabelBefore = new(@"\b(?:capped|budgeted|limited|ran[ \t]+out[ \t]+at|expir\w*|dry[ \t-]?runs?|replays?)\b[^.!?\n]{0,20}$|\(was[ \t]+$", I);
    private static readonly Regex LabelAfter = new(@"^[ \t-]*(?:try|attempt|dry[ \t-]?runs?|replay|expiry)\b", I);
    private static readonly Regex Timer = new(@"\bwakes?[ \t]+me\b[^.!?\n]*\bwhichever\b", I);
    private static readonly Regex CostTuple = new(@"\b(?:one|two|three|\d+)[ \t]+(?:worker|helper)s?\b|\bno[ \t]+(?:Revit|product|machine)\b", I);
    private const string Date = @"(?:\d{1,2}[ \t]+(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*\b|today\b|yesterday\b)";
    private static readonly Regex AgeAfter = new(@"^[ \t]*-[ \t]*old\b|^[ \t]+(?:before|after|on)[ \t]+(?:the[ \t]+)?" + Date, I);
    private static readonly Regex SourceEstimate = new(@"\b(?:their|its|the)[ \t]+(?:\w+[ \t]+)?(?:briefs?|plans?)[ \t]+estimates?\b", I);
    private static readonly Regex RuleSentence = new(@"\b(?:when|whenever|if|unless|should|would|will|could|probably|likely|maybe|perhaps|guess\w*|expect\w*)\b|\?", I);
    private static readonly Regex NumPart = new(@"^\d+(?:[.,]\d+)?(?:[ \t]*(?:-|–|to)[ \t]*\d+(?:[.,]\d+)?)?", C);
    private static readonly Regex RangeSep = new(@"[ \t]*(?:-|–|to)[ \t]*", C);
    private static readonly Dictionary<string, string> UnitForms = new(StringComparer.Ordinal)
    {
        ["m"] = "(?:m|mins?|minutes?)", ["h"] = "(?:h|hrs?|hours?)", ["d"] = "(?:days?)", ["w"] = "(?:weeks?)", ["mo"] = "(?:months?)",
    };

    // ---- the port's narrowing (n1-n5 in the header) ------------------------------------------------------------------------
    private static readonly Regex Precise = new(@"^\d+[.,]\d+[ \t-]*[a-z]+$", I);                                    // n1 6.7 min
    private static readonly Regex SubUnitAfter = new(@"^[ \t]*\d+[ \t]*(?:s|sec|secs|seconds?|m|mins?|minutes?)\b", I);   // n1 19 min 23 s
    private static readonly Regex Hedge = new(@"(?:about|around|roughly|approximately|approx\.?|~|almost|nearly|maybe|perhaps|probably)[ \t]*$", I);
    private static readonly Regex Future = new(@"\b(?:will|would|should|could|might|can|['’]ll|going[ \t]+to)\b", I);
    private static readonly Regex PastElapsedBefore = new(                                                               // n2
        @"(?:\b(?:finished|completed|ended|stalled|ran|lasted|built|merged|cancelled|canceled|failed|hung|died|crashed|stopped|done)\b" +
        @"[^.!?\n;]{0,40}?,?[ \t]+(?:in|for|after)|\bafter)[ \t]+(?:only[ \t]+|about[ \t]+|around[ \t]+|~[ \t]*)?$", I);
    private static readonly Regex IntoAfter = new(@"^[ \t]+into\b", I);                                                 // n2 N into its run
    private static readonly Regex RateAfter = new(@"^[ \t]*(?:each|apiece|per[ \t]+\w+|an?[ \t]+(?:model|level|run|sheet|request|item|file|test|page)\b|at[ \t]+(?:[^.!?\n]|\.(?=\d)){0,40}\bper\b)", I);   // n3 (a decimal rate: "at today's 5.4 s per request", 17063)
    private static readonly Regex CountInBefore = new(@"\b\d[\d,.]*[ \t]+(?:of[ \t]+[\d,]+[ \t]+)?[a-z]+(?:[ \t]+[a-z]+)?,?[ \t]+(?:in|after)[ \t]+(?:about[ \t]+|~[ \t]*)?$", I);   // n3 5.6 points in
    private static readonly Regex ClockReading = new(@"(?<!\b(?:by|until|till|around|before|about|at[ \t]+about|ETA)[ \t]{1,3})\b\d{1,2}:\d{2}(?::\d{2})?\b", I);   // n4
    private static readonly Regex PastRunBefore = new(@"\b(?:this[ \t]+(?:morning|afternoon|evening)|last[ \t]+night|yesterday|today|tonight|the[ \t]+(?:earlier|last|previous)[ \t]+run)['’]s?[ \t]+(?:about[ \t]+|~)?$", I);   // n5
    private static readonly Regex CheckAfter = new(@"^[ \t]*(?:check|mark|poll|watch)\b", I);                             // n5 its 2-minute check
    private static readonly Regex TimerBefore = new(@"\b(?:check\w*|look\w*|wak\w*|poll\w*)[ \t]+(?:again[ \t]+)?in[ \t]+$", I);   // n5 Checking again in 9 minutes
    private static readonly Regex SavingBefore = new(@"\b(?:saves?|saving|saved|cuts?)[ \t]+(?:about[ \t]+|around[ \t]+|roughly[ \t]+|~[ \t]*)?$", I);   // n6 17203, 17063
    private static readonly Regex WindowBefore =new(@"\b(?:from|across)[ \t]+(?:the[ \t]+(?:last[ \t]+)?)?$", I);          // n5 lookups from 7 days

    /// <summary>The whole reply without code spans, fenced blocks, quoted words, quoted lines and Cost/Budget/Spend lines.</summary>
    public static string BodyText(string? text)
    {
        var t = Span.Replace(Fence.Replace(text ?? "", " "), " ");
        t = Quoted.Replace(t, " ");
        return string.Join("\n", LineSplit.Split(t).Where(l => !l.TrimStart().StartsWith('>') && !BudgetLine.IsMatch(l)));
    }

    /// <summary>(b): the numeric figure with its unit in a MEASURED form in the session's own tool output.</summary>
    public static bool SeenInOutput(Match m, Ctx? ctx)
    {
        var output = ctx?.ToolOutput ?? "";
        var num = NumPart.Match(m.Value);
        if (output.Length == 0 || !num.Success) return false;
        var unit = m.Value[num.Length..].Trim(' ', '\t', '-').ToLowerInvariant();
        var key = unit.StartsWith("mo", StringComparison.Ordinal) ? "mo" : unit.StartsWith('m') ? "m" : unit.Length > 0 ? unit[..1] : "";
        var figure = string.Join(@"[ \t]*(?:-|–|to)[ \t]*", RangeSep.Split(num.Value).Select(Regex.Escape));
        var form = UnitForms.TryGetValue(key, out var f) ? f : Regex.Escape(unit);
        return Regex.IsMatch(output,
            @"\b(?:took|after|elapsed|runs|ran(?:[ \t]+(?:for|in))?|lasted|(?:finished|completed|done)[ \t]+in|measured(?:[ \t]+at)?|duration:?)[ \t]+(?:only[ \t]+|about[ \t]+|~)?(?<![\w.])"
            + figure + @"[ \t-]*" + form + "(?![a-z])", I);
    }

    /// <summary>The first work duration / ETA whose sentence cites no measured run; null when there is none or the reply says
    /// "not measured". <paramref name="narrow"/> false = the Python's rule exactly (the replay's differential).</summary>
    public static Match? UnmeasuredDuration(string? text, Ctx? ctx = null, bool narrow = true)
    {
        var body = BodyText(text);
        if (NotMeasured.IsMatch(body)) return null;
        var previous = "";
        foreach (var sentence in SentenceSplit.Split(body))
        {
            var prior = previous;
            previous = sentence;
            if (Measured.IsMatch(sentence) || Timer.IsMatch(sentence) || SourceEstimate.IsMatch(sentence)) continue;
            foreach (Match m in Duration.Matches(sentence))
            {
                var before = sentence[..m.Index];
                var after = sentence[(m.Index + m.Length)..];
                if (NotWorkBefore.IsMatch(before) || NotWorkAfter.IsMatch(after) || ElapsedBefore.IsMatch(before)
                    || LabelBefore.IsMatch(before) || LabelAfter.IsMatch(after) || AgeAfter.IsMatch(after)) continue;
                var opened = before.LastIndexOf('(');
                if (opened > before.LastIndexOf(')') && CostTuple.IsMatch(before[opened..] + after.Split(')')[0])) continue;
                if (!RuleSentence.IsMatch(sentence) && SeenInOutput(m, ctx)) continue;
                if (narrow && Released(sentence, before, m, after, prior)) continue;
                return m;
            }
        }
        return null;
    }

    /// <summary>The port's narrowing, n1-n6 (header). Each is a judged-wrong class; the judged-right ones pass none.</summary>
    internal static bool Released(string sentence, string before, Match m, string after, string prior = "")
    {
        var near = before.Length > 40 ? before[^40..] : before;
        if (Precise.IsMatch(m.Value.Trim()) && !Hedge.IsMatch(before)) return true;                       // n1
        if (SubUnitAfter.IsMatch(after)) return true;                                                     // n1
        if (!Future.IsMatch(near) && (PastElapsedBefore.IsMatch(before) || IntoAfter.IsMatch(after))) return true;   // n2
        if (RateAfter.IsMatch(after) || CountInBefore.IsMatch(before)) return true;                       // n3
        if (ClockReading.IsMatch(sentence) || ClockReading.IsMatch(prior)) return true;                   // n4 (16828: the readings one sentence before)
        if (PastRunBefore.IsMatch(before) || CheckAfter.IsMatch(after) || TimerBefore.IsMatch(before)
            || WindowBefore.IsMatch(before)) return true;                                                 // n5
        if (SavingBefore.IsMatch(before)) return true;                                                    // n6
        return false;
    }

    public static string PromiseReason(string phrase) =>
        $"Your reply ends on a promise to act now (\"{phrase}\"), and the turn is ending, so nothing will run. Make the tool call you " +
        "promised now, in this turn - or, if you are not doing it, say plainly that it has NOT started and what is waiting. (Ian 18 Nov: " +
        "\"I DON'T WANT SLIPS\" - kor context, the promise check)";

    public static string DurationReason(string phrase) =>
        $"Your reply states a duration or ETA (\"{phrase}\") with no measured run behind it in the same sentence. Cite the run it comes " +
        "from (the log, the outbox timing, the stopwatch line: \"took N\", \"measured N\"), or say \"not measured\" in the reply. (Ian 8 Dec: " +
        "\"HOW MANY TIMES DO I NEED TO TELL YOU NOT TO GUESS\" - row 9673, kor context, the promise check)";

    /// <summary>The verdict on a final reply with its context, or null to let it stop.</summary>
    public static Verdict? Decide(string? text, Ctx? ctx = null, bool narrow = true)
    {
        if (ctx?.Reviewer == true) return null;
        if (PromiseIn(text) is { } m && !PromiseKept(m, ctx))
        {
            var p = m.Value.Trim();
            return new Verdict(PromiseRule, p, PromiseReason(p));
        }
        if (UnmeasuredDuration(text, ctx, narrow) is { } d)
        {
            var p = d.Value.Trim();
            return new Verdict(DurationRule, p, DurationReason(p));
        }
        return null;
    }

    /// <summary>The Stop hook's decision: nothing on a retry (stop_hook_active) or in a reviewer session; else the
    /// transcript's last <see cref="TailBytes"/> read as <see cref="SessionContext"/> does.</summary>
    public static Verdict? DecideStop(string? transcript, bool stopActive, Func<string, string?> env)
    {
        if (stopActive || env(ReviewerEnv) == "1" || transcript is null || !File.Exists(transcript)) return null;
        var (text, ctx) = SessionContext(TailLines(transcript, TailBytes), 1);
        return Decide(text, ctx with { Reviewer = false });   // live, only the env var marks a reviewer (review 5167)
    }

    public static List<string> TailLines(string path, long bytes)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var len = fs.Length;
        var take = Math.Min(len, bytes);
        var whole = take >= len;
        fs.Seek(len - take, SeekOrigin.Begin);
        var buf = new byte[take];
        fs.ReadExactly(buf, 0, (int)take);
        var lines = Encoding.UTF8.GetString(buf).Split('\n').ToList();
        if (!whole && lines.Count > 0) lines.RemoveAt(0);
        if (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    private static readonly Regex RefusedBy = new(@"\bREFUSED[ \t]+by\b", C);

    /// <summary>
    /// The Python's session_context: (final text, ctx) of transcript lines (lines[0] is line <paramref name="firstLineNo"/>).
    /// The final text is the last main-chain assistant text, or for the replay the text on line <paramref name="textLine"/>,
    /// with lines stamped after <paramref name="until"/> skipped. Inputs read: assistant text blocks; tool_use blocks (name,
    /// id); tool_result blocks (id, is_error, text - "REFUSED by" in it means the call did not run); user prompts (any user
    /// line that is not a tool result starts a new turn; a task notification's text is output the session received); the
    /// first prompt (kor_review's reviewer prompt); isSidechain lines skipped; timestamps (replay cut only).
    /// </summary>
    public static (string Text, Ctx Ctx) SessionContext(IReadOnlyList<string> lines, int firstLineNo, DateTimeOffset? until = null, int? textLine = null)
    {
        string? text = null;
        var after = new List<(string Name, string Id)>();
        var turn = new List<(string Name, string Id)>();
        var outputs = new List<string>();
        var ran = new HashSet<string>(StringComparer.Ordinal);
        bool reviewer = false, first = true;
        for (var i = 0; i < lines.Count; i++)
        {
            var n = firstLineNo + i;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(lines[i]); } catch (JsonException) { continue; }
            using (doc)
            {
                var e = doc.RootElement;
                if (e.ValueKind != JsonValueKind.Object) continue;
                if (until is not null && S(e, "timestamp") is { } ts
                    && DateTimeOffset.TryParse(ts, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) && at > until) continue;
                if (e.TryGetProperty("isSidechain", out var sc) && sc.ValueKind == JsonValueKind.True) continue;
                var past = textLine is not null && n > textLine;
                var c = e.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.Object && msg.TryGetProperty("content", out var cc) ? cc : default;
                var type = S(e, "type");
                if (type == "assistant")
                {
                    var parts = Texts(c);
                    if (parts.Count > 0 && !past) { text = string.Join("\n", parts); after.Clear(); }
                    if (c.ValueKind == JsonValueKind.Array)
                        foreach (var x in c.EnumerateArray())
                            if (x.ValueKind == JsonValueKind.Object && S(x, "type") == "tool_use")
                            {
                                var call = (S(x, "name") ?? "", S(x, "id") ?? "");
                                after.Add(call);
                                turn.Add(call);
                            }
                }
                else if (type == "user")
                {
                    var results = c.ValueKind == JsonValueKind.Array
                        ? c.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object && S(x, "type") == "tool_result").ToList()
                        : new List<JsonElement>();
                    var prompt = results.Count > 0 ? "" : c.ValueKind == JsonValueKind.String ? c.GetString() ?? ""
                        : c.ValueKind == JsonValueKind.Array ? string.Join("\n", c.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).Select(x => S(x, "text") ?? "")) : "";
                    if (first && results.Count == 0) { reviewer = prompt.TrimStart().StartsWith(ReviewerPrompt, StringComparison.Ordinal); first = false; }
                    if (results.Count > 0)
                    {
                        foreach (var x in results)
                        {
                            var body = ResultText(x);
                            var error = x.TryGetProperty("is_error", out var ie) && ie.ValueKind == JsonValueKind.True;
                            if (!error && !RefusedBy.IsMatch(body) && S(x, "tool_use_id") is { } id) ran.Add(id);
                            if (!past) outputs.Add(body);
                        }
                        continue;
                    }
                    if (past) break;   // the next prompt (a person, hook feedback or a task notification) starts another turn
                    after.Clear();
                    turn.Clear();
                    if (prompt.Contains("<task-notification>", StringComparison.Ordinal)) outputs.Add(prompt);
                }
            }
        }
        return (text ?? "", new Ctx(after.Where(a => ran.Contains(a.Id)).Select(a => a.Name).ToList(),
                                    turn.Any(t => ran.Contains(t.Id) && t.Name is "Agent" or "Task"),
                                    string.Join("\n", outputs), reviewer));
    }

    /// <summary>The text blocks of an assistant line's content.</summary>
    public static List<string> Texts(JsonElement content) =>
        content.ValueKind != JsonValueKind.Array ? new List<string>()
            : content.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object && S(x, "type") == "text").Select(x => S(x, "text") ?? "").ToList();

    private static string ResultText(JsonElement x)
    {
        if (!x.TryGetProperty("content", out var body)) return "";
        if (body.ValueKind == JsonValueKind.String) return body.GetString() ?? "";
        if (body.ValueKind != JsonValueKind.Array) return "";
        return string.Join("\n", body.EnumerateArray().Where(b => b.ValueKind == JsonValueKind.Object && S(b, "type") == "text").Select(b => S(b, "text") ?? ""));
    }

    private static string? S(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
