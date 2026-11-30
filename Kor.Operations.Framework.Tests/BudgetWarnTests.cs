using System.Reflection;
using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enforce;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Uninspectable SQL must warn without hiding a readable Budget write or any later enforce guard.
/// Covers the four inspection exits, real refusal commands, input/segment ordering, locked files, JSON/text output
/// and refusal-log attempts through Program.Run's existing board seam (a closed connection; no live DB).
/// Does not execute these commands, prove live INSERT persistence, or model arbitrary SQL clients/dynamic SQL.
/// A Budget update inside a stored procedure still escapes both these cases and the guard.
/// </summary>
public sealed class BudgetWarnTests : IDisposable
{
    private readonly string _root = Path.Combine(BudgetStopTests.Repo(), "obj", "budget-warn", "cases", Guid.NewGuid().ToString("N"));
    private const string Update = "sqlcmd -Q \"UPDATE oversight.Commitment SET Budget = N'x' WHERE Id = 2318\"";

    public BudgetWarnTests() => Directory.CreateDirectory(_root);

    // Reflection preserves a compiling, cases-only commit against cbca5420, as in BudgetStopTests.
    private static bool IsWarning(SqlWriteCutGuard.BudgetRefusal result) =>
        result.GetType().GetProperty("IsWarning")?.GetValue(result) is true;

    private SqlWriteCutGuard.BudgetRefusal? Decide(string command, string tool = "Bash", Func<int, bool>? approved = null) =>
        SqlWriteCutGuard.DecideBudget(tool, command, _root, approved ?? (_ => false));

    private static string Warning(SqlWriteCutGuard.BudgetRefusal? result, params string[] inputs)
    {
        Assert.NotNull(result);
        Assert.True(IsWarning(result), "An uninspectable input must warn and allow, not refuse: " + result.Reason);
        Assert.Contains("could not check", result.Reason);
        Assert.Contains("Budget write", result.Reason);
        Assert.Contains("literal", result.Reason);
        Assert.Contains("readable .sql file", result.Reason);
        Assert.Contains("literal -Q query", result.Reason);
        foreach (var input in inputs) Assert.Contains(input, result.Reason);
        return result.Reason;
    }

    private static void BudgetDenied(SqlWriteCutGuard.BudgetRefusal? result)
    {
        Assert.NotNull(result);
        Assert.False(IsWarning(result));
        Assert.Equal(2318, result.Row);
        Assert.Contains("has not typed approval", result.Reason);
        Assert.Contains("IAN-APPROVED-BUDGET 2318", SqlWriteCutGuard.SaysBudget(result));
    }

    [Theory]
    [InlineData("sqlcmd -i")]
    [InlineData("sqlcmd -i missing.sql")]
    [InlineData("sqlcmd -i \"$dir/missing.sql\"")]
    [InlineData("sqlcmd -Q $var")]
    [InlineData("sqlcmd -Q @x")]
    public void UninspectableInputWarnsAndNamesItsSegment(string command) => Warning(Decide(command), command);

    [Fact]
    public void OversizedFileWarnsAndNamesPathAsWritten()
    {
        using (var file = File.Create(Path.Combine(_root, "large.sql"))) file.SetLength(CommandSegments.MaxScriptBytes + 1);
        const string command = "sqlcmd -i ./large.sql";
        Warning(Decide(command), command, "./large.sql");
    }

