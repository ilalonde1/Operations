using System.Data;
using Kor.Opportunities.Core.Ingestion;
using Kor.Opportunities.Core.Models;
using Kor.Opportunities.Data.MajorProjects;
using Microsoft.Data.SqlClient;

namespace Kor.Opportunities.Data.Ingestion;

internal sealed class SqlSignalsCleanupStore(string connectionString) : ISignalsCleanupStore
{
    // Source membership is observation-based, never inferred from the lossy
    // eight-character opportunity key. Include other sources to protect merges.
    internal const string ReadSql = """
        SELECT o.Id, o.Name, o.RowVersion, ob.Id, s.Name, ob.Title, ob.Description, ob.Buyer,
               o.Status, o.OwnerStaffId
        FROM opportunities.Opportunities o
        JOIN opportunities.OpportunityObservations ob ON ob.OpportunityId = o.Id
        JOIN opportunities.OpportunitySources s ON s.Id = ob.OpportunitySourceId
        WHERE o.DismissedAtUtc IS NULL
          AND EXISTS (
            SELECT 1 FROM opportunities.OpportunityObservations target
            JOIN opportunities.OpportunitySources ts ON ts.Id = target.OpportunitySourceId
            WHERE target.OpportunityId = o.Id AND ts.Name IN (@news, @mailbox))
          AND ob.Id = (SELECT MAX(latest.Id) FROM opportunities.OpportunityObservations latest
                       WHERE latest.OpportunityId = o.Id AND latest.OpportunitySourceId = s.Id)
        ORDER BY o.Id, s.Name;
        """;

    // Hold the snapshot and observation/source ranges until the shared lifecycle
    // transaction commits. A separate preflight SELECT would leave a race.
    internal const string DismissSql = SqlPursuitLifecycleStore.BeginOpportunityDismissSql + """
        IF NOT EXISTS (
        SELECT 1 FROM opportunities.Opportunities o WITH (UPDLOCK, HOLDLOCK)
        WHERE o.Id = @id AND o.DismissedAtUtc IS NULL AND o.RowVersion = @version
          AND (SELECT MAX(ob.Id) FROM opportunities.OpportunityObservations ob WITH (HOLDLOCK)
               WHERE ob.OpportunityId = o.Id) = @latestObservation
          AND EXISTS (
            SELECT 1 FROM opportunities.OpportunityObservations target WITH (HOLDLOCK)
            JOIN opportunities.OpportunitySources s WITH (HOLDLOCK) ON s.Id = target.OpportunitySourceId
            WHERE target.OpportunityId = o.Id AND s.Name IN (@news, @mailbox))
          AND NOT EXISTS (
            SELECT 1 FROM opportunities.OpportunityObservations other WITH (HOLDLOCK)
            JOIN opportunities.OpportunitySources s WITH (HOLDLOCK) ON s.Id = other.OpportunitySourceId
            WHERE other.OpportunityId = o.Id AND s.Name NOT IN (@news, @mailbox)))
        BEGIN
            ROLLBACK TRANSACTION;
            SELECT CAST(0 AS int);
            RETURN;
        END
        """ + SqlPursuitLifecycleStore.DismissOpportunityInTransactionSql;

    public async Task<IReadOnlyList<SignalsCleanupRow>> ReadUndismissedAsync(CancellationToken ct)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);
        await using var command = new SqlCommand(ReadSql, connection) { CommandTimeout = 60 };
        AddSources(command);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var rows = new List<SignalsCleanupRow>();
        List<SignalsCleanupObservation>? observations = null;
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var id = reader.GetInt64(0);
            if (rows.Count == 0 || rows[^1].Id != id)
            {
                observations = new();
                rows.Add(new(id, reader.GetString(1), (byte[])reader.GetValue(2), observations,
                    (OpportunityStatus)reader.GetInt32(8), reader.IsDBNull(9) ? null : reader.GetString(9)));
            }
            observations!.Add(new(reader.GetInt64(3), reader.GetString(4), reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6), reader.IsDBNull(7) ? null : reader.GetString(7)));
        }
        return rows;
    }

    public async Task<bool> TryDismissAsync(SignalsCleanupRow row, string reason, CancellationToken ct)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);
        await using var command = CreateDismissCommand(connection, row, reason);
        // The shared lifecycle SQL uses NOCOUNT and returns 1 only after both
        // dismissal and audit commit; affected-row counts are not its outcome.
        return Convert.ToInt32(await command.ExecuteScalarAsync(ct).ConfigureAwait(false)) == 1;
    }

    internal static SqlCommand CreateDismissCommand(SqlConnection connection, SignalsCleanupRow row, string reason)
    {
        var command = new SqlCommand(DismissSql, connection) { CommandTimeout = 60 };
        AddSources(command);
        command.Parameters.Add("@id", SqlDbType.BigInt).Value = row.Id;
        command.Parameters.Add("@version", SqlDbType.Binary, 8).Value = row.RowVersion;
        command.Parameters.Add("@latestObservation", SqlDbType.BigInt).Value = row.Observations.Max(o => o.Id);
        command.Parameters.Add("@me", SqlDbType.NVarChar, 300).Value = SignalsCleanup.Actor;
        command.Parameters.Add("@reason", SqlDbType.NVarChar, 1000).Value = reason;
        return command;
    }

    private static void AddSources(SqlCommand command)
    {
        command.Parameters.Add("@news", SqlDbType.NVarChar, 200).Value = StructuralRelevanceGate.BcGovNewsSource;
        command.Parameters.Add("@mailbox", SqlDbType.NVarChar, 200).Value = StructuralRelevanceGate.BdAlertsSource;
    }
}
