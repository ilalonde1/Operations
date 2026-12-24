#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Kor.Operations.Financials;
using Kor.Operations.Mcp.Audit;
using ModelContextProtocol.Server;

namespace Kor.Operations.Mcp.Tools;

/// <summary>
/// Structured KOR-canonical Backlog snapshot. Wraps BacklogService:
/// firmwide TotalFee / FeeBilled (the invoices) / Backlog /
/// %Billed across all active client jobs, with project + client + PM
/// resolved server-side. TotalFee includes T&amp;M HourlyRevenue extras; the
/// Billed side is the jobs' invoices (LedgerAR), current whether or not Deltek has posted the month.
/// </summary>
[McpServerToolType]
public sealed class BacklogTool
{
    private readonly BacklogService _svc;
    private readonly AuditLogger _audit;
    private readonly ILogger<BacklogTool> _logger;

    public BacklogTool(BacklogService svc, AuditLogger audit, ILogger<BacklogTool> logger)
    {
        _svc = svc;
        _audit = audit;
        _logger = logger;
    }

    [McpServerTool(Name = "get_backlog")]
    [Description(
        "Get KOR-canonical Backlog firmwide across all active client jobs: TotalFee (PR.Fee + T&M " +
        "HourlyRevenue, or Billed when that is higher), Billed (the jobs' invoices, LedgerAR), " +
        "Backlog = TotalFee - Billed, and percentBilled. Plus per-project drilldown (50 max) " +
        "with resolved projectName / clientName / pm, sorted by backlog desc. Wraps BacklogService " +
        "(same canonical formula as the WPF Financials window). Use this for 'backlog', 'remaining " +
        "fee', 'billing runway', 'how much work is unbilled' questions instead of querying PR + " +
        "PRSummaryMain directly - the canonical version includes T&M HourlyRevenue on the Fee side " +
        "and counts invoices on the Billed side; summing PRSummaryMain as billing gives wrong " +
        "numbers. Surface clientName not raw clientId in narrative.")]
    public async Task<string> GetBacklogAsync(CancellationToken cancellationToken)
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
            return ToolErrorEnvelope.Cancelled("get_backlog", (int)sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            errorMessage = $"{ex.GetType().Name}: {ex.Message}";
            _logger.LogWarning(ex, "get_backlog failed.");
            return ToolErrorEnvelope.FromException("get_backlog", ex, (int)sw.ElapsedMilliseconds);
        }
        finally
        {
            _ = _audit.WriteAsync(new AuditEntry(
                UserUpn: null,
                ClientApp: null,
                ToolName: "get_backlog",
                InputJson: "{}",
                ResultStatus: errorMessage == null ? "Ok" : "Error",
                DurationMs: (int)sw.ElapsedMilliseconds,
                ErrorMessage: errorMessage), CancellationToken.None);
        }
    }


    /// <summary>The tool's JSON for one result, apart from the read so it can be tested. Third review, 23 Dec: a result that
    /// was not read used to be sent as five zeros beside dataLoaded false, with no reason; the figures are now null and the
    /// reason is given. 1-32c: the billed share of a job with no fee is null, not 0.</summary>
    public static string Answer(BacklogResult result, int durationMs)
    {
        var read = result.DataLoaded;
        var payload = new
        {
            activeProjectCount = read ? result.ActiveProjectCount : (int?)null,
            dataLoaded = read,
            // Null when the backlog was read. When it is set, say it: there is no backlog figure to give, and it is not zero.
            notLoaded = read ? null : "The backlog could not be read from Deltek, so every figure is null (not zero). " + (result.Failure ?? "") + " Try again.",
            firmwide = !read ? null : new
            {
                totalFee = result.FirmwideTotalFee,
                feeBilled = result.FirmwideFeeBilled,
                unpostedFeeBilled = result.FirmwideUnpostedFeeBilled,
                backlog = result.FirmwideBacklog,
                percentBilled = result.FirmwidePercentBilled,
            },
            // 1-12d (third review): active jobs that are not client jobs; not in any figure above.
            otherJobsLeftOut = !read ? null : new { count = result.OtherJobsLeftOut, backlog = result.OtherJobsBacklog },
            assumptionsNotConfirmed = new[] { FinancialCaveats.BacklogClientJobsOnly },
            topProjects = !read ? null : result.TopProjects.Take(50).Select(r => new
            {
                wbs1 = r.Wbs1,
                projectName = r.ProjectName,
                clientId = r.ClientId,
                clientName = r.ClientName,
                pm = r.Pm,
                org = r.Org,
                totalFee = r.TotalFee,
                feeBilled = r.FeeBilled,
                unpostedFeeBilled = r.UnpostedFeeBilled,
                backlog = r.Backlog,
                percentBilled = r.PercentBilled,
            }),
            methodology =
                "Canonical KOR Backlog per BacklogService. Scope: all active client jobs " +
                "(PR.Status='A', master rows only; job numbers that start with a letter, with 9 then a letter, or with 99 are left out). TotalFee = PR.Fee + HourlyRevenue (the invoices on " +
                "tasks, WBS2 and WBS3, where pr.Fee=0), or Billed when that is higher: billing past the fee is part of the " +
                "total fee, so backlog is never below 0. " +
                "Billed = every invoice of the job: SUM(-LedgerAR.Amount), TransType='IN', Account prefix in " +
                "{4001,4003,4210,4220,4240}. feeBilled is the part in months Deltek has posted for the job, " +
                "unpostedFeeBilled the part in months it has not (information only); Billed is their sum. " +
                "Backlog = TotalFee - Billed. FX: USA-org projects " +
                "converted to CAD-equivalent before summing, at the US dollar rate of the current year (backlog is a position as of today). " +
                "PercentBilled denominator is TotalFee; it is null for a job with no fee. Drilldown rows JOIN PR + Clendor + EMMain " +
                "for resolved names - surface clientName, NEVER raw clientId.",
            durationMs,
        };
        return JsonSerializer.Serialize(payload);
    }
}