    private FileStream LockInput()
    {
        var path = Path.Combine(_root, "locked.sql");
        File.WriteAllText(path, "SELECT 1");
        return new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void InspectionExceptionWarnsForThatInput()
    {
        using var locked = LockInput();
        Assert.Throws<IOException>(() => File.ReadAllText(locked.Name));
        const string command = "sqlcmd -i locked.sql";
        Warning(Decide(command), command, "locked.sql");
    }

    [Fact]
    public void MultipleUninspectableInputsEachWarnOnce()
    {
        const string command = "sqlcmd -i missing.sql -Q $query; sqlcmd -i";
        var warning = Warning(Decide(command), "sqlcmd -i missing.sql -Q $query", "missing.sql", "$query", "sqlcmd -i");
        Assert.Equal(3, warning.Split("could not check", StringSplitOptions.None).Length - 1);
    }

    public static IEnumerable<object[]> Orders()
    {
        foreach (var tool in new[] { "Bash", "PowerShell" })
        foreach (var separator in new[] { ";", "&&" })
        foreach (var first in new[] { false, true })
            yield return [tool, separator, first];
    }

    [Theory]
    [MemberData(nameof(Orders))]
    public void ReadableBudgetWriteWinsInEitherSegmentOrder(string tool, string separator, bool warningFirst)
    {
        const string unreadable = "sqlcmd -i missing.sql";
        BudgetDenied(Decide(warningFirst ? unreadable + separator + Update : Update + separator + unreadable, tool));
    }

    [Theory]
    [MemberData(nameof(Orders))]
    public void ThrowingInputDoesNotHideReadableBudgetWrite(string tool, string separator, bool warningFirst)
    {
        using var locked = LockInput();
        const string unreadable = "sqlcmd -i locked.sql";
        BudgetDenied(Decide(warningFirst ? unreadable + separator + Update : Update + separator + unreadable, tool));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void KeepScanningInputsWithinOneSegment(bool throws)
    {
        using var locked = throws ? LockInput() : null;
        BudgetDenied(Decide("sqlcmd -i " + (throws ? "locked.sql" : "missing.sql") + Update[6..]));
    }

    [Fact]
    public void ThrowingInputDoesNotHideAnotherWarningOrHarmlessQuery()
    {
        using var locked = LockInput();
        var warning = Warning(Decide("sqlcmd -i locked.sql -Q $query; sqlcmd -Q \"SELECT 1\""), "locked.sql", "$query");
        Assert.Equal(2, warning.Split("could not check", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain("SELECT 1", warning);
    }

    [Fact]
    public void ReadableUpdateApprovalAndInsertKeepTheirDecisions()
    {
        BudgetDenied(Decide(Update));
        Assert.Null(Decide(Update, approved: row => row == 2318));
        Assert.Null(Decide("sqlcmd -Q \"INSERT INTO oversight.Commitment(Budget) VALUES(N'x')\""));
    }

    // Commands recovered from the sessions named by SELECT of GuardRefusal 11705/11723/11724.
    // They are data, never executed. For 11723 only, relocate its temporary directory so q1.sql is always absent.
    [Theory]
    [InlineData(11705)]
    [InlineData(11723)]
    [InlineData(11724)]
    public void RealWrongRefusalsBecomeWarnings(int id)
    {
        var command = id switch
        {
            11705 => """
                S="C:/Users/ilalonde/AppData/Local/Temp/claude/5102428d3890278f/cdd9af72-97aa-4d37-97e1-fe3f328821cb/scratchpad"; cd "/c/VIsual Studio Projects/Operations/tools/SqlQuery" && python -I oq.py -W -s "|" -i "$S/lane-move.sql" > "$S/lane-move-out.txt" 2>&1; echo "exit $?"; wc -l < "$S/lane-move-out.txt"; tail -4 "$S/lane-move-out.txt"; grep -c "|KOR.Drafter-" "$S/lane-move-out.txt"
                """,
            11723 => """
                mkdir -p "C:/Users/ilalonde/AppData/Local/Temp/claude/5c0058bb26fe32db/a4053fa7-2d77-4fe3-bb04-c97a14ad036c/scratchpad/dq"; cd "C:/Users/ilalonde/AppData/Local/Temp/claude/5c0058bb26fe32db/a4053fa7-2d77-4fe3-bb04-c97a14ad036c/scratchpad/dq"
                cat > q1.sql <<'EOF'
                SELECT * FROM OPENQUERY(DELTEK_VP, 'SELECT TABLE_NAME, COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = ''PR'' AND (COLUMN_NAME LIKE ''%Fee%'' OR COLUMN_NAME LIKE ''%Consult%'' OR COLUMN_NAME LIKE ''%Reimb%'' OR COLUMN_NAME LIKE ''%Contract%'' OR COLUMN_NAME LIKE ''%Type%'' OR COLUMN_NAME LIKE ''%Charge%'' OR COLUMN_NAME LIKE ''%Sub%'')');
                SELECT * FROM OPENQUERY(DELTEK_VP, 'SELECT TABLE_NAME, COUNT(*) AS cols FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME LIKE ''%Contract%'' GROUP BY TABLE_NAME ORDER BY TABLE_NAME');
                EOF
                cd "/c/VIsual Studio Projects/Operations" && python -I tools/SqlQuery/oq.py -i "C:/Users/ilalonde/AppData/Local/Temp/claude/5c0058bb26fe32db/a4053fa7-2d77-4fe3-bb04-c97a14ad036c/scratchpad/dq/q1.sql"
                """,
            _ => """
                cd "/c/VIsual Studio Projects/Operations"
                Q=$(cat <<'EOF'
                SELECT * FROM OPENQUERY(DELTEK_VP, 'SELECT COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = ''PR'' AND (COLUMN_NAME LIKE ''%Fee%'' OR COLUMN_NAME LIKE ''%Consult%'' OR COLUMN_NAME LIKE ''%Reimb%'' OR COLUMN_NAME LIKE ''%Contract%'' OR COLUMN_NAME LIKE ''%Type%'' OR COLUMN_NAME LIKE ''%Charge%'' OR COLUMN_NAME LIKE ''%Sub%'' OR COLUMN_NAME LIKE ''%Level%'')'); SELECT * FROM OPENQUERY(DELTEK_VP, 'SELECT TABLE_NAME, COUNT(*) AS cols FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME LIKE ''%Contract%'' GROUP BY TABLE_NAME ORDER BY TABLE_NAME')
                EOF
                )
                python -I tools/SqlQuery/oq.py -q "$Q"
                """
        };
        command = command.Replace("C:/Users/ilalonde/AppData/Local/Temp/claude/5c0058bb26fe32db/a4053fa7-2d77-4fe3-bb04-c97a14ad036c/scratchpad/dq", _root.Replace('\\', '/') + "/dq");
        Warning(Decide(command), id == 11705 ? "$S/lane-move.sql" : id == 11723 ? _root.Replace('\\', '/') + "/dq/q1.sql" : "$Q");
    }

    private (string Output, string Log) Enforce(string command, bool hook = true, string later = "none", bool noCache = false)
    {
        var cache = Path.Combine(_root, "cache");
        var now = DateTimeOffset.UtcNow;
        var checks = new List<LiveCheck>();
        if (later == "check") checks.Add(new LiveCheck(123, 456, "lesson", "test check", "Framework", "Bash", "command",
            @"zzk7tool\s+--danger\b", ["zzk7tool --danger"], ["zzk7tool --safe"], "use --safe"));
        CheckCache.Save(cache, new CheckCache.Snapshot(noCache ? DateTimeOffset.MinValue : now, checks, now.AddHours(1)));
        const string session = "budget-warning-test";
        if (later == "role") CheckCache.SaveRole(cache, session, new CheckCache.RoleSnapshot(now, null,
            new SessionRoles.Role("coordinator", "test", null), _root, now.AddHours(1)));
        var raw = JsonSerializer.Serialize(new { session_id = later == "role" ? session : null, cwd = _root,
            tool_name = "Bash", tool_input = new { command } });
        var output = new StringWriter();
        var error = new StringWriter();
        var log = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".log");
        // Existing caller-owned Board seam: a log INSERT against this unopened connection throws locally.
        // The hook error log is the observable attempt counter; neither this nor a real refusal can reach a server.
        using var connection = new SqlConnection();
        var board = (BrainDb)Activator.CreateInstance(typeof(BrainDb), BindingFlags.Instance | BindingFlags.NonPublic,
            null, [connection, null, true, "READ COMMITTED"], null)!;
        string[] args = ["enforce", "--module", "Framework", "--cache-dir", cache, "--prompts-dir", _root,
            "--projects-dir", _root, ..(hook ? new[] { "--hook" } : Array.Empty<string>())];
        Assert.Equal(0, Program.Run(args, () => raw, output, error, log, board: board));
        Assert.Equal("", error.ToString());
        return (output.ToString(), File.Exists(log) ? File.ReadAllText(log) : "");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HookWarningIsOneJsonObjectAllowsAndNeverAttemptsRefusalLog(bool noCache)
    {
        var (output, log) = Enforce("sqlcmd -i missing.sql", noCache: noCache);
        using var doc = JsonDocument.Parse(output); // fails on multiple JSON objects
        var result = doc.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal("PreToolUse", result.GetProperty("hookEventName").GetString());
        Assert.False(result.TryGetProperty("permissionDecision", out _));
        Assert.Contains("missing.sql", result.GetProperty("additionalContext").GetString());
        if (noCache)
        {
            Assert.Single(log.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
            Assert.Contains("no database and no cache", log);
        }
        else Assert.Equal("", log);
    }

    [Theory]
    [InlineData("cut", "sqlcmd -S h -t 60 -i missing.sql | tail -5", "row 1212")]
    [InlineData("check", "sqlcmd -i missing.sql; zzk7tool --danger", "brain.Check #123")]
    [InlineData("role", "sqlcmd -i missing.sql; kor role set worker --session budget-warning-test", "Coordinator role refuses")]
    public void WarningFallsThroughAndLaterDenyIsOneJsonObject(string later, string command, string reason)
    {
        var (output, log) = Enforce(command, later: later);
        using var doc = JsonDocument.Parse(output);
        var result = doc.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal("deny", result.GetProperty("permissionDecision").GetString());
        Assert.Contains(reason, result.GetProperty("permissionDecisionReason").GetString());
        Assert.DoesNotContain("Budget change refused", output);
        Assert.Single(log.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains("requires an open", log);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TextWarningPrecedesTheUsualFinalDecision(bool deny)
    {
        var (output, _) = Enforce("sqlcmd -S h -t 60 -i missing.sql" + (deny ? " | tail -5" : ""), hook: false);
        var lines = output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("warn: ", lines[0]);
        Assert.StartsWith(deny ? "deny" : "allow:", lines[1]);
    }

    [Fact]
    public void ReadableBudgetRefusalStillAttemptsExactlyOneLog()
    {
        var (output, log) = Enforce(Update);
        using var doc = JsonDocument.Parse(output);
        Assert.Equal("deny", doc.RootElement.GetProperty("hookSpecificOutput").GetProperty("permissionDecision").GetString());
        Assert.Contains("IAN-APPROVED-BUDGET 2318", output);
        Assert.Single(log.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains("requires an open", log);
    }

    public void Dispose() => Directory.Delete(_root, true);
}
