#nullable enable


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
