using System.Text.RegularExpressions;
using Kor.Operations.Framework.Whole;

namespace Kor.Operations.Framework.Recall;

/// <summary>
/// RULE 7, ROUTED (board row 2318, the 15-issues map issue 7: "I put JM's drift and Rd/Ro questions to you ... I'm unreliable on which
/// judgements belong to the engineer, the reviewer or you"). Origin: Framework transcript 4f85ab91 L863 (16 Nov 04:12 UTC) asked Ian
/// which drift reading the report should use and whether Rd 4.0 / Ro 1.7 went to JM as a question or as our finding; Ian, L870:
/// "I can't amke a decision on #1 - those are questions for JM. Are they not?".
///
/// A reply that ends a turn opened by a HUMAN prompt (a peer's turn is not judged) is read for QUESTIONS: sentences of its prose
/// (<see cref="Prose"/>: code, fences, quotes and '&gt;' lines removed) that end in '?'. Each question is classed by its own sentence
/// and by the LINE (paragraph or bullet) that holds it:
///   IAN when the sentence holds a word of his (<see cref="IanWord"/>: scope, cost, order, a go, ship/push/install/run/start/stop/drop,
///       client, fee ...) - the question passes;
///   REVIEWER when the sentence asks whether a piece of work (code, change, diff, commit, fix, regex, test, check, guard, brief ...) is
///       right / correct / sound / safe / enough, or asks Ian to review / check / audit it (<see cref="ReviewAsk"/>), or asks whether a
///       TECHNICAL target (code, diff, regex, test, a .cs file ...; not a bare "change" or "fix") looks right / good / ok with no
///       appearance word (screen, page, picture, layout ...) in the sentence (<see cref="LookAsk"/>; D9 W8.1, review 6990: "Does the
///       change to the screen look right to you?" is Ian's look) - refused once: a review answers it (kor_review, a Codex audit, a fresh
///       second reader), not Ian;
///   ENGINEER when the line holds at least <see cref="MinEngineeringTerms"/> distinct engineering terms, one of them STRONG
///       (<see cref="StrongTerm"/>: drift, Rd/Ro, seismic, load combination, overturning, diaphragm, reinforcement, NBC 4.1.x clauses
///       ...; <see cref="WeakTerm"/> words like pile, capacity, period, span count only beside one), AND the sentence asks for a
///       judgement (<see cref="JudgementAsk"/>: which reading/value/limit/factor..., do we put/state/assume..., should the X use...,
///       is it acceptable..., X or Y) - refused once: the question is written as a KorStandards analysis.Ruling marked ASSUMED (the
///       KOR.Drafter db/191 pattern), carried in the deliverable, and the engineer answers it.
///   Anything else passes, and so does a sentence over <see cref="MaxQuestionChars"/> characters. FAIL OPEN: a question that is
///   not clearly the engineer's or the reviewer's goes to Ian.
/// ROUND 2 (26 Dec, before the fresh replay): the first rule refused 5 of 17,384 turn-final replies in the three repos before 19 Dec,
/// judged 0 right (a PC question on "pile, capacity", a Revit tag-family question, two questions on what a colleague's software does,
/// a ten-item engineer list merged into one sentence and classed reviewer). Strong terms, the judgement ask and the length cap are
/// from those five (a second reader judged all five wrong too: in three Ian had asked to be asked); the 19-26 Dec window gave 0
/// refusals in 846 replies. MEASURED after round 2, on a FRESH set never read while building (1,779 transcripts in 270 other
/// project folders, 2,793 replies): 0 refusals. So precision on real refusals is not yet measured; the row's 3-day live judging is.
/// One refusal per reply per question set (key "routed:" + hash), never under stop_hook_active (the hook skips it).
///
/// DOES NOT: judge whether the engineer or reviewer could really answer it; check that a ruling or review was then written (the
/// refusal says how, nothing confirms it); see a question without '?' ("Tell me which reading you want."); see an engineer's
/// question whose line names fewer than two terms ("Which reading should the report use?" alone on its line), or none strong, or
/// that is not phrased as a judgement ("Can you tell me the drift limit for Rd 4.0?"); read a question in a quote or code span;
/// judge SubagentStop or peer turns; judge a drafter's question (tag families, view names): it goes to Ian. NOR a reply written
/// after ANY Stop hook's refusal: Program.Recall.cs returns before PushBack when Claude Code sets stop_hook_active (so the push-back
/// cannot loop), so when capture-check or rule 1-4 has refused once, the rewritten reply reaches Ian unjudged,
/// question and all.
/// SAME-CLASS MISS: "Should I run the drift check with Rd 4.0 or 3.5?" passes, because 'run' is an Ian word, though the choice of
/// Rd is the engineer's.
/// </summary>
public static partial class PushBack
{
    public const int MinEngineeringTerms = 2;

