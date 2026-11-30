using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enroll;
using Kor.Operations.Framework.Records;
using Kor.Operations.Framework.Start;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.Framework.Tests;

[Collection(LiveDb.Name)]
public class GitCallerTimeoutTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("blob")]
    [InlineData("type")]
    [InlineData("hash-object")]
    public void HandoverDoesNotClaimMissingOrDirty(string branch)
    {
        using var repo = TempRepo.Create();
        File.WriteAllText(Path.Combine(repo.Dir, "a.md"), "## STATE NOW\n- present");
        Assert.NotNull(Git.Run(repo.Dir, "add", "a.md"));
        Assert.NotNull(Git.Run(repo.Dir, "commit", "-qm", "state"));
        var five = new StartRecord(1, "test", "five", "reference", "five", null, "current", "git",
            Git.Leaf(repo.Dir), null, "a.md", null, null, null, null);
        using var fault = new GitFault(a => branch == "hash-object" ? a[0] == branch
            : branch == "type" ? a[0] == "cat-file" && a[1] == "blob" : RecordStoreGitTests.Branch(a) == branch);
        var state = HandoverState.Read(five, Git.Leaf(repo.Dir)!, repo.Dir);
        output.WriteLine($"handover/{branch}: Why={state.Why ?? "null"}; Dirty={state.Dirty}");
        Assert.True(fault.Hits > 0);
        Assert.Contains("could not check", state.Why ?? "");
        Assert.Contains("git timed out after 3 s", state.Why);
        Assert.DoesNotContain("is not in HEAD", state.Why);
        Assert.False(state.Dirty);
    }

    [Fact]
    public void LessonCheckDoesNotClaimUntracked()
    {
        using var repo = TempRepo.Create();
        using var fault = new GitFault(a => a[0] == "ls-files");
        var error = Record.Exception(() => Program.LessonCheck("a.md", repo.Dir, null, null));
        output.WriteLine(error?.Message ?? "accepted");
        GitFault.AssertUnknown(error);
        Assert.True(fault.Hits > 0);
    }

    [Fact]
    public void EnrollmentDoesNotClaimHooksMissing()
    {
        using var repo = TempRepo.Create();
        using var fault = new GitFault(a => a.Contains("--git-path"));
        var error = Record.Exception(() =>
        {
            var findings = EnrollCheck.GitHookFindings(EnrollCheck.HooksDir(repo.Dir), new KorRepo("test", Array.Empty<string>()));
            output.WriteLine(string.Join("; ", findings));
        });
        GitFault.AssertUnknown(error);
        Assert.True(fault.Hits > 0);
    }

    [Theory]
    [InlineData("rev-parse")]
    [InlineData("status")]
    public void QueryCheckDoesNotClaimRepoAbsent(string verb)
    {
        using var repo = TempRepo.Create();
        var issue = new StoredRecord(1, Git.Leaf(repo.Dir)!, "check", "issue", "check", "", "current",
            null, null, null, null, null, null, null, null, null, null, "query", "brain:SELECT 1 AS Pass");
        using var fault = new GitFault(a => a[0] == verb);
        var result = IssueCheck.Run(issue, TimeSpan.FromSeconds(1), repo.Dir);
        output.WriteLine(result.Detail);
        Assert.True(fault.Hits > 0);
        Assert.Equal("error", result.Outcome);
        Assert.Contains("could not check", result.Detail);
        Assert.DoesNotContain("not on this machine", result.Detail);
    }

    [Fact]
    public void CommitCheckDoesNotClaimHeadNamesNoIssues()
    {
        using var repo = TempRepo.Create();
        using var fault = new GitFault(a => a[0] == "log");
        var (code, stdout, stderr) = Run(null, "check", "--commit-hook", "--dir", repo.Dir);
        output.WriteLine($"exit {code}: {stdout}{stderr}");
        Assert.True(fault.Hits > 0);
        Assert.Equal(1, code);
        Assert.Contains("could not check", stderr);
        Assert.DoesNotContain("HEAD names no", stdout + stderr);
    }

    [Theory]
    [InlineData("record-head")]
    [InlineData("record-status")]
    [InlineData("issue-status")]
    public void AnUnreadableWorkingTreeCannotBeRecordedAsClean(string branch)
    {
        using var repo = TempRepo.Create();
        using var db = BrainDb.OpenRolledBack();
        using var fault = new GitFault(a => branch == "record-head"
            ? a.SequenceEqual(new[] { "rev-parse", "HEAD" }) : a[0] == "status");
        var args = branch == "issue-status"
            ? new[] { "issue", "--module", "zz-git-timeout", "--name", "issue", "--description", "test", "--check", "source", "--check-ref", "a.md", "--source-path", "a.md", "--dir", repo.Dir }
            : new[] { "record", "--module", "zz-git-timeout", "--name", branch, "--kind", "finding", "--says", "test", "--source", "git:a.md", "--dir", repo.Dir };
        var (code, stdout, stderr) = Run(db, args);
        output.WriteLine($"{branch}: exit {code}: {stdout}{stderr}");
        Assert.True(fault.Hits > 0);
        Assert.Equal(1, code);
        Assert.Contains("could not check", stderr);
        Assert.Null(RecordStore.LiveByName(db, "zz-git-timeout", branch));
        Assert.Null(RecordStore.OpenIssueByName(db, "zz-git-timeout", "issue"));
    }

    [Theory]
    [InlineData("top")]
    [InlineData("blob")]
    [InlineData("type")]
    public void SourceSuffixProbeDoesNotTurnUnknownIntoFalse(string branch)
    {
        using var repo = TempRepo.Create();
        var commit = Git.HeadFast(repo.Dir)!;
        using var fault = new GitFault(a => RecordStoreGitTests.Branch(a) == branch);
        var error = Record.Exception(() =>
        {
            var parsed = Program.SplitGitSource($"a.md@{commit}", Program.TrackedIn(repo.Dir));
            output.WriteLine($"parsed: {parsed}");
        });
        GitFault.AssertUnknown(error);
        Assert.True(fault.Hits > 0);
    }

    private static (int Code, string Stdout, string Stderr) Run(BrainDb? db, params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var code = Program.Run(args, () => null, stdout, stderr, Path.Combine(Path.GetTempPath(), "kor-git-timeout.log"), db);
        return (code, stdout.ToString(), stderr.ToString());
    }
}
