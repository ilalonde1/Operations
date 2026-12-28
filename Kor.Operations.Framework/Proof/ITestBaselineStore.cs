namespace Kor.Operations.Framework.Proof;

/// <summary>
/// Migration 193's three tables and reviewed view, within one caller-owned unit of work. The SQL implementation uses
/// BrainDb; tests use an in-memory implementation. No operation deletes history or commits the caller's transaction.
/// </summary>
public interface ITestBaselineStore
{
    IReadOnlyList<TestBaselineRow> ListBaselines(string repo, string line, string? project, bool reviewedOnly);
    TestBaselineRow? GetBaseline(int id);
    int AddBaseline(TestBaselineRow row);
    void ReviewBaseline(int id, string session);
    void RetireBaseline(int id, string by, string because);
    int InsertRun(RecordedTestRun run);
    void UpsertResult(StoredTestResult result);
    /// <summary>The newest run of this repo, commit and project with exactly this filter (null = a full run), byte for byte;
    /// <paramref name="completeOnly"/> passes over one that was aborted or has gaps.</summary>
    RecordedTestRun? LatestFullRun(string repo, string sha, string project, string? filter = null, bool completeOnly = false);
    IReadOnlyList<StoredTestResult> ReadResults(string repo, string sha, string project);
    IReadOnlyList<RecordedTestRun> UnlandedRuns(string repo);
    void MarkLanded(int id);
}

public sealed record TestBaselineRow
{
    public int Id { get; init; }
    public string Repo { get; init; } = "";
    public string Line { get; init; } = "";
    public string Project { get; init; } = "";
    public string TestName { get; init; } = "";
    public string Reason { get; init; } = "";
    public int BoardRowId { get; init; }
    public string AddedSession { get; init; } = "";
    public string? ReviewedSession { get; init; }
    public DateTimeOffset? RetiredAtUtc { get; init; }
    public string? RetiredBy { get; init; }
    public string? RetiredBecause { get; init; }
}

public sealed record RecordedTestRun
{
    public int Id { get; init; }
    public string Repo { get; init; } = "";
    public string Sha { get; init; } = "";
    public string Project { get; init; } = "";
    public string? Filter { get; init; }
    public int Results { get; init; }
    public int Passed { get; init; }
    public int Failed { get; init; }
    public int NotRun { get; init; }
    public bool Complete { get; init; }
    public string? Gaps { get; init; }
    public string TrxPath { get; init; } = "";
    public string TrxSha256 { get; init; } = "";
    public string Session { get; init; } = "";
    public DateTimeOffset RecordedAtUtc { get; init; }
    public DateTimeOffset? LandedAtUtc { get; init; }
}

public sealed record StoredTestResult
{
    public string Repo { get; init; } = "";
    public string Sha { get; init; } = "";
    public string Project { get; init; } = "";
    public string TestName { get; init; } = "";
    public string Outcome { get; init; } = "";
    public int RunId { get; init; }
}
