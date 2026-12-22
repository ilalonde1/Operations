#nullable enable
using System.Globalization;
using Kor.Operations.Core.Fx;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Kor.Operations.FileSync.Service.Jobs.FxDailyRates;

// Board row 10572. Ian, 22 Dec 2026: a US dollar amount converts at the average rate of its year, from the Bank of
// Canada's published daily rates. This is the part that keeps dbo.FxDailyRate (KorTransmittals migration 017) filled.
//
// One pass, the same code for the scheduled job (FxDailyRatesRunner) and the console verb (FxRatesConsole):
//   1. read the last stored day;
//   2. ask the Bank of Canada for every day after it (the whole series, from 3 Jan 2017, when nothing is stored);
//   3. add the days that are not stored. A stored day is never changed, so a second pass adds nothing.
// The request carries the series name and a start date. Nothing about KOR is sent.
//
// It fails, and so raises the service's alert, when the response is not the expected shape, when the table is
// missing, or when the newest stored day is more than StaleAfterDays old after the pass (the longest ordinary gap
// between two published days is a long weekend).

internal interface IFxDailyRateStore
{
    Task<DateOnly?> LastStoredDateAsync(CancellationToken ct);

    // Adds the days that are not stored yet; returns how many were added.
    Task<int> AddMissingAsync(IReadOnlyList<FxPublishedRate> rates, string source, DateTime fetchedAtUtc, CancellationToken ct);
}

internal interface IFxRateFeed
{
    Task<string> GetAsync(string url, CancellationToken ct);
}

internal sealed record FxFetchResult(bool Success, string Summary, int Added, DateOnly? StoredTo);

internal sealed class FxDailyRatesFetcher
{
    public const int StaleAfterDays = 7;

    private readonly IFxRateFeed _feed;
    private readonly IFxDailyRateStore _store;
    private readonly ILogger _logger;
    private readonly Func<DateTime> _utcNow;
    private readonly Func<DateOnly> _today;

    public FxDailyRatesFetcher(IFxRateFeed feed, IFxDailyRateStore store, ILogger logger, Func<DateTime>? utcNow = null, Func<DateOnly>? today = null)
    {
        _feed = feed;
        _store = store;
        _logger = logger;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _today = today ?? (() => DateOnly.FromDateTime(DateTime.Now));
    }

    // write=false (a Shadow job, or the console verb's --dry-run) asks and reads but stores nothing.
    public async Task<FxFetchResult> RunAsync(bool write, CancellationToken ct)
    {
        var today = _today();
        DateOnly? last;
        try
        {
            last = await _store.LastStoredDateAsync(ct).ConfigureAwait(false);
        }
        catch (SqlException ex) when (ex.Number == 208)
        {
            return Fail("dbo.FxDailyRate does not exist in KorTransmittals: apply db/KorTransmittals/017_FxRates.sql first. Nothing was asked.", null);
        }

        if (last is { } stored && stored >= today)
            return Done($"Nothing to ask: daily rates are stored to {Day(stored)}.", 0, last);

        var from = last?.AddDays(1);
        var url = BankOfCanadaValet.RequestUrl(from);
        var asked = from is { } f ? $"from {Day(f)}" : "from the start of the series";

        IReadOnlyList<FxPublishedRate> published;
        int withoutRate;
        try
        {
            var json = await _feed.GetAsync(url, ct).ConfigureAwait(false);
            published = BankOfCanadaValet.ParseObservations(json, out withoutRate);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Bank of Canada read failed ({Url})", url);
            return Fail($"Bank of Canada read failed ({asked}): {ex.Message}", last);
        }

        // Only days after the last stored one, and never a day in the future.
        var fresh = published.Where(r => (last is null || r.Date > last.Value) && r.Date <= today).ToList();
        _logger.LogInformation(
            "Bank of Canada {Series} asked {Asked}: {Published} day(s) in the response, {Fresh} not stored, {NoRate} without a rate.",
            BankOfCanadaValet.Series, asked, published.Count, fresh.Count, withoutRate);

        var added = 0;
        var storedTo = last;
        if (fresh.Count > 0)
        {
            if (write)
            {
                added = await _store.AddMissingAsync(fresh, BankOfCanadaValet.SourceName, _utcNow(), ct).ConfigureAwait(false);
                storedTo = fresh[^1].Date;
            }
        }

        var span = fresh.Count == 0 ? string.Empty : $" ({Day(fresh[0].Date)} to {Day(fresh[^1].Date)})";
        var what = !write
            ? $"Would add {fresh.Count} day(s){span}; nothing was stored"
            : fresh.Count == 0
                ? "No new day is published"
                : $"Added {added} of {fresh.Count} day(s){span}";
        // A day the bank lists without a rate is not stored, and once a later day is stored it is never asked for again:
        // the run says how many there were, so a hole in a year is seen in the run history and not only in the log.
        var noRate = withoutRate > 0 ? $" {withoutRate} day(s) were listed without a rate and are not stored." : string.Empty;
        var summary = $"{what}. Asked the Bank of Canada {asked}. Stored to {(storedTo is { } s ? Day(s) : "nothing yet")}.{noRate}";

        // A table that has stopped moving is a fault the screens cannot see: say so here.
        var newest = write ? storedTo : (fresh.Count > 0 ? fresh[^1].Date : last);
        if (newest is null)
            return Fail(summary + " The response held no day with a rate.", storedTo, added);
        var age = today.DayNumber - newest.Value.DayNumber;
        if (age > StaleAfterDays)
            return Fail(summary + $" The newest published day is {Day(newest.Value)}, {age} days old: more than {StaleAfterDays}.", storedTo, added);

        return Done(summary, added, storedTo);
    }

