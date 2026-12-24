#nullable enable
using System.Collections.Generic;
using System.Globalization;

namespace Kor.Operations.Financials;

/// <summary>
/// Round 2, the sceptical partner (row 10464): things a reader of a figure has to be told, each in one place so that the
/// screen, the export, the dictionary and the /ask answer say the same words.
/// </summary>
public static class FinancialCaveats
{
    /// <summary>P11: receivables carry the sales tax, billings do not. The figures are not changed; the words say so.
    /// In code: AR reads AR.InvBalanceSourceCurrency (the invoice's whole balance); billings read the LedgerAR lines on the
    /// five revenue accounts only (BillingSql.InvoiceAccountList), which leaves the tax line out.</summary>
    /// <summary>Q8 (round 3): the short form, on every tooltip of a receivables figure that sits beside a billed one.</summary>
    public const string ArIncludesGstShort = "The balances include the GST on the invoices; billings do not.";

    public const string ArIncludesGst =
        "Receivables (AR) include the GST charged on the invoices; billings do not. So AR is higher than the billed amount of the same invoices by the tax, " +
        "and a figure that sets AR against billings (DSO, AR/Invoiced) is higher by the same share.";

    /// <summary>P10, corrected by item 10 of the leftovers (21 Dec): the general ledger account the year-end bad debt entry is booked
    /// to (its first four digits). It is 7930, not 6930: LedgerMisc holds one journal entry (JE) on 7930 against 1205 (Allowance for
    /// Doubtful Accounts) dated 31 December of each year 2019 to 2025, on 99999-00 (CAD) and from 2024 on 9U999-00 (USA). 6930 holds
    /// 13 month-currency lines since 2020 and neither amount, which is why the first note was taken out (2339d11e).</summary>
    public const string BadDebtAccount = "7930";
    /// <summary>The balance-sheet account the entry is booked against, and the other account of the same name.</summary>
    public const string BadDebtAllowanceAccount = "1205", BadDebtOtherAccount = "6930";
    /// <summary>P10: the last month with a bad debt entry in the general ledger, and its amounts in each currency, as read
    /// from GLSummary on 21 Dec 2026. DeltekProofLiveTests.P10_TheBadDebtNote_IsWhatTheLedgerHolds fails when the ledger
    /// no longer says this (the next year-end entry), so the words cannot go stale unseen.</summary>
    public const int BadDebtLastPeriod = 202512;
    public const decimal BadDebtLastCad = 251_734m;
    public const decimal BadDebtLastUsd = 194_166m;

    /// <summary>P10: said on the P&amp;L, its export and the Net Income tile.</summary>
    public static string BadDebtNote => string.Format(CultureInfo.InvariantCulture,
        "Bad debt: KOR books its allowance for doubtful accounts once a year, in a December journal entry (account {0}, Bad Debt Expense, against account {4}), so the months of a year in progress carry none and their Net Income is before it. " +
        "The last entry as read on 21 December 2026, December {1}: ${2:N0} plus US${3:N0}. Account {5}, also named Bad Debt Expense, holds smaller entries in other months.",
        BadDebtAccount, BadDebtLastPeriod / 100, BadDebtLastCad, BadDebtLastUsd, BadDebtAllowanceAccount, BadDebtOtherAccount);

    // ── Assumptions not yet confirmed by accounting (row 10652, 22 Dec 2026) ──
    // Ian, 22 Dec: "make the educated assumption and build the app. Mark the assumptions as such and provide the questions."
    // Eight of the nine open questions for Daler touch a figure on a screen. Each is said here once, in the words every
    // surface of that figure uses: its definition, its tile caption or tooltip, the P&L workbook and the MCP tool. The
    // amounts are those read from Deltek on 21 December 2026 and are said as of that date. WORDS ONLY: no figure reads
    // these. When accounting answers one, change or remove its sentence here and the surfaces follow.
    // (The ninth, the receivables account 1200.00 against the open invoices, is on no screen and has no sentence.)

    /// <summary>The words every mark carries, so a reader can tell an assumption from a settled rule.</summary>
    public const string NotConfirmed = "not yet confirmed by accounting";

    /// <summary>Question 1: Deltek's statement table puts the labour costing accounts under Revenue, and the GL P&amp;L follows it.</summary>
    public const string AssumeLabourCostingUnderRevenue =
        "Assumption, " + NotConfirmed + ": the GL P&L follows Deltek's statement layout, which puts 11 labour costing accounts under Total Revenue (the Job Cost Variance line). " +
        "If they belong under expenses, Total Revenue and Total Expenses each move by about 158,593 (the amount on those accounts as read on 21 December 2026); Net Income does not move.";

