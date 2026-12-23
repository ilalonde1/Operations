using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Row 10473: kor release-gate's one judge (<see cref="ReleaseGate.Judge"/>), the gate around it, the package record and kor
/// mcp-deploy stopping at the gate. COVERS: a proof with nothing wrong passes (so the refusals below are not a judge that refuses
/// everything); each refusal reason on an otherwise perfect proof - a made-up difference, the live variable unset, Deltek
/// unreachable, a replay, a dirty build, another commit, an old file, a read that does not say how it was settled, a part not reached, a case no metric points
/// at, a failed or skipped test, counts that disagree with the rows; the named Collections cases and nothing else being excused; the
/// seam never passing; a reused package with no record, another commit's record, or a different dll; no step of mcp-deploy running
/// after a refusal. DOES NOT COVER: the live proof run itself (ReleaseGate.RunProof starts dotnet test), git, or any step of
/// mcp-deploy after the gate. A same-class fault it would NOT catch: a result file whose rows are wrong but agree with each other.
/// </summary>
public class ReleaseGateTests
{
    private const string Head = "f6b683d6aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly string Paused = ReleaseGate.PausedCollectionsCases[0];

    private static string Result(string source = "live", string? commit = null, bool dirty = false, string? startedAt = null, object? settlement = null, int schema = 2, object? unexplained = null,
        string[]? parts = null, (string Group, string Result)[]? cases = null, (string Key, string Status)[]? metrics = null, int? saysDiffers = null,
        (string Group, int App, int Deltek, string Why)[]? none = null, int? saysNone = null,
        Dictionary<string, (string By, int Rounds, string Why)>? settled = null)
    {
        (string By, int Rounds, string Why) How(string g) => settled is not null && settled.TryGetValue(g, out var h) ? h : (g == Paused ? ReleaseGate.NotReadAgain : ReleaseGate.FirstRead, 0, "");
        cases ??= new[] { ("1 Overview / revenue [$]", "matched"), ("7 Collections / cases / all cases, not in Deltek [n]", "cannot be proved") };
        metrics ??= new[] { ("Rev_Net", "proved"), ("Comp_Bonus", "has a reason"), ("Exec_WipFirmwide", "being removed") };
        none ??= Array.Empty<(string, int, int, string)>();
        int C(string r) => cases.Count(c => c.Result == r);
        int M(string s) => metrics.Count(m => m.Status == s);
        return JsonSerializer.Serialize(new
        {
            schema, source, commit = commit ?? Head, dirty,
            startedAt = startedAt ?? DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz"),
            settlement = settlement ?? Reads(0), unexplainedLines = unexplained ?? Array.Empty<string>(), partsNotReached = parts ?? Array.Empty<string>(),
            caseCounts = new { all = cases.Length + none.Length, matched = C("matched"), differs = C("differs"), cannotBeProved = C("cannot be proved"), notReached = C("not reached"), noneOnEitherSide = saysNone ?? none.Length },
            metricCounts = new { all = metrics.Length, proved = M("proved"), matchedInReplayOnly = 0, differs = saysDiffers ?? M("differs"), notReached = M("not reached"), cannotBeProved = M("cannot be proved"), withReason = M("has a reason"), beingRemoved = M("being removed") },
            cases = cases.Select(c => new { group = c.Group, result = c.Result, appRows = 1, deltekRows = 1, settledBy = How(c.Group).By, rounds = How(c.Group).Rounds, why = How(c.Group).Why })
                .Concat(none.Select(c => new { group = c.Group, result = "none on either side", appRows = c.App, deltekRows = c.Deltek, settledBy = ReleaseGate.FirstRead, rounds = 0, why = c.Why })),
            metrics = metrics.Select(m => new { key = m.Key, status = m.Status, why = "" }),
        });
    }

    /// <summary>What the proof says of its reads: each with the tables that moved, the last with no case left.</summary>
    private static object Reads(int readAgain, int notSettled = 0, int left = 0, params string[][] movedByRead)
    {
        if (movedByRead.Length == 0) movedByRead = new[] { Array.Empty<string>() };
        return new { reads = movedByRead.Select((m, i) => new { round = i, tablesMoved = m, casesRead = 3, casesLeft = i == movedByRead.Length - 1 ? left : 1 }), readAgain, notSettled };
    }

