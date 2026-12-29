using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Enroll;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// No new Python anywhere in an enrolled checkout unless Ian's latest message carries the words. Runs against
/// a throwaway checkout (a folder named KOR.Drafter holding .git and tools/existing.py), never the real one, which a live job
/// is using. The logged row is on live KorStandards in a rolled-back transaction.
/// Covers: Write, Edit, MultiEdit; redirect, tee, cp, mv, git mv, New-Item, Set-Content, Out-File, Copy-Item, a cp into the
/// folder, a sub-shell, a script the command runs, a relative path after cd; what passes; the lift; the fail-open; the row.
/// Also covers enrolled scope, real linked worktrees, non-repos, target-based logging and the compiled CLI's hook seam.
/// Row 9647 (Ian 3 Dec): the scratchpad, plain-folder, personal-repo and outside-checkout PASSES are deliberately reversed into
/// widened refusals (a new .py anywhere, a new scratch/temp .ps1, inline python -c / - / heredoc / pipe), with the brief's
/// must-refuse and must-allow cases and the hook's WARN/REFUSE switch on a rolled-back board. DrafterPythonReplay (below) is
/// the 7-day transcript dry run.
/// Does NOT cover: Claude Code applying the deny, installation, or programs generating Python files internally.
/// Same-class miss: python generator.py can create another .py without naming it in a parsed creation command.
/// </summary>
[Collection(LiveDb.Name)]
public sealed class DrafterPythonGuardTests : IDisposable
{
    private readonly string _root;
    private readonly string _repo;
    private string Tools => _repo.Replace('\\', '/') + "/tools";

