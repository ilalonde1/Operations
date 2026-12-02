using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Proof;
using Xunit;

namespace Kor.Operations.Framework.Tests;

// Integration checks compare pinned source/counts with a changed checkout and index. They do not modify hooks,
// fetch refs, or touch the sibling repositories. A malicious git returning plausible output remains outside this gate.
public sealed class EphemeralReadGitTests
{
    [Fact]
    public void ScanAndCountUseTheSamePinnedTreeIgnoringWorkingTreeIndexAndUntrackedFiles()
    {
        using var repo = new ScanRepo("Operations", "origin/develop");
        repo.Write("live.cs", "var p = Path.Combine(home,\n    \".claude\",\n    \"projects\");\n");
        repo.Write("removed.psm1", """$p = "claude-asked" """);
        var excluded = new[] { "X.Tests/a.cs", "nested/ExtraTests/a.cs", "tests/a.cs", "test/a.py", "test_root.py",
            "tools/a_test.py", "aTests.cs", "a.Tests.ps1", "docs/a.ps1", "nested/docs/a.cs", "work/a.py",
            ".claude/a.cs", "bin/a.cs", "obj/a.cs" };
        foreach (var path in excluded) repo.Write(path, "claude-asked");
        repo.Commit("pinned source");
        repo.Git("branch", repo.Reference);
        var sha = repo.Git("rev-parse", repo.Reference).Trim();
        repo.Write("live.cs", "ordinary source");
        File.Delete(Path.Combine(repo.Directory, "removed.psm1"));
        repo.Write("new.cs", "claude-asked");
        repo.Commit("different checkout");
        repo.Write("staged.py", "claude-asked");
        repo.Git("add", "staged.py");
        repo.Write("untracked.ps1", "claude-asked");
        var before = repo.Git("status", "--porcelain");
        var calls = new List<string[]>();
        var previous = Git.TestRunner.Value;
        Git.TestRunner.Value = (_, _, args) => { calls.Add(args); return null; };
        EphemeralReadScan.Result result;
        try { result = EphemeralReadScan.Scan(repo.Spec); }
        finally { Git.TestRunner.Value = previous; }
        Assert.Equal(sha, result.Sha);
        Assert.Equal(2, result.ScannedFiles);
        Assert.Equal(2 + excluded.Length, result.SourceFiles);
        Assert.Equal(new[] { ("live.cs", 3), ("removed.psm1", 2) }, result.Hits.Select(h => (h.Path, h.Rule)));
        Assert.Equal(2, result.Hits[0].Line);
        Assert.Equal(before, repo.Git("status", "--porcelain"));
        Assert.Single(calls, a => a[0] == "grep");
        Assert.Single(calls, a => a[0] == "ls-files");
        Assert.Contains(calls, a => a[0] == "grep" && a.Contains(sha));
        Assert.Contains(calls, a => a[0] == "ls-files" && a.Contains("--with-tree=" + sha));
    }

    [Theory]
    [InlineData("rev-parse", "timeout")]
    [InlineData("ls-files", "timeout")]
    [InlineData("grep", "timeout")]
    [InlineData("grep", "start")]
    [InlineData("grep", "fatal")]
    [InlineData("grep", "bad-absence")]
    [InlineData("grep", "empty-success")]
    [InlineData("grep", "malformed")]
    [InlineData("grep", "outside-scope")]
    [InlineData("ls-files", "malformed")]
    public void GitErrorsAndMalformedAnswersNeverMeanClean(string verb, string failure)
    {
        var previous = Git.TestRunner.Value;
        const string sha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        Git.TestRunner.Value = (_, _, args) =>
        {
            if (args[0] == verb)
                return failure switch
                {
                    "timeout" => new(null, null, true),
                    "start" => new(null, null, false),
                    "fatal" => new(128, "", false) { Stderr = "failure" },
                    "bad-absence" => new(1, "", false) { Stderr = "error" },
                    "empty-success" => new(0, "", false) { Stderr = "" },
                    "outside-scope" => new(0, sha + ":docs/a.cs\01\0claude-asked\n", false),
                    _ => new(0, "malformed", false)
                };
            return args[0] switch
            {
                "rev-parse" => new(0, sha + "\n", false) { Stderr = "" },
                "ls-files" => new(0, "a.cs\0", false) { Stderr = "" },
                "grep" => new(1, "", false) { Stderr = "" },
                _ => throw new InvalidOperationException("Unexpected git command")
            };
        };
        try { Assert.ThrowsAny<Exception>(() => EphemeralReadScan.Scan(new("Operations", ".", "origin/develop"))); }
        finally { Git.TestRunner.Value = previous; }
    }

