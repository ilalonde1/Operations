# find-mail-archives.ps1 - READ-ONLY probe, run on a machine through `netops run`.
# Lists every Outlook data file (*.pst) and old mail export (*.olm, *.mbox) on every fixed disk,
# with size and last write time, so an old mailbox (e.g. pre-2014 jbp.ca mail) can be found.
# The name filter is pushed to the filesystem (cmd dir /s), never a recursive walk filtered after.
# Changes nothing. Bounded: each disk's search stops at $PerDiskSeconds.
$PerDiskSeconds = 240   # ONE disk fits the ~285 s cap of a netops run; two large disks do not: start-mail-archive-search.ps1
$ErrorActionPreference = 'SilentlyContinue'
$drives = Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' | ForEach-Object { $_.DeviceID }
"== $env:COMPUTERNAME fixed disks: $($drives -join ' ')"
$total = 0
foreach ($d in $drives) {
  $sw = [Diagnostics.Stopwatch]::StartNew()
  $out = Join-Path $env:TEMP ("mailarch-" + $d.TrimEnd(':') + ".txt")
  $p = Start-Process cmd.exe -ArgumentList "/c dir `"$d\*.pst`" `"$d\*.olm`" `"$d\*.mbox`" /s /b /a-d > `"$out`" 2>nul" -WindowStyle Hidden -PassThru
  if (-not $p.WaitForExit($PerDiskSeconds * 1000)) { $p.Kill(); "== $d search STOPPED at $PerDiskSeconds s (incomplete)" }
  $files = @(Get-Content $out | Where-Object { $_ })
  "== $d : $($files.Count) file(s) in $([int]$sw.Elapsed.TotalSeconds) s"
  foreach ($f in $files) { $i = Get-Item -LiteralPath $f -Force; '{0:yyyy-MM-dd}  {1,8:N2} GB  {2}' -f $i.LastWriteTime, ($i.Length / 1GB), $f }
  $total += $files.Count
  Remove-Item -LiteralPath $out -Force
}
"== total: $total"
"== end"
