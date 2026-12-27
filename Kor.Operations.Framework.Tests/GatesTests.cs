using System.Text.RegularExpressions;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Gates;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// kor gates (row 9657, IAN'S PLAN step 6). COVERS, with no database: a settings fixture and a git hooks fixture map each
/// hook line to the right carrier and gate names (kor verbs through GateCatalog.KorVerbGates, scripts through the names
/// their source logs under, $CLAUDE_PROJECT_DIR and $(git rev-parse --show-toplevel) resolved, a pre-push.bak never read);
/// a GuardRefusal name no source carries is listed as unmapped; a gate with 0 refusals is listed; every counted refusal
/// lands on exactly one row and the totals are the rows' sums; kor-enforce refusals split per check, a retired check and a
/// rule naming no check each on their own row; the window edge with -07:00 rows is decided by instant; logs nothing is
/// marked both ways; vw_GuardWeek agreement; --repo; rule 4 (FLAGGED FOR CUT at more than a third of judged refusals wrong,
/// exactly a third not, 0 judged says unjudged, an unwired gate says already unwired); and, against this repo's SOURCE, every guard-name constant compiled
/// into kor is carried by a verb and lives in the file kor gates names, and no LogGuardRefusal call passes a literal name.
/// DOES NOT COVER: the live read (run by hand: kor gates --text); a guard name built at run time or passed through a
/// variable or tuple other than a const (the literal scan sees only LogGuardRefusal(x, "..."); a tuple like
/// ("board-row-pin", ...) before this change would have passed it).
/// </summary>
public class GatesTests
{
    private const string Repo = "Framework";
    private const string Dir = @"C:\fixture\Framework";

    private static readonly DateTimeOffset Since = new(2026, 12, 7, 18, 30, 0, TimeSpan.Zero);
    private static readonly TimeSpan Local = TimeSpan.FromHours(-7);

    private const string Settings = """
    {
      "hooks": {
        "PreToolUse": [
          { "matcher": "Bash", "hooks": [ { "type": "command", "command": "python \"C:/VIsual Studio Projects/Operations/tools/claude_bash_guard.py\"" } ] },
          { "matcher": "Bash", "hooks": [ { "type": "command", "command": "python \"$CLAUDE_PROJECT_DIR/tools/claude_api_guard.py\"" } ] },
          { "matcher": "Bash", "hooks": [ { "type": "command", "command": "python \"C:/VIsual Studio Projects/Operations/tools/claude_asked_guard.py\"" } ] },
          { "matcher": "Bash|PowerShell|Write|Edit|MultiEdit|NotebookEdit", "hooks": [ { "type": "command", "command": "C:/KOR-Operations/kor/kor.exe enforce --module \"Framework\" --hook" } ] },
          { "matcher": "*", "hooks": [ { "type": "command", "command": "C:/KOR-Operations/kor/kor.exe context --module \"Framework\" --hook" } ] },
          { "matcher": "SendMessage", "hooks": [ { "type": "command", "command": "python -I \"C:/VIsual Studio Projects/Framework/tools/kor_handover.py\" guard --hook" } ] }
        ],
        "Stop": [
          { "hooks": [ { "type": "command", "command": "C:/KOR-Operations/kor/kor.exe recall --hook --push-back" } ] },
          { "hooks": [ { "type": "command", "command": "C:/KOR-Operations/kor/kor.exe capture-check --hook" } ] }
        ],
        "SessionStart": [
          { "hooks": [ { "type": "command", "command": "C:/KOR-Operations/kor/kor.exe capture-start --hook" } ] }
        ]
      }
    }
    """;

    private const string PrePush = """
    #!/bin/sh
    # python -I "C:/commented/out.py"
    input=$(cat)
    rc=0
    printf '%s\n' "$input" | python -I "C:/VIsual Studio Projects/Framework/tools/git_hooks/pre_push_review.py" "$@" || rc=1
    printf '%s\n' "$input" | "C:/KOR-Operations/kor/kor.exe" capture-git pre-push "$@" --result "$rc" --hook
    exit $rc
    """;

