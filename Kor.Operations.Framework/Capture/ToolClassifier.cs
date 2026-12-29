using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.Capture;

/// <summary>
/// K3: what a shell command did that git does not see - a test run, a build, a migration applied, a stage-gate run.
/// Pure: the command text and its output in, an event shape (or null = record nothing) out. A command is recognised
/// only where the tool sits in COMMAND position (start, or after ; &amp;&amp; || | ( or a call operator) of the
/// command with its quoted text and heredoc/here-string bodies neutralised (<see cref="Neutralise"/>), so
/// <c>grep "dotnet test" notes.md</c>, <c>git commit -m "fix; dotnet test passes"</c> and a commit-message heredoc line
/// starting "dotnet test" are not test runs. The neutraliser does not model escaped quotes (\" \'), $'...' strings,
/// backticks, or where a "&lt;&lt;TAG" really starts a heredoc; <see cref="Scan"/> reports each of these as UNPROVED,
/// and <see cref="SourceResolver"/> then cites the result to nothing (UNKNOWN). What they can still do to RECOGNITION
/// (review row 86): FALSE POSITIVE - a separator inside a quote that also holds an escaped quote; FALSE NEGATIVE - an
/// unbalanced quote (<c>don't</c> unquoted) hides every later command, and a "&lt;&lt;TAG" that is not a heredoc
/// (<c>-m "use &lt;&lt;EOF"</c>, <c>$((1&lt;&lt;2))</c>) blanks every later line until one equals TAG.
/// WHAT a result is cited to (repo, commit, module) is decided by <see cref="SourceResolver"/>, never here.
/// Migration and gate file NAMES are matched on the ORIGINAL text of the command's segment (the neutral copy only
/// finds the command and where its segment ends), so a '(' or ';' inside a quoted name stays in it (review rows 87,
/// 88). Misses by design: one event per command - the first kind that matches wins (test, build, migration, gate), so
/// <c>sqlcmd -i db/1.sql &amp;&amp; dotnet test</c> is a test; a sqlcmd comma list (-i a.sql,b.sql) records only the
/// first file; a gate name whose opening quote is never closed runs to the end of its line.
///
/// Outcome is read from the OUTPUT, never assumed: a fail marker beats a pass marker; with neither, a non-zero exit
/// (PostToolUseFailure's "Exit code N") is 'fail', otherwise 'unknown'.
///
/// Does NOT see: a test or build run inside a script the command calls (only the command line is matched); output a
/// tool wrote to a file instead of stdout; the exit code of a PostToolUse (success) call, which the docs do not carry.
/// </summary>
public static class ToolClassifier
{
    /// <param name="At">index in the command of the tool's first character (the folder it ran in depends on what came before).</param>
    /// <param name="TargetIndex">start, in the ORIGINAL command, of the text naming what the tool ran on: a test/build's
    /// arguments, a migration's .sql path token, a gate's pipeline path token (<see cref="SourceResolver"/> reads it).</param>
    /// <param name="TargetLength">its length (0 = nothing named).</param>
    public sealed record ToolEvent(string Kind, string Ref, string Outcome, string Detail, int At = 0, int TargetIndex = 0,
                                   int TargetLength = 0);

    private const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    // Command position: start of text/line, or after ; & | ( - "&&" and "||" end in & and |, pwsh's "&" call operator too.
    private const string Pos = @"(?:^|[;&|(\n])\s*";
    // An optional folder before the tool: a quoted one may hold spaces ("C:/VIsual Studio Projects/..."), a bare one not.
    private const string PathPrefix = @"(?:[""'][^""'\n]*?[\\/]|[""']|[^""'\s;&|]*[\\/])?";

