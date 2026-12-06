#nullable enable
using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;

namespace Kor.Opportunities.Data.MajorProjects;

/// <summary>Outcome of a lifecycle transition attempt.</summary>
public enum LifecycleOutcome
{
    /// <summary>The transition was applied and audited.</summary>
    Applied,

    /// <summary>The guard failed — someone else changed the row first (already
    /// owned, already dismissed, or retired). No change made; caller re-fetches.</summary>
    Conflict,
}

/// <summary>
/// Human lifecycle transitions for prime-target projects (MajorProjectsInventory)
/// and tenders (Opportunities): grab / release / dismiss ("not for us") / restore.
/// Every transition is a single guarded transaction that also writes the shared
/// audit stream (OpportunityAssignmentLog, MpiId column from migration 284) —
/// the WHERE guard makes concurrent actions race-safe, mirroring
/// <see cref="Crm.SqlPursuitGrabStore"/>. Dismissal is deliberately distinct
/// from the system's RetiredAtUtc staleness reaper: a person said no, and the
/// row keeps who/when/why forever (archive-not-delete).
/// </summary>
public interface IPursuitLifecycleStore
{
    /// <summary>Grabs an un-owned, un-dismissed, live project and opens its pursuit (no tender yet). Grabbed rows leave
    /// vw_ActionableProjects (boards + weekly sheet) and enter the owner's digest.</summary>
    Task<LifecycleOutcome> GrabProjectAsync(long mpiId, string staffUpn, CancellationToken ct);

    /// <summary>Releases ownership back to the shared pool (owner or admin) and archives the pursuit the grab opened.</summary>
    Task<LifecycleOutcome> ReleaseProjectAsync(long mpiId, string staffUpn, CancellationToken ct);

    /// <summary>Marks a project "not for us" with a reason. Also clears ownership
    /// so a dismissed row never lingers in someone's owned list.</summary>
    Task<LifecycleOutcome> DismissProjectAsync(long mpiId, string staffUpn, string reason, CancellationToken ct);

    /// <summary>Admin undo for a dismissal — the row returns to the actionable pool.</summary>
    Task<LifecycleOutcome> RestoreProjectAsync(long mpiId, string staffUpn, CancellationToken ct);

    /// <summary>Marks a tender "not for us" with a reason (New pool only — owned
    /// pursuits are managed through their engagement, not dismissed from under an owner).</summary>
    Task<LifecycleOutcome> DismissOpportunityAsync(long opportunityId, string staffUpn, string reason, CancellationToken ct);

    /// <summary>Admin undo for a tender dismissal.</summary>
    Task<LifecycleOutcome> RestoreOpportunityAsync(long opportunityId, string staffUpn, CancellationToken ct);
}

public sealed class SqlPursuitLifecycleStore : IPursuitLifecycleStore
{
    private const int CommandTimeoutSeconds = 30;

