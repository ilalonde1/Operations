# Drives one running App window through UI Automation: click or invoke one control, scroll one, screenshot the window.
# Targeting: a control is found by Name (-ClickName / -InvokeName / -ScrollName) or AutomationId (-InvokeId).
#   -Within "<name>": search only the nearest ancestor of the control named <name> that holds a match
#     (a tile's "Open" next to its "Standard Details" title, not the first "Open" in the window).
#   -Index n: take the n-th match (0-based, document order) instead of the first.
# Screenshot: brings the window to the front and copies its bounds from the screen (PrintWindow returned
#   a white client area for the App's content). Covers what is on screen inside the window's rectangle.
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
#   The native calls live in InteractAppNative, added once per PowerShell session (re-running in the same session
#   reuses it; a session holding an older InteractAppNative without SetThreadDpiAwarenessContext fails at the first Use-PhysicalPixels).
param([int]$AppProcessId = 668, [string]$WindowTitle = 'Business Development Workspace',
      [string]$InvokeId, [string]$InvokeName, [string]$ClickName, [string]$Screenshot,
      [string]$Within, [int]$Index = 0, [string]$ScrollName, [double]$ScrollPercent = -1)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,WindowsBase,System.Drawing
if (-not ('InteractAppNative' -as [type])) {
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class InteractAppNative {
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
 [DllImport("user32.dll")] public static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
 [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
}
'@
}
# DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4. Returns the previous context, or 0 when refused (before Windows 10 1607).
function Use-PhysicalPixels {
    if ([InteractAppNative]::SetThreadDpiAwarenessContext([IntPtr](-4)) -eq [IntPtr]::Zero) { throw 'Could not make this thread per-monitor DPI aware: screen coordinates would be scaled.' }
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
    [void][InteractAppNative]::SetForegroundWindow([IntPtr]$window.Current.NativeWindowHandle)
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
        [void][InteractAppNative]::SetCursorPos($x,$y)
        [InteractAppNative]::mouse_event(2,0,0,0,[UIntPtr]::Zero); [InteractAppNative]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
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
    [void][InteractAppNative]::SetForegroundWindow([IntPtr]$window.Current.NativeWindowHandle)
    Start-Sleep -Milliseconds 400
    $rect = $window.Current.BoundingRectangle
    $bitmap = New-Object System.Drawing.Bitmap([int]$rect.Width,[int]$rect.Height)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try { $graphics.CopyFromScreen([int]$rect.X,[int]$rect.Y,0,0,$bitmap.Size) }
    finally { $graphics.Dispose() }
    $bitmap.Save([System.IO.Path]::GetFullPath($Screenshot),[System.Drawing.Imaging.ImageFormat]::Png); $bitmap.Dispose()
    Write-Output "Screenshot: $Screenshot"
}
