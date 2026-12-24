#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.Data;
using Serilog;
namespace Kor.Operations.Financials
{
    // Public delegate signature so the (internal) CollectionsClient stays
    // hidden behind a closure registered in the composition module — the
    // public ExecutiveSummaryService never references the internal type.
    public delegate Task<IReadOnlySet<(string Wbs1, string Invoice)>?> ActiveCollectionsInvoiceProvider(CancellationToken ct);

    public enum ScopeKind
    {
        None,
        Firmwide,
        Scoped
    }

    public sealed class ExecutiveSummaryService
    {
        private ExecutiveSummaryResult? _cache;
        private DateTimeOffset _cacheAt;
        private string? _cacheScope;
        private FinancialsSnapshot? _cacheSnapshot;
        private readonly object _cacheLock = new();
        // 5 min: long enough to make tab-switching instant (the dominant access
        // pattern for executives glancing at the dashboard) without serving
        // stale numbers during a working session. Click Refresh to force-bypass.
        private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);

        // D55 (Codex 20 Dec) and C3-N1..N3 (row 10464): the one wording every tile and trend built on a failed AR read uses.
        private const string ArReadFailed = "The AR read from Deltek failed";

        /// <summary>D56c (third review, 23 Dec): the AR was read, but the rows of the projects in scope could not be worked out.</summary>
        private const string ArRowsNotWorkedOut = "The receivables of the projects in scope could not be worked out from what Deltek returned";

        /// <summary>The three firm-health tiles when the Deltek data as a whole is missing (the load itself failed).</summary>
        private const string FirmHealthNotLoaded = "Deltek's figures were not loaded, so the last 12 months' invoices and labour cost are not known. Try Refresh.";

        /// <summary>D60: the caveat of every tile built on cash whose sub-ledger read failed (Cash Position, Liquidity).</summary>
        private static string CashGlOnlyText(ExecutiveSummaryDeltekData d) => string.Format(CultureInfo.CurrentCulture,
            "GL ONLY: what Deltek's GL summary holds, up to {0}. The ledgers could not be read, so receipts and payments not yet in the GL summary are left out.",
            PrSummaryPeriod.Label(d.CashPeriod));

        /// <summary>Row 10464: ledger lines on a cash account that match no single bank account, CAD and USD apart; empty when none.
        /// 1-9d (third review, 23 Dec): lines that cancel out (+100 and -100) are said too, with their size; they read as none.</summary>
        internal static string CashUnmatchedText(ExecutiveSummaryDeltekData d)
        {
            var parts = new[] { (Code: "CAD", Net: d.CashUnmatchedCad, Gross: d.CashUnmatchedGrossCad), (Code: "USD", Net: d.CashUnmatchedUsd, Gross: d.CashUnmatchedGrossUsd) }
                .Where(p => Math.Max(Math.Abs(p.Net), p.Gross) > AnalyticsThresholds.RoundingDollarFloor)
                .Select(p => string.Format(CultureInfo.CurrentCulture,
                    p.Gross - Math.Abs(p.Net) > AnalyticsThresholds.RoundingDollarFloor ? "{0} {1:N0} net, of {2:N0} in and out" : "{0} {1:N0}", p.Code, p.Net, p.Gross));
            var amounts = string.Join(" and ", parts);
            return amounts.Length == 0 ? "" : $"  Ledger lines not matched to a bank account: {amounts} (last {CashFinancialsService.OverlayPeriods} GL periods).";
        }

        /// <summary>1-21b, 1-44b (third review, 23 Dec): what every figure that holds cash has to say of it, in one place, so that Liquidity
        /// says what Cash Position does: the lines matched to no account, what is posted ahead, what is posted with no ledger
        /// line, the balance date's rate and the account 1120 assumption.</summary>
        internal static string CashCaveats(ExecutiveSummaryDeltekData d) => string.Join(" ", new[]
            {
                CashUnmatchedText(d).Trim(), d.CashPostedAheadNote, d.CashNoLedgerLineNote,
                FinancialCaveats.CashBalanceDateAssumed, FinancialCaveats.AssumeCashIncludes1120,
            }.Where(s => s.Length > 0));

        /// <summary>D62a (third review, 23 Dec): the jobs in scope have no closed month in Deltek's project summary. The two
        /// trends used to read "Invoiced $0" and "$0", as if a closed month had been read.</summary>
        internal const string NoClosedMonthYet = "No closed month yet";
        private const string NoClosedMonthWhy = "The jobs in scope have no closed month in Deltek's project summary yet (their first entries are in the running month or later), so there is no month to show. That is not a zero.";

        private static bool HasNoClosedMonth(ExecutiveSummaryDeltekData d)
            => d.RevenueLoaded && string.IsNullOrWhiteSpace(d.SeriesLatestPeriod) && d.BilledSeries.Length == 0 && d.ArSeries.Length == 0;

        /// <summary>1-22a (third review): a job is in the over 60 list when EITHER old bucket holds an amount. The two were added first, so
        /// +100 over 90 days and -100 at 61 to 90 dropped the job.</summary>
        internal static bool HasOver60(double aged61To90, double aged90Plus)
            => Math.Abs(aged61To90) > AnalyticsThresholds.RoundingDollarFloor || Math.Abs(aged90Plus) > AnalyticsThresholds.RoundingDollarFloor;

        /// <summary>Row 10464: open AR on lines with no due or invoice date, which no age bucket holds; empty when none. The
        /// project rows are already CAD-equivalent (ArFinancialsService converts each).</summary>
        private static string UndatedArText(ExecutiveSummaryDeltekData d, string then)
        {
            var undated = d.ArProjectRows.Sum(r => r.Undated);
            return Math.Abs(undated) <= AnalyticsThresholds.RoundingDollarFloor ? ""
                : string.Format(CultureInfo.CurrentCulture, " {0:C0} CAD-equivalent of open AR has no due or invoice date, {1}", undated, then);
        }

        /// <summary>Row 10571, item 7: the title of the alert that has no measure yet (it was "Backlog Declining").</summary>
        internal const string BacklogTrendAlertTitle = "Backlog Trend";

        /// <summary>Finding 16 (row 10464): what the Net Service Revenue holds, and the two USD rates behind the ratio.
        /// Row 10571, item 11: it said the reimbursed expenses were "about 1% of it", a share written in and not computed.</summary>
        internal const string NsrBasisText =
            "Net Service Revenue is every invoice line on the billing accounts, so it includes reimbursed expenses (accounts 4210 and 4220). " +
            "US dollar invoices are converted at the US dollar rate of the year they are in, while Deltek costs hours on USA jobs at the rate of the day.";

        /// <summary>Finding 1 (row 10464): the dividend from KOR's own US company, named where it is left out.</summary>
        internal static string OwnDividendText(ExecutiveSummaryDeltekData d)
            => Math.Abs(d.GlOwnDividend12Mo) <= AnalyticsThresholds.RoundingDollarFloor ? ""
                : " " + GlProfitLossService.OwnDividendLeftOutText((decimal)d.GlOwnDividend12Mo, GlProfitLossService.OwnDividendAlreadyCounted);

        /// <summary>
        /// Finding 6 (row 10464): how much of the AR is old, and what the books already allow for not being paid. The caption said
        /// AR "typically settles within 30-60 days" while 71% of it was over 60 days old.
        /// </summary>
        internal static string ArQualityText(ExecutiveSummaryDeltekData d)
        {
            var old = d.ArFirmwideOutstanding > AnalyticsThresholds.RoundingDollarFloor
                ? string.Format(CultureInfo.CurrentCulture, "{0:P0} of it ({1:C0}) is more than 60 days old.", d.ArFirmwideOver60 / d.ArFirmwideOutstanding, d.ArFirmwideOver60)
                : "none is owed.";
            return old + (d.ArDoubtfulAllowance is { } allowance
                ? string.Format(CultureInfo.CurrentCulture, " The books hold an allowance of {0:C0} for AR that may never be paid (account 1205), not taken off here.", allowance)
                : d.ArDoubtfulAllowanceRead ? " The books hold no entry on the allowance for doubtful accounts (account 1205)."
                : " The books' allowance for doubtful accounts (account 1205) could not be read.");
        }

        /// <summary>E1 (second review 21 Dec): the breakdown flag is false both when the amounts could not be read (no rows)
        /// and when only the project names could not (the rows and their amounts are good). These two tell them apart.</summary>
        private static bool BreakdownAmountsRead(ExecutiveSummaryDeltekData d)
            => d.RevenuePayerRowsLoaded || d.RevenuePayerRows.Count > 0 || d.BilledPayerRows.Count > 0;

        private static string BreakdownFailedText(ExecutiveSummaryDeltekData d) => BreakdownAmountsRead(d)
            ? " Some project names could not be read from Deltek."
            : " The per-project breakdown could not be read, so no rows are listed.";

        private readonly FinancialsService _financials;
        private readonly SqlFinancialPortfolioSnapshotStore _portfolioStore;
        private readonly ExecutiveSummaryDeltekLoader _deltek;
        private readonly ActiveCollectionsInvoiceProvider? _activeCollectionsProvider;

        public ExecutiveSummaryService(
            FinancialsService financials,
            SqlFinancialPortfolioSnapshotStore portfolioStore,
            ExecutiveSummaryDeltekLoader deltek,
            ActiveCollectionsInvoiceProvider? activeCollectionsProvider = null)
        {
            _financials = financials ?? throw new ArgumentNullException(nameof(financials));
            _portfolioStore = portfolioStore ?? throw new ArgumentNullException(nameof(portfolioStore));
            _deltek = deltek ?? throw new ArgumentNullException(nameof(deltek));
            // Optional. When the composition module wires in a provider, the
            // AR KPI tile shows the collections split; otherwise we degrade
            // silently to the legacy single number.
            _activeCollectionsProvider = activeCollectionsProvider;
        }

