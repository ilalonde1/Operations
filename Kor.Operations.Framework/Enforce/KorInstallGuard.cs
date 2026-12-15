using System.Diagnostics;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// IAN'S PLAN step 6 (row 9657), Ian's yes 14 Dec (#156027) to "Should kor refuse to install from a copy that's missing the new
/// checks?" kor.exe is every folder's hook and its Python predecessors are deleted, so a kor built without the ported guards
/// removes them everywhere. ORIGINS: Operations release/v38-sd-publishers, 14 Dec (#155889, #155894: the installed kor is not
/// in its history), and 10 Nov (#132295, against #119028: kor installed from an unpushed commit).
///
/// THE RULE: a Bash or PowerShell command that installs kor is refused unless, for the checkout it installs from:
/// (a) HEAD is origin/develop or an ancestor of it, as the local remote-tracking ref has it; (b) the installed kor's commit is
/// HEAD or an ancestor of HEAD - when the installed kor names no commit (it happened once, 30 Nov, #144563) there is nothing to
/// compare, so HEAD must be exactly origin/develop, by that same local ref; a stamp that is there but is no full sha stays refused; (c) no tracked file is modified, and no untracked, non-ignored file is in the projects being
/// built (the SDK compiles an untracked .cs) or is a root file the build reads. Anything unread (no repo, git failing or past
/// <see cref="Limit"/>, an unknown sha, a script path or folder that cannot be resolved, a fault) is refused too.
/// So is an install after one of the git verbs in MovingVerbs (any checkout, any form of the verb) in the SAME command: the guard reads the state before the
/// command runs. No typed lift: Ian can run the script in his own terminal, where no hook runs.
///
/// COVERS (read by <see cref="CoordinatorRoleGuard.ShellWalk"/>, which follows cd, pushd and the command's own variables):
/// running tools/install-kor.ps1 of any checkout (&amp;, ., by path, pwsh or powershell -File or -Command, Start-Process and the
/// other wrappers below, a variable assigned in the same command); dotnet publish, build or msbuild with its output in
/// C:\KOR-Operations\kor; a copy, move or rename whose destination is in that folder, refused outright (the script is the only
/// way in). The same three inside a shell script the command runs, as far as CommandSegments reads it.
/// PASSES: text that only names the script (cat, grep, git, an edit, a commit message, a heredoc body, a quoted string).
///
/// DOES NOT COVER: a program that itself calls the installer (python, node, a C# tool; a shell script past CommandSegments'
/// depth, size or file limits); a person's own terminal; the personal folders, whose kor line runs --only bash,sql-schema,asked;
/// a stale or hand-moved origin/develop ref (no fetch is made); an ignored file the build compiles; a file edited earlier in the
/// same command by something other than git; a script fed to a shell on stdin; a redirect, tee or [IO.File]::Copy into the kor folder; a UNC path to it.
/// SAME-CLASS FAULT IT WOULD MISS: a commit ON develop that drops a ported guard - it is clean, pushed and newer, so it installs.
/// </summary>
public static class KorInstallGuard
{
    public const string GuardName = "kor-install";
    /// <summary>The kor enforce --only name that runs this guard alone (the replay).</summary>
    public const string OnlyName = "kor-install";
    public const string InstallFolder = "C:/KOR-Operations/kor";
    public const string Develop = "refs/remotes/origin/develop";
    /// <summary>All the git reads of one command together. The kor enforce hook is killed (and so allows) at 15 s, the lowest
    /// timeout in the folders' settings.json (14 Dec); this leaves room for kor to start and to log the refusal.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(6);

    private const string Project = "Kor.Operations.Framework.Cli";
    private const string Remedy = "Install from a clean worktree at origin/develop (git fetch origin first); undo a bad change by a revert commit on develop and install that.";

    /// <summary>Rule is the short name that is logged; Why is what failed, for this checkout.</summary>
    public sealed record Refusal(string Rule, string Why);

