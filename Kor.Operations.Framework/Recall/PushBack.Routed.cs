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
///       right / correct / sound / safe / enough, or asks Ian to review / check / audit it (<see cref="ReviewAsk"/>) - refused once:
///       a review answers it (kor_review, a Codex audit, a fresh second reader), not Ian;
///   ENGINEER when the line holds at least <see cref="MinEngineeringTerms"/> distinct engineering terms (<see cref="EngineeringTerm"/>:
///       drift, Rd/Ro, seismic, load combination, coupling, overturning, diaphragm, reinforcement, NBC 4.1.x clauses ...) - refused
///       once: the question is written as a KorStandards analysis.Ruling marked ASSUMED (the KOR.Drafter db/191 pattern), carried in
///       the deliverable, and the engineer answers it.
///   Anything else passes. FAIL OPEN: a question that is not clearly the engineer's or the reviewer's goes to Ian.
/// One refusal per reply per question set (key "routed:" + hash), never under stop_hook_active (the hook skips it).
///
/// DOES NOT: judge whether the engineer or reviewer could really answer it; check that a ruling or review was then written (the
/// refusal says how, nothing confirms it); see a question without '?' ("Tell me which reading you want."); see an engineer's
/// question whose line names fewer than two terms ("Which reading should the report use?" alone on its line); read a question in
/// a quote or code span; judge SubagentStop or peer turns.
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

    private static readonly Regex ReviewAsk = new(
        @"(?i)\b(?:is|are|does|do|did|was|were)\b[^?]*\b" + WorkNoun + @"\b[^?]*\b(?:right|correct|sound|ok|okay|safe|wrong|broken|enough|complete|" +
        @"look(?:s)? (?:right|good|ok))\b" +
        @"|\b(?:can|could|would|will) you\b[^?]*\b(?:review|check|look over|sanity[- ]check|second[- ]read|audit)\b[^?]*\b" + WorkNoun + @"\b",
        RegexOptions.CultureInvariant);

    // Structural-engineering judgement vocabulary. Rd and Ro are case-sensitive (Ro is not "ro"); the rest ignore case.
    // A clause number only in NBC Part 4 shape (4.1.8.12) or after Clause/Table/Sentence: a version 1.0.67 is not a clause.
    private static readonly Regex EngineeringTerm = new(
        @"\b(?:Rd|Ro)\b|(?i:\b(?:drift|seismic|wind (?:load|pressure)s?|snow load|load combinations?|load path|deflections?|base shear|" +
        @"overturning|coupling(?: beams?| ratio)?|coupled walls?|shear walls?|core walls?|diaphragms?|transfer (?:slab|beam|level|diaphragm)s?|" +
        @"punching|stud rails?|rebar|reinforc\w+|f'c|concrete strength|span|cantilever|moments?|shear capacity|capacit(?:y|ies)|ductil\w*|" +
        @"irregularit\w*|periods?|spectr(?:um|al)|importance factor|site class|hazard values?|NBCC?|CSA|A23\.3|S16|footings?|piles?|" +
        @"bearing (?:capacity|pressure)|geotech\w*|slab thickness|column (?:size|section)s?|beam depths?|cracked sections?|stiffness|" +
        @"live load|dead load|superimposed|factored|ULS|SLS|vibration|fire rating|embedment|storey height|story height|lateral|" +
        @"exceedance|limit state)\b|\b4\.1\.\d+(?:\.\d+)*\b|\b(?:Clause|Table|Sentence)\s+\d+(?:\.\d+)+)",
        RegexOptions.CultureInvariant);

    public enum QuestionOwner { Ian, Reviewer, Engineer }

    public sealed record RoutedQuestion(string Sentence, QuestionOwner Owner, IReadOnlyList<string> Terms);

    /// <summary>Every '?' sentence of the reply's prose with its owner. Order is the reply's.</summary>
    public static IReadOnlyList<RoutedQuestion> Questions(string reply)
    {
        var found = new List<RoutedQuestion>();
        foreach (var line in Prose(reply ?? "").Split('\n'))
            foreach (var sentence in Regex.Split(line, @"(?<=[.!?])\s+").Select(s => s.Trim()).Where(s => s.EndsWith('?')))
            {
                var terms = EngineeringTerm.Matches(line).Select(m => m.Value.ToLowerInvariant() is var t && (t == "rd" || t == "ro") ? m.Value : m.Value.ToLowerInvariant())
                    .Distinct(StringComparer.Ordinal).ToArray();
                var q = Regex.Replace(sentence, @"^[\s\-*>\d.)]+|\*\*", "").Trim();
                var owner = IanWord.IsMatch(q) ? QuestionOwner.Ian
                    : ReviewAsk.IsMatch(q) ? QuestionOwner.Reviewer
                    : terms.Length >= MinEngineeringTerms ? QuestionOwner.Engineer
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
