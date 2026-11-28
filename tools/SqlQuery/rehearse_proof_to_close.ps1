# Prepare and optionally REHEARSE migration 192. Deliberately no apply switch.
# Historical installed outcomes rebound only inside the SQL savepoint; not a production proof.
param(
    [string]$Drafter = 'C:\VIsual Studio Projects\KOR.Drafter-proof-to-close',
    [Parameter(Mandatory)][string]$Receipt,
    [string]$EvidenceDir = 'C:\VIsual Studio Projects\_scratch\proof-to-close-2',
    [switch]$PrepareOnly
)
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$migration = Join-Path $Drafter 'db/192_AClosureIsProvedByARun.sql'
$sql = [IO.File]::ReadAllText($migration).Replace([string][char]13,'')
$classification = [IO.File]::ReadAllText((Join-Path $repo 'docs/codex/CODEX-PROOF-TO-CLOSE-2-ROWKIND.md')).Replace([string][char]13,'')
$begin = '-- BEGIN ROWKIND VALUES'
$end = '-- END ROWKIND VALUES'
function ValuesBlock([string]$text) {
    $at=$text.IndexOf($begin)
    if($at -lt 0) { throw 'Missing reviewed VALUES list' }
    return $text.Substring($at,$text.IndexOf($end,$at)-$at)
}
if((ValuesBlock $sql) -cne (ValuesBlock $classification)) { throw 'SQL classifications differ from the reviewed list' }
$caseText=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'proof_to_close_round2_cases.sql')).Replace([string][char]13,'').TrimEnd()
if(-not $sql.Contains($caseText.Replace("'","''"))) { throw 'Migration does not contain the frozen SQL cases' }
& python -I (Join-Path $Drafter 'db/tools/lint_rehearsal.py') $migration
if($LASTEXITCODE -ne 0) { throw 'Migration lint failed' }
$proof = Get-Content -LiteralPath $Receipt -Raw | ConvertFrom-Json -AsHashtable
if($proof.schema -eq 'kor-proof/v1') {
    $proof.schema='kor-proof/v2'
    $proof.hookSetting='/hooks/PreToolUse/5/hooks/0'
    $proof.guard='coordinator-role'
    $proof.mechanism=$proof.hookEntry+[char]10+$proof.settings+'#'+$proof.hookSetting+[char]10+$proof.guard
    $proof.fixture=@{schema='kor-hook-replay/v1'; authority='SQL rehearsal fixture; not a generic replay attestation'}
    Write-Output 'Legacy installed outcomes used only for rolled-back SQL controls; NOT a generic-hook proof.'
}
$receiptJson=$proof|ConvertTo-Json -Depth 60 -Compress
$placeholder="DECLARE @ProofJson nvarchar(max) = N'';"
if(-not $sql.Contains($placeholder) -or -not $sql.Contains("DECLARE @Confirm nvarchar(100) = N'';")) { throw 'Unsafe migration placeholders' }
$sql=$sql.Replace($placeholder,"DECLARE @ProofJson nvarchar(max) = N'"+$receiptJson.Replace("'","''")+"';")
New-Item -ItemType Directory -Path $EvidenceDir -Force | Out-Null
$prepared=Join-Path $EvidenceDir '192-prepared-rollback.sql'
[IO.File]::WriteAllText($prepared,$sql)
if($PrepareOnly) { Write-Output "Prepared, not executed: $prepared"; return }
$clock=[Diagnostics.Stopwatch]::StartNew()
Write-Output ('Rehearsal start UTC '+[DateTime]::UtcNow.ToString('O'))
& (Join-Path $Drafter 'db/tools/Invoke-KorSqlScript.ps1') -Path $prepared -Database KorStandards
Write-Output ('Whole call seconds '+$clock.Elapsed.TotalSeconds.ToString('F3'))
