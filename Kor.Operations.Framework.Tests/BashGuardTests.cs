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
    };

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
        var r = D(tool, command);
        var refuse = judgement == "right" ? !ReleasedRight.ContainsKey(id) : KeptWrong.ContainsKey(id);
        Assert.True(refuse == (r is not null), $"#{id} [{judgement}] {rule}: {(r is null ? "allowed" : "refused: " + r.Rule)}");
        if (rule.StartsWith("Backslashes inside python -c", StringComparison.Ordinal)) Assert.Null(r);   // retired, not ported
    }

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

    private const string ShowsOutcome = "pipefail narrowed: the filter (tail, grep error/Passed) shows a failure line";

    /// <summary>Line in claude_bash_guard_test.py -> why the C# verdict differs from the Python's.</summary>
    private static readonly Dictionary<int, string> Narrowed = new()
    {
        [138] = "heredoc narrowed: Python string escapes on stdin are no longer this rule's (DrafterPythonGuard refuses inline Python)",
        [139] = "heredoc narrowed (as 138)", [140] = "heredoc narrowed (as 138)", [143] = "heredoc narrowed (as 138)",
        [194] = "walk: the python os.walk branch is dropped (inline Python refused by DrafterPythonGuard)",
        [215] = "walk: python os.walk branch dropped (as 194)", [218] = "walk: python os.walk branch dropped (as 194)",
        [112] = "pipefail: --list-tests runs no build or test, as --help",
        [102] = ShowsOutcome, [103] = ShowsOutcome, [113] = ShowsOutcome, [123] = ShowsOutcome, [124] = ShowsOutcome, [125] = ShowsOutcome,
        [126] = ShowsOutcome, [129] = ShowsOutcome, [130] = ShowsOutcome, [131] = ShowsOutcome, [132] = ShowsOutcome, [173] = ShowsOutcome,
        [174] = ShowsOutcome, [175] = ShowsOutcome, [1281] = ShowsOutcome, [1283] = ShowsOutcome, [1284] = ShowsOutcome, [1285] = ShowsOutcome,
        [1286] = ShowsOutcome, [1287] = ShowsOutcome, [1288] = ShowsOutcome, [1289] = ShowsOutcome, [1290] = ShowsOutcome, [1291] = ShowsOutcome,
        [1293] = ShowsOutcome,
    };

    public static IEnumerable<object[]> PythonCases() =>
        File.ReadLines(Fixture("python-cases.jsonl")).Select(l => JsonNode.Parse(l)!.AsObject())
            .Select(o => new object[] { (int)o["line"]!, o["command"]!.ToString(), o["python"]!.ToString() });

    // the outcome-showing filter of a Python pipefail case swapped for one that hides it, so the protection logic (pipefail
    // scope, the PIPESTATUS element, comments, quotes, subshells) is still held to the Python's verdict
    private static readonly System.Text.RegularExpressions.Regex Showing =
        new(@"tail(?:\s+-\d+)?(?=\s*(?:[;)}""]|\z))|grep (?:Passed|error|-E ""error"")");

    [Theory]
    [MemberData(nameof(PythonCases))]
    public void ThePythonCasesAgreeOrTheNarrowingSaysWhy(int line, string command, string python)
    {
        var tool = System.Text.RegularExpressions.Regex.IsMatch(command, @"\$\w+\s*=|Get-|Select-Object|\$LASTEXITCODE") ? "PowerShell" : "Bash";
        var r = D(tool, command);
        var csharp = r is null ? "allow" : "deny";
        if (Moved(command) && python == "deny" && !Narrowed.ContainsKey(line)) { Assert.Null(r); return; }
        if (Narrowed.TryGetValue(line, out var why))
        {
            Assert.True(python != csharp, $"line {line} is listed as narrowed ({why}) but C# agrees with the Python: {csharp}");
            if (why != ShowsOutcome) return;
            var hiding = Showing.Replace(command, "grep -i warning");
            Assert.NotEqual(command, hiding);
            var h = D(tool, hiding);
            Assert.True(python == (h is null ? "allow" : "deny"), $"line {line} with a hiding filter: python {python}, C# {(h is null ? "allow" : "deny")}: {hiding}");
            return;
        }
        Assert.True(python == csharp, $"line {line}: python {python}, C# {csharp} {(r is null ? "" : r.Rule)}: {command}");
    }

    /// <summary>Kill by name and sqlcmd with no timeout are brain.Check rows now; python -c backslashes is retired.</summary>
    private static bool Moved(string c) =>
        System.Text.RegularExpressions.Regex.IsMatch(c, @"(?i)\b(?:Stop-Process|taskkill|pkill|killall|sqlcmd)\b|python3?\s+-c\b");

    // ---- pipefail: the simulation ----------------------------------------------------------------------------------------

    [Theory]
    [InlineData("dotnet build X.csproj 2>&1 | grep -i warning | sort -u | head")]                    // 17119's shape
    [InlineData("dotnet build X.csproj 2>&1 | head -2")]
    [InlineData("dotnet build X.csproj 2>&1 | tail -1")]                                             // Time Elapsed
    [InlineData("dotnet build X.csproj 2>&1 | wc -l")]
    [InlineData("dotnet build X.csproj 2>&1 | grep -c error")]
    [InlineData("dotnet build X.csproj 2>&1 | awk '/x/'")]                                           // unknown: hides
    [InlineData("dotnet test X --no-build 2>&1 | grep -i DEBUG")]
    [InlineData("dotnet build X | tail -1; echo '${PIPESTATUS[0]}'")]                                // single-quoted: no read
    [InlineData("set +o pipefail; set -o pipefail; set +o pipefail; dotnet build X | head -2")]
    public void APipeThatHidesAFailureIsRefused(string cmd) => Assert.NotNull(D("Bash", cmd));

    [Theory]
    [InlineData("dotnet build X.csproj -v q 2>&1 | tail -30")]
    [InlineData("dotnet build X -v q -nologo 2>&1 | grep -E \"error|Build succeeded\" | sort -u | head -5")]
    [InlineData("dotnet build X -v q 2>&1 | grep -E \"rror\\(s\\)\"")]
    [InlineData("dotnet test X --filter \"FullyQualifiedName~A|FullyQualifiedName~B\" 2>&1 | grep -E \"Passed!|Failed!\"")]
    [InlineData("dotnet test X --no-build 2>&1 | grep -vE \"^\\s*at |^$\" | head -40")]
    [InlineData("dotnet test X --no-build 2>&1 | grep -A4 \"Assert\\|Collection\" | head -10")]
    [InlineData("set -o pipefail && dotnet build X 2>&1 | tail -3")]
    [InlineData("for f in a b; do set -o pipefail; dotnet test X --no-build 2>&1 | grep Passed; done")]
    [InlineData("dotnet build X 2>&1 | head -2; echo \"rc=${PIPESTATUS[0]}\"")]
    [InlineData("dotnet build --help 2>&1 | head -2")]
    [InlineData("dotnet test X --list-tests 2>&1 | grep -c Foo")]
    [InlineData("echo \"dotnet build X | head -1\"")]
    public void APipeThatShowsTheOutcomeOrIsProtectedPasses(string cmd) => Assert.Null(D("Bash", cmd));

    [Fact]
    public void PowerShellReadingLastExitCodePasses()
    {
        Assert.Null(D("PowerShell", "dotnet test X 2>&1 | Select-Object -First 2; \"exit $LASTEXITCODE\""));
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
        Assert.Null(D("Bash", app + " --logger trx"));
        Assert.Null(D("Bash", app + " > C:/x/full.txt 2>&1"));                                                     // 12516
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
        Assert.Null(D("Bash", run + " --logger \"trx;LogFileName=base-full.trx\"", ctx));                    // 16127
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
}