    // Ian's own ground: scope, money, order, a go or stop on work, the client relationship. Any of these in the question's own
    // sentence makes it his (fail open).
    private static readonly Regex IanWord = new(
        @"(?i)\b(?:scope|budget|cost|costs|spend|credits?|allowance|fee|fees|invoice|contract|deadline|client|priorit\w*|first|order|" +
        @"go(?:\s+ahead)?|proceed|approve|ship|push|install|merge|commit|deploy|release|publish|send|copy|launch|start|run|stop|drop|" +
        @"pause|hold|park|wait|restart|keep|cut|retire|close|tonight|tomorrow|now|you want me)\b",
        RegexOptions.CultureInvariant);

    private const string WorkNoun = @"(?:code|change|changes|diff|commit|commits|fix|fixes|patch|regex|test|tests|check|guard|brief|rule|query|" +
        @"script|implementation|refactor|PR|pull request|migration|verb)";

    // D9 W8.1 (review 6990: "Does the change to the screen look right to you?" was refused as a reviewer's): a verdict word right
    // after "look(s)" is the LOOK form, judged by LookAsk below, never by this one; D9 GA (review 7179): so is one up to two words
    // after it ("look all right", "look completely right")
    private static readonly Regex ReviewAsk = new(
        @"(?i)\b(?:is|are|does|do|did|was|were)\b[^?]*\b" + WorkNoun + @"\b[^?]*(?<!\blooks?\s+(?:\w+\s+){0,2})\b(?:right|correct|sound|ok|okay|safe|wrong|broken|enough|complete)\b" +
        @"|\b(?:can|could|would|will) you\b[^?]*\b(?:review|check|look over|sanity[- ]check|second[- ]read|audit)\b[^?]*\b" + WorkNoun + @"\b",
        RegexOptions.CultureInvariant);

    // A technical target: what a review can read. "change" and "fix" alone are not one - the change to a screen is a look, Ian's.
    private const string TechNoun = @"(?:code|diff|commit|commits|patch|regex|test|tests|check|guard|rule|query|script|implementation|" +
        @"refactor|PR|pull request|migration|verb|\w+\.(?:cs|py|ps1|sql|json|ts|js))";

    // "does/is the <technical target> ... look right/good/ok" - and no appearance word in the sentence (a screen, page, picture or
    // layout is what Ian looks at: an appearance question is his)
    private static readonly Regex LookAsk = new(
        @"(?i)\b(?:is|are|does|do|did|was|were)\b[^?]*\b" + TechNoun + @"\b[^?]*\blooks?\s+(?:\w+\s+){0,2}?(?:right|good|ok|okay)\b",
        RegexOptions.CultureInvariant);
    private static readonly Regex Appearance = new(
        @"(?i)\b(?:screens?|pages?|layout|pictures?|images?|screenshots?|renders?|rendering|sheets?|views?|UI|colou?rs?|fonts?|design|" +
        @"mock-?ups?|slides?|charts?|drawings?|icons?|buttons?|menus?|styling|appearance)\b",
        RegexOptions.CultureInvariant);

    /// <summary>A reviewer's question (<see cref="ReviewAsk"/>, or the look form with a technical target and no appearance word).</summary>
    public static bool IsReviewAsk(string q) => ReviewAsk.IsMatch(q) || (LookAsk.IsMatch(q) && !Appearance.IsMatch(q));