    // What may stand in front of the program itself: NAME=value (the run gate's KOR_RUN_BECAUSE="...", 27 Dec: without this a run that
    // states its question was no test event), and timeout N. Quoted text is blanked on the neutral copy, its quotes stay.
    private const string InFront = @"(?:[A-Za-z_]\w*=(?:""[^""\n]*""|'[^'\n]*'|[^\s;&|""']*)[ \t]+)*(?:timeout[ \t]+(?:-\S+[ \t]+)*\S+[ \t]+)?";
    private static readonly Regex DotnetTest = new(Pos + InFront + PathPrefix + @"dotnet(?:\.exe)?[""']?\s+test\b(?<args>[^\n]*)", O);
    private static readonly Regex DotnetBuild = new(Pos + InFront + PathPrefix + @"dotnet(?:\.exe)?[""']?\s+build\b(?<args>[^\n]*)", O);
    // Structure, on the neutral copy: the tool in command position, and its segment up to a real ; | or newline.
    private static readonly Regex Sqlcmd = new(Pos + PathPrefix + @"sqlcmd(?:\.exe)?[""']?(?<rest>\s[^\n;|]*)", O);
    private static readonly Regex KorSql = new(@"(?:^|[;&|(\n]|-File)\s*" + PathPrefix + @"Invoke-KorSqlScript(?:\.ps1)?[""']?(?<rest>[^\n;|]*)", O);
    private static readonly Regex StageGate = new(Pos + PathPrefix + @"python[\w.]*[""']?(?:\s+-\w+)*\s+" + PathPrefix + @"stage_gate\.py[""']?\s+run\s+[""']?(?<file>[^""'\s;&|()<>]+)", O);
    // Row 1393 part 1, the pipeline runs (kind 'gate' - CK_Event_Kind's 16 kinds hold no 'run', and a pipeline run IS a
    // gate run: it passes or fails named gates): virtual_drafter run|check|check-plot|promote, and any *_check.py script.
    // "script" is the script's path token (SourceResolver proves the repo from it).
    private const string Python = @"(?:py|python[\w.]*)[""']?(?:\s+-\w+)*\s+";
    private static readonly Regex VirtualDrafter = new(Pos + PathPrefix + Python + @"(?<script>" + PathPrefix + @"virtual_drafter\.py)[""']?\s+(?<verb>run|check-plot|check|promote)(?![\w-])(?<args>[^\n]*)", O);
    // kor-drafter, the C# of virtual_drafter.py (28 Dec, row 9103): the same four verbs are the same gate run; release, revise, place
    // and its other verbs are not. By name, path or .exe, quoted or not, behind env -u X / NAME=value / timeout N (a Revit run needs
    // its KOR_REVIT_RUN_OK), or dotnet run --project <the pipeline project> ... -- <verb>. MISSES: kor-drafter.dll given to dotnet.
    private const string KdVerb = @"(?<verb>run|check-plot|check|promote)(?![\w-])(?<args>[^\n]*)";
    private const string KdProject = @"KOR\.Drafter\.Pipeline(?=[\\/""'\s]|\.csproj)";
    private static readonly Regex KorDrafter = new(Pos + @"(?:env[ \t]+(?:-u[ \t]+\w+[ \t]+)*)?" + InFront + "(?:" +
        @"(?<script>" + PathPrefix + @"kor-drafter(?:\.exe)?)[""']?\s+" + KdVerb +
        "|" + PathPrefix + @"dotnet(?:\.exe)?[""']?\s+run\s(?:[^\n;&|]*?\s)??--project[ \t=]+(?:(?<q>[""'])(?<script>[^""'\n]*?" + KdProject +
        @"[^""'\n]*)\k<q>|(?<script>[^\s""';&|]*?" + KdProject + @"[^\s""';&|]*))(?:\s[^\n;&|]*?)?\s--\s+" + KdVerb + ")", O);
    private static readonly Regex CheckScript = new(Pos + PathPrefix + Python + @"(?<script>" + PathPrefix + @"(?<name>\w+_check)\.py)[""']?(?<args>[^\n]*)", O);
    // Names, on the ORIGINAL segment: NNN_ + no whitespace, quote or slash, ending at the FIRST ".sql" (lazy), so
    // "130_a.sql)" / "130_a.sql>log" / "130_a.sql,db/131_b.sql" give 130_a.sql and "130_a;131_b.sql" stays whole.
    private const string MigrationName = @"(?<file>\d{3}_[^""'\s\\/]+?\.sql)";
    private static readonly Regex SqlcmdFile = new(@"-i\s*[""']?(?:[^""'\n]*?[\\/])?db[\\/]" + MigrationName, O);
    private static readonly Regex SqlFile = new(@"(?<![^\s""'\\/=,(])" + MigrationName, O);

    private static readonly Regex ExitCode = new(@"\AExit code (?<n>-?\d+)", O);

