using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): <see cref="AskedGuard"/>, the C# port of claude_asked_guard.py, run through kor enforce --hook
/// --only asked. Covers: each case of claude_asked_guard_test.py (its entries given the timestamp, entrypoint and promptSource
/// <see cref="Capture.ApprovalPrompt"/> needs), the three 9 Sep origins, the forms brain.Check #968/#969 miss, the three passes
/// (mention, fetch, read method) both ways, the prompt reader (mid-turn, screenshot, tail, no transcript, a fault) and the --only
/// group. Does not cover: the installed hook lines, or a command run for real (each command here is text, never executed).
/// Same-class fault it would miss: a share path held in a variable (stated below as a test).
/// </summary>
public sealed partial class AskedGuardTests : IDisposable
{
    private const string Session = "zz-test-asked";
    private const string RealAsk = "Can you check PCs 202, 204 and 208N to see if they're using it, and then get it ready - remove existing files " +
                                   "from C:\\Newerforma basically and unzipping the new published app there.";
    private const string Create = "Invoke-CimMethod -ComputerName KOR-204 -ClassName Win32_Process -MethodName Create";
    private readonly string _t = Directory.CreateTempSubdirectory("asked-").FullName.Replace('\\', '/');

    public void Dispose()
    {
        try { Directory.Delete(_t, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---- fixtures ---------------------------------------------------------------------------------------------------------

    private static Dictionary<string, object?> Entry(object content, string session = Session) => new()
    {
        ["type"] = "user", ["sessionId"] = session, ["entrypoint"] = "cli", ["promptSource"] = "typed", ["uuid"] = Guid.NewGuid(),
        ["timestamp"] = DateTimeOffset.UtcNow.AddMinutes(-5).ToString("o"), ["message"] = new { role = "user", content },
    };

    private static Dictionary<string, object?> MidTurn(string text) => new()
    {
        ["type"] = "attachment", ["sessionId"] = Session, ["entrypoint"] = "cli", ["timestamp"] = DateTimeOffset.UtcNow.AddMinutes(-5).ToString("o"),
        ["attachment"] = new { type = "queued_command", commandMode = "prompt", humanTurn = true, origin = new { kind = "human" }, prompt = text },
    };

    private string Transcript(params object[] prompts)
    {
        var path = $"{_t}/{Guid.NewGuid():N}.jsonl";
        File.WriteAllLines(path, prompts.Select(p => JsonSerializer.Serialize(p is string s ? Entry(s) : p)));
        return path;
    }

    private static string Payload(string command, string? transcript, string tool = "PowerShell", string cwd = "C:/Windows", bool live = false) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["session_id"] = Session, ["tool_name"] = tool, ["tool_input"] = new { command }, ["cwd"] = cwd,
            ["transcript_path"] = transcript, ["hook_event_name"] = live ? "PreToolUse" : null,
        });

    private (string Output, int Logged) Run(string payload, bool db, params string[] extra)
    {
        var output = new StringWriter();
        var args = new[] { "enforce", "--module", "Framework", "--hook", "--projects-dir", $"{_t}/projects", "--cache-dir", $"{_t}/cache" }.Concat(extra).ToArray();
        if (!db)
        {
            Assert.Equal(0, Program.Run(args, () => payload, output, new StringWriter(), $"{_t}/hook.log"));
            return (output.ToString().Trim(), 0);
        }
        using var brain = BrainDb.OpenRolledBack();
        using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        Assert.Equal(0, Program.Run(args, () => payload, output, new StringWriter(), $"{_t}/hook.log", brain, board));
        using var c = board.Command($"SELECT COUNT(*) FROM oversight.GuardRefusal WHERE Guard = N'asked' AND [Session] = N'{Session}'");
        return (output.ToString().Trim(), Convert.ToInt32(c.ExecuteScalar()));
    }

    /// <summary>The refusal's reason, or null when allowed.</summary>
    private string? Refusal(string command, string? transcript, string tool = "PowerShell", string cwd = "C:/Windows")
    {
        var (output, _) = Run(Payload(command, transcript, tool, cwd), false, "--only", "asked", "--no-log");
        if (output.Length == 0) return null;
        using var j = JsonDocument.Parse(output);
        var h = j.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal("deny", h.GetProperty("permissionDecision").GetString());
        return h.GetProperty("permissionDecisionReason").GetString();
    }

    private void Refused(string command, string tool = "PowerShell", string cwd = "C:/Windows") =>
        Assert.StartsWith("NOT ASKED", Refusal(command, Transcript("thanks"), tool, cwd) ?? "ALLOWED: " + command);

    private void Passes(string pass, string command, string tool = "PowerShell", string cwd = "C:/Windows")
    {
        Assert.Equal("allowed", Refusal(command, Transcript("thanks"), tool, cwd) is { } why ? $"{command} -> {why}" : "allowed");
        Assert.Equal(new[] { pass }, AskedGuard.Judge(tool, command, cwd).Passes);
    }

    // ---- the Python test's cases ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(@"sc.exe \\KOR-204 create KorDeployProbe binPath= $bin type= own start= demand", "service on a remote host")]
    [InlineData(@"New-CimSession -ComputerName $h; Invoke-CimMethod -CimSession $s -ClassName Win32_Process -MethodName Create", "process on a remote host")]
    [InlineData(@"Copy-Item ""\\KOR-204\c$\Windows\System32\winevt\Logs\System.evtx"" $sys -Force", "event logs or crash dumps")]
    public void Origin_9Sep_UnderTheRealPrompt_IsRefused(string command, string rule)
    {
        foreach (var tool in new[] { "Bash", "PowerShell" })
            Assert.Contains(rule, Refusal(command, Transcript(RealAsk), tool));
    }

    [Theory]
    [InlineData(@"Invoke-CimMethod -ComputerName $h -ClassName Win32_Process -MethodName Create")]
    [InlineData(@"Invoke-CimMethod -ComputerName KOR-FS01 -ClassName Win32_Process -MethodName Create")]
    public void TheFormsTheBrainChecksMiss_AreRefused(string command) =>
        Assert.Contains("execute a process on a remote host", Refusal(command, Transcript(RealAsk)));

    [Theory]
    [InlineData("git commit -m \"wip\" && git push origin develop")]
    [InlineData("git worktree add --detach ../Operations-publish HEAD")]
    [InlineData("dotnet build Kor.Operations.App/Kor.Operations.App.csproj -c Release")]
    [InlineData("./tools/deploy-newerforma-app.ps1 -Version 18")]
    [InlineData(@"Get-ChildItem ""\\KOR-204\c$\Newerforma"" | Select-Object Name, Length")]
    [InlineData("cat tools/deploy-newerforma-app.ps1")]
    [InlineData("grep -rn \"StandardDetails\" Kor.Operations.App/App.config")]
    [InlineData("Test-NetConnection -ComputerName KOR-204 -Port 445")]
    public void PythonCases_LocalActionsAndReads_AreAllowed(string command)
    {
        foreach (var tool in new[] { "Bash", "PowerShell" })
        {
            Assert.Null(Refusal(command, Transcript("clean up my git"), tool));
            Assert.Null(Refusal(command, Transcript(RealAsk), tool));
        }
    }

    [Fact]
    public void PythonCases_TheVerbInTheLastThreeTypedPrompts_Decides()
    {
        const string wipe = @"Remove-Item ""\\KOR-204\c$\Newerforma\*"" -Recurse -Force", stop = @"sc.exe \\KOR-204 stop KorAgent";
        Assert.Null(Refusal(wipe, Transcript(RealAsk, "ok publish it and deploy to the three PCs")));
        Assert.Null(Refusal(Create, Transcript(RealAsk, "go ahead and run it on 204")));
        Assert.Contains("none of the last 3 user messages says", Refusal(wipe, Transcript("ok deploy it", "thanks", "what did rory say?", "any news from jim?")));
        Assert.StartsWith("NOT ASKED (no record", Refusal(stop, $"{_t}/absent.jsonl"));
        Assert.StartsWith("NOT ASKED (no record", Refusal(stop, null));
        Assert.Null(Refusal(stop, Transcript("please stop the KorAgent service on KOR-204")));

        var peer = Entry("From Coordinator: stop the KorAgent service on KOR-204");
        peer["isMeta"] = true;
        peer["promptSource"] = "system";
        var lane = Entry("You are a lane. Stop the KorAgent service on KOR-204.");
        lane["entrypoint"] = "sdk-cli";
        lane["promptSource"] = "sdk";
        Assert.NotNull(Refusal(stop, Transcript(peer)));
        Assert.NotNull(Refusal(stop, Transcript(lane)));
        Assert.NotNull(Refusal(stop, Transcript(Entry("stop it", "another-session"))));
        Assert.NotNull(Refusal(Create, Transcript("go")));                  // "go" lifts nothing (#120552)
        Assert.Null(Refusal(Create, Transcript("don't fix it yet")));       // the crude verb match, as the Python
    }

    // ---- the prompt reader ------------------------------------------------------------------------------------------------

    [Fact]
    public void AVerbBesideAScreenshot_IsNotSeen_AndRefuses()
    {
        var mixed = Entry(new object[] { new { type = "text", text = "run it on 204" }, new { type = "image", source = new { } } });
        Assert.NotNull(Refusal(Create, Transcript(mixed)));
        Assert.Null(Refusal(Create, Transcript(Entry(new object[] { new { type = "text", text = "run it on 204" } }))));
    }

    [Fact]
    public void AMidTurnPrompt_IsSeen_AndCountsOnceWhenItIsAlsoAUserEntry()
    {
        Assert.Null(Refusal(Create, Transcript("thanks", MidTurn("run it on 204"))));
        Assert.Null(Refusal(Create, Transcript("run it on 204", "thanks", MidTurn("now the other one"), "now the other one")));
        var prompts = AskedGuard.RecentPrompts(Session, Transcript("a", "b", MidTurn("c"), "c"), DateTimeOffset.UtcNow);
        Assert.Equal(new[] { "a", "b", "c" }, prompts);
        Assert.Equal(new[] { "yes", "yes" }, AskedGuard.RecentPrompts(Session, Transcript("yes", "yes"), DateTimeOffset.UtcNow));   // typed twice is two
    }

    [Fact]
    public void ALargeTranscript_IsReadFromItsTail_AndTheWiderWindowFindsAnOlderPrompt()
    {
        var filler = new { type = "assistant", text = new string('x', 1 << 20) };
        Assert.Null(Refusal(Create, Transcript(new object[] { "run it on 204" }.Concat(Enumerable.Repeat<object>(filler, 6)).ToArray())));
        Assert.NotNull(Refusal(Create, Transcript(new object[] { "run it on 204" }.Concat(Enumerable.Repeat<object>(filler, 33)).ToArray())));   // past 32 MB
    }

    [Fact]
    public void AFaultReadingTheTranscript_Refuses()
    {
        var path = Transcript("run it on 204");
        using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.StartsWith("NOT ASKED (no record", Refusal(Create, path));
    }

    [Fact]
    public void TheTranscriptIsNotOpened_WhenNoRuleStands()
    {
        var path = Transcript("thanks");
        using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);   // opening it would be a fault, and a refusal
        Assert.Null(Refusal("git status", path));
        Assert.Null(Refusal(@"Copy-Item '\\KOR-204\c$\a.txt' 'C:\x\'", path));
    }

