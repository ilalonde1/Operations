/*
017_FxRates.sql

Board row 10572 (KOR Financials). Ian, 22 Dec 2026 ("yes - go - efficiently"), on US dollars shown in Canadian:
  1. One rule on every screen and in the MCP server: a US dollar amount converts at the average rate of the year
     it belongs to.
  2. A closed year is fixed: the accountants' final rate when one is entered, otherwise the average of that
     year's published daily rates.
  3. The current year is the average of the published daily rates so far this year, refreshed automatically, and
     marked provisional on screen until the year closes.
The published rate is the Bank of Canada's daily USD to CAD rate (its public Valet service, series FXUSDCAD).

CHANGES, all in KorTransmittals:
  creates  dbo.FxDailyRate        one row per published day: RateDate, UsdToCad, Source, FetchedAtUtc.
                                  Filled by the FxDailyRates job of Kor.Operations.FileSync.Service (KOR-APP01),
                                  which adds the days published after the last stored day and never changes a stored
                                  day (a day missing earlier in the table is not filled in by the job).
  creates  dbo.FxYearFinalRate    one row per year the accountants have closed: RateYear, UsdToCad, EnteredBy,
                                  EnteredAtUtc, Note. Entered by hand, here, as sa. The job never writes it.
  adds     dbo.FxYearFinalRate    2025 = 1.3985, when the year has no row yet. It is the rate behind Daler's 2025
                                  Financial Performance figures (DMCL's whole-year average; brain record
                                  reference_daler_financial_deck_reconciliation, #118321, checked to the cent on
                                  2025 Feb). 2024 and 2026 are NOT entered: the published averages apply, as Ian ruled.
  adds     FileSync.Jobs          'FxDailyRates', Mode 'Live', every day at 15:00, when it is missing. The cron
                                  Quartz actually fires on is the one in FileSyncSchedulingCatalog.cs; the
                                  CronExpression column is what the Command Center shows (as migration 014 says).
  lets     mcp_app                into KorTransmittals when it is not a user there yet, and gives it SELECT on the
                                  two tables and nothing else.
No existing row is changed: a second run creates nothing and inserts nothing, with ONE exception to know: the 2025
seed is guarded only by "no row for 2025", so if 2025 is withdrawn with the DELETE below, running this script again
puts 1.3985 back as final.

WHICH LOGIN NEEDS WHICH RIGHT:
  transmittals_app  (the desktop app's KorTransmittalsDb connection, and the FileSync service's
                    KOR_FILESYNC_KORTRANSMITTALSDB): reads both tables, and the service INSERTs into
                    dbo.FxDailyRate. It is already db_datareader and db_datawriter in this database (read from
                    sys.database_role_members on 22 Dec 2026), so this script grants it nothing.
  mcp_app           (the MCP server, the same server with Initial Catalog = KorTransmittals, as migration 016):
                    SELECT on dbo.FxDailyRate and dbo.FxYearFinalRate. Granted below.

To enter a year's final rate once the accountants give it (an example; use the real figure):
    INSERT INTO dbo.FxYearFinalRate (RateYear, UsdToCad, EnteredBy, Note)
    VALUES (2026, 1.3912, N'ilalonde', N'DMCL whole-year average, 2026 year end');
To withdraw one: DELETE FROM dbo.FxYearFinalRate WHERE RateYear = 2026;  (the year goes back to its published average)

Until this script is applied the app and the MCP server convert exactly as they did before (the configured
rates), say the rate tables are not set up, and mark every converted figure provisional. Nothing fails.

CHANGES EVEN BEFORE 017 (with the app and MCP release that carries the rule, whether or not this script has run):
  - Partner Financials, the 2026 page: the 2025 rows of the year-over-year convert at the configured 2025 rate, not at
    the 2026 one as before, so the two partner pages agree on 2025. Accepted by the lead on 22 Dec 2026.
  - Every converted figure is marked provisional and names the configured rate as configured, not as an average.
  - Nothing else moves until the tables hold rates: every other figure converts at the configured rates as before
    (live comparison of 22 Dec 2026: 1,236 of 1,242 cases match with the tables absent).

APPLY as sa on KOR-APP01\SQLEXPRESS, database KorTransmittals, on Ian's yes, BEFORE or AFTER the FileSync
service that carries the job is deployed (either order is safe: without the row the job skips; without the
runner a manual fire lands on the no-op runner). The first run of the job fills dbo.FxDailyRate from the
start of the series (3 Jan 2017; 2,487 days on 22 Dec 2026). To fill it at once, by hand, on KOR-APP01:
    Kor.Operations.FileSync.Service.exe fx-rates
Safe to run twice.
Read back: the last four SELECTs return the columns of the two tables (4 and 5), the final rates (1 row:
2025, 1.398500), the job row (FxDailyRates, Live, enabled) and mcp_app's 2 SELECT rights.

PROBES: none
*/
USE KorTransmittals;
GO
SET XACT_ABORT ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'FileSync.Jobs', N'U') IS NULL
    THROW 50017, 'FileSync.Jobs does not exist in this database: is this KorTransmittals?', 1;

