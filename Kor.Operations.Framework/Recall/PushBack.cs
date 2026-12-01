using System.Text.RegularExpressions;
using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Stall;
using Kor.Operations.Framework.Whole;

namespace Kor.Operations.Framework.Recall;

/// <summary>
/// Board row 1893 part 3, the push-back (BRAIN lane, 10 Nov): a Stop check on the reply about to go to Ian.
///
/// RULE 1, DECIDED. The reply proposes or asks (<see cref="IsProposal"/>), and one of its <see cref="Nearest"/> nearest records
/// (<see cref="BrainRecall.Rank"/>) is a DECISION or DEAD END that carries Ian's own quoted words, scored at least
/// <see cref="MinScore"/> on at least <see cref="MinTermsHit"/> shared words, and the reply does not cite it by id. Then the turn is
/// refused once, quoting his words and the record: re-read it, cite it, or say plainly to Ian that the proposal goes against it.
///
/// RULE 2, SEEN. The reply tells Ian he has seen or looked at something (<see cref="SeenClaim"/>), and the claim's sentence names no
/// evidence (a record or row id, quoted words) and is not itself inside quotation marks. Nothing in the brain
/// records what Ian has seen, so no claim of it can be checked: the turn is refused once, asking for the evidence (his message, a file
/// opened on his screen) or the claim out. From 10 Nov: "the sheets you've seen" - Ian: "I HAVEN"T SEEN ANY THING YET?!?!?!".
///
/// RULE 3, DID. A first-person opened/read/re-read/looked-at report needs a completed reading call AFTER the last hook refusal
/// in this turn. With no refusal in this turn, any earlier session read suffices: deliberate looseness for recaps, without
/// checking that the earlier read was of the thing named. Does NOT match objects or judge whether a read was whole.
///
/// RULE 5, RESULT. A run/job/build/suite/test-run outcome needs a completed result read after the last human prompt:
/// a gate, console/log, trx/test-result, verdict, -last.txt or response file, or a build/test's own result/exit line.
/// Every result read needs an outcome in its returned content; a filename or progress tail is insufficient.
/// Text files carrying test summaries/verdicts and same-command shell-variable reads count too.
/// Unittest/pytest/check/review/status commands and scripts named or invoked as run/test/gate/build/deploy/sql runners count.
/// Inline Python must read a result file; a selected step exit is not the run's exit. Startup notices do not count.
/// Outcomes reuse ToolClassifier, TurnCapture.GateFailSeen and WholeGate.Readings; bare exits in prose files do not count.
/// Git, transcripts (.jsonl), brain/record reads, holder/lock/started/lane-status files, listings, process inspectors
/// (including Process/Wedged/Find-* scripts), and peer notifications cannot supply a result. PDF/PNG reads do not count.
/// Producing a PDF/file/plot IS an outcome claim. Test-suite counts and counted pass/fail summaries are claims too.
/// Table cells and list items are separate sentences: an unknown-result admission never exempts a separate outcome sentence.
/// Unknown results, negative subjects, ongoing element counts, starts, conditions and quotes are not finished outcomes;
/// "no doubt", "no question" and "no surprise" do not negate a subject.
/// An earlier-turn result recapped now and a status relayed from another session's message still need a result read THIS turn.
/// "run 23 started" backed by a process check is outside this rule. A numbered run claim needs a read whose paths/file arguments
/// name that number or no run number; v4/v5 labels are matched too. Shell-variable selections use filenames in their own output.
/// Both identities credit. This does NOT match job numbers, arbitrary set tags or build ids; absent identities remain compatible.
/// Read line-number prefixes are removed before outcome/tail checks. An unfinished stage or a run.json step list with missing
/// exits (including a truncated/detail-only print) cannot credit a finished outcome. A completed count-only update may still credit.
/// Calls use CommandSegments.Split with pipelines kept together. Echo/date boundaries, tail file headers and status-script
/// per-file summaries attribute output; without attribution every printing command must be a result source. Silent assignments
/// and directory changes bind later reads. Unknown/mixed output stays uncredited; the parser is not a shell interpreter.
/// Does NOT verify claimed counts or enforce their position in the reply; the refusal asks for
/// X of Y first and the check owed. Same-class miss: "it is ready" without a run/job/build/suite reference is not recognised.
///
/// RULE 4, SEARCHED. A proposal to build/add a named artifact needs a search call since the last human prompt AND an account
/// of what was searched (including named existing files/verbs). Writing a handover, note or commit is not a build.
/// An exact normalised repeat of an earlier searched, explained proposal is exempt; a new sentence still needs its own turn's search.
/// Quoted/code text and negated proposals are excluded. This checks observable calls and words, not relevance or search quality.
///
/// Each refusal fires once per session per key (a record id, or rule 2/3/4/5's claim), and never when Claude Code says a Stop hook is
/// already active, so it cannot loop. Does NOT: judge whether the proposal really contradicts the decision (a shared-word match is
/// not a contradiction, so rule 1 asks, it does not decide); see a decision recorded under other words; check a finding (reviews,
/// measurements: only Ian's decisions and dead ends); infer a paraphrase of a previous proposal.
/// FALSE ALARMS, measured 10 Nov with kor recall --replay: OverLORD cde1e168, 44 replies - first version 6 refusals, 5 false (3 "you
/// approved" claims naming their record or date, 1 the phrase quoted back, 1 the bare word "proposal"), so those were cut; after, 2
/// refusals: the trap-e claim, and #131858 (Ian: "I dont want this delaying the packages for omar and jm") on a reply proposing a new lane,
/// judged plausibly right. Drafter lane fbcc2875, 7 replies: 0.
/// </summary>
public static class PushBack
{
    public const int Nearest = 5;
    public const double MinScore = 12.0;
    public const int MinTermsHit = 4;
    public const int MinReplyChars = 60;

    private static readonly Regex Proposal = new(
        @"(?i)\b(should I|shall I|do you want( me)?|want me to|would you like|I propose|I'd propose|I recommend|my recommendation|the fix is|the plan is|my plan|your call|options? (are|is)\b|option [a-c1-3]\b)",
        RegexOptions.CultureInvariant);

