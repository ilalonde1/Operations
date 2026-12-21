#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Kor.Operations.Financials;
using Kor.Operations.Mcp.Audit;
using ModelContextProtocol.Server;

namespace Kor.Operations.Mcp.Tools;

/// <summary>
/// Structured KOR-canonical Billed P&L. Wraps BilledFinancialsService
/// (the same service the WPF Billed P&L screen uses), so MCP-side
/// answers match the screen exactly. Use this instead of having the
/// LLM construct ad-hoc sub-ledger SUMs: those drift on KOR's
/// canonical exclusions/inclusions (7290, 7970, 8200, 8300).
/// </summary>
[McpServerToolType]
public sealed class BilledPnLTool
{
    private readonly BilledFinancialsService _svc;
    private readonly AuditLogger _audit;
    private readonly ILogger<BilledPnLTool> _logger;

    public BilledPnLTool(BilledFinancialsService svc, AuditLogger audit, ILogger<BilledPnLTool> logger)
    {
        _svc = svc;
        _audit = audit;
        _logger = logger;
    }

    [McpServerTool(Name = "get_billed_pnl")]
    [Description(
        "Get KOR-canonical Billed P&L totals + top expense/revenue account drivers for a period range. " +
        "Uses BilledFinancialsService directly (same code path as the WPF Billed P&L screen), so the " +
        "numbers match the on-screen totals by construction. ALWAYS use this for Billed P&L period " +
        "totals, breakdowns, comparisons, and 'why is X high/low' questions instead of querying " +
        "LedgerAR/LedgerAP/LedgerEX/LedgerMisc directly - raw SQL will not reproduce KOR's canonical " +
        "predicates.")]
    public async Task<string> GetBilledPnLAsync(
        [Description("Period start, inclusive. ISO 8601 (e.g. '2024-04-01'). Whole months are read: any day means its whole month.")] string periodStart,
        [Description("Period end, inclusive. ISO 8601 (e.g. '2024-04-30'). Whole months are read: any day means its whole month.")] string periodEnd,
        [Description("Org filter. MUST mirror the on-screen org filter when the user is asking from a Financials/Executive Summary window context (the BuildContext block will say 'Org filter: CAD' or similar - pass that EXACT value). Valid values: 'CAD' (Canadian entity, Vancouver), 'USA' (US entity, LA/San Diego), 'BCC' (third entity), or explicit null for combined CAD-equivalent firm-wide rollup. Empty string is REJECTED (returns an error) - do not pass empty as a shortcut for null. 'KOR' / 'KORUSA' are informal labels and will be rejected.")] string? org,
        [Description("How many top accounts to return in each section. Default 10, max 25.")] int? topN,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        string? errorMessage = null;
        try
        {
            if (!DateTime.TryParse(periodStart, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var fromDate))
            {
                errorMessage = $"periodStart not a valid date: '{periodStart}'.";
                return ToolErrorEnvelope.Validation("get_billed_pnl", errorMessage, (int)sw.ElapsedMilliseconds);
            }

            if (!DateTime.TryParse(periodEnd, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var toDate))
            {
                errorMessage = $"periodEnd not a valid date: '{periodEnd}'.";
                return ToolErrorEnvelope.Validation("get_billed_pnl", errorMessage, (int)sw.ElapsedMilliseconds);
            }

            var n = Math.Clamp(topN ?? 10, 1, 25);
            // null = explicit firm-wide rollup; empty/whitespace = AI forgot to pass
            // the on-screen org filter (Apr-2024 incident, 2026-05-13). Reject empty
            // string so the model gets a tight loop-back error instead of a 2x
            // firm-wide answer it then narrates as CAD-only.
            string? orgFilter;
            if (org is null)
            {
                orgFilter = null;
            }
            else if (string.IsNullOrWhiteSpace(org))
            {
                errorMessage = "org parameter is empty string. Pass the EXACT on-screen org filter ('CAD' / 'USA' / 'BCC') or explicit null for combined firm-wide rollup. Empty string is invalid.";
                return ToolErrorEnvelope.Validation("get_billed_pnl", errorMessage, (int)sw.ElapsedMilliseconds);
            }
            else
            {
                // Upper case, so 'usa' is labelled USD like 'USA' (the validation below accepts either).
                orgFilter = org.Trim().ToUpperInvariant();
                if (!string.Equals(orgFilter, "CAD", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(orgFilter, "USA", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(orgFilter, "BCC", StringComparison.OrdinalIgnoreCase))
                {
                    errorMessage = $"org value '{orgFilter}' is not a valid Deltek Org code. Use 'CAD', 'USA', 'BCC', or null. Values 'KOR'/'KORUSA' are informal labels and return zero rows.";
                    return ToolErrorEnvelope.Validation("get_billed_pnl", errorMessage, (int)sw.ElapsedMilliseconds);
                }
            }

            var result = await _svc.BuildAsync(
                fromDate,
                toDate,
                orgFilter,
                forceRefresh: false,
                cancellationToken).ConfigureAwait(false);

            decimal SumLine(string lineItem) =>
                result.Lines
                    .Where(l => string.Equals(l.RowKind, "SectionTotal", StringComparison.OrdinalIgnoreCase)
                                && string.Equals(l.LineItem, lineItem, StringComparison.OrdinalIgnoreCase))
                    .SelectMany(l => l.AmountsByPeriod.Values)
                    .Sum();

            var revenue = SumLine("Total Revenue");
            var expenses = SumLine("Total Expenses");
            var otherIncome = SumLine("Total Other Income");
            var net = revenue + otherIncome - expenses;
            // No margin without revenue, as on the screen (blank there), instead of 0%.
            var margin = Math.Abs(revenue) > 0.01m ? (decimal?)(net / revenue) : null;
            // The months the service read, not the days asked for: 15 March alone reads all of March.
            var firstDay = new DateTime(result.Periods[0] / 100, result.Periods[0] % 100, 1);
            var lastDay = new DateTime(result.Periods[^1] / 100, result.Periods[^1] % 100, 1).AddMonths(1).AddDays(-1);

            IEnumerable<object> TopN(string section, int take) =>
                result.Lines
                    .Where(l => string.Equals(l.Section, section, StringComparison.OrdinalIgnoreCase)
                                && string.Equals(l.RowKind, "Detail", StringComparison.OrdinalIgnoreCase))
                    .Select(l => new
                    {
                        account = l.Account ?? "",
                        label = l.LineItem,
                        amount = l.AmountsByPeriod.Values.Sum(),
                    })
                    .OrderByDescending(x => Math.Abs(x.amount))
                    .Take(take)
                    .Cast<object>();

            var payload = new
            {
                period = new { start = firstDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), end = lastDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
                org = orgFilter,
                currency = OrgFx.IsUsaOrg(orgFilter) ? "USD" : "CAD",
                totals = new { revenue, expenses, otherIncome, net, margin },
                topExpenseAccounts = TopN("Expenses", n),
                topRevenueAccounts = TopN("Revenue", n),
                topOtherIncomeAccounts = TopN("Other Income", n),
                maxBilledPeriod = result.MaxBilledPeriod,
                methodology =
                    "KOR canonical Billed P&L per BilledFinancialsService (Batch 73). " +
                    "Revenue = LedgerAR signed-inverted on accounts {4001,4003,4210,4220,4240}, exclude 4260. " +
                    "Expenses = LedgerAP+LedgerEX+LedgerMisc over 5xxx+6xxx+7xxx+8200+8300, exclude 7290 (Deltek suspense) and 7970 (FX G&L). " +
                    "Other Income = 8xxx (excluding 8200/8300 reclassified to Expenses) plus 7970, credit-positive (a gain raises net). " +
                    "Net = Revenue + Other Income - Expenses. " +
                    "Rows are taken by ledger accounting Period (whole months) and by the ledger row's own Org. " +
                    "Org null is CAD + USA + BCC: ledger rows with a blank Org (LedgerAP payroll rows the GL never posts) are left out, and USA-org rows are FX-converted to CAD. " +
                    "One org is in its own currency (USA in USD, not converted). " +
                    "Margin = Net / Revenue, null when there is no revenue.",
                durationMs = (int)sw.ElapsedMilliseconds,
            };
            sw.Stop();
            return JsonSerializer.Serialize(payload);
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            errorMessage = "Query cancelled.";
            return ToolErrorEnvelope.Cancelled("get_billed_pnl", (int)sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            errorMessage = $"{ex.GetType().Name}: {ex.Message}";
            _logger.LogWarning(ex, "get_billed_pnl failed.");
            return ToolErrorEnvelope.FromException("get_billed_pnl", ex, (int)sw.ElapsedMilliseconds);
        }
        finally
        {
            _ = _audit.WriteAsync(new AuditEntry(
                UserUpn: null,
                ClientApp: null,
                ToolName: "get_billed_pnl",
                InputJson: $"{{\"periodStart\":\"{periodStart}\",\"periodEnd\":\"{periodEnd}\",\"org\":\"{org}\",\"topN\":{topN ?? 10}}}",
                ResultStatus: errorMessage == null ? "Ok" : "Error",
                DurationMs: (int)sw.ElapsedMilliseconds,
                ErrorMessage: errorMessage), CancellationToken.None);
        }
    }

}
