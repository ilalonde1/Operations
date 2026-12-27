using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Board row 1212: a SQL write piped into a cut is refused; reads, uncut writes and header-dropping tails pass.
/// Pure: no database, no files. Does NOT cover: Claude Code applying the deny, or the GuardRefusal row (the CLI's, as for
/// row 1935's guard).
/// </summary>
public sealed class SqlWriteCutGuardTests
{
    [Theory]
    [InlineData("Bash", @"sqlcmd -S KOR-APP01\SQLEXPRESS -t 60 -i db/186_x.sql | tail -5")]                                     // mistake 53's shape
    [InlineData("Bash", "sqlcmd -S h -t 30 -Q \"UPDATE oversight.Commitment SET State='done' WHERE Id=1\" | tail -1")]
    [InlineData("Bash", "sqlcmd -S h -t 30 -Q \"DELETE FROM brain.Memory WHERE Id = 9\" 2>&1 | head -3")]                  // 2>&1 stays in the pipe
    [InlineData("Bash", "cd \"C:/x\" && sqlcmd -S h -t 30 -i a.sql 2>&1 | grep -v Changed | tail -2")]                       // through a filter
    [InlineData("PowerShell", "powershell -File db/tools/Invoke-KorSqlScript.ps1 -Path db/186.sql 2>&1 | Select-Object -Last 3")]
    [InlineData("PowerShell", "Invoke-Sqlcmd -ServerInstance h -InputFile x.sql | Select-Object -First 1")]
    [InlineData("PowerShell", "& .\\db\\tools\\Invoke-KorSqlScript.ps1 -Path db/186.sql | Select-Object -Last 2")]
    [InlineData("Bash", "pwsh -NoProfile -File \"C:/x/db/tools/Invoke-KorSqlScript.ps1\" -Path db/186.sql 2>&1 | tail -3")]
    [InlineData("Bash", "\"C:/Program Files/sqlcmd/sqlcmd.exe\" -S h -t 30 -i a.sql | tail -1")]
    [InlineData("Bash", "sqlcmd -S h -t 30 -Q \"MERGE INTO x USING y ON 1=1 WHEN MATCHED THEN DELETE;\" | grep -m 1 rows")]
    public void AWriteReadThroughACutIsRefused(string tool, string command) =>
        Assert.NotNull(SqlWriteCutGuard.Decide(tool, command));

    [Theory]
    [InlineData("Bash", "sqlcmd -S h -t 30 -i db/186.sql")]                                                                    // whole
    [InlineData("Bash", "sqlcmd -S h -t 30 -Q \"SELECT TOP 5 * FROM oversight.Commitment\" | head -5")]                       // a read
    [InlineData("Bash", "sqlcmd -S h -t 30 -i db/186.sql | tail -n +3")]                                                      // drops a header only
    [InlineData("Bash", "grep -n \"INSERT INTO\" db/186.sql | head")]                                                          // a mention
    [InlineData("Bash", "echo \"sqlcmd -i x.sql | tail -1\"")]                                                                // quoted
    [InlineData("Bash", "sqlcmd -S h -t 30 -i a.sql > out.txt && tail -5 out.txt")]                                          // not a pipe (stated miss)
    [InlineData("Bash", "sqlcmd -S h -t 30 -i a.sql || tail -1 log.txt")]                                                     // || is not a pipe
    [InlineData("Write", "sqlcmd -i x.sql | tail -1")]                                                                        // not a shell tool
    // replay 19 Nov: the 7 real commands the first version refused, all mentions of the script, none a run
    [InlineData("Bash", "cd \"/c/VIsual Studio Projects\" && f=$(ls */tools/Invoke-KorSqlScript.ps1 */db/Invoke-KorSqlScript.ps1 2>/dev/null | head -1); echo \"$f\"")]
    [InlineData("Bash", "cd \"/c/x/db/tools\" && grep -nE \"^\\s*#|param\\(|Credential\" Invoke-KorSqlScript.ps1 | head -40")]
    [InlineData("Bash", "\"C:/KOR-Operations/kor/kor.exe\" record --kind finding --says \"Migration 184 applied via Invoke-KorSqlScript.ps1 with sqlcmd -i\" | tail -1")]
    [InlineData("Bash", "P='(?:sqlcmd|Invoke-Sqlcmd) -i x' && kor check-add --pattern \"$P\" 2>&1 | tail -6")]
    public void ReadsWholeWritesAndMentionsPass(string tool, string command) =>
        Assert.Null(SqlWriteCutGuard.Decide(tool, command));

