# Drives one running App window through UI Automation: click or invoke one control, scroll one, screenshot the window.
# Targeting: a control is found by Name (-ClickName / -InvokeName / -ScrollName) or AutomationId (-InvokeId).
#   -Within "<name>": search only the nearest ancestor of the control named <name> that holds a match
#     (a tile's "Open" next to its "Standard Details" title, not the first "Open" in the window).
#   -Index n: take the n-th match (0-based, document order) instead of the first.
# Screenshot: brings the window to the front and copies its bounds from the screen. When Windows refuses to bring it
#   to the front, the window draws itself instead (PrintWindow with PW_RENDERFULLCONTENT; without that flag it returned
#   a white client area for the App's content) and the output says which.
# Coordinates: the script's thread is made per-monitor DPI aware (v2) before anything is read, so the UIA
#   rectangles, the cursor and the screen copy are all in physical pixels. Without it, on a mixed-DPI desktop
#   with a monitor above (window at X=1187,Y=-1359, row 9677) the shot came out ~500 px left and ~280 px high
#   and clicks landed beside their control.
# -ClickName: before clicking, the point is hit-tested (AutomationElement.FromPoint); if what is there is not the
#   control or inside it, the control is Invoked instead and the output says so.
# Does NOT: verify the click had an effect, scroll a control into view before clicking, or capture a part of
#   the window that is off screen or covered by another top-most window (a toast over it is captured too).
#   Awareness is per thread, so it is set again (Use-PhysicalPixels) right before each block that reads a rectangle
#   or uses the screen; a host that moved one block across threads part-way would still lose it (not checked).
#   The native calls live in InteractAppNative2, added once per PowerShell session (re-running in the same session
#   reuses it; renamed from InteractAppNative on 21 Dec, so a session still holding the older type is not reused).
#
# The arithmetic (row 9677, 21 Dec). A thread that is only SYSTEM DPI aware (what this host was) sees every monitor as if
# it ran at the system DPI (the primary's at sign-in): a physical point P on a monitor at MonitorDpi reads as
# P * SystemDpi / MonitorDpi, scaled about the virtual-screen origin (the primary's top-left, 0,0). On KOR-1001, 9 Dec:
# DISPLAY3 above the primary, physical 957,-1080 1920x1080 at 96 DPI, system DPI 120; the App window physical 950,-1087
# read as 950*120/96 = 1187.5, -1087*120/96 = -1358.75 -> 1187,-1359 (the measured unaware rect), so the copy and the
# clicks went 237 px right and 272 px up of the window and 25% too large. Per-monitor aware (v2), P reads as P.
# ConvertTo-SystemAwarePoint is that arithmetic; -SelfTest checks it against those numbers; -Where reads the window's
# rectangle both ways on this desktop and checks the arithmetic holds for the monitor the window is on.
param([int]$AppProcessId = 668, [string]$WindowTitle = 'Business Development Workspace',
      [string]$InvokeId, [string]$InvokeName, [string]$ClickName, [string]$Screenshot,
      [string]$Within, [int]$Index = 0, [string]$ScrollName, [double]$ScrollPercent = -1,
      [switch]$Where, [switch]$SelfTest)
$ErrorActionPreference = 'Stop'

# A physical point as a system-DPI-aware thread reads it (see the arithmetic above).
function ConvertTo-SystemAwarePoint([double]$X, [double]$Y, [int]$MonitorDpi, [int]$SystemDpi) {
    if ($MonitorDpi -le 0 -or $SystemDpi -le 0) { throw 'DPI must be positive.' }
    $scale = $SystemDpi / $MonitorDpi
    [pscustomobject]@{ X = $X * $scale; Y = $Y * $scale }
}

