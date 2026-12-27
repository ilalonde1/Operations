using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Context;
using Kor.Operations.Framework.Enroll;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// Board row 1935, widened for Ian 11 Nov #133115: a call that CREATES a new .py anywhere in a git checkout enrolled by
/// <see cref="EnrollCheck.Repos"/> is refused, including linked worktrees, whichever session or start folder makes it,
/// unless Ian's own latest message holds <see cref="Approval"/>. Each refusal is one oversight.GuardRefusal row:
/// <see cref="GuardName"/> for KOR.Drafter, <see cref="EnrolledGuardName"/> for the others. It runs inside kor enforce in all 7 enrolled
/// repos, so no settings entry is added. It is not a brain.Check, because a check is a pattern on the call: it cannot ask
/// whether the file exists (a Write replacing a file must pass) and it has no typed-word lift.
///
/// FAILS OPEN: a read error, an illegal or unresolvable path, a path with no existing ancestor folder, an unreadable prompt record or
/// any exception means ALLOW, because a guard fault must never stop a Revit run or a job's work. Nothing here runs the
/// pipeline's tools or blocks them: only a call that would create a file is refused.
///
/// COVERS: Write, Edit (an empty old_string creates a file) and MultiEdit on a path that does not exist yet, relative paths from
/// the hook's cwd, Git Bash's /c/ form, '..' resolved. Bash and PowerShell, on the same segments kor enforce reads (so also inside
/// bash -c, pwsh -Command, cmd /c and a .sh/.ps1/.cmd the command runs): a redirect outside quotes; tee, Tee-Object, touch,
/// New-Item (with -Name too), the -Path, -LiteralPath, -FilePath or else first word of Set-Content, Add-Content and Out-File, install, ln; the destination of cp,
/// mv, git mv (from git -C's folder), copy, move, xcopy, robocopy (past their /Y switches), Copy-Item, Move-Item, ren, Rename-Item,
/// including a .py or *.py copied into a folder in an enrolled checkout; a relative path after a cd. Missing parent folders
/// resolve from the nearest existing ancestor; checkout metadata is required before module/enrollment lookup.
/// D9 W9.5 (26 Dec): Git Bash's /tmp is read through its own mount (<see cref="CommandSegments.ResolvePath"/>), not as C:\tmp;
/// a literal assignment earlier in the same command (S='C:/x'; $d = 'C:\x') is expanded in later paths; a folder made by mkdir/md
/// earlier in the command is a place a cd can go. Same-class misses kept: S=$(pick); touch "$S/x.ps1" is not read, and after
/// cd "$(pick)" a relative path is still judged at the folder before it (a new .py there still refuses; a .ps1 may pass).
///
/// ROW 9647 (Ian 3 Dec 11:4x: "THIS IS THE VERY CORE OF MY ISSUES ... WE'RE SUPPOSED TO BE CLOSING THESE"): 30816 sessions
/// went round this guard through the two passes it named - the scratchpad and "a new .py outside enrolled checkouts" - and
/// through python -c / python - with a heredoc, which it did not cover (a 121-line Revit driver, 27 scripts / 869 lines, all
/// in %TEMP%\claude\...\scratchpad). kor enforce runs only in enrolled sessions, so the session IS enrolled wherever it writes.
/// Widened (<see cref="Kind"/>): (a) a new .py WHEREVER it is created - scratchpad, %TEMP%, any folder, personal repos; (b) a
/// new .ps1 in a scratchpad or the temp folder (<see cref="NetopsScratchGuard.Where"/>, the same place test as row 1793); (c)
/// python / python3 / py run with -c, with - as its script, or with no script and a heredoc or a pipe as its program. Those
/// three are <see cref="Refusal.Widened"/> and follow <see cref="WidenedRefuses"/> (REFUSE, or WARN with one row each); the
/// original refusal (a new .py in an enrolled checkout, outside the scratchpad) always refuses. A widened refusal's module is
/// the session's: the cwd's checkout, else kor enforce's --module.
///
/// PASSES: an Edit or a Write of an existing .py or .ps1; a .pyc; a new .ps1 anywhere but a scratchpad or the temp folder (a
/// repo's tools/, row 1793's fix); running an EXISTING .py (python -I tools/x.py, python -m pkg, python &lt; x.py); a python -c
/// inside a script KEPT outside a scratchpad and temp that the command runs (KOR.Drafter tools/replay_four_jobs.sh); a redirect
/// of `git show &lt;rev&gt;:&lt;path&gt;` (a tracked file copied out to read) outside an enrolled checkout; anything that
/// only reads; a mention in quotes, a comment, a commit message, a heredoc body or the text a cmdlet writes.
///
/// DOES NOT COVER (the same-class fault it misses first): A PYTHON FILE WRITTEN BY A PROGRAM THE SESSION RUNS. python gen.py that
/// opens work/x.py, a generator, git checkout/restore/apply/stash pop, tar, unzip. The hook sees the command line, and the file
/// is named only inside the program. Also: python held in a variable ($py -c, & $python -); an interpreter it does not name
/// (node -e, pwsh -Command with an inline script, uv run python is read but pipx/poetry/conda run are not); a .py or .ps1 path
/// held in a variable ($f, built at run time, as <see cref="CommandSegments"/> says); a whole folder copied in (cp -r,
/// robocopy /E); a cmdlet flag it does not know that takes a value, read as the first word (Out-File -NoClobber is a switch,
/// -Width is listed); cp -t; curl -o and wget -O; a .pyw or .pyi; a .ps1 kept in an untracked work folder outside temp
/// (C:\KOR.Drafter-work); a path on a drive with no existing ancestor (fails open); a python -c or python - heredoc inside a
/// .sh/.cmd kept outside the scratchpad and temp passes even when the session wrote that script moments earlier into an
/// untracked folder or a repo (a new .sh is never refused; review 4628); a long python option that takes a value
/// (--check-hash-based-pycs always -c ...) reads the value as the script and misses the -c; a pipe from an earlier LINE
/// (the pipe test reads the segment's own line); `git show &lt;rev&gt;:&lt;path&gt; &gt; x.py` outside an enrolled checkout passes
/// whatever is done with the copy afterwards (running it is the same-class miss);
/// a session outside the 7 enrolled repos, which runs no kor enforce; a kor older than this build. The lift is Ian's typed
/// IAN-APPROVED-PYTHON in brain.Event (row 2092 item 3, <see cref="Approved"/>), so a lead's relayed brief or a peer message
/// no longer lifts a helper; a holder of the brain's INSERT rights could still forge one. This holds an honest session
/// against momentum and is not a sandbox.
/// </summary>
public static class DrafterPythonGuard
{
    public const string GuardName = "kor-drafter-python";
    public const string EnrolledGuardName = "kor-no-new-python";
    public const string Approval = "IAN-APPROVED-PYTHON";

