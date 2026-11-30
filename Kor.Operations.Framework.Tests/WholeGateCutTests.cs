using System.Reflection;
using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Whole;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Compares cut-record enforcement with All at each door, retained flag state, refusal keys/text,
/// CLI defaults/options, hook JSON and log attempts. Fixture commands are never executed.
/// Does not prove committed SQL logging or arbitrary wrapper recognition. An unnamed/wrapped record
/// reader still escapes the existing record recognizer. Reflection lets commit A run on 7713e44b.
/// </summary>
public class WholeGateCutTests
{
    private const string RecordName = "reference_oversight_schema_board_in_db";
    // GuardRefusal 12293, session 5459fe31, L1698 command / L1701 output, L1721 message door.
    private const string Reader = "python -I \"C:/VIsual Studio Projects/Framework/tools/kor_brain.py\" show --lane Operations --name " + RecordName;
    private const string CutReader = Reader + " 2>&1 | head -5 | cut -c1-160";
    private const string RecordBody = "# reference_oversight_schema_board_in_db [reference] - KorStandards schema `oversight` (mig 135-137, 10-27): the five sessions' board IN THE DB - vw_Board commi\nIan 10-27 13:3x-13:5x: \"structured ... efficient and accurate\"; \"not secretive ... Mistakes are how you learn - so share. And then mitigate - otherwise mistakes\n\r\n**Where:** KorStandards on KOR-APP01\\SQLEXPRESS, schema `oversight`. Files: KOR.Drafter db/135_MistakesAreRecordedAndMitigated.sql, 136_AMistakeIsNeverDeleted.s\n- `oversight.vw_Board`: open commitments by owner, flagged OVERDUE. **Read it first after any compaction.**";
    private const string CloseCommand = "UPDATE oversight.Commitment SET State=N'done' WHERE Id=2415";
    private static WholeGate.Door Close => Door(CloseCommand);
    private static WholeGate.Door Door(string command) => WholeGate.DoorOf("PowerShell", command, null, _ => null);
    private static WholeGate.Door Reply(string text = "Continuing.") => new(WholeGate.DoorKind.Reply, text, true, false, false);
    private static WholeLedger Ledger(bool all = false)
    {
        var choice = typeof(WholeLedger).Assembly.GetType("Kor.Operations.Framework.Whole.WholeEnforcement");
        return choice is null ? new WholeLedger() : (WholeLedger)Activator.CreateInstance(typeof(WholeLedger),
            Enum.Parse(choice, all ? "All" : "CutRecordOnly"))!;
    }
    private static void Run(WholeLedger ledger, int line, string output, string command = "python check.py") =>
        ledger.Add(new WholeEv(line, WholeKind.Call, "Bash", command, output, null, false));

    [Theory]
    [InlineData("board", "W3")]
    [InlineData("reply", "W1")]
    [InlineData("message", "W1")]
    [InlineData("record", "W1")]
    public void Real12293CutRecordStillRefusesAndWholeReadClearsIt(string kind, string rule)
    {
        var ledger = Ledger();
        Run(ledger, 1698, RecordBody, CutReader);
        var door = kind switch
        {
            "board" => Close,
            "message" => WholeGate.DoorOf("SendMessage", "framework-15 live probe of the kor whole gate after install 1.0.0+7a33dd0e: this message is addressed to myself and should be refused while a cut record read is open.", null, _ => null),
            "record" => Door("python kor_task.py return 2415"),
            _ => Reply(),
        };
        var refused = ledger.Decide(door);
        Assert.Contains(rule, refused.Rules);
        Assert.Equal("record " + RecordName + " read cut (head, cut -c)", Assert.Single(refused.Named).R.Key);
        Assert.Contains(RecordName, refused.Reason!);
        Run(ledger, 1725, RecordBody + "\nThe remaining body.", Reader);
        Assert.True(Assert.Single(ledger.Flags).Discharged);
        Assert.False(ledger.Decide(door).Refuse);
    }