if ($SelfTest) {
    $failures = @()
    # KOR-1001, 9 Dec (row 9677): physical 950,-1087 on a 96 DPI monitor above the primary, system DPI 120 -> read 1187,-1359.
    $p = ConvertTo-SystemAwarePoint 950 -1087 96 120
    if ([math]::Abs($p.X - 1187.5) -gt 1e-9 -or [math]::Abs($p.Y - (-1358.75)) -gt 1e-9) { $failures += "9 Dec window: got $($p.X),$($p.Y)" }
    # and that is the rectangle measured on 9 Dec (1187,-1359), to the pixel the system rounded to
    if ([math]::Abs($p.X - 1187) -ge 1 -or [math]::Abs($p.Y - (-1359)) -ge 1) { $failures += "9 Dec window is not within 1 px of the measured 1187,-1359" }
    # its size: physical 1934x1046 -> 2417.5x1307.5 read (25% too large)
    $s = ConvertTo-SystemAwarePoint 1934 1046 96 120
    if ([math]::Abs($s.X - 2417.5) -gt 1e-9 -or [math]::Abs($s.Y - 1307.5) -gt 1e-9) { $failures += "9 Dec size: got $($s.X)x$($s.Y)" }
    # same DPI: nothing moves, wherever the monitor is
    $same = ConvertTo-SystemAwarePoint -1920 -1359 120 120
    if ($same.X -ne -1920 -or $same.Y -ne -1359) { $failures += "same DPI moved the point to $($same.X),$($same.Y)" }
    # the origin never moves
    $o = ConvertTo-SystemAwarePoint 0 0 96 144
    if ($o.X -ne 0 -or $o.Y -ne 0) { $failures += 'the origin moved' }
    # a 150% monitor under a 100% system reads smaller
    $hi = ConvertTo-SystemAwarePoint 3000 -1500 144 96
    if ($hi.X -ne 2000 -or $hi.Y -ne -1000) { $failures += "150% monitor: got $($hi.X),$($hi.Y)" }
    try { [void](ConvertTo-SystemAwarePoint 1 1 0 96); $failures += 'a zero DPI was accepted' } catch { Write-Verbose 'zero DPI refused, as it should be' }
    if ($failures.Count) { $failures | ForEach-Object { Write-Output "FAIL $_" }; exit 1 }
    Write-Output 'SelfTest: 6 of 6 checks pass'
    exit 0
}

Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,WindowsBase,System.Drawing
if (-not ('InteractAppNative2' -as [type])) {
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class InteractAppNative2 {
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
 [DllImport("user32.dll")] public static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
 [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
 [DllImport("user32.dll")] public static extern uint GetDpiForSystem();
 [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
 [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
 [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
 [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct MONITORINFOEX { public int Size; public RECT Monitor; public RECT Work; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
 [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFOEX info);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
}
'@
}
$Native = [InteractAppNative2]
# DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4. Returns the previous context, or 0 when refused (before Windows 10 1607).
function Use-PhysicalPixels {
    if ($Native::SetThreadDpiAwarenessContext([IntPtr](-4)) -eq [IntPtr]::Zero) { throw 'Could not make this thread per-monitor DPI aware: screen coordinates would be scaled.' }
}
Use-PhysicalPixels
$AE = [System.Windows.Automation.AutomationElement]
$Scope = [System.Windows.Automation.TreeScope]
$root = $AE::RootElement
$process = New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$AppProcessId)
$name = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty,$WindowTitle)
$condition = New-Object System.Windows.Automation.AndCondition($process,$name)
$window = $root.FindFirst($Scope::Descendants,$condition)
if (!$window) { throw "Window not found: $WindowTitle" }

if ($Where) {
    # The window's rectangle read three ways, and the monitor it is on. Physical (per-monitor v2) is what the clicks and the
    # copy use; system-aware is what this host read before 9 Dec. The check: system-aware = ConvertTo-SystemAwarePoint(physical).
    $hwnd = [IntPtr]$window.Current.NativeWindowHandle
    $monitor = $Native::MonitorFromWindow($hwnd, 2)
    $info = New-Object InteractAppNative2+MONITORINFOEX
    $info.Size = [System.Runtime.InteropServices.Marshal]::SizeOf($info)
    Use-PhysicalPixels
    [void]$Native::GetMonitorInfo($monitor, [ref]$info)
    $dx = [uint32]0; $dy = [uint32]0
    [void]$Native::GetDpiForMonitor($monitor, 0, [ref]$dx, [ref]$dy)
    $rect = New-Object InteractAppNative2+RECT
    [void]$Native::GetWindowRect($hwnd, [ref]$rect)
    $uia = $window.Current.BoundingRectangle
    # DPI_AWARENESS_CONTEXT_SYSTEM_AWARE = -2: as this host read before the fix.
    [void]$Native::SetThreadDpiAwarenessContext([IntPtr](-2))
    $systemDpi = $Native::GetDpiForSystem()
    $old = New-Object InteractAppNative2+RECT
    [void]$Native::GetWindowRect($hwnd, [ref]$old)
    Use-PhysicalPixels
    $m = $info.Monitor
    Write-Output ("monitor {0} physical {1},{2} {3}x{4} at {5} DPI; system DPI {6}" -f $info.Device, $m.Left, $m.Top, ($m.Right - $m.Left), ($m.Bottom - $m.Top), $dx, $systemDpi)
    Write-Output ("window physical (GetWindowRect, per-monitor v2) {0},{1} {2}x{3}" -f $rect.Left, $rect.Top, ($rect.Right - $rect.Left), ($rect.Bottom - $rect.Top))
    Write-Output ("window UIA BoundingRectangle (per-monitor v2)  {0},{1} {2}x{3}" -f $uia.X, $uia.Y, $uia.Width, $uia.Height)
    Write-Output ("window system-aware (GetWindowRect)            {0},{1} {2}x{3}" -f $old.Left, $old.Top, ($old.Right - $old.Left), ($old.Bottom - $old.Top))
    $expect = ConvertTo-SystemAwarePoint $rect.Left $rect.Top $dx $systemDpi
    $size = ConvertTo-SystemAwarePoint ($rect.Right - $rect.Left) ($rect.Bottom - $rect.Top) $dx $systemDpi
    Write-Output ("arithmetic: system-aware expected {0:0.##},{1:0.##} {2:0.##}x{3:0.##}" -f $expect.X, $expect.Y, $size.X, $size.Y)
    $holds = [math]::Abs($expect.X - $old.Left) -le 1 -and [math]::Abs($expect.Y - $old.Top) -le 1 -and
             [math]::Abs($size.X - ($old.Right - $old.Left)) -le 2 -and [math]::Abs($size.Y - ($old.Bottom - $old.Top)) -le 2
    $uiaPhysical = [math]::Abs($uia.X - $rect.Left) -le 1 -and [math]::Abs($uia.Y - $rect.Top) -le 1
    Write-Output "arithmetic holds: $holds; UIA reads physical: $uiaPhysical"
}

function Find-Target([System.Windows.Automation.AutomationProperty]$Property, [string]$Value) {
    $target = New-Object System.Windows.Automation.PropertyCondition($Property,$Value)
    $scopes = @($window)
    if ($Within) {
        $anchorCondition = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty,$Within)
        $anchor = $window.FindFirst($Scope::Descendants,$anchorCondition)
        if (!$anchor) { throw "Within-anchor not found: $Within" }
        $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
        $scopes = @()
        $node = $walker.GetParent($anchor)
        while ($node) { $scopes += $node; if ([System.Windows.Automation.Automation]::Compare($node,$window)) { break }; $node = $walker.GetParent($node) }
    }
    foreach ($s in $scopes) {
        $found = $s.FindAll($Scope::Descendants,$target)
        if ($found.Count -gt $Index) { return $found[$Index] }
    }
    $where = if ($Within) { " within '$Within'" } else { '' }
    throw "Control not found: $Value$where (index $Index)"
}

if ($ClickName) {
    Use-PhysicalPixels
    $element = Find-Target $AE::NameProperty $ClickName
    [void]$Native::SetForegroundWindow([IntPtr]$window.Current.NativeWindowHandle)
    Start-Sleep -Milliseconds 200
    $rect = $element.Current.BoundingRectangle
    $x = [int]($rect.X+$rect.Width/2); $y = [int]($rect.Y+$rect.Height/2)
    # Hit-test the point first: the element there must be the target or inside it.
    $hit = $null
    try { $hit = $AE::FromPoint((New-Object System.Windows.Point($x,$y))) } catch { $hit = $null }
    $onTarget = $false
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $node = $hit
    while ($node) {
        if ([System.Windows.Automation.Automation]::Compare($node,$element)) { $onTarget = $true; break }
        if ([System.Windows.Automation.Automation]::Compare($node,$window)) { break }
        $node = $walker.GetParent($node)
    }
    if ($onTarget) {
        [void]$Native::SetCursorPos($x,$y)
        $Native::mouse_event(2,0,0,0,[UIntPtr]::Zero); $Native::mouse_event(4,0,0,0,[UIntPtr]::Zero)
        Write-Output "Clicked $ClickName at ($x,$y)"
    } else {
        $over = if ($hit) { "'" + $hit.Current.Name + "'" } else { 'nothing' }
        $invoke = $null
        if (!$element.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern,[ref]$invoke)) {
            throw "($x,$y) is over $over, not $ClickName, and $ClickName cannot be invoked: not clicked."
        }
        $invoke.Invoke()
        Write-Output "Invoked $ClickName (its centre ($x,$y) is over $over, so it was not clicked)"
    }
}
if ($InvokeId -or $InvokeName) {
    $property = $AE::AutomationIdProperty
    $value = $InvokeId
    if ($InvokeName) { $property = $AE::NameProperty; $value = $InvokeName }
    $element = Find-Target $property $value
    $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Write-Output "Invoked $value"
}
if ($ScrollName) {
    if ($ScrollPercent -lt 0 -or $ScrollPercent -gt 100) { throw '-ScrollName needs -ScrollPercent 0..100' }
    $element = Find-Target $AE::NameProperty $ScrollName
    $pattern = $null
    $node = $element
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    while ($node -and !$node.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern,[ref]$pattern)) { $node = $walker.GetParent($node) }
    if (!$pattern) { throw "No scrollable container at or above: $ScrollName" }
    $h = if ($pattern.Current.HorizontallyScrollable) { $ScrollPercent } else { [System.Windows.Automation.ScrollPattern]::NoScroll }
    $v = if ($pattern.Current.VerticallyScrollable) { $ScrollPercent } else { [System.Windows.Automation.ScrollPattern]::NoScroll }
    $pattern.SetScrollPercent($h,$v)
    Write-Output "Scrolled the container of $ScrollName to $ScrollPercent%"
}
if ($Screenshot) {
    Use-PhysicalPixels
    [void]$Native::SetForegroundWindow([IntPtr]$window.Current.NativeWindowHandle)
    Start-Sleep -Milliseconds 400
    $rect = $window.Current.BoundingRectangle
    $bitmap = New-Object System.Drawing.Bitmap([int]$rect.Width,[int]$rect.Height)
    $hwnd = [IntPtr]$window.Current.NativeWindowHandle
    # Windows may refuse SetForegroundWindow (another process has the foreground): the screen at the window's rectangle is
    # then some other window (21 Dec live run: a terminal). Only a window in front is copied off the screen; otherwise the
    # window draws itself (PrintWindow, PW_RENDERFULLCONTENT = 2, which also draws DirectComposition/WPF content).
    $inFront = $Native::GetForegroundWindow() -eq $hwnd
    $how = 'copied off the screen'
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        if ($inFront) { $graphics.CopyFromScreen([int]$rect.X,[int]$rect.Y,0,0,$bitmap.Size) }
        else {
            $hdc = $graphics.GetHdc()
            try { $drawn = $Native::PrintWindow($hwnd, $hdc, 2) } finally { $graphics.ReleaseHdc($hdc) }
            if (!$drawn) { throw 'The window is not in front and PrintWindow failed: no screenshot.' }
            $how = 'drawn by the window (PrintWindow): it was not in front'
        }
    }
    finally { $graphics.Dispose() }
    $bitmap.Save([System.IO.Path]::GetFullPath($Screenshot),[System.Drawing.Imaging.ImageFormat]::Png); $bitmap.Dispose()
    Write-Output "Screenshot: $Screenshot ($how)"
}