    /// <summary>Row 9647: when true the widened refusals (<see cref="Refusal.Widened"/>) refuse; when false they warn (hook
    /// additionalContext, one GuardRefusal row each, the call allowed). Chosen from the 7-day transcript replay
    /// (DrafterPythonReplay): REFUSE only when it refused no legitimate work, else WARN (row 1793's rule).
    /// REPLAY 3 Dec 12:04 (7 days, 981 transcripts, 17,068 Write/Edit/MultiEdit/Bash/PowerShell calls, 14,776 of them in
    /// sessions that run kor enforce): 2,039 widened refusals in those sessions - 1,694 inline Python, 298 new .py (281 in a
    /// scratchpad, 15 in temp, 2 a scratchpad path read from a deleted folder), 47 new scratchpad .ps1. ONE judged legitimate
    /// work: session 6bc580ba 2 Dec 20:31, `git show "$M:tools/virtual_drafter.py" &gt; scratchpad/s2_vd.py`, a tracked file
    /// copied out to be read (it was grepped and Read, never run). That redirect is now exempt (<see cref="GitShowOfABlob"/>);
    /// the rerun is in the commit that set this true, with 0 refusals of legitimate work, so the widened refusals REFUSE.
    /// Set false to drop back to WARN. Either way each widened hit costs one brain.Event lift read and one GuardRefusal insert
    /// (about 2,000 a week at the replay's rate).</summary>
    public static readonly bool WidenedRefuses = true;

    /// <summary>What a refusal is: the original rule, or one of row 9647's three widenings.</summary>
    public enum Kind
    {
        /// <summary>A new .py in an enrolled checkout, outside the scratchpad (row 1935: always refuses).</summary>
        EnrolledPython,
        /// <summary>A new .py anywhere else: the scratchpad, %TEMP%, a plain folder, a personal repo.</summary>
        AnyPython,
        /// <summary>A new .ps1 in a scratchpad or the temp folder.</summary>
        ScratchScript,
        /// <summary>python -c, python -, or python fed a heredoc or a pipe as its program.</summary>
        InlinePython,
    }

