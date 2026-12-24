#nullable enable
using System.Collections.Generic;

namespace Kor.Operations.Financials;

internal static partial class FinancialMetricDefinitions
{
    /// <summary>Row 10707, item 6: the end of the Revenue and Expenses cards' definitions. The Billed P&amp;L holds none of the
    /// labour costing accounts, so its cards leave this off (<see cref="BilledCardTooltip"/>).</summary>
    internal const string LabourCostingOnPostedOnly = "\n\nOn Posted GL only: " + FinancialCaveats.AssumeLabourCostingUnderRevenue;

    /// <summary>The tooltip of a P&amp;L card on the Billed basis: the definition without what is true of Posted GL only.</summary>
    internal static string? BilledCardTooltip(string key) => TryGetTooltipText(key)?.Replace(LabourCostingOnPostedOnly, "", System.StringComparison.Ordinal);

    private static void AddGlPnLMetrics(Dictionary<string, FinancialMetricDefinition> d)
    {
        // GL P&L (read-only): definitions for the executive report window.
        d["GlPnL_DateRange"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_DateRange",
            DisplayName = "P&L Date Range",
            Description =
                "WHAT:\n" +
                "The accounting period range used to build the P&L columns.\n\n" +
                "WHY IT MATTERS:\n" +
                "Sets which months and executive rollups (current, YTD, trailing) are shown.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Every month from the From date's month through the To date's month, whatever the days picked. \"Whole months\" is said only when every month in the range has ended; a range that reaches the month in progress names it as not finished, with the date its figures run to, beside the totals and in the workbook. A finished month with nothing posted (or billed) shows $0.",
            Formula = ""
        };
        d["GlPnL_Table"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_Table",
            DisplayName = "P&L Table",
            Description =
                "WHAT:\n" +
                "The Deltek GL income statement definition used for grouping lines.\n\n" +
                "WHY IT MATTERS:\n" +
                "Different GL tables can produce different section layouts and account groupings.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "The headings and account groups set up in Deltek for that layout say which accounts add up into each line.",
            Formula = ""
        };
        d["GlPnL_Org"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_Org",
            DisplayName = "Org Filter",
            Description =
                "WHAT:\n" +
                "Optional organization (Org) filter applied to the P&L.\n\n" +
                "WHY IT MATTERS:\n" +
                "Lets leadership view a specific legal entity or org rollup (e.g., CAD, USA).\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Keeps only the rows of the selected Org before the lines are added up, in that org's own currency (USA in USD). " +
                "(All) adds CAD, USA and BCC, with USA converted to CAD, each month at the average US dollar rate of its own year.",
            Formula = ""
        };
        d["GlPnL_FlipSign"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_FlipSign",
            DisplayName = "Show revenue as positive",
            Description =
                "WHAT:\n" +
                "Ticked, revenue is shown as a positive amount and expenses as negative. Not ticked, every amount keeps the sign Deltek stores it with.\n\n" +
                "WHY IT MATTERS:\n" +
                "Some GL setups store income as negative (credits) and expenses as positive (debits). Flipping can make the report easier to read.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Turns the sign of every general ledger amount before it is shown.",
            Formula = ""
        };
        d["GlPnL_HideZeros"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_HideZeros",
            DisplayName = "Hide Zeros",
            Description =
                "WHAT:\n" +
                "Hides lines that are zero across all displayed periods.\n\n" +
                "WHY IT MATTERS:\n" +
                "Reduces noise so executives can focus on meaningful drivers.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Suppresses rows that have 0 across all period columns.",
            Formula = ""
        };
        d["GlPnL_RevenuePeriod"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_RevenuePeriod",
            DisplayName = "Revenue (Range)",
            Description =
                "WHAT:\n" +
                "Total revenue summed across every month in the selected date range.\n\n" +
                "WHY IT MATTERS:\n" +
                "Top-line view that matches what the From/To pickers show in the grid.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Sums the Total Revenue Summary row across all displayed period columns." + LabourCostingOnPostedOnly,
            Formula = ""
        };
        d["GlPnL_ExpensesPeriod"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_ExpensesPeriod",
            DisplayName = "Expenses (Range)",
            Description =
                "WHAT:\n" +
                "Total expenses summed across every month in the selected date range.\n\n" +
                "WHY IT MATTERS:\n" +
                "Cost view that matches what the From/To pickers show in the grid.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Sums the Total Expenses Summary row across all displayed period columns. On Posted (GL) that row carries the " +
                "opposite sign to revenue, so the card shows it with its sign turned: Revenue - Expenses = Net Income on the cards. " +
                "On Billed the row is already the amount spent and is shown as it is." + LabourCostingOnPostedOnly,
            Formula = ""
        };
        d["GlPnL_NetIncomePeriod"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_NetIncomePeriod",
            DisplayName = "Net Income (Range)",
            Description =
                "WHAT:\n" +
                "Net income summed across every month in the selected date range.\n\n" +
                "WHY IT MATTERS:\n" +
                "Single-number view of profitability over the displayed window.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Sums the Net Income Summary row across all displayed period columns. " +
                "On Billed that row is Revenue + Other Income - Expenses; Other Income is named under the figure when there is any. " +
                "The dividend from KOR's own US company (account 4500) is said under the figure with its amount: Billed never holds it; " +
                "Posted GL over All orgs leaves it out (that company's profit is already counted) and shows it as its own line; Posted GL " +
                "for one org holds it, names it again as its own line and gives a second row, Net Income without the dividend. " +
                "So the three Net Incomes (this card on Billed, this card on Posted GL, and the Executive Summary tile) are different figures. " +
                "For Posted GL the sign depends on the \"Show revenue as positive\" box; the default sign convention " +
                "is configured so revenue is positive and expenses are negative, giving a " +
                "signed Net Income directly.\n\n" + FinancialCaveats.BadDebtNote + "\n\n" +
                FinancialCaveats.AssumeOtherIncomeCreditIsIncome + "\n\n" +
                "On Posted GL only (Billed never holds account 4500): " + FinancialCaveats.AssumeDividendAccountWhollyLeftOut + "\n\n" + FinancialCaveats.AssumeBeforeAccountantsAdjustments,
            Formula = ""
        };
        d["GlPnL_NetMarginPeriod"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_NetMarginPeriod",
            DisplayName = "Net Margin (Range)",
            Description =
                "WHAT:\n" +
                "Net income as a percentage of revenue over the selected date range.\n\n" +
                "WHY IT MATTERS:\n" +
                "Normalizes profitability so it is comparable across time and orgs.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Net Margin = Net Income (range) / Revenue (range). The calculation uses signed revenue so the margin sign follows the displayed P&L convention.",
            Formula = "Net Income (range) / Revenue (range)"
        };
        d["GlPnL_NetIncomeTrend"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_NetIncomeTrend",
            DisplayName = "Net Income Trend",
            Description =
                "WHAT:\n" +
                "Net income by month, up to 12 months, for the selected range.\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows momentum and volatility at a glance.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Uses the Summary Net Income row. On Posted (GL) the chart ends at the last posted month in the range; on Billed it " +
                "ends at the range's last month. The line and the bars show the same figures on the same scale.",
            Formula = ""
        };
        d["GlPnL_RevVsExpTrend"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_RevVsExpTrend",
            DisplayName = "Revenue vs Expenses Trend",
            Description =
                "WHAT:\n" +
                "Stacked view of revenue and expenses by month, up to 12 months, for the selected range.\n\n" +
                "WHY IT MATTERS:\n" +
                "Makes margin compression and cost expansion visually obvious.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Uses the sizes, without sign, of Total Revenue and Total Expenses from the Summary rows, over the same months as the Net Income Trend.",
            Formula = ""
        };
        d["GlPnL_LineItem"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_LineItem",
            DisplayName = "P&L Line Item",
            Description =
                "WHAT:\n" +
                "A reporting line that rolls up one or more GL accounts.\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows which cost or income drivers are moving the business.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "The account ranges of each line are set up in Deltek, in the statement layout selected.",
            Formula = ""
        };
        d["GlPnL_PeriodColumn"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_PeriodColumn",
            DisplayName = "Accounting Period",
            Description =
                "WHAT:\n" +
                "A single accounting period column from Deltek: one month.\n\n" +
                "WHY IT MATTERS:\n" +
                "Period-by-period view helps pinpoint when changes occurred.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Adds up the general ledger's amounts for the period into each P&L line.",
            Formula = ""
        };
        d["GlPnL_Current"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_Current",
            DisplayName = "Current",
            Description =
                "WHAT:\n" +
                "The value for the last month in the selected range that is posted (Posted GL) or billed (Billed).\n\n" +
                "WHY IT MATTERS:\n" +
                "Acts as the headline month for the report.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "The latest month in the range that is not after the last posted (or billed) month. Later months in the range are " +
                "not Current: they have nothing posted or billed yet.",
            Formula = ""
        };
        d["GlPnL_Prior"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_Prior",
            DisplayName = "Prior",
            Description =
                "WHAT:\n" +
                "The value for the month immediately before Current.\n\n" +
                "WHY IT MATTERS:\n" +
                "Provides a quick baseline for month-over-month change.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Uses the column just before Current. Blank when the range starts at Current.",
            Formula = ""
        };
        d["GlPnL_MoM"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_MoM",
            DisplayName = "MoM Change",
            Description =
                "WHAT:\n" +
                "Change from Prior to Current.\n\n" +
                "WHY IT MATTERS:\n" +
                "Highlights the immediate drivers moving the latest month.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Current less Prior. Blank when there is no Prior.",
            Formula = ""
        };
        d["GlPnL_MoMPct"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_MoMPct",
            DisplayName = "MoM %",
            Description =
                "WHAT:\n" +
                "Month-over-month change expressed as a percentage of Prior.\n\n" +
                "WHY IT MATTERS:\n" +
                "Normalizes changes so small and large lines are comparable.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "The change from Prior to Current (Current less Prior), divided by Prior. Blank when there is no Prior, when Prior is 0, and when Prior is not an amount of the line's own kind: zero or less on a revenue line or on Net Income (a loss), zero or more on an expense line (a credit). A percent of such a month would read backwards.",
            Formula = ""
        };
        d["GlPnL_YTD"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_YTD",
            DisplayName = "Year-to-Date (YTD)",
            Description =
                "WHAT:\n" +
                "Sum of periods from the start of the fiscal year through Current.\n\n" +
                "WHY IT MATTERS:\n" +
                "Used for leadership reporting and progress against annual expectations.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Sums period columns from fiscal-year start through Current (configured start month). Blank when the range does not " +
                "reach back to the start of Current's fiscal year.",
            Formula = ""
        };
        d["GlPnL_TTM"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_TTM",
            DisplayName = "Trailing 12 Months (TTM)",
            Description =
                "WHAT:\n" +
                "Sum of the 12 months ending at Current.\n\n" +
                "WHY IT MATTERS:\n" +
                "Smooths seasonality and provides a stable view of run-rate performance.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Sums the 12 period columns ending at Current. Blank when the range holds fewer than 12 months up to Current.",
            Formula = ""
        };
        d["GlPnL_PctOfRevenue"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_PctOfRevenue",
            DisplayName = "% of Revenue",
            Description =
                "WHAT:\n" +
                "Each line expressed as a percentage of Total Revenue for the Current period.\n\n" +
                "WHY IT MATTERS:\n" +
                "Makes cost structure and overhead intensity immediately obvious.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Pct of Revenue = Current / Total Revenue (Current). Blank when that revenue is zero or less.\n\n" +
                "The second net row (Net Income with, or without, the dividend from KOR's own US company) is a share of the revenue on its own basis: Total Revenue with, or without, that dividend. The lines that open from that row are shares of the same revenue.",
            Formula = ""
        };
        d["GlPnL_Export"] = new FinancialMetricDefinition
        {
            Key = "GlPnL_Export",
            DisplayName = "Export to Excel",
            Description =
                "WHAT:\n" +
                "Exports the current P&L view to an Excel workbook.\n\n" +
                "WHY IT MATTERS:\n" +
                "Supports executive distribution, offline review, and retaining consistent formatting.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Writes the same table shown on-screen (respecting Hide Zeros) to a formatted .xlsx file, with the months, the org " +
                "and the currency above it. In Both, writes two workbooks of the one load, Billed and Posted; " +
                "while the posted figures are still loading, or could not be loaded, it says so and writes the Billed one alone.",
            Formula = ""
        };
    }
}
