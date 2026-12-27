using System.Text.Json;
using Kor.Operations.Framework.Whole;
using Xunit;

namespace Kor.Operations.Framework.Tests;

// Round 8 (row 9657, step 3b of #151653): a record read is cut only when output was provably lost, judged lexically from the
// call's own printed output. Each case is the shape of a judged kor-whole refusal (oversight.GuardRefusal ids in the names,
// judgments in Framework lanes/2026-12-13/step3a/j-kor-whole.txt). Commands are never run; outputs are supplied.
public class WholeGateRound8CutTests
{
    private readonly List<string> _lines = new();
    private void Call(string tool, object input, string output)
    {
        var id = $"t{_lines.Count}";
        _lines.Add(JsonSerializer.Serialize(new { type = "assistant", message = new { content = new[] { new { type = "tool_use", id, name = tool, input } } } }));
        _lines.Add(JsonSerializer.Serialize(new { type = "user", message = new { content = new[] { new { type = "tool_result", tool_use_id = id, content = output } } } }));
    }
    private void Bash(string command, string output) => Call("Bash", new { command }, output);
    private void Pwsh(string command, string output) => Call("PowerShell", new { command }, output);
    private List<WholeLedger.Flag> Holes()
    {
        var ledger = new WholeLedger();
        foreach (var e in WholeTranscript.Parse(_lines, 1)) ledger.Add(e);
        return ledger.Flags.Where(f => f.R.Hole && !f.Discharged).ToList();
    }
    private const string Reader = "python -I \"C:/VIsual Studio Projects/Framework/tools/kor_brain.py\" show --lane Framework --name alpha";
    private static string Lines(int n, int width = 40) => string.Join("\n", Enumerable.Range(1, n).Select(i => $"line {i} ".PadRight(width, 'x')));
    private static WholeEv Ev(string tool, string command, string output) => new(1, WholeKind.Call, tool, command, output, null, false);

    // ---- allow: one case per cause group of the 25 wrong refusals ----

    [Fact] // 16395/16397, 17152/17157: head -n N then cut -c on the record's own pipeline, both wider than what was printed
    public void Allow16395HeadThenCutCOnTheRecordPrintedLessThanBoth() =>
        AssertNoHole(() => Bash(Reader + " 2>&1 | head -8 | cut -c1-300", Lines(2, 285)));

    [Fact] // 16593's form with head -n N (the record stage alone)
    public void AllowHeadDashNSpaceNumber() =>
        AssertNoHole(() => Bash(Reader + " 2>&1 | head -n 8 | cut -c1-700", Lines(3, 300)));

    [Fact] // 13821: cut -c1-1500, longest printed line 417 bytes
    public void Allow13821CutCWiderThanEveryPrintedLine() =>
        AssertNoHole(() => Bash(Reader + " 2>&1 | cut -c1-1500", Lines(2, 417)));

    [Fact] // sed -n '1,Np' on the record, fewer lines printed (no judged id; the sed form of the same rule)
    public void AllowSedRangeFromLineOneShorterThanTheRange() =>
        AssertNoHole(() => Bash(Reader + " 2>&1 | sed -n '1,40p'", Lines(5)));

    [Fact] // Select-Object -First N on the record in PowerShell, fewer lines printed
    public void AllowSelectObjectFirstShorterThanTheLimit() =>
        AssertNoHole(() => Pwsh(Reader + " 2>&1 | Select-Object -First 40", Lines(5)));

    [Fact] // 15213/15258: the cut is on ANOTHER command of the line (git status | head -20 && git log -8); the record read is uncut
    public void Allow15213HeadOnAnotherCommand() =>
        AssertNoHole(() => Bash("cd tools; " + Reader + " 2>&1; echo ====; ls job6/; cd repo && git status -sb | head -20 && git log --oneline -8", Lines(52)));

    [Fact] // 16508: record | head -30 printed 27; sed -n '1,40p' on another command
    public void Allow16508SedOnAnotherCommand() =>
        AssertNoHole(() => Bash(Reader + " 2>&1 | head -30; sed -n '1,40p' tools/build.ps1 | grep -E '^#' | head -30", Lines(27)));

    [Fact] // 17176/17178: Select-Object -First 1 on another command; the record read has no cut
    public void Allow17176SelectObjectOnAnotherCommand() =>
        AssertNoHole(() => Pwsh("& \"C:/KOR-Operations/kor/kor.exe\" memory --module \"KOR.Drafter\" 2>&1 | Select-String -Pattern \"118632\" -Context 0,30 | Select-Object -First 1; " + Reader + " 2>&1", Lines(2, 400)));