    /// <param name="Path">the new file, resolved (for <see cref="Kind.InlinePython"/>, the python command).</param>
    /// <param name="How">the step that creates it.</param>
    /// <param name="Module">the target checkout's canonical enrolled module, including for linked worktrees; for a widened
    /// refusal, the session's module (its cwd's checkout, else kor enforce's --module).</param>
    public sealed record Refusal(string Path, string How, string Module, Kind Kind = Kind.EnrolledPython)
    {
        public string GuardName => Module == "KOR.Drafter" ? DrafterPythonGuard.GuardName : EnrolledGuardName;
        public bool Widened => Kind != Kind.EnrolledPython;
        public string RuleName => Kind switch
        {
            Kind.AnyPython => "no new Python anywhere, scratchpad and temp included (row 9647, Ian 3 Dec)",
            Kind.ScratchScript => "no new PowerShell script in the scratchpad or temp (row 9647, Ian 3 Dec)",
            Kind.InlinePython => "no inline Python: python -c, python - or a heredoc is a new program (row 9647, Ian 3 Dec)",
            _ => $"no new Python in {Module} (Ian 11 Nov #133115: new checks are C#)",
        };
    }

    private sealed record Hit(string Path, string? Module, Kind Kind);

    /// <summary>How a decision reads the world: the hook's scratchpad, and whether a path exists (the replay passes a
    /// transcript's own record of the paths named so far instead of today's disk).</summary>
    private sealed record Ctx(string? Scratchpad, Func<string, bool> Exists, Shell? Shell = null);

    private static readonly Regex PythonProg = new(@"\A(?:python[0-9.]*w?|py|pyw)\z", RegexOptions.CultureInvariant);

    private static readonly string[] FileTools = { "Write", "Edit", "MultiEdit", "NotebookEdit" };
    private static readonly string[] NamesItsTarget = { "touch", "tee", "tee-object", "new-item", "ni", "install", "ln" };
    private static readonly string[] WritesToItsFirstWord = { "set-content", "sc", "add-content", "ac", "out-file" };
    private static readonly string[] CmdVerbs = { "copy", "xcopy", "robocopy", "move" };
    private static readonly Regex CmdSwitch = new(@"\A/[A-Za-z0-9?]+(?::\S*)?\z", RegexOptions.CultureInvariant);
    private static readonly string[] CopiesToALastWord = { "cp", "copy", "copy-item", "cpi", "mv", "move", "move-item", "mi", "xcopy" };
    private static readonly string[] Renames = { "ren", "rename", "rename-item", "rni" };
    private static readonly string[] ChangesDir = { "cd", "chdir", "pushd", "set-location", "sl" };
    private static readonly string[] ValueFlags = { "-value", "-inputobject", "-itemtype", "-type", "-encoding", "-filter", "-m", "-width" };

