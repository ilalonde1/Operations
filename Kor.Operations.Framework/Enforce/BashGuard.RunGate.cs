using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Proof;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// THE RUN GATE (Framework lanes/2026-12-27/BRIEF-RUN-GATE.md item 1; Ian 27 Dec #166612: "ANY runs going forward must pass through an
/// INTELLIGENCE gate ... Do NOT duplicate effort. Don't read the same results over and over"). It is <see cref="AppSuite"/> widened,
/// one rule with one variable, <see cref="RunBecauseVar"/>, on a top-level <c>dotnet test</c> (Bash and PowerShell):
/// <list type="bullet">
/// <item>ALREADY ANSWERED (<see cref="AnsweredRule"/>): the tree is clean, and brain.TestRun holds a COMPLETE run of the same commit,
/// project and filter. Refused naming the run, its date and X of Y; it goes ahead once the variable names that run and says why
/// again (logged as <see cref="AgainRule"/>). A question written before the stored run was seen does not name it, so it does not pass.</item>
/// <item>NO QUESTION (<see cref="AppSuiteReason"/>): a run of a whole project (or solution) with no --filter says in the variable which
/// question it answers. FULL_SUITE=1 still passes it. A filtered run is never asked.</item>
/// </list>
/// It matches on commit, project and filter, never on wording (the cut kor repeat matched wording and was wrong 10 of 10, #164309).
/// NOT MATCHED, so never refused as answered and never stored as a plain run (<see cref="TestCall.Unmatched"/>): an environment
/// variable set in front, any option the store cannot tell apart (a configuration other than Debug, a property, a framework, runtime or
/// settings file, --no-build unless a build of the same project stands right before it and must have passed: `dotnet build P &amp;&amp; dotnet test P --no-build`), an earlier step in the command that could
/// change the tree, more than one dotnet test, a project or folder the command does not prove, a loop, a variable in the filter.
/// DOES NOT SEE: a changed file git ignores (a local settings or data file a test reads: the tree still counts as clean); a replay, a Revit or an ETABS run; a script, bash -c or make step that starts tests inside itself; an environment
/// the session itself was started with; a stored run that failed on something outside the commit (a share, a database, the clock) -
/// the variable is the way through. FAILS OPEN, said to the session: git or the database unreadable, or over <see cref="RunGate.Limit"/>.
/// SAME-CLASS MISS: the same tests on the same code under another commit id (an amended message, a merge that changed other
/// projects only) run again unasked; so does one filter written two ways ("A|B" and "B|A").
/// </summary>
public static partial class BashGuard
{
    public const string RunBecauseVar = "KOR_RUN_BECAUSE";
    /// <summary>The least words a stated question or reason holds.</summary>
    public const int RunBecauseWords = 5;

    public const string AnsweredRule = "RUN GATE: this test run already has a complete stored result";
    public const string AgainRule = "RUN GATE: run again (allowed)";

    /// <summary>One top-level dotnet test of a command.</summary>
    /// <param name="Top">the git root of the tree it runs in (a worktree's own), when the command proves it.</param>
    /// <param name="Repo">the name results are stored under: the main checkout's, for a worktree too.</param>
    /// <param name="Whole">it runs a whole project or solution: no --filter.</param>
    /// <param name="Because">what <see cref="RunBecauseVar"/> holds, set in front of it or earlier in the command.</param>
    /// <param name="Unmatched">why its result cannot be matched with a stored one, or null.</param>
    public sealed record TestCall(string Text, string? Top, string? Repo, string? Project, string? ProjectDir, string? Filter, bool Whole,
                                  string? Because, string? Unmatched, IReadOnlyList<string> TrxNames, string? ResultsDir)
    {
        internal bool Stated => Because is not null && Because.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= RunBecauseWords;
    }

    // ---- reading the command -----------------------------------------------------------------------------------------------

