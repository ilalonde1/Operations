using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Stall;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): Framework tools/commit_scope_guard.py ported (board row 1211; mistakes 4 and 143), with ONE
/// change, the narrowing Ian's keep-or-cut list asked for (#154294: 0 right / 21 wrong, every wrong one a helper refused for
/// its own files, because the Python read only the session's MAIN transcript, record #133689).
///
/// Mistake 4, 27 Oct (b09e61c): a bare `git commit` swept Standard Details' staged move in under another session's message.
/// Mistake 143, 9 Nov (KOR.Drafter cc61417): `git add` of 2 files then a plain `git commit` committed 92 files another lead had
/// staged. The index belongs to every session in the checkout and a commit takes all of it; a git hook cannot tell sessions
/// apart, the session's own transcript can.
///
/// THE COMMIT REFUSAL (<see cref="Decide"/>, Bash | PowerShell). For each `git [-C dir] [-c k=v] commit ...` segment
/// (<see cref="CommandSegments.Split"/>; `cd X` / `Set-Location X` / `pushd X` before it followed, else the hook's cwd) the paths
/// the commit will carry: with a pathspec (`-- p...` or bare paths) the files under it that differ from HEAD (tree or index);
/// with -a / --all every tracked change plus the index; otherwise the index. Each must be NAMED before this call: the path
/// (repo-relative or absolute, any slash, any case) or its file name in the file_path of a Write / Edit / MultiEdit /
/// NotebookEdit or in the text of a Bash / PowerShell command; or a directory holding it named in a `git add|mv|rm`. The commit
/// command itself does not count. A commit carrying any unnamed path is refused, listing up to 10.
/// WHOSE CALLS NAME (the narrowing, the coordinator's rule of 14 Dec): (a) a call carrying agent_id (a helper) is judged on that
/// helper's own transcript only (<see cref="StallTranscript.PathFor"/>); if that file is not there the commit is REFUSED and
/// says so (fail closed, never widened to other transcripts); (b) a call with no agent_id (a main session) is judged on its own
/// transcript PLUS its own helpers' (&lt;session&gt;/subagents/agent-*.jsonl): a session owns the work of the helpers it launched,
/// so a coordinator committing a helper's files by path passes, while another SESSION's staged files are still refused.
///
/// D9 W11 (26 Dec, 22654 23464 23465 23467): an unnamed path also passes when it is a pending merge's own entry and the merge is
/// this session's own (<see cref="NotFromItsMerge"/>: MERGE_HEAD = a ref its own `git merge|pull` call names, and the index
/// entry = git's own clean merge-tree entry). Conflict resolutions and every other staged file still need naming.
///
/// THE FIRST-EDIT WARNING (<see cref="DirtyWarning"/>, Write | Edit | MultiEdit | NotebookEdit): on a session's first edit in
/// a checkout (one record per session and tree, 24 h, in %LOCALAPPDATA%\KOR\dirty-checkout-warn - the Python's own store and
/// format, so the two never both warn), the uncommitted paths its transcript family (main + its helpers, or a helper's parent
/// family) never named, each with the recent same-project sessions that did ("owner unknown" when none). Advice only, never a
/// denial; any fault is silent.
///
/// DOES NOT CATCH (same class): another session's HUNK inside a file this session also changed (KOR.Drafter 802ec475); a path
/// this session only MENTIONED counts as named (lenient by design; a file name shared by two folders matches by name); a commit
/// made another way (a script that runs git, a GUI, an alias, kor.exe, commit-tree); --amend judges only the new changes; a
/// main transcript that cannot be read, or git that fails, ALLOWS (fail open, as the Python) - only a helper's missing own
/// transcript refuses; a helper's commit of files its PARENT wrote is refused (its own transcript does not name them).
/// </summary>
public static class CommitScopeGuard
{
    /// <summary>The Python's guard name: oversight.GuardRefusal rows stay one series across the port.</summary>
    public const string GuardName = "commit_scope";

    private const string Head = "COMMIT SCOPE GUARD (row 1211; mistakes 4, 143): ";

    public static readonly string[] TouchTools = { "Write", "Edit", "MultiEdit", "NotebookEdit" };

