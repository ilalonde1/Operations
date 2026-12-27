using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// D9 W9.1 (D9B-FIX-LIST; Codex response 3 F3.1/F3.2): the replacement pattern for brain.Check #6826 (Bash) and #6827
/// (PowerShell), lesson #134890 "the fs01 git folder only through git". A check cannot be edited (CheckStore.cs:99), so the
/// new rows were check-added with exactly these strings and the old two retired. This file is the record of what they hold
/// and proves it on the build, the way check-add proves it on the live table (<see cref="Rules.KnownAnswerFailures(string,string,IReadOnlyList{string},IReadOnlyList{string})"/>:
/// every refuse matched, also after `cd "C:/x" &amp;&amp;`, every mention of one allowed, no allow matched).
/// NARROWED (the five wrong refusals): a lone assignment (21209 G="//KOR-FS01/git/..."), diff/cmp/sha*sum/md5sum/Get-FileHash
/// (21211, 21333), icacls with no modifying switch (21335; /grant /deny /remove /setowner /setintegritylevel /reset /restore
/// /inheritance /substitute still refuse, matched by their prefixes to fit the 400-character cap, CheckStore.cs:69), and a
/// leading `timeout [-flags] N` before an allowed word (22663 `timeout 110 git push ...`). Kept: all 9+9 refuse and 7+7 allow
/// examples of the old rows. A redirect into the tree after any allowed word still refuses.
/// DOES NOT CATCH (kept misses, per the plan review): a pipe into a writer (`gci \\KOR-FS01\git\x.git\hooks | Remove-Item`)
/// - a pipe ends a segment (Rules.cs:86-87); `G=x > //KOR-FS01/git/...` (the env-prefix strip leaves a segment starting at
/// `>`, as before); `timeout -k 5 60 git push ...` (an option with a value is not unwrapped, so it REFUSES - a false refusal,
/// not a miss); busybox/other wrappers; a writer named in a variable ($G/hooks).
/// </summary>
public sealed class Fs01GitCheckPatternTests
{
    public const string Pattern =
        @"(?>(?:timeout(?:\s+-\S+)*\s+\d[\d.]*[smhd]?\s+)?)(?!(?:(?:git|echo|printf|write-(?:output|host)|ls|dir|cat|head|tail|stat|wc|du|type|gci|gc|test-path|get-(?:childitem|content|item|acl|filehash)|diff|cmp|(?:sha\d*|md5)sum|icacls(?![^\n;|]*\s/+(?:[gdi]|rem|res|se|su)))\b|[a-z_]\w*=)(?![^\n""']*>\s*[""']?(?:\\\\|//)kor-fs01))[a-z][\w.-]*\b[^|;]*?(\\\\|//)kor-fs01[\\/]+(e\$[\\/]+it[\\/]+)?git[\\/]";

    public static readonly string[] BashRefuse =
    {
        @"Remove-Item \\KOR-FS01\git\Framework.git\hooks\pre-receive",
        "cp /tmp/x //KOR-FS01/git/Framework.git/refs/heads/main",
        @"Set-Content \\KOR-FS01\E$\IT\git\KOR.Drafter.git\refs\heads\main 0a107fbf",
        "cp x //KOR-FS01/git/Framework.git/hooks/pre-receive",
        "rm //KOR-FS01/git/Framework.git/refs/heads/x",
        "echo x > //KOR-FS01/git/Framework.git/hooks/pre-receive",
        "cat x > //KOR-FS01/git/Framework.git/hooks/pre-receive",
        "robocopy C:/x //KOR-FS01/git/Framework.git/hooks",
        "bash fix.sh //KOR-FS01/git/Framework.git",
        // new (Codex F3.2's twin; F3.1's twin; a wrapper with a flag it reads)
        "timeout 110 rm '//KOR-FS01/git/Operations.git/refs/heads/main' 2>&1 | tail -25",
        @"icacls '\\KOR-FS01\git\NetworkOps.git\hooks\pre-receive' /grant Everyone:F",
        "timeout -s KILL 60 cp x //KOR-FS01/git/Framework.git/hooks/pre-receive",
        "timeout 60 cat x > //KOR-FS01/git/Framework.git/hooks/pre-receive",
    };

