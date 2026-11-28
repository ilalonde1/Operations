# Uses the existing installed replay, IssueCheck wiring runner, and house SQL applier.
# Only the three Framework projects are tested; no solution build. No migration apply option.
param(
    [string]$Drafter = 'C:\VIsual Studio Projects\KOR.Drafter-proof-to-close',
    [string]$Framework = 'C:\VIsual Studio Projects\Framework-proof-to-close',
    [string]$Transcript = 'C:\Users\ilalonde\.claude\projects\C--VIsual-Studio-Projects-Framework\fa93ad77-7578-4f8b-a60b-b8ad6945c7b2.jsonl',
    [string]$EvidenceDir = 'C:\VIsual Studio Projects\_scratch\proof-to-close',
    [switch]$PrepareOnly
)
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$migration = Join-Path $Drafter 'db/192_AClosureIsProvedByARun.sql'
$applier = Join-Path $Drafter 'db/tools/Invoke-KorSqlScript.ps1'
$settings = 'C:\VIsual Studio Projects\Framework\.claude\settings.json'
$entry = 'C:/KOR-Operations/kor/kor.exe enforce --module "Framework" --hook'
$cli = Join-Path $repo 'Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll'
foreach ($file in @($migration, $applier, $Transcript, $settings, $cli)) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing prerequisite: $file" }
}
New-Item -ItemType Directory -Path $EvidenceDir -Force | Out-Null
& dotnet test (Join-Path $repo 'Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj') -c Debug -nologo --filter 'FullyQualifiedName~ProofToClose|FullyQualifiedName~K4Tests'
if ($LASTEXITCODE -ne 0) { throw 'Focused C# cases failed' }
& python -I (Join-Path $Framework 'tools/proof_to_close_test.py')
if ($LASTEXITCODE -ne 0) { throw 'Python close-route cases failed' }
& python -I (Join-Path $Drafter 'db/tools/lint_rehearsal.py') $migration
if ($LASTEXITCODE -ne 0) { throw 'House rehearsal lint failed' }
$lines = & dotnet $cli prove --row 2240 --entry $entry --settings $settings --replay role --bad ($Transcript + ':4729') --good ($Transcript + ':4639') --dry-run
if ($LASTEXITCODE -ne 0) { throw 'Installed proof failed' }
$receipt = $lines | Where-Object { $_.StartsWith('{') }
if (@($receipt).Count -ne 1 -or ($receipt | ConvertFrom-Json).schema -ne 'kor-proof/v1') { throw 'No unambiguous proof receipt' }
[IO.File]::WriteAllText((Join-Path $EvidenceDir 'installed-proof.json'), $receipt)
$sql = [IO.File]::ReadAllText($migration)
$marker = "DECLARE @ProofJson nvarchar(max) = N'';"
if (($sql.Split(@($marker), [StringSplitOptions]::None)).Count -ne 2) { throw 'Migration proof placeholder changed' }
$sql = $sql.Replace($marker, "DECLARE @ProofJson nvarchar(max) = N'" + $receipt.Replace("'", "''") + "';")
if (-not $sql.Contains("DECLARE @Confirm nvarchar(100) = N'';")) { throw 'Rehearsal refuses a nonempty apply phrase' }
$prepared = Join-Path $EvidenceDir '192-prepared-rollback.sql'
[IO.File]::WriteAllText($prepared, $sql)
if ($PrepareOnly) { Write-Output "Prepared, not rehearsed: $prepared"; return }
$clock = [Diagnostics.Stopwatch]::StartNew()
Write-Output ('Live rolled-back DDL rehearsal starts ' + [DateTime]::UtcNow.ToString('O'))
& $applier -Path $prepared -Database KorStandards
Write-Output ('Rehearsal returned after ' + $clock.Elapsed.TotalSeconds.ToString('F3') + ' seconds at ' + [DateTime]::UtcNow.ToString('O'))
