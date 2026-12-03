using Kor.Operations.Framework.Jobs;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Board row 1793: kor jobs add|list|show|retire over brain.Job (migration 196) through the real CLI, on an uncommittable
/// BrainDb on the live KorStandards (no stand-in, #115289). COVERS: a C# command is added and listed; a script command is
/// refused (python, pwsh, a .ps1); an OWED job is added only when its board row exists (the board read is stubbed - it is
/// the Board login's, outside the rolled-back unit); both/neither of --command and --owed-row is a usage error; a bad input
/// kind; retire needs 20+ characters and then the job leaves the list; the same name may be added again once retired.
/// DOES NOT COVER: the real Board-login read of oversight.Commitment (BoardRowExists is replaced). Same-class miss: a
/// Command like `netops run --script x.ps1` passes the program check (its first word is netops).
/// </summary>
[Collection(LiveDb.Name)]
public sealed class JobsVerbTests : IDisposable
{
    private readonly BrainDb _db = BrainDb.OpenRolledBack();
    private readonly string _module = "zz-jobs-" + Guid.NewGuid().ToString("N")[..8];
    private readonly Func<int, bool> _realBoard = Cli.Program.BoardRowExists;

    public JobsVerbTests() => Cli.Program.BoardRowExists = row => row == 1795;

    private (int Exit, string Out) Run(params string[] args)
    {
        var output = new StringWriter();
        var exit = Cli.Program.Run(new[] { "jobs" }.Concat(args).ToArray(), () => null, output, new StringWriter(),
            Path.Combine(Path.GetTempPath(), "kor-test-hook-errors.log"), _db);
        return (exit, output.ToString());
    }

    private (int Exit, string Out) Add(string name, string commandOrOwed, bool owed = false, string input = "machine") =>
        Run("add", "--module", _module, "--name", name, owed ? "--owed-row" : "--command", commandOrOwed, "--input", input,
            "--owner", "Framework", "--description", "test job " + name);

    [Fact]
    public void ACSharpCommandIsAddedAndListed()
    {
        var (exit, output) = Add("lock a machine", "kor machine take --machine KOR-210 --holder x --purpose y");
        Assert.Equal(0, exit);
        Assert.Contains("added #", output);
        var list = Run("list", "--module", _module);
        Assert.Contains($"[{_module}] lock a machine: kor machine take --machine KOR-210", list.Out);
        Assert.Contains("1 live job(s)", list.Out);
    }

    [Theory]
    [InlineData("python tools/check.py")]
    [InlineData("pwsh -File tools/x.ps1")]
    [InlineData("tools/deploy-newerforma-app.ps1 -Version 35")]
    [InlineData("\"C:/Program Files/Python/python.exe\" x.py")]
    public void AScriptCommandIsRefused(string command)
    {
        var (exit, output) = Add("scripted", command);
        Assert.Equal(2, exit);
        Assert.Contains("not a C# program", output);
        Assert.Contains("0 live job(s)", Run("list", "--module", _module).Out);
    }

    [Theory]   // review 4602: a script named like an allowed program is still a script
    [InlineData("tools/kor.ps1 machine show")]
    [InlineData("x/netops.py check")]
    [InlineData("takeoff.cmd model-audit")]
    public void AScriptNamedLikeAProgramIsRefused(string command) => Assert.NotNull(JobStore.ProgramRefusal(command));

    [Fact]
    public void ASecondLiveJobWithTheSameNameIsRefusedByTheTable()
    {
        Assert.Equal(0, Add("lock a machine", "kor machine show").Exit);
        // Program.Run turns the unique-index error (2601, UX_Job_LiveName) into a failing exit, not a throw
        Assert.NotEqual(0, Add("lock a machine", "kor machine show").Exit);
        Assert.Contains("1 live job(s)", Run("list", "--module", _module).Out);
    }

    [Fact]
    public void ASuccessorMustExistBeLiveAndNotBeItself()
    {
        var a = Add("a", "kor machine show").Out.Split('#')[1].Split(' ')[0];
        var b = Add("b", "kor machine show").Out.Split('#')[1].Split(' ')[0];
        Assert.Equal(2, Run("retire", "--id", a, "--because", "replaced by a newer verb today", "--superseded-by", a).Exit);
        Assert.Equal(2, Run("retire", "--id", a, "--because", "replaced by a newer verb today", "--superseded-by", "999999").Exit);
        Assert.Equal(0, Run("retire", "--id", a, "--because", "replaced by a newer verb today", "--superseded-by", b).Exit);
        Assert.Contains("superseded by #" + b, Run("show", "--id", a).Out);
    }