    // what each script's source logs under (as GateCatalog.ScriptGuardNames would read it); the asked guard logs nothing
    private static IReadOnlyList<string>? Names(string path) => Path.GetFileName(path.Replace('\\', '/')) switch
    {
        "claude_bash_guard.py" => new[] { "bash" },
        "claude_api_guard.py" => new[] { "api" },
        "pre_push_review.py" => new[] { "pre_push_review" },
        "claude_asked_guard.py" or "kor_handover.py" => Array.Empty<string>(),
        _ => null,
    };

    private static List<HookLine> Hooks() =>
        GateCatalog.SettingsHooks(Repo, Settings)
            .Concat(GateCatalog.GitHooks(Repo, new[] { ("pre-push", PrePush), ("pre-push.bak-20261102", "python -I \"C:/old/never_runs.py\"") }))
            .ToList();

    private static LiveCheck Check(int id, string module = "Office", string tool = "Bash") =>
        new(id, 100 + id, "lesson", "name-" + id, module, tool, Rules.FieldOf(tool), "pattern-" + id, new[] { "x" }, new[] { "y" }, "says");

    private static RefusalRow Row(string guard, string? rule = null, string? judgement = null, string? repo = Repo, DateTimeOffset? at = null) =>
        new(guard, rule, repo, judgement, at ?? new DateTimeOffset(2026, 12, 10, 9, 0, 0, Local));

    private static GateReport Build(IReadOnlyList<RefusalRow> rows, IReadOnlySet<string>? ever = null, string? repo = null,
                                    IReadOnlyList<LiveCheck>? checks = null, IReadOnlyList<CompiledGuard>? compiled = null) =>
        GateList.Build(new GateInputs(new[] { Repo }, Hooks(), Names, new Dictionary<string, string> { [Repo] = Dir },
            checks ?? new[] { Check(964), Check(3771, module: "Operations") }, compiled ?? Array.Empty<CompiledGuard>(), rows,
            ever ?? new HashSet<string>(rows.Select(r => r.Guard).Append("bash").Append("api"), StringComparer.OrdinalIgnoreCase),
            Since, 7, repo));

    private static Gate Of(GateReport r, string name) => Assert.Single(r.Gates, g => g.Name == name);

