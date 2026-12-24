#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using Kor.Operations.Core;
using Kor.Operations.Financials;

namespace Kor.Operations.PMTools
{
    internal sealed partial class HistoricalAnalyticsViewModel : ObservableObject, Kor.Operations.Services.IAiContextProvider
    {
        private readonly List<HistoricalProjectRow> _allRows = new();
        private bool _isLoading;
        private string _errorMessage = "";

        // Filters
        private string _selectedStatus = "All";
        private static readonly HashSet<string> _excludedEmployeeIds = BuildExcludedEmployeeIds();
        private string _selectedPm = "All";
        private string _selectedHoursFilter = "Has Hours + Fee";
        private string _selectedYear = "All";
        private string _selectedDraftingMgr = "All";
        private string _selectedConstructionType = "All";
        private string _selectedProjectCategory = "All";
        private string _selectedDraftingType = "All";
        private string _searchText = "";

        // View mode
        private string _viewMode = "Projects";

        // Selection
        private HistoricalProjectRow? _selectedRow;

        // Summary stats
        private int _visibleCount;
        private double _totalFee;
        private double _totalEngHrs;
        private double _totalDraftHrs;
        private double _weightedEngPct;
        private double _weightedDraftPct;
        private double _medianFeePerHr;
        private double _meanFeePerHr;
        private double _p25FeePerHr;
        private double _p75FeePerHr;
        private double _empMedianFeePerHr;
        private double _empP25FeePerHr;
        private double _empP75FeePerHr;
        private double _totalAllHrs;
        private double _weightedBillablePct;
        private double _weightedOverheadRatio;
        private double _totalSubCost;
        private double _meanEngDelta;
        private double _meanDraftDelta;
        private double? _budgetAccuracyPct;
        private int _budgetAccuracySample;
        private double? _medianAbsError;
        private double _p25NetFeePerHr;
        private DateTime _loadedAt = DateTime.Now;
        private string _gradeSaveStatus = "";
        private double _totalArOutstanding;
        private double? _firmBillablePct;
        private FirmUtilizationStats? _firmUtilization;

        // Portfolio averages for detail card comparison
        private double _avgEngPct;
        private double _avgFeePerHr;
        private double _avgNetFeePerHr;
        private double _avgSubPct;
        private double _avgBillablePct;

        public BulkObservableCollection<HistoricalProjectRow> Rows { get; } = new();
        public BulkObservableCollection<PmPerformanceSummaryRow> PmSummaryRows { get; } = new();
        public BulkObservableCollection<FeeBandSummaryRow> FeeBandRows { get; } = new();
        public BulkObservableCollection<YearTrendRow> YearTrendRows { get; } = new();
        public BulkObservableCollection<ConstructionTypeSummaryRow> ConstructionTypeRows { get; } = new();
        public BulkObservableCollection<EmployeeSummaryRow> EmployeeSummaryRows { get; } = new();
        private List<EmployeeProjectHours> _employeeProjectHours = new();
        /// <summary>Performance Summary grades, built once per data load (they do not depend on the filters).</summary>
        private List<EmployeeSummaryRow>? _gradeCache;
        private List<EmployeeWeeklyHours> _employeeWeeklyHours = new();
        private App.Options.DeltekOdbcOptions? _opts;
        /// <summary>The graded people's view, named "Performance Summary" (Ian 19 Dec: "rename the dropdown to Performance
        /// Summary rather than Employee Summary"). One constant: the dropdown and every check below use it.</summary>
        public const string PerformanceSummaryView = "Performance Summary";

        /// <summary>Whether this user may see staff grades (security group StaffGrades; Ian 24 Dec 2026, #161023: a list of its
        /// own, holding today the three who have Financials). Without it there is no Performance Summary view, no grade is worked out or saved, and the PM and DM details leave out the
        /// jobs managed grade. The window passes the user's own answer.</summary>
        public bool CanSeeStaffGrades { get; }

        // Help's sentences on scores and on Performance Summary: said only to a user who has them.
        public string HelpPmScore => (CanSeeStaffGrades ? "The score ranks estimating on closed jobs only (a running job's unspent hours are not an error; no closed job with an estimate scores the neutral 50) and revenue on what is billed per production hour (a manager with nothing billed is not ranked and scores the neutral 50). " : "")
            + "Shows each PM's total fee managed, total fee per hour" + (CanSeeStaffGrades ? " (not scored)" : "") + ", eng/draft split, AR outstanding. "
            + "Jobs with no manager in Deltek are the last row, \"No manager named\": counted in the totals" + (CanSeeStaffGrades ? ", not graded." : ".");
        public string HelpDmScore => CanSeeStaffGrades ? "Drafting managers are scored on drafting hours against the drafting budget; project managers on engineering hours." : "";
        public string HelpFeePerHr => "Fee ÷ production hours (eng + draft). NOTE: In PM/DM Summary this uses the FULL project fee. "
            + (CanSeeStaffGrades ? "In Performance Summary it uses PROPORTIONAL fee (based on each person's share of hours). " : "") + "In the portfolio summary bar it's the MEDIAN across all projects.";

        public HistoricalAnalyticsViewModel(bool canSeeStaffGrades = true)
        {
            CanSeeStaffGrades = canSeeStaffGrades;
            ViewCards = canSeeStaffGrades ? AllViewCards : AllViewCards.Where(c => c.Name != PerformanceSummaryView).ToArray();
        }


        public ObservableCollection<string> StatusOptions { get; } = new() { "All", "Active", "Closed" };
        public ObservableCollection<string> HoursFilterOptions { get; } = new() { "All", "Has Hours", "Has Fee", DefaultHoursFilter, "Fee ≥ $25K", Fee25KHoursFilter };
        public ObservableCollection<string> PmOptions { get; } = new() { "All" };
        public ObservableCollection<string> DraftingMgrOptions { get; } = new() { "All" };
        public BulkObservableCollection<PmPerformanceSummaryRow> DmSummaryRows { get; } = new();
        public ObservableCollection<string> YearOptions { get; } = new() { "All" };
        public ObservableCollection<string> ConstructionTypeOptions { get; } = new() { "All" };
        public ObservableCollection<string> ProjectCategoryOptions { get; } = new() { "All" };
        public ObservableCollection<string> DraftingTypeOptions { get; } = new() { "All" };

        public bool IsLoading { get => _isLoading; set { SetField(ref _isLoading, value); OnPropertyChanged(nameof(IsNotLoading)); } }
        public bool IsNotLoading => !_isLoading;
        public string ErrorMessage { get => _errorMessage; set { if (SetField(ref _errorMessage, value)) OnPropertyChanged(nameof(DataStateMessage)); } }

        // Round 1, 27: no figure (no $0, no 0%) before the data is in, nor after a load that failed; the line says which.
        private bool _hasLoaded;
        public System.Windows.Visibility FiguresVisibility => _hasLoaded ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        public System.Windows.Visibility DataStateVisibility => _hasLoaded ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
        public string DataStateMessage => _hasLoaded ? ""
            : _errorMessage.Length > 0 ? $"The figures could not be read from Deltek, so none are shown: {_errorMessage} Close and reopen this window to try again."
            : "Loading the figures from Deltek...";

        public string SelectedStatus
        {
            get => _selectedStatus;
            set { if (SetField(ref _selectedStatus, value)) ApplyFilter(); }
        }

        public string SelectedPm
        {
            get => _selectedPm;
            set { if (SetField(ref _selectedPm, value)) ApplyFilter(); }
        }

        public string SelectedHoursFilter
        {
            get => _selectedHoursFilter;
            set { if (SetField(ref _selectedHoursFilter, value)) ApplyFilter(); }
        }

        public string SelectedYear
        {
            get => _selectedYear;
            set { if (SetField(ref _selectedYear, value)) ApplyFilter(); }
        }

        public string SelectedDraftingMgr
        {
            get => _selectedDraftingMgr;
            set { if (SetField(ref _selectedDraftingMgr, value)) ApplyFilter(); }
        }

        public string SelectedConstructionType
        {
            get => _selectedConstructionType;
            set { if (SetField(ref _selectedConstructionType, value)) ApplyFilter(); }
        }

        public string SelectedProjectCategory
        {
            get => _selectedProjectCategory;
            set { if (SetField(ref _selectedProjectCategory, value)) ApplyFilter(); }
        }

        public string SelectedDraftingType
        {
            get => _selectedDraftingType;
            set { if (SetField(ref _selectedDraftingType, value)) ApplyFilter(); }
        }

        public string SearchText
        {
            get => _searchText;
            set { if (SetField(ref _searchText, value)) ApplyFilter(); }
        }

        public string ViewMode
        {
            get => _viewMode;
            set { if (!CanSeeStaffGrades && value == PerformanceSummaryView) return; if (SetField(ref _viewMode, value)) { OnPropertyChanged(nameof(IsProjectView)); OnPropertyChanged(nameof(IsPmSummaryView)); OnPropertyChanged(nameof(IsDmSummaryView)); OnPropertyChanged(nameof(IsPerformanceSummaryView)); OnPropertyChanged(nameof(ShowProjectFilters)); OnPropertyChanged(nameof(EmptyDetailText)); OnPropertyChanged(nameof(HasSelectedEmployee)); OnPropertyChanged(nameof(IsFeeBandView)); OnPropertyChanged(nameof(IsConstructionTypeView)); OnPropertyChanged(nameof(IsYoYTrendView)); OnPropertyChanged(nameof(FilterCountText)); OnPropertyChanged(nameof(MedianFeePerHr)); OnPropertyChanged(nameof(FeePerHrComparisonRate)); OnPropertyChanged(nameof(FeePerHrComparisonShown)); OnPropertyChanged(nameof(FeePerHrComparisonTooltip)); OnPropertyChanged(nameof(P25FeePerHr)); OnPropertyChanged(nameof(P75FeePerHr)); OnPropertyChanged(nameof(KpiCountLabel)); OnPropertyChanged(nameof(KpiCount)); OnPropertyChanged(nameof(KpiCountUnit)); } }
        }

        public bool IsProjectView => _viewMode == "Projects";
        public bool IsPmSummaryView => _viewMode == "PM Summary";
        public bool IsDmSummaryView => _viewMode == "DM Summary";
        public bool IsPerformanceSummaryView => _viewMode == PerformanceSummaryView;

        // The Performance Summary "How to read the grades" box (Ian 19 Dec: "state what 'typical' means!!! nip questions in the
        // bud"). Built from the grading constants so the box cannot drift from the rule (review 5739).
        public string GradeLegendTypical =>
            $"= the middle figure (median) on each measure among the graded engineers (or drafters). Typical scores {PerformanceScoring.TypicalScore:0}.";
        public string GradeLegendMeasuresHead => "Two measures:";
        public string GradeLegendMeasures =>
            $"utilization (billable % of available hours, leave and office closures taken out, BD and marketing hours counted at {EmployeePerformanceService.BdCreditWeight.ToString("0%", System.Globalization.CultureInfo.InvariantCulture)} of a project hour; the A&E industry's standard productivity measure, as in Deltek's Clarity A&E study) " +
            "and fee earned per hour against jobs of the same fee size, with each person's own share separated from their teammates' by ridge regression " +
            "(\"adjusted plus-minus\", an established statistical method for crediting individuals on shared work). " +
            $"Score = {PerformanceScoring.TypicalScore:0} + {PerformanceScoring.BillableWeight * PerformanceScoring.Spread:0.0} × (% above or below typical on utilization) + " +
            $"{PerformanceScoring.EfficiencyWeight * PerformanceScoring.Spread:0.0} × (% above or below typical on fee per hour). {EmployeePerformanceService.PeriodRule}";
        // Ian 20 Dec: "make this idiot proof". The grades use every job, so on Performance Summary the project filters,
        // quick picks and project totals are hidden (they changed nothing there), and three plain lines say how to read it;
        // the method above (GradeLegendTypical / GradeLegendMeasures) moves to the Help window.
        public bool ShowProjectFilters => !IsPerformanceSummaryView;
        public string GradePlainTypical =>
            $"{PerformanceScoring.TypicalScore:0} = typical for the person's role (engineering or drafting). Above {PerformanceScoring.TypicalScore:0} is better than typical; below has room to improve.";
        public string GradePlainMeasures =>
            $"Two things count: how much of the person's available time is billable ({Pct(PerformanceScoring.BillableWeight)} of the score), " +
            // P13 (round 1 finding 13, left over): the second measure is the person's ESTIMATED effect (ContributionModel), not what their jobs earn.
            $"and the value of their work, their estimated effect on what their jobs bill per hour for their size, with teammates accounted for ({Pct(PerformanceScoring.EfficiencyWeight)}). {EmployeePerformanceService.PeriodRule}";
        /// <summary>"40%" in every culture, as GradeLegendMeasures writes BdCreditWeight (review 5793).</summary>
        internal static string Pct(double share) => share.ToString("0%", System.Globalization.CultureInfo.InvariantCulture);
        private static string Inv(double v) => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

        internal static string SplitText(double engPct, double draftPct) => HistoricalProjectRow.Split(engPct, draftPct);