    private static readonly HashSet<string> ValueOpts = new(StringComparer.Ordinal)
    {
        "-m", "-F", "-c", "-C", "-t", "--message", "--file", "--author", "--date", "--fixup", "--squash",
        "--template", "--cleanup", "--trailer", "--reuse-message", "--reedit-message",
    };

    private static readonly Regex GitAddMvRm = new(@"\bgit\b[^\n]*\b(add|mv|rm)\b", RegexOptions.CultureInvariant);

    public static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The refusal: the reason shown, its first line (GuardRefusal.Rule) and what it matched (the command).</summary>
    public sealed record Refusal(string Reason, string Rule, string Matched);

    /// <summary>One shell call as the hook sees it.</summary>
    /// <param name="ToolUseId">the call being judged: its own line never names anything.</param>
    public sealed record Call(string Command, Shell Shell, string? Cwd, string? Transcript, string? Session, string? Agent, string? ToolUseId);

    public static string Norm(string? p) => (p ?? "").Replace('\\', '/').ToLowerInvariant();

    // ---- the commit refusal --------------------------------------------------------------------------------------------

    /// <summary>The refusal for a Bash / PowerShell call, or null (allow).</summary>
    public static Refusal? Decide(Call c)
    {
        if (!c.Command.Contains("commit", StringComparison.Ordinal)) return null;
        var found = Commits(c.Command, c.Shell, c.Cwd);
        if (found.Count == 0) return null;
        var helper = !string.IsNullOrWhiteSpace(c.Agent)
                     || c.Transcript?.Replace('\\', '/').Contains("/subagents/", StringComparison.OrdinalIgnoreCase) == true;
        var files = Files(c, helper, out var missing);
        if (missing is not null)
        {
            var reason = Head + $"this helper's own transcript could not be read ({missing}), so its own work cannot be told from " +
                         "another session's - refused (fail closed: a helper is judged on its own transcript only, never widened to " +
                         "another's). Commit from the session that launched you, or stop and report your staged paths to it.";
            return new Refusal(reason, FirstLine(reason), c.Command);
        }
        if (files is null) return null;   // a main session whose transcript is not there: fail open, as the Python
        var named = Named(files, c.ToolUseId);
        if (named is null) return null;
        var problems = new List<(string Top, int N, List<string> Bad)>();
        foreach (var (repo, args) in found)
        {
            var (all, paths) = Parse(args);
            var got = Carried(repo ?? c.Cwd ?? Environment.CurrentDirectory, all, paths);
            if (got is null) continue;   // git failed: fail open
            var bad = Unnamed(got.Value.Top, got.Value.Rels, named.Value.Touched, named.Value.Texts);
            if (bad.Count > 0) bad = NotFromItsMerge(got.Value.Top, bad, named.Value.Texts, all || paths.Count > 0);
            if (bad.Count > 0) problems.Add((got.Value.Top, got.Value.Rels.Count, bad));
        }
        if (problems.Count == 0) return null;
        var who = helper ? "this helper (its own transcript)" : "this session or its helpers";
        var lines = problems.Select(p => $"{p.Top}: {p.Bad.Count} of {p.N} carried path(s) never named by {who}: "
                                         + string.Join(", ", p.Bad.Take(10)) + (p.Bad.Count > 10 ? $" ... (+{p.Bad.Count - 10} more)" : ""));
        var text = Head + $"this commit would carry paths {who} never wrote, edited or named - another session's staged or changed " +
                   "files in a shared checkout.\n" + string.Join("\n", lines) +
                   "\nMistake 143, 9 Nov: 'git add' of 2 files then a plain 'git commit' committed 92 files another lead had " +
                   "staged. Commit ONLY your own paths, by name: git commit -m \"...\" -- <your paths>  (this leaves the " +
                   "rest of the index as it is for its owner). Never unstage or reset another session's files.";
        return new Refusal(text, FirstLine(text), c.Command);
    }

    private static string FirstLine(string s) { var l = s.Split('\n')[0]; return l.Length <= 200 ? l : l[..200]; }

