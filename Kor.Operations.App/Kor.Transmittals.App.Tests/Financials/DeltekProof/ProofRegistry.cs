#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// The proof registry (row 10473; Ian, 21 Dec: "I want this to be unimpeachable data. It HAS to be."). Every metric key of the KPI
/// dictionary is filed ONCE: under <see cref="Proofs"/>, with the figure groups <see cref="DeltekProofLiveTests"/> compares for it;
/// or under <see cref="Reasons"/>, with a reason a partner can read; or under <see cref="BeingRemoved"/>. An alias is not filed: it
/// is its canonical metric. It proves nothing itself: a name here is REGISTERED, and a metric is PROVED only when the result file
/// says its groups matched (<see cref="DeltekProofResult"/>).
/// </summary>
internal static class ProofRegistry
{
    private const string Ov = "1 Overview / {scope} / ", Ex = "2 Executive / {scope} / ", Fw = "2 Executive / firm-wide / ",
        Bi = "3 Billed P&L / {org} / ", Gl = "3 GL P&L / {org} / ", Cl = "4 Clients / ", Bd = "4 Clients / BD client card / ", Fo = "5 Forecast / {scope} / ",
        Pa = "6 Partner / {year} / {grid} / ", Py = "6 Partner / {year} / ", Pm = "8 PM Capacity / {scope} / ", Wm = "8 Workload Meeting / {scope} / ",
        Su = "8 Staff Utilization / {period} / ", Sh = "8 Staff hours detail / 12 weeks / ", An = "9 Analytics / project totals / ",
        Ps = "9 Analytics / PM Summary / ", Ds = "9 Analytics / DM Summary / ",
        Fb = "9 Analytics / Fee Bands / ", Ct = "9 Analytics / Construction Type / ", Yt = "9 Analytics / YoY Trend / ";   // item 2: the three tables

    /// <summary>Metric key to the figure groups that prove it, spelled as in proof-groups.txt.</summary>
    internal static readonly IReadOnlyDictionary<string, string[]> Proofs = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        // ---- Overview ----
        ["TotalFees"] = new[] { Ov + "Total Fees [$]" },
        ["TotalFeeBilled"] = new[] { Ov + "Total Fee Billed [$]", Ov + "Total Fee Billed, posted part [$]", Ov + AppFigures.SplitUsd, Ov + AppFigures.SplitCad, Ov + AppFigures.SplitClosing },
        ["TotalUnbilled"] = new[] { Ov + "Total Unbilled [$]" },
        ["PercentFeeUnbilled"] = new[] { Ov + "% Fee Unbilled [r]" },
        ["HoursSpent"] = new[] { Ov + "Hours Spent [h]" },
        ["HoursBudgeted"] = new[] { Ov + "Hours Budgeted [h]" },
        ["HoursRemaining"] = new[] { Ov + "Hours left [h]", Ov + "Hours over [h]", Ov + "Hours Remaining [h]" },   // the screen shows left and over; the net is in the text for Ask (2-21a)
        ["PercentHoursSpent"] = new[] { Ov + "% Hours Spent [r]" },
        ["TeamDaysRemaining"] = new[] { Ov + "Team Days Remaining [d]" },
        ["AvgFeePerFt2"] = new[] { Ov + "Average fee per square foot [$]" },
        ["PercentBilled"] = new[] { Ov + "grid % Billed [r]", Wm + "job % billed [r]", An + "every job, % Billed [r]" },
        ["ProjectMultiplier"] = new[] { Ov + "grid Multiplier [r]" },
        ["ProjectMargin"] = new[] { Ov + "grid Margin [r]" },
        ["ProjectProfit"] = new[] { Ov + "grid Profit [$]" },
        ["HealthyProjects"] = new[] { Ov + "High Confidence count [n]", Pm + "High Confidence [n]" },
        ["WatchProjects"] = new[] { Ov + "Watch count [n]", Pm + "Watch [n]" },
        ["AtRiskProjects"] = new[] { Ov + "At Risk count [n]", Pm + "At Risk [n]" },
        ["CriticalProjects"] = new[] { Ov + "Critical count [n]", Pm + "Critical [n]" },
        ["PortfolioDeliveryHealth"] = new[] { Ov + "High Confidence count [n]", Ov + "Watch count [n]", Ov + "At Risk count [n]", Ov + "Critical count [n]", Ex + "Portfolio Delivery Risk [n]" },
        ["PortfolioRiskExposure"] = new[] { Ov + "Risk Exposure fee [$]", Pm + "Risk exposure fee [$]" },
        ["Backlog"] = new[] { Ex + "Backlog by job [$]", Ex + "Backlog as shown [$0]" },
        ["RiskDrivers"] = new[] { Ov + "detail Risk Drivers listed [n]", Ov + AppFigures.DriverShares, Ov + AppFigures.DriverAmounts, Ov + AppFigures.DriverHours },
        ["HealthIndicators"] = new[] { Ov + "detail Burn Risk flag [n]", Ov + "detail Over Budget flag [n]", Ov + "detail Billed past the original fee flag [n]" },
        ["BurnRisk"] = new[] { Ov + "detail Burn Risk flag [n]" },
        ["Forecast_Trailing12"] = new[] { Fo + "Trailing 12 months [$]" },
        ["Forecast_Trailing3"] = new[] { Fo + "Trailing 3 months [$]" },
        ["Forecast_Backlog"] = new[] { Fo + "Backlog [$]" },
        ["Forecast_MonthsOfRunway"] = new[] { Fo + "Months of runway, KOR method [r]" },
        ["Forecast_Next3"] = new[] { Fo + "Next 3 months, KOR method [$]" },
        ["Forecast_Next12"] = new[] { Fo + "Next 12 months, KOR method [$]" },
        ["Client_PercentBilled"] = new[] { Cl + "grid % Billed [r]" },
        ["Client_Multiplier"] = new[] { Cl + "grid Multiplier [r]" },
        ["Client_Margin"] = new[] { Cl + "grid Margin [r]" },
        ["Client_Profit"] = new[] { Cl + "grid Profit [$]" },