    [Fact]
    public void TheRefusalNamesTheWriteAndTheCut()
    {
        var r = SqlWriteCutGuard.Decide("Bash", "sqlcmd -S h -t 30 -i db/186.sql | tail -5")!;
        var says = SqlWriteCutGuard.Says(r);
        Assert.Contains("db/186.sql", says);
        Assert.Contains("tail -5", says);
        Assert.Contains("row 1212", says);
    }
}

/// <summary>
/// Board row 9728 (finding #151621): an UPDATE or MERGE of oversight.Commitment, any column, is refused unless it pins its
/// rows by literal Id (Id = N, or Id IN a literal list), through DecideBudget's existing readers (sqlcmd -Q, oq.py -q/-i).
/// Covers: the real 8 Dec 11:14 command and its .sql exactly as written; no WHERE; WHERE on other columns, a variable, a
/// subquery, a range, an OR; a JOIN-only scope (the 12 Dec repair-commit.sql form, ruled a right refusal); MERGE with no
/// literal Id match; a CTE over the board; and the passes: Id = N, Id IN (...), Id = N AND ..., ';'-less scripts, the
/// 12 Dec null-restore.sql as run, insert-only MERGE, INSERT, SELECT, another table.
/// Does NOT cover: a write the hook cannot read (Python SqlClient, a stored procedure, dynamic SQL in sp_executesql), or
/// Claude Code applying the deny. Reflection reads Unpinned so these cases compile and fail at the base commit.
/// </summary>
public sealed class SqlWriteRowPinTests : IDisposable
{
    private readonly string _root = Path.Combine(BudgetStopTests.Repo(), "obj", "row-pin", Guid.NewGuid().ToString("N"));

    public SqlWriteRowPinTests() => Directory.CreateDirectory(_root);

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    private static bool Unpinned(SqlWriteCutGuard.BudgetRefusal? r) =>
        r is not null && r.GetType().GetProperty("Unpinned")?.GetValue(r) is true;

    private SqlWriteCutGuard.BudgetRefusal? Query(string sql, string tool = "Bash") =>
        SqlWriteCutGuard.DecideBudget(tool, "sqlcmd -S h -Q \"" + sql + "\"", _root, _ => false);

