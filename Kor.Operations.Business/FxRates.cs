#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Kor.Operations.App.Options;

namespace Kor.Operations.Financials;

// THE US DOLLAR RULE, ONCE (board row 10572). Ian, 22 Dec 2026 ("yes - go - efficiently"):
//   1. One rule on every screen and in the MCP server: a US dollar amount converts at the average rate of the year
//      it belongs to.
//   2. A closed year is fixed: the accountants' final rate when one is entered, otherwise the average of that
//      year's published daily rates.
//   3. The current year is the average of the published daily rates so far this year, refreshed automatically, and
//      marked provisional on screen until the year closes.
// The published rate is the Bank of Canada's daily USD to CAD rate, kept in KorTransmittals dbo.FxDailyRate by the
// FileSync service's FxDailyRates job; the accountants' final rates are dbo.FxYearFinalRate (migration 017).
//
// FxRates is one read of the two tables, held unchanged: a screen takes one FxRates for a load and asks it for every
// year it shows, so one screen never mixes two reads. FxRates.ForYear is the rule. The cases, in the order tried:
//   a. a final rate is entered for the year                          -> that rate, final.
//   b. the year is not over yet, and has published days              -> their average so far, PROVISIONAL.
//   c. the year is over, and its published days are all stored       -> their average, final.
//      (over but the stored days stop before 29 Dec and no later day is stored: the average of what is stored,
//       PROVISIONAL, with the date they stop.)
//   d. the year has started but no day of it is published yet        -> the previous year's average, PROVISIONAL.
//   e. the year has not started                                      -> the current year's rate (by this rule), PROVISIONAL.
//   f. the year is before the published series, the tables are empty,
//      missing or unreadable, or the year has no stored day          -> the CONFIGURED rate the caller used before
//      this rule (FxConfiguredRates), PROVISIONAL, with the reason.
// A year's average is the plain mean of its published daily rates, rounded to 6 decimal places (half away from
// zero): the precision of the accountants' own figures (1.378457), and a figure another reader can reproduce.

/// <summary>Which of the rule's cases gave a year its rate.</summary>
public enum FxRateBasis
{
    /// <summary>The accountants' final rate, entered in dbo.FxYearFinalRate.</summary>
    FinalEntered,

    /// <summary>A closed year: the average of that year's published daily rates.</summary>
    YearAverage,

    /// <summary>The current year (or a closed year whose stored days stop early): the average of the days so far.</summary>
    YearAverageSoFar,

    /// <summary>The first days of a year, before its first published rate: the previous year's average.</summary>
    PreviousYearAverage,

    /// <summary>A year that has not started: the current year's rate.</summary>
    CurrentYearForLaterYear,

    /// <summary>No published rate applies: the configured rate used before this rule.</summary>
    Configured,
}

/// <summary>Which configured rate a caller used before the rule. It matters only in case f.</summary>
public enum FxConfiguredUse
{
    /// <summary>Financials.Billed.UsdToCadRate: the one flat rate of most screens.</summary>
    Billed,

    /// <summary>Financials.Cash.UsdToCadRate: the flat rate of the cash position.</summary>
    Cash,

    /// <summary>Financials.Billed.UsdToCadRateByYear, else the flat Billed rate: Partner Financials.</summary>
    ByYear,
}

/// <summary>One published day, as stored in dbo.FxDailyRate.</summary>
public sealed record FxDailyRate(DateOnly Date, decimal UsdToCad);

/// <summary>One accountants' final rate, as stored in dbo.FxYearFinalRate.</summary>
public sealed record FxYearFinalRate(int Year, decimal UsdToCad, string EnteredBy, string? Note = null);

/// <summary>
/// The rate of one year under the rule: the rate, whether it is final or provisional, the published days it rests on
/// (0 when it rests on none), the last of those days, and why, in words fit to show.
/// </summary>
public sealed record FxYearRate(int Year, decimal Rate, bool IsProvisional, FxRateBasis Basis, int Days, DateOnly? LastDate, string Reason)
{
    public double RateAsDouble => (double)Rate;

    /// <summary>"1.39347 CAD per USD": the rate as every screen writes it (up to 6 decimals, no trailing zeros).</summary>
    public string RateText => FxRates.RateText(Rate);

    /// <summary>"1.39347 CAD per USD (provisional). The average of the 243 published daily rates of 2026 so far ..."</summary>
    public string Describe()
        => $"{RateText} CAD per USD ({(IsProvisional ? "provisional" : "final")}). {Reason}";
}

