#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Odbc;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
using static Kor.Operations.Data.DataReaderHelpers;
using Kor.Operations.Financials;
using Microsoft.Extensions.DependencyInjection;

namespace Kor.Operations.PMTools
{
    public partial class StaffUtilizationWindow : Window
    {
        private readonly DeltekOdbcOptions _odbcOptions;
        private readonly FinancialsOptions? _fxOptions; // the US dollar rule is read per load (FxRates; row 10572)
        private readonly List<StaffUtilizationRow> _rows = new();
        /// <summary>The Deltek read; tests put a double here.</summary>
        internal Func<StaffUtilizationPeriod, DateTime, List<StaffUtilizationRow>> ReadFromDeltek { get; set; }

        // D45 (Codex 20 Dec): the rows the search box leaves visible, snapshotted on the UI thread whenever the rows or
        // the filter change, so the Ask AI context (built on a worker thread) describes what is on screen.
        private StaffUtilizationRow[] _visible = Array.Empty<StaffUtilizationRow>();

        // The period asked for (Jim, 18 Dec: set the period, not a fixed 12 weeks; row 10364). _loadVersion
        // drops a load the user has already superseded by picking another period while it ran.
        // D42 (Codex 20 Dec): _shownPeriod is the period of the rows on screen (the last load that succeeded), so a
        // failed load goes back to what is shown, never to a choice that was never loaded; only the newest request may
        // change the screen, whether it succeeds or fails.
        private StaffUtilizationPeriod _period = StaffUtilizationPeriod.Weeks12;
        private StaffUtilizationPeriod? _shownPeriod;
        private int _loadVersion;
        private string _loadError = "";   // the last load's failure; stays in the status line while the user searches
        private bool _periodReady;

        public StaffUtilizationWindow(DeltekOdbcOptions odbcOptions, FinancialsOptions financialsOptions)
        {
            _odbcOptions = odbcOptions ?? throw new ArgumentNullException(nameof(odbcOptions));
            _fxOptions = financialsOptions;
            ReadFromDeltek = ReadRows;
            InitializeComponent();

            OfferPeriods(DateTime.Today);
            PeriodBox.SelectedItem = StaffUtilizationPeriod.Weeks12;
            ApplyPeriodLabels(_period);
            _periodReady = true;

            // Push the per-employee rows + current search filter to AI so
            // "who is underutilized" answers see what is actually on screen.
            // Pre-Batch 102 this registration was missing and AI ran blind on
            // this window; the AiPanelContextProviderTests gate now prevents
            // the same class of regression.
            var aiCtxBuilder = Kor.Operations.Services.AppServices.GetOptional<Kor.Operations.Services.AppAiContextBuilder>();
            aiCtxBuilder?.Register(this);
            // Unregister on Closed so a closed-then-reopened window doesn't
            // leave a dead provider in the builder holding stale rows in
            // the AI prompt (Codex audit Batch 102, finding #1).
            Closed += (_, _) => aiCtxBuilder?.Unregister(this);

        }

        // D42: LoadAsync handles its own failure, so nothing escapes these async void handlers.
        private async void Window_Loaded(object sender, RoutedEventArgs e) => await LoadAsync();

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            CollectionViewSource.GetDefaultView(UtilGrid.ItemsSource)?.Refresh();
            UpdateStatus();
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