        // ---- Executive Summary ----
        ["Exec_CashPosition"] = new[] { Fw + "Cash Position [$]", Fw + "Cash Position as shown [$0]", Fw + "Cash by account [$]", Fw + "Cash month-ends [$]", Fw + "Cash, not yet in the summary [$]" },
        ["Exec_Liquidity"] = new[] { Fw + "Liquidity as shown [$0]" },
        ["Exec_ArOutstanding"] = new[] { Fw + "AR Outstanding [$]", Fw + "AR Outstanding as shown [$0]", Fw + "AR by job, total [$]", Fw + "AR by invoice [$]" },
        ["Exec_ArOver60"] = new[] { Fw + "AR over 60 days [$]", Fw + "AR over 60 days as shown [$0]" },
        ["Exec_Backlog"] = new[] { Ex + "Backlog as shown [$0]", Ex + "Backlog by job [$]" },
        ["Exec_BillingsToDate"] = new[] { Ex + "Billings To Date as shown [$0]", Ex + "Billings by job [$]", Ex + "Billings by job, share [r]" },
        ["Exec_ProjectsOverBudget"] = new[] { Ex + "Projects Over Budget [n]", Ex + "Over budget by job, hours over [h]" },
        ["Exec_NetMultiplier"] = new[] { Fw + "Net Multiplier [r]", Fw + "Net Multiplier as shown [2dp]", Fw + "Net service revenue, 12 months [$]", Fw + "Direct labour cost, 12 months [$]" },
        ["Exec_NetProfit"] = new[] { Fw + "Labor Margin as shown [$0]" },
        ["Exec_GlNetIncome"] = new[] { Fw + "Net Income 12 months [$]", Fw + "Net Income as shown [$0]", Fw + "Net Income 12 months, revenue [$]", Fw + "Net Income 12 months, expenses [$]" },
        ["Exec_Dso"] = new[] { Fw + "Days Sales Outstanding [r]" },
        ["Exec_Utilization30"] = new[] { Fw + "Utilization [r]", Fw + "Utilization as shown [%1]", Fw + "Utilization billable hours [h]", Fw + "Utilization total hours [h]" },
        ["Exec_Billed3090"] = new[] { Ex + "Invoiced, latest period [$]", Ex + "Invoiced, last 3 periods [$]", Ex + "Invoiced trend [$]", Ex + "Collection exposure [r]" },
        ["Exec_ArOutstandingRecent"] = new[] { Ex + "AR Outstanding (Recent Months) as shown [$0]", Ex + "AR trend [$]" },
        ["Exec_CollectionExposure"] = new[] { Ex + "Collection exposure [r]", Ex + "AR of the jobs in scope [$]" },
        ["Alert_ArOver60"] = new[] { Fw + "Alert AR over 60 days [$0]" },
        ["Alert_ProjectsOverBudget"] = new[] { Ex + "Alert Projects Over Budget [n]" },
        ["Alert_BillingLaggingBurn"] = new[] { Ex + "Alert Billing Lagging Burn, shown or not [n]", Ex + "Alert Billing Lagging Burn, jobs listed [n]" },

