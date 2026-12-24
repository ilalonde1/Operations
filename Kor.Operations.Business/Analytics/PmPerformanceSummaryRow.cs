#nullable enable
using System;
using Kor.Operations.Financials;

namespace Kor.Operations.PMTools
{
    /// <summary>
    /// Aggregated row for the PM Performance Summary view.
    /// One instance per project manager, computed from filtered HistoricalProjectRows.
    /// </summary>
    public sealed class PmPerformanceSummaryRow
    {
        public string Pm { get; init; } = "";
        /// <summary>3-6a (third review, 23 Dec): the Deltek employee ID the group is keyed on; empty for the no-manager line or when Deltek gave none.</summary>
        public string PmId { get; init; } = "";
        /// <summary>Round 1, 24: the line for jobs with no manager in Deltek. It is in the totals, so the lines add up to the
        /// jobs shown, and is not graded nor ranked, nor in any median or percentile the named managers are held against.</summary>
        public const string NoManager = "No manager named";
        public bool IsNamed { get; init; } = true;
        public int ProjectCount { get; init; }
        public double TotalFee { get; init; }
        public double TotalFeeBilled { get; init; }
        public double TotalUnpostedFeeBilled { get; init; }
        public double TotalFeeBilledWithUnposted => TotalFeeBilled + TotalUnpostedFeeBilled;
        public double WeightedPctBilled => Math.Abs(TotalFee) > AnalyticsThresholds.RoundingDollarFloor ? TotalFeeBilled / TotalFee : 0;
        public double WeightedPctBilledWithUnposted => Math.Abs(TotalFee) > AnalyticsThresholds.RoundingDollarFloor ? TotalFeeBilledWithUnposted / TotalFee : 0;
        public bool   HasUnpostedBilling => UnpostedBilling.Has(TotalUnpostedFeeBilled);

        public double TotalEngHrs { get; init; }
        public double TotalDraftHrs { get; init; }
        public double TotalAllHrs { get; init; }
        public double EngPct => (TotalEngHrs + TotalDraftHrs) > 0 ? TotalEngHrs / (TotalEngHrs + TotalDraftHrs) : 0;
        public double DraftPct => (TotalEngHrs + TotalDraftHrs) > 0 ? TotalDraftHrs / (TotalEngHrs + TotalDraftHrs) : 0;

        /// <summary>Total fee ÷ total production hours (eng + draft).</summary>
        public double AvgFeePerHr => RatedHrs > 0 ? RatedFee / RatedHrs : 0;

        /// <summary>A3 (lead's ruling, 21 Dec): the jobs a dollars-per-hour rate is taken from, which leave out a job with labour
        /// before 2019 (HistoricalProjectRow.HoursIncomplete): the totals less what such jobs hold.</summary>
        public int UnratedJobs { get; init; }
        public double UnratedFee { get; init; }
        public double UnratedBilled { get; init; }
        public double UnratedSubCost { get; init; }
        public double UnratedHrs { get; init; }
        public int RatedJobs => ProjectCount - UnratedJobs;
        public double RatedFee => TotalFee - UnratedFee;
        public double RatedBilled => TotalFeeBilledWithUnposted - UnratedBilled;
        public double RatedSubCost => TotalSubCost - UnratedSubCost;
        public double TotalProductionHrs => TotalEngHrs + TotalDraftHrs;
        // 3-22 (third review, 23 Dec): the grids' cells as shown: a dash when there is nothing to divide by, and a true zero as 0. They sort on the figure.
        public string PctBilledText => Shown(WeightedPctBilledWithUnposted, TotalFee, "P0");
        public string EngPctText => Shown(EngPct, TotalProductionHrs, "P0");
        public string SubPctText => Shown(SubPctOfFee, TotalFee, "P0");
        public string FeePerHrText => Shown(AvgFeePerHr, RatedHrs, "$#,##0;-$#,##0");
        private static string Shown(double figure, double whole, string format)
            => Math.Abs(whole) > AnalyticsThresholds.RoundingDollarFloor ? figure.ToString(format, System.Globalization.CultureInfo.CurrentCulture) : "—";
        public double RatedHrs => TotalProductionHrs - UnratedHrs;
        /// <summary>3-22 (third review, 23 Dec): false when no job has hours to divide by, so each dollars-per-hour figure is a dash, not $0.</summary>
        public bool HasRate => RatedHrs > 0;

