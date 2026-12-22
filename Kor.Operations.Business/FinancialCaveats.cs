#nullable enable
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
        "The last entry, December {1}: ${2:N0} plus US${3:N0}. Account {5}, also named Bad Debt Expense, holds smaller entries in other months.",
        BadDebtAccount, BadDebtLastPeriod / 100, BadDebtLastCad, BadDebtLastUsd, BadDebtAllowanceAccount, BadDebtOtherAccount);

    /// <summary>P8: the two grades a partner or manager has, named apart wherever either is shown.</summary>
    public const string OwnWorkGrade = "Own work grade";
    public const string JobsManagedGrade = "Jobs managed grade";
    public const string TwoGrades =
        "A person can have two grades, and they measure different things. The own work grade (Performance Summary) is about the person's own hours: " +
        "their billable time and the value of their work. The jobs managed grade (the PM and DM views) is about the jobs they manage, whoever did the work: " +
        "hours against the estimate, dollars billed per hour and old receivables. A partner can have a low one and a high other.";
    /// <summary>P8: what the jobs managed grade rests on, said where the own work grade's tests are quoted.</summary>
    public const string JobsManagedBasis =
        "60% of the jobs managed grade rests on hours against the estimate (delivery 30%, estimation accuracy 30%), and the estimate is a formula on the fee, not a budget anyone set. " +
        "It has not been put through the tests the own work grade passed.";

    /// <summary>P12: "utilization" means the billable share everywhere; the Staff Utilization screen's hours against the
    /// 37.5 hour week have this name.</summary>
    public const string HoursVsTarget = "Hours vs Target %";
}