    [Fact]
    public void ASettingsFixtureMapsEachHookToItsGateNames()
    {
        var r = Build(Array.Empty<RefusalRow>());
        var names = r.Gates.Select(g => g.Name).ToHashSet();
        // scripts: the names their source logs under, or the carrier when it logs nothing
        // IAN'S PLAN step 6: kor enforce carries the bash guard's kept rules under the same name; the .py carries it too until
        // its settings entries are removed
        Assert.Equal(new[] { "claude_bash_guard.py", "kor enforce" }, Of(r, "bash").Carriers);
        Assert.Equal("claude_api_guard.py", Assert.Single(Of(r, "api").Carriers));
        Assert.True(Of(r, "claude_asked_guard.py").LogsNothing);
        Assert.True(Of(r, "kor_handover.py guard").LogsNothing);
        // kor enforce: its compiled gates, never the kor-enforce umbrella (split per check)
        foreach (var n in new[] { DrafterPythonGuard.GuardName, DrafterPythonGuard.EnrolledGuardName, AppZipGuard.GuardName,
                                  NetopsScratchGuard.GuardName, SqlWriteCutGuard.GuardName, SqlWriteCutGuard.PinGuardName,
                                  Budget.BudgetStore.GuardName, CoordinatorRoleGuard.GuardName, BashGuard.GuardName })
            Assert.Contains("kor enforce", Of(r, n).Carriers);
        Assert.DoesNotContain(CheckStore.Guard, names);
        // kor context carries three logged gates
        foreach (var n in new[] { Context.ContextGuard.GuardName, Context.ReadGuard.GuardName, Whole.WholeGate.GuardName })
            Assert.Equal(new[] { "PreToolUse[*]" }, Of(r, n).Fires);
        // capture-check: its own block, logged as 'capture-check' since D9 item (d) (the absence guard it carried is cut, D9);
        // push-back logs under its constant (D9 W8.3)
        Assert.DoesNotContain("absence", names);
        Assert.Contains("kor capture-check", Of(r, Capture.SessionCapture.GuardName).Carriers);
        // a logged gate: "logs nothing" only until its first row (GateList: a name with no row ever)
        Assert.False(Of(Build(new[] { Row(Capture.SessionCapture.GuardName) }), Capture.SessionCapture.GuardName).LogsNothing);
        Assert.Equal(new[] { "kor recall --push-back" }, Of(r, Recall.PushBack.GuardName).Carriers);
        Assert.Equal(new[] { "Stop[*]" }, Of(r, Recall.PushBack.GuardName).Fires);
        Assert.DoesNotContain(r.Gates, g => g.Name == "kor recall --push-back");
        Assert.True(Of(r, "kor capture-start").LogsNothing);
        // git hooks: the pre-push script and kor capture-git; the comment and the .bak never count
        Assert.Equal("g", Of(r, "pre_push_review").Sources);
        Assert.Equal(new[] { "git pre-push[*]" }, Of(r, "pre_push_review").Fires);
        Assert.Contains("kor capture-git", names);
        Assert.DoesNotContain(names, n => n.Contains("never_runs") || n.Contains("out.py"));
        // checks: one gate per live check, where its module reaches (Office: here; Operations: not in Framework)
        Assert.Equal(new[] { Repo }, Of(r, "brain.Check #964").Repos);
        Assert.Equal(new[] { "PreToolUse[Bash]" }, Of(r, "brain.Check #964").Fires);
        Assert.Empty(Of(r, "brain.Check #3771").Repos);
    }

    [Theory]
    [InlineData("python \"$CLAUDE_PROJECT_DIR/tools/claude_bash_guard.py\"", "claude_bash_guard.py", @"C:\fixture\Framework\tools/claude_bash_guard.py")]
    [InlineData("python \"${CLAUDE_PROJECT_DIR}/tools/x_guard.py\" --flag", "x_guard.py", @"C:\fixture\Framework\tools/x_guard.py")]
    [InlineData("exec python -I \"$(git rev-parse --show-toplevel)/tools/git_hooks/post_rewrite.py\" \"$@\"", "post_rewrite.py", @"C:\fixture\Framework\tools/git_hooks/post_rewrite.py")]
    [InlineData("python -I \"C:/VIsual Studio Projects/Framework/tools/framework_selftest.py\" check-version", "framework_selftest.py check-version", "C:/VIsual Studio Projects/Framework/tools/framework_selftest.py")]
    [InlineData("C:/KOR-Operations/kor/kor.exe recall --hook", "kor recall", null)]
    [InlineData("C:/KOR-Operations/kor/kor.exe recall --hook --push-back", "kor recall --push-back", null)]
    [InlineData("C:/KOR-Operations/cli/netops.exe signin-status --hook", "netops.exe signin-status", null)]
    public void ACommandLineHasOneCarrier(string command, string key, string? script)
    {
        var (k, s) = GateCatalog.CarrierOf(command, Dir);
        Assert.Equal(key, k);
        Assert.Equal(script, s);
    }

    [Fact]
    public void AScriptsNamesAreTheLiteralsItLogsUnder()
    {
        const string py = "guard_log.record(\"bash\", rule, m)\nx = 1\nguard_log.record('bash', r)\nrun(guard=\"pre_receive_review\", label=1)\nguard_log.record(guard, r)";
        Assert.Equal(new[] { "bash", "pre_receive_review" }, GateCatalog.ScriptGuardNames(py));
        Assert.Empty(GateCatalog.ScriptGuardNames("print('no log')"));
    }

