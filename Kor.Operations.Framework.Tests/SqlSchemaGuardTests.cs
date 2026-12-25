using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): Operations tools/claude_sql_schema_guard.py ported to kor enforce (<see cref="SqlSchemaGuard"/>),
/// narrowed to SQL that actually runs (#154294). COVERS: the Python's own 7 cases (claude_sql_schema_guard_test.py); the ORIGIN
/// incident (2026-10-08: NEWID() into opportunities.JobTriggerRequests' bigint IDENTITY) refused through the hook and logged as
/// ONE oversight.GuardRefusal row, Guard 'sql_schema' (none under --no-log, none without hook_event_name); each of the 18
/// sql_schema refusals since 21 Nov as a faithful short command (17 judged wrong allow; #10686, unjudged, a real oq.py write,
/// still refuses); the narrowing (heredoc bodies, grep patterns, messages, python heredocs never judged); the widening (an
/// oq.py -i body is read) and what counts as inspection (a prior command, an -i file's text on disk or as the transcript wrote
/// it, the parent's transcript for a helper, a CREATE earlier in the script); the cannot-know allows (no transcript, a cut
/// transcript, an input the same command writes); --only as a comma list. Row 10355 (SELECTs naming columns): the exact 17 Dec
/// command of session 43ffaf60 refused (three tables, Ian's words), allowed after an INFORMATION_SCHEMA.COLUMNS read of its
/// tables (one read table leaves the other two refused), both ways through the hook; SELECT * / COUNT(*) / sys.* /
/// INFORMATION_SCHEMA.* / temp / unqualified / text allowed; SELECT * WHERE Id = N judged; an inspected table allowed (in the
/// command, earlier, in the parent); statements judged apart, a DELETE target kept a write.
/// DOES NOT COVER: the replay against the real transcripts (lanes/2026-12-14/sql-schema-port); the installed kor.exe.
/// SAME-CLASS MISS (documented in the guard): oqwide.py -q "UPDATE ..." is not read (#17105).
/// </summary>
[Collection(LiveDb.Name)]
public sealed class SqlSchemaGuardTests : IDisposable
{
    private const string Session = "zz-test-sql-schema";
    private readonly string _dir = Directory.CreateTempSubdirectory("sql-schema-").FullName.Replace('\\', '/');
    private int _n;

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private const string Oq = "python -I \"C:/VIsual Studio Projects/Operations/tools/SqlQuery/oq.py\"";
    private const string Inspect = Oq + " -Q \"SELECT c.name FROM sys.columns c JOIN sys.tables t ON t.object_id=c.object_id WHERE t.name='JobTriggerRequests';\"";
    private const string Write = Oq + " -Q \"INSERT INTO opportunities.JobTriggerRequests (JobName, Status) VALUES (N'DataHealthAuditJob', N'Pending');\"";
    private const string Origin = "sqlcmd -S \"KOR-APP01\\SQLEXPRESS\" -d KorOpportunitiesDb -t 30 -Q \"INSERT INTO opportunities.JobTriggerRequests (Id, JobName, Status) VALUES (NEWID(), N'DataHealthAuditJob', N'Pending');\"";

