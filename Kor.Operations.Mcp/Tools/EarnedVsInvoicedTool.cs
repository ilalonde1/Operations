#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Kor.Operations.Financials;
using Kor.Operations.Mcp.Audit;
using ModelContextProtocol.Server;

namespace Kor.Operations.Mcp.Tools;

/// <summary>
/// What was invoiced in the latest and the last 3 closed PRSummaryMain periods, and the answer to "earned vs invoiced":
/// KOR has no earned figure (finding 3, row 10464). Period-anchored (PRSummaryMain
/// holds amounts by period, not by date, so a calendar window would take part of a month as $0).
/// </summary>
[McpServerToolType]
public sealed class EarnedVsInvoicedTool
{
    private readonly RecentBilledService _svc;
    private readonly AuditLogger _audit;
    private readonly ILogger<EarnedVsInvoicedTool> _logger;

    public EarnedVsInvoicedTool(RecentBilledService svc, AuditLogger audit, ILogger<EarnedVsInvoicedTool> logger)
    {
        _svc = svc;
        _audit = audit;
        _logger = logger;
    }

    [McpServerTool(Name = "get_earned_vs_invoiced")]
    [Description(
        "Answers 'earned vs billed', 'unbilled gap' and 'recent invoicing' questions. KOR HAS NO EARNED FIGURE: " +
        "Revenue Generation is off in Deltek, so PRSummaryMain.Revenue is only a copy of Billed (equal on 46,017 of 46,025 " +
        "client rows) and an 'unbilled gap' made from the two means nothing. Say so. The tool returns what is real: the amount " +
        "invoiced (PRSummaryMain.Billed), firmwide, in the latest closed period and the last 3. For work still to bill use " +
        "get_backlog. Period-anchored, not a literal 30 or 90 days.")]
    public async Task<string> GetEarnedVsInvoicedAsync(CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        string? errorMessage = null;
        try
        {
            var result = await _svc.LoadAsync(cancellationToken).ConfigureAwait(false);

            var payload = new
            {
                latestPeriod = result.LatestPeriod,
                periodsUsed = result.Periods,
                dataLoaded = result.DataLoaded,
                usdToCadRate = result.UsdToCadRate,
                usdToCadRateNote = result.FxNote,
                latest1Period = new
                {
                    invoiced = result.Billed30,
                },
                last3Periods = new
                {
                    invoiced = result.Billed90,
                },
                methodology =
                    "Client jobs only: the intercompany, staff, partner and overhead jobs (WBS1 starting with a letter, 9 + a letter, or 99) are left out. " +
                    "No earned figure exists at KOR (Deltek Revenue = Billed), so none is returned. Invoiced = " +
                    "SUM(COALESCE(sm.Billed, 0)) per period, Org-bucketed via joined PR " +
                    "(USA -> CAD, each month at the average rate of its own year). 'latest1Period' = the latest " +
                    "closed PRSummaryMain period; 'last3Periods' = sum across the latest 3 closed " +
                    "periods. Whole accounting periods are used so that a part-month is never set against whole months.",
                durationMs = (int)sw.ElapsedMilliseconds,
            };
            sw.Stop();
            return JsonSerializer.Serialize(payload);
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            errorMessage = "Query cancelled.";
            return ToolErrorEnvelope.Cancelled("get_earned_vs_invoiced", (int)sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            errorMessage = $"{ex.GetType().Name}: {ex.Message}";
            _logger.LogWarning(ex, "get_earned_vs_invoiced failed.");
            return ToolErrorEnvelope.FromException("get_earned_vs_invoiced", ex, (int)sw.ElapsedMilliseconds);
        }
        finally
        {
            _ = _audit.WriteAsync(new AuditEntry(
                UserUpn: null,
                ClientApp: null,
                ToolName: "get_earned_vs_invoiced",
                InputJson: "{}",
                ResultStatus: errorMessage == null ? "Ok" : "Error",
                DurationMs: (int)sw.ElapsedMilliseconds,
                ErrorMessage: errorMessage), CancellationToken.None);
        }
    }

}
