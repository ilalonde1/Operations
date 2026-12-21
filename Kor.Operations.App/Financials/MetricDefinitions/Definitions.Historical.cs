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
            Description = "Deltek WBS1 project number."
        };
        d["Hist_Name"] = new FinancialMetricDefinition
        {
            Key = "Hist_Name", Category = "Analytics & Insights",
            DisplayName = "Project Name",
            Description = "Project name from Deltek PR table."
        };
        d["Hist_PM"] = new FinancialMetricDefinition
        {
            Key = "Hist_PM", Category = "Analytics & Insights",
            DisplayName = "Project Manager",
            Description = "Project manager assigned in Deltek (PR.ProjMgr → EMMain name)."
        };
        d["Hist_Phase"] = new FinancialMetricDefinition
        {
            Key = "Hist_Phase", Category = "Analytics & Insights",
            DisplayName = "Phase",
            Description = "Current project phase from ProjectCustomTabFields.CustProjectPhase (SD, DD, CD, CA)."
        };
        d["Hist_Status"] = new FinancialMetricDefinition
        {
            Key = "Hist_Status", Category = "Analytics & Insights",
            DisplayName = "Status",
            Description = "Deltek PR.Status — typically 'A' (Active) or 'I'/'C' (Inactive/Closed)."
        };
        d["Hist_OpenDate"] = new FinancialMetricDefinition
        {
            Key = "Hist_OpenDate", Category = "Analytics & Insights",
            DisplayName = "Opened",
            Description = "Date the project was opened in Deltek (PR.OpenDate)."
        };
        d["Hist_CloseDate"] = new FinancialMetricDefinition
        {
            Key = "Hist_CloseDate", Category = "Analytics & Insights",
            DisplayName = "Closed",
            Description = "Date the project was closed in Deltek (PR.CloseDate). Blank if still active."
        };
        d["Hist_Fee"] = new FinancialMetricDefinition
        {
            Key = "Hist_Fee", Category = "Analytics & Insights",
            DisplayName = "Fee",
            Description = "Total project fee from Deltek PR.Fee.",
            Formula = "PR.Fee"
        };
        d["Hist_PctBilled"] = new FinancialMetricDefinition
        {
            Key = "Hist_PctBilled", Category = "Analytics & Insights",
            DisplayName = "% Billed",
            Description = "Percentage of the fee that has been billed to date.",
            Formula = "SUM(PRSummaryMain.BilledFee else Revenue) / PR.Fee"
        };
        d["Hist_EngHrs"] = new FinancialMetricDefinition
        {
            Key = "Hist_EngHrs", Category = "Analytics & Insights",
            DisplayName = "Eng Hrs",
            Description = "Total engineering hours charged to the project. Includes checking hours (LaborCode 10 + 30).",
            Formula = "SUM(RegHrs + OvtHrs + SpecialOvtHrs) WHERE LaborCode IN (10, 30)"
        };
        d["Hist_DraftHrs"] = new FinancialMetricDefinition
        {
            Key = "Hist_DraftHrs", Category = "Analytics & Insights",
            DisplayName = "Draft Hrs",
            Description = "Total drafting hours charged to the project (tkDetail.LaborCode = 20).",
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
            Description = "Engineering hours as a percentage of total (eng + draft). The peer-based budget uses actual splits from similar projects.",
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
            Description = "Effective billing rate — fee divided by total eng + draft hours.",
            Formula = "Fee / (Eng Hrs + Draft Hrs)"
        };
        d["Hist_EstEngBgt"] = new FinancialMetricDefinition
        {
            Key = "Hist_EstEngBgt", Category = "Analytics & Insights",
            DisplayName = "Est Eng Budget",
            Description =
                "Estimated engineering hours for this project, shown in purple.\n\n" +
                "Primary: Peer-based — median eng hours from similar completed projects (3 or more similar closed projects with fee within ±15% (±30% when fewer than 3 are found), best match on construction type, category and phase, the 8 closest in fee).\n" +
                "Fallback: Formula — (Fee / Target) × (Combined / EngRate). Only used when fewer than 3 peers found.\n\n" +
                "Compare to actual Eng Hrs to see how accurate the estimate is. The Eng Δ column shows the difference.",
            Formula = "Primary: Peer median | Fallback: (Fee / Target) × (Combined / EngRate)"
        };
        d["Hist_EstDraftBgt"] = new FinancialMetricDefinition
        {
            Key = "Hist_EstDraftBgt", Category = "Analytics & Insights",
            DisplayName = "Est Draft Budget",
            Description =
                "Estimated drafting hours for this project, shown in purple.\n\n" +
                "Primary: Peer-based — median draft hours from similar completed projects (3 or more similar closed projects with fee within ±15% (±30% when fewer than 3 are found), best match on construction type, category and phase, the 8 closest in fee).\n" +
                "Fallback: Formula — (Fee / Target) × (Combined / DraftRate). Only used when fewer than 3 peers found.\n\n" +
                "Compare to actual Draft Hrs to see how accurate the estimate is. The Draft Δ column shows the difference.",
            Formula = "Primary: Peer median | Fallback: (Fee / Target) × (Combined / DraftRate)"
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
            DisplayName = "Project Manager",
            Description = "Aggregated metrics across all visible projects for this PM. Filters (Status, Data, Search) are applied before grouping."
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
            Description = "Sum of all project fees managed by this PM."
        };
        d["Hist_PM_FeePerHr"] = new FinancialMetricDefinition
        {
            Key = "Hist_PM_FeePerHr", Category = "Analytics & Insights",
            DisplayName = "Fee/Hr (PM)",
            Description = "Total fee ÷ total production hours (eng + draft) across all this PM's projects. Higher = more efficient use of production hours relative to fee.",
            Formula = "SUM(Fee) / SUM(EngHrs + DraftHrs)"
        };

        // ── Historical: A/R Aging ──
        d["Hist_ArTotal"] = new FinancialMetricDefinition
        {
            Key = "Hist_ArTotal", Category = "Analytics & Insights",
            DisplayName = "AR Outstanding",
            Description = "Total outstanding accounts receivable for this project — sum of all unpaid invoice balances where absolute balance is greater than $0.004.",
            Formula = "SUM(AR.InvBalanceSourceCurrency) WHERE ABS(balance) > 0.004"
        };
        d["Hist_ArCurrent"] = new FinancialMetricDefinition
        {
            Key = "Hist_ArCurrent", Category = "Analytics & Insights",
            DisplayName = "AR Current (0-30 days)",
            Description = "AR balance for invoices due within the last 30 days.",
            Formula = "SUM(InvBalance) WHERE DATEDIFF(day, DueDate, today) <= 30"
        };
        d["Hist_Ar31To60"] = new FinancialMetricDefinition
        {
            Key = "Hist_Ar31To60", Category = "Analytics & Insights",
            DisplayName = "AR 31-60 days",
            Description = "AR balance for invoices 31-60 days past due.",
            Formula = "SUM(InvBalance) WHERE DATEDIFF 31-60"
        };
        d["Hist_Ar61To90"] = new FinancialMetricDefinition
        {
            Key = "Hist_Ar61To90", Category = "Analytics & Insights",
            DisplayName = "AR 61-90 days",
            Description = "AR balance for invoices 61-90 days past due. Collection risk increases significantly at this tier.",
            Formula = "SUM(InvBalance) WHERE DATEDIFF 61-90"
        };
        d["Hist_Ar90Plus"] = new FinancialMetricDefinition
        {
            Key = "Hist_Ar90Plus", Category = "Analytics & Insights",
            DisplayName = "AR 90+ days",
            Description = "AR balance for invoices over 90 days past due. High collection risk — may indicate disputes or billing quality issues.",
            Formula = "SUM(InvBalance) WHERE DATEDIFF > 90"
        };

        // ── Historical: Subconsultant costs ──
        d["Hist_SubCost"] = new FinancialMetricDefinition
        {
            Key = "Hist_SubCost", Category = "Analytics & Insights",
            DisplayName = "Subconsultant Cost",
            Description = "Total accounts payable amounts posted to this project from Deltek apDetail.\n\nIncludes all AP line items — typically subconsultant invoices.",
            Formula = "SUM(apDetail.Amount)"
        };
        d["Hist_SubPctOfFee"] = new FinancialMetricDefinition
        {
            Key = "Hist_SubPctOfFee", Category = "Analytics & Insights",
            DisplayName = "Sub % of Fee",
            Description = "Subconsultant cost as a percentage of total project fee.\n\nHigh sub % projects need different budget assumptions — less in-house eng/draft effort per dollar of fee.",
            Formula = "SubCost / Fee"
        };

        // ── Historical: Full labor code breakdown ──
        // Hist_ChkHrs removed — Checking merged into Engineering
        d["Hist_InspHrs"] = new FinancialMetricDefinition
        {
            Key = "Hist_InspHrs", Category = "Analytics & Insights",
            DisplayName = "Inspection Hours",
            Description = "Hours charged to inspection labor code (LaborCode = 40).",
            Formula = "SUM(RegHrs + OvtHrs + SpecialOvtHrs) WHERE LaborCode = 40"
        };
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
            Description = "Hours charged to document preparation labor code (LaborCode = 50).",
            Formula = "SUM(RegHrs + OvtHrs + SpecialOvtHrs) WHERE LaborCode = 50"
        };
        d["Hist_GenHrs"] = new FinancialMetricDefinition
        {
            Key = "Hist_GenHrs", Category = "Analytics & Insights",
            DisplayName = "General Hours",
            Description = "Hours charged to general labor code (LaborCode = 60). Coordination, meetings, etc.",
            Formula = "SUM(RegHrs + OvtHrs + SpecialOvtHrs) WHERE LaborCode = 60"
        };
        d["Hist_AdminHrs"] = new FinancialMetricDefinition
        {
            Key = "Hist_AdminHrs", Category = "Analytics & Insights",
            DisplayName = "Admin Hours",
            Description = "Hours charged to admin labor code (LaborCode = 70).",
            Formula = "SUM(RegHrs + OvtHrs + SpecialOvtHrs) WHERE LaborCode = Admin (70)"
        };
        d["Hist_NonBillHrs"] = new FinancialMetricDefinition
        {
            Key = "Hist_NonBillHrs", Category = "Analytics & Insights",
            DisplayName = "Non-Billable Hours",
            Description = "Hours charged to non-billable labor code (LaborCode = 80).",
            Formula = "SUM(RegHrs + OvtHrs + SpecialOvtHrs) WHERE LaborCode = NonBillable (80)"
        };
        d["Hist_TotalAllHrs"] = new FinancialMetricDefinition
        {
            Key = "Hist_TotalAllHrs", Category = "Analytics & Insights",
            DisplayName = "All Hours",
            Description = "Total hours across all 8 labor codes (Eng + Draft + Chk + Insp + DocPrep + Gen + Admin + NonBill).",
            Formula = "SUM(RegHrs + OvtHrs + SpecialOvtHrs) — all labor codes"
        };
        d["Hist_BillablePct"] = new FinancialMetricDefinition
        {
            Key = "Hist_BillablePct", Category = "Analytics & Insights",
            DisplayName = "Billable %",
            Description = "Percentage of total hours that are on real billable projects.\n\nNon-billable = hours logged to overhead project numbers (99XXX — General Overhead, Vacation, Sick Leave, CPD, Stat Holidays, Business Development, etc.) OR hours with Admin/Non-Billable labor codes (70, 80).\n\nTotal hours includes everything. Low billable % means more time on overhead/admin vs revenue-generating project work.",
            Formula = "SUM(hrs on billable projects with LaborCode NOT IN (70,80)) / SUM(all hrs)"
        };
    }
}