        /// <summary>D39 (Codex 20 Dec): the score's arithmetic with its real inputs (one decimal), the unrounded result
        /// (PerformanceScoring.UnclampedFromParts, the rule itself) and the grade score it rounds and holds to.</summary>
        internal static string ScoreEquation(double billablePart, double valuePart)
        {
            var raw = PerformanceScoring.UnclampedFromParts(billablePart, valuePart);
            // D39 (third review, 23 Dec): near a half, one decimal can print the same sum for two scores; more decimals show which way it rounds.
            var nearHalf = Math.Abs(raw - Math.Floor(raw) - 0.5) <= 0.05;
            string Part(double v) => nearHalf ? v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : Inv(v);
            var result = nearHalf ? raw.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) : Inv(raw);
            return $"{PerformanceScoring.TypicalScore:0} + {Inv(PerformanceScoring.BillableWeight * PerformanceScoring.Spread)}×({Part(billablePart)}−100) + " +
               $"{Inv(PerformanceScoring.EfficiencyWeight * PerformanceScoring.Spread)}×({Part(valuePart)}−100) = {result}" +
               $" → {PerformanceScoring.ScoreFromParts(billablePart, valuePart):0}";
        }
        public string EmptyDetailText => IsPerformanceSummaryView
            ? "← Click a person's name in the list to see their grade explained and the actions to improve it."
            : "Click a row in the list to view details here.";
        public string GradePlainNext => "Click a name to see why, and what to do to improve. The full method is under Help (top right).";
        public string GradesUseEveryJobText =>
            $"Grades use every job: billable time from the last {EmployeePerformanceService.ReviewWindowMonths} months, the value of work from the jobs since 2020. So the project filters don't apply here. Pick another view above to filter projects.";
        public bool IsFeeBandView => _viewMode == "Fee Bands";
        public bool IsConstructionTypeView => _viewMode == "Construction Type";
        public bool IsYoYTrendView => _viewMode == "YoY Trend";

        public string KpiCountLabel => _viewMode switch
        {
            PerformanceSummaryView => "EMPLOYEES SHOWN",
            "PM Summary" => "PMs SHOWN",
            "DM Summary" => "DMs SHOWN",
            _ => "PROJECTS SHOWN"
        };

        public int KpiCount => _viewMode switch
        {
            PerformanceSummaryView => EmployeeSummaryRows.Count,
            "PM Summary" => PmSummaryRows.Count(r => r.IsNamed),
            "DM Summary" => DmSummaryRows.Count(r => r.IsNamed),
            _ => VisibleCount
        };

        public string KpiCountUnit => _viewMode switch
        {
            PerformanceSummaryView => "employees ·",
            "PM Summary" => "PMs" + NoManagerRowText(PmSummaryRows) + " ·",
            "DM Summary" => "DMs" + NoManagerRowText(DmSummaryRows) + " ·",
            _ => "projects ·"
        };

        /// <summary>Row 10707, fault 19: the count is of people, and the table has one row more, the jobs with no manager in Deltek
        /// (PmPerformanceSummaryRow.NoManager). It read "16 PMs" over 17 rows; the row is now said beside the count.</summary>
        private static string NoManagerRowText(IEnumerable<PmPerformanceSummaryRow> rows)
            => rows.Any(r => !r.IsNamed) ? ", and 1 row for jobs with no manager named" : "";

        public HistoricalProjectRow? SelectedRow
        {
            get => _selectedRow;
            set
            {
                if (!SetField(ref _selectedRow, value)) return;
                OnPropertyChanged(nameof(HasSelection));
                RecomputeSimilarProjects();
            }
        }

        public bool HasSelection => _selectedRow != null;

        // Summary detail — generic key-value pairs for non-project views
        private string _detailTitle = "";
        private string _detailSubtitle = "";
        public string DetailTitle { get => _detailTitle; set => SetField(ref _detailTitle, value); }
        public string DetailSubtitle { get => _detailSubtitle; set => SetField(ref _detailSubtitle, value); }
        public BulkObservableCollection<DetailMetric> DetailMetrics { get; } = new();

        // Similar projects — peer matching
        public BulkObservableCollection<HistoricalProjectRow> SimilarProjects { get; } = new();
        private int _peerCount;
        // Row 10574, item 5: null when no similar job was found (a dash on screen; it read 0 h and $0 on 1,207 jobs).
        private double? _peerMedianEngHrs;
        private double? _peerMedianDraftHrs;
        private double? _peerMedianTotalHrs;
        private double? _peerMedianFeePerHr;
        public int PeerCount { get => _peerCount; private set => SetField(ref _peerCount, value); }
        public double? PeerMedianEngHrs { get => _peerMedianEngHrs; private set => SetField(ref _peerMedianEngHrs, value); }
        public double? PeerMedianDraftHrs { get => _peerMedianDraftHrs; private set => SetField(ref _peerMedianDraftHrs, value); }
        public double? PeerMedianTotalHrs { get => _peerMedianTotalHrs; private set => SetField(ref _peerMedianTotalHrs, value); }
        public double? PeerMedianFeePerHr { get => _peerMedianFeePerHr; private set => SetField(ref _peerMedianFeePerHr, value); }

        // Summary stats
        public int VisibleCount { get => _visibleCount; private set { if (SetField(ref _visibleCount, value)) OnPropertyChanged(nameof(KpiCount)); } }
        public double TotalFee { get => _totalFee; private set => SetField(ref _totalFee, value); }
        public double TotalEngHrs { get => _totalEngHrs; private set => SetField(ref _totalEngHrs, value); }
        public double TotalDraftHrs { get => _totalDraftHrs; private set => SetField(ref _totalDraftHrs, value); }
        public double WeightedEngPct { get => _weightedEngPct; private set => SetField(ref _weightedEngPct, value); }
        public double WeightedDraftPct { get => _weightedDraftPct; private set => SetField(ref _weightedDraftPct, value); }
        public double MedianFeePerHr
        {
            get => IsPerformanceSummaryView ? _empMedianFeePerHr : _medianFeePerHr;
            private set
            {
                if (SetField(ref _medianFeePerHr, value))
                {
                    OnPropertyChanged(nameof(FeePerHrComparisonRate)); OnPropertyChanged(nameof(FeePerHrComparisonShown));
                    OnPropertyChanged(nameof(FeePerHrComparisonTooltip));
                }
            }
        }
        public double MeanFeePerHr { get => _meanFeePerHr; private set => SetField(ref _meanFeePerHr, value); }
        public double P25FeePerHr { get => IsPerformanceSummaryView ? _empP25FeePerHr : _p25FeePerHr; private set => SetField(ref _p25FeePerHr, value); }
        /// <summary>The low quarter of NET fee per hour (after supplier costs) over the same jobs: what a red row is below.
        /// It used to be compared with the gross figure, so too many rows were red.</summary>
        public double P25NetFeePerHr { get => _p25NetFeePerHr; private set => SetField(ref _p25NetFeePerHr, value); }
        private bool _hasNetRateSample;
        /// <summary>3-11a (third review, 23 Dec): whether any job shown had a net rate to take <see cref="P25NetFeePerHr"/> from; it may be zero or less.</summary>
        public bool HasNetRateSample { get => _hasNetRateSample; private set => SetField(ref _hasNetRateSample, value); }
        private (int Eng, int Sub) _shareSamples;
        /// <summary>3-14: the "vs" figures beside a job's own: null (nothing shown) when no job shown gives one. They read "vs 0%" and "vs $0".</summary>
        public double? AvgSubPctShown => _shareSamples.Sub > 0 ? AvgSubPct : null;
        public double? AvgEngPctShown => _shareSamples.Eng > 0 ? AvgEngPct : null;
        public double? AvgNetFeePerHrShown => HasNetRateSample ? AvgNetFeePerHr : null;
        public double? FeePerHrComparisonShown => FeePerHrComparisonRate > 0 ? FeePerHrComparisonRate : null;
        public double P75FeePerHr { get => IsPerformanceSummaryView ? _empP75FeePerHr : _p75FeePerHr; private set => SetField(ref _p75FeePerHr, value); }
        public double TotalAllHrs { get => _totalAllHrs; private set => SetField(ref _totalAllHrs, value); }
        public double WeightedBillablePct { get => _weightedBillablePct; private set => SetField(ref _weightedBillablePct, value); }
        public double WeightedOverheadRatio { get => _weightedOverheadRatio; private set => SetField(ref _weightedOverheadRatio, value); }
        public double TotalSubCost { get => _totalSubCost; private set => SetField(ref _totalSubCost, value); }
        public double MeanEngDelta { get => _meanEngDelta; private set => SetField(ref _meanEngDelta, value); }
        public double MeanDraftDelta { get => _meanDraftDelta; private set => SetField(ref _meanDraftDelta, value); }
        /// <summary>D24 (Codex 20 Dec): share of closed comparable jobs whose actual hours were 50%-150% of the estimate;
        /// null when there is no comparable job (it used to show 0%).</summary>
        public double? BudgetAccuracyPct { get => _budgetAccuracyPct; private set => SetField(ref _budgetAccuracyPct, value); }
        /// <summary>D24: how many closed jobs the accuracy is measured on.</summary>
        public int BudgetAccuracySample { get => _budgetAccuracySample; private set => SetField(ref _budgetAccuracySample, value); }
        /// <summary>The median |actual - estimate| as a share of the estimate; null when there is no job to measure.</summary>
        public double? MedianAbsError { get => _medianAbsError; private set => SetField(ref _medianAbsError, value); }
        public string TypicalErrorText => MedianAbsError is double e
            ? $"Typical error: ±{e:P0} of estimate, {BudgetAccuracySample:N0} job{(BudgetAccuracySample == 1 ? "" : "s")}"
            : "No closed job here to measure";
        /// <summary>The engineering / drafting split of the jobs shown; a dash with no production hours.</summary>
        public string ShownSplitText => SplitText(WeightedEngPct, WeightedDraftPct);
        /// <summary>When the data on screen was read from Deltek (the review sheet's "to" date).</summary>
        public DateTime LoadedAt => _loadedAt;
        /// <summary>Set when this quarter's grades could not be saved (Compensation reads the saved ones); empty otherwise.</summary>
        public string GradeSaveStatus { get => _gradeSaveStatus; private set => SetField(ref _gradeSaveStatus, value); }
        public double TotalArOutstanding { get => _totalArOutstanding; private set => SetField(ref _totalArOutstanding, value); }
        public double? FirmBillablePct { get => _firmBillablePct; private set => SetField(ref _firmBillablePct, value); }

        // Portfolio averages (for detail card "vs portfolio" comparisons)
        public double AvgEngPct { get => _avgEngPct; private set => SetField(ref _avgEngPct, value); }
        public double AvgFeePerHr { get => _avgFeePerHr; private set => SetField(ref _avgFeePerHr, value); }
        public double AvgNetFeePerHr { get => _avgNetFeePerHr; private set => SetField(ref _avgNetFeePerHr, value); }
        private int _feePerHrSample;
        /// <summary>D25 (Codex 20 Dec): how many shown jobs (50+ production hours, a fee) the fee-per-hour figures are
        /// the median and percentiles of, so "Every job" says what it left out.</summary>
        public int FeePerHrSample { get => _feePerHrSample; private set => SetField(ref _feePerHrSample, value); }
        private int _unratedCount;
        /// <summary>How many of the jobs shown have no dollars per hour (HistoricalProjectRow.RateRule).</summary>
        public int UnratedCount { get => _unratedCount; private set { if (SetField(ref _unratedCount, value)) { OnPropertyChanged(nameof(UnratedText)); OnPropertyChanged(nameof(RateNote)); } } }
        public string UnratedText => $" · {UnratedCount:N0} left out (labour before 2019)";
        public string RateNote => HistoricalProjectRow.RateNote(UnratedCount, VisibleCount);
        public double AvgSubPct { get => _avgSubPct; private set => SetField(ref _avgSubPct, value); }
        public double AvgBillablePct { get => _avgBillablePct; private set => SetField(ref _avgBillablePct, value); }
        public double FeePerHrComparisonRate => MedianFeePerHr;
        /// <summary>A3: the rule, and how many of this manager's jobs it leaves out of the rates.</summary>
        internal static string UnratedNote(PmPerformanceSummaryRow row)
            => HistoricalProjectRow.HoursIncompleteRule + (row.UnratedJobs > 0 ? $" Left out here: {row.UnratedJobs:N0} of {row.ProjectCount:N0} jobs." : " None of these jobs is left out.");

        /// <summary>Row 10574, item 7: the two billing speed figures count from the opening month, so a job with no opening
        /// date in Deltek is in neither (1,010 of the 2,239 jobs shown on 22 Dec 2026); the figure says how many of these.</summary>
        internal static string UndatedNote(PmPerformanceSummaryRow row)
            => row.UndatedJobs > 0
                ? $" {row.UndatedJobs:N0} of these {row.ProjectCount:N0} jobs {(row.UndatedJobs == 1 ? "has" : "have")} no opening date in Deltek and {(row.UndatedJobs == 1 ? "is" : "are")} left out of this figure."
                : " Each of these jobs has an opening date in Deltek.";

        /// <summary>3-22 (third review, 23 Dec): what a manager's figure says when there is nothing to work it out from.</summary>
        private const string NoRateText = "— (no job with a rate)";
        /// <summary>3-21: what the delivery part is over. 50 is what no estimate gives, and also what 1 job in 2 gives.</summary>
        internal static string DeliveryCount(PmPerformanceSummaryRow row) => row.DeliveryJobs > 0
            ? $"Here {row.DeliveryJobsWithin:N0} of the {row.DeliveryJobs:N0} jobs with an estimate {(row.DeliveryJobsWithin == 1 ? "is" : "are")} within it."
            : "None of these jobs has an estimate, so this part is not measured and counts as 50.";

