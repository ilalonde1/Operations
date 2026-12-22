#nullable enable
using System.Data.Odbc;
using Kor.Operations.App.Options;
using Kor.Operations.Mcp.Smoke.Audit;
using Kor.Operations.Mcp.Smoke.Config;

namespace Kor.Operations.Mcp.Smoke.Calibrators;

internal interface ICalibrator
{
    Task<CalibratedExpectation> CalibrateAsync(CancellationToken ct);
}

internal sealed record ExpectedAnswerValue(string Label, decimal ExpectedAmount);

internal sealed record ExpectedToolCall(
    string ToolName,
    IReadOnlyList<string> InputJsonContains,
    Func<AuditRow, bool>? Predicate = null);

internal sealed record CalibratedExpectation(
    string Label,
    IReadOnlyList<ExpectedToolCall> ExpectedToolCalls,
    IReadOnlyList<ExpectedAnswerValue> ExpectedValues,
    string? RuntimeQuestion = null)
{
    public string ExpectedTool => ExpectedToolCalls.FirstOrDefault()?.ToolName ?? "";
    public string ExpectedInputJsonContains => ExpectedToolCalls.FirstOrDefault()?.InputJsonContains.FirstOrDefault() ?? "";
    public decimal? ExpectedAmount => ExpectedValues.FirstOrDefault()?.ExpectedAmount;

    /// <summary>Item 8 (row 10464): words the answer must carry, case ignored: the scope a tool says must always be named with its figure.</summary>
    public IReadOnlyList<string> RequiredWords { get; init; } = [];

    /// <summary>The required words the answer does not carry.</summary>
    public IReadOnlyList<string> WordsMissingFrom(string? answer)
        => RequiredWords.Where(w => (answer ?? "").IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0).ToList();
}

internal abstract class CalibratorBase : ICalibrator
{
    protected CalibratorBase(SmokeServices services)
    {
        Services = services;
    }

    protected SmokeServices Services { get; }
    protected DeltekOdbcOptions Odbc => Services.OdbcOptions;
    protected FinancialsOptions Financials => Services.FinancialsOptions;
    protected SmokeMcpConfig Mcp => Services.Config.Mcp;

    public abstract Task<CalibratedExpectation> CalibrateAsync(CancellationToken ct);

    protected OdbcConnection OpenConnection()
    {
        var dsn = string.IsNullOrWhiteSpace(Odbc.Dsn) ? "Deltek" : Odbc.Dsn;
        var factory = new Kor.Operations.Data.VpOdbcDsnFactory(dsn, Odbc.User, Odbc.Password, () => new Dictionary<string, string>());
        var cn = factory.Create();
        cn.Open();
        return cn;
    }

    protected static decimal SumBilledLine(Kor.Operations.Financials.BilledFinancialsResult result, string lineItem)
        => result.Lines
            .Where(l => string.Equals(l.RowKind, "SectionTotal", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(l.LineItem, lineItem, StringComparison.OrdinalIgnoreCase))
            .SelectMany(l => l.AmountsByPeriod.Values)
            .Sum();
}

/// <summary>A tool that answers "KOR has no such figure" (get_wip): the case checks the tool was called; there is no amount to
/// compare, and it does NOT check that the answer states none.</summary>
internal sealed class NoSuchFigureCalibrator(string toolName) : ICalibrator
{
    public Task<CalibratedExpectation> CalibrateAsync(CancellationToken ct)
        => Task.FromResult(new CalibratedExpectation("no such figure", [new ExpectedToolCall(toolName, [])], []));
}

internal sealed class SmokeServices : IServiceProvider
{
    public SmokeServices(SmokeConfig config)
    {
        Config = config;
        OdbcOptions = config.DeltekOdbc;
        FinancialsOptions = config.Financials;
    }

    public SmokeConfig Config { get; }
    public DeltekOdbcOptions OdbcOptions { get; }
    public FinancialsOptions FinancialsOptions { get; }

    public object? GetService(Type serviceType)
    {
        if (serviceType == typeof(SmokeConfig)) return Config;
        if (serviceType == typeof(DeltekOdbcOptions)) return OdbcOptions;
        if (serviceType == typeof(FinancialsOptions)) return FinancialsOptions;
        return null;
    }
}
