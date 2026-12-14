using System.Text.Json;
using Kor.Operations.Framework.Whole;
using Xunit;

namespace Kor.Operations.Framework.Tests;

// Round 6.2: one record's partial look, independent of its stored prose. Commands are never run.
public class WholeGateRound6CutTests
{
    private readonly List<string> _lines = new();
    private void Call(string tool, object input, string output)
    {
        var id = $"t{_lines.Count}";
        _lines.Add(JsonSerializer.Serialize(new { type = "assistant", message = new { content = new[] { new { type = "tool_use", id, name = tool, input } } } }));
        _lines.Add(JsonSerializer.Serialize(new { type = "user", message = new { content = new[] { new { type = "tool_result", tool_use_id = id, content = output } } } }));
    }
    private void Bash(string command, string output = Prose) => Call("Bash", new { command }, output);
    private WholeLedger Ledger()
    {
        var ledger = new WholeLedger(WholeEnforcement.All);
        foreach (var e in WholeTranscript.Parse(_lines, 1)) ledger.Add(e);
        return ledger;
    }
    private static WholeGate.Door Reply(string text = "Continuing.") => new(WholeGate.DoorKind.Reply, text, true, false, false);
    private static WholeGate.Door Close => WholeGate.DoorOf("PowerShell", "UPDATE oversight.Commitment SET State=N'done' WHERE Id=2415", null, _ => null);
    private static string Reader(string name = "alpha", string lane = "Operations", string quote = "\"", string verb = "show") =>
        "python -I " + quote + "C:/tools/kor_brain.py" + quote + " " + verb + " --lane " + lane + " --name " + name;
    private const string Prose = "16 of 16 wrong\nOUT OF SCOPE: historical source\nnot checked: old note";
    private const string ActualName = "reference_weekly_deadlines_email_deltekdeadlinesync_2026_09_17";
    private const string ActualReader = "python -I \"C:/VIsual Studio Projects/Framework/tools/kor_brain.py\" show --lane Operations --name " + ActualName;
    private const string ActualSqlPath = @"C:\Users\ilalonde\AppData\Local\Temp\claude\5c0058bb26fe32db\a4053fa7-2d77-4fe3-bb04-c97a14ad036c\scratchpad\board-pmtools-done.sql";
    // Exact content of a4053fa7 L960's Write, including its final newline. No disk lookup of that old path.
    private const string ActualSql = "USE KorStandards;\nUPDATE oversight.Commitment\nSET State = N'done', ClosedAtUtc = SYSDATETIMEOFFSET(), UpdatedAtUtc = SYSDATETIMEOFFSET(),\n    Evidence = N'26 Nov: docs/KOR-PMTools-Redesign-Spec-2026-11-26.md (uncommitted) + copy in Desktop\\PM Tools. 30 requirements R1-R30, each with call+timestamp and today''s code file:line or not checked; 13 questions for Jim. Key finding: deadlines are Deltek Projects_Deadlines (not PRMilestone, 29 rows); 20 of 61 active hot-list jobs have a future deadline (own filter, DELTEK_VP read 26 Nov).'\nWHERE Id = 2415 AND Owner = N'Operations';\nSELECT Id, State FROM oversight.Commitment WHERE Id = 2415;\n";

