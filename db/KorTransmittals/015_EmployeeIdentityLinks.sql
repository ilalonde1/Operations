/*
015_EmployeeIdentityLinks.sql

Board row 10464, Codex whole audit of Financials 20 Dec 2026, findings D29 / D30 and Jim's X32 (a partner's
earlier Deltek ID not counted with his current one). Ian, 20 Dec (#157824): "Approved list, names only suggest".

Until now the grades folded an inactive Deltek employee ID into the one active ID with the same first and last
name. That can merge two different people who share a name, and misses a person whose name was spelled
differently. From this change the grades combine an earlier ID with a current one ONLY when the pair is in this
table. The app still finds same-name pairs, but only SHOWS them as suggestions ("possible earlier ID, not
combined until approved") on the person's details.

CHANGES: creates dbo.EmployeeIdentityLink when it is missing. Inserts NO rows: every pair is Ian's to approve.
To approve a pair (an example; use the real IDs):
    INSERT INTO dbo.EmployeeIdentityLink (OldEmployeeId, CurrentEmployeeId, ApprovedBy, Note)
    VALUES (N'P0011', N'E0062', N'ilalonde', N'Same person: partner ID before, employee ID now');
To withdraw one: DELETE FROM dbo.EmployeeIdentityLink WHERE OldEmployeeId = N'P0011';
An old ID can point to one current ID only (primary key); an ID cannot point to itself (check constraint).

The app reads this table with the KorTransmittals connection it already uses for the grade snapshots
(DatabaseOptions.KorTransmittalsDb). If the table is missing the app grades every ID on its own and says the
list is not set up. Read-only for the app: it never writes here.

APPLY as sa on KOR-APP01\SQLEXPRESS, database KorTransmittals, on Ian's yes. Safe to run twice.
Read back: the last SELECT returns the table's columns (5) and 0 rows.
*/
USE KorTransmittals;
GO

IF OBJECT_ID(N'dbo.EmployeeIdentityLink', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EmployeeIdentityLink (
        OldEmployeeId      NVARCHAR(50)  NOT NULL CONSTRAINT PK_EmployeeIdentityLink PRIMARY KEY,
        CurrentEmployeeId  NVARCHAR(50)  NOT NULL,
        ApprovedBy         NVARCHAR(100) NOT NULL,
        ApprovedAtUtc      DATETIME2(0)  NOT NULL CONSTRAINT DF_EmployeeIdentityLink_ApprovedAtUtc DEFAULT SYSUTCDATETIME(),
        Note               NVARCHAR(400) NULL,
        CONSTRAINT CK_EmployeeIdentityLink_NotSelf CHECK (OldEmployeeId <> CurrentEmployeeId)
    );
END
GO

SELECT c.name AS ColumnName, t.name AS TypeName
FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID(N'dbo.EmployeeIdentityLink')
ORDER BY c.column_id;
SELECT COUNT(*) AS ApprovedLinks FROM dbo.EmployeeIdentityLink;
GO
