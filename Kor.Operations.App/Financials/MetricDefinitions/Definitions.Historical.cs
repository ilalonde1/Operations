#nullable enable
using System.Collections.Generic;

namespace Kor.Operations.Financials;

internal static partial class FinancialMetricDefinitions
{
    private static void AddHistoricalMetrics(Dictionary<string, FinancialMetricDefinition> d)
    {
        // ── Analytics & Insights (the Historical window; Category shown in the KPI Dictionary) ──
        d["Hist_Wbs1"] = new FinancialMetricDefinition
        {
            Key = "Hist_Wbs1", Category = "Analytics & Insights",
            DisplayName = "Project #",
            Description = "The project number in Deltek."
        };
        d["Hist_Name"] = new FinancialMetricDefinition
        {
            Key = "Hist_Name", Category = "Analytics & Insights",
            DisplayName = "Project Name",
            Description = "The project's name in Deltek."
        };
        d["Hist_PM"] = new FinancialMetricDefinition
        {
            Key = "Hist_PM", Category = "Analytics & Insights",
            DisplayName = "Project Manager",
            Description = "Project manager assigned in Deltek."
        };
        d["Hist_Phase"] = new FinancialMetricDefinition
        {
            Key = "Hist_Phase", Category = "Analytics & Insights",
            DisplayName = "Phase",
            Description = "The project's current phase in Deltek (SD, DD, CD, CA)."
        };
        d["Hist_Status"] = new FinancialMetricDefinition
        {
            Key = "Hist_Status", Category = "Analytics & Insights",
            DisplayName = "Status",
            Description = "The project's status in Deltek: A is Active, I is Inactive, D is Dormant. Any other code is shown as Deltek holds it."
        };
        d["Hist_OpenDate"] = new FinancialMetricDefinition
        {
            Key = "Hist_OpenDate", Category = "Analytics & Insights",
            DisplayName = "Opened",
            Description = "Date the project was opened in Deltek."
        };
        d["Hist_CloseDate"] = new FinancialMetricDefinition
        {
            Key = "Hist_CloseDate", Category = "Analytics & Insights",
            DisplayName = "Closed",
            Description = "Date the project was closed in Deltek. Blank if still active."
        };
        // Hist_Fee and Hist_PctBilled are the same metrics as PmTools_Fee and PercentBilled (Analytics shows TotalFee and
        // PercentBilledWithUnposted, as the Overview does): aliases in FinancialMetricDefinitions.Aliases (row 10464).
        d["Hist_EngHrs"] = new FinancialMetricDefinition
        {
            Key = "Hist_EngHrs", Category = "Analytics & Insights",
            DisplayName = "Eng Hrs",
            Description = "Total engineering hours charged to the project. Includes checking hours (time codes 10 and 30).",
            Formula = "SUM(RegHrs + OvtHrs + SpecialOvtHrs) WHERE LaborCode IN (10, 30)"
        };
        d["Hist_DraftHrs"] = new FinancialMetricDefinition
        {
            Key = "Hist_DraftHrs", Category = "Analytics & Insights",
            DisplayName = "Draft Hrs",
            Description = "Total drafting hours charged to the project (time code 20).",
            Formula = "SUM(RegHrs + OvtHrs + SpecialOvtHrs) WHERE LaborCode = 20"
        };
        d["Hist_TotalHrs"] = new FinancialMetricDefinition
        {
            Key = "Hist_TotalHrs", Category = "Analytics & Insights",
            DisplayName = "Total",
            Description = "Sum of engineering + drafting hours.",
            Formula = "Eng Hrs + Draft Hrs"
        };
        d["Hist_EngPct"] = new FinancialMetricDefinition
        {
            Key = "Hist_EngPct", Category = "Analytics & Insights",
            DisplayName = "Eng %",
            Description = "Engineering hours as a percentage of total (eng + draft).",
            Formula = "Eng Hrs / (Eng Hrs + Draft Hrs)"
        };
        d["Hist_DraftPct"] = new FinancialMetricDefinition
        {
            Key = "Hist_DraftPct", Category = "Analytics & Insights",
            DisplayName = "Draft %",
            Description = "Drafting hours as a percentage of total (eng + draft).",
            Formula = "Draft Hrs / (Eng Hrs + Draft Hrs)"
        };
        d["Hist_FeePerHr"] = new FinancialMetricDefinition
        {
            Key = "Hist_FeePerHr", Category = "Analytics & Insights",
            DisplayName = "Fee/Hr",
            Description = "Total fee (billed or not yet) divided by the engineering and drafting hours logged so far. A dash when there are no hours. " + Kor.Operations.PMTools.HistoricalProjectRow.RateRule + " The same rule holds for Net$/Hr, for the $/Hr and Net$/Hr of Fee Bands, Construction Type and YoY Trend, and for the Med $/Hr of the first two; their \"No rate\" columns count the jobs left out (a job with no production hours has no rate either and is not counted there).",
            Formula = "Fee / (Eng Hrs + Draft Hrs)"
        };
        d["Hist_EstEngBgt"] = new FinancialMetricDefinition
        {
            Key = "Hist_EstEngBgt", Category = "Analytics & Insights",
            DisplayName = "Est Eng Budget",
            Description =
                "Estimated engineering hours for this project, shown in purple.\n\n" +
                "By default: the formula — (Fee / Target) × (Combined rate / Engineering rate). The fee here is the fixed fee plus the work billed by the hour, without anything billed past those two.\n" +
                "In peer mode (the Financials budget mode): the median eng hours from similar completed projects (3 or more similar closed projects with fee within ±15% (±30% when fewer than 3 are found), best match on construction type, category and phase, the 8 closest in fee), and the formula where fewer than 3 are found.\n\n" +
                "Compare to actual Eng Hrs to see how accurate the estimate is. The Eng Δ column shows the difference.",
            Formula = "(Fee / Target) × (Combined / EngRate); in peer mode: peer median"
        };
        d["Hist_EstDraftBgt"] = new FinancialMetricDefinition
        {
            Key = "Hist_EstDraftBgt", Category = "Analytics & Insights",
            DisplayName = "Est Draft Budget",
            Description =
                "Estimated drafting hours for this project, shown in purple.\n\n" +
                "By default: the formula — (Fee / Target) × (Combined rate / Drafting rate). The fee here is the fixed fee plus the work billed by the hour, without anything billed past those two.\n" +
                "In peer mode (the Financials budget mode): the median draft hours from similar completed projects (3 or more similar closed projects with fee within ±15% (±30% when fewer than 3 are found), best match on construction type, category and phase, the 8 closest in fee), and the formula where fewer than 3 are found.\n\n" +
                "Compare to actual Draft Hrs to see how accurate the estimate is. The Draft Δ column shows the difference.",
            Formula = "(Fee / Target) × (Combined / DraftRate); in peer mode: peer median"
        };
        d["Hist_EngDelta"] = new FinancialMetricDefinition
        {
            Key = "Hist_EngDelta", Category = "Analytics & Insights",
            DisplayName = "Eng Δ",
            Description =
                "Estimated eng budget minus actual eng hours.\n\n" +
                "Positive = estimate was higher than reality (conservative).\n" +
                "Negative = actual hours exceeded the estimate (under-predicted).",
            Formula = "Est Eng Budget − Eng Hrs"
        };
        d["Hist_DraftDelta"] = new FinancialMetricDefinition
        {
            Key = "Hist_DraftDelta", Category = "Analytics & Insights",
            DisplayName = "Draft Δ",
            Description =
                "Estimated draft budget minus actual draft hours.\n\n" +
                "Positive = estimate was higher than reality (conservative).\n" +
                "Negative = actual hours exceeded the estimate (under-predicted).",
            Formula = "Est Draft Budget − Draft Hrs"
        };

        // ── Historical: PM Performance Summary ──
        d["Hist_PM_Pm"] = new FinancialMetricDefinition
        {
            Key = "Hist_PM_Pm", Category = "Analytics & Insights",
            DisplayName = "PM Summary Row",
            Description = "One row per project manager: aggregated metrics across all visible projects for this PM. Filters (Status, Data, Search) are applied before grouping. Jobs with no manager in Deltek are the last row, \"No manager named\": in the totals, not graded, and in no one's rank or median."
        };
        d["Hist_PM_ProjectCount"] = new FinancialMetricDefinition
        {
            Key = "Hist_PM_ProjectCount", Category = "Analytics & Insights",
            DisplayName = "Project Count",
            Description = "Number of projects assigned to this PM (after filters)."
        };
        d["Hist_PM_TotalFee"] = new FinancialMetricDefinition
        {
            Key = "Hist_PM_TotalFee", Category = "Analytics & Insights",
            DisplayName = "Total Fee",
            // Row 10464 (fin-r2g): the one text of every grouped Total Fee column in Analytics (PM, drafting manager, fee
            // band, construction type, year); a project's own Total Fee is Hist_Fee (an alias of PmTools_Fee).
            Description = "Sum of the Total Fee (fixed fee + hourly work, plus anything billed past those two) of the projects in this row: one project manager, drafting manager, fee band, construction type or year, after the filters.",
            Formula = "SUM(project Total Fee) over the row's projects"
        };
        d["Hist_PM_FeePerHr"] = new FinancialMetricDefinition
        {
            Key = "Hist_PM_FeePerHr", Category = "Analytics & Insights",
            DisplayName = "Fee/Hr (PM)",
            Description = Kor.Operations.PMTools.HistoricalProjectRow.HoursIncompleteRule + " Total fee ÷ total production hours (eng + draft) across this manager's other projects. It is shown, not scored: it credits fees not billed yet. The score's revenue part ranks Billed Per Hour, the invoices to date ÷ the same hours. Its estimation part counts closed jobs only; a manager with no closed job that has an estimate gets the neutral 50. Both hold for drafting managers too, on drafting hours for the estimate.",
            Formula = "SUM(Fee) / SUM(EngHrs + DraftHrs)"
        };

        // ── Historical: A/R Aging ──
        d["Hist_ArTotal"] = new FinancialMetricDefinition
        {
            Key = "Hist_ArTotal", Category = "Analytics & Insights",
            DisplayName = "Project AR Outstanding",
            Description = "Total outstanding accounts receivable for this project (the firm-wide figure is AR Outstanding on the Executive Summary) — sum of all unpaid invoice balances where absolute balance is greater than $0.004.",
            Formula = "SUM(AR.InvBalanceSourceCurrency) WHERE ABS(balance) > 0.004"
        };
        d["Hist_ArCurrent"] = new FinancialMetricDefinition
        {
            Key = "Hist_ArCurrent", Category = "Analytics & Insights",
            DisplayName = "AR Current (0-30 days)",
            Description = "AR balance for invoices up to 30 days old. Days are counted from the invoice date: no open invoice in Deltek has a due date (one that had would be counted from it).",
            Formula = "SUM(InvBalance) WHERE DATEDIFF(day, DueDate, today) <= 30"
        };
        d["Hist_Ar31To60"] = new FinancialMetricDefinition
        {
            Key = "Hist_Ar31To60", Category = "Analytics & Insights",
            DisplayName = "AR 31-60 days",
            Description = "AR balance for invoices 31-60 days old. Days are counted from the invoice date: no open invoice in Deltek has a due date (one that had would be counted from it).",
            Formula = "SUM(InvBalance) WHERE DATEDIFF 31-60"
        };
        d["Hist_Ar61To90"] = new FinancialMetricDefinition
        {
            Key = "Hist_Ar61To90", Category = "Analytics & Insights",
            DisplayName = "AR 61-90 days",
            Description = "AR balance for invoices 61-90 days old. Days are counted from the invoice date: no open invoice in Deltek has a due date (one that had would be counted from it). Collection risk increases significantly at this tier.",
            Formula = "SUM(InvBalance) WHERE DATEDIFF 61-90"
        };
        d["Hist_Ar90Plus"] = new FinancialMetricDefinition
        {
            Key = "Hist_Ar90Plus", Category = "Analytics & Insights",
            DisplayName = "AR 90+ days",
            Description = "AR balance for invoices over 90 days old. Days are counted from the invoice date: no open invoice in Deltek has a due date (one that had would be counted from it). High collection risk — may indicate disputes or billing quality issues.",
            Formula = "SUM(InvBalance) WHERE DATEDIFF > 90"
        };

        // ── Historical: supplier costs ──
        d["Hist_SubCost"] = new FinancialMetricDefinition
        {
            Key = "Hist_SubCost", Category = "Analytics & Insights",
            DisplayName = "Supplier Costs",
            Description = "What suppliers have cost this project, in CAD: the project's expense lines (accounts 5000 to 8999) in Deltek's ledgers. Supplier invoices and staff expense claims: legal, travel, consultants, printing and others.\n\nLeft out: sales tax, refunds to clients, bad debt, KOR's own plotting, and the second copy Deltek keeps of a cost on a USA job.\n\n" + FinancialCaveats.AssumeSupplierCostOnJobs,
            Formula = "SUM(LedgerAP + LedgerEX + LedgerMisc Amount) on accounts 5000-8999 except 5070, 5080, 6070, 6930; lines posted to the GL, and the history loaded at Deltek's start (HE); no unit charges (UN); USA jobs x USD to CAD rate"
        };
        d["Hist_SubPctOfFee"] = new FinancialMetricDefinition
        {
            Key = "Hist_SubPctOfFee", Category = "Analytics & Insights",
            DisplayName = "Supplier % of Fee",
            Description = "Supplier costs as a percentage of total project fee.",
            Formula = "Supplier Costs / Total Fee"
        };

        // ── Historical: Full labor code breakdown ──
        // Hist_ChkHrs removed — Checking merged into Engineering
        // Hist_InspHrs is the same metric as PmTools_InspHrs (both LaborCodes.Inspection): an alias (row 10464).
        d["Hist_TotalInspections"] = new FinancialMetricDefinition
        {
            Key = "Hist_TotalInspections", Category = "Analytics & Insights",
            DisplayName = "Total Inspections",
            Description = "Days with inspection time charged to this project: each date on which someone charged inspection time counts once.\n\nTwo inspectors on the same site on the same day count as one day. Entries with no hours, rejected entries and future-dated entries are not counted.",
            Formula = "COUNT(DISTINCT TransDate) WHERE LaborCode = 40 AND hours > 0 AND not rejected AND TransDate <= today"
        };
        d["Hist_LastMonthInspections"] = new FinancialMetricDefinition
        {
            Key = "Hist_LastMonthInspections", Category = "Analytics & Insights",
            DisplayName = "Inspections Last Month",
            Description = "Days with inspection time charged to this project in the previous calendar month.\n\nUseful for tracking current inspection activity on active projects. Resets on the 1st of each month.",
            Formula = "COUNT(DISTINCT TransDate) WHERE LaborCode = 40 AND hours > 0 AND not rejected AND TransDate in previous calendar month"
        };
        d["Hist_InspectionsIncluded"] = new FinancialMetricDefinition
        {
            Key = "Hist_InspectionsIncluded", Category = "Analytics & Insights",
            DisplayName = "Inspections Included",
            Description = "Inspections included in the fee, from the project's Deltek record; Unlimited or Not set when Deltek says so.",
            Formula = "ProjectCustomTabFields.CustInspectionsIncludedinFee (project level): 99999 or more = Unlimited, 0 or empty = Not set"
        };
        d["Hist_InspectionsLeft"] = new FinancialMetricDefinition
        {
            Key = "Hist_InspectionsLeft", Category = "Analytics & Insights",
            DisplayName = "Inspections Left",
            Description = "Included minus inspections done (days with inspection time charged).\n\nBlank when the fee includes Unlimited inspections or none are set; negative when more have been done than the fee includes.",
            Formula = "Inspections Included - Total Inspections"
        };
        d["Hist_DocPrepHrs"] = new FinancialMetricDefinition
        {
            Key = "Hist_DocPrepHrs", Category = "Analytics & Insights",
            DisplayName = "Doc Prep Hours",
            Description = "Hours charged to document preparation labor code (time code 50).",
            Formula = "SUM(RegHrs + OvtHrs + SpecialOvtHrs) WHERE LaborCode = 50"
        };
        d["Hist_GenHrs"] = new FinancialMetricDefinition
        {
            Key = "Hist_GenHrs", Category = "Analytics & Insights",
            DisplayName = "General Hours",
            Description = "Hours charged to general labor code (time code 60). Coordination, meetings, etc.",
            Formula = "SUM(RegHrs + OvtHrs + SpecialOvtHrs) WHERE LaborCode = 60"
        };
        d["Hist_AdminHrs"] = new FinancialMetricDefinition
        {
            Key = "Hist_AdminHrs", Category = "Analytics & Insights",
            DisplayName = "Admin Hours",
            Description = "Hours charged to admin labor code (time code 70).",
            Formula = "SUM(RegHrs + OvtHrs + SpecialOvtHrs) WHERE LaborCode = Admin (70)"
        };
        d["Hist_NonBillHrs"] = new FinancialMetricDefinition
        {
            Key = "Hist_NonBillHrs", Category = "Analytics & Insights",
            DisplayName = "Non-Billable Hours",
            Description = "Hours charged to non-billable labor code (time code 80).",
            Formula = "SUM(RegHrs + OvtHrs + SpecialOvtHrs) WHERE LaborCode = NonBillable (80)"
        };
        d["Hist_TotalAllHrs"] = new FinancialMetricDefinition
        {
            Key = "Hist_TotalAllHrs", Category = "Analytics & Insights",
            DisplayName = "All Hours",
            Description = "Total hours across all 8 time codes: engineering, drafting, checking, inspection, document preparation, general, admin and non-billable.",
            Formula = "SUM(RegHrs + OvtHrs + SpecialOvtHrs) — all labor codes"
        };
        d["Hist_BillablePct"] = new FinancialMetricDefinition
        {
            Key = "Hist_BillablePct", Category = "Analytics & Insights",
            DisplayName = "Project Billable %",
            // Row 10574, item 10 (measured on live Deltek, 22 Dec 2026): exactly 100% on 2,232 of the 2,239 jobs shown; 22 of 460,008 hours are on codes 70 or 80.
            Description = "The share of a project's own hours that are NOT on labor codes 70 (Admin) or 80 (Non-Billable): hours on every other labor code ÷ all hours booked to the job (a person's share over a period is Billable % on Staff Utilization).\n\nAnalytics lists client jobs only, and staff book almost no admin or non-billable time to a client job (that time goes to the overhead numbers, which are not listed), so this reads at or near 100% on almost every job, and on every fee band and year. It does not tell one job from another; a job well under 100% has admin or non-billable hours booked to it.",
            Formula = "SUM(hrs on the job with LaborCode NOT IN (70,80)) / SUM(all hrs on the job)"
        };
    }
}
