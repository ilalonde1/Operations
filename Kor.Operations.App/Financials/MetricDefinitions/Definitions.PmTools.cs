#nullable enable
using System.Collections.Generic;

namespace Kor.Operations.Financials;

internal static partial class FinancialMetricDefinitions
{
    private static void AddPmToolsMetrics(Dictionary<string, FinancialMetricDefinition> d)
    {
        d["PmTools_ActiveProjects"] = new FinancialMetricDefinition
        {
            Key = "PmTools_ActiveProjects", Category = "PM",
            DisplayName = "Hot-List / Active Projects",
            Description =
                "WHAT:\nNumber of projects in the scope shown: the Deltek hot list, or every active job when All Active was picked in the Workload Meeting window. The line above the figures says which.\n\n" +
                "WHY IT MATTERS:\nProvides a quick read on portfolio size and overall workload volume.\n\n" +
                "HOW IT IS CALCULATED:\nCounts the active Deltek projects in that scope."
        };
        d["PmTools_AtRiskCritical"] = new FinancialMetricDefinition
        {
            Key = "PmTools_AtRiskCritical", Category = "PM",
            DisplayName = "At Risk / Critical",
            Description =
                "WHAT:\nCount of projects whose delivery confidence is At Risk or Critical.\n\n" +
                "WHY IT MATTERS:\nHighlights projects that need immediate PM attention to avoid schedule or budget overruns.\n\n" +
                $"HOW IT IS CALCULATED:\nCompares the share of the hours budget used with the share of the fee billed (unposted invoices included). At Risk: hours are ahead by more than {AnalyticsThresholds.DeliveryGapThreshold * 100:0} points. Critical: by more than {AnalyticsThresholds.DeliveryCriticalGapThreshold * 100:0} points. Billing more than the contracted fee is not a risk by itself. Projects with no hours budget are not rated."
        };
        d["PmTools_EngHoursRemaining"] = new FinancialMetricDefinition
        {
            Key = "PmTools_EngHoursRemaining", Category = "PM",
            DisplayName = "Eng Hours Left and Over (Portfolio)",
            Description =
                "WHAT:\nTwo figures. Hours left: the engineering budget hours not yet used, on the jobs still under their engineering budget. Hours over: the engineering hours past the budget, on the jobs over it. Both across the projects in the current scope: the Deltek hot-list jobs, or every active job when All active is chosen (the window says which, with the count).\n\n" +
                "WHY IT MATTERS:\nHours left is the budgeted engineering work still to do; hours over is what has already been spent past budgets. One job's overrun gives no hours back to another.\n\n" +
                "HOW IT IS CALCULATED:\nFor each project with an engineering budget: Engineering Budget - Engineering Hours Spent. Hours left is the sum of the results above zero, hours over the sum of those below; the two are not netted, as on the Overview. A job with no engineering budget is in neither, whatever hours it holds; the line under the figures counts those jobs."
        };
        d["PmTools_DraftHoursRemaining"] = new FinancialMetricDefinition
        {
            Key = "PmTools_DraftHoursRemaining", Category = "PM",
            DisplayName = "Draft Hours Left and Over (Portfolio)",
            Description =
                "WHAT:\nTwo figures. Hours left: the drafting budget hours not yet used, on the jobs still under their drafting budget. Hours over: the drafting hours past the budget, on the jobs over it. Both across the projects in the current scope: the Deltek hot-list jobs, or every active job when All active is chosen (the window says which, with the count).\n\n" +
                "WHY IT MATTERS:\nHours left is the budgeted drafting work still to do; hours over is what has already been spent past budgets. One job's overrun gives no hours back to another.\n\n" +
                "HOW IT IS CALCULATED:\nFor each project with a drafting budget: Drafting Budget - Drafting Hours Spent. Hours left is the sum of the results above zero, hours over the sum of those below; the two are not netted, as on the Overview. A job with no drafting budget is in neither, whatever hours it holds; the line under the figures counts those jobs."
        };
        d["PmTools_OverEngBudget"] = new FinancialMetricDefinition
        {
            Key = "PmTools_OverEngBudget", Category = "PM",
            DisplayName = "Over Eng Budget",
            Description =
                "WHAT:\nCount of projects where engineering hours spent exceed the engineering hour budget.\n\n" +
                "WHY IT MATTERS:\nFlags projects already past their engineering budget, requiring scope review or reallocation.\n\n" +
                "HOW IT IS CALCULATED:\nCounts projects where Remaining Engineering Hours < 0. A project with no hours budget is not counted."
        };
        d["PmTools_FeeRemaining"] = new FinancialMetricDefinition
        {
            Key = "PmTools_FeeRemaining", Category = "PM",
            DisplayName = "Fee Remaining",
            Description =
                "WHAT:\nTotal unbilled fee, in CAD, across the projects in the scope shown (the Deltek hot list, or all active jobs).\n\n" +
                "WHY IT MATTERS:\nShows the portfolio backlog, meaning work already under contract but not yet billed.\n\n" +
                "HOW IT IS CALCULATED:\nSum of (Contract Fee - Fee Billed) for every project in that scope.",
            Formula = "SUM(Fee - FeeBilled)"
        };
        d["PmTools_EngBudget"] = new FinancialMetricDefinition
        {
            Key = "PmTools_EngBudget", Category = "PM",
            DisplayName = "Engineering Budget (hrs)",
            Description =
                "Engineering hours budgeted for this project.\n\n" +
                "Purple italic with * = estimated — KOR does not budget hours in Deltek.\n\n" +
                "HOW ESTIMATES ARE CALCULATED:\n" +
                "Two methods, chosen under Budget assumptions on the Financials Overview.\n" +
                "Target Rate (the default): (Fee / Target fee per hour) × (Combined rate / Engineering rate).\n" +
                "Peers: the median engineering hours of 3 or more similar closed projects with fee within ±15% (±30% when fewer than 3 are found), best match on construction type, category and phase, the 8 closest in fee; with fewer than 3, the same formula. The fee in both is the fixed fee plus the work billed by the hour, without anything billed past those two; a job with neither has no budget.",
            Formula = "Target Rate (default): (Fee / Target) × (Combined / EngRate) | Peers: median of similar closed projects"
        };
        d["PmTools_EngHrs"] = new FinancialMetricDefinition
        {
            Key = "PmTools_EngHrs", Category = "PM",
            DisplayName = "Engineering Hours Spent",
            Description =
                "WHAT:\nEngineering hours charged to this project to date.\n\n" +
                "WHY IT MATTERS:\nTracks actual engineering effort consumed versus budget.\n\n" +
                "HOW IT IS CALCULATED:\nSum of all labor hours posted to engineering labor codes in Deltek for this project."
        };
        d["PmTools_EngPercent"] = new FinancialMetricDefinition
        {
            Key = "PmTools_EngPercent", Category = "PM",
            DisplayName = "Engineering % Used",
            Description =
                "WHAT:\nShare of the engineering hour budget consumed so far.\n\n" +
                "WHY IT MATTERS:\nWhen compared to % fee billed, reveals whether engineering effort is outpacing billing progress.\n\n" +
                "HOW IT IS CALCULATED:\nEngineering Hours Spent / Engineering Budget. A dash when the job has no engineering budget."
        };
        d["PmTools_EngRemaining"] = new FinancialMetricDefinition
        {
            Key = "PmTools_EngRemaining", Category = "PM",
            DisplayName = "Remaining Engineering Hours",
            Description =
                "WHAT:\nEngineering hours still available before the budget is exhausted.\n\n" +
                "WHY IT MATTERS:\nA negative value means the project is already over its engineering budget. Values below 15% of budget trigger an At Risk flag.\n\n" +
                "HOW IT IS CALCULATED:\nEngineering Budget - Engineering Hours Spent. A job with no engineering budget shows \"no budget\": it has nothing remaining and is not over."
        };
        d["PmTools_DraftBudget"] = new FinancialMetricDefinition
        {
            Key = "PmTools_DraftBudget", Category = "PM",
            DisplayName = "Drafting Budget (hrs)",
            Description =
                "Drafting hours budgeted for this project.\n\n" +
                "Purple italic with * = estimated — KOR does not budget hours in Deltek.\n\n" +
                "HOW ESTIMATES ARE CALCULATED:\n" +
                "Two methods, chosen under Budget assumptions on the Financials Overview.\n" +
                "Target Rate (the default): (Fee / Target fee per hour) × (Combined rate / Drafting rate).\n" +
                "Peers: the median drafting hours of 3 or more similar closed projects with fee within ±15% (±30% when fewer than 3 are found), best match on construction type, category and phase, the 8 closest in fee; with fewer than 3, the same formula. The fee in both is the fixed fee plus the work billed by the hour, without anything billed past those two; a job with neither has no budget.",
            Formula = "Target Rate (default): (Fee / Target) × (Combined / DraftRate) | Peers: median of similar closed projects"
        };
        d["PmTools_DraftHrs"] = new FinancialMetricDefinition
        {
            Key = "PmTools_DraftHrs", Category = "PM",
            DisplayName = "Drafting Hours Spent",
            Description =
                "WHAT:\nDrafting hours charged to this project to date.\n\n" +
                "WHY IT MATTERS:\nTracks actual drafting effort consumed versus budget.\n\n" +
                "HOW IT IS CALCULATED:\nSum of all labor hours posted to drafting labor codes in Deltek for this project."
        };
        d["PmTools_DraftPercent"] = new FinancialMetricDefinition
        {
            Key = "PmTools_DraftPercent", Category = "PM",
            DisplayName = "Drafting % Used",
            Description =
                "WHAT:\nShare of the drafting hour budget consumed so far.\n\n" +
                "WHY IT MATTERS:\nHighlights drafting-heavy projects that may exhaust production capacity before completion.\n\n" +
                "HOW IT IS CALCULATED:\nDrafting Hours Spent / Drafting Budget. A dash when the job has no drafting budget."
        };
        d["PmTools_DraftRemaining"] = new FinancialMetricDefinition
        {
            Key = "PmTools_DraftRemaining", Category = "PM",
            DisplayName = "Remaining Drafting Hours",
            Description =
                "WHAT:\nDrafting hours still available before the budget is exhausted.\n\n" +
                "WHY IT MATTERS:\nA negative value means the project is already over its drafting budget. Values below 15% of budget trigger an At Risk flag.\n\n" +
                "HOW IT IS CALCULATED:\nDrafting Budget - Drafting Hours Spent. A job with no drafting budget shows \"no budget\": it has nothing remaining and is not over."
        };
        // PmTools_ChkHrs removed — Checking merged into Engineering
        d["PmTools_InspHrs"] = new FinancialMetricDefinition
        {
            Key = "PmTools_InspHrs", Category = "PM",
            DisplayName = "Inspection Hours",
            Description =
                "WHAT:\nHours charged to the site inspection labor code on this project (the Overview, PM Tools and Analytics read the same code).\n\n" +
                "WHY IT MATTERS:\nInspection hours indicate Construction Administration workload and can signal scope creep if unusually high.\n\n" +
                $"HOW IT IS CALCULATED:\nSum of regular, overtime and special overtime hours posted to LaborCode {LaborCodes.Inspection} in Deltek, rejected entries left out.",
            Formula = $"SUM(RegHrs + OvtHrs + SpecialOvtHrs) WHERE LaborCode = {LaborCodes.Inspection}"
        };
        // The one Delivery Risk entry (row 10464; DeliveryConfidence is its alias). The thresholds are read from
        // AnalyticsThresholds, the constants DeliveryConfidenceCalculator uses, so the text cannot drift from the badge.
        d["PmTools_DeliveryRisk"] = new FinancialMetricDefinition
        {
            Key = "PmTools_DeliveryRisk", Category = "PM",
            DisplayName = "Delivery Risk",
            Description =
                "WHAT:\nA four-level rating of whether a project's hours are running ahead of its billing.\n\n" +
                "WHY IT MATTERS:\nProvides an at-a-glance signal for PMs to identify which projects are drifting toward overrun before it becomes a financial problem.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Hours used % = (engineering + drafting hours) ÷ (engineering + drafting budget); billed % = (fee billed + unposted invoices) ÷ total fee; gap = hours used % − billed %.\n" +
                $"Critical  the gap is more than {AnalyticsThresholds.DeliveryCriticalGapThreshold * 100:0} percentage points.\n" +
                $"At Risk  the gap is more than {AnalyticsThresholds.DeliveryGapThreshold * 100:0} percentage points.\n" +
                $"Watch  remaining engineering hours are below {AnalyticsThresholds.WatchRemainingFraction * 100:0}% of the total budgeted hours (engineering + drafting).\n" +
                "High Confidence  none of the above conditions apply.\n" +
                "No budget  the project has no hours budget (no fixed fee and no hourly tasks in Deltek to make one from; its Total Fee can still show what has been billed), so it is not rated: it has no colour and is left out of the counts and of the total they are shares of."
        };
        d["PmTools_CapacityRisk"] = new FinancialMetricDefinition
        {
            Key = "PmTools_CapacityRisk", Category = "PM",
            DisplayName = "Capacity Risk",
            Description =
                "WHAT:\nA ranked view of projects by how much of their engineering or drafting budget has been consumed.\n\n" +
                "WHY IT MATTERS:\nHelps resource managers spot which projects are drawing down team capacity fastest, enabling proactive reallocation before budgets are exhausted.\n\n" +
                "HOW IT IS CALCULATED:\nProjects are sorted by remaining hours (ascending). Risk status: Over budget = remaining < 0; At risk = remaining < 15% of budget; Healthy = otherwise; No budget = the project has none, so it is not rated."
        };

        d["PmTools_Fee"] = new FinancialMetricDefinition
        {
            Key = "PmTools_Fee", Category = "PM",
            DisplayName = "Fee",
            Description =
                "WHAT:\nThe total project fee — fixed contract amount plus the work billed by the hour, plus anything billed past those two.\n\n" +
                "WHY IT MATTERS:\nThis is the number all budget, billing, and profitability metrics are measured against. It reflects the true project value, not just the original contract.\n\n" +
                "HOW IT IS CALCULATED:\nFixed fee from Deltek (PR.Fee) plus the invoices on tasks that carry no fee of their own, or the amount billed to date when that is higher."
        };
        // PmTools_PercentBilled ("% Fee Billed") is PercentBilled (Definitions.Core.cs): PmProjectRow shows
        // (billed + unposted) / TotalFee, as the Overview does. An alias in FinancialMetricDefinitions.Aliases (row 10464).
        d["PmTools_Unbilled"] = new FinancialMetricDefinition
        {
            Key = "PmTools_Unbilled", Category = "PM",
            DisplayName = "Unbilled Fee",
            Description =
                "WHAT:\nThe dollar amount of the contracted fee that has not yet been invoiced.\n\n" +
                "WHY IT MATTERS:\nRepresents the remaining revenue opportunity on this project. It is never below zero: billing past the fee is part of the total fee.\n\n" +
                "HOW IT IS CALCULATED:\nFee − Fee Billed.",
            Formula = "Fee - Fee Billed"
        };
        d["PmTools_FeePerHours"] = new FinancialMetricDefinition
        {
            Key = "PmTools_FeePerHours", Category = "PM",
            DisplayName = "Fee / Hours",
            Description =
                "WHAT:\nThe total fee divided by the engineering (with checking) and drafting hours charged. Inspection and other hours are not in it.\n\n" +
                "WHY IT MATTERS:\nShows the effective hourly rate implied by the project's fee and effort to date. A declining value over time signals scope creep or underestimated effort. Compare against the firm's target billing rate.\n\n" +
                "HOW IT IS CALCULATED:\nFee ÷ (Eng Hrs + Draft Hrs); checking is part of Eng Hrs. A dash if none have been logged. " + Kor.Operations.PMTools.HistoricalProjectRow.RateRule,
            Formula = "Fee / (Eng Hrs + Draft Hrs)"
        };
        d["PmTools_BilledPerHours"] = new FinancialMetricDefinition
        {
            Key = "PmTools_BilledPerHours", Category = "PM",
            DisplayName = "Billed / Hours",
            Description =
                "WHAT:\nThe total fee billed to date divided by ALL hours charged to the project, including non-billable time.\n\n" +
                "WHY IT MATTERS:\nReveals the true revenue per hour of effort — including the inspection, administration and other hours that Fee/Hrs leaves out. A large gap between Fee/Hrs and Billed/Hrs means those hours are large, or that much of the fee is not billed yet.\n\n" +
                // Row 10464 (fin-r2g): the screens show BilledPerHoursWithUnposted (FinancialsService), so the HOW states that figure.
                "HOW IT IS CALCULATED:\nThe job's invoices in Deltek (LedgerAR), including any not yet posted, ÷ (Eng + Draft + Chk + Insp + DocPrep + Gen + Admin + NonBill hours). A dash if no hours have been logged. " + Kor.Operations.PMTools.HistoricalProjectRow.RateRule + "\n\n" +
                "NOTE:\nItalic + amber when some of the invoices are in a month Deltek has not posted for the job yet. The figure does not change when it is posted.",
            Formula = "(Fee Billed + Unposted Fee Billed) / (all 8 labor code hours)"
        };
        d["PmTools_DraftingMgr"] = new FinancialMetricDefinition
        {
            Key = "PmTools_DraftingMgr", Category = "PM",
            DisplayName = "Drafting Manager",
            Description =
                "WHAT:\nThe drafting manager assigned to this project in Deltek Vantagepoint.\n\n" +
                "WHY IT MATTERS:\nIdentifies who is responsible for managing production resources on this project.\n\n" +
                "HOW IT IS CALCULATED:\nFrom ProjectCustomTabFields.CustDraftingManager joined to EMMain for the display name."
        };
    }
}
