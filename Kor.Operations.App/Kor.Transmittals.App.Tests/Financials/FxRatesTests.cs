#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.Core.Fx;
using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.Tests.Financials;

// THE US DOLLAR RULE (board row 10572; Ian 22 Dec 2026): FxRates.ForYear, on the Bank of Canada's real daily rates.
// The daily rates are the saved response of ONE real request (22 Dec 2026, 2,487 days, 2017-01-03 to 2026-12-21:
// Kor.Operations.FileSync.Service.Tests/Fixtures/boc-valet-FXUSDCAD.json), read with the reader the fetch job uses.
// The expected yearly averages below were worked out apart from the code under test, by awk over that file.
//
// WHAT THIS COVERS, one test per case of the rule: a final rate entered; a closed year without one; the current year
// (provisional, with its days and last date); the first days of a year with no published rate yet; a year that has not
// started; a year before the series; empty tables; tables missing or unreadable; final rates entered but no daily rate
// yet; a closed year whose stored days stop early. And: which configured rate case f gives each kind of caller (the
// values of today); the average's rounding; that one FxRates does not change after it is built; the reader's
// no-connection answer.
//
// WHAT IT DOES NOT COVER: FxRateStore's SQL against the real tables (they do not exist until migration 017 is
// applied; nothing here opens a connection); any screen or MCP tool using the rule (phase 2); the texts on screen.
//
// A SAME-CLASS FAULT IT WOULD MISS: a caller that asks the rule for the wrong year (an invoice of December 2025 shown
// in a 2026 report and converted at 2026's rate). Every test here hands ForYear the year and believes it.
public sealed class FxRatesTests
{
    private static readonly DateOnly Dec22 = new(2026, 12, 22);

    // Today's configured values (App.config and the MCP appsettings, read 22 Dec 2026).
    private static readonly FxConfiguredRates Configured = FxConfiguredRates.From(new FinancialsOptions
    {
        BilledUsdToCadRate = "1.36",
        CashUsdToCadRate = "1.36",
        UsdToCadRateByYear = "2024:~1.3698,2025:1.3985,2026:1.378457",
    });

    private static readonly Lazy<IReadOnlyList<FxDailyRate>> Published = new(() =>
        BankOfCanadaValet.ParseObservations(File.ReadAllText(FixturePath()), out _)
            .Select(d => new FxDailyRate(d.Date, d.UsdToCad)).ToList());

    private static readonly FxYearFinalRate Final2025 = new(2025, 1.3985m, "migration 017");

    private static FxRates Rates(DateOnly today, bool withFinal2025 = true, Func<FxDailyRate, bool>? keep = null)
        => FxRates.Build(
            keep is null ? Published.Value : Published.Value.Where(keep),
            withFinal2025 ? new[] { Final2025 } : Array.Empty<FxYearFinalRate>(),
            Configured,
            today);

    // ---- a. a final rate is entered ---------------------------------------------------------------

    [Fact]
    public void A_year_with_a_final_rate_entered_uses_it_and_is_final()
    {
        var r = Rates(Dec22).ForYear(2025);

        Assert.Equal(1.3985m, r.Rate);
        Assert.False(r.IsProvisional);
        Assert.Equal(FxRateBasis.FinalEntered, r.Basis);
        Assert.Equal(249, r.Days);
        Assert.Equal(new DateOnly(2025, 12, 31), r.LastDate);
        // Row 10652: 1.3985 for 2025 is entered as final but was worked out from the 2025 figures; the words say so (AssumptionsNotConfirmedTests).
        Assert.Equal("Entered as the final rate for 2025. " + FinancialCaveats.UsRateAwaitingNote, r.Reason);
        Assert.Equal("1.3985 CAD per USD (final). Entered as the final rate for 2025. " + FinancialCaveats.UsRateAwaitingNote, r.Describe());
    }

    // ---- c. a closed year without a final rate ------------------------------------------------------

