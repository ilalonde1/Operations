using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// ONE PLAN REVIEW BY A FRESH READER BEFORE WORK STARTS (Ian 31 Dec, #168665: "cut it down to the five"), the PreToolUse decision
/// of <c>kor plan-review --hook</c>. Ian 14 Nov 2026: "It catches and refines your PLAN before you do anything".
/// REFUSES TWO THINGS: a lead's own first write in a KOR repo with no passed plan (<see cref="DecideLead"/>); and an Agent launch, but for the read-only kinds (<see cref="ReadOnlyAgents"/>), whose exact prompt holds no GO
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
        if (S(payload, "tool_name") != "Agent") return DecideLead(payload, facts ?? Live);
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

    // ---- a lead's own work (Ian, 31 Dec: "that's LUDICROUS!!!! It fucking better be") -----------------------------------------------

    /// <summary>What the lead's rule reads from outside the call; the replay and the tests give their own.</summary>
    /// <param name="RepoOf">the checkout (a repo's or its worktree's root) of one of the KOR repos the path is in, null when it is in none.</param>
    /// <param name="Ignored">which of these paths of a checkout git ignores, asked once for all of them and only before a refusal.</param>
    /// <param name="Passed">the plans that hold a GO in this session: when, and the text.</param>
    /// <param name="LastTyped">Ian's last typed message in this session; null = none was read.</param>
    /// <param name="Staged">what is staged in a checkout, by its path there; null = not known.</param>
    public sealed record Facts(Func<string, string?> RepoOf, Func<string, IReadOnlyList<string>, IReadOnlySet<string>> Ignored, Func<string, IEnumerable<(DateTimeOffset At, string Text)>> Passed,
                               Func<JsonElement, (DateTimeOffset At, string Text)?> LastTyped, Func<string, IReadOnlyList<string>?> Staged);

    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan Rx = TimeSpan.FromSeconds(1);
    private static readonly string[] FileTools = { "Edit", "Write", "MultiEdit", "NotebookEdit" };
    private static readonly Regex HandoverFile = new(@"(^|[-_])(HANDOVER|STATE)([-_.]|$)", I, Rx);
    private static readonly Regex AsksHandover = new(@"\bhand(ing|s|ed)?[\s-]?(over|off)\b", I, Rx);
    private static readonly Regex Note = new(@"\Alanes/.*\.(?:md|txt)\z", I, Rx);
    private static readonly Regex PlanFile = new(@"\A(?:lanes/(?:.*/)?BRIEF-[^/]*\.md|docs/codex/.*)\z", I, Rx);

    /// <summary>
    /// IN A LEAD'S OWN SESSION the first call that writes a file in one of the KOR repos (<see cref="Reviewer.SearchRepos"/>) is refused,
    /// unless a plan passed in this session (GO or accept) is newer than Ian's last typed message, or names that file or its folder
    /// in its Folders: or Scope: line (<see cref="Places"/>): a mention anywhere else opens nothing.
    /// A call that writes: Edit, Write, MultiEdit, NotebookEdit; the shell forms of <see cref="ShellWrites"/>; git commit, the backstop.
    /// FREE: a brief (lanes/**/BRIEF-*.md, docs/codex); the lead's own notes (.md and .txt under lanes/); a HANDOVER or STATE file, there or
    /// anywhere, only when his last typed message asks for a handover; what git ignores; everything outside the repos; a helper's call (the payload's agent_id; its brief has passed).
    /// DOES NOT COVER: a shell form not listed, until its commit; git merge, rebase, cherry-pick and commit-tree, which move commits already made; a script or program that writes when run; a path built at run time; a
    /// session in which he typed nothing (a headless one); a transcript that cannot be read (allowed, and said); whether the work follows the plan.
    /// A folder that a Scope line names as out of bounds still opens, and so does a word there that is also a folder's name (docs), in each repo that has one.
    /// A helper's brief passed since his last message opens the lead's own work too. SAME-CLASS MISS: a commit made by a script.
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

        (DateTimeOffset At, string Text)? last = null;
        List<(DateTimeOffset At, string Text)>? passed = null;
        var closed = new List<(string Root, string Rel)>();
        string? commit = null;
        foreach (var w in writes)
        {
            if (facts.RepoOf(w.Path) is not { } root) continue;
            if (last is null)
            {
                if ((last = facts.LastTyped(payload)) is not { } typed) return null;
                passed = facts.Passed(S(payload, "session_id")).ToList();
                if (passed.Any(p => p.At > typed.At)) return null;
            }
            bool Open(string rel) => Free(rel, last.Value.Text) || passed!.Any(p => Names(p.Text, root, rel));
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
            commit ??= Refusal(root, said);
        }
        foreach (var of in closed.GroupBy(c => c.Root))
        {
            var ignored = facts.Ignored(of.Key, of.Select(c => c.Rel).Where(x => x != ".").Distinct().ToList());
            if (of.FirstOrDefault(c => !ignored.Contains(c.Rel)) is { Rel: { } first }) return Refusal(of.Key, first);
        }
        return commit;
    }

    private static string Refusal(string root, string rel) =>
        $"PLAN REVIEW: no plan for this job has been passed by a fresh reader, and this call changes {Path.GetFileName(root)} ({rel}). " +
        "Write five lines (what will be usable, what we already have, the smallest change, a line Folders: with what you will change, who else checks it) to lanes/<date>/BRIEF-<NAME>.md and run kor plan-review review <file>.";

    private static bool Free(string rel, string lastTyped) =>
        PlanFile.IsMatch(rel) || (HandoverFile.IsMatch(rel[(rel.LastIndexOf('/') + 1)..]) ? AsksHandover.IsMatch(lastTyped) : Note.IsMatch(rel));

    // where a plan says what it will change: the line that starts with it, and the bullet or indented lines directly under it
    // (when it is a bullet itself, only the lines indented deeper: the next bullet is another subject)
    private const string PlacesLabel = @"(?:\*\*)?(?:Folders(?: changed)?|Scope)(?:\*\*)?:[^\n]*";
    private static readonly Regex Places = new(@"^(?:" + PlacesLabel + @"(?:\n(?:[ \t]+\S|[-*+•][ \t])[^\n]*)*|(?<in>[ \t]*)[-*+•][ \t]+" + PlacesLabel + @"(?:\n\k<in>[ \t]+\S[^\n]*)*)", I | RegexOptions.Multiline, Rx);

    /// <summary>The plan names, among its <see cref="Places"/>, the file (its name, alone or with the folders before it) or a folder it is in (the folder's
    /// whole path in the repo, that repo's name before it allowed); or the checkout's full path. App/docs does not name docs, nor src/One.cs other/One.cs.</summary>
    internal static bool Names(string plan, string root, string rel)
    {
        var text = string.Join('\n', Places.Matches(plan).Select(m => m.Value)).Replace('\\', '/');
        var folder = Path.GetFileName(root);   // the repo's name, or its worktree's (Operations-x); a worktree with a name of its own may be any repo's
        var own = Reviewer.SearchRepos.Where(r => (folder + "-").StartsWith(r + "-", StringComparison.OrdinalIgnoreCase)).ToArray();
        var before = @"(?:(?<![A-Za-z0-9_.\-/])|(?<=(?<![A-Za-z0-9_.\-])(?:" + string.Join('|', (own.Length > 0 ? own : Reviewer.SearchRepos).Append(folder).Select(Regex.Escape)) + @"|(?<!/)\.)/))";
        bool Has(string s) => Regex.IsMatch(text, before + Regex.Escape(s) + @"/?(?![A-Za-z0-9_\-/]|\.[A-Za-z0-9])", I, Rx);
        for (var end = rel; rel != "."; end = end[(end.IndexOf('/') + 1)..])
        {
            if (Has(end)) return true;
            if (!end.Contains('/')) break;
        }
        for (var d = rel; d.LastIndexOf('/') is > 0 and var at;)
            if (Has(d = d[..at])) return true;
        return Has(root.Replace('\\', '/'));
    }

    /// <summary>One path a call writes. For a git commit: its folder, and in <paramref name="Added"/> what the same command stages first or names
    /// in the commit itself ("*" = not known by name); <paramref name="Only"/> = it names its files, so what else is staged stays out of it.</summary>
    internal sealed record Written(string Path, IReadOnlyList<string>? Added, bool Only = false);

    private static readonly Regex GitCall = new(@"\A(?i:git)(?:\s+-C\s+(?<c>""[^""]*""|'[^']*'|\S+)|\s+-c\s+(?:""[^""]*""|'[^']*'|\S+)|\s+--no-pager)*\s+(?<v>apply|commit|add|rm|mv|reset|stash|merge|cherry-pick)(?=\s|\z)(?<rest>[\s\S]*)\z", RegexOptions.CultureInvariant, Rx);   // -C is a folder, -c a setting
    private static readonly Regex MayWrite = new(@">|\b(?:sed|perl|tee|cp|mv|apply|commit|Set-Content|Add-Content|Out-File|Copy-Item|Move-Item)\b", I, Rx);
    // git commit's options that take the next word
    private static readonly Regex CommitValue = new(@"\A(?:-[A-Za-z]*[mFCct]|--(?:message|file|author|date|template|reuse-message|reedit-message|fixup|squash|trailer|cleanup))\z", RegexOptions.CultureInvariant, Rx);
    // -i among the flags, never in the program text
    private static readonly Regex SedInPlace = new(@"\A(?:-[bnErsuz]*i|--in-place(?:=|\z))", RegexOptions.CultureInvariant, Rx);
    private static readonly Regex PerlInPlace = new(@"\A-[0-9acfglnpsStTuUvwWX]*i", RegexOptions.CultureInvariant, Rx);
    private static readonly Regex Lister = new(@"\A(?:xargs(?:\s+-[InPLsd]\s*\S+|\s+-\S+)*|find\s[\s\S]*?\s-exec(?:dir)?)\s+", RegexOptions.CultureInvariant, Rx);

    /// <summary>
    /// The paths a command writes in the plain forms (those of BashGuard's WriteMarker, and perl -i and tee): sed -i, perl -i, a
    /// redirect, tee, Set-Content, Add-Content, Out-File, Copy-Item, Move-Item, cp, mv, git apply; and git commit. Only what the shell would
    /// run: a mention in quotes, a comment and a heredoc's body are none. The folder follows each cd; a variable is read by <see cref="Named"/>.
    /// A path that cannot be read is left out; sed -i and perl -i given their files by xargs or find count for the folder they run in.
    /// </summary>
    internal static List<Written> ShellWrites(string command, Shell shell, string? cwd, int depth = 0)
    {
        var found = new List<Written>();
        if (!MayWrite.IsMatch(command)) return found;
        // each $( ) is read on its own, in the folder of the piece it stands in; there it is a value not known, as long as it was
        var whole = command;
        var inside = Substitutions(command, shell);
        foreach (var (from, length) in inside) command = command[..from] + '$' + new string('_', length - 1) + command[(from + length)..];
        // a > that survives as a separator is one the shell reads; one in quotes, a comment or a heredoc is blanked (ShellText)
        var neutral = Neutral(command, '>', shell);
        var sets = Neutral(whole, '=', shell);
        var dir = cwd;
        var added = new List<string>();
        var outside = new Stack<string?>();   // a cd inside ( ) ends with it
        var ended = "";
        foreach (var piece in BashGuard.Pieces(command, shell))
        {
            if (ended == "(") outside.Push(dir);
            else if (ended == ")" && outside.TryPop(out var back)) dir = back;
            ended = piece.After;
            if (piece.Text.Length == 0) continue;
            var before = whole[..piece.Start];
            foreach (var (from, length) in inside.Where(x => depth < CommandSegments.MaxDepth && x.From >= piece.Start && x.From < piece.Start + piece.Text.Length))
                found.AddRange(ShellWrites(whole.Substring(from + 2, length - 3), shell, dir, depth + 1));
            string? At(string word, string? from)
            {
                word = Named(word, before, sets).TrimEnd('\r');
                if (word.Length == 0 || word[0] == '$') return null;
                word = Regex.Replace(word, @"\$\{?\w+\}?", "_", RegexOptions.None, Rx);   // a name built at run time inside a folder that is known
                return from is null && !Regex.IsMatch(word, @"\A(?:[A-Za-z]:|[/\\~])", RegexOptions.None, Rx) ? null : CommandSegments.ResolvePath(word, from ?? "C:/", shell);
            }
            void Add(string? path) { if (path is not null) found.Add(new Written(path, null)); }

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
                if (arrow || i + 1 >= end || command[i + 1] is '&' or '=' or '(') continue;
                var target = BashGuard.Words(command[(i + 1)..end].TrimStart('|'), shell).FirstOrDefault() ?? "";
                if (target.IndexOf('<') is >= 0 and var cut) target = target[..cut];
                if (target.Length == 0 || target.StartsWith("/dev/", StringComparison.Ordinal) || target.Equals("NUL", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(target, @"\A(?:\$null|[\d.]+)\z", I, Rx)) continue;
                Add(At(target, dir));
            }

            var head = BashGuard.Head(command[piece.Start..first]);
            if (CommandSegments.ChangeDir.Match(head) is { Success: true } cd)
            {
                dir = BashGuard.Words(cd.Groups["d"].Value, shell).FirstOrDefault(w => w != "--") is { } to ? At(to, dir) : dir;
                continue;
            }
            if (depth < CommandSegments.MaxDepth && CommandSegments.SubShell.Match(head) is { Success: true } sub
                && CommandSegments.InnerCommand(sub.Groups["arg"].Value.Trim(), sub.Groups["flag"].Value, sub.Groups["sh"].Value) is { } inner)
            {
                found.AddRange(ShellWrites(inner, CommandSegments.ShellOf(sub.Groups["sh"].Value), dir, depth + 1));
                continue;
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
                        break;
                    }
                    case "reset" or "stash" or "merge" or "cherry-pick": added.Add("*"); break;   // what is staged after it is not known before
                    case "apply" when !rest.Any(w => w is "--check" or "--stat" or "--numstat" or "--summary" or "--cached"): Add(at); break;
                    case "commit" when at is not null && !rest.Any(w => w is "--dry-run" or "--help" or "-h"):
                        var files = rest.Where((w, k) => !w.StartsWith('-') && !(k > 0 && CommitValue.IsMatch(rest[k - 1]) && !rest.Take(k - 1).Contains("--"))).ToList();
                        var all = rest.TakeWhile(w => w != "--").Any(w => w is "--all" || w.StartsWith("--pathspec", StringComparison.Ordinal) || Regex.IsMatch(w, @"\A-[b-ln-z]*a[a-z]*\z", RegexOptions.None, Rx));
                        found.Add(all ? new Written(at, ["*"]) : files.Count == 0 ? new Written(at, added.ToArray())
                            : new Written(at, Paths(files).Concat(rest.Any(w => w is "-i" or "--include") ? added : []).ToArray(), !rest.Any(w => w is "-i" or "--include")));
                        break;
                }
                continue;
            }

            var words = BashGuard.Words(head[(listed.Success ? listed.Length : 0)..], shell);
            if (words.Count == 0) continue;
            var program = BashGuard.Program(words[0]);
            var args = words.Skip(1).ToList();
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
                    if (paths.Count == 0 && listed.Success) Add(dir);   // xargs or find hands it the files
                    paths.ForEach(Add);
                    break;
                }
                case "tee": plain.ForEach(w => Add(At(w, dir))); break;
                case "cp" or "mv" or "copy-item" or "move-item":
                {
                    var into = Value(args, program is "cp" or "mv" ? @"\A(?:-t|--target-directory)\z" : @"\A-Dest\w*\z");
                    var sources = program is "cp" or "mv" ? plain : Value(args, @"\A-(?:Path|LiteralPath)\z") is { } p ? new List<string> { p }.Concat(plain.Where(w => w != p)).ToList() : plain;
                    if (into is null && sources.Count > 1) into = sources[^1];
                    sources = sources.Where(w => w != into).ToList();
                    if (program is "mv" or "move-item") sources.ForEach(w => Add(At(w, dir)));
                    if (into is null || At(into, dir) is not { } dest) break;
                    if (!into.EndsWith('/') && !into.EndsWith('\\') && !Directory.Exists(dest)) Add(dest);
                    else if (sources.Count == 0) Add(dest);
                    else foreach (var s in sources) Add(Path.Combine(dest, Regex.Replace(s.TrimEnd('/', '\\'), @"\A.*[/\\]|[""<>|:*?$]", "", RegexOptions.Singleline, Rx)));
                    break;
                }
                case "set-content" or "add-content" or "out-file":
                {
                    var to = Value(args, @"\A-(?:Path|LiteralPath|FilePath)\z") ?? args.Where((w, k) => !w.StartsWith('-') && !(k > 0 && Regex.IsMatch(args[k - 1], @"\A-(?:Encoding|Value|Width|InputObject|Stream)\z", I, Rx))).FirstOrDefault();
                    if (to is not null) Add(At(to, dir));
                    break;
                }
            }
        }
        return found;
    }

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
        var n = Regex.Escape(v.Groups["n"].Value);
        if (Regex.Matches(before, @"(?<=^|[\s;&|(])(?:\$?" + n + @"\s*=\s*|for\s+" + n + @"\s+in\s+)", RegexOptions.None, Rx)
                .LastOrDefault(m => sets is null || m.Value.IndexOf('=') is var at && (at < 0 ? sets[m.Index] != ' ' : sets[m.Index + at] == ';')) is not { } set)
            return Environment.GetEnvironmentVariable(v.Groups["n"].Value) is { Length: > 0 } env ? env : v.Value;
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

    /// <summary>The facts as they are now: git for the checkout, the session's review ledger, the transcript's end.</summary>
    public static readonly Facts Live = new(Checkout, Ignored, ReviewStore.PassedIn, LastTyped,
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

    /// <summary>Null = he typed nothing in this session. A transcript that is not there, or none of his messages in the part that is read
    /// (its last 32 MB), throws: the hook then allows the call and says that it could not look.</summary>
    private static (DateTimeOffset At, string Text)? LastTyped(JsonElement payload)
    {
        var transcript = S(payload, "transcript_path");
        var typed = AskedGuard.RecentTyped(S(payload, "session_id"), transcript, DateTimeOffset.UtcNow, 1) ?? throw new FileNotFoundException("the session's transcript is not there");
        if (typed.Count > 0) return typed[^1];
        return new FileInfo(transcript).Length <= AskedGuard.MostRead ? null : throw new InvalidDataException("no message of Ian's in the transcript's last 32 MB");
    }
}
