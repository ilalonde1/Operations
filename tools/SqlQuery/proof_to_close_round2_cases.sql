-- Cases first. Called within the migration's sole rolled-back rehearsal transaction.
-- @ProofJson is an observed installed receipt, rebound ONLY to a synthetic row for SQL boundary controls.
-- No production proof is issued by these cases. Errors must leave the row unchanged.
IF @@TRANCOUNT<>1 THROW 51870,'round two cases require one outer transaction',1;
IF COL_LENGTH('oversight.Commitment','RowKind') IS NULL THROW 51870,'RED: no declared check/work scope',1;
IF EXISTS(SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID('oversight.Commitment') AND name='RowKind' AND (is_nullable=1 OR default_object_id<>0))
 THROW 51870,'RED: RowKind must be NOT NULL with no default',1;
DECLARE @work int,@check int,@proof int,@old int,@n int=0,@rc int,@en int,@em nvarchar(2048),@xs int,@tc int,@ver nvarchar(20);
INSERT oversight.Commitment(Owner,What,DoneWhen,State,RecordedBy,Budget,RowKind)
 VALUES(N'zz-proof2',N'Deliver an existing test report',N'Report delivered',N'open',N'zz-proof2',N'rollback',N'work');
SET @work=SCOPE_IDENTITY();
UPDATE oversight.Commitment SET State=N'done',Evidence=N'delivered' WHERE Id=@work;
IF NOT EXISTS(SELECT 1 FROM oversight.Commitment WHERE Id=@work AND State=N'done') THROW 51870,'RED: work close jammed',1;
UPDATE oversight.Commitment SET State=N'open' WHERE Id=@work;
UPDATE oversight.Commitment SET State=N'dropped',Evidence=N'no longer needed' WHERE Id=@work;
IF NOT EXISTS(SELECT 1 FROM oversight.Commitment WHERE Id=@work AND State=N'dropped') THROW 51870,'RED: work drop jammed',1;
INSERT oversight.Commitment(Owner,What,DoneWhen,State,RecordedBy,Budget,RowKind,Mechanism)
 VALUES(N'zz-proof2',N'Build the role check',N'Refuses the real send',N'open',N'zz-proof2',N'rollback',N'check',JSON_VALUE(@ProofJson,'$.mechanism'));
SET @check=SCOPE_IDENTITY();
DECLARE @cases TABLE(Label nvarchar(200),SqlText nvarchar(max),Expected nvarchar(200));
INSERT @cases VALUES
 (N'check done without proof',N'UPDATE oversight.Commitment SET State=N''done'',Evidence=N''text'' WHERE Id=@r',N'%closure refused%'),
 (N'check drop without proof',N'UPDATE oversight.Commitment SET State=N''dropped'',Evidence=N''text'' WHERE Id=@r',N'%closure refused%'),
 (N'check cannot become work',N'UPDATE oversight.Commitment SET RowKind=N''work'' WHERE Id=@r',N'%scope approval%'),
 (N'mechanism cannot be renamed',N'UPDATE oversight.Commitment SET Mechanism=N''unrelated'' WHERE Id=@r',N'%scope approval%');
DECLARE @label nvarchar(200),@sql nvarchar(max),@expected nvarchar(200);
DECLARE probe2 CURSOR LOCAL FAST_FORWARD FOR SELECT Label,SqlText,Expected FROM @cases;
OPEN probe2;
FETCH NEXT FROM probe2 INTO @label,@sql,@expected;
WHILE @@FETCH_STATUS=0
BEGIN
 SET @sql=REPLACE(@sql,N'@r',CONVERT(nvarchar(12),@check));
 EXEC migration.usp_MigrationProbe @Label=@label,@Sql=@sql,@AsUser=N'opportunities_app',@ExpectError=51871,@ExpectLike=@expected,
  @Verdict=@ver OUTPUT,@ErrorNumber=@en OUTPUT,@ErrorMessage=@em OUTPUT,@XactState=@xs OUTPUT,@TranCount=@tc OUTPUT;
 IF @ver<>N'ok' OR @xs<>1 OR NOT EXISTS(SELECT 1 FROM oversight.Commitment WHERE Id=@check AND State=N'open' AND RowKind=N'check' AND Mechanism=JSON_VALUE(@ProofJson,'$.mechanism'))
  THROW 51870,'RED: refusal did not preserve the check row',1;
 SET @n+=1;
 FETCH NEXT FROM probe2 INTO @label,@sql,@expected;
