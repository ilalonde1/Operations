using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// D9 W10 (D9B-FIX-LIST; Codex response 6 F6.1-F6.3): the asked guard's literal-data pass and its reaching-assignment read,
/// on the calls re-cut WHOLE from their transcripts on 26 Dec (the D9B extracts were cut). Kept in its own file because the
/// guard at the pin refuses a shell command that writes these fixtures - the class this fixes.
/// Covers: 20821 (a regex string), 21037 (a probe's fixture strings), 23104 (a fetch whose destination was assigned twice)
/// allowed; the right refusals 23182, 23221 (process starts) and 23213 (remote delete) still refused; twins where the literal
/// is run. Does NOT cover: a function the command defines that runs its argument through a .NET call Evaluates does not name.
/// </summary>
public sealed partial class AskedGuardTests
{
    private const string Call20821 = """
$f="C:\Users\ilalonde\.claude\projects\C--VIsual-Studio-Projects-Framework\faaa26e2-fdfc-4e1c-a83c-d19d66ab7aed\subagents\agent-a3ef45da32814e3cd.jsonl"; $ids=@{}; $lines = [IO.File]::ReadAllLines($f); foreach ($l in $lines) { if ($l -match 'NOT ASKED') { $o = $l | ConvertFrom-Json -Depth 64; foreach ($x in $o.message.content) { if ($x.type -eq 'tool_result' -and $x.is_error) { $ids[$x.tool_use_id]=1 } } } }; $pat = '(?i)(copy-item|robocopy|invoke-cimmethod)'; foreach ($l in $lines) { if ($l -notmatch '"tool_use"') { continue }; $o = $l | ConvertFrom-Json -Depth 64; foreach ($x in $o.message.content) { if ($x.type -ne 'tool_use') { continue }; $cmd = "$($x.input.command)"; if ($ids.ContainsKey($x.id)) { "REFUSED $($o.timestamp)"; $cmd } elseif ($cmd -match $pat -and $cmd -match 'c\$') { $one = [regex]::Replace($cmd, '\s+', ' '); "$(([datetime]$o.timestamp).ToLocalTime().ToString('HH:mm:ss')) $($x.name): $($one.Substring(0,[Math]::Min(260,$one.Length)))" } } }
""";

    private const string Call21037 = """
$S="$env:TEMP\claude\s\123201160586\scratchpad\probe"; New-Item -ItemType Directory -Force $S | Out-Null; $sess='zz-probe-10366'; $t0=(Get-Date).ToUniversalTime().AddMinutes(-30)
function New-Typed($text,$at){ [ordered]@{type='user';sessionId=$sess;entrypoint='cli';promptSource='typed';uuid=[guid]::NewGuid().ToString();timestamp=$at.ToString('o');message=@{role='user';content=$text}} | ConvertTo-Json -Compress -Depth 10 }
$approval = "IAN-APPROVED-APP-ZIP V41`ncopy and install bridge 1.0.88 (1.0.88.0-085732ae) on KOR-302N Revit 2024 only, and restart Revit 2024 on KOR-302N`ncopy SD-LAYERS-R24 (f85cce83) from KOR-302N over AUTHORING on the share, after archiving AA7CB010"
$lines = @( (New-Typed $approval $t0), (New-Typed 'question one' $t0.AddMinutes(5)), (New-Typed 'question two' $t0.AddMinutes(6)), (New-Typed 'question three' $t0.AddMinutes(7)), (New-Typed 'question four' $t0.AddMinutes(8)) )
[IO.File]::WriteAllLines("$S\tx-10366.jsonl", $lines)
$swap = '$dir=''\\Kor-fs01\Drafting\KOR-Standards\template\AUTHORING''; $a="$dir\KOR-Standard-Details-Authoring-R24.rvt"; $inc="$dir\KOR-Standard-Details-Authoring-R24.rvt.incoming"; Copy-Item -LiteralPath ''\\KOR-302N\C$\KOR.Drafter\tasks\sd-layers-18dec\SD-LAYERS-R24.rvt'' -Destination $inc; $hi=(Get-FileHash $inc).Hash; "incoming $hi"; if ($hi -ne ''F85CCE833C451FE0958ED2C35AB564461168518F49147AB552FE302174227540'') { ''MISMATCH - STOP, AUTHORING untouched''; return }; Move-Item -LiteralPath $inc -Destination $a -Force'
$other = '$inc=''\\Kor-fs01\Drafting\KOR-Standards\template\AUTHORING\KOR-Standard-Details-Authoring-R24.rvt.incoming''; Copy-Item -LiteralPath ''\\KOR-302N\C$\KOR.Drafter\tasks\sd-layers-19dec\SD-LAYERS-R24.rvt'' -Destination $inc; if ((Get-FileHash $inc).Hash -ne ''9C1D7E20AB44F0E1D2C3B4A5968778695A4B3C2D1E0F9A8B7C6D5E4F3A2B1C0D'') { return }'
foreach($p in @(@{n='pass';c=$swap},@{n='refuse';c=$other})){ @{tool_name='PowerShell';tool_input=@{command=$p.c};session_id=$sess;transcript_path="$S\tx-10366.jsonl";cwd='C:\VIsual Studio Projects\Operations'} | ConvertTo-Json -Compress -Depth 10 | Set-Content "$S\p10366-$($p.n).json" -Encoding utf8NoBOM }
Get-ChildItem $S | Select-Object Name,Length | Format-Table | Out-String
""";

