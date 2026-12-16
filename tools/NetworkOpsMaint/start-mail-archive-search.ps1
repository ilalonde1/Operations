# start-mail-archive-search.ps1 - READ-ONLY, run on a machine through `netops run`.
# For a server whose disks are too large for one netops run (about 285 s cap): starts a DETACHED
# cmd that lists every *.pst / *.olm on every fixed disk into C:\Windows\Temp\pst-find.txt and
# writes a DONE line at the end, then returns at once. Read the file afterwards (a second netops run,
# or \\<host>\C$\Windows\Temp\pst-find.txt). Changes nothing but that one text file.
$out = 'C:\Windows\Temp\pst-find.txt'
$drives = (Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' | ForEach-Object { $_.DeviceID }) -join ' '
$list = ($drives -split ' ' | ForEach-Object { "dir $_\*.pst $_\*.olm /s /b /a-d" }) -join ' & '
$cmd = "/c ($list) > `"$out`" 2>nul & echo DONE %date% %time%>> `"$out`""
$p = Start-Process cmd.exe -ArgumentList $cmd -WindowStyle Hidden -PassThru
"started pid $($p.Id) on $env:COMPUTERNAME at $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss'); disks: $drives; output: $out"
