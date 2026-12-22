#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// Item 1 of the leftovers (row 10464): every dollars-per-hour figure the rule moves, before and after, from a kept read of
/// the raw tables (KOR_PROOF_CACHE) by the proof's independent side, calculated twice: with no job left out, and with the
/// rule. Writes the file named in KOR_RATES_REPORT; does nothing without both variables. It proves nothing by itself: the
/// independent side is what the live proof holds the app to, before the rule and after it.
/// </summary>
public sealed class RatesBeforeAfterReport
{
    [Fact]
    public void WriteEveryFigureThatMoves()
    {
        var cache = Environment.GetEnvironmentVariable("KOR_PROOF_CACHE");
        var path = Environment.GetEnvironmentVariable("KOR_RATES_REPORT");
        if (string.IsNullOrWhiteSpace(cache) || string.IsNullOrWhiteSpace(path) || !File.Exists(Path.Combine(cache, "meta.txt"))) return;
        var today = DateTime.ParseExact(File.ReadAllLines(Path.Combine(cache, "meta.txt"))[0], "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var before = new Independent(RawDeltek.FromFolder(cache), today) { NoRateRule = true }.Calculate();
        var after = new Independent(RawDeltek.FromFolder(cache), today).Calculate();

        static string N(double v) => double.IsNaN(v) ? "blank" : v.ToString("#,0.##", CultureInfo.InvariantCulture);
        var lines = new List<string>
        {
            "# Dollars per hour, before and after the pre-2019 labour rule (item 1; waits for Ian's yes)",
            "",
            $"Raw Deltek tables read {today:yyyy-MM-dd}, calculated by the proof's independent side with no job left out (before) and with the rule (after).",
            "A rate of 0 is a dash on screen. Only figures that differ are listed; a group with none is named at the end.",
            "",
        };
        var same = new List<string>();
        var moved = 0;
        foreach (var group in after.Groups.Keys.Union(before.Groups.Keys).OrderBy(g => g, StringComparer.Ordinal))
        {
            var b = before.Groups.GetValueOrDefault(group) ?? new();
            var a = after.Groups.GetValueOrDefault(group) ?? new();
            var rows = a.Keys.Union(b.Keys, StringComparer.OrdinalIgnoreCase)
                .Select(k => (Key: k, Before: b.TryGetValue(k, out var bv) ? bv : double.NaN, After: a.TryGetValue(k, out var av) ? av : double.NaN))
                .Where(r => !(double.IsNaN(r.Before) && double.IsNaN(r.After)) && !(Math.Abs(r.Before - r.After) <= 0.005))
                .OrderBy(r => r.Key, StringComparer.Ordinal).ToList();
            if (rows.Count == 0) { if (group.Contains("per hour", StringComparison.OrdinalIgnoreCase) || group.Contains("/Hours", StringComparison.Ordinal) || group.Contains("no rate", StringComparison.Ordinal)) same.Add(group); continue; }
            moved += rows.Count;
            lines.Add($"## {group}: {rows.Count:N0} of {Math.Max(a.Count, b.Count):N0} rows move");
            lines.Add("");
            lines.Add("| Row | Before | After |");
            lines.Add("|---|---:|---:|");
            lines.AddRange(rows.Select(r => $"| {(r.Key.Length == 0 ? "(the figure)" : r.Key)} | {N(r.Before)} | {N(r.After)} |"));
            lines.Add("");
        }
        lines.Insert(4, $"Figures that move: {moved:N0}.");
        lines.Add("## Dollars-per-hour groups with no figure that moves");
        lines.Add("");
        lines.AddRange(same.Select(g => "- " + g));
        File.WriteAllLines(path!, lines);
    }
}