    [Fact] // 16517/17078 shape: tail -1 / head -5 on other commands, the record's head prints well under its limit
    public void AllowTailOnAnotherCommandAndRecordUnderItsLimit() =>
        AssertNoHole(() => Bash("kor record --name x --says y 2>&1 | tail -1; " + Reader + " 2>&1 | head -30; for m in a b; do grep x \"$m.csv\" | head -5; done", Lines(14)));

    [Fact] // unpiped head -N file and Get-Content -TotalCount N: not cuts when fewer lines were printed (IsCut, all rules)
    public void UnpipedHeadAndTotalCountPrintedLessThanTheLimitAreNotCuts()
    {
        Assert.False(WholeGate.IsCut(Ev("Bash", "head -40 notes.txt", Lines(3))));
        Assert.False(WholeGate.IsCut(Ev("Bash", "head -n 40 notes.txt", Lines(3))));
        Assert.False(WholeGate.IsCut(Ev("PowerShell", "Get-Content notes.txt -TotalCount 40", Lines(3))));
        Assert.True(WholeGate.IsCut(Ev("Bash", "head -40 notes.txt", Lines(40))));
        Assert.True(WholeGate.IsCut(Ev("PowerShell", "Get-Content notes.txt -TotalCount 40", Lines(40))));
    }

    // ---- must refuse: the 3 right refusals and the 3 truly-cut-but-unused ----

    [Fact] // 16568/16569/16570 (RIGHT): head -40 of a 55-line record; 48 lines printed in all
    public void Refuse16568HeadFortyOfFiftyFive() =>
        AssertHole(() => Bash("cd ops; " + Reader + " 2>&1 | head -40; echo ----; ls tools/BdDocTemplate; ls tools | grep -i -E \"webpdf|bddoc\"", Lines(48)), "head");

    [Fact] // 15325: head -4 of a 12-line record, 7 lines printed with two other listings
    public void Refuse15325HeadFourPrintedFour() =>
        AssertHole(() => Bash(Reader + " 2>&1 | head -4; ls -t a | head -3; ls -t b | head -3", Lines(7)), "head");

    [Fact] // 17037: the record went to a file and a later command cut what it read from that file
    public void Refuse17037RedirectedRecordCutByALaterCommand() =>
        AssertHole(() => Bash(Reader + " > \"$TMPDIR/d.txt\" 2>&1; wc -c \"$TMPDIR/d.txt\"; grep -o '\"/remove[^]]*]' \"$TMPDIR/d.txt\" | head -c 3000; echo; grep -o '\"/[a-z_]*\"' \"$TMPDIR/d.txt\" | sort -u", Lines(13)), "head");

    [Fact] // 17202: Select-Object -First 80 of a 97-line record; line 80 was blank and the transcript trims it, so 79 show
    public void Refuse17202SelectFirstEightyShowingSeventyNine() =>
        AssertHole(() => Pwsh(Reader + " 2>&1 | Select-Object -First 80", Lines(79)), "Select-Object -First");

    // ---- boundaries ----

    [Fact] // exactly N lines plus a trailing newline: Split('\n') counts N+1, the cut is still a cut
    public void RefuseExactlyNLinesWithTrailingNewline() =>
        AssertHole(() => Bash(Reader + " 2>&1 | head -3", Lines(3) + "\n"), "head");

    [Fact] // N-1 visible lines: the Nth may have been a blank line the transcript trimmed (17202's case on a piped head)
    public void RefuseNMinusOneVisibleLines() =>
        AssertHole(() => Bash(Reader + " 2>&1 | head -3", Lines(2)), "head");

    [Fact]
    public void AllowNMinusTwoLinesWithTrailingNewline() =>
        AssertNoHole(() => Bash(Reader + " 2>&1 | head -4", Lines(2) + "\n"));

    [Fact] // cut -c: a printed line at the limit, or within one byte of it, may have been cut; bytes, not chars, are counted
    public void RefuseCutCAtTheLimitAndCountsUtf8Bytes()
    {
        AssertHole(() => Bash(Reader + " 2>&1 | cut -c1-300", Lines(2, 300)), "cut -c");
        _lines.Clear();
        AssertHole(() => Bash(Reader + " 2>&1 | cut -c1-300", Lines(1, 297) + "\u2192"), "cut -c");
    }

