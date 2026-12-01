using System.Text.Json;
using Kor.Operations.Framework.Whole;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Round 7 class: reprinting the same hole from an earlier call must not create another obligation.
/// Compares keys, flag identity/count, accounting/discharge state, window renewal and W1/W3 verdicts;
/// pairs those with fresh failing counts, distinct/clipped holes, record cuts and review quotation boundaries.
/// Does not execute fixture commands, verify review honesty, exercise hook/DB wiring, or compare other sessions.
/// Same-class miss: a second reviewer rewords the same exclusion, or clipping changes the key's edges.
/// </summary>
public class WholeGateRound7Tests
{
    private static WholeGate.Door Reply(string text = "Continuing.") => new(WholeGate.DoorKind.Reply, text, true, false, false);
    private static WholeGate.Door Close => WholeGate.DoorOf("PowerShell",
        "UPDATE oversight.Commitment SET State=N'done' WHERE Id=2415", null, _ => null);
    private static void Run(WholeLedger ledger, int line, string output, string command = "python check.py") =>
        ledger.Add(new WholeEv(line, WholeKind.Call, "Bash", command, output, null, false));
    private const string Hole = "Not checked: turbine bearings.";
    private const string Reviewer = "I did not read turbine.txt, so whether bearings exist is not checked.";
    private const string PlanReview = "python -I \"C:/tools/plan_review_guard.py\" review plan.md";
    private static string GuardSettlement(string why) =>
        $"SETTLED BY THE GUARD: the answer says '{why}' about its own search, so absence of existing work is unproven.\n" +
        "VERDICT: CHANGE - finish the search for existing commands/tools/gates of this kind, then review again";

    private static WholeLedger Actual()
    {
        // b29f5df2: exact L929/L933 and L1368/L1375 commands/results, parsed with original call lines.
        // No other transcript content or external fixture files are required.
        var lines = Enumerable.Repeat("", 1375).ToArray();
        AddCall(lines, 929, 933, FirstCommand, FirstOutput);
        AddCall(lines, 1368, 1375, SecondCommand, SecondOutput);
        var events = WholeTranscript.Parse(lines, 1);
        Assert.True(events.Single(e => e.Line == 1368).ReadsOwnResult);
        var ledger = new WholeLedger(WholeEnforcement.All);
        foreach (var e in events) ledger.Add(e);
        return ledger;
    }

    private static void AddCall(string[] lines, int call, int result, string command, string output)
    {
        var id = "t" + call;
        lines[call - 1] = JsonSerializer.Serialize(new { type = "assistant", message = new { content = new[]
            { new { type = "tool_use", id, name = "Bash", input = new { command } } } } });
        lines[result - 1] = JsonSerializer.Serialize(new { type = "user", message = new { content = new[]
            { new { type = "tool_result", tool_use_id = id, content = output } } } });
    }

    [Fact]
    public void ActualReviewLogRereadKeepsOneHoleThatCanBeAccounted()
    {
        var ledger = Actual();
        var hole = Assert.Single(ledger.Flags);
        Assert.True(hole.R.Hole);
        Assert.Equal(929, hole.Line);
        Assert.Equal("PDF renders as one page with the new text. No blocking faults. Not checked: V34.zip on the share, test runs, git history claims, and e", hole.R.Key);
        Assert.Contains("W1", ledger.Decide(Reply()).Rules);
        Assert.False(ledger.Decide(Reply("NOT CHECKED: " + hole.R.Key)).Refuse);
        Assert.True(hole.Accounted);
        Assert.False(hole.Discharged);
        Assert.Contains("W3", ledger.Decide(Close).Rules);
    }