    private static readonly string[] SameFlags = { "--no-restore", "--nologo", "-nologo", "/nologo", "--blame", "--blame-crash", "--blame-hang" };
    private static readonly string[] SameValued = { "--verbosity", "-verbosity", "/verbosity", "-v", "/v", "--logger", "-l", "--results-directory", "--blame-hang-timeout",
        "--blame-hang-dump-type", "--blame-crash-dump-type", "--blame-crash-collect-always", "--diag" };
    private static readonly string[] NoRun = { "--list-tests", "-t", "--help", "-h", "-?", "/?", "--version" };
    private static readonly Regex Redirection = new(@"\A(?:\d?|&)>{1,2}(?<to>.*)\z|\A<", RegexOptions.Singleline | RegexOptions.CultureInvariant, Rx);
    private static readonly Regex Assigned = new(@"\A(?:export\s+)?(?<n>[A-Za-z_]\w*)=(?:""(?<v>(?:\\.|[^""\\])*)""|'(?<v>[^']*)'|(?<v>[^\s;&|]*))(?=\s|\z)", RegexOptions.CultureInvariant, Rx);
    private static readonly Regex InFrontOf = new(@"(?<=\A|\s)(?<n>[A-Za-z_]\w*)=(?:""(?<v>[^""]*)""|'(?<v>[^']*)'|(?<v>[^\s;&|]*))", RegexOptions.CultureInvariant, Rx);
    private static readonly Regex AssignedPs = new(@"\A\$env:(?<n>\w+)\s*=\s*(?:""(?<v>[^""]*)""|'(?<v>[^']*)'|(?<v>[^\s;]+))\s*\z", I, Rx);
    // an earlier step that cannot change the tree, or the folder in a way SourceResolver does not follow
    private static readonly Regex HarmlessStep = new(
        @"\A(?:\(|\)|\{|\}|cd|pushd|popd|chdir|sl|Set-Location|Push-Location|Pop-Location|echo|printf|Write-Output|Write-Host|date|Get-Date|done|fi|break|exit|mkdir|rmdir|New-Item\s+-ItemType\s+Directory|for\s+\w+\s+in|seq|trap|sed\s+-n|sleep|Start-Sleep|true|false|:|set|test|\[|\[\[|ls|dir|Get-ChildItem|cat|head|tail|grep|rg|wc|sort|uniq|awk|cut|tr|Get-Content|Select-String|Select-Object|Where-Object|Measure-Object|Test-Path|tasklist|Get-Process|Get-CimInstance|pwd|which|command|git(?:\s+-C\s+(?:""[^""]*""|'[^']*'|\S+))?\s+(?:status|log|rev-parse|show|diff|branch|fetch|ls-remote|ls-files|merge-base|worktree\s+list|stash\s+list|describe|cat-file|rev-list))(?=[\s)(]|\z)", I, Rx);
    private static readonly Regex WritesFile = new(@"(?<![\d&])\d?>{1,2}\s*(?!&|\s|/dev/null|\$null)", I, Rx);
    private static readonly Regex WrittenTo = new(@">{1,2}\s*(?:""(?<f>[^""$`]+)""|'(?<f>[^']+)'|(?<f>[^\s;&|""'$`]+))", RegexOptions.CultureInvariant, Rx);
    // the word a condition or a wait puts in front of a step: `until mkdir L; do sleep 20; done; dotnet test` waits its turn
    private static readonly Regex FlowWord = new(@"\A(?:(?:until|while|if|elif|do|then|else|!)(?:\s+|\z))+", RegexOptions.CultureInvariant, Rx);
    private static readonly Regex FlowStart = new(@"\A\s*(?:until|while|if|for|case|select|function)\b", RegexOptions.CultureInvariant, Rx);
    private static readonly Regex LoopStep = new(@"\A\s*(?:do\s+|then\s+)*(?:for|foreach|while|until|xargs|ForEach-Object)(?![\w./\\:-])", I, Rx);

    /// <summary>What a dotnet build or test was told, after its verb.</summary>
    private sealed record DotnetArgs(List<string> Targets, string? Filter, bool NoBuild, bool NoRun, string? Unlike, List<string> Loggers, string? ResultsDir);

