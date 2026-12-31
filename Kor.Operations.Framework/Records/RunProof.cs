using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Proof;

namespace Kor.Operations.Framework.Records;

/// <summary>
/// The one check between a finished test run and brain.TestRun (<see cref="TestRunIssues.Store"/>; lead's order 27 Dec, office rule 11).
/// THE CLASS: a result stored against code it did not run. Reviews 7343-7347 found two ways in (another commit's binaries under
/// --no-build; a stopped run given the next run's TRX); this holds the property instead of the ways. Stored only when ALL is shown:
/// <list type="number">
/// <item>THE FILE IS THE RUN'S: the command's output or its LogFileName names it (<see cref="TestRunIssues.TrxOf"/>), and the times
/// inside it start and finish within the command - after it was let through, before the next dotnet run in that tree and before now.</item>
/// <item>THE CODE IS THE COMMIT'S: the one test binary the TRX names is this project's, in this tree, and it and every project it
/// references (followed through the csproj files, each by the binary its AssemblyName names) carry this commit in their version
/// (the SDK writes 1.0.0+sha) and were last written before the tests started.</item>
/// <item>THE TREE STOOD STILL: clean before (kept by kor enforce) and clean now, at the same HEAD.</item>
/// </list>
/// What cannot be read or shown is not stored, and the reason is said; an AssemblyName that is conditional, computed or given twice
/// counts as not read. So a project that writes no commit into its version
/// (GenerateAssemblyInfo false: Kor.Operations.App and every test of it) is never stored by itself: kor testrun record, by hand.
/// DOES NOT COVER: a binary built from uncommitted edits at this same commit whose files were put back with their OLD times (the build
/// sees nothing newer, and the version is the commit's); a tree changed and put back while the tests ran; a file git ignores, a share, a
/// database or an environment the tests read; a reference or an AssemblyName given by a props file or a package. SAME-CLASS MISS: a script inside the
/// command's own time that runs other tests of the same project into the same LogFileName.
/// </summary>
public static class RunProof
{
    private static readonly Regex Version = new(@"\+(?<sha>[0-9a-f]{40})(?:\W|\z)", RegexOptions.CultureInvariant);

    /// <summary>The version text of a built binary, read without loading it.</summary>
    public static string? VersionOf(string file) => FileVersionInfo.GetVersionInfo(file).ProductVersion;

