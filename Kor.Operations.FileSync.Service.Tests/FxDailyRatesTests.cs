#nullable enable
using System.Net;
using Kor.Operations.Core.Fx;
using Kor.Operations.FileSync.Service.Jobs.FxDailyRates;
using Kor.Operations.FileSync.Service.Scheduling;
using Microsoft.Extensions.Logging.Abstractions;
using Quartz;
using Xunit;

namespace Kor.Operations.FileSync.Service.Tests;

// The US dollar rate fetch (board row 10572; Ian 22 Dec 2026): the Bank of Canada's daily USD to CAD rates into
// KorTransmittals dbo.FxDailyRate. No network and no database: the Bank of Canada is a canned HTTP handler serving
// Fixtures/boc-valet-FXUSDCAD.json (ONE real response, 22 Dec 2026 11:01, HTTP 200, kept with its white space removed
// so that it is under the review tool's size limit; every value as received: 2,487 days from 2017-01-03 to
// 2026-12-21), and the table is an in-memory store with the table's one rule (a date is stored once).
//
// WHAT THIS COVERS:
//   - the response reader on the real response (count, first and last day, their rates) and on what it must refuse
//     (not JSON, no observations list, a rate that is not a number above zero, a date given twice with two rates);
//   - the request: the whole series when nothing is stored, start_date = the day after the last stored day otherwise;
//   - the pass end to end on the real HTTP feed class: a first run backfills every day; a second run adds nothing;
//     a run on a part-filled table adds the missing days only; a stored day is never changed; a day dated after
//     today is not stored; a dry run / Shadow stores nothing; a response of the wrong shape fails and stores nothing;
//     a table that is more than 7 days behind after the pass fails the run;
//   - the retry: a 5xx or a failed connection is tried three times, a 4xx once;
//   - the schedule: every day at 15:00 in the catalog, checked by asking Quartz for fire times;
//   - the console verb's exit code and its one output line.
//
// WHAT IT DOES NOT COVER: SqlFxDailyRateStore (the INSERT ... WHERE NOT EXISTS and MAX(RateDate) against SQL Server:
// nothing here executes them, and the tables do not exist until migration 017 is applied); the missing-table message
// (SQL error 208); the FileSync.Jobs row; the DI registration and the verb's branch in Program.cs; the Bank of
// Canada being reachable from KOR-APP01.
//
// A SAME-CLASS FAULT IT WOULD MISS: the Bank of Canada revising a day it has already published. The pass only adds
// days after the last stored one and never re-reads an old day, so a revised rate stays as first stored and every
// test here still passes.
public sealed class FxDailyRatesTests
{
    private static readonly DateOnly FixtureLast = new(2026, 12, 21);
    private static readonly DateOnly DayAfterFixture = new(2026, 12, 22);

