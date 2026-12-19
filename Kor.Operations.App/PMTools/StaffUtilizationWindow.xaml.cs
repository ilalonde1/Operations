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
        private readonly double _usdToCadRate;
        private readonly List<StaffUtilizationRow> _rows = new();

        // The period on screen (Jim, 18 Dec: set the period, not a fixed 12 weeks; row 10364). _loadVersion
        // drops a load the user has already superseded by picking another period while it ran.
        private StaffUtilizationPeriod _period = StaffUtilizationPeriod.Weeks12;
        private int _loadVersion;
        private bool _periodReady;

        public StaffUtilizationWindow(DeltekOdbcOptions odbcOptions, FinancialsOptions financialsOptions)
        {
            _odbcOptions = odbcOptions ?? throw new ArgumentNullException(nameof(odbcOptions));
            _usdToCadRate = OrgFx.ParseUsdToCadRate(financialsOptions?.BilledUsdToCadRate);
            InitializeComponent();

            PeriodBox.ItemsSource = StaffUtilizationPeriod.Options(DateTime.Today);
            PeriodBox.SelectedItem = StaffUtilizationPeriod.Weeks12;
            ApplyPeriodLabels();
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

            AiPanel.Initialize(Kor.Operations.Services.AppServices.Get<Kor.Operations.Services.AppAiService>());
        }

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
            var previous = _period;
            _period = picked;
            ApplyPeriodLabels();
            try
            {
                await LoadAsync();
            }
            catch (Exception ex)
            {
                // A failed load leaves the old figures on screen, so the labels and the picker go back to them
                // (review 5701), and the window says why instead of the exception going unhandled.
                Serilog.Log.Warning(ex, "Staff Utilization reload for period {Period} failed.", picked.Label);
                _periodReady = false;
                _period = previous;
                PeriodBox.SelectedItem = previous;
                _periodReady = true;
                ApplyPeriodLabels();
                StatusText.Text = $"Could not load {picked.Label} from Deltek: {ex.Message}. Still showing {previous.Label}.";
            }
        }

        /// <summary>Every on-screen "12-Wk" text follows the period picked.</summary>
        private void ApplyPeriodLabels()
        {
            var p = _period.ShortLabel;
            PeriodTotalHeader.Text = $"{p} Total";
            PeriodAvgHeader.Text = $"{p} Avg";
            PeriodLaborCostHeader.Text = $"{p} Labor Cost";
            PeriodOtCostHeader.Text = $"{p} OT Cost";
            SubtitlePeriodRun.Text = _period.Span;
            RefreshBtn.ToolTip = $"Reload hours from Deltek for the period shown ({_period.Label}).";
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

        private async Task LoadAsync()
        {
            StatusText.Text = "Loading...";
            var version = ++_loadVersion;
            var period = _period;
            var periodStart = period.StartFrom(DateTime.Today);
            var periodWeeks = period.Weeks;

            var rows = await Task.Run(() =>
            {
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
                var fxRate = _usdToCadRate;
                cmd.CommandText = $@"
SELECT
    t.Employee,
    e.FirstName + ' ' + e.LastName AS EmployeeName,
    SUM(CASE WHEN t.TransDate >= ? THEN COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS WeekHrs,
    SUM(CASE WHEN t.TransDate >= ? THEN COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS FourWkHrs,
    SUM(COALESCE(t.RegHrs,0))                                     AS PeriodRegHrs,
    SUM(COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0))         AS PeriodOvtHrs,
    SUM(CASE WHEN t.LaborCode NOT IN ({LaborCodes.Admin}, {LaborCodes.NonBillable})
              AND t.WBS1 NOT LIKE '[A-Z]%'
              AND t.WBS1 NOT LIKE '9[A-Z]%'
              AND t.WBS1 NOT LIKE '99%'
             THEN COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS BillableHrs,
    COUNT(DISTINCT t.WBS1) AS ProjectCount,
    SUM(
        CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(pr.Org,'')))) = 'USA'
             THEN (COALESCE(t.RegAmt,0)+COALESCE(t.OvtAmt,0)+COALESCE(t.SpecialOvtAmt,0)) * ?
             ELSE  COALESCE(t.RegAmt,0)+COALESCE(t.OvtAmt,0)+COALESCE(t.SpecialOvtAmt,0)
        END
    ) AS PeriodLaborCost,
    SUM(
        CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(pr.Org,'')))) = 'USA'
             THEN (COALESCE(t.OvtAmt,0)+COALESCE(t.SpecialOvtAmt,0)) * ?
             ELSE  COALESCE(t.OvtAmt,0)+COALESCE(t.SpecialOvtAmt,0)
        END
    ) AS PeriodOvertimeCost
FROM [{catalog}].dbo.tkDetail t
LEFT JOIN [{catalog}].dbo.EMMain e ON t.Employee = e.Employee
LEFT JOIN [{catalog}].dbo.EMCompany ec ON ec.Employee = t.Employee
LEFT JOIN [{catalog}].dbo.PR pr
       ON pr.WBS1 = t.WBS1
      AND (pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '')
