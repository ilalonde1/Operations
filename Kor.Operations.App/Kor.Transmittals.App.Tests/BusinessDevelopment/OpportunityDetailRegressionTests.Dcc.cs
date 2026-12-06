using System.Data;
using Kor.Opportunities.Data.Ingestion.Scraping;
using Kor.Opportunities.Worker.Services;
using Microsoft.Data.SqlClient;
using Xunit;

// Offline command/parameter and selector contracts, plus CLI argument parsing.
// No SQL or LocalDB is used. These tests do not prove schema compatibility, SQL
// execution, affected rows, persisted values, trigger behavior, or concurrency.
// A trigger overwriting a decision field would escape this suite.
namespace Kor.Operations.App.Tests.BusinessDevelopment;

public sealed partial class OpportunityDetailRegressionTests
{
    private static LiveDetailResult DccFixture(string prefix)
    {
        var directory = Path.Combine(BdDirectorBuildersRegressionTests.RepoRoot(), "Kor.Opportunities.Data.Tests", "Fixtures", "Dcc");
        return MerxDccLiveDetailExtractor.ParseHtml(File.ReadAllText(Directory.GetFiles(directory, prefix + "*.html").Single()));
    }

    // These tests call the command builder used by PersistAsync and inspect its SQL and typed values.
    // They cover repair/default branching, nulls, source guards and expiry precedence, without SQL execution.
    // They do not prove schema compatibility, affected row counts or persisted values. A database trigger
    // that changes a decision field would escape these tests. Selector checks inspect compiled SQL only.
    [Theory]
    [InlineData("CN88357")]
    [InlineData("APN_ER26BD")]
    [InlineData("SNML2629")]
    [InlineData("APN_OR26SLTT")]
    public void DccRepairBuildsOverwritesForAllTenFreshDecisionFieldsIncludingNulls(string prefix)
    {
        var result = DccFixture(prefix);
        var commands = LiveOppDetailEnrichmentJob.BuildDecisionCommands(42, "MERXDCC-" + prefix, result, "MERXDCC", repair: true);
        try
        {
            var command = commands[0];
            var expected = new (string Column, string Parameter, SqlDbType Type, object? Value)[]
            {
                ("EstimatedValue", "@value", SqlDbType.Decimal, result.EstimatedValue),
                ("EstimatedValueText", "@EstimatedValueText", SqlDbType.NVarChar, result.EstimatedValueText),
                ("ProjectProvince", "@ProjectProvince", SqlDbType.NVarChar, result.ProjectProvince),
                ("DeliveryModel", "@DeliveryModel", SqlDbType.NVarChar, result.DeliveryModel),
                ("SecurityLevel", "@SecurityLevel", SqlDbType.NVarChar, result.SecurityLevel),
                ("ConsultantRoute", "@ConsultantRoute", SqlDbType.NVarChar, result.ConsultantRoute),
                ("IsAdvanceNotice", "@apn", SqlDbType.Bit, result.IsAdvanceNotice),
                ("NoticeExpiryUtc", "@expiry", SqlDbType.DateTimeOffset, result.NoticeExpiryUtc),
                ("AnticipatedPostingText", "@AnticipatedPostingText", SqlDbType.NVarChar, result.AnticipatedPostingText),
                ("PostingDescription", "@description", SqlDbType.NVarChar, result.Description),
            };
            foreach (var (column, parameter, type, value) in expected)
            {
                Assert.Contains(column + "=" + parameter, command.CommandText);
                Assert.Equal(type, command.Parameters[parameter].SqlDbType);
                Assert.Equal(value ?? DBNull.Value, command.Parameters[parameter].Value);
            }
            Assert.Equal(42L, command.Parameters["@id"].Value);
            Assert.EndsWith("WHERE Id=@id AND OpportunityKey LIKE 'MERXDCC-%'", command.CommandText);
            Assert.DoesNotContain("COALESCE", command.CommandText);
            Assert.DoesNotContain("NULLIF", command.CommandText);
            Assert.Contains("SubmissionDeadlineUtc=CASE WHEN @apn=1 THEN NULL ELSE SubmissionDeadlineUtc END", command.CommandText);
            Assert.DoesNotContain("BuyerContact", command.CommandText);
            Assert.DoesNotContain("Discipline", command.CommandText);
        }
        finally { foreach (var command in commands) command.Dispose(); }
    }

    [Theory]
    [InlineData("APC-42", "MERXDCC")]
    [InlineData("MERXDCC-42", "BCBid")]
    public void DccRepairRejectsOtherSources(string key, string portal)
        => Assert.Throws<ArgumentException>(() => LiveOppDetailEnrichmentJob.BuildDecisionCommands(
            42, key, DccFixture("CN88357"), portal, repair: true));