    [Theory]
    [InlineData(2017, 249, "1.298582", "2017-12-29")]
    [InlineData(2018, 250, "1.295743", "2018-12-31")]
    [InlineData(2019, 250, "1.326913", "2019-12-31")]
    [InlineData(2020, 251, "1.341451", "2020-12-31")]
    [InlineData(2021, 249, "1.253526", "2021-12-31")]
    [InlineData(2022, 248, "1.301267", "2022-12-30")]
    [InlineData(2023, 248, "1.349669", "2023-12-29")]
    [InlineData(2024, 250, "1.369795", "2024-12-31")]
    [InlineData(2025, 249, "1.397762", "2025-12-31")]
    public void A_closed_year_without_a_final_rate_is_the_average_of_its_published_days_and_is_final(int year, int days, string average, string last)
    {
        var r = Rates(Dec22, withFinal2025: false).ForYear(year);

        Assert.Equal(decimal.Parse(average, System.Globalization.CultureInfo.InvariantCulture), r.Rate);
        Assert.False(r.IsProvisional);
        Assert.Equal(FxRateBasis.YearAverage, r.Basis);
        Assert.Equal(days, r.Days);
        Assert.Equal(DateOnly.ParseExact(last, "yyyy-MM-dd"), r.LastDate);
        Assert.Equal($"The average of the {days} published daily rates of {year} (Bank of Canada).", r.Reason);
    }

    [Fact]
    public void A_closed_year_whose_stored_days_stop_early_is_provisional_and_says_where_they_stop()
    {
        // 2 Jan 2027, and the fetch has not run since 21 Dec 2026: 2026 is over but its last days are not stored.
        var stale = Rates(new DateOnly(2027, 1, 2)).ForYear(2026);

        Assert.Equal(1.393470m, stale.Rate);
        Assert.True(stale.IsProvisional);
        Assert.Equal(FxRateBasis.YearAverageSoFar, stale.Basis);
        Assert.Contains("they stop at 21 Dec 2026, so the year's average is not complete", stale.Reason, StringComparison.Ordinal);

        // Stored to the year's last business day (29 Dec 2023, a Friday): complete, with no later day needed.
        var to2023 = Rates(new DateOnly(2024, 1, 2), keep: d => d.Date.Year <= 2023).ForYear(2023);
        Assert.False(to2023.IsProvisional);
        Assert.Equal(1.349669m, to2023.Rate);
    }

    // ---- b. the current year ------------------------------------------------------------------------