    private static readonly RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex Script = new(@"(?<![\w.-])install-kor\.ps1\z", Opt);
    private static readonly Regex Named = new(@"(?<![\w.-])install-kor\.ps1(?![\w.-])|KOR-Operations[\\/]+kor(?![\w-])", Opt);
    private static readonly Regex Variables = new(@"\$\{?(?:env:)?([A-Za-z_]\w*)|%([A-Za-z_]\w*)%", Opt);
    private static readonly Regex Assignment = new(@"\A(?:export\s+)?\$?(?:\{)?(?<n>[A-Za-z_]\w*)\}?\s*\+?=(?<v>[\s\S]*)\z", Opt);
    // a wrapper's payload: a shell running the script, else the script itself in a program position
    private const string WrappedPath = @"(?<p>(?:[A-Za-z]:|\.{0,2}[\\/]|[\w$%])[^""'`,;|&]*?install-kor\.ps1)(?![\w.-])";
    private static readonly Regex ShellWrapped = new(@"\b(?:pwsh|powershell)\b[\s\S]*?(?:-f(?:ile)?[\s,""'`\\]+|[\s,""'`]+)" + WrappedPath, Opt);
    private static readonly Regex DirectlyWrapped = new(@"(?:\A|&)[\s""'`]*" + WrappedPath, Opt);
    private static readonly string[] Wrappers = { "start-process", "saps", "start", "runas", "wt", "timeout", "nice", "winpty", "stdbuf", "invoke-expression", "iex", "eval" };
    private static readonly string[] Shells = { "pwsh", "powershell" };
    private static readonly string[] ShellValues = { "-executionpolicy", "-ep", "-ex", "-outputformat", "-o", "-of", "-inputformat", "-if", "-windowstyle", "-w",
        "-workingdirectory", "-wd", "-version", "-configurationname", "-config", "-configurationfile", "-custompipename", "-settingsfile", "-settings" };
    private static readonly string[] MovingVerbs = { "checkout", "switch", "reset", "pull", "merge", "rebase", "cherry-pick", "stash", "restore", "apply", "am",
        "commit", "revert", "bisect", "clean", "rm", "mv", "read-tree", "checkout-index", "update-ref", "symbolic-ref", "submodule", "sparse-checkout" };

    /// <summary>Why this command is refused, or null (it installs no kor, or every install in it may run). Git runs only once an
    /// install is recognised. A fault before that is thrown; a fault after it is a refusal.</summary>
    /// <param name="installed">the installed kor's version or commit (<c>1.0.0+sha</c>, <c>kor 1.0.0+sha</c> or the sha).</param>
    public static Refusal? Decide(string tool, string command, string? cwd, string? installed, TimeSpan? limit = null)
    {
        if (tool is not ("Bash" or "PowerShell")) return null;
        var recognised = false;
        try
        {
            string? moved = null;
            var judged = new Dictionary<string, Refusal?>(StringComparer.OrdinalIgnoreCase);
            var clock = Stopwatch.StartNew();
            foreach (var install in Installs(command, Rules.ShellOf(tool), cwd, verb => moved ??= verb))
            {
                recognised = true;
                if (install.Refused is { } outright) return outright;
                if (moved is not null)
                    return new("git verb in the same command", $"git {moved} comes before the install in the same command, so what would be installed cannot be read. Run the install as its own command.");
                if (!judged.TryGetValue(install.Checkout!, out var r))
                    judged[install.Checkout!] = r = Judge(install.Checkout!, installed, (limit ?? Limit) - clock.Elapsed);
                if (r is not null) return r;
            }
            return null;
        }
        catch (Exception e) when (recognised && e is not OutOfMemoryException)
        {
            return new("unread", $"the check itself failed ({e.GetType().Name}), so nothing is known about this install.");
        }
    }

    public static string Says(Refusal r) =>
        $"kor install refused ({r.Rule}): {r.Why} kor.exe is every folder's hook: one built without the ported checks removes them everywhere (#156027). " +
        Remedy + " There is no typed lift; Ian can run the script in his own terminal.";

    // ---- recognising an install --------------------------------------------------------------------------------------------

    /// <summary>One install met in the command: the checkout it builds, or why it is refused without reading one.</summary>
    private sealed record Install(string? Checkout, Refusal? Refused);

    private static Install Unresolved(string what) => new(null, new("unread", $"the {what} cannot be resolved from the command. Write it as a literal path."));

