#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Kor.Operations.Mcp.Audit;
using Kor.Operations.PMTools;
using ModelContextProtocol.Server;

namespace Kor.Operations.Mcp.Tools;

/// <summary>
/// Structured KOR-canonical PM performance ranking. Wraps the Business
/// Historical Analytics project loader + PmPerformanceService, so rows and
/// scores match the WPF Historical Analytics PM tab by construction.
/// </summary>
[McpServerToolType]
public sealed class PmPerformanceTool
{
    private readonly ProjectAnalyticsService _projects;
    private readonly AuditLogger _audit;
    private readonly ILogger<PmPerformanceTool> _logger;

    public PmPerformanceTool(ProjectAnalyticsService projects, AuditLogger audit, ILogger<PmPerformanceTool> logger)
    {
        _projects = projects;
        _audit = audit;
        _logger = logger;
    }

    [McpServerTool(Name = "get_pm_performance")]
    [Description(
        "Get KOR-canonical per-PM performance ranking from Historical Analytics. Wraps " +
        "ProjectAnalyticsService + PmPerformanceService (same row construction and scoring as the WPF PM tab). " +
        "This is the JOBS MANAGED grade (the jobs the person manages, whoever did the work); it is not the OWN WORK grade of get_employee_performance, and one person can have both: name which one you give. " +
        "PerformanceScore = DeliveryHealthScore*0.30 + EstimationAccuracyScore*0.30 + " +
        "RevenueEfficiencyScore*0.20 + ArManagementScore*0.20. Use this for PM ranking, PM performance, " +
        "delivery health, estimation accuracy, PM revenue efficiency, AR management, and who is the top PM.")]
    public async Task<string> GetPmPerformanceAsync(
        [Description("How many PM rows to return. Default 10, max 50.")] int? topN,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        string? errorMessage = null;
        var n = Math.Clamp(topN ?? 10, 1, 50);
        try
        {
            var projectsTask = Task.Run(() => _projects.LoadProjectRowsSync(cancellationToken), cancellationToken);
            var timelineTask = Task.Run(() => _projects.LoadRevenueTimelineSync(cancellationToken), cancellationToken);
            await Task.WhenAll(projectsTask, timelineTask).ConfigureAwait(false);
            // The jobs the screen ranks by default (hours and a fee), so the scores are the screen's.
            var projectRows = projectsTask.Result.Where(r => r.HasHoursAndFee).ToList();
            _projects.AttachRevenueTimelines(projectRows, timelineTask.Result);   // months to first bill, % billed within 6 months
            var rows = PmPerformanceService.Build(projectRows);

            var payload = new
            {
                groupCount = rows.Count(r => r.IsNamed),
                // Jobs with no PM in Deltek: in the totals, in no one's score or rank; null when every job has one.
                noManagerNamed = rows.Where(r => !r.IsNamed).Select(r => new
                {
                    projectCount = r.ProjectCount,
                    totalFee = r.TotalFee,
                    totalFeeBilledWithUnposted = r.TotalFeeBilledWithUnposted,
                    totalEngHrs = r.TotalEngHrs,
                    totalDraftHrs = r.TotalDraftHrs,
                }).FirstOrDefault(),
                rows = rows
                    .Where(r => r.IsNamed)
                    .OrderByDescending(r => r.PerformanceScore)
                    .Take(n)
                    .Select(r => new
                    {
                        pm = r.Pm,
                        projectCount = r.ProjectCount,
                        totalFee = r.TotalFee,
                        totalFeeBilled = r.TotalFeeBilled, // invoices in months Deltek has posted
                        totalFeeBilledWithUnposted = r.TotalFeeBilledWithUnposted,
                        totalEngHrs = r.TotalEngHrs,
                        totalDraftHrs = r.TotalDraftHrs,
                        totalSubCost = r.TotalSubCost,
                        avgEngDelta = r.AvgEngDelta,
                        avgDraftDelta = r.AvgDraftDelta,
                        meanAbsEngError = r.MeanAbsEngError,
                        engErrorPct = r.EngErrorPct,
                        draftErrorPct = r.DraftErrorPct,
                        billedPerHr = r.BilledPerHr,
                        avgFeePerHr = r.AvgFeePerHr,
                        unratedJobs = r.UnratedJobs,
                        estimatedEngJobs = r.EstimatedEngJobs,
                        meanAbsDraftError = r.MeanAbsDraftError,
                        estimatedDraftJobs = r.EstimatedDraftJobs,
                        deliveryHealthScore = r.DeliveryHealthScore,
                        estimationAccuracyScore = r.EstimationAccuracyScore,
                        revenueEfficiencyScore = r.RevenueEfficiencyScore,
                        arManagementScore = r.ArManagementScore,
                        performanceScore = r.PerformanceScore,
                        performanceGrade = r.PerformanceGrade,
                        uniqueClients = r.UniqueClients,
                        repeatClients = r.RepeatClients,
                        avgMonthsToFirstBill = r.AvgMonthsToFirstBill,
                        pctBilledWithin6Months = r.PctBilledWithin6Months,
                    }),
                // Row 10652: what totalSubCost assumes that accounting has not confirmed.
                assumptionsNotConfirmed = new[] { Kor.Operations.Financials.FinancialCaveats.AssumeSupplierCostOnJobs },
                methodology =
                    "Canonical KOR PM performance per PmPerformanceService. Groups by PM the projects the Analytics screen shows by default (production hours and a fee); " +
                    "totalFeeBilledWithUnposted = every invoice of the jobs, LedgerAR (the screen's Billed column); totalFeeBilled = the part in months Deltek has posted; " +
                    "avgMonthsToFirstBill null = no project has a first bill; noManagerNamed = the jobs with none in Deltek, not scored; " +
                    "then scores with PerformanceScore = DeliveryHealthScore*0.30 + EstimationAccuracyScore*0.30 + " +
                    "RevenueEfficiencyScore*0.20 + ArManagementScore*0.20, each part held within 0-100. PMs are scored on " +
                    "ENGINEERING hours: DeliveryHealthScore = % of projects with an engineering budget whose engineering hours are within " +
                    $"it times the over-budget factor {Kor.Operations.Financials.AnalyticsThresholds.OverBudgetFactor.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} " +
                    "(no budgeted job = 50); EstimationAccuracyScore = inverted percentile of engErrorPct, the total absolute " +
                    "engineering error |estimate - actual| divided by the total estimated engineering hours, over estimatedEngJobs CLOSED jobs (0 = best; no closed job with an estimate = not ranked, 50; meanAbsEngError, the same error in hours a job, is shown, not ranked); " +
                    "avgEngDelta is the signed mean, shown, not ranked; RevenueEfficiencyScore = " +
                    "percentile of billedPerHr (invoices to date / production hours; avgFeePerHr is shown, not ranked; both leave out the unratedJobs, which had labour before 1 January 2019, because their hours from before that date are not in Deltek; those jobs are also left out of DeliveryHealthScore and EstimationAccuracyScore, for the same reason; they stay in every total and in ArManagementScore; a manager with nothing billed is not ranked and keeps 50); ArManagementScore = 100*(1 - debit over 90 days old, from the invoice date / open debit) over invoices, " +
                    "each netted first and counted only when owed, so a credit never offsets a debt; 100 when nothing is owed.",
                durationMs = (int)sw.ElapsedMilliseconds,
            };
            sw.Stop();
            return JsonSerializer.Serialize(payload);
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            errorMessage = "Query cancelled.";
            return ToolErrorEnvelope.Cancelled("get_pm_performance", (int)sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            errorMessage = $"{ex.GetType().Name}: {ex.Message}";
            _logger.LogWarning(ex, "get_pm_performance failed.");
            return ToolErrorEnvelope.FromException("get_pm_performance", ex, (int)sw.ElapsedMilliseconds);
        }
        finally
        {
            _ = _audit.WriteAsync(new AuditEntry(
                UserUpn: null,
                ClientApp: null,
                ToolName: "get_pm_performance",
                InputJson: $"{{\"topN\":{n}}}",
                ResultStatus: errorMessage == null ? "Ok" : "Error",
                DurationMs: (int)sw.ElapsedMilliseconds,
                ErrorMessage: errorMessage), CancellationToken.None);
        }
    }

}
