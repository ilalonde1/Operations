using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Framework tools/commit_scope_guard.py's cases (commit_scope_guard_test.py), ported, plus the narrowing (IAN'S PLAN step 6,
/// row 9657): a helper is judged on its own transcript; a main session on its own and its helpers'. A real git repo in a temp
/// folder stands for the shared checkout, transcript files laid out as Claude Code keeps them (&lt;project&gt;/&lt;session&gt;.jsonl,
/// &lt;project&gt;/&lt;session&gt;/subagents/agent-&lt;id&gt;.jsonl) stand for the sessions.
/// COVERS: the commit path rules (pathspec, -a, index; cd and git -C followed; a message holding ; | &amp;&amp; and newlines), the
/// named-path rule (file tools, shell text, git add|mv|rm directories; the commit's own message never counts), fail-open on a
/// missing main transcript, fail-closed on a missing helper transcript, and the first-edit warning (owners, expiry, pruning,
/// one check per session and tree, helpers and parents, worktrees, renames, Unicode, concurrency).
/// DOES NOT COVER: the hook wiring and the GuardRefusal row (CommitScopeHookTests); the judged refusals themselves (replayed
/// from their transcripts, Framework lanes/2026-12-14/commit-scope-port). Same-class miss: a git that answers wrongly in time.
/// </summary>
public sealed class CommitScopeGuardTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("commit-scope-").FullName.Replace('\\', '/');
    private int _n;

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(_root, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // ---- fixtures ---------------------------------------------------------------------------------------------------------

    internal static void Sh(string repo, params string[] args)
    {
        var r = Git.Exec(repo, TimeSpan.FromSeconds(60), args);
        Assert.True(r.Ok, $"git {string.Join(" ", args)}: {r.Stderr}");
    }

    internal string FreshRepo()
    {
        var d = $"{_root}/repo{++_n}";
        Directory.CreateDirectory(d);
        Sh(d, "init", "-q");
        Sh(d, "config", "user.email", "t@example.invalid");
        Sh(d, "config", "user.name", "t");
        foreach (var p in new[] { "mine/a.py", "mine/b.py", "theirs/old_place.txt", "shared/notes.md" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName($"{d}/{p}")!);
            File.WriteAllText($"{d}/{p}", "v1\n");
        }
        Sh(d, "add", "-A");
        Directory.CreateDirectory($"{d}/.git/empty-hooks");
        Sh(d, "-c", $"core.hooksPath={d}/.git/empty-hooks", "commit", "-q", "-m", "base");
        return d;
    }

    internal static void MineChanged(string repo)
    {
        foreach (var p in new[] { "mine/a.py", "mine/b.py" }) File.WriteAllText($"{repo}/{p}", "v2\n");
    }

    /// <summary>A transcript of the given tool calls (ids t0, t1 ...), each stamped <paramref name="stamp"/> (default now).</summary>
    internal static string WriteCalls(string path, IEnumerable<(string Tool, object Input)> calls, DateTimeOffset? stamp = null, bool sidechain = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var at = (stamp ?? DateTimeOffset.UtcNow).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        File.WriteAllLines(path, calls.Select((c, i) => JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["type"] = "assistant", ["isSidechain"] = sidechain, ["timestamp"] = at,
            ["message"] = new { content = new object[] { new { type = "tool_use", id = $"t{i}", name = c.Tool, input = c.Input } } },
        })));
        return path;
    }

    private string Project(string name = "matching-project") => $"{_root}/projects{++_n}/{name}";

    /// <summary>A main transcript in a fresh project folder.</summary>
    private string Transcript(IEnumerable<(string, object)> calls, string session = "this-session") =>
        WriteCalls($"{Project()}/{session}.jsonl", calls);

    private static (string, object)[] MySession(string repo) => new (string, object)[]
    {
        ("Write", new { file_path = $"{repo}/mine/a.py", content = "v2" }),
        ("Edit", new { file_path = $"{repo}/mine/b.py", old_string = "v1", new_string = "v2" }),
    };

    private static CommitScopeGuard.Refusal? Judge(string command, string? cwd, string? transcript, string? agent = null, string? session = "this-session", Shell shell = Shell.Bash) =>
        CommitScopeGuard.Decide(new CommitScopeGuard.Call(command, shell, cwd, transcript, session, agent, "now"));

    // ---- the Python's commit cases ----------------------------------------------------------------------------------------

    [Fact]
    public void Mistake143_Add2ThenAPlainCommitWith92StagedByAnotherLead_IsRefused_ByPathIsAllowed()
    {
        var r = FreshRepo();
        Directory.CreateDirectory($"{r}/engine");
        for (var i = 0; i < 92; i++) File.WriteAllText($"{r}/engine/moved_{i}.cs", "x\n");
        Sh(r, "add", "engine");
        MineChanged(r);
        var tr = Transcript(MySession(r));
        var deny = Judge("git add mine/a.py mine/b.py && git commit -m \"gravity check\"", r, tr);
        Assert.NotNull(deny);
        Assert.Contains("92 of 92", deny!.Reason);
        Assert.Contains("(+82 more)", deny.Reason);
        Assert.Equal(CommitScopeGuard.GuardName, "commit_scope");
        Assert.Null(Judge("git commit -m \"gravity check\" -- mine/a.py mine/b.py", r, tr));
    }

    [Fact]
    public void Mistake4_ABareCommitWithAnotherSessionsStagedMove_IsRefusedNamingIt()
    {
        var r = FreshRepo();
        Sh(r, "mv", "theirs/old_place.txt", "theirs/new_place.txt");
        MineChanged(r);
        var tr = Transcript(MySession(r));
        Sh(r, "add", "mine/a.py");
        var deny = Judge("git commit -m \"my work\"", r, tr);
        Assert.NotNull(deny);
        Assert.Contains("theirs/new_place.txt", deny!.Reason);
    }

    [Fact]
    public void ABareCommitOfOnlyMyStagedFilesPasses()
    {
        var r = FreshRepo();
        MineChanged(r);
        var tr = Transcript(MySession(r));
        Sh(r, "add", "mine");
        Assert.Null(Judge("git commit -m \"mine\"", r, tr));
    }

    [Fact]
    public void DashAm_CarriesAnotherSessionsTrackedChange_UnlessEveryChangeIsMine()
    {
        var r = FreshRepo();
        MineChanged(r);
        File.WriteAllText($"{r}/shared/notes.md", "their edit\n");
        Assert.NotNull(Judge("git commit -am \"x\"", r, Transcript(MySession(r))));
        Assert.NotNull(Judge("git commit --all -m \"x\"", r, Transcript(MySession(r))));
        Assert.Null(Judge("git commit -am \"x\"", r, Transcript(new (string, object)[]
        {
            ("Write", new { file_path = $"{r}/mine/a.py" }), ("Write", new { file_path = $"{r}/mine/b.py" }),
            ("Bash", new { command = "sed -i s/v1/x/ shared/notes.md" }),
        })));
    }

    [Fact]
    public void TheCommitsOwnMessageNeverNamesAPath()
    {
        var r = FreshRepo();
        Sh(r, "mv", "theirs/old_place.txt", "theirs/new_place.txt");
        Assert.NotNull(Judge("git commit -m \"moves theirs/new_place.txt\"", r, Transcript(Array.Empty<(string, object)>())));
    }

    [Fact]
    public void CdAndGitDashCAreFollowed_AndAMultiLineMessageIsStillParsed()
    {
        var r = FreshRepo();
        Sh(r, "mv", "theirs/old_place.txt", "theirs/new_place.txt");
        var empty = Transcript(Array.Empty<(string, object)>());
        var elsewhere = Path.GetTempPath();
        Assert.NotNull(Judge($"cd \"{r}\" && git commit -m x", elsewhere, empty));
        Assert.NotNull(Judge($"git -C \"{r}\" commit -m x", elsewhere, empty));
        Assert.NotNull(Judge($"Set-Location \"{r}\"; git commit -m x", elsewhere, empty, shell: Shell.PowerShell));
        // Git Bash's /c/ spelling of the same folder
        var slashC = "/" + char.ToLowerInvariant(r[0]) + r[2..];
        Assert.NotNull(Judge($"cd \"{slashC}\" && git commit -m x", elsewhere, empty));
        Assert.NotNull(Judge("git commit -q -m \"fix (row 1; a | b && c)\n\nsecond line; more\" && git log -1", r, empty));
        MineChanged(r);
        Assert.Null(Judge("git commit -q -m \"fix (row 1; a | b)\n\nmore\" -- mine/a.py mine/b.py", r, Transcript(MySession(r))));
    }

    [Fact]
    public void FailOpenOnAMainSession_AndNoFalseWork()
    {
        var r = FreshRepo();
        Sh(r, "mv", "theirs/old_place.txt", "theirs/new_place.txt");
        Assert.Null(Judge("git commit -m x", r, $"{_root}/no-such-transcript.jsonl"));
        var tr = Transcript(Array.Empty<(string, object)>());
        Assert.Null(Judge("git status && git log -1", r, tr));
        Assert.Null(Judge("echo \"remember to git commit\"", r, tr));
        // a move this session made itself (git mv named it)
        Assert.Null(Judge("git commit -m mv", r, Transcript(new (string, object)[] { ("Bash", new { command = "git mv theirs/old_place.txt theirs/new_place.txt" }) })));
        // files under a directory this session git-added
        var r3 = FreshRepo();
        Directory.CreateDirectory($"{r3}/engine");
        for (var i = 0; i < 3; i++) File.WriteAllText($"{r3}/engine/f{i}.cs", "x\n");
        Sh(r3, "add", "engine");
        Assert.Null(Judge("git commit -m e", r3, Transcript(new (string, object)[] { ("Bash", new { command = "git add engine/" }) })));
        // the call being judged never names anything (its id is the hook's tool_use_id)
        var self = WriteCalls($"{Project()}/self.jsonl", Array.Empty<(string, object)>());
        File.WriteAllLines(self, new[] { JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["type"] = "assistant", ["timestamp"] = "2026-12-14T23:00:00Z",
            ["message"] = new { content = new object[] { new { type = "tool_use", id = "now", name = "Bash", input = new { command = "git commit -m x # theirs/new_place.txt" } } } },
        }) });
        Assert.NotNull(Judge("git commit -m x # theirs/new_place.txt", r, self));
    }

    [Fact]
    public void ParseFollowsThePythonOptionForOption()
    {
        Assert.Equal("False|a,b", Show(CommitScopeGuard.Parse(new[] { "-m", "x", "--", "a", "b" })));
        Assert.Equal("True|", Show(CommitScopeGuard.Parse(new[] { "-qam", "msg" })));
        Assert.Equal("False|p", Show(CommitScopeGuard.Parse(new[] { "-F", "f.txt", "--author", "x", "p" })));
        Assert.Equal("False|", Show(CommitScopeGuard.Parse(new[] { "-C", "78ca76fa", "--amend", "--no-edit" })));
        // the Python's own quirk, kept: any 'a' in a short cluster reads as -a, even inside -m's glued value ("mv-a-lue")
        Assert.Equal("True|after", Show(CommitScopeGuard.Parse(new[] { "-mvalue", "after" })));
        static string Show((bool All, List<string> Paths) x) => $"{x.All}|{string.Join(",", x.Paths)}";
    }

    // ---- the narrowing (IAN'S PLAN step 6) ----------------------------------------------------------------------------------

    /// <summary>The 14 Dec case (GuardRefusal 18842/18843, record #133689): the board_time worker, a helper, staged the 16
    /// files it wrote itself and committed them by path; its parent's transcript named none of them.</summary>
    [Fact]
    public void Dec14_AHelperCommitsTheFilesItWroteItself_IsAllowed()
    {
        var r = FreshRepo();
        var files = Enumerable.Range(0, 16).Select(i => $"Kor.Operations.Framework/Enforce/Port{i:00}.cs").ToList();
        foreach (var f in files) { Directory.CreateDirectory(Path.GetDirectoryName($"{r}/{f}")!); File.WriteAllText($"{r}/{f}", "x\n"); }
        Sh(r, new[] { "add", "--" }.Concat(files).ToArray());
        var project = Project();
        var main = WriteCalls($"{project}/s1.jsonl", new (string, object)[] { ("Agent", new { prompt = "port the guard" }) });
        WriteCalls($"{project}/s1/subagents/agent-af0aa25b.jsonl", files.Select(f => ("Write", (object)new { file_path = $"{r}/{f}", content = "x" })), sidechain: true);
        Assert.Null(Judge($"cd \"{r}\" && git commit -q -F msg.txt -- {string.Join(" ", files)}", r, main, agent: "af0aa25b", session: "s1"));
        Assert.Null(Judge($"cd \"{r}\" && git commit -q -F msg.txt", r, main, agent: "af0aa25b", session: "s1"));
        // the same commit judged as the Python judged it (the main transcript alone) is the refusal that was made
        Assert.NotNull(Judge($"cd \"{r}\" && git commit -q -F msg.txt", r, WriteCalls($"{_root}/alone{++_n}/s1.jsonl", new (string, object)[] { ("Agent", new { prompt = "port the guard" }) }), session: "s1"));
    }

    [Fact]
    public void AMainSessionCommittingByPathFilesItsOwnHelperWrote_IsAllowed()
    {
        var r = FreshRepo();
        MineChanged(r);
        Sh(r, "add", "mine");
        var project = Project();
        var main = WriteCalls($"{project}/coord.jsonl", new (string, object)[] { ("Agent", new { prompt = "fix mine" }) });
        WriteCalls($"{project}/coord/subagents/agent-ac20ad77.jsonl", MySession(r), sidechain: true);
        Assert.Null(Judge($"cd \"{r}\" && git commit -q -C HEAD -- mine/a.py mine/b.py", r, main, session: "coord"));
        Assert.Null(Judge("git commit -m mine", r, main, session: "coord"));
    }

    [Fact]
    public void AHelperWhoseOwnTranscriptIsMissing_IsRefused_NeverWidened()
    {
        var r = FreshRepo();
        MineChanged(r);
        Sh(r, "add", "mine");
        var project = Project();
        // the parent named everything; the helper's own file is not there - fail closed, not the parent's word for it
        var main = WriteCalls($"{project}/s2.jsonl", MySession(r));
        var deny = Judge("git commit -m mine -- mine/a.py mine/b.py", r, main, agent: "a404", session: "s2");
        Assert.NotNull(deny);
        Assert.Contains("own transcript could not be read", deny!.Reason);
        Assert.Contains("agent-a404.jsonl", deny.Reason);
        // a call that is not a commit is never judged, whatever its transcript
        Assert.Null(Judge("git status", r, main, agent: "a404", session: "s2"));
    }

    [Fact]
    public void AnotherSessionsStagedFilesAreStillRefused_ForAMainSessionAndForAHelper()
    {
        var r = FreshRepo();
        MineChanged(r);
        File.WriteAllText($"{r}/shared/notes.md", "theirs\n");
        Sh(r, "add", "mine", "shared");
        var project = Project();
        // session B (another lead in the same project folder) wrote shared/notes.md and has a helper of its own
        WriteCalls($"{project}/other.jsonl", new (string, object)[] { ("Edit", new { file_path = $"{r}/shared/notes.md" }) });
        WriteCalls($"{project}/other/subagents/agent-b1.jsonl", new (string, object)[] { ("Edit", new { file_path = $"{r}/shared/notes.md" }) }, sidechain: true);
        var main = WriteCalls($"{project}/mine.jsonl", Array.Empty<(string, object)>());
        WriteCalls($"{project}/mine/subagents/agent-m1.jsonl", MySession(r), sidechain: true);
        var deny = Judge("git commit -m all", r, main, session: "mine");
        Assert.NotNull(deny);
        Assert.Contains("1 of 3 carried path(s) never named by this session or its helpers: shared/notes.md", deny!.Reason);
        deny = Judge("git commit -m all", r, main, agent: "m1", session: "mine");
        Assert.NotNull(deny);
        Assert.Contains("1 of 3 carried path(s) never named by this helper (its own transcript): shared/notes.md", deny!.Reason);
        Assert.Null(Judge("git commit -m mine -- mine", r, main, agent: "m1", session: "mine"));
    }

    [Fact]
    public void AHelperIsJudgedOnItsOwnTranscriptOnly_NotItsParentsNorASiblings()
    {
        var r = FreshRepo();
        MineChanged(r);
        Sh(r, "add", "mine");
        var project = Project();
        var main = WriteCalls($"{project}/s3.jsonl", new (string, object)[] { ("Write", new { file_path = $"{r}/mine/a.py" }) });
        WriteCalls($"{project}/s3/subagents/agent-sib.jsonl", new (string, object)[] { ("Write", new { file_path = $"{r}/mine/b.py" }) }, sidechain: true);
        WriteCalls($"{project}/s3/subagents/agent-me.jsonl", Array.Empty<(string, object)>(), sidechain: true);
        var deny = Judge("git commit -m x", r, main, agent: "me", session: "s3");
        Assert.NotNull(deny);
        Assert.Contains("2 of 2", deny!.Reason);
        // the parent, whose family holds both, may commit them
        Assert.Null(Judge("git commit -m x", r, main, session: "s3"));
    }

    // ---- the first-edit warning -----------------------------------------------------------------------------------------

    private CommitScopeGuard.Store Store(DateTimeOffset? now = null) => new($"{_root}/state", now ?? DateTimeOffset.UtcNow);

    private (string Repo, string Project, string Tr) EditFixture()
    {
        var repo = FreshRepo();
        var project = Project();
        return (repo, project, WriteCalls($"{project}/this-session.jsonl", Array.Empty<(string, object)>()));
    }

    private string? Edit(string repo, string tr, string session = "this-session", string? path = null, string? cwd = null, CommitScopeGuard.Store? store = null, string toolUseId = "now") =>
        CommitScopeGuard.DirtyWarning(path ?? $"{repo}/mine/a.py", cwd ?? repo, session, tr, toolUseId, store ?? Store());

    private static int GitCalls(Action a)
    {
        var n = 0;
        Git.TestRunner.Value = (_, _, _) => { Interlocked.Increment(ref n); return null; };
        try { a(); }
        finally { Git.TestRunner.Value = null; }
        return n;
    }

    [Fact]
    public void FirstEditWarnsWithPathAndOwner_OnceWithOneStatus_EachSessionItsOwn()
    {
        var (r, project, tr) = EditFixture();
        File.WriteAllText($"{r}/shared/notes.md", "another session's change\n");
        WriteCalls($"{project}/other-session.jsonl", new (string, object)[] { ("Edit", new { file_path = $"{r}/shared/notes.md" }) });
        string? first = null;
        Assert.Equal(1, GitCalls(() => first = Edit(r, tr)));
        Assert.NotNull(first);
        Assert.StartsWith($"DIRTY CHECKOUT WARNING: first edit by session this-session in {Path.GetFullPath(r)}.", first);
        Assert.Contains("shared/notes.md (owner session other-session)", first);
        string? second = "x";
        Assert.Equal(0, GitCalls(() => second = Edit(r, tr, path: $"{r}/different/new/file.py")));
        Assert.Null(second);
        Assert.NotNull(Edit(r, tr, session: "next-session"));
    }

    [Fact]
    public void OwnFilesOnly_AndACleanCheckout_AreSilent_AndACleanFirstEditSpendsTheCheck()
    {
        var (r, _, tr) = EditFixture();
        MineChanged(r);
        WriteCalls(tr, new (string, object)[] { ("Edit", new { file_path = $"{r}/mine/a.py" }), ("Bash", new { command = "sed -i s/v1/v2/ mine/b.py" }) });
        Assert.Null(Edit(r, tr));
        var (c, _, ctr) = EditFixture();
        Assert.Null(Edit(c, ctr));
        File.WriteAllText($"{c}/shared/notes.md", "dirt after the first edit\n");
        string? again = "x";
        Assert.Equal(0, GitCalls(() => again = Edit(c, ctr)));
        Assert.Null(again);
    }

    [Fact]
    public void ATargetOutsideAnyRepoIsSilentWithoutGit()
    {
        var (r, _, tr) = EditFixture();
        string? said = "x";
        Assert.Equal(0, GitCalls(() => said = Edit(r, tr, path: Path.GetPathRoot(_root) + "kor-no-repo-fixture-" + Guid.NewGuid().ToString("N") + "/new/file.txt")));
        Assert.Null(said);
    }

    [Fact]
    public void HelpersAndParentsShareTheirFamily_AnotherParentsHelperIsAttributedToItsParent()
    {
        var (r, project, tr) = EditFixture();
        File.WriteAllText($"{r}/mine/a.py", "parent's change\n");
        File.WriteAllText($"{r}/mine/b.py", "child's change\n");
        WriteCalls(tr, new (string, object)[] { ("Edit", new { file_path = $"{r}/mine/a.py" }) });
        var child = WriteCalls($"{project}/this-session/subagents/agent-child.jsonl", new (string, object)[] { ("Edit", new { file_path = $"{r}/mine/b.py" }) }, sidechain: true);
        Assert.Null(Edit(r, child));
        Assert.Null(Edit(r, tr, session: "parent-check"));
        File.WriteAllText($"{r}/shared/notes.md", "a different parent's child\n");
        WriteCalls($"{project}/other-parent/subagents/agent-other.jsonl", new (string, object)[] { ("Edit", new { file_path = $"{r}/shared/notes.md" }) }, sidechain: true);
        var said = Edit(r, tr, session: "parent-foreign-check");
        Assert.NotNull(said);
        Assert.Contains("shared/notes.md (owner session other-parent)", said);
        Assert.DoesNotContain("owner unknown", said);
        Assert.DoesNotContain("mine/a.py", said);
        Assert.DoesNotContain("mine/b.py", said);
        said = Edit(r, child, session: "child-foreign-check");
        Assert.NotNull(said);
        Assert.Contains("shared/notes.md", said);
        Assert.DoesNotContain("mine/", said);
    }

    [Fact]
    public void UnknownOwner_TheCurrentCallDoesNotCount_TenThenMore()
    {
        var (r, _, tr) = EditFixture();
        File.WriteAllText($"{r}/shared/notes.md", "unknown owner\n");
        Assert.Contains("shared/notes.md (owner unknown)", Edit(r, tr));
        // the call being approved must not launder pre-existing dirt into this session's own work
        WriteCalls(tr, new (string, object)[] { ("Edit", new { file_path = $"{r}/shared/notes.md" }) });
        Assert.NotNull(Edit(r, tr, session: "current-call", path: $"{r}/shared/notes.md", toolUseId: "t0"));

        var (m, _, mtr) = EditFixture();
        Directory.CreateDirectory($"{m}/new files");
        for (var i = 0; i < 13; i++) File.WriteAllText($"{m}/new files/file {i:00}.txt", "untracked\n");
        var said = Edit(m, mtr, path: "new/folder/output.txt", cwd: m);
        Assert.NotNull(said);
        for (var i = 0; i < 10; i++) Assert.Contains($"new files/file {i:00}.txt", said);
        Assert.DoesNotContain("file 10.txt", said);
        Assert.Contains("+3 more", said);
    }

    [Fact]
    public void AttributionExcludesOldCallsOldFilesAndOtherProjectFolders()
    {
        var (r, project, tr) = EditFixture();
        File.WriteAllText($"{r}/shared/notes.md", "recent and stale attribution\n");
        var stale = WriteCalls($"{project}/stale-owner.jsonl", new (string, object)[] { ("Edit", new { file_path = $"{r}/shared/notes.md" }) });
        File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddSeconds(-90000));
        WriteCalls($"{project}/recent-file-old-call.jsonl", new (string, object)[] { ("Edit", new { file_path = $"{r}/shared/notes.md" }) }, DateTimeOffset.Parse("2000-01-01T00:00:00Z"));
        WriteCalls($"{Path.GetDirectoryName(project)}/wrong-project/wrong-owner.jsonl", new (string, object)[] { ("Edit", new { file_path = $"{r}/shared/notes.md" }) });
        var said = Edit(r, tr);
        Assert.NotNull(said);
        Assert.Contains("owner unknown", said);
        Assert.DoesNotContain("stale-owner", said);
        Assert.DoesNotContain("recent-file-old-call", said);
        Assert.DoesNotContain("wrong-owner", said);
    }

    [Fact]
    public void StateIsLocalJson_ExpiresAfter24h_AndOldRecordsArePruned()
    {
        var (r, _, tr) = EditFixture();
        File.WriteAllText($"{r}/shared/notes.md", "expired first-edit state\n");
        Assert.NotNull(Edit(r, tr));
        var mine = Directory.GetFiles($"{_root}/state", "*.json").Single();
        using (var doc = JsonDocument.Parse(File.ReadAllText(mine)))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32());
            Assert.Equal("this-session", doc.RootElement.GetProperty("session_id").GetString());
            Assert.Equal(CommitScopeGuard.Norm(Path.GetFullPath(r)), doc.RootElement.GetProperty("tree_root").GetString());
        }
        // a stale record of another session/tree is pruned by the next first edit a day later
        var old = Path.Combine($"{_root}/state", new string('0', 64) + ".json");
        File.WriteAllText(old, "{}");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddSeconds(-90000));
        File.SetLastWriteTimeUtc(mine, DateTime.UtcNow.AddSeconds(-90000));
        Assert.NotNull(Edit(r, tr, store: Store(DateTimeOffset.UtcNow.AddSeconds(86401))));
        Assert.False(File.Exists(old));
    }

    [Fact]
    public void FaultsFailOpen()
    {
        var (r, _, tr) = EditFixture();
        File.WriteAllText($"{r}/shared/notes.md", "no git\n");
        Git.TestRunner.Value = (_, _, _) => new Git.Result(null, null, false);
        try { Assert.Null(Edit(r, tr, session: "no-git")); }
        finally { Git.TestRunner.Value = null; }
        // no store, no session, no transcript: silent
        Assert.Null(Edit(r, tr, session: "no-store", store: new CommitScopeGuard.Store(null, DateTimeOffset.UtcNow)));
        Assert.Null(CommitScopeGuard.DirtyWarning($"{r}/mine/a.py", r, null, tr, "now", Store()));
        Assert.Null(CommitScopeGuard.DirtyWarning($"{r}/mine/a.py", r, "s", null, "now", Store()));
        // a damaged neighbouring transcript does not suppress the warning
        var (d, project, dtr) = EditFixture();
        File.WriteAllText($"{d}/shared/notes.md", "dirt with damaged neighbouring transcript\n");
        File.WriteAllText($"{project}/damaged-owner.jsonl", "[\"tool_use\"]\n");
        Assert.Contains("owner unknown", Edit(d, dtr));
    }

    [Fact]
    public void TheTargetCheckoutNotTheCwdDecides_ALinkedWorktreeIsItsOwn()
    {
        var (r, _, tr) = EditFixture();
        var linked = $"{_root}/linked{++_n}";
        Sh(r, "worktree", "add", "--detach", linked, "HEAD");
        File.WriteAllText($"{linked}/shared/notes.md", "linked worktree's dirt\n");
        Assert.Null(Edit(r, tr));
        var said = Edit(r, tr, path: $"{linked}/new/folder/file.py");
        Assert.NotNull(said);
        Assert.Contains("shared/notes.md", said);
        Assert.Contains("linked", said);
    }

    [Fact]
    public void AStagedRenameAndUnicodeUntrackedNamesSurviveThePorcelain()
    {
        var (r, _, tr) = EditFixture();
        Sh(r, "mv", "theirs/old_place.txt", "theirs/renamed with spaces.txt");
        File.WriteAllText($"{r}/new é file.txt", "unicode untracked name\n");
        var said = Edit(r, tr);
        Assert.NotNull(said);
        Assert.Contains("theirs/renamed with spaces.txt", said);
        Assert.Contains("new é file.txt", said);
        Assert.DoesNotContain("old_place", said);
    }

    [Fact]
    public void ConcurrentFirstEditsClaimTheCheckExactlyOnce()
    {
        var (r, _, _) = EditFixture();
        var store = Store();
        var wins = 0;
        Parallel.For(0, 8, _ => { if (CommitScopeGuard.FirstEdit("racing-session", r, store)) Interlocked.Increment(ref wins); });
        Assert.Equal(1, wins);
        // the Python's lock is a FOLDER of the same name: while it is held, this port claims nothing
        var key = Path.GetFileNameWithoutExtension(Directory.GetFiles(store.Directory!, "*.json").Single());
        File.Delete(Path.Combine(store.Directory!, key + ".json"));
        Directory.CreateDirectory(Path.Combine(store.Directory!, key + ".lock"));
        Assert.False(CommitScopeGuard.FirstEdit("racing-session", r, store));
    }

    // ---- D9 W11 (F6.4: 22654, 23464, 23465, 23467): a helper's own merge, on a real pending merge ----------------------------

    /// <summary>A repo with a branch `feature` that adds in/x.cs, changes shared/notes.md and deletes theirs/old_place.txt, and
    /// a main-line commit to mine/a.py; then `git merge --no-ff --no-commit feature` is left pending.</summary>
    private string PendingMerge(bool conflict = false)
    {
        var r = FreshRepo();
        var hooks = $"core.hooksPath={r}/.git/empty-hooks";
        Sh(r, "switch", "-q", "-c", "feature");
        Directory.CreateDirectory($"{r}/in");
        File.WriteAllText($"{r}/in/x.cs", "incoming\n");
        File.WriteAllText($"{r}/shared/notes.md", conflict ? "theirs\n" : "v1\nmore\n");
        Sh(r, "rm", "-q", "theirs/old_place.txt");
        Sh(r, "add", "-A");
        Sh(r, "-c", hooks, "commit", "-q", "-m", "feature");
        Sh(r, "switch", "-q", "-");
        File.WriteAllText($"{r}/mine/a.py", "main-line\n");
        if (conflict) File.WriteAllText($"{r}/shared/notes.md", "ours\n");
        Sh(r, "add", "-A");
        Sh(r, "-c", hooks, "commit", "-q", "-m", "main line");
        var m = Git.Exec(r, TimeSpan.FromSeconds(60), "-c", hooks, "merge", "--no-ff", "--no-commit", "feature");
        Assert.True(m.ExitCode is 0 or 1, m.Stderr);
        return r;
    }

    private string HelperWho(string repo, string agent, params string[] commands)
    {
        var project = Project();
        var main = WriteCalls($"{project}/lead.jsonl", new (string, object)[] { ("Agent", new { prompt = "merge it" }) });
        WriteCalls($"{project}/lead/subagents/agent-{agent}.jsonl", commands.Select(c => ("Bash", (object)new { command = c })), sidechain: true);
        return main;
    }

    [Fact]
    public void D9_AHelpersOwnPendingMerge_CommitsItsIncomingFiles()
    {
        var r = PendingMerge();
        var main = HelperWho(r, "a6f35586", $"cd \"{r}\" && git merge --no-ff --no-commit feature");
        // MustAllow (23465's shape): the bare commit of the merge - added, changed and deleted entries all match the merge tree
        Assert.Null(Judge($"cd \"{r}\"; git commit -q -F C:/x/msg-m4.txt", r, main, agent: "a6f35586", session: "lead"));
        // the merge named by its sha prefix counts too
        var sha = Git.Run(r, TimeSpan.FromSeconds(30), "rev-parse", "feature")!.Trim();
        Assert.Null(Judge($"cd \"{r}\"; git commit -q -m m", r, HelperWho(r, "a1", $"git merge --no-commit {sha[..12]}"), agent: "a1", session: "lead"));
    }

    [Fact]
    public void D9_AMergesFiles_AreNotAPass_ForAnythingElse()
    {
        var r = PendingMerge();
        var main = HelperWho(r, "a6f35586", $"cd \"{r}\" && git merge --no-ff --no-commit feature");
        // MustRefuse: the same commit with another session's staged file - only that file is named in the refusal
        Directory.CreateDirectory($"{r}/other");
        File.WriteAllText($"{r}/other/OtherSession.cs", "theirs\n");
        Sh(r, "add", "other/OtherSession.cs");
        var refusal = Judge($"cd \"{r}\"; git commit -q -F C:/x/msg-m4.txt", r, main, agent: "a6f35586", session: "lead");
        Assert.NotNull(refusal);
        Assert.Contains("1 of 4 carried path(s)", refusal!.Reason);   // in/x.cs, shared/notes.md, the delete, and theirs
        Assert.Contains("other/OtherSession.cs", refusal.Reason);
        Sh(r, "rm", "-q", "--cached", "other/OtherSession.cs");
        // review 7160: a name git prints quoted (non-ASCII) is not read as the merge's deletion
        File.WriteAllText($"{r}/other/Café.cs", "theirs\n");
        Sh(r, "add", "other/Café.cs");
        Assert.NotNull(Judge($"cd \"{r}\"; git commit -q -m m", r, main, agent: "a6f35586", session: "lead"));
        Sh(r, "rm", "-q", "--cached", "other/Café.cs");
        // an incoming file changed after the merge (another session's edit staged over it) is not the merge's entry
        File.WriteAllText($"{r}/in/x.cs", "someone else\n");
        Sh(r, "add", "in/x.cs");
        Assert.Contains("in/x.cs", Judge($"cd \"{r}\"; git commit -q -m m", r, main, agent: "a6f35586", session: "lead")!.Reason);
        Sh(r, "checkout", "MERGE_HEAD", "--", "in/x.cs");
        Assert.Null(Judge($"cd \"{r}\"; git commit -q -m m", r, main, agent: "a6f35586", session: "lead"));
        // review 7133: `commit -a` (or a pathspec) takes the WORKING TREE - another session's unstaged edit of a tracked file, or of an
        // incoming file, is not the merge's entry; a plain commit (the index only) of the same state still passes
        File.WriteAllText($"{r}/mine/b.py", "another session's edit\n");
        var am = Judge($"cd \"{r}\"; git commit -q -am m", r, main, agent: "a6f35586", session: "lead");
        Assert.NotNull(am);
        Assert.Contains("mine/b.py", am!.Reason);
        Assert.Null(Judge($"cd \"{r}\"; git commit -q -m m", r, main, agent: "a6f35586", session: "lead"));
        Sh(r, "checkout", "--", "mine/b.py");
        File.WriteAllText($"{r}/in/x.cs", "edited after the merge\n");
        Assert.Contains("in/x.cs", Judge($"cd \"{r}\"; git commit -q -am m", r, main, agent: "a6f35586", session: "lead")!.Reason);
        Assert.Contains("in/x.cs", Judge($"cd \"{r}\"; git commit -q -m m -- in/x.cs", r, main, agent: "a6f35586", session: "lead")!.Reason);
        Sh(r, "checkout", "--", "in/x.cs");
        // no merge call of this helper's own (the lead's or another helper's merge): refused as before
        Assert.NotNull(Judge($"cd \"{r}\"; git commit -q -m m", r, HelperWho(r, "a2", "git status", "git merge-base --is-ancestor feature HEAD", "git log --merge feature"), agent: "a2", session: "lead"));
        // a merge call naming another ref
        Sh(r, "branch", "other-ref", "HEAD");
        Assert.NotNull(Judge($"cd \"{r}\"; git commit -q -m m", r, HelperWho(r, "a3", "git merge --no-commit other-ref"), agent: "a3", session: "lead"));
        // an aborted merge is no evidence
        Assert.NotNull(Judge($"cd \"{r}\"; git commit -q -m m", r, HelperWho(r, "a4", "git merge --abort feature"), agent: "a4", session: "lead"));
    }

    [Fact]
    public void D9_AConflictResolution_StillNeedsNaming()
    {
        var r = PendingMerge(conflict: true);
        File.WriteAllText($"{r}/shared/notes.md", "resolved\n");
        Sh(r, "add", "shared/notes.md");
        var bare = HelperWho(r, "a5", $"cd \"{r}\" && git merge --no-ff --no-commit feature");
        var refusal = Judge($"cd \"{r}\"; git commit -q -m m", r, bare, agent: "a5", session: "lead");
        Assert.NotNull(refusal);
        Assert.Contains("1 of 3 carried path(s)", refusal!.Reason);   // the resolved file only; in/x.cs and the delete pass
        Assert.Null(Judge($"cd \"{r}\"; git commit -q -m m", r,
            HelperWho(r, "a6", $"cd \"{r}\" && git merge --no-ff --no-commit feature", "git add shared/notes.md"), agent: "a6", session: "lead"));
    }
}
