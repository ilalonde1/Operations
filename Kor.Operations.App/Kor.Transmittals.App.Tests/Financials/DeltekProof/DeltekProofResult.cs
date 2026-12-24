#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// The proof's result as a file a program can read: TestResults/deltek-proof-result.json under the repo root (KOR_PROOF_RESULT names
/// another place; a replay writes deltek-proof-result.replay.json beside it). Written first with every group not reached, then again after each screen is compared and BEFORE any assert.
/// A group is "matched" only when this run compared it, on both sides, with at least one row. A group with no row on either side
/// is "not reached", except a group of ProofRegistry.MayBeEmpty whose rows are drawn from a group that matched: "none on either side".
/// Schema 2 (23 Dec): it also says how the read was settled (<see cref="Settlement"/>): the tables that moved in each read, and for each
/// case whether the first read settled it or how many times it was read again. A case never settled is "differs", whatever its last values are.
/// Schema 3 (third review, 23 Dec): also the US dollar rates each side read (rates), and for a case read again what each read said (trail).
/// A replay of a kept read says
/// source = "replay", and nothing in it counts as proved.
/// COVERS: what the run compared, by group, and what that says for each metric of the registry. DOES NOT COVER: whether the running
/// program is this commit (commit is the one the test program was built from; dirty says the sources had uncommitted changes).
/// A same-class fault it would NOT catch: a file left by an earlier run where the next one died before its first write; a reader must
/// check commit and startedAt.
/// </summary>
internal sealed class DeltekProofResult
{
    internal const string Matched = "matched", Differs = "differs", CannotBeProved = "cannot be proved", NotReached = "not reached";
    /// <summary>Compared, and empty on both sides today (0 = 0): only a group of <see cref="ProofRegistry.MayBeEmpty"/>, and only when the
    /// group its rows are drawn from matched with rows in the same run. The release gate knows this word (ReleaseGate.NoneOnEitherSide).</summary>
    internal const string NoneOnEitherSide = "none on either side";
    internal const string Proved = "proved", HasReason = "has a reason", Removing = "being removed", MatchedInReplay = "matched in a replay only";

    /// <summary>One compared group. Values is how many of its rows hold a value on both sides (0: every row is blank on both).</summary>
    internal sealed record Case(string Group, string Pattern, string Result, int AppRows, int DeltekRows, int RowsOff, int Values, string Why, string SettledBy = "", int Rounds = 0);
    internal sealed record Metric(string Key, string Status, IReadOnlyList<string> Groups, string Why);

    private readonly SortedDictionary<string, Case> _cases = new(StringComparer.Ordinal);
    private readonly IReadOnlyDictionary<string, int> _expected;
    private readonly DateTime _started = DateTime.Now;
    internal bool Replay { get; set; }
    internal string ReadOn { get; set; } = "";
    /// <summary>Null until every case has been judged: a file without it is refused.</summary>
    internal Settlement? Settled { get; set; }
    /// <summary>The GL lines Deltek itself leaves unexplained, by name with both sides' amounts: the gate prints each.</summary>
    internal IReadOnlyList<string> UnexplainedLines { get; set; } = Array.Empty<string>();
    internal IReadOnlyList<string> PartsNotReached { get; set; } = Array.Empty<string>();
    /// <summary>Every group either side named in this run, by pattern, compared or not: what proof-groups.txt is checked against.</summary>
    internal IReadOnlyDictionary<string, int> GroupsSeen { get; set; } = new Dictionary<string, int>();

    internal DeltekProofResult(IReadOnlyDictionary<string, int> expected) => _expected = expected;