    [Fact]
    public void AnUnmappedGuardNameIsListedNeverDropped()
    {
        var r = Build(new[] { Row("pre_receive_review"), Row("pre_receive_review", judgement: "right") });
        var g = Of(r, "pre_receive_review");
        Assert.True(g.Unmapped);
        Assert.Equal((2, 1, 0, 1), (g.Refusals, g.Right, g.Wrong, g.Unjudged));
        Assert.Equal("r", g.Sources);
        Assert.Equal(1, r.Totals.Unmapped);
        Assert.Equal(r.Gates[^1], g);   // unmapped rows come last
    }

    [Fact]
    public void AGuardWithNoRefusalIsListedWithZero()
    {
        var r = Build(new[] { Row("bash") });
        var api = Of(r, "api");
        Assert.Equal((0, 0, 0, 0), (api.Refusals, api.Right, api.Wrong, api.Unjudged));
        Assert.False(api.LogsNothing);   // it has logged before (in NamesEver), just not this week
        Assert.Equal(0, Of(r, "brain.Check #964").Refusals);
    }

    [Fact]
    public void EveryCountedRefusalLandsOnOneRowAndTheTotalsAddUp()
    {
        var rows = new[]
        {
            Row("bash", judgement: "right"), Row("bash", judgement: "wrong"), Row("bash"), Row("api", judgement: "wrong"),
            Row(CheckStore.Guard, CheckStore.RuleName(964), "right"), Row(CheckStore.Guard, CheckStore.RuleName(964)),
            Row(CheckStore.Guard, CheckStore.RuleName(5), "wrong"),            // a check that is no longer live
            Row(CheckStore.Guard, "something else"),                            // names no check
            Row("mystery-guard"),                                               // unmapped
            Row("zz-test-guardlog"), Row("bash", repo: "zz-test-review-1"),     // test rows, left out
            Row("bash", at: Since.AddTicks(-1)),                                // before the window
        };
        var r = Build(rows);
        var t = r.Totals;
        Assert.Equal(9, t.Refusals);
        Assert.Equal(r.Gates.Sum(g => g.Refusals), t.Refusals);
        Assert.Equal(t.Refusals, t.Right + t.Wrong + t.Unjudged);
        Assert.Equal((2, 3, 4), (t.Right, t.Wrong, t.Unjudged));
        Assert.Equal(r.Gates.Count, t.Gates);
        Assert.Equal(r.Gates.Count(g => g.LogsNothing), t.LogsNothing);
        Assert.Equal(1, t.LiveRepos);
        Assert.Equal(3, Of(r, "bash").Refusals);
        Assert.Equal((2, 1), (Of(r, "brain.Check #964").Refusals, Of(r, "brain.Check #964").Right));
        var retired = Of(r, "brain.Check #5");
        Assert.Equal(1, retired.Refusals);
        Assert.Contains(retired.Notes, n => n.Contains("no live check #5"));
        var stray = Of(r, GateList.Unattributed);
        Assert.Equal(1, stray.Refusals);
        Assert.Contains(stray.Notes, n => n.Contains("'something else'") && n.Contains("not attributable"));
        Assert.True(Of(r, "mystery-guard").Unmapped);
    }