    private static IEnumerable<Install> Installs(string command, Shell shell, string? cwd, Action<string> moves, HashSet<string>? known = null, int depth = 0)
    {
        var walk = new CoordinatorRoleGuard.ShellWalk(command, shell, cwd);
        // variables this command gave a value naming the installer or the kor folder; asked only when one stayed unresolved
        var names = known ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool Tainted(string? word) => word is not null && (Named.IsMatch(word)
            || Variables.Matches(word).Any(m => names.Contains(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)));
        var at = 0;
        foreach (var step in walk.Steps())
        {
            var text = step.Segment.Text;
            // what stands before a top-level segment in the command as typed; null inside a sub-shell or a script
            string? before = null;
            if (step.Segment.Origin == "command" && command.IndexOf(text, at, StringComparison.Ordinal) is var i && i >= 0)
            {
                before = command[..i];
                at = i + 1;
            }
            if (Assignment.Match(text) is { Success: true } a && (step.Assigned || step.Words.ElementAtOrDefault(1) is "=" or "+=" || step.Segment.Shell == Shell.Bash))
            {
                if (Tainted(a.Groups["v"].Value)) names.Add(a.Groups["n"].Value);
                else names.Remove(a.Groups["n"].Value);
            }
            if (step.Assigned) continue;
            var (words, rest, program, value) = (step.Words, step.Rest, step.Program, text[0] is '"' or '\'' or '$');
            if (step.Segment.Shell == Shell.PowerShell && words.Count > 2 && words[0].StartsWith('$') && words[1] is "=" or "+=")
            {
                // $out = pwsh -File ... : the right-hand side runs; a quoted one is a string
                value = text[(text.IndexOf('=') + 1)..].TrimStart() is ['"' or '\'' or '$', ..];
                words = words.Skip(2).ToList();
                (rest, program) = (words.Skip(1).ToList(), CoordinatorRoleGuard.Prog(words[0]));
            }
            if (Script.IsMatch(words[0])) walk.SkipChildren();   // run or only named, the installer's own copies are not this command's
            if (program == "git" && GitVerb(rest) is { } verb && MovingVerbs.Contains(verb)) moves(verb);
            if (depth < CommandSegments.MaxDepth && Payload(program, rest, text, step.Segment.Shell) is { } inner)
            {
                // read here, not from CommandSegments' children: it leaves a quoted payload quoted when a redirect follows it
                walk.SkipChildren();
                foreach (var found in Installs(inner.Text, inner.Shell, step.Dir, moves, names, depth + 1)) yield return found;
                continue;
            }
            if (Runs(words, rest, program, text, value, before, step.Segment.Shell, Tainted, names) is { } script)
            {
                walk.SkipChildren();
                yield return FromScript(script.Path, script.Folder is null ? step.Dir : CoordinatorRoleGuard.Resolve(script.Folder, step.Dir));
            }
            else if (program == "dotnet" && rest.FirstOrDefault()?.ToLowerInvariant() is "publish" or "build" or "msbuild" && Output(rest) is { } output)
            {
                var target = CoordinatorRoleGuard.Resolve(output, step.Dir);
                if (target is null ? Tainted(output) : InFolder(target)) yield return FromProject(rest, step.Dir);
            }
            else if (CoordinatorRoleGuard.CopiesOrMoves(program))
            {
                var destination = Destination(program, rest, step.Segment.Shell);
                var target = CoordinatorRoleGuard.Resolve(destination, step.Dir);
                if (target is null ? Tainted(destination) : InFolder(target))
                    yield return new(null, new("copy into the kor folder", $"{program} puts a file in C:\\KOR-Operations\\kor. tools/install-kor.ps1 is the only way in."));
            }
        }
    }