    [Theory]
    [InlineData("NOT CHECKED: turbine bearings")]
    [InlineData("NOT OPENED: turbine bearings")]
    public void ThirdPrintPreservesAccounting(string disclosure)
    {
        var ledger = new WholeLedger(WholeEnforcement.All);
        Run(ledger, 1, Hole);
        var first = Assert.Single(ledger.Flags);
        Run(ledger, 2, Hole);
        Assert.False(ledger.Decide(Reply(disclosure)).Refuse);
        Run(ledger, 3, Hole);
        Assert.False(ledger.Decide(Reply()).Refuse);
        Assert.Same(first, Assert.Single(ledger.Flags));
        Assert.True(first.Accounted);
        Assert.False(first.Discharged); // Disclosure still cannot lift a close.
        Assert.Contains("W3", ledger.Decide(Close).Rules);
    }

    [Fact]
    public void WhitespaceAndCaseMatchButDuplicatesWithinTheFirstCallStayUnchanged()
    {
        var sameCall = new WholeLedger(WholeEnforcement.All);
        Run(sameCall, 1, Hole + "\n" + Hole);
        Assert.Equal(2, sameCall.Flags.Count); // Earlier CALL, not another line in the same result.
        var ledger = new WholeLedger(WholeEnforcement.All);
        Run(ledger, 1, Hole);
        Run(ledger, 2, "  NOT CHECKED:  TURBINE   BEARINGS.  ");
        Assert.Single(ledger.Flags);
        Run(ledger, 3, Hole + "\n" + Hole);
        Assert.Single(ledger.Flags);
    }

    [Fact]
    public void ReprintedOpenHoleRenewsItsWindowInANewTurnAndOpenedHoleStaysOpen()
    {
        var ledger = new WholeLedger(WholeEnforcement.All);
        Run(ledger, 1, Hole);
        var first = Assert.Single(ledger.Flags);
        for (var i = 2; i <= WholeGate.Window + 2; i++) Run(ledger, i, "unrelated", "cat unrelated.txt");
        ledger.Add(new WholeEv(300, WholeKind.Prompt, "human", "Continue", null, null, false));
        Assert.False(ledger.Decide(Reply()).Refuse);
        Assert.False(ledger.Decide(Close).Refuse);
        Run(ledger, 301, Hole);
        Assert.Same(first, Assert.Single(ledger.Flags));
        Assert.Contains("W1", ledger.Decide(Reply()).Rules);
        Assert.Contains("W3", ledger.Decide(Close).Rules);
        Assert.True(first.CallNo > WholeGate.Window);
        Run(ledger, 302, "bearing inspection", "cat turbine.txt");
        Assert.False(ledger.Decide(Reply("OPENED turbine bearings")).Refuse);
        Assert.True(first.Discharged);
        Run(ledger, 303, Hole);
        Assert.Same(first, Assert.Single(ledger.Flags));
        Assert.True(first.Discharged);
        Assert.False(ledger.Decide(Close).Refuse);
    }

    [Fact]
    public void DifferentSentenceOnRereadStillCreatesANewHole()
    {
        var ledger = new WholeLedger(WholeEnforcement.All);
        Run(ledger, 1, Hole);
        Assert.False(ledger.Decide(Reply("NOT CHECKED: turbine bearings")).Refuse);
        Run(ledger, 2, Hole + "\nNot checked: gearbox seals.");
        Assert.Equal(2, ledger.Flags.Count);
        var refusal = ledger.Decide(Reply());
        Assert.Equal("Not checked: gearbox seals.", Assert.Single(refusal.Named).R.Key);
        Assert.Contains("W1", refusal.Rules);
    }

    [Fact]
    public void RepeatedFailingCountRemainsAFreshUnaccountedResult()
    {
        var ledger = new WholeLedger(WholeEnforcement.All);
        Run(ledger, 1, "3 failed");
        Assert.False(ledger.Decide(Reply("NOT OPENED: 3 failed")).Refuse);
        Run(ledger, 2, "3 failed");
        Assert.Equal(2, ledger.Flags.Count);
        Assert.All(ledger.Flags, f => Assert.False(f.R.Hole));
        Assert.True(ledger.Flags[0].Accounted);
        Assert.False(ledger.Flags[1].Accounted);
        Assert.Contains("W1", ledger.Decide(Reply()).Rules);
        Assert.Contains("W3", ledger.Decide(Close).Rules);
    }