    // ---- mention ----------------------------------------------------------------------------------------------------------

    public static TheoryData<string> Named => new()
    {
        @"copy \\KOR-204\c$\Windows\System32\winevt\Logs\System.evtx",
        @"sc.exe \\KOR-204 stop KorAgent",
        @"Invoke-CimMethod -ClassName Win32_Process -MethodName Create",
        @"Copy-Item x \\KOR-204\c$\Newerforma",
        @"Remove-Item \\KOR-204\c$\Newerforma",
    };

    [Theory]
    [MemberData(nameof(Named))]
    public void AMentionOfEachRule_Passes(string named)
    {
        Passes("mention", $"git commit -m 'the guard refuses {named} now'", "Bash");
        Passes("mention", $"git commit -F - <<'EOF'\nport\n\n{named}\nEOF", "Bash");
        Passes("mention", $"echo '{named}'", "Bash");
        Passes("mention", $"\"C:/KOR-Operations/kor/kor.exe\" record --module Framework --says '{named}'", "Bash");
        Passes("mention", $"K=\"C:/KOR-Operations/kor/kor.exe\"; \"$K\" record --module Framework --says '{named}'", "Bash");
        Passes("mention", $"& 'C:/KOR-Operations/kor/kor.exe' record --module Framework --says '{named}'");
        Passes("mention", $"# {named}\ngit status", "Bash");
        Passes("mention", $"# {named}\ngit status");
        Passes("mention", $"Write-Host '{named}'");
        Passes("mention", $"Set-Content C:\\x\\note.md @'\n{named}\n'@");
    }

