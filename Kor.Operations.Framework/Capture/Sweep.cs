using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Enroll;

namespace Kor.Operations.Framework.Capture;

/// <summary>The folders the sweep reads, and the one it moves things into. <paramref name="Homes"/> = the .claude folders (the first
/// must be readable). <paramref name="Never"/> = places in use by others, whole. <paramref name="OpenRows"/> = the text of every open board row; a throw keeps everything.
/// <para><see cref="Root"/> null = the real disk, where only the installed kor deletes; else a made-up tree, with every place under that one folder (<see cref="Sweep.NotAllowed"/>).</para></summary>
public sealed record SweepPlaces(string Scratch, string Codex, string Kor, string Swept, string Log, IReadOnlyList<string> Homes,
                                 string ReposRoot, IReadOnlyList<string> Repos, IReadOnlyList<string> Never, Func<string> OpenRows)
{
    /// <summary>Names the root of a made-up tree, for a try of a new kor.exe; unset = the real disk.</summary>
    public const string RootVariable = "KOR_SWEEP_ROOT";

    public string? Root { get; init; }

    public static bool IsMadeUp => Environment.GetEnvironmentVariable(RootVariable) is not null;

    public static SweepPlaces Here() => Environment.GetEnvironmentVariable(RootVariable) is { } root ? MadeUp(root) : Live();

    /// <summary>The same places under one folder; its open rows are the text of open-rows.txt there (no such file = nothing goes).</summary>
    public static SweepPlaces MadeUp(string root)
    {
        string At(params string[] parts) => Path.Combine(parts.Prepend(root).ToArray());
        return new SweepPlaces(At("Temp", "claude"), At("KOR", "codex"), At("inst", "kor"), At("KOR", "swept"), At("KOR", "sweep.log"),
            new[] { At("home", ".claude") }, At("repos"), HookList.Repos.Select(r => r.Module).ToList(),
            new[] { At("KOR", "drafter-work"), At("Temp", "kor-drawings"), At("repos", CopiesCheck.Main, "work"), At("kor-suite") },
            () => File.ReadAllText(At("open-rows.txt"))) { Root = root };
    }

    public static SweepPlaces Live()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new SweepPlaces(Path.Combine(local, "Temp", "claude"), Path.Combine(local, "KOR", "codex"), @"C:\KOR-Operations\kor",
            Path.Combine(local, "KOR", "swept"), Path.Combine(local, "KOR", "sweep.log"),
            new[] { Path.Combine(home, ".claude"), Path.Combine(home, ".claude-shaw") }, Launch.LaunchMenu.DefaultRoot,
            HookList.Repos.Select(r => r.Module).ToList(),
            // drafter-work: its lead clears it; kor-drawings: the Drafter's readers take saved pages from it; work and kor-suite: its jobs and proofs (31 Dec)
            new[] { Path.Combine(local, "KOR", "drafter-work"), Path.Combine(local, "Temp", "kor-drawings"), Path.Combine(Launch.LaunchMenu.DefaultRoot, CopiesCheck.Main, "work"), @"C:\kor-suite" },
            Sweep.ReadOpenRows);
    }
}

/// <summary>One leftover. <paramref name="Stays"/> null = it goes, else why not. <paramref name="Files"/> = the files of a group
/// (kor's .old- files of one install). <paramref name="Repo"/> = the repo a worktree belongs to.</summary>
public sealed record SweepItem(int Kind, string Path, long Bytes, DateTime Newest, string? Stays, IReadOnlyList<string>? Files = null, string? Repo = null)
{
    /// <summary>Judges the same thing again, from the disk as it is now: asked just before it is taken.</summary>
    internal Func<SweepItem>? Again { get; init; }
}

/// <summary>
/// What sessions, helpers and Codex leave on the disk (Ian, 31 Dec 2026), a part of <c>kor capture-end</c>. Four kinds (a fifth: what a sweep left behind), by age and
/// place, never by judging content: (1) scratch folders of sessions ended 2 days ago; (2) worktrees of the KOR repos, clean, on a
/// server, untouched for 1 day; (3) clones, builds, package caches and page pictures of answered runs under KOR\codex, 1 day old;
/// (4) bin and obj in the worktrees that stay, and kor's own .old- files past 2 days, never the newest set (the rollback).
/// <para>HOW EACH IS READ. Ended: no live process in .claude\sessions has the session, and its transcript and the folder were last
/// written 2 days ago. Whose scratch: the transcript's own scratchpadDirectory. Answered: a file named *answer* or *-last.* with
/// something in it, in the run's folder, or watch\RUN-last.md, or a PROGRESS.txt whose last line says done. On a server: no commit of HEAD, a branch, a tag or a stash outside the
/// remote branches as last fetched; a clone of a local repo is asked there. Named: the path stands in an open board row, in a
/// repo's docs\HANDOVER.md, or in a handover, brief, state or resume note written in the last 7 days. Unreadable = it stays.</para>
/// <para>Does NOT check: a commit only the reflog holds; whether the server still has a branch last fetched; what loose files in a
/// scratch folder say. Open files are found only by the move (it fails, and the thing stays), so a dry run does not show them.
/// SAME-CLASS MISS: a needed scratch folder that no current note names, once its session is 2 days gone.</para>
/// <para>A thing is first MOVED whole into <see cref="SweepPlaces.Swept"/> and deleted only there, so a sweep that is killed leaves
/// nothing half gone where it stood. What is still in there is listed as kind 5, with why, and tried again by every sweep. Links are removed, never followed.</para>
/// <para>From the real disk only the installed kor.exe takes anything; any other program lists (<see cref="NotAllowed"/>).</para>
/// </summary>
public sealed class Sweep
{
    /// <summary>ON since Ian saw the total and said yes (31 Dec, 9.1 GB). False = a session's end sweeps nothing and starts nothing.</summary>
    public static readonly bool Live = true;

