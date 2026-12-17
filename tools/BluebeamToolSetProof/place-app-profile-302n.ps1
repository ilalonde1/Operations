# place-app-profile-302n.ps1 - runs ON KOR-302N through NetworkOps (netops run --direct). Bluebeam auto-add proof, row 9677, 17 Dec 2026.
# Puts in place what the app's code (BluebeamProfile.AddMissing) wrote for this profile, run off-site on a copy of it: the Revu.bpx in
# app-output\ and the four set files from sets\. With Bluebeam closed only; Revu.bpx is backed up beside itself first.
$task = 'C:\KOR.Drafter\tasks\sd-bluebeam-16dec'
$p = 'C:\Users\administrator.kor\AppData\Roaming\Bluebeam Software\Revu\21'
if (@(Get-CimInstance Win32_Process -Filter "Name='Revu.exe'").Count -gt 0) { "REFUSED: Bluebeam (Revu.exe) is running"; exit 1 }
if (-not (Test-Path "$task\app-output\Revu.bpx")) { "REFUSED: $task\app-output\Revu.bpx is missing"; exit 1 }
Copy-Item "$p\Revu.bpx" ("$p\Revu.bpx.kor-backup-" + (Get-Date -Format 'yyyyMMdd-HHmmss'))
foreach ($d in 'Concrete', 'Steel', 'General', 'Wood Frame') { Copy-Item -LiteralPath "$task\sets\KOR Standard Details - $d.btx" -Destination $p }
Copy-Item "$task\app-output\Revu.bpx" "$p\Revu.bpx" -Force
"Revu.bpx " + (Get-FileHash "$p\Revu.bpx").Hash + " app " + (Get-FileHash "$task\app-output\Revu.bpx").Hash
([xml](Get-Content -Raw "$p\Revu.bpx")).RevuProfile.Record | ? Key -eq 'ToolSetManager' | % { $_.ToolSet } | % { "set $($_.Index) | $($_.Path) | $($_.Title)" }
Get-ChildItem $p -Filter 'KOR Standard Details*.btx' | % { "btx $($_.Name) $($_.Length)" }
