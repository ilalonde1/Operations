#nullable enable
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
using static Kor.Operations.Data.DataReaderHelpers;
using static Kor.Operations.Core.MathHelpers;
using Kor.Operations.Shared;
using Microsoft.Extensions.DependencyInjection;
using System.Windows;
namespace Kor.Operations.Financials
{
    /// <summary>
    /// D96 / class check C2 (row 10464, round 2): the budget sources the Overview writes into BudgetSource, named once,
    /// so the Budget Src tooltip, the KPI Dictionary and the class check read the same names (the check used to parse
    /// this file's text for them).
    /// </summary>
    public static class BudgetSources
    {
        public const string TargetRate = "Target Rate";
        public const string Formula = "Formula";
        public const string PeersName = "Peers";
        public static string Peers(int count) => $"{PeersName} ({count})";
        public static IReadOnlyList<string> All { get; } = new[] { TargetRate, PeersName, Formula };
        /// <summary>Which fee every one of these methods reads (feeBeforeOverage below); said wherever a text says "fee ÷ target".</summary>
        public const string FeeBasis = "The fee here is the fixed fee plus the work billed by the hour, without anything billed past those two.";
    }

    // Labor codes: Kor.Operations.Business/Analytics/LaborCodes.cs (one copy for the app and the analytics services)

    public sealed class FinancialsService
    {
        private readonly object _cacheLock = new();
        private FinancialsSnapshot? _cache;
        private readonly DeltekOdbcOptions _odbcOptions;
        private readonly FinancialsOptions _financialsOptions;
        private readonly ActiveCollectionsInvoiceProvider? _activeCollectionsProvider;
        private readonly VpOdbcDsnFactory _deltekFactory;

        public FinancialsService(DeltekOdbcOptions odbcOptions, FinancialsOptions financialsOptions)
            : this(odbcOptions, financialsOptions, activeCollectionsProvider: null)
        {
        }

