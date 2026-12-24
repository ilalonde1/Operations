#nullable enable
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Kor.Operations.Financials;
using Kor.Operations.Mcp.Audit;
using ModelContextProtocol.Server;

namespace Kor.Operations.Mcp.Tools;

/// <summary>
/// Structured KOR-canonical GL P&amp;L (posted). Wraps GlProfitLossService
/// (the same service the WPF GL P&amp;L screen uses), so MCP answers match
/// the screen exactly. Use this instead of having the LLM construct
/// ad-hoc GLSummary SUMs - those drift on KOR's GLTable groupings,
/// FX bucketing, and Income/Expense group-type filters.
/// </summary>
[McpServerToolType]
public sealed class GlPnLTool
{
    /// <summary>The posted P&L read: GL table, from, to, org. The service's own; a test passes a fixed result instead.</summary>
    internal delegate Task<GlProfitLossService.BuildResult> Read(short tableNo, DateTime from, DateTime to, string? org, CancellationToken ct);

    private readonly GlProfitLossService? _svc;
    private readonly Read _read;
    private readonly AuditLogger _audit;
    private readonly ILogger<GlPnLTool> _logger;

    public GlPnLTool(GlProfitLossService svc, AuditLogger audit, ILogger<GlPnLTool> logger)
        : this((tableNo, from, to, org, ct) => svc.BuildProfitLossAsync(tableNo, from, to, org, flipSign: true, forceRefresh: false, ct), audit, logger)
    {
        _svc = svc;
    }

    internal GlPnLTool(Read read, AuditLogger audit, ILogger<GlPnLTool> logger)
    {
        _read = read;
        _audit = audit;
        _logger = logger;
    }