    [Theory]
    [InlineData("\"C:/KOR-Operations/kor/kor.exe\" machine show")]
    [InlineData("netops check --hosts KOR-210")]
    [InlineData("takeoff model-audit --deliver")]
    [InlineData("dotnet test Kor.Operations.Framework.Tests")]
    public void EachAllowedProgramPasses(string command) => Assert.Null(JobStore.ProgramRefusal(command));

    [Fact]
    public void AnOwedJobNeedsAnExistingBoardRow()
    {
        var owed = Add("check KOR Tools on a machine", "1795", owed: true);
        Assert.Equal(0, owed.Exit);
        Assert.Contains("COMMAND OWED - board row 1795 builds it", owed.Out);
        var missing = Add("ghost", "999999", owed: true);
        Assert.Equal(2, missing.Exit);
        Assert.Contains("board row 999999 does not exist", missing.Out);
    }

    [Fact]
    public void BothOrNeitherCommandAndOwedRowIsAUsageError()
    {
        Assert.Equal(2, Run("add", "--module", _module, "--name", "n", "--input", "none", "--owner", "F", "--description", "d").Exit);
        Assert.Equal(2, Run("add", "--module", _module, "--name", "n", "--command", "kor machine show", "--owed-row", "1795",
            "--input", "none", "--owner", "F", "--description", "d").Exit);
    }

    [Fact]
    public void ABadInputKindIsAUsageError() => Assert.Equal(2, Add("kind", "kor machine show", input: "anything").Exit);

    [Fact]
    public void RetireNeedsAReasonThenTheJobLeavesTheListAndTheNameIsFreeAgain()
    {
        var added = Add("lock a machine", "kor machine show");
        var id = added.Out.Split('#')[1].Split(' ')[0];
        Assert.Equal(2, Run("retire", "--id", id, "--because", "too short").Exit);
        Assert.Equal(0, Run("retire", "--id", id, "--because", "the verb was renamed upstream today").Exit);
        Assert.Contains("0 live job(s)", Run("list", "--module", _module).Out);
        Assert.Contains("RETIRED", Run("show", "--id", id).Out);
        Assert.Equal(4, Run("retire", "--id", id, "--because", "the verb was renamed upstream today").Exit);
        Assert.Equal(0, Add("lock a machine", "kor machine take --machine KOR-302N --holder x --purpose y").Exit);
    }

    /// <summary>The start page (record part) lists the module's jobs from its own batch read, with Office's. The live DB holds
    /// Office jobs since 2 Dec (job #81, seeded for row 1793), so the count is Office's live jobs plus the module's two; with
    /// none at all there is no JOBS line (the byte-identical page is held by StartRetirementTests' fixtures).</summary>
    [Fact]
    public void TheStartPageListsTheModulesJobs()
    {
        var office = System.Text.RegularExpressions.Regex.Match(Run2("jobs", "list", "--module", "Office"), @"(\d+) live job\(s\)");
        var officeJobs = office.Success ? int.Parse(office.Groups[1].Value) : 0;
        var before = Run2("start", "--module", _module, "--text");
        Assert.DoesNotContain($"[{_module}]", before);
        if (officeJobs == 0) Assert.DoesNotContain("JOBS", before);
        Assert.Equal(0, Add("lock a machine", "kor machine show").Exit);
        Assert.Equal(0, Add("check KOR Tools on a machine", "1795", owed: true).Exit);
        var page = Run2("start", "--module", _module, "--text");
        Assert.Contains($"JOBS ({officeJobs + 2})", page);
        Assert.Contains($"[{_module}] lock a machine: kor machine show", page);
        Assert.Contains($"[{_module}] check KOR Tools on a machine: COMMAND OWED - board row 1795 builds it", page);
    }

    private string Run2(params string[] args)
    {
        var output = new StringWriter();
        Cli.Program.Run(args, () => null, output, new StringWriter(), Path.Combine(Path.GetTempPath(), "kor-test-hook-errors.log"), _db);
        return output.ToString();
    }

    public void Dispose()
    {
        Cli.Program.BoardRowExists = _realBoard;
        _db.Dispose();
    }
}
