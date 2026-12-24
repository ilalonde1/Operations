#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Odbc;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
using static Kor.Operations.Data.DataReaderHelpers;
using Kor.Operations.Financials;

namespace Kor.Operations.PMTools
{
    public partial class StaffHoursDetailWindow : Window
    {
        private const double WeekTarget = 37.5;

        private readonly StaffUtilizationRow _staff;
        private readonly DeltekOdbcOptions   _odbcOptions;
        private CalendarHeatmapPanel? _calendarPanel;

        public StaffHoursDetailWindow(StaffUtilizationRow staff, DeltekOdbcOptions odbcOptions)
        {
            _staff       = staff;
            _odbcOptions = odbcOptions ?? throw new ArgumentNullException(nameof(odbcOptions));
            InitializeComponent();
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            EmployeeNameText.Text = _staff.EmployeeName;
            SummaryText.Text      = BuildSummary(_staff);
            StatusText.Text       = "Loading…";

            // The period the row was loaded for (row 10364). D43 (Codex 20 Dec): both ends, so the drills read the
            // row's [PeriodStart, PeriodEnd) and nothing dated after it.
            var (startDate, endDate) = PeriodOf(_staff);

            List<ProjectDetailRow> projectRows;
            List<WeekDetailRow> weekRows;
            try
            {
                (projectRows, weekRows) = await Task.Run(() =>
                {
                    var dsn     = string.IsNullOrWhiteSpace(_odbcOptions.Dsn) ? "Deltek" : _odbcOptions.Dsn;
                    var catalog = DeltekCatalogValidator.ResolveCatalog(_odbcOptions.Catalog);
                    var factory = new VpOdbcDsnFactory(dsn, _odbcOptions.User ?? "",
                        _odbcOptions.Password ?? "", () => new Dictionary<string, string>());

                    using var cn = factory.Create();
                    cn.Open();

                    var projects = LoadProjectRows(cn, startDate, endDate);
                    var weeks    = LoadWeekRows(cn, startDate, endDate);
                    return (projects, weeks);
                }).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                // D42 (Codex 20 Dec): a failed read is said here; it used to escape this async void handler.
                Serilog.Log.Warning(ex, "Staff hours detail for {Employee} failed.", _staff.EmployeeId);
                StatusText.Text = $"Could not load the hours from Deltek: {ex.Message}. Close and reopen to try again.";
                return;
            }

            ProjectGrid.ItemsSource = projectRows;
            WeekGrid.ItemsSource    = weekRows;
            StatusText.Text = $"{projectRows.Count} jobs and overhead codes  ·  {WeeksShownText(weekRows, _staff.PeriodSpan)}";

            _calendarPanel = new CalendarHeatmapPanel(_staff, _odbcOptions);
            CalendarHost.Content = _calendarPanel;
            await _calendarPanel.LoadAsync().ConfigureAwait(true); // the panel says its own failure (D42)
        }

        /// <summary>
        /// The footer's count of week rows (row 10574, 22 Dec 2026). The rows are calendar weeks, Monday to Sunday, and the period
        /// is a run of days ending today, so 84 days touch 13 calendar weeks unless today is a Sunday: every person read
        /// "13 weeks shown (the last 12 weeks)". It says calendar weeks, and how many of them the period only partly covers.
        /// </summary>
        internal static string WeeksShownText(IReadOnlyList<WeekDetailRow> weeks, string span)
        {
            var partial = weeks.Count(w => w.IsPartial);
            var part = partial == 0 ? "" : weeks.Count == 1 ? ", a part week" : $", {partial} of them part weeks";
            return $"{weeks.Count} calendar week{(weeks.Count == 1 ? "" : "s")} shown{part} ({span})";
        }

        /// <summary>The row's window; a row built before PeriodEnd existed reads the default 12 weeks to today.</summary>
        internal static (DateTime Start, DateTime EndBefore) PeriodOf(StaffUtilizationRow staff)
            => staff.PeriodStart == default || staff.PeriodEnd == default
                ? (StaffUtilizationPeriod.Weeks12.StartFrom(DateTime.Today), StaffUtilizationPeriod.EndBefore(DateTime.Today))
                : (staff.PeriodStart, staff.PeriodEnd);

