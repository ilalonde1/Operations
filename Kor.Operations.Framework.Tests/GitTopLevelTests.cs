using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enroll;
using Kor.Operations.Framework.Records;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>Best-effort discovery keeps its base null/skip contract; absence decisions use the checked form.
/// Injects outcomes at the actual git branch, not filesystem probes. A plausible wrong answer is still believed.</summary>
public class GitTopLevelTests
{
    [Theory]
    [InlineData(false, "timeout")]
    [InlineData(true, "timeout")]
    [InlineData(false, "start")]
    [InlineData(true, "start")]
    [InlineData(false, "fatal")]
    [InlineData(true, "fatal")]
    [InlineData(false, "empty")]
    [InlineData(true, "empty")]
    public void BestEffortFailuresReturnNull(bool fast, string failure)
    {
        using var folder = new NonRepoFolder(); // forces TopLevelFast's git fallback
        var result = failure switch
        {
            "timeout" => new Git.Result(null, null, true),
            "start" => new Git.Result(null, null, false),
            "fatal" => new Git.Result(128, "", false) { Stderr = "fatal: detected dubious ownership in repository" },
            _ => new Git.Result(0, "", false) { Stderr = "" },
        };
        using var fault = new GitFault(a => a.Contains("--show-toplevel"), result);
        Assert.Null(fast ? Git.TopLevelFast(folder.Dir) : Git.TopLevel(folder.Dir));
        Assert.True(fault.Hits > 0);
    }

    [Fact]
    public void CheckedTimeoutRefusesEvenInARealNonRepo()
    {
        using var folder = new NonRepoFolder();
        using var fault = new GitFault(a => a.Contains("--show-toplevel"));
        GitFault.AssertUnknown(Record.Exception(() => Git.TopLevelChecked(folder.Dir, "a.md", "HEAD")));
        Assert.True(fault.Hits > 0);
    }

    [Theory]
    [InlineData("fatal: not a git repository (or any parent up to mount point /)\nStopping at filesystem boundary.")]
    [InlineData("fatal: NOT A GIT REPOSITORY: custom wording")]
    [InlineData("fatal: this operation must be run in a work tree")]
    public void CheckedAbsenceAcceptsDiagnosticVariants(string stderr)
    {
        using var folder = new NonRepoFolder();
        using var fault = new GitFault(a => a.Contains("--show-toplevel"), new Git.Result(128, "", false) { Stderr = stderr });
        Assert.Null(Git.TopLevelChecked(folder.Dir, "a.md", "HEAD"));
        Assert.True(fault.Hits > 0);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(128, true)]
    public void AbsenceWordsAloneDoNotProveAbsence(int exit, bool expired)
    {
        using var folder = new NonRepoFolder();
        using var fault = new GitFault(a => a.Contains("--show-toplevel"),
            new Git.Result(exit, "", expired) { Stderr = "fatal: not a git repository" });
        GitFault.AssertUnknown(Record.Exception(() => Git.TopLevelChecked(folder.Dir, "a.md", "HEAD")));
        Assert.True(fault.Hits > 0);
    }