    /// <summary>Why this result is not shown to be this commit's, or null: it is.</summary>
    public static string? Missing(RunRecords.Kept run, TestCall call, string? trx, TreeState? after, Func<string, string?> versionOf, DateTimeOffset now)
    {
        if (!run.Clean) return "the tree was not clean before the run";
        if (trx is null) return "no TRX file is shown to be this command's (--logger \"trx;LogFileName=<a name of its own>.trx\")";
        if (after is null) return "git could not read the tree after the run";
        if (after.Head != run.Head) return "the commit changed while it ran";
        if (!after.Clean) return "the tree changed while it ran";
        var r = TestDiff.ReadTrx(trx);
        if (r.Start is not { } start || r.Finish is not { } finish) return "the TRX does not say when it started and finished";
        if (start < run.Started) return "the TRX started before the command";
        if (finish < start || finish > now) return "the TRX finished outside the command";
        if (run.Until is { } next && finish > next) return "the TRX finished after the next run in this tree was let through: it is that run's";
        if (r.Binary is not { } binary) return "the TRX names no one test binary";
        if (!string.Equals(r.Project, call.Project, StringComparison.OrdinalIgnoreCase)) return $"the TRX is of {r.Project}, the command of {call.Project}";
        if (!Path.GetFullPath(binary).StartsWith(Path.GetFullPath(call.ProjectDir!).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return $"the TRX's binary is not in this tree: {binary}";
        var csproj = Directory.EnumerateFiles(call.ProjectDir!, "*proj").FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(call.Project, StringComparison.OrdinalIgnoreCase));
        if (csproj is null) return "its project file is gone";
        if (Projects(csproj, out var unread) is not { } names) return unread;
        if (!names[0].Equals(Path.GetFileNameWithoutExtension(binary), StringComparison.OrdinalIgnoreCase)) return $"the TRX's binary is not the one {call.Project} builds ({names[0]}.dll)";
        foreach (var name in names)
        {
            var file = Path.Combine(Path.GetDirectoryName(binary)!, name + ".dll");
            if (!File.Exists(file)) return $"{name} has no binary beside the tests";
            if (File.GetLastWriteTimeUtc(file) > start.UtcDateTime) return $"{Path.GetFileName(file)} was built after the tests started";
            if (Version.Match(versionOf(file) ?? "") is not { Success: true } v) return $"{Path.GetFileName(file)} does not say which commit it was built from";
            if (v.Groups["sha"].Value != run.Head) return $"{Path.GetFileName(file)} was built from {v.Groups["sha"].Value[..9]}, not {run.Head[..9]}";
        }
        return null;
    }

    /// <summary>The binary names of the project and all it references; null, and why, when a reference is not a plain path to a file
    /// that is there, a binary's name cannot be read, or two projects build the same one.</summary>
    private static List<string>? Projects(string csproj, out string? unread)
    {
        unread = null;
        var names = new List<string>();   // the project's own first
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var next = new Queue<string>(new[] { Path.GetFullPath(csproj) });
        while (next.Count > 0)
        {
            var file = next.Dequeue();
            if (!seen.Add(file)) continue;
            var project = XDocument.Load(file);
            if (BinaryName(project, file) is not { } name) { unread = $"the AssemblyName in {Path.GetFileName(file)} cannot be read"; return null; }
            if (names.Contains(name, StringComparer.OrdinalIgnoreCase)) { unread = $"two projects build {name}.dll"; return null; }
            names.Add(name);
            foreach (var include in project.Descendants().Where(e => e.Name.LocalName == "ProjectReference").Select(e => (string?)e.Attribute("Include")).OfType<string>())
            {
                var to = include.IndexOfAny(new[] { '$', '*', ';', '@', '%' }) >= 0 ? null : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, include));
                if (to is null || !File.Exists(to)) { unread = $"a project reference cannot be followed: {include}"; return null; }
                next.Enqueue(to);
            }
        }
        return names;
    }

    private static readonly Regex PlainName = new(@"\A[\w.-]+\z", RegexOptions.CultureInvariant);

    /// <summary>The name of the binary a project builds: its one plain AssemblyName, or the project file's own name when it gives none.
    /// Null when it is given twice, has a condition (its own, or that of what holds it) or is not a plain name.</summary>
    private static string? BinaryName(XDocument project, string file)
    {
        var given = project.Descendants().Where(e => e.Name.LocalName.Equals("AssemblyName", StringComparison.OrdinalIgnoreCase)).ToList();
        if (given.Count == 0) return Path.GetFileNameWithoutExtension(file);
        if (given.Count > 1 || given[0].HasAttributes || given[0].HasElements) return null;
        var held = given[0].Parent;
        if (held is null || held.Name.LocalName != "PropertyGroup" || held.HasAttributes || held.Parent != project.Root) return null;
        var name = given[0].Value.Trim();
        return PlainName.IsMatch(name) ? name : null;
    }

    // ---- reading a dotnet test off its command (what the store matches a result by) ----------------------------------------

    private static readonly TimeSpan Rx = TimeSpan.FromSeconds(1);
    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>One top-level dotnet test of a command.</summary>
    /// <param name="Top">the git root of the tree it runs in (a worktree's own), when the command proves it.</param>
    /// <param name="Repo">the name results are stored under: the main checkout's, for a worktree too.</param>
    /// <param name="Unmatched">why its result cannot be stored as a plain run of one project at one commit, or null: an environment
    /// variable set in front, an option the store cannot tell apart (a configuration other than Debug, a property, a framework, runtime or
    /// settings file, --no-build unless a build of the same project stands right before it and must have passed), an earlier step that
    /// could change the tree, more than one dotnet test, a project or folder the command does not prove, a loop, a variable in the
    /// filter. DOES NOT SEE: a script, bash -c or make step that starts tests inside itself; an environment the session itself was
    /// started with. SAME-CLASS MISS: one filter written two ways ("A|B" and "B|A") counts as two runs.</param>
    public sealed record TestCall(string Text, string? Top, string? Repo, string? Project, string? ProjectDir, string? Filter,
                                  string? Unmatched, IReadOnlyList<string> TrxNames, string? ResultsDir);

    private static readonly Regex DotnetCall = new(@"\A[""']?(?:[^\s""']*[\\/])?dotnet(?:\.exe)?[""']?\s+(?<verb>build|test|publish)\b", I, Rx);

    /// <summary>Whether the command runs a dotnet build/test/publish in command position.</summary>
    public static bool RunsDotnet(string command, Shell shell) => BashGuard.Pieces(command, shell).Any(p => IsDotnet(p.Head, out _));

    internal static bool IsDotnet(string head, out string verb)
    {
        var m = DotnetCall.Match(head);
        verb = m.Success ? m.Groups["verb"].Value.ToLowerInvariant() : "";
        return m.Success;
    }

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

    /// <summary>The tree and the one project a dotnet test runs, or why they are not proved.</summary>
    private readonly record struct Proved(string? Top, string? Repo, string? Project, string? Dir, string? Why);

    /// <summary>Every top-level dotnet test of the command that runs tests (--list-tests and --help run none).</summary>
    public static List<TestCall> TestCalls(string command, Shell shell, string? cwd)
    {
        var pieces = BashGuard.Pieces(command, shell);
        var calls = new List<TestCall>();
        string? env = null, before = null;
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
            string? ownEnv = null;
            var isDotnet = IsDotnet(p.Head, out var verb);
            if (shell == Shell.PowerShell)
            {
                if (AssignedPs.Match(text) is { Success: true } ps) { env = ps.Groups["n"].Value; continue; }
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
                if (next.Length > 0 || rest.StartsWith("export", StringComparison.Ordinal)
                    || Environment.GetEnvironmentVariable(a.Groups["n"].Value) is not null) ownEnv ??= a.Groups["n"].Value;
                rest = next;
            }
            // behind a condition's word, env or timeout (`then X=1 dotnet test`, `env X=1 dotnet test`) it is that program's environment too
            if (isDotnet)
                foreach (Match a in InFrontOf.Matches(text[..Math.Max(0, text.Length - p.Head.Length)])) ownEnv ??= a.Groups["n"].Value;
            if (any && rest.Length == 0) { env = ownEnv ?? env; continue; }
            if (!isDotnet)
            {
                var step = BashGuard.Head(FlowWord.Replace(p.Head, ""));
                // echo "$(date)" > F: the pieces split at the ( ), and what follows is the tail of the step before, its string closed
                if (at > 0 && pieces[at - 1].After == ")" && step.StartsWith('"')) step = "echo " + step[1..];
                if (step.Length == 0) continue;
                var steps = Blank(step, shell);
                if (!HarmlessStep.IsMatch(step)) before ??= FirstWords(step);
                else if (WritesFile.Matches(steps) is { Count: > 0 } w)
                    foreach (Match x in w)
                        if (WrittenTo.Match(step, x.Index) is { Success: true } to && Path.IsPathFullyQualified(BashGuard.Win(to.Groups["f"].Value))) written.Add(Path.GetFullPath(BashGuard.Win(to.Groups["f"].Value)));
                        else before ??= FirstWords(step);
                continue;
            }
            var words = BashGuard.Words(p.Head, shell);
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
            if (proved is not null) (top, repo, project, projectDir, why) = Prove(proved, shell, cwd);
            // a target that is not there is passed over by the proof, which then takes the folder's own project
            if (project is not null && args.Targets is [{ } target] && target.TrimEnd('/', '\\') is not ("." or "..")
                && Path.GetFileName(target.Replace('\\', '/').TrimEnd('/')) is var leaf && !leaf.Equals(Path.GetFileName(projectDir), StringComparison.OrdinalIgnoreCase)
                && !(leaf.EndsWith("proj", StringComparison.OrdinalIgnoreCase) && Path.GetFileNameWithoutExtension(leaf).Equals(project, StringComparison.OrdinalIgnoreCase))) why ??= $"its project is not proved: {leaf} is not {project}";
            if (top is not null && written.FirstOrDefault(f => BashGuard.Own.Norm(f).StartsWith(BashGuard.Own.Norm(top).TrimEnd('/') + "/", StringComparison.Ordinal)) is { } inside) why ??= $"an earlier step writes {Path.GetFileName(inside)} in the tree";
            calls.Add(new TestCall(p.Head, top, repo, project, projectDir, args.Filter, why,
                args.Loggers.Where(l => l.StartsWith("trx", StringComparison.OrdinalIgnoreCase)).ToList(), args.ResultsDir));
        }
        return calls;
    }

    /// <summary>Per piece, how many loops and how many groups (loops, conditions, ( ) and { }) are open around it.</summary>
    private static List<(int Loops, int Groups)> Nesting(List<BashGuard.Piece> pieces, Shell shell)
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
    private static string? Plain(string command, List<BashGuard.Piece> pieces, int at, List<(int Loops, int Groups)> nest)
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
    private static bool ProvedByAnd(List<BashGuard.Piece> pieces, int at)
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
            if (BashGuard.GitRoot(dir) is not { } top || Git.ModuleOf(top) is not { } repo) return No("it is in no git tree");
            return new(top, repo, Path.GetFileNameWithoutExtension(path), dir, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return No(e.GetType().Name); }
    }

    /// <summary>Per character: inside a single-quoted string (bash '...' or PowerShell '...').</summary>
    private static bool[] SingleQuoted(string s, Shell shell)
    {
        var mask = new bool[s.Length];
        char q = '\0';
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (q == '\0')
            {
                if (shell == Shell.Bash && ch == '\\') { i++; continue; }
                if (shell == Shell.PowerShell && ch == '`') { i++; continue; }
                if (ch is '\'' or '"') q = ch;
                continue;
            }
            if (q == '\'') { if (ch == '\'') q = '\0'; else mask[i] = true; continue; }
            if (shell == Shell.Bash && ch == '\\') { i++; continue; }
            if (shell == Shell.PowerShell && ch == '`') { i++; continue; }
            if (ch == '"') q = '\0';
        }
        return mask;
    }

    private static bool[] DoubleQuoted(string s)
    {
        var mask = new bool[s.Length];
        char q = '\0';
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (q == '\0') { if (ch == '\\') { i++; continue; } if (ch is '\'' or '"') q = ch; continue; }
            if (q == '\'') { if (ch == '\'') q = '\0'; continue; }
            if (ch == '\\') { mask[i] = true; if (i + 1 < s.Length) mask[++i] = true; continue; }
            if (ch == '"') q = '\0'; else mask[i] = true;
        }
        return mask;
    }

    private static readonly Regex LeadingCd = new(@"\A\s*(?:cd|Set-Location|sl|pushd)\s+(?:-Path\s+)?(?:""([^""]+)""|'([^']+)'|([^\s;&]+))\s*(?:&&|;)", I, Rx);
    private static readonly Regex BuildPath = new(@"dotnet(?:\.exe)?\s+(?:build|test|publish)\s+(?:""([^""]+)""|'([^']+)'|([^\s;&|-][^\s;&|]*))", I, Rx);

    /// <summary>The git root (lower case, backslashes) of the tree this build is FOR.</summary>
    internal static string? BuildRoot(string command, Shell shell, string? cwd)
    {
        var cmd = LiteralBuildPaths(command);
        var b = cwd ?? Environment.CurrentDirectory;
        if (LeadingCd.Match(cmd) is { Success: true } cd) b = BashGuard.Combine(b, BashGuard.Win(First(cd)));
        if (BuildPath.Match(cmd) is { Success: true } m)
        {
            var p = BashGuard.Win(First(m));
            return LowerRoot(BashGuard.Combine(b, p)) ?? LowerRoot(b);
        }
        return LowerRoot(b);
    }

    private static string First(Match m) => m.Groups.Values.Skip(1).First(g => g.Success).Value;

    private static string? LowerRoot(string p) => BashGuard.GitRoot(p)?.ToLowerInvariant().Replace('/', '\\').TrimEnd('\\');

    /// <summary>Leading PowerShell literal path assignments ($op = "C:\x";) substituted into double-quoted text (6 Nov L1216).</summary>
    private static string LiteralBuildPaths(string cmd)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var rest = cmd;
        var assignment = new Regex(@"\A\s*\$([\w]+)\s*=\s*([""'])(.*?)\2\s*;", RegexOptions.Singleline, Rx);
        Match m;
        while ((m = assignment.Match(rest)).Success)
        {
            var value = m.Groups[3].Value;
            if (!value.Any(c => c is '$' or '`' or '\r' or '\n') && Path.IsPathFullyQualified(BashGuard.Win(value))) values[m.Groups[1].Value] = value;
            else values.Remove(m.Groups[1].Value);
            rest = rest[m.Length..];
        }
        return Regex.Replace(rest, @"""[^""\n]*""", q => Regex.Replace(q.Value, @"\$(\w+)", v => values.TryGetValue(v.Groups[1].Value, out var x) ? x : v.Value, RegexOptions.None, Rx), RegexOptions.None, Rx);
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