    [Theory]
    [InlineData("count-close", "W3")]
    [InlineData("ratio-reply", "W1")]
    [InlineData("review-close", "W3")]
    [InlineData("dismiss-noise", "W2")]
    [InlineData("sample-range", "W4")]
    [InlineData("count-step", "W3")]
    [InlineData("count-task-return", "W1")]
    [InlineData("record-step", "W3")]
    public void ParkedRulesAllowOnlyInCutRecordMode(string scenario, string rule)
    {
        WholeLedger.Verdict Decide(bool all)
        {
            var ledger = Ledger(all);
            var output = scenario == "ratio-reply" ? "117 of 119 passed" :
                scenario == "review-close" ? "Not checked whether turbine bearings exist." : "47 failed";
            if (scenario == "record-step") Run(ledger, 1, RecordBody, CutReader);
            else if (scenario == "sample-range") Run(ledger, 1, "37 outlines\n3.1 in\n3.4 in\n3.2 in\n3.3 in", "grep thickness report.txt | head -5");
            else Run(ledger, 1, output, scenario == "review-close" ? "python kor_review.py review" : "python check.py");
            var door = scenario switch
            {
                "count-close" or "review-close" => Close,
                "dismiss-noise" => Reply("The 47 failed checks are noise."),
                "sample-range" => Reply("All 37 measure 3.1-3.4 in."),
                "count-step" or "record-step" => Door("takeoff --deliver bundle"),
                "count-task-return" => Door("python kor_task.py return 2415"),
                _ => Reply(),
            };
            if (scenario != "sample-range") Assert.NotEmpty(ledger.Flags);
            return ledger.Decide(door);
        }
        Assert.Contains(rule, Decide(true).Rules); // proves the setup still exercises the parked rule
        Assert.False(Decide(false).Refuse);
    }

    [Fact]
    public void KorRecordRemainsRecoveryInBothModes()
    {
        foreach (var all in new[] { false, true })
        {
            var ledger = Ledger(all);
            Run(ledger, 1, "47 failed");
            var door = Door("kor record --module Operations --says Continuing");
            Assert.Equal(WholeGate.DoorKind.None, door.Kind);
            Assert.False(ledger.Decide(door).Refuse);
        }
    }

    [Fact]
    public void MixedCloseNamesAndRequestsOnlyTheRecord()
    {
        var ledger = Ledger();
        Run(ledger, 1, "47 failed");
        Run(ledger, 2, "Not checked whether turbine bearings exist.");
        Run(ledger, 3, RecordBody, CutReader);
        Assert.Equal(3, ledger.Flags.Count);
        var refused = ledger.Decide(Close);
        Assert.Equal("W3+W1", refused.Rules);
        Assert.Contains(RecordName, Assert.Single(refused.Named).R.Key);
        Assert.Contains(RecordName, refused.Reason!);
        Assert.DoesNotContain("47", refused.Reason!);
        Assert.DoesNotContain("turbine", refused.Reason!);
        Assert.DoesNotContain("re-run the check", refused.Reason!);
        Assert.Contains("uncut", refused.Reason!);
        Assert.Equal(2, ledger.Flags.Count(f => !f.R.Hole || !f.R.Key.StartsWith("record ", StringComparison.Ordinal)));
    }

    [Fact]
    public void ReprintingFlagsNeverRefusesButStillCollectsRenewsAndDischarges()
    {
        var ledger = Ledger();
        for (var line = 1; line <= 4; line++)
        {
            Run(ledger, line, "47 failed\nNot checked whether turbine bearings exist.");
            Assert.False(ledger.Decide(Close).Refuse);
            Assert.False(ledger.Decide(Reply()).Refuse);
        }
        Assert.Single(ledger.Flags, f => f.R.Hole);
        Assert.Equal(4, ledger.Flags.Single(f => f.R.Hole).CallNo);
        Assert.Contains(ledger.Flags, f => !f.R.Hole && !f.Discharged);
        Run(ledger, 5, "0 failed");
        Assert.All(ledger.Flags.Where(f => !f.R.Hole), f => Assert.True(f.Discharged));
    }