    public static ToolEvent? Classify(string? command, string? output, int? exitCode = null)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        output ??= "";
        exitCode ??= ExitCodeOf(output);
        // Match on a copy where quoted text and heredoc bodies cannot look like a command; it has the SAME length, so a
        // match's position reads the original text (a Ref keeps --filter "A|B" as written).
        var neutral = Neutralise(command);
        Match m;
        if ((m = DotnetTest.Match(neutral)).Success)
            return Make("test", "dotnet test" + Args(m.Groups["args"], command), TestOutcome(output, exitCode), command, output, TestSummary,
                        ToolStart(neutral, m.Index), m.Groups["args"].Index, ArgsLength(m.Groups["args"]));
        if ((m = DotnetBuild.Match(neutral)).Success)
            return Make("build", "dotnet build" + Args(m.Groups["args"], command), BuildOutcome(output, exitCode), command, output, BuildSummary,
                        ToolStart(neutral, m.Index), m.Groups["args"].Index, ArgsLength(m.Groups["args"]));
        // Migrations and gates (review rows 87, 88 - the rule, stated once): the NEUTRAL copy decides structure only - is
        // the tool in command position, and where its command segment ends (a real ; | or newline). The NAME is matched
        // on the ORIGINAL text of that segment, so a '(' or ';' inside a quoted name is part of it, and a name ends where
        // its pattern ends (a migration: the first ".sql"; a gate: its closing quote, or for a bare name the first
        // whitespace, quote, ; & | ( ) < or > - a ',' stays in a bare gate name: "run p.json,x" gives "p.json,x").
        if ((m = Sqlcmd.Match(neutral)).Success && SqlcmdFile.Match(Segment(command, m.Groups["rest"])) is { Success: true } s)
        {
            var (ti, tl) = PathToken(command, m.Groups["rest"].Index, m.Groups["rest"].Index + s.Groups["file"].Index + s.Groups["file"].Length);
            return Make("migration", s.Groups["file"].Value, MigrationOutcome(output, exitCode), command, output, MigrationSummary,
                        ToolStart(neutral, m.Index), ti, tl);
        }
        if ((m = KorSql.Match(neutral)).Success && SqlFile.Match(Segment(command, m.Groups["rest"])) is { Success: true } k)
        {
            var (ti, tl) = PathToken(command, m.Groups["rest"].Index, m.Groups["rest"].Index + k.Groups["file"].Index + k.Groups["file"].Length);
            return Make("migration", k.Groups["file"].Value, MigrationOutcome(output, exitCode), command, output, MigrationSummary,
                        ToolStart(neutral, m.Index), ti, tl);
        }
        if ((m = StageGate.Match(neutral)).Success)
        {
            var name = GateName(command, m.Groups["file"]);
            return Make("gate", name, GateOutcome(output, exitCode), command, output, GateSummary,
                        ToolStart(neutral, m.Index), m.Groups["file"].Index, name.Length, pipeline: "stage_gate run");
        }
        if ((m = VirtualDrafter.Match(neutral)).Success)
        {
            var verb = m.Groups["verb"].Value.ToLowerInvariant();
            return Make("gate", "virtual_drafter " + verb + Args(m.Groups["args"], command), PipelineOutcome(output, exitCode), command, output,
                        PipelineSummary, ToolStart(neutral, m.Index), m.Groups["script"].Index, m.Groups["script"].Length,
                        pipeline: "virtual_drafter " + verb);
        }
        if ((m = KorDrafter.Match(neutral)).Success)
        {
            var verb = m.Groups["verb"].Value.ToLowerInvariant();
            return Make("gate", "kor-drafter " + verb + Args(m.Groups["args"], command), KorDrafterOutcome(output, exitCode), command, output,
                        KorDrafterSummary, ToolStart(neutral, m.Index), m.Groups["script"].Index, m.Groups["script"].Length,
                        pipeline: "kor-drafter " + verb, failLine: KdFail);
        }
        if ((m = CheckScript.Match(neutral)).Success)
        {
            var name = m.Groups["name"].Value + ".py";
            return Make("gate", name + Args(m.Groups["args"], command), PipelineOutcome(output, exitCode), command, output, PipelineSummary,
                        ToolStart(neutral, m.Index), m.Groups["script"].Index, m.Groups["script"].Length, pipeline: name);
        }
        return null;
    }


    private static readonly Regex HookRefusal = new(@"\A\s*(?:Exit code \d+\s*)?(?:PreToolUse|PermissionRequest):\w+ hook (?:error|blocking error)", RegexOptions.CultureInvariant);

    /// <summary>
    /// Row 1393: the tool result is a hook's REFUSAL ("PreToolUse:Bash hook error: ..."): the command never ran, so it is no
    /// run, failed or otherwise (dry run 3 Nov: 25 of 153 false asks were refused builds and tests counted as failures).
    /// </summary>
    public static bool IsHookRefusal(string? output) => output is not null && HookRefusal.IsMatch(output);

    /// <summary>The tool's first character: the match starts at the separator before it (Pos).</summary>
    private static int ToolStart(string neutral, int matchIndex)
    {
        var i = matchIndex;
        while (i < neutral.Length && (neutral[i] is ';' or '&' or '|' or '(' or '\n' || char.IsWhiteSpace(neutral[i]))) i++;
        return i;
    }

    /// <summary>Length of a test/build's arguments, up to the next command or redirection (as <see cref="Args"/> cuts).</summary>
    private static int ArgsLength(Group neutralRest) =>
        (Regex.Split(neutralRest.Value, @"&&|\|\||[|;]|\s\d?>").FirstOrDefault() ?? "").Length;

    /// <summary>
    /// The whole path token that ends at <paramref name="end"/> (the end of a migration name): back to its opening quote
    /// when it is quoted, else to the whitespace, '=', ',' or '(' before it - never before <paramref name="segStart"/>.
    /// The quote state is read by scanning the original from the segment start.
    /// </summary>
    private static (int Index, int Length) PathToken(string original, int segStart, int end)
    {
        char quote = '\0';
        var quoteAt = -1;
        var lastBreak = segStart - 1;
        for (var i = segStart; i < end; i++)
        {
            var ch = original[i];
            if (quote == '\0')
            {
                if (ch is '"' or '\'') { quote = ch; quoteAt = i; }
                else if (char.IsWhiteSpace(ch) || ch is '=' or ',' or '(') lastBreak = i;
            }
            else if (ch == quote) { quote = '\0'; lastBreak = i; }
        }
        var start = quote != '\0' ? quoteAt + 1 : lastBreak + 1;
        return (start, end - start);
    }

    /// <summary>The original text of a group found on the neutral copy (same length, so same positions).</summary>
    private static string Segment(string original, Group neutralGroup) => original.Substring(neutralGroup.Index, neutralGroup.Length);

    /// <summary>
    /// A gate's pipeline file. Unquoted text is identical in both copies (only quoted text and heredoc bodies are
    /// blanked), so the matched value is the name. A quoted one runs, in the original, to its closing quote - or to the
    /// end of the line when the quote is never closed.
    /// </summary>
    private static string GateName(string original, Group file)
    {
        var i = file.Index;
        if (i == 0 || original[i - 1] is not ('"' or '\'')) return file.Value;
        var close = original.IndexOfAny(new[] { original[i - 1], '\n' }, i);
        return original[i..(close < 0 ? original.Length : close)];
    }

    private static readonly Regex HeredocStart = new(@"(?<!<)<<(?!<)-?\s*[""']?(?<tag>\w+)[""']?", RegexOptions.CultureInvariant);
    private static readonly Regex HereStringStart = new(@"@[""']\s*$", RegexOptions.CultureInvariant);

    /// <summary>
    /// The command with every character that is DATA rather than shell structure replaced by a space, length kept:
    /// separators (; &amp; | ( ) newline) inside '...' or "..." quotes, and the body lines of a bash heredoc (&lt;&lt;TAG ...
    /// TAG) or a PowerShell here-string (@' ... '@, @" ... "@). Quote characters themselves stay, so a quoted tool path
    /// still matches. What it does not model is reported by <see cref="Scan"/> as UNPROVED, never silently.
    /// </summary>
    internal static string Neutralise(string command) => Scan(command).Neutral;

    /// <summary>
    /// <see cref="Neutralise"/>, plus why the neutral copy may NOT be the command's real structure (null = proved):
    /// an escaped quote (\" \'), an ANSI-C $'...' string, a backtick (bash command substitution / PowerShell escape),
    /// a heredoc or here-string never closed (also what a "&lt;&lt;" that is not a heredoc looks like, e.g. $((1&lt;&lt;2))),
    /// or a quote never closed. A source read from an unproved structure would be a guess, so it is UNKNOWN.
    /// </summary>
    internal static (string Neutral, string? Unproved) Scan(string command)
    {
        string? unproved = command.Contains("\\\"") || command.Contains("\\'") ? "an escaped quote"
                         : command.Contains("$'") ? "an ANSI-C $'...' string"
                         : command.Contains('`') ? "a backtick"
                         : null;
        var c = command.Replace('\r', ' ').ToCharArray();
        // 1. heredoc / here-string bodies, line by line.
        if (!BlankHeredocs(c)) unproved ??= "a heredoc or here-string that is never closed";
        // 2. separators inside quotes (a quote may span lines).
        char quote = '\0';
        for (var i = 0; i < c.Length; i++)
        {
            var ch = c[i];
            if (quote == '\0') { if (ch is '"' or '\'') quote = ch; }
            else if (ch == quote) quote = '\0';
            else if (ch is ';' or '&' or '|' or '(' or ')' or '\n') c[i] = ' ';
        }
        if (quote != '\0') unproved ??= "a quote that is never closed";
        return (new string(c), unproved);
    }

    /// <summary>
    /// Blanks, in place, the body lines of every bash heredoc (&lt;&lt;TAG ... TAG) and PowerShell here-string (@' ... '@,
    /// @" ... "@); the opening and closing lines stay. False when one is never closed (its body runs to the end).
    /// Shared by <see cref="Scan"/> (K3) and <see cref="ShellText"/> (K7).
    /// </summary>
    internal static bool BlankHeredocs(char[] c)
    {
        var lines = new string(c).Split('\n');
        var pos = 0;
        string? endTag = null;
        foreach (var line in lines)
        {
            if (endTag is not null)
            {
                var done = endTag == "'@" || endTag == "\"@" ? line.TrimStart().StartsWith(endTag) : line.Trim() == endTag;
                if (done) endTag = null;
                else for (var i = 0; i < line.Length; i++) c[pos + i] = ' ';
            }
            else if (HeredocStart.Match(line) is { Success: true } h) endTag = h.Groups["tag"].Value;
            else if (HereStringStart.Match(line) is { Success: true } s) endTag = s.Value.TrimEnd()[1] + "@";
            pos += line.Length + 1;
        }
        return endTag is null;
    }

    /// <summary>
    /// K7: the shell-aware neutral copy (<see cref="ShellText.Neutralise"/>) - escapes modelled per shell (PowerShell's
    /// backtick, bash's backslash, cmd's caret), comments blanked, and $( ) / backtick substitutions kept as structure.
    /// <see cref="Neutralise(string)"/> above stays K3's, unchanged.
    /// </summary>
    internal static string Neutralise(string command, Shell shell) => ShellText.Neutralise(command, shell).Neutral;

    public static int? ExitCodeOf(string output)
    {
        var m = ExitCode.Match(output.TrimStart());
        return m.Success && int.TryParse(m.Groups["n"].Value, out var n) ? n : null;
    }

    // ---- outcomes ---------------------------------------------------------------------------------------------------
    private static readonly Regex TestFail = new(@"^\s*Failed!\s|^\s*Test Run Failed\b|Test summary: total: \d+, failed: [1-9]|^\s*Build FAILED\b|\bbuild failed\b|\berror [A-Z]{2,}\d{3,}\b", O | RegexOptions.Multiline);
    private static readonly Regex TestPass = new(@"^\s*Passed!\s|^\s*Test Run Successful\b|Test summary: total: \d+, failed: 0\b", O | RegexOptions.Multiline);
    private static readonly Regex BuildFail = new(@"^\s*Build FAILED\b|\bbuild failed\b|\berror [A-Z]{2,}\d{3,}\b|\s[1-9]\d* Error\(s\)", O | RegexOptions.Multiline);
    // " 0 Error(s)": a quiet build's own verdict - its exit code may be a LATER step's (row 1393 dry run: "build fail" on a
    // command whose dotnet build said 0 Error(s) and whose grep exited 1)
    private static readonly Regex BuildPass = new(@"\bBuild succeeded\b|^\s*0 Error\(s\)", O | RegexOptions.Multiline);
    private static readonly Regex MigFail = new(@"\bMsg \d+, Level \d+|Exception\b|SCRIPT LEFT \d+ TRANSACTION|POST-CHECK FAILED|POST-CHECK NOT RUN|\bSqlcmd: Error\b", O);
    private static readonly Regex MigDone = new(@"\bDONE\b", RegexOptions.CultureInvariant);      // the result cell, upper case
    private static readonly Regex MigTested = new(@"\bTESTED\b", RegexOptions.CultureInvariant);

    internal static string TestOutcome(string o, int? exit) =>
        TestFail.IsMatch(o) ? "fail" : TestPass.IsMatch(o) ? "pass" : Fallback(exit);

    internal static string BuildOutcome(string o, int? exit) =>
        BuildFail.IsMatch(o) ? "fail" : BuildPass.IsMatch(o) ? "pass" : Fallback(exit);

    internal static string MigrationOutcome(string o, int? exit) =>
        MigFail.IsMatch(o) || exit is > 0 or < 0 ? "fail" : MigDone.IsMatch(o) ? "applied" : MigTested.IsMatch(o) ? "tested" : "unknown";

    internal static string GateOutcome(string o, int? exit) =>
        o.Contains("stage_gate: PASS") ? "pass"
        : o.Contains("stage_gate: STOPPED") ? "stopped"
        : o.Contains("PIPELINE INVALID") ? "invalid"
        : o.Contains("stage_gate: REFUSED") ? "refused"
        : Fallback(exit);

    private static string Fallback(int? exit) => exit is > 0 or < 0 ? "fail" : "unknown";

    // Pipeline outcomes (row 1393), CASE-SENSITIVE: virtual_drafter prints "  PASS name: ..." / "  FAIL name: ...",
    // "GATE FAILED: name", "STEP FAILED: name (exit N)", "preflight failed", "<verb> refused before writing anything";
    // a *_check.py prints its own "NAME FAIL: ..." / "PASS". "0 FAIL" (a count of none) is not a failure.
    private static readonly Regex PipeRefused = new(@"refused before writing anything|stage_gate: REFUSED|\bREFUSED\b", RegexOptions.CultureInvariant);
    private static readonly Regex PipeFail = new(@"GATE FAILED|STEP FAILED|preflight failed|PIPELINE INVALID|stage_gate: STOPPED|Traceback \(most recent call last\)|(?<!\b0 )\bFAIL(?:ED|S)?\b", RegexOptions.CultureInvariant);
    private static readonly Regex PipePass = new(@"\bPASS(?:ED)?\b|^done: |\bOK\b", RegexOptions.CultureInvariant | RegexOptions.Multiline);

    internal static string PipelineOutcome(string o, int? exit) =>
        PipeRefused.IsMatch(o) ? "refused" : PipeFail.IsMatch(o) ? "fail" : exit is > 0 or < 0 ? "fail" : PipePass.IsMatch(o) ? "pass" : "unknown";

    // kor-drafter judges by its OWN lines, at their start: a check's words quoted inside a line ("  PASS no dimension text ...: DIMTEXT
    // FAIL: 2 finding(s) ... stated", 31218 on 28 Dec) are not its verdict. PASS needs the line it ends on (run: "done: <log>"; check-plot:
    // "CHECK-PLOT 0 of N gate(s) failed"): another stop on stderr after some PASS lines (SAMPLE-FIRST STOP), with no exit code seen, is
    // unknown, never a pass. "<verb> refused before writing anything" and "<verb> REFUSED:" (also "RUN REFUSED:") are refusals, as virtual_drafter's.
    private static readonly Regex KdRefused = new(@"^(?i:run|check-plot|check|promote) (?:refused before writing anything|REFUSED:)", RegexOptions.CultureInvariant | RegexOptions.Multiline);
    private static readonly Regex KdFail = new(@"^  FAIL |^(?:RUN|STEP|GATE) FAILED:|^preflight failed", RegexOptions.CultureInvariant | RegexOptions.Multiline);
    private static readonly Regex KdPass = new(@"^done: |^CHECK-PLOT 0 of ", RegexOptions.CultureInvariant | RegexOptions.Multiline);

    internal static string KorDrafterOutcome(string o, int? exit) =>
        KdRefused.IsMatch(o) ? "refused" : KdFail.IsMatch(o) || exit is > 0 or < 0 ? "fail" : KdPass.IsMatch(o) ? "pass" : "unknown";

    /// <summary>A gate line: the PASS/FAIL/STOPPED names a pipeline prints (row 1393: "its gate lines").</summary>
    private static readonly Regex GateLine = new(@"\b(?:PASS(?:ED)?|FAIL(?:ED|S)?|STOPPED|REFUSED|PENDING_V3|INVALID)\b|stage_gate:|^== \w", RegexOptions.CultureInvariant | RegexOptions.Multiline);

    // ---- detail: the command, the lines that say what happened, the last lines ---------------------------------------
    private static readonly Regex TestSummary = new(@"Passed!|Failed!|Test Run|Test summary|Total tests|^\s*Failed\s+\S|error [A-Z]{2,}\d{3,}|Build FAILED|build failed", O | RegexOptions.Multiline);
    private static readonly Regex BuildSummary = new(@"Build succeeded|Build FAILED|build failed|error [A-Z]{2,}\d{3,}|Warning\(s\)|Error\(s\)", O);
    private static readonly Regex MigrationSummary = new(@"\bDONE\b|\bTESTED\b|Msg \d+|Exception|applied \d+ batch|POST-CHECK|SCRIPT LEFT|Rolled back", O);
    private static readonly Regex GateSummary = new(@"stage_gate:|\[\d+/\d+\]", O);
    private static readonly Regex PipelineSummary = new(@"GATE FAILED|STEP FAILED|preflight failed|refused before writing|^done: |Traceback", RegexOptions.CultureInvariant | RegexOptions.Multiline);

    private static readonly Regex KorDrafterSummary = new(@"^RUN FAILED:|^GATE FAILED|^STEP FAILED|^CHECK-PLOT \d|^preflight failed|refused before writing|^[\w-]+ REFUSED:|^done: ", RegexOptions.CultureInvariant | RegexOptions.Multiline);

    /// <summary>At most this many gate lines are kept on a pipeline event (first ones and every FAIL line first).</summary>
    public const int MaxGateLines = 60;

    /// <param name="pipeline">row 1393: a pipeline run - its Detail adds "pipeline" (which one) and "gates" (its PASS/FAIL lines:
    /// every FAIL-like line first, then the rest in order, at most <see cref="MaxGateLines"/>).</param>
    /// <param name="failLine">what a FAIL-like line is for this pipeline; null = the Python pipelines' own words.</param>
    private static ToolEvent Make(string kind, string reference, string outcome, string command, string output, Regex summary, int at,
                                  int targetIndex, int targetLength, string? pipeline = null, Regex? failLine = null)
    {
        var lines = (Redact.Text(output) ?? "").Replace("\r", "").Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).ToList();
        var cmd = Clip(Redact.Text(command)!, 400);
        var sum = lines.Where(l => summary.IsMatch(l)).Take(20).Select(l => Clip(l, 300)).ToList();
        var tail = lines.Skip(Math.Max(0, lines.Count - 5)).Select(l => Clip(l, 300)).ToList();
        object detail;
        if (pipeline is null) detail = new { command = cmd, summary = sum, tail, lines = lines.Count };
        else
        {
            var gate = lines.Where(l => GateLine.IsMatch(l)).ToList();
            var bad = gate.Where(l => failLine?.IsMatch(l) ?? (PipeFail.IsMatch(l) || PipeRefused.IsMatch(l))).ToList();
            var gates = bad.Concat(gate.Except(bad)).Take(MaxGateLines).Select(l => Clip(l.Trim(), 300)).ToList();
            detail = new { command = cmd, summary = sum, tail, lines = lines.Count, pipeline, gates, gate_lines = gate.Count };
        }
        return new ToolEvent(kind, Clip(Redact.Text(reference)!.Trim(), 400), outcome, JsonSerializer.Serialize(detail, detail.GetType(), GitCapture.Json), at,
                             targetIndex, targetLength);
    }

    /// <summary>The arguments after the verb, up to the next command or redirection.</summary>
    private static string Args(Group neutralRest, string original)
    {
        // Cut on the neutral text (a separator there is real structure), then read the same span of the original.
        var cutLength = (Regex.Split(neutralRest.Value, @"&&|\|\||[|;]|\s\d?>").FirstOrDefault() ?? "").Length;
        var cut = original.Substring(neutralRest.Index, cutLength).Replace('\r', ' ').Trim();
        return cut.Length == 0 ? "" : " " + cut;
    }

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..(max - 3)] + "...";
}
