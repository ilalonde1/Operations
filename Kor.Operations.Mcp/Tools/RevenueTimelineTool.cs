#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Kor.Operations.Financials;
using Kor.Operations.Mcp.Audit;
using Kor.Operations.PMTools;
using ModelContextProtocol.Server;

namespace Kor.Operations.Mcp.Tools;

/// <summary>
/// Firmwide revenue timeline by period (yyyymm). Aggregates the per-WBS1
/// revenue timelines from ProjectAnalyticsService into a single firmwide
/// time series — same PRSummaryMain source as the per-project timeline on
/// the WPF row detail.
/// </summary>
[McpServerToolType]
public sealed class RevenueTimelineTool
{
    private readonly ProjectAnalyticsService _projects;
    private readonly AuditLogger _audit;
    private readonly ILogger<RevenueTimelineTool> _logger;

    public RevenueTimelineTool(ProjectAnalyticsService projects, AuditLogger audit, ILogger<RevenueTimelineTool> logger)
    {
        _projects = projects;
        _audit = audit;
        _logger = logger;
    }

    [McpServerTool(Name = "get_revenue_timeline")]
    [Description(
        "Get KOR-canonical firmwide revenue timeline by period (yyyymm). Aggregates the per-WBS1 timeline " +
        "from ProjectAnalyticsService.LoadRevenueTimelineSync into a single firmwide series. " +
        "Each period is the invoices of client jobs (LedgerAR, the five billing accounts), CAD-equivalent. There is no earned " +
        "revenue at KOR. The current month is marked complete = false: leave it out of comparisons. Use this for month-by-month " +
        "billing trend or recent-vs-historical comparisons. Per-project timeline is on get_project_detail.")]
    public async Task<string> GetRevenueTimelineAsync(
        [Description("Maximum number of periods to return, most recent first. Default 24, max 60.")] int? maxPeriods,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        string? errorMessage = null;
        var n = Math.Clamp(maxPeriods ?? 24, 1, 60);
        try
        {
            // The project rows carry each job's org, so a USA job's months are in CAD like every other firmwide figure.
            var rowsTask = Task.Run(() => _projects.LoadProjectRowsAndRatesSync(cancellationToken), cancellationToken);
            var timeline = await Task.Run(() => _projects.LoadRevenueTimelineSync(cancellationToken), cancellationToken).ConfigureAwait(false);
            var read = await rowsTask.ConfigureAwait(false);
            var projectRows = read.Rows;
            _projects.AttachRevenueTimelines(projectRows, timeline, read.Rates);

            sw.Stop();
            return Answer(projectRows, n, DateTime.Today, (int)sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            errorMessage = "Query cancelled.";
            return ToolErrorEnvelope.Cancelled("get_revenue_timeline", (int)sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            errorMessage = $"{ex.GetType().Name}: {ex.Message}";
            _logger.LogWarning(ex, "get_revenue_timeline failed.");
            return ToolErrorEnvelope.FromException("get_revenue_timeline", ex, (int)sw.ElapsedMilliseconds);
        }
        finally
        {
            _ = _audit.WriteAsync(new AuditEntry(
                UserUpn: null,
                ClientApp: null,
                ToolName: "get_revenue_timeline",
                InputJson: $"{{\"maxPeriods\":{n}}}",
                ResultStatus: errorMessage == null ? "Ok" : "Error",
                DurationMs: (int)sw.ElapsedMilliseconds,
                ErrorMessage: errorMessage), CancellationToken.None);
        }
    }

    /// <summary>The answer for the jobs given, their invoice months attached (its own method so a test can read what is sent).</summary>
    public static string Answer(IReadOnlyList<HistoricalProjectRow> projectRows, int n, DateTime today, int durationMs)
    {
        var lastComplete = PrSummaryPeriod.LastComplete(today).ToString(System.Globalization.CultureInfo.InvariantCulture);

        var firmwide = ProjectAnalyticsService.ClientBillingByPeriod(projectRows)
            .Select(p => new
            {
                period = PeriodRevenue.IsOpeningPeriod(p.Period) ? PeriodRevenue.OpeningPeriodLabel : p.Period,   // row 10571, item 5: Deltek's period 0 is no month
                billed = p.Billed,
                projectCount = p.Projects,
                complete = PeriodRevenue.IsOpeningPeriod(p.Period) ? (bool?)null : string.CompareOrdinal(p.Period, lastComplete) <= 0,   // 1-7: period 0 is no month, so neither
            })
            .ToList();

        var payload = new
        {
            periodCount = firmwide.Count,
            rows = firmwide.Take(n),
            methodology =
                "Canonical KOR firmwide revenue timeline aggregated from " +
                "ProjectAnalyticsService.LoadRevenueTimelineSync. Source: LedgerAR invoices (accounts 4001, 4003, 4210, 4220 and 4240) of " +
                "client jobs by WBS1 + Period (intercompany, staff, partner and overhead jobs are left out), USA jobs converted to CAD, each month at the average US dollar rate of its own year. It is billing, not earned revenue: KOR has no earned figure. Periods are yyyymm strings; sort descending = most recent first. " +
                "A period named \"" + PeriodRevenue.OpeningPeriodLabel + "\" is Deltek's period 0: invoices carried in when the ledger began, which belong to no month. On a US dollar job, " + Kor.Operations.Financials.FxRates.NoYearWhy + ". " +
                "The same rule as the per-project timeline returned by get_project_detail.",
            durationMs = durationMs,
        };
        return JsonSerializer.Serialize(payload);
    }
}
