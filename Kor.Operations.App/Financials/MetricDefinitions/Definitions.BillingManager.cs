#nullable enable
using System.Collections.Generic;

namespace Kor.Operations.Financials;

internal static partial class FinancialMetricDefinitions
{
    private static void AddBillingManagerMetrics(Dictionary<string, FinancialMetricDefinition> d)
    {
        d["BM_Label"] = new FinancialMetricDefinition
        {
            Key = "BM_Label",
            DisplayName = "Partner / Project",
            Description =
                "WHAT:\n" +
                "Rows are grouped by partner. Partner rows can be expanded to show the projects that contributed invoiced revenue in the selected period.\n\n" +
                "WHY IT MATTERS:\n" +
                "Matches the accounting team's Financial Performance deck by showing which partners and projects drove billings.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "The invoiced revenue of client jobs is grouped by the principal named on the job in Deltek, with one row for each project under the partner. Staff, partner and intercompany numbers (starting with a letter, 9 then a letter, or 99) are left out. Deltek keeps only the principal a job has today, so every year of its billing is credited to that partner.",
            Formula = "GROUP BY PR.Principal, LedgerAR.WBS1, PR.Name"
        };
        d["BM_Info"] = new FinancialMetricDefinition
        {
            Key = "BM_Info",
            DisplayName = "Info",
            Description =
                "WHAT:\n" +
                "Partner rows show project count and active-month coverage for the selected year. Project rows are the expandable detail under each partner.\n\n" +
                "WHY IT MATTERS:\n" +
                "Separates partner-level production from the project-level invoices that make up the total.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Project count is the number of projects under the partner. Active months are the months of the selected year with invoiced revenue that is not zero.",
            Formula = "COUNT(DISTINCT WBS1); COUNT(months where billed <> 0)"
        };
        d["BM_YoyDelta"] = new FinancialMetricDefinition
        {
            Key = "BM_YoyDelta",
            DisplayName = "Year-over-Year Delta (YoY)",
            Description =
                "WHAT:\n" +
                "Change in billings between the selected year and the prior year.\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows whether each partner's invoiced revenue is up or down against the prior year.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "YoY = selected-year invoiced revenue minus prior-year invoiced revenue, using the active currency view. A year still being billed is compared with the SAME months of the prior year (January to its last complete billed month; the current month is in the totals but not compared, and the screen names the months), a finished year with the whole prior year; USA rows are converted at the USD/CAD rate of the year each was invoiced in (the accountants' final rate for a closed year when one is entered, otherwise the average of the Bank of Canada's published daily rates of that year, provisional until the year closes (before the first daily rate of a year is stored, the average of the year before), or the configured rate when no published rate applies), so the two years can carry different rates. While nothing is billed in the year yet, nothing is compared. A change from a prior year that is zero or a net credit is shown in dollars (the percent is blank).",
            Formula = "YoY = SUM(CY LedgerAR invoiced revenue) - SUM(LY LedgerAR invoiced revenue)"
        };
        d["BM_12MoTotal"] = new FinancialMetricDefinition
        {
            Key = "BM_12MoTotal",
            DisplayName = "Selected-Year Total Billings",
            Description =
                "WHAT:\n" +
                "Total invoiced revenue for the selected calendar year.\n\n" +
                "WHY IT MATTERS:\n" +
                "This is the primary partner-production number from the accounting team's deck.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Adds up the invoice lines on revenue accounts 4001, 4003, 4210, 4220 and 4240, by the principal named on the job. The combined grid converts USA rows at the USD/CAD rate of the year each was invoiced in (the accountants' final rate for a closed year when one is entered, otherwise the average of the Bank of Canada's published daily rates of that year, provisional until the year closes (before the first daily rate of a year is stored, the average of the year before), or the configured rate when no published rate applies), on both pages.",
            Formula = "SUM(-LedgerAR.Amount) WHERE TransType='IN' AND LEFT(Account,4) IN (4001,4003,4210,4220,4240)"
        };
        d["BM_Trend"] = new FinancialMetricDefinition
        {
            Key = "BM_Trend",
            DisplayName = "Billing Trend (Sparkline)",
            Description =
                "WHAT:\n" +
                "A mini line chart of monthly invoiced revenue across the selected year.\n\n" +
                "WHY IT MATTERS:\n" +
                "Reveals billing cadence and late-year/monthly concentration at a glance.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Plots monthly invoiced revenue for the active currency view, to the last complete billed month while the year is still being billed. Line color follows the trend direction.",
            Formula = "Monthly SUM(-LedgerAR.Amount) for selected year"
        };
        d["BM_TrendArrow"] = new FinancialMetricDefinition
        {
            Key = "BM_TrendArrow",
            DisplayName = "Trend Direction",
            Description =
                "WHAT:\n" +
                "Compact trend direction based on recent selected-year billings.\n\n" +
                "WHY IT MATTERS:\n" +
                "Provides a quick signal for whether invoiced revenue is rising, flat, or falling.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Compares the average of the 3 calendar months ending with the latest complete billed month of the selected year with the 3 calendar months before them (a month with no billing counts as zero). Up or Down is a change of more than 5% of the size of the earlier average; -> is a change within 5% either way. A credit is a negative amount: from nothing to a credit is Down, from a credit to nothing is Up, a larger credit is Down and a smaller one is Up. Blank before June, when there are not six months to compare.",
            Formula = "AVG(3 calendar months to the latest complete billed month) compared with AVG(the 3 before)"
        };
        d["BM_LastMo"] = new FinancialMetricDefinition
        {
            Key = "BM_LastMo",
            DisplayName = "Latest Active Month Billings",
            Description =
                "WHAT:\n" +
                "Invoiced revenue in the latest complete month of the selected year that has billing. The current month is not finished, so it is not used.\n\n" +
                "WHY IT MATTERS:\n" +
                "Avoids reading an unfinished month as the latest signal.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Adds up the invoiced revenue for that period.",
            Formula = "SUM(-LedgerAR.Amount) WHERE Period = latest active selected-year period"
        };
        d["BM_2MoAgo"] = new FinancialMetricDefinition
        {
            Key = "BM_2MoAgo",
            DisplayName = "Prior Active Month Billings",
            Description =
                "WHAT:\n" +
                "Invoiced revenue in the selected-year month immediately before the latest active month.\n\n" +
                "WHY IT MATTERS:\n" +
                "Gives a direct month-over-month comparison against the latest billing month.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Adds up the invoiced revenue for the period immediately before the latest active selected-year period.",
            Formula = "SUM(-LedgerAR.Amount) WHERE Period = prior active selected-year period"
        };
        d["BM_Streak"] = new FinancialMetricDefinition
        {
            Key = "BM_Streak",
            DisplayName = "Billing Streak",
            Description =
                "WHAT:\n" +
                "Consecutive selected-year months with non-zero invoiced revenue, counting backward from the latest complete month with billing.\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows sustained billing cadence by partner or project.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Counts consecutive selected-year periods where invoiced revenue is non-zero, on partner rows and project rows alike; the partner row's INFO column gives its active months (months billed, not necessarily in a row).",
            Formula = "COUNT consecutive periods FROM latest active period WHERE billed <> 0"
        };
        d["BM_12MoChart"] = new FinancialMetricDefinition
        {
            Key = "BM_12MoChart",
            DisplayName = "Billings by Partner Chart",
            Description =
                "WHAT:\n" +
                "Horizontal bar chart comparing selected-year invoiced revenue by partner.\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows relative partner contribution to firmwide billings.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Each bar is as wide as the partner's selected-year billings divided by the highest partner total.",
            Formula = "Bar width = partner total / MAX(partner total)"
        };
        d["BM_YoyChart"] = new FinancialMetricDefinition
        {
            Key = "BM_YoyChart",
            DisplayName = "Year-over-Year Growth Chart",
            Description =
                "WHAT:\n" +
                "Diverging bar chart showing each partner's selected-year change versus the prior year.\n\n" +
                "WHY IT MATTERS:\n" +
                "Makes partner-level growth and decline visible without sorting the grid.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Each bar is as wide as the size of the partner's year-over-year change, up or down, divided by the largest such change among the partners.",
            Formula = "Bar width = |YoY| / MAX(|YoY|)"
        };
        d["BM_60MoChart"] = new FinancialMetricDefinition
        {
            Key = "BM_60MoChart",
            DisplayName = "60-Month Billing History by Partner",
            Description =
                "WHAT:\n" +
                "Stacked monthly billings for the five-year window ending in the selected year.\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows seasonality, long-term trend, and partner mix over time.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Each segment is the invoiced revenue of one principal (by employee ID, every partner billed in the five years, not only those in the selected year's grid) for one accounting period, shown in CAD-equivalent. Credits are not stacked; the month's tooltip total is the net.",
            Formula = "Monthly SUM(-LedgerAR.Amount) by PR.Principal"
        };
        d["BM_CombinedGrid"] = new FinancialMetricDefinition
        {
            Key = "BM_CombinedGrid",
            DisplayName = "CAD+USD Combined Grid",
            Description =
                "WHAT:\n" +
                "Partner billings with CAD source rows plus USA source rows converted to CAD-equivalent.\n\n" +
                "WHY IT MATTERS:\n" +
                "Matches the deck's consolidated firmwide view while preserving source-currency auditability in the separate tabs.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "CAD rows are unconverted. USA rows are multiplied by the average USD/CAD rate of the year they were invoiced in: the accountants' final rate for a closed year when one is entered, otherwise the average of the Bank of Canada's daily rates for that year; the current year uses the average of its daily rates so far and is provisional until it closes. A prior-year row in the year-over-year uses the prior year's rate, on both pages.\n\n" + FinancialCaveats.UsRateAwaitingNote,
            Formula = "CAD + SUM over years (USA of the year * that year's average USD/CAD rate)"
        };
        d["BM_CadGrid"] = new FinancialMetricDefinition
        {
            Key = "BM_CadGrid",
            DisplayName = "CAD Only Grid",
            Description =
                "WHAT:\n" +
                "Partner billings on the jobs whose org in Deltek is not USA.\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows the Canadian operating entity without FX conversion.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Adds up the invoiced revenue of the jobs whose org in Deltek is not USA, in its own currency.",
            Formula = "SUM(-LedgerAR.Amount) WHERE OrgBucket = CAD"
        };
        d["BM_UsdGrid"] = new FinancialMetricDefinition
        {
            Key = "BM_UsdGrid",
            DisplayName = "USD Only Grid",
            Description =
                "WHAT:\n" +
                "Partner billings on the jobs whose org in Deltek is USA.\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows the USA source-currency billings before CAD conversion.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Adds up the invoiced revenue of the jobs whose org in Deltek is USA, in US dollars.",
            Formula = "SUM(-LedgerAR.Amount) WHERE OrgBucket = USA"
        };
        d["BM_YearSelector"] = new FinancialMetricDefinition
        {
            Key = "BM_YearSelector",
            DisplayName = "Year Selector",
            Description =
                "WHAT:\n" +
                "Selects the reporting year for the Partner Financials grids and YoY page. The list runs from 2024 to this year, plus any earlier year found in the data loaded.\n\n" +
                "WHY IT MATTERS:\n" +
                "The accounting team's deck is year-based, not trailing-12 based.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "The selected year loads its invoices by accounting month, January to December. The YoY page compares those months to the same months in the prior year.",
            Formula = "Period BETWEEN YYYY01 AND YYYY12"
        };
        d["BM_FxProvisional"] = new FinancialMetricDefinition
        {
            Key = "BM_FxProvisional",
            DisplayName = "FX Provisional Badge",
            Description =
                "WHAT:\n" +
                "It stands beside any page that holds a US dollar amount, and its tooltip names the USD/CAD rate of each year on the page, the days it rests on and the last date. It reads \"FX provisional\", in amber, while the rate of a year on the page that holds US dollars is provisional: that year is not closed (the rate is the average of the Bank of Canada's daily rates so far and moves as days are added), or no published rate applies. Otherwise it reads \"FX rates\". Before the rate tables are set up every year uses its configured rate, and a prior-year row uses its OWN year's configured rate too: on the 2026 page the 2025 rows use the configured 2025 rate, so the two pages agree on 2025.\n\n" +
                "WHY IT MATTERS:\n" +
                "A provisional CAD-equivalent total should not be read as reconciled to the accounting team's final deck.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Shown when a US dollar amount is on the page; provisional when the rate of any year holding one is. A page of the 2025 year alone, whose rate is entered as final, reads \"FX rates\"; for 2025 read this with it:\n\n" + FinancialCaveats.UsRateAwaitingNote,
            Formula = "Shown: a US dollar amount is on the page. Provisional: the rate of any year holding one is provisional"
        };
    }
}
