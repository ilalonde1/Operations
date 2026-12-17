# profile-look-302n.ps1 - runs ON KOR-302N through NetworkOps (netops run --direct). Bluebeam auto-add route, row 9677, 17 Dec 2026.
# Reads: Revu processes, the console user's Revu 21 profile folder (.btx files, Revu.bpx time), the ToolSetManager list in Revu.bpx.
# Writes ONE thing: a copy of Revu.bpx into the task folder, named with the time (the backup before any test). Changes nothing else.
$task = 'C:\KOR.Drafter\tasks\sd-bluebeam-16dec'
$p = 'C:\Users\administrator.kor\AppData\Roaming\Bluebeam Software\Revu\21'   # KOR\Administrator's profile on 302N (look-302n.ps1, 16 Dec)
"console: " + (Get-CimInstance Win32_ComputerSystem).UserName
$revu = @(Get-CimInstance Win32_Process -Filter "Name='Revu.exe'")
"Revu processes: $($revu.Count)"; $revu | % { "  $($_.ProcessId) started $($_.CreationDate) $($_.CommandLine)" }
$bpx = Get-Item "$p\Revu.bpx"; "Revu.bpx $($bpx.Length) $($bpx.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))"
$copy = Join-Path $task ("Revu.bpx." + (Get-Date -Format 'yyyyMMdd-HHmmss'))
Copy-Item $bpx.FullName $copy; "copied to $copy"
Get-ChildItem $p -Filter *.btx | Sort-Object LastWriteTime | % { "btx $($_.Name) $($_.Length) $($_.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))" }
([xml](Get-Content -Raw $bpx.FullName)).RevuProfile.Record | ? Key -eq 'ToolSetManager' | % { $_.ToolSet } | % { "set $($_.Index) | $($_.Path) | $($_.Title) | hidden $($_.Hidden)" }
