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
                "Real-time cash across the bank accounts set up in Deltek.\n\n" +
                "WHY IT MATTERS:\n" +
                "Fast signal for liquidity and near-term operating flexibility.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Two parts are added. The posted part is the balance the general ledger holds for each bank account, in each org " +
                "(CAD, USA and BCC), through the latest period it has entries for (often the current, unfinished month). The part not posted yet is what Deltek's ledgers (receivables, payables, expense claims and journal entries) hold for the " +
                "same accounts and orgs over the last three accounting periods up to today, less what the general ledger already holds for them, added to the matching " +
                "org so the headline holds the entries of the current month that are not in the general ledger yet (Deltek's general ledger is posted month by month). The USA balance is converted to CAD at the US dollar rate of the year the balance date is in (the accountants' final rate for a closed year when one is entered, otherwise the average of the Bank of Canada's published daily rates of that year, provisional until the year closes (before the first daily rate of a year is stored, the average of the year before), or the configured rate when no published rate applies; a balance at a date, not a year's activity). " +
                "Deltek keeps each bank account in the currency of its own org, " +
                "so an account is counted in the currency of its org unless it has been listed as a US dollar account, which is counted with the USA balance whatever its org.\n\n" + FinancialCaveats.AssumeCashIncludes1120,
            Formula = "Posted SUM(GLSummary.Amount) cumulative + Unposted SUM(LedgerAR+LedgerAP+LedgerEX+LedgerMisc).Amount, last three periods up to today, less GLSummary for the same periods, for each CFGBanks-registered (Account, Org) pair; bucket by CFGBanks.Org, except an account listed as a US dollar account (USA bucket whatever its org); USA bucket × the rate of the balance date's year"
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
                "but much of it is old: read it with AR > 60 Days. The tile states that share and the books' " +
                "allowance for doubtful accounts (account 1205), which is not taken off the sum.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Cash Position (the bank accounts KOR counts as cash: what the general ledger holds plus what is in the ledgers up to today and not in it yet, CAD-equivalent) + firmwide AR " +
                "(the balances of all open invoices, whatever scope is chosen).",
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
                "Adds up the balances of all open invoices firmwide. The " +
                "breakdown table is also firmwide (every project with open AR), so its rows " +
                "add up to the headline number whatever scope is chosen.\n\n" + FinancialCaveats.ArIncludesGst + "\n\n" + FinancialCaveats.AssumeLedgerOnlyInvoicesNotOwed,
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
                "Adds up the open invoices more than 60 days old. Days are counted from the due date when an invoice has one, else from the invoice date.",
            Formula = "SUM(InvBalance) WHERE COALESCE(DueDate,InvoiceDate) < Today-60"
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
                "Over the projects in the current scope (the hot list or All active, as chosen on the Financials window) (on this card it is not firm-wide; Ask AI is given this card's figure, for the scope shown, and can also work out a firm-wide one, over every active client job, so it may quote either). Total fee = the fixed fee plus the hourly work (the invoices on tasks that carry no fee of their own), or the invoices to date when they are higher, so a job billed past its fee has a backlog of 0. Fee billed = the job's invoices in Deltek (accounts 4001, 4003, 4210, 4220 and 4240), current to today whether or not Deltek has posted the month. Backlog = total fee less fee billed. Amounts in the USA org are converted to CAD.",
            Formula = "Backlog = SUM_scope(MAX(PR.Fee + HourlyRevenue, invoices)) - SUM_scope(invoices: SUM(-LedgerAR.Amount), TransType IN, the five invoice accounts); HourlyRevenue = the invoices on tasks (WBS2, WBS3) where pr.Fee=0; firm-wide (get_backlog) = every PR.Status='A' master project that is a client job"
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
                "Sums Total Fee Billed (the job's invoices in Deltek, accounts 4001, 4003, 4210, 4220 and 4240) across the projects in the current scope (the hot list or All active, as chosen on the Financials window) (no period filter in this KPI card).",
            Formula = "SUM(TotalFeeBilled) over the projects in the current scope"
        };
        d["Exec_ProjectsOverBudget"] = new FinancialMetricDefinition
        {
            Key = "Exec_ProjectsOverBudget",
            DisplayName = "Projects Over Budget (engineering hours)",
            Description =
                "WHAT:\n" +
                "Count of the projects in the current scope (the hot list or All active, as chosen on the Financials window) where engineering hours consumed are above the engineering budget.\n\n" +
                "WHY IT MATTERS:\n" +
                "Flags immediate delivery overrun and margin pressure that needs PM action.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "For each project, Remaining Engineering Hours = Engineering Budget - Engineering Hours Spent.\n" +
                "A project is marked Over Budget when Remaining Engineering Hours is below zero.\n" +
                "Projects with no engineering budget are left out: there is nothing to be over.\n" +
                "The KPI value is the count of those projects.\n" +
                $"WHAT IT COUNTS, AGAINST THE OTHER SCREENS: jobs {OverBudgetNames.Engineering}, the same count as PM Capacity's Over Eng Budget. The Overview's \"over on N jobs\" under Hours Left and Hours Over counts another thing, {OverBudgetNames.EngineeringPlusDrafting} hours against the two budgets together, so it is a different number.",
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
                "Trailing-12-month firmwide Net Service Revenue (the invoices on revenue accounts 4001/4003/4210/4220/4240, each month converted to CAD at the average US dollar rate of its own year) divided by trailing-12-month Direct Labor Cost (the timesheet cost, regular, overtime and special overtime, on every time code except 70 (Admin) and 80 (Non-Billable) on direct projects, leaving out the overhead project numbers: those starting with 99, with 9 then a letter, or with a letter).\n" +
                ExecutiveSummaryService.NsrBasisText,
            Formula = "NetMultiplier = SUM(-LedgerAR.Amount where TransType='IN' and revenue accounts and trailing 12mo) / SUM(tkDetail.RegAmt+OvtAmt+SpecialOvtAmt where billable code on direct project (WBS1 NOT LIKE 99%, 9[A-Z]%, [A-Z]%) and trailing 12mo)"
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
                "IMPORTANT: this is NOT bottom-line firm profit. It does NOT subtract firm overhead (rent, software, admin staff salaries, IT, marketing) or supplier costs, nor partner draws and profit share, which KOR posts to equity. How much of it is left after those is not something this figure says: Net Income (T12mo) is the bottom line.\n\n" +
                "For the figure after overhead (and still before partner draws and profit share), see the 'Net Income (T12mo)' tile (from the general ledger, as the GL P&L tab).\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "The same two amounts as Net Multiplier (see that entry for the full source), subtracted instead of divided.",
            Formula = "LaborMargin (T12mo) = NetServiceRevenue12Mo (NSR) - DirectLaborCost12Mo (DLC)"
        };
        d["Exec_GlNetIncome"] = new FinancialMetricDefinition
        {
            Key = "Exec_GlNetIncome",
            DisplayName = "Net Income (T12mo)",
            Description =
                "WHAT:\n" +
                "Firmwide Net Income of the last 12 complete months from Deltek's general ledger: Total Revenue minus Total Expenses, where Total Expenses includes the overhead posted in Deltek (rent, software, admin salaries, IT, marketing, etc.). It is BEFORE partner draws and profit share: KOR posts those to equity (accounts 3100 and 3200), not to expenses, so they are not in this figure (in the 12 months to November 2026: draws 833,600 and profit share 454,978; the partner compensation expense accounts 8000 and 8100 were empty). This is the same number the GL P&L tab shows on its Net Income grand-total row.\n\n" +
                "WHY IT MATTERS:\n" +
                "This is the P&L's bottom line, before the partners are paid. Unlike Net Multiplier and Labor Margin (which are pre-overhead), this tile answers 'what did the firm make this past year, before partner draws and profit share?'. It leaves out the dividend from KOR's own US company (account 4500), named under the figure with its amount; the GL P&L tab shows that dividend as its own line and gives Net Income with and without it, and the Billed P&L's Net Income is a third figure (invoices, not the general ledger), also without the dividend. Say which one a report carries. " + FinancialCaveats.BadDebtNote + "\n\n" + string.Join("\n\n", FinancialCaveats.PostedPnlAssumptions) + "\n\n" +
                "Read it alongside Labor Margin, but do not take the gap between the two as overhead. They cover different months (Labor Margin: the last 12 whole calendar months; this tile: the 12 months ending at the last posted GL month that is complete) and come from different records (Labor Margin: invoices and timesheet labor cost; this tile: the general ledger).\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Adds up the general ledger by the lines of the Income Statement layout the GL P&L tab opens on. The income groups (types 4 and 8 unless set otherwise) make Total Revenue; the expense groups (types 5, 6 and 7 unless set otherwise) make Total Expenses; Net Income = Revenue + Expenses (expenses are held with the opposite sign to revenue). An income or expense account on no line of that layout is counted too, so the total equals the general ledger; the GL P&L tab shows it as its own line. Amounts in the USA org are converted to CAD, each month at the US dollar rate of its own year. Account 4500, the dividend KOR's Canadian books receive from KOR's own US company, is left out and named on the tile: that company's profit is already counted. The window is 12 complete months ending at the last posted month before the current one; the current month is not finished, so it is not in it.",
            Formula = "NetIncome (T12mo) = SUM(GLSummary.Amount where account-in-income-group and period in [last-11, last]) + SUM(GLSummary.Amount where account-in-expense-group and period in [last-11, last]), last = the last posted month before the current one; account 4500 left out; groups from GLTable / GLParentGroup / GLParentDetail / GLGroupDetail; sign by Financials.PnL.GlFlipSign"
        };
        d["Exec_Dso"] = new FinancialMetricDefinition
        {
            Key = "Exec_Dso",
            DisplayName = "Days Sales Outstanding",
            Description =
                "WHAT:\n" +
                "Receivables measured in days of billing: AR outstanding over the last 12 months' billing, times 365. It is not the average time taken to collect an invoice: old invoices that stay unpaid raise it however quickly the others are paid. So it can read well above the days the paid invoices took.\n\n" +
                "WHY IT MATTERS:\n" +
                "Velocity dimension that AR Outstanding alone cannot show. A growing figure means receivables are growing faster than billing — collections slowing, or old balances building up. Industry rule of thumb for AEC: < 60 days strong, 60-90 days typical, > 90 days collection problems.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "DSO = (Firmwide AR Outstanding (CAD-equiv) / Trailing-12-month firmwide billed) × 365.\n\n" + FinancialCaveats.ArIncludesGst,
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
                "From the timesheets of the 30 whole days before today: total hours are regular, overtime and special overtime hours. Billable hours are those on any time code except 70 (Admin) and 80 (Non-Billable), leaving out the overhead project numbers (starting with a letter, with 9 then a letter, or with 99) and rejected timesheet lines. Only active employees are counted, in both totals: anyone Deltek lists with status A, or with no status recorded, or does not list as an employee of a company at all; a status saved as empty text does not count as active.",
            Formula = "SUM(tkDetail RegHrs+OvtHrs+SpecialOvtHrs where LaborCode NOT IN (70,80), WBS1 not overhead ([A-Z]%, 9[A-Z]%, 99%), and LineItemApprovalStatus <> 'R') / SUM(all hours); employees with an EMCompany row of Status A or NULL, or with no row"
        };
        d["Exec_Billed3090"] = new FinancialMetricDefinition
        {
            Key = "Exec_Billed3090",
            DisplayName = "Billings (Invoiced) latest 1 / 3 periods",
            Description =
                "WHAT:\n" +
                "Invoice billings in the latest closed accounting period and the last 3 closed periods (portfolio), with collection exposure context.\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows cash-generation pace, billing cadence, and how much of billed value remains in AR. Period-based windows stay meaningful regardless of period-close lag.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Adds up what Deltek's project summary holds as billed for the latest closed period, and for the last 3 closed periods.\n" +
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
                "Deltek's project summary holds each period's CHANGE in receivables, so the balance at each closed period is the running total of every change up to it (period 0, the opening balance, included), across the projects in scope. Changes of +100 then -20 end at 80.",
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
                "Uses stored weekly portfolio snapshots and trends the Critical count by snapshot date. The figure on the tile is the last saved count, with the day and time it was saved; the rows are the projects critical now. " + PortfolioTrendPoint.RuleChangeNote,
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
                "Numerator = AR Outstanding on the projects in the current scope, CAD-equivalent (not firm-wide). Denominator = what was billed in the LATEST 3 CLOSED accounting PERIODS, not in the last 90 calendar days. Whole accounting periods are used so that a part-month is never set against whole months. A ratio of 1.0 means AR equals ~3 months of billing; higher = collection lagging.",
            Formula = "CollectionExposure = ArScopedOutstanding_CAD_equiv / Billed90, Billed90 = SUM_last3ClosedPeriods(PRSummaryMain.Billed) over the same projects (period-anchored)"
        };
    }
}