    private const string Call23104 = """
$play='C:\VIsual Studio Projects\StandardDetails\lanes\2026-12-22\sheet-cleanup\play\06-set-B'; function Read-Reply($n){ $j=Get-Content -LiteralPath (Get-ChildItem $play -Filter "out-$n*").FullName -Raw | ConvertFrom-Json; if(-not $j.ok){ throw "$n not ok" }; $j.result }
foreach($n in '010','013','016','019','021','024'){ $q=Read-Reply $n; "$n asked $($q.requested), deleted $($q.deletedTotal): " + (($q.cascade | ForEach-Object { $c=$_; ($c.PSObject.Properties | Where-Object Name -ne 'id' | ForEach-Object { $_.Value }) -join '/' } | Group-Object | ForEach-Object { "$($_.Count)x $($_.Name)" }) -join '; ') }
$a=Read-Reply '007'; $b=Read-Reply '033'; $a.PSObject.Properties | ForEach-Object { $v=($_.Value | ConvertTo-Json -Depth 8 -Compress); $w=($b.($_.Name) | ConvertTo-Json -Depth 8 -Compress); "sig field $($_.Name): same=$($v -eq $w) $($v.Substring(0,[Math]::Min(90,$v.Length)))" }
foreach($pr in @('001','027','D1.03'),@('002','028','1EL1.11'),@('003','029','D1.01'),@('004','030','D1.02'),@('005','031','D1.04'),@('006','032','D1.05')){ $x=@((Read-Reply $pr[0]).elements); $y=@((Read-Reply $pr[1]).elements); $gone=$x | Where-Object { $_.id -notin $y.id }; $new=$y | Where-Object { $_.id -notin $x.id }; $moved=@($x | Where-Object { $o=$_; $m=$y | Where-Object id -eq $o.id; $m -and ($m.x_mm -ne $o.x_mm -or $m.y_mm -ne $o.y_mm) }); "$($pr[2]): $($x.Count) -> $($y.Count); gone " + (($gone | Group-Object category | ForEach-Object { "$($_.Count) $($_.Name)" }) -join ', ') + ' | new ' + (($new | Group-Object category | ForEach-Object { "$($_.Count) $($_.Name)" }) -join ', ') + " | moved $($moved.Count): " + (($moved | ForEach-Object { "$($_.category) $($_.id)" }) -join ', ') }
Get-Content "$play\009-before-export.json"
$s='C:\Users\ilalonde\AppData\Local\Temp\claude\s\187147634721\scratchpad'; $o="$s\ba"; New-Item -ItemType Directory -Force $o | Out-Null; foreach($w in 'before','after'){ Copy-Item "\\KOR-302N\C$\KOR.Drafter\tasks\sd-arrow-22dec\cleanup-$w\cleanup-$w.pdf" $o }; Get-ChildItem $o | Select-Object Name,Length | Format-Table
$src=Get-Content "$s\render.ps1"; $head=$src[0..5]; $body=@'
foreach($f in Get-ChildItem $dir -Filter *.pdf){
 $sf=W ([Windows.Storage.StorageFile]::GetFileFromPathAsync($f.FullName)) ([Windows.Storage.StorageFile]); $d=W ([Windows.Data.Pdf.PdfDocument]::LoadFromFileAsync($sf)) ([Windows.Data.Pdf.PdfDocument])
 for($n=0;$n -lt $d.PageCount;$n++){ $p=$d.GetPage($n); $o=New-Object Windows.Data.Pdf.PdfPageRenderOptions; $o.DestinationWidth=2800; $m=New-Object Windows.Storage.Streams.InMemoryRandomAccessStream
  $k=$a[0].Invoke($null,@($p.RenderToStreamAsync($m,$o))); $k.Wait(); $st=[System.IO.WindowsRuntimeStreamExtensions]::AsStreamForRead($m.GetInputStreamAt(0)); $png=Join-Path $dir ($f.BaseName+'-'+$n+'.png'); $fs=[IO.File]::Create($png); $st.CopyTo($fs); $fs.Close(); "$png $($p.Size.Width)x$($p.Size.Height)" } }
'@; Set-Content "$s\render2.ps1" ($head + $body); powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$s\render2.ps1" $o; exit 0
""";

