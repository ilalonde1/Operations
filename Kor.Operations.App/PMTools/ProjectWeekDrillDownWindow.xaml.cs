#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Odbc;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using static Kor.Operations.Data.DataReaderHelpers;

namespace Kor.Operations.PMTools
{
    public partial class ProjectWeekDrillDownWindow : Window
    {
        private readonly ProjectDetailRow   _project;
        private readonly StaffUtilizationRow _staff;
        private readonly DeltekOdbcOptions   _odbcOptions;

        public ProjectWeekDrillDownWindow(ProjectDetailRow project, StaffUtilizationRow staff, DeltekOdbcOptions odbcOptions)
        {
            _project = project ?? throw new ArgumentNullException(nameof(project));
            _staff = staff;
            _odbcOptions = odbcOptions ?? throw new ArgumentNullException(nameof(odbcOptions));
            InitializeComponent();
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            Title = $"Project Hours  {_project.ProjectName}";
            ProjectNameText.Text = _project.ProjectName;
            SummaryText.Text = BuildSummary(_project, _staff);
            StatusText.Text = "Loading…";

            // D43 (Codex 20 Dec): the same [start, end) window as the row the project came from (it was always the
            // last 84 days to any future date, while the summary said "12 wk" whatever the period).
            var (startDate, endDate) = StaffHoursDetailWindow.PeriodOf(_staff);

            List<WeekDetailRow> weekRows;
            try
            {
                weekRows = await Task.Run(() =>
                {
                    var dsn = string.IsNullOrWhiteSpace(_odbcOptions.Dsn) ? "Deltek" : _odbcOptions.Dsn;
                    var factory = new VpOdbcDsnFactory(dsn, _odbcOptions.User ?? "",
                        _odbcOptions.Password ?? "", () => new Dictionary<string, string>());

                    using var cn = factory.Create();
                    cn.Open();
                    return LoadWeekRowsForProject(cn, startDate, endDate);
                }).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                // D42 (Codex 20 Dec): a failed read is said here; it used to escape this async void handler.
                Serilog.Log.Warning(ex, "Project week drill for {Employee} on {Wbs1} failed.", _staff.EmployeeId, _project.Wbs1);
                StatusText.Text = $"Could not load the weeks from Deltek: {ex.Message}. Close and reopen to try again.";
                return;
            }

            WeekGrid.ItemsSource = weekRows;
            StatusText.Text = $"{weekRows.Count} weeks shown";
        }

        internal static string BuildSummary(ProjectDetailRow project, StaffUtilizationRow staff)
        {
            var head = $"{project.Wbs1}   {project.Phase}   {project.TotalHrs:0.0} hrs over {staff.PeriodSpan}";
            return project.PctOfTotal is double share ? $"{head}   {share:P0} of total" : head;   // third review, 3-26: no share, no words about one
        }

        private List<WeekDetailRow> LoadWeekRowsForProject(OdbcConnection cn, DateTime startDate, DateTime endDate)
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
  AND t.WBS1 = ?
  AND COALESCE(t.LineItemApprovalStatus,'') <> 'R'
GROUP BY t.TransDate
ORDER BY t.TransDate";

            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = _staff.EmployeeId });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = startDate });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = endDate });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = _project.Wbs1 });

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
            return WeekDetailRow.ByWeek(days, startDate, endDate, compareWithTarget: false);
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    }
}
