using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// Absence claims checked against ARTIFACTS, not words (#150931; IAN'S PLAN 4 Dec item 5, row 9657 part c). Ian's 17 Nov "Yes"
/// (#133958) made Operations tools/claude_absence_guard.py LOG-only "until rebuilt to check artifacts, not words" - it had been
/// right 3 of 18 judged (#133474). That .py stays as it is ('absence-log', prints nothing). This guard BLOCKS, at Stop, once per
/// reply, only two classes of claim, and only when the turn that ends holds no artifact for it. It runs inside
/// <c>kor capture-check --hook</c> (the existing Stop path every enrolled repo wires), so no settings line is added; each block
/// is a row in oversight.GuardRefusal, Guard <see cref="GuardName"/>.
///
/// (S) A SESSION claim: a session, lead, helper, agent, worker, subagent or window - or a session named by its peer name or
/// 8-hex id (framework-71, 980f318b) - has closed / ended / exited / died, is gone / dead, is not running / not there / not
/// live / not in the list. Allowed only if the same turn ran ListAgents (or list_events), or a LOOK (below) at that session's
/// end: its input names a .jsonl transcript, 'session-end' / 'capture-end', or the claimed id or name. A SendMessage naming
/// the session is not a look (8ec703e7 L1787).
///
/// (F) A NAMED-THING claim: a file, folder, tool, script, record, row or log entry could not be found / does not exist / is
/// missing / is not there / there is no / no such / has not been built|written|created. Allowed only if the same turn ran a LOOK
/// whose argument names the place or the thing: Glob, Grep, LS, Read, or one pipeline of a Bash / PowerShell command that
/// holds a listing, search, read or SELECT verb (<see cref="LookVerb"/>). A look does NOT count when it is CUT (repo rule 12:
/// | head, | tail, Select-Object -First, grep -m, sed -n 'a,bp', TOP n, guard_log.py recent - 16308, 17098) or FAILED (an
/// SQL error, command not found, a traceback - 17098's SELECT of a column that is not there). Any call naming the thing whose
/// own output reports it absent ("No such file", "does not exist") IS the artifact (14768's failed redirect).
///
/// THE MATCH RULE (fixed before the replay; tightened by it, each change named in the code). The claim's OBJECT is its clause
/// (ended by , ; : ! ? a newline or a full stop before a space): the clause AFTER "couldn't find / there is no / no such", the
/// clause BEFORE "does not exist / is missing / hasn't been built". From it the guard takes the claimed NAMES
/// (<see cref="NamesIn"/>): (1) each backticked span; (2) each file name (a word with a known extension: oq.py, index-live.trx);
/// (3) each path (a token holding / or \), split into its segments; (4) each id (row 9657, record #150931, refusal 17095,
/// #12345). Each name becomes KEYS (<see cref="KeysOf"/>): a file name or a path segment of 3+ characters, an id as its digits.
/// A look MATCHES when its argument - the call's whole input JSON (one pipeline, for a shell command), lower case, '\' as '/'
/// - holds a key, case-insensitively and not inside a longer word (<see cref="HasKey"/>: "obj" matches obj/run.log, never
/// Where-Object). A claim with NO name but a thing noun in its object (file, folder, tool, script, record, row, log, entry,
/// table, checker, brief, verb, branch, commit, transcript) is matched through the noun's stores (<see cref="NounStores"/>:
/// 'the log' = GuardRefusal / guard_log / brain.Event / a .log file; 'record' = brain.Memory / kor recall|memory; 'row' and
/// 'board' = Commitment / vw_Board / board_render; a nameless file, folder, script, tool or entry = any listing or search)
/// or a content word of its object. A claim with neither a name nor a thing noun is not an (F) claim.
/// LOCATE: when a look names a claimed FILE NAME, the guard asks where the file IS (<see cref="GitLocate"/>: `git ls-files
/// ':(glob)**/NAME'` in each main checkout beside the cwd's repo, 1.25 s for 13 repos). If it is tracked somewhere, the
/// claim stands only if a look of the turn could SEE that place (<see cref="Covers"/>: the file's own folder named as a path
/// segment, or a recursive look - Glob **, find, -r/-R/-Recurse, git ls-files - rooted above it). So a claim about 'oq.py'
/// is matched by `ls Operations/tools/SqlQuery` or Glob **/oq.py under Operations; three Globs for oq.py in Framework/tools,
/// KOR.Drafter/db and */tools are not (16308). Not tracked anywhere: the name match stands.
///
/// NOT BLOCKED (each excuses one match; the next claim in the reply is still read): a condition clause (if, when, unless,
/// until, once, whether, in case, before, after, without); a claim DESCRIBED, not made - after refuses / blocks / flags /
/// catches / stops + "a claim that" / "a reply saying", or a ", or that ..." coordinate of it (17654: "A new check refuses a
/// claim that a session has closed, or that a named file or record doesn't exist"; a plain "that" is no excuse: "I found that
/// the session has closed" blocks); "yet" next to the phrase ("does not exist yet", 13694); a quoted
/// mention (double quotes or backticks round the phrase - not single quotes, which apostrophes fake); a sentence about model or
/// drawing content ("in the v2 model", beams, walls, storeys - 16345); a meta sentence about absence, claims, guards or hooks
/// (16354, 17114); "doesn't mean ... missing" (15968), "nothing ... is missing" (16349), a check being made ("confirming
/// first that it doesn't exist", 16903); a scoped look ("I don't see X in what I read": 'see' is not a claim verb here); for
/// (S) a negation ("has not ended") and this session itself. A session whose environment has KOR_REVIEWER_SESSION=1
/// (kor_review, kor_task's judge) is never read (FW-RESET M8, carried from the .py). A continuation Stop (stop_hook_active) is
/// never blocked: once per reply.
///
/// REPLAY (14 Dec, every 'absence-log' row 30 Nov - 14 Dec, `kor capture-check --absence-replay`): would block 3 of 128; the
/// judged right 2 of 3 (16308, 17098; 17121 is the known miss), the judged wrong 0 of 29, unjudged 1 of 96 (12495, a session
/// called closed with no look). Re-run 14 Dec with the DESCRIBED excuse (17654): the same 3 of 128 (right 2 of 3, wrong 0 of
/// 29); 17654 (Guard 'absence', its first live block, judged wrong) and 17653 (the same Stop's 'absence-log' row) allowed.
///
/// DOES NOT COVER (same-class faults it misses): a claim whose artifact ran but could not see the thing - refusal 17121 ("a
/// slab type that doesn't exist": the type query ran but could not see the category; a model's content, no store noun), and a
/// ListAgents that ran but does not support the claim; a look at the wrong scope for a thing git does not track (a folder,
/// a scratch file, a DB row named only in words); an absence claim in a continuation reply after another Stop hook blocked;
/// a claim phrased without these verbs ("nothing checks the record", "lacks a checker", "zero"); absence claims in a
/// SendMessage, a file written or a tool-call description (framework-71's "framework-4d (cf7053fc) has closed" went out in a
/// SendMessage); a real claim in the same clause as a description, within 100 characters of refuses/blocks/... + 'a claim
/// that' with no clause end between ("The helper stopped a claim that was wrong because the session has closed" - review
/// 5214); a look verb anywhere in a pipeline counts the whole pipeline; an 8-hex commit sha said to be "not there" is read as a session id (review 5172). It judges the presence and reach of a look,
/// never the truth of the claim.
/// </summary>
public static class AbsenceClaimGuard
{
    public const string GuardName = "absence";
    public const string ReviewerEnv = "KOR_REVIEWER_SESSION";

