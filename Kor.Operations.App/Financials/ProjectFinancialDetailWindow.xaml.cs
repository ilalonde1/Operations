#nullable enable
using System;
using System.Collections.ObjectModel;
using System.Data.Odbc;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
using static Kor.Operations.Core.MathHelpers;
using Microsoft.Extensions.DependencyInjection;
namespace Kor.Operations.Financials
{
    public partial class ProjectFinancialDetailWindow : Window
    {
        private readonly string _wbs1;
        // D86 (Codex 20 Dec): the Overview's Total Fee for this row, to show when the breakdown does not tie to it.
        private readonly double _projectTotalFee;
        private readonly bool _hoursIncomplete;
        private readonly double _billedToDate;
        /// <summary>D87 (third review): the target fee per hour the job's row was built with; 0 on a row built by hand.</summary>
        private readonly double _rowTargetRate;
        /// <summary>Finding 7: the window shows CAD, so a USA job's fees and invoices are converted as they are read.</summary>
        private readonly double _fx;
        private readonly FxRates? _rates;   // the read the job's row was converted on: the split by year uses it too (second review, N2)
        private bool _teamLoaded;
        private bool _teamLoading;
        private bool _feeBreakdownExpanded;
        private readonly ObservableCollection<TeamMemberHoursRow> _teamRows = new();

        public ProjectFinancialDetailWindow(FinancialsProjectRow project)
        {
            project ??= new FinancialsProjectRow();
            InitializeComponent();
            _wbs1 = (project.Wbs1 ?? string.Empty).Trim();
            _projectTotalFee = project.TotalFeeCad;
            _hoursIncomplete = project.HoursIncomplete;   // the pre-2019 labour rule: no dollars per hour on any line of this job
            _billedToDate = project.FeeBilledCad;
            _rowTargetRate = project.TargetBillingRate;
            _fx = project.Fx;
            _rates = project.Rates;

            TeamBreakdownGrid.ItemsSource = _teamRows;
            DataContext = new ProjectFinancialDetailVm(project);
            _ = LoadFeeElementsAsync();
            // Row 10572, part 10: a US-dollar job's billed to date also shows its US dollars by the year invoiced, read now for this one job.
            if (OrgFx.IsUsaOrg(project.Org) && _wbs1.Length > 0) _ = LoadFxSplitAsync();
        }

        private async Task LoadFxSplitAsync()
        {
            try
            {
                var text = await Kor.Operations.Services.AppServices.Get<FinancialsService>().BilledSplitTextAsync(new[] { _wbs1 }, System.Threading.CancellationToken.None, _rates);
                FxSplitText.Text = text;
                FxSplitText.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "The US dollar split by year could not be shown for {Wbs1}.", _wbs1);
            }
        }

        private async Task LoadFeeElementsAsync()
        {
            try
            {
                var options = Kor.Operations.Services.AppServices.Get<DeltekOdbcOptions>();
                var catalog = DeltekCatalogValidator.ResolveCatalog(options.Catalog);
                var dsn = string.IsNullOrWhiteSpace(options.Dsn) ? "Deltek" : options.Dsn;
                var factory = new VpOdbcDsnFactory(dsn, options.User ?? "", options.Password ?? "",
                    () => new System.Collections.Generic.Dictionary<string, string>());

                // Raw data collectors
                var prRows = new System.Collections.Generic.List<(string Wbs2, string Wbs3, string ChargeType, string RevMethod, double Fee, string Name)>();
                double parentFee = 0;
                var revLookup = new System.Collections.Generic.Dictionary<(string, string), double>();
                var hrsLookup = new System.Collections.Generic.Dictionary<(string, string), double>();

                using var cn = factory.Create();
                await Task.Run(() => cn.Open());

                // Query 1: All PR elements at WBS2+WBS3 granularity
                using (var cmd = cn.CreateCommand())
                {
                    cmd.CommandTimeout = 30;
                    cmd.CommandText = $@"
SELECT COALESCE(WBS2,''), COALESCE(WBS3,''), COALESCE(ChargeType,''), COALESCE(RevenueMethod,''), Fee, Name
FROM [{catalog}].dbo.PR
WHERE WBS1 = ?
  AND WBS2 IS NOT NULL AND LTRIM(RTRIM(WBS2)) <> ''
ORDER BY WBS2, WBS3";
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = _wbs1 });
                    using var r = await Task.Run(() => cmd.ExecuteReader());
                    while (r.Read())
                    {
                        var wbs2 = r.GetString(0).Trim();
                        var wbs3 = r.GetString(1).Trim();
                        var ct = r.GetString(2).Trim();
                        var rm = r.GetString(3).Trim();
                        var fee = Convert.ToDouble(r.GetValue(4)) * _fx;
                        var name = r.GetString(5).Trim();
                        prRows.Add((wbs2, wbs3, ct, rm, fee, name));
                    }
                }