    // Structural-engineering judgement vocabulary. Rd and Ro are case-sensitive (Ro is not "ro"); the rest ignore case.
    // A clause number only in NBC Part 4 shape (4.1.8.12) or after Clause/Table/Sentence: a version 1.0.67 is not a clause.
    // STRONG terms are structural wherever they appear; WEAK ones also name other things (a pile of PCs, disk capacity, a billing
    // period, footing tag families), so the line needs at least one strong term (round 2 of this rule: 570463ed L4015 "pile,
    // capacity" was a PC question; eb9075b2 L20653 "footing, slab thickness" a Revit tag-family question).
    private static readonly Regex StrongTerm = new(
        @"\b(?:Rd|Ro)\b|(?i:\b(?:drift|seismic|wind (?:load|pressure)s?|snow load|load combinations?|load path|deflections?|base shear|" +
        @"overturning|coupling(?: beams?| ratio)|coupled walls?|shear walls?|core walls?|diaphragms?|transfer (?:slab|beam|level|diaphragm)s?|" +
        @"punching|stud rails?|rebar|reinforc\w+|f'c|concrete strength|cantilever|shear capacity|ductil\w*|irregularit\w*|" +
        @"spectr(?:um|al)|importance factor|site class|A23\.3|bearing (?:capacity|pressure)|geotech\w*|column (?:size|section)s?|" +
        @"beam depths?|cracked sections?|live load|dead load|fire rating|embedment|storey height|story height|storey drift)\b|" +
        @"\b4\.1\.\d+(?:\.\d+)*\b|\b(?:Clause|Table|Sentence)\s+\d+(?:\.\d+)+)",
        RegexOptions.CultureInvariant);
    private static readonly Regex WeakTerm = new(
        @"(?i)\b(?:span|moments?|capacit(?:y|ies)|periods?|hazard values?|NBCC?|CSA|S16|footings?|piles?|slab thickness|stiffness|" +
        @"superimposed|factored|ULS|SLS|vibration|lateral|exceedance|limit state|coupling)\b",
        RegexOptions.CultureInvariant);

    // The question asks for a JUDGEMENT - a value, a reading, an assumption, a choice between alternatives - not a fact about a tool
    // or the office (d8312bb3 L447 "Does his ETABS import do the Calculator step (... Rd/Ro)?" asks what software does).
    private static readonly Regex JudgementAsk = new(
        @"(?i)\b(?:which|what)\s+(?:\w+\s+){0,2}?(?:reading|value|limit|factor|interpretation|assumption|approach|load|combination|" +
        @"spectrum|section|size|depth|thickness|strength|grade|class|category|criteri(?:on|a)|basis)s?\b" +
        @"|\bdo we\s+(?:put|state|treat|use|assume|take|accept|apply|report|count|include|model|design|check)\b" +
        @"|\bshould\s+(?:we|it|this|that|they|the\s+\w+)\s+(?:\w+\s+)?(?:use|assume|take|apply|treat|report|count|include|be|model|design|check)\b" +
        @"|\b(?:is|are)\s+(?:it|this|that|the\s+\w+(?:\s+\w+)?)\s+(?:acceptable|adequate|ok|okay|compliant|within|over|enough|governing|required)\b" +
        @"|\b(?:is|are|was|were)\b[^?]*\bor\b|\b(?:accept|re-?draw|redesign)\b[^?]*\bor\b",
        RegexOptions.CultureInvariant);

    /// <summary>A "sentence" longer than this is a run-on (a numbered list, or quotes stripped across lines) and is not judged
    /// (83a5dc7e L40364: ten engineer's questions merged into one sentence and classed as a reviewer's).</summary>
    public const int MaxQuestionChars = 400;

    public enum QuestionOwner { Ian, Reviewer, Engineer }

    public sealed record RoutedQuestion(string Sentence, QuestionOwner Owner, IReadOnlyList<string> Terms);

