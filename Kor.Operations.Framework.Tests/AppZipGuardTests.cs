using System.Text.Json.Nodes;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Board row 1215: the app zip is Ian's call (record #132590). Decide: the build and send forms seen in real transcripts
/// (deploy-newerforma-app.ps1 -StageOnly / -SkipPublish, pwsh -File, a Copy-Item of V&lt;N&gt;.zip to the share) refuse,
/// each with its version; near-misses (reading the share, a provenance file, other zips, other publish scripts, mentions)
/// pass. Approved: Ian's typed IAN-APPROVED-APP-ZIP V&lt;N&gt; lifts THAT version only, through ApprovalStore on an
/// uncommittable BrainDb (the DrafterPythonApprovalTests pattern).
/// DOES NOT COVER: a zip sent by a program the session runs (python shutil.copy in a heredoc). Same-class miss: the share
/// path in a variable ($new) - see <see cref="AShareHeldInAVariablePassesKnownMiss"/>.
/// </summary>
public sealed class AppZipGuardTests
{
    private const string Share = @"\\KOR-FS01\Library\11 IT\_Applications\Newerforma\New";

    [Theory]
    // real: session 148862fb L7531 (stage) and L8877 (ship), V31, 11 Nov
    [InlineData("PowerShell", "Set-Location 'C:\\VIsual Studio Projects\\Operations'; & '.\\tools\\deploy-newerforma-app.ps1' -Version 31 -StageOnly 2>&1 | Out-String -Width 200", 31)]
    [InlineData("PowerShell", "$out = & '.\\tools\\deploy-newerforma-app.ps1' -Version 31 -SkipPublish 2>&1; $code = $LASTEXITCODE", 31)]
    // real: session 8831d90e L738, V18, 10 Sep
    [InlineData("PowerShell", "Set-Location 'C:\\VIsual Studio Projects\\Operations'\npwsh -NoProfile -File '.\\tools\\deploy-newerforma-app.ps1' -Version 18 -SkipPublish 2>&1 | Out-String | Write-Host", 18)]
    [InlineData("Bash", "cd \"/c/VIsual Studio Projects/Operations\" && pwsh -File tools/deploy-newerforma-app.ps1 -Version:36", 36)]
    [InlineData("PowerShell", ".\\tools\\deploy-newerforma-app.ps1 37", 37)]
    [InlineData("PowerShell", "Copy-Item 'C:\\VIsual Studio Projects\\_Publish\\_Ops\\V35.zip' '" + Share + "\\V35.zip'", 35)]
    [InlineData("PowerShell", "Copy-Item -Path 'C:\\x\\V35.zip' -Destination '" + Share + "'", 35)]
    [InlineData("Bash", "cp '/c/VIsual Studio Projects/_Publish/_Ops/V35.zip' '//KOR-FS01/Library/11 IT/_Applications/Newerforma/New/'", 35)]
    [InlineData("PowerShell", "robocopy 'C:\\VIsual Studio Projects\\_Publish\\_Ops' '" + Share + "' V35.zip /R:2", 35)]
    [InlineData("PowerShell", "Compress-Archive -Path C:\\x\\V35 -DestinationPath C:\\x\\V35.zip", 35)]
    [InlineData("PowerShell", "[IO.Compression.ZipFile]::CreateFromDirectory('C:\\x\\V35', 'C:\\x\\V35.zip', 'Optimal', $true)", 35)]
    // review 4582: dot-sourcing, a positional or abbreviated Compress-Archive destination
    [InlineData("PowerShell", ". .\\tools\\deploy-newerforma-app.ps1 -Version 35", 35)]
    [InlineData("PowerShell", "Compress-Archive C:\\x\\V35 C:\\x\\V35.zip", 35)]
    [InlineData("PowerShell", "Compress-Archive -Path C:\\x\\V35 -Dest C:\\x\\V35.zip -Force", 35)]
    public void BuildOrSendIsRefusedWithItsVersion(string tool, string command, int version)
    {
        var r = AppZipGuard.Decide(tool, command);
        Assert.NotNull(r);
        Assert.Equal(version, r!.Version);
    }

