using System.Diagnostics;
using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// The sweep of what sessions leave (Ian, 31 Dec 2026), on throwaway folders with real git; never on the live ones.
/// Covers: each kind taken and kept; every reason to stay; links not followed; a killed sweep finished; the switch off.
/// Does NOT cover: the detached start from a real SessionEnd; the live board read. SAME-CLASS MISS: a file open in a program that
/// lets its folder be renamed.
/// </summary>
public sealed class SweepTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kor-sweep-tests", Guid.NewGuid().ToString("N"));
    private readonly SweepPlaces _p;
    private string _rows = "an open row that names nothing";
    private static readonly DateTime Old = DateTime.Now.AddDays(-5);

    public SweepTests()
    {
        string D(params string[] parts) => Directory.CreateDirectory(Path.Combine(parts.Prepend(_root).ToArray())).FullName;
        _p = new SweepPlaces(D("Temp", "claude"), D("KOR", "codex"), D("inst", "kor"), Path.Combine(_root, "KOR", "swept"), Path.Combine(_root, "KOR", "sweep.log"),
            new[] { D("home", ".claude") }, D("repos"), new[] { "Operations", "KOR.Drafter" },
            new[] { D("KOR", "drafter-work"), D("Temp", "kor-drawings"), D("repos", "KOR.Drafter", "work"), D("kor-suite") }, () => _rows);
        D("home", ".claude", "sessions");
        D("home", ".claude", "projects", "P");
    }

    public void Dispose()
    {
        if (!Directory.Exists(_root)) return;
        // links first, as links: Directory.Delete(recursive) stops at a junction ("The parameter is incorrect")
        foreach (var d in Directory.EnumerateDirectories(_root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).Where(d => (File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0).ToList()) if (Directory.Exists(d)) Directory.Delete(d);
        foreach (var f in Directory.EnumerateFiles(_root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(_root, true);
    }

    // ---- the pieces -------------------------------------------------------------------------------------------------

    private static string Write(string path, string text = "x")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static void Age(string dir, DateTime? to = null)
    {
        var at = to ?? Old;
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            var was = File.GetAttributes(f);
            File.SetAttributes(f, FileAttributes.Normal);
            File.SetCreationTime(f, at); File.SetLastWriteTime(f, at);
            File.SetAttributes(f, was);
        }
        foreach (var d in Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length).Append(dir)) { Directory.SetCreationTime(d, at); Directory.SetLastWriteTime(d, at); }
    }

    private string Scratch(string id, string session, DateTime? transcript = null)
    {
        var d = Path.Combine(_p.Scratch, "s", id);
        Write(Path.Combine(d, "scratchpad", "a.txt"));
        var t = Write(Path.Combine(_p.Homes[0], "projects", "P", session + ".jsonl"),
            "{\"attachment\":{\"type\":\"environment\",\"snapshot\":{\"scratchpadDirectory\":" + JsonSerializer.Serialize($@"C:\x\Temp\claude\s\{id}\scratchpad") + "}}}\n");
        Age(d);
        File.SetLastWriteTime(t, transcript ?? Old);
        return d;
    }

    private static string Git(string dir, params string[] args)
    {
        var r = Capture.Git.Exec(dir, TimeSpan.FromSeconds(30), new[] { "-c", "user.name=t", "-c", "user.email=t@t", "-c", "safe.directory=*", "-c", "core.autocrlf=false" }.Concat(args).ToArray());
        Assert.True(r.Ok, $"git {string.Join(' ', args)}: {r.Stderr}");
        return r.Stdout!.Trim();
    }

    /// <summary>A repo whose one commit is on its server (a remote branch under a server's address).</summary>
    private string Repo()
    {
        var repo = Path.Combine(_p.ReposRoot, "Operations");
        if (Directory.Exists(repo)) return repo;
        Directory.CreateDirectory(repo);
        Git(repo, "init", "-q", "-b", "develop");
        Write(Path.Combine(repo, "App", "App.csproj"));
        Write(Path.Combine(repo, ".gitignore"), "bin/\nobj/\n*.keep\n");
        Git(repo, "add", "."); Git(repo, "commit", "-qm", "one");
        Git(repo, "remote", "add", "origin", "ssh://server/Operations.git");
        Git(repo, "update-ref", "refs/remotes/origin/develop", "HEAD");
        return repo;
    }

    private string Tree(string name, Action<string>? with = null)
    {
        var d = Path.Combine(_root, "trees", name);
        Git(Repo(), "worktree", "add", "-q", "--detach", d);
        Write(Path.Combine(d, "App", "bin", "a.dll"));
        with?.Invoke(d);
        Age(d);
        return d;
    }

    private string Run(string name, string? answer = "yes")
    {
        var d = Path.Combine(_p.Codex, name);
        Directory.CreateDirectory(d);
        if (answer is not null) Write(Path.Combine(d, "ANSWER.txt"), answer);
        return d;
    }

    private List<SweepItem> List() => new Sweep(_p).List();
    private SweepItem One(string path) => Assert.Single(List(), i => i.Path == path);
    private void Goes(string path) => Assert.Null(One(path).Stays);
    private void Stays(string path, string why) => Assert.Contains(why, One(path).Stays ?? "IT GOES");

    private static void Junction(string link, string target)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", "mklink", "/J", link, target }, RedirectStandardOutput = true, CreateNoWindow = true })!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    // ---- 1 scratch --------------------------------------------------------------------------------------------------

    [Fact]
    public void AnEndedSessionsScratchGoes()
    {
        var d = Scratch("111", "s-old");
        var hash = Path.Combine(_p.Scratch, "0123456789abcdef", "810c3262-052e-41bf-a809-e71a0835e2fa");
        Write(Path.Combine(hash, "tasks", "b.output")); Age(hash);
        File.SetLastWriteTime(Write(Path.Combine(_p.Homes[0], "projects", "P", "810c3262-052e-41bf-a809-e71a0835e2fa.jsonl")), Old);
        Goes(d);
        Goes(hash);
        Directory.SetLastWriteTime(d, DateTime.Now);   // a folder's own write time is no work in it: a scan moves it
        Goes(d);
    }

    [Fact]
    public void AScratchStaysWhenInDoubt()
    {
        Stays(Scratch("201", "s-recent", DateTime.Now.AddDays(-1)), "at work in the last 2 days");

        Write(Path.Combine(_p.Homes[0], "sessions", "1.json"), JsonSerializer.Serialize(new { pid = Environment.ProcessId, sessionId = "s-live", cwd = "C:/x" }));
        Stays(Scratch("202", "s-live"), "its session is running");

        var fresh = Scratch("203", "s-fresh");
        Write(Path.Combine(fresh, "scratchpad", "new.txt"));
        Stays(fresh, "written in the last 2 days");

        var unknown = Path.Combine(_p.Scratch, "s", "204");
        Write(Path.Combine(unknown, "a.txt")); Age(unknown);
        Stays(unknown, "no transcript");

        var kept = Scratch("205", "s-kept");
        Write(Path.Combine(kept, "scratchpad", "rg-inst", "kor-old", "kor.exe")); Age(kept);
        Stays(kept, "rollback");

        var bundle = Scratch("206", "s-bundle");
        Write(Path.Combine(bundle, "scratchpad", "o.bundle")); Age(bundle);
        Stays(bundle, "bundle");
    }

    [Fact]
    public void AScratchNamedInANoteOrAnOpenRowStays()
    {
        var note = Scratch("301", "s1"); var row = Scratch("302", "s2"); var old = Scratch("303", "s3"); var longer = Scratch("30", "s4");
        Write(Path.Combine(_p.ReposRoot, "Operations", "lanes", "BRIEF-X.md"), @"see C:\Users\i\AppData\Local\Temp\claude\s\301\scratchpad\onep-set");
        _rows = "read ~/AppData/Local/Temp/claude/s/302/scratchpad.";
        File.SetLastWriteTime(Write(Path.Combine(_p.ReposRoot, "Operations", "lanes", "BRIEF-OLD.md"), "Temp/claude/s/303"), DateTime.Now.AddDays(-8));
        Stays(note, "named in");
        Stays(row, "named in");
        Goes(old);
        Goes(longer);   // 301 and 302 are not 30
        var handover = Write(Path.Combine(_p.ReposRoot, "Operations", "docs", "HANDOVER.md"), "Temp/claude/s/303");
        File.SetLastWriteTime(handover, DateTime.Now.AddDays(-30));
        Stays(old, "named in");   // the repo's one handover counts at any age
    }

    [Fact]
    public void AScratchWithWorkOnNoServerStays()
    {
        var d = Scratch("401", "s1");
        var clone = Path.Combine(d, "scratchpad", "clone");
        Git(d, "clone", "-q", Repo(), clone);
        Age(d);
        Goes(d);   // a clone of a repo here: its commit is on that repo's server
        Write(Path.Combine(clone, "new.txt")); Age(d);
        Stays(d, "not committed");
        Git(clone, "add", "."); Git(clone, "commit", "-qm", "two"); Age(d);
        Stays(d, "on no server");
        Git(clone, "reset", "-q", "--hard", "HEAD~1");
        Write(Path.Combine(clone, "App", "App.csproj"), "y"); Git(clone, "stash", "-q"); Age(d);
        Stays(d, "on no server");
    }

    // ---- 2 worktrees, 4 their builds --------------------------------------------------------------------------------

    [Fact]
    public void AWorktreeGoesOnlyCleanSavedAndUntouched()
    {
        var clean = Tree("clean");
        var untracked = Tree("untracked", d => Write(Path.Combine(d, "new.cs")));
        var ignored = Tree("ignored", d => Write(Path.Combine(d, "notes.keep")));
        var local = Tree("local", d => { Write(Path.Combine(d, "b.cs")); Git(d, "add", "."); Git(d, "commit", "-qm", "two"); });
        var locked = Tree("locked", d => Git(Repo(), "worktree", "lock", d));
        var touched = Tree("touched"); Write(Path.Combine(touched, "App", "bin", "b.dll"));
        var inside = Path.Combine(Repo(), "wt"); Git(Repo(), "worktree", "add", "-q", "--detach", inside); Age(inside);

        Goes(clean);
        Stays(untracked, "not committed");
        Stays(ignored, "ignored file");
        Stays(local, "on no server");
        Stays(locked, "locked");
        Stays(touched, "in the last day");
        Stays(inside, "own folder");

        // the builds of one that stays go; not of one no hand may touch
        Goes(Path.Combine(untracked, "App", "bin"));
        Assert.DoesNotContain(List(), i => i.Kind == 4 && (i.Path.StartsWith(touched) || i.Path.StartsWith(locked) || i.Path.StartsWith(Repo())));

        new Sweep(_p).Go(remove: true);
        Assert.False(Directory.Exists(clean));
        Assert.DoesNotContain("trees/clean", Git(Repo(), "worktree", "list"));
        Assert.True(File.Exists(Path.Combine(untracked, "new.cs")));
        Assert.False(Directory.Exists(Path.Combine(untracked, "App", "bin")));
        Assert.True(Directory.Exists(local) && Directory.Exists(locked) && Directory.Exists(touched) && Directory.Exists(inside));
    }

    [Fact]
    public void ABinThatGitTracksStays()
    {
        var d = Tree("tracked", x => { Git(x, "add", "-f", "App/bin/a.dll"); });
        Stays(d, "not committed");
        Assert.DoesNotContain(List(), i => i.Path == Path.Combine(d, "App", "bin"));
    }

    // ---- 3 runs -----------------------------------------------------------------------------------------------------

    [Fact]
    public void AnAnsweredRunLosesItsCopiesAndKeepsItsWords()
    {
        var run = Run("door", answer: null);
        Write(Path.Combine(_p.Codex, "watch", "door-last.md"), "the answer");
        var words = new[] { Write(Path.Combine(run, "log.txt")), Write(Path.Combine(run, "try1", "SCORE.md")), Write(Path.Combine(run, "bin", "notes.md")), Write(Path.Combine(run, "bin", "a.dll")) };
        var build = Path.Combine(run, "kor"); Write(Path.Combine(build, "kor.deps.json"));
        var pics = Path.Combine(run, "pages"); Write(Path.Combine(pics, "p1.png"));
        var cache = Path.Combine(run, "packages"); Write(Path.Combine(cache, "P.1.0", "P.nupkg"));
        var export = Path.Combine(run, "snapshot"); Write(Path.Combine(export, ".gitignore"));
        Write(Path.Combine(export, "App", "App.csproj")); var bin = Path.GetDirectoryName(Write(Path.Combine(export, "App", "obj", "a.dll")))!;
        words = words.Append(Write(Path.Combine(export, "App", "bin", "what-i-found.md"))).ToArray();
        Age(_p.Codex);
        foreach (var d in new[] { build, pics, cache, bin }) Goes(d);
        Stays(export, "nothing shows its files are saved");
        new Sweep(_p).Go(remove: true);
        Assert.All(words, w => Assert.True(File.Exists(w)));
        Assert.All(new[] { build, pics, cache, bin }, d => Assert.False(Directory.Exists(d)));
        Assert.True(File.Exists(Path.Combine(export, "App", "App.csproj")));
    }

    [Fact]
    public void ARunWithNoAnswerOrWrittenTodayIsLeftWhole()
    {
        var open = Run("open", answer: ""); Write(Path.Combine(open, "pages", "p.png")); Age(open);
        var today = Run("today"); Write(Path.Combine(today, "pages", "p.png"));
        Stays(open, "no answer");
        foreach (var (last, done) in new[] { ("step 3 of 4: built; 40 minutes to done", false), ("10 min to done", false), ("4 of 4, 0 min to done", true), ("worktree removed; DONE", true), ("STOPPED: marks missed", false) })
        {
            Write(Path.Combine(open, "PROGRESS.txt"), "done\n" + last + "\n"); Age(open);
            Assert.Equal(done, List().Any(i => i.Path == Path.Combine(open, "pages") && i.Stays is null));
        }
        Stays(today, "in the last day");
        Assert.DoesNotContain(List(), i => i.Path == Path.Combine(today, "pages"));
    }

    // ---- 4 kor's old files ------------------------------------------------------------------------------------------

    [Fact]
    public void KorsOldFilesGoButNeverTheNewestSet()
    {
        string Set(int days) => Write(Path.Combine(_p.Kor, $"kor.exe.old-{DateTime.Now.AddDays(-days):yyyyMMddHHmmss}"));
        var older = Set(9); var newest = Set(5); var exe = Write(Path.Combine(_p.Kor, "kor.exe")); var odd = Write(Path.Combine(_p.Kor, "x.old-list"));
        new Sweep(_p).Go(remove: true);
        Assert.False(File.Exists(older));
        Assert.True(File.Exists(newest) && File.Exists(exe) && File.Exists(odd));
    }

    // ---- taking away ------------------------------------------------------------------------------------------------

    [Fact]
    public void ALinkIsRemovedAndNeverFollowed()
    {
        var outside = Write(Path.Combine(_root, "outside", "needed.txt"));
        var d = Scratch("501", "s1");
        var link = Path.Combine(d, "scratchpad", "junction");
        Junction(link, Path.GetDirectoryName(outside)!);
        Directory.SetLastWriteTime(Path.GetDirectoryName(link)!, Old);
        var top = Path.Combine(_p.Scratch, "s", "502");   // a scratch that is itself a link
        Junction(top, Path.GetDirectoryName(outside)!);
        Stays(top, "a link");
        new Sweep(_p).Go(remove: true);
        Assert.False(Directory.Exists(d));
        Assert.True(File.Exists(outside));
        Directory.Delete(top);
    }

    [Fact]
    public void AnOpenFileKeepsItsFolderWholeAndTheLogSaysSo()
    {
        var d = Scratch("601", "s1");
        using (new FileStream(Path.Combine(d, "scratchpad", "a.txt"), FileMode.Open, FileAccess.Read, FileShare.Read)) new Sweep(_p).Go(remove: true);
        Assert.True(File.Exists(Path.Combine(d, "scratchpad", "a.txt")));
        Assert.Contains(File.ReadAllLines(_p.Log), l => l.Contains(" stays ") && l.Contains(d));
    }

    [Fact]
    public void AKilledSweepIsFinishedByTheNext()
    {
        var half = Write(Path.Combine(_p.Swept, "abc", "x.txt"));
        File.SetAttributes(half, FileAttributes.ReadOnly);
        new Sweep(_p).Go(remove: true);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_p.Swept));
    }

    [Fact]
    public void NothingGoesPastTheDeadlineOrWhenSomethingCannotBeRead()
    {
        var d = Scratch("701", "s1");
        new Sweep(_p, deadline: TimeSpan.Zero).Go(remove: true);
        Assert.True(Directory.Exists(d));
        Assert.Throws<InvalidOperationException>(() => new Sweep(_p with { OpenRows = () => throw new InvalidOperationException("no board") }).Go(remove: true));
        Directory.Delete(Path.Combine(_p.Homes[0], "sessions"));
        Assert.Throws<DirectoryNotFoundException>(() => new Sweep(_p).Go(remove: true));
        Assert.True(Directory.Exists(d));
    }

    [Fact]
    public void ThePlacesItNeverTouchesAreRefusedWhateverTheListSays()
    {
        var s = new Sweep(_p);
        foreach (var never in new[]
                 {
                     Path.Combine(_p.Homes[0], "projects", "P"), _p.Homes[0], Path.Combine(_root, "KOR", "drafter-work"), Path.Combine(_root, "KOR", "drafter-work", "job"), Path.Combine(_root, "KOR"),
                     Repo(), Path.Combine(Repo(), "App", "bin"), _p.ReposRoot, _p.Codex, _p.Scratch, _root, Path.Combine(_p.Codex, "..", "drafter-work"), Path.Combine(_p.Kor, "kor.exe"),
                 })
            foreach (var kind in new[] { 1, 2, 3, 4 })
                foreach (var files in new[] { null, new[] { never } })
                    Assert.StartsWith("refused", s.Refusal(new SweepItem(kind, never, 0, Old, null, files, Repo()), never));
    }

    private void NeverTouched(string never)
    {
        var page = Write(Path.Combine(never, "pages", "11DA4788CA3F5328", "p1.png"));
        // a worktree of ours standing in it, clean, saved and old: the one kind that is found by git and not by place
        Repo();
        var tree = Path.Combine(never, "tree");
        Git(Repo(), "worktree", "add", "-q", "--detach", tree);
        Age(tree);
        // and reached through a link: a run's folder and a scratch that lead into it
        var run = Run("linked-" + Path.GetFileName(never));
        Junction(Path.Combine(run, "pages"), Path.GetDirectoryName(page)!);
        Age2(run);
        var scratch = Scratch("9" + Path.GetFileName(never).Length, "s-" + Path.GetFileName(never));
        Junction(Path.Combine(scratch, "scratchpad", "in"), never);
        Age2(scratch);

        Assert.NotNull(One(tree).Stays);
        var s = new Sweep(_p);
        foreach (var path in new[] { never, Path.Combine(never, "pages"), Path.Combine(run, "pages"), Path.Combine(scratch, "scratchpad", "in", "pages") })
            foreach (var kind in new[] { 1, 2, 3, 4 })
                Assert.StartsWith("refused", s.Refusal(new SweepItem(kind, path, 0, Old, null, null, Repo()), path));
        new Sweep(_p).Go(remove: true);
        Assert.True(File.Exists(page) && File.Exists(Path.Combine(tree, "App", "App.csproj")));
        Assert.False(Directory.Exists(scratch));   // the scratch itself went, its link with it

        static void Age2(string dir)   // ages without entering a link
        {
            foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }).Append(new DirectoryInfo(dir))) { e.CreationTime = Old; e.LastWriteTime = Old; }
        }
    }

    [Fact]
    public void TheSavedPagesInKorDrawingsAreNeverTouched() => NeverTouched(Path.Combine(_root, "Temp", "kor-drawings"));

    [Fact]
    public void TheDraftersWorkAndKorSuiteAreNeverTouchedNorThroughALink()
    {
        NeverTouched(Path.Combine(_p.ReposRoot, "KOR.Drafter", "work"));
        NeverTouched(Path.Combine(_root, "kor-suite"));
    }

    [Fact]
    public void TheLivePlacesNameThem()
    {
        var never = SweepPlaces.Live().Never;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Assert.Equal(new[] { local + @"\KOR\drafter-work", local + @"\Temp\kor-drawings", @"C:\VIsual Studio Projects\KOR.Drafter\work", @"C:\kor-suite" }, never);
    }

    [Fact]
    public void WhatChangedAfterTheListingStays()
    {
        // the notes are read again before each take: this one names the scratch only from the second reading on
        var d = Scratch("702", "s1"); var tree = Tree("late");
        var reads = 0;
        new Sweep(_p with { OpenRows = () => ++reads == 1 ? "nothing" : "Temp/claude/s/702 and " + tree }).Go(remove: true);
        Assert.True(Directory.Exists(d) && Directory.Exists(tree));
        Assert.Contains(File.ReadAllLines(_p.Log), l => l.Contains(" stays ") && l.Contains("702") && l.Contains("named in"));
        new Sweep(_p).Go(remove: true);
        Assert.False(Directory.Exists(d) || Directory.Exists(tree));
    }

    [Fact]
    public void AWorktreeGitWillNotRemoveIsPutBack()
    {
        var tree = Tree("refused");
        var real = Capture.Git.TestRunner.Value;
        Capture.Git.TestRunner.Value = (_, _, args) => args.Contains("remove") ? new Capture.Git.Result(1, "", false) { Stderr = "refused" } : null;
        try { new Sweep(_p).Go(remove: true); } finally { Capture.Git.TestRunner.Value = real; }
        Assert.True(File.Exists(Path.Combine(tree, "App", "App.csproj")));
        Assert.Contains("trees/refused", Git(Repo(), "worktree", "list"));
        Assert.Contains(File.ReadAllLines(_p.Log), l => l.Contains(" stays ") && l.Contains("back in its place"));
    }

    [Fact]
    public void ARunNamedInANoteStaysWholeAndItsWorktreesBuildsAreCountedOnce()
    {
        var run = Run("named"); Write(Path.Combine(run, "pages", "p.png"));
        var held = Run("held"); var tree = Path.Combine(held, "wt");
        Git(Repo(), "worktree", "add", "-q", "--detach", tree);
        Write(Path.Combine(tree, "App", "bin", "a.dll"));
        Age(_p.Codex);
        _rows = "the answer is in KOR/codex/named/ANSWER.txt";
        Stays(run, "named in");
        Assert.DoesNotContain(List(), i => i.Path == Path.Combine(run, "pages"));
        Assert.DoesNotContain(List(), i => i.Path == Path.Combine(tree, "App", "bin"));   // the worktree goes, and its build in it
        Assert.Single(List(), i => i.Stays is null && i.Path.StartsWith(held));
        Git(Repo(), "worktree", "lock", tree); Age(_p.Codex);
        Assert.DoesNotContain(List(), i => i.Stays is null && i.Path.StartsWith(held));
    }

    // ---- the verb ---------------------------------------------------------------------------------------------------

    [Fact]
    public void ADryRunNeedsNoHookJsonAndChangesNothing()
    {
        var d = Scratch("801", "s1");
        Program.TestSweepPlaces.Value = _p;
        var output = new StringWriter(); var error = new StringWriter();
        Assert.Equal(0, Program.Run(new[] { "capture-end", "--dry-run" }, output, error));   // stdin gives null: an event would need it and throw
        Assert.Contains("1. scratch folders of ended sessions: 1 go", output.ToString());
        Assert.Contains(d, output.ToString());
        Assert.Equal("", error.ToString());
        Assert.True(Directory.Exists(d));
        Assert.False(File.Exists(_p.Log) || Directory.Exists(_p.Swept));
    }

    [Fact]
    public void TheDeleteIsSwitchedOff()
    {
        Assert.False(Sweep.Live);   // until Ian has seen the total: turning it on changes this line too
        var d = Scratch("802", "s1");
        Program.TestSweepPlaces.Value = _p;
        var output = new StringWriter();
        Assert.Equal(0, Program.Run(new[] { "capture-end", "--sweep" }, output, new StringWriter()));
        Assert.Contains("switched off", output.ToString());
        Assert.True(Directory.Exists(d));
    }
}
