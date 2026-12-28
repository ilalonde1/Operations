using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Board row 2136: no job package leaves without its gate pass (<see cref="PackageCopyGuard"/>). Packages are small folders made
/// here; every command is text for the guard, nothing is copied and no share is read.
/// COVERS: the December copies that left, in their real shapes (the hand-built 31097 and 60077 SAFE folders among them); what must
/// pass; whole folder against part; the manifest recipe; the strings shared with KOR.Drafter; both sides of the live switch; a pass,
/// a changed file, an unreadable store, the time limit; Ian's lift; the kor enforce wiring and its log row.
/// DOES NOT COVER: a real share, mapped drive or slow disk; the Drafter's own writing of the pass row (its test holds the same strings).
/// Same-class fault it would miss: the Drafter's Manifest changed there and not here - the recipe is copied, not called.
/// </summary>
[Collection(LiveDb.Name)]
public sealed class PackageCopyGuardTests : IDisposable
{
    private const string Work = "//Kor-fs01/Drafting/Dev/Drafter-work";
    private const string Jim = "//Kor-fs01/Projects/Projects/03 Residential/30816-02 (M Residences Cassie & McKay Burnaby)/For Ian/For Jim";
    private readonly string _root = Path.Combine(Path.GetFullPath(Path.GetTempPath()), "pkgcopy-" + Guid.NewGuid().ToString("N")).Replace('\\', '/');
    private readonly string _session = "zz-pkgcopy-" + Guid.NewGuid().ToString("N");
    private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;

