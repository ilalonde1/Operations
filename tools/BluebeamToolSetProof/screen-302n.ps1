# screen-302n.ps1 - runs ON KOR-302N through NetworkOps (netops run --direct). Bluebeam tool sets proof, row 9677, 16 Dec 2026.
# Copied from KOR.Drafter tools/bluebeam_screen_302n.ps1 (the Tool Chest trial), folder and task name changed.
# SYSTEM cannot reach the user's desktop, so a one-off Interactive scheduled task runs inner.ps1 (a copy of
# bluebeam_screen_inner_302n.ps1) as KOR\Administrator, waits for done.txt, removes the task and prints the log.
$dir = 'C:\KOR.Drafter\tasks\sd-bluebeam-16dec'
$inner = Join-Path $dir 'inner.ps1'
if (-not (Test-Path -LiteralPath $inner)) { "REFUSED: $inner is missing"; exit 1 }
$console = (Get-CimInstance Win32_ComputerSystem).UserName
if ($console -ne 'KOR\Administrator') { "REFUSED: the console user is '$console', not KOR\Administrator"; exit 1 }
Remove-Item -LiteralPath (Join-Path $dir 'done.txt'), (Join-Path $dir 'screen.log') -ErrorAction SilentlyContinue
$name = 'KOR-Bluebeam-ToolSets-Proof'
$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$inner`""
Register-ScheduledTask -TaskName $name -Action $action -Principal (New-ScheduledTaskPrincipal -UserId 'KOR\Administrator' -LogonType Interactive) -Force | Out-Null
Start-ScheduledTask -TaskName $name
foreach ($i in 1..560) { Start-Sleep -Milliseconds 500; if (Test-Path -LiteralPath (Join-Path $dir 'done.txt')) { break } }
Stop-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue
Unregister-ScheduledTask -TaskName $name -Confirm:$false -ErrorAction SilentlyContinue
"done: $(Get-Content -LiteralPath (Join-Path $dir 'done.txt') -ErrorAction SilentlyContinue); task removed: $(-not (Get-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue))"
Get-Content -LiteralPath (Join-Path $dir 'screen.log') -ErrorAction SilentlyContinue
