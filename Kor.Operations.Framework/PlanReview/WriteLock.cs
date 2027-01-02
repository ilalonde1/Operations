using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// THE LOCK (Ian, #171943): in a lead's own session, no call changes a file in one of the KOR repos (<see cref="Reviewer.SearchRepos"/>), and no helper that can write starts, until
/// Ian has typed ok to the session's list (<see cref="JobList"/>) and every source it names is read or skipped (<see cref="Sources"/>). Stopped before it runs: Edit, Write, MultiEdit, NotebookEdit; a shell command <see cref="ShellWrites"/> is
/// certain writes; git commit. Seen right after it ran: whatever any other shell command changed (<see cref="RepoLook"/>).
/// AFTER THAT one thing waits still: a file that is there, is changed for certain and was not read whole by this session (<see cref="Sources.MayChange"/>).
/// FREE: a brief (lanes/**/BRIEF-*.md, docs/codex); the lead's own notes (.md and .txt under lanes/); a HANDOVER or STATE file, there or anywhere, only when his last
/// typed message asks for a handover; what git ignores; everything outside the repos; a helper's own call (the payload's agent_id); a session in which he typed nothing.
/// LOCKED THOUGH THEY LIE OUTSIDE OR GIT IGNORES THEM: the settings files that can switch this lock off, and the kept lists with what was changed without an ok.
/// WHEN SOMETHING CANNOT BE READ a list without his ok, or with sources unread, stays shut, and one with both stays open (<see cref="WhenItCannotLook"/>).
/// DOES NOT COVER: a message to a helper already running; what a program does that Start-Process, a build or a test starts; whether the work follows the list.
/// SAME-CLASS MISS: a change in a repo that the call neither runs in nor names.
/// </summary>
public static class WriteLock
{
    /// <summary>What the lock reads from outside the call; tests and replays give their own.</summary>
    /// <param name="RepoOf">the checkout (a repo's or its worktree's root) of one of the KOR repos the path is in, null when it is in none.</param>
    /// <param name="Ignored">which of these paths of a checkout git ignores, asked once for all of them and only before a refusal; null = git could not say.</param>
    /// <param name="Job">his last typed message and where the session's list stands; null = he typed nothing in this session.</param>
    /// <param name="Staged">what is staged in a checkout, by its path there; null = git could not say.</param>
    /// <param name="Look">keeps how these checkouts stand before the call (<see cref="RepoLook.Take"/>).</param>
    /// <param name="NotRead">what the session has not read of a file it is about to change; null = nothing.</param>
    public sealed record Facts(Func<string, string?> RepoOf, Func<string, IReadOnlyList<string>, IReadOnlySet<string>?> Ignored, Func<JsonElement, JobList.Standing?> Job,
                               Func<string, IReadOnlyList<string>?> Staged, Action<JsonElement, string, IReadOnlyList<string>> Look,
                               Func<JsonElement, string, string?>? NotRead = null);

    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan Rx = TimeSpan.FromSeconds(1);
    internal static readonly string[] FileTools = { "Edit", "Write", "MultiEdit", "NotebookEdit" };
    private static readonly Regex HandoverFile = new(@"(^|[-_])(HANDOVER|STATE)([-_.]|$)", I, Rx);
    private static readonly Regex AsksHandover = new(@"\bhand(ing|s|ed)?[\s-]?(over|off)\b", I, Rx);
    private static readonly Regex Note = new(@"\Alanes/.*\.(?:md|txt)\z", I, Rx);
    private static readonly Regex PlanFile = new(@"\A(?:lanes/(?:.*/)?BRIEF-[^/]*\.md|docs/codex/.*)\z", I, Rx);
    private static readonly Regex SwitchesItOff = new(@"(?:\A|/)\.claude/settings(?:\.local)?\.json\z", I, Rx);

    private static string S(JsonElement o, string name) => ApprovalPrompt.S(o, name) ?? "";

    /// <summary>The refusal of a call, or null = it may run. Without his ok: a call that is certain to write is refused; any other shell call runs, and <see cref="RepoLook"/> compares the repos
    /// it can reach before and after it. What such a call did change closes everything but reading, until it is put back.</summary>
    public static string? Refuse(JsonElement payload, Facts facts)
    {
        if (S(payload, "agent_id").Length > 0) return null;
        var (writes, shell) = WritesOf(payload);
        var here = shell && S(payload, "cwd") is { Length: > 0 } cwd ? facts.RepoOf(cwd) : null;
        if (writes.Count == 0 && JobList.OkSeen(S(payload, "session_id"))) return null;   // nothing to write and nothing to look for
        var roots = writes.Select(w => facts.RepoOf(w.Path)).Append(here).OfType<string>().ToList();
        if (roots.Count == 0 || facts.Job(payload) is not { } job) return null;
        if (job.List == JobList.State.Ok)
        {
            RepoLook.Forget(S(payload, "session_id"));
            return Unread(payload, writes, facts, job);
        }
        if (writes.Count > 0 && RepoLook.Open(S(payload, "session_id")) is { Count: > 0 } open)
            return PutsBack(writes, open, facts) ? null : $"LIST: {RepoLook.Say(open)} was changed without Ian's ok. {RepoLook.HowToMend}";
        if (Certain(writes.Where(w => w.Sure), facts, job) is { } refusal) return refusal;
        if (!shell) return null;
        var perhaps = writes.Any(w => !w.Sure);
        if (perhaps && payload.GetProperty("tool_input").TryGetProperty("run_in_background", out var b) && b.ValueKind == JsonValueKind.True)
            return Refusal("runs in the background, where what it changes cannot be seen: run it in the foreground", job);
        try { facts.Look(payload, job.Said, roots); }
        catch (IOException e) when (perhaps) { return Refusal($"may change a file, and how the repo stands before it cannot be read ({e.Message})", job); }
        catch (IOException) { }   // a plain read: it is never stopped
        return null;
    }