    [McpServerTool(Name = "get_gl_pnl")]
    [Description(
        "Get KOR-canonical GL (posted) P&L totals + top expense/revenue account drivers for a period range. " +
        "Wraps GlProfitLossService (the same code path the WPF GL P&L screen uses). The " +
        "tool gives the latest posted period in `maxPostedPeriod` (there is no 3-month posting lag). Amounts returned with sign flipped " +
        "to user-friendly convention (revenue positive, expenses positive); the methodology field documents this. " +
        "ALWAYS use this tool for GL P&L period totals, breakdowns, comparisons, and 'why is X high/low' " +
        "questions instead of querying GLSummary directly.")]
    public async Task<string> GetGlPnLAsync(
        [Description("Period start, inclusive. ISO 8601 (e.g. '2024-04-01')." + PnLToolRules.WholeMonths)] string periodStart,
        [Description("Period end, inclusive. ISO 8601 (e.g. '2024-04-30')." + PnLToolRules.WholeMonths)] string periodEnd,
        [Description("Org filter. MUST mirror the on-screen org filter when the user is asking from a Financials/Executive Summary window context (the BuildContext block will say 'Org filter: CAD' or similar - pass that EXACT value). Valid values: 'CAD' (Canadian entity, Vancouver), 'USA' (US entity, LA/San Diego), 'BCC' (third entity), or explicit null for combined CAD-equivalent firm-wide rollup. Empty string is REJECTED (returns an error) - do not pass empty as a shortcut for null. 'KOR' / 'KORUSA' are informal labels and will be rejected.")] string? org,
        [Description("How many top accounts to return in each section. Default 10, max 25.")] int? topN,
        [Description("Optional: specific GLTable TableNo to query. If null, the table the GL P&L screen opens on is used.")] short? tableNo,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        string? errorMessage = null;
        try
        {
            if (!DateTime.TryParse(periodStart, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var fromDate))
            {
                errorMessage = $"periodStart not a valid date: '{periodStart}'.";
                return ToolErrorEnvelope.Validation("get_gl_pnl", errorMessage, (int)sw.ElapsedMilliseconds);
            }

            if (!DateTime.TryParse(periodEnd, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var toDate))
            {
                errorMessage = $"periodEnd not a valid date: '{periodEnd}'.";
                return ToolErrorEnvelope.Validation("get_gl_pnl", errorMessage, (int)sw.ElapsedMilliseconds);
            }

            var n = Math.Clamp(topN ?? 10, 1, 25);
            if (!PnLToolRules.TryOrg(org, out var orgFilter, out errorMessage))
                return ToolErrorEnvelope.Validation("get_gl_pnl", errorMessage!, (int)sw.ElapsedMilliseconds);

            // Resolve tableNo if not provided.
            short resolvedTable = tableNo ?? 0;
            string? tableName = null;
            if (resolvedTable == 0)
            {
                var tables = await _svc!.GetTablesAsync(cancellationToken).ConfigureAwait(false);
                var first = GlProfitLossService.DefaultTable(tables);
                if (first == null)
                {
                    errorMessage = "No GLTable entries matched the configured Income Statement filter; cannot run GL P&L.";
                    return ToolErrorEnvelope.Validation("get_gl_pnl", errorMessage, (int)sw.ElapsedMilliseconds);
                }
                resolvedTable = first.TableNo;
                tableName = first.TableName;
            }

            var result = await _read(resolvedTable, fromDate, toDate, orgFilter, cancellationToken).ConfigureAwait(false);

            // Sum a Summary/GrandTotal row across all period columns.
            decimal SumGrand(string lineItem)
            {
                decimal sum = 0m;
                foreach (DataRow row in result.Table.Rows)
                {
                    if (!string.Equals(Convert.ToString(row["RowKind"]), "GrandTotal", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!string.Equals(Convert.ToString(row["LineItem"]), lineItem, StringComparison.OrdinalIgnoreCase))
                        continue;
                    foreach (var col in result.PeriodColumnNames)
                    {
                        if (row[col] is decimal d) sum += d;
                    }
                }
                return sum;
            }

            var revenue = SumGrand("Total Revenue");
            // The service's row holds spend negative (its Net Income is revenue + expenses); the answer gives positive spend,
            // as get_billed_pnl and the posted expense card do.
            var expenses = 0m - SumGrand("Total Expenses");
            var net = SumGrand("Net Income");
            var margin = PnLToolRules.Margin(net, revenue);
            // Q6 (round 3): the answer says what its net holds of the dividend from KOR's own US company (account 4500).
            var own = GlProfitLossService.OwnDividendOf(result.Table, result.PeriodColumnNames);
            var ownDividend = own is { } o ? new
            {
                account = GlProfitLossService.OwnDividendAccount,
                amount = o.Dividend,
                inNet = !o.LeftOut,
                netWithDividend = o.LeftOut ? o.OtherNet : net,
                netWithoutDividend = o.LeftOut ? net : o.OtherNet,
            } : null;

            // Top N detail rows by absolute amount across the period range; expense lines as positive spend, like the total.
            IEnumerable<object> TopDetails(Func<DataRow, bool> counted, int take, bool spend = false)
            {
                var rows = new List<(string section, string lineItem, short glGroup, decimal amount)>();
                foreach (DataRow row in result.Table.Rows)
                {
                    if (!string.Equals(Convert.ToString(row["RowKind"]), "Detail", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var section = Convert.ToString(row["Section"]) ?? "";
                    if (!counted(row)) continue;
                    var lineItem = Convert.ToString(row["LineItem"]) ?? "";
                    short glGroup = row["LineGroupCode"] is short s ? s : (short)0;
                    decimal total = 0m;
                    foreach (var col in result.PeriodColumnNames)
                    {
                        if (row[col] is decimal d) total += d;
                    }
                    rows.Add((section, lineItem, glGroup, spend ? 0m - total : total));
                }
                return rows
                    .OrderByDescending(r => Math.Abs(r.amount))
                    .Take(take)
                    .Select(r => (object)new { section = r.section, glGroup = r.glGroup, label = r.lineItem, amount = r.amount });
            }

            // Third review 1-19c: a line is listed under the total it is COUNTED in (the service marks each line, and the screen's
            // drill reads the same mark). English words in the section's name decided it: a section "Fees" was in neither list
            // and "Income Tax Expense" in both.
            Func<DataRow, bool> CountedIn(string total) => row => result.Table.Columns.Contains(GlProfitLossService.TotalBucketColumn)
                && string.Equals(Convert.ToString(row[GlProfitLossService.TotalBucketColumn]), total, StringComparison.Ordinal);

            var payload = new
            {
                period = PnLToolRules.Period(result.Periods),
                periodNote = PnLToolRules.PeriodNote(result.Periods),
                org = orgFilter,
                currency = PnLToolRules.Currency(orgFilter),
                // Third review 1-44c: the rate of each year of the range and what it rests on, from the result's own read; null for one org
                // (its own currency, nothing is converted).
                usdToCadRateNote = orgFilter is null ? result.Fx?.RatesNote(result.Periods[0] / 100, result.Periods[^1] / 100) : null,
                glTable = new { tableNo = resolvedTable, tableName },
                totals = new { revenue, expenses, net, margin },
                badDebtNote = FinancialCaveats.BadDebtNote,   // P10
                // Row 10652: what these figures assume that accounting has not confirmed; say it with a figure it touches.
                assumptionsNotConfirmed = FinancialCaveats.PostedPnlAssumptions,
                ownDividend,
                notes = result.Notes,   // D81 (third review): what a reader of these figures must be told; empty when there is nothing
                topExpenseAccounts = TopDetails(CountedIn("Expense"), n, spend: true),
                topRevenueAccounts = TopDetails(CountedIn("Income"), n),
                leftOut = TopDetails(row => string.Equals(Convert.ToString(row["Section"]), GlProfitLossService.LeftOutSection, StringComparison.Ordinal), n),
                maxPostedPeriod = result.MaxPostedPeriod,
                methodology =
                    "KOR canonical GL (posted) P&L per GlProfitLossService. " +
                    "Aggregates GLSummary by GLTable section/group for the configured Income Statement table. " +
                    "Revenue groups (default group-type 4/8) + Expense groups (default group-type 5/6/7). " +
                    "Amounts returned in user convention: revenue positive, expenses positive spend (a credit on an expense account is negative). " +
                    "An account with GL money that is on no line of the Deltek table is shown as its own line (section 'Expenses on no " +
                    "statement line' or 'Revenue on no statement line') and counted in the totals. " +
                    "Net = Revenue - Expenses. Margin = Net / Revenue, null when there is no revenue. " +
                    "With org null, account 4500 (the dividend KOR's Canadian books receive from KOR's own US company) is NOT in the totals: " +
                    "that company's profit is already counted. It is in `leftOut`; name it when you give a firmwide net. With one org (CAD) it IS in revenue and net. " +
                    "`ownDividend` (null when the range has none) gives its amount, whether `totals.net` holds it (`inNet`), and the net both ways (`netWithDividend`, `netWithoutDividend`): " +
                    "whenever you give a net income, say which of the two it is and give the dividend's amount. The Executive Summary tile and the Billed P&L never hold it. " +
                    "The current calendar month is unfinished: do not compare it. " +
                    "`maxPostedPeriod` shows the latest period with posted data (there is no 3-month posting lag: on 21 Dec 2026 the GL held every month through November 2026). " +
                    "USA-org rows converted to CAD when org is null, each month at the average US dollar rate of its own year (`usdToCadRateNote` names each rate and says which is provisional or awaits confirmation).",
                durationMs = (int)sw.ElapsedMilliseconds,
            };
            sw.Stop();
            return JsonSerializer.Serialize(payload);
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            errorMessage = "Query cancelled.";
            return ToolErrorEnvelope.Cancelled("get_gl_pnl", (int)sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            errorMessage = $"{ex.GetType().Name}: {ex.Message}";
            _logger.LogWarning(ex, "get_gl_pnl failed.");
            return ToolErrorEnvelope.FromException("get_gl_pnl", ex, (int)sw.ElapsedMilliseconds);
        }
        finally
        {
            _ = _audit.WriteAsync(new AuditEntry(
                UserUpn: null,
                ClientApp: null,
                ToolName: "get_gl_pnl",
                InputJson: $"{{\"periodStart\":\"{periodStart}\",\"periodEnd\":\"{periodEnd}\",\"org\":\"{org}\",\"topN\":{topN ?? 10},\"tableNo\":{tableNo?.ToString() ?? "null"}}}",
                ResultStatus: errorMessage == null ? "Ok" : "Error",
                DurationMs: (int)sw.ElapsedMilliseconds,
                ErrorMessage: errorMessage), CancellationToken.None);
        }
    }

}
