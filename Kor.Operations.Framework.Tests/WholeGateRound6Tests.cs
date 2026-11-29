using System.Text.Json;
using Kor.Operations.Framework.Whole;
using Xunit;

namespace Kor.Operations.Framework.Tests;

// Commands are transcript fixtures, never executed. Each case pairs the false refusal with
// existing reader/write boundaries; all twelve cases fail against the unchanged 73be387e gate.
public class WholeGateRound6Tests
{
    private static WholeLedger Ledger(params (string Command, string Output)[] calls)
    {
        var lines = new List<string>();
        foreach (var (command, output) in calls)
        {
            var id = $"t{lines.Count}";
            lines.Add(JsonSerializer.Serialize(new { type = "assistant", message = new { content = new[] { new { type = "tool_use", id, name = "Bash", input = new { command } } } } }));
            lines.Add(JsonSerializer.Serialize(new { type = "user", message = new { content = new[] { new { type = "tool_result", tool_use_id = id, content = output } } } }));
        }
        var ledger = new WholeLedger();
        foreach (var e in WholeTranscript.Parse(lines, 1)) ledger.Add(e);
        return ledger;
    }

    private static WholeGate.Door Reply => new(WholeGate.DoorKind.Reply, "Continuing.", true, false, false);
    private const string Stored = "tools/claude_look_guard_test.py` (16 of 16, against the live rules). A wrong refusal = add a test.\nOUT OF SCOPE: historical source";

    [Theory]
    [InlineData("\"", false)]
    [InlineData("'", false)]
    [InlineData("\"", true)]
    [InlineData("'", true)]
    public void QuotedRecordReadersKeepStoredProvenance(string quote, bool redirected)
    {
        // d6f5fd54 L1109/1112; the other spellings are constructed boundary pairs.
        Assert.Contains("W1", Ledger(("python check.py", Stored)).Decide(Reply).Rules);
        foreach (var pathQuote in new[] { "", quote })
        foreach (var (program, verb) in new[]
        {
            ("kor", "recall"), ("kor.exe", "memory"), ("kor.exe", "start"),
            ("kor.exe", "read"), ("kor.exe", "events"), ("kor.exe", "checks"),
            ("kor.exe", "start-docs"), ("kor_brain.py", "show"), ("kor_brain.py", "render"),
            ("guard_log.py", ""), ("board_render.py", ""),
        })
        {
            var command = (program.EndsWith(".py", StringComparison.Ordinal) ? "python -I " : "") +
                pathQuote + "C:/tools/" + program + pathQuote + " " + verb;
            var ledger = redirected
                ? Ledger((command + " > C:/run/record.txt", ""), ("cat C:/run/record.txt", Stored))
                : Ledger((command + " 2>&1 | head -80", Stored), (command, Stored));
            Assert.Empty(ledger.Flags);
            Assert.False(ledger.Decide(Reply).Refuse);
        }
    }

    private static (string Command, string? File) Wrap(string sql, string carrier)
    {
        const string setup = "import sys; sys.path.insert(0, r'C:/Framework/tools'); import kor_review; ";
        return carrier switch
        {
            "inline" => ("python -I -X utf8 -c \"" + setup + "rows=kor_review.rows('" + sql.Replace("'", "\\'", StringComparison.Ordinal) + "')\"", null),
            "heredoc" => ("python -I -X utf8 - <<'PY'\n" + setup + "rows=kor_review.rows(\"\"\"" + sql + "\"\"\")\nPY", null),
            "file" => ("python -c \"" + setup + "\"; python -I tools/SqlQuery/oq.py -i C:/run/board.sql", sql),
            _ => ("python -I -X utf8 -c \"" + setup + "rows=kor_review.rows('" + (sql + "; " + sql).Replace("'", "\\'", StringComparison.Ordinal) + "')\"", null),
        };
    }

    [Theory]
    [InlineData("inline", false)]
    [InlineData("inline", true)]
    [InlineData("heredoc", false)]
    [InlineData("heredoc", true)]
    [InlineData("file", false)]
    [InlineData("file", true)]
    [InlineData("two-selects", false)]
    [InlineData("two-selects", true)]
    public void PathSetupCannotTurnOnlyBoardSelectsIntoWrites(string carrier, bool donePredicate)
    {
        var ledger = Ledger(("python check.py", "4-sided 176 of 180"));
        var select = "SELECT Id, State FROM KorStandards.oversight.Commitment WHERE " +
            (donePredicate ? "State = 'done'" : "Id IN (2418, 2419)");
        var writes = new[]
        {
            "UPDATE oversight.Commitment SET State = 'done' WHERE Id=2418",
            "INSERT INTO oversight.Commitment (State) VALUES ('open')",
            "MERGE oversight.Commitment AS t USING source AS s ON t.Id=s.Id WHEN MATCHED THEN UPDATE SET State='done';",
            "UPDATE c SET State='dropped' FROM oversight.Commitment AS c WHERE Id=2418",
            // DELETE is a legacy door here ONLY because the wrapper contains INSERT.
            "DELETE FROM oversight.Commitment WHERE Id=2418",
            "EXEC unknown_writer 'oversight.Commitment'",
            "unknown_statement oversight.Commitment",
            "SELECT Id INTO oversight.Commitment FROM source",
            "WITH c AS (SELECT * FROM oversight.Commitment) DELETE FROM c",
        };
        foreach (var tool in new[] { "Bash", "PowerShell" })
        {
            foreach (var write in writes)
            foreach (var sql in new[] { write, select + "; " + write, write + "; " + select })
            {
                var wrapped = Wrap(sql, carrier);
                var door = WholeGate.DoorOf(tool, wrapped.Command, null, _ => wrapped.File);
                Assert.Equal(WholeGate.DoorKind.Board, door.Kind);
                Assert.Contains("W1", ledger.Decide(door).Rules);
                if (sql.Contains("State = 'done'", StringComparison.Ordinal) || sql.Contains("State='done'", StringComparison.Ordinal) || sql.Contains("State='dropped'", StringComparison.Ordinal))
                {
                    Assert.True(door.Close);
                    Assert.Contains("W3", ledger.Decide(door).Rules);
                }
            }
            // The brief explicitly excludes expanding the legacy door to a bare DELETE.
            Assert.Equal(WholeGate.DoorKind.None, WholeGate.DoorOf(tool, "DELETE FROM oversight.Commitment WHERE Id=2418", null, _ => null).Kind);
            var read = Wrap(select, carrier);
            var readDoor = WholeGate.DoorOf(tool, read.Command, null, _ => read.File);
            Assert.Equal(WholeGate.DoorKind.None, readDoor.Kind);
            Assert.False(readDoor.Close);
            Assert.False(ledger.Decide(readDoor).Refuse);
        }
    }
}