        /// <summary>Row 10574, item 8: whose client a manager's client counts go by, and that the Clients screen goes by another.</summary>
        internal const string ClientCountRule = " A job's client here is the client on Deltek's project record; the Clients screen goes by the party last invoiced, so the two can count a job under different clients.";

        public string FeePerHrComparisonTooltip => HistoricalAnalyticsTooltipText.FeePerHourComparison(FeePerHrComparisonRate);

        public int LoadedCount => _allRows.Count;
        internal IReadOnlyList<HistoricalProjectRow> AllRows => _allRows;
        internal IReadOnlyList<EmployeeProjectHours> EmployeeProjectHoursList => _employeeProjectHours;

        public void SetPmSummaryDetail(PmPerformanceSummaryRow? row, string role = "PM")
        {
            if (row == null) { DetailMetrics.ReplaceAll(Array.Empty<DetailMetric>()); DetailTitle = ""; DetailSubtitle = ""; return; }
            DetailTitle = row.Pm;
            DetailSubtitle = role;
            // D22 (row 10464, fin-r2g): what the row was scored on is the row's (PmPerformanceService.BuildBy sets it once),
            // not re-decided here from the role label.
            var isDrafting = row.ScoredOnDrafting;
            var measureHours = isDrafting ? "drafting" : "eng";
            // D22 round 2 (row 10464, fin-r2g): Estimation Accuracy ranks the mean ABSOLUTE per-job error (fin-r2e); the
            // detail shows that figure and its job count beside the signed delta it ranks against, so +50 / -50 on two
            // jobs no longer reads as 0.
            const string noEstimate = "— (no estimated job)";
            var engDelta = new DetailMetric("Avg Eng Delta", row.EstimatedEngJobs > 0 ? row.AvgEngDelta.ToString("N0") + " hrs" : noEstimate, "Avg estimated − actual eng hours. Closed jobs only. Positive = overestimate.");
            var draftDelta = new DetailMetric("Avg Draft Delta", row.EstimatedDraftJobs > 0 ? row.AvgDraftDelta.ToString("N0") + " hrs" : noEstimate, "Avg estimated − actual draft hours, over the closed jobs with a drafting estimate and drafting hours");
            // P7 (round 2): Estimation Accuracy ranks the error as a percent of the hours estimated; the hours stay beside it.
            var (rankedError, rankedJobs) = row.RankedEstimationError;
            var meanAbsHours = isDrafting ? row.MeanAbsDraftError : row.MeanAbsEngError;
            var error = new DetailMetric(
                isDrafting ? "Draft Estimate Error" : "Eng Estimate Error",
                rankedJobs > 0 ? $"{rankedError.ToString("0%", System.Globalization.CultureInfo.InvariantCulture)} of the hours estimated ({meanAbsHours:N0} hrs a job over {rankedJobs} job{(rankedJobs == 1 ? "" : "s")})" : noEstimate,
                $"Total |estimated − actual| {measureHours} hours ÷ total estimated {measureHours} hours, over the CLOSED jobs with a {measureHours} estimate: what Estimation Accuracy ranks (lower is better). A percent, so a manager of large jobs is not ranked lower for their size. An over- and an under-estimate add up here; in the signed delta they cancel." + " " + HistoricalProjectRow.HoursIncompleteRule);
            var budgetAccuracy = isDrafting ? new[] { engDelta, draftDelta, error } : new[] { engDelta, error, draftDelta };
            DetailMetrics.ReplaceAll(new[]
            {
                DetailMetric.Header("PORTFOLIO", "#2563EB"),
                new DetailMetric("Projects", row.ProjectCount.ToString(), "Number of projects managed"),
                new DetailMetric("Total Fee", row.TotalFee.ToString("$#,##0"), "Sum of all project fees"),
                // D20 (Codex 20 Dec): the same figure as the grid's Billed column (invoices issued but not yet posted included).
                new DetailMetric("% Billed", Kor.Operations.Financials.PercentText.Share(row.WeightedPctBilledWithUnposted, row.TotalFee), "How much of the total fee has been invoiced, including invoices issued but not yet posted to Deltek (the grid's Billed column)"),

                DetailMetric.Header("HOURS", "#16A34A"),
                new DetailMetric("Engineering Hours", row.TotalEngHrs.ToString("N0"), "Total engineering + checking hours"),
                new DetailMetric("Drafting Hours", row.TotalDraftHrs.ToString("N0"), "Total drafting hours"),
                new DetailMetric("Eng / Draft Split", SplitText(row.EngPct, row.DraftPct), "Production time split"),
                new DetailMetric("Fee Per Hour", row.HasRate ? row.AvgFeePerHr.ToString("$#,##0") : NoRateText, "Full project fee ÷ production hours. Not split by who did the work. Shown, not scored. " + UnratedNote(row)),
                new DetailMetric("Billed Per Hour", row.HasRate ? row.BilledPerHr.ToString("$#,##0") : NoRateText, "Invoices to date ÷ production hours: what Revenue Efficiency ranks. " + UnratedNote(row)),

                DetailMetric.Header("BILLING VELOCITY", "#0891B2"),
                // P5 (round 2): the figure is every invoice (RevenueTimeline = BillingSql.BilledPerPeriodAndWbs1); the tips said "posted" only.
                new DetailMetric("Avg Months to First Bill", row.AvgMonthsToFirstBill is double months ? $"{months:N1} mo" : "—", "Average months from the month a project opened to the month of its first invoice in or after that month, over the jobs that have one. An invoice dated before the opening month is not counted, so the figure is never below 0. Every other invoice counts, whether or not Deltek has posted its month; the month taken is the first month in which its invoices less its credits are above zero." + UndatedNote(row)),
                new DetailMetric("% Billed Within 6 Months", row.HasDatedFee ? row.PctBilledWithin6Months.ToString("P0") : "— (no job with a fee and an opening date)", "Share of the total fee invoiced in the opening month and the five after it. Every invoice counts, whether or not Deltek has posted its month (the same basis as % Billed above)." + UndatedNote(row)),

                DetailMetric.Header("SUPPLIER COSTS & AR", "#EA580C"),
                new DetailMetric("Supplier %", Kor.Operations.Financials.PercentText.Share(row.SubPctOfFee, row.TotalFee), SupplierShareTip),
                new DetailMetric("Internal Fee/Hr", row.HasRate ? row.InternalFeePerHr.ToString("$#,##0") : NoRateText, "Fee minus supplier costs ÷ production hours. " + UnratedNote(row) + " " + Kor.Operations.Financials.FinancialCaveats.AssumeSupplierCostShort),
                new DetailMetric("Supplier Costs", row.TotalSubCost.ToString("$#,##0"), "Supplier invoices and staff expense claims on the jobs. " + Kor.Operations.Financials.FinancialCaveats.AssumeSupplierCostShort),
                new DetailMetric("AR Outstanding", row.TotalArOutstanding.ToString("$#,##0"), ArTip),
                new DetailMetric("AR 90+ Days", row.TotalAr90Plus.ToString("$#,##0"), "This manager's client jobs: open invoices more than 90 days old. Days are counted from the invoice's due date, or from its invoice date when it has no due date. " + Kor.Operations.Financials.FinancialCaveats.AssumeLedgerOnlyShort),
            }.Concat(row.TotalArUndated == 0 ? Array.Empty<DetailMetric>() : new[]
            {
                // 3-18 (third review, 23 Dec): it was in AR Outstanding and in no age, and nothing said so.
                new DetailMetric("AR With No Date", row.TotalArUndated.ToString("$#,##0;-$#,##0"), "The part of AR Outstanding on open invoices with neither a due date nor an invoice date in Deltek: their age is not known, so they are in no age bucket."),
            }).Concat(new[]
            {
                DetailMetric.Header("CLIENT RETENTION", "#059669"),
                new DetailMetric("Unique Clients", row.UniqueClients.ToString(), "Distinct clients across all projects." + ClientCountRule),
                new DetailMetric("Repeat Clients", row.RepeatClients.ToString(), "Clients with 2+ projects." + ClientCountRule),
                new DetailMetric("Repeat Rate", row.HasClients ? row.RepeatRate.ToString("P0") : "— (no client on these jobs)", "% of clients who came back: repeat clients ÷ unique clients." + ClientCountRule),

                DetailMetric.Header("BUDGET ACCURACY", "#7C3AED"),
            }).Concat(budgetAccuracy).Concat(!CanSeeStaffGrades ? Array.Empty<DetailMetric>() : !row.IsNamed ? new[]
            {
                // Round 1, 24: nobody to grade; the line is there so that the managers add up to the jobs shown.
                DetailMetric.Header("JOBS MANAGED GRADE: not graded", row.PerformanceColor),
                new DetailMetric("Why", "No manager named", "These jobs have no " + (isDrafting ? "drafting manager" : "project manager") + " in Deltek. They are in the totals and in no one's grade, rank or median."),
            } : new[]
            {
                DetailMetric.Header($"JOBS MANAGED GRADE: {row.PerformanceGrade}", row.PerformanceColor),
                // P8 (round 2): two grades per manager, named apart, and what this one rests on.
                DetailMetric.Explanation(Kor.Operations.Financials.FinancialCaveats.TwoGrades + " " + Kor.Operations.Financials.FinancialCaveats.JobsManagedBasis, "#FEF9C3", "This is the jobs managed grade, not the own work grade."),
                // D22 (Ian 21 Dec, #157839): drafting managers are scored on drafting hours, project managers on engineering.
                new DetailMetric("Delivery Health", $"{row.DeliveryHealthScore:N0}/100", $"% of the jobs with a {measureHours} estimate whose {measureHours} hrs are within it ({measureHours} hrs ≤ estimated × {AnalyticsThresholds.OverBudgetFactor}). " + DeliveryHealthRunningJobs + $" A job with no {measureHours} estimate is left out; a job with no hours yet counts as within it. {DeliveryCount(row)} Weight: 30%." + " " + HistoricalProjectRow.HoursIncompleteRule),
                new DetailMetric("Estimation Accuracy", $"{row.EstimationAccuracyScore:N0}/100", $"Percentile rank on the {error.Label} (total absolute error ÷ total estimated hours) — lower error = higher score, 0 the best; equal values share the middle rank; closed jobs only, with an estimate and hours ({rankedJobs:N0} here); with none it is not ranked and counts as 50. Weight: 30%." + " " + Kor.Operations.Financials.FinancialCaveats.NotActiveCountsAsClosed + " " + HistoricalProjectRow.HoursIncompleteRule),
                new DetailMetric("Revenue Efficiency", $"{row.RevenueEfficiencyScore:N0}/100", "Billed Per Hour (invoices ÷ production hours) percentile rank vs peers; equal values share the middle rank. " + UnratedNote(row) + " Weight: 20%."),
                // D23 (Codex 20 Dec): no open debit is said, not shown as a perfect 100.
                new DetailMetric("AR Management", row.HasArExposure ? $"{row.ArManagementScore:N0}/100" : "100/100 (no open AR)",
                    "% of open AR (money owed) NOT more than 90 days old, counted from the due date where there is one, else the invoice date; a credit does not offset an old debt. " +
                    (row.OpenArUndated > 0 ? $"{row.OpenArUndated:$#,##0} of it has no date in Deltek and is not counted as old. " : "") +
                    "With no open AR there is nothing to collect and the part scores 100. Weight: 20%. " + Kor.Operations.Financials.FinancialCaveats.AssumeLedgerOnlyShort),
            }));
        }

        // "Why you can trust this grade" and the per-person review sheet (Ian 20 Dec, #157092).
        public string GradeTrustHeading => GradeTrust.Heading;
        public IReadOnlyList<string> GradeTrustShortPoints => GradeTrust.ShortPoints;
        public IReadOnlyList<string> GradeTrustPoints => GradeTrust.Points;
        public string GradeTrustMeasuredOn => GradeTrust.MeasuredOn;
        private EmployeeSummaryRow? _selectedEmployee;
        /// <summary>The person whose details are open on Performance Summary (the review sheet is theirs).</summary>
        public EmployeeSummaryRow? SelectedEmployee
        {
            get => _selectedEmployee;
            private set { if (SetField(ref _selectedEmployee, value)) OnPropertyChanged(nameof(HasSelectedEmployee)); }
        }
        public bool HasSelectedEmployee => _selectedEmployee is not null && IsPerformanceSummaryView;
        /// <summary>No person open (a view change): the review-sheet button hides.</summary>
        public void ClearSelectedEmployee() => SelectedEmployee = null;

        /// <summary>D36: the detail line that stands in for the saved-quarter trend when it cannot be read.</summary>
        /// <summary>Row 10574 (22 Dec 2026): the Delivery Health tooltip read "budgeted projects not over budget" and did not say
        /// that jobs still running are counted (253 of the 958 scored jobs were running, 200 of them counted healthy). The words
        /// say what PmPerformanceService counts; the rule itself is Ian's call and is unchanged.</summary>
        internal const string DeliveryHealthRunningJobs =
            "Jobs still running count beside the closed ones: a running job counts as within its estimate while its hours so far are, though it may yet go over.";

        /// <summary>Row 10707, item 3: the Cost heading's tooltip. The words are what they were in the XAML; the last sentence is
        /// the overhead rate's mark, which the Cost cells and the column beside it carry too.</summary>
        public const string CostColumnTip =
            "What the job has cost: labour at cost (timesheets, and labour posted before they begin in 2019), supplier costs, and overhead at the firm's rate on that labour. CAD. Billed less this is the margin. " + Kor.Operations.Financials.FinancialCaveats.AssumeOverheadRateShort;

