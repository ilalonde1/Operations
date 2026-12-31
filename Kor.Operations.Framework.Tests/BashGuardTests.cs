using System.Text.Json.Nodes;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// The three commands of <see cref="BashGuard"/>: a walk of the share, a discard, a hard reset.
/// COVERS: every judged refusal of the walk rule since 21 Nov - full commands recovered from the sessions' transcripts
/// (Fixtures/bash-guard/judged.jsonl); a right one refuses and a wrong one allows unless listed below with its reason; the Python
/// guard's CASES on git and walks (Fixtures/bash-guard/python-cases.jsonl); the discard and the hard reset on built fixtures - a
/// temporary git repo and a fake transcript.
/// DOES NOT: run Claude Code (the hook JSON round trip is the replay's, job #76).
/// SAME-CLASS FAULT IT WOULD MISS: a rule that is right on every recorded command but wrong on a shape nobody ran since 21 Nov.
/// </summary>
public sealed class BashGuardTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "kor-bash-guard-" + Guid.NewGuid().ToString("N")[..8]);

    public BashGuardTests() => Directory.CreateDirectory(_tmp);

    public void Dispose()
    {
        try { Directory.Delete(_tmp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static BashGuard.Context Ctx(string? cwd = null, string? transcript = null) => new(cwd, "s1", transcript);

    private static BashGuard.Refusal? D(string tool, string cmd, BashGuard.Context? ctx = null) => BashGuard.Decide(tool, cmd, ctx ?? Ctx());

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "bash-guard", name);

    // ---- every judged refusal of the walk rule since 21 Nov ------------------------------------------------------------------

    /// <summary>Judged wrong, still refused: what the narrowing cannot tell apart (each named in its rule's summary).</summary>
    private static readonly Dictionary<int, string> KeptWrong = new()
    {
        [11811] = "find -type f over a 3-level demos folder: as shallow as 16898's runner folder (right); size is not known",
    };

    public static IEnumerable<object[]> Judged() =>
        File.ReadLines(Fixture("judged.jsonl")).Select(l => JsonNode.Parse(l)!.AsObject())
            .Select(o => new object[] { (int)o["id"]!, o["judgement"]!.ToString(), o["rule"]!.ToString(), o["tool"]!.ToString(), o["command"]!.ToString() });

    [Theory]
    [MemberData(nameof(Judged))]
    public void EveryJudgedRefusalLandsAsJudged(int id, string judgement, string rule, string tool, string command)
    {
        var r = D(tool, command);
        var refuse = judgement == "right" || KeptWrong.ContainsKey(id);
        Assert.True(refuse == (r is not null), $"#{id} [{judgement}] {rule}: {(r is null ? "allowed" : "refused: " + r.Rule)}");
    }

    [Fact]
    public void TheFixtureHoldsEveryJudgedRowOfTheWalkRule()
    {
        var rows = Judged().ToList();
        Assert.Equal(28, rows.Count);
        Assert.Equal(9, rows.Count(r => (string)r[1] == "right"));
    }

    // ---- the Python guard's own CASES table ------------------------------------------------------------------------------

    public static IEnumerable<object[]> PythonCases() =>
        File.ReadLines(Fixture("python-cases.jsonl")).Select(l => JsonNode.Parse(l)!.AsObject())
            .Select(o => new object[] { (int)o["line"]!, o["command"]!.ToString(), o["python"]!.ToString() });

    [Theory]
    [MemberData(nameof(PythonCases))]
    public void ThePythonCasesAgree(int line, string command, string python)
    {
        var tool = System.Text.RegularExpressions.Regex.IsMatch(command, @"\$\w+\s*=|Get-|Select-Object|\$LASTEXITCODE") ? "PowerShell" : "Bash";
        var r = D(tool, command);
        Assert.True(python == (r is null ? "allow" : "deny"), $"line {line}: python {python}, C# {(r is null ? "allow" : "deny " + r.Rule)}: {command}");
    }

    // ---- share walks ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Bash", "find //KOR-210/C$/Temp/kor-runner/sets/x/out -iname '*.LOG'")]                     // big tree, deep
    [InlineData("Bash", "find \"//KOR-302N/C$/Users/\" -maxdepth 6 -iname '*Drafter*'")]
    [InlineData("Bash", "du -sh //KOR-210/C\\$/Temp/kor-runner/sets/31097/out")]
    [InlineData("PowerShell", "Get-ChildItem '\\\\Kor-fs01\\E$\\IT\\archive' -Recurse -Filter x.txt")]
    [InlineData("PowerShell", "foreach($y in 2024..2027){ Get-ChildItem \"\\\\Kor-fs01\\Drafting\\KOR-Deploy\\current\\$y\" -Recurse -File }")]
    [InlineData("Bash", "pwsh -NoProfile -Command \"Get-ChildItem -Recurse \\\\Kor-fs01\\IT\"")]
    public void AnUnboundedWalkOfABigOrShallowTreeIsRefused(string tool, string cmd) => Assert.NotNull(D(tool, cmd));

    [Theory]
    [InlineData("Bash", "find \"//KOR-FS01/test-results$\" -maxdepth 3 -name '*e755*'")]
    [InlineData("Bash", "find //KOR-FS01/E\\$/IT/archive/2026-12-01/port-inventory-traces -type f | wc -l")]   // 5 deep
    [InlineData("PowerShell", "Get-ChildItem -Recurse '\\\\Kor-fs01\\Drafting\\Dev\\Drafter-work\\30816\\handoff-v2'")]
    [InlineData("Bash", "ls //KOR-FS01/E\\$/IT/archive/")]                                                        // one folder
    [InlineData("Bash", "find . -iname '*.json'")]                                                                 // local
    [InlineData("Bash", "git commit -m \"find //Kor-fs01/IT -type f\"")]                                           // a mention
    [InlineData("PowerShell", "Get-ChildItem '\\\\Kor-fs01\\IT' -Depth 2 -Recurse")]
    public void ABoundedOrDeepOrLocalWalkPasses(string tool, string cmd) => Assert.Null(D(tool, cmd));

    // ---- discard and hard reset: a real git repo and a fake transcript --------------------------------------------------

    private string Repo(bool worktree = false)
    {
        var repo = Path.Combine(_tmp, worktree ? "wt" : "main");
        Directory.CreateDirectory(repo);
        if (worktree) File.WriteAllText(Path.Combine(repo, ".git"), "gitdir: C:/elsewhere/.git/worktrees/wt");
        else Directory.CreateDirectory(Path.Combine(repo, ".git"));
        return repo;
    }

    private string Transcript(params (string Name, string Field, string Value)[] uses)
    {
        var path = Path.Combine(_tmp, "t.jsonl");
        File.WriteAllLines(path, uses.Select((u, i) => new JsonObject
        {
            ["type"] = "assistant",
            ["message"] = new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "tool_use", ["id"] = $"toolu_{i}", ["name"] = u.Name, ["input"] = new JsonObject { [u.Field] = u.Value } }) },
        }.ToJsonString()));
        return path;
    }

    [Fact]
    public void ADiscardOfAPathNotTheSessionsOwnInASharedCheckoutIsRefused()
    {
        var repo = Repo();
        var cmd = $"cd \"{repo.Replace('\\', '/')}\" && git checkout -- jobs/31218/levels.csv && git status --short";
        var t = Transcript(("Edit", "file_path", Path.Combine(repo, "src", "Other.cs")), ("Bash", "command", cmd));
        Assert.NotNull(D("Bash", cmd, Ctx(transcript: t)));                                                 // 16116's shape
        Assert.NotNull(D("Bash", cmd, Ctx(transcript: null)));                                              // no transcript: nothing is own
    }

    [Fact]
    public void ADiscardOfTheSessionsOwnEditsOrInAWorktreeOrAfterASavePasses()
    {
        var repo = Repo();
        var r = repo.Replace('\\', '/');
        var own = $"cd \"{r}\" && git checkout -- src/Geometry.cs && git status --short";
        Assert.Null(D("Bash", own, Ctx(transcript: Transcript(("Edit", "file_path", Path.Combine(repo, "src", "Geometry.cs")), ("Bash", "command", own)))));
        var sed = $"cd \"{r}\" && git checkout -- src/Sheet.cs";
        Assert.Null(D("Bash", sed, Ctx(transcript: Transcript(("Bash", "command", "sed -i 's/a/b/' src/Sheet.cs"), ("Bash", "command", sed)))));
        // an edit AFTER this call does not count
        Assert.NotNull(D("Bash", sed, Ctx(transcript: Transcript(("Bash", "command", sed), ("Bash", "command", "sed -i 's/a/b/' src/Sheet.cs")))));
        var wt = Repo(worktree: true).Replace('\\', '/');
        Assert.Null(D("Bash", $"cd \"{wt}\" && git checkout -- a.cs", Ctx()));                                // a worktree
        Assert.Null(D("Bash", $"cd \"{r}\" && git diff > \"C:/x/r1.patch\" && git checkout -- a.cs", Ctx()));   // 15337: whole-tree save
        Assert.Null(D("Bash", $"cd \"{r}\" && git stash push -- a.cs && git checkout -- a.cs", Ctx()));
        Assert.Null(D("Bash", $"cd \"{r}\" && cp a.cs /tmp/a.cs && git checkout -- a.cs", Ctx()));
        Assert.Null(D("Bash", $"cd \"{r}\" && cat >> x.txt <<EOF\nthen git checkout -- a.cs\nEOF", Ctx()));       // 16425's heredoc
        Assert.Null(D("Bash", "git commit -m \"never git checkout -- a.cs\"", Ctx(cwd: repo)));
        // Python's save-first rule: a save of OTHER paths does not cover this one
        Assert.NotNull(D("Bash", $"cd \"{r}\" && cp tools/xa.py /tmp/ && git checkout -- a.py", Ctx()));
    }

    [Fact]
    public void AHardResetPassesOnlyInACleanOrGoneAgentWorktree()
    {
        var gone = Path.Combine(_tmp, ".claude", "worktrees", "agent-a68ebed9935b3bd11").Replace('\\', '/');
        Assert.Null(D("Bash", $"cd \"{gone}\" && git reset --hard develop && git log --oneline -1", Ctx()));      // 11748's shape
        var repo = Repo().Replace('\\', '/');
        Assert.NotNull(D("Bash", $"cd \"{repo}\" && git reset --hard origin/develop", Ctx()));
        Assert.NotNull(D("Bash", "git clean -fdx", Ctx(cwd: repo)));
        Assert.Null(D("Bash", "node ctx.js unj.txt bash \"git reset --hard\" 3 260", Ctx()));                      // 18446
    }

    // ---- D9 W15 (D9B-FIX-LIST; Codex response 5 F5.3-F5.6), on real git -------------------------------------------------------

    private static void G(string dir, params string[] args)
    {
        var r = Git.Exec(dir, TimeSpan.FromSeconds(60), args);
        Assert.True(r.Ok, $"git {string.Join(' ', args)}: {r.Stderr}");
    }

    /// <summary>A real main checkout (a.txt, b.txt committed) and a real linked worktree of it, named like the fin-* worktrees.</summary>
    private (string Main, string Worktree) RealRepoAndWorktree()
    {
        var main = Path.Combine(_tmp, "Operations").Replace('\\', '/');
        Directory.CreateDirectory(main);
        G(main, "init", "-q");
        G(main, "config", "user.email", "t@example.invalid");
        G(main, "config", "user.name", "t");
        File.WriteAllText($"{main}/a.txt", "a\n");
        File.WriteAllText($"{main}/b.txt", "b\n");
        G(main, "add", "-A");
        G(main, "-c", "core.hooksPath=nul", "commit", "-q", "-m", "base");
        var wt = $"{main}-fin-audit";
        G(main, "worktree", "add", "-q", "-b", "fin-audit", wt);
        return (main, wt);
    }

    [Fact]
    public void D9_AHardResetPasses_InACleanLinkedWorktree_OrOneTheCommandMakes()
    {
        var (main, wt) = RealRepoAndWorktree();
        // MustAllow, the four shapes: 21371/22768 cd into a named worktree; 23220 cd "$W"; git -C; 22338 a worktree made here
        Assert.Null(D("Bash", $"cd \"{wt}\" && OLD=$(git rev-parse HEAD) && git reset -q --hard HEAD", Ctx()));
        Assert.Null(D("Bash", $"S=C:/x; W=\"{wt}\"; cd \"$W\"; git reset -q --hard HEAD~0; git log --oneline -1 | cat", Ctx()));
        Assert.Null(D("Bash", $"git -C \"{wt}\" reset --hard HEAD", Ctx()));
        // 22338 (a worktree the same command makes, then a relative cd): KEPT refused since review 7178 - not safe lexically
        Assert.NotNull(D("Bash", $"cd \"{main}\" && git worktree add --detach \"../Operations-fin-fix22e-scratch\" HEAD 2>&1 | tail -1; cd ../Operations-fin-fix22e-scratch && git reset -q --hard HEAD", Ctx()));
        // MustRefuse: the main checkout however clean, a dirty worktree, a missing folder no step makes, a literal $W of the main
        Assert.NotNull(D("Bash", $"cd \"{main}\" && git reset -q --hard HEAD", Ctx()));
        Assert.NotNull(D("Bash", $"W=\"{main}\"; cd \"$W\"; git reset -q --hard HEAD", Ctx()));
        // review 7120: a cd that does not persist to the reset (a subshell, $( ), popd) does not move it out of the main checkout
        Assert.NotNull(D("Bash", $"(cd \"{wt}\" && git status); git reset --hard HEAD", Ctx(cwd: main)));
        Assert.NotNull(D("Bash", $"x=$(cd \"{wt}\" && pwd); git reset --hard HEAD", Ctx(cwd: main)));
        Assert.NotNull(D("Bash", $"pushd \"{wt}\"; git status; popd; git reset --hard HEAD", Ctx(cwd: main)));
        Assert.NotNull(D("Bash", $"cd \"{wt}\"; cd; git reset --hard HEAD", Ctx(cwd: main)));
        // review 7133: the cd must be reached unconditionally - a statement of its own at the top level
        Assert.NotNull(D("Bash", $"git fetch fs01 && cd \"{wt}\"; git reset --hard HEAD", Ctx(cwd: main)));
        Assert.NotNull(D("Bash", $"if test -d x; then cd \"{wt}\"; fi; git reset --hard HEAD", Ctx(cwd: main)));
        Assert.NotNull(D("Bash", $"cd \"{wt}\" & git reset --hard HEAD", Ctx(cwd: main)));
        Assert.NotNull(D("Bash", $"cd \"{wt}\" | cat; git reset --hard HEAD", Ctx(cwd: main)));
        Assert.NotNull(D("Bash", $"false || cd \"{wt}\"; git reset --hard HEAD", Ctx(cwd: main)));
        // conservative by design: a reset inside the subshell with its cd is refused too (the cd is not a top-level statement)
        Assert.NotNull(D("Bash", $"(cd \"{wt}\" && git reset -q --hard HEAD); git status", Ctx(cwd: main)));
        // the shapes that pass stay passing: a rooted git -C after any cd, a top-level cd joined by ;
        Assert.Null(D("Bash", $"git fetch fs01 && cd /tmp; git -C \"{wt}\" reset --hard HEAD", Ctx(cwd: main)));
        Assert.Null(D("Bash", $"S=1; cd \"{wt}\"; git log -1; git reset -q --hard HEAD", Ctx(cwd: main)));
        // review 7108: a literal $W overwritten at run time is unknown, not the literal
        Assert.NotNull(D("Bash", $"cd \"{main}\"; W=\"{wt}\"; W=$(git rev-parse --show-toplevel); cd \"$W\"; git reset -q --hard HEAD", Ctx()));
        Assert.NotNull(D("Bash", $"cd \"{main}-nothing\" && git reset -q --hard HEAD", Ctx()));
        File.WriteAllText($"{wt}/a.txt", "uncommitted\n");
        Assert.NotNull(D("Bash", $"cd \"{wt}\" && git reset -q --hard HEAD", Ctx()));
        Assert.NotNull(D("Bash", "git clean -fdx", Ctx(cwd: main)));
        // review 7053: a git clean is not a reset - in a clean linked worktree it would still delete ignored files
        G(wt, "checkout", "--", "a.txt");
        Assert.Null(D("Bash", $"cd \"{wt}\" && git reset -q --hard HEAD", Ctx()));
        Assert.NotNull(D("Bash", $"cd \"{wt}\" && git clean -fdx", Ctx()));
        Assert.NotNull(D("Bash", $"cd \"{main}\" && git worktree add --detach ../x-new HEAD; cd ../x-new && git clean -fdx", Ctx()));
        // review 7082: a failed add or cd joined by ';' would leave the reset in the main checkout
        Assert.NotNull(D("Bash", $"cd \"{main}\" && git worktree add --detach ../x-new HEAD; cd ../x-new; git reset --hard HEAD", Ctx()));
        Assert.NotNull(D("Bash", $"cd \"{main}\" && git worktree add --detach ../x-new HEAD; cd ../x-new && git log -1; git reset --hard HEAD", Ctx()));
        Assert.NotNull(D("Bash", $"cd \"{main}\" && git worktree add --detach ../x-new HEAD; cd ../x-new && for c in a b; do echo $c; done; git reset --hard HEAD", Ctx()));
        // a worktree-add then cd (22338's shapes): refused since review 7178, also inside an if
        Assert.NotNull(D("Bash", $"cd \"{main}\" && git worktree add --detach ../x-new HEAD; cd ../x-new && if true; then git log -1; git reset -q --hard HEAD; fi", Ctx()));
        // review 7178: a relative cd inheriting one that did not persist, a cd inside a multi-line brace group, a /tmp worktree
        Assert.NotNull(D("Bash", $"(cd \"{wt}\" && git status); cd tools; git reset --hard HEAD", Ctx(cwd: main)));
        Assert.NotNull(D("Bash", $"test -d x && {{\ncd \"{wt}\"\n}}\ngit reset --hard HEAD", Ctx(cwd: main)));
        Assert.NotNull(D("Bash", "git worktree add /tmp/wt HEAD; cd /tmp/wt && git reset --hard HEAD", Ctx(cwd: main)));
        Assert.NotNull(D("Bash", $"cd \"{wt}\"; cd sub; git reset --hard HEAD", Ctx(cwd: main)));   // two cds: not the grammar
        // review 7202: Push-Location is a folder change; a -C held in a variable a loop can rebind
        Assert.NotNull(D("PowerShell", $"Set-Location '{wt}'; Push-Location '{main}'; git reset --hard HEAD", Ctx(cwd: main)));
        Assert.NotNull(D("Bash", $"W=\"{wt}\"; git -C \"$W\" log -1; for W in \"{main}\"; do git -C \"$W\" reset --hard HEAD; done", Ctx(cwd: main)));
        Assert.Null(D("PowerShell", $"Set-Location '{wt}'; git reset --hard HEAD", Ctx(cwd: main)));
    }

    [Fact]
    public void D9_ARestoreOfDeletedTrackedFiles_LosesNothing_AndPasses()
    {
        var (main, _) = RealRepoAndWorktree();
        File.Delete($"{main}/a.txt");
        // MustAllow: 20803 as called (a loop fed by the deleted list), and the literal path
        Assert.Null(D("Bash", $"O=\"{main}\"; git -C \"$O\" status --porcelain | grep '^ D' ; git -C \"$O\" status --porcelain | grep '^ D' | cut -c4- | while IFS= read -r f; do git -C \"$O\" checkout -- \"$f\" && echo \"restored $f\"; done; echo \"---\"; git -C \"$O\" status --porcelain", Ctx()));
        Assert.Null(D("Bash", $"cd \"{main}\" && git checkout -- a.txt", Ctx()));
        // MustRefuse kept: 20790 (an existing, edited file), a loop over a list that is not only deletions, a deleted file with a
        // staged change, an untracked name
        File.WriteAllText($"{main}/b.txt", "edited\n");
        Assert.NotNull(D("Bash", $"cd \"{main}\" && f=b.txt; git checkout -- $f", Ctx()));
        Assert.NotNull(D("Bash", $"cd \"{main}\" && git checkout -- a.txt b.txt", Ctx()));
        Assert.NotNull(D("Bash", $"O=\"{main}\"; git -C \"$O\" status --porcelain | cut -c4- | while IFS= read -r f; do git -C \"$O\" checkout -- \"$f\"; done", Ctx()));
        // review 7053: the opposite list, and a harmless listing vouching for another pipeline across a ';'
        Assert.NotNull(D("Bash", $"O=\"{main}\"; git -C \"$O\" status --porcelain | grep -v '^ D' | cut -c4- | while IFS= read -r f; do git -C \"$O\" checkout -- \"$f\"; done", Ctx()));
        Assert.NotNull(D("Bash", $"O=\"{main}\"; git -C \"$O\" status --porcelain | grep '^ D'; git -C \"$O\" status --porcelain | cut -c4- | while read -r f; do git -C \"$O\" checkout -- \"$f\"; done", Ctx()));
        Assert.NotNull(D("Bash", $"O=\"{main}\"; git -C \"$O\" status --porcelain | grep '^ D' | sed s/a/b/ | while read -r f; do git -C \"$O\" checkout -- \"$f\"; done", Ctx()));
        // review 7237: the discard's worktree pass reads no variable (a subshell or a loop can rebind it), and a loop body may
        // rebind nothing
        File.WriteAllText($"{main}/b.txt", "another session's edit\n");
        Assert.NotNull(D("Bash", $"W=\"{main}-fin-audit\"; (cd \"$W\" && git status); git checkout -- b.txt", Ctx(cwd: main)));
        Assert.NotNull(D("Bash", $"W=\"{main}-fin-audit\"; for W in \"{main}\"; do git -C \"$W\" checkout -- b.txt; done", Ctx(cwd: main)));
        Assert.NotNull(D("Bash", $"O=\"{main}-fin-audit\"; git -C \"$O\" status --porcelain | grep '^ D' | cut -c4- | while read -r f; do O=\"{main}\"; git -C \"$O\" checkout -- \"$f\"; done", Ctx(cwd: main)));
        // review 7202: pathspec magic is not a file name (`:/` is every tracked file)
        Assert.NotNull(D("Bash", $"cd \"{main}\" && git checkout -- :/", Ctx()));
        Assert.NotNull(D("Bash", $"cd \"{main}\" && git checkout -- ':(glob)**'", Ctx()));
        // review 7178: the list and the restore must be the same checkout (same -C text, no cd anywhere)
        var (_, wt2) = (main, $"{main}-fin-audit");
        Assert.NotNull(D("Bash", $"git -C \"{wt2}\" status --porcelain | grep '^ D' | cut -c4- | while read -r f; do git -C \"{main}\" checkout -- \"$f\"; done", Ctx()));
        Assert.NotNull(D("Bash", $"O=\"{main}\"; git -C \"$O\" status --porcelain | grep '^ D' | cut -c4- | while read -r f; do cd /tmp; git -C \"$O\" checkout -- \"$f\"; done", Ctx()));
        // review 7108: a deleted-list loop earlier in the command does not vouch for a checkout in a later loop, or after done
        Assert.NotNull(D("Bash", $"O=\"{main}\"; git -C \"$O\" status --porcelain | grep '^ D' | cut -c4- | while read -r f; do git -C \"$O\" checkout -- \"$f\"; done; git -C \"$O\" status --porcelain | grep '^ M' | cut -c4- | while read -r f; do git -C \"$O\" checkout -- \"$f\"; done", Ctx()));
        Assert.NotNull(D("Bash", $"O=\"{main}\"; git -C \"$O\" status --porcelain | grep '^ D' | cut -c4- | while read -r f; do echo $f; done; git -C \"$O\" checkout -- \"$f\"", Ctx()));
        Assert.NotNull(D("Bash", $"O=\"{main}\"; git -C \"$O\" status --porcelain | grep '^ D' | cut -c4- | while read -r f; do f=b.txt; git -C \"$O\" checkout -- \"$f\"; done", Ctx()));
        File.WriteAllText($"{main}/a.txt", "staged\n");
        G(main, "add", "a.txt");
        File.Delete($"{main}/a.txt");
        Assert.NotNull(D("Bash", $"cd \"{main}\" && git checkout -- a.txt", Ctx()));
        Assert.NotNull(D("Bash", $"cd \"{main}\" && git checkout -- never.txt", Ctx()));
    }

    // ---- /tmp in a Git Bash path (CommandSegments, which the discard and reset rules read) ----

    [Fact]
    public void GitBashTmpIsReadThroughItsOwnMountTable()
    {
        const string root = @"C:\Program Files\Git", ut = @"C:\Users\u\AppData\Local\Temp\";
        Assert.Equal(ut, CommandSegments.TmpFromFstab("none / cygdrive binary,posix=0,noacl,user 0 0\nnone /tmp usertemp binary,posix=0,noacl 0 0\n", root, ut));
        Assert.Equal("D:/scratch", CommandSegments.TmpFromFstab("D:/scratch /tmp ntfs binary 0 0", root, ut));
        Assert.Equal(Path.Combine(root, "tmp"), CommandSegments.TmpFromFstab("# none /tmp usertemp\n", root, ut));
        Assert.Null(CommandSegments.TmpFromFstab("//server/share /tmp smbfs binary 0 0", root, ut));
        // this workstation has Git for Windows (cygpath -w /tmp = the user's TEMP, read 26 Dec)
        var tmp = CommandSegments.GitBashTmp();
        Assert.NotNull(tmp);
        Assert.Equal(Path.GetFullPath(Path.Combine(tmp!, "x.ps1")), CommandSegments.ResolvePath("/tmp/x.ps1", _tmp, Shell.Bash));
        Assert.Equal(Path.GetFullPath(tmp!.TrimEnd('\\') + "\\"), CommandSegments.ResolvePath("/tmp", _tmp, Shell.Bash));
        // no shell (a file tool's path) and PowerShell: the drive's \tmp, unchanged
        Assert.Equal(Path.GetFullPath("/tmp/x.ps1"), CommandSegments.ResolvePath("/tmp/x.ps1", _tmp));
        Assert.Equal(Path.GetFullPath("/tmp/x.ps1"), CommandSegments.ResolvePath("/tmp/x.ps1", _tmp, Shell.PowerShell));
        Assert.Equal(Path.GetFullPath("/tmpx/a"), CommandSegments.ResolvePath("/tmpx/a", _tmp, Shell.Bash));
    }
}