                // Query 2: Parent row
                using (var cmd2 = cn.CreateCommand())
                {
                    cmd2.CommandTimeout = 15;
                    cmd2.CommandText = $@"
SELECT Fee, COALESCE(ChargeType,''), COALESCE(RevenueMethod,''), Name
FROM [{catalog}].dbo.PR
WHERE WBS1 = ? AND (WBS2 IS NULL OR LTRIM(RTRIM(WBS2)) = '')";
                    cmd2.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = _wbs1 });
                    using var r2 = await Task.Run(() => cmd2.ExecuteReader());
                    if (!r2.Read())
                        throw new InvalidOperationException("Deltek returned no master row for this job");
                    parentFee = Convert.ToDouble(r2.GetValue(0)) * _fx;
                }

                // Query 3: the invoices at WBS2+WBS3 granularity (the hourly rule reads a task's billing)
                using (var cmd3 = cn.CreateCommand())
                {
                    cmd3.CommandTimeout = 30;
                    cmd3.CommandText = BillingSql.BilledPerElement(catalog);
                    cmd3.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = _wbs1 });
                    using var r3 = await Task.Run(() => cmd3.ExecuteReader());
                    while (r3.Read())
                    {
                        var wbs2 = r3.GetString(0).Trim();
                        var wbs3 = r3.GetString(1).Trim();
                        var rev = Convert.ToDouble(r3.GetValue(2)) * _fx;
                        AddTo(revLookup, wbs2, wbs3, rev);
                    }
                }

                // Query 4: tkDetail hours at WBS2+WBS3 granularity
                using (var cmd4 = cn.CreateCommand())
                {
                    cmd4.CommandTimeout = 30;
                    cmd4.CommandText = $@"
SELECT COALESCE(WBS2,''), COALESCE(WBS3,''),
       SUM(COALESCE(RegHrs,0)), SUM(COALESCE(OvtHrs,0)), SUM(COALESCE(SpecialOvtHrs,0))
FROM [{catalog}].dbo.tkDetail
WHERE WBS1 = ?
  AND COALESCE(LineItemApprovalStatus,'') <> 'R'
  AND {JobCostSql.NotAfterToday(DateTime.Today)}
GROUP BY WBS2, WBS3
ORDER BY WBS2, WBS3";
                    cmd4.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = _wbs1 });
                    using var r4 = await Task.Run(() => cmd4.ExecuteReader());
                    while (r4.Read())
                    {
                        var wbs2 = r4.GetString(0).Trim();
                        var wbs3 = r4.GetString(1).Trim();
                        var reg = Convert.ToDouble(r4.GetValue(2));
                        var ovt = Convert.ToDouble(r4.GetValue(3));
                        var specialOvt = Convert.ToDouble(r4.GetValue(4));
                        var total = reg + ovt + specialOvt;
                        AddTo(hrsLookup, wbs2, wbs3, total);
                    }
                }

                // Classify elements into breakdown categories (D86: one rule, ClassifyFeeElements)
                var targetRate = TargetRateFor(_rowTargetRate, options.TargetBillingRate);
                var classified = ClassifyFeeElements(prRows, revLookup, hrsLookup, targetRate);
                if (_hoursIncomplete) foreach (var line in classified.Initial.Concat(classified.FixedExtras).Concat(classified.Absorbed).Concat(classified.Hourly)) line.HoursIncomplete = true;
                var initialPhases = new ObservableCollection<FeeBreakdownRow>(classified.Initial);
                var fixedExtras = new ObservableCollection<FeeBreakdownRow>(classified.FixedExtras);
                var absorbedExtras = new ObservableCollection<FeeBreakdownRow>(classified.Absorbed);
                var hourlyExtras = new ObservableCollection<FeeBreakdownRow>(classified.Hourly);

                // Calculate subtotals
                double initialFeeTotal = 0, initialHrsTotal = 0;
                foreach (var p in initialPhases) { initialFeeTotal += p.Fee; initialHrsTotal += p.Hours; }
                double fixedExtrasFeeTotal = 0, fixedExtrasHrsTotal = 0;
                foreach (var e in fixedExtras) { fixedExtrasFeeTotal += e.Fee; fixedExtrasHrsTotal += e.Hours; }
                double absorbedHrsTotal = 0;
                foreach (var a in absorbedExtras) absorbedHrsTotal += a.Hours;
                double hourlyRevTotal = 0, hourlyHrsTotal = 0;
                foreach (var h in hourlyExtras) { hourlyRevTotal += h.Revenue; hourlyHrsTotal += h.Hours; }

                double fixedFeeTotal = parentFee;
                double fixedFeeHrsTotal = initialHrsTotal + fixedExtrasHrsTotal + absorbedHrsTotal;
                // D86: the total uses the Overview's hourly rule (signed, counted when the job's total is above zero),
                // so Total Value here ties to the Overview's Total Fee.
                // Anything billed past the two is part of the total fee too (JobFee, Ian 21 Dec #158121).
                double beforeOverage = fixedFeeTotal + classified.OverviewHourly;
                double grandTotal = JobFee.Total(beforeOverage, _billedToDate);
                var overage = grandTotal - beforeOverage;
                double grandHrsTotal = fixedFeeHrsTotal + hourlyHrsTotal;

                // Populate UI — Initial Contract
                InitialPhasesList.ItemsSource = initialPhases;
                InitialContractSubtotal.Text = $"${initialFeeTotal:#,##0}";
                InitialContractHrsSubtotal.Text = $"{initialHrsTotal:N1} hrs";

                // Fixed Fee Extras
                if (fixedExtras.Count > 0)
                {
                    FixedExtrasHeader.Visibility = Visibility.Visible;
                    FixedExtrasList.ItemsSource = fixedExtras;
                    FixedExtrasSep.Visibility = Visibility.Visible;
                    FixedExtrasSubtotalRow.Visibility = Visibility.Visible;
                    FixedExtrasSubtotal.Text = $"${fixedExtrasFeeTotal:#,##0}";
                    FixedExtrasHrsSubtotal.Text = $"{fixedExtrasHrsTotal:N1} hrs";
                }

                // Absorbed Extras (contract work tracked separately)
                if (absorbedExtras.Count > 0)
                {
                    AbsorbedExtrasHeader.Visibility = Visibility.Visible;
                    AbsorbedExtrasList.ItemsSource = absorbedExtras;
                    AbsorbedExtrasSep.Visibility = Visibility.Visible;
                    AbsorbedExtrasSubtotalRow.Visibility = Visibility.Visible;
                    AbsorbedExtrasHrsSubtotal.Text = $"{absorbedHrsTotal:N1} hrs";
                }

                FixedFeeTotal.Text = $"${fixedFeeTotal:#,##0}";
                FixedFeeHrsTotal.Text = $"{fixedFeeHrsTotal:N1} hrs";
                if (_hoursIncomplete) { FixedFeePerHrTotal.Text = FeeBreakdownRow.NoRate; FixedFeePerHrTotal.ToolTip = Kor.Operations.PMTools.HistoricalProjectRow.RateRule; }
                else if (fixedFeeHrsTotal > 0)
                    FixedFeePerHrTotal.Text = $"${fixedFeeTotal / fixedFeeHrsTotal:N0}/hr";

                // Hourly Extras
                if (hourlyExtras.Count > 0)
                {
                    HourlyExtrasHeader.Visibility = Visibility.Visible;
                    HourlyExtrasList.ItemsSource = hourlyExtras;
                    HourlyExtrasSep.Visibility = Visibility.Visible;
                    HourlyExtrasSubtotalRow.Visibility = Visibility.Visible;
                    HourlyExtrasSubtotal.Text = $"${hourlyRevTotal:#,##0}";
                    HourlyExtrasHoursTotal.Text = $"{hourlyHrsTotal:N1} hrs";
                }

                GrandTotal.Text = $"${grandTotal:#,##0}";
                // D86: say so when this does not tie to the Overview row it was opened from (read at another time).
                GrandTotal.Text += OverviewDiffersNote(grandTotal, _projectTotalFee);
                if (overage > 0.5)
                    GrandTotal.Text += $"  (includes ${overage:#,##0} billed past the fee)";
                GrandTotal.Text += HourlyLeftOutNote(hourlyRevTotal, classified.OverviewHourly);
                GrandTotalHours.Text = $"{grandHrsTotal:N1} hrs";
                if (_hoursIncomplete) { GrandTotalFeePerHr.Text = FeeBreakdownRow.NoRate; GrandTotalFeePerHr.ToolTip = Kor.Operations.PMTools.HistoricalProjectRow.RateRule; }
                else if (grandHrsTotal > 0)
                    GrandTotalFeePerHr.Text = $"${grandTotal / grandHrsTotal:N0}/hr";

                // Populate summary card with hourly + total
                if (hourlyRevTotal != 0 || hourlyHrsTotal != 0)
                {
                    HourlyRevenueSummaryValue.Text = $"${hourlyRevTotal:#,##0}";
                    HourlyRevenueSummaryHours.Text = $"({hourlyHrsTotal:N1} hrs)";
                    HourlyRevenueSummaryPanel.Visibility = Visibility.Visible;

                    TotalValueSummaryValue.Text = $"${grandTotal:#,##0}";
                    if (HourlyLeftOutNote(hourlyRevTotal, classified.OverviewHourly) is { Length: > 0 } leftOut)
                        TotalValueSummaryValue.ToolTip = leftOut.Trim();
                    TotalValueSummaryPanel.Visibility = Visibility.Visible;
                }

                // Summary line for collapsed view
                FeeBreakdownSummaryText.Text = CollapsedSummary(fixedFeeTotal, hourlyRevTotal, hourlyHrsTotal, overage);
                FeeBreakdownSummaryTotal.Text = $"${grandTotal:#,##0}" + HourlyLeftOutNote(hourlyRevTotal, classified.OverviewHourly);

                // Start collapsed
                _feeBreakdownExpanded = true;
                FeeBreakdownContent.Visibility = Visibility.Visible;
                FeeBreakdownSummary.Visibility = Visibility.Collapsed;
                FeeBreakdownChevron.Text = "\u25BC";

                FeeBreakdownCard.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Failed to load fee elements for {Wbs1}", _wbs1);
                // Round 1, 25: said on the page. It was only logged, and a page with no breakdown looks like a job with no extras.
                FeeBreakdownError.Text = $"The fee breakdown could not be read from Deltek, so any extras and hourly work are not shown here: {ex.Message}. Close and reopen this page to try again.";
                FeeBreakdownError.Visibility = Visibility.Visible;
                FeeBreakdownContent.Visibility = Visibility.Collapsed;
                FeeBreakdownSummary.Visibility = Visibility.Collapsed;
                FeeBreakdownHeader.IsHitTestVisible = false;   // nothing to open
                HourlyRevenueSummaryPanel.Visibility = Visibility.Collapsed;
                TotalValueSummaryPanel.Visibility = Visibility.Collapsed;
                FeeBreakdownCard.Visibility = Visibility.Visible;
            }
        }

        /// <summary>D87 (third review, 23 Dec): the rate the row's budgets were built with. The page read the shared options, which hold
        /// whatever was applied since the row was built. The options are for a row that carries no rate.</summary>
        internal static double TargetRateFor(double rowRate, double optionsRate)
            => rowRate > 0 ? rowRate : optionsRate > 0 ? optionsRate : AnalyticsThresholds.DefaultTargetBillingRate;

        /// <summary>Row 2-17 (third review): a blank and a null phase or task are one key once trimmed, and Deltek groups them as
        /// two rows, so the second is ADDED; it used to replace the first.</summary>
        internal static void AddTo(Dictionary<(string, string), double> byElement, string? wbs2, string? wbs3, double value)
        {
            var key = ((wbs2 ?? "").Trim(), (wbs3 ?? "").Trim());
            byElement[key] = byElement.GetValueOrDefault(key) + value;
        }

        /// <summary>Row 2-17: a difference from the Overview that shows in whole dollars is named; under $1 it was not.</summary>
        internal static string OverviewDiffersNote(double total, double overviewTotal)
            => Math.Abs(total - overviewTotal) > 0.5 ? $"  (Overview: ${overviewTotal:#,##0})" : "";

        /// <summary>Row 2-17: the line shown when the breakdown is closed, with every part of the total beside it. The total holds
        /// what is billed past the fee, and the line named the fixed and the hourly part only.</summary>
        internal static string CollapsedSummary(double fixedFee, double hourly, double hourlyHours, double billedPastTheFee)
            => $"Fixed: ${fixedFee:#,##0}"
               + (hourly != 0 ? $"  +  Hourly: ${hourly:#,##0} ({hourlyHours:N1} hrs)" : "")
               + (billedPastTheFee > 0.5 ? $"  +  Billed past the fee: ${billedPastTheFee:#,##0}" : "");

        /// <summary>R10g: the total leaves out hourly billing that nets below zero (the Overview's rule); empty when it is in.</summary>
        internal static string HourlyLeftOutNote(double hourlyRevenue, double countedInTotal)
            => Math.Abs(hourlyRevenue - countedInTotal) > 0.5 ? $"  (hourly ${hourlyRevenue:#,##0} is below zero and not in this total, as on the Overview)" : "";

        /// <summary>
        /// D86 (Codex 20 Dec): sorts the job's Deltek elements into the fee breakdown. The hourly rule is the Overview's
        /// (LoadHourlyRevenueSync): any task (WBS2 and WBS3 set) with fee 0 and billings, X or not, signed; the job's
        /// hourly total counts only when above zero. Hours on a phase's own tasks roll into the phase; hours charged to
        /// the job itself or to tasks not listed are kept as one line (they used to vanish). An X header's fee is listed
        /// when none of its tasks carries a fee (the tasks' fees are listed otherwise), so neither is lost or doubled.
        /// D86 (third review, 23 Dec): when its tasks do carry fees and they do not add up to the header's, one more line holds
        /// the difference, so the lines of the extra add up to its header, which is what the Overview counts.
        /// </summary>
        internal static (List<FeeBreakdownRow> Initial, List<FeeBreakdownRow> FixedExtras, List<FeeBreakdownRow> Absorbed,
            List<FeeBreakdownRow> Hourly, double OverviewHourly) ClassifyFeeElements(
            IReadOnlyList<(string Wbs2, string Wbs3, string ChargeType, string RevMethod, double Fee, string Name)> prRows,
            IReadOnlyDictionary<(string, string), double> revLookup,
            IReadOnlyDictionary<(string, string), double> hrsLookup,
            double targetRate)
        {
            var initial = new List<FeeBreakdownRow>();
            var fixedExtras = new List<FeeBreakdownRow>();
            var absorbed = new List<FeeBreakdownRow>();
            var hourly = new List<FeeBreakdownRow>();
            var claimed = new HashSet<(string, string)>();

            double Hrs(string w2, string w3) => hrsLookup.TryGetValue((w2, w3), out var h) ? h : 0;
            double Rev(string w2, string w3) => revLookup.TryGetValue((w2, w3), out var v) ? v : 0;
            static bool IsExtra(string w2) => w2.StartsWith("X", StringComparison.OrdinalIgnoreCase);
            bool SameWbs2(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

            var hourlyKeys = prRows
                .Where(r => r.Wbs3.Length > 0 && r.Fee == 0 && Rev(r.Wbs2, r.Wbs3) != 0)
                .Select(r => (r.Wbs2, r.Wbs3))
                .ToHashSet();
            var phases = prRows.Where(r => !IsExtra(r.Wbs2) && r.Wbs3.Length == 0).Select(r => r.Wbs2)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var row in prRows)
            {
                var key = (row.Wbs2, row.Wbs3);
                var isExtra = IsExtra(row.Wbs2);
                var isTask = row.Wbs3.Length > 0;

                if (hourlyKeys.Contains(key))
                {
                    hourly.Add(new FeeBreakdownRow { Wbs2 = row.Wbs2, Wbs3 = row.Wbs3, Name = row.Name, Revenue = Rev(row.Wbs2, row.Wbs3), Hours = Hrs(row.Wbs2, row.Wbs3), TargetRate = targetRate });
                    claimed.Add(key);
                }
                else if (!isExtra && !isTask)
                {
                    // Initial contract phase (WBS2-level, e.g. 1.PD, 2.SD), with the hours on its own tasks.
                    var tasks = prRows.Where(t => SameWbs2(t.Wbs2, row.Wbs2) && t.Wbs3.Length > 0 && !hourlyKeys.Contains((t.Wbs2, t.Wbs3))).ToList();
                    var hours = Hrs(row.Wbs2, row.Wbs3) + tasks.Sum(t => Hrs(t.Wbs2, t.Wbs3));
                    initial.Add(new FeeBreakdownRow { Wbs2 = row.Wbs2, Wbs3 = row.Wbs3, Wbs3Keys = tasks.Select(t => t.Wbs3).Prepend(row.Wbs3).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), Name = row.Name, Fee = row.Fee, Hours = hours, TargetRate = targetRate });
                    claimed.Add(key);
                    foreach (var t in tasks) claimed.Add((t.Wbs2, t.Wbs3));
                }
                else if (!isExtra && isTask)
                {
                    // A task under a listed phase is counted in that phase; one with no phase row is kept on its own.
                    if (phases.Contains(row.Wbs2)) continue;
                    if (Hrs(row.Wbs2, row.Wbs3) != 0)
                        absorbed.Add(new FeeBreakdownRow { Wbs2 = row.Wbs2, Wbs3 = row.Wbs3, Name = row.Name, Hours = Hrs(row.Wbs2, row.Wbs3), TargetRate = targetRate });
                    claimed.Add(key);
                }
                else if (isExtra && !isTask)
                {
                    // X header: listed with its fee only when none of its tasks carries a fee.
                    var taskHasFee = prRows.Any(t => SameWbs2(t.Wbs2, row.Wbs2) && t.Wbs3.Length > 0 && t.Fee != 0);
                    if (row.Fee != 0 && !taskHasFee)
                    {
                        fixedExtras.Add(new FeeBreakdownRow { Wbs2 = row.Wbs2, Wbs3 = row.Wbs3, Name = row.Name, Fee = row.Fee, Hours = Hrs(row.Wbs2, row.Wbs3), TargetRate = targetRate });
                        claimed.Add(key);
                    }
                    else if (row.Fee != 0)
                    {
                        var rest = row.Fee - prRows.Where(t => SameWbs2(t.Wbs2, row.Wbs2) && t.Wbs3.Length > 0).Sum(t => t.Fee);
                        if (Math.Abs(rest) > AnalyticsThresholds.RoundingDollarFloor)
                        {
                            fixedExtras.Add(new FeeBreakdownRow { Wbs2 = row.Wbs2, Wbs3 = row.Wbs3, Name = row.Name + HeaderRestWords, Fee = rest, Hours = Hrs(row.Wbs2, row.Wbs3), TargetRate = targetRate });
                            claimed.Add(key);
                        }
                    }
                }
                else if (row.Fee != 0)
                {
                    // Fixed fee extra (WBS3-level with fee, e.g. X.4/03 Restart Fee); a credit (negative) is kept.
                    fixedExtras.Add(new FeeBreakdownRow { Wbs2 = row.Wbs2, Wbs3 = row.Wbs3, Name = row.Name, Fee = row.Fee, Hours = Hrs(row.Wbs2, row.Wbs3), TargetRate = targetRate });
                    claimed.Add(key);
                }
                else
                {
                    // Absorbed extra — contract work tracked separately, covered by fixed fee
                    if (Hrs(row.Wbs2, row.Wbs3) != 0)
                        absorbed.Add(new FeeBreakdownRow { Wbs2 = row.Wbs2, Wbs3 = row.Wbs3, Name = row.Name, Hours = Hrs(row.Wbs2, row.Wbs3), TargetRate = targetRate });
                    claimed.Add(key);
                }
            }

            var unlisted = hrsLookup.Where(kv => !claimed.Contains(kv.Key)).Sum(kv => kv.Value);
            if (unlisted != 0)
                absorbed.Add(new FeeBreakdownRow { Name = "Hours on the job itself or on tasks not listed", Hours = unlisted, TargetRate = targetRate });

            var hourlyTotal = hourly.Sum(h => h.Revenue);
            return (initial, fixedExtras, absorbed, hourly, hourlyTotal > 0 ? hourlyTotal : 0);
        }

        /// <summary>D86: what the line of the difference is, after the phase's name.</summary>
        internal const string HeaderRestWords = " (the phase's fee, less its tasks' fees)";

        private void MetricDictionaryBtn_Click(object sender, RoutedEventArgs e)
        {
            var win = new FinancialMetricDictionaryWindow { Owner = this };
            win.Show();
        }

        private void FeeBreakdown_ToggleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            _feeBreakdownExpanded = !_feeBreakdownExpanded;
            FeeBreakdownContent.Visibility = _feeBreakdownExpanded ? Visibility.Visible : Visibility.Collapsed;
            FeeBreakdownSummary.Visibility = _feeBreakdownExpanded ? Visibility.Collapsed : Visibility.Visible;
            FeeBreakdownChevron.Text = _feeBreakdownExpanded ? "\u25BC" : "\u25B6";
        }

        private static string Placeholders(IReadOnlyList<string> values) => string.Join(", ", values.Select(_ => "?"));

        private async void HourlyExtra_DrillDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not FeeBreakdownRow row)
                return;

            // No drill-down if no hours logged, or for the "not listed" line (it has no single task to read)
            if (row.Hours == 0 || string.IsNullOrEmpty(row.Wbs2))
                return;

            // Toggle visibility if already loaded
            if (row.IsDetailLoaded)
            {
                row.DrillDownVisibility = row.DrillDownVisibility == Visibility.Visible
                    ? Visibility.Collapsed : Visibility.Visible;
                return;
            }

            // D89 (Codex 20 Dec): a second click while the first read is running is ignored (it used to append twice).
            if (row.IsDetailLoading)
                return;
            row.IsDetailLoading = true;

            // Query tkDetail joined with EMMain for employee names + detail
            try
            {
                var options = Kor.Operations.Services.AppServices.Get<DeltekOdbcOptions>();
                var catalog = DeltekCatalogValidator.ResolveCatalog(options.Catalog);
                var dsn = string.IsNullOrWhiteSpace(options.Dsn) ? "Deltek" : options.Dsn;
                var factory = new VpOdbcDsnFactory(dsn, options.User ?? "", options.Password ?? "",
                    () => new System.Collections.Generic.Dictionary<string, string>());

                using var cn = factory.Create();
                await Task.Run(() => cn.Open());

                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = 30;
                cmd.CommandText = $@"
SELECT tk.Employee,
       COALESCE(em.FirstName,'') + ' ' + COALESCE(em.LastName,'') AS EmployeeName,
       LTRIM(RTRIM(COALESCE(tk.Category,''))) AS Category,
       SUM(COALESCE(tk.RegHrs,0) + COALESCE(tk.OvtHrs,0) + COALESCE(tk.SpecialOvtHrs,0)) AS TotalHrs,
       MIN(tk.TransDate) AS FirstEntry,
       MAX(tk.TransDate) AS LastEntry
FROM [{catalog}].dbo.tkDetail tk
LEFT JOIN [{catalog}].dbo.EMMain em ON em.Employee = tk.Employee
WHERE tk.WBS1 = ? AND LTRIM(RTRIM(COALESCE(tk.WBS2,''))) = ? AND LTRIM(RTRIM(COALESCE(tk.WBS3,''))) IN ({Placeholders(row.Wbs3Keys)})
  AND COALESCE(tk.LineItemApprovalStatus,'') <> 'R'
  AND {JobCostSql.NotAfterToday(DateTime.Today, "tk.TransDate")}
GROUP BY tk.Employee, COALESCE(em.FirstName,'') + ' ' + COALESCE(em.LastName,''), LTRIM(RTRIM(COALESCE(tk.Category,'')))
HAVING SUM(COALESCE(tk.RegHrs,0) + COALESCE(tk.OvtHrs,0) + COALESCE(tk.SpecialOvtHrs,0)) <> 0
ORDER BY SUM(COALESCE(tk.RegHrs,0) + COALESCE(tk.OvtHrs,0) + COALESCE(tk.SpecialOvtHrs,0)) DESC";
                // D89 (third review, 23 Dec): and trimmed the same way in both; " A" listed as "A" and then found no lines.
                // D89 (Codex 20 Dec): category coalesced the same way here and in the timesheet read (a NULL category
                // used to become "" and then match nothing); signed sums kept (a negative correction used to vanish).
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = _wbs1 });
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = row.Wbs2 });
                foreach (var wbs3 in row.Wbs3Keys)
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = wbs3 });

                var loaded = new List<EmployeeHoursRow>();
                using (var r = await Task.Run(() => cmd.ExecuteReader()))
                {
                    while (r.Read())
                    {
                        loaded.Add(new EmployeeHoursRow
                        {
                            EmployeeCode = r.IsDBNull(0) ? "" : r.GetString(0).Trim(),
                            Employee = r.GetString(1).Trim(),
                            Category = r.GetString(2).Trim(),
                            Hours = r.IsDBNull(3) ? 0 : Convert.ToDouble(r.GetValue(3), CultureInfo.InvariantCulture),
                            FirstEntry = r.IsDBNull(4) ? (DateTime?)null : r.GetDateTime(4),
                            LastEntry = r.IsDBNull(5) ? (DateTime?)null : r.GetDateTime(5),
                        });
                    }
                }

                // D89: put on screen only once the whole read succeeded.
                row.EmployeeBreakdown.Clear();
                foreach (var emp in loaded) row.EmployeeBreakdown.Add(emp);
                row.IsDetailLoaded = true;
                row.DrillDownVisibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Failed to load employee drill-down for {Wbs1}/{Wbs2}/{Wbs3}", _wbs1, row.Wbs2, row.Wbs3);
                // D89: the failure is shown, not only logged; clicking again tries again.
                MessageBox.Show(this, $"The hours for {row.Name} could not be read from Deltek: {ex.Message}\n\nClick the row again to try again.",
                    "Project detail", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                row.IsDetailLoading = false;
            }
        }

        private async void EmployeeEntry_DrillDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement fe)
                return;

            // Walk up to find the FeeBreakdownRow context for WBS2/WBS3
            var empRow = fe.DataContext as EmployeeHoursRow;
            if (empRow == null) return;

            // Find parent FeeBreakdownRow by walking up the visual tree
            var parent = fe;
            FeeBreakdownRow? feeRow = null;
            while (parent != null)
            {
                parent = System.Windows.Media.VisualTreeHelper.GetParent(parent) as FrameworkElement;
                if (parent?.DataContext is FeeBreakdownRow fr)
                {
                    feeRow = fr;
                    break;
                }
            }
            if (feeRow == null) return;

            // Toggle if already loaded
            if (empRow.IsDetailLoaded)
            {
                empRow.DrillDownVisibility = empRow.DrillDownVisibility == Visibility.Visible
                    ? Visibility.Collapsed : Visibility.Visible;
                return;
            }

            // D89 (Codex 20 Dec): one read at a time per row.
            if (empRow.IsDetailLoading)
                return;
            empRow.IsDetailLoading = true;

            try
            {
                var options = Kor.Operations.Services.AppServices.Get<DeltekOdbcOptions>();
                var catalog = DeltekCatalogValidator.ResolveCatalog(options.Catalog);
                var dsn = string.IsNullOrWhiteSpace(options.Dsn) ? "Deltek" : options.Dsn;
                var factory = new VpOdbcDsnFactory(dsn, options.User ?? "", options.Password ?? "",
                    () => new System.Collections.Generic.Dictionary<string, string>());

                using var cn = factory.Create();
                await Task.Run(() => cn.Open());

                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = 30;
                cmd.CommandText = $@"
SELECT TransDate, LTRIM(RTRIM(COALESCE(Category,''))), COALESCE(RegHrs,0), COALESCE(OvtHrs,0), COALESCE(SpecialOvtHrs,0), TransComment
FROM [{catalog}].dbo.tkDetail
WHERE WBS1 = ? AND LTRIM(RTRIM(COALESCE(WBS2,''))) = ? AND LTRIM(RTRIM(COALESCE(WBS3,''))) IN ({Placeholders(feeRow.Wbs3Keys)}) AND LTRIM(RTRIM(Employee)) = ? AND LTRIM(RTRIM(COALESCE(Category,''))) = ?
  AND COALESCE(LineItemApprovalStatus,'') <> 'R'
  AND {JobCostSql.NotAfterToday(DateTime.Today)}
ORDER BY TransDate";
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = _wbs1 });
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = feeRow.Wbs2 });
                foreach (var wbs3 in feeRow.Wbs3Keys)
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = wbs3 });
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = empRow.EmployeeCode });
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = empRow.Category });

                var rawEntries = new List<(DateTime? Date, double Reg, double Ovt, double SpecialOvt, string? Comment)>();
                using (var r = await Task.Run(() => cmd.ExecuteReader()))
                {
                    while (r.Read())
                    {
                        // D89: an undated line no longer aborts the read; it is listed under "No date".
                        var date = r.IsDBNull(0) ? (DateTime?)null : r.GetDateTime(0);
                        var reg = Convert.ToDouble(r.GetValue(2), CultureInfo.InvariantCulture);
                        var ovt = Convert.ToDouble(r.GetValue(3), CultureInfo.InvariantCulture);
                        var specialOvt = Convert.ToDouble(r.GetValue(4), CultureInfo.InvariantCulture);
                        var comment = r.IsDBNull(5) ? null : r.GetString(5).Trim();
                        rawEntries.Add((date, reg, ovt, specialOvt, string.IsNullOrWhiteSpace(comment) ? null : comment));
                    }
                }

                // Group by month (undated lines first, under "No date")
                var grouped = new SortedDictionary<(int Year, int Month), List<(DateTime? Date, double Reg, double Ovt, double SpecialOvt, string? Comment)>>();
                foreach (var entry in rawEntries)
                {
                    var key = entry.Date is DateTime dt ? (dt.Year, dt.Month) : (0, 0);
                    if (!grouped.ContainsKey(key))
                        grouped[key] = new();
                    grouped[key].Add(entry);
                }

                var groups = new List<TimesheetMonthGroup>();
                foreach (var kvp in grouped)
                {
                    var days = new ObservableCollection<TimesheetDayEntry>();
                    double monthTotal = 0;
                    foreach (var d in kvp.Value)
                    {
                        var total = d.Reg + d.Ovt + d.SpecialOvt;
                        monthTotal += total;
                        days.Add(new TimesheetDayEntry
                        {
                            Date = d.Date,
                            Hours = total,
                            OvtHrs = d.Ovt + d.SpecialOvt,
                            Comment = d.Comment,
                        });
                    }
                    groups.Add(new TimesheetMonthGroup
                    {
                        MonthLabel = kvp.Key.Year == 0 ? "No date" : new DateTime(kvp.Key.Year, kvp.Key.Month, 1).ToString("MMM yyyy"),
                        TotalHours = monthTotal,
                        Days = days,
                    });
                }

                // D89: put on screen only once the whole read succeeded.
                empRow.MonthGroups.Clear();
                foreach (var g in groups) empRow.MonthGroups.Add(g);
                empRow.IsDetailLoaded = true;
                empRow.DrillDownVisibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Failed to load timesheet entries for {Employee} on {Wbs1}/{Wbs2}/{Wbs3}",
                    empRow.EmployeeCode, _wbs1, feeRow.Wbs2, feeRow.Wbs3);
                MessageBox.Show(this, $"The timesheet lines for {empRow.Employee} could not be read from Deltek: {ex.Message}\n\nClick the name again to try again.",
                    "Project detail", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                empRow.IsDetailLoading = false;
            }
        }

        private async void TeamBreakdownExpander_Expanded(object sender, RoutedEventArgs e)
        {
            if (_teamLoaded || _teamLoading)
                return;

            if (string.IsNullOrWhiteSpace(_wbs1))
                return;

            _teamLoading = true;
            ShowTeamStatus("Loading team breakdown...");

            try
            {
                var options = Kor.Operations.Services.AppServices.Get<DeltekOdbcOptions>();
                var dsn = string.IsNullOrWhiteSpace(options.Dsn) ? "Deltek" : options.Dsn;
                var user = options.User ?? string.Empty;
                var pwd = options.Password ?? string.Empty;
                var catalog = DeltekCatalogValidator.ResolveCatalog(options.Catalog);
                var factory = new VpOdbcDsnFactory(dsn, user, pwd, () => new System.Collections.Generic.Dictionary<string, string>());

                using var cn = factory.Create();
#if NET6_0_OR_GREATER
                await cn.OpenAsync().ConfigureAwait(true);
#else
                cn.Open();
#endif
                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = SqlTimeouts.UiFacing;
                cmd.CommandText = $@"
SELECT
    COALESCE(e.FirstName,'') + ' ' + COALESCE(e.LastName,'') AS EmployeeName,
    SUM(COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0)) AS TotalHours
FROM [{catalog}].dbo.tkDetail t
LEFT JOIN [{catalog}].dbo.EMMain e ON t.Employee = e.Employee
WHERE t.WBS1 = ?
  AND COALESCE(t.LineItemApprovalStatus,'') <> 'R'
  AND {JobCostSql.NotAfterToday(DateTime.Today, "t.TransDate")}
GROUP BY t.Employee, COALESCE(e.FirstName,'') + ' ' + COALESCE(e.LastName,'')
ORDER BY TotalHours DESC";
                // D88 (Codex 20 Dec): grouped by employee ID (two people with one name stay two rows); each share is of
                // the total of these same rows (it used to be the Overview row's seven-code total, read at another time).
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = _wbs1 });