    private const string Call23182 = """
Get-Date; $t='\\KOR-FS01\C$\Windows\Temp'; Get-ChildItem $t -Filter 'kor_pscan*' | Select-Object Name,Length,LastWriteTime; Get-PSDrive -Name P -ErrorAction SilentlyContinue | Select-Object Name,DisplayRoot | Format-List
$cmd='cmd /u /c "net share > C:\Windows\Temp\kor_pscan_share.txt & dir /s /b /ad E:\Projects > C:\Windows\Temp\kor_pscan_dirs.txt 2> C:\Windows\Temp\kor_pscan_err.txt & echo DONE > C:\Windows\Temp\kor_pscan_done.txt"'
Invoke-CimMethod -ComputerName KOR-FS01 -ClassName Win32_Process -MethodName Create -Arguments @{CommandLine=$cmd} | Select-Object ProcessId,ReturnValue | Format-List
""";

    private const string Call23213 = """
Remove-Item -LiteralPath '\\KOR-FS01\C$\Windows\Temp\kor_pscan_dirs.txt','\\KOR-FS01\C$\Windows\Temp\kor_pscan_err.txt','\\KOR-FS01\C$\Windows\Temp\kor_pscan_share.txt','\\KOR-FS01\C$\Windows\Temp\kor_pscan_done.txt','\\KOR-FS01\C$\Windows\Temp\kor_pscan_cmp_01819-01.txt','\\KOR-FS01\C$\Windows\Temp\kor_pscan_cmp_30209-03.txt','\\KOR-FS01\C$\Windows\Temp\kor_pscan_cmp_31009-01.txt','\\KOR-FS01\C$\Windows\Temp\kor_pscan_cmp_31105-01.txt','\\KOR-FS01\C$\Windows\Temp\kor_pscan_cmp_31114-01.txt'
""";

    private const string Call23221 = """
$c='robocopy.exe "E:\Projects\Projects\03 Residential\31009-01 (Pegasus ' + [char]0x2013 + ' 2504 C Street, San Diego CA)" "E:\kor_no_such_folder" /L /E /FP /BYTES /TS /NP /NDL /R:0 /W:0 /UNILOG:C:\Windows\Temp\kor_pscan_top_31009.txt'
$x = Invoke-CimMethod -ComputerName KOR-FS01 -ClassName Win32_Process -MethodName Create -Arguments @{CommandLine=$c}; "rc=" + $x.ReturnValue
""";

    /// <summary>The fixtures, for the read-back against the re-cut files (they must be the calls byte for byte).</summary>
    internal static readonly (string Id, string Text)[] D9Calls =
        { ("20821", Call20821), ("21037", Call21037), ("23104", Call23104), ("23182", Call23182), ("23213", Call23213), ("23221", Call23221) };

