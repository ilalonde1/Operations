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
        "as the WPF Performance Summary view). ProductivityScore = 75 + 0.4*(BillableRateScore-100) + 0.6*(EfficiencyScore-100), 0-100; 75 = the typical (median) graded person of the same role (Engineering/Drafting). " +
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
            var rows = EmployeePerformanceService.Build(projectTask.Result, hoursTask.Result, excluded);
            // Billable-time trend, shown not scored, the same EmployeeTrend as the WPF Performance Summary (Ian 20 Dec #157085).
            var trendBand = EmployeeTrend.Apply(rows, quarterlyTask.Result);

            var payload = new
            {
                employeeCount = rows.Count,
                approvedEarlierIds = links.Status, // whether a person's earlier Deltek ID is counted with the current one
                rows = rows
                    .OrderBy(r => r.HasGrade ? 0 : 1).ThenBy(r => r.GradeRole).ThenByDescending(r => r.ProductivityScore)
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
                        feePerHr = r.FeePerHr,
                        primaryRole = r.PrimaryRole,
                        primaryConstructionType = r.PrimaryConstructionType,
                        billablePct = r.BillablePct,
                        hireDate = r.HireDate?.ToString("yyyy-MM-dd"),
                        tenureYears = r.TenureYears,
                        billableRateScore = r.BillableRateScore,
                        efficiencyScore = r.EfficiencyScore,
                        projectHealthScore = r.ProjectHealthScore,
                        productivityScore = r.ProductivityScore,
                        productivityGrade = r.ProductivityGrade,
                        hasGrade = r.HasGrade,
                        noGradeReason = r.NoGradeReason,
                        band = r.Band,
                        scoreLow = r.ScoreLow,
                        scoreHigh = r.ScoreHigh,
                        valueIndex = r.ValueProjects > 0 ? r.ValueIndex : (double?)null, // null = nothing to measure it on
                        synopsis = r.Synopsis,
                        reasoning = r.Reasoning,
                        actions = r.Actions,
                        bdCreditWeight = EmployeePerformanceService.BdCreditWeight,
                        gradeRole = r.GradeRole,
                        roleGroupSize = r.RoleGroupSize,
                        careerProductionHrs = r.CareerProductionHrs,
                        careerFeePerHr = r.CareerFeePerHr,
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
                    "and employee tkDetail hours, then scores ProductivityScore = 75 + 0.4*(BillableRateScore-100) + 0.6*(EfficiencyScore-100) against the typical graded person of the same role, partners included (under 500 production hours: HasGrade false). " +
                    "BillableRateScore = billable % of available hours (project hours plus BD/marketing 99999-10/-01 at bdCreditWeight of a project hour (given in each row), so totalBillableHrs includes bdCreditWeight x bdHrs; leave out; last 24 months) / role typical x100; EfficiencyScore = ValueIndex (ContributionModel: own effect, teammates held constant) / role typical x100. " + EmployeePerformanceService.PeriodRule + " " +
                    "ProjectHealthScore = % of hours on projects not over budget. " +
                    "Peer comparison uses the same PrimaryConstructionType peer group and VsPeerPct = FeePerHr / peer median * 100 when at least 2 peers exist. " +
                    "billableTrend (shown, NOT part of the score): billable % on the last 4 quarters vs the 4 before, each as points of the role's typical (100); " +
                    "Improving/Slipping only when the change exceeds trendNoiseBand (80th percentile of odd-vs-even-quarter gaps), else Steady; empty = not a year of data on each side. " +
                    "No value trend and no per-job consistency figure exist: both failed the stability test (value trend reads low while recent jobs are still being billed).",
                durationMs = (int)sw.ElapsedMilliseconds,
            };
            sw.Stop();
            return JsonSerializer.Serialize(payload);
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

}