        // ---- Billed P&L and GL P&L (the grid's column keys serve both tabs) ----
        ["Billed_Revenue"] = new[] { Bi + "card Revenue [$]", Bi + "Total Revenue by month [$]", Bi + "Revenue by account and month [$]" },
        ["Billed_Expenses"] = new[] { Bi + "card Expenses [$]", Bi + "Total Expenses by month [$]", Bi + "Expenses by account and month [$]" },
        ["Billed_Net"] = new[] { Bi + "card Net Income [$]", Bi + "Net Income by month [$]" },
        ["Billed_Margin"] = new[] { Bi + "card Net Margin [r]" },
        ["Billed_Reconciliation"] = new[] { Bi + "reconciliation, posted [$]", Bi + "reconciliation, difference [$]" },
        ["GlPnL_Table"] = new[] { "3 GL P&L / table opened [n]" },
        ["GlPnL_RevenuePeriod"] = new[] { Gl + "card Revenue [$]" },
        ["GlPnL_ExpensesPeriod"] = new[] { Gl + "card Expenses [$]" },
        ["GlPnL_NetIncomePeriod"] = new[] { Gl + "card Net Income [$]" },
        ["GlPnL_NetMarginPeriod"] = new[] { Gl + "card Net Margin [r]" },
        ["GlPnL_NetIncomeTrend"] = new[] { Gl + "Net Income by month [$]" },
        ["GlPnL_RevVsExpTrend"] = new[] { Gl + "Total Revenue by month [$]", Gl + "Total Expenses by month [$]" },
        ["GlPnL_LineItem"] = new[] { Gl + "lines by month [$]", Gl + "section totals by month [$]", Bi + "Revenue by account and month [$]", Bi + "Expenses by account and month [$]", Bi + "Other Income by account and month [$]" },
        ["GlPnL_PeriodColumn"] = new[] { Gl + "lines by month [$]", Gl + "section totals by month [$]", Bi + "Revenue by account and month [$]", Bi + "Expenses by account and month [$]", Bi + "Other Income by account and month [$]" },
        ["GlPnL_Current"] = new[] { Gl + "column Current [$]", Bi + "column Current [$]" },
        ["GlPnL_Prior"] = new[] { Gl + "column Prior [$]", Bi + "column Prior [$]" },
        ["GlPnL_MoM"] = new[] { Gl + "column MoM [$]", Bi + "column MoM [$]" },
        ["GlPnL_MoMPct"] = new[] { Gl + "column MoMPct [r]", Bi + "column MoMPct [r]" },
        ["GlPnL_YTD"] = new[] { Gl + "column YTD [$]", Bi + "column YTD [$]" },
        ["GlPnL_TTM"] = new[] { Gl + "column TTM [$]", Bi + "column TTM [$]" },
        ["GlPnL_PctOfRevenue"] = new[] { Gl + "column PctOfRevenue [r]", Bi + "column PctOfRevenue [r]" },

        // ---- Partner Financials ----
        ["BM_Label"] = new[] { Pa + "partner total [$]", Pa + "job label [n]" },   // the partner's name is its row's key; a job's label is compared whole (2-24)
        ["BM_Info"] = new[] { Pa + "partner info, projects [n]", Pa + "partner info, active months [n]" },
        ["BM_YoyDelta"] = new[] { Pa + "partner YoY [$]", Pa + "job YoY [$]" },
        ["BM_12MoTotal"] = new[] { Pa + "partner total [$]", Pa + "job total [$]" },
        ["BM_Trend"] = new[] { Pa + "partner months [$]", Pa + "job months [$]" },
        ["BM_TrendArrow"] = new[] { Pa + "partner trend arrow [n]", Pa + "job trend arrow [n]" },
        ["BM_LastMo"] = new[] { Pa + "partner last month [$]", Pa + "job last month [$]" },
        ["BM_2MoAgo"] = new[] { Pa + "partner month before [$]", Pa + "job month before [$]" },
        ["BM_Streak"] = new[] { Pa + "partner streak [n]", Pa + "job streak [n]" },
        ["BM_12MoChart"] = new[] { Py + "chart, billed by partner [$]" },
        ["BM_YoyChart"] = new[] { Pa + "partner YoY [$]", Py + "YoY last year by month [$]", Py + "YoY this year by month [$]", Py + "YoY last year total [$]", Py + "YoY this year total [$]" },
        ["BM_60MoChart"] = new[] { Py + "60-month chart totals [$]", Py + "60-month chart, by partner as shown [$0]" },
        ["BM_CombinedGrid"] = new[] { Pa + "partner months [$]", Pa + "job months [$]" },
        ["BM_CadGrid"] = new[] { Pa + "partner months [$]", Pa + "job months [$]" },
        ["BM_UsdGrid"] = new[] { Pa + "partner months [$]", Pa + "job months [$]" },

