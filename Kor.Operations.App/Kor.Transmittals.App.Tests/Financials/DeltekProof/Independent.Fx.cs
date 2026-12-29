#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.SqlClient;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

// THE PROOF'S OWN US DOLLAR RULE (board row 10572; Ian 22 Dec 2026). The independent side reads the two rate tables
// ITSELF (its own SQL, below) and applies the rule in its OWN code. It never calls the app's FxRates, FxRateStore or
// OrgFx: the app's figures are held to this.
//   1. A US dollar amount converts at the average rate of the year it belongs to.
//   2. A closed year: the accountants' final rate when one is entered, otherwise the average of that year's published
//      daily rates (six decimals).
//   3. The current year: the average of its published daily rates so far (provisional).
//   and: the first days of a year with no rate yet use the previous year's average; a year that has not started uses
//   the current year's rate; a year with no published rate (before the series, or the tables are missing or empty)
//   uses the settled constants of before the rule (1.36; the partner page's year table).
//   and (row 10707, 23 Dec 2026): an amount of NO year (Deltek's period 0, the opening balance, which divides to year 0) uses
//   the current year's rate, provisional: the lead's assumption for Ian, not yet confirmed by him.
// A balance or a to-date position (cash, receivables, backlog, a job's fee and totals) converts at the rate of the
// year of its date.
//
// WHAT A LIVE RUN PROVES: since 23 Dec 2026 the tables hold rates (KorTransmittals migration 017), so a live run proves the
// app against the per-year averages and the accountants' final rate, read here apart from the app. The result file says
// "stored" for both sides when that is so. With the tables missing or empty the read below says so, every year is the
// settled constant, and the run proves the constants only; the rule is then held by FxRatesTests and FxEverywhereTests.
internal sealed partial class Independent
{
    /// <summary>The proof's own read of dbo.FxDailyRate and dbo.FxYearFinalRate, or why there is none.</summary>
    internal sealed class OwnRates
    {
        private readonly SortedDictionary<DateTime, decimal> _days = new();
        private readonly Dictionary<int, decimal> _finals = new();

        private OwnRates(string state) => State = state;

        /// <summary>"read: 2,487 days, 1 final" or why the tables were not read.</summary>
        public string State { get; }

        public bool Any => _days.Count > 0 || _finals.Count > 0;

        /// <summary>For the result file (third review, 2-33a): "stored" only when KOR's tables gave rates.</summary>
        public Figures.RatesRead Read => new(Any ? Figures.RatesRead.Stored : Figures.RatesRead.Configured, _days.Count, _finals.Count);

        public static OwnRates None(string why) => new(why);

        public static OwnRates From(IEnumerable<(DateTime Day, decimal Rate)> days, IEnumerable<(int Year, decimal Rate)> finals)
        {
            var r = new OwnRates("given");
            foreach (var (day, rate) in days) if (rate > 0) r._days[day.Date] = rate;
            foreach (var (year, rate) in finals) if (rate > 0) r._finals[year] = rate;
            return new OwnRates($"read: {r._days.Count:N0} days, {r._finals.Count} final").Take(r);
        }

        private OwnRates Take(OwnRates other)
        {
            foreach (var d in other._days) _days[d.Key] = d.Value;
            foreach (var f in other._finals) _finals[f.Key] = f.Value;
            return this;
        }

