#nullable enable
using System.Globalization;
using System.Text.Json;

namespace Kor.Operations.Core.Fx;

/// <summary>One published day: the Bank of Canada's daily average USD to CAD rate (Canadian dollars per US dollar).</summary>
public sealed record FxPublishedRate(DateOnly Date, decimal UsdToCad);

/// <summary>
/// The Bank of Canada's public Valet service, series FXUSDCAD (board row 10572; Ian, 22 Dec 2026). No key. The
/// request carries the series name and a start date and nothing else: nothing about KOR is sent.
/// The one reader of its response, used by the FileSync job that stores the rates and by the tests that fill a
/// table from the saved response (Kor.Operations.FileSync.Service.Tests/Fixtures/boc-valet-FXUSDCAD.json, one real
/// request on 22 Dec 2026: 2,487 days, 2017-01-03 to 2026-12-21).
/// Response shape: { "observations": [ { "d": "2017-01-03", "FXUSDCAD": { "v": "1.3435" } }, ... ] }.
/// </summary>
public static class BankOfCanadaValet
{
    public const string Series = "FXUSDCAD";

    /// <summary>What is written to the Source column of dbo.FxDailyRate.</summary>
    public const string SourceName = "Bank of Canada Valet FXUSDCAD";

    public const string ObservationsUrl = "https://www.bankofcanada.ca/valet/observations/FXUSDCAD/json";

    /// <summary>The whole series when <paramref name="startDate"/> is null, else that day and later.</summary>
    public static string RequestUrl(DateOnly? startDate)
        => startDate is { } d
            ? ObservationsUrl + "?start_date=" + d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : ObservationsUrl;

    /// <summary>
    /// The days in a response, oldest first. A response that is not this shape (no "observations" array, a day with
    /// no date, a rate that is not a number above zero) throws <see cref="FormatException"/> naming what was wrong:
    /// a rate is never guessed and a bad day is never skipped silently. A day present without the series (the
    /// service does this for a day it has no value for) is left out and counted in <paramref name="daysWithoutRate"/>.
    /// The same date twice with two different rates throws.
    /// </summary>
    public static IReadOnlyList<FxPublishedRate> ParseObservations(string json, out int daysWithoutRate)
    {
        daysWithoutRate = 0;
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new FormatException("The Bank of Canada response was empty.");
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new FormatException("The Bank of Canada response is not JSON: " + ex.Message, ex);
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("observations", out var observations)
                || observations.ValueKind != JsonValueKind.Array)
            {
                throw new FormatException("The Bank of Canada response has no \"observations\" list.");
            }

            var byDate = new SortedDictionary<DateOnly, decimal>();
            foreach (var o in observations.EnumerateArray())
            {
                if (o.ValueKind != JsonValueKind.Object
                    || !o.TryGetProperty("d", out var d)
                    || d.ValueKind != JsonValueKind.String
                    || !DateOnly.TryParseExact(d.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    throw new FormatException("A Bank of Canada observation has no date like 2026-12-21: " + Clip(o.GetRawText()));
                }

                if (!o.TryGetProperty(Series, out var s))
                {
                    daysWithoutRate++;
                    continue;
                }

                if (s.ValueKind != JsonValueKind.Object
                    || !s.TryGetProperty("v", out var v)
                    || v.ValueKind != JsonValueKind.String
                    || !decimal.TryParse(v.GetString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate)
                    || rate <= 0m)
                {
                    throw new FormatException($"The Bank of Canada rate for {date:yyyy-MM-dd} is not a number above zero: " + Clip(o.GetRawText()));
                }

                if (byDate.TryGetValue(date, out var seen) && seen != rate)
                {
                    throw new FormatException($"The Bank of Canada response gives {date:yyyy-MM-dd} twice, as {seen} and {rate}.");
                }

                byDate[date] = rate;
            }

            var result = new List<FxPublishedRate>(byDate.Count);
            foreach (var kv in byDate)
            {
                result.Add(new FxPublishedRate(kv.Key, kv.Value));
            }

            return result;
        }
    }

    private static string Clip(string s) => s.Length <= 120 ? s : s.Substring(0, 120) + "...";
}