    public static readonly string[] BashAllow =
    {
        "git push fs01 main",
        @"git -C ""C:\VIsual Studio Projects\Framework"" ls-remote //KOR-FS01/git/Framework.git",
        @"echo ""\\KOR-FS01\git\Framework.git is the push share""",
        "git remote set-url fs01 //KOR-FS01/git/Framework.git",
        "ls //KOR-FS01/git/Framework.git/hooks",
        "cat //KOR-FS01/git/Framework.git/HEAD",
        "ls //KOR-FS01/git/Framework.git/hooks 2>/dev/null",
        // new: the wrong refusals, as called
        @"G=""//KOR-FS01/git/NetworkOps.git""; cat $G/config; echo ---; cat $G/HEAD; ls $G; ls -la $G/hooks | grep -v sample; echo ---; icacls '\\KOR-FS01\git\NetworkOps.git' 2>&1; icacls '\\KOR-FS01\git\NetworkOps.git\hooks\pre-receive' 2>&1; icacls '\\KOR-FS01\git\NetworkOps.git\config' 2>&1; icacls '\\KOR-FS01\git\NetworkOps.git\hooks' 2>&1",
        @"diff //KOR-FS01/git/NetworkOps.git/hooks/pre-receive ""/c/VIsual Studio Projects/Framework/tools/git_hooks/pre-receive.shim"" && echo SHIM-IDENTICAL; cat //KOR-FS01/git/KOR-Website.git/config; cat //KOR-FS01/git/KOR-Website.git/HEAD",
        @"timeout 110 git push --atomic '\\KOR-FS01\E$\IT\git\Operations.git' $B 2>&1 | cut -c1-260 | tail -25; echo ""rc ${PIPESTATUS[0]}""",
        "sha256sum //KOR-FS01/git/Framework.git/hooks/pre-receive",
    };

    public static readonly string[] PowerShellRefuse =
    {
        @"Remove-Item \\KOR-FS01\git\Framework.git\hooks\pre-receive",
        "cp /tmp/x //KOR-FS01/git/Framework.git/refs/heads/main",
        @"Set-Content \\KOR-FS01\E$\IT\git\KOR.Drafter.git\refs\heads\main 0a107fbf",
        @"Remove-Item \\KOR-FS01\git\Framework.git\refs\heads\x",
        @"Set-Content \\KOR-FS01\git\Framework.git\hooks\pre-receive x",
        @"Copy-Item x \\KOR-FS01\git\Framework.git\hooks\pre-receive",
        @"robocopy C:\x \\KOR-FS01\git\Framework.git\hooks",
        @"& C:\tools\fix.ps1 \\KOR-FS01\git\Framework.git",
        @"Get-Content x > \\KOR-FS01\git\Framework.git\hooks\pre-receive",
        // new
        @"icacls '\\KOR-FS01\git\NetworkOps.git\hooks\pre-receive' /grant Everyone:F",
        @"icacls \\KOR-FS01\git\NetworkOps.git /setowner KOR\ilalonde",
        @"icacls \\KOR-FS01\git\NetworkOps.git\hooks /reset /T",
    };

    public static readonly string[] PowerShellAllow =
    {
        "git push fs01 main",
        @"git -C ""C:\VIsual Studio Projects\Framework"" ls-remote //KOR-FS01/git/Framework.git",
        @"echo ""\\KOR-FS01\git\Framework.git is the push share""",
        "git remote set-url fs01 //KOR-FS01/git/Framework.git",
        @"Get-ChildItem \\KOR-FS01\git\Framework.git\hooks",
        @"Get-Content \\KOR-FS01\git\Framework.git\HEAD",
        @"Test-Path \\KOR-FS01\git\Framework.git\hooks\pre-receive",
        // new: 21333 and 21335 as called
        @"""parent owner: "" + (Get-Acl '\\KOR-FS01\git').Owner; icacls '\\KOR-FS01\git'; Test-Path '\\KOR-FS01\E$\IT\git\NetworkOps.git'; ""hash shim:""; (Get-FileHash 'C:\VIsual Studio Projects\Framework\tools\git_hooks\pre-receive.shim').Hash; (Get-FileHash '\\KOR-FS01\git\NetworkOps.git\hooks\pre-receive').Hash; Get-ChildItem '\\KOR-FS01\git\NetworkOps.git\hooks' | Select Name,Length | Out-String; Get-Content '\\KOR-FS01\git\NetworkOps.git\config'",
        @"Get-ChildItem '\\KOR-FS01\git' -Directory | Select-Object Name, LastWriteTime | Format-Table -AutoSize | Out-String; ""parent owner: "" + (Get-Acl '\\KOR-FS01\git').Owner; icacls '\\KOR-FS01\git'; ""NetworkOps owner: "" + (Get-Acl '\\KOR-FS01\git\NetworkOps.git').Owner; icacls '\\KOR-FS01\git\NetworkOps.git\hooks\pre-receive'; Get-Date -Format ""yyyy-MM-dd HH:mm:ss""",
    };

    [Fact]
    public void ThePatternFitsTheCap() => Assert.InRange(Pattern.Length, 1, 400);

    [Fact]
    public void TheBashRowPassesItsKnownAnswers() =>
        Assert.Empty(Rules.KnownAnswerFailures(Pattern, "Bash", BashRefuse, BashAllow));

    [Fact]
    public void ThePowerShellRowPassesItsKnownAnswers() =>
        Assert.Empty(Rules.KnownAnswerFailures(Pattern, "PowerShell", PowerShellRefuse, PowerShellAllow));

    [Fact]
    public void TheKeptMissIsStillAMiss() =>
        // stated, not wanted: the pipe into a writer (Q3.1) is not seen by a per-segment pattern
        Assert.Null(Rules.Matches(Pattern, "PowerShell", @"Get-ChildItem '\\KOR-FS01\git\Framework.git\hooks' | Remove-Item"));
}
