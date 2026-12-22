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
    internal sealed record Case(string Group, string Pattern, string Result, int AppRows, int DeltekRows, int RowsOff, int Values, string Why);
    internal sealed record Metric(string Key, string Status, IReadOnlyList<string> Groups, string Why);

    private readonly SortedDictionary<string, Case> _cases = new(StringComparer.Ordinal);
    private readonly IReadOnlyDictionary<string, int> _expected;
    private readonly DateTime _started = DateTime.Now;
    internal bool Replay { get; set; }
    internal string ReadOn { get; set; } = "";
    internal string Stability { get; set; } = "";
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
        if (group.Contains(ProofRegistry.NotInDeltek, StringComparison.Ordinal)) return new Case(group, pattern, CannotBeProved, a?.Count ?? 0, 0, 0, 0, "not kept in Deltek");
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
            if (mine.Count == 0 || mine.Sum(c => c.Values) == 0) return new Metric(key, NotReached, groups, "every row compared was blank");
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
        var (commit, dirty) = Source.Value;
        var json = JsonSerializer.Serialize(new
        {
            schema = 1,
            source = Replay ? "replay" : "live",
            commit,
            dirty,
            startedAt = _started.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
            writtenAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
            deltekReadOn = ReadOn,
            deltekDuringTheRead = Stability,
            partsNotReached = PartsNotReached,
            caseCounts = new { all = cases.Count, matched = N(Matched), differs = N(Differs), cannotBeProved = N(CannotBeProved), notReached = N(NotReached), noneOnEitherSide = N(NoneOnEitherSide) },
            metricCounts = new { all = metrics.Count, proved = M(Proved), matchedInReplayOnly = M(MatchedInReplay), differs = M(Differs), notReached = M(NotReached), cannotBeProved = M(CannotBeProved), withReason = M(HasReason), beingRemoved = M(Removing) },
            cases = cases.Select(c => new { group = c.Group, pattern = c.Pattern, result = c.Result, appRows = c.AppRows, deltekRows = c.DeltekRows, rowsOff = c.RowsOff, why = c.Why }),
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
