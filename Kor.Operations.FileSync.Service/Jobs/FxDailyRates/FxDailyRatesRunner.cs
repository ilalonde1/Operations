#nullable enable
using System.Data;
using System.Globalization;
using Kor.Operations.Core.Fx;
using Kor.Operations.FileSync.Service.ControlPlane;
using Kor.Operations.FileSync.Service.Logging;
using Kor.Operations.FileSync.Service.Options;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kor.Operations.FileSync.Service.Jobs.FxDailyRates;

// Board row 10572: the scheduled side of the US dollar rate. Every day at 15:00 (FileSyncSchedulingCatalog; the Bank
// of Canada publishes a day's rate by 16:30 Eastern; the server's own time zone was not checked, so the margin is not stated) it runs FxDailyRatesFetcher once. No knobs.
// Mode 'Shadow' asks and stores nothing; 'Live' stores; any other mode is refused, asks nothing and fails the run (third review, 1-6). Its FileSync.Jobs row is added by
// db/KorTransmittals/017_FxRates.sql; without the row the cron shim skips with a warning.
internal sealed class FxDailyRatesRunner : IJobRunner
{
    public const string Name = "FxDailyRates";

    private static readonly HttpClient Http = HttpFxRateFeed.CreateClient();

    private readonly HttpClient _http;
    private readonly IFxDailyRateStore _rates;
    private readonly ILogger<FxDailyRatesRunner> _logger;

    public FxDailyRatesRunner(IFxDailyRateStore rates, ILogger<FxDailyRatesRunner> logger)
        : this(rates, logger, Http)
    {
    }

    // For the tests: another client than the bank's. The container sees the public constructor only.
    internal FxDailyRatesRunner(IFxDailyRateStore rates, ILogger<FxDailyRatesRunner> logger, HttpClient http)
    {
        _http = http;
        _rates = rates;
        _logger = logger;
    }

    public string JobName => Name;

    public async Task<JobRunResult> RunAsync(JobConfig config, string triggerSource, string? args, CancellationToken ct)
    {
        var write = string.Equals(config.Mode, "Live", StringComparison.OrdinalIgnoreCase);
        if (!write && !string.Equals(config.Mode, "Shadow", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogError("FxDailyRates: mode {Mode} is neither Live nor Shadow; nothing was asked and nothing stored.", config.Mode);
            return new JobRunResult(false, $"Refused: mode '{config.Mode}' is neither Live nor Shadow. Nothing was asked and nothing stored.");
        }
        var fetcher = new FxDailyRatesFetcher(new HttpFxRateFeed(_http, _logger), _rates, _logger);
        var result = await fetcher.RunAsync(write, ct).ConfigureAwait(false);
        return new JobRunResult(result.Success, result.Summary);
    }
}

// dbo.FxDailyRate in KorTransmittals, on the connection the service already holds (FileSyncOptions.KorTransmittalsDb,
// login transmittals_app: db_datareader and db_datawriter there). INSERT only: a stored day is never updated.
internal sealed class SqlFxDailyRateStore : IFxDailyRateStore
{
    private const int CommandTimeoutSeconds = 60;

    private readonly string _cs;

    public SqlFxDailyRateStore(IOptions<FileSyncOptions> options)
        : this(options.Value.KorTransmittalsDb)
    {
    }

    public SqlFxDailyRateStore(string connectionString)
    {
        _cs = connectionString;
    }

    public async Task<DateOnly?> LastStoredDateAsync(CancellationToken ct)
    {
        await using var con = new SqlConnection(_cs);
        await con.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new SqlCommand("SELECT MAX(RateDate) FROM dbo.FxDailyRate;", con) { CommandTimeout = CommandTimeoutSeconds };
        var value = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return value is DateTime d ? DateOnly.FromDateTime(d) : null;
    }