    public PackageCopyGuardTests()
    {
        foreach (var p in new[] { "handoff-2026-12-22", "package-b1", "package-b2", "deep/handoff-v4-staging", "plain" })
        {
            Directory.CreateDirectory($"{_root}/{p}");
            File.WriteAllText($"{_root}/{p}/a.f2k", "model " + p);
            File.WriteAllText($"{_root}/{p}/SHA256SUMS.txt", "sums");
        }
        Directory.CreateDirectory($"{_root}/deep/handoff-v4-staging/pictures");
        File.WriteAllText($"{_root}/deep/handoff-v4-staging/pictures/p.png", "png");
        File.WriteAllText($"{_root}/plain/x.zip", "zip");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private IReadOnlyList<PackageCopyGuard.Leaving> Find(string command, string tool = "Bash", string? cwd = null) =>
        PackageCopyGuard.Find(tool, command.Replace("ROOT", _root), cwd ?? _root);

    private PackageCopyGuard.Leaving One(string command, string tool = "Bash", string? cwd = null) => Assert.Single(Find(command, tool, cwd));

    // ---- what leaves -------------------------------------------------------------------------------------------------------------

    [Theory]
    // 60077, 22 Dec (toolu_01VdDMLyiH6bfyNocQYEjXQ8), hand-built
    [InlineData("Bash", "H=ROOT/handoff-2026-12-22; cd $H && sha256sum *.f2k > SHA256SUMS.txt; N=\"" + Work + "/60077-01-927-main/handoff-2026-12-22\"; [ -e \"$N\" ] && echo EXISTS || { mkdir \"$N\" && cp ./* \"$N/\" && ls -la \"$N\"; }; date", "handoff-2026-12-22", "60077-01", "handoff-2026-12-22")]
    // 60077, 21 Dec (toolu_01JxxhKF1pNC1j5PRWCyiFCZ)
    [InlineData("Bash", "cd ROOT; B=\"" + Work + "\"; N=\"$B/60077-01-927-main/handoff-2026-12-21\"; [ -e \"$B/x\" ] && ls || { mkdir -p \"$N\" && cp handoff-2026-12-22/* \"$N/\"; }", "handoff-2026-12-22", "60077-01", "handoff-2026-12-21")]
    // 31097 B2, 11 Dec (toolu_01UwFRrQRZG5kVNa1XxCYSF6): package-b2 left as handoff-b2-<date>
    [InlineData("Bash", "D=\"" + Work + "/31097-01-heather-lands/handoff-b2-2026-12-10\"; mkdir \"$D\" && cp -p \"ROOT/package-b2/\"* \"$D/\" && cd \"$D\" && ls", "package-b2", "31097-01", "handoff-b2-2026-12-10")]
    // 31097 B2, 12 Dec (toolu_01KroWMEUqBvWSgjWZJqvqS1)
    [InlineData("PowerShell", "$src='ROOT\\package-b2'; $dst='\\\\Kor-fs01\\Drafting\\Dev\\Drafter-work\\31097-01-heather-lands\\handoff-b2-2026-12-12'; robocopy $src $dst /E /R:2 /W:5 /NP /NFL /NDL 2>&1 | Select-Object -Last 8", "package-b2", "31097-01", "handoff-b2-2026-12-12")]
    // 31097, 16 Dec (toolu_01AdYtMv2UqPZrAaGDvU87vq): cygpath, $PWD, doubled switches
    [InlineData("Bash", "cd ROOT; robocopy \"$(cygpath -w \"$PWD/handoff-2026-12-22\")\" '\\\\Kor-fs01\\Drafting\\Dev\\Drafter-work\\31097-01-heather-lands\\handoff-2026-12-15-v2' //E //MT:8 //R:2 //NP | grep Files", "handoff-2026-12-22", "31097-01", "handoff-2026-12-15-v2")]
    [InlineData("PowerShell", "Copy-Item -Path ROOT/package-b1 -Destination 'P:\\Projects\\06 Hotel\\60077-01 (927 Main)\\out' -Recurse -ErrorAction Stop", "package-b1", "60077-01", "package-b1")]
    [InlineData("PowerShell", "Copy-Item ROOT/package-b1/* '\\\\kor-fs01.kor.local\\Drafting\\Dev\\Drafter-work\\31097-01-heather-lands\\v2' -Force", "package-b1", "31097-01", "v2")]
    [InlineData("Bash", "mv ROOT/package-b1 " + Work + "/31097-01-heather-lands/", "package-b1", "31097-01", "package-b1")]
    [InlineData("Bash", "bash -c 'cp -r ROOT/package-b1 " + Work + "/31097-01-heather-lands/new'", "package-b1", "31097-01", "package-b1")]
    [InlineData("Bash", "cp -r ROOT/plain " + Work + "/31097-01-heather-lands/handoff-b9", "plain", "31097-01", "handoff-b9")]
    public void AWholePackageOnItsWayOutIsHashed(string tool, string command, string folder, string job, string package)
    {
        var c = One(command, tool);
        var s = Assert.Single(c.Sources);
        Assert.Null(s.Fault);
        Assert.Equal($"{_root}/{folder}", s.Folder!.Replace('\\', '/'), ignoreCase: true);
        Assert.Equal((job, package), (c.Job, c.Package));
    }

    [Fact]
    public void ALoopOverTwoPlacesOrTwoPackagesIsReadOncePerWord()
    {
        // 30816 v3 (toolu_018xUvSktobYLNmwX8xBJUpC) and v4 (toolu_01QLdAxFdCECy93z7WTsAJyW): both places
        var both = Find($"S=\"ROOT/deep/handoff-v4-staging\"; D1=\"{Work}/30816-02-m-residences/handoff-v3-2026-12-12\"; D2=\"{Jim}/v3\"; for D in \"$D1\" \"$D2\"; do mkdir -p \"$D\" && cp -r \"$S\"/. \"$D\"/ && (cd \"$D\" && find . -type f | wc -l); done; date");
        Assert.Equal(new[] { "handoff-v3-2026-12-12", "v3" }, both.Select(c => c.Package));
        Assert.All(both, c => Assert.EndsWith("handoff-v4-staging", Assert.Single(c.Sources).Folder));
        // 31097 B1 and B3 (toolu_01SLrA1wLiP522zc2hdP9fPk), a cd inside ( ) before the copy
        var two = Find($"cd ROOT; H={Work}/31097-01-heather-lands; for b in b1 b2; do (cd package-$b && ls | sort > /dev/null); D=\"$H/handoff-$b-2026-12-12\"; [ -e \"$D\" ] && {{ echo stop; continue; }}; mkdir -p \"$D\" && cp package-$b/* \"$D/\"; done");
        Assert.Equal(new[] { "handoff-b1-2026-12-12", "handoff-b2-2026-12-12" }, two.Select(c => c.Package));
        Assert.Equal(new[] { $"{_root}/package-b1", $"{_root}/package-b2" }, two.Select(c => c.Sources[0].Folder!.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase);
    }

    [Theory]
    // 31097, 11 and 12 Dec (toolu_01GLdbt8dbcBrPtvJDzYEdQv, toolu_012eK5b8yHYiHXk8ztRPjMzd): files changed in a delivered package
    [InlineData("Bash", "cp -p ROOT/package-b1/a.f2k ROOT/package-b1/SHA256SUMS.txt " + Work + "/31097-01-heather-lands/handoff-b3-2026-12-10/", "only some files")]
    [InlineData("Bash", "cd ROOT/package-b1 && cp -p *.f2k " + Work + "/31097-01-heather-lands/handoff-b3-2026-12-10/", "only some files")]
    // 30816 v2 (toolu_01HseB2Eg181ktsLZgib195M): built file by file on the share
    [InlineData("Bash", "D=" + Work + "/30816-02-m-residences/handoff-v2-2026-12-11; cp ROOT/plain/a.f2k \"$D/model.f2k\"", "only some files")]
    [InlineData("Bash", "cp ROOT/deep/handoff-v4-staging/* " + Work + "/30816-02-m-residences/v4/", "only some files")]   // no -r: pictures stay behind
    [InlineData("PowerShell", "robocopy ROOT/deep/handoff-v4-staging '" + Jim + "/v4'", "only some files")]
    [InlineData("PowerShell", "robocopy ROOT/package-b1 '" + Jim + "/v4' *.f2k /E", "only some files")]
    [InlineData("PowerShell", "robocopy ROOT/package-b1 '" + Jim + "/v4' /E /XF *.txt", "only some files")]
    [InlineData("PowerShell", "Copy-Item ROOT/package-b1 '" + Jim + "/v4' -Recurse -Exclude *.txt", "only some files")]
    [InlineData("PowerShell", "Compress-Archive -Path ROOT/package-b1 -DestinationPath '" + Jim + "/v4/all.zip'", "a zip cannot")]
    [InlineData("Bash", "cp ROOT/plain/x.zip " + Work + "/31097-01-heather-lands/handoff-b1.zip", "a zip cannot")]
    [InlineData("Bash", "tar -czf " + Work + "/31097-01-heather-lands/handoff-b1.tgz -C ROOT package-b1", "a zip cannot")]
    [InlineData("Bash", "netops copy --hosts KOR-302N --from C:/out/handoff-v5 --to " + Work + "/30816-02-m-residences/handoff-v5 --purpose \"send v5\"", "cannot be hashed here")]
    // 30816 v2, 12 Dec (toolu_01VVX9McAWynJ9QRouNRqNik): from Drafter-work on to the job's folder; the server is never read
    [InlineData("PowerShell", "$src = '\\\\Kor-fs01\\Drafting\\Dev\\Drafter-work\\30816-02-m-residences\\handoff-v2-2026-12-11'; $dst = '" + Jim + "/v2'; if (Test-Path -LiteralPath $dst) { 'v2 EXISTS'; return }; Copy-Item -LiteralPath $src -Destination $dst -Recurse", "is on a server")]
    [InlineData("Bash", "cp -r \"//KOR-302N/C\\$/out/handoff-v5\" " + Work + "/30816-02-m-residences/", "is on a server")]
    [InlineData("Bash", "cp -r \"$PKG\" " + Work + "/31097-01-heather-lands/handoff-b7", "cannot be read from the command")]
    [InlineData("Bash", "cp -r ROOT/package-b9 " + Work + "/31097-01-heather-lands/handoff-b9", "not there to check")]
    [InlineData("PowerShell", "Get-ChildItem ROOT/plain | Copy-Item -Destination '" + Jim + "/v4'", "does not say which folder")]
    public void WhatNoPassCanMatchIsRefusedWithItsReason(string tool, string command, string reason)
    {
        var c = One(command, tool);
        Assert.Contains(c.Sources, s => s.Folder is null && s.Fault!.Contains(reason, StringComparison.Ordinal));
        var r = PackageCopyGuard.Judge(c, (sha, _) => { Assert.Null(sha); return new(true, false, false); }, TimeSpan.FromSeconds(5));
        Assert.Contains(reason, PackageCopyGuard.Says(r!));
    }

    [Theory]
    [InlineData("Bash", "ls -la " + Work + "/31097-01-heather-lands/handoff-b2-2026-12-12; sha256sum " + Work + "/31097-01-heather-lands/handoff-b2-2026-12-12/*")]
    // fetches: toolu_ of 8, 11 and 16 Dec
    [InlineData("PowerShell", "robocopy \"\\\\Kor-fs01\\Drafting\\Dev\\Drafter-work\\31097-01-heather-lands\\handoff\" \"ROOT\\fetched\\handoff\" /E")]
    [InlineData("Bash", "S=" + Work + "/31097-01-heather-lands; cp -r $S/handoff-b2-2026-12-12 \"ROOT/plain/Building 2\"")]
    [InlineData("Bash", "cp ROOT/package-b1/a.f2k ROOT/package-b2/")]
    // a rehearsal copies nothing
    [InlineData("PowerShell", "robocopy ROOT/package-b1 '" + Jim + "/v4' /E /L")]
    [InlineData("PowerShell", "Copy-Item ROOT/package-b1 '" + Jim + "/v4' -Recurse -WhatIf")]
    // no package: a job file, the archive, a run machine, the masters, a fixture
    [InlineData("Bash", "cp ROOT/plain/a.f2k " + Work + "/31097-01-heather-lands/notes.txt")]
    [InlineData("Bash", "cp ROOT/plain/a.f2k \"//Kor-fs01/Projects/Projects/06 Hotel/60077-01 (927 Main)/05 Stickfile/\"")]
    [InlineData("Bash", "cp -r ROOT/package-b1 '//KOR-FS01/E$/IT/archive/2026-12-15/KOR.Drafter-x'")]
    [InlineData("Bash", "cp -r ROOT/package-b1 '//KOR-302N/C$/KOR.Drafter/tasks/x'")]
    [InlineData("Bash", "cp -r ROOT/package-b1 " + Work + "/_fixtures/selfcheck")]
    [InlineData("Bash", "cp -r ROOT/package-b1 C:/KOR.Drafter-work/31097/handoff")]
    // 31097, 13 Dec: moved out of the way on the share
    [InlineData("PowerShell", "$H='\\\\Kor-fs01\\Drafting\\Dev\\Drafter-work\\31097-01-heather-lands'; Move-Item -LiteralPath \"$H\\handoff\" -Destination \"$H\\superseded\\handoff\"")]
    [InlineData("Bash", "D=" + Work + "/31097-01-heather-lands; mv \"$D/handoff-b1\" \"$D/handoff-b1-2026-12-12\"")]
    // a mention
    [InlineData("Bash", "echo \"cp -r ROOT/package-b1 " + Work + "/31097-01-heather-lands/handoff-b1\"")]
    [InlineData("Bash", "cat > notes.md <<'EOF'\ncp -r ROOT/package-b1 " + Work + "/31097-01-heather-lands/handoff-b1\nEOF")]
    [InlineData("Write", "cp -r ROOT/package-b1 " + Work + "/31097-01-heather-lands/handoff-b1")]
    public void WhatIsNoPackageLeavingPasses(string tool, string command) => Assert.Empty(Find(command, tool));

    [Fact]
    public void AScriptTheCommandRunsIsReadAndAVariableFromAnEarlierCallIsTheKnownMiss()
    {
        File.WriteAllText($"{_root}/send.sh", $"cp -r {_root}/package-b1 {Work}/31097-01-heather-lands/handoff-b1\n");
        Assert.Equal("handoff-b1", One("bash send.sh").Package);
        Assert.Empty(Find("cp -r ROOT/package-b1 \"$D\""));   // DOES NOT SEE, said in the summary
    }

    // ---- the pass ----------------------------------------------------------------------------------------------------------------

    /// <summary>The same strings are held by a test in KOR.Drafter: change them in both or in neither.</summary>
    [Fact]
    public void TheSharedStrings()
    {
        Assert.Equal(("KOR.Drafter.HandoffGate", "gate", "pass", "row 2136 handoff-gate pass: "),
            (PackageCopyGuard.PassModule, PackageCopyGuard.PassKind, PackageCopyGuard.PassOutcome, PackageCopyGuard.PassRef));
        Assert.Equal(("opened", "row 2136 handoff-gate safe live: "), (PackageCopyGuard.LiveOutcome, PackageCopyGuard.LiveRef));
    }

    [Fact]
    public void TheManifestIsEveryFileInOrdinalOrderOfItsPath()
    {
        var dir = Directory.CreateDirectory($"{_root}/m").FullName;
        Directory.CreateDirectory($"{dir}/Sub");
        // ordinal: "B.txt" < "Sub/c.txt" < "a.txt" < "é.txt"
        var files = new[] { ("B.txt", "b"), ("Sub/c.txt", "c"), ("a.txt", ""), ("é.txt", "e") };
        foreach (var (name, text) in files) File.WriteAllText($"{dir}/{name}", text);
        static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
        var lines = string.Concat(files.Select(f => $"{Sha(Encoding.UTF8.GetBytes(f.Item2))} {f.Item1}\n"));
        Assert.Equal(Sha(Encoding.UTF8.GetBytes(lines)), PackageCopyGuard.ManifestSha(dir, TimeSpan.FromSeconds(10)));
        Assert.Null(PackageCopyGuard.ManifestSha(dir, TimeSpan.Zero));
    }

    [Fact]
    public void NoPassAChangedFolderATimeoutAndAnUnreadableStoreAreEachSaid()
    {
        var c = One("cp -r ROOT/package-b1 " + Work + "/31097-01-heather-lands/handoff-b1");
        var limit = TimeSpan.FromSeconds(10);
        Assert.Null(PackageCopyGuard.Judge(c, (_, _) => new(true, true, true), limit));
        Assert.Contains("has no gate pass", PackageCopyGuard.Judge(c, (_, _) => new(true, false, false), limit)!.Why);
        Assert.Contains("changed since its gate pass", PackageCopyGuard.Judge(c, (_, _) => new(true, false, true), limit)!.Why);
        Assert.Contains("could not be hashed", PackageCopyGuard.Judge(c, (_, _) => new(true, true, true), TimeSpan.Zero)!.Why);
        var down = PackageCopyGuard.Judge(c, (_, _) => throw new InvalidOperationException("server down"), limit)!;
        Assert.True(down.Live);
        Assert.Contains("could not be read (server down)", down.Why);
        var says = PackageCopyGuard.Says(down);
        var args = $" handoff-gate check --job \"31097-01\" --dir \"{_root}/package-b1\" --kind ";
        Assert.Contains(args + "safe --run-record \"RUN-RECORD.json\"\n", says, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("--kind peer-review", says);
        Assert.Contains("a look by another session, a Codex response naming the manifest, and a run record with no failed gate", says);
        File.Delete($"{_root}/package-b1/a.f2k");
        var other = PackageCopyGuard.Says(down);
        Assert.Contains(args + "drafter-set --set \"DRAWING-SET.pdf\" --run-record \"RUN-RECORD.json\"\n", other, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(args + "peer-review --run-record \"RUN-RECORD.json\"\n", other, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("--kind safe", other);
        Assert.Contains("IAN-APPROVED-PACKAGE-COPY 31097-01 handoff-b1", says);
    }

    /// <summary>The printed lines against the gate's own source in KOR.Drafter: the kinds it takes, the names its check asks for, and
    /// its "--name value" rule. Reads that checkout's working files; it does not run the gate.</summary>
    [SiblingRepoFact("KOR.Drafter")]
    public void TheGatesParserTakesEachPrintedLine()
    {
        var drafter = Path.Combine(Directory.GetParent(EphemeralReadGuardTests.Root)!.FullName, "KOR.Drafter");
        var verb = File.ReadAllText(Path.Combine(drafter, "Kor.Operations.EngineeringTools.TakeoffCli", "Verbs", "HandoffGateVerb.cs"));
        var kinds = Regex.Match(verb, @"handoff-gate check --job <job> --dir <folder> --kind (\S+) --run-record").Groups[1].Value.Split('|');
        Assert.Equal(kinds.Order(), PackageCopyGuard.Kinds.Order());
        var asked = Regex.Match(verb, @"if \(([^\n]*)\)\r?\n\s*\{ Console\.Error\.WriteLine\(""handoff-gate check needs").Groups[1].Value;
        var needs = Regex.Matches(asked, @"O\(""([\w-]+)""\)").Select(m => m.Groups[1].Value).ToList();
        Assert.Contains("job", needs);
        var copy = One("cp -r ROOT/package-b1 " + Work + "/31097-01-heather-lands/handoff-b1");
        foreach (var kind in kinds)
        {
            var words = CommandSegments.Words(PackageCopyGuard.GateCommand("C:/x y/takeoff.exe", copy, $"{_root}/package-b1", kind));
            Assert.Equal(new[] { "C:/x y/takeoff.exe", "handoff-gate", "check" }, words.Take(3));
            var given = words.Skip(3).Chunk(2).ToList();
            Assert.All(given, p => Assert.True(p.Length == 2 && p[0].StartsWith("--") && !p[1].StartsWith("--"), string.Join(" ", p)));
            var names = given.Select(p => p[0][2..]).ToList();
            Assert.Empty(needs.Append("run-record").Concat(kind == "drafter-set" ? new[] { "set" } : Array.Empty<string>()).Except(names));
            Assert.All(names, n => Assert.Contains($"O(\"{n}\")", verb));
        }
    }

    [Theory]
    [InlineData("a/1,x,1,y,retired\na/2,x,1,y,CURRENT\n", "a/2/takeoff.exe")]
    [InlineData("a/1,x,1,y,CURRENT\na/2,x,1,y,CURRENT\n", null)]
    [InlineData("a/1,x,1,y,retired\n", null)]
    public void TheCommandNamesTheCurrentBuild(string rows, string? exe)
    {
        Directory.CreateDirectory($"{_root}/d/tools/takeoff-pins");
        File.WriteAllText($"{_root}/d/tools/takeoff-pins/PINS.csv", "pin,fs01,files,list_sha256,use\n" + rows);
        Assert.Equal(exe is null ? null : $"{_root}/d/{exe}", PackageCopyGuard.CurrentTakeoff($"{_root}/d"));
        Assert.Null(PackageCopyGuard.CurrentTakeoff($"{_root}/none"));
        Assert.StartsWith("& \"", PackageCopyGuard.GateCommand("t", One("Copy-Item ROOT/package-b1 '" + Jim + "/v4' -Recurse", "PowerShell"), null, "safe"));
    }

    private static void Row(BrainDb db, string outcome, string reference, string? detail = null) =>
        BrainStore.Insert(new BrainEvent(PackageCopyGuard.PassModule, PackageCopyGuard.PassKind, null, null, reference, outcome, detail, "zz-test", null), db);

    [Fact]
    public void TheStoreIsReadByShaAndASwitchOrAnotherOutcomeIsNeverAPass()
    {
        using var db = BrainDb.OpenRolledBack();
        var sha = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var folder = @"C:\zz\" + sha[..12] + @"\handoff";
        Row(db, "refused", PackageCopyGuard.PassRef + sha);
        Row(db, PackageCopyGuard.LiveOutcome, PackageCopyGuard.LiveRef + sha);
        var a = PackageCopyGuard.Ask(db, sha, folder);
        Assert.Equal((true, false, false), (a.Live, a.Passed, a.PassedBefore));
        Row(db, "pass", PackageCopyGuard.PassRef + sha, $"package-kind=safe; job=31097-01; files=2; folder={folder}\nmore");
        Assert.True(PackageCopyGuard.Ask(db, sha, folder).Passed);
        var changed = PackageCopyGuard.Ask(db, new string('0', 64), folder.Replace('\\', '/'));
        Assert.Equal((false, true), (changed.Passed, changed.PassedBefore));
        Assert.False(PackageCopyGuard.Ask(db, new string('0', 64), folder + "2").PassedBefore);
        Assert.False(PackageCopyGuard.Ask(db, null, null).Passed);
    }

    // ---- through kor enforce -----------------------------------------------------------------------------------------------------

    private (JsonElement? Said, List<string> Logged) Enforce(string command, Action<BrainDb> store, string? typed = null)
    {
        using var db = BrainDb.OpenRolledBack();
        using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        store(db);
        var transcript = Path.Combine(_root, _session + ".jsonl");
        if (typed is not null)
        {
            var p = JsonNode.Parse(File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "approval-prompts.jsonl"))[0])!.AsObject();
            (p["sessionId"], p["uuid"], p["timestamp"], p["message"]!["content"]) = (_session, Guid.NewGuid().ToString(), _now.AddMinutes(-2).ToString("O"), typed);
            File.WriteAllText(transcript, p.ToJsonString() + "\n");
        }
        var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["hook_event_name"] = "PreToolUse", ["session_id"] = _session, ["cwd"] = _root, ["tool_name"] = "Bash",
            ["transcript_path"] = typed is null ? null : transcript, ["tool_input"] = new { command = command.Replace("ROOT", _root), description = "Copy the package" },
        });
        var output = new StringWriter();
        Assert.Equal(0, Program.Run(new[] { "enforce", "--module", "KOR.Drafter", "--hook", "--cache-dir", $"{_root}/cache" }, () => payload, output, new StringWriter(), $"{_root}/hook.log", db, board));
        var logged = new List<string>();
        using (var c = board.Command($"SELECT Matched FROM oversight.GuardRefusal WHERE Guard = N'{PackageCopyGuard.GuardName}' AND [Session] = N'{_session}' ORDER BY Id"))
        using (var r = c.ExecuteReader()) while (r.Read()) logged.Add(r.GetString(0));
        var text = output.ToString().Trim();
        return (text.Length == 0 ? null : JsonDocument.Parse(text).RootElement.GetProperty("hookSpecificOutput").Clone(), logged);
    }

    private const string Send = "cp -r ROOT/package-b1 " + Work + "/31097-01-heather-lands/handoff-b1";
    private static void Live(BrainDb db) => Row(db, PackageCopyGuard.LiveOutcome, PackageCopyGuard.LiveRef + "test");
    private static bool Denied(JsonElement? said) => said?.TryGetProperty("permissionDecision", out var d) == true && d.GetString() == "deny";

    [Fact]
    public void BeforeTheSwitchItWarnsAndAfterItRefuses()
    {
        if (!AlreadyLive())
        {
            var (before, logged) = Enforce(Send, _ => { });
            Assert.False(Denied(before));
            Assert.Contains("not refused yet", before!.Value.GetProperty("additionalContext").GetString());
            Assert.Contains("warned: 31097-01 handoff-b1", Assert.Single(logged));
        }
        var (after, refused) = Enforce(Send, Live);
        Assert.True(Denied(after));
        Assert.Contains("has no gate pass", after!.Value.GetProperty("permissionDecisionReason").GetString());
        Assert.Contains("refused: 31097-01 handoff-b1", Assert.Single(refused));
        Assert.False(Denied(Enforce("ls " + Work + "/31097-01-heather-lands", Live).Said));
    }

    /// <summary>True once the Drafter's own live event is in the database: then only the refusing side can be shown end to end;
    /// the warning side stays covered by <see cref="TheAnswerCarriesTheSwitch"/>.</summary>
    private static bool AlreadyLive() => BrainDb.Read3s(d => PackageCopyGuard.Ask(d, null, null)).Live;

    [Fact]
    public void TheAnswerCarriesTheSwitch()
    {
        var c = One(Send);
        foreach (var live in new[] { false, true })
            Assert.Equal(live, PackageCopyGuard.Judge(c, (_, _) => new(live, false, false), TimeSpan.FromSeconds(10))!.Live);
    }

    [Fact]
    public void AMatchingPassLetsItGoUntilAFileChanges()
    {
        var sha = PackageCopyGuard.ManifestSha($"{_root}/package-b1", TimeSpan.FromSeconds(10));
        void Passed(BrainDb db)
        {
            Live(db);
            Row(db, "pass", PackageCopyGuard.PassRef + sha, $"package-kind=safe; job=31097-01; files=2; folder={Path.GetFullPath($"{_root}/package-b1")}");
        }
        var (said, logged) = Enforce(Send, Passed);
        Assert.False(Denied(said));
        Assert.Empty(logged);
        File.AppendAllText($"{_root}/package-b1/a.f2k", "x");
        (said, _) = Enforce(Send, Passed);
        Assert.True(Denied(said));
        Assert.Contains("changed since its gate pass", said!.Value.GetProperty("permissionDecisionReason").GetString());
    }

    [Theory]
    [InlineData("IAN-APPROVED-PACKAGE-COPY 31097-01 handoff-b1", true)]
    [InlineData("IAN-APPROVED-PACKAGE-COPY 31097-01 handoff-b12", false)]
    [InlineData("IAN-APPROVED-PACKAGE-COPY 60077-01 handoff-b1", false)]
    [InlineData("ok IAN-APPROVED-PACKAGE-COPY 31097-01 handoff-b1", false)]
    public void IansLineLiftsThatPackageOfThatJobAndIsLogged(string typed, bool lifts)
    {
        var (said, logged) = Enforce(Send, Live, typed);
        Assert.Equal(!lifts, Denied(said));
        Assert.Contains(lifts ? "lifted by Ian's typed line" : "refused", Assert.Single(logged));
    }
}
