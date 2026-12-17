# read only: Bluebeam processes, installs, and the console user's profile tool set list
"console: " + (Get-CimInstance Win32_ComputerSystem).UserName
Get-CimInstance Win32_Process -Filter "Name='Revu.exe'" | % { "Revu running $($_.ProcessId) $($_.ExecutablePath)" }
Get-ChildItem 'C:\Program Files\Bluebeam Software\Bluebeam Revu' -Directory | % { "install $($_.Name): " + (Test-Path (Join-Path $_.FullName 'Revu\Revu.exe')) }
Get-ChildItem 'C:\Users\*\AppData\Roaming\Bluebeam Software\Revu\21\Revu.bpx' | % { "bpx $($_.FullName) $($_.Length) $($_.LastWriteTime)" }
$p = 'C:\Users\administrator.kor\AppData\Roaming\Bluebeam Software\Revu\21'
Copy-Item "$p\Revu.bpx" 'C:\KOR.Drafter\tasks\sd-bluebeam-16dec\before-Revu.bpx' -Force
Copy-Item "$p\UserPreferences.xml" 'C:\KOR.Drafter\tasks\sd-bluebeam-16dec\before-UserPreferences.xml' -Force
Get-ChildItem $p -Filter *.btx | % { "btx $($_.Name) $($_.Length)" }
