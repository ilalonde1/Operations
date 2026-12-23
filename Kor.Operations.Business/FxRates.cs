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
//      (over but the stored days stop before the year's last business day and no later day is stored: the average of what is stored,
//       PROVISIONAL, with the date they stop.)
//   d. the year has started but no day of it is stored yet           -> the previous year's average of stored days, PROVISIONAL
//      (the previous year needs stored days for this: with only a final rate entered for it, the year falls to case f).
//   e. the year has not started                                      -> the current year's rate (by this rule), PROVISIONAL.
//   f. the year is before the published series, the tables are empty,
//      missing or unreadable, or the year has no stored day          -> the CONFIGURED rate the caller used before
//      this rule (FxConfiguredRates), PROVISIONAL, with the reason.
//   g. the amount belongs to NO year (Deltek's period 0, the opening balance: invoices carried in when the ledger began; a year
//      of 0 or below, or period text that holds no year) -> the current year's rate (by this rule), PROVISIONAL, with the reason.
//      Tried FIRST, before case a. An ASSUMPTION made for Ian by the Operations lead on 23 Dec 2026 (row 10707), not yet confirmed
//      by him: such an amount cannot be split by year, the to-date totals it is part of convert at this year's rate, and case e
//      already sends a year that has not started there. A real year before the published series (2015, say) is still case f.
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

    /// <summary>An amount of no year (Deltek's period 0, the opening balance): the current year's rate.</summary>
    CurrentYearForNoYear,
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
/// The rates in App.config / appsettings from before the rule. Read for conversion HERE and nowhere else (EveryConversionGoesThroughTheRuleTests; the Financials window also parses
/// them to say when one could not be read): they are used only in the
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

}

/// <summary>One read of the two rate tables, and the rule over it. Unchanging once built.</summary>
public sealed class FxRates
{
    public const int AverageDecimals = 6;

    /// <summary>The last weekday of a year: the last day the Bank of Canada can publish a rate for it (31 December is a
    /// business day there unless it falls on a weekend).</summary>
    public static DateOnly LastBusinessDay(int year)
    {
        var d = new DateOnly(year, 12, 31);
        while (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) d = d.AddDays(-1);
        return d;
    }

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

    /// <summary>The year of an amount that belongs to no year (case g): what Deltek's period 0 divides to, and what period text
    /// with no year in it is given.</summary>
    public const int NoYear = 0;

    /// <summary>Case g in plain words, as a rate's reason starts and as the split by year says it.</summary>
    public const string NoYearReason = "An opening balance belongs to no year: it is converted at this year's rate.";

    /// <summary>The same reason as it stands inside a line or a tooltip.</summary>
    public const string NoYearWhy = "an opening balance belongs to no year, so it is converted at this year's rate";