    private static DotnetArgs ReadArgs(IReadOnlyList<string> words)
    {
        var targets = new List<string>();
        var loggers = new List<string>();
        string? filter = null, unlike = null, results = null;
        bool noBuild = false, noRun = false;
        for (var i = 0; i < words.Count; i++)
        {
            var w = words[i];
            if (Redirection.Match(w) is { Success: true } r)
            {
                if (r.Groups["to"].Value.Length == 0) i++;
                continue;
            }
            if (NoRun.Contains(w)) { noRun = true; continue; }
            if (w == "--no-build") { noBuild = true; continue; }
            if (SameFlags.Contains(w)) continue;
            if (w.Length == 0 || w[0] is not ('-' or '/') || w[0] == '/' && Regex.IsMatch(w, @"\A/(?:[A-Za-z]/|\w+/)", RegexOptions.None, Rx)) { targets.Add(w); continue; }
            var at = w.IndexOfAny(new[] { '=', ':' });
            var name = at < 0 ? w : w[..at];
            string? Value() => at >= 0 ? w[(at + 1)..] : i + 1 < words.Count ? words[++i] : null;
            if (name == "--filter") { filter = Value() ?? ""; continue; }
            if (name is "-c" or "--configuration")
            {
                if (!string.Equals(Value(), "Debug", StringComparison.OrdinalIgnoreCase)) unlike ??= "a configuration other than Debug";
                continue;
            }
            if (!SameValued.Contains(name)) { unlike ??= $"the option {name}"; continue; }
            var value = Value();
            if (name is "--logger" or "-l" && value is not null) loggers.Add(value);
            if (name == "--results-directory") results = value;
        }
        return new(targets, filter, noBuild, noRun, unlike, loggers, results);
    }

    /// <summary>Every top-level dotnet test of the command that runs tests (--list-tests and --help run none).</summary>
    /// <param name="prove">stands in for <see cref="Prove"/> (the replay: a worktree it ran in may be gone).</param>
    public static List<TestCall> TestCalls(string command, Shell shell, string? cwd, Func<string, Shell, string?, Proved>? prove = null) =>
        TestCalls(command, shell, cwd, Pieces(command, shell), prove);

    /// <summary>The tree and the one project a dotnet test runs, or why they are not proved.</summary>
    public readonly record struct Proved(string? Top, string? Repo, string? Project, string? Dir, string? Why);