    // Action literals in OpportunityAssignmentLog: 'Grab' is the one verb for taking work, a tender
    // (SqlPursuitGrabStore) or a forward project (here); the rest are the lifecycle verbs.
    //
    // Grabbing a forward project opens a pursuit for it at once (Ian, 21 Oct 2026: one kind of pursuit, so the
    // Director sees forward work beside tenders): a Drafting engagement with no tender yet, linked to the project
    // (CrmEngagementProjectLink, MatchedBy 'Grab'). When the RFP posts, the tender joins this pursuit
    // (SqlPursuitGrabStore.JoinAsync). Region stays NULL so the one-relationship-per-buyer index does not apply.
    private const string GrabSql = @"
SET XACT_ABORT ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;

UPDATE opportunities.MajorProjectsInventory
   SET OwnerStaffId = @me,
       OwnedAtUtc   = SYSDATETIMEOFFSET()
 WHERE Id = @id
   AND RetiredAtUtc IS NULL
   AND DismissedAtUtc IS NULL
   AND OwnerStaffId IS NULL
   -- Not while a live pursuit still holds the project: released after a tender joined it, the project's pursuit carries
   -- on, and a second grab made two live pursuits for one project (audit C6, 2026-10-21).
   AND NOT EXISTS (SELECT 1 FROM opportunities.CrmEngagementProjectLink l
                   JOIN opportunities.CrmEngagements e ON e.Id = l.EngagementId
                   WHERE l.MajorProjectsInventoryId = @id AND l.MatchedBy = N'Grab' AND e.Stage IN (1, 3));

IF @@ROWCOUNT = 0
BEGIN
    ROLLBACK TRANSACTION;
    SELECT CAST(0 AS int);
END
ELSE
BEGIN
    DECLARE @eng TABLE (Id bigint);
    INSERT INTO opportunities.CrmEngagements
        (OpportunityId, Stage, OwnerStaffId, BuyerCanonicalOrgId, PotentialProjects, ExternalSource, ExternalSourceKey, CreatedBy, UpdatedBy)
    OUTPUT inserted.Id INTO @eng
    SELECT NULL, 1, @me, m.ProponentCanonicalOrgId, m.ProjectName, N'Grab.Forward',
           -- A GUID, not the clock: two grabs of one project in the same millisecond collided on the unique key (audit M8).
           N'MPI.' + CAST(m.Id AS nvarchar(20)) + N'.' + CONVERT(nvarchar(36), NEWID()), @me, @me
    FROM opportunities.MajorProjectsInventory m
    WHERE m.Id = @id;
    DECLARE @newEng bigint = (SELECT TOP 1 Id FROM @eng);

    INSERT INTO opportunities.CrmEngagementProjectLink (EngagementId, MajorProjectsInventoryId, Confidence, MatchedText, MatchedBy)
    SELECT @newEng, @id, 100, LEFT(m.ProjectName, 500), N'Grab' FROM opportunities.MajorProjectsInventory m WHERE m.Id = @id;

    INSERT INTO opportunities.CrmEngagementStageHistory (EngagementId, Stage, ByStaffId) VALUES (@newEng, 1, @me);

    INSERT INTO opportunities.OpportunityAssignmentLog (MpiId, EngagementId, Action, ToStaffId, ByStaffId, Reason)
    VALUES (@id, @newEng, N'Grab', @me, @me, N'Grabbed a forward project');
    COMMIT TRANSACTION;
    SELECT CAST(1 AS int);
END";

    // Letting a forward project go archives the pursuit its grab opened (stage 8: kept, out of every live count),
    // unless a tender has joined it, in which case it is a tender pursuit now and carries on.
    private const string CloseForwardPursuitSql = @"
    DECLARE @closed TABLE (Id bigint);
    UPDATE e
       SET Stage = 8, ClosedAtUtc = SYSDATETIMEOFFSET(), UpdatedAtUtc = SYSDATETIMEOFFSET(), UpdatedBy = @me
    OUTPUT inserted.Id INTO @closed
      FROM opportunities.CrmEngagements e
      JOIN opportunities.CrmEngagementProjectLink l ON l.EngagementId = e.Id AND l.MatchedBy = N'Grab'
     WHERE l.MajorProjectsInventoryId = @id
       AND e.Stage = 1
       AND e.OpportunityId IS NULL
       -- A pursuit linked to another project that is still held is that project's too: it stays (audit C7, 2026-10-21).
       AND NOT EXISTS (SELECT 1 FROM opportunities.CrmEngagementProjectLink l2
                       JOIN opportunities.MajorProjectsInventory m2 ON m2.Id = l2.MajorProjectsInventoryId
                       WHERE l2.EngagementId = e.Id AND l2.MatchedBy = N'Grab' AND l2.MajorProjectsInventoryId <> @id
                         AND m2.OwnerStaffId IS NOT NULL);
    INSERT INTO opportunities.CrmEngagementStageHistory (EngagementId, Stage, ByStaffId) SELECT Id, 8, @me FROM @closed;
";

