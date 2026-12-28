using Microsoft.Data.SqlClient;

namespace Kor.Operations.Framework.Proof;

/// <summary>
/// Migration 193 adapter, exclusively through BrainDb as korbrain_app. Never commits or deletes. Read callers use
/// BrainDb.Read's snapshot; recording callers own one transaction for TestRun and every TestResult upsert.
/// </summary>
public sealed class SqlTestBaselineStore(BrainDb db) : ITestBaselineStore
{
    private static void Bind(SqlCommand command, params (string Name, object? Value)[] values)
    {
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
    }

    private const string BaselineColumns = "Id, Repo, Line, Project, TestName, Reason, BoardRowId, AddedSession, ReviewedSession";

    public IReadOnlyList<TestBaselineRow> ListBaselines(string repo, string line, string? project, bool reviewedOnly)
    {
        using var c = db.Command("SELECT " + BaselineColumns + " FROM brain."
            + (reviewedOnly ? "vw_TestBaselineNow" : "TestBaseline")
            + " WHERE Repo=@r AND Line=@l AND (@p IS NULL OR Project=@p)"
            + (reviewedOnly ? "" : " AND RetiredAtUtc IS NULL") + " ORDER BY Id");
        Bind(c, ("@r", repo), ("@l", line), ("@p", project));
        using var reader = c.ExecuteReader();
        var rows = new List<TestBaselineRow>();
        while (reader.Read()) rows.Add(Baseline(reader));
        return rows;
    }

    private static TestBaselineRow Baseline(SqlDataReader r) => new()
    {
        Id = r.GetInt32(0), Repo = r.GetString(1), Line = r.GetString(2), Project = r.GetString(3),
        TestName = r.GetString(4), Reason = r.GetString(5), BoardRowId = r.GetInt32(6),
        AddedSession = r.GetString(7), ReviewedSession = r.IsDBNull(8) ? null : r.GetString(8)
    };

    public TestBaselineRow? GetBaseline(int id)
    {
        using var c = db.Command("SELECT " + BaselineColumns
            + ", RetiredAtUtc, RetiredBy, RetiredBecause FROM brain.TestBaseline WITH (UPDLOCK) WHERE Id=@id");
        Bind(c, ("@id", id));
        using var r = c.ExecuteReader();
        return r.Read() ? Baseline(r) with
        {
            RetiredAtUtc = r.IsDBNull(9) ? null : r.GetDateTimeOffset(9),
            RetiredBy = r.IsDBNull(10) ? null : r.GetString(10),
            RetiredBecause = r.IsDBNull(11) ? null : r.GetString(11)
        } : null;
    }

    public int AddBaseline(TestBaselineRow row)
    {
        using var c = db.Command("""
            DECLARE @id TABLE (Id int);
            INSERT brain.TestBaseline (Repo, Line, Project, TestName, Reason, BoardRowId, AddedSession)
            OUTPUT INSERTED.Id INTO @id VALUES (@r,@l,@p,@n,@reason,@row,@session);
            SELECT Id FROM @id;
            """);
        Bind(c, ("@r", row.Repo), ("@l", row.Line), ("@p", row.Project), ("@n", row.TestName),
            ("@reason", row.Reason), ("@row", row.BoardRowId), ("@session", row.AddedSession));
        return (int)c.ExecuteScalar()!;
    }

    public void ReviewBaseline(int id, string session)
    {
        using var c = db.Command("""
            UPDATE brain.TestBaseline SET ReviewedSession=@s, ReviewedAtUtc=SYSDATETIMEOFFSET()
            WHERE Id=@id AND RetiredAtUtc IS NULL AND ReviewedSession IS NULL;
            IF @@ROWCOUNT <> 1 THROW 51934, 'baseline is absent, retired or already reviewed', 1;
            """);
        Bind(c, ("@s", session), ("@id", id));
        c.ExecuteNonQuery(); // CK_TestBaseline_Fresh remains the authority, also for direct writers.
    }

    public void RetireBaseline(int id, string by, string because)
    {
        using var c = db.Command("""
            UPDATE brain.TestBaseline SET RetiredAtUtc=SYSDATETIMEOFFSET(), RetiredBy=@by, RetiredBecause=@why
            WHERE Id=@id AND RetiredAtUtc IS NULL;
            IF @@ROWCOUNT <> 1 THROW 51934, 'baseline is absent or already retired', 1;
            """);
        Bind(c, ("@id", id), ("@by", by), ("@why", because));
        c.ExecuteNonQuery();
    }

