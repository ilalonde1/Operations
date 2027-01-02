using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// ONE PLAN REVIEW BY A FRESH READER BEFORE WORK STARTS (Ian 31 Dec, #168665: "cut it down to the five"), the PreToolUse decision
/// of <c>kor plan-review --hook</c>. Ian 14 Nov 2026: "It catches and refines your PLAN before you do anything".
/// REFUSES TWO THINGS: a lead's own write in a KOR repo before Ian has typed ok to its list (<see cref="DecideLead"/>); and an Agent launch, but for the read-only kinds (<see cref="ReadOnlyAgents"/>), whose exact prompt holds no GO
/// (a reader's, or an accept) and which hands over no brief that holds one: 'your brief is &lt;file&gt;', the file's current text
/// (<see cref="ReviewStore.DesignatedBrief"/>). It only reads a stored verdict; the reader runs in <c>kor plan-review review</c>.
/// DOES NOT COVER: a prompt that names a passed brief and adds work of its own (accepted, 31 Dec); a SendMessage; a board row; a
/// plan put to Ian in chat; a reader that says GO on a bad plan. SAME-CLASS MISS: a writable custom agent named as a read-only kind.
/// </summary>
public static class PlanReviewGate
{
    public const string GuardName = "plan_review";

    /// <summary>A helper of one of these types cannot start work, so its brief is never judged (web-fetch has one tool, WebFetch).</summary>
    public static readonly IReadOnlySet<string> ReadOnlyAgents = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "explore", "claude-code-guide", "statusline-setup", "web-fetch" };

    private static string S(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    /// <summary>The refusal of one PreToolUse payload, or null = allow. <paramref name="verdict"/>: a text's stored verdict (tests give a stand-in).</summary>
    public static string? Decide(JsonElement payload, Func<string, string?>? verdict = null, Facts? facts = null)
    {
        verdict ??= ReviewStore.StoredVerdict;
        if (S(payload, "tool_name") != "Agent") return DecideLead(payload, facts ?? Live());
        var input = payload.TryGetProperty("tool_input", out var ti) ? ti : default;
        if (ReadOnlyAgents.Contains(S(input, "subagent_type"))) return null;
        var prompt = S(input, "prompt");
        var said = verdict(prompt);
        if (said == "GO") return null;
        ReviewStore.NamedBrief? brief = null;
        try { brief = ReviewStore.DesignatedBrief(prompt, S(payload, "cwd"), verdict); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }   // no brief read, no GO
        if (brief?.Verdict == "GO") return null;
        var what = brief is null ? "this helper brief" : brief.Path;
        var file = brief?.Path ?? "<file>";
        if ((brief is null ? said : brief.Verdict) == "CHANGE")
            return $"PLAN REVIEW: the second reader said CHANGE on {what} (read {ReviewStore.ReviewFile(brief?.Text ?? prompt)}). " +
                   $"Change it as the review says, run {ReviewStore.AcceptStep(file)}, and launch the helper again.";
        return $"PLAN REVIEW: {what} has not been reviewed by a fresh second reader. " +
               (brief is null ? "Save its exact text to a file, run kor plan-review review <file>, and when it says GO launch the helper with that text or with 'Your brief is <file>'."
                              : $"Run kor plan-review review \"{file}\", and launch the helper again when it says GO.");
    }

    // ---- a lead's own work (Ian, 1 Jan, #171943: his ok to the list; #168665 had a reader's GO here) --------------------------------------

    /// <summary>What the lead's rule reads from outside the call; the replay and the tests give their own.</summary>
    /// <param name="RepoOf">the checkout (a repo's or its worktree's root) of one of the KOR repos the path is in, null when it is in none.</param>
    /// <param name="Ignored">which of these paths of a checkout git ignores, asked once for all of them and only before a refusal.</param>
    /// <param name="Job">his last typed message and whether the session's list has his ok; null = he typed nothing in this session.</param>
    /// <param name="Staged">what is staged in a checkout, by its path there; null = not known.</param>
    public sealed record Facts(Func<string, string?> RepoOf, Func<string, IReadOnlyList<string>, IReadOnlySet<string>> Ignored, Func<JsonElement, JobList.Standing?> Job,
                               Func<string, IReadOnlyList<string>?> Staged);

    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan Rx = TimeSpan.FromSeconds(1);
    private static readonly string[] FileTools = { "Edit", "Write", "MultiEdit", "NotebookEdit" };
    private static readonly Regex HandoverFile = new(@"(^|[-_])(HANDOVER|STATE)([-_.]|$)", I, Rx);
    private static readonly Regex AsksHandover = new(@"\bhand(ing|s|ed)?[\s-]?(over|off)\b", I, Rx);
    private static readonly Regex Note = new(@"\Alanes/.*\.(?:md|txt)\z", I, Rx);
    private static readonly Regex PlanFile = new(@"\A(?:lanes/(?:.*/)?BRIEF-[^/]*\.md|docs/codex/.*)\z", I, Rx);

    /// <summary>
    /// IN A LEAD'S OWN SESSION a call that writes in one of the KOR repos (<see cref="Reviewer.SearchRepos"/>) is refused until Ian has typed ok to
    /// the session's list (<see cref="JobList"/>). A call that writes: Edit, Write, MultiEdit, NotebookEdit; the shell forms of <see cref="ShellWrites"/>; git commit.
    /// FREE: a brief (lanes/**/BRIEF-*.md, docs/codex); the lead's own notes (.md and .txt under lanes/); a HANDOVER or STATE file, there or
    /// anywhere, only when his last typed message asks for a handover; what git ignores; everything outside the repos; a helper's call (the payload's agent_id; its brief has passed).
    /// DOES NOT COVER: a helper the lead starts before the ok; a session in which he typed nothing (a headless one); a transcript that cannot be read (allowed, and said); what a
    /// build, a test or a listed reader writes beside its work (dotnet build -bl, sed's w, uniq a b); what a program started by Start-Process does; settings that git ignores and that switch the hooks off;
    /// whether the work follows the list. SAME-CLASS MISS: a program that writes one fixed place, named neither in its command nor in text that can be read.
    /// </summary>
    public static string? DecideLead(JsonElement payload, Facts facts)
    {
        var tool = S(payload, "tool_name");
        if (S(payload, "agent_id").Length > 0) return null;
        var input = payload.TryGetProperty("tool_input", out var ti) ? ti : default;
        var cwd = S(payload, "cwd") is { Length: > 0 } c ? c : null;
        IEnumerable<Written> writes;
        if (FileTools.Contains(tool))
        {
            var named = S(input, "file_path") is { Length: > 0 } f ? f : S(input, "notebook_path");
            if (named.Length == 0) return null;
            writes = new[] { new Written(Path.GetFullPath(named, cwd ?? Environment.CurrentDirectory), null) };
        }
        else if (tool is "Bash" or "PowerShell") writes = ShellWrites(S(input, "command"), tool == "Bash" ? Shell.Bash : Shell.PowerShell, cwd);
        else return null;

        JobList.Standing? job = null;
        var closed = new List<(string Root, string Rel)>();
        string? commit = null;
        foreach (var w in writes)
        {
            if (facts.RepoOf(w.Path) is not { } root) continue;
            if (job is null && (job = facts.Job(payload)) is not { Ok: false }) return null;
            bool Open(string rel) => Free(rel, job.Said);
            if (w.Added is null)
            {
                var rel = Path.GetRelativePath(root, w.Path).Replace('\\', '/');
                if (!Open(rel)) closed.Add((root, rel));
                continue;
            }
            var said = "git commit";
            if (facts.Staged(root) is { } staged && !w.Added.Contains("*"))
            {
                said = (w.Only ? [] : staged).Concat(w.Added.Select(a => Path.GetRelativePath(root, a).Replace('\\', '/'))).FirstOrDefault(x => !Open(x));
                if (said is null) continue;   // with nothing staged only the message changes
            }
            commit ??= Refusal(root, said, job.Listed);
        }
        foreach (var of in closed.GroupBy(c => c.Root))
        {
            var ignored = facts.Ignored(of.Key, of.Select(c => c.Rel).Where(x => x != ".").Distinct().ToList());
            if (of.FirstOrDefault(c => !ignored.Contains(c.Rel)) is { Rel: { } first }) return Refusal(of.Key, first, job!.Listed);
        }
        return commit;
    }

    private static string Refusal(string root, string rel, bool listed) =>
        $"LIST: Ian has not typed ok to {(listed ? "this session's list" : "a list of what he will get")}, and this call changes {Path.GetFileName(root)} ({rel}). " +
        (listed ? "End your reply with the list, word for word, and stop until he answers; if he corrected it, mend the file first and run kor plan-review list <file> again."
                : "Write the list to lanes/<date>/BRIEF-<NAME>.md: 3 to 8 lines, each one thing he will get or be able to do, at most 20 words, that can be ticked by looking or counting. Run kor plan-review list <file>, end your reply with those lines, word for word, and stop until he types ok. If he said no list: show him three lines all the same; the rule is his.");

    private static bool Free(string rel, string lastTyped) =>
        PlanFile.IsMatch(rel) || (HandoverFile.IsMatch(rel[(rel.LastIndexOf('/') + 1)..]) ? AsksHandover.IsMatch(lastTyped) : Note.IsMatch(rel));

    /// <summary>One path a call writes. For a git commit: its folder, and in <paramref name="Added"/> what the same command stages first or names
    /// in the commit itself ("*" = not known by name); <paramref name="Only"/> = it names its files, so what else is staged stays out of it.</summary>
    internal sealed record Written(string Path, IReadOnlyList<string>? Added, bool Only = false);

    private static readonly Regex GitCall = new(@"\A(?i:git)(?:\s+-C\s+(?<c>""[^""]*""|'[^']*'|\S+)|\s+-c\s+(?:""[^""]*""|'[^']*'|\S+)|\s+--no-pager)*\s+(?<v>[a-z][a-z-]*)(?=\s|\z)(?<rest>[\s\S]*)\z", RegexOptions.CultureInvariant, Rx);   // -C is a folder, -c a setting
    // git commit's options that take the next word
    private static readonly Regex CommitValue = new(@"\A(?:-[A-Za-z]*[mFCct]|--(?:message|file|author|date|template|reuse-message|reedit-message|fixup|squash|trailer|cleanup))\z", RegexOptions.CultureInvariant, Rx);
    // -i among the flags, never in the program text
    private static readonly Regex SedInPlace = new(@"\A(?:-[bnErsuz]*i|--in-place(?:=|\z))", RegexOptions.CultureInvariant, Rx);
    private static readonly Regex PerlInPlace = new(@"\A-[0-9acfglnpsStTuUvwWX]*i", RegexOptions.CultureInvariant, Rx);
    private static readonly Regex Lister = new(@"\A(?:xargs(?:\s+-[InPLsd]\s*\S+|\s+-\S+)*|find\s[\s\S]*?\s-exec(?:dir)?)\s+", RegexOptions.CultureInvariant, Rx);

    /// <summary>
    /// The paths a command may write. None: a program that only reads, builds or tests (<see cref="Reads"/>, <see cref="GitReads"/>), and code that can be seen and holds nothing that writes
    /// (<see cref="CodeWrites"/>). By name: the redirects, sed -i, perl -i, tee, cp, mv, rm, PowerShell's own, git. ANY OTHER PROGRAM: what it names, and the folder it runs in unless
    /// all it names lies elsewhere. A place that cannot be read counts as that folder. Only what the shell would run: a mention in quotes, a comment and a heredoc's
    /// body are none. The folder follows each cd; a variable is read by <see cref="Named"/>.
    /// </summary>
    internal static List<Written> ShellWrites(string command, Shell shell, string? cwd, int depth = 0, string outer = "")
    {
        var found = new List<Written>();
        command = Regex.Replace(command, @"\$\(cygpath\s+-\w+\s+""?(?<p>[^"")]*)""?\)", "${p}", RegexOptions.None, Rx);   // the same path, written another way
        // each $( ) is read on its own, in the folder of the piece it stands in; there it is a value not known, as long as it was
        var whole = command;
        var inside = Substitutions(command, shell);
        foreach (var (from, length) in inside) command = command[..from] + '$' + new string('_', length - 1) + command[(from + length)..];
        // a > that survives as a separator is one the shell reads; one in quotes, a comment or a heredoc is blanked (ShellText)
        var neutral = Neutral(command, '>', shell);
        var sets = Neutral(outer + whole, '=', shell);   // outer: what the command gave its variables before this part of it
        var dir = cwd;
        var was = cwd;
        var added = new List<string>();
        var outside = new Stack<string?>();   // a cd inside ( ) ends with it
        var ended = "";
        foreach (var piece in BashGuard.Pieces(command, shell))
        {
            if (ended == "(") outside.Push(dir);
            else if (ended == ")" && outside.TryPop(out var back)) dir = back;
            ended = piece.After;
            if (piece.Text.Length == 0) continue;
            var before = outer + whole[..piece.Start];
            foreach (var (from, length) in inside.Where(x => whole[x.From + 2] != '(' && depth < CommandSegments.MaxDepth && x.From >= piece.Start && x.From < piece.Start + piece.Text.Length))
                found.AddRange(ShellWrites(whole.Substring(from + 2, length - 3), shell, dir, depth + 1, before + "\n"));
            string? At(string word, string? from)
            {
                word = Named(word.Replace("$PWD", from ?? "$PWD", StringComparison.OrdinalIgnoreCase), before, sets).TrimEnd('\r');
                if (word.Length == 0 || word[0] == '$') return null;
                if (word.StartsWith("//", StringComparison.Ordinal) || word.StartsWith(@"\\", StringComparison.Ordinal)) return @"C:\";   // another PC's share: outside
                word = Regex.Replace(word, @"\$\{?\w+\}?", "_", RegexOptions.None, Rx);   // a name built at run time inside a folder that is known
                return from is null && !Regex.IsMatch(word, @"\A(?:[A-Za-z]:|[/\\~])", RegexOptions.None, Rx) ? null : CommandSegments.ResolvePath(word, from ?? "C:/", shell);
            }
            void Add(string? path) { if ((path ?? dir) is { } at) found.Add(new Written(at, null)); }   // a place that cannot be read: the folder it runs in

            var end = piece.Start + piece.Text.Length;
            while (end > piece.Start && char.IsWhiteSpace(neutral[end - 1])) end--;   // a comment at its end is blank there
            var first = end;
            for (var i = piece.Start; i < end; i++)
            {
                if (command[i] != '>' || neutral[i] != ';') continue;
                var from = i > piece.Start && (char.IsAsciiDigit(command[i - 1]) || command[i - 1] is '&' or '*') ? i - 1 : i;
                first = Math.Min(first, from);
                var arrow = i > piece.Start && command[i - 1] is '-' or '=' or '<';
                if (i + 1 < end && command[i + 1] == '>') i++;
                if (arrow || i + 1 >= end || command[i + 1] is '=' or '(' || command[i + 1] == '&' && Regex.IsMatch(command[(i + 2)..end], @"\A\s*[\d-]", RegexOptions.None, Rx)) continue;
                var target = BashGuard.Words(command[(i + 1)..end].TrimStart('|', '&'), shell).FirstOrDefault() ?? "";
                if (target.IndexOf('<') is >= 0 and var cut) target = target[..cut];
                if (target.Length == 0 || target.StartsWith("/dev/", StringComparison.Ordinal) || target.Equals("NUL", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(target, @"\A(?:\$null|[\d.]+)\z", I, Rx)) continue;
                Add(At(target, dir));
            }

            var head = Regex.Replace(BashGuard.Head(command[piece.Start..first]), shell == Shell.PowerShell ? @"\A\$[\w:]+\s*=\s*" : @"\A(?:if|while|until|elif)\s+", "", RegexOptions.None, Rx);
            if (CommandSegments.ChangeDir.Match(head) is { Success: true } cd)
            {
                (dir, was) = (BashGuard.Words(cd.Groups["d"].Value, shell).FirstOrDefault(w => w != "--") is { } to ? to == "-" ? was : At(to, dir) ?? dir : dir, dir);
                continue;
            }
            if (head is "popd" or "Pop-Location") { dir = was; continue; }
            var run = BashGuard.Words(Lister.Replace(head, ""), shell);
            if (depth < CommandSegments.MaxDepth && run.Count > 1 && BashGuard.Program(run[0]) is var sub && sub is "bash" or "sh" or "zsh" or "pwsh" or "powershell" or "cmd")
            {
                var k = run.FindIndex(w => Regex.IsMatch(w, sub == "cmd" ? @"\A/{1,2}[ck]\z" : @"\A-(?:\w*c|Command|enc|EncodedCommand)\z", I, Rx));
                // powershell "Set-Content a b" has no -Command
                var inner = k >= 0 && k + 1 < run.Count ? sub == "cmd" ? string.Join(' ', run.Skip(k + 1)) : run[k].StartsWith("-e", StringComparison.OrdinalIgnoreCase) && sub.StartsWith('p') ? CommandSegments.InnerCommand(run[k + 1], "-enc", sub) : run[k + 1]
                    : sub.StartsWith('p') ? run.Skip(1).FirstOrDefault(w => !w.StartsWith('-') && w.Contains(' ') && !w.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) : null;
                if (inner is not null)
                {
                    found.AddRange(ShellWrites(inner, CommandSegments.ShellOf(sub), dir, depth + 1, before + "\n"));
                    continue;
                }
            }
            var listed = Lister.Match(head);
            if (GitCall.Match(head[(listed.Success ? listed.Length : 0)..]) is { Success: true } git)
            {
                var at = git.Groups["c"].Success ? At(BashGuard.Words(git.Groups["c"].Value, shell).FirstOrDefault() ?? "", dir) : dir;
                var rest = Bare(BashGuard.Words(git.Groups["rest"].Value, shell));
                // $FILES holding several names is several words
                IEnumerable<string> Paths(IEnumerable<string> named) => named.SelectMany(w => w[0] == '$' && !Path.Exists(At(w, at)) ? Named(w, before, sets).Split(' ', StringSplitOptions.RemoveEmptyEntries) : [w])
                    .Select(w => w == "." ? "*" : At(w, at) ?? "*");
                switch (git.Groups["v"].Value.ToLowerInvariant())
                {
                    case "add" or "rm" or "mv":
                    {
                        var named = rest.Where(w => !w.StartsWith('-')).ToList();
                        added.AddRange(listed.Success || named.Count == 0 || rest.Any(w => w is "-A" or "-u" or "--all" or "--update" || w.StartsWith("--pathspec", StringComparison.Ordinal)) ? ["*"] : Paths(named));
                        if (!git.Groups["v"].Value.Equals("add", StringComparison.OrdinalIgnoreCase) && !rest.Contains("--cached")) Add(at);
                        break;
                    }
                    case "stash" when rest.Any(w => w is "list" or "show"): break;
                    case "reset" when !rest.Contains("--hard"): added.Add("*"); break;   // what is staged after it is not known before
                    case "apply" when !rest.Any(w => w is "--check" or "--stat" or "--numstat" or "--summary" or "--cached"): Add(at); break;
                    case "apply": break;
                    case "commit" when at is not null && !rest.Any(w => w is "--dry-run" or "--help" or "-h"):
                        var files = rest.Where((w, k) => !w.StartsWith('-') && !(k > 0 && CommitValue.IsMatch(rest[k - 1]) && !rest.Take(k - 1).Contains("--"))).ToList();
                        var all = rest.TakeWhile(w => w != "--").Any(w => w is "--all" || w.StartsWith("--pathspec", StringComparison.Ordinal) || Regex.IsMatch(w, @"\A-[b-ln-z]*a[a-z]*\z", RegexOptions.None, Rx));
                        found.Add(all ? new Written(at, ["*"]) : files.Count == 0 ? new Written(at, added.ToArray())
                            : new Written(at, Paths(files).Concat(rest.Any(w => w is "-i" or "--include") ? added : []).ToArray(), !rest.Any(w => w is "-i" or "--include")));
                        break;
                    case "commit": break;
                    case var v when rest.Any(w => w is "--help" or "-h" or "--dry-run") || v == "restore" && rest.Contains("--staged") && !rest.Contains("--worktree"): break;
                    case var v when GitReads.IsMatch(v):
                        if ((Value(rest, @"\A--output\z") ?? rest.FirstOrDefault(w => w.StartsWith("--output=", StringComparison.Ordinal))?[9..]) is { } made) Add(At(made, at));
                        break;
                    default: Add(at); break;
                }
                continue;
            }

            head = head[(listed.Success ? listed.Length : 0)..];
            var words = BashGuard.Words(head, shell);
            // Q="python x.py -q"; $Q "..."
            if (words.Count > 0 && words[0].StartsWith('$') && Named(words[0], before, sets) is var held && held.Contains(' ') && !File.Exists(held)) words = [.. BashGuard.Words(held, shell), .. words.Skip(1)];
            if (words.Count == 0 || NoProgram(piece.Text, head, words, before, shell)) continue;
            var program = BashGuard.Program(Named(words[0], before, sets));
            var args = words.Skip(1).SelectMany(w => w.StartsWith("--", StringComparison.Ordinal) && w.IndexOf('=') is > 2 and var eq ? new[] { w[..eq], w[(eq + 1)..] } : [w]).ToList();
            if (program.Contains('-') && args.Contains("-WhatIf", StringComparer.OrdinalIgnoreCase)) continue;
            var plain = args.Where(w => !w.StartsWith('-') && w is not ("{}" or ";" or "+")).ToList();
            switch (program)
            {
                case "sed" or "perl" when args.Any(w => (program == "sed" ? SedInPlace : PerlInPlace).IsMatch(w)):
                {
                    // the program text: after each flag that ends in e (or sed's f), else sed's first plain word
                    var files = args.Where((w, k) => !w.StartsWith('-') && !(k > 0 && Regex.IsMatch(args[k - 1], program == "sed" ? @"\A-\w*[ef]\z" : @"\A-(?![MmI])\w*[eE]\z", RegexOptions.None, Rx))).ToList();
                    if (program == "sed" && !args.Any(w => Regex.IsMatch(w, @"\A-\w*[ef]\z", RegexOptions.None, Rx))) files = files.Skip(1).ToList();
                    var paths = files.Where(w => w is not ("{}" or ";" or "+")).Select(w => At(w, dir)).ToList();
                    if (paths.Count == 0) Add(null);   // xargs or find hands it the files
                    paths.ForEach(Add);
                    break;
                }
                case "ffmpeg" when args.Count > 0: if (args[^1] != "-") Add(At(args[^1], dir)); break;
                case "tee": plain.ForEach(w => Add(At(w, dir))); break;
                case "cp" or "mv" or "copy-item" or "move-item" or "pdftotext" or "pdftoppm":
                {
                    var into = Value(args, program is "cp" or "mv" ? @"\A(?:-t|--target-directory)\z" : @"\A-Dest\w*\z");
                    var sources = program is "cp" or "mv" ? plain : Value(args, @"\A-(?:Path|LiteralPath)\z") is { } p ? new List<string> { p }.Concat(plain.Where(w => w != p)).ToList() : plain;
                    if (into is null && (sources.Count > 1 || listed.Success && sources.Count == 1 || sources is [var one] && one.Contains('{'))) into = sources[^1];
                    if (into is null && program is "move-item" or "copy-item") Add(null);
                    sources = sources.Where(w => w != into).ToList();
                    if (program is "mv" or "move-item") sources.ForEach(w => Add(At(w, dir)));
                    if (into is null or "-") break;
                    if (At(into, dir) is not { } dest) { Add(null); break; }
                    if (!into.EndsWith('/') && !into.EndsWith('\\') && !Directory.Exists(dest)) Add(dest);
                    else if (sources.Count == 0) Add(dest);
                    else foreach (var s in sources) Add(Path.Combine(dest, Regex.Replace(s.TrimEnd('/', '\\'), @"\A.*[/\\]|[""<>|:*?$]", "", RegexOptions.Singleline, Rx)));
                    break;
                }
                case "set-content" or "add-content" or "out-file" or "tee-object" or "export-csv" or "export-clixml":
                    Add(At(Value(args, @"\A-(?:Path|LiteralPath|FilePath)\z") ?? args.Where((w, k) => !w.StartsWith('-') && !(k > 0 && Regex.IsMatch(args[k - 1], @"\A-(?:Encoding|Value|Width|InputObject|Stream|Variable|Delimiter)\z", I, Rx))).FirstOrDefault() ?? "", dir));
                    break;
                case "curl" or "invoke-webrequest" or "iwr" or "invoke-restmethod" or "irm" or "sort" or "dotnet" or "pytest" when Value(args, program == "curl" ? @"\A(?:-[a-zA-Z]*o|--output|--output-dir)\z" : @"\A(?:-o|--output|-OutFile|--results-directory|--junitxml)\z") is { } made: Add(At(made, dir)); break;
                case "curl" when args.Any(w => Regex.IsMatch(w, @"\A(?:-[a-zA-Z]*O[a-zA-Z]*|--remote-name)\z", RegexOptions.CultureInvariant, Rx)): Add(null); break;
                default:
                {
                    if (args.Any(w => w is "--help" or "--version") || Reads.IsMatch(program + " " + string.Join(' ', args) + " ")) break;
                    // a module, a function or a wrapper that runs another
                    if (!Scripted.IsMatch(program) && !Makes.IsMatch(program) && args.FindIndex(w => BashGuard.Program(w) is "python" or "python3" or "py" or "node" or "perl" or "bash" or "sh" or "pwsh") is >= 0 and var runs) (program, args) = (BashGuard.Program(args[runs]), args.Skip(runs + 1).ToList());
                    if (program.StartsWith("py", StringComparison.Ordinal) && Value(args, @"\A-m\z") is { } module) (program, args) = (module, args.Skip(args.IndexOf(module) + 1).ToList());
                    if (Reads.IsMatch(program + " " + string.Join(' ', args) + " ")) break;
                    if (program == "claude" && args.FindIndex(w => w.Equals("--disallowedTools", StringComparison.OrdinalIgnoreCase)) is >= 0 and var not && args.Skip(not + 1).Any(w => w.Contains("Edit")) && args.Skip(not + 1).Any(w => w.Contains("Bash"))) break;
                    if (program == "codex")
                    {
                        if (args.Any(w => w is "workspace-write" or "danger-full-access" or "--full-auto" or "apply" || w.StartsWith("--dangerously", StringComparison.Ordinal))) Add(Value(args, @"\A(?:(?-i:-C)|--cd)\z") is { } of ? At(of, dir) : dir);
                        break;
                    }
                    // a function the command gives itself, with what it is handed in its place
                    if (depth < CommandSegments.MaxDepth && Regex.Match(outer + whole, @"(?<![\w-])" + Regex.Escape(words[0]) + @"\s*\(\)\s*\{(?<b>[\s\S]*?)[;\n]\s*\}", RegexOptions.None, Rx) is { Success: true } own)
                    {
                        found.AddRange(ShellWrites(Handed(own.Groups["b"].Value, args), shell, dir, CommandSegments.MaxDepth, before + "\n"));
                        break;
                    }
                    args = args.Where((w, k) => k == 0 || !Regex.IsMatch(args[k - 1], @"\A(?:-i|--input|-ItemType|-Type|-ErrorAction|-EA|-Value|-Filter|-NewName|-WindowTitle|--filter)\z", I, Rx)).ToList();
                    var named = args.Select(w => w.StartsWith('-') ? w[(w.IndexOf('=') + 1)..] : w).Where(w => !w.StartsWith('-')).ToList();
                    if (Scripted.IsMatch(program))
                    {
                        var inline = program is "pwsh" or "powershell" ? null : Value(args, @"\A-\w*[ce]\z");
                        var script = inline is null ? Regex.IsMatch(program, @"\.\w+\z", RegexOptions.None, Rx) ? words[0] : named.FirstOrDefault() : null;
                        var file = script is null or "-" ? null : At(script, dir);
                        var seen = inline ?? (file is not null && File.Exists(file) && new FileInfo(file).Length < 1 << 20 ? File.ReadAllText(file) : Heredoc.Match(whole, piece.Start) is { Success: true } body && file is null ? body.Groups["b"].Value : whole);
                        if (script is not null && Regex.Match(whole[..piece.Start], @"(?:>\s*[""']?" + Regex.Escape(script) + @"[""']?[^\n]*<<-?\s*[""']?(?<t>\w+)|<<-?\s*[""']?(?<t>\w+)[""']?[^\n]*>\s*[""']?" + Regex.Escape(script) + @")[^\n]*\n(?<b>[\s\S]*?)\n\s*\k<t>\s*\n", RegexOptions.None, Rx) is { Success: true } wrote) seen = wrote.Groups["b"].Value;   // written by this very command
                        var sh = Regex.IsMatch(program + " " + script, @"\A(?:bash|sh|source|\.) |\.sh\b", I, Rx) ? Shell.Bash : Regex.IsMatch(program + " " + script, @"\A(?:pwsh|powershell) |\.ps1\b", I, Rx) ? Shell.PowerShell : (Shell?)null;
                        named = named.Where(w => w != script && w != inline).ToList();
                        if (sh is { } other)
                        {
                            if (seen != whole && depth < CommandSegments.MaxDepth) { found.AddRange(ShellWrites(Handed(seen, named), other, dir, depth + 1)); break; }
                        }
                        else if (file is not null && File.Exists(file) && Checkout(file) is not null) named = CodeWrites.Any(seen) && !Checking.IsMatch(Path.GetFileName(file) + " " + string.Join(' ', named)) ? named : [];   // a tool of a repo: what it is given
                        else
                        {
                            if (!CodeWrites.Any(seen)) break;
                            var places = CodeWrites.Places(seen, named.Select(w => Named(w, before, sets)).ToList(), file).Where(w => IsPath(w, At(w, dir), code: true)).ToList();
                            places.ForEach(w => Add(At(w, dir)));
                            if (places.Count == 0) Add(null);   // it writes, and where cannot be read
                            break;
                        }
                        named.Where(w => IsPath(w, At(w, dir))).ToList().ForEach(w => Add(At(w, dir)));
                        break;
                    }
                    if (Makes.IsMatch(program))
                    {
                        if (program is "tar" && args.Count > 0 && Regex.IsMatch(args[0], @"\A-?[a-zA-Z]*[tO]", RegexOptions.CultureInvariant, Rx)) break;
                        if (program is "tar" or "unzip" or "expand-archive") Add(Value(args, @"\A(?:-C|-d|--directory|-Dest\w*)\z") is { } into ? At(into, dir) : Value(args, @"\A-[a-z]*c[a-z]*f\z") is { } tar ? At(tar, dir) : null);
                        else if (named.Count == 0) Add(null);
                        else named.Where(w => !Regex.IsMatch(w, @"\A\w{2,}:", RegexOptions.None, Rx)).ToList().ForEach(w => Add(At(w, dir)));
                        break;
                    }
                    // any other program: what it names, and the folder it runs in unless all it names lies elsewhere
                    var at = named.Where(w => IsPath(w, At(w, dir))).Select(w => At(w, dir)).ToList();
                    at.ForEach(Add);
                    if (at.Count == 0 || listed.Success) Add(null);
                    break;
                }
            }
        }
        if (shell == Shell.PowerShell && NetWrites.IsMatch(whole))
        {
            var places = CodeWrites.Places(whole, []).Select(w => (w, at: Named(w, whole) is var n && n.StartsWith('$') ? null : CommandSegments.ResolvePath(n, cwd ?? "C:/", shell))).Where(x => IsPath(x.w, x.at, code: true)).Select(x => new Written(x.at!, null)).ToList();
            found.AddRange(places.Count > 0 || cwd is null || !Regex.IsMatch(whole, @"(?:File|Directory)\w*\]::(?!Exists|Read|Open\(|OpenRead|OpenText|Get|Enumerate)|\)\.(?:Delete|MoveTo|CopyTo)\(|\$PWD|StreamWriter", I, Rx) ? places : [new Written(cwd, null)]);
        }
        return found;
    }

    /// <summary>A piece that runs nothing: an assignment, a heredoc's closing word, a sum, an option on a line of its own; in PowerShell a value, a property, a hashtable's line, a function's own name.</summary>
    private static bool NoProgram(string piece, string head, List<string> words, string before, Shell shell) =>
        words.Count == 1 && Regex.IsMatch(before, @"<<-?\s*\\?[""']?" + Regex.Escape(words[0]) + @"\b", RegexOptions.None, Rx)
        || !Regex.IsMatch(words[0], @"\A[^-+=<,][^+=<,]*\z", RegexOptions.None, Rx) || !words[0].Any(char.IsAsciiLetter) && words[0] is not ("." or "%" or "?") || words.Count > 1 && words[1] == "="
        || (shell != Shell.PowerShell ? Regex.IsMatch(piece, @"\A\s*(?:(?:do|then|else)\s+)?(?:\w+\+?=(?:""[^""]*""|'[^']*'|[^\s""'])*\s*)+\z", RegexOptions.None, Rx)
            : Regex.IsMatch(before, @"\bfunction\s+" + Regex.Escape(words[0]) + @"\b", I, Rx) || !piece.TrimStart().StartsWith('&') && !Regex.IsMatch(head, @"\A(?:\.\s|[%?](?:\s|\z)|[A-Za-z]+-[A-Za-z]+\b|[a-z][a-z0-9-]*(?:\s|\z)|[\w.:\\/-]*\.(?:exe|ps1|cmd|bat|sh|py)\b)", RegexOptions.None, Rx));

    /// <summary>The programs that only read, build or test, and the shell's own words.</summary>
    private static readonly Regex Reads = new(@"\A(?:(?:cat|bat|less|more|head|tail|z?grep|[ef]grep|rg|sed|wc|file|stat|diff|cmp|comm|ls|dir|tree|uniq|cut|tr|paste|join|fold|rev|tac|nl|fmt|pr|expand|unexpand|base(?:32|64)|iconv|diff3|pdfinfo|pdffonts|ffprobe|sls|gi|gp|gcm|cls|clear|disown|history|id|curl|sqlcmd|schtasks|nvidia-smi|query|quser|systeminfo|netops|start-process|stop-process|start|explorer|invoke-webrequest|iwr|invoke-restmethod|irm|echo|printf|date|sleep|true|false|test|\[{1,2}|\]{1,2}|:|pwd|which|where|type|hash|basename|dirname" +
        @"|realpath|readlink|cygpath|env|printenv|export|set|unset|local|declare|readonly|shopt|trap|seq|jq|column|od|xxd|strings|\w+sum|du|df|ps|kill|tasklist|taskkill|hostname|whoami|uname|wait|jobs|time|popd|exit|return|break|continue|shift|read|mapfile|for|foreach|while|until|if|elseif|else|then|fi|do|done|case|esac|in|function|param|try|catch|finally|throw|switch|let" +
        @"|ping|nslookup|ipconfig|netstat|pytest|unittest|json\.tool|pip|gci|gc|select|ft|fl|measure|%|\?|(?:get|select|where|foreach|measure|test|sort|group|compare|convertfrom|convertto|convert|write|resolve|split|join|read|wait)-\w+|format-(?:table|list|wide|hex|custom)|out-(?:null|string|host)|start-sleep|set-(?:variable|strictmode)|add-type|new-object|import-\w+)(?=\s)(?!.*\s--?(?:outfile|output-file)\b)" +
        @"|sort\s(?!.*\s-o\b)|find\s(?!.*(?:\s-delete\b|\s-fprint))|g?awk\s(?!.*(?:inplace|print[^;}]*[^-]>>?\s*[""A-Za-z]|system\())|(?:black|ruff|isort|prettier|eslint|clang-format|tsc)\s(?=.*--(?:check|diff|check-only|dry-run|list-different|noemit)\b)|ruff check (?!.*--fix)|npm (?:ls|list|root|prefix|explain|view|outdated|audit|test|config (?:get|list)|run (?:build|test|lint|check)\b)|kor\s(?!.*\s--write\b)|python\S* -m pytest\b|py -m pytest\b|dotnet (?:build|test|restore|publish|msbuild|vstest|list|nuget|clean|--\w[\w-]*)\b|gh (?:api|issue|(?:pr|run|repo|release) (?!checkout|download|clone|fork))|claude (?!.*(?:-p|--print)\s))", I | RegexOptions.Singleline, Rx);
    private static readonly Regex GitReads = new(@"\A(?:status|log|show|diff|fetch|rev-parse|rev-list|branch|blame|ls-files|ls-tree|ls-remote|grep|cat-file|merge-base|merge-tree|describe|shortlog|remote|config|tag|reflog|worktree|push|notes|bundle|name-rev|for-each-ref|symbolic-ref|show-ref|check-ignore|check-attr|count-objects|help|version|var|diff-tree|diff-index|diff-files|hash-object|update-ref|update-index|write-tree|commit-tree|range-diff|whatchanged|cherry|gc|fsck|verify-pack|patch-id)\z", I, Rx);
    private static readonly Regex Scripted = new(@"\A(?:py|python[\d.]*|node|perl|ruby|bash|sh|zsh|pwsh|powershell|source|\.|.*\.(?:sh|ps1|py|js|bat|cmd))\z", I, Rx);
    private static readonly Regex Makes = new(@"\A(?:rm|rmdir|mkdir|touch|ln|truncate|dd|install|patch|unzip|tar|del|erase|rd|ren|md|ri|ni|remove-item|new-item|rename-item|clear-content|expand-archive)\z", I, Rx);
    /// <summary>A repo's own tool that says by its name or its first word that it only looks.</summary>
    private static readonly Regex Checking = new(@"\A(?:\S*(?:check|replay|verify|probe|measure|compare)\S*|\S+ (?:check|owed|replay|verify|show|list|status|compare|verdicts|review)\b)", I, Rx);
    private static readonly Regex Heredoc = new(@"\G[^\n]*<<-?\s*[""']?(?<t>\w+)[""']?[^\n]*\n(?<b>[\s\S]*?)\n\s*\k<t>\s*(?:\n|\z)", RegexOptions.CultureInvariant, Rx);
    private static readonly Regex NetWrites = new(@"File\w*\]::(?:WriteAll|AppendAll|Create|Delete|Move|Copy|Replace|OpenWrite)\w*|Directory\]::(?:Create|Delete|Move)|\bStreamWriter\b|\.Save\w*\(|\.(?:Delete|MoveTo|CopyTo)\(", RegexOptions.CultureInvariant, Rx);

    /// <summary>A shell text with $1, $2, $@ as it is given them.</summary>
    private static string Handed(string body, IReadOnlyList<string> args) => Regex.Replace(body, @"""\$[@*]""|\$(?:(?<n>[1-9])|\{(?<n>[1-9])\}|[@*])", m =>
        !m.Groups["n"].Success ? string.Join(' ', args) : int.Parse(m.Groups["n"].Value) is var n && n <= args.Count ? args[n - 1] : "", RegexOptions.None, Rx);

    /// <summary>A word that is a path: it has a slash or an ending, and stands, or its folder does.</summary>
    private static bool IsPath(string word, string? full, bool code = false) => full is not null && !word.Contains("://") && word.IndexOfAny(['<', '>', '|', '"', '\n', '*']) < 0 && !Regex.IsMatch(word, code ? @"\A[./\\]*(?:\.\w+)?\z" : @"\A(?:\.\w+|[/\\]+)?\z", RegexOptions.None, Rx)
        && (Path.Exists(full) || code && Regex.IsMatch(word, @"\A(?:[A-Za-z]:|/[a-z]/)|\A[\w.-]+/[^ ]*\.\w{1,8}\z", RegexOptions.None, Rx) || Regex.IsMatch(word, code ? @"[\\/]|\A[\w-]+\.[A-Za-z]\w{0,7}\z" : @"[\\/]", RegexOptions.None, Rx) && Directory.Exists(Path.GetDirectoryName(full)));

    /// <summary>The command's neutral copy with one more character read as a separator: where it stands as ; the shell reads it, and where
    /// it is blank it is text (in quotes, a comment, a heredoc's body).</summary>
    private static string Neutral(string command, char also, Shell shell) =>
        ShellText.Neutralise(Regex.Replace(command, (shell == Shell.PowerShell && also == '>' ? "(?<!#)" : "") + also, ";", RegexOptions.None, Rx), shell).Neutral;

    /// <summary>Where each outermost $( ) of a command stands, its $( and ) included.</summary>
    private static List<(int From, int Length)> Substitutions(string command, Shell shell)
    {
        var found = new List<(int, int)>();
        var neutral = ShellText.Neutralise(command, shell).Neutral;
        for (var i = 0; i + 1 < neutral.Length; i++)
        {
            if (neutral[i] != '$' || neutral[i + 1] != '(') continue;
            var open = 1;
            var end = i + 2;
            for (; end < neutral.Length && open > 0; end++) open += neutral[end] switch { '(' => 1, ')' => -1, _ => 0 };
            if (open > 0) break;   // never closed
            found.Add((i, end - i));
            i = end - 1;
        }
        return found;
    }

    /// <summary>A word with its variables read: what the command itself gave them before (a plain or double-quoted value, the first item of a
    /// for loop's list, $(cygpath ... x) as x), else this PC's environment (LOCALAPPDATA, TEMP). One set by another command stays as written.</summary>
    internal static string Named(string word, string before, string? sets = null, int depth = 0) => depth > 4 ? word : Regex.Replace(word, @"\$\{?(?:env:)?(?<n>[A-Za-z_]\w*)\}?", v =>
    {
        if (v.Groups["n"].Value == "_") return v.Value;   // PowerShell's $_, not the shell's own _
        var n = Regex.Escape(v.Groups["n"].Value);
        if (Regex.Matches(before, @"(?<=^|[\s;&|(])(?:\$?" + n + @"\s*=\s*|for\s+" + n + @"\s+in\s+)", RegexOptions.None, Rx)
                .LastOrDefault(m => sets is null || m.Value.IndexOf('=') is var at && (at < 0 ? sets[m.Index] != ' ' : sets[m.Index + at] == ';')) is not { } set)
            return Environment.GetEnvironmentVariable(v.Groups["n"].Value) is { Length: > 0 } env ? env : v.Value;
        if (Regex.Match(before[(set.Index + set.Length)..], @"\A\(?Join-Path\s+(?:-Path\s+)?(?<a>""[^""]*""|'[^']*'|[^\s(]+)\s+(?:-ChildPath\s+)?(?<b>""[^""]*""|'[^']*'|[^\s;)]+)", I, Rx) is { Success: true } j)
            return Named(j.Groups["a"].Value.Trim('"', '\''), before[..set.Index], null, depth + 1) + "/" + j.Groups["b"].Value.Trim('"', '\'');
        var given = Regex.Match(before[(set.Index + set.Length)..], @"\A(?:""?\$\(cygpath\s+-\w+\s+)?(?:""(?<d>[^""`]*)""|'(?<s>[^']*)'|(?<d>[^\s;&|`""'()]+))", RegexOptions.None, Rx);
        // PowerShell runs an unquoted value ($o = Join-Path ...): only a quoted one is a plain value there
        return !given.Success || given.Value.Contains("$(") && !given.Value.Contains("$(cygpath") || set.Value[0] == '$' && given.Value[0] is not ('"' or '\'') ? v.Value
            : given.Groups["s"].Success ? given.Groups["s"].Value : Named(given.Groups["d"].Value, before[..set.Index], sets, depth + 1);
    }, RegexOptions.None, Rx);

    /// <summary>A call's words without the empty ones and without its redirects (2&gt;/dev/null, &lt;&lt;'EOF', &lt; file).</summary>
    private static List<string> Bare(List<string> words) =>
        words.Where((w, k) => w.Length > 0 && !Regex.IsMatch(w, @"\A(?:\d|&)?[<>]", RegexOptions.None, Rx) && !(k > 0 && Regex.IsMatch(words[k - 1], @"\A(?:\d|&)?(?:<<?-?|<<<|>>?)\z", RegexOptions.None, Rx))).ToList();

    private static string? Value(List<string> args, string flag) =>
        args.FindIndex(w => Regex.IsMatch(w, flag, I, Rx)) is >= 0 and var k && k + 1 < args.Count ? args[k + 1] : null;

    /// <summary>The facts as they are now: git for the checkout, the session's list, the transcript's end.</summary>
    /// <param name="sandbox">for tries on throwaway folders, off unless the settings line says <c>--sandbox DIR</c>: the repos are the checkouts under DIR and no other, and a headless session's messages count as typed.</param>
    public static Facts Live(string? sandbox = null) => new(
        sandbox is null ? Checkout : p => BashGuard.GitRoot(Directory.Exists(p) ? p : Path.GetDirectoryName(p)) is { } r && r.StartsWith(Path.GetFullPath(sandbox), StringComparison.OrdinalIgnoreCase) ? r : null,
        Ignored,
        o => File.Exists(S(o, "transcript_path")) ? JobList.Read(S(o, "session_id"), S(o, "transcript_path"), sandbox is not null) : throw new FileNotFoundException("the session's transcript is not there"),
        root => Git.Exec(root, TimeSpan.FromSeconds(5), "-c", "core.quotepath=off", "diff", "--cached", "--name-only") is { Ok: true } r
            ? r.Stdout!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : throw new IOException($"git could not say what is staged in {root}"));

    internal static string? Checkout(string path)
    {
        if (BashGuard.GitRoot(Directory.Exists(path) ? path : Path.GetDirectoryName(path)) is not { } root) return null;
        var main = root;
        if (File.Exists(Path.Combine(root, ".git")))   // a worktree's .git is a file that says where its repo is
        {
            var says = File.ReadAllText(Path.Combine(root, ".git")).Replace("gitdir:", "").Trim().Replace('/', '\\');
            if (says.IndexOf(@"\.git\", StringComparison.OrdinalIgnoreCase) is > 0 and var k) main = says[..k];
        }
        if (!Reviewer.SearchRepos.Any(r => main.Equals(Path.Combine(Reviewer.SearchRoot, r), StringComparison.OrdinalIgnoreCase))) return null;
        return Path.GetRelativePath(root, path).Split('\\')[0].Equals(".git", StringComparison.OrdinalIgnoreCase) ? null : root;
    }

    internal static IReadOnlySet<string> Ignored(string root, IReadOnlyList<string> rels)
    {
        if (rels.Count == 0) return new HashSet<string>();
        var r = Git.ExecInput(root, TimeSpan.FromSeconds(5), string.Join('\0', rels) + '\0', "check-ignore", "-z", "--stdin");
        if (r.ExitCode is not (0 or 1)) throw new IOException($"git could not say what is ignored in {root}");   // 1 = none of them
        return (r.Stdout ?? "").Split('\0', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