    [Fact]
    public void DccDefaultEnrichmentKeepsDecisionWritesFillOnly()
    {
        var result = DccFixture("CN88357");
        var commands = LiveOppDetailEnrichmentJob.BuildDecisionCommands(42, "MERXDCC-CN88357", result, "MERXDCC");
        try
        {
            Assert.Equal(9, commands.Count);
            var fillOnly = commands.Where(c => !c.Parameters.Contains("@expiry")).ToArray();
            Assert.Equal(8, fillOnly.Length);
            foreach (var command in fillOnly)
            {
                Assert.EndsWith(" IS NULL", command.CommandText);
                Assert.Contains("WHERE Id=@id AND ", command.CommandText);
                Assert.NotEqual(DBNull.Value, command.Parameters["@v"].Value);
            }
            var value = Assert.Single(fillOnly, c => c.Parameters["@v"].SqlDbType == SqlDbType.Decimal);
            Assert.Equal(19_000_000m, value.Parameters["@v"].Value);
            Assert.EndsWith("AND EstimatedValue IS NULL", value.CommandText);
        }
        finally { foreach (var command in commands) command.Dispose(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DccNightlyExpiryPrefersFreshAmendmentsAndFallsBackOnlyWhenMissing(bool missingExpiry)
    {
        var result = DccFixture("CN88357");
        var amended = result with { NoticeExpiryUtc = missingExpiry ? null : result.NoticeExpiryUtc!.Value.AddDays(14) };
        var commands = LiveOppDetailEnrichmentJob.BuildDecisionCommands(42, "MERXDCC-CN88357", amended, "MERXDCC");
        try
        {
            var expiry = Assert.Single(commands, c => c.Parameters.Contains("@expiry"));
            Assert.Equal((object?)amended.NoticeExpiryUtc ?? DBNull.Value, expiry.Parameters["@expiry"].Value);
            Assert.Contains("NoticeExpiryUtc=COALESCE(@expiry,NoticeExpiryUtc,SubmissionDeadlineUtc)", expiry.CommandText);
            Assert.Contains("IsAdvanceNotice=1, SubmissionDeadlineUtc=NULL", expiry.CommandText);
        }
        finally { foreach (var command in commands) command.Dispose(); }
    }

    [Fact]
    public void DccBackfillSelectorIncludesPreviouslyEnrichedClosedAndExpiredRows()
    {
        var sql = LiveOppDetailEnrichmentJob.DccBackfillTargetsSql;
        Assert.Contains("WHERE o.OpportunityKey LIKE 'MERXDCC-%'", sql);
        Assert.DoesNotContain("DetailEnrichedAtUtc", sql);
        Assert.DoesNotContain("SubmissionDeadlineUtc", sql);
        Assert.DoesNotContain("o.Status", sql);
        Assert.DoesNotContain("TOP (@batch)", sql);
        Assert.Contains("AND o.DetailEnrichedAtUtc IS NULL", LiveOppDetailEnrichmentJob.TargetsSql);
        Assert.Contains("ELSE o.SubmissionDeadlineUtc END) > SYSDATETIMEOFFSET()", LiveOppDetailEnrichmentJob.TargetsSql);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void DccBackfillArgumentsDefaultToFillOnlyAndAcceptExplicitRepair(bool repair, bool repairFirst)
    {
        var args = repair
            ? repairFirst ? new[] { "dcc-backfill", "--repair", "--db", "fixture-connection" }
                : new[] { "dcc-backfill", "--db", "fixture-connection", "--repair" }
            : new[] { "dcc-backfill", "--db", "fixture-connection" };
        Assert.True(Kor.Opportunities.Worker.Program.TryParseDccBackfillArgs(args, out var db, out var actualRepair));
        Assert.Equal("fixture-connection", db);
        Assert.Equal(repair, actualRepair);
    }

    [Theory]
    [InlineData("dcc-backfill --repair")]
    [InlineData("dcc-backfill --db --repair")]
    [InlineData("dcc-backfill --db fixture --repair --repair")]
    [InlineData("dcc-backfill --db fixture --unknown")]
    [InlineData("dcc-backfill --db fixture --db duplicate")]
    public void DccBackfillRejectsInvalidArgumentsWithoutOpeningAConnection(string args)
        => Assert.False(Kor.Opportunities.Worker.Program.TryParseDccBackfillArgs(args.Split(' '), out _, out _));
}
