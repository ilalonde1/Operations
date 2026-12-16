# outlook-com-health.ps1 - run through `netops run` (as SYSTEM) on a fleet PC.
# Ends the pst-search task (its own script only), then asks the signed-in user's Outlook three trivial
# questions through COM from a one-time task in their session, each step timed, and lists its stores.
# Answers whether Outlook accepts automation calls at all. It attaches and detaches an empty test .pst (the file empty-test.pst stays; it can stay listed if a call hangs), and
# it starts Outlook when it is not running.
$User = 'KOR\jmarkulin'; $Dir = 'C:\Users\Public\pst-diag'
Stop-ScheduledTask -TaskName 'KOR-PstSearch-Once' -ErrorAction SilentlyContinue
Start-Sleep 2
"search.ps1 processes left: $(@(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.CommandLine -like '*pst-search*search.ps1*' }).Count)"
New-Item -ItemType Directory -Force $Dir | Out-Null
$inner = @'
$log = 'C:\Users\Public\pst-diag\com.txt'
function L($m) { Add-Content $log ("{0:HH:mm:ss.fff} {1}" -f (Get-Date), $m) }
L "start"
try { $o = [Runtime.InteropServices.Marshal]::GetActiveObject('Outlook.Application'); L "GetActiveObject ok: $($o.Version)" } catch { L "GetActiveObject failed: $($_.Exception.Message)"; try { $o = New-Object -ComObject Outlook.Application; L "New-Object ok" } catch { L "New-Object failed: $($_.Exception.Message)" } }
try { $ns = $o.Session; L "Session ok: $($ns.CurrentUser.Name)" } catch { L "Session failed: $($_.Exception.Message)" }
try { L "Stores: $($ns.Stores.Count)"; for ($i = 1; $i -le $ns.Stores.Count; $i++) { $s = $ns.Stores.Item($i); L ("  store {0} | type {1} | {2}" -f $s.DisplayName, $s.ExchangeStoreType, $s.FilePath) } } catch { L "Stores failed: $($_.Exception.Message)" }
try { $tp = "C:\Users\jmarkulin\Documents\Outlook Files\KOR-search-copies\empty-test.pst"; L "AddStoreEx new empty pst..."; $ns.AddStoreEx($tp, 1); L "AddStoreEx returned"; for ($i = 1; $i -le $ns.Stores.Count; $i++) { $s = $ns.Stores.Item($i); if ($s.FilePath -eq $tp) { $ns.RemoveStore($s.GetRootFolder()); L "empty test store attached and removed" } } } catch { L "empty test failed: $($_.Exception.Message)" }
L "DONE"
'@
Set-Content "$Dir\com.ps1" $inner -Encoding UTF8; Remove-Item "$Dir\com.txt" -ErrorAction SilentlyContinue
$t = 'KOR-PstDiag-Once'
Register-ScheduledTask -TaskName $t -Action (New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$Dir\com.ps1`"") -Principal (New-ScheduledTaskPrincipal -UserId $User -LogonType Interactive) -Force | Out-Null
Start-ScheduledTask -TaskName $t
for ($i = 0; $i -lt 45 -and -not ((Get-Content "$Dir\com.txt" -Tail 1 -ErrorAction SilentlyContinue) -match 'DONE'); $i++) { Start-Sleep 1 }
"== COM log:"; Get-Content "$Dir\com.txt" -ErrorAction SilentlyContinue
"task state: $((Get-ScheduledTask -TaskName $t).State)"
Stop-ScheduledTask -TaskName $t -ErrorAction SilentlyContinue; Unregister-ScheduledTask -TaskName $t -Confirm:$false