        internal static string BuildSummary(StaffUtilizationRow r)
        {
            var parts = new List<string>
            {
                $"{r.PeriodShortLabel} total: {r.PeriodHrs:0.0} hrs",
                $"Avg: {r.PeriodAvgText} hrs/wk", // D43 (Codex 20 Dec): was 0.1, a literal 1; row 10572: a dash when the hire date is after the hours
                $"Hours vs target: {(r.UtilizationPct is double util ? util.ToString("P0") : r.Status)}",   // "No time" or "On leave"
                $"Projects: {r.ProjectCount}",
                $"Billable: {r.BillablePct?.ToString("P0") ?? "—"}",
            };
            if (r.PeriodOvtHrs > 0.5)
                parts.Add($"Overtime: {r.PeriodOvtHrs:0.0} hrs");
            parts.Add($"Trend: {r.Trend}");
            return string.Join("   ·   ", parts);
        }

        // ── By-project query ─────────────────────────────────────────────────

        private List<ProjectDetailRow> LoadProjectRows(OdbcConnection cn, DateTime startDate, DateTime endDate)
        {
            var catalog = DeltekCatalogValidator.ResolveCatalog(_odbcOptions.Catalog);
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.UiFacing;
            cmd.CommandText = $@"
SELECT
    t.WBS1,
    pr.Name,
    pctf.CustProjectPhase,
    SUM(COALESCE(t.RegHrs,0)) AS RegHrs,
    SUM(COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0)) AS OvtHrs
FROM [{catalog}].dbo.tkDetail t
LEFT JOIN [{catalog}].dbo.PR pr
       ON pr.WBS1 = t.WBS1
      AND (pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '')
      AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '')
LEFT JOIN (
    SELECT WBS1, MAX(CustProjectPhase) AS CustProjectPhase
    FROM [{catalog}].dbo.ProjectCustomTabFields
    GROUP BY WBS1
) pctf ON pctf.WBS1 = t.WBS1
WHERE t.Employee = ?
  AND t.TransDate >= ?
  AND t.TransDate < ?
  AND COALESCE(t.LineItemApprovalStatus,'') <> 'R'
GROUP BY t.WBS1, pr.Name, pctf.CustProjectPhase
ORDER BY (SUM(COALESCE(t.RegHrs,0)) + SUM(COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0))) DESC";

            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar,  Value = _staff.EmployeeId });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = startDate });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = endDate });

            var rows       = new List<ProjectDetailRow>();

            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var wbs1  = GetTrimmed(r, 0);
                var name  = GetTrimmed(r, 1);
                var phase = GetTrimmed(r, 2);
                var reg   = GetDouble(r, 3);
                var ovt   = GetDouble(r, 4);
                var total = reg + ovt;
                if (Math.Abs(total) < ProjectDetailRow.NetZero) continue; // D43 (Codex 20 Dec): a net correction is kept, so the projects add up to the row

                rows.Add(new ProjectDetailRow
                {
                    Wbs1        = wbs1,
                    ProjectName = string.IsNullOrWhiteSpace(name) ? wbs1 : name,
                    Phase       = phase,
                    RegHrs      = reg,
                    OvtHrs      = ovt,
                    TotalHrs    = total,
                    PctOfTotal  = ProjectDetailRow.ShareOf(total, _staff.PeriodHrs),
                });
            }
            return rows;
        }

        // ── By-week query (daily data, grouped in C#) ────────────────────────

        private List<WeekDetailRow> LoadWeekRows(OdbcConnection cn, DateTime startDate, DateTime endDate)
        {
            var catalog = DeltekCatalogValidator.ResolveCatalog(_odbcOptions.Catalog);
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.UiFacing;
            cmd.CommandText = $@"
SELECT
    t.TransDate,
    SUM(COALESCE(t.RegHrs,0)) AS RegHrs,
    SUM(COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0)) AS OvtHrs
FROM [{catalog}].dbo.tkDetail t
WHERE t.Employee = ?
  AND t.TransDate >= ?
  AND t.TransDate < ?
  AND COALESCE(t.LineItemApprovalStatus,'') <> 'R'
