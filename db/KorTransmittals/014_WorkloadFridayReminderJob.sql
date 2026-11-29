/*
014_WorkloadFridayReminderJob.sql

Board row 8517 (Jim DesRoches, by text through Ian, 29 Nov 2026): "it would be great if every Friday
morning there was a reminder email automatically sent out to remind people to update their list and
update Deltek." The job is WorkloadFridayReminder in Kor.Operations.FileSync.Service: one more job on
the FileSync scheduler (KOR-APP01), Fridays 07:00, one email to the PMs and drafting managers who have
an active job on the Deltek hot list.

The service routes a job by its FileSync.Jobs row (JobName), and the cron shim skips with a warning
when there is no row. This adds that row, in SHADOW: a Shadow run reads Deltek, writes who it WOULD
address, who it left out and why, and the rendered email to
  %ProgramData%\KorOperations\FileSync\shadow\WorkloadFridayReminder\<stamp>\
and sends nothing. Ian reviews that and the wording, then flips Mode to Live in the Command Center.

CHANGES FileSync.Jobs and FileSync.JobKnobs only:
  adds  FileSync.Jobs      'WorkloadFridayReminder'  Mode 'Shadow', cron '0 0 7 ? * FRI'   when it is missing;
  adds  FileSync.JobKnobs  SenderAddress, DeltekDsn, DeltekCatalog for that job          when each is missing.
No existing row is changed: a second run inserts nothing, and it never puts a job back to Shadow or
overwrites a knob somebody has edited. The other knobs (Subject, GlobalCc, IgnoreNames, ShadowOutputDir)
are left out on purpose: they fall back to the defaults in WorkloadFridayReminderOptions, and the wording
lives in one place, WorkloadFridayReminderMessage.cs.

No secret is here. The Deltek login is KOR_FILESYNC_DELTEKUSER / KOR_FILESYNC_DELTEKPASSWORD on KOR-APP01,
the ones KorMapSync already uses. The cron Quartz actually fires on is the one in
FileSyncSchedulingCatalog.cs; the CronExpression column is what the Command Center shows.

APPLY as sa on KOR-APP01\SQLEXPRESS, database KorTransmittals, BEFORE or AFTER the service that carries
the job is deployed (either order is safe: without the row the job skips; without the runner a manual
fire lands on the no-op runner). Read back: the last two SELECTs return one job row (Shadow, enabled)
and three knob rows.

PROBES: none
*/
USE KorTransmittals;
GO
SET XACT_ABORT ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'FileSync.Jobs', N'U') IS NULL OR OBJECT_ID(N'FileSync.JobKnobs', N'U') IS NULL
    THROW 50014, 'FileSync.Jobs / FileSync.JobKnobs do not exist in this database: is this KorTransmittals?', 1;

IF NOT EXISTS (SELECT 1 FROM FileSync.Jobs WHERE JobName = 'WorkloadFridayReminder')
    INSERT INTO FileSync.Jobs (JobName, DisplayName, Mode, CronExpression, Notes)
    VALUES ('WorkloadFridayReminder',
            N'Friday reminder: update your list and Deltek',
            'Shadow',
            '0 0 7 ? * FRI',
            N'Fridays 07:00: one email from Jim to the PMs and drafting managers with an active job on the Deltek hot list. Recipients are active Deltek employees only; anyone left out is named in the run result. Read-only on Deltek.');

IF NOT EXISTS (SELECT 1 FROM FileSync.JobKnobs WHERE JobName = 'WorkloadFridayReminder' AND KnobName = 'SenderAddress')
    INSERT INTO FileSync.JobKnobs (JobName, KnobName, KnobValue) VALUES ('WorkloadFridayReminder', 'SenderAddress', N'jdesroches@korstructural.com');
IF NOT EXISTS (SELECT 1 FROM FileSync.JobKnobs WHERE JobName = 'WorkloadFridayReminder' AND KnobName = 'DeltekDsn')
    INSERT INTO FileSync.JobKnobs (JobName, KnobName, KnobValue) VALUES ('WorkloadFridayReminder', 'DeltekDsn', N'Deltek');
IF NOT EXISTS (SELECT 1 FROM FileSync.JobKnobs WHERE JobName = 'WorkloadFridayReminder' AND KnobName = 'DeltekCatalog')
    INSERT INTO FileSync.JobKnobs (JobName, KnobName, KnobValue) VALUES ('WorkloadFridayReminder', 'DeltekCatalog', N'C0000052267P_1_KOR00000000');

IF NOT EXISTS (SELECT 1 FROM FileSync.Jobs WHERE JobName = 'WorkloadFridayReminder')
    THROW 50014, 'After 014 there is no WorkloadFridayReminder row in FileSync.Jobs; rolled back.', 1;

COMMIT TRANSACTION;

SELECT JobName, DisplayName, Mode, CronExpression, Enabled FROM FileSync.Jobs WHERE JobName = 'WorkloadFridayReminder';
SELECT KnobName, KnobValue FROM FileSync.JobKnobs WHERE JobName = 'WorkloadFridayReminder' ORDER BY KnobName;