    /// <summary>Question 2: supplier cost booked to a job on an overhead account counts on the job, and the job also carries overhead at the firm's rate.</summary>
    public const string AssumeSupplierCostOnJobs =
        "Assumption, " + NotConfirmed + ": a job's supplier cost includes what is booked to the job on overhead accounts (mostly 7620, legal), and the job also carries overhead at the firm's rate (1.65 times its labour cost unless set otherwise), which may count that cost a second time. " +
        "As read on 21 December 2026 that was 76,625 on active jobs: their Profit and Margin move by up to that amount in all if it should not be counted on the jobs.";

    /// <summary>Question 3: Ian's ruling of 21 Dec 2026 (#157838), which itself says to check with accounting.</summary>
    public const string AssumeOtherIncomeCreditIsIncome =
        "Assumption, KOR's treatment and " + NotConfirmed + ": a credit on the Other Income accounts counts as income, so a gain raises Net Income and a loss lowers it. " +
        "Other Income for January to November 2026 was 4,203.25 as read on 21 December 2026; Other Income and Net Income on both P&Ls change if accounting reads it the other way.";

    /// <summary>Question 4: the year and the rate the mark is about. It is shown only while this rate is the one entered as final for
    /// this year (FxRates.ForYear case a): before the rate tables are set up the configured rate is in use and is marked provisional.</summary>
    public const int UsRateAwaitingYear = 2025;
    public const decimal UsRateAwaiting = 1.3985m;
    /// <summary>Question 4, beside the rate wherever it is named (FxRates.YearNote).</summary>
    public const string UsRateAwaitingShort = "worked out from the accounting team's 2025 figures, " + NotConfirmed;
    /// <summary>Question 4, in full: in the rate's reason and in the definitions that call a closed year's rate final.</summary>
    public const string UsRateAwaitingNote =
        "Assumption, " + NotConfirmed + ": the 2025 US dollar rate of 1.3985 (the rate entered as final for 2025; where the rate tables are not set up yet the configured rate is used instead and is marked provisional) was worked out from the accounting team's 2025 Financial Performance figures; the accountants have not given a rate. " +
        "If their final rate is the Bank of Canada's average for 2025 instead, 2025 US billing shown in Canadian dollars moves by about 550.";

    /// <summary>Question 5: the whole of account 4500 is left out over all orgs, the two entries on it that are not dividends included.</summary>
    public const string AssumeDividendAccountWhollyLeftOut =
        "Assumption, " + NotConfirmed + ": over all orgs the whole of account 4500 is left out of Net Income as the dividend from KOR's own US company, although it also holds two entries that are not dividends (19,014 withholding tax and 3,938 accounting fees, as read on 21 December 2026). " +
        "Net Income over all orgs is 22,952 lower if those two are counted as expenses.";

    /// <summary>Question 7: receivables are the open invoices; invoices open in the ledger only are not counted.</summary>
    public const string AssumeLedgerOnlyInvoicesNotOwed =
        "Assumption, " + NotConfirmed + ": receivables are read from Deltek's open invoices, so old invoices that are open in the ledger only are not counted as owed. " +
        "As read on 21 December 2026 there were 66 of them, net 86,499: if they are owed, AR Outstanding is short by about that amount.";

    /// <summary>Question 8: App.config credits the accounting team (14 May 2026) with putting account 1120 in; the May deck leaves it out.</summary>
    public const string AssumeCashIncludes1120 =
        "Assumption, on a note of 14 May 2026 and " + NotConfirmed + ": operating cash is accounts 1110, 1120 and 1170. The accounting team's May 2026 deck counts 1110 and 1170 only. " +
        "If account 1120 does not belong, Cash is lower by the balance of account 1120.";

    /// <summary>Question 9: the P&amp;Ls show Deltek, before what the accountants adjust outside it.</summary>
    public const string AssumeBeforeAccountantsAdjustments =
        "Assumption, " + NotConfirmed + ": expenses and Net Income are what Deltek holds, before the adjustments made outside Deltek (the monthly Other Expense in the accounting team's deck, 119,052 a month, is a manual number; amortisation is booked once at year end), so they do not match the accounting team's deck. " +
        "No figure here moves on this; when the adjustments are given each month they can be shown.";

