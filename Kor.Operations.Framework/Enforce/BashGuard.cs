using System.Text;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// IAN'S PLAN step 6: Operations tools/claude_bash_guard.py ported to C# inside kor enforce - ONLY the rules the keep-or-cut
/// list kept (Ian's yes #154294, Framework lanes/2026-12-14/KEEP-OR-CUT-14-PY-CHECKS-RESULT.md), each narrowed as judged on
/// the 179 'bash' refusals since 21 Nov. Every refusal logs to oversight.GuardRefusal under Guard 'bash' with the Python
/// rule's first sentence as its Rule, so the history stays comparable.
/// <list type="bullet">
/// <item>KEPT WHOLE: W8 tree busy (<see cref="TreeBusy"/>, with the run records), a publish/deploy script piped
/// (<see cref="PublishPipe"/>), the unfiltered App EngineeringTools.Tests suite (<see cref="AppHang"/>), pipefail (office
/// rule 13, as the Python; restored 14 Dec, <see cref="PipedBuild"/>).</item>
/// <item>NARROWED: heredoc (only a \\host share path in an UNQUOTED heredoc, <see cref="Heredoc"/>); share walks (only unbounded walks of big or shallow
/// trees, <see cref="ShareWalk"/>); discard (only paths not the session's own in a shared checkout, <see cref="Discard"/>);
/// hard reset (a clean agent worktree passes, <see cref="HardReset"/>); slow Core test (a class filter passes,
/// <see cref="SlowCore"/>); full App suite (a deliberate run passes, <see cref="AppSuite"/>).</item>
/// <item>ADDED 25 Dec (row 9645): a wait loop with no time limit (<see cref="WaitLoop"/>) - no brain.Check pattern can see a
/// loop and its sleep together, since a pattern sees one segment.</item>
/// <item>NOT HERE: SQL client with no timeout and kill by name are brain.Check rows (kor check-add); python -c backslashes
/// is retired (the no-inline-Python guard refuses python -c outright).</item>
/// </list>
/// Each rule's own summary says what it checks, what it does not, and a same-class fault it would miss.
/// </summary>
public static partial class BashGuard
{
    public const string GuardName = "bash";

    /// <summary>What the hook knows about the call besides its command.</summary>
    public sealed record Context(string? Cwd, string? Session, string? TranscriptPath, RunRecords? Runs = null);

