#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using ClosedXML.Excel;
using Kor.Operations.Core;
using Kor.Operations.Data;
using Kor.Operations.App.Options;
namespace Kor.Operations.Financials
{
    public sealed class FinancialsViewModel : ObservableObject, Kor.Operations.Services.IAiContextProvider
    {
        private readonly FinancialsService _svc;
        private readonly SqlFinancialPortfolioSnapshotStore _portfolioStore;
        internal DeltekOdbcOptions? _odbcOptions;
        internal FinancialsOptions? _financialsOptions;
        public ExecutiveSummaryViewModel ExecutiveSummary { get; }
        public PartnerFinancialsViewModel PartnerFinancials { get; }
        private bool _isLoading;
        private bool _isExporting;
        private string _errorMessage = "";
        private DateTimeOffset? _lastRefreshed;
        private FinancialsHeadlineKpis _headline = new();
        private int _sectionIndex;
        private string _selectedUtilizationPm = "All";
        private string _selectedUtilizationRisk = "All";
        private string _utilizationSearchText = "";
        private int _capacityRiskViewIndex;
        private bool _showWatchlistOnly = true;
        private double _engRate = 474;
        private double _draftRate = 655;
        private double _targetBilling = 185;
        private bool _useTargetRateBudget = true;   // default to Target Rate formula (peer-median retired as default — see DeltekOdbcOptions.UseTargetRateBudget)
        // D05 (Codex 20 Dec): the method the rows on screen were built with (the "Now:" line); _useTargetRateBudget
        // is only the choice in the panel until Recalculate applies it.
        private bool _appliedTargetRateBudget = true;
        // R4c (second review 21 Dec): the rates those rows were built with. Recalculate writes the typed rates to the shared
        // options before it loads; a load that fails puts these back, so project detail and PM Tools keep the shown rates.
        private (double Eng, double Draft, double Target)? _appliedRates;
        // D102: null = not known (never counted, or counted in the other scope since), so "(0)" means a real zero.
        private int? _watchlistCount;
        private int? _allActiveCount;
        // D01: every refresh gets a number; only the newest one is put on screen. _shownWatchlistOnly is the scope of
        // the rows on screen (null before the first successful load).
        private int _requestVersion;
        private bool? _shownWatchlistOnly;
        private bool _hasLoaded;

        public ObservableCollection<FinancialsProjectRow> Rows { get; } = new();
        public ObservableCollection<UtilizationRow> UtilizationRows { get; } = new();
        public ObservableCollection<DraftUtilizationRow> DraftUtilizationRows { get; } = new();
        public ObservableCollection<ClientRollupRow> ClientRows { get; } = new();
        public ICollectionView ClientView { get; }
        private string _clientSearchText = "";
        private ClientRollupRow? _selectedClient;
        // Selected project row in the Active Projects DataGrid — TwoWay-bound
        // from FinancialsWindow.xaml so the AI bar's BuildLocalContext can
        // emit "user is asking about THIS project" when an engineer clicks
        // a row and asks a follow-up. Null when nothing is selected.
        private FinancialsProjectRow? _selectedProject;
        public string ClientSearchText
        {
            get => _clientSearchText;
            set { if (SetField(ref _clientSearchText, value)) { ClientView.Refresh(); OnPropertyChanged(nameof(ClientCountDisplay)); } }
        }
        public ClientRollupRow? SelectedClient
        {
            get => _selectedClient;
            set
            {
                if (!SetField(ref _selectedClient, value)) return;
                OnPropertyChanged(nameof(SelectedClientHasValue));
                _ = LoadSelectedClientFxSplitAsync(value);
            }
        }

        // Row 10572, part 10: the opened client's billed to date also shows its US dollars by the year invoiced, read on demand
        // for this one client's jobs. Empty for a client with no US-dollar job.
        private string _selectedClientFxSplit = "";
        public string SelectedClientFxSplit
        {
            get => _selectedClientFxSplit;
            private set { if (SetField(ref _selectedClientFxSplit, value)) OnPropertyChanged(nameof(SelectedClientFxSplitVisibility)); }
        }
        public Visibility SelectedClientFxSplitVisibility => string.IsNullOrWhiteSpace(_selectedClientFxSplit) ? Visibility.Collapsed : Visibility.Visible;

        /// <summary>The jobs whose billed to date the split of a client covers: the jobs its Lifetime Billed counts. A row
        /// listed only because the client is owed on ANOTHER client's job (IsReceivableOnly) adds nothing to Lifetime Billed,
        /// so it is left out here too, or the split's total would exceed the figure beside it (second review 22 Dec, B2).</summary>
        internal static IReadOnlyList<string> BilledJobsOf(ClientRollupRow client)
            => client.Projects.Where(p => !p.IsReceivableOnly).Select(p => p.Wbs1).ToList();

        internal async Task LoadSelectedClientFxSplitAsync(ClientRollupRow? client)
        {
            SelectedClientFxSplit = "";
            if (client is null || BilledJobsOf(client).Count == 0) return;
            try
            {
                // Row 2-2 (third review): at the rates the client's figures were converted at, not at whatever the service read last.
                var text = await _svc.BilledSplitTextAsync(BilledJobsOf(client), CancellationToken.None, LastSnapshot?.Fx).ConfigureAwait(true);
                if (ReferenceEquals(_selectedClient, client)) SelectedClientFxSplit = text;   // a slower answer for a client no longer open is dropped
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "The US dollar split by year could not be shown for client {Client}.", client.ClientId);
            }
        }
        public bool SelectedClientHasValue => _selectedClient != null;

        public FinancialsProjectRow? SelectedProject
        {
            get => _selectedProject;
            set { if (SetField(ref _selectedProject, value)) OnPropertyChanged(nameof(SelectedProjectHasValue)); }
        }
        public bool SelectedProjectHasValue => _selectedProject != null;
        public string ClientCountDisplay
        {
            get
            {
                // A row with no project is a client only owed on another client's job (or with nothing but AR): listed, said apart.
                var visible = ClientView?.Cast<ClientRollupRow>().ToList() ?? new List<ClientRollupRow>();
                var arOnly = visible.Count(c => c.ProjectCount == 0);
                if (!_hasLoaded && visible.Count == 0) return ""; // not "0 clients" before a load has finished
                // Row 10572, item 9: the tiles are computed from every client and do not follow the search, so the line says so while one is typed.
                var all = ClientsTotalCount;
                var searching = (_clientSearchText ?? "").Trim().Length > 0
                    ? $" found by the search (the tiles count all {all:N0} client{(all == 1 ? "" : "s")}, not only those found)" : "";
                return $"{visible.Count - arOnly:N0} client{(visible.Count - arOnly == 1 ? "" : "s")}" + (arOnly > 0 ? $" and {arOnly:N0} with open AR but no project of their own" : "") + searching;
            }
        }

        // ── Portfolio-level KPIs (computed from full ClientRows, not the filtered view) ──
        // R5a (second review 21 Dec): a client is one with a project; a row that only holds AR is not counted.
        public int ClientsTotalCount => ClientRows.Count(c => c.ProjectCount > 0);
        /// <summary>Row 10574 (22 Dec): the clients with a project that are not listed, said under the figure with their count.</summary>
        public ClientsLeftOut ClientsLeftOut { get; private set; } = ClientsLeftOut.None;
        public string ClientsLeftOutNote => ClientsLeftOut.NotListedNote(ClientsTotalCount);
        public Visibility ClientsLeftOutNoteVisibility => ClientsLeftOutNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        public int ClientsRepeatCount => ClientRows.Count(c => c.IsRepeatClient);
        /// <summary>A12: the clients with a job that has a fee or a billing; the base of the repeat share.</summary>
        public int ClientsWithValuedJobCount => ClientRows.Count(c => c.ValuedProjectCount > 0);
        public double ClientsRepeatPercent => ClientsWithValuedJobCount > 0
            ? (double)ClientsRepeatCount / ClientsWithValuedJobCount : 0;
        /// <summary>Row 2-8 (third review, 23 Dec): what the screen shows for the two shares: a dash when there is nothing to divide
        /// by (no client with a valued job; no lifetime fee). They read "0%" of nothing.</summary>
        public string ClientsRepeatPercentText => PercentText.Share(ClientsRepeatPercent, ClientsWithValuedJobCount);
        public string TopClientPercentOfTotalText => PercentText.Share(TopClientPercentOfTotal, ClientsLifetimeFee > 0 ? ClientsLifetimeFee : 0);