        /// <summary>Invoices to date ÷ production hours: what the revenue part ranks (Ian 21 Dec, finding 11). The fee per hour above
        /// credits fees never billed; it is shown, not ranked.</summary>
        public double BilledPerHr => RatedHrs > 0 ? RatedBilled / RatedHrs : 0;

        public double TotalSubCost { get; init; }
        public double SubPctOfFee => Math.Abs(TotalFee) > AnalyticsThresholds.RoundingDollarFloor ? TotalSubCost / TotalFee : 0;

        public double TotalArOutstanding { get; init; }
        public double TotalAr90Plus { get; init; }
        /// <summary>D23 (Codex 20 Dec): false when the group has no open debit at all, so "100" is not read as good AR
        /// management (there was nothing to collect).</summary>
        public bool HasArExposure { get; init; }
        /// <summary>3-18 (third review, 23 Dec): the part of <see cref="TotalArOutstanding"/> on open invoices with neither a due date nor an
        /// invoice date: in no age bucket.</summary>
        public double TotalArUndated { get; init; }
        /// <summary>3-18: such invoices among the money owed the AR part reads: owed, of unknown age, never counted as old.</summary>
        public double OpenArUndated { get; init; }

        public double AvgEngDelta { get; init; }
        public double AvgDraftDelta { get; init; }

        /// <summary>D22 (Codex 20 Dec, round 2): the mean of |estimated − actual| engineering hours over the jobs with an
        /// engineering estimate and engineering hours. What estimation accuracy ranks for PMs: opposite errors do not
        /// cancel (AvgEngDelta's signed mean does), and a perfect estimate is 0, the best, not unranked.</summary>
        public double MeanAbsEngError { get; init; }
        /// <summary>How many jobs MeanAbsEngError is over; 0 = no estimated job, so estimation is not ranked.</summary>
        public int EstimatedEngJobs { get; init; }
        /// <summary>As MeanAbsEngError, for drafting hours against the drafting estimate (what DMs are ranked on).</summary>
        public double MeanAbsDraftError { get; init; }
        /// <summary>How many jobs MeanAbsDraftError is over.</summary>
        public int EstimatedDraftJobs { get; init; }

        /// <summary>D22 (Ian 21 Dec, #157839): true when the row is scored on drafting hours (a drafting manager), false
        /// on engineering (a PM). Set once, by PmPerformanceService.BuildBy; the score and the detail both read it.</summary>
        public bool ScoredOnDrafting { get; init; }
        /// <summary>The estimation error accuracy ranks and its job count: drafting when ScoredOnDrafting, else engineering.
        /// The one place the choice is made (row 10464, fin-r2g).
        /// P7 (round 2, the lead's ruling, waiting for Ian's yes): the error as a PERCENT, total |estimated − actual| hours over
        /// total estimated hours on the same closed jobs. Ranked in hours, a manager of large jobs lost for their size alone.</summary>
        public (double Error, int Jobs) RankedEstimationError
            => ScoredOnDrafting ? (DraftErrorPct, EstimatedDraftJobs) : (EngErrorPct, EstimatedEngJobs);
        /// <summary>P7: total |estimated − actual| engineering hours ÷ total estimated engineering hours, over the jobs
        /// MeanAbsEngError is over (0.88 = the errors add up to 88% of the hours estimated). What PMs are ranked on.</summary>
        public double EngErrorPct { get; init; }
        /// <summary>P7: as EngErrorPct, for drafting (what DMs are ranked on).</summary>
        public double DraftErrorPct { get; init; }
        /// <summary>P7: the mean of each job's own |estimated − actual| ÷ estimated. Shown for comparison, not ranked.</summary>
        public double MeanJobEngErrorPct { get; init; }
        public double MeanJobDraftErrorPct { get; init; }