    private static List<TestCall> TestCalls(string command, Shell shell, string? cwd, List<Piece> pieces, Func<string, Shell, string?, Proved>? prove = null)
    {
        var calls = new List<TestCall>();
        string? because = null, env = null, before = null;
        DotnetArgs? built = null;   // what the step before built, when this one runs only if that build ran and passed
        var nest = Nesting(pieces, shell);
        var written = new List<string>();   // files earlier steps write by a whole literal path: harmless outside the tree
        var tests = pieces.Count(p => IsDotnet(p.Head, out var v) && v == "test");
        for (var at = 0; at < pieces.Count; at++)
        {
            var p = pieces[at];
            var text = p.Text.Trim();
            var justBuilt = built;
            if (text.Length > 0) built = null;
            string? own = null, ownEnv = null;
            void Set(string name, string value, bool exported)
            {
                if (name.Equals(RunBecauseVar, StringComparison.OrdinalIgnoreCase)) own = value;
                else if (!name.Equals("FULL_SUITE", StringComparison.OrdinalIgnoreCase) && exported) ownEnv ??= name;
            }
            var isDotnet = IsDotnet(p.Head, out var verb);
            if (shell == Shell.PowerShell)
            {
                if (AssignedPs.Match(text) is { Success: true } ps) { Set(ps.Groups["n"].Value, ps.Groups["v"].Value, true); (because, env) = (own ?? because, ownEnv ?? env); continue; }
                if (Regex.IsMatch(text, @"\A\$\w+\s*=", RegexOptions.None, Rx) && !WritesFile.IsMatch(Blank(text, shell))) continue;
            }
            var rest = text;
            var any = false;
            while (shell == Shell.Bash && Assigned.Match(rest) is { Success: true } a)
            {
                any = true;
                var next = rest[a.Length..].TrimStart();
                // in front of a program it is that program's environment; alone it is a shell variable, the environment's only when
                // exported or already in it
                Set(a.Groups["n"].Value, a.Groups["v"].Value, next.Length > 0 || rest.StartsWith("export", StringComparison.Ordinal)
                    || Environment.GetEnvironmentVariable(a.Groups["n"].Value) is not null);
                rest = next;
            }
            // behind a condition's word, env or timeout (`then X=1 dotnet test`, `env X=1 dotnet test`) it is that program's environment too
            if (isDotnet)
                foreach (Match a in InFrontOf.Matches(text[..Math.Max(0, text.Length - p.Head.Length)])) Set(a.Groups["n"].Value, a.Groups["v"].Value, true);
            if (any && rest.Length == 0) { (because, env) = (own ?? because, ownEnv ?? env); continue; }
            if (!isDotnet)
            {
                var step = Head(FlowWord.Replace(p.Head, ""));
                // echo "$(date)" > F: the pieces split at the ( ), and what follows is the tail of the step before, its string closed
                if (at > 0 && pieces[at - 1].After == ")" && step.StartsWith('"')) step = "echo " + step[1..];
                if (step.Length == 0) continue;
                var steps = Blank(step, shell);
                if (!HarmlessStep.IsMatch(step)) before ??= FirstWords(step);
                else if (WritesFile.Matches(steps) is { Count: > 0 } w)
                    foreach (Match x in w)
                        if (WrittenTo.Match(step, x.Index) is { Success: true } to && Path.IsPathFullyQualified(Win(to.Groups["f"].Value))) written.Add(Path.GetFullPath(Win(to.Groups["f"].Value)));
                        else before ??= FirstWords(step);
                continue;
            }
            var words = Words(p.Head, shell);
            var args = ReadArgs(words.Skip(2).ToList());
            if (verb == "build") { built = !args.NoRun && !FlowWord.IsMatch(text) && ProvedByAnd(pieces, at) ? args : null; if (args.Unlike is not null) before ??= "a build with " + args.Unlike; continue; }
            if (verb != "test") { before ??= "dotnet " + verb; continue; }
            if (args.NoRun) continue;
            var why = (ownEnv ?? env) is { } name1 ? $"the environment variable {name1} is set" : args.Unlike;
            why ??= before is not null ? $"an earlier step could change the tree ({before})" : null;
            why ??= nest[at].Loops > 0 ? "it runs in a loop" : null;
            why ??= tests > 1 ? "the command holds more than one dotnet test" : null;
            why ??= args.NoBuild && !(justBuilt is not null && justBuilt.Targets.SequenceEqual(args.Targets)) ? "--no-build: the binaries may be another commit's" : null;
            why ??= args.Filter is { } f && (f.Length == 0 || f.IndexOfAny(new[] { '$', '`', '%' }) >= 0) ? "the filter holds a variable" : null;
            string? top = null, repo = null, project = null, projectDir = null;
            var proved = why is null ? Plain(command, pieces, at, nest) : null;
            if (why is null && proved is null) why = "its folder is set inside a condition, a loop or a group";
            if (proved is not null) (top, repo, project, projectDir, why) = (prove ?? Prove)(proved, shell, cwd);
            // a target that is not there is passed over by the proof, which then takes the folder's own project
            if (project is not null && args.Targets is [{ } target] && target.TrimEnd('/', '\\') is not ("." or "..")
                && Path.GetFileName(target.Replace('\\', '/').TrimEnd('/')) is var leaf && !leaf.Equals(Path.GetFileName(projectDir), StringComparison.OrdinalIgnoreCase)
                && !(leaf.EndsWith("proj", StringComparison.OrdinalIgnoreCase) && Path.GetFileNameWithoutExtension(leaf).Equals(project, StringComparison.OrdinalIgnoreCase))) why ??= $"its project is not proved: {leaf} is not {project}";
            if (top is not null && written.FirstOrDefault(f => Own.Norm(f).StartsWith(Own.Norm(top).TrimEnd('/') + "/", StringComparison.Ordinal)) is { } inside) why ??= $"an earlier step writes {Path.GetFileName(inside)} in the tree";
            calls.Add(new TestCall(p.Head, top, repo, project, projectDir, args.Filter, args.Filter is null, own ?? because, why,
                args.Loggers.Where(l => l.StartsWith("trx", StringComparison.OrdinalIgnoreCase)).ToList(), args.ResultsDir));
        }
        return calls;
    }

