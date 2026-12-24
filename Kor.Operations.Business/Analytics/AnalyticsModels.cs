#nullable enable
using Kor.Operations.Financials;

namespace Kor.Operations.PMTools;

/// <summary>
/// One period's revenue and billing data for a project.
/// Loaded from PRSummaryMain grouped by WBS1 + Period.
/// </summary>
/// <summary>A job's invoices in one accounting month (finding 9: it held Deltek's posted "earned" beside its posted Billed).</summary>
public sealed record PeriodRevenue(string Period, double Billed)
{
    /// <summary>3-7 (third review, 23 Dec): the same invoices at the rate the job's fee and totals stand at (this year's), for a share of the
    /// fee. Null on a Canadian dollar job, whose <see cref="Billed"/> is that already.</summary>
    public double? BilledAtFeeRate { get; init; }

    /// <summary>3-8: what a reader must be told of this row's rate: the invoices belong to no year. Empty for any other row.</summary>
    public string RateNote { get; init; } = "";
    public bool HasRateNote => RateNote.Length > 0;

    /// <summary>What Deltek's period 0 is called where a period is shown or returned (row 10571, item 5).</summary>
    public const string OpeningPeriodLabel = "Opening balance";

    /// <summary>The period as shown: its YYYYMM number, or <see cref="OpeningPeriodLabel"/> for Deltek's period 0 (invoices carried
    /// in when the ledger began, which belong to no month). The invoices-by-month list showed it as month "0".</summary>
    public string PeriodText => IsOpeningPeriod(Period) ? OpeningPeriodLabel : Period;

    /// <summary>True for Deltek's period 0, however many zeros it is written with.</summary>
    public static bool IsOpeningPeriod(string? period) => !string.IsNullOrWhiteSpace(period) && period.Trim().Trim('0').Length == 0;
}

/// <summary>
/// Firm-wide billable utilization computed from ALL tkDetail hours (no WBS1 filter).
/// Billable = LaborCode NOT IN (70, 80), matching Staff Utilization definition.
/// </summary>
public sealed class FirmUtilizationStats
{
    public double TotalHrs { get; init; }
    public double BillableHrs { get; init; }
    /// <summary>Null when there are no hours to take a share of (3-29, third review: it was 0).</summary>
    public double? BillablePct { get; init; }
    public Dictionary<int, (double Total, double Billable)> ByYear { get; init; } = new();

    /// <summary>The billable share of some hours; null when there are none (or a net correction leaves none).</summary>
    public static double? Share(double billable, double total) => total > 0 ? billable / total : null;
}

/// <summary>
/// Raw employee-project hour data from tkDetail.
/// One row per employee per project.
/// </summary>
public sealed class EmployeeProjectHours
{
    /// <summary>The person: their active Deltek ID, with an older ID folded in (see <see cref="EmployeeIdentity"/>).</summary>
    public string EmployeeId { get; init; } = "";
    /// <summary>The Deltek ID the hours were booked under (equals <see cref="EmployeeId"/> unless folded).</summary>
    public string SourceEmployeeId { get; init; } = "";
    public string EmployeeName { get; init; } = "";
    public string Wbs1 { get; init; } = "";
    public double EngHrs { get; init; }
    public double DraftHrs { get; init; }
    public double BillableHrs { get; init; }
    public double TotalHrs { get; init; }
    public DateTime? HireDate { get; init; }

