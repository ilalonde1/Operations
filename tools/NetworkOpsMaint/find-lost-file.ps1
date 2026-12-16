# find-lost-file.ps1 - READ-ONLY probe, run on a fleet PC through `netops run`.
# Looks for a deleted or moved file: lists its last folder, searches every fixed disk by name pattern,
# reads every Recycle Bin $I record (original path, deletion time, size) and lists shadow copies.
# Changes nothing. Edit the three values below per request.
$Folder  = 'D:\My work\00_Projects\30993-01 1st & Island\DE work'
$Pattern = '*TowerOnly*'          # file-name filter, pushed to the filesystem
$Match   = '30993|TowerOnly'      # regex on the original path of Recycle Bin entries
$SkipDiskSearch = $true           # set $false for the whole-disk name search (about 2 min on KOR-218N)

$ErrorActionPreference = 'SilentlyContinue'
function Show-File($f) { '{0:yyyy-MM-dd HH:mm}  {1,14}  {2}' -f $f.LastWriteTime, $f.Length, $f.FullName }

"== folder exists: $(Test-Path -LiteralPath $Folder)"
Get-ChildItem -LiteralPath $Folder -Force | Sort-Object LastWriteTime -Descending | ForEach-Object { Show-File $_ }

$drives = Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' | ForEach-Object { $_.DeviceID + '\' }
"== fixed disks: $($drives -join ' ')"
"== files named $Pattern on every fixed disk (skipped when `$SkipDiskSearch)"
if ($SkipDiskSearch) { $drivesToSearch = @() } else { $drivesToSearch = $drives }
foreach ($d in $drivesToSearch) {
  Get-ChildItem -LiteralPath $d -Recurse -Force -File -Filter $Pattern | ForEach-Object { Show-File $_ }
}

"== Recycle Bin entries whose original path matches $Match"
foreach ($d in $drives) {
  Get-ChildItem -LiteralPath (Join-Path $d '$Recycle.Bin') -Recurse -Force -File -Filter '$I*' | ForEach-Object {
    $b = [IO.File]::ReadAllBytes($_.FullName)
    if ($b.Length -gt 28) {
      $orig = [Text.Encoding]::Unicode.GetString($b, 28, $b.Length - 28).TrimEnd([char]0)
      if ($orig -match $Match) {
        $when = [DateTime]::FromFileTime([BitConverter]::ToInt64($b, 16))
        $size = [BitConverter]::ToInt64($b, 8)
        $r = Join-Path $_.DirectoryName ('$R' + $_.Name.Substring(2))
        '{0:yyyy-MM-dd HH:mm}  {1,14}  {2}  | bin: {3}  | content present: {4}' -f $when, $size, $orig, $_.FullName, (Test-Path -LiteralPath $r)
      }
    }
  }
}

"== volumes (shadow VolumeName -> drive letter)"
Get-CimInstance Win32_Volume | Where-Object DriveLetter | ForEach-Object { '{0}  {1}' -f $_.DriveLetter, $_.DeviceID }
"== shadow copies of the folder's volume, and whether each holds files matching $Pattern in the folder"
$vol = (Get-CimInstance Win32_Volume | Where-Object { $_.DriveLetter -eq $Folder.Substring(0,2) }).DeviceID
$rel = $Folder.Substring(3)
"shadow copies total: $(@(Get-CimInstance Win32_ShadowCopy).Count); on $($Folder.Substring(0,2)) ($vol): $(@(Get-CimInstance Win32_ShadowCopy | Where-Object VolumeName -eq $vol).Count)"
Get-CimInstance Win32_ShadowCopy | Where-Object VolumeName -eq $vol | Sort-Object InstallDate | ForEach-Object {
  $p = Join-Path ($_.DeviceObject + '\') $rel
  $hits = @(Get-ChildItem -LiteralPath $p -Force -File -Filter $Pattern | Where-Object Extension -match '^\.(edb|ebk)$')
  '{0:yyyy-MM-dd HH:mm}  {1}  folder: {2}  edb/ebk hits: {3}' -f $_.InstallDate, $_.DeviceObject, (Test-Path -LiteralPath $p), $hits.Count
  $hits | ForEach-Object { '    ' + (Show-File $_) }
}
"== signed-in user: $((Get-CimInstance Win32_ComputerSystem).UserName)"
"== end"