WHERE t.TransDate >= ?
  AND t.Employee IS NOT NULL
  AND LTRIM(RTRIM(t.Employee)) <> ''
  AND UPPER(COALESCE(ec.Status, 'A')) = 'A'
  AND COALESCE(t.LineItemApprovalStatus,'') <> 'R'
GROUP BY t.Employee, e.FirstName, e.LastName
ORDER BY (SUM(COALESCE(t.RegHrs,0)) + SUM(COALESCE(t.OvtHrs,0)) + SUM(COALESCE(t.SpecialOvtHrs,0))) DESC";

                // Parameters in positional order: WeekHrs date, FourWkHrs date,
                // PeriodLaborCost rate, PeriodOvertimeCost rate, period start (the picked period, 12 weeks by
                // default; never under StaffUtilizationPeriod.MinDays, so the WeekHrs/FourWkHrs dates are inside it).
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = DateTime.Today.AddDays(-7) });
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = DateTime.Today.AddDays(-28) });
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.Double, Value = fxRate });
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.Double, Value = fxRate });
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = periodStart });

                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var employeeId         = GetTrimmed(r, 0);
                    var employeeName       = GetTrimmed(r, 1);
                    var weekHrs            = GetDouble(r, 2);
                    var fourWkHrs          = GetDouble(r, 3);
                    var periodRegHrs           = GetDouble(r, 4);
                    var periodOvtHrs           = GetDouble(r, 5);
                    var billableHrs        = GetDouble(r, 6);
                    var projectCount       = (int)GetDouble(r, 7);
                    var periodLaborCost  = GetDouble(r, 8);
                    var periodOvtCost    = GetDouble(r, 9);

                    var periodHrs      = periodRegHrs + periodOvtHrs;
                    var fourWkAvg      = fourWkHrs / 4.0;
                    var periodAvg      = periodHrs / periodWeeks;
                    var utilizationPct = periodAvg / 37.5;
                    var billablePct    = periodHrs > 0 ? billableHrs / periodHrs : 0.0;
                    var costPerBillableHr = billableHrs > 0 ? periodLaborCost / billableHrs : 0.0;

                    // Trend: is the 4-wk pace meaningfully above/below the period average?
                    var trend = fourWkAvg > periodAvg * 1.10 ? "↑"
                              : fourWkAvg < periodAvg * 0.90 ? "↓"
                              : "→";

                    loaded.Add(new StaffUtilizationRow
                    {
                        EmployeeId            = employeeId,
                        EmployeeName          = string.IsNullOrWhiteSpace(employeeName) ? $"({employeeId})" : employeeName,
                        WeekHrs               = weekHrs,
                        FourWkAvg             = fourWkAvg,
                        PeriodHrs             = periodHrs,
                        PeriodAvg             = periodAvg,
                        PeriodStart           = periodStart,
                        PeriodSpan            = period.Span,
                        PeriodShortLabel      = period.ShortLabel,
                        PeriodOvtHrs            = periodOvtHrs,
                        BillablePct           = billablePct,
                        ProjectCount          = projectCount,
                        PeriodLaborCost     = periodLaborCost,
                        PeriodOvertimeCost  = periodOvtCost,
                        CostPerBillableHr     = costPerBillableHr,
                        Trend                 = trend,
                        UtilizationPct = utilizationPct,
                        Status = utilizationPct >= 0.90 ? "High"
                               : utilizationPct >= 0.60 ? "Normal"
                               : "Low",
                    });
                }

                return loaded;
            }).ConfigureAwait(true);

            if (version != _loadVersion)
                return; // the user picked another period while this ran; its load fills the grid

            _rows.Clear();
            _rows.AddRange(rows);
            UtilGrid.ItemsSource = _rows;
            var view = CollectionViewSource.GetDefaultView(UtilGrid.ItemsSource);
            view.Filter = FilterRow;
            UpdateStatus();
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
            if (view == null) { StatusText.Text = "Loading..."; return; }
            StatusText.Text = $"{view.Cast<object>().Count():N0} staff members  ·  double-click a row for details";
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
        public string PeriodSpan { get; set; } = "the last 12 weeks";
        public string PeriodShortLabel { get; set; } = "12-Wk";
        public double PeriodOvtHrs    { get; set; }
        public double BillablePct   { get; set; }
        public int    ProjectCount  { get; set; }
        public double PeriodLaborCost    { get; set; }
        public double PeriodOvertimeCost { get; set; }
        public double CostPerBillableHr    { get; set; }
        public string Trend         { get; set; } = "→";
        public double UtilizationPct { get; set; }
        public string Status        { get; set; } = "";
        public string BillableStatus => BillablePct >= 0.85 ? "Good" : BillablePct >= 0.65 ? "Fair" : "Low";
    }
}
