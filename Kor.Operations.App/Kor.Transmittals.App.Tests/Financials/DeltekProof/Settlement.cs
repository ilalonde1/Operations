#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// How a figure is settled while Deltek is in use (Ian, 23 Dec: "It's a live actively used system"). The raw side is read before and
/// after the app's side. A case is settled when the app equals the independent figure of BOTH raw reads and those two are the same
/// figure. Every other case is read again, only the parts of the app that hold it, with the raw side read directly before and
/// after, up to <see cref="MaxRounds"/> times. What is still not settled differs, whatever its last values are.
/// A figure whose Deltek side never moved and that differs again on its first re-read is a real difference and is not read further,
/// except the cases of <see cref="ZeroByRule"/> while a table they count in moves.
/// COVERS: the rule, on any reader (the live one, a kept read, made-up ones). DOES NOT COVER: which part of the app holds a case
/// (AppFigures.Batches), or the comparison itself (Figures.Compare). A same-class fault it would NOT catch: a table that moved
/// and moved back between the two raw reads, whose value in between hid a fault of the app of exactly that amount.
/// </summary>
internal sealed class Settlement
{
    internal const int MaxRounds = 3;
    // The release gate knows these words (ReleaseGate.FirstRead, ReadAgain, NotSettled, NotReadAgain).
    internal const string FirstRead = "first read", ReadAgain = "read again", NotSettled = "not settled", NotReadAgain = "not read again";

    /// <summary>Collections is paused and these two read the INSTALLED server, not this commit (ReleaseGate.PausedCollectionsCases): never read again.</summary>
    internal static readonly IReadOnlyList<string> Paused = new[]
    {
        "7 Collections / installed server / Original [$]",
        "7 Collections / installed server / Outstanding [$]",
    };