        // ── Client Retention ──
        public int UniqueClients { get; init; }
        public int RepeatClients { get; init; }
        public double RepeatRate => UniqueClients > 0 ? (double)RepeatClients / UniqueClients : 0;
        public bool HasClients => UniqueClients > 0;

        // ── Billing Velocity ──
        /// <summary>Average months from the opening month to the first invoice in or after it (one dated before it is not counted).</summary>
        /// <summary>D21 (Codex 20 Dec): null when no job in the group has billed yet; 0 = billed in the opening month.</summary>
        public double? AvgMonthsToFirstBill { get; init; }
        /// <summary>% of total fee billed within first 6 months of project opening.</summary>
        public double PctBilledWithin6Months { get; init; }
        /// <summary>3-22: the fee <see cref="PctBilledWithin6Months"/> is a share of: that of the jobs with a fee and an opening date.</summary>
        public double DatedFee { get; init; }
        public bool HasDatedFee => Math.Abs(DatedFee) > AnalyticsThresholds.RoundingDollarFloor;
        /// <summary>Row 10574, item 7: how many of these jobs have no opening date in Deltek, so neither billing speed figure reads them.</summary>
        public int UndatedJobs { get; init; }

        // ── Supplier share ──
        /// <summary>Fee per internal production hour after subtracting sub costs from fee.</summary>
        public double InternalFeePerHr => RatedHrs > 0 ? (RatedFee - RatedSubCost) / RatedHrs : 0;

        // ── Performance Score (0-100) ──

        /// <summary>% of the jobs WITH a budget whose hours are within it × AnalyticsThresholds.OverBudgetFactor (1.35):
        /// engineering for PMs, drafting for drafting managers; 50 when no job is budgeted (D22). Weight: 30%.</summary>
        public double DeliveryHealthScore { get; set; }
        /// <summary>3-21 (third review, 23 Dec): how many jobs the delivery part is over, and how many of them are within their estimate:
        /// 50 is what no job with an estimate gives, and also what 1 of 2 gives.</summary>
        public int DeliveryJobs { get; init; }
        public int DeliveryJobsWithin { get; init; }
        /// <summary>Estimation accuracy percentile rank of the error as a percent of the estimate (EngErrorPct for PMs,
        /// DraftErrorPct for DMs; P7) — lower = higher score, 0 the best; 50 when not ranked. Weight: 30%.</summary>
        public double EstimationAccuracyScore { get; set; } = 50;
        /// <summary>Fee/Hr percentile rank vs peers. Weight: 20%.</summary>
        public double RevenueEfficiencyScore { get; set; } = 50;
        /// <summary>100 × (1 − debit 90+ days past due ÷ open debit), over invoices netted one by one, a credit never
        /// offsetting a debt; 100 when nothing is owed (D23). Weight: 20%.</summary>
        public double ArManagementScore { get; set; } = 100;
        /// <summary>Weighted composite: Delivery 30% + Estimation 30% + Revenue 20% + AR 20%.</summary>
        public double PerformanceScore { get; set; }

        public string PerformanceGrade => !IsNamed ? "—" : PerformanceScore switch
        {
            >= 93 => "A+", >= 87 => "A", >= 83 => "A-",
            >= 77 => "B+", >= 73 => "B", >= 70 => "B-",
            >= 67 => "C+", >= 63 => "C", >= 60 => "C-",
            >= 57 => "D+", >= 53 => "D", >= 50 => "D-",
            _ => "F"
        };

        public int GradeSortKey => !IsNamed ? 0 : PerformanceScore switch
        {
            >= 93 => 13, >= 87 => 12, >= 83 => 11,
            >= 77 => 10, >= 73 => 9, >= 70 => 8,
            >= 67 => 7, >= 63 => 6, >= 60 => 5,
            >= 57 => 4, >= 53 => 3, >= 50 => 2,
            _ => 1
        };

        public string PerformanceColor => !IsNamed ? "#6B7280" : PerformanceScore switch
        {
            >= 83 => "#16A34A",
            >= 70 => "#2563EB",
            >= 60 => "#D97706",
            >= 50 => "#EA580C",
            _ => "#DC2626"
        };
    }
}
