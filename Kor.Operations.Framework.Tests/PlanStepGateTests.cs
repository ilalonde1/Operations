using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Plan;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Board row 9657, IAN'S PLAN item 6 (4 Dec reopened part): in a Framework-started session, a non-read-only helper brief or a
/// work-starting order that names no step of IAN'S PLAN is refused by <c>kor plan-review --hook</c> (<see cref="PlanStepGate"/>; moved from kor enforce 14 Dec).
/// Fixtures: Framework docs/HANDOVER.md lines 1-113 (the IAN'S PLAN section) and the lanes/2026-12-13 and 2026-12-14 briefs,
/// both at Framework e4cc792 (plus STEP6-KOR-GATES.md, untracked on 14 Dec); the drift GO is the real hook JSON of
/// framework-71's 4 Dec 17:55:31Z SendMessage to VirtualDrafter (transcript 8ec703e7), emitted by <c>kor enforce --emit-hook</c>.
/// RED BEFORE: kor at 5e265bb3 answers that same hook JSON "allow: tool SendMessage is not enforced".
/// Covers: the drift GO refused; every lane brief passes but ROW-9728 (its Serves: names Ian's 12 Dec "Go" #151626, no step,
/// item or row of the plan - reported, not loosened); a KOR.Drafter-started brief with no Serves: passes; an identical retry
/// is refused again; read-only briefs, messages to main, a worker's peer message and a status are not judged; how the plan is read.
/// Does NOT cover: whether the work really serves the step it names (a Serves: naming any real step passes); the live
/// CLAUDE_PROJECT_DIR (every case passes --project-dir); the GuardRefusal row (every case runs --no-log).
/// </summary>
[Collection(LiveDb.Name)]
public class PlanStepGateTests
{
    private static readonly string FixtureDir = Path.Combine(AppContext.BaseDirectory, "Fixtures", "plan-step");
    private static string Handover => File.ReadAllText(Path.Combine(FixtureDir, "handover-14dec.md"));

    /// <summary>A folder named like the module, outside any repo (Git.ModuleOf falls back to the leaf), holding the plan.</summary>
    private static string Folder(string module, bool withPlan = true)
    {
        var dir = Path.Combine(Path.GetTempPath(), "kor-planstep-" + Guid.NewGuid().ToString("N"), module);
        Directory.CreateDirectory(Path.Combine(dir, "docs"));
        if (withPlan) File.WriteAllText(Path.Combine(dir, "docs", "HANDOVER.md"), Handover);
        return dir;
    }

    private static string Json(string tool, object input, string cwd, string session = "test-planstep") =>
        JsonSerializer.Serialize(new { hook_event_name = "PreToolUse", session_id = session, cwd, tool_name = tool, tool_input = input });

    private static (string Out, string? Log) Hook(string json, string projectDir, params string[] extra)
    {
        var log = Path.Combine(Path.GetTempPath(), "kor-test-planstep-" + Guid.NewGuid().ToString("N") + ".log");
        var o = new StringWriter();
        var args = new[] { "plan-review", "--hook", "--no-log", "--only", "plan-step", "--project-dir", projectDir }.Concat(extra).ToArray();
        Assert.Equal(0, Program.Run(args, () => json, o, new StringWriter(), log));
        return (o.ToString(), File.Exists(log) ? File.ReadAllText(log) : null);
    }

    private static string Deny(string output)
    {
        Assert.False(string.IsNullOrWhiteSpace(output), "the hook allowed it");
        using var d = JsonDocument.Parse(output);
        var h = d.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal("deny", h.GetProperty("permissionDecision").GetString());
        return h.GetProperty("permissionDecisionReason").GetString()!;
    }

    private static void Allows((string Out, string? Log) r)
    {
        Assert.True(string.IsNullOrWhiteSpace(r.Out), "refused: " + r.Out);
        Assert.Null(r.Log);   // it fails open: a crash would read as "allowed"
    }

    private static string Brief(string serves) =>
        $"# A brief\n\n{serves}\nCost: 1) 20 min; 2) one worker.\nScope: 1 item, counted. Progress: one line.\n\n1. Do the thing.";

