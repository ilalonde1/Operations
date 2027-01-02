using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.PlanReview;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// A lead's own change needs Ian's ok to the session's list (<see cref="WriteLock"/>; Ian, #171943). COMPARES: refused or allowed, for each
/// writing form, free path and commit, on stand-in facts; then the hook itself with a transcript and a review store of its own.
/// DOES NOT COMPARE: the wording of the refusal; the time a call takes. SAME-CLASS FAULT IT WOULD MISS: a writing form not named here.
/// Every free or allowed case stands beside one that is refused, so none passes with the rule taken out.
/// </summary>
[Collection(LiveDb.Name)]
public sealed class WriteLockTests : IDisposable
{
    private const string Repo = @"C:\VIsual Studio Projects\Operations";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "plan-review-lead-" + Guid.NewGuid().ToString("N"));
    private readonly string? _oldStore = Environment.GetEnvironmentVariable("PLAN_REVIEW_DIR");

    public WriteLockTests()
    {
        Directory.CreateDirectory(_dir);
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _dir);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _oldStore);
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>A session in which he typed nothing: for the tests of a helper's brief alone.</summary>
    internal static readonly WriteLock.Facts NobodyThere = new(_ => null, (_, _) => new HashSet<string>(), _ => null, _ => null, (_, _, _) => { });

    private static bool Refused(string tool, string what, string said = "fix it", bool ok = false, string? agent = null,
                                string[]? staged = null, string cwd = Repo, string? ignored = null, bool background = false)
    {
        var facts = new WriteLock.Facts(p => (p + "\\").StartsWith(Repo + "\\", StringComparison.OrdinalIgnoreCase) ? Repo : null,
            (_, rels) => rels.Where(r => r == ignored).ToHashSet(),
            _ => new JobList.Standing(said, ok ? JobList.State.Ok : JobList.State.Waiting), _ => staged, (_, _, _) => { });
        var input = tool is "Bash" or "PowerShell" ? (object)new { command = what, run_in_background = background } : tool == "NotebookEdit" ? new { notebook_path = what } : new { file_path = what };
        return WriteLock.Refuse(JsonSerializer.SerializeToElement(new { session_id = "s", cwd, tool_name = tool, tool_input = input, agent_id = agent }), facts) is not null;
    }

    [Theory]
    [InlineData("Edit", "docs/a.md")]
    [InlineData("Write", @"C:\VIsual Studio Projects\Operations\docs\a.md")]
    [InlineData("MultiEdit", "docs/a.md")]
    [InlineData("NotebookEdit", "docs/a.ipynb")]
    [InlineData("Bash", "sed -i 's/a/b/' docs/a.md")]
    [InlineData("Bash", "sed -Ei -e 's/a/b/' docs/a.md")]
    [InlineData("Bash", "grep -rl x docs | xargs sed -i 's/a/b/'")]
    [InlineData("Bash", "sed -bi 's/a/b/' docs/a.md")]
    [InlineData("Bash", "perl -0pi -e 's/a/b/' docs/a.md")]
    [InlineData("Bash", "perl -gpi -e 's/a/b/' docs/a.md")]
    [InlineData("PowerShell", "Git commit -m x")]
    [InlineData("Bash", "cat > docs/a.md <<'EOF'\nx\nEOF")]
    [InlineData("Bash", "echo x >> \"docs/a.md\"")]
    [InlineData("Bash", "ls | tee -a docs/a.md")]
    [InlineData("Bash", "cp /c/x/a.md docs/a.md")]
    [InlineData("Bash", "mv docs/a.md /c/x/")]
    [InlineData("Bash", "git apply /c/x/p.patch")]
    [InlineData("Bash", "git -C . apply p.diff")]
    [InlineData("Bash", "sed -e 's/a/b/' -i docs/a.md")]
    [InlineData("Bash", "L=3; sed -i \"$((L-1))r /c/x/new.txt\" docs/a.md")]
    [InlineData("Bash", "n=$(cd docs && echo x > a.md; echo 1)")]
    [InlineData("Bash", "F=docs/a.md; cd /c/x && cd \"C:/VIsual Studio Projects/Operations\" && sed -i s/a/b/ $F")]
    [InlineData("Bash", "for f in docs/a.md docs/b.md; do sed -i s/a/b/ $f; done")]
    [InlineData("Bash", "bash -c \"echo x > docs/a.md\"")]
    [InlineData("Bash", "git commit -q -m x")]
    [InlineData("Bash", "git -C \"C:/VIsual Studio Projects/Operations\" commit -am x")]
    [InlineData("PowerShell", "'x' | Set-Content -Path docs\\a.md -Encoding utf8")]
    [InlineData("PowerShell", "Add-Content docs\\a.md 'x'")]
    [InlineData("PowerShell", "'x' | Out-File -FilePath docs\\a.md")]
    [InlineData("PowerShell", "Copy-Item C:\\x\\a.md -Destination docs\\a.md")]
    [InlineData("PowerShell", "Move-Item docs\\a.md C:\\x\\a.md")]
    [InlineData("PowerShell", "'x' > docs\\a.md")]
    [InlineData("Bash", "rm docs/HOW-WE-BUILD.md")]
    [InlineData("Bash", "sed -i s/a/b/ \"$(git ls-files '*.md' | head -1)\"")]
    [InlineData("Bash", "git ls-files '*.md' | while read -r f; do sed -i s/a/b/ \"$f\"; done")]
    [InlineData("Bash", "cat > /c/x/fix.sh <<'E'\necho x > docs/a.md\nE\nbash /c/x/fix.sh")]
    [InlineData("Bash", "git merge origin/main")]
    [InlineData("Bash", "git mv docs/a.md docs/b.md")]
    [InlineData("Bash", "curl -sSLO https://example.com/a.json")]
    [InlineData("Bash", "cmd //c \"del docs\\a.md\"")]
    [InlineData("PowerShell", "Get-ChildItem docs -Filter *.md | Remove-Item")]
    [InlineData("PowerShell", "Set-Content -Path (Join-Path $PWD 'docs/a.md') -Value x")]
    [InlineData("Bash", "touch docs/new.md")]
    [InlineData("Bash", "git checkout -- docs/a.md")]
    [InlineData("Bash", "python -c \"open('docs/a.md','w').write('x')\"")]
    [InlineData("Bash", "python -I - <<'E'\nimport re\np='docs/a.md'; s=open(p,encoding='utf-8').read()\nopen(p,'w',encoding='utf-8').write(s.replace('a','b'))\nE")]
    [InlineData("Bash", "python - <<'E'\ndef ed(p,x):\n    s=open(p).read(); open(p,'w').write(s+x)\ned('docs/a.md','y')\nE")]
    [InlineData("Bash", "python - <<'E'\nfrom pathlib import Path\nPath('docs/a.md').write_text('x')\nE")]
    [InlineData("Bash", "cat > /c/x/fix.py <<'E'\nopen('docs/a.md','w').write('x')\nE\npython /c/x/fix.py")]
    [InlineData("Bash", "node -e \"require('fs').writeFileSync('docs/a.md','x')\"")]
    [InlineData("Bash", "e(){ sed -i s/a/b/ \"$1\"; }; e docs/a.md")]
    [InlineData("Bash", "find docs -name '*.md' -delete")]
    [InlineData("PowerShell", "[IO.File]::WriteAllText('docs\\a.md', 'x')")]
    [InlineData("PowerShell", "$p = 'docs\\a.md'; [System.IO.File]::WriteAllText($p, 'x')")]
    [InlineData("PowerShell", "Remove-Item docs\\a.md")]
    // a program that reads, builds or tests, with an option or a second name that writes
    [InlineData("Bash", "dotnet restore --use-lock-file")]
    [InlineData("PowerShell", "dotnet build -bl")]
    [InlineData("Bash", "dotnet build -bl:docs/b.binlog")]
    [InlineData("Bash", "pytest --snapshot-update")]
    [InlineData("Bash", "python -m json.tool docs/a.json docs/b.json")]
    [InlineData("Bash", "uniq docs/a.md docs/b.md")]
    [InlineData("Bash", "sed -n 's/a/b/w docs/b.md' docs/a.md")]
    [InlineData("Bash", "sqlcmd -Q \"SELECT 1\" -o docs/a.txt")]
    [InlineData("Bash", "xxd -r docs/a.hex docs/a.bin")]
    [InlineData("Bash", "iconv -f latin1 -t utf-8 docs/a.md -o docs/b.md")]
    [InlineData("Bash", "curl -s -D docs/h.txt https://example.com")]
    [InlineData("Bash", "env -i sed -i s/a/b/ docs/a.md")]
    [InlineData("Bash", "nice -n 5 sed -i s/a/b/ docs/a.md")]
    [InlineData("Bash", "trap 'rm docs/a.md' EXIT")]
    [InlineData("Bash", "pip download requests -d docs/wheels")]
    [InlineData("Bash", "pip install -e .")]
    [InlineData("PowerShell", "dotnet publish src/app.cs")]
    [InlineData("Bash", "node --cpu-prof --cpu-prof-dir=docs -e \"1\"")]
    [InlineData("Bash", "perl -MFile::Copy -e 'copy(\"docs/a.md\", \"docs/b.md\") or die'")]
    [InlineData("Bash", "python -c \"import sqlite3; c = sqlite3.connect('docs/c.db'); c.execute('create table t(x)'); c.commit()\"")]
    [InlineData("Bash", "git worktree add --detach lanes/review HEAD")]
    // git's own verbs that write a file, a commit or where a branch points
    [InlineData("Bash", "git bundle create docs/a.bundle HEAD")]
    [InlineData("Bash", "git symbolic-ref HEAD refs/heads/x")]
    [InlineData("Bash", "git commit-tree HEAD^{tree} -m x")]
    [InlineData("Bash", "git write-tree")]
    [InlineData("Bash", "git update-index --add docs/a.md")]
    [InlineData("Bash", "git update-ref HEAD abc")]
    public void EveryWritingFormIsRefusedBeforeHisOk(string tool, string what)
    {
        Assert.True(Refused(tool, what));
        Assert.False(Refused(tool, what, ok: true));
    }

    /// <summary>Whether these write cannot be read off the command: they run, the repo is compared after them, and in the background, where that is too late, they wait.</summary>
    [Theory]
    [InlineData("Bash", "dotnet format")]
    [InlineData("Bash", "black .")]
    [InlineData("Bash", "npm install x")]
    [InlineData("Bash", "python -m black tools/x.py")]
    [InlineData("Bash", "node -e \"const {rmSync}=require('fs'); for (const f of list) rmSync(f)\"")]
    [InlineData("PowerShell", "[IO.File]::WriteAllText((Resolve-Path docs/a.md), 'x')")]
    public void WhatMayWriteRunsAndIsLookedAt(string tool, string what)
    {
        Assert.False(Refused(tool, what));
        Assert.True(Refused(tool, what, background: true));
        Assert.False(Refused(tool, "git status; dotnet build x", background: true));
    }

    [Theory]
    [InlineData("grep -n 'a > b' docs/a.md; echo \"sed -i s/a/b/ docs/a.md\"")]
    [InlineData("dotnet build > /c/x/build.log 2>&1; cat docs/a.md 2>/dev/null")]
    [InlineData("cat > /c/x/b.md <<'EOF'\nsed -i s/a/b/ docs/a.md\necho x > docs/a.md\nEOF")]
    [InlineData("ls docs   # > docs/a.md")]
    [InlineData("echo \"$(date) a > docs/a.md\"")]
    [InlineData("cd /c/x; (cd \"C:/VIsual Studio Projects/Operations\" && git log) > out.txt")]
    [InlineData("sed -n 1,5p docs/a.md; perl -ne 'print if /x/' docs/a.md; git apply --check /c/x/p.patch")]
    [InlineData("S=/c/x; sed -i \"1s/^[^,]*,/$(date '+%d %b'),/\" \"$S/state.md\"")]
    [InlineData("cp docs/a.md \"$(cygpath -u \"$TEMP\")/a.md\"; x=$(git log --format='%h > %s' | head -1)")]
    [InlineData("D=/c/x; cat > $D/b.js <<'E'\nconst D=process.argv[2]\nE\nnode -e 'var D=3'; cat $D/b.js > $D/../run.sh")]
    [InlineData("sed -n '/=> Foo/p' docs/a.cs; perl -ne 'print if $. > 10' docs/a.md; sed -n '/Set-Content/p' docs/a.md")]
    [InlineData("git -c core.quotepath=off add docs/a.md; git -c x=y log; git restore --staged -- docs/a.md")]
    [InlineData("sed -n 's/-i/x/p' docs/a.md; sed 's/a/b/' docs/a.md; perl -pe 's/a/i/' docs/a.md")]
    [InlineData("cp docs/a.md /c/x/")]
    [InlineData("python - <<'E'\nimport json\nprint(json.load(open('docs/a.json'))['x'])\nE")]
    [InlineData("python - <<'E'\ns=open('docs/a.md').read(); open('C:/x/out.txt','w').write(s)\nE")]
    [InlineData("python tools/SqlQuery/oq.py -q \"SELECT 1\"; Q=\"python -I tools/SqlQuery/oq.py\"; $Q \"SELECT 2\"")]
    [InlineData("dotnet build Kor.Operations.Framework -v q; dotnet test Kor.Operations.Framework.Tests")]
    [InlineData("K=C:/KOR-Operations/kor/kor.exe; $K plan-review list lanes/x/BRIEF-A.md; $K recall docs/a.md; git status; git fetch origin")]
    [InlineData("find . -path ./node_modules -prune -o -name '*.md' -print; awk 'NR>1{print $4}' docs/a.csv")]
    [InlineData("rm -rf /c/x/y; mkdir -p C:/x/z lanes/2026-12-31; pdftotext docs/a.pdf C:/x/a.txt")]
    [InlineData("uniq -c docs/a.md; uniq -f 1 docs/a.md; xxd -l 16 docs/a.md; python -m json.tool docs/a.json; sed -n '/show w x/p' docs/a.md; wmic process where \"ProcessId=1\" get Name")]
    [InlineData("curl -s -d 'a=b' https://example.com -o C:/x/a.json; sqlcmd -Q \"SELECT 1\" -o C:/x/a.txt; iconv -f latin1 -t utf-8 docs/a.md")]
    [InlineData("git symbolic-ref --short HEAD; git bundle create C:/x/a.bundle HEAD; git apply --help; dotnet build -bl:C:/x/a.binlog")]
    [InlineData("trap 'rm -rf /c/x/t' EXIT; env -i grep x docs/a.md; time -p dotnet test Kor.Operations.Framework.Tests")]
    [InlineData("pip list; pip install requests; pip download requests -d C:/x/w; node --cpu-prof --cpu-prof-dir=C:/x -e '1'; git worktree add C:/x/w HEAD; git worktree list")]
    [InlineData("python -c \"import sqlite3; print(sqlite3.connect('docs/c.db').execute('select 1').fetchall())\"")]
    public void WhatWritesNothingInARepoIsNotRefused(string reads)
    {
        Assert.False(Refused("Bash", reads));
        Assert.True(Refused("Bash", reads + "\ncd \"C:/VIsual Studio Projects/Operations\"; echo x > docs/z.md"));
    }

    [Fact]
    public void ACdInsideParenthesesEndsWithThem()
    {
        Assert.True(Refused("Bash", "(cd /c/x && ls) > out.txt"));
        Assert.False(Refused("Bash", "(cd \"C:/VIsual Studio Projects/Operations\" && ls) > out.txt", cwd: @"C:\x"));
    }

    [Theory]
    [InlineData("lanes/2026-12-31/BRIEF-X.md", "lanes/2026-12-31/BRIEF-X.sql")]
    [InlineData("docs/codex/CODEX-X.md", "docs/CODEX-X.md")]
    [InlineData("lanes/2026-12-31/PROGRESS.txt", "lanes/2026-12-31/HANDOVER-X.md")]
    [InlineData("lanes/notes.md", "lanes/2026-12-31/STATE-X.md")]
    public void PlansAndNotesAreFree(string free, string not)
    {
        Assert.False(Refused("Write", free));
        Assert.True(Refused("Write", not));
    }

    [Fact]
    public void AHandoverIsFreeOnlyWhenHeAskedForOne()
    {
        Assert.True(Refused("Edit", "docs/HANDOVER.md", said: "Shouldn't you be looking at the framework???"));
        Assert.False(Refused("Edit", "docs/HANDOVER.md", said: "we need to hand over"));
        Assert.True(Refused("Edit", "docs/a.md", said: "we need to hand over"));
    }

    [Fact]
    public void OutsideTheReposAndWhatGitIgnoresAreFree()
    {
        Assert.False(Refused("Write", @"C:\x\a.md"));
        Assert.False(Refused("Bash", "echo x > out/a.txt", ignored: "out/a.txt"));
        Assert.True(Refused("Bash", "echo x > out/a.txt; echo x > docs/a.md", ignored: "out/a.txt"));
    }

    /// <summary>Git ignores it, and it can switch the lock off; so can the one in his own folder, and the kept lists hold his ok.</summary>
    [Fact]
    public void WhatHoldsTheLockWaitsToo()
    {
        Assert.True(Refused("Write", ".claude/settings.local.json", ignored: ".claude/settings.local.json"));
        Assert.True(Refused("Bash", "echo '{}' > .claude/settings.local.json", ignored: ".claude/settings.local.json"));
        Assert.False(Refused("Write", ".claude/other.local.json", ignored: ".claude/other.local.json"));
        var live = WriteLock.Live();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.NotNull(live.RepoOf(Path.Combine(home, ".claude", "settings.json")));
        Assert.NotNull(live.RepoOf(Path.Combine(home, ".claude", "settings.local.json")));
        Assert.Null(live.RepoOf(Path.Combine(home, ".claude", "a.json")));
        Assert.NotNull(live.RepoOf(JobList.FileOf("lead")));
        Assert.NotNull(live.RepoOf(Path.Combine(_dir, "changed-lead.json")));
        Assert.Null(live.RepoOf(Path.Combine(_dir, "a.json")));
    }

    /// <summary>A helper writes as it likes, so a passed brief is not enough: he has typed ok to the lead's list.</summary>
    [Theory]
    [InlineData("general-purpose", JobList.State.Waiting, true)]
    [InlineData("general-purpose", JobList.State.NoList, true)]
    [InlineData("general-purpose", JobList.State.Ended, true)]
    [InlineData("general-purpose", JobList.State.Ok, false)]
    [InlineData("statusline-setup", JobList.State.Waiting, true)]
    [InlineData("Explore", JobList.State.Waiting, false)]
    public void AHelperWaitsForHisOkToo(string kind, JobList.State list, bool refused)
    {
        string? Launch(JobList.Standing? job, string? agent = null) => PlanReviewGate.Decide(JsonSerializer.SerializeToElement(new { session_id = "s", cwd = Repo, agent_id = agent, tool_name = "Agent", tool_input = new { prompt = "x", subagent_type = kind } }),
            _ => "GO", new WriteLock.Facts(_ => Repo, (_, _) => new HashSet<string>(), _ => job, _ => null, (_, _, _) => { }));
        Assert.Equal(refused, Launch(new("x", list)) is not null);
        Assert.Null(Launch(null));                   // nobody is there to say ok
        Assert.Null(Launch(new("x", list), "a1"));   // a helper's own helper
    }

    [Fact]
    public void AHelpersCallIsNotJudgedHere()
    {
        Assert.False(Refused("Edit", "docs/a.md", agent: "a107e8802d600b344"));
        Assert.True(Refused("Edit", "docs/a.md"));
    }

    [Fact]
    public void ANoteWrittenByAProgramIsFreeToo()
    {
        Assert.False(Refused("PowerShell", @"$f=""C:\VIsual Studio Projects\Operations\lanes\n.md""; $t=[IO.File]::ReadAllText($f); [IO.File]::WriteAllText($f, ""see docs/a.md "" + $t)"));
        Assert.True(Refused("PowerShell", @"$f=""C:\VIsual Studio Projects\Operations\docs\a.md""; $t=[IO.File]::ReadAllText($f); [IO.File]::WriteAllText($f, ""see lanes/n.md "" + $t)"));
        Assert.False(Refused("Bash", "python - <<'E'\nf='lanes/n.md'; s=open(f).read(); open(f,'w').write(s+'docs/a.md')\nE"));
    }

    [Fact]
    public void APreviewWritesNothing()
    {
        Assert.False(Refused("PowerShell", "Copy-Item docs/a.md docs/b.md -WhatIf"));
        Assert.True(Refused("PowerShell", "Copy-Item docs/a.md docs/b.md"));
    }

    /// <summary>The lock guards the repos the settings list wires, each one of them that is on this PC.</summary>
    [Fact]
    public void ItGuardsAllEightRepos()
    {
        Assert.Equal(8, Reviewer.SearchRepos.Length);
        Assert.Equal(Reviewer.SearchRepos.Order(), Enroll.HookList.Repos.Select(r => r.Module).Order());
        Assert.All(Enroll.HookList.Repos, r => Assert.Contains("plan-review", r.Checks));
        foreach (var repo in Reviewer.SearchRepos.Select(r => Path.Combine(Reviewer.SearchRoot, r)).Where(Directory.Exists)) Assert.Equal(repo, WriteLock.Live().RepoOf(Path.Combine(repo, "a.cs")), ignoreCase: true);
    }

    [Fact]
    public void ACommitIsJudgedByWhatItHolds()
    {
        Assert.True(Refused("Bash", "git commit -m x", staged: ["docs/a.md"]));
        Assert.False(Refused("Bash", "git commit -m x", staged: ["lanes/n.md"]));
        Assert.False(Refused("Bash", "git add lanes/n.md && git commit -m x", staged: []));
        Assert.True(Refused("Bash", "git add docs/a.md && git commit -m x", staged: ["lanes/n.md"]));
        Assert.True(Refused("Bash", "git add -A && git commit -m x", staged: []));
        Assert.False(Refused("Bash", "git commit --amend -m x", staged: []));
        // Codex, 31 Dec: a commit that names its files takes them unstaged, and leaves what else is staged out
        Assert.True(Refused("Bash", "git commit -m 'Fix typo' -- docs/a.md", staged: []));
        Assert.True(Refused("Bash", "git commit -qm 'Fix typo' docs/a.md", staged: []));
        Assert.False(Refused("Bash", "git commit -m 'a note' -- lanes/n.md", staged: ["docs/a.md"]));
        Assert.True(Refused("Bash", "git commit -F /c/x/m.txt -- $P", staged: []));
        Assert.False(Refused("Bash", "git commit -F /c/x/m.txt", staged: []));
        Assert.True(Refused("Bash", "git commit -m \"$(cat <<'EOF'\na (b) note\nEOF\n)\" -- docs/a.md && git log -1", staged: []));
        Assert.False(Refused("Bash", "git commit -m \"$(cat <<'EOF'\na (b) note\nEOF\n)\" && git log -1", staged: []));
        Assert.True(Refused("Bash", "P='lanes/n.md docs/a.md'; git commit -m x -- $P", staged: []));
        Assert.False(Refused("Bash", "P='lanes/n.md lanes/m.txt'; git commit -m x -- $P", staged: []));
        Assert.False(Refused("Bash", "git -c user.name=x add lanes/n.md && git -c user.name=x commit -m x", staged: []));
        Assert.True(Refused("Bash", "git -C \"C:/VIsual Studio Projects/Operations\" -c user.name=x commit -m x", staged: ["docs/a.md"], cwd: @"C:\x"));
        // a redirect and a heredoc's tag are no file names
        Assert.False(Refused("Bash", "git add lanes/n.md && git commit -q -F - <<'E' 2>/dev/null\nnote\nE", staged: []));
        Assert.True(Refused("Bash", "git add -u && git commit -q -F - <<'E'\nnote\nE", staged: []));
        Assert.True(Refused("Bash", "git add docs/a.md; git commit -q -F \"$(cygpath -w \"$D/m.txt\")\" 2>/dev/null", staged: []));
        Assert.False(Refused("Bash", "git add lanes/n.md; git commit -q -F \"$(cygpath -w \"$D/m.txt\")\" 2>/dev/null", staged: []));
        // what the same command stages before it
        Assert.True(Refused("Bash", "git rm -q docs/a.md && git commit -m x", staged: []));
        Assert.True(Refused("Bash", "git ls-files -m | xargs git add && git commit -m x", staged: []));
        Assert.True(Refused("Bash", "git reset --soft HEAD~2; git commit -m x", staged: []));
        Assert.False(Refused("Bash", "git add \"\" lanes/n.md && git commit -m x", staged: []));
        Assert.False(Refused("Bash", "git commit -m x", staged: ["docs/a.md"], ok: true));
        Assert.False(Refused("Bash", "echo 'git commit -m x'; git log --grep commit; git commit --dry-run"));
    }

    // ---- the hook itself, in this checkout -------------------------------------------------------------------------------------------

    private static string Here()
    {
        var d = AppContext.BaseDirectory.TrimEnd('\\');
        while (!Path.Exists(Path.Combine(d, ".git"))) d = Path.GetDirectoryName(d)!;
        return d;
    }

    /// <summary>Needs this code to stand in one of the eight repos or a worktree of one: skipped, and said so, in any other copy.</summary>
    private sealed class InARepoFactAttribute : FactAttribute
    {
        public InARepoFactAttribute() { if (WriteLock.Checkout(Path.Combine(AppContext.BaseDirectory, "a.md")) is null) Skip = "this copy of the code stands in none of the KOR repos"; }
    }

    // tried on a throwaway repo behind the sandbox's switch, so it is the same everywhere this runs; with more given, on this checkout
    private string? _repo;
    private string OwnRepo => _repo ??= TempRepo();

    private string Hook(string transcript, string what, string tool = "Edit", params string[] more)
    {
        var o = new StringWriter();
        var payload = JsonSerializer.Serialize(new { hook_event_name = "PreToolUse", session_id = "lead", transcript_path = transcript, cwd = more.Length > 0 ? Here() : OwnRepo, tool_name = tool, tool_input = tool == "Edit" ? (object)new { file_path = what } : new { command = what } });
        string[] args = ["plan-review", "--hook", "--no-log", "--cache-dir", _dir, .. more.Length > 0 ? more.Where(m => m.Length > 0) : ["--sandbox", Path.Combine(_dir, "box")]];
        Assert.Equal(0, Cli.Program.Run(args, () => payload, o, new StringWriter(), Path.Combine(_dir, "errors.log")));
        return o.ToString();
    }

    private const string List = "- A page that shows the hours\n- A button that prints it\n- The old page is gone";
    private DateTimeOffset _at;

    private string Line(string who, string text, string entry = "cli") => JsonSerializer.Serialize(new { type = who, uuid = Guid.NewGuid().ToString(), promptSource = entry == "cli" ? "typed" : "sdk", entrypoint = entry, sessionId = "lead", timestamp = Now(),
        message = new { role = who, content = who == "user" ? (object)text : new[] { new { type = "text", text } } } }) + "\n";

    /// <summary>Later than every line before it, and than the list that was kept.</summary>
    private DateTimeOffset Now()
    {
        while (DateTimeOffset.UtcNow <= _at) Thread.Sleep(1);
        return _at = DateTimeOffset.UtcNow;
    }

    private string Transcript(int paddingMb = 0, params string[] lines)
    {
        var path = Path.Combine(_dir, $"t{paddingMb}.jsonl");
        using var w = new StreamWriter(path);
        w.Write(Line("user", "fix it"));
        foreach (var l in lines) w.Write(l);
        var line = JsonSerializer.Serialize(new { type = "assistant", entrypoint = "cli", text = new string('x', 1 << 20) }) + "\n";
        for (var i = 0; i < paddingMb; i++) w.Write(line);
        return path;
    }

    private void Keep(string list, StringWriter? said = null)
    {
        var (file, was) = (Path.Combine(_dir, "BRIEF-A.md"), Environment.GetEnvironmentVariable("CLAUDE_CODE_SESSION_ID"));
        File.WriteAllText(file, list + "\n\nSources: none");
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", "lead");
        try { Assert.Equal(0, Cli.Program.Run(["plan-review", "list", file], () => null, said ?? new StringWriter(), new StringWriter(), Path.Combine(_dir, "errors.log"))); }
        finally { Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", was); }
    }

    private bool Locked(string transcript, params string[] more) => Hook(transcript, "docs/a.md", "Edit", more).Contains("\"deny\"");

    [Fact]
    public void TheHookRefusesUntilHeTypedOkToTheListHeWasShown()
    {
        Assert.True(Locked(Transcript()));
        Assert.Equal("", Hook(Transcript(), "out/a.txt"));   // git ignores it
        Keep(List);
        var shown = Line("assistant", "Here is what you get:\n\n1. **A page that shows the hours**\n2. A button that prints it\n3. The old page is gone\n\nok?");
        Assert.True(Locked(Transcript(0, shown)));
        Assert.True(Locked(Transcript(0, shown, Line("user", "ok but drop the button"))));
        Assert.True(Locked(Transcript(0, Line("assistant", "I will fix the page."), Line("user", "ok"))));   // the list was never shown
        Assert.True(Locked(Transcript(0, Line("user", "ok"), shown)));
        Assert.False(Locked(Transcript(0, shown, Line("user", "Ok!\nand be quick"))));
        // shown once is shown: a question and a short answer may stand before his ok (met live, 1 Jan)
        Assert.False(Locked(Transcript(0, shown, Line("user", "what are you asking? tldr"), Line("assistant", "Whether I may start."), Line("user", "ok"))));
        // what he types after it locks nothing
        var open = new[] { shown, Line("user", "ok"), Line("assistant", "Working."), Line("user", "why so slow??? no!!") };
        Assert.False(Locked(Transcript(0, open)));
    }

    /// <summary>Another list, the first one taken up again and a part of it too, needs to be shown and needs an ok of its own.</summary>
    [Fact]
    public void AnotherListNeedsAnotherOk()
    {
        Keep(List);
        var open = new[] { Line("assistant", List + "\n- A fourth thing"), Line("user", "ok") };
        Assert.False(Locked(Transcript(0, open)));
        foreach (var other in new[] { List + "\n- A fourth thing", List, List[..List.LastIndexOf('\n')] + "\n- The old page is" })
        {
            Keep(other);
            Assert.True(Locked(Transcript(0, open)));
            Assert.True(Locked(Transcript(0, [.. open, Line("user", "ok")])));   // not shown since it was kept
            Assert.False(Locked(Transcript(0, [.. open, Line("assistant", other), Line("user", "ok")])));
        }
    }

    /// <summary>Lines he saw before they were kept as the list were no list yet.</summary>
    [Fact]
    public void AReplyBeforeTheListWasKeptDidNotShowIt()
    {
        var early = Line("assistant", List);
        Keep(List);
        var keeps = JsonSerializer.Serialize(new { type = "assistant", entrypoint = "cli", sessionId = "lead", timestamp = Now(), message = new { role = "assistant", content = new[] { new { type = "tool_use", id = "t1", name = "Bash", input = new { command = "kor plan-review list x" } } } } }) + "\n";
        Assert.True(Locked(Transcript(0, early, Line("user", "go on"), keeps, Line("assistant", "ok?"), Line("user", "ok"))));
        Assert.True(Locked(Transcript(0, early, keeps, Line("assistant", "ok?"), Line("user", "ok"))));
        Assert.False(Locked(Transcript(0, Line("assistant", List), Line("assistant", "ok?"), Line("user", "ok"))));
    }

    // ---- the job's end ---------------------------------------------------------------------------------------------------------------

    private const string Done = "All done.\n\n- [x] **A page that shows the hours**: open it at /hours\n- [x] A button that prints it - top right\n- [X] The old page is gone (git log 1a2b)\n\nAnything else?";

    private string Stop(string transcript, string reply, bool sentBack = false)
    {
        var o = new StringWriter();
        Cli.Program.StopReply(Cli.Program.Options.Parse(["recall"]), "lead", transcript, reply, o, Path.Combine(_dir, "errors.log"), () => sentBack);
        return o.ToString();
    }

    [Fact]
    public void ATickedListEndsTheJobAndTheNextWriteNeedsANewList()
    {
        Keep(List);
        var said = new List<string> { Line("assistant", List), Line("user", "ok") };
        string T() => Transcript(0, [.. said]);
        void Ends(string reply, bool ends, bool sentBack = false) { Stop(T(), reply, sentBack); Assert.Equal(ends, Locked(T())); }
        Ends(Done.Replace("- [X] The", "- [ ] The"), false);   // one line is not ticked
        Ends(Done.Replace(" (git log 1a2b)", ""), false);       // one has no proof
        Ends("1. [x] A page that shows the hours\n2. [x] A button that prints it\n3. [x] The old page is gone\nAll done.", false);   // the next line is none
        Ends("Done: " + List, false);
        said.Add(Line("user", "thanks. why so slow??? fuck!!"));   // nothing he types ends it
        Ends("Sorry.", false);
        Ends(Done, false, sentBack: true);                         // he has not seen it
        Ends(Done, true);
        said.Add(Line("user", "ok"));                              // the old ok, or one more, opens nothing
        Assert.True(Locked(T()));
        Assert.Contains("needs its own list", Hook(T(), "docs/a.md"));
        Keep(List);                                                // the same words are a new list too
        Assert.True(Locked(T()));
        said.AddRange([Line("assistant", List), Line("user", "go")]);
        Assert.False(Locked(T()));
    }

    /// <summary>The real hook at Stop: what Claude Code hands it ends the job, also when the message was sent back once before.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheStopHookEndsIt(bool again)
    {
        Keep(List);
        var t = Transcript(0, Line("assistant", List), Line("user", "ok"));
        Assert.False(Locked(t));
        var payload = JsonSerializer.Serialize(new { hook_event_name = "Stop", session_id = "lead", transcript_path = t, cwd = OwnRepo, stop_hook_active = again, last_assistant_message = Done });
        Assert.Equal(0, Cli.Program.Run(["recall", "--push-back", "--no-log", "--hook"], () => payload, new StringWriter(), new StringWriter(), Path.Combine(_dir, "errors.log")));
        Assert.True(Locked(t));
    }

    [Fact]
    public void BoxesShownBeforeHisOkEndNothing()
    {
        Keep(List);
        var shown = Line("assistant", List);
        Stop(Transcript(0, shown), Done);
        Assert.False(Locked(Transcript(0, shown, Line("user", "ok"))));
    }

    [Fact]
    public void AnEndThatCannotBeKeptIsToldToHim()
    {
        Keep(List);
        var t = Transcript(0, Line("assistant", List), Line("user", "ok"));
        using var held = new FileStream(JobList.FileOf("lead") + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        Assert.Contains("still stands for the next one", Stop(t, Done));
    }

    // ---- the look after a call ---------------------------------------------------------------------------------------------------------

    // the look reads the real transcripts of this PC: names nobody else can name
    private readonly string _z = "z" + Guid.NewGuid().ToString("N")[..10];

    private string TempRepo()
    {
        var repo = Path.Combine(_dir, "box", "r" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(Path.Combine(repo, "docs"));
        foreach (var n in new[] { $"{_z}1.md", $"{_z}2.md", $"{_z}3.md" }) File.WriteAllText(Path.Combine(repo, "docs", n), "as it was\n");
        File.WriteAllText(Path.Combine(repo, ".gitignore"), "out/\n.claude/settings.local.json\n");
        G(repo, "init", "-q"); G(repo, "config", "core.autocrlf", "false"); G(repo, "add", "-A"); Save(repo, "start");
        return repo;
    }

    private static void G(string repo, params string[] args) { var r = Git.Exec(repo, TimeSpan.FromSeconds(30), args); Assert.True(r.Ok, string.Join(' ', args) + r.Stderr); }
    private static void Save(string repo, string what) => G(repo, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "--allow-empty", "-am", what);

    /// <summary>One shell call as Claude Code makes it: the hook before, what the call does, the hook after. Gives what each hook said.</summary>
    private (string Before, string After) Call(string repo, string transcript, string command, Action does, string tool = "Bash")
    {
        var id = "toolu_" + Guid.NewGuid().ToString("N");
        string Run(string ev, params string[] args)
        {
            var o = new StringWriter();
            var payload = JsonSerializer.Serialize(new { hook_event_name = ev, session_id = "lead", tool_use_id = id, transcript_path = transcript, cwd = repo, tool_name = tool, tool_input = tool == "Edit" ? (object)new { file_path = command } : new { command }, tool_response = new { stdout = "" } });
            Assert.Equal(0, Cli.Program.Run([.. args, "--hook"], () => payload, o, new StringWriter(), Path.Combine(_dir, "errors.log")));
            return o.ToString();
        }
        var before = Run("PreToolUse", "plan-review", "--no-log", "--cache-dir", _dir, "--sandbox", Path.Combine(_dir, "box"));
        if (before.Contains("\"deny\"")) return (before, "");
        does();
        return (before, Run("PostToolUse", "capture-tool", "--only", "sample"));
    }

    [Fact]
    public void AFileChangedWithoutAnOkIsToldAndOnlyReadingGoesOnUntilItIsPutBack()
    {
        var (repo, t) = (TempRepo(), Transcript());
        Keep(List);
        string F(string n) => Path.Combine(repo, "docs", n);
        var said = Call(repo, t, "sometool .", () => File.WriteAllText(F($"{_z}1.md"), "changed\n"));
        Assert.Contains($"docs/{_z}1.md", said.After);
        Assert.Contains("has not typed ok", said.After);
        Assert.Contains($"docs/{_z}1.md was changed without", Call(repo, t, "sometool .", () => { }).Before);
        Assert.Contains("\"deny\"", Call(repo, t, $"docs/{_z}2.md", () => { }, "Edit").Before);
        Assert.Equal(("", ""), Call(repo, t, $"grep -n x docs/{_z}1.md; dotnet test x", () => { }));
        Assert.Contains("\"deny\"", Call(repo, t, $"git restore -- docs/{_z}1.md docs/{_z}2.md", () => { }).Before);   // more than what was changed
        Assert.Equal("", Call(repo, t, $"git restore -- docs/{_z}1.md", () => G(repo, "restore", "--", $"docs/{_z}1.md")).Before);
        Assert.Equal(("", ""), Call(repo, t, "sometool .", () => { }));
        // and his ok opens it as well
        Call(repo, t, "sometool .", () => File.WriteAllText(F($"{_z}1.md"), "changed\n"));
        var ok = Transcript(0, Line("assistant", List), Line("user", "ok"));
        Assert.Equal(("", ""), Call(repo, ok, "sometool .", () => File.WriteAllText(F($"{_z}2.md"), "changed\n")));
    }

    [Fact]
    public void EachKindOfChangeIsSeenAndWhatIsFreeIsNot()
    {
        var (repo, t) = (TempRepo(), Transcript());
        Keep(List);
        string P(string rel) { Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(repo, rel))!); return Path.Combine(repo, rel); }
        void Seen(string rel, Action does)
        {
            var told = Call(repo, t, "sometool .", does).After;
            if (rel.Length == 0) Assert.Equal("", told); else Assert.Contains(rel, told);
            if (File.Exists(Path.Combine(_dir, "changed-lead.json"))) File.Delete(Path.Combine(_dir, "changed-lead.json"));   // each one by itself
        }
        Seen($"docs/{_z}-new.md", () => File.WriteAllText(P($"docs/{_z}-new.md"), "x"));
        Seen($"docs/{_z}2.md", () => File.Delete(P($"docs/{_z}2.md")));
        Seen($"docs/{_z}-new.md (changed before, too)", () => File.WriteAllText(P($"docs/{_z}-new.md"), "y"));   // it was there before, and is another now
        Seen("the commit it is on", () => { File.AppendAllText(P($"docs/{_z}3.md"), "more"); Save(repo, "a commit"); });
        Seen("", () => { File.WriteAllText(P("lanes/note.md"), "x"); G(repo, "add", "lanes/note.md"); G(repo, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", "a note", "--", "lanes/note.md"); });
        Seen(".claude/settings.local.json", () => File.WriteAllText(P(".claude/settings.local.json"), "{}"));   // git ignores it, and it can switch the lock off
        Seen("", () => { });
        Seen("", () => G(repo, "add", "-A"));   // staging what was there changes no file
        Seen("", () => File.WriteAllText(P("out/x.txt"), "x"));
        Seen("", () => File.WriteAllText(P("lanes/n.md"), "x"));
        // a reader that turns out to write is seen too
        Assert.Contains($"docs/{_z}3.md", Call(repo, t, "git status", () => File.WriteAllText(P($"docs/{_z}3.md"), "x")).After);
    }

    /// <summary>What another session or a helper names in a call of its own is not this session's; a file nobody names is.</summary>
    [Fact]
    public void AnotherSessionsChangeIsNotBlamedOnThisOne()
    {
        var repo = TempRepo();
        var projects = Path.Combine(_dir, "projects", "x");
        Directory.CreateDirectory(Path.Combine(projects, "lead", "subagents"));
        string Edit(string file, DateTimeOffset at) => JsonSerializer.Serialize(new { type = "assistant", timestamp = at, message = new { content = new[] { new { type = "tool_use", name = "Edit", input = new { file_path = file } } } } }) + "\n";
        string? After(string changed)
        {
            RepoLook.Take("lead", "c", "x", [repo]);
            File.AppendAllText(Path.Combine(repo, "docs", changed), "more\n");
            return RepoLook.After("lead", "c", Path.Combine(projects, "lead.jsonl"), Path.Combine(_dir, "projects"));
        }
        File.WriteAllText(Path.Combine(projects, "other.jsonl"), Edit($"C:/another/docs/{_z}3.md", DateTimeOffset.UtcNow) + Edit($"{repo}/docs/{_z}1.md", DateTimeOffset.UtcNow) + Edit($"{repo}/docs/{_z}3.md", DateTimeOffset.UtcNow.AddHours(-3)));
        File.WriteAllText(Path.Combine(projects, "lead", "subagents", "agent-a.jsonl"), Edit($"{repo}/docs/{_z}2.md", DateTimeOffset.UtcNow));
        File.AppendAllText(Path.Combine(projects, "other.jsonl"), Edit($"{repo}/docs/{_z}3.md", DateTimeOffset.UtcNow).Replace("\"Edit\"", "\"Read\""));   // reading it changed nothing
        File.WriteAllText(Path.Combine(projects, "lead.jsonl"), Edit($"{repo}/docs/{_z}3.md", DateTimeOffset.UtcNow));
        Assert.Null(After($"{_z}1.md"));
        Assert.Null(After($"{_z}2.md"));
        Assert.Contains($"docs/{_z}3.md", After($"{_z}3.md"));   // the other one's call was hours ago, and its own call is its own
    }

    /// <summary>A look that fails right after the call is said, and made up for before the next call that may write.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALookThatFailedAfterTheCallIsMadeUpFor(bool gitSaysNo)
    {
        var (repo, t) = (TempRepo(), Transcript());
        Keep(List);
        var said = Call(repo, t, "sometool .", () =>
        {
            File.WriteAllText(Path.Combine(repo, "docs", $"{_z}1.md"), "changed\n");
            Git.TestRunner.Value = (_, _, _) => gitSaysNo ? new Git.Result(128, "", false) : throw new InvalidOperationException("a fault");
        });
        Git.TestRunner.Value = null;
        Assert.Contains("could NOT be looked at", said.After);
        Assert.Contains($"docs/{_z}1.md was changed without", Call(repo, t, "sometool .", () => { }).Before);
    }

    /// <summary>A write waits for somebody who reads the file, and when he does not let go it leaves nothing half done behind.</summary>
    [Fact]
    public async Task AWriteWaitsForAReader()
    {
        var path = SessionFile.Path_("list", "held");
        SessionFile.Write(path, new List<string> { "a" });
        var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var letsGo = Task.Run(async () => { await Task.Delay(300); reader.Dispose(); });
        SessionFile.Write(path, new List<string> { "b" });
        await letsGo;
        Assert.Equal(["b"], SessionFile.Read<List<string>>(path)!);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.ThrowsAny<Exception>(() => SessionFile.Write(path, new List<string> { "c" }));
        Assert.Equal([path], Directory.GetFiles(_dir, "list-held*"));
    }

    [Fact]
    public async Task TwoLooksAtOnceLoseNoChange()
    {
        var repos = Enumerable.Range(0, 6).Select(_ => TempRepo()).ToList();
        for (var i = 0; i < repos.Count; i++)
        {
            RepoLook.Take("lead", "c" + i, "x", [repos[i]]);
            File.WriteAllText(Path.Combine(repos[i], "docs", $"{_z}1.md"), "changed\n");
        }
        await Task.WhenAll(repos.Select((_, i) => Task.Run(() => RepoLook.After("lead", "c" + i, null, _dir))));
        Assert.Equal(repos.Count, RepoLook.Open("lead").Count);
    }

    [Fact]
    public void WhenItCannotLookBeforeWhatMayWriteWaitsAndReadingGoesOn()
    {
        Keep(List);
        var t = Transcript();
        Git.TestRunner.Value = (_, _, args) => args.Contains("status") ? new Git.Result(128, "", false) : null;
        try
        {
            Assert.Contains("cannot be read", Hook(t, "sometool .", "Bash"));
            Assert.Equal("", Hook(t, "git log -1", "Bash"));
        }
        finally { Git.TestRunner.Value = null; }
    }

    // ---- when something cannot be read -----------------------------------------------------------------------------------------------

    [Fact]
    public void AListFileThatCannotBeReadStaysShutAndTheSameWordsOpenItAgain()
    {
        Keep(List);
        var t = Transcript(0, Line("assistant", List), Line("user", "ok"));
        Assert.False(Locked(t));
        foreach (var half in new[] { "{\"Text\":\"- A pa", "", "{}" })
        {
            File.WriteAllText(JobList.FileOf("lead"), half);
            Assert.True(Locked(t));
            Assert.Contains("cannot be read", Hook(t, "docs/a.md"));
        }
        Keep(List);
        Assert.False(Locked(t));
    }

    [Fact]
    public void WithoutATranscriptTheKeptListDecides()
    {
        var none = Path.Combine(_dir, "none.jsonl");
        var said = Hook(none, "docs/a.md");   // no list: whether he is there at all cannot be known
        Assert.DoesNotContain("\"deny\"", said);
        Assert.Contains("NOT looked at", said);
        Keep(List);
        Assert.True(Locked(none));
        Assert.False(Locked(Transcript(0, Line("assistant", List), Line("user", "ok"))));
        Assert.Equal("", Hook(none, "docs/a.md"));   // the ok that was seen holds
        Stop(none, Done);
        Assert.True(Locked(none));
    }

    /// <summary>A half-written last line is none of his.</summary>
    [Fact]
    public void AHalfWrittenLineIsNoOk()
    {
        Keep(List);
        var (shown, ok) = (Line("assistant", List), Line("user", "ok"));
        Assert.True(Locked(Transcript(0, shown, ok[..^20])));
        Assert.False(Locked(Transcript(0, shown, ok, ok[..^20])));
    }

    [Fact]
    public void AnOkThatCannotBeStoredStillOpens()
    {
        Keep(List);
        var t = Transcript(0, Line("assistant", List), Line("user", "ok"));
        using (new FileStream(JobList.FileOf("lead") + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) Assert.Equal("", Hook(t, "docs/a.md"));
        Assert.Null(JobList.Of("lead")!.Ok);
        Assert.Equal("", Hook(t, "docs/a.md"));
        Assert.NotNull(JobList.Of("lead")!.Ok);
    }

    /// <summary>A call that saw the old ok and stores it late never puts the old list back over a new one.</summary>
    [Fact]
    public async Task TwoThatWriteAtOnceLoseNothing()
    {
        for (var round = 0; round < 15; round++)
        {
            Keep(List);
            var t = Transcript(0, Line("assistant", List), Line("user", "ok"));
            var reads = Enumerable.Range(0, 8).Select(_ => Task.Run(() => JobList.Read("lead", t, false))).ToList();
            Keep(List + "\n- A fourth thing " + round);
            await Task.WhenAll(reads);
            Assert.EndsWith("A fourth thing " + round, JobList.Of("lead")!.Text);
            Assert.Null(JobList.Of("lead")!.Ok);
        }
        Assert.Equal(["list-lead.json"], Directory.GetFiles(_dir, "list-lead*").Select(Path.GetFileName));   // nothing half done is left
    }

    /// <summary>A fault nobody foresaw: shut with a list that waits, through and said without one.</summary>
    [Fact]
    public void WhenItCannotLookAListThatWaitsStaysShut()
    {
        var (t, _) = (Transcript(), OwnRepo);
        Git.TestRunner.Value = (_, _, _) => throw new InvalidOperationException("a fault");
        try
        {
            Assert.Contains("NOT looked at", Hook(t, "docs/a.md"));
            Keep(List);
            Assert.True(Locked(t));
            Assert.False(Locked(Transcript(0, Line("assistant", List), Line("user", "ok"))));
        }
        finally { Git.TestRunner.Value = null; }
    }

    /// <summary>The sandbox's switch: a headless session's ok counts only behind it, and there only the folders under it are judged.</summary>
    [InARepoFact]
    public void AHeadlessOkCountsOnlyBehindTheSandboxSwitch()
    {
        Keep(List);
        var shown = Line("assistant", List);
        Assert.True(Locked(Transcript(0, shown, Line("user", "ok", "sdk-cli")), ""));
        Assert.False(Locked(Transcript(0, shown, Line("user", "ok", "sdk-cli")), "--sandbox", Here()));
        Assert.True(Locked(Transcript(0, shown, Line("user", "hm", "sdk-cli")), "--sandbox", Here()));
        Assert.False(Locked(Transcript(0, shown, Line("user", "hm")), "--sandbox", @"C:\x"));
    }

    [Fact]
    public void WhenGitCannotSayTheLockStaysShut()
    {
        var t = Transcript();
        foreach (var (verb, tool, what) in new[] { ("check-ignore", "Edit", "out/a.txt"), ("diff", "Bash", "git commit -m x") })
        {
            var asked = false;
            Git.TestRunner.Value = (_, _, args) => args.Contains(verb) && (asked = true) ? new Git.Result(128, "", false) : null;
            try { Assert.Contains("\"deny\"", Hook(t, what, tool)); Assert.True(asked, verb); }
            finally { Git.TestRunner.Value = null; }
        }
    }

    /// <summary>Past the 32 MB that are read: an ok that was seen holds, and a list without one stays locked.</summary>
    [Fact]
    public void PastWhatIsReadAnOldOkHoldsAndAnOpenListStaysLocked()
    {
        Keep(List);
        var (shown, ok) = (Line("assistant", List), Line("user", "ok"));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(Locked(Transcript(110, shown, ok)));   // never seen while it could be read
        Assert.False(Locked(Transcript(20, shown, ok)));
        Assert.False(Locked(Transcript(110, shown, ok)));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30));
    }

    [Theory]
    [InlineData("ok", true)]
    [InlineData("Ok", true)]
    [InlineData("OK!", true)]
    [InlineData("yes.", true)]
    [InlineData("Yes!!!", true)]
    [InlineData("go", true)]
    [InlineData(" GO ", true)]
    [InlineData("LFG", true)]
    [InlineData("lfg!!", true)]
    [InlineData("ok\r\nand mind the second line", true)]
    [InlineData("ok?", false)]
    [InlineData("ok go", false)]
    [InlineData("okay", false)]
    [InlineData("yes please", false)]
    [InlineData("go ahead", false)]
    [InlineData("ok but change line 3", false)]
    [InlineData("go - but not the button", false)]
    [InlineData("no\nok", false)]
    [InlineData("\"ok\"", false)]
    [InlineData("no", false)]
    [InlineData("", false)]
    public void HisOkIsOneOfFourWordsAloneOnTheFirstLine(string message, bool ok) => Assert.Equal(ok, HisOk.Is(message));

    /// <summary>The session can only ask for the four words if it is told them.</summary>
    [Fact]
    public void TheRefusalAndKeptSayTheFourWords()
    {
        var kept = new StringWriter();
        Keep(List, kept);
        Assert.Contains(HisOk.Words, kept.ToString());
        Assert.Contains("[x]", kept.ToString());
        foreach (var state in new[] { JobList.State.NoList, JobList.State.Waiting, JobList.State.Ended })
            Assert.Contains(HisOk.Words, WriteLock.Refuse(JsonSerializer.SerializeToElement(new { session_id = "s", cwd = Repo, tool_name = "Edit", tool_input = new { file_path = "docs/a.md" } }),
                new WriteLock.Facts(_ => Repo, (_, _) => new HashSet<string>(), _ => new("x", state), _ => null, (_, _, _) => { })));
    }

    [Theory]
    [InlineData("- one\n- two", "3 to 8 lines")]
    [InlineData("1\n2\n3\n4\n5\n6\n7\n8\n9", "3 to 8 lines")]
    [InlineData("- one\n- two\n- a b c d e f g h i j k l m n o p q r s t u", "at most 20 words")]
    [InlineData("1. one\n\n2. two\n3. three", null)]
    public void TheProgramCountsTheLinesAndWords(string list, string? fault)
    {
        if (fault is null) Assert.Null(JobList.Fault(list)); else Assert.Contains(fault, JobList.Fault(list));
    }
}
