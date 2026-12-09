# Drives one running App window through UI Automation: click or invoke one control, scroll one, screenshot the window.
# Targeting: a control is found by Name (-ClickName / -InvokeName / -ScrollName) or AutomationId (-InvokeId).
#   -Within "<name>": search only the nearest ancestor of the control named <name> that holds a match
#     (a tile's "Open" next to its "Standard Details" title, not the first "Open" in the window).
#   -Index n: take the n-th match (0-based, document order) instead of the first.
# Screenshot: brings the window to the front and copies its bounds from the screen (PrintWindow returned
#   a white client area for the App's content). Covers what is on screen inside the window's rectangle.
# Does NOT: verify the click had an effect, scroll a control into view before clicking, or capture a part of
#   the window that is off screen or covered by another top-most window (a toast over it is captured too).
param([int]$AppProcessId = 668, [string]$WindowTitle = 'Business Development Workspace',
      [string]$InvokeId, [string]$InvokeName, [string]$ClickName, [string]$Screenshot,
      [string]$Within, [int]$Index = 0, [string]$ScrollName, [double]$ScrollPercent = -1)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class HubClick {
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
 [DllImport("user32.dll")] public static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
}
'@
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
    $element = Find-Target $AE::NameProperty $ClickName
    [void][HubClick]::SetForegroundWindow([IntPtr]$window.Current.NativeWindowHandle)
    $rect = $element.Current.BoundingRectangle
    [void][HubClick]::SetCursorPos([int]($rect.X+$rect.Width/2),[int]($rect.Y+$rect.Height/2))
    [HubClick]::mouse_event(2,0,0,0,[UIntPtr]::Zero); [HubClick]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
    Write-Output "Clicked $ClickName"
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
    [void][HubClick]::SetForegroundWindow([IntPtr]$window.Current.NativeWindowHandle)
    Start-Sleep -Milliseconds 400
    $rect = $window.Current.BoundingRectangle
    $bitmap = New-Object System.Drawing.Bitmap([int]$rect.Width,[int]$rect.Height)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try { $graphics.CopyFromScreen([int]$rect.X,[int]$rect.Y,0,0,$bitmap.Size) }
    finally { $graphics.Dispose() }
    $bitmap.Save([System.IO.Path]::GetFullPath($Screenshot),[System.Drawing.Imaging.ImageFormat]::Png); $bitmap.Dispose()
    Write-Output "Screenshot: $Screenshot"
}
