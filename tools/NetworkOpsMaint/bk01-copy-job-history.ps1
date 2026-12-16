# ON KOR-BK01, READ-ONLY: the two off-site copy jobs' runs since $since - result of each, and what the failed ones said.
# Veeam's REST API does not show Backup Copy jobs, so this asks its PowerShell module. Starts, stops and changes nothing.
# DOES NOT COVER: whether a copy that says Success can be restored; the provider's side of Cloud Connect.
$since = [datetime]'2026-12-06'
Import-Module Veeam.Backup.PowerShell -DisableNameChecking -WarningAction SilentlyContinue
$sessions = @(Get-VBRBackupSession | Where-Object { $_.CreationTime -ge $since -and $_.JobName -match 'Offsite|Kor-Replication' } | Sort-Object CreationTime)
$runs = foreach ($g in $sessions | Group-Object JobName) {
    $ok = @($g.Group | Where-Object { "$($_.Result)" -in 'Success', 'Warning' }) | Select-Object -Last 1
    "$($g.Name): $($g.Count) runs; $(($g.Group | Group-Object { "$($_.Result)" } | ForEach-Object { "$($_.Name)=$($_.Count)" }) -join ', '); last good $(if ($ok) { $ok.EndTime.ToString('MM-dd HH:mm') } else { 'NONE since ' + $since.ToString('MM-dd') })"
}
$last = foreach ($g in $sessions | Group-Object JobName) {
    foreach ($s in $g.Group | Select-Object -Last 6) {
        $bad = @($s.Logger.GetLog().UpdatedRecords | Where-Object { "$($_.Status)" -in 'EFailed', 'EWarning' } | Select-Object -First 4 | ForEach-Object { "$($_.Title) $($_.Description)" -replace '\s+', ' ' })
        $tasks = @(Get-VBRTaskSession -Session $s -ErrorAction SilentlyContinue | Where-Object { "$($_.Status)" -notin 'Success' } | Select-Object -First 4 | ForEach-Object { "$($_.Name)=$($_.Status) $($_.Info.Reason)" -replace '\s+', ' ' })
        "$($s.JobName) | $($s.CreationTime.ToString('MM-dd HH:mm'))-$($s.EndTime.ToString('MM-dd HH:mm')) | $($s.Result) $($s.State) | $((@($bad) + @($tasks)) -join ' || ')".Substring(0, [Math]::Min(700, "$($s.JobName) | $($s.CreationTime.ToString('MM-dd HH:mm'))-$($s.EndTime.ToString('MM-dd HH:mm')) | $($s.Result) $($s.State) | $((@($bad) + @($tasks)) -join ' || ')".Length))
    }
}
$cloud = @(Get-VBRCloudProvider -ErrorAction SilentlyContinue | ForEach-Object { $p = $_; "$($p.DNSName)"; $p.Resources | ForEach-Object { "  $($_.RepositoryName): $($_.RepositoryFreeSpace) free of $($_.RepositoryAllocatedSpace) MB; lease to $($_.LeaseExpirationDate)" } })
# Can THIS server reach the provider, and what does Veeam's own log say underneath "Failed to establish a connection"?
$name = @(Get-VBRCloudProvider)[0].DNSName
$reach = foreach ($port in 6180) {
    $c = [Net.Sockets.TcpClient]::new(); $ok = $false
    try { $ok = $c.ConnectAsync($name, $port).Wait(8000) -and $c.Connected } catch { } finally { $c.Dispose() }
    "${name}:$port from $env:COMPUTERNAME $(if ($ok) { 'answers' } else { 'does NOT answer' }); resolves to $(([Net.Dns]::GetHostAddresses($name) | ForEach-Object { "$_" }) -join ', ')"
}
# The 12 lines before and 8 after the LAST such error, in the two newest logs that hold it; passwords are never in these lines.
$why = @(Get-ChildItem 'C:\ProgramData\Veeam\Backup' -Recurse -File -Filter '*.log' -ErrorAction SilentlyContinue |
    Where-Object { $_.LastWriteTime -gt (Get-Date).AddHours(-30) -and $_.Length -lt 200MB } | Sort-Object LastWriteTime -Descending |
    Where-Object { Select-String -LiteralPath $_.FullName -Pattern 'Failed to establish a connection to the Cloud Provider' -SimpleMatch -Quiet } | Select-Object -First 2 |
    ForEach-Object { $f = $_.Name; $h = Select-String -LiteralPath $_.FullName -Pattern 'Failed to establish a connection to the Cloud Provider' -SimpleMatch -Context 12, 8 | Select-Object -Last 1
        @($h.Context.PreContext) + $h.Line + @($h.Context.PostContext) | ForEach-Object { $t = "$f | $($_.Trim() -replace '\s+', ' ')"; $t.Substring(0, [Math]::Min(330, $t.Length)) } })
[pscustomobject]@{ Runs = @($runs); Last = @($last); Provider = @($cloud); Reach = @($reach); Underneath = @($why) }