        /// <summary>Row 2-13 (third review): open invoices that hold neither a due date nor an invoice date, said under the AR
        /// figure: their age is unknown, so they are in no "over 90 days" figure. Empty when there is none.</summary>
        public string ClientsUndatedArNote
        {
            get
            {
                var count = ClientRows.Sum(c => c.UndatedOpenInvoiceCount);
                return count <= 0 ? "" : string.Format(CultureInfo.CurrentCulture,
                    "{0:N0} open invoice{1} ({2:C0}) {3} no due date and no invoice date: of unknown age, and in no \"over 90 days\" figure.",
                    count, count == 1 ? "" : "s", ClientRows.Sum(c => c.UndatedOpenAr), count == 1 ? "has" : "have");
            }
        }
        public Visibility ClientsUndatedArNoteVisibility => ClientsUndatedArNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        public double ClientsLifetimeFee => ClientRows.Sum(c => c.LifetimeFee);
        /// <summary>R5d: unposted invoices included, as in each client's own Billed.</summary>
        public double ClientsLifetimeBilled => ClientRows.Sum(c => c.LifetimeBilledWithUnposted);
        public double ClientsOutstanding => ClientRows.Sum(c => c.Outstanding);
        public double ClientsOutstanding90Plus => ClientRows.Sum(c => c.Outstanding90Plus);
        // 2026-05 follow-up: Active vs In-Collections AR split for the headline
        // tile — leadership wanted the legal-limbo bucket called out separately
        // from actively-recoverable AR rather than mashed into a single number.
        // Falls through to ClientsOutstanding / 90+ when MCP isn't configured.
        public double ClientsOutstandingInCollections => ClientRows.Sum(c => c.OutstandingInCollections);
        public double ClientsOutstandingRegular => ClientRows.Sum(c => c.OutstandingRegular);
        public double ClientsOutstanding90PlusInCollections => ClientRows.Sum(c => c.Outstanding90PlusInCollections);
        public double ClientsOutstanding90PlusRegular => ClientRows.Sum(c => c.Outstanding90PlusRegular);
        public bool   ClientsHasCollectionsExposure => ClientsOutstandingInCollections > 0.5;
        // D12 (Codex 20 Dec): when the collections lookup failed, the split is "unknown" (with why), not all-active AR.
        public string? ClientsCollectionsSplitUnknownReason { get; private set; }
        public bool   ClientsCollectionsSplitKnown => ClientsCollectionsSplitUnknownReason is null;
        public string ClientsOutstandingRegularDisplay => ClientsCollectionsSplitKnown
            ? ClientsOutstandingRegular.ToString("C0", CultureInfo.CurrentCulture) : "unknown";
        public string ClientsOutstanding90PlusRegularDisplay => ClientsCollectionsSplitKnown
            ? ClientsOutstanding90PlusRegular.ToString("C0", CultureInfo.CurrentCulture) : "unknown";
        public string ClientsOutstanding90PlusInCollectionsDisplay => ClientsCollectionsSplitKnown
            ? ClientsOutstanding90PlusInCollections.ToString("C0", CultureInfo.CurrentCulture) : "unknown";
        public string ClientsOutstandingInCollectionsDisplay => ClientsCollectionsSplitKnown
            ? ClientsOutstandingInCollections.ToString("C0", CultureInfo.CurrentCulture)
            : $"unknown: {ClientsCollectionsSplitUnknownReason}. Total open AR {ClientsOutstanding.ToString("C0", CultureInfo.CurrentCulture)}";
        public bool   ClientsCollectionsBlockVisible => !PausedFeatures.Collections && (ClientsHasCollectionsExposure || !ClientsCollectionsSplitKnown);
        public int ClientsAtRiskCount => ClientRows.Count(c => c.HasArRisk);
        public int ClientsColdCount => ClientRows.Count(c => c.IsCold);
        public string TopClientName
        {
            get
            {
                var top = ClientRows
                    .Where(c => !string.IsNullOrEmpty(c.ClientName) && c.ClientName != "(unknown)")
                    .OrderByDescending(c => c.LifetimeFee)
                    .FirstOrDefault();
                return top?.ClientName ?? "—";
            }
        }
        public double TopClientFee
        {
            get
            {
                var top = ClientRows
                    .Where(c => !string.IsNullOrEmpty(c.ClientName) && c.ClientName != "(unknown)")
                    .OrderByDescending(c => c.LifetimeFee)
                    .FirstOrDefault();
                return top?.LifetimeFee ?? 0;
            }
        }
        public double TopClientPercentOfTotal => ClientsLifetimeFee > 0
            ? TopClientFee / ClientsLifetimeFee : 0;

        // ── Revenue Forecast section ──
        public ObservableCollection<RevenueMonthRow> ForecastTimeline { get; } = new();
        public double ForecastTrailing12 { get; private set; }
        public double ForecastTrailing3 { get; private set; }
        public double ForecastBacklog { get; private set; }
        public double ForecastNext3 { get; private set; }
        public double ForecastNext6 { get; private set; }
        public double ForecastNext12 { get; private set; }
        /// <summary>The months the two forecast tiles add up, e.g. "Oct 2026 to Dec 2026": they start after the latest month
        /// of the billing history, not after today. Empty when there is no forecast.</summary>
        public string ForecastNext3Span { get; private set; } = "";
        public string ForecastNext12Span { get; private set; } = "";
        private static string MonthSpan(DateTime lastActual, int months)
            => $"{lastActual.AddMonths(1):MMM yyyy} to {lastActual.AddMonths(months):MMM yyyy}";
        public double ForecastMonthsOfBacklog { get; private set; }
        public double ForecastChartMaxValue { get; private set; }
        // D94 (Codex 20 Dec): the chart's scale is the largest month of either sign; months below zero draw under a zero
        // line in an area this tall (0 when no month is negative). 110 = the bar converter's MaxHeight in the window.
        public double ForecastChartNegativeAreaHeight { get; private set; }
        internal const double ChartBarMaxHeight = 110;

        internal static (double Scale, double NegativeAreaHeight) ChartScale(IEnumerable<double> revenues)
        {
            var list = revenues.ToList();
            if (list.Count == 0) return (0, 0);
            var scale = list.Max(v => Math.Abs(v));
            var lowest = list.Min();
            return (scale, scale > 0 && lowest < 0 ? -lowest / scale * ChartBarMaxHeight : 0);
        }
        public string ForecastBaselineDisplay { get; private set; } = "—";
        // D14 (Codex 20 Dec): the backlog is the rows on screen; the pace is firm-wide. On the hot list the backlog is
        // labelled as the hot list's and the runway (backlog / firm pace) is not shown, since it mixes the two scopes.
        public bool ForecastBacklogIsFirmWide { get; private set; }
        // D16 (Codex 20 Dec): what the revenue history could not place; null when nothing.
        public string? ForecastHistoryNote { get; private set; }
        public bool ForecastHistoryNoteVisible => !string.IsNullOrEmpty(ForecastHistoryNote);
        /// <summary>Row 2-35c (third review, 23 Dec): the US dollar rate of each year the billing history on the chart falls in,
        /// each with its own mark (provisional, or a final not yet confirmed), as the splits by year show them. The page's rate
        /// note named today's rate only, while each month is converted at its own year's.</summary>
        public string? ForecastFxNote { get; private set; }
        public Visibility ForecastFxNoteVisibility => string.IsNullOrEmpty(ForecastFxNote) ? Visibility.Collapsed : Visibility.Visible;
        internal static string? ForecastFxNoteFor(FxRates? fx, IReadOnlyList<RevenueMonthRow>? history)
            => fx is null || history is null || history.Count == 0 ? null
                : "Billing by month, US dollar jobs: " + fx.RatesNote(history.Min(h => h.MonthStart.Year), history.Max(h => h.MonthStart.Year));
        public string ForecastBacklogTitle => ForecastBacklogIsFirmWide ? "CURRENT BACKLOG" : "HOT-LIST BACKLOG";
        // The Overview's backlog adds an over-billed job as a minus, so the two figures differ; the tile says why (row 10464).
        public string ForecastBacklogNote => (ForecastBacklogIsFirmWide ? "unbilled fee, all active projects" : "unbilled fee, hot-list jobs only")
            + "; over-billed jobs count as zero";
        /// <summary>D14 (third review, 23 Dec): the runway, or null when there is none to state (not All active, or no pace above
        /// zero). <see cref="ForecastMonthsOfBacklog"/> keeps a number for the proof; the screen reads this one.</summary>
        public double? ForecastRunwayMonths { get; private set; }
        public string ForecastMonthsOfBacklogDisplay => ForecastRunwayMonths is double months
            ? months.ToString("N1", CultureInfo.CurrentCulture) : "—";
        public string ForecastRunwayNote => !ForecastBacklogIsFirmWide ? "needs All active: the pace is firm-wide"
            : ForecastRunwayMonths is null ? "no pace: there is no monthly billing pace above zero to divide the backlog by. " + ForecastIdleBacklogNote
            : "months at current pace. " + ForecastIdleBacklogNote;

        /// <summary>Row 2-16 (third review): false when the forecast could not be worked out (no billing history, or no complete month
        /// in it). Its tiles then show a dash, not $0: a forecast of nothing is not the same as no forecast.</summary>
        public bool ForecastKnown { get; private set; }
        private string ForecastMoney(double value) => ForecastKnown ? value.ToString("C0", CultureInfo.CurrentCulture) : "—";
        public string ForecastTrailing12Text => ForecastMoney(ForecastTrailing12);
        public string ForecastTrailing3Text => ForecastMoney(ForecastTrailing3);
        public string ForecastNext3Text => ForecastMoney(ForecastNext3);
        public string ForecastNext12Text => ForecastMoney(ForecastNext12);

        /// <summary>A10: the part of the backlog on jobs with no time and no invoice in the last 6 months (or ever).</summary>
        public double ForecastIdleBacklog { get; private set; }
        public string ForecastIdleBacklogNote => IdleBacklogNote(ForecastIdleBacklog, ForecastBacklog);
        internal static string IdleBacklogNote(double idle, double backlog)
            // Row 2-8 (third review): with no backlog there is no share to state (it read "0%" of nothing).
            => string.Format(CultureInfo.CurrentCulture, "{0:C0} of the backlog ({1}) is on jobs with no time or invoice in the last {2} months",
                idle, PercentText.Share(Math.Abs(backlog) > AnalyticsThresholds.RoundingDollarFloor ? idle / backlog : 0, backlog), JobActivitySet.IdleMonths);
        internal static double IdleBacklog(IReadOnlyList<FinancialsProjectRow>? activeRows, double usdToCadRate, DateTime today)
            => activeRows?.Where(r => JobActivitySet.IsIdle(r.LastActivity, today)).Sum(r =>
            {
                var fx = OrgFx.IsUsaOrg(r.Org) ? usdToCadRate : 1.0;
                return Math.Max(0, (r.TotalFee - r.FeeBilledWithUnposted) * fx);
            }) ?? 0;

        /// <summary>D14: months of runway = firm backlog / firm pace; null when the backlog is not firm-wide or there is no pace.</summary>
        /// <remarks>D14 (third review): a pace of zero OR BELOW gives none. The test was on the size of the pace, so a negative
        /// pace (a run of credit months) gave a negative runway.</remarks>
        internal static double? MonthsOfRunway(double backlog, double baseline, bool backlogIsFirmWide)
            => backlogIsFirmWide && baseline > AnalyticsThresholds.RoundingDollarFloor ? backlog / baseline : null;