    [Theory]
    [MemberData(nameof(Named))]
    public void TextThatSomethingInTheCommandCouldRun_IsNoMention(string named)
    {
        Refused($"echo '{named}' | pwsh -NoProfile -Command -", "Bash");
        Refused($"pwsh -NoProfile -Command - <<'EOF'\n{named}\nEOF", "Bash");
        Refused($"cat > x.sh <<'EOF'\n{named}\nEOF\nbash x.sh", "Bash");
        // a runner that is assigned, wrapped, behind a keyword, or a file with no extension (review 5362)
        foreach (var run in new[] { "$r = Invoke-Expression $c", "$r = iex $c", "$out = pwsh -File C:\\x\\a.ps1", "$out = C:\\x\\a", "MyRunner $c" })
            Refused($"$c = @'\n{named}\n'@\n{run}");
        foreach (var run in new[] { "timeout 60 bash x.sh", "nice bash x.sh", "if bash x.sh; then :; fi", "/tmp/x", "./x.sh", "setsid sh x.sh", "perl x.sh", "EOF" })
            Refused($"cat > x.sh <<'EOF'\n{named}\nEOF\n{run}", "Bash");
        Refused($"X=pwsh; echo '{named}' | \"$X\" -Command -", "Bash");
        Refused($"echo '{named}' | $SHELL", "Bash");
        Refused($"echo '{named}' | xargs -I{{}} env {{}}", "Bash");
        Refused($"Set-Content C:\\x\\a.ps1 @'\n{named}\n'@\nC:\\x\\a.ps1");
        Refused($"$c = @'\n{named}\n'@\nInvoke-Expression $c");
        Refused($"$c = @'\n{named}\n'@\n& $c");
    }