        /// <summary>Row 10572, item 2: the Margin column's tooltip. The words are what they were; the last sentence says the
        /// overhead in it rests on a rate accounting has not confirmed (the Cost cell beside it says the same).</summary>
        public const string MarginColumnTip =
            "Every invoice to date less labour, supplier costs and overhead: the Overview's Profit, by the same rule (the Overview's Margin is this as a percent of what was billed). CAD. A loss displays in red. " + Kor.Operations.Financials.FinancialCaveats.AssumeOverheadRateShort;

        // 3-35, 3-37 (third review, 23 Dec): the two tips that a manager, a band, a type and a year share, with what each rests on.
        internal const string SupplierShareTip = "Supplier costs as a share of the fee. " + Kor.Operations.Financials.FinancialCaveats.AssumeSupplierCostShort;
        internal const string ArTip = "Total unpaid invoices on these client jobs. " + Kor.Operations.Financials.FinancialCaveats.AssumeLedgerOnlyShort;
        /// <summary>3-15: the fee is the whole fee, so the figure is not what the firm has earned.</summary>
        internal const string NetRateTip = "Total fee, billed or not yet, less supplier costs, per production hour to date. ";

        internal const string SavedQuartersLabel = "Saved quarterly grades";

        /// <summary>
        /// The saved-quarter lines of a person's details, from the rows read for them. D35 (third review, 23 Dec): only a row
        /// saved under the current rule's number (EmployeePerformanceService.GradeRuleVersion) is a quarter of today's rule.
        /// A row with no number, or another, is left out, however well its score happens to fit today's formula: it used to
        /// be kept when it fitted within half a point, which showed a change of method as a trend. With fewer than two such
        /// quarters the line says the data is being collected.
        /// </summary>
        internal static List<DetailMetric> SavedQuarterMetrics(IReadOnlyList<EmployeeScoreSnapshot> saved)
        {
            var trendMetrics = new List<DetailMetric>();
            var snapshots = saved
                .Where(s => s.IsCurrentRule)
                .OrderBy(s => s.SnapshotDate).ToList();
            if (snapshots.Count >= 2)
            {
                var newest = snapshots[snapshots.Count - 1];
                var oldest = snapshots[0];
                var delta = newest.ProductivityScore - oldest.ProductivityScore;
                var arrow = delta > 3 ? "↑ Improving" : delta < -3 ? "↓ Declining" : "→ Stable";

                trendMetrics.Add(new DetailMetric("Latest Quarter", $"{newest.ProductivityScore:N0} ({newest.ProductivityGrade})",
                    $"Q{((snapshots[snapshots.Count - 1].SnapshotDate.Month - 1) / 3) + 1} {newest.SnapshotDate:yyyy} — the grade as last saved in that quarter"));
                trendMetrics.Add(new DetailMetric("Trajectory", arrow,
                    $"{oldest.ProductivityGrade} → {newest.ProductivityGrade} over {snapshots.Count} quarters ({delta:+0;-0;0} pts)"));

                // Show last 8 quarters as grade sequence
                var recent = snapshots.Count > 8 ? snapshots.Skip(snapshots.Count - 8).ToList() : snapshots;
                var gradeSeq = string.Join(" → ", recent.Select(s => s.ProductivityGrade));
                trendMetrics.Add(new DetailMetric("Recent Quarters", gradeSeq,
                    "Grade progression (most recent 8 quarters)"));

                trendMetrics.Add(DetailMetric.Explanation(
                    $"Each saved grade is the same grade the grid shows, as it stood in that quarter: its billable time covers the {EmployeePerformanceService.ReviewWindowMonths} months up to then and its value of work the jobs since 2020, not that quarter alone. " +
                    "Neighbouring quarters share most of their time, so the saved grades move slowly.", "#F0F9FF"));
            }
            else
            {
                trendMetrics.Add(new DetailMetric("Status", CollectingData,
                    "One grade is kept for each quarter, and it is updated each time this window loads." + " Only quarters saved under the grading rule now in use are compared: a grade saved under an earlier rule, or before the rule was recorded with each grade, is not shown as a quarter of this one."));
            }
            return trendMetrics;
        }

        /// <summary>The job lines are of the review period; the value estimate reads more jobs than they show.</summary>
        internal const string EarlierJobsNote = "These are the jobs of the last 24 months, most hours first. The value of work also counts the person's earlier jobs since 2020, at less weight; they are not listed.";

        internal const string CollectingData = "Collecting data — trend appears after 2 quarters";

        /// <summary>D35: the first day of the quarter a load falls in. The saved grade's date comes from when the DATA was read
        /// (LoadedAt), never from the clock at save time: a load read on 31 December and saved after midnight is December's.</summary>
        internal static DateTime QuarterStartOf(DateTime loadedAt) => new(loadedAt.Year, ((loadedAt.Month - 1) / 3) * 3 + 1, 1);

        /// <summary>Test seam: what saves a load's grades (the quarter's first day, the rows). Null = the app database.</summary>
        internal Func<DateTime, IReadOnlyList<EmployeeSummaryRow>, Task>? GradeSaver { get; set; }
        /// <summary>D35: the saves in the order the loads asked for them, one at a time (two loads' saves used to run side by side).</summary>
        internal Task GradeSaves { get; private set; } = Task.CompletedTask;

        public async Task SetEmployeeSummaryDetail(EmployeeSummaryRow? row)
        {
            // The previous person's figures never stand under this person's name while the saved grades are read.
            if (!ReferenceEquals(SelectedEmployee, row)) DetailMetrics.ReplaceAll(Array.Empty<DetailMetric>());
            SelectedEmployee = row;
            if (row == null) { DetailMetrics.ReplaceAll(Array.Empty<DetailMetric>()); DetailTitle = ""; DetailSubtitle = ""; return; }
            DetailTitle = row.EmployeeName;
            DetailSubtitle = row.PrimaryRole;

            // Load trend data from snapshots
            var trendMetrics = new List<DetailMetric>();
            try
            {
                var cs = Kor.Operations.Services.AppServices.Get<App.Options.DatabaseOptions>().KorTransmittalsDb;
                if (!string.IsNullOrWhiteSpace(cs))
                {
                    var store = new EmployeeScoreSnapshotStore(cs);
                    // D35 (third review, 23 Dec): the store returns only the quarters saved under the current rule's number.
                    var snapshots = await store.LoadTrendAsync(row.EmployeeId, row.DeltekIds);
                    // D34 (Codex 20 Dec): a slow read for an earlier click must not fill in the person now selected.
                    if (!ReferenceEquals(SelectedEmployee, row)) return;
                    trendMetrics.AddRange(SavedQuarterMetrics(snapshots));
                }
                else
                {
                    // D36 (Codex 20 Dec, second half): no store to read is said, not shown as a missing section.
                    trendMetrics.Add(new DetailMetric(SavedQuartersLabel, "Not available",
                        "The saved quarterly grades are kept in a KOR database, and this app has no connection to it."));
                }
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Failed to load employee trend data.");
                // D36 (Codex 20 Dec, second half): a failed read used to drop this part of the detail with only a log line.
                if (!ReferenceEquals(SelectedEmployee, row)) return;   // D34: a late failure does not touch another person
                trendMetrics.Clear();
                trendMetrics.Add(new DetailMetric(SavedQuartersLabel, "Could not be read",
                    "The saved quarterly grades could not be read. Select the person again to retry."));
            }
            var months = EmployeePerformanceService.ReviewWindowMonths;
            var metrics = new List<DetailMetric>
            {
                DetailMetric.Header("PROFILE", "#6366F1"),
                new DetailMetric("Tenure", row.TenureDisplay,
                    (row.HireDate.HasValue ? $"Hired {row.HireDate.Value:MMM yyyy}" : "No hire date in Deltek")
                    + (row.DeltekIds.Count > 1 ? $" (earliest of {row.DeltekIds.Count} Deltek IDs)" : "")),
                new DetailMetric("Compared with", row.HasGrade ? $"Typical {row.GradeRole} ({row.RoleGroupSize} graded)" : row.NoGradeReason, "The grade compares this person with the typical (median) graded person in the same role, Engineering or Drafting. No ranking."),

                DetailMetric.Header($"LAST {months} MONTHS (THE REVIEW PERIOD)", "#2563EB"),
                new DetailMetric("Projects Worked On", row.ProjectCount.ToString(), "Projects with this person's engineering or drafting hours in the period"),
                new DetailMetric("Production Hours", (row.TotalEngHrs + row.TotalDraftHrs).ToString("N0"), $"Engineering + checking + drafting hours in the period; under {EmployeePerformanceService.MinGradeProductionHours:N0} there is no grade"),
                new DetailMetric("Eng / Draft Split", SplitText(row.EngPct, row.DraftPct), "Production time split between engineering and drafting"),
                new DetailMetric("All Hours (incl. leave)", (row.TotalAllHrs + row.LeaveHrs).ToString("N0"), "Every hour in the period, every labor code, leave included"),
                new DetailMetric("Available Hours", row.TotalAllHrs.ToString("N0"), $"All hours in the period minus {row.LeaveHrs:N0} h of leave (vacation, statutory holiday, sick, time off, banked OT, office closures)"),
                new DetailMetric("Billable %", Kor.Operations.Financials.PercentText.Share(row.BillablePct, row.TotalAllHrs), $"Hours on real project numbers, plus BD / marketing hours at {EmployeePerformanceService.BdCreditWeight.ToString("0%", System.Globalization.CultureInfo.InvariantCulture)} of a project hour, ÷ available hours. The person's own time; other overhead and admin count as not billable, leave does not count at all."),
                new DetailMetric("Billed Fee Credited", row.AttributedFee.ToString("$#,##0"), "Each project's fee billed (posted + unposted) ÷ its production hours, both over the project's whole life, × this person's hours there in the period, added up. See the working below."),
                // 3-23 (third review, 23 Dec): it said "÷ production hours" beside all of them, and is over those on jobs with a rate.
                new DetailMetric("Billed Fee Per Hour", row.RatedProductionHrs > 0 ? row.FeePerHr.ToString("$#,##0") : "—", $"Billed fee credited ÷ the {row.RatedProductionHrs:N0} production hours on jobs that have a rate; {row.UnratedProductionHrs:N0} h are on jobs that have none (labour before 1 January 2019) and are left out. The grade uses the value index below instead, which compares each job with jobs of the same fee size."),
                new DetailMetric("Average Project Fee", row.ProjectCount > 0 ? row.AvgProjectFee.ToString("$#,##0") : "—", "Average fee of the projects this person worked on. Higher = they tend to work on bigger projects."),

                DetailMetric.Header("VALUE OF WORK (JOBS SINCE 2020)", "#2563EB"),
                new DetailMetric("Value (Own Effect)", row.ValueProjects > 0 ? $"{row.ValueIndex:0.00} ({row.ValueLow:0.00}–{row.ValueHigh:0.00})" : "— (not measured)", row.ValueProjects == 0
                    ? $"No billed job with a team worked on since 2020, so there is nothing to measure the value of the work on."
                    : $"Teammates held constant: how jobs bill per share of this person's hours against the typical for the job's fee size, from {row.ValueExposure:N0} projects' worth of hours; 80% range in brackets. {EmployeePerformanceService.PeriodRule} The plain average over the jobs of the last {months} months is {row.RawValueIndex:0.00}."),

                DetailMetric.Header("WHOLE HISTORY (FOR CONTEXT, NOT GRADED)", "#64748B"),
                new DetailMetric("Production Hours", row.CareerProductionHrs.ToString("N0"), "Every engineering + drafting hour in Deltek (time records start on 1 January 2019)"),
                new DetailMetric("Billed Fee Per Hour", row.CareerRatedHrs > 0 ? row.CareerFeePerHr.ToString("$#,##0") : "—", $"The same measure over the whole history: {row.CareerRatedHrs:N0} h on jobs that have a rate"),
                new DetailMetric("Billable %", Kor.Operations.Financials.PercentText.Share(row.CareerBillablePct, row.CareerAvailableHrs), "The same measure over the whole history"),
                new DetailMetric("Projects", row.CareerProjectCount.ToString(), "Projects with production hours, whole history"),

                DetailMetric.Header(row.HasGrade ? $"OWN WORK GRADE: {row.ProductivityScore:N0} ({row.ProductivityGrade})" : $"OWN WORK GRADE: n/a — {row.NoGradeReason}", row.ProductivityColor),
                new DetailMetric("Billable vs Typical", row.HasGrade ? $"{row.BillableRateScore:N0}" : "—", $"Billable % ÷ the typical {row.GradeRole}'s × 100 (100 = typical). Weight {Pct(PerformanceScoring.BillableWeight)}."),
                new DetailMetric("Value vs Typical", row.HasGrade ? $"{row.EfficiencyScore:N0}" : "—", $"Value index ÷ the typical {row.GradeRole}'s × 100 (100 = typical). Weight {Pct(PerformanceScoring.EfficiencyWeight)}."),
                new DetailMetric("Billable Time Trend", row.BillableTrendDisplay,
                    _quarterlyLoaded ? row.BillableTrendExplained
                    : _quarterlyFailed ? "The quarterly hours could not be read from Deltek, so no trend is shown. Close and reopen this window to try again."
                    : "The quarterly hours are still loading."),
                // D39 (Codex 20 Dec): the parts to one decimal and the unrounded result, so the sum can be checked (the
                // parts used to be rounded first: 100.49 and 100.51 showed as 100 and 101), and the real weights.
                new DetailMetric("How the Score Is Made", row.HasGrade ? ScoreEquation(row.BillableRateScore, row.EfficiencyScore) : "—",
                    $"Typical for the role on both = {PerformanceScoring.TypicalScore:0}. One point on billable vs typical moves the score {Inv(PerformanceScoring.BillableWeight * PerformanceScoring.Spread)} point; one point on value vs typical moves it {Inv(PerformanceScoring.EfficiencyWeight * PerformanceScoring.Spread)} points. The result is rounded and held within 0–100."),

                DetailMetric.Header("PEER COMPARISON", "#7C3AED"),
                new DetailMetric("Primary Type", string.IsNullOrWhiteSpace(row.PrimaryConstructionType) ? "—" : row.PrimaryConstructionType, "Construction type where this person spent the most hours in the period"),
                new DetailMetric("Peer Median Fee/Hr", row.PeerCount >= 2 ? row.PeerGroupMedianFeePerHr.ToString("$#,##0") : "—", $"Median billed fee/hr of {row.PeerCount} graded people on the same type"),
                new DetailMetric("vs Peers", row.PeerCount >= 2 ? $"{row.VsPeerPct:N0}%" : "—", "This person's billed fee/hr as % of the peer median. >100% = above peers"),

                DetailMetric.Header("QUARTERLY TREND", "#0891B2"),
            };
            if (row.DeltekIds.Count > 1) // after PROFILE + Tenure (row 10364)
                metrics.Insert(2, new DetailMetric("Deltek IDs", string.Join(" + ", row.DeltekIds),
                    "This person's hours under every Deltek ID they have held, combined (e.g. a partner ID before re-hire as an employee). Combined only when the pair is on the approved list, never by name alone."));
            // D29: a same-name earlier ID that is NOT approved is shown, not counted.
            var suggested = _identitySuggestions
                .Where(kv => string.Equals(kv.Value, row.EmployeeId, StringComparison.OrdinalIgnoreCase)
                          && !_approvedIdentityLinks.ContainsKey(kv.Key))
                .Select(kv => kv.Key)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (suggested.Count > 0)
                metrics.Insert(2, new DetailMetric("Possible earlier ID", string.Join(", ", suggested) + " (not combined)",
                    "A former Deltek ID with exactly this person's first and last name. It is NOT counted in this grade until the pair is approved. " + _identityLinkStatus));
            // The reasoning first: what lifted the grade and what pulled it down, in points (Ian 19 Dec, row 10365).
            // The synopsis leads it in bold (Ian 19 Dec: "even one line in bold that states that at the top of the explanation").
            // The actions get their own box under a bold heading, right after the explanation (Ian 19 Dec: "the things to
            // improve should have a bold heading - they're actionable steps to improve").
            // The trend sits right under the reasons and actions, where it is read (Ian 20 Dec #157085: shown, not scored).
            if (!string.IsNullOrWhiteSpace(row.BillableTrend))
                metrics.Insert(0, DetailMetric.Explanation(row.BillableTrendExplained +
                    " (The Trajectory further down is a different thing: the saved quarterly grades.)",
                    "#E0F2FE", $"Trend: {row.BillableTrend} (not part of the score)"));
            if (!string.IsNullOrWhiteSpace(row.Actions)) metrics.Insert(0, DetailMetric.Explanation(row.Actions, "#DCFCE7", "Actions to improve"));
            if (!string.IsNullOrWhiteSpace(row.Reasoning)) metrics.Insert(0, DetailMetric.Explanation(row.Reasoning, "#FEF9C3", row.Synopsis));
            metrics.AddRange(trendMetrics);
            // The working behind the value figure (row 10365: answer any challenge line by line).
            var worked = row.WorkedLines;
            metrics.Add(DetailMetric.Header($"THE WORKING: {worked.Count} PROJECTS, LAST {months} MONTHS", "#0F766E"));
            metrics.Add(DetailMetric.Explanation(EarlierJobsNote, "#F0F9FF"));
            foreach (var w in worked.Take(25))
                metrics.Add(w.HoursIncomplete
                    ? new DetailMetric($"{w.Wbs1} {w.ProjectName}", $"{w.Hours:N0} h, not rated", HistoricalProjectRow.HoursIncompleteRule)
                    // D33 (third review, 23 Dec): it read "1.00× typical" against a typical of $0/h, both made up; the grade itself leaves the job out.
                    : !w.HasIndex ? new DetailMetric($"{w.Wbs1} {w.ProjectName}", $"{w.Hours:N0} h, no eligible jobs in this band",
                        $"{w.Wbs1} (fee band {w.FeeBand}): no job of this fee size has {EmployeePerformanceService.BandMedianMinHours:0}+ production hours and a bill, so there is no typical rate to compare it with. It is not in the value estimate.")
                    : new DetailMetric($"{w.Wbs1} {w.ProjectName}", $"{w.Hours:N0} h at ${w.ProjectBilledPerHour:N0}/h = {w.ProjectIndex:0.00}× typical",
                    $"{w.Wbs1} ({(ProjectStatus.IsActive(w.Status) ? "active" : "closed")}, fee band {w.FeeBand}): billed fee (posted + unposted) ÷ the project's production hours, over its whole life = ${w.ProjectBilledPerHour:N0}/h; typical for {w.FeeBand} jobs ${w.BandMedianPerHour:N0}/h; index capped at {EmployeePerformanceService.ProjectIndexCap:0}; the value estimate also counts any index below {ContributionModel.IndexFloor:0.00} as {ContributionModel.IndexFloor:0.00}. This person's hours here in the period: {w.Hours:N0}."));
            if (worked.Count > 25)
                metrics.Add(new DetailMetric("…and more", $"{worked.Count - 25} projects", $"{worked.Skip(25).Sum(w => w.Hours):N0} h"));
            if (row.NetCorrectionLines is { Count: > 0 } net)
                metrics.Add(new DetailMetric("Not counted as projects", $"{net.Sum(w => w.Hours):N0} h",
                    $"Jobs whose time corrections net to zero or less in the period: {string.Join(", ", net.Select(w => w.Wbs1))}. Their hours are in the production hours above."));
            metrics.Add(DetailMetric.Explanation(
                "How the grade works:\n\n" +
                $"1. Periods: {EmployeePerformanceService.PeriodRule} The person's own whole history is shown for context only.\n" +
                $"2. Billable % = hours on real project numbers, plus BD / marketing hours (99999-10, 99999-01) at {EmployeePerformanceService.BdCreditWeight.ToString("0%", System.Globalization.CultureInfo.InvariantCulture)} weight, ÷ available hours (leave and office closures taken out). BD helps, but less than directly billable work.\n" +
                "3. Value = the person's own effect on how their jobs bill against the typical for jobs of the same fee size, with teammates held constant. It comes with an 80% range.\n" +
                "4. Both are compared with the typical person in the same role (100 = typical). Typical = the middle figure (median) on each measure among the graded engineers (or drafters). No ranking.\n" +
                $"5. Score = {PerformanceScoring.TypicalScore:0} + {PerformanceScoring.BillableWeight * PerformanceScoring.Spread:0.0}×(billable − 100) + {PerformanceScoring.EfficiencyWeight * PerformanceScoring.Spread:0.0}×(value − 100). Typical = {PerformanceScoring.TypicalScore:0} (B).\n" +
                "6. Methods: utilization (billable %) is the A&E industry's standard productivity measure (Deltek Clarity A&E study); each person's share of what jobs earn is separated from their teammates' by ridge regression (\"adjusted plus-minus\"), an established statistical method.\n" +
                "This is the own work grade, and on it partners are graded by the same rule as everyone. Project health is not shown or graded here: it belongs to the PM's grade. " + Kor.Operations.Financials.FinancialCaveats.TwoGrades + "\n\n" +
                "The grade is evidence for a review conversation and for the partners' calibration, not the verdict.",
                "#F0FDF4"));
            DetailMetrics.ReplaceAll(metrics);
        }