        /// <summary>Reads the two tables with this side's own SQL and keeps them beside the kept raw read (fxrates.txt), so
        /// a replay uses the rates of the day of the read. Tables missing (SQL 208) or no connection: None, with the reason.</summary>
        public static OwnRates ReadLive(string? connectionString, string? keepIn)
        {
            OwnRates rates;
            if (string.IsNullOrWhiteSpace(connectionString)) rates = None("no KorTransmittals connection: the settled constants are used");
            else
            {
                try
                {
                    var days = new List<(DateTime, decimal)>();
                    var finals = new List<(int, decimal)>();
                    using var cn = new SqlConnection(connectionString);
                    cn.Open();
                    using (var cmd = new SqlCommand("SELECT d.RateDate, d.UsdToCad FROM dbo.FxDailyRate AS d", cn) { CommandTimeout = 60 })
                    using (var r = cmd.ExecuteReader())
                        while (r.Read()) days.Add((r.GetDateTime(0), r.GetDecimal(1)));
                    using (var cmd = new SqlCommand("SELECT y.RateYear, y.UsdToCad FROM dbo.FxYearFinalRate AS y", cn) { CommandTimeout = 60 })
                    using (var r = cmd.ExecuteReader())
                        while (r.Read()) finals.Add((r.GetInt32(0), r.GetDecimal(1)));
                    rates = From(days, finals);
                }
                catch (SqlException ex) when (ex.Number == 208)
                {
                    rates = None("the rate tables do not exist yet (KorTransmittals migration 017 not applied): the settled constants are used");
                }
            }
            if (!string.IsNullOrWhiteSpace(keepIn)) rates.Save(Path.Combine(keepIn, "fxrates.txt"));
            return rates;
        }

        public void Save(string path)
        {
            var lines = new List<string> { "S|" + State };
            lines.AddRange(_days.Select(d => $"D|{d.Key:yyyy-MM-dd}|{d.Value.ToString(CultureInfo.InvariantCulture)}"));
            lines.AddRange(_finals.OrderBy(f => f.Key).Select(f => $"F|{f.Key}|{f.Value.ToString(CultureInfo.InvariantCulture)}"));
            File.WriteAllLines(path, lines);
        }

        /// <summary>The rates kept with a raw read; a folder kept before the rule has no file and gives None.</summary>
        public static OwnRates FromFolder(string dir)
        {
            var path = Path.Combine(dir, "fxrates.txt");
            if (!File.Exists(path)) return None("no rates were kept with this read: the settled constants are used");
            var days = new List<(DateTime, decimal)>();
            var finals = new List<(int, decimal)>();
            var state = "kept";
            foreach (var parts in File.ReadAllLines(path).Select(l => l.Split('|')))
            {
                if (parts[0] == "S" && parts.Length > 1) state = parts[1];
                if (parts[0] == "D") days.Add((DateTime.ParseExact(parts[1], "yyyy-MM-dd", CultureInfo.InvariantCulture), decimal.Parse(parts[2], CultureInfo.InvariantCulture)));
                if (parts[0] == "F") finals.Add((int.Parse(parts[1], CultureInfo.InvariantCulture), decimal.Parse(parts[2], CultureInfo.InvariantCulture)));
            }
            return days.Count + finals.Count == 0 ? None(state) : From(days, finals);
        }

        private decimal? Mean(int year)
        {
            var of = _days.Where(d => d.Key.Year == year).Select(d => d.Value).ToList();
            return of.Count == 0 ? null : Math.Round(of.Sum() / of.Count, 6, MidpointRounding.AwayFromZero);
        }

        /// <summary>The rule. <paramref name="settled"/> gives the constant of before the rule for a year with no published rate.</summary>
        public (decimal Rate, bool Provisional, string How) Year(int year, DateTime today, Func<int, decimal> settled)
        {
            // An amount of no year (Deltek's period 0, the opening balance, which divides to year 0): the current year's rate,
            // provisional, as the to-date totals. Written here from the rule (FxRates.cs header, case g), not by calling the app.
            if (year < 1) return (Year(today.Year, today, settled).Rate, true, "no year: the current year's");
            if (_finals.TryGetValue(year, out var final)) return (final, false, "final");
            var now = today.Year;
            if (year > now)
            {
                var current = Year(now, today, settled);
                return current.How == "settled" ? (settled(year), true, "settled") : (current.Rate, true, "the current year's");
            }
            if (Mean(year) is { } mean)
            {
                if (year == now) return (mean, true, "average so far");
                var last = _days.Keys.Where(d => d.Year == year).Max();
                // Whole when a later day is stored, or the year's last weekday is (31 December, or the Friday before a weekend).
                var lastWeekday = new DateTime(year, 12, 31);
                while (lastWeekday.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) lastWeekday = lastWeekday.AddDays(-1);
                var whole = _days.Keys.Max().Year > year || last >= lastWeekday;
                return (mean, !whole, whole ? "average" : "average of the days stored");
            }
            if (year == now && Mean(year - 1) is { } previous) return (previous, true, "the previous year's average");
            return (settled(year), true, "settled");
        }
    }