    /// <summary>The transcripts whose calls name paths: a helper's own file (missing = <paramref name="missing"/> says
    /// which); a main session's own file and its helpers' (null when the main file is not there).</summary>
    internal static List<string>? Files(Call c, bool helper, out string? missing)
    {
        missing = null;
        if (helper)
        {
            var own = string.IsNullOrWhiteSpace(c.Agent) ? c.Transcript : StallTranscript.PathFor(c.Transcript, c.Session, c.Agent);
            if (own is null || !File.Exists(own))
            {
                missing = $"agent {c.Agent ?? "?"}: {own ?? (c.Transcript is null ? "no transcript in the hook input" : $"no subagents/agent-{c.Agent}.jsonl beside {c.Transcript}")}";
                return null;
            }
            return new List<string> { own };
        }
        if (string.IsNullOrWhiteSpace(c.Transcript) || !File.Exists(c.Transcript)) return null;
        return Family(c.Transcript);
    }

    /// <summary>A main transcript and its own helpers' files, &lt;dir&gt;/&lt;session&gt;/subagents/*.jsonl, in name order.</summary>
    public static List<string> Family(string main)
    {
        var list = new List<string> { main };
        var sub = Path.Combine(Path.ChangeExtension(main, null)!, "subagents");
        if (Directory.Exists(sub))
            list.AddRange(Directory.EnumerateFiles(sub, "*.jsonl").OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
        return list;
    }

    /// <summary>(touched file paths, command texts), normalised, from the calls in <paramref name="files"/> except the current
    /// one; calls before <paramref name="since"/> are skipped. Null when none of the files could be read.</summary>
    internal static (List<string> Touched, List<string> Texts)? Named(IEnumerable<string> files, string? currentId, DateTimeOffset? since = null)
    {
        var touched = new List<string>();
        var texts = new List<string>();
        var readable = false;
        foreach (var f in files)
        {
            List<StallCall> calls;
            try { calls = StallTranscript.ReadAll(f); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            readable = true;
            foreach (var call in calls)
            {
                if (currentId is not null && call.Id == currentId) continue;
                if (since is not null && (call.At is null || call.At < since)) continue;
                if (TouchTools.Contains(call.Tool)) touched.Add(Norm(call.Text));
                else if (call.Tool is "Bash" or "PowerShell") texts.Add(Norm(call.Text));
            }
        }
        return readable ? (touched, texts) : null;
    }

    /// <summary>[(repo dir, argv after 'commit')] for each git commit in the command, following cd X and git -C X.</summary>
    public static List<(string? Dir, List<string> Args)> Commits(string command, Shell shell, string? cwd)
    {
        var output = new List<(string?, List<string>)>();
        var here = cwd;
        foreach (var seg in CommandSegments.Split(command, shell))
        {
            var w = CommandSegments.Words(seg);
            if (w.Count == 0) continue;
            if (w[0] is "cd" or "Set-Location" or "pushd" && w.Count > 1)
            {
                here = Resolve(w[1], here);
                continue;
            }
            if (w[0] != "git") continue;
            int i = 1;
            var d = here;
            while (i < w.Count && w[i].StartsWith('-'))
            {
                if (w[i] == "-C" && i + 1 < w.Count) { d = Resolve(w[i + 1], d); i += 2; }
                else if (w[i] == "-c" && i + 1 < w.Count) i += 2;
                else i++;
            }
            if (i < w.Count && w[i] == "commit") output.Add((d, w.Skip(i + 1).ToList()));
        }
        return output;
    }

    private static string? Resolve(string target, string? here) =>
        CommandSegments.ResolvePath(target, here ?? Environment.CurrentDirectory) ?? target;

    /// <summary>(-a / --all given, the pathspec) - the Python's parse(), option for option.</summary>
    public static (bool All, List<string> Paths) Parse(IReadOnlyList<string> args)
    {
        var all = false;
        var paths = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a == "--") { paths.AddRange(args.Skip(i + 1)); break; }
            if (a is "-a" or "--all") all = true;
            else if (a.StartsWith("--", StringComparison.Ordinal)) { if (ValueOpts.Contains(a)) i++; }
            else if (a.StartsWith('-') && a.Length > 1)
            {
                var letters = a[1..];
                if (letters.Contains('a')) all = true;
                // a value-taking short option LAST in a cluster takes the next word; anywhere else, the rest of the word
                for (var k = 0; k < letters.Length; k++)
                    if (ValueOpts.Contains("-" + letters[k])) { if (k == letters.Length - 1) i++; break; }
            }
            else paths.Add(a);
        }
        return (all, paths);
    }