    [Fact]
    public void TheWindowEdgeIsAnInstantNotAClockReading()
    {
        // Since = 2026-12-07 18:30 UTC = 11:30 at -07:00, the offset RefusedAtUtc actually holds
        var atEdge = new DateTimeOffset(2026, 12, 7, 11, 30, 0, Local);
        var justBefore = atEdge.AddTicks(-1);
        var localEvening = new DateTimeOffset(2026, 12, 7, 18, 0, 0, Local);   // reads 18:00 < 18:30, but it is 01:00 UTC on the 8th
        Assert.True(GuardLog.Counted(Row("bash", at: atEdge), Since));
        Assert.False(GuardLog.Counted(Row("bash", at: justBefore), Since));
        Assert.True(GuardLog.Counted(Row("bash", at: localEvening), Since));
        Assert.False(localEvening.DateTime >= Since.DateTime);   // the clock-reading compare this guards against would drop it
        var r = Build(new[] { Row("bash", at: atEdge), Row("bash", at: justBefore), Row("bash", at: localEvening) });
        Assert.Equal(2, Of(r, "bash").Refusals);
        Assert.Equal(Since, GuardLog.WindowStart(Since.AddDays(7), 7));
        Assert.Equal(GuardLog.WindowStart(Since.AddDays(7), 7), GuardLog.WindowStart(Since.AddDays(7).ToOffset(Local), 7));
    }

    [Fact]
    public void LogsNothingIsMarkedForNoCallAndForNoRowEver()
    {
        var r = Build(Array.Empty<RefusalRow>(), ever: new HashSet<string> { "bash" });
        Assert.Contains(Of(r, "claude_asked_guard.py").Notes, n => n == "logs nothing: no GuardRefusal call");
        Assert.Contains(Of(r, "api").Notes, n => n == "logs nothing: 0 GuardRefusal rows ever as 'api'");
        Assert.False(Of(r, "bash").LogsNothing);
        Assert.False(Of(r, "brain.Check #964").LogsNothing);
    }

    [Fact]
    public void TheRepoFilterCountsOnlyThatReposRefusals()
    {
        var rows = new[] { Row("bash"), Row("bash", repo: "Operations"), Row("bash", repo: null), Row("elsewhere-only", repo: "Operations") };
        var r = Build(rows, repo: Repo);
        Assert.Equal(1, Of(r, "bash").Refusals);
        Assert.DoesNotContain(r.Gates, g => g.Name == "elsewhere-only");
        Assert.DoesNotContain(r.Gates, g => g.Name == "brain.Check #3771");   // Operations-only check: not in Framework
        Assert.Equal(1, r.Totals.Refusals);
    }

    [Fact]
    public void TheWeekViewIsComparedGuardByGuard()
    {
        var rows = new[] { Row("bash"), Row("bash"), Row("api"), Row("zz-test-x") };
        Assert.Equal("oversight.vw_GuardWeek: agrees for 2 of 2 guards",
            GateList.WeekAgreement(new[] { new GuardWeekRow("bash", 2, 0, 0, 2), new GuardWeekRow("api", 1, 0, 0, 1) }, rows, Since));
        Assert.Contains("differs: api view 3 vs 1",
            GateList.WeekAgreement(new[] { new GuardWeekRow("bash", 2, 0, 0, 2), new GuardWeekRow("api", 3, 0, 0, 3) }, rows, Since));
    }

    [Fact]
    public void ACompiledGuardNotOnAHookSaysHowItRuns()
    {
        var compiled = GateCatalog.Compiled(typeof(CheckStore).Assembly, typeof(Program).Assembly);
        var r = Build(Array.Empty<RefusalRow>(), compiled: compiled);
        var launch = Of(r, Launch.LaunchMenu.GuardName);
        Assert.Equal("c", launch.Sources);
        Assert.Contains(launch.Notes, n => n == "not a hook: runs when kor launch is run");
        Assert.DoesNotContain(r.Gates, g => g.Notes.Any(n => n.Contains("no kor verb")));
    }

    // ---- Ian's rule 4 (26 Dec, #164099): more than a third of the JUDGED refusals wrong is flagged for cut ------------------