    /// <summary>This side's read of the rate tables. The live test and the reports set it before Calculate; left alone it
    /// is "not read", which is the settled constants (what every kept read from before the rule was calculated with).</summary>
    internal OwnRates UsdRates = OwnRates.None("the rate tables were not read: the settled constants are used");

    /// <summary>The before of the before-and-after report: every conversion at the constants of before the rule, whatever the tables hold.</summary>
    internal bool FlatUsd;

    private decimal YearRate(int year) => FlatUsd ? Settled : UsdRates.Year(year, _today, _ => Settled).Rate;

    /// <summary>The partner page: the same rule; where no published rate applies its own year table of before the rule.</summary>
    private decimal PartnerYearRate(int year)
        => FlatUsd ? PartnerUsd.GetValueOrDefault(year, Settled) : UsdRates.Year(year, _today, y => PartnerUsd.GetValueOrDefault(y, Settled)).Rate;

    /// <summary>A balance or a to-date position: the rate of the year of today's date.</summary>
    private decimal Usd => YearRate(_today.Year);

    private decimal Fx(string org) => IsUsa(org) ? Usd : 1m;

    /// <summary>
    /// THE RULE FOR A PERIOD THAT IS NO MONTH (third review, 2-33b and 1-1), written here on its own: a period is a year 1900 to 2100 and a
    /// month 01 to 12. Period 0 (Deltek's opening balance), any other number, and text that is not one to six digits belong to no year,
    /// and an amount of no year takes the current year's rate.
    /// </summary>
    private static int YearOfPeriod(int period) => period / 100 is >= 1900 and <= 2100 && period % 100 is >= 1 and <= 12 ? period / 100 : 0;
    private static int YearOfPeriod(string period) => period.Trim() is { Length: > 0 and <= 6 } p && p.All(char.IsAsciiDigit) ? YearOfPeriod(int.Parse(p, CultureInfo.InvariantCulture)) : 0;
    internal decimal RateOfPeriod(string period) => YearRate(YearOfPeriod(period));

    /// <summary>An amount of a month (yyyymm): the rate of that month's year.</summary>
    private decimal Fx(string org, int period) => IsUsa(org) ? YearRate(YearOfPeriod(period)) : 1m;

    private decimal JobFx(string w1) => _master.TryGetValue(w1, out var m) && IsUsa(m.Org) ? Usd : 1m;

    private decimal JobFx(string w1, int period) => _master.TryGetValue(w1, out var m) && IsUsa(m.Org) ? YearRate(YearOfPeriod(period)) : 1m;

    private decimal JobFx(string w1, string period) => _master.TryGetValue(w1, out var m) && IsUsa(m.Org) ? RateOfPeriod(period) : 1m;

    private decimal JobFx(string w1, DateTime? date) => JobFx(w1, (date ?? _today).Year * 100 + (date ?? _today).Month);

    /// <summary>What this side converted on, for the run's notes.</summary>
    internal string RatesNote()
    {
        var now = UsdRates.Year(_today.Year, _today, _ => Settled);
        return $"US dollar rule, the proof's own read: {UsdRates.State}. {_today.Year}: {now.Rate.ToString(CultureInfo.InvariantCulture)} ({now.How}{(now.Provisional ? ", provisional" : "")}); "
               + $"{_today.Year - 1}: {UsdRates.Year(_today.Year - 1, _today, _ => Settled).Rate.ToString(CultureInfo.InvariantCulture)} ({UsdRates.Year(_today.Year - 1, _today, _ => Settled).How})."
               + (UsdRates.Any ? "" : " THIS RUN PROVES THE EMPTY-TABLE CASE ONLY: every year at the settled constants, not the per-year averages.");
    }
}