    /// <summary>A refusal: the rule (the Python rule's first sentence), the full reason, and what to log as Matched.</summary>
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
               ?? HardReset(command, shell, pieces, ctx)
               ?? (shell == Shell.Bash ? Heredoc(command) : null)
               ?? PipedBuild(command, shell, pieces)
               ?? PublishPipe(command, shell, pieces)
               ?? TreeBusy(command, shell, pieces, ctx)
               ?? AppSuite(command, pieces)
               ?? AppHang(command, pieces)
               ?? SlowCore(command, shell, pieces, ctx)
               ?? WaitLoop(command, shell, pieces);
    }

    /// <summary>Python's guard_log rule name: the reason up to its first ". ", at most 200 characters.</summary>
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

    /// <summary>Per character: inside a single-quoted string (bash '...' or PowerShell '...').</summary>
    internal static bool[] SingleQuoted(string s, Shell shell)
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
            dir = dir is null && !Rooted(target) ? null : CommandSegments.ResolvePath(target, dir ?? "C:/");
        }
        return dir;
    }

    private static bool Rooted(string p) => Regex.IsMatch(p, @"\A(?:[A-Za-z]:|/[A-Za-z]/|/[A-Za-z]\z|\\\\|//|~)", RegexOptions.None, Rx);

    /// <summary>Whether a folder's git root is a linked worktree (its .git is a FILE): the discard rule's test, and R4's.</summary>
    internal static bool InWorktree(string? path) => GitRoot(path) is { } root && File.Exists(Path.Combine(root, ".git"));

    /// <summary>Row 10824 (commit-proof R4): whether a folder is in a SHARED main checkout - it exists and its git root holds a .git
    /// FOLDER. Not one: a linked worktree (<see cref="InWorktree"/>), a folder under no git root, and a folder that does not exist
    /// (a removed worktree, or one never made: the command fails there or runs elsewhere). A separate full clone counts as shared.</summary>
    internal static bool SharedCheckout(string? path)
    {
        if (string.IsNullOrEmpty(path) || GitRoot(path) is not { } root || File.Exists(Path.Combine(root, ".git"))) return false;
        try { return Directory.Exists(Path.GetFullPath(Win(path))) && Directory.Exists(Path.Combine(root, ".git")); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException) { return false; }
    }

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
    /// a folder's real size (a shallow small folder is refused - 11811, judged wrong, stays refused; a deep big one passes).
    /// The Python os.walk branch is dropped: inline Python is refused outright by the no-inline-Python guard.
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
            var dir = DirAt(pieces, k, ctx.Cwd, shell, command);
            if (m.Groups["c"].Success && Words(m.Groups["c"].Value, shell) is { Count: > 0 } c)
                dir = CommandSegments.ResolvePath(Expand(c[0], before), dir ?? "C:/");
            var root = GitRoot(dir);
            if (InWorktree(dir)) continue;   // a worktree: not a shared checkout
            if (paths.Count > 0 && paths.All(p => !p.Contains('$')) && OwnPaths(ctx.TranscriptPath, command) is { } own
                && paths.All(p => own.Contains(p, root, dir))) continue;
            if (RestoresOnlyDeleted(paths, command, shell, dir, at)) continue;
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
        "reset --hard (not a clean) in any clean linked worktree, or in one this same command makes with git worktree add.";

    private static readonly Regex ResetCall = new(
        @"\Agit(?:\s+-C\s+(?<c>""[^""]*""|'[^']*'|\S+))?\s+(?:reset\b(?=[^\n]*?\s--hard\b)|clean\s+-\w*[dfx])", I, Rx);

    /// <summary>
    /// NARROWED 14 Dec (judged 0 R / 5 W since 21 Nov): 4 were helpers resetting their own fresh agent worktree to the base
    /// commit, 1 a mention in a node argument. CHECKS: a top-level `git [-C d] reset ... --hard` or `git clean -[dfx]`.
    /// ALLOWS: a target folder under .claude/worktrees/agent-* that is clean (git status --porcelain prints nothing) or no
    /// longer exists (the command fails at cd and destroys nothing). A mention in quotes is no segment. D9 W15.1 (26 Dec): also a
    /// `reset --hard` - never a `git clean`, whose -x deletes ignored files git status does not list - in any linked worktree (its
    /// .git is a file) whose status is clean, or in a folder a `git worktree add` earlier in the command makes; $W is expanded.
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
                dir = CommandSegments.ResolvePath(Expand(c[0], command[..pieces[k].Start]), dir ?? "C:/");
            if (dir is not null && dir.Replace('\\', '/').Contains("/.claude/worktrees/agent-", StringComparison.OrdinalIgnoreCase)
                && (!Directory.Exists(dir) || Git.Run(dir, "status", "--porcelain") is { } s && s.Trim().Length == 0))
                continue;
            // D9 W15.1 (F5.3: 21371, 22338, 22768, 23220 - named fin-* worktrees): any LINKED worktree (its .git is a file)
            // that is clean now, or a folder this same command makes with `git worktree add` (fresh, so nothing to lose)
            // a reset only: `git clean -x` deletes ignored files, which status --porcelain does not list (review 7053)
            var reset = Regex.IsMatch(m.Value, @"\sreset\b", RegexOptions.None, Rx);
            // git -C with a rooted folder: no cd decides where it runs
            var placed = m.Groups["c"].Success && Words(m.Groups["c"].Value, shell) is { Count: > 0 } cw && Rooted(Expand(cw[0], command[..pieces[k].Start])) || CdInScope(pieces, k);
            // review 7120: only when the cd that put the reset there is still in force at the reset (not in a ( ) or $( ) that
            // closed before it, not undone by popd); a cd into a folder that exists now does not fail, so ';' after it is safe
            if (reset && dir is not null && Directory.Exists(dir) && InWorktree(dir) && placed
                && Capture.Git.Exec(dir, TimeSpan.FromSeconds(10), "status", "--porcelain") is { Ok: true } st && st.Stdout!.Trim().Length == 0)
                continue;
            if (reset && dir is not null && !Directory.Exists(dir) && MadeByWorktreeAdd(command, shell, pieces, k, ctx.Cwd, dir)
                && placed && (m.Groups["c"].Success || OnlyIfTheCdWorked(pieces, k))) continue;
            return Refuse(ResetReason, head);
        }
        return null;
    }

    /// <summary>Review 7082: the reset runs only if the last cd before it worked - the cd is joined by &amp;&amp; and so is every step
    /// after it at the top level, up to the reset; steps inside a for/while/until/if/case that the &amp;&amp; guards may use ; (22338:
    /// `cd ../x &amp;&amp; for c in ...; do ...; git reset -q --hard HEAD; done`). A failed `git worktree add` leaves no folder, so the
    /// cd fails and the reset never runs in the checkout the command started in.</summary>
    private static bool OnlyIfTheCdWorked(List<Piece> pieces, int k)
    {
        var cd = Enumerable.Range(0, k).LastOrDefault(x => ChangeDir.IsMatch(pieces[x].Head), -1);
        if (cd < 0 || pieces[cd].After != "&&") return false;
        var depth = 0;
        var parens = 0;   // inside a $( ) or ( ) opened after the cd: its own ; and | are one step of the && chain
        for (var x = cd + 1; x < k; x++)
        {
            var h = pieces[x].Head;
            if (Regex.IsMatch(h, @"\A(?:for|while|until|if|select|case)\b", RegexOptions.None, Rx)) depth++;
            else if (Regex.IsMatch(h, @"\A(?:done|fi|esac)\b", RegexOptions.None, Rx)) depth--;
            var after = pieces[x].After;
            if (after is "(" or "{") { parens++; continue; }
            if (after is ")" or "}") { if (--parens < 0) return false; continue; }
            if (depth <= 0 && parens == 0 && after is not ("&&" or "|")) return false;
        }
        return true;
    }

    /// <summary>Review 7120: is the last cd before piece k still in force at k? Not when it is a popd / Pop-Location / bare cd, or
    /// when it sits inside a ( ), $( ) or { } (PowerShell) that closes before k (a subshell's cd does not persist). No cd: true
    /// (the hook's cwd or git -C decides). DOES NOT model: cd inside a function body, exec, or a cd in a sourced script.</summary>
    private static bool CdInScope(List<Piece> pieces, int k)
    {
        var depthAt = new int[k + 1];
        for (var x = 0; x < k; x++)
            depthAt[x + 1] = depthAt[x] + (pieces[x].After is "(" or "{" ? 1 : pieces[x].After is ")" or "}" ? -1 : 0);
        var c = Enumerable.Range(0, k).LastOrDefault(x => ChangeDir.IsMatch(pieces[x].Head)
            || Regex.IsMatch(pieces[x].Head, @"\A(?:popd|Pop-Location|cd)\s*\z", I, Rx), -1);
        if (c < 0) return true;
        if (!ChangeDir.IsMatch(pieces[c].Head)) return false;
        for (var x = c + 1; x <= k; x++)
            if (depthAt[x] < depthAt[c]) return false;
        // review 7133 (the class, stated once: the pass holds only when the cd is REACHED UNCONDITIONALLY and its folder PERSISTS
        // to the reset): the cd is a statement of its own at the top level - no ( ) $( ) { } around it, no if/for/while/case
        // open, nothing in front of it (then, do, &&, ||, | or & before it), and itself ended by ; newline or &&
        if (depthAt[c] != 0 || !Regex.IsMatch(pieces[c].Text.TrimStart(), @"\A(?:cd|pushd|chdir|Set-Location|sl)\b", I, Rx)) return false;
        if (c > 0 && pieces[c - 1].After is not (";" or "\n")) return false;
        if (pieces[c].After is not (";" or "\n" or "&&" or "")) return false;
        var open = 0;
        for (var x = 0; x < c; x++)
        {
            var h = pieces[x].Head;
            if (Regex.IsMatch(h, @"\A(?:for|while|until|if|select|case)\b", RegexOptions.None, Rx)) open++;
            else if (Regex.IsMatch(h, @"\A(?:done|fi|esac)\b", RegexOptions.None, Rx)) open--;
        }
        return open == 0;
    }

    private static readonly Regex WorktreeAdd = new(@"\Agit(?:\s+-C\s+(?<c>""[^""]*""|'[^']*'|\S+))?\s+worktree\s+add\b(?<rest>.*)\z", RegexOptions.Singleline | I, Rx);

    /// <summary>D9 W15.1: does a `git [-C d] worktree add [options] &lt;path&gt;` earlier in the command make <paramref name="dir"/>?</summary>
    private static bool MadeByWorktreeAdd(string command, Shell shell, List<Piece> pieces, int k, string? cwd, string dir)
    {
        var want = Path.GetFullPath(Win(dir)).TrimEnd('\\', '/');
        for (var j = 0; j < k; j++)
        {
            if (WorktreeAdd.Match(pieces[j].Head) is not { Success: true } m) continue;
            var at = DirAt(pieces, j, cwd, shell, command);
            if (m.Groups["c"].Success && Words(m.Groups["c"].Value, shell) is { Count: > 0 } c)
                at = CommandSegments.ResolvePath(Expand(c[0], command[..pieces[j].Start]), at ?? "C:/");
            var words = Words(m.Groups["rest"].Value, shell);
            for (var i = 0; i < words.Count; i++)
            {
                if (words[i] is "-b" or "-B" or "--reason" or "--orphan") { i++; continue; }
                if (words[i].StartsWith('-')) continue;
                var p = CommandSegments.ResolvePath(Expand(words[i], command[..pieces[j].Start]), at ?? "C:/");
                if (p is not null && string.Equals(Path.GetFullPath(p).TrimEnd('\\', '/'), want, StringComparison.OrdinalIgnoreCase)) return true;
                break;   // the first plain word is the path
            }
        }
        return false;
    }

    private static readonly Regex DeletedList = new(
        // exactly these listings, no other flag (review 7053: `grep -v '^ D'` is the opposite list); then at most `| cut -c N-`
        // and straight into the loop, in ONE pipeline (no ; or & between: a harmless listing must not vouch for another)
        @"(?:status\s+--porcelain\s*\|\s*grep\s+['""]\^ D['""]|ls-files\s+(?:-d|--deleted)|diff\s+--name-only\s+--diff-filter=D)(?:\s*\|\s*cut\s+-c\s*\d+-)?\s*\|\s*", I, Rx);

    /// <summary>D9 W15.2 (F5.5, 20803): a restore that loses nothing - every path tracked, MISSING from the working tree and with
    /// its index entry the same as HEAD's (the restored file is exactly the committed one, and no working-tree edit exists to be
    /// lost); or a loop variable fed only from a list of deleted files (`git status --porcelain | grep '^ D' | ... | while read -r
    /// f`, `ls-files -d`, `diff --diff-filter=D`). Kept refused: 20790 (`git checkout -- $f` of a file that exists, edited).</summary>
    private static bool RestoresOnlyDeleted(List<string> paths, string command, Shell shell, string? dir, int at)
    {
        if (paths.Count == 0 || dir is null || !Directory.Exists(dir)) return false;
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
                if (!Regex.IsMatch(before[..loop.Index], DeletedList + @"\z", I, Rx)) return false;
                var inside = before[(loop.Index + loop.Length)..];
                if (Regex.IsMatch(inside, @"\bdone\b|(?:^|[\s;&|(])" + n + @"=|\bread\b", I, Rx)) return false;
                continue;
            }
            if (p.Contains('$') || p.IndexOfAny(new[] { '*', '?', '[' }) >= 0) return false;
            var full = CommandSegments.ResolvePath(p, dir, shell);
            if (full is null || File.Exists(full) || Directory.Exists(full)) return false;
            if (Capture.Git.Exec(dir, TimeSpan.FromSeconds(10), "ls-files", "--error-unmatch", "--", p) is not { Ok: true }) return false;
            if (Capture.Git.Exec(dir, TimeSpan.FromSeconds(10), "diff", "--cached", "--quiet", "--", p) is not { ExitCode: 0 }) return false;
        }
        return true;
    }

    // ---- 4. a share path inside an unquoted heredoc ---------------------------------------------------------------------

    public const string HeredocReason =
        "A backslash escape inside a heredoc that Python (or bash, for an unquoted delimiter) will change. Repo rule 7: this " +
        "heredoc's delimiter is UNQUOTED, so bash collapses the \\\\ of a share path (\\\\host\\share) to one backslash and the " +
        "file gets \\host\\share (a lost UNC prefix, 16577, 17167). Quote the delimiter (<<'EOF') if nothing in the body needs " +
        "expanding, or write the file with the Write tool.";

    private static readonly Regex HeredocHeader = new(
        @"(?<!<)<<(?!<)(?<dash>-?)[ \t]*(?<q>['""]?)(?<bs>\\?)(?<tag>[A-Za-z_][\w.-]*)\k<q>", RegexOptions.CultureInvariant, Rx);
    // a share path starts a word (after a space, a quote, ( = , ; > | or a backtick, or a line start): `parkade\\diag`,
    // `$S\\final`, `kor\\Administrator` and `C:\\VIsual` (17091) are paths doubled on purpose (judged wrong); then exactly
    // two backslashes (a doubled \\\\ is the writer's own fix), a host name, and a backslash or a word end
    private static readonly Regex UncInBody = new(@"(?<=^|[\s'""(=,;>|`])\\\\(?!\\)(?:[A-Za-z][\w.$-]{2,}|\d+\.\d+\.[\d.]+)(?:\\|(?![\w.$-]))", RegexOptions.Multiline | RegexOptions.CultureInvariant, Rx);

    /// <summary>
    /// NARROWED 14 Dec (judged 5 R / 28 W since 21 Nov): 4 of the rights were an UNQUOTED heredoc whose body held \\host\share,
    /// which bash collapses to \host\share; the 5th (11839) was Python source on stdin, which the no-inline-Python guard now
    /// refuses outright. 25 of the wrongs were deliberate escapes (doubled backslashes giving the intended one, \n, \').
    /// CHECKS: every bash heredoc header (&lt;&lt; or &lt;&lt;-, not &lt;&lt;&lt;, not inside quotes) whose delimiter is unquoted (no quote
    /// or backslash), and its body up to the delimiter line: exactly two backslashes then a host name (3+ characters or an
    /// IP) - \\KOR-FS01\E$ or \\Kor-fs01. ALLOWS: a quoted delimiter (bytes land verbatim), four backslashes (the writer's own
    /// doubling), any other escape. DOES NOT: look at Python string escapes at all (inline Python is refused elsewhere), C#
    /// regexes, \P, \03 or \b in a Windows path; PowerShell here-strings (they do not collapse).
    /// SAME-CLASS MISS: an unquoted heredoc writing C:\new\table becomes C:<newline>ew... - not looked for.
    /// </summary>
    internal static Refusal? Heredoc(string command)
    {
        var text = command.Replace("\r", "");
        var quoted = SingleQuoted(text, Shell.Bash);
        var dq = DoubleQuoted(text);
        var cursor = 0;
        foreach (Match h in HeredocHeader.Matches(text))
        {
            if (h.Index < cursor || quoted[h.Index] || dq[h.Index]) continue;
            var lineEnd = text.IndexOf('\n', h.Index);
            if (lineEnd < 0) break;
            var start = Math.Max(cursor, lineEnd + 1);
            var tag = h.Groups["tag"].Value;
            var end = Regex.Match(text[start..], @"(?m)^" + (h.Groups["dash"].Value == "-" ? @"\t*" : "") + Regex.Escape(tag) + @"[ \t]*$", RegexOptions.None, Rx);
            var stop = end.Success ? start + end.Index : text.Length;
            cursor = end.Success ? start + end.Index + end.Length : text.Length;
            var unquoted = h.Groups["q"].Value.Length == 0 && h.Groups["bs"].Value.Length == 0;
            if (unquoted && UncInBody.Match(text[start..stop]) is { Success: true } u)
                return Refuse(HeredocReason, $"<<{tag} body: ...{text.Substring(Math.Max(start, start + u.Index - 60), Math.Min(140, stop - Math.Max(start, start + u.Index - 60)))}...");
        }
        return null;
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

    // ---- test runs: the App suite, the hanging App suite, the slow Core suite ---------------------------------------------

    private static readonly Regex DotnetCall = new(@"\A[""']?(?:[^\s""']*[\\/])?dotnet(?:\.exe)?[""']?\s+(?<verb>build|test|publish)\b", I, Rx);

    /// <summary>Whether the command runs a dotnet build/test/publish in command position (the run records remember it).</summary>
    public static bool RunsDotnet(string command, string tool) =>
        Pieces(command, tool == "PowerShell" ? Shell.PowerShell : Shell.Bash).Any(p => IsDotnet(p.Head, out _));

    internal static bool IsDotnet(string head, out string verb)
    {
        var m = DotnetCall.Match(head);
        verb = m.Success ? m.Groups["verb"].Value.ToLowerInvariant() : "";
        return m.Success;
    }

    public const string AppSuiteReason =
        "The full App suite without --filter: 3.5 minutes and the build lock, for a change that touches one area (it ran twice on " +
        "2026-10-13, 7 minutes, for BdReports alone). Run the classes you changed: --filter \"FullyQualifiedName~<Namespace or " +
        "class>\". A deliberate full run passes: prefix FULL_SUITE=1, or keep its result (--logger trx, or its output to a file).";

    /// <summary>
    /// NARROWED 14 Dec (judged 0 R / 2 W since 21 Nov: both deliberate full runs, one with a trx logger before a publish, one
    /// with its output kept in a file for a done-when that asked for the whole project). CHECKS: a top-level dotnet test naming
    /// Kor.Operations.App.Tests or Kor.Transmittals.App.Tests with no --filter. ALLOWS: FULL_SUITE=1 anywhere, --logger,
    /// --results-directory, or its output redirected to a file. SAME-CLASS MISS: a full run of another big suite (Framework
    /// tests, 7 min) - not looked at.
    /// </summary>
    internal static Refusal? AppSuite(string command, List<Piece> pieces)
    {
        if (Regex.IsMatch(command, @"\bFULL_SUITE=1\b", RegexOptions.None, Rx)) return null;
        foreach (var p in pieces)
        {
            if (!IsDotnet(p.Head, out var v) || v != "test") continue;
            if (!Regex.IsMatch(p.Head, @"Kor\.Operations\.App\.Tests|Kor\.Transmittals\.App\.Tests", RegexOptions.None, Rx)) continue;
            if (Regex.IsMatch(command, @"--filter\b", RegexOptions.None, Rx)) continue;
            if (Regex.IsMatch(p.Head, @"--logger\b|--results-directory\b|(?<![\d&>])(?:1?>{1,2})\s*(?!&)[^\s&]", RegexOptions.None, Rx)) continue;
            return Refuse(AppSuiteReason, p.Head);
        }
        return null;
    }

    public const string AppHangReason =
        "The unfiltered App EngineeringTools.Tests suite hangs headless (297 s on 2026-10-19, testhost alive, no progress). Run it " +
        "filtered: --filter \"FullyQualifiedName~PdfToSafe\" --blame-hang-timeout 120s.";

    /// <summary>KEPT WHOLE (judged 2 R / 0 W): a top-level dotnet test of EngineeringTools.Tests.csproj or App/EngineeringTools.Tests
    /// with no --filter anywhere in the command. DOES NOT: re-measure the hang (it rests on the 19 Oct measurement).</summary>
    internal static Refusal? AppHang(string command, List<Piece> pieces)
    {
        if (Regex.IsMatch(command, @"--filter\b", RegexOptions.None, Rx)) return null;
        foreach (var p in pieces)
            if (IsDotnet(p.Head, out var v) && v == "test" &&
                Regex.IsMatch(p.Head, @"EngineeringTools\.Tests\.csproj|App[\\/]EngineeringTools\.Tests", RegexOptions.None, Rx))
                return Refuse(AppHangReason, p.Head);
        return null;
    }

    public const string SlowCoreReason = "A slow Core test run whose inputs are not there - it would run for minutes and then refuse";

    private static readonly string[] StickJobs = { "31130-01", "31138-01", "31168-01", "31065-01", "31202-01" };

    /// <summary>
    /// NARROWED 14 Dec (judged 0 R / 8 W since 21 Nov: every one a filter of one to a few classes that needs none of the
    /// drawings). CHECKS: a top-level dotnet test of EngineeringTools.Core.Tests with neither Speed!=Slow nor a class filter
    /// (--filter naming FullyQualifiedName / ClassName / Name / DisplayName with = or ~) nor a deliberate run whose result is
    /// kept (--logger / --results-directory: 16127, a base run to a trx, judged wrong), then every input
    /// SixSetsBuildAsBankedTests.cs names - read from the tree the run is FOR (its git root), no longer a sibling folder of the
    /// Operations checkout - as its local mirror copy, and the five stick-file PDFs. Refuses when any is missing (or the test
    /// file cannot be read: fail closed, as before). DOES NOT: check the share (only the local mirror); see inputs of other slow
    /// tests. A filter naming SixSetsBuildAsBanked itself is still checked (review 5269). SAME-CLASS MISS: a filter naming
    /// another slow class runs without the check.
    /// </summary>
    internal static Refusal? SlowCore(string command, Shell shell, List<Piece> pieces, Context ctx)
    {
        for (var k = 0; k < pieces.Count; k++)
        {
            var p = pieces[k];
            if (!IsDotnet(p.Head, out var v) || v != "test" || !p.Head.Contains("EngineeringTools.Core.Tests", StringComparison.Ordinal)) continue;
            if (p.Head.Contains("Speed!=Slow", StringComparison.Ordinal)) continue;
            if (Regex.IsMatch(p.Head, @"--filter\s+[""']?[^""'\s]*\b(?:FullyQualifiedName|ClassName|Name|DisplayName)[~=]", RegexOptions.None, Rx)
                && !p.Head.Contains("SixSetsBuildAsBanked", StringComparison.Ordinal)) continue;   // the slow class itself still checks (review 5269)
            // a deliberate full run whose result is kept (16127: a base run to a trx, judged wrong) - as the App suite rule
            if (Regex.IsMatch(p.Head, @"--logger\b|--results-directory\b", RegexOptions.None, Rx)) continue;
            var root = BuildRoot(command, shell, ctx.Cwd);
            var missing = MissingSlowInputs(root);
            if (missing.Count > 0)
                return Refuse(SlowCoreReason + ". Missing:\n  " + string.Join("\n  ", missing) + "\nFind where each went, mend the path in " +
                              "SixSetsBuildAsBankedTests.cs or restore the mirror, then run. (Rule 8, 2026-10-19.) A class filter " +
                              "(--filter \"FullyQualifiedName~X\") or Speed!=Slow passes.", p.Head);
        }
        return null;
    }

    /// <summary>Every input the slow gates read that is not where they will look (DrawingMirror.LocalCopyOf), [] when all are.</summary>
    internal static List<string> MissingSlowInputs(string? root)
    {
        var missing = new List<string>();
        var sixSets = Path.Combine(root ?? Path.Combine(Path.GetTempPath(), "no-tree"), "Kor.Operations.EngineeringTools.Core.Tests", "Intake", "SixSetsBuildAsBankedTests.cs");
        try
        {
            var text = File.ReadAllText(sixSets);
            foreach (Match m in Regex.Matches(text, @"@""(\\\\Kor-fs01[^""]+\.pdf)""", RegexOptions.None, Rx))
            {
                var local = MirrorCopyOf(m.Groups[1].Value);
                if (!File.Exists(local)) missing.Add(local);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { missing.Add(sixSets); }
        var mirror = Environment.GetEnvironmentVariable("KOR_GUARD_STICKFILES") is { Length: > 0 } s ? s
            : Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "", "Temp", "kor-drawings", "stickfiles");
        foreach (var job in StickJobs)
            if (!File.Exists(Path.Combine(mirror, job + ".pdf"))) missing.Add(Path.Combine(mirror, job + ".pdf"));
        return missing;
    }

    /// <summary>DrawingMirror.LocalCopyOf: %TEMP%\kor-drawings\&lt;SHA1(lower(dir))[:16] hex&gt;\&lt;file name&gt;.</summary>
    internal static string MirrorCopyOf(string remote)
    {
        var i = remote.LastIndexOf('\\');
        var key = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(remote[..i].ToLowerInvariant())))[..16];
        var root = Environment.GetEnvironmentVariable("KOR_GUARD_MIRROR_ROOT") is { Length: > 0 } r ? r : Path.Combine(Path.GetTempPath(), "kor-drawings");
        return Path.Combine(root, key, remote[(i + 1)..]);
    }
}