    public DrafterPythonGuardTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"zz-py-{Guid.NewGuid():N}");
        _repo = Path.Combine(_root, "KOR.Drafter");
        Directory.CreateDirectory(Path.Combine(_repo, ".git"));
        Directory.CreateDirectory(Path.Combine(_repo, "tools", "sub"));
        File.WriteAllText(Path.Combine(_repo, "tools", "existing.py"), "# here\n");
        File.WriteAllText(Path.Combine(_repo, "seed.py"), "# here\n");
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private DrafterPythonGuard.Refusal? D(string tool, string input, string? cwd = null, string? scratch = null, string? sessionModule = null) =>
        DrafterPythonGuard.Decide(tool, input, cwd ?? _root, scratch, sessionModule);

    [Theory]
    [InlineData("Write")]
    [InlineData("Edit")]       // an Edit with an empty old_string creates a file
    [InlineData("MultiEdit")]
    public void AFileToolCreatingANewPyUnderToolsIsRefused(string tool)
    {
        Assert.NotNull(D(tool, Tools + "/new_tool.py"));
        Assert.NotNull(D(tool, Tools + "/sub/new_tool.py"));
        Assert.NotNull(D(tool, Tools + "/newfolder/new_tool.py"));
        Assert.NotNull(D(tool, Tools.Replace('/', '\\') + "\\new_tool.py"));
        Assert.NotNull(D(tool, "tools/new_tool.py", _repo));
    }

    [Theory]
    [InlineData("Write", "{T}/existing.py")]            // a Write replacing an existing file
    [InlineData("Edit", "{T}/existing.py")]
    [InlineData("Write", "{T}/notes.txt")]
    [InlineData("Write", "{T}/new_tool.pyc")]
    [InlineData("Write", "{T}/new_tool.cs")]
    public void AFileToolThatIsNotANewToolPasses(string tool, string path) =>
        Assert.Null(D(tool, path.Replace("{T}", Tools)));

    // ROW 9647 REVERSED: a new .py outside every enrolled checkout used to PASS here; it is refused now, as a widened refusal.
    [Fact]
    public void ANewPythonFileOutsideEnrolledCheckoutsIsAWidenedRefusal()
    {
        var r = D("Write", "C:/elsewhere/tools/new_tool.py", sessionModule: "Framework");
        Assert.NotNull(r);
        Assert.True(r!.Widened);
        Assert.Equal(DrafterPythonGuard.Kind.AnyPython, r.Kind);
        Assert.Equal("Framework", r.Module);   // no checkout at the cwd (_root): the session's --module
    }

    [Fact]
    public void ANewPythonFileAtTheRepoRootIsRefused() =>
        Assert.NotNull(D("Write", Tools + "/../newscript.py"));

    public static IEnumerable<object[]> EnrolledRepos => EnrollCheck.Repos.Select(r => new object[] { r.Module });

    private string Checkout(string name)
    {
        var repo = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        Assert.NotNull(Git.Run(repo, "init", "-q"));
        Directory.CreateDirectory(Path.Combine(repo, "tools"));
        File.WriteAllText(Path.Combine(repo, "tools", "existing.py"), "# existing\n");
        return repo;
    }

    [Theory]
    [MemberData(nameof(EnrolledRepos))]
    public void ANewPythonFileAnywhereInEachEnrolledRepoIsRefused(string module)
    {
        var repo = Checkout(module);
        Assert.NotNull(D("Write", Path.Combine(repo, "work", "31097-01-heather-lands", "x.py")));
        Assert.NotNull(D("Write", Path.Combine(repo, "tools", "new.py")));
        Assert.NotNull(D("Write", "work/newjob/x.py", repo)); // neither parent folder exists
    }

    [Theory]
    [MemberData(nameof(EnrolledRepos))]
    public void ExistingPythonPassesAndTheScratchpadIsWidenedInEachEnrolledRepo(string module)
    {
        var repo = Checkout(module);
        Assert.Null(D("Edit", Path.Combine(repo, "tools", "existing.py")));
        Assert.Null(D("Write", Path.Combine(repo, "tools", "existing.py")));
        // ROW 9647 REVERSED: the scratchpad pass is gone - a new .py there is a widened refusal
        Assert.Equal(DrafterPythonGuard.Kind.AnyPython, D("Write", Path.Combine(repo, "scratch", "new.py"), scratch: Path.Combine(repo, "scratch"))?.Kind);
    }

    [Theory]
    [InlineData("Operations", "Operations-python-gate")]
    [InlineData("KOR.Drafter", "unrelated-worktree-name")]
    public void LinkedWorktreesUseTheirMainRepoEvenInMissingSubfolders(string module, string folder)
    {
        var repo = Checkout(module);
        var tree = Git.Run(repo, "mktree"); // an empty tree; commit-tree runs no capture hook
        Assert.NotNull(tree);
        var commit = Git.Run(repo, "commit-tree", tree.Trim(), "-m", "python gate fixture");
        Assert.NotNull(commit);
        var worktree = Path.Combine(_root, folder);
        Assert.NotNull(Git.Run(repo, "worktree", "add", "--detach", worktree, commit.Trim()));
        Assert.Equal(module, Git.ModuleOf(worktree));
        Assert.NotNull(D("Write", Path.Combine(worktree, "tools", "n.py")));
        Assert.NotNull(D("Write", "work/newjob/x.py", worktree));
    }

    [Theory]
    [InlineData("Operations")]
    [InlineData("KOR.Drafter")]
    [InlineData("ordinary-folder")]
    // ROW 9647 REVERSED (the next three): a plain folder, a personal repo and the scratchpad used to PASS. They are still not
    // ENROLLED (the original rule does not fire), but a new .py there is now a widened refusal under the session's module.
    public void APlainFolderIsNotEnrolledButIsWidened(string folder)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, "plain", folder)).FullName;
        var r = D("Write", Path.Combine(dir, "tools", "new.py"), sessionModule: "Operations");
        Assert.Equal(DrafterPythonGuard.Kind.AnyPython, r?.Kind);
        Assert.Equal("Operations", r!.Module);
    }

    [Fact]
    public void APersonalGitRepoIsNotEnrolledButIsWidened()
    {
        var repo = Checkout("JoeBrain");
        Assert.Equal(DrafterPythonGuard.Kind.AnyPython, D("Write", Path.Combine(repo, "tools", "new.py"))?.Kind);
        // A nested personal checkout wins over an enrolled outer checkout.
        var nested = Path.Combine(_repo, "JoeBrain");
        Directory.CreateDirectory(nested);
        Assert.NotNull(Git.Run(nested, "init", "-q"));
        Assert.Equal(DrafterPythonGuard.Kind.AnyPython, D("Write", Path.Combine(nested, "new.py"))?.Kind);
        // the session's module comes from its cwd's checkout before --module
        Assert.Equal("JoeBrain", D("Write", Path.Combine(nested, "new.py"), nested, sessionModule: "Framework")!.Module);
    }

    [Fact]
    public void TheRepoMustBeACheckoutAndTheScratchpadIsWidened()
    {
        // a folder that happens to be named KOR.Drafter with no .git is no checkout (a scratch copy, a fixture)
        var other = Path.Combine(_root, "scratch", "KOR.Drafter", "tools");
        Directory.CreateDirectory(other);
        Assert.Equal(DrafterPythonGuard.Kind.AnyPython, D("Write", other.Replace('\\', '/') + "/new_tool.py")?.Kind);
        Assert.Equal(DrafterPythonGuard.Kind.AnyPython, D("Write", Tools + "/new_tool.py", scratch: _repo)?.Kind);
    }

    [Theory]
    [InlineData("Bash", "cat > \"{T}/new_tool.py\" <<'EOF'\nprint(1)\nEOF")]
    [InlineData("Bash", "echo x >> \"{T}/new_tool.py\"")]
    [InlineData("Bash", "echo x>\"{T}/new_tool.py\"")]
    [InlineData("Bash", "echo x | tee -a \"{T}/new_tool.py\"")]
    [InlineData("Bash", "cp /tmp/a.py \"{T}/new_tool.py\"")]
    [InlineData("Bash", "cp -f /tmp/new_tool.py \"{T}/\"")]
    [InlineData("Bash", "mv \"{T}/existing.py\" \"{T}/renamed.py\"")]
    [InlineData("Bash", "git mv \"{T}/existing.py\" \"{T}/renamed.py\"")]
    [InlineData("Bash", "touch \"{T}/new_tool.py\"")]
    [InlineData("Bash", "bash -c 'touch \"{T}/new_tool.py\"'")]
    [InlineData("PowerShell", "New-Item -ItemType File \"{T}/new_tool.py\"")]
    [InlineData("PowerShell", "Set-Content -Path \"{T}/new_tool.py\" -Value 'x'")]
    [InlineData("PowerShell", "'x' | Out-File \"{T}/new_tool.py\"")]
    [InlineData("PowerShell", "Copy-Item C:/x/a.py -Destination \"{T}/new_tool.py\"")]
    [InlineData("PowerShell", "Copy-Item C:/x/new_tool.py -Destination \"{T}\"")]
    [InlineData("PowerShell", "Rename-Item \"{T}/existing.py\" \"{T}/renamed.py\"")]
    [InlineData("PowerShell", "cmd /c \"copy C:\\x\\a.py {T}/new_tool.py\"")]
    // review row 615: a trailing cmd switch; New-Item's -Name; a trailing comment; git -C
    [InlineData("PowerShell", "cmd /c \"copy C:\\x\\a.py {T}/new_tool.py /Y\"")]
    [InlineData("PowerShell", "xcopy C:\\x\\new_tool.py {T}/ /Y")]
    [InlineData("PowerShell", "robocopy C:\\x {T}/ new_tool.py /NFL /NDL")]
    [InlineData("PowerShell", "New-Item -Path {T} -Name new_tool.py -ItemType File")]
    [InlineData("PowerShell", "New-Item -Name new_tool.py -ItemType File -Path {T}")]
    [InlineData("Bash", "cp /tmp/a.py \"{T}/new_tool.py\" # copy it")]
    [InlineData("Bash", "git -C \"{R}\" mv tools/existing.py tools/renamed.py")]
    [InlineData("Bash", "cp \"{T}/existing.py\" \"{T}/../backup.py\"")] // new non-tools Python is now in scope
    // review row 617: a named path after the text; a flag with a value; New-Item's positional path
    [InlineData("PowerShell", "Set-Content 'x' -Path {T}/new_tool.py")]
    [InlineData("PowerShell", "Add-Content 'x' -LiteralPath {T}/new_tool.py")]
    [InlineData("PowerShell", "'x' | Out-File -Width 300 -FilePath {T}/new_tool.py")]
    [InlineData("PowerShell", "'x' | Out-File -Width 300 {T}/new_tool.py")]
    [InlineData("PowerShell", "New-Item {T} -Name new_tool.py -ItemType File")]
    [InlineData("PowerShell", "New-Item -Name new_tool.py {T} -ItemType File")]
    public void AShellCommandCreatingANewPyIsRefused(string tool, string command) =>
        Assert.NotNull(D(tool, command.Replace("{T}", Tools).Replace("{R}", _repo.Replace('\\', '/'))));

    [Fact]
    public void ARelativeTargetIsReadAfterCd()
    {
        Assert.NotNull(D("Bash", $"cd \"{_repo.Replace('\\', '/')}\" && cat > tools/new_tool.py <<'EOF'\nx\nEOF"));
        Assert.NotNull(D("Bash", "cp ../a.py tools/new_tool.py", _repo));
        // row 9647: from _root (no checkout) it is no longer a pass but the widened refusal (ARelativeTargetOutsideACheckoutIsWidened)
        Assert.NotEqual(DrafterPythonGuard.Kind.EnrolledPython, D("Bash", "cp ../a.py tools/new_tool.py", _root)?.Kind);
    }

    [Fact]
    public void AScriptTheCommandRunsIsRead()
    {
        var script = Path.Combine(_root, "go.sh");
        File.WriteAllText(script, $"touch \"{Tools}/new_tool.py\"\n");
        Assert.NotNull(D("Bash", "bash go.sh"));
    }

    [Theory]
    [InlineData("Bash", "python \"{T}/existing.py\"")]                                   // running a job's tool
    [InlineData("Bash", "python -I \"{T}/existing.py\" --out C:/x/out.pdf > C:/x/log.txt 2>&1")]
    [InlineData("Bash", "cat \"{T}/new_tool.py\"")]                                      // a read
    [InlineData("Bash", "ls \"{T}\" | grep new_tool.py")]
    [InlineData("Bash", "echo \"cat > {T}/new_tool.py\"")]                               // a mention
    [InlineData("Bash", "echo '> {T}/new_tool.py'")]
    [InlineData("Bash", "git commit -m \"cp a.py {T}/new_tool.py\"")]
    [InlineData("Bash", "git commit -F - <<'EOF'\ncp a.py {T}/new_tool.py\ncat > {T}/new_tool.py\nEOF")]
    [InlineData("Bash", "cp /tmp/existing.py \"{T}/\"")]                                 // replaces an existing file
    [InlineData("Bash", "cp /tmp/a.py \"{T}/existing.py\"")]
    [InlineData("Bash", "cp -r \"{T}\" /tmp/backup")]
    [InlineData("Bash", "git add \"{T}/existing.py\"")]
    [InlineData("PowerShell", "Get-Content \"{T}/new_tool.py\"")]
    [InlineData("PowerShell", "Test-Path \"{T}/new_tool.py\"")]
    [InlineData("PowerShell", "Set-Content -Path C:/x/notes.txt -Value '{T}/new_tool.py'")]
    [InlineData("PowerShell", "Write-Output '> {T}/new_tool.py'")]
    // review row 615: a mention in a comment, or as the text a cmdlet writes; a bare name beside another folder
    [InlineData("Bash", "echo ok # > {T}/new_tool.py")]
    [InlineData("Bash", "cp /tmp/a.txt /tmp/b.txt # {T}/new_tool.py")]   // row 9647: was a.py/b.py, now itself a new .py
    [InlineData("PowerShell", "Set-Content C:/x/notes.txt '{T}/new_tool.py'")]
    [InlineData("PowerShell", "Add-Content C:/x/notes.txt '{T}/new_tool.py'")]
    [InlineData("PowerShell", "'x' | Out-File C:/x/notes.txt -Append")]
    [InlineData("PowerShell", "cmd /c \"copy C:\\x\\a.txt C:\\y\\b.txt /Y\"")]          // row 9647: was a.py/b.py
    public void ACommandThatCreatesNoNewToolPasses(string tool, string command) =>
        Assert.Null(D(tool, command.Replace("{T}", Tools)));

    // ROW 9647 REVERSED: these two used to sit in the pass list above, as Python created outside every enrolled checkout.
    [Theory]
    [InlineData("Bash", "cp \"{T}/existing.py\" /tmp/copy.py")]
    [InlineData("Bash", "echo x > /tmp/new_tool.py")]
    public void PythonCreatedOutsideEnrolledCheckoutsIsWidened(string tool, string command) =>
        Assert.Equal(DrafterPythonGuard.Kind.AnyPython, D(tool, command.Replace("{T}", Tools))?.Kind);

    [Fact]
    public void AFolderNamedInTheCommandBeatsTheCwd()
    {
        // each would be an ENROLLED refusal under tools/ if the folder it names were ignored and the cwd used (review row 617);
        // row 9647: the folder it names is outside every checkout, so it is the widened refusal, at that folder
        foreach (var (tool, cmd, cwd, at) in new[]
        {
            ("PowerShell", "New-Item -Path C:/x -Name new_tool.py -ItemType File", Tools, "C:/x/new_tool.py"),
            ("PowerShell", "New-Item C:/x -Name new_tool.py -ItemType File", Tools, "C:/x/new_tool.py"),
            ("Bash", "git -C /c/elsewhere mv tools/existing.py tools/renamed.py", _repo, "C:/elsewhere/tools/renamed.py"),
        })
        {
            var r = D(tool, cmd, cwd);
            Assert.Equal(DrafterPythonGuard.Kind.AnyPython, r?.Kind);
            Assert.Equal(at, r!.Path.Replace('\\', '/'), ignoreCase: true);
        }
    }

    // ---- row 9647: the brief's must-refuse and must-allow cases -------------------------------------------------------------

    private static string RepoRoot()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "Kor.Operations.Framework.Cli"))) root = root.Parent;
        Assert.NotNull(root);
        return root!.FullName.Replace('\\', '/');
    }

    [Fact]
    public void TheRefusalNamesKorDrafterToo() =>
        Assert.Contains("kor-drafter run", DrafterPythonGuard.Says(D("Bash", "python -c \"print(1)\"", sessionModule: "Framework")!));

    [Theory]
    [InlineData("Write", "C:/Users/x/AppData/Local/Temp/claude/abc/scratchpad/jim/driver/drive.py", "AnyPython")]
    [InlineData("Bash", "cat > /tmp/x.py <<EOF\nprint(1)\nEOF", "AnyPython")]
    [InlineData("Bash", "python -c \"print(1)\"", "InlinePython")]
    [InlineData("Bash", "python -I - a <<'EOF'\nprint(1)\nEOF", "InlinePython")]
    [InlineData("Bash", "python3 <<'EOF'\nprint(1)\nEOF", "InlinePython")]
    [InlineData("Bash", "echo 'print(1)' | python", "InlinePython")]
    [InlineData("Bash", "echo 'print(1)' | timeout 5 python", "InlinePython")]          // review 4628: a wrapper after the pipe
    [InlineData("Bash", "x python; echo 'print(1)' | python", "InlinePython")]          // review 4628: the segment's text twice
    [InlineData("Bash", "git show HEAD:tools/x.py | python -", "InlinePython")]         // a git show piped INTO python still runs inline
    [InlineData("Bash", "cd /c/x && py -3 -Ic \"print(1)\"", "InlinePython")]
    [InlineData("Bash", "timeout 60 python.exe -X utf8 -c \"print(1)\"", "InlinePython")]
    [InlineData("PowerShell", "& python -c 'print(1)'", "InlinePython")]
    [InlineData("PowerShell", "@'\nprint(1)\n'@ | python -", "InlinePython")]
    [InlineData("Write", "C:/Users/x/AppData/Local/Temp/claude/abc/scratchpad/jim/run.ps1", "ScratchScript")]
    public void Row9647MustRefuse(string tool, string input, string kind)
    {
        var r = D(tool, input, sessionModule: "Framework");
        Assert.NotNull(r);
        Assert.True(r!.Widened);
        Assert.Equal(kind, r.Kind.ToString());
        Assert.Equal("Framework", r.Module);
        var says = DrafterPythonGuard.Says(r);
        Assert.Contains("use the existing verbs (takeoff, kor, virtual_drafter run) or build it in C#", says, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(DrafterPythonGuard.Approval, says);
    }

    [Fact]
    public void Row9647NewPs1InTheTempFolderIsRefused() =>
        Assert.Equal(DrafterPythonGuard.Kind.ScratchScript,
            D("Write", Path.Combine(Path.GetTempPath(), $"zz-9647-{Guid.NewGuid():N}.ps1"))?.Kind);

    [Fact]
    public void Row9647MustAllow()
    {
        var repo = RepoRoot();
        var scratch = "C:/Users/x/AppData/Local/Temp/claude/abc/scratchpad";
        Directory.CreateDirectory(Path.Combine(_root, "sp"));
        // running an existing .py stays allowed
        Assert.Null(D("Bash", "python -I \"C:/VIsual Studio Projects/Framework/tools/plan_review_guard.py\" review f"));
        Assert.Null(D("Bash", "python -m pip --version"));
        Assert.Null(D("Bash", "python --version"));
        Assert.Null(D("Bash", "git diff | python -I tools/x.py"));
        // the 2 Dec command (session 6bc580ba): a tracked file copied out of another branch to read it
        Assert.Null(D("Bash", "cd \"C:/VIsual Studio Projects/KOR.Drafter\" && M=\"fs01/standard-details-rendered-image-store\"; " +
            "MSYS_NO_PATHCONV=1 git show \"$M:tools/virtual_drafter.py\" > /c/Users/ilalonde/AppData/Local/Temp/claude/5102428d3890278f/" +
            "6bc580ba-188c-4517-85c5-c2e2bf3225c7/scratchpad/s2_vd.py; V=/c/x/s2_vd.py; grep -n -i \"def prerun_precheck\" \"$V\""));
        Assert.Null(D("Bash", $"git -C \"{repo}\" show HEAD~1:tools/x.py > {scratch}/old_x.py", scratch: scratch));
        // ...but a git show that is not one blob, or a cat of the same file, is not exempt
        Assert.NotNull(D("Bash", $"git show HEAD > {scratch}/patch.py", scratch: scratch));
        Assert.NotNull(D("Bash", $"cat a.py > {scratch}/copy.py", scratch: scratch));
        Assert.Null(D("Bash", "echo \"python -c 'print(1)'\""));                     // a mention
        Assert.Null(D("Bash", "git commit -F - <<'EOF'\npython -c x\nEOF"));
        // an Edit of an existing .py
        Assert.Null(D("Edit", Tools + "/existing.py"));
        // a new .ps1 inside a repo's tools/ (a real checkout, not under temp)
        Assert.False(File.Exists(repo + "/tools/zz-9647-new-probe.ps1"));
        Assert.Null(D("Write", repo + "/tools/zz-9647-new-probe.ps1", repo));
        // a .md or .txt in the scratchpad
        Assert.Null(D("Write", scratch + "/notes.md", scratch: scratch));
        Assert.Null(D("Write", scratch + "/out.txt", scratch: scratch));
        Assert.Null(D("Bash", $"echo x > {scratch}/out.txt", scratch: scratch));
    }

    [Fact]
    public void InlinePythonInAKeptScriptPassesAndInATempScriptIsRefused()
    {
        // replay 3 Dec: bash tools/replay_four_jobs.sh (KOR.Drafter, tracked) runs python -c inside; the call runs a kept file
        var kept = Path.Combine(AppContext.BaseDirectory, $"zz-9647-{Guid.NewGuid():N}.sh");
        var temp = Path.Combine(_root, "zz-9647-temp.sh");
        try
        {
            Assert.Null(NetopsScratchGuard.Where(kept, null));   // review 4628: the precondition - the bin folder is not under temp
            File.WriteAllText(kept, "python -X utf8 -c \"print(1)\"\n");
            File.WriteAllText(temp, "python -X utf8 -c \"print(1)\"\n");
            Assert.Null(D("Bash", $"bash \"{kept.Replace('\\', '/')}\" run"));
            Assert.Equal(DrafterPythonGuard.Kind.InlinePython, D("Bash", $"bash \"{temp.Replace('\\', '/')}\" run")?.Kind);
        }
        finally { File.Delete(kept); }
    }

    [Fact]
    public void ARelativeTargetOutsideACheckoutIsWidened() =>
        Assert.Equal(DrafterPythonGuard.Kind.AnyPython, D("Bash", "cp ../a.py tools/new_tool.py", _root)?.Kind);

    [Fact]
    public void TheHookWarnsOrRefusesAWidenedFindingPerTheSwitchAndLogsOneRow()
    {
        using var db = BrainDb.OpenRolledBack();
        using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var session = $"zz-py-{Guid.NewGuid():N}";
        var result = Enforce(HookJson("Bash", new { command = "python -c \"print(1)\"" }, session), _root, db, board);
        using var json = JsonDocument.Parse(result);
        var h = json.RootElement.GetProperty("hookSpecificOutput");
        if (DrafterPythonGuard.WidenedRefuses)
            Assert.Equal("deny", h.GetProperty("permissionDecision").GetString());
        else
        {
            Assert.False(h.TryGetProperty("permissionDecision", out _));
            Assert.StartsWith("WARN no inline Python", h.GetProperty("additionalContext").GetString());
        }
        using var q = board.Command("SELECT Guard, [Rule], Repo, Matched FROM oversight.GuardRefusal WHERE [Session] = @s");
        q.Parameters.AddWithValue("@s", session);
        using var rows = q.ExecuteReader();
        Assert.True(rows.Read());
        Assert.Equal(DrafterPythonGuard.EnrolledGuardName, rows.GetString(0));
        Assert.StartsWith("no inline Python", rows.GetString(1));
        Assert.Equal("zz-test-py", rows.GetString(2));   // the cwd (_root) is in no checkout: kor enforce's --module
        Assert.Equal(!DrafterPythonGuard.WidenedRefuses, rows.GetString(3).Contains("warned"));
        Assert.False(rows.Read());
    }

    // The lift's cases moved to DrafterPythonApprovalTests (row 2092 item 3: brain.Event, not the local prompt record).

    private string HookJson(string tool, object input, string session) =>
        JsonSerializer.Serialize(new { session_id = session, cwd = _root, hook_event_name = "PreToolUse", tool_name = tool, tool_input = input });

    /// <summary>Row 2092 item 3: Ian's typed IAN-APPROVED-PYTHON as a real transcript line the hook ingests into brain.Event.</summary>
    private string LiftedHookJson(string tool, object input, string session)
    {
        var fixture = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "approval-prompts.jsonl"));
        var p = System.Text.Json.Nodes.JsonNode.Parse(fixture[0])!.AsObject();
        p["sessionId"] = session;
        p["uuid"] = Guid.NewGuid().ToString();
        p["timestamp"] = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O");
        p["message"]!["content"] = "IAN-APPROVED-PYTHON";
        var transcript = Path.Combine(_root, "transcripts", session + ".jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(transcript)!);
        File.WriteAllText(transcript, p.ToJsonString() + "\n");
        return JsonSerializer.Serialize(new { session_id = session, cwd = _root, hook_event_name = "PreToolUse", tool_name = tool,
            tool_input = input, transcript_path = transcript });
    }

    private string Enforce(string stdin, string asked, BrainDb db, BrainDb board, bool hook = true)
    {
        var o = new StringWriter();
        var args = new List<string> { "enforce", "--module", "zz-test-py", "--prompts-dir", asked };
        if (hook) args.Add("--hook");
        Assert.Equal(0, Program.Run(args.ToArray(), () => stdin, o, new StringWriter(), Path.Combine(_root, "hook.log"), db, board));
        return o.ToString();
    }

    [Fact]
    public void TheHookDeniesNamesTheRoutesLogsOneRowAndLifts()
    {
        var asked = Path.Combine(_root, "asked");
        Directory.CreateDirectory(asked);
        using var db = BrainDb.OpenRolledBack();
        using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var session = $"zz-py-{Guid.NewGuid():N}";
        int Rows()
        {
            using var c = board.Command("SELECT COUNT(*) FROM oversight.GuardRefusal WHERE Guard = @g AND [Session] = @s");
            c.Parameters.AddWithValue("@g", DrafterPythonGuard.GuardName);
            c.Parameters.AddWithValue("@s", session);
            return Convert.ToInt32(c.ExecuteScalar());
        }

        var denied = Enforce(HookJson("Write", new { file_path = Tools + "/new_tool.py", content = "x" }, session), asked, db, board);
        using (var j = JsonDocument.Parse(denied))
        {
            var h = j.RootElement.GetProperty("hookSpecificOutput");
            Assert.Equal("deny", h.GetProperty("permissionDecision").GetString());
            var why = h.GetProperty("permissionDecisionReason").GetString()!;
            Assert.Contains("C#", why);
            Assert.Contains("IAN-APPROVED-PYTHON", why);
            Assert.Contains("new_tool.py", why);
        }
        Assert.Equal(1, Rows());

        // the Edit of an existing tool is not this guard's: no refusal from it, no row
        var ok = Enforce(HookJson("Edit", new { file_path = Tools + "/existing.py", old_string = "a", new_string = "b" }, session), asked, db, board);
        Assert.DoesNotContain(DrafterPythonGuard.Approval, ok);
        Assert.Equal(1, Rows());

        var lifted = Enforce(LiftedHookJson("Write", new { file_path = Tools + "/new_tool.py", content = "x" }, session), asked, db, board);
        Assert.DoesNotContain(DrafterPythonGuard.Approval, lifted);
        Assert.Equal(1, Rows());
    }

    [Theory]
    [MemberData(nameof(EnrolledRepos))]
    public void TheHookLogsTheTargetRepoRuleAndGuardAndLiftsInEveryRepo(string module)
    {
        var repo = Checkout(module);
        var target = Path.Combine(repo, "tools", "new_guard.py");
        using var db = BrainDb.OpenRolledBack();
        using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var session = $"zz-py-{Guid.NewGuid():N}";
        var denied = Enforce(HookJson("Write", new { file_path = target, content = "x" }, session), _root, db, board);
        var rule = $"no new Python in {module} (Ian 11 Nov #133115: new checks are C#)";
        Assert.Contains(rule, denied);
        using (var q = board.Command("SELECT Guard, [Rule], Repo FROM oversight.GuardRefusal WHERE [Session] = @s"))
        {
            q.Parameters.AddWithValue("@s", session);
            using var rows = q.ExecuteReader();
            Assert.True(rows.Read());
            Assert.Equal(module == "KOR.Drafter" ? "kor-drafter-python" : "kor-no-new-python", rows.GetString(0));
            Assert.Equal(rule, rows.GetString(1));
            Assert.Equal(module, rows.GetString(2)); // hook cwd is outside the target checkout
            Assert.False(rows.Read());
        }
        var lifted = Enforce(LiftedHookJson("Write", new { file_path = target, content = "x" }, session), _root, db, board);
        Assert.DoesNotContain(DrafterPythonGuard.Approval, lifted);
        using var count = board.Command("SELECT COUNT(*) FROM oversight.GuardRefusal WHERE [Session] = @s");
        count.Parameters.AddWithValue("@s", session);
        Assert.Equal(1, Convert.ToInt32(count.ExecuteScalar()));
    }

    [Theory]
    [InlineData("Write", "C:/VIsual Studio Projects/Framework/tools/zz-python-gate-probe.py", true)]
    [InlineData("Write", "C:/VIsual Studio Projects/Operations/tools/zz-python-gate-probe.py", true)]
    [InlineData("Write", "C:/VIsual Studio Projects/KOR.Drafter/work/zz-python-gate-probe.py", true)]
    [InlineData("Edit", "C:/VIsual Studio Projects/Framework/tools/guard_locks.py", false)]
    public void CompiledHookProbesUseRolledBackBoard(string tool, string path, bool deny)
    {
        Assert.Equal(!deny, File.Exists(path));
        using var db = BrainDb.OpenRolledBack();
        using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var session = $"zz-py-probe-{Guid.NewGuid():N}";
        var result = Enforce(HookJson(tool, new { file_path = path, content = "# probe", old_string = "a", new_string = "b" }, session), _root, db, board);
        if (deny)
        {
            using var json = JsonDocument.Parse(result);
            Assert.Equal("deny", json.RootElement.GetProperty("hookSpecificOutput").GetProperty("permissionDecision").GetString());
        }
        else Assert.Equal("", result);
        using var count = board.Command("SELECT COUNT(*) FROM oversight.GuardRefusal WHERE [Session] = @s");
        count.Parameters.AddWithValue("@s", session);
        Assert.Equal(deny ? 1 : 0, Convert.ToInt32(count.ExecuteScalar()));
    }

    [Fact]
    public void AGuardFaultAllows()
    {
        // an illegal path, a repo whose tools/ cannot be seen, nothing is refused for a fault in deciding
        Assert.Null(D("Write", "C:/x/KOR.Drafter/tools/\0bad.py"));
        Assert.Null(D("Write", "Z:/not/mounted/KOR.Drafter/tools/new_tool.py"));
        Assert.Null(D("Bash", "cat > \"unclosed"));
        // an unreadable LIFT no longer allows: DrafterPythonApprovalTests.ADatabaseFailureDoesNotLift
    }

    // ---- D9 W9.5 (D9B-FIX-LIST, Codex response 3 Q3.3): false negatives of the path reading ----------------------------
    // A folder outside temp and the scratchpad, where a new .ps1 passes: the test binaries' own folder.
    private static string Kept => AppContext.BaseDirectory.TrimEnd('\\', '/').Replace('\\', '/');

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
        Assert.Equal(Path.GetFullPath(Path.Combine(tmp!, "x.ps1")), CommandSegments.ResolvePath("/tmp/x.ps1", Kept, Shell.Bash));
        Assert.Equal(Path.GetFullPath(tmp!.TrimEnd('\\') + "\\"), CommandSegments.ResolvePath("/tmp", Kept, Shell.Bash));
        // no shell (a file tool's path) and PowerShell: the drive's \tmp, unchanged
        Assert.Equal(Path.GetFullPath("/tmp/x.ps1"), CommandSegments.ResolvePath("/tmp/x.ps1", Kept));
        Assert.Equal(Path.GetFullPath("/tmp/x.ps1"), CommandSegments.ResolvePath("/tmp/x.ps1", Kept, Shell.PowerShell));
        Assert.Equal(Path.GetFullPath("/tmpx/a"), CommandSegments.ResolvePath("/tmpx/a", Kept, Shell.Bash));
    }

    [Fact]
    public void ANewScriptInGitBashTmpIsRefusedAtItsRealPath()
    {
        var name = $"zz-d9-{Guid.NewGuid():N}";
        Assert.Equal(DrafterPythonGuard.Kind.ScratchScript, D("Bash", $"touch /tmp/{name}.ps1", Kept)?.Kind);
        Assert.Equal(DrafterPythonGuard.Kind.ScratchScript, D("Bash", $"echo x > /tmp/{name}.ps1", Kept)?.Kind);
        Assert.Equal(DrafterPythonGuard.Kind.AnyPython, D("Bash", $"touch /tmp/{name}.py", Kept)?.Kind);
        // a decoy at the WRONG place (the drive's \tmp) no longer makes the new file look existing
        var decoy = Path.GetFullPath($"/tmp/{name}.py");
        Assert.NotNull(DrafterPythonGuard.Decide("Bash", $"touch /tmp/{name}.py", Kept, exists: p => string.Equals(p, decoy, StringComparison.OrdinalIgnoreCase)));
        // writing an EXISTING file at the real mounted path passes
        var real = Path.Combine(CommandSegments.GitBashTmp()!, name + ".ps1");
        File.WriteAllText(real, "#");
        try { Assert.Null(D("Bash", $"echo x > /tmp/{name}.ps1", Kept)); }
        finally { File.Delete(real); }
    }

    [Fact]
    public void ALiteralAssignmentAndAFolderMadeInTheCommandMoveTheCd()
    {
        var s = _root.Replace('\\', '/') + "/claude/s/test/scratchpad";
        Directory.CreateDirectory(s);
        // Q3.3 i: cd "$S" was read as unresolvable and left the hook's cwd in place, so x.ps1 was judged at Kept and passed
        Assert.Equal(DrafterPythonGuard.Kind.ScratchScript, D("Bash", $"S='{s}'; cd \"$S\"; touch x.ps1", Kept)?.Kind);
        Assert.Equal(DrafterPythonGuard.Kind.ScratchScript, D("Bash", $"export S=\"{s}\" && cd \"${{S}}\" && touch x.ps1", Kept)?.Kind);
        Assert.Equal(DrafterPythonGuard.Kind.ScratchScript, D("PowerShell", $"$S = '{s}'; Set-Location $S; New-Item x.ps1", Kept)?.Kind);
        Assert.Equal(DrafterPythonGuard.Kind.ScratchScript, D("Bash", $"S='{s}'; touch \"$S/x.ps1\"", Kept)?.Kind);
        // a decoy x.py in the hook cwd no longer stands in for the scratchpad's
        var decoy = Path.GetFullPath(Path.Combine(Kept, "x.py"));
        Assert.NotNull(DrafterPythonGuard.Decide("Bash", $"S='{s}'; cd \"$S\"; touch x.py", Kept, exists: p => string.Equals(p, decoy, StringComparison.OrdinalIgnoreCase)));
        // a folder this command makes is a place the cd goes, before it exists
        Assert.Equal(DrafterPythonGuard.Kind.ScratchScript, D("Bash", $"mkdir -p '{s}/new' && cd '{s}/new' && touch x.ps1", Kept)?.Kind);
        // single quotes keep $ literal; a value built at run time is unknown, so its path is not read (the kept same-class miss)
        Assert.Null(D("Bash", $"S='{s}'; echo '$S' > x.ps1", Kept));
        Assert.Null(D("Bash", $"S='{s}'; S=$(pick); touch \"$S/x.ps1\"", Kept));
        // MustAllow kept: a new .ps1 in a repo's tools/ (here: a kept folder) and an existing scratch script
        Assert.Null(D("Bash", "S=tools; mkdir -p \"$S\" && touch \"$S/new.ps1\"", Kept));
        File.WriteAllText(Path.Combine(s, "old.ps1"), "#");
        Assert.Null(D("Bash", $"S='{s}'; cd \"$S\"; echo x > old.ps1", Kept));
    }

    [Fact]
    public void TheD9ALeadsHeredocScratchPythonIsRefusedFromTheCode()
    {
        // Q3.3 iii: the D9A lead's helpers' own calls (26 Dec, transcript e40d5064 subagents), with the file ABSENT: the
        // opening line survives BlankHeredocs, so the redirect refuses. The observed pass is not reproduced from the code
        // (the file existing from an earlier call is the reading this test cannot rule out); no BlankHeredocs change.
        var s = _root.Replace('\\', '/') + "/claude/s/475433688628/scratchpad";
        Assert.NotNull(D("Bash", $"mkdir -p \"{s}\" && cat > \"{s}/q.py\" <<'EOF'\nimport sys\nsys.path.insert(0, sys.argv[1])\nEOF\npython -I \"{s}/q.py\" x", Kept));
        Assert.NotNull(D("Bash", $"cd \"{Kept}\" && cat > \"{s}/rv.py\" <<'EOF'\nimport sys\nEOF\npython -I \"{s}/rv.py\"", Kept));
        Assert.NotNull(D("Bash", $"S=\"{s}\"; grep -n x -r . | head; cat > \"$S/nosess.py\" <<'EOF'\nimport json\nEOF", Kept));
        // MustAllow (Codex): a heredoc that only MENTIONS the creation is data
        Assert.Null(D("Bash", $"cat <<'EOF'\ntouch {s}/x.py\nEOF", Kept));
    }
}

