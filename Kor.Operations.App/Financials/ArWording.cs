#nullable enable
namespace Kor.Operations.Financials;

/// <summary>The Clients page's receivables labels. While Collections is paused nothing is held back, so they say "AR
/// Outstanding" and not "Active AR". The properties follow <see cref="PausedFeatures.Collections"/>.</summary>
public static class ArWording
{
    private const string FromInvoiceDate = " Days are counted from the invoice date: no open invoice in Deltek has a due date (one that had would be counted from it).";

    public static string HeadlineLabel => HeadlineLabelWhen(PausedFeatures.Collections);
    public static string HeadlineTip => HeadlineTipWhen(PausedFeatures.Collections);
    public static string ColumnHeader => ColumnHeaderWhen(PausedFeatures.Collections);
    public static string ClientColumnTip => ClientColumnTipWhen(PausedFeatures.Collections);
    public static string ClientLabel => ClientLabelWhen(PausedFeatures.Collections);
    public static string ClientTip => ClientTipWhen(PausedFeatures.Collections);
    public static string AgedLabel => AgedLabelWhen(PausedFeatures.Collections);
    public static string AgedTip => AgedTipWhen(PausedFeatures.Collections);
    public static string ProjectColumnTip => ProjectColumnTipWhen(PausedFeatures.Collections);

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
        : "The part of Active AR over 90 days old (excludes invoices on non-Resolved collections cases).") + FromInvoiceDate;
    internal static string ProjectColumnTipWhen(bool paused) => paused
        ? "Every open invoice on this job."
        : "Open AR not on a non-Resolved collections case.";
}
