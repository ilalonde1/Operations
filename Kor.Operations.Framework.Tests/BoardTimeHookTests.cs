using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// The board time guard's ORIGIN incidents end to end (lesson #154579: a port must still refuse the incident its rule exists
/// for), each as its real write through the hook verb that now carries it (<c>kor enforce --hook</c>, the live KorStandards inside
/// a rolled-back transaction): (a) 9 Nov 13:33, row 1965 closed with Evidence stamped "9 Nov 13:5x" (mistake #142); (b) 8 Dec
/// 01:29, '8 Dec 01:3x' written to row 9670's Evidence through oq.py -i (#151111). Each is DENIED and logged as ONE
/// oversight.GuardRefusal row, Guard 'board_time'; its correct-stamp twin passes and logs nothing. Also: a SendMessage through
/// kor plan-review --hook (its home) and through kor enforce (the three folders with no plan-review line); --no-log; no
/// hook_event_name = no row (the Python's guard_log rule).
/// DOES NOT COVER: the grammar, the shapes one by one and the judged refusals (BoardTimeGuardTests); the installed kor.exe
/// under the real settings (the coordinator's install).
/// </summary>
[Collection(LiveDb.Name)]
public sealed class BoardTimeHookTests
{
    private const string Session = "zz-test-board-time";

    private const string Row1965 = """cd "C:/VIsual Studio Projects/Operations" && python -I tools/SqlQuery/oq.py -q "USE KorStandards; UPDATE oversight.Commitment SET State=N'done', ClosedAtUtc=SYSDATETIMEOFFSET(), UpdatedAtUtc=SYSDATETIMEOFFSET(), Evidence=N'9 Nov 13:5x step-1 report in chat. PDFs local, sha256 equal (a2103a1f...). E2kShellBuilder.cs:156-158 KOR-DEFAULT-CONCRETE; FirmDefaults.cs:17-24 C30.' WHERE Id=1965 AND What LIKE N'[[]01819-01 step 1]%'; SELECT @@ROWCOUNT n;" """;