    /// <summary>The rule. <paramref name="configuredUse"/> matters only when no published rate applies (case f).</summary>
    public FxYearRate ForYear(int year, FxConfiguredUse configuredUse = FxConfiguredUse.Billed)
    {
        // g. no year: the current year's rate, whatever case gives it (row 10707, 23 Dec 2026; the header says why)
        if (year <= NoYear)
        {
            var thisYear = ForYear(Today.Year, configuredUse);
            return thisYear with
            {
                Year = NoYear,
                IsProvisional = true,
                Basis = FxRateBasis.CurrentYearForNoYear,
                Reason = $"{NoYearReason} {thisYear.Reason}",
            };
        }

        // a. the accountants' final rate
        if (_finals.TryGetValue(year, out var final))
        {
            _years.TryGetValue(year, out var finalDays);
            // Row 10652: 1.3985 for 2025 was worked out from Daler's figures, not given by the accountants. The words say so
            // while that is the rate entered; the rate, and that it is final, are unchanged.
            return new FxYearRate(year, final.UsdToCad, false, FxRateBasis.FinalEntered, finalDays?.Count ?? 0, finalDays?.Last,
                AwaitsConfirmation(year, final.UsdToCad)
                    ? $"Entered as the final rate for {year}. {FinancialCaveats.UsRateAwaitingNote}"
                    : $"The accountants' final rate for {year}.");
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
                           || days.Last >= LastBusinessDay(year);   // every published day of the year is stored (code review 22 Dec, M4)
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
                $"No daily rate is stored for {year} yet, so the average of the {previous.Count} published daily rates of {year - 1} is used, to {Day(previous.Last)}.");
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
            $"{why} The configured rate is used.");
    }

    /// <summary>A balance at a date (cash, receivables) converts at the rate of the year the date is in.</summary>
    public FxYearRate ForDate(DateOnly date, FxConfiguredUse configuredUse = FxConfiguredUse.Billed)
        => ForYear(date.Year, configuredUse);

    public static string RateText(decimal rate) => rate.ToString("0.######", CultureInfo.InvariantCulture);

    // ---- what every converting place calls (phase 2) --------------------------------------------------

    /// <summary>
    /// The one read for a load. The options carry where the tables are (<see cref="FinancialsOptions.FxRatesConnection"/>)
    /// or, in tests, a fixed source. Neither set: configured rates, provisional (case f). Never throws.
    /// </summary>
    public static FxRates Load(FinancialsOptions? options)
        => options?.FxRatesSource is { } source
            ? source.Load()
            : new FxRateStore(options?.FxRatesConnection, FxConfiguredRates.From(options)).Load();

    /// <summary>
    /// What a figure holder says before anything is loaded (an empty result, a screen with no snapshot yet): the rule's
    /// case f on the built-in default, provisional. In place of a literal rate in a property default or a "?? 1.36".
    /// </summary>
    public static FxRates Unloaded => NotRead(FxConfiguredRates.From(null), DateOnly.FromDateTime(DateTime.Now), "No rate is loaded yet.");

    /// <summary>
    /// TESTS ONLY: every year at one given rate (the rule's case f on that rate). The class check
    /// (EveryConversionGoesThroughTheRuleTests) refuses a call of this from product code.
    /// </summary>
    public static FxRates FixedForTests(double rate)
        => NotRead(new FxConfiguredRates(rate, rate, new Dictionary<int, (double Rate, bool IsProvisional)>()), DateOnly.FromDateTime(DateTime.Now), "A fixed test rate.");

    /// <summary>
    /// For figures that came with no read of the rates (a result built by a test, a screen before its first result): the
    /// configured rates of <paramref name="options"/>, provisional, saying so. No SQL is read.
    /// </summary>
    public static FxRates WithoutARead(FinancialsOptions? options)
        => NotRead(FxConfiguredRates.From(options), DateOnly.FromDateTime(DateTime.Now), "No rate was read with these figures.");

    /// <summary>The position rate of <see cref="Unloaded"/>.</summary>
    public static double UnloadedRate => Unloaded.PositionRate();

    /// <summary>
    /// The one read for a load asked from a window: the SQL read runs off the calling thread (code review 22 Dec, O2).
    /// When no SQL would be read (a fixed source, or no connection) the task is already complete, so nothing is queued.
    /// </summary>
    public static System.Threading.Tasks.Task<FxRates> LoadOffThreadAsync(FinancialsOptions? options, System.Threading.CancellationToken ct = default)
        => options?.FxRatesSource is null && !string.IsNullOrWhiteSpace(options?.FxRatesConnection)
            ? System.Threading.Tasks.Task.Run(() => Load(options), ct)
            : System.Threading.Tasks.Task.FromResult(Load(options));

    /// <summary>The CAD-per-USD rate of an amount that belongs to <paramref name="year"/>.</summary>
    public double Rate(int year, FxConfiguredUse configuredUse = FxConfiguredUse.Billed)
        => ForYear(year, configuredUse).RateAsDouble;

    /// <summary>The rate of an amount in a Deltek period (yyyymm): its year's rate.</summary>
    public double RateForPeriod(int period, FxConfiguredUse configuredUse = FxConfiguredUse.Billed)
        => Rate(period / 100, configuredUse);

    /// <summary>The same for a period held as text ("202612"); text that holds no year ("0", the opening balance) is an amount of
    /// no year, case g: the current year's rate, through the same door as the integer paths.</summary>
    public double RateForPeriod(string? period, FxConfiguredUse configuredUse = FxConfiguredUse.Billed)
        => Rate(YearOfPeriod(period) ?? NoYear, configuredUse);

    public static int? YearOfPeriod(string? period)
    {
        var p = (period ?? string.Empty).Trim();
        return p.Length >= 4 && int.TryParse(p.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var y) && y is >= 1990 and <= 2100 ? y : null;
    }

    /// <summary>
    /// The rate of a BALANCE or a to-date position as it stands at <see cref="Today"/> (receivables, cash, backlog, a
    /// job's fee and totals to date): the rate of today's year.
    /// </summary>
    public FxYearRate Position(FxConfiguredUse configuredUse = FxConfiguredUse.Billed)
        => ForDate(Today, configuredUse);

    public double PositionRate(FxConfiguredUse configuredUse = FxConfiguredUse.Billed)
        => Position(configuredUse).RateAsDouble;

    /// <summary>
    /// THE ONE SQL SHAPE for a query that converts inside Deltek: a CASE over the row's year giving each year from
    /// <paramref name="fromYear"/> to <paramref name="toYear"/> its own rate, so a total across years is the sum of
    /// each year's converted amounts. <paramref name="yearSql"/> is the SQL expression for the row's year (e.g.
    /// "YEAR(d.TransDate)" or "l.Period / 100"). A year outside the range gets the rate of the nearest end.
    /// Rates are written as invariant decimal literals; nothing from a user reaches this text.
    /// </summary>
    public string RateByYearSql(string yearSql, int fromYear, int toYear, FxConfiguredUse configuredUse = FxConfiguredUse.Billed)
    {
        if (toYear < fromYear) (fromYear, toYear) = (toYear, fromYear);
        if (toYear - fromYear > 60) throw new ArgumentOutOfRangeException(nameof(fromYear), "More than 60 years in one conversion.");
        string Lit(int y) => ForYear(y, configuredUse).Rate.ToString(CultureInfo.InvariantCulture);
        if (fromYear == toYear)
            return Lit(fromYear);
        var sb = new System.Text.StringBuilder("CASE");
        sb.Append(" WHEN ").Append(yearSql).Append(" <= ").Append(fromYear).Append(" THEN ").Append(Lit(fromYear));
        for (var y = fromYear + 1; y < toYear; y++)
            sb.Append(" WHEN ").Append(yearSql).Append(" = ").Append(y).Append(" THEN ").Append(Lit(y));
        sb.Append(" ELSE ").Append(Lit(toYear)).Append(" END");
        return sb.ToString();
    }

    /// <summary>The same shape for a US-dollar-or-not row: 1 unless <paramref name="orgSql"/> is 'USA'.</summary>
    public string UsaFactorByYearSql(string orgSql, string yearSql, int fromYear, int toYear, FxConfiguredUse configuredUse = FxConfiguredUse.Billed)
        => $"CASE WHEN UPPER(LTRIM(RTRIM(COALESCE({orgSql}, '')))) = 'USA' THEN {RateByYearSql(yearSql, fromYear, toYear, configuredUse)} ELSE 1 END";

    /// <summary>
    /// The words a screen, an export or a tool puts beside converted figures of the years <paramref name="fromYear"/> to
    /// <paramref name="toYear"/>: each year's rate, and for a provisional one the days it rests on and the last date.
    /// "US dollars at each year's average rate: 2025 1.3985; 2026 1.39347 (provisional: 243 daily rates to 21 Dec 2026)."
    /// </summary>
    public string RatesNote(int fromYear, int toYear, FxConfiguredUse configuredUse = FxConfiguredUse.Billed)
    {
        if (toYear < fromYear) (fromYear, toYear) = (toYear, fromYear);
        var rates = new List<FxYearRate>();
        for (var y = fromYear; y <= toYear; y++)
            rates.Add(ForYear(y, configuredUse));
        // Several years on the configured rates for one reason: the reason is said once, after the rates (row 10707).
        if (rates.Count > 1 && rates.All(r => r.Basis == FxRateBasis.Configured) && rates.Select(r => r.Reason).Distinct().Count() == 1)
            return $"US dollars at each year's rate: {string.Join("; ", rates.Select(r => $"{r.Year:0000} {r.RateText}"))} (the configured rates, provisional: {FirstSentence(rates[0].Reason)}).";
        // "average" only when every year named is one: a configured rate is not an average (code review 22 Dec, M5).
        var average = rates.All(r => r.Basis != FxRateBasis.Configured) ? "average " : "";
        var parts = rates.Select(YearNote).ToList();
        return fromYear == toYear
            ? $"US dollars at the {fromYear} {average}rate: {parts[0].Substring(5)}."
            : $"US dollars at each year's {average}rate: {string.Join("; ", parts)}.";
    }

    /// <summary>The words beside a balance or a to-date position: the rate of today's year.</summary>
    public string PositionNote(FxConfiguredUse configuredUse = FxConfiguredUse.Billed)
        => RatesNote(Today.Year, Today.Year, configuredUse);

    /// <summary>The words beside a balance at a date (cash at its latest month): the rate of the year of that date, and only that year.</summary>
    public string BalanceNote(int year, FxConfiguredUse configuredUse = FxConfiguredUse.Billed)
        => RatesNote(year, year, configuredUse);

    /// <summary>"2026 1.39347 (provisional: 243 daily rates to 21 Dec 2026)" / "2025 1.3985" /
    /// "2026 1.36 (the configured rate, provisional: the US dollar rate tables are not set up yet ...)".</summary>
    public static string YearNote(FxYearRate r)
    {
        var text = $"{r.Year:0000} {r.RateText}";
        if (r.Basis == FxRateBasis.Configured)
            return $"{text} (the configured rate, provisional: {FirstSentence(r.Reason)})";
        if (!r.IsProvisional)
            return EnteredFinalAwaitsConfirmation(r) ? $"{text} ({FinancialCaveats.UsRateAwaitingShort})" : text;
        return r.Days > 0 && r.LastDate is { } last
            ? $"{text} (provisional: {r.Days} daily rates to {Day(last)})"
            : $"{text} (provisional)";
    }

    /// <summary>The one condition of the mark, for every text that names a year's rate (YearNote, FxYearSplit.Lines): the rate in use
    /// for the year is the one entered as final, and it is the rate accounting has not confirmed.</summary>
    internal static bool EnteredFinalAwaitsConfirmation(FxYearRate r)
        => !r.IsProvisional && r.Basis == FxRateBasis.FinalEntered && AwaitsConfirmation(r.Year, r.Rate);

    /// <summary>Row 10652: the entered final rate that accounting has not confirmed (2025 at 1.3985). Words only.</summary>
    private static bool AwaitsConfirmation(int year, decimal rate)
        => year == FinancialCaveats.UsRateAwaitingYear && rate == FinancialCaveats.UsRateAwaiting;

    private static string FirstSentence(string s)
    {
        var i = s.IndexOf(". ", StringComparison.Ordinal);
        var first = i < 0 ? s.TrimEnd('.') : s.Substring(0, i);
        return first.Length == 0 ? first : char.ToLowerInvariant(first[0]) + first.Substring(1);
    }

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