    // Rule 4's extra forms deliberately do not broaden rule 1's ranking trigger.
    private static readonly Regex BuildProposal = new(
        @"(?i)\b(the fix that would hold|I(?:'ll|’ll| will)|we (?:should|could|can)|let(?:'s|’s| us)|I (?:can|could))\b(?!['’]t\b)",
        RegexOptions.CultureInvariant);
    private const string BuiltThingPattern = @"\b(?:check|guard|hook|gate|rule|tool|verb|script|table|migration|test|brief|column|command|adapter|feature|screen|page|report generator)s?\b";
    private static readonly Regex BuiltThing = new(BuiltThingPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex BuildWord = new(
        @"(?i)\b(?:build(?:ing)?|add(?:ing)?|writ(?:e(?!-up\b)|ing)|creat(?:e|ing)|extend(?:ing)?|wir(?:e|ing))\b",
        RegexOptions.CultureInvariant);
    private static readonly Regex ImpliedBuild = new(
        // Keep the original shorthand vocabulary; "put the new column into your installed app" is deployment.
        @"(?i)\bnew (?:check|guard|hook|rule|tool|verb|script|table|brief)\b|\bthe fix(?: that would hold)? is (?:a |the )?" + BuiltThingPattern +
        @"|\b(?:want|like)\b[^.!?\n]*" + BuiltThingPattern + @"\s+built\b",
        RegexOptions.CultureInvariant);
    // "Start the test build", "check against the build", "install today's build" propose using an existing binary.
    private static readonly Regex BuildNoun = new(
        @"(?i)\b(?:the|a|this|that|test|new|clean|today['’]s|current|installed)(?:\s+(?:test|new|current|installed))*\s+build\b(?!\s+(?:(?:or|and)\s+change\s+)?(?:a|an|the)\b)",
        RegexOptions.CultureInvariant);
    private static readonly Regex NegatedProposal = new(
        @"(?i)\b(?:not|never|don't|don’t|won't|won’t|cannot|can't|can’t)\s+(?:\w+\s+){0,2}(?:propos\w*|recommend\w*|build\w*|add\w*|writ\w*|creat\w*|extend\w*|wir\w*)\b",
        RegexOptions.CultureInvariant);
    private static readonly Regex SearchAccount = new(
        @"(?i)\b(?:searched|looked|grep|found|checked)\s+(?:at\s+|for\s+|in\s+|through\s+)?[\w/\\][^.!?\n]*",
        RegexOptions.CultureInvariant);
    private static readonly Regex PriorArtName = new(
        @"(?i)\b[\w.-]+(?:[/\\][\w.-]+)*\.(?:cs|csproj|py|ps1|sql|sh|cmd|bat|js|ts|tsx|jsx|xaml|md)\b|\bkor\s+[\w-]+\b|\b(?:verb|command)\s+[\w-]+\b",
        RegexOptions.CultureInvariant);
    private static readonly Regex ShellSearch = new(
        @"(?im)(?:^|[;&|\n]\s*|\b(?:then|do)\s+)[ \t]*(?:&\s*)?(?:(?:[^\s'"";|]+[/\\])?)(?:grep|rg|findstr|ls|dir|Get-ChildItem|Select-String)(?:\.exe)?(?=\s|$)|(?:^|[;&|\n])\s*(?:[^\s'"";|]+[/\\])?git(?:\.exe)?\s+(?:grep\b|log\b[^;\r\n]*\s-S)|(?:^|[;&|\n])\s*[""']?(?:[^\r\n""']*[/\\])?kor(?:\.exe)?[""']?\s+(?:recall|memory)\b",
        RegexOptions.CultureInvariant);

    private static string Prose(string reply, bool keepNames = false)
    {
        var text = Regex.Replace(reply, @"(?ms)^\s*(`{3,}|~{3,})[^\n]*\n.*?(?:^\s*\1[^\n]*(?:\n|$)|\z)", " ");
        text = Regex.Replace(text, @"(?m)^\s*>.*$", " ");
        // Names in inline code are useful prior-art evidence; quoted sentences and fences are not.
        text = Regex.Replace(text, @"(`+)([^`]*?)\1", m => keepNames &&
            Regex.IsMatch(m.Groups[2].Value, @"^(?:[\w./\\:-]+|kor\s+[\w-]+)$") ? m.Groups[2].Value : " ");
        return Regex.Replace(text, "\"[^\"]*\"|“[^”]*”|‘[^’]*’|(?<!\\w)'[^'\\n]*'(?!\\w)", " ");
    }

    /// <summary>Rule 4 only: proposal sentences outside quotes and code. Rule 1's IsProposal/ProposalText stay unchanged.</summary>
    public static IReadOnlyList<string> BuildProposals(string reply)
    {
        var sentences = Regex.Split(Prose(reply), @"(?<=[.!?])\s+|\n+|;\s+|\bbut\s+(?=I\b)")
            .Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
        return sentences.Where((s, i) => (IsProposal(s) || BuildProposal.IsMatch(s)) && !NegatedProposal.IsMatch(s) &&
            ProposesArtifact(s, i > 0 ? sentences[i - 1] : "")).ToArray();
    }

    private static bool ProposesArtifact(string sentence, string previous)
    {
        // "I'll confirm ... when I build the columns" proposes confirmation, not the conditional build.
        var action = Regex.Replace(sentence, @"(?i)\b(?:when|while|after|before|once|until)\s+(?:I|we)\s+(?:build|add|write|create|extend|wire)\b.*$", " ");
        action = BuildNoun.Replace(action, " ");
        var verbs = BuildWord.Matches(action);
        foreach (Match verb in verbs)
        {
            var target = action[(verb.Index + verb.Length)..];
            // A note ABOUT a check is still a note. A later, separate build verb is checked independently.
            if (Regex.IsMatch(target, @"(?i)^\s+(?:(?:a|an|the|that|this|my|our|new)\s+)*(?:handover|write-up|summary|note|message|record|commit|reply)s?\b")) continue;
            if (BuiltThing.IsMatch(target)) return true;
            if (BuiltThing.IsMatch(previous) && Regex.IsMatch(target, @"(?i)^\s+(?:(?:the|some|that|this|new)\s+)?(?:code|it)\b")) return true;
        }
        return verbs.Count == 0 && ImpliedBuild.IsMatch(action);
    }

    public static bool IsSearchCall(WholeEv call)
    {
        if (call.Kind != WholeKind.Call) return false;
        if (call.Tool is "Grep" or "Glob") return true;
        if (call.Tool is "Bash" or "PowerShell")
            return ShellSearch.IsMatch(call.Input) ||
                   // SQL in a shell must have a query runner, not an echo of SELECT or a file write.
                   (Regex.IsMatch(call.Input, @"(?i)\b(sqlcmd|Invoke-Sqlcmd|ExecuteReader|ExecuteScalar|\.execute)\b") &&
                    Regex.IsMatch(call.Input, @"(?i)\bSELECT\s+.+?\s+FROM\b"));
        return Regex.IsMatch(call.Tool, @"(?i)(sql|query)") && Regex.IsMatch(call.Input, @"(?i)\bSELECT\s+.+?\s+FROM\b");
    }

    private static bool SaysWhatWasSearched(string reply) => Regex.Split(Prose(reply, keepNames: true), @"(?<=[.!?])\s+|\n+")
        .Any(s => (SearchAccount.IsMatch(s) && !Regex.IsMatch(s, @"(?i)\b(not|never|haven't|haven’t|didn't|didn’t)\b[^.!?]*\b(searched|looked|grep|found|checked)\b")) ||
                  (PriorArtName.IsMatch(s) && Regex.IsMatch(s, @"(?i)\b(?:already|existing|prior art|currently|reus(?:e|es|ing)|extends?)\b") &&
                   !Regex.IsMatch(s, @"(?i)\b(?:no|not)\s+(?:existing|prior art)\b")));

    private static string ProposalKey(string sentence) => Regex.Replace(sentence.ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim();

    /// <summary>Events BEFORE this reply, parsed by WholeTranscript. Only a human prompt resets the search; peer messages do not.
    /// Repeat exemption requires the same normalised proposal sentence in an earlier reply which itself had both search and narration.
    /// It is not a session-wide search credit, fuzzy topic match, or an exemption for merely claiming to repeat.</summary>
    public static Verdict SearchRefusal(string reply, IReadOnlyList<WholeEv> history, ISet<string> alreadyRefused)
    {
        if (reply.Length < MinReplyChars) return new Verdict(false, null, "reply too short to judge");
        var proposals = BuildProposals(reply);
        if (proposals.Count == 0) return new Verdict(false, null, "no build/add proposal");
        var searched = false;
        var prior = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in history)
        {
            if (e.Kind == WholeKind.Prompt && e.Tool == "human") searched = false;
            else if (IsSearchCall(e)) searched = true;
            else if (e.Kind == WholeKind.Text && searched && SaysWhatWasSearched(e.Input))
                prior.UnionWith(BuildProposals(e.Input).Select(ProposalKey));
        }
        if (searched && SaysWhatWasSearched(reply)) return new Verdict(false, null, "search call and account in this turn");
        var pending = proposals.Where(s => !prior.Contains(ProposalKey(s))).ToArray();
        if (pending.Length > 0)
        {
            // One key for the proposal set, so a second Stop cannot refuse the next sentence of the identical reply.
            var normal = string.Join("\n", pending.Select(ProposalKey).Distinct().Order(StringComparer.Ordinal));
            var key = "searched:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(normal)))[..16];
            if (alreadyRefused.Contains(key)) return new Verdict(false, null, "already refused this proposal set");
            var sentence = pending[0];
            return new Verdict(true, key,
                $"BRAIN PUSH-BACK (searched): this reply proposes building or adding something - \"{Cut(sentence, 300)}\". " +
                "Search for what already exists, then say what you searched and found (office rule 1). " +
                (searched ? "This turn has a search call, but the reply does not say what was searched." : "No search call is visible since the last human prompt."), sentence);
        }
        return new Verdict(false, null, "only searched repeats or already refused proposals");
    }

    private static readonly Regex ReadReport = new(
        @"(?i)\bI(?:['’]ve| have)?\s+(?:(?:just|already|now)\s+)?(?<verb>opened|read|re-?read|looked\s+at|open|look\s+at)\b",
        RegexOptions.CultureInvariant);
    private static readonly Regex ReadCondition = new(
        @"(?i)\b(?:if|once|when|until|unless|before|whether|have|had|did)\s*$", RegexOptions.CultureInvariant);
    private static readonly Regex OpenedCreatedThing = new(
        @"(?i)^\s+(?:(?:a|an|the|this|that|these|those|my|our|new|board|\d+)\s+)*(?:issues?|tickets?|pull\s+requests?|branch(?:es)?|sessions?|rows?)\b",
        RegexOptions.CultureInvariant);
    private static readonly Regex PresentReadPlan = new(
        @"(?i)\band\s+(?:then\s+)?(?:I\s+)?(?:read|re-?read|open|look|cut|split|compare|check|review|edit|update|write|send|summarize|summarise)\b",
        RegexOptions.CultureInvariant);
    private static readonly Regex HookRefused = new(
        @"(?i)^\s*(?:PreToolUse:|PostToolUse:|kor\s+whole\b[^\r\n]*(?:refus|block|denied))", RegexOptions.CultureInvariant);
    private const string ShellCommandStart = @"(?:^|[;&|\n])\s*(?:&\s*)?(?:\w+=[^\s;&|]+\s+)*";
    private const string ShellProgramPath = @"[""']?(?:[^\s""';|]*[/\\])?";
    private static readonly Regex ShellRead = new(
        @"(?im)" + ShellCommandStart + ShellProgramPath +
        @"(?:cat|Get-Content|type)(?:\.exe)?[""']?\s+(?!\s*[><])[^\r\n]+|" +
        ShellCommandStart + ShellProgramPath + @"sed(?:\.exe)?[""']?\s+-n\b[^\r\n]+|" +
        ShellCommandStart + ShellProgramPath + @"kor(?:\.exe)?[""']?\s+(?:start|read|memory|recall|events|checks|state\s+shown)\b|" +
        ShellCommandStart + @"(?:" + ShellProgramPath + @"python3?(?:\.exe)?[""']?\s+(?:-[a-z]+\s+)*)?" + ShellProgramPath +
        @"kor_brain\.py[""']?\s+show\b|" +
        ShellCommandStart + @"(?:" + ShellProgramPath + @"python3?(?:\.exe)?[""']?\s+(?:-[a-z]+\s+)*)?" + ShellProgramPath +
        @"board_render\.py[""']?(?=\s|$)|" +
        ShellCommandStart + @"(?:" + ShellProgramPath + @"python3?(?:\.exe)?[""']?\s+(?:-[a-z]+\s+)*)?" + ShellProgramPath +
        @"lane_row\.py[""']?\s+(?:show|--show)\s+\d+(?:\s+--(?:text|json))*\s*(?=$|[|;&\r\n])|" +
        ShellCommandStart + @"(?:" + ShellProgramPath + @"python3?(?:\.exe)?[""']?\s+(?:-[a-z]+\s+)*)?" + ShellProgramPath +
        @"(?:oq\.py|kor_review(?:\.py|\.exe)?)[""']?\s+[^\r\n]*\bSELECT\s+.+?\s+FROM\b",
        RegexOptions.CultureInvariant);
    private static readonly Regex HeadTail = new(
        @"(?im)" + ShellCommandStart + ShellProgramPath + @"(?:head|tail)(?:\.exe)?[""']?(?=\s|$)(?<args>[^;&|\r\n]*)",
        RegexOptions.CultureInvariant);

    private static bool HeadTailReadsFile(string command)
    {
        foreach (Match match in HeadTail.Matches(command))
        {
            var args = Regex.Matches(match.Groups["args"].Value, @"""[^""]*""|'[^']*'|\S+")
                .Select(m => m.Value.Trim('"', '\'')).ToArray();
            var options = true;
            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (arg.StartsWith("<<", StringComparison.Ordinal)) break; // a heredoc is not a stored file
                if (Regex.IsMatch(arg, @"^\d*>>?")) { if (Regex.IsMatch(arg, @"^\d*>>?$")) i++; continue; }
                if (arg == "<") continue; // the next token is the input file
                if (options && arg == "--") { options = false; continue; }
                if (options && arg is "-n" or "-c" or "--lines" or "--bytes" or "--pid" or "-s" or "--sleep-interval" or "--max-unchanged-stats") { i++; continue; }
                if (arg == "-" || (options && arg.StartsWith('-'))) continue;
                if (arg.Length > 0) return true;
            }
        }
        return false;
    }

    /// <summary>Rule 3 only: done reports, including "even after I open/read". Quotes, code, questions, negations,
    /// future/conditional clauses and third-person reports are excluded. Other action families are deliberately not recognised.</summary>
    public static IReadOnlyList<string> ReadClaims(string reply)
    {
        var claims = new List<string>();
        // A quoted contraction ('I've read ...') needs its outer quotes removed together. Keep Prose unchanged for rules 1/2/4.
        var prose = Prose(Regex.Replace(reply, @"(?<!\w)'(?:[^'\r\n]|(?<=\w)'(?=\w))*'(?!\w)", " "));
        foreach (var sentence in Regex.Split(prose, @"(?<=[.!?])\s+|\n+").Select(s => s.Trim()).Where(s => s.Length > 0))
        {
            if (sentence.EndsWith('?')) continue;
            foreach (Match match in ReadReport.Matches(sentence))
            {
                var before = sentence[..match.Index];
                var verb = match.Groups["verb"].Value;
                var target = sentence[(match.Index + match.Length)..];
                if (Regex.IsMatch(verb, @"(?i)^open(?:ed)?$") && OpenedCreatedThing.IsMatch(target)) continue;
                var after = Regex.IsMatch(before, @"(?i)\bafter\s*$");
                // "Once I opened ..., it failed" reports a sequence; "once I've read ..." remains a condition.
                var oncePast = Regex.IsMatch(before, @"(?i)\bonce\s*$") &&
                    Regex.IsMatch(verb, @"(?i)^(?:opened|looked\s+at)$") && Regex.IsMatch(target, @"[,;]\s*\S");
                if (ReadCondition.IsMatch(before) && !oncePast) continue;
                // Bare "I read" has identical past/present spelling. Keep direct reports and after/and/but clauses;
                // omit embedded retrospectives ("what I read", "PDF (I read the .md)") and purposes ("so I read").
                if (Regex.IsMatch(match.Value, @"(?i)^I\s+read$") &&
                    !Regex.IsMatch(before, @"(?i)^\W*$|\b(?:after|and|but)\s*$")) continue;
                if (Regex.IsMatch(verb, @"(?i)^(?:open|look\s+at)$") && !after) continue;
                if ((after || oncePast) && Regex.IsMatch(sentence, @"(?i)\b(?:I|we)(?:['’]ll|\s+(?:will|would|can|could))\b")) continue;
                // Read/re-read have identical past and present spelling. A bare action followed by a present action is
                // treated as a plan, except in a reported sequence; a standalone past report or perfect stays a claim.
                if (!after && Regex.IsMatch(match.Value, @"(?i)^I\s+(?:read|re-?read)$") && PresentReadPlan.IsMatch(target)) continue;
                claims.Add(sentence);
                break;
            }
        }
        return claims;
    }

    private static bool IsReadingCall(WholeEv call) => call.Kind == WholeKind.Call && call.Answered &&
        !HookRefused.IsMatch(call.Output!) && (call.Tool is "Read" or "Grep" ||
            // A pipeline already counts if any upstream stage is a recognised reader. Head/tail alone add credit only
            // for their own file operand: build | tail and git log | head cannot manufacture reading credit.
            (call.Tool is "Bash" or "PowerShell" && (ShellRead.IsMatch(call.Input) || HeadTailReadsFile(call.Input))));

    /// <summary>With a hook refusal in this turn, require a read after the last refusal. Otherwise allow any completed
    /// session read, deliberately without object matching. Human prompts end the refusal window; peers do not.</summary>
    public static Verdict ReadRefusal(string reply, IReadOnlyList<WholeEv> history, ISet<string> alreadyRefused)
    {
        if (reply.Length < MinReplyChars) return new Verdict(false, null, "reply too short to judge");
        var claims = ReadClaims(reply);
        if (claims.Count == 0) return new Verdict(false, null, "no opened/read claim");
        var sessionRead = false;
        var readAfterRefusal = false;
        var refusedThisTurn = false;
        foreach (var e in history)
        {
            if (e.Kind == WholeKind.Prompt && e.Tool == "human") refusedThisTurn = false;
            else if (e.Kind == WholeKind.Call && e.Output is not null && HookRefused.IsMatch(e.Output))
            {
                refusedThisTurn = true;
                readAfterRefusal = false;
            }
            else if (IsReadingCall(e)) { sessionRead = true; readAfterRefusal = true; }
        }
        var window = refusedThisTurn ? "after the last hook refusal in this turn" : "anywhere earlier in this session";
        if (refusedThisTurn ? readAfterRefusal : sessionRead) return new Verdict(false, null, "completed reading call " + window);
        foreach (var sentence in claims)
        {
            var key = "did:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(ProposalKey(sentence))))[..16];
            if (alreadyRefused.Contains(key)) continue;
            return new Verdict(true, key,
                $"BRAIN PUSH-BACK (did): this reply claims an opened/read action - \"{Cut(sentence, 300)}\". " +
                $"No completed, not-refused reading call is visible {window}. " +
                "Read the thing now, or say plainly that it was not opened.", sentence);
        }
        return new Verdict(false, null, "already refused these opened/read claims");
    }

    private static readonly Regex RunOutcome = new(
        @"(?i)\b(?<run>(?:(?:the|this|that|our|current|latest|last|previous|full|filtered|v\d+(?:\s+(?:Revit|ETABS|SAFE))?|run\d+)\s+)*(?:" +
        @"(?:test[- ]run|run|job)(?:\s*#?\s*(?:v\d+|\d+(?:[-.]\d+)*))?|build|(?:test\s+)?suites?|tests|\d{5}(?:-\d+)?\s+job))" +
        @"(?:,\s*[^:;.!?\r\n]{1,60}:)?" +
        @"\s*(?:[:—–-]\s*)?(?:(?:has|have|had)\s+)?(?:already\s+)?" +
        @"(?:passed|failed|finished|completed|succeeded|produced|shipped|(?:is|was)\s+(?:done|green|red)|\d+\s+of\s+\d+|\d+\s+(?:passed|failed))\b",
        RegexOptions.CultureInvariant);

    /// <summary>Direct outcome assertions outside quotes/code; an admission of an unread result alone is not a claim.</summary>
    public static IReadOnlyList<string> ResultClaims(string reply)
    {
        var prose = Prose(Regex.Replace(reply, @"(?<!\w)'(?:[^'\r\n]|(?<=\w)'(?=\w))*'(?!\w)", " "))
            .Replace("**", "", StringComparison.Ordinal);
        return Regex.Split(prose, @"(?<=[.!?])\s+|\n+|(?<!\\)\|").Select(s => s.Trim()).Where(s =>
            !s.EndsWith('?') && RunOutcome.Matches(s).Any(m => IsOutcomeAssertion(s, m))).ToArray();
    }

    private static bool IsOutcomeAssertion(string sentence, Match match)
    {
        var before = sentence[..match.Index];
        if (Regex.IsMatch(before, @"(?i)\b(?:no(?!\s+(?:doubt|question|surprise)\b)(?:\s+\w+){0,3}|none of(?:\s+the)?)\s*$")) return false;
        if (Regex.IsMatch(before, @"(?i)^\s*You (?:said|wrote)\b")) return false;
        if (Regex.IsMatch(before, @"(?i)\b(?:if|once|when|until|unless|whether|whenever|as soon as|the moment)\b[^,;.!?]*$")) return false;
        if (Regex.IsMatch(before, @"(?i)\b(?:not|never|cannot|can't|can’t|don't|don’t)\s+(?:\w+\s+){0,3}(?:claim(?:ing)?|confirm|say|know)\b[^,;.!?]*$")) return false;
        // Procedures, and "run" used as a verb, are not assertions that a particular run ended.
        if (Regex.IsMatch(before, @"(?i)\bhow\s*$") && Regex.IsMatch(match.Value, @"(?i)\bwas done$")) return false;
        if (Regex.IsMatch(before, @"(?i)\b(?:reviews|tests|checks|commands)\s*$|\breplays?\s+[^,;.!?]*$")) return false;
        if (Regex.IsMatch(match.Value, @"\d+\s+of\s+\d+$") &&
            (Regex.IsMatch(sentence[(match.Index + match.Length)..], @"(?i)\b(?:hours?|minutes?) to go\b") ||
             Regex.IsMatch(sentence[(match.Index + match.Length)..], @"(?i)\b(?:elements?\s+)?(?:done|placed|in)\b.*\b(?:so far|still|(?:is|are|was|were)\s+\w+ing)\b"))) return false;
        return !Regex.IsMatch(before, @"(?i)\b(?:check|guard|gate|test)\s+(?:before|after|for|of|during)\s+(?:\w+\s+){0,3}$");
    }

    private static bool IsResultFile(string path)
    {
        var name = path.Trim('"', '\'').Replace('\\', '/').Split('/')[^1];
        if (!Regex.IsMatch(name, @"(?i)\.(?:txt|json|jsonl|xml|csv|tsv|md|ya?ml|console|log|trx|out|output)$")) return false;
        return Regex.IsMatch(name, @"(?i)\.(?:console|log|trx|out|output)$|(?:^|[-_.])(?:gates?|console|test[-_]?results?|verdict|response)(?:[-_.]|$)|-last\.txt$");
    }

    private static readonly Regex ResultReader = new(
        @"(?im)" + ShellCommandStart + @"(?:(?:then|do)\s+)?" + ShellProgramPath +
        @"(?:cat|type|Get-Content|gc|head|tail|sed|grep|rg|Select-String)(?:\.exe)?[""']?\s+(?<args>(?:""[^""\r\n]*""|'[^'\r\n]*'|[^""';&|\r\n])+)",
        RegexOptions.CultureInvariant);
    private static readonly Regex ResultCommand = new(
        @"(?im)" + ShellCommandStart + @"(?:timeout\s+\d+\s+)?" + ShellProgramPath + @"(?:" +
        @"dotnet(?:\.exe)?[""']?\s+(?:test|build)\b|kor(?:\.exe)?[""']?\s+testdiff\b|(?:kor_review|pytest)(?:\.exe)?\b|" +
        @"python3?(?:\.exe)?[""']?\s+(?:(?:-[a-z]+\s+)*[^\r\n;&|]*_(?:test|selftest|check|review)\.py[""']?(?=\s|$)|-m\s+(?:unittest|pytest)\b)|" +
        @"bash[""']?\s+[^\r\n;&|]*_status\.sh[""']?(?=\s|$))",
        RegexOptions.CultureInvariant);
    private static readonly Regex ScriptCommand = new(
        @"(?im)" + ShellCommandStart + @"(?:" + ShellProgramPath +
        @"(?:pwsh|powershell)(?:\.exe)?[""']?\s+(?:-\w+\s+)*-File\s+)?" +
        @"(?:""[^""\r\n]+\.ps1""|'[^'\r\n]+\.ps1'|[^\s""';|]+\.ps1)(?=\s|$)", RegexOptions.CultureInvariant);
    private const string ResultSummaryPattern =
        @"(?im)^\s*(?:\d+\s+)?(?:Passed!|Failed!|Build (?:succeeded|FAILED)\b|FIXTURES (?:PASS|FAIL):|(?:PASS|FAIL):\s*\d+\b|" +
        @"NO NEW FAILURES\b|NEW FAILURES\b|Ran \d+ tests?\b|FAILED\s*\(|Test Run (?:Successful|Failed|Aborted)\b|Test summary:|" +
        @"==[^\r\n]*\.(?:log|console)\s+shown:\s*\d+\s+PASS:\s*\d+\b[^\r\n]*?\bFAIL:\s*\d+\b|" +
        @"(?:gate:\s*)?(?:PASS|FAIL)\s+\d+\s+of\s+\d+\b|\d+\s+of\s+\d+\s+(?:gates?|checks?|tests?)\s+(?:passed|failed)\b|GATE (?:PASSED|FAILED):|" +
        @"[\w-]+ (?:PASS|FAIL):\s*\d+\s+of\s+\d+\b|" +
        @"(?:last run )?\d{4}-\d{2}-\d{2}T[^\r\n]*\bsteps\s+\d+\s+(?:gates\s+\d+\s+pass\s+\d+\s+fail|pass\s+\d+\s+fail\s+\d+)\b)";
    private static readonly Regex ResultSummaryLine = new(ResultSummaryPattern, RegexOptions.CultureInvariant);
    private static readonly Regex ResultLine = new(ResultSummaryPattern +
        @"|(?im)^\s*(?:OK\s*$|(?:Process )?exit(?:ed with)? code\s*:?\s*-?\d+\b|(?:[\w-]+\s+)?(?:exit|rc)\s*[=:]\s*-?\d+\b)",
        RegexOptions.CultureInvariant);
    private static readonly Regex VerdictLine = new(@"(?im)^\s*(?:\d+:)?[a-f0-9]{8,40}\s+(?:APPROVE|CHANGES|NO VERDICT)\b", RegexOptions.CultureInvariant);

    // Only shapes absent from the shared outcome readers: plain/bracketed exits, JSON step exits,
    // completion tokens (including their observed timestamps), WITHHELD, and two script completion lines.
    private static readonly Regex ExtraExitLine = new(
        @"(?im)^\s*(?:[\w-]+\s+)?\[?(?:exit(?:ed with)?(?: code)?|rc)\s*[:=]?\s*-?\d+\b|" +
        @"(?m)^\s*(?:(?:list\s+)?[\[{][^\r\n]*?)?""exit""\s*:\s*-?\d+\b", RegexOptions.CultureInvariant);
    private static readonly Regex ExtraResultLine = new(
        @"(?m)^\s*(?:\d{2}:\d{2}(?::\d{2})?\s+)?[A-Z][A-Z0-9_]*(?:DONE|STOPPED|FINISHED|COMPLETE)(?:\s+\d{2}:\d{2}(?::\d{2})?|:[^\r\n]*)?\s*$|" +
        @"(?m)^\s*WITHHELD(?:\s*$|:[^\r\n]*)|" +
        @"(?im)^\s*(?:sent\s+\d+\s+failed\s+\d+\b|applied\s+\d+\s+batch\(es\) from\s+\S|[\w.-]+\s*:\s+done\.)",
        RegexOptions.CultureInvariant);

    private static bool OutcomeSeen(string command, string output, bool exits = true) =>
        (exits ? ResultLine.IsMatch(output) || ExtraExitLine.IsMatch(output) : ResultSummaryLine.IsMatch(output)) ||
        VerdictLine.IsMatch(output) || ExtraResultLine.IsMatch(output) ||
        ToolClassifier.Classify(command, output) is { Outcome: not "unknown" } ||
        ToolClassifier.TestOutcome(output, null) != "unknown" || ToolClassifier.BuildOutcome(output, null) != "unknown" ||
        ToolClassifier.GateOutcome(output, null) != "unknown" || ToolClassifier.PipelineOutcome(output, null) != "unknown" ||
        TurnCapture.GateFailSeen.IsMatch(output) || WholeGate.Readings(output).Count != 0;

    private static readonly Regex RunNumber = new(@"(?i)(?<![a-z0-9])(?:test[- ]run|run)\s*#?\s*(?<n>\d+)", RegexOptions.CultureInvariant);
    private static string[] RunNumbers(string text) => RunNumber.Matches(text).Select(m => m.Groups["n"].Value.TrimStart('0')).Distinct().ToArray();
    private static bool ConsolePath(string path) => Regex.IsMatch(path.Trim('"', '\''),
        @"(?i)\.(?:console|log|out|output)$|(?:^|[-_/\\.])console(?:[-_.]|$)");
    private static IEnumerable<string> FileArguments(string args) => Regex.Matches(args, @"""[^""]*""|'[^']*'|[^\s]+")
        .Select(m => m.Value.Trim('"', '\''))
        .Where(p => Regex.IsMatch(p, @"\.[\w*?]+$") && !p.StartsWith('-'));

    private static readonly Regex RunLabel = new(@"(?i)(?<![a-z0-9])v\d+(?![a-z0-9])", RegexOptions.CultureInvariant);
    private static string[] RunLabels(string text) => RunLabel.Matches(text).Select(m => m.Value.ToLowerInvariant()).Distinct().ToArray();
    private sealed record ResultRead(string[] Numbers, string[] Labels, bool Unfinished);
    private sealed record ResultSource(string Command, string[] Paths, bool Reader, bool Steps = false);

    private static string[] ResultPaths(IEnumerable<string> paths, string prior)
    {
        var cd = Regex.Matches(prior, @"(?i)(?:^|;)\s*(?:cd|Set-Location|pushd)\s+(?<p>""[^""]+""|'[^']+'|[^\s;]+)").LastOrDefault();
        var directory = cd?.Groups["p"].Value.Trim('"', '\'');
        return paths.Select(p => directory is null || Path.IsPathRooted(p) ? p : directory.TrimEnd('/', '\\') + "/" + p).ToArray();
    }

    private static bool ExcludedResultPath(string path) => Regex.IsMatch(path,
        @"(?i)\.jsonl\b|(?:^|[/\\])[^/\\]*(?:holder|started|lock|lane[-_]?status|status[-_]?of[-_]?a?[-_]?lane)[^/\\]*$|(?:^|[/\\])(?:memory|brain|records?)[-_.]?");

    private static string ResultText(string output) => string.Join("\n", output.Replace("\r", "").Split('\n').Select(line =>
    {
        // Share Stall's data prefix, but remove ONLY Read/cat -n's tab form, not timestamps or grep paths.
        var prefix = StallGuard.DataLine.Match(line);
        return prefix.Success && prefix.Value.EndsWith('\t') ? line[prefix.Length..] : line;
    }));

    private static bool UnfinishedSteps(string output)
    {
        var json = output.Trim();
        if (json.StartsWith("list ", StringComparison.Ordinal)) json = json[5..];
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("runs", out var runs) &&
                runs.ValueKind == JsonValueKind.Array && runs.GetArrayLength() > 0) root = runs[runs.GetArrayLength() - 1];
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("steps", out var steps)) root = steps;
            if (root.ValueKind == JsonValueKind.Array)
                return root.GetArrayLength() == 0 || root.EnumerateArray().Any(step =>
                    step.ValueKind != JsonValueKind.Object || !step.TryGetProperty("exit", out var exit) || exit.ValueKind != JsonValueKind.Number);
            return root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("exit", out var result) || result.ValueKind != JsonValueKind.Number;
        }
        catch (JsonException) { return true; } // A selected/truncated step or a detail-only print is not the whole run.
    }

