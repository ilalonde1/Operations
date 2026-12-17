# screen-inner-302n.ps1 - copy of KOR.Drafter tools/bluebeam_screen_inner_302n.ps1 (Tool Chest trial), for the tool sets proof, row 9677.
# Runs IN the signed-in session; plays step.json; clicks only reach Bluebeam with a proof-blank tab in front.
# Plays step.json, a list of actions: windows, shot, start, front, click, drag, type, keys, wait, ui, invoke.
# SAFETY: click, drag, type, keys and invoke stop the list unless the window in front belongs to Bluebeam (Revu), so nothing
# reaches Revit or AutoCAD, and unless the active tab is a trial file, so nothing reaches a file the user has open. It closes no program.
$ErrorActionPreference = 'Continue'
$dir = 'C:\KOR.Drafter\tasks\sd-bluebeam-16dec'
$log = Join-Path $dir 'screen.log'
function Say($m) { Add-Content -LiteralPath $log -Value ("{0:HH:mm:ss} {1}" -f (Get-Date), $m) -Encoding UTF8 }
function Finish($m) { Set-Content (Join-Path $dir 'done.txt') $m; exit 0 }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices; using System.Text;
public static class W {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
  [StructLayout(LayoutKind.Sequential)] public struct LII { public uint size; public uint time; }
  [DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LII l);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr h, int n);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint f);
  [DllImport("user32.dll", SetLastError=true)] public static extern IntPtr OpenInputDesktop(uint f, bool i, uint a);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern bool GetUserObjectInformation(IntPtr h, int i, StringBuilder s, int n, out int need);
  [DllImport("user32.dll")] public static extern bool SystemParametersInfo(uint a, uint b, ref bool v, uint f);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr e);
}
'@
[W]::SetProcessDPIAware() | Out-Null
[W]::SetThreadExecutionState([uint32]2147483651) | Out-Null   # keep the display on while this runs (a sleeping display copies black)
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]; $TC = [System.Windows.Automation.Condition]::TrueCondition
function Windows { $l = New-Object System.Collections.Generic.List[object]
  [W]::EnumWindows({ param($h, $x) $p = 0; [W]::GetWindowThreadProcessId($h, [ref]$p) | Out-Null
    if ([W]::IsWindowVisible($h)) { $sb = New-Object System.Text.StringBuilder 300; [W]::GetWindowText($h, $sb, 300) | Out-Null; if ($sb.Length) { $l.Add([pscustomobject]@{ H = $h; T = $sb.ToString(); P = (Get-Process -Id $p -ErrorAction SilentlyContinue).Name }) } }
    return $true }, [IntPtr]::Zero) | Out-Null; $l }
function FrontName { $p = 0; [W]::GetWindowThreadProcessId([W]::GetForegroundWindow(), [ref]$p) | Out-Null; (Get-Process -Id $p -ErrorAction SilentlyContinue).Name }
function ActiveTab { (Get-Process Revu -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1).Id | ForEach-Object { $id = $_; (Windows | Where-Object { $_.P -eq 'Revu' -and $_.T -like '*Bluebeam Revu x64*' } | Select-Object -First 1).T } }
function Need { $n = FrontName; if ($n -ne 'Revu') { Say "STOP: the window in front belongs to '$n', not Revu"; Finish 'stopped: Bluebeam not in front' }
  $t = ActiveTab; if ($t -notmatch '^\W*(proof-blank) ?\W* - Bluebeam Revu') { Say "STOP: the active tab is '$t', not a trial file"; Finish 'stopped: not a trial tab' } }
function Down([uint32]$f) { [W]::mouse_event($f, 0, 0, 0, [UIntPtr]::Zero) }
function RevuElements { $ids = @(Get-Process Revu -ErrorAction SilentlyContinue).Id
  foreach ($id in $ids) { foreach ($w in $AE::RootElement.FindAll($TS::Children, (New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $id)))) { $w; try { $w.FindAll($TS::Descendants, $TC) } catch { } } } }
