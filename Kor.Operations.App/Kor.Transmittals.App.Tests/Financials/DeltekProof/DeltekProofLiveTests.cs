#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.App.Tests.PMTools;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// One live read for the whole proof: the raw tables, then the app's figures, then the raw tables' counts and sums again
/// (Deltek changed meanwhile = said, not hidden). With KOR_PROOF_CACHE set to a folder the read is kept there, and a later
/// run with the same folder REPLAYS it (for working on a difference; the output says REPLAY, and it proves nothing new).
/// </summary>
public sealed class ProofRun
{
    internal Figures App { get; private set; } = new();
    internal Figures Own { get; private set; } = new();
    internal List<string> NotReached { get; } = new();
    internal List<string> Log { get; } = new();
    internal string Stability { get; private set; } = "";
    internal DateTime Today { get; private set; }
    internal IReadOnlyList<string> DataQuality { get; private set; } = Array.Empty<string>();
    private Task? _ready;
    private readonly object _gate = new();
    /// <summary>The result file of this run (row 10473): see <see cref="DeltekProofResult"/>.</summary>
    internal DeltekProofResult Result { get; } = new(ProofRegistry.GroupList());

    /// <summary>GLSummary balance of one cash account (its first four digits) at the end of a period, in the account's own currency.</summary>
    internal decimal CashMonthEnd(int period, string account) => _independent!.CashMonthEnd(period, account);
    internal IReadOnlyList<(int Period, string Org, decimal Amount)> GlAccount(string account) => _independent!.GlAccount(account);
    private Independent? _independent;

    internal Task ReadyAsync() { lock (_gate) return _ready ??= Task.Run(LoadAsync); }

