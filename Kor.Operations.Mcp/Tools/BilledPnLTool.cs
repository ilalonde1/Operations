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
    /// <summary>The Billed P&L read: from, to, org. The service's own; a test passes a fixed result instead.</summary>
    internal delegate Task<BilledFinancialsResult> Read(DateTime from, DateTime to, string? org, CancellationToken ct);

    private readonly Read _read;
    private readonly AuditLogger _audit;
    private readonly ILogger<BilledPnLTool> _logger;

    public BilledPnLTool(BilledFinancialsService svc, AuditLogger audit, ILogger<BilledPnLTool> logger)
        : this((from, to, org, ct) => svc.BuildAsync(from, to, org, forceRefresh: false, ct), audit, logger)
    {
    }

    internal BilledPnLTool(Read read, AuditLogger audit, ILogger<BilledPnLTool> logger)
    {
        _read = read;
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
        [Description("Period start, inclusive. ISO 8601 (e.g. '2024-04-01')." + PnLToolRules.WholeMonths)] string periodStart,
        [Description("Period end, inclusive. ISO 8601 (e.g. '2024-04-30')." + PnLToolRules.WholeMonths)] string periodEnd,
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
            if (!PnLToolRules.TryOrg(org, out var orgFilter, out errorMessage))
                return ToolErrorEnvelope.Validation("get_billed_pnl", errorMessage!, (int)sw.ElapsedMilliseconds);

            var result = await _read(fromDate, toDate, orgFilter, cancellationToken).ConfigureAwait(false);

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
            var margin = PnLToolRules.Margin(net, revenue);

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
                period = PnLToolRules.Period(result.Periods),
                periodNote = PnLToolRules.PeriodNote(result.Periods),
                org = orgFilter,
                currency = PnLToolRules.Currency(orgFilter),
                // Third review 1-44c, as get_gl_pnl: the rate of each year of the range and what it rests on; null for one org (nothing is converted).
                usdToCadRateNote = orgFilter is null ? result.Fx?.RatesNote(result.Periods[0] / 100, result.Periods[^1] / 100) : null,
                totals = new { revenue, expenses, otherIncome, net, margin },
                badDebtNote = FinancialCaveats.BadDebtNote,   // P10
                // Row 10652: what these figures assume that accounting has not confirmed; say it with a figure it touches.
                assumptionsNotConfirmed = FinancialCaveats.BilledPnlAssumptions,
                // Q6 (round 3): the dividend from KOR's own US company (GL account 4500) over the same months and org; not in net.
                ownDividendLeftOut = result.Reconciliation.OwnDividend,
                topExpenseAccounts = TopN("Expenses", n),
                topRevenueAccounts = TopN("Revenue", n),
                topOtherIncomeAccounts = TopN("Other Income", n),
                maxBilledPeriod = result.MaxBilledPeriod,
                methodology =
                    "KOR canonical Billed P&L per BilledFinancialsService (Batch 73). " +
                    "Revenue = LedgerAR signed-inverted on accounts {4001,4003,4210,4220,4240}, exclude 4260; 4500 (the dividend from KOR's own US company) is not billing: it is NOT in this net; `ownDividendLeftOut` is its amount for the same months and org, name it when you give this net. " +
                    "Expenses = LedgerAR+LedgerAP+LedgerEX+LedgerMisc, less the lines Deltek does not post to the GL (SkipGL = 'Y'), over 5xxx+6xxx+7xxx+8200+8300, exclude 7290 (Deltek suspense) and 7970 (FX G&L). " +
                    "Other Income = 8xxx (excluding 8200/8300 reclassified to Expenses) plus 7970, credit-positive (a gain raises net). " +
                    "Net = Revenue + Other Income - Expenses. " +
                    "Rows are taken by ledger accounting Period (each month from its first day; periodNote says when the last month is not finished or has not begun) and by the ledger row's own Org. " +
                    "Org null is CAD + USA + BCC: USA-org rows are converted to CAD, each month at the average US dollar rate of its own year (final for a closed year, provisional for the current one). " +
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