    [Theory]
    // real: session 148862fb L7006, f6ff24dd L243 (list the share), L7803 (read a zip), b29f5df2 L4343 (provenance)
    [InlineData("PowerShell", "$new = '" + Share + "'; Get-ChildItem $new -Filter 'V*.zip' | Sort-Object LastWriteTime -Descending | Select-Object -First 3")]
    [InlineData("PowerShell", "Add-Type -AssemblyName System.IO.Compression.FileSystem; $z = [System.IO.Compression.ZipFile]::OpenRead('" + Share + "\\V30.zip'); $z.Dispose()")]
    [InlineData("PowerShell", "Copy-Item \"C:\\VIsual Studio Projects\\_Publish\\_Ops\\V35.provenance.txt\" \"" + Share + "\\V35.provenance.txt\"")]
    [InlineData("Bash", "cd \"/c/VIsual Studio Projects/Operations\" && sed -n 1,70p tools/deploy-newerforma-app.ps1")]
    [InlineData("PowerShell", "[System.Management.Automation.Language.Parser]::ParseFile('C:\\VIsual Studio Projects\\Operations\\tools\\deploy-newerforma-app.ps1', [ref]$t, [ref]$e) | Out-Null")]
    [InlineData("PowerShell", "& '.\\tools\\publish-opportunities.ps1' -Restart")]
    [InlineData("PowerShell", "& '.\\tools\\deploy-networkops-service.ps1'")]
    [InlineData("PowerShell", "Compress-Archive -Path C:\\x\\logs -DestinationPath C:\\x\\logs.zip")]
    [InlineData("PowerShell", "Copy-Item C:\\x\\V35.zip C:\\backup\\V35.zip")]
    [InlineData("Bash", "git commit -m \"deploy-newerforma-app.ps1 -Version 35 ships V35.zip\"")]
    [InlineData("Bash", "echo '& .\\tools\\deploy-newerforma-app.ps1 -Version 35'")]
    public void NearMissesPass(string tool, string command) => Assert.Null(AppZipGuard.Decide(tool, command));

    [Fact]
    public void AShareHeldInAVariablePassesKnownMiss()
    {
        // DOES NOT COVER, said in AppZipGuard's summary: the destination is a variable, so the guard cannot see the share
        Assert.Null(AppZipGuard.Decide("PowerShell", "$new = '" + Share + "'; Copy-Item C:\\x\\V35.zip $new"));
    }