    public static readonly TimeSpan ScratchAge = TimeSpan.FromDays(2), CopyAge = TimeSpan.FromDays(1), OldAge = TimeSpan.FromDays(2), NoteAge = TimeSpan.FromDays(7);
    public static readonly TimeSpan Deadline = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan GitTime = TimeSpan.FromSeconds(60);
    private const int OwnerRead = 2 * 1024 * 1024;   // the environment record stood at 0.23-0.75 MB in the transcripts looked at

    private static readonly EnumerationOptions AllThere = new() { IgnoreInaccessible = false, AttributesToSkip = 0 };
    private static readonly Regex OwnScratch = new(@"""scratchpadDirectory"":""[^""]*?claude\\\\s\\\\(\w+)\\\\", RegexOptions.CultureInvariant);
    private static readonly Regex OldFile = new(@"\.old-(\d{14})$", RegexOptions.CultureInvariant);
    private static readonly Regex Note = new("handover|brief|state|resume", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    // "done", "0 min to done"; never "40 minutes to done"
    private static readonly Regex Done = new(@"(?<!\bto )\bdone\b|(?<![\d.])0 min(utes)? to done\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly HashSet<string> Pictures = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg" };
    private static readonly HashSet<string> Writing = new(StringComparer.OrdinalIgnoreCase) { ".md", ".txt", ".log", ".py", ".sql", ".csv", ".sh" };
    private static readonly HashSet<string> Caches = new(StringComparer.OrdinalIgnoreCase) { "packages", ".nuget", "dotnet-home" };

    private readonly SweepPlaces _p;
    private readonly DateTime _now;
    private readonly TimeSpan _limit;
    private readonly Stopwatch _sw = Stopwatch.StartNew();
    private string _named = "";
    private List<(string Session, string? Cwd)> _live = new();
    private string? _unknown;   // a session file that does not say whose it is
    private readonly Dictionary<string, string> _left = new(StringComparer.OrdinalIgnoreCase);   // what lies in Swept -> why it is still there

    public Sweep(SweepPlaces places, DateTime? now = null, TimeSpan? deadline = null)
    {
        _p = places;
        _now = now ?? DateTime.Now;
        _limit = deadline ?? Deadline;
    }

    /// <summary>Its time ran out: what it lists or takes is then a part.</summary>
    public bool Late => _sw.Elapsed > _limit;

    // ---- the list ---------------------------------------------------------------------------------------------------

    /// <summary>Every leftover of the four kinds and what is left in Swept, each with its verdict. Changes nothing. Throws when the live sessions, the notes or
    /// the open rows cannot be read: then nothing can be said to be free.</summary>
    public List<SweepItem> List()
    {
        _live = LiveSessions();
        _named = NamedText();
        var items = new List<SweepItem>();
        foreach (var part in new Func<IEnumerable<SweepItem>>[] { Scratches, Worktrees, Runs, OldFiles, Left })
            foreach (var i in part())
            {
                if (Late) return items;
                items.Add(i.Stays is null && (i.Files ?? new[] { i.Path }).Select(p => Refusal(i, p)).FirstOrDefault(r => r is not null) is { } no ? i with { Stays = no } : i);
            }
        return items;
    }

    private IEnumerable<SweepItem> Scratches()
    {
        if (!Directory.Exists(_p.Scratch)) yield break;
        var transcripts = Transcripts();
        var s = Path.Combine(_p.Scratch, "s");
        var ids = Directory.Exists(s) ? Directory.GetDirectories(s) : Array.Empty<string>();
        var owners = ids.Length == 0 ? new() : Owners(transcripts, ids.Min(Directory.GetCreationTime));
        foreach (var d in ids) yield return Scratch(d, owners.GetValueOrDefault(Path.GetFileName(d)), transcripts);
        foreach (var project in Directory.GetDirectories(_p.Scratch).Where(d => !Path.GetFileName(d).Equals("s", StringComparison.OrdinalIgnoreCase)))
            foreach (var d in Directory.GetDirectories(project).Where(d => Guid.TryParse(Path.GetFileName(d), out _)))
                yield return Scratch(d, new() { Path.GetFileName(d) }, transcripts);
    }

    private SweepItem Scratch(string dir, List<string>? owners, Dictionary<string, List<FileInfo>> transcripts)
    {
        var look = Look(dir);
        var files = (owners ?? new()).SelectMany(o => transcripts.GetValueOrDefault(o) ?? new()).ToList();
        files.ForEach(f => f.Refresh());
        var stays = look.Problem
            ?? (owners is null || files.Count == 0 ? "no transcript says whose it is" : null)
            ?? (owners!.Any(o => _live.Any(l => Same(l.Session, o))) ? "its session is running" : null)
            ?? (files.Max(f => f.LastWriteTime) > _now - ScratchAge ? "its session was at work in the last 2 days" : null)
            ?? Hands(dir, look, ScratchAge)
            ?? (look.Rollback is { } r ? $"holds a bundle or a rollback ({r})" : null)
            ?? look.Gits.Select(g => Unsaved(g) is { } u ? $"{Path.GetRelativePath(dir, g)}: {u}" : null).FirstOrDefault(u => u is not null);
        return new SweepItem(1, dir, look.Bytes, look.Newest, stays) { Again = () => Scratch(dir, owners, transcripts) };
    }

    private IEnumerable<SweepItem> Worktrees()
    {
        foreach (var repo in _p.Repos.Select(r => Path.Combine(_p.ReposRoot, r)).Where(Directory.Exists))
        {
            var list = Run(repo, "worktree", "list", "--porcelain");
            if (!list.Ok) { yield return new SweepItem(2, repo, 0, _now, "its worktrees could not be read"); continue; }
            foreach (var c in CopiesCheck.ParseWorktrees(list.Stdout!).Skip(1))
            {
                var dir = Path.GetFullPath(c.Path);
                if (!Directory.Exists(dir) || Under(dir, _p.Swept)) continue;   // one in Swept is Left's to name
                var (tree, handsOff) = Tree(dir, repo);
                yield return tree;
                if (!handsOff && tree.Stays is not null)
                    foreach (var b in Inside(dir, d => IsBuild(d, inRepo: true)))
                        yield return Copy(4, b, () => null, repo, () => TreeHands(dir, Look(dir)));
            }
        }
    }

    private (SweepItem Item, bool HandsOff) Tree(string dir, string repo)
    {
        var look = Look(dir);
        var hands = TreeHands(dir, look);
        return (new SweepItem(2, dir, look.Bytes, look.Newest, hands ?? Unsaved(dir, worktree: true), Repo: repo) { Again = () => Tree(dir, repo).Item }, hands is not null);
    }

    /// <summary>Why neither the worktree nor a build in it may be touched.</summary>
    private string? TreeHands(string dir, Seen look) =>
        look.Problem ?? (InsideARepo(dir) ? "inside a repo's own folder" : null)
        ?? (Git.RepositoryFiles(dir) is not { } files ? "its .git could not be read" : File.Exists(Path.Combine(files.GitDir, "locked")) ? "locked in git" : null)
        ?? Hands(dir, look, CopyAge)
        ?? (look.Links > 0 ? "holds a link to another folder" : null);

    private IEnumerable<SweepItem> Runs()
    {
        if (!Directory.Exists(_p.Codex)) yield break;
        foreach (var run in Directory.GetDirectories(_p.Codex))
        {
            var look = Look(run);
            var stays = RunHands(run, look);
            if (stays is not null) { yield return new SweepItem(3, run, look.Bytes, look.Newest, stays); continue; }
            foreach (var c in Inside(run, d => IsGit(d) || IsSource(d) || IsBuild(d) || IsCache(d) || IsPictures(d)))
            {
                string? NotSaved() => IsGit(c) ? Unsaved(c) : IsSource(c) ? "a copy of source with no .git: nothing shows its files are saved" : null;
                var copy = Copy(3, c, NotSaved, null, () => RunHands(run, Look(run)));
                yield return copy;
                if (copy.Stays is not null && !File.Exists(Path.Combine(c, ".git")))   // a worktree's builds are the worktree part's to judge
                    foreach (var b in Inside(c, d => IsBuild(d, inRepo: IsGit(c)) || !IsGit(c) && IsCache(d)))
                        yield return Copy(3, b, () => null, null, () => RunHands(run, Look(run)));
            }
        }
    }

    /// <summary>Why nothing in the run may be touched: a note that names the run, or a file in it, keeps the whole run.</summary>
    private string? RunHands(string run, Seen look) =>
        look.Problem ?? (!Answered(run) ? "no answer found, so the run may not be done" : null) ?? Hands(run, look, CopyAge);

    /// <summary><paramref name="holder"/> judges the run or worktree it lies in: the list has just done that, so it is asked only before the take.</summary>
    private SweepItem Copy(int kind, string dir, Func<string?> notSaved, string? repo, Func<string?> holder)
    {
        var look = Look(dir);
        return new SweepItem(kind, dir, look.Bytes, look.Newest, look.Problem ?? Hands(dir, look, CopyAge) ?? notSaved(), Repo: repo)
        {
            Again = () => holder() is { } no ? new SweepItem(kind, dir, look.Bytes, look.Newest, "what holds it stays: " + no, Repo: repo) : Copy(kind, dir, notSaved, repo, holder),
        };
    }

    private IEnumerable<SweepItem> OldFiles()
    {
        if (!Directory.Exists(_p.Kor)) yield break;
        var sets = Directory.EnumerateFiles(_p.Kor, "*.old-*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Select(f => (File: new FileInfo(f), Stamp: OldFile.Match(f))).Where(x => x.Stamp.Success)
            .GroupBy(x => x.Stamp.Groups[1].Value).OrderByDescending(g => g.Key, StringComparer.Ordinal).ToList();
        for (var i = 0; i < sets.Count; i++)
        {
            var read = DateTime.TryParseExact(sets[i].Key, "yyyyMMddHHmmss", null, System.Globalization.DateTimeStyles.None, out var at);
            var stays = i == 0 ? "the newest set: the rollback" : !read ? "its time could not be read" : at > _now - OldAge ? "set aside in the last 2 days" : null;
            yield return new SweepItem(4, Path.Combine(_p.Kor, "*.old-" + sets[i].Key), sets[i].Sum(x => x.File.Length), read ? at : _now, stays,
                                       sets[i].Select(x => x.File.FullName).ToList());
        }
    }

    // ---- why a thing stays ------------------------------------------------------------------------------------------

    /// <summary>Hands off, whatever is in it: too young, a live session standing in it, or named in a current note or open row.</summary>
    private string? Hands(string dir, Seen look, TimeSpan age) =>
        _unknown is { } u ? u
        : look.Newest > _now - age ? $"written in the last {(age == CopyAge ? "day" : "2 days")}"
        : _live.Any(l => l.Cwd is { } c && Under(c, dir, orSame: true)) ? "a running session stands in it"
        : IsNamed(dir) ? "named in a current handover, brief or open row" : null;

    private bool IsNamed(string dir)
    {
        // a scratch or run folder is written many ways (~, %LOCALAPPDATA%, /c/): its part below Temp or KOR is enough
        var key = Slashes(dir);
        foreach (var root in new[] { _p.Scratch, _p.Codex })
            if (Under(dir, root)) key = Slashes(Path.GetRelativePath(Path.GetDirectoryName(root)!, dir));
        return Regex.IsMatch(_named, Regex.Escape(key) + @"(?![\w.-]*\w)", RegexOptions.CultureInvariant);
    }

    /// <summary>What in this repo is not committed or not on a server; null = everything is. A worktree is judged by its own HEAD and
    /// by its ignored files too (bin and obj aside). <paramref name="cut"/> = its removal was begun: a file that is gone, or a build no
    /// longer ignored because .gitignore is gone, is no work of anyone's.</summary>
    private string? Unsaved(string dir, bool worktree = false, bool cut = false)
    {
        if (!worktree && File.Exists(Path.Combine(dir, ".git"))) return "a git worktree, which goes only as one";
        var bare = !Path.Exists(Path.Combine(dir, ".git"));
        string[] tips = worktree ? new[] { "HEAD" } : new[] { "HEAD", "--branches", "--tags", "--glob=refs/stas[h]" };
        if (OffServer(dir, tips, 0) is { } off) return off;
        if (bare) return null;
        if (Lines(dir, worktree) is not { } lines) return "its status could not be read";
        if (cut) lines.RemoveAll(l => IsGone(l) || l.StartsWith("??", StringComparison.Ordinal) && InBuild(l));
        if (lines.FirstOrDefault(l => !l.StartsWith("!!", StringComparison.Ordinal)) is { } dirty) return $"not committed: {dirty.Trim()}";
        return lines.FirstOrDefault(l => !InBuild(l)) is { } ignored ? $"an ignored file that is not build output: {ignored[3..]}" : null;
    }

    /// <summary>git status, a line a file; null = it could not be read.</summary>
    private static List<string>? Lines(string dir, bool ignored = true) =>
        Run(dir, "--no-optional-locks", "status", "--porcelain", "--untracked-files=all", ignored ? "--ignored=matching" : "--ignored=no") is { Ok: true } status
            ? status.Stdout!.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList() : null;

    private static bool InBuild(string line) => line[3..].Trim('"').Split('/').Any(IsBuildName);
    private static bool IsGone(string line) => line[..2] is " D" or "D ";

    private string? OffServer(string dir, string[] tips, int depth)
    {
        const string unread = "whether its commits are on a server could not be read";
        var urls = Run(dir, "config", "--get-regexp", @"^remote\..*\.url$");
        if (urls is not { Expired: false, ExitCode: 0 or 1, Stdout: not null }) return unread;
        var remotes = urls.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim().Split(' ', 2)).Where(a => a.Length == 2)
            .Select(a => (Name: a[0]["remote.".Length..^".url".Length], Url: a[1])).ToList();
        var servers = remotes.Where(r => IsServer(r.Url)).Select(r => "--remotes=" + r.Name).ToArray();
        var out_ = Run(dir, new[] { "rev-list", "--max-count=1" }.Concat(tips).Append("--not").Concat(servers).ToArray());
        if (!out_.Ok) return unread;
        if (out_.Stdout!.Trim().Length == 0) return null;
        // a clone of a repo on this disk: its commits may be on that repo's server
        var from = remotes.Select(r => r.Url.Replace("file:///", "")).FirstOrDefault(u => Path.IsPathFullyQualified(u) && !IsServer(u) && Directory.Exists(u));
        if (depth == 0 && from is not null && Run(dir, new[] { "rev-parse" }.Concat(tips).ToArray()) is { Ok: true } t
            && OffServer(from, t.Stdout!.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Distinct().ToArray(), 1) is null) return null;
        return $"a commit that is on no server ({out_.Stdout.Trim()[..8]})";
    }

    private static bool IsServer(string url) =>
        url.StartsWith("//", StringComparison.Ordinal) || url.StartsWith(@"\\", StringComparison.Ordinal) || Regex.IsMatch(url, @"^(ssh|https?)://|^[\w.-]+@[\w.-]+:");

    private static Git.Result Run(string dir, params string[] args) => Git.Exec(dir, GitTime, CopiesCheck.SafeDirectory.Concat(args).ToArray());

    // ---- what a folder is -------------------------------------------------------------------------------------------

    private static bool IsGit(string d) => Path.Exists(Path.Combine(d, ".git")) || IsBareGit(d);
    private static bool IsBareGit(string d) => File.Exists(Path.Combine(d, "HEAD")) && Directory.Exists(Path.Combine(d, "objects")) && Directory.Exists(Path.Combine(d, "refs"));
    private static bool IsBuildName(string name) => name.Equals("bin", StringComparison.OrdinalIgnoreCase) || name.Equals("obj", StringComparison.OrdinalIgnoreCase);

    private static bool IsSource(string d) =>
        new[] { "*.sln", "*.csproj", "Directory.Build.props", ".gitignore", "global.json" }.Any(p => Directory.EnumerateFiles(d, p).Any());

    /// <summary>bin or obj beside its project file, with nothing git tracks in it; elsewhere also a folder of a built program. Never
    /// one with writing at its top.</summary>
    private static bool IsBuild(string d, bool inRepo = false)
    {
        if (Directory.EnumerateFiles(d).Any(f => Writing.Contains(Path.GetExtension(f)))) return false;
        var project = IsBuildName(Path.GetFileName(d)) && Directory.EnumerateFiles(Path.GetDirectoryName(d)!, "*.*proj").Any();
        if (inRepo) return project && Run(Path.GetDirectoryName(d)!, "ls-files", "--", Path.GetFileName(d)) is { Ok: true, Stdout.Length: 0 };
        return project || Directory.EnumerateFiles(d, "*.deps.json").Any() || IsBuildName(Path.GetFileName(d)) && Directory.EnumerateFiles(d, "*.dll").Any();
    }

    private static bool IsCache(string d) =>
        Caches.Contains(Path.GetFileName(d)) && Directory.EnumerateFiles(d, "*.nupkg", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }).Any();

    private static bool IsPictures(string d)
    {
        var files = Directory.EnumerateFileSystemEntries(d, "*", AllThere).ToList();
        return files.Count > 0 && files.All(f => File.Exists(f) && Pictures.Contains(Path.GetExtension(f)));
    }

    /// <summary>The topmost folders under <paramref name="dir"/> that are <paramref name="what"/>; links are not entered.</summary>
    private static IEnumerable<string> Inside(string dir, Func<string, bool> what)
    {
        foreach (var d in new DirectoryInfo(dir).EnumerateDirectories("*", AllThere))
        {
            if (IsLink(d) || d.Name == ".git") continue;
            if (what(d.FullName)) yield return d.FullName;
            else foreach (var x in Inside(d.FullName, what)) yield return x;
        }
    }

    private bool Answered(string run)
    {
        var watched = Path.Combine(_p.Codex, "watch", Path.GetFileName(run) + "-last.md");
        return new DirectoryInfo(run).EnumerateFiles().Where(f => f.Name.Contains("answer", StringComparison.OrdinalIgnoreCase) || f.Name.Contains("-last.", StringComparison.OrdinalIgnoreCase))
            .Append(new FileInfo(watched)).Any(f => f.Exists && f.Length > 0)
            || new FileInfo(Path.Combine(run, "PROGRESS.txt")) is { Exists: true } p && File.ReadLines(p.FullName).LastOrDefault(l => l.Trim().Length > 0) is { } last && Done.IsMatch(last);
    }

    /// <summary>What a walk of a folder saw: its size, its latest write or arrival, its links, the repos in it, a bundle or kor-old.</summary>
    private sealed record Seen(long Bytes, DateTime Newest, int Links, List<string> Gits, string? Rollback, string? Problem);

    private static Seen Look(string dir)
    {
        long bytes = 0; var newest = DateTime.MinValue; var links = 0; var gits = new List<string>(); string? rollback = null;
        var top = new DirectoryInfo(dir);
        try
        {
            if (IsLink(top)) return new Seen(0, top.LastWriteTime, 1, gits, null, "is a link to another folder");
            var todo = new Stack<DirectoryInfo>(new[] { top });
            while (todo.TryPop(out var d))
            {
                if (d.CreationTime > newest) newest = d.CreationTime;   // not its write time: a scan on 29 and 30 Dec moved those with no file written
                if (IsGit(d.FullName)) gits.Add(d.FullName);
                foreach (var e in d.EnumerateFileSystemInfos("*", AllThere))
                {
                    if (IsLink(e)) { links++; continue; }
                    if (e is DirectoryInfo sub)
                    {
                        if (sub.Name.Equals("kor-old", StringComparison.OrdinalIgnoreCase)) rollback ??= sub.Name;
                        todo.Push(sub);
                        continue;
                    }
                    bytes += ((FileInfo)e).Length;
                    if (e.Extension.Equals(".bundle", StringComparison.OrdinalIgnoreCase)) rollback ??= e.Name;
                    Later(e);
                }
            }
            return new Seen(bytes, newest, links, gits, rollback, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new Seen(bytes, newest, links, gits, rollback, $"could not be read whole ({e.GetType().Name})"); }

        // a copy keeps its file's old write time, so when it arrived counts too
        void Later(FileSystemInfo f)
        {
            if (f.LastWriteTime > newest) newest = f.LastWriteTime;
            if (f.CreationTime > newest) newest = f.CreationTime;
        }
    }

    private static bool IsLink(FileSystemInfo f) => (f.Attributes & FileAttributes.ReparsePoint) != 0;

    // ---- sessions, notes, rows --------------------------------------------------------------------------------------

    private static readonly Regex HalfSession = new(@"""sessionId"":\s*(""[^""\\]+"")", RegexOptions.CultureInvariant);
    private static readonly Regex HalfCwd = new(@"""cwd"":\s*(""(?:[^""\\]|\\.)*"")", RegexOptions.CultureInvariant);

    /// <summary>The running sessions. A file that is half written after three looks counts as one: by the session and folder it does
    /// give; when it does not give both, <see cref="_unknown"/> keeps everything a session could be using, and the rest goes on.</summary>
    private List<(string, string?)> LiveSessions()
    {
        _unknown = null;
        var live = new List<(string, string?)>();
        foreach (var home in _p.Homes)
        {
            var dir = Path.Combine(home, "sessions");
            if (home != _p.Homes[0] && !Directory.Exists(dir)) continue;
            foreach (var f in Directory.GetFiles(dir, "*.json"))
            {
                for (var look = 1; ; look++)
                {
                    var text = "";
                    try
                    {
                        using (var s = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))) text = s.ReadToEnd();
                        using var doc = JsonDocument.Parse(text);
                        var r = doc.RootElement;
                        var session = r.GetProperty("sessionId").GetString() ?? throw new FormatException("no session");
                        try { using var _ = Process.GetProcessById(r.GetProperty("pid").GetInt32()); }
                        catch (ArgumentException) { break; }   // that process has ended
                        live.Add((session, r.TryGetProperty("cwd", out var c) ? c.GetString() : null));
                        break;
                    }
                    catch (FileNotFoundException) { break; }   // it ended since the folder was read
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
                    {
                        if (look < 3) { Thread.Sleep(100); continue; }
                        var (id, cwd) = (HalfSession.Match(text), HalfCwd.Match(text));
                        if (id.Success && cwd.Success) live.Add((JsonSerializer.Deserialize<string>(id.Groups[1].Value)!, JsonSerializer.Deserialize<string>(cwd.Groups[1].Value)));
                        else _unknown = $"a running session's file does not say what it uses ({Path.GetFileName(f)})";
                        break;
                    }
                }
            }
        }
        return live;
    }

    private Dictionary<string, List<FileInfo>> Transcripts() =>
        _p.Homes.Select(h => new DirectoryInfo(Path.Combine(h, "projects"))).Where(d => d.Exists)
            .SelectMany(d => d.EnumerateDirectories()).SelectMany(d => d.EnumerateFiles("*.jsonl"))
            .GroupBy(f => Path.GetFileNameWithoutExtension(f.Name), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

    /// <summary>scratch id -> the sessions whose transcript gives it as their own scratchpadDirectory.</summary>
    private static Dictionary<string, List<string>> Owners(Dictionary<string, List<FileInfo>> transcripts, DateTime since)
    {
        var found = new System.Collections.Concurrent.ConcurrentBag<(string Id, string Session)>();
        Parallel.ForEach(transcripts.SelectMany(t => t.Value.Select(f => (t.Key, File: f))).Where(t => t.File.LastWriteTime >= since), t =>
        {
            using var s = new FileStream(t.File.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[(int)Math.Min(OwnerRead, s.Length)];
            var n = s.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            foreach (Match m in OwnScratch.Matches(Encoding.UTF8.GetString(buffer, 0, n))) found.Add((m.Groups[1].Value, t.Key));
        });
        return found.Distinct().GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.Select(f => f.Session).ToList());
    }

    private string NamedText()
    {
        var text = new StringBuilder(_p.OpenRows()).Append('\n');
        foreach (var repo in _p.Repos)
            foreach (var part in new[] { "docs", "lanes" }.Select(x => Path.Combine(_p.ReposRoot, repo, x)).Where(Directory.Exists))
                foreach (var f in new DirectoryInfo(part).EnumerateFiles("*", SearchOption.AllDirectories))
                    if (f.Extension.ToLowerInvariant() is ".md" or ".txt" && Note.IsMatch(f.Name)
                        && (f.LastWriteTime > _now - NoteAge || Slashes(f.FullName).EndsWith("/docs/handover.md", StringComparison.Ordinal)))
                        text.Append(File.ReadAllText(f.FullName)).Append('\n');
        return Slashes(text.ToString());
    }

    internal static string ReadOpenRows() => BrainDb.Read(KorStandardsConnection.Login.Board, db =>
    {
        using var c = db.Command("SELECT CONCAT_WS(NCHAR(10), What, DoneWhen, BlockedOn, Budget) FROM oversight.vw_Board");
        using var r = c.ExecuteReader();
        var all = new StringBuilder();
        while (r.Read()) all.AppendLine(r.GetString(0));
        return all.Length > 0 ? all.ToString() : throw new InvalidOperationException("the board gave no open row, so what it names is not known");
    });

    // ---- taking away ------------------------------------------------------------------------------------------------

    /// <summary>Why this program may not delete there; null = it may. The real disk: only the installed kor.exe, so neither a test host nor
    /// a new build. A made-up tree: every place is given, stands (Swept and the log are the sweep's own to make) and lies under the one
    /// root, links resolved, and the root holds no real place.</summary>
    public static string? NotAllowed(SweepPlaces p, string? program)
    {
        if (p.Root is null)
            return program is not null && Same(Path.GetFullPath(program), Path.GetFullPath(HookList.Program)) ? null
                : $"only {HookList.Program} removes from the real disk, and this is {program ?? "an unknown program"}";
        if (!Path.IsPathFullyQualified(p.Root) || !Directory.Exists(p.Root)) return $"the made-up tree's root is not there: {p.Root}";
        var real = SweepPlaces.Live();
        if (Places(real).Concat(real.Never).Concat(real.Repos.Select(r => Path.Combine(real.ReposRoot, r))).FirstOrDefault(r => Under(r, p.Root, orSame: true) || Under(r, RealPath(Path.GetFullPath(p.Root)), orSame: true)) is { } held)
            return $"the made-up tree's root holds a real place: {held}";
        if (p.Homes.Count == 0) return "a place of the made-up tree is missing: the session homes";
        foreach (var place in Places(p).Concat(p.Repos.Select(r => Path.Combine(p.ReposRoot, r))))
            if (!Path.IsPathFullyQualified(place) || !Under(place, p.Root) || !Under(RealPath(Path.GetFullPath(place)), RealPath(Path.GetFullPath(p.Root)))) return $"a place lies outside the made-up tree: '{place}'";
        return p.Homes.Concat(new[] { p.Scratch, p.Codex, p.Kor, p.ReposRoot }).FirstOrDefault(d => !Directory.Exists(d)) is { } gone ? $"a place of the made-up tree is missing: {gone}" : null;

        static IEnumerable<string> Places(SweepPlaces p) => new[] { p.Scratch, p.Codex, p.Kor, p.Swept, p.Log, p.ReposRoot }.Concat(p.Homes);
    }

    /// <summary>Lists, and with <paramref name="remove"/> takes away what goes, one line each in the log. Without it, or where this
    /// program may not delete (<see cref="NotAllowed"/>), nothing is changed.</summary>
    public List<SweepItem> Go(bool remove)
    {
        if (!remove || NotAllowed(_p, Environment.ProcessPath) is not null) return List();
        using var one = new Mutex(false, MutexName(_p.Swept));
        try { if (!one.WaitOne(0)) return new(); } catch (AbandonedMutexException) { /* the last sweep was killed; this one holds it now */ }
        try
        {
            Empty();   // what a killed sweep had moved
            var items = List();
            foreach (var i in items.Where(i => i.Kind != 5))   // what is left in Swept is Empty's
            {
                if (i.Stays is not null) { Say($"stays  {Size(i.Bytes)}  {i.Path}: {i.Stays}"); continue; }
                if (Late) { Say("stopped at its time limit; the rest goes at a later session's end"); break; }
                try { Take(i); Say($"gone   {Size(i.Bytes)}  {i.Path}"); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Say($"stays  {Size(i.Bytes)}  {i.Path}: {e.Message.ReplaceLineEndings(" ")}"); }
            }
            Empty();
            return items.Where(i => i.Kind != 5).Concat(Left()).ToList();
        }
        finally { one.ReleaseMutex(); }
    }

    internal static string MutexName(string swept) => @"Local\kor-sweep-" + Slashes(swept).Replace('/', '-').Replace(':', '-');

    private void Take(SweepItem i)
    {
        foreach (var path in i.Files ?? new[] { i.Path })
            if (Refusal(i, path) is { } no) throw new InvalidOperationException(no);
        if (i.Again is not null)
        {
            _live = LiveSessions();
            _named = NamedText();
            var now = i.Again();
            if (now.Stays is not null) throw new InvalidOperationException(now.Stays);
            if (now.Newest > i.Newest || now.Bytes != i.Bytes) throw new InvalidOperationException("changed since it was listed");
        }
        Directory.CreateDirectory(_p.Swept);
        var to = Path.Combine(_p.Swept, Guid.NewGuid().ToString("N"));
        if (i.Kind == 2)
        {
            // git's own move and remove, without --force: it refuses a dirty or locked one, and keeps its list right
            Must(Run(i.Repo!, "worktree", "move", i.Path, to), "move");
            var removed = Run(i.Repo!, "worktree", "remove", to);
            if (removed.Ok) return;
            // back only when git refused and deleted nothing; cut off or stopped part way, it stays in Swept and Empty finishes it
            if (removed is not { Expired: false, ExitCode: not null } || Look(to) is not { Problem: null } left || left.Bytes < i.Bytes || Lines(to) is not { } lines || lines.Any(IsGone))
                throw new InvalidOperationException($"git worktree remove did not finish; what is left is in {to} and is finished from there");
            Must(Run(i.Repo!, "worktree", "move", to, i.Path), "remove, nor the move back from " + to);
            Must(removed, "remove (it is back in its place)");
            return;
        }
        if (i.Files is null) { Directory.Move(i.Path, to); return; }   // fails while a file in it is open
        Directory.CreateDirectory(to);
        foreach (var f in i.Files) File.Move(f, Path.Combine(to, Guid.NewGuid().ToString("N")));

        static void Must(Git.Result r, string verb)
        {
            if (!r.Ok) throw new InvalidOperationException($"git worktree {verb} did not finish: {r.Stderr?.Trim()}");
        }
    }

    /// <summary>The last look at a path before it is touched, whatever the list said: null = it lies where its kind may lie.</summary>
    internal string? Refusal(SweepItem i, string path)
    {
        var full = Path.GetFullPath(path);
        if (_p.Root is { } root && !Under(full, root)) return "refused: outside the made-up tree";
        if (!Same(RealPath(full), full)) return $"refused: reached through a link, it lies in {RealPath(full)}";
        var never = _p.Homes.Concat(_p.Never);
        if (InsideARepo(full) || never.Any(n => Under(full, n, orSame: true) || Under(n, full))
            || _p.Repos.Any(r => Under(Path.Combine(_p.ReposRoot, r), full))) return "refused: a place the sweep never touches";
        var place = i.Kind switch
        {
            1 => Under(full, _p.Scratch),
            2 => i.Repo is not null && Listed(i.Repo).Any(w => Under(full, w, orSame: true) && Under(w, full, orSame: true)),
            3 => Under(full, _p.Codex),
            4 when i.Files is not null => Under(full, _p.Kor) && OldFile.IsMatch(full),
            4 => i.Repo is not null && IsBuildName(Path.GetFileName(full)) && Listed(i.Repo).Any(w => Under(full, w)),
            5 => Under(full, _p.Swept),
            _ => false,
        };
        return place ? null : "refused: outside the places of its kind";
    }

    /// <summary>The path with every link on the way to it resolved.</summary>
    private static string RealPath(string full)
    {
        var at = Path.GetPathRoot(full)!;
        foreach (var part in full[at.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            var d = new DirectoryInfo(Path.Combine(at, part));
            at = d.Exists && IsLink(d) && d.ResolveLinkTarget(true) is { } target ? RealPath(target.FullName) : d.FullName;
        }
        return at;
    }

    private static IEnumerable<string> Listed(string repo) =>
        Run(repo, "worktree", "list", "--porcelain") is { Ok: true } r ? CopiesCheck.ParseWorktrees(r.Stdout!).Skip(1).Select(c => Path.GetFullPath(c.Path)) : Array.Empty<string>();

    /// <summary>Deletes what lies in Swept; what will not go is kept in <see cref="_left"/> and in the log, and tried by every sweep.</summary>
    private void Empty()
    {
        foreach (var e in InSwept())
        {
            string? why;
            try
            {
                why = Held(e, repair: true);
                if (why is null && e is DirectoryInfo d) Delete(d);
                else if (why is null) { e.Attributes = FileAttributes.Normal; e.Delete(); }
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { why = x.Message.ReplaceLineEndings(" "); }
            Note(e.FullName, why);
        }
        if (!Directory.Exists(_p.Swept)) return;
        // git's own record of a worktree whose folder is gone from here
        foreach (var repo in _p.Repos.Select(r => Path.Combine(_p.ReposRoot, r)).Where(Directory.Exists))
            foreach (var gone in Listed(repo).Where(w => Under(w, _p.Swept) && !Directory.Exists(w)).ToList())
                Note(gone, Run(repo, "worktree", "remove", gone) is { Ok: false } r ? $"its folder is gone, but git still lists it: {r.Stderr?.Trim()}" : null);

        void Note(string path, string? why)
        {
            if (why is null) { _left.Remove(path); return; }
            if (_left.TryAdd(path, why)) Say($"left   {path}: {why}; tried again at the next sweep");
        }
    }

    private List<FileSystemInfo> InSwept() =>
        new DirectoryInfo(_p.Swept) is { Exists: true } swept && !IsLink(swept) ? swept.EnumerateFileSystemInfos("*", AllThere).ToList() : new();

    /// <summary>Why a thing in Swept may not be deleted. It was judged before it was moved here, so only a worktree is asked again: work
    /// written into it since keeps it. One git no longer knows was let go by git's own look at it, and is not looked at again.</summary>
    private string? Held(FileSystemInfo e, bool repair = false)
    {
        var file = Path.Combine(e.FullName, ".git");
        if (IsLink(e) || !File.Exists(file)) return null;
        var text = File.ReadAllText(file).Trim();
        if (text.StartsWith("gitdir: ", StringComparison.Ordinal) && !Directory.Exists(Path.GetFullPath(text[8..], e.FullName))) return null;
        if (Unsaved(e.FullName, worktree: true, cut: true) is { } unsaved) return unsaved;
        if (repair) Run(e.FullName, "worktree", "repair", e.FullName);   // its move was cut off: git still has the old path, and would keep that record
        return null;
    }

    /// <summary>Kind 5: what lies in Swept now, from this sweep or an earlier one.</summary>
    private IEnumerable<SweepItem> Left()
    {
        foreach (var e in InSwept())
        {
            var look = e is DirectoryInfo ? Look(e.FullName) : new Seen(((FileInfo)e).Length, e.LastWriteTime, 0, new(), null, null);
            string? why;
            try { why = _left.GetValueOrDefault(e.FullName) ?? Held(e); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { why = x.Message.ReplaceLineEndings(" "); }
            yield return new SweepItem(5, e.FullName, look.Bytes, look.Newest, why);
        }
        foreach (var (path, why) in _left.Where(l => !Path.Exists(l.Key)).ToList()) yield return new SweepItem(5, path, 0, _now, why);
    }

    /// <summary>Deletes a folder: a link in it is removed as a link, what it points at is never entered.</summary>
    private static void Delete(DirectoryInfo dir)
    {
        if (!IsLink(dir))
            foreach (var e in dir.EnumerateFileSystemInfos("*", AllThere).ToList())
            {
                if (e is DirectoryInfo sub) { Delete(sub); continue; }
                if (!IsLink(e)) e.Attributes = FileAttributes.Normal;   // git's objects are read-only
                e.Delete();
            }
        dir.Delete(false);
    }

    // ---- words ------------------------------------------------------------------------------------------------------

    public static readonly string[] Kinds = { "", "scratch folders of ended sessions", "git worktrees", "working copies of answered runs", "build output and kor's .old- files", "left in KOR\\swept by a sweep, tried again by every one" };

    /// <summary>The list by kind: totals, then what goes and what stays, largest first, each with its last write.</summary>
    public static string Report(IReadOnlyList<SweepItem> items)
    {
        var s = new StringBuilder("What sessions, helpers and Codex left. The Drafter's own part (its jobs, work, kor-suite, kor-drawings) is NOT in it: no list came from the Drafter. Worktrees of every KOR repo are, KOR.Drafter's too.\n");
        for (var k = 1; k < Kinds.Length; k++)
        {
            var goes = items.Where(i => i.Kind == k && i.Stays is null).ToList();
            var stays = items.Where(i => i.Kind == k && i.Stays is not null).ToList();
            s.AppendLine($"{k}. {Kinds[k]}: {goes.Count} go, {Size(goes.Sum(i => i.Bytes))}; {stays.Count} stay, {Size(stays.Sum(i => i.Bytes))}");
            foreach (var i in goes.OrderByDescending(i => i.Bytes)) s.AppendLine($"   goes   {Size(i.Bytes)}  {i.Newest:yyyy-MM-dd HH:mm}  {i.Path}");
            foreach (var i in stays.OrderByDescending(i => i.Bytes)) s.AppendLine($"   stays  {Size(i.Bytes)}  {i.Newest:yyyy-MM-dd HH:mm}  {i.Path}: {i.Stays}");
        }
        s.AppendLine($"Together {Size(items.Where(i => i.Stays is null).Sum(i => i.Bytes))} go.");
        return s.ToString();
    }

    private static string Size(long bytes) => FormattableString.Invariant($"{bytes / 1048576.0,9:N1} MB");

    private void Say(string line)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_p.Log)!);
        File.AppendAllText(_p.Log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
    }

    private bool InsideARepo(string path) => _p.Repos.Any(r => Under(path, Path.Combine(_p.ReposRoot, r), orSame: true));

    private static string Slashes(string s) => Regex.Replace(s, @"[/\\]+", "/").ToLowerInvariant();
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool Under(string path, string root, bool orSame = false)
    {
        var p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var r = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        return orSame && Same(p, r) || p.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
