using System.Data;
using System.Reflection;
using Kor.Opportunities.Core.Models;
using Kor.Opportunities.Data.Ingestion;
using Kor.Opportunities.Data.MajorProjects;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Kor.Opportunities.Data.Tests;

// Exercises the production command with an in-memory persistence boundary:
// selection decisions, dry-run/write calls, output, reruns, and conflict handling.
// Does not execute SQL Server or validate its schema, locking, or permissions.
public sealed class SignalsCleanupTests
{
    // Checks the compiled SQL contract without connecting to a database. This
    // catches bypassing the audit/guards, but cannot prove SQL Server locking.
    [Fact]
    public void CleanupDismissalIncludesLifecycleGuardsAndAuditInOneTransaction()
    {
        var sql = SqlSignalsCleanupStore.DismissSql;
        Assert.Contains("BEGIN TRANSACTION", sql);
        Assert.Contains("Status = 1", sql);
        Assert.Contains("OwnerStaffId IS NULL", sql);
        Assert.Contains("DismissedAtUtc IS NULL", sql);
        Assert.Contains("INSERT INTO opportunities.OpportunityAssignmentLog", sql);
        Assert.Contains("N'OppDismiss'", sql);
        Assert.Contains("UpdatedBy", sql);
        Assert.Contains("COMMIT TRANSACTION", sql);
        Assert.Contains("ROLLBACK TRANSACTION", sql);
        Assert.Contains("RowVersion = @version", sql);
        Assert.Contains("= @latestObservation", sql);
        Assert.Contains("s.Name NOT IN (@news, @mailbox)", sql);
        Assert.Contains("WITH (UPDLOCK, HOLDLOCK)", sql);
        Assert.Contains("OpportunityObservations ob WITH (HOLDLOCK)", sql);
        Assert.True(sql.IndexOf("BEGIN TRANSACTION", StringComparison.Ordinal)
            < sql.IndexOf("RowVersion = @version", StringComparison.Ordinal));
        Assert.True(sql.IndexOf("RowVersion = @version", StringComparison.Ordinal)
            < sql.IndexOf("UPDATE opportunities.Opportunities", StringComparison.Ordinal));
    }