    /// <summary>The installer this segment RUNS (Path null: it runs one whose path cannot be read), or null.</summary>
    private static (string? Path, string? Folder)? Runs(List<string> words, List<string> rest, string program, string text, bool value, string? before,
        Shell shell, Func<string?, bool> tainted, HashSet<string> names)
    {
        bool Installer(string? w) => w is not null && (Script.IsMatch(w) || w.StartsWith('$') && !w.Contains(' ') && tainted(w));
        // "$(git rev-parse --show-toplevel)/tools/install-kor.ps1": the tail of a word whose start is run-time text
        if (before is [.., ')'] && shell != Shell.Cmd && Named.IsMatch(text))
        {
            if (Regex.Match(before, @"(?:\A|[\s;&|])\$?(?<n>[A-Za-z_]\w*)\s*=\s*""?\$?\([^()]*\)\z") is { Success: true } assigned) names.Add(assigned.Groups["n"].Value);
            return Regex.IsMatch(before, @"(?:\b(?:pwsh|powershell)(?:\.exe)?""?\s[^\n;|&]*|(?:&|(?:\A|[\s;])\.)\s*""?)\$?\([^()]*\)\z", Opt) ? (null, null) : null;
        }
        if (Installer(words[0]))
        {
            // in PowerShell a quoted path or a $variable runs only after & or . ; alone it is a value
            var runs = !value || shell != Shell.PowerShell || before is null || Regex.IsMatch(before, @"(?:&|(?:\A|[\s;{(|])\.)\s*\z");
            return runs ? (words[0], null) : null;
        }
        // & (Join-Path $root 'tools\install-kor.ps1'), pwsh -File (Join-Path ...)
        if (before is not null && Named.IsMatch(text) && text.Contains("install-kor", StringComparison.OrdinalIgnoreCase)
            && Regex.IsMatch(before, @"(?:&|(?:\A|[\s;])\.|\b(?:pwsh|powershell)(?:\.exe)?""?\s[^\n;|&]*)\s*\$?\(\s*\z", Opt)) return (null, null);
        if (Shells.Contains(program))
        {
            string? folder = null;
            for (var i = 0; i < rest.Count; i++)
            {
                var w = rest[i].ToLowerInvariant();
                if (!w.StartsWith('-')) return Installer(rest[i]) ? (rest[i], folder) : null;
                if (w is "-c" or "-e" or "-ec" or "-enc" || w.Length > 2 && ("-command".StartsWith(w, StringComparison.Ordinal) || "-encodedcommand".StartsWith(w, StringComparison.Ordinal)))
                    return null;   // Installs reads what it runs (Payload)
                if (w.Length > 1 && "-file".StartsWith(w, StringComparison.Ordinal))
                    return Installer(rest.ElementAtOrDefault(i + 1)) ? (rest[i + 1], folder) : null;
                if (!ShellValues.Contains(w)) continue;
                if (w is "-workingdirectory" or "-wd") folder = rest.ElementAtOrDefault(i + 1);
                i++;
            }
            return null;
        }
        if (!Wrappers.Contains(program)) return null;
        var payload = string.Join(" ", rest);
        if ((ShellWrapped.Match(payload) is { Success: true } s ? s : DirectlyWrapped.Match(payload)) is { Success: true } m)
            return (m.Groups["p"].Value, CoordinatorRoleGuard.Named(rest, "-workingdirectory", "-d"));
        return rest.Any(w => Shells.Contains(CoordinatorRoleGuard.Prog(w))) && rest.Any(Installer) ? (null, null) : null;
    }

    private static Install FromScript(string? path, string? dir)
    {
        var full = CoordinatorRoleGuard.Resolve(path, dir);
        if (full is null) return Unresolved("path of install-kor.ps1");
        // install-kor.ps1 publishes the parent of the folder it sits in
        var checkout = Path.GetDirectoryName(Path.GetDirectoryName(full))?.Replace('\\', '/');
        return checkout is null || !File.Exists(full) ? new(null, new("unread", $"{full} cannot be read.")) : new(checkout, null);
    }

    private static Install FromProject(List<string> rest, string? dir)
    {
        var named = BuiltProject(rest) ?? ".";
        var folder = CoordinatorRoleGuard.Resolve(named, dir);
        if (folder?.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) == true) folder = Path.GetDirectoryName(folder);
        if (folder is null) return Unresolved("project being published");
        return Path.GetFileName(folder).Equals(Project, StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(folder) is { } checkout
            ? new(checkout.Replace('\\', '/'), null)
            : new(null, new("another project", $"it builds something other than {Project} into C:\\KOR-Operations\\kor."));
    }

