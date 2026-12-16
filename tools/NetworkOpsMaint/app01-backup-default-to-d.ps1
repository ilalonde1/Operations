# ON KOR-APP01 as SYSTEM: SQL Server's DEFAULT backup folder goes from C: to D:\SqlBackups (Ian 15 Dec 2026, record #156681).
# Reaches every BACKUP that names no folder of its own or asks for InstanceDefaultBackupPath (JoeBrain's nightly, TraderBrain's,
# hand-made backups). Does NOT touch the nightly KOR backups to FS01 (they name their folder) or IanBrain (its own folder).
# NOT D:\SqlBackupArchive: an app that prunes "its" folder must never be pointed at the archive.
# Its test backup is refused to SYSTEM (Msg 916, seen 15 Dec) and proves nothing then: read the folder's rights, and look for
# the first real backup there. The default is changed BEFORE that test and is not put back if it fails.
# Restarts nothing. Prints the old value (to put it back: the same registry value) and what SQL itself answers afterwards.
$ErrorActionPreference = 'Stop'
$dir = 'D:\SqlBackups'; $svc = 'NT SERVICE\MSSQL$SQLEXPRESS'
$key = 'HKLM:\SOFTWARE\Microsoft\Microsoft SQL Server\MSSQL16.SQLEXPRESS\MSSQLServer'
$ask = { (& sqlcmd -S '.\SQLEXPRESS' -E -h -1 -W -t 20 -Q "SET NOCOUNT ON; SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(400))" 2>&1 | Out-String).Trim() }
$old = (Get-ItemProperty $key).BackupDirectory; $before = & $ask
New-Item -ItemType Directory -Force -Path $dir | Out-Null
& icacls.exe $dir /grant "${svc}:(OI)(CI)M" | Out-Null
if ($LASTEXITCODE -ne 0) { throw "could not give SQL Server write on $dir; the default folder was not changed" }
Set-ItemProperty -Path $key -Name BackupDirectory -Value $dir
# Proof that SQL Server itself can write there: a copy-only backup of the small 'model' database, then removed.
$test = Join-Path $dir 'write-test-model.bak'
$bak = (& sqlcmd -S '.\SQLEXPRESS' -E -b -t 60 -Q "BACKUP DATABASE [model] TO DISK = N'$test' WITH COPY_ONLY, INIT" 2>&1 | Out-String).Trim()
$wrote = Test-Path -LiteralPath $test
if ($wrote) { Remove-Item -LiteralPath $test }
[pscustomobject]@{
    RegistryWas = $old; RegistryNow = (Get-ItemProperty $key).BackupDirectory
    SqlSaidBefore = $before; SqlSaysNow = & $ask; SqlCanWriteThere = $wrote; TestBackup = $(if ($wrote) { 'ok, removed' } else { $bak })
}
