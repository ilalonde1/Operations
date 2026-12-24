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
    // 1-9d (third review, 23 Dec): how many such lines, and their size whatever the sign: two that cancel out are still said.
    int CashUnmatchedLines = 0,
    double CashUnmatchedGrossCad = 0.0,
    double CashUnmatchedGrossUsd = 0.0,
    // 1-8a: cash in the figures as posted, with no ledger line behind it. Empty when none.
    string CashNoLedgerLineNote = "",
    // 1-8c (third review, 23 Dec): what Deltek has posted on the cash accounts under a date after today; not in the cash figures. Empty when none.
    string CashPostedAheadNote = "",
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
    // 1-23b (third review, 23 Dec): true when that read worked. With no amount beside it, the account has no entry.
    bool ArDoubtfulAllowanceRead = false,
    // Finding 1: the dividend from KOR's own US company, left out of the three GL figures above.
    double GlOwnDividend12Mo = 0.0,
    // Third review, 23 Dec. D57a: which of the two firm-health reads worked (FirmHealthDataLoaded is both together).
    bool FirmHealthBilledLoaded = true,
    bool FirmHealthLabourLoaded = true,
    // D56c: false when the AR of the projects in scope could not be worked out; ArPayerRows is then empty, which is not "none".
    bool ArPayerRowsLoaded = true)
{
    /// <summary>D57a: the billing that DSO divides by was read. The whole flag false with neither part named (an older
    /// caller) counts as not read.</summary>
    public bool DsoBaseRead() => FirmHealthBilledLoaded && (FirmHealthDataLoaded || !FirmHealthLabourLoaded);

    /// <summary>Both firm-health reads worked: Net Multiplier and Labor Margin can be shown.</summary>
    public bool FirmHealthRead() => FirmHealthDataLoaded && FirmHealthBilledLoaded && FirmHealthLabourLoaded;

    /// <summary>1-25: which firm-health read failed, in words; the three tiles each said "Firm-health dataset unavailable."</summary>
    public string FirmHealthFailure() => (FirmHealthBilledLoaded, FirmHealthLabourLoaded) switch
    {
        (false, false) => FirmHealthResult.FailedBoth,
        (false, true) => FirmHealthResult.FailedBilled,
        (true, false) => FirmHealthResult.FailedLabour,
        _ => "The read of the last 12 months' invoices or timesheet labour cost from Deltek failed",
    };

    /// <summary>The one read of the US dollar rule this load converted on (FxRates; row 10572): the tiles take the words
    /// beside their converted figures from it (the rate, and for a provisional one the days and the last date).</summary>
    public FxRates? Fx { get; init; }

    /// <summary>The words for a balance or a to-date position (FxRates.PositionNote), with a leading space; "" when no read is held.</summary>
    public string FxPositionNote(FxConfiguredUse use = FxConfiguredUse.Billed) => Fx is null ? "" : " " + Fx.PositionNote(use);

    /// <summary>The words for the cash balance: the rate of the year of its latest month, and only that year (in January the
    /// latest month is still December: code review 22 Dec, M3). With a leading space; "" when no read is held.</summary>
    public string FxCashNote() => Fx is null ? "" : " " + Fx.BalanceNote(FxRates.ReadPeriod(CashPeriod).Year, FxConfiguredUse.Cash);   // 3-8: a month that is no period says it has no year
}

public sealed record TrendPayerAmountRow(
    string Wbs1,
    string PayerName,
    double Amount);

internal sealed record CalRow(string Period, DateTime StartDate, DateTime EndDate);
internal sealed record PrAgg(string Period, double Revenue, double Billed, double Ar);
internal sealed record SeriesPeriod(string Period, DateTime EndDate, double Revenue, double Billed, double Ar);
internal sealed record BuiltSeries(List<SeriesPeriod> Periods);

public sealed class ExecutiveSummaryDeltekLoader
{
    private readonly DeltekOdbcOptions _odbcOptions;
    private readonly FinancialsOptions _financialsOptions;
    private readonly CashFinancialsService _cashService;
    private readonly ArFinancialsService _arService;
    private readonly FirmHealthService _firmHealthService;
    private readonly UtilizationService _utilizationService;

