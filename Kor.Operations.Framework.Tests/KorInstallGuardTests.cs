using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): <see cref="KorInstallGuard"/> on temporary git repos made here, never a real checkout; no
/// command is run, each is text for the guard.
/// COVERS: the two origins (an installed commit missing from HEAD's history, as release/v38-sd-publishers on 14 Dec; an unpushed
/// commit, as 10 Nov #132295); modified and untracked built files; each unread case, the time limit and a fault after recognition
/// refuse; a pushed, clean, newer or equal checkout installs; a git verb before the install in the same command; each way of
/// installing; each text-only form; no git without an install; the kor enforce wiring, its log row, --no-log and no hook_event_name.
/// DOES NOT COVER: the real install-kor.ps1 or the installed kor.exe under the real settings; a stale origin/develop ref.
/// Same-class fault it would miss: install-kor.ps1 changed to publish something other than the folder above its own.
/// </summary>
[Collection(LiveDb.Name)]
public sealed class KorInstallGuardTests : IDisposable
{
    private const string Session = "zz-test-kor-install";
    private const string Name = "install-" + "kor.ps1";
    private const string Kor = @"C:\KOR-Operations\kor";
    private readonly string _t = Directory.CreateTempSubdirectory("korinstall-").FullName.Replace('\\', '/');
    private readonly string _repo, _base, _tip;

    public KorInstallGuardTests()
    {
        _repo = $"{_t}/My Repo";
        foreach (var d in new[] { "tools", "Kor.Operations.Framework.Cli", "Kor.Operations.Framework", "Other" }) Directory.CreateDirectory($"{_repo}/{d}");
        File.WriteAllText($"{_repo}/tools/{Name}", "$dest = 'C:\\KOR-Operations\\kor'\nCopy-Item x $dest\n");
        File.WriteAllText($"{_repo}/Kor.Operations.Framework.Cli/Kor.Operations.Framework.Cli.csproj",
            "<Project><ItemGroup><ProjectReference Include=\"..\\Kor.Operations.Framework\\Kor.Operations.Framework.csproj\" /></ItemGroup></Project>");
        File.WriteAllText($"{_repo}/Kor.Operations.Framework/Kor.Operations.Framework.csproj", "<Project />");
        File.WriteAllText($"{_repo}/.gitignore", "obj/\n");
        Run("init", "-q");
        _base = Commit("base");
        _tip = Commit("tip");
        Develop(_tip);
    }

