#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Kor.Operations.Core.Fx;
using Xunit;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// Row 10572, part 9: the US-affected figures at the one flat rate of before the rule (1.36; the partner page's own year
/// table) and under the rule, for Ian. From a kept read of the raw Deltek tables (KOR_PROOF_CACHE), calculated twice by
/// the proof's independent side: flat, and with the rate tables filled, in a test double, from the saved Bank of Canada
/// response (the fetch job's fixture) plus 2025 = 1.3985 as final, which is what migration 017 and the job's first run
/// leave in the tables. Writes the file named in KOR_FX_REPORT; does nothing without both variables.
/// It proves nothing by itself, and it is the independent side's arithmetic, not the app's screens: the app is held to
/// that side by the live proof, which today can only prove the empty-table case.
/// </summary>
public sealed class FxBeforeAfterReport
{
    [Fact]
    public void WriteTheUsAffectedFigures()
    {
        var cache = Environment.GetEnvironmentVariable("KOR_PROOF_CACHE");
        var path = Environment.GetEnvironmentVariable("KOR_FX_REPORT");
        if (string.IsNullOrWhiteSpace(cache) || string.IsNullOrWhiteSpace(path) || !File.Exists(Path.Combine(cache, "meta.txt"))) return;
        var today = DateTime.ParseExact(File.ReadAllLines(Path.Combine(cache, "meta.txt"))[0], "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var rates = FilledFromTheFixture();
        var beforeSide = new Independent(RawDeltek.FromFolder(cache), today) { FlatUsd = true };
        var afterSide = new Independent(RawDeltek.FromFolder(cache), today) { UsdRates = rates };
        var before = beforeSide.Calculate();
        var after = afterSide.Calculate();

        static string N(double v) => double.IsNaN(v) ? "blank" : v.ToString("#,0.00", CultureInfo.InvariantCulture);
        var single = new List<string>();
        var grouped = new List<string>();
        var movedFigures = 0;
        foreach (var group in after.Groups.Keys.Union(before.Groups.Keys).Where(g => g.Contains("[$", StringComparison.Ordinal)).OrderBy(g => g, StringComparer.Ordinal))
        {
            var b = before.Groups.GetValueOrDefault(group) ?? new();
            var a = after.Groups.GetValueOrDefault(group) ?? new();
            var rows = a.Keys.Union(b.Keys, StringComparer.OrdinalIgnoreCase)
                .Select(k => (Key: k, Before: b.TryGetValue(k, out var bv) ? bv : double.NaN, After: a.TryGetValue(k, out var av) ? av : double.NaN))
                .Where(r => !double.IsNaN(r.Before) && !double.IsNaN(r.After)).ToList();
            var moved = rows.Where(r => Math.Abs(r.Before - r.After) > 0.005).ToList();
            if (moved.Count == 0) continue;
            movedFigures += moved.Count;
            if (rows.Count == 1 && rows[0].Key.Length == 0)
                single.Add($"| {group} | {N(rows[0].Before)} | {N(rows[0].After)} | {N(rows[0].After - rows[0].Before)} |");
            else
                grouped.Add($"| {group} | {moved.Count:N0} of {rows.Count:N0} | {N(moved.Sum(r => r.Before))} | {N(moved.Sum(r => r.After))} | {N(moved.Sum(r => r.After - r.Before))} |");
        }

        var lines = new List<string>
        {
            "# US dollars in Canadian: the figures at the flat rate and under the rule (row 10572, part 9)",
            "",
            $"Raw Deltek tables read {today:yyyy-MM-dd}, calculated twice by the proof's independent side.",
            "Before: every US dollar at 1.36 (the partner pages at their own year table: 2024 1.3698, 2025 1.3985, 2026 1.378457).",
            "After: the rule, on the rate tables as migration 017 and the job's first run leave them (2,487 Bank of Canada days to 21 Dec 2026; 2025 = 1.3985 final).",
            afterSide.RatesNote(),
            $"Dollar figures that move: {movedFigures:N0}. Figures that do not move are not listed.",
            "",
            "## Single figures",
            "",
            "| Figure | At the flat rate | Under the rule | Change |",
            "|---|---:|---:|---:|",
        };
        lines.AddRange(single);
        lines.AddRange(new[] { "", "## Tables (rows that move, summed)", "", "| Table | Rows that move | At the flat rate | Under the rule | Change |", "|---|---:|---:|---:|---:|" });
        lines.AddRange(grouped);
        File.WriteAllLines(path, lines);
    }

    /// <summary>The two rate tables as a test double: the saved Bank of Canada response, read by the fetch job's own reader, and the seeded final.</summary>
    internal static Independent.OwnRates FilledFromTheFixture()
    {
        const string relative = "Kor.Operations.FileSync.Service.Tests/Fixtures/boc-valet-FXUSDCAD.json";
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (!File.Exists(candidate)) continue;
            var days = BankOfCanadaValet.ParseObservations(File.ReadAllText(candidate), out _);
            return Independent.OwnRates.From(days.Select(d => (d.Date.ToDateTime(TimeOnly.MinValue), d.UsdToCad)), new[] { (2025, 1.3985m) });
        }
        throw new FileNotFoundException("The saved Bank of Canada response was not found above " + AppContext.BaseDirectory, relative);
    }
}