    public enum Kind { Session, Thing }

    /// <param name="Phrase">the words that make the claim.</param>
    /// <param name="Sentence">the claim's sentence (squashed), what the names are taken from.</param>
    /// <param name="Names">the claimed names (backticks, files, paths, ids) - empty for a noun claim.</param>
    /// <param name="Keys">what a look's argument must contain (lower case).</param>
    public sealed record Claim(Kind Kind, string Phrase, string Sentence, IReadOnlyList<string> Names, IReadOnlyList<string> Keys, int At)
    {
        /// <summary>Where the claimed file was found (<see cref="GitLocate"/>) when no look of the turn reached it.</summary>
        public IReadOnlyList<string> Located { get; init; } = Array.Empty<string>();
    }

    public sealed record Verdict(bool Block, Claim? Claim, string? Reason, string Why);

    private const RegexOptions Ci = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan T = TimeSpan.FromMilliseconds(500);

    // ---- (S) ---------------------------------------------------------------------------------------------------------
    // a peer name (framework-71, kor-drafter-f6) or an 8-hex session id, or a session noun
    private const string SessionSubject = @"(?<subj>\b(?:session|lead|helper|agent|worker|subagent|sub-agent|window)s?\b|\b[a-z]+(?:-[a-z0-9]+)*-[a-z]?\d+[a-z0-9]*\b|\b[0-9a-f]{8}\b)";
    private const string SessionState =
        @"(?<state>(?:has|have|had|is|are|was|were)\s+(?:already\s+|now\s+|since\s+)?(?:closed|ended|exited|died|gone|dead|finished\s+and\s+closed)\b" +
        @"|(?:closed|ended|exited|died)\b(?!\s+up\b)" +
        @"|(?:is|are|was|were)(?:\s+not|n't|\s+no\s+longer)\s+(?:running|there|live|alive|open|listed|in\s+the\s+list)\b" +
        @"|(?:isn't|aren't|wasn't|weren't)\s+(?:running|there|live|alive|open|listed|in\s+the\s+list)\b" +
        @"|no\s+longer\s+(?:running|exists?|there|live|alive)\b)";
    // the subject, then an optional parenthesis ("lead (980f318b)") and at most three words, then the state
    private static readonly Regex SessionClaim = new(SessionSubject + @"(?<gap>(?:\s*\([^)\n]{0,60}\))?(?:\s+[\w'-]+){0,3}?)\s+" + SessionState, Ci, T);