    private SqlWriteCutGuard.BudgetRefusal? File(string sql, string tool = "Bash")
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".sql");
        System.IO.File.WriteAllText(path, sql);
        return SqlWriteCutGuard.DecideBudget(tool, "python -I tools/SqlQuery/oq.py -i \"" + path.Replace('\\', '/') + "\"", _root, _ => false);
    }

    // The .sql written at 8 Dec 18:14:29 UTC (11:14 local) in KOR.Drafter session 001237d8 (transcript line 3245, Write)
    // and run at line 3260 (Bash), byte for byte (sha256 c3f79ab6...). Its first UPDATE has no WHERE.
    private const string Note1628 = """
        SET NOCOUNT ON;
        UPDATE KorStandards.oversight.Commitment
        SET Evidence = CONCAT(ISNULL(Evidence, N''), N' || INVENTORY 8 Dec 11:1x (Explore helper for kor-drafter-37, searches recorded in its report): 15 emitters of sheet layout + 5 bridge handlers (newsheet BridgeExec.cs:777, placeview :843/:863, moveviewport :1443, viewportlabel :1492, sheetlayout apply BridgeExec.SheetLayout.cs:199-229). THROUGH sheetlayout (2): Operations MasterPublisher (publish/Save layout); KOR.Drafter Covers CoverProjectSet (a92e4d37, row 9668). NOT through sheetlayout (13): LIVE 8 - (1) Ops SheetComposer.cs:160/189 Compose Sheet Save to master; (5) tools/catalogue/cover_sheets.py:917/975/983 via drafted_set stage_covers; (6) drafted_set.py:1831-1834 stage_annotate plan sheets; (7) drafted_set.py:2791-2819 + fs_place 2611 schedules; (8) drafted_set.py:3223-3294 stage_finish S1/S0.01/3D covers; (10) place_detail.py:195/199 via virtual_drafter place; (11) virtual_drafter.py:3693 moveviewport heal; (13)+(14) CatalogueStages.cs:514/529/672 DetailSlot generator (takeoff standards-generate). BY HAND 2 - (4) Covers CoverRequests.cs refit/prove; (12) CatalogueStages.Place.cs:166/173 takeoff sheet-room place. PROOF 1 - (9) Core Drafting DraftedSet.*.cs (port-proof only). DEAD 1 - (15) tools/plan_to_revit_sheets.py build. Next: repoint each live one to sheetlayout or retire it, each proven by its tests/replay.');
        UPDATE KorStandards.oversight.Commitment SET UpdatedAtUtc = SYSUTCDATETIME() WHERE Id = 1628;
        SELECT Id, State, LEN(Evidence) AS EvidenceLength FROM KorStandards.oversight.Commitment WHERE Id = 1628;

        """;

    [Theory]
    [InlineData("Bash")]
    [InlineData("PowerShell")]
    public void The8DecCommandIsRefused(string tool)
    {
        var path = Path.Combine(_root, "note-1628.sql");
        System.IO.File.WriteAllText(path, Note1628.ReplaceLineEndings("\n"));
        Assert.Equal("c3f79ab6bfbc38e7252309f3f7c2413916e085d01b412051dca77361057339fc",
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.IO.File.ReadAllBytes(path))).ToLowerInvariant());
        var command = "cd \"/c/VIsual Studio Projects/Operations\" && OQ_ENV=KOR_ENGINEERINGTOOLS_STANDARDSDB python -I tools/SqlQuery/oq.py -i \""
                      + path.Replace('\\', '/') + "\" -W -s \"|\" 2>&1 | tail -2";
        var r = SqlWriteCutGuard.DecideBudget(tool, command, _root, _ => true);
        Assert.True(Unpinned(r), "the 8 Dec write must be refused as unpinned: " + r?.Reason);
        Assert.Contains("no WHERE", r!.Reason);
    }

    [Theory]
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'x'")]
    [InlineData("UPDATE KorStandards.oversight.Commitment SET State = 'done'")]
    [InlineData("UPDATE oversight.Commitment SET Evidence = CONCAT(ISNULL(Evidence, N''), N' || note')")]
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'x' WHERE State = 'open'")]
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'x' WHERE Owner = N'Framework'")]
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'x' WHERE Id = @id")]
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'x' WHERE Id IN (SELECT Id FROM #t)")]
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'x' WHERE Id = (SELECT MAX(Id) FROM oversight.Commitment)")]
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'x' WHERE Id > 0")]
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'x' WHERE Id BETWEEN 1 AND 9999")]
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'x' WHERE Id = 9728 OR 1=1")]
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'x' WHERE (Id = 9728 OR State = 'open')")]
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'x' WHERE NOT Id = 9728")]
    [InlineData("UPDATE c SET Evidence = REPLACE(c.Evidence, @s, N'') FROM oversight.Commitment c JOIN #target t ON t.Id = c.Id")]
    [InlineData("UPDATE c SET Evidence = N'x' FROM oversight.Commitment c JOIN #t t ON t.Id = c.Id WHERE t.Id = 9728")]
    [InlineData("UPDATE TOP (1) oversight.Commitment SET State = 'done'")]
    [InlineData("WITH c AS (SELECT * FROM oversight.Commitment WHERE State = 'open') UPDATE c SET Evidence = N'x'")]
    [InlineData("UPDATE oversight.Commitment SET State = 'done' WHERE Id = 9728 UPDATE oversight.Commitment SET State = 'done'")]
    [InlineData("MERGE oversight.Commitment AS c USING #src s ON c.Id = s.Id WHEN MATCHED THEN UPDATE SET Evidence = s.Evidence;")]
    [InlineData("MERGE INTO oversight.Commitment c USING (SELECT 1 AS Id) s ON s.Id = 9728 WHEN MATCHED THEN UPDATE SET State = 'done';")]
    [InlineData("MERGE oversight.Commitment AS c USING #src s ON c.Id = 9728 WHEN MATCHED THEN UPDATE SET State = 'done' WHEN NOT MATCHED BY SOURCE THEN DELETE;")]
    public void AnUnpinnedBoardUpdateIsRefused(string sql)
    {
        foreach (var tool in new[] { "Bash", "PowerShell" })
        {
            Assert.True(Unpinned(Query(sql, tool)), $"{tool} -Q: {sql}");
            Assert.True(Unpinned(File(sql, tool)), $"{tool} oq.py -i: {sql}");
        }
    }

    // The 12 Dec NULL restore (Framework lanes/2026-12-12/board-repair/null-restore.sql, 144 literal Ids) as run.
    private const string NullRestore = """
        SET XACT_ABORT ON;
        BEGIN TRAN;
        UPDATE oversight.Commitment SET Evidence = NULL WHERE Id IN (10,19,48,53,82,94,95,96,133,153,154,155,1200,1202,1243,1251,1557,1563,1568,1572,1573,1579,1580,1581,1582,1583,1584,1585,1588,1589,1590,1591,1592,1593,1594,1595,1597,1600,1602,1605,1608,1609,1610,1614,1615,1616,1617,1623,1624,1625,1626,1630,1632,1633,1634,1635,1636,1637,1639,1640,1643,1644,1645,1647,1649,1652,1653,1795,1809,1962,1986,1987,1988,1990,1991,1993,1996,2037,2038,2041,2046,2051,2052,2057,2071,2078,2080,2088,2094,2097,2098,2099,2101,2110,2122,2123,2124,2127,2128,2130,2136,2145,2166,2242,2245,2247,2257,2318,2443,2445,2462,8515,8517,8519,8527,8532,8533,8609,8958,9001,9104,9278,9473,9588,9639,9641,9642,9644,9645,9648,9649,9650,9651,9652,9653,9654,9655,9656,9658,9659,9660,9661,9662,9668) AND Evidence = N'';
        IF @@ROWCOUNT <> 144 THROW 50001, 'expected 144 rows', 1;
        IF EXISTS (SELECT 1 FROM oversight.Commitment WHERE Evidence = N'') THROW 50002, 'empty evidence left', 1;
        COMMIT;
        SELECT COUNT(*) AS null_evidence FROM oversight.Commitment WHERE Evidence IS NULL;

        """;

    [Theory]
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'x' WHERE Id = 9728")]
    [InlineData("UPDATE KorStandards.oversight.Commitment SET State = 'done', UpdatedAtUtc = SYSUTCDATETIME() WHERE Id=9728")]
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'x' WHERE Id IN (9658, 9659)")]
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'x' WHERE Id = 9728 AND State = 'open'")]
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'x' WHERE State = 'open' AND (Id IN (1, 2, 3))")]
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'x' WHERE oversight.Commitment.Id = 9728")]
    [InlineData("UPDATE c SET Evidence = N'x' FROM oversight.Commitment c WHERE c.Id IN (1,2,3)")]
    [InlineData("UPDATE oversight.Commitment SET Evidence = CASE WHEN Evidence IS NULL THEN N'' ELSE Evidence END WHERE Id = 5")]
    [InlineData("UPDATE oversight.Commitment SET State='done' WHERE Id = 1\nUPDATE oversight.Commitment SET State='done' WHERE Id = 2\nSELECT @@ROWCOUNT")]
    [InlineData("BEGIN TRAN\nUPDATE oversight.Commitment SET State='done' WHERE Id = 1\nIF @@ROWCOUNT <> 1 ROLLBACK ELSE COMMIT")]
    [InlineData("UPDATE oversight.Commitment SET State='done' WHERE Id = 5\nSET @x = 1")]
    [InlineData("MERGE oversight.Commitment AS c USING #src s ON c.Id = 9728 WHEN MATCHED THEN UPDATE SET State = 'done';")]
    [InlineData("MERGE oversight.Commitment AS c USING #src s ON c.Id = s.Id WHEN NOT MATCHED THEN INSERT (What) VALUES (s.What);")]
    [InlineData("MERGE oversight.Commitment AS c USING #src s ON c.Id = 9728 WHEN MATCHED THEN UPDATE SET State = 'done' WHEN NOT MATCHED BY TARGET THEN INSERT (What) VALUES (s.What);")]
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'x' WHERE Id = 5 AND (State = 'a' OR State = 'b')")]
    [InlineData("INSERT INTO oversight.Commitment (What, Budget) VALUES (N'x', N'1 h')")]
    [InlineData("SELECT Id, Evidence FROM oversight.Commitment WHERE State = 'open'")]
    [InlineData("UPDATE brain.Memory SET Says = N'x'")]
    [InlineData("UPDATE #t SET h = c.Evidence FROM #t JOIN oversight.Commitment c ON c.Id = #t.Id")]
    [InlineData("UPDATE oversight.CommitmentWait SET State = 'done' WHERE Row = 9728")]
    [InlineData(NullRestore)]
    public void APinnedBoardUpdateAndOtherSqlPass(string sql)
    {
        foreach (var tool in new[] { "Bash", "PowerShell" })
        {
            Assert.Null(File(sql, tool));
            if (!sql.Contains('\n')) Assert.Null(Query(sql, tool));
        }
    }

    [Fact]
    public void BudgetApprovalStillGovernsAPinnedBudgetWrite()
    {
        const string sql = "UPDATE oversight.Commitment SET Budget = N'2 h' WHERE Id = 9728";
        var refused = Query(sql);
        Assert.NotNull(refused);
        Assert.False(Unpinned(refused));
        Assert.Equal(9728, refused!.Row);
        Assert.Null(SqlWriteCutGuard.DecideBudget("Bash", "sqlcmd -S h -Q \"" + sql + "\"", _root, row => row == 9728));
        // A literal Id list is pinned, but Budget approval is per row: still refused, as before, not as unpinned.
        var list = Query("UPDATE oversight.Commitment SET Budget = N'2 h' WHERE Id IN (9728, 9729)");
        Assert.NotNull(list);
        Assert.False(Unpinned(list));
    }

    [Fact]
    public void TheRefusalNamesTheRuleAndHowToPinTheRow()
    {
        var r = Query("UPDATE oversight.Commitment SET Evidence = N'x' WHERE State = 'open'");
        Assert.True(Unpinned(r));
        var says = SqlWriteCutGuard.SaysBudget(r!);
        Assert.Contains("row 9728", says);
        Assert.Contains("WHERE Id = N", says);
        Assert.Contains("WHERE Id IN (N1, N2, ...)", says);
        Assert.Contains("WHERE State = __literal__", says);
        Assert.DoesNotContain("IAN-APPROVED", says);
    }

    // D9 W9.3 (F3.5): refusal 21463 read an UPDATE..SET inside a LIKE literal as a write. MustAllow is the exact call.
    [Fact]
    public void AnUpdateInsideASqlStringLiteralIsARead()
    {
        Assert.Null(SqlWriteCutGuard.Decide("Bash", "sqlcmd -S \"KOR-APP01\\SQLEXPRESS\" -d KorStandards -E -C -h -1 -W -Q \"SET NOCOUNT ON; SELECT CASE WHEN OBJECT_DEFINITION(OBJECT_ID('detail.SaveProjectSet')) LIKE '%UPDATE detail.ProjectSet SET JobNumber = @JobNumber, Name = @Name%' THEN 'rename-ok' ELSE 'other' END, (SELECT modify_date FROM sys.procedures WHERE object_id=OBJECT_ID('detail.SaveProjectSet')); SELECT COUNT(*) FROM detail.ProjectSet WHERE RetiredAtUtc IS NULL AND Name='Details';\" 2>&1 | head"));
        Assert.Null(SqlWriteCutGuard.Decide("PowerShell", "Invoke-Sqlcmd -ServerInstance h -Query \"SELECT 1 WHERE 'x' LIKE '%DELETE FROM t%'\" | Select-Object -First 1"));
        Assert.Null(SqlWriteCutGuard.Decide("Bash", "sqlcmd -S h -Q \"SELECT 1 -- UPDATE t SET x=1\" | head"));
        // MustRefuse: a real UPDATE (Codex's twin), the EXEC of a literal (the same-class miss the fix would have made), stdin
        Assert.NotNull(SqlWriteCutGuard.Decide("Bash", "sqlcmd -S \"KOR-APP01\\SQLEXPRESS\" -d KorStandards -E -C -h -1 -W -Q \"UPDATE detail.ProjectSet SET Name='Details' WHERE Id=1;\" 2>&1 | head"));
        Assert.NotNull(SqlWriteCutGuard.Decide("Bash", "sqlcmd -Q \"EXEC(N'UPDATE detail.ProjectSet SET Name=N''x'' WHERE Id=1');\" | head"));
        Assert.NotNull(SqlWriteCutGuard.Decide("Bash", "sqlcmd -S h -Q \"EXEC sp_executesql N'DELETE FROM t WHERE Id=1'\" | tail -1"));
        Assert.NotNull(SqlWriteCutGuard.Decide("PowerShell", "Invoke-Sqlcmd -ServerInstance h -Query 'UPDATE t SET x = 1 WHERE Id = 2' | Select-Object -First 1"));
    }
}