    public void Dispose()
    {
        foreach (var f in Directory.EnumerateFiles(_t, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        try { Directory.Delete(_t, true); } catch (IOException) { }
    }

    private string Run(params string[] args)
    {
        var r = Git.Exec(_repo, TimeSpan.FromSeconds(30), args);
        Assert.True(r.Ok, string.Join(' ', args) + ": " + r.Stderr);
        return r.Stdout!.Trim();
    }

    private string Commit(string text)
    {
        File.WriteAllText($"{_repo}/Kor.Operations.Framework/A.cs", "// " + text);
        Run("add", "-A");
        Run("-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "core.hooksPath=none", "commit", "-q", "-m", text);
        return Run("rev-parse", "HEAD");
    }

    private void Develop(string sha) => Run("update-ref", KorInstallGuard.Develop, sha);
    private string Script => $"{_repo}/tools/{Name}";
    private KorInstallGuard.Refusal? Pwsh(string command, string? installed = null) => Decide("PowerShell", command, installed);
    private KorInstallGuard.Refusal? Bash(string command, string? installed = null) => Decide("Bash", command, installed);
    private KorInstallGuard.Refusal? Decide(string tool, string command, string? installed = null) =>
        KorInstallGuard.Decide(tool, command, _t, installed ?? "kor 1.0.0+" + _base, TimeSpan.FromSeconds(30));
    private string? Rule(string? installed = null) => Pwsh($"& '{Script}'", installed)?.Rule;

    // ---- the conditions ------------------------------------------------------------------------------------------------------

    [Fact]
    public void Origin_ReleaseBranch_TheInstalledCommitIsNotInItsHistory_IsRefused()
    {
        Run("checkout", "-q", "--detach", _base);   // on develop, clean, and behind what is installed
        Assert.Equal("older than the installed kor", Rule(_tip));
    }

    [Fact]
    public void Origin_AnUnpushedCommit_IsRefused_AndPushedIsAllowed()
    {
        var local = Commit("local");
        Assert.Equal("not on origin/develop", Rule());
        Develop(local);
        Assert.Null(Rule());
    }

    [Fact]
    public void PushedCleanAndNewer_OrTheSameCommitAgain_OrBehindDevelop_IsAllowed()
    {
        Assert.Null(Rule());
        Assert.Null(Rule(_tip));
        Assert.Null(Rule("1.0.0+" + _tip));
        Run("checkout", "-q", "--detach", _base);
        Assert.Null(Rule(_base));
    }

    [Fact]
    public void AModifiedTrackedFile_IsRefused()
    {
        File.AppendAllText($"{_repo}/.gitignore", "bin/\n");
        Assert.Equal("modified files", Rule());
        Run("add", "-A");   // staged is modified too
        Assert.Equal("modified files", Rule());
    }

    [Theory]
    [InlineData("Kor.Operations.Framework.Cli/New.cs", true)]
    [InlineData("Kor.Operations.Framework/Deep/New.cs", true)]   // reached through the ProjectReference
    [InlineData("Directory.Build.targets", true)]
    [InlineData("Other/New.cs", false)]
    [InlineData("notes.txt", false)]
    [InlineData("Kor.Operations.Framework/obj/New.cs", false)]   // ignored
    public void AnUntrackedFile_IsRefusedOnlyWhereItIsBuilt(string file, bool refused)
    {
        Directory.CreateDirectory(Path.GetDirectoryName($"{_repo}/{file}")!);
        File.WriteAllText($"{_repo}/{file}", "x");
        Assert.Equal(refused ? "untracked files" : null, Rule());
    }

    /// <summary>An installed kor with no commit in its version (30 Nov, #144563) must not lock every install out.</summary>
    [Fact]
    public void AnUnstampedKor_IsReplacedOnlyFromTheTipOfDevelop_Clean()
    {
        const string unstamped = "kor 1.0.0";
        Assert.Null(Rule(unstamped));
        foreach (var malformed in new[] { "kor 1.0.0+" + _tip[..8], "1.0.0+" + _tip + ".dirty", "1.0.0+", "" }) Assert.Equal("unread", Rule(malformed));   // a stamp, unreadable
        Run("checkout", "-q", "--detach", _base);                                        // on develop, behind its tip
        Assert.Equal("unread", Rule(unstamped));
        Assert.Contains("exactly origin/develop", Pwsh($"& '{Script}'", unstamped)?.Why);
        Run("checkout", "-q", "--detach", _tip);
        File.AppendAllText($"{_repo}/.gitignore", "bin/\n");
        Assert.Equal("modified files", Rule(unstamped));
        Run("checkout", "-q", "--", ".");
        File.WriteAllText($"{_repo}/Kor.Operations.Framework/New.cs", "x");
        Assert.Equal("untracked files", Rule(unstamped));
        File.Delete($"{_repo}/Kor.Operations.Framework/New.cs");
        Commit("local");                                                                 // ahead of it, unpushed
        Assert.Equal("not on origin/develop", Rule(unstamped));
    }

    [Fact]
    public void WhatCannotBeRead_IsRefused()
    {
        Assert.Equal("unread", Rule(new string('a', 40)));                              // a commit this repo does not hold
        Assert.Equal("unread", Pwsh($"& '{_t}/nowhere/tools/{Name}'")?.Rule);           // no such script
        Directory.CreateDirectory($"{_t}/plain/tools");
        File.WriteAllText($"{_t}/plain/tools/{Name}", "");
        Assert.Equal("unread", Pwsh($"& '{_t}/plain/tools/{Name}'")?.Rule);             // no repo
        Directory.CreateDirectory($"{_repo}/Other/tools");
        File.Copy(Script, $"{_repo}/Other/tools/{Name}");
        Assert.Equal("unread", Pwsh($"& '{_repo}/Other/tools/{Name}'")?.Rule);          // a folder inside a repo
        Assert.Equal("unread", KorInstallGuard.Decide("PowerShell", $"& '{Script}'", _t, _base, TimeSpan.Zero)?.Rule);
        Run("update-ref", "-d", KorInstallGuard.Develop);
        Assert.Equal("unread", Rule());                                                  // no origin/develop
    }

    [Fact]
    public void AFaultOrAnOverrunOnceAnInstallIsRecognised_Refuses()
    {
        try
        {
            Git.TestRunner.Value = (_, _, _) => throw new InvalidOperationException("planted");
            Assert.Equal("unread", Rule());
            Git.TestRunner.Value = (_, _, args) => args.Contains("status") ? new Git.Result(null, null, true) : null;
            Assert.Contains("ran out of time", Pwsh($"& '{Script}'")?.Why);
            Git.TestRunner.Value = (_, _, _) => { Thread.Sleep(3000); return null; };
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Assert.Equal("unread", KorInstallGuard.Decide("PowerShell", $"& '{Script}'", _t, _base, TimeSpan.FromMilliseconds(200))?.Rule);
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2.5), clock.Elapsed.ToString());   // one limit for all the reads
        }
        finally { Git.TestRunner.Value = null; }
    }

    [Theory]
    [InlineData("checkout develop", true)]
    [InlineData("switch develop", true)]
    [InlineData("reset --hard origin/develop", true)]
    [InlineData("pull", true)]
    [InlineData("merge --ff-only origin/develop", true)]
    [InlineData("rebase origin/develop", true)]
    [InlineData("cherry-pick abc", true)]
    [InlineData("stash", true)]
    [InlineData("restore .", true)]
    [InlineData("apply x.patch", true)]
    [InlineData("am x.mbox", true)]
    [InlineData("commit -m x", true)]
    [InlineData("fetch origin", false)]
    [InlineData("status --short", false)]
    [InlineData("rev-parse --short HEAD", false)]
    public void AGitVerbThatMovesTheCheckout_BeforeTheInstall_IsRefused(string verb, bool refused)
    {
        var rule = refused ? "git verb in the same command" : null;
        Assert.Equal(rule, Pwsh($"$O = '{_repo}'; git -C $O {verb} 2>&1 | Select-Object -Last 1; & \"$O/tools/{Name}\"")?.Rule);
        Assert.Equal(rule, Bash($"cd '{_repo}' && git {verb} && pwsh -File tools/{Name}")?.Rule);
        Assert.Null(Pwsh($"& '{Script}'; git -C '{_repo}' {verb}"));   // after it: what was installed is already read
    }

    // ---- the ways of installing ------------------------------------------------------------------------------------------------

    /// <summary>Each way, seen: refused while HEAD is unpushed. {R} is the checkout.</summary>
    public static TheoryData<string, string> Ways() => new()
    {
        { "PowerShell", "& '{R}/tools/" + Name + "'" },
        { "PowerShell", "& \"{R}\\tools\\" + Name + "\" 2>&1 | Select-Object -Last 4; & C:\\KOR-Operations\\kor\\kor.exe --version" },
        { "PowerShell", ". '{R}/tools/" + Name + "'" },
        { "PowerShell", "Set-Location '{R}'; & .\\tools\\" + Name },
        { "PowerShell", "Set-Location '{R}'; .\\tools\\" + Name + " *> out.txt" },
        { "PowerShell", "Push-Location '{R}/tools'; & ./" + Name + "; Pop-Location" },
        { "PowerShell", "cd '{R}'; & pwsh -NoProfile -File tools\\" + Name + " 2>&1 | Select-Object -Last 2" },
        { "PowerShell", "pwsh -NoProfile -ExecutionPolicy Bypass -File '{R}/tools/" + Name + "'" },
        { "PowerShell", "pwsh -WorkingDirectory '{R}' -File tools/" + Name },
        { "PowerShell", "powershell.exe '{R}/tools/" + Name + "'" },
        { "PowerShell", "$out = pwsh -File '{R}/tools/" + Name + "'" },
        { "PowerShell", "$O = '{R}'; & \"$O\\tools\\" + Name + "\"" },
        { "PowerShell", "$s = '{R}/tools/" + Name + "'; & $s" },
        { "PowerShell", "$s = '{R}/tools/" + Name + "'; pwsh -File $s" },
        { "PowerShell", "$s = Join-Path $root 'tools\\" + Name + "'; & $s" },
        { "PowerShell", "& (Join-Path $root 'tools\\" + Name + "')" },
        { "PowerShell", "foreach ($r in 'a','b') { & \"$r\\tools\\" + Name + "\" }" },
        { "PowerShell", "if (Test-Path '{R}') { & '{R}/tools/" + Name + "' }" },
        { "PowerShell", "Start-Process pwsh -ArgumentList '-NoProfile','-File','{R}/tools/" + Name + "' -Wait" },
        { "Bash", "cd '{R}' && pwsh -NoProfile -File tools/" + Name + " > out.txt 2>&1; echo rc=$?" },
        { "Bash", "R='{R}'; pwsh -File \"$R/tools/" + Name + "\"" },
        { "Bash", "pwsh -NoProfile -Command '& \"{R}/tools/" + Name + "\" 2>&1 | Select-Object -Last 2'" },
        { "Bash", "timeout 300 pwsh -NoProfile -File '{R}/tools/" + Name + "'" },
        { "Bash", "pwsh -NoProfile -Command \"& '{R}/tools/" + Name + "'\" 2>&1 | tail -3" },
        { "Bash", "pwsh -Command \"cd '{R}'; ./tools/" + Name + "\" > out.txt" },
        { "Bash", "pwsh -Command \"\\$O = '{R}'; & \\\"\\$O/tools/" + Name + "\\\"\" 2>&1" },
        { "Bash", "bash -lc \"cd '{R}' && pwsh -File tools/" + Name + "\" 2>&1" },
        { "Bash", "bash -euo pipefail -c \"pwsh -File '{R}/tools/" + Name + "' | tail -3\" 2>&1" },
        { "PowerShell", "cmd /c \"pwsh -File \"\"{R}/tools/" + Name + "\"\"\" 2>&1" },
        { "Bash", "pwsh -File \"$(git rev-parse --show-toplevel)/tools/" + Name + "\"" },
        { "Bash", "S=\"$(git rev-parse --show-toplevel)/tools/" + Name + "\"; pwsh -File \"$S\"" },
        { "PowerShell", "dotnet publish '{R}/Kor.Operations.Framework.Cli/Kor.Operations.Framework.Cli.csproj' -c Release -o " + Kor },
        { "PowerShell", "$dest = '" + Kor + "'; dotnet publish '{R}/Kor.Operations.Framework.Cli' --output $dest" },
        { "Bash", "cd '{R}/Kor.Operations.Framework.Cli' && dotnet publish -c Release -p:PublishDir=C:/KOR-Operations/kor/" },
        { "Bash", "cd '{R}/Kor.Operations.Framework.Cli' && dotnet publish -p Configuration=Release -p PublishDir=C:/KOR-Operations/kor/" },
    };

    [Theory]
    [MemberData(nameof(Ways))]
    public void EachWayOfRunningIt_IsSeen(string tool, string command)
    {
        command = command.Replace("{R}", _repo);
        Commit("local");
        Assert.NotNull(Decide(tool, command));
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public void EachWay_OfAGoodCheckout_IsAllowed_UnlessItsPathIsUnread(string tool, string command)
    {
        var unread = command.Contains("$root") || command.Contains("$r\\") || command.Contains("rev-parse");
        Assert.Equal(unread ? "unread" : null, Decide(tool, command.Replace("{R}", _repo))?.Rule);
    }

    [Theory]
    [InlineData("PowerShell", "Copy-Item stage\\* C:\\KOR-Operations\\kor -Recurse -Force")]
    [InlineData("PowerShell", "Copy-Item -Path kor.dll -Destination \"C:\\KOR-Operations\\kor\\kor.dll\"")]
    [InlineData("PowerShell", "$d = 'C:\\KOR-Operations\\kor'; Copy-Item kor.dll $d")]
    [InlineData("PowerShell", "$d = Join-Path 'C:\\KOR-Operations\\kor' $f; Move-Item kor.dll $d")]
    [InlineData("PowerShell", "robocopy C:\\stage C:\\KOR-Operations\\kor /MIR")]
    [InlineData("PowerShell", "Copy-Item stage\\* C:\\KOR-Operations\\kor -Recurse -ErrorAction Stop")]
    [InlineData("PowerShell", "Copy-Item -ErrorAction Stop -Path stage\\kor.dll C:\\KOR-Operations\\kor")]
    [InlineData("PowerShell", "Copy-Item kor.dll -Dest:C:\\KOR-Operations\\kor")]
    [InlineData("PowerShell", "Copy-Item a.dll, b.dll C:\\KOR-Operations\\kor")]
    [InlineData("PowerShell", "Copy-Item -Path a.dll, b.dll C:\\KOR-Operations\\kor")]
    [InlineData("PowerShell", "Copy-Item -Force:$true kor.dll C:\\KOR-Operations\\kor")]
    [InlineData("Bash", "cp --target-directory=/c/KOR-Operations/kor stage/kor.dll")]
    [InlineData("Bash", "pwsh -Command \"Copy-Item kor.dll 'C:/KOR-Operations/kor'\" 2>&1")]
    [InlineData("PowerShell", "Move-Item kor.exe c:\\kor-operations\\KOR\\kor.exe")]
    [InlineData("PowerShell", "Rename-Item C:\\KOR-Operations\\kor\\kor.exe.old-1 kor.exe")]
    [InlineData("Bash", "cp -r stage/. /c/KOR-Operations/kor/")]
    [InlineData("Bash", "cd /c/KOR-Operations/kor && cp /c/stage/kor.dll .")]
    [InlineData("Bash", "mv stage/kor.exe C:/KOR-Operations/kor/kor.exe")]
    public void ACopyIntoTheKorFolder_IsRefusedOutright(string tool, string command) =>
        Assert.Equal("copy into the kor folder", Decide(tool, command)?.Rule);

    [Fact]
    public void AnotherProjectPublishedIntoTheKorFolder_IsRefused()
    {
        Assert.Equal("another project", Pwsh($"dotnet publish '{_repo}/Other/Other.csproj' -o {Kor}")?.Rule);
        Assert.Equal("another project", Pwsh($"Set-Location '{_repo}/Kor.Operations.Framework.Cli'; dotnet publish -c Release ../Other/Other.csproj -o {Kor}")?.Rule);
    }

    // ---- text that only names it -------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Bash", "cat '{R}/tools/" + Name + "'")]
    [InlineData("Bash", "cat \"$(git rev-parse --show-toplevel)/tools/" + Name + "\"")]
    [InlineData("Bash", "cd '{R}' && grep -n dest tools/" + Name + " | head -3")]
    [InlineData("Bash", "git commit -m 'run tools/" + Name + " after the push' -- tools/" + Name)]
    [InlineData("Bash", "git log --oneline -- tools/" + Name)]
    [InlineData("Bash", "echo 'pwsh -File tools/" + Name + "'")]
    [InlineData("Bash", "cat > note.md <<'EOF2'\npwsh -File {R}/tools/" + Name + "\ncp x C:/KOR-Operations/kor\nEOF2")]
    [InlineData("Bash", "sed -i 's/a/b/' tools/" + Name)]
    [InlineData("Bash", "C:/KOR-Operations/kor/kor.exe record --says 'pwsh tools/" + Name + " ran; cp x C:/KOR-Operations/kor'")]
    [InlineData("Bash", "pwsh -File check.ps1 tools/" + Name)]
    [InlineData("Bash", "cp C:/KOR-Operations/kor/kor.exe /c/backup/")]
    [InlineData("Bash", "pwsh -Command \"Get-Content '{R}/tools/" + Name + "'\" 2>&1 | head -3")]
    [InlineData("PowerShell", "Copy-Item C:\\KOR-Operations\\kor\\kor.dll C:\\backup -ErrorAction Stop")]
    [InlineData("Bash", "cp C:/KOR-Operations/kor/a.dll C:/KOR-Operations/kor/b.dll /c/backup/")]
    [InlineData("Bash", "cp x C:/KOR-Operations/cli/ && cp x C:/KOR-Operations/kor-old/")]
    [InlineData("PowerShell", "Get-Content '{R}/tools/" + Name + "'")]
    [InlineData("PowerShell", "$s = '{R}/tools/" + Name + "'; Test-Path $s; $s; Get-Content $s")]
    [InlineData("PowerShell", "Test-Path (Join-Path $root 'tools\\" + Name + "')")]
    [InlineData("PowerShell", "Test-Path ('{R}/tools/" + Name + "')")]
    [InlineData("PowerShell", "\"{R}/tools/" + Name + "\" | Out-File list.txt")]
    [InlineData("PowerShell", "& C:\\KOR-Operations\\kor\\kor.exe --version")]
    [InlineData("PowerShell", "dotnet publish '{R}/Kor.Operations.Framework.Cli' -o C:\\stage")]
    [InlineData("PowerShell", "dotnet build '{R}/Kor.Operations.Framework.Cli' -c Release")]
    public void TextThatOnlyNamesIt_IsAllowed_AndRunsNoGit(string tool, string command)
    {
        Commit("local");   // an install here would be refused
        try
        {
            Git.TestRunner.Value = (_, _, args) => throw new InvalidOperationException("git ran: " + string.Join(' ', args));
            Assert.Null(Decide(tool, command.Replace("{R}", _repo)));
        }
        finally { Git.TestRunner.Value = null; }
    }

    [Fact]
    public void OtherTools_AreNotJudged() => Assert.Null(Decide("Write", $"& '{Script}'"));

    // ---- through kor enforce -----------------------------------------------------------------------------------------------------

    private (string Output, int Logged) Enforce(string command, bool live, params string[] extra)
    {
        using var db = BrainDb.OpenRolledBack();
        using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["hook_event_name"] = live ? "PreToolUse" : null, ["session_id"] = Session, ["cwd"] = _t, ["tool_name"] = "PowerShell", ["tool_input"] = new { command },
        });
        var output = new StringWriter();
        var args = new[] { "enforce", "--module", "Framework", "--hook", "--cache-dir", $"{_t}/cache", "--installed-sha", _base }.Concat(extra).ToArray();
        Assert.Equal(0, Program.Run(args, () => payload, output, new StringWriter(), $"{_t}/hook.log", db, board));
        using var c = board.Command($"SELECT COUNT(*) FROM oversight.GuardRefusal WHERE Guard = N'kor-install' AND [Session] = N'{Session}'");
        return (output.ToString().Trim(), Convert.ToInt32(c.ExecuteScalar()));
    }

