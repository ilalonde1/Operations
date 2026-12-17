# restore-profile-302n.ps1 - runs ON KOR-302N through NetworkOps (netops run --direct). Bluebeam auto-add proof, row 9677, 17 Dec 2026.
# Takes the KOR sets out of the console user's Bluebeam the way the app's undo does (BluebeamProfile.AddMissing): with Bluebeam closed,
# puts back a Revu.bpx that Bluebeam itself wrote (a copy profile-look-302n.ps1 made) and removes the "KOR Standard Details*.btx" files.
# Refuses while any Revu.exe runs. The backup to put back is named in $backup below; edit it before a run.
$backup = 'C:\KOR.Drafter\tasks\sd-bluebeam-16dec\Revu.bpx.20261217-001837'
$p = 'C:\Users\administrator.kor\AppData\Roaming\Bluebeam Software\Revu\21'
if (@(Get-CimInstance Win32_Process -Filter "Name='Revu.exe'").Count -gt 0) { "REFUSED: Bluebeam (Revu.exe) is running"; exit 1 }
if (-not (Test-Path -LiteralPath $backup)) { "REFUSED: $backup is missing"; exit 1 }
Copy-Item -LiteralPath $backup -Destination "$p\Revu.bpx" -Force
Get-ChildItem $p -Filter 'KOR Standard Details*.btx' | % { Remove-Item -LiteralPath $_.FullName; "removed $($_.Name)" }
Get-ChildItem $p -Filter 'Revu.bpx.kor-backup-*' | % { Remove-Item -LiteralPath $_.FullName; "removed $($_.Name)" }
"Revu.bpx " + (Get-FileHash "$p\Revu.bpx").Hash + " backup " + (Get-FileHash $backup).Hash
([xml](Get-Content -Raw "$p\Revu.bpx")).RevuProfile.Record | ? Key -eq 'ToolSetManager' | % { $_.ToolSet } | % { "set $($_.Index) | $($_.Path) | $($_.Title)" }