        public void SetFeeBandDetail(FeeBandSummaryRow? row)
        {
            if (row == null) { DetailMetrics.ReplaceAll(Array.Empty<DetailMetric>()); DetailTitle = ""; DetailSubtitle = ""; return; }
            DetailTitle = row.Band;
            DetailSubtitle = "Fee Band";
            DetailMetrics.ReplaceAll(new[]
            {
                DetailMetric.Header("PORTFOLIO", "#2563EB"),
                new DetailMetric("Projects", row.ProjectCount.ToString(), "Number of projects in this fee range"),
                new DetailMetric("Total Fee", row.TotalFee.ToString("$#,##0"), "Sum of all project fees in this band"),

                DetailMetric.Header("RATES", "#16A34A"),
                new DetailMetric("Fee Per Hour", RateText(row.AvgFeePerHr, row.RatedHours), "Fee per production hour. " + row.RateNote),
                new DetailMetric("Net Fee Per Hour", RateText(row.AvgNetFeePerHr, row.RatedHours), NetRateTip + row.RateNote + " " + Kor.Operations.Financials.FinancialCaveats.AssumeSupplierCostShort),
                new DetailMetric("Median Fee Per Hour", MedianText(row.MedianFeePerHr), "Typical $/hr — less affected by outliers. " + MedianSampleNote + " " + row.RateNote),
                new DetailMetric("Eng / Draft Split", SplitText(row.WeightedEngPct, row.WeightedDraftPct), "Production time split"),
                new DetailMetric("Supplier %", Kor.Operations.Financials.PercentText.Share(row.AvgSubPct, row.TotalFee), SupplierShareTip),

                DetailMetric.Header("COLLECTIONS & ACCURACY", "#EA580C"),
                new DetailMetric("AR Outstanding", row.TotalArOutstanding.ToString("$#,##0"), ArTip),
                new DetailMetric("Budget Accuracy", row.ClosedProjectCount > 0 ? row.BudgetAccuracyPct.ToString("P0") : "—", AccuracyTooltip),
                new DetailMetric("Accuracy Sample", row.ClosedProjectCount.ToString() + " projects", "Closed projects used for accuracy, less those with labour before 1 January 2019"),
            });
        }

        /// <summary>The median is over jobs with a rate above 0, so 0 means there were none: a dash.</summary>
        private static string MedianText(double median) => median > 0 ? median.ToString("$#,##0") : "—";
        /// <summary>A dollars-per-hour figure; a dash when there is none (no hours, or every job left out by HistoricalProjectRow.RateRule).</summary>
        internal static string RateText(double rate) => rate != 0 ? rate.ToString("$#,##0") : "—";
        /// <summary>3-14 (third review, 23 Dec): a rate that can truly be zero (suppliers took the whole fee): a dash only when
        /// <paramref name="basis"/>, what shows that there is something to divide by, is nothing.</summary>
        internal static string RateText(double rate, double basis) => rate != 0 || Math.Abs(basis) > AnalyticsThresholds.RoundingDollarFloor ? rate.ToString("$#,##0;-$#,##0") : "—";
        private const string MedianSampleNote = "Over projects with 50+ production hours; a dash: none.";

        /// <summary>D24 (Codex 20 Dec): what the accuracy measures, in the order it is computed (actual against the estimate).</summary>
        /// <summary>The Budget Accuracy card's tooltip: what it measures, then the rule that waits for Ian's yes (C3: pre-2019 jobs are left out of it).</summary>
        public string BudgetAccuracyCardTooltip => "How often the actual total hours (eng+draft combined) came to between 50% and 150% of the estimate. Measured on completed projects with 50+ production hours. Typical error is how far actual hours were from the estimate, as a share of the estimate (the median job). A dash: no completed project to measure. " + Kor.Operations.Financials.FinancialCaveats.NotActiveCountsAsClosed + " " + HistoricalProjectRow.HoursIncompleteRule;
        private const string AccuracyTooltip = Kor.Operations.Financials.FinancialCaveats.NotActiveCountsAsClosed + " " + "% of closed projects (50+ production hours) whose actual total hours (eng+draft) came to between 50% and 150% of the estimate. A dash: no closed project to measure. A job with labour before 1 January 2019 is left out, because its hours from before that date are not in Deltek.";

        public void SetConstructionTypeDetail(ConstructionTypeSummaryRow? row)
        {
            if (row == null) { DetailMetrics.ReplaceAll(Array.Empty<DetailMetric>()); DetailTitle = ""; DetailSubtitle = ""; return; }
            DetailTitle = row.ConstructionType;
            DetailSubtitle = "Construction Type";
            DetailMetrics.ReplaceAll(new[]
            {
                DetailMetric.Header("PORTFOLIO", "#2563EB"),
                new DetailMetric("Projects", row.ProjectCount.ToString(), "Number of projects with this construction type"),
                new DetailMetric("Total Fee", row.TotalFee.ToString("$#,##0"), "Sum of all project fees"),

                DetailMetric.Header("RATES", "#16A34A"),
                new DetailMetric("Fee Per Hour", RateText(row.AvgFeePerHr, row.RatedHours), "Fee per production hour — varies by construction type. " + row.RateNote),
                new DetailMetric("Net Fee Per Hour", RateText(row.AvgNetFeePerHr, row.RatedHours), NetRateTip + row.RateNote + " " + Kor.Operations.Financials.FinancialCaveats.AssumeSupplierCostShort),
                new DetailMetric("Median Fee Per Hour", MedianText(row.MedianFeePerHr), "Typical $/hr for this type. " + MedianSampleNote + " " + row.RateNote),
                new DetailMetric("Eng / Draft Split", SplitText(row.WeightedEngPct, row.WeightedDraftPct), "Concrete vs wood frame can differ significantly"),
                new DetailMetric("Supplier %", Kor.Operations.Financials.PercentText.Share(row.AvgSubPct, row.TotalFee), SupplierShareTip),

                DetailMetric.Header("COLLECTIONS & ACCURACY", "#EA580C"),
                new DetailMetric("AR Outstanding", row.TotalArOutstanding.ToString("$#,##0"), ArTip),
                new DetailMetric("Budget Accuracy", row.ClosedProjectCount > 0 ? row.BudgetAccuracyPct.ToString("P0") : "—", AccuracyTooltip),
                new DetailMetric("Accuracy Sample", row.ClosedProjectCount.ToString() + " projects", "Closed projects used for accuracy, less those with labour before 1 January 2019"),
            });
        }

