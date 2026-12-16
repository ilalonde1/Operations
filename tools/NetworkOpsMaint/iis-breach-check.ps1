# ON an IIS server as SYSTEM, READ-ONLY: signs that an IIS / ASP.NET attack succeeded (CFC notice 15 Dec 2026,
# CVE-2026-145705 / -142748 / -105519). Reads event logs since 1 Dec, live worker processes, services, tasks, admins.
# COVERS: log clears, new services, new accounts and admin-group changes, task files written, worker crashes, ASP.NET
#   errors, processes started by w3wp (only if process auditing is on - it says so), w3wp's live child processes.
# DOES NOT COVER: memory read out through http.sys (leaves nothing in these logs), an attacker who stayed in memory and
#   has gone, events older than each log's oldest record (printed). It would MISS code that ran inside w3wp and started nothing.
$ErrorActionPreference = 'SilentlyContinue'
$since = [datetime]'2026-12-01'
$notRead = [System.Collections.Generic.List[string]]::new()
function Read-Events($filter) {
    # "No events found" is an answer; anything else is a log that was NOT read, and the result says so.
    try { @(Get-WinEvent -FilterHashtable ($filter + @{ StartTime = $since }) -ErrorAction Stop) }
    catch { if ($_.FullyQualifiedErrorId -notmatch 'NoMatchingEventsFound') { $notRead.Add("$($filter.LogName) $($filter.ProviderName) $($filter.Id -join ','): $($_.Exception.Message)") } }
}
function Format-Groups($events, [scriptblock]$key, [int]$max = 15) {
    @($events | Group-Object $key | Sort-Object Count -Descending | Select-Object -First $max | ForEach-Object {
        $g = $_.Group | Sort-Object TimeCreated
        "$($_.Count)x $($_.Name) [$($g[0].TimeCreated.ToString('MM-dd HH:mm'))..$($g[-1].TimeCreated.ToString('MM-dd HH:mm'))]" })
}
$oldest = foreach ($l in 'Security', 'System', 'Application') { $e = Get-WinEvent -LogName $l -Oldest -MaxEvents 1; "$l from $($e.TimeCreated.ToString('MM-dd HH:mm'))" }
$audit = (auditpol /get /subcategory:"Process Creation" | Select-String 'Process Creation' | Out-String).Trim() -replace '\s+', ' '

$cleared = @(Read-Events @{ LogName = 'Security'; Id = 1102 }) + @(Read-Events @{ LogName = 'System'; Id = 104 })
$services = Read-Events @{ LogName = 'System'; Id = 7045 }
$accounts = Read-Events @{ LogName = 'Security'; Id = 4720, 4722, 4724, 4728, 4732, 4756 }
$crash = @(Read-Events @{ LogName = 'Application'; ProviderName = 'Application Error' } | Where-Object { $_.Message -match 'w3wp' })
$was = Read-Events @{ LogName = 'System'; ProviderName = 'Microsoft-Windows-WAS' }
$asp = @('ASP.NET 4.0.30319.0', 'ASP.NET 2.0.50727.0' | ForEach-Object { Read-Events @{ LogName = 'Application'; ProviderName = $_ } })
# Only when auditing is on: reading every 4688 off a busy gateway's Security log ran past 285 s on KOR-RDS01, 15 Dec.
$byW3wp = @(if ($audit -notmatch 'No Auditing') { Read-Events @{ LogName = 'Security'; Id = 4688 } | Where-Object { "$($_.Properties[13].Value)" -match 'w3wp\.exe$' } })

$procs = Get-CimInstance Win32_Process
$workers = @($procs | Where-Object Name -eq 'w3wp.exe')
$children = @($procs | Where-Object { $_.ParentProcessId -in $workers.ProcessId -and $_.ProcessId -notin $workers.ProcessId })
$tasks = @(Get-ChildItem "$env:windir\System32\Tasks" -Recurse -File -Force | Where-Object { $_.CreationTime -ge $since -or $_.LastWriteTime -ge $since })

[pscustomobject]@{
    Read = (Get-Date).ToString('yyyy-MM-dd HH:mm'); Oldest = $oldest -join '; '; ProcessAuditing = $audit
    NotRead = @($notRead)
    LogCleared = @($cleared | ForEach-Object { "$($_.TimeCreated) $($_.LogName)" })
    NewServices = Format-Groups $services { "$($_.Properties[0].Value) | $($_.Properties[1].Value)" -replace '[0-9a-f]{8}', '#' }
    # A group change (4728/4732/4756) carries its values in other places than an account change (4720/4722/4724).
    AccountChanges = Format-Groups $accounts {
        $p = $_.Properties
        if ($_.Id -in 4728, 4732, 4756) { "$($_.Id) member=$($p[0].Value) $($p[1].Value) group=$($p[2].Value) by=$($p[6].Value)" }
        else { "$($_.Id) target=$($p[0].Value) by=$($p[4].Value)" } }
    W3wpCrashes = Format-Groups $crash { "$($_.Properties[0].Value) in $($_.Properties[3].Value) code $($_.Properties[6].Value)" }
    WasEvents = Format-Groups $was { "$($_.Id) $(("$($_.Message)" -split "`n")[0] -replace "'\d+'", '#')" }
    AspNetEvents = Format-Groups $asp { $_.Id }
    # 1309 = an unhandled ASP.NET error: exception, its message, the address asked for and who asked
    AspNetErrors = @($asp | Sort-Object TimeCreated | ForEach-Object {
        # The message text does not render on these servers, so the raw values are read: 17 type, 18 message, 19 URL, 21 caller.
        $p = @($_.Properties | ForEach-Object { "$($_.Value)" -replace '\s+', ' ' })
        $cut = { param($s, $n) "$s".Substring(0, [Math]::Min($n, "$s".Length)) }
        "$($_.TimeCreated.ToString('MM-dd HH:mm:ss')) $($p[17]) | $(& $cut $p[18] 260) | $($p[21]) | $(& $cut $p[19] 160)" })
    StartedByW3wp = Format-Groups $byW3wp { "$($_.Properties[5].Value)" }
    Workers = @($workers | ForEach-Object { "$($_.ProcessId) $((($_.CommandLine -split '-ap ')[1] -split '"')[1])" })
    WorkerChildrenNow = @($children | ForEach-Object { "$($_.Name) pid $($_.ProcessId) started $($_.CreationDate) | $($_.ExecutablePath)" })
    # Windows rewrites its own task files in normal running, so what a changed one RUNS is printed, to be read by eye.
    TaskFilesSince = @($tasks | ForEach-Object {
        $x = Get-Content -LiteralPath $_.FullName -Raw
        $cmds = @([regex]::Matches("$x", '(?s)<Command>(.*?)</Command>(?:\s*<Arguments>(.*?)</Arguments>)?') | ForEach-Object { "$($_.Groups[1].Value) $($_.Groups[2].Value)".Trim() })
        $run = if (-not $x) { 'NOT READ' } elseif ($cmds) { "$($cmds.Count) command(s): $($cmds -join ' && ')" } else { 'no command (a Windows COM task)' }
        "$(if ($_.CreationTime -ge $since) { 'new' } else { 'changed' }) $($_.LastWriteTime.ToString('MM-dd HH:mm')) $($_.FullName -replace '^.*\\Tasks\\', '') -> $($run.Substring(0, [Math]::Min(400, $run.Length)))" })
    LocalAdmins = @(net localgroup Administrators | Select-Object -Skip 6 | Where-Object { $_ -and $_ -notmatch 'command completed' })
}
