#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Kor.Operations.Financials;
using Kor.Operations.Mcp.Audit;
using ModelContextProtocol.Server;

namespace Kor.Operations.Mcp.Tools;

/// <summary>
/// Structured KOR-canonical 30-day utilization. Wraps UtilizationService
/// (same code path as the WPF Utilization tile; the Staff Utilization window reads its own period, 12 weeks by default):
/// firmwide billable% with the canonical billable predicate (LaborCode NOT
/// IN (70 Admin, 80 NonBillable), overhead WBS1 prefixes excluded) plus
/// per-project drilldown sorted by utilizationPct desc.
/// </summary>
[McpServerToolType]
public sealed class UtilizationTool
{
    private readonly UtilizationService _svc;
    private readonly AuditLogger _audit;
    private readonly ILogger<UtilizationTool> _logger;

    public UtilizationTool(UtilizationService svc, AuditLogger audit, ILogger<UtilizationTool> logger)
    {
        _svc = svc;
        _audit = audit;
        _logger = logger;
    }

    [McpServerTool(Name = "get_utilization")]
    [Description(
        "Get KOR-canonical 30-day firmwide utilization: billable %, billable hours, total hours, " +
        "and per-project rows sorted by utilizationPct desc. Wraps UtilizationService (same code path " +
        "as the WPF Utilization tile; the Staff Utilization window covers its own period, the last 12 weeks unless changed, so its figure differs). ALWAYS use this for 'how utilized are we', " +
        "'utilization', 'billable %', 'who is over/under-utilized' questions instead of querying " +
        "tkDetail directly - the canonical version applies the LaborCode + overhead-WBS1 billable " +
        "predicate that the rest of the financials surface uses.")]
    public async Task<string> GetUtilizationAsync(CancellationToken cancellationToken)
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
            return ToolErrorEnvelope.Cancelled("get_utilization", (int)sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            errorMessage = $"{ex.GetType().Name}: {ex.Message}";
            _logger.LogWarning(ex, "get_utilization failed.");
            return ToolErrorEnvelope.FromException("get_utilization", ex, (int)sw.ElapsedMilliseconds);
        }
        finally
        {
            _ = _audit.WriteAsync(new AuditEntry(
                UserUpn: null,
                ClientApp: null,
                ToolName: "get_utilization",
                InputJson: "{}",
                ResultStatus: errorMessage == null ? "Ok" : "Error",
                DurationMs: (int)sw.ElapsedMilliseconds,
                ErrorMessage: errorMessage), CancellationToken.None);
        }
    }

    /// <summary>The tool's JSON for one result, apart from the read so it can be tested. 1-13 (third review, 23 Dec): a failed
    /// timesheet read used to be sent as pct 0 and hours 0 with no flag, and a failed per-project read as an empty list that
    /// read "no projects". Now both flags are sent, a figure that was not read is null with the reason, and a share with no
    /// hours to divide by is null, not 0.</summary>
    public static string Answer(UtilizationResult result, int durationMs)
    {
        var read = result.DataLoaded;
        var payload = new
        {
            dataLoaded = read,
            projectRowsLoaded = result.ProjectRowsLoaded,
            // Null when everything was read. When it is set, say it; the figures it names are null, not zero.
            notLoaded = !read ? "The timesheet read from Deltek failed, so no utilization figure is given (null, not zero). Try again."
                : !result.ProjectRowsLoaded ? "The per-project read failed, so topProjects is null: that is not \"no projects\". The firm-wide figures were read."
                : null,
            pct = read && result.TotalHours > 0.0 ? result.Pct : (double?)null,
            pctNote = read && result.TotalHours <= 0.0 ? "no positive hours in the 30 days (none charged, or corrections only), so there is no share to give" : null,
            billableHours = read ? result.BillableHours : (double?)null,
            totalHours = read ? result.TotalHours : (double?)null,
            nonBillableHours = read ? result.TotalHours - result.BillableHours : (double?)null, // a net correction keeps its sign, as on the screen (E4)
            windowDays = 30,
            topProjects = !read || !result.ProjectRowsLoaded ? null : result.ProjectRows.Take(50).Select(r => new
            {
                wbs1 = r.Wbs1,
                billableHours = r.BillableHours,
                totalHours = r.TotalHours,
                nonBillableHours = r.NonBillableHours,
                utilizationPct = r.UtilizationPct,
            }),
            methodology =
                "Canonical KOR utilization per UtilizationService. " +
                "Window: the 30 whole days before today, from tkDetail. Billable = hours where LaborCode NOT IN " +
                "(70 Admin, 80 NonBillable) AND WBS1 NOT LIKE '[A-Z]%' / '9[A-Z]%' / '99%' " +
                "(overhead prefixes). Denominator = ALL hours (PTO, holiday and admin time are in it). A correction is a " +
                "negative line, so a project's billable hours can be more than its total: its share is then above 1, and is given as it is. The share is null only when the total is zero or below. " +
                "Only active employees are counted: anyone Deltek lists with status A, or with no status recorded, or does not list as an employee of a company at all; a status saved as empty text does not count as active. " +
                "Rejected timesheet lines are left out (LineItemApprovalStatus <> 'R'). Project rows aggregate the same predicate by WBS1.",
            durationMs,
        };
        return JsonSerializer.Serialize(payload);
    }

}
