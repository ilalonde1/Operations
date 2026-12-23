#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Kor.Operations.Financials;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// Row 10473 (Ian, 21 Dec: "That should ALWAYS be the standard"): a metric of the KPI dictionary with no proof against Deltek and no
/// stated reason turns this red, offline, on every build.
/// COMPARES: the dictionary's keys with <see cref="ProofRegistry"/>, both ways; every registered group with proof-groups.txt, which
/// DeltekProofLiveTests checks against each live run; and how the result file judges a group and a metric. DOES NOT COMPARE: any
/// amount (the live proof does), or whether a metric is filed under the RIGHT group (a person files it). Same-class faults it
/// would NOT catch: a figure on a screen with no dictionary key at all, and a new meaning given to a key already filed.
/// </summary>
public sealed class ProofRegistryTests
{
    private readonly ITestOutputHelper _out;
    public ProofRegistryTests(ITestOutputHelper output) => _out = output;

    private static List<string> Faults(IEnumerable<string>? keys = null, IReadOnlyDictionary<string, string[]>? proofs = null, IReadOnlyDictionary<string, string>? reasons = null)
        => ProofRegistry.Faults(keys ?? FinancialMetricDefinitions.Definitions.Keys, FinancialMetricDefinitions.Aliases, proofs ?? ProofRegistry.Proofs, reasons ?? ProofRegistry.Reasons, ProofRegistry.BeingRemoved, ProofRegistry.GroupList());

    [Fact]
    public void EveryMetric_HasAProofAgainstDeltek_OrAStatedReason()
    {
        var faults = Faults();
        var keys = FinancialMetricDefinitions.Definitions.Count;
        _out.WriteLine($"{keys} metrics: {ProofRegistry.Proofs.Count} registered with a proof, {ProofRegistry.Reasons.Count} with a stated reason, {ProofRegistry.BeingRemoved.Count} being removed, {faults.Count(f => f.Contains("no stated reason", StringComparison.Ordinal))} with neither. Registered is not proved: the live run's result file says which matched.");
        foreach (var (k, why) in ProofRegistry.Reasons) _out.WriteLine($"reason | {k} | {why}");
        Assert.True(faults.Count == 0, $"{faults.Count} faults:\n  " + string.Join("\n  ", faults));
    }

    [Fact]
    public void AMadeUpMetric_AMadeUpProof_AndAnEmptyReason_AreEachRed()
    {
        Assert.Equal(new[] { "Made_Up: no proof against Deltek and no stated reason" }, Faults(keys: FinancialMetricDefinitions.Definitions.Keys.Append("Made_Up")));
        var proofs = ProofRegistry.Proofs.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
        proofs["TotalFees"] = new[] { "1 Overview / {scope} / Made up figure [$]" };
        Assert.Equal(new[] { "TotalFees: '1 Overview / {scope} / Made up figure [$]' is not a figure group the live proof compares" }, Faults(proofs: proofs));
        proofs["TotalFees"] = new[] { "1 Overview" };   // a whole screen is not a group
        Assert.Single(Faults(proofs: proofs));
        proofs["TotalFees"] = Array.Empty<string>();
        Assert.Equal(new[] { "TotalFees: filed under proofs with no figure group" }, Faults(proofs: proofs));
        var reasons = ProofRegistry.Reasons.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
        reasons["GlPnL_Org"] = " ";
        Assert.Equal(new[] { "GlPnL_Org: an empty reason" }, Faults(reasons: reasons));
        reasons["GlPnL_Org"] = "It is the choice of company, not a figure.";
        reasons["Hist_Fee"] = "An alias.";
        Assert.Equal(new[] { "Hist_Fee: an alias, file PmTools_Fee instead" }, Faults(reasons: reasons));
        Assert.Equal(new[] { "Gone: has left the dictionary, take it off the being-removed list" }, ProofRegistry.Faults(new[] { "TotalFees" }, FinancialMetricDefinitions.Aliases,
            new Dictionary<string, string[]> { ["TotalFees"] = ProofRegistry.Proofs["TotalFees"] }, new Dictionary<string, string>(), new[] { "Gone" }, ProofRegistry.GroupList()));
    }

