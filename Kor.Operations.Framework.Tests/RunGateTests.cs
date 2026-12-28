using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Proof;
using Kor.Operations.Framework.Records;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// The run gate (BashGuard.RunGate.cs; Framework lanes/2026-12-27/BRIEF-RUN-GATE.md item 1) and its store (TestRunIssues.Store).
/// COVERS: what of a command is matched and why not; the held-back cases (a second full run on a commit with a stored complete result
/// is refused, naming it; a new commit, a filtered run and a dirty tree pass); the one variable; failing open, said, on a git or
/// database fault and over its limit; which finished runs are stored; the SQL filter match; kor testdiff on a run stored by itself.
/// DOES NOT COVER: a real dotnet test (its TRX is made here), the copy to FS01, the hooks' own time limits.
/// SAME-CLASS MISS: a dotnet option added by a later SDK that changes the answer and starts like one of the known ones.
/// </summary>
public sealed class RunGateTests : IDisposable
{
    private const string Sha = "ecee1d96ce41e6f0d9d9953e70608a6217663d39";
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "run-gate-" + Guid.NewGuid().ToString("N"));
    private readonly string _tree;
    private readonly string _runs;
    private const string Full = "dotnet test Kor.X.Tests";
    private const string Asked = "KOR_RUN_BECAUSE=\"does the whole suite pass here\" ";

    public RunGateTests()
    {
        _tree = Path.Combine(_tmp, "Operations");
        _runs = Path.Combine(_tmp, "runs");
        foreach (var p in new[] { "Kor.X.Tests", "Kor.Y.Tests" })
        {
            Directory.CreateDirectory(Path.Combine(_tree, p));
            File.WriteAllText(Path.Combine(_tree, p, p + ".csproj"), "<Project><ItemGroup><ProjectReference Include=\"..\\Kor.Lib\\Kor.Lib.csproj\" /></ItemGroup></Project>");
            Directory.CreateDirectory(Path.Combine(_tree, p, "bin"));
            foreach (var dll in new[] { p, "Kor.Lib" }) File.WriteAllText(Path.Combine(_tree, p, "bin", dll + ".dll"), "");
        }
        Directory.CreateDirectory(Path.Combine(_tree, "Kor.Lib"));
        File.WriteAllText(Path.Combine(_tree, "Kor.Lib", "Kor.Lib.csproj"), "<Project/>");
        File.WriteAllText(Path.Combine(_tree, "All.sln"), "");
        Directory.CreateDirectory(Path.Combine(_tree, ".git"));
        Directory.CreateDirectory(_runs);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static TreeState Clean(string sha = Sha) => new(sha, Array.Empty<string>());
    private static RecordedTestRun Run444(string? filter = null) => new()
    {
        Id = 444, Repo = "Operations", Sha = Sha, Project = "Kor.X.Tests", Filter = filter, Results = 4523, Passed = 4517, Failed = 6, Complete = true,
        TrxPath = @"\\KOR-FS01\test-results$\x.trx", RecordedAtUtc = new DateTimeOffset(2026, 12, 27, 22, 52, 0, TimeSpan.Zero),
    };

    /// <summary>A gate over one stored run, matched as the SQL does: commit, project, filter.</summary>
    private static RunGate Gate(TreeState? tree = null, params RecordedTestRun[] stored) => new(_ => tree ?? Clean(),
        (repo, sha, project, filter) => stored.LastOrDefault(r => r.Repo == repo && r.Sha == sha && r.Project == project && r.Filter == filter && r.Complete));

    private BashGuard.Refusal? Decide(string command, RunGate? gate, string tool = "Bash") =>
        BashGuard.Decide(tool, command, new BashGuard.Context(_tree, "s", null, new RunRecords("s", _tree, processes: () => Array.Empty<Proc>(), dir: _runs), gate));

    private BashGuard.TestCall One(string command, Shell shell = Shell.Bash) => Assert.Single(BashGuard.TestCalls(command, shell, _tree));

    // ---- the held-back cases ------------------------------------------------------------------------------------------------

    [Fact]
    public void ASecondFullRunOnACommitWithACompleteResultIsRefusedNamingIt()
    {
        foreach (var command in new[] { Full, Asked + Full, "FULL_SUITE=1 " + Full, Full + "/Kor.X.Tests.csproj -v q --logger trx 2>&1 > C:/x/out.txt", $"cd \"{_tree.Replace('\\', '/')}/Kor.X.Tests\" && dotnet test" })
        {
            var r = Decide(command, Gate(null, Run444()));
            Assert.NotNull(r);
            Assert.Equal(BashGuard.AnsweredRule, r!.Rule);
            foreach (var part in new[] { "brain.TestRun 444", "27 Dec", "4517 of 4523 passed", "6 failed", "ecee1d96c", @"\\KOR-FS01\test-results$\x.trx", "KOR_RUN_BECAUSE=\"run 444:" }) Assert.Contains(part, r.Reason);
        }
    }

    [Fact]
    public void ItGoesAheadWhenTheVariableNamesThatRunAndSaysWhy()
    {
        var gate = Gate(null, Run444());
        Assert.Null(Decide("KOR_RUN_BECAUSE=\"run 444: the share was down during it\" " + Full, gate));
        Assert.Contains("run 444 again: run 444: the share was down", gate.Again);
        Assert.Null(Decide("$env:KOR_RUN_BECAUSE='run 444: the share was down during it'; " + Full, Gate(null, Run444()), "PowerShell"));
        Assert.NotNull(Decide("KOR_RUN_BECAUSE=\"run 444\" " + Full, Gate(null, Run444())));                               // no reason
        Assert.NotNull(Decide("KOR_RUN_BECAUSE=\"run 4441: the share was down during it\" " + Full, Gate(null, Run444()))); // another run
        var fresh = Gate();
        Assert.Null(Decide(Asked + Full, fresh));
        Assert.Null(fresh.Again);   // nothing was run again: nothing to log
    }

    [Fact]
    public void ANewCommitADirtyTreeAndAFilteredRunPass()
    {
        Assert.Null(Decide(Asked + Full, Gate(Clean(new string('a', 40)), Run444())));
        Assert.Null(Decide(Asked + Full, Gate(new TreeState(Sha, new[] { "1 .M N... a.cs" }), Run444())));
        Assert.Null(Decide(Full + " --filter \"FullyQualifiedName~A\"", Gate(null, Run444())));
        Assert.Null(Decide(Asked + "dotnet test Kor.Y.Tests", Gate(null, Run444())));
        Assert.Null(Decide(Asked + Full, Gate(null, Run444() with { Complete = false })));
    }

    [Fact]
    public void AFilteredRunIsRefusedOnlyForTheSameFilterAndNeverAskedForAQuestion()
    {
        var gate = () => Gate(null, Run444("FullyQualifiedName~A"));
        Assert.Contains("filter FullyQualifiedName~A", Decide(Full + " --filter \"FullyQualifiedName~A\"", gate())!.Reason);
        Assert.NotNull(Decide(Full + " --filter FullyQualifiedName~A", gate()));
        Assert.NotNull(Decide(Full + " --filter=FullyQualifiedName~A", gate()));
        Assert.Null(Decide(Full + " --filter \"FullyQualifiedName~a\"", gate()));
        Assert.Null(Decide(Full + " --filter \"FullyQualifiedName~A|FullyQualifiedName~B\"", gate()));
    }

    // ---- no question --------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("dotnet test Kor.X.Tests")]
    [InlineData("dotnet test Kor.X.Tests --logger trx")]                                             // a kept result answers no question
    [InlineData("dotnet test All.sln")]
    [InlineData("dotnet test Kor.X.Tests -c Release --no-build")]
    [InlineData("KOR_RUN_BECAUSE=\"baseline\" dotnet test Kor.X.Tests")]                             // one word is no question
    [InlineData("echo \"KOR_RUN_BECAUSE=does the whole suite pass here\"; dotnet test Kor.X.Tests")] // said, not set
    [InlineData("dotnet test Kor.X.Tests --filter \"FullyQualifiedName~A\"; dotnet test Kor.Y.Tests")]
    [InlineData("for p in Kor.X.Tests Kor.Y.Tests; do dotnet test $p; done")]
    public void AWholeRunWithNoQuestionIsAsked(string command)
    {
        var r = Decide(command, Gate());
        Assert.Equal(BashGuard.RuleOf(BashGuard.AppSuiteReason), r?.Rule);
        Assert.Null(Decide("export " + Asked.Trim() + "; " + command.Replace("KOR_RUN_BECAUSE=\"baseline\" ", ""), Gate()));
        Assert.Null(Decide("FULL_SUITE=1 " + command, Gate()));
    }

    [Theory]
    [InlineData("dotnet test Kor.X.Tests --list-tests")]
    [InlineData("dotnet test --help")]
    [InlineData("dotnet build Kor.X.Tests")]
    [InlineData("dotnet test Kor.X.Tests --filter \"Speed!=Slow\"")]
    [InlineData("grep \"dotnet test Kor.X.Tests\" notes.md")]
    [InlineData("git commit -m \"dotnet test Kor.X.Tests passes\"")]
    public void WhatIsNoWholeRunIsNotAsked(string command) => Assert.Null(Decide(command, Gate(null, Run444())));

    [Fact]
    public void ThePowerShellFormsAreRead()
    {
        Assert.NotNull(Decide(Full, Gate(), "PowerShell"));
        Assert.Null(Decide("$env:KOR_RUN_BECAUSE = 'does the whole suite pass here'\n" + Full, Gate(), "PowerShell"));
        Assert.Null(Decide("$env:FULL_SUITE='1'; " + Full, Gate(), "PowerShell"));
        Assert.Equal("the environment variable KOR_X is set", One("$env:KOR_X='1'; " + Full, Shell.PowerShell).Unmatched);
    }

    // ---- what is matched ----------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("dotnet test Kor.X.Tests")]
    [InlineData("dotnet test Kor.X.Tests/Kor.X.Tests.csproj -nologo -v:q -c Debug --blame-hang-timeout 5m 2>&1 | tail -5")]
    [InlineData("set -o pipefail; date; dotnet test Kor.X.Tests > C:/x/o.txt; echo $?")]
    [InlineData("dotnet build Kor.X.Tests && dotnet test Kor.X.Tests --no-build")]
    [InlineData("cd . && until mkdir C:/x/lock 2>/dev/null; do sleep 20; done; echo \"me $(date)\" > \"C:/x/lock/owner\"; dotnet test Kor.X.Tests")]
    [InlineData("if tasklist | grep -q testhost; then echo busy; exit 1; fi; dotnet test Kor.X.Tests")]
    [InlineData("KOR_RUN_BECAUSE=\"x\" FULL_SUITE=1 timeout 900 dotnet test Kor.X.Tests")]
    public void AMatchedRunNamesItsTreeProjectAndRepo(string command)
    {
        var c = One(command);
        Assert.Null(c.Unmatched);
        Assert.Equal(("Kor.X.Tests", "Operations"), (c.Project, c.Repo));
        Assert.Equal(_tree, c.Top, ignoreCase: true);
    }

    [Theory]
    [InlineData("KOR_LIVE=1 dotnet test Kor.X.Tests", "environment variable KOR_LIVE")]
    [InlineData("export KOR_LIVE=1; dotnet test Kor.X.Tests", "environment variable KOR_LIVE")]
    [InlineData("if true; then KOR_LIVE=1 dotnet test Kor.X.Tests; fi", "environment variable KOR_LIVE")]
    [InlineData("until mkdir C:/x/l; do sleep 20; done; env KOR_LIVE=1 dotnet test Kor.X.Tests", "environment variable KOR_LIVE")]
    [InlineData("dotnet test Kor.X.Tests -c Release", "configuration other than Debug")]
    [InlineData("dotnet test Kor.X.Tests -p:Speed=1", "option -p")]
    [InlineData("dotnet test Kor.X.Tests --settings a.runsettings", "option --settings")]
    [InlineData("dotnet test Kor.X.Tests -- RunConfiguration.X=1", "option --")]
    [InlineData("dotnet test Kor.X.Tests --no-build", "--no-build")]
    [InlineData("dotnet build Kor.Y.Tests && dotnet test Kor.X.Tests --no-build", "--no-build")]
    [InlineData("dotnet build Kor.X.Tests; dotnet test Kor.X.Tests --no-build", "--no-build")]
    [InlineData("dotnet build Kor.X.Tests\ndotnet test Kor.X.Tests --no-build", "--no-build")]
    [InlineData("dotnet build Kor.X.Tests || dotnet test Kor.X.Tests --no-build", "--no-build")]
    [InlineData("dotnet build Kor.X.Tests | tail -3 && dotnet test Kor.X.Tests --no-build", "--no-build")]
    [InlineData("! dotnet build Kor.X.Tests && dotnet test Kor.X.Tests --no-build", "--no-build")]
    [InlineData("true || dotnet build Kor.X.Tests && dotnet test Kor.X.Tests --no-build", "--no-build")]
    [InlineData("dotnet build Kor.X.Tests --help && dotnet test Kor.X.Tests --no-build", "--no-build")]
    [InlineData("dotnet build Kor.X.Tests && echo ok; dotnet test Kor.X.Tests --no-build", "--no-build")]
    [InlineData("cd Kor.Y.Tests && dotnet build && cd ../Kor.X.Tests && dotnet test --no-build", "--no-build")]
    [InlineData("dotnet build Kor.X.Tests -c Release && dotnet test Kor.X.Tests --no-build", "a build with a configuration")]
    [InlineData("dotnet test All.sln", "a solution")]
    [InlineData("dotnet test", "a solution")]
    [InlineData("cd Kor.X.Tests && dotnet test ../Kor.Gone.Tests", "Kor.Gone.Tests is not Kor.X.Tests")]
    [InlineData("cd Kor.X.Tests && dotnet test bin/Kor.Y.Tests.dll", "Kor.Y.Tests.dll is not Kor.X.Tests")]
    [InlineData("dotnet test Kor.X.Tests --filter \"$F\"", "the filter holds a variable")]
    [InlineData("git checkout other && dotnet test Kor.X.Tests", "could change the tree (git checkout other)")]
    [InlineData("sed -i s/a/b/ x.cs; dotnet test Kor.X.Tests", "could change the tree")]
    [InlineData("python -I tools/gen.py && dotnet test Kor.X.Tests", "could change the tree")]
    [InlineData("echo x > a.cs; dotnet test Kor.X.Tests", "could change the tree")]
    [InlineData("dotnet test Kor.X.Tests; dotnet test Kor.Y.Tests", "more than one dotnet test")]
    [InlineData("for i in 1 2 3; do dotnet test Kor.X.Tests; done", "in a loop")]
    [InlineData("if true; then cd Kor.X.Tests; fi; dotnet test", "inside a condition")]
    public void WhatTheStoreCannotTellApartIsNotMatchedAndSaysWhy(string command, string why)
    {
        foreach (var c in BashGuard.TestCalls(command, Shell.Bash, _tree)) Assert.Contains(why, c.Unmatched);
        var refused = Decide("export " + Asked.Trim() + "; " + command, Gate(null, Run444()));
        Assert.NotEqual(BashGuard.AnsweredRule, refused?.Rule);
    }

    [Fact]
    public void AnEarlierStepWritingIntoTheTreeByItsWholePathIsNotMatched()
    {
        var tree = _tree.Replace('\\', '/');
        Assert.Contains("writes new.cs in the tree", One($"echo x > \"{tree}/Kor.X.Tests/new.cs\"; {Full}").Unmatched);
        Assert.Null(One($"echo x > \"{tree}-other/new.cs\"; {Full}").Unmatched);
    }

    // ---- failing open ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void AFaultOrAnOverrunLetsTheRunGoAheadAndSaysSo()
    {
        var gates = new[]
        {
            new RunGate(_ => null, (_, _, _, _) => Run444()),
            new RunGate(_ => throw new IOException("disk gone"), (_, _, _, _) => Run444()),
            new RunGate(_ => Clean(), (_, _, _, _) => throw new InvalidOperationException("no database")),
            new RunGate(_ => Clean(), (_, _, _, _) => { Thread.Sleep(3000); return Run444(); }, TimeSpan.FromMilliseconds(200)),
        };
        foreach (var gate in gates)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Assert.Null(Decide(Asked + Full, gate));
            Assert.Contains("COULD NOT CHECK", gate.Note);
            Assert.True(clock.ElapsedMilliseconds < 2000);
        }
        var bare = Gate();
        Assert.Null(Decide(Asked + Full, bare));
        Assert.Contains("writes no TRX file", bare.Note);
        var kept = Gate();
        Assert.Null(Decide(Asked + Full + " --logger trx", kept));
        Assert.Null(kept.Note);
    }

    [Fact]
    public void ATreeIsCleanOnlyWithNothingTrackedOrUntrackedBesideTestOutput()
    {
        TreeState? P(string lines) => TreeState.Parse("# branch.oid " + Sha + "\n# branch.head x\n" + lines);
        Assert.True(P("")!.Clean);
        Assert.True(P("? Kor.X.Tests/TestResults/a.log\n? out.trx\n")!.Clean);
        Assert.False(P("? new.cs\n")!.Clean);
        Assert.False(P("1 .M N... 100644 100644 100644 a b Kor.X.Tests/TestResults/a.cs\n")!.Clean);   // a tracked file there counts
        Assert.Null(TreeState.Parse("# branch.oid (initial)\n"));
        using var repo = TempRepo.Create();
        var real = TreeState.Read(repo.Dir)!;
        Assert.Equal(40, real.Head.Length);
        Assert.True(real.Clean);
        File.WriteAllText(Path.Combine(repo.Dir, "untracked.cs"), "x");
        Assert.False(TreeState.Read(repo.Dir)!.Clean);
        Assert.Null(TreeState.Read(Path.GetTempPath()));
    }

    // ---- the class: a result stored against code it did not run (RunProof) ----------------------------------------------------

    /// <summary>One row per way in; the first is the honest run, so every other row fails by its one change alone. NOT COVERED: a real build
    /// and a real TRX (the version is given here; ARealBinarySaysItsCommit reads one), and what RunProof's summary says it cannot see.</summary>
    [Theory]
    [InlineData("nothing", null)]
    [InlineData("TRX started before the command", "started before the command")]
    [InlineData("TRX says no times", "does not say when")]
    [InlineData("TRX finished in the future", "finished outside the command")]
    [InlineData("TRX finished before it started", "finished outside the command")]
    [InlineData("the next run's TRX", "it is that run's")]
    [InlineData("bare logger, output cut", "no TRX file is shown")]
    [InlineData("two TRX files named", "no TRX file is shown")]
    [InlineData("another tree's binary", "not in this tree")]
    [InlineData("another project's binary", "the TRX is of Kor.Y.Tests")]
    [InlineData("two binaries", "no one test binary")]
    [InlineData("test binary of another commit", "Kor.X.Tests.dll was built from bbbbbbbbb")]
    [InlineData("library of another commit", "Kor.Lib.dll was built from bbbbbbbbb")]
    [InlineData("binary says no commit", "does not say which commit")]
    [InlineData("library missing", "no binary beside")]
    [InlineData("binary rebuilt during the run", "built after the tests started")]
    [InlineData("library rebuilt during the run", "built after the tests started")]
    [InlineData("a reference that cannot be followed", "cannot be followed")]
    [InlineData("library builds under an AssemblyName", null)]
    [InlineData("library builds under an AssemblyName, of another commit", "kor.dll was built from bbbbbbbbb")]
    [InlineData("the tests build under another AssemblyName", "not the one Kor.X.Tests builds (Other.dll)")]
    [InlineData("an AssemblyName with a property in it", "the AssemblyName in Kor.Lib.csproj cannot be read")]
    [InlineData("an AssemblyName with a condition", "the AssemblyName in Kor.Lib.csproj cannot be read")]
    [InlineData("an AssemblyName in a group with a condition", "the AssemblyName in Kor.Lib.csproj cannot be read")]
    [InlineData("an AssemblyName in a Choose", "the AssemblyName in Kor.Lib.csproj cannot be read")]
    [InlineData("an AssemblyName given twice", "the AssemblyName in Kor.Lib.csproj cannot be read")]
    [InlineData("two projects build one name", "two projects build Kor.X.Tests.dll")]
    [InlineData("HEAD moved", "the commit changed")]
    [InlineData("tree changed", "the tree changed")]
    [InlineData("tree dirty before", "not clean before")]
    [InlineData("git fails after", "git could not read")]
    public void AResultIsStoredOnlyWhenItIsShownToBeThisCommits(string way, string? why)
    {
        var store = new Memory();
        var other = new string('b', 40);
        var lib = Path.Combine(_tree, "Kor.X.Tests", "bin", "Kor.Lib.dll");
        var own = Path.Combine(_tree, "Kor.X.Tests", "bin", "Kor.X.Tests.dll");
        Start(Full + (way == "bare logger, output cut" ? " --logger trx" : " --logger \"trx;LogFileName=r.trx\""), "toolu_1", way == "tree dirty before" ? new TreeState(Sha, new[] { "? x.cs" }) : Clean());
        Thread.Sleep(20);
        if (way == "the next run's TRX") { Start(Full + " --filter A", "toolu_2", Clean()); Thread.Sleep(20); }
        var trx = way switch
        {
            "TRX started before the command" => Trx(startedAgo: 60),
            "TRX finished in the future" => Trx(finishedAgo: -600),
            "TRX finished before it started" => Trx(finishedAgo: 60),
            "another tree's binary" => Trx(binary: @"C:\other\Kor.X.Tests\bin\Kor.X.Tests.dll"),
            "another project's binary" => Trx(project: "Kor.Y.Tests"),
            _ => Trx(),
        };
        if (way == "TRX says no times") File.WriteAllText(trx, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(trx), "<Times[^>]*>", ""));
        if (way == "two binaries") File.WriteAllText(trx, File.ReadAllText(trx).Replace("</TestDefinitions>", "<UnitTest name=\"Z\" storage=\"C:\\z\\Kor.X.Tests.dll\" /></TestDefinitions>"));
        if (way == "library missing") File.Delete(lib);
        if (way == "binary rebuilt during the run") File.SetLastWriteTimeUtc(own, DateTime.UtcNow.AddSeconds(1));
        if (way == "library rebuilt during the run") File.SetLastWriteTimeUtc(lib, DateTime.UtcNow.AddSeconds(1));
        if (way == "a reference that cannot be followed") File.WriteAllText(Path.Combine(_tree, "Kor.Lib", "Kor.Lib.csproj"), "<Project><ProjectReference Include=\"$(Other)\" /></Project>");
        var kor = Path.Combine(_tree, "Kor.X.Tests", "bin", "kor.dll");
        var group = way switch
        {
            "library builds under an AssemblyName" or "library builds under an AssemblyName, of another commit" => "<PropertyGroup><AssemblyName>kor</AssemblyName></PropertyGroup>",
            "an AssemblyName with a property in it" => "<PropertyGroup><AssemblyName>$(X)kor</AssemblyName></PropertyGroup>",
            "an AssemblyName with a condition" => "<PropertyGroup><AssemblyName Condition=\"'$(X)' == ''\">kor</AssemblyName></PropertyGroup>",
            "an AssemblyName in a group with a condition" => "<PropertyGroup Condition=\"'$(X)' == ''\"><AssemblyName>kor</AssemblyName></PropertyGroup>",
            "an AssemblyName in a Choose" => "<Choose><When Condition=\"true\"><PropertyGroup><AssemblyName>kor</AssemblyName></PropertyGroup></When></Choose>",
            "an AssemblyName given twice" => "<PropertyGroup><AssemblyName>kor</AssemblyName><AssemblyName>kor</AssemblyName></PropertyGroup>",
            "two projects build one name" => "<PropertyGroup><AssemblyName>Kor.X.Tests</AssemblyName></PropertyGroup>",
            _ => null,
        };
        // the library's own-named binary is gone, so only its AssemblyName can find the one that is there
        if (group is not null) { File.WriteAllText(Path.Combine(_tree, "Kor.Lib", "Kor.Lib.csproj"), $"<Project>{group}</Project>"); File.Move(lib, kor); }
        if (way == "the tests build under another AssemblyName") File.WriteAllText(Path.Combine(_tree, "Kor.X.Tests", "Kor.X.Tests.csproj"), "<Project><PropertyGroup><AssemblyName>Other</AssemblyName></PropertyGroup></Project>");
        var output = way == "two TRX files named" ? $"Results File: {trx}\nResults File: C:\\z\\other.trx\n" : "cut";
        var after = way switch { "HEAD moved" => Clean(other), "tree changed" => new TreeState(Sha, new[] { "1 .M a.cs" }), "git fails after" => null, _ => Clean() };
        string? VersionOf(string f) => way == "binary says no commit" ? "1.0.0"
            : way == "test binary of another commit" && f == own || way == "library of another commit" && f == lib || way.EndsWith("AssemblyName, of another commit") && f == kor ? "1.0.0+" + other : "1.0.0+" + Sha;
        var said = TestRunIssues.Store("s", "toolu_1", true, output, w => w(store), @"\\KOR-FS01\test-results$", _ => after, _runs, (from, _) => from, VersionOf)[0];
        if (why is null) Assert.StartsWith("stored as brain.TestRun 1", said);
        else Assert.Contains(why, said);
        Assert.Equal(why is null ? 1 : 0, store.Runs.Count);
    }

    [Fact]
    public void AFileWrittenOverBetweenTheCheckAndTheStoreIsNotStored()
    {
        var store = new Memory();
        Assert.Contains("not the file that was checked", Assert.Throws<InvalidOperationException>(() => new TestBaselineService(store)
            .RecordRun(Trx(), "Operations", Sha, "Kor.X.Tests", null, null, @"\\KOR-FS01\test-results$", "s", (from, _) => from, false, new string('0', 64))).Message);
        Assert.Empty(store.Runs);
    }

    [Fact]
    public void ARealBinarySaysItsCommit() => Assert.Matches(@"\+[0-9a-f]{40}\z", RunProof.VersionOf(typeof(RunGateTests).Assembly.Location));

    // ---- the store --------------------------------------------------------------------------------------------------------------

    private sealed class Memory : ITestBaselineStore
    {
        public List<RecordedTestRun> Runs { get; } = new();
        public List<StoredTestResult> Results { get; } = new();
        public int InsertRun(RecordedTestRun run) { Runs.Add(run with { Id = Runs.Count + 1 }); return Runs.Count; }
        public void UpsertResult(StoredTestResult result) => Results.Add(result);
        public RecordedTestRun? LatestFullRun(string repo, string sha, string project, string? filter = null, bool completeOnly = false) =>
            Runs.LastOrDefault(r => r.Repo == repo && r.Sha == sha && r.Project == project && r.Filter == filter && (!completeOnly || r.Complete));
        public IReadOnlyList<StoredTestResult> ReadResults(string repo, string sha, string project) => Results;
        public IReadOnlyList<TestBaselineRow> ListBaselines(string repo, string line, string? project, bool reviewedOnly) => Array.Empty<TestBaselineRow>();
        public TestBaselineRow? GetBaseline(int id) => null;
        public int AddBaseline(TestBaselineRow row) => throw new NotSupportedException();
        public void ReviewBaseline(int id, string session) => throw new NotSupportedException();
        public void RetireBaseline(int id, string by, string because) => throw new NotSupportedException();
        public IReadOnlyList<RecordedTestRun> UnlandedRuns(string repo) => throw new NotSupportedException();
        public void MarkLanded(int id) => throw new NotSupportedException();
    }

    private string Trx(string name = "r.trx", string project = "Kor.X.Tests", string outcome = "Passed", double startedAgo = 0, double finishedAgo = 0, string? binary = null)
    {
        var at = DateTimeOffset.UtcNow;
        binary ??= Path.Combine(_tree, project, "bin", project + ".dll");
        var dir = Path.Combine(_tree, "Kor.X.Tests", "TestResults");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, name);
        File.WriteAllText(file, $"""
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Times start="{at.AddSeconds(-startedAgo):O}" finish="{at.AddSeconds(-finishedAgo):O}" /><Results>
            <UnitTestResult testName="A.B" outcome="{outcome}" /><UnitTestResult testName="A.C" outcome="Passed" /></Results>
            <TestDefinitions><UnitTest name="A.B" storage="{binary}"><TestMethod codeBase="{binary}" className="A" name="B" /></UnitTest></TestDefinitions>
            <ResultSummary outcome="Completed"><Counters total="2" /></ResultSummary></TestRun>
            """);
        return file;
    }

    private void Start(string command, string id, TreeState? before, bool background = false) =>
        new RunRecords("s", _tree, dir: _runs).Remember(command, Shell.Bash, null, 60000, background, id, before);

    private IReadOnlyList<string> Finish(Memory store, string? id, string? output = null, TreeState? after = null, bool returned = true, string session = "s") =>
        TestRunIssues.Store(session, id, returned, output, w => w(store), @"\\KOR-FS01\test-results$", _ => after ?? Clean(), _runs, (from, _) => from, _ => "1.0.0+" + Sha);

    [Fact]
    public void AFinishedRunIsStoredOnceWithItsCountsAndTheGateThenFindsIt()
    {
        var store = new Memory();
        Start(Full + " --logger \"trx;LogFileName=r.trx\"", "toolu_1", Clean());
        var trx = Trx(outcome: "Failed");
        Assert.StartsWith("stored as brain.TestRun 1: Operations ecee1d96c Kor.X.Tests (no filter)", Assert.Single(Finish(store, "toolu_1", $"Results File: {trx}\n\nFailed!  - Failed: 1")));
        var run = Assert.Single(store.Runs);
        Assert.Equal((2, 1, 1, true, "s", Sha, (string?)null), (run.Results, run.Passed, run.Failed, run.Complete, run.Session, run.Sha, run.Filter));
        Assert.Empty(store.Results);   // brain.TestResult is the latest per name: not this store's to move
        Assert.Empty(Finish(store, "toolu_1", $"Results File: {trx}"));   // its record is gone: once
        Assert.Empty(Directory.GetFiles(_runs, "*", SearchOption.AllDirectories));
        Assert.Equal(BashGuard.AnsweredRule, Decide(Full, new RunGate(_ => Clean(), (r, s, p, f) => store.LatestFullRun(r, s, p, f, true)))?.Rule);
        Start(Full + " --filter \"FullyQualifiedName~A\" --logger \"trx;LogFileName=named.trx\"", "toolu_2", Clean());
        Trx("named.trx");
        Assert.Contains("FullyQualifiedName~A", Assert.Single(Finish(store, "toolu_2", "the output was cut")));   // the logger's own name
        Assert.Equal("FullyQualifiedName~A", store.Runs[1].Filter);
    }

    [Theory]
    [InlineData("dirty before", "not clean before")]
    [InlineData("dirty after", "changed while it ran")]
    [InlineData("commit after", "the commit changed")]
    [InlineData("no trx", "no TRX file is shown")]
    [InlineData("old trx", "no TRX file is shown")]
    [InlineData("another project", "the TRX is of Kor.Y.Tests")]
    [InlineData("not matched", "environment variable KOR_LIVE")]
    public void WhatIsNotStoredSaysWhy(string way, string why)
    {
        var store = new Memory();
        var command = (way == "not matched" ? "KOR_LIVE=1 " : "") + Full + " --logger trx";
        Start(command, "toolu_1", way == "dirty before" ? new TreeState(Sha, new[] { "? x.cs" }) : Clean());
        var trx = way == "no trx" ? "" : Trx(project: way == "another project" ? "Kor.Y.Tests" : "Kor.X.Tests");
        if (way == "old trx") File.SetLastWriteTimeUtc(trx, DateTime.UtcNow.AddMinutes(-5));
        var after = way == "dirty after" ? new TreeState(Sha, new[] { "? x.cs" }) : way == "commit after" ? Clean(new string('b', 40)) : Clean();
        Assert.Contains(why, Assert.Single(Finish(store, "toolu_1", trx.Length > 0 ? $"Results File: {trx}" : "", after)));
        Assert.Empty(store.Runs);
    }

    [Fact]
    public void ABackgroundRunIsStoredOnlyOnceItsTrxIsThereAndOnlyInItsOwnSession()
    {
        var store = new Memory();
        Start(Full + " --logger \"trx;LogFileName=r.trx\"", "toolu_bg", Clean(), background: true);
        Assert.Empty(Finish(store, "toolu_bg", "Command running in background", returned: false));
        Assert.Empty(Finish(store, "toolu_other"));                    // still running: nothing said, still kept
        var trx = Trx();
        Assert.Empty(Finish(store, "toolu_other"));                    // just written: the logger may not be done
        File.SetLastWriteTimeUtc(trx, DateTime.UtcNow.AddSeconds(-1.9));
        Assert.Empty(Finish(store, "toolu_other", session: "another"));
        Thread.Sleep(300);
        Assert.StartsWith("stored as brain.TestRun 1", Assert.Single(Finish(store, "toolu_other")));
        Assert.Empty(Finish(store, "toolu_other"));
    }

    [Fact]
    public void AFaultOfTheShareOrTheDatabaseIsTriedAgainThreeTimesAndCostsNoOtherRun()
    {
        var store = new Memory();
        IReadOnlyList<string> Go(string id, bool down, string output = "") => TestRunIssues.Store("s", id, true, output,
            w => down ? throw new IOException("the share is down") : w(store), @"\\KOR-FS01\test-results$", _ => Clean(), _runs, (from, _) => from, _ => "1.0.0+" + Sha);
        Start(Full + " --logger \"trx;LogFileName=r.trx\"", "toolu_1", Clean());
        var trx = Trx();
        File.SetLastWriteTimeUtc(trx, DateTime.UtcNow.AddSeconds(-1.9));
        Assert.Contains("the share is down", Assert.Single(Go("toolu_1", true, $"Results File: {trx}")));
        Thread.Sleep(300);
        Assert.StartsWith("stored as brain.TestRun 1", Assert.Single(Go("toolu_2", false)));   // the next command, any command
        Start(Full + " --logger \"trx;LogFileName=b.trx\"", "toolu_3", Clean());
        Trx("b.trx");
        Assert.Contains("not stored yet", Assert.Single(Go("toolu_3", true)));
        Thread.Sleep(2100);
        Assert.Contains("not stored yet", Assert.Single(Go("x", true)));
        Assert.Contains("not stored yet", Assert.Single(Go("x", true)));
        Assert.Empty(Go("x", false));
        Assert.Single(store.Runs);
        Assert.Empty(Directory.GetFiles(_runs, "*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("--logger trx", "--logger \"trx;LogFileName=same.trx\"")]
    [InlineData("--logger \"trx;LogFileName=same.trx\"", "--logger \"trx;LogFileName=same.trx\"")]
    public void AStoppedWholeRunNeverTakesTheNextRunsTrx(string first, string second)
    {
        var store = new Memory();
        Start(Full + " " + first, "toolu_whole", Clean(), background: true);   // stopped: it never writes a TRX
        Thread.Sleep(50);
        Start(Full + " --filter \"FullyQualifiedName~A\" " + second, "toolu_filtered", Clean());
        Thread.Sleep(50);
        var trx = Trx("same.trx");
        Assert.Contains("FullyQualifiedName~A", Assert.Single(Finish(store, "toolu_filtered", $"Results File: {trx}")));
        Thread.Sleep(2200);
        Assert.All(Finish(store, "toolu_later"), said => Assert.StartsWith("not stored: ", said));
        Assert.Equal("FullyQualifiedName~A", Assert.Single(store.Runs).Filter);   // no whole run was stored
    }

    [Fact]
    public void AFreshClaimOfAnOldRunIsNotTakenBack()
    {
        Start(Full + " --logger \"trx;LogFileName=r.trx\"", "toolu_1", Clean());
        File.SetLastWriteTimeUtc(Assert.Single(Directory.GetFiles(_runs)), DateTime.UtcNow.AddHours(-1));
        Assert.True(Assert.Single(RunRecords.Waiting("s", _runs)).Claim());
        Assert.Empty(RunRecords.Waiting("s", _runs));
    }

    [Fact]
    public void AStoreCutOffByTheHooksLimitComesBack()
    {
        Start(Full + " --logger \"trx;LogFileName=r.trx\"", "toolu_1", Clean());
        Assert.True(Assert.Single(RunRecords.Waiting("s", _runs)).Claim());
        Assert.Empty(RunRecords.Waiting("s", _runs));   // another process has it
        File.SetLastWriteTimeUtc(Assert.Single(Directory.GetFiles(_runs)), DateTime.UtcNow.AddMinutes(-2));
        Assert.Single(RunRecords.Waiting("s", _runs));
    }

    [Fact]
    public void AForegroundRunMovedToTheBackgroundIsStoredWhenItEnds()
    {
        var store = new Memory();
        Start(Full + " --logger \"trx;LogFileName=r.trx\"", "toolu_1", Clean());
        Assert.Empty(Finish(store, "toolu_1", "moved to the background", returned: false));
        File.SetLastWriteTimeUtc(Trx(), DateTime.UtcNow.AddSeconds(-1.9));
        Thread.Sleep(300);
        Assert.StartsWith("stored as brain.TestRun 1", Assert.Single(Finish(store, "toolu_2")));
    }

    [Fact]
    public void ARunSeenGoneKeepsItsRecordForTheStore()
    {
        var project = Path.Combine(_tree, "Kor.X.Tests").ToLowerInvariant();
        Start(Full + " --logger \"trx;LogFileName=r.trx\"", "toolu_1", Clean(), background: true);
        var alive = new Proc("7", "testhost.exe", $"testhost.exe {project}\\bin\\kor.x.tests.dll", DateTime.UtcNow.ToString("o"));
        new RunRecords("s2", _tree, processes: () => new[] { alive }, dir: _runs).Snapshot();
        new RunRecords("s2", _tree, processes: () => Array.Empty<Proc>(), dir: _runs).Snapshot();
        Assert.Empty(Directory.GetFiles(_runs, "*.json"));   // W8 no longer counts it
        Assert.Equal("toolu_1", Assert.Single(RunRecords.Waiting("s", _runs)).ToolUseId);
    }

    [Fact]
    public void TestDiffReadsARunStoredByItselfFromItsTrx()
    {
        var store = new Memory();
        var service = new TestBaselineService(store);
        var trx = Trx(outcome: "Failed");
        service.RecordRun(trx, "Operations", Sha, "Kor.X.Tests", null, null, @"\\KOR-FS01\test-results$", "s", (from, _) => from, perTest: false);
        store.Runs[0] = store.Runs[0] with { TrxPath = trx };
        var r = service.CompareCommit("Operations", "develop", Sha, "Kor.X.Tests");
        Assert.StartsWith("NEW FAILURES", r.Verdict);   // never green for want of result rows
        File.AppendAllText(trx, " ");
        Assert.Contains("not the one recorded", Assert.Throws<InvalidOperationException>(() => service.CompareCommit("Operations", "develop", Sha, "Kor.X.Tests")).Message);
    }
}