    /// <summary>Every '?' sentence of the reply's prose with its owner. Order is the reply's.</summary>
    public static IReadOnlyList<RoutedQuestion> Questions(string reply)
    {
        var found = new List<RoutedQuestion>();
        foreach (var line in Prose(reply ?? "").Split('\n'))
            foreach (var sentence in Regex.Split(line, @"(?<=[.!?])\s+").Select(s => s.Trim()).Where(s => s.EndsWith('?')))
            {
                var strong = StrongTerm.Matches(line).Select(m => m.Value is "Rd" or "Ro" ? m.Value : m.Value.ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToArray();
                var terms = strong.Concat(WeakTerm.Matches(line).Select(m => m.Value.ToLowerInvariant())).Distinct(StringComparer.Ordinal).ToArray();
                var q = Regex.Replace(sentence, @"^[\s\-*>\d.)]+|\*\*", "").Trim();
                var owner = q.Length > MaxQuestionChars || IanWord.IsMatch(q) ? QuestionOwner.Ian
                    : IsReviewAsk(q) ? QuestionOwner.Reviewer
                    : strong.Length >= 1 && terms.Length >= MinEngineeringTerms && JudgementAsk.IsMatch(q) ? QuestionOwner.Engineer
                    : QuestionOwner.Ian;
                found.Add(new RoutedQuestion(q, owner, terms));
            }
        return found;
    }

    /// <summary>True when the turn this reply ends was opened by a human prompt: the last prompt in <paramref name="history"/> is
    /// Tool "human". No prompt visible: false (fail open, the question is not judged).</summary>
    public static bool TurnIsHuman(IReadOnlyList<WholeEv> history)
    {
        for (var i = history.Count - 1; i >= 0; i--)
            if (history[i].Kind == WholeKind.Prompt) return history[i].Tool == "human";
        return false;
    }

    public static Verdict RoutedRefusal(string reply, IReadOnlyList<WholeEv> history, ISet<string> alreadyRefused)
    {
        if (string.IsNullOrWhiteSpace(reply) || !reply.Contains('?')) return new Verdict(false, null, "no question");
        if (!TurnIsHuman(history)) return new Verdict(false, null, "turn not opened by Ian");
        var routed = Questions(reply).Where(q => q.Owner != QuestionOwner.Ian).ToArray();
        if (routed.Length == 0) return new Verdict(false, null, "every question is Ian's (or unclear, so his)");
        var normal = string.Join("\n", routed.Select(q => ProposalKey(q.Sentence)).Distinct().Order(StringComparer.Ordinal));
        var key = "routed:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(normal)))[..16];
        if (alreadyRefused.Contains(key)) return new Verdict(false, null, "already refused these questions");
        var parts = new List<string>();
        var engineer = routed.Where(q => q.Owner == QuestionOwner.Engineer).ToArray();
        var reviewer = routed.Where(q => q.Owner == QuestionOwner.Reviewer).ToArray();
        if (engineer.Length > 0)
            parts.Add($"{engineer.Length} engineer's question(s) - \"{Cut(engineer[0].Sentence, 220)}\" (terms: {string.Join(", ", engineer[0].Terms.Take(6))}). " +
                "Ian, 16 Nov, on JM's drift and Rd/Ro questions: \"those are questions for JM. Are they not?\" Do not ask him: write it as a " +
                "KorStandards analysis.Ruling marked ASSUMED - a confirm-phrase migration in KOR.Drafter db/ on the pattern of " +
                "db/191_TwoNamedMeshPiecesRemainAssumed.sql (Engineer '(drafting assumption)', Confidence 'unverified', Caveat 'ASSUMED: ...', " +
                "the value assumed, and 'Question for an engineer: ...' in the Ruling text) - carry the assumption in the deliverable, and " +
                "tell Ian only that it is routed to the engineer");
        if (reviewer.Length > 0)
            parts.Add($"{reviewer.Length} reviewer's question(s) - \"{Cut(reviewer[0].Sentence, 220)}\". Whether the work is right is a " +
                "review's to answer: run kor_review on the commit, or a Codex audit / fresh read-only second reader on a brief in " +
                "docs/codex/CODEX-<TOPIC>.md, and bring Ian the verdict");
        return new Verdict(true, key, "BRAIN PUSH-BACK (routed): this reply puts " + string.Join("; and ", parts) +
            ". If a question truly is Ian's (scope, cost, order, a go or stop), say why in one sentence and ask it again.",
            string.Join(" | ", routed.Select(q => q.Owner + ": " + q.Sentence)));
    }
}