/// <summary>
/// The rates in App.config / appsettings from before the rule. Read HERE and nowhere else: they are used only in the
/// rule's case f (a year before the published series, or tables that are empty, missing or unreadable).
/// </summary>
public sealed record FxConfiguredRates(double Billed, double Cash, IReadOnlyDictionary<int, (double Rate, bool IsProvisional)> ByYear)
{
    public static FxConfiguredRates From(FinancialsOptions? options)
        => new(
            OrgFx.ParseUsdToCadRate(options?.BilledUsdToCadRate),
            OrgFx.ParseUsdToCadRate(options?.CashUsdToCadRate),
            OrgFx.ParseUsdToCadRateTable(options?.UsdToCadRateByYear));

    public decimal For(int year, FxConfiguredUse use)
        => (decimal)(use switch
        {
            FxConfiguredUse.Cash => Cash,
            FxConfiguredUse.ByYear => OrgFx.ResolveUsdToCadRate(ByYear, year, Billed).Rate,
            _ => Billed,
        });

    public static string SettingName(FxConfiguredUse use)
        => use switch
        {
            FxConfiguredUse.Cash => "Financials.Cash.UsdToCadRate",
            FxConfiguredUse.ByYear => "Financials.Billed.UsdToCadRateByYear",
            _ => "Financials.Billed.UsdToCadRate",
        };
}

/// <summary>One read of the two rate tables, and the rule over it. Unchanging once built.</summary>
public sealed class FxRates
{
    /// <summary>A year's stored days are taken as all of it when they reach this day of December (the last business
    /// day of a year is never earlier), or when a day of a later year is stored.</summary>
    public const int YearCompleteFromDecemberDay = 29;

    public const int AverageDecimals = 6;

    private readonly Dictionary<int, YearDays> _years;
    private readonly Dictionary<int, FxYearFinalRate> _finals;
    private readonly FxConfiguredRates _configured;

    private FxRates(Dictionary<int, YearDays> years, Dictionary<int, FxYearFinalRate> finals, FxConfiguredRates configured, DateOnly today, bool tablesRead, string status)
    {
        _years = years;
        _finals = finals;
        _configured = configured;
        Today = today;
        TablesRead = tablesRead;
        Status = status;
        if (years.Count > 0)
        {
            FirstDate = years.Values.Min(y => y.First);
            LastDate = years.Values.Max(y => y.Last);
            DayCount = years.Values.Sum(y => y.Count);
        }
    }

    /// <summary>The day the rule calls today: it decides which year is the current one.</summary>
    public DateOnly Today { get; }

    /// <summary>False when the tables were missing or could not be read: every year is then case f.</summary>
    public bool TablesRead { get; }

    /// <summary>What was read, or why nothing was, in words fit to show.</summary>
    public string Status { get; }

    public DateOnly? FirstDate { get; }

    public DateOnly? LastDate { get; }

    public int DayCount { get; }

    public IReadOnlyCollection<int> FinalYears => _finals.Keys;

    public static FxRates Build(
        IEnumerable<FxDailyRate> daily,
        IEnumerable<FxYearFinalRate> finals,
        FxConfiguredRates configured,
        DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(daily);
        ArgumentNullException.ThrowIfNull(finals);
        ArgumentNullException.ThrowIfNull(configured);

        var years = new Dictionary<int, YearDays>();
        var seen = new HashSet<DateOnly>();
        foreach (var d in daily)
        {
            if (d.UsdToCad <= 0m || !seen.Add(d.Date))
                continue; // the table's key and check constraint already refuse both; a test double may not
            if (!years.TryGetValue(d.Date.Year, out var y))
                years[d.Date.Year] = y = new YearDays { First = d.Date, Last = d.Date };
            y.Count++;
            y.Sum += d.UsdToCad;
            if (d.Date < y.First) y.First = d.Date;
            if (d.Date > y.Last) y.Last = d.Date;
        }

        var finalByYear = new Dictionary<int, FxYearFinalRate>();
        foreach (var f in finals)
        {
            if (f.UsdToCad > 0m)
                finalByYear[f.Year] = f;
        }

        var days = years.Values.Sum(y => y.Count);
        var status = days == 0
            ? (finalByYear.Count == 0
                ? "The US dollar rate tables are empty: no daily rate is stored yet."
                : $"No daily rate is stored yet; {finalByYear.Count} final year rate(s) entered.")
            : $"{days.ToString("N0", CultureInfo.InvariantCulture)} published daily rates, {Day(years.Values.Min(y => y.First))} to {Day(years.Values.Max(y => y.Last))}; {finalByYear.Count} final year rate(s) entered.";
        return new FxRates(years, finalByYear, configured, today, tablesRead: true, status);
    }

