using System.Collections;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Xml.Linq;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Proof;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Reviewed-baseline contract cases, executable on the unmodified base via reflection: absence of the new API is RED,
/// not a compiler error. The proxy is an in-memory implementation of the production store interface.
/// Covers review state, completeness, run identity, copy integrity, upserts and ancestry. Does not prove SQL permissions,
/// FS01 availability, or that a passing test asserted anything. Live cases below cover the SQL when 193 exists.
/// </summary>
public sealed class TestBaselineCases : IDisposable
{
    private readonly BaselineFixture f = new();
    public void Dispose() => f.Dispose();

    [Theory]
    [InlineData("reviewed", 0)]
    [InlineData("unreviewed", 1)]
    [InlineData("retired", 1)]
    public void OnlyLiveReviewedRowsAllowAFailure(string state, int exit)
    {
        f.Seed("Known", state);
        var r = f.Compare(f.Trx(("Known", "Failed")));
        Assert.Equal(exit, r.Exit);
        Assert.StartsWith(exit == 0 ? "NO NEW FAILURES" : "NEW FAILURES", r.Verdict);
        if (state == "unreviewed") Assert.Contains(r.Lines, l => l.Contains("not counted until reviewed"));
    }

    [Fact]
    public void ANewFailingNameIsNotAllowedByAnotherReviewedName()
    {
        f.Seed("Known");
        var r = f.Compare(f.Trx(("New", "Failed")));
        Assert.Equal(1, r.Exit);
        Assert.Contains(r.Lines, l => l.Contains("NEW FAILURE: New"));
    }

    [Fact]
    public void AReviewedTestNowPassingNamesItsRetirementCommand()
    {
        var id = f.Seed("Known");
        var r = f.Compare(f.Trx(("Known", "Passed")));
        Assert.Equal(0, r.Exit);
        Assert.Contains(r.Lines, l => l.Contains($"retire it: kor baseline retire {id}"));
    }

    [Theory]
    [InlineData("NotExecuted")]
    [InlineData("Unknown")]
    public void SkippedOrUnknownDoesNotSuggestRetirement(string outcome)
    {
        f.Seed("Known");
        Assert.DoesNotContain(f.Compare(f.Trx(("Known", outcome))).Lines, l => l.Contains("retire it:"));
    }

    [Fact]
    public void AnAbortedRunRemainsIncompleteEvenWithAllowedFailures()
    {
        f.Seed("Known");
        var path = f.Trx(("Known", "Failed"));
        var doc = XDocument.Load(path);
        XNamespace ns = doc.Root!.Name.Namespace;
        doc.Root.Add(new XElement(ns + "RunInfos", new XElement(ns + "RunInfo", new XElement(ns + "Text", "The active test run was aborted"))));
        doc.Save(path);
        Assert.StartsWith("INCOMPLETE", f.Compare(path).Verdict);
    }

    [Fact]
    public void BlameSequenceAndCounterGapsArePreserved()
    {
        var path = f.Trx(("Known", "Passed"));
        var sequence = Path.Combine(f.Root, "sequence.xml");
        File.WriteAllText(sequence, "<TestSequence><Test Name=\"Hung\" Completed=\"False\" /></TestSequence>");
        Assert.StartsWith("INCOMPLETE", f.Call<TestDiff.Result>("CompareFile", "R", "main", path, "P", sequence).Verdict);
        var doc = XDocument.Load(path);
        doc.Descendants().Single(e => e.Name.LocalName == "Counters").SetAttributeValue("total", 2);
        doc.Save(path);
        Assert.Contains(f.Compare(path).Lines, l => l.Contains("COUNTERS"));
    }

    [Fact]
    public void DuplicateNamesKeepTheirWorstOutcome()
    {
        Assert.Equal(1, f.Compare(f.Trx(("Repeated", "Failed"), ("Repeated", "Passed"))).Exit);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(@"C:\store")]
    [InlineData(@"\\KOR-FS01-other\share")]
    [InlineData(@"\\KOR-FS01\share\..\escape")]
    public void InvalidStoreIsRefusedBeforeAnyCopyOrStoreWrite(string? root)
    {
        var path = f.Trx(("T", "Passed"));
        Assert.ThrowsAny<ArgumentException>(() => f.Record(path, root: root));
        Assert.Empty(f.Memory.Runs);
        Assert.Empty(f.Memory.Results);
        Assert.Equal(0, f.Copies);
    }