    /// <summary>Per piece, how many loops and how many groups (loops, conditions, ( ) and { }) are open around it.</summary>
    private static List<(int Loops, int Groups)> Nesting(List<Piece> pieces, Shell shell)
    {
        var nest = new List<(int, int)>();
        int loops = 0, conditions = 0, marks = 0;
        var psLoop = false;
        for (var i = 0; i < pieces.Count; i++)
        {
            var t = pieces[i].Text.TrimStart();
            if (shell == Shell.Bash)
            {
                if (Regex.IsMatch(t, @"\Ado(?:\s|\z)", RegexOptions.None, Rx)) loops++;
                if (Regex.IsMatch(t, @"\Adone\b", RegexOptions.None, Rx)) loops = Math.Max(0, loops - 1);
                if (Regex.IsMatch(t, @"\A(?:if|case)\s", RegexOptions.None, Rx)) conditions++;
                if (Regex.IsMatch(t, @"\A(?:fi|esac)\b", RegexOptions.None, Rx)) conditions = Math.Max(0, conditions - 1);
            }
            else psLoop |= LoopStep.IsMatch(t);
            nest.Add((shell == Shell.Bash ? loops : psLoop && marks > 0 ? 1 : LoopStep.IsMatch(t) ? 1 : 0, loops + conditions + marks));
            if (pieces[i].After is "(" or "{") marks++;
            if (pieces[i].After is ")" or "}") marks = Math.Max(0, marks - 1);
        }
        return nest;
    }

    /// <summary>The command its folder is proved from: the command itself, or - when it holds a loop or a condition, which
    /// <see cref="SourceResolver"/> does not follow - its folder changes and the test alone (every other earlier step has been read as one
    /// that changes no folder and no file). Null when a folder change is inside a group or may not have run.</summary>
    private static string? Plain(string command, List<Piece> pieces, int at, List<(int Loops, int Groups)> nest)
    {
        if (!pieces.Take(at).Any(p => FlowStart.IsMatch(p.Text))) return command;
        var steps = new List<string>();
        var sure = true;   // nothing before this step but folder changes, assignments and set, so && cannot have skipped it
        for (var k = 0; k < at; k++)
        {
            var head = pieces[k].Head;
            if (Regex.IsMatch(FlowWord.Replace(head, ""), @"\A(?:cd|pushd|popd|chdir|sl|Set-Location|Push-Location|Pop-Location)\b", I, Rx))
            {
                if (nest[k].Groups > 0 || FlowWord.IsMatch(head) || k > 0 && !(pieces[k - 1].After is ";" or "\n" || pieces[k - 1].After == "&&" && sure)) return null;
                steps.Add(head);
            }
            else if (head.Length > 0 && !Regex.IsMatch(head, @"\A(?:set|export)\b", RegexOptions.None, Rx)) sure = false;
        }
        steps.Add(pieces[at].Head);
        return string.Join(" && ", steps);
    }

    /// <summary>Whether what follows step <paramref name="at"/> runs only when that step ran and passed: joined to it by &amp;&amp;, and every
    /// joiner before it back to the start, a ; or a newline is &amp;&amp; too (`true || build &amp;&amp; test` tests without building).</summary>
    private static bool ProvedByAnd(List<Piece> pieces, int at)
    {
        if (pieces[at].After != "&&") return false;
        var k = at - 1;
        while (k >= 0 && pieces[k].After == "&&") k--;
        return k < 0 || pieces[k].After is ";" or "\n";
    }