    /// <summary>The refusal of a change to a file, named or not, that this session has not read whole.</summary>
    private static string? Unread(JsonElement payload, List<ShellWrites.Written> writes, Facts facts, JobList.Standing job)
    {
        foreach (var path in writes.Where(w => w is { Added: null, Sure: true }).Select(w => w.Path).Distinct(StringComparer.OrdinalIgnoreCase))
            if (facts.RepoOf(path) is { } root && !Free(Rel(root, path), job.Said) && facts.NotRead?.Invoke(payload, path) is { } left && facts.Ignored(root, [Rel(root, path)])?.Count is not > 0)
                return $"SOURCES: this call changes {Path.GetFileName(root)} ({Rel(root, path)}), and this session has not read that file whole: {left}. {HowToRead}";
        return null;
    }

    private const string HowToRead = "Open it with the Read tool (what the shell prints does not count), or put a line \"skip: <thing> - <reason>\" under Sources in the list file and run kor plan-review list <file> again; Ian sees the reason.";

    /// <summary>A call whose every write is one of the files that were changed without an ok.</summary>
    private static bool PutsBack(List<ShellWrites.Written> writes, List<RepoLook.Changed> open, Facts facts) =>
        writes.Count > 0 && writes.All(w => w is { Added: null, Sure: true } && facts.RepoOf(w.Path) is { } root && open.Any(c => c.Root.Equals(root, StringComparison.OrdinalIgnoreCase) && c.Rel.Equals(Rel(root, w.Path), StringComparison.OrdinalIgnoreCase)));