    [Fact]
    public void RecordedCopyHasTheSourcesSha256AndAPointerUnderTheStore()
    {
        var path = f.Trx(("T", "Passed"));
        f.Record(path);
        var run = Assert.Single(f.Memory.Runs);
        var expected = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        Assert.Equal(expected, BaselineFixture.Get<string>(run, "TrxSha256"));
        Assert.Matches(@"^\\\\KOR-FS01\\tests\\R\\a{40}\\P-\d{8}T\d{6}Z\.trx$", BaselineFixture.Get<string>(run, "TrxPath"));
        Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(f.LastCopy!));
    }

    [Fact]
    public void AChangedCopyIsRefusedWithoutDatabaseWrites()
    {
        f.CorruptCopy = true;
        Assert.ThrowsAny<IOException>(() => f.Record(f.Trx(("T", "Passed"))));
        Assert.Empty(f.Memory.Runs);
        Assert.Empty(f.Memory.Results);
    }

    [Fact]
    public void SecondFullRunUpsertsByNameAndAnAbsentNameKeepsItsRunId()
    {
        var first = f.Record(f.Trx(("A", "Failed"), ("Absent", "Passed")));
        var second = f.Record(f.Trx(("A", "Passed")));
        Assert.Equal(2, f.Memory.Results.Count);
        Assert.Equal("Passed", BaselineFixture.Get<string>(f.Result("A"), "Outcome"));
        Assert.Equal(second, BaselineFixture.Get<int>(f.Result("A"), "RunId"));
        Assert.Equal(first, BaselineFixture.Get<int>(f.Result("Absent"), "RunId"));
    }

    [Fact]
    public void FilteredRunTouchesOnlyTheNamesItRan()
    {
        var first = f.Record(f.Trx(("A", "Failed"), ("B", "Failed")));
        var second = f.Record(f.Trx(("A", "Passed")), filter: "FullyQualifiedName=A");
        Assert.Equal(first, BaselineFixture.Get<int>(f.Result("B"), "RunId"));
        Assert.Equal(second, BaselineFixture.Get<int>(f.Result("A"), "RunId"));
        Assert.Equal("FullyQualifiedName=A", BaselineFixture.Get<string>(f.Memory.Runs.Last(), "Filter"));
    }

    [Fact]
    public void CommitComparisonIgnoresANewerFilteredRun()
    {
        f.Seed("Known");
        f.Record(f.Trx(("Known", "Failed")));
        f.Record(f.Trx(("OnlyFiltered", "Failed")), filter: "FullyQualifiedName=OnlyFiltered");
        var r = f.Commit();
        Assert.Equal(0, r.Exit);
        Assert.DoesNotContain(r.Lines, l => l.Contains("NEW FAILURE: OnlyFiltered"));
    }

    [Fact]
    public void FilteredOnlyCommitCannotStandForAFullRun()
    {
        f.Record(f.Trx(("T", "Passed")), filter: "T");
        Assert.ThrowsAny<InvalidOperationException>(() => f.Commit());
    }

    [Fact]
    public void OverwrittenFullRunResultsAreIncompleteNeverBorrowedFromAFilteredRun()
    {
        f.Record(f.Trx(("T", "Failed")));
        f.Record(f.Trx(("T", "Passed")), filter: "T");
        Assert.StartsWith("INCOMPLETE", f.Commit().Verdict);
    }

    [Fact]
    public void StoredIncompleteFlagAndReasonsSurviveCommitComparison()
    {
        f.Record(f.Trx(("T", "Passed")));
        BaselineFixture.Set(f.Memory.Runs[0], "Complete", false);
        BaselineFixture.Set(f.Memory.Runs[0], "Gaps", "RUN ABORTED: host crashed");
        var r = f.Commit();
        Assert.StartsWith("INCOMPLETE", r.Verdict);
        Assert.Contains(r.Lines, l => l.Contains("host crashed"));
    }

    [Fact]
    public void ReviewByAddingSessionNamesTheConstraintAndDoesNotReview()
    {
        var id = f.Add("adder");
        var error = Assert.ThrowsAny<InvalidOperationException>(() => f.Call<object?>("Review", id, "adder"));
        Assert.Contains("CK_TestBaseline_Fresh", error.Message);
        Assert.Null(BaselineFixture.Get<string?>(Assert.Single(f.Memory.Baselines), "ReviewedSession"));
    }

    [Fact]
    public void FreshReviewAndRetirementKeepTheRowAndListItsState()
    {
        var id = f.Add("adder");
        Assert.Contains(f.Call<IReadOnlyList<string>>("List", "R", "main"), l => l.Contains("unreviewed") && l.Contains("1984"));
        f.Call<object?>("Review", id, "reviewer");
        Assert.Contains(f.Call<IReadOnlyList<string>>("List", "R", "main"), l => l.Contains("reviewed"));
        f.Call<object?>("Retire", id, "retirer", "The owner has fixed this failing test.");
        var row = Assert.Single(f.Memory.Baselines);
        Assert.Equal("retirer", BaselineFixture.Get<string>(row, "RetiredBy"));
        Assert.NotNull(BaselineFixture.Get<DateTimeOffset?>(row, "RetiredAtUtc"));
        Assert.Empty(f.Call<IReadOnlyList<string>>("List", "R", "main"));
    }

    [Fact]
    public void ProjectInferenceCannotUseAnotherProjectsAllowance()
    {
        f.Seed("T", project: "Other");
        Assert.Equal(1, f.Call<TestDiff.Result>("CompareFile", "R", "main", f.Trx(("T", "Failed")), null, null).Exit);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(128, -1)]
    public void LandedUsesFs01TipAndDistinguishesNonAncestorFromGitFailure(int code, int count)
    {
        f.Record(f.Trx(("T", "Passed")));
        var calls = new List<string[]>();
        Git.TestRunner.Value = (_, _, args) =>
        {
            calls.Add(args);
            return args[0] == "ls-remote"
                ? new Git.Result(0, new string('b', 40) + "\trefs/heads/main\n", false)
                : new Git.Result(args[0] == "merge-base" ? code : 0, "", false);
        };
        try
        {
            if (count < 0) Assert.ThrowsAny<InvalidOperationException>(() => f.Call<int>("Landed", "R", "main", f.Root));
            else Assert.Equal(count, f.Call<int>("Landed", "R", "main", f.Root));
            Assert.Contains(calls, a => a.Contains("fs01") && a.Contains("refs/heads/main"));
            Assert.Contains(calls, a => a.SequenceEqual(new[] { "merge-base", "--is-ancestor", BaselineFixture.Sha, new string('b', 40) }));
            Assert.Equal(count == 1, BaselineFixture.Get<DateTimeOffset?>(Assert.Single(f.Memory.Runs), "LandedAtUtc") is not null);
        }
        finally { Git.TestRunner.Value = null; }
    }
}