    // ---- (F) ---------------------------------------------------------------------------------------------------------
    internal static readonly Regex ThingClaim = new(
        @"\b(?:couldn't|could\s+not|can't|cannot|can\s+not|didn't|did\s+not|unable\s+to|failed\s+to)\s+(?:find|locate)\b" +
        @"|\b(?:does\s+not|doesn't|do\s+not|don't|did\s+not|didn't)\s+exist\b|\bnon-?existent\b" +
        @"|\b(?:is|are|was|were)\s+(?:missing|absent|not\s+there|nowhere)\b|\b(?:isn't|aren't|wasn't|weren't)\s+there\b" +
        @"|\bnot\s+found\b|\bthere\s+(?:is|are|was|were)\s+no\b|\bno\s+such\b" +
        // kor-drafter-f6, 3 Dec 18:1x (#150931): "The `--source` check that the format describes hasn't been built" - it had
        @"|\b(?:hasn't|has\s+not|haven't|have\s+not|isn't|is\s+not|aren't|are\s+not|wasn't|was\s+not)\s+(?:been\s+)?(?:built|written|created)\b", Ci, T);

    /// <summary>The thing nouns of (F): a claim naming none of these and no name is not about a store.</summary>
    private static readonly Regex ThingNoun = new(
        @"\b(?<n>files?|folders?|director(?:y|ies)|dirs?|tools?|scripts?|records?|rows?|logs?|entr(?:y|ies)|tables?|checkers?|briefs?|verbs?|exe|binar(?:y|ies)|branch(?:es)?|worktrees?|transcripts?|refusals?|commits?|board)\b", Ci, T);