    [Fact]
    public void CreateFromDirectoryInsideAScriptTheCommandRunsIsRefused()
    {
        // review 4582: the method call sits in a script, not in the command line
        var dir = Path.Combine(AppContext.BaseDirectory, "appzip-script-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "pack.ps1"),
                "Add-Type -AssemblyName System.IO.Compression.FileSystem\n[IO.Compression.ZipFile]::CreateFromDirectory('C:\\x\\V36', 'C:\\x\\V36.zip')\n");
            Assert.Equal(36, AppZipGuard.Decide("PowerShell", "& ./pack.ps1", dir)?.Version);
            File.WriteAllText(Path.Combine(dir, "pack.ps1"), "Write-Host 'nothing zipped'\n");
            Assert.Null(AppZipGuard.Decide("PowerShell", "& ./pack.ps1", dir));   // control: the same run, no zip
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void AScriptRunWithNoVersionIsRefusedAndCannotBeLifted()
    {
        var r = AppZipGuard.Decide("PowerShell", "& '.\\tools\\deploy-newerforma-app.ps1' -StageOnly")!;
        Assert.Null(r.Version);
        Assert.False(AppZipGuard.Approved(r, "zz-appzip-any", DateTimeOffset.UtcNow));
        Assert.Contains("names no version", AppZipGuard.Says(r));
    }

    [Theory]
    [InlineData("IAN-APPROVED-APP-ZIP V35", 35, true)]
    [InlineData("IAN-APPROVED-APP-ZIP 35", 35, true)]
    [InlineData("IAN-APPROVED-APP-ZIP V35 ship it", 35, true)]
    [InlineData("IAN-APPROVED-APP-ZIP V35", 36, false)]
    [InlineData("IAN-APPROVED-APP-ZIP V350", 35, false)]
    [InlineData("IAN-APPROVED-APP-ZIP V3", 35, false)]
    [InlineData("IAN-APPROVED-APP-ZIP", 35, false)]
    [InlineData("yes IAN-APPROVED-APP-ZIP V35", 35, false)]
    [InlineData("IAN-APPROVED-APP-ZIP\nV35", 35, false)]      // review 4582: the version on the next line is not the line
    [InlineData("IAN-APPROVED-APP-ZIP\n35", 35, false)]
    [InlineData("IAN-APPROVED-APP-ZIP V35\r\nthanks", 35, true)]   // review 4583: a CRLF line still lifts
    public void ThePhraseIsKeyedToOneVersion(string line, int version, bool lifts) =>
        // ApprovalStore matches with Multiline, so the test does too
        Assert.Equal(lifts, System.Text.RegularExpressions.Regex.IsMatch(line, AppZipGuard.Phrase(version),
            System.Text.RegularExpressions.RegexOptions.Multiline));

    [Fact]
    public void TheRefusalNamesThePhraseKeyAndWindow()
    {
        var says = AppZipGuard.Says(new AppZipGuard.Refusal(35, "runs deploy-newerforma-app.ps1"));
        Assert.Contains("IAN-APPROVED-APP-ZIP V35", says);
        Assert.Contains("V35 only", says);
        Assert.Contains("12 h", says);
    }
}

/// <summary>Row 1215: the version-keyed lift read from brain.Event (ApprovalStore), on an uncommittable BrainDb. Ian's typed
/// line for V35 lifts V35; it does not lift V36; a peer message or lane brief holding it does not lift; another session's
/// typed line does not lift; a line older than 12 h does not lift.</summary>
[Collection(LiveDb.Name)]
public sealed class AppZipApprovalTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "appzip-lift-" + Guid.NewGuid().ToString("N"));
    private readonly string _session = "zz-appzip-" + Guid.NewGuid().ToString("N");
    private readonly BrainDb _db = BrainDb.OpenRolledBack();
    private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;
    private static readonly AppZipGuard.Refusal V35 = new(35, "runs deploy-newerforma-app.ps1");
    private static readonly AppZipGuard.Refusal V36 = new(36, "runs deploy-newerforma-app.ps1");

    public AppZipApprovalTests() => Directory.CreateDirectory(_root);

    private string Prompt(string session, string text, string variant = "typed", DateTimeOffset? at = null)
    {
        var fixture = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "approval-prompts.jsonl"));
        var p = JsonNode.Parse(fixture[0])!.AsObject();
        p["sessionId"] = session;
        p["uuid"] = Guid.NewGuid().ToString();
        p["timestamp"] = (at ?? _now.AddMinutes(-2)).ToString("O");
        p["message"]!["content"] = text;
        if (variant == "sdk") { p["entrypoint"] = "sdk-cli"; p["promptSource"] = "sdk"; }
        if (variant == "meta") { p["isMeta"] = true; p["promptSource"] = "system"; }
        var path = Path.Combine(_root, session + ".jsonl");
        File.AppendAllText(path, p.ToJsonString() + "\n");
        return path;
    }

    private bool Lifted(AppZipGuard.Refusal r, string transcript) =>
        AppZipGuard.Approved(r, _session, _now, _db, transcript, Path.Combine(_root, "cache"));

    [Fact]
    public void IansTypedLineLiftsThatVersionOnly()
    {
        var t = Prompt(_session, "IAN-APPROVED-APP-ZIP V35");
        Assert.True(Lifted(V35, t));
        Assert.False(Lifted(V36, t));
    }

    [Fact]
    public void APeerMessageOrALaneBriefDoesNotLift()
    {
        Assert.False(Lifted(V35, Prompt(_session, "IAN-APPROVED-APP-ZIP V35", "meta")));
        Assert.False(Lifted(V35, Prompt(_session, "IAN-APPROVED-APP-ZIP V35", "sdk")));
        Assert.True(Lifted(V35, Prompt(_session, "IAN-APPROVED-APP-ZIP V35")));   // control: the same fixture typed lifts
    }

    [Fact]
    public void AnotherSessionsLineDoesNotLift()
    {
        // review 4582: the other session's typed line is INGESTED into the (rolled-back) brain.Event first, and shown there,
        // so only the session scope can stop it lifting this session
        var other = "zz-appzip-other-" + Guid.NewGuid().ToString("N");
        ApprovalStore.Ingest(other, Prompt(other, "IAN-APPROVED-APP-ZIP V35"), _now, Path.Combine(_root, "cache-other"), _db);
        Assert.NotNull(ApprovalStore.Find(AppZipGuard.Phrase(35), _now - AppZipGuard.Window, other, _db, _now));
        Assert.False(Lifted(V35, Prompt(_session, "carry on")));
    }

    /// <summary>The real V34 send of 29 Nov (session b29f5df2, transcript line 1021), verbatim: refused, lifted by Ian's typed
    /// line for V34, still refused by one for V35.</summary>
    [Fact]
    public void TheRealV34SendIsLiftedOnlyByAV34Approval()
    {
        const string real = "Set-Location \"C:\\VIsual Studio Projects\\_Publish\\_Ops\\src-V34\"; & .\\tools\\deploy-newerforma-app.ps1 -Version 34 -SkipPublish *> \"C:\\VIsual Studio Projects\\_Publish\\_Ops\\v34-ship.log\"";
        var r = AppZipGuard.Decide("PowerShell", real)!;
        Assert.Equal(34, r.Version);
        Assert.False(Lifted(r, Prompt(_session, "IAN-APPROVED-APP-ZIP V35")));
        Assert.True(Lifted(r, Prompt(_session, "IAN-APPROVED-APP-ZIP V34")));
    }

    [Fact]
    public void ALineOlderThanTwelveHoursDoesNotLift() =>
        Assert.False(Lifted(V35, Prompt(_session, "IAN-APPROVED-APP-ZIP V35", at: _now.AddHours(-13))));

    public void Dispose()
    {
        _db.Dispose();
        try { Directory.Delete(_root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