    // ── Row 10572 (22 Dec 2026), one block: two assumptions that are not among the questions above ──
    /// <summary>The overhead rate. 1.65 is a setting (Financials.PnL.OverheadRate) and no record of where it came from was found.
    /// "About 1.10" is one line of the accountant reviewer of round 3 (21 December 2026), with no working kept. The rate is NOT
    /// changed here. What 1.10 in place of 1.65 would move: each job's Profit by 0.55 times its labour cost; 0.55 x 2,151,727.62
    /// (the direct labour cost of 12 months, which matched Deltek in the comparison of 21 December 2026) = 1,183,450. The words
    /// name 1.65 as the rate "unless set otherwise", as AssumeSupplierCostOnJobs does: if the setting changes, change them.</summary>
    public const string AssumeOverheadRate =
        "Assumption, " + NotConfirmed + ": a job carries overhead at the firm's overhead rate, which is a setting (1.65 times its labour cost unless set otherwise). A reviewer of these figures in December 2026 put the rate the books imply at about 1.10; the working was not kept. " +
        "At 1.10 in place of 1.65 each job's Profit is higher by 0.55 times its labour cost, and its Margin with it: about 1,183,450 on a year of work (the direct labour cost of 12 months was 2,151,728 as read on 21 December 2026).";
    /// <summary>The same, beside the rate where a cost line names it (the Analytics Cost and Margin tooltips). It names no rate
    /// of ours, so it stays true whatever the setting is.</summary>
    public const string AssumeOverheadRateShort =
        "The overhead rate is an assumption, " + NotConfirmed + ": a reviewer of these figures put the rate the books imply at about 1.10.";

    /// <summary>The Clients screen counts and lists a client only when one of its jobs has a fee, a billing or open AR (D13).
    /// Whether the others count is the partners' to say (row 10572, item 9); the note under Total Clients gives their number.</summary>
    public const string AssumeClientsWithNothingNotCounted =
        "Assumption, not yet confirmed by the partners: a client with no fee, billing or open AR on any job is not counted in Total Clients and is not listed, though it has a project in Deltek. " +
        "If such clients should count, Total Clients is higher by the number given under the figure. No dollar figure moves: those clients have no fee, billing or open AR to add.";
    /// <summary>The line shown under that note; the sentence above is its tooltip.</summary>
    public const string ClientsLeftOutMark = "Leaving them out is an assumption, not yet confirmed by the partners.";

    /// <summary>The assumptions behind the GL P&amp;L's totals and Net Income, and behind the Net Income tile: questions 1, 3, 5 and 9.</summary>
    public static IReadOnlyList<string> PostedPnlAssumptions { get; } = new[]
        { AssumeLabourCostingUnderRevenue, AssumeOtherIncomeCreditIsIncome, AssumeDividendAccountWhollyLeftOut, AssumeBeforeAccountantsAdjustments };

    /// <summary>The assumptions behind the Billed P&amp;L's Net Income: questions 3 and 9 (it holds neither the labour costing accounts nor account 4500).</summary>
    public static IReadOnlyList<string> BilledPnlAssumptions { get; } = new[]
        { AssumeOtherIncomeCreditIsIncome, AssumeBeforeAccountantsAdjustments };

    /// <summary>One block of text for a P&amp;L's export, one assumption to a line: the Posted (GL) set, or the Billed set.</summary>
    public static string PnlAssumptionsNote(bool posted) => string.Join("\n", posted ? PostedPnlAssumptions : BilledPnlAssumptions);

    /// <summary>Row 10707, item 6: the line above the headings of a P&amp;L's export. The notes stood there, in the rows that stay
    /// in view, and could fill a small screen; they are under the table now, and this line says so.</summary>
    public static string PnlNotesPointer(bool ttmBlank) =>
        "The notes are under the table: bad debt, the assumptions " + NotConfirmed + (ttmBlank ? ", and why TTM is blank." : ".");

    /// <summary>P8: the two grades a partner or manager has, named apart wherever either is shown.</summary>
    public const string OwnWorkGrade = "Own work grade";
    public const string JobsManagedGrade = "Jobs managed grade";
    public const string TwoGrades =
        "A person can have two grades, and they measure different things. The own work grade (Performance Summary) is about the person's own hours: " +
        "their billable time and the value of their work. The jobs managed grade (the PM and DM views) is about the jobs they manage, whoever did the work: " +
        "hours against the estimate, dollars billed per hour and old receivables. A partner can have a low one and a high other.";
    /// <summary>P8: what the jobs managed grade rests on, said where the own work grade's tests are quoted.</summary>
    public const string JobsManagedBasis =
        "60% of the jobs managed grade rests on hours against the estimate (delivery 30%, estimation accuracy 30%), and the estimate is worked out by the app, not a budget anyone set: a formula on the fee or, when the app is set to compare with similar jobs, the hours those took. " +
        "It has not been put through the tests the own work grade passed.";

