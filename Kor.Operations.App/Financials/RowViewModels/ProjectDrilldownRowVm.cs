#nullable enable
using System.Globalization;

namespace Kor.Operations.Financials;

public sealed class ProjectDrilldownRowVm
{
    public string Wbs1 { get; }
    public string ProjectName { get; }
    public string Pm { get; }
    public string OverByHoursText { get; }
    public string PercentEngUsedText { get; }
    public string PercentBilledText { get; }
    public string PercentBilledWithUnpostedText { get; }
    public bool   HasUnpostedBilling { get; }

    public ProjectDrilldownRowVm(
        string wbs1,
        string projectName,
        string pm,
        double overByHours,
        double percentEngUsed,
        double percentBilled,
        double estimatedPercentBilled,
        bool hasUnpostedBilling,
        bool hasFee = true)
    {
        Wbs1 = wbs1 ?? string.Empty;
        ProjectName = projectName ?? string.Empty;
        Pm = pm ?? string.Empty;
        OverByHoursText = string.Format(CultureInfo.CurrentCulture, "{0:N1} hrs", overByHours);
        // Row 10707: a share that rounds to nothing has no minus sign, and a job with no fee has no billed share (a dash, as on the Overview).
        PercentEngUsedText = PercentText.Of(percentEngUsed, "P1");
        PercentBilledText = hasFee ? PercentText.Of(percentBilled, "P1") : PercentText.None;
        PercentBilledWithUnpostedText = hasFee ? PercentText.Of(estimatedPercentBilled, "P1") : PercentText.None;
        HasUnpostedBilling = hasUnpostedBilling;
    }
}