    internal static string FilePath => Environment.GetEnvironmentVariable("KOR_PROOF_RESULT") is { Length: > 0 } p
        ? p : Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "TestResults", "deltek-proof-result.json");
    /// <summary>Where this run writes: a replay has its own file, so it never overwrites the last live result.</summary>
    internal string OwnPath => Replay ? Path.ChangeExtension(FilePath, ".replay.json") : FilePath;

    internal static Case Judge(string group, Figures app, Figures own)
    {
        var pattern = ProofRegistry.Pattern(group);
        var inApp = app.Groups.TryGetValue(group, out var a);
        var inOwn = own.Groups.TryGetValue(group, out var o);
        if (ProofRegistry.NotKeptInDeltek.Contains(group)) return new Case(group, pattern, CannotBeProved, a?.Count ?? 0, 0, 0, 0, "not kept in Deltek");
        if (!inApp || !inOwn) return new Case(group, pattern, NotReached, a?.Count ?? 0, o?.Count ?? 0, 0, 0, inApp ? "the Deltek side has no such group" : "the app side has no such group");
        var r = Figures.Compare(group, app, own);
        if (!r.Matches) return new Case(group, pattern, Differs, r.AppRows, r.OwnRows, r.Off, 0, "");
        if (r.AppRows == 0)
        {
            // Empty = empty says the comparison ran only for a listed group, and only when the rows it is drawn from were compared
            // in this run, on both sides, and matched. Anything else stays not reached: an empty read looks the same as no read.
            if (ProofRegistry.MayBeEmpty.TryGetValue(group, out var from) && app.Groups.ContainsKey(from) && own.Groups.ContainsKey(from)
                && Figures.Compare(from, app, own) is { Matches: true, AppRows: > 0 } drawn)
                return new Case(group, pattern, NoneOnEitherSide, 0, 0, 0, 0, $"0 = 0: both sides were compared and neither has a row today; its rows are drawn from the {drawn.AppRows} rows of '{from}', which matched");
            return new Case(group, pattern, NotReached, 0, 0, 0, 0, "no row on either side");
        }
        return new Case(group, pattern, Matched, r.AppRows, r.OwnRows, 0, a!.Values.Count(v => !double.IsNaN(v)), "");
    }

    /// <summary>The case as the settlement left it: its settled pair, and "differs" when it was never settled.</summary>
    internal static Case Judge(string group, Settlement s)
    {
        var c = Judge(group, s.App, s.Own);
        if (!s.Cases.TryGetValue(group, out var how)) return c with { Result = NotReached, Values = 0, Why = "the settlement holds no word on this case" };
        c = c with { SettledBy = how.How, Rounds = how.Rounds };
        if (s.IsOpen(group)) return c.Result == NotReached && c.Why != "no row on either side" ? c with { Why = $"{c.Why}; {how.Why}" } : c with { Result = Differs, Values = 0, Why = how.Why };
        if (c.Result == NoneOnEitherSide && s.IsOpen(ProofRegistry.MayBeEmpty[group])) return c with { Result = NotReached, Why = $"no row on either side, and '{ProofRegistry.MayBeEmpty[group]}', which its rows are drawn from, was not settled" };
        return c.Why.Length == 0 ? c with { Why = how.Why } : c;
    }

    /// <summary>Every line either side leaves unexplained, as the gate prints it: company, code, name, month and both amounts.</summary>
    internal static List<string> Unexplained(Settlement s, Func<string, string> name)
    {
        var all = new List<string>();
        foreach (var g in s.App.Groups.Keys.Union(s.Own.Groups.Keys).Where(g => g.EndsWith("drill " + Independent.UnexplainedAmount, StringComparison.Ordinal)).OrderBy(g => g, StringComparer.Ordinal))
        {
            var (a, o) = (s.App.Groups.GetValueOrDefault(g), s.Own.Groups.GetValueOrDefault(g));
            string Said(Dictionary<string, double>? side, string line) => side is not null && side.TryGetValue(line, out var v) ? v.ToString("#,0.00", CultureInfo.InvariantCulture) : "no such line";
            foreach (var line in (a?.Keys ?? Enumerable.Empty<string>()).Union(o?.Keys ?? Enumerable.Empty<string>()).OrderBy(k => k, StringComparer.Ordinal))
                if ((a?.GetValueOrDefault(line) ?? 0) != 0 || (o?.GetValueOrDefault(line) ?? 0) != 0)
                    all.Add($"{g.Split(" / ")[1]} | line {line.Split('/')[0]} {name(line.Split('/')[0])}, {line.Split('/')[^1]} | ledger rows less the posted line: app {Said(a, line)}, Deltek {Said(o, line)}");
        }
        return all;
    }

    internal void Add(Case c) => _cases[c.Group] = c;

    /// <summary>The cases of this run, and a line for each group of the checked-in list it did not compare.</summary>
    internal List<Case> Cases()
    {
        var all = _cases.Values.ToList();
        foreach (var (pattern, n) in _expected)
        {
            var missing = n - _cases.Values.Count(c => c.Pattern == pattern);
            if (missing > 0) all.Add(new Case(pattern, pattern, NotReached, 0, 0, 0, 0, $"{missing} of {n} groups were not compared in this run"));
        }
        return all.OrderBy(c => c.Group, StringComparer.Ordinal).ToList();
    }

    internal List<Metric> Metrics(IReadOnlyDictionary<string, string[]> proofs, IReadOnlyDictionary<string, string> reasons, IReadOnlyList<string> removing)
    {
        var byPattern = Cases().ToLookup(c => c.Pattern, StringComparer.Ordinal);
        Metric Of(string key, string[] groups)
        {
            var mine = groups.SelectMany(g => byPattern[g].DefaultIfEmpty(new Case(g, g, NotReached, 0, 0, 0, 0, "not in this run"))).ToList();
            foreach (var bad in new[] { Differs, NotReached, CannotBeProved })
                if (mine.Where(c => c.Result == bad).ToList() is { Count: > 0 } those) return new Metric(key, bad, groups, string.Join("; ", those.Select(c => c.Group)));
            if (mine.Where(c => c.Result == NoneOnEitherSide).ToList() is { Count: > 0 } bare) return new Metric(key, NotReached, groups, "no row on either side, which proves no figure: " + string.Join("; ", bare.Select(c => c.Group)));
            // Third review, P4: a value in EACH figure the metric rests on (over its scopes and years), not one value among them all.
            var blank = mine.GroupBy(c => c.Pattern, StringComparer.Ordinal).Where(g => g.Sum(c => c.Values) == 0).Select(g => g.Key).ToList();
            // Less those that are blank by rule on some days, as long as another figure of the metric holds a value.
            if (mine.Any(c => c.Values > 0)) blank.RemoveAll(ProofRegistry.BlankByRule.ContainsKey);
            if (mine.Count == 0 || blank.Count > 0) return new Metric(key, NotReached, groups, "every row compared was blank" + (blank.Count == 0 ? "" : ": " + string.Join("; ", blank)));
            return new Metric(key, Replay ? MatchedInReplay : Proved, groups, "");
        }
        return proofs.Select(p => Of(p.Key, p.Value))
            .Concat(reasons.Select(r => new Metric(r.Key, HasReason, Array.Empty<string>(), r.Value)))
            .Concat(removing.Select(k => new Metric(k, Removing, Array.Empty<string>(), "being taken out of the dictionary")))
            .OrderBy(m => m.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>Writes the file whole (to a side file, then moved over it) and returns the metrics in it.</summary>
    internal List<Metric> Write(string? path = null)
    {
        path ??= OwnPath;
        var cases = Cases();
        var metrics = Metrics(ProofRegistry.Proofs, ProofRegistry.Reasons, ProofRegistry.BeingRemoved);
        int N(string s) => cases.Count(c => c.Result == s);
        int M(string s) => metrics.Count(m => m.Status == s);
        static object Said(IEnumerable<Figures.RatesRead>? reads) { var r = Figures.RatesRead.Worst(reads ?? Enumerable.Empty<Figures.RatesRead>()); return new { source = r.Source, days = r.Days, finals = r.Finals }; }
        var (commit, dirty) = Source.Value;
        var json = JsonSerializer.Serialize(new
        {
            schema = 3,
            source = Replay ? "replay" : "live",
            commit,
            dirty,
            startedAt = _started.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
            writtenAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
            deltekReadOn = ReadOn,
            settlement = Settled is null ? null : new
            {
                maxRounds = Settlement.MaxRounds,
                reads = Settled.Reads.Select(r => new { round = r.Round, tablesMoved = r.Moved, casesRead = r.CasesRead, casesLeft = r.CasesLeft }),
                readAgain = Settled.Cases.Values.Count(c => c.How == Settlement.ReadAgain),
                notSettled = Settled.Cases.Values.Count(c => c.How == Settlement.NotSettled),
            },
            rates = new { app = Said(Settled?.AppRates), proof = Said(Settled?.OwnRates) },
            partsNotReached = PartsNotReached,
            unexplainedLines = UnexplainedLines,
            caseCounts = new { all = cases.Count, matched = N(Matched), differs = N(Differs), cannotBeProved = N(CannotBeProved), notReached = N(NotReached), noneOnEitherSide = N(NoneOnEitherSide) },
            metricCounts = new { all = metrics.Count, proved = M(Proved), matchedInReplayOnly = M(MatchedInReplay), differs = M(Differs), notReached = M(NotReached), cannotBeProved = M(CannotBeProved), withReason = M(HasReason), beingRemoved = M(Removing) },
            cases = cases.Select(c => new { group = c.Group, pattern = c.Pattern, result = c.Result, appRows = c.AppRows, deltekRows = c.DeltekRows, rowsOff = c.RowsOff, settledBy = c.SettledBy, rounds = c.Rounds, why = c.Why, trail = Settled?.Trail.GetValueOrDefault(c.Group) }),
            metrics = metrics.Select(m => new { key = m.Key, status = m.Status, groups = m.Groups, why = m.Why }),
            groupsSeen = GroupsSeen.OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new { pattern = g.Key, count = g.Value }),
        }, new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path + ".part", json);
        File.Move(path + ".part", path, overwrite: true);
        return metrics;
    }

    /// <summary>The commit this test program was built from (the SDK stamps it), and whether the products' sources differ from it now.</summary>
    private static readonly Lazy<(string Commit, bool Dirty)> Source = new(() =>
    {
        var built = typeof(DeltekProofResult).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var plus = built.IndexOf('+');
        var head = Git("rev-parse HEAD").Trim();
        var commit = plus >= 0 ? built[(plus + 1)..] : head;
        return (commit, commit != head || Git("status --porcelain -- :(glob)Kor.*/**").Trim().Length > 0);
    });

    private static string Git(string arguments)
    {
        using var p = Process.Start(new ProcessStartInfo("git", arguments) { WorkingDirectory = XamlStaticResourceOrderTests.GetRepoRoot(), RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode == 0 ? text : throw new InvalidOperationException($"git {arguments}: exit {p.ExitCode}");
    }
}