        /// <summary>
        /// Recompute the forecast timeline (24 months actual + 12 months projected).
        /// Model (median-based — robust to lumpy invoicing):
        ///   1. Detect partial months — recent months with revenue &lt; 40% of historical median are
        ///      treated as not fully invoiced yet (the month in progress, or one still being billed) and excluded
        ///      from baseline/trend/seasonal computation. Still shown in the chart with visual
        ///      distinction.
        ///   2. Baseline = (3 × trailing-6mo median + 1 × trailing-12mo median) / 4 of COMPLETE
        ///      months only. Median is robust to single-month invoicing spikes — a $200K invoice
        ///      can't dominate the baseline.
        ///   3. Trend slope = Theil-Sen median slope on the trailing 12 complete months — robust
        ///      regression. Clamped to ±15% of baseline so a noisy window can't blow up the
        ///      projection.
        ///   4. Seasonal index = each calendar month's median ÷ overall median, damped 50%
        ///      toward 1.0; requires at least 2 observations of that month or defaults to 1.0.
        ///   5. forecast[i] = (baseline + slope × i) × seasonal_index[calendar_month]. NO backlog
        ///      cap — the headline forecast assumes the firm continues to win new work at historical
        ///      pace. The "Months of Runway" KPI is the separate no-new-wins warning.
        /// </summary>
        private void RecomputeForecast(IReadOnlyList<RevenueMonthRow> history, IReadOnlyList<FinancialsProjectRow> activeRows, double usdToCadRate, bool backlogIsFirmWide)
        {
            ForecastTimeline.Clear();
            ForecastNext3Span = "";
            ForecastNext12Span = "";
            ForecastBacklogIsFirmWide = backlogIsFirmWide;
            ForecastKnown = false;
            ForecastRunwayMonths = null;

            if (history == null || history.Count == 0)
            {
                ForecastIdleBacklog = 0;   // row 2-16: it kept the figure of the load before
                ForecastTrailing12 = 0;
                ForecastTrailing3 = 0;
                ForecastBacklog = 0;
                ForecastNext3 = 0;
                ForecastNext6 = 0;
                ForecastNext12 = 0;
                ForecastMonthsOfBacklog = 0;
                ForecastChartMaxValue = 0;
                ForecastChartNegativeAreaHeight = 0;
                ForecastBaselineDisplay = "—";
                NotifyForecastProperties();
                return;
            }

            // 1) Detect partial months in the trailing window.
            //    Reference median uses non-zero months OLDER than the most recent 4 (skip the
            //    potentially-partial recent window so partials don't drag the reference down).
            var ordered = history.OrderBy(h => h.MonthStart).ToList();
            var n = ordered.Count;
            MarkPartialMonths(ordered);

            // 2) Add historical actuals to the timeline (preserves IsPartial flags).
            foreach (var m in ordered)
                ForecastTimeline.Add(m);

            // 3) Use only COMPLETE months for all baseline/trend/seasonal computation.
            var completeMonths = ordered.Where(m => !m.IsPartial).ToList();
            if (completeMonths.Count == 0)
            {
                ForecastTrailing12 = 0;
                ForecastTrailing3 = 0;
                ForecastBacklog = activeRows?.Sum(r =>
                {
                    var fx = OrgFx.IsUsaOrg(r.Org) ? usdToCadRate : 1.0;
                    return Math.Max(0, (r.TotalFee - r.FeeBilledWithUnposted) * fx);
                }) ?? 0;
                ForecastIdleBacklog = IdleBacklog(activeRows, usdToCadRate, DateTime.Today);
                ForecastNext3 = 0;
                ForecastNext6 = 0;
                ForecastNext12 = 0;
                ForecastMonthsOfBacklog = 0;
                (ForecastChartMaxValue, ForecastChartNegativeAreaHeight) = ChartScale(ForecastTimeline.Select(m => m.Revenue));
                ForecastBaselineDisplay = "(insufficient complete history)";
                NotifyForecastProperties();
                return;
            }

            ForecastKnown = true;
            var trailing12Months = completeMonths.TakeLast(12).ToList();
            var trailing6Months = completeMonths.TakeLast(6).ToList();
            var trailing3Months = completeMonths.TakeLast(3).ToList();

            ForecastTrailing12 = trailing12Months.Sum(m => m.Revenue);
            ForecastTrailing3 = trailing3Months.Sum(m => m.Revenue);
            // Median is robust to single-month invoicing spikes (invoicing is lumpy).
            var trailing6Pace = trailing6Months.Count > 0 ? Median(trailing6Months.Select(m => m.Revenue)) : 0;
            var trailing12Pace = trailing12Months.Count > 0 ? Median(trailing12Months.Select(m => m.Revenue)) : 0;

            // 4) Backlog = unbilled fee on active projects, FX-converted to CAD-equivalent
            //    so it's comparable with the trailing-12 history (also CAD-equivalent).
            //    Subtracts FeeBilledWithUnposted: every invoice (BillingSql).
            ForecastBacklog = activeRows?.Sum(r =>
            {
                var fx = OrgFx.IsUsaOrg(r.Org) ? usdToCadRate : 1.0;
                return Math.Max(0, (r.TotalFee - r.FeeBilledWithUnposted) * fx);
            }) ?? 0;

            // 5) Blended baseline weighted toward recent pace.
            var baseline = (3.0 * trailing6Pace + 1.0 * trailing12Pace) / 4.0;

            // Theil-Sen median slope: median of all pairwise (y_j - y_i)/(j - i) — robust to outliers.
            var slope = 0.0;
            if (trailing12Months.Count >= 6)
            {
                var values = trailing12Months.Select(m => m.Revenue).ToArray();
                var pairwise = new List<double>();
                for (int j = 1; j < values.Length; j++)
                {
                    for (int i = 0; i < j; i++)
                    {
                        pairwise.Add((values[j] - values[i]) / (j - i));
                    }
                }
                slope = pairwise.Count > 0 ? Median(pairwise) : 0;
                var maxSlope = Math.Abs(baseline) * 0.15;
                slope = Math.Max(-maxSlope, Math.Min(maxSlope, slope));
            }

            // 7) Seasonal index per calendar month from COMPLETE months only.
            var seasonalIndex = new double[13];
            for (int i = 0; i < 13; i++) seasonalIndex[i] = 1.0;
            var nonZeroComplete = completeMonths.Where(m => m.Revenue > 0).ToList();
            if (nonZeroComplete.Count >= 6)
            {
                var overallPace = Median(nonZeroComplete.Select(m => m.Revenue));
                if (overallPace > 0)
                {
                    for (int month = 1; month <= 12; month++)
                    {
                        var sameMonth = nonZeroComplete.Where(m => m.MonthStart.Month == month).ToList();
                        if (sameMonth.Count >= 2)
                        {
                            var monthPace = Median(sameMonth.Select(m => m.Revenue));
                            var rawIdx = monthPace / overallPace;
                            seasonalIndex[month] = 0.5 + 0.5 * rawIdx; // damp 50% toward 1.0
                        }
                    }
                }
            }

            ForecastBaselineDisplay = baseline > 0
                ? (slope != 0 ? $"{baseline:C0}/mo · trend {(slope >= 0 ? "+" : "")}{slope:C0}/mo"
                              : $"{baseline:C0}/mo")
                : "—";

            // 8) Project 12 months forward starting from the month AFTER the most recent
            //    actual month in the chart (whether complete or partial). NO backlog cap —
            //    headline forecast assumes steady-state new business.
            var lastActualMonth = ordered[n - 1].MonthStart;
            ForecastNext3Span = MonthSpan(lastActualMonth, 3);
            ForecastNext12Span = MonthSpan(lastActualMonth, 12);
            ForecastNext3 = 0;
            ForecastNext6 = 0;
            ForecastNext12 = 0;

            for (int i = 1; i <= 12; i++)
            {
                var monthStart = lastActualMonth.AddMonths(i);
                var trended = baseline + slope * i;
                var seasonal = seasonalIndex[monthStart.Month];
                var projected = Math.Max(0, trended * seasonal);

                ForecastTimeline.Add(new RevenueMonthRow
                {
                    MonthStart = monthStart,
                    Revenue = projected,
                    IsActual = false,
                });
                if (i <= 3) ForecastNext3 += projected;
                if (i <= 6) ForecastNext6 += projected;
                ForecastNext12 += projected;
            }

            ForecastIdleBacklog = IdleBacklog(activeRows, usdToCadRate, DateTime.Today);
            // Months-of-runway: backlog ÷ baseline. Independent "no-new-wins" warning.
            ForecastRunwayMonths = MonthsOfRunway(ForecastBacklog, baseline, backlogIsFirmWide);
            ForecastMonthsOfBacklog = ForecastRunwayMonths ?? 0;

            (ForecastChartMaxValue, ForecastChartNegativeAreaHeight) = ChartScale(ForecastTimeline.Select(m => m.Revenue));

            NotifyForecastProperties();
        }

        /// <summary>Flags the recent still-being-posted months on <paramref name="ordered"/> (oldest first).</summary>
        internal static void MarkPartialMonths(IReadOnlyList<RevenueMonthRow> ordered)
        {
            var n = ordered.Count;

            // Clear IsPartial from any prior refresh — these RevenueMonthRow instances
            // are shared with snap.RevenueHistory and would otherwise persist a stale flag
            // even after Deltek catches up and the month is fully posted.
            foreach (var m in ordered)
                m.IsPartial = false;

            // D15 (Codex 20 Dec): the reference is the true median (the same Median as the baseline), not the upper
            // middle value: ten 100s and ten 300s gave 300, so a later 100 was wrongly "partial" (under 120).
            var refMedian = Median(ordered
                .Take(Math.Max(0, n - 4))
                .Where(m => m.Revenue > 0)
                .Select(m => m.Revenue));

            // Walk backward from the end. Mark months as partial until we hit a complete month.
            // Only check up to 4 months back — older partials are unlikely.
            if (refMedian > 0)
            {
                var partialThreshold = refMedian * 0.40;
                for (int i = n - 1; i >= Math.Max(0, n - 4); i--)
                {
                    if (ordered[i].Revenue < partialThreshold)
                        ordered[i].IsPartial = true;
                    else
                        break;
                }
            }
        }

        private static double Median(IEnumerable<double> values)
        {
            if (values == null) return 0;
            var sorted = values.OrderBy(v => v).ToArray();
            var len = sorted.Length;
            if (len == 0) return 0;
            if (len % 2 == 1) return sorted[len / 2];
            return (sorted[len / 2 - 1] + sorted[len / 2]) / 2.0;
        }

        private void NotifyForecastProperties()
        {
            OnPropertyChanged(nameof(ForecastTrailing12));
            OnPropertyChanged(nameof(ForecastTrailing3));
            OnPropertyChanged(nameof(ForecastBacklog));
            OnPropertyChanged(nameof(ForecastNext3));
            OnPropertyChanged(nameof(ForecastNext6));
            OnPropertyChanged(nameof(ForecastNext12));
            OnPropertyChanged(nameof(ForecastNext3Span));
            OnPropertyChanged(nameof(ForecastNext12Span));
            OnPropertyChanged(nameof(ForecastMonthsOfBacklog));
            OnPropertyChanged(nameof(ForecastChartMaxValue));
            OnPropertyChanged(nameof(ForecastChartNegativeAreaHeight));
            OnPropertyChanged(nameof(ForecastBaselineDisplay));
            OnPropertyChanged(nameof(ForecastBacklogIsFirmWide));
            OnPropertyChanged(nameof(ForecastBacklogTitle));
            OnPropertyChanged(nameof(ForecastBacklogNote));
            OnPropertyChanged(nameof(ForecastMonthsOfBacklogDisplay));
            OnPropertyChanged(nameof(ForecastRunwayNote));
            OnPropertyChanged(nameof(ForecastIdleBacklog));
            OnPropertyChanged(nameof(ForecastIdleBacklogNote));
            OnPropertyChanged(nameof(ForecastRunwayMonths));
            OnPropertyChanged(nameof(ForecastKnown));
            OnPropertyChanged(nameof(ForecastTrailing12Text));
            OnPropertyChanged(nameof(ForecastTrailing3Text));
            OnPropertyChanged(nameof(ForecastNext3Text));
            OnPropertyChanged(nameof(ForecastNext12Text));
        }
        public ObservableCollection<PortfolioTrendPoint> PortfolioTrend { get; } = new();
        public ObservableCollection<string> UtilizationPmOptions { get; } = new();
        public ObservableCollection<string> UtilizationRiskOptions { get; } = new() { "All", "Over budget", "At risk", "Healthy", "No budget" };
        public ICollectionView UtilizationView { get; }
        public ICollectionView DraftUtilizationView { get; }

