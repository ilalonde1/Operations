#Requires -Version 7.0
<#
.SYNOPSIS
    Release the KOR Operations desktop app LOCALLY, to this machine only (for Ian).

.DESCRIPTION
    The fleet flow (tools/deploy-newerforma-app.ps1) drops a versioned zip on the firm share for every
    workstation. This is the opposite: a personal install on the machine it runs on, into C:\KOR-Operations,
    with Start Menu + Desktop shortcuts. Nothing touches the share. Renamed off the old "Newerforma" name.

      1. Publish Release, self-contained, win-x64 -> a temp staging folder.
      2. Cull .playwright (the WPF app never drives a browser at runtime; ~445 MB of foreign-OS binaries).
      3. Stop any instance running FROM the target (ours only), copy the staging folder into C:\KOR-Operations (kor
         app-install: it deletes only files an earlier release installed and this one no longer has).
      4. Create "KOR Operations" shortcuts in the Start Menu and on the Desktop.

    The Outlook add-in (EmailFilerv2) is a separate product installed into Outlook, not part of this WPF app,
    so it is not grafted here.

.PARAMETER Target
    Where the app installs. Default C:\KOR-Operations.

.PARAMETER SkipPublish
    Reuse the existing staging publish instead of re-publishing. Refused when it, or its record, is not there.

.PARAMETER NoShortcuts
    Leave the Start Menu and Desktop shortcuts alone, for a run against a scratch -Target.
#>
param(
    [string]$Target = 'C:\KOR-Operations',
    [switch]$SkipPublish,
    [switch]$NoShortcuts
)
$ErrorActionPreference = 'Stop'
$repo   = Split-Path $PSScriptRoot -Parent
$csproj = Join-Path $repo 'Kor.Operations.App\Kor.Operations.App.csproj'
$stage  = Join-Path $env:TEMP 'kor-ops-app-publish'
$exe    = 'Kor.Operations.App.exe'

# --- The release gate, before anything is written (row 10473; Ian, 21 Dec: "unimpeachable data") ---
# kor release-gate, run from THIS worktree's source (never the installed kor.exe), runs the app's tests, the live Deltek proof and Codex
# for this commit and decides. This script holds no rule: it calls the verb and stops on any exit code but 0. There is no switch to skip it.
# With -SkipPublish the staged publish is held to its record. A pass stands 24 hours: nothing runs twice for one commit.
$korCli   = Join-Path $repo 'Kor.Operations.Framework.Cli\Kor.Operations.Framework.Cli.csproj'
$gateArgs = @('release-gate', '--app', 'operations-app', '--repo', $repo, '--package', $stage)
if ($SkipPublish) { $gateArgs += '--skip-publish' }
& dotnet run --project $korCli -c Release -- @gateArgs
if ($LASTEXITCODE -ne 0) { throw "kor release-gate refused (exit $LASTEXITCODE). Nothing was published or installed." }

if (-not $SkipPublish) {
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
    Write-Host "Publishing Release self-contained win-x64 -> $stage" -ForegroundColor Cyan
    & dotnet publish $csproj -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=false -p:PublishReadyToRun=false -p:PublishTrimmed=false `
        -o $stage --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)." }
    $pw = Join-Path $stage '.playwright'
    if (Test-Path $pw) { Remove-Item $pw -Recurse -Force; Write-Host "Culled .playwright." -ForegroundColor Green }
    # The package's record of the commit the gate proved, written by the verb beside the staging folder; -SkipPublish is checked against it.
    & dotnet run --project $korCli -c Release -- release-gate stamp --app operations-app --repo $repo --package $stage
    if ($LASTEXITCODE -ne 0) { throw "kor release-gate stamp refused (exit $LASTEXITCODE). The staged publish has no record and may not be installed." }
}
if (-not (Test-Path (Join-Path $stage $exe))) { throw "No $exe in $stage -- publish did not produce the app." }

& dotnet run --project $korCli -c Release -- release-gate check --app operations-app --package $stage
if ($LASTEXITCODE -ne 0) { throw "kor release-gate check refused (exit $LASTEXITCODE). Nothing was installed." }

# Stop only an instance running FROM the target, by its id (never by name: check #7400), then install the staged publish.
Get-CimInstance Win32_Process -Filter "Name='$exe'" |
    Where-Object { $_.ExecutablePath -and $_.ExecutablePath -like "$Target\*" } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Start-Sleep -Seconds 1
Write-Host "Installing into $Target ..." -ForegroundColor Cyan
# The target holds more than the app (kor\ with every hook, cli\, files placed by hand). A mirror deleted all of it that the publish
# did not hold. kor app-install deletes only what an earlier release installed, from the list it keeps in the target.
& dotnet run --project $korCli -c Release -- app-install --stage $stage --target $Target
if ($LASTEXITCODE -ne 0) { throw "kor app-install failed (exit $LASTEXITCODE); its reason is above." }
$exePath = Join-Path $Target $exe
if (-not (Test-Path $exePath)) { throw "Install failed: no $exePath." }

if ($NoShortcuts) {
    $shortcuts = 'Shortcuts left alone (-NoShortcuts).'
} else {
    # Shortcuts: Start Menu + Desktop.
    $ws = New-Object -ComObject WScript.Shell
    foreach ($dir in @([Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop'))) {
        $lnk = $ws.CreateShortcut((Join-Path $dir 'KOR Operations.lnk'))
        $lnk.TargetPath       = $exePath
        $lnk.WorkingDirectory = $Target
        $lnk.IconLocation     = $exePath
        $lnk.Description       = 'KOR Operations'
        $lnk.Save()
    }
    $shortcuts = "Shortcuts: Start Menu + Desktop ('KOR Operations')."
}
Write-Host "RELEASED KOR Operations to $Target. $shortcuts" -ForegroundColor Green
exit 0