GROUP BY t.TransDate
ORDER BY t.TransDate";

            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar,  Value = _staff.EmployeeId });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = startDate });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = endDate });

            var days = new List<(DateTime Date, double Reg, double Ovt)>();
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r.IsDBNull(0)) continue;
                var raw = r.GetValue(0);
                DateTime date;
                if (raw is DateTime dt) date = dt.Date;
                else if (DateTime.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), out var p)) date = p.Date;
                else continue;
                days.Add((date, GetDouble(r, 1), GetDouble(r, 2)));
            }
            return WeekDetailRow.ByWeek(days, startDate, endDate, compareWithTarget: true);
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

        private void ProjectGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (ProjectGrid.SelectedItem is not ProjectDetailRow row) return;
            var win = new ProjectWeekDrillDownWindow(row, _staff, _odbcOptions) { Owner = this };
            win.Show();
        }

    }

    // ── Row models ───────────────────────────────────────────────────────────

    public sealed class ProjectDetailRow
    {
        public string Wbs1        { get; set; } = "";
        public string ProjectName { get; set; } = "";
        public string Phase       { get; set; } = "";
        public double RegHrs      { get; set; }
        public double OvtHrs      { get; set; }
        public double TotalHrs    { get; set; }
        /// <summary>The job's share of the hours of the period; null (a dash) when those net to zero or less (third review, 3-26: they
        /// were divided by 1, so +8 and -8 hours read 800% and -800%).</summary>
        public double? PctOfTotal { get; set; }
        internal static double? ShareOf(double hours, double periodHours) => periodHours >= NetZero ? hours / periodHours : null;
        /// <summary>Hours under this, either way, are none: the job is not listed here and not counted on the row.</summary>
        internal const double NetZero = 0.005;
        public bool   HasOvertime => OvtHrs > 0;
    }

    public sealed class WeekDetailRow
    {
        public DateTime WeekStart       { get; set; }
        public string   WeekLabel       { get; set; } = "";
        public double   RegHrs          { get; set; }
        public double   OvtHrs          { get; set; }
        public double   TotalHrs        { get; set; }
        public double   VsTarget        { get; set; }
        public string   VsTargetDisplay { get; set; } = "";
        /// <summary>Over / OnTarget / Under — used for DataTrigger colouring.</summary>
        public string   VsTargetStatus  { get; set; } = "OnTarget";
        public bool     HasOvertime     => OvtHrs > 0;
        public bool     IsPartial       { get; set; }

        /// <summary>Daily hours into Monday-anchored weeks, most recent first: the one bucketing both drill windows use.
        /// D43 (Codex 20 Dec): every week of [start, endBefore) is listed, an empty one as 0 (they were left out, so the
        /// list skipped weeks); a day outside the window is not counted; a week the window only partly covers is
        /// marked partial and not compared with the 37.5 h full week.</summary>
        public static List<WeekDetailRow> ByWeek(IEnumerable<(DateTime Date, double Reg, double Ovt)> days,
            DateTime start, DateTime endBefore, bool compareWithTarget)
        {
            static DateTime MondayOf(DateTime d)
            {
                var dow = (int)d.Date.DayOfWeek; // 0=Sun … 6=Sat
                return d.Date.AddDays(dow == 0 ? -6 : 1 - dow);
            }

            start = start.Date;
            endBefore = endBefore.Date;
            var byWeek = new SortedDictionary<DateTime, (double Reg, double Ovt)>();
            if (endBefore > start)
                for (var monday = MondayOf(start); monday < endBefore; monday = monday.AddDays(7))
                    byWeek[monday] = (0, 0);
            foreach (var (date, reg, ovt) in days)
            {
                if (date.Date < start || date.Date >= endBefore) continue;
                var monday = MondayOf(date);
                byWeek[monday] = byWeek.TryGetValue(monday, out var existing) ? (existing.Reg + reg, existing.Ovt + ovt) : (reg, ovt);
            }

            return byWeek.Select(kvp =>
            {
                var total   = kvp.Value.Reg + kvp.Value.Ovt;
                var sunday  = kvp.Key.AddDays(6);
                var from    = kvp.Key < start ? start : kvp.Key;
                var to      = kvp.Key.AddDays(7) > endBefore ? endBefore : kvp.Key.AddDays(7);
                var covered = (to - from).Days;
                var partial = covered < 7;
                var delta   = total - StaffUtilizationPeriod.WeekTarget;
                return new WeekDetailRow
                {
                    WeekStart       = kvp.Key,
                    WeekLabel       = partial
                        ? $"{kvp.Key:MMM d} – {sunday:MMM d, yyyy}  (partial: {covered} of 7 days)"
                        : $"{kvp.Key:MMM d} – {sunday:MMM d, yyyy}",
                    RegHrs          = kvp.Value.Reg,
                    OvtHrs          = kvp.Value.Ovt,
                    TotalHrs        = total,
                    IsPartial       = partial,
                    VsTarget        = compareWithTarget && !partial ? delta : 0,
                    VsTargetDisplay = !compareWithTarget ? "" : partial ? "partial week" : delta >= 0 ? $"+{delta:0.0}" : $"{delta:0.0}",
                    VsTargetStatus  = !compareWithTarget || partial ? "OnTarget" : delta >= 5 ? "Over" : delta <= -5 ? "Under" : "OnTarget",
                };
            }).OrderByDescending(w => w.WeekStart).ToList(); // most-recent first
        }
    }
}
