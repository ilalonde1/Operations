using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// Three commands that destroy work or walk the share, refused inside kor enforce (Ian, 30 Dec 2026, #168665: one short list of
/// commands never allowed): a recursive walk of a network share (<see cref="ShareWalk"/>), a discard of uncommitted work that is not
/// the session's own (<see cref="Discard"/>), and git reset --hard / git clean (<see cref="HardReset"/>). Each refusal logs to
/// oversight.GuardRefusal under Guard 'bash' with its reason's first sentence as its Rule. A SQL client with no timeout and a kill
/// by name are brain.Check rows (kor check-add), not here.
/// Each rule's own summary says what it checks, what it does not, and a same-class fault it would miss.
/// </summary>
public static class BashGuard
{
    public const string GuardName = "bash";

    /// <summary>What the hook knows about the call besides its command.</summary>
    public sealed record Context(string? Cwd, string? Session, string? TranscriptPath);

    /// <summary>A refusal: the rule (the reason's first sentence), the full reason, and what to log as Matched.</summary>
    public sealed record Refusal(string Rule, string Reason, string Matched);

    private static readonly TimeSpan Rx = TimeSpan.FromSeconds(1);
    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>The refusal for this call, or null. A fault in reading the command allows (logged by the caller).</summary>
    public static Refusal? Decide(string tool, string command, Context ctx)
    {
        if (tool is not ("Bash" or "PowerShell") || string.IsNullOrEmpty(command)) return null;
        var shell = tool == "PowerShell" ? Shell.PowerShell : Shell.Bash;
        var pieces = Pieces(command, shell);
        return ShareWalk(command, shell)
               ?? Discard(command, shell, pieces, ctx)
               ?? HardReset(command, shell, pieces, ctx);
    }

    /// <summary>The logged rule name: the reason up to its first ". ", at most 200 characters.</summary>
    public static string RuleOf(string reason)
    {
        var i = reason.IndexOf(". ", StringComparison.Ordinal);
        var s = i < 0 ? reason : reason[..i];
        return s.Length <= 200 ? s : s[..200];
    }

    private static Refusal Refuse(string reason, string matched) => new(RuleOf(reason), reason, matched);

    // ---- the command's structure --------------------------------------------------------------------------------------

    /// <summary>A top-level piece of the command (original text) and the separator after it: | || &amp;&amp; ; &amp; newline ( ) { }
    /// (PowerShell) or ` (bash), "" at the end. Split on <see cref="ShellText.Neutralise"/>'s copy, so a separator in a quote,
    /// a heredoc body or a comment is data; 2&gt;&amp;1 and &amp;&gt; are redirects.</summary>
    internal sealed record Piece(string Text, int Start, string After)
    {
        public string Head => BashGuard.Head(Text);
    }

    internal static List<Piece> Pieces(string command, Shell shell)
    {
        var neutral = ShellText.Neutralise(command, shell).Neutral;
        var text = command.Replace('\r', ' ');
        var list = new List<Piece>();
        var start = 0;
        for (var i = 0; i <= neutral.Length; i++)
        {
            string sep;
            var len = 1;
            if (i == neutral.Length) sep = "";
            else
            {
                var ch = neutral[i];
                if (!ShellText.IsSeparator(ch, shell)) continue;
                if (ch == '&' && ((i > 0 && neutral[i - 1] == '>') || (i + 1 < neutral.Length && neutral[i + 1] == '>'))) continue;
                if (ch is '|' or '&' && i + 1 < neutral.Length && neutral[i + 1] == ch) { sep = new string(ch, 2); len = 2; }
                else sep = ch.ToString();
            }
            // a piece whose neutral text is blank is data (a heredoc body line, a comment): no command (as CommandSegments.Split)
            var end = Math.Min(i, text.Length);
            list.Add(new Piece(string.IsNullOrWhiteSpace(neutral[start..Math.Min(i, neutral.Length)]) ? "" : text[start..end], start, sep));
            i += len - 1;
            start = i + 1;
        }
        return list;
    }

    // env assignments and wrappers in front of the program (timeout N, time, env, nice, command, sudo, nohup, exec, do/then/else,
    // a group's '{', '!', PowerShell's call operator '&')
    private static readonly Regex HeadPrefix = new(
        @"\A\s*(?:(?:[A-Za-z_]\w*=(?:""[^""]*""|'[^']*'|[^\s;&|]*)|timeout(?:\s+-\S+)*\s+\S+|time|env|nice|command|sudo|nohup|exec|builtin|then|else|do|!|\{|&)\s+)*",
        RegexOptions.CultureInvariant, Rx);