        public async Task<ExecutiveSummaryResult> GetExecutiveSummaryAsync(
            bool forceRefresh,
            FinancialsSnapshot? existingSnapshot,
            PortfolioTrendPoint[]? existingTrend,
            UtilizationRow[]? existingUtilRows,
            CancellationToken ct,
            string trendScope = PortfolioSnapshotScope.Watchlist)
        {
            // D03 (Codex 20 Dec): the cache is reused only for the same scope and the same Financials snapshot. It used to
            // be one unkeyed entry, so a watchlist summary could be served under "All Active", and a failed build was
            // kept for five minutes like a good one.
            lock (_cacheLock)
            {
                if (!forceRefresh && _cache != null && (DateTimeOffset.Now - _cacheAt) <= CacheTtl
                    && string.Equals(_cacheScope, trendScope, StringComparison.Ordinal)
                    && (existingSnapshot is null || ReferenceEquals(existingSnapshot, _cacheSnapshot)))
                    return _cache;
            }

            FinancialsSnapshot? snap = existingSnapshot;
            PortfolioTrendPoint[]? trend = existingTrend;
            UtilizationRow[]? util = existingUtilRows;

            // Fetch what's missing (best-effort; each group is isolated).
            var tasks = new List<Task>();

            if (snap == null)
            {
                tasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        // D03: the snapshot of the caller's scope (this used to default to the watchlist).
                        var s = await _financials.GetSnapshotAsync(forceRefresh, ct,
                            watchlistOnly: !string.Equals(trendScope, PortfolioSnapshotScope.AllActive, StringComparison.Ordinal)).ConfigureAwait(false);
                        snap = s;
                        util = s?.Rows?.Select(UtilizationRow.FromProject).ToArray();
                    }
                    catch (Exception ex)
                    {
                        Log.ForContext<ExecutiveSummaryService>().Warning(ex, "{Context} failed. {ErrorType}: {ErrorMessage}", "Snapshot load failed", ex.GetType().Name, ex.Message);
                    }
                }, ct));
            }

            if (trend == null)
            {
                tasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        // Best-effort: if the portfolio store is unavailable, we still render everything else.
                        var start = DateTime.Now.Date.AddDays(-7 * 12);
                        // Only the caller's own scope: a watchlist series never stands in for all active projects.
                        var rows = await _portfolioStore.LoadSnapshotsAsync(start, trendScope, ct).ConfigureAwait(false);
                        trend = rows
                            .Select(r => new PortfolioTrendPoint(r.SnapshotDate, r.HealthyCount, r.WatchCount, r.CriticalCount, r.TotalProjects, r.StoredUtc?.ToLocalTime()))
                            .ToArray();
                    }
                    catch (Exception ex)
                    {
                        Log.ForContext<ExecutiveSummaryService>().Warning(ex, "{Context} failed. {ErrorType}: {ErrorMessage}", "Portfolio trend load failed", ex.GetType().Name, ex.Message);
                    }
                }, ct));
            }
            if (tasks.Count > 0)
                await Task.WhenAll(tasks).ConfigureAwait(false);

            // Fetch the Mcp active-collections-case invoice set via the
            // composition-supplied provider. Best-effort: a Mcp outage never
            // blocks the executive summary; D12 says the split is unknown then.
            var (activeCaseInvoices, collectionsSplitUnknownReason) = await CollectionsSplitAsync(_activeCollectionsProvider, ct).ConfigureAwait(false);

            ExecutiveSummaryDeltekData? deltek = null;
            try
            {
                if (snap != null)
                    deltek = await _deltek.TryLoadAsync(snap.Rows.Select(r => r.Wbs1), activeCaseInvoices, ct).ConfigureAwait(false);
                if (deltek != null)
                    deltek = deltek with { CollectionsSplitUnknownReason = collectionsSplitUnknownReason };
            }
            catch (Exception ex)
            {
                Log.ForContext<ExecutiveSummaryService>().Warning(ex, "{Context} failed. {ErrorType}: {ErrorMessage}", "Deltek supplement load failed", ex.GetType().Name, ex.Message);
            }

            // E2 (second review 21 Dec): a cancelled load is cancelled. The reads above log and carry on, so it used to come back,
            // and be cached, as a page of "Data unavailable".
            ct.ThrowIfCancellationRequested();

            var result = Build(snap, trend, util, deltek);

            // D03: only a build with its project snapshot is cached; a failed one is rebuilt next time.
            if (CanCache(snap, trend, deltek))
            {
                lock (_cacheLock)
                {
                    _cache = result;
                    _cacheAt = DateTimeOffset.Now;
                    _cacheScope = trendScope;
                    _cacheSnapshot = snap;
                }
            }

            return result;
        }

        /// <summary>D03, and E2 / R3c of the second review (21 Dec): only a whole build is kept for the five minutes. A failed
        /// Deltek read, or the empty trend of a window still loading, is built again the next time the tab opens.</summary>
        /// <summary>
        /// The words under the critical trend's figure (row 10574, 22 Dec 2026). The figure is the chart's last point, a count
        /// SAVED by the Overview's last load of that day, and the rows are the projects critical now: the tile read 70 beside
        /// 68 rows (hot list 11 beside 10) and gave only the day. It keeps the stored figure, so that it is its own chart's last
        /// point, and says the day and time it was saved and the count now. While the chart still holds a point from before
        /// <see cref="PortfolioTrendPoint.RuleChangeWeek"/>, it also marks where the rule changed.
        /// </summary>
        internal static string CriticalTrendCaption(DateTime storedDate, DateTime? storedAtLocal, int storedCount, int criticalNow, DateTime firstPointDate)
            => string.Format(CultureInfo.CurrentCulture,
                   "The figure above and the chart's last point are the count saved on {0:d}{1} ({2:N0}); the chart is the last saved count of each week. " +
                   "Now: {3:N0} project(s) critical as of this refresh, listed in the rows.",
                   storedDate, storedAtLocal is { } at ? string.Format(CultureInfo.CurrentCulture, " at {0:t}", at) : "", storedCount, criticalNow)
               + (firstPointDate.Date < PortfolioTrendPoint.RuleChangeWeek ? " " + PortfolioTrendPoint.RuleChangeNote : "");

        /// <summary>D56a (third review, 23 Dec): a build whose Deltek data came back with a read marked failed is not kept
        /// either. Only null was tested, so a summary with a failed cash, AR or billing read was served for five minutes.
        /// Not tested: GlPnlDataLoaded, which is also false when nothing is posted or the statement layout is missing, a
        /// state another read would not change.</summary>
        internal static bool CanCache(FinancialsSnapshot? snap, PortfolioTrendPoint[]? trend, ExecutiveSummaryDeltekData? deltek)
            => snap is not null && trend is { Length: > 0 } && deltek is
            {
                CashLoaded: true, CashOverlayLoaded: true, ArLoaded: true, ArPayerRowsLoaded: true,
                RevenueLoaded: true, RevenuePayerRowsLoaded: true, RealtimeOverlayLoaded: true,
                UtilizationLoaded: true, UtilizationRowsLoaded: true,
                FirmHealthDataLoaded: true, FirmHealthBilledLoaded: true, FirmHealthLabourLoaded: true,
            };

        /// <summary>
        /// D12 (Codex 20 Dec, Executive half): the active-collections-case invoice set and, when it is not known, why.
        /// A provider that is missing, returns null or throws gives (null, reason): the split is UNKNOWN. An empty set
        /// is a known "no invoice on a case" (null reason). Same three outcomes and wording as the Clients view
        /// (FinancialsService.LoadSnapshotAsync); a failed lookup used to read as 0 in collections.
        /// </summary>
        internal static async Task<(IReadOnlySet<(string Wbs1, string Invoice)>? Set, string? UnknownReason)> ActiveCaseInvoicesAsync(
            ActiveCollectionsInvoiceProvider? provider, CancellationToken ct)
        {
            if (provider is null) return (null, "the collections cases are not configured on this machine");
            try
            {
                var set = await provider(ct).ConfigureAwait(false);
                return set is null ? (null, "the collections cases are not configured on this machine") : (set, null);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                Log.ForContext<ExecutiveSummaryService>().Warning(ex, "Active collections invoice set fetch failed; the AR tile shows the split as unknown.");
                return (null, "the collections cases could not be read");
            }
        }

        /// <summary>The case lookup both Financials services use (Executive Summary and Clients). While
        /// Collections is paused the server is not asked: no case is a known none, so all AR is shown together.</summary>
        internal static Task<(IReadOnlySet<(string Wbs1, string Invoice)>? Set, string? UnknownReason)> CollectionsSplitAsync(
            ActiveCollectionsInvoiceProvider? provider, CancellationToken ct)
            => PausedFeatures.Collections ? Task.FromResult<(IReadOnlySet<(string Wbs1, string Invoice)>?, string?)>((new HashSet<(string Wbs1, string Invoice)>(), null))
                : ActiveCaseInvoicesAsync(provider, ct);

        internal static ExecutiveSummaryResult Build(
            FinancialsSnapshot? snap,
            PortfolioTrendPoint[]? trend,
            UtilizationRow[]? util,
            ExecutiveSummaryDeltekData? deltek)
        {
            var now = DateTimeOffset.Now;
            var kpis = new List<ExecutiveKpi>();
            var trends = new List<ExecutiveTrend>();
            var alerts = new List<ExecutiveAlert>();

            // Helper: safe KPI creation with per-card isolation.
            ExecutiveKpi SafeKpi(string title, Func<ExecutiveKpi> compute, string source)
            {
                try { return compute(); }
                catch (Exception ex)
                {
                    Log.ForContext<ExecutiveSummaryService>().Warning(ex, "{Context} failed. {ErrorType}: {ErrorMessage}", "KPI computation", ex.GetType().Name, ex.Message);
                    return ExecutiveKpi.DataUnavailable(title, source);
                }
            }

            // Helper: safe Trend creation.
            ExecutiveTrend SafeTrend(string title, Func<ExecutiveTrend> compute, string source)
            {
                try { return compute(); }
                catch (Exception ex)
                {
                    Log.ForContext<ExecutiveSummaryService>().Warning(ex, "{Context} failed. {ErrorType}: {ErrorMessage}", "Trend computation", ex.GetType().Name, ex.Message);
                    return ExecutiveTrend.DataUnavailable(title, source);
                }
            }

            var headline = snap?.Headline;
            var rows = snap?.Rows ?? new List<FinancialsProjectRow>();
            util ??= rows.Select(UtilizationRow.FromProject).ToArray();
            var rowByWbs = rows
                .Where(r => !string.IsNullOrWhiteSpace(r.Wbs1))
                .GroupBy(r => (r.Wbs1 ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            // KPIs (use only what we already compute today; placeholders for not-sourced items).
            kpis.Add(SafeKpi("Cash Position", () =>
{
                // D55 (Codex 20 Dec): a failed cash read shows as unavailable here, never as a number built on zero.
                if (deltek is { CashLoaded: false }) return ExecutiveKpi.DataUnavailable("Cash Position", "The cash read from Deltek failed, or found no bank account (the notice at the top of this window says which), so this figure is not shown. Try Refresh.", ScopeKind.Firmwide);
    if (deltek == null) return ExecutiveKpi.DataUnavailable("Cash Position", "Deltek cash/GL dataset unavailable.", ScopeKind.Firmwide);

    var usdCadEquivalent = deltek.CashUsa * deltek.CashUsdToCadRate;
    var lines = new List<string>
    {
        string.Format(CultureInfo.CurrentCulture, "CAD bank balances: {0:C0}", deltek.CashCad),
        string.Format(CultureInfo.CurrentCulture, "USD bank balances: {0:C0} (= {1:C0} CAD @ {2:0.00##}; the rate of the year of the balance date.{3})",
            deltek.CashUsa, usdCadEquivalent, deltek.CashUsdToCadRate, deltek.FxCashNote())
    };
    // D59 (Codex 20 Dec): a negative BCC balance is shown too (it is in the total); only a zero one is left out.
    if (Math.Abs(deltek.CashBcc) > AnalyticsThresholds.RoundingDollarFloor)
        lines.Add(string.Format(CultureInfo.CurrentCulture, "BCC bank balances: {0:C0}", deltek.CashBcc));
    lines.Add(string.Format(CultureInfo.CurrentCulture,
        "Total: {0:C0} CAD-equivalent",
        deltek.CashCombinedCadEquivalent));
    var breakdown = string.Join("  •  ", lines);

    // D59/D60 (Codex 20 Dec): say what the figure is made of: what GLSummary holds PLUS what the ledgers hold up to
    // today that it does not yet (CashFinancialsService.UnpostedCash). The newest period is often an unfinished month,
    // partly in the summary, so it is not called a month-end and the rest is not "dated after it" (row 10464, 21 Dec).
    var overlayText = deltek.CashOverlayLoaded
        ? string.Format(CultureInfo.CurrentCulture,
            "What Deltek's GL summary holds, up to {0}, plus {1:C0} CAD-equivalent that is in the ledgers up to today but not yet in the GL summary.",
            PrSummaryPeriod.Label(deltek.CashPeriod), deltek.CashOverlayCadEquivalent)
        : CashGlOnlyText(deltek);

    return new ExecutiveKpi(
        "Cash Position",
        deltek.CashCombinedCadEquivalent.ToString("C0"),
        overlayText + "  " + breakdown + ". History rows show what the GL summary holds up to each month, without what is only in the ledgers, for the last 12 months that have an entry (a month with none has no row), CAD-equivalent, each month at the US dollar rate of its own year; the newest month may be unfinished. " + CashCaveats(deltek),
        "",
        null,
        deltek.CashHistory
            .Select(h => new KpiCashHistoryRow(
                Period: h.Period,
                // D59 (Codex 20 Dec): CAD-equivalent, like the tile. CAD 100 + USD 100 used to show 200 here against 236.
                Total: h.CadEquivalent, // each month at the rate of its own year
                Cad: h.Cad,
                Usa: h.Usa,
                Bcc: h.Bcc))
            .ToList(),
        CashAccountRows: deltek.CashPerAccount
            .Select(a => new KpiCashAccountRow(a.Company, a.Account, a.Org, a.Currency, a.Balance))
            .ToList(),
        Scope: ScopeKind.Firmwide);
}, "This figure could not be worked out from what Deltek returned. Try Refresh."));

            kpis.Add(SafeKpi("Liquidity (Cash + AR)", () =>
            {
                // D55 (Codex 20 Dec): a failed cash read shows as unavailable here, never as a number built on zero.
                if (deltek is { CashLoaded: false }) return ExecutiveKpi.DataUnavailable("Liquidity (Cash + AR)", "The cash read from Deltek failed, or found no bank account (the notice at the top of this window says which), so this figure is not shown. Try Refresh.", ScopeKind.Firmwide);
                // D55 (Codex 20 Dec): a failed AR read shows as unavailable here, never as a number built on zero.
                if (deltek is { ArLoaded: false }) return ExecutiveKpi.DataUnavailable("Liquidity (Cash + AR)", ArReadFailed + ", so this figure is not shown. Try Refresh.", ScopeKind.Firmwide);
                if (deltek == null) return ExecutiveKpi.DataUnavailable("Liquidity (Cash + AR)", "Deltek cash/AR dataset unavailable.", ScopeKind.Firmwide);

                var cashCadEquiv = deltek.CashCombinedCadEquivalent;
                var arFirmwideCadEquiv = deltek.ArFirmwideOutstanding;
                var liquidity = cashCadEquiv + arFirmwideCadEquiv;

                var arBreakdown = deltek.ArFirmwideOutstandingUsa > AnalyticsThresholds.UsaArBreakdownDisplayThreshold
                    ? string.Format(
                        CultureInfo.CurrentCulture,
                        " (CAD AR {0:C0} + USA AR {1:C0} → {2:C0} CAD-equiv @ {3:0.00##}; a balance converts at the rate of the current year.{4})",
                        deltek.ArFirmwideOutstandingCad,
                        deltek.ArFirmwideOutstandingUsa,
                        deltek.ArFirmwideOutstandingUsa * deltek.ArFirmwideUsdToCadRate,
                        deltek.ArFirmwideUsdToCadRate,
                        deltek.FxPositionNote())
                    : string.Empty;

                var subText = string.Format(
                    CultureInfo.CurrentCulture,
                    "Cash on hand {0:C0} + firmwide AR {1:C0}{2} = {3:C0} of near-cash assets. AR is what clients have been billed but haven't paid yet; {4} All values CAD-equivalent.",
                    cashCadEquiv,
                    arFirmwideCadEquiv,
                    arBreakdown,
                    liquidity,
                    ArQualityText(deltek));
                if (!deltek.CashOverlayLoaded) subText += " " + CashGlOnlyText(deltek);
                subText += " " + CashCaveats(deltek);

                return new ExecutiveKpi(
                    "Liquidity (Cash + AR)",
                    liquidity.ToString("C0"),
                    subText,
                    "",
                    Scope: ScopeKind.Firmwide);
            }, "This figure could not be worked out from what Deltek returned. Try Refresh."));

            kpis.Add(SafeKpi("AR Outstanding", () =>
            {
                // D55 (Codex 20 Dec): a failed AR read shows as unavailable here, never as a number built on zero.
                if (deltek is { ArLoaded: false }) return ExecutiveKpi.DataUnavailable("AR Outstanding", ArReadFailed + ", so this figure is not shown. Try Refresh.", ScopeKind.Firmwide);
                if (deltek == null) return ExecutiveKpi.DataUnavailable("AR Outstanding", "Deltek AR dataset unavailable.", ScopeKind.Firmwide);

                var arRows = deltek.ArProjectRows
                    .Select(a =>
                    {
                        rowByWbs.TryGetValue((a.Wbs1 ?? string.Empty).Trim(), out var proj);
                        return new KpiArOutstandingRow(
                            Wbs1: a.Wbs1 ?? string.Empty,
                            ProjectName: !string.IsNullOrWhiteSpace(a.ProjectName) ? a.ProjectName : proj?.Name ?? string.Empty,
                            Pm: !string.IsNullOrWhiteSpace(a.Pm) ? a.Pm : proj?.Pm ?? string.Empty,
                            Total: a.Total,
                            Current: a.Current,
                            Aged31To60: a.Aged31To60,
                            Aged61To90: a.Aged61To90,
                            Aged90Plus: a.Aged90Plus,
                            OldestInvoiceDate: a.OldestInvoiceDate,
                            Undated: a.Undated);
                    })
                    .ToList();
                var arInvoiceRows = deltek.ArInvoiceRows
                    .Select(a =>
                    {
                        rowByWbs.TryGetValue((a.Wbs1 ?? string.Empty).Trim(), out var proj);
                        return new KpiArInvoiceRow(
                            Wbs1: a.Wbs1 ?? string.Empty,
                            ProjectName: !string.IsNullOrWhiteSpace(a.ProjectName) ? a.ProjectName : proj?.Name ?? string.Empty,
                            Pm: !string.IsNullOrWhiteSpace(a.Pm) ? a.Pm : proj?.Pm ?? string.Empty,
                            Invoice: a.Invoice ?? string.Empty,
                            ClientId: a.ClientId ?? string.Empty,
                            ClientName: a.ClientName ?? string.Empty,
                            InvoiceDate: a.InvoiceDate,
                            DueDate: a.DueDate,
                            DaysPastDue: a.DaysPastDue,
                            Balance: a.Balance);
                    })
                    .ToList();

                // Phase 12-5a: show the collections split when MCP supplied
                // an active-case set AND material balance is in collections.
                // Below the threshold (or when MCP is unreachable / unconfigured)
                // both lines stay empty and the tile renders the legacy single
                // number, so the tile never misleads on whether segregation
                // actually applied.
                var collectionsDetail = string.Empty;
                var collectionsInline = string.Empty;
                // D12 (Codex 20 Dec): a lookup that did not run is "unknown", never "none of it is in collections".
                if (deltek.CollectionsSplitUnknownReason is { } unknownReason)
                {
                    collectionsDetail = $" Whether any of it is on active legal collections cases is unknown: {unknownReason}.";
                    collectionsInline = "collections split unknown";
                }
                else if (deltek.ArFirmwideOutstandingInCollections > AnalyticsThresholds.RoundingDollarFloor)
                {
                    collectionsDetail = string.Format(
                        CultureInfo.CurrentCulture,
                        " Of which {0:C0} is on active legal collections cases (excluded from regular AR — see Collections workspace). Regular AR: {1:C0}.",
                        deltek.ArFirmwideOutstandingInCollections,
                        deltek.ArFirmwideOutstandingRegular);
                    collectionsInline = string.Format(
                        CultureInfo.CurrentCulture,
                        "of which {0:C0} in collections (regular AR {1:C0})",
                        deltek.ArFirmwideOutstandingInCollections,
                        deltek.ArFirmwideOutstandingRegular);
                }

                return new ExecutiveKpi(
                    "AR Outstanding",
                    deltek.ArFirmwideOutstanding.ToString("C0"),
                    "Sum of open invoice balances on every job, the staff, partner and intercompany numbers included; the Clients tab counts client jobs only. The balances include the GST on the invoices; billings do not. Drilldown rows show firmwide AR aging and are not filtered by the Scope toggle." + UndatedArText(deltek, "so it is in this total but in no age bucket.") + collectionsDetail + " " + FinancialCaveats.AssumeLedgerOnlyInvoicesNotOwed,
                    "",
                    null,
                    null,
                    arRows,
                    arInvoiceRows,
                    Scope: ScopeKind.Firmwide,
                    InlineSubText: collectionsInline);
            }, "This figure could not be worked out from what Deltek returned. Try Refresh."));
            kpis.Add(SafeKpi("AR > 60 Days", () =>
            {
                // D55 (Codex 20 Dec): a failed AR read shows as unavailable here, never as a number built on zero.
                if (deltek is { ArLoaded: false }) return ExecutiveKpi.DataUnavailable("AR > 60 Days", ArReadFailed + ", so this figure is not shown. Try Refresh.", ScopeKind.Firmwide);
                if (deltek == null) return ExecutiveKpi.DataUnavailable("AR > 60 Days", "Deltek AR dataset unavailable.", ScopeKind.Firmwide);

                var ar60Rows = deltek.ArProjectRows
                    .Where(a => HasOver60(a.Aged61To90, a.Aged90Plus))
                    .Select(a =>
                    {
                        rowByWbs.TryGetValue((a.Wbs1 ?? string.Empty).Trim(), out var proj);
                        return new KpiArOutstandingRow(
                            Wbs1: a.Wbs1 ?? string.Empty,
                            ProjectName: !string.IsNullOrWhiteSpace(a.ProjectName) ? a.ProjectName : proj?.Name ?? string.Empty,
                            Pm: !string.IsNullOrWhiteSpace(a.Pm) ? a.Pm : proj?.Pm ?? string.Empty,
                            Total: a.Aged61To90 + a.Aged90Plus,
                            Current: 0.0,
                            Aged31To60: 0.0,
                            Aged61To90: a.Aged61To90,
                            Aged90Plus: a.Aged90Plus,
                            OldestInvoiceDate: a.OldestInvoiceDate);
                    })
                    .ToList();

                var ar60InvoiceRows = deltek.ArInvoiceRows
                    .Where(a => a.DaysPastDue > 60 && Math.Abs(a.Balance) > AnalyticsThresholds.RoundingDollarFloor)
                    .Select(a =>
                    {
                        rowByWbs.TryGetValue((a.Wbs1 ?? string.Empty).Trim(), out var proj);
                        return new KpiArInvoiceRow(
                            Wbs1: a.Wbs1 ?? string.Empty,
                            ProjectName: !string.IsNullOrWhiteSpace(a.ProjectName) ? a.ProjectName : proj?.Name ?? string.Empty,
                            Pm: !string.IsNullOrWhiteSpace(a.Pm) ? a.Pm : proj?.Pm ?? string.Empty,
                            Invoice: a.Invoice ?? string.Empty,
                            ClientId: a.ClientId ?? string.Empty,
                            ClientName: a.ClientName ?? string.Empty,
                            InvoiceDate: a.InvoiceDate,
                            DueDate: a.DueDate,
                            DaysPastDue: a.DaysPastDue,
                            Balance: a.Balance);
                    })
                    .ToList();

                return new ExecutiveKpi(
                    "AR > 60 Days",
                    deltek.ArFirmwideOver60.ToString("C0"),
                    "Open AR more than 60 days old, every job. Days are counted from the due date when an invoice has one, else from the invoice date. Drilldown rows show firmwide AR aging and are not filtered by the Scope toggle." + UndatedArText(deltek, "so its age is unknown and it is not counted here."),
                    "",
                    null,
                    null,
                    ar60Rows,
                    ar60InvoiceRows,
                    Scope: ScopeKind.Firmwide);
            }, "This figure could not be worked out from what Deltek returned. Try Refresh."));

            // Per-project FX so breakdown totals match the CAD-equivalent headline tile.
            var fxRate = snap?.UsdToCadRate ?? FxRates.UnloadedRate;

            kpis.Add(SafeKpi("Backlog", () =>
            {
                if (headline == null) return ExecutiveKpi.DataUnavailable("Backlog", "The project figures from Deltek are not loaded. Try Refresh.", ScopeKind.Scoped);
                // Empty scope (e.g., watchlist toggled on with zero hotlisted projects) makes
                // headline a populated-but-zero record, which would render "$0 backlog" — that's
                // not "you have no backlog", it's "no projects in scope". Surface that explicitly.
                if (rows.Count == 0) return ExecutiveKpi.DataUnavailable("Backlog", "No projects in current scope.", ScopeKind.Scoped);
                var backlogRows = rows
                    .Select(r =>
                    {
                        var fx = OrgFx.IsUsaOrg(r?.Org) ? fxRate : 1.0;
                        var fee = (r?.TotalFee ?? 0.0) * fx;
                        var billedPosted = (r?.FeeBilled ?? 0.0) * fx;
                        var unposted = (r?.UnpostedFeeBilled ?? 0.0) * fx;
                        // Backlog uses billed-with-unposted (real-time invoicing state)
                        // so the drilldown reconciles to the headline TotalUnbilled,
                        // which now also includes the LedgerAR overlay.
                        var backlog = fee - (billedPosted + unposted);
                        return new KpiBacklogRow(
                            Wbs1: r?.Wbs1 ?? string.Empty,
                            ProjectName: r?.Name ?? string.Empty,
                            Pm: r?.Pm ?? string.Empty,
                            Fee: fee,
                            FeeBilled: billedPosted,
                            UnpostedFeeBilled: unposted,
                            Backlog: backlog,
                            PercentBilled: r?.PercentBilled ?? 0.0);
                    })
                    // Math.Abs threshold so overbilled/credit-balance projects (negative
                    // backlog) stay in the list — the headline sums them, the drilldown
                    // must too, otherwise Σ rows ≠ tile.
                    .Where(x => Math.Abs(x.Backlog) > AnalyticsThresholds.RoundingDollarFloor)
                    .OrderByDescending(x => x.Backlog)
                    .ToList();

                return new ExecutiveKpi(
                    "Backlog",
                    $"{headline.TotalUnbilled:C0}",
                    "Fee remaining not yet billed across the current scope (the hot list or All active, as picked on the Overview): total fee less the invoices to date in Deltek, current whether or not Deltek has posted the month. Lifetime per project — not period-filtered. Amounts in the USA org are converted to CAD-equivalent at " + fxRate.ToString("0.00##", CultureInfo.InvariantCulture) + " CAD per USD: a position to date, at the current year's rate." + (snap?.Fx is { } snapFx ? " " + snapFx.PositionNote() : ""),
                    "",
                    null,
                    null,
                    null,
                    null,
                    backlogRows,
                    Scope: ScopeKind.Scoped);
            }, "This figure could not be worked out from what Deltek returned. Try Refresh."));

            kpis.Add(SafeKpi("Billings To Date", () =>
            {
                if (headline == null) return ExecutiveKpi.DataUnavailable("Billings To Date", "The project figures from Deltek are not loaded. Try Refresh.", ScopeKind.Scoped);
                if (rows.Count == 0) return ExecutiveKpi.DataUnavailable("Billings To Date", "No projects in current scope.", ScopeKind.Scoped);
                var billingsRows = rows
                    .Select(r =>
                    {
                        var fx = OrgFx.IsUsaOrg(r?.Org) ? fxRate : 1.0;
                        var billedPosted = (r?.FeeBilled ?? 0.0) * fx;
                        var unposted = (r?.UnpostedFeeBilled ?? 0.0) * fx;
                        var billedAll = billedPosted + unposted;
                        var fee = (r?.TotalFee ?? 0.0) * fx;
                        var denominator = headline.TotalFeeBilledWithUnposted;
                        var hasTotal = Math.Abs(denominator) > AnalyticsThresholds.RoundingDollarFloor;
                        var contribution = hasTotal ? (billedAll / denominator) : 0.0;
                        return new KpiBillingsRow(
                            Wbs1: r?.Wbs1 ?? string.Empty,
                            ProjectName: r?.Name ?? string.Empty,
                            Pm: r?.Pm ?? string.Empty,
                            FeeBilled: billedPosted,
                            UnpostedFeeBilled: unposted,
                            Fee: fee,
                            PercentBilled: r?.PercentBilled ?? 0.0,
                            ContributionPercent: contribution) { HasContribution = hasTotal };
                    })
                    // Math.Abs threshold so credit memos / refunds (negative FeeBilled)
                    // stay in the list — headline sums them, drilldown must match.
                    // Includes rows with only unposted activity (no posted yet) so
                    // current-month invoicing is visible.
                    .Where(x => Math.Abs(x.FeeBilledWithUnposted) > AnalyticsThresholds.RoundingDollarFloor)
                    .OrderByDescending(x => x.FeeBilledWithUnposted)
                    .ToList();

                return new ExecutiveKpi(
                    "Billings To Date",
                    $"{headline.TotalFeeBilledWithUnposted:C0}",
                    "Lifetime fee billed across the current scope (the hot list or All active, as picked on the Overview). It is the jobs' invoices in Deltek, current whether or not Deltek has posted the month. Not period-filtered. For period-specific billings see the P&L Report tab. Amounts in the USA org are converted to CAD-equivalent at " + fxRate.ToString("0.00##", CultureInfo.InvariantCulture) + " CAD per USD: a position to date, at the current year's rate." + (snap?.Fx is { } snapFx ? " " + snapFx.PositionNote() : "") + " " + FxYearSplit.InTheDetail,
                    "",
                    null,
                    null,
                    null,
                    null,
                    null,
                    billingsRows,
                    Scope: ScopeKind.Scoped);
            }, "This figure could not be worked out from what Deltek returned. Try Refresh."));

            // D57 (Codex 20 Dec): the firm-health tiles name the 12 whole months they cover.
            string FirmHealthWindowText()
                => deltek is { FirmHealthFromPeriod: > 0, FirmHealthToPeriod: > 0 }
                    ? string.Format(CultureInfo.CurrentCulture, "12 whole months {0} - {1}: ",
                        PrSummaryPeriod.Label(deltek.FirmHealthFromPeriod.ToString(CultureInfo.InvariantCulture)),
                        PrSummaryPeriod.Label(deltek.FirmHealthToPeriod.ToString(CultureInfo.InvariantCulture)))
                    : "Trailing 12 months: ";

            kpis.Add(SafeKpi("Net Multiplier", () =>
            {
                // 1-25 (third review, 23 Dec): the tile says which read failed. It said "Firm-health dataset unavailable."
                if (deltek == null) return ExecutiveKpi.DataUnavailable("Net Multiplier", FirmHealthNotLoaded, ScopeKind.Firmwide);
                if (!deltek.FirmHealthRead())
                    return ExecutiveKpi.DataUnavailable("Net Multiplier", deltek.FirmHealthFailure() + ", so this figure is not shown. Try Refresh.", ScopeKind.Firmwide);
                if (deltek.DirectLaborCost12Mo <= AnalyticsThresholds.RoundingDollarFloor)
                    return ExecutiveKpi.DataUnavailable("Net Multiplier", "No trailing-12mo direct labor cost recorded.", ScopeKind.Firmwide);

                var multiplier = deltek.NetMultiplier;
                var caption = string.Format(
                    CultureInfo.CurrentCulture,
                    FirmHealthWindowText() + "firmwide Net Service Revenue ({0:C0}) over Direct Labor Cost ({1:C0}). AEC industry rule of thumb: ≥ 3.0 healthy, ≥ 3.5 strong. " + NsrBasisText,
                    deltek.NetServiceRevenue12Mo,
                    deltek.DirectLaborCost12Mo);
                return new ExecutiveKpi(
                    "Net Multiplier",
                    multiplier.ToString("F2", CultureInfo.CurrentCulture),
                    caption,
                    "",
                    Scope: ScopeKind.Firmwide);
            }, "This figure could not be worked out from what Deltek returned. Try Refresh."));

            // Labor margin only: NSR - DLC. Does not subtract overhead. Kept
            // alongside the new "Net Income (T12mo)" tile (which is overhead-
            // inclusive, sourced from GLSummary like the GL P&L tab) so users
            // can see both lenses: labor margin and bottom-line P&L.
            kpis.Add(SafeKpi("Labor Margin (T12mo)", () =>
            {
                if (deltek == null) return ExecutiveKpi.DataUnavailable("Labor Margin (T12mo)", FirmHealthNotLoaded, ScopeKind.Firmwide);
                if (!deltek.FirmHealthRead())
                    return ExecutiveKpi.DataUnavailable("Labor Margin (T12mo)", deltek.FirmHealthFailure() + ", so this figure is not shown. Try Refresh.", ScopeKind.Firmwide);
                if (deltek.DirectLaborCost12Mo <= AnalyticsThresholds.RoundingDollarFloor)
                    return ExecutiveKpi.DataUnavailable("Labor Margin (T12mo)", "No trailing-12mo direct labor cost recorded.", ScopeKind.Firmwide);

                var caption = string.Format(
                    CultureInfo.CurrentCulture,
                    FirmHealthWindowText() + "Net Service Revenue ({0:C0}) minus Direct Labor Cost ({1:C0}). Labor-margin lens: overhead (rent, software, admin, IT, marketing) is NOT subtracted. For the true bottom line including overhead see the Net Income (T12mo) tile or the GL P&L tab. " + NsrBasisText,
                    deltek.NetServiceRevenue12Mo,
                    deltek.DirectLaborCost12Mo);
                return new ExecutiveKpi(
                    "Labor Margin (T12mo)",
                    deltek.NetProfit12Mo.ToString("C0", CultureInfo.CurrentCulture),
                    caption,
                    "",
                    Scope: ScopeKind.Firmwide);
            }, "This figure could not be worked out from what Deltek returned. Try Refresh."));

            // Bottom-line, overhead-inclusive: Total Revenue + Total Expenses
            // from GLSummary using the same income / expense group-type buckets
            // the GL P&L tab uses. This is the P&L report number.
            kpis.Add(SafeKpi("Net Income (T12mo)", () =>
            {
                if (deltek == null || !deltek.GlPnlDataLoaded)
                    return ExecutiveKpi.DataUnavailable("Net Income (T12mo)", "The GL figures were not loaded: the read failed, nothing is posted yet, or the Income Statement table was not found. Try Refresh.", ScopeKind.Firmwide);

                string FormatPeriod(int p)
                {
                    if (p <= 0)
                        return "?";

                    var y = p / 100;
                    var m = p % 100;
                    if (m < 1 || m > 12)
                        return p.ToString(CultureInfo.InvariantCulture);

                    return new DateTime(y, m, 1).ToString("MMM yyyy", CultureInfo.CurrentCulture);
                }

                var caption = string.Format(
                    CultureInfo.CurrentCulture,
                    "The 12 months {0} - {1}, as posted: firmwide Net Income from the general ledger: Revenue {2:C0} - Expenses {3:C0}. The expenses are those posted in Deltek, overhead included (rent, software, admin staff, IT, marketing). It is BEFORE partner draws and profit share, which KOR posts to equity and not to expenses, so it is not what is left after the partners are paid. Same source as the GL P&L tab. Amounts in the USA org are converted to CAD-equivalent.{4}",
                    FormatPeriod(deltek.GlPnlFromPeriod),
                    FormatPeriod(deltek.GlPnlToPeriod),
                    deltek.GlRevenue12Mo,
                    deltek.GlExpenses12Mo,
                    OwnDividendText(deltek));   // The bad debt note (P10) and the assumptions (row 10652) are in the definition the drill-in shows above this caption; said here too they stood twice (row 10707)

                return new ExecutiveKpi(
                    "Net Income (T12mo)",
                    deltek.GlNetIncome12Mo.ToString("C0", CultureInfo.CurrentCulture),
                    caption,
                    "",
                    Scope: ScopeKind.Firmwide,
                    // Q6 (round 3): the caption is read only in the drill-in; the tile says it under the figure.
                    InlineSubText: OwnDividendText(deltek).Trim());
            }, "This figure could not be worked out from what Deltek returned. Try Refresh."));

            kpis.Add(SafeKpi("Days Sales Outstanding", () =>
            {
                // D55 (Codex 20 Dec): a failed AR read shows as unavailable here, never as a number built on zero.
                if (deltek is { ArLoaded: false }) return ExecutiveKpi.DataUnavailable("Days Sales Outstanding", ArReadFailed + ", so this figure is not shown. Try Refresh.", ScopeKind.Firmwide);
                if (deltek == null) return ExecutiveKpi.DataUnavailable("Days Sales Outstanding", FirmHealthNotLoaded, ScopeKind.Firmwide);
                // D57a (third review, 23 Dec): DSO needs the billing and the receivables only. A failed labour read used to
                // take it down with Net Multiplier and Labor Margin.
                if (!deltek.DsoBaseRead())
                    return ExecutiveKpi.DataUnavailable("Days Sales Outstanding",
                        (deltek.FirmHealthBilledLoaded ? deltek.FirmHealthFailure() : FirmHealthResult.FailedBilled) + ", so this figure is not shown. Try Refresh.", ScopeKind.Firmwide);
                if (deltek.NetServiceRevenue12Mo <= AnalyticsThresholds.RoundingDollarFloor)
                    return ExecutiveKpi.DataUnavailable("Days Sales Outstanding", "No trailing-12mo billing run rate to compute DSO.", ScopeKind.Firmwide);

                var dso = deltek.DaysSalesOutstanding;
                var caption = string.Format(
                    CultureInfo.CurrentCulture,
                    "Receivables measured in days of billing: AR outstanding over the last 12 months' billing, times 365. It is not the average time taken to collect an invoice. (AR Outstanding {0:C0} / billed {1:C0}) × 365; billed over " + FirmHealthWindowText().TrimEnd(' ', ':') + ". AR includes GST and billed does not, so this reads higher by the tax.",
                    deltek.ArFirmwideOutstanding,
                    deltek.NetServiceRevenue12Mo);
                return new ExecutiveKpi(
                    "Days Sales Outstanding",
                    string.Format(CultureInfo.CurrentCulture, "{0:F0} days", dso),
                    caption,
                    "",
                    Scope: ScopeKind.Firmwide);
            }, "This figure could not be worked out from what Deltek returned. Try Refresh."));

            kpis.Add(SafeKpi("Portfolio Delivery Risk", () =>
            {
                if (util == null || util.Length == 0)
                    return ExecutiveKpi.DataUnavailable("Portfolio Delivery Risk", "Portfolio is empty or snapshot unavailable.", ScopeKind.Scoped);

                var critical = util.Count(u => u.ConfidenceLevel == DeliveryConfidenceLevel.Critical);
                var atRisk = util.Count(u => u.ConfidenceLevel == DeliveryConfidenceLevel.AtRisk);
                var riskRows = util
                    .Where(u => u.ConfidenceLevel == DeliveryConfidenceLevel.Critical || u.ConfidenceLevel == DeliveryConfidenceLevel.AtRisk)
                    .OrderByDescending(u => u.ConfidenceLevel == DeliveryConfidenceLevel.Critical ? 1 : 0)
                    .ThenBy(u => u.RemainingEngHours)
                    .Select(u => new KpiDeliveryRiskRow(
                        Wbs1: u.Wbs1,
                        ProjectName: u.ProjectName,
                        Pm: u.Pm,
                        DeliveryRisk: u.ConfidenceDisplay,
                        BudgetStatus: u.RiskStatus,
                        PercentEngUsed: u.PercentEngUsed,
                        RemainingHours: u.RemainingEngHours))
                    .ToList();
                return new ExecutiveKpi(
                    Title: "Portfolio Delivery Risk",
                    ValueText: $"{critical + atRisk:N0} projects",
                    SubText: "Count of projects rated Critical or At Risk by Delivery Risk (current scope: the hot list or All active, as picked on the Overview).",
                    StatusMessage: "",
                    DeliveryRiskRows: riskRows,
                    Scope: ScopeKind.Scoped);
            }, "local compute"));

            kpis.Add(SafeKpi("Projects Over Budget", () =>
            {
                if (util == null || util.Length == 0)
                    return ExecutiveKpi.DataUnavailable("Projects Over Budget", "Portfolio is empty or snapshot unavailable.", ScopeKind.Scoped);

                var over = util.Where(u => string.Equals(u.RiskStatus, "Over budget", StringComparison.OrdinalIgnoreCase)).ToList();
                var top3 = over
                    .OrderBy(u => u.RemainingEngHours)
                    .Take(3)
                    .Select(u => $"{u.Wbs1} ({u.RemainingEngHours:N1} hrs)")
                    .ToList();
                // OverByHours = signed hours past budget. Positive = project has used more
                // hours than budgeted (true overage). Zero or negative = project is flagged
                // "Over budget" by a percentage/burn-rate criterion but hasn't yet exceeded
                // budgeted hours. The drilldown's PercentEngUsed column shows why it's flagged
                // in those cases.
                var projectRows = over
                    .OrderBy(u => u.RemainingEngHours)
                    .Select(u => new KpiProjectDrilldownRow(
                        Wbs1: u.Wbs1,
                        ProjectName: u.ProjectName,
                        Pm: u.Pm,
                        OverByHours: -u.RemainingEngHours,
                        PercentEngUsed: u.PercentEngUsed,
                        PercentBilled: u.PercentBilled,
                        PercentBilledWithUnposted: u.PercentBilledWithUnposted,
                        HasUnpostedBilling: u.HasUnpostedBilling,
                        HasFee: Math.Abs(u.Fee) > AnalyticsThresholds.RoundingDollarFloor))
                    .ToList();

                return new ExecutiveKpi(
                    "Projects Over Budget",
                    $"{over.Count:N0}",
                    over.Count > 0
                        ? $"Jobs {OverBudgetNames.Engineering}. Top: {string.Join(", ", top3)} (current scope: the hot list or All active, as picked on the Overview)."
                        : $"No projects currently {OverBudgetNames.Engineering} (current scope).",
                    "",
                    projectRows,
                    Scope: ScopeKind.Scoped);
            }, "local compute"));

            kpis.Add(SafeKpi("Utilization", () =>
{
    if (deltek == null) return ExecutiveKpi.DataUnavailable("Utilization", "Deltek timesheet dataset unavailable.", ScopeKind.Firmwide);
    // D56 (Codex 20 Dec): a failed timesheet read is "failed", not "no hours".
    if (!deltek.UtilizationLoaded) return ExecutiveKpi.DataUnavailable("Utilization", "The timesheet read from Deltek failed, so this figure is not shown. Try Refresh.", ScopeKind.Firmwide);
    // D58 (third review, 23 Dec): a period of corrections only has hours, and nothing to take a share of; it read "no hours found".
    if (deltek.UtilizationTotalHours30 <= 0.0) return ExecutiveKpi.DataUnavailable("Utilization",
        deltek.UtilizationTotalHours30 < 0.0 || deltek.UtilizationProjectRows.Count > 0
            ? string.Format(CultureInfo.CurrentCulture, "The corrections of the last 30 days leave no positive hours ({0:N1} in all), so there is no share to give.", deltek.UtilizationTotalHours30)
            : "No timesheet hours found in the last 30 days.", ScopeKind.Firmwide);

    var pct = deltek.UtilizationPct30;
    // D58 (Codex 20 Dec): the window is the 30 whole days before today (no future time), and the drill holds the same
    // hours as the headline: time with no project is its own row and corrections are kept with their sign.
    var (utilStart, utilEnd) = UtilizationService.Last30DaysWindow(now.Date);
    var sub = string.Format(CultureInfo.CurrentCulture, "The 30 days {2:d} - {3:d}, firmwide active labor: {0:N1} billable hrs of {1:N1} total charged hrs. Billable = every time code except Admin and Non-Billable, on a project number that is not an overhead one. Drilldown rows mirror this firmwide scope; time charged to no project is the \"" + UtilizationService.NoProjectWbs1 + "\" row.", deltek.UtilizationBillableHours30, deltek.UtilizationTotalHours30, utilStart, utilEnd.AddDays(-1));
    if (!deltek.UtilizationRowsLoaded)
        sub += " The per-project breakdown could not be read, so no rows are listed.";
    var utilRows = deltek.UtilizationProjectRows
        .Select(u =>
        {
            rowByWbs.TryGetValue((u.Wbs1 ?? string.Empty).Trim(), out var proj);
            var nonBillable = u.TotalHours - u.BillableHours;
            return new KpiUtilizationRow(
                Wbs1: u.Wbs1 ?? string.Empty,
                // The list is firm-wide: a job outside the scope has no row here, and takes the name and PM read with its hours.
                ProjectName: !string.IsNullOrWhiteSpace(proj?.Name) ? proj.Name : u.ProjectName,
                Pm: !string.IsNullOrWhiteSpace(proj?.Pm) ? proj.Pm : u.Pm,
                BillableHours: u.BillableHours,
                NonBillableHours: nonBillable,
                TotalHours: u.TotalHours,
                UtilizationPct: u.UtilizationPct ?? 0.0);
        })
        .OrderByDescending(u => u.TotalHours > 0.0)   // 1-28: corrections only have no share, and come last
        .ThenByDescending(u => u.UtilizationPct)
        .ThenByDescending(u => u.TotalHours)
        .ToList();

    return new ExecutiveKpi(
        Title: "Utilization",
        ValueText: pct.ToString("P1"),
        SubText: sub,
        StatusMessage: "",
        UtilizationRows: utilRows,
        Scope: ScopeKind.Firmwide);
}, "This figure could not be worked out from what Deltek returned. Try Refresh."));

            // D56 (Codex 20 Dec): the real-time LedgerAR segment of the revenue and billing trends. A failed read says so;
            // it used to leave "since <period>: $0".
            string RealtimeSegment()
            {
                if (deltek == null) return string.Empty;
                if (!deltek.RealtimeOverlayLoaded) return " | Invoice read failed for the time since the last posted month (not included)";
                return deltek.LedgerArInvoicedSincePeriod > 0
                    ? string.Format(
                        CultureInfo.CurrentCulture,
                        " | Invoices since {0}: {1:C0}",
                        PrSummaryPeriod.Label(deltek.LedgerArInvoicedSincePeriod.ToString(CultureInfo.InvariantCulture)),
                        deltek.LedgerArInvoicedSinceLatestPosted)
                    : string.Empty;
            }

            // D63 (Codex 20 Dec): one row per project over the union of the revenue and billing breakdowns, built by key
            // before sorting. The revenue list used to start from revenue rows only, so a project billed with no
            // revenue vanished from the earned-gap list (and the 251st project of a top-250 list read as $0 AR).
            List<TrendPayerRow> PayerRowsByProject(bool withArOnly)
            {
                if (deltek == null) return new List<TrendPayerRow>();
                static string Key(TrendPayerAmountRow x) => (x.Wbs1 ?? string.Empty).Trim();
                var billedByWbs = deltek.BilledPayerRows.GroupBy(Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount), StringComparer.OrdinalIgnoreCase);
                var arByWbs = deltek.ArPayerRows.GroupBy(Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount), StringComparer.OrdinalIgnoreCase);
                // E8 (second review 21 Dec): the billings list also carries projects with open AR and no billing, so its AR adds up.
                var nameByWbs = deltek.RevenuePayerRows.Concat(deltek.BilledPayerRows).Concat(withArOnly ? deltek.ArPayerRows : Array.Empty<TrendPayerAmountRow>())
                    .GroupBy(Key, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().PayerName, StringComparer.OrdinalIgnoreCase);
                return nameByWbs.Keys
                    .Select(key =>
                    {
                        rowByWbs.TryGetValue(key, out var proj);
                        billedByWbs.TryGetValue(key, out var billed);
                        arByWbs.TryGetValue(key, out var ar);
                        return new TrendPayerRow(
                            Wbs1: key,
                            ProjectName: proj?.Name ?? string.Empty,
                            Pm: proj?.Pm ?? string.Empty,
                            PayerName: nameByWbs[key],
                            Amount: billed,
                            BilledAmount: billed,
                            // E1 (second review 21 Dec): a failed AR read is "not known" on every row, never $0.
                            // D56c (third review): nor when the rows of the scope could not be worked out.
                            ArOutstandingAmount: deltek.ArLoaded && deltek.ArPayerRowsLoaded ? ar : null);
                    })
                    .OrderByDescending(r => r.Amount)
                    .ThenBy(r => r.PayerName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            // Trends (best-effort; placeholders for not-sourced items)
            // "1mo / 3mo" labels use the latest closed period (and the last 3) rather than calendar windows.
            // A15 (round 2, accountant): it is not because of a posting lag; the ledgers equal the GL through November 2026.
            // Finding 3 (row 10464): there is no "Revenue (Earned)" trend. Deltek's Revenue equals its Billed on 46,017 of the
            // 46,025 client rows (KOR does not run Revenue Generation), so "earned" and its "unbilled gap" measured nothing.
            trends.Add(SafeTrend("Billings (Invoiced) (latest 1 / 3 periods)", () =>
            {
                if (deltek == null) return ExecutiveTrend.DataUnavailable("Billings (Invoiced) (latest 1 / 3 periods)", "Deltek's project summary is not loaded. Try Refresh.", ScopeKind.Scoped);
                if (rows.Count == 0) return ExecutiveTrend.DataUnavailable("Billings (Invoiced) (latest 1 / 3 periods)", "No projects in current scope.", ScopeKind.Scoped);
                // D56 (Codex 20 Dec): a failed series read is unavailable, not $0 invoiced.
                if (!deltek.RevenueLoaded) return ExecutiveTrend.DataUnavailable("Billings (Invoiced) (latest 1 / 3 periods)", "The read of Deltek's project summary failed, so this trend is not shown. Try Refresh.", ScopeKind.Scoped);
                var noClosedMonth = HasNoClosedMonth(deltek);
                var v = noClosedMonth ? NoClosedMonthYet : string.Format(
                    CultureInfo.CurrentCulture,
                    "Latest period: Invoiced {0:C0} | Last 3 periods: Invoiced {1:C0}",
                    deltek.Billed30,
                    deltek.Billed90) + RealtimeSegment();
                var amountsRead = BreakdownAmountsRead(deltek);
                var payerRows = PayerRowsByProject(withArOnly: amountsRead);
                // D64 (Codex 20 Dec): exposure = AR / billing of the last 3 periods only when that billing is positive.
                // AR 500 with no billing used to show 0% exposure, and a credit-only base a negative ratio; both are now
                // "not measurable", and projects with open AR but no positive recent billing are counted on their own.
                // E1: with the billing breakdown unread, "no positive billing" is not known, so no project is counted under it.
                var arNoBilling = (amountsRead ? deltek.ArPayerRows : Array.Empty<TrendPayerAmountRow>())
                    .Where(a => a.Amount > AnalyticsThresholds.RoundingDollarFloor)
                    .Where(a => !payerRows.Any(p => string.Equals(p.Wbs1, (a.Wbs1 ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)
                                                    && p.BilledAmount > AnalyticsThresholds.RoundingDollarFloor))
                    .ToList();
                // C3-N1 (row 10464): a failed AR read is "not shown", never "exposure 0.0%" or "AR $0" built on its zeros.
                var exposureText = !deltek.ArPayerRowsLoaded && deltek.ArLoaded
                    ? ArRowsNotWorkedOut + ", so collection exposure is not shown. Try Refresh."
                    : !deltek.ArLoaded
                    ? ArReadFailed + ", so collection exposure is not shown. Try Refresh."
                    : noClosedMonth
                    ? string.Format(CultureInfo.CurrentCulture, "{0}  •  Collection exposure: not measurable (no closed month to set it against; open AR {1:C0})", NoClosedMonthWhy, deltek.ArScopedOutstanding)
                    : deltek.Billed90 > AnalyticsThresholds.RoundingDollarFloor
                    ? string.Format(CultureInfo.CurrentCulture, "Collection exposure: AR / last-3-period billing {0:P1}", deltek.ArScopedOutstanding / deltek.Billed90)
                    : string.Format(CultureInfo.CurrentCulture, "Collection exposure: not measurable (no positive billing in the last 3 periods; open AR {0:C0})", deltek.ArScopedOutstanding);
                // A14 (round 2, accountant): the job with the most owing over 90 days, then the most owing. It was the highest
                // AR over 3 months' billing, which named a job owing 48,212 because it had billed little lately, over one
                // owing 92,400 with 70,980 of it more than 90 days old.
                var topExposure = deltek.ArLoaded && deltek.ArPayerRowsLoaded ? CollectionRisk.Top(deltek.ArProjectRows, deltek.ArPayerRows) : null;
                var status = topExposure == null
                    ? exposureText
                    : string.Format(
                        CultureInfo.CurrentCulture,
                        "{0}  •  Top collection risk: {1} ({2:C0} over 90 days old, {3:C0} owing)",
                        exposureText,
                        topExposure.Value.Name,
                        topExposure.Value.Over90,
                        topExposure.Value.Owing);
                if (arNoBilling.Count > 0 && !noClosedMonth)
                    status += string.Format(CultureInfo.CurrentCulture, "  •  {0:N0} project(s) with open AR ({1:C0}) and no positive billing in the last 3 periods", arNoBilling.Count, arNoBilling.Sum(a => a.Amount));
                if (!deltek.RevenuePayerRowsLoaded) status += BreakdownFailedText(deltek);
                // 1-11d (third review): beside "Invoices since", which counts a period still to come.
                if (deltek.RealtimeOverlayLoaded && deltek.LedgerArInvoicedSincePeriod > 0) status += "  •  " + FinancialCaveats.FuturePeriodInvoicesCounted;
                return new ExecutiveTrend("Billings (Invoiced) (latest 1 / 3 periods)", v, status, deltek.BilledSeries, payerRows, Scope: ScopeKind.Scoped);
            }, "This figure could not be worked out from what Deltek returned. Try Refresh."));
            trends.Add(SafeTrend("AR Outstanding (Recent Months)", () =>
            {
                if (deltek == null) return ExecutiveTrend.DataUnavailable("AR Outstanding (Recent Months)", "Deltek's project summary is not loaded. Try Refresh.", ScopeKind.Scoped);
                // D62 (Codex 20 Dec): an empty scope has no AR series; it used to chart $0.
                if (rows.Count == 0) return ExecutiveTrend.DataUnavailable("AR Outstanding (Recent Months)", "No projects in current scope.", ScopeKind.Scoped);
                if (!deltek.RevenueLoaded) return ExecutiveTrend.DataUnavailable("AR Outstanding (Recent Months)", "The read of Deltek's project summary failed, so this trend is not shown. Try Refresh.", ScopeKind.Scoped);
                var latest = (deltek.ArSeries == null || deltek.ArSeries.Length == 0) ? 0.0 : deltek.ArSeries[deltek.ArSeries.Length - 1];
                var billedByWbs = deltek.BilledPayerRows.ToDictionary(
                    x => (x.Wbs1 ?? string.Empty).Trim(),
                    x => x.Amount,
                    StringComparer.OrdinalIgnoreCase);
                var amountsRead = BreakdownAmountsRead(deltek);
                var payerRows = deltek.ArPayerRows
                    .Select(r =>
                    {
                        var key = (r.Wbs1 ?? string.Empty).Trim();
                        rowByWbs.TryGetValue(key, out var proj);
                        billedByWbs.TryGetValue(key, out var billed);
                        return new TrendPayerRow(
                            Wbs1: r.Wbs1 ?? string.Empty,
                            ProjectName: proj?.Name ?? string.Empty,
                            Pm: proj?.Pm ?? string.Empty,
                            PayerName: r.PayerName,
                            Amount: r.Amount,
                            BilledAmount: amountsRead ? billed : null,
                            ArOutstandingAmount: r.Amount);
                    })
                    .OrderByDescending(r => r.Amount)
                    .ThenBy(r => r.PayerName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var topAr = payerRows.Take(3).Select(r => $"{r.PayerName} ({r.ArOutstandingAmount:C0})").ToList();
                var asOf = string.IsNullOrWhiteSpace(deltek.SeriesLatestPeriod)
                    ? HasNoClosedMonth(deltek) ? NoClosedMonthWhy : "Period-end AR from Deltek's project summary."
                    // 1-29 (third review): the series ends at the last closed month that has an entry for these jobs, which can be months ago.
                    : $"Balance at end of {PrSummaryPeriod.Label(deltek.SeriesLatestPeriod)}, " + (deltek.SeriesLatestPeriod.Trim() == PrSummaryPeriod.LastComplete(now.Date).ToString(CultureInfo.InvariantCulture)
                        ? "the last closed month."
                        : "the latest month with an entry for the jobs in scope; the months closed since have none.");
                // D63 (Codex 20 Dec): the chart is the period-end balance; the rows are open AR TODAY. Say both.
                asOf += string.Format(CultureInfo.CurrentCulture, " The project rows are open AR as of today ({0:d}), not at that period end.", now.Date);
                var status = topAr.Count == 0
                    ? asOf
                    : asOf + " Top AR projects (today): " + string.Join("; ", topAr);
                // C3-N3 (row 10464): the rows and "Top AR projects" come from the AR read; a failed one is said, not an empty list.
                if (!deltek.ArLoaded) status += " " + ArReadFailed + ", so the project rows are not listed.";
                else if (!deltek.ArPayerRowsLoaded) status += " " + ArRowsNotWorkedOut + ", so the project rows are not listed.";
                // C3-N4 (row 10464): the rows' invoiced column comes from the per-project breakdown; say when it failed.
                if (!deltek.RevenuePayerRowsLoaded) status += amountsRead
                    ? BreakdownFailedText(deltek)
                    : " The per-project breakdown could not be read, so the rows' invoiced column is not filled.";
                return new ExecutiveTrend("AR Outstanding (Recent Months)", HasNoClosedMonth(deltek) ? NoClosedMonthYet : latest.ToString("C0"), status, deltek.ArSeries, payerRows, Scope: ScopeKind.Scoped);
            }, "This figure could not be worked out from what Deltek returned. Try Refresh."));

            trends.Add(SafeTrend("Delivery Risk (Critical Count)", () =>
            {
                // 1-30, D66c (third review): one saved count was read; it is not "unavailable", there is nothing to draw a line to yet.
                if (trend is { Length: 1 })
                    return ExecutiveTrend.DataUnavailable("Delivery Risk (Critical Count)", string.Format(CultureInfo.CurrentCulture,
                        "One count is saved so far ({0:N0} critical, {1:d}); a trend needs two.", trend[0].CriticalCount, trend[0].SnapshotDate), ScopeKind.Scoped);
                if (trend == null || trend.Length < 2)
                    return ExecutiveTrend.DataUnavailable("Delivery Risk (Critical Count)", "Portfolio trend unavailable.", ScopeKind.Scoped);

                var vals = trend.Select(p => (double)p.CriticalCount).ToArray();
                var latest = trend[^1].CriticalCount;
                var criticalRows = (util ?? Array.Empty<UtilizationRow>())
                    .Where(u => u.ConfidenceLevel == DeliveryConfidenceLevel.Critical)
                    .OrderBy(u => u.RemainingEngHours)
                    .Select(u => new KpiDeliveryRiskRow(
                        Wbs1: u.Wbs1,
                        ProjectName: u.ProjectName,
                        Pm: u.Pm,
                        DeliveryRisk: u.ConfidenceDisplay,
                        BudgetStatus: u.RiskStatus,
                        PercentEngUsed: u.PercentEngUsed,
                        RemainingHours: u.RemainingEngHours))
                    .ToList();

                return new ExecutiveTrend(
                    "Delivery Risk (Critical Count)",
                    $"{latest:N0}",
                    // D66 (Codex 20 Dec): the chart is the last count of each week (to its date); the rows are the
                    // projects critical NOW. Say both, so a count that changed today is not read as a mismatch.
                    CriticalTrendCaption(trend[^1].SnapshotDate, trend[^1].StoredAt, latest, criticalRows.Count, trend[0].SnapshotDate),
                    vals,
                    null,
                    criticalRows,
                    Scope: ScopeKind.Scoped);
            }, "local SQL trend"));

            // Alerts (deterministic local rules)
            alerts.AddRange(BuildAlerts(snap, util, headline, deltek));

            return new ExecutiveSummaryResult(
                now,
                kpis,
                trends,
                alerts,
                snap?.MaxPostedPeriod,
                SnapshotLoaded: snap != null,
                DeltekLoaded: deltek != null,
                TrendLoaded: trend != null && trend.Length > 0,
                SchemaDriftMessages: deltek?.SchemaDriftMessages,
                LoaderFailureMessages: deltek?.LoaderFailureMessages);
        }

        private static IEnumerable<ExecutiveAlert> BuildAlerts(FinancialsSnapshot? snap, UtilizationRow[]? util, FinancialsHeadlineKpis? headline, ExecutiveSummaryDeltekData? deltek)
        {
            var list = new List<ExecutiveAlert>();
            var rows = snap?.Rows ?? new List<FinancialsProjectRow>();
            var rowByWbs = rows
                .Where(r => !string.IsNullOrWhiteSpace(r.Wbs1))
                .GroupBy(r => (r.Wbs1 ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var arRowsAll = deltek?.ArProjectRows
                .Select(a =>
                {
                    rowByWbs.TryGetValue((a.Wbs1 ?? string.Empty).Trim(), out var proj);
                    return new KpiArOutstandingRow(
                        Wbs1: a.Wbs1 ?? string.Empty,
                        ProjectName: !string.IsNullOrWhiteSpace(a.ProjectName) ? a.ProjectName : proj?.Name ?? string.Empty,
                        Pm: !string.IsNullOrWhiteSpace(a.Pm) ? a.Pm : proj?.Pm ?? string.Empty,
                        Total: a.Total,
                        Current: a.Current,
                        Aged31To60: a.Aged31To60,
                        Aged61To90: a.Aged61To90,
                        Aged90Plus: a.Aged90Plus,
                        OldestInvoiceDate: a.OldestInvoiceDate);
                })
                .OrderByDescending(r => r.Aged90Plus)
                .ThenByDescending(r => r.Total)
                .ToList() ?? new List<KpiArOutstandingRow>();

            // D61 (Codex 20 Dec): the alert's project rows carry the amount over 60 days, like the AR > 60 tile's rows.
            // They used to carry the project's whole balance (100 where 70 was over 60).
            var arRowsOver60 = arRowsAll
                .Where(r => HasOver60(r.Aged61To90, r.Aged90Plus))
                .Select(r => r with { Total = r.Aged61To90 + r.Aged90Plus, Current = 0.0, Aged31To60 = 0.0 })
                .ToList();

            var arInvoiceRowsOver60 = deltek?.ArInvoiceRows
                .Where(a => a.DaysPastDue > 60 && Math.Abs(a.Balance) > AnalyticsThresholds.RoundingDollarFloor)
                .Select(a =>
                {
                    rowByWbs.TryGetValue((a.Wbs1 ?? string.Empty).Trim(), out var proj);
                    return new KpiArInvoiceRow(
                        Wbs1: a.Wbs1 ?? string.Empty,
                        ProjectName: !string.IsNullOrWhiteSpace(a.ProjectName) ? a.ProjectName : proj?.Name ?? string.Empty,
                        Pm: !string.IsNullOrWhiteSpace(a.Pm) ? a.Pm : proj?.Pm ?? string.Empty,
                        Invoice: a.Invoice ?? string.Empty,
                        ClientId: a.ClientId ?? string.Empty,
                        ClientName: a.ClientName ?? string.Empty,
                        InvoiceDate: a.InvoiceDate,
                        DueDate: a.DueDate,
                        DaysPastDue: a.DaysPastDue,
                        Balance: a.Balance);
                })
                .OrderByDescending(r => r.DaysPastDue)
                .ThenByDescending(r => Math.Abs(r.Balance))
                .ToList() ?? new List<KpiArInvoiceRow>();

            var overBudgetProjects = (util ?? Array.Empty<UtilizationRow>())
                .Where(u => string.Equals(u.RiskStatus, "Over budget", StringComparison.OrdinalIgnoreCase))
                .OrderBy(u => u.RemainingEngHours)
                .Select(u => new KpiProjectDrilldownRow(
                    Wbs1: u.Wbs1,
                    ProjectName: u.ProjectName,
                    Pm: u.Pm,
                    OverByHours: Math.Abs(Math.Min(0.0, u.RemainingEngHours)),
                    PercentEngUsed: u.PercentEngUsed,
                    PercentBilled: u.PercentBilled,
                    PercentBilledWithUnposted: u.PercentBilledWithUnposted,
                    HasUnpostedBilling: u.HasUnpostedBilling,
                    HasFee: Math.Abs(u.Fee) > AnalyticsThresholds.RoundingDollarFloor))
                .ToList();

            var alertFxRate = snap?.UsdToCadRate ?? FxRates.UnloadedRate;
            var backlogRows = rows
                .Select(r =>
                {
                    var fx = OrgFx.IsUsaOrg(r?.Org) ? alertFxRate : 1.0;
                    var fee = (r?.TotalFee ?? 0.0) * fx;
                    var billed = (r?.FeeBilled ?? 0.0) * fx;
                    var unposted = (r?.UnpostedFeeBilled ?? 0.0) * fx;
                    var backlog = fee - (billed + unposted);
                    return new KpiBacklogRow(
                        Wbs1: r?.Wbs1 ?? string.Empty,
                        ProjectName: r?.Name ?? string.Empty,
                        Pm: r?.Pm ?? string.Empty,
                        Fee: fee,
                        FeeBilled: billed,
                        UnpostedFeeBilled: unposted,
                        Backlog: backlog,
                        PercentBilled: r?.PercentBilled ?? 0.0);
                })
                .Where(x => Math.Abs(x.Backlog) > AnalyticsThresholds.RoundingDollarFloor)
                .OrderByDescending(x => x.Backlog)
                .ToList();

            var laggingBurnRows = rows
                .Select(r =>
                {
                    // D65 (Codex 20 Dec): the same inputs as the alert's trigger (FinancialsHeadlineCalculator): engineering
                    // PLUS drafting hours over both budgets, and billed including unposted invoices. The rows used to use
                    // engineering alone and posted billing only, so the alert could fire over an empty list.
                    var engBudget = (r?.EngBudget ?? 0.0) + (r?.DraftBudget ?? 0.0);
                    var engHours = (r?.EngHrs ?? 0.0) + (r?.DraftHrs ?? 0.0);
                    var pctUsed = engBudget <= AnalyticsThresholds.RoundingDollarFloor ? 0.0 : engHours / engBudget;
                    return new
                    {
                        Row = new KpiBudgetBurnRow(
                            Wbs1: r?.Wbs1 ?? string.Empty,
                            ProjectName: r?.Name ?? string.Empty,
                            Pm: r?.Pm ?? string.Empty,
                            EngHours: engHours,
                            EngBudget: engBudget,
                            PercentUsed: pctUsed,
                            RemainingHours: engBudget - engHours),
                        PercentBilled = r?.PercentBilledWithUnposted ?? 0.0
                    };
                })
                .Where(x => (x.Row.PercentUsed - x.PercentBilled) >= AnalyticsThresholds.BillingLaggingBurnDeltaThreshold && x.Row.PercentUsed >= AnalyticsThresholds.BillingLaggingBurnPercentFloor)
                .OrderByDescending(x => (x.Row.PercentUsed - x.PercentBilled))
                .Select(x => x.Row)
                .ToList();

            ExecutiveAlert CreateAlert(string title, string message)
            {
                var t = (title ?? string.Empty).Trim();
                if (t.IndexOf("AR", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    t.IndexOf("60", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return new ExecutiveAlert(
                        t,
                        message,
                        ArOutstandingRows: arRowsOver60,
                        ArInvoiceRows: arInvoiceRowsOver60);
                }

                if (t.IndexOf("AR", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return new ExecutiveAlert(
                        t,
                        message,
                        ArOutstandingRows: arRowsAll);
                }

                if (t.IndexOf("Over Budget", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return new ExecutiveAlert(
                        t,
                        message,
                        ProjectDrilldownRows: overBudgetProjects) { Scoped = true };
                }

                if (t.IndexOf("Backlog", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return new ExecutiveAlert(
                        t,
                        message,
                        BacklogRows: backlogRows) { Scoped = true };
                }

                if (t.IndexOf("Burn", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Billing Lagging", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return new ExecutiveAlert(
                        t,
                        message,
                        BudgetBurnRows: laggingBurnRows) { Scoped = true };
                }

                return new ExecutiveAlert(t, message);
            }

            // D55 (Codex 20 Dec): a failed AR read is "unavailable", never the all-clear "No open AR over 60 days".
            if (deltek == null || !deltek.ArLoaded)
            {
                list.Add(CreateAlert(
                    "AR > 60 Days",
                    "Data unavailable (Deltek AR aging not loaded)."));
            }
            else if (deltek.ArOver60 > 0.0)
            {
                list.Add(CreateAlert(
                    "AR > 60 Days",
                    "Over 60 days: " + deltek.ArOver60.ToString("C0") + "."));
            }
            else if (arInvoiceRowsOver60.Any(r => r.Balance > AnalyticsThresholds.RoundingDollarFloor))
            {
                // D61 (Codex 20 Dec): a net of zero or less over 60 days can hide an overdue debit behind a credit; that
                // is not "No open AR over 60 days".
                var debits = arInvoiceRowsOver60.Where(r => r.Balance > AnalyticsThresholds.RoundingDollarFloor).Sum(r => r.Balance);
                list.Add(CreateAlert(
                    "AR > 60 Days",
                    string.Format(CultureInfo.CurrentCulture,
                        "Net over 60 days is {0:C0}, but {1:C0} of invoices that old are open, offset by credits.",
                        deltek.ArOver60, debits)));
            }
            else
            {
                list.Add(CreateAlert(
                    "AR > 60 Days",
                    "No open AR over 60 days."));
            }

            // Projects over budget
            if (util == null || util.Length == 0)
            {
                list.Add(CreateAlert("Projects Over Budget", "Data unavailable (portfolio snapshot not loaded)."));
            }
            else
            {
                var over = util.Where(u => string.Equals(u.RiskStatus, "Over budget", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(u => u.RemainingEngHours)
                    .ToList();

                if (over.Count == 0)
                {
                    list.Add(CreateAlert("Projects Over Budget", $"No projects currently {OverBudgetNames.Engineering}."));
                }
                else
                {
                    var top = over.Take(3).Select(u => $"{u.Wbs1} {u.ProjectName} ({u.RemainingEngHours:N1} hrs)").ToList();
                    list.Add(CreateAlert(
                        "Projects Over Budget",
                        $"{over.Count:N0} projects {OverBudgetNames.Engineering}. Top: {string.Join("; ", top)}"));
                }
            }

            // Backlog trend - requires history not currently available. Row 10571, item 7: it was titled "Backlog Declining"
            // on every load, though nothing is measured; the title now names the check and the line says it is not measured.
            list.Add(CreateAlert(
                BacklogTrendAlertTitle,
                "Not measured: this window does not yet compare the backlog with earlier weeks, so it cannot say whether the backlog is rising or falling."));

            // Optional: billing lag vs burn (local)
            if (headline != null)
            {
                // Use TotalFeeBilledWithUnposted so the "billing lagging burn" alert
                // does not false-fire purely because PRSummaryMain hasn't been posted
                // yet for the current period: it is every invoice (BillingSql).
                var pctBilled = Math.Abs(headline.TotalFees) > AnalyticsThresholds.RoundingDollarFloor
                    ? headline.TotalFeeBilledWithUnposted / headline.TotalFees
                    : 0.0;
                var burn = headline.PercentHoursSpent;
                if ((burn - pctBilled) >= AnalyticsThresholds.BillingLaggingBurnDeltaThreshold && burn >= AnalyticsThresholds.BillingLaggingBurnPercentFloor)
                {
                    // D65 (Codex 20 Dec): say when no single project crosses the per-project threshold.
                    var where = laggingBurnRows.Count > 0
                        ? $" {laggingBurnRows.Count:N0} project(s) cross the same threshold on their own (listed)."
                        : " No single project crosses the threshold on its own; the gap is portfolio-wide.";
                    list.Add(CreateAlert(
                        "Billing Lagging Burn",
                        $"Burn (engineering + drafting hours) is {burn:P0} vs billed incl. unposted {pctBilled:P0}." + where + " Consider reviewing billing cadence on high-burn projects."));
                }
            }

            return list;
        }
    }

    public sealed record ExecutiveSummaryResult(
        DateTimeOffset GeneratedAt,
        List<ExecutiveKpi> Kpis,
        List<ExecutiveTrend> Trends,
        List<ExecutiveAlert> Alerts,
        DateTime? MaxPostedPeriod = null,
        bool SnapshotLoaded = true,
        bool DeltekLoaded = true,
        bool TrendLoaded = true,
        IReadOnlyList<string>? SchemaDriftMessages = null,
        IReadOnlyList<string>? LoaderFailureMessages = null);

    public sealed record ExecutiveKpi(
        string Title,
        string ValueText,
        string SubText,
        string StatusMessage,
        IReadOnlyList<KpiProjectDrilldownRow>? ProjectDrilldownRows = null,
        IReadOnlyList<KpiCashHistoryRow>? CashHistoryRows = null,
        IReadOnlyList<KpiArOutstandingRow>? ArOutstandingRows = null,
        IReadOnlyList<KpiArInvoiceRow>? ArInvoiceRows = null,
        IReadOnlyList<KpiBacklogRow>? BacklogRows = null,
        IReadOnlyList<KpiBillingsRow>? BillingsRows = null,
        IReadOnlyList<KpiBudgetBurnRow>? BudgetBurnRows = null,
        IReadOnlyList<KpiDeliveryRiskRow>? DeliveryRiskRows = null,
        IReadOnlyList<KpiUtilizationRow>? UtilizationRows = null,
        IReadOnlyList<KpiCashAccountRow>? CashAccountRows = null,
        ScopeKind Scope = ScopeKind.None,
        // Optional one-line headline footnote rendered directly on the tile
        // (under ValueText). Distinct from SubText, which is the longer prose
        // surfaced only in the drill-in dialog. Populate when there's
        // material context the reader needs without clicking — e.g. AR
        // Outstanding's "of which $X is in active legal collections".
        string InlineSubText = "")
    {
        public static ExecutiveKpi NotSourced(string title, string message, ScopeKind scope = ScopeKind.None)
            => new(title, "N/A", "", message, Scope: scope);

        public static ExecutiveKpi DataUnavailable(string title, string reason, ScopeKind scope = ScopeKind.None)
            => new(title, "Data unavailable", "", reason, Scope: scope);
    }

    public sealed record ExecutiveTrend(
        string Title,
        string ValueText,
        string StatusMessage,
        double[]? Values,
        IReadOnlyList<TrendPayerRow>? TrendPayerRows = null,
        IReadOnlyList<KpiDeliveryRiskRow>? DeliveryRiskRows = null,
        ScopeKind Scope = ScopeKind.None)
    {
        public static ExecutiveTrend NotSourced(string title, string message, ScopeKind scope = ScopeKind.None)
            => new(title, "N/A", message, null, Scope: scope);

        public static ExecutiveTrend DataUnavailable(string title, string reason, ScopeKind scope = ScopeKind.None)
            => new(title, "Data unavailable", reason, null, Scope: scope);
    }

    public sealed record ExecutiveAlert(
        string Title,
        string Message,
        IReadOnlyList<KpiProjectDrilldownRow>? ProjectDrilldownRows = null,
        IReadOnlyList<KpiArOutstandingRow>? ArOutstandingRows = null,
        IReadOnlyList<KpiArInvoiceRow>? ArInvoiceRows = null,
        IReadOnlyList<KpiBacklogRow>? BacklogRows = null,
        IReadOnlyList<KpiBudgetBurnRow>? BudgetBurnRows = null)
    {
        /// <summary>Item 5 (row 10464): the alert is built from the jobs of the scope chosen (over budget, backlog, billing lagging burn), not
        /// from the whole firm (the AR alerts). Its copied text then names the scope, as a scoped KPI tile's does (B4).</summary>
        public bool Scoped { get; init; }
    }

    public sealed record KpiProjectDrilldownRow(
        string Wbs1,
        string ProjectName,
        string Pm,
        double OverByHours,
        double PercentEngUsed,
        double PercentBilled,
        double PercentBilledWithUnposted,
        bool HasUnpostedBilling,
        // Row 10707: false for a job with no fee, whose billed share is a share of nothing (PercentText.Share's own test).
        bool HasFee = true);

    public sealed record KpiCashHistoryRow(
        string Period,
        double Total,
        double Cad,
        double Usa,
        double Bcc);

    public sealed record KpiCashAccountRow(
        string Company,
        string Account,
        string Org,
        string Currency,
        double Balance)
    {
        /// <summary>The currency the balance is in, for text that shows it beside a plain "$" (Currency holds the bank's org).</summary>
        public string CurrencyCode => OrgFx.IsUsaOrg(Currency) ? "USD" : "CAD";
    }

    public sealed record KpiArOutstandingRow(
        string Wbs1,
        string ProjectName,
        string Pm,
        double Total,
        double Current,
        double Aged31To60,
        double Aged61To90,
        double Aged90Plus,
        DateTime? OldestInvoiceDate,
        // Open balance on lines with no due or invoice date: in Total, in no age bucket.
        double Undated = 0.0);

    public sealed record KpiArInvoiceRow(
        string Wbs1,
        string ProjectName,
        string Pm,
        string Invoice,
        string ClientId,
        string ClientName,
        DateTime? InvoiceDate,
        DateTime? DueDate,
        int DaysPastDue,
        double Balance);

    public sealed record KpiBacklogRow(
        string Wbs1,
        string ProjectName,
        string Pm,
        double Fee,
        double FeeBilled,
        double UnpostedFeeBilled,
        double Backlog,
        double PercentBilled)
    {
        public double FeeBilledWithUnposted => FeeBilled + UnpostedFeeBilled;
        public double PercentBilledWithUnposted => Math.Abs(Fee) > AnalyticsThresholds.RoundingDollarFloor ? FeeBilledWithUnposted / Fee : 0;
        public bool   HasUnpostedBilling => UnpostedBilling.Has(UnpostedFeeBilled);
    }

    public sealed record KpiBillingsRow(
        string Wbs1,
        string ProjectName,
        string Pm,
        double FeeBilled,
        double UnpostedFeeBilled,
        double Fee,
        double PercentBilled,
        double ContributionPercent)
    {
        /// <summary>1-32a (third review, 23 Dec): false when the scope's billing adds up to nothing, so there is no share to show.</summary>
        public bool HasContribution { get; init; } = true;
        public double FeeBilledWithUnposted => FeeBilled + UnpostedFeeBilled;
        public double PercentBilledWithUnposted => Math.Abs(Fee) > AnalyticsThresholds.RoundingDollarFloor ? FeeBilledWithUnposted / Fee : 0;
        public bool   HasUnpostedBilling => UnpostedBilling.Has(UnpostedFeeBilled);
    }

    public sealed record KpiBudgetBurnRow(
        string Wbs1,
        string ProjectName,
        string Pm,
        double EngHours,
        double EngBudget,
        double PercentUsed,
        double RemainingHours);

    public sealed record KpiDeliveryRiskRow(
        string Wbs1,
        string ProjectName,
        string Pm,
        string DeliveryRisk,
        string BudgetStatus,
        double PercentEngUsed,
        double RemainingHours);

    public sealed record KpiUtilizationRow(
        string Wbs1,
        string ProjectName,
        string Pm,
        double BillableHours,
        double NonBillableHours,
        double TotalHours,
        double UtilizationPct);

    /// <summary>One project behind a trend. A null amount could not be read (E1): shown as a dash, never $0.</summary>
    /// <summary>A14: of the jobs in scope (those of <paramref name="scopedAr"/>) that owe money, the one with the most more than
    /// 90 days old, then the most owing; null when none owes. Amounts are in each job's own currency, as the AR list is.</summary>
    internal static class CollectionRisk
    {
    internal static (string Name, double Over90, double Owing)? Top(
        IEnumerable<ArProjectOutstandingRow> projectRows, IEnumerable<TrendPayerAmountRow> scopedAr)
    {
        var names = scopedAr.GroupBy(a => (a.Wbs1 ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().PayerName, StringComparer.OrdinalIgnoreCase);
        var top = projectRows
            .Where(r => names.ContainsKey((r.Wbs1 ?? string.Empty).Trim()) && r.Total > AnalyticsThresholds.RoundingDollarFloor)
            .OrderByDescending(r => Math.Max(0, r.Aged90Plus))
            .ThenByDescending(r => r.Total)
            .ThenBy(r => r.Wbs1, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        return top == null ? null : (names[(top.Wbs1 ?? string.Empty).Trim()], Math.Max(0, top.Aged90Plus), top.Total);
    }
    }

    public sealed record TrendPayerRow(
        string Wbs1,
        string ProjectName,
        string Pm,
        string PayerName,
        double Amount,
        double? BilledAmount,
        double? ArOutstandingAmount);
}