    // The review period (EmployeePerformanceService.ReviewWindowMonths back from today): the billable time, the role and
    // the 500 hours are computed on these (the value of work on the hours by quarter since 2020, #160720); the fields above are the
    // whole history (row 10365, Ian 19 Dec).
    public double RecentEngHrs { get; init; }
    public double RecentDraftHrs { get; init; }
    public double RecentBillableHrs { get; init; }
    public double RecentTotalHrs { get; init; }
    /// <summary>Leave in the review period (EmployeePerformanceService.IsLeaveSql: the leave codes and office closures): not available time, so it is taken
    /// out of billable % (row 10365: Jason's 241 h of holiday and vacation counted against him).</summary>
    public double RecentLeaveHrs { get; init; }
    /// <summary>D32 (Codex 20 Dec): leave over the whole history, so the career billable % leaves it out as the period one does.</summary>
    public double LeaveHrs { get; init; }
    /// <summary>
    /// D30 (Codex 20 Dec): false for the hours of someone who is not (or not linked to) a current employee. Their hours
    /// still count in each job's team, so a current person's share of a job is their real share; they get no grade.
    /// </summary>
    public bool IsGradable { get; init; } = true;
    /// <summary>3-4a (third review, 23 Dec): the person's current ID has no employment status in Deltek, so they are not graded and the screen says how many there are.</summary>
    public bool StatusUnknown { get; init; }
    /// <summary>The project's (or overhead code's) name in Deltek PR, top level; empty if not read. Used to name where
    /// non-billable time went in the improvement points (e.g. 99999-07), so no code list is typed into the app.</summary>
    public string Wbs1Name { get; init; } = "";
}

public sealed class QuarterlyEmployeeHours
{
    public int Year { get; init; }
    public int Quarter { get; init; }
    public string EmployeeId { get; init; } = "";
    public string EmployeeName { get; init; } = "";
    public string Wbs1 { get; init; } = "";
    public double EngHrs { get; init; }
    public double DraftHrs { get; init; }
    public double BillableHrs { get; init; }
    public double TotalHrs { get; init; }
    /// <summary>The part of <see cref="TotalHrs"/> that is leave (EmployeePerformanceService.IsLeaveSql): a leave code whole, General Overhead for its closure days.</summary>
    public double LeaveHrs { get; init; }
}

/// <summary>Per-employee weekly billable and total hours from tkDetail for the last 12 weeks.</summary>
public sealed class EmployeeWeeklyHours
{
    public string EmployeeId { get; init; } = "";
    public string EmployeeName { get; init; } = "";
    public DateTime WeekStart { get; init; }
    public double BillableHrs { get; init; }
    public double TotalHrs { get; init; }
}

/// <summary>Per-employee billing rate, raw/effective cost rate, and Partner-imputation flag.</summary>
public sealed class EmployeeRate
{
    public string EmployeeId { get; init; } = "";
    public string EmployeeName { get; init; } = "";
    public double BillingRate { get; init; }
    public double CostRate { get; init; }
    public bool IsPartner { get; init; }
    public double EffectiveCostRate { get; init; }
}

public sealed class HistoricalPeerProject
{
    public string Wbs1 { get; init; } = "";
    public double Fee { get; init; }
    public string Phase { get; init; } = "";
    public string ConstructionType { get; init; } = "";
    public string ProjectCategory { get; init; } = "";
    public double EngHrs { get; init; }
    public double DraftHrs { get; init; }
}

public delegate (double EngHrs, double DraftHrs, int PeerCount) HistoricalPeerBudgetEstimator(
    double fee,
    string? phase,
    string? constructionType,
    string? projectCategory,
    IReadOnlyList<HistoricalPeerProject> allPeers,
    string excludeWbs1);

/// <summary>
/// Historical project row. Primarily immutable data loaded from Deltek; the invoice timeline is
/// attached after the load.
/// </summary>
public sealed class HistoricalProjectRow
{
    public string Wbs1 { get; init; } = "";
    public string Name { get; init; } = "";
    public string Pm { get; init; } = "";
    public string DraftingManager { get; init; } = "";
    /// <summary>3-6a (third review, 23 Dec): the Deltek employee IDs behind the two names; two people can share a name.</summary>
    public string PmId { get; init; } = "";
    public string DraftingManagerId { get; init; } = "";
    public string Phase { get; init; } = "";
    public string Status { get; init; } = "";
    /// <summary>The status as a reader sees it, "Inactive" for I (row 10707, fault 19).</summary>
    public string StatusText => ProjectStatus.InWords(Status);
    public DateTime? OpenDate { get; init; }
    public DateTime? CloseDate { get; init; }
    public string ConstructionType { get; init; } = "";
    public string ProjectCategory { get; init; } = "";
    public string DraftingType { get; init; } = "";
    public string ClientId { get; init; } = "";
    public string Org { get; init; } = "";

