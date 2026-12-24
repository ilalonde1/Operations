#nullable enable
using System.Collections.Generic;

namespace Kor.Operations.Financials;

internal static partial class FinancialMetricDefinitions
{
    private static void AddStaffUtilizationMetrics(Dictionary<string, FinancialMetricDefinition> d)
    {
        // ── Staff Utilization ─────────────────────────────────────────────────
        d["StaffUtil_Trend"] = new FinancialMetricDefinition
        {
            Key = "StaffUtil_Trend", Category = "Staff",
            DisplayName = "Workload Trend",
            Description =
                "WHAT:\nDirection of change in an individual's recent workload relative to their average over the chosen period (Period box; 12 weeks unless changed).\n\n" +
                "WHY IT MATTERS:\nHelps resource managers spot who is ramping up (↑) and may become a bottleneck, or easing off (↓) and may have capacity to absorb new work.\n\n" +
                "HOW IT IS CALCULATED:\nCompares the 4-week average to the period average.\n" +
                "↑ = 4-wk avg > period avg × 1.10 (more than 10% above baseline)\n" +
                "↓ = 4-wk avg < period avg × 0.90 (more than 10% below baseline)\n" +
                "→ = within ±10% of the period baseline (stable)\n" +
                "— = no trend: nothing logged in the period; the period is 4 weeks (it would compare the 4 weeks with themselves); nothing logged in the last 7 days (the week's timesheet is not in yet, so the 4-week average is a week short and would read as a fall); or the person was hired within the last 4 weeks.\n" +
                "The period average is over the weeks since the hire date for a person hired inside the period."
        };
        d["StaffUtil_ThisWeek"] = new FinancialMetricDefinition
        {
            Key = "StaffUtil_ThisWeek", Category = "Staff",
            DisplayName = "This Week Hours",
            Description =
                "WHAT:\nHours logged on the 7 dates ending today (today included; nothing dated after today).\n\n" +
                "WHY IT MATTERS:\nGives an immediate read on current workload. Use alongside the 4-week and period averages for a stable picture — this figure can be skewed by holidays, leave, or late timesheet entry.\n\n" +
                "HOW IT IS CALCULATED:\nAdds up the employee's regular, overtime and special overtime hours dated from 6 days ago to today.",
            Formula = "SUM(RegHrs + OvtHrs + SpecialOvtHrs) WHERE TODAY - 6 <= TransDate < TODAY + 1"
        };
        d["StaffUtil_FourWkAvg"] = new FinancialMetricDefinition
        {
            Key = "StaffUtil_FourWkAvg", Category = "Staff",
            DisplayName = "4-Week Average (hrs/wk)",
            Description =
                "WHAT:\nAverage hours per week over the 28 dates ending today.\n\n" +
                "WHY IT MATTERS:\nShort-term workload signal that reacts faster than the period average. Useful for identifying emerging capacity pressure before it shows up in the longer rolling window.\n\n" +
                "HOW IT IS CALCULATED:\nAdds up all hours (regular, overtime and special overtime) on the 28 dates ending today, then divides by 4.",
            Formula = "SUM(RegHrs + OvtHrs + SpecialOvtHrs WHERE TODAY - 27 <= TransDate < TODAY + 1) / 4"
        };
        d["StaffUtil_TwelveWkTotal"] = new FinancialMetricDefinition
        {
            Key = "StaffUtil_TwelveWkTotal", Category = "Staff",
            DisplayName = "Period Total Hours",
            Description =
                "WHAT:\nAll hours logged across every project in the chosen period (Period box: 4, 8, 12, 26 or 52 weeks, or year to date; 12 weeks = 84 days unless changed).\n\n" +
                "WHY IT MATTERS:\nThe primary workload baseline for the Staff Utilization window. A period of 12 weeks or more smooths out holidays, leave, and single-week spikes.\n\n" +
                "HOW IT IS CALCULATED:\nAdds up regular, overtime and special overtime hours on the period's dates ending today (today included, nothing dated after it).",
            Formula = "SUM(RegHrs + OvtHrs + SpecialOvtHrs WHERE TODAY + 1 - PeriodDays <= TransDate < TODAY + 1)"
        };
        d["StaffUtil_TwelveWkAvg"] = new FinancialMetricDefinition
        {
            Key = "StaffUtil_TwelveWkAvg", Category = "Staff",
            DisplayName = "Period Average (hrs/wk)",
            Description =
                "WHAT:\nAverage hours per week over the chosen period (12 weeks unless changed in the Period box).\n\n" +
                "WHY IT MATTERS:\nThe numerator of Hours vs Target %. Over 12 weeks or more it gives a stable, seasonality-smoothed view of sustained workload.\n\n" +
                "HOW IT IS CALCULATED:\nPeriod Total / weeks in the period (days / 7; 84 days = 12); for a person hired inside the period, the weeks since the hire date, counted in working days (Monday to Friday) over 5. A dash: Deltek's hire date is after these hours, so there is no week to divide them by.\n" +
                "Values consistently above 37.5 indicate overtime culture; consistently below may signal bench time.",
            Formula = "SUM(RegHrs + OvtHrs + SpecialOvtHrs WHERE TODAY + 1 - PeriodDays <= TransDate < TODAY + 1) / (PeriodDays / 7)"
        };
        d["StaffUtil_Overtime"] = new FinancialMetricDefinition
        {
            Key = "StaffUtil_Overtime", Category = "Staff",
            DisplayName = "Overtime Hours (period)",
            Description =
                "WHAT:\nTotal overtime hours (overtime and special overtime) logged across all projects in the chosen period (12 weeks unless changed).\n\n" +
                "WHY IT MATTERS:\nConsistently high overtime for an individual can signal under-resourcing, unrealistic deadlines, or an unsustainable workload that creates burnout risk and schedule fragility.\n\n" +
                "HOW IT IS CALCULATED:\nAdds up overtime and special overtime hours on the period's dates ending today (today included, nothing dated after it).",
            Formula = "SUM(OvtHrs + SpecialOvtHrs WHERE TODAY + 1 - PeriodDays <= TransDate < TODAY + 1)"
        };
        d["StaffUtil_LaborCost"] = new FinancialMetricDefinition
        {
            Key = "StaffUtil_LaborCost", Category = "Staff",
            DisplayName = "Period Recorded Labor Cost",
            Description =
                "WHAT:\nRecorded labor cost (regular + overtime + special overtime amounts on the timesheets) over the chosen period (12 weeks unless changed) for this employee.\n\n" +
                "WHY IT MATTERS:\nThe expense side of the utilization picture. Pair with billable hours and project margin to see whether this person's hours are paying for themselves at current rates.\n\n" +
                "HOW IT IS CALCULATED:\nAdds up the timesheet cost (regular, overtime and special overtime) on the period's dates ending today (today included, nothing dated after it), excluding rejected timesheet lines. Amounts in the USA org are converted to CAD-equivalent at the US dollar rate of the year each timesheet line is dated in (the accountants' final rate for a closed year when one is entered, otherwise the average of the Bank of Canada's published daily rates of that year, provisional until the year closes (before the first daily rate of a year is stored, the average of the year before), or the configured rate when no published rate applies); the org named on the project decides which rows are USA.\n\n" + FinancialCaveats.LabourCostAsRecorded,
            Formula = "SUM(RegAmt + OvtAmt + SpecialOvtAmt WHERE TODAY + 1 - PeriodDays <= TransDate < TODAY + 1 AND LineItemApprovalStatus <> 'R'), FX by master PR.Org"
        };
        d["StaffUtil_OvertimeCost"] = new FinancialMetricDefinition
        {
            Key = "StaffUtil_OvertimeCost", Category = "Staff",
            DisplayName = "Period Overtime Cost",
            Description =
                "WHAT:\nDollar value of overtime (OT + special OT) hours logged in the chosen period (12 weeks unless changed).\n\n" +
                "WHY IT MATTERS:\nOvertime is more expensive per hour than regular time. Sustained overtime cost is both a margin drag and a leading indicator of burnout / under-resourcing.\n\n" +
                "HOW IT IS CALCULATED:\nAdds up the timesheet cost of overtime and special overtime on the period's dates ending today (today included, nothing dated after it).",
            Formula = "SUM(OvtAmt + SpecialOvtAmt WHERE TODAY + 1 - PeriodDays <= TransDate < TODAY + 1)"
        };
        d["StaffUtil_CostPerBillableHr"] = new FinancialMetricDefinition
        {
            Key = "StaffUtil_CostPerBillableHr", Category = "Staff",
            DisplayName = "Cost per Billable Hour",
            Description =
                "WHAT:\nRecorded labor cost per billable hour for this employee over the chosen period (12 weeks unless changed).\n\n" +
                "WHY IT MATTERS:\nWhat the timesheets record for each hour of this person's billable time. The cost of admin, non-billable and leave time is spread across the billable hours. If this number is above the rate they bill at, that billing does not cover the recorded cost, and overhead comes on top.\n\n" +
                "HOW IT IS CALCULATED:\nPeriod Recorded Labor Cost / Period Billable Hours.\n" +
                "Billable hours are timesheet hours on any time code except 70 (Admin) and 80 (Non-Billable), on a real project (its number does not start with a letter, 9 then a letter, or 99).\n" +
                "A dash when there are no billable hours (e.g., a period of pure admin/leave, or nothing logged).\n\n" + FinancialCaveats.LabourCostAsRecorded,
            Formula = "(SUM RegAmt + OvtAmt + SpecialOvtAmt) / (SUM billable RegHrs + OvtHrs + SpecialOvtHrs)"
        };
        d["StaffUtil_BillablePct"] = new FinancialMetricDefinition
        {
            Key = "StaffUtil_BillablePct", Category = "Staff",
            DisplayName = "Billable %",
            Description =
                "WHAT:\nPercentage of this person's hours in the period posted to billable labor codes on real jobs (a project's share is Project Billable % in Analytics).\n\n" +
                "WHY IT MATTERS:\nA high billable rate means most of this person's time is generating revenue. Low rates can indicate significant administrative overhead, leave, business development, or non-billable project phases.\n\n" +
                "HOW IT IS CALCULATED:\nBillable hours are timesheet hours on any time code except 70 (Admin) and 80 (Non-Billable) on a real job (the project number does not start with a letter, 9 then a letter, or 99: overhead, leave and business development numbers are left out).\n" +
                "Billable % = Billable Hours / Period Total Hours. A dash when nothing was logged.\n\n" +
                "Bands: ≥ 85% = Good (green)  |  65–84% = Fair (amber)  |  < 65% = High overhead (red).",
            Formula = "SUM(hours where LaborCode NOT IN (70,80) AND WBS1 NOT LIKE '[A-Z]%' AND NOT LIKE '9[A-Z]%' AND NOT LIKE '99%') / SUM(RegHrs + OvtHrs + SpecialOvtHrs)"
        };
        d["StaffUtil_Projects"] = new FinancialMetricDefinition
        {
            Key = "StaffUtil_Projects", Category = "Staff",
            DisplayName = "Project Count (period)",
            Description =
                "WHAT:\nNumber of distinct real jobs this person logged hours to over the chosen period (12 weeks unless changed). Overhead and leave numbers (starting with a letter, 9 then a letter, or 99) are not jobs and are not counted.\n\n" +
                "WHY IT MATTERS:\nVery high project counts can indicate excessive context-switching overhead, coordination cost, and diluted focus. Very low counts (1–2) may indicate good focus or narrow specialization.\n\n" +
                "HOW IT IS CALCULATED:\nCounts each real job number once, from the timesheets on the period's dates ending today (today included, nothing dated after it). A job whose hours net to zero (a correction took them all back) is not counted, as the hours detail does not list it.",
            Formula = "COUNT(DISTINCT WBS1 WHERE WBS1 NOT LIKE '[A-Z]%' AND NOT LIKE '9[A-Z]%' AND NOT LIKE '99%' AND TODAY + 1 - PeriodDays <= TransDate < TODAY + 1)"
        };
        d["StaffUtil_UtilizationPct"] = new FinancialMetricDefinition
        {
            Key = "StaffUtil_UtilizationPct", Category = "Staff",
            DisplayName = FinancialCaveats.HoursVsTarget,
            Description =
                "WHAT:\nHours worked against the 37.5 hr/week full-time standard, billable or not. It is NOT utilization: on every screen \"utilization\" means the billable share of hours (this window's Billable % column). Leave (time off, sick, vacation, statutory holiday, banked OT, office closures) is not work and not available time, so it comes out of both sides.\n\n" +
                "WHY IT MATTERS:\nThe primary capacity gauge in the Staff Utilization window. Values above 100% indicate sustained overtime. Values below 60% may signal bench time or material non-billable work.\n\n" +
                "HOW IT IS CALCULATED:\n(Period hours - leave hours) / (37.5 × weeks available - leave hours).\n" +
                "Weeks available are the weeks of the period from the person's hire date in Deltek (the whole period for a person hired before it, or with no hire date): the weeks before a hire are not available time. From a hire date inside the period they are counted in working days (Monday to Friday) over 5, so a weekend is not part of a week; public holidays are not taken off. The rule for a leaver is the same at the other end: availability ends at the leaving date. The list is active employees only. If one of them has a leaving date in Deltek, the screen does not read it yet, so the period is not shortened for it.\n" +
                "A dash when nothing was logged in the period (Status \"No time\") or when less than one week was available (Status \"On leave\", or \"New hire\" for a person with fewer than 5 working days since the hire date).\n\n" +
                "Status bands:\n" +
                "High ≥ 90%     — fully loaded or working overtime\n" +
                "Normal 60–89% — a normal workload (all work counts here, billable or not; see Billable %)\n" +
                "Low < 60%      — bandwidth may be available",
            Formula = "(SUM(hours) - SUM(leave hours)) / (37.5 × weeks available - SUM(leave hours)); weeks available = days of the period / 7, or working days from a hire date inside it / 5"
        };
        d["StaffUtil_Status"] = new FinancialMetricDefinition
        {
            Key = "StaffUtil_Status", Category = "Staff",
            DisplayName = "Hours vs Target Status",
            Description =
                "WHAT:\nA label summarising an individual's hours against the 37.5 hr/week target (billable or not), for every active employee (a person with no time in the period is listed, not left out).\n\n" +
                "WHY IT MATTERS:\nAllows quick scanning to identify over-capacity and under-capacity staff across the team.\n\n" +
                "HOW IT IS CALCULATED:\nDerived from Hours vs Target %.\n" +
                "High ≥ 90%     — fully loaded; overtime risk\n" +
                "Normal 60–89% — on-target workload\n" +
                "Low < 60%      — available capacity\n" +
                "On leave       — less than one week available after leave\n" +
                "New hire       — fewer than 5 working days since the hire date\n" +
                "No time        — nothing logged in the period (unknown, not Low)"
        };
        d["StaffUtil_RegHrs"] = new FinancialMetricDefinition
        {
            Key = "StaffUtil_RegHrs", Category = "Staff",
            DisplayName = "Regular Hours",
            Description =
                "WHAT:\nNon-overtime hours logged to a project or week in the chosen period (12 weeks unless changed).\n\n" +
                "WHY IT MATTERS:\nThe base workload signal; distinguishes sustained effort from overtime-driven effort.\n\n" +
                "HOW IT IS CALCULATED:\nAdds up the regular timesheet hours for the employee within the specified time window.",
            Formula = "SUM(tkDetail.RegHrs)"
        };
        d["StaffUtil_OvtHrs"] = new FinancialMetricDefinition
        {
            Key = "StaffUtil_OvtHrs", Category = "Staff",
            DisplayName = "Overtime Hours",
            Description =
                "WHAT:\nOvertime hours logged to a specific project or week in the chosen period (12 weeks unless changed).\n\n" +
                "WHY IT MATTERS:\nHighlighted in amber when non-zero. Consistent project-level overtime may indicate under-resourcing or an unrealistic schedule for that engagement.\n\n" +
                "HOW IT IS CALCULATED:\nAdds up the overtime and special overtime timesheet hours for the employee and project/period.",
            Formula = "SUM(tkDetail.OvtHrs + SpecialOvtHrs)"
        };
        d["StaffUtil_PctOfTotal"] = new FinancialMetricDefinition
        {
            Key = "StaffUtil_PctOfTotal", Category = "Staff",
            DisplayName = "% of Total Hours",
            Description =
                "WHAT:\nThis project's hours as a share of the employee's total hours in the chosen period.\n\n" +
                "WHY IT MATTERS:\nHighlights where a person's time is most concentrated. High percentages on a single project can indicate single-project dependency and schedule risk.\n\n" +
                "HOW IT IS CALCULATED:\n(Project Total Hours) / (Employee's Period Total Hours). A dash when the period's hours net to zero or less, so there is no total to be a share of.",
            Formula = "ProjectTotalHrs / EmployeePeriodHrs"
        };
        d["StaffUtil_VsTarget"] = new FinancialMetricDefinition
        {
            Key = "StaffUtil_VsTarget", Category = "Staff",
            DisplayName = "vs 37.5 Target",
            Description =
                "WHAT:\nDifference (in hours) between a week's total logged hours and the 37.5 hr/week standard.\n\n" +
                "WHY IT MATTERS:\nPositive values mean the person worked more than target that week (overtime pressure). Large negative values may indicate leave, holiday weeks, or a bench period.\n\n" +
                "HOW IT IS CALCULATED:\nWeek Total Hours - 37.5.\n\n" +
                "Colour bands:\n" +
                "+5 or more (amber) — sustained overtime, over-target\n" +
                "-5 or less (red)   — notably under target; possible leave or idle time\n" +
                "Within ±5 (grey)   — on target",
            Formula = "WeekTotalHrs - 37.5"
        };
    }
}