    private const string ReleaseSql = @"
SET XACT_ABORT ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;

DECLARE @prev nvarchar(300) =
    (SELECT OwnerStaffId FROM opportunities.MajorProjectsInventory WITH (UPDLOCK, HOLDLOCK) WHERE Id = @id);

UPDATE opportunities.MajorProjectsInventory
   SET OwnerStaffId = NULL,
       OwnedAtUtc   = NULL
 WHERE Id = @id
   AND OwnerStaffId IS NOT NULL;

IF @@ROWCOUNT = 0
BEGIN
    ROLLBACK TRANSACTION;
    SELECT CAST(0 AS int);
END
ELSE
BEGIN
" + CloseForwardPursuitSql + @"
    INSERT INTO opportunities.OpportunityAssignmentLog (MpiId, Action, FromStaffId, ByStaffId, Reason)
    VALUES (@id, N'MpiRelease', @prev, @me, N'Released back to the pool');
    COMMIT TRANSACTION;
    SELECT CAST(1 AS int);
END";

    private const string DismissProjectSql = @"
SET XACT_ABORT ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;

DECLARE @prev nvarchar(300) =
    (SELECT OwnerStaffId FROM opportunities.MajorProjectsInventory WITH (UPDLOCK, HOLDLOCK) WHERE Id = @id);

UPDATE opportunities.MajorProjectsInventory
   SET DismissedAtUtc  = SYSDATETIMEOFFSET(),
       DismissedBy     = @me,
       DismissedReason = @reason,
       OwnerStaffId    = NULL,
       OwnedAtUtc      = NULL
 WHERE Id = @id
   AND RetiredAtUtc IS NULL
   AND DismissedAtUtc IS NULL;

IF @@ROWCOUNT = 0
BEGIN
    ROLLBACK TRANSACTION;
    SELECT CAST(0 AS int);
END
ELSE
BEGIN
" + CloseForwardPursuitSql + @"
    INSERT INTO opportunities.OpportunityAssignmentLog (MpiId, Action, FromStaffId, ByStaffId, Reason)
    VALUES (@id, N'MpiDismiss', @prev, @me, @reason);
    COMMIT TRANSACTION;
    SELECT CAST(1 AS int);
END";

    private const string RestoreProjectSql = @"
SET XACT_ABORT ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;

UPDATE opportunities.MajorProjectsInventory
   SET DismissedAtUtc  = NULL,
       DismissedBy     = NULL,
       DismissedReason = NULL
 WHERE Id = @id
   AND DismissedAtUtc IS NOT NULL;

IF @@ROWCOUNT = 0
BEGIN
    ROLLBACK TRANSACTION;
    SELECT CAST(0 AS int);
END
ELSE
BEGIN
    INSERT INTO opportunities.OpportunityAssignmentLog (MpiId, Action, ByStaffId, Reason)
    VALUES (@id, N'MpiRestore', @me, N'Restored to the actionable pool');
    COMMIT TRANSACTION;
    SELECT CAST(1 AS int);
END";

    // Status 1 = New (OpportunityEnums.cs; values stable on disk). Only the
    // un-owned New pool is dismissable — an owned pursuit has an engagement
    // and an owner; taking it away is that workflow's job, not a dismiss.
    // Cleanup inserts its snapshot guard between these two shared fragments.
    // Both callers use the same lifecycle UPDATE, guards, audit and commit.
    internal const string BeginOpportunityDismissSql = @"
SET XACT_ABORT ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;
";

    internal const string DismissOpportunityInTransactionSql = @"
UPDATE opportunities.Opportunities
   SET DismissedAtUtc  = SYSDATETIMEOFFSET(),
       DismissedBy     = @me,
       DismissedReason = @reason,
       UpdatedAtUtc    = SYSDATETIMEOFFSET(),
       UpdatedBy       = @me
 WHERE Id = @id
   AND Status = 1
   AND OwnerStaffId IS NULL
   AND DismissedAtUtc IS NULL;

IF @@ROWCOUNT = 0
BEGIN
    ROLLBACK TRANSACTION;
    SELECT CAST(0 AS int);
END
ELSE
BEGIN
    INSERT INTO opportunities.OpportunityAssignmentLog (OpportunityId, Action, ByStaffId, Reason)
    VALUES (@id, N'OppDismiss', @me, @reason);
    COMMIT TRANSACTION;
    SELECT CAST(1 AS int);
END";

