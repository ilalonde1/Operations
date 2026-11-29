#nullable enable
#pragma warning disable SA1649
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;

namespace Kor.Operations.Data
{
    public sealed class WorkloadMeeting
    {
        public Guid Id { get; set; }
        public DateTime MeetingDate { get; set; }
        public string? Notes { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? CreatedBy { get; set; }
    }

    public sealed class WorkloadMeetingProject
    {
        public Guid Id { get; set; }
        public Guid MeetingId { get; set; }
        public string Wbs1 { get; set; } = string.Empty;
        public int Priority { get; set; }
        public string? Notes { get; set; }
    }

    public interface IWorkloadMeetingStore
    {
        Task EnsureTablesAsync(CancellationToken ct = default);
        Task<IReadOnlyList<WorkloadMeeting>> GetAllMeetingsAsync(CancellationToken ct = default);
        Task<WorkloadMeeting> CreateMeetingAsync(DateTime meetingDate, string? createdBy, CancellationToken ct = default);
        /// <summary>Writes the meeting-level notes. Returns false, having written
        /// nothing, when <paramref name="meetingId"/> is no longer the latest meeting.</summary>
        Task<bool> SaveMeetingNotesAsync(Guid meetingId, string? notes, CancellationToken ct = default);
        Task<IReadOnlyList<WorkloadMeetingProject>> GetProjectsForMeetingAsync(Guid meetingId, CancellationToken ct = default);
        /// <summary>Sets, or when <paramref name="priority"/> is 0 clears, a project's meeting
        /// priority. Returns false, having written nothing, when <paramref name="meetingId"/>
        /// is no longer the latest meeting. Clearing with <see cref="AllowsNotesWithoutPriority"/>
        /// keeps the row at Priority 0 when it has a note (<paramref name="notes"/>, the caller's
        /// latest text, else the stored one) and deletes it otherwise; without it the row and its
        /// note are deleted.</summary>
        Task<bool> UpsertProjectPriorityAsync(Guid meetingId, string wbs1, int priority, string? notes, CancellationToken ct = default);

        /// <summary>Writes a project's notes. Returns false, having written nothing, when
        /// <paramref name="meetingId"/> is no longer the latest meeting. With
        /// <see cref="AllowsNotesWithoutPriority"/> a project with no row gets one at Priority 0
        /// (only for a non-blank note), and a Priority 0 row whose note is cleared is removed.
        /// Without it, true does not imply a row was updated — a project with no priority row has
        /// nowhere to store notes, and that is a legitimate no-op rather than a rejection.</summary>
        Task<bool> SaveProjectNotesAsync(Guid meetingId, string wbs1, string? notes, CancellationToken ct = default);

        /// <summary>Row 2440: true once <see cref="EnsureTablesAsync"/> has seen the Priority CHECK
        /// that allows 0 (migration db/KorTransmittals/013), so a job can keep a meeting note with no
        /// priority. False before EnsureTablesAsync runs, and on a database still on the 1-5 CHECK.</summary>
        bool AllowsNotesWithoutPriority { get; }
        Task DeleteMeetingAsync(Guid meetingId, CancellationToken ct = default);
        Task CarryForwardProjectsAsync(Guid sourceMeetingId, Guid targetMeetingId, CancellationToken ct = default);
    }

    /// <summary>
    /// Store for the PM Tools workload meeting.
    ///
    /// <para>Edits are only ever accepted against the <em>latest</em> meeting. That rule used
    /// to live solely in <c>WorkloadMeetingPanelViewModel.IsCurrentMeeting</c>, which compares
    /// the selection against the client's in-memory list. That list is loaded once when the
    /// window opens and is never refreshed afterwards — the Refresh button reloads Deltek
    /// project data, not the meeting list. So a window left open while somebody else created
    /// the next meeting went on believing the previous meeting was current, and its writes
    /// landed in that previous meeting: silently, because the client-side guard saw nothing
    /// wrong, and unrecoverably, because the carry-forward copy into the new meeting had
    /// already happened. Observed 2026-08-24, when the day's meeting was created 49 minutes
    /// after a user had opened the window.</para>
    ///
    /// <para>The guard therefore lives here, in the same statement as the write, so no caller
    /// can bypass it and there is no window between the check and the write. "Latest" is
    /// resolved with the identical ordering the UI uses — <c>MeetingDate DESC, CreatedAt
    /// DESC</c> — so the two cannot disagree about which meeting is current. That tie-break
    /// is load-bearing, not theoretical: two meetings already share the date 2026-07-27.</para>
    ///
    /// <para><see cref="CarryForwardProjectsAsync"/> is deliberately exempt. It seeds a newly
    /// created meeting, and guarding it would mean a second person creating a meeting in the
    /// gap between <see cref="CreateMeetingAsync"/> and the copy would leave an empty meeting
    /// behind.</para>
    /// </summary>
    public sealed class SqlWorkloadMeetingStore : IWorkloadMeetingStore
    {
        /// <summary>
        /// Resolves the latest meeting and short-circuits the write when the caller's meeting
        /// is not it. Prepended to each guarded statement; the batch yields a single BIT —
        /// 1 when the write was attempted, 0 when it was refused as stale.
        /// </summary>
        private const string LatestMeetingGuard = @"
DECLARE @Latest UNIQUEIDENTIFIER =
    (SELECT TOP 1 Id FROM dbo.WorkloadMeetings ORDER BY MeetingDate DESC, CreatedAt DESC);
IF @Latest IS NULL OR @Latest <> @MeetingId
BEGIN
    SELECT CAST(0 AS BIT);
    RETURN;
END
";