    [Fact]
    public void The_current_year_is_the_average_so_far_provisional_with_its_days_and_last_date()
    {
        var r = Rates(Dec22).ForYear(2026);

        Assert.Equal(1.393470m, r.Rate);
        Assert.True(r.IsProvisional);
        Assert.Equal(FxRateBasis.YearAverageSoFar, r.Basis);
        Assert.Equal(243, r.Days);
        Assert.Equal(new DateOnly(2026, 12, 21), r.LastDate);
        Assert.Equal("The average of the 243 published daily rates of 2026 so far, to 21 Dec 2026 (Bank of Canada). Provisional until the year closes.", r.Reason);
        Assert.Equal("1.39347", r.RateText);
        Assert.StartsWith("1.39347 CAD per USD (provisional). ", r.Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_current_year_moves_as_days_are_added_and_a_closed_year_does_not()
    {
        var june = Rates(new DateOnly(2026, 6, 30), keep: d => d.Date <= new DateOnly(2026, 6, 30));
        var december = Rates(Dec22);

        Assert.NotEqual(june.ForYear(2026).Rate, december.ForYear(2026).Rate);
        Assert.True(june.ForYear(2026).Days < december.ForYear(2026).Days);
        Assert.Equal(june.ForYear(2024), december.ForYear(2024));
    }

    // ---- d. the first days of a year ----------------------------------------------------------------

    [Fact]
    public void The_first_days_of_a_year_with_no_rate_yet_use_the_previous_years_average_provisional()
    {
        var all2026 = Published.Value.Where(d => d.Date.Year == 2026).ToList();
        var r = Rates(new DateOnly(2027, 1, 2)).ForYear(2027);

        Assert.Equal(Math.Round(all2026.Sum(d => d.UsdToCad) / all2026.Count, 6, MidpointRounding.AwayFromZero), r.Rate);
        Assert.Equal(1.393470m, r.Rate);
        Assert.True(r.IsProvisional);
        Assert.Equal(FxRateBasis.PreviousYearAverage, r.Basis);
        Assert.Equal(243, r.Days);
        Assert.Equal(new DateOnly(2026, 12, 21), r.LastDate);
        Assert.Equal("No daily rate is stored for 2027 yet, so the average of the 243 published daily rates of 2026 is used, to 21 Dec 2026.", r.Reason);
    }

    [Fact]
    public void The_first_days_use_the_previous_years_published_average_even_when_that_year_has_a_final_rate()
    {
        // 1 Jan 2026, days stored to 31 Dec 2025, 2025 final entered: 2026 has no day yet.
        var rates = Rates(new DateOnly(2026, 1, 1), keep: d => d.Date.Year <= 2025);

        var r = rates.ForYear(2026);

        Assert.Equal(1.397762m, r.Rate);
        Assert.True(r.IsProvisional);
        Assert.Equal(FxRateBasis.PreviousYearAverage, r.Basis);
        Assert.Equal(1.3985m, rates.ForYear(2025).Rate);
    }

    // ---- e. a year that has not started -------------------------------------------------------------

    [Fact]
    public void A_year_that_has_not_started_uses_the_current_years_rate_provisional()
    {
        var rates = Rates(Dec22);

        var r = rates.ForYear(2028);

        Assert.Equal(2028, r.Year);
        Assert.Equal(rates.ForYear(2026).Rate, r.Rate);
        Assert.True(r.IsProvisional);
        Assert.Equal(FxRateBasis.CurrentYearForLaterYear, r.Basis);
        Assert.StartsWith("2028 has not started, so the 2026 rate is used. ", r.Reason, StringComparison.Ordinal);
    }

    // ---- f. nothing published applies: the configured values of today -------------------------------

    [Fact]
    public void A_year_before_the_series_uses_the_configured_rate_provisional_with_the_reason()
    {
        var rates = Rates(Dec22);

        var flat = rates.ForYear(2016);
        Assert.Equal(1.36m, flat.Rate);
        Assert.True(flat.IsProvisional);
        Assert.Equal(FxRateBasis.Configured, flat.Basis);
        Assert.Equal(0, flat.Days);
        Assert.Null(flat.LastDate);
        Assert.Equal("The published daily rates start on 3 Jan 2017, after 2016. The configured rate is used.", flat.Reason);
    }

    [Theory]
    [InlineData(2024)]
    [InlineData(2025)]
    [InlineData(2026)]
    [InlineData(2027)]
    [InlineData(2015)]
    public void Empty_tables_give_every_caller_the_configured_value_it_has_today_marked_provisional(int year)
    {
        var rates = FxRates.Build(Array.Empty<FxDailyRate>(), Array.Empty<FxYearFinalRate>(), Configured, Dec22);

        var billed = rates.ForYear(year);
        var cash = rates.ForYear(year, FxConfiguredUse.Cash);
        var byYear = rates.ForYear(year, FxConfiguredUse.ByYear);

        // Exactly what each reader resolves today: the flat rates, and Partner Financials' year table.
        Assert.Equal(1.36m, billed.Rate);
        Assert.Equal(1.36m, cash.Rate);
        var today = OrgFx.ResolveUsdToCadRate(OrgFx.ParseUsdToCadRateTable("2024:~1.3698,2025:1.3985,2026:1.378457"), year, 1.36);
        Assert.Equal((decimal)today.Rate, byYear.Rate);
        Assert.All(new[] { billed, cash, byYear }, r =>
        {
            Assert.True(r.IsProvisional);
            Assert.Equal(FxRateBasis.Configured, r.Basis);
            Assert.Equal(0, r.Days);
            Assert.StartsWith("No daily rate is stored yet. The configured rate is used.", r.Reason, StringComparison.Ordinal);
        });
        Assert.True(rates.TablesRead);
        Assert.Equal("The US dollar rate tables are empty: no daily rate is stored yet.", rates.Status);
    }

    [Fact]
    public void The_year_table_values_of_today_are_what_case_f_gives_Partner_Financials()
    {
        var rates = FxRates.NotRead(Configured, Dec22, FxRateStore.NotSetUp);

        Assert.Equal(1.3698m, rates.ForYear(2024, FxConfiguredUse.ByYear).Rate);
        Assert.Equal(1.3985m, rates.ForYear(2025, FxConfiguredUse.ByYear).Rate);
        Assert.Equal(1.378457m, rates.ForYear(2026, FxConfiguredUse.ByYear).Rate);
        Assert.Equal(1.36m, rates.ForYear(2023, FxConfiguredUse.ByYear).Rate);
    }

    [Fact]
    public void Tables_that_are_missing_give_the_configured_rate_and_say_they_are_not_set_up()
    {
        var rates = FxRates.NotRead(Configured, Dec22, FxRateStore.NotSetUp);

        var r = rates.ForYear(2026);

        Assert.False(rates.TablesRead);
        Assert.Equal(1.36m, r.Rate);
        Assert.True(r.IsProvisional);
        Assert.Equal(FxRateBasis.Configured, r.Basis);
        Assert.Equal("The US dollar rate tables are not set up yet. The configured rate is used.", r.Reason);
        Assert.Equal(FxRateBasis.Configured, rates.ForYear(2030).Basis);
        Assert.Equal(1.36m, rates.ForYear(2030).Rate);
    }

    [Fact]
    public void Final_rates_entered_before_any_daily_rate_is_stored_apply_and_other_years_stay_configured()
    {
        // The state right after migration 017 and before the job's first run.
        var rates = FxRates.Build(Array.Empty<FxDailyRate>(), new[] { Final2025 }, Configured, Dec22);

        Assert.Equal(1.3985m, rates.ForYear(2025).Rate);
        Assert.False(rates.ForYear(2025).IsProvisional);
        Assert.Equal(0, rates.ForYear(2025).Days);
        Assert.Equal(1.36m, rates.ForYear(2026).Rate);
        Assert.Equal(FxRateBasis.Configured, rates.ForYear(2026).Basis);
        Assert.Equal(1.36m, rates.ForYear(2024).Rate);
        Assert.Equal("No daily rate is stored yet; 1 final year rate(s) entered.", rates.Status);
    }

    [Fact]
    public void Configured_rates_fall_back_to_1_36_when_a_setting_is_missing()
    {
        var none = FxConfiguredRates.From(null);

        Assert.Equal(1.36, none.Billed);
        Assert.Equal(1.36, none.Cash);
        Assert.Empty(none.ByYear);
        Assert.Equal(1.36m, none.For(2026, FxConfiguredUse.ByYear));

        var cash = FxConfiguredRates.From(new FinancialsOptions { BilledUsdToCadRate = "1.4", CashUsdToCadRate = "1.41" });
        Assert.Equal(1.4m, cash.For(2026, FxConfiguredUse.Billed));
        Assert.Equal(1.41m, cash.For(2026, FxConfiguredUse.Cash));
        Assert.Equal(1.4m, cash.For(2026, FxConfiguredUse.ByYear));
    }

    // ---- the average, the snapshot, the reader ------------------------------------------------------

    [Fact]
    public void A_years_average_is_the_plain_mean_rounded_to_six_decimals_and_a_repeated_day_counts_once()
    {
        var days = new[]
        {
            new FxDailyRate(new DateOnly(2020, 3, 2), 1.1m),
            new FxDailyRate(new DateOnly(2020, 3, 3), 1.2m),
            new FxDailyRate(new DateOnly(2020, 12, 31), 1.2m),
            new FxDailyRate(new DateOnly(2020, 12, 31), 9.9m),
            new FxDailyRate(new DateOnly(2020, 6, 1), 0m),
        };

        var r = FxRates.Build(days, Array.Empty<FxYearFinalRate>(), Configured, Dec22).ForYear(2020);

        Assert.Equal(1.166667m, r.Rate);
        Assert.Equal(3, r.Days);
    }

    [Fact]
    public void One_read_does_not_change_after_it_is_built_and_a_balance_converts_at_its_dates_year()
    {
        var source = Published.Value.ToList();
        var rates = FxRates.Build(source, new List<FxYearFinalRate> { Final2025 }, Configured, Dec22);
        var before = Enumerable.Range(2016, 13).Select(y => rates.ForYear(y)).ToList();

        source.Clear();

        Assert.Equal(before, Enumerable.Range(2016, 13).Select(y => rates.ForYear(y)).ToList());
        Assert.Equal(2487, rates.DayCount);
        Assert.Equal(new DateOnly(2017, 1, 3), rates.FirstDate);
        Assert.Equal(new DateOnly(2026, 12, 21), rates.LastDate);
        Assert.Equal("2,487 published daily rates, 3 Jan 2017 to 21 Dec 2026; 1 final year rate(s) entered.", rates.Status);
        Assert.Equal(rates.ForYear(2024), rates.ForDate(new DateOnly(2024, 6, 30)));
        Assert.Equal(rates.ForYear(2026), rates.ForDate(Dec22));
    }

    [Fact]
    public async Task The_reader_without_a_connection_answers_with_configured_rates_and_does_not_throw()
    {
        var errors = new List<Exception>();
        var store = new FxRateStore("  ", Configured, errors.Add, () => Dec22);

        var viaAsync = await store.LoadAsync(CancellationToken.None);
        var viaSync = store.Load();

        Assert.All(new[] { viaAsync, viaSync }, rates =>
        {
            Assert.False(rates.TablesRead);
            Assert.Equal(FxRateStore.NoConnection, rates.Status);
            Assert.Equal(Dec22, rates.Today);
            Assert.Equal(1.36m, rates.ForYear(2026).Rate);
            Assert.True(rates.ForYear(2026).IsProvisional);
        });
        Assert.Empty(errors);

        var fixedSource = new FixedFxRatesSource(Rates(Dec22));
        Assert.Same(fixedSource.Load(), await fixedSource.LoadAsync(CancellationToken.None));
    }

    // ---- third Codex review, package 5 (23 Dec 2026): rows 1-1, 1-2, 1-3a, 1-4a, 1-4b, 1-4c ----------------

    /// <summary>Row 1-1: a period held as a number and the same period held as text take the same case of the rule.</summary>
    [Theory]
    [InlineData(198912, "198912")]
    [InlineData(210101, "210101")]
    [InlineData(0, "000000")]
    [InlineData(0, "0")]
    [InlineData(202512, "202512")]
    [InlineData(202612, " 202612 ")]
    public void RateForPeriod_IntAndText_SameCase(int number, string text)
    {
        var fx = Rates(Dec22);
        Assert.Equal(fx.RateForPeriod(number), fx.RateForPeriod(text));
    }

    /// <summary>Row 1-1: text that only starts with a year is no period: this year's rate (case g), not that year's.</summary>
    [Fact]
    public void RateForPeriod_JunkAfterAYear_IsNoRealPeriod()
    {
        var fx = Rates(Dec22);
        Assert.Equal(fx.Rate(2026), fx.RateForPeriod("2025junk"));
        Assert.NotEqual(fx.Rate(2025), fx.RateForPeriod("2025junk"));
        // A real year before the published series is still case f, in both forms.
        Assert.Equal((double)Configured.For(1989, FxConfiguredUse.Billed), fx.RateForPeriod("198912"));
        Assert.Equal((double)Configured.For(1989, FxConfiguredUse.Billed), fx.RateForPeriod(198912));
    }

    /// <summary>Row 1-2: one day of June 2024 and one of January 2025 stored. 2024 is not final at that one rate.</summary>
    [Fact]
    public void ClosedYear_WithFewDays_IsProvisional()
    {
        var two = FxRates.Build(new[] { new FxDailyRate(new DateOnly(2024, 6, 14), 1.3741m), new FxDailyRate(new DateOnly(2025, 1, 10), 1.4412m) },
            Array.Empty<FxYearFinalRate>(), Configured, Dec22);
        var r = two.ForYear(2024);
        Assert.True(r.IsProvisional);
        Assert.Equal(FxRateBasis.YearAverageSoFar, r.Basis);
        Assert.Equal(1, r.Days);
        Assert.Contains("so the year's average is not complete", r.Reason, StringComparison.Ordinal);

        // The real 2024 with March missing: stored to 31 December, a later day stored, and still not a whole year.
        var holes = Rates(Dec22, withFinal2025: false, keep: d => !(d.Date.Year == 2024 && d.Date.Month == 3)).ForYear(2024);
        Assert.True(holes.IsProvisional);
        Assert.Equal(230, holes.Days);
        Assert.Contains("230 published daily rates of 2024", holes.Reason, StringComparison.Ordinal);
        Assert.Contains("fewer than a year's", holes.Reason, StringComparison.Ordinal);
    }

    /// <summary>Row 1-3a (rule question 2, an assumption): a final rate entered for a year that is not over is not used.</summary>
    [Fact]
    public void FinalEnteredForCurrentYear_IsNotUsed()
    {
        var rates = FxRates.Build(Published.Value, new[] { Final2025, new FxYearFinalRate(2026, 1.3912m, "ilalonde", "DMCL") }, Configured, Dec22);

        var r = rates.ForYear(2026);

        Assert.Equal(1.393470m, r.Rate);
        Assert.True(r.IsProvisional);
        Assert.Equal(FxRateBasis.YearAverageSoFar, r.Basis);
        Assert.EndsWith(FinancialCaveats.FinalRateOfARunningYearIgnored, r.Reason, StringComparison.Ordinal);
        Assert.Equal("2026 1.39347 (provisional: 243 daily rates to 21 Dec 2026; " + FinancialCaveats.FinalRateOfARunningYearIgnoredShort + ")", FxRates.YearNote(r));
        // The year over, the same final is the rate.
        var after = FxRates.Build(Published.Value, new[] { new FxYearFinalRate(2026, 1.3912m, "ilalonde", "DMCL") }, Configured, new DateOnly(2027, 1, 2)).ForYear(2026);
        Assert.Equal(1.3912m, after.Rate);
        Assert.False(after.IsProvisional);
        // No final entered for the running year: no such words.
        Assert.DoesNotContain("final rate entered", Rates(Dec22).ForYear(2026).Reason, StringComparison.Ordinal);
    }

    /// <summary>Rows 1-4a, 1-4b, 1-4c: the words beside a rate say what the rate rests on, in every case of the rule.</summary>
    [Fact]
    public void YearNote_PreviousYearAverage_SaysWhoseDaysTheyAre()
    {
        // 1-4b, case d: 2 January 2027, no day of 2027 stored: the rate rests on 2026's days, and the note says so.
        var jan = Rates(new DateOnly(2027, 1, 2));
        Assert.Equal("2027 1.39347 (provisional: no daily rate is stored for 2027 yet, so the average of the 243 published daily rates of 2026 is used, to 21 Dec 2026)", FxRates.YearNote(jan.ForYear(2027)));
        // case e: a year that has not started.
        var dec = Rates(Dec22);
        Assert.Equal("2028 1.39347 (provisional: 2028 has not started, so the 2026 rate is used)", FxRates.YearNote(dec.ForYear(2028)));
        // case g: no year.
        Assert.Equal("No year 1.39347 (provisional: " + FinancialCaveats.NoYearAtThisYearsRateShort + ")", FxRates.YearNote(dec.ForYear(0)));
        // case b is as it was.
        Assert.Equal("2026 1.39347 (provisional: 243 daily rates to 21 Dec 2026)", FxRates.YearNote(dec.ForYear(2026)));

        // 1-4a: "average" only when every year named rests on an average of days; 2025 here is an entered final.
        Assert.StartsWith("US dollars at each year's rate: 2025 1.3985 (", dec.RatesNote(2025, 2026), StringComparison.Ordinal);
        Assert.StartsWith("US dollars at the 2025 rate: 1.3985 (", dec.BalanceNote(2025), StringComparison.Ordinal);
        Assert.StartsWith("US dollars at the 2026 average rate: 1.39347 (", dec.PositionNote(), StringComparison.Ordinal);
        Assert.StartsWith("US dollars at each year's average rate: 2025 1.397762; 2026 1.39347 (", Rates(Dec22, withFinal2025: false).RatesNote(2025, 2026), StringComparison.Ordinal);

        // 1-4c: a provisional year line of the split, and the line of the total shown, carry the reason.
        var split = FxYearSplit.Build(dec, new[] { (2026, 10_000m) })!.Lines();
        Assert.Equal("2026: USD 10,000.00 x 1.39347 (provisional: 243 daily rates to 21 Dec 2026) = CAD 13,934.70", split[1]);
        Assert.Equal("In the total shown: USD 10,000.00 x 1.39347, the 2026 rate (provisional: 243 daily rates to 21 Dec 2026) = CAD 13,934.70", split[^1]);
        var janSplit = FxYearSplit.Build(jan, new[] { (2027, 10_000m) })!.Lines();
        Assert.Contains("(provisional: no daily rate is stored for 2027 yet, so the average of the 243 published daily rates of 2026 is used, to 21 Dec 2026)", janSplit[1], StringComparison.Ordinal);
    }

    private static string FixturePath()
    {
        const string relative = "Kor.Operations.FileSync.Service.Tests/Fixtures/boc-valet-FXUSDCAD.json";
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
                return candidate;
        }

        throw new FileNotFoundException("The saved Bank of Canada response was not found above " + AppContext.BaseDirectory, relative);
    }
}
