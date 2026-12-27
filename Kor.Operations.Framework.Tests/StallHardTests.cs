using Kor.Operations.Framework.Stall;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// HARD, the hard-problem lane's trigger in G1 (board row 2251, plan item B5). Covers: the real 20 Nov records #135760 and
/// #135761 (row 2249, SAFE 22.7's duplicated mesh) - HARD is named at the second `kor record --kind dead-end`, with both ids,
/// their input shas and the CODEX-HARD brief; not named on: the first dead end alone, two dead ends on different subjects,
/// two that share only a job number (31097), a retired one, a restatement of the same name, another module's, and a
/// record of another kind. G1's own decision is the same with and without the ledger.
/// Does NOT cover: the database read (StallStore.DeadEnds) or the replay's as-of build - `kor stall --replay ... --ledger`
/// over the real transcript e7287342 does (row 2251 Evidence).
/// </summary>
public class StallHardTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 23, 24, 51, TimeSpan.Zero);

    // #135760 and #135761 as kor record wrote them (Name, Description; Body = Description), brain.Memory 20 Nov
    private const string Name60 = "safe227-dupmesh-pad-top-edge-not-the-trigger-20-nov";
    private const string Says60 = "Row 2249: lowering pads A105/A106 tops 184.625->177.625 so no pad edge ends inside A117 (31097 B1 L02 f2k 4d884d16, " +
                                  "KOR-210 step5-2249-padtop 15:49) did NOT remove SAFE 22.7's duplicated mesh elements: 7 duplicated joint sets instead of 2 (A71, A75, A117, A1).";
    private const string Name61 = "safe227-dupmesh-localized-meshing-no-no-change-20-nov";
    private const string Says61 = "Row 2249: 'Use Localized Meshing'=No added to 31097 B1 L02's floor mesh settings (f2k 6cd20e52, KOR-210 step5-2249-locoff 16:20) " +
                                  "gave SAFE 22.7 the identical mesh: 8476 floor elements, the same 2 duplicated pairs, 8782 joints, 8771 shells. " +
                                  "Its .$sf does not print the field, so whether SAFE read it is unknown.";

    private static DeadEnd Rec(int id, string name, string says, bool current = true, string module = "Framework") =>
        new(id, module, name, says + "\n" + says, current);

    private static StallCall RecordCall(string name, string says, string kind = "dead-end", string module = "Framework") =>
        new(5429, T0, "id", "Bash",
            $"\"/c/KOR-Operations/kor/kor.exe\" record --session e7287342 --module {module} --kind {kind} --name {name} --says \"{says.Replace("$", "\\$")}\" " +
            "--source git:work/_acceptance/2249/README.md@08153aa2 --dir \"C:/VIsual Studio Projects/KOR.Drafter-step5\" 2>&1 | tail -1",
            null, false, null);

    private static StallDecision Decide(StallCall call, params DeadEnd[] ledger) =>
        StallGuard.Decide(call, Array.Empty<StallCall>(), (_, _) => null, T0, deadEnds: _ => ledger);

    [Fact]
    public void MustName_TheSecondRow2249DeadEndNamesHard()
    {
        var d = Decide(RecordCall(Name61, Says61), Rec(135760, Name60, Says60));
        Assert.NotNull(d.Hard);
        Assert.False(d.Refuse);
        Assert.Equal("safe227-dupmesh", d.Hard!.Subject);
        Assert.Equal("SAFE227-DUPMESH", d.Hard.Topic);
        Assert.Equal(new[] { 135760, 0 }, d.Hard.DeadEnds.Select(x => x.Id));
        Assert.Contains("4d884d16", d.Hard.Shas);
        Assert.Contains("6cd20e52", d.Hard.Shas);
        Assert.Contains("docs/codex/CODEX-HARD-SAFE227-DUPMESH.md", d.Hard.Text);
        Assert.Contains("#135760", d.Hard.Text);
        Assert.Contains("CODEX-HARD-SAFE-DUPLICATE-MESH.md", d.Hard.Text);
    }

    [Theory]
    [InlineData("K=\"C:/KOR-Operations/kor/kor.exe\"; $K record --module Framework --kind dead-end --name {0} --says \"{1}\" --source git:x")]
    [InlineData("timeout 60 \"$K\" record --session s --module Framework --kind dead-end --name {0} --says \"{1}\" --source git:x")]
    [InlineData("& \"C:/KOR-Operations/kor/kor.exe\" record --module Framework --kind dead-end --name {0} --says \"{1}\" --source git:x")]
    [InlineData("$out = kor record --module Framework --kind dead-end --name {0} --says \"{1}\" --source git:x")]   // review 7063: a PowerShell assignment
    [InlineData("K=1 env timeout 60 kor record --module Framework --kind dead-end --name {0} --says \"{1}\" --source git:x")]
    public void MustName_TheRecordStepThroughAVariableOrCallOperator(string shape)
    {
        var call = new StallCall(1, T0, "id", shape.StartsWith('&') ? "PowerShell" : "Bash", string.Format(shape, Name61, Says61.Replace("$", "")), null, false, null);
        Assert.NotNull(Decide(call, Rec(135760, Name60, Says60)).Hard);
    }

    [Fact]
    public void MustNotName_TheFirstDeadEndAlone()
    {
        Assert.Null(Decide(RecordCall(Name60, Says60)).Hard);
        Assert.Null(Decide(RecordCall(Name60, Says60), Rec(135757, "unrelated-thing-x", "Row 1999: a different subject entirely")).Hard);
    }

    [Fact]
    public void MustNotName_TwoDeadEndsOnDifferentSubjects()
    {
        var other = Rec(140001, "graph-mailbox-forbidden-via-mapi-21-nov",
                        "Row 1308: opening jmarkulin through Outlook MAPI instead of Graph was still Forbidden; the mailbox grant is the cause, not the route.");
        Assert.Null(Decide(RecordCall(Name61, Says61), other).Hard);
    }

    [Fact]
    public void MustNotName_TwoThatShareOnlyAJobNumber()
    {
        var a = Rec(140002, "slab-edge-offset-not-the-gap-22-nov",
                    "Row 2300: 31097 B2 L03 slab edge offset 6 in did not close the 0.2 in gap at grid C.");
        var call = RecordCall("rebar-schedule-bar-marks-off-22-nov",
                              "Row 2410: 31097 B2 L03 rebar schedule bar marks read off sheet S301 do not match the takeoff count.");
        Assert.Null(Decide(call, a).Hard);
    }

    [Fact]
    public void MustNotName_ARetiredDeadEnd()
    {
        Assert.Null(Decide(RecordCall(Name61, Says61), Rec(135760, Name60, Says60, current: false)).Hard);
    }

    [Fact]
    public void MustNotName_ARestatementAnotherModuleOrAnotherKind()
    {
        // kor record supersedes a live name: the same name again is one dead end, restated
        Assert.Null(Decide(RecordCall(Name60, Says60), Rec(135760, Name60, Says60)).Hard);
        // the ledger is per module
        Assert.Null(Decide(RecordCall(Name61, Says61), Rec(135760, Name60, Says60, module: "KOR.Drafter")).Hard);
        // a finding is not a dead end
        Assert.Null(Decide(RecordCall(Name61, Says61, kind: "finding"), Rec(135760, Name60, Says60)).Hard);
    }

    [Fact]
    public void MustNotName_ASharedAnchorWithUnderFourSharedWords()
    {
        // the same stem (safe227-dupmesh) and the same row, but only 3 content words in common: dupmesh, slab, mesh
        const string name = "safe227-dupmesh-locmesh-off", says = "Row 2249: slab mesh unchanged.";
        var a = Rec(140010, "safe227-dupmesh-pad-lowered", "Row 2249: slab mesh moved.");
        Assert.Equal(new[] { "dupmesh", "mesh", "slab" },
                     StallGuard.HardWords(new DeadEnd(0, "Framework", name, says)).Intersect(StallGuard.HardWords(a)).OrderBy(x => x, StringComparer.Ordinal));
        Assert.Null(Decide(RecordCall(name, says), a).Hard);
    }

    [Fact]
    public void TheStopWordChangeIsDroppedAsAStem()
    {
        // B5 review: HardStop held "change" while HardWords compared stems ("chang"), so it counted as a shared content word
        // and these two (dupmesh, slab, mesh + change) reached 4. Dropped, they share 3: no HARD
        const string name = "safe227-dupmesh-locmesh-off", says = "Row 2249: slab mesh change.";
        var a = Rec(140011, "safe227-dupmesh-pad-lowered", "Row 2249: a slab mesh change.");
        Assert.DoesNotContain("chang", StallGuard.HardWords(a));
        Assert.Equal(new[] { "dupmesh", "mesh", "slab" },
                     StallGuard.HardWords(new DeadEnd(0, "Framework", name, says)).Intersect(StallGuard.HardWords(a)).OrderBy(x => x, StringComparer.Ordinal));
        Assert.Null(Decide(RecordCall(name, says), a).Hard);
    }

    [Theory]
    [InlineData("echo kor record --module Framework --kind dead-end --name {0} --says x")]
    [InlineData("grep -n kor record --kind dead-end --module Framework --name {0} notes.txt")]
    public void MustNotName_KorRecordThatIsNotTheStepsProgram(string shape)
    {
        // B5 review: `echo kor record ...` printed the words and recorded nothing
        var call = new StallCall(1, T0, "id", "Bash", string.Format(shape, Name61), null, false, null);
        Assert.Null(StallGuard.RecordedDeadEnd(call));
        Assert.Null(Decide(call, Rec(135760, Name60, Says60)).Hard);
    }

    [Fact]
    public void TheRow2249PairSharesTheCountedContentWords()
    {
        // pins the HARD header's "Measured" line: the stem, row 2249 and this many shared content words
        var shared = StallGuard.HardWords(Rec(135760, Name60, Says60)).Intersect(StallGuard.HardWords(Rec(135761, Name61, Says61)))
                               .OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.True(shared.Count == 6, string.Join(", ", shared));
    }

    [Fact]
    public void TheLedgerNeverChangesG1sDecision()
    {
        var call = RecordCall(Name61, Says61);
        var without = StallGuard.Decide(call, Array.Empty<StallCall>(), (_, _) => null, T0);
        var with = Decide(call, Rec(135760, Name60, Says60));
        Assert.Equal(without.Refuse, with.Refuse);
        Assert.Equal(without.Reason, with.Reason);
        Assert.Null(without.Hard);
    }
}
