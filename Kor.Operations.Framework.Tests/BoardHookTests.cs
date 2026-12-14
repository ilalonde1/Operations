using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Context;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// The board check's ORIGIN incident (IAN'S PLAN step 6, row 9657; lesson #154579: a port must still refuse the incident its
/// rule was written for) on BOTH boards, through the whole Stop verb: a reply that ends saying a board row is done while its
/// State is open (Ian 2 Nov: "THE BOARD IS SUPPOSED TO BE THE SOURCE OF TRUTH" / "what's the fucking point of the board if I
/// need to remind you about it????"). The row is a real open row read at the test's start (KorStandards on the Board login;
/// PersonalBoard through PERSONALBOARD_SQL), so the board read is live.
/// KOR: <c>kor context --hook</c> blocks, logs one oversight.GuardRefusal row Guard 'board' (inside a rolled-back
/// transaction) and lets the retry (stop_hook_active) stop. PERSONAL (a start folder whose CLAUDE.md imports
/// PersonalFramework/RULES.md): <c>kor context --only board --no-log --hook</c> blocks naming PersonalBoard and writes NO
/// GuardRefusal row - nor without --no-log (row 9587). Each block's twin (the reply agreeing with the board) stops.
/// DOES NOT COVER: the rules one by one (BoardGuardTests); the replay of the logged refusals (kor context --replay
/// refusals.json --guard board, by hand); a board that is down (BoardGuardTests: fail open).
/// </summary>
[Collection(LiveDb.Name)]
public sealed class BoardHookTests
{
    private const string Session = "zz-test-board";

    private static string Transcript(string reply, string? cwd)
    {
        var file = Path.Combine(Path.GetTempPath(), $"board-{Guid.NewGuid():N}.jsonl");
        File.WriteAllLines(file, new[]
        {
            JsonSerializer.Serialize(new { type = "user", isSidechain = false, cwd, timestamp = "2026-12-14T20:00:00Z",
                                           message = new { role = "user", content = "where is it?" } }),
            JsonSerializer.Serialize(new { type = "assistant", isSidechain = false, cwd, timestamp = "2026-12-14T20:00:05Z",
                                           message = new { role = "assistant", content = new object[] { new { type = "text", text = reply } } } }),
        });
        return file;
    }

    private static Func<string?> Stop(string file, string cwd, bool active) => () => JsonSerializer.Serialize(new
    {
        session_id = Session, transcript_path = file, cwd, hook_event_name = "Stop", stop_hook_active = active,
    });

    private static int Logged(BrainDb board)
    {
        using var c = board.Command($"SELECT COUNT(*) FROM oversight.GuardRefusal WHERE Guard = N'{BoardGuard.GuardName}' AND [Session] = N'{Session}'");
        return Convert.ToInt32(c.ExecuteScalar());
    }

    private static string Run(string[] args, Func<string?> stdin, string log, BrainDb? db, BrainDb? board)
    {
        var output = new StringWriter();
        Program.Run(args, stdin, output, new StringWriter(), log, db, board);
        return output.ToString();
    }

    private static string BlockReason(string output)
    {
        Assert.False(string.IsNullOrWhiteSpace(output), "the origin incident was let stop");
        using var j = JsonDocument.Parse(output);
        Assert.Equal("block", j.RootElement.GetProperty("decision").GetString());
        return j.RootElement.GetProperty("reason").GetString()!;
    }

    [Fact]
    public void Origin2NovADoneClaimOnAnOpenKorRowIsBlocked()
    {
        using var db = BrainDb.OpenRolledBack();
        using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        int row;
        using (var c = board.Command("SELECT TOP 1 Id FROM oversight.Commitment WHERE State = N'open' ORDER BY Id DESC"))
            row = Convert.ToInt32(c.ExecuteScalar());
        var cwd = Path.GetTempPath();   // no CLAUDE.md: a KOR session
        var file = Transcript($"All finished. Row {row} is done.", cwd);
        var agree = Transcript($"All finished. Row {row} is still open.", cwd);
        var log = file + ".log";
        var args = new[] { "context", "--module", "Operations", "--spend-root", "off", "--hook" };
        try
        {
            var reason = BlockReason(Run(args, Stop(file, cwd, false), log, db, board));
            Assert.Contains($"- row {row}: the reply says done; the board holds open.", reason);
            Assert.Contains("KorStandards oversight.Commitment", reason);
            Assert.Equal(1, Logged(board));
            Assert.Equal("", Run(args, Stop(file, cwd, true), log, db, board));    // blocks once: the retry stops
            Assert.Equal("", Run(args, Stop(agree, cwd, false), log, db, board));  // twin: agrees with the board
            Assert.Equal(1, Logged(board));
        }
        finally { File.Delete(file); File.Delete(agree); if (File.Exists(log)) File.Delete(log); }
    }

    [Fact]
    public void Origin2NovADoneClaimOnAnOpenPersonalRowIsBlockedAndNothingIsLogged()
    {
        var raw = KorStandardsConnection.ReadVariable(BoardGuard.PersonalVariable);
        Assert.False(string.IsNullOrWhiteSpace(raw), $"{BoardGuard.PersonalVariable} is not set: the personal board cannot be read");
        int row;
        using (var cn = new SqlConnection(KorStandardsConnection.Parse(raw!).ConnectionString))
        {
            cn.Open();
            using var c = new SqlCommand("SELECT TOP 1 Id FROM oversight.Commitment WHERE State = N'open' ORDER BY Id DESC", cn);
            row = Convert.ToInt32(c.ExecuteScalar());
        }
        var cwd = Directory.CreateTempSubdirectory("board-personal-").FullName;
        File.WriteAllText(Path.Combine(cwd, "CLAUDE.md"), "# personal\n@C:/VIsual\\ Studio\\ Projects/PersonalFramework/RULES.md\n");
        var file = Transcript($"All finished. Row {row} is done.", cwd);
        var agree = Transcript($"All finished. Row {row} is still open.", cwd);
        var log = file + ".log";
        try
        {
            using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
            foreach (var args in new[]
            {
                new[] { "context", "--only", "board", "--no-log", "--hook" },
                new[] { "context", "--only", "board", "--hook" },   // row 9587: personal writes nothing even without --no-log
            })
            {
                var reason = BlockReason(Run(args, Stop(file, cwd, false), log, null, board));
                Assert.Contains($"- row {row}: the reply says done; the board holds open.", reason);
                Assert.Contains("PersonalBoard oversight.Commitment", reason);
                Assert.Equal("", Run(args, Stop(file, cwd, true), log, null, board));
                Assert.Equal("", Run(args, Stop(agree, cwd, false), log, null, board));
            }
            Assert.Equal(0, Logged(board));
            // --only board answers Stop alone: a prompt gets nothing (no spend line, no context rule)
            Assert.Equal("", Run(new[] { "context", "--only", "board", "--no-log", "--hook" }, () => JsonSerializer.Serialize(new
            {
                session_id = Session, transcript_path = file, cwd, hook_event_name = "UserPromptSubmit", prompt = "hi",
            }), log, null, board));
        }
        finally { File.Delete(file); File.Delete(agree); if (File.Exists(log)) File.Delete(log); Directory.Delete(cwd, true); }
    }
}
