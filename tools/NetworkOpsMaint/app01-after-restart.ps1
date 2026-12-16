# ON KOR-APP01 as SYSTEM, after a server restart: put back what a boot leaves down (seen 15 Dec 2026, KB5143580 restart).
# 1. SQL's automatic helper services that are stopped: started, each outcome reported.
# 2. ASP.NET Core sites whose app failed to start while SQL was still coming up (HTTP 500.30): IIS does not retry them.
#    Prints the module's own error for each, then recycles ONLY that app pool. Touches no other pool, file or setting.
$sites = 'JoeBrain', 'IanBrain', 'VentureBrain'
$appcmd = "$env:windir\System32\inetsrv\appcmd.exe"
$boot = (Get-CimInstance Win32_OperatingSystem).LastBootUpTime
$events = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = $boot; Level = 1, 2, 3 } -ErrorAction SilentlyContinue)

$services = foreach ($s in Get-Service | Where-Object { $_.Name -match 'SQLEXPRESS$' -and "$($_.StartType)" -eq 'Automatic' -and "$($_.Status)" -ne 'Running' }) {
    $err = ''
    try { Start-Service -Name $s.Name -ErrorAction Stop } catch { $err = " | $($_.Exception.Message)" }
    "$($s.Name): was $($s.Status), now $((Get-Service -Name $s.Name).Status)$err"
}
$apps = foreach ($a in $sites) {
    $e = $events | Where-Object { $_.ProviderName -match 'AspNetCore|\.NET Runtime' -and $_.Message -match "\\$a\\|/$a|$a\.Web" -and $_.Message -match 'failed to start|failed to load|Unhandled exception|exited' } | Sort-Object TimeCreated
    if (-not $e) { "$a | no failed start since the boot; left alone"; continue }
    $text = "$(($e | Select-Object -First 1).Message)" -replace '\s+', ' '
    $cause = if ($text -match '((?:[A-Za-z.]+Exception)[^:]{0,40}:.{0,260})') { $Matches[1] } else { $text.Substring(0, [Math]::Min(300, $text.Length)) }
    $cause = $cause -replace '(?i)(password|pwd|user id|uid)\s*=\s*[^;]*', '$1=***'
    $out = (& $appcmd recycle apppool "/apppool.name:$a" 2>&1 | Out-String).Trim()
    "$a | first error $(($e | Select-Object -First 1).TimeCreated.ToString('HH:mm:ss')): $cause | $out"
}
[pscustomobject]@{ Boot = $boot.ToString('yyyy-MM-dd HH:mm:ss'); Services = @($services); Apps = @($apps) }
