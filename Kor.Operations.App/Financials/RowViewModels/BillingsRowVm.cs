#nullable enable
using System.Globalization;

namespace Kor.Operations.Financials;

public sealed class BillingsRowVm
{
    public string Wbs1 { get; }
    public string ProjectName { get; }
    public string Pm { get; }
    public string FeeBilledWithUnpostedText { get; }
    public string FeeText { get; }
    public string PercentBilledText { get; }
    public string PercentBilledWithUnpostedText { get; }
    public string ContributionText { get; }
    public bool   HasUnpostedBilling { get; }

    public BillingsRowVm(
        string wbs1,
        string projectName,
        string pm,
        double feeBilled,
        double unpostedFeeBilled,
        double fee,
        double percentBilled,
        double estimatedPercentBilled,
        double contributionPercent,
        bool hasUnpostedBilling,
        bool hasContribution = true)
    {
        Wbs1 = wbs1 ?? string.Empty;
        ProjectName = projectName ?? string.Empty;
        Pm = pm ?? string.Empty;
        FeeBilledWithUnpostedText = (feeBilled + unpostedFeeBilled).ToString("C0", CultureInfo.CurrentCulture);
        FeeText = fee.ToString("C0", CultureInfo.CurrentCulture);
        PercentBilledText = PercentText.Share(percentBilled, fee, "P1");
        PercentBilledWithUnpostedText = PercentText.Share(estimatedPercentBilled, fee, "P1");
        // 1-32a (third review, 23 Dec): a share of a scope whose billing adds up to nothing is a dash; it read 0.0%.
        ContributionText = hasContribution ? PercentText.Of(contributionPercent, "P1") : PercentText.None;
        HasUnpostedBilling = hasUnpostedBilling;
    }
}