    private static string Fixture()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "boc-valet-FXUSDCAD.json"));

    private const string EmptyResponse = """{"terms":{"url":"https://www.bankofcanada.ca/terms/"},"seriesDetail":{},"observations":[]}""";

    // ---- the response reader ------------------------------------------------------------------

    [Fact]
    public void The_real_response_reads_as_2487_days_from_3_Jan_2017_to_21_Dec_2026()
    {
        var days = BankOfCanadaValet.ParseObservations(Fixture(), out var withoutRate);

        Assert.Equal(2487, days.Count);
        Assert.Equal(0, withoutRate);
        Assert.Equal(new FxPublishedRate(new DateOnly(2017, 1, 3), 1.3435m), days[0]);
        Assert.Equal(new FxPublishedRate(FixtureLast, 1.4394m), days[^1]);
        Assert.Equal(days.Count, days.Select(d => d.Date).Distinct().Count());
        Assert.True(days.Zip(days.Skip(1), (a, b) => a.Date < b.Date).All(x => x), "oldest first");
        Assert.All(days, d => Assert.InRange(d.UsdToCad, 1.0m, 1.7m));
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("<html>busy</html>", "not JSON")]
    [InlineData("""{"message":"Series not found"}""", "no \"observations\" list")]
    [InlineData("""{"observations":[{"FXUSDCAD":{"v":"1.36"}}]}""", "no date")]
    [InlineData("""{"observations":[{"d":"2026-12-21","FXUSDCAD":{"v":"n/a"}}]}""", "not a number above zero")]
    [InlineData("""{"observations":[{"d":"2026-12-21","FXUSDCAD":{"v":"0"}}]}""", "not a number above zero")]
    [InlineData("""{"observations":[{"d":"2026-12-21","FXUSDCAD":{"v":"1,36"}}]}""", "not a number above zero")]
    [InlineData("""{"observations":[{"d":"2026-12-21","FXUSDCAD":{"v":"1.36"}},{"d":"2026-12-21","FXUSDCAD":{"v":"1.37"}}]}""", "twice")]
    public void A_response_of_the_wrong_shape_is_refused_and_says_why(string json, string expected)
    {
        var ex = Assert.Throws<FormatException>(() => BankOfCanadaValet.ParseObservations(json, out _));
        Assert.Contains(expected, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_day_listed_without_the_series_is_left_out_and_counted()
    {
        var days = BankOfCanadaValet.ParseObservations(
            """{"observations":[{"d":"2026-12-18","FXUSDCAD":{"v":"1.4426"}},{"d":"2026-12-19"}]}""", out var withoutRate);

        Assert.Equal(new[] { new FxPublishedRate(new DateOnly(2026, 12, 18), 1.4426m) }, days);
        Assert.Equal(1, withoutRate);
    }

    [Fact]
    public void The_request_names_the_series_and_a_start_date_and_nothing_else()
    {
        Assert.Equal("https://www.bankofcanada.ca/valet/observations/FXUSDCAD/json", BankOfCanadaValet.RequestUrl(null));
        Assert.Equal("https://www.bankofcanada.ca/valet/observations/FXUSDCAD/json?start_date=2026-12-22", BankOfCanadaValet.RequestUrl(DayAfterFixture));
    }

    // ---- the pass -----------------------------------------------------------------------------

    [Fact]
    public async Task A_first_run_backfills_every_day_from_the_start_of_the_series()
    {
        var bank = new CannedBank(_ => Ok(Fixture()));
        var store = new MemoryStore();

        var result = await Fetcher(bank, store, DayAfterFixture).RunAsync(write: true, CancellationToken.None);

        Assert.True(result.Success, result.Summary);
        Assert.Equal(2487, result.Added);
        Assert.Equal(2487, store.Rows.Count);
        Assert.Equal(FixtureLast, result.StoredTo);
        Assert.Equal(new[] { "https://www.bankofcanada.ca/valet/observations/FXUSDCAD/json" }, bank.Urls);
        Assert.Equal(1.3435m, store.Rows[new DateOnly(2017, 1, 3)].Rate);
        Assert.All(store.Rows.Values, r => Assert.Equal(BankOfCanadaValet.SourceName, r.Source));
        Assert.Contains("Added 2487 of 2487 day(s) (2017-01-03 to 2026-12-21)", result.Summary, StringComparison.Ordinal);
        Assert.Contains("from the start of the series", result.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_second_run_asks_only_for_the_days_after_the_last_stored_one_and_adds_nothing()
    {
        var store = new MemoryStore();
        await Fetcher(new CannedBank(_ => Ok(Fixture())), store, DayAfterFixture).RunAsync(true, CancellationToken.None);
        var before = store.Rows.ToDictionary(kv => kv.Key, kv => kv.Value);

        // The service answers a start date with no day after it with an empty list.
        var bank = new CannedBank(_ => Ok(EmptyResponse));
        var result = await Fetcher(bank, store, DayAfterFixture).RunAsync(true, CancellationToken.None);

        Assert.True(result.Success, result.Summary);
        Assert.Equal(0, result.Added);
        Assert.Equal(new[] { "https://www.bankofcanada.ca/valet/observations/FXUSDCAD/json?start_date=2026-12-22" }, bank.Urls);
        Assert.Equal(before.OrderBy(kv => kv.Key), store.Rows.OrderBy(kv => kv.Key));
        Assert.Contains("No new day is published", result.Summary, StringComparison.Ordinal);

        // And when the answer repeats days already stored (the whole series again), still nothing is added or changed.
        var again = await Fetcher(new CannedBank(_ => Ok(Fixture())), store, DayAfterFixture).RunAsync(true, CancellationToken.None);
        Assert.True(again.Success, again.Summary);
        Assert.Equal(0, again.Added);
        Assert.Equal(before.OrderBy(kv => kv.Key), store.Rows.OrderBy(kv => kv.Key));
    }

    [Fact]
    public async Task A_part_filled_table_gets_the_missing_days_only_and_no_stored_day_changes()
    {
        var all = BankOfCanadaValet.ParseObservations(Fixture(), out _);
        var cut = new DateOnly(2026, 12, 10);
        var store = new MemoryStore();
        foreach (var d in all.Where(d => d.Date <= cut))
            store.Rows[d.Date] = (d.UsdToCad + 0.5m, "an earlier run"); // a marker value: it must survive
        var expectedNew = all.Where(d => d.Date > cut).ToList();
        Assert.NotEmpty(expectedNew);

        var bank = new CannedBank(_ => Ok(Fixture()));
        var result = await Fetcher(bank, store, DayAfterFixture).RunAsync(true, CancellationToken.None);

        Assert.True(result.Success, result.Summary);
        Assert.Equal(expectedNew.Count, result.Added);
        Assert.Equal(new[] { "https://www.bankofcanada.ca/valet/observations/FXUSDCAD/json?start_date=2026-12-11" }, bank.Urls);
        Assert.Equal(all.Count, store.Rows.Count);
        Assert.All(all.Where(d => d.Date <= cut), d => Assert.Equal((d.UsdToCad + 0.5m, "an earlier run"), store.Rows[d.Date]));
        Assert.All(expectedNew, d => Assert.Equal((d.UsdToCad, BankOfCanadaValet.SourceName), store.Rows[d.Date]));
    }

    [Fact]
    public async Task Nothing_is_asked_when_today_is_already_stored()
    {
        var store = new MemoryStore();
        store.Rows[FixtureLast] = (1.4394m, "x");
        var bank = new CannedBank(_ => throw new InvalidOperationException("must not be asked"));

        var result = await Fetcher(bank, store, FixtureLast).RunAsync(true, CancellationToken.None);

        Assert.True(result.Success, result.Summary);
        Assert.Empty(bank.Urls);
        Assert.Contains("Nothing to ask", result.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_day_dated_after_today_is_not_stored()
    {
        var bank = new CannedBank(_ => Ok("""{"observations":[{"d":"2026-12-21","FXUSDCAD":{"v":"1.4394"}},{"d":"2026-12-23","FXUSDCAD":{"v":"1.5000"}}]}"""));
        var store = new MemoryStore();

        var result = await Fetcher(bank, store, DayAfterFixture).RunAsync(true, CancellationToken.None);

        Assert.True(result.Success, result.Summary);
        Assert.Equal(new[] { FixtureLast }, store.Rows.Keys);
    }

    [Fact]
    public async Task A_dry_run_asks_and_stores_nothing()
    {
        var bank = new CannedBank(_ => Ok(Fixture()));
        var store = new MemoryStore();

        var result = await Fetcher(bank, store, DayAfterFixture).RunAsync(write: false, CancellationToken.None);

        Assert.True(result.Success, result.Summary);
        Assert.Empty(store.Rows);
        Assert.Equal(0, result.Added);
        Assert.Single(bank.Urls);
        Assert.Contains("Would add 2487 day(s) (2017-01-03 to 2026-12-21); nothing was stored", result.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_response_of_the_wrong_shape_fails_the_run_and_stores_nothing()
    {
        var store = new MemoryStore();
        store.Rows[new DateOnly(2026, 12, 18)] = (1.4426m, "x");
        var bank = new CannedBank(_ => Ok("""{"message":"Series not found"}"""));

        var result = await Fetcher(bank, store, DayAfterFixture).RunAsync(true, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Single(store.Rows);
        Assert.Contains("Bank of Canada read failed", result.Summary, StringComparison.Ordinal);
        Assert.Contains("observations", result.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_table_more_than_seven_days_behind_after_the_pass_fails_the_run()
    {
        var store = new MemoryStore();
        store.Rows[FixtureLast] = (1.4394m, "x");
        var bank = new CannedBank(_ => Ok(EmptyResponse));

        var week = await Fetcher(bank, store, FixtureLast.AddDays(7)).RunAsync(true, CancellationToken.None);
        var eight = await Fetcher(bank, store, FixtureLast.AddDays(8)).RunAsync(true, CancellationToken.None);

        Assert.True(week.Success, week.Summary);
        Assert.False(eight.Success);
        Assert.Contains("The newest published day is 2026-12-21, 8 days old", eight.Summary, StringComparison.Ordinal);
    }

    // ---- the retry ----------------------------------------------------------------------------

    [Fact]
    public async Task A_server_error_is_tried_three_times_and_the_third_answer_is_used()
    {
        var n = 0;
        var bank = new CannedBank(_ => ++n < 3 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Ok(EmptyResponse));

        var body = await Feed(bank).GetAsync(BankOfCanadaValet.RequestUrl(null), CancellationToken.None);

        Assert.Equal(EmptyResponse, body);
        Assert.Equal(3, bank.Urls.Count);
    }

    [Fact]
    public async Task Three_failures_fail_the_read_and_a_refusal_is_not_retried()
    {
        var down = new CannedBank(_ => throw new HttpRequestException("no route"));
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => Feed(down).GetAsync(BankOfCanadaValet.RequestUrl(null), CancellationToken.None));
        Assert.Contains("No answer after 3 tries", ex.Message, StringComparison.Ordinal);
        Assert.Equal(3, down.Urls.Count);

        var refused = new CannedBank(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        await Assert.ThrowsAsync<FxFeedRefusedException>(() => Feed(refused).GetAsync(BankOfCanadaValet.RequestUrl(null), CancellationToken.None));
        Assert.Single(refused.Urls);

        // Through the pass, a read that never answers is a failed run, not an exception.
        var result = await Fetcher(down, new MemoryStore(), DayAfterFixture).RunAsync(true, CancellationToken.None);
        Assert.False(result.Success);
        Assert.Contains("Bank of Canada read failed (from the start of the series)", result.Summary, StringComparison.Ordinal);
    }

    // ---- the schedule and the verb --------------------------------------------------------------

    [Fact]
    public void The_job_is_scheduled_every_day_at_15_00()
    {
        var entry = Assert.Single(FileSyncSchedulingCatalog.QuartzSchedules, s => s.RunnerType == typeof(FxDailyRatesRunner));
        Assert.Equal("FxDailyRates", entry.RunnerName);
        Assert.Equal(typeof(FxDailyRatesJob), entry.JobType);

        var cron = new CronExpression(entry.CronExpression) { TimeZone = TimeZoneInfo.Utc };
        var from = new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);
        var fires = new List<DateTimeOffset>();
        for (var i = 0; i < 7; i++)
        {
            from = cron.GetNextValidTimeAfter(from)!.Value;
            fires.Add(from);
        }

        Assert.Equal(Enumerable.Range(21, 7).Select(day => new DateTimeOffset(2026, 12, day, 15, 0, 0, TimeSpan.Zero)), fires);
    }

    [Fact]
    public async Task The_console_verb_prints_one_line_and_returns_0_or_1()
    {
        Assert.True(FxRatesConsole.IsVerb(["fx-rates"]));
        Assert.True(FxRatesConsole.IsVerb(["FX-RATES", "--dry-run"]));
        Assert.False(FxRatesConsole.IsVerb([]));
        Assert.False(FxRatesConsole.IsVerb(["--console"]));

        var store = new MemoryStore();
        var ok = new StringWriter();
        var code = await FxRatesConsole.RunAsync(Fetcher(new CannedBank(_ => Ok(Fixture())), store, DayAfterFixture), dryRun: true, ok, CancellationToken.None);
        Assert.Equal(0, code);
        Assert.StartsWith("OK: Would add 2487 day(s)", ok.ToString(), StringComparison.Ordinal);
        Assert.Empty(store.Rows);

        code = await FxRatesConsole.RunAsync(Fetcher(new CannedBank(_ => Ok(Fixture())), store, DayAfterFixture), dryRun: false, new StringWriter(), CancellationToken.None);
        Assert.Equal(0, code);
        Assert.Equal(2487, store.Rows.Count);

        var bad = new StringWriter();
        code = await FxRatesConsole.RunAsync(Fetcher(new CannedBank(_ => Ok("{}")), new MemoryStore(), DayAfterFixture), dryRun: false, bad, CancellationToken.None);
        Assert.Equal(1, code);
        Assert.StartsWith("FAILED: Bank of Canada read failed", bad.ToString(), StringComparison.Ordinal);
    }

    // Third review, row 1-6: a mode that was misspelt or left blank used to store as if it were Live.
    [Theory]
    [InlineData("Lvie")]
    [InlineData("")]
    [InlineData("Off")]
    public async Task Runner_UnknownMode_DoesNotWrite(string mode)
    {
        var (bank, store) = (new CannedBank(_ => Ok(Fixture())), new MemoryStore());
        var result = await Runner(bank, store).RunAsync(Job(mode), "test", null, CancellationToken.None);
        Assert.False(result.Success);
        Assert.Contains("neither Live nor Shadow", result.Summary, StringComparison.Ordinal);
        Assert.Empty(store.Rows);
        Assert.Empty(bank.Urls);
    }

    [Theory]
    [InlineData("Live", true)]
    [InlineData("live", true)]
    [InlineData("Shadow", false)]
    public async Task Runner_AKnownMode_AsksTheBank_AndOnlyLiveStores(string mode, bool stores)
    {
        var (bank, store) = (new CannedBank(_ => Ok(Fixture())), new MemoryStore());
        await Runner(bank, store).RunAsync(Job(mode), "test", null, CancellationToken.None);
        Assert.NotEmpty(bank.Urls);
        Assert.Equal(stores, store.Rows.Count > 0);
    }

    private static FxDailyRatesRunner Runner(CannedBank bank, MemoryStore store) => new(store, NullLogger<FxDailyRatesRunner>.Instance, new HttpClient(bank));
    private static Kor.Operations.FileSync.Service.ControlPlane.JobConfig Job(string mode) => new(FxDailyRatesRunner.Name, mode, null, true);

    // ---- fakes ----------------------------------------------------------------------------------

    private static HttpResponseMessage Ok(string body)
        => new(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

    private static HttpFxRateFeed Feed(CannedBank bank)
        => new(new HttpClient(bank), NullLogger.Instance, waitBefore: _ => TimeSpan.Zero);

    private static FxDailyRatesFetcher Fetcher(CannedBank bank, MemoryStore store, DateOnly today)
        => new(Feed(bank), store, NullLogger.Instance, utcNow: () => new DateTime(2026, 12, 22, 19, 0, 0, DateTimeKind.Utc), today: () => today);

    private sealed class CannedBank : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _answer;

        public CannedBank(Func<HttpRequestMessage, HttpResponseMessage> answer) => _answer = answer;

        public List<string> Urls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.ToString());
            return Task.FromResult(_answer(request));
        }
    }

    private sealed class MemoryStore : IFxDailyRateStore
    {
        public SortedDictionary<DateOnly, (decimal Rate, string Source)> Rows { get; } = [];

        public Task<DateOnly?> LastStoredDateAsync(CancellationToken ct)
            => Task.FromResult(Rows.Count == 0 ? (DateOnly?)null : Rows.Keys.Max());

        public Task<int> AddMissingAsync(IReadOnlyList<FxPublishedRate> rates, string source, DateTime fetchedAtUtc, CancellationToken ct)
        {
            var added = 0;
            foreach (var r in rates)
            {
                if (Rows.TryAdd(r.Date, (r.UsdToCad, source)))
                    added++;
            }

            return Task.FromResult(added);
        }
    }
}
