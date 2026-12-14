using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// The promise check's ORIGIN incidents (IAN'S PLAN step 6, row 9657; the lesson of #154579: a port that narrows must still
/// refuse the incident each rule was written for), each as its real reply through the whole Stop verb (<c>kor context --hook</c>,
/// a transcript file, the live KorStandards inside a rolled-back transaction). Each must be BLOCKED and logged as one
/// oversight.GuardRefusal row, Guard 'promise'; the retry (stop_hook_active) is let through. This file uses only what existed
/// before the port (Program.Run, BrainDb), so it compiles at base 95bbc91c - where the three blocks fail (red first).
/// DOES NOT COVER: the rules one by one and the judged refusals (PromiseGuardTests), the replay (kor context --replay
/// rows.tsv --guard promise, by hand).
/// </summary>
[Collection(LiveDb.Name)]
public sealed class PromiseHookTests
{
    private const string Session = "zz-test-promise";

    // 18 Nov 21:03, session 1ec8f69e - Ian: "WHAT THE FUCK IS HAPPENING????", "I DON'T WANT SLIPS"
    private const string TenMinuteCheck = "You're right.\n\nI'm starting the 10-minute check now. It's read-only and costs nothing.";

    // 8 Dec 11:14, session 001237d8 (row 1628, #151125), the closing paragraphs verbatim
    private const string SeveralDays =
        "The inventory for 1628 is done and written onto the board row as evidence. 15 places in the code build or arrange " +
        "sheets in Revit, and 2 of them go through the one sheet builder (`sheetlayout`):\n" +
        "- **Dead (1):** `plan_to_revit_sheets.py`.\n\n" +
        "Each live one still has to be pointed at `sheetlayout` or retired, with tests or a replay proving each change. That " +
        "is several days of work. I'll plan it once rows 9671, 9674 and 9667 are closed.\n\n" +
        "The 9668 work is committed as a92e4d37 (9 files) and the checkout is clean.\n\n" +
        "Still waiting on the Save layout proof on 302N (restarted 11:06) and the review of a92e4d37.";

    // 8 Dec 11:37, the second guess
    private const string OneWorkingDay =
        "Plus the dead and by-hand ones are deleted, each proven by its tests.\n\n" +
        "Realistic total: about 1 working day, most of it the `cover_sheets` replay proof. I'll confirm that after the " +
        "first item rather than promise it.";

    private static string Transcript(string reply)
    {
        var file = Path.Combine(Path.GetTempPath(), $"promise-{Guid.NewGuid():N}.jsonl");
        File.WriteAllLines(file, new[]
        {
            JsonSerializer.Serialize(new { type = "user", isSidechain = false, timestamp = "2026-12-14T20:00:00Z", origin = new { kind = "human" },
                                           message = new { role = "user", content = "go on" } }),
            JsonSerializer.Serialize(new { type = "assistant", isSidechain = false, timestamp = "2026-12-14T20:00:05Z",
                                           message = new { role = "assistant", content = new object[] { new { type = "text", text = reply } } } }),
        });
        return file;
    }

    private static string Stop(string file, bool active) => JsonSerializer.Serialize(new
    {
        session_id = Session, transcript_path = file, cwd = Path.GetTempPath(), hook_event_name = "Stop", stop_hook_active = active,
    });

    private static void Blocks(string reply, string phrase, string rule)
    {
        var file = Transcript(reply);
        var log = file + ".log";
        var args = new[] { "context", "--module", "Operations", "--spend-root", "off", "--hook" };
        try
        {
            using var db = BrainDb.OpenRolledBack();
            using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
            var output = new StringWriter();
            Program.Run(args, () => Stop(file, false), output, new StringWriter(), log, db, board);
            Assert.False(string.IsNullOrWhiteSpace(output.ToString()), "the origin incident was let stop: " + reply);
            using (var j = JsonDocument.Parse(output.ToString()))
            {
                Assert.Equal("block", j.RootElement.GetProperty("decision").GetString());
                Assert.Contains($"(\"{phrase}\")", j.RootElement.GetProperty("reason").GetString());
            }
            using (var c = board.Command($"SELECT COUNT(*) FROM oversight.GuardRefusal WHERE Guard = N'promise' AND [Session] = N'{Session}' AND [Rule] = N'{rule}' AND [Matched] LIKE N'%{phrase.Replace("'", "''")}%'"))
                Assert.Equal(1, Convert.ToInt32(c.ExecuteScalar()));
            output = new StringWriter();
            Program.Run(args, () => Stop(file, true), output, new StringWriter(), log, db, board);
            Assert.Equal("", output.ToString());   // blocks once: the retry stops
        }
        finally { File.Delete(file); if (File.Exists(log)) File.Delete(log); }
    }

    [Fact]
    public void Origin18NovTheTenMinuteCheckPromiseIsBlocked() =>
        Blocks(TenMinuteCheck, "I'm starting the 10-minute check now", "promise to act now");

    [Fact]
    public void Origin8DecSeveralDaysIsBlocked() => Blocks(SeveralDays, "several days", "unmeasured duration");

    [Fact]
    public void Origin8DecAboutOneWorkingDayIsBlocked() => Blocks(OneWorkingDay, "1 working day", "unmeasured duration");

    [Fact]
    public void AMeasuredReplyStops()
    {
        var file = Transcript("Done: 3 of 3 passed, commit 1e1d8ecd. The publish took 20 min (302N outbox). Nothing waits.");
        try
        {
            var output = new StringWriter();
            Program.Run(new[] { "context", "--module", "Operations", "--spend-root", "off", "--hook" }, () => Stop(file, false), output, new StringWriter(), file + ".log");
            Assert.Equal("", output.ToString());
        }
        finally { File.Delete(file); }
    }
}