        /// <param name="deltekFactory">D02 (row 2451): the factory DI registers (FinancialsModule); null builds
        /// the same one from <paramref name="odbcOptions"/> through the same function (tests, ad-hoc use).</param>
        public FinancialsService(
            DeltekOdbcOptions odbcOptions,
            FinancialsOptions financialsOptions,
            ActiveCollectionsInvoiceProvider? activeCollectionsProvider,
            VpOdbcDsnFactory? deltekFactory = null)
        {
            _odbcOptions = odbcOptions ?? throw new ArgumentNullException(nameof(odbcOptions));
            _deltekFactory = deltekFactory ?? Kor.Operations.FinancialsModule.DeltekFactory(odbcOptions);
            _financialsOptions = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));
            // Phase 12-5b: optional. When wired, the Clients-view rollups split
            // Outstanding into Regular vs InCollections; otherwise the new
            // fields stay at zero and the legacy total carries through.
            _activeCollectionsProvider = activeCollectionsProvider;
        }

        /// <summary>The Deltek ODBC connection factory and catalog every read in this service uses: the
        /// registered factory (D02), not a second one built here.</summary>
        private (VpOdbcDsnFactory Factory, string Catalog) Deltek()
            => (_deltekFactory, DeltekCatalogValidator.ResolveCatalog(_odbcOptions.Catalog));

        // USD→CAD rate used to roll USA-org rows into firmwide CAD-equivalent KPIs.
        // ONE read of the US dollar rule per snapshot load (FxRates; row 10572), taken at the top of LoadSnapshotAsync. A job's fee,
        // totals to date, receivables and backlog are positions as of today and convert at the rate of today's year
        // (UsdToCadRate); billing by month converts each month at its own year's rate (LoadFx).
        private FxRates? _loadFx;
        private FxRates LoadFx => _loadFx ??= FxRates.Load(_financialsOptions);
        private double UsdToCadRate => LoadFx.PositionRate();

        private bool? _cacheWatchlistOnly;
        private bool? _cacheTargetMode;
        // B1/B5 (row 10464): the rates the cached budgets were built with; a snapshot at other rates is never reused.
        private (double Eng, double Draft, double Target, bool TargetMode)? _cacheRates;

        /// <summary>The budget rates and method a read made now would use (the shared options).</summary>
        internal (double Eng, double Draft, double Target, bool TargetMode) BudgetRates
            => (_odbcOptions.EngRate, _odbcOptions.DraftRate, _odbcOptions.TargetBillingRate, _odbcOptions.UseTargetRateBudget);

        /// <summary>The shared options: Recalculate in the Financials window says on them when the rates are settled.</summary>
        internal DeltekOdbcOptions RateOptions => _odbcOptions;

        /// <summary>D04 (Codex 20 Dec): a cached snapshot is reused for this long, then read again from Deltek.</summary>
        internal static readonly TimeSpan CacheLifetime = TimeSpan.FromMinutes(15);

        /// <summary>Test seam (third review, package 3, class K2): stands in for the Deltek read of one snapshot, so a test can
        /// hold one load open while a second runs. Null in the app.</summary>
        internal Func<bool, (double Eng, double Draft, double Target, bool TargetMode), CancellationToken, Task<FinancialsSnapshot>>? LoadForTests;

        /// <summary>D04 (third review, 23 Dec): every read gets a number, and only the newest one started is kept for reuse. Two
        /// reads that overlapped used to leave whichever ended last, so an older read could replace a newer one.</summary>
        private int _loadNumber;
        private int _cacheLoadNumber;

        /// <summary>D04 (third review): a kept snapshot is reused only while it is fresh AND was read today. It was reused for
        /// fifteen minutes across midnight, with yesterday's ages and yesterday's cut at "today".</summary>
        internal static bool CanReuse(DateTimeOffset refreshedAt, DateTimeOffset now)
            => now - refreshedAt < CacheLifetime && refreshedAt.LocalDateTime.Date == now.LocalDateTime.Date;

        /// <param name="rates">Row 2-4 (third review): the budget rates and method to build with, when the caller holds rates that are
        /// not in the shared options yet (Recalculate, before its load has answered). Null = the shared options.</param>
        public async Task<FinancialsSnapshot> GetSnapshotAsync(bool forceRefresh, CancellationToken ct, bool watchlistOnly = true,
            (double Eng, double Draft, double Target, bool TargetMode)? rates = null)
        {
            var use = rates ?? BudgetRates;
            int number;
            lock (_cacheLock)
            {
                // The cache is reused only for the same scope, budget method and rates, and only while it is fresh and of today (D04).
                if (!forceRefresh && _cache != null && _cacheWatchlistOnly == watchlistOnly
                    && _cacheTargetMode == use.TargetMode
                    && _cacheRates == use
                    && CanReuse(_cache.RefreshedAt, DateTimeOffset.Now))
                    return _cache;
                number = ++_loadNumber;
            }

            ct.ThrowIfCancellationRequested();
            var version = _odbcOptions.RatesVersion;
            var snap = await (LoadForTests is { } held ? held(watchlistOnly, use, ct) : LoadSnapshotAsync(ct, watchlistOnly, use)).ConfigureAwait(false);
            lock (_cacheLock)
            {
                // D04: a read that a later one has already replaced gives its caller its answer and leaves the cache alone.
                if (number > _cacheLoadNumber)
                {
                    _cacheLoadNumber = number;
                    _cache = snap;
                    _cacheWatchlistOnly = watchlistOnly;
                    _cacheTargetMode = use.TargetMode;
                    // Rates handed in are the ones the rows were built with. Rates taken from the options that changed during the
                    // read (put back or not) are not known to be: not reusable.
                    _cacheRates = rates is not null || version == _odbcOptions.RatesVersion ? use : null;
                }
            }
            return snap;
        }

        public async Task<DateTime?> GetMaxPostedPeriodAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();

            var (factory, catalog) = Deltek();

            return await Task.Run(() => LoadMaxPostedPeriodSync(factory, catalog, ct), ct).ConfigureAwait(false);
        }

        /// <summary>
        /// PM Tools spec R2/R4 (docs/KOR-PMTools-Redesign-Spec-2026-11-26.md): each project's
        /// next deadline, read from Deltek's Projects_Deadlines grid (the same table the Monday
        /// "Weekly Project Deadlines" email reads). Next = the earliest row dated today or later
        /// that is not marked completed, across all of the project's WBS2/WBS3 rows. Keyed on WBS1.
        /// The same read also counts, per project, the deliverables dated in the past
        /// <see cref="PastNotCompletedLookbackDays"/> days that were never marked completed (row 2442).
        /// </summary>
        public async Task<ProjectDeadlines> GetDeadlinesAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();

            var (factory, catalog) = Deltek();

            return await Task.Run(() => LoadDeadlinesSync(factory, catalog, DateTime.Today, ct), ct).ConfigureAwait(false);
        }

        /// <summary>Row 2442: how far back a dated, never-completed deliverable still counts. Read 27 Nov
        /// for the 62 jobs prioritised in that day's meeting: 74 such rows, 31 of them more than a year old
        /// (21 at 1-2 years, 10 older, back to Jan 2023); 5 jobs were flagged only by those old rows.</summary>
        internal const int PastNotCompletedLookbackDays = 365;

        private static ProjectDeadlines LoadDeadlinesSync(
            VpOdbcDsnFactory factory, string catalog, DateTime today, CancellationToken ct)
        {
            var rows = new List<ProjectDeadline>();
            using var cn = factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (deadlines).", ex); }

            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = $@"
SELECT d.WBS1, d.CustDateExpected, d.CustIssue, d.CustRemarks
FROM [{catalog}].dbo.Projects_Deadlines d
WHERE d.CustDateExpected >= ?
  AND d.CustDateCompleted IS NULL";
            var p = cmd.CreateParameter();
            p.Value = today.Date.AddDays(-PastNotCompletedLookbackDays);
            cmd.Parameters.Add(p);

            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                if (r.IsDBNull(0) || r.IsDBNull(1)) continue;
                rows.Add(new ProjectDeadline(
                    r.GetString(0).Trim(),
                    r.GetDateTime(1),
                    r.IsDBNull(2) ? "" : r.GetString(2).Trim(),
                    r.IsDBNull(3) ? "" : r.GetString(3).Trim()));
            }
            return SplitDeadlines(rows, today);
        }

        /// <summary>Row 2442: the open (not completed) rows of one read, split. Dated today or later:
        /// the next deadline per WBS1, picked exactly as before (<see cref="PickNextDeadlines"/>).
        /// Dated before today but inside the look-back: counted per WBS1.</summary>
        internal static ProjectDeadlines SplitDeadlines(IEnumerable<ProjectDeadline> openRows, DateTime today)
        {
            var rows = openRows.Where(d => !string.IsNullOrWhiteSpace(d.Wbs1)).ToList();
            var from = today.Date.AddDays(-PastNotCompletedLookbackDays);
            var past = rows.Where(d => d.Date.Date < today.Date && d.Date.Date >= from)
                           .GroupBy(d => d.Wbs1, StringComparer.OrdinalIgnoreCase)
                           .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            return new ProjectDeadlines(PickNextDeadlines(rows.Where(d => d.Date.Date >= today.Date)), past);
        }

        /// <summary>
        /// PM Tools drafters' pass by person (Ian 27 Nov: "sometime the drafting manager isn't reflected
        /// in Deltek and it's just one of the drafters"). Who booked drafting hours (labour code 20) to
        /// each project in the last <paramref name="days"/> days, most hours first, as "First Last".
        /// Read 27 Nov: 27 hot-list jobs, 7 drafters in 28 days; 8 of those jobs have no drafting manager.
        /// The dates are <see cref="RecentDraftersWindow"/>'s.
        /// </summary>
        public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetRecentDraftersAsync(int days, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var (factory, catalog) = Deltek();
            var (since, endBefore) = RecentDraftersWindow(DateTime.Today, days);

            return await Task.Run<IReadOnlyDictionary<string, IReadOnlyList<string>>>(() =>
            {
                var rows = new List<(string Wbs1, string Name, double Hrs)>();
                using var cn = factory.Create();
                try { cn.Open(); }
                catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (recent drafters).", ex); }
                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = SqlTimeouts.Batch;
                cmd.CommandText = $@"
SELECT t.WBS1, t.Employee, em.FirstName, em.LastName,
       SUM(COALESCE(t.RegHrs,0) + COALESCE(t.OvtHrs,0) + COALESCE(t.SpecialOvtHrs,0)) AS Hrs
FROM [{catalog}].dbo.tkDetail t
LEFT JOIN [{catalog}].dbo.EMMain em ON em.Employee = t.Employee
WHERE t.LaborCode = {LaborCodes.Drafting}
  AND t.TransDate >= ?
  AND t.TransDate < ?
  AND COALESCE(t.LineItemApprovalStatus,'') <> 'R'
GROUP BY t.WBS1, t.Employee, em.FirstName, em.LastName";
                foreach (var date in new[] { since, endBefore })
                {
                    var p = cmd.CreateParameter();
                    p.Value = date;
                    cmd.Parameters.Add(p);
                }
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    var wbs1 = GetTrimmed(r, 0);
                    var name = BuildPmDisplay(GetTrimmed(r, 1), GetTrimmed(r, 2), GetTrimmed(r, 3));
                    if (wbs1.Length > 0 && name.Length > 0) rows.Add((wbs1, name, GetDouble(r, 4)));
                }
                return GroupDrafters(rows);
            }, ct).ConfigureAwait(false);
        }

        /// <summary>Round 1, 22: name, PM and drafting manager of the jobs asked for, whatever their status or hot-list flag
        /// (the project rows hold only the scope on screen), as the project rows word them. A number Deltek does not hold is
        /// left out.</summary>
        internal async Task<IReadOnlyDictionary<string, Kor.Operations.PMTools.JobNames>> GetJobNamesAsync(IReadOnlyList<string> wbs1s, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var (factory, catalog) = Deltek();
            return await Task.Run<IReadOnlyDictionary<string, Kor.Operations.PMTools.JobNames>>(() => LoadJobNamesSync(factory, catalog, wbs1s.ToList(), ct), ct).ConfigureAwait(false);
        }

        /// <summary>
        /// Row 10572, part 10 (Ian 22 Dec: both the total across years and the split by year, and they tie): the US dollars of
        /// the billed to date of <paramref name="wbs1s"/>, by the year invoiced, each at its own year's rate, with the
        /// closing line that ties them to the total shown. Read on demand, for the one job, client or total a reader opens;
        /// never for every grid row. Null when none of the jobs is a US-dollar job with an invoice: no split is shown.
        /// The rates are the snapshot's own read, so the split and the total it opens from rest on one read.
        /// </summary>
        internal async Task<FxYearSplit?> GetBilledSplitByYearAsync(IReadOnlyList<string> wbs1s, CancellationToken ct, FxRates? rates = null)
        {
            ct.ThrowIfCancellationRequested();
            var list = wbs1s.Select(w => (w ?? string.Empty).Trim()).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (list.Count == 0) return null;
            var (factory, catalog) = Deltek();
            // The read the total on screen was converted on, when the caller holds it (a job's row carries its own); else this
            // service's snapshot read. A service that has loaded no snapshot takes a read now (the Billings detail of the tiles).
            var fx = rates ?? LoadFx;
            var byYear = await Task.Run(() => LoadUsaBilledByYearSync(factory, catalog, list, ct), ct).ConfigureAwait(false);
            return FxYearSplit.Build(fx, byYear);
        }

        /// <summary>The split as the text a detail shows: "" when there is none to show (Canadian-dollar jobs), and a plain
        /// sentence when it could not be read. Never throws except on cancel.</summary>
        internal async Task<string> BilledSplitTextAsync(IEnumerable<string> wbs1s, CancellationToken ct, FxRates? rates = null)
        {
            try
            {
                var split = await GetBilledSplitByYearAsync(wbs1s.ToList(), ct, rates).ConfigureAwait(false);
                return split?.ToText() ?? "";
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "The US dollar split by year could not be read.");
                return FxYearSplit.Heading + ": could not be read (" + ex.GetType().Name + "). The total shown is not affected.";
            }
        }

        /// <summary>Row 1-5b (third review, 23 Dec): one row of the split by year. An invoice line with no period is in the total the
        /// split opens from (BillingSql.BilledPerWbs1 keeps it), so it is kept here on the "no year" line (FxRates.NoYear) and the years
        /// still add up; it used to be skipped. The year is read by the one period parser: a period that is no month (202513) is on that
        /// line too, at this year's rate as everywhere else, not in the year its number begins with. Null only when there is no amount.</summary>
        internal static (int Year, decimal Usd)? BilledPeriodRow(object? period, object? usd)
            => usd is null or DBNull ? null
             : (period is null or DBNull ? FxRates.NoYear : FxRates.ReadPeriod(Convert.ToInt32(period, CultureInfo.InvariantCulture)).Year, Convert.ToDecimal(usd, CultureInfo.InvariantCulture));

        private static List<(int Year, decimal Usd)> LoadUsaBilledByYearSync(VpOdbcDsnFactory factory, string catalog, List<string> wbs1List, CancellationToken ct)
        {
            var byYear = new List<(int Year, decimal Usd)>();
            using var cn = factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (billed by year).", ex); }
            foreach (var chunk in Chunk(wbs1List, ExecutiveSummaryLoaderSupport.OdbcParameterChunkSize))
            {
                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = SqlTimeouts.Batch;
                cmd.CommandText = BillingSql.UsaBilledPerPeriod(catalog, MakeInListPlaceholders(chunk.Count)) + ";";
                AddInListParameters(cmd, chunk);
                using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    if (BilledPeriodRow(r.IsDBNull(0) ? null : r.GetValue(0), r.IsDBNull(1) ? null : r.GetValue(1)) is { } row) byYear.Add(row);
                }
            }
            return byYear;
        }

        private static Dictionary<string, Kor.Operations.PMTools.JobNames> LoadJobNamesSync(
            VpOdbcDsnFactory factory, string catalog, List<string> wbs1List, CancellationToken ct)
        {
            var names = new Dictionary<string, Kor.Operations.PMTools.JobNames>(StringComparer.OrdinalIgnoreCase);
            using var cn = factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (job names).", ex); }
            foreach (var chunk in Chunk(wbs1List, ExecutiveSummaryLoaderSupport.OdbcParameterChunkSize))
            {
                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = SqlTimeouts.Batch;
                cmd.CommandText = $@"
SELECT pr.WBS1, pr.Name, pr.ProjMgr, em.FirstName, em.LastName, pctf.CustDraftingManager, em2.FirstName, em2.LastName
FROM [{catalog}].dbo.PR pr
LEFT JOIN [{catalog}].dbo.ProjectCustomTabFields pctf
    ON pctf.WBS1 = pr.WBS1
   AND (pctf.WBS2 IS NULL OR LTRIM(RTRIM(pctf.WBS2)) = '')
   AND (pctf.WBS3 IS NULL OR LTRIM(RTRIM(pctf.WBS3)) = '')
LEFT JOIN [{catalog}].dbo.EMMain em ON em.Employee = pr.ProjMgr
LEFT JOIN [{catalog}].dbo.EMMain em2 ON em2.Employee = pctf.CustDraftingManager
WHERE (pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '')
  AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '')
  AND pr.WBS1 IN ({MakeInListPlaceholders(chunk.Count)});";
                AddInListParameters(cmd, chunk);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    names.TryAdd(GetTrimmed(r, 0), new Kor.Operations.PMTools.JobNames(GetTrimmed(r, 1),
                        BuildPmDisplay(GetTrimmed(r, 2), GetTrimmed(r, 3), GetTrimmed(r, 4)),
                        BuildPmDisplay(GetTrimmed(r, 5), GetTrimmed(r, 6), GetTrimmed(r, 7))));
                }
            }
            return names;
        }

        /// <summary>
        /// The dates of the drafters' pass: the <paramref name="days"/> dates ending <paramref name="today"/> (the PC's date, the
        /// one clock), as [From, EndBefore). Live comparison, 22 Dec 2026 (row 10574): it read from today less 28 days with no end,
        /// so 29 dates and any timesheet line dated ahead: 77 drafters against Deltek's 66.
        /// </summary>
        internal static (DateTime From, DateTime EndBefore) RecentDraftersWindow(DateTime today, int days)
            => (today.Date.AddDays(1 - Math.Max(1, days)), today.Date.AddDays(1));

        /// <summary>WBS1 -> drafters with hours, most hours first.</summary>
        internal static IReadOnlyDictionary<string, IReadOnlyList<string>> GroupDrafters(IEnumerable<(string Wbs1, string Name, double Hrs)> rows)
            => rows.Where(x => x.Hrs > 0)
                   .GroupBy(x => x.Wbs1, StringComparer.OrdinalIgnoreCase)
                   .ToDictionary(g => g.Key,
                                 g => (IReadOnlyList<string>)g.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                                                             .OrderByDescending(n => n.Sum(x => x.Hrs))
                                                             .Select(n => n.Key).ToList(),
                                 StringComparer.OrdinalIgnoreCase);

        /// <summary>Earliest deadline per WBS1 (ties: first by issue name, so the pick is stable).</summary>
        internal static IReadOnlyDictionary<string, ProjectDeadline> PickNextDeadlines(IEnumerable<ProjectDeadline> rows)
            => rows
                .Where(d => !string.IsNullOrWhiteSpace(d.Wbs1))
                .GroupBy(d => d.Wbs1, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    g => g.Key,
                    g => g.OrderBy(d => d.Date).ThenBy(d => d.Issue, StringComparer.OrdinalIgnoreCase).First(),
                    StringComparer.OrdinalIgnoreCase);

        private async Task<FinancialsSnapshot> LoadSnapshotAsync(CancellationToken ct, bool watchlistOnly = true,
            (double Eng, double Draft, double Target, bool TargetMode)? budgetRates = null)
        {
            // Off the calling thread: the caller is a window (code review 22 Dec, O2: no SQL read on the UI thread).
            // Row 2-2 (third review, 23 Dec): the rates of THIS load are held in locals and handed down. They were read back from
            // the field at every use, so two loads that overlapped could each take the other's read part-way through. The field is
            // still set: a split by year opened with no rates of its own falls back to the last load's read (row 10650, step 3).
            var fx = _loadFx = await FxRates.LoadOffThreadAsync(_financialsOptions, ct);
            var usdToCad = fx.PositionRate();
            // Row 2-4 (third review): the budget rates of this load, held once; the shared options can change while it runs.
            var rates = budgetRates ?? BudgetRates;
            // D04 (Codex 20 Dec): "Last refreshed" is when the load FINISHED (read at each return below), not when it started.

            var (factory, catalog) = Deltek();
            var overheadRate = FinancialsOverheadRate.ParseOrDefault(_financialsOptions.PnLOverheadRate);

            // Phase 12-5b: kick off the active-collections-case lookup in
            // parallel with the Deltek loads. Best-effort: any failure
            // (provider unconfigured, MCP unreachable, slow ODBC for the
            // invoice-level pass) degrades the Clients view to the legacy
            // single Outstanding column without blocking anything else.
            // D12 (Codex 20 Dec): the lookup's status is carried to the Clients view. A failed or unconfigured lookup
            // is "unknown" (null split); no active cases is a known zero (empty split). They used to look the same.
            var inCollectionsTask = Task.Run<(Dictionary<string, Dictionary<string, (double Total, double Aged90Plus)>>? Split, string? UnknownReason)>(async () =>
            {
                // D12 (row 10464, round 2): the one lookup rule the Executive Summary uses too (missing / null /
                // failed provider -> unknown with its reason; an empty set is a known zero).
                var (activeSet, unknownReason) = await ExecutiveSummaryService.CollectionsSplitAsync(_activeCollectionsProvider, ct).ConfigureAwait(false);
                if (activeSet is null)
                {
                    return (null, unknownReason);
                }

                if (activeSet.Count == 0)
                {
                    return (new Dictionary<string, Dictionary<string, (double Total, double Aged90Plus)>>(StringComparer.OrdinalIgnoreCase), null);
                }

                try
                {
                    return (LoadInCollectionsByWbs1AndClientSync(factory, catalog, DateTime.Today, usdToCad, activeSet, ct), null);
                }
                catch (Exception ex)
                {
                    Serilog.Log.ForContext<FinancialsService>().Warning(ex, "In-collections AR rollup failed; Clients view will not show split.");
                    return (null, "the invoices on collections cases could not be read from Deltek");
                }
            }, ct);

            // Round 2, accountant (A5, A6, A10): when each job was invoiced and last worked on, and who logged production time lately.
            var activityTask = Task.Run(() => JobActivitySet.Load(factory, catalog, DateTime.Today, ct), ct);

            // 1) Base project list + peer dataset — run in parallel (peer doesn't need wbs1List)
            var tBase = Task.Run(() => LoadBaseProjectsSync(factory, catalog, ct, watchlistOnly), ct);
            // D04 (Codex 20 Dec): the peer set is read only when budgets come from similar past jobs. In target-rate
            // mode it is not used, and a failure reading it used to throw away a good Overview.
            var tPeers = rates.TargetMode
                ? Task.FromResult(new List<PeerBudgetEstimator.PeerProject>())
                : Task.Run(() => LoadPeerProjectsSync(factory, catalog, usdToCad, ct), ct);
            await Task.WhenAll(tBase, tPeers).ConfigureAwait(false);
            var projects = tBase.Result;
            var peerDataset = tPeers.Result;

            var wbs1List = projects.Select(p => p.Wbs1).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var usdJobs = projects.Where(p => OrgFx.IsUsaOrg(p.Org)).Select(p => p.Wbs1).ToHashSet(StringComparer.OrdinalIgnoreCase);
#if DEBUG
            var dupWbs1 = projects
                .GroupBy(p => p.Wbs1, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => $"{g.Key} ({g.Count()})")
                .ToList();
            if (dupWbs1.Count > 0)
                System.Diagnostics.Debug.Fail("Financials base query produced duplicate WBS1 rows: " + string.Join(", ", dupWbs1));
#endif
            if (wbs1List.Count == 0)
            {
                // Even with zero active projects, load the lifetime client portfolio and revenue
                // history so those tabs render historical data.
                var emptyInCollections = await inCollectionsTask.ConfigureAwait(false);
                var emptyActivity = await activityTask.ConfigureAwait(false);
                var emptyRollupsTask = Task.Run(() => LoadClientPortfolioSync(factory, catalog, usdToCad, overheadRate, emptyInCollections.Split, ct, emptyActivity), ct);
                var emptyHistoryTask = Task.Run(() => LoadRevenueHistorySync(factory, catalog, fx, ct), ct);
                var emptyMaxPostedTask = Task.Run(() => LoadMaxPostedPeriodSync(factory, catalog, ct), ct);
                await Task.WhenAll(emptyRollupsTask, emptyHistoryTask, emptyMaxPostedTask).ConfigureAwait(false);
                return new FinancialsSnapshot
                {
                    RefreshedAt = DateTimeOffset.Now,
                    Headline = new FinancialsHeadlineKpis(),
                    Rows = new List<FinancialsProjectRow>(),
                    ClientRollups = emptyRollupsTask.Result.Rows,
                    ClientsLeftOut = emptyRollupsTask.Result.LeftOut,
                    RevenueHistory = emptyHistoryTask.Result.Months,
                    RevenueHistoryNote = emptyHistoryTask.Result.Note,
                    MaxPostedPeriod = emptyMaxPostedTask.Result,
                    CollectionsSplitUnknownReason = emptyInCollections.UnknownReason,
                    // Row 2-1 (third review): the clients above were converted at this read, so the snapshot says so. It kept
                    // "no rate is loaded" and the rate note on screen described a rate nothing had used.
                    UsdToCadRate = usdToCad,
                    Fx = fx,
                };
            }

            // 2-10) All independent of each other — run on separate connections in parallel
            var t2  = Task.Run(() => LoadFeeBilledSync(factory, catalog, wbs1List, ct), ct);
            var t2b = Task.Run(() => LoadHourlyRevenueSync(factory, catalog, wbs1List, ct), ct);
            var t2d = Task.Run(() => LoadFeeSplitSync(factory, catalog, wbs1List, ct), ct);
            var t3  = Task.Run(() => LoadHoursByLaborSync(factory, catalog, wbs1List, ct), ct);
            var t3b = Task.Run(() => LoadCostByLaborSync(factory, catalog, wbs1List, ct), ct);
            var t3c = Task.Run(() => LoadEarlierLaborSync(factory, catalog, wbs1List, ct), ct);
            var t5  = Task.Run(() => LoadApSync(factory, catalog, wbs1List, ct), ct);
            var t6  = Task.Run(() => LoadInspectionCountsSync(factory, catalog, wbs1List, ct), ct);
            var t7  = Task.Run(() => LoadClientLookupSync(factory, catalog, wbs1List, ct), ct);
            // Phase 12-5b: t8 depends on inCollectionsTask. We wait inline so
            // LoadClientPortfolioSync gets the completed dictionary; the wait
            // is amortized against the parallel Deltek loads we kicked off
            // alongside it, so net wall-clock impact is minimal.
            var inCollectionsSplit = await inCollectionsTask.ConfigureAwait(false);
            var activity = await activityTask.ConfigureAwait(false);
            var t8  = Task.Run(() => LoadClientPortfolioSync(factory, catalog, usdToCad, overheadRate, inCollectionsSplit.Split, ct, activity), ct);
            var t9  = Task.Run(() => LoadRevenueHistorySync(factory, catalog, fx, ct), ct);
            var t10 = Task.Run(() => LoadMaxPostedPeriodSync(factory, catalog, ct), ct);

            await Task.WhenAll(t2, t2b, t2d, t3, t3b, t3c, t5, t6, t7, t8, t9, t10).ConfigureAwait(false);

            var feeBilledByWbs1    = t2.Result;
            var hourlyRevByWbs1    = t2b.Result;
            var feeSplitByWbs1     = t2d.Result;
            var hrsByWbs1AndLabor  = t3.Result.ByCode;
            var costByWbs1AndLabor = t3b.Result.ByCode;
            var earlierLabor       = t3c.Result;
            var apByWbs1           = t5.Result;
            var inspectionsByWbs1  = t6.Result.Counts;
            var allowanceByWbs1    = t6.Result.Allowances;
            var clientByWbs1       = t7.Result;
            var clientRollups      = t8.Result.Rows;
            var (revenueHistory, revenueHistoryNote) = t9.Result;
            var maxPostedPeriod    = t10.Result;

            // 6) Compute row KPIs and cache delivery confidence (preserves Excel semantics)
            var u1 = rates.Eng;
            var u2 = rates.Draft;
            var u3 = (u1 > 0 && u2 > 0) ? 1.0 / (1.0 / u1 + 1.0 / u2) : 0.0;
            var rows = new List<FinancialsProjectRow>(projects.Count);
            foreach (var p in projects)
            {
                ct.ThrowIfCancellationRequested();

                var (feeBilled, unpostedFeeBilled) = feeBilledByWbs1.TryGetValue(p.Wbs1, out var fb) ? fb : (0.0, 0.0);
                var hourlyRev = hourlyRevByWbs1.TryGetValue(p.Wbs1, out var hr) ? hr : 0.0;
                var feeBeforeOverage = p.Fee + hourlyRev;   // the hours budgets' basis (JobFee)
                var totalFee = JobFee.Total(feeBeforeOverage, feeBilled + unpostedFeeBilled);

                // Checking (30) merged into Engineering — same production category
                var eng     = GetHrs(hrsByWbs1AndLabor, p.Wbs1, LaborCodes.Engineering)
                            + GetHrs(hrsByWbs1AndLabor, p.Wbs1, LaborCodes.Checking);
                var draft   = GetHrs(hrsByWbs1AndLabor, p.Wbs1, LaborCodes.Drafting);
                var insp    = GetHrs(hrsByWbs1AndLabor, p.Wbs1, LaborCodes.Inspection);
                var docPrep = GetHrs(hrsByWbs1AndLabor, p.Wbs1, LaborCodes.DocPrep);
                var gen     = GetHrs(hrsByWbs1AndLabor, p.Wbs1, LaborCodes.General);
                var admin   = GetHrs(hrsByWbs1AndLabor, p.Wbs1, LaborCodes.Admin);
                var nonBill = GetHrs(hrsByWbs1AndLabor, p.Wbs1, LaborCodes.NonBillable);

                var engCost     = GetCost(costByWbs1AndLabor, p.Wbs1, LaborCodes.Engineering)
                                + GetCost(costByWbs1AndLabor, p.Wbs1, LaborCodes.Checking);
                var draftCost   = GetCost(costByWbs1AndLabor, p.Wbs1, LaborCodes.Drafting);
                var inspCost    = GetCost(costByWbs1AndLabor, p.Wbs1, LaborCodes.Inspection);
                var docPrepCost = GetCost(costByWbs1AndLabor, p.Wbs1, LaborCodes.DocPrep);
                var genCost     = GetCost(costByWbs1AndLabor, p.Wbs1, LaborCodes.General);
                var adminCost   = GetCost(costByWbs1AndLabor, p.Wbs1, LaborCodes.Admin);
                var nonBillCost = GetCost(costByWbs1AndLabor, p.Wbs1, LaborCodes.NonBillable);

                // Budget modes:
                //   Target Rate: feeBeforeOverage / TargetRate for ALL projects. Simple, predictable, driven by the Target slider.
                //   Peer-Based:  1) Peer median from similar closed projects  2) Formula fallback.
                var peerCount = 0;
                string budgetSource;
                double engBudget, draftBudget;
                if (rates.TargetMode)
                {
                    // Target Rate mode: formula for everything
                    engBudget = CalcBudget(feeBeforeOverage, p.Org, rates.Eng, u3, rates.Target, usdToCad);
                    draftBudget = CalcBudget(feeBeforeOverage, p.Org, rates.Draft, u3, rates.Target, usdToCad);
                    budgetSource = BudgetSources.TargetRate;
                }
                else
                {
                    // D18 (Ian 21 Dec): peers are compared in CAD (fee + hourly), the pool is read the same way.
                    var totalFeeCad = OrgFx.IsUsaOrg(p.Org) ? feeBeforeOverage * usdToCad : feeBeforeOverage;
                    var (peerEng, peerDraft, pc) = PeerBudgetEstimator.Estimate(totalFeeCad, p.Phase, p.ConstructionType, p.ProjectCategory, peerDataset, p.Wbs1);
                    peerCount = pc;
                    if (pc >= AnalyticsThresholds.MinPeerCount)
                    {
                        engBudget = peerEng;
                        draftBudget = peerDraft;
                        budgetSource = BudgetSources.Peers(pc);
                    }
                    else
                    {
                        engBudget = CalcBudget(feeBeforeOverage, p.Org, rates.Eng, u3, rates.Target, usdToCad);
                        draftBudget = CalcBudget(feeBeforeOverage, p.Org, rates.Draft, u3, rates.Target, usdToCad);
                        budgetSource = BudgetSources.Formula;
                    }
                }

                // FeePerHours denominator: production hours only (eng+draft).
                // This differs from PM Tools BillableRateScore which uses all non-admin labor.
                // Rationale: Fee/Hr measures production efficiency; inspection/docprep are support.
                var feeHoursDen    = eng + draft;
                var billedHoursDen = eng + draft + insp + docPrep + gen + admin + nonBill;

                var row = new FinancialsProjectRow
                {
                    Wbs1          = p.Wbs1,
                    Name          = p.Name,
                    Phase         = p.Phase,
                    Pm            = p.Pm,
                    DraftingManager = p.DraftingManager,
                    BillingManager  = p.BillingManager,
                    ConstructionType = p.ConstructionType,
                    ProjectCategory  = p.ProjectCategory,
                    DraftingType     = p.DraftingType,
                    IsOnHotlist      = p.IsOnHotlist,
                    Org              = p.Org,

                    Gfa              = p.Gfa,
                    Fee              = p.Fee,
                    HourlyRevenue    = hourlyRev,
                    ExtraFee         = feeSplitByWbs1.TryGetValue(p.Wbs1, out var fs) ? fs.ExtraFee : 0.0,
                    EarnedFee        = feeSplitByWbs1.TryGetValue(p.Wbs1, out var fe) ? fe.Earned : 0.0,
                    FeeBilled        = feeBilled,
                    UnpostedFeeBilled = unpostedFeeBilled,
                    Stage            = p.Stage,
                    ChargeType       = p.ChargeType,
                    LastActivity     = activity.Of(p.Wbs1)?.Last,
                    SubconsultantCost = apByWbs1.TryGetValue(p.Wbs1, out var ap) ? ap : 0.0,
                    PercentBilled    = SafeDiv(feeBilled, totalFee),

                    EngHrs    = eng,
                    DraftHrs  = draft,
                    InspHrs   = insp,
                    DocPrepHrs = docPrep,
                    GenHrs    = gen,
                    AdminHrs  = admin,
                    NonBillHrs = nonBill,
                    EngLaborCost     = engCost,
                    DraftLaborCost   = draftCost,
                    InspLaborCost    = inspCost,
                    DocPrepLaborCost = docPrepCost,
                    GenLaborCost     = genCost,
                    AdminLaborCost   = adminCost,
                    NonBillLaborCost = nonBillCost,
                    EarlierLaborCost = earlierLabor.TryGetValue(p.Wbs1, out var el) ? el.Cost : 0.0,
                    EarlierLaborRows = el.Rows,

                    DraftBudget      = draftBudget,
                    EngBudget        = engBudget,
                    DraftPercent     = SafeDiv(draft, draftBudget),
                    EngPercent       = SafeDiv(eng,   engBudget),

                    // Item 1 (21 Dec, waits for Ian's yes): no dollars per hour on a job with labour before 2019 (HistoricalProjectRow.RateRule).
                    FeePerHours    = el.Rows == 0 && feeHoursDen > 0 ? (totalFee / feeHoursDen) : 0.0,
                    BilledPerHours = el.Rows > 0 ? 0.0 : SafeDiv(feeBilled, billedHoursDen),
                    BilledPerHoursWithUnposted = el.Rows > 0 ? 0.0 : SafeDiv(feeBilled + unpostedFeeBilled, billedHoursDen),
                    OverheadRate = overheadRate,
                    UsdToCadRate = usdToCad,
                    TargetBillingRate = rates.Target,   // D87 (third review): the target rate this row was built with, for its detail page
                    Rates = fx,   // the read this row was converted on: its detail window splits by year on the same read
                };
                row.BudgetPeerCount = peerCount;
                row.BudgetSource = budgetSource;
                // Compute delivery confidence once here; row models reuse it (Fix 4)
                row.DeliveryResult = DeliveryConfidenceCalculator.Compute(row);
                if (inspectionsByWbs1.TryGetValue(p.Wbs1, out var inspCounts))
                {
                    row.TotalInspections = inspCounts.Total;
                    row.LastMonthInspections = inspCounts.LastMonth;
                }
                row.InspectionAllowance = AllowanceFor(allowanceByWbs1, p.Wbs1);
                if (clientByWbs1.TryGetValue(p.Wbs1, out var client))
                {
                    row.ClientId = client.ClientId;
                    row.ClientName = client.ClientName;
                }
                rows.Add(row);
            }

            // 8) Compute headline KPIs (match Excel) — USA rows roll into CAD-equivalent.
            var fxRate = usdToCad;
            var headline = FinancialsHeadlineCalculator.Compute(rows, fxRate, activity.ProductionHeadcount);
            return new FinancialsSnapshot
            {
                RefreshedAt = DateTimeOffset.Now,
                Headline = headline,
                Rows = rows,
                ClientRollups = clientRollups,
                ClientsLeftOut = t8.Result.LeftOut,
                RevenueHistory = revenueHistory,
                RevenueHistoryNote = revenueHistoryNote,
                MaxPostedPeriod = maxPostedPeriod,
                CollectionsSplitUnknownReason = inCollectionsSplit.UnknownReason,
                LaborCodeNote = LaborCodeNote(t3.Result, t3b.Result, usdJobs.Contains),
                UsdToCadRate = fxRate,
                Fx = fx,
            };
        }

        // ── Per-query helpers (each opens its own connection for parallel execution) ──

        private static List<ProjectBaseRow> LoadBaseProjectsSync(VpOdbcDsnFactory factory, string catalog, CancellationToken ct, bool watchlistOnly = true)
        {
            var projects = new List<ProjectBaseRow>();
            using var cn = factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed.", ex); }

            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = $@"
SELECT
    pr.WBS1,
    pr.Name,
    pr.Status,
    pr.ProjMgr,
    em.FirstName,
    em.LastName,
    pctf.CustProjectPhase AS Phase,
    pctf.CustActualGFA AS GFA,
    pr.Fee,
    pctf.CustWatchlist,
    pctf.CustDraftingManager,
    em2.FirstName AS DmFirstName,
    em2.LastName AS DmLastName,
    pr.Principal,
    em3.FirstName AS BmFirstName,
    em3.LastName AS BmLastName,
    pctf.CustConstructionType,
    pctf.CustProjectCategory,
    pctf.CustDraftingType,
    pr.Org,
    pr.Stage,
    pr.ChargeType
 FROM [{catalog}].dbo.PR pr
 LEFT JOIN [{catalog}].dbo.ProjectCustomTabFields pctf
     ON pctf.WBS1 = pr.WBS1
    AND (pctf.WBS2 IS NULL OR LTRIM(RTRIM(pctf.WBS2)) = '')
    AND (pctf.WBS3 IS NULL OR LTRIM(RTRIM(pctf.WBS3)) = '')
 LEFT JOIN [{catalog}].dbo.EMMain em
     ON em.Employee = pr.ProjMgr
LEFT JOIN [{catalog}].dbo.EMMain em2
    ON em2.Employee = pctf.CustDraftingManager
LEFT JOIN [{catalog}].dbo.EMMain em3
    ON em3.Employee = pr.Principal
 WHERE
     (pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '')
     AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '')
     AND UPPER(LTRIM(RTRIM(pr.Status))) IN ('A', 'ACTIVE')
     AND pr.WBS1 NOT LIKE '[A-Z]%'
     AND pr.WBS1 NOT LIKE '9[A-Z]%'
     AND pr.WBS1 NOT LIKE '99%'
     {(watchlistOnly ? "AND UPPER(LTRIM(RTRIM(pctf.CustWatchlist))) IN ('Y', 'YES', 'TRUE', '1')" : "")}
 ORDER BY pr.WBS1;";

            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                var wbs1 = GetTrimmed(r, 0);
                if (string.IsNullOrWhiteSpace(wbs1)) continue;
                var pm = BuildPmDisplay(GetTrimmed(r, 3), GetTrimmed(r, 4), GetTrimmed(r, 5));
                var dm = BuildPmDisplay(GetTrimmed(r, 10), GetTrimmed(r, 11), GetTrimmed(r, 12));
                var bm = BuildPmDisplay(GetTrimmed(r, 13), GetTrimmed(r, 14), GetTrimmed(r, 15));
                var watchlistRaw = GetTrimmed(r, 9);
                var isHotlisted = !string.IsNullOrEmpty(watchlistRaw)
                    && (watchlistRaw.Equals("Y", StringComparison.OrdinalIgnoreCase)
                        || watchlistRaw.Equals("YES", StringComparison.OrdinalIgnoreCase)
                        || watchlistRaw.Equals("TRUE", StringComparison.OrdinalIgnoreCase)
                        || watchlistRaw == "1");

                projects.Add(new ProjectBaseRow
                {
                    Wbs1 = wbs1, Name = GetTrimmed(r, 1), Pm = pm, DraftingManager = dm, BillingManager = bm,
                    Phase = GetTrimmed(r, 6), Gfa = GetDouble(r, 7), Fee = GetDouble(r, 8),
                    ConstructionType = GetTrimmed(r, 16), ProjectCategory = GetTrimmed(r, 17), DraftingType = GetTrimmed(r, 18),
                    IsOnHotlist = isHotlisted,
                    Org = GetTrimmed(r, 19),
                    Stage = GetTrimmed(r, 20), ChargeType = GetTrimmed(r, 21),
                });
            }
            return KeepOneRowPerProject(projects);
        }

        /// <summary>
        /// D101 (Codex 20 Dec): one row per project whatever the joins return. Two master or custom-field rows for one
        /// WBS1 used to repeat its fee and hours in every total; the duplicate check ran only in Debug builds. The
        /// first row is kept and the repeat is logged with the job number.
        /// </summary>
        internal static List<ProjectBaseRow> KeepOneRowPerProject(List<ProjectBaseRow> projects)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var kept = new List<ProjectBaseRow>(projects.Count);
            foreach (var p in projects)
            {
                if (seen.Add(p.Wbs1)) kept.Add(p);
                else Serilog.Log.ForContext<FinancialsService>().Warning(
                    "Financials: Deltek returned more than one master row for project {Wbs1}; only the first is counted.", p.Wbs1);
            }
            return kept;
        }

        /// <summary>BILLED to date per job (<see cref="BillingSql"/>): invoices in months Deltek has posted for the job, and
        /// invoices in months it has not. The two add up to every invoice of the job, once.</summary>
        private static Dictionary<string, (double Posted, double Unposted)> LoadFeeBilledSync(
            VpOdbcDsnFactory factory, string catalog, List<string> wbs1List, CancellationToken ct)
        {
            var result = new Dictionary<string, (double Posted, double Unposted)>(StringComparer.OrdinalIgnoreCase);
            using var cn = factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (fee billed).", ex); }
            foreach (var chunk in Chunk(wbs1List, ExecutiveSummaryLoaderSupport.OdbcParameterChunkSize))
            {
                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = SqlTimeouts.Batch;
                cmd.CommandText = BillingSql.BilledPerWbs1(catalog, MakeInListPlaceholders(chunk.Count)) + ";";
                AddInListParameters(cmd, chunk);
                AddInListParameters(cmd, chunk);
                using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    var wbs1 = GetTrimmed(r, 0);
                    if (!string.IsNullOrWhiteSpace(wbs1))
                        result[wbs1] = (GetDouble(r, 1), GetDouble(r, 2));
                }
            }
            return result;
        }

        private static Dictionary<string, double> LoadHourlyRevenueSync(
            VpOdbcDsnFactory factory, string catalog, List<string> wbs1List, CancellationToken ct)
        {
            var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            using var cn = factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (hourly revenue).", ex); }
            foreach (var chunk in Chunk(wbs1List, ExecutiveSummaryLoaderSupport.OdbcParameterChunkSize))
            {
                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = SqlTimeouts.Batch;
                cmd.CommandText = BillingSql.HourlyPerWbs1(catalog, MakeInListPlaceholders(chunk.Count)) + ";";
                AddInListParameters(cmd, chunk);
                using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    var wbs1 = GetTrimmed(r, 0);
                    if (!string.IsNullOrWhiteSpace(wbs1))
                        result[wbs1] = GetDouble(r, 1);
                }
            }
            return result;
        }

        /// <summary>
        /// PM Tools R21/R25 (Jim 13 Mar; rule in docs/KOR-PMTools-Redesign-Spec-2026-11-26-sources/
        /// Deltek-Fee-Split-Findings-2026-11-26.md). KOR's project template puts extras under WBS2
        /// phases starting "X" ("X.1".."X.5", "Extra - phase"), one WBS3 element per extra.
        /// ExtraFee = Fee on the X phase rows + hourly billing on X elements that carry no fee.
        /// Earned = SUM(tkDetail.BillExt), the hours at each person's charge-out rate.
        /// All amounts are in the project's own currency, like Fee.
        /// </summary>
        private static Dictionary<string, (double ExtraFee, double Earned)> LoadFeeSplitSync(
            VpOdbcDsnFactory factory, string catalog, List<string> wbs1List, CancellationToken ct)
        {
            var result = new Dictionary<string, (double ExtraFee, double Earned)>(StringComparer.OrdinalIgnoreCase);
            using var cn = factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (fee split).", ex); }
            foreach (var chunk in Chunk(wbs1List, ExecutiveSummaryLoaderSupport.OdbcParameterChunkSize))
            {
                var inList = MakeInListPlaceholders(chunk.Count);
                using (var cmd = cn.CreateCommand())
                {
                    cmd.CommandTimeout = SqlTimeouts.Batch;
                    cmd.CommandText = $@"
SELECT x.WBS1, SUM(x.Amt) FROM (
    SELECT pr.WBS1, COALESCE(pr.Fee, 0) AS Amt
    FROM [{catalog}].dbo.PR pr
    WHERE pr.WBS1 IN ({inList})
      AND LTRIM(pr.WBS2) LIKE 'X%'
      AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '')
    UNION ALL
    {BillingSql.HourlyExtraLines(catalog, inList)}
) x
GROUP BY x.WBS1;";
                    AddInListParameters(cmd, chunk);
                    AddInListParameters(cmd, chunk);
                    using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel */ } });
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        ct.ThrowIfCancellationRequested();
                        var wbs1 = GetTrimmed(r, 0);
                        if (string.IsNullOrWhiteSpace(wbs1)) continue;
                        var cur = result.TryGetValue(wbs1, out var c) ? c : (0.0, 0.0);
                        result[wbs1] = (GetDouble(r, 1), cur.Item2);
                    }
                }
                using (var cmd = cn.CreateCommand())
                {
                    cmd.CommandTimeout = SqlTimeouts.Batch;
                    cmd.CommandText = $@"
SELECT WBS1, SUM(COALESCE(BillExt, 0))
FROM [{catalog}].dbo.tkDetail
WHERE WBS1 IN ({inList})
  AND COALESCE(LineItemApprovalStatus,'') <> 'R'
  AND {JobCostSql.NotAfterToday(DateTime.Today)}
GROUP BY WBS1;";
                    AddInListParameters(cmd, chunk);
                    using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel */ } });
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        ct.ThrowIfCancellationRequested();
                        var wbs1 = GetTrimmed(r, 0);
                        if (string.IsNullOrWhiteSpace(wbs1)) continue;
                        var cur = result.TryGetValue(wbs1, out var c) ? c : (0.0, 0.0);
                        result[wbs1] = (cur.Item1, GetDouble(r, 1));
                    }
                }
            }
            return result;
        }

        private static LaborByCode LoadHoursByLaborSync(
            VpOdbcDsnFactory factory, string catalog, List<string> wbs1List, CancellationToken ct)
        {
            var result = new LaborByCode();
            using var cn = factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (hours by labor).", ex); }
            foreach (var chunk in Chunk(wbs1List, ExecutiveSummaryLoaderSupport.OdbcParameterChunkSize))
            {
                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = SqlTimeouts.Batch;
                cmd.CommandText = $@"
SELECT WBS1, LaborCode, SUM(COALESCE(RegHrs,0) + COALESCE(OvtHrs,0) + COALESCE(SpecialOvtHrs,0)) AS Hrs
FROM [{catalog}].dbo.tkDetail
WHERE WBS1 IN ({MakeInListPlaceholders(chunk.Count)})
  AND COALESCE(LineItemApprovalStatus,'') <> 'R'
  AND {JobCostSql.NotAfterToday(DateTime.Today)}
GROUP BY WBS1, LaborCode;";
                AddInListParameters(cmd, chunk);
                using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    var wbs1 = GetTrimmed(r, 0);
                    if (string.IsNullOrWhiteSpace(wbs1)) continue;   // cannot happen: the WHERE names the jobs
                    result.Add(wbs1, r.IsDBNull(1) ? null : r.GetValue(1), GetDouble(r, 2));
                }
            }
            return result;
        }

        private static LaborByCode LoadCostByLaborSync(
            VpOdbcDsnFactory factory, string catalog, List<string> wbs1List, CancellationToken ct)
        {
            var result = new LaborByCode();
            using var cn = factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (cost by labor).", ex); }
            foreach (var chunk in Chunk(wbs1List, ExecutiveSummaryLoaderSupport.OdbcParameterChunkSize))
            {
                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = SqlTimeouts.Batch;
                cmd.CommandText = $@"
SELECT WBS1, LaborCode,
       SUM(COALESCE(RegAmt,0) + COALESCE(OvtAmt,0) + COALESCE(SpecialOvtAmt,0)) AS Cost
FROM [{catalog}].dbo.tkDetail
WHERE WBS1 IN ({MakeInListPlaceholders(chunk.Count)})
  AND COALESCE(LineItemApprovalStatus,'') <> 'R'
  AND {JobCostSql.NotAfterToday(DateTime.Today)}
GROUP BY WBS1, LaborCode;";
                AddInListParameters(cmd, chunk);
                using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    var wbs1 = GetTrimmed(r, 0);
                    if (string.IsNullOrWhiteSpace(wbs1)) continue;   // cannot happen: the WHERE names the jobs
                    result.Add(wbs1, r.IsDBNull(1) ? null : r.GetValue(1), GetDouble(r, 2));
                }
            }
            return result;
        }

        /// <summary>Finding 12: the labour Deltek posted before its timesheets begin, per job (JobCostSql).</summary>
        private static Dictionary<string, (double Cost, int Rows)> LoadEarlierLaborSync(
            VpOdbcDsnFactory factory, string catalog, List<string> wbs1List, CancellationToken ct)
        {
            var result = new Dictionary<string, (double Cost, int Rows)>(StringComparer.OrdinalIgnoreCase);
            using var cn = factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (labour before 2019).", ex); }
            foreach (var chunk in Chunk(wbs1List, ExecutiveSummaryLoaderSupport.OdbcParameterChunkSize))
            {
                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = SqlTimeouts.Batch;
                cmd.CommandText = JobCostSql.LaborBeforeTimesheetsPerWbs1(catalog, MakeInListPlaceholders(chunk.Count));
                AddInListParameters(cmd, chunk);
                using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    result[GetTrimmed(r, 0)] = (GetDouble(r, 1), (int)GetDouble(r, 2));
                }
            }
            return result;
        }

        private static Dictionary<string, double> LoadApSync(
            VpOdbcDsnFactory factory, string catalog, List<string> wbs1List, CancellationToken ct)
        {
            var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            using var cn = factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (supplier costs).", ex); }
            foreach (var chunk in Chunk(wbs1List, ExecutiveSummaryLoaderSupport.OdbcParameterChunkSize))
            {
                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = SqlTimeouts.Batch;
                cmd.CommandText = $@"
{JobCostSql.SuppliersPerWbs1(catalog, MakeInListPlaceholders(chunk.Count))};";
                foreach (var _ in JobCostSql.Ledgers) AddInListParameters(cmd, chunk);
                using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    var wbs1 = GetTrimmed(r, 0);
                    if (!string.IsNullOrWhiteSpace(wbs1))
                        result[wbs1] = GetDouble(r, 1);
                }
            }
            return result;
        }

        /// <summary>
        /// Resolves each WBS1 to its client (ClientID + Name) via the AR table.
        /// A project's client is the most recent ClientID found on its invoices.
        /// Projects with no invoices return an empty entry (handled as "(unknown)" in the rollup).
        /// </summary>
        private static Dictionary<string, (string ClientId, string ClientName)> LoadClientLookupSync(
            VpOdbcDsnFactory factory, string catalog, List<string> wbs1List, CancellationToken ct)
        {
            var result = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
            using var cn = factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (clients).", ex); }
            foreach (var chunk in Chunk(wbs1List, ExecutiveSummaryLoaderSupport.OdbcParameterChunkSize))
            {
                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = SqlTimeouts.Batch;
                // Resolve each WBS1 to its client. Primary source is the most recent
                // AR.ClientID for that project (live billing reality). Fallback is
                // PR.ClientID — Deltek's project-header client linkage — so projects
                // that have never been invoiced or whose AR rows lack ClientID still
                // attribute correctly. Without the fallback ~2,146 projects with
                // $10.4M of contract fee ended up bucketed as "(unknown)".
                cmd.CommandText = $@"
SELECT pr.WBS1,
       COALESCE(latest.ClientID, NULLIF(LTRIM(RTRIM(pr.ClientID)), '')) AS ClientID,
       COALESCE(cc.Name, '') AS ClientName
FROM [{catalog}].dbo.PR pr
LEFT JOIN (
    SELECT ar.WBS1, ar.ClientID,
           -- Tie-breaker: when both dates are null for multiple AR rows on the
           -- same WBS1, the picked client otherwise depends on storage order.
           -- Adding Invoice DESC keeps the choice deterministic.
           ROW_NUMBER() OVER (PARTITION BY ar.WBS1
                              ORDER BY COALESCE(ar.InvoiceDate, ar.DueDate) DESC,
                                       ar.Invoice DESC) AS rn
    FROM [{catalog}].dbo.AR ar
    WHERE ar.ClientID IS NOT NULL
      AND LTRIM(RTRIM(ar.ClientID)) <> ''
) latest ON latest.WBS1 = pr.WBS1 AND latest.rn = 1
LEFT JOIN [{catalog}].dbo.Clendor cc
    ON cc.ClientID = COALESCE(latest.ClientID, NULLIF(LTRIM(RTRIM(pr.ClientID)), ''))
WHERE pr.WBS1 IN ({MakeInListPlaceholders(chunk.Count)})
  AND (pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '') AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '');";
                AddInListParameters(cmd, chunk);
                using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    var wbs1 = GetTrimmed(r, 0);
                    if (string.IsNullOrWhiteSpace(wbs1)) continue;
                    var clientId = GetTrimmed(r, 1);
                    var clientName = GetTrimmed(r, 2);
                    result[wbs1] = (clientId, clientName);
                }
            }
            return result;
        }

        /// <summary>
        /// Loads lifetime client analytics across ALL projects (active + closed), independent of
        /// the active-only snapshot used for the project grid. Returns one ClientRollupRow per
        /// distinct ClientID with lifetime fee, billed, AR aging, project list, and active-project
        /// breakdown. Projects whose AR records have no ClientID are bucketed as "(unknown)".
        /// </summary>
        // Phase 12-5b: per-WBS1 dictionary of AR currently parked on a non-Resolved
        // collections case. Built by joining Deltek's invoice-level AR rows
        // against an Mcp-supplied (WBS1, InvoiceNumber) set in C# — Deltek and
        // KorMcp live on different servers so the join can't happen in SQL.
        // Empty/null active-case set → empty dictionary → caller leaves the new
        // OutstandingInCollections fields at zero.
        // Returns both the total in-collections balance AND the >90-day aged
        // subset (using COALESCE(DueDate, InvoiceDate) the same way the rollup
        // query does) so the headline tiles can split Active vs In-Collections
        // for both Outstanding and Aged90+.
        // D11 (Codex 20 Dec): keyed by (WBS1, the invoice's client), so AR on a job that moved from client A to client
        // B is split to the client each invoice was billed to.
        private static Dictionary<string, Dictionary<string, (double Total, double Aged90Plus)>> LoadInCollectionsByWbs1AndClientSync(
            VpOdbcDsnFactory factory,
            string catalog,
            DateTime asOf,
            double usdToCadRate,
            IReadOnlySet<(string Wbs1, string Invoice)> activeCaseInvoices,
            CancellationToken ct)
        {
            if (activeCaseInvoices.Count == 0)
            {
                return new Dictionary<string, Dictionary<string, (double Total, double Aged90Plus)>>(StringComparer.OrdinalIgnoreCase);
            }

            using var cn = factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (in-collections AR lookup).", ex); }

            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = $@"
SELECT
    ar.WBS1,
    COALESCE(ar.Invoice, '') AS Invoice,
    COALESCE(ar.InvBalanceSourceCurrency, 0) AS InvBalance,
    CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(pr.Org,'')))) = 'USA' THEN 'USA' ELSE 'CAD' END AS Bucket,
    ar.InvoiceDate,
    ar.DueDate,
    LTRIM(RTRIM(COALESCE(ar.ClientID, ''))) AS ClientID