    /// <summary>The piece from its program on (wrappers and env assignments skipped), trimmed.</summary>
    internal static string Head(string piece)
    {
        var m = HeadPrefix.Match(piece);
        return piece[m.Length..].Trim();
    }

    /// <summary>Words, quotes removed: bash unescapes \x outside quotes and \" \\ \$ \` inside "..."; PowerShell's ` escapes.</summary>
    internal static List<string> Words(string s, Shell shell)
    {
        var words = new List<string>();
        var sb = new StringBuilder();
        char q = '\0';
        var any = false;
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (q == '\'')
            {
                if (ch == '\'') q = '\0'; else sb.Append(ch);
                continue;
            }
            if (q == '"')
            {
                if (ch == '"') { q = '\0'; continue; }
                if (shell == Shell.Bash && ch == '\\' && i + 1 < s.Length && s[i + 1] is '"' or '\\' or '$' or '`') { sb.Append(s[++i]); continue; }
                if (shell == Shell.PowerShell && ch == '`' && i + 1 < s.Length) { sb.Append(s[++i]); continue; }
                sb.Append(ch);
                continue;
            }
            if (ch is '"' or '\'') { q = ch; any = true; continue; }
            if (shell == Shell.Bash && ch == '\\' && i + 1 < s.Length && !char.IsWhiteSpace(s[i + 1])) { sb.Append(s[++i]); continue; }
            if (char.IsWhiteSpace(ch)) { if (any || sb.Length > 0) words.Add(sb.ToString()); sb.Clear(); any = false; continue; }
            sb.Append(ch);
        }
        if (any || sb.Length > 0) words.Add(sb.ToString());
        return words;
    }

    /// <summary>The program's name: the first word's file name, lower case, without .exe.</summary>
    internal static string Program(string firstWord)
    {
        var n = firstWord.Replace('\\', '/').Split('/')[^1].ToLowerInvariant();
        return n.EndsWith(".exe", StringComparison.Ordinal) ? n[..^4] : n;
    }

    private static readonly Regex ChangeDir = new(@"\A(?:cd|Set-Location|sl|pushd|chdir)(?:\s+-(?:Path|LiteralPath))?\s+(?<d>.+?)\s*\z", I, Rx);

    /// <summary>The folder a piece runs in: the hook's cwd moved by every cd / Set-Location / pushd piece before it.</summary>
    /// <param name="command">D9 W15: when given, a literal variable assigned earlier in it ($W, ${W}) is expanded in a cd target.</param>
    internal static string? DirAt(List<Piece> pieces, int index, string? cwd, Shell shell, string? command = null)
    {
        var dir = cwd;
        for (var k = 0; k < index; k++)
        {
            if (ChangeDir.Match(pieces[k].Head) is not { Success: true } cd) continue;
            var w = Words(cd.Groups["d"].Value, shell);
            if (w.Count == 0) continue;
            var target = command is null ? w[0] : Expand(w[0], command[..Math.Min(command.Length, pieces[k].Start)]);
            dir = dir is null && !Rooted(target) ? null : CommandSegments.ResolvePath(target, dir ?? "C:/", shell);
        }
        return dir;
    }

    private static bool Rooted(string p) => Regex.IsMatch(p, @"\A(?:[A-Za-z]:|/[A-Za-z]/|/[A-Za-z]\z|\\\\|//|~)", RegexOptions.None, Rx);

    /// <summary>Whether a folder's git root is a linked worktree (its .git is a FILE): the discard rule's test.</summary>
    internal static bool InWorktree(string? path) => GitRoot(path) is { } root && File.Exists(Path.Combine(root, ".git"));

    /// <summary>The git root above a folder (a .git folder, or the .git FILE of a worktree), or null.</summary>
    internal static string? GitRoot(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        try
        {
            var d = Path.GetFullPath(Win(path));
            if (File.Exists(d)) d = Path.GetDirectoryName(d)!;
            while (true)
            {
                if (Path.Exists(Path.Combine(d, ".git"))) return d;
                var up = Path.GetDirectoryName(d);
                if (up is null || up == d) return null;
                d = up;
            }
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A Git Bash /c/x path as C:/x; anything else as given.</summary>
    internal static string Win(string p) =>
        Regex.Match(p, @"\A/([A-Za-z])/(.*)\z", RegexOptions.Singleline, Rx) is { Success: true } m ? $"{m.Groups[1].Value.ToUpperInvariant()}:/{m.Groups[2].Value}" : p;

    // ---- 1. a recursive walk of a network share -------------------------------------------------------------------------

    public const string WalkReason =
        "A recursive walk of a network share from this PC (Mistake 120, 2 Nov: 50,352 files of the fs01 IT archive walked file by " +
        "file over the VPN). Run it ON the target - Invoke-CimMethod -ComputerName <host> -ClassName Win32_Process -MethodName " +
        "Create -Arguments @{CommandLine='<the walk, on its local path, writing one result file>'} - and read that one result back " +
        "(memory feedback_run_on_the_target_never_chatty_over_vpn). Allowed: one folder's listing without a recurse flag, find " +
        "-maxdepth 3 (or Get-ChildItem -Depth 3) or less, and a recursive walk of one deep folder (5 or more levels below the " +
        "host) that is not under kor-runner or Users.";

    private static readonly Regex Unc = new(@"\A(?://|\\\\)(?<host>[A-Za-z][\w.$-]*|\d+\.[\d.]+)[/\\](?<rest>.*)\z", RegexOptions.Singleline | RegexOptions.CultureInvariant, Rx);
    private static readonly string[] LargeTrees = { "kor-runner", "users" };

    /// <summary>
    /// The three Python walk rules as one, NARROWED 14 Dec (judged 9 R / 19 W since 21 Nov): every 9 right one walked a big
    /// tree unbounded - a runner set (2,465 files), every user profile, the archive root, the deploy year folders - while the
    /// wrong ones were find -maxdepth 2-3, a dated archive subfolder or one handoff folder, a copy, a local walk, or a mention.
    /// CHECKS, per command segment (a quoted mention, heredoc or commit message is no segment; bash -c / pwsh -Command are
    /// unwrapped): find; bash ls -R; Get-ChildItem / gci / dir / PowerShell ls with -r or -Recurse*; cmd dir /s; tree;
    /// robocopy /L with /S or /E; du - with a UNC argument (//host/x or \\host\x). REFUSES unless bounded (find -maxdepth,
    /// Get-ChildItem -Depth, robocopy /LEV: of 3 or less; du is never bounded), when the UNC path is under kor-runner or Users,
    /// or is 4 or fewer levels below the host (share name counted: \\Kor-fs01\E$\IT\archive is 3).
    /// DOES NOT: see a walk inside a script file, through a variable or a mapped drive letter, or .NET EnumerateFiles; know
    /// a folder's real size (a shallow small folder is refused - 11811, judged wrong, stays refused; a deep big one passes). Nor an os.walk in inline Python.
    /// SAME-CLASS MISS: Get-ChildItem -Recurse of \\host\share\a\b\c\big (5 levels, not under kor-runner) walks it whole.
    /// </summary>
    internal static Refusal? ShareWalk(string command, Shell shell)
    {
        foreach (var seg in CommandSegments.Of(command, shell, null, readScripts: false))
        {
            var w = Words(seg.Text, seg.Shell);
            if (w.Count == 0) continue;
            var prog = Program(w[0]);
            var ps = seg.Shell == Shell.PowerShell;
            bool Opt(string rx) => w.Skip(1).Any(x => Regex.IsMatch(x, rx, I, Rx));
            int? Num(string rx)
            {
                for (var k = 1; k < w.Count; k++)
                {
                    var m = Regex.Match(w[k], rx, I, Rx);
                    if (!m.Success) continue;
                    var v = m.Groups["n"].Success && m.Groups["n"].Value.Length > 0 ? m.Groups["n"].Value : k + 1 < w.Count ? w[k + 1] : "";
                    if (int.TryParse(v, out var n)) return n;
                }
                return null;
            }
            bool walk;
            int? depth = null;
            switch (prog)
            {
                case "find": walk = true; depth = Num(@"\A-maxdepth(?<n>)\z"); break;
                case "ls" when !ps: walk = Opt(@"\A-[A-Za-z]*R[A-Za-z]*\z|\A--recursive\z"); break;
                case "get-childitem" or "gci" or "ls" or "dir" when ps:
                    walk = Opt(@"\A-r(?:ecurse\w*)?(?::\$true)?\z"); depth = Num(@"\A-Depth(?::(?<n>\d+))?\z"); break;
                case "dir" when seg.Shell == Shell.Cmd: walk = Opt(@"\A/s\z"); break;
                case "dir": walk = Opt(@"\A-[A-Za-z]*R[A-Za-z]*\z|\A--recursive\z"); break;
                case "tree": walk = true; break;
                case "robocopy": walk = Opt(@"\A/L\z") && Opt(@"\A/(?:S|E)\z"); depth = Num(@"\A/LEV:(?<n>\d+)\z"); break;
                case "du": walk = true; break;
                default: walk = false; break;
            }
            if (!walk || depth is <= 3) continue;
            foreach (var arg in w.Skip(1))
            {
                if (Unc.Match(arg) is not { Success: true } u) continue;
                var parts = u.Groups["rest"].Value.Split('/', '\\').Where(p => p.Length > 0).ToList();
                if (parts.Count <= 4 || parts.Any(p => LargeTrees.Contains(p.ToLowerInvariant())))
                    return Refuse(WalkReason, seg.Text);
            }
        }
        return null;
    }

    // ---- 2. a discard of uncommitted work -------------------------------------------------------------------------------

    public const string DiscardReason =
        "git checkout/restore -- discards uncommitted work with no undo, and another session may own it. Use: git stash push -- " +
        "<paths>, or save each path first in the same command (git diff -- <paths> > file, or cp). Allowed since 14 Dec: a " +
        "discard in a worktree (not a shared main checkout), or of paths this session itself edited (its Edit/Write calls or a " +
        "write command naming the path, read from its own transcript), or after a whole-tree git diff > file; since 26 Dec (D9) " +
        "a restore of tracked files that are deleted from the tree and unchanged in the index, by name or as the loop variable of " +
        "`git status --porcelain | grep '^ D' | cut -c4- | while read -r f; do git checkout -- \"$f\"; done`.";

    private static readonly Regex DiscardCall = new(
        @"\Agit(?:\s+-C\s+(?<c>""[^""]*""|'[^']*'|\S+))?\s+(?:checkout|restore)\s+--(?=\s|\z)(?<paths>.*)\z", RegexOptions.Singleline | I, Rx);
    private static readonly Regex StashAll = new(@"git\s+stash(?:\s+push)?\s*(?:\z|[;&|)\n])", I, Rx);
    private static readonly Regex Save = new(
        @"git\s+stash\s+(?:push|save)\b|(?:^|[;&|(\n]\s*|\bdo\s+|\bthen\s+)(?:cp|Copy-Item)\b" +
        @"|git\s+(?:diff|show)\b(?![^;&|\n]*--(?:stat|shortstat|numstat|name-only|name-status)\b)[^;&|\n]*?(?<![\d&>])>{1,2}(?!&)",
        RegexOptions.Multiline | I, Rx);
    // a whole-tree save: git diff (options only, no pathspec) redirected to a file keeps every path (15337, 16592)
    private static readonly Regex WholeSave = new(@"git\s+diff(?:\s+(?:-\S+|HEAD))*\s*>{1,2}\s*[^\s&]", I, Rx);

    /// <summary>
    /// NARROWED 14 Dec (judged 2 R / 16 W since 21 Nov): both rights (16116, 16544) reverted a file in the shared KOR.Drafter
    /// checkout that the session had never edited; the wrongs reverted the session's own edits, in its own worktree, or after
    /// saving a whole-tree diff, or were a mention in a heredoc.
    /// CHECKS: each top-level `git [-C d] checkout|restore -- paths`. ALLOWS: Python's save-first (a git stash, a cp / Copy-Item,
    /// or a git diff/show &gt; file, before it, naming every path), a whole-tree `git diff &gt; file` before it, a target folder
    /// whose git root is a worktree (.git is a file), and paths every one of which this session edited before this call (its
    /// transcript: Edit / Write / MultiEdit / NotebookEdit file_path, or a Bash/PowerShell command naming the path with a
    /// write: sed -i, Set-Content, Out-File, &gt;, cp, mv, git apply...). REFUSES the rest - a path not the session's own in a
    /// main checkout, or anywhere it cannot be told.
    /// DOES NOT: prove another session has not ALSO edited the same file since (two sessions on one file both pass); see a
    /// path through a variable it cannot expand; read a transcript it is not given (then nothing is own).
    /// SAME-CLASS MISS: a session that edited a file, then another session edits it too - the first one's discard passes.
    /// </summary>
    internal static Refusal? Discard(string command, Shell shell, List<Piece> pieces, Context ctx)
    {
        var neutral = ShellText.Neutralise(command, shell).Neutral;
        for (var k = 0; k < pieces.Count; k++)
        {
            var head = pieces[k].Head;
            if (DiscardCall.Match(head) is not { Success: true } m) continue;
            var paths = Words(m.Groups["paths"].Value, shell).Select(p => Expand(p, command[..pieces[k].Start])).ToList();
            var at = pieces[k].Start;
            var before = command[..at];
            var nBefore = neutral[..Math.Min(at, neutral.Length)];
            if (StashAll.IsMatch(nBefore) || WholeSave.IsMatch(nBefore)) continue;
            if (paths.Count > 0 && Save.IsMatch(nBefore) &&
                paths.All(p => Regex.IsMatch(before, @"(?<![\w./\\-])" + Regex.Escape(p) + @"(?![\w./\\-])", RegexOptions.None, Rx))) continue;
            // review 7237: no variable expansion here (as at the pin) - a $W a subshell or loop rebinds would move the worktree pass
            var dir = DirAt(pieces, k, ctx.Cwd, shell);
            if (m.Groups["c"].Success && Words(m.Groups["c"].Value, shell) is { Count: > 0 } c)
                dir = CommandSegments.ResolvePath(c[0], dir ?? "C:/", shell);
            var root = GitRoot(dir);
            if (InWorktree(dir)) continue;   // a worktree: not a shared checkout
            if (paths.Count > 0 && paths.All(p => !p.Contains('$')) && OwnPaths(ctx.TranscriptPath, command) is { } own
                && paths.All(p => own.Contains(p, root, dir))) continue;
            if (RestoresOnlyDeleted(paths, command, shell, dir, at, m.Groups["c"].Success ? m.Groups["c"].Value : "")) continue;
            return Refuse(DiscardReason, head);
        }
        return null;
    }

    /// <summary>$name / ${name} from a literal name=value (bash) or $name = 'value' (PowerShell) earlier in the command - only when
    /// that literal is the LAST assignment of the name before here (review 7108: `W=C:/x; W=$(git rev-parse ...); cd "$W"` is
    /// unknown, not C:/x).</summary>
    private static string Expand(string word, string before)
    {
        return Regex.Replace(word, @"\$\{?(?<n>[A-Za-z_]\w*)\}?", v =>
        {
            var n = Regex.Escape(v.Groups["n"].Value);
            var a = Regex.Matches(before, @"(?:^|[\s;&|(])\$?" + n + @"\s*=\s*(?:""(?<v>[^""$`]*)""|'(?<v>[^']*)'|(?<v>[^\s;&|$`""']+))(?=[\s;&|)]|\z)", RegexOptions.None, Rx);
            var any = Regex.Matches(before, @"(?:^|[\s;&|(])\$?" + n + @"\s*=", RegexOptions.None, Rx);
            return a.Count > 0 && any[^1].Index == a[^1].Index ? a[^1].Groups["v"].Value : v.Value;
        }, RegexOptions.None, Rx);
    }

    // ---- 3. git reset --hard / git clean --------------------------------------------------------------------------------

    public const string ResetReason =
        "git reset --hard / git clean destroys uncommitted work with no undo. Use: git stash push. Allowed: in a clean agent " +
        "worktree (.claude/worktrees/agent-*, git status shows nothing), where there is nothing to lose; since 26 Dec (D9) a " +
        "reset --hard (not a clean) in a clean linked worktree reached by git -C <rooted folder>, or by one rooted cd that is the " +
        "command's first statement (literal assignments only before it).";

    private static readonly Regex ResetCall = new(
        @"\Agit(?:\s+-C\s+(?<c>""[^""]*""|'[^']*'|\S+))?\s+(?:reset\b(?=[^\n]*?\s--hard\b)|clean\s+-\w*[dfx])", I, Rx);

    /// <summary>
    /// NARROWED 14 Dec (judged 0 R / 5 W since 21 Nov): 4 were helpers resetting their own fresh agent worktree to the base
    /// commit, 1 a mention in a node argument. CHECKS: a top-level `git [-C d] reset ... --hard` or `git clean -[dfx]`.
    /// ALLOWS: a target folder under .claude/worktrees/agent-* that is clean (git status --porcelain prints nothing) or no
    /// longer exists (the command fails at cd and destroys nothing). A mention in quotes is no segment. D9 W15.1 (26 Dec): also a
    /// `reset --hard` - never a `git clean`, whose -x deletes ignored files git status does not list - in any linked worktree (its
    /// .git is a file) whose status is clean, reached by a rooted git -C or by ONE rooted cd that is the command's first statement
    /// (only literal assignments before it; see the grammar at the call). $W is expanded. 22338 (worktree add, then cd) stays refused.
    /// DOES NOT: check the worktree belongs to THIS agent (a clean worktree has nothing to lose either way); allow a reset in a
    /// main checkout, however clean; see ignored files (a reset keeps them). SAME-CLASS MISS: git checkout -f / git switch --discard-changes destroy work too and are
    /// not looked at.
    /// </summary>
    internal static Refusal? HardReset(string command, Shell shell, List<Piece> pieces, Context ctx)
    {
        for (var k = 0; k < pieces.Count; k++)
        {
            var head = pieces[k].Head;
            if (ResetCall.Match(head) is not { Success: true } m) continue;
            var dir = DirAt(pieces, k, ctx.Cwd, shell, command);
            if (m.Groups["c"].Success && Words(m.Groups["c"].Value, shell) is { Count: > 0 } c)
                dir = CommandSegments.ResolvePath(Expand(c[0], command[..pieces[k].Start]), dir ?? "C:/", shell);
            if (dir is not null && dir.Replace('\\', '/').Contains("/.claude/worktrees/agent-", StringComparison.OrdinalIgnoreCase)
                && (!Directory.Exists(dir) || Git.Run(dir, "status", "--porcelain") is { } s && s.Trim().Length == 0))
                continue;
            // D9 W15.1 (F5.3: 21371, 22768, 23220 - named fin-* worktrees). After seven review rounds (7046-7178) each found another
            // way a cd may not be in force at the reset, the class is stated once (office rule 10) and the pass is a GRAMMAR that is
            // safe by construction: a reset --hard (never a clean) in a LINKED worktree (its .git is a file) that is clean now, whose
            // folder is set either by a rooted `git -C <folder>`, or by exactly ONE cd in the command that is its first statement
            // (only literal assignments before it), has a rooted target, and ends with ; newline or &&. Nothing can skip that cd or
            // undo it: no condition, brace, subshell, earlier cd or popd exists in front of it. 22338 (a worktree made by the same
            // command, then a relative cd) is KEPT refused: its pass could not be made safe lexically (reviews 7082, 7133, 7178).
            var reset = Regex.IsMatch(m.Value, @"\sreset\b", RegexOptions.None, Rx);
            // review 7202: a LITERAL rooted folder only - a variable can be rebound by a loop or a read that Expand does not see
            var rootedC = m.Groups["c"].Success && Words(m.Groups["c"].Value, shell) is { Count: 1 } cw && !cw[0].Contains('$') && !cw[0].Contains('%') && Rooted(cw[0]);
            if (reset && dir is not null && Directory.Exists(dir) && InWorktree(dir) && (rootedC || OneFirstCd(pieces, k, command, shell))
                && Capture.Git.Exec(dir, TimeSpan.FromSeconds(10), "status", "--porcelain") is { Ok: true } st && st.Stdout!.Trim().Length == 0)
                continue;
            return Refuse(ResetReason, head);
        }
        return null;
    }

    private static readonly Regex LiteralAssignment = new(
        @"\A\s*(?:export\s+)?[A-Za-z_]\w*=(?:""[^""$`\\]*""|'[^']*'|[^\s;&|$`""'\\()]*)\s*\z", RegexOptions.CultureInvariant, Rx);

    /// <summary>D9 W15.1: is the folder piece k runs in set by exactly one cd, the command's first statement after literal
    /// assignments only, rooted (after a literal $W is expanded), ended by ; newline or &amp;&amp;?</summary>
    private static bool OneFirstCd(List<Piece> pieces, int k, string command, Shell shell)
    {
        var cds = Enumerable.Range(0, k).Where(x => ChangeDir.IsMatch(pieces[x].Head)
            || Regex.IsMatch(pieces[x].Head, @"\A(?:popd|pushd|Pop-Location|Push-Location|cd|chdir|sl)\b", I, Rx)).ToList();   // review 7202: every folder change counts
        if (cds.Count != 1) return false;
        var c = cds[0];
        if (ChangeDir.Match(pieces[c].Head) is not { Success: true } cd
            || !Regex.IsMatch(pieces[c].Text, @"\A\s*(?:cd|pushd|chdir|Set-Location|sl)\s", I, Rx)) return false;
        if (pieces[c].After is not (";" or "\n" or "&&")) return false;
        for (var x = 0; x < c; x++)
            if (pieces[x].After is not (";" or "\n") || (pieces[x].Text.Trim().Length > 0 && !LiteralAssignment.IsMatch(pieces[x].Text)))
                return false;
        var w = Words(cd.Groups["d"].Value, shell);
        return w.Count == 1 && Rooted(Expand(w[0], command[..pieces[c].Start]));
    }

    private static readonly Regex DeletedList = new(
        // exactly these listings, no other flag (review 7053: `grep -v '^ D'` is the opposite list); then at most `| cut -c N-`
        // and straight into the loop, in ONE pipeline (no ; or & between: a harmless listing must not vouch for another)
        @"\bgit(?:\s+-C\s+(?<lc>""[^""]*""|'[^']*'|\S+))?\s+(?:status\s+--porcelain\s*\|\s*grep\s+['""]\^ D['""]|ls-files\s+(?:-d|--deleted)|diff\s+--name-only\s+--diff-filter=D)(?:\s*\|\s*cut\s+-c\s*\d+-)?\s*\|\s*", I, Rx);

    /// <summary>D9 W15.2 (F5.5, 20803): a restore that loses nothing - every path tracked, MISSING from the working tree and with
    /// its index entry the same as HEAD's (the restored file is exactly the committed one, and no working-tree edit exists to be
    /// lost); or a loop variable fed only from a list of deleted files (`git status --porcelain | grep '^ D' | ... | while read -r
    /// f`, `ls-files -d`, `diff --diff-filter=D`). Kept refused: 20790 (`git checkout -- $f` of a file that exists, edited).</summary>
    private static bool RestoresOnlyDeleted(List<string> paths, string command, Shell shell, string? dir, int at, string checkoutC = "")
    {
        if (paths.Count == 0) return false;
        var before = command[..Math.Min(at, command.Length)];
        foreach (var p in paths)
        {
            if (Regex.Match(p, @"\A\$\{?(?<n>[A-Za-z_]\w*)\}?\z", RegexOptions.None, Rx) is { Success: true } v)
            {
                // review 7108: the checkout must be INSIDE the loop the deleted list feeds - the last `while read f` before it,
                // with that list straight in front of it, and no `done` and no other assignment of f between the loop and here
                var n = Regex.Escape(v.Groups["n"].Value);
                var loops = Regex.Matches(before, @"while\s+(?:IFS=\S*\s+)?read\s+(?:-r\s+)?" + n + @"\b", I, Rx);
                if (loops.Count == 0) return false;
                var loop = loops[^1];
                if (Regex.Match(before[..loop.Index], DeletedList + @"\z", I, Rx) is not { Success: true } list) return false;
                // review 7178: the list must be of the SAME checkout the restore writes - the same -C folder text (or neither has
                // one), and no cd / pushd / Set-Location anywhere in the command to move either of them
                if (!string.Equals(list.Groups["lc"].Value, checkoutC, StringComparison.Ordinal)
                    || Regex.IsMatch(command, @"(?:\A|[;&|(\n{]|\b(?:do|then|else))\s*(?:cd|pushd|popd|chdir|Set-Location|sl|Push-Location|Pop-Location)\b", I, Rx))
                    return false;
                var inside = before[(loop.Index + loop.Length)..];
                // review 7237: and nothing in the loop body may rebind anything - no assignment, for or read (a -C "$O" stays the
                // folder the list was read from)
                if (Regex.IsMatch(inside, @"\bdone\b|\bread\b|\bfor\b|(?:^|[\s;&|(])[A-Za-z_]\w*=", I, Rx)) return false;
                continue;
            }
            // review 7202: a pathspec with magic (:/, :(glob)...) or a leading - is not a file name
            if (p.Contains('$') || p.StartsWith(':') || p.StartsWith('-') || p.IndexOfAny(new[] { '*', '?', '[' }) >= 0) return false;
            if (dir is null || !Directory.Exists(dir)) return false;
            var full = CommandSegments.ResolvePath(p, dir, shell);
            if (full is null || File.Exists(full) || Directory.Exists(full)) return false;
            if (Capture.Git.Exec(dir, TimeSpan.FromSeconds(10), "ls-files", "--error-unmatch", "--", p) is not { Ok: true }) return false;
            if (Capture.Git.Exec(dir, TimeSpan.FromSeconds(10), "diff", "--cached", "--quiet", "--", p) is not { ExitCode: 0 }) return false;
        }
        return true;
    }

    // ---- the discard rule's "the session's own" -------------------------------------------------------------------------

    internal static string Combine(string b, string p)
    {
        try { return Path.GetFullPath(Path.Combine(Win(b), p)); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return p; }
    }

    /// <summary>What this session edited before the current call, read from its own transcript (null = unreadable).</summary>
    internal sealed class Own
    {
        public readonly List<string> Files = new();
        public readonly List<string> Writes = new();

        public bool Contains(string path, string? root, string? dir)
        {
            var p = Norm(path);
            var full = Norm(Combine(dir ?? root ?? "C:/", Win(path)));
            if (Files.Any(f => f == full || f.EndsWith("/" + p.TrimStart('.', '/'), StringComparison.Ordinal))) return true;
            return Writes.Any(w => w.Contains(p.TrimStart('.', '/'), StringComparison.Ordinal));
        }

        internal static string Norm(string s) => s.Replace('\\', '/').ToLowerInvariant();
    }

    /// <summary>The writing forms: also what <see cref="PlanReview.PlanReviewGate"/> reads a lead's own shell writes by.</summary>
    internal static readonly Regex WriteMarker = new(
        @"\bsed\s+(?:-\w+\s+)*-\w*i|\bperl\s+(?:-\S+\s+)*-(?![MmIe])\w*i|\btee\s|Set-Content|Out-File|Add-Content|(?<![\d&<-])>{1,2}\s*[^\s&]|\bcp\s|\bmv\s|Copy-Item|Move-Item|\bgit\s+(?:apply|am|stash\s+(?:pop|apply)|cherry-pick|merge|checkout\s+[^-\s]\S*\s+--)|\bpatch\b",
        I, Rx);

    internal static Own? OwnPaths(string? transcript, string command)
    {
        if (string.IsNullOrEmpty(transcript) || !File.Exists(transcript)) return null;
        var own = new Own();
        var writeIds = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            using var fs = new FileStream(transcript, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new StreamReader(fs);
            string? line;
            while ((line = r.ReadLine()) is not null)
            {
                // the output of the session's own write command names what it wrote (git apply's "Checking patch <path>", 16425)
                if (writeIds.Count > 0 && line.Contains("\"tool_result\"", StringComparison.Ordinal) && writeIds.Any(id => line.Contains(id, StringComparison.Ordinal)))
                {
                    own.Writes.Add(Own.Norm(line));
                    continue;
                }
                if (!line.Contains("\"tool_use\"", StringComparison.Ordinal)) continue;
                JsonDocument doc;
                try { doc = JsonDocument.Parse(line); }
                catch (JsonException) { continue; }
                using (doc)
                {
                    if (!doc.RootElement.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object
                        || !msg.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) continue;
                    foreach (var c in content.EnumerateArray())
                    {
                        if (c.ValueKind != JsonValueKind.Object || !c.TryGetProperty("type", out var ty) || ty.GetString() != "tool_use") continue;
                        if (!c.TryGetProperty("input", out var input) || input.ValueKind != JsonValueKind.Object) continue;
                        var name = c.TryGetProperty("name", out var n) ? n.GetString() : null;
                        if (name is "Bash" or "PowerShell" && input.TryGetProperty("command", out var cmd) && cmd.ValueKind == JsonValueKind.String)
                        {
                            var s = cmd.GetString()!;
                            if (s == command) return own;   // this call: only what came before it counts
                            if (WriteMarker.IsMatch(s))
                            {
                                own.Writes.Add(Own.Norm(s));
                                if (c.TryGetProperty("id", out var id) && id.GetString() is { Length: > 0 } tid) writeIds.Add(tid);
                            }
                        }
                        else if (name is "Edit" or "Write" or "MultiEdit" or "NotebookEdit"
                                 && (input.TryGetProperty("file_path", out var fp) || input.TryGetProperty("notebook_path", out fp)) && fp.ValueKind == JsonValueKind.String)
                            own.Files.Add(Own.Norm(fp.GetString()!));
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return own;
    }
}