    private static ReleaseGate.ProofOutcome Ran(string? json, int exit = 0, int skipped = 0, params (string, string)[] failed) =>
        new(exit, 9, skipped, failed, json, DateTimeOffset.Now.AddMinutes(-6), "log");

    private static ReleaseGate.Verdict Judge(ReleaseGate.ProofOutcome? proof, string? live = "1", string? seam = null, string dirtyFiles = "", ReleaseGate.PackageFacts? package = null) =>
        ReleaseGate.Judge(new ReleaseGate.Facts(Head, dirtyFiles, live, seam, proof, package));

    private static void Refuses(ReleaseGate.Verdict v, string reason)
    {
        Assert.False(v.Pass);
        Assert.Contains(v.Reasons, r => r.Contains(reason, StringComparison.Ordinal));
    }

    [Fact]
    public void AProofWithNothingWrongPasses_AndPrintsTheCountsAndTheNamedLists()
    {
        var v = Judge(Ran(Result()));
        Assert.True(v.Pass, string.Join("; ", v.Reasons));
        Assert.Contains("metrics, 3: proved 1, with a stated reason 1, differs 0, not reached 0, cannot be proved 0, being removed 1", v.Lines);
        Assert.Contains(v.Lines, l => l.Contains("with a stated reason | Comp_Bonus", StringComparison.Ordinal));
        Assert.Contains(v.Lines, l => l.Contains("being removed | Exec_WipFirmwide", StringComparison.Ordinal));
        foreach (var name in ReleaseGate.PausedCollectionsCases) Assert.Contains(v.Lines, l => l.Contains("allowed to differ | " + name, StringComparison.Ordinal));
    }

