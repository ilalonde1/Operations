using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Records;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.Framework.Tests;

/// <summary>Row 1521: every source-validation git branch can fail independently. Real temp-repo answers establish
/// absence; injected timeouts/errors must never establish it. Does not detect a plausible but wrong git answer.</summary>
public class RecordStoreGitTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("At", "top")]
    [InlineData("At", "commit")]
    [InlineData("At", "blob")]
    [InlineData("At", "type")]
    [InlineData("Verify", "top")]
    [InlineData("Verify", "commit")]
    [InlineData("Verify", "blob")]
    [InlineData("Verify", "type")]
    [InlineData("BlobAt", "blob")]
    [InlineData("BlobAt", "type")]
    public void EachTimeoutIsUnknown(string operation, string branch)
    {
        using var repo = TempRepo.Create();
        var source = RecordStore.AtHead(repo.Dir, "a.md");
        using var fault = new GitFault(a => Branch(a) == branch);
        var error = Record.Exception(() =>
        {
            if (operation == "At") RecordStore.At(repo.Dir, "a.md", source.Commit);
            else if (operation == "Verify") RecordStore.Verify(source);
            else output.WriteLine($"BlobAt returned: {RecordStore.BlobAt(repo.Dir, source.Commit, "a.md") ?? "null"}");
        });
        output.WriteLine($"{operation}/{branch}: {error?.Message ?? "returned without a refusal"}");
        Assert.True(fault.Hits > 0, "the selected branch was reached");
        GitFault.AssertUnknown(error);
        Assert.Contains("git timed out after 5 s", error!.Message);
        Assert.Contains("a.md", error.Message);
        Assert.Contains(source.Commit, error.Message);
    }

    internal static string Branch(string[] args) => args.Contains("--show-toplevel") ? "top"
        : args[0] == "cat-file" ? "type"
        : args[0] == "rev-parse" && args[^1].EndsWith("^{commit}", StringComparison.Ordinal) ? "commit" : "blob";

    [Theory]
    [InlineData("top", 128, "fatal: detected dubious ownership in repository")]
    [InlineData("commit", 128, "fatal: bad object")]
    [InlineData("blob", 128, "fatal: unable to read tree")]
    [InlineData("type", 128, "fatal: could not get object info")]
    [InlineData("top", null, null)]
    [InlineData("commit", null, null)]
    [InlineData("blob", null, null)]
    [InlineData("type", null, null)]
    [InlineData("commit", 1, "error: unable to read object")]
    [InlineData("blob", 1, "error: unable to read object")]
    public void FailuresAreUnknown(string branch, int? exit, string? stderr)
    {
        using var repo = TempRepo.Create();
        using var fault = new GitFault(a => Branch(a) == branch,
            new Git.Result(exit, "", false) { Stderr = stderr });
        GitFault.AssertUnknown(Record.Exception(() => RecordStore.AtHead(repo.Dir, "a.md")));
        Assert.True(fault.Hits > 0);
    }

    [Fact]
    public void RealGitAnswersProveTheAbsenceSignaturesAndPresentBlob()
    {
        using var repo = TempRepo.Create();
        var source = RecordStore.AtHead(repo.Dir, "a.md");
        RecordStore.Verify(source);
        Assert.Equal(source.Blob, RecordStore.BlobAt(repo.Dir, source.Commit, "a.md"));
        foreach (var name in new[] { "no-such-ref^{commit}", source.Commit + ":missing.md" })
        {
            var result = Git.Exec(repo.Dir, Git.DefaultTimeout, "rev-parse", "--verify", "--quiet", name);
            Assert.Equal(1, result.ExitCode);
            Assert.Equal("", result.Stdout);
            Assert.Equal("", result.Stderr);
            Assert.False(result.Expired);
        }
        Assert.Contains("is not tracked", Assert.Throws<RecordRefusedException>(() => RecordStore.AtHead(repo.Dir, "missing.md")).Message);
        Assert.Contains("is not a commit", Assert.Throws<RecordRefusedException>(() => RecordStore.At(repo.Dir, "a.md", "no-such-ref")).Message);
        Assert.Null(RecordStore.BlobAt(repo.Dir, source.Commit, "missing.md"));
        Assert.Null(RecordStore.BlobAt(repo.Dir, source.Commit, "")); // root tree, not a file
        var noRepo = Path.Combine(repo.Dir, "outside");
        Directory.CreateDirectory(noRepo);
        // --git-dir makes this existing folder independent of the enclosing temp repository.
        var absent = Git.Exec(noRepo, Git.DefaultTimeout, "--git-dir=absent", "rev-parse", "--show-toplevel");
        Assert.Equal(128, absent.ExitCode);
        Assert.Equal("", absent.Stdout);
        Assert.Contains("not a git repository", absent.Stderr);
        var untracked = Git.Exec(repo.Dir, Git.DefaultTimeout, "ls-files", "--error-unmatch", "--", "missing.md");
        Assert.Equal(1, untracked.ExitCode);
        Assert.Equal("", untracked.Stdout);
        Assert.Equal("error: pathspec 'missing.md' did not match any file(s) known to git\nDid you forget to 'git add'?\n", untracked.Stderr?.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void MissingWorkingDirectoryIsUnknown()
    {
        using var repo = TempRepo.Create();
        GitFault.AssertUnknown(Record.Exception(() => Git.TopLevelChecked(Path.Combine(repo.Dir, "never-created"), "work tree", "HEAD")));
    }

    [Theory]
    [InlineData("top")]
    [InlineData("commit")]
    [InlineData("blob")]
    [InlineData("type")]
    public void MalformedSuccessIsUnknown(string branch)
    {
        using var repo = TempRepo.Create();
        using var fault = new GitFault(a => Branch(a) == branch, new Git.Result(0, "", false) { Stderr = "" });
        GitFault.AssertUnknown(Record.Exception(() => RecordStore.AtHead(repo.Dir, "a.md")));
        Assert.True(fault.Hits > 0, "the selected malformed-success branch was reached");
    }

    [Fact]
    public void RealTopLevelAbsenceSignatures()
    {
        var empty = Path.Combine(Path.GetTempPath(), "kor-no-repo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(empty);
        try
        {
            var result = Git.Exec(empty, Git.DefaultTimeout, "rev-parse", "--show-toplevel");
            Assert.Equal((128, "", false), (result.ExitCode, result.Stdout, result.Expired));
            Assert.Contains("not a git repository", result.Stderr, StringComparison.OrdinalIgnoreCase);
            Assert.Null(Git.TopLevel(empty));
            Assert.Null(Git.TopLevelChecked(empty, "work tree", "HEAD"));
        }
        finally { Directory.Delete(empty); }
        using var repo = TempRepo.Create();
        var bare = Path.Combine(repo.Dir, "bare");
        Assert.True(Git.Exec(repo.Dir, Git.DefaultTimeout, "init", "--bare", bare).Ok);
        var noTree = Git.Exec(bare, Git.DefaultTimeout, "rev-parse", "--show-toplevel");
        Assert.Equal((128, "", false), (noTree.ExitCode, noTree.Stdout, noTree.Expired));
        Assert.Equal("fatal: this operation must be run in a work tree", noTree.Stderr?.Trim());
        Assert.Null(Git.TopLevel(bare));
        Assert.Null(Git.TopLevelChecked(bare, "work tree", "HEAD"));
    }
}

internal sealed class GitFault : IDisposable
{
    private readonly Func<string, TimeSpan, string[], Git.Result?>? _previous = Git.TestRunner.Value;
    public int Hits { get; private set; }

    public GitFault(Func<string[], bool> matches, Git.Result? result = null)
    {
        Git.TestRunner.Value = (_, _, args) =>
        {
            if (!matches(args)) return null;
            Hits++;
            return result ?? new Git.Result(null, null, true);
        };
    }

    public void Dispose() => Git.TestRunner.Value = _previous;

    public static void AssertUnknown(Exception? error)
    {
        var refusal = Assert.IsType<RecordRefusedException>(error);
        Assert.Contains("could not check", refusal.Message);
        Assert.DoesNotContain("not tracked", refusal.Message);
        Assert.DoesNotContain("is not a commit", refusal.Message);
        Assert.DoesNotContain("is not inside a git work tree", refusal.Message);
        Assert.Contains("nothing is claimed about the file; run it again", refusal.Message);
    }
}