    [Fact] // sed -n 'a,bp' from a line after 1 always drops the lines before a
    public void RefuseSedRangeNotFromLineOne() =>
        AssertHole(() => Bash(Reader + " 2>&1 | sed -n '2,40p'", Lines(3)), "sed -n range");

    [Fact] // a filter after the limiter hides how many lines the limiter passed
    public void RefuseHeadFollowedByAFilter() =>
        AssertHole(() => Bash(Reader + " 2>&1 | head -8 | grep x", Lines(2)), "head");

    [Fact] // the record's pipeline continues into a loop whose output is cut: the cut is on the record's output
    public void RefuseRecordPipedIntoALoopThatIsCut() =>
        AssertHole(() => Bash(Reader + " 2>&1 | while read l; do echo \"$l\"; done | head -3", Lines(3)), "head");

    [Fact] // a byte limit is not a line limit
    public void RefuseHeadDashC() =>
        AssertHole(() => Bash(Reader + " 2>&1 | head -c 3000", Lines(2)), "head");

    // ---- D9 W13 (26 Dec): F4.1 the record's own output is measured when it can be told apart; F4.2 an absent record and a
    // later uncut read of the same record. Literal part-A calls (consts at the end); constructed twins say so. ----

    [Fact] // 20795 (wrong): the record is the line's LAST command; 11 lines of git/grep before it are not the record's
    public void D9Allow20795LastRecordMeasuredFromItsHeader() => AssertNoHole(() => Bash(L1244Cmd, L1244Out));

    [Fact] // 22212 (wrong): a recall | head -8 before it; the record's head -6 | cut -c1-600 printed 2 short lines
    public void D9Allow22212LastRecordAfterARecall() => AssertNoHole(() => Bash(L8925Cmd, L8925Out));

    [Fact] // 21428 (wrong): show printed "no live memory '<name>' in lane '<lane>'" - no record was read, so none was cut
    public void D9Allow21428AbsentRecordIsNotACutRead() => AssertNoHole(() => Bash(L829Cmd, L829Out));

    [Fact] // 22105 (wrong): the record stage and diagnostic as the call printed them (Codex response 4 F4.2's extract of L5316)
    public void D9Allow22105AbsentRecordUnderHeadDashC() => AssertNoHole(() => Bash(
        "python -I \"C:/VIsual Studio Projects/Framework/tools/kor_brain.py\" show --lane Operations --name feedback_full_suite_in_parts 2>&1 | head -c 300",
        "no live memory 'feedback_full_suite_in_parts' in lane 'Operations'"));

    [Fact] // 21457 (wrong), Q4.3: a cut read opens the hole; L2532 then reads the same record twice, the second plainly whole
    public void D9Allow21457LaterUncutReadInTheSameLineDischarges() => AssertNoHole(() =>
    {
        Bash("python -I \"C:/VIsual Studio Projects/Framework/tools/kor_brain.py\" show --lane Operations --name reference_oversight_schema_board_in_db | cut -c1-2500 | head -3",
             "# reference_oversight_schema_board_in_db [reference] - fixture\nline 2\nline 3");
        Bash(L2532Cmd, L2532Out);
    });

    [Fact] // KEEP 23705's shape (constructed by Codex response 4): cut -c | sed -n 1,8p of a longer record, output on both sides
    public void D9Refuse23705ShapeRecordInTheMiddle() => AssertHole(() => Bash(
        "printf 'before\\n'; python -I \"C:/VIsual Studio Projects/Framework/tools/kor_brain.py\" show --lane Framework --name email-signature-holiday-notice-14-dec | cut -c1-700 | sed -n 1,8p; printf 'after\\n'",
        "before\n# email-signature-holiday-notice-14-dec [reference] - fixture\nrecord line 2\nrecord line 3\nrecord line 4\nrecord line 5\nrecord line 6\nrecord line 7\nrecord line 8\nafter"), "sed -n range");

    [Fact] // KEEP: the same shape with the record LAST - its own 8 lines still fill sed -n 1,8p
    public void D9RefuseLastRecordThatFillsItsLimit() => AssertHole(() => Bash(
        "printf 'before\\n'; python -I \"C:/VIsual Studio Projects/Framework/tools/kor_brain.py\" show --lane Framework --name email-signature-holiday-notice-14-dec | cut -c1-700 | sed -n 1,8p",
        "before\n# email-signature-holiday-notice-14-dec [reference] - fixture\nrecord line 2\nrecord line 3\nrecord line 4\nrecord line 5\nrecord line 6\nrecord line 7\nrecord line 8"), "sed -n range");

