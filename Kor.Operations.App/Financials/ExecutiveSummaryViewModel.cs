#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Kor.Operations.Core;
using Kor.Operations.Services;

namespace Kor.Operations.Financials
{
    public sealed class ExecutiveSummaryViewModel : ObservableObject, IAiContextProvider
    {
        private readonly ExecutiveSummaryService _svc;
        private int _requestVersion;
        private DateTimeOffset? _lastUpdated;
        private string _statusHint = "";

        public ExecutiveSummaryViewModel(ExecutiveSummaryService svc)
        {
            _svc = svc ?? throw new ArgumentNullException(nameof(svc));
        }

        public ObservableCollection<KpiCardVm> Kpis { get; } = new();
        public ObservableCollection<TrendCardVm> Trends { get; } = new();
        public ObservableCollection<AlertVm> Alerts { get; } = new();

        public string LastUpdatedDisplay
        {
            get
            {
                if (!_lastUpdated.HasValue) return "Not yet";
                var stamp = _lastUpdated.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss");
                var elapsed = DateTimeOffset.Now - _lastUpdated.Value;
                var ago = elapsed.TotalMinutes < 1 ? "just now"
                    : elapsed.TotalMinutes < 60 ? $"{(int)elapsed.TotalMinutes}m ago"
                    : elapsed.TotalHours < 24 ? $"{(int)elapsed.TotalHours}h ago"
                    : $"{(int)elapsed.TotalDays}d ago";
                return $"{stamp} ({ago})";
            }
        }

        public string StatusHint => _statusHint ?? "";

        public DateTime? MaxPostedPeriod { get; private set; }

        private bool _snapshotLoaded = true;
        private bool _deltekLoaded = true;
        private bool _trendLoaded = true;
        private IReadOnlyList<string> _schemaDrift = Array.Empty<string>();
        private IReadOnlyList<string> _loaderFailures = Array.Empty<string>();

        public string SchemaDriftBanner
        {
            get
            {
                var (missing, couldNotRun) = SchemaCheckMessages.Split(_schemaDrift);
                var parts = new List<string>();
                if (missing.Count > 0)
                    parts.Add($"Deltek schema drift detected — these expected columns are missing from the live catalog: {string.Join(", ", missing)}. Tiles depending on these columns may show $0 or empty values. Verify the Deltek upgrade or update DeltekSchemaValidator.ExpectedColumns.");
                if (couldNotRun.Count > 0)
                    parts.Add($"The Deltek schema check could not run, so whether the expected columns exist is unknown: {string.Join("; ", couldNotRun)}. It is tried again on the next refresh.");
                return string.Join(" ", parts);
            }
        }

        public Visibility SchemaDriftVisibility => _schemaDrift.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        public string LoaderFailuresBanner =>
            _loaderFailures.Count == 0
                ? ""
                : $"Loader failure{(_loaderFailures.Count == 1 ? string.Empty : "s")} this refresh — affected tiles may show $0 or stale values:\n  • {string.Join("\n  • ", _loaderFailures)}";

        public Visibility LoaderFailuresVisibility => _loaderFailures.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        public string DataFreshnessBanner
        {
            get
            {
                var missing = new List<string>(3);
                if (!_snapshotLoaded) missing.Add("project portfolio");
                if (!_deltekLoaded) missing.Add("Deltek financials");
                if (!_trendLoaded) missing.Add("portfolio trend history");
                if (missing.Count == 0) return "";
                var when = _lastUpdated?.LocalDateTime.ToString("HH:mm") ?? "the last refresh";
                return $"Some sources could not be refreshed at {when} — {string.Join(", ", missing)}. Showing latest available values for tiles that did load.";
            }
        }

        public Visibility DataFreshnessVisibility =>
            (_snapshotLoaded && _deltekLoaded && _trendLoaded) ? Visibility.Collapsed : Visibility.Visible;

        public string DataFreshnessSeverity
        {
            get
            {
                var failed = (_snapshotLoaded ? 0 : 1) + (_deltekLoaded ? 0 : 1) + (_trendLoaded ? 0 : 1);
                return failed switch
                {
                    0 => "",
                    1 => "Info",
                    _ => "Warning"
                };
            }
        }

