#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Kor.Operations.Financials;
using Kor.Operations.Mcp.Audit;
using ModelContextProtocol.Server;

namespace Kor.Operations.Mcp.Tools;

/// <summary>
/// Structured KOR-canonical firm-health snapshot (trailing 12 months).
/// Wraps FirmHealthService (same code path as the WPF Net Multiplier /
/// Labor Margin tiles). Returns NSR, DLC, Net Multiplier, Labor Margin
/// (a.k.a. NetProfit12Mo). DSO is left to the caller to compute via
/// get_ar + this tool's netServiceRevenue12Mo - the async path does not
/// re-fetch AR.
/// </summary>
[McpServerToolType]
public sealed class FirmHealthTool
{
    private readonly FirmHealthService _svc;
    private readonly AuditLogger _audit;
    private readonly ILogger<FirmHealthTool> _logger;

    public FirmHealthTool(FirmHealthService svc, AuditLogger audit, ILogger<FirmHealthTool> logger)
    {
        _svc = svc;
        _audit = audit;
        _logger = logger;
    }

    [McpServerTool(Name = "get_firm_health")]
    [Description(
        "Get KOR-canonical firm-health KPIs (trailing 12 months): Net Service Revenue, " +
        "Direct Labor Cost, Net Multiplier (NSR/DLC), and Labor Margin (NSR-DLC, a.k.a. NetProfit12Mo). " +
        "Wraps FirmHealthService (same code path as the WPF Net Multiplier / Labor Margin tiles), " +
        "so numbers match by construction. Use this for 'how healthy is the firm', 'what is our net " +
        "multiplier', 'labor margin', 'are we beating ZweigGroup benchmarks', or anything else where " +
        "the canonical NSR/DLC pair is the right answer. For DSO, also call get_ar and combine the " +
        "two: DSO = (get_ar firmwideOutstandingCadEquiv / get_firm_health netServiceRevenue12Mo) * 365.")]
    public async Task<string> GetFirmHealthAsync(CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        string? errorMessage = null;
        try
        {
            var result = await _svc.LoadAsync(cancellationToken).ConfigureAwait(false);
            sw.Stop();
            return Answer(result, (int)sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            errorMessage = "Query cancelled.";
            return ToolErrorEnvelope.Cancelled("get_firm_health", (int)sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            errorMessage = $"{ex.GetType().Name}: {ex.Message}";
            _logger.LogWarning(ex, "get_firm_health failed.");
            return ToolErrorEnvelope.FromException("get_firm_health", ex, (int)sw.ElapsedMilliseconds);
        }
        finally
        {
            _ = _audit.WriteAsync(new AuditEntry(
                UserUpn: null,
                ClientApp: null,
                ToolName: "get_firm_health",
                InputJson: "{}",
                ResultStatus: errorMessage == null ? "Ok" : "Error",
                DurationMs: (int)sw.ElapsedMilliseconds,
                ErrorMessage: errorMessage), CancellationToken.None);
        }
    }

    /// <summary>The tool's JSON for one result, apart from the read so it can be tested. 1-15b (third review, 23 Dec): a figure
    /// whose read failed is null with the reason, never 0, and the 12 months measured are named. D57c: the multiplier is null
    /// when there is no labour cost to divide by.</summary>
    public static string Answer(FirmHealthResult result, int durationMs)
    {
        {
            var payload = new
            {
                netServiceRevenue12Mo = result.BilledLoaded ? result.NetServiceRevenue12Mo : (double?)null,
                directLaborCost12Mo = result.LabourLoaded ? result.DirectLaborCost12Mo : (double?)null,
                netMultiplier = result.DataLoaded ? result.NetMultiplier : null,
                netMultiplierNote = !result.DataLoaded ? "not known: a read failed"
                    : result.NetMultiplier is null ? "no direct labor cost in the 12 months, so there is nothing to divide by" : null,
                laborMargin12Mo = result.DataLoaded ? result.NetProfit12Mo : (double?)null,
                dataLoaded = result.DataLoaded,
                billedLoaded = result.BilledLoaded,
                labourLoaded = result.LabourLoaded,
                // Null when everything was read. When it is set, say it and give no figure for the part that failed.
                notLoaded = result.DataLoaded ? null : result.NotLoadedReason + ", so the figures that need it are null (not zero). Try again.",
                // The 12 whole months measured, yyyyMM, both included.
                fromPeriod = result.FromPeriod > 0 ? result.FromPeriod : (int?)null,
                toPeriod = result.ToPeriod > 0 ? result.ToPeriod : (int?)null,
                benchmarks = new
                {
                    netMultiplierHealthy = 3.0,
                    netMultiplierStrong = 3.5,
                    netMultiplierMarginCompressed = 2.5,
                    source = "ZweigGroup AEC industry benchmarks",
                },
                methodology =
                    "Canonical KOR firm-health per FirmHealthService. " +
                    "NSR = SUM(-LedgerAR.Amount) trailing 12mo where TransType='IN' and Account prefix in " +
                    "{4001, 4003, 4210, 4220, 4240} (the accounting team's canonical revenue accounts), bucketed by Org " +
                    "(USA -> CAD, each month at the average rate of its own year). DLC = SUM(tkDetail.RegAmt + OvtAmt + " +
                    "SpecialOvtAmt) trailing 12mo on direct projects (LaborCode NOT IN (70 Admin, 80 NonBillable); " +
                    "WBS1 NOT LIKE '[A-Z]%' or '9[A-Z]%' or '99%'; LineItemApprovalStatus <> 'R'), " +
                    "bucketed by pr.Org; every employee's hours count, leavers included. NetMultiplier = NSR / DLC. LaborMargin = NSR - DLC (pre-overhead, NOT " +
                    "bottom-line profit). The window is the 12 whole calendar months fromPeriod to toPeriod. DSO is NOT returned here - compose with get_ar.",
                durationMs,
            };
            return JsonSerializer.Serialize(payload);
        }
    }

}