    [Fact]
    public void ThroughTheHook_ItDeniesAndLogsOnce_AloneAndWithEveryGuard_AndAllowsAGoodInstall()
    {
        var good = Enforce($"& '{Script}'", true, "--only", "kor-install");
        Assert.True(good.Output.Length == 0, good.Output);
        Assert.Equal(0, good.Logged);
        Commit("local");
        foreach (var extra in new[] { new[] { "--only", "kor-install" }, Array.Empty<string>() })
        {
            var (output, logged) = Enforce($"& '{Script}'", true, extra);
            using var j = JsonDocument.Parse(output);
            var said = j.RootElement.GetProperty("hookSpecificOutput");
            Assert.Equal("deny", said.GetProperty("permissionDecision").GetString());
            Assert.Contains("not on origin/develop", said.GetProperty("permissionDecisionReason").GetString());
            Assert.Contains("clean worktree at origin/develop", said.GetProperty("permissionDecisionReason").GetString());
            Assert.Equal(1, logged);
        }
        Assert.Equal(0, Enforce($"& '{Script}'", true, "--only", "kor-install", "--no-log").Logged);
        var (stands, none) = Enforce($"& '{Script}'", false, "--only", "kor-install");
        Assert.Contains("deny", stands);
        Assert.Equal(0, none);
    }
}