    public int InsertRun(RecordedTestRun run)
    {
        using var c = db.Command("""
            DECLARE @lock int, @resource nvarchar(255) = N'testrun:' +
                CONVERT(varchar(64), HASHBYTES('SHA2_256', @r + NCHAR(0) + @s + NCHAR(0) + @p), 2);
            EXEC @lock=sys.sp_getapplock @Resource=@resource, @LockMode='Exclusive',
                @LockOwner='Transaction', @LockTimeout=10000;
            IF @lock < 0 THROW 51934, 'testrun record could not lock this commit/project', 1;
            DECLARE @id TABLE (Id int);
            INSERT brain.TestRun (Repo,Sha,Project,Filter,Results,Passed,Failed,NotRun,Complete,Gaps,TrxPath,TrxSha256,Session)
            OUTPUT INSERTED.Id INTO @id VALUES (@r,@s,@p,@f,@results,@passed,@failed,@notrun,@complete,@gaps,@path,@hash,@session);
            SELECT Id FROM @id;
            """);
        Bind(c, ("@r", run.Repo), ("@s", run.Sha), ("@p", run.Project), ("@f", run.Filter),
            ("@results", run.Results), ("@passed", run.Passed), ("@failed", run.Failed), ("@notrun", run.NotRun),
            ("@complete", run.Complete), ("@gaps", run.Gaps), ("@path", run.TrxPath), ("@hash", run.TrxSha256), ("@session", run.Session));
        return (int)c.ExecuteScalar()!;
    }

    public void UpsertResult(StoredTestResult result)
    {
        using var c = db.Command("""
            UPDATE brain.TestResult WITH (UPDLOCK, SERIALIZABLE)
            SET Outcome=@o, RunId=@id, UpdatedAtUtc=SYSDATETIMEOFFSET()
            WHERE Repo=@r AND Sha=@s AND Project=@p
              AND NameHash=CAST(HASHBYTES('SHA2_256',@n) AS binary(32)) AND TestName=@n;
            IF @@ROWCOUNT=0
                INSERT brain.TestResult (Repo,Sha,Project,TestName,Outcome,RunId) VALUES (@r,@s,@p,@n,@o,@id);
            """);
        Bind(c, ("@r", result.Repo), ("@s", result.Sha), ("@p", result.Project),
            ("@n", result.TestName), ("@o", result.Outcome), ("@id", result.RunId));
        c.ExecuteNonQuery();
    }

    private const string RunColumns =
        "Id,Repo,Sha,Project,Filter,Results,Passed,Failed,NotRun,Complete,Gaps,TrxPath,TrxSha256,Session,RecordedAtUtc,LandedAtUtc";

    private static RecordedTestRun Run(SqlDataReader r) => new()
    {
        Id = r.GetInt32(0), Repo = r.GetString(1), Sha = r.GetString(2), Project = r.GetString(3),
        Filter = r.IsDBNull(4) ? null : r.GetString(4), Results = r.GetInt32(5), Passed = r.GetInt32(6),
        Failed = r.GetInt32(7), NotRun = r.GetInt32(8), Complete = r.GetBoolean(9),
        Gaps = r.IsDBNull(10) ? null : r.GetString(10), TrxPath = r.GetString(11), TrxSha256 = r.GetString(12),
        Session = r.GetString(13), RecordedAtUtc = r.GetDateTimeOffset(14), LandedAtUtc = r.IsDBNull(15) ? null : r.GetDateTimeOffset(15)
    };

    public RecordedTestRun? LatestFullRun(string repo, string sha, string project, string? filter = null, bool completeOnly = false)
    {
        using var c = db.Command("SELECT TOP (1) " + RunColumns
            + " FROM brain.TestRun WHERE Repo=@r AND Sha=@s AND Project=@p AND "
            + (filter is null ? "Filter IS NULL" : "CAST(Filter AS varbinary(1600))=CAST(CAST(@f AS nvarchar(800)) AS varbinary(1600))")   // no collation, no trailing blanks ignored
            + (completeOnly ? " AND Complete=1" : "") + " ORDER BY RecordedAtUtc DESC,Id DESC");
        Bind(c, ("@r", repo), ("@s", sha), ("@p", project));
        if (filter is not null) Bind(c, ("@f", filter));
        using var r = c.ExecuteReader();
        return r.Read() ? Run(r) : null;
    }

    public IReadOnlyList<StoredTestResult> ReadResults(string repo, string sha, string project)
    {
        using var c = db.Command("SELECT TestName,Outcome,RunId FROM brain.TestResult WHERE Repo=@r AND Sha=@s AND Project=@p ORDER BY Id");
        Bind(c, ("@r", repo), ("@s", sha), ("@p", project));
        using var r = c.ExecuteReader();
        var rows = new List<StoredTestResult>();
        while (r.Read()) rows.Add(new StoredTestResult
        {
            Repo = repo, Sha = sha, Project = project, TestName = r.GetString(0), Outcome = r.GetString(1), RunId = r.GetInt32(2)
        });
        return rows;
    }

    public IReadOnlyList<RecordedTestRun> UnlandedRuns(string repo)
    {
        using var c = db.Command("SELECT " + RunColumns + " FROM brain.TestRun WHERE Repo=@r AND LandedAtUtc IS NULL ORDER BY Id");
        Bind(c, ("@r", repo));
        using var r = c.ExecuteReader();
        var rows = new List<RecordedTestRun>();
        while (r.Read()) rows.Add(Run(r));
        return rows;
    }

    public void MarkLanded(int id)
    {
        using var c = db.Command("UPDATE brain.TestRun SET LandedAtUtc=SYSDATETIMEOFFSET() WHERE Id=@id AND LandedAtUtc IS NULL");
        Bind(c, ("@id", id));
        c.ExecuteNonQuery();
    }
}