    /// <summary>The refusal for this call, or null. Never throws for a call it cannot read: see FAILS OPEN.</summary>
    /// <param name="input">the tool's file path, or its command.</param>
    /// <param name="sessionModule">kor enforce's --module: the widened refusals' module when the cwd is in no checkout.</param>
    /// <param name="exists">whether a path exists; default today's disk. The transcript replay passes "an earlier call named it".</param>
    public static Refusal? Decide(string tool, string input, string? cwd, string? scratchpad = null, string? sessionModule = null,
        Func<string, bool>? exists = null)
    {
        try
        {
            var dir = cwd is not null && Directory.Exists(cwd) ? cwd : null;
            var ctx = new Ctx(scratchpad, exists ?? (p => File.Exists(p) || Directory.Exists(p)));
            // a widened refusal is the SESSION's: the hook's cwd names it (Git.ModuleOf, the shared resolver), else --module
            string Session() => (dir is not null && Git.RepositoryFiles(dir) is { } top ? Git.ModuleOf(top.Top) : null) ?? sessionModule ?? "unknown";
            Refusal Of(Hit h, string how) => new(h.Path, how, h.Module ?? Session(), h.Kind);
            if (FileTools.Contains(tool))
                return NewTool(input, dir, ctx) is { } f ? Of(f, $"{tool} of a file that does not exist") : null;
            if (tool is not ("Bash" or "PowerShell")) return null;
            // D9 W9.5 (Q3.3 i): literal assignments per origin (a script's own variables are its own), folders this command
            // makes, so a cd into either is followed (22655, 23218, 22632 were read against the hook's cwd). A cd whose target is
            // built at run time keeps the old folder, as before: for a .py the folder only decides the existence test
            var vars = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            var made = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var seg in CommandSegments.Of(input, tool == "PowerShell" ? Shell.PowerShell : Shell.Bash, dir))
            {
                var mine = vars.TryGetValue(seg.Origin, out var v) ? v : vars[seg.Origin] = new Dictionary<string, string>(
                    seg.Shell == Shell.PowerShell ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
                if (Assignment(seg.Text, seg.Shell) is { } a)
                {
                    if (a.Value is null) mine.Remove(a.Name); else mine[a.Name] = a.Value;
                    continue;
                }
                var sctx = ctx with { Shell = seg.Shell };
                var (words, redirects) = Parse(Expand(seg.Text, mine), seg.Shell);
                // replay 3 Dec (session 6bc580ba): `git show <rev>:<path> > x.py` copies a tracked file out to READ it - existing
                // code, not new code - so its redirect is not a widened refusal (inside an enrolled checkout the original rule stands)
                var gitShow = GitShowOfABlob(words);
                foreach (var r in redirects)
                    if (NewTool(r, dir, sctx) is { } f && !(gitShow && f.Kind != Kind.EnrolledPython)) return Of(f, $"redirect in `{Clip(seg.Text)}`");
                if (words.Count == 0) continue;
                if (words[0] == "&" && words.Count > 1) words.RemoveAt(0);
                var prog = Prog(words[0]);
                if (prog is "mkdir" or "md")
                {
                    foreach (var m in Args(words))
                        if ((dir is not null || IsRooted(m)) && CommandSegments.ResolvePath(m, dir ?? Path.GetTempPath(), seg.Shell) is { } mk)
                            made.Add(mk);
                    continue;
                }
                if (ChangesDir.Contains(prog))
                {
                    var target = Args(words).LastOrDefault();
                    if (target is null) continue;
                    var moved = dir is null && !IsRooted(target) ? null : CommandSegments.ResolvePath(target, dir ?? Path.GetTempPath(), seg.Shell);
                    if (moved is not null && (Directory.Exists(moved) || made.Contains(moved))) dir = moved;
                    continue;
                }
                // replay 3 Dec: a KEPT script's own python -c (KOR.Drafter tools/replay_four_jobs.sh) is the kept file running, not a
                // new program; the same text in a scratchpad or temp script is judged like the call's own
                if (!KeptScript(seg.Origin, ctx.Scratchpad) && InlinePython(words, seg.Text, input) is { } inline)
                    return new Refusal(Clip(seg.Text), inline, Session(), Kind.InlinePython);
                if (Target(prog, words, dir, sctx) is { } t) return Of(t, $"`{Clip(seg.Text)}`");
            }
            return null;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException or RegexMatchTimeoutException) { return null; }
    }

    /// <summary>Row 9647: how this segment runs Python that is not a file (-c, -, or no script with a heredoc or pipe as its
    /// program), or null. Running an existing file (python -I x.py, python -m pkg, python &lt; x.py) and --version pass.</summary>
    internal static string? InlinePython(List<string> segWords, string segText, string command)
    {
        var words = new List<string>(segWords);
        if (words.Count > 0 && words[0] is "&" or ".") words.RemoveAt(0);
        NetopsScratchGuard.Unwrap(words);
        if (words.Count >= 2 && words[0] is "uv" && words[1] == "run") words.RemoveRange(0, 2);
        if (words.Count == 0 || !PythonProg.IsMatch(Prog(words[0]))) return null;
        var heredoc = false;
        for (var i = 1; i < words.Count; i++)
        {
            var w = words[i];
            if (w.StartsWith("<<", StringComparison.Ordinal)) { heredoc = true; if (w is "<<" or "<<<" or "<<-") i++; continue; }
            if (w.StartsWith('<')) return null;                 // python < x.py: a file on stdin
            if (w == "-") return "python - reads its program from stdin";
            if (w == "--") return null;                          // the next word is the script
            if (w.StartsWith("--", StringComparison.Ordinal)) continue;
            if (w.Length > 1 && w[0] == '-')
            {
                foreach (var ch in w.AsSpan(1))
                {
                    if (ch == 'c') return $"python {w} runs inline code";
                    if (ch == 'm') return null;                  // python -m pkg: an installed module
                    if (ch is 'W' or 'X') { if (w.EndsWith(ch)) i++; break; }
                    if (!char.IsLetter(ch)) break;               // py -3.12, py -V:3.12
                }
                continue;
            }
            return null;                                         // the script: an existing file runs
        }
        if (heredoc) return "python reads a heredoc as its program";
        return Piped(segText, command) ? "python reads its program from a pipe" : null;
    }

