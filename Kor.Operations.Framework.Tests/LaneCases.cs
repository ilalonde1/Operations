using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Whole;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Covers committed-brief validation, event/Evidence contents, newest-start pairing, CLI exits and failed reads.
/// Reflection makes the missing API an assertion failure on the base, rather than a compiler failure.
/// Does not prove SQL permissions or launcher wiring. Same-class miss: a launcher never calling either verb is invisible.
/// </summary>
public sealed class LaneCases : IDisposable
{
    private readonly LaneFixture f = new();
    public void Dispose() => f.Dispose();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UncommittedBriefRefusesWithoutWrites(bool staged)
    {
        File.WriteAllText(f.Brief, "uncommitted");
        if (staged) f.Git("add", "--", "brief.md");
        var r = f.Start();
        Assert.Equal(2, r.Code);
        Assert.Contains("commit the brief first", r.Error);
        Assert.Empty(f.Memory.Events);
        Assert.Empty(f.Memory.Evidence);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ModifiedTrackedBriefRefusesEvenWhenAssumeUnchanged(bool assumeUnchanged)
    {
        f.CommitBrief();
        if (assumeUnchanged) f.Git("update-index", "--assume-unchanged", "brief.md");
        File.AppendAllText(f.Brief, "changed");
        Assert.Equal(2, f.Start().Code);
        Assert.Empty(f.Memory.Events);
        Assert.Empty(f.Memory.Evidence);
    }

    [Fact]
    public void StagedChangeRefusesEvenWhenWorkingFileMatchesHead()
    {
        f.CommitBrief();
        File.WriteAllText(f.Brief, "changed");
        f.Git("add", "brief.md");
        File.WriteAllText(f.Brief, "committed brief\n");
        Assert.Equal(2, f.Start().Code);
        Assert.Empty(f.Memory.Events);
    }

    [Theory]
    [InlineData("done")]
    [InlineData("dropped")]
    [InlineData(null)]
    public void ClosedOrMissingRowRefusesWithoutWrites(string? state)
    {
        f.CommitBrief();
        f.Memory.State = state;
        Assert.Equal(2, f.Start().Code);
        Assert.Empty(f.Memory.Events);
        Assert.Empty(f.Memory.Evidence);
    }

    [Theory]
    [InlineData("launch-session")]
    [InlineData(null)]
    public void GoodStartRecordsBriefIdentityContextAndOneEvidenceLine(string? session)
    {
        f.CommitBrief();
        f.Session = session;
        var r = f.Start();
        Assert.Equal(0, r.Code);
        Assert.Equal("LANE STARTED: test-lane row 2092 event #1" + Environment.NewLine, r.Output);
        var e = Assert.Single(f.Memory.Events);
        Assert.Equal("gate", e.Kind);
        Assert.Equal("lane-started", e.Outcome);
        Assert.Equal("lane test-lane row 2092", e.Ref);
        Assert.Equal(session, e.Session);
        using var doc = JsonDocument.Parse(e.Detail!);
        var detail = doc.RootElement;
        var brief = detail.GetProperty("brief");
        Assert.Equal(Path.GetFileName(f.Root), brief.GetProperty("repo").GetString());
        Assert.Equal("brief.md", brief.GetProperty("path").GetString());
        Assert.Equal(f.Git("rev-parse", "HEAD").Trim(), brief.GetProperty("commit").GetString());
        Assert.Equal(f.Git("rev-parse", "HEAD:brief.md").Trim(), brief.GetProperty("blob").GetString());
        Assert.Equal(f.Root, detail.GetProperty("cwd").GetString());
        Assert.Equal("opus", detail.GetProperty("model").GetString());
        Assert.Equal(1234, detail.GetProperty("pid").GetInt32());
        Assert.Equal("TEST-PC", detail.GetProperty("machine").GetString());
        if (session is null) Assert.Contains("launched outside a session", e.Detail);
        Assert.Equal($"12:34 lane test-lane started from {Path.GetFileName(f.Root)}:brief.md@{f.Git("rev-parse", "HEAD").Trim()[..7]} (event #1)",
            Assert.Single(f.Memory.Evidence));
    }

    [Fact]
    public void ExitWithoutStartIsRecordedWithNoStartNotice()
    {
        Assert.Equal(0, f.Exit(7).Code);
        var e = Assert.Single(f.Memory.Events);
        Assert.Equal("lane-exited", e.Outcome);
        Assert.Contains("no start recorded", e.Detail);
        Assert.Equal("12:34 lane test-lane exited rc=7 (event #1)", Assert.Single(f.Memory.Evidence));
        Assert.Contains("NO START RECORDED", f.Run("show").Output);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExitRecordsOutputMetadataEvenWhenFileIsMissing(bool exists)
    {
        var path = Path.Combine(f.Root, "result.json");
        if (exists) File.WriteAllText(path, "{}");
        Assert.Equal(0, f.Run("exit", "--name", "test-lane", "--row", "2092", "--rc", "-9", "--json", path).Code);
        using var doc = JsonDocument.Parse(Assert.Single(f.Memory.Events).Detail!);
        var json = doc.RootElement.GetProperty("output");
        Assert.Equal(path, json.GetProperty("path").GetString());
        if (exists) Assert.Equal(2, json.GetProperty("size").GetInt64());
        else Assert.Equal(JsonValueKind.Null, json.GetProperty("size").ValueKind);
    }

    [Fact]
    public void ShowListsRunningAgeThenExitAndFiltersByRowAndRunning()
    {
        f.CommitBrief();
        Assert.Equal(0, f.Start().Code);
        f.Memory.Events[0] = f.Memory.Events[0] with { AtUtc = LaneFixture.Now.AddHours(-2) };
        var running = f.Run("show", "--running");
        Assert.Equal(0, running.Code);
        Assert.Contains("RUNNING", running.Output);
        Assert.Contains("age=120m", running.Output);
        Assert.Contains("brief.md@", running.Output);
        Assert.Contains("TEST-PC", running.Output);
        Assert.Equal(0, f.Exit(3).Code);
        var ended = f.Run("show", "--row", "2092");
        Assert.Contains("rc=3", ended.Output);
        Assert.DoesNotContain("RUNNING", ended.Output);
        Assert.DoesNotContain("test-lane", f.Run("show", "--running").Output);
        Assert.DoesNotContain("test-lane", f.Run("show", "--row", "999").Output);
    }

    [Fact]
    public void ReusedNamePairsExitWithNewestStartAndHidesOlderStart()
    {
        f.CommitBrief();
        Assert.Equal(0, f.Start().Code);
        Assert.Equal(0, f.Exit(1).Code);
        Assert.Equal(0, f.Start().Code);
        Assert.Contains("RUNNING", f.Run("show").Output);
        Assert.Equal(0, f.Exit(0).Code);
        using var doc = JsonDocument.Parse(f.Memory.Events[^1].Detail!);
        Assert.Equal(3, doc.RootElement.GetProperty("startedEventId").GetInt32());
        var show = f.Run("show").Output;
        Assert.Equal(1, show.Split('\n').Count(l => l.Contains("test-lane")));
        Assert.Contains("rc=0", show);
    }

    [Fact]
    public void ExitStillRecordsWhenRowIsDone()
    {
        f.Memory.State = "done";
        Assert.Equal(0, f.Exit(0).Code);
        Assert.Single(f.Memory.Events);
        Assert.Single(f.Memory.Evidence);
    }

    [Fact]
    public void MissingRowDoesNotLoseAnExitEvent()
    {
        f.Memory.State = null;
        var r = f.Exit(9);
        Assert.Equal(0, r.Code);
        Assert.Single(f.Memory.Events);
        Assert.Empty(f.Memory.Evidence);
        Assert.Contains("without Evidence", r.Error);
    }

    [Fact]
    public void ShowDatabaseErrorReturnsOneWithoutPrintingAnEmptyList()
    {
        f.Memory.FailRead = true;
        var r = f.Run("show");
        Assert.Equal(1, r.Code);
        Assert.Equal("", r.Output);
        Assert.Contains("database unavailable", r.Error);
    }

    [Theory]
    [InlineData("start --name L --row 0 --brief B --cwd C")]
    [InlineData("exit --name L --row 2092 --rc nope")]
    [InlineData("exit --name L --row 2092")]
    [InlineData("show --row nope")]
    [InlineData("show --typo")]
    [InlineData("show --row 1 --row 2")]
    public void InvalidArgumentsReturnTwoWithoutWrites(string args)
    {
        Assert.Equal(2, f.Run(args.Split(' ')).Code);
        Assert.Empty(f.Memory.Events);
    }

    [Fact]
    public void GitFailureIsAnErrorNotAClaimThatTheBriefIsUncommitted()
    {
        f.CommitBrief();
        Git.TestRunner.Value = (_, _, _) => new Git.Result(null, null, true);
        try
        {
            var r = f.Start();
            Assert.Equal(1, r.Code);
            Assert.Contains("could not check", r.Error);
            Assert.Empty(f.Memory.Events);
        }
        finally { Git.TestRunner.Value = null; }
    }

    [Fact]
    public void HelpAndDispatcherExposeTheVerbsAndCoverageLimits()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, Cli.Program.Run(["lane", "--help"], output, error));
        foreach (var text in new[] { "lane start", "lane exit", "lane show", "does not", "Same-class", "RUNNING", "newest" })
            Assert.Contains(text, output.ToString());
        Assert.Equal("", error.ToString());
    }