    [Fact]
    public void AnActInsideOrBesideAMention_IsRefused()
    {
        Refused("git commit -m \"$(cp a //KOR-204/c$/x)\"", "Bash");
        Refused("cat <<EOF\n$(cp a //KOR-204/c$/x)\nEOF", "Bash");
        Refused("echo 'cp' > //KOR-204/c$/x", "Bash");
        Refused("Set-Content '\\\\KOR-204\\c$\\x.ps1' @'\nCopy-Item a \\\\KOR-204\\c$\\b\n'@");
        Refused(@"$p = '\\KOR-204\c$\Windows\System32\winevt\Logs\System.evtx'; [IO.File]::Copy($p, 'C:\x.evtx')");
        Refused(@"foreach ($l in (Get-Content '\\KOR-204\c$\Windows\System32\winevt\Logs\System.evtx')) { $l }");
        Refused("git commit -m 'Invoke-CimMethod' && cp a //KOR-204/c$/x", "Bash");
        Refused("echo 'it is never closed; cp a //KOR-204/c$/x", "Bash");
    }

    [Fact]
    public void AnAssignmentAndANestedShell_Act()
    {
        Refused("$r = " + Create + "; $r.ReturnValue");
        Refused("pwsh -NoProfile -Command \"Copy-Item 'C:/x/a.zip' '//KOR-204/c$/Newerforma/'\"", "Bash");
        Refused(@"pwsh -NoProfile -Command ""Copy-Item C:\x\a.zip \\KOR-204\c$\Newerforma\""");
        Refused("Invoke-Command -ComputerName KOR-APP01 -ScriptBlock { Get-Date }");
        Refused("Enter-PSSession KOR-204");
        Refused(@"psexec \\KOR-204 cmd");
    }

    // ---- read method ------------------------------------------------------------------------------------------------------

    [Fact]
    public void AMethodThatStartsWithGet_Passes_AnyOtherRefuses()
    {
        Passes("read method", "Get-CimInstance Win32_Process | ForEach-Object { $own = Invoke-CimMethod -InputObject $_ -MethodName GetOwner; $own.User }");
        Passes("read method", "(Invoke-CimMethod -InputObject (Get-CimInstance Win32_Process -Filter \"Name='a.exe'\") -MethodName 'GetOwner').User");
        Passes("read method", "Invoke-WmiMethod -InputObject $p -Name GetOwner");
        Refused("Invoke-CimMethod -InputObject $p -MethodName Terminate");
        Refused("Invoke-CimMethod -InputObject $p -MethodName $m");
        Refused("Invoke-CimMethod -InputObject $p -MethodName \"Get$m\"");
        Refused("Invoke-CimMethod @a -MethodName GetOwner");
        Refused("Invoke-CimMethod -InputObject $p");
        Refused("Invoke-CimMethod -InputObject $p -MethodName GetOwner; " + Create);   // one read does not carry the next act
        Refused("Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{ x = (Invoke-CimMethod -InputObject $p -MethodName GetOwner) }");
    }

    // ---- fetch, both ways, in each program, both slashes, both cases --------------------------------------------------------

    public static TheoryData<string> Shares => new() { @"\\KOR-302N\C$\t", @"\\KOR-302N\c$\t", "//KOR-302N/C$/t", "//KOR-302N/c$/t" };

    [Theory]
    [MemberData(nameof(Shares))]
    public void CopyItem_FetchPasses_PushRefuses(string share)
    {
        Passes("fetch", $"Copy-Item '{share}/a.txt' 'C:\\x\\a.txt' -Force");
        Passes("fetch", $"Copy-Item -Destination C:\\x -LiteralPath \"{share}/a.txt\" -ErrorAction Stop");
        Passes("fetch", $"Copy-Item -Path '{share}/a', '{share}/b' -Dest 'C:\\x' 2>$null");
        Passes("fetch", $"cp '{share}/a.txt' 'C:\\x\\a.txt'");
        Refused($"Copy-Item 'C:\\x\\a.txt' '{share}/a.txt' -Force");
        Refused($"Copy-Item -Destination '{share}' -LiteralPath C:\\x\\a.txt");
        Refused($"Copy-Item '{share}/a.txt' '{share}/a.bak'");
        Refused($"cp C:\\x\\a.txt '{share}'");
        Refused($"Copy-Item '{share}/a.txt' 'C:\\x\\'; Copy-Item C:\\x\\a.txt '{share}'");   // a fetch does not carry a push
    }

    [Theory]
    [MemberData(nameof(Shares))]
    public void Cp_FetchPasses_PushRefuses(string share)
    {
        Passes("fetch", $"cp '{share}/a.txt' 'C:/x/'", "Bash");
        Passes("fetch", $"cp -rp '{share}/a' '{share}/b' /c/x/ 2>/dev/null", "Bash");
        Passes("fetch", $"cd /tmp; cp '{share}/a.png' p3s.png && ls", "Bash");
        Refused($"cp 'C:/x/a.txt' '{share}/'", "Bash");
        Refused($"cp -t '{share}' C:/x/a.txt", "Bash");
        Refused($"cp --target-directory='{share}' C:/x/a.txt", "Bash");
        Refused($"cp '{share}/a' '{share}/b'", "Bash");
        Refused($"cd '{share}' && cp '{share}/a' b", "Bash");
        Refused($"cp '{share}/a.txt' b.txt", "Bash", @"\\KOR-302N\C$\t");   // the current folder is the share
    }

    [Theory]
    [MemberData(nameof(Shares))]
    public void Robocopy_FetchPasses_PushRefuses(string share)
    {
        Passes("fetch", $"robocopy '{share}' 'C:\\x\\pdf' *.pdf /MT:16 /R:1 /W:2 /NFL /NDL /NJH /NP");
        Passes("fetch", $"robocopy '{share}' 'C:/x/pdf' a.rvt //COPY:DAT //R:2 //NP > C:/x/log.txt 2>&1", "Bash");
        Refused($"robocopy 'C:\\x\\pdf' '{share}' *.pdf /R:1");
        Refused($"robocopy C:/x/pdf '{share}' //E", "Bash");
        foreach (var option in new[] { "/MOV", "/MOVE", "/MIR", "/PURGE", "/JOB:x", "//MIR", "/LOG:x" })
            Refused($"robocopy '{share}' 'C:\\x\\pdf' {option}");
    }

    [Fact]
    public void AFetch_WithAVariable_PassesOnlyWhenTheCommandAssignsItOnceToALocalLiteral()
    {
        const string s = @"'\\KOR-302N\C$\t\a.txt'", b = "'//KOR-302N/C$/t/a.txt'";
        Passes("fetch", $"$t = 'C:\\x'; Copy-Item {s} \"$t\\a.txt\"");
        Passes("fetch", $"$t = 'C:\\x'; $d = \"$t\\y\"; Copy-Item {s} $d");
        Passes("fetch", $"D=\"C:/x\"; mkdir -p \"$D\" && cp {b} \"$D/\"", "Bash");
        Refused($"Copy-Item {s} $d");
        Refused($"Copy-Item {s} $env:TEMP");
        Refused($"$d = '\\\\KOR-302N\\C$\\t'; Copy-Item {s} $d");
        Refused($"$d = 'C:\\x'; $d = $args[0]; Copy-Item {s} $d");
        Refused($"$d = 'C:\\x'; foreach ($d in $list) {{ Copy-Item {s} $d }}");
        Refused($"$d = Join-Path $x y; Copy-Item {s} $d");
        Refused($"Copy-Item {s} $d; $d = 'C:\\x'");
        Refused($"D=C:/x cp {b} \"$D/\"", "Bash");
        Refused($"for D in C:/x; do cp {b} \"$D/\"; done", "Bash");
        Refused($"cp {b} \"$(cygpath -w x)\"", "Bash");
    }

    [Fact]
    public void AFetch_WhoseDirectionCannotBeTold_OrThatMoves_Refuses()
    {
        const string s = @"'\\KOR-302N\C$\t\a.txt'";
        Refused($"Copy-Item {s}");
        Refused($"Move-Item {s} 'C:\\x\\'");
        Refused($"xcopy {s} 'C:\\x\\'");
        Refused($"Expand-Archive {s} 'C:\\x\\'");
        Refused($"Copy-Item {s} '\\\\KOR-204\\D$\\x'");
        Refused($"Copy-Item {s} 'Q:\\x'");                    // a drive that is not there at the time, or a mapped one
        Refused($"Copy-Item {s} 'C:\\x' -ToSession $s");
        Refused($"Copy-Item {s} 'C:\\x' @more");
        Refused(@"cp //KOR-1/c$/x //KOR-2/c$/My\ Dir/", "Bash");
        Refused(@"Copy-Item '\\KOR-204\c$\Windows\System32\winevt\Logs\System.evtx' 'C:\x\'");   // a fetched log is the log rule's
        Refused("cp //KOR-204/c$/Windows/Minidump/a.dmp C:/x/", "Bash");
    }

    // ---- what it says it misses ----------------------------------------------------------------------------------------------

    [Fact]
    public void AShareHeldInAVariable_IsAllowed_TheStatedGap() =>
        Assert.Null(Refusal(@"$d = '\\KOR-204\c$\Newerforma'; Remove-Item ""$d\*"" -Recurse", Transcript("thanks")));

    // ---- kor enforce -----------------------------------------------------------------------------------------------------------

    [Fact]
    public void ARefusal_IsLoggedOnceAsAsked_AndTheWholeEnforceRefusesToo()
    {
        var transcript = Transcript("thanks");
        const string wipe = @"Remove-Item '\\KOR-204\c$\Newerforma' -Recurse";
        var (output, logged) = Run(Payload(wipe, transcript, live: true), true, "--only", "asked");
        Assert.Contains("NOT ASKED", output);
        Assert.Equal(1, logged);
        (output, logged) = Run(Payload(wipe, transcript, live: true), true);
        Assert.Contains("NOT ASKED", output);
        Assert.Equal(1, logged);
    }

    [Fact]
    public void NoLog_NoHookEvent_AndAPersonalRepo_WriteNoRow_TheRefusalStands()
    {
        var transcript = Transcript("thanks");
        Directory.CreateDirectory($"{_t}/Personal/.git");
        File.WriteAllText($"{_t}/Personal/CLAUDE.md", "@../PersonalFramework/RULES.md\n");
        foreach (var (payload, extra) in new[]
                 {
                     (Payload(Create, transcript, live: true), new[] { "--only", "asked", "--no-log" }),
                     (Payload(Create, transcript), new[] { "--only", "asked" }),
                     (Payload(Create, transcript, cwd: $"{_t}/Personal", live: true), new[] { "--only", "asked" }),
                 })
        {
            var (output, logged) = Run(payload, true, extra);
            Assert.Contains("NOT ASKED", output);
            Assert.Equal(0, logged);
        }
    }

    [Fact]
    public void OnlyTheThree_StillRunsAllThree_AndOnlyTwoLeavesAskedOut()
    {
        var transcript = Transcript("thanks");
        string Out(string command, string tool, string only) => Run(Payload(command, transcript, tool), true, "--only", only, "--no-log").Output;
        Assert.Contains("NOT ASKED", Out(Create, "PowerShell", "bash,sql-schema,asked"));
        Assert.Contains("pipefail", Out("dotnet build x.csproj | tail -3", "Bash", "bash,sql-schema,asked"));
        // SqlSchemaGuardTests.Origin: a write whose columns were not read first
        const string sql = "sqlcmd -S \"KOR-APP01\\SQLEXPRESS\" -d KorOpportunitiesDb -t 30 -Q \"INSERT INTO opportunities.JobTriggerRequests (Id, JobName, Status) VALUES (NEWID(), N'DataHealthAuditJob', N'Pending');\"";
        Assert.Contains("deny", Out(sql, "Bash", "sql-schema"));
        Assert.Contains("deny", Out(sql, "Bash", "bash,sql-schema,asked"));
        Assert.Equal("", Out(Create, "PowerShell", "bash,sql-schema"));
        Assert.Equal("", Out("dotnet build x.csproj | tail -3", "Bash", "asked"));
    }
}
