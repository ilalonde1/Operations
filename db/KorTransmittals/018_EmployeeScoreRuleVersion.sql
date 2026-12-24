/*
018_EmployeeScoreRuleVersion.sql

KOR Financials, third Codex review (23 Dec 2026), rows D35 and 3-2: a saved quarterly grade does not say which grading
rule made it. The app took a saved row for one of today's rule when its score happened to fit today's formula, so a
change of method could be shown to a person as a trend in their work.

CHANGES, in KorTransmittals:
  adds     dbo.EmployeeScoreSnapshots.RuleVersion INT NULL: the number of the grading rule that made the row
           (EmployeePerformanceService.GradeRuleVersion in the app; 1 = the rule of 22 Dec 2026, 2 = the rule of 23 Dec 2026:
           the value of work on every job since 2020, older ones counting less). NULL = not recorded.
No existing row is changed: every grade saved before this script keeps NULL, because nothing on the row says which rule
made it, and a guess is the fault this script is for. No default is set, for the same reason: a row written by an app
that does not know the column must read as "not recorded".

WHAT THE APP DOES:
  before this script   it saves as it always has, without a number, and shows "Collecting data" in place of the saved
                       quarters of every person: no row can be shown to be of today's rule. Nothing fails. The
                       Compensation screen reads the saved grades as before.
  after this script    it writes the number with every grade it saves, and shows a person's saved quarters once two of
                       them carry the current number. The first can be the quarter the app is opened in after this
                       script, so a trend appears in the quarter after that.

KNOWN LIMIT: a PC still on an older build that opens Performance Summary updates this quarter's rows without touching
RuleVersion, so a row numbered 1 can hold a score of the older build's rule. Every PC should be on the new build before
the saved quarters are relied on; the new build puts it right the next time it loads.

RIGHTS: none granted. transmittals_app (the app's login) is db_datareader and db_datawriter here (017's header, read on
22 Dec 2026). The MCP server does not read this table.

APPLY as sa on KOR-APP01\SQLEXPRESS, database KorTransmittals, on Ian's yes, before or after the app that carries the
rule is published. Safe to run twice.
Read back: the last SELECT returns the column (int, nullable) and how many saved rows have no number.

PROBES: none
*/
USE KorTransmittals;
GO
SET XACT_ABORT ON;
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.EmployeeScoreSnapshots', N'U') IS NULL
    THROW 50018, 'dbo.EmployeeScoreSnapshots does not exist in this database: is this KorTransmittals?', 1;

IF COL_LENGTH(N'dbo.EmployeeScoreSnapshots', N'RuleVersion') IS NULL
    ALTER TABLE dbo.EmployeeScoreSnapshots ADD RuleVersion INT NULL;
GO

SELECT c.name AS ColumnName, t.name AS TypeName, c.is_nullable AS IsNullable,
       (SELECT COUNT(*) FROM dbo.EmployeeScoreSnapshots WHERE RuleVersion IS NULL) AS SavedRowsWithNoNumber
FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID(N'dbo.EmployeeScoreSnapshots') AND c.name = N'RuleVersion';
GO