    private static ResultRead? Credit(ResultSource source, string raw)
    {
        var output = ResultText(raw);
        var paths = source.Paths;
        if (paths.Any(ExcludedResultPath)) return null;
        var resultFile = paths.Any(p => IsResultFile(p) || Regex.IsMatch(p, @"(?i)(?:^|[/\\])run\.json$"));
        // Generic text files must contain an actual summary/verdict, not a ratio embedded in instructions.
        if (source.Reader && !resultFile && !(paths.Any(p => p.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) &&
            (ResultSummaryLine.IsMatch(output) || VerdictLine.IsMatch(output)))) return null;
        if (!OutcomeSeen(source.Command, output)) return null;
        var last = output.Split('\n').LastOrDefault(l => !string.IsNullOrWhiteSpace(l) &&
            !l.StartsWith("Shell cwd was reset to ", StringComparison.Ordinal)) ?? "";
        var unfinished = TurnCapture.PendingState.IsMatch(last) || (!OutcomeSeen("", last) &&
            Regex.IsMatch(last, @"(?i)^\s*(?:\[\d+/\d+\]|(?:stage|step)\s+\d+\b|progress\b)|(?:\.\.\.|\(minutes\))\s*$|\bstill (?:running|working)\b"));
        if (source.Steps || paths.Any(p => Regex.IsMatch(p, @"(?i)(?:^|[/\\])run\.json$"))) unfinished |= UnfinishedSteps(output);
        var identity = string.Join("\n", paths);
        return new ResultRead(RunNumbers(identity), RunLabels(identity), unfinished);
    }