    private const string DismissOpportunitySql = BeginOpportunityDismissSql + DismissOpportunityInTransactionSql;

    private const string RestoreOpportunitySql = @"
SET XACT_ABORT ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;

UPDATE opportunities.Opportunities
   SET DismissedAtUtc  = NULL,
       DismissedBy     = NULL,
       DismissedReason = NULL,
       UpdatedAtUtc    = SYSDATETIMEOFFSET(),
       UpdatedBy       = @me
 WHERE Id = @id
   AND DismissedAtUtc IS NOT NULL;

IF @@ROWCOUNT = 0
BEGIN
    ROLLBACK TRANSACTION;
    SELECT CAST(0 AS int);
END
ELSE
BEGIN
    INSERT INTO opportunities.OpportunityAssignmentLog (OpportunityId, Action, ByStaffId, Reason)
    VALUES (@id, N'OppRestore', @me, N'Restored to the grabbable pool');
    COMMIT TRANSACTION;
    SELECT CAST(1 AS int);
END";

    private readonly string _connectionString;

    public SqlPursuitLifecycleStore(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new ArgumentException("A KorOpportunitiesDb connection string is required.", nameof(connectionString));
        }

        _connectionString = connectionString;
    }

    // Under the firm-wide grab lock, so a tender grab deciding whether to join cannot interleave with it (audit C5).
    public async Task<LifecycleOutcome> GrabProjectAsync(long mpiId, string staffUpn, CancellationToken ct)
    {
        await using var grabLock = await Crm.PursuitGrabLock.AcquireAsync(_connectionString, ct).ConfigureAwait(false);
        return await ExecuteAsync(GrabSql, mpiId, staffUpn, reason: null, ct).ConfigureAwait(false);
    }

    public Task<LifecycleOutcome> ReleaseProjectAsync(long mpiId, string staffUpn, CancellationToken ct)
        => ExecuteAsync(ReleaseSql, mpiId, staffUpn, reason: null, ct);

    public Task<LifecycleOutcome> DismissProjectAsync(long mpiId, string staffUpn, string reason, CancellationToken ct)
        => ExecuteAsync(DismissProjectSql, mpiId, staffUpn, RequireReason(reason), ct);

    public Task<LifecycleOutcome> RestoreProjectAsync(long mpiId, string staffUpn, CancellationToken ct)
        => ExecuteAsync(RestoreProjectSql, mpiId, staffUpn, reason: null, ct);

    public Task<LifecycleOutcome> DismissOpportunityAsync(long opportunityId, string staffUpn, string reason, CancellationToken ct)
        => ExecuteAsync(DismissOpportunitySql, opportunityId, staffUpn, RequireReason(reason), ct);

    public Task<LifecycleOutcome> RestoreOpportunityAsync(long opportunityId, string staffUpn, CancellationToken ct)
        => ExecuteAsync(RestoreOpportunitySql, opportunityId, staffUpn, reason: null, ct);

    private static string RequireReason(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("A dismissal needs a reason — it is the audit trail.", nameof(reason));
        }

        var trimmed = reason.Trim();
        return trimmed.Length > 1000 ? trimmed[..1000] : trimmed;
    }

    private async Task<LifecycleOutcome> ExecuteAsync(
        string sql, long id, string staffUpn, string? reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(staffUpn))
        {
            throw new ArgumentException("A staff identity is required for lifecycle changes.", nameof(staffUpn));
        }

        await using var con = new SqlConnection(_connectionString);
        await con.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new SqlCommand(sql, con) { CommandTimeout = CommandTimeoutSeconds };
        cmd.Parameters.Add("@id", SqlDbType.BigInt).Value = id;
        cmd.Parameters.Add("@me", SqlDbType.NVarChar, 300).Value = staffUpn.Trim();
        if (sql.Contains("@reason", StringComparison.Ordinal))
        {
            cmd.Parameters.Add("@reason", SqlDbType.NVarChar, 1000).Value = (object?)reason ?? DBNull.Value;
        }

        var scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(scalar) == 1 ? LifecycleOutcome.Applied : LifecycleOutcome.Conflict;
    }
}