        public bool ShowWatchlistOnly
        {
            get => _showWatchlistOnly;
            set { if (SetField(ref _showWatchlistOnly, value)) { OnPropertyChanged(nameof(IsWatchlistOnly)); OnPropertyChanged(nameof(IsAllActive)); } }
        }
        public bool IsWatchlistOnly => _showWatchlistOnly;
        public bool IsAllActive => !_showWatchlistOnly;
        public string TrendScope => _showWatchlistOnly ? PortfolioSnapshotScope.Watchlist : PortfolioSnapshotScope.AllActive;
        public string WatchlistCountDisplay => _watchlistCount is int w ? $"({w:N0})" : "";
        public string AllActiveCountDisplay => _allActiveCount is int a ? $"({a:N0})" : "";

        /// <summary>D03: the snapshot on screen and its scope, handed to Executive Summary so it never loads its own default.</summary>
        internal FinancialsSnapshot? LastSnapshot { get; private set; }
        // Before any load has finished there are no rows to name, so it is the scope picked (it read Watchlist whatever was picked).
        internal string ShownScopeKey => (_shownWatchlistOnly ?? _showWatchlistOnly) ? PortfolioSnapshotScope.Watchlist : PortfolioSnapshotScope.AllActive;
        /// <summary>Row 10571, item 2: the scope's name on screen is the button's, "Hot list" (the line under it read "Scope: Watchlist").</summary>
        internal const string HotListScopeLabel = "Hot list";
        internal string ShownScopeLabel => (_shownWatchlistOnly ?? _showWatchlistOnly) ? HotListScopeLabel : "All Active";

        /// <summary>
        /// The Executive Summary tab was pressed. D03 (Codex 20 Dec): the summary is built from the rows on screen and labelled
        /// with THEIR scope; with nothing loaded there is no count to state, so the scope line is left out.
        /// B8 (row 10464, 21 Dec): while another scope is being read its button is already lit, so nothing is rebuilt from the
        /// rows of the scope before: the read that is running builds the summary for the new scope, or goes back if it fails.
        /// </summary>
        internal Task ShowExecutiveSummaryAsync()
        {
            SectionIndex = 1;
            if (IsSwitchingScope) return Task.CompletedTask;
            if (LastSnapshot is null) ExecutiveSummary.SetScope("", 0);
            else ExecutiveSummary.SetScope(ShownScopeLabel, Rows.Count);
            return ExecutiveSummary.RefreshAsync(
                forceRefresh: false,
                existingSnapshot: LastSnapshot,
                // D03 (third review): never the series of the scope before (pressed just after a switch put the new rows up).
                existingTrend: TrendForSummary(),
                existingUtilRows: LastSnapshot is null ? null : UtilizationRows.ToArray(),
                ct: CancellationToken.None,
                trendScope: ShownScopeKey);
        }
        /// <summary>The line under the title of the utilization export: which jobs and which currency, as in PM Tools.</summary>
        internal string ExportBasis => Kor.Operations.PMTools.PmToolsExportService.Basis(_shownWatchlistOnly ?? _showWatchlistOnly, Rows.Count, LastSnapshot?.UsdToCadRate ?? FxRates.UnloadedRate, fxNote: LastSnapshot?.Fx.PositionNote() ?? "");
        /// <summary>B3 (row 10464): the line for a workbook of the filtered capacity list: the filter, the jobs listed and the jobs in scope.</summary>
        internal string ExportBasisFor(int listed) => Kor.Operations.PMTools.PmToolsExportService.Basis(_shownWatchlistOnly ?? _showWatchlistOnly, Rows.Count, LastSnapshot?.UsdToCadRate ?? FxRates.UnloadedRate, listed, fxNote: LastSnapshot?.Fx.PositionNote() ?? "", filter:
            Kor.Operations.PMTools.PmToolsExportService.FilterWords(("PM", SelectedUtilizationPm), ("risk", SelectedUtilizationRisk), ("search", UtilizationSearchText)));

        /// <summary>D05: the method the rows on screen were built with, not the radio button's draft choice.</summary>
        public bool IsAppliedTargetRateBudget => _appliedTargetRateBudget;

        public double EngRate { get => _engRate; set { if (SetField(ref _engRate, value)) OnPropertyChanged(nameof(CombinedRate)); } }
        public double DraftRate { get => _draftRate; set { if (SetField(ref _draftRate, value)) OnPropertyChanged(nameof(CombinedRate)); } }
        public double CombinedRate => (_engRate > 0 && _draftRate > 0) ? Math.Round(1.0 / (1.0 / _engRate + 1.0 / _draftRate), 0) : 0;
        public double TargetBilling { get => _targetBilling; set => SetField(ref _targetBilling, value); }
        public bool IsPeerBudgetMode { get => !_useTargetRateBudget; set { if (value) { _useTargetRateBudget = false; OnPropertyChanged(); OnPropertyChanged(nameof(IsTargetRateBudgetMode)); } } }
        public bool IsTargetRateBudgetMode { get => _useTargetRateBudget; set { if (value) { _useTargetRateBudget = true; OnPropertyChanged(); OnPropertyChanged(nameof(IsPeerBudgetMode)); } } }
        public Visibility BudgetModePillVisibility => Rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        public FinancialsHeadlineKpis Headline
        {
            get => _headline;
            private set { _headline = value; OnPropertyChanged(); }
        }

        public DateTime? MaxPostedPeriod { get; private set; }

        public string PostingLagBanner
        {
            get
            {
                return FinancialPostingPeriodLabels.DeltekPostedThrough(MaxPostedPeriod);
            }
        }

        public Visibility PostingLagVisibility => string.IsNullOrEmpty(PostingLagBanner) ? Visibility.Collapsed : Visibility.Visible;

        public string ErrorMessage
        {
            get => _errorMessage;
            private set
            {
                _errorMessage = value ?? "";
                OnPropertyChanged();
                OnPropertyChanged(nameof(ErrorVisibility));
            }
        }

        public Visibility ErrorVisibility => string.IsNullOrWhiteSpace(ErrorMessage) ? Visibility.Collapsed : Visibility.Visible;

        public bool HasData => Rows.Count > 0;

        /// <summary>
        /// D02 / X36 (Codex 20 Dec): the totals show only once a load has finished. Before that the window showed the
        /// empty headline's zeros ("every KPI $0 on first open"); an empty hot list looked the same as not loaded.
        /// </summary>
        public Visibility TotalsVisibility => _hasLoaded && !IsSwitchingScope ? Visibility.Visible : Visibility.Collapsed;

        /// <summary>Round 1, 23: another scope is being read. Its button is already lit, so the figures of the scope before
        /// are not shown under it; they come back if the read fails (the button goes back with them).</summary>
        internal bool IsSwitchingScope => _isLoading && _shownWatchlistOnly is bool shown && shown != _showWatchlistOnly;

        /// <summary>The Clients and Forecast pages, which are firm-wide: no message for an empty hot list there.</summary>
        public Visibility NotLoadedVisibility => TotalsVisibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

        /// <summary>What the window is showing, in words, whenever the totals cannot speak for themselves.</summary>
        public string DataStateMessage
        {
            get
            {
                if (!_hasLoaded)
                    return _isLoading ? "Loading projects from Deltek…" : (string.IsNullOrWhiteSpace(_errorMessage) ? "Not loaded yet." : "Not loaded: see the message above, then Refresh.");
                if (IsSwitchingScope)
                    return _showWatchlistOnly ? "Loading the hot-list projects from Deltek…" : "Loading all active projects from Deltek…";
                if (Rows.Count == 0)
                    return _shownWatchlistOnly == true
                        ? "No projects are on the Deltek hot list. Pick All active to see every active job."
                        : "No active projects were found in Deltek.";
                return "";
            }
        }

        public Visibility DataStateVisibility => string.IsNullOrEmpty(DataStateMessage) ? Visibility.Collapsed : Visibility.Visible;

        /// <summary>D90 (Codex 20 Dec): the configured USD to CAD rate / year table, when a value was not used.</summary>
        public string? FxConfigWarning => FxConfigProblems(_financialsOptions);
        public Visibility FxConfigWarningVisibility => string.IsNullOrEmpty(FxConfigWarning) ? Visibility.Collapsed : Visibility.Visible;

        /// <summary>Row 10572: the rate the figures on screen were converted at, in words: the year, the rate, and for a
        /// provisional one the days it rests on and the last date. Null before the first load.</summary>
        public string? FxRateNote => LastSnapshot?.Fx is { } fx ? FxRateNoteFor(fx) : null;
        public Visibility FxRateNoteVisibility => string.IsNullOrEmpty(FxRateNote) ? Visibility.Collapsed : Visibility.Visible;

        /// <summary>D06 (Codex 20 Dec): hours or labour cost the load found on a labour code no column holds; null when none.</summary>
        public string? LaborCodeNote => LastSnapshot?.LaborCodeNote;
        // D01 (third review): not under the button of a scope still being read; it is the note of the rows before.
        public Visibility LaborCodeNoteVisibility => string.IsNullOrEmpty(LaborCodeNote) || IsSwitchingScope ? Visibility.Collapsed : Visibility.Visible;

        /// <summary>Row 2-12 (third review): the line on the Overview card, for the scope shown. It read "Every project's" on the hot list.</summary>
        public string OverviewCardLine => (_shownWatchlistOnly ?? _showWatchlistOnly)
            ? "The hot-list projects' fee, hours and billing" : "Every active project's fee, hours and billing";

        internal static string FxRateNoteFor(FxRates fx)
            => fx.PositionNote() + " Job totals, receivables and backlog are positions as of today and use this rate; billing by month uses the rate of each month's own year. " + FxYearSplit.InTheDetail
               + (fx.Position() is { IsProvisional: true, Basis: not FxRateBasis.Configured } p ? " " + p.Reason : "");   // a configured rate's reason is in the note already (row 10707)

