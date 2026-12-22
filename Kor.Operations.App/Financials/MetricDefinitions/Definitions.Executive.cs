#nullable enable
using System.Collections.Generic;

namespace Kor.Operations.Financials;

internal static partial class FinancialMetricDefinitions
{
    private static void AddExecutiveMetrics(Dictionary<string, FinancialMetricDefinition> d)
    {
        // Executive Summary KPIs (Command Center)
        d["Exec_CashPosition"] = new FinancialMetricDefinition
        {
            Key = "Exec_CashPosition",
            DisplayName = "Cash Position",
            Description =
                "WHAT:\n" +
                "Real-time cash across bank accounts shown in Deltek CFGBanks.\n\n" +
                "WHY IT MATTERS:\n" +
                "Fast signal for liquidity and near-term operating flexibility.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Two-layer canonical calc per CashFinancialsService. Posted layer = cumulative SUM(GLSummary.Amount) " +
                "for each CFGBanks-registered (Account, Org) pair through the latest period it has entries for (often the current, unfinished month), bucketed by Org " +
                "(CAD / USA / BCC). Unposted overlay = SUM(LedgerAR + LedgerAP + LedgerEX + LedgerMisc).Amount for the " +
                "same (Account, Org) pairs over the last three GL periods up to today, less what GLSummary already holds for them, added to the matching " +
                "Org bucket so the headline reflects real activity (Deltek's GL has ~3-month posting lag at KOR; pure " +
                "GLSummary cumulative would understate cash by months). USA bucket is FX-converted to CAD at " +
                "Financials.Cash.UsdToCadRate. Deltek stores each bank account in its home-org functional currency, " +
                "so no per-account FX reclassification is applied (Financials.Cash.UsdAccounts override is empty).",
            Formula = "Posted SUM(GLSummary.Amount) cumulative + Unposted SUM(LedgerAR+LedgerAP+LedgerEX+LedgerMisc).Amount, last three periods up to today, less GLSummary for the same periods; bucket by CFGBanks.Org; USA bucket × UsdToCadRate"
        };
        d["Exec_Liquidity"] = new FinancialMetricDefinition
        {
            Key = "Exec_Liquidity",
            DisplayName = "Liquidity (Cash + AR)",
            Description =
                "WHAT:\n" +
                "Bank cash balance plus firmwide outstanding AR — total near-cash assets.\n\n" +
                "WHY IT MATTERS:\n" +
                "Cash alone understates the firm's liquidity. AR is real money clients owe " +
                "and typically settles within 30-60 days. The sum is what's available to " +
                "fund operations once collections come in.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Cash Position (CAD-equivalent of all bank GL balances) + firmwide AR " +
                "(SUM of AR.InvBalanceSourceCurrency for all open invoices, no scope filter).",
            Formula = "Cash (CAD-equiv) + Σ AR.InvBalanceSourceCurrency"
        };
        d["Exec_ArOutstanding"] = new FinancialMetricDefinition
        {
            Key = "Exec_ArOutstanding",
            DisplayName = "AR Outstanding",
            Description =
                "WHAT:\n" +
                "Open invoice balance on every job, the staff, partner and intercompany numbers included (the Clients tab counts client jobs only) — money clients have been billed but " +
                "haven't paid yet.\n\n" +
                "WHY IT MATTERS:\n" +
                "Represents cash that has been invoiced but not yet collected. Combined " +
                "with Cash Position gives the true liquidity picture.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Sums AR.InvBalanceSourceCurrency across all open invoices firmwide. The " +
                "breakdown table is also firmwide (every WBS1 with open AR), so Σ rows " +
                "reconciles to the headline number regardless of the active Scope toggle.",
            Formula = "SUM(AR.InvBalanceSourceCurrency) firmwide"
        };
        d["Exec_ArOver60"] = new FinancialMetricDefinition
        {
            Key = "Exec_ArOver60",
            DisplayName = "AR > 60 Days",
            Description =
                "WHAT:\n" +
                "Portion of open AR, every job, that is more than 60 days old.\n\n" +
                "WHY IT MATTERS:\n" +
                "Aging AR is a collection risk and can signal disputes or billing quality issues.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Sums open AR where DueDate (or InvoiceDate if DueDate is null) is older than today minus 60 days. Days are counted from the invoice date: no open invoice in Deltek has a due date (one that had would be counted from it).",
            Formula = "SUM(InvBalance) WHERE COALESCE(DueDate,InvoiceDate) < Today-60"
        };
        d["Exec_WipUnbilled"] = new FinancialMetricDefinition
        {
            Key = "Exec_WipUnbilled",
            DisplayName = "WIP (Unbilled Earned)",
            Description =
                "WHAT:\n" +
                "Earned revenue not yet invoiced (contract asset) for the projects in the current scope (the hot list or All active, as chosen on the Financials window).\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows delivery progress that has not been converted into invoices yet, and highlights overbilling risk.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "As of the latest closed period, we compute a balance and show three numbers: earned (asset), overbilled (liability), and net = earned - overbilled. Positive Net means earned-not-yet-invoiced; negative Net means overbilled.\n" +
                "If PRSummaryMain.Unbilled is populated, Diff = Unbilled. If Unbilled is empty, Diff = Revenue - Billed, accumulated through the as-of period. KOR stores Revenue and Billed as positive values, and Deltek's Unbilled column agrees in sign with Revenue - Billed.\n" +
                "The Executive Summary card also shows a firmwide breakdown using the same branch as the drilldown so totals tie out.",
            Formula = "Earned=SUM(max(Diff,0)); Overbilled=SUM(max(-Diff,0)); Net=Earned-Overbilled (Diff = Unbilled, or Revenue - Billed when Unbilled is empty)"
        };
        d["Exec_WipFirmwide"] = new FinancialMetricDefinition
        {
            Key = "Exec_WipFirmwide",
            DisplayName = "WIP (Firmwide)",
            Description =
                "WHAT:\n" +
                "Firmwide view of earned-unbilled vs overbilled (contract asset/liability) as of the latest closed period.\n\n" +
                "WHY IT MATTERS:\n" +
                "Provides context so a watchlist that nets to zero is not misleading.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Across all projects in PRSummaryMain through the latest closed period: Diff = Unbilled when populated, otherwise Diff = Revenue - Billed. Positive Diff = earned-not-yet-invoiced; negative Diff = overbilled. Earned = SUM(max(Diff,0)); Overbilled = SUM(max(-Diff,0)); Net = SUM(Diff).",
            Formula = "Firmwide cumulative: Diff = Unbilled or Revenue - Billed; Earned=SUM(max(Diff,0)); Overbilled=SUM(max(-Diff,0)); Net=SUM(Diff)"
        };
        d["Exec_Backlog"] = new FinancialMetricDefinition
        {
            Key = "Exec_Backlog",
            DisplayName = "Backlog",
            Description =
                "WHAT:\n" +
                "Remaining contracted fee not yet billed across the projects in the current scope (the hot list or All active, as chosen on the Financials window).\n\n" +
                "WHY IT MATTERS:\n" +
                "Indicates future billing runway and remaining revenue on active work.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Over the projects in the current scope (the hot list or All active, as chosen on the Financials window) (on this card it is not firm-wide; the MCP get_backlog tool is the firm-wide figure, over every PR.Status='A' master project). TotalFee = PR.Fee + HourlyRevenue (the invoices on tasks, WBS2 and WBS3, where pr.Fee=0), or the invoices to date when they are higher, so a job billed past its fee has a backlog of 0. FeeBilled = the job's invoices in Deltek (LedgerAR, accounts 4001, 4003, 4210, 4220 and 4240), current to today whether or not Deltek has posted the month. Backlog = TotalFee - FeeBilled. USA-org rows FX-converted to CAD.",
            Formula = "Backlog = SUM_scope(MAX(PR.Fee + HourlyRevenue, invoices)) - SUM_scope(invoices: SUM(-LedgerAR.Amount), TransType IN, the five invoice accounts)"
        };
        d["Exec_BillingsToDate"] = new FinancialMetricDefinition
        {
            Key = "Exec_BillingsToDate",
            DisplayName = "Billings To Date",
            Description =
                "WHAT:\n" +
                "Total fee billed to date across the projects in the current scope (the hot list or All active, as chosen on the Financials window).\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows invoicing progress and realized billings against the portfolio fee base.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Sums Total Fee Billed (the job's invoices in Deltek (LedgerAR, accounts 4001, 4003, 4210, 4220 and 4240)) across the projects in the current scope (the hot list or All active, as chosen on the Financials window) (no period filter in this KPI card).",
            Formula = "SUM(TotalFeeBilled) over the projects in the current scope"
        };
        d["Exec_ProjectsOverBudget"] = new FinancialMetricDefinition
        {
            Key = "Exec_ProjectsOverBudget",
            DisplayName = "Projects Over Budget",
            Description =
                "WHAT:\n" +
                "Count of the projects in the current scope (the hot list or All active, as chosen on the Financials window) where engineering hours consumed are above the engineering budget.\n\n" +
                "WHY IT MATTERS:\n" +
                "Flags immediate delivery overrun and margin pressure that needs PM action.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "For each project, Remaining Engineering Hours = Engineering Budget - Engineering Hours Spent.\n" +
                "A project is marked Over Budget when Remaining Engineering Hours is below zero.\n" +
                "Projects with no engineering budget are left out: there is nothing to be over.\n" +
                "The KPI value is the count of those projects.",
            Formula = "RemainingEngHours = EngBudget - EngHours; OverBudget when EngBudget > 0 and RemainingEngHours < 0; KPI = COUNT(OverBudget projects)"
        };
        d["Exec_NetMultiplier"] = new FinancialMetricDefinition
        {
            Key = "Exec_NetMultiplier",
            DisplayName = "Net Multiplier",
            Description =
                "WHAT:\n" +
                "AEC industry-standard firm-health KPI: how many dollars of net service revenue the firm generates per dollar of direct labor cost.\n\n" +
                "WHY IT MATTERS:\n" +
                "Measures pricing power and labor efficiency together. ZweigGroup benchmarks: ≥ 3.0 healthy, ≥ 3.5 strong, < 2.5 margin-compressed.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Trailing-12-month firmwide Net Service Revenue (LedgerAR billed for revenue accounts 4001/4003/4210/4220/4240, FX-converted to CAD) divided by trailing-12-month Direct Labor Cost (tkDetail.RegAmt+OvtAmt+SpecialOvtAmt for every labor code except 70 (Admin) and 80 (NonBillable) on direct projects, excluding overhead WBS1 prefixes 99%/9[A-Z]%/[A-Z]%).",
            Formula = "NetMultiplier = SUM(-LedgerAR.Amount where TransType='IN' and revenue accounts and trailing 12mo) / SUM(tkDetail.RegAmt+OvtAmt+SpecialOvtAmt where billable code on direct project and trailing 12mo)"
        };
        d["Exec_NetProfit"] = new FinancialMetricDefinition
        {
            Key = "Exec_NetProfit",
            DisplayName = "Labor Margin (T12mo)",
            Description =
                "WHAT:\n" +
                "Trailing-12-month Net Service Revenue minus Direct Labor Cost. The dollar version of Net Multiplier: same numerator and denominator, expressed as money rather than a ratio.\n\n" +
                "WHY IT MATTERS:\n" +
                "Net Multiplier tells you the ratio (e.g. 2.84). This tile tells you the dollars behind that ratio. A 2.84 multiplier means very little without knowing the scale; the dollar amount shows whether a 'healthy' multiplier is on $5M of revenue or $20M of revenue.\n\n" +
                "IMPORTANT: this is NOT bottom-line firm profit. It does NOT subtract firm overhead (rent, software, admin staff salaries, IT, marketing, principal compensation). The Net Multiplier industry threshold of 3.0 is calibrated so that the first roughly 2x of revenue covers labor + full overhead, leaving the third as actual profit. So a Labor Margin of $3M typically corresponds to bottom-line profit closer to $1M after overhead.\n\n" +
                "For the true bottom-line number including overhead, see the 'Net Income (T12mo)' tile (sourced from GLSummary, same as the GL P&L tab).\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Same NSR and DLC inputs as Net Multiplier (see that entry for the full source), simply subtracted instead of divided.",
            Formula = "LaborMargin (T12mo) = NetServiceRevenue12Mo - DirectLaborCost12Mo"
        };
        d["Exec_GlNetIncome"] = new FinancialMetricDefinition
        {
            Key = "Exec_GlNetIncome",
            DisplayName = "Net Income (T12mo)",
            Description =
                "WHAT:\n" +
                "Trailing-12-months-posted firmwide Net Income from Deltek's general ledger: Total Revenue minus Total Expenses, where Total Expenses already includes every overhead line in the chart of accounts (rent, software, admin salaries, IT, marketing, principal compensation, etc.). This is the same number the GL P&L tab shows on its Net Income grand-total row.\n\n" +
                "WHY IT MATTERS:\n" +
                "This is the bottom-line P&L number. Unlike Net Multiplier and Labor Margin (which are pre-overhead), this tile answers 'did the firm actually make money this past year?' without any allocation games. It is the number that goes on a P&L report.\n\n" +
                "Read it alongside Labor Margin, but do not take the gap between the two as overhead. They cover different months (Labor Margin: the last 12 whole calendar months; this tile: the 12 months ending at the last posted GL month) and come from different records (Labor Margin: invoices and timesheet labor cost; this tile: the general ledger).\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Aggregates GLSummary by GL group-type via the Income Statement table the GL P&L tab opens on (GLTable / GLParentGroup / GLParentDetail / GLGroupDetail). Income group types (default 4, 8) sum to Total Revenue; Expense group types (default 5, 6, 7) sum to Total Expenses; Net Income = Revenue + Expenses (both signed per GL convention, controlled by Financials.PnL.GlFlipSign). An income or expense account on no line of that table is counted too, so the total equals the general ledger; the GL P&L tab shows it as its own line. USA-org rows are FX-converted to CAD-equivalent at the configured Billed FX rate. Window is 12 months ending at MAX(GLSummary.Period), i.e. trailing 12 months posted, which trails the calendar because GL is posted in arrears.",
            Formula = "NetIncome (T12mo) = SUM(GLSummary.Amount where account-in-income-group and period in [maxPosted-11, maxPosted]) + SUM(GLSummary.Amount where account-in-expense-group and period in [maxPosted-11, maxPosted])"
        };
        d["Exec_Dso"] = new FinancialMetricDefinition
        {
            Key = "Exec_Dso",
            DisplayName = "Days Sales Outstanding",
            Description =
                "WHAT:\n" +
                "Average number of days an invoice sits in AR before being collected.\n\n" +
                "WHY IT MATTERS:\n" +
                "Velocity dimension that AR Outstanding alone cannot show. A growing DSO means collections are slowing — even when AR balance looks healthy. Industry rule of thumb for AEC: < 60 days strong, 60-90 days typical, > 90 days collection problems.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "DSO = (Firmwide AR Outstanding (CAD-equiv) / Trailing-12-month firmwide billed) × 365.",
            Formula = "DSO = (ArFirmwideOutstandingCadEquiv / NetServiceRevenue12Mo) * 365"
        };
        d["Exec_Utilization30"] = new FinancialMetricDefinition
        {
            Key = "Exec_Utilization30",
            DisplayName = "Utilization (30d)",
            Description =
                "WHAT:\n" +
                "Billable charged hours divided by total charged hours over the last 30 days.\n\n" +
                "WHY IT MATTERS:\n" +
                "Indicates how efficiently delivered effort is converting into billable work.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "From tkDetail over the 30 whole days before today: total hours = RegHrs+OvtHrs+SpecialOvtHrs. Billable hours are rows where LaborCode NOT IN (Admin=70, NonBillable=80), excluding overhead WBS1 prefixes [A-Z]%, 9[A-Z]%, and 99%, and excluding rejected timesheet lines (LineItemApprovalStatus = 'R'). Only active employees are counted, in both totals: anyone with an EMCompany row of Status A (a blank Status counts as A), or with no EMCompany row at all.",
            Formula = "SUM(hours where LaborCode NOT IN (70,80), WBS1 is not overhead, and LineItemApprovalStatus <> 'R') / SUM(all hours)"
        };
        d["Exec_Revenue3090"] = new FinancialMetricDefinition
        {
            Key = "Exec_Revenue3090",
            DisplayName = "Revenue (Earned) latest 1 / 3 periods",
            Description =
                "WHAT:\n" +
                "Earned revenue in the latest closed PRSummaryMain period and the last 3 closed periods (portfolio), shown alongside invoiced amounts and the unbilled gap.\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows delivery-driven revenue pace and whether invoicing is keeping up with earned work. Period-based windows stay meaningful even when Deltek's posted-period close runs months behind real time (the typical KOR cadence).\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Sums PRSummaryMain.BilledFee (with legacy Revenue fallback) for the latest closed period, and the sum of the last 3 closed periods. Same per-period sums fed by RevenueLoader.\n" +
                "Also calculates Invoiced from PRSummaryMain.Billed and Unbilled Gap = Earned - Invoiced for each window.",
            Formula = "Earned_latest = latest period's SUM(BilledFee else Revenue); Earned_last3 = sum of last 3 closed periods. Same for Invoiced (PRSummaryMain.Billed). UnbilledGap = Earned - Invoiced."
        };
        d["Exec_Billed3090"] = new FinancialMetricDefinition
        {
            Key = "Exec_Billed3090",
            DisplayName = "Billings (Invoiced) latest 1 / 3 periods",
            Description =
                "WHAT:\n" +
                "Invoice billings in the latest closed PRSummaryMain period and the last 3 closed periods (portfolio), with collection exposure context.\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows cash-generation pace, billing cadence, and how much of billed value remains in AR. Period-based windows stay meaningful regardless of period-close lag.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Sums PRSummaryMain.Billed for the latest closed period, and the sum of the last 3 closed periods.\n" +
                "Collection exposure ratio = current scoped AR Outstanding / Last-3-periods billed.",
            Formula = "Billed_latest = latest period's SUM(PRSummaryMain.Billed); Billed_last3 = sum of last 3. CollectionExposure = ArScopedOutstanding / Billed_last3"
        };
        d["Exec_ArOutstandingRecent"] = new FinancialMetricDefinition
        {
            Key = "Exec_ArOutstandingRecent",
            DisplayName = "AR Outstanding (Recent Months)",
            Description =
                "WHAT:\n" +
                "Period-end AR outstanding trend over recent months for the projects in the current scope (the hot list or All active, as chosen on the Financials window).\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows whether unpaid invoiced balances are improving or accumulating.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "PRSummaryMain.AR is each period's CHANGE in receivables, so the balance at each closed period is the running total of every change up to it (period 0, the opening balance, included), across the projects in scope. Changes of +100 then -20 end at 80.",
            Formula = "ARBalance(period) = running SUM(PRSummaryMain.AR change) through that period, projects in scope"
        };
        d["Exec_DeliveryRiskCriticalCount"] = new FinancialMetricDefinition
        {
            Key = "Exec_DeliveryRiskCriticalCount",
            DisplayName = "Delivery Risk (Critical Count)",
            Description =
                "WHAT:\n" +
                "Count of projects currently classified as Critical delivery risk, trended over time.\n\n" +
                "WHY IT MATTERS:\n" +
                "Tracks concentration of immediate delivery risk that may require intervention.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Uses stored weekly portfolio snapshots and trends the Critical count by snapshot date.",
            Formula = "CriticalSeries(week) = COUNT(projects where DeliveryRisk = Critical)"
        };
        d["Exec_CollectionExposure"] = new FinancialMetricDefinition
        {
            Key = "Exec_CollectionExposure",
            DisplayName = "Collection Exposure (AR / last 3 periods billed)",
            Description =
                "WHAT:\n" +
                "Ratio of AR Outstanding to recent invoicing, both for the projects in the current scope (the hot list or All active, as chosen on the Financials window).\n\n" +
                "WHY IT MATTERS:\n" +
                "High values indicate cash collection is lagging recent invoice production.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Numerator = AR Outstanding on the projects in the current scope, CAD-equivalent (not firm-wide). Denominator (Billed90) = SUM(PRSummaryMain.Billed) across the LATEST 3 CLOSED PERIODS  period-anchored, NOT a literal 90-day calendar window. Period-anchoring matters because Deltek's ~3-month posting lag would collapse a strict calendar window to ~$0. Ratio of 1.0  AR equals ~3 months of billing; higher = collection lagging.",
            Formula = "CollectionExposure = ArScopedOutstanding_CAD_equiv / SUM_last3ClosedPeriods(PRSummaryMain.Billed) over the same projects"
        };
        d["Exec_UnbilledGap3090"] = new FinancialMetricDefinition
        {
            Key = "Exec_UnbilledGap3090",
            DisplayName = "Unbilled Gap (latest 1 / 3 periods)",
            Description =
                "WHAT:\n" +
                "Difference between earned revenue and invoiced billings in the latest closed PRSummaryMain period and over the last 3 closed periods.\n\n" +
                "WHY IT MATTERS:\n" +
                "Positive gap means delivered value not yet invoiced; negative gap means billings outpaced recognized earned value in the window.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "For each window: Unbilled Gap = earned (PRSummaryMain.BilledFee, or Revenue where BilledFee is 0) - PRSummaryMain.Billed. The windows are periods, not days.",
            Formula = "UnbilledGap = SUM(PRSummaryMain.BilledFee else Revenue) - SUM(PRSummaryMain.Billed)"
        };
    }
}
