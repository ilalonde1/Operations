#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Kor.Operations.Mcp.Audit;
using Kor.Operations.Mcp.Options;
using Kor.Operations.PMTools;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;

namespace Kor.Operations.Mcp.Tools;

/// <summary>
/// Structured KOR-canonical employee grade (each person against the typical of their role, no ranking). Wraps Business
/// Historical Analytics services + EmployeePerformanceService, so rows and
/// scores match the WPF Historical Analytics Performance Summary view.
/// </summary>
[McpServerToolType]
public sealed class EmployeePerformanceTool
{
    private readonly ProjectAnalyticsService _projects;
    private readonly EmployeeAnalyticsService _employees;
    private readonly IOptions<McpOptions> _options;
    private readonly AuditLogger _audit;
    private readonly ILogger<EmployeePerformanceTool> _logger;

    public EmployeePerformanceTool(
        ProjectAnalyticsService projects,
        EmployeeAnalyticsService employees,
        IOptions<McpOptions> options,
        AuditLogger audit,
        ILogger<EmployeePerformanceTool> logger)
    {
        _projects = projects;
        _employees = employees;
        _options = options;
        _audit = audit;
        _logger = logger;
    }

    /// <summary>The MCP login on the KorTransmittals database (the same server), for the approved-ID list; it needs SELECT on
    /// that one table (KorTransmittals migration 016). Empty when the server has no SQL connection.</summary>
    public static string KorTransmittalsConnection(string mcpConnection)
        => string.IsNullOrWhiteSpace(mcpConnection) ? ""
            : new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(mcpConnection) { InitialCatalog = "KorTransmittals" }.ConnectionString;

