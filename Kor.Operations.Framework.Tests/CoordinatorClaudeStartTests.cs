using System.Text.Json;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Row 9490 (5), Ian 2 Dec 12:0x: "Why didn't I just open a third session myself as per usual" (#148771): a coordinator
/// never starts a Claude session; Ian opens worker windows. The two refusing cases are held back verbatim from the
/// coordinator 60cc665e's transcript (2 Dec 12:02-12:05, L3914 and L4030). Commands are judged, never executed.
/// COVERS: claude/claude.exe as the program (cmd /c and /k payloads included), `kor launch` other than --list/--help,
/// and runas / Start-Process / start / cmd / powershell / pwsh / wt whose arguments name claude(.exe), kor launch or
/// --dangerously-skip-permissions. DOES NOT COVER: a launcher reached through a variable whose value is assigned in an
/// earlier tool call, a script file that starts claude, or node.exe running the CLI's JS. SAME-CLASS MISS: a .ps1 the
/// coordinator writes to its scratchpad that runs `claude` inside it passes, because the guard does not read scripts.
/// </summary>
public sealed class CoordinatorClaudeStartTests
{
    private static CoordinatorRoleGuard.Decision Decide(string tool, string command, string? role = "coordinator") =>
        CoordinatorRoleGuard.Evaluate(JsonSerializer.Serialize(new { tool_name = tool, tool_input = new { command },
            cwd = "C:/VIsual Studio Projects/Framework", session_id = "60cc665e-f0f3-4c8d-8767-6ea49bede044" }), role, null);

    // 60cc665e L3914, 2 Dec 12:02:37 BCDT, verbatim
    private const string RunasKorLaunch = """
        Start-Process 'C:\Windows\System32\runas.exe' -WorkingDirectory 'C:\VIsual Studio Projects' -ArgumentList '/savecred','/user:kor\kor-claude','"C:\KOR-Operations\kor\kor.exe launch --pick 1"'
        Start-Sleep -Seconds 20; Get-CimInstance Win32_Process -Filter "Name='claude.exe' OR Name='node.exe'" | Where-Object { $_.CreationDate -gt (Get-Date).AddMinutes(-2) } | Select-Object ProcessId, Name, CreationDate | Format-Table -AutoSize
        """;

    // 60cc665e L4030, 2 Dec 12:05:18 BCDT, verbatim
    private const string RunasCmdClaude = """
        $p = Get-CimInstance Win32_Process -Filter "ProcessId=36336"; if ($p -and $p.CommandLine -like '*kor-claude*') { Stop-Process -Id 36336 -Force; "stopped my kor-claude claude 36336" }
        $exe = 'C:\Users\ilalonde\AppData\Roaming\npm\node_modules\@anthropic-ai\claude-code\bin\claude.exe'
        Start-Process 'C:\Windows\System32\runas.exe' -ArgumentList '/trustlevel:0x20000', ('"cmd /k cd /d \"C:\VIsual Studio Projects\Framework\" && \"' + $exe + '\" --dangerously-skip-permissions"')
        Get-Date -Format HH:mm:ss
        """;

    // 60cc665e L3856, 2 Dec 12:02:08 BCDT, verbatim: a list starts no session
    private const string RunasKorLaunchList = """
        $out = 'C:\Users\Public\kor-launch-list.txt'; Remove-Item $out -ErrorAction SilentlyContinue
        Start-Process 'C:\Windows\System32\runas.exe' -ArgumentList '/savecred','/user:kor\kor-claude','"cmd /c C:\KOR-Operations\kor\kor.exe launch --list > C:\Users\Public\kor-launch-list.txt 2>&1"' -WindowStyle Hidden
        """;

    [Theory]
    [InlineData("PowerShell", RunasKorLaunch)]
    [InlineData("PowerShell", RunasCmdClaude)]
    [InlineData("Bash", "claude --dangerously-skip-permissions")]
    [InlineData("Bash", "claude -p \"review this\"")]
    [InlineData("Bash", "\"C:/Users/ilalonde/AppData/Roaming/npm/claude.cmd\" --resume")]
    [InlineData("PowerShell", "Start-Process claude")]
    [InlineData("PowerShell", "cmd /k claude")]
    [InlineData("Bash", "cmd //c \"claude --model opus\"")]
    [InlineData("Bash", "C:/KOR-Operations/kor/kor.exe launch --pick 2")]
    [InlineData("PowerShell", "wt -d \"C:\\VIsual Studio Projects\\Framework\" claude")]
    public void ACoordinatorStartingAClaudeSessionIsRefusedWithIansWords(string tool, string command)
    {
        var d = Decide(tool, command);
        Assert.True(d.Refuse, $"{command} -> {d.Rule}");
        Assert.Equal("claude session start", d.Rule);
        Assert.Contains("Ian opens worker windows (#146343, #148771); ask him in one line.", CoordinatorRoleGuard.Says(d));
    }

    [Fact]
    public void AKorLaunchListIsNotAClaudeStartThoughItsRedirectToPublicIsStillAWrite()
    {
        var d = Decide("PowerShell", RunasKorLaunchList);   // the existing write rule refuses C:/Users/Public; not this rule
        Assert.NotEqual("claude session start", d.Rule);
    }

    [Theory]
    [InlineData("Bash", "C:/KOR-Operations/kor/kor.exe launch --list")]
    [InlineData("Bash", "claude --version")]
    [InlineData("Bash", "ls -t \"C:/Users/ilalonde/.claude/projects/C--VIsual-Studio-Projects-Framework/\" | head -3")]
    [InlineData("Bash", "grep -c claude docs/HANDOVER.md")]
    [InlineData("Bash", "python -I \"C:/VIsual Studio Projects/Framework/tools/kor_review.py\" review --shas 9dd5d01")]
    [InlineData("PowerShell", "Get-CimInstance Win32_Process -Filter \"Name='claude.exe'\" | Select-Object ProcessId")]
    // review 4523's false positives
    [InlineData("Bash", "powershell -c \"Get-Process -Name 'claude'\"")]
    [InlineData("Bash", "powershell -c Get-Date; claude --version")]
    [InlineData("Bash", "cmd //c \"findstr /c:--dangerously-skip-permissions notes.txt\"")]
    [InlineData("PowerShell", "Restart-Service x; cmd /c echo restart claude later")]
    // 60cc665e L4004 (2 Dec 12:05), verbatim: a process LIST through a powershell launcher; the first cut refused it
    [InlineData("Bash", "f=\"C:/Users/ilalonde/.claude/projects/C--VIsual-Studio-Projects-Framework/e4ab294e-2877-4283-8718-83ec8755ddf0.jsonl\"; head -c 300000 \"$f\" | grep -o '\"permissionMode\":\"[^\"]*\"' | sort | uniq -c; head -c 300000 \"$f\" | grep -o '\"entrypoint\":\"[^\"]*\"' | sort | uniq -c; powershell -NoProfile -Command \"Get-CimInstance Win32_Process -Filter \\\"Name='claude.exe'\\\" | Select-Object ProcessId, CreationDate, CommandLine | Format-List\" | grep -v \"^$\" | cut -c1-200")]
    public void ReadsListsAndReviewsByACoordinatorPass(string tool, string command)
    {
        var d = Decide(tool, command);
        Assert.False(d.Refuse, $"{command} -> {d.Rule} {d.Target}");
    }

    [Theory]
    [InlineData("claude -p \"review commit 9dd5d01\" --output-format json")]
    [InlineData("claude --dangerously-skip-permissions")]
    public void AWorkerRunningClaudePasses(string command)
    {
        Assert.False(Decide("Bash", command, "worker").Refuse);
    }
}