END;
CLOSE probe2;
DEALLOCATE probe2;
DECLARE @j nvarchar(max)=JSON_MODIFY(JSON_MODIFY(@ProofJson,'$.row',@check),'$.subject',
 (SELECT LOWER(CONVERT(varchar(64),HASHBYTES('SHA2_256',Owner+NCHAR(31)+What+NCHAR(31)+DoneWhen),2)) FROM oversight.Commitment WHERE Id=@check));
INSERT brain.Event(Module,Kind,Ref,Outcome,Detail,Actor) VALUES(N'Framework',N'gate',N'proof:probe',N'proof-pass',@j,N'zz-proof2');
SET @proof=SCOPE_IDENTITY();
INSERT brain.Event(AtUtc,Module,Kind,Ref,Outcome,Detail,Actor) VALUES(DATEADD(hour,-25,SYSUTCDATETIME()),N'Framework',N'gate',N'proof:probe',N'proof-pass',@j,N'zz-proof2');
SET @old=SCOPE_IDENTITY();
DECLARE @state nvarchar(10)=N'done';
WHILE @n<6
BEGIN
 SET @sql=N'UPDATE oversight.Commitment SET State=N'''+@state+N''',Evidence=N''text'',ProofEventId='+CONVERT(nvarchar(12),@old)+N' WHERE Id='+CONVERT(nvarchar(12),@check);
 EXEC migration.usp_MigrationProbe @Label=N'expired proof close/drop',@Sql=@sql,@AsUser=N'opportunities_app',@ExpectError=51871,@ExpectLike=N'%closure refused%',
  @Verdict=@ver OUTPUT,@ErrorNumber=@en OUTPUT,@ErrorMessage=@em OUTPUT,@XactState=@xs OUTPUT,@TranCount=@tc OUTPUT;
 IF @ver<>N'ok' OR @xs<>1 OR NOT EXISTS(SELECT 1 FROM oversight.Commitment WHERE Id=@check AND State=N'open') THROW 51870,'RED: expired proof closed a row',1;
 SET @state=N'dropped'; SET @n+=1;
END;
UPDATE oversight.Commitment SET State=N'done',Evidence=N'proof',ProofEventId=@proof WHERE Id=@check;
IF NOT EXISTS(SELECT 1 FROM oversight.Commitment WHERE Id=@check AND State=N'done') THROW 51870,'RED: fresh relevant proof refused',1;
-- The historical unrelated proof for 2240 must never close that worktree-module row.
UPDATE oversight.Commitment SET State=N'open' WHERE Id=2240;
SET @sql=N'UPDATE oversight.Commitment SET State=N''done'',Evidence=N''unrelated role proof'',ProofEventId='+CONVERT(nvarchar(12),@proof)+N' WHERE Id=2240';
EXEC migration.usp_MigrationProbe @Label=N'2240 unrelated proof',@Sql=@sql,@AsUser=N'opportunities_app',@ExpectError=51871,@ExpectLike=N'%proof%',
 @Verdict=@ver OUTPUT,@ErrorNumber=@en OUTPUT,@ErrorMessage=@em OUTPUT,@XactState=@xs OUTPUT,@TranCount=@tc OUTPUT;
IF @ver<>N'ok' OR @xs<>1 THROW 51870,'RED: unrelated proof accepted',1;
SET @sql=N'UPDATE oversight.Commitment SET Mechanism=N'''+REPLACE(JSON_VALUE(@ProofJson,'$.mechanism'),'''','''''')+N''' WHERE Id=2240';
EXEC migration.usp_MigrationProbe @Label=N'2240 unapproved rename',@Sql=@sql,@AsUser=N'opportunities_app',@ExpectError=51871,@ExpectLike=N'%scope approval%',
 @Verdict=@ver OUTPUT,@ErrorNumber=@en OUTPUT,@ErrorMessage=@em OUTPUT,@XactState=@xs OUTPUT,@TranCount=@tc OUTPUT;
IF @ver<>N'ok' OR @xs<>1 THROW 51870,'RED: unapproved relevance rename accepted',1;
SELECT 11 AS round_two_controls_passed;