    // The three refusals each release step is shown stopping on (gate-refusals.txt).
    [Fact]
    public void AMadeUpDifferenceRefuses() =>
        Refuses(Judge(Ran(Result(cases: new[] { ("1 Overview / revenue [$]", "matched"), ("6 Partner / made up [$]", "differs") }, metrics: new[] { ("Rev_Net", "proved"), ("Made_Up", "differs") }),
            1, 0, ("S6_PartnerFinancials", "1 of 2 figures differ from Deltek"))), "metric Made_Up: differs");

    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("0")] [InlineData("true")]
    public void TheLiveVariableNotSetRefuses_EvenBesideAPerfectProof(string? live)
    {
        Refuses(Judge(Ran(Result()), live), "KOR_FINANCIALS_RENDER_LIVE is not 1");
        var notRun = Judge(null, live);
        Refuses(notRun, "the proof did not run");
        foreach (var name in ReleaseGate.PausedCollectionsCases) Assert.Contains(notRun.Lines, l => l.Contains(name, StringComparison.Ordinal));
    }

    [Fact]
    public void DeltekUnreachableRefuses()
    {
        // What the proof leaves when the connection fails: its first write, every group not reached, and every test failed.
        var v = Judge(Ran(Result(settlement: "", cases: new[] { ("1 Overview / *", "not reached") }, metrics: new[] { ("Rev_Net", "not reached") }), 1, 0, ("S1_Overview", "OdbcException : ERROR [08001]")));
        Refuses(v, "metric Rev_Net: not reached");
        Refuses(v, "proof test S1_Overview failed");
        Refuses(v, "does not say how the read was settled");
        Refuses(v, "no metric is proved");
    }

    [Fact]
    public void TheSeamNeverPasses_WhateverTheOutcome()
    {
        foreach (var seam in new[] { ReleaseGate.SeamDifference, ReleaseGate.SeamUnreachable, "pass", "1", " " })
            Refuses(Judge(Ran(Result()), seam: seam), "a seam run never passes");
        // and the outcomes the seam makes up refuse by themselves, through the same judge
        Refuses(Judge(ReleaseGate.SeamOutcome(ReleaseGate.SeamDifference, Head)), "metric MadeUp_Metric: differs");
        Refuses(Judge(ReleaseGate.SeamOutcome(ReleaseGate.SeamUnreachable, Head)), "metric MadeUp_Metric: not reached");
        Refuses(Judge(ReleaseGate.SeamOutcome(ReleaseGate.SeamUnreachable, Head)), "proof test S1_Overview failed");
    }

    [Fact]
    public void EachOtherReasonRefuses()
    {
        Refuses(Judge(null), "the proof did not run");
        Refuses(Judge(Ran(null, 1)), "left no result file");
        Refuses(Judge(Ran("{ not json")), "not readable");
        Refuses(Judge(Ran("{}")), "source is ''");
        Refuses(Judge(Ran(Result(source: "replay"))), "not live");
        Refuses(Judge(Ran(Result(dirty: true))), "dirty is not false");
        Refuses(Judge(Ran(Result(commit: "253ae6b2"))), "not the release commit");
        Refuses(Judge(Ran(Result(startedAt: DateTimeOffset.Now.AddHours(-1).ToString("yyyy-MM-ddTHH:mm:sszzz")))), "not from this run");
        Refuses(Judge(Ran(Result(parts: new[] { "Collections, the installed server: timeout" }))), "parts of the app were not reached");
        Refuses(Judge(Ran(Result(metrics: new[] { ("Rev_Net", "proved"), ("X", "cannot be proved") }))), "metric X: cannot be proved");
        Refuses(Judge(Ran(Result(metrics: new[] { ("Rev_Net", "proved"), ("X", "matched in a replay only") }))), "metric X: matched in a replay only");
        Refuses(Judge(Ran(Result(metrics: new[] { ("Rev_Net", "proved"), ("X", "differs") }, saysDiffers: 0))), "metricCounts.differs (0) is not its metrics counted (1)");
        Refuses(Judge(Ran(Result(), skipped: 9)), "9 proof tests were skipped");
        Refuses(Judge(Ran(Result(), 1)), "exit code 1 and no failed test");
        Refuses(Judge(Ran(Result(), 0, 0, ("DataQualityList", "x"))), "proof test DataQualityList failed");
        Refuses(Judge(Ran(Result()), dirtyFiles: " M Kor.Operations.App/x.cs"), "uncommitted changes");
    }

    /// <summary>
    /// 23 Dec (Ian: "It's a live actively used system"): a table that moved during the read is no reason by itself. COVERS: it passes and
    /// is printed, with each case read again and how many times; a case left unsettled refuses by name with what moved; a file that does
    /// not say how a case was settled, says it wrongly, or is of the old format refuses. DOES NOT COVER: whether the proof settled it
    /// rightly (SettlementTests, the proof's side). A same-class fault it would NOT catch: a proof that says "first read" of a case whose
    /// figure moved.
    /// </summary>
    [Fact]
    public void ATableThatMoved_IsPrintedAndPasses_AndACaseLeftUnsettledRefuses()
    {
        const string G = "1 Overview / revenue [$]", Ap = "LedgerAP: 61 rows came, 0 went", First = "settled on read 2 again; the first read: app 1, Deltek 1 before and 2 after";
        var again = new Dictionary<string, (string, int, string)> { [G] = (ReleaseGate.ReadAgain, 2, First) };
        var v = Judge(Ran(Result(settlement: Reads(1, 0, 0, new[] { Ap }, new[] { "Time: 2 rows came, 0 went" }, Array.Empty<string>()), settled: again)));
        Assert.True(v.Pass, string.Join("; ", v.Reasons));
        Assert.Contains("reads: the first and 2 more; cases settled by the first read 1, read again and settled 1, not settled 0", v.Lines);
        Assert.Contains($"  tables that moved during the first read: {Ap}", v.Lines);
        Assert.Contains("  tables that moved during read 1 again: Time: 2 rows came, 0 went", v.Lines);
        Assert.Contains("  tables that moved during read 2 again: none", v.Lines);
        Assert.Contains($"  read again 2 times | {G} | {First}", v.Lines);
        Assert.True(Judge(Ran(Result(settlement: Reads(0, 0, 0, new[] { Ap })))).Pass);   // moved, and no case with it

        // left unsettled: refused by name, with what moved
        const string Why = "not settled after it was read 3 more times: app 5, Deltek 4 before and 5 after (the figure moved); moved meanwhile: " + Ap;
        var open = new Dictionary<string, (string, int, string)> { ["9 x [n]"] = (ReleaseGate.NotSettled, 3, Why) };
        var all = new[] { new[] { Ap }, new[] { Ap }, new[] { Ap }, new[] { Ap } };
        Refuses(Judge(Ran(Result(cases: new[] { (G, "matched"), ("9 x [n]", "differs") }, settlement: Reads(0, 1, 0, all), settled: open))), "case 9 x [n]: differs, " + Why);
        // and it may not pass as matched
        Refuses(Judge(Ran(Result(cases: new[] { (G, "matched"), ("9 x [n]", "matched") }, settlement: Reads(0, 1, 0, all), settled: open))), "case 9 x [n]: matched, and the result does not say which read settled it");
        Refuses(Judge(Ran(Result(settlement: Reads(0, 0, 4, new[] { Ap })))), "4 cases were left unsettled by the last read");

        // the old format, and a file that does not say, or says what cannot be
        Refuses(Judge(Ran(Result(schema: 1))), "the result file's format is 1, not 2");
        Refuses(Judge(Ran("{}")), "the result file's format is not stated, not 2");
        Refuses(Judge(Ran(Result(settlement: "Deltek did not change during the read"))), "does not say how the read was settled");
        Refuses(Judge(Ran(Result(settlement: new { }))), "does not say how the read was settled");
        Refuses(Judge(Ran(Result(settlement: Reads(0, 0, 0, all.Append(all[0]).ToArray())))), "does not say how the read was settled");   // more reads than allowed
        Refuses(Judge(Ran(Result(settled: new() { [G] = ("", 0, "") }))), $"case {G}: matched, and the result does not say which read settled it");
        Refuses(Judge(Ran(Result(settled: new() { [G] = (ReleaseGate.NotReadAgain, 0, "") }))), $"case {G}: matched, and the result does not say which read settled it");   // only the paused cases are read once and differ
        Refuses(Judge(Ran(Result(settled: again, settlement: Reads(1)))), $"case {G}: says it was read again 2 times, and the result holds 0 reads again");
        Refuses(Judge(Ran(Result(settled: again, settlement: Reads(0, 0, 0, all)))), "settlement.readAgain (0) is not its cases counted (1)");
    }

    /// <summary>A GL line Deltek itself does not tie is no reason to refuse (both sides worked it out), and is printed on every run.</summary>
    [Fact]
    public void AGlLineDeltekDoesNotTie_IsPrinted_AndAFileWithoutTheListRefuses()
    {
        const string Line = "CAD | line 68 Project Costing - Internal, 202611 | ledger rows less the posted line: app 31.13, Deltek 31.13";
        var v = Judge(Ran(Result(unexplained: new[] { Line })));
        Assert.True(v.Pass, string.Join("; ", v.Reasons));
        Assert.Contains("  not explained by posting order | " + Line, v.Lines);
        Refuses(Judge(Ran(Result(unexplained: "none"))), "the result has no unexplainedLines list");
    }

    [Fact]
    public void ACaseNoMetricPointsAt_StillRefuses()
    {
        foreach (var result in new[] { "differs", "not reached" })
            Refuses(Judge(Ran(Result(cases: new[] { ("1 Overview / revenue [$]", "matched"), ("9 Analytics / nobody's [n]", result) }))), $"case 9 Analytics / nobody's [n]: {result}");
    }

    /// <summary>
    /// 22 Dec: a group the proof compared and found empty on both sides ("none on either side", 0 = 0, with the compared group its
    /// rows are drawn from) is not a comparison that never ran. COVERS: it passes and is printed with 0 = 0 and its why; it refuses
    /// when it has a row on a side, no rows stated, no why, or a count the file disagrees with; "not reached" with the same words
    /// still refuses. DOES NOT COVER: whether the proof was right to say so (ProofRegistryTests, the proof's side). A same-class
    /// fault it would NOT catch: a proof that says it of a group both of whose sides are wrong in the same way.
    /// </summary>
    [Fact]
    public void ACaseComparedAndEmptyOnBothSidesPasses_ShownAsZeroEqualsZero_AndOneNeverComparedStillRefuses()
    {
        const string G = "9 Analytics / Performance Summary / working, time corrections [h]", Why = "0 = 0: drawn from the 900 rows of 'working, hours on the job [h]', which matched";
        var v = Judge(Ran(Result(none: new[] { (G, 0, 0, Why) })));
        Assert.True(v.Pass, string.Join("; ", v.Reasons));
        Assert.Contains("cases, 3: matched 1, differs 0, not reached 0, cannot be proved 1, none on either side 1", v.Lines);
        Assert.Contains($"  none on either side, app 0 = Deltek 0 | {G} | {Why}", v.Lines);

        Refuses(Judge(Ran(Result(none: new[] { (G, 0, 3, Why) }))), $"case {G}: says none on either side, with rows app 0, Deltek 3");
        Refuses(Judge(Ran(Result(none: new[] { (G, 2, 0, Why) }))), $"case {G}: says none on either side, with rows app 2, Deltek 0");
        Refuses(Judge(Ran(Result(none: new[] { (G, 0, 0, "") }))), $"case {G}: says none on either side and not what was compared");
        Refuses(Judge(Ran(Result(none: new[] { (G, 0, 0, Why) }, saysNone: 0))), "caseCounts.noneOnEitherSide (0) is not its cases counted (1)");
        Refuses(Judge(Ran(Result(cases: new[] { ("1 Overview / revenue [$]", "matched"), (G, "not reached") }))), $"case {G}: not reached");
        // every case empty proves nothing
        Refuses(Judge(Ran(Result(cases: Array.Empty<(string, string)>(), none: new[] { (G, 0, 0, Why) }))), "no case matched");
    }

    [Fact]
    public void OnlyTheNamedCollectionsCasesMayDiffer_AndOnlyTheirOwnTestMayFail()
    {
        var cases = new[] { ("1 Overview / revenue [$]", "matched"), (Paused, "differs") };
        var failed = (ReleaseGate.PausedCollectionsTest, "1 of 9 figures differ from Deltek:\n  " + Paused);
        var v = Judge(Ran(Result(cases: cases), 1, 0, failed));
        Assert.True(v.Pass, string.Join("; ", v.Reasons));
        Assert.Contains(v.Lines, l => l.Contains($"allowed to differ | {Paused} | in this run: differs", StringComparison.Ordinal));

        // not reached is not "differs"; another test failing beside it; its test failing on another assert; failing with no named case differing
        Refuses(Judge(Ran(Result(cases: new[] { ("1 Overview / revenue [$]", "matched"), (Paused, "not reached") }))), $"case {Paused}: not reached");
        Refuses(Judge(Ran(Result(cases: cases), 1, 0, failed, ("S6_PartnerFinancials", "1 of 60 figures differ from Deltek"))), "proof test S6_PartnerFinancials failed");
        Refuses(Judge(Ran(Result(cases: cases), 1, 0, (ReleaseGate.PausedCollectionsTest, "NOT REACHED: Collections"))), "proof test S7_Collections failed");
        Refuses(Judge(Ran(Result(), 1, 0, failed)), "proof test S7_Collections failed");
        Refuses(Judge(Ran(Result(cases: new[] { ("1 Overview / revenue [$]", "matched"), ("7 Collections / invoice picker / Paid [$]", "differs") }), 1, 0, failed)), "case 7 Collections / invoice picker / Paid [$]: differs");
    }

    [Fact]
    public void AReusedPackageNeedsTheRecordOfTheCommitProved()
    {
        static string Record(string commit, bool dirty = false, string sha = "AB12") => JsonSerializer.Serialize(new { commit, dirty, appDllSha256 = sha });
        ReleaseGate.Verdict With(string? record, string? folder = "AB12", bool zip = false, string? zipSha = null) =>
            Judge(Ran(Result()), package: new ReleaseGate.PackageFacts(@"C:\x\V99", true, @"C:\x\V99.proved.json", record, folder, zip, zipSha));

        Assert.True(With(Record(Head)).Pass);
        Assert.True(With(Record(Head), zip: true, zipSha: "ab12").Pass);
        Refuses(With(null), "has no record of the commit it was published from");
        Refuses(With(Record("cfd89923")), "was published from commit 'cfd89923'");
        Refuses(With(Record(Head, dirty: true)), "clean tree");
        Refuses(With("{}"), "was published from commit ''");
        Refuses(With("not json"), "record is not readable");
        Refuses(With(Record(Head), folder: "FFFF"), "in the package folder is not the one");
        Refuses(With(Record(Head), folder: null), "in the package folder is not the one");
        Refuses(With(Record(Head), zip: true, zipSha: "FFFF"), "in the package zip is not the one");
        Refuses(With(Record(Head), zip: true, zipSha: null), "in the package zip is not the one");
    }

    /// <summary>
    /// H3: tools/deploy-newerforma-app.ps1 -SkipPublish with the staged folder gone and an old V&lt;N&gt;.zip beside it. That script's
    /// own arguments. Before, the package was not judged at all, the gate passed, and the script shipped the old zip.
    /// </summary>
    [Fact]
    public void ASkipPublishWhosePackageOrRecordIsMissingRefuses_WithAnOldZipBesideIt()
    {
        static string Record(string sha) => JsonSerializer.Serialize(new { commit = Head, dirty = false, appDllSha256 = sha });
        var root = Directory.CreateTempSubdirectory("kor-release-gate-h3").FullName;
        try
        {
            var package = Path.Combine(root, "V99");
            var zip = Path.Combine(root, "V99.zip");
            Directory.CreateDirectory(package);
            File.WriteAllText(Path.Combine(package, ReleaseGate.AppDll), "the dll");
            File.WriteAllText(Path.Combine(package, ReleaseGate.AppExe), "the exe");
            System.IO.Compression.ZipFile.CreateFromDirectory(package, zip, System.IO.Compression.CompressionLevel.Fastest, includeBaseDirectory: true);
            var sha = ReleaseGate.Sha256(Path.Combine(package, ReleaseGate.AppDll))!;
            var request = ReleaseGate.Request.Parse(new[] { "release-gate", "--repo", root, "--package", package, "--package-zip", zip, "--skip-publish" });
            ReleaseGate.Verdict Verdict() => Judge(Ran(Result()), package: ReleaseGate.ReadPackage(request));

            File.WriteAllText(request.RecordPath!, Record(sha));
            Assert.True(Verdict().Pass);                             // everything there: it may be reused
            File.Delete(zip);
            Assert.True(Verdict().Pass);                             // no zip yet: the recorded folder is zipped again
            System.IO.Compression.ZipFile.CreateFromDirectory(package, zip, System.IO.Compression.CompressionLevel.Fastest, includeBaseDirectory: true);

            File.Delete(Path.Combine(package, ReleaseGate.AppExe));
            Refuses(Verdict(), "is not there");                      // the exe alone gone, the record and the dll still right
            Directory.Delete(package, recursive: true);
            Refuses(Verdict(), "is not there");                      // the folder gone, the record and the old zip there
            File.Delete(request.RecordPath!);
            Refuses(Verdict(), "is not there");
            Refuses(Verdict(), "has no record of the commit it was published from");

            // a publish that is not skipped has no package to judge yet
            Assert.Null(ReleaseGate.ReadPackage(request with { SkipPublish = false }));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void TheGateDoesNotRunTheProof_WithoutTheLiveVariableOrUnderTheSeam_AndLeavesNoPass()
    {
        var dir = Directory.CreateTempSubdirectory("kor-release-gate-test").FullName;
        try
        {
            var request = ReleaseGate.Request.Parse(new[] { "release-gate", "--repo", dir, "--package", Path.Combine(dir, "V99") });
            ReleaseGate.ProofOutcome Never(ReleaseGate.Request r, Func<string, string?> e) => throw new InvalidOperationException("the proof must not be started");
            foreach (var env in new[]
            {
                new Dictionary<string, string?>(),
                new Dictionary<string, string?> { [ReleaseGate.LiveVariable] = "1", [ReleaseGate.SeamVariable] = ReleaseGate.SeamDifference },
                new Dictionary<string, string?> { [ReleaseGate.LiveVariable] = "1", [ReleaseGate.SeamVariable] = ReleaseGate.SeamUnreachable },
                new Dictionary<string, string?> { [ReleaseGate.LiveVariable] = "1", [ReleaseGate.SeamVariable] = "anything else" },
            })
            {
                var text = new StringWriter();
                var v = ReleaseGate.Gate(request, k => env.GetValueOrDefault(k), Never, text);
                Assert.False(v.Pass);
                Assert.Contains("REFUSED", text.ToString());
                foreach (var name in ReleaseGate.PausedCollectionsCases) Assert.Contains(name, text.ToString());
                Assert.False(File.Exists(request.PassPath));
            }
            // and with no pass, a stamp writes no record
            Directory.CreateDirectory(request.Package!);
            File.WriteAllText(Path.Combine(request.Package!, ReleaseGate.AppDll), "x");
            Assert.Equal(1, ReleaseGate.Stamp(request with { Stamp = true }, new StringWriter()));
            Assert.False(File.Exists(request.RecordPath));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    /// <summary>22 Dec 2026: the gate read git with a runner of its own that waited for ever. It uses the shared one, with its time limit,
    /// and a git that fails, does not start or runs out of time still refuses and is named.</summary>
    [Fact]
    public void AGitThatDoesNotAnswer_RefusesTheRelease_AndIsNamed()
    {
        var request = ReleaseGate.Request.Parse(new[] { "release-gate", "--repo", Path.GetTempPath() });
        foreach (var (status, said) in new[]
        {
            (new Git.Result(null, null, true), "git status --porcelain did not answer in"),
            (new Git.Result(null, null, false), "git status --porcelain could not be run"),
            (new Git.Result(128, "", false), "git status --porcelain failed, exit 128"),
        })
        {
            var limits = new List<TimeSpan>();
            Git.TestRunner.Value = (_, limit, args) => { limits.Add(limit); return args[0] == "status" ? status : new Git.Result(0, Head + "\n", false); };
            try
            {
                var v = ReleaseGate.Gate(request, k => k == ReleaseGate.LiveVariable ? "1" : null, (_, _) => throw new InvalidOperationException("the proof must not be started"), new StringWriter());
                Assert.False(v.Pass);
                Assert.Contains(v.Reasons, r => r.Contains(said, StringComparison.Ordinal));
                Assert.Equal(2, limits.Count);
                Assert.All(limits, l => Assert.InRange(l.TotalSeconds, 5, 120));
            }
            finally { Git.TestRunner.Value = null; }
        }
    }

    [Fact]
    public void NoArgumentSkipsTheGate()
    {
        foreach (var a in new[] { "--skip", "--skip-gate", "--force", "--no-proof", "--seam", "--replay", "--result" })
            Assert.Throws<ArgumentException>(() => ReleaseGate.Request.Parse(new[] { "release-gate", a }));
        var error = new StringWriter();
        Assert.Equal(2, Program.Run(new[] { "release-gate", "--force" }, new StringWriter(), error));
        Assert.Equal(2, Program.Run(new[] { "mcp-deploy", "--force" }, new StringWriter(), error));
    }

    [Fact]
    public void McpDeployRunsNothingAfterARefusal()
    {
        var text = new StringWriter();
        var request = new ReleaseGate.Request(@"C:\nowhere", null, null, false, false);
        var exit = McpDeploy.Run(request, text, () => Judge(null, live: null), (program, _) => throw new InvalidOperationException($"{program} must not be run after a refusal"));
        Assert.Equal(1, exit);
        Assert.Contains("STOPPED at the gate", text.ToString());
    }

    [Fact]
    public void McpDeployStopsWhenTheTreeIsNoLongerTheCommitProved()
    {
        var ran = new List<string>();
        var exit = McpDeploy.Run(new ReleaseGate.Request(@"C:\nowhere", null, null, false, false), new StringWriter(), () => Judge(Ran(Result())), (program, a) =>
        {
            ran.Add(program);
            return program == "git" ? (0, a.Contains("rev-parse") ? "0000000000000000000000000000000000000000\n" : "") : throw new InvalidOperationException($"{program} must not be run");
        });
        Assert.Equal(1, exit);
        Assert.All(ran, p => Assert.Equal("git", p));
    }

    /// <summary>
    /// The pass path, which no real run reached on 21 Dec (the proof was red): in a throwaway git repo, with a made proof outcome.
    /// A pass leaves the pass and removes the package's old record; the stamp writes the record once; -SkipPublish passes only
    /// against that record, the same dll and the same commit.
    /// </summary>
    [Fact]
    public void APassIsStampedOnce_AndAReusedPackageIsHeldToItsRecord()
    {
        var repo = Directory.CreateTempSubdirectory("kor-release-gate-repo").FullName;
        var package = Path.Combine(Directory.CreateTempSubdirectory("kor-release-gate-pkg").FullName, "V99");
        string Git(string arguments)
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", arguments) { WorkingDirectory = repo, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            Assert.True(p.ExitCode == 0, $"git {arguments}: {p.StandardError.ReadToEnd()}");
            return text.Trim();
        }
        string Commit(string file)
        {
            File.WriteAllText(Path.Combine(repo, file), file);
            Git("add -A");
            Git("-c user.name=test -c user.email=test@example.invalid -c commit.gpgsign=false commit -q --no-verify -m " + file);
            return Git("rev-parse HEAD");
        }
        try
        {
            Git("init -q");
            File.WriteAllText(Path.Combine(repo, ".gitignore"), "TestResults/\n");
            var head = Commit("one.txt");
            var live = new Dictionary<string, string?> { [ReleaseGate.LiveVariable] = "1" };
            var ran = 0;
            ReleaseGate.ProofOutcome Proof(ReleaseGate.Request r, Func<string, string?> e) { ran++; return Ran(Result(commit: Git("rev-parse HEAD"))); }
            ReleaseGate.Verdict Gate(ReleaseGate.Request r) => ReleaseGate.Gate(r, k => live.GetValueOrDefault(k), Proof, new StringWriter());

            var fresh = ReleaseGate.Request.Parse(new[] { "release-gate", "--repo", repo, "--package", package });
            var reuse = ReleaseGate.Request.Parse(new[] { "release-gate", "--repo", repo, "--package", package, "--skip-publish" });
            var stamp = ReleaseGate.Request.Parse(new[] { "release-gate", "stamp", "--repo", repo, "--package", package });
            File.WriteAllText(fresh.RecordPath!, "an old record");

            Assert.True(Gate(fresh).Pass);
            Assert.Equal(1, ran);
            Assert.True(File.Exists(fresh.PassPath));
            Assert.False(File.Exists(fresh.RecordPath));   // a new publish follows: the old record is gone

            Directory.CreateDirectory(package);            // "the publish"
            File.WriteAllText(Path.Combine(package, ReleaseGate.AppDll), "the dll");
            File.WriteAllText(Path.Combine(package, ReleaseGate.AppExe), "the exe");
            Assert.Equal(0, ReleaseGate.Stamp(stamp, new StringWriter()));
            Assert.Contains(head, File.ReadAllText(fresh.RecordPath!));
            Assert.False(File.Exists(fresh.PassPath));
            Assert.Equal(1, ReleaseGate.Stamp(stamp, new StringWriter()));   // the pass is used once

            Assert.True(reuse.Reuses);
            Assert.True(Gate(reuse).Pass);
            Assert.True(File.Exists(fresh.RecordPath));    // a reused package keeps its record

            File.WriteAllText(Path.Combine(package, ReleaseGate.AppDll), "another dll");
            Refuses(Gate(reuse), "in the package folder is not the one");
            Assert.False(File.Exists(fresh.PassPath));     // a refusal takes the pass away
            File.WriteAllText(Path.Combine(package, ReleaseGate.AppDll), "the dll");
            Assert.True(Gate(reuse).Pass);

            Commit("two.txt");                             // the tree moves on; the package is still commit one's
            Refuses(Gate(reuse), "not the commit proved here");
            File.Delete(fresh.RecordPath!);
            Refuses(Gate(reuse), "has no record of the commit it was published from");

            File.WriteAllText(Path.Combine(repo, "three.txt"), "uncommitted");
            var before = ran;
            Refuses(Gate(fresh), "uncommitted changes");
            Assert.Equal(before, ran);                     // and the proof is not run on a dirty tree
        }
        finally
        {
            foreach (var d in new[] { repo, Path.GetDirectoryName(package)! })
            {
                foreach (var f in Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(d, recursive: true);
            }
        }
    }

    [Fact]
    public void TheTrxIsReadByOutcome()
    {
        const string trx = """
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>
              <UnitTestResult testName="A.B.S1_Overview" outcome="Passed" />
              <UnitTestResult testName="A.B.S7_Collections" outcome="Failed"><Output><ErrorInfo><Message>2 of 9 figures differ from Deltek</Message></ErrorInfo></Output></UnitTestResult>
              <UnitTestResult testName="A.B.S9_Analytics" outcome="NotExecuted" />
            </Results></TestRun>
            """;
        var (passed, skipped, failed) = ReleaseGate.ReadTrx(trx);
        Assert.Equal((1, 1), (passed, skipped));
        Assert.Equal(("S7_Collections", "2 of 9 figures differ from Deltek"), Assert.Single(failed));
    }
}