    /// <summary>What a shell runs from its own command line (-c, -Command, /c), unquoted, and in which shell; null when it runs none.
    /// An -EncodedCommand is left to CommandSegments, which decodes it.</summary>
    private static (string Text, Shell Shell)? Payload(string program, List<string> rest, string text, Shell outer)
    {
        var inner = Shells.Contains(program) ? Shell.PowerShell : program is "bash" or "sh" or "zsh" ? Shell.Bash : program == "cmd" ? Shell.Cmd : (Shell?)null;
        if (inner is null) return null;
        for (var i = 0; i + 1 < rest.Count; i++)
        {
            var w = rest[i].ToLowerInvariant();
            var flag = inner switch
            {
                Shell.PowerShell => w.Length > 1 && "-command".StartsWith(w, StringComparison.Ordinal),
                Shell.Bash => Regex.IsMatch(w, @"\A-[a-z]*c\z"),
                _ => w is "/c" or "/k",
            };
            if (!flag)
            {
                if (inner == Shell.PowerShell && w.Length > 1 && "-file".StartsWith(w, StringComparison.Ordinal)) return null;
                if (inner == Shell.PowerShell ? ShellValues.Contains(w) : inner == Shell.Bash && Regex.IsMatch(w, @"\A(?:[-+][a-z]*o|--rcfile|--init-file)\z")) i++;
                else if (w[..Math.Min(1, w.Length)] is not ("-" or "/")) return null;   // a script and its arguments
                continue;
            }
            // "" inside a PowerShell "..." is a quote, which the word split drops: read the string as typed, its variables unexpanded
            if (outer == Shell.PowerShell && Regex.Match(text, @"\s" + Regex.Escape(rest[i]) + @"\s+""(?<b>(?:[^""`]|`[\s\S]|"""")*)""", Opt) is { Success: true } typed
                && typed.Groups["b"].Value.Contains("\"\""))
                return (typed.Groups["b"].Value.Replace("\"\"", "\"").Replace("`\"", "\""), inner.Value);
            // one quoted word is the whole command; several are put back as typed
            var command = rest.Count == i + 2 ? rest[i + 1] : string.Join(" ", rest.Skip(i + 1).Select(x => x.Contains(' ') ? "\"" + x + "\"" : x));
            return (outer == Shell.Bash && text.Contains('"') ? Regex.Replace(command, @"\\([$`])", "$1") : command, inner.Value);
        }
        return null;
    }

    // PowerShell's common parameters and the copy cmdlets' own that take a value (a value is never the destination)
    private static readonly string[] CopyValues = { "-erroraction", "-ea", "-warningaction", "-wa", "-informationaction", "-infa", "-progressaction", "-proga",
        "-errorvariable", "-ev", "-warningvariable", "-wv", "-informationvariable", "-iv", "-outvariable", "-ov", "-outbuffer", "-ob", "-pipelinevariable", "-pv",
        "-credential", "-filter", "-include", "-exclude", "-tosession", "-fromsession", "-newname" };

    private static bool TakesValue(string flag) => CopyValues.Contains(flag, StringComparer.OrdinalIgnoreCase)
        || flag.ToLowerInvariant() is "-path" or "-literalpath" or "-lp" or "--target-directory" || flag.Length > 2 && "-destination".StartsWith(flag, StringComparison.OrdinalIgnoreCase);

    /// <summary>Where a copy, move or rename puts its file, as written.</summary>
    private static string? Destination(string program, List<string> rest, Shell shell)
    {
        var words = new List<string>();
        foreach (var word in rest)
        {
            // a, b is one list; -Destination:X and --target-directory=X are a flag and its value; -Force:$true is a switch
            if (words.Count > 0 && shell == Shell.PowerShell && (words[^1].EndsWith(',') || word.StartsWith(','))) words[^1] += word;
            else if (Regex.Match(word, @"\A(?<f>--?[A-Za-z][A-Za-z-]*)[:=](?<v>.+)\z", RegexOptions.Singleline) is { Success: true } m && TakesValue(m.Groups["f"].Value)) words.AddRange(new[] { m.Groups["f"].Value, m.Groups["v"].Value });
            else words.Add(word);
        }
        words = words.Select(w => w is ['-', 'd' or 'D', 'e' or 'E', ..] && "-destination".StartsWith(w, StringComparison.OrdinalIgnoreCase) ? "-destination" : w == "--target-directory" ? "-t" : w).ToList();
        if (shell == Shell.PowerShell)
            for (var i = words.Count - 2; i >= 0; i--)
                if (CopyValues.Contains(words[i], StringComparer.OrdinalIgnoreCase)) words.RemoveRange(i, 2);
        var source = CoordinatorRoleGuard.Named(words, "-path", "-literalpath", "-lp");
        var args = CoordinatorRoleGuard.Arguments(words, program);
        if (program is "rename-item" or "ren" or "rename") return source ?? args.FirstOrDefault();   // the new name is a leaf beside the source
        if (shell != Shell.PowerShell || program is "robocopy" or "xcopy") return CoordinatorRoleGuard.CopyDestination(program, words, args);
        // a cmdlet's destination is its second position, or its first when the source is named
        return CoordinatorRoleGuard.Named(words, "-destination") ?? (source is null ? args.ElementAtOrDefault(1) : args.FirstOrDefault(a => a != source));
    }