    [Fact]
    public void NoMatchesIsCleanAndMissingRefIsAnError()
    {
        using var repo = new ScanRepo("Operations", "origin/develop");
        repo.Write("own.cs", """Path.Combine(Path.GetTempPath(), "own.tmp");""");
        repo.Commit("ordinary scratch");
        Assert.ThrowsAny<Exception>(() => EphemeralReadScan.Scan(repo.Spec));
        repo.Git("branch", repo.Reference);
        Assert.Empty(EphemeralReadScan.Scan(repo.Spec).Hits);
    }

    [Fact]
    public void CliPrintsNewHitsAndReturnsOne()
    {
        using var repo = new ScanRepo("Operations", "origin/develop");
        repo.Write("new.cs", """read("claude-asked")""");
        repo.Commit("new reader");
        repo.Git("branch", repo.Reference);
        var output = new StringWriter();
        Assert.Equal(1, Program.Run(new[] { "ephemeral-reads", "--repo", repo.Directory, "--owed" }, output, new StringWriter()));
        Assert.Contains("origin/develop " + repo.Git("rev-parse", repo.Reference).Trim(), output.ToString());
        Assert.Contains("Operations:new.cs:1 rule 2:", output.ToString());
    }

    // Row 2092 item 3 (2 Dec): the real list now holds no "owed" entry, so "--owed exits 0 for allowlisted present debt" -
    // still real behaviour - is proven on a TEST-ONLY owed entry per repo (EphemeralReadScan.TestAllowlist), and the real
    // list's emptiness of debt is its own case below.
    private static readonly EphemeralReadScan.Allow[] TestOwed =
    {
        new("Operations", "tools/owed_probe.py", 2, 1, "owed", "test-only owed entry", "row 2092 test"),
        new("Framework", "tools/owed_probe.py", 2, 1, "owed", "test-only owed entry", "row 2092 test"),
    };

    private static void WriteKnownReaders(ScanRepo repo, IEnumerable<EphemeralReadScan.Allow> list)
    {
        foreach (var entry in list.Where(a => a.Repo == repo.Spec.Name).GroupBy(a => a.Path))
        {
            var lines = entry.SelectMany(a => Enumerable.Repeat(a.Rule switch
            {
                1 => """Path.Combine(Path.GetTempPath(), "scratchpad");""",
                2 => """read("claude-asked");""",
                _ => """read("transcript_path");"""
            }, a.Count));
            repo.Write(entry.Key, string.Join("\n", lines));
        }
        repo.Commit("known readers");
        repo.Git("branch", repo.Reference);
    }

    [Fact]
    public void TheRealAllowlistOwesNothingAndOwedPrintsNoOwedLine()
    {
        Assert.DoesNotContain(EphemeralReadScan.Allowlist, a => a.Kind == "owed");
        using var operations = new ScanRepo("Operations", "origin/develop");
        using var framework = new ScanRepo("Framework", "fs01/main");
        WriteKnownReaders(operations, EphemeralReadScan.Allowlist);
        WriteKnownReaders(framework, EphemeralReadScan.Allowlist);
        var output = new StringWriter();
        var error = new StringWriter();
        Assert.Equal(0, Program.Run(new[] { "ephemeral-reads", "--repo", operations.Directory, "--repo", framework.Directory, "--owed" }, output, error));
        Assert.Contains("Operations: origin/develop", output.ToString());
        Assert.Contains("Framework: fs01/main", output.ToString());
        Assert.DoesNotContain("OWED ", output.ToString());
        Assert.Equal("", error.ToString());
    }