    /// <summary>Did the segment come from a script file the command runs that is kept somewhere other than a scratchpad or the
    /// temp folder? (<see cref="CommandSegments"/> names it in the origin as "script &lt;path&gt;".)</summary>
    private static bool KeptScript(string origin, string? scratchpad)
    {
        const string mark = "script ";
        var at = origin.LastIndexOf(mark, StringComparison.Ordinal);
        return at >= 0 && NetopsScratchGuard.Where(origin[(at + mark.Length)..], scratchpad) is null;
    }

    /// <summary>Is the segment the right side of a pipe in the command? (Its text found in the command, a single | before it.)</summary>
    private static bool Piped(string segText, string command)
    {
        // every place the segment's text occurs, not only the first (review 4628: `x python; echo hi | python`)
        for (var at = command.IndexOf(segText, StringComparison.Ordinal); at > 0; at = command.IndexOf(segText, at + 1, StringComparison.Ordinal))
        {
            var i = at - 1;
            while (i >= 0 && char.IsWhiteSpace(command[i])) i--;
            if (i >= 0 && command[i] == '|' && (i == 0 || command[i - 1] != '|')) return true;
        }
        return false;
    }

    /// <summary>Is the segment `git [-C dir|-c k=v|--flags] show &lt;rev&gt;:&lt;path&gt;` - one blob of a tracked file, printed?</summary>
    private static bool GitShowOfABlob(List<string> words)
    {
        if (words.Count < 3 || Prog(words[0]) != "git") return false;
        var i = 1;
        while (i < words.Count && words[i].StartsWith('-')) i += words[i] is "-C" or "-c" ? 2 : 1;
        if (i >= words.Count || words[i] != "show") return false;
        var blobs = words.Skip(i + 1).Where(w => !w.StartsWith('-')).ToList();
        return blobs.Count == 1 && blobs[0].IndexOf(':') > 0 && !blobs[0].EndsWith(':');
    }

    /// <summary>Row 2092 item 3: did Ian TYPE <see cref="Approval"/> as its own line in THIS session within the last hour?
    /// Read from brain.Event through ApprovalStore (the typed-prompt predicate shared by every lift), never from the
    /// machine-local claude_prompt_recorder file. A lane brief or a peer message holding the words is not Ian's typed
    /// prompt and does not lift. A database read failure REFUSES (was: the file reader failed open). The window is one
    /// hour, standing in for the old 'latest message' rule. DOES NOT COVER the token typed mid-line ('yes IAN-APPROVED-
    /// PYTHON') - it must open its line, as every IAN-APPROVED- token now must. Same-class miss: a typed lift is good for
    /// every new .py in that hour, not only the one Ian meant.</summary>
    public static bool Approved(string? session, DateTimeOffset now, BrainDb? db = null, string? transcript = null,
        string? cacheDir = null, Action<Exception>? log = null)
    {
        if (!SessionRoles.ValidSession(session) || session == "unknown") return false;
        try
        {
            return ApprovalStore.Find("^" + Regex.Escape(Approval) + @"(?:\s|$)", now.AddHours(-1), session, db, now,
                session, transcript, cacheDir) is not null;
        }
        catch (Exception e)
        {
            log?.Invoke(new InvalidOperationException("IAN-APPROVED-PYTHON unreadable from brain.Event; not lifted", e));
            return false;
        }
    }