    [Fact]
    public void AccountingForRecordAllowsReplyButCloseStillNeedsSameRecordWhole()
    {
        var ledger = Ledger();
        Run(ledger, 1, RecordBody, CutReader);
        Assert.False(ledger.Decide(Reply("NOT OPENED: " + Assert.Single(ledger.Flags).R.Key)).Refuse);
        Assert.Equal("W3", ledger.Decide(Close).Rules);
        Run(ledger, 2, RecordBody, Reader.Replace(RecordName, "another_record", StringComparison.Ordinal));
        Assert.Equal("W3", ledger.Decide(Close).Rules);
        Run(ledger, 3, RecordBody, Reader);
        Assert.False(ledger.Decide(Close).Refuse);
    }

    private static string[] Transcript(bool cut) =>
    [
        JsonSerializer.Serialize(new { type = "assistant", message = new { content = new[] { new { type = "tool_use", id = "t1", name = "Bash", input = new { command = cut ? CutReader : "python check.py" } } } } }),
        JsonSerializer.Serialize(new { type = "user", message = new { content = new[] { new { type = "tool_result", tool_use_id = "t1", content = cut ? RecordBody : "47 failed" } } } }),
    ];

    [Theory]
    [InlineData("context", null, false, false)]
    [InlineData("context", null, true, true)]
    [InlineData("context", "cut-record", false, false)]
    [InlineData("context", "all", false, true)]
    [InlineData("whole", null, false, false)]
    [InlineData("whole", null, true, true)]
    [InlineData("whole", "cut-record", false, false)]
    [InlineData("whole", "all", false, true)]
    public void CliHookUsesEnforcementAndLogsExactlyOneAttemptPerRefusal(string verb, string? enforce, bool cut, bool deny)
    {
        var root = Path.Combine(BudgetStopTests.Repo(), "obj", "whole-cut", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "session.jsonl");
        File.WriteAllLines(path, Transcript(cut));
        var log = Path.Combine(root, "hook-errors.log");
        var raw = JsonSerializer.Serialize(new { hook_event_name = "PreToolUse", transcript_path = path,
            tool_name = "PowerShell", tool_input = new { command = CloseCommand } });
        // Existing BudgetWarnTests seam: refusal INSERT fails locally on a closed connection, never reaches SQL.
        using var connection = new SqlConnection();
        var board = (BrainDb)Activator.CreateInstance(typeof(BrainDb), BindingFlags.Instance | BindingFlags.NonPublic,
            null, [connection, null, true, "READ COMMITTED"], null)!;
        var output = new StringWriter();
        var error = new StringWriter();
        string[] args = [verb, "--hook", "--spend-root", "off", ..(enforce is null ? Array.Empty<string>() : new[] { "--enforce", enforce })];
        Assert.Equal(0, Program.Run(args, () => raw, output, error, log, board: board));
        Assert.Equal("", error.ToString());
        if (deny)
        {
            using var json = JsonDocument.Parse(output.ToString());
            var result = json.RootElement.GetProperty("hookSpecificOutput");
            Assert.Equal("PreToolUse", result.GetProperty("hookEventName").GetString());
            Assert.Equal("deny", result.GetProperty("permissionDecision").GetString());
            Assert.Contains(cut ? RecordName : "47", result.GetProperty("permissionDecisionReason").GetString()!);
            Assert.Single(File.ReadAllLines(log));
        }
        else
        {
            Assert.Equal("", output.ToString());
            Assert.False(File.Exists(log));
        }
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("cut-record", false)]
    [InlineData("all", true)]
    public void CliReplayUsesEnforcement(string? enforce, bool deny)
    {
        var root = Path.Combine(BudgetStopTests.Repo(), "obj", "whole-cut", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "session.jsonl");
        File.WriteAllLines(path, Transcript(false).Append(JsonSerializer.Serialize(new { type = "assistant", message = new { content = new[] { new { type = "text", text = "Continuing." } } } })));
        var output = new StringWriter();
        string[] args = ["whole", "--replay", path, ..(enforce is null ? Array.Empty<string>() : new[] { "--enforce", enforce })];
        Assert.Equal(0, Program.Run(args, output, new StringWriter()));
        Assert.Contains(deny ? "1 refused" : "0 refused", output.ToString());
    }
}