    [Theory]
    [InlineData(2, 1, 0, null, null)]                                                         // exactly one third: not flagged
    [InlineData(4, 2, 0, null, null)]                                                         // exactly one third again
    [InlineData(1, 1, 0, GateList.FlaggedForCut, "FLAGGED FOR CUT: wrong 1 of 2 judged, 0 unjudged")]
    [InlineData(0, 3, 0, GateList.FlaggedForCut, "FLAGGED FOR CUT: wrong 3 of 3 judged, 0 unjudged")]   // all wrong
    [InlineData(0, 1, 12, GateList.FlaggedForCut, "FLAGGED FOR CUT: wrong 1 of 1 judged, 12 unjudged")] // never divided by all refusals
    [InlineData(0, 0, 5, GateList.UnjudgedOnly, "unjudged: wrong 0 of 0 judged, 5 unjudged")]  // 0 judged: says unjudged
    [InlineData(5, 1, 3, null, "wrong 1 of 6 judged, 3 unjudged")]                             // under the line, still says unjudged
    [InlineData(0, 0, 0, null, null)]
    public void RuleFourFlagsOnJudgedRefusalsOnly(int right, int wrong, int unjudged, string? verdict, string? text)
    {
        Assert.Equal((verdict, text), GateList.VerdictOf(right, wrong, unjudged, wired: true));
    }

    [Fact]
    public void RuleFourFlagsAWiredGateAndSaysAlreadyUnwiredForOneThatIsGone()
    {
        var rows = new[]
        {
            // bash (wired: settings hook + kor enforce): 1 right, 1 wrong, 12 unjudged -> flagged
            Row("bash", judgement: "right"), Row("bash", judgement: "wrong"),
            // api (wired): 2 right 1 wrong -> exactly a third, not flagged
            Row("api", judgement: "right"), Row("api", judgement: "right"), Row("api", judgement: "wrong"),
            // a guard nothing carries any more (a cut gate's old rows): all wrong -> already unwired, never flagged
            Row("old-cut-guard", judgement: "wrong"), Row("old-cut-guard", judgement: "wrong"),
            // a retired check: wrong -> already unwired
            Row(CheckStore.Guard, CheckStore.RuleName(5), "wrong"),
            // a live check with only unjudged rows
            Row(CheckStore.Guard, CheckStore.RuleName(964)),
        }.Concat(Enumerable.Range(0, 12).Select(_ => Row("bash"))).ToArray();
        var r = Build(rows);
        Assert.Equal((GateList.FlaggedForCut, "FLAGGED FOR CUT: wrong 1 of 2 judged, 12 unjudged"), (Of(r, "bash").Verdict, Of(r, "bash").VerdictText));
        Assert.Null(Of(r, "api").Verdict);
        Assert.Equal(GateList.AlreadyUnwired, Of(r, "old-cut-guard").Verdict);
        Assert.Equal("already unwired: wrong 2 of 2 judged, 0 unjudged", Of(r, "old-cut-guard").VerdictText);
        Assert.Equal(GateList.AlreadyUnwired, Of(r, "brain.Check #5").Verdict);
        Assert.Equal(GateList.UnjudgedOnly, Of(r, "brain.Check #964").Verdict);
        Assert.Equal(1, r.Totals.FlaggedForCut);
        var text = GateList.Text(r);
        Assert.Contains(text, l => l.StartsWith("bash ", StringComparison.Ordinal) && l.Contains("| FLAGGED FOR CUT: wrong 1 of 2 judged, 12 unjudged"));
        Assert.Contains(text, l => l.StartsWith("old-cut-guard ", StringComparison.Ordinal) && l.Contains("already unwired") && !l.Contains("FLAGGED"));
        Assert.Contains(text, l => l.StartsWith("brain.Check #964 ", StringComparison.Ordinal) && l.Contains("| unjudged: wrong 0 of 0 judged, 1 unjudged"));
        Assert.Contains("FLAGGED FOR CUT: 1 of", text[^1]);
        Assert.Contains("bash (1 of 2)", text[^1]);
        Assert.Contains("flagged, not cut", text[^1]);
    }