    [Fact]
    public void D9_AnActionNameInsideAnAssignedLiteral_IsData_WhenNothingCouldRunIt()
    {
        // F6.1 / F6.2 MustAllow: the regex and the probe fixture, exact calls
        Assert.Empty(AskedGuard.Judge("PowerShell", Call20821, "C:/Windows").Standing);
        Assert.Empty(AskedGuard.Judge("PowerShell", Call21037, "C:/Windows").Standing);
        Passes("mention", "$pat = '(?i)(copy-item|robocopy|invoke-cimmethod)'; if ($cmd -match $pat) { 'hit' }");
        Passes("mention", "if ($cmd -match '(?i)Invoke-CimMethod|psexec') { 'hit' }");
        Passes("mention", "pat='cp x //KOR-204/c$/y'; grep -c \"$pat\" log.txt", "Bash");
        // KEEPS: the right refusals 23182, 23221 (process start) and 23213 (remote delete), exact calls
        Refused(Call23182);
        Refused(Call23213);
        Refused(Call23221);
        // MustRefuse twins: the literal is run, or something outside quotes could run it
        Refused("$c = 'Invoke-CimMethod -ComputerName KOR-FS01 -ClassName Win32_Process -MethodName Create'; iex $c");
        Refused(@"$c = 'Copy-Item x \\KOR-204\c$\y'; Invoke-Expression $c");
        Refused(@"$c = 'Copy-Item x \\KOR-204\c$\y'; & ([scriptblock]::Create($c))");
        Refused(@"$c = 'Copy-Item x \\KOR-204\c$\y'; Set-Content C:\x\a.ps1 $c; & C:\x\a.ps1");
        Refused(@"$c = 'Copy-Item x \\KOR-204\c$\y'; powershell -NoProfile -Command $c");
        Refused(@"$c = ""$(Copy-Item x \\KOR-204\c$\y)""");
        Refused("c='cp x //KOR-204/c$/y'; $c", "Bash");
        Refused("c='cp x //KOR-204/c$/y'; eval \"$c\"", "Bash");
        Refused("& 'Invoke-CimMethod' -ComputerName KOR-FS01 -ClassName Win32_Process -MethodName Create");
        Refused("Write-Host 'x'; Invoke-CimMethod -ComputerName KOR-FS01 -ClassName Win32_Process -MethodName Create");
        // review 7160: a stored action run through a wrapper or a condition, or handed to a program as an argument
        Refused("c='rm -rf //KOR-204/c$/Newerforma'; timeout 60 $c", "Bash");
        Refused("c='rm -rf //KOR-204/c$/Newerforma'; if $c; then echo ok; fi", "Bash");
        Refused("c='rm -rf //KOR-204/c$/Newerforma'; nice \"$c\"", "Bash");
        Refused(@"$c = 'Copy-Item x \\KOR-204\c$\y'; wmic /node:KOR-204 process call create $c");
        // review 7219: a use before the assignment in the text (a function body), and the spellings with a modifier
        Refused("run() { timeout 60 $c; }; c='rm -rf //KOR-204/c$/Newerforma'; run", "Bash");
        Refused("c='rm -rf //KOR-204/c$/Newerforma'; timeout 60 ${c:0}", "Bash");
        Refused("c='rm -rf //KOR-204/c$/Newerforma'; timeout 60 ${c[@]}", "Bash");
        Refused("c='rm -rf //KOR-204/c$/Newerforma'; n=c; timeout 60 ${!n}", "Bash");
        Passes("mention", "pat='cp x //KOR-204/c$/y'; grep -c \"${pat}\" log.txt", "Bash");
        Refused(@"$c = 'Copy-Item x \\KOR-204\c$\y'; Write-Output ""$c"" | Out-File C:\x\a.txt; Start-Sleep 1; $c");
    }

    [Fact]
    public void D9_AFetchDestination_ResolvesFromTheLastTopLevelAssignment()
    {
        // F6.3: 23104 exact call - $o=$_ inside an earlier Where-Object block no longer hides $o="$s\ba" (C: is fixed here)
        Assert.Empty(AskedGuard.Judge("PowerShell", Call23104, "C:/VIsual Studio Projects/StandardDetails").Standing);
        // Codex's constructed pair and the chain control
        Passes("fetch", @"$o='old value'; $s='C:\local'; $o=""$s\ba""; Copy-Item -LiteralPath '\\KOR-302N\C$\sample.pdf' -Destination $o");
        Passes("fetch", @"$s='C:\local'; $o=""$s\ba""; Copy-Item -LiteralPath '\\KOR-302N\C$\sample.pdf' -Destination $o");
        Refused(@"$o='old value'; $s='\\KOR-302N\C$'; $o=""$s\ba""; Copy-Item -LiteralPath '\\KOR-302N\C$\sample.pdf' -Destination $o");
        // (a push's SOURCE must be a share literal for the rule to see it at all: a local source with a share held in a
        // variable is the stated gap, AShareHeldInAVariable_IsAllowed_TheStatedGap)
        Refused(@"$o='C:\x'; $o='\\KOR-302N\C$\t'; Copy-Item -LiteralPath '\\KOR-302N\C$\a.pdf' -Destination $o");
        // a later assignment inside the loop the copy is in, a scoped one, one in a block: not read
        Refused(@"$o='C:\x'; foreach ($w in 1,2) { Copy-Item '\\KOR-302N\C$\a.pdf' $o; $o='\\KOR-302N\C$\t' }");
        Refused(@"function F { $script:o='\\KOR-302N\C$\t' }; $o='C:\x'; F; Copy-Item '\\KOR-302N\C$\a.pdf' $o");
        // the same-class miss kept: a dependency computed by a command
        Refused(@"$s=Join-Path 'C:\local' 'proof'; $o=""$s\ba""; Copy-Item -LiteralPath '\\KOR-302N\C$\sample.pdf' -Destination $o");
    }
}