    /// <summary>Cases whose Deltek side is 0 by rule, so it never moves, while the app counts disagreements between two of its own reads:
    /// a posting between those two reads shows as a count. By pattern, with the raw tables a posting moves (the start of their names).</summary>
    internal static readonly IReadOnlyDictionary<string, string[]> ZeroByRule = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["1 Overview / project page / pages whose total differs from the Overview [n]"] = new[] { "Ledger", "P2Ledger", "PR", "Time", "P2Time" },
    };

    /// <summary>One read of the app between two reads of the raw side. Moved: the raw tables that differ between those two, a line each.</summary>
    internal sealed record Reading(Figures App, Figures Before, Figures After, IReadOnlyList<string> Moved);
    /// <summary>One read again of some cases. A round reads its cases in several of these, so that each stands between two raw reads a short time apart.</summary>
    internal sealed record Batch(IReadOnlyCollection<string> Cases, Reading Reading);
    internal sealed record Outcome(string How, int Rounds, string Why);
    internal sealed record Read(int Round, IReadOnlyList<string> Moved, int CasesRead, int CasesLeft);

    /// <summary>The pair each case was last judged on. A settled case's pair is the one that settled it.</summary>
    internal Figures App { get; } = new();
    internal Figures Own { get; } = new();
    internal SortedDictionary<string, Outcome> Cases { get; } = new(StringComparer.Ordinal);
    internal List<Read> Reads { get; } = new();

    /// <summary>True when the case may not be taken as matching, even if the pair kept for it is equal.</summary>
    internal bool IsOpen(string group) => Cases.TryGetValue(group, out var o) && (o.How == NotSettled || (o.How == NotReadAgain && Paused.Contains(group)));

    /// <param name="first">The first read, whole.</param>
    /// <param name="read">Reads the cases named again, in round n.</param>
    /// <param name="stop">Before round n: why it may not be read (a part of the app failed, so the run is refused anyway), or null.</param>
    internal static async Task<Settlement> RunAsync(Reading first, Func<int, IReadOnlyCollection<string>, Task<IReadOnlyList<Batch>>> read, Func<int, string?> stop)
    {
        var s = new Settlement();
        var names = first.App.Groups.Keys.Union(first.Before.Groups.Keys).Union(first.After.Groups.Keys).ToList();
        var moved = new HashSet<string>(StringComparer.Ordinal);
        var open = new List<string>();
        foreach (var g in names)
        {
            s.Take(g, first);
            if (!Same(g, first.Before, first.After)) moved.Add(g);
            if (g.Contains(ProofRegistry.NotInDeltek, StringComparison.Ordinal)) s.Cases[g] = new Outcome(NotReadAgain, 0, "not kept in Deltek");
            else if (IsSettled(g, first)) s.Cases[g] = new Outcome(FirstRead, 0, "");
            else if (Paused.Contains(g)) s.Cases[g] = new Outcome(NotReadAgain, 0, "Collections is paused; it is read once");
            else open.Add(g);
        }
        s.Reads.Add(new Read(0, first.Moved, names.Count, open.Count));

        var firstSaid = open.ToDictionary(g => g, g => Say(g, first), StringComparer.Ordinal);
        var last = open.ToDictionary(g => g, _ => first, StringComparer.Ordinal);
        var round = 0;
        while (open.Count > 0 && round < MaxRounds && stop(round + 1) is null)
        {
            round++;
            var batches = await read(round, open);
            var left = new List<string>();
            foreach (var g in open)
            {
                if (batches.FirstOrDefault(b => b.Cases.Contains(g))?.Reading is not { } now)
                {
                    s.Cases[g] = new Outcome(NotSettled, round, $"not settled: read {round} again did not hold it; {Say(g, last[g])}");
                    continue;
                }
                s.Take(g, now);
                if (!Same(g, last[g].After, now.Before) || !Same(g, now.Before, now.After)) moved.Add(g);
                if (IsSettled(g, now)) s.Cases[g] = new Outcome(ReadAgain, round, $"settled on read {round} again; the first read: {firstSaid[g]}");
                else if (round < MaxRounds && (moved.Contains(g) || CountsAMovedTable(g, now.Moved))) left.Add(g);
                else s.Cases[g] = new Outcome(NotSettled, round, $"not settled after it was read {round} more time{(round == 1 ? "" : "s")}: {Say(g, now)}");
                last[g] = now;
            }
            // A case the first read did not have (a posting brought it) is held to the same rule from here on.
            foreach (var b in batches)
                foreach (var g in b.Reading.App.Groups.Keys.Union(b.Reading.Before.Groups.Keys).Union(b.Reading.After.Groups.Keys).Where(g => !last.ContainsKey(g) && !s.Cases.ContainsKey(g)))
                {
                    s.Take(g, b.Reading);
                    last[g] = b.Reading;
                    firstSaid[g] = $"it was not there, and came with read {round} again";
                    left.Add(g);
                }
            s.Reads.Add(new Read(round, batches.SelectMany(b => b.Reading.Moved).Distinct().ToList(), open.Count, left.Count));
            open = left;
        }
        foreach (var g in open) s.Cases[g] = new Outcome(NotSettled, round, $"not settled and not read further, because {stop(round + 1) ?? "it came with the last read allowed"}: {Say(g, last[g])}");
        return s;
    }

    private void Take(string group, Reading r)
    {
        foreach (var (to, from) in new[] { (App, r.App), (Own, r.After) })
            if (from.Groups.TryGetValue(group, out var rows)) to.Groups[group] = rows;
            else to.Groups.Remove(group);
    }

    private static bool IsSettled(string g, Reading r)
        => r.App.Groups.ContainsKey(g) && r.Before.Groups.ContainsKey(g) && r.After.Groups.ContainsKey(g)
            && Same(g, r.Before, r.After) && Figures.Compare(g, r.App, r.Before).Matches && Figures.Compare(g, r.App, r.After).Matches;

    /// <summary>The same figure from two raw reads: the same rows and the same values, less only what adding the same amounts in another
    /// order leaves in a double. It is NOT the comparison's own tolerance: a figure that moved inside that did move.</summary>
    internal static bool Same(string group, Figures one, Figures other)
    {
        var inOne = one.Groups.TryGetValue(group, out var a);
        var inOther = other.Groups.TryGetValue(group, out var b);
        if (!inOne || !inOther) return inOne == inOther;
        return a!.Count == b!.Count && a.All(row => b.TryGetValue(row.Key, out var v)
            && (row.Value.Equals(v) || Math.Abs(row.Value - v) <= Math.Min(Figures.Tolerance(group), 1e-9 * Math.Max(1, Math.Abs(v)))));
    }

    private static bool CountsAMovedTable(string group, IReadOnlyList<string> moved)
        => ZeroByRule.TryGetValue(ProofRegistry.Pattern(group), out var tables) && moved.Any(m => tables.Any(t => m.StartsWith(t, StringComparison.Ordinal)));

    /// <summary>The two sides of a case and what moved, for a person to read.</summary>
    private static string Say(string g, Reading r)
    {
        static string Sum(Figures f, string g) => f.Groups.TryGetValue(g, out var rows) ? rows.Values.Where(v => !double.IsNaN(v)).Sum().ToString("#,0.######", CultureInfo.InvariantCulture) : "no such group";
        var c = Figures.Compare(g, r.App, r.After);
        var deltek = Same(g, r.Before, r.After) ? $"Deltek {Sum(r.After, g)}, which did not move" : $"Deltek {Sum(r.Before, g)} before and {Sum(r.After, g)} after (the figure moved)";
        return $"app {Sum(r.App, g)}, {deltek}; {c.Off} rows off{string.Concat(c.Examples.Take(2).Select(e => ", " + e))}; moved meanwhile: {(r.Moved.Count == 0 ? "no table" : string.Join(", ", r.Moved))}";
    }
}
