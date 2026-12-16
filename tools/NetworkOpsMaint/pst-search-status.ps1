# pst-search-status.ps1 - READ-ONLY, run through `netops run`: the state of a pst-search-in-user-session run.
# Task state, the task's powershell and Outlook processes (CPU seconds, start time, responding), the
# work copies with their size/date and whether anything holds them open, and the log.
$Task = 'KOR-PstSearch-Once'; $Work = 'C:\Users\jmarkulin\Documents\Outlook Files\KOR-search-copies'
"task: $((Get-ScheduledTask -TaskName $Task -ErrorAction SilentlyContinue).State); last result: $((Get-ScheduledTaskInfo -TaskName $Task -ErrorAction SilentlyContinue).LastTaskResult)"
Get-CimInstance Win32_Process -Filter "Name='powershell.exe' OR Name='OUTLOOK.EXE'" | ForEach-Object {
  $p = Get-Process -Id $_.ProcessId -ErrorAction SilentlyContinue
  '{0} pid {1} started {2:HH:mm:ss} cpu {3:N0}s threads {4} | {5}' -f $_.Name, $_.ProcessId, $p.StartTime, $p.CPU, $p.Threads.Count, ($_.CommandLine -replace '\s+', ' ').Substring(0, [math]::Min(140, ($_.CommandLine -replace '\s+', ' ').Length))
}
Get-ChildItem -LiteralPath $Work -File -ErrorAction SilentlyContinue | ForEach-Object {
  $locked = $false; try { $s = [IO.File]::Open($_.FullName, 'Open', 'Read', 'None'); $s.Close() } catch { $locked = $true }
  '{0}  {1:N2} GB  written {2:yyyy-MM-dd HH:mm}  held open by another process: {3}' -f $_.Name, ($_.Length / 1GB), $_.LastWriteTime, $locked
}
"== log"; Get-Content 'C:\Users\Public\pst-search\log.txt' -ErrorAction SilentlyContinue

"scanpst: $((Get-ChildItem 'C:\Program Files\Microsoft Office','C:\Program Files (x86)\Microsoft Office' -Recurse -Filter SCANPST.EXE -ErrorAction SilentlyContinue | Select-Object -First 1).FullName)"