        // ---- PM Tools and the Workload Meeting ----
        ["PmTools_ActiveProjects"] = new[] { Pm + "Active projects [n]", Ov + "Projects [n]" },
        ["PmTools_AtRiskCritical"] = new[] { Pm + "At Risk [n]", Pm + "Critical [n]", Wm + "PM group at risk or critical [n]" },
        ["PmTools_EngHoursRemaining"] = new[] { Pm + "Eng hours remaining [h]", Pm + "Eng hours over [h]" },
        ["PmTools_DraftHoursRemaining"] = new[] { Pm + "Draft hours remaining [h]", Pm + "Draft hours over [h]" },
        ["PmTools_OverEngBudget"] = new[] { Pm + "Over eng budget [n]" },
        ["PmTools_FeeRemaining"] = new[] { Pm + "Fee remaining [$]" },
        ["PmTools_EngBudget"] = new[] { Ov + "grid Eng Budget [h]", Wm + "PM group eng budget [h]" },
        ["PmTools_EngHrs"] = new[] { Ov + "grid Eng hours [h]", Wm + "PM group eng hours [h]" },
        ["PmTools_EngPercent"] = new[] { Ov + "grid Eng % [r]", Pm + "capacity Eng % used [r]" },
        ["PmTools_EngRemaining"] = new[] { Ov + "capacity Eng remaining [h]", Pm + "capacity Eng remaining [h]" },
        ["PmTools_DraftBudget"] = new[] { Ov + "grid Draft Budget [h]", Wm + "PM group draft budget [h]" },
        ["PmTools_DraftHrs"] = new[] { Ov + "grid Draft hours [h]", Wm + "PM group draft hours [h]" },
        ["PmTools_DraftPercent"] = new[] { Ov + "grid Draft % [r]", Pm + "capacity Draft % used [r]" },
        ["PmTools_DraftRemaining"] = new[] { Ov + "capacity Draft remaining [h]", Pm + "capacity Draft remaining [h]" },
        ["PmTools_InspHrs"] = new[] { Ov + "grid Insp hours [h]", An + "every job, Insp hours [h]" },
        ["PmTools_DeliveryRisk"] = new[] { Ov + "capacity Delivery Risk level [n]", Pm + "capacity Delivery Risk level [n]" },
        ["PmTools_CapacityRisk"] = new[] { Pm + "capacity Eng risk status [n]", Pm + "capacity Draft risk status [n]" },
        ["PmTools_Fee"] = new[] { Ov + "grid Total Fee [$]", Wm + "job Fee [$]", An + "every job, Total Fee [$]" },
        ["PmTools_Unbilled"] = new[] { Wm + "PM group unbilled [$]" },
        ["PmTools_FeePerHours"] = new[] { Ov + "grid Fee/Hours [$]", Wm + "job Fee per hour [$]" },
        ["PmTools_BilledPerHours"] = new[] { Ov + "grid Billed/Hours [$]", Wm + "job Billed per hour [$]" },
        ["PmTools_DraftingMgr"] = new[] { Ov + "grid Drafting Manager [n]", An + "every job, Drafting Manager [n]" },

        // ---- Staff Utilization and its detail window ----
        ["StaffUtil_Trend"] = new[] { Su + "Trend arrow [n]" },
        ["StaffUtil_ThisWeek"] = new[] { Su + "This Week [h]" },
        ["StaffUtil_FourWkAvg"] = new[] { Su + "4-Wk Avg [h]" },
        ["StaffUtil_TwelveWkTotal"] = new[] { Su + "Period Total [h]" },
        ["StaffUtil_TwelveWkAvg"] = new[] { Su + "Period Avg [h]" },
        ["StaffUtil_Overtime"] = new[] { Su + "Overtime [h]" },
        ["StaffUtil_LaborCost"] = new[] { Su + "Labor Cost [$]" },
        ["StaffUtil_OvertimeCost"] = new[] { Su + "OT Cost [$]" },
        ["StaffUtil_CostPerBillableHr"] = new[] { Su + "Cost per billable hour [$]" },
        ["StaffUtil_BillablePct"] = new[] { Su + "Billable % [r]" },
        ["StaffUtil_Projects"] = new[] { Su + "Projects [n]" },
        ["StaffUtil_UtilizationPct"] = new[] { Su + "Utilization % [r]" },
        ["StaffUtil_Status"] = new[] { Su + "Status [n]" },
        ["StaffUtil_RegHrs"] = new[] { Sh + "job Regular [h]", Sh + "week Regular [h]" },
        ["StaffUtil_OvtHrs"] = new[] { Sh + "job Overtime [h]", Sh + "week Overtime [h]" },
        ["StaffUtil_PctOfTotal"] = new[] { Sh + "job % of total [r]" },
        ["StaffUtil_VsTarget"] = new[] { Sh + "week vs 37.5 Target [h]" },

