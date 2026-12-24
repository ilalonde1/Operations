#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Kor.Operations.Financials;
using Kor.Operations.Mcp.Audit;
using ModelContextProtocol.Server;

namespace Kor.Operations.Mcp.Tools;

/// <summary>
/// Structured KOR-canonical cash position. Wraps CashFinancialsService (same
/// SQL the WPF cash tile uses), so MCP-side answers match the screen by
/// construction. Use this instead of having the LLM construct ad-hoc
/// GLSummary+CFGBanks SUMs - those drift on KOR's per-account currency
/// overrides (e.g., 1120 Scotiabank USD CHQ lives under Org='CAD' but
/// counts as USA).
/// </summary>
[McpServerToolType]
public sealed class CashTool
{
    private readonly CashFinancialsService _svc;
    private readonly AuditLogger _audit;
    private readonly ILogger<CashTool> _logger;

    public CashTool(CashFinancialsService svc, AuditLogger audit, ILogger<CashTool> logger)
    {
        _svc = svc;
        _audit = audit;
        _logger = logger;
    }

    [McpServerTool(Name = "get_cash_position")]
    [Description(
        "Get KOR-canonical real-time cash position: latest CAD/USA/BCC bucket balances (GLSummary cumulative " +
        "+ unposted sub-ledger overlay), combined CAD-equivalent, 12-month posted history, and per-account " +
        "breakdown. Wraps CashFinancialsService (same code path as the WPF Cash tile). Always use this " +
        "instead of querying GLSummary+CFGBanks directly - the canonical version layers a LedgerAR+AP+EX+Misc " +
        "overlay (ledger lines up to today that GLSummary does not hold yet) onto cumulative GLSummary so the answer matches the " +
        "accountant's real-time balance sheet; the overlay holds the entries of the current month that GLSummary does not hold yet.")]
    public async Task<string> GetCashPositionAsync(CancellationToken cancellationToken)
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
            return ToolErrorEnvelope.Cancelled("get_cash_position", (int)sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            errorMessage = $"{ex.GetType().Name}: {ex.Message}";
            _logger.LogWarning(ex, "get_cash_position failed.");
            return ToolErrorEnvelope.FromException("get_cash_position", ex, (int)sw.ElapsedMilliseconds);
        }
        finally
        {
            _ = _audit.WriteAsync(new AuditEntry(
                UserUpn: null,
                ClientApp: null,
                ToolName: "get_cash_position",
                InputJson: "{}",
                ResultStatus: errorMessage == null ? "Ok" : "Error",
                DurationMs: (int)sw.ElapsedMilliseconds,
                ErrorMessage: errorMessage), CancellationToken.None);
        }
    }

    /// <summary>The tool's JSON for one result, apart from the read so it can be tested.</summary>
    public static string Answer(CashFinancialsResult result, int durationMs)
    {
        // 1-9a (third review, 23 Dec): a result that was not read (no bank account found in Deltek) used to be sent as period
        // "n/a" and four zeros. It is now said in words, with no figure.
        if (!result.DataLoaded)
            return JsonSerializer.Serialize(new
            {
                dataLoaded = false,
                notLoaded = result.NotLoadedReason + " There is no cash figure to give: do not report a balance of zero.",
                buckets = (object?)null,
                durationMs,
            });

        // Keep the LLM-facing JSON contract stable while the backing
        // Business records are CashAccountBalanceRow / CashHistoryPoint.
        var payload = new
        {
            dataLoaded = true,
            period = result.Period,
            buckets = new
            {
                cad = result.Cad,
                usa = result.Usa,
                bcc = result.Bcc,
                combinedCadEquivalent = result.CombinedCadEquivalent,
            },
            // False when the ledger read failed: the figures are then the GL summary only, as the app's tile says.
            ledgersRead = result.OverlayLoaded,
            unpostedOverlay = !result.OverlayLoaded ? null : new
            {
                cad = result.UnpostedOverlay.Cad,
                usa = result.UnpostedOverlay.Usa,
                bcc = result.UnpostedOverlay.Bcc,
            },
            // Row 10464: ledger lines on a cash account that match no single bank account; null when there are none.
            ledgerLinesNotMatchedToABankAccount = !result.OverlayLoaded ? (object)"not known: the ledgers could not be read"
                : result.UnmatchedCad == 0.0 && result.UnmatchedUsd == 0.0 && result.Unmatched.Lines == 0 ? null : new
            {
                cad = result.UnmatchedCad,
                usd = result.UnmatchedUsd,
                // 1-9d (third review): the net can be 0 while lines are left out; how many, and their size whatever the sign.
                lines = result.Unmatched.Lines,
                sizeCad = result.Unmatched.GrossCad,
                sizeUsd = result.Unmatched.GrossUsd,
                note = "Not in any bucket above. CAD and USD are separate amounts; do not add them together. cad and usd are nets; sizeCad and sizeUsd add the lines whatever their sign.",
            },
            // 1-8a (third review): cash that is in the buckets as posted, with no ledger line behind it; null when there is none.
            postedWithNoLedgerLine = result.PostedNoLedgerLineNote() is { Length: > 0 } noLineNote ? new
            {
                cad = result.PostedNoLedgerLineCad,
                usd = result.PostedNoLedgerLineUsd,
                note = noLineNote,
            } : null,
            // 1-8c (third review): null when there is none. When it is set, say it with the balance: these amounts are not in any bucket above.
            postedButDatedAfterToday = result.PostedAhead.Note() is { Length: > 0 } aheadNote ? new
            {
                cad = result.PostedAhead.Read ? result.PostedAhead.Cad : (double?)null,
                usd = result.PostedAhead.Read ? result.PostedAhead.Usd : (double?)null,
                note = aheadNote,
            } : null,
            usdToCadRate = result.UsdToCadRate,
            usdToCadRateNote = (result.FxNote + " " + FinancialCaveats.CashBalanceDateAssumed).Trim(),   // 1-9f
            // Row 10652: what the cash figure assumes that accounting has not confirmed.
            assumptionsNotConfirmed = new[] { FinancialCaveats.AssumeCashIncludes1120 },
            perAccount = result.PerAccount
                .OrderByDescending(a => Math.Abs(a.Balance))
                .Select(a => new
                {
                    company = a.Company,
                    account = a.Account,
                    org = a.Org,
                    currency = a.Currency,
                    balance = a.Balance,
                }),
            history = result.History.Select(h => new
            {
                period = h.Period,
                cad = h.Cad,
                usa = h.Usa,
                bcc = h.Bcc,
                usdToCadRate = h.UsdToCadRate,
                totalCadEquivalent = h.CadEquivalent,
            }),
            methodology =
                (result.OverlayLoaded ? "" : "The ledgers could not be read, so the balances hold only what the GL summary holds and are NOT real-time: say so. When they are read: ") +
                "Canonical KOR cash position per CashFinancialsService (real-time, Batch 105). " +
                "Posted layer = cumulative GLSummary.Amount for CFGBanks-registered accounts through the " +
                "latest period it has entries for (often the current, unfinished month), bucketed by Org (CAD / USA / BCC); USA bucket FX-converted to CAD at " +
                "the average US dollar rate of the year the balance date is in (each history month at its own year's rate). Unposted overlay = SUM(LedgerAR + LedgerAP + LedgerEX + " +
                "LedgerMisc).Amount for the last three GL periods up to today, less what GLSummary already holds for them, added to the headline " +
                "buckets so the answer matches the accountant's real-time balance sheet (the overlay holds the entries " +
                "of the current month that GLSummary does not hold yet). Deltek already records each bank " +
                "account's GLSummary amount in its home-org functional currency, so the only per-account FX " +
                "reclassification is of an account listed in the settings as a US dollar account, " +
                "which is counted as USA whatever its org (the list is empty by default). " +
                "History array is the last 12 months that have an entry in GLSummary, GL-only and cumulative (a month with no entry has no row; overlay applies only to the " +
                "headline). The unpostedOverlay field surfaces the overlay amounts so the LLM can explain " +
                "the gap between posted-only and real-time numbers.",
            durationMs,
        };
        return JsonSerializer.Serialize(payload);
    }
}
