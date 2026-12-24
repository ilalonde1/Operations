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
/// The Overview's At Risk and Critical jobs: the same jobs (active) and the same rule (DeliveryGapRule). Round 2,
/// accountant, A7: it listed 262 jobs over 1.35 x their engineering budget, 201 of them not active.
/// </summary>
[McpServerToolType]
public sealed class AtRiskProjectsTool
{
    private readonly ProjectAnalyticsService _projects;
    private readonly AuditLogger _audit;
    private readonly ILogger<AtRiskProjectsTool> _logger;

    public AtRiskProjectsTool(ProjectAnalyticsService projects, AuditLogger audit, ILogger<AtRiskProjectsTool> logger)
    {
        _projects = projects;
        _audit = audit;
        _logger = logger;
    }

    /// <summary>Row 10571, item 8: which hours budget the rating rests on. This server builds ProjectAnalyticsService with no
    /// similar-jobs estimator (Program.cs), so the budget is the fee formula whatever the Overview's budget switch is set to: with
    /// the Overview on budgets from similar jobs the tool's counts were called "the Overview's" and could differ from them.</summary>
    internal const string BudgetBasis =
        "Hours budgets are the fee formula (Target Rate), the Overview's default. If the Overview is switched to budgets from similar jobs, " +
        "its Critical and At Risk counts can differ from these.";

    [McpServerTool(Name = "get_at_risk_projects")]
    [Description(
        "Get the ACTIVE projects the Financials Overview rates Critical or At Risk, by its rule: on an active job " +
        "with an hours budget, gap = hours used % (engineering + drafting hours / budget hours) minus fee billed % " +
        "(invoices / total fee); Critical above 0.50, At Risk above 0.15. A job with no hours budget is not rated. " +
        "Closed jobs are not listed. overBudgetCount is a different figure, the active jobs whose engineering hours " +
        "are over 1.35 x their engineering budget (the rule inside DeliveryHealthScore); never call it the at-risk count. " +
        "The hours budget here is always the fee formula (the Overview's default, Target Rate); if someone has switched the " +
        "Overview to budgets from similar jobs, its counts can differ from these (budgetBasis says so). " +
        "Use this for at-risk / critical / hot list questions.")]
    public async Task<string> GetAtRiskProjectsAsync(
        [Description("How many rows to return, widest gap first. Default 25, max 100.")] int? topN,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        string? errorMessage = null;
        var n = Math.Clamp(topN ?? 25, 1, 100);
        try
        {
            var rows = await Task.Run(() => _projects.LoadProjectRowsSync(cancellationToken), cancellationToken).ConfigureAwait(false);

            sw.Stop();
            return Answer(rows, n, (int)sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            errorMessage = "Query cancelled.";
            return ToolErrorEnvelope.Cancelled("get_at_risk_projects", (int)sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            errorMessage = $"{ex.GetType().Name}: {ex.Message}";
            _logger.LogWarning(ex, "get_at_risk_projects failed.");
            return ToolErrorEnvelope.FromException("get_at_risk_projects", ex, (int)sw.ElapsedMilliseconds);
        }
        finally
        {
            _ = _audit.WriteAsync(new AuditEntry(
                UserUpn: null,
                ClientApp: null,
                ToolName: "get_at_risk_projects",
                InputJson: $"{{\"topN\":{n}}}",
                ResultStatus: errorMessage == null ? "Ok" : "Error",
                DurationMs: (int)sw.ElapsedMilliseconds,
                ErrorMessage: errorMessage), CancellationToken.None);
        }
    }

    /// <summary>The answer for the jobs given (its own method so a test can read what is sent).</summary>
    public static string Answer(IReadOnlyList<HistoricalProjectRow> rows, int n, int durationMs)
    {
        var threshold = AnalyticsThresholds.OverBudgetFactor;
        var active = rows.Where(r => ProjectStatus.IsActive(r.Status)).ToList();
        var rated = DeliveryGapRule.AtRiskOrCritical(rows);
        var payload = new
        {
            scope = "active jobs in Deltek, the Overview's All active",
            budgetBasis = BudgetBasis,
            activeProjects = active.Count,
            criticalCount = rated.Count(x => x.Level == DeliveryGapRule.Critical),
            atRiskCount = rated.Count(x => x.Level == DeliveryGapRule.AtRisk),
            notRatedNoBudget = active.Count(r => r.EstEngBudget + r.EstDraftBudget <= 0),
            criticalGapAbove = AnalyticsThresholds.DeliveryCriticalGapThreshold,
            atRiskGapAbove = AnalyticsThresholds.DeliveryGapThreshold,
            overBudgetCount = active.Count(r => r.EstEngBudget > 0 && r.EngHrs > r.EstEngBudget * threshold),
            overBudgetFactor = threshold,
            rows = rated.Take(n).Select(x => new
            {
                wbs1 = x.Row.Wbs1,
                name = x.Row.Name,
                level = x.Level,
                gap = x.Gap,
                hoursUsedPct = x.HoursUsedPct,
                feeBilledPct = x.FeeBilledPct,
                pm = x.Row.Pm,
                draftingManager = x.Row.DraftingManager,
                clientId = x.Row.ClientId,
                phase = x.Row.Phase,
                status = x.Row.Status,
                totalFee = x.Row.TotalFee,
                feeBilled = x.Row.FeeBilledWithUnposted,
                engHrs = x.Row.EngHrs,
                draftHrs = x.Row.DraftHrs,
                estEngBudget = x.Row.EstEngBudget,
                estDraftBudget = x.Row.EstDraftBudget,
                ar90Plus = x.Row.Ar90Plus,
                marginPct = x.Row.MarginPct,
            }),
            // Row 10652: what marginPct assumes that accounting has not confirmed.
            // 1-44a (third review, 23 Dec): and what ar90Plus assumes.
            assumptionsNotConfirmed = new[] { FinancialCaveats.AssumeSupplierCostOnJobs, FinancialCaveats.AssumeOverheadRate }.Append(FinancialCaveats.AssumeLedgerOnlyInvoicesNotOwed),   // row 10572: margin rests on the overhead rate
            methodology =
                "The Financials Overview's rule on the Overview's jobs. Jobs: active in Deltek (closed jobs are left out). " +
                "Rule: gap = (engineering + drafting hours) / (engineering + drafting budget hours) minus invoices / total fee; " +
                "Critical when the gap is above 0.50, At Risk when above 0.15; a job with no hours budget is not rated " +
                "(notRatedNoBudget). criticalCount and atRiskCount are the Overview's two counts on All active while the Overview is on its default budget (Target Rate). " +
                "overBudgetCount is another measure (active jobs with engineering hours over 1.35 x the engineering budget, " +
                "the rule inside DeliveryHealthScore of get_pm_performance / get_dm_performance); it is not the at-risk count.",
            durationMs = durationMs,
        };
        return JsonSerializer.Serialize(payload);
    }
}