    private static string Rel(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    private static string? Certain(IEnumerable<ShellWrites.Written> writes, Facts facts, JobList.Standing job)
    {
        var closed = new List<(string Root, string Rel)>();
        string? commit = null;
        bool Open(string rel) => Free(rel, job.Said);
        foreach (var w in writes)
        {
            if (facts.RepoOf(w.Path) is not { } root) continue;
            if (w.Added is null)
            {
                if (!Open(Rel(root, w.Path))) closed.Add((root, Rel(root, w.Path)));
                continue;
            }
            var said = "git commit";
            if (facts.Staged(root) is { } staged && !w.Added.Contains("*"))
            {
                said = (w.Only ? [] : staged).Concat(w.Added.Select(a => Rel(root, a))).FirstOrDefault(x => !Open(x));
                if (said is null) continue;   // with nothing staged only the message changes
            }
            commit ??= Refusal($"changes {Path.GetFileName(root)} ({said})", job);
        }
        foreach (var of in closed.GroupBy(c => c.Root))
        {
            var ignored = facts.Ignored(of.Key, of.Select(c => c.Rel).Where(x => x != "." && !SwitchesItOff.IsMatch(x)).Distinct().ToList());
            if (of.FirstOrDefault(c => ignored?.Contains(c.Rel) != true) is { Rel: { } first })
                return Refusal($"changes {Path.GetFileName(of.Key)} ({first}{(ignored is null ? "; git could not say whether it ignores it" : "")})", job);
        }
        return commit;
    }

    /// <summary>The refusal of a helper whose brief has passed: it writes as it likes, so it waits for his ok too.</summary>
    public static string? RefuseHelper(JsonElement payload, Facts facts) =>
        S(payload, "agent_id").Length == 0 && facts.Job(payload) is { List: not JobList.State.Ok } job ? Refusal("starts a helper that can change files", job) : null;

    /// <summary>The refusal when the call could not be looked at at all: a list that is there and has no ok keeps it shut; as does one whose sources are not all read; null = no list, or one that is open.</summary>
    public static string? WhenItCannotLook(JsonElement payload)
    {
        if (S(payload, "agent_id").Length > 0) return null;
        JobList.State list;
        try { list = JobList.Of(S(payload, "session_id")) switch { null => JobList.State.NoList, { Ended: not null } => JobList.State.Ended, { Ok: null } => JobList.State.Waiting, { AllRead: false } => JobList.State.Unread, _ => JobList.State.Ok }; }
        catch (IOException) { list = JobList.State.Unreadable; }
        return list is JobList.State.NoList or JobList.State.Ok ? null : Refusal("could not be looked at, so it may change a file", new("", list, "how far they are could not be seen"));
    }

    private static (List<ShellWrites.Written> Writes, bool Shell) WritesOf(JsonElement payload)
    {
        var tool = S(payload, "tool_name");
        var input = payload.TryGetProperty("tool_input", out var ti) ? ti : default;
        var cwd = S(payload, "cwd") is { Length: > 0 } c ? c : null;
        if (FileTools.Contains(tool))
        {
            var named = S(input, "file_path") is { Length: > 0 } f ? f : S(input, "notebook_path");
            return (named.Length == 0 ? [] : [new(Path.GetFullPath(named, cwd ?? Environment.CurrentDirectory), null)], false);
        }
        if (tool is not ("Bash" or "PowerShell")) return ([], false);
        try { return (ShellWrites.Of(S(input, "command"), tool == "Bash" ? Shell.Bash : Shell.PowerShell, cwd), true); }
        catch (RegexMatchTimeoutException) { return ([new(cwd ?? Environment.CurrentDirectory, null)], true); }   // a command too long to read counts as one that writes where it runs
    }

    internal static bool Free(string rel, string lastTyped) =>
        PlanFile.IsMatch(rel) || (HandoverFile.IsMatch(rel[(rel.LastIndexOf('/') + 1)..]) ? AsksHandover.IsMatch(lastTyped) : Note.IsMatch(rel));

    private static readonly string HowToList = "Write the list to lanes/<date>/BRIEF-<NAME>.md: 3 to 8 lines, each one thing he will get or be able to do, at most 20 words, that can be ticked by looking or counting. " +
        $"Run kor plan-review list <file>, end your reply with those lines, word for word, ask him to type {HisOk.Words} alone on the first line (no other answer opens it), and stop until he does. Under them, a line \"Sources:\" and below it, one a line, every file, folder, PDF, record (#123) and board row (row 123) the job needs read, or none. If he said no list: show him three lines all the same; the rule is his.";

    private static string Refusal(string call, JobList.Standing job) => job.List switch
    {
        JobList.State.Unread => $"SOURCES: Ian's ok is there, and not every source is read: {job.Left}. This call {call}. {HowToRead}",
        JobList.State.Waiting => $"LIST: Ian has not typed ok to this session's list, and this call {call}. End your reply with the list, word for word, ask him to type {HisOk.Words} alone on the first line (no other answer opens it), and stop until he answers; if he corrected it, mend the file first and run kor plan-review list <file> again.",
        JobList.State.Ended => $"LIST: the last job's list is ticked, so its ok has ended, and this call {call}. A new job, or a mend he asked for since, needs its own list. {HowToList}",
        JobList.State.Unreadable => $"LIST: this session's list cannot be read, and this call {call}. Keep it again with kor plan-review list <file>; the same words he said ok to open it at once.",
        _ => $"LIST: Ian has not typed ok to a list of what he will get, and this call {call}. {HowToList}",
    };

    // ---- the facts as they are now ----------------------------------------------------------------------------------------------------

    /// <param name="sandbox">for tries on throwaway folders, off unless the settings line says <c>--sandbox DIR</c>: the repos are the checkouts under DIR and no other, and a headless session's messages count as typed.</param>
    public static Facts Live(string? sandbox = null) => new(
        sandbox is null ? p => OfTheLock(p) ?? Checkout(p) : p => BashGuard.GitRoot(Directory.Exists(p) ? p : Path.GetDirectoryName(p)) is { } r && r.StartsWith(Path.GetFullPath(sandbox), StringComparison.OrdinalIgnoreCase) ? r : null,
        Ignored,
        o => JobList.Read(S(o, "session_id"), S(o, "transcript_path"), sandbox is not null),
        root => Git.Exec(root, TimeSpan.FromSeconds(5), "-c", "core.quotepath=off", "diff", "--cached", "--name-only") is { Ok: true } r
            ? r.Stdout!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : null,
        (o, said, roots) => RepoLook.Take(S(o, "session_id"), S(o, "tool_use_id"), said, roots),
        (o, path) => JobList.NotRead(S(o, "session_id"), S(o, "transcript_path"), path));

    /// <summary>The folder of a file that holds the lock itself: his own Claude settings, the kept lists, and what was changed without an ok.</summary>
    private static string? OfTheLock(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return SwitchesItOff.IsMatch(path.Replace('\\', '/')) && Path.GetFullPath(path).StartsWith(Path.Combine(home, ".claude") + "\\", StringComparison.OrdinalIgnoreCase) ? home
            : Regex.IsMatch(Path.GetFileName(path), @"\A(?:list|look|changed|sources|read|print)-", I, Rx) && Path.GetDirectoryName(path) is { } dir && dir.Equals(Path.GetFullPath(ReviewStore.Directory_()), StringComparison.OrdinalIgnoreCase) ? dir : null;
    }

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

    internal static IReadOnlySet<string>? Ignored(string root, IReadOnlyList<string> rels)
    {
        if (rels.Count == 0) return new HashSet<string>();
        var r = Git.ExecInput(root, TimeSpan.FromSeconds(5), string.Join('\0', rels) + '\0', "check-ignore", "-z", "--stdin");
        if (r.ExitCode is not (0 or 1)) return null;   // 1 = none of them
        return (r.Stdout ?? "").Split('\0', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