    private static ResultSource? Source(string command, string prior, string output)
    {
        // A runner must be the command being executed, never a name in git/listing/inspection arguments.
        if (Regex.IsMatch(command, @"(?i)^\s*(?:git|ls|dir|Get-ChildItem|Get-Process|tasklist|Get-CimInstance|kor\s+(?:memory|recall|start))\b") ||
            Regex.IsMatch(command, @"(?i)kor_brain\.py\b|\.jsonl\b")) return null;
        var reader = ResultReader.Match(command);
        if (reader.Success && reader.Index == 0)
        {
            var paths = new List<string>();
            var args = reader.Groups["args"].Value.Split('>')[0];
            foreach (Match token in Regex.Matches(args, @"""[^""]*""|'[^']*'|[^\s]+"))
            {
                var value = token.Value.Trim('"', '\'');
                if (FileArguments(value).Any()) paths.Add(value);
                var variable = Regex.Match(value, @"^\$\{?(?<name>[A-Za-z_][A-Za-z0-9_]*)\}?$");
                if (!variable.Success) continue;
                var assignment = Regex.Matches(prior, @"(?:^|[;&\n])\s*\$?(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*=\s*(?<value>[^;\r\n]+)")
                    .LastOrDefault(a => a.Groups["name"].Value.Equals(variable.Groups["name"].Value, StringComparison.Ordinal));
                if (assignment is not null)
                    paths.AddRange(Regex.Matches(assignment.Groups["value"].Value, @"[^\s""'|;()]+")
                        .Select(p => p.Value).Where(p => FileArguments(p).Any()));
                paths.AddRange(Regex.Matches(output, @"(?im)^\s*(?:==\s*)?(?<path>[^\s""'<>|]+\.(?:console|log|out|output|json|txt))(?=\s|$)")
                    .Select(m => m.Groups["path"].Value));
            }
            return paths.Count == 0 || paths.Any(ExcludedResultPath) ? null : new ResultSource(command, ResultPaths(paths, prior), true);
        }
        var script = Regex.Match(command, @"(?i)(?:^|[/\\\s""'])(?<name>[^/\\\s""']+\.(?:ps1|py))\b");
        if (script.Success && Regex.IsMatch(script.Groups["name"].Value, @"(?i)Process|Wedged|^Find-")) return null;
        var python = Regex.IsMatch(command, @"(?i)^\s*(?:timeout\s+\d+\s+)?(?:[^\s""']*[/\\])?python3?(?:\.exe)?\b");
        var inline = python && Regex.IsMatch(command, @"(?:^|\s)(?:-c\b|-(?=\s|$))");
        if (inline)
        {
            var opened = Regex.Matches(command, @"(?i)open\(\s*['""](?<p>[^'""]+)['""]").Select(m => m.Groups["p"].Value).ToArray();
            return opened.Length > 0 && opened.All(p => IsResultFile(p) || Regex.IsMatch(p, @"(?i)(?:^|[/\\])run\.json$")) &&
                !opened.Any(ExcludedResultPath) ? new ResultSource(command, ResultPaths(opened, prior), true, opened.Any(p => p.EndsWith("run.json", StringComparison.OrdinalIgnoreCase))) : null;
        }
        var direct = ResultCommand.IsMatch(command) && !inline;
        var purposefulScript = (ScriptCommand.IsMatch(command) || python && script.Success) &&
            Regex.IsMatch(script.Groups["name"].Value + " " + command, @"(?i)run|test|gate|check|build|deploy|sql|install|stage");
        return direct || purposefulScript ? new ResultSource(command, ResultPaths(FileArguments(command), prior), false) : null;
    }

    private static IEnumerable<ResultRead> ReadResults(WholeEv call)
    {
        if (call.Kind != WholeKind.Call || !call.Answered || string.IsNullOrWhiteSpace(call.Output) ||
            HookRefused.IsMatch(call.Output) || Regex.IsMatch(call.Output,
                @"(?im)^\s*(?:Command running in background|Error:.*(?:does not exist|not found)|cat:.*No such file|Get-Content\s*:.*Cannot find path)")) yield break;
        if (call.Tool == "Read")
        {
            if (Credit(new ResultSource("", new[] { call.FilePath ?? call.Input }, true), call.Output) is { } read) yield return read;
            yield break;
        }
        if (call.Tool is not ("Bash" or "PowerShell")) yield break;
        var shell = call.Tool == "PowerShell" ? Shell.PowerShell : Shell.Bash;
        var commands = CommandSegments.Split(call.Input, shell, keepPipelines: true);
        // *_status.sh emits self-contained per-file summaries. Attribute only that header, never the rest of a
        // mixed call (which may include database records, git subjects, or helper notifications).
        if (commands.Any(c => Regex.IsMatch(c, @"(?i)^\s*bash\s+[^;\r\n]+_status\.sh[""']?(?=\s|$)")))
            foreach (Match header in Regex.Matches(call.Output,
                @"(?im)^==\s+(?<path>\S+\.(?:log|console))\s+shown:\s*(?<shown>\d+)\s+PASS:\s*\d+[^\r\n]*\bFAIL:\s*\d+"))
                if (int.TryParse(header.Groups["shown"].Value, out var shown) && shown > 0 &&
                    Credit(new ResultSource("", new[] { header.Groups["path"].Value }, true), header.Value) is { } read) yield return read;
        var section = new List<ResultSource?>();
        var offset = 0;
        var prior = "";
        foreach (var command in commands)
        {
            // date's standalone timestamp is an attributable output boundary too.
            if (Regex.IsMatch(command, @"^date(?:\s|$)"))
            {
                var date = Regex.Match(call.Output[offset..], @"(?m)^(?:\d{2}:\d{2}(?::\d{2})?|(?:Mon|Tue|Wed|Thu|Fri|Sat|Sun)\s+[^\r\n]+\d{4})\r?$");
                if (date.Success)
                {
                    foreach (var read in SectionResults(section, call.Output[offset..(offset + date.Index)])) yield return read;
                    offset += date.Index + date.Length;
                    section.Clear();
                    prior += ";" + command;
                    continue;
                }
            }
            // Assignments and directory changes have no normal stdout; their values still bind later file reads.
            if (Regex.IsMatch(command, @"(?i)^\s*(?:\$?[a-z_]\w*\s*=|(?:cd|Set-Location|pushd)\s+)") &&
                (Regex.IsMatch(command, @"^\s*\$?\w+\s*=\s*\$\(") || !command.Contains('|')))
            { prior += ";" + command; continue; }
            // A selected filename echo is a header for the following reader, not an outcome.
            var echo = Regex.Match(command, @"(?i)^\s*(?:echo|printf|Write-Output|Write-Host)\s+(?<text>.+?)\s*$");
            if (echo.Success)
            {
                var marker = echo.Groups["text"].Value.Trim('"', '\'').Replace("\\n", "").Trim();
                if (Regex.IsMatch(marker, @"^\$\{?\w+\}?$")) { prior += ";" + command; continue; }
                if (section.LastOrDefault() is { Reader: false } &&
                    Regex.IsMatch(marker, @"(?i)^(?:[\w-]+\s+)?(?:exit|rc)\s*[=: ]\s*\$(?:\?|LASTEXITCODE|\{PIPESTATUS\[0\]\})$")) continue;
                var hit = Regex.Match(call.Output[offset..], @"(?m)^" + Regex.Escape(marker) + @"\r?$");
                if (hit.Success)
                {
                    foreach (var read in SectionResults(section, call.Output[offset..(offset + hit.Index)])) yield return read;
                    offset += hit.Index + hit.Length;
                    section.Clear();
                    prior += ";" + command;
                    continue;
                }
            }
            section.Add(Source(command, prior, call.Output));
            prior += ";" + command;
        }
        foreach (var read in SectionResults(section, call.Output[offset..])) yield return read;
    }

    private static IEnumerable<ResultRead> SectionResults(List<ResultSource?> section, string output)
    {
        // Without an output boundary, every printing command must be a result source.
        if (section.Count == 0 || section.Any(s => s is null)) yield break;
        var sources = section.Select(s => s!).ToArray();
        var headers = Regex.Matches(output, @"(?m)^==>\s*(?<path>.+?)\s*<==\r?$");
        if (headers.Count > 0)
        {
            for (var i = 0; i < headers.Count; i++)
            {
                var path = headers[i].Groups["path"].Value;
                var source = sources.FirstOrDefault(s => s.Reader && s.Paths.Contains(path, StringComparer.OrdinalIgnoreCase));
                if (source is null) continue;
                var start = headers[i].Index + headers[i].Length;
                var end = i + 1 < headers.Count ? headers[i + 1].Index : output.Length;
                if (Credit(source with { Paths = new[] { path } }, output[start..end]) is { } read) yield return read;
            }
            yield break;
        }
        if (sources.Length > 1 && sources.Any(s => s.Reader && s.Paths.Any(p => !IsResultFile(p) &&
            !Regex.IsMatch(p, @"(?i)(?:^|[/\\])run\.json$|(?:test|result|review|verdict|console)[^/\\]*\.txt$")))) yield break;
        var combined = new ResultSource(string.Join(";", sources.Select(s => s.Command)),
            sources.SelectMany(s => s.Paths).ToArray(), sources.All(s => s.Reader), sources.Any(s => s.Steps));
        if (Credit(combined, output) is { } result) yield return result;
    }

    /// <summary>Only this human turn supplies result credit. The existing ledger records one key for the complete claim set,
    /// so repeating the same multi-sentence reply cannot cause a second refusal for its next sentence.</summary>
    public static Verdict ResultRefusal(string reply, IReadOnlyList<WholeEv> history, ISet<string> alreadyRefused)
    {
        if (reply.Length < MinReplyChars) return new Verdict(false, null, "reply too short to judge");
        var claims = ResultClaims(reply);
        if (claims.Count == 0) return new Verdict(false, null, "no run outcome claim");
        var pending = claims.SelectMany(s => RunOutcome.Matches(s).Where(m => IsOutcomeAssertion(s, m))
            .Select(m => (Sentence: s, Run: m.Groups["run"].Value, Numbers: RunNumbers(m.Groups["run"].Value), Labels: RunLabels(m.Groups["run"].Value),
                         Finished: !Regex.IsMatch(m.Value, @"\d+\s+of\s+\d+$") || Regex.IsMatch(s[(m.Index + m.Length)..], @"(?i)\bpass(?:ed)?\b")))).ToList();
        for (var i = history.Count - 1; i >= 0; i--)
        {
            if (history[i].Kind == WholeKind.Prompt && history[i].Tool == "human") break;
            foreach (var read in ReadResults(history[i]))
                pending.RemoveAll(c => (!c.Finished || !read.Unfinished) &&
                    (c.Numbers.Length == 0 || read.Numbers.Length == 0 || c.Numbers.Any(read.Numbers.Contains)) &&
                    (c.Labels.Length == 0 || read.Labels.Length == 0 || c.Labels.Any(read.Labels.Contains)));
            if (pending.Count == 0) return new Verdict(false, null, "completed compatible result read this turn");
        }
        var normal = string.Join("\n", claims.Select(ProposalKey).Distinct().Order(StringComparer.Ordinal));
        var key = "result:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(normal)))[..16];
        if (alreadyRefused.Contains(key)) return new Verdict(false, null, "already refused these result claims");
        var sentence = pending[0].Sentence;
        var run = pending[0].Run;
        return new Verdict(true, key,
            $"BRAIN PUSH-BACK (result): RULE 5, RESULT - {run}: \"{Cut(sentence, 300)}\". " +
            "No completed result read is visible since the last human prompt. " +
            $"Read {run}'s gate file, exit/result line or console log now. Lead the reply with the result as X of Y; " +
            $"check owed: {run}'s gates/exit result (name any failing or still-unchecked gate).", sentence);
    }

    // Seen, saw, looked at only: "approved" claims were 3 of the 5 false alarms in the 10 Nov replay (cde1e168, 44 replies), each already
    // naming its evidence. A claim inside quotation marks is a quote, not a claim.
    private static readonly Regex Seen = new(
        @"(?i)\b(you(?:'ve|’ve| have)? (?:already )?(?:seen|saw|looked at)|(?:as|that|which) you (?:saw|looked at)|you(?:'ve|’ve| have) (?:already )?had (?:a )?look)\b",
        RegexOptions.CultureInvariant);

    /// <summary>Words just before the claim that make it a question or a condition: "have you seen", "once you've looked at", "if you saw".
    /// A deliberate false negative: a plain claim after one of these words ("the run I did you've seen", "after that you saw") is let
    /// through too (review row 1249).</summary>
    private static readonly Regex Asks = new(@"(?i)\b(have|did|if|once|when|after|until|unless|before)\s*$", RegexOptions.CultureInvariant);

    /// <summary>A question that opens as one ("Is this what you've seen?", "Can you tell me what you saw?"). A claim with a tag or a question
    /// after it ("You've seen the sheets, right?", "The sheets you've seen look fine, should I ship them?") opens otherwise and stays a claim.</summary>
    private static readonly Regex Interrogative = new(
        @"^(?i)\W*(is|are|was|were|can|could|do|does|did|have|has|had|what|which|where|when|would|will|should|shall)\b", RegexOptions.CultureInvariant);

    /// <summary>Evidence named in the claim's own sentence: a record or row id, or quoted words.</summary>
    private static readonly Regex Evidence = new(@"(#\d{3,}|\brows? \d{3,}|[""“][^""”]{3,}[""”])", RegexOptions.CultureInvariant);

    private static readonly Regex IanQuote = new(
        @"\bIan\b[^""“\n]{0,120}?[:\s,]\s*(?:[""“]([^""”\n]{6,300})[""”]|'([^'\n]{6,300})'(?=[\s.,;:)]|$))",
        RegexOptions.CultureInvariant);

    public static bool IsProposal(string reply) => Proposal.IsMatch(reply);

    /// <summary>The sentences of a reply that propose or ask (<see cref="IsProposal"/>), joined; empty when none. The push-back ranks
    /// these, not the whole reply: a reply's report of what was done outvotes the one sentence that proposes.</summary>
    public static string ProposalText(string reply) =>
        string.Join(" ", Regex.Split(reply ?? "", @"(?<=[.!?])\s+|\n+").Where(s => Proposal.IsMatch(s)).Select(s => s.Trim()));

    /// <summary>The sentence holding a claim that Ian saw something, or null.</summary>
    public static string? SeenClaim(string reply)
    {
        foreach (Match m in Seen.Matches(reply))
        {
            var start = reply.LastIndexOfAny(new[] { '.', '!', '?', '\n' }, Math.Max(0, m.Index - 1)) + 1;
            var end = reply.IndexOfAny(new[] { '.', '!', '?', '\n' }, m.Index + m.Length);
            var sentence = reply[start..(end < 0 ? reply.Length : end + 1)].Trim();
            var before = reply[start..m.Index];
            if (before.Count(c => c is '"' or '“' or '”') % 2 == 1) continue;   // inside a quotation
            if (sentence.EndsWith('?') && Interrogative.IsMatch(sentence)) continue;   // "Is this what you've seen?" (review row 1250)
            if (Asks.IsMatch(before)) continue;   // a question or a condition, not a claim (review row 1246); a trailing "?" is not
                                                  // enough: "You've seen the sheets, right?" is the 10 Nov claim (review row 1249)
            if (Evidence.IsMatch(sentence)) continue;
            return sentence;
        }
        return null;
    }

    /// <summary>Ian's first quoted words in a record, or null when the record quotes none.</summary>
    public static string? IanWords(string text)
    {
        var m = IanQuote.Match(text ?? "");
        return m.Success ? (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Trim() : null;
    }

    public sealed record Verdict(bool Refuse, string? Key, string Reason, string? ProposalSentence = null);

    public static Verdict Decide(string reply, IReadOnlyList<BrainRecall.Ranked> ranked, ISet<string> alreadyRefused,
        IReadOnlyList<WholeEv>? history = null)
    {
        if (string.IsNullOrWhiteSpace(reply) || reply.Length < MinReplyChars) return new Verdict(false, null, "reply too short to judge");
        var seen = SeenClaim(reply);
        if (seen is not null)
        {
            // stable across processes (each hook call is one): string.GetHashCode is randomised per process
            var key = "seen:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(seen)))[..16];
            if (!alreadyRefused.Contains(key))
                return new Verdict(true, key,
                    $"BRAIN PUSH-BACK (seen): this reply tells Ian he has seen something - \"{Cut(seen, 200)}\". Nothing in the record shows " +
                    "what Ian has seen. Name the evidence (his own message, or the file opened on his screen and when) or take the claim out. " +
                    "10 Nov, after \"the sheets you've seen\", Ian: \"I HAVEN'T SEEN ANY THING YET?!?!?!\"");
        }
        foreach (var r in IsProposal(reply) ? ranked.Take(Nearest) : Enumerable.Empty<BrainRecall.Ranked>())
        {
            var d = r.Doc;
            if (d.Board || (d.Kind != "decision" && d.Kind != "dead-end")) continue;
            if (r.Score < MinScore || r.Hit.Count < MinTermsHit) continue;
            if (Regex.IsMatch(reply, @"#\s?" + d.Id + @"\b")) continue;
            var key = "record:" + d.Id;
            if (alreadyRefused.Contains(key)) continue;
            var words = IanWords(d.Text);
            if (words is null) continue;
            return new Verdict(true, key,
                $"BRAIN PUSH-BACK (decided): this proposal shares {r.Hit.Count} words ({string.Join(", ", r.Hit.Take(8))}) with Ian's recorded " +
                $"{d.Kind} {d.Ref} [{d.Where}] {d.Name}: Ian: \"{Cut(words, 300)}\". Read it (brain.Memory Id {d.Id}). If the proposal agrees with it, " +
                $"cite {d.Ref}; if it goes against it, tell Ian so in plain words with his own words above. A word match is not proof it applies.");
        }
        var did = ReadRefusal(reply, history ?? Array.Empty<WholeEv>(), alreadyRefused);
        if (did.Refuse) return did;
        var searched = SearchRefusal(reply, history ?? Array.Empty<WholeEv>(), alreadyRefused);
        return searched.Refuse ? searched : ResultRefusal(reply, history ?? Array.Empty<WholeEv>(), alreadyRefused);
    }

    private static string Cut(string s, int most) => s.Length <= most ? s : s[..(most - 3)] + "...";
}
