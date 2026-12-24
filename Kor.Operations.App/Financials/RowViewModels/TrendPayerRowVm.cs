#nullable enable
using System;
using System.Globalization;

namespace Kor.Operations.Financials;

public sealed class TrendPayerRowVm
{
    public string Wbs1 { get; }
    public string ProjectName { get; }
    public string Pm { get; }
    public string PayerName { get; }
    public string AmountText { get; }
    public string BilledText { get; }
    public string ArOutstandingText { get; }
    public string ArVsBilledText { get; }

    public TrendPayerRowVm(
        string wbs1,
        string projectName,
        string pm,
        string payerName,
        double amount,
        double? billedAmount,
        double? arOutstandingAmount)
    {
        Wbs1 = wbs1 ?? string.Empty;
        ProjectName = projectName ?? string.Empty;
        Pm = pm ?? string.Empty;
        PayerName = payerName ?? string.Empty;
        AmountText = amount.ToString("C0", CultureInfo.CurrentCulture);
        BilledText = Money(billedAmount);
        ArOutstandingText = Money(arOutstandingAmount);
        ArVsBilledText = Ratio(arOutstandingAmount, billedAmount);
    }

    /// <summary>E1 (second review 21 Dec): an amount that could not be read is a dash, never $0.</summary>
    internal static string Money(double? amount) => amount?.ToString("C0", CultureInfo.CurrentCulture) ?? "—";

    /// <summary>E1/E8: a share of a positive amount only; with nothing (or a credit) to divide by it is "n/a", never 0%.</summary>
    internal static string Ratio(double? part, double? whole)
        => part is null || whole is null ? "—"
            : whole > AnalyticsThresholds.RoundingDollarFloor ? PercentText.Of(part.Value / whole.Value, "P1")   // 1-32b: no "-0.0%"
            : "n/a";
}