FROM [{catalog}].dbo.AR ar
LEFT JOIN [{catalog}].dbo.PR pr
  ON pr.WBS1 = ar.WBS1 AND (pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '') AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '')
WHERE ABS(COALESCE(ar.InvBalanceSourceCurrency, 0)) > 0.004";

            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
            using var r = cmd.ExecuteReader();
            // Measured against Deltek on 2026-10-17: each AR row's balance is
            // that WBS phase's share of the invoice. Sum every matching phase;
            // keeping one row per (WBS1, Invoice) understates collections AR.
            var rows = new List<(string Wbs1, string Invoice, double Balance, string Bucket, DateTime? InvoiceDate, DateTime? DueDate, string ClientId)>();
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                rows.Add((
                    GetTrimmed(r, 0), GetTrimmed(r, 1), GetDouble(r, 2), GetTrimmed(r, 3),
                    r.IsDBNull(4) ? (DateTime?)null : Convert.ToDateTime(r.GetValue(4), CultureInfo.InvariantCulture),
                    r.IsDBNull(5) ? (DateTime?)null : Convert.ToDateTime(r.GetValue(5), CultureInfo.InvariantCulture),
                    GetTrimmed(r, 6)));
            }

            return AccumulateInCollectionsByWbs1AndClient(rows, asOf, usdToCadRate, activeCaseInvoices);
        }

        /// <summary>The per-project total (every invoice client summed); kept for callers that do not split by client.</summary>
        internal static Dictionary<string, (double Total, double Aged90Plus)> AccumulateInCollectionsByWbs1(
            IEnumerable<(string Wbs1, string Invoice, double Balance, string Bucket, DateTime? InvoiceDate, DateTime? DueDate)> rows,
            DateTime asOf,
            double usdToCadRate,
            IReadOnlySet<(string Wbs1, string Invoice)> activeCaseInvoices)
        {
            var byClient = AccumulateInCollectionsByWbs1AndClient(
                rows.Select(x => (x.Wbs1, x.Invoice, x.Balance, x.Bucket, x.InvoiceDate, x.DueDate, ClientId: "")),
                asOf, usdToCadRate, activeCaseInvoices);
            return byClient.ToDictionary(
                kv => kv.Key,
                kv => (kv.Value.Values.Sum(v => v.Total), kv.Value.Values.Sum(v => v.Aged90Plus)),
                StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>D11: the one accumulator; WBS1 -> the invoice's client -> CAD-equivalent case balance and its 90+ part.</summary>
        internal static Dictionary<string, Dictionary<string, (double Total, double Aged90Plus)>> AccumulateInCollectionsByWbs1AndClient(
            IEnumerable<(string Wbs1, string Invoice, double Balance, string Bucket, DateTime? InvoiceDate, DateTime? DueDate, string ClientId)> rows,
            DateTime asOf,
            double usdToCadRate,
            IReadOnlySet<(string Wbs1, string Invoice)> activeCaseInvoices)
        {
            var result = new Dictionary<string, Dictionary<string, (double Total, double Aged90Plus)>>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                var wbs1 = row.Wbs1;
                var invoice = row.Invoice;
                if (wbs1.Length == 0 || invoice.Length == 0)
                {
                    continue;
                }

                if (!activeCaseInvoices.Contains((wbs1, invoice)))
                {
                    continue;
                }

                var fx = string.Equals(row.Bucket, "USA", StringComparison.OrdinalIgnoreCase) ? usdToCadRate : 1.0;
                var contrib = row.Balance * fx;

                // Aged90+ is computed from COALESCE(DueDate, InvoiceDate) the
                // same way the rollup's arSum.Aged90Plus is — keeps the two
                // numbers reconcilable. DueDate is often NULL in KOR's data
                // and InvoiceDate carries the age in that case.
                var ageBase = row.DueDate ?? row.InvoiceDate;
                var aged90Contrib = (ageBase is DateTime ab && (asOf - ab).TotalDays > 90) ? contrib : 0.0;

                if (!result.TryGetValue(wbs1, out var byClient))
                {
                    byClient = new Dictionary<string, (double Total, double Aged90Plus)>(StringComparer.OrdinalIgnoreCase);
                    result[wbs1] = byClient;
                }
                var client = row.ClientId ?? "";
                byClient[client] = byClient.TryGetValue(client, out var existing)
                    ? (existing.Total + contrib, existing.Aged90Plus + aged90Contrib)
                    : (contrib, aged90Contrib);
            }

            return result;
        }

        private static (List<ClientRollupRow> Rows, ClientsLeftOut LeftOut) LoadClientPortfolioSync(
            VpOdbcDsnFactory factory, string catalog, double usdToCadRate, CancellationToken ct)
            => LoadClientPortfolioSync(factory, catalog, usdToCadRate, FinancialsOverheadRate.Default, null, ct);

        private static (List<ClientRollupRow> Rows, ClientsLeftOut LeftOut) LoadClientPortfolioSync(
            VpOdbcDsnFactory factory, string catalog, double usdToCadRate, double overheadRate,
            IReadOnlyDictionary<string, Dictionary<string, (double Total, double Aged90Plus)>>? inCollections,
            CancellationToken ct, JobActivitySet? activity = null)
        {
            var asOf = DateTime.Today;

            using var cn = factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (client portfolio).", ex); }

            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            // One row per project: every project ever, joined to its most recent client via AR,
            // billed totals from PRSummaryMain, AR outstanding + 90+ aging from AR.
            cmd.CommandText = $@"
SELECT
    pr.WBS1,
    pr.Name,
    pr.Status,
    pctf.CustProjectPhase AS Phase,
    pr.Fee,
    pr.OpenDate,
    pr.CloseDate,
    ISNULL(billed.FeeBilled, 0) AS FeeBilled,
    ISNULL(billed.UnpostedFeeBilled, 0) AS UnpostedFeeBilled,
    COALESCE(latest.ClientID, NULLIF(LTRIM(RTRIM(pr.ClientID)), '')) AS ClientID,
    COALESCE(cc.Name, '') AS ClientName,
    ISNULL(hourly.HourlyRevenue, 0) AS HourlyRevenue,
    pr.Org,
    -- Lifetime direct labor + supplier costs, rebuilt in Batch 63
    -- against the verified Deltek schema. Labor and supplier costs are
    -- the Active grid's rules (JobCostSql).
    -- Both stay in pr.Org currency so the existing FX factor in the C#
    -- read loop (USA→CAD at UsdToCadRate) applies cleanly. Previously
    -- (Batch 59) these were CAST(0 AS float) after the SpentLab/SpentCons
    -- hallucination broke the window load — see git history fc3f770.
    ISNULL(lifelab.LaborCost, 0)   AS LifetimeDirectLaborCost,
    ISNULL(lifesub.SupplierCost, 0) AS LifetimeSubconsultantCost
FROM [{catalog}].dbo.PR pr
LEFT JOIN [{catalog}].dbo.ProjectCustomTabFields pctf
    ON pctf.WBS1 = pr.WBS1
   AND (pctf.WBS2 IS NULL OR LTRIM(RTRIM(pctf.WBS2)) = '')
   AND (pctf.WBS3 IS NULL OR LTRIM(RTRIM(pctf.WBS3)) = '')
LEFT JOIN (
{BillingSql.BilledPerWbs1(catalog)}
) billed ON billed.WBS1 = pr.WBS1
LEFT JOIN (
{BillingSql.HourlyPerWbs1(catalog)}
) hourly ON hourly.WBS1 = pr.WBS1
LEFT JOIN (
    -- The Overview's and Analytics' labour, so a job has one profit (JobCostSql; code review 21 Dec 2026).
    -- It was PRSummaryMain.LaborCost: every labor code, and only the months Deltek had posted.
{JobCostSql.DirectLaborPerWbs1(catalog, DateTime.Today)}
) lifelab ON lifelab.WBS1 = pr.WBS1
LEFT JOIN (
{JobCostSql.SuppliersPerWbs1(catalog)}
) lifesub ON lifesub.WBS1 = pr.WBS1
LEFT JOIN (
    SELECT ar.WBS1, ar.ClientID,
           -- Tie-breaker on Invoice DESC: when both dates are null on multiple
           -- AR rows for the same WBS1, the picked client otherwise depends on
           -- storage order. Determinism keeps the Clients view stable run to run.
           ROW_NUMBER() OVER (PARTITION BY ar.WBS1
                              ORDER BY COALESCE(ar.InvoiceDate, ar.DueDate) DESC,
                                       ar.Invoice DESC) AS rn
    FROM [{catalog}].dbo.AR ar
    WHERE ar.ClientID IS NOT NULL
      AND LTRIM(RTRIM(ar.ClientID)) <> ''
) latest ON latest.WBS1 = pr.WBS1 AND latest.rn = 1
-- Client resolution: AR's most recent ClientID wins, fall back to PR.ClientID.
-- Without the fallback ~2,146 projects with $10.4M of contract fee that are
-- never-invoiced or have AR rows missing ClientID get bucketed as ""(unknown)"".
LEFT JOIN [{catalog}].dbo.Clendor cc
    ON cc.ClientID = COALESCE(latest.ClientID, NULLIF(LTRIM(RTRIM(pr.ClientID)), ''))
WHERE (pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '') AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '')
  AND pr.WBS1 NOT LIKE '[A-Z]%'
  AND pr.WBS1 NOT LIKE '9[A-Z]%'
  AND pr.WBS1 NOT LIKE '99%'";

            var projects = new List<(ClientProjectRow Project, string ClientId, string ClientName, double Fx)>();
            using (var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } }))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    var wbs1 = GetTrimmed(r, 0);
                    if (string.IsNullOrWhiteSpace(wbs1)) continue;

                    var status = GetTrimmed(r, 2);
                    // FX-convert USA-org dollar fields so client rollups (LifetimeFee, LifetimeBilled,
                    // Outstanding, etc.) come out CAD-equivalent. Without this, the Clients tab silently
                    // mixes CAD + USD whenever a client has a USA-org project.
                    var fx = OrgFx.IsUsaOrg(GetTrimmed(r, 12)) ? usdToCadRate : 1.0;
                    var project = new ClientProjectRow
                    {
                        Wbs1 = wbs1,
                        Name = GetTrimmed(r, 1),
                        Phase = GetTrimmed(r, 3),
                        Status = status,
                        IsActive = Kor.Operations.PMTools.ProjectStatus.IsActive(status),
                        OpenDate = r.IsDBNull(5) ? (DateTime?)null : Convert.ToDateTime(r.GetValue(5), CultureInfo.InvariantCulture),
                        CloseDate = r.IsDBNull(6) ? (DateTime?)null : Convert.ToDateTime(r.GetValue(6), CultureInfo.InvariantCulture),
                        Fee = GetDouble(r, 4) * fx,
                        FeeBilled = GetDouble(r, 7) * fx,
                        UnpostedFeeBilled = GetDouble(r, 8) * fx,
                        HourlyRevenue = GetDouble(r, 11) * fx,
                        DirectLaborCost = GetDouble(r, 13) * fx,
                        SubconsultantCost = GetDouble(r, 14) * fx,
                        OverheadRate = overheadRate,
                        // A5: the job's own invoice and time dates (JobActivitySet), for tenure, last activity and cold.
                        FirstInvoiceDate = activity?.Of(wbs1)?.FirstInvoice,
                        LastWorkDate = activity?.Of(wbs1)?.Last,
                    };
                    projects.Add((project, GetTrimmed(r, 9), GetTrimmed(r, 10), fx));
                }
            }

            // D11 (Codex 20 Dec): open AR read per invoice with the client it was billed to (the same row type the AR
            // service uses). The project row above carries the job's current client (fee attribution); receivables
            // follow the invoice's client.
            var invoices = new List<ArInvoiceOutstandingRow>();
            using (var arCmd = cn.CreateCommand())
            {
                arCmd.CommandTimeout = SqlTimeouts.Batch;
                arCmd.CommandText = $@"
SELECT ar.WBS1, COALESCE(ar.Invoice, '') AS Invoice, LTRIM(RTRIM(COALESCE(ar.ClientID, ''))) AS ClientID,
       COALESCE(cc.Name, '') AS ClientName, ar.InvoiceDate, ar.DueDate,
       COALESCE(ar.InvBalanceSourceCurrency, 0) AS Balance
FROM [{catalog}].dbo.AR ar
LEFT JOIN [{catalog}].dbo.Clendor cc ON cc.ClientID = ar.ClientID
WHERE ABS(COALESCE(ar.InvBalanceSourceCurrency, 0)) > 0.004";
                using var arReg = ct.Register(() => { try { arCmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
                using var ar = arCmd.ExecuteReader();
                while (ar.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    var invoiceDate = ar.IsDBNull(4) ? (DateTime?)null : Convert.ToDateTime(ar.GetValue(4), CultureInfo.InvariantCulture);
                    var dueDate = ar.IsDBNull(5) ? (DateTime?)null : Convert.ToDateTime(ar.GetValue(5), CultureInfo.InvariantCulture);
                    var ageBase = dueDate ?? invoiceDate;
                    invoices.Add(new ArInvoiceOutstandingRow(
                        GetTrimmed(ar, 0), "", "", GetTrimmed(ar, 1), GetTrimmed(ar, 2), GetTrimmed(ar, 3),
                        invoiceDate, dueDate,
                        ageBase.HasValue ? (int)(asOf - ageBase.Value.Date).TotalDays : 0,
                        GetDouble(ar, 6)));
                }
            }

            return RollUpClientsCounted(projects, invoices, inCollections, asOf);
        }

        /// <summary>
        /// Rolls projects up to clients. Fee, billings, counts and tenure go to the project's current client. Open AR goes
        /// to the client each invoice was billed to (D11): a job moved from A to B with invoices of 900 (A) and 100 (B)
        /// leaves 900 with A as a receivable-only row and 100 with B. D12: the in-collections part is the signed sum of
        /// the AR on case invoices, not capped, and "unknown" (<paramref name="inCollections"/> null) when the lookup
        /// failed. D13: a client survives with any nonzero fee, billing, pending billing or signed balance.
        /// Projects arrive FX-converted (Fx is the factor used); invoice balances are in the project's currency. An
        /// invoice is 90+ when its due date (else invoice date) is more than 90 days old, as before.
        /// </summary>
        internal static List<ClientRollupRow> RollUpClients(
            IReadOnlyList<(ClientProjectRow Project, string ClientId, string ClientName, double Fx)> projects,
            IEnumerable<ArInvoiceOutstandingRow> invoices,
            IReadOnlyDictionary<string, Dictionary<string, (double Total, double Aged90Plus)>>? inCollections,
            DateTime today)
            => RollUpClientsCounted(projects, invoices, inCollections, today).Rows;

        /// <summary><see cref="RollUpClients"/>, and beside its rows the clients D13 leaves out, counted (row 10574, 22 Dec 2026:
        /// the Clients screen showed 1,137 of the 1,477 clients with a project and did not say 340 were left out).</summary>
        internal static (List<ClientRollupRow> Rows, ClientsLeftOut LeftOut) RollUpClientsCounted(
            IReadOnlyList<(ClientProjectRow Project, string ClientId, string ClientName, double Fx)> projects,
            IEnumerable<ArInvoiceOutstandingRow> invoices,
            IReadOnlyDictionary<string, Dictionary<string, (double Total, double Aged90Plus)>>? inCollections,
            DateTime today)
        {
            var splitKnown = inCollections != null;
            var groups = new Dictionary<string, ClientRollupRow>(StringComparer.OrdinalIgnoreCase);
            var invoicesByWbs1 = invoices
                .Where(a => !string.IsNullOrWhiteSpace(a.Wbs1))
                .GroupBy(a => a.Wbs1, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            ClientRollupRow RollFor(string clientId, string clientName, double overheadRate)
            {
                var key = string.IsNullOrWhiteSpace(clientId) ? "" : clientId;
                if (!groups.TryGetValue(key, out var roll))
                {
                    roll = new ClientRollupRow
                    {
                        ClientId = key,
                        ClientName = string.IsNullOrWhiteSpace(clientName) ? "(unknown)" : clientName,
                        OverheadRate = overheadRate,
                        CollectionsSplitKnown = splitKnown,
                    };
                    groups[key] = roll;
                }
                return roll;
            }

            (double Total, double Aged90Plus) InCollectionsFor(string wbs1, IEnumerable<string> clientIds)
            {
                if (inCollections is null || !inCollections.TryGetValue(wbs1, out var byClient)) return (0, 0);
                double total = 0, aged = 0;
                foreach (var id in clientIds.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (byClient.TryGetValue(id, out var v)) { total += v.Total; aged += v.Aged90Plus; }
                }
                return (total, aged);
            }

            foreach (var (project, owner, ownerName, fx) in projects.GroupBy(x => x.Project.Wbs1, StringComparer.OrdinalIgnoreCase).Select(g => g.First()))
            {
                // AR with no client on the invoice stays with the project's client.
                double own = 0, own90 = 0;
                var ownItem = false; var ownUndated = 0; var ownUndatedAr = 0.0;
                var others = new Dictionary<string, (string Name, double Total, double Aged90Plus, int Undated, double UndatedAr)>(StringComparer.OrdinalIgnoreCase);
                if (invoicesByWbs1.TryGetValue(project.Wbs1, out var arForProject))
                {
                    foreach (var a in arForProject)
                    {
                        var amount = a.Balance * fx;
                        var aged = a.DaysPastDue > 90 ? amount : 0.0;
                        // Row 2-13 (third review): an open invoice with neither date has no age. It was aged 0 days, so it could never be
                        // "over 90" and nothing said its age was unknown; it is counted, with its amount, for the note under the AR tile.
                        var undated = a.InvoiceDate is null && a.DueDate is null;
                        if (a.ClientId.Length == 0 || string.Equals(a.ClientId, owner, StringComparison.OrdinalIgnoreCase))
                        {
                            own += amount;
                            own90 += aged;
                            ownItem = true;
                            if (undated) { ownUndated++; ownUndatedAr += amount; }
                        }
                        else
                        {
                            var o = others.TryGetValue(a.ClientId, out var e) ? e : (Name: a.ClientName, Total: 0.0, Aged90Plus: 0.0, Undated: 0, UndatedAr: 0.0);
                            others[a.ClientId] = (o.Name, o.Total + amount, o.Aged90Plus + aged, o.Undated + (undated ? 1 : 0), o.UndatedAr + (undated ? amount : 0.0));
                        }
                    }
                }

                // The in-collections sums are CAD-equivalent already (FX applied per row in the accumulator).
                var ownIc = InCollectionsFor(project.Wbs1, new[] { owner, "" });
                project.Outstanding = own;
                project.Outstanding90Plus = own90;
                project.OutstandingInCollections = ownIc.Total;
                project.Outstanding90PlusInCollections = ownIc.Aged90Plus;
                project.CollectionsSplitKnown = splitKnown;

                var roll = RollFor(owner, ownerName, project.OverheadRate);
                roll.Projects.Add(project);
                roll.ProjectCount++;
                // D12 (third review, 23 Dec): what the client HAS is noted here, item by item, before anything is netted. A client whose
                // open invoices are +100 and -100, or who was invoiced and credited in full, nets to nothing and was dropped from the
                // list and counted as having "no fee, no billing and no open AR".
                // A job that has been invoiced (JobActivitySet) counts whatever its invoices net to: an invoice and its credit are a billing.
                roll.HasItemBeforeNetting |= ownItem || project.FirstInvoiceDate.HasValue || Nonzero(project.Fee) || Nonzero(project.HourlyRevenue) || Nonzero(project.FeeBilled) || Nonzero(project.UnpostedFeeBilled);
                roll.UndatedOpenInvoiceCount += ownUndated;
                roll.UndatedOpenAr += ownUndatedAr;
                if (project.IsActive) roll.ActiveProjectCount++;
                roll.LifetimeFee += project.TotalFee;
                roll.LifetimeBilled += project.FeeBilled;
                roll.LifetimeUnpostedBilled += project.UnpostedFeeBilled;
                AddReceivable(roll, project);
                roll.LifetimeDirectLaborCost += project.DirectLaborCost;
                roll.LifetimeSubconsultantCost += project.SubconsultantCost;
                if (project.TotalFee > roll.LargestProjectFee) roll.LargestProjectFee = project.TotalFee;

                // A12: a record with no fee and no billing (a pursuit, a promotional number) is not a job the client came back for.
                if (Math.Abs(project.TotalFee) <= AnalyticsThresholds.RoundingDollarFloor && Math.Abs(project.FeeBilledWithUnposted) <= AnalyticsThresholds.RoundingDollarFloor)
                    roll.WorthlessProjectCount++;

                // A5. Tenure starts at the first invoice or the first project opened, whichever is earlier (129 clients were
                // invoiced two or more years before their earliest open date in Deltek; 415 billed clients had no open date).
                foreach (var start in new[] { project.OpenDate, project.FirstInvoiceDate })
                    if (start.HasValue && (!roll.FirstProjectDate.HasValue || start.Value < roll.FirstProjectDate.Value))
                        roll.FirstProjectDate = start.Value;
                // A5. Last activity is the last time entry or invoice on any of the client's jobs. It was today for any
                // job with an active status, else a close or open date, which most jobs do not have.
                if (project.LastWorkDate.HasValue && (!roll.LastActivityDate.HasValue || project.LastWorkDate.Value > roll.LastActivityDate.Value))
                    roll.LastActivityDate = project.LastWorkDate.Value;

                // D11: invoices on this job billed to another client are that client's receivable. They add to its
                // AR, not to its projects, fees or tenure.
                var ownerDisplay = string.IsNullOrWhiteSpace(ownerName) ? "another client" : ownerName;
                foreach (var (debtorId, o) in others)
                {
                    var ic = InCollectionsFor(project.Wbs1, new[] { debtorId });
                    var receivable = new ClientProjectRow
                    {
                        Wbs1 = project.Wbs1,
                        Name = $"{project.Name} (invoices billed to this client; the job is now {ownerDisplay}'s)",
                        Phase = project.Phase,
                        Status = project.Status,
                        IsActive = project.IsActive,
                        OpenDate = project.OpenDate,
                        CloseDate = project.CloseDate,
                        Outstanding = o.Total,
                        Outstanding90Plus = o.Aged90Plus,
                        OutstandingInCollections = ic.Total,
                        Outstanding90PlusInCollections = ic.Aged90Plus,
                        CollectionsSplitKnown = splitKnown,
                        OverheadRate = project.OverheadRate,
                        IsReceivableOnly = true,
                    };
                    var debtor = RollFor(debtorId, o.Name, project.OverheadRate);
                    debtor.Projects.Add(receivable);
                    debtor.HasItemBeforeNetting = true;   // an open invoice billed to it (D12)
                    debtor.UndatedOpenInvoiceCount += o.Undated;
                    debtor.UndatedOpenAr += o.UndatedAr;
                    AddReceivable(debtor, receivable);
                }
            }

            // Sort each client's project list by date (most recent first) so the detail panel
            // shows the freshest engagement at the top.
            foreach (var roll in groups.Values)
            {
                roll.Projects.Sort((a, b) =>
                {
                    var da = a.OpenDate ?? a.CloseDate ?? DateTime.MinValue;
                    var db = b.OpenDate ?? b.CloseDate ?? DateTime.MinValue;
                    return db.CompareTo(da);
                });
            }

            // D13 (Codex 20 Dec): a credit-only client (-500) and a client with only pending billing used to drop out
            // of the list and the totals (the test was "> 0"). Any nonzero amount keeps the client.
            static bool Nonzero(double v) => Math.Abs(v) > AnalyticsThresholds.RoundingDollarFloor;
            static bool Listed(ClientRollupRow g) => g.HasItemBeforeNetting || Nonzero(g.LifetimeFee) || Nonzero(g.LifetimeBilled) || Nonzero(g.LifetimeUnpostedBilled)
                            || Nonzero(g.Outstanding) || Nonzero(g.Outstanding90Plus);
            // A client is one with a project (R5a); the ones not listed are counted with their projects, so the screen can say so.
            var notListed = groups.Values.Where(g => !Listed(g) && g.ProjectCount > 0).ToList();
            return (groups.Values.Where(Listed).OrderByDescending(g => g.LifetimeFee).ToList(),
                    new ClientsLeftOut(notListed.Count, notListed.Sum(g => g.ProjectCount), notListed.Sum(g => g.ActiveProjectCount)));

            static void AddReceivable(ClientRollupRow roll, ClientProjectRow project)
            {
                roll.Outstanding += project.Outstanding;
                roll.Outstanding90Plus += project.Outstanding90Plus;
                roll.OutstandingInCollections += project.OutstandingInCollections;
                roll.Outstanding90PlusInCollections += project.Outstanding90PlusInCollections;
            }
        }

        /// <summary>
        /// Loads the clients' billing per month for the trailing 24 months: the invoices (<see cref="BillingSql"/>), by
        /// accounting period. Period (YYYYMM) becomes a month via CFGAcctngCalendarData when available, else by its number.
        /// The history ends at the latest month with a client invoice, whether or not Deltek has posted that month.
        /// Months with no entry are returned as zero so the forecast chart has a continuous timeline.
        /// </summary>
        private static (List<RevenueMonthRow> Months, string? Note) LoadRevenueHistorySync(
            VpOdbcDsnFactory factory, string catalog, FxRates fx, CancellationToken ct)
        {
            var monthlyTotals = new Dictionary<DateTime, double>();
            using var cn = factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (revenue history).", ex); }

            // 1) Try to load the period→date calendar mapping (best-effort; fall back to YYYYMM parsing if missing).
            var calendar = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            // D16 (Codex 20 Dec): what could not be placed is reported on the chart, not dropped silently.
            var calendarRead = true;
            var unmapped = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            DateTime? fallbackEndUsed = null;
            try
            {
                using var calCmd = cn.CreateCommand();
                calCmd.CommandTimeout = SqlTimeouts.Batch;
                calCmd.CommandText = $@"SELECT Period, StartDate FROM [{catalog}].dbo.CFGAcctngCalendarData;";
                using var calReg = ct.Register(() => { try { calCmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
                using var cr = calCmd.ExecuteReader();
                while (cr.Read())
                {
                    var p = GetTrimmed(cr, 0);
                    if (string.IsNullOrEmpty(p) || cr.IsDBNull(1)) continue;
                    var d = Convert.ToDateTime(cr.GetValue(1), CultureInfo.InvariantCulture);
                    calendar[p] = new DateTime(d.Year, d.Month, 1);
                }
            }
            catch (Exception ex)
            {
                // Calendar table missing or inaccessible — fall back to YYYYMM parsing only (and say so: D16).
                calendarRead = false;
                Serilog.Log.ForContext<FinancialsService>().Warning(ex, "Accounting calendar read failed; revenue periods placed by their YYYYMM number.");
            }

            // 2) Sum the invoices by period and Org bucket across all projects, then FX-convert USA
            //    rows to CAD-equivalent before adding to the period total. Without this, the
            //    forecast trailing-12 / baseline / slope / seasonality all run on a CAD+USD mix.
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = $@"
SELECT
    inv.Period,
    inv.WBS1,
    CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(pr.Org,'')))) = 'USA' THEN 'USA' ELSE 'CAD' END AS Bucket,
    inv.InvAmt AS Revenue
FROM (
{BillingSql.BilledPerPeriodAndWbs1(catalog)}
) inv
LEFT JOIN [{catalog}].dbo.PR pr
  ON pr.WBS1 = inv.WBS1 AND (pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '') AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '');";

            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
            using var r = cmd.ExecuteReader();
            var rows = new List<(string Period, string Wbs1, string Bucket, double Revenue)>();
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                rows.Add((GetTrimmed(r, 0), GetTrimmed(r, 1), GetTrimmed(r, 2), GetDouble(r, 3)));
            }

            foreach (var (period, revenue) in ClientRevenueByPeriod(rows, fx))
            {
                DateTime monthStart;
                if (calendar.TryGetValue(period, out var calMonth))
                {
                    monthStart = calMonth;
                }
                else if (PrSummaryPeriod.TryParse(period, out var parsedMonth))
                {
                    monthStart = parsedMonth;
                }
                else
                {
                    unmapped[period] = (unmapped.TryGetValue(period, out var u) ? u : 0) + revenue;
                    continue;
                }

                if (monthlyTotals.TryGetValue(monthStart, out var existing))
                    monthlyTotals[monthStart] = existing + revenue;
                else
                    monthlyTotals[monthStart] = revenue;
            }

            // 3) Build a continuous 24-month timeline ending at the latest month with a client invoice.
            var endMonth = HistoryEnd(monthlyTotals);
            if (endMonth == default)
            {
                endMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-1);
                fallbackEndUsed = endMonth;
            }

            var note = RevenueHistoryNote(calendarRead, unmapped, fallbackEndUsed, fx.PeriodsNotReadNote());
            var startMonth = endMonth.AddMonths(-23);
            var result = new List<RevenueMonthRow>(24);
            for (var month = startMonth; month <= endMonth; month = month.AddMonths(1))
            {
                result.Add(new RevenueMonthRow
                {
                    MonthStart = month,
                    Revenue = monthlyTotals.TryGetValue(month, out var v) ? v : 0,
                    IsActual = true,
                });
            }
            return (result, note);
        }

        /// <summary>
        /// Fee billed per period over client jobs only, in CAD. Codex E7 (row 10464, 21 Dec): the Revenue Forecast's
        /// "historical billings" held the intercompany and overhead jobs too, so 202605 read 511,438 where client billing was
        /// 312,596, and the pace and the forecast were built on it.
        /// </summary>
        internal static Dictionary<string, double> ClientRevenueByPeriod(
            IEnumerable<(string Period, string Wbs1, string Bucket, double Revenue)> rows, FxRates rates)
        {
            var byPeriod = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                if (row.Revenue == 0 || !PrSummaryPeriod.IsClientJob(row.Wbs1)) continue;
                // D16 (third review, 23 Dec): an invoice line with a blank period was skipped here before anything counted it. It is
                // kept under NoPeriod, which no month can take, so the history note names it with its amount.
                var period = row.Period.Trim().Length == 0 ? NoPeriod : row.Period;
                var fx = string.Equals(row.Bucket, "USA", StringComparison.OrdinalIgnoreCase) ? rates.RateForPeriod(row.Period) : 1.0;
                byPeriod[period] = byPeriod.GetValueOrDefault(period) + (row.Revenue * fx);
            }
            return byPeriod;
        }

        /// <summary>D16: the key of invoice lines that hold no period.</summary>
        internal const string NoPeriod = "no period";

        /// <summary>The latest month with billing, or default when there is none.</summary>
        internal static DateTime HistoryEnd(IReadOnlyDictionary<DateTime, double> billedByMonth)
            => billedByMonth.Where(m => Math.Abs(m.Value) > AnalyticsThresholds.RoundingDollarFloor).Select(m => m.Key).DefaultIfEmpty().Max();

        /// <summary>D16 (Codex 20 Dec): what the revenue history could not place, for the chart; null when nothing.</summary>
        /// <remarks>Period 0 is Deltek's opening balance, not a month that went missing, so it is not reported (row 10464).</remarks>
        /// <param name="pricedAsNoYear">Row 2-3 (third review): FxRates.PeriodsNotReadNote of the read the months were converted on: US dollar
        /// amounts in a period that names no year took this year's rate. The calendar can place such a period on a month, so it is
        /// said here and not only with the periods left out.</param>
        internal static string? RevenueHistoryNote(bool calendarRead, IReadOnlyDictionary<string, double> unplaced, DateTime? fallbackEnd, string pricedAsNoYear = "")
        {
            var unmapped = unplaced.Where(kv => kv.Key != NoPeriod && kv.Key.Trim().Trim('0').Length > 0).ToList();
            var parts = new List<string>();
            if (!calendarRead)
                parts.Add("the accounting calendar could not be read, so periods are placed by the year and month their number names");
            if (unmapped.Count > 0)
                parts.Add($"{unmapped.Count} period(s) could not be placed on a month and are left out: "
                    + string.Join(", ", unmapped.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                        .Select(kv => $"{kv.Key} ({kv.Value.ToString("C0", CultureInfo.CurrentCulture)})")));
            if (unplaced.TryGetValue(NoPeriod, out var blank))
                parts.Add($"invoice lines that hold no period, {blank.ToString("C0", CultureInfo.CurrentCulture)} in all, could not be placed on a month and are left out");
            if (pricedAsNoYear.Length > 0)
                parts.Add("in US dollars, " + pricedAsNoYear.TrimEnd('.'));
            if (fallbackEnd is DateTime end)
                parts.Add($"no month with a client invoice was found, so the chart ends at {end.ToString("MMM yyyy", CultureInfo.CurrentCulture)} (last calendar month)");
            return parts.Count == 0 ? null : "Revenue history: " + string.Join("; ", parts) + ".";
        }

        private static DateTime? LoadMaxPostedPeriodSync(VpOdbcDsnFactory factory, string catalog, CancellationToken ct)
        {
            using var cn = factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (max posted period).", ex); }

            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = global::Kor.Operations.Financials.PrSummaryPeriod.MaxPostedPeriodSql(catalog);
            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
            var maxPeriodObj = cmd.ExecuteScalar();
            if (maxPeriodObj == null || maxPeriodObj == DBNull.Value)
                return null;

            var maxPeriod = Convert.ToString(maxPeriodObj, CultureInfo.InvariantCulture)?.Trim();
            return TryParseDeltekPeriod(maxPeriod, out var parsedPeriod) ? parsedPeriod : null;
        }

        // D16 (Codex 20 Dec): one parser, PrSummaryPeriod.TryParse (this used to be a second copy).
        private static bool TryParseDeltekPeriod(string? period, out DateTime monthStart)
            => PrSummaryPeriod.TryParse(period, out monthStart);

        internal static FinancialsHeadlineKpis ComputeHeadline(List<FinancialsProjectRow> rows)
            => FinancialsHeadlineCalculator.Compute(rows);

        /// <summary>The days charged per WBS1 and, read beside them (row 2454), each WBS1's inspection allowance.
        /// <see cref="Allowances"/> is null when the allowance could not be read (shown "n/a", never "Not set").</summary>
        internal sealed record InspectionLoad(
            Dictionary<string, (int Total, int LastMonth)> Counts,
            Dictionary<string, Kor.Operations.PMTools.InspectionAllowance>? Allowances);

        /// <summary>Row 2454: one row's allowance from the load. Null (shown "n/a") when the allowance read failed
        /// (<paramref name="allowances"/> null); Not set when it was read and this WBS1 has no project-level row.</summary>
        internal static Kor.Operations.PMTools.InspectionAllowance? AllowanceFor(
            Dictionary<string, Kor.Operations.PMTools.InspectionAllowance>? allowances, string wbs1)
        {
            if (allowances is null) return null;
            return allowances.TryGetValue(wbs1, out var allowance)
                ? allowance
                : Kor.Operations.PMTools.InspectionAllowanceRules.Classify(Array.Empty<decimal?>());
        }

        internal static InspectionLoad LoadInspectionCountsSync(
            VpOdbcDsnFactory factory, string catalog, List<string> wbs1List, CancellationToken ct)
        {
            // "# Insp" is DAYS CHARGED (row 2417, 27 Nov 2026): distinct dates with inspection time on
            // the project, hours > 0, not rejected, not in the future. It used to count timesheet LINES,
            // which counted two inspectors on one visit, zero-hour lines and future-dated lines as visits.
            // D01 (row 2451): the query is InspectionDaysSql, shared with ProjectAnalyticsService (per WBS1;
            // the Inspections page aggregates per LEFT(WBS1,5) in InspectionCountRules, on purpose).
            var now = DateTime.Now;
            var result = new Dictionary<string, (int Total, int LastMonth)>(StringComparer.OrdinalIgnoreCase);
            using var cn = factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (inspections).", ex); }
            foreach (var chunk in Chunk(wbs1List, ExecutiveSummaryLoaderSupport.OdbcParameterChunkSize))
            {
                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = SqlTimeouts.Batch;
                cmd.CommandText = Kor.Operations.PMTools.InspectionDaysSql.PerWbs1(catalog,
                    $"AND WBS1 IN ({MakeInListPlaceholders(chunk.Count)})") + ";";
                // Positional: the two month bounds, then tomorrow, then the WBS1 list, in the order they appear.
                Kor.Operations.PMTools.InspectionDaysSql.AddDateParameters(cmd, now);
                AddInListParameters(cmd, chunk);
                using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    var wbs1 = GetTrimmed(r, 0);
                    if (!string.IsNullOrWhiteSpace(wbs1))
                        result[wbs1] = ((int)GetDouble(r, 1), (int)GetDouble(r, 2));
                }
            }
            return new InspectionLoad(result, LoadInspectionAllowancesSync(cn, catalog, wbs1List, ct));
        }

        /// <summary>
        /// Row 2454: "Inspections included in fee" per WBS1, on the same connection and the same chunked WBS1 list
        /// as the days charged, classified by the one rule (InspectionAllowanceRules: 99999+ Unlimited, 0/none Not
        /// set, else the number). Per WBS1, like the counts beside it. A failed read returns null and is logged; it
        /// does not fail the Financials load.
        /// </summary>
        private static Dictionary<string, Kor.Operations.PMTools.InspectionAllowance>? LoadInspectionAllowancesSync(
            OdbcConnection cn, string catalog, List<string> wbs1List, CancellationToken ct)
        {
            var values = new Dictionary<string, List<decimal?>>(StringComparer.OrdinalIgnoreCase);
            var limits = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var chunk in Chunk(wbs1List, ExecutiveSummaryLoaderSupport.OdbcParameterChunkSize))
                {
                    using var cmd = cn.CreateCommand();
                    cmd.CommandTimeout = SqlTimeouts.Batch;
                    cmd.CommandText = Kor.Operations.PMTools.InspectionDaysSql.AllowancePerWbs1(catalog,
                        $"AND WBS1 IN ({MakeInListPlaceholders(chunk.Count)})") + ";";
                    AddInListParameters(cmd, chunk);
                    using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        ct.ThrowIfCancellationRequested();
                        var wbs1 = GetTrimmed(r, 0);
                        if (string.IsNullOrWhiteSpace(wbs1)) continue;
                        if (!values.TryGetValue(wbs1, out var list)) values[wbs1] = list = new List<decimal?>();
                        list.Add(r.IsDBNull(1) ? null : Convert.ToDecimal(r.GetValue(1), CultureInfo.InvariantCulture));
                        if (!r.IsDBNull(2) && Kor.Operations.PMTools.InspectionAllowanceRules.IsVisitLimit(Convert.ToString(r.GetValue(2), CultureInfo.InvariantCulture)))
                            limits.Add(wbs1);
                    }
                }
            }
            // A cancel can surface as an OdbcException from cmd.Cancel(), so the token decides, not the exception type.
            catch (Exception ex) when (ex is not OperationCanceledException && !ct.IsCancellationRequested)
            {
                Serilog.Log.Warning(ex, "Financials: the inspection allowances could not be read from Deltek.");
                return null;
            }
            return values.ToDictionary(kv => kv.Key,
                kv => Kor.Operations.PMTools.InspectionAllowanceRules.Classify(kv.Value, limits.Contains(kv.Key)),
                StringComparer.OrdinalIgnoreCase);
        }

        private static double CalcBudget(double fee, string? org, double rate, double u3, double targetRate, double usdToCad)
        {
            // Fee-based estimation using a single configurable target rate.
            // Band-specific rates were attempted but the source data ($/hr by fee band)
            // was skewed by active projects with incomplete hours, producing budgets
            // that were far too small. The single rate is more conservative and reliable.
            // Eng/Draft split controlled by EngRate/DraftRate — calibrated to 58%/42%.
            // See Analytics & Insights (HistoricalAnalytics*) → Fee Bands view for per-band $/hr analysis.
            // D18 (Ian 21 Dec, #157839): the one rule Analytics uses too; a USD fee is converted to CAD before it is
            // divided by the CAD target rate.
            return AnalyticsThresholds.TargetRateBudgetHours(fee, org, usdToCad, targetRate, u3, rate);
        }


        private static double GetHrs(Dictionary<(string Wbs1, int LaborCode), double> map, string wbs1, int laborCode)
            => map.TryGetValue((wbs1, laborCode), out var v) ? v : 0.0;

        private static double GetCost(Dictionary<(string Wbs1, int LaborCode), double> map, string wbs1, int laborCode)
            => map.TryGetValue((wbs1, laborCode), out var v) ? v : 0.0;

        private static string BuildPmDisplay(string pmId, string first, string last)
        {
            var full = $"{first} {last}".Trim();
            if (!string.IsNullOrWhiteSpace(full))
                return full;
            return pmId;
        }


        /// <summary>
        /// D06 (Codex 20 Dec, row 10464): one read of tkDetail by job and stored labour code. A row is ADDED to its job and
        /// code, so two stored spellings of one code ("10" and "010") sum. A row whose code is none of the eight the
        /// Overview has a column for (a ninth code, no code, a code that is not a number) is kept in
        /// <see cref="Unplaced"/> and reported by <see cref="LaborCodeNote"/>. Decided on purpose: such hours and cost do
        /// NOT join a column, the job's cost or the hours under Billed/Hr; they are left out and the screen says so.
        /// </summary>
        internal sealed class LaborByCode
        {
            /// <summary>The eight codes the row builder reads (LaborCodes.cs).</summary>
            internal static readonly IReadOnlySet<int> ColumnCodes = new HashSet<int>
            {
                LaborCodes.Engineering, LaborCodes.Drafting, LaborCodes.Checking, LaborCodes.Inspection,
                LaborCodes.DocPrep, LaborCodes.General, LaborCodes.Admin, LaborCodes.NonBillable,
            };

            internal const string NoCode = "no code";

            internal Dictionary<(string Wbs1, int LaborCode), double> ByCode { get; } = new();

            /// <summary>What no column holds, by code as stored (a number is written as the number): the jobs and the sum.</summary>
            internal Dictionary<string, (HashSet<string> Jobs, double Amount)> Unplaced { get; } = new(StringComparer.OrdinalIgnoreCase);

            /// <summary>Row 2-5 (third review): the same amounts by job, so a cost can be said in the currency of its jobs.</summary>
            internal Dictionary<string, Dictionary<string, double>> UnplacedByJob { get; } = new(StringComparer.OrdinalIgnoreCase);

            internal void Add(string wbs1, object? storedCode, double amount)
            {
                var hasCode = storedCode is not null and not DBNull;
                if (hasCode && TryParseLaborCode(storedCode!, out var code) && ColumnCodes.Contains(code))
                {
                    ByCode[(wbs1, code)] = (ByCode.TryGetValue((wbs1, code), out var had) ? had : 0.0) + amount;
                    return;
                }
                var text = hasCode ? (Convert.ToString(storedCode, CultureInfo.InvariantCulture) ?? "").Trim() : "";
                var key = text.Length == 0 ? NoCode
                    : int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number.ToString(CultureInfo.InvariantCulture)
                    : text;
                var entry = Unplaced.TryGetValue(key, out var e) ? e : (Jobs: new HashSet<string>(StringComparer.OrdinalIgnoreCase), Amount: 0.0);
                entry.Jobs.Add(wbs1);
                Unplaced[key] = (entry.Jobs, entry.Amount + amount);
                if (!UnplacedByJob.TryGetValue(key, out var byJob)) UnplacedByJob[key] = byJob = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                byJob[wbs1] = byJob.GetValueOrDefault(wbs1) + amount;
            }
        }

        /// <summary>D06: what the two labour reads could not put in a column, for the Overview; null when nothing.</summary>
        /// <param name="isUsdJob">Row 2-5 (third review, 23 Dec): which jobs are US-dollar jobs. The cost of a code was one sum over
        /// Canadian and US dollar jobs, printed as one amount; it is one amount per currency. Null = no job is taken as US dollar.</param>
        internal static string? LaborCodeNote(LaborByCode hours, LaborByCode cost, Func<string, bool>? isUsdJob = null)
        {
            var codes = hours.Unplaced.Keys.Concat(cost.Unplaced.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
            if (codes.Count == 0) return null;
            var jobs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var parts = new List<string>();
            foreach (var c in codes)
            {
                var codeJobs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var hrs = 0.0; var amt = 0.0;
                if (hours.Unplaced.TryGetValue(c, out var h)) { codeJobs.UnionWith(h.Jobs); hrs = h.Amount; }
                var cad = 0.0; var usd = 0.0; var hasCad = false; var hasUsd = false;
                if (cost.Unplaced.TryGetValue(c, out var k))
                {
                    codeJobs.UnionWith(k.Jobs); amt = k.Amount;
                    if (isUsdJob is not null && cost.UnplacedByJob.TryGetValue(c, out var perJob))
                        foreach (var (job, a) in perJob)
                        {
                            if (isUsdJob(job)) { usd += a; hasUsd = true; }
                            else { cad += a; hasCad = true; }
                        }
                }
                string Money(double v) => v.ToString("N0", CultureInfo.CurrentCulture);
                var costText = hasCad && hasUsd ? $"CAD {Money(cad)} and USD {Money(usd)} of labour cost, each in its own currency"
                    : hasUsd ? $"USD {Money(usd)} of labour cost"
                    : hasCad ? $"CAD {Money(cad)} of labour cost"
                    : $"{Money(amt)} of labour cost";
                jobs.UnionWith(codeJobs);
                var name = string.Equals(c, LaborByCode.NoCode, StringComparison.OrdinalIgnoreCase) ? LaborByCode.NoCode : $"code {c}";
                parts.Add($"{name} ({hrs.ToString("N1", CultureInfo.CurrentCulture)} hours, {costText} as Deltek stores it, not converted, {codeJobs.Count} job(s))");
            }
            // "timesheet lines", not "hours or cost": a code is named even when its lines sum to zero, because the sum is over
            // every job and a zero can hide a plus on one job and a minus on another.
            return $"Labour codes: {jobs.Count} job(s) have timesheet lines on a labour code this screen has no column for. "
                + "They are left out of the hour and cost columns and of every figure built from them: " + string.Join("; ", parts) + ".";
        }

        private static bool TryParseLaborCode(object v, out int code)
        {
            code = 0;
            if (v is int i) { code = i; return true; }
            if (v is short s) { code = s; return true; }
            if (v is long l) { code = (int)l; return true; }
            var str = Convert.ToString(v, CultureInfo.InvariantCulture);
            return int.TryParse(str?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out code);
        }

        private static string MakeInListPlaceholders(int count)
            => string.Join(", ", Enumerable.Repeat("?", count));

        private static void AddInListParameters(OdbcCommand cmd, List<string> vals)
        {
            foreach (var v in vals)
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = v });
        }

        private static IEnumerable<List<T>> Chunk<T>(List<T> src, int size)
        {
            for (var i = 0; i < src.Count; i += size)
                yield return src.GetRange(i, Math.Min(size, src.Count - i));
        }

        // ── Peer-based budget estimation ────────────────────────────────────
        // Loads closed projects as a reference dataset, then uses median eng/draft
        // hours from similar peers (fee ±50%, same construction type / phase) instead
        // of the single-variable CalcBudget formula.

        // D18 (Ian 21 Dec, #157839): a peer's fee is fee + hourly billing in CAD, as the project it is compared with
        // (the Overview's totalFee, converted). It used to be the raw PR.Fee in the job's own currency, no hourly.
        private static List<PeerBudgetEstimator.PeerProject> LoadPeerProjectsSync(
            VpOdbcDsnFactory factory, string catalog, double usdToCadRate, CancellationToken ct)
        {
            var peers = new List<PeerBudgetEstimator.PeerProject>();
            var orgByWbs1 = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using var cn = factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (peers).", ex); }

            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = $@"
SELECT
    pr.WBS1,
    pr.Fee,
    pctf.CustProjectPhase,
    pctf.CustConstructionType,
    ISNULL(labor.EngHrs, 0) AS EngHrs,
    ISNULL(labor.DraftHrs, 0) AS DraftHrs,
    pctf.CustProjectCategory,
    pr.Org
FROM [{catalog}].dbo.PR pr
LEFT JOIN [{catalog}].dbo.ProjectCustomTabFields pctf
    ON pctf.WBS1 = pr.WBS1
   AND (pctf.WBS2 IS NULL OR LTRIM(RTRIM(pctf.WBS2)) = '')
   AND (pctf.WBS3 IS NULL OR LTRIM(RTRIM(pctf.WBS3)) = '')
LEFT JOIN (
    SELECT WBS1,
        SUM(CASE WHEN LaborCode IN ({LaborCodes.Engineering}, {LaborCodes.Checking}) THEN COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0) ELSE 0 END) AS EngHrs,
        SUM(CASE WHEN LaborCode = {LaborCodes.Drafting} THEN COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0) ELSE 0 END) AS DraftHrs
    FROM [{catalog}].dbo.tkDetail
    WHERE WBS1 NOT LIKE '[A-Z]%'
      AND WBS1 NOT LIKE '9[A-Z]%'
      AND WBS1 NOT LIKE '99%'
      AND COALESCE(LineItemApprovalStatus,'') <> 'R'
      AND {JobCostSql.NotAfterToday(DateTime.Today)}
    GROUP BY WBS1
) labor ON labor.WBS1 = pr.WBS1
WHERE (pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '') AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '')
  AND UPPER(LTRIM(RTRIM(pr.Status))) NOT IN ('A', 'ACTIVE')
  AND pr.WBS1 NOT LIKE '[A-Z]%'
  AND pr.WBS1 NOT LIKE '9[A-Z]%'
  AND pr.WBS1 NOT LIKE '99%'
  AND (ISNULL(labor.EngHrs, 0) + ISNULL(labor.DraftHrs, 0)) >= 50";

            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                var wbs1 = GetTrimmed(r, 0);
                if (string.IsNullOrWhiteSpace(wbs1)) continue;
                peers.Add(new PeerBudgetEstimator.PeerProject
                {
                    Wbs1 = wbs1,
                    Fee = GetDouble(r, 1),
                    Phase = GetTrimmed(r, 2),
                    ConstructionType = GetTrimmed(r, 3),
                    EngHrs = GetDouble(r, 4),
                    DraftHrs = GetDouble(r, 5),
                    ProjectCategory = GetTrimmed(r, 6),
                });
                orgByWbs1[wbs1] = GetTrimmed(r, 7);
            }

            // D18: the same hourly read and the same FX as the Overview's own rows (LoadHourlyRevenueSync, OrgFx).
            var hourly = peers.Count == 0
                ? new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                : LoadHourlyRevenueSync(factory, catalog, peers.Select(p => p.Wbs1).ToList(), ct);
            foreach (var p in peers)
            {
                var fee = p.Fee + (hourly.TryGetValue(p.Wbs1, out var h) ? h : 0.0);
                p.Fee = OrgFx.IsUsaOrg(orgByWbs1.GetValueOrDefault(p.Wbs1)) ? fee * usdToCadRate : fee;
            }
            // A closed job billed only by the hour (PR.Fee 0) is a peer too, as in Analytics (ProjectAnalyticsService); the
            // fee test is on fee + hourly.
            peers.RemoveAll(p => p.Fee <= 0);
            return peers;
        }

        internal sealed class ProjectBaseRow
        {
            public string Wbs1 { get; set; } = "";
            public string Name { get; set; } = "";
            public string Phase { get; set; } = "";
            public string Pm { get; set; } = "";
            public string DraftingManager { get; set; } = "";
            public string BillingManager { get; set; } = "";
            public double Gfa { get; set; }
            public double Fee { get; set; }
            public string ConstructionType { get; set; } = "";
            public string ProjectCategory { get; set; } = "";
            public string DraftingType { get; set; } = "";
            public bool IsOnHotlist { get; set; }
            public string Org { get; set; } = "";
            public string Stage { get; set; } = "";
            public string ChargeType { get; set; } = "";
        }
    }

    public sealed class FinancialsSnapshot
    {
        public DateTimeOffset RefreshedAt { get; set; }
        public FinancialsHeadlineKpis Headline { get; set; } = new();
        public List<FinancialsProjectRow> Rows { get; set; } = new();
        public List<ClientRollupRow> ClientRollups { get; set; } = new();
        /// <summary>The clients with a project that <see cref="ClientRollups"/> does not list, counted (row 10574).</summary>
        public ClientsLeftOut ClientsLeftOut { get; set; } = ClientsLeftOut.None;
        public List<RevenueMonthRow> RevenueHistory { get; set; } = new();
        // D16 (Codex 20 Dec): what the history could not place (calendar, unmapped periods, fallback end month); null when nothing.
        public string? RevenueHistoryNote { get; set; }
        public DateTime? MaxPostedPeriod { get; set; }
        // USD→CAD rate applied to USA-org rows when rolling into firmwide CAD-equivalent KPIs.
        public double UsdToCadRate { get; set; } = FxRates.UnloadedRate;
        // The one read of the US dollar rule this snapshot was built on: the screens take their rates and their words from it.
        public FxRates Fx { get; set; } = FxRates.Unloaded;
        // D12 (Codex 20 Dec): null when the In Collections split is known; otherwise why it is not (lookup failed / not configured).
        public string? CollectionsSplitUnknownReason { get; set; }
        // D06 (Codex 20 Dec): hours or cost on a labour code no column holds (a ninth code, no code, not a number); null when none.
        public string? LaborCodeNote { get; set; }
    }

    /// <summary>
    /// The clients the Clients screen does not list (D13: no fee, billing, pending billing or open AR on any job), with their
    /// projects. Live comparison, 22 Dec 2026 (row 10574): the tile read 1,137 beside Deltek's 1,477 clients with a project; the
    /// 340 between them held 5,867 projects, 180 active, and nothing said so.
    /// </summary>
    public sealed record ClientsLeftOut(int Clients, int Projects, int ActiveProjects)
    {
        public static ClientsLeftOut None { get; } = new(0, 0, 0);

        /// <summary>The line under the Total Clients figure, which is <paramref name="listed"/>; empty when nobody is left out.</summary>
        public string NotListedNote(int listed) => Clients <= 0 ? "" : string.Format(System.Globalization.CultureInfo.CurrentCulture,
            "{0:N0} of the {1:N0} clients with a project in Deltek; the other {2:N0} {3} not listed, because {4} {5:N0} project{6} ({7:N0} active) {8} no fee, no billing and no open AR",
            listed, listed + Clients, Clients, Clients == 1 ? "is" : "are", Clients == 1 ? "its" : "their", Projects, Projects == 1 ? "" : "s", ActiveProjects, Projects == 1 ? "has" : "have");
    }

    /// <summary>
    /// One month of historical or forecast revenue. Used to drive the Revenue Forecast section.
    /// IsActual = true for historical months (invoices, LedgerAR); false for forecast months.
    /// IsPartial = true when the month is in the historical window but its revenue is suspiciously
    /// low compared to historical median, indicating Deltek hasn't finished posting it yet.
    /// </summary>
    public sealed class RevenueMonthRow
    {
        public DateTime MonthStart { get; set; }
        public string Label => MonthStart.ToString("MMM yy");
        public double Revenue { get; set; }
        public bool IsActual { get; set; }
        public bool IsPartial { get; set; }
    }

    /// <summary>
    /// One project row inside a ClientRollupRow. Independent of FinancialsProjectRow because
    /// the client portfolio loads ALL projects (active + closed) without the per-project hour
    /// detail loaded for the active grid.
    /// </summary>
    public sealed class ClientProjectRow
    {
        public string Wbs1 { get; set; } = "";
        public string Name { get; set; } = "";
        public string Phase { get; set; } = "";
        public string Status { get; set; } = "";
        public bool IsActive { get; set; }
        public DateTime? OpenDate { get; set; }
        public DateTime? CloseDate { get; set; }
        public double Fee { get; set; }
        public double HourlyRevenue { get; set; }
        /// <summary>The fixed fee plus the hourly work; <see cref="JobFee"/>.</summary>
        public double FeeBeforeOverage => Fee + HourlyRevenue;
        public double TotalFee => JobFee.Total(FeeBeforeOverage, FeeBilledWithUnposted);
        public double FeeBilled { get; set; }
        public double UnpostedFeeBilled { get; set; }
        public double FeeBilledWithUnposted => FeeBilled + UnpostedFeeBilled;
        public double Outstanding { get; set; }
        public double Outstanding90Plus { get; set; }
        // Phase 12-5b: portion of Outstanding tied to invoices on a non-Resolved
        // Mcp.CollectionsCase. Stays at 0 when MCP isn't configured / unreachable
        // and Outstanding carries the legacy total; OutstandingRegular falls
        // back to Outstanding in that case via the computed property.
        public double OutstandingInCollections { get; set; }
        public double OutstandingRegular => Outstanding - OutstandingInCollections;
        // 2026-05 follow-up: Aged90+ split mirrors the Outstanding split so the
        // headline tile can show "Active 90+" cleanly without re-deriving it
        // from collections-tagged invoice ages downstream.
        public double Outstanding90PlusInCollections { get; set; }
        public double Outstanding90PlusRegular => Outstanding90Plus - Outstanding90PlusInCollections;
        // Step 3: lifetime per-project profitability inputs (from PRSummaryMain
        // SpentLab/SpentCons). FX-converted at read time so they aggregate
        // cleanly into ClientRollupRow.LifetimeDirectLaborCost / LifetimeSubconsultantCost.
        public double DirectLaborCost { get; set; }
        public double SubconsultantCost { get; set; }
        public double OverheadRate { get; set; } = FinancialsOverheadRate.Default;
        public double AllocatedOverhead => DirectLaborCost * OverheadRate;
        public double Multiplier => DirectLaborCost > AnalyticsThresholds.RoundingDollarFloor
            ? FeeBilledWithUnposted / DirectLaborCost : 0.0;
        public double ProfitDollars => JobProfit.Of(FeeBilledWithUnposted, DirectLaborCost, SubconsultantCost, OverheadRate);
        public double Margin => JobProfit.Margin(ProfitDollars, FeeBilledWithUnposted);
        public string MultiplierTier =>
            DirectLaborCost <= AnalyticsThresholds.RoundingDollarFloor ? "NoData" :
            Multiplier < 2.0 ? "Critical" :
            Multiplier < 3.0 ? "AtRisk" :
            "Healthy";
        public string MarginTier =>
            FeeBilledWithUnposted <= AnalyticsThresholds.RoundingDollarFloor ? "NoData" :
            Margin < 0.0 ? "Critical" :
            Margin < 0.10 ? "AtRisk" :
            "Healthy";
        public double PercentBilled => Math.Abs(TotalFee) > AnalyticsThresholds.RoundingDollarFloor ? FeeBilled / TotalFee : 0;
        public double PercentBilledWithUnposted => Math.Abs(TotalFee) > AnalyticsThresholds.RoundingDollarFloor ? FeeBilledWithUnposted / TotalFee : 0;
        public string PercentBilledWithUnpostedText => PercentText.Share(PercentBilledWithUnposted, TotalFee);
        public bool   HasUnpostedBilling => UnpostedBilling.Has(UnpostedFeeBilled);
        public bool   HasCollectionsExposure => OutstandingInCollections > AnalyticsThresholds.RoundingDollarFloor;
        // D11 (Codex 20 Dec): a row for invoices on a job now owned by another client; it adds AR only, no fee or count.
        public bool   IsReceivableOnly { get; set; }
        /// <summary>A5: the job's first invoice, and the later of its last invoice and last time entry (JobActivitySet).</summary>
        public DateTime? FirstInvoiceDate { get; set; }
        public DateTime? LastWorkDate { get; set; }
        // D12 (Codex 20 Dec): false when the collections lookup failed or is not configured; the split is then shown
        // as "unknown", never as all-regular AR.
        public bool   CollectionsSplitKnown { get; set; } = true;
        public string OutstandingRegularDisplay => CollectionsSplitKnown ? OutstandingRegular.ToString("C0", CultureInfo.CurrentCulture) : "unknown";
        public string OutstandingInCollectionsDisplay => CollectionsSplitKnown ? OutstandingInCollections.ToString("C0", CultureInfo.CurrentCulture) : "unknown";
    }

    /// <summary>
    /// Aggregated lifetime metrics for a single client across ALL their projects (active + closed).
    /// Loaded independently of the active-projects-only snapshot that drives the project grid.
    /// </summary>
    public sealed class ClientRollupRow
    {
        public string ClientId { get; set; } = "";
        public string ClientName { get; set; } = "";
        public int ProjectCount { get; set; }
        public int ActiveProjectCount { get; set; }
        public double LifetimeFee { get; set; }
        public double LifetimeBilled { get; set; }
        public double LifetimeUnpostedBilled { get; set; }
        public double LifetimeBilledWithUnposted => LifetimeBilled + LifetimeUnpostedBilled;
        public double Outstanding { get; set; }
        public double Outstanding90Plus { get; set; }
        // Phase 12-5b: parallel split of Outstanding for the Clients view.
        // Derived as the sum of project-level OutstandingInCollections during
        // rollup; falls through to 0 when MCP isn't configured.
        public double OutstandingInCollections { get; set; }
        public double OutstandingRegular => Outstanding - OutstandingInCollections;
        // 2026-05 follow-up: Aged90+ split.
        public double Outstanding90PlusInCollections { get; set; }
        public double Outstanding90PlusRegular => Outstanding90Plus - Outstanding90PlusInCollections;
        public bool   HasCollectionsExposure => OutstandingInCollections > AnalyticsThresholds.RoundingDollarFloor;
        // D12 (Codex 20 Dec): false when the collections lookup failed or is not configured; the split is then shown
        // as "unknown", never as all-regular AR.
        public bool   CollectionsSplitKnown { get; set; } = true;
        public string OutstandingRegularDisplay => CollectionsSplitKnown ? OutstandingRegular.ToString("C0", CultureInfo.CurrentCulture) : "unknown";
        public string OutstandingInCollectionsDisplay => CollectionsSplitKnown ? OutstandingInCollections.ToString("C0", CultureInfo.CurrentCulture) : "unknown";
        public string Outstanding90PlusRegularDisplay => CollectionsSplitKnown ? Outstanding90PlusRegular.ToString("C0", CultureInfo.CurrentCulture) : "unknown";
        public string Outstanding90PlusInCollectionsDisplay => CollectionsSplitKnown ? Outstanding90PlusInCollections.ToString("C0", CultureInfo.CurrentCulture) : "unknown";
        public bool   ShowCollectionsLine => !PausedFeatures.Collections && (HasCollectionsExposure || !CollectionsSplitKnown);
        // Step 3: lifetime profitability — sums of project-level direct labor
        // and supplier costs across every project we ever did with this
        // client. Multiplier has the form of the firm-wide Net Multiplier on
        // the Executive Summary at the client-portfolio level.
        public double LifetimeDirectLaborCost { get; set; }
        public double LifetimeSubconsultantCost { get; set; }
        public double OverheadRate { get; set; } = FinancialsOverheadRate.Default;
        public double LifetimeAllocatedOverhead => LifetimeDirectLaborCost * OverheadRate;
        public double LifetimeMultiplier => LifetimeDirectLaborCost > AnalyticsThresholds.RoundingDollarFloor
            ? LifetimeBilledWithUnposted / LifetimeDirectLaborCost : 0.0;
        public double LifetimeProfitDollars => JobProfit.Of(LifetimeBilledWithUnposted, LifetimeDirectLaborCost, LifetimeSubconsultantCost, OverheadRate);
        public double LifetimeMargin => JobProfit.Margin(LifetimeProfitDollars, LifetimeBilledWithUnposted);
        public string LifetimeMultiplierTier =>
            LifetimeDirectLaborCost <= AnalyticsThresholds.RoundingDollarFloor ? "NoData" :
            LifetimeMultiplier < 2.0 ? "Critical" :
            LifetimeMultiplier < 3.0 ? "AtRisk" :
            "Healthy";
        public string LifetimeMarginTier =>
            LifetimeBilledWithUnposted <= AnalyticsThresholds.RoundingDollarFloor ? "NoData" :
            LifetimeMargin < 0.0 ? "Critical" :
            LifetimeMargin < 0.10 ? "AtRisk" :
            "Healthy";
        public DateTime? FirstProjectDate { get; set; }
        public DateTime? LastActivityDate { get; set; }
        public double LargestProjectFee { get; set; }
        public List<ClientProjectRow> Projects { get; set; } = new();

        public double PercentBilled => Math.Abs(LifetimeFee) > AnalyticsThresholds.RoundingDollarFloor ? LifetimeBilled / LifetimeFee : 0;
        public double PercentBilledWithUnposted => Math.Abs(LifetimeFee) > AnalyticsThresholds.RoundingDollarFloor ? LifetimeBilledWithUnposted / LifetimeFee : 0;
        public string PercentBilledWithUnpostedText => PercentText.Share(PercentBilledWithUnposted, LifetimeFee);
        public bool   HasUnpostedBilling => UnpostedBilling.Has(LifetimeUnpostedBilled);
        public double AvgFeePerProject => ProjectCount > 0 ? LifetimeFee / ProjectCount : 0;
        /// <summary>A12: the client's records with no fee and no billing; they are projects in Deltek and not work won.</summary>
        public int WorthlessProjectCount { get; set; }
        public int ValuedProjectCount => ProjectCount - WorthlessProjectCount;
        /// <summary>A12: more than one job with a fee or a billing.</summary>
        public bool IsRepeatClient => ValuedProjectCount > 1;
        /// <summary>D12 (third review): the client has an open invoice, a fee, a billing or a pending billing on some job, noted before
        /// the amounts are netted; the Clients list keeps a client on this, so one whose items net to zero is still listed.</summary>
        public bool HasItemBeforeNetting { get; set; }
        /// <summary>Row 2-13 (third review): open invoices with no due date and no invoice date, and their amount (CAD): of unknown age,
        /// in no "over 90 days" figure.</summary>
        public int UndatedOpenInvoiceCount { get; set; }
        public double UndatedOpenAr { get; set; }
        public double YearsAsClient => FirstProjectDate.HasValue
            ? Math.Max(0, (DateTime.Today - FirstProjectDate.Value).TotalDays / 365.25)
            : 0;
        /// <summary>A5: a client KOR has billed, with no time booked and no invoice on any of its jobs in the last 12 months.
        /// An active status in Deltek does not make a client warm, and a missing date does not hide one.</summary>
        public bool IsCold => Math.Abs(LifetimeBilledWithUnposted) > AnalyticsThresholds.RoundingDollarFloor
            && !(LastActivityDate >= DateTime.Today.AddMonths(-12));
        public const string ColdRule = "A client KOR has billed, with no time booked and no invoice on any of its jobs in the last 12 months. " + FinancialCaveats.NoActivityDateIsCold;   // row 2-37
        public const string TenureRule = "Time since the client's first invoice or first project opened, whichever is earlier";
        public const string LastActivityRule = "The last time entry or invoice on any of the client's jobs";
        /// <summary>Has significant aged AR (>$5K at 90+ days).</summary>
        public bool HasArRisk => Outstanding90Plus > 5000;
        public string TenureDisplay => YearsAsClient >= 1
            ? $"{YearsAsClient:N1} yr"
            : YearsAsClient > 0 ? $"{YearsAsClient * 12:N0} mo" : "—";
        public string LastActivityDisplay => LastActivityDate.HasValue
            ? LastActivityDate.Value.ToString("MMM yyyy")
            : "—";
    }

    public enum HotlistSyncState
    {
        Idle,
        Pending,
        Error
    }

    public sealed class FinancialsProjectRow : System.ComponentModel.INotifyPropertyChanged
    {
        /// <summary>A4: PR.Stage and PR.ChargeType, which say whether an active job is won work, a pursuit, promotional or overhead.</summary>
        public string Stage { get; set; } = "";
        public string ChargeType { get; set; } = "";
        /// <summary>A10: the later of the job's last invoice and last time entry; null when it has neither.</summary>
        public DateTime? LastActivity { get; set; }
        public string Wbs1 { get; set; } = "";
        public string Name { get; set; } = "";
        public string Phase { get; set; } = "";
        public string Pm { get; set; } = "";
        public string DraftingManager { get; set; } = "";
        public string BillingManager { get; set; } = "";
        public string ConstructionType { get; set; } = "";
        public string ProjectCategory { get; set; } = "";
        public string DraftingType { get; set; } = "";
        public string ClientId { get; set; } = "";
        public string ClientName { get; set; } = "";
        // PR.Org bucket — "USA" rows are FX-converted to CAD-equivalent in firmwide rollups.
        // The amounts of this row are in the job's own currency; what a screen SHOWS is the ...Cad figures below.
        public string Org { get; set; } = "";

        // ── What the Overview grid and the project detail show (finding 7, row 10464): CAD on every row. The grid showed USA jobs
        //    in USD under a plain dollar sign, so its Total Fee column added up to 31.64M under a header of 32.94M. ──
        /// <summary>The rate the snapshot was built with.</summary>
        public double UsdToCadRate { get; set; } = FxRates.UnloadedRate;
        public double Fx => OrgFx.IsUsaOrg(Org) ? UsdToCadRate : 1.0;
        // The one read of the US dollar rule this row was converted on (set by the snapshot load); null on a row built by hand.
        public FxRates? Rates { get; set; }
        /// <summary>D87 (third review): the target fee per hour this row's budgets were built with (set by the snapshot load); 0 on a row
        /// built by hand. The detail page reads it, not the rate typed since.</summary>
        public double TargetBillingRate { get; set; }
        public double TotalFeeCad => TotalFee * Fx;
        public double FeeBilledCad => FeeBilledWithUnposted * Fx;
        public double SupplierCostCad => SubconsultantCost * Fx;
        public double ProfitCad => ProfitDollars * Fx;
        public double FeePerHoursCad => FeePerHours * Fx;
        public double BilledPerHoursCad => BilledPerHoursWithUnposted * Fx;

        public double Gfa { get; set; }
        public double Fee { get; set; }
        public double HourlyRevenue { get; set; }
        /// <summary>PM Tools R21: fee under the template's "X" extra phases plus hourly billing on X elements (LoadFeeSplitSync).</summary>
        public double ExtraFee { get; set; }
        /// <summary>PM Tools R25: hours at each person's charge-out rate, SUM(tkDetail.BillExt).</summary>
        public double EarnedFee { get; set; }
        /// <summary>The fixed fee plus the hourly work; <see cref="JobFee"/>.</summary>
        public double FeeBeforeOverage => Fee + HourlyRevenue;
        public double TotalFee => JobFee.Total(FeeBeforeOverage, FeeBilledWithUnposted);
        public double FeeBilled { get; set; }
        public double UnpostedFeeBilled { get; set; }
        public double FeeBilledWithUnposted => FeeBilled + UnpostedFeeBilled;
        public double SubconsultantCost { get; set; }
        public double PercentBilled { get; set; }
        public double PercentBilledWithUnposted => Math.Abs(TotalFee) > AnalyticsThresholds.RoundingDollarFloor ? FeeBilledWithUnposted / TotalFee : 0;
        public string PercentBilledWithUnpostedText => PercentText.Share(PercentBilledWithUnposted, TotalFee);
        public bool   HasUnpostedBilling => UnpostedBilling.Has(UnpostedFeeBilled);

        public double EngHrs { get; set; }
        public double DraftHrs { get; set; }
        public double InspHrs { get; set; }
        public double DocPrepHrs { get; set; }
        public double GenHrs { get; set; }
        public double AdminHrs { get; set; }
        public double NonBillHrs { get; set; }
        public double EngLaborCost { get; set; }
        public double DraftLaborCost { get; set; }
        public double InspLaborCost { get; set; }
        public double DocPrepLaborCost { get; set; }
        public double GenLaborCost { get; set; }
        public double AdminLaborCost { get; set; }
        public double NonBillLaborCost { get; set; }

        // ── Per-project profitability (derived; matches firm-wide Net Multiplier
        //    convention on the job's own to-date figures; the Exec Summary tile is trailing 12 months). ──

        /// <summary>
        /// Direct labor cost charged to this project — the sum of per-laborcode costs
        /// for codes 10-60 (Eng, Draft, Inspection, DocPrep, General). Admin (70) and
        /// NonBillable (80) are firm overhead and excluded; including them would make
        /// per-project multipliers diverge from the firm-wide Net Multiplier definition.
        /// </summary>
        public double TotalDirectLaborCost => EngLaborCost + DraftLaborCost + InspLaborCost
                                            + DocPrepLaborCost + GenLaborCost + EarlierLaborCost;

        /// <summary>Labour Deltek posted before its timesheets begin in January 2019; a single total, with no labor codes.</summary>
        public double EarlierLaborCost { get; set; }
        /// <summary>How many of the job's Deltek postings before 2019 hold labour (the same read, JobCostSql.LaborBeforeTimesheetsPerWbs1).</summary>
        public int EarlierLaborRows { get; set; }
        /// <summary>The job had labour before 1 January 2019, so its hours are short: no dollars per hour (HistoricalProjectRow.RateRule).</summary>
        public bool HoursIncomplete => EarlierLaborRows > 0;
        public string? RateReason => HoursIncomplete ? Kor.Operations.PMTools.HistoricalProjectRow.RateRule : null;

        /// <summary>
        /// Firm overhead multiplier on direct labor (e.g. 1.65 means $1.65
        /// of overhead per $1 of direct labor). Set by the loader from
        /// Financials.PnL.OverheadRate; defaults to 1.65 if unset.
        /// </summary>
        public double OverheadRate { get; set; } = FinancialsOverheadRate.Default;

        /// <summary>
        /// Overhead allocated to this project = TotalDirectLaborCost * OverheadRate.
        /// This is the standard firmwide rate allocation used when no fair
        /// per-project overhead measurement exists.
        /// </summary>
        public double AllocatedOverhead => TotalDirectLaborCost * OverheadRate;

        /// <summary>
        /// Project Multiplier = FeeBilledWithUnposted / TotalDirectLaborCost. Mirrors
        /// the firm-wide Net Multiplier at the project level. Industry convention: ≥3.0
        /// is healthy; ≤2.0 is bleeding. Returns 0 when DLC is below the rounding floor
        /// (avoids spurious infinities on projects that haven't booked time yet).
        /// </summary>
        public double Multiplier => TotalDirectLaborCost > AnalyticsThresholds.RoundingDollarFloor
            ? FeeBilledWithUnposted / TotalDirectLaborCost : 0.0;

        /// <summary>
        /// Project NET profit dollars = FeeBilledWithUnposted - TotalDirectLaborCost
        /// - SubconsultantCost - AllocatedOverhead. Negative means the project
        /// is losing money once overhead is allocated, even if pre-overhead
        /// gross margin was positive.
        /// </summary>
        public double ProfitDollars => JobProfit.Of(FeeBilledWithUnposted, TotalDirectLaborCost, SubconsultantCost, OverheadRate);

        /// <summary>
        /// Project NET margin % = ProfitDollars / FeeBilledWithUnposted, where
        /// ProfitDollars is overhead-inclusive. Industry-typical net margin:
        /// 10% healthy, 0-10% mediocre, less than 0% loss.
        /// </summary>
        public double Margin => JobProfit.Margin(ProfitDollars, FeeBilledWithUnposted);

        // ── Tier strings — drive the small inline badges on the project grid.
        //    Kept as strings so XAML DataTriggers can match without converters.
        //    Thresholds: industry-standard >=3.0 multiplier; margin tiers use
        //    overhead-inclusive net margin convention.

        /// <summary>"NoData" / "Critical" / "AtRisk" / "Healthy" — drives the Multiplier-cell badge.</summary>
        public string MultiplierTier =>
            TotalDirectLaborCost <= AnalyticsThresholds.RoundingDollarFloor ? "NoData" :
            Multiplier < 2.0 ? "Critical" :
            Multiplier < 3.0 ? "AtRisk" :
            "Healthy";

        /// <summary>"NoData" / "Critical" / "AtRisk" / "Healthy" - drives the Margin-cell badge.
        /// Thresholds reflect AEC industry net margin: 10% healthy, 0-10%
        /// AtRisk, less than 0% Critical.</summary>
        public string MarginTier =>
            FeeBilledWithUnposted <= AnalyticsThresholds.RoundingDollarFloor ? "NoData" :
            Margin < 0.0 ? "Critical" :
            Margin < 0.10 ? "AtRisk" :
            "Healthy";

        public double DraftBudget { get; set; }
        public double EngBudget { get; set; }
        public string DraftBudgetText => PercentText.BudgetHours(DraftBudget);
        public string EngBudgetText => PercentText.BudgetHours(EngBudget);
        public double DraftPercent { get; set; }
        public double EngPercent { get; set; }
        /// <summary>Row 10572, item 10: what the Overview shows. A job with no budget read 0% (6 of the 60 hot-list jobs when counted
        /// on 22 Dec 2026), as if no hours were spent; it is a dash, as on the capacity grids (PmProjectRow.EngPercentText).</summary>
        public string DraftPercentText => UtilizationRow.HasHoursBudget(DraftBudget) ? PercentText.Of(DraftPercent) : "—";
        public string EngPercentText => UtilizationRow.HasHoursBudget(EngBudget) ? PercentText.Of(EngPercent) : "—";
        public double FeePerHours { get; set; }
        public double BilledPerHours { get; set; }
        public double BilledPerHoursWithUnposted { get; set; }

        /// <summary>
        /// Delivery confidence result computed once by <see cref="FinancialsService"/>.
        /// Row models (PmProjectRow, UtilizationRow, DraftUtilizationRow) read this
        /// instead of re-running the calculator, reducing 3× work to 1×.
        /// </summary>
        public int TotalInspections { get; set; }
        public int LastMonthInspections { get; set; }

        /// <summary>Row 2454: this WBS1's "Inspections included in fee", by InspectionAllowanceRules; null when it
        /// could not be read. Carried for the project detail page; no grid column shows it.</summary>
        public Kor.Operations.PMTools.InspectionAllowance? InspectionAllowance { get; set; }

        /// <summary>Number of peer projects used for budget estimate (0 = formula fallback).</summary>
        public int BudgetPeerCount { get; set; }
        public string BudgetSource { get; set; } = BudgetSources.Formula;

        internal DeliveryConfidenceCalculator.Result? DeliveryResult { get; set; }
        public string HealthStatus => DeliveryResult?.Status ?? "High Confidence";

        // ── Hotlist (CustWatchlist) — only INPC members to support optimistic-UI toggling ──
        private bool _isOnHotlist;
        public bool IsOnHotlist
        {
            get => _isOnHotlist;
            set
            {
                if (_isOnHotlist == value) return;
                _isOnHotlist = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(IsOnHotlist)));
            }
        }

        private HotlistSyncState _hotlistSyncState;
        public HotlistSyncState HotlistSyncState
        {
            get => _hotlistSyncState;
            set
            {
                if (_hotlistSyncState == value) return;
                _hotlistSyncState = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(HotlistSyncState)));
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(IsHotlistSyncing)));
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(HasHotlistError)));
            }
        }

        private string? _hotlistSyncError;
        public string? HotlistSyncError
        {
            get => _hotlistSyncError;
            set
            {
                if (_hotlistSyncError == value) return;
                _hotlistSyncError = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(HotlistSyncError)));
            }
        }

        public bool IsHotlistSyncing => _hotlistSyncState == HotlistSyncState.Pending;
        public bool HasHotlistError => _hotlistSyncState == HotlistSyncState.Error;

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }
}