/// <summary>The gate's one database read, on the real tables, rolled back.</summary>
[Collection(LiveDb.Name)]
public sealed class RunGateLiveTests
{
    [TestBaselineDatabaseFact]
    public void TheStoreMatchesTheFilterByteForByteAndCompleteRunsOnly()
    {
        var repo = "zz-run-gate-" + Guid.NewGuid().ToString("N");
        var sha = new string('c', 40);
        using var db = BrainDb.OpenRolledBack();
        var store = new SqlTestBaselineStore(db);
        int Add(string? filter, bool complete = true) => store.InsertRun(new RecordedTestRun
        {
            Repo = repo, Sha = sha, Project = "P", Filter = filter, Results = 1, Passed = 1, Complete = complete, TrxPath = @"\\KOR-FS01\x\a.trx", TrxSha256 = new string('d', 64), Session = "s",
        });
        var full = Add(null);
        var a = Add("FullyQualifiedName~A");
        Add("FullyQualifiedName~A", complete: false);
        Assert.Equal(full, store.LatestFullRun(repo, sha, "P")!.Id);
        Assert.Equal(a, store.LatestFullRun(repo, sha, "P", "FullyQualifiedName~A", true)!.Id);
        Assert.NotEqual(a, store.LatestFullRun(repo, sha, "P", "FullyQualifiedName~A")!.Id);
        Assert.Null(store.LatestFullRun(repo, sha, "P", "FullyQualifiedName~a", true));
        Assert.Null(store.LatestFullRun(repo, sha, "P", "FullyQualifiedName~A ", true));
        Assert.Null(store.LatestFullRun(repo, new string('e', 40), "P", null, true));
    }
}