    [Fact] // KEEP 22770's shape (constructed by Codex response 4): head -c of a longer record is a cut even when it is last
    public void D9RefuseHeadDashCOfARecordLast() => AssertHole(() => Bash(
        "ls; python -I \"C:/VIsual Studio Projects/Framework/tools/kor_brain.py\" show --lane Framework --name project_matthews_west_contract_review_2026_08_24 2>&1 | head -c 2600",
        "a.txt\n# project_matthews_west_contract_review_2026_08_24 [project] - fixture\nvisible prefix of the longer record"), "head");

    [Fact] // KEEP (22720's class): a filter between the show and the limiter gives no own-output credit
    public void D9RefuseFilteredRecordLast() => AssertHole(() => Bash(
        "ls; " + Reader + " 2>&1 | grep -v x | head -3",
        Lines(5) + "\n# alpha [reference] - fixture\nline a"), "head");

    [Fact] // KEEP: an absent-record line does not discharge an earlier real cut of that record
    public void D9AbsentReadKeepsAnEarlierCutOpen() => AssertHole(() =>
    {
        Bash(Reader + " 2>&1 | head -3", "# alpha [reference] - fixture\nline 2\nline 3");
        Bash(Reader + " 2>&1 | head -3", "no live memory 'alpha' in lane 'Framework'");
    }, "head");

    [Fact] // KEEP: the diagnostic beside the record's own header is not an absent record; nor is it with no explicit lane
    public void D9AbsentNeedsNoHeaderAndAnExplicitLane()
    {
        AssertHole(() => Bash(Reader + " 2>&1 | head -3", "no live memory 'alpha' in lane 'Framework'\n# alpha [reference] - x\nline 3"), "head");
        _lines.Clear();
        AssertHole(() => Bash("python -I \"C:/VIsual Studio Projects/Framework/tools/kor_brain.py\" show --name alpha 2>&1 | head -c 10", "no live memory 'alpha' in lane 'Framework'"), "head");
    }

    [Fact] // KEEP: two reads of the same record, both cut, or the plain one only after && (it may not have run), stay a hole
    public void D9RepeatCreditsOnlyAPlainUnconditionalRead()
    {
        AssertHole(() => Bash(Reader + " | head -3; " + Reader + " | head -3", "# alpha [reference] - x\nline 2\nline 3"), "head");
        _lines.Clear();
        AssertHole(() => Bash(Reader + " | tail -4 | wc -c && " + Reader, "120\n# alpha [reference] - x\n" + Lines(9)), "tail");
    }

    private void AssertNoHole(Action call)
    {
        call();
        Assert.Empty(Holes());
    }

    private void AssertHole(Action call, string how)
    {
        call();
        var hole = Assert.Single(Holes());
        Assert.Contains(how, hole.R.Key);
    }