        /// <summary>Row 2440: the Priority CHECK that allows 0 (no priority, note kept). Migration
        /// db/KorTransmittals/013 replaces the system-named 1-5 CHECK with it; a new table gets it
        /// from <see cref="EnsureTablesAsync"/>. Detected by NAME because the app login cannot read a
        /// CHECK's definition (sys.check_constraints.definition is NULL for it, read 27 Nov).</summary>
        internal const string PriorityCheckName = "CK_WorkloadMeetingProjects_Priority";

        private readonly string _cs;
        private volatile bool _allowsNotesWithoutPriority;

        public SqlWorkloadMeetingStore(string connectionString)
        {
            _cs = connectionString ?? throw new ArgumentNullException(nameof(connectionString));
        }

        public bool AllowsNotesWithoutPriority => _allowsNotesWithoutPriority;

        /// <summary>C06 (row 2451): the one blank-note rule, applied before any note is written. A note
        /// that is only whitespace of any kind (spaces, tabs, CR/LF - what string.IsNullOrWhiteSpace and
        /// the UI call blank) is written as "", so the SQL's NULLIF(LTRIM(RTRIM(..)), N'') sees it as
        /// blank: LTRIM/RTRIM strip spaces only, and kept a CR/LF-only note as a real one (proven on
        /// SQL 2022). Null stays null: on a priority clear it means "the stored note".</summary>
        public static string? NormaliseNote(string? notes)
            => notes is null ? null : string.IsNullOrWhiteSpace(notes) ? string.Empty : notes;

        public async Task EnsureTablesAsync(CancellationToken ct = default)
        {
            _allowsNotesWithoutPriority = await RetryPolicy.Pipeline.ExecuteAsync(async innerCt =>
            {
                const string sql = @"
IF OBJECT_ID('dbo.WorkloadMeetings', 'U') IS NULL
CREATE TABLE dbo.WorkloadMeetings (
    Id          UNIQUEIDENTIFIER NOT NULL PRIMARY KEY DEFAULT NEWID(),
    MeetingDate DATE             NOT NULL,
    Notes       NVARCHAR(MAX)    NULL,
    CreatedAt   DATETIME2        NOT NULL DEFAULT GETUTCDATE(),
    CreatedBy   NVARCHAR(200)    NULL
);

IF OBJECT_ID('dbo.WorkloadMeetingProjects', 'U') IS NULL
CREATE TABLE dbo.WorkloadMeetingProjects (
    Id        UNIQUEIDENTIFIER NOT NULL PRIMARY KEY DEFAULT NEWID(),
    MeetingId UNIQUEIDENTIFIER NOT NULL REFERENCES dbo.WorkloadMeetings(Id) ON DELETE CASCADE,
    Wbs1      NVARCHAR(50)     NOT NULL,
    Priority  TINYINT          NOT NULL CONSTRAINT " + PriorityCheckName + @" CHECK (Priority BETWEEN 0 AND 5),
    Notes     NVARCHAR(MAX)    NULL,
    CONSTRAINT UQ_WorkloadMeetingProjects_MeetingWbs1 UNIQUE (MeetingId, Wbs1)
);

SELECT CAST(CASE WHEN EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID('dbo.WorkloadMeetingProjects', 'U')
      AND name = '" + PriorityCheckName + @"') THEN 1 ELSE 0 END AS BIT);";

                await using var cn = new SqlConnection(_cs);
                await cn.OpenAsync(innerCt);
                await using var cmd = new SqlCommand(sql, cn);
                cmd.CommandTimeout = SqlTimeouts.Batch;
                return Convert.ToBoolean(await cmd.ExecuteScalarAsync(innerCt));
            }, ct);
        }

