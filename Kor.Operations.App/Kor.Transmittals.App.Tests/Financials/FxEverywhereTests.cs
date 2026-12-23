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
using Kor.Operations.PMTools;
using Xunit;
using Row = Kor.Operations.Financials.BilledFinancialsService.PartnerBilledRevenueRow;

namespace Kor.Operations.Tests.Financials;

// THE US DOLLAR RULE IN THE PLACES THAT CONVERT (board row 10572, phase 2; Ian 22 Dec 2026): an amount converts at ITS
// year's rate, so a total across years is the sum of each year's converted amounts; a balance converts at the rate of
// the year of its date. The rate tables are a test double filled from the saved Bank of Canada response (2,487 days to
// 21 Dec 2026) plus 2025 = 1.3985 as final: 2024 is 1.369795, 2025 is 1.3985, 2026 is 1.39347 (provisional).
//
// WHAT THIS COVERS: the pure parts each place converts with, on rows of two years: the GL statement lines
// (GroupOffStatement), the revenue history (ClientRevenueByPeriod), the impact history, the Billed drill's SQL factor,
// the one SQL shape (RateByYearSql) and its use in the staff utilization SQL, a cash month's CAD-equivalent, the
// Partner Financials grid and year-over-year on both pages (each row at its own year's rate, the pages agree on 2025,
// the badge and its tooltip), the words beside the P&L and on the Financials window, and where FxRates.Load takes its read.
//
// WHAT IT DOES NOT COVER: the SQL as Deltek runs it (the per-year GROUP BY of firm health, the revenue loader and
// compensation; the CASE inside the utilization and compensation SQL), which only a live run reaches, and a live run
// today has no rate tables; the executive tiles' captions; the MCP tools' JSON; anything drawn by WPF.
//
// A SAME-CLASS FAULT IT WOULD MISS: a place that converts a to-date total (a job's billed to date, a client's lifetime
// fee) at the rate of today's year. That is how those places are written, as positions as of today, and nothing here
// splits such a total by the years it was earned in.
public sealed class FxEverywhereTests
{
    private static readonly DateOnly Dec22 = new(2026, 12, 22);