        internal static string? FxConfigProblems(FinancialsOptions? options)
        {
            if (options is null) return null;
            var problems = new List<string>();
            if (OrgFx.RateConfigProblem("Financials.Billed.UsdToCadRate", options.BilledUsdToCadRate) is { } billed) problems.Add(billed);
            if (OrgFx.RateConfigProblem("Financials.Cash.UsdToCadRate", options.CashUsdToCadRate) is { } cash) problems.Add(cash);
            OrgFx.ParseUsdToCadRateTable(options.UsdToCadRateByYear, out var rejected);
            if (rejected.Count > 0)
                // D90 (third review, 23 Dec): a decimal comma splits one entry in two ("2025:1,36" reads as "2025:1" and "36"), and
                // both halves are refused and named, so the year is not given a rate of 1. Which rate is then in use is said too.
                problems.Add($"Financials.Billed.UsdToCadRateByYear: {string.Join(", ", rejected.Select(r => $"\"{r}\""))} could not be read (write year:rate with a '.' decimal point, e.g. 2025:1.3985; a comma separates two years) and is not used. "
                    + "A year with no rate here takes the rate named in the US dollar rate note on this page.");
            return problems.Count == 0 ? null : string.Join(" ", problems);
        }

        public int SectionIndex
        {
            get => _sectionIndex;
            set
            {
                var v = value < 0 ? 0 : (value > 5 ? 5 : value);
                if (_sectionIndex == v) return;
                _sectionIndex = v;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CommandCenterVisibility));
                OnPropertyChanged(nameof(ExecutiveSummaryVisibility));
                OnPropertyChanged(nameof(ProfitLossVisibility));
                OnPropertyChanged(nameof(PartnerFinancialsVisibility));
                OnPropertyChanged(nameof(ClientsVisibility));
                OnPropertyChanged(nameof(ForecastVisibility));
                OnPropertyChanged(nameof(NonScrollableVisibility));
                OnPropertyChanged(nameof(IsCommandCenterSelected));
                OnPropertyChanged(nameof(IsExecutiveSummarySelected));
                OnPropertyChanged(nameof(IsProfitLossSelected));
                OnPropertyChanged(nameof(IsPartnerFinancialsSelected));
                OnPropertyChanged(nameof(IsClientsSelected));
                OnPropertyChanged(nameof(IsForecastSelected));
            }
        }

        public bool IsCommandCenterSelected => SectionIndex == 0;
        public bool IsExecutiveSummarySelected => SectionIndex == 1;
        public bool IsProfitLossSelected => SectionIndex == 2;
        public bool IsPartnerFinancialsSelected => SectionIndex == 3;
        public bool IsClientsSelected => SectionIndex == 4;
        public bool IsForecastSelected => SectionIndex == 5;
        public Visibility CommandCenterVisibility => SectionIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ExecutiveSummaryVisibility => SectionIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ProfitLossVisibility => SectionIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        public Visibility PartnerFinancialsVisibility => SectionIndex == 3 ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ClientsVisibility => SectionIndex == 4 ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ForecastVisibility => SectionIndex == 5 ? Visibility.Visible : Visibility.Collapsed;
        /// <summary>The outer ScrollViewer hides for sections that manage their own layout (Clients, Forecast).</summary>
        public Visibility NonScrollableVisibility => (SectionIndex == 4 || SectionIndex == 5) ? Visibility.Collapsed : Visibility.Visible;
        // Backward-compat alias for the old binding name on the ScrollViewer
        public Visibility NonClientsVisibility => NonScrollableVisibility;

        public bool CanRefresh => !_isLoading;
        public bool IsRefreshing => _isLoading;

        public bool CanExportUtilization =>
            !_isLoading &&
            !_isExporting &&
            (IsEngineeringCapacitySelected ? UtilizationRows.Count > 0 : DraftUtilizationRows.Count > 0);

        public int CapacityRiskViewIndex
        {
            get => _capacityRiskViewIndex;
            set
            {
                var v = value < 0 ? 0 : (value > 1 ? 1 : value);
                if (_capacityRiskViewIndex == v) return;
                _capacityRiskViewIndex = v;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsEngineeringCapacitySelected));
                OnPropertyChanged(nameof(IsDraftingCapacitySelected));
                OnPropertyChanged(nameof(CapacityRiskTitle));
                OnPropertyChanged(nameof(CapacityRiskSubtitle));
                OnPropertyChanged(nameof(CanExportUtilization));
            }
        }

        public bool IsEngineeringCapacitySelected => CapacityRiskViewIndex == 0;
        public bool IsDraftingCapacitySelected => CapacityRiskViewIndex == 1;
        public string CapacityRiskTitle => IsEngineeringCapacitySelected ? "Engineering Capacity Risk" : "Drafting Capacity Risk";
        public string CapacityRiskSubtitle =>
            IsEngineeringCapacitySelected
                ? "Highlights projects consuming engineering hours faster than planned. " + UtilizationRow.TwoSignalsNote("engineering")
                : "Highlights projects consuming drafting hours faster than planned. " + UtilizationRow.TwoSignalsNote("drafting");

        public string SelectedUtilizationPm
        {
            get => _selectedUtilizationPm;
            set
            {
                _selectedUtilizationPm = value ?? "All";
                OnPropertyChanged();
                UtilizationView.Refresh();
                DraftUtilizationView.Refresh();
            }
        }

        public string SelectedUtilizationRisk
        {
            get => _selectedUtilizationRisk;
            set
            {
                _selectedUtilizationRisk = value ?? "All";
                OnPropertyChanged();
                UtilizationView.Refresh();
                DraftUtilizationView.Refresh();
            }
        }

        public string UtilizationSearchText
        {
            get => _utilizationSearchText;
            set
            {
                _utilizationSearchText = value ?? "";
                OnPropertyChanged();
                UtilizationView.Refresh();
                DraftUtilizationView.Refresh();
            }
        }

        public string LastRefreshedDisplay =>
            _lastRefreshed.HasValue
                ? _lastRefreshed.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss")
                : "Not yet";

        public string StatusHint => _isLoading ? $"Loading... Refresh may take time ({DisplayTerms.Hours}/{DisplayTerms.FeeBilled})." : "";

        public Visibility PortfolioVisibility => UtilizationRows.Count > 0 && !IsSwitchingScope ? Visibility.Visible : Visibility.Collapsed;

        public int PortfolioCriticalCount { get; private set; }
        public int PortfolioAtRiskCount { get; private set; }
        public int PortfolioWatchCount { get; private set; }
        public int PortfolioHighConfidenceCount { get; private set; }

        public double PortfolioCriticalPct { get; private set; }
        public double PortfolioAtRiskPct { get; private set; }
        public double PortfolioWatchPct { get; private set; }
        public double PortfolioHighConfidencePct { get; private set; }

        public double PortfolioRiskExposureFee { get; private set; }
        /// <summary>"2 with no budget (not rated)"; empty when none.</summary>
        public string PortfolioNoBudgetNote { get; private set; } = "";

        public FinancialsViewModel(
            FinancialsService svc,
            SqlFinancialPortfolioSnapshotStore portfolioStore,
            ExecutiveSummaryViewModel executiveSummary,
            PartnerFinancialsViewModel partnerFinancials,
            DeltekOdbcOptions odbcOptions,
            FinancialsOptions financialsOptions)
        {
            _svc = svc ?? throw new ArgumentNullException(nameof(svc));
            _portfolioStore = portfolioStore ?? throw new ArgumentNullException(nameof(portfolioStore));
            ExecutiveSummary = executiveSummary ?? throw new ArgumentNullException(nameof(executiveSummary));
            PartnerFinancials = partnerFinancials ?? throw new ArgumentNullException(nameof(partnerFinancials));
            _odbcOptions = odbcOptions;
            _financialsOptions = financialsOptions;
            if (odbcOptions != null)
            {
                _engRate = odbcOptions.EngRate;
                _draftRate = odbcOptions.DraftRate;
                _targetBilling = odbcOptions.TargetBillingRate > 0 ? odbcOptions.TargetBillingRate : 185;
                // D05: start from the configured method, which is what the service builds with.
                _useTargetRateBudget = odbcOptions.UseTargetRateBudget;
                _appliedTargetRateBudget = odbcOptions.UseTargetRateBudget;
                _appliedRates = (odbcOptions.EngRate, odbcOptions.DraftRate, odbcOptions.TargetBillingRate);
            }
            UtilizationView = CollectionViewSource.GetDefaultView(UtilizationRows);
            UtilizationView.Filter = UtilizationFilter;
            DraftUtilizationView = CollectionViewSource.GetDefaultView(DraftUtilizationRows);
            DraftUtilizationView.Filter = DraftUtilizationFilter;
            ClientView = CollectionViewSource.GetDefaultView(ClientRows);
            ClientView.Filter = ClientFilter;
            UtilizationPmOptions.Add("All");
        }

        private bool ClientFilter(object item)
        {
            if (item is not ClientRollupRow row) return false;
            var q = (_clientSearchText ?? "").Trim();
            if (q.Length == 0) return true;
            return row.ClientName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                || row.ClientId.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal void SetExporting(bool exporting)
        {
            _isExporting = exporting;
            OnPropertyChanged(nameof(CanExportUtilization));
        }

        /// <summary>
        /// D01 (Codex 20 Dec): every request runs and gets a number; only the newest is put on screen, with the scope
        /// it was asked for. A scope click during a load used to be dropped (the busy guard returned), and the
        /// cancelled load left the old rows under the new label. If the newest request fails or is cancelled, the
        /// scope buttons go back to the scope of the rows on screen.
        /// </summary>
        public Task RefreshAsync(bool forceRefresh, CancellationToken ct) => RefreshAsync(forceRefresh, ct, typedRates: null);

        /// <summary>
        /// Row 2-4 (third review, 23 Dec): Recalculate. The rates typed in the panel are held here and handed to the load; the
        /// shared options take them only once that load is the one put on screen. They used to be written to the options before
        /// the load answered, so a job page or PM Tools opened meanwhile read rates no row on screen was built with (row D87).
        /// </summary>
        internal Task RecalculateAsync(CancellationToken ct)
            => RefreshAsync(forceRefresh: true, ct, typedRates: (EngRate, DraftRate, TargetBilling, IsTargetRateBudgetMode));

        // Row 2-4: the rates of a Recalculate no load has answered yet. A Refresh or a scope click that overtakes it loads with
        // them too, so what was asked for is not dropped without a word.
        private (double Eng, double Draft, double Target, bool TargetMode)? _typedPending;

        private async Task RefreshAsync(bool forceRefresh, CancellationToken ct, (double Eng, double Draft, double Target, bool TargetMode)? typedRates)
        {
            var version = ++_requestVersion;
            typedRates = _typedPending = typedRates ?? _typedPending;
            var watchlistOnly = _showWatchlistOnly;
            var scopeKey = watchlistOnly ? PortfolioSnapshotScope.Watchlist : PortfolioSnapshotScope.AllActive;

            _isLoading = true;
            ErrorMessage = "";
            NotifyLoadState();
            if (IsSwitchingScope) ExecutiveSummary.SetScope(watchlistOnly ? HotListScopeLabel : "All Active", null);
            // Clicked back before the other scope came in: the rows and figures on screen are this scope's again.
            else if (_shownWatchlistOnly is not null) ExecutiveSummary.SetScope(ShownScopeLabel, Rows.Count);

            try
            {
                var snap = await _svc.GetSnapshotAsync(forceRefresh, ct, watchlistOnly: watchlistOnly, rates: typedRates);
                if (version != _requestVersion) return; // a newer request owns the screen

                // Row 2-4: the typed rates are the shared ones from here on, with the rows built on them.
                if (typedRates is { } typed && _odbcOptions is not null)
                {
                    (_odbcOptions.EngRate, _odbcOptions.DraftRate, _odbcOptions.TargetBillingRate) = (typed.Eng, typed.Draft, typed.Target);
                    _odbcOptions.UseTargetRateBudget = typed.TargetMode;
                }
                _typedPending = null;
                Rows.Clear();
                foreach (var r in snap.Rows)
                    Rows.Add(r);
                UpdateScopeCounts(snap.Rows, watchlistOnly);
                // D03 (third review): the chart's series is the shown rows' only when their scope has not changed.
                _trendIsOfShownRows = _trendIsOfShownRows && _shownWatchlistOnly == watchlistOnly;
                _shownWatchlistOnly = watchlistOnly;
                _hasLoaded = true;
                LastSnapshot = snap;
                OnPropertyChanged(nameof(FxRateNote));
                OnPropertyChanged(nameof(FxRateNoteVisibility));
                OnPropertyChanged(nameof(LaborCodeNote));
                OnPropertyChanged(nameof(LaborCodeNoteVisibility));
                _appliedTargetRateBudget = _odbcOptions?.UseTargetRateBudget ?? _useTargetRateBudget;
                if (_odbcOptions is not null) _appliedRates = (_odbcOptions.EngRate, _odbcOptions.DraftRate, _odbcOptions.TargetBillingRate);
                OnPropertyChanged(nameof(IsAppliedTargetRateBudget));
                ExecutiveSummary.SetScope(watchlistOnly ? HotListScopeLabel : "All Active", Rows.Count);

                Headline = snap.Headline;
                MaxPostedPeriod = snap.MaxPostedPeriod;
                OnPropertyChanged(nameof(MaxPostedPeriod));
                OnPropertyChanged(nameof(PostingLagBanner));
                OnPropertyChanged(nameof(PostingLagVisibility));
                OnPropertyChanged(nameof(BudgetModePillVisibility));
                _lastRefreshed = snap.RefreshedAt;
                OnPropertyChanged(nameof(LastRefreshedDisplay)); // with the rows, not after the trend and the summary

                UtilizationRows.Clear();
                foreach (var r in snap.Rows)
                    UtilizationRows.Add(UtilizationRow.FromProject(r));
                DraftUtilizationRows.Clear();
                foreach (var r in snap.Rows)
                    DraftUtilizationRows.Add(DraftUtilizationRow.FromProject(r));

                ClientRows.Clear();
                foreach (var c in snap.ClientRollups)
                    ClientRows.Add(c);
                ClientsLeftOut = snap.ClientsLeftOut;
                ClientsCollectionsSplitUnknownReason = snap.CollectionsSplitUnknownReason;
                ClientView.Refresh();
                RecomputeForecast(snap.RevenueHistory, snap.Rows, snap.UsdToCadRate, backlogIsFirmWide: !watchlistOnly);
                ForecastHistoryNote = snap.RevenueHistoryNote;
                OnPropertyChanged(nameof(ForecastHistoryNote));
                OnPropertyChanged(nameof(ForecastHistoryNoteVisible));
                ForecastFxNote = ForecastFxNoteFor(snap.Fx, snap.RevenueHistory);
                OnPropertyChanged(nameof(ForecastFxNote));
                OnPropertyChanged(nameof(ForecastFxNoteVisibility));
                OnPropertyChanged(nameof(ClientCountDisplay));
                OnPropertyChanged(nameof(ClientsTotalCount));
                OnPropertyChanged(nameof(ClientsLeftOutNote));
                OnPropertyChanged(nameof(ClientsLeftOutNoteVisibility));
                OnPropertyChanged(nameof(ClientsRepeatCount));
                OnPropertyChanged(nameof(ClientsWithValuedJobCount));   // Q1 (round 3): the base of the repeat share read 0 after the load
                OnPropertyChanged(nameof(ClientsRepeatPercent));
                OnPropertyChanged(nameof(ClientsRepeatPercentText));
                OnPropertyChanged(nameof(TopClientPercentOfTotalText));
                OnPropertyChanged(nameof(ClientsUndatedArNote));
                OnPropertyChanged(nameof(ClientsUndatedArNoteVisibility));
                OnPropertyChanged(nameof(ClientsLifetimeFee));
                OnPropertyChanged(nameof(ClientsLifetimeBilled));
                OnPropertyChanged(nameof(ClientsOutstanding));
                OnPropertyChanged(nameof(ClientsOutstanding90Plus));
                OnPropertyChanged(nameof(ClientsOutstandingInCollections));
                OnPropertyChanged(nameof(ClientsOutstandingRegular));
                OnPropertyChanged(nameof(ClientsOutstanding90PlusInCollections));
                OnPropertyChanged(nameof(ClientsOutstanding90PlusRegular));
                OnPropertyChanged(nameof(ClientsHasCollectionsExposure));
                OnPropertyChanged(nameof(ClientsCollectionsSplitUnknownReason));
                OnPropertyChanged(nameof(ClientsCollectionsSplitKnown));
                OnPropertyChanged(nameof(ClientsOutstandingRegularDisplay));
                OnPropertyChanged(nameof(ClientsOutstanding90PlusRegularDisplay));
                OnPropertyChanged(nameof(ClientsOutstanding90PlusInCollectionsDisplay));
                OnPropertyChanged(nameof(ClientsOutstandingInCollectionsDisplay));
                OnPropertyChanged(nameof(ClientsCollectionsBlockVisible));
                OnPropertyChanged(nameof(ClientsAtRiskCount));
                OnPropertyChanged(nameof(ClientsColdCount));
                OnPropertyChanged(nameof(TopClientName));
                OnPropertyChanged(nameof(TopClientFee));
                OnPropertyChanged(nameof(TopClientPercentOfTotal));

                RecalcPortfolio();
                NotifyLoadState();   // the new scope's rows are in: its totals show now, not after the summary below
                await PersistSnapshotAndLoadTrendAsync(scopeKey, version, snap.RefreshedAt.UtcDateTime, ct);
                if (version != _requestVersion) return;
                BuildUtilizationPmOptions(snap.Rows);
                UtilizationView.Refresh();
                DraftUtilizationView.Refresh();
                OnPropertyChanged(nameof(CanExportUtilization));

                await ExecutiveSummary.RefreshAsync(
                    forceRefresh,
                    existingSnapshot: snap,
                    // A trend that could not be read is asked for again there, which says so if it fails (not "no history").
                    existingTrend: TrendForSummary(),
                    existingUtilRows: UtilizationRows.ToArray(),
                    ct,
                    scopeKey);
                if (version != _requestVersion) return;

                _ = PartnerFinancials.RefreshAsync(ct);

                OnPropertyChanged(nameof(HasData));
                OnPropertyChanged(nameof(PortfolioVisibility));
            }
            catch (OperationCanceledException)
            {
                // Cancelled by the window (a newer request, or closing): the rows of the last finished load stay.
                if (version == _requestVersion)
                {
                    _typedPending = null;
                    RestoreAppliedRates();
                    RevertScopeToShownRows(null);
                }
            }
            catch (Exception ex)
            {
                if (version != _requestVersion) return;
                _typedPending = null;
                // Row 2-19a (third review, 23 Dec): the exception's type and raw message go to the log, not on the screen.
                Serilog.Log.Warning(ex, "Financials: the load of {Scope} failed.", scopeKey);
                ErrorMessage =
                    "Unable to load financial data from Deltek. " +
                    "The window remains responsive; try Refresh. The technical detail is in the log.";
                // Row 2-4: rates typed for a Recalculate that failed were never applied; rates written straight to the options are put back.
                var typedNotApplied = typedRates is { } t && _appliedRates is { } a && ((t.Eng, t.Draft, t.Target) != a || t.TargetMode != _appliedTargetRateBudget);
                if (RestoreAppliedRates() || typedNotApplied)
                    ErrorMessage += "\n\nThe budgets keep the earlier rates; press Recalculate to try the new ones again.";
                RevertScopeToShownRows(ErrorMessage);

                // Executive Summary should still render per-card "Data unavailable" instead of hard-failing. With rows still on
                // screen it is built from those, as the tab does (D03), so the two pages agree.
                try
                {
                    await ExecutiveSummary.RefreshAsync(
                        forceRefresh: false,
                        existingSnapshot: LastSnapshot,
                        existingTrend: TrendForSummary(),
                        existingUtilRows: LastSnapshot is null ? null : UtilizationRows.ToArray(),
                        ct,
                        ShownScopeKey);
                }
                catch (Exception fallbackEx)
                {
                    Serilog.Log.Warning(fallbackEx, "Executive Summary fallback refresh failed.");
                }
            }
            finally
            {
                if (version == _requestVersion)
                {
                    _isLoading = false;
                    NotifyLoadState();
                    // B1/B5: the rates are settled (applied, or put back); PM Tools and the Workload Meeting reread on this.
                    _odbcOptions?.RaiseBudgetRatesSettled();
                }
            }
        }

        /// <summary>R4c: true when the options held rates or a method other than the ones the rows were built with.</summary>
        private bool RestoreAppliedRates()
        {
            if (_odbcOptions is null || _appliedRates is not { } a) return false;
            var changed = (_odbcOptions.EngRate, _odbcOptions.DraftRate, _odbcOptions.TargetBillingRate) != a
                || _odbcOptions.UseTargetRateBudget != _appliedTargetRateBudget;
            (_odbcOptions.EngRate, _odbcOptions.DraftRate, _odbcOptions.TargetBillingRate) = a;
            _odbcOptions.UseTargetRateBudget = _appliedTargetRateBudget;
            return changed;
        }

        /// <summary>D01: after a failed or cancelled switch the scope buttons show the scope of the rows on screen.</summary>
        private void RevertScopeToShownRows(string? error)
        {
            if (_shownWatchlistOnly is not bool shown) return;
            var switched = shown != _showWatchlistOnly;
            if (switched) ShowWatchlistOnly = shown;
            ExecutiveSummary.SetScope(ShownScopeLabel, Rows.Count);   // always: the summary is built from these rows next
            if (switched)
            {
                if (!string.IsNullOrEmpty(error))
                    ErrorMessage = error + $"\n\nThe window still shows the {(shown ? "hot list" : "all active")} projects.";
            }
        }

        private void NotifyLoadState()
        {
            OnPropertyChanged(nameof(CanRefresh));
            OnPropertyChanged(nameof(IsRefreshing));
            OnPropertyChanged(nameof(StatusHint));
            OnPropertyChanged(nameof(CanExportUtilization));
            OnPropertyChanged(nameof(TotalsVisibility));
            OnPropertyChanged(nameof(NotLoadedVisibility));
            OnPropertyChanged(nameof(ClientCountDisplay));
            OnPropertyChanged(nameof(DataStateMessage));
            OnPropertyChanged(nameof(DataStateVisibility));
            OnPropertyChanged(nameof(PortfolioVisibility));
            OnPropertyChanged(nameof(LaborCodeNoteVisibility));
            OnPropertyChanged(nameof(OverviewCardLine));
        }

        /// <summary>
        /// D102 (Codex 20 Dec): a count is shown only while it is known. A hot-list load knows only the hot-list count,
        /// so the all-active count is cleared (it used to keep an old figure); an all-active load knows both.
        /// </summary>
        private void UpdateScopeCounts(IReadOnlyList<FinancialsProjectRow> rows, bool watchlistOnly)
        {
            if (watchlistOnly)
            {
                _watchlistCount = rows.Count;
                _allActiveCount = null;
            }
            else
            {
                _allActiveCount = rows.Count;
                _watchlistCount = rows.Count(r => r.IsOnHotlist);
            }

            OnPropertyChanged(nameof(WatchlistCountDisplay));
            OnPropertyChanged(nameof(AllActiveCountDisplay));
        }

        private void RecalcPortfolio()
        {
            // Shares are of the rated jobs; a job with no hours budget is said apart, not counted (row 10464).
            var noBudget = UtilizationRows.Count(r => r.ConfidenceLevel == DeliveryConfidenceLevel.NoBudget);
            PortfolioNoBudgetNote = PortfolioHealthCounts.NoBudgetNote(noBudget);
            OnPropertyChanged(nameof(PortfolioNoBudgetNote));
            var usdToCad = LastSnapshot?.UsdToCadRate ?? FxRates.UnloadedRate;
            var total = UtilizationRows.Count - noBudget;
            if (total <= 0)
            {
                PortfolioCriticalCount = 0;
                PortfolioAtRiskCount = 0;
                PortfolioWatchCount = 0;
                PortfolioHighConfidenceCount = 0;

                PortfolioCriticalPct = 0.0;
                PortfolioAtRiskPct = 0.0;
                PortfolioWatchPct = 0.0;
                PortfolioHighConfidencePct = 0.0;
                PortfolioRiskExposureFee = 0.0;

                OnPropertyChanged(nameof(PortfolioCriticalCount));
                OnPropertyChanged(nameof(PortfolioAtRiskCount));
                OnPropertyChanged(nameof(PortfolioWatchCount));
                OnPropertyChanged(nameof(PortfolioHighConfidenceCount));
                OnPropertyChanged(nameof(PortfolioCriticalPct));
                OnPropertyChanged(nameof(PortfolioAtRiskPct));
                OnPropertyChanged(nameof(PortfolioWatchPct));
                OnPropertyChanged(nameof(PortfolioHighConfidencePct));
                OnPropertyChanged(nameof(PortfolioRiskExposureFee));
                return;
            }

            var critical = 0;
            var atRisk = 0;
            var watch = 0;
            var high = 0;
            var riskExposureFee = 0.0;

            foreach (var r in UtilizationRows)
            {
                switch (r.ConfidenceLevel)
                {
                    case DeliveryConfidenceLevel.Critical:
                        critical++;
                        // The row keeps its own currency; the exposure is CAD, like the Total Fees above it.
                        riskExposureFee += OrgFx.IsUsaOrg(r.Project.Org) ? r.Fee * usdToCad : r.Fee;
                        break;
                    case DeliveryConfidenceLevel.AtRisk:
                        atRisk++;
                        break;
                    case DeliveryConfidenceLevel.Watch:
                        watch++;
                        break;
                    case DeliveryConfidenceLevel.HighConfidence:
                        high++;
                        break;
                }
            }

            PortfolioCriticalCount = critical;
            PortfolioAtRiskCount = atRisk;
            PortfolioWatchCount = watch;
            PortfolioHighConfidenceCount = high;

            PortfolioCriticalPct = (double)critical / total;
            PortfolioAtRiskPct = (double)atRisk / total;
            PortfolioWatchPct = (double)watch / total;
            PortfolioHighConfidencePct = (double)high / total;
            PortfolioRiskExposureFee = riskExposureFee;

            OnPropertyChanged(nameof(PortfolioCriticalCount));
            OnPropertyChanged(nameof(PortfolioAtRiskCount));
            OnPropertyChanged(nameof(PortfolioWatchCount));
            OnPropertyChanged(nameof(PortfolioHighConfidenceCount));
            OnPropertyChanged(nameof(PortfolioCriticalPct));
            OnPropertyChanged(nameof(PortfolioAtRiskPct));
            OnPropertyChanged(nameof(PortfolioWatchPct));
            OnPropertyChanged(nameof(PortfolioHighConfidencePct));
            OnPropertyChanged(nameof(PortfolioRiskExposureFee));
        }

        private bool _trendRead = true;

        // D03 (third review, 23 Dec): true once PortfolioTrend holds the series of the rows on screen. Between the moment a new
        // scope's rows are put up and the moment its trend has been read, the chart still holds the scope before; the
        // Executive Summary is not handed that series (TrendForSummary).
        private bool _trendIsOfShownRows = true;

        /// <summary>The weekly series to hand to the Executive Summary with the rows on screen: null when it could not be read, or is
        /// still the series of another scope, so the summary reads its own scope's series and never pairs the two.</summary>
        internal PortfolioTrendPoint[]? TrendForSummary()
            => LastSnapshot is not null && _trendRead && _trendIsOfShownRows ? PortfolioTrend.ToArray() : null;

        private async Task PersistSnapshotAndLoadTrendAsync(string scope, int version, DateTime capturedUtc, CancellationToken ct)
        {
            _trendRead = true;
            if (UtilizationRows.Count <= 0)
            {
                PortfolioTrend.Clear();
                _trendIsOfShownRows = true;
                return;
            }

            // The scope AND the counts of THIS load are what is written (D01; second review 21 Dec, R3): the counts were
            // read from the live rows after an await, when a newer load may have filled them with the other scope's.
            var counts = PortfolioHealthCounts.From(UtilizationRows);
            try
            {
                await _portfolioStore.EnsureSchemaAsync(ct);
                // D01 (third review, 23 Dec): a load a newer one has overtaken does not save its counts. It was checked only
                // after the save, so an older refresh held up here wrote its counts over the newer one's. The store also
                // refuses a count captured before the one it holds (the time this load finished reading is handed in).
                if (version != _requestVersion) return;
                await _portfolioStore.TryInsertSnapshotAsync(DateTime.Today, scope, counts.Healthy, counts.Watch, counts.Critical, counts.Total, ct, capturedUtc);

                var start = DateTime.Today.AddDays(-7 * 12);
                var rows = await _portfolioStore.LoadSnapshotsAsync(start, scope, ct);

                if (version != _requestVersion) return; // a newer load owns the trend

                // The store returns the last snapshot of each week, at most SqlFinancialPortfolioSnapshotStore.WeeksShown of them
                // (D66): one limit, so this chart and the Executive Summary's hold the same weeks.
                PortfolioTrend.Clear();
                _trendIsOfShownRows = true;
                foreach (var s in rows)
                {
                    PortfolioTrend.Add(new PortfolioTrendPoint(
                        s.SnapshotDate,
                        s.HealthyCount,
                        s.WatchCount,
                        s.CriticalCount,
                        s.TotalProjects,
                        s.StoredUtc?.ToLocalTime()));
                }
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Financials: the portfolio trend for {Scope} could not be saved or read.", scope);
                if (version == _requestVersion) _trendRead = false;
                // Non-fatal: Financials data can still be displayed without persistence/trend. An overtaken load's failure
                // or cancellation leaves the newer load's trend alone.
                if (version == _requestVersion) { PortfolioTrend.Clear(); _trendIsOfShownRows = true; }
            }
        }

        private bool UtilizationFilter(object obj)
        {
            if (obj is not UtilizationRow r) return false;
            return MatchesUtilizationFilters(r.Pm, r.RiskStatus, r.ProjectName, r.Wbs1);
        }

        private bool DraftUtilizationFilter(object obj)
        {
            if (obj is not DraftUtilizationRow r) return false;
            return MatchesUtilizationFilters(r.Pm, r.RiskStatus, r.ProjectName, r.Wbs1);
        }

        private bool MatchesUtilizationFilters(string pmValue, string riskValue, string projectName, string wbs1)
            => UtilizationRow.MatchesFilters(SelectedUtilizationPm, SelectedUtilizationRisk, UtilizationSearchText, pmValue, riskValue, projectName, wbs1);

        private void BuildUtilizationPmOptions(List<FinancialsProjectRow> rows)
            => UtilizationRow.RebuildPmOptions(UtilizationPmOptions, rows, SelectedUtilizationPm, pm => SelectedUtilizationPm = pm);

        /// <summary>Row 2-7 (third review, 23 Dec): what is not posted yet, in words. A pending credit lowers the billed figure and says so.</summary>
        internal static string PendingWords(double amount)
            => amount < 0 ? $"a credit of ${-amount:N0} issued but not yet posted" : $"${amount:N0} of invoices issued but not yet posted";
        private static string SignedDollars(double amount) => $"{(amount < 0 ? "-" : "+")}${Math.Abs(amount):N0}";

        // ── IAiContextProvider ──────────────────────────────────────────

        string Services.IAiContextProvider.ProviderName => "Financials (Active Projects)";
        bool Services.IAiContextProvider.HasData => Rows.Count > 0;

        string Services.IAiContextProvider.BuildContext()
        {
            // Snapshot the ObservableCollection<T> properties up front.
            // BuildContext runs on AppAiContextBuilder's worker thread while
            // refresh paths mutate these on the UI thread; without the
            // snapshot a refresh mid-Ask silently drops this section
            // (Batch 102 audit pattern).
            var rowsSnapshot = Rows.ToArray();
            var clientRowsSnapshot = ClientRows.ToArray();
            var execKpisSnapshot = ExecutiveSummary.Kpis.ToArray();

            var sb = new System.Text.StringBuilder();
            var headlineBilled = _headline.HasUnpostedBilling
                ? $"Billed: ${_headline.TotalFeeBilled:N0} in posted months, ${_headline.TotalFeeBilledWithUnposted:N0} in all, including {PendingWords(_headline.TotalUnpostedFeeBilled)} ({_headline.PercentFeeUnbilled:P0} of the fee unbilled, counting both)"
                : $"Billed: ${_headline.TotalFeeBilled:N0} ({_headline.PercentFeeUnbilled:P0} unbilled)";
            sb.AppendLine($"Projects shown ({(ShownScopeKey == PortfolioSnapshotScope.Watchlist ? "Hot list: the Deltek hot list only, not every active project" : "all active projects")}): {rowsSnapshot.Length} projects, Total Fee: ${_headline.TotalFees:N0} CAD-equivalent, " +
                $"{headlineBilled}, " +
                $"Hours Spent: {_headline.HoursSpent:N0} (every job); Hours Budgeted: {_headline.HoursBudgeted:N0}; {_headline.PercentHoursSpent:P0} of the budget spent ({_headline.HoursSpentOnBudgetedJobs:N0} engineering plus drafting hours on the jobs that have a budget); {_headline.HoursLeftText}, {_headline.HoursOverText} ({_headline.HoursLeftOverNote})");
            // Active vs In-Collections split — match the headline tile so AI
            // narrative + the dashboard agree. When there's no collections
            // exposure the call-out collapses to a single line.
            if (ClientsHasCollectionsExposure)
            {
                sb.AppendLine($"Active AR: ${ClientsOutstandingRegular:N0} (90+: ${ClientsOutstanding90PlusRegular:N0})");
                sb.AppendLine($"In Collections (legal limbo): ${ClientsOutstandingInCollections:N0} (90+: ${ClientsOutstanding90PlusInCollections:N0})");
            }
            else
            {
                sb.AppendLine($"Total Outstanding AR: ${ClientsOutstanding:N0}");
                sb.AppendLine($"Total 90+ AR: ${ClientsOutstanding90Plus:N0}");
            }
            sb.AppendLine(ArWording.Basis.Trim());   // row 2-35d (third review)
            if (ClientsUndatedArNote.Length > 0) sb.AppendLine(ClientsUndatedArNote);   // row 2-13
            sb.AppendLine($"Delivery Confidence: {PortfolioHighConfidencePct:P0} Healthy, {PortfolioWatchPct:P0} Watch, " +
                $"{PortfolioAtRiskPct:P0} At Risk, {PortfolioCriticalPct:P0} Critical" +
                (PortfolioNoBudgetNote.Length > 0 ? $"; {PortfolioNoBudgetNote}" : ""));
            sb.AppendLine($"Risk Exposure Fee: ${PortfolioRiskExposureFee:N0} CAD-equivalent");
            var cashKpi = execKpisSnapshot.FirstOrDefault(k => string.Equals(k.Title, "Cash Position", StringComparison.OrdinalIgnoreCase));
            if (cashKpi != null)
            {
                sb.AppendLine($"Cash Position: {cashKpi.ValueText} CAD-equivalent");
                if (!string.IsNullOrWhiteSpace(cashKpi.SubText))
                    sb.AppendLine($"Cash breakdown: {cashKpi.SubText}");
                if (cashKpi.CashAccountRows != null && cashKpi.CashAccountRows.Count > 0)
                {
                    sb.AppendLine("Cash accounts included:");
                    foreach (var account in cashKpi.CashAccountRows)
                    {
                        // Row 2-35e (third review, 23 Dec): each balance with its currency; "$" alone did not say which dollars.
                        sb.AppendLine(string.Format(
                            System.Globalization.CultureInfo.CurrentCulture,
                            "  {0} {1} ({2}): {3} {4:N0}",
                            account.Company,
                            account.Account,
                            account.Org,
                            string.IsNullOrWhiteSpace(account.Currency) ? "currency not stated" : account.Currency.Trim(),
                            account.Balance));
                    }
                }
            }
            sb.AppendLine();

            foreach (var r in rowsSnapshot.Take(200))
            {
                sb.Append($"  {r.Wbs1} {r.Name} | PM: {r.Pm} | DM: {r.DraftingManager} | ");
                var rowBilled = r.HasUnpostedBilling
                    ? $"Billed: {r.PercentBilled:P0} posted, {r.PercentBilledWithUnposted:P0} all-in ({SignedDollars(r.UnpostedFeeBilled * r.Fx)} unposted)"
                    : $"Billed: {r.PercentBilled:P0}";
                sb.Append($"Fee: ${r.TotalFeeCad:N0} CAD | {rowBilled} | ");
                sb.Append($"Eng: {r.EngHrs:N0}/{r.EngBudget:N0} ({r.EngPercentText}) | ");   // row 10572: a dash on a job with no budget, as on the grid
                sb.Append($"Draft: {r.DraftHrs:N0}/{r.DraftBudget:N0} ({r.DraftPercentText})");
                if (r.IsOnHotlist) sb.Append(" [HOT LIST]");
                sb.AppendLine();
            }

            if (clientRowsSnapshot.Length > 0)
            {
                sb.AppendLine();
                sb.AppendLine("--- CLIENT SUMMARY ---");
                foreach (var c in clientRowsSnapshot.Take(30))
                {
                    var flags = "";
                    if (c.IsCold) flags += " [COLD]";
                    if (c.HasArRisk) flags += " [AR-RISK]";
                    if (c.IsRepeatClient) flags += " [REPEAT]";
                    var lastActivity = c.LastActivityDate.HasValue ? c.LastActivityDate.Value.ToString("yyyy-MM") : "n/a";
                    sb.AppendLine($"  {c.ClientName} | {c.ProjectCount} proj | ${c.LifetimeFee:N0} lifetime | " +
                        $"{c.ActiveProjectCount} active | last {lastActivity} | Out ${c.Outstanding:N0} | " +
                        $"90+ ${c.Outstanding90Plus:N0} | Tenure {c.YearsAsClient:N1}yr{flags}");
                }
            }

            // Methodology emission removed in Batch 92c — MCP tool descriptions
            // + system prompt carry the canonical methodology (LaborCodes 10-60
            // included, 70/80 excluded, etc.). Cached LLM-side.
            return sb.ToString();
        }

        // BuildLocalContext is "user is focused on THIS specific element" —
        // the row the engineer clicked before asking the question. Distinct
        // from BuildContext (full screen snapshot reached via the registered
        // builder). When both a project row AND a client row are highlighted,
        // emit both; when neither is, return empty (the builder's screen-level
        // BuildContext still gives Claude plenty to work with).
        //
        // Batch 64 introduced this — previously this method either returned
        // "" (pre-Batch 60, AI blind) or duplicated BuildContext (Batch 62,
        // worked but wasted tokens with no extra signal).
        string Services.IAiContextProvider.BuildLocalContext()
        {
            var sb = new System.Text.StringBuilder();
            var p = _selectedProject;
            if (p != null)
            {
                sb.AppendLine("Selected project (user is asking about this row):");
                sb.AppendLine($"  WBS1: {p.Wbs1}  Name: {p.Name}");
                sb.AppendLine($"  PM: {p.Pm}  Drafting Manager: {p.DraftingManager}  Phase: {p.Phase}");
                sb.AppendLine($"  Fee: ${p.TotalFeeCad:N0} CAD  (Fixed: ${p.Fee * p.Fx:N0}  Hourly: ${p.HourlyRevenue * p.Fx:N0}; every amount of this project is in CAD, as on the screen)");
                var rowBilled = p.HasUnpostedBilling
                    ? $"posted ${p.FeeBilled * p.Fx:N0} ({p.PercentBilled:P0}); all-in ${p.FeeBilledCad:N0} ({p.PercentBilledWithUnposted:P0}) including {PendingWords(p.UnpostedFeeBilled * p.Fx)}"
                    : $"${p.FeeBilledCad:N0} ({p.PercentBilled:P0})";
                sb.AppendLine($"  Billed: {rowBilled}");
                sb.AppendLine($"  Eng Hrs: {p.EngHrs:N0}/{p.EngBudget:N0} ({p.EngPercentText})  Draft Hrs: {p.DraftHrs:N0}/{p.DraftBudget:N0} ({p.DraftPercentText})");
                sb.AppendLine($"  Health: {p.HealthStatus}");
                sb.AppendLine($"  Direct Labor Cost: ${p.TotalDirectLaborCost * p.Fx:N0}  Supplier Costs: ${p.SupplierCostCad:N0}");
                sb.AppendLine($"  Multiplier: {p.Multiplier:N2}  Margin: {p.Margin:P1}  Profit: ${p.ProfitCad:N0}");
                sb.AppendLine($"  {FinancialCaveats.AssumeOverheadRateShort}");   // row 10707: Margin and Profit rest on it
                sb.AppendLine($"  {FinancialCaveats.AssumeSupplierCostOnJobs}");   // row 2-35b (third review): so do the supplier costs
            }
            var c = _selectedClient;
            if (c != null)
            {
                if (sb.Length > 0) sb.AppendLine();
                sb.AppendLine("Selected client (user is asking about this client rollup):");
                sb.AppendLine($"  {c.ClientName}  ({c.ProjectCount} projects total, {c.ActiveProjectCount} active)");
                sb.AppendLine($"  Lifetime Fee: ${c.LifetimeFee:N0}  Billed: ${c.LifetimeBilledWithUnposted:N0}");
                sb.AppendLine($"  Lifetime Direct Labor Cost: ${c.LifetimeDirectLaborCost:N0}  Supplier Costs: ${c.LifetimeSubconsultantCost:N0}");
                sb.AppendLine($"  Lifetime Multiplier: {c.LifetimeMultiplier:N2}  Profit: ${c.LifetimeProfitDollars:N0}");
                sb.AppendLine($"  {FinancialCaveats.AssumeOverheadRateShort}");   // row 10707: Profit rests on it
                sb.AppendLine($"  {FinancialCaveats.AssumeSupplierCostOnJobs}");   // row 2-35b (third review)
                sb.AppendLine($"  Outstanding AR: ${c.Outstanding:N0}  90+: ${c.Outstanding90Plus:N0}  Tenure: {c.YearsAsClient:N1} years");
                sb.AppendLine($"  {ArWording.Basis.Trim()}");   // row 2-35d (third review): what the AR figures hold, as on the Clients page
            }
            return sb.ToString();
        }
    }
}