    /// <summary>P12: "utilization" means the billable share everywhere; the Staff Utilization screen's hours against the
    /// 37.5 hour week have this name.</summary>
    public const string HoursVsTarget = "Hours vs Target %";

    // ── Row 10571 (22 Dec 2026): words and labels ──
    /// <summary>Item 2: Partner Financials shows this partner by the name he goes by, as the accounting team's deck does; Deltek, and
    /// so every other Financials screen, has his full first name. An assumption, for Ian to rule on (one name everywhere, or
    /// this): until then the screen that differs says the two are one person. PartnerFinancialsViewModel.DisplayAliases
    /// holds the pair; a test fails if the two drift apart.</summary>
    public const string PartnerShownAs = "Jim DesRoches", PartnerInDeltek = "James DesRoches";
    public const string PartnerShownByAnotherName =
        PartnerShownAs + " is shown here by the name he goes by; Deltek, and the other Financials screens, list him as " + PartnerInDeltek + ". They are one person. " +
        "(An assumption: which name to use on every screen is not yet decided.)";

    // ── The rule questions of the third review (23 Dec 2026; the groundwork of package 5, tag fin-r36-ground) ──
    // Ian's standing ruling: build the best assumption, mark it on screen, put the question to him. Each sentence below is
    // one of those assumptions, said once here; the package that builds the behaviour puts it on its screen. They are the
    // partners' to answer, so they say "not yet confirmed by the partners". WORDS ONLY: no figure reads these.

    /// <summary>The words of a mark whose question is the partners' and not accounting's.</summary>
    public const string NotConfirmedByPartners = "not yet confirmed by the partners";

    /// <summary>Question 1 (rows 2-36, 1-45): the rule's case g. The reason of a rate, and the tools' assumptions lists.</summary>
    public const string NoYearAtThisYearsRate =
        "Assumption, " + NotConfirmedByPartners + ": a US dollar amount that belongs to no year (Deltek's period 0, or a period that cannot be read as a year) is converted at this year's rate.";
    /// <summary>Question 1, inside a line or a tooltip (the "No year" line of a split by year).</summary>
    public const string NoYearAtThisYearsRateShort =
        "an amount of no year is converted at this year's rate: an assumption, " + NotConfirmedByPartners;

    /// <summary>Question 1, on the row of a job's invoices that belong to no year (row 3-8).</summary>
    public const string NoYearInvoicesNote =
        "These US dollar invoices belong to no year, so they are converted at this year's rate: an assumption, " + NotConfirmedByPartners + ".";

    /// <summary>Question 2 (row 1-3a): a final rate entered for a year that is not over is not used (FxRates.ForYear, case a).</summary>
    public const string FinalRateOfARunningYearIgnored =
        "Assumption, " + NotConfirmedByPartners + ": a final rate entered for a year that is not over is not used; until the year closes its rate is the average of its published daily rates so far, provisional.";

    /// <summary>Question 2, inside a rate note (FxRates.YearNote), beside the running year's rate when a final is entered for it.</summary>
    public const string FinalRateOfARunningYearIgnoredShort =
        "the final rate entered for the year is not used until the year closes: an assumption, " + NotConfirmedByPartners;

    /// <summary>Question 3 (row D77): the Billed P&amp;L trend, when the range chosen has no finished month.</summary>
    public const string UnfinishedMonthsCharted =
        "Assumption, " + NotConfirmedByPartners + ": when the range chosen has no finished month, the trend charts its unfinished months; their figures will still move.";

    /// <summary>Question 15 (row 3-28): what the labour cost on Staff Utilization is. The code adds the three timesheet amounts and no
    /// overhead; whether Deltek's amounts already carry a burden is a fact of Deltek's setup that nobody has confirmed.</summary>
    public const string LabourCostAsRecorded =
        "Assumption, " + NotConfirmed + ": labour cost is the recorded labour cost, the sum of the regular, overtime and special overtime amounts on the timesheets as Deltek holds them, with no overhead added by the app. Whether those amounts already carry a burden is not known.";

