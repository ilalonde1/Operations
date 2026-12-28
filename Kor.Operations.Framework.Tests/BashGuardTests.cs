using System.Text.Json;
using System.Text.Json.Nodes;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// IAN'S PLAN step 6: claude_bash_guard.py's kept rules in C# (<see cref="BashGuard"/>), as the keep-or-cut list narrowed them.
/// COVERS: every judged refusal since 21 Nov of the rules that need no live state (walks, heredoc, pipefail, publish pipe, App
/// suite, App hang, the retired python -c rule) - full commands recovered from the sessions' transcripts
/// (Fixtures/bash-guard/judged.jsonl; two identifiers renamed so the secret guard passes it: $pw, `string token =`); a right
/// one refuses and a wrong one allows unless listed below with its reason; the Python guard's single-line CASES table
/// (Fixtures/bash-guard/python-cases.jsonl, 96 rows) agrees with the C# verdict unless listed with the narrowing that changed it;
/// the stateful rules (discard, hard reset, slow Core, W8) on built fixtures - a temporary git repo, a fake transcript, fake
/// processes, a temporary runs folder; rule 7's description fill; the run records and the overdue warning.
/// DOES NOT: run Claude Code (the hook JSON round trip is the replay's, job #76); compare with the Python on the same input
/// (the replay does, for the fill and the warnings); cover the multi-line Python heredoc cases (HEREDOC_REAL/BOUNDARIES: the
/// Python-escape half of the heredoc rule was narrowed away; inline Python is refused by DrafterPythonGuard).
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

    private BashGuard.Context Ctx(string? cwd = null, string? transcript = null, IReadOnlyList<Proc>? procs = null, string session = "s1") =>
        new(cwd, session, transcript, new RunRecords(session, cwd, null, () => procs ?? Array.Empty<Proc>(), Path.Combine(_tmp, "runs")));

    private BashGuard.Refusal? D(string tool, string cmd, BashGuard.Context? ctx = null) => BashGuard.Decide(tool, cmd, ctx ?? Ctx());

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "bash-guard", name);

    // ---- every judged refusal since 21 Nov of the stateless rules ----------------------------------------------------------

    /// <summary>Judged wrong, still refused: what the narrowing cannot tell apart (each named in its rule's summary).</summary>
    private static readonly Dictionary<int, string> KeptWrong = new()
    {
        [11811] = "find -type f over a 3-level demos folder: as shallow as 16898's runner folder (right); size is not known",
        [16162] = "dotnet test | grep -i DEBUG | head: no failure line passes - the judge allowed it as a diagnostic read",
        [14742] = "PowerShell publish | Select-Object -Last 1 (Time Elapsed) and no $LASTEXITCODE read",
        // office rule 13 restored 14 Dec (#154578): a filter that prints the outcome still replaces the exit code
        [11831] = Rule13, [11841] = Rule13, [11847] = Rule13, [15781] = Rule13, [16112] = Rule13, [16137] = Rule13,
        [16145] = Rule13, [16154] = Rule13, [16330] = Rule13, [16454] = Rule13, [16467] = Rule13, [16538] = Rule13,
        [16554] = Rule13, [16562] = Rule13, [16580] = Rule13, [16634] = Rule13, [16650] = Rule13, [16653] = Rule13,
        [16860] = Rule13, [17065] = Rule13, [17384] = Rule13, [17750] = Rule13, [18418] = Rule13,
    };

    private const string Rule13 = "pipefail: piped without pipefail or a status read; what the filter prints does not keep the exit code (rule 13)";

    /// <summary>Judged right, no longer refused by the bash guard - and by what it is still refused, or why not.</summary>
    private static readonly Dictionary<int, string> ReleasedRight = new()
    {
        [11839] = "python - <<'EOF' with a non-raw \\\\KOR-FS01 string: DrafterPythonGuard refuses inline Python outright (test below)",
    };

    public static IEnumerable<object[]> Judged() =>
        File.ReadLines(Fixture("judged.jsonl")).Select(l => JsonNode.Parse(l)!.AsObject())
            .Select(o => new object[] { (int)o["id"]!, o["judgement"]!.ToString(), o["rule"]!.ToString(), o["tool"]!.ToString(), o["command"]!.ToString() });

    [Theory]
    [MemberData(nameof(Judged))]
    public void EveryJudgedRefusalLandsAsJudged(int id, string judgement, string rule, string tool, string command)
    {
        var r = Other(D(tool, command));
        var refuse = judgement == "right" ? !ReleasedRight.ContainsKey(id) : KeptWrong.ContainsKey(id);
        Assert.True(refuse == (r is not null), $"#{id} [{judgement}] {rule}: {(r is null ? "allowed" : "refused: " + r.Rule)}");
        if (rule.StartsWith("Backslashes inside python -c", StringComparison.Ordinal)) Assert.Null(r);   // retired, not ported
    }

    /// <summary>The verdict of the rules these tables judged. A whole test run with no question stated is asked for one since 27 Dec
    /// (the run gate, Ian #166612; RunGateTests holds it): that ask is newer than every row here - 11812 and 12516, deliberate full
    /// runs judged wrongly refused, are asked too - and it says nothing about the rule a row is for.</summary>
    private static BashGuard.Refusal? Other(BashGuard.Refusal? r) => r?.Rule == BashGuard.RuleOf(BashGuard.AppSuiteReason) ? null : r;

    [Fact]
    public void TheReleasedRightPythonHeredocIsRefusedByTheNoInlinePythonGuard()
    {
        var cmd = File.ReadLines(Fixture("judged.jsonl")).Select(l => JsonNode.Parse(l)!.AsObject()).Single(o => (int)o["id"]! == 11839)["command"]!.ToString();
        Assert.Null(D("Bash", cmd));
        Assert.NotNull(DrafterPythonGuard.Decide("Bash", cmd, "C:/VIsual Studio Projects/Operations", null, "Operations"));
    }

    [Fact]
    public void TheFixtureHoldsEveryJudgedRowOfTheStatelessRules()
    {
        var rows = Judged().ToList();
        Assert.Equal(107, rows.Count);
        Assert.Equal(20, rows.Count(r => (string)r[1] == "right"));
    }

    // ---- the Python guard's own CASES table ------------------------------------------------------------------------------

    /// <summary>Line in claude_bash_guard_test.py -> why the C# verdict differs from the Python's.</summary>
    private static readonly Dictionary<int, string> Narrowed = new()
    {
        [138] = "heredoc narrowed: Python string escapes on stdin are no longer this rule's (DrafterPythonGuard refuses inline Python)",
        [139] = "heredoc narrowed (as 138)", [140] = "heredoc narrowed (as 138)", [143] = "heredoc narrowed (as 138)",
        [194] = "walk: the python os.walk branch is dropped (inline Python refused by DrafterPythonGuard)",
        [215] = "walk: python os.walk branch dropped (as 194)", [218] = "walk: python os.walk branch dropped (as 194)",
        [112] = "pipefail: --list-tests runs no build or test, as --help",
    };

    public static IEnumerable<object[]> PythonCases() =>
        File.ReadLines(Fixture("python-cases.jsonl")).Select(l => JsonNode.Parse(l)!.AsObject())
            .Select(o => new object[] { (int)o["line"]!, o["command"]!.ToString(), o["python"]!.ToString() });

    [Theory]
    [MemberData(nameof(PythonCases))]
    public void ThePythonCasesAgreeOrTheNarrowingSaysWhy(int line, string command, string python)
    {
        var tool = System.Text.RegularExpressions.Regex.IsMatch(command, @"\$\w+\s*=|Get-|Select-Object|\$LASTEXITCODE") ? "PowerShell" : "Bash";
        var r = python == "allow" ? Other(D(tool, command)) : D(tool, command);
        var csharp = r is null ? "allow" : "deny";
        if (Moved(command) && python == "deny" && !Narrowed.ContainsKey(line)) { Assert.Null(r); return; }
        if (Narrowed.TryGetValue(line, out var why))
        {
            Assert.True(python != csharp, $"line {line} is listed as narrowed ({why}) but C# agrees with the Python: {csharp}");
            return;
        }
        Assert.True(python == csharp, $"line {line}: python {python}, C# {csharp} {(r is null ? "" : r.Rule)}: {command}");
    }

    /// <summary>Kill by name and sqlcmd with no timeout are brain.Check rows now; python -c backslashes is retired.</summary>
    private static bool Moved(string c) =>
        System.Text.RegularExpressions.Regex.IsMatch(c, @"(?i)\b(?:Stop-Process|taskkill|pkill|killall|sqlcmd)\b|python3?\s+-c\b");

    // ---- pipefail: office rule 13 (restored 14 Dec, #154578: the port's "filter shows the outcome" allowance let the rule's
    //      own 14 Oct incident, `dotnet build | tail -30`, through) -------------------------------------------------------

    [Theory]
    [InlineData("dotnet build X 2>&1 | tail -30")]                                                    // the 14 Oct incident
    [InlineData("dotnet test X | grep -E \"Passed|Failed\"")]
    [InlineData("dotnet build x.sln | tail -5")]
    public void Rule13APipedBuildWithoutPipefailIsRefused(string cmd)
    {
        var r = D("Bash", cmd);
        Assert.NotNull(r);
        Assert.StartsWith(r!.Rule, BashGuard.PipedReason, StringComparison.Ordinal);   // Rule is the reason's first sentence
    }

    [Theory]
    [InlineData("Bash", "set -o pipefail && dotnet build X 2>&1 | tail -3")]
    [InlineData("Bash", "dotnet build X 2>&1 | tail -3; echo ${PIPESTATUS[0]}")]
    [InlineData("PowerShell", "dotnet build X | Select-Object -Last 5; $LASTEXITCODE")]
    public void Rule13APipedBuildThatKeepsTheExitCodePasses(string tool, string cmd) => Assert.Null(D(tool, cmd));

    // ---- pipefail: what counts as keeping the exit code -------------------------------------------------------------------

    [Theory]
    [InlineData("dotnet build X.csproj -v q 2>&1 | tail -30")]                                       // was allowed as "shows the outcome"
    [InlineData("dotnet build X -v q -nologo 2>&1 | grep -E \"error|Build succeeded\" | sort -u | head -5")]
    [InlineData("dotnet test X --filter \"FullyQualifiedName~A|FullyQualifiedName~B\" 2>&1 | grep -E \"Passed!|Failed!\"")]
    [InlineData("dotnet build X.csproj 2>&1 | wc -l")]
    [InlineData("dotnet build X | tail -1; echo '${PIPESTATUS[0]}'")]                                // single-quoted: no read
    [InlineData("set +o pipefail; set -o pipefail; set +o pipefail; dotnet build X | head -2")]
    [InlineData("(set -o pipefail); dotnet build X | head -2")]                                      // scope closed before the build
    public void APipedBuildThatLosesTheExitCodeIsRefused(string cmd) => Assert.NotNull(D("Bash", cmd));

    [Theory]
    [InlineData("set -o pipefail && dotnet build X 2>&1 | tail -3")]
    [InlineData("for f in a b; do set -o pipefail; dotnet test X --no-build 2>&1 | grep Passed; done")]
    [InlineData("dotnet build X 2>&1 | head -2; echo \"rc=${PIPESTATUS[0]}\"")]
    [InlineData("dotnet build --help 2>&1 | head -2")]
    [InlineData("dotnet test X --list-tests 2>&1 | grep -c Foo")]
    [InlineData("echo \"dotnet build X | head -1\"")]
    public void APipedBuildThatKeepsTheExitCodeOrRunsNoBuildPasses(string cmd) => Assert.Null(Other(D("Bash", cmd)));

    [Fact]
    public void PowerShellReadingLastExitCodePasses()
    {
        Assert.Null(Other(D("PowerShell", "dotnet test X 2>&1 | Select-Object -First 2; \"exit $LASTEXITCODE\"")));
        Assert.NotNull(D("PowerShell", "dotnet test X 2>&1 | Select-Object -First 2"));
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

    // ---- heredoc --------------------------------------------------------------------------------------------------------

    [Fact]
    public void AShareInAnUnquotedHeredocIsRefusedAndEverythingElsePasses()
    {
        Assert.NotNull(D("Bash", "cat > a.md <<EOF\nthe real path is \\\\KOR-302N\\KorStandardDetails\nEOF"));
        Assert.Null(D("Bash", "cat > a.md <<'EOF'\nthe real path is \\\\KOR-302N\\KorStandardDetails\nEOF"));        // quoted
        Assert.Null(D("Bash", "cat > a.md <<EOF\nthe real path is \\\\\\\\KOR-302N\\\\x\nEOF"));                       // doubled on purpose
        Assert.Null(D("Bash", "cat > a.md <<EOF\nscratchpad parkade\\\\diag and \\n\nEOF"));                         // a relative path
        Assert.Null(D("Bash", "echo \"<<EOF \\\\KOR-302N\\x\""));                                                    // no heredoc
        Assert.Null(D("PowerShell", "@\"\n\\\\KOR-302N\\x\n\"@ | Set-Content a.md"));
    }

    // ---- publish / deploy piped ----------------------------------------------------------------------------------------

    [Fact]
    public void APipedDeployIsRefusedAMentionAndAnExitReadPass()
    {
        Assert.NotNull(D("Bash", "pwsh -NoProfile -File \"C:\\x\\deploy-v36.ps1\" 2>&1 | Select-Object -First 5"));
        Assert.NotNull(D("PowerShell", ".\\build\\publish.ps1 2>&1 | Select-String error"));
        Assert.NotNull(D("Bash", "pwsh -Command \"& ./build/publish.ps1 | Select-Object -Last 2\""));
        Assert.Null(D("Bash", "kor.exe record --says \"deploy to KOR-302N: pwsh -File deploy.ps1 | tail\" | tail -1"));   // 16115
        Assert.Null(D("PowerShell", ".\\build\\publish.ps1 2>&1 | Select-String error; \"exit $LASTEXITCODE\""));
        Assert.Null(D("PowerShell", "Select-String -Path .\\build\\publish.ps1 -Pattern x | ForEach-Object { $_ }"));
    }

    // ---- App suites and the slow Core suite ------------------------------------------------------------------------------

    [Fact]
    public void TheAppSuitesAndTheirNarrowings()
    {
        const string app = "dotnet test Kor.Operations.App/Kor.Transmittals.App.Tests/Kor.Operations.App.Tests.csproj --no-build";
        Assert.NotNull(D("Bash", app));
        Assert.Null(D("Bash", "FULL_SUITE=1 " + app));
        Assert.NotNull(D("Bash", app + " --logger trx"));                  // since 27 Dec a whole run says its question (RunGateTests)
        Assert.Null(D("Bash", "KOR_RUN_BECAUSE=\"does the whole App suite pass\" " + app + " > C:/x/full.txt 2>&1"));   // 12516
        Assert.Null(D("Bash", app + " --filter \"FullyQualifiedName~BdReports\""));
        const string hang = "dotnet test EngineeringTools.Tests/Kor.Operations.EngineeringTools.Tests.csproj --no-build -nologo";
        Assert.NotNull(D("Bash", hang));
        Assert.Null(D("Bash", hang + " --filter \"FullyQualifiedName~PdfToSafe\" --blame-hang-timeout 120s"));
    }

    [Fact]
    public void ASlowCoreRunWithMissingInputsIsRefusedUnlessFilteredOrDeliberate()
    {
        var tree = Path.Combine(_tmp, "KOR.Drafter");
        Directory.CreateDirectory(Path.Combine(tree, ".git"));
        var intake = Path.Combine(tree, "Kor.Operations.EngineeringTools.Core.Tests", "Intake");
        Directory.CreateDirectory(intake);
        File.WriteAllText(Path.Combine(intake, "SixSetsBuildAsBankedTests.cs"), "var p = @\"\\\\Kor-fs01\\Projects\\x\\a.pdf\";");
        var ctx = Ctx(cwd: tree);
        const string run = "dotnet test Kor.Operations.EngineeringTools.Core.Tests";
        var r = D("Bash", run, ctx);
        Assert.NotNull(r);
        Assert.Contains("a.pdf", r!.Reason);
        Assert.Equal(BashGuard.SlowCoreReason, r.Rule);
        Assert.Null(D("Bash", run + " --filter \"Speed!=Slow\"", ctx));
        Assert.Null(D("Bash", run + " --filter \"FullyQualifiedName~ATakeoffPinIsKeptOnFs01Tests\"", ctx));   // 15335
        Assert.NotNull(D("Bash", run + " --filter \"FullyQualifiedName~SixSetsBuildAsBankedTests\"", ctx));
        Assert.Null(D("Bash", "KOR_RUN_BECAUSE=\"which tests fail on the base\" " + run + " --logger \"trx;LogFileName=base-full.trx\"", ctx));   // 16127
    }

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

    // ---- W8, the run records and the overdue warning ----------------------------------------------------------------------

    private (string Root, string Proj) Tree()
    {
        var root = Path.Combine(_tmp, "Repo");
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        var proj = Path.Combine(root, "App.Tests");
        Directory.CreateDirectory(proj);
        File.WriteAllText(Path.Combine(proj, "App.Tests.csproj"), "<Project/>");
        return (root.ToLowerInvariant(), proj.ToLowerInvariant());
    }

    [Fact]
    public void W8RefusesABuildOfATreeItsOwnProjectIsTestingIn()
    {
        var (root, proj) = Tree();
        var host = new Proc("13784", "testhost.exe", $"\"C:\\x\\testhost.exe\" --runtimeconfig \"{proj}\\bin\\Debug\\App.Tests.runtimeconfig.json\"", DateTimeOffset.UtcNow.ToString("o"));
        var r = D("Bash", "dotnet build App.Tests", Ctx(cwd: root, procs: new[] { host }));
        Assert.NotNull(r);
        Assert.StartsWith($"W8: the tree you are building ({root}) is busy", r!.Reason);
        Assert.Contains("pid 13784 testhost.exe", r.Reason);
        Assert.StartsWith("owner session unknown; dotnet build", r.Matched);
        Assert.Null(D("Bash", "dotnet build App.Tests", Ctx(cwd: root)));                                         // nothing running
        Assert.Null(D("Bash", "dotnet build App.Tests", Ctx(cwd: _tmp, procs: new[] { host })));                   // another tree
        Assert.Null(D("Bash", "echo \"dotnet build App.Tests\"", Ctx(cwd: root, procs: new[] { host })));          // a mention
    }

    [Fact]
    public void ARunIsRememberedNamedAsItsOwnerAndWarnedWhenOverdue()
    {
        var (root, proj) = Tree();
        var dir = Path.Combine(_tmp, "runs");
        var start = DateTimeOffset.UtcNow.AddMinutes(-10);
        new RunRecords("s1", root, start, () => Array.Empty<Proc>(), dir).Remember("dotnet test App.Tests", Shell.Bash, "~2 min: test", 600000, false);
        var rec = JsonNode.Parse(File.ReadAllText(Assert.Single(Directory.GetFiles(dir, "*.json"))))!.AsObject();
        Assert.Equal(2.0, rec["promised_minutes"]!.GetValue<double>());
        Assert.Equal("description", rec["promise_source"]!.ToString());
        Assert.Equal(proj, Assert.Single(rec["targets"]!.AsArray())!.ToString());
        var host = new Proc("77", "testhost.exe", $"testhost.exe {proj}\\bin\\x.dll", start.AddSeconds(3).ToString("o"));
        // another session's build of the same tree names the owner
        var other = new BashGuard.Context(root, "s2", null, new RunRecords("s2", root, null, () => new[] { host }, dir));
        Assert.Contains("owner session s1; start folder", BashGuard.Decide("Bash", "dotnet build App.Tests", other)!.Reason);
        // the owner, past twice its promise, is told once per 30 minutes
        var w = new RunRecords("s1", root, null, () => new[] { host }, dir).Warnings();
        Assert.Contains("other sessions are blocked", Assert.Single(w));
        Assert.Contains("promised 2 min", w[0]);
        Assert.Empty(new RunRecords("s1", root, null, () => new[] { host }, dir).Warnings());
        Assert.Empty(new RunRecords("s2", root, DateTimeOffset.UtcNow.AddHours(1), () => new[] { host }, dir).Warnings());  // not s2's run
        // a successful snapshot without the observed process prunes the record
        _ = new RunRecords("s1", root, null, () => Array.Empty<Proc>(), dir).Snapshot();
        Assert.Empty(Directory.GetFiles(dir, "*.json"));
    }

    // ---- rule 7: the description fill (claude_bash_guard_test.py duration_cases) ---------------------------------------------

    [Theory]
    [InlineData(600000, null, "up to 10 min: command")]
    [InlineData(600000, "Run the App suite (~3 min)", "up to 10 min: Run the App suite (~3 min)")]
    [InlineData(600000, "~3 min: run the App suite", null)]
    [InlineData(600000, "~1-2 min: run the viewer check", null)]
    [InlineData(600000, "~1-2: run the viewer check", "up to 10 min: ~1-2: run the viewer check")]
    [InlineData(180000, "90 s: build and test", null)]
    [InlineData(150001, "x", "up to 3 min: x")]
    [InlineData(60000, null, null)]
    [InlineData(600000, "up to 10 min: Run the suite", null)]                // filled once only (the Python filled it twice)
    public void ALongCallGetsItsCeilingWrittenIntoTheDescription(int timeout, string? description, string? expected)
    {
        var input = new JsonObject { ["command"] = "dotnet build -c Release", ["timeout"] = timeout, ["run_in_background"] = false };
        if (description is not null) input["description"] = description;
        using var doc = JsonDocument.Parse(input.ToJsonString());
        var fill = BashGuard.DescriptionFill(doc.RootElement);
        Assert.Equal(expected, fill?["description"]?.ToString());
        if (fill is null) return;
        Assert.Equal("dotnet build -c Release", fill["command"]!.ToString());   // every other field carried
        Assert.Equal(timeout, fill["timeout"]!.GetValue<int>());
        Assert.False(fill["run_in_background"]!.GetValue<bool>());
    }

    [Fact]
    public void ADefaultTimeoutIsNotFilled()
    {
        using var doc = JsonDocument.Parse("{\"command\":\"dotnet build\",\"description\":\"Run the Data suite\"}");
        Assert.Null(BashGuard.DescriptionFill(doc.RootElement));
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

    [Fact]
    public void D9_ThePipefailCaseOf21375_PassesAtThePin()
    {
        // F5.6: 21375 does not reproduce here (BashGuard.Pipes.cs reads the grep of Passed!|Failed! as no status keeper only when
        // pipefail is off - the logged row came from the 21 Dec binary); fixture only, as the fix list says
        Assert.Null(D("Bash", "cd \"/c/VIsual Studio Projects/Operations-sd-9677/Kor.Operations.App/EngineeringTools.Tests\" && set -o pipefail && for i in 1 2 3; do dotnet test --no-build --filter \"FullyQualifiedName~PublishCaptureChurnTests\" -nologo 2>&1 | grep -E \"Passed!|Failed!\"; grep -E \"previewed|preview |differs:\" \"$TEMP/kor-sd-churn/churn.txt\" | grep -v \"^content\\|^resources\" | cut -c1-200; done", Ctx()));
    }
}