    [Theory]
    [InlineData("1 Overview / Hot list / Total Fees [$]", "1 Overview / {scope} / Total Fees [$]")]
    [InlineData("2 Executive / firm-wide / Cash Position [$]", "2 Executive / firm-wide / Cash Position [$]")]
    [InlineData("3 Billed P&L / All orgs / card Revenue [$]", "3 Billed P&L / {org} / card Revenue [$]")]
    [InlineData("6 Partner / 2027 / CAD+USD / job YoY [$]", "6 Partner / {year} / {grid} / job YoY [$]")]
    [InlineData("6 Partner / 2026 / YoY last year total [$]", "6 Partner / {year} / YoY last year total [$]")]
    [InlineData("8 Staff Utilization / Year to date / Leave [h]", "8 Staff Utilization / {period} / Leave [h]")]
    public void AGroupsVariablePart_IsAPattern(string group, string pattern) => Assert.Equal(pattern, ProofRegistry.Pattern(group));

    [Fact]
    public void TheResultFile_NeverSaysMatched_ForWhatWasNotCompared()
    {
        const string G = "1 Overview / Hot list / Total Fees [$]", H = "1 Overview / All active / Total Fees [$]", P = "1 Overview / {scope} / Total Fees [$]";
        var expected = new Dictionary<string, int> { [P] = 2 };
        Figures One(string g, double? v) { var f = new Figures(); f.One(g, v); return f; }
        var none = new Figures();
        var empty = new Figures();
        empty.Declare(G);
        Assert.Equal(DeltekProofResult.Matched, DeltekProofResult.Judge(G, One(G, 5.0), One(G, 5.0)).Result);
        Assert.Equal(DeltekProofResult.Differs, DeltekProofResult.Judge(G, One(G, 5.0), One(G, 6.0)).Result);
        Assert.Equal(DeltekProofResult.NotReached, DeltekProofResult.Judge(G, none, One(G, 5.0)).Result);
        Assert.Equal(DeltekProofResult.NotReached, DeltekProofResult.Judge(G, One(G, 5.0), none).Result);
        Assert.Equal(DeltekProofResult.NotReached, DeltekProofResult.Judge(G, empty, empty).Result);
        const string Case = "7 Collections / cases / all cases, not in Deltek [n]";
        Assert.Equal(DeltekProofResult.CannotBeProved, DeltekProofResult.Judge(Case, One(Case, 1.0), none).Result);

        string Status(bool replay, params (string Group, double App, double Own)[] ran)
        {
            var r = new DeltekProofResult(expected) { Replay = replay };
            foreach (var (g, a, o) in ran) r.Add(DeltekProofResult.Judge(g, One(g, a), One(g, o)));
            return r.Metrics(new Dictionary<string, string[]> { ["M"] = new[] { P } }, new Dictionary<string, string>(), Array.Empty<string>()).Single().Status;
        }
        Assert.Equal(DeltekProofResult.NotReached, Status(false));                                  // left out by a filter
        Assert.Equal(DeltekProofResult.NotReached, Status(false, (G, 5, 5)));                       // one scope of two
        Assert.Equal(DeltekProofResult.Proved, Status(false, (G, 5, 5), (H, 5, 5)));
        Assert.Equal(DeltekProofResult.Differs, Status(false, (G, 5, 5), (H, 5, 6)));
        Assert.Equal(DeltekProofResult.MatchedInReplay, Status(true, (G, 5, 5), (H, 5, 5)));
        Assert.Equal(DeltekProofResult.NotReached, Status(false, (G, double.NaN, double.NaN), (H, double.NaN, double.NaN)));   // blank = blank proves no figure
    }

