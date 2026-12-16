# open-pst-in-user-session.ps1 - run through `netops run` (as SYSTEM) on a fleet PC.
# Opens one .pst in the signed-in user's Outlook the way a double-click does (OUTLOOK.EXE /pst "file"),
# from a one-time task in their session. For old files on which the COM AddStore call never returns.
# CAUTION: a reply being typed in the reading pane is NOT counted as an open window; ask the user first.
# $Restart: first closes Outlook NORMALLY (Application.Quit) - only when it has no open message or
# appointment window (so nothing unsaved is at risk) - and waits for it to exit; it is never killed.
# If it does not exit in 90 s nothing more is done and that is reported.
# Reports the real signs of progress: is the file held open, its last write time (not Outlook's CPU).
$User    = 'KOR\jmarkulin'
$Dir     = 'C:\Users\Public\pst-search'
$File    = 'C:\Users\jmarkulin\Documents\Outlook Files\KOR-search-copies\My_Email_Outlook.pst'
$Restart = $true
$Task    = 'KOR-PstOpen-Once'

New-Item -ItemType Directory -Force $Dir | Out-Null
$inner = @"
`$log = '$Dir\open.txt'; function L(`$m) { Add-Content `$log ("{0:HH:mm:ss} {1}" -f (Get-Date), `$m) }
try {
  `$p = Get-Process OUTLOOK -ErrorAction SilentlyContinue | Select-Object -First 1
  if ($([int]$Restart) -and `$p) {
    `$o = [Runtime.InteropServices.Marshal]::GetActiveObject('Outlook.Application')
    `$n = `$o.Inspectors.Count; L "open message windows: `$n"
    if (`$n -gt 0) { L 'NOT restarted: a message window is open'; L 'DONE'; return }
    `$o.Quit(); [void][Runtime.InteropServices.Marshal]::ReleaseComObject(`$o); `$o = `$null; [GC]::Collect(); [GC]::WaitForPendingFinalizers()
    if (-not `$p.WaitForExit(90000)) { L 'Outlook did not exit within 90 s; left running, nothing opened'; L 'DONE'; return }
    L 'Outlook closed normally'; Start-Sleep 5
  }
  Start-Process -FilePath 'C:\Program Files\Microsoft Office\Root\Office16\OUTLOOK.EXE' -ArgumentList '/pst "$File"'
  L 'started OUTLOOK /pst'
} catch { L "ERROR `$(`$_.Exception.Message)" }
L 'DONE'
"@
Set-Content "$Dir\open.ps1" $inner -Encoding UTF8
Remove-Item "$Dir\open.txt" -ErrorAction SilentlyContinue
Register-ScheduledTask -TaskName $Task -Action (New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$Dir\open.ps1`"") -Principal (New-ScheduledTaskPrincipal -UserId $User -LogonType Interactive) -Force | Out-Null
Start-ScheduledTask -TaskName $Task
for ($i = 0; $i -lt 120 -and -not ((Get-Content "$Dir\open.txt" -Tail 1 -ErrorAction SilentlyContinue) -match 'DONE'); $i++) { Start-Sleep 1 }
Get-Content "$Dir\open.txt" -ErrorAction SilentlyContinue
Unregister-ScheduledTask -TaskName $Task -Confirm:$false
$q = Get-Process OUTLOOK -ErrorAction SilentlyContinue | Select-Object -First 1
"outlook now: pid $($q.Id) started $($q.StartTime)"
$held = $false; try { $s = [IO.File]::Open($File, 'Open', 'Read', 'None'); $s.Close() } catch { $held = $true }
$i = Get-Item -LiteralPath $File; '{0}: last written {1:yyyy-MM-dd HH:mm:ss}, held open: {2}' -f $i.Name, $i.LastWriteTime, $held