    private static string FirstWords(string s)
    {
        var t = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(3));
        return t.Length > 60 ? t[..60] : t;
    }

    /// <summary>The step with its quoted text blanked, so a '&gt;' in a string is not a redirection.</summary>
    private static string Blank(string s, Shell shell)
    {
        var single = SingleQuoted(s, shell);
        var dq = DoubleQuoted(s);
        return new string(s.Select((ch, i) => single[i] || dq[i] ? 'x' : ch).ToArray());
    }

    /// <summary>The tree and the one project a command's dotnet test runs, proved as a captured run's source is
    /// (<see cref="SourceResolver"/>): the folder walked from the hook's cwd, the project file named or the only one in the folder.</summary>
    private static Proved Prove(string command, Shell shell, string? cwd)
    {
        static Proved No(string why) => new(null, null, null, null, why);
        if (ToolClassifier.Classify(command, "", 0) is not { Kind: "test" } t) return No("the command is not read as a test run");
        var source = SourceResolver.Resolve(command, shell == Shell.PowerShell ? "powershell" : "bash", cwd, t, SourceResolver.Probe.Real);
        if (source.Path is not { } path) return No("its folder or project is not proved: " + source.Why);
        try
        {
            if (Directory.Exists(path))
            {
                var found = Directory.EnumerateFiles(path).Where(SourceResolver.IsProjectFile).ToList();
                if (found.Count != 1) return No($"{found.Count} project files in {path}");
                path = found[0];
            }
            if (!path.EndsWith("proj", StringComparison.OrdinalIgnoreCase)) return No("a solution, not one project");
            var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
            if (GitRoot(dir) is not { } top || Git.ModuleOf(top) is not { } repo) return No("it is in no git tree");
            return new(top, repo, Path.GetFileNameWithoutExtension(path), dir, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return No(e.GetType().Name); }
    }

    // ---- the rule ------------------------------------------------------------------------------------------------------------

    public const string AppSuiteReason =
        "A run of a whole test project with no --filter, and no question stated. A whole run holds the build lock for minutes: say which " +
        "question it answers that no finished run of this code answers, in front of it, at least 5 words: " + RunBecauseVar + "=\"<the question>\" " +
        "dotnet test ... (PowerShell: $env:" + RunBecauseVar + "='<the question>'; dotnet test ...). FULL_SUITE=1 passes too. For one area run its " +
        "classes: --filter \"FullyQualifiedName~<class>\" is never asked. Add --logger \"trx;LogFileName=<a name of its own>.trx\", so the result is stored and nobody runs it again.";

    /// <summary>The run gate (see the header above; the old App-suite rule of 14 Dec, widened to every test project on 27 Dec: its --logger,
    /// --results-directory and kept-output ways through are gone, since a kept result still answers no question; FULL_SUITE=1 stays).
    /// Answered first, so one command meets one refusal, and the variable that lifts it lifts both.</summary>
    internal static Refusal? AppSuite(string command, Shell shell, List<Piece> pieces, Context ctx)
    {
        if (!pieces.Any(p => IsDotnet(p.Head, out var v) && v == "test")) return null;
        var calls = TestCalls(command, shell, ctx.Cwd, pieces);
        if (ctx.Gate is { } gate && calls is [{ Unmatched: null } one] && gate.Answered(one) is { } run)
            return new Refusal(AnsweredRule, $"{AnsweredRule}: brain.TestRun {run.Id}, {run.RecordedAtUtc.ToLocalTime():d MMM HH:mm}, {run.Passed} of {run.Results} passed, " +
                $"{run.Failed} failed - {run.Repo} {run.Sha[..9]}, {run.Project}, {(run.Filter is null ? "no filter" : "filter " + Clip160(run.Filter))}, clean tree, the same code now. " +
                $"Read that result: {run.TrxPath}. If it must run again, name it and say why, at least {RunBecauseWords} words, in front: {RunBecauseVar}=\"run {run.Id}: <why again>\" (logged).", one.Text);
        if (Regex.IsMatch(command, @"\bFULL_SUITE=1\b|\$env:FULL_SUITE\s*=\s*['""]?1\b", I, Rx)) return null;
        return calls.FirstOrDefault(c => c.Whole && !c.Stated) is { } asked ? Refuse(AppSuiteReason, asked.Text) : null;
    }
}

