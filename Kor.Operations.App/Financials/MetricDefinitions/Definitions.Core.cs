#nullable enable
using System.Collections.Generic;

namespace Kor.Operations.Financials;

internal static partial class FinancialMetricDefinitions
{
    private static void AddCoreMetrics(Dictionary<string, FinancialMetricDefinition> d)
    {
        d["TotalFees"] = new FinancialMetricDefinition
        {
            Key = "TotalFees",
            DisplayName = "Total Fees",
            Description =
                "WHAT:\n" +
                "Total fee across all projects in the current view. Includes the fixed contract fees, the work billed by the hour, and anything billed past those two.\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows the full revenue base currently under management — not just the original contracts, but all billable work.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "For each project: Fixed Fee (from Deltek contract) + hourly work (the invoices on tasks that carry no fee of their own), or the amount billed to date when that is higher. So a job with no fee counts what it has billed, and billing past the fee is part of the fee. Summed across all visible projects. " + FinancialCaveats.NegativeHourlyBillingLeftOut + "\n\n" +
                "CURRENCY:\n" +
                "Amounts in the USA org are converted to CAD-equivalent before summing, at the US dollar rate of the current year (the average of its published daily rates so far, or the configured rate while none is loaded): a job's figures to date are a position as of today (the rate is provisional until the year closes; the screen names it). The same US dollars split by the year invoiced, each at its own year's rate, are in the detail of a billed-to-date total, with a closing line that ties them to it. CAD rows roll up unchanged.",
            Formula = ""
        };
        d["TotalFeeBilled"] = new FinancialMetricDefinition
        {
            Key = "TotalFeeBilled",
            DisplayName = "Total Fee Billed",
            Description =
                "WHAT:\n" +
                "Total fee billed to date across the projects currently shown.\n\n" +
                "WHY IT MATTERS:\n" +
                "Indicates how much revenue has been invoiced so far.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Adds up the job's invoices in Deltek (accounts 4001, 4003, 4210, 4220 and 4240) to date, for each project in view.\n\n" +
                "CURRENCY:\n" +
                "Amounts in the USA org are converted to CAD-equivalent before summing, at the US dollar rate of the current year (the average of its published daily rates so far, or the configured rate while none is loaded): a job's figures to date are a position as of today (the rate is provisional until the year closes; the screen names it). The same US dollars split by the year invoiced, each at its own year's rate, are in the detail of a billed-to-date total, with a closing line that ties them to it. CAD rows roll up unchanged.\n\n" +
                "NOTE:\n" +
                "Italic + amber means some of these invoices or credits are in a month Deltek has not posted for the job yet. They are already in the figure; nothing is added when the month is posted. " + FinancialCaveats.PostedMeansAnySummaryRow,
            Formula = ""
        };
        d["TotalUnbilled"] = new FinancialMetricDefinition
        {
            Key = "TotalUnbilled",
            DisplayName = "Total Unbilled",
            Description =
                "WHAT:\n" +
                "Total fee not yet billed across the projects shown.\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows how much revenue is still available to bill — your billing runway.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "For each project: Total Fee minus amount billed to date; never below zero, because billing past the fee is part of the total fee. Summed across all visible projects.\n\n" +
                "CURRENCY:\n" +
                "Amounts in the USA org are converted to CAD-equivalent before summing, at the US dollar rate of the current year (the average of its published daily rates so far, or the configured rate while none is loaded): a job's figures to date are a position as of today (the rate is provisional until the year closes; the screen names it). The same US dollars split by the year invoiced, each at its own year's rate, are in the detail of a billed-to-date total, with a closing line that ties them to it. CAD rows roll up unchanged.",
            Formula = ""
        };
        d["PercentFeeUnbilled"] = new FinancialMetricDefinition
        {
            Key = "PercentFeeUnbilled",
            DisplayName = "% Fee Unbilled",
            Description =
                "WHAT:\n" +
                "What percentage of the total fee has NOT been billed yet.\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows billing progress at a glance. A high percentage means much of the fee is still to be billed, whether or not the work has been done: it is fee not yet billed, not work done and waiting for an invoice (some active jobs have a fee and no hour and no invoice yet).\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Total Unbilled divided by Total Fees. Both include fixed fees, hourly work and any billing past them.",
            Formula = ""
        };
        d["HoursSpent"] = new FinancialMetricDefinition
        {
            Key = "HoursSpent",
            DisplayName = "Hours Spent",
            Description =
                "WHAT:\n" +
                "Production hours (engineering + drafting) charged to the projects shown.\n\n" +
                "WHY IT MATTERS:\n" +
                "Indicates delivery effort consumed against eng+draft budgets. Compares apples-to-apples with Hours Budgeted.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Adds up the engineering and drafting hours of every project in view. Hours on other time codes (inspection, admin, etc.) are tracked separately in the Discipline Breakdown. " + FinancialCaveats.HoursAheadNotCounted,
            Formula = "SUM(EngHrs + DraftHrs)"
        };
        d["HoursBudgeted"] = new FinancialMetricDefinition
        {
            Key = "HoursBudgeted",
            DisplayName = "Hours Budgeted",
            Description =
                "WHAT:\n" +
                "Estimated total engineering + drafting hours the projects should take.\n\n" +
                "WHY IT MATTERS:\n" +
                "The target to compare actual hours against. If hours spent exceeds this, the project is over budget.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Two methods, chosen under Budget assumptions (the Budget Src column says which built each row): Target Rate (the default): total hours = fee ÷ the target fee per hour, split between engineering and drafting by the two rates; Peers: the median hours of 3 or more similar closed projects with fee within ±15% (±30% when fewer than 3 are found), best match on construction type, category and phase, the 8 closest in fee, else the same formula (Formula). The fee in both is the fixed fee plus the work billed by the hour, without anything billed past those two. Budgets entered in Deltek are not read.",
            Formula = ""
        };
        d["HoursRemaining"] = new FinancialMetricDefinition
        {
            Key = "HoursRemaining",
            DisplayName = "Hours Left and Hours Over",
            Description =
                "WHAT:\n" +
                "Two figures. Hours left: the engineering + drafting budget hours not yet used, on the jobs still under their budget. Hours over: the hours spent past the budget, on the jobs over it. On one project's own window it is that project's budget less its hours.\n\n" +
                "WHY IT MATTERS:\n" +
                "One job's overrun does not give hours back to another, so the two are not netted: one net figure would hide the overruns, and would also take off the hours spent on jobs with no budget at all.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Per job, Hours Budgeted minus Hours Spent (engineering and drafting combined). Hours left is the sum of the results above zero; hours over is the sum of those below zero. A job with no hours budget is in neither figure, whatever hours it holds; the line under the figures says how many such jobs there are. The \"over on N jobs\" there counts jobs whose engineering plus drafting hours together are past the two budgets together; the Executive Summary and PM Capacity count jobs over the engineering hours budget alone, a different number.",
            Formula = "left = SUM(MAX(0, budget - spent)); over = SUM(MAX(0, spent - budget)), per job with a budget"
        };
        d["PercentHoursSpent"] = new FinancialMetricDefinition
        {
            Key = "PercentHoursSpent",
            DisplayName = "% Hours Spent",
            Description =
                "WHAT:\n" +
                "The share of the hours budget already used: engineering plus drafting hours spent on the jobs that have a budget, over those budgets.\n\n" +
                "WHY IT MATTERS:\n" +
                "Quickly signals delivery burn against plan across the selected work.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Engineering plus drafting hours on the jobs with an hours budget, divided by their budgets. The hours on a job with no budget are left out: there is no budget for them to be a share of (counting them would make the share read too high). The Hours Spent figure beside it is every job's hours.",
            Formula = "PercentHoursSpent = (EngHours + DraftHours on jobs with a budget) / (EngBudget + DraftBudget)"
        };
        d["AvgFeePerFt2"] = new FinancialMetricDefinition
        {
            Key = "AvgFeePerFt2",
            DisplayName = "Average Fee per Square Foot",
            Description =
                "WHAT:\n" +
                "Average contracted fee per square foot for projects with GFA entered.\n\n" +
                "WHY IT MATTERS:\n" +
                "Supports benchmarking and sanity checks across similar projects.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Divides total fee by total GFA for projects where GFA is available.",
            Formula = ""
        };
        d["TeamDaysRemaining"] = new FinancialMetricDefinition
        {
            Key = "TeamDaysRemaining",
            DisplayName = "Team-Days Remaining",
            Description =
                "WHAT:\n" +
                "Estimated team-days of budgeted work still to do across the projects shown: the hours left, in days of the production team.\n\n" +
                "WHY IT MATTERS:\n" +
                "Translates remaining hours into an intuitive capacity signal for staffing decisions.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Hours left ÷ 7.5 hrs/day ÷ the production headcount. Hours left is the figure shown beside it (engineering plus drafting, on the jobs still under their budget); the hours over on other jobs are not taken off, since one job's overrun is not work removed from another, and a job with no budget is in neither.\n" +
                "7.5 = standard KOR working hours per day. The headcount is counted from Deltek at each load and shown under the figure: the people with engineering, drafting or checking time in the last 12 weeks.\n" +
                "A person with two Deltek IDs in those weeks would count twice.",
            Formula = "hoursLeft / 7.5 / people with production time in the last 12 weeks"
        };
        d["Backlog"] = new FinancialMetricDefinition
        {
            Key = "Backlog",
            DisplayName = "Project Backlog",
            Description =
                "WHAT:\n" +
                "Fee on this project not yet billed (the Executive Summary's Backlog is the same rule summed over its scope).\n\n" +
                "WHY IT MATTERS:\n" +
                "Indicates future billing runway and remaining revenue on the work.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Total fee (fixed contract + hourly work, plus anything billed past those two) minus fee billed to date: the job's invoices in Deltek (accounts 4001, 4003, 4210, 4220 and 4240), including any not yet posted. Never below zero.",
            Formula = "Backlog = TotalFee - (FeeBilled + UnpostedFeeBilled)"
        };

        // ── Revenue Forecast section metrics ──
        d["Forecast_Trailing12"] = new FinancialMetricDefinition
        {
            Key = "Forecast_Trailing12", Category = "Forecast",
            DisplayName = "Trailing 12 Months Fee Billed",
            Description =
                "WHAT:\n" +
                "Total firm-wide fee billed across the most recent 12 complete months.\n\n" +
                "WHY IT MATTERS:\n" +
                "The most stable measure of firm scale. Smooths out monthly variation. Compare to Forecast Next 12 Months to see where the billing pace is heading; for how long existing backlog lasts, see Months of Runway.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "The invoices issued (accounts 4001, 4003, 4210, 4220 and 4240) by accounting month, client jobs only (no intercompany, staff, partner or overhead jobs), across the 12 most recent complete months. The history ends at the latest month with a client invoice (which can be the current month); recent months still being invoiced (under 40% of the median of the older months) are left out. That test is a heuristic, not a calendar rule.",
            Formula = "SUM(-LedgerAR.Amount) (invoices) for trailing 12 complete months"
        };
        d["Forecast_Trailing3"] = new FinancialMetricDefinition
        {
            Key = "Forecast_Trailing3", Category = "Forecast",
            DisplayName = "Trailing 3 Months Fee Billed",
            Description =
                "WHAT:\n" +
                "Fee billed across the most recent 3 complete months — the firm's current operating pace.\n\n" +
                "WHY IT MATTERS:\n" +
                "Compare to (Trailing 12 ÷ 4) to detect acceleration or slowdown. If 3-month is meaningfully below the 12-month run rate, the trend is negative.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "The invoices issued (accounts 4001, 4003, 4210, 4220 and 4240) by accounting month, client jobs only (no intercompany, staff, partner or overhead jobs), across the trailing 3 complete months.",
            Formula = "SUM(-LedgerAR.Amount) (invoices) for trailing 3 complete months"
        };
        d["Forecast_Backlog"] = new FinancialMetricDefinition
        {
            Key = "Forecast_Backlog", Category = "Forecast",
            DisplayName = "Current Backlog",
            Description =
                "WHAT:\n" +
                "Unbilled fee on the projects in the current scope — all active projects on All active, the hot-list jobs on the hot list (the card title says which). Fee not yet invoiced, on work done or not yet started.\n\n" +
                "WHY IT MATTERS:\n" +
                "Indicates how much fee is locked in from existing contracts — a sales-pipeline-health signal. The 12-month forecast is NOT capped by backlog (it assumes steady-state new wins); see \"Months of Runway\" for the no-new-wins runout.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Adds up the fee less the fee billed (invoices not yet posted included) of each project in scope, USA rows at the USD to CAD rate. Negative balances are clamped to zero. Months of Runway uses it only on All active, because the pace it divides by is firm-wide.",
            Formula = "SUM(MAX(0, Fee - FeeBilled)) for active projects"
        };
        d["Forecast_MonthsOfRunway"] = new FinancialMetricDefinition
        {
            Key = "Forecast_MonthsOfRunway", Category = "Forecast",
            DisplayName = "Months of Runway",
            Description =
                "WHAT:\n" +
                "How many months we can keep billing at the current pace before the active project pipeline runs out.\n\n" +
                "WHY IT MATTERS:\n" +
                "The single most actionable BD metric. Below 6 months: BD effort needs to ramp aggressively. Above 12 months: pipeline is well-stocked. Assumes no new project wins.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Current Backlog ÷ Baseline pace. Baseline = (3 × trailing-6mo median + 1 × trailing-12mo median) / 4 — robust to lumpy invoicing. The backlog counts every active job's unbilled fee, whether or not the job is moving: the line under the figure gives the part on jobs with no time and no invoice in the last 6 months, which may never be billed.",
            Formula = "Backlog / Baseline pace"
        };
        d["Forecast_Next3"] = new FinancialMetricDefinition
        {
            Key = "Forecast_Next3", Category = "Forecast",
            DisplayName = "Forecast — Next 3 Months",
            Description =
                "WHAT:\n" +
                "Projected fee billed for the 3 months after the latest month in the billing history (the tile names them). Some of them may already be over.\n\n" +
                "WHY IT MATTERS:\n" +
                "Short-horizon cash visibility for billing-cycle planning and CFO conversations. The most reliable forecast window since seasonality and trend signals are strongest in the near term.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Sum of monthly forecasts. Each month is the baseline plus the trend slope times the number of months ahead, multiplied by that calendar month's seasonal index. Assumes the firm continues to win new work at historical pace — NOT capped by backlog.\n\n" +
                "  • Baseline = (3 × trailing-6mo median + 1 × trailing-12mo median) / 4 (median is robust to lumpy invoicing)\n" +
                "  • Slope = Theil-Sen median slope on the trailing 12 months, clamped to ±15% of baseline\n" +
                "  • Seasonal index = each calendar month's median ÷ overall median, damped 50% toward 1.0",
            Formula = "SUM(monthly_forecast) for months 1-3"
        };
        d["Forecast_Next12"] = new FinancialMetricDefinition
        {
            Key = "Forecast_Next12", Category = "Forecast",
            DisplayName = "Forecast — Next 12 Months",
            Description =
                "WHAT:\n" +
                "Projected fee billed across the 12 months after the latest month in the billing history (the tile names them).\n\n" +
                "WHY IT MATTERS:\n" +
                "Annual revenue projection. Assumes the firm continues to win new work at historical pace (steady-state going-concern view). Use \"Months of Runway\" alongside this for the no-new-wins downside scenario.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Sum of all 12 forecast months. Same per-month formula as Forecast Next 3, applied across a 12-month horizon. NOT capped by backlog.",
            Formula = "SUM(monthly_forecast) for months 1-12"
        };
        d["PercentBilled"] = new FinancialMetricDefinition
        {
            Key = "PercentBilled",
            DisplayName = "% Billed",
            Description =
                "WHAT:\n" +
                "How much of the total project fee has been billed so far, counting invoices issued but not yet posted (the figure the Overview, the project detail and Analytics show).\n\n" +
                "WHY IT MATTERS:\n" +
                "Compare this to % Hours Spent. If you've used 80% of hours but only billed 50%, there's a problem.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "The job's invoices in Deltek, including any not yet posted, divided by total fee (fixed contract + hourly work, plus anything billed past those two, so it is never over 100%).\n\n" +
                "NOTE:\n" +
                "Italic + amber when some of the invoices are in a month Deltek has not posted for the job yet. The figure does not change when it is posted.",
            Formula = "PercentBilledWithUnposted = (FeeBilled + UnpostedFeeBilled) / TotalFee"
        };
        // Row 10464 (fin-r2g): the Clients grid's % Billed is the client's sums divided (ClientRollupRow, filled by
        // FinancialsService.RollUpClients), not an average of its projects' % Billed.
        d["Client_PercentBilled"] = new FinancialMetricDefinition
        {
            Key = "Client_PercentBilled",
            DisplayName = "Client % Billed",
            Description =
                "WHAT:\n" +
                "How much of a client's lifetime fee has been billed, across every project of the client in the Clients list (active and closed), counting invoices issued but not yet posted.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "The client's billing (its jobs' invoices in Deltek, including any not yet posted) divided by its Lifetime Fee (each project's total fee, CAD-equivalent), each summed over the client's projects first. A large project weighs more than a small one; it is not the average of the projects' % Billed.\n\n" +
                "NOTE:\n" +
                "Italic + amber when not-yet-posted invoices are in the figure.",
            Formula = "SUM(FeeBilled + UnpostedFeeBilled) / SUM(TotalFee) over the client's projects"
        };
        // R15a (second review 21 Dec): these columns sum over a client's projects, active and closed; the labour is the
        // Overview's (JobCostSql, code review 21 Dec). The three columns say what they are instead of borrowing the project entries.
        d["Client_Multiplier"] = new FinancialMetricDefinition
        {
            Key = "Client_Multiplier",
            DisplayName = "Client Multiplier",
            Description =
                "WHAT:\n" +
                "Dollars billed for every dollar of labour cost, over every project of the client (active and closed).\n\n" +
                "WHY IT MATTERS:\n" +
                "Red below 2.0, amber from 2.0 to 3.0, green from 3.0. It does not subtract overhead or outside costs; Margin and Profit beside it do.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "The client's billing (its jobs' invoices, including any not yet posted) divided by its labour cost, each summed over the projects first, USA projects at the USD to CAD rate. Labour cost is the Overview's: timesheet cost of time codes 10 to 60 up to today, plus the total Deltek posted before 2019, when the timesheets begin. Shows a dash when there is no labour cost.",
            Formula = "SUM(FeeBilled + UnpostedFeeBilled) / SUM(DirectLaborCost) over the client's projects"
        };
        d["Client_Margin"] = new FinancialMetricDefinition
        {
            Key = "Client_Margin",
            DisplayName = "Client Net Margin",
            Description =
                "WHAT:\n" +
                "The client's net profit as a share of what was billed, over every project of the client (active and closed).\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Client Net Profit divided by the client's billing (its jobs' invoices, including any not yet posted).\n\n" + FinancialCaveats.AssumeSupplierCostOnJobs + "\n\n" + FinancialCaveats.AssumeOverheadRate,
            Formula = "Client Net Profit / SUM(FeeBilled + UnpostedFeeBilled)"
        };
        d["Client_Profit"] = new FinancialMetricDefinition
        {
            Key = "Client_Profit",
            DisplayName = "Client Net Profit",
            Description =
                "WHAT:\n" +
                "What the client's projects made after labour, outside costs and a share of overhead, active and closed.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "The client's billing (its jobs' invoices, including any not yet posted) minus its labour cost (timesheet cost of time codes 10 to 60 up to today, plus the total Deltek posted before 2019), minus the supplier costs on its projects, minus overhead (labour cost × the firm's overhead rate). USA projects at the USD to CAD rate.\n\n" + FinancialCaveats.AssumeSupplierCostOnJobs + "\n\n" + FinancialCaveats.AssumeOverheadRate,
            Formula = "Billing - LaborCost - supplier invoices - LaborCost * OverheadRate"
        };
        d["HealthyProjects"] = new FinancialMetricDefinition
        {
            Key = "HealthyProjects",
            DisplayName = "Healthy Projects",
            Description =
                "WHAT:\n" +
                "Number of projects currently assessed as High Confidence. A project with no hours budget is not rated and not counted.\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows how much of the portfolio is financially stable right now.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Counts projects classified as High Confidence by Delivery Risk.",
            Formula = ""
        };
        d["WatchProjects"] = new FinancialMetricDefinition
        {
            Key = "WatchProjects",
            DisplayName = "Watch Projects",
            Description =
                "WHAT:\n" +
                "Number of projects currently assessed as Watch.\n\n" +
                "WHY IT MATTERS:\n" +
                "Identifies the workload needing attention before it becomes critical.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Counts projects classified as Watch by Delivery Risk.",
            Formula = ""
        };
        d["AtRiskProjects"] = new FinancialMetricDefinition
        {
            Key = "AtRiskProjects",
            DisplayName = "At Risk Projects",
            Description =
                "WHAT:\n" +
                "Number of projects currently assessed as At Risk.\n\n" +
                "WHY IT MATTERS:\n" +
                "Hours are running ahead of billing; the next step is Critical.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Counts projects classified as At Risk by Delivery Risk.",
            Formula = ""
        };
        d["CriticalProjects"] = new FinancialMetricDefinition
        {
            Key = "CriticalProjects",
            DisplayName = "Critical Projects",
            Description =
                "WHAT:\n" +
                "Number of projects currently assessed as Critical.\n\n" +
                "WHY IT MATTERS:\n" +
                "Quantifies immediate delivery and financial risk requiring intervention.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Counts projects classified as Critical by Delivery Risk.",
            Formula = ""
        };
        // DeliveryConfidence is the same metric as PmTools_DeliveryRisk (one badge, DeliveryConfidenceCalculator): an
        // alias in FinancialMetricDefinitions.Aliases (row 10464).
    }
}