    public static string Says(Refusal r) =>
        $"{r.RuleName}. " +
        (r.Kind == Kind.InlinePython ? $"This runs Python that is not a kept file: {r.How}, in `{r.Path}`. "
                                     : $"This would create {r.Path.Replace('\\', '/')}: {r.How}. ") +
        "Use the existing verbs (takeoff, kor, virtual_drafter run) or build it in C# in the existing project. " +
        $"Or get Ian's typed words: a line of his own that opens with {Approval}. " +
        "An Edit of an existing .py or .ps1, a Write replacing one, running an existing .py (python -I tools/x.py) and a new .ps1 in a repo's tools/ all pass.";

    /// <summary>The new file this word names, when it is one this guard refuses: a .py anywhere (in an enrolled checkout outside
    /// the scratchpad: the original rule; else <see cref="Kind.AnyPython"/>), or a .ps1 in a scratchpad or the temp folder.</summary>
    private static Hit? NewTool(string word, string? dir, Ctx ctx)
    {
        if (string.IsNullOrWhiteSpace(word)) return null;
        if (dir is null && !IsRooted(word)) return null;
        var full = CommandSegments.ResolvePath(word, dir ?? Path.GetTempPath(), ctx.Shell);
        if (full is null) return null;
        var slashed = full.Replace('\\', '/');
        var py = slashed.EndsWith(".py", StringComparison.OrdinalIgnoreCase);
        if (!py && !slashed.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) return null;
        if (ctx.Exists(full)) return null;
        // The parent may not exist yet: resolve from the nearest existing ancestor; none at all (an unmounted drive) fails open.
        var ancestor = Path.GetDirectoryName(full);
        while (ancestor is not null && !Directory.Exists(ancestor)) ancestor = Path.GetDirectoryName(ancestor);
        if (ancestor is null) return null;
        if (!py) return NetopsScratchGuard.Where(full, ctx.Scratchpad) is null ? null : new Hit(full, null, Kind.ScratchScript);
        // Never ask ModuleOf on a non-repo: its leaf fallback is not enrollment.
        if (!ContextGuard.UnderScratchpad(slashed, ctx.Scratchpad) && Git.RepositoryFiles(ancestor) is { } checkout)
        {
            var module = Git.ModuleOf(checkout.Top);
            var enrolled = EnrollCheck.Repos.FirstOrDefault(r => string.Equals(r.Module, module, StringComparison.OrdinalIgnoreCase));
            if (enrolled is not null) return new Hit(full, enrolled.Module, Kind.EnrolledPython);
        }
        return new Hit(full, null, Kind.AnyPython);
    }

    private static bool IsRooted(string w) => Path.IsPathRooted(w) || w.StartsWith('~');

    /// <summary>The new tool this program would write, or null.</summary>
    private static Hit? Target(string prog, List<string> words, string? dir, Ctx ctx)
    {
        var rest = words.Skip(1).ToList();
        if (prog == "git")
        {
            var i = 0;
            while (i < rest.Count && rest[i].StartsWith('-'))
            {
                // git -C moves where the paths after it are read from
                if (rest[i] == "-C" && i + 1 < rest.Count)
                    dir = dir is null && !IsRooted(rest[i + 1]) ? null : CommandSegments.ResolvePath(rest[i + 1], dir ?? Path.GetTempPath(), ctx.Shell);
                i += rest[i] is "-C" or "-c" ? 2 : 1;
            }
            if (i >= rest.Count || rest[i] != "mv") return null;
            prog = "mv";
            rest = rest.Skip(i + 1).ToList();
        }
        var args = Args(rest.Prepend("").ToList(), CmdVerbs.Contains(prog));
        if (prog is "new-item" or "ni" && FlagValue(rest, "-name") is { } itemName)
        {
            // the parent is -Path, or the word that is not the name (PowerShell's positional Path)
            var parentPath = FlagValue(rest, "-path") ?? args.FirstOrDefault(a => a != itemName);
            return NewTool(parentPath is null ? itemName : parentPath + "/" + itemName, dir, ctx);
        }
        // a named path wins; else the first word names the file and a second is the text it writes
        if (WritesToItsFirstWord.Contains(prog))
        {
            var named = FlagValue(rest, "-path") ?? FlagValue(rest, "-literalpath") ?? FlagValue(rest, "-filepath");
            return named is not null ? NewTool(named, dir, ctx) : args.Count > 0 ? NewTool(args[0], dir, ctx) : null;
        }
        if (NamesItsTarget.Contains(prog)) return args.Select(a => NewTool(a, dir, ctx)).FirstOrDefault(n => n is not null);
        string? dest;
        IEnumerable<string> sources;
        if (prog == "robocopy" && args.Count >= 2)
        {
            dest = args[1];
            sources = args.Skip(2);
        }
        else if (Renames.Contains(prog) && args.Count >= 2)
        {
            // Rename-Item and ren take a bare new name, beside the old file
            var name = args[1];
            var parent = name.IndexOfAny(new[] { '/', '\\' }) < 0 ? Path.GetDirectoryName(args[0].Replace('\\', '/')) : null;
            return NewTool(string.IsNullOrEmpty(parent) ? name : parent + "/" + name, dir, ctx);
        }
        else if (CopiesToALastWord.Contains(prog) && args.Count >= 1)
        {
            dest = DestinationFlag(rest) ?? args[^1];
            sources = args.Where(a => !ReferenceEquals(a, dest) && a != dest);
        }
        else return null;
        if (NewTool(dest, dir, ctx) is { } direct) return direct;
        // a copy INTO a folder: the file it makes takes the source's name
        var folder = dir is null && !IsRooted(dest) ? null : CommandSegments.ResolvePath(dest, dir ?? Path.GetTempPath(), ctx.Shell);
        if (folder is null || !Directory.Exists(folder)) return null;
        foreach (var s in sources)
        {
            if (!s.EndsWith(".py", StringComparison.OrdinalIgnoreCase) && !s.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) continue;
            var inside = NewTool(Path.Combine(folder, Path.GetFileName(s.Replace('\\', '/'))), dir, ctx);
            if (inside is not null) return inside;
        }
        return null;
    }

