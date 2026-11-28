/*
013_WorkloadMeetingNotesWithoutPriority.sql

Board row 2440 (V34 A21, Jim 27 Nov 45:22): a meeting note on a job with no priority. A job's meeting
note lives on its dbo.WorkloadMeetingProjects row, and that table only holds P1-P5 (the CHECK
Priority BETWEEN 1 AND 5 that SqlWorkloadMeetingStore.EnsureTablesAsync created, system-named, read
27 Nov 20:2x as CK__WorkloadM__Prior__09746778). So a job without a priority had nowhere to keep a
note, and clearing a priority deleted the note with the row. After this, Priority 0 means "no
priority, but the meeting has a note on it". The app writes a P0 row only with a non-blank note and
deletes it when the note is cleared; every P1-P5 reader (top list, chips, report, export, PM totals)
already leaves 0 out through PmToolsViewModel.IsPrioritised.

CHANGES dbo.WorkloadMeetingProjects only:
  drops   the CHECK whose definition is ([Priority]>=(1) AND [Priority]<=(5)), whatever its name;
  adds    CK_WorkloadMeetingProjects_Priority  CHECK (Priority BETWEEN 0 AND 5)  when it is missing.
No row is changed. Re-runnable: a second run finds nothing to drop and the named CHECK present.
The app turns the feature on when it sees CK_WorkloadMeetingProjects_Priority by name (the app login
cannot read a CHECK's definition); until then a note on an unprioritised job is refused with a message.

APPLY as sa on KOR-APP01\SQLEXPRESS, database KorTransmittals. Read back: the last SELECT returns one
row, CK_WorkloadMeetingProjects_Priority, ([Priority]>=(0) AND [Priority]<=(5)).

PROBES: none
*/
USE KorTransmittals;
GO
SET XACT_ABORT ON;
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
BEGIN TRANSACTION;

DECLARE @Table INT = OBJECT_ID(N'dbo.WorkloadMeetingProjects', N'U');
IF @Table IS NULL
    THROW 50013, 'dbo.WorkloadMeetingProjects does not exist in this database: is this KorTransmittals?', 1;

DECLARE @Old SYSNAME, @Sql NVARCHAR(400);
WHILE 1 = 1
BEGIN
    SET @Old = (SELECT TOP 1 name FROM sys.check_constraints
                WHERE parent_object_id = @Table
                  AND REPLACE(definition, N' ', N'') = N'([Priority]>=(1)AND[Priority]<=(5))');
    IF @Old IS NULL BREAK;
    SET @Sql = N'ALTER TABLE dbo.WorkloadMeetingProjects DROP CONSTRAINT ' + QUOTENAME(@Old) + N';';
    EXEC (@Sql);
END

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints
               WHERE parent_object_id = @Table AND name = N'CK_WorkloadMeetingProjects_Priority')
    ALTER TABLE dbo.WorkloadMeetingProjects
        ADD CONSTRAINT CK_WorkloadMeetingProjects_Priority CHECK (Priority BETWEEN 0 AND 5);

-- Exactly one CHECK may govern Priority afterwards: the named one, 0-5.
-- (The count assumes no other CHECK on this table mentions [Priority]; none did when read 27 Nov.)
IF (SELECT COUNT(*) FROM sys.check_constraints
    WHERE parent_object_id = @Table AND definition LIKE N'%[[]Priority]%') <> 1
   OR NOT EXISTS (SELECT 1 FROM sys.check_constraints
                  WHERE parent_object_id = @Table AND name = N'CK_WorkloadMeetingProjects_Priority'
                    AND REPLACE(definition, N' ', N'') = N'([Priority]>=(0)AND[Priority]<=(5))')
    THROW 50013, 'After 013, dbo.WorkloadMeetingProjects.Priority is not governed by exactly CK_WorkloadMeetingProjects_Priority (0-5); rolled back.', 1;

COMMIT TRANSACTION;

SELECT name, definition FROM sys.check_constraints
WHERE parent_object_id = OBJECT_ID(N'dbo.WorkloadMeetingProjects', N'U');