    // ---- against this repo's source -------------------------------------------------------------------------------------

    private static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Path.Exists(Path.Combine(d.FullName, ".git"))) d = d.Parent;
        Assert.NotNull(d);
        return d!.FullName;
    }

    [Fact]
    public void EveryCompiledGuardNameIsCarriedByAVerbAndLivesInTheFileNamed()
    {
        var compiled = GateCatalog.Compiled(typeof(CheckStore).Assembly, typeof(Program).Assembly);
        var carried = GateCatalog.KorVerbGates.Values.SelectMany(v => v).Where(g => g.Logs).Select(g => g.Name).ToHashSet();
        Assert.True(compiled.Count >= 18, $"{compiled.Count} compiled guard names");
        foreach (var c in compiled)
        {
            Assert.True(carried.Contains(c.Name), $"{c.Name} ({c.Type}) is compiled into kor but no verb in GateCatalog.KorVerbGates carries it");
            var dir = Path.Combine(RepoRoot(), Path.GetDirectoryName(c.File)!);
            var stem = Path.GetFileNameWithoutExtension(c.File).Replace(".*", "");
            var files = Directory.GetFiles(dir, stem + "*.cs");
            Assert.True(files.Any(f => File.ReadAllText(f).Contains('"' + c.Name + '"') || File.ReadAllText(f).Contains("= " + c.Name)),
                        $"{c.Name}: not found in {c.File}");
        }
        // and every logging name the verb table carries is a compiled constant
        Assert.Empty(carried.Except(compiled.Select(c => c.Name)));
    }

    [Fact]
    public void NoGuardRefusalIsLoggedUnderALiteralName()
    {
        var root = RepoRoot();
        var call = new Regex(@"(?:LogGuardRefusal|LogStartRefusal)\((?:[^()""]|\([^()]*\))*?,\s*""");
        var found = new[] { "Kor.Operations.Framework", "Kor.Operations.Framework.Cli" }
            .SelectMany(p => Directory.GetFiles(Path.Combine(root, p), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .SelectMany(f => File.ReadAllLines(f).Select((l, i) => (f, i, l)))
            .Where(x => !x.l.TrimStart().StartsWith("///") && call.IsMatch(x.l) && LiteralGuardArg(x.l))
            .Select(x => $"{Path.GetFileName(x.f)}:{x.i + 1}").ToList();
        Assert.Empty(found);
    }

    // the guard is LogGuardRefusal's 2nd argument (board, guard, ...) and LogStartRefusal's 5th (board, log, o, guard, ...)
    private static bool LiteralGuardArg(string line)
    {
        var m = Regex.Match(line, @"(LogGuardRefusal|LogStartRefusal)\((.*)$");
        var args = m.Groups[2].Value.Split(',').Select(a => a.Trim()).ToList();
        var i = m.Groups[1].Value == "LogGuardRefusal" ? 1 : 3;
        return args.Count > i && args[i].StartsWith('"');
    }

    [Fact]
    public void EveryEnrolledRepoHasItsOwnLetter()
    {
        var letters = GateCatalog.RepoNames.Select(r => GateCatalog.RepoLetters[r]).ToList();
        Assert.Equal(letters.Count, letters.Distinct().Count());
        Assert.Equal(GateCatalog.RepoNames.Count, GateCatalog.RepoLetters.Count);
    }

    // ---- the verb's own refusals (no database reached) -------------------------------------------------------------------

    [Theory]
    [InlineData("--days", "0", "--days takes a whole number above 0")]
    [InlineData("--repo", "Nowhere", "--repo is one of Framework")]
    public void BadArgumentsAreRefusedBeforeAnyRead(string flag, string value, string says)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        Assert.Equal(1, Program.Run(new[] { "gates", flag, value }, output, error));
        Assert.Contains(says, error.ToString());
        Assert.Equal("", output.ToString());
    }
}
