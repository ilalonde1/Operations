#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Kor.Operations.Financials;

// Single source of truth for the two FX-conversion primitives used across loaders,
// view-models, and KPI builders:
//   * IsUsaOrg(org)            — whether a row's PR.Org/CFGBanks.Org bucket is USD-denominated
//   * ParseUsdToCadRate(raw)   — config-string parser that rejects 0/negative and falls back to 1.36
//
// Before consolidation, IsUsaOrg lived in 4 files and was inlined in 3 more; the rate
// parser was duplicated 4× with subtly different fallbacks. Centralizing here keeps
// every FX rollup in the app on identical semantics.
public static class OrgFx
{
    public const double DefaultUsdToCadRate = 1.36;

    public static bool IsUsaOrg(string? org)
        => !string.IsNullOrWhiteSpace(org)
           && org!.Trim().Equals("USA", StringComparison.OrdinalIgnoreCase);

    public static double ParseUsdToCadRate(string? raw, double fallback = DefaultUsdToCadRate)
        => TryParseUsdToCadRate(raw, out var rate) ? rate : fallback;

    /// <summary>
    /// D90 (Codex 20 Dec): the one rate syntax: digits with an optional '.' decimal point ("1.36"), no grouping, no
    /// sign, finite and above zero. "1,36" used to be read as invariant thousands-grouped 136 (USD 100 became CAD
    /// 13,600) before the culture fallback was tried; it is now refused. False (and the caller's fallback) for anything
    /// else, so a caller can say the configured value was not used (<see cref="RateConfigProblem"/>).
    /// </summary>
    public static bool TryParseUsdToCadRate(string? raw, out double rate)
    {
        rate = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (!decimal.TryParse(raw.Trim(), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
                CultureInfo.InvariantCulture, out var v) || v <= 0m)
            return false;
        rate = (double)v;
        return double.IsFinite(rate);
    }

    /// <summary>D90: a sentence for the screen when a configured rate (or year table) was not used; null when all good.</summary>
    public static string? RateConfigProblem(string settingName, string? raw, double fallback = DefaultUsdToCadRate)
        => string.IsNullOrWhiteSpace(raw) || TryParseUsdToCadRate(raw, out _)
            ? null
            : $"{settingName} \"{raw}\" is not a rate like 1.36 (a '.' decimal point, no commas); {fallback.ToString("0.####", CultureInfo.InvariantCulture)} is used instead.";

    public static IReadOnlyDictionary<int, (double Rate, bool IsProvisional)> ParseUsdToCadRateTable(string? raw)
        => ParseUsdToCadRateTable(raw, out _);

    /// <summary>
    /// "2024:~1.3698,2025:1.3985": year:rate entries split on ',' (or ';'), '~' marks a provisional rate, each rate in
    /// the one syntax above. D90: an entry that does not parse is returned in <paramref name="rejected"/> instead of
    /// being dropped silently (a decimal comma, "2025:1,36", splits into "2025:1" and "36"; "36" is rejected).
    /// </summary>
    public static IReadOnlyDictionary<int, (double Rate, bool IsProvisional)> ParseUsdToCadRateTable(string? raw, out IReadOnlyList<string> rejected)
    {
        var result = new Dictionary<int, (double Rate, bool IsProvisional)>();
        var bad = new List<string>();
        rejected = bad;
        if (string.IsNullOrWhiteSpace(raw))
            return result;

        foreach (var entry in raw.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = entry.Split(':', 2, StringSplitOptions.TrimEntries);
            if (parts.Length != 2
                || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var year)
                || year < 1990 || year > 2100)
            {
                bad.Add(entry);
                continue;
            }

            var rateRaw = parts[1].Trim();
            var isProvisional = rateRaw.StartsWith("~", StringComparison.Ordinal);
            if (isProvisional)
                rateRaw = rateRaw.Substring(1).Trim();

            if (TryParseUsdToCadRate(rateRaw, out var rate))
                result[year] = (rate, isProvisional);
            else
                bad.Add(entry);
        }

        return result;
    }

    public static (double Rate, bool IsProvisional) ResolveUsdToCadRate(
        IReadOnlyDictionary<int, (double Rate, bool IsProvisional)> table,
        int year,
        double fallback)
    {
        if (table != null && table.TryGetValue(year, out var value))
            return value;

        return (fallback, true);
    }
}