    /// <summary>A main transcript holding these calls (an empty one when none).</summary>
    private string Transcript(params (string Tool, object Input)[] calls)
    {
        var path = $"{_dir}/projects/p{++_n}/{Session}.jsonl";
        if (calls.Length > 0) return CommitScopeGuardTests.WriteCalls(path, calls);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    private static (string, object) Bash(string command) => ("Bash", new { command });

    private SqlSchemaGuard.Refusal? Judge(string command, string? transcript = null, string? agent = null, string tool = "Bash") =>
        SqlSchemaGuard.Decide(new SqlSchemaGuard.Call(command, tool, _dir, transcript ?? Transcript(), Session, agent));

    private string File_(string name, string text)
    {
        var path = $"{_dir}/{name}";
        File.WriteAllText(path, text);
        return path;
    }

    // ---- the Python's own cases ---------------------------------------------------------------------------------------------

    [Fact]
    public void Python_AWriteToAnUninspectedTableIsDenied_AndTheReasonNamesTheTable()
    {
        var r = Judge(Write);
        Assert.NotNull(r);
        Assert.Contains("opportunities.jobtriggerrequests", r!.Reason.ToLowerInvariant());
        Assert.StartsWith("SCHEMA NOT CHECKED", r.Rule);
    }

    [Fact]
    public void Python_TheSameWriteAfterInspectingItsColumnsIsAllowed() => Assert.Null(Judge(Write, Transcript(Bash(Inspect))));

    [Fact]
    public void Python_InspectAndWriteInOneCommandIsAllowed() => Assert.Null(Judge(Inspect + " && " + Write));

    [Theory]
    [InlineData(Oq + " -Q \"SELECT * FROM opportunities.Opportunities;\"")]                         // a plain SELECT
    [InlineData(Oq + " -Q \"SELECT * INTO #g FROM x; INSERT INTO #g VALUES (1);\"")]                // a temp table
    [InlineData("git status")]                                                                      // not SQL
    [InlineData(Oq + " -i Kor.Opportunities.Data/Schema/331_Something.sql")]                         // an -i file not there
    [InlineData(Oq + " -Q \"INSERT INTO JobTriggerRequests (JobName) VALUES (N'x');\"")]             // unqualified
    [InlineData(Oq + " -Q \"SELECT N'INSERT INTO opportunities.JobTriggerRequests' AS said;\"")]     // DML words in a string
    public void Python_ThesePass(string command) => Assert.Null(Judge(command));

    // ---- the origin incident ------------------------------------------------------------------------------------------------

    [Fact]
    public void Origin_NewIdIntoTheBigintIdentity_IsRefused_InBothShells()
    {
        Assert.NotNull(Judge(Origin));
        Assert.NotNull(Judge("Invoke-Sqlcmd -ServerInstance x -QueryTimeout 30 -Query \"INSERT INTO opportunities.JobTriggerRequests (Id) VALUES (NEWID())\"", tool: "PowerShell"));
    }

    // ---- every sql_schema refusal since 21 Nov (oversight.GuardRefusal), as a faithful short command -------------------------

    public static TheoryData<int, string> JudgedWrong => new()
    {
        { 11720, "grep -n -A4 \"UPDATE dbo.WorkloadMeetingProjects\" \"/c/VIsual Studio Projects/Operations/Kor.Operations.Data/SqlWorkloadMeetingStore.cs\"" },
        { 12435, "L=\"//KOR-APP01/C$/ProgramData/KorOperations/FileSync/logs/filesync-20261129.log\"; awk '$2 >= \"16:49:20\"' \"$L\" | grep -c \"INSERT INTO opportunities.IngestionTriggers\"" },
        { 12492, "cd \"C:/VIsual Studio Projects/Operations\" && python - <<'EOF'\nimport io\ns = open('x.cs').read().replace(\"UPDATE dbo.BdStaff SET Name\", \"UPDATE dbo.BdStaff SET FullName\")\nEOF" },
        { 12517, "grep -n \"CopyForward\\|INSERT INTO dbo.WorkloadMeetingProjects\" Kor.Operations.Data/SqlWorkloadMeetingStore.cs | cut -c1-200" },
        { 12525, "git rm -r -q Jobs/WeeklyPmDeadlines && cat > \"$TEMP/edit2445.py\" <<'PYEOF'\nsub('x.cs', [(\"DELETE FROM dbo.WeeklyPmDeadlines WHERE Id = @id\", \"\")])\nPYEOF\npython \"$TEMP/edit2445.py\"" },
        { 12737, "mkdir -p \"$S/live\" && cat > \"$S/live/a.json\" <<'EOF'\n{\"tool_input\":{\"command\":\"sqlcmd -S x -i C:/no-such-file.sql -Q \\\"UPDATE oversight.Commitment SET Budget = 1 WHERE Id = 5\\\"\"}}\nEOF" },
        { 15398, "cd \"$S\" && python -I -X utf8 -c \"import json; rows = json.load(open('open_rows.json')); print(rows[2136]['What'], 'KOR.Drafter')\"" },
        { 15418, "cat > \"$S/s_vd1_write.py\" <<'EOF'\nD = {1999: dict(evidence='MERGE RuleSettings.cs into the sheet', note='UPDATE KOR.Drafter row')}\nEOF" },
        { 15647, "cd \"C:/VIsual Studio Projects/Framework/tools\"; python -I - <<'EOF'\nimport kor_review as kr\nsql = (\"SET NOCOUNT ON; UPDATE oversight.Commitment SET Evidence = CONCAT(Evidence, N'x') WHERE Id = 1;\")\nkr.run(sql)\nEOF" },
        { 16379, "cd \"$S\" && cat > msg-vd-push.txt <<'EOF'\n2. Bridge gate: MERGE KOR.Drafter-bridge-gate 97317b64 into the pushed line - no rebase\nEOF" },
        { 16380, "cd \"$S\" && sed -i 's|^2. Bridge gate: MERGE KOR.Drafter-bridge-gate 97317b64 into the pushed line|2. Bridge gate: git merge 97317b64|' msg-vd-push.txt && grep -n \"^2\\.\" msg-vd-push.txt" },
        { 16525, "cd \"/c/VIsual Studio Projects/KOR.Drafter/db\" && grep -n -E \"CREATE (OR ALTER )?PROCEDURE|GRANT|INSERT INTO detail.GovernanceLog|@Actor\" 102_ADrawingBecomesAStandardDetail.sql | head -30" },
        { 16630, "cd \"C:/VIsual Studio Projects/KOR.Drafter\" && sed -n 80,140p db/204_*.sql | grep -n \"SettingUnits\\|INSERT INTO analysis.Ruling\"" },
        { 17105, "cd \"/c/VIsual Studio Projects/Operations/tools/SqlQuery\" && python -I oqwide.py -q \"UPDATE oversight.Commitment SET Evidence = CONCAT(Evidence, NCHAR(10), N'NARROWED') WHERE Id = 9657\"" },
        { 17334, "git add Kor.Operations.Framework.Cli/Program.Enforce.cs && git commit -q -F - <<'EOF'\nRow 9728: a board UPDATE oversight.Commitment SET Evidence must pin its row by literal Id\nEOF" },
        { 18441, "cd \"/c/VIsual Studio Projects/Framework\" && J(){ python -I tools/guard_log.py judge \"$1\" \"$2\" --by judge14 --note \"$3\" 2>&1 | tail -1; } J 16630 wrong \"sql_schema: 'INSERT INTO analysis.Ruling' was a grep pattern over a migration file\"" },
    };

    [Theory]
    [MemberData(nameof(JudgedWrong))]
    public void EveryJudgedWrongRefusalNowPasses(int refusal, string command) => Assert.True(Judge(command) is null, $"#{refusal} is refused again");

    [Fact]
    public void JudgedWrong14614_AProbeTheSameCommandWritesThenRuns_Passes()
    {
        // the disk copy is stale (an uninspected insert): it is not what will run, so it is not judged
        var file = File_("probe193.sql", "INSERT INTO brain.TestBaseline (A) VALUES (1);");
        var command = $"cat > \"{file}\" <<'EOF'\nUSE KorStandards;\nBEGIN TRAN;\nINSERT INTO brain.TestBaseline (Sha) VALUES (N'x');\nROLLBACK;\nEOF\n{Oq} -i \"{file}\"";
        Assert.Null(Judge(command));
    }

    [Fact]
    public void Unjudged10686_ARealOqWriteToTheBoard_StillRefuses_UntilTheBoardIsInspected()
    {
        const string probe = Oq + " -q \"SET NOCOUNT ON; UPDATE KorStandards.oversight.Commitment SET Evidence = N'probe closed 22 Nov 23:59' WHERE Id = -1; SELECT @@ROWCOUNT AS updated\"";
        var r = Judge(probe);
        Assert.NotNull(r);
        Assert.Equal(new[] { "oversight.Commitment" }, r!.Tables);   // db.schema.table read as schema.table (the Python read KorStandards.oversight)
        Assert.Null(Judge(probe, Transcript(Bash(Oq + " -q \"SELECT name FROM sys.columns WHERE object_id = OBJECT_ID('oversight.Commitment')\""))));
    }

    [Fact]
    public void Review5334_AScriptTheCommandRuns_AndTopWrites_AreJudged()
    {
        var script = File_("apply.sh", "sqlcmd -S x -t 30 -Q \"INSERT INTO opportunities.JobTriggerRequests (JobName) VALUES (N'x')\"\n");
        Assert.NotNull(Judge($"bash \"{script}\""));
        Assert.NotNull(Judge(Oq + " -Q \"UPDATE TOP (5) opportunities.JobTriggerRequests SET Status = N'x'\""));
        Assert.NotNull(Judge(Oq + " -Q \"DELETE TOP (5) FROM opportunities.JobTriggerRequests\""));
    }

    // ---- the narrowing and the widening -------------------------------------------------------------------------------------

    [Fact]
    public void AHeredocWritingASqlFileThatNamesTheTable_Passes() =>
        Assert.Null(Judge($"cat > \"{_dir}/later.sql\" <<'EOF'\nINSERT INTO opportunities.JobTriggerRequests (JobName) VALUES (N'x');\nEOF"));

    [Fact]
    public void AnOqInputFileWhoseBodyInsertsIntoAnUninspectedTable_IsRefused_AndPassesAfterASysColumnsRead()
    {
        var file = File_("insert.sql", "USE KorOpportunitiesDb;\nINSERT INTO opportunities.JobTriggerRequests (JobName) VALUES (N'x');\n");
        var command = $"{Oq} -i \"{file}\"";
        Assert.Equal(new[] { "opportunities.JobTriggerRequests" }, Judge(command)!.Tables);
        Assert.Null(Judge(command, Transcript(Bash(Inspect))));
    }

    [Fact]
    public void AnInspectionRunFromAnInputFile_Counts_OnDiskOrAsTheTranscriptWroteIt()
    {
        var insert = $"{Oq} -i \"{File_("insert2.sql", "INSERT INTO opportunities.JobTriggerRequests (JobName) VALUES (N'x');")}\"";
        var onDisk = File_("look.sql", "SELECT c.name FROM sys.columns c WHERE c.object_id = OBJECT_ID(N'opportunities.JobTriggerRequests');");
        Assert.Null(Judge(insert, Transcript(Bash($"{Oq} -i \"{onDisk}\""))));
        var gone = $"{_dir}/look-gone.sql";   // written by the session, since deleted
        Assert.Null(Judge(insert, Transcript(("Write", new { file_path = gone, content = "SELECT name FROM sys.columns WHERE object_id = OBJECT_ID('opportunities.JobTriggerRequests')" }),
                                             Bash($"{Oq} -i \"{gone}\""))));
        Assert.NotNull(Judge(insert, Transcript(Bash($"{Oq} -i \"{_dir}/never-written.sql\""))));
    }

    [Fact]
    public void ATableCreatedEarlierInTheSameScript_Passes_OneCreatedLater_DoesNot()
    {
        Assert.Null(Judge($"{Oq} -i \"{File_("made.sql", "CREATE TABLE scratch.Made (A int);\nINSERT INTO scratch.Made (A) VALUES (1);")}\""));
        Assert.NotNull(Judge($"{Oq} -i \"{File_("late.sql", "INSERT INTO scratch.Late (A) VALUES (1);\nCREATE TABLE scratch.Late (A int);")}\""));
    }

    [Fact]
    public void AHelpersWrite_CountsItsParentsInspection()
    {
        var main = Transcript(Bash(Inspect));
        var own = CommitScopeGuardTests.WriteCalls($"{Path.ChangeExtension(main, null)}/subagents/agent-h1.jsonl", new[] { Bash("git status") });
        Assert.True(File.Exists(own));
        Assert.Null(Judge(Write, main, agent: "h1"));
        var bare = Transcript(Bash("git status"));
        CommitScopeGuardTests.WriteCalls($"{Path.ChangeExtension(bare, null)}/subagents/agent-h2.jsonl", new[] { Bash("git status") });
        Assert.NotNull(Judge(Write, bare, agent: "h2"));
    }

    [Fact]
    public void NoTranscript_OrACutOne_OrAnUnreadableInput_Passes()
    {
        Assert.Null(SqlSchemaGuard.Decide(new SqlSchemaGuard.Call(Write, "Bash", _dir, null, Session, null)));
        Assert.Null(SqlSchemaGuard.Decide(new SqlSchemaGuard.Call(Write, "Bash", _dir, $"{_dir}/no-such.jsonl", Session, null)));
        var cut = Transcript(Bash("git status"));
        using (var f = new FileStream(cut, FileMode.Append)) f.SetLength(Stall.StallTranscript.TailBytes + 1024);
        Assert.Null(Judge(Write, cut));
        Assert.Null(Judge(Oq + " -q $SQL"));
    }

    // ---- through the hook ---------------------------------------------------------------------------------------------------

    private static string Payload(string command, string cwd, string transcript, bool live = true, string tool = "Bash") =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["hook_event_name"] = live ? "PreToolUse" : null, ["session_id"] = Session, ["cwd"] = cwd, ["transcript_path"] = transcript,
            ["tool_use_id"] = "now", ["tool_name"] = tool, ["tool_input"] = new { command },
        });

    private (string Output, int Logged) Run(string payload, params string[] extra)
    {
        var log = Path.Combine(_dir, $"hook-{Guid.NewGuid():N}.log");
        using var db = BrainDb.OpenRolledBack();
        using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var output = new StringWriter();
        var args = new[] { "enforce", "--module", "Framework", "--hook" }.Concat(extra).ToArray();
        Assert.Equal(0, Program.Run(args, () => payload, output, new StringWriter(), log, db, board));
        using var c = board.Command($"SELECT COUNT(*) FROM oversight.GuardRefusal WHERE Guard = N'sql_schema' AND [Session] = N'{Session}'");
        return (output.ToString(), Convert.ToInt32(c.ExecuteScalar()));
    }

    private static string Reason(string output)
    {
        using var j = JsonDocument.Parse(output);
        Assert.Equal("deny", j.RootElement.GetProperty("hookSpecificOutput").GetProperty("permissionDecision").GetString());
        return j.RootElement.GetProperty("hookSpecificOutput").GetProperty("permissionDecisionReason").GetString()!;
    }

    [Theory]
    [InlineData("sql-schema")]
    [InlineData("bash,sql-schema")]
    [InlineData(null)]
    public void Origin_ThroughTheHook_IsDeniedAndLoggedOnce(string? only)
    {
        var extra = only is null ? Array.Empty<string>() : new[] { "--only", only };
        var (output, logged) = Run(Payload(only is null ? Write : Origin, _dir, Transcript()), extra);
        Assert.StartsWith("SCHEMA NOT CHECKED", Reason(output));
        Assert.Equal(1, logged);
    }

    [Fact]
    public void NoLog_AndNoHookEvent_WriteNoRow_AndOnlyBashDoesNotRunIt()
    {
        var (output, logged) = Run(Payload(Origin, _dir, Transcript()), "--only", "sql-schema", "--no-log");
        Assert.StartsWith("SCHEMA NOT CHECKED", Reason(output));
        Assert.Equal(0, logged);
        (output, logged) = Run(Payload(Origin, _dir, Transcript(), live: false), "--only", "sql-schema");
        Assert.StartsWith("SCHEMA NOT CHECKED", Reason(output));
        Assert.Equal(0, logged);
        (output, logged) = Run(Payload(Origin, _dir, Transcript()), "--only", "bash");
        Assert.DoesNotContain("SCHEMA NOT CHECKED", output);
        Assert.Equal(0, logged);
    }

    [Fact]
    public void TheInspectedWrite_ThroughTheHook_PassesAndLogsNothing()
    {
        var (output, logged) = Run(Payload(Origin, _dir, Transcript(Bash(Inspect))), "--only", "bash,sql-schema");
        Assert.DoesNotContain("\"deny\"", output);
        Assert.Equal(0, logged);
    }

    // ---- row 10355: a SELECT naming columns of a table nobody inspected (Ian 17 Dec: "YOU FUCKING GUESSED THE COLUMN NAMES") --

    /// <summary>The exact command of 17 Dec, session 43ffaf60 (transcript line 1962, 17 Dec 19:31 UTC; byte-identical, checked): the lead's sqlcmd SELECT with CreatedUtc /
    /// SentUtc copied from C# parameter names; SQL answered Msg 207.</summary>
    private const string Guessed17Dec = """A="/c/VIsual Studio Projects/Redirector/Kor.Transmittals.Redirector/appsettings.json"; CS=$(grep -oP '"KorTransmittalsDb"\s*:\s*"\K[^"]+' "$A"); PW=$(echo "$CS" | grep -oP 'Password=\K[^;]+'); sqlcmd -S "KOR-APP01\SQLEXPRESS" -d KorTransmittals -U transmittals_app -P "$PW" -t 30 -W -s "|" -Q "SET NOCOUNT ON; SELECT TOP 3 t.Id, t.Type, t.CreatedUtc, t.SentUtc FROM dbo.Transmittals t WHERE t.CreatedUtc > DATEADD(hour,-1,SYSUTCDATETIME()) ORDER BY t.CreatedUtc DESC; SELECT TOP 5 r.LinkId, LEFT(r.TargetUrl,60) AS Target FROM dbo.RedirectTargets r JOIN dbo.Transmittals t ON t.Id=r.TransmittalId WHERE t.CreatedUtc > DATEADD(hour,-1,SYSUTCDATETIME()); SELECT TOP 5 c.ClickedAt, c.LinkId FROM dbo.ClickEvents c WHERE c.ClickedAt > DATEADD(hour,-1,SYSUTCDATETIME()) ORDER BY c.ClickedAt DESC" 2>&1 | head -30""";

    private const string Sqlcmd = "sqlcmd -S \"KOR-APP01\\SQLEXPRESS\" -d KorTransmittals -t 30 -W -Q ";

    private static string InformationSchema(params string[] tables) =>
        Sqlcmd + "\"SELECT TABLE_NAME, COLUMN_NAME, DATA_TYPE FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME IN (" +
        string.Join(", ", tables.Select(t => $"'{t}'")) + ") ORDER BY TABLE_NAME, ORDINAL_POSITION\"";

    [Fact]
    public void Row10355_The17DecGuessedSelect_IsRefused_NamingItsThreeTables_AndIansWords()
    {
        var r = Judge(Guessed17Dec);
        Assert.NotNull(r);
        Assert.Equal(new[] { "dbo.ClickEvents", "dbo.RedirectTargets", "dbo.Transmittals" }, r!.Tables);
        Assert.StartsWith("SCHEMA NOT CHECKED: this SELECT names columns of dbo.ClickEvents, dbo.RedirectTargets, dbo.Transmittals", r.Rule);
        Assert.Contains("board row 10355", r.Reason);
        Assert.Contains("YOU FUCKING GUESSED THE COLUMN NAMES", r.Reason);
        Assert.Contains("sys.columns", r.Reason);
    }

    [Fact]
    public void Row10355_The17DecSelect_AfterAnInformationSchemaRead_IsAllowed_AndOnlyTheTablesRead_Count()
    {
        Assert.Null(Judge(Guessed17Dec, Transcript(Bash(InformationSchema("Transmittals", "RedirectTargets", "ClickEvents")))));
        var partly = Judge(Guessed17Dec, Transcript(Bash(InformationSchema("Transmittals"))));
        Assert.Equal(new[] { "dbo.ClickEvents", "dbo.RedirectTargets" }, partly!.Tables);
        Assert.Null(Judge(InformationSchema("Transmittals", "RedirectTargets", "ClickEvents") + " && " + Guessed17Dec));   // in one command
    }

    [Fact]
    public void Row10355_The17DecSelect_ThroughTheHook_IsDenied_AndAllowedAfterTheRead()
    {
        var (output, logged) = Run(Payload(Guessed17Dec, _dir, Transcript()), "--only", "sql-schema", "--no-log");
        Assert.StartsWith("SCHEMA NOT CHECKED: this SELECT names columns", Reason(output));
        Assert.Equal(0, logged);
        (output, logged) = Run(Payload(Guessed17Dec, _dir, Transcript(Bash(InformationSchema("Transmittals", "RedirectTargets", "ClickEvents")))), "--only", "sql-schema");
        Assert.DoesNotContain("\"deny\"", output);
        Assert.Equal(0, logged);
    }

    [Theory]
    [InlineData(Oq + " -q \"SELECT * FROM KorStandards.oversight.Commitment\"")]                              // SELECT *
    [InlineData(Oq + " -q \"SELECT TOP 5 * FROM oversight.Commitment c WITH (NOLOCK)\"")]                      // TOP, alias, hint
    [InlineData(Oq + " -q \"SET NOCOUNT ON; SELECT COUNT(*) AS n FROM oversight.Commitment;\"")]               // COUNT(*)
    [InlineData(Oq + " -q \"SELECT c.name FROM sys.columns c JOIN sys.tables t ON t.object_id = c.object_id WHERE t.name = 'Commitment'\"")]   // sys.columns
    [InlineData(Oq + " -q \"SELECT COLUMN_NAME FROM KorStandards.INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'Commitment'\"")]             // INFORMATION_SCHEMA
    [InlineData(Oq + " -q \"SELECT name, create_date FROM sys.tables WHERE schema_id = 1\"")]                  // any sys.* read
    [InlineData(Oq + " -q \"SELECT Id, What INTO #t FROM #board WHERE Id > 5\"")]                              // temp tables
    [InlineData(Oq + " -q \"SELECT Id, What FROM Commitment WHERE Id = 5\"")]                                  // unqualified
    [InlineData(Oq + " -q \"SELECT DB_NAME() AS db, SYSUTCDATETIME() AS now, @@VERSION AS v\"")]               // no table
    [InlineData(Oq + " -q \"SELECT N'SELECT What FROM oversight.Commitment WHERE Id = 1' AS said\"")]         // SQL in a string
    [InlineData("cat > \"$S/q.sql\" <<'EOF'\nSELECT What, DoneWhen FROM oversight.Commitment WHERE Id = 10355;\nEOF")]   // a heredoc to a file
    [InlineData("git commit -q -m \"Row 10355: SELECT What FROM oversight.Commitment WHERE Id = 1 is judged\"")]          // a commit message
    [InlineData("python -I tools/kor_task.py done 10355 --says \"SELECT What FROM oversight.Commitment WHERE Id = 1\"")]  // a --says
    public void Row10355_TheseSelectsPass(string command) => Assert.Null(Judge(command));

    [Fact]
    public void Row10355_SelectStarWithAWhere_NamesAColumn_AndIsJudgedLikeAnyOther()
    {
        const string star = Oq + " -q \"SELECT * FROM KorStandards.oversight.Commitment WHERE Id = 10355\"";
        Assert.Equal(new[] { "oversight.Commitment" }, Judge(star)!.Tables);
        Assert.Equal(new[] { "oversight.Commitment" }, Judge(Oq + " -q \"SELECT * FROM oversight.Commitment ORDER BY Id DESC\"")!.Tables);
        Assert.Null(Judge(star, Transcript(Bash(Oq + " -q \"SELECT name FROM sys.columns WHERE object_id = OBJECT_ID('oversight.Commitment')\""))));
    }

    [Fact]
    public void Row10355_AColumnNamingSelectOnAnInspectedTable_IsAllowed_InTheCommand_EarlierOrInTheParent()
    {
        const string look = Oq + " -q \"SELECT name FROM sys.columns WHERE object_id = OBJECT_ID('oversight.Commitment')\"";
        const string select = Oq + " -q \"SELECT What, DoneWhen, Budget FROM KorStandards.oversight.Commitment WHERE Id = 10355\"";
        Assert.NotNull(Judge(select));
        Assert.Null(Judge(look + " && " + select));
        Assert.Null(Judge(select, Transcript(Bash(look))));
        var main = Transcript(Bash(look));
        CommitScopeGuardTests.WriteCalls($"{Path.ChangeExtension(main, null)}/subagents/agent-s1.jsonl", new[] { Bash("git status") });
        Assert.Null(Judge(select, main, agent: "s1"));
        var file = File_("select.sql", "SELECT What FROM oversight.Commitment c JOIN oversight.Review r ON r.Commitment = c.Id;");
        Assert.Equal(new[] { "oversight.Commitment", "oversight.Review" }, Judge($"{Oq} -i \"{file}\"")!.Tables);   // an -i file is read
    }

    [Fact]
    public void Row10355_StatementsAreJudgedApart_AndWritesKeepTheirOwnRefusal()
    {
        // a bare SELECT * then a column-naming one, no ';' between: only the second table is named
        Assert.Equal(new[] { "oversight.Review" },
            Judge(Oq + " -q \"SELECT * FROM oversight.Commitment SELECT Verdict FROM oversight.Review WHERE Id = 1\"")!.Tables);
        // a UNION is one statement
        Assert.Equal(new[] { "oversight.Commitment", "oversight.Review" },
            Judge(Oq + " -q \"SELECT * FROM oversight.Commitment UNION ALL SELECT Id FROM oversight.Review\"")!.Tables);
        // a DELETE's own target is a write (the write refusal), the subquery's table a read
        var r = Judge(Oq + " -q \"DELETE FROM scratch.Old WHERE Id IN (SELECT Id FROM scratch.Kept WHERE Gone = 1)\"");
        Assert.Equal(new[] { "scratch.Old", "scratch.Kept" }, r!.Tables);
        Assert.StartsWith("SCHEMA NOT CHECKED: this writes to scratch.Old", r.Rule);
        Assert.Contains("this SELECT names columns of scratch.Kept", r.Reason);
        // INSERT ... SELECT * names no column of its source
        Assert.Equal(new[] { "scratch.Copy" }, Judge(Oq + " -q \"INSERT INTO scratch.Copy SELECT * FROM scratch.Source\"")!.Tables);
    }
}