    [Fact]
    public void TheDriftNightGoThatNamedNoStepIsRefused()
    {
        var fw = Folder("Framework");
        using var real = JsonDocument.Parse(File.ReadAllText(Path.Combine(FixtureDir, "drift-go-4dec.json")));
        var input = real.RootElement.GetProperty("tool_input");
        Assert.StartsWith("Framework: GO for the v3 fix round", input.GetProperty("message").GetString());
        var reason = Deny(Hook(Json("SendMessage", input, fw), fw).Out);
        Assert.Contains("coordinator's order to another session (VirtualDrafter)", reason);
        Assert.Contains("It has no Serves: line", reason);
        Assert.Contains("Serves: IAN'S PLAN item 6 (row 9657)", reason);      // what a Serves: line looks like
        Assert.Contains("Open now: step 6.", reason);                         // the plan's open steps
        Assert.Contains("Item 5 (issues 6+4)", reason);
    }

    [Fact]
    public void AnIdenticalRetryIsRefusedAgain()
    {
        var fw = Folder("Framework");
        var json = Json("Agent", new { description = "a worker", prompt = Brief("Serves: lesson #151502 and record #150953."), subagent_type = "general-purpose" }, fw);   // neither is an Ian decision record (note (i))
        var first = Deny(Hook(json, fw).Out);
        var second = Deny(Hook(json, fw).Out);
        Assert.Equal(first, second);
        Assert.Contains("Its Serves: line names no step, item or row", first);
    }

    public static IEnumerable<object[]> LaneBriefs() =>
        Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", "plan-step", "briefs"), "*.md").Select(f => new object[] { Path.GetFileName(f) });

    /// <summary>Every 13-14 Dec lane brief names a step, item or row of the plan, or (ROW-9728, since note (i) 14 Dec) one of
    /// Ian's decision records (#151626), read live from brain.Memory by the hook - so the class runs in the LiveDb collection.</summary>
    [Theory]
    [MemberData(nameof(LaneBriefs))]
    public void EveryLaneBriefOfThe13thAnd14thPasses(string file)
    {
        var fw = Folder("Framework");
        var prompt = File.ReadAllText(Path.Combine(FixtureDir, "briefs", file));
        var r = Hook(Json("Agent", new { description = file, prompt, subagent_type = "general-purpose" }, fw), fw);
        // since note (i), 14 Dec: ROW-9728's Serves: cites Ian's decision record #151626 (brain.Memory 'decision' ian-go-board-evidence-
        // repair-12-dec), read live by the hook - so every lane brief passes
        Allows(r);
    }

    /// <summary>Note (i), 14 Dec: a Serves: line citing one of Ian's decision records passes; any other record does not. The
    /// lookup is a stand-in here (#151626 and #151649 are Ian's decisions; #150953 is a lesson); the hook's own lookup reads
    /// brain.Memory live (Kind 'decision', Name 'ian-...') - EveryLaneBriefOfThe13thAnd14thPasses covers it end to end.</summary>
    [Theory]
    [InlineData("Serves: Ian 12 Dec 20:5x \"Go\" (#151626), part 3.", true)]
    [InlineData("Serves: Ian's yes to the C:\\ cleanup, #151649.", true)]
    [InlineData("Serves: lesson #150953.", false)]
    [InlineData("Serves: Ian's go #151653 and record #150953.", true)]          // #151653 is ian-overnight-framework-5-steps-13-dec
    [InlineData("Why: Ian's yes #151649 (not on a Serves: line).", false)]
    public void AServesLineCitingAnIanDecisionRecordPasses(string serves, bool passes)
    {
        var plan = PlanStepGate.ReadPlan(Handover)!;
        var ian = new HashSet<int> { 151626, 151649, 151653 };
        var r = PlanStepGate.Decide(new PlanStepGate.Judged("helper brief", Brief(serves)), plan, ids => ids.Where(ian.Contains).ToHashSet());
        Assert.Equal(passes, r is null);
    }

    [Fact]
    public void AllElevenLaneBriefsPassWithIanDecisionRecordsRead()
    {
        var plan = PlanStepGate.ReadPlan(Handover)!;
        var files = Directory.GetFiles(Path.Combine(FixtureDir, "briefs"), "*.md");
        var passed = files.Count(f => PlanStepGate.Decide(new PlanStepGate.Judged("helper brief", File.ReadAllText(f)), plan, ids => ids.Where(new HashSet<int> { 151626 }.Contains).ToHashSet()) is null);
        Assert.Equal((11, 11), (passed, files.Length));
    }

    [Fact]
    public void TheLaneBriefsAreElevenAndTenPass()
    {
        var plan = PlanStepGate.ReadPlan(Handover)!;
        var files = Directory.GetFiles(Path.Combine(FixtureDir, "briefs"), "*.md");
        var passed = files.Count(f => PlanStepGate.Decide(new PlanStepGate.Judged("helper brief", File.ReadAllText(f)), plan) is null);
        Assert.Equal((10, 11), (passed, files.Length));
    }