/// <summary>
/// The test runs whose result may be stored, one small JSON file each under %LOCALAPPDATA%\KOR\runs: written by kor enforce when it lets a
/// dotnet test through (<see cref="Remember"/>: the whole command, its session, and the tree as it stood before), read by capture-tool
/// after it (<see cref="Waiting"/>, <see cref="TestRunIssues.Store"/>). It refuses nothing and is no lock. A record lives 24 hours. Every
/// file fault is silent: a lost record is a result not stored.
/// </summary>
public static class RunRecords
{
    /// <summary>A test run whose result may still be stored: its call, and the tree it started from.</summary>
    public sealed record Kept(string Path, string ToolUseId, string Tool, string Command, string? Cwd, string Head, bool Clean, DateTimeOffset Started, bool Background, string? Trx, DateTimeOffset? Until = null)
    {
        /// <summary>How often a store is tried; a share that is down must not cost every later command its time.</summary>
        public const int Tries = 3;
        private string Taken => Path + TakenSuffix;

        /// <summary>Takes the record for this process: false when another has it. Each claim counts as a try, written before the store
        /// starts, so one cut off by the hook's time limit counts too.</summary>
        public bool Claim()
        {
            // its time first: a move keeps the old one, and an old claim is taken for one that was cut off
            try { File.SetLastWriteTimeUtc(Path, DateTime.UtcNow); File.Move(Path, Taken); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
            Change(Taken, r => r["tries"] = Tried(r) + 1);
            return true;
        }

        /// <summary>The claimed record goes: its run is stored, or never will be.</summary>
        public void Done()
        {
            try { File.Delete(Taken); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        /// <summary>The store failed on something outside the run (the share, the database): put back, for the session's next command.</summary>
        public void Release(string? trx)
        {
            Change(Taken, r => { r["background"] = true; r["trx"] = trx; });
            try { File.Move(Taken, Path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        /// <summary>A command started in the foreground went to the background: it ends later.</summary>
        public void WentToBackground() => Change(Path, r => r["background"] = true);

        private static void Change(string path, Action<JsonObject> change)
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject r) return;
                change(r);
                Write(path, r);
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        }
    }

    private static string? Folder(string? dir) =>
        dir ?? (Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } local ? Path.Combine(local, "KOR", "runs") : null);

    /// <summary>Remembers a dotnet build/test/publish let through: every earlier test run in its tree gets this moment as its end (a TRX
    /// written from now on is not shown to be that run's), and a test run whose tree was read gets a record of its own.</summary>
    /// <param name="before">the tree the one matched dotnet test starts from; null = nothing of this command is stored.</param>
    public static void Remember(string command, Shell shell, string? cwd, string? session, bool background, string? toolUseId, TreeState? before, string? dir = null, DateTimeOffset? now = null)
    {
        var root = RunProof.BuildRoot(command, shell, cwd);
        if (root is null || string.IsNullOrEmpty(session) || (dir = Folder(dir)) is null) return;
        var at = (now ?? DateTimeOffset.UtcNow).ToUnixTimeMilliseconds() / 1000.0;
        EndEarlier(dir, root, at);
        if (string.IsNullOrEmpty(toolUseId) || before is null) return;
        Write(Path.Combine(dir, Guid.NewGuid().ToString("N") + ".json"), new JsonObject
        {
            ["session_id"] = session, ["tree_root"] = root, ["start_folder"] = cwd, ["started_at_utc"] = UtcText(at), ["background"] = background,
            ["tool_use_id"] = toolUseId, ["tool"] = shell == Shell.PowerShell ? "PowerShell" : "Bash", ["whole_command"] = command,
            ["head"] = before.Head, ["clean"] = before.Clean,
        });
    }

    private static void EndEarlier(string dir, string root, double now)
    {
        if (!Directory.Exists(dir)) return;
        foreach (var path in Directory.EnumerateFiles(dir, "*.json").ToList())
            try
            {
                if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject r) continue;
                if (UtcSeconds(Str(r, "started_at_utc")) is { } started && now - started > 86400) { File.Delete(path); continue; }
                if (r["head"] is null || r["next_run_at_utc"] is not null || Str(r, "tree_root") != root) continue;
                r["next_run_at_utc"] = UtcText(now);
                if (File.Exists(path)) Write(path, r);
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
    }

    private const string TakenSuffix = ".taken";
    private static int Tried(JsonObject r) => r["tries"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 0;

    /// <summary>A claim older than any store's time limit is a store that was cut off: its record comes back.</summary>
    private static void TakeBackCutOff(string folder)
    {
        foreach (var taken in Directory.EnumerateFiles(folder, "*.json" + TakenSuffix).ToList())
            try { if (DateTime.UtcNow - File.GetLastWriteTimeUtc(taken) > TimeSpan.FromMinutes(1)) File.Move(taken, taken[..^TakenSuffix.Length]); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The session's kept test runs, running or ended (a session and its helpers share one id).</summary>
    public static List<Kept> Waiting(string? session, string? dir = null)
    {
        var kept = new List<Kept>();
        if (string.IsNullOrEmpty(session) || (dir = Folder(dir)) is null || !Directory.Exists(dir)) return kept;
        TakeBackCutOff(dir);
        foreach (var path in Directory.EnumerateFiles(dir, "*.json"))
            try
            {
                var text = File.ReadAllText(path);
                if (!text.Contains("\"head\"", StringComparison.Ordinal) || JsonNode.Parse(text) is not JsonObject r || Str(r, "session_id") != session) continue;
                if (Str(r, "head") is not { } head || Str(r, "tool_use_id") is not { } id || Str(r, "whole_command") is not { } command || UtcSeconds(Str(r, "started_at_utc")) is not { } at) continue;
                if (Tried(r) >= Kept.Tries) { File.Delete(path); continue; }
                bool B(string n) => r[n] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
                kept.Add(new Kept(path, id, Str(r, "tool") ?? "Bash", command, Str(r, "start_folder"), head, B("clean"), DateTimeOffset.FromUnixTimeMilliseconds((long)(at * 1000)), B("background"), Str(r, "trx"),
                                  UtcSeconds(Str(r, "next_run_at_utc")) is { } next ? DateTimeOffset.FromUnixTimeMilliseconds((long)(next * 1000)) : null));
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return kept;
    }

    private static string? Str(JsonObject o, string n) => o[n] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    internal static double? UtcSeconds(string? value)
    {
        if (value is null || !Regex.IsMatch(value, @"(?:Z|[+-]\d\d:?\d\d)\z")) return null;
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToUnixTimeMilliseconds() / 1000.0 : null;
    }

    internal static string UtcText(double seconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round(seconds * 1000)).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff", CultureInfo.InvariantCulture) + "Z";

    private static bool Write(string path, JsonObject record)
    {
        string? tmp = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            tmp = Path.Combine(Path.GetDirectoryName(path)!, Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(tmp, record.ToJsonString());
            File.Move(tmp, path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        finally
        {
            if (tmp is not null && File.Exists(tmp)) { try { File.Delete(tmp); } catch (IOException) { } }
        }
    }
}
