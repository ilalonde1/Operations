using System.Text.Json;
using System.Text.Json.Nodes;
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
    private const string NotKept = "7 Collections / cases / all cases, not in Deltek [n]";

    /// <summary>A result file as the proof writes one that passes: every case with its rows, its pattern and the read that settled it, reads that
    /// follow from each other, and stored rates on both sides. A test changes one thing in it.</summary>
    private static string Result(string source = "live", string? commit = null, bool dirty = false, string? startedAt = null, object? settlement = null, int? schema = null, object? unexplained = null,
        string[]? parts = null, (string Group, string Result)[]? cases = null, (string Key, string Status)[]? metrics = null, int? saysDiffers = null,
        (string Group, int App, int Deltek, string Why)[]? none = null, int? saysNone = null,
        Dictionary<string, (string By, int Rounds, string Why)>? settled = null, object? rates = null)
    {
        settlement ??= Reads(0);
        cases ??= new[] { ("1 Overview / revenue [$]", "matched"), (NotKept, "cannot be proved") };
        (string By, int Rounds, string Why) How(string g) => settled is not null && settled.TryGetValue(g, out var h) ? h
            : (g == Paused || cases.Any(c => c.Group == g && c.Result == "cannot be proved") ? ReleaseGate.NotReadAgain : ReleaseGate.FirstRead, 0, "");
        metrics ??= new[] { ("Rev_Net", "proved"), ("Comp_Bonus", "has a reason"), ("Exec_WipFirmwide", "being removed") };
        none ??= Array.Empty<(string, int, int, string)>();
        int C(string r) => cases.Count(c => c.Result == r);
        int M(string s) => metrics.Count(m => m.Status == s);
        if (settlement is ReadsSpec spec)
        {
            // Reads that follow from each other: the first holds every case; each later one holds what the one before left.
            bool OpenAfter(string g, int read) => How(g) is var h && h.By is ReleaseGate.ReadAgain or ReleaseGate.NotSettled && h.Rounds > read;
            var left = spec.Moved.Select((_, i) => i == spec.Moved.Length - 1 ? spec.Left : cases.Count(c => OpenAfter(c.Group, i))).ToArray();
            settlement = new
            {
                maxRounds = ReleaseGate.MostReadAgain,
                reads = spec.Moved.Select((m, i) => new { round = i, tablesMoved = m, casesRead = i == 0 ? cases.Length + none.Length : left[i - 1], casesLeft = left[i] }),
                readAgain = spec.ReadAgain, notSettled = spec.NotSettled,
            };
        }
        var stored = new { source = "stored", days = 2487, finals = 1 };
        return JsonSerializer.Serialize(new
        {
            schema = schema ?? ReleaseGate.ResultSchema, source, commit = commit ?? Head, dirty,
            startedAt = startedAt ?? DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz"),
            settlement, unexplainedLines = unexplained ?? Array.Empty<string>(), partsNotReached = parts ?? Array.Empty<string>(),
            rates = rates ?? new { app = stored, proof = stored },
            caseCounts = new { all = cases.Length + none.Length, matched = C("matched"), differs = C("differs"), cannotBeProved = C("cannot be proved"), notReached = C("not reached"), noneOnEitherSide = saysNone ?? none.Length },
            metricCounts = new { all = metrics.Length, proved = M("proved"), matchedInReplayOnly = 0, differs = saysDiffers ?? M("differs"), notReached = M("not reached"), cannotBeProved = M("cannot be proved"), withReason = M("has a reason"), beingRemoved = M("being removed") },
            cases = cases.Select(c => new { group = c.Group, pattern = c.Group, result = c.Result, appRows = 1, deltekRows = c.Result == "cannot be proved" ? 0 : 1, rowsOff = c.Result == "differs" ? 1 : 0, settledBy = How(c.Group).By, rounds = How(c.Group).Rounds, why = How(c.Group).Why })
                .Concat(none.Select(c => new { group = c.Group, pattern = c.Group, result = "none on either side", appRows = c.App, deltekRows = c.Deltek, rowsOff = 0, settledBy = ReleaseGate.FirstRead, rounds = 0, why = c.Why })),
            metrics = metrics.Select(m => new { key = m.Key, status = m.Status, why = "" }),
        });
    }

    private sealed record ReadsSpec(int ReadAgain, int NotSettled, int Left, string[][] Moved);

    /// <summary>What the proof says of its reads: each with the tables that moved, the last with <paramref name="left"/> cases left.</summary>
    private static object Reads(int readAgain, int notSettled = 0, int left = 0, params string[][] movedByRead)
        => new ReadsSpec(readAgain, notSettled, left, movedByRead.Length == 0 ? new[] { Array.Empty<string>() } : movedByRead);

    private static ReleaseGate.ProofOutcome Ran(string? json, int exit = 0, int skipped = 0, params (string, string)[] failed) =>
        new(exit, 9, skipped, failed, json, DateTimeOffset.Now.AddMinutes(-6), "log");

    /// <summary>The checked-in lists a result file agrees with: its own groups and metrics, each metric filed as its status says. A test of the
    /// lists passes its own.</summary>
    private static ReleaseGate.ProofLists ListsOf(string? json)
    {
        var groups = new Dictionary<string, int>(StringComparer.Ordinal);
        var filed = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            var root = JsonNode.Parse(json ?? "{}") as JsonObject;
            foreach (var c in root?["cases"] as JsonArray ?? new JsonArray())
                if ((string?)c?["pattern"] is { } p) groups[p] = groups.GetValueOrDefault(p) + 1;
            foreach (var m in root?["metrics"] as JsonArray ?? new JsonArray())
                if ((string?)m?["key"] is { } k) filed[k] = (string?)m?["status"] switch { "has a reason" => "reason", "being removed" => "being removed", _ => "proof" };
        }
        catch (JsonException) { }
        return new ReleaseGate.ProofLists(groups, filed);
    }

    private static ReleaseGate.Verdict Judge(ReleaseGate.ProofOutcome? proof, string? live = "1", string? seam = null, string dirtyFiles = "", ReleaseGate.PackageFacts? package = null, ReleaseGate.ProofLists? lists = null) =>
        ReleaseGate.Judge(new ReleaseGate.Facts(Head, dirtyFiles, live, seam, proof, package, lists ?? ListsOf(proof?.ResultJson)));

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
        Assert.Contains("reads: the first and 2 more; cases settled by the first read 0, read again and settled 1, not settled 0", v.Lines);   // the other case is a count KOR keeps, read once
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
        Refuses(Judge(Ran(Result(schema: 1))), $"the result file's format is 1, not {ReleaseGate.ResultSchema}");
        Refuses(Judge(Ran("{}")), $"the result file's format is not stated, not {ReleaseGate.ResultSchema}");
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
        Refuses(Judge(Ran(Result(cases: cases), 1, 0, (ReleaseGate.PausedCollectionsTest, "NOT REACHED: Collections"))), $"proof test {ReleaseGate.PausedCollectionsTest} failed");
        Refuses(Judge(Ran(Result(), 1, 0, failed)), $"proof test {ReleaseGate.PausedCollectionsTest} failed");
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
            // the proof's two checked-in lists, as the release worktree holds them (third review, P1)
            var lists = ListsOf(Result());
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(repo, ReleaseGate.GroupListFile))!);
            File.WriteAllLines(Path.Combine(repo, ReleaseGate.GroupListFile), lists.Groups.Select(g => $"{g.Value} | {g.Key}").Prepend("# a comment"));
            File.WriteAllLines(Path.Combine(repo, ReleaseGate.MetricListFile), lists.Metrics.Select(m => $"{m.Value} | {m.Key}"));
            Assert.Null(ReleaseGate.ReadLists(package));   // no lists there: null, which refuses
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
            Assert.Equal(1, ran);                          // V43, 24 Dec: shipping the package already proved does not prove it again
            Assert.False(File.Exists(fresh.PassPath));     // and leaves no pass another package could be stamped from

            // a record with no time, a time to come or one more than a day old: Deltek is read again
            var record = File.ReadAllText(fresh.RecordPath!);
            string At(DateTimeOffset at) => JsonSerializer.Serialize(new { commit = head, dirty = false, appDllSha256 = ReleaseGate.Sha256(Path.Combine(package, ReleaseGate.AppDll)), stampedAt = at.ToString("o") });
            foreach (var other in new[] { At(DateTimeOffset.Now.AddHours(-25)), At(DateTimeOffset.Now.AddHours(1)), At(DateTimeOffset.Now).Replace("stampedAt", "noTime") })
            {
                var runs = ran;
                File.WriteAllText(fresh.RecordPath!, other);
                Assert.True(Gate(reuse).Pass);
                Assert.Equal(runs + 1, ran);
            }
            File.WriteAllText(fresh.RecordPath!, record);

            File.WriteAllText(Path.Combine(package, ReleaseGate.AppDll), "another dll");
            Refuses(Gate(reuse), "in the package folder is not the one");
            Assert.False(File.Exists(fresh.PassPath));     // a refusal takes the pass away
            Assert.Equal(4, ran);                          // and a package that may not ship is refused before the proof, not after it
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
        Assert.Equal(("A.B.S7_Collections", "2 of 9 figures differ from Deltek"), Assert.Single(failed));   // by its whole name (third review, P2b)
    }

    // ---- Class K12, the gate's half (third Codex review, 23 Dec 2026; rows P1, P2a, P2b, 2-33a) ----

    private const string G1 = "1 Overview / revenue [$]";
    /// <summary>The one test that may fail, by its whole name.</summary>
    private const string FullPausedTest = "Kor.Operations.App.Tests.Financials.DeltekProof.DeltekProofLiveTests.S7_Collections";
    private static readonly string PausedMessage = "1 of 9 figures differ from Deltek:\n  " + Paused + ": app 1.00, Deltek 2.00, 1 rows off; value: app 1, Deltek 2";

    private sealed record Mutation(string Row, string Name, Func<ReleaseGate.Verdict> Judged, string Reason);

    private static string Changed(string json, Action<JsonObject> change)
    {
        var root = JsonNode.Parse(json)!.AsObject();
        change(root);
        return root.ToJsonString();
    }

    private static JsonObject CaseOf(JsonObject root, string group) => root["cases"]!.AsArray().Select(c => c!.AsObject()).First(c => (string?)c["group"] == group);
    private static void Count(JsonObject root, string counts, string name, int by) => root[counts]![name] = (int)root[counts]![name]! + by;

    /// <summary>A proof run whose failed tests come from a trx file, read as the gate reads it.</summary>
    private static ReleaseGate.Verdict JudgeTrx(string json, params (string Name, string Message)[] failedTests)
    {
        var trx = "<TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\"><Results><UnitTestResult testName=\"A.B.S1_Overview\" outcome=\"Passed\" />"
            + string.Concat(failedTests.Select(t => $"<UnitTestResult testName=\"{t.Name}\" outcome=\"Failed\"><Output><ErrorInfo><Message>{System.Security.SecurityElement.Escape(t.Message)}</Message></ErrorInfo></Output></UnitTestResult>"))
            + "</Results></TestRun>";
        var (passed, skipped, failed) = ReleaseGate.ReadTrx(trx);
        return Judge(new ReleaseGate.ProofOutcome(1, passed, skipped, failed, json, DateTimeOffset.Now.AddMinutes(-6), "log"));
    }

    /// <summary>The passing files the mutations start from: nothing wrong; one case read again once; the paused case differing with its own test failed.</summary>
    private static (string Good, string Again, string PausedDiffers) Passing() => (
        Result(),
        Result(settled: new() { [G1] = (ReleaseGate.ReadAgain, 1, "settled on read 1 again") }, settlement: Reads(1, 0, 0, new[] { "Time: 2 rows came, 0 went" }, Array.Empty<string>())),
        Result(cases: new[] { (G1, "matched"), (NotKept, "cannot be proved"), (Paused, "differs") }));

    /// <summary>January: the app offers Year to date only from the year's 28th day, so a staff period group stands for five until then and for six
    /// from then on. The gate is exact on both sides of that day, and no other group's count moves.</summary>
    [Theory]
    [InlineData("2027-01-01T09:00:00-08:00", 5, true)]
    [InlineData("2027-01-01T09:00:00-08:00", 6, false)]
    [InlineData("2027-01-27T23:00:00-08:00", 5, true)]
    [InlineData("2027-01-28T00:30:00-08:00", 5, false)]
    [InlineData("2027-02-01T09:00:00-08:00", 6, true)]
    [InlineData("2027-02-01T09:00:00-08:00", 5, false)]
    public void InJanuary_TheStaffPeriodsAreTheOnesTheAppOffersThatDay(string ran, int held, bool passes)
    {
        const string leave = "8 Staff Utilization / {period} / Leave [h]", fees = "1 Overview / {scope} / Total Fees [$]";
        var on = DateTimeOffset.Parse(ran, System.Globalization.CultureInfo.InvariantCulture);
        var listed = ReleaseGate.ListedOn(new Dictionary<string, int> { [leave] = 6, [fees] = 2 }, on);
        Assert.Equal((passes, 2), (listed[leave] == held, listed[fees]));
        // and Judge asks it with the day the result says it started
        var json = JsonNode.Parse(Result(startedAt: ran))!.AsObject();
        foreach (var c in json["cases"]!.AsArray()) if ((string?)c!["group"] == "1 Overview / revenue [$]") c["pattern"] = leave;
        var lists = ListsOf(json.ToJsonString()) is var l ? new ReleaseGate.ProofLists(new Dictionary<string, int>(l.Groups) { [leave] = 6 }, l.Metrics) : null;
        var said = Judge(Ran(json.ToJsonString()), lists: lists).Reasons.Single(r => r.StartsWith("group " + leave, StringComparison.Ordinal));
        Assert.Equal($"group {leave}: the checked-in list has {(on.DayOfYear < 28 ? 5 : 6)}, the result 1", said);
    }

    /// <summary>
    /// Every way a result file was found to pass the gate without the read or the comparison it claims, each made on a file that passes.
    /// COMPARES: the gate's verdict and its named reason for each mutation; that the three files they start from pass.
    /// DOES NOT COMPARE: the proof's own side (ThirdReviewPackage4Tests.EveryProofMutation_IsRefusedOrNamed), nor a live run.
    /// A same-class fault it would NOT catch: a producer that writes a file that is consistent and wrong, and a figure both sides work out
    /// the same wrong way.
    /// KnownOpen (row, file, package): none. The class has no instance outside this package's files (classes.md, K12: 22 of 22 here).
    /// </summary>
    private static List<Mutation> Mutations()
    {
        var (good, again, pausedDiffers) = Passing();
        var lists = ListsOf(good);
        ReleaseGate.Verdict J(Action<JsonObject> change, string? from = null, ReleaseGate.ProofLists? with = null) => Judge(Ran(Changed(from ?? good, change)), lists: with ?? ListsOf(from ?? good));
        static JsonObject Read(JsonObject r, int i) => r["settlement"]!["reads"]![i]!.AsObject();
        ReleaseGate.ProofLists Lists(Action<Dictionary<string, int>, Dictionary<string, string>> change)
        {
            var (g, m) = (lists.Groups.ToDictionary(x => x.Key, x => x.Value), lists.Metrics.ToDictionary(x => x.Key, x => x.Value));
            change(g, m);
            return new ReleaseGate.ProofLists(g, m);
        }
        object Rates(string app, string proof, int days = 2487) => new { app = new { source = app, days, finals = 1 }, proof = new { source = proof, days, finals = 1 } };
        const string Stray = "9 Analytics / anything, not in Deltek [n]", Empty = "1 Overview / anything [n]", Third = "7 Collections / invoice picker / Paid [$]";
        return new List<Mutation>
        {
            // P1: a file whose cases contradict themselves
            new("P1", "a matched case with rows off", () => J(r => CaseOf(r, G1)["rowsOff"] = 2), $"case {G1}: matched, with 2 rows off"),
            new("P1", "a matched case whose sides hold different rows", () => J(r => CaseOf(r, G1)["deltekRows"] = 3), $"case {G1}: matched, with rows app 1, Deltek 3"),
            new("P1", "a matched case with no row", () => J(r => { CaseOf(r, G1)["appRows"] = 0; CaseOf(r, G1)["deltekRows"] = 0; }), $"case {G1}: matched, with rows app 0, Deltek 0"),
            new("P1", "a matched case that does not say its rows off", () => J(r => CaseOf(r, G1).Remove("rowsOff")), $"case {G1}: matched, with not stated rows off"),
            new("P1", "a count below zero", () => J(r => CaseOf(r, NotKept)["appRows"] = -1), $"case {NotKept}: a count below zero"),
            new("P1", "a case twice", () => J(r => { r["cases"]!.AsArray().Add(CaseOf(r, G1).DeepClone()); Count(r, "caseCounts", "matched", 1); Count(r, "caseCounts", "all", 1); }), $"case {G1} is in the result 2 times"),
            new("P1", "a metric twice", () => J(r => { r["metrics"]!.AsArray().Add(r["metrics"]![0]!.DeepClone()); Count(r, "metricCounts", "proved", 1); Count(r, "metricCounts", "all", 1); }), "metric Rev_Net is in the result 2 times"),
            new("P1", "one metric only", () => J(r => { var m = r["metrics"]!.AsArray(); m.RemoveAt(2); m.RemoveAt(1); Count(r, "metricCounts", "withReason", -1); Count(r, "metricCounts", "beingRemoved", -1); Count(r, "metricCounts", "all", -2); }, with: lists),
                "metric Comp_Bonus is on the checked-in list and not in the result"),
            new("P1", "a metric the checked-in list does not have", () => J(_ => { }, with: Lists((_, m) => m.Remove("Comp_Bonus"))), "metric Comp_Bonus is not on the checked-in list"),
            new("P1", "a metric filed with a proof that says it has a reason", () => J(r => { r["metrics"]![0]!["status"] = "has a reason"; Count(r, "metricCounts", "proved", -1); Count(r, "metricCounts", "withReason", 1); }, with: lists),
                "metric Rev_Net is filed on the checked-in list as proof, and the result says 'has a reason'"),
            new("P1", "a group of the checked-in list not compared", () => J(_ => { }, with: Lists((g, _) => g["1 Overview / fees [$]"] = 2)), "group 1 Overview / fees [$]: the checked-in list has 2, the result 0"),
            new("P1", "a group the checked-in list does not have", () => J(_ => { }, with: Lists((g, _) => g.Remove(G1))), $"group {G1}: the checked-in list has 0, the result 1"),
            new("P1", "no checked-in lists", () => ReleaseGate.Judge(new ReleaseGate.Facts(Head, "", "1", null, Ran(good), null, null)), "the proof's checked-in lists could not be read"),
            new("P1", "a read again that read nothing", () => J(r => { Read(r, 0)["casesLeft"] = 0; Read(r, 1)["casesRead"] = 0; }, again), "1 cases say read 1 again settled them, and that read held 0"),
            new("P1", "reads that do not follow from each other", () => J(r => Read(r, 1)["casesRead"] = 5, again), "read 1 again says it read 5 cases, and the read before left 1"),
            new("P1", "a read with a count below zero", () => J(r => Read(r, 0)["casesLeft"] = -1), "a count below zero"),
            new("P1", "a first read that held more cases than the result", () => J(r => Read(r, 0)["casesRead"] = 50), "the first read says it held 50 cases, and the result holds 2"),
            new("P1", "a first read that held fewer cases than it settled", () => J(r => Read(r, 0)["casesRead"] = 1), "2 cases say the first read settled them or that they are read once, and the first read held 1 and left 0"),
            new("P1", "another limit of reads than the gate's", () => J(r => r["settlement"]!["maxRounds"] = 9), "the result's settlement.maxRounds (9) is not the gate's"),
            // P2a: what may be left uncompared is two named counts and three named groups
            new("P2a", "a case named 'not in Deltek' off the list", () => J(_ => { }, Result(cases: new[] { (G1, "matched"), (NotKept, "cannot be proved"), (Stray, "cannot be proved") })),
                $"case {Stray}: cannot be proved, and it is not one of the {ReleaseGate.PausedCollectionsCases.Count} counts KOR keeps outside Deltek"),
            new("P2a", "an empty group off the list", () => J(_ => { }, Result(none: new[] { (Empty, 0, 0, "0 = 0: drawn from the 9 rows of 'x', which matched") })),
                $"case {Empty}: says none on either side, and it is not one of the 3 groups that may be empty"),
            // P2b: the one test that may fail, by its whole name, once, on the paused cases only
            new("P2b", "a second class with the excused test name", () => JudgeTrx(pausedDiffers, ("Other.Tests.DeltekProofLiveTests.S7_Collections", PausedMessage)), "proof test Other.Tests.DeltekProofLiveTests.S7_Collections failed"),
            new("P2b", "the excused test failing twice", () => JudgeTrx(pausedDiffers, (FullPausedTest, PausedMessage), (FullPausedTest, PausedMessage)), $"proof test {FullPausedTest} failed"),
            new("P2b", "the excused test naming a third case", () => JudgeTrx(pausedDiffers, (FullPausedTest, PausedMessage.Replace("1 of 9", "2 of 9") + "\n  " + Third + ": app 1.00, Deltek 2.00, 1 rows off; ")), $"proof test {FullPausedTest} failed"),
            new("P2b", "the excused test saying more differ than it names", () => JudgeTrx(pausedDiffers, (FullPausedTest, PausedMessage.Replace("1 of 9", "3 of 9"))), $"proof test {FullPausedTest} failed"),
            // 2-33a: both sides must have read the stored rates
            new("2-33a", "rates from the settings on both sides", () => Judge(Ran(Result(rates: Rates("configured", "configured", 0)))), "the US dollar rates were not the stored ones on both sides: the app's side 'configured', the proof's side 'configured'"),
            new("2-33a", "rates from the settings on the proof's side", () => Judge(Ran(Result(rates: Rates("stored", "configured")))), "the US dollar rates were not the stored ones on both sides"),
            new("2-33a", "stored rates of no day", () => Judge(Ran(Result(rates: Rates("stored", "stored", 0)))), "the US dollar rates were not the stored ones on both sides"),
            new("2-33a", "no word on the rates", () => J(r => r.Remove("rates")), "the result does not say which US dollar rates each side read"),
        };
    }

    private static void Refused(params string[] names)
    {
        var all = Mutations();
        foreach (var name in names)
        {
            var m = all.Single(x => x.Name == name);
            var v = m.Judged();
            Assert.True(!v.Pass && v.Reasons.Any(r => r.Contains(m.Reason, StringComparison.Ordinal)), $"{m.Row}, {m.Name}: {(v.Pass ? "PASSED" : "refused without '" + m.Reason + "': " + string.Join("; ", v.Reasons))}");
        }
    }

    /// <summary>The class check: see <see cref="Mutations"/> for what it compares, what it does not, and what it would not catch.</summary>
    [Fact]
    public void EveryGateMutation_IsRefused_ByName()
    {
        var (good, again, pausedDiffers) = Passing();
        foreach (var v in new[] { Judge(Ran(good)), Judge(Ran(again)), JudgeTrx(pausedDiffers, (FullPausedTest, PausedMessage)) }) Assert.True(v.Pass, "a file the mutations start from does not pass: " + string.Join("; ", v.Reasons));
        Assert.Equal(FullPausedTest, FullPausedTest.EndsWith("." + ReleaseGate.PausedCollectionsTest, StringComparison.Ordinal) ? FullPausedTest : ReleaseGate.PausedCollectionsTest);   // the gate names that test, by its last part or whole
        var open = new List<string>();
        foreach (var m in Mutations())
        {
            var v = m.Judged();
            if (v.Pass) open.Add($"{m.Row} | {m.Name} | PASSED");
            else if (!v.Reasons.Any(r => r.Contains(m.Reason, StringComparison.Ordinal))) open.Add($"{m.Row} | {m.Name} | refused, and not for '{m.Reason}': {string.Join("; ", v.Reasons)}");
        }
        Assert.True(open.Count == 0, $"{open.Count} of {Mutations().Count} mutations of a passing result file are not refused by name:\n  " + string.Join("\n  ", open));
    }

    [Fact] public void AMatchedCaseWithRowsOff_IsRefused() => Refused("a matched case with rows off", "a matched case whose sides hold different rows", "a case twice", "one metric only");
    [Fact] public void AReadAgainThatReadNothing_IsRefused() => Refused("a read again that read nothing", "reads that do not follow from each other", "a count below zero");
    [Fact] public void ACannotBeProvedCaseNotOnTheList_IsRefused() => Refused("a case named 'not in Deltek' off the list", "an empty group off the list");
    [Fact] public void AnotherClassWithTheSameTestName_IsNotExcused() => Refused("a second class with the excused test name", "the excused test failing twice", "the excused test naming a third case");
    [Fact] public void AResultOnConfiguredRates_IsRefused() => Refused("rates from the settings on both sides", "rates from the settings on the proof's side", "no word on the rates");
}