#if NET6_0_OR_GREATER
                using var r = await cmd.ExecuteReaderAsync().ConfigureAwait(true);
#else
                using var r = cmd.ExecuteReader();
#endif
                var read = new List<(string Name, double Hours)>();
                while (r.Read())
                {
                    var name = r.IsDBNull(0) ? "" : (Convert.ToString(r.GetValue(0)) ?? "");
                    name = name.Trim();
                    if (string.IsNullOrWhiteSpace(name))
                        name = "(Unknown)";

                    double hrs = 0.0;
                    if (!r.IsDBNull(1))
                    {
                        var v = r.GetValue(1);
                        if (v is double d) hrs = d;
                        else if (v is float f) hrs = f;
                        else if (v is decimal m) hrs = (double)m;
                        else if (double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)) hrs = parsed;
                    }
                    read.Add((name, hrs));
                }

                _teamRows.Clear();
                foreach (var row in TeamShares(read))
                    _teamRows.Add(row);

                if (_teamRows.Count == 0)
                    ShowTeamStatus("No team hours found for this project.");
                else
                    HideTeamStatus();

                // D88 (Codex 20 Dec): loaded only on success; a failed read is tried again on the next expand.
                _teamLoaded = true;
            }
            catch (Exception ex)
            {
                _teamRows.Clear();
                ShowTeamStatus($"Unable to load team breakdown: {ex.Message}. Collapse and expand to try again.");
            }
            finally
            {
                _teamLoading = false;
            }
        }

        /// <summary>D88 (Codex 20 Dec): one row per person as read, each share of the total of these rows.</summary>
        internal static List<TeamMemberHoursRow> TeamShares(IReadOnlyList<(string Name, double Hours)> rows)
        {
            var total = rows.Sum(x => x.Hours);
            return rows.Select(x => new TeamMemberHoursRow
            {
                EmployeeName = x.Name,
                TotalHours = x.Hours,
                PercentOfProject = SafeDiv(x.Hours, total),
                AllHours = total,
            }).ToList();
        }

        private void ShowTeamStatus(string msg)
        {
            TeamBreakdownStatus.Text = msg ?? "";
            TeamBreakdownStatus.Visibility = Visibility.Visible;
        }

        private void HideTeamStatus()
        {
            TeamBreakdownStatus.Text = "";
            TeamBreakdownStatus.Visibility = Visibility.Collapsed;
        }


        internal sealed class ProjectFinancialDetailVm
        {
            public string ProjectName { get; }
            public string Wbs1 { get; }
            public string Pm { get; }
            public string Phase { get; }
            public string DeliveryConfidence { get; }
            public string DeliveryConfidenceSummary { get; }
            public string DeliveryConfidenceTooltip { get; }
            public DeliveryConfidenceLevel ConfidenceLevel { get; }
            public ObservableCollection<string> RiskDrivers { get; } = new();
            public Visibility RiskDriversVisibility { get; }
            public Visibility NoRiskDriversVisibility { get; }

            public string CurrencyNote { get; }
            public double FixedFee { get; }
            public double Fee { get; }
            public double FeeBilled { get; }
            public double UnpostedFeeBilled { get; }
            public double FeeBilledWithUnposted { get; }
            public double SubconsultantCost { get; }
            public double PercentBilled { get; }
            public double PercentBilledWithUnposted { get; }
            public string PercentBilledWithUnpostedText => PercentText.Share(PercentBilledWithUnposted, Fee);
            public bool   HasUnpostedBilling { get; }
            // Pass-throughs to FinancialsProjectRow's derived profitability props
            // so the detail window stat panels can bind without reaching across
            // the VM boundary. Tier strings drive the badge dot DataTriggers.
            public double Multiplier { get; }
            public double Margin { get; }
            public double ProfitDollars { get; }
            public string MultiplierTier { get; }
            public string MarginTier { get; }

            public double HoursSpent { get; }
            public double HoursBudgeted { get; }
            public string HoursBudgetedText => PercentText.BudgetHours(HoursBudgeted);
            public double HoursRemaining { get; }
            public double PercentHoursSpent { get; }
            /// <summary>What the page shows for the two figures above (row 10574, 22 Dec 2026): "no budget" on a job with no hours
            /// budget, as PM Capacity and the Workload Meeting say it. 157 active jobs read negative hours remaining and 0% spent
            /// (60058-24: -752 h).</summary>
            public string HoursRemainingText => HoursLeftOver.RemainingText(HoursBudgeted, HoursSpent);
            public string PercentHoursSpentText => HoursBudgeted > 0 ? PercentHoursSpent.ToString("P0", CultureInfo.CurrentCulture) : HoursLeftOver.NoBudgetText;

            public double BacklogDollars { get; }
            public double BacklogPercent { get; }
            public string BacklogPercentText => PercentText.Share(BacklogPercent, Fee);

            public Visibility BurnRiskVisibility { get; }
            public Visibility OverBudgetVisibility { get; }
            public Visibility OverbilledVisibility { get; }
            public Visibility SubconsultantCostVisibility { get; }

            public int TotalInspections { get; }
            public int LastMonthInspections { get; }
            internal const string AllowanceNotRead = "could not be read";
            /// <summary>Row 2454: the number, "Unlimited", "Not set", or "could not be read" when Deltek did not give it.</summary>
            public string InspectionsIncludedText { get; }
            /// <summary>Included minus <see cref="TotalInspections"/>; blank when Unlimited, Not set or unread.</summary>
            public string InspectionsLeftText { get; }

            public ObservableCollection<DisciplineRow> Disciplines { get; } = new();


            public ProjectFinancialDetailVm(FinancialsProjectRow p)
            {
                p ??= new FinancialsProjectRow();
                ProjectName = (p?.Name ?? string.Empty).Trim();
                Wbs1 = (p?.Wbs1 ?? string.Empty).Trim();
                Pm = (p?.Pm ?? string.Empty).Trim();
                Phase = (p?.Phase ?? string.Empty).Trim();
                TotalInspections = p?.TotalInspections ?? 0;
                LastMonthInspections = p?.LastMonthInspections ?? 0;
                var allowance = p?.InspectionAllowance;
                // Row 2-18 (third review, 23 Dec): this page names no reason elsewhere, so the words do ("n/a" was all it said). The
                // Inspections screen, which shares the rule, keeps "n/a".
                InspectionsIncludedText = allowance is null ? AllowanceNotRead : Kor.Operations.PMTools.InspectionAllowanceRules.IncludedText(allowance);
                InspectionsLeftText = Kor.Operations.PMTools.InspectionAllowanceRules.LeftText(
                    allowance is { } a ? Kor.Operations.PMTools.InspectionAllowanceRules.Left(a, TotalInspections) : null);

                // Finding 7: every amount in CAD, as on the Overview.
                var fx = p?.Fx ?? 1.0;
                CurrencyNote = fx == 1.0 ? "Amounts in CAD." : $"Amounts in CAD; this is a US job, converted from USD at {FxRates.RateText((decimal)fx)}.";
                FixedFee = (p?.Fee ?? 0.0) * fx;
                Fee = p?.TotalFeeCad ?? 0.0;
                FeeBilled = (p?.FeeBilled ?? 0.0) * fx;
                UnpostedFeeBilled = (p?.UnpostedFeeBilled ?? 0.0) * fx;
                FeeBilledWithUnposted = p?.FeeBilledCad ?? 0.0;
                SubconsultantCost = p?.SupplierCostCad ?? 0.0;
                PercentBilled = p?.PercentBilled ?? SafeDiv(FeeBilled, Fee);
                PercentBilledWithUnposted = p?.PercentBilledWithUnposted ?? SafeDiv(FeeBilledWithUnposted, Fee);
                HasUnpostedBilling = p?.HasUnpostedBilling ?? false;
                Multiplier      = p?.Multiplier      ?? 0.0;
                Margin          = p?.Margin          ?? 0.0;
                ProfitDollars   = p?.ProfitCad       ?? 0.0;
                MultiplierTier  = p?.MultiplierTier  ?? "NoData";
                MarginTier      = p?.MarginTier      ?? "NoData";

                var eng = p?.EngHrs ?? 0.0;
                var draft = p?.DraftHrs ?? 0.0;
                var insp = p?.InspHrs ?? 0.0;
                var docPrep = p?.DocPrepHrs ?? 0.0;
                var gen = p?.GenHrs ?? 0.0;
                var admin = p?.AdminHrs ?? 0.0;
                var nonBill = p?.NonBillHrs ?? 0.0;

                HoursSpent = eng + draft;
                HoursBudgeted = (p?.DraftBudget ?? 0.0) + (p?.EngBudget ?? 0.0);
                HoursRemaining = HoursBudgeted - HoursSpent;
                PercentHoursSpent = SafeDiv(HoursSpent, HoursBudgeted);

                BacklogDollars = Fee - FeeBilledWithUnposted;
                BacklogPercent = SafeDiv(BacklogDollars, Fee);

                // D85 (Codex 20 Dec): each share is of the hours in this grid (all seven codes), so they sum to 100%.
                // Budget burn above stays production-only (Eng + Draft).
                var gridHours = eng + draft + insp + docPrep + gen + admin + nonBill;
                AddDiscipline("Eng", eng, gridHours);
                AddDiscipline("Draft", draft, gridHours);
                // Chk merged into Eng
                AddDiscipline("Insp", insp, gridHours);
                AddDiscipline("DocPrep", docPrep, gridHours);
                AddDiscipline("Gen", gen, gridHours);
                AddDiscipline("Admin", admin, gridHours);
                AddDiscipline("NonBill", nonBill, gridHours);

                // R11b: the badge's own gap, so the flag never stands beside "No active delivery risks detected".
                BurnRiskVisibility = HoursBudgeted > 0 && PercentHoursSpent - PercentBilledWithUnposted > AnalyticsThresholds.DeliveryGapThreshold ? Visibility.Visible : Visibility.Collapsed;
                OverBudgetVisibility = HoursBudgeted > 0 && HoursRemaining < 0 ? Visibility.Visible : Visibility.Collapsed;
                OverbilledVisibility = p is { FeeBeforeOverage: > 0 } && Fee > (p.FeeBeforeOverage * fx) + 0.5 ? Visibility.Visible : Visibility.Collapsed;
                // Row 2-17 (third review): a supplier credit moves the job's profit, so its line shows too.
                SubconsultantCostVisibility = Math.Abs(SubconsultantCost) > AnalyticsThresholds.RoundingDollarFloor ? Visibility.Visible : Visibility.Collapsed;

                var dc = DeliveryConfidenceCalculator.Compute(p);
                DeliveryConfidence = dc.Status;
                DeliveryConfidenceSummary = dc.Summary;
                DeliveryConfidenceTooltip = dc.Tooltip;
                ConfidenceLevel = DeliveryConfidenceCalculator.LevelOf(dc);

                BuildRiskDrivers(p!, HoursSpent, HoursBudgeted, HoursRemaining, BacklogDollars, dc);
                RiskDriversVisibility = RiskDrivers.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                NoRiskDriversVisibility = RiskDrivers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;


            }

            private void AddDiscipline(string name, double hrs, double total)
            {
                Disciplines.Add(new DisciplineRow
                {
                    Discipline = name,
                    Hours = hrs,
                    PercentOfTotal = SafeDiv(hrs, total),
                    AllHours = total,
                });
            }


            private void BuildRiskDrivers(FinancialsProjectRow p, double hoursSpent, double hoursBudgeted, double hoursRemaining, double backlogDollars, DeliveryConfidenceCalculator.Result dc)
            {
                var candidates = new List<(int Severity, double Magnitude, string Text)>(8);

                // D87 (Codex 20 Dec): the badge's own rule is the first driver, so a Critical / At Risk / Watch badge never
                // shows "no risk drivers" (20/100 eng + 100/100 draft, nothing billed, was Critical with no driver listed).
                if (dc.Status != "High Confidence" && !string.IsNullOrWhiteSpace(dc.Summary))
                    candidates.Add((-1, 0, dc.Summary));

                // 0 = most severe, higher is less severe.
                var engBudget = p?.EngBudget ?? 0.0;
                var engHours = p?.EngHrs ?? 0.0;
                if (engBudget > 0.0 && engHours > engBudget)
                {
                    var pctOver = SafeDiv(engHours - engBudget, engBudget);
                    candidates.Add((0, pctOver, $"Engineering hours are {pctOver:P0} over budget."));
                }
                var draftBudget = p?.DraftBudget ?? 0.0;
                var draftHours = p?.DraftHrs ?? 0.0;
                if (draftBudget > 0.0 && draftHours > draftBudget)
                {
                    var pctOverDraft = SafeDiv(draftHours - draftBudget, draftBudget);
                    candidates.Add((0, pctOverDraft, $"Drafting hours are {pctOverDraft:P0} over budget."));
                }

                // D87 (Codex 20 Dec): the same test as the Overbilled badge (posted + pending), not posted only.
                if (p is { FeeBeforeOverage: > 0 } && Fee > (p.FeeBeforeOverage * p.Fx) + 0.5)
                {
                    // Finding 15: in dollars first; a small overage read "Billed 0% past the fixed fee".
                    var over = Fee - (p.FeeBeforeOverage * p.Fx);
                    var pctOver = SafeDiv(over, p.FeeBeforeOverage * p.Fx);
                    candidates.Add((0, pctOver, $"Billed {over:C0}{(pctOver >= 0.005 ? $" ({pctOver:P0})" : "")} past the fixed fee and hourly work; that is part of the total fee."));
                }

                if (hoursBudgeted > 0.0)
                {
                    // Row 10464 (fin-r2g): the fraction the Watch badge and the utilization 'At risk' rule use, not its own 10%.
                    var thresh = AnalyticsThresholds.WatchRemainingFraction * hoursBudgeted;
                    if (hoursRemaining >= 0.0 && hoursRemaining < thresh)
                    {
                        var pctRemain = SafeDiv(hoursRemaining, hoursBudgeted);
                        candidates.Add((2, 1.0 - pctRemain, $"Remaining hours are below {AnalyticsThresholds.WatchRemainingFraction * 100:0}% of budget ({pctRemain:P0} remaining)."));
                    }
                }

                if (backlogDollars < 0.0)
                {
                    candidates.Add((1, Math.Abs(backlogDollars), $"Backlog is negative ({backlogDollars:C0})."));
                }

                foreach (var c in candidates
                    .OrderBy(x => x.Severity)
                    .ThenByDescending(x => x.Magnitude)
                    .Take(3))
                {
                    RiskDrivers.Add(c.Text);
                }
            }
        }

        internal sealed class DisciplineRow
        {
            public string Discipline { get; set; } = "";
            public double Hours { get; set; }
            public double PercentOfTotal { get; set; }
            /// <summary>The hours this share is of: a dash when the job has none.</summary>
            public double AllHours { get; set; }
            public string PercentOfTotalText => PercentText.Share(PercentOfTotal, AllHours);
        }

        internal sealed class TeamMemberHoursRow
        {
            public string EmployeeName { get; set; } = "";
            public double TotalHours { get; set; }
            public double PercentOfProject { get; set; }
            /// <summary>The hours this share is of: a dash when there are none.</summary>
            public double AllHours { get; set; }
            public string PercentOfProjectText => PercentText.Share(PercentOfProject, AllHours);
        }
    }

    internal sealed class FeeBreakdownRow : System.ComponentModel.INotifyPropertyChanged
    {
        public string Wbs2 { get; init; } = "";
        public string Wbs3 { get; init; } = "";
        private readonly IReadOnlyList<string>? _wbs3Keys;
        /// <summary>R10a: every WBS3 whose hours are in <see cref="Hours"/> (a phase holds its own tasks' hours too), so the
        /// row opens on the same hours it shows.</summary>
        public IReadOnlyList<string> Wbs3Keys { get => _wbs3Keys ?? new[] { Wbs3 }; init => _wbs3Keys = value; }
        public string Name { get; init; } = "";
        public double Fee { get; init; }
        public double Revenue { get; init; }
        public double Hours { get; init; }
        public string DisplayAmount => Fee != 0 ? $"${Fee:#,##0}" : $"${Revenue:#,##0}";
        public string DisplayHours => Hours != 0 ? $"{Hours:N1} hrs" : "";
        /// <summary>The job had labour before 1 January 2019 (Kor.Operations.PMTools.HistoricalProjectRow.RateRule; waits for Ian's yes): its hours in Deltek are
        /// short, so no line of it shows dollars per hour: a dash, with the rule as the tooltip.</summary>
        public bool HoursIncomplete { get; set; }
        internal const string NoRate = "\u2014";
        public string? RateReason => HoursIncomplete ? Kor.Operations.PMTools.HistoricalProjectRow.RateRule : null;
        public string DisplayFeePerHour
        {
            get
            {
                var amount = Fee != 0 ? Fee : Revenue;
                return HoursIncomplete ? (Hours > 0 ? NoRate : "") : (amount > 0 && Hours > 0) ? $"${amount / Hours:N0}/hr" : "";
            }
        }

        public double FeePerHour
        {
            get
            {
                var amount = Fee != 0 ? Fee : Revenue;
                return !HoursIncomplete && amount > 0 && Hours > 0 ? amount / Hours : 0;
            }
        }

        /// <summary>D87 (Codex 20 Dec): the committed target fee per hour (Recalculate), not always the 185 default.</summary>
        public double TargetRate { get; init; } = AnalyticsThresholds.DefaultTargetBillingRate;
        public bool IsBelowTarget => FeePerHour > 0 && FeePerHour < TargetRate;
        public System.Windows.Media.Brush FeePerHourForeground => IsBelowTarget
            ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(220, 38, 38))   // red-600
            : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(107, 114, 128)); // gray-500
        public System.Windows.Media.Brush RowBackground => IsBelowTarget
            ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(254, 226, 226)) // red-100 #FEE2E2
            : System.Windows.Media.Brushes.Transparent;

        public Visibility HasHoursVisibility => Hours != 0 ? Visibility.Visible : Visibility.Hidden;
        public ObservableCollection<EmployeeHoursRow> EmployeeBreakdown { get; } = new();
        public bool IsDetailLoaded { get; set; }
        /// <summary>D89 (Codex 20 Dec): a read is running; a second click waits for it.</summary>
        public bool IsDetailLoading { get; set; }

        private Visibility _drillDownVisibility = Visibility.Collapsed;
        public Visibility DrillDownVisibility
        {
            get => _drillDownVisibility;
            set { _drillDownVisibility = value; PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(DrillDownVisibility))); }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    internal sealed class EmployeeHoursRow : System.ComponentModel.INotifyPropertyChanged
    {
        public string EmployeeCode { get; init; } = "";
        public string Employee { get; init; } = "";
        public string Category { get; init; } = "";
        public double Hours { get; init; }
        public DateTime? FirstEntry { get; init; }
        public DateTime? LastEntry { get; init; }
        public string DisplayHours => $"{Hours:N1} hrs";
        public string DisplayDetail
        {
            get
            {
                var parts = new System.Collections.Generic.List<string>();
                if (!string.IsNullOrEmpty(Category)) parts.Add(Category);
                if (FirstEntry.HasValue && LastEntry.HasValue)
                {
                    parts.Add(FirstEntry.Value == LastEntry.Value
                        ? FirstEntry.Value.ToString("MMM yyyy")
                        : $"{FirstEntry.Value:MMM yyyy} - {LastEntry.Value:MMM yyyy}");
                }
                return parts.Count > 0 ? string.Join("  |  ", parts) : "";
            }
        }

        public ObservableCollection<TimesheetMonthGroup> MonthGroups { get; } = new();
        public bool IsDetailLoaded { get; set; }
        /// <summary>D89 (Codex 20 Dec): a read is running; a second click waits for it.</summary>
        public bool IsDetailLoading { get; set; }

        private Visibility _drillDownVisibility = Visibility.Collapsed;
        public Visibility DrillDownVisibility
        {
            get => _drillDownVisibility;
            set { _drillDownVisibility = value; PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(DrillDownVisibility))); }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    internal sealed class TimesheetMonthGroup
    {
        public string MonthLabel { get; init; } = "";
        public double TotalHours { get; init; }
        public string DisplayTotal => $"{TotalHours:N1} hrs";
        public ObservableCollection<TimesheetDayEntry> Days { get; init; } = new();
    }

    internal sealed class TimesheetDayEntry
    {
        /// <summary>Null for a line Deltek holds without a date.</summary>
        public DateTime? Date { get; init; }
        public double Hours { get; init; }
        public double OvtHrs { get; init; }
        public string? Comment { get; init; }
        public string DisplayDay => Date?.ToString("dd") ?? "no date";
        public string DisplayHours => $"{Hours:N1}";
        public string Tooltip
        {
            get
            {
                var line = $"{Date?.ToString("ddd MMM dd, yyyy") ?? "No date"} — {Hours:N1} hrs";
                if (OvtHrs > 0) line += $" ({Hours - OvtHrs:N1} reg + {OvtHrs:N1} ovt)";
                if (!string.IsNullOrWhiteSpace(Comment)) line += $"\n{Comment}";
                return line;
            }
        }
        public System.Windows.Media.Brush Background => OvtHrs > 0
            ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(254, 243, 199))  // amber-100
            : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(243, 244, 246)); // gray-100
    }
}
