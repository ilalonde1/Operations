#nullable enable
namespace Kor.Operations.PMTools
{
    /// <summary>
    /// Aggregated employee row for the Performance Summary view (named Employee Summary before 19 Dec).
    /// One instance per employee, computed from EmployeeProjectHours + project-level data.
    /// </summary>
    public sealed class EmployeeSummaryRow
    {
        public string EmployeeName { get; init; } = "";
        public string EmployeeId { get; init; } = "";
        /// <summary>Every Deltek ID this person's hours came from (EmployeeId first); more than one when an
        /// earlier ID, e.g. a partner ID before re-hire as an employee, was folded in (row 10364).</summary>
        public IReadOnlyList<string> DeltekIds { get; init; } = Array.Empty<string>();
        public int ProjectCount { get; init; }

        public double TotalEngHrs { get; init; }
        public double TotalDraftHrs { get; init; }
        /// <summary>Billable hours in the review period: project hours PLUS BD and marketing hours (<see cref="BdHrs"/>) at
        /// EmployeePerformanceService.BdCreditWeight (half) of a project hour (Ian 19 Dec). Not project hours alone.</summary>
        public double TotalBillableHrs { get; init; }
        /// <summary>The review period's hours on BD (99999-10) and marketing (99999-01); <see cref="TotalBillableHrs"/>
        /// holds them at EmployeePerformanceService.BdCreditWeight of a project hour.</summary>
        public double BdHrs { get; init; }
        /// <summary>Review-period hours that were neither project-billable, BD nor leave (overhead, admin, non-billable
        /// project time).</summary>
        public double NonBillableHrs { get; init; }
        /// <summary>The largest two places <see cref="NonBillableHrs"/> went, by name and hours (for the improvement points).</summary>
        public IReadOnlyList<(string Code, double Hours)> TopNonBillable { get; init; } = Array.Empty<(string, double)>();
        public double TotalAllHrs { get; init; }

        public double EngPct => (TotalEngHrs + TotalDraftHrs) > 0
            ? TotalEngHrs / (TotalEngHrs + TotalDraftHrs) : 0;
        public double DraftPct => (TotalEngHrs + TotalDraftHrs) > 0
            ? TotalDraftHrs / (TotalEngHrs + TotalDraftHrs) : 0;
        public double BillablePct => TotalAllHrs > 0
            ? TotalBillableHrs / TotalAllHrs : 0;

        /// <summary>Fee attributed proportionally based on employee's share of each project's production hours.</summary>
        public double AttributedFee { get; init; }
        /// <summary>A3: the period's production hours on jobs with labour before 2019, which have no rate.</summary>
        public double UnratedProductionHrs { get; init; }
        /// <summary>3-23: the period's production hours on the jobs that have a rate: what <see cref="FeePerHr"/> is over.</summary>
        public double RatedProductionHrs => TotalEngHrs + TotalDraftHrs - UnratedProductionHrs;
        /// <summary>Attributed fee ÷ production hours (eng + draft) on the jobs that have a rate (A3).</summary>
        public double FeePerHr => (TotalEngHrs + TotalDraftHrs - UnratedProductionHrs) > 0
            ? AttributedFee / (TotalEngHrs + TotalDraftHrs - UnratedProductionHrs) : 0;

        public double AvgProjectFee { get; init; }
        public string PrimaryRole { get; init; } = "";
        public string PrimaryConstructionType { get; init; } = "";

        // ── Tenure ──
        public DateTime? HireDate { get; init; }
        public double TenureYears => HireDate.HasValue ? System.Math.Max(0, (DateTime.Today - HireDate.Value).TotalDays / 365.25) : 0;
        public string TenureDisplay => HireDate.HasValue ? $"{TenureYears:N1} yrs" : "—";

        // ── Consistency ──
        // Billable-time trend, shown not scored (Ian 20 Dec #157085; EmployeeTrend). Points of the role's typical (100).
        public double? BillableEarlierVsTypical { get; set; }
        public double? BillableRecentVsTypical { get; set; }
        /// <summary>Improving / Steady / Slipping, or empty when there is not a year of data on each side.</summary>
        public string BillableTrend { get; set; } = "";
        /// <summary>The noise band the change was judged against (points of typical).</summary>
        public double? TrendBand { get; set; }
        public string BillableTrendDisplay => BillableRecentVsTypical is double now && BillableEarlierVsTypical is double before
            ? $"{BillableTrend}: {before:0} → {now:0}"
            : "—";
        /// <summary>3-25 (third review, 23 Dec): the quarters the two figures cover, "Q1 2026 to Q4 2026, the last one so far" (EmployeeTrend).
        /// The words said "this one so far" also in a new quarter with no time in it yet, when the figures end at the quarter before.</summary>
        public string TrendRecentSpan { get; set; } = "";
        public string TrendEarlierSpan { get; set; } = "";
        /// <summary>3-25: why there is no trend, for the review sheet, which showed a bare dash whatever the reason.</summary>
        public string NoTrendReason { get; set; } = NotReadYet;
        public const string NotReadYet = "the quarterly hours had not been read when this was written";
        public string BillableTrendExplained => BillableRecentVsTypical is double now && BillableEarlierVsTypical is double before && TrendBand is double band
            ? $"Billable time against the typical {(GradeRole == "Drafting" ? "drafter" : "engineer")} (100 = typical): {before:0} in the 4 quarters before{Span(TrendEarlierSpan)}, {now:0} in the last 4 quarters{Span(TrendRecentSpan)}. " +
              (BillableTrend == "Steady"
                  ? $"A change of {System.Math.Abs(now - before):0.0} points is within the normal wobble (±{band:0.0}), so it is Steady."
                  : $"A change of {now - before:+0.0;-0.0} points is bigger than the normal wobble (±{band:0.0}), so it is {BillableTrend}.") +
              " Shown for reviews; it does not change the score."
            : "Not enough hours in one of the two years to compare.";
        private static string Span(string quarters) => quarters.Length > 0 ? $" ({quarters})" : "";