    [Fact]
    public void CliAcceptsRepeatedReposAndOwedDoesNotFailForPresentDebt()
    {
        // Synthetic counts correspond to the real manifest plus one test-only owed entry per repo; no sibling files or
        // approval records are read.
        var list = EphemeralReadScan.Allowlist.Concat(TestOwed).ToArray();
        EphemeralReadScan.TestAllowlist.Value = list;
        try
        {
        using var operations = new ScanRepo("Operations", "origin/develop");
        using var framework = new ScanRepo("Framework", "fs01/main");
        foreach (var repo in new[] { operations, framework })
        {
            foreach (var entry in list.Where(a => a.Repo == repo.Spec.Name).GroupBy(a => a.Path))
            {
                var lines = entry.SelectMany(a => Enumerable.Repeat(a.Rule switch
                {
                    1 => """Path.Combine(Path.GetTempPath(), "scratchpad");""",
                    2 => """read("claude-asked");""",
                    _ => """read("transcript_path");"""
                }, a.Count));
                repo.Write(entry.Key, string.Join("\n", lines));
            }
            repo.Commit("known readers");
            repo.Git("branch", repo.Reference);
        }
        var output = new StringWriter();
        var error = new StringWriter();
        Assert.Equal(0, Program.Run(new[] { "ephemeral-reads", "--repo", operations.Directory, "--repo", framework.Directory, "--owed" }, output, error));
        Assert.Contains("Operations: origin/develop", output.ToString());
        Assert.Contains("Framework: fs01/main", output.ToString());
        Assert.Contains("OWED Operations:tools/owed_probe.py rule 2: 1 hit(s)", output.ToString());
        Assert.Contains("OWED Framework:tools/owed_probe.py rule 2: 1 hit(s)", output.ToString());
        Assert.DoesNotContain("OWED Operations:Kor.Operations.Framework/Spend/SpendMeter.cs", output.ToString());
        Assert.Equal("", error.ToString());
        }
        finally { EphemeralReadScan.TestAllowlist.Value = null; }
    }

    [Theory]
    [InlineData("--repo")]
    [InlineData("--hook")]
    [InlineData("--unknown")]
    public void CliUsageCannotPass(string option) =>
        Assert.Equal(2, Program.Run(new[] { "ephemeral-reads", option }, new StringWriter(), new StringWriter()));

    [Fact]
    public void CliUnreadableRepoAndMissingMainLineReturnTwo()
    {
        using var repo = new ScanRepo("Operations", "origin/develop");
        var error = new StringWriter();
        Assert.Equal(2, Program.Run(new[] { "ephemeral-reads", "--repo", repo.Directory }, new StringWriter(), error));
        Assert.Contains("could not scan origin/develop", error.ToString());
        Assert.Equal(2, Program.Run(new[] { "ephemeral-reads", "--repo", Path.Combine(repo.Directory, "absent") }, new StringWriter(), new StringWriter()));
    }

    [Fact]
    public void DetectorDefinitionDoesNotNeedAnAllowanceWhenItLandsOnMainLine()
    {
        var source = File.ReadAllText(Path.Combine(EphemeralReadGuardTests.Root, "Kor.Operations.Framework", "Proof", "EphemeralReadScan.cs"));
        Assert.Empty(EphemeralReadScan.FindHits("Operations", "scanner", source).Select(h => h.ToString()));
    }

    [Fact]
    public void SiblingAbsenceIsAnExplicitSkip()
    {
        var fact = new SiblingRepoFactAttribute("absent-sibling-" + Guid.NewGuid().ToString("N"));
        Assert.Contains("no scan was performed", fact.Skip);
    }

    private sealed class ScanRepo : IDisposable
    {
        private readonly string parent;
        public string Directory { get; }
        public string Reference { get; }
        public EphemeralReadScan.Repo Spec => new(Path.GetFileName(Directory), Directory, Reference);
        public ScanRepo(string name, string reference)
        {
            parent = Path.GetFullPath(Path.Combine(EphemeralReadGuardTests.Root, "TestResults", "temp-read-guard", Guid.NewGuid().ToString("N")));
            Directory = Path.Combine(parent, name);
            Reference = reference;
            System.IO.Directory.CreateDirectory(Directory);
            Git("init", "-q");
            Git("config", "user.name", "ephemeral scan test");
            Git("config", "user.email", "scan@test.invalid");
        }
        public string Git(params string[] args)
        {
            var result = Capture.Git.Exec(Directory, EphemeralReadScan.Timeout, args);
            if (!result.Ok) throw new InvalidOperationException($"Fixture git {args[0]} failed: {result.Stderr}");
            return result.Stdout!;
        }
        public void Write(string path, string source)
        {
            var full = Path.Combine(Directory, path);
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, source);
        }
        public void Commit(string message)
        {
            Git("add", "--all");
            Git("commit", "-m", message);
        }
        public void Dispose()
        {
            var allowed = Path.GetFullPath(Path.Combine(EphemeralReadGuardTests.Root, "TestResults", "temp-read-guard")) + Path.DirectorySeparatorChar;
            if (!Path.GetFullPath(parent).StartsWith(allowed, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Fixture cleanup escaped its workspace");
            foreach (var path in System.IO.Directory.EnumerateFiles(parent, "*", SearchOption.AllDirectories))
                File.SetAttributes(path, FileAttributes.Normal);
            System.IO.Directory.Delete(parent, true);
        }
    }
}