    [Theory]
    [InlineData("Bash")]
    [InlineData("PowerShell")]
    public void LauncherVerbsAreNotRawSqlEvidenceOrBudgetWrites(string tool)
    {
        foreach (var command in new[] { "kor lane start --name L --row 2092 --brief B --cwd C", "kor lane exit --name L --row 2092 --rc 0" })
        {
            Assert.Null(SqlWriteCutGuard.DecideBudget(tool, command, f.Root, _ => false));
            Assert.Equal(WholeGate.DoorKind.None, WholeGate.DoorOf(tool, command, null, _ => null).Kind);
        }
    }
}

internal sealed class LaneFixture : IDisposable
{
    public static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 34, 0, TimeSpan.Zero);
    public string Root { get; } = Path.Combine(BudgetStopTests.Repo(), "obj", "lane-tests", Guid.NewGuid().ToString("N"));
    public string Brief => Path.Combine(Root, "brief.md");
    public string? Session { get; set; } = "launch-session";
    public LaneMemory Memory { get; }
    private readonly object command;

    public static Type Api(string name)
    {
        var type = typeof(BrainDb).Assembly.GetType("Kor.Operations.Framework.Lanes." + name);
        Assert.True(type is not null, "Missing lane API: " + name);
        return type!;
    }

    public LaneFixture(object? store = null)
    {
        var memory = DispatchProxy.Create(Api("ILaneStore"), typeof(LaneMemory));
        Memory = (LaneMemory)memory;
        command = Activator.CreateInstance(Api("LaneCommand"), store ?? memory, (Func<DateTimeOffset>)(() => Now))!;
        Directory.CreateDirectory(Root);
        Git("init");
        Git("config", "user.name", "Lane contract test");
        Git("config", "user.email", "lane-test@example.invalid");
    }

    public string Git(params string[] args)
    {
        var r = Capture.Git.Exec(Root, TimeSpan.FromSeconds(15), args);
        Assert.True(r.Ok, "fixture git failed: " + string.Join(" ", args) + " " + r.Stderr);
        return r.Stdout!;
    }
    public void CommitBrief()
    {
        File.WriteAllText(Brief, "committed brief\n");
        Git("add", "--", "brief.md");
        Git("commit", "-m", "Committed lane test brief");
    }
    public (int Code, string Output, string Error) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        try
        {
            var code = (int)command.GetType().GetMethod("Run")!.Invoke(command,
                [args, output, error, Session, 1234, "TEST-PC"])!;
            return (code, output.ToString(), error.ToString());
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    }
    public (int Code, string Output, string Error) Start() =>
        Run("start", "--name", "test-lane", "--row", "2092", "--brief", Brief, "--cwd", Root, "--model", "opus");
    public (int Code, string Output, string Error) Exit(int rc) =>
        Run("exit", "--name", "test-lane", "--row", "2092", "--rc", rc.ToString());
    public void Dispose()
    {
        var parent = Path.GetFullPath(Path.Combine(BudgetStopTests.Repo(), "obj", "lane-tests")) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(Root).StartsWith(parent, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("fixture escaped workspace");
        if (Directory.Exists(Root))
        {
            foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(Root, recursive: true);
        }
    }
}

public class LaneMemory : DispatchProxy
{
    public string? State = "open";
    public bool FailRead;
    public List<StoredEvent> Events { get; } = new();
    public List<string> Evidence { get; } = new();
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        var a = args!;
        switch (method!.Name)
        {
            case "RowState": return State;
            case "NewestStart": return Events.LastOrDefault(e => e.Outcome == "lane-started"
                && e.Ref == $"lane {a[0]} row {a[1]}")?.Id;
            case "Record":
                var e = BrainStore.Fit((BrainEvent)a[0]!);
                var id = Events.Count + 1;
                Events.Add(new StoredEvent(id, LaneFixture.Now, e.Module, e.Kind, e.Repo, e.Commit, e.Ref, e.Outcome,
                    e.Detail, e.Actor, e.Session));
                if (a[2] is string prefix) Evidence.Add(prefix + $" (event #{id})");
                return id;
            case "ReadEvents":
                if (FailRead) throw new InvalidOperationException("database unavailable");
                return Events.Where(e => a[0] is null || JsonDocument.Parse(e.Detail!).RootElement.GetProperty("row").GetInt32() == (int)a[0]!).ToArray();
            default: throw new InvalidOperationException("Unexpected lane store operation: " + method.Name);
        }
    }
}