IF OBJECT_ID(N'dbo.FxDailyRate', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.FxDailyRate (
        RateDate      DATE           NOT NULL CONSTRAINT PK_FxDailyRate PRIMARY KEY,
        UsdToCad      DECIMAL(9, 4)  NOT NULL,
        Source        NVARCHAR(100)  NOT NULL,
        FetchedAtUtc  DATETIME2(0)   NOT NULL CONSTRAINT DF_FxDailyRate_FetchedAtUtc DEFAULT SYSUTCDATETIME(),
        CONSTRAINT CK_FxDailyRate_Rate CHECK (UsdToCad > 0)
    );
END

IF OBJECT_ID(N'dbo.FxYearFinalRate', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.FxYearFinalRate (
        RateYear      INT            NOT NULL CONSTRAINT PK_FxYearFinalRate PRIMARY KEY,
        UsdToCad      DECIMAL(9, 6)  NOT NULL,
        EnteredBy     NVARCHAR(100)  NOT NULL,
        EnteredAtUtc  DATETIME2(0)   NOT NULL CONSTRAINT DF_FxYearFinalRate_EnteredAtUtc DEFAULT SYSUTCDATETIME(),
        Note          NVARCHAR(400)  NULL,
        CONSTRAINT CK_FxYearFinalRate_Year CHECK (RateYear BETWEEN 1990 AND 2100),
        CONSTRAINT CK_FxYearFinalRate_Rate CHECK (UsdToCad > 0)
    );
END

IF NOT EXISTS (SELECT 1 FROM dbo.FxYearFinalRate WHERE RateYear = 2025)
    INSERT INTO dbo.FxYearFinalRate (RateYear, UsdToCad, EnteredBy, Note)
    VALUES (2025, 1.3985, N'migration 017',
            N'The rate behind Daler''s 2025 Financial Performance figures: DMCL''s whole-year average (brain record #118321).');

IF NOT EXISTS (SELECT 1 FROM FileSync.Jobs WHERE JobName = 'FxDailyRates')
    INSERT INTO FileSync.Jobs (JobName, DisplayName, Mode, CronExpression, Notes)
    VALUES ('FxDailyRates',
            N'US dollar rate: Bank of Canada daily rates',
            'Live',
            '0 0 15 * * ?',
            N'Every day 15:00: asks the Bank of Canada (Valet, series FXUSDCAD) for the daily USD to CAD rates after the last stored day and adds them to dbo.FxDailyRate. Sends nothing about KOR. Shadow fetches and writes nothing.');

IF NOT EXISTS (SELECT 1 FROM FileSync.Jobs WHERE JobName = 'FxDailyRates')
    THROW 50017, 'After 017 there is no FxDailyRates row in FileSync.Jobs; rolled back.', 1;

COMMIT TRANSACTION;
GO

-- This batch runs even if the one above failed (SSMS carries on after GO): never create the user anywhere but here.
IF DB_NAME() <> N'KorTransmittals' OR OBJECT_ID(N'dbo.FxDailyRate', N'U') IS NULL
BEGIN
    RAISERROR('017: not in KorTransmittals, or the tables were not created above; no user or right is added.', 16, 1);
    SET NOEXEC ON;
END
GO
IF DATABASE_PRINCIPAL_ID(N'mcp_app') IS NULL
    CREATE USER mcp_app FOR LOGIN mcp_app;
GO
GRANT SELECT ON dbo.FxDailyRate TO mcp_app;
GRANT SELECT ON dbo.FxYearFinalRate TO mcp_app;
GO
SET NOEXEC OFF;
GO

SELECT OBJECT_NAME(c.object_id) AS TableName, c.name AS ColumnName, t.name AS TypeName
FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE c.object_id IN (OBJECT_ID(N'dbo.FxDailyRate'), OBJECT_ID(N'dbo.FxYearFinalRate'))
ORDER BY TableName, c.column_id;
SELECT RateYear, UsdToCad, EnteredBy, Note FROM dbo.FxYearFinalRate ORDER BY RateYear;
SELECT JobName, DisplayName, Mode, CronExpression, Enabled FROM FileSync.Jobs WHERE JobName = 'FxDailyRates';
SELECT pr.name AS LoginUser, pe.permission_name AS Permission, OBJECT_NAME(pe.major_id) AS TableName
FROM sys.database_permissions pe JOIN sys.database_principals pr ON pr.principal_id = pe.grantee_principal_id
WHERE pr.name = N'mcp_app' AND pe.class = 1 AND OBJECT_NAME(pe.major_id) IN (N'FxDailyRate', N'FxYearFinalRate')
ORDER BY TableName;
GO
