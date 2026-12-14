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
}