    public double Fee { get; init; }
    public double HourlyRevenue { get; init; }
    /// <summary>The fixed fee plus the hourly work (JobFee): what the target-rate hours budget reads. The fee bands, on the screen and in the grades, are on <see cref="TotalFee"/>.</summary>
    public double FeeBeforeOverage => Fee + HourlyRevenue;
    public double TotalFee => JobFee.Total(FeeBeforeOverage, FeeBilledWithUnposted);
    public double FeeBilled { get; init; }
    public double UnpostedFeeBilled { get; init; }
    public double FeeBilledWithUnposted => FeeBilled + UnpostedFeeBilled;
    public double PercentBilled => Math.Abs(TotalFee) > AnalyticsThresholds.RoundingDollarFloor ? FeeBilled / TotalFee : 0;
    public double PercentBilledWithUnposted => Math.Abs(TotalFee) > AnalyticsThresholds.RoundingDollarFloor ? FeeBilledWithUnposted / TotalFee : 0;
    public bool HasUnpostedBilling => UnpostedBilling.Has(UnpostedFeeBilled);

    public double EngHrs { get; init; }
    public double DraftHrs { get; init; }
    public double TotalEngDraft => EngHrs + DraftHrs;
    /// <summary>3-10a (third review, 23 Dec): a job another job's hours may be compared with: closed, 50+ production hours, all of its hours in
    /// Deltek, and a fee. The one test of the "similar jobs" list and of the budget taken from similar jobs, which held two.</summary>
    public bool IsSimilarJobCandidate => !ProjectStatus.IsActive(Status) && TotalEngDraft >= 50 && !HoursIncomplete && TotalFee > 0;
    /// <summary>The jobs Analytics shows by default (its Data filter "Has Hours + Fee"): production hours and a fee.</summary>
    public bool HasHoursAndFee => TotalEngDraft > 0 && TotalFee > 0;
    public double EngPct => Math.Abs(TotalEngDraft) > AnalyticsThresholds.RoundingDollarFloor ? EngHrs / TotalEngDraft : 0;
    public double DraftPct => Math.Abs(TotalEngDraft) > AnalyticsThresholds.RoundingDollarFloor ? DraftHrs / TotalEngDraft : 0;

    /// <summary>D103 (Codex 20 Dec): the eng / draft split. The two shares add to 1 whenever there are production hours,
    /// so both 0 means none: a dash, not "0% / 0%". Each share is rounded on its own, so they can show 1 point off 100%.</summary>
    public static string Split(double engPct, double draftPct)
        => engPct == 0 && draftPct == 0 ? "— (no production hours)" : $"{engPct:P0} / {draftPct:P0}";
    /// <summary>This job's split, as shown in its detail.</summary>
    public string SplitText => Split(EngPct, DraftPct);

    public int TotalInspections { get; init; }
    public int LastMonthInspections { get; init; }

    public double InspHrs { get; init; }
    public double DocPrepHrs { get; init; }
    public double GenHrs { get; init; }
    public double AdminHrs { get; init; }
    public double NonBillHrs { get; init; }
    public double TotalAllHrs { get; init; }
    public double BillableHrs { get; init; }
    public double BillablePct => Math.Abs(TotalAllHrs) > AnalyticsThresholds.RoundingDollarFloor ? BillableHrs / TotalAllHrs : 0;
    public double OverheadRatio => Math.Abs(TotalAllHrs) > AnalyticsThresholds.RoundingDollarFloor
        ? (AdminHrs + NonBillHrs) / TotalAllHrs : 0;

