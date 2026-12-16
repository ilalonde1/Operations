# pst-search-cleanup.ps1 - run through `netops run` after a pst-search-in-user-session job.
# Removes only what that job made: its three one-time tasks, its leftover powershell scripts still
# running, and its own folders (script folders under C:\Users\Public, the .pst COPIES and saved .msg in
# KOR-search-copies, the first attempt's Temp\pstwork). Never touches the user's own .pst files or Outlook.
# Reports every folder that could not be removed and what is left in it.
$u = 'C:\Users\jmarkulin'
foreach ($t in 'KOR-PstSearch-Once', 'KOR-PstDiag-Once', 'KOR-PstOpen-Once') {
  Stop-ScheduledTask -TaskName $t -ErrorAction SilentlyContinue; Unregister-ScheduledTask -TaskName $t -Confirm:$false -ErrorAction SilentlyContinue
  "task ${t}: $(if (Get-ScheduledTask -TaskName $t -ErrorAction SilentlyContinue) { 'STILL THERE' } else { 'gone' })"
}
foreach ($p in @(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.CommandLine -match 'C:\\Users\\Public\\pst-(search|diag)\\\w+\.ps1' })) {
  Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue; "ended leftover script pid $($p.ProcessId)"
}
Start-Sleep 2
foreach ($d in 'C:\Users\Public\pst-search', 'C:\Users\Public\pst-diag', "$u\Documents\Outlook Files\KOR-search-copies", "$u\AppData\Local\Temp\pstwork") {
  if (Test-Path -LiteralPath $d) { Remove-Item -LiteralPath $d -Recurse -Force -ErrorAction SilentlyContinue }
  if (Test-Path -LiteralPath $d) { "${d}: LEFT: $((Get-ChildItem -LiteralPath $d -Recurse -File | ForEach-Object { '{0} ({1:N2} GB)' -f $_.Name, ($_.Length / 1GB) }) -join ', ')" } else { "${d}: removed" }
}
"John's own .pst files, untouched: $(@(Get-ChildItem "$u\Documents\Outlook Files" -Filter *.pst -File).Name -join ', ')"
