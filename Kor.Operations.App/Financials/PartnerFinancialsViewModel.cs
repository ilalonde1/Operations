#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Kor.Operations.App.Options;
using Kor.Operations.Core;
using Serilog;

namespace Kor.Operations.Financials
{
    public sealed class PartnerFinancialsFlatRow : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private bool _isExpanded;
        public bool IsExpanded
        {
            get => _isExpanded;
            set { _isExpanded = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded))); }
        }

        public bool IsHeader { get; }
        public string Label { get; }
        public string Wbs1 { get; }
        public string InfoText { get; }
        public double TotalBilled { get; }
        public double LastMo { get; }
        public double TwoMoAgo { get; }
        public double[] MonthlyBilled { get; }
        /// <summary>The months compared and plotted: to the last complete billed month while the year is still being billed
        /// (finding 4), all twelve for a finished year.</summary>
        public double[] PlottedMonths { get; }
        public int Streak { get; }
        public string StreakText { get; }
        public double YoyDelta { get; }
        public string YoyDeltaText { get; }
        public bool YoyPositive { get; }
        public bool YoyNeutral { get; }
        public string TrendArrow { get; }
        public bool TrendPositive { get; }
        public bool TrendNeutral { get; }
        public string SparklineColor { get; }
        public bool IsStale { get; }
        public double BarWidth { get; set; }

        public string JanText => FormatMoney(MonthlyBilled[0]);
        public string FebText => FormatMoney(MonthlyBilled[1]);
        public string MarText => FormatMoney(MonthlyBilled[2]);
        public string AprText => FormatMoney(MonthlyBilled[3]);
        public string MayText => FormatMoney(MonthlyBilled[4]);
        public string JunText => FormatMoney(MonthlyBilled[5]);
        public string JulText => FormatMoney(MonthlyBilled[6]);
        public string AugText => FormatMoney(MonthlyBilled[7]);
        public string SepText => FormatMoney(MonthlyBilled[8]);
        public string OctText => FormatMoney(MonthlyBilled[9]);
        public string NovText => FormatMoney(MonthlyBilled[10]);
        public string DecText => FormatMoney(MonthlyBilled[11]);
        public string LastMoText => FormatMoney(LastMo);
        public string TwoMoAgoText => FormatMoney(TwoMoAgo);

        private PartnerFinancialsFlatRow(
            bool isHeader,
            string label,
            string wbs1,
            string infoText,
            double totalBilled,
            double lastMo,
            double twoMoAgo,
            double[] monthlyBilled,
            int plottedMonths,
            int streak,
            string streakText,
            double yoyDelta,
            string yoyDeltaText,
            bool yoyPositive,
            bool yoyNeutral,
            string trendArrow,
            bool trendPositive,
            bool trendNeutral,
            string sparklineColor,
            bool isStale)
        {
            IsHeader = isHeader;
            Label = label;
            Wbs1 = wbs1;
            InfoText = infoText;
            TotalBilled = totalBilled;
            LastMo = lastMo;
            TwoMoAgo = twoMoAgo;
            MonthlyBilled = monthlyBilled;
            PlottedMonths = monthlyBilled.Take(plottedMonths).ToArray();
            Streak = streak;
            StreakText = streakText;
            YoyDelta = yoyDelta;
            YoyDeltaText = yoyDeltaText;
            YoyPositive = yoyPositive;
            YoyNeutral = yoyNeutral;
            TrendArrow = trendArrow;
            TrendPositive = trendPositive;
            TrendNeutral = trendNeutral;
            SparklineColor = sparklineColor;
            IsStale = isStale;
        }

        public static PartnerFinancialsFlatRow Header(string partnerName, int projectCount, double[] monthly12, double priorYearTotal, int lastMoPeriodIdx, int plottedMonths)
        {
            var total = monthly12.Sum();
            var lastMo = lastMoPeriodIdx >= 0 ? monthly12[lastMoPeriodIdx] : 0.0;
            var twoMo = lastMoPeriodIdx >= 1 ? monthly12[lastMoPeriodIdx - 1] : 0.0;
            // D73 (Codex 20 Dec): a dollar change from a zero prior year is a real change; it was shown as "-" while
            // the growth chart drew a bar. Only "no change" reads "-" now (the % is still undefined from zero).
            var yoyDelta = monthly12.Take(plottedMonths).Sum() - priorYearTotal;   // finding 4: the compared months of both years
            var yoyNeutral = Math.Abs(yoyDelta) < AnalyticsThresholds.RoundingDollarFloor;
            var (arrow, trendPos, trendNeu) = ComputeTrend(monthly12, lastMoPeriodIdx);
            var activeMonths = monthly12.Count(v => Math.Abs(v) > AnalyticsThresholds.RoundingDollarFloor);
            var sparklineColor = trendPos ? "#FF16A34A" : trendNeu ? "#FF6B7280" : "#FFEF4444";

            return new PartnerFinancialsFlatRow(
                true,
                partnerName,
                "",
                $"{projectCount} project{(projectCount == 1 ? "" : "s")} | {activeMonths}/12 active months",
                total,
                lastMo,
                twoMo,
                monthly12,
                plottedMonths,
                // D74 (Codex 20 Dec): the STREAK column is a streak on header rows too (Jan and Mar read "2 mo" here and
                // "1 mo" on the project); the active-month count stays in INFO.
                ComputeStreak(monthly12, lastMoPeriodIdx),
                ComputeStreak(monthly12, lastMoPeriodIdx) == 0 ? "-" : $"{ComputeStreak(monthly12, lastMoPeriodIdx)} mo",
                yoyDelta,
                yoyNeutral ? "-" : FormatDelta(yoyDelta),
                !yoyNeutral && yoyDelta >= 0,
                yoyNeutral,
                arrow,
                trendPos,
                trendNeu,
                sparklineColor,
                false);
        }

        public static PartnerFinancialsFlatRow Detail(string wbs1, string projectName, double[] monthly12, double priorYearTotal, int lastMoPeriodIdx, int plottedMonths)
        {
            var total = monthly12.Sum();
            var lastMo = lastMoPeriodIdx >= 0 ? monthly12[lastMoPeriodIdx] : 0.0;
            var twoMo = lastMoPeriodIdx >= 1 ? monthly12[lastMoPeriodIdx - 1] : 0.0;
            var yoyDelta = monthly12.Take(plottedMonths).Sum() - priorYearTotal;   // finding 4: the compared months of both years
            var yoyNeutral = Math.Abs(yoyDelta) < AnalyticsThresholds.RoundingDollarFloor; // D73: see Header
            var (arrow, trendPos, trendNeu) = ComputeTrend(monthly12, lastMoPeriodIdx);
            var streak = ComputeStreak(monthly12, lastMoPeriodIdx);
            var checkCount = Math.Min(3, lastMoPeriodIdx + 1);
            var isStale = checkCount > 0 &&
                          Enumerable.Range(lastMoPeriodIdx - checkCount + 1, checkCount)
                              .All(i => Math.Abs(monthly12[i]) < AnalyticsThresholds.RoundingDollarFloor);
            var sparklineColor = trendPos ? "#FF16A34A" : trendNeu ? "#FF6B7280" : "#FFEF4444";

            return new PartnerFinancialsFlatRow(
                false,
                $"    {wbs1}  |  {projectName}",
                wbs1,
                "",
                total,
                lastMo,
                twoMo,
                monthly12,
                plottedMonths,
                streak,
                streak == 0 ? "-" : $"{streak} mo",
                yoyDelta,
                yoyNeutral ? "-" : FormatDelta(yoyDelta),
                !yoyNeutral && yoyDelta >= 0,
                yoyNeutral,
                arrow,
                trendPos,
                trendNeu,
                sparklineColor,
                isStale);
        }

        private static int ComputeStreak(double[] m, int lastIdx)
        {
            var streak = 0;
            for (var i = lastIdx; i >= 0; i--)
            {
                if (Math.Abs(m[i]) > AnalyticsThresholds.RoundingDollarFloor) streak++;
                else break;
            }
            return streak;
        }

        private static (string arrow, bool positive, bool neutral) ComputeTrend(double[] m, int lastIdx)
        {
            if (lastIdx < 5) return ("", false, true);   // before June there are not six months to compare: no mark
            var last3 = (m[lastIdx] + m[lastIdx - 1] + m[lastIdx - 2]) / 3.0;
            var prev3 = (m[lastIdx - 3] + m[lastIdx - 4] + m[lastIdx - 5]) / 3.0;
            // P14 (round 2): the change is measured against the SIZE of the earlier average, so a credit is handled as the
            // number it is. From nothing to a credit is Down and from a credit to nothing is Up; a larger credit is Down and
            // a smaller one Up. It read flat whenever the earlier average was zero or a credit and the later was not positive.
            if (Math.Abs(prev3) < 0.01)
                return last3 > 0.01 ? ("Up", true, false) : last3 < -0.01 ? ("Down", false, false) : ("->", false, true);
            var band = Math.Abs(prev3) * 0.05;
            if (last3 > prev3 + band) return ("Up", true, false);
            if (last3 < prev3 - band) return ("Down", false, false);
            return ("->", false, true);
        }

        private static string FormatMoney(double value)
            => Math.Abs(value) < AnalyticsThresholds.RoundingDollarFloor
                ? "-"
                : value.ToString("C0", CultureInfo.CurrentCulture);

        private static string FormatDelta(double delta)
            => $"{(delta >= 0 ? "+" : "-")}{Math.Abs(delta).ToString("C0", CultureInfo.CurrentCulture)}";
    }

    public sealed class PartnerFinancialsChartEntry
    {
        public string PartnerName { get; }
        public double TotalBilled { get; }
        public double BarWidth { get; set; }
        public double YoyPositiveBarWidth { get; set; }
        public double YoyNegativeBarWidth { get; set; }
        public string YoyDeltaText { get; }
        public string LegendColor { get; set; } = "";

        public PartnerFinancialsChartEntry(string partnerName, double totalBilled, string yoyDeltaText)
        {
            PartnerName = partnerName;
            TotalBilled = totalBilled;
            YoyDeltaText = yoyDeltaText;
        }
    }

    public sealed class PartnerFinancialsMonthBar
    {
        public string PeriodLabel { get; }
        public string MonthLabel { get; }
        public string YearLabel { get; }
        public double TotalBilled { get; }
        public string Tooltip => $"{PeriodLabel}  {TotalBilled:C0}";
        public IReadOnlyList<PartnerFinancialsBarSegment> Segments { get; }

        public PartnerFinancialsMonthBar(string periodLabel, string monthLabel, string yearLabel, double totalBilled, IReadOnlyList<PartnerFinancialsBarSegment> segments)
        {
            PeriodLabel = periodLabel;
            MonthLabel = monthLabel;
            YearLabel = yearLabel;
            TotalBilled = totalBilled;
            Segments = segments;
        }
    }

    public sealed class PartnerFinancialsBarSegment
    {
        public double SegmentHeight { get; set; }
        public string Color { get; }
        public string Tooltip { get; }

        public PartnerFinancialsBarSegment(double segmentHeight, string color, string tooltip)
        {
            SegmentHeight = segmentHeight;
            Color = color;
            Tooltip = tooltip;
        }
    }

    public sealed class PartnerFinancialsYoyRow
    {
        public string Month { get; }
        public double LastYear { get; }
        public double CurrentYear { get; }
        public double Difference => CurrentYear - LastYear;
        public string LastYearText => ShownText(LastYear);
        public string CurrentYearText => ShownText(CurrentYear);
        public string DifferenceText => ShownDifference(LastYear, CurrentYear);

        /// <summary>Third review 3-12a: the ONE rounding of a figure of this table, a half dollar away from zero: the cell shows it and the
        /// difference subtracts it. The cells were written with "C0" on the unrounded figure, which takes a half to the even dollar
        /// ($100.50 read $100), so $100.00 and $100.50 both read $100 beside a difference of +$1.</summary>
        internal static double ShownDollars(double value) => Math.Round(value, 0, MidpointRounding.AwayFromZero) + 0.0;   // + 0.0: no "-$0"

        internal static string ShownText(double value) => ShownDollars(value).ToString("C0", CultureInfo.CurrentCulture);

        /// <summary>Second look, fault 17: the difference of the two figures AS SHOWN, so a reader who subtracts the two gets this figure.
        /// It can sit 1 from the rounded unrounded difference.</summary>
        internal static string ShownDifference(double lastYear, double currentYear)
        {
            var shown = ShownDollars(currentYear) - ShownDollars(lastYear);
            return $"{(shown >= 0 ? "+" : "-")}{Math.Abs(shown).ToString("C0", CultureInfo.CurrentCulture)}";
        }
        public string ChangePercentText { get; }
        public bool IsPositive => Difference >= 0;
        public bool IsNeutral => Math.Abs(LastYear) < AnalyticsThresholds.RoundingDollarFloor;

        public PartnerFinancialsYoyRow(string month, double lastYear, double currentYear)
        {
            Month = month;
            LastYear = lastYear;
            CurrentYear = currentYear;
            // A share of nothing, or of a net credit, means nothing (-100 to +100 read "-200%").
            ChangePercentText = lastYear < AnalyticsThresholds.RoundingDollarFloor
                ? "-"
                : PercentText.Of((currentYear - lastYear) / lastYear);
        }
    }

    public sealed class PartnerFinancialsViewModel : ObservableObject
    {
        private static readonly string[] MonthAbbr =
            { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };

        private static readonly string[] BarPalette =
        {
            "#FF3B82F6", "#FFEF4444", "#FF16A34A", "#FFD97706", "#FF8B5CF6",
            "#FF0891B2", "#FFDB2777", "#FF65A30D", "#FFF97316", "#FF475569"
        };

        private static readonly IReadOnlyDictionary<string, string> DisplayAliases =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["James DesRoches"] = "Jim DesRoches"
            };

        /// <summary>The first year the picker offers (the list was a fixed 2024, 2025, 2026 until D71).</summary>
        private const int FirstYear = 2024;

        private readonly BilledFinancialsService _service;
        private readonly FinancialsOptions _financialsOptions;
        private readonly Func<int, int, CancellationToken, Task<IReadOnlyList<BilledFinancialsService.PartnerBilledRevenueRow>>> _load;
        private readonly Func<DateTime> _today;
        private readonly Dictionary<PartnerFinancialsFlatRow, List<PartnerFinancialsFlatRow>> _detailsByHeader = new();
        private bool _isLoading;
        private string _errorMessage = "";
        private int _selectedYear;
        private double _resolvedUsdToCadRate;
        // The one read of the US dollar rule the rows on screen are converted on (FxRates; row 10572): taken when the rows are
        // loaded, kept while the year is switched. Every row converts at the rate of ITS OWN year, on both pages.
        private FxRates? _fx;
        private FxYearRate? _fxYear;
        // Third review D73: the years on screen (the grids, the year before beside them, the five years of the chart) that hold a
        // US dollar amount. Each converts at its own rate, so the badge is about all of them and not the chosen year alone.
        private int[] _usdYears = Array.Empty<int>();
        // D71 (Codex 20 Dec): every load is numbered and only the newest may change the screen, with the year it asked
        // for; _shownYear is the year of the rows on screen, where a failed switch goes back to. A second year asked
        // while one loaded used to be dropped (IsLoading), leaving the old year's rows under the new year's labels.
        private int _loadVersion;
        private int? _shownYear;

        public ObservableCollection<int> Years { get; } = new();
        public ObservableCollection<PartnerFinancialsFlatRow> CombinedRows { get; } = new();
        public ObservableCollection<PartnerFinancialsFlatRow> CadRows { get; } = new();
        public ObservableCollection<PartnerFinancialsFlatRow> UsdRows { get; } = new();
        public ObservableCollection<PartnerFinancialsChartEntry> ChartEntries { get; } = new();
        public ObservableCollection<PartnerFinancialsMonthBar> MonthBars { get; } = new();
        public ObservableCollection<PartnerFinancialsYoyRow> YoyRows { get; } = new();

        public PartnerFinancialsViewModel(BilledFinancialsService service, FinancialsOptions financialsOptions)
            : this(service, financialsOptions, null, null)
        {
        }

        /// <summary>Tests give the load and the clock (D71, Codex 20 Dec: the service is sealed over ODBC).</summary>
        internal PartnerFinancialsViewModel(
            BilledFinancialsService service,
            FinancialsOptions financialsOptions,
            Func<int, int, CancellationToken, Task<IReadOnlyList<BilledFinancialsService.PartnerBilledRevenueRow>>>? load,
            Func<DateTime>? today)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _financialsOptions = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));
            _load = load ?? _service.LoadPartnerBilledRevenueByPeriodAsync;
            _today = today ?? (() => DateTime.Today);
            // D71: the years run from FirstYear to this year (January 2027 could not be picked); years found in the
            // loaded rows are added as they arrive (AddYearsFrom).
            var thisYear = _today().Year;
            for (var y = Math.Min(FirstYear, thisYear); y <= thisYear; y++)
                Years.Add(y);
            _selectedYear = thisYear;
            ResolveFx();
        }

        public int SelectedYear
        {
            get => _selectedYear;
            set
            {
                var next = Years.Contains(value) ? value : Years.Last();
                if (_selectedYear == next) return;
                _selectedYear = next;
                ResolveFx();
                OnPropertyChanged();
                NotifyFx();
                _ = RefreshAsync(CancellationToken.None);
            }
        }

        public bool IsLoading
        {
            get => _isLoading;
            private set { _isLoading = value; OnPropertyChanged(); OnPropertyChanged(nameof(StatusHint)); NotifyFigures(); }
        }

        public string ErrorMessage
        {
            get => _errorMessage;
            private set { _errorMessage = value ?? ""; OnPropertyChanged(); OnPropertyChanged(nameof(HasError)); OnPropertyChanged(nameof(DataStateMessage)); }
        }

        public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
        public string StatusHint => IsLoading ? "Loading..." : "";
        /// <summary>Third review D73: true when any US dollar amount is on screen. The badge and its tooltip were hidden when the chosen
        /// year's rate was final, and with them a provisional rate of another year on screen and the mark on the 2025 rate.</summary>
        public bool HasUsdOnScreen => _usdYears.Length > 0;
        /// <summary>True when the rate of a year on screen that holds a US dollar amount is provisional: the badge is then amber.</summary>
        public bool IsFxProvisional => _fx is { } fx && _usdYears.Any(y => fx.ForYear(y, FxConfiguredUse.ByYear).IsProvisional);
        public string FxBadgeText => IsFxProvisional ? "FX provisional" : "FX rates";
        // Row 10572: each year converts at its own rate, so the tooltip names the rate of both years of the YoY (and, D73, of every
        // earlier year of the chart that holds US dollars), and for a provisional one the days it rests on and the last date.
        public string FxTooltip => _fx is null ? "" : FxTooltipFor(_fx, SelectedYear, _usdYears.Length == 0 ? null : _usdYears.Min());

        /// <summary>The badge's one tooltip (row 10707, item 8; the badge's text had a second, longer one): the rates, why the
        /// selected year's is provisional, what that means for the totals, and the mark on the 2025 rate.</summary>
        internal static string FxTooltipFor(FxRates fx, int year, int? fromYear = null)
        {
            var rate = fx.ForYear(year, FxConfiguredUse.ByYear);
            var from = Math.Min(fromYear ?? year - 1, year - 1);
            var provisional = Enumerable.Range(from, year - from + 1).Any(y => fx.ForYear(y, FxConfiguredUse.ByYear).IsProvisional);
            return "USD billings: " + fx.RatesNote(from, year, FxConfiguredUse.ByYear)
                   + (rate.Basis == FxRateBasis.Configured ? "" : " " + rate.Reason)   // a configured rate's reason is in the note already
                   + (provisional ? "\n\nWhile the rate is provisional, the totals in Canadian dollars should not be read as reconciled to the accounting team's final deck." : "")
                   + (rate.Reason.Contains(FinancialCaveats.UsRateAwaitingNote, StringComparison.Ordinal) ? "" : "\n\n" + FinancialCaveats.UsRateAwaitingNote);
        }

        private void NotifyFx()
        {
            OnPropertyChanged(nameof(HasUsdOnScreen));
            OnPropertyChanged(nameof(IsFxProvisional));
            OnPropertyChanged(nameof(FxBadgeText));
            OnPropertyChanged(nameof(FxTooltip));
        }

        /// <summary>D90 (Codex 20 Dec): a configured USD to CAD rate or year-table entry that was not used, in the Financials
        /// window's own words (one rule: FinancialsViewModel.FxConfigProblems). The options are fixed for the window's life.</summary>
        public string? FxConfigWarning => FinancialsViewModel.FxConfigProblems(_financialsOptions);
        public Visibility FxConfigWarningVisibility => string.IsNullOrEmpty(FxConfigWarning) ? Visibility.Collapsed : Visibility.Visible;
        public string CombinedGridTitle => $"CAD+USD Combined ({SelectedYear})";
        public string CadGridTitle => $"CAD Only ({SelectedYear})";
        public string UsdGridTitle => $"USD Only ({SelectedYear})";
        public string AsOfLabel { get; private set; } = "";
        public Visibility AsOfVisibility => FiguresVisibility == Visibility.Visible ? FinancialPostingPeriodLabels.VisibleWhenPresent(AsOfLabel) : Visibility.Collapsed;

        // Round 1, 23 and 27: rows and totals show only for the year picked: not $0 before the first load, and not the year
        // before under the new one's titles while it loads (a failed switch goes back to the year shown).
        public Visibility FiguresVisibility => _shownYear == _selectedYear ? Visibility.Visible : Visibility.Collapsed;
        public Visibility DataStateVisibility => _shownYear == _selectedYear ? Visibility.Collapsed : Visibility.Visible;
        public string DataStateMessage => _shownYear == _selectedYear ? ""
            : _isLoading ? $"Loading the {_selectedYear} partner billings from Deltek..."
            : HasError ? "Not loaded: see the message above, then Refresh."
            : "Not loaded yet.";

        private void NotifyFigures()
        {
            OnPropertyChanged(nameof(FiguresVisibility));
            OnPropertyChanged(nameof(DataStateVisibility));
            OnPropertyChanged(nameof(DataStateMessage));
            OnPropertyChanged(nameof(AsOfVisibility));
        }
        public string LastMoPeriodLabel { get; private set; } = "";
        public string TwoMoAgoPeriodLabel { get; private set; } = "";
        /// <summary>D73 (Ian 21 Dec): what the YoY compares, said beside it: a year still being billed is compared
        /// with the same months of the prior year; a finished year with the whole prior year.</summary>
        public string YoyBasisText { get; private set; } = "";
        /// <summary>Finding 14 (row 10464): what is counted, and whom it is credited to.</summary>
        public static string ScopeText => "Client jobs only: staff, partner and intercompany recharges are left out. Every year of a job's billing is credited to the partner on the job in Deltek today, not the one at the time.";
        /// <summary>Row 10571, item 2: this screen shows one partner by another name than Deltek's (DisplayAliases), and says so.</summary>
        public static string NameNote => FinancialCaveats.PartnerShownByAnotherName;
        public double YoyLastYearTotal => YoyRows.Sum(r => r.LastYear);
        public double YoyCurrentYearTotal => YoyRows.Sum(r => r.CurrentYear);
        // Third review 3-34: with no month compared the three totals are a dash; they read $0, $0 and +$0 beside "nothing compared".
        public string YoyLastYearTotalText => YoyRows.Count == 0 ? "-" : PartnerFinancialsYoyRow.ShownText(YoyLastYearTotal);
        public string YoyCurrentYearTotalText => YoyRows.Count == 0 ? "-" : PartnerFinancialsYoyRow.ShownText(YoyCurrentYearTotal);
        public string YoyDifferenceTotalText => YoyRows.Count == 0 ? "-" : PartnerFinancialsYoyRow.ShownDifference(YoyLastYearTotal, YoyCurrentYearTotal);   // second look, fault 17: of the two totals as shown

        public async Task RefreshAsync(CancellationToken ct)
        {
            var version = ++_loadVersion;
            var year = SelectedYear;
            IsLoading = true;
            ErrorMessage = "";

            try
            {
                // One read of the rates for these rows, off the window's thread and beside the rows' own read (code review 22 Dec, O2).
                var fxRead = FxRates.LoadOffThreadAsync(_financialsOptions, ct);
                var minPeriod = (year - 4) * 100 + 1;
                var maxPeriod = year * 100 + 12;
                var rows = await _load(minPeriod, maxPeriod, ct).ConfigureAwait(true);
                var fx = await fxRead.ConfigureAwait(true);
                if (version != _loadVersion)
                    return; // a newer year was asked for while this ran; its load fills the screen
                _fx = fx;   // this load's own read; a superseded load never sets it
                ResolveFx();
                ApplyRows(rows, year);
            }
            catch (OperationCanceledException)
            {
                if (version == _loadVersion)
                    GoBackToShownYear();
            }
            catch (Exception ex)
            {
                if (version != _loadVersion)
                    return; // superseded: the newer request reports its own result
                Log.Error(ex, "PartnerFinancials load for {Year} failed.", year);
                ErrorMessage = GoBackToShownYear()
                    ? $"Failed to load partner financials for {year}: {ex.Message}. Still showing {_shownYear}."
                    : $"Failed to load partner financials: {ex.Message}";
            }
            finally
            {
                if (version == _loadVersion)
                    IsLoading = false;
            }
        }

        /// <summary>After a load that did not land, the rows on screen are still the shown year's: the picker, the titles
        /// and the FX go back to it. False when nothing is shown yet or the year did not change.</summary>
        private bool GoBackToShownYear()
        {
            if (_shownYear is not int shown || shown == _selectedYear)
                return false;
            _selectedYear = shown;
            ResolveFx();
            OnPropertyChanged(nameof(SelectedYear));
            NotifyFx();
            OnPropertyChanged(nameof(CombinedGridTitle));
            OnPropertyChanged(nameof(CadGridTitle));
            OnPropertyChanged(nameof(UsdGridTitle));
            return true;
        }

        public void TogglePartner(PartnerFinancialsFlatRow header)
        {
            if (!header.IsHeader) return;
            header.IsExpanded = !header.IsExpanded;
            ToggleIn(CombinedRows, header);
            ToggleIn(CadRows, header);
            ToggleIn(UsdRows, header);
        }

        private void ToggleIn(ObservableCollection<PartnerFinancialsFlatRow> rows, PartnerFinancialsFlatRow header)
        {
            var idx = rows.IndexOf(header);
            if (idx < 0) return;

            if (header.IsExpanded)
            {
                if (_detailsByHeader.TryGetValue(header, out var details))
                {
                    for (var i = 0; i < details.Count; i++)
                        rows.Insert(idx + 1 + i, details[i]);
                }
            }
            else
            {
                while (idx + 1 < rows.Count && !rows[idx + 1].IsHeader)
                    rows.RemoveAt(idx + 1);
            }
        }

        /// <summary>Fills the screen from <paramref name="sourceRows"/> for <paramref name="year"/> (the year the load
        /// asked for; SelectedYear when not given).</summary>
        internal void ApplyRows(IReadOnlyList<BilledFinancialsService.PartnerBilledRevenueRow> sourceRows, int? year = null)
        {
            if (_fx is null) { _ = RowsFx; ResolveFx(); }   // rows applied with no load before them: one read now
            var y = year ?? SelectedYear;
            var selectedPeriods = Enumerable.Range(1, 12).Select(m => y * 100 + m).ToArray();
            var priorPeriods = Enumerable.Range(1, 12).Select(m => (y - 1) * 100 + m).ToArray();
            var lastIdx = FindLastActivityIndex(sourceRows, selectedPeriods);
            // Finding 4 (row 10464): the current month is shown and counted in the totals, but it is not finished, so nothing is
            // compared through it. On 21 Dec 2026 December held 5 invoice lines, and all of 2025 was compared with them.
            var lastComplete = PrSummaryPeriod.LastComplete(_today());
            var completeIdx = FindLastActivityIndex(sourceRows, selectedPeriods.Where(p => p <= lastComplete).ToArray());
            // D71 (Codex 20 Dec): a year with no billing says so (it used to announce December as the last activity).
            AsOfLabel = lastIdx >= 0 ? FinancialPostingPeriodLabels.BilledThrough(selectedPeriods[lastIdx]) : $"No billing in {y}";
            LastMoPeriodLabel = completeIdx >= 0 ? FormatPeriodLabel(selectedPeriods[completeIdx]) : $"none in {y}";
            TwoMoAgoPeriodLabel = completeIdx >= 1 ? FormatPeriodLabel(selectedPeriods[completeIdx - 1]) : "";
            // D73 (Ian 21 Dec, #157839): a year still being billed is compared with the SAME months of the prior year
            // (January to the last complete billed month); a finished year with the whole prior year. One choice, used by the
            // grids' YoY, the headers and the YoY page alike. It used to compare the year to date with all of the prior year.
            // Before the year's first bill there is nothing to compare yet: no months, not a decline from the prior year.
            var months = y >= _today().Year ? completeIdx + 1 : 12;
            var comparedSelected = selectedPeriods.Take(months).ToArray();
            var comparedPrior = priorPeriods.Take(months).ToArray();
            var unfinished = months < 12 && lastIdx > completeIdx
                ? $" {MonthAbbr[lastIdx]} {y} is not finished: it is in the totals, not in the comparison, the streak or the trend."
                : "";
            YoyBasisText = (months == 0 ? $"Nothing is billed in a complete month of {y} yet, so it is not compared with {y - 1}."
                : months < 12 ? $"YoY: Jan-{MonthAbbr[completeIdx]} {y} is compared with Jan-{MonthAbbr[completeIdx]} {y - 1} (complete months only)."
                : $"YoY: all of {y} compared with all of {y - 1}.") + unfinished;
            OnPropertyChanged(nameof(AsOfLabel));
            OnPropertyChanged(nameof(AsOfVisibility));
            OnPropertyChanged(nameof(LastMoPeriodLabel));
            OnPropertyChanged(nameof(TwoMoAgoPeriodLabel));
            OnPropertyChanged(nameof(YoyBasisText));

            _detailsByHeader.Clear();
            var combinedGroups = BuildGroups(sourceRows, selectedPeriods, priorPeriods, comparedPrior, completeIdx, months, RowRate, _ => true);
            var cadGroups = BuildGroups(sourceRows, selectedPeriods, priorPeriods, comparedPrior, completeIdx, months, _ => 1.0, r => r.OrgBucket.Equals("CAD", StringComparison.OrdinalIgnoreCase));
            var usdGroups = BuildGroups(sourceRows, selectedPeriods, priorPeriods, comparedPrior, completeIdx, months, _ => 1.0, r => r.OrgBucket.Equals("USA", StringComparison.OrdinalIgnoreCase));

            ReplaceRows(CombinedRows, combinedGroups);
            ReplaceRows(CadRows, cadGroups);
            ReplaceRows(UsdRows, usdGroups);
            BuildCharts(sourceRows, combinedGroups, y);
            BuildYoy(sourceRows, comparedSelected, comparedPrior);
            AddYearsFrom(sourceRows);
            _usdYears = sourceRows.Where(r => r.OrgBucket.Equals("USA", StringComparison.OrdinalIgnoreCase) && r.Period / 100 >= y - 4 && r.Period / 100 <= y
                    && Math.Abs((double)r.Amount) > AnalyticsThresholds.RoundingDollarFloor)
                .Select(r => r.Period / 100).Distinct().OrderBy(year => year).ToArray();
            _shownYear = y;
            NotifyFigures();

            NotifyFx();
            OnPropertyChanged(nameof(CombinedGridTitle));
            OnPropertyChanged(nameof(CadGridTitle));
            OnPropertyChanged(nameof(UsdGridTitle));
        }

        /// <summary>D71: a year found in the data that the picker does not offer is added, in order.</summary>
        private void AddYearsFrom(IReadOnlyList<BilledFinancialsService.PartnerBilledRevenueRow> sourceRows)
        {
            foreach (var year in sourceRows.Select(r => r.Period / 100).Where(y => y > 1900).Distinct().OrderBy(y => y))
            {
                if (Years.Contains(year)) continue;
                var at = 0;
                while (at < Years.Count && Years[at] < year) at++;
                Years.Insert(at, year);
            }
        }

        private static bool AnyMonth(double[] monthly)
            => monthly.Any(v => Math.Abs(v) > AnalyticsThresholds.RoundingDollarFloor);

        private List<(string Key, PartnerFinancialsFlatRow Header, List<PartnerFinancialsFlatRow> Projects)> BuildGroups(
            IReadOnlyList<BilledFinancialsService.PartnerBilledRevenueRow> sourceRows,
            IReadOnlyList<int> selectedPeriods,
            IReadOnlyList<int> priorPeriods,
            IReadOnlyList<int> comparedPriorPeriods,
            int lastIdx,
            int plottedMonths,
            Func<BilledFinancialsService.PartnerBilledRevenueRow, double> fx,
            Func<BilledFinancialsService.PartnerBilledRevenueRow, bool> include)
        {
            var rows = sourceRows.Where(include).ToList();
            var partnerGroups = rows
                .GroupBy(r => (Id: NormalizePartnerId(r), Name: Alias(r.PartnerDisplayName)))
                .Select(g =>
                {
                    var projectRows = new List<PartnerFinancialsFlatRow>();
                    var projects = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var r in g)
                    {
                        var wbs1 = string.IsNullOrWhiteSpace(r.Wbs1) ? "(unassigned)" : r.Wbs1.Trim();
                        projects[wbs1] = string.IsNullOrWhiteSpace(r.ProjectName) ? wbs1 : r.ProjectName.Trim();
                    }

                    foreach (var p in projects.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
                    {
                        var projectSource = g.Where(r => string.Equals(string.IsNullOrWhiteSpace(r.Wbs1) ? "(unassigned)" : r.Wbs1.Trim(), p.Key, StringComparison.OrdinalIgnoreCase)).ToList();
                        var monthly = Monthly(projectSource, selectedPeriods, fx);
                        var priorTotal = Total(projectSource, comparedPriorPeriods, fx);   // D73: the compared months only
                        // D72 (Codex 20 Dec): a project is listed when any month of the two years was billed; a +100 / -100
                        // year nets to zero but was active, and it used to vanish.
                        if (!AnyMonth(monthly) && !AnyMonth(Monthly(projectSource, priorPeriods, fx)))
                            continue;
                        projectRows.Add(PartnerFinancialsFlatRow.Detail(p.Key, p.Value, monthly, priorTotal, lastIdx, plottedMonths));
                    }

                    var headerMonthly = Monthly(g, selectedPeriods, fx);
                    var headerPrior = Total(g, comparedPriorPeriods, fx);                // D73
                    var header = PartnerFinancialsFlatRow.Header(g.Key.Name, projectRows.Count(p => AnyMonth(p.MonthlyBilled)), headerMonthly, headerPrior, lastIdx, plottedMonths);   // the selected year's jobs, as the tooltip says
                    return (Key: g.Key.Id, Header: header, Projects: projectRows.OrderByDescending(r => r.TotalBilled).ToList());
                })
                .Where(g => g.Projects.Count > 0) // D72: any month billed in either year (a project row exists), not a net total
                .OrderByDescending(g => g.Header.TotalBilled)
                .ToList();

            return partnerGroups;
        }

        private void ReplaceRows(ObservableCollection<PartnerFinancialsFlatRow> target, List<(string Key, PartnerFinancialsFlatRow Header, List<PartnerFinancialsFlatRow> Projects)> groups)
        {
            target.Clear();
            foreach (var group in groups)
            {
                _detailsByHeader[group.Header] = group.Projects;
                target.Add(group.Header);
            }
        }

        private void BuildCharts(IReadOnlyList<BilledFinancialsService.PartnerBilledRevenueRow> sourceRows, List<(string Key, PartnerFinancialsFlatRow Header, List<PartnerFinancialsFlatRow> Projects)> groups, int year)
        {
            ChartEntries.Clear();
            MonthBars.Clear();

            // D73 (Codex 20 Dec): a partner whose year is a net credit draws no bar (a negative WPF width before); the
            // delta text still says it.
            var maxTotal = groups.Count > 0 ? groups.Max(g => Math.Max(0.0, g.Header.TotalBilled)) : 1.0;
            if (maxTotal <= 0) maxTotal = 1.0;
            var maxYoyAbs = groups.Count > 0 ? groups.Max(g => Math.Abs(g.Header.YoyDelta)) : 1.0;
            if (maxYoyAbs <= 0) maxYoyAbs = 1.0;

            foreach (var (group, index) in groups.Select((g, i) => (g, i)))
            {
                group.Header.BarWidth = Math.Max(0.0, group.Header.TotalBilled) / maxTotal * 250.0;
                var yoyWidth = Math.Abs(group.Header.YoyDelta) / maxYoyAbs * 85.0;
                ChartEntries.Add(new PartnerFinancialsChartEntry(group.Header.Label, group.Header.TotalBilled, group.Header.YoyDeltaText)
                {
                    BarWidth = group.Header.BarWidth,
                    YoyPositiveBarWidth = group.Header.YoyDelta >= 0 ? yoyWidth : 0.0,
                    YoyNegativeBarWidth = group.Header.YoyDelta < 0 ? yoyWidth : 0.0,
                    LegendColor = BarPalette[index % BarPalette.Length]
                });
            }

            // D72 (Codex 20 Dec): the 60-month chart is built from the whole five years by stable partner ID. It used to
            // walk only the partners left in the selected year's grid (one active three years ago vanished) and match
            // rows by display name (two IDs with one name each drew the pair's combined history).
            var partners = sourceRows
                .GroupBy(NormalizePartnerId, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Key: g.Key, Name: Alias(g.First().PartnerDisplayName), Rows: g.ToList()))
                .ToList();
            var duplicateNames = new HashSet<string>(partners.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Where(n => n.Count() > 1).Select(n => n.Key), StringComparer.OrdinalIgnoreCase);
            var colourOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var (g, i) in groups.Select((g, i) => (g, i)))
                colourOf.TryAdd(g.Key, i);
            foreach (var p in partners.Where(p => !colourOf.ContainsKey(p.Key)).OrderByDescending(p => p.Rows.Sum(CombinedAmount)))
                colourOf[p.Key] = colourOf.Count;

            var last60 = BuildPeriodRange(year - 4, year);
            var maxMonthTotal = 0.0;
            var rawMonthData = last60.Select(period =>
            {
                var perPartner = partners.Select(p =>
                {
                    var value = p.Rows.Where(r => r.Period == period).Sum(CombinedAmount);
                    var label = duplicateNames.Contains(p.Name) ? $"{p.Name} ({p.Key})" : p.Name;
                    return (colour: colourOf[p.Key], label, value);
                })
                .Where(x => Math.Abs(x.value) > AnalyticsThresholds.RoundingDollarFloor)
                .ToList();
                var total = perPartner.Sum(x => x.value); // signed: credits net, as in the source
                var stacked = perPartner.Where(x => x.value > 0).Sum(x => x.value);
                if (stacked > maxMonthTotal) maxMonthTotal = stacked;
                return (period, total, perPartner);
            }).ToList();

            if (maxMonthTotal <= 0) maxMonthTotal = 1.0;
            const double maxBarHeight = 160.0;

            foreach (var (period, total, perPartner) in rawMonthData)
            {
                // D73 (Codex 20 Dec): credits are not stacked as a 4-pixel positive block; the bar is the billed amounts
                // to scale and the month's tooltip total is the signed net.
                var segments = perPartner
                    .Where(x => x.value > 0)
                    .OrderByDescending(x => x.value)
                    .Select(x => new PartnerFinancialsBarSegment(
                        x.value / maxMonthTotal * maxBarHeight,
                        BarPalette[x.colour % BarPalette.Length],
                        $"{x.label}: {x.value:C0}"))
                    .ToList();
                var month = period % 100;
                MonthBars.Add(new PartnerFinancialsMonthBar(
                    FormatPeriodLabel(period),
                    month >= 1 && month <= 12 ? MonthAbbr[month - 1] : "",
                    month == 1 ? (period / 100).ToString(CultureInfo.InvariantCulture) : "",
                    total,
                    segments));
            }
        }

        private void BuildYoy(IReadOnlyList<BilledFinancialsService.PartnerBilledRevenueRow> rows, IReadOnlyList<int> selectedPeriods, IReadOnlyList<int> priorPeriods)
        {
            YoyRows.Clear();
            for (var i = 0; i < selectedPeriods.Count; i++)   // D73: the compared months (all 12, or Jan to the last billed)
            {
                var ly = rows.Where(r => r.Period == priorPeriods[i]).Sum(CombinedAmount);
                var cy = rows.Where(r => r.Period == selectedPeriods[i]).Sum(CombinedAmount);
                YoyRows.Add(new PartnerFinancialsYoyRow(MonthAbbr[i], ly, cy));
            }
            OnPropertyChanged(nameof(YoyLastYearTotal));
            OnPropertyChanged(nameof(YoyCurrentYearTotal));
            OnPropertyChanged(nameof(YoyLastYearTotalText));
            OnPropertyChanged(nameof(YoyCurrentYearTotalText));
            OnPropertyChanged(nameof(YoyDifferenceTotalText));
        }

        // Before the first load there is no read: the badge and the tooltip then speak for the unloaded case, and nothing is
        // read on the window's thread. Each load of the rows takes its own read (LoadAsync).
        private void ResolveFx()
        {
            _fxYear = (_fx ?? FxRates.Unloaded).ForYear(SelectedYear, FxConfiguredUse.ByYear);
            _resolvedUsdToCadRate = _fxYear.RateAsDouble;
        }

        // Rows applied with no load before them (the tests' path, ApplyRows) take one read then; a load always sets its own first.
        private FxRates RowsFx => _fx ?? (_fx = FxRates.Load(_financialsOptions));

        // A row's rate is the rate of the year its period is in, never the selected year's for a prior-year row.
        private double RowRate(BilledFinancialsService.PartnerBilledRevenueRow row)
            => row.OrgBucket.Equals("USA", StringComparison.OrdinalIgnoreCase) ? RowsFx.Rate(row.Period / 100, FxConfiguredUse.ByYear) : 1.0;

        private double CombinedAmount(BilledFinancialsService.PartnerBilledRevenueRow row)
            => (double)row.Amount * RowRate(row);

        private static double[] Monthly(IEnumerable<BilledFinancialsService.PartnerBilledRevenueRow> rows, IReadOnlyList<int> periods, Func<BilledFinancialsService.PartnerBilledRevenueRow, double> fx)
            => periods.Select(p => rows.Where(r => r.Period == p).Sum(r => (double)r.Amount * fx(r))).ToArray();

        private static double Total(IEnumerable<BilledFinancialsService.PartnerBilledRevenueRow> rows, IReadOnlyList<int> periods, Func<BilledFinancialsService.PartnerBilledRevenueRow, double> fx)
            => rows.Where(r => periods.Contains(r.Period)).Sum(r => (double)r.Amount * fx(r));

        /// <summary>The last month of <paramref name="periods"/> with billing; -1 when none (D71: it was December).</summary>
        private static int FindLastActivityIndex(IReadOnlyList<BilledFinancialsService.PartnerBilledRevenueRow> rows, IReadOnlyList<int> periods)
        {
            for (var i = periods.Count - 1; i >= 0; i--)
            {
                var period = periods[i];
                if (rows.Any(r => r.Period == period && Math.Abs((double)r.Amount) > AnalyticsThresholds.RoundingDollarFloor))
                    return i;
            }
            return -1;
        }

        private static int[] BuildPeriodRange(int startYear, int endYear)
            => Enumerable.Range(startYear, endYear - startYear + 1)
                .SelectMany(y => Enumerable.Range(1, 12).Select(m => y * 100 + m))
                .ToArray();

        private static string NormalizePartnerId(BilledFinancialsService.PartnerBilledRevenueRow row)
            => string.IsNullOrWhiteSpace(row.PartnerEmployeeId) ? Alias(row.PartnerDisplayName) : row.PartnerEmployeeId.Trim();

        private static string Alias(string name)
        {
            var trimmed = string.IsNullOrWhiteSpace(name) ? "Unassigned" : name.Trim();
            return DisplayAliases.TryGetValue(trimmed, out var alias) ? alias : trimmed;
        }

        private static string FormatPeriodLabel(int period)
        {
            var year = period / 100;
            var month = period % 100;
            return month >= 1 && month <= 12
                ? new DateTime(year, month, 1).ToString("MMM yy", CultureInfo.InvariantCulture)
                : period.ToString(CultureInfo.InvariantCulture);
        }
    }
}