try {
  $steps = Get-Content -LiteralPath (Join-Path $dir 'step.json') -Raw -Encoding UTF8 | ConvertFrom-Json
  Say "start: user $env:USERNAME, in front: $(FrontName)"
  foreach ($s in $steps) {
    switch ($s.a) {
      'windows' { Windows | ForEach-Object { Say "window [$($_.P)] '$($_.T)'" } }
      'shot' { $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds; if ($s.w) { $b = New-Object System.Drawing.Rectangle $s.x, $s.y, $s.w, $s.h }
        $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height; $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size); $bmp.Save((Join-Path $dir "$($s.name).png")); $g.Dispose(); $bmp.Dispose(); Say "shot $($s.name) $($b.Width)x$($b.Height)" }
      'start' { Start-Process -FilePath $s.exe -ArgumentList $s.args; Say "started $($s.exe) $($s.args)" }
      'front' { $w = Windows | Where-Object { $_.P -eq 'Revu' -and $_.T -match $(if ($s.match) { $s.match } else { '.' }) } | Select-Object -First 1
        if ($w) { [W]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero); [W]::SetForegroundWindow($w.H) | Out-Null; [W]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero); if ($s.max) { [W]::ShowWindowAsync($w.H, 3) | Out-Null }; Start-Sleep -Milliseconds 700 }; Say "front '$($w.T)': now $(FrontName)" }
      'click' { Need; [W]::SetCursorPos($s.x, $s.y) | Out-Null; Start-Sleep -Milliseconds 250; $n = if ($s.n) { $s.n } else { 1 }; $r = $s.button -eq 'right'
        foreach ($i in 1..$n) { Down $(if ($r) { 8 } else { 2 }); Start-Sleep -Milliseconds 50; Down $(if ($r) { 16 } else { 4 }); Start-Sleep -Milliseconds 70 }; Say "click $($s.x),$($s.y) x$n $($s.button)" }
      'drag' { Need; [W]::SetCursorPos($s.x, $s.y) | Out-Null; Start-Sleep -Milliseconds 250; Down 2; Start-Sleep -Milliseconds 150
        foreach ($i in 1..20) { [W]::SetCursorPos([int]($s.x + ($s.x2 - $s.x) * $i / 20), [int]($s.y + ($s.y2 - $s.y) * $i / 20)) | Out-Null; Start-Sleep -Milliseconds 25 }
        Start-Sleep -Milliseconds 200; Down 4; Say "drag $($s.x),$($s.y) to $($s.x2),$($s.y2)" }
      'type' { Need; [System.Windows.Forms.SendKeys]::SendWait(($s.text -replace '([+^%~(){}\[\]])', '{$1}')); Say "typed '$($s.text)'" }
      'keys' { Need; foreach ($v in $s.vk) { [W]::keybd_event([byte]$v, 0, 0, [UIntPtr]::Zero) }; Start-Sleep -Milliseconds 60; $u = @($s.vk); [array]::Reverse($u); foreach ($v in $u) { [W]::keybd_event([byte]$v, 0, 2, [UIntPtr]::Zero) }; Say "keys $($s.vk -join '+')" }
      'wake' { [W]::mouse_event(1, 1, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 300; [W]::mouse_event(1, [uint32]4294967295, 0, 0, [UIntPtr]::Zero); Say 'mouse moved one pixel and back' }
      'wait' { Start-Sleep -Milliseconds $s.ms }
      'clickui' { Need; $hit = $null; foreach ($e in RevuElements) { $c = $e.Current; if ($c.Name -eq $s.name -and (-not $s.type -or $c.ControlType.ProgrammaticName -eq "ControlType.$($s.type)") -and -not $c.BoundingRectangle.IsEmpty) { $hit = $c.BoundingRectangle; break } }
        if (-not $hit) { Say "STOP: no '$($s.name)' on screen"; Finish 'stopped: menu item missing' }
        [W]::SetCursorPos([int]($hit.Left + $hit.Width / 2), [int]($hit.Top + $hit.Height / 2)) | Out-Null; Start-Sleep -Milliseconds 300; Down 2; Start-Sleep -Milliseconds 50; Down 4; Say "clicked '$($s.name)' at $([int]$hit.Left),$([int]$hit.Top)" }
      'move' { [W]::SetCursorPos($s.x, $s.y) | Out-Null; Say "mouse to $($s.x),$($s.y)" }
      'tab' { $t = ActiveTab; if ($t -notmatch $s.match) { Say "STOP: the active tab is '$t', expected $($s.match)"; Finish 'stopped: wrong tab' }; Say "tab ok: $t" }
      'who' { $l = New-Object W+LII; $l.size = 8; [W]::GetLastInputInfo([ref]$l) | Out-Null; Say "keyboard and mouse idle $([int](([Environment]::TickCount - [int64]$l.time) / 1000)) s; in front: $(FrontName); active tab: $(ActiveTab)"
        Get-CimInstance Win32_Process -Filter "Name='Revu.exe'" | ForEach-Object { Say "Revu $($_.ProcessId) started $($_.CreationDate.ToString('HH:mm:ss')) $($_.ExecutablePath)" } }
      'pics' { $k = 0; $all = New-Object System.Collections.Generic.List[IntPtr]; $ids = @(Get-Process Revu -ErrorAction SilentlyContinue).Id   # every visible Bluebeam window, by PrintWindow: 302N's virtual display copies black
        [W]::EnumWindows({ param($h, $x) $p = 0; [W]::GetWindowThreadProcessId($h, [ref]$p) | Out-Null; if ($ids -contains [int]$p -and [W]::IsWindowVisible($h)) { $all.Add($h) }; return $true }, [IntPtr]::Zero) | Out-Null
        foreach ($h in $all) { $r = New-Object W+RECT; [W]::GetWindowRect($h, [ref]$r) | Out-Null; $w = $r.R - $r.L; $hh = $r.B - $r.T; if ($w -lt 20 -or $hh -lt 20) { continue }
          $sb = New-Object System.Text.StringBuilder 300; [W]::GetWindowText($h, $sb, 300) | Out-Null
          $bmp = New-Object System.Drawing.Bitmap $w, $hh; $g = [System.Drawing.Graphics]::FromImage($bmp); $dc = $g.GetHdc(); $ok = [W]::PrintWindow($h, $dc, 2); $g.ReleaseHdc($dc); $bmp.Save((Join-Path $dir "$($s.name)-$k.png")); $g.Dispose(); $bmp.Dispose()
          Say "pic $($s.name)-$k.png '$sb' at $($r.L),$($r.T) ${w}x$hh ok $ok"; $k++ } }
      'diag' { $h = [W]::OpenInputDesktop(0, $false, 1); $sb = New-Object System.Text.StringBuilder 100; $n = 0; [W]::GetUserObjectInformation($h, 2, $sb, 200, [ref]$n) | Out-Null
        Say "input desktop: handle $h name '$sb' (Default = the normal desktop; Winlogon or none = locked or a secure screen)"
        $v = $false; [W]::SystemParametersInfo(114, 0, [ref]$v, 0) | Out-Null; Say "screen saver running: $v; programs: $((Get-Process | Where-Object { $_.Path -like '*.scr' -or $_.Name -match '\.scr$|LogonUI|LockApp|scrnsave' }).Name -join ', ')"
        Say "screen saver settings: $((Get-ItemProperty 'HKCU:\Control Panel\Desktop' | Select-Object ScreenSaveActive, ScreenSaverIsSecure, ScreenSaveTimeOut, 'SCRNSAVE.EXE') | Out-String -Width 200)".Trim()
        foreach ($m in [System.Windows.Forms.Screen]::AllScreens) { Say "screen $($m.DeviceName) $($m.Bounds) primary $($m.Primary)" }
        Get-CimInstance Win32_VideoController | ForEach-Object { Say "video $($_.Name) $($_.CurrentHorizontalResolution)x$($_.CurrentVerticalResolution) status $($_.Status)" }
        Get-CimInstance -Namespace root\wmi -ClassName WmiMonitorBasicDisplayParams -ErrorAction SilentlyContinue | ForEach-Object { Say "monitor $($_.InstanceName) active $($_.Active)" } }
      'ui' { foreach ($e in RevuElements) { $c = $e.Current; if ("$($c.Name) $($c.AutomationId) $($c.HelpText)" -match $s.match) { $b = $c.BoundingRectangle; if (-not $b.IsEmpty) { Say ("ui {0} '{1}' id '{2}' help '{3}' at {4},{5} {6}x{7}" -f ($c.ControlType.ProgrammaticName -replace 'ControlType\.', ''), $c.Name, $c.AutomationId, $c.HelpText, [int]$b.Left, [int]$b.Top, [int]$b.Width, [int]$b.Height) } } } }
      'invoke' { Need; $hit = $false; foreach ($e in RevuElements) { if ($e.Current.Name -eq $s.name) { $ip = $null; if ($e.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$ip)) { $ip.Invoke(); $hit = $true; break } } }; Say "invoke '$($s.name)': $hit" }
      default { Say "unknown action '$($s.a)'" }
    }
    Start-Sleep -Milliseconds 250
  }
  Finish 'ok'
} catch { Say "ERROR: $($_.Exception.Message) at $($_.InvocationInfo.ScriptLineNumber)"; Finish 'error' }