        public async Task<IReadOnlyList<WorkloadMeeting>> GetAllMeetingsAsync(CancellationToken ct = default)
        {
            return await RetryPolicy.Pipeline.ExecuteAsync(async innerCt =>
            {
                const string sql = @"
SELECT Id, MeetingDate, Notes, CreatedAt, CreatedBy
FROM dbo.WorkloadMeetings
ORDER BY MeetingDate DESC, CreatedAt DESC;";

                await using var cn = new SqlConnection(_cs);
                await cn.OpenAsync(innerCt);
                await using var cmd = new SqlCommand(sql, cn);
                cmd.CommandTimeout = SqlTimeouts.UiFacing;

                var list = new List<WorkloadMeeting>();
                await using var rd = await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess, innerCt);
                while (await rd.ReadAsync(innerCt))
                {
                    list.Add(new WorkloadMeeting
                    {
                        Id          = rd.GetGuid(0),
                        MeetingDate = rd.GetDateTime(1),
                        Notes       = rd.IsDBNull(2) ? null : rd.GetString(2),
                        CreatedAt   = rd.GetDateTime(3),
                        CreatedBy   = rd.IsDBNull(4) ? null : rd.GetString(4)
                    });
                }
                return list;
            }, ct);
        }

        public async Task<WorkloadMeeting> CreateMeetingAsync(DateTime meetingDate, string? createdBy, CancellationToken ct = default)
        {
            var id = Guid.NewGuid();
            var now = DateTime.UtcNow;

            await RetryPolicy.Pipeline.ExecuteAsync(async innerCt =>
            {
                const string sql = @"
INSERT INTO dbo.WorkloadMeetings (Id, MeetingDate, Notes, CreatedAt, CreatedBy)
VALUES (@Id, @MeetingDate, NULL, @CreatedAt, @CreatedBy);";

                await using var cn = new SqlConnection(_cs);
                await cn.OpenAsync(innerCt);
                await using var cmd = new SqlCommand(sql, cn);
                cmd.CommandTimeout = SqlTimeouts.Batch;
                AddParameter(cmd, "@Id", id);
                AddParameter(cmd, "@MeetingDate", meetingDate.Date);
                AddParameter(cmd, "@CreatedAt", now);
                AddParameter(cmd, "@CreatedBy", (object?)createdBy ?? DBNull.Value);
                await cmd.ExecuteNonQueryAsync(innerCt);
            }, ct);

            return new WorkloadMeeting
            {
                Id          = id,
                MeetingDate = meetingDate.Date,
                Notes       = null,
                CreatedAt   = now,
                CreatedBy   = createdBy
            };
        }

        public async Task<bool> SaveMeetingNotesAsync(Guid meetingId, string? notes, CancellationToken ct = default)
        {
            return await RetryPolicy.Pipeline.ExecuteAsync(async innerCt =>
            {
                const string sql = LatestMeetingGuard + @"
UPDATE dbo.WorkloadMeetings SET Notes = @Notes WHERE Id = @MeetingId;
SELECT CAST(1 AS BIT);";

                await using var cn = new SqlConnection(_cs);
                await cn.OpenAsync(innerCt);
                await using var cmd = new SqlCommand(sql, cn);
                cmd.CommandTimeout = SqlTimeouts.Batch;
                AddParameter(cmd, "@MeetingId", meetingId);
                AddParameter(cmd, "@Notes", (object?)notes ?? DBNull.Value);
                return Convert.ToBoolean(await cmd.ExecuteScalarAsync(innerCt));
            }, ct);
        }