    [Fact]
    public void CleanupBindsTheSnapshotActorAndRuleToTheSharedLifecycleSql()
    {
        var row = Row(42, "Bridge construction") with
        {
            RowVersion = [0, 0, 0, 0, 0, 0, 0, 9],
            Observations = [new(123, "BCGovNewsRss", "Bridge construction", null, null),
                new(120, "BdAlertsMailbox", "APC - Notification of New Postings", null, null)]
        };
        var decision = SignalsCleanup.Evaluate(row);
        Assert.False(decision.Keep);
        using var connection = new SqlConnection(); // Never opened.
        using var command = SqlSignalsCleanupStore.CreateDismissCommand(connection, row, decision.Reason);
        Assert.Equal(ConnectionState.Closed, connection.State);
        Assert.Equal(SqlSignalsCleanupStore.DismissSql, command.CommandText);
        Assert.StartsWith(SqlPursuitLifecycleStore.BeginOpportunityDismissSql, command.CommandText);
        Assert.EndsWith(SqlPursuitLifecycleStore.DismissOpportunityInTransactionSql, command.CommandText);
        // The human action must continue to execute precisely the same transition.
        var humanSql = (string)typeof(SqlPursuitLifecycleStore)
            .GetField("DismissOpportunitySql", BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;
        Assert.Equal(SqlPursuitLifecycleStore.BeginOpportunityDismissSql
            + SqlPursuitLifecycleStore.DismissOpportunityInTransactionSql, humanSql);
        Assert.Equal(row.Id, command.Parameters["@id"].Value);
        Assert.Equal(row.RowVersion, command.Parameters["@version"].Value);
        Assert.Equal(8, command.Parameters["@version"].Size);
        Assert.Equal(123L, command.Parameters["@latestObservation"].Value);
        Assert.Equal("signals-cleanup", command.Parameters["@me"].Value);
        Assert.Equal(decision.Reason, command.Parameters["@reason"].Value);
        Assert.Equal(1000, command.Parameters["@reason"].Size);
        Assert.Equal("BCGovNewsRss", command.Parameters["@news"].Value);
        Assert.Equal("BdAlertsMailbox", command.Parameters["@mailbox"].Value);
    }

    [Theory]
    [InlineData(OpportunityStatus.New, "ian")]
    [InlineData(OpportunityStatus.New, "")]
    [InlineData(OpportunityStatus.Pursuing, null)]
    [InlineData(OpportunityStatus.Submitted, null)]
    [InlineData(OpportunityStatus.Won, null)]
    [InlineData(OpportunityStatus.Lost, null)]
    public async Task DryRunAndApplyKeepRowsOutsideTheLifecycleDismissalPool(OpportunityStatus status, string? owner)
    {
        var store = new Store(Row(1, "Bridge construction") with { Status = status, OwnerStaffId = owner });
        foreach (var apply in new[] { false, true })
        {
            using var output = new StringWriter();
            string[] args = apply ? ["--db", "fake", "--apply"] : ["--db", "fake"];
            Assert.Equal(0, await SignalsCleanup.RunAsync(args, output, TextWriter.Null, _ => store, CancellationToken.None));
            Assert.Contains("KEEP 1", output.ToString());
            Assert.Contains("outside dismissal pool", output.ToString());
            Assert.Contains("Total=1; keep=1; would-dismiss=0; dismissed=0; changed=0.", output.ToString());
            Assert.Empty(store.Writes);
        }
    }

    [Fact]
    public async Task HelpDirectsUndoThroughTheAuditedLifecycleRestore()
    {
        using var output = new StringWriter();
        Assert.Equal(0, await SignalsCleanup.RunAsync(["--help"], output, TextWriter.Null, CancellationToken.None));
        Assert.Contains("RestoreOpportunityAsync", output.ToString());
        Assert.Contains("OppRestore", output.ToString());
        Assert.Contains("do not clear fields directly", output.ToString());
    }

    private static SignalsCleanupRow Row(long id, string title, string source = "BCGovNewsRss", string? description = null)
        => new(id, title, new byte[8], [new(id, source, title, description, "Buyer")]);

    private sealed class Store(params SignalsCleanupRow[] rows) : ISignalsCleanupStore
    {
        public List<(long Id, string Reason)> Writes { get; } = [];
        public bool ConcurrentChange { get; init; }
        public Task<IReadOnlyList<SignalsCleanupRow>> ReadUndismissedAsync(CancellationToken ct)
            => Task.FromResult<IReadOnlyList<SignalsCleanupRow>>(rows.Where(r => Writes.All(w => w.Id != r.Id)).ToArray());
        public Task<bool> TryDismissAsync(SignalsCleanupRow row, string reason, CancellationToken ct)
        {
            if (ConcurrentChange) return Task.FromResult(false);
            Writes.Add((row.Id, reason));
            return Task.FromResult(true);
        }
    }

    [Fact]
    public async Task DefaultDryRunPrintsEveryFixtureRowWithoutWriting()
    {
        var rows = SignalsNoiseTests.NewsCases().Select((r, i) => Row(i + 1, (string)r[0]!, description: (string?)r[1])).ToArray();
        var store = new Store(rows);
        using var output = new StringWriter();
        var exit = await SignalsCleanup.RunAsync(["--db", "not-a-real-connection"], output, TextWriter.Null,
            _ => store, CancellationToken.None);
        Assert.Equal(0, exit);
        Assert.Empty(store.Writes);
        Assert.Contains("Total=82; keep=24; would-dismiss=58; dismissed=0; changed=0.", output.ToString());
        foreach (var row in rows) Assert.Contains($"{row.Id} | BCGovNewsRss | {row.Title} |", output.ToString());
    }

    [Fact]
    public async Task ApplyDismissesOnlyRefusalsWithNamedRulesAndRerunIsIdempotent()
    {
        var store = new Store(Row(1, "Nighttime lane closures on Bridge"), Row(2, "New school construction"),
            Row(3, "APC Opportunity AB-2026-06999 Closed", "BdAlertsMailbox"),
            Row(4, "New hospital design RFP", "BdAlertsMailbox"),
            Row(5, "Upcoming Enhancements to E-submission in APC", "BdAlertsMailbox"),
            Row(6, "APC - Notification of New Postings", "BdAlertsMailbox"));
        using var output = new StringWriter();
        var args = new[] { "--apply", "--db", "fake" };
        Assert.Equal(0, await SignalsCleanup.RunAsync(args, output, TextWriter.Null, _ => store, CancellationToken.None));
        Assert.Equal(new long[] { 1, 3, 5, 6 }, store.Writes.Select(w => w.Id));
        Assert.StartsWith("bcgov-transport:", store.Writes[0].Reason);
        Assert.StartsWith("apc-closed:", store.Writes[1].Reason);
        Assert.StartsWith("apc-newsletter:", store.Writes[2].Reason);
        Assert.StartsWith("apc-digest:", store.Writes[3].Reason);
        Assert.Contains("Total=6; keep=2; would-dismiss=4; dismissed=4; changed=0.", output.ToString());
        output.GetStringBuilder().Clear();
        Assert.Equal(0, await SignalsCleanup.RunAsync(args, output, TextWriter.Null, _ => store, CancellationToken.None));
        Assert.Equal(4, store.Writes.Count);
        Assert.Contains("Total=2; keep=2; would-dismiss=0; dismissed=0; changed=0.", output.ToString());
    }

    [Fact]
    public async Task ConcurrentlyChangedRowIsReportedWithoutClaimingDismissal()
    {
        var store = new Store(Row(1, "Bridge construction")) { ConcurrentChange = true };
        using var output = new StringWriter();
        Assert.Equal(3, await SignalsCleanup.RunAsync(["--db", "fake", "--apply"], output, TextWriter.Null,
            _ => store, CancellationToken.None));
        Assert.Empty(store.Writes);
        Assert.Contains("SKIP CHANGED 1", output.ToString());
        Assert.Contains("dismissed=0; changed=1", output.ToString());
    }

    [Fact]
    public void MixedSourceRowsArePreservedEvenIfOneObservationIsNoise()
    {
        var row = Row(1, "Bridge construction");
        Assert.True(SignalsCleanup.Evaluate(row with
        {
            Observations = [.. row.Observations, new(2, "OtherFeed", "Real lead", null, null)]
        }).Keep);
        Assert.True(SignalsCleanup.Evaluate(row with
        {
            Observations = [.. row.Observations, new(2, "BdAlertsMailbox", "School construction RFP", null, null)]
        }).Keep);
    }

    [Theory]
    [InlineData("--help", 0)]
    [InlineData("", 2)]
    [InlineData("--apply", 2)]
    [InlineData("--db", 2)]
    [InlineData("--db|fake|--oops", 2)]
    [InlineData("--db|fake|--apply|--apply", 2)]
    [InlineData("--db|fake|--db|other", 2)]
    [InlineData("--db|--apply", 2)]
    public async Task HelpAndInvalidArgumentsNeverConstructAStore(string command, int expected)
    {
        var args = command.Length == 0 ? [] : command.Split('|');
        Assert.Equal(expected, await SignalsCleanup.RunAsync(args, TextWriter.Null, TextWriter.Null,
            _ => throw new Xunit.Sdk.XunitException("Must not access a database"), CancellationToken.None));
    }

    [Fact]
    public async Task ExceptionsDoNotEchoCredentials()
    {
        using var error = new StringWriter();
        Assert.Equal(1, await SignalsCleanup.RunAsync(["--db", "Password=secret"], TextWriter.Null, error,
            _ => throw new ArgumentException("Password=secret"), CancellationToken.None));
        Assert.DoesNotContain("secret", error.ToString());
        Assert.Contains("ArgumentException", error.ToString());
    }
}