    /// <summary>Supplier costs (JobCostSql), in CAD.</summary>
    public double SubCost { get; init; }
    public double SubPctOfFee => Math.Abs(TotalFee) > AnalyticsThresholds.RoundingDollarFloor ? SubCost / TotalFee : 0;
    /// <summary>Direct labour at cost, in CAD: the timesheets' own amounts (labor codes 10 to 60), and before 2019, when the
    /// timesheets begin, the labour Deltek posted (JobCostSql).</summary>
    public double LaborCost { get; init; }
    /// <summary>How many of the job's Deltek postings before 2019 hold labour (JobCostSql.LaborBeforeTimesheetsPerWbs1).</summary>
    public int LaborRowsBeforeTimesheets { get; init; }
    /// <summary>A3 (lead's ruling, 21 Dec; waits for Ian's yes): the job had labour before 1 January 2019, when Deltek's
    /// timesheets begin, so its hours are short and no dollars-per-hour rate of a grade is taken from it.</summary>
    public bool HoursIncomplete => LaborRowsBeforeTimesheets > 0;
    /// <summary>The one sentence shown wherever a rate leaves such a job out.</summary>
    public const string HoursIncompleteRule = "A job with labour before 1 January 2019 is left out of the dollars-per-hour rates of the PM, drafting manager and staff grades, and of the delivery and estimation parts of the PM and drafting manager grades, the Budget Accuracy card and the accuracy of the Fee Bands and Construction Type tables, because its hours from before that date are not in Deltek; it still counts in the totals, in AR and in billable time.";
    public double OverheadRate { get; init; } = FinancialsOverheadRate.Default;
    public double AllocatedOverhead => LaborCost * OverheadRate;
    /// <summary>Labour, suppliers and overhead: billed less this is the margin.</summary>
    public double TotalCost => LaborCost + SubCost + AllocatedOverhead;
    public string CostNote => $"Labour {LaborCost:C0} + suppliers {SubCost:C0} + overhead {AllocatedOverhead:C0} (labour x {OverheadRate:0.##}). CAD. {FinancialCaveats.AssumeOverheadRateShort}";
    /// <summary>Finding 12: the Overview's profit, one rule (JobProfit). It was billed less labour alone, at today's cost rates.</summary>
    public double Margin => JobProfit.Of(FeeBilledWithUnposted, LaborCost, SubCost, OverheadRate);
    public double MarginPct => JobProfit.Margin(Margin, FeeBilledWithUnposted);
    public bool IsMarginNegative => Margin < 0;

    public double ArTotal { get; init; }
    public double ArCurrent { get; init; }
    public double Ar31To60 { get; init; }
    public double Ar61To90 { get; init; }
    public double Ar90Plus { get; init; }
    /// <summary>D23: what is owed on this job, each invoice netted first (its phases and its credits) and an invoice in
    /// credit counted as nothing. The figures above are net balances, where one invoice's credit hides another's debt.</summary>
    public double ArOpenDebit { get; init; }
    /// <summary>D23: the part of <see cref="ArOpenDebit"/> on invoices more than 90 days past due.</summary>
    public double ArAgedDebit { get; init; }
    /// <summary>3-18 (third review, 23 Dec): the part of <see cref="ArTotal"/> on open invoices with neither a due date nor an invoice
    /// date. It is in no age bucket, so the buckets plus this add up to the total.</summary>
    public double ArUndated { get; init; }
    /// <summary>3-18: the part of <see cref="ArOpenDebit"/> on such invoices: owed, of unknown age, so never counted as aged.</summary>
    public double ArUndatedDebit { get; init; }

