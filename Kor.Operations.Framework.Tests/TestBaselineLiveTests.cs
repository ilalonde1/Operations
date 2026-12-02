using Kor.Operations.Framework.Proof;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Kor.Operations.Framework.Tests;

public sealed class TestBaselineDatabaseFactAttribute : FactAttribute
{
    private static readonly Lazy<bool> Present = new(() =>
    {
        using var db = BrainDb.OpenRead(KorStandardsConnection.Login.Brain, snapshot: false);
        using var command = db.Command("SELECT OBJECT_ID(N'brain.TestBaseline')");
        return command.ExecuteScalar() is not DBNull;
    });

    public TestBaselineDatabaseFactAttribute()
    {
        if (!Present.Value) Skip = "brain.TestBaseline does not exist (migration 193 not applied)";
    }
}

/// <summary>Real migration-193 tables, always rolled back. Does not provision the migration, share or reviews.</summary>
[Collection(LiveDb.Name)]
public sealed class TestBaselineLiveTests
{
    private static object Store(BrainDb db) => Activator.CreateInstance(BaselineFixture.Api("SqlTestBaselineStore"), db)!;
    private static string Repo() => "zz-test-baseline-" + Guid.NewGuid().ToString("N");
    private static int Count(BrainDb db, string table, string repo)
    {
        using var c = db.Command("SELECT COUNT(*) FROM brain." + table + " WHERE Repo=@r");
        c.Parameters.AddWithValue("@r", repo);
        return (int)c.ExecuteScalar()!;
    }
    private static void NothingKept(string repo)
    {
        using var db = BrainDb.OpenRead(KorStandardsConnection.Login.Brain, snapshot: false);
        Assert.Equal(0, Count(db, "TestBaseline", repo));
        Assert.Equal(0, Count(db, "TestRun", repo));
        Assert.Equal(0, Count(db, "TestResult", repo));
    }

    [TestBaselineDatabaseFact]
    public void ReviewViewAndRetirementUseTheRealTablesWithoutKeepingRows()
    {
        var repo = Repo();
        using (var db = BrainDb.OpenRolledBack())
        using (var f = new BaselineFixture(Store(db)))
        {
            var id = f.Call<int>("Add", repo, "main", "P", "T", 1984, "Live contract case; its transaction always rolls back.", "adder");
            Assert.Equal(0, Count(db, "vw_TestBaselineNow", repo));
            f.Call<object?>("Review", id, "reviewer");
            Assert.Equal(1, Count(db, "vw_TestBaselineNow", repo));
            f.Call<object?>("Retire", id, "retirer", "Live retirement case; the transaction rolls back.");
            Assert.Equal(0, Count(db, "vw_TestBaselineNow", repo));
            Assert.Equal(1, Count(db, "TestBaseline", repo));
        }
        NothingKept(repo);
    }

    [TestBaselineDatabaseFact]
    public void DatabaseItselfNamesTheFreshReviewConstraint()
    {
        var repo = Repo();
        using (var db = BrainDb.OpenRolledBack())
        using (var f = new BaselineFixture(Store(db)))
        {
            var id = f.Call<int>("Add", repo, "main", "P", "T", 1984, "Live constraint case; its transaction always rolls back.", "adder");
            using var c = db.Command("UPDATE brain.TestBaseline SET ReviewedSession=AddedSession, ReviewedAtUtc=SYSDATETIMEOFFSET() WHERE Id=@id");
            c.Parameters.AddWithValue("@id", id);
            var e = Assert.Throws<SqlException>(() => c.ExecuteNonQuery());
            Assert.Contains("CK_TestBaseline_Fresh", e.Message);
        }
        NothingKept(repo);
    }

    [TestBaselineDatabaseFact]
    public void FullAndFilteredRecordsUpsertOnlyTheirNamesInsideOneRolledBackUnit()
    {
        var repo = Repo();
        using (var db = BrainDb.OpenRolledBack())
        using (var f = new BaselineFixture(Store(db)))
        {
            string Copy(string source, string destination)
            {
                var local = Path.Combine(f.Root, Guid.NewGuid().ToString("N") + ".trx");
                File.Copy(source, local);
                return local;
            }
            int Record(string path, string? filter) => f.Call<int>("Record", path, repo, BaselineFixture.Sha, "P", filter, null,
                BaselineFixture.StoreRoot, "live-test", (Func<string, string, string>)Copy);
            var first = Record(f.Trx(("T", "Failed"), ("Absent", "Passed")), null);
            var second = Record(f.Trx(("T", "Passed")), null);
            var third = Record(f.Trx(("T", "Failed")), "T");
            Assert.Equal(3, Count(db, "TestRun", repo));
            Assert.Equal(2, Count(db, "TestResult", repo));
            using var c = db.Command("SELECT TestName, Outcome, RunId FROM brain.TestResult WHERE Repo=@r ORDER BY TestName");
            c.Parameters.AddWithValue("@r", repo);
            using var reader = c.ExecuteReader();
            Assert.True(reader.Read());
            Assert.Equal("Absent", reader.GetString(0));
            Assert.Equal(first, reader.GetInt32(2));
            Assert.True(reader.Read());
            Assert.Equal("Failed", reader.GetString(1));
            Assert.Equal(third, reader.GetInt32(2));
            Assert.NotEqual(first, second);
            Assert.False(reader.Read());
        }
        NothingKept(repo);
    }
}

public sealed class TestBaselineCliTests
{
    [Theory]
    [InlineData("testrun")]
    [InlineData("baseline")]
    [InlineData("testdiff")]
    public void HelpNamesCoverageLimitsAndASameClassMiss(string verb)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        Assert.Equal(0, Cli.Program.Run(new[] { verb, "--help" }, output, error));
        var text = output.ToString();
        Assert.Contains("compares", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("does not", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("same-class", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("", error.ToString());
    }
}

