# ON KOR-APP01 as SYSTEM, before the JoeBrain deploy of 15 Dec 2026 (Ian: yes to JoeBrain keeping only its newest 7 backups).
# 1. D:\SqlBackups\JoeBrain: SQL Server's write comes down from D:\SqlBackups; the site's pool gets Modify on THIS folder only,
#    so it can delete its own old files and nobody else's.
# 2. The kept joebrain-*.bak files go there from SQL's old folder on C: (copy, SHA-256 both sides, then remove), so the seven roll on.
# 3. A copy of the live site to C:\inetpub\_backup, to put back if the deploy is bad.
$ErrorActionPreference = 'Stop'
$own = 'D:\SqlBackups\JoeBrain'; $old = 'C:\Program Files\Microsoft SQL Server\MSSQL16.SQLEXPRESS\MSSQL\Backup'
New-Item -ItemType Directory -Force -Path $own | Out-Null
& icacls.exe $own /grant 'IIS AppPool\JoeBrain:(OI)(CI)M' | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'the pool was not given Modify; nothing moved' }
$moved = 0; $problems = @()
foreach ($f in Get-ChildItem -LiteralPath $old -File | Where-Object Name -match '^joebrain-\d{8}-\d{4}\.bak$') {
    $t = Join-Path $own $f.Name
    if (Test-Path -LiteralPath $t) { $problems += "$($f.Name): already there"; continue }
    Copy-Item -LiteralPath $f.FullName -Destination $t
    if ((Get-FileHash -LiteralPath $f.FullName).Hash -ne (Get-FileHash -LiteralPath $t).Hash) { $problems += "$($f.Name): hash differs, left on C:"; continue }
    Remove-Item -LiteralPath $f.FullName; $moved++
}
$back = "C:\inetpub\_backup\JoeBrain-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
& robocopy.exe 'C:\inetpub\JoeBrain' $back /E /R:1 /W:1 /NP /NFL /NDL /NJH /NJS | Out-Null
if ($LASTEXITCODE -ge 8) { $problems += "the site copy is not complete: robocopy exit $LASTEXITCODE" }
$n0 = @(Get-ChildItem 'C:\inetpub\JoeBrain' -Recurse -File).Count; $n1 = @(Get-ChildItem $back -Recurse -File).Count
[pscustomobject]@{
    Moved = $moved; Problems = @($problems); InOwnFolder = @(Get-ChildItem $own -File | Sort-Object Name | ForEach-Object Name)
    Rights = @((Get-Acl $own).Access | ForEach-Object { "$($_.IdentityReference) $($_.FileSystemRights)" })
    SiteCopy = "$back ($n1 of $n0 files)"; CFreeGB = [math]::Round((Get-PSDrive C).Free / 1GB, 2)
}