    [McpServerTool(Name = "get_employee_performance")]
    [Description(
        "Get KOR-canonical per-employee OWN WORK grade from Historical Analytics (each person against the typical of their own role; no ranking). It is not the JOBS MANAGED grade of get_pm_performance / get_dm_performance, and one person can have both: name which one you give. Wraps " +
        "ProjectAnalyticsService + EmployeeAnalyticsService + EmployeePerformanceService (same row construction and scoring " +
        "as the WPF Performance Summary view). ProductivityScore = 75 + 0.8*(BillableRateScore-100) + 1.2*(EfficiencyScore-100), 0-100; 75 = the typical (median) graded person of the same role (Engineering/Drafting). " +
        "BillableRateScore = billable % of available hours (project hours plus BD/marketing 99999-10/-01 at bdCreditWeight of a project hour (given in each row), so totalBillableHrs includes bdCreditWeight x bdHrs; leave out; last 24 months) vs the role's typical x100; EfficiencyScore = ValueIndex (the person's own effect on billed $/hr vs the typical for the job's fee size, teammates held constant by ridge regression) vs the role's typical x100. " + EmployeePerformanceService.PeriodRule + " Band and an 80% score range; Reasoning = plain-language why. Partners are graded like everyone (Engineering or Drafting by their hours); under 500 production hours: HasGrade false. Project health shown, not graded. Use this for employee performance, grades and their reasoning, fee-per-hour, peer comparison, " +
        "consistency and project health. approvedEarlierIds says whether earlier Deltek IDs were combined; if it says the list could not be read, say so with the grades. Compare people only within a role.")]
    public async Task<string> GetEmployeePerformanceAsync(
        [Description("How many employee rows to return. Default 10, max 50.")] int? topN,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        string? errorMessage = null;
        var n = Math.Clamp(topN ?? 10, 1, 50);
        try
        {
            // D29: the same approved earlier-ID list as the app, so a person with two Deltek IDs gets one grade here too.
            var links = await EmployeeIdentityLinkStore.LoadOrExplainAsync(KorTransmittalsConnection(_options.Value.SqlConnectionString),
                ex => _logger.LogWarning(ex, "Approved employee ID links did not load."), cancellationToken).ConfigureAwait(false);
            var projectTask = Task.Run(() => _projects.LoadProjectRowsSync(cancellationToken), cancellationToken);
            var hoursTask = Task.Run(() => _employees.LoadEmployeeProjectHoursSync(links.Links, cancellationToken), cancellationToken);
            var quarterlyTask = Task.Run(() => _employees.LoadQuarterlyEmployeeHoursSync(cancellationToken), cancellationToken);
            await Task.WhenAll(projectTask, hoursTask, quarterlyTask).ConfigureAwait(false);

            var excluded = _options.Value.EmployeeSummaryExcludedIds;
            var rows = EmployeePerformanceService.Build(projectTask.Result, hoursTask.Result, quarterlyTask.Result, excluded, out var leftOut);
            var noStatus = EmployeeAnalyticsService.PeopleWithNoStatus(hoursTask.Result.Where(h => !excluded.Contains(h.EmployeeId)));
            // Billable-time trend, shown not scored, the same EmployeeTrend as the WPF Performance Summary (Ian 20 Dec #157085).
            var trendBand = EmployeeTrend.Apply(rows, quarterlyTask.Result);

            sw.Stop();
            return Answer(rows, links.Status, trendBand, n, excluded.Count, leftOut, (int)sw.ElapsedMilliseconds, noStatus);
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            errorMessage = "Query cancelled.";
            return ToolErrorEnvelope.Cancelled("get_employee_performance", (int)sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            errorMessage = $"{ex.GetType().Name}: {ex.Message}";
            _logger.LogWarning(ex, "get_employee_performance failed.");
            return ToolErrorEnvelope.FromException("get_employee_performance", ex, (int)sw.ElapsedMilliseconds);
        }
        finally
        {
            _ = _audit.WriteAsync(new AuditEntry(
                UserUpn: null,
                ClientApp: null,
                ToolName: "get_employee_performance",
                InputJson: $"{{\"topN\":{n}}}",
                ResultStatus: errorMessage == null ? "Ok" : "Error",
                DurationMs: (int)sw.ElapsedMilliseconds,
                ErrorMessage: errorMessage), CancellationToken.None);
        }
    }

    /// <summary>The answer for built rows (its own method so a test can read what is sent).</summary>
    /// <param name="excludedIds">How many Deltek IDs are on the left-out list this server was given.</param>
    /// <param name="leftOut">How many people that list left out of these rows.</param>
    /// <param name="noStatus">3-4a: how many people with time in the period have no employment status in Deltek.</param>
    public static string Answer(IReadOnlyList<EmployeeSummaryRow> rows, string approvedEarlierIds, double? trendBand, int n, int excludedIds, int leftOut, int durationMs, int noStatus = 0)
    {
        var payload = new
        {
            employeeCount = rows.Count,
            approvedEarlierIds, // whether a person's earlier Deltek ID is counted with the current one
            // 3-4c (third review, 23 Dec): the list is this server's setting; the app has its own copy.
            leftOutList = new { ids = excludedIds, peopleLeftOut = leftOut, note = "These people are in no row and in no typical figure. The app leaves out the IDs of its own list; when the two lists differ, so do the grades." },
            notGradedNoStatus = EmployeeAnalyticsService.NoStatusNote(noStatus),
            rows = rows
                // 3-24a (third review, 23 Dec): by score, each with its role. By role name first, "top 1" was the best of the role first in the alphabet.
                .OrderBy(r => r.HasGrade ? 0 : 1).ThenByDescending(r => r.ProductivityScore).ThenBy(r => r.EmployeeId, StringComparer.OrdinalIgnoreCase)
                .Take(n)
                .Select(r => new
                {
                    employeeName = r.EmployeeName,
                    employeeId = r.EmployeeId,
                    projectCount = r.ProjectCount,
                    totalEngHrs = r.TotalEngHrs,
                    totalDraftHrs = r.TotalDraftHrs,
                    totalBillableHrs = r.TotalBillableHrs, // includes bdHrs at BdCreditWeight
                    nonBillableHrs = r.NonBillableHrs,
                    bdHrs = r.BdHrs,
                    totalAllHrs = r.TotalAllHrs,
                    attributedFee = r.AttributedFee,
                    feePerHr = r.RatedProductionHrs > 0 ? r.FeePerHr : (double?)null, // attributedFee / ratedProductionHrs
                    ratedProductionHrs = r.RatedProductionHrs,
                    unratedProductionHrs = r.UnratedProductionHrs,
                    primaryRole = r.PrimaryRole,
                    primaryConstructionType = r.PrimaryConstructionType,
                    billablePct = r.TotalAllHrs > 0 ? r.BillablePct : (double?)null,
                    hireDate = r.HireDate?.ToString("yyyy-MM-dd"),
                    tenureYears = r.TenureYears,
                    // 3-24b: no grade, no score: it was sent as 0, which reads as the worst one.
                    billableRateScore = r.HasGrade ? r.BillableRateScore : (double?)null,
                    efficiencyScore = r.HasGrade ? r.EfficiencyScore : (double?)null,
                    projectHealthScore = r.ProjectHealthScore,
                    productivityScore = r.HasGrade ? r.ProductivityScore : (double?)null,
                    productivityGrade = r.ProductivityGrade,
                    hasGrade = r.HasGrade,
                    noGradeReason = r.NoGradeReason,
                    band = r.Band,
                    scoreLow = r.HasGrade ? r.ScoreLow : (double?)null,
                    scoreHigh = r.HasGrade ? r.ScoreHigh : (double?)null,
                    valueIndex = r.ValueProjects > 0 ? r.ValueIndex : (double?)null, // null = nothing to measure it on
                    synopsis = r.Synopsis,
                    reasoning = r.Reasoning,
                    actions = r.Actions,
                    bdCreditWeight = EmployeePerformanceService.BdCreditWeight,
                    gradeRole = r.GradeRole,
                    roleGroupSize = r.RoleGroupSize,
                    careerProductionHrs = r.CareerProductionHrs,
                    careerFeePerHr = r.CareerRatedHrs > 0 ? r.CareerFeePerHr : (double?)null,
                    peerGroupMedianFeePerHr = r.PeerGroupMedianFeePerHr,
                    vsPeerPct = r.VsPeerPct,
                    peerCount = r.PeerCount,
                    billableTrend = r.BillableTrend,
                    billableEarlierVsTypical = r.BillableEarlierVsTypical,
                    billableRecentVsTypical = r.BillableRecentVsTypical,
                }),
            trendNoiseBand = trendBand,
            methodology =
                "Canonical KOR employee performance per EmployeePerformanceService. Builds employee rows from project-level historical analytics " +
                "and employee tkDetail hours, then scores ProductivityScore = 75 + 0.8*(BillableRateScore-100) + 1.2*(EfficiencyScore-100) against the typical graded person of the same role, partners included (under 500 production hours: HasGrade false). " +
                "BillableRateScore = billable % of available hours (project hours plus BD/marketing 99999-10/-01 at bdCreditWeight of a project hour (given in each row), so totalBillableHrs includes bdCreditWeight x bdHrs; leave out; last 24 months) / role typical x100; EfficiencyScore = ValueIndex (ContributionModel: own effect, teammates held constant) / role typical x100. " + EmployeePerformanceService.PeriodRule + " " +
                "ProjectHealthScore (shown, not in the score) = % of hours on projects not over budget. " + EmployeePerformanceService.ProjectHealthRule + " " +
                "feePerHr = attributedFee / ratedProductionHrs, the production hours on jobs that have a rate; unratedProductionHrs are on jobs that have none (labour before 1 January 2019). Rows are the highest scores first, whatever the role, people without a grade last with null scores. " +
                "Peer comparison uses the same PrimaryConstructionType peer group and VsPeerPct = FeePerHr / peer median * 100 when at least 2 peers exist. " +
                "billableTrend (shown, NOT part of the score): billable % on the last 4 quarters vs the 4 before, each as points of the role's typical (100); " +
                "Improving/Slipping only when the change exceeds trendNoiseBand (80th percentile of odd-vs-even-quarter gaps), else Steady; empty = not a year of data on each side. " +
                "No value trend and no per-job consistency figure exist: both failed the stability test (value trend reads low while recent jobs are still being billed).",
            durationMs = durationMs,
        };
        return JsonSerializer.Serialize(payload);
    }
}