    private static readonly Lazy<FxRates> Filled = new(() =>
    {
        const string relative = "Kor.Operations.FileSync.Service.Tests/Fixtures/boc-valet-FXUSDCAD.json";
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (!File.Exists(candidate)) continue;
            var days = BankOfCanadaValet.ParseObservations(File.ReadAllText(candidate), out _).Select(d => new FxDailyRate(d.Date, d.UsdToCad));
            return FxRates.Build(days, new[] { new FxYearFinalRate(2025, 1.3985m, "migration 017") },
                FxConfiguredRates.From(new FinancialsOptions { BilledUsdToCadRate = "1.36", CashUsdToCadRate = "1.36", UsdToCadRateByYear = "2024:~1.3698,2025:1.3985,2026:1.378457" }), Dec22);
        }
        throw new FileNotFoundException(relative);
    });

    private static FxRates Fx => Filled.Value;

    private static FinancialsOptions Options => new() { BilledUsdToCadRate = "1.36", FxRatesSource = new FixedFxRatesSource(Fx) };

    [Fact]
    public void The_test_double_holds_the_three_years_the_figures_below_rest_on()
    {
        Assert.Equal(1.369795m, Fx.ForYear(2024).Rate);
        Assert.Equal(1.3985m, Fx.ForYear(2025).Rate);
        Assert.Equal(1.393470m, Fx.ForYear(2026).Rate);
        Assert.Equal(1.39347, Fx.PositionRate(), 9);
        Assert.Equal(1.39347, Fx.PositionRate(FxConfiguredUse.Cash), 9);
        Assert.Equal(1.3985, Fx.RateForPeriod("202512"), 9);
        Assert.Equal(1.39347, Fx.RateForPeriod(" n/a "), 9);
    }

    [Fact]
    public void A_GL_line_across_two_years_is_the_sum_of_each_years_converted_months()
    {
        var lines = GlProfitLossService.GroupOffStatement(new[]
        {
            ("9990.00", "Other", 202512, "USA", 100m),
            ("9990.00", "Other", 202601, "USA", 100m),
            ("9990.00", "Other", 202601, "CAD", 10m),
        }, flipSign: false, convertUsaToCad: true, fx: Fx);

        var line = Assert.Single(lines);
        Assert.Equal(139.85m, line.ByPeriod[202512]);
        Assert.Equal(149.347m, line.ByPeriod[202601]);
        Assert.Equal(289.197m, line.ByPeriod.Values.Sum());

        var oneOrg = GlProfitLossService.GroupOffStatement(new[] { ("9990.00", "Other", 202512, "USA", 100m) }, false, convertUsaToCad: false, fx: Fx);
        Assert.Equal(100m, Assert.Single(oneOrg).ByPeriod[202512]);
    }

    [Fact]
    public void Revenue_history_converts_each_month_at_its_own_years_rate()
    {
        var byPeriod = FinancialsService.ClientRevenueByPeriod(new[]
        {
            ("202412", "30001", "USA", 1000.0),
            ("202512", "30001", "USA", 1000.0),
            ("202601", "30001", "USA", 1000.0),
            ("202601", "30002", "CAD", 1000.0),
        }, rates: Fx);

        Assert.Equal(1369.795, byPeriod["202412"], 6);
        Assert.Equal(1398.5, byPeriod["202512"], 6);
        Assert.Equal(2393.47, byPeriod["202601"], 6);
    }

    [Fact]
    public void Impact_history_converts_each_month_at_its_own_years_rate()
    {
        var rows = new List<ImpactLedgerRow>();
        for (var m = 1; m <= 12; m++) rows.Add(new ImpactLedgerRow(202500 + m, "USA", 100, 100, 0));
        for (var m = 1; m <= 3; m++) rows.Add(new ImpactLedgerRow(202600 + m, "USA", 100, 100, 0));

        var months = ImpactHistory.Build(rows, Fx, arNowCadEquiv: 0, lastClosedPeriod: 202603);

        Assert.Equal(139.85, months.Single(x => x.Period == 202512).Invoiced, 6);   // activity: its own year
        Assert.Equal(139.347, months.Single(x => x.Period == 202601).Invoiced, 6);
        Assert.Equal(139.347, months.Single(x => x.Period == 202603).Collected, 6);
    }

    [Fact]
    public void The_one_SQL_shape_gives_each_year_its_rate_and_the_ends_the_nearest_year()
    {
        Assert.Equal("CASE WHEN YEAR(t.TransDate) <= 2024 THEN 1.369795 WHEN YEAR(t.TransDate) = 2025 THEN 1.3985 ELSE 1.393470 END",
            Fx.RateByYearSql("YEAR(t.TransDate)", 2024, 2026));
        Assert.Equal("1.3985", Fx.RateByYearSql("YEAR(t.TransDate)", 2025, 2025));
        Assert.Equal("CASE WHEN l.Period / 100 <= 2025 THEN 1.3985 ELSE 1.393470 END", Fx.RateByYearSql("l.Period / 100", 2026, 2025));
        Assert.Equal("CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(l.Org, '')))) = 'USA' THEN 1.3985 ELSE 1 END",
            BilledFinancialsService.DrillCurrencyFactorSql(null, Fx, 202503));
        Assert.Equal("CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(l.Org, '')))) = 'USA' THEN 1.393470 ELSE 1 END",
            BilledFinancialsService.DrillCurrencyFactorSql("  ", Fx, 202612));
        Assert.Equal("1", BilledFinancialsService.DrillCurrencyFactorSql("USA", Fx, 202612));
    }

    [Fact]
    public void Staff_utilization_SQL_converts_each_labour_row_in_its_own_year_and_binds_no_rate()
    {
        var sql = StaffUtilizationWindow.UtilizationSql("CAT", Fx.RateByYearSql("YEAR(t.TransDate)", 2025, 2026));

        Assert.Equal(2, sql.Split("CASE WHEN YEAR(t.TransDate) <= 2025 THEN 1.3985 ELSE 1.393470 END").Length - 1);
        Assert.DoesNotContain("* ?", sql, StringComparison.Ordinal);
        Assert.Equal(4, sql.Count(c => c == '?'));   // the two hour windows and the period's two dates: no rate is bound
    }

    [Fact]
    public void A_cash_month_converts_at_the_rate_of_its_own_year()
    {
        var dec2025 = new CashHistoryPoint("202512", 100, 100, -10) { UsdToCadRate = Fx.RateForPeriod("202512", FxConfiguredUse.Cash) };
        var dec2026 = new CashHistoryPoint("202612", 100, 100, -10) { UsdToCadRate = Fx.RateForPeriod("202612", FxConfiguredUse.Cash) };

        Assert.Equal(229.85, dec2025.CadEquivalent, 6);
        Assert.Equal(229.347, dec2026.CadEquivalent, 6);
    }

    // ---- Partner Financials: both pages, each row at its own year's rate --------------------------------

    private static Row R(int period, decimal amount, string org) => new("E1", "Pat", "30001", "Project 30001", period, org, amount);

    private static PartnerFinancialsViewModel Vm()
        => new(new BilledFinancialsService(new DeltekOdbcOptions(), Options), Options,
            (_, _, _) => Task.FromResult<IReadOnlyList<Row>>(Array.Empty<Row>()), () => new DateTime(2026, 12, 22));

    private static Row[] TwoYears()
        => Enumerable.Range(1, 12).Select(m => R(202500 + m, 100m, "USA"))
            .Concat(Enumerable.Range(1, 11).Select(m => R(202600 + m, 100m, "USA"))).ToArray();

    [Fact]
    public void The_partner_page_converts_last_years_rows_at_last_years_rate_and_this_years_at_this_years()
    {
        var vm = Vm();
        vm.ApplyRows(TwoYears(), 2026);

        // January to November on both sides (the last complete billed month of 2026 is November).
        Assert.Equal(11 * 100 * 1.3985, vm.YoyLastYearTotal, 6);
        Assert.Equal(11 * 100 * 1.39347, vm.YoyCurrentYearTotal, 6);
        Assert.True(vm.IsFxProvisional);
        Assert.Contains("2025 1.3985 (worked out from the accounting team's 2025 figures, not yet confirmed by accounting); 2026 1.39347 (provisional: 243 daily rates to 21 Dec 2026)", vm.FxTooltip, StringComparison.Ordinal);
        Assert.Contains("Provisional until the year closes", vm.FxTooltip, StringComparison.Ordinal);
    }

    [Fact]
    public void The_two_partner_pages_agree_on_2025()
    {
        var page2026 = Vm();
        page2026.ApplyRows(TwoYears(), 2026);
        var page2025 = Vm();
        page2025.SelectedYear = 2025;
        page2025.ApplyRows(TwoYears(), 2025);

        // 2025 as the prior year of the 2026 page (11 compared months) and as the year of its own page (12 months): one rate.
        Assert.Equal(page2026.YoyLastYearTotal / 11, page2025.YoyCurrentYearTotal / 12, 6);
        Assert.Equal(12 * 100 * 1.3985, page2025.YoyCurrentYearTotal, 6);
        Assert.False(page2025.IsFxProvisional);
    }

    // ---- the words --------------------------------------------------------------------------------------

    [Fact]
    public void The_words_beside_converted_figures_name_each_years_rate_and_what_a_provisional_one_rests_on()
    {
        Assert.Equal("US dollars at each year's average rate: 2025 1.3985 (worked out from the accounting team's 2025 figures, not yet confirmed by accounting); 2026 1.39347 (provisional: 243 daily rates to 21 Dec 2026).", Fx.RatesNote(2025, 2026));
        Assert.Equal("US dollars at the 2025 average rate: 1.3985 (worked out from the accounting team's 2025 figures, not yet confirmed by accounting).", Fx.RatesNote(2025, 2025));
        Assert.Equal("US dollars at the 2026 average rate: 1.39347 (provisional: 243 daily rates to 21 Dec 2026).", Fx.PositionNote());
        Assert.Equal("CAD (US dollars at each year's average rate: 2025 1.3985 (worked out from the accounting team's 2025 figures, not yet confirmed by accounting); 2026 1.39347 (provisional: 243 daily rates to 21 Dec 2026))",
            PnlPresenterParts.Currency(null, Fx, new[] { 202511, 202512, 202601 }));
        Assert.Equal("USD", PnlPresenterParts.Currency("USA", Fx, new[] { 202601 }));
        Assert.Equal("CAD (US dollars at each year's rate)", PnlPresenterParts.Currency("", Fx));

        var window = FinancialsViewModel.FxRateNoteFor(Fx);
        Assert.StartsWith("US dollars at the 2026 average rate: 1.39347 (provisional: 243 daily rates to 21 Dec 2026).", window, StringComparison.Ordinal);
        Assert.Contains("Provisional until the year closes", window, StringComparison.Ordinal);

        var unread = FxRates.NotRead(FxConfiguredRates.From(null), Dec22, FxRateStore.NotSetUp);
        Assert.Equal("US dollars at the 2026 rate: 1.36 (the configured rate, provisional: the US dollar rate tables are not set up yet).", unread.PositionNote());
    }

    [Fact]
    public void A_load_takes_its_one_read_from_the_options_and_without_one_converts_as_before_the_rule()
    {
        Assert.Same(Fx, FxRates.Load(Options));

        var none = FxRates.Load(new FinancialsOptions { BilledUsdToCadRate = "1.4" });
        Assert.False(none.TablesRead);
        Assert.Equal(1.4, none.PositionRate(), 9);
        Assert.Equal(1.4, none.Rate(2019), 9);
        Assert.True(none.Position().IsProvisional);
        Assert.Equal(1.36, FxRates.Load(null).PositionRate(), 9);
        Assert.Equal(1.36, FxRates.UnloadedRate, 9);
    }

    // Row 10707 step 6, item 3 (23 Dec 2026). The first release gate with stored rates refused on one row: a US dollar invoice in
    // Deltek's period 0 (the opening balance, which belongs to no year). The text path gave it today's year (1.393639 that day), the
    // integer path year 0, which fell to the configured 1.36. The lead's ruling, an assumption made for Ian: an amount of no year
    // converts at the CURRENT year's rate, provisional, as the to-date totals do. COVERS: the rule's own case (ForYear of 0 and below),
    // its integer and text doors, a job's Analytics invoices by month, the split by year (its line and its tying line) and the job's
    // total to date, on one made-up US job with one period-0 invoice and stored rates; that a real year before the series stays on the
    // configured rate; and the proof's own statement of the rule, written apart, against the app's. NOT: the SQL as Deltek runs it,
    // RateByYearSql (by a timesheet's date, which has a year; the Billed drill gives it one year, period / 100, so a period 0 there
    // asks ForYear of 0, untested here), or which live rows sit in period 0. A same-class fault it
    // would NOT catch: a new place that tests the year itself before asking FxRates.
    [Fact]
    public void An_amount_of_no_year_converts_at_this_years_rate_in_the_months_the_split_and_the_total()
    {
        const decimal usd = 10_000m;
        // The rule's case: no year takes the current year's rate, provisional, and says why.
        foreach (var year in new[] { 0, -1 })
        {
            var none = Fx.ForYear(year, FxConfiguredUse.ByYear);
            Assert.Equal(1.393470m, none.Rate);
            Assert.True(none.IsProvisional);
            Assert.StartsWith("An opening balance belongs to no year: it is converted at this year's rate.", none.Reason, StringComparison.Ordinal);
        }
        Assert.Equal(1.39347, Fx.RateForPeriod(0), 9);
        Assert.Equal(1.39347, Fx.RateForPeriod(7), 9);          // a period below 100 is no month of any year
        Assert.Equal(1.39347, Fx.RateForPeriod("0"), 9);
        Assert.Equal(1.39347, Fx.RateForPeriod(" n/a "), 9);
        Assert.Equal(1.39347, Fx.Rate(0, FxConfiguredUse.Cash), 9);
        // Not widened: a real year before the published series is still the configured rate (case f).
        var early = Fx.ForYear(1995);
        Assert.Equal(1.36m, early.Rate);
        Assert.Contains("The configured rate is used.", early.Reason, StringComparison.Ordinal);

        // One made-up US job with one period-0 invoice: the month, the split's line and the total to date agree.
        var job = new Kor.Operations.PMTools.HistoricalProjectRow { Wbs1 = "39001-01", Org = "USA" };
        new Kor.Operations.PMTools.ProjectAnalyticsService(new DeltekOdbcOptions(), Options).AttachRevenueTimelines(
            new List<Kor.Operations.PMTools.HistoricalProjectRow> { job },
            new Dictionary<string, List<Kor.Operations.PMTools.PeriodRevenue>>(StringComparer.OrdinalIgnoreCase) { ["39001-01"] = new() { new("0", (double)usd) } });
        var month = job.RevenueTimeline!.Single().Billed;
        var split = FxYearSplit.Build(Fx, new[] { (0, usd) })!;
        var total = (double)usd * Fx.PositionRate();
        Assert.Equal(13_934.70, month, 6);
        Assert.Equal(13_934.70m, split.Years.Single().Cad);
        Assert.Equal(13_934.70, total, 6);
        Assert.True(split.Years.Single().IsProvisional);
        Assert.Equal(0m, split.Difference);                      // the tying line still ties, and here to nothing
        Assert.Equal(new[]
        {
            "US dollars in this total, by the year invoiced:",
            "No year (opening balance): USD 10,000.00 x 1.39347 (provisional: an opening balance belongs to no year, so it is converted at this year's rate) = CAD 13,934.70",
            "Sum of the years: USD 10,000.00 = CAD 13,934.70",
            "Difference from converting the whole at this year's rate: CAD 0.00",
            "In the total shown: USD 10,000.00 x 1.39347, the 2026 rate (provisional) = CAD 13,934.70",
        }, split.Lines());
        // With a year beside it the years still add up and tie.
        var two = FxYearSplit.Build(Fx, new[] { (0, usd), (2025, 50_000m) })!;
        Assert.Equal(13_934.70m + 69_925.00m, two.CadByYear);
        Assert.Equal(two.CadAsShown, two.CadByYear + two.Difference);

        // The proof's own side states the rule apart from the app's code, and the two agree: no year, this year, a year before the series.
        var own = Kor.Operations.App.Tests.Financials.DeltekProof.Independent.OwnRates.From(
            new[] { (new DateTime(2026, 12, 21), 1.39m), (new DateTime(2026, 12, 22), 1.40m) }, new[] { (2025, 1.3985m) });
        var app = FxRates.Build(new[] { new FxDailyRate(new DateOnly(2026, 12, 21), 1.39m), new FxDailyRate(new DateOnly(2026, 12, 22), 1.40m) },
            new[] { new FxYearFinalRate(2025, 1.3985m, "made up") }, FxConfiguredRates.From(new FinancialsOptions { BilledUsdToCadRate = "1.36" }), Dec22);
        foreach (var year in new[] { 0, -1, 2026, 2025, 1995 })
            Assert.Equal(app.ForYear(year).Rate, own.Year(year, new DateTime(2026, 12, 22), _ => 1.36m).Rate);
        Assert.Equal((1.395m, true), (own.Year(0, new DateTime(2026, 12, 22), _ => 1.36m).Rate, own.Year(0, new DateTime(2026, 12, 22), _ => 1.36m).Provisional));
    }
}
