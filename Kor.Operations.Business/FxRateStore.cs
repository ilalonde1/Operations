#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;

namespace Kor.Operations.Financials;

/// <summary>
/// Where a screen (or an MCP tool) gets its one <see cref="FxRates"/> for a load. Ask ONCE per load and pass the
/// result down: every figure of that load then converts on the same read of the tables.
/// </summary>
public interface IFxRatesSource
{
    /// <summary>Never throws except on cancel: a failed read is an <see cref="FxRates"/> that says why and gives configured rates.</summary>
    Task<FxRates> LoadAsync(CancellationToken ct);

    /// <summary>The same read for the loaders that are not async.</summary>
    FxRates Load();
}

/// <summary>
/// Reads KorTransmittals dbo.FxDailyRate and dbo.FxYearFinalRate (migration 017) in ONE batch on one connection, and
/// builds the rule over them (board row 10572). Read-only. The desktop app passes the KorTransmittals connection it
/// already holds (DatabaseOptions.KorTransmittalsDb, login transmittals_app); the MCP server passes its own with
/// Initial Catalog = KorTransmittals (login mcp_app, SELECT on the two tables), as it does for the approved-ID list.
/// Tables missing (migration 017 not applied), no connection, or a failed read: no exception, an FxRates whose every
/// year is the configured rate, provisional, with the reason (the rule's case f).
/// </summary>
public sealed class FxRateStore : IFxRatesSource
{
    public const string NotSetUp = "The US dollar rate tables are not set up yet (KorTransmittals migration 017).";
    public const string NoConnection = "The US dollar rate tables cannot be read (no KorTransmittals connection).";
    public const string Unread = "The US dollar rate tables could not be read.";

    private const string Sql =
        "SELECT RateDate, UsdToCad FROM dbo.FxDailyRate ORDER BY RateDate; " +
        "SELECT RateYear, UsdToCad, EnteredBy, Note FROM dbo.FxYearFinalRate ORDER BY RateYear;";

    private readonly string? _cs;
    private readonly FxConfiguredRates _configured;
    private readonly Action<Exception> _onError;
    private readonly Func<DateOnly> _today;

    public FxRateStore(string? connectionString, FxConfiguredRates configured, Action<Exception>? onError = null, Func<DateOnly>? today = null)
    {
        _cs = connectionString;
        _configured = configured ?? throw new ArgumentNullException(nameof(configured));
        _onError = onError ?? (_ => { });
        _today = today ?? (() => DateOnly.FromDateTime(DateTime.Now));
    }

    public async Task<FxRates> LoadAsync(CancellationToken ct)
    {
        var today = _today();
        if (string.IsNullOrWhiteSpace(_cs))
            return FxRates.NotRead(_configured, today, NoConnection);
        try
        {
            var daily = new List<FxDailyRate>();
            var finals = new List<FxYearFinalRate>();
            await using var cn = new SqlConnection(_cs);
            await cn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = new SqlCommand(Sql, cn) { CommandTimeout = 30 };
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
                daily.Add(ReadDaily(r));
            await r.NextResultAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
                finals.Add(ReadFinal(r));
            return FxRates.Build(daily, finals, _configured, today);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // SqlClient can report a cancelled command as a SqlException: a cancel is still a cancel, never "could not be read".
            if (ct.IsCancellationRequested) throw new OperationCanceledException("The read of the rate tables was cancelled.", ex, ct);
            return Explain(ex, today);
        }
    }

    public FxRates Load()
    {
        var today = _today();
        if (string.IsNullOrWhiteSpace(_cs))
            return FxRates.NotRead(_configured, today, NoConnection);
        try
        {
            var daily = new List<FxDailyRate>();
            var finals = new List<FxYearFinalRate>();
            using var cn = new SqlConnection(_cs);
            cn.Open();
            using var cmd = new SqlCommand(Sql, cn) { CommandTimeout = 30 };
            using var r = cmd.ExecuteReader();
            while (r.Read())
                daily.Add(ReadDaily(r));
            r.NextResult();
            while (r.Read())
                finals.Add(ReadFinal(r));
            return FxRates.Build(daily, finals, _configured, today);
        }
        catch (Exception ex)
        {
            return Explain(ex, today);
        }
    }

    private static FxDailyRate ReadDaily(SqlDataReader r)
        => new(DateOnly.FromDateTime(r.GetDateTime(0)), r.GetDecimal(1));

    private static FxYearFinalRate ReadFinal(SqlDataReader r)
        => new(r.GetInt32(0), r.GetDecimal(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3));

    private FxRates Explain(Exception ex, DateOnly today)
    {
        // 208 = invalid object name: migration 017 is not applied. Expected until Ian runs it; not an error to log.
        if (ex is SqlException { Number: 208 })
            return FxRates.NotRead(_configured, today, NotSetUp);
        _onError(ex);
        return FxRates.NotRead(_configured, today, Unread);
    }
}

/// <summary>A fixed <see cref="FxRates"/>: for tests, and for a caller that already holds the load's one read.</summary>
public sealed class FixedFxRatesSource : IFxRatesSource
{
    private readonly FxRates _rates;

    public FixedFxRatesSource(FxRates rates) => _rates = rates ?? throw new ArgumentNullException(nameof(rates));

    public Task<FxRates> LoadAsync(CancellationToken ct) => Task.FromResult(_rates);

    public FxRates Load() => _rates;
}