    /// <summary>
    /// 22 Dec, the gate refused "no row on either side" as not run. A group listed in <see cref="ProofRegistry.MayBeEmpty"/> that
    /// both sides declared and neither filled is "none on either side" (0 = 0), and only when the group its rows are drawn from was
    /// compared in the same run, on both sides, with rows, and matched. COVERS: that rule, each way it does not hold, the file's count,
    /// and that every listed group and the group it is drawn from are groups the live run compares. DOES NOT COVER: whether Deltek
    /// has such rows today (the live run's CHECK lines count them raw). A same-class fault it would NOT catch: both sides leaving
    /// the same rows out for the same wrong reason.
    /// </summary>
    [Fact]
    public void AnEmptyGroup_IsNoneOnEitherSide_OnlyWhenListed_AndTheRowsItIsDrawnFromMatched()
    {
        const string e = "9 Analytics / Performance Summary / ", G = e + "working, time corrections [h]", From = e + "working, hours on the job [h]";
        Assert.Equal(From, ProofRegistry.MayBeEmpty[G]);
        Assert.Equal(e + "Name [n]", ProofRegistry.MayBeEmpty[e + "Possible earlier ID [n]"]);
        Assert.All(ProofRegistry.MayBeEmpty, p => { Assert.Contains(p.Key, ProofRegistry.GroupList().Keys); Assert.Contains(p.Value, ProofRegistry.GroupList().Keys); });

        Figures Side(double? from, bool declared = true, double? own = null)
        {
            var f = new Figures();
            if (declared) f.Declare(G);
            if (own is double v) f.Put(G, "E1/J2", v);
            if (from is double h) { f.Put(From, "E1/J1", h); f.Put(From, "E2/J1", 3.0); }
            return f;
        }
        var none = DeltekProofResult.Judge(G, Side(8), Side(8));
        Assert.Equal(DeltekProofResult.NoneOnEitherSide, none.Result);
        Assert.Equal((0, 0), (none.AppRows, none.DeltekRows));
        Assert.Contains($"0 = 0", none.Why);
        Assert.Contains($"2 rows of '{From}'", none.Why);

        Assert.Equal(DeltekProofResult.NotReached, DeltekProofResult.Judge(G, Side(null), Side(null)).Result);          // the rows it is drawn from were not compared
        Assert.Equal(DeltekProofResult.NotReached, DeltekProofResult.Judge(G, Side(8), Side(9)).Result);                // they differ
        Assert.Equal(DeltekProofResult.NotReached, DeltekProofResult.Judge(G, Side(8, declared: false), Side(8)).Result);   // one side never named the group
        Assert.Equal(DeltekProofResult.NotReached, DeltekProofResult.Judge(G, Side(8), Side(8, declared: false)).Result);
        Assert.Equal(DeltekProofResult.Differs, DeltekProofResult.Judge(G, Side(8), Side(8, own: -2)).Result);          // a row on one side only
        Assert.Equal(DeltekProofResult.Matched, DeltekProofResult.Judge(G, Side(8, own: -2), Side(8, own: -2)).Result);
        var other = new Figures();
        other.Declare(From);                                                                                           // a group not listed stays not reached
        Assert.Equal(DeltekProofResult.NotReached, DeltekProofResult.Judge(From, other, other).Result);

        // The file counts it apart from matched, and a metric resting on it is not proved.
        var r = new DeltekProofResult(new Dictionary<string, int>());
        r.Add(none);
        r.Add(DeltekProofResult.Judge(From, Side(8), Side(8)));
        Assert.Equal(DeltekProofResult.NotReached, r.Metrics(new Dictionary<string, string[]> { ["M"] = new[] { G, From } }, new Dictionary<string, string>(), Array.Empty<string>()).Single().Status);
        Assert.Equal(DeltekProofResult.Proved, r.Metrics(new Dictionary<string, string[]> { ["M"] = new[] { From } }, new Dictionary<string, string>(), Array.Empty<string>()).Single().Status);
        var path = Path.Combine(Path.GetTempPath(), "kor-proof-result-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            r.Write(path);
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var counts = doc.RootElement.GetProperty("caseCounts");
            Assert.Equal((1, 1, 0), (counts.GetProperty("noneOnEitherSide").GetInt32(), counts.GetProperty("matched").GetInt32(), counts.GetProperty("notReached").GetInt32()));
            var row = doc.RootElement.GetProperty("cases").EnumerateArray().Single(c => c.GetProperty("group").GetString() == G);
            Assert.Equal(("none on either side", 0, 0), (row.GetProperty("result").GetString(), row.GetProperty("appRows").GetInt32(), row.GetProperty("deltekRows").GetInt32()));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void TheResultFile_IsReadBack_WithEverythingNotReached_BeforeAnyComparison()
    {
        var path = Path.Combine(Path.GetTempPath(), "kor-proof-result-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            new DeltekProofResult(ProofRegistry.GroupList()) { Replay = true }.Write(path);
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            Assert.Equal("replay", root.GetProperty("source").GetString());
            Assert.Matches("^[0-9a-f]{40}$", root.GetProperty("commit").GetString());
            Assert.Equal(0, root.GetProperty("caseCounts").GetProperty("matched").GetInt32());
            Assert.Equal(0, root.GetProperty("metricCounts").GetProperty("proved").GetInt32());
            Assert.All(root.GetProperty("cases").EnumerateArray(), c => Assert.Equal(DeltekProofResult.NotReached, c.GetProperty("result").GetString()));
            Assert.Equal(ProofRegistry.GroupList().Count, root.GetProperty("cases").GetArrayLength());
        }
        finally { File.Delete(path); }
    }

    /// <summary>
    /// Row 10707, the second gate of 23 Dec: "saved grades, first to last" has a row only for a person with two saved quarters scored by
    /// today's rule. When nobody has two, both sides are empty, which read as not run and refused the release. It may be empty on
    /// both sides when the group its rows are drawn from, "saved grades as shown" (every person's Status or Trajectory rows), was
    /// compared in the same run with rows and matched. COVERS: that rule and each way it does not hold. DOES NOT COVER: whether the
    /// saved rows are right, or whether an old-rule row passes for a new-rule one. A same-class fault it would NOT catch: both sides
    /// dropping the same valid quarter for the same wrong reason.
    /// </summary>
    [Fact]
    public void SavedGradesFirstToLast_MayBeEmptyOnBothSides_OnlyWhenTheGradesAsShownMatched()
    {
        const string e = "9 Analytics / Performance Summary / ", G = e + "saved grades, first to last, KOR rows [n]", From = e + "saved grades as shown, KOR rows [n]";
        Figures Side(string? status, string? change = null)
        {
            var f = new Figures();
            f.Declare(G);
            if (status is not null) { f.Text(From, "P1 Status", status); f.Text(From, "P2 Status", "Collecting data"); }
            if (change is not null) f.Text(G, "P1", change);
            return f;
        }
        var none = DeltekProofResult.Judge(G, Side("Collecting data"), Side("Collecting data"));
        Assert.Equal(DeltekProofResult.NoneOnEitherSide, none.Result);
        Assert.Contains($"2 rows of '{From}'", none.Why);
        Assert.Equal(DeltekProofResult.Differs, DeltekProofResult.Judge(G, Side("x", "70 to 80"), Side("x")).Result);            // empty on one side only still differs
        Assert.Equal(DeltekProofResult.Differs, DeltekProofResult.Judge(G, Side("x"), Side("x", "70 to 80")).Result);
        Assert.Equal(DeltekProofResult.NotReached, DeltekProofResult.Judge(G, Side("a"), Side("b")).Result);                     // the grades as shown differ
        Assert.Equal(DeltekProofResult.NotReached, DeltekProofResult.Judge(G, Side(null), Side(null)).Result);                   // the grades as shown were not compared
        Assert.Equal(DeltekProofResult.Matched, DeltekProofResult.Judge(G, Side("x", "70 to 80"), Side("x", "70 to 80")).Result);
    }

    /// <summary>
    /// Row 10707, the second gate of 23 Dec: an installed copy of the app saved this quarter's grades again between the proof's read
    /// of the table and the app side's read, so the two sides compared different rows and the run said "differs". The proof reads the
    /// saved grades a second time after the app side's capture and compares the rows and their values with its first read; a change
    /// is said in plain words in the result's stability line, which the release gate refuses on, as it does when Deltek changes.
    /// COVERS: the comparison (order ignored, values compared), the words, how they join Deltek's own line, and by source text that
    /// the live run takes the second read after the capture. DOES NOT COVER: the live read itself, or a change that is put back
    /// between the two reads. A same-class fault it would NOT catch: another KOR table read once by each side at different times.
    /// </summary>
    [Fact]
    public void SavedGradesThatChangeDuringTheRun_AreSaid_AndTheStabilityLineIsNoLongerUnchanged()
    {
        var live = File.ReadAllText(Path.Combine(Kor.Operations.App.Tests.XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", "Kor.Transmittals.App.Tests", "Financials", "DeltekProof", "DeltekProofLiveTests.cs"));
        var capture = live.IndexOf("App = await AppFigures.CaptureAsync(", StringComparison.Ordinal);
        var second = live.IndexOf("Prove1Raw.ChangedDuringTheRun(", StringComparison.Ordinal);
        Assert.True(capture > 0 && second > capture, "the live run does not read the saved grades again after the app side's capture");
        Assert.True(live.IndexOf("Stability = Prove1Raw.Stability(", StringComparison.Ordinal) > second, "the second read does not reach the result's stability line");

        // The comparison: the same rows in another order are the same; a value saved again is a change, said with its counts.
        var first = new[] { "P0013\t2026-10-01T00:00:00\t80\tB+\t78\t83", "P0013\t2026-07-01T00:00:00\t76\tB\t75\t77", "P0020\t2026-10-01T00:00:00\t68\tC+\t70\t66", "" };
        Assert.Null(Prove1Raw.ChangedDuringTheRun(first, first.Reverse()));
        var saved = first.Select(l => l.Replace("\t80\tB+\t78\t83", "\t74\tB\t78\t83", StringComparison.Ordinal)).ToArray();
        Assert.Equal("the saved grades changed during the run: run it again (3 rows at the first read, 3 at the second; 1 of the first are not in the second as they were, 1 of the second were not in the first)",
            Prove1Raw.ChangedDuringTheRun(first, saved));
        Assert.Contains("3 rows at the first read, 2 at the second", Prove1Raw.ChangedDuringTheRun(first, first.Take(2)));
        // The stability line: unchanged only when Deltek and the saved grades both are; the gate passes those words alone.
        Assert.Equal("Deltek did not change during the read", Prove1Raw.Stability("PR=1/2", "PR=1/2", null));
        Assert.Contains("Unchanged = \"Deltek did not change during the read\"", File.ReadAllText(Path.Combine(Kor.Operations.App.Tests.XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.Framework.Cli", "Program.ReleaseGate.cs")), StringComparison.Ordinal);
        var changed = Prove1Raw.Stability("PR=1/2", "PR=1/2", Prove1Raw.ChangedDuringTheRun(first, saved));
        Assert.StartsWith("the saved grades changed during the run: run it again", changed, StringComparison.Ordinal);
        Assert.Equal("DELTEK CHANGED during the read: before PR=1/2 | after PR=1/3", Prove1Raw.Stability("PR=1/2", "PR=1/3", null));
        Assert.Equal("DELTEK CHANGED during the read: before PR=1/2 | after PR=1/3 | " + changed, Prove1Raw.Stability("PR=1/2", "PR=1/3", changed));
    }
}