/// <summary>
/// Row 9647's dry run (row 1793's rule: the widened refusals REFUSE only when the replay refuses no legitimate work). Every
/// Write, Edit, MultiEdit, Bash and PowerShell call in this PC's Claude Code transcripts (%USERPROFILE%\.claude\projects, main
/// sessions and subagents) dated within the last KOR_PY_REPLAY_DAYS days, through <see cref="DrafterPythonGuard.Decide"/>
/// directly: nothing is written, no oversight.GuardRefusal row, no hook. A file counts as EXISTING only when an earlier call
/// in the same transcript named its path (Program.Repeat.cs's seen-set rule), never by today's disk, so a file deleted since
/// is not an undercount of creations. Prints each widened refusal (E when the session's start folder runs kor enforce, call or
/// script for where the inline Python sits, session, time, tool, kind, command, target, how) and the totals.
/// Skipped (passes, prints nothing) unless KOR_PY_REPLAY_DAYS is set: run it with
/// dotnet test --filter "Category=Replay" --logger "console;verbosity=detailed".
/// Does NOT cover: a path named only relatively in the earlier call (it counts as new: an overcount of refusals, the safe
/// side), the cwd's checkout as it was then (read from today's disk), and the hook's scratchpad_dir (not in the transcript;
/// the /scratchpad/ and temp tests still apply).
/// </summary>
[Trait("Category", "Replay")]
public sealed class DrafterPythonReplay
{
    private readonly Xunit.Abstractions.ITestOutputHelper _out;
    public DrafterPythonReplay(Xunit.Abstractions.ITestOutputHelper output) => _out = output;