    [Fact]
    public void AKorDrafterStartedBriefWithNoServesLinePasses()
    {
        var drafter = Folder("KOR.Drafter", withPlan: false);
        Allows(Hook(Json("Agent", new { description = "a worker", prompt = Brief("Why: the 31097 look."), subagent_type = "general-purpose" }, drafter), drafter));
        // the same brief in a Framework session is refused
        var fw = Folder("Framework");
        Deny(Hook(Json("Agent", new { description = "a worker", prompt = Brief("Why: the 31097 look."), subagent_type = "general-purpose" }, fw), fw).Out);
    }

    [Fact]
    public void ACwdInFrameworkIsAFrameworkSessionEvenWhenTheProjectDirIsNot()
    {
        var drafter = Folder("KOR.Drafter", withPlan: false);
        var fw = Folder("Framework");
        Deny(Hook(Json("Agent", new { prompt = Brief("Why: nothing."), subagent_type = "general-purpose" }, fw), drafter).Out);
    }

    [Theory]
    [InlineData("Explore")]
    [InlineData("claude-code-guide")]
    [InlineData("statusline-setup")]
    public void AReadOnlyBriefIsNotJudged(string type)
    {
        var fw = Folder("Framework");
        Allows(Hook(Json("Agent", new { prompt = "Find every caller of X.", subagent_type = type }, fw), fw));
    }

    [Theory]
    [InlineData("Serves: IAN'S PLAN item 6 (4 Dec reopened part).")]
    [InlineData("Serves: IAN'S PLAN 4 Dec block, \"Step 3's review gates\".")]
    [InlineData("Serves: the board row 9657 (the framework fix).")]
    [InlineData("Serves: rows 9999, 1933.")]
    [InlineData("- **Serves:** IAN'S PLAN step 6.")]
    [InlineData("Framework: GO for piece 3. Serves: IAN'S PLAN item 5.")]
    public void AServesLineNamingAStepItemOrCitedRowPasses(string serves)
    {
        var plan = PlanStepGate.ReadPlan(Handover)!;
        Assert.Null(PlanStepGate.Decide(new PlanStepGate.Judged("helper brief", Brief(serves)), plan));
    }

    [Theory]
    [InlineData("Serves: IAN'S PLAN step 7.", "step 7")]
    [InlineData("Serves: IAN'S PLAN item 12.", "item 12")]
    [InlineData("Serves: row 9728 (Ian's Go #151626).", "row 9728")]
    [InlineData("Serves: lesson #150953.", "no step, item or row")]
    [InlineData("Serves: step 3b of the overnight go.", "no step, item or row")]
    [InlineData("This serves IAN'S PLAN item 6 but says so in prose.", "no Serves: line")]
    public void AnythingElseIsRefused(string serves, string says)
    {
        var plan = PlanStepGate.ReadPlan(Handover)!;
        var r = PlanStepGate.Decide(new PlanStepGate.Judged("helper brief", Brief(serves)), plan);
        Assert.NotNull(r);
        Assert.Contains(says, r!.Found);
    }

    [Fact]
    public void ThePlanIsReadAsStepsItemsAndCitedRows()
    {
        var plan = PlanStepGate.ReadPlan(Handover)!;
        Assert.Equal(new[] { 1, 5, 2, 3, 4, 6 }, plan.Steps);
        Assert.Equal(Enumerable.Range(1, 11), plan.Items);
        Assert.Contains(9657, plan.Rows);
        Assert.Contains(9648, plan.Rows);
        Assert.Contains(1933, plan.Rows);                 // "Rows 2240, 1933"
        Assert.DoesNotContain(9728, plan.Rows);
        Assert.Equal(7, plan.Open.Count);                // step 6 (ON HOLD) + the 4 DEC block's six parts
        Assert.Null(PlanStepGate.ReadPlan("# no plan here\n## STATE NOW\n1. a"));
    }

    [Fact]
    public void AnUnreadablePlanLetsItThroughAndIsLogged()
    {
        var fw = Folder("Framework", withPlan: false);
        File.WriteAllText(Path.Combine(fw, "docs", "HANDOVER.md"), "# The Framework - HANDOVER\n## STATE NOW\nnothing\n");
        var r = Hook(Json("Agent", new { prompt = Brief("Why: nothing."), subagent_type = "general-purpose" }, fw), fw);
        Assert.True(string.IsNullOrWhiteSpace(r.Out));
        Assert.Contains("has no numbered steps", r.Log);
    }