    /// <summary>(repo top, the repo-relative paths the commit will carry), or null when git fails.</summary>
    public static (string Top, List<string> Rels)? Carried(string repo, bool all, IReadOnlyList<string> paths)
    {
        List<string>? G(params string[] args)
        {
            var r = Git.Exec(repo, GitTimeout, new[] { "-C", repo }.Concat(args).ToArray());
            return r.Ok ? r.Stdout!.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0).ToList() : null;
        }
        if (!Directory.Exists(repo)) return null;
        var top = G("rev-parse", "--show-toplevel")?.FirstOrDefault();
        if (top is null) return null;
        var got = new HashSet<string>(StringComparer.Ordinal);
        List<string>? a, b;
        if (paths.Count > 0)
        {
            a = G(new[] { "diff", "--name-only", "HEAD", "--" }.Concat(paths).ToArray());
            b = G(new[] { "diff", "--cached", "--name-only", "--" }.Concat(paths).ToArray());
        }
        else if (all) { a = G("diff", "--name-only", "HEAD"); b = G("diff", "--cached", "--name-only"); }
        else { a = new List<string>(); b = G("diff", "--cached", "--name-only"); }
        if (a is null || b is null) return null;
        got.UnionWith(a);
        got.UnionWith(b);
        return (top, got.OrderBy(x => x, StringComparer.Ordinal).ToList());
    }

    private static readonly Regex MergeCall = new(@"\bgit\b(?<pre>[^\n;|&]*?)(?<![\w-])(?<verb>merge|pull)(?![\w-])(?<args>[^\n;|&]*)", RegexOptions.CultureInvariant);

    /// <summary>D9 W11 (F6.4: 22654, 23464, 23465, 23467 - a helper's own merge refused for the files the merge brought in): of
    /// the unnamed paths, those that are NOT a pending merge's own result. A path passes only when ALL of: the checkout has a
    /// MERGE_HEAD; one of this session's own calls (<paramref name="texts"/>: the helper's transcript, or the main session's
    /// family) is `git ... merge|pull &lt;ref&gt;` and that ref resolves, now, to MERGE_HEAD; and the path's index entry (mode
    /// and blob, or its absence) is exactly the entry in `git merge-tree --write-tree HEAD MERGE_HEAD` - the clean merge git
    /// itself computes. A conflict resolution (the merge tree holds the conflict markers, the index the fix) and any other
    /// staged file still need naming. Any git fault: the paths stay unnamed (refused). Same-class miss: a ref that moved
    /// since the merge (resolves elsewhere now) refuses a real merge; another session's staged change that happens to equal
    /// the merge result exactly passes (nothing of theirs is lost by it).</summary>
    internal static List<string> NotFromItsMerge(string top, List<string> bad, IReadOnlyList<string> texts, bool worktreeToo = false)
    {
        string? G(params string[] args)
        {
            var r = Git.Exec(top, GitTimeout, new[] { "-C", top }.Concat(args).ToArray());
            return r.ExitCode is 0 or 1 && !r.Expired ? r.Stdout : null;
        }
        var head = Git.Exec(top, GitTimeout, "-C", top, "rev-parse", "-q", "--verify", "MERGE_HEAD^{commit}");
        if (!head.Ok) return bad;
        var mergeHead = head.Stdout!.Trim().ToLowerInvariant();
        if (mergeHead.Length < 40) return bad;
        var started = false;
        foreach (var t in texts)
        {
            foreach (Match m in MergeCall.Matches(t))
            {
                if (m.Groups["args"].Value.Contains("--abort", StringComparison.Ordinal)) continue;
                foreach (var w in CommandSegments.Words(m.Groups["args"].Value).Where(w => !w.StartsWith('-')))
                {
                    if (mergeHead.StartsWith(w, StringComparison.Ordinal) && w.Length >= 7) { started = true; break; }
                    var r = Git.Exec(top, GitTimeout, "-C", top, "rev-parse", "-q", "--verify", w + "^{commit}");
                    if (r.Ok && r.Stdout!.Trim().Equals(mergeHead, StringComparison.OrdinalIgnoreCase)) { started = true; break; }
                }
                if (started) break;
            }
            if (started) break;
        }
        if (!started) return bad;
        var tree = G("merge-tree", "--write-tree", "--no-messages", "HEAD", "MERGE_HEAD")?.Split('\n')[0].Trim();
        if (tree is null || tree.Length < 40) return bad;
        var pathArgs = new[] { "--" }.Concat(bad).ToArray();
        var merged = Entries(G(new[] { "ls-tree", "-r", "--full-tree", tree }.Concat(pathArgs).ToArray()), fromTree: true);
        // review 7160: an entry absent from both maps is the merge's DELETION only when the path is in HEAD (a name git printed
        // quoted - non-ASCII - matches no pathspec and is absent from both, and must not read as a deletion)
        var inHead = Entries(G(new[] { "ls-tree", "-r", "--full-tree", "HEAD" }.Concat(pathArgs).ToArray()), fromTree: true);
        var index = Entries(G(new[] { "ls-files", "-s" }.Concat(pathArgs).ToArray()), fromTree: false);
        if (merged is null || index is null || inHead is null) return bad;
        // review 7133: `commit -a` or a pathspec commit takes the WORKING TREE, so a path with any unstaged change (another
        // session's edit, or an incoming file edited after the merge) is not the merge's entry, whatever its index says
        var dirty = new HashSet<string>(StringComparer.Ordinal);
        if (worktreeToo)
        {
            if (G(new[] { "diff", "--name-only" }.Concat(pathArgs).ToArray()) is not { } changed) return bad;
            dirty.UnionWith(changed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        return bad.Where(p => dirty.Contains(p) || !(merged.TryGetValue(p, out var mt) ? index.TryGetValue(p, out var it) && it == mt : !index.ContainsKey(p) && inHead!.ContainsKey(p))).ToList();
    }

    /// <summary>path -> "mode blob" from ls-tree (mode type blob\tpath) or ls-files -s (mode blob stage\tpath; a stage other
    /// than 0 is an unresolved conflict and makes the entry unique so it never matches).</summary>
    private static Dictionary<string, string>? Entries(string? output, bool fromTree)
    {
        if (output is null) return null;
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in output.Split('\n'))
        {
            var tab = line.IndexOf('\t');
            if (tab < 0) continue;
            var f = line[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var path = line[(tab + 1)..].TrimEnd('\r');
            if (f.Length < 3) continue;
            d[path] = fromTree ? $"{f[0]} {f[2]}" : f[2] == "0" ? $"{f[0]} {f[1]}" : $"conflict {Guid.NewGuid():N}";
        }
        return d;
    }

    /// <summary>The carried paths no call named - the Python's unnamed(), rule for rule.</summary>
    public static List<string> Unnamed(string top, IEnumerable<string> rels, IReadOnlyList<string> touched, IReadOnlyList<string> texts)
    {
        var topN = Norm(top).TrimEnd('/');
        var adds = texts.Where(t => GitAddMvRm.IsMatch(t)).ToList();
        var output = new List<string>();
        foreach (var rel in rels)
        {
            var r = Norm(rel);
            var full = topN + "/" + r;
            var b = r.Split('/')[^1];
            if (touched.Any(t => t == full || t.EndsWith("/" + r, StringComparison.Ordinal))) continue;
            if (texts.Any(t => t.Contains(r, StringComparison.Ordinal) || t.Contains(full, StringComparison.Ordinal) || t.Contains(b, StringComparison.Ordinal))) continue;
            var parts = r.Split('/')[..^1];
            var dirs = Enumerable.Range(1, parts.Length).Select(k => string.Join("/", parts.Take(k)) + "/").ToList();
            if (dirs.Any(d => adds.Any(t => t.Contains(d, StringComparison.Ordinal)))) continue;
            output.Add(rel);
        }
        return output;
    }

    // ---- the first-edit warning ----------------------------------------------------------------------------------------

    /// <summary>Where the first-edit records live (the Python's store) and the clock; tests give their own.</summary>
    public sealed record Store(string? Directory, DateTimeOffset Now)
    {
        public static Store Default(DateTimeOffset now) => new(
            Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } l ? Path.Combine(l, "KOR", "dirty-checkout-warn") : null, now);
    }

    public static readonly TimeSpan Expiry = TimeSpan.FromHours(24);

    /// <summary>The first-edit warning for a Write / Edit / MultiEdit / NotebookEdit, or null. Never throws.</summary>
    public static string? DirtyWarning(string? path, string? cwd, string? session, string? transcript, string? toolUseId, Store store)
    {
        try { return Dirty(path, cwd, session, transcript, toolUseId, store); }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    private static string? Dirty(string? path, string? cwd, string? session, string? transcript, string? toolUseId, Store store)
    {
        if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(session) || string.IsNullOrEmpty(transcript)) return null;
        var top = EditTop(path, cwd);
        if (top is null || !FirstEdit(session, top, store)) return null;
        var rels = DirtyPaths(top);
        if (rels is null || rels.Count == 0) return null;
        var root = TranscriptRoot(transcript);
        var own = FamilyNamed(root, transcript, toolUseId, null);
        if (own is null) return null;
        var bad = Unnamed(top, rels, own.Value.Touched, own.Value.Texts);
        if (bad.Count == 0) return null;
        var owners = bad.Take(10).ToDictionary(r => r, _ => new List<string>(), StringComparer.Ordinal);
        var since = store.Now - Expiry;
        var folder = Path.GetDirectoryName(root)!;
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (System.IO.Directory.Exists(folder))
        {
            foreach (var f in System.IO.Directory.EnumerateFiles(folder, "*.jsonl")) candidates.Add(f);
            foreach (var d in System.IO.Directory.EnumerateDirectories(folder))
            {
                var sub = Path.Combine(d, "subagents");
                if (System.IO.Directory.Exists(sub) && System.IO.Directory.EnumerateFiles(sub, "*.jsonl").Any()) candidates.Add(d + ".jsonl");
            }
        }
        candidates.RemoveWhere(x => string.Equals(Path.GetFullPath(x), Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase));
        foreach (var candidate in candidates.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            var calls = FamilyNamed(candidate, null, null, since);
            if (calls is null) continue;
            var missing = Unnamed(top, owners.Keys.ToList(), calls.Value.Touched, calls.Value.Texts).ToHashSet(StringComparer.Ordinal);
            foreach (var rel in owners.Keys.Where(k => !missing.Contains(k))) owners[rel].Add(Path.GetFileNameWithoutExtension(candidate));
        }
        var lines = owners.Select(kv => kv.Value.Count > 0 ? $"{kv.Key} (owner session {string.Join(", ", kv.Value)})" : $"{kv.Key} (owner unknown)").ToList();
        if (bad.Count > 10) lines.Add($"+{bad.Count - 10} more");
        return $"DIRTY CHECKOUT WARNING: first edit by session {session} in {top}. " +
               "These uncommitted paths were not written, edited or named by this session:\n" +
               string.Join("\n", lines) + "\nKeep other sessions' changes intact; commit only your own paths by name.";
    }

    /// <summary>A main transcript's family (itself and its helpers' files), skipping files untouched since
    /// <paramref name="since"/>; the current call is left out of <paramref name="current"/>'s file. Null when none was read.</summary>
    private static (List<string> Touched, List<string> Texts)? FamilyNamed(string root, string? current, string? currentId, DateTimeOffset? since)
    {
        var touched = new List<string>();
        var texts = new List<string>();
        var readable = false;
        foreach (var f in Family(root))
        {
            try
            {
                if (since is not null && File.GetLastWriteTimeUtc(f) < since.Value.UtcDateTime) continue;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            var same = current is not null && string.Equals(Path.GetFullPath(f), Path.GetFullPath(current), StringComparison.OrdinalIgnoreCase);
            if (!File.Exists(f)) continue;
            var calls = Named(new[] { f }, same ? currentId : null, since);
            if (calls is null) continue;
            readable = true;
            touched.AddRange(calls.Value.Touched);
            texts.AddRange(calls.Value.Texts);
        }
        return readable ? (touched, texts) : null;
    }

    /// <summary>A helper's project/&lt;parent&gt;/subagents/agent-*.jsonl belongs to project/&lt;parent&gt;.jsonl.</summary>
    public static string TranscriptRoot(string path)
    {
        var dir = Path.GetDirectoryName(path);
        return dir is not null && Path.GetFileName(dir) == "subagents" && Path.GetDirectoryName(dir) is { } parent ? parent + ".jsonl" : path;
    }

    /// <summary>The nearest folder holding .git (a folder, or a linked worktree's file) at or above the edited path - no git run.</summary>
    public static string? EditTop(string path, string? cwd)
    {
        string full;
        try { full = Path.GetFullPath(Path.Combine(cwd ?? Environment.CurrentDirectory, path)); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        for (var d = Path.GetDirectoryName(full); d is not null; d = Path.GetDirectoryName(d))
        {
            var marker = Path.Combine(d, ".git");
            if (System.IO.Directory.Exists(marker) || File.Exists(marker)) return d;
        }
        return null;
    }

    /// <summary>One NUL-delimited status: each untracked file, no git quoting; null when git fails.</summary>
    public static List<string>? DirtyPaths(string top)
    {
        var r = Git.Exec(top, TimeSpan.FromSeconds(10), "--no-optional-locks", "-C", top, "status", "--porcelain=v1", "-z", "--untracked-files=all");
        if (!r.Ok) return null;
        var records = r.Stdout!.Split('\0');
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < records.Length; i++)
        {
            var rec = records[i];
            if (rec.Length < 4) continue;
            paths.Add(rec[3..]);
            if (rec[..2].Contains('R') || rec[..2].Contains('C')) i++;   // -z puts the destination first, then the source
        }
        return paths.ToList();
    }

    /// <summary>Claims this session's one check of this tree (24 h), atomically. Any storage fault is false (no warning).</summary>
    public static bool FirstEdit(string session, string top, Store store)
    {
        if (string.IsNullOrEmpty(store.Directory) || string.IsNullOrEmpty(session)) return false;
        var now = store.Now.ToUnixTimeMilliseconds() / 1000.0;
        var tree = Norm(top);
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(session + "\0" + tree))).ToLowerInvariant();
        var path = Path.Combine(store.Directory, key + ".json");
        var lockDir = Path.Combine(store.Directory, key + ".lock");
        bool Seen()
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
                var o = doc.RootElement;
                var at = o.GetProperty("checked_at").GetDouble();
                return o.GetProperty("session_id").GetString() == session && o.GetProperty("tree_root").GetString() == tree
                       && now - at >= 0 && now - at < Expiry.TotalSeconds;
            }
            catch { return false; }
        }
        if (Seen()) return false;
        string? temporary = null;
        var locked = false;
        try
        {
            System.IO.Directory.CreateDirectory(store.Directory);
            // only first edits scan the store; abandoned lock / temp files expire with the records
            foreach (var entry in System.IO.Directory.EnumerateFileSystemEntries(store.Directory).ToList())
            {
                string? pruning = null;
                try
                {
                    if (now - Mtime(entry) < Expiry.TotalSeconds) continue;
                    var ext = Path.GetExtension(entry);
                    if (ext == ".lock") Unlock(entry);
                    else if (ext == ".json")
                    {
                        var candidate = Path.ChangeExtension(entry, ".lock");
                        if (!Lock(candidate)) continue;
                        pruning = candidate;
                        // a writer may have renewed the record since the first look
                        if (now - Mtime(entry) >= Expiry.TotalSeconds) File.Delete(entry);
                    }
                    else if (ext == ".tmp") File.Delete(entry);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                finally
                {
                    if (pruning is not null) Unlock(pruning);
                }
            }
            if (!Lock(lockDir)) return false;   // a competing hook owns the check
            locked = true;
            if (Seen()) return false;
            temporary = Path.Combine(store.Directory, $"{key}.{Guid.NewGuid():N}.tmp");
            File.WriteAllText(temporary, System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["version"] = 1, ["session_id"] = session, ["tree_root"] = tree, ["checked_at"] = now,
            }));
            File.Move(temporary, path, overwrite: true);
            temporary = null;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        finally
        {
            if (temporary is not null) try { File.Delete(temporary); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (locked) Unlock(lockDir);
        }
    }

    /// <summary>Takes a lock: a new FILE, created only if nothing has that name (atomic). The Python's lock is a folder of the
    /// same name; each refuses the other's, so the two hooks never both claim one check while both are wired.</summary>
    private static bool Lock(string path)
    {
        if (System.IO.Directory.Exists(path)) return false;
        try { using (new FileStream(path, FileMode.CreateNew, FileAccess.Write)) { } return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static void Unlock(string path)
    {
        try
        {
            if (System.IO.Directory.Exists(path)) System.IO.Directory.Delete(path);
            else File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static double Mtime(string entry) =>
        new DateTimeOffset(File.GetLastWriteTimeUtc(entry), TimeSpan.Zero).ToUnixTimeMilliseconds() / 1000.0;
}