    private static string Norm(string s) => s.Replace("\\\\", "/").Replace('\\', '/').ToLowerInvariant();

    [Fact]
    public void ReplayTheLastDaysOfTranscripts()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable("KOR_PY_REPLAY_DAYS"), out var days)) return;
        var cutoff = DateTimeOffset.UtcNow.AddDays(-days);
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");
        int files = 0, calls = 0, old = 0, widened = 0, enforcedCalls = 0, widenedEnforced = 0;
        var byKind = new Dictionary<string, int>();
        foreach (var path in Directory.EnumerateFiles(root, "*.jsonl", SearchOption.AllDirectories))
        {
            if (File.GetLastWriteTimeUtc(path) < cutoff.UtcDateTime) continue;
            files++;
            bool? enforced = null;   // does kor enforce run in this session? Its start folder (first cwd) carries it, or not
            var seen = new System.Text.StringBuilder();
            bool Exists(string p)
            {
                var n = Norm(p);
                var text = seen.ToString();
                if (text.Contains(n, StringComparison.Ordinal)) return true;
                return n.Length > 2 && n[1] == ':' && text.Contains("/" + n[0] + n[2..], StringComparison.Ordinal);
            }
            IEnumerable<string> lines;
            try { lines = File.ReadLines(path).ToList(); } catch (IOException) { continue; }
            foreach (var line in lines)
            {
                JsonDocument doc;
                try { doc = JsonDocument.Parse(line); } catch (JsonException) { continue; }
                using (doc)
                {
                    var e = doc.RootElement;
                    if (e.ValueKind != JsonValueKind.Object) continue;
                    var cwd = e.TryGetProperty("cwd", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                    if (enforced is null && cwd is not null) enforced = EnforcedAt(cwd);
                    if (!e.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object
                        || !msg.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) continue;
                    var when = e.TryGetProperty("timestamp", out var ts) && ts.ValueKind == JsonValueKind.String
                        && DateTimeOffset.TryParse(ts.GetString(), out var t) ? t : (DateTimeOffset?)null;
                    var session = e.TryGetProperty("sessionId", out var sid) && sid.ValueKind == JsonValueKind.String ? sid.GetString() : "?";
                    foreach (var item in content.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("type", out var ty) || ty.GetString() != "tool_use"
                            || !item.TryGetProperty("input", out var input) || input.ValueKind != JsonValueKind.Object) continue;
                        var tool = item.TryGetProperty("name", out var nm) ? nm.GetString() : null;
                        var field = tool is "Bash" or "PowerShell" ? "command" : tool is "Write" or "Edit" or "MultiEdit" ? "file_path" : null;
                        var arg = field is not null && input.TryGetProperty(field, out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
                        if (arg is not null && when is { } w && w >= cutoff)
                        {
                            var on = enforced == true;
                            // an Edit that replaces text proves the file existed (Claude Code fails it otherwise): never a creation
                            if (tool is "Edit" && input.TryGetProperty("old_string", out var os) && os.ValueKind == JsonValueKind.String && os.GetString()!.Length > 0
                                || tool is "MultiEdit" && input.TryGetProperty("edits", out var ed) && ed.ValueKind == JsonValueKind.Array && ed.GetArrayLength() > 0
                                   && ed[0].ValueKind == JsonValueKind.Object && ed[0].TryGetProperty("old_string", out var os0)
                                   && os0.ValueKind == JsonValueKind.String && os0.GetString() is { Length: > 0 })
                                seen.Append(Norm(arg)).Append('\n');
                            calls++;
                            if (on) enforcedCalls++;
                            var r = DrafterPythonGuard.Decide(tool!, arg, cwd, null, "replay", Exists);
                            if (r is not null && !r.Widened) old++;
                            else if (r is not null)
                            {
                                widened++;
                                if (on) widenedEnforced++;
                                var key = $"{r.Kind}{(on ? "" : " (session runs no kor enforce)")}";
                                byKind[key] = byKind.GetValueOrDefault(key) + 1;
                                var one = arg.Replace("\r", "").Replace("\n", " \\n ");
                                // where the refused text sits: the call itself, or a script / sub-shell it runs (not in the call's text)
                                var where = r.Kind != DrafterPythonGuard.Kind.InlinePython || arg.Replace("\r", "").Contains(r.Path.Replace("...", ""), StringComparison.Ordinal) ? "call" : "script";
                                _out.WriteLine($"NEW\t{(on ? "E" : "-")}\t{where}\t{session?[..Math.Min(8, session.Length)]}\t{w:MM-dd HH:mm}\t{tool}\t{r.Kind}\t" +
                                               $"{(one.Length > 220 ? one[..217] + "..." : one)}\t=> {r.Path.Replace('\\', '/')}\t{r.How}");
                            }
                        }
                        // the path (or command) is named from here on: a later Write or Edit of it is not a creation
                        seen.Append(Norm(input.GetRawText())).Append('\n');
                    }
                }
            }
        }
        _out.WriteLine($"REPLAY {days} days, {files} transcripts: {calls} Write/Edit/MultiEdit/Bash/PowerShell calls ({enforcedCalls} in sessions " +
                       $"that run kor enforce), {old} refused by the original rule, {widened} new (widened) refusals ({widenedEnforced} in kor enforce " +
                       $"sessions): {string.Join(", ", byKind.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}"))}");
    }

    /// <summary>Does a session started here run kor enforce? Its .claude/settings.json names it; a start folder deleted since
    /// (a removed worktree) counts when its name starts with an enrolled module's.</summary>
    private static bool EnforcedAt(string start)
    {
        if (Directory.Exists(start))
        {
            var settings = Path.Combine(start, ".claude", "settings.json");
            return File.Exists(settings) && File.ReadAllText(settings).Contains("enforce --module", StringComparison.Ordinal);
        }
        var leaf = Path.GetFileName(start.TrimEnd('/', '\\'));
        return EnrollCheck.Repos.Any(r => leaf.StartsWith(r.Module, StringComparison.OrdinalIgnoreCase));
    }
}