    /// <summary>The stores a thing noun names, for a claim with no name (17098 'couldn't find them in the log').</summary>
    public static readonly IReadOnlyDictionary<string, string[]> NounStores = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["log"] = new[] { "guardrefusal", "guard_log", "brain.event", "kor events", ".log" },
        ["refusal"] = new[] { "guardrefusal", "guard_log" },
        ["record"] = new[] { "brain.memory", "kor recall", "kor.exe recall", "kor memory", "kor.exe memory", "recall" },
        ["row"] = new[] { "commitment", "vw_board", "board_render", "kor board", "kor.exe board" },
        ["board"] = new[] { "commitment", "vw_board", "board_render", "kor board", "kor.exe board" },
        ["commit"] = new[] { "git log", "git show", "git rev-parse", "git branch", "git cat-file" },
        ["branch"] = new[] { "git branch", "git ls-remote", "git rev-parse", "git log" },
        ["worktree"] = new[] { "git worktree" },
        // a verb or command of a CLI: its verb list or its --help (17094 listed TakeoffCli/Verbs and grepped TakeoffVerbs.cs)
        ["verb"] = new[] { "verb", "verbs", "--help", " help" },
        ["transcript"] = new[] { ".jsonl" },
        // a file, folder, script, tool or entry with no name: any listing or search of the turn counts (it names no place to match)
        ["file"] = new[] { AnyListing }, ["folder"] = new[] { AnyListing }, ["director"] = new[] { AnyListing }, ["dir"] = new[] { AnyListing },
        ["script"] = new[] { AnyListing, ".py", ".ps1", ".sh" }, ["tool"] = new[] { AnyListing }, ["entr"] = new[] { AnyListing },
    };

    /// <summary>The key a no-name file/folder/script/tool claim carries: matched by any listing or search call.</summary>
    public const string AnyListing = "\u0001any-listing";
    private static readonly Regex Listing = new(@"(?:^|[\s;&|(""'`])(?:ls|dir|find|fd|tree|Test-Path|Get-ChildItem|gci|grep|egrep|rg|Select-String|sls|git\s+ls-files)\b", Ci, T);

    // names
    private static readonly Regex Backtick = new(@"`(?<v>[^`\n]{2,160})`", Ci, T);
    private static readonly Regex FileName = new(
        @"(?<![\w.-])(?<v>[\w][\w.-]*\.(?:py|cs|csproj|ps1|psm1|sql|md|json|jsonl|txt|csv|tsv|exe|dll|xml|ya?ml|config|sh|bat|cmd|toml|ini|log|trx|dxf|dwg|e2k|edb|xlsx?|pdf|html?|png|zip|sln|props|targets|db))\b", Ci, T);
    private static readonly Regex PathTok = new(@"(?<v>(?:[A-Za-z]:)?(?:[\w.-]+[\\/])+[\w.-]*)", Ci, T);
    // the brief's things: a record, row or log entry by its id ("There is no job 99999" - 15338, a deliberate dummy - is no store)
    private static readonly Regex IdTok = new(@"\b(?:rows?|records?|refusals?|reviews?|events?|issues?|commits?)\s+#?(?<v>\d{3,})\b|#(?<v>\d{3,})\b", Ci, T);
    // a content word of 4+ letters, or a 3-character token holding a digit (".f2k" -> f2k)
    private static readonly Regex Content = new(@"[A-Za-z][A-Za-z0-9_.-]{3,}|\b[A-Za-z0-9]*\d[A-Za-z0-9]*[A-Za-z][A-Za-z0-9]*\b", Ci, T);
    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "that", "this", "there", "these", "those", "them", "they", "then", "than", "with", "from", "into", "what", "which", "where",
        "when", "have", "been", "were", "does", "doesn't", "didn't", "couldn't", "could", "would", "should", "find", "found",
        "exist", "exists", "missing", "about", "only", "also", "just", "still", "because", "said", "says", "your", "mine",
        "couldn", "hasn", "doesn", "didn", "wasn", "isn", "aren", "weren", "haven", "cannot", "built", "written", "created",
        "their", "here", "none", "nothing", "anything", "something", "every", "each", "some", "such", "look", "looked",
        "search", "searched", "file", "files", "folder", "tool", "tools", "script", "record", "records", "entry", "table",
    };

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
    // repo rule 12: a truncated command cannot support a claim about the whole - and an absence claim is one (16308's grep |
    // head -3; 17098's guard_log.py recent | head)
    private static readonly Regex Truncated = new(
        @"\|\s*(?:head|tail)\b|\bSelect-Object\s+-(?:First|Last)\b|\bselect\s+-(?:first|last)\b|\bgrep\b[^|]*\s-m\s*\d|\bsed\s+-n\s+['""]?\d+,\d+p|\bTOP\s*\(?\s*\d+|-TotalCount\b|\bguard_log\.py[""']?\s+recent\b", Ci, T);
    // the look failed: an SQL error, an unknown command, a traceback - it saw nothing (17098's SELECT of a column that is not there)
    private static readonly Regex Failed = new(
        @"\bMsg \d+, Level \d+|Invalid (?:column|object) name|Incorrect syntax near|is not recognized as|command not found|Traceback \(most recent call last\)|ParserError|CommandNotFoundException", Ci, T);
    // an error result that IS the proof of absence (ls of a missing file)
    private static readonly Regex AbsentResult = new(@"No such file|cannot find (?:path|the (?:path|file))|does not exist|(?<!command )not found|\(0 rows affected\)", Ci, T);
    private static readonly Regex ModelContent = new(@"\bin\s+(?:the\s+|her\s+|his\s+|our\s+|their\s+|Omar's\s+)?(?:v\d+\s+|old\s+|new\s+|reference\s+)?(?:model|drawing|drawings|dxf|dwg|safe|etabs|revit|e2k|edb|plan|sheet)\b", Ci, T);
    private static readonly Regex Meta = new(@"\babsence\b|\bclaim\w*|\bguards?\b|\bhooks?\b", Ci, T);
    // structural content: a drawing or model review ("the east headers H3/H4 are missing on L3-L13", 16345)
    private static readonly Regex Structural = new(
        @"\b(?:beams?|columns?|walls?|slabs?|footings?|stor(?:ey|y|eys|ies)|levels?|grids?|gridlines?|headers?|openings?|joists?|piles?|pads?|outlines?|lintels?|braces?|studs?|rebar|members?|sections?|dimensions?|tags?|layers?|viewports?|sheets?|plans?|elevations?|loads?)\b", Ci, T);
    // in the same clause before the phrase: not a report of what a look found ("an empty result doesn't mean the files are
    // missing", 15968) or a completeness claim ("nothing from this session is missing", 16349)
    private static readonly Regex NotAReport = new(
        @"\b(?:doesn't|does\s+not|didn't|did\s+not|don't|do\s+not|not)\s+(?:mean|imply|prove|show)\b[^.;:!?\n]{0,80}$|\b(?:rather\s+than|instead\s+of|not\s+because)\b[^.;:!?\n]{0,60}$" +
        @"|\b(?:nothing|none|no\s+one|neither)\b[^.,;:!?\n]{0,60}$" +
        // a check being made: "confirming first that it doesn't exist" (16903)
        // (the verb as an action, never the noun: "The `--source` check that the format describes hasn't been built" is a claim)
        @"|\b(?:confirming|checking|verifying|making\s+sure|ensuring|to\s+(?:confirm|check|verify|make\s+sure|ensure))\b(?:\s+\w+){0,2}?\s+(?:that|whether|if)\b[^.;:!?\n]{0,60}$", Ci, T);
    private static readonly Regex SelfSession = new(@"\b(?:this|my|our|the\s+current)\s+$", Ci, T);
    private static readonly Regex Negated = new(@"\b(?:not|n't|never)\b", Ci, T);
    private static readonly Regex SentenceEnd = new(@"(?<=[.!?])\s|\n", Ci, T);

    /// <summary>A Bash/PowerShell command that looks: lists, searches, reads or selects.</summary>
    public static readonly Regex LookVerb = new(
        @"(?:^|[\s;&|(""'`])(?:ls|dir|find|fd|tree|stat|test|Test-Path|Get-ChildItem|gci|Get-Item|gi|Resolve-Path|Get-Content|gc|type|cat|head|tail|sed|awk|less|grep|egrep|rg|Select-String|sls|where|where\.exe|which|Get-Command|wc|file|git|sqlcmd|SELECT|oq\.py|oqwide\.py|kor(?:\.exe)?|guard_log\.py|board_render\.py|kor_brain\.py|jq|Get-Process|tasklist)\b", Ci, T);
    private static readonly HashSet<string> LookTools = new(StringComparer.Ordinal) { "Glob", "Grep", "LS", "Read", "NotebookRead" };

    /// <summary>The verdict for the turn that is ending. <paramref name="env"/> = the session's environment (the hook
    /// inherits it): KOR_REVIEWER_SESSION=1 is never read.</summary>
    /// <param name="locate">where a claimed FILE NAME is (absolute paths, '/' separators): null = <see cref="GitLocate"/> under
    /// the projects folder of the turn's cwd. Asked only when a call of the turn already proves the claim by name (a look naming the file, or a call whose output reports it absent) - a turn with none costs nothing.</param>
    public static Verdict Decide(TurnCapture.Turn? turn, bool stopHookActive, Func<string, string?> env, Func<string, IReadOnlyList<string>>? locate = null)
    {
        if (stopHookActive) return new(false, null, null, "stop_hook_active - once per reply");
        if (env(ReviewerEnv) == "1") return new(false, null, null, "a reviewer session (KOR_REVIEWER_SESSION=1)");
        if (turn is null || string.IsNullOrWhiteSpace(turn.FinalReply)) return new(false, null, null, "no reply to read");
        try
        {
            locate ??= name => GitLocate(name, turn.Tools.Select(t => t.Cwd).FirstOrDefault(c => c is not null));
            foreach (var c in Claims(turn.FinalReply))
            {
                if (Artifact(c, turn.Tools) is not { } a) return new(true, c, Reason(c), $"{c.Kind} claim '{c.Phrase}' with no artifact in the turn");
                // a look names the file: it proves absence only if it could see where the file IS (16308: three Globs for
                // oq.py, none in Operations/tools/SqlQuery where it lives)
                var files = c.Kind == Kind.Thing ? c.Names.Where(n => FileName.IsMatch(n) && !n.Contains('/') && !n.Contains('\\')).ToList() : new List<string>();
                if (files.Count == 0) continue;
                var located = files.SelectMany(f => locate(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (located.Count == 0 || turn.Tools.Any(t => located.Any(p => Covers(t, p)))) continue;
                var cl = c with { Located = located };
                return new(true, cl, Reason(cl), $"{c.Kind} claim '{c.Phrase}': it is at {string.Join(", ", located.Take(3))}, which no look of the turn reached");
            }
            return new(false, null, null, "no unproven session or named-thing absence claim");
        }
        catch (RegexMatchTimeoutException) { return new(false, null, null, "regex timeout - allowed"); }
    }

    /// <summary>Every (S) and (F) claim in the reply that no excuse covers, in order.</summary>
    public static List<Claim> Claims(string reply)
    {
        var claims = new List<Claim>();
        foreach (Match m in SessionClaim.Matches(reply))
        {
            var subj = m.Groups["subj"];
            // review 5172: a machine (KOR-210, KOR-302N) is not a session
            if (Regex.IsMatch(subj.Value, @"^kor-\d", Ci)) continue;
            var before = reply[Math.Max(0, subj.Index - 120)..subj.Index];
            if (Negated.IsMatch(m.Groups["gap"].Value) || SelfSession.IsMatch(before)) continue;
            if (Excused(reply, m.Index, m.Index + m.Length, before, session: true)) continue;
            var sentence = SentenceOf(reply, m.Index, m.Index + m.Length);
            var keys = new List<string>();
            if (subj.Value.Contains('-') || Regex.IsMatch(subj.Value, @"^[0-9a-f]{8}$")) keys.Add(subj.Value.ToLowerInvariant());
            foreach (Match id in Regex.Matches(m.Value, @"\b[0-9a-f]{8}\b|\b[a-z]+(?:-[a-z0-9]+)*-[a-z]?\d+[a-z0-9]*\b", Ci)) keys.Add(id.Value.ToLowerInvariant());
            claims.Add(new Claim(Kind.Session, Squash(m.Value), sentence, keys.Distinct().ToList(), keys.Distinct().ToList(), m.Index));
        }
        foreach (Match m in ThingClaim.Matches(reply))
        {
            var before = reply[Math.Max(0, m.Index - 120)..m.Index];
            if (Excused(reply, m.Index, m.Index + m.Length, before, session: false) || NotAReport.IsMatch(before)) continue;
            var sentence = SentenceOf(reply, m.Index, m.Index + m.Length);
            if (YetAfter.IsMatch(reply[(m.Index + m.Length)..Math.Min(reply.Length, m.Index + m.Length + 40)]) || YetBefore.IsMatch(before)) continue;
            if (ModelContent.IsMatch(sentence) || Meta.IsMatch(sentence) || Structural.IsMatch(sentence)) continue;
            // the claim's own object - its CLAUSE: after "couldn't find / there is no / no such", before "does not exist / is missing
            // / hasn't been built" ("the command itself hasn't been built" - 16111 - names no store, though its sentence says "an
            // entry"; "`IAN-APPROVED-SKIP-SAMPLE 99999`  There is no job 99999" - 15338 - is not about the backticked phrase)
            var after = Regex.IsMatch(m.Value, @"^(?:couldn't|could|can't|cannot|can|didn't|did|unable|failed|there|no\s)", Ci);
            var clause = after ? ClauseAfter(reply, m.Index + m.Length) : ClauseBefore(before);
            var names = NamesIn(clause);
            var keys = KeysOf(names);
            if (keys.Count == 0) names.Clear();   // a name too short to match ("H3/H4") is no name
            if (names.Count == 0)
            {
                var obj = clause.Length <= 60 ? clause : after ? clause[..60] : clause[^60..];
                var nouns = ThingNoun.Matches(obj).Select(n => n.Groups["n"].Value.ToLowerInvariant().TrimEnd('s')).ToList();
                if (nouns.Count == 0) continue;   // no name, no store noun: model content, not a store's (17121, the known miss)
                foreach (var n in nouns)
                    foreach (var (noun, stores) in NounStores)
                        if (n.StartsWith(noun, StringComparison.OrdinalIgnoreCase)) keys.AddRange(stores);
                keys.AddRange(Content.Matches(obj).Select(w => w.Value.ToLowerInvariant().Trim('.', '-'))
                                     .Where(w => (w.Length >= 4 || w.Length == 3 && w.Any(char.IsDigit)) && !Stop.Contains(w) && !ThingNoun.IsMatch(w)));
            }
            claims.Add(new Claim(Kind.Thing, Squash(m.Value), sentence, names, keys.Distinct().ToList(), m.Index));
        }
        return claims.OrderBy(c => c.At).ToList();
    }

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

    // a clause ends at , ; : ! ? a newline, or a full stop followed by a space (not the dot of "oq.py")
    private const string ClauseEnd = @"[,;:!?\n]|\.(?=\s|$)";

    public static string ClauseAfter(string text, int at)
    {
        var e = Regex.Match(text[at..], ClauseEnd);
        return text[at..(e.Success ? at + e.Index : text.Length)];
    }

    public static string ClauseBefore(string before)
    {
        var all = Regex.Matches(before, ClauseEnd);
        return all.Count == 0 ? before : before[(all[^1].Index + all[^1].Length)..];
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

    /// <summary>The claimed names of a sentence (the match rule, steps 1-4 of the summary).</summary>
    public static List<string> NamesIn(string sentence)
    {
        var names = new List<string>();
        foreach (Match m in Backtick.Matches(sentence)) names.Add(m.Groups["v"].Value);
        foreach (Match m in FileName.Matches(sentence)) names.Add(m.Groups["v"].Value);
        foreach (Match m in PathTok.Matches(sentence)) if (m.Groups["v"].Value.Trim('/', '\\', '.').Length >= 3) names.Add(m.Groups["v"].Value);
        foreach (Match m in IdTok.Matches(sentence)) names.Add("#" + m.Groups["v"].Value);
        return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>A name's keys: a file name or each path segment of 3+ characters as written, an id as its digits.</summary>
    public static List<string> KeysOf(IEnumerable<string> names)
    {
        var keys = new List<string>();
        foreach (var n in names)
        {
            if (n.StartsWith('#')) { keys.Add(n[1..]); continue; }
            var parts = n.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries)
                         .Select(p => p.Trim().Trim('*', '.', '\'', '"', ',', ':', ';', '(', ')')).Where(p => p.Length >= 3 && !Regex.IsMatch(p, @"^[A-Za-z]:$"));
            keys.AddRange(parts.Select(p => p.ToLowerInvariant()));
        }
        return keys.Distinct().ToList();
    }

    /// <summary>The call that proves the claim, or null (the artifact rule of the summary).</summary>
    public static TurnCapture.ToolCall? Artifact(Claim c, IReadOnlyList<TurnCapture.ToolCall> tools)
    {
        foreach (var t in tools)
        {
            var arg = Arg(t);
            if (c.Kind == Kind.Session)
            {
                if (t.Name is "ListAgents" || t.Name.EndsWith("list_events", StringComparison.Ordinal)) return t;
                if (!IsLook(t)) continue;   // a message that mentions the session is not a look at it
                if (arg.Contains(".jsonl") || arg.Contains("session-end") || arg.Contains("capture-end")) return t;
                if (c.Keys.Any(k => HasKey(arg, k))) return t;
                continue;
            }
            // a call naming the thing whose own output reports it absent IS the proof, whatever the call ("> obj/run.log" failing
            // with "No such file or directory" - 14768)
            if (t.Output is { } ab && AbsentResult.IsMatch(ab) && c.Keys.Any(k => HasKey(arg, k))) return t;
            // a look that failed saw nothing - unless its error IS the absence (ls of a missing file)
            if (t.Output is { } o && (Failed.IsMatch(o) || t.IsError && !AbsentResult.IsMatch(o))) continue;
            if (t.Name is "Bash" or "PowerShell" && t.Command is { } cmd)
            {
                // each pipeline of the command on its own: one that names the key, looks, and is not cut (rule 12)
                foreach (var p in Pipelines(cmd))
                {
                    if (Truncated.IsMatch(p)) continue;
                    var pa = p.Replace('\\', '/').ToLowerInvariant();
                    if (LookVerb.IsMatch(p) && c.Keys.Any(k => HasKey(pa, k))) return t;
                    if (c.Keys.Contains(AnyListing) && Listing.IsMatch(p)) return t;
                }
                continue;
            }
            if (LookTools.Contains(t.Name) && c.Keys.Any(k => HasKey(arg, k))) return t;
            if (c.Keys.Contains(AnyListing) && t.Name is "Glob" or "Grep" or "LS") return t;
        }
        return null;
    }

    /// <summary>
    /// Where a file NAME is tracked: `git ls-files ':(glob)**/NAME'` in each main checkout (a child folder holding a .git
    /// FOLDER - worktrees are skipped) of the folder above the cwd's repo (C:/VIsual Studio Projects). 13 repos took 1.25 s
    /// on 14 Dec. Each git call is capped at 3 s and the whole at <see cref="LocateBudget"/>; a fault or no cwd is "not found"
    /// (fails open to the name match). Untracked files (scratch, bin/obj) are not seen.
    /// </summary>
    public static IReadOnlyList<string> GitLocate(string name, string? cwd)
    {
        var found = new List<string>();
        try
        {
            if (cwd is null || !Directory.Exists(cwd) || name.IndexOfAny(new[] { '*', '?', '[', ':', '"' }) >= 0) return found;
            var top = Git.TopLevelFast(cwd);
            var root = top is null ? null : Path.GetDirectoryName(top.TrimEnd('/', '\\'));
            if (root is null || !Directory.Exists(root)) return found;
            var until = DateTime.UtcNow + LocateBudget;
            foreach (var repo in Directory.EnumerateDirectories(root).Where(d => Directory.Exists(Path.Combine(d, ".git"))))
            {
                if (DateTime.UtcNow > until) break;
                var o = Git.Run(repo, TimeSpan.FromSeconds(3), "ls-files", "--", $":(glob)**/{name}");
                if (o is null) continue;
                foreach (var rel in o.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    found.Add((repo.Replace('\\', '/').TrimEnd('/') + "/" + rel).ToLowerInvariant());
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
                                    or System.ComponentModel.Win32Exception) { }
        return found;
    }

    public static readonly TimeSpan LocateBudget = TimeSpan.FromSeconds(5);

    // case-sensitive: a short flag holding r or R (-r, -rn, -R, -lR), never -Force or -Path
    private static readonly Regex Recursive = new(@"\bfind\b|\s-(?:[a-z]{0,3}r[a-z]{0,3}|[a-zA-Z]{0,2}R)\b|-(?i:recurse)\b|--recursive\b|\btree\b|\bgit\s+(?:ls-files|grep)\b|\brg\s+--files\b|\bwhere\s+/r\b",
                                                  RegexOptions.CultureInvariant, T);

    /// <summary>
    /// Whether a call could SEE the file at <paramref name="located"/> (absolute, '/', lower case): a look (not cut, not
    /// failed) whose argument names the file's own folder as a path segment (`ls Operations/tools/SqlQuery`, Read of
    /// .../SqlQuery/oq.py), or a recursive look (Glob '**', find, -r/-R/-Recurse, git ls-files) rooted at a folder above it.
    /// </summary>
    public static bool Covers(TurnCapture.ToolCall t, string located)
    {
        var dir = located[..Math.Max(0, located.LastIndexOf('/'))];
        var leaf = dir[(dir.LastIndexOf('/') + 1)..];
        if (t.Output is { } o && (Failed.IsMatch(o) || t.IsError && !AbsentResult.IsMatch(o))) return false;
        bool NamesLeaf(string a) => leaf.Length >= 3 && Regex.IsMatch(a, $@"(?:^|[/""' ]){Regex.Escape(leaf)}(?:[/""' ]|$)");
        bool Above(string a) => Ancestors(dir).Any(x => a.Contains(x, StringComparison.Ordinal));
        if (t.Name is "Bash" or "PowerShell" && t.Command is { } cmd)
            return Pipelines(cmd).Any(p =>
            {
                if (Truncated.IsMatch(p) || !LookVerb.IsMatch(p)) return false;
                var a = Norm(p);
                return NamesLeaf(a) || Recursive.IsMatch(p) && (Above(a) || t.Cwd is { } cw && dir.StartsWith(Norm(cw), StringComparison.Ordinal) && !a.Contains(":/"));
            });
        if (!LookTools.Contains(t.Name)) return false;
        var arg = Norm(t.Input ?? "");
        if (NamesLeaf(arg)) return true;
        if (t.Name == "Glob" && arg.Contains("**"))
        {
            var path = Regex.Match(arg, @"""path""\s*:\s*""(?<p>[^""]*)""") is { Success: true } pm ? pm.Groups["p"].Value : t.Cwd is { } c0 ? Norm(c0) : null;
            return path is not null && dir.StartsWith(path.TrimEnd('/'), StringComparison.Ordinal);
        }
        return false;
    }

    // every folder above the file's folder, down from two levels below the drive ("c:/visual studio projects/operations" ...)
    private static IEnumerable<string> Ancestors(string dir)
    {
        var parts = dir.Split('/');
        for (var i = parts.Length; i >= 2; i--) yield return string.Join("/", parts.Take(i));
    }

    private static string Norm(string s)
    {
        var a = s.Replace("\\\\", "/").Replace('\\', '/').ToLowerInvariant();
        return Regex.Replace(a, @"(?<![\w])/([a-z])/", "$1:/");   // git bash /c/... = c:/...
    }

    /// <summary>A command's pipelines: split at &amp;&amp;, ||, ';' and newlines (quotes are not honoured - a split inside a
    /// quoted string only makes a piece smaller).</summary>
    public static IEnumerable<string> Pipelines(string command) =>
        Regex.Split(command, @"&&|\|\||;|\r?\n").Select(s => s.Trim()).Where(s => s.Length > 0);

    /// <summary>The key in the argument, not inside a longer word: "obj" matches "obj/run.log", never "Where-Object".</summary>
    public static bool HasKey(string arg, string key)
    {
        if (key.Length == 0) return false;
        for (var i = arg.IndexOf(key, StringComparison.Ordinal); i >= 0; i = arg.IndexOf(key, i + 1, StringComparison.Ordinal))
        {
            var okBefore = !char.IsLetterOrDigit(key[0]) || i == 0 || !char.IsLetterOrDigit(arg[i - 1]);
            var end = i + key.Length;
            var okAfter = !char.IsLetterOrDigit(key[^1]) || end >= arg.Length || !char.IsLetterOrDigit(arg[end]);
            if (okBefore && okAfter) return true;
        }
        return false;
    }

    /// <summary>Glob, Grep, LS, Read, or a Bash/PowerShell command holding a <see cref="LookVerb"/>.</summary>
    public static bool IsLook(TurnCapture.ToolCall t) =>
        LookTools.Contains(t.Name) || (t.Name is "Bash" or "PowerShell" && t.Command is { } cmd && LookVerb.IsMatch(cmd));

    /// <summary>A call's argument as matched: the whole input JSON (or the command), lower case, every '\\' and '\' as '/'.</summary>
    public static string Arg(TurnCapture.ToolCall t) =>
        (t.Input ?? t.Command ?? "").Replace("\\\\", "/").Replace('\\', '/').ToLowerInvariant();

    public static string Reason(Claim c) => c.Kind == Kind.Session
        ? $"kor absence (#150931): the reply says a session is gone (\"{Clip(c.Phrase, 80)}\") but this turn did not look. Run ListAgents " +
          "(or read that session's transcript end / its session-end event) in this turn, then say what it shows - or say only what you " +
          "know (\"I have not checked whether it is running\"). Asked once; stopping again is allowed."
        : c.Located.Count > 0
        ? $"kor absence (#150931): the reply says a named thing is absent (\"{Clip(c.Phrase, 60)}\" in: \"{Clip(c.Sentence, 160)}\") but git " +
          $"ls-files has it at {string.Join(", ", c.Located.Take(3))}, and no look of this turn reached that folder. Look there (ls or Glob " +
          "of that folder), then say what it shows - or say only where you looked. Asked once; stopping again is allowed."
        : $"kor absence (#150931): the reply says a named thing is absent (\"{Clip(c.Phrase, 60)}\" in: \"{Clip(c.Sentence, 160)}\") but no " +
          $"listing or search in this turn names {(c.Names.Count > 0 ? string.Join(", ", c.Names.Take(4)) : "the place it names")}. Run one whose " +
          "argument names the thing or its folder (Glob **/<name>, Grep, ls/Get-ChildItem <folder>, or a SELECT for the record/row), then say " +
          "what it found - or say only what you looked at. Asked once; stopping again is allowed.";

    public static string Squash(string s) => Regex.Replace(s, @"\s+", " ").Trim();

    private static string Clip(string s, int n) => s.Length <= n ? s : s[..(n - 3)] + "...";
}
