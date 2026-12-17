# add-sets-302n.ps1 - runs ON KOR-302N through NetworkOps (netops run --direct). Bluebeam auto-add, route (b) trial, row 9677, 17 Dec 2026.
# With Bluebeam closed: backs up Revu.bpx beside itself (.kor-backup-<time>), copies the four KOR sets into the profile folder, and adds
# one ToolSet entry per set to Revu.bpx's ToolSetManager in the form Bluebeam's shipped Revu.bpx uses (Hidden, Path, Title, Collapsed,
# ViewSymbol; no Icon). Every other byte of Revu.bpx stays as it was. Refuses while any Revu.exe runs or if a KOR set is already listed.
$sets = 'C:\KOR.Drafter\tasks\sd-bluebeam-16dec\sets'
$p = 'C:\Users\administrator.kor\AppData\Roaming\Bluebeam Software\Revu\21'
if (@(Get-CimInstance Win32_Process -Filter "Name='Revu.exe'").Count -gt 0) { "REFUSED: Bluebeam (Revu.exe) is running"; exit 1 }
$bpx = "$p\Revu.bpx"
$text = [IO.File]::ReadAllText($bpx)
if ($text -match '<Title>KOR Standard Details') { "REFUSED: a KOR set is already listed"; exit 1 }
$open = $text.IndexOf('<Record Key="ToolSetManager">'); $close = $text.IndexOf('</Record>', $open)
$close = $text.LastIndexOf("`n", $close) + 1   # start of the "  </Record>" line
$next = ([regex]::Matches($text.Substring($open, $close - $open), '<ToolSet Index="(\d+)"') | % { [int]$_.Groups[1].Value } | Measure-Object -Maximum).Maximum + 1
Copy-Item $bpx ("$bpx.kor-backup-" + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$add = ''
foreach ($d in 'Concrete', 'Steel', 'General', 'Wood Frame') {
  $name = "KOR Standard Details - $d"
  Copy-Item -LiteralPath "$sets\$name.btx" -Destination "$p\$name.btx"
  $add += "    <ToolSet Index=`"$next`">`r`n      <Hidden>False</Hidden>`r`n      <Path>$name.btx</Path>`r`n      <Title>$name</Title>`r`n      <Collapsed>False</Collapsed>`r`n      <ViewSymbol>True</ViewSymbol>`r`n    </ToolSet>`r`n"
  $next++
}
[IO.File]::WriteAllText($bpx, $text.Substring(0, $close) + $add + $text.Substring($close), (New-Object Text.UTF8Encoding($true)))
([xml](Get-Content -Raw $bpx)).RevuProfile.Record | ? Key -eq 'ToolSetManager' | % { $_.ToolSet } | % { "set $($_.Index) | $($_.Path) | $($_.Title)" }
Get-ChildItem $p -Filter 'KOR Standard Details*.btx' | % { "btx $($_.Name) $($_.Length)" }