    private static readonly string[] BuildValues = { "-c", "--configuration", "-f", "--framework", "-r", "--runtime", "-o", "--output", "-v", "--verbosity", "-a", "--arch", "--os",
        "--version-suffix", "-s", "--source", "--manifest", "--artifacts-path", "-p", "--property", "-property" };

    /// <summary>The project dotnet publish, build or msbuild is given; null when it takes the one in its folder.</summary>
    private static string? BuiltProject(List<string> rest)
    {
        for (var i = 1; i < rest.Count; i++)
        {
            if (BuildValues.Contains(rest[i].ToLowerInvariant())) { i++; continue; }
            if (rest[i].StartsWith('-') || rest[i] is "true" or "false" || Regex.IsMatch(rest[i], @"\A/[A-Za-z]+(?::.*)?\z")) continue;
            return rest[i];
        }
        return null;
    }

    private static string? Output(List<string> rest)
    {
        for (var i = 1; i < rest.Count; i++)
        {
            if (rest[i] is "-o" or "--output") return rest.ElementAtOrDefault(i + 1);
            if (Regex.Match(rest[i - 1] is "-p" or "--property" or "-property" ? "-p:" + rest[i] : rest[i], @"\A(?:(?:-o|--output)[:=]|(?:-{1,2}|/)p(?:roperty)?:(?:PublishDir|OutputPath|OutDir)=)(?<o>.+)\z", Opt) is { Success: true } m)
                return m.Groups["o"].Value;
        }
        return null;
    }

    private static bool InFolder(string path) => CoordinatorRoleGuard.Under(path, InstallFolder);

    internal static string? GitVerb(List<string> rest)
    {
        for (var i = 0; i < rest.Count; i++)
        {
            if (rest[i] is "-C" or "-c" or "--git-dir" or "--work-tree" or "--namespace") { i++; continue; }
            if (!rest[i].StartsWith('-')) return rest[i];
        }
        return null;
    }

    // ---- the three conditions ------------------------------------------------------------------------------------------------

