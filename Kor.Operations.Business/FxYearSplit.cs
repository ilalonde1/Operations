#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Kor.Operations.Financials;

// BOTH, AND THEY TIE (board row 10572, part 10). Ian, 22 Dec 2026: "Why can't we have both total across years and the
// ability to split by year???"
// A to-date total (a job's or a client's billed to date, the Billings To Date of a scope) is a position as of today:
// its US dollars convert at the current year's rate, so Fee = Billed + Backlog holds on every row. Where a reader OPENS
// such a total, this is the same US dollars split by the year they were invoiced in: each year's US dollar amount, that
// year's rate (final or provisional) and its Canadian amount; then one closing line that ties the sum of the years to
// the total shown, so the two never look like a contradiction:
//     sum of the years + "Difference from converting the whole at this year's rate" = the US dollar part of the total shown.
// Read per period on demand, for the one job, client or total opened (BillingSql.UsaBilledPerPeriod); never for every row.
// Canadian-dollar jobs have no split: with no US dollars there is nothing to show (Build returns null).

/// <summary>One year of a split: the US dollars invoiced in it, the year's rate under the rule, and their Canadian amount.
/// <paramref name="AwaitsConfirmation"/> (row 10707, the last look): the rate is the one entered as final that accounting has not
/// confirmed (FxRates.EnteredFinalAwaitsConfirmation, the condition FxRates.YearNote marks by). Words only: no amount reads it.
/// <paramref name="Basis"/>: what a provisional rate rests on, in FxRates.BasisWords' words (third review, row 1-4c).</summary>
public sealed record FxSplitYear(int Year, decimal Usd, decimal Rate, bool IsProvisional, decimal Cad, bool AwaitsConfirmation = false, string Basis = "");

/// <summary>A to-date total's US dollars by year, and the line that ties the years to the total as shown.</summary>
public sealed record FxYearSplit(IReadOnlyList<FxSplitYear> Years, int PositionYear, decimal PositionRate, bool PositionIsProvisional)
{
    /// <summary>What the rate of the total shown rests on, when it is provisional (row 1-4c).</summary>
    public string PositionBasis { get; init; } = "";

    /// <summary>The name of the closing line, as every screen writes it.</summary>
    public const string ClosingLineName = "Difference from converting the whole at this year's rate";

    public const string Heading = "US dollars in this total, by the year invoiced";

    public decimal UsdTotal => Years.Sum(y => y.Usd);

    /// <summary>Each year at its own rate, added up.</summary>
    public decimal CadByYear => Years.Sum(y => y.Cad);

    /// <summary>The same US dollars as the total on screen holds them: the whole at the current year's rate.</summary>
    public decimal CadAsShown => UsdTotal * PositionRate;

    /// <summary>The closing line: what converting the whole at this year's rate adds to (or takes from) the sum of the years.</summary>
    public decimal Difference => CadAsShown - CadByYear;

    /// <summary>
    /// The split of <paramref name="usdByYear"/> (a year and the US dollars invoiced in it) under <paramref name="fx"/>.
    /// Null when there are no US dollars at all: a Canadian-dollar job, client or scope shows no split.
    /// </summary>
    public static FxYearSplit? Build(FxRates fx, IEnumerable<(int Year, decimal Usd)> usdByYear, FxConfiguredUse configuredUse = FxConfiguredUse.Billed)
    {
        ArgumentNullException.ThrowIfNull(fx);
        ArgumentNullException.ThrowIfNull(usdByYear);
        var years = usdByYear.GroupBy(y => y.Year).Select(g => (Year: g.Key, Usd: g.Sum(x => x.Usd))).Where(y => y.Usd != 0m)
            .OrderBy(y => y.Year)
            .Select(y =>
            {
                var rate = fx.ForYear(y.Year, configuredUse);
                return new FxSplitYear(y.Year, y.Usd, rate.Rate, rate.IsProvisional, y.Usd * rate.Rate, FxRates.EnteredFinalAwaitsConfirmation(rate), FxRates.BasisWords(rate, sayWhyConfigured: false));
            }).ToList();
        if (years.Count == 0) return null;
        var position = fx.Position(configuredUse);
        return new FxYearSplit(years, position.Year, position.Rate, position.IsProvisional) { PositionBasis = FxRates.BasisWords(position, sayWhyConfigured: false) };
    }

    /// <summary>Why a configured rate is used, said once under the years that use one.</summary>
    public const string ConfiguredNote = "A configured rate is used where no published daily rate applies to the year.";

    /// <summary>The lines a detail shows, in order: the heading, one per year, the sum, the closing line, the total as shown, and
    /// <see cref="ConfiguredNote"/> when a rate is a configured one.</summary>
    public IReadOnlyList<string> Lines()
    {
        static string M(decimal v) => v.ToString("#,0.00", CultureInfo.InvariantCulture);
        // Row 1-4c: a provisional rate says what it rests on; it read "provisional" and nothing more.
        static string Kind(bool provisional, string basis) => !provisional ? "final" : basis.Length > 0 ? basis : "provisional";
        // Row 10707, the last look: a year whose entered final rate accounting has not confirmed says so here, as the rate notes do.
        static string YearKind(FxSplitYear y) => y.AwaitsConfirmation ? $"{Kind(y.IsProvisional, y.Basis)}, {FinancialCaveats.UsRateAwaitingShort}" : Kind(y.IsProvisional, y.Basis);
        // Row 10707, item 3: US dollars of no year (Deltek's period 0, or a period that cannot be read) stand on a line that says so and why they are at this year's rate.
        string YearLine(FxSplitYear y) => y.Year <= FxRates.NoYear
            ? $"No year: USD {M(y.Usd)} x {FxRates.RateText(y.Rate)} (provisional: {FxRates.NoYearWhy}) = CAD {M(y.Cad)}"
            : $"{y.Year}: USD {M(y.Usd)} x {FxRates.RateText(y.Rate)} ({YearKind(y)}) = CAD {M(y.Cad)}";
        var lines = new List<string> { Heading + ":" };
        lines.AddRange(Years.Select(YearLine));
        lines.Add($"Sum of the years: USD {M(UsdTotal)} = CAD {M(CadByYear)}");
        lines.Add($"{ClosingLineName}: CAD {M(Difference)}");
        lines.Add($"In the total shown: USD {M(UsdTotal)} x {FxRates.RateText(PositionRate)}, the {PositionYear} rate ({Kind(PositionIsProvisional, PositionBasis)}) = CAD {M(CadAsShown)}");
        if (Years.Select(y => y.Basis).Append(PositionBasis).Any(b => b.StartsWith(FxRates.ConfiguredShort, StringComparison.Ordinal))) lines.Add(ConfiguredNote);
        return lines;
    }

    public string ToText() => string.Join(Environment.NewLine, Lines());

    /// <summary>What a tooltip adds where it says a total is at the current year's rate.</summary>
    public const string InTheDetail = "The same US dollars split by the year invoiced, each at its own year's rate, are in the detail, with a closing line that ties them to this total.";
}