    [Fact]
    public void WhichMessagesAreJudged()
    {
        var fw = Folder("Framework");
        const string go = "Framework: GO for the v3 build as written. Cost: one worker, ~2 h.";
        // to main (a helper's report), a status that orders nothing, and STOP are never judged
        Allows(Hook(Json("SendMessage", new { to = "main", message = go }, fw), fw));
        Allows(Hook(Json("SendMessage", new { to = "VirtualDrafter", message = "Framework: H5 PASS (checked 17:42)." }, fw), fw));
        Allows(Hook(Json("SendMessage", new { to = "VirtualDrafter", message = "STOP. Run nothing further." }, fw), fw));
        // an order to a running helper (a subagent id) and a coordinator's order to a peer are
        Deny(Hook(Json("SendMessage", new { to = "a0123456789abcdef", message = go }, fw), fw).Out);
        Deny(Hook(Json("SendMessage", new { to = "VirtualDrafter", message = go }, fw), fw).Out);
        Allows(Hook(Json("SendMessage", new { to = "VirtualDrafter", message = go + "\nServes: IAN'S PLAN item 6." }, fw), fw));
        // a worker's message to a peer is not an order (order_target)
        var cache = Path.Combine(Path.GetTempPath(), "kor-planstep-cache-" + Guid.NewGuid().ToString("N"));
        CheckCache.SaveRole(cache, "test-planstep-worker", new CheckCache.RoleSnapshot(DateTimeOffset.UtcNow, null, new SessionRoles.Role("worker", "test"), null));
        Allows(Hook(Json("SendMessage", new { to = "VirtualDrafter", message = go }, fw, "test-planstep-worker"), fw, "--cache-dir", cache));
    }

    /// <summary>The 7-day replay's two wrong refusals (14 Dec): status notices to a peer lead from session 3d0a3a55 (9 Dec 01:57Z
    /// and 10 Dec 01:03Z), cut to the lines that tripped StartsWork. A commit named by its sha and a quoted Cost: example are mentions.</summary>
    [Theory]
    [InlineData("Framework to kor-drafter-45: row 9673 DONE and closed (board evidence, checked by me).\n- KOR.Drafter: commit 8ef2bd2f on standard-details-rendered-image-store, only .claude/settings.json (stat: 1 file), review 4970 approve, NOT pushed - push it with yours, as you asked.")]
    [InlineData("Framework to kor-drafter-94: row 9679 is LIVE in your sessions now. Wired in KOR.Drafter commit 4e7bea2c.\nWhat a helper brief needs now:\n- A numbered Cost: line at the start of a line (e.g. \"Cost: 1) 30 min; 2) one helper; 3) 0 Revit\").")]
    public void AStatusThatMentionsACommitOrACostLineIsNotAnOrder(string message)
    {
        var fw = Folder("Framework");
        Assert.NotNull(OrderText.StartsWork(message));                                  // the Python grammar reads both as orders
        Allows(Hook(Json("SendMessage", new { to = "kor-drafter-94", message }, fw), fw));
    }

    [Theory]
    [InlineData("Framework: build v3 as written.\nCost: 1 worker, 2 h.")]                  // Cost: at a line start
    [InlineData("Framework: the plan stands. Cost: 1 worker, 2 h.")]                      // after a sentence end
    [InlineData("Framework: piece 3 as written (Cost: ~30 min, one KOR-302N lock).")]     // after an open bracket
    [InlineData("Framework: commit the settings file, then report.")]                     // commit the verb
    public void AnOrderStillCountsAfterTheMentionsAreSetAside(string message)
    {
        var fw = Folder("Framework");
        Deny(Hook(Json("SendMessage", new { to = "kor-drafter-94", message }, fw), fw).Out);
    }

    /// <summary>The port of plan_review_guard.py starts_work() reads its docstring's cases the same way.</summary>
    [Theory]
    [InlineData("Run 3 passed", "Run")]                                        // an extra review, not a missed one (docstring)
    [InlineData("Framework: do NOT run a --sample tonight.", null)]
    [InlineData("Budget: 0 Revit runs, read only.", null)]
    [InlineData("the 15:47 GO stands; nothing new.", null)]
    [InlineData("you can push now", null)]                                     // not at a clause head (DOES NOT COVER)
    [InlineData("Then build it and push.", "build")]
    [InlineData("Cost: 20 min, one worker.", "Cost: 20 min, one worker.")]
    [InlineData("Please add a board row for it.", "add a board row")]
    [InlineData("Framework: GO as written.", "GO")]
    public void StartsWorkReadsAsThePythonDoes(string text, string? expected) => Assert.Equal(expected, OrderText.StartsWork(text));
}
