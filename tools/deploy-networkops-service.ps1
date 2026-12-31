# Deploys Kor.Operations.NetworkOps.Service to KOR-APP01, run FROM KOR-1001 -- the service runbook, as code:
# publish -> stop (wait for the process too) -> robocopy /MIR -> verify every file by SHA-256 -> delayed-auto start ->
# start -> PROVE it: /api/ping must answer with the version just built (csproj <Version>), or the deploy failed.
#
# Lived in a session scratchpad until 2026-10-02 and deployed 0.2.0 .. 0.15.1 from there; versioned here beside
# deploy-newerforma-app.ps1 (Ian: "ALL THIS MUST BE CODE AND DB BASED"). The target folder holds only the publish output:
# keys, logs and settings that are not in the build live elsewhere (C:\ProgramData\KorOperations\NetworkOps), so /MIR
# deletes nothing that matters. A restart during a running fix is handled, not silent: on start the service runs
# AbandonRunningActionsAsync -- any action left 'Running' is marked Failed/"outcome unknown" (the work on the PC carries on,
# its result is lost; the health sweep re-detects the finding if it's still open), and 'Requested' (queued, not yet picked
# up) actions survive and run after. To avoid that at all, this script REFUSES to restart while a fix is in flight: GET
# /api/ping reports an in-flight count (anonymous, best-effort), and the deploy stops only when it is 0 -- or -Force is
# given. -1 means unknown (an older build without the field, or the DB unreachable): it warns and proceeds. This gate
# exists because the count was twice ASSERTED ("0 in-flight", "nothing at this hour") instead of checked, before a restart.
param([switch]$Force)   # restart even if a fix is in flight (its result is lost)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo 'Kor.Operations.NetworkOps.Service'
$stage = Join-Path $env:TEMP 'networkops-service-publish'
$target = '\\KOR-APP01\C$\Program Files\KorOperations\NetworkOps'
$svc = 'Kor.Operations.NetworkOps'
$ping = 'https://KOR-APP01.int.korstructural.com:8445/api/ping'

$version = ([xml](Get-Content (Join-Path $project 'Kor.Operations.NetworkOps.Service.csproj'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw 'no <Version> in the service csproj' }

# --- The release gate, before anything is built or copied (Ian, 31 Dec 2026). It decides; this script holds no rule. There is no switch to skip it.
$kor = Join-Path $repo 'Kor.Operations.Framework.Cli\Kor.Operations.Framework.Cli.csproj'
& dotnet run --project $kor -c Release -- release-gate --app networkops --repo $repo
if ($LASTEXITCODE -ne 0) { throw "kor release-gate refused (exit $LASTEXITCODE). Nothing was published, stopped or copied." }

# Gate: never restart mid-fix on a hand-wave. A running fix is marked failed by the restart, and business hours make that
# real. Asked after the release gate, which can take half an hour: the answer has to hold when the service stops.
if (-not $Force) {
    try { $pre = (curl.exe -sk --max-time 5 $ping | ConvertFrom-Json) } catch { $pre = $null }
    $inFlight = if ($pre -and ($pre.PSObject.Properties.Name -contains 'inFlight')) { [int]$pre.inFlight } else { -1 }
    if ($inFlight -gt 0) { throw "$inFlight fix(es) in flight right now -- a restart marks them failed. Wait, or re-run with -Force." }
    if ($inFlight -lt 0) { "in-flight: unknown (older build or DB unreachable) -- proceeding without the check" }
    else { "in-flight: 0 -- safe to restart" }
}
"--- publish $version"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force -Confirm:$false }
dotnet publish $project -c Release -o $stage -v q 2>&1 | Select-String ' error |Error\(s\)'
if (-not (Test-Path "$stage\Kor.Operations.NetworkOps.Service.dll")) { throw 'publish produced no service dll' }
# The package's record of the commit the gate passed, and the files about to be copied held to it.
& dotnet run --project $kor -c Release -- release-gate stamp --app networkops --repo $repo --package $stage
if ($LASTEXITCODE -ne 0) { throw "kor release-gate stamp refused (exit $LASTEXITCODE). Nothing was stopped or copied." }
& dotnet run --project $kor -c Release -- release-gate check --app networkops --package $stage
if ($LASTEXITCODE -ne 0) { throw "kor release-gate check refused (exit $LASTEXITCODE). Nothing was stopped or copied." }

"--- stop"
sc.exe \\KOR-APP01 stop $svc | Out-Null
$sw = [Diagnostics.Stopwatch]::StartNew()
do { Start-Sleep -Seconds 2; $state = (sc.exe \\KOR-APP01 query $svc | Select-String 'STATE').ToString() } while ($state -notmatch 'STOPPED' -and $sw.Elapsed.TotalSeconds -lt 90)
if ($state -notmatch 'STOPPED') { throw "service did not stop in 90 s: $state" }
"stopped after $([int]$sw.Elapsed.TotalSeconds) s"
# The process can outlive STOPPED by a moment and hold the dlls.
$sw.Restart()
while ((Get-CimInstance Win32_Process -ComputerName KOR-APP01 -Filter "Name='Kor.Operations.NetworkOps.Service.exe'" -ErrorAction SilentlyContinue) -and $sw.Elapsed.TotalSeconds -lt 30) { Start-Sleep -Seconds 1 }

"--- copy"
robocopy $stage $target /MIR /R:3 /W:2 /NP /NFL /NDL /NJH | Select-String 'Files :|Dirs :'
if ($LASTEXITCODE -ge 8) { throw "robocopy failed ($LASTEXITCODE)" }

"--- verify every file by hash"
$bad = @(Get-ChildItem $stage -File -Recurse | Where-Object {
    $rel = $_.FullName.Substring($stage.Length)
    (Get-FileHash $_.FullName).Hash -ne (Get-FileHash (Join-Path $target $rel) -ErrorAction SilentlyContinue).Hash
})
"files staged $((Get-ChildItem $stage -File -Recurse).Count), mismatched $($bad.Count)"
if ($bad.Count) { $bad | Select-Object -First 5 FullName; throw 'hash mismatch: deploy NOT verified' }

"--- start type + start"
sc.exe \\KOR-APP01 config $svc start= delayed-auto | Out-Null
sc.exe \\KOR-APP01 start $svc | Out-Null

"--- prove it is the new build"
$sw.Restart(); $answer = $null
while ($sw.Elapsed.TotalSeconds -lt 90) {
    try { $answer = (curl.exe -sk --max-time 5 $ping | ConvertFrom-Json) } catch { $answer = $null }
    if ($answer.version -eq $version) { break }
    Start-Sleep -Seconds 3
}
if ($answer.version -ne $version) { throw "the service answers $($answer.version), not ${version}: deploy NOT proven" }
"DEPLOYED ${version}: running, $((Get-ChildItem $stage -File -Recurse).Count) files hash-verified, /api/ping answers $($answer.version) after $([int]$sw.Elapsed.TotalSeconds) s"