    [Fact]
    public void RepeatedNamedRecordCutsKeepRound62IdentityAndWholeReadDischarges()
    {
        const string reader = "python -I \"C:/tools/kor_brain.py\" show --lane Operations --name alpha";
        var ledger = new WholeLedger(WholeEnforcement.All);
        Run(ledger, 1, "first\nsecond\nthird", reader + " | head -3");
        Run(ledger, 2, "first\nsecond\nthird", reader + " | head -3");
        Assert.True(Assert.Single(ledger.Flags).R.Hole);
        Assert.Contains("W3", ledger.Decide(Close).Rules);
        Run(ledger, 3, "first\nsecond\nthird\nfourth", reader);
        Assert.True(Assert.Single(ledger.Flags).Discharged);
        Assert.False(ledger.Decide(Close).Refuse);
    }

    [Fact]
    public void PrintedKeyMatchesAnEqualBriefKeyButNotAClippedPrefix()
    {
        const string briefHole = "OUT OF SCOPE: turbine bearings.";
        var ledger = new WholeLedger(WholeEnforcement.All);
        ledger.Add(new WholeEv(1, WholeKind.Call, "Write", briefHole, "written", "plan.md", false));
        Run(ledger, 2, briefHole);
        Assert.True(Assert.Single(ledger.Flags).Brief);

        var longHole = "OUT OF SCOPE: " + string.Join(" ", Enumerable.Repeat("turbine", 30));
        var clipped = new WholeLedger(WholeEnforcement.All);
        clipped.Add(new WholeEv(1, WholeKind.Call, "Write", longHole, "written", "plan.md", false));
        Run(clipped, 2, longHole);
        Assert.Equal(2, clipped.Flags.Count);
        var briefKey = clipped.Flags[0].R.Key;
        var printedKey = clipped.Flags[1].R.Key;
        Assert.NotEqual(briefKey, printedKey);
        Assert.StartsWith(printedKey, briefKey);
        Run(clipped, 3, longHole);
        Assert.Equal(2, clipped.Flags.Count); // Only the equal printed key is reused.
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"")]
    [InlineData("'")]
    public void PlanGuardKeepsReviewerHoleAcrossChangedFilesAndSuppressesOnlyItsSettleLine(string quote)
    {
        var command = "python -I " + quote + "C:/tools/plan_review_guard.py" + quote + " review plan.md";
        var attributed = new WholeLedger(WholeEnforcement.All);
        Run(attributed, 1, "The brief says 6 of 14 PASS but my check shows 3 failed.", command);
        Assert.Equal(3, Assert.Single(attributed.Flags).R.Flagged);
        Run(attributed, 2, GuardSettlement("the source was not checked") + "\nOur check reports 2 failed. Not checked: gearbox seals.", command);
        Assert.Equal(3, attributed.Flags.Count);
        Assert.Contains(attributed.Flags, f => !f.R.Hole && f.R.Flagged == 2);
        Assert.Contains(attributed.Flags, f => f.R.Hole && f.R.Key.Contains("gearbox", StringComparison.Ordinal));

        var ledger = new WholeLedger(WholeEnforcement.All);
        Run(ledger, 1, Reviewer + "\n" + GuardSettlement("not checked"), command);
        Assert.Equal(Reviewer, Assert.Single(ledger.Flags).R.Key);
        Run(ledger, 2, Reviewer + "\n" + GuardSettlement("the source was not checked"), command.Replace("plan.md", "changed-plan.md", StringComparison.Ordinal));
        Assert.Equal(Reviewer, Assert.Single(ledger.Flags).R.Key);
        Assert.Contains("W1", ledger.Decide(Reply()).Rules);
        Assert.False(ledger.Decide(Reply("NOT CHECKED: turbine bearings")).Refuse);

    }

    [Theory]
    [InlineData("not checked")]
    [InlineData("Not checked")]
    [InlineData("timed out")]
    [InlineData("couldn't check")]
    public void RealGuardSettlementLeavesOnlyTheReviewerHoleAccountedOnce(string why)
    {
        var ledger = new WholeLedger(WholeEnforcement.All);
        Run(ledger, 1, Reviewer + "\n" + GuardSettlement(why), PlanReview);
        var hole = Assert.Single(ledger.Flags);
        Assert.True(hole.R.Hole);
        Assert.Equal(Reviewer, hole.R.Key);
        Assert.Contains("W1", ledger.Decide(Reply()).Rules);
        Assert.False(ledger.Decide(Reply("NOT CHECKED: turbine bearings")).Refuse);
        Assert.True(hole.Accounted);
        Run(ledger, 2, Reviewer + "\n" + GuardSettlement(why), PlanReview);
        Assert.Same(hole, Assert.Single(ledger.Flags));
        Assert.False(ledger.Decide(Reply()).Refuse);
        Assert.Contains("W3", ledger.Decide(Close).Rules);
    }

    [Fact]
    public void RealGuardSettlementWithoutAReviewerHoleHasNoHole()
    {
        var ledger = new WholeLedger(WholeEnforcement.All);
        Run(ledger, 1, "The search completed.\n" + GuardSettlement("not checked"), PlanReview);
        Assert.Empty(ledger.Flags);
        Assert.False(ledger.Decide(Reply()).Refuse);
        Assert.False(ledger.Decide(Close).Refuse);
    }

    [Fact]
    public void UnprovenOutsideTheGuardSettleLineStillCountsInAReview()
    {
        const string unproven = "absence of existing work is unproven.";
        var ledger = new WholeLedger(WholeEnforcement.All);
        Run(ledger, 1, unproven, PlanReview);
        var hole = Assert.Single(ledger.Flags);
        Assert.True(hole.R.Hole);
        Assert.Equal(unproven, hole.R.Key);
        Assert.Contains("W1", ledger.Decide(Reply()).Rules);
    }

    [Fact]
    public void RealGuardSettlementOutsideAReviewKeepsItsUnprovenHole()
    {
        var ledger = new WholeLedger(WholeEnforcement.All);
        Run(ledger, 1, GuardSettlement("not checked"));
        var hole = Assert.Single(ledger.Flags);
        Assert.True(hole.R.Hole);
        Assert.Equal("unproven", hole.R.Label);
        Assert.EndsWith("absence of existing work is unproven.", hole.R.Key);
        Assert.Contains("W1", ledger.Decide(Reply()).Rules);
    }

    private const string SecondCommand = "cat \"C:/Users/ilalonde/AppData/Local/Temp/claude/5c0058bb26fe32db/b29f5df2-ed21-42c4-ad03-502eef4071fc/scratchpad/review.log\"";
    private const string FirstOutput = "Sun Nov 29 13:59:26 BCDT 2026\nexit 0\nSun Nov 29 14:00:40 BCDT 2026\nrange 7a33dd0eb4..e14dbf368b (2 commits, one reviewer session): reviewing in a fresh session; the verdict will be recorded for 2 of them ...\r\n7bdccbf502  APPROVE  row 4001  reviewer 4acdc1d4-423b-4671-9e04-b48ecc003821\r\ne14dbf368b  APPROVE  row 4002  reviewer 4acdc1d4-423b-4671-9e04-b48ecc003821\r\n    cost $0.2729803\r\n    range 7a33dd0eb4..e14dbf368b (2 commits, one reviewer session): Two commits: Workload Meeting guide v2 (Underwater row and stale facts removed, V34 columns added) and the V34 version stamps. The app, payload and catalogue agree on 2026.11.29.1 and V34.zip. I checked Hotlist, Next Due, priority sort, notes without a priority and open-on-save against the code. The v2 PDF renders as one page with the new text. No blocking faults. Not checked: V34.zip on the share, test runs, git history claims, and each PM Tools change described in the catalogue text.\r\n    - MINOR: docs/HANDOVER.md:69 and :127 still name the old guide files (docs/KOR-Workload-Meeting-Guide-2026-11-27.* and -web.pdf), which 7bdccbf5 renames to -v2. Line 69 also still says the guide is out of date and not fixed.\r\n    - MINOR: docs/KOR-Workload-Meeting-Guide-2026-11-27-v2.html (and the .md and PDF): the guide now describes V34-only behaviour, such as the Hotlist tick in the meeting, Next Due and Excel opening on save. It is still dated 27 November and names no required app version. The 28 Nov handover puts Jim's PC on V33, so send it only once that PC has V34.\r\n    - MINOR: commit e14dbf36 subject says 'V34 package: develop at 7bdccbf5', but at 7bdccbf5 AssemblyInfo.cs was still 2026.11.27.1; the 2026.11.29.1 stamp arrives in e14dbf36 itself. The message does not say which tree V34.zip was built from, or give its hash. DeployPackageVersionTests compares text only and does not open the zip. Before the Deploy op is run, confirm that the zip's app FileVersion is 2026.11.29.1.\r\n    - MINOR: Kor.Operations.NetworkOps.Core/Deploy/migrate-to-korops.ps1:21: the trailing comment on $AppVersion lost its column alignment with the lines around it.";
    private const string SecondOutput = "range 7a33dd0eb4..e14dbf368b (2 commits, one reviewer session): reviewing in a fresh session; the verdict will be recorded for 2 of them ...\r\n7bdccbf502  APPROVE  row 4001  reviewer 4acdc1d4-423b-4671-9e04-b48ecc003821\r\ne14dbf368b  APPROVE  row 4002  reviewer 4acdc1d4-423b-4671-9e04-b48ecc003821\r\n    cost $0.2729803\r\n    range 7a33dd0eb4..e14dbf368b (2 commits, one reviewer session): Two commits: Workload Meeting guide v2 (Underwater row and stale facts removed, V34 columns added) and the V34 version stamps. The app, payload and catalogue agree on 2026.11.29.1 and V34.zip. I checked Hotlist, Next Due, priority sort, notes without a priority and open-on-save against the code. The v2 PDF renders as one page with the new text. No blocking faults. Not checked: V34.zip on the share, test runs, git history claims, and each PM Tools change described in the catalogue text.\r\n    - MINOR: docs/HANDOVER.md:69 and :127 still name the old guide files (docs/KOR-Workload-Meeting-Guide-2026-11-27.* and -web.pdf), which 7bdccbf5 renames to -v2. Line 69 also still says the guide is out of date and not fixed.\r\n    - MINOR: docs/KOR-Workload-Meeting-Guide-2026-11-27-v2.html (and the .md and PDF): the guide now describes V34-only behaviour, such as the Hotlist tick in the meeting, Next Due and Excel opening on save. It is still dated 27 November and names no required app version. The 28 Nov handover puts Jim's PC on V33, so send it only once that PC has V34.\r\n    - MINOR: commit e14dbf36 subject says 'V34 package: develop at 7bdccbf5', but at 7bdccbf5 AssemblyInfo.cs was still 2026.11.27.1; the 2026.11.29.1 stamp arrives in e14dbf36 itself. The message does not say which tree V34.zip was built from, or give its hash. DeployPackageVersionTests compares text only and does not open the zip. Before the Deploy op is run, confirm that the zip's app FileVersion is 2026.11.29.1.\r\n    - MINOR: Kor.Operations.NetworkOps.Core/Deploy/migrate-to-korops.ps1:21: the trailing comment on $AppVersion lost its column alignment with the lines around it.";
    private const string FirstCommand = "cd \"/c/VIsual Studio Projects/Operations\" && date && python -I \"C:/VIsual Studio Projects/Framework/tools/kor_review.py\" review > \"C:/Users/ilalonde/AppData/Local/Temp/claude/5c0058bb26fe32db/b29f5df2-ed21-42c4-ad03-502eef4071fc/scratchpad/review.log\" 2>&1; echo \"exit $?\"; date; tail -c 3500 \"C:/Users/ilalonde/AppData/Local/Temp/claude/5c0058bb26fe32db/b29f5df2-ed21-42c4-ad03-502eef4071fc/scratchpad/review.log\"";
}