    public ExecutiveSummaryDeltekLoader(DeltekOdbcOptions odbcOptions, FinancialsOptions financialsOptions)
    {
        _odbcOptions = odbcOptions ?? throw new ArgumentNullException(nameof(odbcOptions));
        _financialsOptions = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));
        _cashService = new CashFinancialsService(_odbcOptions, _financialsOptions);
        _arService = new ArFinancialsService(_odbcOptions, _financialsOptions);
        _firmHealthService = new FirmHealthService(_odbcOptions, _financialsOptions);
        _utilizationService = new UtilizationService(_odbcOptions, _financialsOptions);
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

        // Note: empty wbs1 list is allowed. Cash and firmwide AR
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

            // ONE read of the US dollar rule for this whole load (FxRates; row 10572): activity converts each year at its own
            // rate (revenue, the P&L, the trailing twelve months); a balance (cash, receivables, the allowance) at the rate
            // of the year its date is in.
            var fx = FxRates.Load(_financialsOptions);
            var billedFxRate = fx.PositionRate();

            // Capture per-loader exceptions in a list the UI surfaces as an amber
            // "Loader Failures" banner. Without this, a loader catch silently
            // returns Empty and the user sees a $0 tile with no clue why
            // (the AR=$0 incident manifested this way).
            var loaderFailures = new List<string>();

            CashFinancialsResult cash;
            var cashOk = true;
            try { cash = _cashService.Load(cn, ct, fx); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load cash data in {Loader}.", nameof(ExecutiveSummaryDeltekLoader));
                cash = CashFinancialsResult.Empty;
                cashOk = false;
                loaderFailures.Add($"Cash: {ex.GetType().Name}: {ex.Message}");
            }

            RevenueLoadResult revenue;
            try { revenue = RevenueLoader.Load(cn, wbs1, fx, ct, _catalog); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load revenue data in {Loader}.", nameof(ExecutiveSummaryDeltekLoader));
                revenue = RevenueLoadResult.Empty;
                loaderFailures.Add($"Revenue: {ex.GetType().Name}: {ex.Message}");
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
            var allowanceRead = false;
            try { allowance = LoadDoubtfulAllowance(cn, billedFxRate, ct); allowanceRead = true; }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load the doubtful accounts allowance in {Loader}.", nameof(ExecutiveSummaryDeltekLoader));
                loaderFailures.Add($"Allowance for doubtful accounts: {ex.GetType().Name}: {ex.Message}");
            }

            FirmHealthResult firmHealth;
            try { firmHealth = _firmHealthService.Load(cn, ar.FirmwideOutstandingCadEquiv, fx, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load firm-health metrics in {Loader}.", nameof(ExecutiveSummaryDeltekLoader));
                firmHealth = FirmHealthResult.Empty;
                loaderFailures.Add($"Net Multiplier / DSO: {ex.GetType().Name}: {ex.Message}");
            }

            GlPnlT12moLoadResult glPnl;
            try { glPnl = GlPnlT12moLoader.Load(cn, _financialsOptions, fx, ct, _catalog); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load GL P&L T12mo summary in {Loader}.", nameof(ExecutiveSummaryDeltekLoader));
                glPnl = GlPnlT12moLoadResult.Empty;
                loaderFailures.Add($"GL Net Income: {ex.GetType().Name}: {ex.Message}");
            }

            // Third review, 23 Dec (class K1): every flag a read leaves false is named on the banner and carried to the tiles
            // by Assemble, which needs no connection, so one check can fail every part (FailedReadPartsClassTests).
            return Assemble(cash, utilization, ar, revenue, firmHealth, glPnl, wbs1, schemaDrift, loaderFailures, cashOk, arOk)
                with { Fx = fx, ArDoubtfulAllowance = allowance, ArDoubtfulAllowanceRead = allowanceRead };
        }, ct);
    }

    /// <summary>1-23a (third review, 23 Dec): the allowance's read, up to this month: an entry already posted to a month still to come
    /// used to be in it.</summary>
    internal string AllowanceSql => $"SELECT Org, SUM(-Amount) FROM [{_catalog}].dbo.GLSummary WHERE LEFT(LTRIM(Account), 4) = '1205' AND Period <= ? GROUP BY Org;";

    /// <summary>1-23b: the allowance from the rows read, CAD-equivalent; null when there is no row, which used to be shown as "an
    /// allowance of $0".</summary>
    internal static double? SumAllowance(IReadOnlyCollection<(string Org, double Amount)> rows, double usdToCadRate)
        => rows.Count == 0 ? null : rows.Sum(r => r.Amount * (OrgFx.IsUsaOrg(r.Org) ? usdToCadRate : 1.0));

    /// <summary>The balance of account 1205, the allowance for doubtful accounts (a credit, returned positive), CAD-equivalent; null when it has no entry.</summary>
    private double? LoadDoubtfulAllowance(OdbcConnection cn, double usdToCadRate, CancellationToken ct)
    {
        using var cmd = cn.CreateCommand();
        cmd.CommandTimeout = SqlTimeouts.Batch;
        cmd.CommandText = AllowanceSql;
        cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = DateTime.Today.ToString("yyyyMM", CultureInfo.InvariantCulture) });
        using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
        using var r = cmd.ExecuteReader();
        var rows = new List<(string Org, double Amount)>();
        while (r.Read())
            rows.Add((ExecutiveSummaryLoaderSupport.GetTrimmed(r, 0), ExecutiveSummaryLoaderSupport.GetDouble(r, 1)));
        return SumAllowance(rows, usdToCadRate);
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
        // D57a / 1-25 (third review): the line says which of the two reads failed, and what it leaves standing.
        Add(firmHealth.DataLoaded, "Net Multiplier / DSO:", firmHealth.NotLoadedReason + (firmHealth.BilledLoaded
            ? "; Net Multiplier and Labor Margin are not shown, DSO is."
            : "; Net Multiplier, Labor Margin and DSO are not shown."));
        Add(glPnl.DataLoaded, "GL Net Income:", "not loaded (the read failed, nothing is posted yet, or the Income Statement table was not found or has no sections).");
        return lines;
    }

    /// <summary>
    /// Class K1 (third review, 23 Dec): one line for every part of a read that came back "not loaded", unless its exception
    /// is already listed. These lines used to be added one by one inside TryLoadAsync, which needs a live connection, so no
    /// test could fail a part; and three parts had no line at all: no bank account (1-9a), the accounting calendar (1-11a),
    /// and a timesheet read that the service caught itself.
    /// </summary>
    internal static IReadOnlyList<string> PartFailures(
        CashFinancialsResult cash, bool cashRead, RevenueLoadResult revenue, UtilizationResult utilization,
        FirmHealthResult firmHealth, GlPnlT12moLoadResult glPnl, IReadOnlyList<string> alreadyListed)
    {
        var lines = new List<string>();
        if (cashRead && !cash.DataLoaded) lines.Add("Cash: " + cash.NotLoadedReason);
        // D55 (Codex 20 Dec): say which reads failed, so the tiles built on them show "unavailable", not zeros.
        if (cashRead && cash.DataLoaded && !cash.OverlayLoaded) lines.Add("Cash: the sub-ledger overlay read failed; cash is GL-only.");
        // D56 (Codex 20 Dec): a part of the revenue read that failed inside the loader is named on the banner too.
        if (!revenue.SeriesLoaded) lines.Add("Revenue: the read of the monthly billing and AR figures failed.");
        if (!revenue.PayerRowsLoaded) lines.Add("Revenue: the per-project breakdown read failed.");
        if (!revenue.RealtimeLoaded) lines.Add("Revenue: the read of the invoices since the last posted month failed.");
        if (!revenue.CalendarLoaded) lines.Add("Revenue: the accounting calendar could not be read, so each period is taken as its calendar month.");
        if (!utilization.DataLoaded && !alreadyListed.Any(m => m.StartsWith("Utilization:", StringComparison.Ordinal)))
            lines.Add("Utilization: the timesheet read failed.");
        if (!utilization.ProjectRowsLoaded && utilization.DataLoaded) lines.Add("Utilization: the per-project breakdown read failed.");
        lines.AddRange(NotLoadedMessages(firmHealth, glPnl, alreadyListed));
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
            issues.Add("Cash Position firmwide is $0 — likely no general ledger entries for the bank accounts counted, or those accounts are written differently in Deltek.");

        if (arRead && Math.Abs(ar.FirmwideOutstandingCadEquiv) <= zeroThreshold)
            issues.Add("AR Outstanding firmwide is $0 — the read likely left every invoice out, or Deltek returned none.");

        // Each of the two reads on its own (D57a): a zero is only suspicious for a read that worked.
        if ((firmHealth.DataLoaded || firmHealth.BilledLoaded) && firmHealth.NetServiceRevenue12Mo <= zeroThreshold)
            issues.Add("Trailing-12mo billed is zero or less — the read left every invoice line out (typically the accounts are written differently in Deltek, or the account list is wrong).");
        if ((firmHealth.DataLoaded || firmHealth.LabourLoaded) && firmHealth.DirectLaborCost12Mo <= zeroThreshold)
            issues.Add("Trailing-12mo Direct Labor Cost is zero or less — the read left every timesheet line out (check the time codes and the overhead project numbers).");

        return issues;
    }

    internal static ExecutiveSummaryDeltekData Assemble(
        CashFinancialsResult cash,
        UtilizationResult utilization,
        ArFinancialsResult ar,
        RevenueLoadResult revenue,
        FirmHealthResult firmHealth,
        GlPnlT12moLoadResult glPnl,
        IReadOnlyList<string> scopedWbs1,
        IReadOnlyList<string> schemaDrift,
        IReadOnlyList<string> loaderFailures,
        bool cashRead,
        bool arRead)
    {
        // 1-9a (third review): a cash result that says "not loaded" (no bank account) is a failed cash read for every tile.
        var cashLoaded = cashRead && cash.DataLoaded;
        var combinedFailures = loaderFailures.ToList();
        combinedFailures.AddRange(PartFailures(cash, cashRead, revenue, utilization, firmHealth, glPnl, combinedFailures));
        // Fold Type-3 silent-zero issues into the loader-failures banner.
        combinedFailures.AddRange(DetectSuspiciousZeros(cash, ar, firmHealth, cashLoaded, arRead));

        // D56c (third review): a failure here used to leave an empty list, which reads "no project owes anything". It is
        // now flagged, named on the banner, and the trends say the rows could not be worked out.
        var scopedArOutstanding = 0.0;
        IReadOnlyList<TrendPayerAmountRow> arPayerRows;
        var arPayerRowsLoaded = true;
        try
        {
            if (scopedWbs1.Count > 0)
            {
                var wbs1Set = new HashSet<string>(scopedWbs1, StringComparer.OrdinalIgnoreCase);
                scopedArOutstanding = ar.ProjectRows
                    .Where(r => wbs1Set.Contains((r.Wbs1 ?? string.Empty).Trim()))
                    .Sum(r => r.Total);
            }
            arPayerRows = ScopedArPayerRows(ar.ProjectRows, scopedWbs1, revenue.PayerByWbs);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to build AR payer breakdown in {Loader}.", nameof(ExecutiveSummaryDeltekLoader));
            scopedArOutstanding = 0.0;
            arPayerRows = new List<TrendPayerAmountRow>();
            arPayerRowsLoaded = false;
            combinedFailures.Add("AR: the receivables of the projects in scope could not be worked out from the rows read, so the two trends do not list them. The firm-wide AR tiles are not affected.");
        }

        return Data() with
        {
            ArLoaded = arRead,
            CashLoaded = cashLoaded,
            ArPayerRowsLoaded = arPayerRowsLoaded,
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
            CashUnmatchedLines = cash.Unmatched.Lines,
            CashUnmatchedGrossCad = cash.Unmatched.GrossCad,
            CashUnmatchedGrossUsd = cash.Unmatched.GrossUsd,
            CashNoLedgerLineNote = cash.PostedNoLedgerLineNote(),
            CashPostedAheadNote = cash.PostedAhead.Note(),
            // D57 (Codex 20 Dec), D57a (third review)
            FirmHealthFromPeriod = firmHealth.FromPeriod,
            FirmHealthToPeriod = firmHealth.ToPeriod,
            FirmHealthBilledLoaded = firmHealth.DataLoaded || firmHealth.BilledLoaded,
            FirmHealthLabourLoaded = firmHealth.DataLoaded || firmHealth.LabourLoaded,
        };

        ExecutiveSummaryDeltekData Data() => new ExecutiveSummaryDeltekData(
            cash.CombinedCadEquivalent, cash.Cad, cash.Usa, cash.Bcc, cash.UsdToCadRate, cash.Period, cash.History, cash.PerAccount,
            utilization.Pct, utilization.BillableHours, utilization.TotalHours, utilization.ProjectRows,
            ar.Outstanding, scopedArOutstanding, ar.Over60,
            ar.FirmwideOutstandingCadEquiv, ar.FirmwideOver60CadEquiv,
            ar.FirmwideOutstandingCad, ar.FirmwideOutstandingUsa, ar.UsdToCadRate,
            ar.ProjectRows, ar.InvoiceRows,
            revenue.Revenue30, revenue.Revenue90, revenue.Billed30, revenue.Billed90,
            revenue.RevenuePayerRows, revenue.BilledPayerRows, arPayerRows,
            revenue.Series.Periods.Select(p => p.Revenue).ToArray(),
            revenue.Series.Periods.Select(p => p.Billed).ToArray(),
            revenue.Series.Periods.Select(p => p.Ar).ToArray(),
            schemaDrift,
            LedgerArInvoicedSinceLatestPosted: revenue.LedgerArInvoicedSinceLatestPosted,
            LedgerArInvoicedSincePeriod: revenue.LedgerArInvoicedSincePeriod,
            NetServiceRevenue12Mo: firmHealth.NetServiceRevenue12Mo,
            DirectLaborCost12Mo: firmHealth.DirectLaborCost12Mo,
            NetMultiplier: firmHealth.NetMultiplier ?? 0.0,   // the tiles test the base before they show it (D57c)
            NetProfit12Mo: firmHealth.NetProfit12Mo,
            DaysSalesOutstanding: firmHealth.DaysSalesOutstanding ?? 0.0,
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