    /// <summary>The tables are missing or could not be read: every year gets its configured rate, provisional, with <paramref name="reason"/>.</summary>
    public static FxRates NotRead(FxConfiguredRates configured, DateOnly today, string reason)
    {
        ArgumentNullException.ThrowIfNull(configured);
        return new FxRates(new Dictionary<int, YearDays>(), new Dictionary<int, FxYearFinalRate>(), configured, today, tablesRead: false, reason);
    }

    /// <summary>The rule. <paramref name="configuredUse"/> matters only when no published rate applies (case f).</summary>
    public FxYearRate ForYear(int year, FxConfiguredUse configuredUse = FxConfiguredUse.Billed)
    {
        // a. the accountants' final rate
        if (_finals.TryGetValue(year, out var final))
        {
            _years.TryGetValue(year, out var finalDays);
            return new FxYearRate(year, final.UsdToCad, false, FxRateBasis.FinalEntered, finalDays?.Count ?? 0, finalDays?.Last,
                $"The accountants' final rate for {year}.");
        }

        // e. a year that has not started
        //    (when the current year itself has no published rate, this year falls to case f on its own configured
        //    value, as it did before the rule, and not on the current year's)
        if (year > Today.Year && ForYear(Today.Year, configuredUse) is { Basis: not FxRateBasis.Configured } current)
        {
            return current with
            {
                Year = year,
                IsProvisional = true,
                Basis = FxRateBasis.CurrentYearForLaterYear,
                Reason = $"{year} has not started, so the {Today.Year} rate is used. {current.Reason}",
            };
        }

        if (_years.TryGetValue(year, out var days))
        {
            var average = Average(days);

            // b. the current year
            if (year == Today.Year)
            {
                return new FxYearRate(year, average, true, FxRateBasis.YearAverageSoFar, days.Count, days.Last,
                    $"The average of the {days.Count} published daily rates of {year} so far, to {Day(days.Last)} (Bank of Canada). Provisional until the year closes.");
            }

            // c. a closed year
            var complete = LastDate is { } last && last.Year > year
                           || days.Last >= new DateOnly(year, 12, YearCompleteFromDecemberDay);
            return complete
                ? new FxYearRate(year, average, false, FxRateBasis.YearAverage, days.Count, days.Last,
                    $"The average of the {days.Count} published daily rates of {year} (Bank of Canada).")
                : new FxYearRate(year, average, true, FxRateBasis.YearAverageSoFar, days.Count, days.Last,
                    $"The average of the {days.Count} published daily rates of {year} stored so far: they stop at {Day(days.Last)}, so the year's average is not complete.");
        }

        // d. the first days of the current year
        if (year == Today.Year && _years.TryGetValue(year - 1, out var previous))
        {
            return new FxYearRate(year, Average(previous), true, FxRateBasis.PreviousYearAverage, previous.Count, previous.Last,
                $"No daily rate is published for {year} yet, so the average of the {previous.Count} published daily rates of {year - 1} is used, to {Day(previous.Last)}.");
        }

        // f. nothing published applies
        string why;
        if (!TablesRead)
            why = Status;
        else if (FirstDate is null)
            why = "No daily rate is stored yet.";
        else if (year > Today.Year)
            why = $"{year} has not started and {Today.Year} has no published rate.";
        else if (year < FirstDate.Value.Year)
            why = $"The published daily rates start on {Day(FirstDate.Value)}, after {year}.";
        else
            why = $"No daily rate is stored for {year}.";
        return new FxYearRate(year, _configured.For(year, configuredUse), true, FxRateBasis.Configured, 0, null,
            $"{why} The configured rate ({FxConfiguredRates.SettingName(configuredUse)}) is used.");
    }

    /// <summary>A balance at a date (cash, receivables) converts at the rate of the year the date is in.</summary>
    public FxYearRate ForDate(DateOnly date, FxConfiguredUse configuredUse = FxConfiguredUse.Billed)
        => ForYear(date.Year, configuredUse);

    public static string RateText(decimal rate) => rate.ToString("0.######", CultureInfo.InvariantCulture);

    private static decimal Average(YearDays y)
        => Math.Round(y.Sum / y.Count, AverageDecimals, MidpointRounding.AwayFromZero);

    private static string Day(DateOnly d) => d.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    private sealed class YearDays
    {
        public int Count;
        public decimal Sum;
        public DateOnly First;
        public DateOnly Last;
    }
}
