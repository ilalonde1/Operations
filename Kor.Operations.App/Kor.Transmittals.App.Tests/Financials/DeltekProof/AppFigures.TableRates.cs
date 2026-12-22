#nullable enable
using Kor.Operations.PMTools;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>The dollars-per-hour columns of the three Analytics tables, as shown. In the commit of the rule they follow
/// (HistoricalProjectRow.RateRule, waits for Ian's yes): taking that commit out takes these out with it.</summary>
internal static partial class AppFigures
{
    internal static void AnalyticsTableRates(Figures f, HistoricalAnalyticsViewModel vm)
    {
        foreach (var r in vm.FeeBandRows)
        {
            f.Put(Bands + "Fee per hour [$]", r.Band, r.AvgFeePerHr);
            f.Put(Bands + "Net fee per hour [$]", r.Band, r.AvgNetFeePerHr);
            f.Put(Bands + "Median fee per hour [$]", r.Band, r.MedianFeePerHr);
            f.Put(Bands + "Jobs with no rate [n]", r.Band, (double)r.UnratedJobs);
        }
        foreach (var r in vm.ConstructionTypeRows)
        {
            var k = r.ConstructionType.ToUpperInvariant();
            f.Put(Types + "Fee per hour [$]", k, r.AvgFeePerHr);
            f.Put(Types + "Net fee per hour [$]", k, r.AvgNetFeePerHr);
            f.Put(Types + "Median fee per hour [$]", k, r.MedianFeePerHr);
            f.Put(Types + "Jobs with no rate [n]", k, (double)r.UnratedJobs);
        }
        foreach (var r in vm.YearTrendRows)
        {
            var k = r.Year.ToString(System.Globalization.CultureInfo.InvariantCulture);
            f.Put(Years + "Fee per hour [$]", k, r.AvgFeePerHr);
            f.Put(Years + "Net fee per hour [$]", k, r.AvgNetFeePerHr);
            f.Put(Years + "Jobs with no rate [n]", k, (double)r.UnratedJobs);
        }
    }
}
