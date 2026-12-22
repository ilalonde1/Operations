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

        // The WIP (Unbilled Earned) tile stays hidden until finance signs off. D70 (Codex 20 Dec): the loader reads this
        // too, so it does not run the WIP read for a tile nobody sees.
        internal static readonly bool HideUnbilledEarned = true;

        // D55 (Codex 20 Dec) and C3-N1..N3 (row 10464): the one wording every tile and trend built on a failed AR read uses.
        private const string ArReadFailed = "The AR read from Deltek failed";

        /// <summary>D60: the caveat of every tile built on cash whose sub-ledger read failed (Cash Position, Liquidity).</summary>
        private static string CashGlOnlyText(ExecutiveSummaryDeltekData d) => string.Format(CultureInfo.CurrentCulture,
            "GL ONLY: what Deltek's GL summary holds, up to period {0}. The ledgers could not be read, so receipts and payments not yet in the GL summary are left out.",
            d.CashPeriod ?? "");

        /// <summary>Row 10464: ledger lines on a cash account that match no single bank account, CAD and USD apart; empty when none.</summary>
        private static string CashUnmatchedText(ExecutiveSummaryDeltekData d)
        {
            var parts = new[] { ("CAD", d.CashUnmatchedCad), ("USD", d.CashUnmatchedUsd) }
                .Where(p => Math.Abs(p.Item2) > AnalyticsThresholds.RoundingDollarFloor)
                .Select(p => string.Format(CultureInfo.CurrentCulture, "{0} {1:N0}", p.Item1, p.Item2));
            var amounts = string.Join(" and ", parts);
            return amounts.Length == 0 ? "" : $"  Ledger lines not matched to a bank account: {amounts} (last {CashFinancialsService.OverlayPeriods} GL periods).";
        }

        /// <summary>Row 10464: open AR on lines with no due or invoice date, which no age bucket holds; empty when none. The
        /// project rows are already CAD-equivalent (ArFinancialsService converts each).</summary>
        private static string UndatedArText(ExecutiveSummaryDeltekData d, string then)
        {
            var undated = d.ArProjectRows.Sum(r => r.Undated);
            return Math.Abs(undated) <= AnalyticsThresholds.RoundingDollarFloor ? ""
                : string.Format(CultureInfo.CurrentCulture, " {0:C0} CAD-equivalent of open AR has no due or invoice date, {1}", undated, then);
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
                            .Select(r => new PortfolioTrendPoint(r.SnapshotDate, r.HealthyCount, r.WatchCount, r.CriticalCount, r.TotalProjects))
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
        internal static bool CanCache(FinancialsSnapshot? snap, PortfolioTrendPoint[]? trend, ExecutiveSummaryDeltekData? deltek)
            => snap is not null && deltek is not null && trend is { Length: > 0 };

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
                if (deltek is { CashLoaded: false }) return ExecutiveKpi.DataUnavailable("Cash Position", "The cash read from Deltek failed, so this figure is not shown. Try Refresh.", ScopeKind.Firmwide);
    if (deltek == null) return ExecutiveKpi.DataUnavailable("Cash Position", "Deltek cash/GL dataset unavailable.", ScopeKind.Firmwide);

    var usdCadEquivalent = deltek.CashUsa * deltek.CashUsdToCadRate;
    var lines = new List<string>
    {
        string.Format(CultureInfo.CurrentCulture, "CAD bank balances: {0:C0}", deltek.CashCad),
        string.Format(CultureInfo.CurrentCulture, "USD bank balances: {0:C0} (= {1:C0} CAD @ {2:0.00})",
            deltek.CashUsa, usdCadEquivalent, deltek.CashUsdToCadRate)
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
            "What Deltek's GL summary holds, up to period {0}, plus {1:C0} CAD-equivalent that is in the ledgers up to today but not yet in the GL summary.",
            deltek.CashPeriod ?? "", deltek.CashOverlayCadEquivalent)
        : CashGlOnlyText(deltek);

    return new ExecutiveKpi(
        "Cash Position",
        deltek.CashCombinedCadEquivalent.ToString("C0"),
        overlayText + CashUnmatchedText(deltek) + "  " + breakdown + ". History rows show what the GL summary holds up to each month, without what is only in the ledgers, CAD-equivalent at the same rate; the newest month may be unfinished.",
        "",
        null,
        deltek.CashHistory
            .Select(h => new KpiCashHistoryRow(
                Period: h.Period,
                // D59 (Codex 20 Dec): CAD-equivalent, like the tile. CAD 100 + USD 100 used to show 200 here against 236.
                Total: h.Cad + (h.Usa * deltek.CashUsdToCadRate) + h.Bcc,
                Cad: h.Cad,
                Usa: h.Usa,
                Bcc: h.Bcc))
            .ToList(),
        CashAccountRows: deltek.CashPerAccount
            .Select(a => new KpiCashAccountRow(a.Company, a.Account, a.Org, a.Currency, a.Balance))
            .ToList(),
        Scope: ScopeKind.Firmwide);
}, "Deltek/ODBC CFGBanks+GLSummary"));

            kpis.Add(SafeKpi("Liquidity (Cash + AR)", () =>
            {
                // D55 (Codex 20 Dec): a failed cash read shows as unavailable here, never as a number built on zero.
                if (deltek is { CashLoaded: false }) return ExecutiveKpi.DataUnavailable("Liquidity (Cash + AR)", "The cash read from Deltek failed, so this figure is not shown. Try Refresh.", ScopeKind.Firmwide);
                // D55 (Codex 20 Dec): a failed AR read shows as unavailable here, never as a number built on zero.
                if (deltek is { ArLoaded: false }) return ExecutiveKpi.DataUnavailable("Liquidity (Cash + AR)", ArReadFailed + ", so this figure is not shown. Try Refresh.", ScopeKind.Firmwide);
                if (deltek == null) return ExecutiveKpi.DataUnavailable("Liquidity (Cash + AR)", "Deltek cash/AR dataset unavailable.", ScopeKind.Firmwide);

                var cashCadEquiv = deltek.CashCombinedCadEquivalent;
                var arFirmwideCadEquiv = deltek.ArFirmwideOutstanding;
                var liquidity = cashCadEquiv + arFirmwideCadEquiv;

                var arBreakdown = deltek.ArFirmwideOutstandingUsa > AnalyticsThresholds.UsaArBreakdownDisplayThreshold
                    ? string.Format(
                        CultureInfo.CurrentCulture,
                        " (CAD AR {0:C0} + USA AR {1:C0} → {2:C0} CAD-equiv @ {3:0.00})",
                        deltek.ArFirmwideOutstandingCad,
                        deltek.ArFirmwideOutstandingUsa,
                        deltek.ArFirmwideOutstandingUsa * deltek.ArFirmwideUsdToCadRate,
                        deltek.ArFirmwideUsdToCadRate)
                    : string.Empty;

                var subText = string.Format(
                    CultureInfo.CurrentCulture,
                    "Cash on hand {0:C0} + firmwide AR {1:C0}{2} = {3:C0} of near-cash assets. AR is what clients have been billed but haven't paid yet — typically settles within 30-60 days. All values CAD-equivalent.",
                    cashCadEquiv,
                    arFirmwideCadEquiv,
                    arBreakdown,
                    liquidity);
                if (!deltek.CashOverlayLoaded) subText += " " + CashGlOnlyText(deltek);

                return new ExecutiveKpi(
                    "Liquidity (Cash + AR)",
                    liquidity.ToString("C0"),
                    subText,
                    "",
                    Scope: ScopeKind.Firmwide);
            }, "Deltek/ODBC CFGBanks+GLSummary+AR"));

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
                    "Sum of open invoice balances (AR.InvBalanceSourceCurrency) on every job, the staff, partner and intercompany numbers included; the Clients tab counts client jobs only. Drilldown rows show firmwide AR aging and are not filtered by the Scope toggle." + UndatedArText(deltek, "so it is in this total but in no age bucket.") + collectionsDetail,
                    "",
                    null,
                    null,
                    arRows,
                    arInvoiceRows,
                    Scope: ScopeKind.Firmwide,
                    InlineSubText: collectionsInline);
            }, "Deltek/ODBC AR"));
            kpis.Add(SafeKpi("AR > 60 Days", () =>
            {
                // D55 (Codex 20 Dec): a failed AR read shows as unavailable here, never as a number built on zero.
                if (deltek is { ArLoaded: false }) return ExecutiveKpi.DataUnavailable("AR > 60 Days", ArReadFailed + ", so this figure is not shown. Try Refresh.", ScopeKind.Firmwide);
                if (deltek == null) return ExecutiveKpi.DataUnavailable("AR > 60 Days", "Deltek AR dataset unavailable.", ScopeKind.Firmwide);

                var ar60Rows = deltek.ArProjectRows
                    .Where(a => Math.Abs(a.Aged61To90 + a.Aged90Plus) > AnalyticsThresholds.RoundingDollarFloor)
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
                    "Open AR more than 60 days old, every job. Days are counted from the invoice date: no open invoice in Deltek has a due date (one that had would be counted from it). Drilldown rows show firmwide AR aging and are not filtered by the Scope toggle." + UndatedArText(deltek, "so its age is unknown and it is not counted here."),
                    "",
                    null,
                    null,
                    ar60Rows,
                    ar60InvoiceRows,
                    Scope: ScopeKind.Firmwide);
            }, "Deltek/ODBC AR"));

            // Per-project FX so breakdown totals match the CAD-equivalent headline tile.
            var fxRate = snap?.UsdToCadRate ?? 1.36;

            // Hide the "WIP (Unbilled Earned)" card unconditionally until finance
            // signs off on showing it. The WIP math is fixed to KOR's Deltek sign
            // convention (positive = earned-not-yet-invoiced), but publishing the
            // tile is still a business decision pending finance-lead approval.
            if (!HideUnbilledEarned)
            {
                                    kpis.Add(SafeKpi("WIP (Unbilled Earned)", () =>
            {
                if (deltek == null)
                    return ExecutiveKpi.DataUnavailable("WIP (Unbilled Earned)", "Deltek PRSummaryMain dataset unavailable.", ScopeKind.Scoped);
                if (!deltek.WipDataLoaded)
                    return ExecutiveKpi.DataUnavailable(
                        "WIP (Unbilled Earned)",
                        "WIP data unavailable — check Deltek connection.",
                        ScopeKind.Scoped);
                if (!deltek.RevenueGenerationDetected)
                    return ExecutiveKpi.DataUnavailable(
                        "WIP (Unbilled Earned)",
                        "Revenue Generation disabled in Deltek — WIP cannot be computed.",
                        ScopeKind.Scoped);

                var period = string.IsNullOrWhiteSpace(deltek.WipUnbilledPeriod) ? "n/a" : deltek.WipUnbilledPeriod;
                var wipRows = deltek.WipProjectRows
                    .Select(w =>
                    {
                        rowByWbs.TryGetValue((w.Wbs1 ?? string.Empty).Trim(), out var proj);
                        var rawFee = proj?.TotalFee ?? 0.0;
                        var feeCad = OrgFx.IsUsaOrg(proj?.Org) ? rawFee * fxRate : rawFee;
                        var pctFee = Math.Abs(feeCad) > AnalyticsThresholds.RoundingDollarFloor
                            ? (w.Net / feeCad)
                            : 0.0;
                        return new KpiWipUnbilledRow(
                            Wbs1: w.Wbs1 ?? string.Empty,
                            ProjectName: proj?.Name ?? string.Empty,
                            Pm: proj?.Pm ?? string.Empty,
                            Earned: w.Earned,
                            Overbilled: w.Overbilled,
                            Net: w.Net,
                            NetAsPercentOfFee: pctFee,
                            Period: w.Period);
                    })
                    .ToList();
                if (wipRows.Count == 0)
                {
                    wipRows.Add(new KpiWipUnbilledRow(
                        Wbs1: "Portfolio",
                        ProjectName: "No project-level WIP rows returned; showing portfolio totals",
                        Pm: "",
                        Earned: deltek.WipUnbilled,
                        Overbilled: deltek.WipOverbilled,
                        Net: deltek.WipUnbilledNet,
                        NetAsPercentOfFee: 0.0,
                        Period: period));
                }

                var sub =
                    "Firmwide as of period " + period + ": earned " + deltek.FirmWipUnbilled.ToString("C0") +
                    " | overbilled " + deltek.FirmWipOverbilled.ToString("C0") +
                    " | net " + deltek.FirmWipNet.ToString("C0") + "." + "\n" +
                    "Current scope (watchlist or all-active): earned " + deltek.WipUnbilled.ToString("C0") +
                    " | overbilled " + deltek.WipOverbilled.ToString("C0") +
                    " | net " + deltek.WipUnbilledNet.ToString("C0") + "." + "\n" +
                    "Source: PRSummaryMain. Uses Unbilled column when populated, else proxy = cumulative (BilledFee else Revenue) − Billed.";

                return new ExecutiveKpi(
                    "WIP (Unbilled Earned)",
                    deltek.WipUnbilled.ToString("C0"),
                    sub,
                    "",
                    null,
                    null,
                    null,
                    null,
                    wipRows,
                    Scope: ScopeKind.Scoped);
            }, "Deltek/ODBC PRSummaryMain"));
            }

            kpis.Add(SafeKpi("Backlog", () =>
            {
                if (headline == null) return ExecutiveKpi.DataUnavailable("Backlog", "Deltek/ODBC snapshot unavailable.", ScopeKind.Scoped);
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
                    "Fee remaining not yet billed across the current scope (watchlist or all-active per Scope toggle): Σ TotalFee − Σ invoices to date (Deltek LedgerAR), current whether or not Deltek has posted the month. Lifetime per project — not period-filtered. USA-org rows are FX-converted to CAD-equivalent at " + fxRate.ToString("0.00", CultureInfo.InvariantCulture) + ".",
                    "",
                    null,
                    null,
                    null,
                    null,
                    null,
                    backlogRows,
                    Scope: ScopeKind.Scoped);
            }, "Deltek/ODBC snapshot"));

            kpis.Add(SafeKpi("Billings To Date", () =>
            {
                if (headline == null) return ExecutiveKpi.DataUnavailable("Billings To Date", "Deltek/ODBC snapshot unavailable.", ScopeKind.Scoped);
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
                        var contribution = Math.Abs(denominator) > AnalyticsThresholds.RoundingDollarFloor
                            ? (billedAll / denominator)
                            : 0.0;
                        return new KpiBillingsRow(
                            Wbs1: r?.Wbs1 ?? string.Empty,
                            ProjectName: r?.Name ?? string.Empty,
                            Pm: r?.Pm ?? string.Empty,
                            FeeBilled: billedPosted,
                            UnpostedFeeBilled: unposted,
                            Fee: fee,
                            PercentBilled: r?.PercentBilled ?? 0.0,
                            ContributionPercent: contribution);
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
                    "Lifetime fee billed across the current scope (watchlist or all-active per Scope toggle). It is the jobs' invoices in Deltek (LedgerAR), current whether or not Deltek has posted the month. Not period-filtered. For period-specific billings see the P&L Report tab. USA-org rows are FX-converted to CAD-equivalent at " + fxRate.ToString("0.00", CultureInfo.InvariantCulture) + ".",
                    "",
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    billingsRows,
                    Scope: ScopeKind.Scoped);
            }, "Deltek/ODBC snapshot"));

            // D57 (Codex 20 Dec): the firm-health tiles name the 12 whole months they cover.
            string FirmHealthWindowText()
                => deltek is { FirmHealthFromPeriod: > 0, FirmHealthToPeriod: > 0 }
                    ? string.Format(CultureInfo.CurrentCulture, "12 whole months {0} - {1}: ",
                        PrSummaryPeriod.Label(deltek.FirmHealthFromPeriod.ToString(CultureInfo.InvariantCulture)),
                        PrSummaryPeriod.Label(deltek.FirmHealthToPeriod.ToString(CultureInfo.InvariantCulture)))
                    : "Trailing 12 months: ";

            kpis.Add(SafeKpi("Net Multiplier", () =>
            {
                if (deltek == null || !deltek.FirmHealthDataLoaded)
                    return ExecutiveKpi.DataUnavailable("Net Multiplier", "Firm-health dataset unavailable.", ScopeKind.Firmwide);
                if (deltek.DirectLaborCost12Mo <= AnalyticsThresholds.RoundingDollarFloor)
                    return ExecutiveKpi.DataUnavailable("Net Multiplier", "No trailing-12mo direct labor cost recorded.", ScopeKind.Firmwide);

                var multiplier = deltek.NetMultiplier;
                var caption = string.Format(
                    CultureInfo.CurrentCulture,
                    FirmHealthWindowText() + "firmwide Net Service Revenue ({0:C0}) over Direct Labor Cost ({1:C0}). AEC industry rule of thumb: ≥ 3.0 healthy, ≥ 3.5 strong.",
                    deltek.NetServiceRevenue12Mo,
                    deltek.DirectLaborCost12Mo);
                return new ExecutiveKpi(
                    "Net Multiplier",
                    multiplier.ToString("F2", CultureInfo.CurrentCulture),
                    caption,
                    "",
                    Scope: ScopeKind.Firmwide);
            }, "Deltek/ODBC LedgerAR + tkDetail"));

            // Labor margin only: NSR - DLC. Does not subtract overhead. Kept
            // alongside the new "Net Income (T12mo)" tile (which is overhead-
            // inclusive, sourced from GLSummary like the GL P&L tab) so users
            // can see both lenses: labor margin and bottom-line P&L.
            kpis.Add(SafeKpi("Labor Margin (T12mo)", () =>
            {
                if (deltek == null || !deltek.FirmHealthDataLoaded)
                    return ExecutiveKpi.DataUnavailable("Labor Margin (T12mo)", "Firm-health dataset unavailable.", ScopeKind.Firmwide);
                if (deltek.DirectLaborCost12Mo <= AnalyticsThresholds.RoundingDollarFloor)
                    return ExecutiveKpi.DataUnavailable("Labor Margin (T12mo)", "No trailing-12mo direct labor cost recorded.", ScopeKind.Firmwide);

                var caption = string.Format(
                    CultureInfo.CurrentCulture,
                    FirmHealthWindowText() + "Net Service Revenue ({0:C0}) minus Direct Labor Cost ({1:C0}). Labor-margin lens: overhead (rent, software, admin, IT, marketing) is NOT subtracted. For the true bottom line including overhead see the Net Income (T12mo) tile or the GL P&L tab.",
                    deltek.NetServiceRevenue12Mo,
                    deltek.DirectLaborCost12Mo);
                return new ExecutiveKpi(
                    "Labor Margin (T12mo)",
                    deltek.NetProfit12Mo.ToString("C0", CultureInfo.CurrentCulture),
                    caption,
                    "",
                    Scope: ScopeKind.Firmwide);
            }, "Deltek/ODBC LedgerAR + tkDetail"));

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
                    "Trailing 12 months posted ({0} - {1}) firmwide Net Income from GLSummary: Revenue {2:C0} - Expenses {3:C0}. Includes ALL chart-of-accounts overhead (rent, software, admin staff, IT, marketing, principal compensation). This is the bottom-line P&L number - same source as the GL P&L tab. USA-org rows FX-converted to CAD-equivalent.",
                    FormatPeriod(deltek.GlPnlFromPeriod),
                    FormatPeriod(deltek.GlPnlToPeriod),
                    deltek.GlRevenue12Mo,
                    deltek.GlExpenses12Mo);

                return new ExecutiveKpi(
                    "Net Income (T12mo)",
                    deltek.GlNetIncome12Mo.ToString("C0", CultureInfo.CurrentCulture),
                    caption,
                    "",
                    Scope: ScopeKind.Firmwide);
            }, "Deltek/ODBC GLSummary"));

            kpis.Add(SafeKpi("Days Sales Outstanding", () =>
            {
                // D55 (Codex 20 Dec): a failed AR read shows as unavailable here, never as a number built on zero.
                if (deltek is { ArLoaded: false }) return ExecutiveKpi.DataUnavailable("Days Sales Outstanding", ArReadFailed + ", so this figure is not shown. Try Refresh.", ScopeKind.Firmwide);
                if (deltek == null || !deltek.FirmHealthDataLoaded)
                    return ExecutiveKpi.DataUnavailable("Days Sales Outstanding", "Firm-health dataset unavailable.", ScopeKind.Firmwide);
                if (deltek.NetServiceRevenue12Mo <= AnalyticsThresholds.RoundingDollarFloor)
                    return ExecutiveKpi.DataUnavailable("Days Sales Outstanding", "No trailing-12mo billing run rate to compute DSO.", ScopeKind.Firmwide);

                var dso = deltek.DaysSalesOutstanding;
                var caption = string.Format(
                    CultureInfo.CurrentCulture,
                    "Average days an invoice sits in AR before collection. (AR Outstanding {0:C0} / billed {1:C0}) × 365; billed over " + FirmHealthWindowText().TrimEnd(' ', ':') + ".",
                    deltek.ArFirmwideOutstanding,
                    deltek.NetServiceRevenue12Mo);
                return new ExecutiveKpi(
                    "Days Sales Outstanding",
                    string.Format(CultureInfo.CurrentCulture, "{0:F0} days", dso),
                    caption,
                    "",
                    Scope: ScopeKind.Firmwide);
            }, "Deltek/ODBC LedgerAR + AR"));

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
                    SubText: "Count of projects rated Critical or At Risk by Delivery Risk (current scope: watchlist or all-active per Scope toggle).",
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
                        HasUnpostedBilling: u.HasUnpostedBilling))
                    .ToList();

                return new ExecutiveKpi(
                    "Projects Over Budget",
                    $"{over.Count:N0}",
                    over.Count > 0
                        ? $"Top: {string.Join(", ", top3)} (current scope: watchlist or all-active per Scope toggle)."
                        : "No projects currently flagged Over Budget by the engineering-hours risk rule (current scope).",
                    "",
                    projectRows,
                    Scope: ScopeKind.Scoped);
            }, "local compute"));

            kpis.Add(SafeKpi("Utilization", () =>
{
    if (deltek == null) return ExecutiveKpi.DataUnavailable("Utilization", "Deltek timesheet dataset unavailable.", ScopeKind.Firmwide);
    // D56 (Codex 20 Dec): a failed timesheet read is "failed", not "no hours".
    if (!deltek.UtilizationLoaded) return ExecutiveKpi.DataUnavailable("Utilization", "The timesheet read from Deltek failed, so this figure is not shown. Try Refresh.", ScopeKind.Firmwide);
    if (deltek.UtilizationTotalHours30 <= 0.0) return ExecutiveKpi.DataUnavailable("Utilization", "No timesheet hours found in the last 30 days.", ScopeKind.Firmwide);

    var pct = deltek.UtilizationPct30;
    // D58 (Codex 20 Dec): the window is the 30 whole days before today (no future time), and the drill holds the same
    // hours as the headline: time with no project is its own row and corrections are kept with their sign.
    var (utilStart, utilEnd) = UtilizationService.Last30DaysWindow(now.Date);
    var sub = string.Format(CultureInfo.CurrentCulture, "The 30 days {2:d} - {3:d}, firmwide active labor: {0:N1} billable hrs of {1:N1} total charged hrs. Billable = LaborCode NOT IN Admin/NonBillable AND WBS1 not in overhead prefixes. Drilldown rows mirror this firmwide scope; time charged to no project is the \"" + UtilizationService.NoProjectWbs1 + "\" row.", deltek.UtilizationBillableHours30, deltek.UtilizationTotalHours30, utilStart, utilEnd.AddDays(-1));
    if (!deltek.UtilizationRowsLoaded)
        sub += " The per-project breakdown could not be read, so no rows are listed.";
    var utilRows = deltek.UtilizationProjectRows
        .Select(u =>
        {
            rowByWbs.TryGetValue((u.Wbs1 ?? string.Empty).Trim(), out var proj);
            var nonBillable = u.TotalHours - u.BillableHours;
            return new KpiUtilizationRow(
                Wbs1: u.Wbs1 ?? string.Empty,
                ProjectName: proj?.Name ?? string.Empty,
                Pm: proj?.Pm ?? string.Empty,
                BillableHours: u.BillableHours,
                NonBillableHours: nonBillable,
                TotalHours: u.TotalHours,
                UtilizationPct: u.UtilizationPct ?? 0.0);
        })
        .OrderByDescending(u => u.UtilizationPct)
        .ThenByDescending(u => u.TotalHours)
        .ToList();

    return new ExecutiveKpi(
        Title: "Utilization",
        ValueText: pct.ToString("P1"),
        SubText: sub,
        StatusMessage: "",
        UtilizationRows: utilRows,
        Scope: ScopeKind.Firmwide);
}, "Deltek/ODBC tkDetail"));

            // D56 (Codex 20 Dec): the real-time LedgerAR segment of the revenue and billing trends. A failed read says so;
            // it used to leave "since <period>: $0".
            string RealtimeSegment(string label)
            {
                if (deltek == null) return string.Empty;
                if (!deltek.RealtimeOverlayLoaded) return " | Real-time LedgerAR read failed (not included)";
                return deltek.LedgerArInvoicedSincePeriod > 0
                    ? string.Format(
                        CultureInfo.CurrentCulture,
                        " | {0} since {1}-{2:00}: {3:C0} (LedgerAR)",
                        label,
                        deltek.LedgerArInvoicedSincePeriod / 100,
                        deltek.LedgerArInvoicedSincePeriod % 100,
                        deltek.LedgerArInvoicedSinceLatestPosted)
                    : string.Empty;
            }

            // D63 (Codex 20 Dec): one row per project over the union of the revenue and billing breakdowns, built by key
            // before sorting. The revenue list used to start from revenue rows only, so a project billed with no
            // revenue vanished from the earned-gap list (and the 251st project of a top-250 list read as $0 AR).
            List<TrendPayerRow> PayerRowsByProject(bool useRevenueAsAmount, bool withArOnly = false)
            {
                if (deltek == null) return new List<TrendPayerRow>();
                static string Key(TrendPayerAmountRow x) => (x.Wbs1 ?? string.Empty).Trim();
                var revenueByWbs = deltek.RevenuePayerRows.GroupBy(Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount), StringComparer.OrdinalIgnoreCase);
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
                        revenueByWbs.TryGetValue(key, out var revenue);
                        billedByWbs.TryGetValue(key, out var billed);
                        arByWbs.TryGetValue(key, out var ar);
                        return new TrendPayerRow(
                            Wbs1: key,
                            ProjectName: proj?.Name ?? string.Empty,
                            Pm: proj?.Pm ?? string.Empty,
                            PayerName: nameByWbs[key],
                            Amount: useRevenueAsAmount ? revenue : billed,
                            RevenueAmount: revenue,
                            BilledAmount: billed,
                            // E1 (second review 21 Dec): a failed AR read is "not known" on every row, never $0.
                            ArOutstandingAmount: deltek.ArLoaded ? ar : null);
                    })
                    .OrderByDescending(r => r.Amount)
                    .ThenBy(r => r.PayerName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            // Trends (best-effort; placeholders for not-sourced items)
            // "1mo / 3mo" labels use the latest closed PRSummaryMain period (and the
            // last 3) rather than calendar windows, since PRSummaryMain posts ~3
            // months behind real-time at KOR. Calendar windows produce misleading
            // $0 headlines in the steady state.
            trends.Add(SafeTrend("Revenue (Earned) (latest 1 / 3 periods)", () =>
            {
                if (deltek == null) return ExecutiveTrend.DataUnavailable("Revenue (Earned) (latest 1 / 3 periods)", "Deltek PRSummaryMain dataset unavailable.", ScopeKind.Scoped);
                if (rows.Count == 0) return ExecutiveTrend.DataUnavailable("Revenue (Earned) (latest 1 / 3 periods)", "No projects in current scope.", ScopeKind.Scoped);
                // D56 (Codex 20 Dec): a failed series read is unavailable; two zeros from a failure are never "aligned".
                if (!deltek.RevenueLoaded) return ExecutiveTrend.DataUnavailable("Revenue (Earned) (latest 1 / 3 periods)", "The PRSummaryMain read from Deltek failed, so this trend is not shown. Try Refresh.", ScopeKind.Scoped);
                var gap30 = deltek.Revenue30 - deltek.Billed30;
                var gap90 = deltek.Revenue90 - deltek.Billed90;
                var isAligned = Math.Abs(gap30) <= AnalyticsThresholds.RoundingDollarFloor && Math.Abs(gap90) <= AnalyticsThresholds.RoundingDollarFloor;
                var v = string.Format(
                    CultureInfo.CurrentCulture,
                    "Latest period: Earned {0:C0} / Invoiced {1:C0} | Last 3 periods: Earned {2:C0} / Invoiced {3:C0}",
                    deltek.Revenue30,
                    deltek.Billed30,
                    deltek.Revenue90,
                    deltek.Billed90) + RealtimeSegment("Real-time invoiced");
                var payerRows = PayerRowsByProject(useRevenueAsAmount: true);
                var topGap = payerRows
                    .Select(r => new { r.PayerName, Gap = (r.RevenueAmount ?? 0) - (r.BilledAmount ?? 0) })
                    .OrderByDescending(x => x.Gap)
                    .FirstOrDefault();
                // D62 (Codex 20 Dec): the windows are periods, not days ("30d / 90d" described the latest 1 and 3 periods).
                var status = isAligned
                    ? "Unbilled gap is ~0 in both windows (earned and invoiced are aligned)."
                    : (topGap != null && topGap.Gap > AnalyticsThresholds.RoundingDollarFloor)
                        ? string.Format(
                            CultureInfo.CurrentCulture,
                            "Unbilled gap: latest period {0:C0} | last 3 periods {1:C0}  •  Top unbilled project: {2} ({3:C0})",
                            gap30,
                            gap90,
                            topGap.PayerName,
                            topGap.Gap)
                        : string.Format(CultureInfo.CurrentCulture, "Unbilled gap: latest period {0:C0} | last 3 periods {1:C0}", gap30, gap90);
                if (!deltek.RevenuePayerRowsLoaded) status += BreakdownFailedText(deltek);
                // C3-N2 (row 10464): the rows' AR column comes from the AR read; a failed one is said, not shown as $0 AR.
                if (!deltek.ArLoaded) status += " " + ArReadFailed + ", so the rows' AR column is not filled.";
                return new ExecutiveTrend("Revenue (Earned) (latest 1 / 3 periods)", v, status, deltek.RevenueSeries, payerRows, Scope: ScopeKind.Scoped, IsAligned: isAligned);
            }, "Deltek/ODBC PRSummaryMain"));

            trends.Add(SafeTrend("Billings (Invoiced) (latest 1 / 3 periods)", () =>
            {
                if (deltek == null) return ExecutiveTrend.DataUnavailable("Billings (Invoiced) (latest 1 / 3 periods)", "Deltek PRSummaryMain dataset unavailable.", ScopeKind.Scoped);
                if (rows.Count == 0) return ExecutiveTrend.DataUnavailable("Billings (Invoiced) (latest 1 / 3 periods)", "No projects in current scope.", ScopeKind.Scoped);
                // D56 (Codex 20 Dec): a failed series read is unavailable, not $0 invoiced.
                if (!deltek.RevenueLoaded) return ExecutiveTrend.DataUnavailable("Billings (Invoiced) (latest 1 / 3 periods)", "The PRSummaryMain read from Deltek failed, so this trend is not shown. Try Refresh.", ScopeKind.Scoped);
                var v = string.Format(
                    CultureInfo.CurrentCulture,
                    "Latest period: Invoiced {0:C0} | Last 3 periods: Invoiced {1:C0}",
                    deltek.Billed30,
                    deltek.Billed90) + RealtimeSegment("Real-time");
                var amountsRead = BreakdownAmountsRead(deltek);
                var payerRows = PayerRowsByProject(useRevenueAsAmount: false, withArOnly: amountsRead);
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
                var exposureText = !deltek.ArLoaded
                    ? ArReadFailed + ", so collection exposure is not shown. Try Refresh."
                    : deltek.Billed90 > AnalyticsThresholds.RoundingDollarFloor
                    ? string.Format(CultureInfo.CurrentCulture, "Collection exposure: AR / last-3-period billing {0:P1}", deltek.ArScopedOutstanding / deltek.Billed90)
                    : string.Format(CultureInfo.CurrentCulture, "Collection exposure: not measurable (no positive billing in the last 3 periods; open AR {0:C0})", deltek.ArScopedOutstanding);
                var topExposure = payerRows
                    .Where(_ => deltek.ArLoaded)
                    .Where(r => r.BilledAmount > AnalyticsThresholds.RoundingDollarFloor)
                    .Select(r => new { r.PayerName, Ratio = (r.ArOutstandingAmount ?? 0) / r.BilledAmount!.Value, r.ArOutstandingAmount })
                    .OrderByDescending(x => x.Ratio)
                    .ThenByDescending(x => x.ArOutstandingAmount)
                    .FirstOrDefault();
                var status = topExposure == null
                    ? exposureText
                    : string.Format(
                        CultureInfo.CurrentCulture,
                        "{0}  •  Top collection risk: {1} ({2:P1}, AR {3:C0})",
                        exposureText,
                        topExposure.PayerName,
                        topExposure.Ratio,
                        topExposure.ArOutstandingAmount);
                if (arNoBilling.Count > 0)
                    status += string.Format(CultureInfo.CurrentCulture, "  •  {0:N0} project(s) with open AR ({1:C0}) and no positive billing in the last 3 periods", arNoBilling.Count, arNoBilling.Sum(a => a.Amount));
                if (!deltek.RevenuePayerRowsLoaded) status += BreakdownFailedText(deltek);
                return new ExecutiveTrend("Billings (Invoiced) (latest 1 / 3 periods)", v, status, deltek.BilledSeries, payerRows, Scope: ScopeKind.Scoped);
            }, "Deltek/ODBC PRSummaryMain"));
            trends.Add(SafeTrend("AR Outstanding (Recent Months)", () =>
            {
                if (deltek == null) return ExecutiveTrend.DataUnavailable("AR Outstanding (Recent Months)", "Deltek PRSummaryMain dataset unavailable.", ScopeKind.Scoped);
                // D62 (Codex 20 Dec): an empty scope has no AR series; it used to chart $0.
                if (rows.Count == 0) return ExecutiveTrend.DataUnavailable("AR Outstanding (Recent Months)", "No projects in current scope.", ScopeKind.Scoped);
                if (!deltek.RevenueLoaded) return ExecutiveTrend.DataUnavailable("AR Outstanding (Recent Months)", "The PRSummaryMain read from Deltek failed, so this trend is not shown. Try Refresh.", ScopeKind.Scoped);
                var latest = (deltek.ArSeries == null || deltek.ArSeries.Length == 0) ? 0.0 : deltek.ArSeries[deltek.ArSeries.Length - 1];
                var revenueByWbs = deltek.RevenuePayerRows.ToDictionary(
                    x => (x.Wbs1 ?? string.Empty).Trim(),
                    x => x.Amount,
                    StringComparer.OrdinalIgnoreCase);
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
                        revenueByWbs.TryGetValue(key, out var revenue);
                        billedByWbs.TryGetValue(key, out var billed);
                        return new TrendPayerRow(
                            Wbs1: r.Wbs1 ?? string.Empty,
                            ProjectName: proj?.Name ?? string.Empty,
                            Pm: proj?.Pm ?? string.Empty,
                            PayerName: r.PayerName,
                            Amount: r.Amount,
                            RevenueAmount: amountsRead ? revenue : null,
                            BilledAmount: amountsRead ? billed : null,
                            ArOutstandingAmount: r.Amount);
                    })
                    .OrderByDescending(r => r.Amount)
                    .ThenBy(r => r.PayerName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var topAr = payerRows.Take(3).Select(r => $"{r.PayerName} ({r.ArOutstandingAmount:C0})").ToList();
                var asOf = string.IsNullOrWhiteSpace(deltek.SeriesLatestPeriod)
                    ? "Period-end AR from PRSummaryMain."
                    : $"Balance at end of {PrSummaryPeriod.Label(deltek.SeriesLatestPeriod)}, the last closed month.";
                // D63 (Codex 20 Dec): the chart is the period-end balance; the rows are open AR TODAY. Say both.
                asOf += string.Format(CultureInfo.CurrentCulture, " The project rows are open AR as of today ({0:d}), not at that period end.", now.Date);
                var status = topAr.Count == 0
                    ? asOf
                    : asOf + " Top AR projects (today): " + string.Join("; ", topAr);
                // C3-N3 (row 10464): the rows and "Top AR projects" come from the AR read; a failed one is said, not an empty list.
                if (!deltek.ArLoaded) status += " " + ArReadFailed + ", so the project rows are not listed.";
                // C3-N4 (row 10464): the rows' earned / invoiced columns come from the per-project breakdown; say when it failed.
                if (!deltek.RevenuePayerRowsLoaded) status += amountsRead
                    ? BreakdownFailedText(deltek)
                    : " The per-project breakdown could not be read, so the rows' earned and invoiced columns are not filled.";
                return new ExecutiveTrend("AR Outstanding (Recent Months)", latest.ToString("C0"), status, deltek.ArSeries, payerRows, Scope: ScopeKind.Scoped);
            }, "Deltek/ODBC PRSummaryMain"));

            trends.Add(SafeTrend("Delivery Risk (Critical Count)", () =>
            {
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
                    string.Format(CultureInfo.CurrentCulture,
                        "Chart: the last recorded count of each week, latest {0:d} ({1:N0}). Rows: the {2:N0} project(s) critical as of this refresh.",
                        trend[^1].SnapshotDate, latest, criticalRows.Count),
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
                .Where(r => Math.Abs(r.Aged61To90 + r.Aged90Plus) > AnalyticsThresholds.RoundingDollarFloor)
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
                    HasUnpostedBilling: u.HasUnpostedBilling))
                .ToList();

            var alertFxRate = snap?.UsdToCadRate ?? 1.36;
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
                        ProjectDrilldownRows: overBudgetProjects);
                }

                if (t.IndexOf("Backlog", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return new ExecutiveAlert(
                        t,
                        message,
                        BacklogRows: backlogRows);
                }

                if (t.IndexOf("Burn", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Billing Lagging", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return new ExecutiveAlert(
                        t,
                        message,
                        BudgetBurnRows: laggingBurnRows);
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
                    list.Add(CreateAlert("Projects Over Budget", "No projects currently over engineering budget."));
                }
                else
                {
                    var top = over.Take(3).Select(u => $"{u.Wbs1} {u.ProjectName} ({u.RemainingEngHours:N1} hrs)").ToList();
                    list.Add(CreateAlert(
                        "Projects Over Budget",
                        $"{over.Count:N0} projects over engineering budget. Top: {string.Join("; ", top)}"));
                }
            }

            // Backlog declining - requires history not currently available.
            list.Add(CreateAlert(
                "Backlog Declining",
                "Not currently sourced (no historical backlog series is loaded today)."));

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
        IReadOnlyList<KpiWipUnbilledRow>? WipUnbilledRows = null,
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
        ScopeKind Scope = ScopeKind.None,
        bool IsAligned = false)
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
        IReadOnlyList<KpiBudgetBurnRow>? BudgetBurnRows = null);

    public sealed record KpiProjectDrilldownRow(
        string Wbs1,
        string ProjectName,
        string Pm,
        double OverByHours,
        double PercentEngUsed,
        double PercentBilled,
        double PercentBilledWithUnposted,
        bool HasUnpostedBilling);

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

    public sealed record KpiWipUnbilledRow(
        string Wbs1,
        string ProjectName,
        string Pm,
        double Earned,
        double Overbilled,
        double Net,
        double NetAsPercentOfFee,
        string Period);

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
        public bool   HasUnpostedBilling => UnpostedFeeBilled > AnalyticsThresholds.RoundingDollarFloor;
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
        public double FeeBilledWithUnposted => FeeBilled + UnpostedFeeBilled;
        public double PercentBilledWithUnposted => Math.Abs(Fee) > AnalyticsThresholds.RoundingDollarFloor ? FeeBilledWithUnposted / Fee : 0;
        public bool   HasUnpostedBilling => UnpostedFeeBilled > AnalyticsThresholds.RoundingDollarFloor;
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
    public sealed record TrendPayerRow(
        string Wbs1,
        string ProjectName,
        string Pm,
        string PayerName,
        double Amount,
        double? RevenueAmount,
        double? BilledAmount,
        double? ArOutstandingAmount);
}
