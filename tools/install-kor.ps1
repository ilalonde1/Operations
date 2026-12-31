#Requires -Version 7.0
<#
.SYNOPSIS
    Install the `kor` CLI (Kor.Operations.Framework.Cli - the Knowledge IDE's one command, Framework
    docs/KNOWLEDGE-IDE-PLAN.md K2) to its own folder C:\KOR-Operations\kor, so Claude Code hooks can call it. A copy of
    tools/install-netops.ps1 with the names changed: publish to a stage, then swap file by file (a loaded file is renamed
    to <name>.old-<time>, never deleted), every file hash-verified. Framework-dependent; not single-file.
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$proj = Join-Path $repo 'Kor.Operations.Framework.Cli\Kor.Operations.Framework.Cli.csproj'
# Its OWN folder, never netops' C:\KOR-Operations\cli: on 2 Nov the first install into the shared folder replaced 9 of
# netops' newer dependency DLLs (Microsoft.Identity.Client 4.83.1 and others) with older ones and netops stopped
# starting ("Could not load ... Microsoft.Identity.Client, Version=4.83.1.0"). Two apps, two folders.
$dest = 'C:\KOR-Operations\kor'

# No kor swap during a run on either machine (D12, #122601), and none from a checkout behind the installed kor: kor.exe is every
# folder's hook, so an older build takes checks out everywhere (#156027). A broken kor cannot answer: rename its kor.exe first.
$kor = Join-Path $dest 'kor.exe'
$installed = Test-Path -LiteralPath $kor
function Assert-MachinesFree {
    $shown = & $kor machine show | Out-String
    if ($LASTEXITCODE -ne 0) { throw "kor machine show failed ($LASTEXITCODE), so a run on KOR-210 or KOR-302N cannot be ruled out: nothing installed." }
    foreach ($m in 'KOR-210', 'KOR-302N') { if ($shown -notmatch "(?m)^$m FREE\b") { throw "$m is not shown FREE, nothing installed: $($shown.Trim())" } }
}
if ($installed) {
    Assert-MachinesFree
    if ("$(& $kor --version)" -notmatch '\+([0-9a-f]{40})\s*$') { throw "kor --version names no commit, so an older build cannot be told from a newer one: nothing installed." }
    & git -C $repo merge-base --is-ancestor $Matches[1] HEAD
    if ($LASTEXITCODE -ne 0) { throw "HEAD of $repo does not contain the installed kor's commit $($Matches[1]): this install would go backwards. Fetch and merge first." }
}

$stage = Join-Path $env:TEMP 'kor-cli-publish'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force -Confirm:$false }
New-Item -ItemType Directory -Force $dest | Out-Null
Write-Host "Publishing kor -> $stage" -ForegroundColor Cyan
& dotnet publish $proj -c Release -r win-x64 --self-contained false -o $stage --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)." }
if (-not (Test-Path (Join-Path $stage 'kor.exe'))) { throw "no kor.exe in $stage after publish." }
if ($installed) { Assert-MachinesFree }   # again: a run may have started during the publish
$stamp = Get-Date -Format 'yyyyMMddHHmmss'; $swapped = 0; $same = 0
foreach ($f in Get-ChildItem $stage -Recurse -File) {
    $rel = $f.FullName.Substring($stage.Length).TrimStart('\')
    $target = Join-Path $dest $rel
    New-Item -ItemType Directory -Force (Split-Path $target -Parent) | Out-Null
    if (Test-Path -LiteralPath $target) {
        if ((Get-FileHash -LiteralPath $target).Hash -eq (Get-FileHash -LiteralPath $f.FullName).Hash) { $same++; continue }
        Rename-Item -LiteralPath $target -NewName "$([IO.Path]::GetFileName($target)).old-$stamp"
    }
    Copy-Item -LiteralPath $f.FullName -Destination $target
    $swapped++
}
$bad = @(Get-ChildItem $stage -Recurse -File | Where-Object { (Get-FileHash -LiteralPath $_.FullName).Hash -ne (Get-FileHash -LiteralPath (Join-Path $dest $_.FullName.Substring($stage.Length).TrimStart('\'))).Hash })
if ($bad.Count) { throw "$($bad.Count) file(s) in $dest do not match the build: $($bad.Name -join ', ')" }
Write-Host "kor files: $swapped replaced, $same unchanged, every file hash-verified." -ForegroundColor Green
Write-Host "kor installed: $(Join-Path $dest 'kor.exe'). Try: kor --version ; kor ping" -ForegroundColor Green
exit 0