    // ---- D9 W13 (Framework lanes/2026-12-26/D9B-FIX-LIST.md, Codex response 4): part-A calls re-cut WHOLE from their transcripts ----
    private const string L2532Cmd = """"
python -I "C:/VIsual Studio Projects/Framework/tools/kor_brain.py" show --lane Operations --name reference_oversight_schema_board_in_db | tail -4 | wc -c; python -I "C:/VIsual Studio Projects/Framework/tools/kor_brain.py" show --lane Operations --name reference_oversight_schema_board_in_db
"""";
    private const string L2532Out = """"
739
# reference_oversight_schema_board_in_db [reference] - KorStandards schema `oversight` (mig 135-137, 10-27): the five sessions' board IN THE DB - vw_Board commitments (done needs Evidence), Mistake + MistakeClass + vw_ClassCount (rule-11 flag), Surface; how to read/write it; Virtual Drafter = the boss who reviews it
Ian 10-27 13:3x-13:5x: "structured ... efficient and accurate"; "not secretive ... Mistakes are how you learn - so share. And then mitigate - otherwise mistakes are insanity"; "Should your board be committed to DB as well? Have almost a HIGHER level of learning and oversight?"; "List everything and hold each other accountable. You are the Boss though"; "The board oversight is a good idea".

**Where:** KorStandards on KOR-APP01\SQLEXPRESS, schema `oversight`. Files: KOR.Drafter db/135_MistakesAreRecordedAndMitigated.sql, 136_AMistakeIsNeverDeleted.sql (DENY DELETE), 137_EveryCommitmentHasAnOwnerAndAProof.sql.
- `oversight.vw_Board`: open commitments by owner, flagged OVERDUE. **Read it first after any compaction.**
- `oversight.Commitment`: Owner, What, DoneWhen, DueLocal/DueUtc, State (open/doing/blocked/done/dropped), BlockedOn, Evidence. CK refuses done/dropped without Evidence, and blocked without BlockedOn.
- `oversight.Mistake`: Session, What, Cost, ClassCode, SurfaceCode, CaughtBy (self/peer/Ian/check/engineer), Mitigation, MitigationKind (check/hook/code/guard/rule), MitigationRef, Owner, State (owed/doing/done).
- `oversight.MistakeClass` + `vw_ClassCount`: instances per class, how many caught by Ian vs by a check, and Rule11 = "SECOND INSTANCE: the catch-all check must exist".
- `oversight.Surface`: the shared surfaces with change owner, consumers and the check (the board's table A).

**LOOK GUARD (Ian 10-27 "the hook should be a COMPLETE LOOK" / "Yes - build the complete look hook"):** Operations `tools/claude_look_guard.py` (328c8ef), registered on Stop and PreToolUse SendMessage in Operations `.claude/settings.json` - every session's project dir is Operations, so it reaches all five. A completion claim (done / fixed / built / published / verified...) is refused while any change kind in `oversight.LookRule` (migs 138-139: drawing, db-write, build, code, push; regexes on command text or edited path, any repo) has no look of its kind after its last instance; commit `-m` messages are stripped first. Prints the rule's COMPLETE text. Rules cached 10 min at %LOCALAPPDATA%\KOR\look_rules_cache.json (delete after changing a rule); fails open if DB and cache are both missing. Test: `python -I tools/claude_look_guard_test.py` (16 of 16, against the live rules). A wrong refusal = add a test + fix the rule by migration, never route around it.

**How:** `Operations\tools\SqlQuery\oq.py -q "..."` runs as opportunities_app, with SELECT/INSERT/UPDATE on oversight and DELETE denied. The schema hook demands a column read first (`USE KorStandards; ... FROM sys.columns ... WHERE t.name='<Table>'`). ⛔ Rolled-back inserts burn IDENTITY values: update rows by content or by an Id read back in the same command, never an assumed Id (10-27: the wrong row was reclassified).

**Why:** today's mistakes had one shape. A session changed something another session consumes without running that consumer's check: my 'rule' rows broke the PDF Ingestor's loader, and run 2 used an old netops build. A markdown board was a log, not state.

**How to apply:** I am the boss. Review vw_Board at every milestone and call out anything overdue, or any "done" whose evidence doesn't hold. Record my own mistakes the moment I find them, each with a MECHANICAL mitigation. Before changing a Surface, run its check and tell each consumer's owner. The board docs/CLOSING-DELIVERABLE.md points here; its tables are the 13:4x snapshot. Related: [[feedback_do_it_now_never_tonight_or_morning]], [[feedback_professional_standard]].
"""";
    private const string L8925Cmd = """"
"C:/KOR-Operations/kor/kor.exe" recall --module Framework "whole source ledger up front every item checked before build enforced check ledger gate" 2>&1 | grep -E "^=== record" | cut -c1-330 | head -8; python -I "C:/VIsual Studio Projects/Framework/tools/kor_brain.py" show --lane Office --name ian-whole-source-ledger-up-front-16-nov 2>&1 | head -6 | cut -c1-600
"""";
    private const string L8925Out = """"
=== record #133885 [decision] ian-look-at-the-whole-thing-up-front-16-nov - score 356 - source run brain.Event #57785 (capture-ask asked) - as of 2026-11-16 - status current - section 1 of 1 - Ian 16 Nov 20:4x: 'That's one of your major shortcomings - you do cursory sample looks. The framework needs to fix that ... Imagine if we
=== record #135773 [decision] ian-fresh-session-prompt-row-2139-20-nov - score 247 - source run brain.Event #62481 (capture-ask asked) - as of 2026-11-20 - status current - section 1 of 1 - Ian: 'write me the prompt for the fresh session' (20 Nov 18:5x), for row 2139 whole-source ledger gate; the prompt is stored as Framework La
=== record #133355 [decision] ian-precheck-before-etabs16-12-nov - score 195 - source Framework:lanes/2026-11-11/brief-precheck.txt@f4935eb - as of 2026-11-12 - status current - section 1 of 1 - Ian 12 Nov 11:4x: build the up-front PRE-CHECK in C# (whole-model geometry sweep, offline stability check, ETABS check model, then a ga
=== record #146173 [finding] python-gate-check-1-fix-round-1-dec - score 180 - source Operations-python-gate:docs/codex/CODEX-PYTHON-GATE-2.md@1f13aef - as of 2026-12-01 - status current - section 1 of 1 - 1 Dec 12:3x: item 7 python gate check: held-back 6/6, 103/103, +19.3 ms, but WorktreeModuleTests (Program.Enforce.cs expects
=== record #134043 [decision] ian-safe-readback-8-rulings-2-real-fails-18-nov - score 175 - source KOR.Drafter-step5:db/186_SafeWritesItsOwnSpellingOfTheSameModel.sql@3519ab9 - as of 2026-11-18 - status current - section 1 of 1 - Ian 18 Nov: SAFE readback - 8 format conventions ruled (db 186 applied 20:21), Stiff1->Col_Stiff and
=== record #117434 [feedback] feedback_read_the_code_before_calling_data_a_defect - score 169 - source file: C:\Users\ilalonde\.claude\projects\C--VIsual-Studio-Projects-Framework\memory\feedback_read_the_code_before_calling_data_a_defect.md - as of 2026-11-03 - status current - section 2 of 4 - ⛔⛔UNIVERSAL — DON'T GUESS. 
=== record #117434 [feedback] feedback_read_the_code_before_calling_data_a_defect - score 169 - source file: C:\Users\ilalonde\.claude\projects\C--VIsual-Studio-Projects-Framework\memory\feedback_read_the_code_before_calling_data_a_defect.md - as of 2026-11-03 - status current - section 3 of 4 - ⛔⛔UNIVERSAL — DON'T GUESS. 
=== record #152807 [finding] row9646-bridge-gate-already-built-14-dec - score 157 - source Framework:lanes/2026-12-14/STEP6-KOR-GATES.md@d7e44ae - as of 2026-12-14 - status current - section 1 of 1 - 14 Dec 11:3x: row 9646's bridge gate is built in KOR.Drafter (d9c64888, bridge 1.0.71, #150905) and refused an ungated mend 4 Dec 
# ian-whole-source-ledger-up-front-16-nov [decision] - Ian 16 Nov 21:1x: 'Look at the whole thing. Not a sample.' / 'Its all Ive been asking for'. Every job, before any build or fix: a ledger of EVERY item on the SOURCE drawings, each row checked against our models (as drawn / different / absent; stated or asked), X of Y, never a sample. Then fix once.
Ian 16 Nov 21:1x: 'Look at the whole thing. Not a sample.' / 'Its all Ive been asking for'. Every job, before any build or fix: a ledger of EVERY item on the SOURCE drawings, each row checked against our models (as drawn / different / absent; stated or asked), X of Y, never a sample. Then fix once.
"""";
    private const string L829Cmd = """"
cat "/c/Users/ilalonde/AppData/Local/Temp/claude/5c0058bb26fe32db/669bf462-9755-45cb-8b22-e5b5e04065a1/tasks/bhd6300k0.output" | cut -c1-260; ls -d "/c/VIsual Studio Projects/.fin-dotnet-lock" 2>&1; git -C "/c/VIsual Studio Projects/Operations-fin-audit" log --oneline -2; git -C "/c/VIsual Studio Projects/Operations-fin-audit" status --short; git -C "/c/VIsual Studio Projects/Operations" log --oneline -2; git -C "/c/VIsual Studio Projects/Operations" status --short -- docs/HANDOVER.md; python -I "C:/VIsual Studio Projects/Framework/tools/kor_brain.py" show --lane Operations --name ian-grade-24-months-settled-do-not-reask-21-dec 2>&1 | head -3
"""";
    private const string L829Out = """"
610:    public void D97_EveryLiveReadout_HasASampleCheck_AndIsMarkedAReport()
611-    {
612-        var src = Source("Kor.Operations.App", "Kor.Transmittals.App.Tests", "PMTools", "HistoricalEmployeeSummaryLiveTests.cs");
613-        // Round 2 (D97): every live fact is a [LiveFinancialsFact], reported skipped without the variable.
614-        Assert.DoesNotContain("[Fact]", src);
615-        var facts = Regex.Matches(src, @"\[LiveFinancialsFact(\([^)]*\))?\]\s*(\[Trait\(""Kind"", ""Report""\)\][^\n]*\n\s*)?public async System\.Threading\.Tasks\.Task (\w+)\(\)");
616-        Assert.Equal(12, facts.Count);
617-        var reports = facts.Where(m => m.Groups[2].Success).Select(m => m.Groups[3].Value).ToList();
618-        Assert.Equal(9, reports.Count);
619-        foreach (var name in reports)
620-        {
621-            var body = Method(src, $"public async System.Threading.Tasks.Task {name}()");
622-            Assert.Contains("LiveReport.RequireSample(", body);
623-        }
624-    }
625-
626-    [Fact]
627-    public void D23_NoOpenAR_IsMarkedAsNoExposure()
628-    {
629-        var a = PmPerformanceService.Build(new[] { PmJob("A", 1_000) }).Single();
630-        Assert.False(a.HasArExposure);
631-    }
632-}
warning: in the working copy of 'Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/AnalyticsAuditW2Tests.cs', LF will be replaced by CRLF the next time Git touches it
--- a/Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/AnalyticsAuditW2Tests.cs
+++ b/Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/AnalyticsAuditW2Tests.cs
-        Assert.Equal(12, facts.Count);
+        Assert.Equal(13, facts.Count);

[killed]
/c/VIsual Studio Projects/.fin-dotnet-lock
c7ea40b3 Row 10464: live readouts for the PM / DM scores before and after, and the trust figures on the current grade
85de45e3 Workload Meeting: a job or group with no hours budget reads 'No budget' without colour, not green (row 10464)
 M Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/AnalyticsAuditW2Tests.cs
 M Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/GradeReviewSheetTests.cs
 M Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/PmDmScoresLiveTests.cs
 M Kor.Operations.App/PMTools/HistoricalAnalyticsViewModel.cs
 M Kor.Operations.Business/Analytics/GradeTrust.cs
d33c855d HANDOVER: takeover by 669bf462 - PM/DM scores and trust re-measured, live-write trap before opening the app, what b04ad5d8 did not check (row 10464)
6a4ed61f HANDOVER: migration 015 applied by Ian, Mark's ID pair read back (row 10464)
no live memory 'ian-grade-24-months-settled-do-not-reask-21-dec' in lane 'Operations'
"""";
    private const string L1244Cmd = """"
cd "/c/VIsual Studio Projects/Operations" && git ls-files Kor.Operations.App/App.config; grep -rln "KOR_ODBC_PASSWORD\|KOR_DB_PASSWORD" --include=*.ps1 --include=*.cs --include=*.iss --include=*.wxs --include=*.md . 2>/dev/null | grep -v worktree | grep -v "/obj/\|/bin/" | head; python -I "C:/VIsual Studio Projects/Framework/tools/kor_brain.py" show --lane "Office" --name ian-3-nov-answers-passwords-v5-inspections-files 2>&1 | head -12
"""";
    private const string L1244Out = """"
Kor.Operations.App/App.config
./docs/audit-2026-08/06-DEMO-RUN-SHEET.md
./docs/audit-2026-08/modules/01-email-filing-search.md
./docs/audit-2026-08/modules/04-financials-deltek.md
./docs/audit-2026-08/modules/06-pmtools-analytics.md
./docs/KOR-BD-Workspace-Handoff-2026-10-14.md
./docs/KOR-Financials-Forensic-Audit-2026-07-26.md
./Kor.Operations.App/App.xaml.cs
./Kor.Operations.App/Kor.Transmittals.App.Tests/Contracts/ContractClauseStoreLiveTests.cs
./Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/Integration/IntegrationFixture.cs
./Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/Integration/LoaderIntegrationTests.cs
# ian-3-nov-answers-passwords-v5-inspections-files [decision] - D7: Ian 3 Nov: no password rotation; v5 waits for Ian; Inspections not pushed; 13 flagged memory .md files left until his password manager (rows 1204-1208)
D7: Ian 3 Nov: no password rotation; v5 waits for Ian; Inspections not pushed; 13 flagged memory .md files left until his password manager (rows 1204-1208)
"""";

}