    /// <summary>The words of the rule wherever a dollars-per-hour figure leaves such a job out (item 1, 21 Dec; waits for Ian's yes).</summary>
    public const string RateRule = "A job with labour before 1 January 2019 is left out of dollars per hour, because its hours from before that date are not in Deltek.";
    /// <summary>The rule and the count, for a table or a total: how many of its jobs its dollars per hour leaves out.</summary>
    public static string RateNote(int leftOut, int jobs) => RateRule + (leftOut > 0 ? $" Left out here: {leftOut:N0} of {jobs:N0} jobs." : " None of these jobs is left out.");
    /// <summary>Why this job shows a dash for dollars per hour; null (no tooltip) when it has a rate.</summary>
    public string? RateReason => HoursIncomplete ? RateRule : null;
    /// <summary>Total fee per production hour. 0 (a dash) for a job with labour before 2019 (<see cref="RateRule"/>) or no hours.</summary>
    public double FeePerHr => !HoursIncomplete && Math.Abs(TotalEngDraft) > AnalyticsThresholds.RoundingDollarFloor ? TotalFee / TotalEngDraft : 0;
    public double NetFee => TotalFee - SubCost;
    public double NetFeePerHr => !HoursIncomplete && Math.Abs(TotalEngDraft) > AnalyticsThresholds.RoundingDollarFloor ? NetFee / TotalEngDraft : 0;

    /// <summary>P1 (round 2): the job's first and last day of work on record, the earliest and latest of its timesheet
    /// dates that hold hours (tkDetail; round 3, C4) and invoice dates (LedgerAR, the BillingSql invoice rule). Null when it has neither.</summary>
    public DateTime? FirstWorkDate { get; init; }
    public DateTime? LastWorkDate { get; init; }
    public static DateTime? Earliest(DateTime? a, DateTime? b) => a is null ? b : b is null ? a : (a < b ? a : b);
    public static DateTime? Latest(DateTime? a, DateTime? b) => a is null ? b : b is null ? a : (a > b ? a : b);
    public const string DurationRule = "Months from the job's first to its last timesheet or invoice date in Deltek; a timesheet date with hours (a line that holds no hours is not work). A dash when it has neither. Not Deltek's open and close dates, which are the same day on about half of the jobs.";

    /// <summary>P1: first to last timesheet or invoice date. It was Deltek's open to close date, which are the same day on
    /// 1,066 of 2,239 jobs, so a job with 2,924 hours over 29 months (31030-01) read "0 mo".</summary>
    public double? DurationMonths => FirstWorkDate.HasValue && LastWorkDate.HasValue
        ? Math.Max(0, (LastWorkDate.Value - FirstWorkDate.Value).TotalDays / 30.44)
        : (double?)null;
    public string DurationDisplay => DurationMonths is not double d ? "\u2014"
        : d < 0.5 ? "<1 mo"
        : $"{d:N0} mo";
    /// <summary>Total Fee per month of <see cref="DurationMonths"/>; a job of under one month counts as one month. 0 = no duration.</summary>
    public double FeePerMonth => DurationMonths is double d ? TotalFee / Math.Max(1.0, d) : 0;
    public int? OpenYear => OpenDate?.Year;

    public double EstEngBudget { get; set; }
    public double EstDraftBudget { get; set; }
    public int BudgetPeerCount { get; set; }

    public double EngBudgetDelta => EstEngBudget > 0 ? EstEngBudget - EngHrs : 0;
    public double DraftBudgetDelta => EstDraftBudget > 0 ? EstDraftBudget - DraftHrs : 0;

    public List<PeriodRevenue>? RevenueTimeline { get; set; }

    /// <summary>1-7 and 3-7 (third review, 23 Dec): how the invoice months stand to the job's Billed. The screen and get_project_detail said
    /// the months add up to Billed on every job; on a US dollar job each month is at its own year's rate and Billed at this year's.</summary>
    public string MonthsNote => OrgFx.IsUsaOrg(Org)
        ? "In Canadian dollars. On this US dollar job each month is at its own year's rate and Billed is at this year's rate, so the months do not add up to Billed when an earlier year has invoices."
        : "In Canadian dollars. The months add up to Billed.";
}
