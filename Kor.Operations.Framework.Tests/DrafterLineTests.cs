using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Proof;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// KOR.Drafter's one line (#168611), over real scratch repos: which of main and the old branch is read while main is behind,
/// once it has caught up and once the old branch is gone - by the scan (tracking refs) and by kor testrun landed (fs01's own
/// refs) - and the baseline rows under the old name counting for main. Does NOT cover the live fs01 or the database's rows.
/// Same-class fault it would miss: tracking refs that are old because nobody fetched.
/// </summary>
public sealed class DrafterLineTests : IDisposable
{
    private const string Old = DrafterLine.Old;
    private readonly string root = Path.Combine(AppContext.BaseDirectory, "drafter-line", Guid.NewGuid().ToString("N"));
    private readonly string server, work;
    private readonly BaselineFixture f = new();

    public DrafterLineTests()
    {
        server = Path.Combine(root, "server.git");
        work = Path.Combine(root, "KOR.Drafter");
        Directory.CreateDirectory(server);
        Directory.CreateDirectory(work);
        G(server, "init", "-q", "--bare");
        G(work, "init", "-q");
        G(work, "config", "user.name", "line test");
        G(work, "config", "user.email", "line@test.invalid");
        G(work, "remote", "add", "fs01", server);
        Commit("first");
        Push("main", Old);
    }

    public void Dispose()
    {
        f.Dispose();
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(path, FileAttributes.Normal);
        Directory.Delete(root, true);
    }

    private static string G(string dir, params string[] args)
    {
        var r = Git.Exec(dir, TimeSpan.FromSeconds(30), args);
        Assert.True(r.Ok, $"git {string.Join(' ', args)}: {r.Stderr}");
        return r.Stdout!.Trim();
    }

    private string Commit(string message)
    {
        G(work, "commit", "-q", "--allow-empty", "-m", message);
        return G(work, "rev-parse", "HEAD");
    }

    private void Push(params string[] branches) =>
        G(work, new[] { "push", "-q", "fs01" }.Concat(branches.Select(b => "HEAD:refs/heads/" + b)).ToArray());

    /// <summary>What the scan reads, and how many of one unlanded run at <paramref name="sha"/> kor testrun landed marks.</summary>
    private (string Scan, int Landed) Read(string sha, string line = "main")
    {
        f.Memory.Runs.Clear();
        f.Memory.Runs.Add(BaselineFixture.Row("RecordedTestRun", ("Id", 1), ("Repo", "KOR.Drafter"), ("Sha", sha)));
        return (EphemeralReadScan.Scan(EphemeralReadScan.Identify(work)).Repository.Reference, f.Call<int>("Landed", "KOR.Drafter", line, work));
    }

    [Theory]
    [InlineData("main")]
    [InlineData(Old)]
    public void MainThereButBehindReadsTheOldBranch(string line)
    {
        var tip = Commit("the work");
        Push(Old);
        Assert.Equal(("fs01/" + Old, 1), Read(tip, line));
    }

    [Theory]
    [InlineData("main")]
    [InlineData(Old)]
    public void MainCaughtUpIsRead(string line)
    {
        Commit("the work");
        Push(Old, "main");
        Assert.Equal("fs01/main", Read(G(work, "rev-parse", "HEAD"), line).Scan);
        var tip = Commit("the next work, on main");
        Push("main");
        Assert.Equal(("fs01/main", 1), Read(tip, line));
    }

    [Theory]
    [InlineData("main")]
    [InlineData(Old)]
    public void TheOldBranchGoneReadsMain(string line)
    {
        G(work, "push", "-q", "fs01", "--delete", Old);
        G(work, "fetch", "-q", "--prune", "fs01");
        var tip = Commit("on main");
        Push("main");
        Assert.Equal(("fs01/main", 1), Read(tip, line));
    }

    [Fact]
    public void AKorDrafterThatIsNotThereIsRefusedByItsOwnScan() =>
        Assert.ThrowsAny<InvalidOperationException>(() => EphemeralReadScan.Scan(new("KOR.Drafter", Path.Combine(root, "absent"), "fs01/main")));

    [Fact]
    public void MainNotThereYetReadsTheOldBranchAndAnUnreadableAncestryThrows()
    {
        Assert.Equal(Old, DrafterLine.Current(null, "a", (_, _) => throw new InvalidOperationException()));
        Assert.Throws<InvalidOperationException>(() => DrafterLine.IsAncestor(work, new string('b', 40), G(work, "rev-parse", "HEAD"), TimeSpan.FromSeconds(30)));
    }

    [Theory]
    [InlineData("main", Old)]
    [InlineData(Old, "main")]
    public void ABaselineRowUnderOneNameCountsUnderTheOther(string asked, string stored)
    {
        Seed("KOR.Drafter", stored);
        var r = f.Call<TestDiff.Result>("CompareFile", "KOR.Drafter", asked, f.Trx(("Known", "Failed")), "P", null);
        Assert.Equal(0, r.Exit);
        Assert.Single(f.Call<IReadOnlyList<string>>("List", "KOR.Drafter", asked));
        Assert.Throws<InvalidOperationException>(() => f.Call<int>("Add", "KOR.Drafter", asked, "P", "Known", 1984, "An owned failure needing a fresh review.", "s"));
    }

    [Fact]
    public void TheAliasIsKorDraftersAlone()
    {
        Seed("Operations", Old);
        Assert.Equal(1, f.Call<TestDiff.Result>("CompareFile", "Operations", "main", f.Trx(("Known", "Failed")), "P", null).Exit);
        Assert.Equal(new[] { "clip-on-main" }, DrafterLine.Names("KOR.Drafter", "clip-on-main"));
    }

    private void Seed(string repo, string line) =>
        f.Memory.Baselines.Add(BaselineFixture.Row("TestBaselineRow", ("Id", 1), ("Repo", repo), ("Line", line), ("Project", "P"), ("TestName", "Known"),
            ("Reason", "An owned failure with a reviewed reason."), ("BoardRowId", 1984), ("AddedSession", "adder"), ("ReviewedSession", "reviewer")));
}