    private static string? DestinationFlag(List<string> rest)
    {
        for (var i = 0; i + 1 < rest.Count; i++)
            if (rest[i].StartsWith("-dest", StringComparison.OrdinalIgnoreCase)) return rest[i + 1];
        return null;
    }

    private static string? FlagValue(List<string> rest, string flag)
    {
        for (var i = 0; i + 1 < rest.Count; i++)
            if (rest[i].Equals(flag, StringComparison.OrdinalIgnoreCase)) return rest[i + 1];
        return null;
    }

    /// <summary>The words after the first that are not flags, nor the value of a flag that holds text rather than a path. For a
    /// cmd copy, a /Y or /R:3 is a switch; a path like /c/x has a second slash and is not.</summary>
    private static List<string> Args(List<string> words, bool cmdSwitches = false)
    {
        var args = new List<string>();
        for (var i = 1; i < words.Count; i++)
        {
            var w = words[i];
            if (w.Length == 0) continue;
            if (cmdSwitches && CmdSwitch.IsMatch(w)) continue;
            if (w.StartsWith('-'))
            {
                if (ValueFlags.Contains(w.ToLowerInvariant())) i++;
                continue;
            }
            args.Add(w);
        }
        return args;
    }

    private static string Prog(string word)
    {
        var name = word.Replace('\\', '/').Split('/')[^1].ToLowerInvariant();
        return name.EndsWith(".exe", StringComparison.Ordinal) ? name[..^4] : name;
    }

    private static readonly Regex BashAssign = new(
        @"\A(?:export\s+)?(?<n>[A-Za-z_]\w*)=(?:""(?<v>[^""$`\\]*)""|'(?<v>[^']*)'|(?<v>[^\s""'$`\\]*))\s*\z", RegexOptions.CultureInvariant);
    private static readonly Regex BashAnyAssign = new(@"\A(?:export\s+)?(?<n>[A-Za-z_]\w*)=", RegexOptions.CultureInvariant);
    private static readonly Regex PsAssign = new(
        @"\A\$(?<n>[A-Za-z_]\w*)\s*=\s*(?:""(?<v>[^""$`]*)""|'(?<v>(?:[^']|'')*)')\s*\z", RegexOptions.CultureInvariant);
    private static readonly Regex PsAnyAssign = new(@"\A\$(?<n>[A-Za-z_]\w*)\s*=(?!=)", RegexOptions.CultureInvariant);

