-- Real close fault: row 2240's text-evidence-only completion, through the SQL used by lane_row and directly.
-- Run before the migration for red, and inside its ONE rolled-back rehearsal for green.
-- The caller must own a rolled-back transaction. No COMMIT appears in this fixture.
IF @@TRANCOUNT = 0 THROW 51870, 'proof cases require an outer rolled-back transaction', 1;
SET XACT_ABORT OFF;
DECLARE @Row int, @Refused int = 0;
INSERT oversight.Commitment(Owner,What,DoneWhen,State,RecordedBy,Budget)
SELECT N'Framework',What,DoneWhen,N'doing',N'zz-test-proof-close',N'rolled-back close probe'
FROM oversight.Commitment WHERE Id=2240;
SET @Row = SCOPE_IDENTITY();
BEGIN TRY
  UPDATE oversight.Commitment SET State=N'done',Evidence=N'16:09 Framework: 24 Nov 16:1x DONE',ClosedAtUtc=SYSDATETIMEOFFSET() WHERE Id=@Row;
END TRY BEGIN CATCH
  IF ERROR_NUMBER()=51871 SET @Refused+=1; ELSE THROW;
END CATCH;
BEGIN TRY
  UPDATE oversight.Commitment SET State=N'dropped',Evidence=N'no longer needed' WHERE Id=@Row;
END TRY BEGIN CATCH
  IF ERROR_NUMBER()=51871 SET @Refused+=1; ELSE THROW;
END CATCH;
SELECT @Refused AS RefusedOfTwo, XACT_STATE() AS TransactionState;
IF @Refused<>2 THROW 51870, 'RED: text evidence closed/dropped an in-scope row without proof', 1;