/// <summary>Reflection is confined to this test adapter so commit A executes red before the production API exists.</summary>
internal sealed class BaselineFixture : IDisposable
{
    public const string Sha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    public const string StoreRoot = @"\\KOR-FS01\tests";
    public readonly string Root = Path.Combine(AppContext.BaseDirectory, "baseline-cases", Guid.NewGuid().ToString("N"));
    public readonly BaselineMemory Memory;
    private readonly object service;
    public int Copies;
    public bool CorruptCopy;
    public string? LastCopy;
    private int tick;
    public BaselineFixture(object? store = null)
    {
        var api = Api("TestBaselineService");
        var proxy = DispatchProxy.Create(Api("ITestBaselineStore"), typeof(BaselineMemory));
        Memory = (BaselineMemory)proxy;
        service = Activator.CreateInstance(api, store ?? proxy, (Func<DateTimeOffset>)(() => new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(tick++)))!;
        Directory.CreateDirectory(Root);
    }
    public static Type Api(string name)
    {
        var type = typeof(TestDiff).Assembly.GetType("Kor.Operations.Framework.Proof." + name);
        Assert.True(type is not null, "Missing reviewed-baseline API: " + name);
        return type!;
    }
    public static object Row(string name, params (string Key, object? Value)[] values)
    {
        var row = Activator.CreateInstance(Api(name))!;
        foreach (var (key, value) in values) Set(row, key, value);
        return row;
    }
    public static void Set(object row, string key, object? value) => row.GetType().GetProperty(key)!.SetValue(row, value);
    public static T Get<T>(object row, string key) => (T)row.GetType().GetProperty(key)!.GetValue(row)!;
    public T Call<T>(string name, params object?[] args)
    {
        try { return (T)service.GetType().GetMethod(name)!.Invoke(service, args)!; }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    }
    public string Trx(params (string Name, string Outcome)[] rows)
    {
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        var path = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".trx");
        new XDocument(new XElement(ns + "TestRun",
            new XElement(ns + "Results", rows.Select(r => new XElement(ns + "UnitTestResult", new XAttribute("testName", r.Name), new XAttribute("outcome", r.Outcome)))),
            new XElement(ns + "TestDefinitions", rows.Select(r => new XElement(ns + "UnitTest", new XAttribute("name", r.Name), new XAttribute("storage", "P.dll")))),
            new XElement(ns + "ResultSummary", new XElement(ns + "Counters", new XAttribute("total", rows.Length))))).Save(path);
        return path;
    }
    public int Seed(string test, string state = "reviewed", string project = "P")
    {
        var id = Memory.Baselines.Count + 1;
        Memory.Baselines.Add(Row("TestBaselineRow", ("Id", id), ("Repo", "R"), ("Line", "main"), ("Project", project),
            ("TestName", test), ("Reason", "An owned failure with a reviewed reason."), ("BoardRowId", 1984),
            ("AddedSession", "adder"), ("ReviewedSession", state == "unreviewed" ? null : "reviewer"),
            ("RetiredAtUtc", state == "retired" ? DateTimeOffset.UtcNow : null)));
        return id;
    }
    public int Add(string session) => Call<int>("Add", "R", "main", "P", "T", 1984, "An owned failure needing a fresh review.", session);
    public TestDiff.Result Compare(string path) => Call<TestDiff.Result>("CompareFile", "R", "main", path, "P", null);
    public TestDiff.Result Commit() => Call<TestDiff.Result>("CompareCommit", "R", "main", Sha, "P");
    public object Result(string name) => Memory.Results.Single(r => Get<string>(r, "TestName") == name);
    public int Record(string path, string? filter = null, string? root = StoreRoot) =>
        Call<int>("Record", path, "R", Sha, "P", filter, null, root, "test-session", (Func<string, string, string>)Copy);
    private string Copy(string source, string destination)
    {
        Copies++;
        LastCopy = Path.Combine(Root, "copy-" + Copies + ".trx");
        File.Copy(source, LastCopy);
        if (CorruptCopy) File.AppendAllText(LastCopy, "corruption");
        return LastCopy;
    }
    public void Dispose()
    {
        if (Directory.Exists(Root)) Directory.Delete(Root, true);
    }
}

