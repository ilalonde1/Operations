#nullable enable
#pragma warning disable SA1649
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Odbc;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
using Kor.Operations.Financials.Loaders;
using Serilog;

namespace Kor.Operations.Financials;

public sealed record ExecutiveSummaryDeltekData(
    double CashTotal,
    double CashCombinedCadEquivalent,
    double CashCad,
    double CashUsa,
    double CashBcc,
    double CashUsdToCadRate,
    string CashPeriod,
    IReadOnlyList<CashHistoryPoint> CashHistory,
    IReadOnlyList<CashAccountBalanceRow> CashPerAccount,
    double UtilizationPct30,
    double UtilizationBillableHours30,
    double UtilizationTotalHours30,
    IReadOnlyList<UtilizationProjectRow> UtilizationProjectRows,
    double ArOutstanding,
    double ArScopedOutstanding,
    double ArOver60,
    double ArFirmwideOutstanding,
    double ArFirmwideOver60,
    double ArFirmwideOutstandingCad,
    double ArFirmwideOutstandingUsa,
    double ArFirmwideUsdToCadRate,
    IReadOnlyList<ArProjectOutstandingRow> ArProjectRows,
    IReadOnlyList<ArInvoiceOutstandingRow> ArInvoiceRows,
    double WipUnbilled,
    double WipOverbilled,
    double WipUnbilledNet,
    string WipUnbilledPeriod,
    IReadOnlyList<WipProjectBreakdownRow> WipProjectRows,
    double FirmWipUnbilled,
    double FirmWipOverbilled,
    double FirmWipNet,
    double Revenue30,
    double Revenue90,
    double Billed30,
    double Billed90,
    IReadOnlyList<TrendPayerAmountRow> RevenuePayerRows,
    IReadOnlyList<TrendPayerAmountRow> BilledPayerRows,
    IReadOnlyList<TrendPayerAmountRow> ArPayerRows,
    double[] RevenueSeries,
    double[] BilledSeries,
    double[] ArSeries,
    bool RevenueGenerationDetected,
    bool WipDataLoaded,
    IReadOnlyList<string>? SchemaDriftMessages = null,
    double LedgerArInvoicedSinceLatestPosted = 0.0,
    int LedgerArInvoicedSincePeriod = 0,
    double NetServiceRevenue12Mo = 0.0,
    double DirectLaborCost12Mo = 0.0,
    double NetMultiplier = 0.0,
    double NetProfit12Mo = 0.0,
    double DaysSalesOutstanding = 0.0,
    bool FirmHealthDataLoaded = false,
    IReadOnlyList<string>? LoaderFailureMessages = null,
    // D55 (Codex 20 Dec): whether the AR and cash reads succeeded. A failed read used to arrive as zeros, so AR
    // showed $0, liquidity was cash alone, DSO was 0 and the alert said there was no old AR.
    bool ArLoaded = true,
    bool CashLoaded = true,
    // D56 (Codex 20 Dec), same pattern as D55: the revenue series, its project breakdowns, the real-time LedgerAR
    // overlay and the utilization totals / breakdown each say whether they were read. A failure used to arrive as
    // zeros: two zero series were "aligned", a failed overlay showed $0 since a period, and no hours looked like none.
    bool RevenueLoaded = true,
    bool RevenuePayerRowsLoaded = true,
    bool RealtimeOverlayLoaded = true,
    bool UtilizationLoaded = true,
    bool UtilizationRowsLoaded = true,
    // D59/D60 (Codex 20 Dec): the sub-ledger overlay inside the cash figures (CAD-equivalent), and whether it was read.
    double CashOverlayCadEquivalent = 0.0,
    bool CashOverlayLoaded = true,
    // Ledger lines on a cash account that match no single bank account, CAD and USD apart (row 10464).
    double CashUnmatchedCad = 0.0,
    double CashUnmatchedUsd = 0.0,
    // D57 (Codex 20 Dec): the 12 whole months the Net Multiplier / DSO / labor margin cover (yyyyMM, inclusive).
    int FirmHealthFromPeriod = 0,
    int FirmHealthToPeriod = 0,
    // Phase 12-5a: split the firmwide AR Outstanding into invoices currently
    // tied to a non-Resolved Mcp.CollectionsCase ("InCollections") vs the
    // rest ("Regular"). Both are CAD-equivalent. When the caller didn't
    // hand in an active-invoice set (legacy callers), both stay at zero
    // and consumers should keep falling back to ArFirmwideOutstanding.
    double ArFirmwideOutstandingInCollections = 0.0,
    double ArFirmwideOutstandingRegular = 0.0,
    double GlRevenue12Mo = 0.0,
    double GlExpenses12Mo = 0.0,
    double GlNetIncome12Mo = 0.0,
    int GlPnlFromPeriod = 0,
    int GlPnlToPeriod = 0,
    int? GlPnlMaxPostedPeriod = null,
    bool GlPnlDataLoaded = false,
    // The period of the series' last point: the last CLOSED period, so the open month's activity is not in it.
    string SeriesLatestPeriod = "",
    // D12 (Codex 20 Dec): set (by ExecutiveSummaryService) when the active-collections-case lookup did not run, so the
    // in-collections split above is unknown, not zero. Null = the lookup ran (an empty set is a known zero).
    string? CollectionsSplitUnknownReason = null,
    // Finding 6 (row 10464): the allowance for doubtful accounts (GL account 1205), CAD-equivalent; null = not read.
    double? ArDoubtfulAllowance = null,
    // Finding 1: the dividend from KOR's own US company, left out of the three GL figures above.
    double GlOwnDividend12Mo = 0.0);

