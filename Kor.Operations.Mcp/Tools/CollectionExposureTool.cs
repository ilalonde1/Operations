#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Kor.Operations.Financials;
using Kor.Operations.Mcp.Audit;
using ModelContextProtocol.Server;

namespace Kor.Operations.Mcp.Tools;

/// <summary>
/// FIRM-WIDE collection exposure: AR on every job with an open balance, active or closed (CAD-equiv), over the billing of
/// every client job in the latest 3 closed periods. Round 2, accountant, A8: it said it matched the Executive Summary
/// tile "by construction" and gave 1.85 while the tile showed 1.22. They differ because the tile counts the active jobs
/// in its scope only: on 21 Dec 2026, 830,551 of the 2,209,022 AR was on 37 jobs no longer active. The tool now names
/// its scope and claims no match. A15: whole periods are used so a part-month is never set against whole months; there
/// is no 3-month posting lag (the ledgers equal the GL through November 2026).
/// </summary>
[McpServerToolType]
public sealed class CollectionExposureTool
{
    private readonly ArFinancialsService _ar;
    private readonly RecentBilledService _recentBilled;
    private readonly AuditLogger _audit;
    private readonly ILogger<CollectionExposureTool> _logger;

    public CollectionExposureTool(
        ArFinancialsService ar,
        RecentBilledService recentBilled,
        AuditLogger audit,
        ILogger<CollectionExposureTool> logger)
    {
        _ar = ar;
        _recentBilled = recentBilled;
        _audit = audit;
        _logger = logger;
    }

    [McpServerTool(Name = "get_collection_exposure")]
    [Description(
        "Get FIRM-WIDE collection exposure: AR outstanding on EVERY job with an open balance, active or closed " +
        "(CAD-equiv), divided by the billing of every client job over the latest 3 closed periods (whole accounting " +
        "periods, not a 90-day calendar window). This is NOT the Executive Summary's collection exposure: that one " +
        "counts only the active jobs in its scope (All active, or the hot list) and reads lower, because AR on jobs " +
        "no longer active is left out of it. Always say 'firm-wide, closed jobs included' when quoting this ratio. " +
        "High ratio = receivables are large against recent billing. Use for 'collection exposure', 'AR vs recent " +
        "billing', 'how much AR vs recent invoicing' questions.")]
    public async Task<string> GetCollectionExposureAsync(CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        string? errorMessage = null;
        try
        {
            var arTask = _ar.LoadAsync(cancellationToken);
            var recentBilledTask = _recentBilled.LoadAsync(cancellationToken);
            await Task.WhenAll(arTask, recentBilledTask).ConfigureAwait(false);
            var ar = arTask.Result;
            var rb = recentBilledTask.Result;

            sw.Stop();
            return Answer(ar, rb, (int)sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            errorMessage = "Query cancelled.";
            return ToolErrorEnvelope.Cancelled("get_collection_exposure", (int)sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            errorMessage = $"{ex.GetType().Name}: {ex.Message}";
            _logger.LogWarning(ex, "get_collection_exposure failed.");
            return ToolErrorEnvelope.FromException("get_collection_exposure", ex, (int)sw.ElapsedMilliseconds);
        }
        finally
        {
            _ = _audit.WriteAsync(new AuditEntry(
                UserUpn: null,
                ClientApp: null,
                ToolName: "get_collection_exposure",
                InputJson: "{}",
                ResultStatus: errorMessage == null ? "Ok" : "Error",
                DurationMs: (int)sw.ElapsedMilliseconds,
                ErrorMessage: errorMessage), CancellationToken.None);
        }
    }

    /// <summary>The tool's JSON for the two results, apart from the reads so it can be tested. 1-14b (third review, 23 Dec):
    /// the ratio used to be 0 when the recent billing was zero or could not be read, which reads as "no exposure". It is
    /// now null with the reason, and the billing figures are null when their read failed.</summary>
    public static string Answer(ArFinancialsResult ar, RecentBilledResult rb, int durationMs)
    {
        var arOutstanding = ar.FirmwideOutstandingCadEquiv;
        var billed90 = rb.Billed90;
        double? ratio = rb.DataLoaded && billed90 > 0.004 ? arOutstanding / billed90 : null;

        var payload = new
        {
            scope = "firm-wide: every job with open AR, active or closed, over the billing of every client job; the Executive Summary's figure counts active jobs in its scope only and reads lower",
            ratio,
            // Null when there is a ratio. When it is set, say it: a ratio that is not given is not an exposure of zero.
            ratioNote = ratio is not null ? null
                : !rb.DataLoaded ? "not known: the read of the recent billing failed, so there is nothing to divide by"
                : "not measurable: there is no positive billing in the last 3 closed periods to divide by",
            arOutstandingCadEquiv = arOutstanding,
            // Row 10652: what the receivables assume that accounting has not confirmed.
            assumptionsNotConfirmed = new[] { FinancialCaveats.AssumeLedgerOnlyInvoicesNotOwed },
            billed90CadEquiv = rb.DataLoaded ? billed90 : (double?)null,
            billed30CadEquiv = rb.DataLoaded ? rb.Billed30 : (double?)null,
            latestPeriod = rb.LatestPeriod,
            periodsUsed = rb.Periods,
            arUsdToCadRate = ar.UsdToCadRate,
            arUsdToCadRateNote = ar.FxNote,
            billedUsdToCadRate = rb.UsdToCadRate,
            billedUsdToCadRateNote = rb.FxNote,
            arDataLoaded = ar.UsdToCadRate > 0,
            billedDataLoaded = rb.DataLoaded,
            methodology =
                "FIRM-WIDE collection exposure. Numerator = ArFinancialsService firmwideOutstandingCadEquiv: AR on every job " +
                "with an open balance, ACTIVE OR CLOSED (CAD-equiv, USA bucket FX-converted). Denominator = RecentBilledService " +
                "Billed90: the billing of every client job over the latest 3 closed periods (period-anchored: whole accounting periods, not a 90-day calendar window: the latest closed month with billing and the two calendar months before it, a month with none counting as zero; Org-bucketed, " +
                "USA -> CAD, each month at the average rate of its own year); the intercompany, staff, partner and overhead jobs are left out of the billing. " +
                "It is not the Executive Summary's collection exposure, which counts only the active jobs in its scope and reads lower " +
                "(21 Dec 2026: 1.85 here, 1.22 on All active, 0.94 on the hot list; 830,551 of the AR was on 37 jobs no longer active). " +
                "Ratio: 1.0 = AR equals 3 periods of billing; higher = receivables are large against recent billing; null = not known or not measurable (see ratioNote), never zero.",
            durationMs,
        };
        return JsonSerializer.Serialize(payload);
    }
}