    private async Task LoadAsync()
    {
        var cache = Environment.GetEnvironmentVariable("KOR_PROOF_CACHE");
        var keep = !string.IsNullOrWhiteSpace(cache);
        var dir = keep ? cache! : Path.Combine(Path.GetTempPath(), "kor-deltek-proof-" + Guid.NewGuid().ToString("N"));
        Result.Replay = keep && File.Exists(Path.Combine(dir, "meta.txt"));
        Result.Write();   // every group not reached, over whatever an earlier run left
        try
        {
            RawDeltek raw;
            Independent.OwnRates ownRates;   // the proof's own read of the US dollar rate tables (row 10572)
            var meta = Path.Combine(dir, "meta.txt");
            if (keep && File.Exists(meta))
            {
                var lines = File.ReadAllLines(meta);
                Today = DateTime.ParseExact(lines[0], "yyyy-MM-dd", CultureInfo.InvariantCulture);
                Stability = lines[1];
                NotReached.AddRange(lines.Skip(2));
                Log.Add($"REPLAY of the read kept in {dir}, taken {lines[0]}");
                raw = RawDeltek.FromFolder(dir);
                ownRates = Independent.OwnRates.FromFolder(dir);
                App = Figures.Load(Path.Combine(dir, "app.txt"));
            }
            else
            {
                Today = DateTime.Today;
                Log.Add($"LIVE {DateTime.Now:yyyy-MM-dd HH:mm}");
                using var sp = InspectionsWindowRenderTests.BuiltAppServices();
                var db = $"[{DeltekCatalogValidator.ResolveCatalog(sp.GetRequiredService<DeltekOdbcOptions>().Catalog)}].dbo";
                using var cn = sp.GetRequiredService<VpOdbcDsnFactory>().Create();
                cn.Open();
                var before = RawDeltek.Fingerprint(cn, db);
                raw = RawDeltek.Read(cn, db, dir, Log.Add);
                ownRates = Independent.OwnRates.ReadLive(CompositionHelpers.GetDatabaseOptions().KorTransmittalsDb, keep ? dir : null);
                await Prove2Raw.ReadAsync(cn, db, dir, Today, Log.Add);   // row 10574, groups 2 of 2
                App = await AppFigures.CaptureAsync(sp, NotReached, Log.Add);
                var after = RawDeltek.Fingerprint(cn, db);
                // Row 10707, 23 Dec: the saved grades are read again too; each side read them once, minutes apart, and a save in between made them differ.
                var savedGrades = Prove1Raw.ChangedDuringTheRun(File.ReadAllLines(Path.Combine(dir, "KorScores.tsv")), Prove1Raw.Rows());
                Stability = Prove1Raw.Stability(before, after, savedGrades);
                if (keep)
                {
                    File.WriteAllLines(Path.Combine(dir, "measured.txt"), AppFigures.Measured.Concat(Log));   // row 10572, items measured
                    App.Save(Path.Combine(dir, "app.txt"));
                    File.WriteAllLines(meta, new[] { Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Stability }.Concat(NotReached));
                }
            }
            var own = _independent = new Independent(raw, Today) { UsdRates = ownRates };
            Log.Add(own.RatesNote());
            Own = own.Calculate();
            DataQuality = own.DataQuality();
            Log.Add(Stability);
            Result.ReadOn = Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            Result.Stability = Stability;
            Result.PartsNotReached = NotReached.ToList();
            Result.GroupsSeen = App.Groups.Keys.Union(Own.Groups.Keys).GroupBy(ProofRegistry.Pattern, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            Result.Write();
        }
        finally
        {
            if (!keep && Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}

/// <summary>One read shared by the proof and the deck comparison.</summary>
[CollectionDefinition("DeltekProof")]
public sealed class DeltekProofCollection : ICollectionFixture<ProofRun> { }

/// <summary>
/// Ian, 21 Dec: "I want this to be unimpeachable data. It HAS to be." Every figure of the Financials and Analytics screens,
/// calculated again from raw Deltek tables (<see cref="Independent"/>) and compared with what the app gives
/// (<see cref="AppFigures"/>), one test per screen, each listing all its differences before it fails.
/// COVERS: every group both sides name; every row of a grid (row count, sum, largest single gap). DOES NOT COVER: the XAML
/// (a right figure under a wrong label), the stored weekly
/// trends, the accountants' year-end entries. A same-class fault it would NOT catch: a wrong entry in Deltek itself, or a
/// definition both sides share that is not what the partners mean. Run: KOR_FINANCIALS_RENDER_LIVE=1, own process.
/// </summary>
[Trait("Speed", "Slow")]
[Collection("DeltekProof")]
public sealed class DeltekProofLiveTests
{
    private readonly ProofRun _run;
    private readonly ITestOutputHelper _out;
    public DeltekProofLiveTests(ProofRun run, ITestOutputHelper output) { _run = run; _out = output; }

    [LiveFinancialsFact] public Task S1_Overview() => Prove("1 Overview", 80);
    [LiveFinancialsFact] public Task S2_ExecutiveSummary() => Prove("2 Executive", 60);
    [LiveFinancialsFact] public Task S3_BilledAndGlProfitAndLoss() => Prove("3 ", 60);
    [LiveFinancialsFact] public Task S4_Clients() => Prove("4 Clients", 20);
    [LiveFinancialsFact] public Task S5_Forecast() => Prove("5 Forecast", 12);
    [LiveFinancialsFact] public Task S6_PartnerFinancials() => Prove("6 Partner", 60);
    [LiveFinancialsFact] public Task S7_Collections() => Prove("7 Collections", 4);
    [LiveFinancialsFact] public Task S8_StaffAndPmTools() => Prove("8 ", 80);
    [LiveFinancialsFact] public Task S9_Analytics() => Prove("9 Analytics", 40);

    /// <summary>P7 (round 2): writes every named PM and DM score three ways, on the live rows. A report, never a failure;
    /// the score under the rule in force is held by S9_Analytics against the raw rows.</summary>
    [LiveFinancialsFact]
    [Trait("Kind", "Report")]
    public async Task P7_ManagerScoresThreeWays()
    {
        await _run.ReadyAsync();
        var lines = new List<string>
        {
            "| View | Manager | Closed jobs with an estimate | Mean error, hours a job | Total error over total estimate | Mean of each job's own percent | Score, ranked on hours (before P7) | Score, ranked on total percent (P7) | Score, ranked on the mean of job percents |",
            "|---|---|---|---|---|---|---|---|---|",
        };
        lines.AddRange(AppFigures.P7Scores);
        foreach (var l in lines) _out.WriteLine(l);
        if (Environment.GetEnvironmentVariable("KOR_R2P_P7") is { Length: > 0 } path) File.WriteAllLines(path, lines);
    }

    /// <summary>P9 (round 2): prints which staff reasons the typical-pool rule changed, on the live rows. A report, never a
    /// failure; the scores are held by S9_Analytics ("Score, KOR method").</summary>
    [LiveFinancialsFact]
    [Trait("Kind", "Report")]
    public async Task P9_StaffReasonsThatChanged()
    {
        await _run.ReadyAsync();
        var lines = AppFigures.P9Reasons.ToList();
        var people = lines.Count(l => l.StartsWith("SAME", StringComparison.Ordinal) || l.StartsWith("CHANGED", StringComparison.Ordinal));
        lines.Insert(0, $"P9: reasons changed for {lines.Count(l => l.StartsWith("CHANGED", StringComparison.Ordinal))} of {people} graded people");
        foreach (var l in lines) _out.WriteLine(l);
        if (Environment.GetEnvironmentVariable("KOR_R2P_OUT") is { Length: > 0 } path) File.WriteAllLines(path, lines);
    }

    /// <summary>
    /// P10 (round 2): the bad debt note on the P&amp;L, its export and the Net Income tile is a sentence with a date and two
    /// amounts in it, so it is held to raw GLSummary here: the account's last month with an entry, its amount in each
    /// currency to the dollar, and that every month with an entry since 2021 is a December (7930 also holds four receipt lines
    /// of under 800 dollars in all, November 2019 to April 2020). It fails at the next year-end
    /// entry, which is when the words must change. Item 10: the account is 7930; 6930 is printed beside it. Does NOT check that
    /// no third account holds bad debt.
    /// </summary>
    [LiveFinancialsFact]
    public async Task P10_TheBadDebtNote_IsWhatTheLedgerHolds()
    {
        await _run.ReadyAsync();
        var months = _run.GlAccount(FinancialCaveats.BadDebtAccount)
            .GroupBy(r => (r.Period, Usa: OrgFx.IsUsaOrg(r.Org)))
            .Select(g => (g.Key.Period, g.Key.Usa, Amount: g.Sum(x => x.Amount)))
            .Where(m => m.Amount != 0).OrderBy(m => m.Period).ToList();
        foreach (var m in months) _out.WriteLine($"GLSummary {FinancialCaveats.BadDebtAccount} {m.Period} {(m.Usa ? "USA" : "CAD")} {m.Amount.ToString("N2", CultureInfo.InvariantCulture)}");
        Assert.NotEmpty(months);
        var last = months.Max(m => m.Period);
        Assert.Equal(FinancialCaveats.BadDebtLastPeriod, last);
        Assert.Equal(FinancialCaveats.BadDebtLastCad, Math.Round(Math.Abs(months.Where(m => m.Period == last && !m.Usa).Sum(m => m.Amount)), 0, MidpointRounding.AwayFromZero));
        Assert.Equal(FinancialCaveats.BadDebtLastUsd, Math.Round(Math.Abs(months.Where(m => m.Period == last && m.Usa).Sum(m => m.Amount)), 0, MidpointRounding.AwayFromZero));
        foreach (var r in _run.GlAccount(FinancialCaveats.BadDebtOtherAccount).Where(r => r.Amount != 0).OrderBy(r => r.Period)) _out.WriteLine($"GLSummary {FinancialCaveats.BadDebtOtherAccount} {r.Period} {r.Org} {r.Amount.ToString("N2", CultureInfo.InvariantCulture)}");
        var notDecember = months.Where(m => m.Period >= 202101 && m.Period % 100 != 12).Select(m => m.Period).Distinct().ToList();
        Assert.True(notDecember.Count == 0, "bad debt entries outside December since 2021: " + string.Join(", ", notDecember));
    }

    /// <summary>What in Deltek itself looks wrong and moves a figure: printed for Daler, never a failure of the app.</summary>
    [LiveFinancialsFact]
    [Trait("Kind", "Report")]
    public async Task DataQualityList()
    {
        await _run.ReadyAsync();
        foreach (var l in _run.Log) _out.WriteLine(l);
        foreach (var l in _run.DataQuality) _out.WriteLine(l);
        LiveReport.RequireSample("data-quality lines", _run.DataQuality.Count, 1);
    }

    /// <summary>
    /// Row 10473: every metric of the KPI dictionary is proved in this run or has a stated reason, and the checked-in list of group
    /// names is this run's. It compares every screen's groups itself, so it needs no other test to have run.
    /// </summary>
    [LiveFinancialsFact]
    public async Task EveryMetric_IsProvedInThisRun_OrHasAReason()
    {
        await _run.ReadyAsync();
        foreach (var g in _run.App.Groups.Keys.Union(_run.Own.Groups.Keys)) _run.Result.Add(DeltekProofResult.Judge(g, _run.App, _run.Own));
        var metrics = _run.Result.Write();
        _out.WriteLine($"{(_run.Result.Replay ? "REPLAY" : "LIVE")}, result file {_run.Result.OwnPath}");
        foreach (var s in metrics.GroupBy(m => m.Status).OrderBy(s => s.Key, StringComparer.Ordinal)) _out.WriteLine($"METRICS|{s.Key}|{s.Count()} of {metrics.Count}");
        foreach (var m in metrics.Where(m => m.Status is not (DeltekProofResult.Proved or DeltekProofResult.MatchedInReplay))) _out.WriteLine($"{m.Status}|{m.Key}|{m.Why}");

        using var file = System.Text.Json.JsonDocument.Parse(File.ReadAllText(_run.Result.OwnPath));
        var ran = file.RootElement.GetProperty("groupsSeen").EnumerateArray().Select(g => $"{g.GetProperty("count").GetInt32()} | {g.GetProperty("pattern").GetString()}").ToList();
        var listed = ProofRegistry.GroupList().Select(g => $"{g.Value} | {g.Key}").ToList();
        var apart = ran.Except(listed).Select(l => "+ " + l).Concat(listed.Except(ran).Select(l => "- " + l)).ToList();
        foreach (var l in apart) _out.WriteLine("proof-groups.txt " + l);
        Assert.True(apart.Count == 0, $"proof-groups.txt is not what this run compared, {apart.Count} lines:\n  " + string.Join("\n  ", apart));
        var unproved = metrics.Where(m => m.Status is DeltekProofResult.Differs or DeltekProofResult.NotReached or DeltekProofResult.CannotBeProved).ToList();
        Assert.True(unproved.Count == 0, $"{unproved.Count} metrics are not proved:\n  " + string.Join("\n  ", unproved.Select(m => $"{m.Key}: {m.Status}: {m.Why}")));
    }

    private async Task Prove(string screen, int fewestFigures)
    {
        await _run.ReadyAsync();
        foreach (var l in _run.Log) _out.WriteLine(l);
        foreach (var g in _run.App.Groups.Where(g => g.Key.StartsWith(screen, StringComparison.Ordinal) && g.Key.Contains("not in Deltek", StringComparison.Ordinal))) _out.WriteLine($"CANNOT BE PROVED|{g.Key}|{string.Join(",", g.Value.Values)}");
        var groups = _run.App.Groups.Keys.Union(_run.Own.Groups.Keys).Where(g => g.StartsWith(screen, StringComparison.Ordinal) && !g.Contains("not in Deltek", StringComparison.Ordinal)).OrderBy(g => g, StringComparer.Ordinal).ToList();
        var results = groups.Select(g => Figures.Compare(g, _run.App, _run.Own)).ToList();
        foreach (var r in results)
        {
            _out.WriteLine(string.Join("|", r.Matches ? "MATCHES" : "DIFFERS", r.Group, r.AppRows, r.OwnRows,
                r.AppSum.ToString("0.######", CultureInfo.InvariantCulture), r.OwnSum.ToString("0.######", CultureInfo.InvariantCulture),
                r.LargestGap.ToString("0.#########", CultureInfo.InvariantCulture), r.Off));
            foreach (var e in r.Examples) _out.WriteLine("      " + e);
        }
        // The result file, before the asserts below.
        foreach (var g in _run.App.Groups.Keys.Union(_run.Own.Groups.Keys).Where(g => g.StartsWith(screen, StringComparison.Ordinal))) _run.Result.Add(DeltekProofResult.Judge(g, _run.App, _run.Own));
        _run.Result.Write();
        var off = results.Where(r => !r.Matches).ToList();
        _out.WriteLine($"{screen}: {results.Count - off.Count} of {results.Count} figures match");
        foreach (var n in _run.NotReached) _out.WriteLine("NOT REACHED: " + n);
        Assert.True(_run.NotReached.Count == 0, "NOT REACHED: " + string.Join("; ", _run.NotReached));
        LiveReport.RequireSample("figures compared", results.Count, fewestFigures);
        Assert.True(off.Count == 0, $"{off.Count} of {results.Count} figures differ from Deltek:\n  " + string.Join("\n  ", off.Select(r => $"{r.Group}: app {r.AppSum:#,0.00}, Deltek {r.OwnSum:#,0.00}, {r.Off} rows off; {string.Join("; ", r.Examples.Take(3))}")));
    }
}