        public string ScopeLabel { get; private set; } = "";
        public int ScopeProjectCount { get; private set; }
        public string ScopeEcho => string.IsNullOrEmpty(ScopeLabel) ? "" : _scopeCountKnown ? $"Scope: {ScopeLabel}  {ScopeProjectCount:N0} projects" : $"Scope: {ScopeLabel}";
        private bool _scopeCountKnown = true;

        // Round 1, 23: the scope the figures on screen were built for (null before the first build). When the scope is
        // switched they are not shown under the new name; they come back with the new figures, or when the scope goes back.
        private string? _figuresScope;
        private bool FiguresAreForScope => _figuresScope is null
            ? Kpis.Count + Trends.Count + Alerts.Count > 0
            : string.Equals(_figuresScope, ScopeLabel, StringComparison.Ordinal);
        public Visibility FiguresVisibility => FiguresAreForScope ? Visibility.Visible : Visibility.Collapsed;
        public string FiguresMessage => FiguresAreForScope ? ""
            : _refreshFailed ? "The Executive Summary could not be read. Press Refresh to try again."
            : string.IsNullOrEmpty(ScopeLabel) ? "Loading the figures…" : $"Loading the {ScopeLabel} figures…";
        public Visibility FiguresMessageVisibility => FiguresAreForScope ? Visibility.Collapsed : Visibility.Visible;
        private bool _refreshFailed;

        private void NotifyFigures()
        {
            OnPropertyChanged(nameof(FiguresVisibility));
            OnPropertyChanged(nameof(FiguresMessage));
            OnPropertyChanged(nameof(FiguresMessageVisibility));
        }
        public Visibility ScopeEchoVisibility => string.IsNullOrEmpty(ScopeLabel) ? Visibility.Collapsed : Visibility.Visible;

        /// <param name="count">Null while the scope's projects are still being read.</param>
        public void SetScope(string label, int? count)
        {
            ScopeLabel = label ?? "";
            _scopeCountKnown = count is not null;
            ScopeProjectCount = Math.Max(0, count ?? 0);
            NotifyFigures();
            OnPropertyChanged(nameof(ScopeLabel));
            OnPropertyChanged(nameof(ScopeProjectCount));
            OnPropertyChanged(nameof(ScopeEcho));
            OnPropertyChanged(nameof(ScopeEchoVisibility));
        }

        public string PostingLagBanner
        {
            get
            {
                return FinancialPostingPeriodLabels.DeltekPostedThrough(MaxPostedPeriod, normalCloseLagAtTwoMonths: true);
            }
        }

        public Visibility PostingLagVisibility => PostingLagMonths >= 2 ? Visibility.Visible : Visibility.Collapsed;
        public string PostingLagSeverity => PostingLagMonths switch
        {
            2 => "Info",
            >= 3 => "Warning",
            _ => string.Empty
        };

        private int PostingLagMonths
        {
            get
            {
                if (!MaxPostedPeriod.HasValue) return 0;
                var postedMonth = new DateTime(MaxPostedPeriod.Value.Year, MaxPostedPeriod.Value.Month, 1);
                var currentMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
                return (currentMonth.Year - postedMonth.Year) * 12 + currentMonth.Month - postedMonth.Month;
            }
        }

        public async Task RefreshAsync(
            bool forceRefresh,
            FinancialsSnapshot? existingSnapshot,
            PortfolioTrendPoint[]? existingTrend,
            UtilizationRow[]? existingUtilRows,
            CancellationToken ct,
            string trendScope = Kor.Operations.Data.PortfolioSnapshotScope.Watchlist)
        {
            // D03 (Codex 20 Dec): the newest request wins; a forced refresh while another load runs is no longer dropped.
            var version = ++_requestVersion;
            var scope = ScopeLabel;
            _statusHint = "Loading...";
            _refreshFailed = false;
            OnPropertyChanged(nameof(StatusHint));
            NotifyFigures();

            try
            {
                var result = await _svc.GetExecutiveSummaryAsync(forceRefresh, existingSnapshot, existingTrend, existingUtilRows, ct, trendScope)
                    .ConfigureAwait(true);
                if (version != _requestVersion) return;

                Apply(result);
                _figuresScope = scope;
                NotifyFigures();
                _lastUpdated = result.GeneratedAt;
                _statusHint = "";
                OnPropertyChanged(nameof(LastUpdatedDisplay));
                OnPropertyChanged(nameof(StatusHint));
            }
            catch (OperationCanceledException)
            {
                // The last finished summary stays; only the "Loading..." of the newest request is cleared.
                if (version != _requestVersion) return;
                _statusHint = "";
                OnPropertyChanged(nameof(StatusHint));
            }
            catch (Exception ex)
            {
                if (version != _requestVersion) return;
                Serilog.Log.Error(ex, "ExecutiveSummaryViewModel.Refresh failed.");
                _statusHint = "Data unavailable (summary refresh failed).";
                _refreshFailed = true;
                NotifyFigures();
                OnPropertyChanged(nameof(StatusHint));
            }
            finally
            {
                // the newest request owns the status line; nothing else to reset
            }
        }