/// <summary>Only storage semantics; comparison, validation and record orchestration run in production code.</summary>
public class BaselineMemory : DispatchProxy
{
    public readonly List<object> Baselines = new(), Runs = new(), Results = new();
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        var a = args!;
        T G<T>(object r, string p) => BaselineFixture.Get<T>(r, p);
        object List(IEnumerable<object> rows)
        {
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(method!.ReturnType.GetGenericArguments()[0]))!;
            foreach (var row in rows) list.Add(row);
            return list;
        }
        bool Key(object r) => G<string>(r, "Repo") == (string)a[0]! && G<string>(r, "Sha") == (string)a[1]! && G<string>(r, "Project") == (string)a[2]!;
        switch (method!.Name)
        {
            case "ListBaselines":
                // Model the SQL store's case-insensitive scope lookup; test names remain ordinal.
                return List(Baselines.Where(r => string.Equals(G<string>(r, "Repo"), (string)a[0]!, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(G<string>(r, "Line"), (string)a[1]!, StringComparison.OrdinalIgnoreCase)
                    && (a[2] is null || string.Equals(G<string>(r, "Project"), (string)a[2]!, StringComparison.OrdinalIgnoreCase))
                    && G<DateTimeOffset?>(r, "RetiredAtUtc") is null
                    && (!(bool)a[3]! || G<string?>(r, "ReviewedSession") is not null)));
            case "GetBaseline": return Baselines.SingleOrDefault(r => G<int>(r, "Id") == (int)a[0]!);
            case "AddBaseline":
                BaselineFixture.Set(a[0]!, "Id", Baselines.Count + 1); Baselines.Add(a[0]!); return Baselines.Count;
            case "ReviewBaseline":
                BaselineFixture.Set(Baselines.Single(r => G<int>(r, "Id") == (int)a[0]!), "ReviewedSession", a[1]); return null;
            case "RetireBaseline":
                var row = Baselines.Single(r => G<int>(r, "Id") == (int)a[0]!);
                BaselineFixture.Set(row, "RetiredAtUtc", DateTimeOffset.UtcNow);
                BaselineFixture.Set(row, "RetiredBy", a[1]); BaselineFixture.Set(row, "RetiredBecause", a[2]); return null;
            case "InsertRun":
                BaselineFixture.Set(a[0]!, "Id", Runs.Count + 1); Runs.Add(a[0]!); return Runs.Count;
            case "UpsertResult":
                var value = a[0]!;
                Results.RemoveAll(r => new[] { "Repo", "Sha", "Project", "TestName" }.All(p => G<string>(r, p) == G<string>(value, p)));
                Results.Add(value); return null;
            case "LatestFullRun": return Runs.LastOrDefault(r => Key(r) && G<string?>(r, "Filter") is null);
            case "ReadResults": return List(Results.Where(Key));
            case "UnlandedRuns": return List(Runs.Where(r => G<string>(r, "Repo") == (string)a[0]! && G<DateTimeOffset?>(r, "LandedAtUtc") is null));
            case "MarkLanded":
                BaselineFixture.Set(Runs.Single(r => G<int>(r, "Id") == (int)a[0]!), "LandedAtUtc", DateTimeOffset.UtcNow); return null;
            default: throw new InvalidOperationException("Unexpected store operation: " + method.Name);
        }
    }
}