    private FxFetchResult Done(string summary, int added, DateOnly? storedTo)
    {
        _logger.LogInformation("{Msg}", summary);
        return new FxFetchResult(true, summary, added, storedTo);
    }

    private FxFetchResult Fail(string summary, DateOnly? storedTo, int added = 0)
    {
        _logger.LogError("{Msg}", summary);
        return new FxFetchResult(false, summary, added, storedTo);
    }

    private static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

// The outbound request. This service had no retry of its own for a web read (KorMapSync fails the run on the first
// error and waits for the next night), so this is the first: three tries, a short wait between, for a failed
// connection, a timeout or a 5xx. A 4xx is the service saying the request is wrong and is not retried.
internal sealed class HttpFxRateFeed : IFxRateFeed
{
    public const int Attempts = 3;

    private readonly HttpClient _http;
    private readonly ILogger _logger;
    private readonly Func<int, TimeSpan> _waitBefore;

    public HttpFxRateFeed(HttpClient http, ILogger logger, Func<int, TimeSpan>? waitBefore = null)
    {
        _http = http;
        _logger = logger;
        _waitBefore = waitBefore ?? (attempt => TimeSpan.FromSeconds(attempt == 2 ? 5 : 30));
    }

    public static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };

        // A generic client name: the request says nothing about who is asking.
        http.DefaultRequestHeaders.UserAgent.ParseAdd("fx-rate-fetch/1.0");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return http;
    }

    public async Task<string> GetAsync(string url, CancellationToken ct)
    {
        Exception? lastError = null;
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            if (attempt > 1)
                await Task.Delay(_waitBefore(attempt), ct).ConfigureAwait(false);
            try
            {
                using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
                var code = (int)resp.StatusCode;
                if (code >= 500)
                {
                    lastError = new HttpRequestException($"HTTP {code} from the Bank of Canada.");
                    _logger.LogWarning("Bank of Canada read, try {Attempt} of {Attempts}: HTTP {Code}.", attempt, Attempts, code);
                    continue;
                }

                if (!resp.IsSuccessStatusCode)
                    throw new FxFeedRefusedException($"HTTP {code} from the Bank of Canada for {url}.");
                return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                lastError = ex;
                _logger.LogWarning("Bank of Canada read, try {Attempt} of {Attempts}: {Error}", attempt, Attempts, ex.Message);
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                lastError = new TimeoutException("The Bank of Canada did not answer in time.", ex);
                _logger.LogWarning("Bank of Canada read, try {Attempt} of {Attempts}: timed out.", attempt, Attempts);
            }
        }

        throw new HttpRequestException($"No answer after {Attempts} tries: {lastError?.Message}", lastError);
    }
}

internal sealed class FxFeedRefusedException : Exception
{
    public FxFeedRefusedException(string message)
        : base(message)
    {
    }
}