        // ---- Analytics ----
        ["Hist_Wbs1"] = new[] { An + "every job, Project Name [n]" },   // its rows are the job numbers
        ["Hist_Name"] = new[] { An + "every job, Project Name [n]" },
        ["Hist_PM"] = new[] { An + "every job, Project Manager [n]", Ov + "grid Project Manager [n]" },
        ["Hist_Phase"] = new[] { An + "every job, Phase [n]" },
        ["Hist_Status"] = new[] { An + "every job, Status [n]" },
        ["Hist_OpenDate"] = new[] { An + "every job, Opened [n]" },
        ["Hist_CloseDate"] = new[] { An + "every job, Closed [n]" },
        ["Hist_EngHrs"] = new[] { An + "every job, Eng hours [h]" },
        ["Hist_DraftHrs"] = new[] { An + "every job, Draft hours [h]" },
        ["Hist_TotalHrs"] = new[] { An + "every job, Eng hours [h]", An + "every job, Draft hours [h]" },
        ["Hist_EngPct"] = new[] { An + "every job, Eng share [r]", Fb + "Eng share [r]", Ct + "Eng share [r]", Yt + "Eng share [r]" },
        ["Hist_DraftPct"] = new[] { An + "every job, Draft share [r]", Fb + "Draft share [r]", Ct + "Draft share [r]", Yt + "Draft share [r]" },
        ["Hist_FeePerHr"] = new[] { An + "every job, Fee per hour [$]", Fb + "Fee per hour [$]", Ct + "Fee per hour [$]", Yt + "Fee per hour [$]", Fb + "Net fee per hour [$]", Ct + "Net fee per hour [$]", Yt + "Net fee per hour [$]",
            Fb + "Median fee per hour [$]", Ct + "Median fee per hour [$]", Fb + "Jobs with no rate [n]", Ct + "Jobs with no rate [n]", Yt + "Jobs with no rate [n]" },
        ["Hist_EstEngBgt"] = new[] { An + "every job, Eng Budget, KOR method [h]" },
        ["Hist_EstDraftBgt"] = new[] { An + "every job, Draft Budget, KOR method [h]" },
        ["Hist_EngDelta"] = new[] { An + "every job, Eng Budget less hours [h]" },
        ["Hist_DraftDelta"] = new[] { An + "every job, Draft Budget less hours [h]" },
        ["Hist_PM_Pm"] = new[] { Ps + "Projects [n]", Ds + "Projects [n]" },   // its rows are the managers' names
        ["Hist_PM_ProjectCount"] = new[] { Ps + "Projects [n]", Ds + "Projects [n]", Fb + "Projects [n]", Ct + "Projects [n]", Yt + "Projects [n]" },
        ["Hist_PM_TotalFee"] = new[] { Ps + "Total Fee [$]", Ds + "Total Fee [$]", An + "Total Fee [$]", Fb + "Total Fee [$]", Ct + "Total Fee [$]", Yt + "Total Fee [$]", Yt + "Average fee [$]" },
        ["Hist_PM_FeePerHr"] = new[] { Ps + "Fee per hour [$]", Ds + "Fee per hour [$]" },
        ["Hist_ArTotal"] = new[] { An + "every job, AR [$]", Fb + "AR outstanding [$]", Ct + "AR outstanding [$]", Yt + "AR outstanding [$]" },
        ["Hist_ArCurrent"] = new[] { An + "every job, AR 0-30 [$]" },
        ["Hist_Ar31To60"] = new[] { An + "every job, AR 31-60 [$]" },
        ["Hist_Ar61To90"] = new[] { An + "every job, AR 61-90 [$]" },
        ["Hist_Ar90Plus"] = new[] { An + "every job, AR 90+ [$]" },
        ["Hist_SubCost"] = new[] { An + "every job, Sub cost [$]", Ov + "grid Supplier Costs [$]" },
        ["Hist_SubPctOfFee"] = new[] { An + "every job, Sub % of fee [r]", Ps + "Sub % of fee [r]", Ds + "Sub % of fee [r]", Fb + "Sub % of fee [r]", Ct + "Sub % of fee [r]", Yt + "Sub % of fee [r]" },
        ["Hist_TotalInspections"] = new[] { An + "every job, # Insp [n]", Ov + "grid # Insp [n]" },
        ["Hist_LastMonthInspections"] = new[] { An + "every job, # Insp last month [n]", Ov + "grid # Insp last month [n]" },
        ["Hist_InspectionsIncluded"] = new[] { Ov + "detail Inspections included [n]" },
        ["Hist_InspectionsLeft"] = new[] { Ov + "detail Inspections left [n]" },
        ["Hist_DocPrepHrs"] = new[] { An + "every job, Doc prep hours [h]" },
        ["Hist_GenHrs"] = new[] { An + "every job, General hours [h]" },
        ["Hist_AdminHrs"] = new[] { An + "every job, Admin hours [h]" },
        ["Hist_NonBillHrs"] = new[] { An + "every job, Non-billable hours [h]" },
        ["Hist_TotalAllHrs"] = new[] { An + "every job, All hours [h]" },
        ["Hist_BillablePct"] = new[] { An + "every job, Billable % [r]", Fb + "Billable % [r]", Yt + "Billable % [r]", Yt + "Firm billable % [r]" },