    [Theory]
    [InlineData("locator", false)]
    [InlineData("locator", true)]
    [InlineData("worktree-module", false)]
    [InlineData("worktree-module", true)]
    [InlineData("freshness-path", false)]
    [InlineData("freshness-path", true)]
    public void NonRepoDiscoveryAndFileFreshnessSkip(string caller, bool timeout)
    {
        using var folder = new NonRepoFolder();
        using var fault = timeout ? new GitFault(a => a.Contains("--show-toplevel")) : null;
        if (caller == "locator") Assert.Null(RepoLocator.Find(Git.Leaf(folder.Dir)!, folder.Dir));
        else if (caller == "worktree-module") Assert.Null(EnrollCheck.WorktreeModule("zz-unknown-module", folder.Dir));
        else
        {
            // No DB is needed: the non-repo branch must return before any read or write.
            var report = Freshness.CheckPath(null!, Path.Combine(folder.Dir, "a.md"));
            Assert.Empty(report.Rows);
            Assert.Empty(report.RepoHeads);
            Assert.False(report.Written);
        }
        if (fault is not null) Assert.True(fault.Hits > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NonRepoSiblingIsNotLocated(bool timeout)
    {
        using var repo = TempRepo.Create();
        using var folder = new NonRepoFolder();
        Assert.Equal(Path.GetDirectoryName(repo.Dir), Path.GetDirectoryName(folder.Dir));
        using var fault = timeout ? new GitFault(a => a.Contains("--show-toplevel")) : null;
        Assert.Null(RepoLocator.Find(Git.Leaf(folder.Dir)!, repo.Dir));
        if (fault is not null) Assert.True(fault.Hits > 0);
    }

    [Fact]
    public void NonRepoHooksKeepTheOldFinding()
    {
        using var folder = new NonRepoFolder();
        Assert.Null(EnrollCheck.HooksDir(folder.Dir));
        Assert.Equal(new[] { "no git hooks folder (not a git repo)" },
            EnrollCheck.GitHookFindings(EnrollCheck.HooksDir(folder.Dir), new KorRepo("test", Array.Empty<string>())));
    }

    [Theory]
    [InlineData("fatal: NOT A GIT REPOSITORY (or any parent up to mount point /)", true)]
    [InlineData("fatal: detected dubious ownership in repository", false)]
    public void HooksDistinguishNonRepoFromFatalErrors(string stderr, bool absent)
    {
        using var folder = new NonRepoFolder();
        using var fault = new GitFault(a => a.Contains("--git-path"), new Git.Result(128, "", false) { Stderr = stderr });
        if (absent) Assert.Null(EnrollCheck.HooksDir(folder.Dir));
        else GitFault.AssertUnknown(Record.Exception(() => EnrollCheck.HooksDir(folder.Dir)));
        Assert.True(fault.Hits > 0);
    }

    [Theory]
    [InlineData("Build", false)]
    [InlineData("Build", true)]
    [InlineData("CommitAt", false)]
    [InlineData("CommitAt", true)]
    [InlineData("hook", false)]
    [InlineData("hook", true)]
    public void GitCaptureKeepsItsInternalFailureAndSilentHookBoundary(string caller, bool timeout)
    {
        using var folder = new NonRepoFolder();
        using var fault = timeout ? new GitFault(a => a.Contains("--show-toplevel")) : null;
        // These helpers already threw at 07c8c6cf; the hook boundary must swallow that failure.
        var expected = $"{folder.Dir} is not inside a git work tree";
        if (caller == "Build") Assert.Equal(expected, Assert.Throws<InvalidOperationException>(() =>
            GitCapture.Build("post-commit", Array.Empty<string>(), folder.Dir, null, null, null)).Message);
        else if (caller == "CommitAt") Assert.Equal(expected,
            Assert.Throws<InvalidOperationException>(() => GitCapture.CommitAt(folder.Dir, "HEAD", null)).Message);
        else
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            var log = Path.Combine(folder.Dir, "hook.log");
            Assert.Equal(0, Program.Run(new[] { "capture-git", "post-commit", "--dir", folder.Dir, "--hook" },
                () => null, stdout, stderr, log));
            Assert.Equal("", stdout.ToString() + stderr.ToString());
            Assert.Contains(expected, File.ReadAllText(log));
        }
        if (fault is not null) Assert.True(fault.Hits > 0);
    }

    [Fact]
    public void LessonTopLevelTimeoutDoesNotClaimNonRepo()
    {
        using var repo = TempRepo.Create();
        using var fault = new GitFault(a => a.Contains("--show-toplevel"));
        GitFault.AssertUnknown(Record.Exception(() => Program.LessonCheck("a.md", repo.Dir, null, null)));
        Assert.True(fault.Hits > 0);
    }

    [Fact]
    public void QueryFallbackTopLevelTimeoutDoesNotClaimRepoAbsent()
    {
        using var folder = new NonRepoFolder();
        var issue = new StoredRecord(1, "zz-unknown-module", "check", "issue", "check", "", "current",
            null, null, null, null, null, null, null, null, null, null, "query", "brain:SELECT 1 AS Pass");
        using var fault = new GitFault(a => a.Contains("--show-toplevel"));
        var result = IssueCheck.Run(issue, TimeSpan.FromSeconds(1), folder.Dir);
        Assert.Equal("error", result.Outcome);
        Assert.Contains("could not check", result.Detail);
        Assert.DoesNotContain("not on this machine", result.Detail);
        Assert.True(fault.Hits > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EnrollmentEntryDistinguishesNonRepoFromTimeout(bool timeout)
    {
        using var folder = new NonRepoFolder();
        using var fault = timeout ? new GitFault(a => a.Contains("--show-toplevel")) : null;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        Assert.Equal(1, Program.Run(new[] { "enroll-check", "--dir", folder.Dir },
            () => null, stdout, stderr, Path.Combine(folder.Dir, "hook.log")));
        if (timeout)
        {
            Assert.Contains("could not check", stderr.ToString());
            Assert.DoesNotContain("is not in a git repo", stderr.ToString());
            Assert.True(fault!.Hits > 0);
        }
        else Assert.Contains($"enroll-check: {folder.Dir} is not in a git repo", stderr.ToString());
    }

    /// <summary>Row 9605 (review 4604): freshness's "not on this machine beside &lt;top&gt;" reason reads the top from the .git
    /// files (TopLevelFast) instead of git's --show-toplevel. On this machine the two must read the same, for a linked
    /// worktree (the checkout this test runs in, when it is one) and a main checkout (Framework beside it), from the top
    /// and from a subfolder. Not covered: a folder given in a different letter case than on disk (TopLevelFast keeps it).</summary>
    [Fact]
    public void TheFastTopLevelReadsAsGitDoesForAMainCheckoutAndAWorktree()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Path.Exists(Path.Combine(d.FullName, ".git"))) d = d.Parent;
        var here = d?.FullName ?? throw new InvalidOperationException("the test is not running inside a checkout");
        var framework = RepoLocator.Find("Framework", here) ?? throw new InvalidOperationException("Framework is not beside this checkout");
        foreach (var dir in new[] { here, Path.Combine(here, "Kor.Operations.Framework"), framework, Path.Combine(framework, "docs") })
            Assert.Equal(Git.TopLevel(dir), Git.TopLevelFast(dir));
    }
}

internal sealed class NonRepoFolder : IDisposable
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "kor-no-repo-" + Guid.NewGuid().ToString("N"));

    public NonRepoFolder()
    {
        Directory.CreateDirectory(Dir);
        for (var parent = new DirectoryInfo(Dir); parent is not null; parent = parent.Parent)
            Assert.False(Path.Exists(Path.Combine(parent.FullName, ".git")), "fixture must have no .git in its parent chain");
    }

    public void Dispose() => Directory.Delete(Dir, recursive: true);
}