    /// <summary>D9 W9.5: a segment that is only a variable assignment: (name, its literal value), or (name, null) when the
    /// value is built at run time (S=$(pick), $d = Get-X) and so is unknown from here on. Null = not an assignment.</summary>
    internal static (string Name, string? Value)? Assignment(string seg, Shell shell)
    {
        var s = seg.Trim();
        if (shell == Shell.PowerShell)
        {
            if (PsAssign.Match(s) is { Success: true } p) return (p.Groups["n"].Value, p.Groups["v"].Value.Replace("''", "'"));
            return PsAnyAssign.Match(s) is { Success: true } q ? (q.Groups["n"].Value, null) : null;
        }
        if (shell != Shell.Bash) return null;
        if (BashAssign.Match(s) is { Success: true } b) return (b.Groups["n"].Value, b.Groups["v"].Value);
        // S=$(pick) arrives as the segment "S=$" (the substitution is its own segment); S="$X/y" is one quoted word
        var words = CommandSegments.Words(Regex.Replace(s, @"\Aexport\s+", ""));
        return words.Count == 1 && BashAnyAssign.Match(s) is { Success: true } c ? (c.Groups["n"].Value, null) : null;
    }

    /// <summary>D9 W9.5: $NAME and ${NAME} replaced by a literal value assigned earlier in the same command (outside single
    /// quotes, which keep $ literal in both shells). An unknown variable stays as written, so the path is not read.</summary>
    internal static string Expand(string seg, IReadOnlyDictionary<string, string> vars)
    {
        if (vars.Count == 0 || !seg.Contains('$')) return seg;
        var sb = new StringBuilder();
        var sq = false;
        for (var i = 0; i < seg.Length; i++)
        {
            var ch = seg[i];
            if (ch == '\'') { sq = !sq; sb.Append(ch); continue; }
            if (ch != '$' || sq) { sb.Append(ch); continue; }
            var m = Regex.Match(seg[(i + 1)..], @"\A(?:\{(?<n>[A-Za-z_]\w*)\}|(?<n>[A-Za-z_]\w*))");
            if (m.Success && vars.TryGetValue(m.Groups["n"].Value, out var val)) { sb.Append(val); i += m.Length; continue; }
            sb.Append(ch);
        }
        return sb.ToString();
    }

    private static string Clip(string s)
    {
        var one = s.Split('\n')[0];
        return one.Length <= 160 ? one : one[..157] + "...";
    }

    /// <summary>A segment's words with quotes removed, and the targets of its redirects (a '>' outside quotes). A 2> or *> is a
    /// redirect like any other; what it names is judged the same way.</summary>
    internal static (List<string> Words, List<string> Redirects) Parse(string seg, Shell shell)
    {
        var words = new List<string>();
        var redirects = new List<string>();
        var cur = new StringBuilder();
        var any = false;
        var nextIsRedirect = false;
        char q = '\0';
        void Flush()
        {
            if (!any && cur.Length == 0) return;
            if (nextIsRedirect) { redirects.Add(cur.ToString()); nextIsRedirect = false; }
            else words.Add(cur.ToString());
            cur.Clear();
            any = false;
        }
        for (var i = 0; i < seg.Length; i++)
        {
            var ch = seg[i];
            var next = i + 1 < seg.Length ? seg[i + 1] : '\0';
            if (q != '\0')
            {
                if (ch == q) { q = '\0'; continue; }
                if (q == '"' && shell == Shell.Bash && ch == '\\' && next == '"') { cur.Append('"'); i++; continue; }
                if (q == '"' && shell == Shell.PowerShell && ch == '`' && next != '\0') { cur.Append(next); i++; continue; }
                cur.Append(ch);
                continue;
            }
            // a comment runs to the end of the segment: a # at the start of a word, outside quotes, in bash or PowerShell
            if (ch == '#' && shell != Shell.Cmd && cur.Length == 0 && !any) break;
            if (ch is '"' or '\'' && !(ch == '\'' && shell == Shell.Cmd)) { q = ch; any = true; continue; }
            if (shell == Shell.Bash && ch == '\\' && next == ' ') { cur.Append(' '); i++; continue; }
            if (shell == Shell.PowerShell && ch == '`' && next != '\0') { cur.Append(next); i++; continue; }
            if (ch == '>')
            {
                // the stream number or * in front of it is part of the operator
                if (cur.Length > 0 && !any && cur.ToString().All(c => char.IsDigit(c) || c == '*')) cur.Clear();
                else Flush();
                if (next == '>') i++;
                nextIsRedirect = true;
                continue;
            }
            if (char.IsWhiteSpace(ch)) { Flush(); continue; }
            cur.Append(ch);
        }
        Flush();
        return (words, redirects);
    }
}