        // ---- Business Development's client card, read from Deltek ----
        ["Bd_LifetimeFee"] = new[] { Bd + "Lifetime Fee, contract fees [$]" },
        ["Bd_PriorWork"] = new[] { Bd + "flag Prior Work [n]" },
        ["Bd_RecommendFlag"] = new[] { Bd + "flag Recommend [n]" },
        ["Bd_GovernmentAgency"] = new[] { Bd + "flag Government Agency [n]" },
        ["Bd_CompetitorFlag"] = new[] { Bd + "flag Competitor [n]" },
    };

    /// <summary>Metric key to the reason it has no proof against Deltek, in one plain sentence. For Ian to accept or refuse.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Reasons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        // Saved by KOR, not kept by Deltek.
        ["PortfolioTrend"] = "KOR saves these counts once a day for the hot list and for all active jobs, and the chart shows the last save of each week. Deltek keeps no history of them, so past weeks cannot be rebuilt; today's counts are proved.",
        ["Exec_DeliveryRiskCriticalCount"] = "KOR saves this count once a day for the hot list and for all active jobs, and the trend shows the last save of each week. Deltek keeps no history of it, so past weeks cannot be rebuilt; today's count is proved.",
        // No figure behind the entry.
        ["DeliveryTrend"] = "The dictionary describes it, but no screen shows it.",
        ["Alert_BacklogDeclining"] = "The alert shows no figure: it says that no history of the backlog is loaded.",
        // Choices and buttons.
        ["GlPnL_DateRange"] = "It is the choice of dates, not a figure.",
        ["GlPnL_Org"] = "It is the choice of company, not a figure.",
        ["GlPnL_FlipSign"] = "It is a switch for how the signs are shown, not a figure.",
        ["GlPnL_HideZeros"] = "It is a switch that hides empty lines, not a figure.",
        ["GlPnL_Export"] = "It is the button that saves the table to Excel, not a figure.",
        ["BM_YearSelector"] = "It is the choice of year, not a figure.",
        ["BM_FxProvisional"] = "It is a badge about the US dollar rates: it shows whenever a US dollar amount is on the page, and says provisional while the rate of any year holding one is (the year is not closed, or no published rate applies). Nothing compares the badge itself. Deltek does not hold the rate: it is the accountants' final rate or the average of the Bank of Canada's daily rates, kept in KOR's own tables. What IS proved: the proof's side reads those two tables itself and applies the rule in its own code (Independent.Fx.cs), so every converted figure of the partner pages and the other screens is held to it; until the tables exist (KorTransmittals migration 017) a live run proves only the settled constants.",
        // Business Development, from KOR's own database or public sources.
        ["Bd_EngagementStage"] = "It is a stage KOR staff enter in the Business Development database; Deltek does not hold it.",
        ["Bd_WinRate"] = "It is worked out from the pursuits in KOR's Business Development database; Deltek does not hold them.",
        ["Bd_PursuitDuration"] = "It is worked out from the pursuits in KOR's Business Development database; Deltek does not hold them.",
        ["Bd_OpportunityStatus"] = "It is a status in KOR's Business Development database; Deltek does not hold it.",
        ["Bd_RelevanceScore"] = "It is KOR's own score for an opportunity in the Business Development database; Deltek does not hold it.",
        ["Bd_RelevanceTier"] = "It is KOR's own ranking of an opportunity in the Business Development database; Deltek does not hold it.",
        ["Bd_OpportunityDiscipline"] = "It is a label KOR gives to an opportunity in the Business Development database; Deltek does not hold it.",
        ["Bd_BuyerType"] = "It is a label KOR gives to an opportunity in the Business Development database; Deltek does not hold it.",
        ["Bd_IngestionRun"] = "It is the record of KOR's own search for new opportunities; Deltek does not hold it.",
        ["BdDashboard_OpenSeats"] = "It is a count from KOR's Business Development database; Deltek does not hold it.",
        ["BdDashboard_InBidWindow"] = "It is a count from KOR's Business Development database; Deltek does not hold it.",
        ["BdDashboard_Radar"] = "It is a count from KOR's Business Development database; Deltek does not hold it.",
        ["BdDashboard_LatestRfps"] = "It is a list from KOR's Business Development database; Deltek does not hold it.",
        ["BdDashboard_ForwardPipeline"] = "It is a list from KOR's Business Development database; Deltek does not hold it.",
        ["BdDashboard_OpenStructuralSeats"] = "It is a list from KOR's Business Development database; Deltek does not hold it.",
        ["BdDashboard_CompetitorWatch"] = "It is a list from KOR's Business Development database; Deltek does not hold it.",
    };

    /// <summary>Metrics another worker is taking out (row 10473). The offline test turns red once a key here has left the dictionary: take it off.</summary>
    internal static readonly IReadOnlyList<string> BeingRemoved = System.Array.Empty<string>();

    /// <summary>A figure group's name with its variable part (scope, company, year, currency grid, period) as a pattern. People, jobs
    /// and months are rows inside a group, never part of its name.</summary>
    internal static string Pattern(string group)
    {
        group = Regex.Replace(group, @"^((?:1 Overview|2 Executive|5 Forecast|8 PM Capacity|8 Workload Meeting) / )(?:Hot list|All active) / ", "$1{scope} / ", RegexOptions.CultureInvariant);
        group = Regex.Replace(group, @"^(3 (?:Billed|GL) P&L / )(?:All orgs|CAD|USA|BCC) / ", "$1{org} / ", RegexOptions.CultureInvariant);
        group = Regex.Replace(group, @"^(6 Partner / )\d{4} / ", "$1{year} / ", RegexOptions.CultureInvariant);
        group = Regex.Replace(group, @"^(6 Partner / \{year\} / )(?:CAD\+USD|CAD|USD) / ", "$1{grid} / ", RegexOptions.CultureInvariant);
        return Regex.Replace(group, @"^(8 Staff Utilization / )(?:\d+ weeks|Year to date) / ", "$1{period} / ", RegexOptions.CultureInvariant);
    }

    internal static string GroupListPath => Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", "Kor.Transmittals.App.Tests", "Financials", "DeltekProof", "proof-groups.txt");

    /// <summary>proof-groups.txt: every group the live run compared, as a pattern, and how many groups it stands for ("2 | pattern").</summary>
    internal static IReadOnlyDictionary<string, int> GroupList()
        => File.ReadAllLines(GroupListPath).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split(" | ", 2))
            .ToDictionary(p => p[1].Trim(), p => int.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture), StringComparer.Ordinal);

    /// <summary>The same list on a day: until the year's 28th day the page offers no Year to date, so each staff period group stands for one fewer
    /// (Independent.StaffPeriods). The release gate holds the same rule in its own words (ReleaseGate.ListedOn).</summary>
    internal static IReadOnlyDictionary<string, int> GroupListOn(DateTime day)
        => GroupList().ToDictionary(g => g.Key, g => g.Key.StartsWith("8 Staff Utilization / {period} / ", StringComparison.Ordinal) ? Independent.StaffPeriods(day).Count : g.Value, StringComparer.Ordinal);

    /// <summary>What is wrong with a registry, in words; empty when every key is filed once, under groups the live run compares or a reason.</summary>
    internal static List<string> Faults(IEnumerable<string> dictionaryKeys, IReadOnlyDictionary<string, string> aliases, IReadOnlyDictionary<string, string[]> proofs,
        IReadOnlyDictionary<string, string> reasons, IReadOnlyList<string> beingRemoved, IReadOnlyDictionary<string, int> groups)
    {
        var faults = new List<string>();
        var keys = dictionaryKeys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var filed = proofs.Keys.Concat(reasons.Keys).Concat(beingRemoved).ToList();
        foreach (var k in keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var n = filed.Count(x => x.Equals(k, StringComparison.OrdinalIgnoreCase));
            if (n == 0) faults.Add($"{k}: no proof against Deltek and no stated reason");
            if (n > 1) faults.Add($"{k}: filed {n} times");
        }
        foreach (var k in filed.Where(k => !keys.Contains(k)))
            faults.Add(aliases.TryGetValue(k, out var to) ? $"{k}: an alias, file {to} instead"
                : beingRemoved.Contains(k, StringComparer.OrdinalIgnoreCase) ? $"{k}: has left the dictionary, take it off the being-removed list" : $"{k}: filed, but not in the dictionary");
        foreach (var (k, list) in proofs)
        {
            if (list.Length == 0) faults.Add($"{k}: filed under proofs with no figure group");
            foreach (var g in list)
                if (!groups.ContainsKey(g)) faults.Add($"{k}: '{g}' is not a figure group the live proof compares");
                else if (g.Contains(NotInDeltek, StringComparison.Ordinal)) faults.Add($"{k}: '{g}' is never compared, it is not in Deltek");
        }
        foreach (var (k, why) in reasons)
            if (string.IsNullOrWhiteSpace(why)) faults.Add($"{k}: an empty reason");
        return faults;
    }

    internal const string NotInDeltek = "not in Deltek";

    /// <summary>The two counts KOR keeps outside Deltek, by their whole names (third review, P2a): any other group that calls itself
    /// "not in Deltek" is compared like the rest, and so refused. The release gate holds the same two (ReleaseGate.NotKeptInDeltek).</summary>
    internal static readonly IReadOnlySet<string> NotKeptInDeltek = new HashSet<string>(StringComparer.Ordinal)
    {
        "7 Collections / cases / active cases, not in Deltek [n]",
        "7 Collections / cases / all cases, not in Deltek [n]",
    };

    /// <summary>
    /// The figures that are blank everywhere BY RULE on some days, with the day it is so (third review, P4). A metric needs a value in each figure
    /// it rests on; one of these may be blank when another figure of the same metric holds a value. Blank is still compared with blank.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> BlankByRule = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Bi + "column Prior [$]"] = "in February the Billed tab opens on January alone, and January has no month before it there",
        [Bi + "column MoM [$]"] = "the same",
        [Bi + "column MoMPct [r]"] = "the same",
        [Bi + "column TTM [$]"] = "the Billed tab opens on the year to date, which holds 12 months only when it is opened in January",
        [Ex + "Alert Billing Lagging Burn, jobs listed [n]"] = "the alert lists its jobs only while it fires",
    };

    internal static string MetricListPath => Path.Combine(Path.GetDirectoryName(GroupListPath)!, "proof-metrics.txt");

    /// <summary>proof-metrics.txt as it must read: every key and how it is filed here.</summary>
    internal static IEnumerable<string> MetricList()
        => Proofs.Keys.Select(k => "proof | " + k).Concat(Reasons.Keys.Select(k => "reason | " + k)).Concat(BeingRemoved.Select(k => "being removed | " + k));

    /// <summary>
    /// The groups that may honestly have no row on either side, each with the group its rows are drawn from: both sides walk the
    /// same people (or the same person-jobs) and put a row here only for the few that qualify. Such a group, declared by both sides
    /// and empty on both, is "none on either side" (0 = 0) when the group it is drawn from matched with rows in the same run; any
    /// other empty group stays "not reached". Listed 22 Dec: the gate refused the first two as not run when neither side had a row; the third joined them on 23 Dec.
    /// A same-class fault it would NOT catch: both sides leaving the same rows out for the same wrong reason; the live run's
    /// CHECK lines count the raw rows behind each, so that a person can see it.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> MayBeEmpty = new Dictionary<string, string>(System.StringComparer.Ordinal)
    {
        // a person's net hours on a job that are 0 or less: the other person-jobs are the rows of "hours on the job"
        ["9 Analytics / Performance Summary / working, time corrections [h]"] = "9 Analytics / Performance Summary / working, hours on the job [h]",
        // a former ID with the same first and last name as a person shown, not on the approved list: one Name row a person shown
        ["9 Analytics / Performance Summary / Possible earlier ID [n]"] = "9 Analytics / Performance Summary / Name [n]",
        // a person with two saved quarters scored by today's rule (23 Dec: an old-rule save of this quarter left nobody with two, and
        // the gate read 0 = 0 as not run): every person shown has a Status or Trajectory row in "saved grades as shown"
        ["9 Analytics / Performance Summary / saved grades, first to last, KOR rows [n]"] = "9 Analytics / Performance Summary / saved grades as shown, KOR rows [n]",
    };
}