        private void Apply(ExecutiveSummaryResult result)
        {
            MaxPostedPeriod = result.MaxPostedPeriod;
            _snapshotLoaded = result.SnapshotLoaded;
            _deltekLoaded = result.DeltekLoaded;
            _trendLoaded = result.TrendLoaded;
            _schemaDrift = result.SchemaDriftMessages ?? Array.Empty<string>();
            _loaderFailures = result.LoaderFailureMessages ?? Array.Empty<string>();
            OnPropertyChanged(nameof(MaxPostedPeriod));
            OnPropertyChanged(nameof(PostingLagBanner));
            OnPropertyChanged(nameof(PostingLagVisibility));
            OnPropertyChanged(nameof(PostingLagSeverity));
            OnPropertyChanged(nameof(DataFreshnessBanner));
            OnPropertyChanged(nameof(DataFreshnessVisibility));
            OnPropertyChanged(nameof(DataFreshnessSeverity));
            OnPropertyChanged(nameof(SchemaDriftBanner));
            OnPropertyChanged(nameof(SchemaDriftVisibility));
            OnPropertyChanged(nameof(LoaderFailuresBanner));
            OnPropertyChanged(nameof(LoaderFailuresVisibility));

            Kpis.Clear();
            foreach (var k in result.Kpis)
                Kpis.Add(new KpiCardVm(k));

            Trends.Clear();
            foreach (var t in result.Trends)
            {
                Trends.Add(new TrendCardVm(t));
            }

            Alerts.Clear();
            foreach (var a in result.Alerts)
            {
                Alerts.Add(new AlertVm(
                    a.Title,
                    a.Message,
                    a.ProjectDrilldownRows,
                    a.ArOutstandingRows,
                    a.ArInvoiceRows,
                    a.BacklogRows,
                    a.BudgetBurnRows) { Scoped = a.Scoped });
            }
        }

        string IAiContextProvider.ProviderName => "Executive Summary KPIs (Deltek + portfolio store)";

        bool IAiContextProvider.HasData => Kpis.Count > 0 || Trends.Count > 0 || Alerts.Count > 0;