        public void SetYearTrendDetail(YearTrendRow? row)
        {
            if (row == null) { DetailMetrics.ReplaceAll(Array.Empty<DetailMetric>()); DetailTitle = ""; DetailSubtitle = ""; return; }
            DetailTitle = row.Year.ToString();
            DetailSubtitle = "Year Opened";
            var metrics = new List<DetailMetric>
            {
                DetailMetric.Header("PORTFOLIO", "#2563EB"),
                new DetailMetric("Projects", row.ProjectCount.ToString(), "Number of projects opened this year"),
                new DetailMetric("Total Fee", row.TotalFee.ToString("$#,##0"), "Sum of all project fees"),
                new DetailMetric("Average Project Fee", row.ProjectCount > 0 ? row.AvgFee.ToString("$#,##0") : "—", "Typical project size this year"),

                DetailMetric.Header("RATES & EFFICIENCY", "#16A34A"),
                new DetailMetric("Fee Per Hour", RateText(row.AvgFeePerHr) + (row.IsInProgress ? " (in progress)" : ""), "Total fee of the jobs opened this year ÷ their engineering and drafting hours logged so far, finished or not: a year with jobs still open reads high until their hours are in. " + row.RateNote),
                new DetailMetric("Fee On Active Jobs", Kor.Operations.Financials.PercentText.Share(row.ActiveFeePct, row.TotalFee), "Share of this year's fee on jobs still active in Deltek"),
                new DetailMetric("Net Fee Per Hour", RateText(row.AvgNetFeePerHr, row.AvgFeePerHr), NetRateTip + row.RateNote + " " + Kor.Operations.Financials.FinancialCaveats.AssumeSupplierCostShort),
                new DetailMetric("Eng / Draft Split", SplitText(row.WeightedEngPct, row.WeightedDraftPct), "Engineering and drafting hours over the whole life of the projects opened this year, not the hours worked in it"),
                new DetailMetric("Supplier %", Kor.Operations.Financials.PercentText.Share(row.AvgSubPct, row.TotalFee), SupplierShareTip),
                new DetailMetric("Firm Billable %", row.FirmBillablePct?.ToString("P0") ?? "— (no time records)", "What % of the firm's hours went to real projects (not overhead/vacation), in the calendar year; the other figures here are of the jobs opened in it, over their whole life. " + Kor.Operations.Financials.FinancialCaveats.HoursScopeNote),

                DetailMetric.Header("COLLECTIONS", "#EA580C"),
                new DetailMetric("AR Outstanding", row.TotalArOutstanding.ToString("$#,##0"), "Total unpaid invoices from projects opened this year. " + Kor.Operations.Financials.FinancialCaveats.AssumeLedgerOnlyShort),
            };
            // An in-progress year says so under its rate (Ian 20 Dec: 2026 at $729/hr).
            if (row.IsInProgress)
                metrics.Insert(metrics.FindIndex(m => m.Label == "Fee On Active Jobs") + 1, DetailMetric.Explanation(row.FeePerHrNote, "#FEF3C7"));
            DetailMetrics.ReplaceAll(metrics);
        }

        public void SetEmployeeHours(List<EmployeeProjectHours> hours)
        {
            _employeeProjectHours = hours ?? new List<EmployeeProjectHours>();
            _gradeCache = null; // new data: the grade is rebuilt once (row 10365)
            OnPropertyChanged(nameof(GradePlainTrend));   // with no grades up, it speaks of them too
            // D35 (third review, 23 Dec): during a load the jobs follow (SetRows). Graded here, the new hours met the earlier load's jobs, and
            // that grade was saved, under the earlier load's quarter.
            if (_allRows.Count > 0 && !_loadRunning)
            {
                ApplyFilter();
            }
        }

        private List<QuarterlyEmployeeHours> _quarterlyHours = new();
        private double? _trendBand;
        /// <summary>The trend's noise band in points of typical, once the quarterly hours are in (EmployeeTrend).</summary>
        public double? TrendBand { get => _trendBand; private set { if (SetField(ref _trendBand, value)) OnPropertyChanged(nameof(GradePlainTrend)); } }
        private bool _quarterlyLoaded;
        private bool _quarterlyFailed;
        public string GradePlainTrend => TrendBand is double band
            ? $"Trend (in each person's details): billable time in the last 4 quarters{TrendQuarters} against the 4 before. It says Improving or Slipping only when the change is bigger than the normal wobble (±{band:0.0} points); otherwise Steady. Shown for reviews, not part of the score."
            : _quarterlyFailed && _gradeCache is null
                ? "The quarterly hours could not be read from Deltek. The value of work rests on them, so there are no grades and no trend. Close and reopen this window to try again."
            : _quarterlyFailed
                ? "Trend: the quarterly hours could not be read from Deltek, so no trend is shown. Close and reopen this window to try again."
            : _quarterlyLoaded
                ? "Trend: not enough quarterly hours on record to tell a real change from the normal wobble, so no trend is shown."
                : _gradeCache is null ? "Grades and trend: the hours since 2020 are loading." : "Trend (in each person's details): billable time in the last 4 quarters against the 4 before - loading.";

        /// <summary>D36 (third review, 23 Dec): called at the start of every load of the window. The trend of the load before is
        /// taken down (both flags, the band, the hours and each person's trend), so that if this load's quarterly read fails
        /// the old trend is not left standing as the current one.</summary>
        public void BeginLoad()
        {
            _loadRunning = true;
            ClearTrend(EmployeeSummaryRow.NotReadYet);
            _quarterlyLoaded = false;
            _quarterlyFailed = false;
            OnPropertyChanged(nameof(GradePlainTrend));
        }

        /// <summary>D35, D36: between BeginLoad and the rows (or the failure) of that load.</summary>
        private bool _loadRunning;

        /// <summary>No trend stands: the hours, the band and each person's figures, with the reason the review sheet gives.</summary>
        private void ClearTrend(string reason)
        {
            _quarterlyHours = new List<QuarterlyEmployeeHours>();
            if (_gradeCache is not null)
            {
                EmployeeTrend.Apply(_gradeCache, _quarterlyHours);
                foreach (var r in _gradeCache) r.NoTrendReason = reason;
            }
            TrendBand = null;
        }

        /// <summary>3-25: " (Q1 2026 to Q4 2026, the last one so far)", as each person's own words name them.</summary>
        private string TrendQuarters => _gradeCache?.FirstOrDefault(r => r.TrendRecentSpan.Length > 0) is { } r ? $" ({r.TrendRecentSpan})" : "";

        /// <summary>D36 (Codex 20 Dec): the quarterly read failed; the trend says so instead of "loading" for good.</summary>
        public Task SetQuarterlyHoursFailed()
        {
            _loadRunning = false;
            _quarterlyFailed = true;
            _quarterlyLoaded = false;
            ClearTrend("the quarterly hours could not be read from Deltek");
            OnPropertyChanged(nameof(GradePlainTrend));
            // Row 10464: a person's details already open said "still loading" until the name was clicked again.
            return IsPerformanceSummaryView && SelectedEmployee is { } open ? SetEmployeeSummaryDetail(open) : Task.CompletedTask;
        }

        private IReadOnlyDictionary<string, string> _approvedIdentityLinks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private IReadOnlyDictionary<string, string> _identitySuggestions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private string _identityLinkStatus = "";
        private bool _identityListUnread;
        private bool _identityListAbsent;
        /// <summary>The approved-ID list's own words (set up or not, read or not, how many links), for the status line.</summary>
        internal string IdentityLinkStatus => _identityLinkStatus;
        /// <summary>3-4a: how many people with time in the period have no employment status in Deltek, for the status line; empty when none.</summary>
        public string UnknownStatusText => EmployeeAnalyticsService.NoStatusNote(EmployeeAnalyticsService.PeopleWithNoStatus(
            _employeeProjectHours.Where(h => !_excludedEmployeeIds.Contains(h.EmployeeId))));

        /// <summary>Second review 21 Dec (D29/D35): a grade built while the approved-ID list could not be read may miss a
        /// person's earlier hours. Saving it would replace, or for an ungraded person delete, the quarter's saved grade,
        /// which Compensation reads. So it is not saved.</summary>
        internal bool GradesMayBeSaved => !_identityListUnread && !_identityListAbsent;