    [Fact]
    public void ActualCutRecordPreventsTheCloseReconstructedFromTheTranscriptWrite()
    {
        // a4053fa7 L890; L893's returned body is supplied below. Its prose must add no findings.
        Bash(ActualReader + " 2>&1 | cut -c1-500 | head -25", ActualBody);
        Call("Write", new { file_path = ActualSqlPath, content = ActualSql }, "File created successfully");
        var write = WholeTranscript.Parse(_lines, 1).Single(e => e.Tool == "Write");
        var door = WholeGate.DoorOf("PowerShell", "python -I tools\\SqlQuery\\oq.py -i \"" + ActualSqlPath + "\"", null,
            path => path == write.FilePath ? write.Input : null);
        Assert.Equal(WholeGate.DoorKind.Board, door.Kind);
        Assert.True(door.Close);
        var ledger = Ledger();
        var refusal = ledger.Decide(door);
        Assert.Contains("W3", refusal.Rules);
        var hole = Assert.Single(ledger.Flags);
        Assert.True(hole.R.Hole);
        Assert.Equal("record " + ActualName + " read cut (cut -c, head)", hole.R.Key);
        Assert.Contains(hole.R.Key, refusal.Reason!);
        Bash(ActualReader, ActualBody + "\nThe remaining record body.");
        ledger = Ledger();
        Assert.True(Assert.Single(ledger.Flags).Discharged);
        Assert.False(ledger.Decide(door).Refuse);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"")]
    [InlineData("'")]
    public void CutRecordNeedsAccountingAtReplyMessageAndBoard(string quote)
    {
        Bash(Reader(quote: quote) + " | head -3");
        var ledger = Ledger();
        Assert.Contains("W1", ledger.Decide(Reply()).Rules);
        Assert.Contains("W1", ledger.Decide(WholeGate.DoorOf("SendMessage", "Continuing.", null, _ => null)).Rules);
        Assert.Contains("W1", ledger.Decide(Close).Rules);
        Assert.Contains("W3", ledger.Decide(Close).Rules);
        Assert.Contains("W3", ledger.Decide(WholeGate.DoorOf("Bash", "takeoff --deliver bundle", null, _ => null)).Rules);
        var hole = Assert.Single(ledger.Flags);
        Assert.Equal("record alpha read cut (head)", hole.R.Key);
        Assert.False(ledger.Decide(Reply("NOT CHECKED: " + hole.R.Key)).Refuse);
        Assert.False(ledger.Decide(Reply()).Refuse);
        Assert.Contains("W3", ledger.Decide(Close).Rules);
        Bash(Reader(quote: quote, verb: "render"));
        Assert.False(Ledger().Decide(Close).Refuse);
    }

    [Fact]
    public void RepeatedCutsKeepOneOpenHoleAndOneWholeReadDischargesIt()
    {
        Bash(Reader() + " | head -3");
        Bash(Reader(quote: "'", verb: "render") + " | cut -c1-20");
        var ledger = Ledger();
        Assert.Single(ledger.Flags);
        Assert.Contains("W3", ledger.Decide(Close).Rules);
        for (var i = 0; i <= WholeGate.Window; i++) Bash("cat unrelated.txt", "unrelated text");
        Bash(Reader() + " | tail -3");
        ledger = Ledger();
        Assert.Single(ledger.Flags);
        Assert.Contains("W3", ledger.Decide(Close).Rules);
        Bash(Reader());
        ledger = Ledger();
        Assert.True(Assert.Single(ledger.Flags).Discharged);
        Assert.False(ledger.Decide(Close).Refuse);
        Bash(Reader() + " | head -3");
        ledger = Ledger();
        Assert.Single(ledger.Flags, f => !f.Discharged);
        Assert.Contains("W3", ledger.Decide(Close).Rules);
    }

    [Fact]
    public void OnlyTheSameRecordReadWholeCanDischargeItsHole()
    {
        Bash(Reader() + " | head -3");
        Bash(Reader("beta"));
        Bash(Reader(lane: "Framework"));
        Bash("cat unrelated.txt", "whole unrelated source");
        Bash(Reader(), "PreToolUse:Bash hook error: denied");
        var ledger = Ledger();
        Assert.Contains("W3", ledger.Decide(Close).Rules);
        Assert.Contains("W3", ledger.Decide(Close with { Text = "OPENED record alpha read cut (head)\n" + Close.Text }).Rules);
        ledger.Add(new WholeEv(100, WholeKind.Call, "Bash", Reader(), null, null, false));
        Assert.Contains("W3", ledger.Decide(Close).Rules);
        Bash(Reader());
        Assert.False(Ledger().Decide(Close).Refuse);
    }

    [Fact]
    public void CutKindsRespectKeptWholeAndExcludeListingsAndUnnamedReaders()
    {
        foreach (var listing in new[] { "kor recall", "kor start", "kor events", "python guard_log.py", "python board_render.py",
            "python kor_brain.py render --lane Operations", "python oq.py -q \"SELECT * FROM oversight.Commitment\"" })
        {
            Bash(listing + " | head -3");
            Assert.Empty(Ledger().Flags);
        }
        Bash(Reader());
        Bash(Reader() + " | head -80");
        Bash(Reader() + " | tail -80");
        // Round 8: N-1 visible lines may hide a trimmed blank Nth (17202), so the kept case needs a line of slack
        Bash(Reader() + " | head -4", "first\nsecond");
        Assert.Empty(Ledger().Flags);
        foreach (var (cut, how) in new[] { ("head -3", "head"), ("tail -3", "tail"), ("cut -c1-20 | head -80", "cut -c") })
        {
            Bash(Reader() + " | " + cut);
            var ledger = Ledger();
            var hole = Assert.Single(ledger.Flags, f => !f.Discharged);
            Assert.Equal("record alpha read cut (" + how + ")", hole.R.Key);
            Bash(Reader());
            Assert.False(Ledger().Decide(Close).Refuse);
        }
    }

    [Fact]
    public void AccountingNamesTheRecordAndDoesNotPretendToOpenIt()
    {
        Bash(Reader() + " | head -3");
        var ledger = Ledger();
        Assert.Contains("W1", ledger.Decide(Reply("NOT OPENED: record beta read cut (head)")).Rules);
        Assert.False(ledger.Decide(Reply("NOT OPENED: record alpha read cut (head)")).Refuse);
        Assert.Contains("W3", ledger.Decide(Close).Rules);
        Bash(Reader() + " | head -3");
        ledger = Ledger();
        Assert.Single(ledger.Flags);
        Bash(Reader());
        ledger = Ledger();
        Assert.True(Assert.Single(ledger.Flags).Discharged);
        Assert.False(ledger.Decide(Reply()).Refuse);
    }

    // ActualBody is filled from a4053fa7 L893; the fixture preserves the returned text verbatim.
    private const string ActualBody = "# reference_weekly_deadlines_email_deltekdeadlinesync_2026_09_17 [reference] - The Monday 05:00 \"Weekly Project Deadlines\" email — which app sends it (IIS DeltekDeadlineSync, NOT FileSync), how to change and deploy it, and the FileSync duplicate disabled 09-17\r\n# \"Weekly Project Deadlines for <pm>\" email — lay of the land (2026-09-17)\r\n\r\n**Sender = `C:\\VIsual Studio Projects\\DeltekProjectDeadlines`**, hosted in IIS on KOR-APP01 as site\r\n**`DeltekDeadlineSync`** (http :8085, pool AlwaysRunning, ApplicationPoolIdentity), physical path\r\n`C:\\inetpub\\Deltek Deadline Calendar Sync`. Two hosted workers: `WeeklyDeadlineEmailWorker`\r\n(Mon 05:00) and the nightly Deltek→calendar sync (20:00). Marked OUT OF SCOPE in the Aug audit\r\n(owner's call), **no git**, secrets (Graph client secret, Deltek PWD) in plain `appsettings.json`.\r\n\r\n- Data = Deltek live over ODBC, SQL in `appsettings.json` → `Sql:WeeklyDeadlinesQuery`. PM key is\r\n  `COALESCE(e.EMail, p.ProjMgr)` → that is why the greeting reads \"Hi kevinw@korstructural.com\"\r\n  (EMMain has FirstName/LastName if Ian wants it fixed). Columns found by name in\r\n  `WeeklyDeadlineDigestService.ReadRowsFromDeltek` (`FindOrdinal`); table in `BuildHtml`.\r\n- **09-17 change (Kevin's ask):** `pn.Name AS ProjectName` via a second PR join pinned to the\r\n  top-level WBS row (`RTRIM(pn.WBS2)='' AND RTRIM(pn.WBS3)=''` — the phase rows carry phase\r\n  names, not the project's); table = Date | Project | **Project Name** | **Stage** | **Remarks**.\r\n  Rendered from the built DLL with live rows and LOOKED AT before deploy.\r\n- **Deploy:** `dotnet publish -c Release` → `bin\\Release\\net8.0\\publish\\` (the FolderProfile's\r\n  `_Publish\\Deltek Calendar Sync` is stale, June; CLI ignores it) → write `app_offline.htm` into the\r\n  live folder → robocopy `/E /XF appsettings.Production.json app_offline.htm /XD logs` → delete\r\n  app_offline (use `[IO.File]::Delete`; the guard blocks `Remove-Item` on that path) → verify DLL\r\n  SHA + `logs\\log-<date>.txt` shows \"WEEKLY DEADLINE EMAIL WORKER STARTED\" + next run, and\r\n  `http://KOR-APP01:8085/Admin/DeadlineSyncUsers` → 200 (`/` is 404 by design). Backup of the\r\n  previous deploy: `C:\\inetpub\\_backup\\Deltek Deadline Calendar Sync-20260917`.\r\n- Latent: deadlines at WBS2/3 level (3,087 rows, 0 since Sep 2026) get the PHASE row's ProjMgr,";
}