    /// <summary>Why kor may not be installed from this checkout, or null. The reads run side by side inside one limit.</summary>
    public static Refusal? Judge(string checkout, string? installed, TimeSpan limit)
    {
        var sha = Regex.Match(installed ?? "", @"(?:\A|\+)(?<s>[0-9a-f]{40})\z", Opt).Groups["s"].Value;
        var stamped = sha.Length > 0;
        if (!stamped && !Regex.IsMatch(installed ?? "", @"\A(?:kor )?\d+(?:\.\d+)*\z"))
            return new("unread", $"the installed kor's commit cannot be read from its version ({installed ?? "no version"}), so an older install cannot be told from a newer one.");
        if (!Directory.Exists(checkout)) return new("unread", $"{checkout} cannot be read.");
        if (limit <= TimeSpan.Zero) return new("unread", $"the time for reading git ran out before {checkout} was read.");
        var paths = BuildPaths(checkout);
        var clock = Stopwatch.StartNew();
        Task<Git.Result> Start(params string[] args) => Task.Run(() =>
            Git.Exec(checkout, limit - clock.Elapsed is var left && left > TimeSpan.Zero ? left : TimeSpan.Zero, args.Prepend("--no-optional-locks").ToArray()));
        var top = Start("rev-parse", "--show-toplevel");
        var onDevelop = Start("merge-base", "--is-ancestor", "HEAD", Develop);
        // no commit to compare with: only the tip of develop, as the local remote-tracking ref has it, is taken as not older
        var forward = stamped ? Start("merge-base", "--is-ancestor", sha, "HEAD") : Start("rev-parse", "HEAD", Develop);
        var modified = Start("status", "--porcelain", "--untracked-files=no");
        var untracked = Start(new[] { "ls-files", "--others", "--exclude-standard", "--" }.Concat(paths).ToArray());
        var all = new Task[] { top, onDevelop, forward, modified, untracked };
        // the limit is the whole call's, whatever one git does with its streams
        if (!Task.WaitAll(all, limit)) return new("unread", $"git did not answer for {checkout} within {limit.TotalSeconds:0.#} s.");

        if (!top.Result.Ok) return Unread("rev-parse", top.Result);
        if (!string.Equals(CoordinatorRoleGuard.Resolve(top.Result.Stdout!.Trim(), null), CoordinatorRoleGuard.Resolve(checkout, null), StringComparison.OrdinalIgnoreCase))
            return new("unread", $"{checkout} is not the top of a git checkout.");
        if (Ancestor(onDevelop.Result) is not { } pushed) return Unread("merge-base against origin/develop", onDevelop.Result);
        if (!pushed) return new("not on origin/develop", $"HEAD of {checkout} is not on origin/develop. If it is yours to push, push it first, in a command of its own.");
        if (!stamped)
        {
            if (!forward.Result.Ok) return Unread("rev-parse of HEAD and origin/develop", forward.Result);
            if (forward.Result.Stdout!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is not [var head, var tip] || head != tip)
                return new("unread", $"the installed kor names no commit ({installed ?? "no version"}), so an older install cannot be told from a newer one unless HEAD is exactly origin/develop, and HEAD of {checkout} is not.");
        }
        else
        {
            if (Ancestor(forward.Result) is not { } newer) return Unread($"merge-base against the installed kor's commit {sha[..8]}", forward.Result);
            if (!newer) return new("older than the installed kor", $"the installed kor's commit {sha[..8]} is not in the history of {checkout}'s HEAD, so this install would go backwards.");
        }
        if (!modified.Result.Ok) return Unread("status", modified.Result);
        if (First(modified.Result) is { } edit) return new("modified files", $"{checkout} has modified tracked files ({edit}).");
        if (!untracked.Result.Ok) return Unread("ls-files", untracked.Result);
        if (First(untracked.Result) is { } extra) return new("untracked files", $"{checkout} has untracked files in what is built ({extra}).");
        return null;

        Refusal Unread(string what, Git.Result r) => new("unread",
            $"git {what} in {checkout} {(r.Expired ? "ran out of time" : r.ExitCode is null ? "could not run" : $"failed (exit {r.ExitCode})")}.");
        // exit 1 is git's "no"; anything else but 0 is no answer
        static bool? Ancestor(Git.Result r) => r is { Expired: false, Stdout: not null, ExitCode: 0 or 1 } ? r.ExitCode == 0 : null;
        static string? First(Git.Result r)
        {
            var lines = r.Stdout!.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            return lines.Length == 0 ? null : $"{lines.Length}, first: {lines[0].Trim()}";
        }
    }

    /// <summary>The folders whose files are compiled (the Cli project and what its csproj references, followed), and the root
    /// files MSBuild and NuGet read by themselves.</summary>
    private static List<string> BuildPaths(string checkout)
    {
        var folders = new List<string> { Project };
        for (var i = 0; i < folders.Count; i++)
            foreach (var csproj in Directory.Exists(Path.Combine(checkout, folders[i])) ? Directory.GetFiles(Path.Combine(checkout, folders[i]), "*.csproj") : Array.Empty<string>())
                foreach (Match m in Regex.Matches(File.ReadAllText(csproj), @"<ProjectReference\s+Include\s*=\s*""(?<p>[^""]+)""", Opt))
                {
                    var path = Path.GetFullPath(Path.Combine(checkout, folders[i], m.Groups["p"].Value.Replace('\\', '/')));
                    var folder = Path.GetRelativePath(checkout, Path.GetDirectoryName(path)!).Replace('\\', '/');
                    if (!folder.StartsWith("..", StringComparison.Ordinal) && !folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) folders.Add(folder);
                }
        return folders.Concat(new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Build.rsp", "Directory.Packages.props", "global.json", "nuget.config", "NuGet.Config", ".editorconfig", ".globalconfig" }).ToList();
    }
}