    // ── Third review, package 1 (23 Dec 2026): the Executive Summary's cash and invoices ──
    /// <summary>Question 4 (row 1-9f): on the Cash tile and in get_cash_position, beside the rate.</summary>
    public const string CashBalanceDateAssumed =
        "Assumption, " + NotConfirmedByPartners + ": all US dollar cash is converted at the rate of the year of the last month Deltek's GL summary holds, also the ledger lines of a new year added to it.";

    /// <summary>Question 5 (row 1-11d): on the Billings trend, beside "Invoices since".</summary>
    public const string FuturePeriodInvoicesCounted =
        "Assumption, " + NotConfirmedByPartners + ": \"Invoices since\" counts every invoice in a period after the last closed month, one entered for a month still to come included.";

    /// <summary>Row 1-8a: said only when there is such cash (CashFinancialsResult.PostedNoLedgerLineNote).</summary>
    public const string PostedCashNoLedgerLineCounted =
        "Counting it is an assumption, " + NotConfirmed + ".";

    /// <summary>Row 1-12d: in get_backlog, whose jobs are client jobs only.</summary>
    public const string BacklogClientJobsOnly =
        "Assumption, " + NotConfirmedByPartners + ": the backlog counts client jobs only; the overhead, staff, partner and intercompany numbers are left out, as they are from billings.";

    /// <summary>Question 7 (row 1-46a): the posted P&amp;L, when account 8200 or 8300 has money and is on no line of Deltek's statement.</summary>
    public const string UnmappedExpenseOfThe8000s =
        "Assumption, " + NotConfirmedByPartners + ": account 8200 or 8300, when it is on no line of Deltek's statement, is counted as an expense, as the Billed P&L counts it; any other account in the 8000s on no line is counted as income.";

    /// <summary>Question 6 (row 1-12c): BillingSql.HourlyPerWbs1 keeps a job's hourly billing only above zero. On the help of Total Fees
    /// and of the job page's Hourly Extras.</summary>
    public const string NegativeHourlyBillingLeftOut =
        "Assumption, " + NotConfirmedByPartners + ": a job whose hourly invoices net below zero (credits larger than the invoices) adds nothing for hourly work to the total fee; the negative is left out.";

    /// <summary>Question 13 (rows 1-12a, 2-37): BillingSql.BilledPerWbs1's test of a posted month. On the help of the billed figures.</summary>
    public const string PostedMeansAnySummaryRow =
        "Assumption, " + NotConfirmedByPartners + ": a month counts as posted for a job as soon as Deltek has posted anything to the job in that month, labour alone included, so an invoice can read as posted before it is. The total does not depend on it.";

    /// <summary>Rows 2-5b and D18: JobCostSql.NotAfterToday on every read of a job's hours. On the help of Hours Spent (the Overview and the job page).</summary>
    public const string HoursAheadNotCounted =
        "Assumption, " + NotConfirmedByPartners + ": time entered under a date after today is not counted until that day, in hours as in cost.";

    /// <summary>Question 13 (row 2-37): the Clients page's cold count and mark (ClientRollupRow.ColdRule, its help).</summary>
    public const string NoActivityDateIsCold =
        "Assumption, " + NotConfirmedByPartners + ": a client KOR has billed for which Deltek gives no date of time or invoice counts as cold.";

    // ── Package 6 of the third review (23 Dec 2026): Analytics, the grades and the manager scores ──

    /// <summary>Rows 3-17: which jobs the estimating and accuracy figures of Analytics take as closed.</summary>
    public const string NotActiveCountsAsClosed =
        "Closed here is every job that is not Active in Deltek (inactive, dormant or with no status): an assumption, " + NotConfirmedByPartners + ".";

    /// <summary>Row 3-42: which hours and which jobs the Analytics figures read.</summary>
    public const string HoursScopeNote =
        "Hours not yet approved count and rejected ones do not; a client job is a project number that does not begin with a letter, with 9 and a letter, or with 99: assumptions, " + NotConfirmedByPartners + ".";

    /// <summary>Row 3-35: <see cref="AssumeSupplierCostOnJobs"/> in one line, for a tooltip beside a supplier share or a net rate.</summary>
    public const string AssumeSupplierCostShort =
        "Supplier cost includes what is booked to the job on overhead accounts: an assumption, " + NotConfirmed + ".";

    /// <summary>Row 3-37: <see cref="AssumeLedgerOnlyInvoicesNotOwed"/> in one line, for a tooltip beside a receivables figure.</summary>
    public const string AssumeLedgerOnlyShort =
        "Invoices open in the ledger only are not counted as owed: an assumption, " + NotConfirmed + ".";
}
