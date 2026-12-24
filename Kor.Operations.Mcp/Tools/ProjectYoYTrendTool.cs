#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Kor.Operations.Mcp.Audit;
using Kor.Operations.PMTools;
using ModelContextProtocol.Server;

namespace Kor.Operations.Mcp.Tools;

/// <summary>
/// Portfolio year-over-year trend. Wraps ProjectAnalyticsService rows +
/// YearTrendService aggregation (same source as the WPF Historical
/// Analytics YoY Trend tab).
/// </summary>
[McpServerToolType]
public sealed class ProjectYoYTrendTool
{
    private readonly ProjectAnalyticsService _projects;
    private readonly AuditLogger _audit;
    private readonly ILogger<ProjectYoYTrendTool> _logger;

    public ProjectYoYTrendTool(ProjectAnalyticsService projects, AuditLogger audit, ILogger<ProjectYoYTrendTool> logger)
    {
        _projects = projects;
        _audit = audit;
        _logger = logger;
    }

    [McpServerTool(Name = "get_project_yoy_trend")]
    [Description(
        "Get KOR-canonical year-over-year portfolio aggregates grouped by project OpenYear. Wraps " +
        "ProjectAnalyticsService rows + YearTrendService aggregation (same source as the WPF Historical " +
        "Analytics YoY Trend tab). Returns Fee, AvgFee, AvgFeePerHr, AvgNetFeePerHr, WeightedEngPct, " +
        "WeightedBillablePct, AvgSubPct, WeightedOverheadRatio, TotalArOutstanding, ActiveFeePct and inProgress per year. " +
        "Firmwide billable% by year is not surfaced (would require FirmUtilizationStats which the MCP layer " +
        "does not currently load). Use this for portfolio direction, year-over-year revenue, productivity " +
        "drift, and similar firm-trend questions.")]
    public async Task<string> GetProjectYoYTrendAsync(
        [Description("Maximum number of years to return, most recent first. Default 10, max 20.")] int? maxYears,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        string? errorMessage = null;
        var n = Math.Clamp(maxYears ?? 10, 1, 20);
        try
        {
            var projectRows = await Task.Run(() => _projects.LoadProjectRowsSync(cancellationToken), cancellationToken).ConfigureAwait(false);
            // C6 (round 3): the first year Deltek holds opening dates for is part of a year; the answer says so.
            var years = YearTrendService.Build(projectRows, firmUtilization: null, YearTrendService.OpenDateCoverage(projectRows).Begin);

            var payload = new
            {
                yearCount = years.Count,
                openDateCoverage = YearTrendService.OpenDateCoverageNote(projectRows),
                rows = years.Take(n).Select(r => new
                {
                    year = r.Year,
                    monthsCovered = r.MonthsCovered,
                    partYear = r.IsPartYear,
                    projectCount = r.ProjectCount,
                    totalFee = r.TotalFee,
                    avgFee = r.AvgFee,
                    avgFeePerHr = r.UnratedJobs == r.ProjectCount ? (double?)null : r.AvgFeePerHr,
                    avgNetFeePerHr = r.UnratedJobs == r.ProjectCount ? (double?)null : r.AvgNetFeePerHr,
                    unratedJobs = r.UnratedJobs,
                    weightedEngPct = r.WeightedEngPct,
                    weightedBillablePct = r.WeightedBillablePct,
                    avgSubPct = r.AvgSubPct,
                    weightedOverheadRatio = r.WeightedOverheadRatio,
                    totalArOutstanding = r.TotalArOutstanding,
                    activeFeePct = r.TotalFee > 0 ? r.ActiveFeePct : (double?)null,   // 3-20: a share of no fee is null, a dash on the screen
                    inProgress = r.IsInProgress,
                }),
                // Row 10652: what the supplier cost and receivables figures assume that accounting has not confirmed.
                assumptionsNotConfirmed = new[] { Kor.Operations.Financials.FinancialCaveats.AssumeSupplierCostOnJobs, Kor.Operations.Financials.FinancialCaveats.AssumeLedgerOnlyInvoicesNotOwed },
                methodology =
                    "Canonical KOR YoY aggregation per YearTrendService. Groups projects by OpenYear. " +
                    "Deltek holds an opening date only from a first month (`openDateCoverage` names it and counts the jobs with none, which are in no row): " +
                    "a row with `partYear` true covers only `monthsCovered` months (0 = a year before the dates begin: the row is a stray dated job or two, not that year), so never compare its counts or totals with a full year, and say so whenever you quote it. " +
                    "TotalFee = sum over jobs of Fee + HourlyRevenue, or billed to date when higher, per year. AvgFeePerHr = TotalFee / (EngHrs + DraftHrs) over the year's rated jobs: " + HistoricalProjectRow.RateRule + " unratedJobs counts them per year; null = every job of the year is left out. " +
                    "AvgNetFeePerHr deducts SubCost before dividing. WeightedEngPct, WeightedBillablePct, " +
                    "AvgSubPct, and WeightedOverheadRatio are hours- or fee-weighted not row-averaged. " +
                    "ActiveFeePct = share of the year's fee on jobs still active (status A), null for a year with no fee; inProgress = ActiveFeePct > 0.5: " +
                    "that year's AvgFeePerHr is fee over hours logged SO FAR and will fall as its jobs' hours land - do not " +
                    "compare it with settled years as a rate. Same definitions as the WPF YoY Trend tab.",
                durationMs = (int)sw.ElapsedMilliseconds,
            };
            sw.Stop();
            return JsonSerializer.Serialize(payload);
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            errorMessage = "Query cancelled.";
            return ToolErrorEnvelope.Cancelled("get_project_yoy_trend", (int)sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            errorMessage = $"{ex.GetType().Name}: {ex.Message}";
            _logger.LogWarning(ex, "get_project_yoy_trend failed.");
            return ToolErrorEnvelope.FromException("get_project_yoy_trend", ex, (int)sw.ElapsedMilliseconds);
        }
        finally
        {
            _ = _audit.WriteAsync(new AuditEntry(
                UserUpn: null,
                ClientApp: null,
                ToolName: "get_project_yoy_trend",
                InputJson: $"{{\"maxYears\":{n}}}",
                ResultStatus: errorMessage == null ? "Ok" : "Error",
                DurationMs: (int)sw.ElapsedMilliseconds,
                ErrorMessage: errorMessage), CancellationToken.None);
        }
    }

}
