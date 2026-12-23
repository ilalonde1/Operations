#nullable enable
using System.Collections.Generic;

namespace Kor.Operations.Financials;

internal static partial class FinancialMetricDefinitions
{
    private static void AddBilledPnLMetrics(Dictionary<string, FinancialMetricDefinition> d)
    {
        d["Billed_Revenue"] = new FinancialMetricDefinition
        {
            Key = "Billed_Revenue", Category = "Billed P&L",
            DisplayName = "Billed Revenue",
            Description =
                "WHAT:\n" +
                "Revenue from invoices issued to clients in the months of the date range — the immediate source-of-truth for billed top-line, no GL posting delay.\n\n" +
                "WHY IT MATTERS:\n" +
                "The accounting team's reference Crystal report uses LedgerAR (not PRSummaryMain) for billed revenue because invoices land in AR the moment they're issued, while PRSummaryMain is a posted summary. For real-time cash-flow questions this is the right source.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "SUM(-LedgerAR.Amount) WHERE TransType='IN' AND LEFT(LTRIM(RTRIM(Account)),4) IN ('4001','4003','4210','4220','4240') AND Period from the From month through the To month (whole months, by Deltek accounting period, not by invoice date).\n" +
                "Excludes account 4260 (intercompany). Account 4500 is Dividend Income: it is not billing, so the Billed P&L leaves it out. The GL P&L includes it for CAD; over All orgs it is shown outside the totals, because it is the profit of KOR's own US company, already counted.\n" +
                "Org is the ledger row's own Org, not the project's. All orgs is CAD + USA + BCC: USA rows are converted to CAD before summing, each month at the average US dollar rate of its own year (the accountants' final rate for a closed year when entered, otherwise the average of the Bank of Canada's daily rates; the current year so far is provisional). One org is shown in its own currency: a USA-only view is in USD, not converted.\n" +
                "Revenue is stored as negative Amount in LedgerAR (accounting convention) — the unary minus flips it.\n\n" + FinancialCaveats.UsRateAwaitingNote,
            Formula = "SUM(-LedgerAR.Amount) FILTER (TransType='IN', Account prefix in canonical revenue accounts, Period in range, by ledger Org; USA converted to CAD when all orgs)"
        };
        d["Billed_Expenses"] = new FinancialMetricDefinition
        {
            Key = "Billed_Expenses", Category = "Billed P&L",
            DisplayName = "Billed Expenses",
            Description =
                "WHAT:\n" +
                "Operating expenses for the range — pulled from the four ledger tables (AR, AP, EX, Misc) so we see costs that have hit the books even before GL posting catches up.\n\n" +
                "WHY IT MATTERS:\n" +
                "Pairing this with Billed Revenue gives a true-up of margin at billing-time, not at posting-time. Lets leadership ask 'are we making money on the work we just invoiced?' without waiting on month-end close.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Combined sum of LedgerAR + LedgerAP + LedgerEX + LedgerMisc entries whose accounting Period is in the range's months, leaving out the lines Deltek marks not to post to the general ledger (SkipGL = 'Y': second copies, among them the payroll lines with a blank Org). Each line equals the general ledger. Account scope = 5xxx + 6xxx + 7xxx (Reimbursable / Direct / Indirect Expenses) PLUS 8200 (Goodwill/Settlement) and 8300 (Bank Charges), which the KOR accountant classifies as operating expense even though they live in the 8000 'Other' range.\n" +
                "Two KOR-specific exclusions (Batch 73, verified Feb 2026 via SSMS sub-ledger + GLSummary queries against the accountant's Income Statement):\n" +
                "  - Account 7290 'Misc. Indirect Expenses' is a Deltek SUSPENSE / pre-posting accrual bucket — it shows $111K in sub-ledgers for Feb 2026 but ZERO rows in GLSummary, and the accountant's chart of accounts doesn't list it. Including it overstated expenses by ~$103K/month.\n" +
                "  - Account 7970 'Realized / Unrealized Gain & Loss' is NON-OPERATING — the accountant reports it under Other Income / Other Charges, so the Billed P&L Expense headline excludes it and routes it to Other Income.\n" +
                "Org and currency: by the ledger row's own Org. All orgs is CAD + USA + BCC; USA rows are converted to CAD, each month at the average US dollar rate of its own year (final for a closed year, provisional for the current one). One org is shown in its own currency: a USA-only view is in USD, not converted. Exclusion/inclusion lists are configurable via FinancialsOptions.BilledExpenseAccountExcludes / Includes.\n\n" + FinancialCaveats.UsRateAwaitingNote,
            Formula = "SUM(LedgerAR + LedgerAP + LedgerEX + LedgerMisc, SkipGL <> 'Y') WHERE Account in {5xxx, 6xxx, 7xxx, 8200, 8300} AND Account prefix NOT IN {7290, 7970}, Period in range, by ledger Org; USA converted to CAD when all orgs"
        };
        d["Billed_Net"] = new FinancialMetricDefinition
        {
            Key = "Billed_Net", Category = "Billed P&L",
            DisplayName = "Billed Net Income",
            Description =
                "WHAT:\n" +
                "Net income (revenue plus other income minus expenses) for the date range, on a billed/invoiced basis.\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows real margin earned on the work invoiced in the period. It differs from the Posted GL net because the two hold different accounts (the GL P&L also counts income that is not billing, such as the dividend from KOR's own US company, account 4500, which this figure leaves out and names under the card), not because of a posting delay: Deltek's posted GL summary runs behind its ledgers only inside the running month.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Billed Revenue + Other Income − Billed Expenses (revenue and expenses as defined above). Other Income is accounts " +
                "8xxx (less 8200 and 8300, which count as expenses) plus 7970, counted credit-positive: a gain (a credit) raises " +
                "Net Income and a loss lowers it.\n\n" + FinancialCaveats.AssumeOtherIncomeCreditIsIncome + "\n\n" + FinancialCaveats.AssumeBeforeAccountantsAdjustments,
            Formula = "Billed_Revenue + Other_Income (credit-positive) - Billed_Expenses"
        };
        d["Billed_Margin"] = new FinancialMetricDefinition
        {
            Key = "Billed_Margin", Category = "Billed P&L",
            DisplayName = "Billed Margin",
            Description =
                "WHAT:\n" +
                "Billed net income as a percent of billed revenue for the range.\n\n" +
                "WHY IT MATTERS:\n" +
                "Comparable across periods regardless of revenue scale. Left blank when revenue is near zero, where a ratio would mislead.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Billed Net / Billed Revenue, signed. Blank when Billed Revenue is between -$0.01 and $0.01.",
            Formula = "Billed_Net / Billed_Revenue (blank when revenue is zero)"
        };
        d["Billed_Reconciliation"] = new FinancialMetricDefinition
        {
            Key = "Billed_Reconciliation", Category = "Billed P&L",
            DisplayName = "Billed vs Posted GL Reconciliation",
            Description =
                "WHAT:\n" +
                "Delta between Billed-side revenue (LedgerAR) and Posted-side revenue (GLSummary) over the same range. Positive delta = invoices issued but not yet posted into the GL.\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows any difference between the invoices and the revenue in the general ledger for the same months. Deltek's general ledger is posted month by month: on 21 Dec 2026 it held every month through November 2026 and the ledgers equalled it, so a difference is not a posting lag: look at the accounts and months it sits in.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Billed (range) = SUM from LedgerAR per Billed_Revenue.\n" +
                "Posted (range) = SUM from GLSummary on the same canonical revenue accounts, same months, same org and same currency.\n" +
                "Delta = Billed - Posted. In CAD, except a USA-only view, which is in USD.",
            Formula = "Billed_Range - Posted_Range (both on canonical revenue accounts, same org and currency)"
        };
    }
}