    public async Task<int> AddMissingAsync(IReadOnlyList<FxPublishedRate> rates, string source, DateTime fetchedAtUtc, CancellationToken ct)
    {
        if (rates.Count == 0)
            return 0;

        await using var con = new SqlConnection(_cs);
        await con.OpenAsync(ct).ConfigureAwait(false);
        await using var tx = (SqlTransaction)await con.BeginTransactionAsync(ct).ConfigureAwait(false);
        await using var cmd = new SqlCommand(
            "INSERT INTO dbo.FxDailyRate (RateDate, UsdToCad, Source, FetchedAtUtc) " +
            "SELECT @d, @r, @s, @f WHERE NOT EXISTS (SELECT 1 FROM dbo.FxDailyRate WHERE RateDate = @d);",
            con,
            tx) { CommandTimeout = CommandTimeoutSeconds };
        var d = cmd.Parameters.Add("@d", SqlDbType.Date);
        var r = cmd.Parameters.Add("@r", SqlDbType.Decimal);
        r.Precision = 9;
        r.Scale = 4;
        cmd.Parameters.Add("@s", SqlDbType.NVarChar, 100).Value = source;
        cmd.Parameters.Add("@f", SqlDbType.DateTime2).Value = fetchedAtUtc;

        var added = 0;
        foreach (var rate in rates)
        {
            d.Value = rate.Date.ToDateTime(TimeOnly.MinValue);
            r.Value = rate.UsdToCad;
            added += await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
        return added;
    }
}

// The same pass, once, by hand:   Kor.Operations.FileSync.Service.exe fx-rates [--dry-run]
// It needs only the KorTransmittals connection string (appsettings or KOR_FILESYNC_KORTRANSMITTALSDB), not the Graph
// settings the service validates at start, and it does not need the FxDailyRates row in FileSync.Jobs.
// --dry-run asks the Bank of Canada and says what it would add; it stores nothing. Exit code 0 on success, 1 on a
// failed pass (a failed read of the bank or of the table included), 2 when there is no connection string or an argument
// is not known. The service's log lines are printed too (the console sink), then the one OK or FAILED line.
internal static class FxRatesConsole
{
    public const string Verb = "fx-rates";

    public static bool IsVerb(string[] args)
        => args.Length > 0 && string.Equals(args[0], Verb, StringComparison.OrdinalIgnoreCase);

    public static async Task<int> RunAsync(string[] args)
    {
        var dryRun = args.Skip(1).Any(a => string.Equals(a, "--dry-run", StringComparison.OrdinalIgnoreCase));
        var unknown = args.Skip(1).Where(a => !string.Equals(a, "--dry-run", StringComparison.OrdinalIgnoreCase)).ToList();
        if (unknown.Count > 0)
        {
            Console.Error.WriteLine("Unknown argument: " + string.Join(" ", unknown) + ". Usage: fx-rates [--dry-run]");
            return 2;
        }

        var config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
            .AddJsonFile("appsettings.Production.json", optional: true, reloadOnChange: false)
            .AddEnvironmentVariables(prefix: "KOR_FILESYNC_")
            .Build();
        var cs = config[nameof(FileSyncOptions.KorTransmittalsDb)];
        if (string.IsNullOrWhiteSpace(cs))
        {
            Console.Error.WriteLine("No KorTransmittals connection string (KOR_FILESYNC_KORTRANSMITTALSDB). Nothing was asked.");
            return 2;
        }

        using var serilog = SerilogBootstrap.CreateLogger();
        using var factory = new Serilog.Extensions.Logging.SerilogLoggerFactory(serilog);
        var logger = factory.CreateLogger("FxRates");
        using var http = HttpFxRateFeed.CreateClient();
        var fetcher = new FxDailyRatesFetcher(new HttpFxRateFeed(http, logger), new SqlFxDailyRateStore(cs), logger);
        try
        {
            return await RunAsync(fetcher, dryRun, Console.Out, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // A login failure, an unreachable server, a timeout or a failed INSERT: a failed pass, said in one line, exit code 1.
            logger.LogError(ex, "The pass failed.");
            Console.Out.WriteLine("FAILED: " + ex.GetType().Name + ": " + ex.Message);
            return 1;
        }
    }

    internal static async Task<int> RunAsync(FxDailyRatesFetcher fetcher, bool dryRun, TextWriter output, CancellationToken ct)
    {
        var result = await fetcher.RunAsync(write: !dryRun, ct).ConfigureAwait(false);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{(result.Success ? "OK" : "FAILED")}: {result.Summary}"));
        return result.Success ? 0 : 1;
    }
}
