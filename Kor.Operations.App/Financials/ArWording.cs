#nullable enable
namespace Kor.Operations.Financials;

/// <summary>The Clients page's receivables labels. While Collections is paused nothing is held back, so they say "AR
/// Outstanding" and not "Active AR". The properties follow <see cref="PausedFeatures.Collections"/>.</summary>
public static class ArWording
{
    /// <summary>Row 2-13 (third review, 23 Dec): the rule the code ages by, in place of a statement about what Deltek held one day
    /// ("no open invoice in Deltek has a due date") and of "since invoiced".</summary>
    public const string AgeRule = "Days are counted from the invoice's due date, or from its invoice date when it has no due date. An invoice with neither date has no known age and is not in an over 90 days figure.";
    private const string Aged = " " + AgeRule;

    /// <summary>Row 2-35d: what every receivables figure of the page and of Ask's text holds and leaves out: the assumption on invoices
    /// open in the ledger only (it was on the headline's help alone; row 10652), then the GST sentence. It ends every receivables tooltip.</summary>
    internal const string Basis = " " + FinancialCaveats.AssumeLedgerOnlyInvoicesNotOwed + Gst;

    /// <summary>The At Risk Clients tile and the AR RISK mark of a client (ClientRollupRow.HasArRisk).</summary>
    public static string AtRiskClientsTip => "Clients with more than $5K in AR over 90 days old." + Aged + Basis;
    public static string ArRiskBadgeTip => "Has more than $5K in AR over 90 days old." + Aged + Basis;

    public static string HeadlineLabel => HeadlineLabelWhen(PausedFeatures.Collections);
    public static string HeadlineTip => HeadlineTipWhen(PausedFeatures.Collections) + Basis;
    public static string ColumnHeader => ColumnHeaderWhen(PausedFeatures.Collections);
    public static string ClientColumnTip => ClientColumnTipWhen(PausedFeatures.Collections) + Basis;
    public static string ClientLabel => ClientLabelWhen(PausedFeatures.Collections);
    public static string ClientTip => ClientTipWhen(PausedFeatures.Collections) + Basis;
    public static string AgedLabel => AgedLabelWhen(PausedFeatures.Collections);
    public static string AgedTip => AgedTipWhen(PausedFeatures.Collections) + Basis;
    public static string ProjectColumnTip => ProjectColumnTipWhen(PausedFeatures.Collections) + Basis;

    /// <summary>Q8 (round 3): on every Clients receivables tooltip, since the page sets AR beside billed amounts.</summary>
    private const string Gst = " " + Kor.Operations.Financials.FinancialCaveats.ArIncludesGstShort;

    /// <summary>The 90+ columns of the Clients page (client list and the client's jobs).</summary>
    public static string Aged90ColumnTip => "Open AR more than 90 days old: collection risk." + Aged + Basis;

    /// <summary>The Overview's Fee Billed column (rows 1-12a, 2-7): a pending credit is marked as a pending invoice is.</summary>
    public static string BilledColumnTip => "The job's invoices to date. Italic + amber when some of them, or a credit, are in a month Deltek has not posted yet; they are already in the figure. " + FinancialCaveats.PostedMeansAnySummaryRow;

    /// <summary>The job page's Hourly Extras (row 1-12c).</summary>
    public static string HourlyExtrasTip => "Additional revenue earned from hourly or time-and-materials work billed on top of the fixed contract fee. " + FinancialCaveats.NegativeHourlyBillingLeftOut;

    internal static string HeadlineLabelWhen(bool paused) => paused ? "AR OUTSTANDING, CLIENT JOBS" : "ACTIVE AR, CLIENT JOBS";
    internal static string HeadlineTipWhen(bool paused) => "Client jobs only (the Executive Summary's AR Outstanding is every job). " + (paused
        ? "Every open invoice on them."
        : "Outstanding AR not on a non-Resolved collections case. The number to chase.");
    internal static string ColumnHeaderWhen(bool paused) => paused ? "AR Outstanding" : "Active AR";
    internal static string ClientColumnTipWhen(bool paused) => paused
        ? "Every open invoice on this client's jobs."
        : "Outstanding AR not on a non-Resolved collections case — the actively-recoverable balance for this client. The 'In Collections' column to the right is held separately (legal limbo).";
    internal static string ClientLabelWhen(bool paused) => paused ? "AR OUTSTANDING" : "ACTIVE AR";
    internal static string ClientTipWhen(bool paused) => paused
        ? "This client's open invoices on client jobs."
        : "This client's open invoices on client jobs, not on a non-Resolved collections case.";
    internal static string AgedLabelWhen(bool paused) => paused ? "90+ AGED AR" : "90+ AGED AR (ACTIVE)";
    internal static string AgedTipWhen(bool paused) => (paused
        ? "The part of AR Outstanding over 90 days old."
        : "The part of Active AR over 90 days old (excludes invoices on non-Resolved collections cases).") + Aged;
    internal static string ProjectColumnTipWhen(bool paused) => paused
        ? "Every open invoice on this job."
        : "Open AR not on a non-Resolved collections case.";
}