        // ── Peer Comparison ──
        /// <summary>Median Fee/Hr of employees in the same primary construction type.</summary>
        public double PeerGroupMedianFeePerHr { get; set; }
        /// <summary>This employee's Fee/Hr as % of peer group median. &gt;100 = above peers.</summary>
        public double VsPeerPct { get; set; }
        /// <summary>Number of peer employees compared against.</summary>
        public int PeerCount { get; set; }

        // ── Grade (row 10365, Ian 19 Dec: "as accurate as possible so we can actually use it as a tool for reviews") ──
        // Every hour and billable % above is the REVIEW PERIOD (last ReviewWindowMonths months); the fee credited is the
        // person's hours in it at each job's WHOLE-LIFE billed $/hr (Ian 21 Dec, #157883);
        // TotalAllHrs is AVAILABLE hours (leave taken out, LeaveHrs). The Career* figures are the whole history.
        /// <summary>The group this person is compared within: Engineering or Drafting (by their production hours);
        /// partners included (Ian 19 Dec). Inspector rows (no production hours) carry no grade.</summary>
        public string GradeRole { get; set; } = "";
        /// <summary>How many graded people share <see cref="GradeRole"/>, this person included.</summary>
        public int RoleGroupSize { get; set; }
        /// <summary>False when the person is not graded here (<see cref="NoGradeReason"/> says why): the grade shows "n/a".</summary>
        public bool HasGrade { get; set; } = true;
        public string NoGradeReason { get; set; } = "";

        /// <summary>Leave in the review period (vacation, statutory holiday, sick, time off, banked OT, office closures), taken out of
        /// available hours.</summary>
        public double LeaveHrs { get; init; }

        /// <summary>Value per hour, teammates held constant (ContributionModel: every job since 2020, older ones counting less,
        /// each at its whole-life billed $/hr; Ian 23 Dec, #160720): multiplier on billed $/hr
        /// vs the typical for the job's fee size when this person does the whole job; 1.00 = typical.</summary>
        public double ValueIndex { get; set; } = 1.0;
        /// <summary>The plain review-period figure, for comparison only: the hours-weighted average over the person's
        /// projects of (billed $/hr ÷ typical $/hr for the fee band), each capped at 3.</summary>
        public double RawValueIndex { get; init; } = 1.0;

        /// <summary>80% range of <see cref="ValueIndex"/> (ContributionModel), and the evidence behind it.</summary>
        public double ValueLow { get; set; } = 1.0;
        public double ValueHigh { get; set; } = 1.0;
        /// <summary>Projects' worth of evidence since 2020, not shrunk by age (the sum of the person's shares of each project's hours).</summary>
        public double ValueExposure { get; set; }
        public int ValueProjects { get; set; }

        /// <summary>The score's 80% range, from the value range (billable % is measured, not estimated).</summary>
        public double ScoreLow { get; set; }
        public double ScoreHigh { get; set; }
        /// <summary>"Above typical", "Typical" or "Below typical": above or below only when the whole 80% range is.</summary>
        public string Band { get; set; } = "";
        /// <summary>Plain-language reasoning for the grade: what lifted it, what pulled it down, by how many points
        /// (GradeReasoning; Ian 19 Dec: "This person did xyz well but abc wasn't so strong and brought down the overall").</summary>
        public string Reasoning { get; set; } = "";

        /// <summary>One plain line shown in bold above <see cref="Reasoning"/> (GradeReasoning.Synopsis; Ian 19 Dec).</summary>
        public string Synopsis { get; set; } = "";

        /// <summary>The grade's hover text: the synopsis, then the reasoning; empty when there is no reasoning.</summary>
        public string GradeTooltip => string.IsNullOrEmpty(Reasoning) ? ""
            : (string.IsNullOrEmpty(Synopsis) ? Reasoning : Synopsis + "\n\n" + Reasoning)
              + (string.IsNullOrEmpty(Actions) ? "" : "\n\nACTIONS TO IMPROVE\n" + Actions);

        /// <summary>The person's actions to improve, bullet lines (GradeReasoning.WriteActions); shown in their own box under
        /// a bold "Actions to improve" heading (Ian 19 Dec). Empty with no grade.</summary>
        public string Actions { get; set; } = "";