        string IAiContextProvider.BuildContext()
        {
            // Snapshot the three ObservableCollections up front. BuildContext
            // runs on AppAiContextBuilder's worker thread while the dashboard
            // refresh path mutates these on the UI thread; without the
            // snapshot a refresh mid-Ask silently drops this section
            // (Batch 102 audit pattern).
            var kpisSnapshot = Kpis.ToArray();
            var trendsSnapshot = Trends.ToArray();
            var alertsSnapshot = Alerts.ToArray();

            var sb = new StringBuilder();
            sb.AppendLine("Source: Executive Summary KPIs (Deltek + portfolio store)");
            if (!FiguresAreForScope)
            {
                sb.AppendLine("No figures are shown: " + FiguresMessage);
                return sb.ToString();
            }
            if (_lastUpdated.HasValue)
                sb.AppendLine($"Last updated: {_lastUpdated.Value.LocalDateTime:yyyy-MM-dd HH:mm:ss}");
            // 1-31b (third review, 23 Dec): the scope the scoped figures are for, as the copied text has it.
            if (!string.IsNullOrEmpty(ScopeLabel))
                sb.AppendLine($"{ScopeEcho} (the figures marked for the current scope; the firm-wide ones say so)");
            if (MaxPostedPeriod.HasValue)
                sb.AppendLine($"Max posted period: {MaxPostedPeriod.Value:yyyy-MM-dd}");

            if (kpisSnapshot.Length > 0)
            {
                sb.AppendLine("KPI headlines:");
                foreach (var kpi in kpisSnapshot)
                {
                    sb.Append("  ");
                    sb.Append(kpi.Title);
                    sb.Append(": ");
                    sb.Append(kpi.ValueText);
                    if (!string.IsNullOrWhiteSpace(kpi.SubText))
                    {
                        sb.Append(" - ");
                        sb.Append(kpi.SubText);
                        // Row 10707, item 7: the drill-in says these once, in its definition. Ask AI is not sent the definition, so they are said here.
                        if (string.Equals(kpi.Title, "Net Income (T12mo)", StringComparison.Ordinal))
                            sb.Append(' ').Append(FinancialCaveats.BadDebtNote).Append(' ').Append(FinancialCaveats.PnlAssumptionsNote(posted: true));
                    }
                    if (!string.IsNullOrWhiteSpace(kpi.StatusMessage))
                    {
                        sb.Append(" (");
                        sb.Append(kpi.StatusMessage);
                        sb.Append(')');
                    }
                    sb.AppendLine();
                }
            }

            var cash = kpisSnapshot.FirstOrDefault(k => string.Equals(k.Title, "Cash Position", StringComparison.OrdinalIgnoreCase));
            if (cash?.CashAccountRows is { Count: > 0 })
            {
                sb.AppendLine("Cash accounts included:");
                foreach (var account in cash.CashAccountRows)
                    sb.AppendLine($"  {account.Company} {account.Account} ({account.Org}): {account.Balance:C0} {account.CurrencyCode}");
            }

            if (trendsSnapshot.Length > 0)
            {
                // Surface the sparkline series alongside the headline (Batch 67).
                // Without the values, AI can only repeat the current snapshot;
                // with them, it can answer "is this trending up?" from context
                // — the most common follow-up question on a financial dashboard
                // — without firing a tool call.
                sb.AppendLine("Trend headlines (sparkline values are oldest → newest):");
                foreach (var trend in trendsSnapshot)
                {
                    sb.Append("  ");
                    sb.Append(trend.Title);
                    sb.Append(": ");
                    sb.Append(trend.ValueText);
                    if (!string.IsNullOrWhiteSpace(trend.StatusMessage))
                    {
                        sb.Append(" (");
                        sb.Append(trend.StatusMessage);
                        sb.Append(')');
                    }
                    sb.AppendLine();

                    var values = trend.Values;
                    if (values is { Length: >= 2 })
                    {
                        sb.Append("    values: ");
                        for (int i = 0; i < values.Length; i++)
                        {
                            if (i > 0) sb.Append(", ");
                            sb.Append(values[i].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                        }

                        var first = values[0];
                        var last = values[values.Length - 1];
                        if (Math.Abs(first) > 1e-9)
                        {
                            var deltaPct = (last - first) / Math.Abs(first) * 100.0;
                            var direction = deltaPct > 2.0 ? "rising"
                                : deltaPct < -2.0 ? "falling"
                                : "flat";
                            sb.Append(" (Δ ");
                            if (deltaPct >= 0) sb.Append('+');
                            sb.Append(deltaPct.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
                            sb.Append("% start→end; direction: ");
                            sb.Append(direction);
                            sb.Append(')');
                        }
                        sb.AppendLine();
                    }
                }
            }

            if (alertsSnapshot.Length > 0)
            {
                sb.AppendLine("Alerts:");
                foreach (var alert in alertsSnapshot)
                    sb.AppendLine($"  {alert.Title}: {alert.Message}");
            }

            // Methodology emission removed in Batch 92c — MCP tool descriptions
            // + system prompt carry KOR methodology canonically. Cached LLM-side.
            return sb.ToString();
        }

        string IAiContextProvider.BuildLocalContext() => ((IAiContextProvider)this).BuildContext();

        /// <summary>
        /// Plain-markdown snapshot of the dashboard for board-pack copy/paste
        /// into email/Teams. Mirrors what the user sees today: KPIs, trends,
        /// alerts, scope, and freshness banners.
        /// </summary>
        /// <summary>B4 (row 10464, 21 Dec): the text Copy Summary puts on the clipboard; null while the figures are not this
        /// scope's (a switch is running, or the read failed), when nothing is copied.</summary>
        public string? MarkdownSummaryToCopy() => FiguresAreForScope ? BuildMarkdownSummary() : null;

        /// <summary>B4: the words a scoped tile's copied text carries. Backlog copied on the hot list and on All active gave
        /// two amounts under the same words ("the hot list or All active, as chosen"). Empty for a firm-wide tile.</summary>
        internal string ScopeLineFor(string scopeBadgeText)
            => string.IsNullOrEmpty(scopeBadgeText) || string.IsNullOrEmpty(ScopeLabel) ? ""
                : $"Scope of this figure: {(ScopeLabel == FinancialsViewModel.HotListScopeLabel ? "the Deltek hot list only, not every active job" : "all active jobs")}"
                    + (_scopeCountKnown ? $" ({ScopeProjectCount:N0} project{(ScopeProjectCount == 1 ? "" : "s")})." : ".");

        public string BuildMarkdownSummary()
        {
            var sb = new StringBuilder();
            var when = _lastUpdated?.LocalDateTime.ToString("yyyy-MM-dd HH:mm") ?? "(not yet refreshed)";
            sb.AppendLine($"# Executive Summary — {when}");
            sb.AppendLine();

            if (!string.IsNullOrEmpty(ScopeLabel))
            {
                sb.AppendLine(_scopeCountKnown ? $"**Scope:** {ScopeLabel} · {ScopeProjectCount:N0} projects" : $"**Scope:** {ScopeLabel}");
                sb.AppendLine();
            }

            if (!FiguresAreForScope)
            {
                sb.AppendLine("No figures are shown: " + FiguresMessage);
                return sb.ToString();
            }

            if (!string.IsNullOrEmpty(SchemaDriftBanner))
            {
                sb.AppendLine($"> ⚠ {SchemaDriftBanner}");
                sb.AppendLine();
            }
            if (!string.IsNullOrEmpty(LoaderFailuresBanner))
            {
                sb.AppendLine($"> ⚠ {LoaderFailuresBanner}");
                sb.AppendLine();
            }
            if (!string.IsNullOrEmpty(DataFreshnessBanner))
            {
                sb.AppendLine($"> ℹ {DataFreshnessBanner}");
                sb.AppendLine();
            }
            if (!string.IsNullOrEmpty(PostingLagBanner))
            {
                sb.AppendLine($"> 📅 {PostingLagBanner}");
                sb.AppendLine();
            }

            if (Kpis.Count > 0)
            {
                sb.AppendLine("## Key Metrics");
                foreach (var k in Kpis)
                {
                    var scope = string.IsNullOrEmpty(k.ScopeBadgeText) ? "" : $" _({k.ScopeBadgeText})_";
                    sb.AppendLine($"- **{k.Title}:** {k.ValueText}{scope}");
                    // 1-31a (third review): what the figure is made of, its rate and its assumptions; the copy had the value only.
                    if (!string.IsNullOrWhiteSpace(k.SubText))
                        sb.AppendLine($"  - {k.SubText.Trim()}");
                    if (!string.IsNullOrWhiteSpace(k.StatusMessage))
                        sb.AppendLine($"  - {k.StatusMessage}");
                }
                sb.AppendLine();
            }

            if (Trends.Count > 0)
            {
                sb.AppendLine("## Trends");
                foreach (var t in Trends)
                {
                    var scope = string.IsNullOrEmpty(t.ScopeBadgeText) ? "" : $" _({t.ScopeBadgeText})_";
                    sb.AppendLine($"- **{t.Title}:** {t.ValueText}{scope}");
                    if (!string.IsNullOrWhiteSpace(t.StatusMessage))
                        sb.AppendLine($"  - {t.StatusMessage}");
                }
                sb.AppendLine();
            }

            if (Alerts.Count > 0)
            {
                sb.AppendLine("## Alerts");
                foreach (var a in Alerts)
                    sb.AppendLine($"- **{a.Title}:** {a.Message}");
                sb.AppendLine();
            }

            sb.AppendLine($"_Generated by Kor Operations · {DateTime.Now:yyyy-MM-dd HH:mm}_");
            return sb.ToString();
        }
    }

    public sealed class KpiCardVm
    {
        public string Title { get; }
        /// <summary>What the card shows as its title (OverBudgetNames.ShownTitle).</summary>
        public string DisplayTitle => OverBudgetNames.ShownTitle(Title);
        public string ValueText { get; }
        /// <summary>The value, and for a tile with no figure the reason, so it can be read without opening the tile.</summary>
        public string ValueToolTip => string.IsNullOrWhiteSpace(StatusMessage) ? ValueText : $"{ValueText}: {StatusMessage}";
        public string SubText { get; }
        public string InlineSubText { get; }
        public Visibility InlineSubTextVisibility { get; }
        public string StatusMessage { get; }
        public Visibility StatusVisibility { get; }
        public string ScopeBadgeText { get; }
        public Visibility ScopeBadgeVisibility { get; }
        public IReadOnlyList<KpiProjectDrilldownRow>? ProjectDrilldownRows { get; }
        public IReadOnlyList<KpiCashHistoryRow>? CashHistoryRows { get; }
        public IReadOnlyList<KpiCashAccountRow>? CashAccountRows { get; }
        public IReadOnlyList<KpiArOutstandingRow>? ArOutstandingRows { get; }
        public IReadOnlyList<KpiArInvoiceRow>? ArInvoiceRows { get; }
        public IReadOnlyList<KpiBacklogRow>? BacklogRows { get; }
        public IReadOnlyList<KpiBillingsRow>? BillingsRows { get; }
        public IReadOnlyList<KpiBudgetBurnRow>? BudgetBurnRows { get; }
        /// <summary>Item 5: built from the jobs of the scope chosen; the copied text says which.</summary>
        public bool Scoped { get; init; }
        public IReadOnlyList<KpiDeliveryRiskRow>? DeliveryRiskRows { get; }
        public IReadOnlyList<KpiUtilizationRow>? UtilizationRows { get; }

        public KpiCardVm(ExecutiveKpi k)
        {
            Title = k.Title ?? "";
            ValueText = k.ValueText ?? "";
            SubText = k.SubText ?? "";
            InlineSubText = k.InlineSubText ?? "";
            InlineSubTextVisibility = string.IsNullOrWhiteSpace(InlineSubText) ? Visibility.Collapsed : Visibility.Visible;
            StatusMessage = k.StatusMessage ?? "";
            StatusVisibility = string.IsNullOrWhiteSpace(StatusMessage) ? Visibility.Collapsed : Visibility.Visible;
            ScopeBadgeText = ScopeBadgeTextFor(k.Scope);
            ScopeBadgeVisibility = string.IsNullOrWhiteSpace(ScopeBadgeText) ? Visibility.Collapsed : Visibility.Visible;
            ProjectDrilldownRows = k.ProjectDrilldownRows;
            CashHistoryRows = k.CashHistoryRows;
            CashAccountRows = k.CashAccountRows;
            ArOutstandingRows = k.ArOutstandingRows;
            ArInvoiceRows = k.ArInvoiceRows;
            BacklogRows = k.BacklogRows;
            BillingsRows = k.BillingsRows;
            BudgetBurnRows = k.BudgetBurnRows;
            DeliveryRiskRows = k.DeliveryRiskRows;
            UtilizationRows = k.UtilizationRows;
        }

        private static string ScopeBadgeTextFor(ScopeKind scope)
            => scope switch
            {
                ScopeKind.Firmwide => "Firmwide",
                ScopeKind.Scoped => "Scoped",
                _ => string.Empty
            };
    }

    public sealed class TrendCardVm
    {
        public string Title { get; }
        /// <summary>What the card shows as its title (OverBudgetNames.ShownTitle).</summary>
        public string DisplayTitle => OverBudgetNames.ShownTitle(Title);
        public string ValueText { get; }
        public string StatusMessage { get; }
        public Visibility StatusVisibility { get; }
        public string ScopeBadgeText { get; }
        public Visibility ScopeBadgeVisibility { get; }

        public double[]? Values { get; }
        public IReadOnlyList<TrendPayerRow>? TrendPayerRows { get; }
        public IReadOnlyList<KpiDeliveryRiskRow>? DeliveryRiskRows { get; }

        public PointCollection Points { get; } = new();
        public Visibility SparklineVisibility { get; }

        public TrendCardVm(ExecutiveTrend t)
        {
            Title = t.Title ?? "";
            ValueText = t.ValueText ?? "";
            StatusMessage = t.StatusMessage ?? "";
            StatusVisibility = string.IsNullOrWhiteSpace(StatusMessage) ? Visibility.Collapsed : Visibility.Visible;
            ScopeBadgeText = ScopeBadgeTextFor(t.Scope);
            ScopeBadgeVisibility = string.IsNullOrWhiteSpace(ScopeBadgeText) ? Visibility.Collapsed : Visibility.Visible;

            Values = t.Values;
            TrendPayerRows = t.TrendPayerRows;
            DeliveryRiskRows = t.DeliveryRiskRows;

            if (Values == null || Values.Length < 2)
            {
                SparklineVisibility = Visibility.Collapsed;
                return;
            }

            SparklineVisibility = Visibility.Visible;
            foreach (var p in SparklineBuilder.Build(Values, width: 108, height: 22))
                Points.Add(p);
        }

        private static string ScopeBadgeTextFor(ScopeKind scope)
            => scope switch
            {
                ScopeKind.Firmwide => "Firmwide",
                ScopeKind.Scoped => "Scoped",
                _ => string.Empty
            };
    }

    internal static class SparklineBuilder
    {
        public static Point[] Build(double[] values, double width, double height)
        {
            if (values == null || values.Length < 2)
                return Array.Empty<Point>();

            double min = double.MaxValue;
            double max = double.MinValue;
            for (int i = 0; i < values.Length; i++)
            {
                var v = values[i];
                if (double.IsNaN(v) || double.IsInfinity(v)) continue;
                if (v < min) min = v;
                if (v > max) max = v;
            }

            if (min == double.MaxValue || max == double.MinValue)
                return Array.Empty<Point>();

            // flat line handling
            var span = Math.Abs(max - min);
            if (span < 1e-9) span = 1.0;

            var pts = new Point[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                var x = (values.Length == 1) ? 0 : (i * (width / (values.Length - 1)));
                var norm = (values[i] - min) / span;
                var y = height - (norm * height);
                pts[i] = new Point(x, y);
            }
            return pts;
        }
    }

    public sealed class AlertVm
    {
        public string Title { get; }
        /// <summary>What the card shows as its title (OverBudgetNames.ShownTitle).</summary>
        public string DisplayTitle => OverBudgetNames.ShownTitle(Title);
        public string Message { get; }
        public IReadOnlyList<KpiProjectDrilldownRow>? ProjectDrilldownRows { get; }
        public IReadOnlyList<KpiArOutstandingRow>? ArOutstandingRows { get; }
        public IReadOnlyList<KpiArInvoiceRow>? ArInvoiceRows { get; }
        public IReadOnlyList<KpiBacklogRow>? BacklogRows { get; }
        public IReadOnlyList<KpiBudgetBurnRow>? BudgetBurnRows { get; }
        /// <summary>Item 5: built from the jobs of the scope chosen; the copied text says which.</summary>
        public bool Scoped { get; init; }

        public AlertVm(
            string title,
            string message,
            IReadOnlyList<KpiProjectDrilldownRow>? projectDrilldownRows = null,
            IReadOnlyList<KpiArOutstandingRow>? arOutstandingRows = null,
            IReadOnlyList<KpiArInvoiceRow>? arInvoiceRows = null,
            IReadOnlyList<KpiBacklogRow>? backlogRows = null,
            IReadOnlyList<KpiBudgetBurnRow>? budgetBurnRows = null)
        {
            Title = title ?? "";
            Message = message ?? "";
            ProjectDrilldownRows = projectDrilldownRows;
            ArOutstandingRows = arOutstandingRows;
            ArInvoiceRows = arInvoiceRows;
            BacklogRows = backlogRows;
            BudgetBurnRows = budgetBurnRows;
        }
    }
}