    private static string Payload(string tool, object input, bool live = true) => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["hook_event_name"] = live ? "PreToolUse" : null, ["session_id"] = Session, ["cwd"] = Path.GetTempPath(), ["tool_name"] = tool, ["tool_input"] = input,
    });

    /// <summary>The verb's output and the GuardRefusal rows it wrote for this session (rolled back afterwards).</summary>
    private static (string Output, int Logged) Run(string[] args, string payload)
    {
        var log = Path.Combine(Path.GetTempPath(), $"bt-hook-{Guid.NewGuid():N}.log");
        try
        {
            using var db = BrainDb.OpenRolledBack();
            using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
            var output = new StringWriter();
            Assert.Equal(0, Program.Run(args, () => payload, output, new StringWriter(), log, db, board));
            using var c = board.Command($"SELECT COUNT(*) FROM oversight.GuardRefusal WHERE Guard = N'board_time' AND [Session] = N'{Session}'");
            return (output.ToString(), Convert.ToInt32(c.ExecuteScalar()));
        }
        finally { if (File.Exists(log)) File.Delete(log); }
    }

    private static string Reason(string output)
    {
        using var j = JsonDocument.Parse(output);
        Assert.Equal("deny", j.RootElement.GetProperty("hookSpecificOutput").GetProperty("permissionDecision").GetString());
        return j.RootElement.GetProperty("hookSpecificOutput").GetProperty("permissionDecisionReason").GetString()!;
    }

    private static string[] Enforce(string now) => new[] { "enforce", "--module", "Framework", "--hook", "--now", now };

    [Fact]
    public void OriginA_Row1965ClosedAt1333With135xIsDeniedAndLogged()
    {
        var (output, logged) = Run(Enforce("2026-11-09T13:33:22"), Payload("Bash", new { command = Row1965 }));
        Assert.Contains("'9 Nov 13:5x'", Reason(output));
        Assert.Equal(1, logged);
        // the fix as it was written: the time from $NOW, at 13:34
        // D9 rule 3 (Board/BoardClose.cs): that fix names no pointer a machine checks, so the close is refused for that now
        // (logged as board_time, beside W7); with a real commit named it passes
        var noPointer = Row1965.Replace("9 Nov 13:5x step-1 report in chat.", "Step-1 report written in chat, closed $NOW (date).");
        (output, logged) = Run(Enforce("2026-11-09T13:34:22"), Payload("Bash", new { command = noPointer }));
        Assert.StartsWith("BOARD CLOSE PROOF", Reason(output));
        Assert.Equal(1, logged);
        (output, logged) = Run(Enforce("2026-11-09T13:34:22"), Payload("Bash", new { command = noPointer.Replace("closed $NOW (date).", "closed $NOW (date); Operations develop bf22e5c23.") }));
        Assert.DoesNotContain("\"deny\"", output);
        Assert.Equal(0, logged);
    }

    [Fact]
    public void OriginB_8Dec0129_013xThroughOqDashIIsDeniedAndLogged()
    {
        var dir = Directory.CreateTempSubdirectory("bt-9670-").FullName;
        try
        {
            const string sql = "SET NOCOUNT ON;\nUPDATE KorStandards.oversight.Commitment\nSET Evidence = N'8 Dec {0} (lead a2ba61d5, Ian overnight authority #151104). BUILT: bridge sheetlayout KOR.Drafter fs01 fd687d00 = 1.0.77'\nWHERE Id = 9670;\n";
            var bad = Path.Combine(dir, "row-9670-evidence.sql");
            var ok = Path.Combine(dir, "row-9670-evidence-ok.sql");
            File.WriteAllText(bad, string.Format(sql, "01:3x"));
            File.WriteAllText(ok, string.Format(sql, "01:2x"));
            var cmd = """cd "/c/VIsual Studio Projects/Operations" && python -I tools/SqlQuery/oq.py --wide -i "{0}" 2>&1""";
            var (output, logged) = Run(Enforce("2026-12-08T01:29:09"), Payload("Bash", new { command = string.Format(cmd, bad.Replace('\\', '/')) }));
            Assert.Contains("'8 Dec 01:3x'", Reason(output));
            Assert.Equal(1, logged);
            (output, logged) = Run(Enforce("2026-12-08T01:29:09"), Payload("Bash", new { command = string.Format(cmd, ok.Replace('\\', '/')) }));
            Assert.DoesNotContain("\"deny\"", output);
            Assert.Equal(0, logged);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ASendMessageIsJudgedInPlanReviewAndInEnforce()
    {
        var msg = Payload("SendMessage", new { to = "lead", message = "step 2 done 02:19" });
        var (output, logged) = Run(new[] { "plan-review", "--hook", "--only", "board-time", "--now", "2026-10-27T02:12:00" }, msg);
        Assert.Contains("'02:19'", Reason(output));
        Assert.Equal(1, logged);
        (output, logged) = Run(Enforce("2026-10-27T02:12:00"), msg);   // the three folders with no kor plan-review line
        Assert.Contains("'02:19'", Reason(output));
        Assert.Equal(1, logged);
        (output, _) = Run(new[] { "plan-review", "--hook", "--only", "board-time", "--now", "2026-10-27T02:30:00" }, msg);
        Assert.Equal("", output);
    }

    [Fact]
    public void NoLogAndNoHookEventWriteNoRow()
    {
        var (output, logged) = Run(Enforce("2026-11-09T13:33:22").Append("--no-log").ToArray(), Payload("Bash", new { command = Row1965 }));
        Assert.Contains("13:5x", Reason(output));
        Assert.Equal(0, logged);
        (output, logged) = Run(Enforce("2026-11-09T13:33:22"), Payload("Bash", new { command = Row1965 }, live: false));
        Assert.Contains("13:5x", Reason(output));
        Assert.Equal(0, logged);
    }

    [Fact]
    public void AHandoverEditThroughEnforceIsDeniedWithFileAndText()
    {
        var input = new { file_path = "C:/x/docs/HANDOVER.md", old_string = "a\n", new_string = "a\n- UPDATE 8 Dec 23:5x done\n" };
        var (output, logged) = Run(Enforce("2026-12-08T18:30:57"), Payload("Edit", input));
        Assert.Contains("'8 Dec 23:5x'", Reason(output));
        Assert.Equal(1, logged);
    }
}
