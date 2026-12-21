#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data.Odbc;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using static Kor.Operations.Data.DataReaderHelpers;

namespace Kor.Operations.PMTools
{
    public partial class CalendarHeatmapPanel : UserControl
    {
        private readonly StaffUtilizationRow _staff;
        private readonly DeltekOdbcOptions _odbcOptions;
        private DateTime _currentMonth;
        private Dictionary<DateTime, List<DayProjectEntry>> _allDayData = new();

        public CalendarHeatmapPanel(StaffUtilizationRow staff, DeltekOdbcOptions odbcOptions)
        {
            _staff = staff;
            _odbcOptions = odbcOptions ?? throw new ArgumentNullException(nameof(odbcOptions));
            _currentMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            CalendarDayCells = new ObservableCollection<CalendarDayCell>();
            InitializeComponent();
            DataContext = this;
        }

        public ObservableCollection<CalendarDayCell> CalendarDayCells { get; }

        /// <summary>The calendar reads its own range, the 365 days to today, whatever the grid's period (D44: the
        /// note under the month says so). D42 (Codex 20 Dec): a failed read is said in the panel, not thrown.</summary>
        public async Task LoadAsync()
        {
            var startDate = DateTime.Today.AddDays(-364);
            var endDate = StaffUtilizationPeriod.EndBefore(DateTime.Today); // D44: nothing dated after today
            RangeNoteText.Text = $"Calendar: {startDate:d MMM yyyy} to {DateTime.Today:d MMM yyyy} (its own year, not the grid's period)";

            try
            {
                _allDayData = await Task.Run(() => ReadDays(startDate, endDate)).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Staff calendar for {Employee} failed.", _staff.EmployeeId);
                _allDayData = new Dictionary<DateTime, List<DayProjectEntry>>();
                BuildMonth();
                RangeNoteText.Text = $"Could not load the calendar from Deltek: {ex.Message}. Close and reopen to try again.";
                return;
            }

            BuildMonth();
        }

        private Dictionary<DateTime, List<DayProjectEntry>> ReadDays(DateTime startDate, DateTime endDate)
        {
            var dsn = string.IsNullOrWhiteSpace(_odbcOptions.Dsn) ? "Deltek" : _odbcOptions.Dsn;
            var catalog = DeltekCatalogValidator.ResolveCatalog(_odbcOptions.Catalog);
            var factory = new VpOdbcDsnFactory(dsn, _odbcOptions.User ?? "",
                _odbcOptions.Password ?? "", () => new Dictionary<string, string>());

            using var cn = factory.Create();
            cn.Open();

            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.UiFacing;
            // D44 (Codex 20 Dec): billable hours by the parent grid's test (StaffUtilizationWindow.UtilizationSql:
            // labour code not admin / non-billable and WBS1 a real job), so the calendar's billable % matches the grid.
            cmd.CommandText = $@"
SELECT t.TransDate, t.WBS1, pr.Name,
       SUM(COALESCE(t.RegHrs,0)) + SUM(COALESCE(t.OvtHrs,0)) + SUM(COALESCE(t.SpecialOvtHrs,0)) AS TotalHrs,
       SUM(CASE WHEN t.LaborCode NOT IN ({LaborCodes.Admin}, {LaborCodes.NonBillable})
                 AND t.WBS1 NOT LIKE '[A-Z]%' AND t.WBS1 NOT LIKE '9[A-Z]%' AND t.WBS1 NOT LIKE '99%'
                THEN COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS BillableHrs
FROM [{catalog}].dbo.tkDetail t
LEFT JOIN [{catalog}].dbo.PR pr
       ON pr.WBS1 = t.WBS1
      AND (pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '')
      AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '')
WHERE t.Employee = ?
  AND t.TransDate >= ?
  AND t.TransDate < ?
  AND COALESCE(t.LineItemApprovalStatus,'') <> 'R'
GROUP BY t.TransDate, t.WBS1, pr.Name
ORDER BY t.TransDate";

            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = _staff.EmployeeId });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = startDate });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = endDate });

            var result = new Dictionary<DateTime, List<DayProjectEntry>>();
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r.IsDBNull(0)) continue;
                var raw = r.GetValue(0);
                DateTime date;
                if (raw is DateTime dt) date = dt.Date;
                else if (DateTime.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), out var p)) date = p.Date;
                else continue;

                var wbs1 = GetTrimmed(r, 1);
                var name = GetTrimmed(r, 2);
                var totalHours = GetDouble(r, 3);
                var billableHours = GetDouble(r, 4);
                // D44: a net negative (a correction) is kept, signed; so is +4 billable against -4 admin on one job and day.
                if (Math.Abs(totalHours) < 0.005 && Math.Abs(billableHours) < 0.005) continue;

                if (!result.TryGetValue(date, out var entries))
                {
                    entries = new List<DayProjectEntry>();
                    result[date] = entries;
                }

                entries.Add(new DayProjectEntry
                {
                    Wbs1 = wbs1,
                    ProjectName = string.IsNullOrWhiteSpace(name) ? wbs1 : name,
                    Hours = totalHours,
                    BillableHours = billableHours,
                });
            }

            return result;
        }

        private void BuildMonth()
        {
            var firstDay = new DateTime(_currentMonth.Year, _currentMonth.Month, 1);
            var lastDay = firstDay.AddMonths(1).AddDays(-1);
            var maxProjectHours = _allDayData.Values
                .SelectMany(e => e)
                .Select(e => Math.Abs(e.Hours))
                .Where(h => h > 0)   // the bars divide by it
                .DefaultIfEmpty(1)
                .Max();

            var startDow = (int)firstDay.DayOfWeek;
            var padStart = firstDay.AddDays(-startDow).Date;

            var endDow = (int)lastDay.DayOfWeek;
            var padEnd = lastDay.AddDays(endDow == 6 ? 0 : 6 - endDow).Date;

            var cells = new List<CalendarDayCell>();
            for (var day = padStart; day <= padEnd; day = day.AddDays(1))
            {
                var isOutsideMonth = day.Month != _currentMonth.Month || day.Year != _currentMonth.Year;
                var cell = new CalendarDayCell
                {
                    Date = day,
                    DayLabel = day.Day.ToString(CultureInfo.InvariantCulture),
                    IsOutsideMonth = isOutsideMonth,
                    IsEmpty = true,
                    IsWeekend = day.DayOfWeek == DayOfWeek.Saturday || day.DayOfWeek == DayOfWeek.Sunday,
                };

                if (!isOutsideMonth && _allDayData.TryGetValue(day, out var entries) && entries.Count > 0)
                    cell.Fill(entries, maxProjectHours);

                cells.Add(cell);
            }

            CalendarDayCells.Clear();
            foreach (var cell in cells)
                CalendarDayCells.Add(cell);

            MonthLabelText.Text = _currentMonth.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
            UpdateNavButtons();
        }

        private void PrevMonth_Click(object sender, RoutedEventArgs e)
        {
            _currentMonth = _currentMonth.AddMonths(-1);
            BuildMonth();
        }

        private void NextMonth_Click(object sender, RoutedEventArgs e)
        {
            _currentMonth = _currentMonth.AddMonths(1);
            BuildMonth();
        }

        private void UpdateNavButtons()
        {
            var todayMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            var oldestMonth = _allDayData.Count == 0
                ? todayMonth
                : new DateTime(_allDayData.Keys.Min().Year, _allDayData.Keys.Min().Month, 1);

            PrevMonthButton.IsEnabled = _currentMonth > oldestMonth;
            NextMonthButton.IsEnabled = _currentMonth < todayMonth;
        }


    }
}