        public double CareerProductionHrs { get; init; }
        public double CareerFeePerHr { get; init; }
        /// <summary>3-23: the hours <see cref="CareerFeePerHr"/> is over; 0 = no job with a rate, so there is no figure.</summary>
        public double CareerRatedHrs { get; init; }
        public double CareerBillablePct { get; init; }
        /// <summary>What <see cref="CareerBillablePct"/> is a share of: every hour less leave.</summary>
        public double CareerAvailableHrs { get; init; }
        public int CareerProjectCount { get; init; }

        /// <summary>The person's jobs in the review period, one line per project, most hours first: the fee credited, and the part of the
        /// value estimate's jobs that is of the last 24 months (it also reads the jobs since 2020, which are not listed).</summary>
        public IReadOnlyList<GradeWorkingLine> Working { get; init; } = Array.Empty<GradeWorkingLine>();

        /// <summary>The jobs in <see cref="Working"/> with hours above zero: the jobs <see cref="ProjectCount"/> counts.</summary>
        public IReadOnlyList<GradeWorkingLine> WorkedLines => Working.Where(w => w.Hours > 0).ToList();

        /// <summary>The rest: jobs whose time corrections net to zero or less. Their hours are in the person's totals, so a list
        /// of <see cref="WorkedLines"/> says them, or it would not add up. Empty when there are none.</summary>
        public IReadOnlyList<GradeWorkingLine> NetCorrectionLines => Working.Where(w => w.Hours <= 0).ToList();

        // ── Grade parts, each against the typical (median) graded person in the same role: 100 = typical ──
        /// <summary>Billable % ÷ the role's typical billable % × 100 (100 = typical; 110 = 10% more billable time).</summary>
        public double BillableRateScore { get; set; } = 100;
        /// <summary>ValueIndex ÷ the role's typical ValueIndex × 100 (100 = typical).</summary>
        public double EfficiencyScore { get; set; } = 100;
        /// <summary>% of this person's hours on projects that are on-track (not over budget). 0-100. Shown, NOT in the
        /// grade: it is the PM's estimate and the project's outcome (row 10365; it was 30% of the grade before).</summary>
        public double ProjectHealthScore { get; set; }
        /// <summary>75 + 0.80 × (BillableRateScore − 100) + 1.20 × (EfficiencyScore − 100), within 0..100:
        /// typical for the role = 75 (B); each 1% better or worse than typical moves it about 2 points.</summary>
        public double ProductivityScore { get; set; }

        /// <summary>The score as shown: blank when there is no grade (never a 0 that reads as a score).</summary>
        public string ScoreDisplay => HasGrade ? ProductivityScore.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : "";

        public string ProductivityGrade => !HasGrade ? "n/a" : ProductivityScore switch
        {
            >= 93 => "A+",
            >= 87 => "A",
            >= 83 => "A-",
            >= 77 => "B+",
            >= 73 => "B",
            >= 70 => "B-",
            >= 67 => "C+",
            >= 63 => "C",
            >= 60 => "C-",
            >= 57 => "D+",
            >= 53 => "D",
            >= 50 => "D-",
            _ => "F"
        };

        /// <summary>Numeric sort key for Grade column — higher = better. Maps A+=13 down to F=1.</summary>
        public int GradeSortKey => !HasGrade ? 0 : ProductivityScore switch
        {
            >= 93 => 13,
            >= 87 => 12,
            >= 83 => 11,
            >= 77 => 10,
            >= 73 => 9,
            >= 70 => 8,
            >= 67 => 7,
            >= 63 => 6,
            >= 60 => 5,
            >= 57 => 4,
            >= 53 => 3,
            >= 50 => 2,
            _ => 1
        };

        public string ProductivityColor => !HasGrade ? "#9CA3AF" : ProductivityScore switch
        {
            >= 83 => "#16A34A",  // green (A range)
            >= 70 => "#2563EB",  // blue (B range)
            >= 60 => "#D97706",  // amber (C range)
            >= 50 => "#EA580C",  // orange (D range)
            _ => "#DC2626"       // red (F)
        };
    }
}

namespace Kor.Operations.PMTools
{
    /// <summary>One project's part of a person's billed-fee figure in the review period (row 10365: show the working).</summary>
    public sealed record GradeWorkingLine(string Wbs1, string ProjectName, string Status, double Hours, double ProjectBilledPerHour, double BilledShare,
        string FeeBand = "", double BandMedianPerHour = 0, double ProjectIndex = 1.0, bool HoursIncomplete = false,
        // P9 (round 2): true when the JOB itself passes the test of the jobs the typical rate is the median of
        // (EmployeePerformanceService.InTypicalPool). The reasons compare a job with typical only when it does.
        bool InTypicalPool = true,
        // D33 (third review, 23 Dec): false when the job has no index (its fee band has no typical rate, or it is not rated).
        // ProjectIndex then holds a placeholder 1.0 that must never be printed.
        bool HasIndex = true);
}