public sealed record TrendPayerAmountRow(
    string Wbs1,
    string PayerName,
    double Amount);

internal sealed record CalRow(string Period, DateTime StartDate, DateTime EndDate);
internal sealed record PrAgg(string Period, double Revenue, double Billed, double Ar, double UnbilledNet, double UnbilledEarned, double Overbilled);
internal sealed record SeriesPeriod(string Period, DateTime EndDate, double Revenue, double Billed, double Ar, double UnbilledNet, double UnbilledEarned, double Overbilled);
internal sealed record BuiltSeries(List<SeriesPeriod> Periods, double LatestUnbilledEarned, double LatestOverbilled, double LatestUnbilledNet, string LatestPeriod);

public sealed class ExecutiveSummaryDeltekLoader
{
    private readonly DeltekOdbcOptions _odbcOptions;
    private readonly FinancialsOptions _financialsOptions;
    private readonly CashFinancialsService _cashService;
    private readonly ArFinancialsService _arService;
    private readonly FirmHealthService _firmHealthService;
    private readonly UtilizationService _utilizationService;
    private readonly WipFinancialsService _wipService;

    public ExecutiveSummaryDeltekLoader(DeltekOdbcOptions odbcOptions, FinancialsOptions financialsOptions)
    {
        _odbcOptions = odbcOptions ?? throw new ArgumentNullException(nameof(odbcOptions));
        _financialsOptions = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));
        _cashService = new CashFinancialsService(_odbcOptions, _financialsOptions);
        _arService = new ArFinancialsService(_odbcOptions, _financialsOptions);
        _firmHealthService = new FirmHealthService(_odbcOptions, _financialsOptions);
        _utilizationService = new UtilizationService(_odbcOptions, _financialsOptions);
        _wipService = new WipFinancialsService(_odbcOptions, _financialsOptions);
        // D69 (Codex 20 Dec): this loader's catalog, resolved once (blank = the KOR default, like every Business service),
        // and passed to RevenueLoader and GlPnlT12moLoader. A blank option used to inherit another loader's override.
        _catalog = DeltekCatalogValidator.ResolveCatalog(odbcOptions.Catalog);
    }

    private readonly string _catalog;

    /// <summary>D69: the catalog this loader reads (for tests and logging).</summary>
    internal string Catalog => _catalog;

    public Task<ExecutiveSummaryDeltekData?> TryLoadAsync(IEnumerable<string> wbs1List, CancellationToken ct)
        => TryLoadAsync(wbs1List, activeCaseInvoices: null, ct);

    // Phase 12-5a: caller can pass an active-collections-case invoice set to
    // get the AR Outstanding split (Regular vs InCollections). Existing
    // callers using the no-set overload above continue to get legacy behavior
    // with both new fields zeroed.
    public Task<ExecutiveSummaryDeltekData?> TryLoadAsync(
        IEnumerable<string> wbs1List,
        IReadOnlySet<(string Wbs1, string Invoice)>? activeCaseInvoices,
        CancellationToken ct)
    {
        var wbs1 = (wbs1List ?? Array.Empty<string>())
            .Select(s => (s ?? string.Empty).Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Note: empty wbs1 list is allowed. Cash, firmwide AR, and firmwide WIP-draft
        // do not depend on a project list — losing all of them when scope filters to
        // zero projects would silently hide the firm's headline financials.

        return Task.Run<ExecutiveSummaryDeltekData?>(() =>
        {
            using var ctxWbs1 = Serilog.Context.LogContext.PushProperty("Wbs1Count", wbs1.Count);
            using var ctxCatalog = Serilog.Context.LogContext.PushProperty("Catalog", _catalog);

            using var cn = OpenConnection();
            cn.Open();

            // Preflight: verify the columns the loaders depend on still exist
            // in the live catalog. Memoized per-process per-catalog, so this
            // adds one round-trip on first load and zero on subsequent calls.
            IReadOnlyList<string> schemaDrift;
            try
            {
                // sync-over-async OK: enclosing method runs inside Task.Run, off UI thread.
                schemaDrift = DeltekSchemaValidator
                    .ValidateAsync(cn, _catalog, ct)
                    .GetAwaiter().GetResult();
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                // D91 (Codex 20 Dec): a check that could not run is UNKNOWN - the validator's own "(schema check could not
                // run" entry, which the banner shows as such - never an empty list (clean).
                Log.Warning(ex, "Schema validation could not run in {Loader}; status unknown.", nameof(ExecutiveSummaryDeltekLoader));
                schemaDrift = new[] { $"{DeltekSchemaValidator.CheckFailedPrefix}: {ex.GetType().Name}: {ex.Message})" };
            }

            // Two FX rates are tracked separately so cash-on-hand FX can diverge from
            // billed-revenue FX if needed: Cash uses Financials.Cash.UsdToCadRate; AR/
            // revenue/WIP and project rollups elsewhere use Financials.Billed.UsdToCadRate.
            // They default to the same value but can be configured independently.
            var billedFxRate = OrgFx.ParseUsdToCadRate(_financialsOptions.BilledUsdToCadRate);

            // Capture per-loader exceptions in a list the UI surfaces as an amber
            // "Loader Failures" banner. Without this, a loader catch silently
            // returns Empty and the user sees a $0 tile with no clue why
            // (the AR=$0 and WIP=$0 incidents both manifested this way).
            var loaderFailures = new List<string>();

            CashFinancialsResult cash;
            var cashOk = true;
            try { cash = _cashService.Load(cn, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load cash data in {Loader}.", nameof(ExecutiveSummaryDeltekLoader));
                cash = CashFinancialsResult.Empty;
                cashOk = false;
                loaderFailures.Add($"Cash: {ex.GetType().Name}: {ex.Message}");
            }

            RevenueLoadResult revenue;
            try { revenue = RevenueLoader.Load(cn, wbs1, billedFxRate, ct, _catalog); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load revenue data in {Loader}.", nameof(ExecutiveSummaryDeltekLoader));
                revenue = RevenueLoadResult.Empty;
                loaderFailures.Add($"Revenue: {ex.GetType().Name}: {ex.Message}");
            }
            // D56 (Codex 20 Dec): a part of the revenue read that failed inside the loader is named on the banner too.
            if (!revenue.SeriesLoaded) loaderFailures.Add("Revenue: the PRSummaryMain series read failed.");
            if (!revenue.PayerRowsLoaded) loaderFailures.Add("Revenue: the per-project breakdown read failed.");
            if (!revenue.RealtimeLoaded) loaderFailures.Add("Revenue: the real-time LedgerAR read failed.");

            // D70 (Codex 20 Dec): the WIP tile is hidden (ExecutiveSummaryService.HideUnbilledEarned), so its read is
            // not run; the data says "not loaded" rather than carrying a firm-wide read nobody sees.
            WipFinancialsResult wip = WipFinancialsResult.Empty;
            if (!ExecutiveSummaryService.HideUnbilledEarned)
            {
                try { wip = _wipService.Load(cn, wbs1, billedFxRate, ct); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to load WIP data in {Loader}.", nameof(ExecutiveSummaryDeltekLoader));
                    wip = WipFinancialsResult.Empty;
                    loaderFailures.Add($"WIP: {ex.GetType().Name}: {ex.Message}");
                }
            }

            UtilizationResult utilization;
            try { utilization = _utilizationService.Load(cn, wbs1, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load utilization data in {Loader}.", nameof(ExecutiveSummaryDeltekLoader));
                utilization = UtilizationResult.Empty;
                loaderFailures.Add($"Utilization: {ex.GetType().Name}: {ex.Message}");
            }
            if (!utilization.ProjectRowsLoaded && utilization.DataLoaded) loaderFailures.Add("Utilization: the per-project breakdown read failed.");

            ArFinancialsResult ar;
            var arOk = true;
            try { ar = _arService.Load(cn, wbs1, billedFxRate, activeCaseInvoices, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load AR data in {Loader}.", nameof(ExecutiveSummaryDeltekLoader));
                ar = ArFinancialsResult.Empty;
                arOk = false;
                loaderFailures.Add($"AR: {ex.GetType().Name}: {ex.Message}");
            }

            double? allowance = null;
            try { allowance = LoadDoubtfulAllowance(cn, billedFxRate, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load the doubtful accounts allowance in {Loader}.", nameof(ExecutiveSummaryDeltekLoader));
                loaderFailures.Add($"Allowance for doubtful accounts: {ex.GetType().Name}: {ex.Message}");
            }

            FirmHealthResult firmHealth;
            try { firmHealth = _firmHealthService.Load(cn, ar.FirmwideOutstandingCadEquiv, billedFxRate, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load firm-health metrics in {Loader}.", nameof(ExecutiveSummaryDeltekLoader));
                firmHealth = FirmHealthResult.Empty;
                loaderFailures.Add($"Net Multiplier / DSO: {ex.GetType().Name}: {ex.Message}");
            }

            GlPnlT12moLoadResult glPnl;
            try { glPnl = GlPnlT12moLoader.Load(cn, _financialsOptions, billedFxRate, ct, _catalog); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load GL P&L T12mo summary in {Loader}.", nameof(ExecutiveSummaryDeltekLoader));
                glPnl = GlPnlT12moLoadResult.Empty;
                loaderFailures.Add($"GL Net Income: {ex.GetType().Name}: {ex.Message}");
            }

            loaderFailures.AddRange(NotLoadedMessages(firmHealth, glPnl, loaderFailures));

            // D55 (Codex 20 Dec): say which reads failed, so the tiles built on them show "unavailable", not zeros.
            if (cashOk && !cash.OverlayLoaded) loaderFailures.Add("Cash: the sub-ledger overlay read failed; cash is GL-only.");
            return Assemble(cash, utilization, ar, wip, revenue, firmHealth, glPnl, wbs1, schemaDrift, loaderFailures, cashOk, arOk)
                with
                {
                    ArLoaded = arOk,
                    ArDoubtfulAllowance = allowance,
                    CashLoaded = cashOk,
                    // D56 (Codex 20 Dec)
                    RevenueLoaded = revenue.SeriesLoaded,
                    RevenuePayerRowsLoaded = revenue.PayerRowsLoaded,
                    RealtimeOverlayLoaded = revenue.RealtimeLoaded,
                    UtilizationLoaded = utilization.DataLoaded,
                    UtilizationRowsLoaded = utilization.ProjectRowsLoaded,
                    // D59/D60 (Codex 20 Dec)
                    CashOverlayCadEquivalent = cash.UnpostedOverlay.Cad + (cash.UnpostedOverlay.Usa * cash.UsdToCadRate) + cash.UnpostedOverlay.Bcc,
                    CashOverlayLoaded = cash.OverlayLoaded,
                    CashUnmatchedCad = cash.UnmatchedCad,
                    CashUnmatchedUsd = cash.UnmatchedUsd,
                    // D57 (Codex 20 Dec)
                    FirmHealthFromPeriod = firmHealth.FromPeriod,
                    FirmHealthToPeriod = firmHealth.ToPeriod,
                };
        }, ct);
    }

    /// <summary>The balance of account 1205, the allowance for doubtful accounts (a credit, returned positive), CAD-equivalent.</summary>
    private double LoadDoubtfulAllowance(OdbcConnection cn, double usdToCadRate, CancellationToken ct)
    {
        using var cmd = cn.CreateCommand();
        cmd.CommandTimeout = SqlTimeouts.Batch;
        cmd.CommandText = $"SELECT Org, SUM(-Amount) FROM [{_catalog}].dbo.GLSummary WHERE LEFT(LTRIM(Account), 4) = '1205' GROUP BY Org;";
        using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
        using var r = cmd.ExecuteReader();
        var total = 0.0;
        while (r.Read())
            total += ExecutiveSummaryLoaderSupport.GetDouble(r, 1) * (OrgFx.IsUsaOrg(ExecutiveSummaryLoaderSupport.GetTrimmed(r, 0)) ? usdToCadRate : 1.0);
        return total;
    }

    private OdbcConnection OpenConnection()
    {
        var dsn = string.IsNullOrWhiteSpace(_odbcOptions.Dsn) ? "Deltek" : _odbcOptions.Dsn;
        var user = _odbcOptions.User ?? string.Empty;
        var pwd = _odbcOptions.Password ?? string.Empty;
        var factory = new VpOdbcDsnFactory(dsn, user, pwd, () => new Dictionary<string, string>());
        return factory.Create();
    }

    /// <summary>Second review 21 Dec, E2: these two loaders catch their own failures and return "not loaded", so nothing named
    /// them on the banner. One line each, unless the exception is already listed.</summary>
    internal static IReadOnlyList<string> NotLoadedMessages(FirmHealthResult firmHealth, GlPnlT12moLoadResult glPnl, IReadOnlyList<string> alreadyListed)
    {
        var lines = new List<string>();
        void Add(bool loaded, string name, string why)
        {
            if (!loaded && !alreadyListed.Any(m => m.StartsWith(name, StringComparison.Ordinal))) lines.Add(name + " " + why);
        }
        Add(firmHealth.DataLoaded, "Net Multiplier / DSO:", "the billed or labor-cost read failed; Labor Margin is affected too.");
        Add(glPnl.DataLoaded, "GL Net Income:", "not loaded (the read failed, nothing is posted yet, or the Income Statement table was not found or has no sections).");
        return lines;
    }

    /// <summary>
    /// Type-3 silent-zero detection: a loader can return cleanly (no exception)
    /// but produce all zeros when its predicate filtered every row out.
    /// Examples already burned us this sprint: AR=$0 from SQL contamination
    /// (Batch 5), Net Multiplier=0.00 from the .00 account-format mismatch
    /// (Batches 21–23). For tiles where firmwide $0 is structurally
    /// implausible at a 50-person AEC firm, flag it on the same banner that
    /// surfaces loader exceptions. Only for a read that worked (E1, second review 21 Dec): a failed one is already named,
    /// and a negative balance is not "$0".
    /// </summary>
    private static List<string> DetectSuspiciousZeros(
        CashFinancialsResult cash,
        ArFinancialsResult ar,
        FirmHealthResult firmHealth,
        bool cashRead,
        bool arRead)
    {
        var issues = new List<string>();
        const double zeroThreshold = AnalyticsThresholds.RoundingDollarFloor;

        if (cashRead && Math.Abs(cash.CombinedCadEquivalent) <= zeroThreshold)
            issues.Add("Cash Position firmwide is $0 — likely no GLSummary entries for whitelisted bank accounts, or whitelist/format mismatch.");

        if (arRead && Math.Abs(ar.FirmwideOutstandingCadEquiv) <= zeroThreshold)
            issues.Add("AR Outstanding firmwide is $0 — predicate likely filtered every row (SQL contamination, missing column, or empty AR table).");

        if (firmHealth.DataLoaded)
        {
            if (firmHealth.NetServiceRevenue12Mo <= zeroThreshold)
                issues.Add("Trailing-12mo billed is $0 — LedgerAR predicate filtered every row (typically the Account-format trap or wrong account list).");
            if (firmHealth.DirectLaborCost12Mo <= zeroThreshold)
                issues.Add("Trailing-12mo Direct Labor Cost is $0 — tkDetail predicate filtered every row (check LaborCode/WBS1 overhead filters).");
        }

        return issues;
    }

    private static ExecutiveSummaryDeltekData Assemble(
        CashFinancialsResult cash,
        UtilizationResult utilization,
        ArFinancialsResult ar,
        WipFinancialsResult wip,
        RevenueLoadResult revenue,
        FirmHealthResult firmHealth,
        GlPnlT12moLoadResult glPnl,
        IReadOnlyList<string> scopedWbs1,
        IReadOnlyList<string> schemaDrift,
        IReadOnlyList<string> loaderFailures,
        bool cashRead,
        bool arRead)
    {
        // Fold Type-3 silent-zero issues into the loader-failures banner.
        var combinedFailures = loaderFailures.ToList();
        combinedFailures.AddRange(DetectSuspiciousZeros(cash, ar, firmHealth, cashRead, arRead));
        var scopedArOutstanding = 0.0;
        if (scopedWbs1.Count > 0)
        {
            var wbs1Set = new HashSet<string>(scopedWbs1, StringComparer.OrdinalIgnoreCase);
            scopedArOutstanding = ar.ProjectRows
                .Where(r => wbs1Set.Contains((r.Wbs1 ?? string.Empty).Trim()))
                .Sum(r => r.Total);
        }

        IReadOnlyList<TrendPayerAmountRow> arPayerRows;
        try
        {
            arPayerRows = ScopedArPayerRows(ar.ProjectRows, scopedWbs1, revenue.PayerByWbs);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to build AR payer breakdown in {Loader}.", nameof(ExecutiveSummaryDeltekLoader));
            arPayerRows = new List<TrendPayerAmountRow>();
        }

        return new ExecutiveSummaryDeltekData(
            cash.Total, cash.CombinedCadEquivalent, cash.Cad, cash.Usa, cash.Bcc, cash.UsdToCadRate, cash.Period, cash.History, cash.PerAccount,
            utilization.Pct, utilization.BillableHours, utilization.TotalHours, utilization.ProjectRows,
            ar.Outstanding, scopedArOutstanding, ar.Over60,
            ar.FirmwideOutstandingCadEquiv, ar.FirmwideOver60CadEquiv,
            ar.FirmwideOutstandingCad, ar.FirmwideOutstandingUsa, ar.UsdToCadRate,
            ar.ProjectRows, ar.InvoiceRows,
            wip.WipUnbilled, wip.WipOverbilled, wip.WipUnbilledNet, wip.WipUnbilledPeriod, wip.WipProjectRows,
            wip.FirmWipUnbilled, wip.FirmWipOverbilled, wip.FirmWipNet,
            revenue.Revenue30, revenue.Revenue90, revenue.Billed30, revenue.Billed90,
            revenue.RevenuePayerRows, revenue.BilledPayerRows, arPayerRows,
            revenue.Series.Periods.Select(p => p.Revenue).ToArray(),
            revenue.Series.Periods.Select(p => p.Billed).ToArray(),
            revenue.Series.Periods.Select(p => p.Ar).ToArray(),
            wip.RevenueGenerationDetected,
            wip.DataLoaded,
            schemaDrift,
            LedgerArInvoicedSinceLatestPosted: revenue.LedgerArInvoicedSinceLatestPosted,
            LedgerArInvoicedSincePeriod: revenue.LedgerArInvoicedSincePeriod,
            NetServiceRevenue12Mo: firmHealth.NetServiceRevenue12Mo,
            DirectLaborCost12Mo: firmHealth.DirectLaborCost12Mo,
            NetMultiplier: firmHealth.NetMultiplier,
            NetProfit12Mo: firmHealth.NetProfit12Mo,
            DaysSalesOutstanding: firmHealth.DaysSalesOutstanding,
            FirmHealthDataLoaded: firmHealth.DataLoaded,
            LoaderFailureMessages: combinedFailures,
            ArFirmwideOutstandingInCollections: ar.FirmwideOutstandingInCollectionsCadEquiv,
            ArFirmwideOutstandingRegular: ar.FirmwideOutstandingRegularCadEquiv,
            GlRevenue12Mo: glPnl.Revenue12Mo,
            GlExpenses12Mo: glPnl.Expenses12Mo,
            GlNetIncome12Mo: glPnl.NetIncome12Mo,
            GlPnlFromPeriod: glPnl.FromPeriod,
            GlPnlToPeriod: glPnl.ToPeriod,
            GlPnlMaxPostedPeriod: glPnl.MaxPostedPeriod,
            GlPnlDataLoaded: glPnl.DataLoaded,
            GlOwnDividend12Mo: glPnl.OwnDividend12Mo,
            SeriesLatestPeriod: revenue.Series.Periods.Count == 0 ? "" : revenue.Series.Periods[^1].Period);
    }

    /// <summary>
    /// The AR trend's payer rows, limited to the projects its headline sums. Before 18 Oct 2026 they were firmwide, so
    /// "all active projects" listed inactive 31103-01 ($502k, last invoiced Feb 2024) as its top payer. Firmwide AR,
    /// inactive projects included, stays on the AR Outstanding tile and its drilldown.
    /// </summary>
    internal static IReadOnlyList<TrendPayerAmountRow> ScopedArPayerRows(
        IEnumerable<ArProjectOutstandingRow> projectRows,
        IReadOnlyCollection<string> scopedWbs1,
        IReadOnlyDictionary<string, string> payerByWbs)
    {
        var wbs1Set = new HashSet<string>(scopedWbs1, StringComparer.OrdinalIgnoreCase);
        return projectRows
            .Where(r => wbs1Set.Contains((r.Wbs1 ?? string.Empty).Trim()))
            .Where(r => Math.Abs(r.Total) > AnalyticsThresholds.RoundingDollarFloor)
            .Select(r =>
            {
                var key = (r.Wbs1 ?? string.Empty).Trim();
                payerByWbs.TryGetValue(key, out var payer);
                payer = string.IsNullOrWhiteSpace(payer) ? key : payer.Trim();
                return new TrendPayerAmountRow(key, payer, r.Total);
            })
            .OrderByDescending(r => r.Amount)
            .ThenBy(r => r.PayerName, StringComparer.OrdinalIgnoreCase)
            // D63 (Codex 20 Dec): no top-250 cut: the trends look projects up across lists by key, and a cut one read as $0.
            .ToList();
    }
}

internal static class ExecutiveSummaryLoaderSupport
{
    // D69 (Codex 20 Dec): read-only default, for the live integration tests. Each loader passes its own resolved catalog;
    // this used to be set by every constructor, so the last loader built decided the catalog of all of them.
    internal static string Catalog { get; } = "C0000052267P_1_KOR00000000";

    /// <summary>
    /// Chunk size for WBS1 IN-list parameters across Deltek ODBC queries.
    /// SQL Server allows up to 2100 parameters per batch; 80 keeps us well
    /// under that ceiling with headroom for additional parameters (date
    /// ranges, org filters, table joins) that some queries layer on top.
    /// </summary>
    internal const int OdbcParameterChunkSize = 80;

    internal static string GetTrimmed(IDataRecord r, int i)
        => DataReaderHelpers.GetTrimmed(r, i);

    internal static DateTime GetDate(IDataRecord r, int i)
    {
        if (r.IsDBNull(i)) return DateTime.MinValue;
        var v = r.GetValue(i);
        if (v is DateTime dt) return dt.Date;
        if (DateTime.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed))
            return parsed.Date;
        return DateTime.MinValue;
    }

    internal static DateTime? GetDateOrNull(IDataRecord r, int i)
    {
        if (r.IsDBNull(i)) return null;
        var d = GetDate(r, i);
        return d == DateTime.MinValue ? null : d;
    }

    internal static DateTime? MergeOldest(DateTime? a, DateTime? b)
    {
        if (a == null) return b;
        if (b == null) return a;
        return a.Value <= b.Value ? a : b;
    }

    internal static double GetDouble(IDataRecord r, int i)
        => DataReaderHelpers.GetDouble(r, i);

    internal static string MakeInListPlaceholders(int count)
        => string.Join(", ", Enumerable.Repeat("?", count));

    internal static void AddInListParameters(OdbcCommand cmd, List<string> vals)
    {
        foreach (var v in vals)
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = v });
    }

    internal static IEnumerable<List<T>> Chunk<T>(List<T> src, int size)
    {
        for (var i = 0; i < src.Count; i += size)
            yield return src.GetRange(i, Math.Min(size, src.Count - i));
    }
}
