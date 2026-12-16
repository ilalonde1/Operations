# pst-search-in-user-session.ps1 - run on a fleet PC through `netops run` (as SYSTEM).
# Reads old Outlook .pst files at office-network / local-disk speed through the signed-in user's own
# Outlook: writes a search script to C:\Users\Public\pst-search, registers a one-time scheduled task in
# the user's interactive session (no password needed while they are signed in) and starts it.
# In the user's session, for each .pst in $Psts: COPY it to $Work, beside the user's own Outlook files (so the
# original, e.g. an archive on FS01, is never opened or changed). The COPY must be opened in Outlook by hand first
# (open-pst-in-user-session.ps1): attaching it from a script never returns on these old files. Then save every message in
# the date range whose sender/subject matches $Match as .msg into $Work\out (private to that
# user), log every hit and an items-by-year count, detach, delete the copy. log.txt ends with DONE.
# Deletes nothing but its own copies; sends nothing. Afterwards: read the log, take the .msg files from
# $Work\out FIRST ($Cleanup deletes that folder), then run again with $Cleanup = $true.
# Ian 14 Dec 2026: "yes stop it and run it in John's session" (Waterfront / McIntosh Lalani 2010 emails).
$User    = 'KOR\jmarkulin'
$Psts    = @(
  '\\Kor-fs01\Home\John Markulin\My Email\Outlook.pst',
  '\\Kor-fs01\Home\John Markulin\My Email\archive2.pst'
)
$From    = '01/01/2007 00:00'
$To      = '01/01/2012 00:00'
$Match   = 'lalani|macintosh|concrete strength|concrete test|2969'
$Cleanup = $false
$CopyOnly = $false    # $true: only copy each .pst beside Outlook Files, then stop (old files open only by hand)
$KillPid = 0         # set to the pid of a stuck earlier search.ps1 powershell to end it first (that process only)
$Task    = 'KOR-PstSearch-Once'
$Dir     = 'C:\Users\Public\pst-search'
$Work    = 'C:\Users\jmarkulin\Documents\Outlook Files\KOR-search-copies'

