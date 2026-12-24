#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Kor.Operations.Tests.Financials;
using Kor.Operations.Tests.Financials.Executive;
using Xunit;
using Xunit.Abstractions;
using LedgerRow = Kor.Operations.Financials.GlProfitLossService.LedgerTransactionDrilldownRow;
using PartnerRow = Kor.Operations.Financials.BilledFinancialsService.PartnerBilledRevenueRow;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>Runs only with a kept read to replay (KOR_PROOF_CACHE names its folder); skipped, and said so, without one. It reads no database.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class KeptReadFactAttribute : FactAttribute
{
    public KeptReadFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("KOR_PROOF_CACHE") is not { Length: > 0 } dir || !File.Exists(Path.Combine(dir, "meta.txt"))) Skip = "Needs a kept read: set KOR_PROOF_CACHE to its folder.";
    }
}

/// <summary>
/// Third Codex review, package 4: the Deltek proof's half (the gate's half is ReleaseGateTests). Offline, on a few made-up rows.
/// THE CLASS (K12), in one sentence: a proof can pass without the read or the comparison it claims. EveryProofMutation_IsRefusedOrNamed is
/// its check: one wrong thing at a time on one side of an offline replay, each of which must end as "differs", "not reached" or "not proved".
/// COMPARES: what DeltekProofResult and Settlement say of each mutation. The rows' own tests below run the independent side
/// (Independent.Only) on raw rows, beside the app's own view models and services where those can be built without Deltek.
/// DOES NOT COMPARE: any live figure, and the app's SQL.
/// A same-class fault it would NOT catch: a figure both sides work out the same wrong way, or a producer that writes a consistent, wrong file.
/// KnownOpen (row, file, package): none; the class has no instance outside this package. 2-32 needs a trial balance from accounting and has no test.
/// </summary>
public sealed class ThirdReviewPackage4Tests
{
    private readonly ITestOutputHelper _out;
    public ThirdReviewPackage4Tests(ITestOutputHelper output) => _out = output;

    private const string G = "1 Overview / Hot list / Total Fees [$]", H = "4 Clients / Lifetime Fee [$]", Active = "1 Overview / All active / ";
    private static readonly DateTime Today = new(2026, 12, 23);
    private static readonly string[] Ledger = { "LedgerAP: 61 rows came, 0 went" }, Quiet = Array.Empty<string>();

    // ---- made-up reads, by the part of the app that wrote them ----
    private static Figures Side(string? part, params (string Group, double Value)[] rows)
    {
        var f = new Figures { Part = part };
        foreach (var (g, v) in rows) f.One(g, v);
        if (part is not null) f.Parts.Add((part, 1));
        return f;
    }
    private static Settlement.Reading Read(string? part, string[] moved, params (string Group, double App, double Before, double After)[] rows)
        => new(Side(part, rows.Select(r => (r.Group, r.App)).ToArray()), Side(null, rows.Select(r => (r.Group, r.Before)).ToArray()), Side(null, rows.Select(r => (r.Group, r.After)).ToArray()), moved);
    private static Settlement Settle(Settlement.Reading first, params Settlement.Reading[] again)
        => Settlement.RunAsync(first, (round, cases) => Task.FromResult<IReadOnlyList<Settlement.Batch>>(new[] { new Settlement.Batch(cases.ToHashSet(), again[round - 1]) }), _ => null).GetAwaiter().GetResult();
    private static string Judged(string group, Settlement s) => DeltekProofResult.Judge(group, s).Result;
    private static string Compared(string group, double app, double own) => DeltekProofResult.Judge(group, Side(null, (group, app)), Side(null, (group, own))).Result;