        private async void PeriodBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_periodReady || PeriodBox.SelectedItem is not StaffUtilizationPeriod picked || ReferenceEquals(picked, _period))
                return;
            _period = picked;
            await LoadAsync();
        }

        /// <summary>Third review, 3-27: the choices as of <paramref name="today"/>. They were built once, so a window left open over
        /// 1 January kept "Year to date" for a year a few days old, which cut the 4-week columns short. A choice that is still
        /// offered stays the same object (the loads compare them); one that is not falls back to 12 weeks.</summary>
        internal void OfferPeriods(DateTime today)
        {
            var before = PeriodBox.ItemsSource as IReadOnlyList<StaffUtilizationPeriod> ?? Array.Empty<StaffUtilizationPeriod>();
            var now = StaffUtilizationPeriod.Options(today);
            if (now.Select(o => o.ShortLabel).SequenceEqual(before.Select(o => o.ShortLabel))) return;
            var ready = _periodReady;
            _periodReady = false;   // not the user's pick: no second load
            var choices = now.Select(o => before.FirstOrDefault(b => b.ShortLabel == o.ShortLabel) ?? o).ToList();
            if (!choices.Contains(_period)) _period = StaffUtilizationPeriod.Weeks12;
            PeriodBox.ItemsSource = choices;
            PeriodBox.SelectedItem = _period;
            _periodReady = ready;
        }

        /// <summary>Every on-screen "12-Wk" text follows the period of the rows shown (D42: set when a load
        /// lands, not when it is asked for).</summary>
        private void ApplyPeriodLabels(StaffUtilizationPeriod period)
        {
            var p = period.ShortLabel;
            PeriodTotalHeader.Text = $"{p} Total";
            PeriodAvgHeader.Text = $"{p} Avg";
            PeriodLaborCostHeader.Text = $"{p} Recorded Labor Cost";
            PeriodOtCostHeader.Text = $"{p} OT Cost";
            SubtitlePeriodRun.Text = period.Span;
            RefreshBtn.ToolTip = $"Reload hours from Deltek for the period picked ({_period.Label}).";
        }

        private async void RefreshBtn_Click(object sender, RoutedEventArgs e)
        {
            RefreshBtn.IsEnabled = false;
            try { await LoadAsync(); }
            finally { RefreshBtn.IsEnabled = true; }
        }

        private void UtilGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (UtilGrid.SelectedItem is not StaffUtilizationRow row)
                return;

            // Confirm click landed on a real row, not the header
            DependencyObject? hit = e.OriginalSource as DependencyObject;
            while (hit != null && hit is not DataGridRow)
                hit = VisualTreeHelper.GetParent(hit);
            if (hit is not DataGridRow)
                return;

            var win = new StaffHoursDetailWindow(row, _odbcOptions) { Owner = this };
            win.Show();
        }

        internal async Task LoadAsync()
        {
            var version = ++_loadVersion;
            var asOf = DateTime.Today; // D40: one as-of date for every window of this load
            OfferPeriods(asOf);
            var period = _period;
            StatusText.Text = $"Loading {period.Label}...";
            // Round 1, 23: the rows of another period are not left under the period picked while it loads.
            UtilGrid.Visibility = _shownPeriod is null || ReferenceEquals(_shownPeriod, period) ? Visibility.Visible : Visibility.Hidden;

            List<StaffUtilizationRow> rows;
            try
            {
                rows = await Task.Run(() => ReadFromDeltek(period, asOf)).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                if (version != _loadVersion)
                    return; // a newer request owns the screen; its result (or failure) is what shows
                Serilog.Log.Warning(ex, "Staff Utilization load for period {Period} failed.", period.Label);
                var shown = _shownPeriod;
                UtilGrid.Visibility = Visibility.Visible;   // the shown period's rows, with the picker back on it
                if (shown != null && !ReferenceEquals(shown, _period) && PeriodBox.Items.Contains(shown))
                {
                    _periodReady = false;
                    _period = shown;
                    PeriodBox.SelectedItem = shown;
                    _periodReady = true;
                }
                var next = WhatNext(shown, period, shown != null && PeriodBox.Items.Contains(shown));
                _loadError = $"Could not load {period.Label} from Deltek: {ex.Message}. {next}";
                StatusText.Text = _loadError;
                return;
            }

            if (version != _loadVersion)
                return; // the user picked another period while this ran; its load fills the grid

            _loadError = "";
            _rows.Clear();
            _rows.AddRange(rows);
            _shownPeriod = period;
            UtilGrid.Visibility = Visibility.Visible;
            ApplyPeriodLabels(period);
            UtilGrid.ItemsSource = _rows;
            var view = CollectionViewSource.GetDefaultView(UtilGrid.ItemsSource);
            view.Filter = FilterRow;
            view.Refresh();
            UpdateStatus();
        }

        /// <summary>What a failed load says to do. Picking the period again works only when the picker went back to the one shown; it cannot
        /// when that one is no longer offered (the year to date, in a young year).</summary>
        internal static string WhatNext(StaffUtilizationPeriod? shown, StaffUtilizationPeriod asked, bool shownIsOffered)
            => shown == null ? "Nothing is shown; press Refresh to try again."
             : ReferenceEquals(shown, asked) || !shownIsOffered ? $"Still showing the {shown.Label} loaded before; press Refresh to try again."
             : $"Still showing {shown.Label}; pick {asked.Label} again to retry.";

        private List<StaffUtilizationRow> ReadRows(StaffUtilizationPeriod period, DateTime asOf)
        {
            period = period.On(asOf);
            var loaded = new List<StaffUtilizationRow>();
            var dsn     = string.IsNullOrWhiteSpace(_odbcOptions.Dsn) ? "Deltek" : _odbcOptions.Dsn;
            var catalog = DeltekCatalogValidator.ResolveCatalog(_odbcOptions.Catalog);
            var factory = new VpOdbcDsnFactory(dsn, _odbcOptions.User ?? "", _odbcOptions.Password ?? "",
                () => new Dictionary<string, string>());

            using var cn = factory.Create();
            cn.Open();

            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.UiFacing;
            // Cost columns are FX'd to CAD-equivalent: tkDetail.RegAmt is
            // denominated in the project's currency (verified 2026-05-06
            // against KOR's catalog), so we LEFT JOIN PR for the master
            // row's Org and CASE-FX USA-org rows. Hours columns are
            // currency-agnostic and stay raw.
            // Each labour row converts at the rate of the year it is dated in (the shared SQL shape, FxRates.RateByYearSql).
            var fxByYear = FxRates.Load(_fxOptions).RateByYearSql("YEAR(t.TransDate)", period.StartFrom(asOf).Year, StaffUtilizationPeriod.EndBefore(asOf).AddDays(-1).Year);
            cmd.CommandText = UtilizationSql(catalog, fxByYear);

            // Parameters in positional order (UtilizationSql): WeekHrs start, FourWkHrs start,
            // period start, period end (exclusive: tomorrow). D40: all from the one as-of date.
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = StaffUtilizationPeriod.ThisWeekStart(asOf) });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = StaffUtilizationPeriod.FourWeekStart(asOf) });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = period.StartFrom(asOf) });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = StaffUtilizationPeriod.EndBefore(asOf) });

            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                loaded.Add(StaffUtilizationRow.Build(period, asOf,
                    employeeId:      GetTrimmed(r, 0),
                    employeeName:    GetTrimmed(r, 1),
                    weekHrs:         GetDouble(r, 2),
                    fourWkHrs:       GetDouble(r, 3),
                    periodRegHrs:    GetDouble(r, 4),
                    periodOvtHrs:    GetDouble(r, 5),
                    billableHrs:     GetDouble(r, 6),
                    projectCount:    (int)GetDouble(r, 7),
                    periodLaborCost: GetDouble(r, 8),
                    periodOvtCost:   GetDouble(r, 9),
                    leaveHrs:        GetDouble(r, 10),
                    hasEntries:      GetDouble(r, 11) > 0,
                    hireDate:        r.IsDBNull(12) ? null : Convert.ToDateTime(r.GetValue(12), System.Globalization.CultureInfo.InvariantCulture)));
            }
            return loaded;
        }

        private bool FilterRow(object item)
        {
            if (item is not StaffUtilizationRow row) return false;
            var q = (SearchBox.Text ?? "").Trim();
            if (q.Length == 0) return true;
            return row.EmployeeName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                || row.Status.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                || row.Trend.Contains(q);
        }

        private void UpdateStatus()
        {
            var view = CollectionViewSource.GetDefaultView(UtilGrid.ItemsSource);
            if (view == null) { StatusText.Text = _loadError.Length > 0 ? _loadError : "Loading..."; return; }
            _visible = view.Cast<StaffUtilizationRow>().ToArray(); // D45: what the AI context describes
            if (_loadError.Length > 0) { StatusText.Text = _loadError; return; }
            StatusText.Text = _visible.Length == _rows.Count
                ? $"{_visible.Length:N0} staff members  ·  double-click a row for details"
                : $"{_visible.Length:N0} of {_rows.Count:N0} staff members  ·  double-click a row for details";
        }

        /// <summary>The Staff Utilization query (out of LoadAsync so its shape can be tested). Parameters in order:
        /// WeekHrs start, FourWkHrs start, the two FX rates, period start, period end (exclusive).
        /// D40 (Codex 20 Dec): every window is [start, tomorrow): 7, 28 and the period's days, never a future-dated line
        /// (6 were in tkDetail on 20 Dec 23:50); EMCompany is read once per person, so two company rows cannot double
        /// the hours and cost. D41: the active roster comes first, so a person with no time in the period is listed
        /// ("No time") instead of vanishing; Projects counts real jobs only (the billable-WBS test) whose hours do not net to
        /// zero, as the hours detail lists them (third review, 3-26), and leave
        /// (EmployeePerformanceService.LeaveWbs1) is read so it can come out of the target.</summary>
        internal static string UtilizationSql(string catalog, string fxByYear)
        {
            var leave = string.Join(", ", EmployeePerformanceService.LeaveWbs1.Select(w => $"'{w}'"));
            const string hrs = "COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0)";
            const string realJob = "t.WBS1 NOT LIKE '[A-Z]%' AND t.WBS1 NOT LIKE '9[A-Z]%' AND t.WBS1 NOT LIKE '99%'";
            return $@"
SELECT
    ro.Employee,
    e.FirstName + ' ' + e.LastName AS EmployeeName,
    COALESCE(h.WeekHrs, 0), COALESCE(h.FourWkHrs, 0), COALESCE(h.PeriodRegHrs, 0), COALESCE(h.PeriodOvtHrs, 0),
    COALESCE(h.BillableHrs, 0), COALESCE(h.ProjectCount, 0), COALESCE(h.PeriodLaborCost, 0), COALESCE(h.PeriodOvertimeCost, 0),
    COALESCE(h.LeaveHrs, 0),
    CASE WHEN h.Employee IS NULL THEN 0 ELSE 1 END AS HasEntries,
    ro.HireDate
FROM (
    SELECT Employee, MIN(HireDate) AS HireDate
    FROM [{catalog}].dbo.EMCompany
    GROUP BY Employee
    HAVING MAX(CASE WHEN UPPER(COALESCE(Status, 'A')) = 'A' THEN 1 ELSE 0 END) = 1
) ro
LEFT JOIN [{catalog}].dbo.EMMain e ON e.Employee = ro.Employee
LEFT JOIN (
    SELECT
        t.Employee,
        SUM(CASE WHEN t.TransDate >= ? THEN {hrs} ELSE 0 END) AS WeekHrs,
        SUM(CASE WHEN t.TransDate >= ? THEN {hrs} ELSE 0 END) AS FourWkHrs,
        SUM(COALESCE(t.RegHrs,0))                             AS PeriodRegHrs,
        SUM(COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0)) AS PeriodOvtHrs,
        SUM(CASE WHEN t.LaborCode NOT IN ({LaborCodes.Admin}, {LaborCodes.NonBillable}) AND {realJob}
                 THEN {hrs} ELSE 0 END) AS BillableHrs,
        COUNT(DISTINCT CASE WHEN {realJob} AND ABS(t.JobNetHrs) >= {ProjectDetailRow.NetZero.ToString(CultureInfo.InvariantCulture)} THEN t.WBS1 END) AS ProjectCount,
        SUM(
            CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(pr.Org,'')))) = 'USA'
                 THEN (COALESCE(t.RegAmt,0)+COALESCE(t.OvtAmt,0)+COALESCE(t.SpecialOvtAmt,0)) * {fxByYear}
                 ELSE  COALESCE(t.RegAmt,0)+COALESCE(t.OvtAmt,0)+COALESCE(t.SpecialOvtAmt,0)
            END
        ) AS PeriodLaborCost,
        SUM(
            CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(pr.Org,'')))) = 'USA'
                 THEN (COALESCE(t.OvtAmt,0)+COALESCE(t.SpecialOvtAmt,0)) * {fxByYear}
                 ELSE  COALESCE(t.OvtAmt,0)+COALESCE(t.SpecialOvtAmt,0)
            END
        ) AS PeriodOvertimeCost,
        SUM(CASE WHEN t.WBS1 IN ({leave}) THEN {hrs} ELSE 0 END) AS LeaveHrs
    FROM (
        SELECT t.Employee, t.WBS1, t.TransDate, t.LaborCode, t.RegHrs, t.OvtHrs, t.SpecialOvtHrs, t.RegAmt, t.OvtAmt, t.SpecialOvtAmt,
            SUM({hrs}) OVER (PARTITION BY t.Employee, t.WBS1) AS JobNetHrs
        FROM [{catalog}].dbo.tkDetail t
        WHERE t.TransDate >= ?
          AND t.TransDate < ?
          AND t.Employee IS NOT NULL
          AND LTRIM(RTRIM(t.Employee)) <> ''
          AND COALESCE(t.LineItemApprovalStatus,'') <> 'R'
    ) t
    LEFT JOIN [{catalog}].dbo.PR pr
           ON pr.WBS1 = t.WBS1
          AND (pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '')
          AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '')
    GROUP BY t.Employee
) h ON h.Employee = ro.Employee
ORDER BY COALESCE(h.PeriodRegHrs, 0) + COALESCE(h.PeriodOvtHrs, 0) DESC";
        }
    }

    public sealed class StaffUtilizationRow
    {
        public string EmployeeId    { get; set; } = "";
        public string EmployeeName  { get; set; } = "";
        public double WeekHrs       { get; set; }
        public double FourWkAvg     { get; set; }
        public double PeriodHrs   { get; set; }
        public double PeriodAvg   { get; set; }
        /// <summary>The period these figures cover (the picker's choice when loaded); the detail window reads
        /// the same window, so a project's share of PeriodHrs adds up.</summary>
        public DateTime PeriodStart { get; set; }
        /// <summary>D40/D43 (Codex 20 Dec): the day after the last day read (the as-of date + 1), so the drills read
        /// the same [PeriodStart, PeriodEnd) window as the row.</summary>
        public DateTime PeriodEnd { get; set; }
        public string PeriodSpan { get; set; } = "the last 12 weeks";
        public string PeriodShortLabel { get; set; } = "12-Wk";
        public double PeriodOvtHrs    { get; set; }
        /// <summary>Billable hours over the hours logged; null (blank) when nothing was logged.</summary>
        public double? BillablePct  { get; set; }
        public int    ProjectCount  { get; set; }
        public double PeriodLaborCost    { get; set; }
        public double PeriodOvertimeCost { get; set; }
        /// <summary>Null (blank) when there is no billable hour to divide by.</summary>
        public double? CostPerBillableHr   { get; set; }
        public string Trend         { get; set; } = "→";
        /// <summary>Worked hours over the hours available (the 37.5 h week less leave); null when it cannot be said
        /// (no time logged, or on leave for the whole period).</summary>
        public double? UtilizationPct { get; set; }
        public double LeaveHrs { get; set; }
        /// <summary>A13: the hire date in Deltek (the earliest, when a person has more than one company row), and the weeks of
        /// the period from it; availability and the period average are over those weeks.</summary>
        public DateTime? HireDate { get; set; }
        public double WeeksAvailable { get; set; }
        /// <summary>Row 10572, item 6: the average as shown. When Deltek's hire date is after the hours of the period there is no
        /// week to divide them by, and the column read 0.0 beside the hours (300 in the case reported): it is a dash.</summary>
        public string PeriodAvgText => HireDate is not null && WeeksAvailable <= 0 && PeriodHrs > 0 ? "—" : PeriodAvg.ToString("0.0");
        public bool HasTime { get; set; } = true;
        public string Status        { get; set; } = "";
        public string BillableStatus => BillablePct is not double pct ? "" : pct >= 0.85 ? "Good" : pct >= 0.65 ? "Fair" : "Low";

        /// <summary>One person's row from the summed hours the query returns (out of LoadAsync so it can be tested).
        /// D41 (Codex 20 Dec): a person with no time in the period is "No time" (unknown), not Low; leave is not work:
        /// Utilization % = (hours logged - leave) / (37.5 x weeks - leave), and a period with less than one week
        /// available is "On leave"; the trend needs a period longer than its own 4 weeks (at 4 weeks it is "—").</summary>
        /// <summary>A13: the weeks of the period the person was employed: from the later of the period's first day and the
        /// hire date, to the as-of date; the whole period when Deltek holds no hire date.</summary>
        internal static double WeeksEmployed(StaffUtilizationPeriod period, DateTime asOf, DateTime? hireDate)
        {
            period = period.On(asOf);
            var start = period.StartFrom(asOf);
            var end = StaffUtilizationPeriod.EndBefore(asOf);
            if (hireDate is not DateTime hired || hired.Date <= start)
                return Math.Max(0, (end - start).Days) / 7.0;
            // Row 10572, item 6: from a hire date inside the period the weeks are working days (Monday to Friday) over 5. Calendar
            // days over 7 counted a weekend as two sevenths of a week, so a person hired on a Monday who worked every day read
            // 117% on the second Friday (75 h over 12 days / 7 x 37.5). Whole weeks give the same figure either way.
            return WorkingDays(hired.Date, end) / 5.0;
        }

        /// <summary>The Mondays to Fridays in [from, endBefore). Public holidays are not known here, as the 37.5 hour week does not know them.</summary>
        internal static int WorkingDays(DateTime from, DateTime endBefore)
        {
            var n = 0;
            for (var d = from.Date; d < endBefore.Date; d = d.AddDays(1))
                if (d.DayOfWeek != DayOfWeek.Saturday && d.DayOfWeek != DayOfWeek.Sunday) n++;
            return n;
        }

        public static StaffUtilizationRow Build(StaffUtilizationPeriod period, DateTime asOf, string employeeId, string employeeName,
            double weekHrs, double fourWkHrs, double periodRegHrs, double periodOvtHrs, double billableHrs, double leaveHrs,
            int projectCount, double periodLaborCost, double periodOvtCost, bool hasEntries, DateTime? hireDate = null)
        {
            period             = period.On(asOf);
            var periodHrs      = periodRegHrs + periodOvtHrs;
            var fourWkAvg      = fourWkHrs / 4.0;
            // A13 (round 2, accountant): a person is available from the hire date. E0062, hired 3 August 2026, read 37% "Low"
            // over 52 weeks because the 32 weeks before the hire counted as available. Deltek's leaving date is not read: item 7
            // (21 Dec) found none on the list (R2LeavingDateProbeTests, live: 25 people, 0 with EMCompany.TerminationDate);
            // (the column was not confirmed), and the roster is active employees only.
            var weeks          = WeeksEmployed(period, asOf, hireDate);
            var hiredInPeriod  = weeks < period.Weeks;
            var periodAvg      = weeks > 0 ? periodHrs / weeks : 0;
            var availableHrs   = StaffUtilizationPeriod.WeekTarget * weeks - leaveHrs;
            var onLeave        = hasEntries && availableHrs < StaffUtilizationPeriod.WeekTarget;
            double? utilizationPct = !hasEntries || onLeave ? null : (periodHrs - leaveHrs) / availableHrs;
            double? billablePct = periodHrs > 0 ? billableHrs / periodHrs : null;
            double? costPerBillableHr = billableHrs > 0 ? periodLaborCost / billableHrs : null;

            // Trend: is the 4-wk pace meaningfully above/below the period average? Not when the period IS the 4 weeks.
            // A13: and not when the last 7 days hold no time (the week's timesheet is not in, so the 4-week pace is a week
            // short: 6 of 9 down arrows on 21 Dec), nor when the person was hired inside those 4 weeks.
            var trend = !hasEntries || period.Days <= 28 || weekHrs == 0 || weeks <= 4 ? "—"
                      : fourWkAvg > periodAvg * 1.10 ? "↑"
                      : fourWkAvg < periodAvg * 0.90 ? "↓"
                      : "→";

            return new StaffUtilizationRow
            {
                EmployeeId            = employeeId,
                EmployeeName          = string.IsNullOrWhiteSpace(employeeName) ? $"({employeeId})" : employeeName,
                WeekHrs               = weekHrs,
                FourWkAvg             = fourWkAvg,
                PeriodHrs             = periodHrs,
                PeriodAvg             = periodAvg,
                PeriodStart           = period.StartFrom(asOf),
                PeriodEnd             = StaffUtilizationPeriod.EndBefore(asOf),
                PeriodSpan            = period.Span,
                PeriodShortLabel      = period.ShortLabel,
                PeriodOvtHrs          = periodOvtHrs,
                BillablePct           = billablePct,
                ProjectCount          = projectCount,
                PeriodLaborCost       = periodLaborCost,
                PeriodOvertimeCost    = periodOvtCost,
                CostPerBillableHr     = costPerBillableHr,
                Trend                 = trend,
                UtilizationPct        = utilizationPct,
                LeaveHrs              = leaveHrs,
                HasTime               = hasEntries,
                HireDate              = hireDate,
                WeeksAvailable        = weeks,
                Status = !hasEntries ? "No time"
                       : onLeave && hiredInPeriod && weeks < 1 ? "New hire"   // third review, 3-27: under a week because of the hire date, whatever leave was booked
                       : onLeave ? "On leave"
                       : utilizationPct >= 0.90 ? "High"
                       : utilizationPct >= 0.60 ? "Normal"
                       : "Low",
            };
        }
    }
}