if ($Cleanup) {
  Unregister-ScheduledTask -TaskName $Task -Confirm:$false -ErrorAction SilentlyContinue
  "task removed: $(-not (Get-ScheduledTask -TaskName $Task -ErrorAction SilentlyContinue))"
  Remove-Item -LiteralPath $Dir -Recurse -Force -ErrorAction SilentlyContinue
  "script folder $Dir removed: $(-not (Test-Path -LiteralPath $Dir))"
  Remove-Item -LiteralPath $Work -Recurse -Force -ErrorAction SilentlyContinue
  "work folder $Work removed: $(-not (Test-Path -LiteralPath $Work))"
  return
}
# move the 20:37 copy out of Temp (same disk, no re-copy) so it is reused
$old = 'C:\Users\jmarkulin\AppData\Local\Temp\pstwork\JM_E_Drive_My_Documents_My_Email_Outlook.pst'
if ((Test-Path -LiteralPath $old) -and -not $Cleanup) { New-Item -ItemType Directory -Force $Work | Out-Null; Move-Item -LiteralPath $old -Destination $Work -Force; "moved earlier copy into $Work" }
if ($KillPid) {
  $k = Get-CimInstance Win32_Process -Filter "ProcessId=$KillPid"
  if ($k -and $k.CommandLine -like '*pst-search\search.ps1*') { Stop-Process -Id $KillPid -Force; "ended stuck search pid $KillPid" } else { "pid $KillPid is not a search.ps1 process; left alone" }
  Stop-ScheduledTask -TaskName $Task -ErrorAction SilentlyContinue
}
Stop-ScheduledTask -TaskName $Task -ErrorAction SilentlyContinue; Start-Sleep 2
New-Item -ItemType Directory -Force $Dir | Out-Null
$free = [math]::Round((Get-PSDrive C).Free / 1GB, 1)
$pstList = ($Psts | ForEach-Object { "'" + ($_ -replace "'", "''") + "'" }) -join ','
$inner = @"
`$log = '$Dir\log.txt'
function L(`$m) { Add-Content -LiteralPath `$log -Value ("{0:HH:mm:ss} {1}" -f (Get-Date), `$m) }
`$work = '$Work'; New-Item -ItemType Directory -Force "`$work\out" | Out-Null
`$o = New-Object -ComObject Outlook.Application; `$ns = `$o.Session
`$filter = "[ReceivedTime] >= '$From' AND [ReceivedTime] < '$To'"
foreach (`$src in @($pstList)) {
  try {
    `$sw = [Diagnostics.Stopwatch]::StartNew()
    if (-not (Test-Path -LiteralPath `$src)) { L "MISSING `$src"; continue }
    `$copy = Join-Path `$work ((`$src -replace '^.*\\Home\\John Markulin\\', '' -replace '[\\ ]', '_'))
    # a copy smaller than its source was cut short: copied again, never searched as if whole
    if (-not (Test-Path -LiteralPath `$copy) -or (Get-Item -LiteralPath `$copy).Length -lt (Get-Item -LiteralPath `$src).Length) {
      Copy-Item -LiteralPath `$src -Destination `$copy -Force -ErrorAction Stop
      if ((Get-Item -LiteralPath `$copy).Length -ne (Get-Item -LiteralPath `$src).Length) { L "COPY NOT WHOLE, skipped: `$copy"; continue }
      L "copied `$src (`$([math]::Round((Get-Item -LiteralPath `$copy).Length/1GB,2)) GB) in `$([int]`$sw.Elapsed.TotalSeconds) s"
    }
    if ($([int]$CopyOnly)) { L "copy ready: `$copy"; continue }
    `$st = `$null
    for (`$i = 1; `$i -le `$ns.Stores.Count; `$i++) { `$x = `$ns.Stores.Item(`$i); if (`$x.FilePath -eq `$copy) { `$st = `$x } }
    if (`$st) { L "already open in Outlook (opened by hand): '`$(`$st.DisplayName)'" } else {
      L "NOT OPEN in Outlook, skipped (open it by hand: the AddStore call never returns on these old files): `$copy"; continue
    }
    L "attached as '`$(`$st.DisplayName)'"
    `$script:rows = 0; `$script:hits = 0; `$script:folders = 0; `$script:years = @{}
    `$tag = [IO.Path]::GetFileNameWithoutExtension(`$src)
    function W(`$f) {
      if (`$f -eq `$null) { return }; `$script:folders++
      `$t = `$null; try { `$t = `$f.GetTable(`$filter, 0); foreach (`$c in 'SenderEmailAddress','SenderName','ReceivedTime') { [void]`$t.Columns.Add(`$c) } } catch { }
      if (`$t) { while (-not `$t.EndOfTable) {
        `$r = `$t.GetNextRow(); `$script:rows++
        `$d = [datetime]`$r.Item('ReceivedTime'); `$script:years[`$d.Year] = 1 + [int]`$script:years[`$d.Year]
        `$h = "`$(`$r.Item('SenderName')) `$(`$r.Item('SenderEmailAddress')) `$(`$r.Item('Subject'))"
        if (`$h -notmatch '$Match') { continue }
        `$script:hits++
        `$s = (`$r.Item('Subject') -replace '[\\/:*?"<>|\r\n\t]', '_'); if (`$s.Length -gt 80) { `$s = `$s.Substring(0, 80) }
        `$p = Join-Path "`$work\out" ("{0:yyyy-MM-dd HHmm} - {1} [{2} {3}].msg" -f `$d, `$s, `$tag, `$script:hits)
        try { `$ns.GetItemFromID(`$r.Item('EntryID'), `$st.StoreID).SaveAs(`$p, 3); L ("saved {0:yyyy-MM-dd} | {1} <{2}> | {3}" -f `$d, `$r.Item('SenderName'), `$r.Item('SenderEmailAddress'), `$r.Item('Subject')) } catch { L "save failed: `$s" }
      } }
      foreach (`$sub in `$f.Folders) { W `$sub }
    }
    W `$st.GetRootFolder()
    L ("`$tag items by year: " + ((`$script:years.Keys | Sort-Object | ForEach-Object { "`$_=`$(`$script:years[`$_])" }) -join ' '))
    L "`$tag folders `$(`$script:folders); items in range `$(`$script:rows); matches `$(`$script:hits); `$([int]`$sw.Elapsed.TotalSeconds) s"
    `$ns.RemoveStore(`$st.GetRootFolder()); Start-Sleep -Seconds 3
    Remove-Item -LiteralPath `$copy -Force; L "detached and deleted copy of `$tag"
  } catch { L "ERROR `$src : `$(`$_.Exception.Message)" }
}
L "DONE"
"@
Set-Content -LiteralPath "$Dir\search.ps1" -Value $inner -Encoding UTF8
Remove-Item -LiteralPath "$Dir\log.txt" -ErrorAction SilentlyContinue
$act  = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$Dir\search.ps1`""
$prin = New-ScheduledTaskPrincipal -UserId $User -LogonType Interactive
Register-ScheduledTask -TaskName $Task -Action $act -Principal $prin -Force | Out-Null
Start-ScheduledTask -TaskName $Task
Start-Sleep -Seconds 5
"C: free $free GB; task $Task state: $((Get-ScheduledTask -TaskName $Task).State); signed-in user: $((Get-CimInstance Win32_ComputerSystem).UserName); outlook running: $([bool](Get-Process OUTLOOK -ErrorAction SilentlyContinue))"
"log so far:"; Get-Content -LiteralPath "$Dir\log.txt" -ErrorAction SilentlyContinue