        public async Task<IReadOnlyList<WorkloadMeetingProject>> GetProjectsForMeetingAsync(Guid meetingId, CancellationToken ct = default)
        {
            return await RetryPolicy.Pipeline.ExecuteAsync(async innerCt =>
            {
                const string sql = @"
SELECT Id, MeetingId, Wbs1, Priority, Notes
FROM dbo.WorkloadMeetingProjects
WHERE MeetingId = @MeetingId
ORDER BY Priority, Wbs1;";

                await using var cn = new SqlConnection(_cs);
                await cn.OpenAsync(innerCt);
                await using var cmd = new SqlCommand(sql, cn);
                cmd.CommandTimeout = SqlTimeouts.UiFacing;
                AddParameter(cmd, "@MeetingId", meetingId);

                var list = new List<WorkloadMeetingProject>();
                await using var rd = await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess, innerCt);
                while (await rd.ReadAsync(innerCt))
                {
                    list.Add(new WorkloadMeetingProject
                    {
                        Id        = rd.GetGuid(0),
                        MeetingId = rd.GetGuid(1),
                        Wbs1      = rd.GetString(2),
                        Priority  = rd.GetByte(3),
                        Notes     = rd.IsDBNull(4) ? null : rd.GetString(4)
                    });
                }
                return list;
            }, ct);
        }

        public async Task<bool> UpsertProjectPriorityAsync(Guid meetingId, string wbs1, int priority, string? notes, CancellationToken ct = default)
        {
            notes = NormaliseNote(notes);
            return await RetryPolicy.Pipeline.ExecuteAsync(async innerCt =>
            {
                await using var cn = new SqlConnection(_cs);
                await cn.OpenAsync(innerCt);

                if (priority == 0)
                {
                    const string deleteSql = LatestMeetingGuard + @"
DELETE FROM dbo.WorkloadMeetingProjects
WHERE MeetingId = @MeetingId AND Wbs1 = @Wbs1;
SELECT CAST(1 AS BIT);";
                    // Row 2440: with the 0-5 CHECK a note keeps its job in the meeting at Priority 0.
                    const string clearKeepingNoteSql = LatestMeetingGuard + @"
UPDATE dbo.WorkloadMeetingProjects
SET Priority = 0, Notes = COALESCE(@Notes, Notes)
WHERE MeetingId = @MeetingId AND Wbs1 = @Wbs1
  AND NULLIF(LTRIM(RTRIM(COALESCE(@Notes, Notes))), N'') IS NOT NULL;
DELETE FROM dbo.WorkloadMeetingProjects
WHERE MeetingId = @MeetingId AND Wbs1 = @Wbs1
  AND NULLIF(LTRIM(RTRIM(COALESCE(@Notes, Notes))), N'') IS NULL;
SELECT CAST(1 AS BIT);";
                    await using var cmd = new SqlCommand(_allowsNotesWithoutPriority ? clearKeepingNoteSql : deleteSql, cn);
                    cmd.CommandTimeout = SqlTimeouts.Batch;
                    AddParameter(cmd, "@MeetingId", meetingId);
                    cmd.Parameters.Add(new SqlParameter("@Wbs1", SqlDbType.NVarChar, 50) { Value = wbs1 });
                    if (_allowsNotesWithoutPriority)
                        cmd.Parameters.Add(new SqlParameter("@Notes", SqlDbType.NVarChar, -1) { Value = (object?)notes ?? DBNull.Value });
                    return Convert.ToBoolean(await cmd.ExecuteScalarAsync(innerCt));
                }
                else
                {
                    // C05 (row 2451): HOLDLOCK, like the notes MERGE below. Without it a priority MERGE and a
                    // first-note MERGE for the same (MeetingId, Wbs1) can both take NOT MATCHED and one hits
                    // UQ_WorkloadMeetingProjects_MeetingWbs1.
                    const string upsertSql = LatestMeetingGuard + @"
MERGE dbo.WorkloadMeetingProjects WITH (HOLDLOCK) AS target
USING (SELECT @MeetingId AS MeetingId, @Wbs1 AS Wbs1) AS source
ON target.MeetingId = source.MeetingId AND target.Wbs1 = source.Wbs1
WHEN MATCHED THEN
    UPDATE SET Priority = @Priority
WHEN NOT MATCHED THEN
    INSERT (Id, MeetingId, Wbs1, Priority, Notes)
    VALUES (NEWID(), @MeetingId, @Wbs1, @Priority, @Notes);
SELECT CAST(1 AS BIT);";
                    await using var cmd = new SqlCommand(upsertSql, cn);
                    cmd.CommandTimeout = SqlTimeouts.Batch;
                    AddParameter(cmd, "@MeetingId", meetingId);
                    cmd.Parameters.Add(new SqlParameter("@Wbs1", SqlDbType.NVarChar, 50) { Value = wbs1 });
                    AddParameter(cmd, "@Priority", (byte)priority);
                    AddParameter(cmd, "@Notes", (object?)notes ?? DBNull.Value);
                    return Convert.ToBoolean(await cmd.ExecuteScalarAsync(innerCt));
                }
            }, ct);
        }

        public async Task<bool> SaveProjectNotesAsync(Guid meetingId, string wbs1, string? notes, CancellationToken ct = default)
        {
            notes = NormaliseNote(notes);
            return await RetryPolicy.Pipeline.ExecuteAsync(async innerCt =>
            {
                const string updateSql = LatestMeetingGuard + @"
UPDATE dbo.WorkloadMeetingProjects
SET Notes = @Notes
WHERE MeetingId = @MeetingId AND Wbs1 = @Wbs1;
SELECT CAST(1 AS BIT);";
                // Row 2440: with the 0-5 CHECK a note on a job with no row creates one at Priority 0,
                // and clearing the note of a Priority 0 row removes the row (nothing left to keep).
                // HOLDLOCK: two clients writing the first note for the same job serialise on the key range
                // instead of both taking NOT MATCHED and one hitting UQ_WorkloadMeetingProjects_MeetingWbs1.
                const string mergeSql = LatestMeetingGuard + @"
MERGE dbo.WorkloadMeetingProjects WITH (HOLDLOCK) AS target
USING (SELECT @MeetingId AS MeetingId, @Wbs1 AS Wbs1) AS source
ON target.MeetingId = source.MeetingId AND target.Wbs1 = source.Wbs1
WHEN MATCHED AND target.Priority = 0 AND NULLIF(LTRIM(RTRIM(@Notes)), N'') IS NULL THEN
    DELETE
WHEN MATCHED THEN
    UPDATE SET Notes = @Notes
WHEN NOT MATCHED AND NULLIF(LTRIM(RTRIM(@Notes)), N'') IS NOT NULL THEN
    INSERT (Id, MeetingId, Wbs1, Priority, Notes)
    VALUES (NEWID(), @MeetingId, @Wbs1, 0, @Notes);
SELECT CAST(1 AS BIT);";

                await using var cn = new SqlConnection(_cs);
                await cn.OpenAsync(innerCt);
                await using var cmd = new SqlCommand(_allowsNotesWithoutPriority ? mergeSql : updateSql, cn);
                cmd.CommandTimeout = SqlTimeouts.Batch;
                AddParameter(cmd, "@MeetingId", meetingId);
                cmd.Parameters.Add(new SqlParameter("@Wbs1", SqlDbType.NVarChar, 50) { Value = wbs1 });
                cmd.Parameters.Add(new SqlParameter("@Notes", SqlDbType.NVarChar, -1) { Value = (object?)notes ?? DBNull.Value });
                return Convert.ToBoolean(await cmd.ExecuteScalarAsync(innerCt));
            }, ct);
        }

        public async Task DeleteMeetingAsync(Guid meetingId, CancellationToken ct = default)
        {
            await RetryPolicy.Pipeline.ExecuteAsync(async innerCt =>
            {
                const string sql = @"
DELETE FROM dbo.WorkloadMeetings WHERE Id = @Id;";

                await using var cn = new SqlConnection(_cs);
                await cn.OpenAsync(innerCt);
                await using var cmd = new SqlCommand(sql, cn);
                cmd.CommandTimeout = SqlTimeouts.Batch;
                AddParameter(cmd, "@Id", meetingId);
                await cmd.ExecuteNonQueryAsync(innerCt);
            }, ct);
        }

        public async Task CarryForwardProjectsAsync(Guid sourceMeetingId, Guid targetMeetingId, CancellationToken ct = default)
        {
            await RetryPolicy.Pipeline.ExecuteAsync(async innerCt =>
            {
                const string sql = @"
INSERT INTO dbo.WorkloadMeetingProjects (Id, MeetingId, Wbs1, Priority, Notes)
SELECT NEWID(), @TargetMeetingId, src.Wbs1, src.Priority, src.Notes
FROM dbo.WorkloadMeetingProjects src
WHERE src.MeetingId = @SourceMeetingId
  -- every prioritised job, and (row 2440) a Priority 0 job only while it carries a note
  AND (src.Priority > 0 OR NULLIF(LTRIM(RTRIM(src.Notes)), N'') IS NOT NULL)
  AND NOT EXISTS (
      SELECT 1 FROM dbo.WorkloadMeetingProjects existing
      WHERE existing.MeetingId = @TargetMeetingId AND existing.Wbs1 = src.Wbs1
  );";

                await using var cn = new SqlConnection(_cs);
                await cn.OpenAsync(innerCt);
                await using var cmd = new SqlCommand(sql, cn);
                cmd.CommandTimeout = SqlTimeouts.Batch;
                AddParameter(cmd, "@SourceMeetingId", sourceMeetingId);
                AddParameter(cmd, "@TargetMeetingId", targetMeetingId);
                await cmd.ExecuteNonQueryAsync(innerCt);
            }, ct);
        }

        private static void AddParameter(SqlCommand cmd, string name, object? value)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
    }
}