    // ---- made-up raw tables ----
    private sealed class Raw : IDisposable
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("kor-proof-raw").FullName;
        private readonly Dictionary<string, List<string>> _rows = new[]
        {
            "PR", "Custom", "EM", "EMCompany", "PRSummary", "AR", "Client", "LedgerAR", "LedgerAP", "LedgerEX", "LedgerMisc", "GLSummary", "Time", "GLParentHeading", "GLParentGroup", "GLParentDetail",
            "GLGroupDetail", "GLGroup", "P2Time", "P2LedgerAR", "P2LedgerAP", "P2LedgerEX", "P2LedgerMisc", "P2Vendors", "P2Custom", "Bank",
        }.ToDictionary(t => t, _ => new List<string>());
        private static string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        private static string D(DateTime d) => d.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        internal void Row(string table, params string[] cells) => _rows[table].Add(string.Join("\t", cells));
        internal void Job(string w1, double? fee, string org = "CAD", string principal = "", string client = "", string? name = null)
            => Row("PR", w1, "", "", name ?? "Job " + w1, "A", "", principal, org, fee is double v ? N(v) : "", "", "", client, "~WDEF~", "R");
        /// <summary>An invoice, as a positive amount billed.</summary>
        internal void Invoice(string w1, int period, double billed) => Row("LedgerAR", w1, period.ToString(CultureInfo.InvariantCulture), "IN", "4001.00", "CAD", N(-billed), D(new DateTime(period / 100, period % 100, 5)), "INV" + period, "N", "", "");
        internal void Hours(string w1, string code, double hours, double amount = 0) => Row("Time", "E1", w1, code, D(new DateTime(2026, 12, 1)), N(hours), "0", "0", N(amount), "0", "0", "0", "A");
        internal void Posted(string w1, int period, double fee) => Row("PRSummary", w1, "", "", period.ToString(CultureInfo.InvariantCulture), N(fee), N(fee), N(fee), "0", "0", "0");
        internal Independent On(DateTime today)
        {
            foreach (var (t, rows) in _rows) File.WriteAllLines(Path.Combine(_dir, t + ".tsv"), rows);
            return new Independent(RawDeltek.FromFolder(_dir), today) { UsdRates = OurRates() };
        }
        public void Dispose() => Directory.Delete(_dir, recursive: true);
    }

    /// <summary>A rate a weekday from January 2024 to 14 January 2027, another each year; 2025 has the accountants' final.</summary>
    private static readonly List<(DateTime Day, decimal Rate)> Days = Enumerable.Range(0, 1110).Select(i => new DateTime(2024, 1, 1).AddDays(i)).Where(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
        .Select(d => (d, d.Year switch { 2024 => 1.36m, 2025 => 1.39m, 2026 => 1.40m, _ => 1.42m })).ToList();
    private static Independent.OwnRates OurRates() => Independent.OwnRates.From(Days, new[] { (2025, 1.3985m) });
    private static FxRates AppRates(DateTime today) => FxRates.Build(Days.Select(d => new FxDailyRate(DateOnly.FromDateTime(d.Day), d.Rate)), new[] { new FxYearFinalRate(2025, 1.3985m, "test") }, FxConfiguredRates.From(new FinancialsOptions()), DateOnly.FromDateTime(today));

    private void AllMatch(Figures app, Figures own, Func<string, bool> which, int atLeast)
    {
        var groups = app.Groups.Keys.Union(own.Groups.Keys).Where(which).OrderBy(g => g, StringComparer.Ordinal).ToList();
        var bad = groups.Select(g => DeltekProofResult.Judge(g, app, own)).Where(c => c.Result != DeltekProofResult.Matched)
            .Select(c => $"{c.Group}: {c.Result} {c.Why} {string.Join("; ", Figures.Compare(c.Group, app, own).Examples.Take(3))}").ToList();
        _out.WriteLine($"{groups.Count - bad.Count} of {groups.Count} groups match");
        Assert.True(groups.Count >= atLeast && bad.Count == 0, $"{groups.Count} groups, {bad.Count} do not match:\n  " + string.Join("\n  ", bad));
    }

    // ==================== the class check ====================
    [Fact]
    public void EveryProofMutation_IsRefusedOrNamed()
    {
        const string percent = "2 Executive / firm-wide / Utilization as shown [%1]", dollars = "2 Executive / firm-wide / Cash Position as shown [$0]", stray = "9 Analytics / anything, not in Deltek [n]";
        string Proved(params (string Group, double Value)[] rows)
        {
            var r = new DeltekProofResult(new Dictionary<string, int>());
            foreach (var g in rows.Select(x => x.Group)) r.Add(DeltekProofResult.Judge(g, Side(null, rows), Side(null, rows)));
            return r.Metrics(new Dictionary<string, string[]> { ["M"] = rows.Select(x => ProofRegistry.Pattern(x.Group)).ToArray() }, new Dictionary<string, string>(), Array.Empty<string>()).Single().Status;
        }
        Figures Ties(bool own, decimal posted)
        {
            var f = new Figures();
            if (own) Independent.Ties(f, "p / ", Independent.PostedOnly(new Dictionary<string, decimal> { ["10/202612"] = posted }, Array.Empty<string>()));
            else AppFigures.Ties(f, "p / ", AppFigures.TiesOf(new[] { ("10/202612", (IReadOnlyList<LedgerRow>)Array.Empty<LedgerRow>(), posted) }));
            return f;
        }
        var good = new[] { DeltekProofResult.Matched, DeltekProofResult.Proved, DeltekProofResult.NoneOnEitherSide, DeltekProofResult.CannotBeProved };
        var mutations = new (string Row, string Name, Func<string> Says)[]
        {
            ("P3.2", "a total settled on the first read, then its details moved and the app's total did not", () => Judged(G, Settle(Read("Overview", Ledger, (G, 100, 100, 100), (H, 100, 100, 110)), Read("Overview", Quiet, (G, 100, 110, 110), (H, 110, 110, 110)), Read("Overview", Quiet, (G, 100, 110, 110)), Read("Overview", Quiet, (G, 100, 110, 110))))),
            ("P3.3", "a difference that vanishes with nothing moved", () => Judged(G, Settle(Read(null, Quiet, (G, 11, 10, 10)), Read(null, Quiet, (G, 10, 10, 10))))),
            ("P3.4", "a group that vanished from both sides", () => { var s = Settle(Read(null, Ledger, (G, 1, 1, 2)), Read(null, Quiet), Read(null, Quiet), Read(null, Quiet)); return s.Names.Contains(G) ? Judged(G, s) : DeltekProofResult.Matched; }),
            ("P4", "a value moved by 0.05 of a point", () => Compared(percent, 0.100, 0.1005005)),
            ("P4", "a value moved by 40 cents across a whole dollar", () => Compared(dollars, 100.3, 100.7)),
            ("P4", "one figure of a metric blank everywhere", () => Proved((G, 5), (H, double.NaN))),
            ("P2a", "a case that calls itself 'not in Deltek' off the list", () => DeltekProofResult.Judge(stray, Side(null, (stray, 5)), new Figures()).Result),
            ("P5", "a case the settlement holds no word on", () => { var s = Settle(Read(null, Quiet, (G, 5, 5, 5))); s.App.One(H, 7.0); s.Own.One(H, 7.0); return Judged(H, s); }),
            ("P6", "a posted line with no ledger row, hidden by the app", () => DeltekProofResult.Judge("p / " + Independent.UnexplainedCount, Ties(false, 0m), Ties(true, 100m)).Result),
            ("2-33a", "the rates of the settings behind one read of a side", () => Figures.RatesRead.Worst(new[] { new Figures.RatesRead("stored", 700, 1), new Figures.RatesRead("configured", 0, 0) }).Source == "stored" ? DeltekProofResult.Matched : "named"),
        };
        var passed = mutations.Where(m => good.Contains(m.Says())).Select(m => $"{m.Row} | {m.Name} | {m.Says()}").ToList();
        Assert.True(passed.Count == 0, $"{passed.Count} of {mutations.Length} mutations pass:\n  " + string.Join("\n  ", passed));
        // what they start from passes
        Assert.Equal(DeltekProofResult.Matched, Compared(percent, 0.100, 0.1004));
        Assert.Equal(DeltekProofResult.Proved, Proved((G, 5), (H, 7)));
        Assert.Equal(DeltekProofResult.Matched, DeltekProofResult.Judge("p / " + Independent.UnexplainedAmount, Ties(false, 100m), Ties(true, 100m)).Result);
    }

    // ==================== how a case is settled ====================
    /// <summary>P3.2. A total is held to the read its details settled on; a busy hour in which it only ever moved is no difference.</summary>
    [Fact]
    public void ATotalSettledFirst_IsJudgedAgainOnTheReadThatSettlesItsDetails()
    {
        // the app follows: both settle, and the pair kept is the later one
        var follows = Settle(Read("Overview", Ledger, (G, 100, 100, 100), (H, 100, 100, 110)), Read("Overview", Quiet, (G, 110, 110, 110), (H, 110, 110, 110)));
        Assert.Equal((DeltekProofResult.Matched, DeltekProofResult.Matched), (Judged(G, follows), Judged(H, follows)));
        Assert.Equal(110, follows.App.Groups[G][""]);
        Assert.Equal((2, 1, 1, 0), (follows.Reads[0].CasesRead, follows.Reads[0].CasesLeft, follows.Reads[1].CasesRead, follows.Reads[1].CasesLeft));
        // its total moves under every read, and never stood still against the app: the settled pair stands
        var busy = Settle(Read("Overview", Ledger, (G, 100, 100, 100), (H, 100, 100, 110)), Read("Overview", Ledger, (G, 110, 110, 120), (H, 110, 110, 110)),
            Read("Overview", Ledger, (G, 120, 120, 130)), Read("Overview", Ledger, (G, 130, 130, 140)));
        Assert.Equal((DeltekProofResult.Matched, Settlement.FirstRead, 100.0), (Judged(G, busy), busy.Cases[G].How, busy.App.Groups[G][""]));
        Assert.Contains("while its own figure was moving", busy.Cases[G].Why, StringComparison.Ordinal);
        // but one read in which Deltek stood still and the app gave another figure is held against it, even in a busy hour
        Assert.Equal(DeltekProofResult.Differs, Judged(G, Settle(Read("Overview", Ledger, (G, 100, 100, 100), (H, 100, 100, 110)), Read("Overview", Ledger, (G, 100, 110, 110), (H, 110, 110, 110)),
            Read("Overview", Ledger, (G, 100, 110, 120)), Read("Overview", Ledger, (G, 100, 120, 130)))));
        // a case another part wrote too is not judged on half of its rows
        var half = Read("Overview", Ledger, (G, 100, 100, 100), (H, 100, 100, 110));
        half.App.WrittenBy[G].Add("Executive");
        Assert.Equal(DeltekProofResult.Matched, Judged(G, Settle(half, Read("Overview", Quiet, (G, 40, 110, 110), (H, 110, 110, 110)))));
    }

    /// <summary>P3.3's second half: a change of the rate tables alone earns the zero-by-rule count another read. P3.4: the trail is kept, and a vanished case is named.</summary>
    [Fact]
    public void TheRateTables_CountForTheZeroByRuleCase_AndAVanishedCaseIsNamedWithItsReads()
    {
        const string pages = "1 Overview / project page / pages whose total differs from the Overview [n]";
        var rates = new[] { "fxrates (the US dollar rates): 1 rows came, 0 went" };
        Assert.Equal(DeltekProofResult.Matched, Judged(pages, Settle(Read(null, rates, (pages, 1, 0, 0)), Read(null, rates, (pages, 1, 0, 0)), Read(null, Quiet, (pages, 0, 0, 0)))));

        var s = Settle(Read(null, Ledger, (G, 1, 1, 2)), Read(null, Quiet), Read(null, Quiet), Read(null, Quiet));
        Assert.Contains(G, s.Names);
        var c = DeltekProofResult.Judge(G, s);
        Assert.Equal((G, DeltekProofResult.NotReached), (c.Group, c.Result));
        Assert.Equal(new[] { "read 0", "read 1", "read 2", "read 3" }, s.Trail[G].Select(t => t[..6]));
        var path = Path.Combine(Path.GetTempPath(), "kor-proof-result-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var r = new DeltekProofResult(new Dictionary<string, int>()) { Settled = s };
            r.Add(c);
            r.Write(path);
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            Assert.Equal(4, doc.RootElement.GetProperty("cases")[0].GetProperty("trail").GetArrayLength());
        }
        finally { File.Delete(path); }
    }

    /// <summary>P4. What a reader would see differ differs; what only adding in another order leaves does not, at the edge both ways.</summary>
    [Fact]
    public void AFigureAsShown_IsComparedAsShown_AndARoundingEdgeIsNotADifference()
    {
        const string percent = "2 Executive / firm-wide / Utilization as shown [%1]", dollars = "2 Executive / firm-wide / Cash Position as shown [$0]", two = "2 Executive / firm-wide / Net Multiplier as shown [2dp]";
        Assert.Equal(DeltekProofResult.Differs, Compared(percent, 0.100, 0.1005005));                 // 10.0% against 10.05005%, which reads 10.1%
        foreach (var edge in new[] { 0.1005 - 1e-13, 0.1005, 0.1005 + 1e-13 })                        // 10.05%, less and more a double's noise
            foreach (var shown in new[] { 0.100, 0.101 }) Assert.Equal(DeltekProofResult.Matched, Compared(percent, shown, edge));
        Assert.Equal(DeltekProofResult.Matched, Compared(dollars, 1234, 1234.49));
        Assert.Equal(DeltekProofResult.Differs, Compared(dollars, 1234, 1234.5000004));               // it passed: half a dollar and a little
        Assert.Equal(DeltekProofResult.Matched, Compared(two, 2.31, 2.305));
        Assert.Equal(DeltekProofResult.Differs, Compared(two, 2.31, 2.3049));
        Assert.False(Settlement.Same(H, Side(null, (H, 20_000_000)), Side(null, (H, 20_000_000.002))));   // a move of a fifth of a cent in 20 million is a move
        Assert.True(Settlement.Same(H, Side(null, (H, 0.1 + 0.2 + 0.3)), Side(null, (H, 0.3 + 0.2 + 0.1))));
    }

    /// <summary>P4. A metric rests on every one of its figures; a figure blank in one scope only (the runway of the hot list) is still proved.</summary>
    [Fact]
    public void AMetricNeedsAValueInEachOfItsFigures()
    {
        const string hot = "5 Forecast / Hot list / Months of runway, KOR method [r]", all = "5 Forecast / All active / Months of runway, KOR method [r]", pattern = "5 Forecast / {scope} / Months of runway, KOR method [r]";
        DeltekProofResult.Metric Of(double inAll, params string[] groups)
        {
            var r = new DeltekProofResult(new Dictionary<string, int>());
            var f = Side(null, (hot, double.NaN), (all, inAll), (H, 5));
            foreach (var g in f.Groups.Keys) r.Add(DeltekProofResult.Judge(g, f, f));
            return r.Metrics(new Dictionary<string, string[]> { ["M"] = groups }, new Dictionary<string, string>(), Array.Empty<string>()).Single();
        }
        Assert.Equal(DeltekProofResult.Proved, Of(3.5, pattern, H).Status);
        var blank = Of(double.NaN, pattern, H);
        Assert.Equal((DeltekProofResult.NotReached, "every row compared was blank: " + pattern), (blank.Status, blank.Why));
    }

    /// <summary>P4, on the registry's own metrics: in February the Billed tab has no prior month, and a quiet burn alert lists no job; both are blank by
    /// rule and their metrics are still proved by their other figures. Blank everywhere proves nothing, and no other figure is excused.</summary>
    [Fact]
    public void AFigureBlankByRule_DoesNotUnproveItsMetric_AndNoOtherIsExcused()
    {
        string Status(string metric, params string[] blank)
        {
            var r = new DeltekProofResult(new Dictionary<string, int>());
            foreach (var g in ProofRegistry.Proofs[metric]) r.Add(new DeltekProofResult.Case(g, g, DeltekProofResult.Matched, 1, 1, 0, blank.Contains(g) ? 0 : 1, ""));
            return r.Metrics(ProofRegistry.Proofs.Where(p => p.Key == metric).ToDictionary(p => p.Key, p => p.Value), new Dictionary<string, string>(), Array.Empty<string>()).Single().Status;
        }
        const string billed = "3 Billed P&L / {org} / column ", gl = "3 GL P&L / {org} / column ";
        foreach (var (metric, column) in new[] { ("GlPnL_Prior", "Prior [$]"), ("GlPnL_MoM", "MoM [$]"), ("GlPnL_MoMPct", "MoMPct [r]"), ("GlPnL_TTM", "TTM [$]") })
        {
            Assert.Equal(DeltekProofResult.Proved, Status(metric, billed + column));
            Assert.Equal(DeltekProofResult.NotReached, Status(metric, gl + column));                       // the posted tab always has them
            Assert.Equal(DeltekProofResult.NotReached, Status(metric, billed + column, gl + column));
        }
        Assert.Equal(DeltekProofResult.Proved, Status("Alert_BillingLaggingBurn", "2 Executive / {scope} / Alert Billing Lagging Burn, jobs listed [n]"));
        Assert.Equal(DeltekProofResult.NotReached, Status("Alert_BillingLaggingBurn", "2 Executive / {scope} / Alert Billing Lagging Burn, shown or not [n]"));
        Assert.All(ProofRegistry.BlankByRule.Keys, g => Assert.Contains(ProofRegistry.Proofs.Values, groups => groups.Contains(g) && groups.Any(o => !ProofRegistry.BlankByRule.ContainsKey(o))));
    }

    // ==================== the lists and the words ====================
    /// <summary>P1, P2a. The gate reads proof-groups.txt and proof-metrics.txt and holds two lists of names of its own: each is the registry's.</summary>
    [Fact]
    public void TheTwoCheckedInLists_AreTheRegistrys_AndTheGatesNamesAreToo()
    {
        Assert.Equal(ProofRegistry.MetricList().OrderBy(l => l, StringComparer.Ordinal), File.ReadAllLines(ProofRegistry.MetricListPath).Where(l => l.Length > 0 && l[0] != '#').OrderBy(l => l, StringComparer.Ordinal));
        var gate = File.ReadAllText(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.Framework.Cli", "Program.ReleaseGate.cs"));
        string[] Held(string list)
        {
            var from = gate.IndexOf(list + " = new[]", StringComparison.Ordinal);
            return gate[from..gate.IndexOf("};", from, StringComparison.Ordinal)].Split('"').Where((_, i) => i % 2 == 1).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        }
        Assert.Equal(ProofRegistry.NotKeptInDeltek.OrderBy(n => n, StringComparer.Ordinal), Held("NotKeptInDeltek"));
        Assert.Equal(ProofRegistry.MayBeEmpty.Keys.OrderBy(n => n, StringComparer.Ordinal), Held("MayBeEmpty"));
        Assert.All(ProofRegistry.NotKeptInDeltek, n => Assert.Contains(n, ProofRegistry.GroupList().Keys));
        Assert.Contains("ResultSchema = 3;", gate, StringComparison.Ordinal);
        Assert.Contains($"StoredRates = \"{Figures.RatesRead.Stored}\"", gate, StringComparison.Ordinal);
    }

    /// <summary>2-21a, 2-24, 2-29, 2-30: what the registry files a metric under, and what its reasons say.</summary>
    [Fact]
    public void TheRegistry_FilesWhatTheScreenShows_AndSaysHowOftenKorSaves()
    {
        const string ov = "1 Overview / {scope} / ";
        foreach (var g in new[] { "Hours left [h]", "Hours over [h]" }) Assert.Contains(ov + g, ProofRegistry.Proofs["HoursRemaining"]);
        Assert.Equal(new[] { ov + "Team Days Remaining [d]" }, ProofRegistry.Proofs["TeamDaysRemaining"]);   // days, not hours
        Assert.Contains("6 Partner / {year} / {grid} / job label [n]", ProofRegistry.Proofs["BM_Label"]);
        foreach (var key in new[] { "PortfolioTrend", "Exec_DeliveryRiskCriticalCount" })
        {
            Assert.DoesNotContain("once a week", ProofRegistry.Reasons[key], StringComparison.Ordinal);
            Assert.Contains("once a day", ProofRegistry.Reasons[key], StringComparison.Ordinal);
            Assert.Contains("last save of each week", ProofRegistry.Reasons[key], StringComparison.Ordinal);
        }
        Assert.Contains("it shows whenever a US dollar amount is on the page, and says provisional while the rate of any year holding one is", ProofRegistry.Reasons["BM_FxProvisional"], StringComparison.Ordinal);
        Assert.Contains("Nothing compares the badge itself.", ProofRegistry.Reasons["BM_FxProvisional"], StringComparison.Ordinal);
    }

    /// <summary>2-28. The screen's text is read in the culture it was written in.</summary>
    [Theory]
    [InlineData("en-CA", "$1,234.50", 1234.5)]
    [InlineData("en-CA", "-$1,234", -1234.0)]
    [InlineData("en-CA", "71.4%", 0.714)]
    [InlineData("en-CA", "61 days", 61.0)]
    [InlineData("fr-CA", "1\u00A0234,5", 1234.5)]
    [InlineData("fr-CA", "1 234,5", 1234.5)]
    [InlineData("fr-CA", "12 %", 0.12)]
    [InlineData("fr-CA", "12,5\u00A0%", 0.125)]
    [InlineData("fr-CA", "\u2014", null)]
    public void AShownNumber_IsReadInTheScreensCulture(string culture, string text, double? expected)
    {
        var was = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            var read = AppFigures.Shown(text);
            Assert.Equal(expected is null, read is null);
            if (expected is double e) Assert.Equal(e, read!.Value, 9);
        }
        finally { CultureInfo.CurrentCulture = was; }
    }

    /// <summary>2-21c. A page is counted by the two numbers, not by the words it writes from a dollar up.</summary>
    [Fact]
    public void APageApartByLessThanADollar_IsCounted()
    {
        Assert.True(AppFigures.DiffersFromTheOverview("$100", 100.99));
        Assert.True(AppFigures.DiffersFromTheOverview("$102  (Overview: $100)", 100));
        Assert.True(AppFigures.DiffersFromTheOverview("\u2014", 100));
        Assert.False(AppFigures.DiffersFromTheOverview("$100  (includes $20 billed past the fee)", 100.2));
    }

    // ==================== the independent side on raw rows ====================
    /// <summary>2-21b. Each driver's order, kind and every figure in its sentence, the page's own sentences against the raw rows.</summary>
    [Fact]
    public void TheRiskDrivers_AreComparedByOrderAndByTheirFigures()
    {
        using var raw = new Raw();
        void Job(string w1, double? fee, double eng, double draft, double billed)
        {
            raw.Job(w1, fee);
            raw.Hours(w1, "10", eng);
            raw.Hours(w1, "20", draft);
            if (billed != 0) raw.Invoice(w1, 202611, billed);
        }
        Job("30001-01", 18_500, 80, 50, 0);        // critical, both disciplines over
        Job("30002-01", 18_500, 10, 0, 20_000);    // billed past the fee
        Job("30003-01", null, 5.26, 0, 0);         // no budget: the hours spent
        Job("30004-01", 18_500, 50, 40, 18_000);   // watch, few hours left
        Job("30005-01", 18_500, 60, 10, 18_500);   // watch, engineering over
        Job("30006-01", 18_500, 1, 0, 18_500);     // nothing to say
        var own = raw.On(Today).Only("Overview");
        double Of(string group, string w1) => own.Groups[Active + group][w1];
        FinancialsSnapshot App(double engOfTheFirst = 80)
        {
            var rows = Enumerable.Range(1, 6).Select(i => $"3000{i}-01").Select(w => new FinancialsProjectRow
            {
                Wbs1 = w, Org = "CAD", Fee = w == "30003-01" ? 0 : 18_500, FeeBilled = Of("grid Fee Billed [$]", w), EngHrs = w == "30001-01" ? engOfTheFirst : Of("grid Eng hours [h]", w), DraftHrs = Of("grid Draft hours [h]", w),
                EngBudget = Of("grid Eng Budget [h]", w), DraftBudget = Of("grid Draft Budget [h]", w),
            }).ToList();
            return new FinancialsSnapshot { Rows = rows, Headline = FinancialsHeadlineCalculator.Compute(rows) };
        }
        var app = new Figures();
        AppFigures.OverviewDetails(app, "All active", App());
        AllMatch(app, own, g => g.Contains("Risk Drivers", StringComparison.Ordinal), 4);
        Assert.Contains("30001-01/2 = engineering over budget", own.Groups[Active + "detail Risk Drivers listed [n]"].Keys);
        Assert.Contains("30001-01/3 = drafting over budget", own.Groups[Active + "detail Risk Drivers listed [n]"].Keys);
        Assert.Equal(5.3, own.Groups[Active + AppFigures.DriverHours]["30003-01/1/1"], 6);
        // one hour more on the app's side: the same drivers in the same order, and another figure in a sentence
        var wrong = new Figures();
        AppFigures.OverviewDetails(wrong, "All active", App(engOfTheFirst: 81));
        Assert.Equal(DeltekProofResult.Matched, DeltekProofResult.Judge(Active + "detail Risk Drivers listed [n]", wrong, own).Result);
        Assert.Equal(DeltekProofResult.Differs, DeltekProofResult.Judge(Active + AppFigures.DriverShares, wrong, own).Result);
        // two drivers the other way round are other rows
        var turned = new Figures();
        AppFigures.RiskDrivers(turned, "p / ", "1", new[] { "Drafting hours are 19% over budget.", "Engineering hours are 38% over budget." }, "");
        Assert.Equal(new[] { "1/1 = drafting over budget", "1/2 = engineering over budget" }, turned.Groups["p / detail Risk Drivers listed [n]"].Keys);
        Prove1OfflineTests.AllListed(app);
    }

    /// <summary>2-21d. No client invoice: 24 months at nothing, ending at the last calendar month, as the screen draws it.</summary>
    [Fact]
    public void WithNoInvoices_TheForecastIsEmpty_AndDoesNotThrow()
    {
        using var raw = new Raw();
        raw.Job("30001-01", 18_500);
        var f = raw.On(Today).Only("Forecast");
        var chart = f.Groups["5 Forecast / All active / chart, months billed [$]"];
        Assert.Equal((24, "202611", 0.0), (chart.Count, chart.Keys.Max(), chart.Values.Sum()));
        Assert.Equal(18_500, f.Groups["5 Forecast / All active / Backlog [$]"][""], 2);
        Assert.True(double.IsNaN(f.Groups["5 Forecast / All active / Months of runway, KOR method [r]"][""]));   // no pace: a dash, not infinity
    }

    /// <summary>2-22. A code that is no number is named and is in no column; a ninth code is in no hours and no cost, as on the Overview.</summary>
    [Fact]
    public void ALabourCodeOutsideTheEight_IsNamed_AndIsInNoFigure()
    {
        using var raw = new Raw();
        raw.Job("30001-01", 18_500);
        raw.Invoice("30001-01", 202611, 1000);
        raw.Hours("30001-01", "10", 10, amount: 100);
        raw.Hours("30001-01", "15", 7, amount: 700);
        raw.Hours("30001-01", "X", 3, amount: 300);
        raw.Hours("30001-01", "10.0000", 0, amount: 100);   // a number however Deltek writes it
        var own = raw.On(Today);
        Assert.Equal(new[] { ("15", 1), ("X", 1) }, own.OddCodes.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => (c.Key, c.Value)));
        var f = own.Only("Overview");
        Assert.Equal(10, f.Groups[Active + "grid Eng hours [h]"]["30001-01"]);
        Assert.Equal(1000.0 / 200, f.Groups[Active + "grid Multiplier [r]"]["30001-01"], 9);          // cost 200: the 700 on code 15 is not in it
        Assert.Equal(1000.0 / 10, f.Groups[Active + "grid Billed/Hours [$]"]["30001-01"], 9);
        Assert.Equal(new[] { 10, 0, RawDeltek.NotACode, RawDeltek.NotACode }, new[] { " 10 ", "", "X", "10.5" }.Select(RawDeltek.Code));
        Assert.Contains("timesheet lines on a labour code that is none of the eight", File.ReadAllText(Path.Combine(Path.GetDirectoryName(ProofRegistry.GroupListPath)!, "Independent.Quality.cs")), StringComparison.Ordinal);
    }

    /// <summary>2-23. 100 posted and -100 not yet posted is a client with billing, listed as the app lists it; and no client with a name is no top client.</summary>
    [Fact]
    public void AClientWhosePostedAndPendingBillingCancel_IsListed_AndNoNamedClientDoesNotThrow()
    {
        using var raw = new Raw();
        raw.Job("30001-01", 0, client: "C1");
        raw.Invoice("30001-01", 202610, 100);
        raw.Posted("30001-01", 202610, 100);      // Deltek has posted October, and not November
        raw.Invoice("30001-01", 202611, -100);
        raw.Job("30002-01", 0, client: "C2");     // nothing at all: not listed, on either side
        var f = raw.On(Today).Only("Clients");
        Assert.Equal(new[] { "C1" }, f.Groups["4 Clients / grid Billed [$]"].Keys);
        Assert.Equal((0.0, 0.0), (f.Groups["4 Clients / Top client fee [$]"][""], f.Groups["4 Clients / Top client % of total [r]"][""]));
        Assert.Contains("top = \u2014", f.Groups["4 Clients / Top client name [n]"].Keys);
    }

    /// <summary>2-25. With nothing to divide by, both sides are blank where the screen shows a dash.</summary>
    [Fact]
    public void ZeroFeesBudgetAndPeople_GiveBlankOnBothSides()
    {
        using var raw = new Raw();
        raw.Job("30001-01", null);
        var own = raw.On(Today).Only("Overview");
        var app = new Figures();
        AppFigures.Headline(app, Active, FinancialsHeadlineCalculator.Compute(new List<FinancialsProjectRow> { new() { Wbs1 = "30001-01", Org = "CAD", Stage = "~WDEF~", ChargeType = "R" } }));
        foreach (var g in new[] { "% Fee Unbilled [r]", "% Hours Spent [r]", "Team Days Remaining [d]" }) Assert.True(double.IsNaN(own.Groups[Active + g][""]) && double.IsNaN(app.Groups[Active + g][""]), g);
        AllMatch(app, own, app.Groups.ContainsKey, 18);
    }

    /// <summary>2-26. The range the window selects is the one the proof's own side states.</summary>
    [Fact]
    public void ThePnlWindowsDefaultRanges_AreTheStatedOnes()
    {
        var day = DateTime.Today;
        Assert.Equal(Independent.BilledRange(day), AppFigures.BilledDefault(new FinancialsOptions()));
        Assert.Equal(Independent.GlRange(day), AppFigures.GlDefault(new FinancialsOptions()));
        Assert.Equal((new DateTime(2026, 1, 1), new DateTime(2026, 12, 31)), Independent.BilledRange(new DateTime(2027, 1, 15)));
        Assert.Equal((new DateTime(2025, 12, 1), new DateTime(2026, 11, 30)), Independent.GlRange(Today));
        var folder = Path.GetDirectoryName(ProofRegistry.GroupListPath)!;
        Assert.All(Directory.GetFiles(folder, "Independent*.cs"), file => Assert.DoesNotMatch(@"AppFigures\.\w+Default\(", File.ReadAllText(file)));   // it takes no date from the app's side
    }

    /// <summary>2-27a. Fees that add up to nothing, and 900 hours on a job with no budget: at 70% of the budgeted hours the alert fires on both
    /// sides, and at 50% on neither (this side counted the 900 as burnt).</summary>
    [Theory]
    [InlineData(70, 1.0)]
    [InlineData(50, 0.0)]
    public void TheBurnAlert_WithFeesOfNothing_IsTheSameOnBothSides(double hours, double shown)
    {
        using var raw = new Raw();
        raw.Job("30001-01", 18_500);
        raw.Hours("30001-01", "10", hours);
        raw.Posted("30001-01", 202611, 0);
        raw.Job("30002-01", -18_500);
        raw.Invoice("30002-01", 202611, -18_500);
        raw.Hours("30002-01", "10", 900);          // hours on a job with no budget are burnt from none
        var own = raw.On(Today).Only("Executive");
        var app = new Figures();
        AppFigures.BurnAlert(app, "2 Executive / All active / ", ExecutiveSummaryTestSupport.Build(SyntheticSnapshot.WithProjects(("30001-01", "One", 18_500, 0, hours, 100, "CAD"), ("30002-01", "Two", -18_500, -18_500, 900, 0, "CAD"))));
        AllMatch(app, own, app.Groups.ContainsKey, 2);
        Assert.Equal(shown, own.Groups["2 Executive / All active / Alert Billing Lagging Burn, shown or not [n]"][""]);
        Assert.Equal(shown == 1 ? 1 : double.NaN, own.Groups["2 Executive / All active / Alert Billing Lagging Burn, jobs listed [n]"][""]);
    }

    /// <summary>The staff periods of a day, worked out on this side, are the ones the page's picker offers, and the checked-in list is read as
    /// that many: from 1 to 27 January there is no Year to date, and the live run and the gate expected six on every day.</summary>
    [Theory]
    [InlineData(2027, 1, 1, 5)]
    [InlineData(2027, 1, 27, 5)]
    [InlineData(2027, 1, 28, 6)]
    [InlineData(2027, 2, 1, 6)]
    [InlineData(2026, 12, 31, 6)]
    public void TheStaffPeriods_AreTheOnesThePageOffersThatDay(int year, int month, int day, int count)
    {
        var today = new DateTime(year, month, day);
        Assert.Equal(Kor.Operations.PMTools.StaffUtilizationPeriod.Options(today).Select(o => (o.Label, o.Days)), Independent.StaffPeriods(today));
        var listed = ProofRegistry.GroupListOn(today);
        Assert.Equal(count, Independent.StaffPeriods(today).Count);
        Assert.Equal(14, listed.Count(g => g.Key.StartsWith("8 Staff Utilization / {period} / ", StringComparison.Ordinal) && g.Value == count));
        Assert.Equal(ProofRegistry.GroupList().Where(g => !g.Key.Contains("{period}", StringComparison.Ordinal)), listed.Where(g => !g.Key.Contains("{period}", StringComparison.Ordinal)));
        using var raw = new Raw();
        raw.Row("EMCompany", "E1", "A", "2020-01-01T00:00:00", "0");
        Assert.Equal(count, raw.On(today).Only("Staff").Groups.Keys.Count(k => k.StartsWith("8 Staff Utilization / ", StringComparison.Ordinal) && k.EndsWith(" / Projects [n]", StringComparison.Ordinal)));
    }

    /// <summary>Package 6's rules on the proof's own side, each beside the app's: who may be graded (3-4a), corrections over the two roles (D31),
    /// managers by ID (3-6a) and which saved quarters count (D35). None has a case in Deltek today. The rules' small parts, worked by hand; the two
    /// grading services are not run against each other here.</summary>
    [Fact]
    public void TheGradesRules_FollowPackage6()
    {
        using var raw = new Raw();
        foreach (var (id, status) in new[] { ("E1", "A"), ("E2", ""), ("E3", "T") }) raw.Row("EMCompany", id, status, "2020-01-01T00:00:00", "0");
        foreach (var (id, first) in new[] { ("100", "Sam"), ("200", "Sam"), ("300", "Ann") }) raw.Row("EM", id, first, "Same");
        var own = raw.On(Today);
        Assert.Equal(new[] { true, false, false, false }, new[] { "E1", "E2", "E3", "no company row" }.Select(own.MayBeGraded));

        Assert.Equal((590.0, 0.0), Independent.Netted(600, -10));
        Assert.Equal((0.0, 590.0), Independent.Netted(-10, 600));
        Assert.Equal((0.0, 0.0), Independent.Netted(-10, 5));
        Assert.Equal((5.0, 6.0), Independent.Netted(5, 6));

        var name = own.ManagerNames(new[] { "100", "200", "300", "" });
        Assert.Equal(new[] { "Sam Same (100)", "Sam Same (200)", "Ann Same", "" }, new[] { "100", "200", "300", "" }.Select(name));
        Assert.Equal("Sam Same", own.ManagerNames(new[] { "100", "300" })("100"));

        Assert.True(Independent.OfTodaysRule(new[] { "100", "", "", "", "", "", "4" }));
        foreach (var row in new[] { new[] { "100", "", "", "", "", "" }, new[] { "100", "", "", "", "", "", "" }, new[] { "100", "", "", "", "", "", "1" }, new[] { "100", "", "", "", "", "", "2" }, new[] { "100", "", "", "", "", "", "3" } }) Assert.False(Independent.OfTodaysRule(row));
        Assert.Equal(4, Kor.Operations.PMTools.EmployeePerformanceService.GradeRuleVersion);   // the number this side states on its own
    }

    /// <summary>D62a on the proof's own sides: jobs whose first entries are in the running month have no closed month. Both sides run to the
    /// end and say nothing (blank, no rows) where the page says "No closed month yet"; this side threw on the latest of no months, the app's on reading a blank one.</summary>
    [Fact]
    public void AScopeWithNoClosedMonth_IsBlankOnBothSides_AndStopsNeither()
    {
        using var raw = new Raw();
        raw.Job("30001-01", 18_500);
        raw.Posted("30001-01", 202612, 500);       // December, on 22 December
        const string p = "2 Executive / All active / ";
        var own = raw.On(new DateTime(2026, 12, 22)).Only("Executive");
        var app = new Figures();
        AppFigures.ClosedMonths(app, p, SyntheticDeltekData.Default() with { BilledSeries = Array.Empty<double>(), RevenueSeries = Array.Empty<double>(), ArSeries = Array.Empty<double>(), SeriesLatestPeriod = "", Billed30 = 0, Billed90 = 0 });
        AllMatch(app, own, g => app.Groups.TryGetValue(g, out var rows) && rows.Count > 0, 4);
        // The two trends and the list behind them have no row on either side: a live run would call that "not reached" and refuse, which is right.
        Assert.Equal(3, app.Groups.Count(g => g.Value.Count == 0 && own.Groups[g.Key].Count == 0));
        Assert.True(double.IsNaN(own.Groups[p + "Latest period [n]"][""]) && double.IsNaN(own.Groups[p + "Collection exposure [r]"][""]));
        Assert.Empty(own.Groups[p + "Invoiced trend [$]"]);
        Assert.True(double.IsNaN(Assert.Single(Independent.TrendLines(Array.Empty<double>())).Value));   // the line under the trend: read, not compared with the page here
    }

    /// <summary>
    /// 2-27, 2-34, 2-24. Partner Financials on 2 and 15 January 2027, both pages, the screen's own view model against the raw rows: nothing
    /// throws, no month of 2027 is compared yet, and every group matches, the jobs' labels among them.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(15)]
    public async Task InJanuary_ThePartnerPagesCompareNoMonth_AndEveryFigureMatches(int day)
    {
        var today = new DateTime(2027, 1, day);
        using var raw = new Raw();
        raw.Row("EM", "P1", "Ann", "Lee");
        raw.Row("EM", "P2", "Bo", "Ray");
        raw.Job("30001-01", 18_500, principal: "P1", name: "Tower One");
        raw.Job("30002-01", 18_500, org: "USA", principal: "P2", name: "Tower Two");
        var bills = new (string W1, int Period, double Amount)[] { ("30001-01", 202511, 100), ("30001-01", 202611, 200), ("30002-01", 202612, 300), ("30002-01", 202505, 40), ("30001-01", 202701, 50) };
        foreach (var b in bills) raw.Invoice(b.W1, b.Period, b.Amount);
        var own = raw.On(today).Only("Partners");

        var fin = new FinancialsOptions { FxRatesSource = new FixedFxRatesSource(AppRates(today)) };
        async Task<Figures> App(string nameOfOne)
        {
            var f = new Figures();
            foreach (var year in new[] { 2027, 2026 })
            {
                IReadOnlyList<PartnerRow> rows = bills.Where(b => b.Period / 100 <= year)
                    .Select(b => b.W1 == "30001-01" ? new PartnerRow("P1", "Ann Lee", b.W1, nameOfOne, b.Period, "CAD", (decimal)b.Amount) : new PartnerRow("P2", "Bo Ray", b.W1, "Tower Two", b.Period, "USA", (decimal)b.Amount)).ToList();
                var vm = new PartnerFinancialsViewModel(new BilledFinancialsService(new DeltekOdbcOptions(), fin), fin, (_, _, _) => Task.FromResult(rows), () => today);
                typeof(PartnerFinancialsViewModel).GetField("_selectedYear", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(vm, year);
                await vm.RefreshAsync(CancellationToken.None);
                Assert.False(vm.HasError, vm.ErrorMessage);
                AppFigures.Partner(f, year, vm);
            }
            return f;
        }
        var app = await App("Tower One");
        AllMatch(app, own, g => g.StartsWith("6 Partner", StringComparison.Ordinal), 100);
        Assert.Equal(0, own.Groups["6 Partner / 2027 / YoY months compared [n]"][""]);
        Assert.Equal(12, own.Groups["6 Partner / 2026 / YoY months compared [n]"][""]);
        Prove1OfflineTests.AllListed(app);
        // 2-24: another name beside the right number
        Assert.Equal(DeltekProofResult.Differs, DeltekProofResult.Judge("6 Partner / 2026 / CAD+USD / job label [n]", await App("Tower Won"), own).Result);
    }

    /// <summary>2-33b. A period that is no month takes the same rate on both sides, each by its own reading of the one rule.</summary>
    [Theory]
    [InlineData("2025xx")]
    [InlineData("198912")]
    [InlineData("202513")]
    [InlineData("0")]
    [InlineData("")]
    [InlineData("20251231")]
    [InlineData("202512")]
    [InlineData(" 202412 ")]
    public void APeriodWithNoValidYear_TakesTheSameRateOnBothSides(string period)
    {
        using var raw = new Raw();
        Assert.Equal(AppRates(Today).ForPeriod(period).Rate, raw.On(Today).RateOfPeriod(period));
        if (period is "2025xx" or "202513" or "0" or "") Assert.Equal(1.40m, raw.On(Today).RateOfPeriod(period));   // of no year: this year's
    }

    /// <summary>2-33a. Each side says whether the stored rates were read, and the result file carries the worst of its reads.</summary>
    [Fact]
    public void TheResultFile_SaysWhichRatesEachSideRead()
    {
        var stored = AppFigures.Read(AppRates(Today));
        Assert.Equal((Figures.RatesRead.Stored, Days.Count, 1), (stored.Source, stored.Days, stored.Finals));
        Assert.Equal(stored, OurRates().Read);
        Assert.Equal(Figures.RatesRead.Configured, AppFigures.Read(FxRates.Unloaded).Source);
        Assert.Equal(Figures.RatesRead.Configured, AppFigures.Read(null).Source);
        Assert.Equal(Figures.RatesRead.Configured, Independent.OwnRates.None("no connection").Read.Source);

        var path = Path.Combine(Path.GetTempPath(), "kor-proof-result-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var first = Read("Overview", Quiet, (G, 5, 5, 5));
            first.App.Rates.AddRange(new[] { stored, AppFigures.Read(null) });   // the second snapshot's read failed
            first.Before.Rates.Add(stored);
            new DeltekProofResult(new Dictionary<string, int>()) { Settled = Settle(first) }.Write(path);
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var rates = doc.RootElement.GetProperty("rates");
            Assert.Equal(("configured", "stored"), (rates.GetProperty("app").GetProperty("source").GetString(), rates.GetProperty("proof").GetProperty("source").GetString()));
            Assert.Equal(Days.Count, rates.GetProperty("proof").GetProperty("days").GetInt32());
            // a kept read keeps them, and the parts that wrote each group
            first.App.Save(path);
            var back = Figures.Load(path);
            Assert.Equal(first.App.Rates, back.Rates);
            Assert.Equal(first.App.Parts, back.Parts);
            Assert.Equal(first.App.WrittenBy[G], back.WrittenBy[G]);
        }
        finally { File.Delete(path); File.Delete(path + ".parts"); }
    }

    private static void GlTable(Raw raw)
    {
        raw.Row("GLParentHeading", "1500", "R", "1");
        raw.Row("GLParentGroup", "R", "Revenue", "4");
        raw.Row("GLParentDetail", "1500", "R", "10");
        raw.Row("GLGroupDetail", "1500", "10", "4000.00", "4099.99");
        raw.Row("GLGroup", "10", "Fees");
    }
    private static void GlPosting(Raw raw, int period, string org, double posted, double? ledger)
    {
        raw.Row("GLSummary", period.ToString(CultureInfo.InvariantCulture), "4001.00", org, (-posted).ToString("R", CultureInfo.InvariantCulture));
        if (ledger is double v) raw.Row("P2LedgerMisc", period.ToString(CultureInfo.InvariantCulture), "", "4001.00", org, "JE", "D" + period, "2026-12-05T00:00:00", (-v).ToString("R", CultureInfo.InvariantCulture), "", "", "", "", "96", "N");
    }

    /// <summary>P6. A posted line with no ledger row behind it is 100 unexplained on both sides, so the gate prints it by name.</summary>
    [Fact]
    public void APostedLineWithNoLedgerRows_IsUnexplainedOnBothSides()
    {
        using var raw = new Raw();
        GlTable(raw);
        GlPosting(raw, 202611, "CAD", 500, 500);
        GlPosting(raw, 202611, "USA", 50, 50);
        GlPosting(raw, 202612, "CAD", 100, null);
        var own = raw.On(Today).Only("GL");
        const string p = "3 GL P&L / CAD / drill ";
        Assert.Equal(-100, own.Groups[p + Independent.UnexplainedAmount]["10/202612"], 6);
        Assert.Equal(1, own.Groups[p + Independent.UnexplainedCount][""]);
        var app = new Figures();
        AppFigures.Ties(app, p, AppFigures.TiesOf(new[]
        {
            ("10/202611", (IReadOnlyList<LedgerRow>)new[] { new LedgerRow("Misc", 202611, null, "D", "", "4001.00", "JE", "", 500m, 1) { PostSeq = 96 } }, 500m),
            ("10/202612", Array.Empty<LedgerRow>(), 100m), ("20/202612", Array.Empty<LedgerRow>(), 0m),
        }));
        AllMatch(app, own, app.Groups.ContainsKey, 2);
    }

    /// <summary>P7. In January the December month is still at December's year's rate, and "not yet posted" is the app's to the tenth of a cent.</summary>
    [Fact]
    public void InJanuary_TheGlDrillConvertsEachMonthAtItsOwnYear_AndNotYetPostedIsTheApps()
    {
        using var raw = new Raw();
        GlTable(raw);
        GlPosting(raw, 202612, "USA", 100, 100);
        GlPosting(raw, 202612, "CAD", 10, 10);
        GlPosting(raw, 202701, "USA", 1000, 1000);
        var own = raw.On(new DateTime(2027, 1, 15)).Only("GL");
        const string p = "3 GL P&L / All orgs / drill ";
        Assert.Equal(100 * 1.40 + 10, own.Groups[p + "posted line [$]"]["10/202612"], 6);
        Assert.Equal(100 * 1.40 + 10, own.Groups[p + "total [$]"]["10/202612"], 6);
        Assert.Equal(1000 * 1.42, own.Groups[p + "posted line [$]"]["10/202701"], 6);
        Assert.Equal(own.Groups["3 GL P&L / All orgs / lines by month [$]"]["Revenue/10/202612"], own.Groups[p + "posted line [$]"]["10/202612"], 6);   // the drill's line is the statement's

        LedgerRow Row(int run, decimal amount) => new("Misc", 202611, null, "D" + run, "", "4001.00", "JE", "", amount, 1) { PostSeq = run };
        var rows = new[] { Row(96, 100m), Row(100, 0.006m), Row(101, 250m) };
        foreach (var posted in new[] { 100m, 100.009m, 99.992m, 350.006m, 350.013m, 0m, 42m })
            Assert.Equal(GlProfitLossService.TieToPostedLine(rows, posted).NotYetPosted, Independent.NotYetPosted(rows.Select(r => (r.PostSeq, r.Amount)).ToList(), posted));
        Assert.Equal(0m, Independent.NotYetPosted(new[] { (96, 100m) }, 100.009m));   // inside a cent: nothing, not 0.009
    }

    /// <summary>
    /// The proof's own cash and allowance by the rules package 1 changed (its evidence file: 1-8a, 1-8b, 1-9c, 1-10a, 1-23a, 1-23b), on made-up
    /// rows with the amounts worked out by hand. NOT COMPARED here: the app's side, whose new rules are on package 1's branch until the merge.
    /// </summary>
    [Fact]
    public void CashAndTheAllowance_FollowTheRulesOfPackage1()
    {
        const string p = "2 Executive / firm-wide / ";
        Figures Of(bool allowance = true, Action<Raw>? more = null)
        {
            using var raw = new Raw();
            GlTable(raw);
            raw.Row("Bank", "1", "1110.00", "CAD");
            raw.Row("Bank", "1", "1120.00", "CAD");
            void Gl(int period, string account, double amount) => raw.Row("GLSummary", period.ToString(CultureInfo.InvariantCulture), account, "CAD", amount.ToString("R", CultureInfo.InvariantCulture));
            void Line(int period, string account, double amount, string skip = "N", int day = 5) => raw.Row("LedgerMisc", "", period.ToString(CultureInfo.InvariantCulture), "JE", account, "CAD", amount.ToString("R", CultureInfo.InvariantCulture), $"2026-12-{day:00}T00:00:00", "D", skip);
            Gl(202606, "1110.00", 1000);
            Gl(202611, "1110.00", 100);                  // 1-8a: posted, and no ledger line in the month at any date: stays
            Gl(202612, "1110.00", 40);
            Line(202612, "1110.00", 70);                 // the ledgers hold December: 70, not the 40 posted
            Line(202612, "1110", 5);                     // the short way of writing the same account
            Line(202612, "1110.10", 900);                // 1-9c: another account
            Line(202612, "1110.00", 800, skip: "Y");     // 1-8b: marked not to post
            Gl(202612, "1120.00", 30);
            Line(202612, "1120.00", 30, day: 31);        // its only line is dated after today: the month is the ledgers', at 0 to today
            if (allowance) { Gl(202512, "1205.00", -250); Gl(202701, "1205.00", -60); }   // 1-23a: January is still to come
            Gl(202611, "4001.00", -10);
            raw.Job("30001-01", 18_500);
            raw.Invoice("30001-01", 202611, 500);
            raw.Hours("30001-01", "10", 10, amount: 100);
            raw.Row("Time", "E1", "30001-01", "10", "2026-11-10T00:00:00", "5", "0", "0", "50", "0", "0", "0", "A");
            raw.Row("AR", "30001-01", "7", "C1", "2026-11-05T00:00:00", "", "500");
            raw.Row("AR", "", "8", "C1", "2026-08-05T00:00:00", "", "25");                 // 1-10a: no job
            raw.Row("AR", "30001-01", "9", "C1", "2026-10-15T00:00:00", "", "100");        // 1-22a: 69 days, and
            raw.Row("AR", "30001-01", "10", "C1", "2026-09-10T00:00:00", "", "-100");      // 104 days: together nothing, and the job is listed
            return raw.On(Today).Only("Cash");
        }
        var f = Of();
        Assert.Equal(1000 + 100 + 75, f.Groups[p + "Cash by account [$]"]["1110.00/CAD"], 6);
        Assert.Equal(0, f.Groups[p + "Cash by account [$]"]["1120.00/CAD"], 6);
        Assert.Equal(1175, f.Groups[p + "Cash Position [$]"][""], 6);
        Assert.Equal(35 - 30, f.Groups[p + "Cash, not yet in the summary [$]"][""], 6);   // 75 for 40 posted, 0 for 30
        Assert.Equal(250, f.Groups[p + "Allowance for doubtful accounts [$]"][""], 6);
        Assert.True(double.IsNaN(Of(allowance: false).Groups[p + "Allowance for doubtful accounts [$]"][""]));
        Assert.Equal((25.0, 25.0), (f.Groups[p + "AR by job, total [$]"]["(no job)"], f.Groups[p + "AR by invoice [$]"]["(no job)/8"]));
        Assert.Equal(f.Groups[p + "AR Outstanding [$]"][""], f.Groups[p + "AR by job, total [$]"].Values.Sum(), 6);
        Assert.Equal(0, f.Groups[p + "detail AR over 60 by job [$]"]["30001-01"], 6);
    }

    /// <summary>Package 2's rule (1-46a), on this side: an account on no statement line is an expense when it is 8200 or 8300, and income when it is
    /// any other 8xxx. NOT COMPARED here: the app's side, whose rule is on package 2's branch until the merge.</summary>
    [Fact]
    public void AnUnmapped8200Or8300_IsAnExpense_AndAnyOther8xxxIsIncome()
    {
        using var raw = new Raw();
        GlTable(raw);
        GlPosting(raw, 202611, "CAD", 500, 500);
        GlPosting(raw, 202611, "USA", 50, 50);
        foreach (var (account, amount) in new[] { ("8200.00", "30"), ("8300.00", "20"), ("8500.00", "-7"), ("9100.00", "4") }) raw.Row("GLSummary", "202611", account, "CAD", amount);
        var f = raw.On(Today).Only("GL");
        const string p = "3 GL P&L / CAD / ";
        Assert.Equal(new[] { "Expenses on no statement line/-8200/202611", "Expenses on no statement line/-8300/202611", "Expenses on no statement line/-9100/202611", "Revenue on no statement line/-8500/202611" },
            f.Groups[p + "lines by month [$]"].Keys.Where(k => k.Contains("no statement line", StringComparison.Ordinal) && k.EndsWith("/202611", StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal((507.0, 54.0, 453.0), (f.Groups[p + "card Revenue [$]"][""], f.Groups[p + "card Expenses [$]"][""], f.Groups[p + "card Net Income [$]"][""]));
    }

    /// <summary>Package 5's rules (3-26, 3-27), on this side: hours that net to nothing give no share and their job is not counted; a person hired
    /// this week is a new hire though an hour of leave is booked. NOT COMPARED here: the app's side, whose rules are on package 5's branch until the merge.</summary>
    [Fact]
    public void HoursThatNetToNothing_GiveNoShare_AndAHireOfThisWeekIsANewHire()
    {
        using var raw = new Raw();
        raw.Row("EMCompany", "E1", "A", "2020-01-06T00:00:00", "50");
        raw.Row("EMCompany", "E2", "A", "2026-12-21T00:00:00", "50");
        raw.Hours("30001-01", "10", 8);
        raw.Hours("30002-01", "10", -8);
        raw.Hours("30003-01", "10", 5);
        raw.Hours("30003-01", "10", -5);
        foreach (var (job, hours) in new[] { ("30001-01", "7"), ("99999-03", "1") }) raw.Row("Time", "E2", job, "10", "2026-12-22T00:00:00", hours, "0", "0", "0", "0", "0", "0", "A");
        var f = raw.On(Today).Only("Staff");
        const string p = "8 Staff Utilization / 12 weeks / ", d = "8 Staff hours detail / 12 weeks / ";
        Assert.Equal(2, f.Groups[p + "Projects [n]"]["E1"]);                                         // not the third, 5 less 5
        Assert.Equal(new[] { "E1/30001-01", "E1/30002-01" }, f.Groups[d + "job % of total [r]"].Where(r => double.IsNaN(r.Value)).Select(r => r.Key).OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(7.0 / 8, f.Groups[d + "job % of total [r]"]["E2/30001-01"], 9);
        Assert.Contains("E2 = New hire", f.Groups[p + "Status [n]"].Keys);
        Assert.Equal("On leave", Independent.StaffArrowAndStatus(84, true, 5, 400, 430, 12, 20).Status);
    }

    /// <summary>P6a. A line no posting run explains says so in the drill's title. DOES NOT SHOW: that a run which adds up is not chance; the title says "add up to".</summary>
    [Fact]
    public void ALineNotExplained_SaysSoInTheDrillsTitle()
    {
        LedgerRow Row(int run, decimal amount) => new("Misc", 202611, null, "D" + run, "", "4001.00", "JE", "", amount, 1) { PostSeq = run };
        var tie = GlProfitLossService.TieToPostedLine(new[] { Row(96, 100m), Row(100, 50m) }, 118.87m);
        Assert.False(tie.Explained);
        Assert.Contains("NOT EXPLAINED by posting order", tie.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("NOT EXPLAINED", GlProfitLossService.TieToPostedLine(new[] { Row(96, 100m), Row(100, 50m) }, 100m).Summary, StringComparison.Ordinal);
        var view = File.ReadAllText(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", "Financials", "GlProfitLossView.xaml.cs"));
        Assert.Contains("var subtitle = $\"{tie.Summary} | {basis}\";", view, StringComparison.Ordinal);
        Assert.Contains("ShowDrilldownWindow(title, subtitle, tie.Rows);", view, StringComparison.Ordinal);
    }

    /// <summary>
    /// 2-27, 2-34, P7 on a whole kept read: this side runs to the end on the read's own day, on 2 January and on 15 January 2027. On its own
    /// day it is also compared with the app's side kept beside it, group by group, by today's rules, and what differs is PRINTED, not failed:
    /// a read kept before a rule changed differs by that rule. It writes nothing in the folder and reads no database.
    /// </summary>
    [KeptReadFact]
    public void AKeptRead_IsCalculatedToTheEnd_OnItsOwnDayAndInJanuary()
    {
        var dir = Environment.GetEnvironmentVariable("KOR_PROOF_CACHE")!;
        var day = DateTime.ParseExact(File.ReadAllLines(Path.Combine(dir, "meta.txt"))[0], "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var app = Figures.Load(Path.Combine(dir, "app.txt"));
        foreach (var today in new[] { day, new DateTime(2027, 1, 2), new DateTime(2027, 1, 15) })
        {
            var side = new Independent(RawDeltek.FromFolder(dir), today) { UsdRates = Independent.OwnRates.FromFolder(dir) };
            var own = side.Calculate();
            _out.WriteLine($"{today:yyyy-MM-dd}: {own.Groups.Count} groups; {side.RatesNote()}");
            if (today != day) { Assert.Equal(0, own.Groups[$"6 Partner / {today.Year} / YoY months compared [n]"][""]); continue; }
            var both = own.Groups.Keys.Intersect(app.Groups.Keys).ToList();
            var off = both.Select(g => Figures.Compare(g, app, own)).Where(r => !r.Matches && !Settlement.Paused.Contains(r.Group)).ToList();
            foreach (var g in own.Groups.Keys.Union(app.Groups.Keys).Except(both)) _out.WriteLine($"on one side of the kept read only: {g}");
            foreach (var r in off) _out.WriteLine($"DIFFERS {r.Group}: {r.Off} of {r.OwnRows} rows; {string.Join("; ", r.Examples.Take(4))}");
            foreach (var c in side.OddCodes) _out.WriteLine($"labour code \"{c.Key}\": {c.Value} lines");
            var blank = ProofRegistry.Proofs.SelectMany(m => m.Value.Select(g => (m.Key, Group: g)))
                .Where(m => own.Groups.Where(g => ProofRegistry.Pattern(g.Key) == m.Group).ToList() is { Count: > 0 } of && of.All(g => g.Value.Values.All(double.IsNaN))).ToList();
            foreach (var (key, g) in blank) _out.WriteLine($"BLANK {key}: {g}");
            _out.WriteLine($"compared {both.Count}, differ {off.Count}, figures blank everywhere {blank.Count}");
        }
    }
}
