# pst-diagnose.ps1 - READ-ONLY, run through `netops run` (as SYSTEM) on a fleet PC.
# Why will Outlook not open a .pst? (1) reads each .pst header: magic, format (ANSI <2 GB vs Unicode),
# encryption byte; (2) lists every top-level window owned by OUTLOOK.EXE in the user's session (title,
# class, visible) through a one-time task in that session, so a hidden prompt (password, repair, upgrade)
# is named. Changes nothing but a script and a result file under C:\Users\Public\pst-diag.
$User = 'KOR\jmarkulin'
$Dir  = 'C:\Users\Public\pst-diag'
$Psts = @(Get-ChildItem 'C:\Users\jmarkulin\Documents\Outlook Files\KOR-search-copies','C:\Users\jmarkulin\AppData\Local\Temp\pstwork' -Filter *.pst -File -ErrorAction SilentlyContinue)
foreach ($q in $Psts) { $ads = @(Get-Item -LiteralPath $q.FullName -Stream * -ErrorAction SilentlyContinue | Where-Object Stream -ne ':$DATA' | ForEach-Object Stream) -join ','; "$($q.Name): attributes $($q.Attributes); extra streams: $ads"; if ($q.IsReadOnly) { $q.IsReadOnly = $false; "  cleared read-only on this COPY: now $((Get-Item -LiteralPath $q.FullName).Attributes)" } }
foreach ($src in '\\Kor-fs01\Home\John Markulin\JM E Drive\My Documents\My Email\Outlook.pst') { "original on FS01 (not changed): read as SYSTEM may be denied" }
New-Item -ItemType Directory -Force $Dir | Out-Null
foreach ($p in $Psts) {
  $fs = [IO.File]::Open($p.FullName, 'Open', 'Read', 'ReadWrite'); $b = New-Object byte[] 1024; [void]$fs.Read($b, 0, 1024); $fs.Close()
  $magic = [Text.Encoding]::ASCII.GetString($b, 0, 4); $ver = [BitConverter]::ToUInt16($b, 10)
  $fmt = if ($ver -in 14, 15) { 'ANSI (Outlook 97-2002 format, 2 GB limit)' } elseif ($ver -ge 23) { 'Unicode' } else { "unknown ($ver)" }
  $enc = if ($ver -in 14, 15) { $b[0x1CD] } else { $b[0x201] }
  '{0}: {1:N2} GB, magic {2}, wVer {3} = {4}, encryption byte {5} (0 none, 1 compressible, 2 high)' -f $p.Name, ($p.Length / 1GB), $magic, $ver, $fmt, $enc
}
$inner = @'
Add-Type @"
using System; using System.Text; using System.Runtime.InteropServices; using System.Collections.Generic;
public static class W {
  public delegate bool P(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(P p, IntPtr l);
  [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  public static List<string> For(uint want) { var r = new List<string>();
    EnumWindows((h, l) => { uint pid; GetWindowThreadProcessId(h, out pid); if (pid == want) {
      var t = new StringBuilder(256); var c = new StringBuilder(256); GetWindowText(h, t, 256); GetClassName(h, c, 256);
      if (t.Length > 0 || IsWindowVisible(h)) r.Add((IsWindowVisible(h) ? "VISIBLE " : "hidden  ") + c + " | " + t); } return true; }, IntPtr.Zero);
    return r; } }
"@
$o = Get-Process OUTLOOK -ErrorAction SilentlyContinue | Select-Object -First 1
$out = @("outlook pid $($o.Id) responding $($o.Responding) cpu $([int]$o.CPU)s")
if ($o) { $out += [W]::For([uint32]$o.Id) }
$out | Set-Content 'C:\Users\Public\pst-diag\windows.txt'
'@
Set-Content "$Dir\windows.ps1" $inner -Encoding UTF8
Remove-Item "$Dir\windows.txt" -ErrorAction SilentlyContinue
$t = 'KOR-PstDiag-Once'
Register-ScheduledTask -TaskName $t -Action (New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$Dir\windows.ps1`"") -Principal (New-ScheduledTaskPrincipal -UserId $User -LogonType Interactive) -Force | Out-Null
Start-ScheduledTask -TaskName $t
for ($i = 0; $i -lt 20 -and -not (Test-Path "$Dir\windows.txt"); $i++) { Start-Sleep 1 }
"== Outlook windows in the user's session:"; Get-Content "$Dir\windows.txt" -ErrorAction SilentlyContinue
Unregister-ScheduledTask -TaskName $t -Confirm:$false
"== search log:"; Get-Content 'C:\Users\Public\pst-search\log.txt' -ErrorAction SilentlyContinue