/// <summary>A tree as git status reports it: HEAD, and what differs from it (untracked files count: they are compiled and read too; a
/// TestResults folder and a *.trx do not, they are a run's own output). Null head = no commit.</summary>
public sealed record TreeState(string Head, IReadOnlyList<string> Changes)
{
    public bool Clean => Changes.Count == 0;

    private static readonly Regex Output = new(@"(?:\A|/)TestResults/|\.trx""?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>One git process; null when git cannot read the tree.</summary>
    public static TreeState? Read(string dir)
    {
        var r = Git.Exec(dir, TimeSpan.FromSeconds(3), "--no-optional-locks", "status", "--porcelain=v2", "--branch", "--untracked-files=normal");
        return r.Ok ? Parse(r.Stdout!) : null;
    }

    internal static TreeState? Parse(string text)
    {
        string? head = null;
        var changes = new List<string>();
        foreach (var l in text.Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Length > 0))
        {
            if (l.StartsWith("# branch.oid ", StringComparison.Ordinal)) head = l["# branch.oid ".Length..].Trim();
            else if (l[0] != '#' && !(l[0] == '?' && Output.IsMatch(l[2..]))) changes.Add(l);
        }
        return head is { Length: 40 } ? new TreeState(head, changes) : null;
    }
}

/// <summary>What the run gate reads outside the command, once per call and within <see cref="Limit"/>: the tree (<see cref="TreeState"/>) and the
/// store. Whatever cannot be read lets the run go ahead and says so in <see cref="Note"/>.</summary>
/// <param name="stored">the newest COMPLETE stored run of a repo, commit, project and filter, or null.</param>
public sealed class RunGate(Func<string, TreeState?> tree, Func<string, string, string, string?, RecordedTestRun?> stored, TimeSpan? limit = null)
{
    /// <summary>Its own limit inside kor enforce's 15 s: one git status and one indexed read.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(4);

    /// <summary>The tree as the run finds it: kept with the run's record, so its result is stored only when the tree is the same after.</summary>
    public TreeState? Before { get; private set; }

    /// <summary>What the session is told when the store could not be asked.</summary>
    public string? Note { get; private set; }

    /// <summary>The stated reason that let an already answered run go ahead (to be logged), or null.</summary>
    public string? Again { get; private set; }

    internal RecordedTestRun? Answered(BashGuard.TestCall c)
    {
        var work = Task.Run(() =>
        {
            var t = tree(c.Top!) ?? throw new InvalidOperationException($"git could not read {c.Top}");
            Before = t;
            if (t.Clean && c.Whole && c.TrxNames.Count == 0) Note = "run gate: this whole run writes no TRX file, so its result is not stored and the next session cannot reuse it: add --logger \"trx;LogFileName=<a name of its own>.trx\".";
            return t.Clean ? stored(c.Repo!, t.Head, c.Project!, c.Filter) : null;
        });
        RecordedTestRun? run;
        try
        {
            if (!work.Wait(limit ?? Limit)) throw new TimeoutException($"no answer in {(limit ?? Limit).TotalSeconds:0} s");
            run = work.Result;
        }
        catch (Exception e)
        {
            var why = e is AggregateException { InnerException: { } inner } ? inner : e;
            Note = $"run gate: COULD NOT CHECK whether this run already has a stored result ({why.GetType().Name}: {SecretGuard.Mask(why.Message)!.ReplaceLineEndings(" ")}); it goes ahead unchecked.";
            return null;
        }
        if (run is null) return null;
        if (c.Stated && Regex.IsMatch(c.Because!, $@"(?<!\d){run.Id}(?!\d)", RegexOptions.None, TimeSpan.FromSeconds(1)))
        {
            Again = $"run {run.Id} again: {c.Because}";
            return null;
        }
        return run;
    }
}
