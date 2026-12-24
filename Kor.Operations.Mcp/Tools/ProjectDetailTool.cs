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
/// Single-project deep-dive by WBS1. Wraps ProjectAnalyticsService rows +
/// revenue timeline so the answer matches the WPF Historical Analytics
/// row detail by construction.
/// </summary>
[McpServerToolType]
public sealed class ProjectDetailTool
{
    private readonly ProjectAnalyticsService _projects;
    private readonly AuditLogger _audit;
    private readonly ILogger<ProjectDetailTool> _logger;

    public ProjectDetailTool(ProjectAnalyticsService projects, AuditLogger audit, ILogger<ProjectDetailTool> logger)
    {
        _projects = projects;
        _audit = audit;
        _logger = logger;
    }

    [McpServerTool(Name = "get_project_detail")]
    [Description(
        "Get KOR-canonical full detail for one project by WBS1. Wraps ProjectAnalyticsService rows + revenue " +
        "timeline (same source as the WPF Historical Analytics row detail). Returns Pm/DraftingManager, " +
        "Phase/Status/Org, Fee/FeeBilled/PercentBilled, hours by type, AR aging, EstEngBudget vs actual + delta, " +
        "Margin/MarginPct, and per-period revenue timeline. Use this for any single-project question once a " +
        "WBS1 is known.")]
    public async Task<string> GetProjectDetailAsync(
        [Description("Required. Deltek WBS1 identifier (case-insensitive).")] string wbs1,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        string? errorMessage = null;
        try
        {
            if (string.IsNullOrWhiteSpace(wbs1))
            {
                errorMessage = "wbs1 is required.";
                return ToolErrorEnvelope.Validation("get_project_detail", errorMessage, (int)sw.ElapsedMilliseconds);
            }

            var read = await Task.Run(() => _projects.LoadProjectRowsAndRatesSync(cancellationToken), cancellationToken).ConfigureAwait(false);
            var rows = read.Rows;
            var timeline = await Task.Run(() => _projects.LoadRevenueTimelineSync(cancellationToken), cancellationToken).ConfigureAwait(false);
            _projects.AttachRevenueTimelines(rows, timeline, read.Rates);

            var target = wbs1.Trim();
            var row = rows.FirstOrDefault(r => string.Equals(r.Wbs1, target, StringComparison.OrdinalIgnoreCase));
            if (row == null)
            {
                errorMessage = $"No project found with WBS1 '{target}'.";
                return ToolErrorEnvelope.Validation("get_project_detail", errorMessage, (int)sw.ElapsedMilliseconds);
            }

            sw.Stop();
            return Answer(row, (int)sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            errorMessage = "Query cancelled.";
            return ToolErrorEnvelope.Cancelled("get_project_detail", (int)sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            errorMessage = $"{ex.GetType().Name}: {ex.Message}";
            _logger.LogWarning(ex, "get_project_detail failed.");
            return ToolErrorEnvelope.FromException("get_project_detail", ex, (int)sw.ElapsedMilliseconds);
        }
        finally
        {
            _ = _audit.WriteAsync(new AuditEntry(
                UserUpn: null,
                ClientApp: null,
                ToolName: "get_project_detail",
                InputJson: JsonSerializer.Serialize(new { wbs1 }),
                ResultStatus: errorMessage == null ? "Ok" : "Error",
                DurationMs: (int)sw.ElapsedMilliseconds,
                ErrorMessage: errorMessage), CancellationToken.None);
        }
    }

    /// <summary>The answer for one job, its invoice months attached (its own method so a test can read what is sent).</summary>
    public static string Answer(HistoricalProjectRow row, int durationMs)
    {
        var payload = new
        {
            project = new
            {
                wbs1 = row.Wbs1,
                name = row.Name,
                pm = row.Pm,
                draftingManager = row.DraftingManager,
                clientId = row.ClientId,
                phase = row.Phase,
                status = row.Status,
                org = row.Org,
                openDate = row.OpenDate?.ToString("yyyy-MM-dd"),
                closeDate = row.CloseDate?.ToString("yyyy-MM-dd"),
                durationMonths = row.DurationMonths,
                fee = row.Fee,
                hourlyRevenue = row.HourlyRevenue,
                totalFee = row.TotalFee,
                feeBilled = row.FeeBilled,
                unpostedFeeBilled = row.UnpostedFeeBilled,
                percentBilled = row.PercentBilledWithUnposted,   // every invoice, as get_at_risk_projects and margin
                engHrs = row.EngHrs,
                draftHrs = row.DraftHrs,
                totalEngDraft = row.TotalEngDraft,
                inspHrs = row.InspHrs,
                docPrepHrs = row.DocPrepHrs,
                genHrs = row.GenHrs,
                adminHrs = row.AdminHrs,
                nonBillHrs = row.NonBillHrs,
                billableHrs = row.BillableHrs,
                totalAllHrs = row.TotalAllHrs,
                billablePct = row.BillablePct,
                overheadRatio = row.OverheadRatio,
                subCost = row.SubCost,
                subPctOfFee = row.SubPctOfFee,
                laborCost = row.LaborCost,
                overhead = row.AllocatedOverhead,
                totalCost = row.TotalCost,
                margin = row.Margin,
                marginPct = row.MarginPct,
                arTotal = row.ArTotal,
                arCurrent = row.ArCurrent,
                ar31To60 = row.Ar31To60,
                ar61To90 = row.Ar61To90,
                ar90Plus = row.Ar90Plus,
                arUndated = row.ArUndated,   // 3-18: open invoices with no date, in arTotal and in no age bucket
                feePerHr = row.HoursIncomplete ? (double?)null : row.FeePerHr,
                noRateReason = row.RateReason,
                netFee = row.NetFee,
                netFeePerHr = row.HoursIncomplete ? (double?)null : row.NetFeePerHr,
                estEngBudget = row.EstEngBudget,
                estDraftBudget = row.EstDraftBudget,
                engBudgetDelta = row.EngBudgetDelta,
                draftBudgetDelta = row.DraftBudgetDelta,
                budgetPeerCount = row.BudgetPeerCount,
                totalInspections = row.TotalInspections,
                lastMonthInspections = row.LastMonthInspections,
                constructionType = row.ConstructionType,
                projectCategory = row.ProjectCategory,
                draftingType = row.DraftingType,
                revenueTimeline = row.RevenueTimeline?.Select(p => new
                {
                    period = p.PeriodText,   // row 10571, item 5: Deltek's period 0 reads "Opening balance", not "0"
                    billed = p.Billed,
                    note = p.HasRateNote ? p.RateNote : null,   // 3-8: a period of no year
                }),
            },
            // Row 10652: what subCost, totalCost and margin assume that accounting has not confirmed.
            // 1-44a (third review, 23 Dec): and what the AR figures assume.
            assumptionsNotConfirmed = new[] { FinancialCaveats.AssumeSupplierCostOnJobs, FinancialCaveats.AssumeOverheadRate }.Append(FinancialCaveats.AssumeLedgerOnlyInvoicesNotOwed),   // row 10572: margin rests on the overhead rate
            methodology =
                "Canonical KOR Historical Analytics row for one WBS1 from ProjectAnalyticsService. Includes " +
                "Pm/DraftingManager, Fee and billing (currency-normalized via OrgFx, USA->CAD applied): feeBilled + " +
                "unpostedFeeBilled = every invoice of the job (LedgerAR), the second being the part in months Deltek has " +
                "not posted; percentBilled = both over totalFee; totalCost = direct labour at cost + subCost (supplier costs from the ledgers) + overhead at the firm's rate on that labour; margin = those invoices less totalCost, the Overview's Profit, " +
                "hours by LaborCode bucket, AR aging from the AR table, EstEngBudget from the target-rate " +
                "formula, and the job's invoices per period (LedgerAR), in Canadian dollars: " +
                // 1-7 and 3-7 (third review, 23 Dec): it said "which add up" on every job.
                (OrgFx.IsUsaOrg(row.Org)
                    ? "this is a US dollar job, so each period is at its own year's rate while feeBilled + unpostedFeeBilled are at this year's rate; the periods do not add up to them when an earlier year has invoices. Say so, and never give the difference as unbilled or missing."
                    : "they add up to feeBilled + unpostedFeeBilled."),
            durationMs = durationMs,
        };
        return JsonSerializer.Serialize(payload);
    }
}