        /// <summary>D29: the approved earlier-ID links applied, their status line, and the same-name pairs only suggested.</summary>
        /// <param name="listAbsent">D29 (third review, 23 Dec): there is no list to read (not set up, or no connection). Like a list
        /// that could not be read, the grades are shown and not saved: only a list that was READ, empty or not, lets a save through.</param>
        public void SetIdentityLinks(IReadOnlyDictionary<string, string> approved, string status, IReadOnlyDictionary<string, string>? suggestions, bool listUnread = false, bool listAbsent = false)
        {
            _identityListAbsent = listAbsent;
            _identityListUnread = listUnread;
            _approvedIdentityLinks = approved ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _identityLinkStatus = status ?? "";
            _identitySuggestions = suggestions ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Per-person hours by quarter since 2020: the value of work is fitted on them (#160720) and the trend read from them, so
        /// the grades are built, and saved, here, once the load's rows are in.</summary>
        public void SetQuarterlyHours(List<QuarterlyEmployeeHours> hours)
        {
            // Nothing read is a failed read: grades built on it would be nobody's, and saving them would take the quarter's saved ones away.
            if (hours is not { Count: > 0 }) { _ = SetQuarterlyHoursFailed(); return; }
            _quarterlyHours = hours;
            _quarterlyLoaded = true;
            _quarterlyFailed = false;   // D36 (third review): the last read decides, whichever came before it
            if (_allRows.Count > 0 && !_loadRunning)
            {
                _gradeCache = null;
                RecomputeEmployeeSummary();   // not the whole screen: a project picked since the rows came in stays picked
            }
            OnPropertyChanged(nameof(GradePlainTrend));   // also when the band stays null: "loading" becomes "not enough" (review 5797)
        }

        public void SetEmployeeWeeklyHours(List<EmployeeWeeklyHours> hours)
        {
            _employeeWeeklyHours = hours ?? new List<EmployeeWeeklyHours>();
        }

        public void SetOptions(App.Options.DeltekOdbcOptions? opts)
        {
            _opts = opts;
        }

        public void SetUtilization(FirmUtilizationStats? stats)
        {
            _firmUtilization = stats;
            if (stats == null) return;
            FirmBillablePct = stats.BillablePct;
        }
        public int ExcludedCount => _allRows.Count - _visibleCount;

        /// <param name="readAt">D35: when the read of these rows from Deltek began. Not given: now.</param>
        public void SetRows(List<HistoricalProjectRow> rows, DateTime? readAt = null)
        {
            _allRows.Clear();
            _gradeCache = null; // new project rows: the grade is rebuilt once (row 10365, review 5718)
            _allRows.AddRange(rows);
            _loadedAt = readAt ?? DateTime.Now;
            _loadRunning = false;

            // Rebuild PM options
            var savedPm = _selectedPm;
            _selectedPm = "All";
            PmOptions.Clear();
            PmOptions.Add("All");
            foreach (var pm in rows.Select(r => r.Pm).Where(p => !string.IsNullOrWhiteSpace(p))
                                   .Distinct(StringComparer.OrdinalIgnoreCase)
                                   .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                PmOptions.Add(pm);
            _selectedPm = PmOptions.Contains(savedPm) ? savedPm : "All";
            OnPropertyChanged(nameof(SelectedPm));

            // Rebuild Year options
            var savedYear = _selectedYear;
            _selectedYear = "All";
            YearOptions.Clear();
            YearOptions.Add("All");
            foreach (var y in rows.Where(r => r.OpenYear.HasValue)
                                  .Select(r => r.OpenYear!.Value.ToString())
                                  .Distinct()
                                  .OrderByDescending(y => y))
                YearOptions.Add(y);
            // The one year that may be picked with no jobs in it ("Year before") stays picked, and listed, over a reload.
            if (YearOptions.Count > 1 && int.TryParse(YearOptions[1], out var latest) && int.TryParse(savedYear, out var saved) && saved == latest - 1)
                ListYear(savedYear);
            _selectedYear = YearOptions.Contains(savedYear) ? savedYear : "All";
            OnPropertyChanged(nameof(SelectedYear));

            // Rebuild DM options
            RebuildFilterOptions(DraftingMgrOptions, rows.Select(r => r.DraftingManager), ref _selectedDraftingMgr, nameof(SelectedDraftingMgr));

            // Rebuild Construction Type, Category, Drafting Type options
            RebuildFilterOptions(ConstructionTypeOptions, rows.Select(r => r.ConstructionType), ref _selectedConstructionType, nameof(SelectedConstructionType));
            RebuildFilterOptions(ProjectCategoryOptions, rows.Select(r => r.ProjectCategory), ref _selectedProjectCategory, nameof(SelectedProjectCategory));
            RebuildFilterOptions(DraftingTypeOptions, rows.Select(r => r.DraftingType), ref _selectedDraftingType, nameof(SelectedDraftingType));

            ApplyFilter();
            _hasLoaded = true;
            OnPropertyChanged(nameof(FiguresVisibility));
            OnPropertyChanged(nameof(DataStateVisibility));
            OnPropertyChanged(nameof(DataStateMessage));
        }

        private void ApplyFilter()
        {
            var filtered = _allRows.AsEnumerable();

            if (!string.IsNullOrEmpty(_selectedStatus) && _selectedStatus == "Active")
                filtered = filtered.Where(r => ProjectStatus.IsActive(r.Status));
            else if (!string.IsNullOrEmpty(_selectedStatus) && _selectedStatus == "Closed")
                filtered = filtered.Where(r => !ProjectStatus.IsActive(r.Status));

            if (!string.IsNullOrEmpty(_selectedHoursFilter) && _selectedHoursFilter == "Has Hours")
                filtered = filtered.Where(r => r.TotalEngDraft > 0);
            else if (_selectedHoursFilter == "Has Fee")
                filtered = filtered.Where(r => r.TotalFee > 0);
            else if (_selectedHoursFilter == "Has Hours + Fee")
                filtered = filtered.Where(r => r.HasHoursAndFee);
            else if (_selectedHoursFilter == "Fee ≥ $25K")
                filtered = filtered.Where(r => r.TotalFee >= 25_000);
            else if (_selectedHoursFilter == "Fee ≥ $25K + Hours")
                filtered = filtered.Where(r => r.TotalFee >= 25_000 && r.TotalEngDraft > 0);

            if (!string.IsNullOrEmpty(_selectedYear) && _selectedYear != "All"
                && int.TryParse(_selectedYear, out var yr))
                filtered = filtered.Where(r => r.OpenYear == yr);

            if (!string.IsNullOrEmpty(_selectedPm) && _selectedPm != "All")
                filtered = filtered.Where(r => (r.Pm ?? "").Equals(_selectedPm, StringComparison.OrdinalIgnoreCase));

            if (!string.IsNullOrWhiteSpace(_searchText))
            {
                var term = _searchText.Trim();
                filtered = filtered.Where(r =>
                    r.Wbs1.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    r.Name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            if (!string.IsNullOrEmpty(_selectedDraftingMgr) && _selectedDraftingMgr != "All")
                filtered = filtered.Where(r => (r.DraftingManager ?? "").Equals(_selectedDraftingMgr, StringComparison.OrdinalIgnoreCase));

            if (!string.IsNullOrEmpty(_selectedConstructionType) && _selectedConstructionType != "All")
                filtered = filtered.Where(r => (r.ConstructionType ?? "").Equals(_selectedConstructionType, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(_selectedProjectCategory) && _selectedProjectCategory != "All")
                filtered = filtered.Where(r => (r.ProjectCategory ?? "").Equals(_selectedProjectCategory, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(_selectedDraftingType) && _selectedDraftingType != "All")
                filtered = filtered.Where(r => (r.DraftingType ?? "").Equals(_selectedDraftingType, StringComparison.OrdinalIgnoreCase));

            var list = filtered.ToList();
            Rows.ReplaceAll(list);

            // Clear project selection if the selected row was filtered out
            if (_selectedRow != null && !list.Contains(_selectedRow))
                SelectedRow = null;

            RecomputeSummary(list);
            RecomputePmSummary(list);
            RecomputeDmSummary(list);
            RecomputeFeeBands(list);
            RecomputeConstructionTypeSummary(list);
            RecomputeEmployeeSummary();
            RecomputeYearTrend(list);
            RefreshFilterChips();   // the filter bar's tags and count (HistoricalAnalyticsViewModel.FilterBar.cs)
        }

        private void RecomputeSummary(List<HistoricalProjectRow> visible)
        {
            VisibleCount = visible.Count;
            OnPropertyChanged(nameof(ExcludedCount));

            var fee = 0.0;
            var eng = 0.0;
            var draft = 0.0;
            var allHrs = 0.0;
            var billableHrs = 0.0;
            var subCost = 0.0;
            var arOutstanding = 0.0;
            var feePerHrs = new List<double>();
            var netFeePerHrs = new List<double>();
            var engPcts = new List<double>();
            var subPcts = new List<double>();
            var billPcts = new List<double>();

            // Minimum production hours to include in $/hr and ratio stats.
            // Projects with trivial hours produce absurd $/hr values that skew everything.
            const double MinProdHrs = 50.0;

            foreach (var r in visible)
            {
                fee += r.TotalFee;
                eng += r.EngHrs;
                draft += r.DraftHrs;
                allHrs += r.TotalAllHrs;
                billableHrs += r.BillableHrs;
                subCost += r.SubCost;
                arOutstanding += r.ArTotal;
                if (r.FeePerHr > 0 && r.TotalEngDraft >= MinProdHrs) feePerHrs.Add(r.FeePerHr);
                // D25 (Codex 20 Dec): signed, so a job that lost money (subs above fee) stays in the net median.
                if (r.TotalFee > 0 && r.TotalEngDraft >= MinProdHrs && !r.HoursIncomplete) netFeePerHrs.Add(r.NetFeePerHr);
                if (r.TotalEngDraft >= MinProdHrs) engPcts.Add(r.EngPct);
                if (r.TotalFee > 0 && r.TotalEngDraft >= MinProdHrs) subPcts.Add(r.SubPctOfFee);
                if (r.TotalAllHrs >= MinProdHrs) billPcts.Add(r.BillablePct);
            }

            TotalFee = fee;
            TotalSubCost = subCost;
            TotalArOutstanding = arOutstanding;
            TotalEngHrs = eng;
            TotalDraftHrs = draft;
            TotalAllHrs = allHrs;

            var totalProd = eng + draft;
            WeightedEngPct = totalProd > 0 ? eng / totalProd : 0;
            WeightedDraftPct = totalProd > 0 ? draft / totalProd : 0;
            WeightedBillablePct = allHrs > 0 ? billableHrs / allHrs : 0;
            var overheadHrs = visible.Sum(r => r.AdminHrs + r.NonBillHrs);
            WeightedOverheadRatio = allHrs > 0 ? overheadHrs / allHrs : 0;

            FeePerHrSample = feePerHrs.Count;   // D25
            UnratedCount = visible.Count(r => r.HoursIncomplete);
            MedianFeePerHr = PerformanceScoring.Median(feePerHrs);
            MeanFeePerHr = feePerHrs.Count == 0 ? 0 : feePerHrs.Sum() / feePerHrs.Count;
            static double Percentile(List<double> values, double p)
            {
                var sorted = values.OrderBy(v => v).ToList();
                var n = sorted.Count;
                return n == 0 ? 0 : sorted[Math.Min(n - 1, Math.Max(0, (int)Math.Ceiling(n * p) - 1))];
            }
            P25FeePerHr = Percentile(feePerHrs, 0.25);
            P75FeePerHr = Percentile(feePerHrs, 0.75);
            P25NetFeePerHr = Percentile(netFeePerHrs, 0.25);
            HasNetRateSample = netFeePerHrs.Count > 0;
            _shareSamples = (engPcts.Count, subPcts.Count);
            OnPropertyChanged(nameof(ShownSplitText));

            // Portfolio medians for detail card comparison (median resists outliers)
            AvgEngPct = PerformanceScoring.Median(engPcts);
            AvgFeePerHr = MedianFeePerHr;
            AvgNetFeePerHr = PerformanceScoring.Median(netFeePerHrs);
            AvgSubPct = PerformanceScoring.Median(subPcts);
            AvgBillablePct = PerformanceScoring.Median(billPcts);
            foreach (var shown in new[] { nameof(AvgSubPctShown), nameof(AvgEngPctShown), nameof(AvgNetFeePerHrShown), nameof(FeePerHrComparisonShown) }) OnPropertyChanged(shown);

            // Budget accuracy — closed projects only (active projects have incomplete hours),
            // ≥50 production hrs, ±50% threshold on TOTAL production hours (eng+draft combined).
            // Total hours is the right metric — eng/draft split varies project to project
            // but the combined budget is what matters for delivery.
            // ±50% is the industry-appropriate threshold — structural projects have inherent
            // complexity variance that makes ±35% unrealistic even for experienced PMs.
            var engDeltas = new List<double>();
            var draftDeltas = new List<double>();
            var absErrors = new List<double>();
            var withinThreshold = 0;
            var totalComparable = 0;
            foreach (var r in visible)
            {
                var isClosed = !ProjectStatus.IsActive(r.Status);
                var estTotal = r.EstEngBudget + r.EstDraftBudget;
                if (estTotal > 0 && r.TotalEngDraft >= MinProdHrs && isClosed && !r.HoursIncomplete)   // C3 (round 3): not a job with labour before 2019, its hours are incomplete
                {
                    engDeltas.Add(r.EngBudgetDelta);
                    draftDeltas.Add(r.DraftBudgetDelta);
                    totalComparable++;
                    var totalRatio = r.TotalEngDraft / estTotal;
                    absErrors.Add(Math.Abs(totalRatio - 1.0));
                    if (totalRatio >= 0.50 && totalRatio <= 1.50) withinThreshold++;
                }
            }
            MeanEngDelta = engDeltas.Count > 0 ? engDeltas.Sum() / engDeltas.Count : 0;
            MeanDraftDelta = draftDeltas.Count > 0 ? draftDeltas.Sum() / draftDeltas.Count : 0;
            // D24 (Codex 20 Dec): the rule is ACTUAL hours against the ESTIMATE (actual between 50% and 150% of it), and
            // the typical error is |actual - estimate| as a share of the estimate; the words now say that. No comparable
            // job = unavailable (null, shown as a dash with its sample of 0), not 0%.
            BudgetAccuracySample = totalComparable;
            BudgetAccuracyPct = totalComparable > 0 ? (double)withinThreshold / totalComparable : null;
            MedianAbsError = totalComparable > 0 ? PerformanceScoring.Median(absErrors) : null;
            OnPropertyChanged(nameof(TypicalErrorText));
        }

        private void RecomputePmSummary(List<HistoricalProjectRow> visible)
        {
            var groups = PmPerformanceService.Build(visible);
            PmSummaryRows.ReplaceAll(groups);
            OnPropertyChanged(nameof(KpiCount));
            OnPropertyChanged(nameof(KpiCountUnit));
        }

        private void RecomputeDmSummary(List<HistoricalProjectRow> visible)
        {
            var groups = DmPerformanceService.Build(visible);
            DmSummaryRows.ReplaceAll(groups);
            OnPropertyChanged(nameof(KpiCount));
            OnPropertyChanged(nameof(KpiCountUnit));
        }

        private static readonly (string Label, double Min, double Max)[] FeeBands =
        {
            ("$0 – $25K",      0.0,         25_000.0),
            ("$25K – $50K",    25_000.0,    50_000.0),
            ("$50K – $100K",   50_000.0,    100_000.0),
            ("$100K – $250K",  100_000.0,   250_000.0),
            ("$250K – $500K",  250_000.0,   500_000.0),
            ("$500K – $1M",    500_000.0,   1_000_000.0),
            ("$1M+",           1_000_000.0, double.MaxValue),
        };

        private void RecomputeFeeBands(List<HistoricalProjectRow> visible)
        {
            const double MinHrs = 50.0;
            var results = new List<FeeBandSummaryRow>();
            foreach (var (label, min, max) in FeeBands)
            {
                var rows = visible.Where(r => r.TotalFee >= min && r.TotalFee < max).ToList();
                if (rows.Count == 0) continue;
                var totalEng = rows.Sum(r => r.EngHrs);
                var totalDraft = rows.Sum(r => r.DraftHrs);
                var totalProd = totalEng + totalDraft;
                var totalAll = rows.Sum(r => r.TotalAllHrs);
                var totalFee = rows.Sum(r => r.TotalFee);
                var overheadHrs = rows.Sum(r => r.AdminHrs + r.NonBillHrs);

                // Per-band budget accuracy: closed projects with 50+ production hrs, ±50% on total hours
                var comparable = rows.Where(r =>
                    !ProjectStatus.IsActive(r.Status) && (r.EstEngBudget + r.EstDraftBudget) > 0 && r.TotalEngDraft >= MinHrs && !r.HoursIncomplete).ToList();   // C3: as the Budget Accuracy card
                var within = comparable.Count > 0
                    ? comparable.Count(r => { var ratio = r.TotalEngDraft / (r.EstEngBudget + r.EstDraftBudget); return ratio >= 0.50 && ratio <= 1.50; })
                    : 0;

                // Per-band median $/hr (50+ hrs only)
                var bandFeePerHrs = rows.Where(r => r.FeePerHr > 0 && r.TotalEngDraft >= MinHrs)
                                        .Select(r => r.FeePerHr).ToList();

                results.Add(new FeeBandSummaryRow
                {
                    Band = label,
                    ProjectCount = rows.Count,
                    TotalFee = totalFee,
                    AvgFeePerHr = RatedJobs.From(rows).FeePerHr,
                    UnratedJobs = RatedJobs.From(rows).LeftOut,
                    AvgNetFeePerHr = RatedJobs.From(rows).NetFeePerHr,
                    RatedHours = RatedJobs.From(rows).Hours,
                    WeightedEngPct = totalProd > 0 ? totalEng / totalProd : 0,
                    WeightedDraftPct = totalProd > 0 ? totalDraft / totalProd : 0,
                    WeightedBillablePct = totalAll > 0 ? rows.Sum(r => r.BillableHrs) / totalAll : 0,
                    AvgSubPct = totalFee > 0 ? rows.Sum(r => r.SubCost) / totalFee : 0,
                    AvgOverheadRatio = totalAll > 0 ? overheadHrs / totalAll : 0,
                    TotalArOutstanding = rows.Sum(r => r.ArTotal),
                    BudgetAccuracyPct = comparable.Count > 0 ? (double)within / comparable.Count : 0,
                    MedianFeePerHr = PerformanceScoring.Median(bandFeePerHrs),
                    ClosedProjectCount = comparable.Count,
                });
            }
            FeeBandRows.ReplaceAll(results);
        }

        private void RecomputeConstructionTypeSummary(List<HistoricalProjectRow> visible)
        {
            const double MinHrs = 50.0;
            // D25 (Codex 20 Dec): a job with no construction type is its own "(No type)" row, so the rows add up to the
            // jobs shown (it used to be left out silently).
            var results = visible
                .GroupBy(r => string.IsNullOrWhiteSpace(r.ConstructionType) ? NoConstructionType : r.ConstructionType.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                {
                    var rows = g.ToList();
                    var totalEng = rows.Sum(r => r.EngHrs);
                    var totalDraft = rows.Sum(r => r.DraftHrs);
                    var totalProd = totalEng + totalDraft;
                    var totalFee = rows.Sum(r => r.TotalFee);
                    var comparable = rows.Where(r =>
                        !ProjectStatus.IsActive(r.Status) && (r.EstEngBudget + r.EstDraftBudget) > 0 && r.TotalEngDraft >= MinHrs && !r.HoursIncomplete).ToList();   // C3: as the Budget Accuracy card
                    var within = comparable.Count > 0
                        ? comparable.Count(r => { var ratio = r.TotalEngDraft / (r.EstEngBudget + r.EstDraftBudget); return ratio >= 0.50 && ratio <= 1.50; })
                        : 0;
                    var bandFeePerHrs = rows.Where(r => r.FeePerHr > 0 && r.TotalEngDraft >= MinHrs)
                                            .Select(r => r.FeePerHr).ToList();
                    return new ConstructionTypeSummaryRow
                    {
                        ConstructionType = g.Key,
                        ProjectCount = rows.Count,
                        TotalFee = totalFee,
                        AvgFeePerHr = RatedJobs.From(rows).FeePerHr,
                    UnratedJobs = RatedJobs.From(rows).LeftOut,
                        AvgNetFeePerHr = RatedJobs.From(rows).NetFeePerHr,
                        RatedHours = RatedJobs.From(rows).Hours,
                        WeightedEngPct = totalProd > 0 ? totalEng / totalProd : 0,
                        WeightedDraftPct = totalProd > 0 ? totalDraft / totalProd : 0,
                        AvgSubPct = totalFee > 0 ? rows.Sum(r => r.SubCost) / totalFee : 0,
                        TotalArOutstanding = rows.Sum(r => r.ArTotal),
                        MedianFeePerHr = PerformanceScoring.Median(bandFeePerHrs),
                        BudgetAccuracyPct = comparable.Count > 0 ? (double)within / comparable.Count : 0,
                        ClosedProjectCount = comparable.Count,
                    };
                })
                .OrderByDescending(r => r.TotalFee)
                .ToList();

            ConstructionTypeRows.ReplaceAll(results);
        }

        /// <summary>D25: the construction-type row for jobs with none recorded.</summary>
        public const string NoConstructionType = "(No type)";

        private int _noOpenYearCount;

        private void RecomputeYearTrend(List<HistoricalProjectRow> visible)
        {
            // C6 (round 3): the first month Deltek holds an opening date for is read from ALL the jobs, so a filter cannot move it.
            YearTrendRows.ReplaceAll(YearTrendService.Build(visible, _firmUtilization, YearTrendService.OpenDateCoverage(_allRows).Begin));
            // D25 (Codex 20 Dec): YearTrendService groups by the year opened, so a job with no open date is in no row;
            // the count line says how many, so the year rows reconcile with the jobs shown.
            _noOpenYearCount = visible.Count(r => !r.OpenYear.HasValue);
            OnPropertyChanged(nameof(FilterCountText));
        }

        private void RecomputeSimilarProjects()
        {
            var sel = _selectedRow;
            if (sel == null || sel.TotalFee <= 0)
            {
                SimilarProjects.ReplaceAll(Array.Empty<HistoricalProjectRow>());
                PeerCount = 0;
                PeerMedianEngHrs = null;
                PeerMedianDraftHrs = null;
                PeerMedianTotalHrs = null;
                PeerMedianFeePerHr = null;
                return;
            }

            // Closed projects with 50+ production hours; the fee limits, the tiers and the order are the one rule
            // PeerBudgetEstimator.Choose holds (row 10574: this was a second copy, and it dropped a fee exactly on a limit).
            var peers = Kor.Operations.Shared.PeerBudgetEstimator.Choose(
                // [RULE, waits for Ian's yes with the other pre-2019 rules] row 10574, item 6: a job with labour before 2019 has
                // incomplete hours, so it is no measure of what a similar job took (697 of the 1,032 jobs with peers used one).
                _allRows.Where(r => r.Wbs1 != sel.Wbs1 && r.IsSimilarJobCandidate),
                sel.TotalFee, sel.Phase, sel.ConstructionType, sel.ProjectCategory,
                r => r.TotalFee, r => r.Phase, r => r.ConstructionType, r => r.ProjectCategory, r => r.Wbs1);

            SimilarProjects.ReplaceAll(peers);
            PeerCount = peers.Count;

            if (peers.Count > 0)
            {
                PeerMedianEngHrs = PerformanceScoring.Median(peers.Select(r => r.EngHrs).ToList());
                PeerMedianDraftHrs = PerformanceScoring.Median(peers.Select(r => r.DraftHrs).ToList());
                PeerMedianTotalHrs = PerformanceScoring.Median(peers.Select(r => r.TotalEngDraft).ToList());
                PeerMedianFeePerHr = PerformanceScoring.Median(peers.Where(r => r.FeePerHr > 0).Select(r => r.FeePerHr).ToList());
            }
            else
            {
                PeerMedianEngHrs = null;
                PeerMedianDraftHrs = null;
                PeerMedianTotalHrs = null;
                PeerMedianFeePerHr = null;
            }
        }

        private void RecomputeEmployeeSummary()
        {
            if (_employeeProjectHours.Count == 0 || !CanSeeStaffGrades)
            {
                EmployeeSummaryRows.ReplaceAll(Array.Empty<EmployeeSummaryRow>());
                return;
            }

            // Graded on EVERY project, never the filtered view: a grade must not move with the screen's filters (row 10365).
            // So it is built once per data load (the ContributionModel fit is the costly part) and reused on filter changes.
            var builtNow = false;
            if (_gradeCache is null && _quarterlyLoaded)
            {
                builtNow = true;
                _gradeCache = EmployeePerformanceService.Build(_allRows, _employeeProjectHours, _quarterlyHours, _excludedEmployeeIds);
                // The billable-time trend, shown not scored (Ian 20 Dec #157085).
                TrendBand = _quarterlyHours.Count > 0 ? EmployeeTrend.Apply(_gradeCache, _quarterlyHours) : null;
            }
            // Until the hours by quarter are in there is no value of work, so no grade: an empty list, and GradePlainTrend says why.
            var groups = _gradeCache ?? new List<EmployeeSummaryRow>();

            // Employee fee/hr distribution for KPI bar (matches $/Hr column in grid)
            var empFeePerHrs = groups.Where(r => r.FeePerHr > 0).Select(r => r.FeePerHr).OrderBy(v => v).ToList();
            var ne = empFeePerHrs.Count;
            _empMedianFeePerHr = PerformanceScoring.Median(empFeePerHrs);
            _empP25FeePerHr = ne > 0 ? empFeePerHrs[Math.Min(ne - 1, Math.Max(0, (int)Math.Ceiling(ne * 0.25) - 1))] : 0;
            _empP75FeePerHr = ne > 0 ? empFeePerHrs[Math.Min(ne - 1, Math.Max(0, (int)Math.Ceiling(ne * 0.75) - 1))] : 0;
            OnPropertyChanged(nameof(MedianFeePerHr));
            OnPropertyChanged(nameof(FeePerHrComparisonRate)); OnPropertyChanged(nameof(FeePerHrComparisonShown));
            OnPropertyChanged(nameof(FeePerHrComparisonTooltip));
            OnPropertyChanged(nameof(P25FeePerHr));
            OnPropertyChanged(nameof(P75FeePerHr));

            EmployeeSummaryRows.ReplaceAll(groups);
            OnPropertyChanged(nameof(KpiCount));

            // Save this quarter's grades (the real grade; no backfill since d667904b, row 10365).
            // D35 (Codex 20 Dec): once per data load, when the grade is built; it used to be written again on every
            // filter change.
            if (builtNow && groups.Count > 0 && GradesMayBeSaved)
            {
                // D35 (third review, 23 Dec): the quarter is the load's, and a save waits for the one before it.
                var quarterStart = QuarterStartOf(LoadedAt);
                var before = GradeSaves;
                GradeSaves = SaveGradesAsync(before, quarterStart, groups);
            }
        }

        internal static string GradesNotSavedText(string why)
            => $"This quarter's grades were not saved ({why})" + (PausedFeatures.Compensation ? "." : "; Compensation still shows the ones saved before.");

        /// <summary>Saves this quarter's grades off the UI thread; a failure is shown (GradeSaveStatus), not only logged.</summary>
        private async Task SaveGradesAsync(Task before, DateTime quarterStart, List<EmployeeSummaryRow> groups)
        {
            try { await before; } catch { /* the earlier save said so itself */ }
            GradeSaveStatus = "";
            try
            {
                if (GradeSaver is { } saver) { await saver(quarterStart, groups); return; }
                await Task.Run(async () =>
                {
                    var cs = Kor.Operations.Services.AppServices.Get<App.Options.DatabaseOptions>().KorTransmittalsDb;
                    if (string.IsNullOrWhiteSpace(cs)) throw new InvalidOperationException("no connection to KorTransmittals");
                    var store = new EmployeeScoreSnapshotStore(cs);
                    await store.SaveSnapshotsAsync(quarterStart, groups).ConfigureAwait(false);

                    // No backfill (row 10365, Ian 19 Dec "no parallel building"): the grade's value part is the
                    // ContributionModel estimate, which has no per-quarter form, so a quarterly re-scoring would be
                    // a second method. History builds from the real grade saved each quarter; the trend reads only
                    // rows saved under the current rule's number (EmployeeScoreSnapshotStore.ChooseTrend).
                });
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Failed to save employee score snapshots.");
                GradeSaveStatus = GradesNotSavedText("the grade history could not be written");   // 3-44: the exception, with its server's words, is in the log
            }
        }

        private void RebuildFilterOptions(ObservableCollection<string> options, IEnumerable<string> values, ref string selected, string propertyName)
        {
            var saved = selected;
            selected = "All";
            options.Clear();
            options.Add("All");
            foreach (var v in values.Where(v => !string.IsNullOrWhiteSpace(v))
                                    .Distinct(StringComparer.OrdinalIgnoreCase)
                                    .OrderBy(v => v, StringComparer.OrdinalIgnoreCase))
                options.Add(v);
            selected = options.Contains(saved) ? saved : "All";
            OnPropertyChanged(propertyName);
        }

        private static HashSet<string> BuildExcludedEmployeeIds()
        {
            var raw = System.Configuration.ConfigurationManager.AppSettings["EmployeeSummaryExcludedIds"] ?? "";
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                set.Add(id);
            return set;
        }

        // ── IAiContextProvider ──────────────────────────────────────────

        string Services.IAiContextProvider.ProviderName => "Analytics & Insights";
        bool Services.IAiContextProvider.HasData => _allRows.Count > 0;

        string Services.IAiContextProvider.BuildContext()
        {
            return AnalyticsAiService.BuildContext(this);
        }

        string Services.IAiContextProvider.BuildLocalContext()
        {
            if (SelectedRow is { } sel)
            {
                return $"Selected project: {sel.Wbs1} — {sel.Name}, PM: {sel.Pm}, Fee: ${sel.TotalFee:N0}, " +
                       $"Supplier %: {Kor.Operations.Financials.PercentText.Share(sel.SubPctOfFee, sel.TotalFee)}, $/Hr: {RateText(sel.FeePerHr)}, Eng: {sel.EngHrs:N0}hrs, Draft: {sel.DraftHrs:N0}hrs";
            }
            if (!string.IsNullOrWhiteSpace(DetailTitle))
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"Selected: {DetailTitle} ({DetailSubtitle})");
                foreach (var m in DetailMetrics)
                    if (!m.IsHeader && !m.IsExplanation && !string.IsNullOrWhiteSpace(m.Value))
                        sb.AppendLine($"  {m.Label}: {m.Value}");
                return sb.ToString();
            }
            return "";
        }

    }
}
