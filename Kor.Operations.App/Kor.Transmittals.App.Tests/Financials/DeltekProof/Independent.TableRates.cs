#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>The dollars-per-hour columns of the three Analytics tables, from the raw rows, under the rule that a job with a
/// posting before 2019 holding labour (Past.Early) gives no rate. In the commit of that rule (waits for Ian's yes).</summary>
internal sealed partial class Independent
{
    /// <summary>For the before-and-after report only (RatesBeforeAfterReport): true calculates the figures item 1 moved as they were
    /// before it, with no job left out. The grades' rates (A3) are not touched by it.</summary>
    internal bool NoRateRule;
    private bool LeftOut(Past x) => !NoRateRule && x.Early;
    private bool LeftOut(string w1) => !NoRateRule && EarlyLabour.Contains(w1);

    private void AnalyticsTableRates(List<Past> shown)
    {
        void Rates(string p, string k, List<Past> jobs, bool median)
        {
            var whole = jobs.Where(x => !LeftOut(x)).ToList();
            var hours = whole.Sum(x => x.Production);
            _f.Put(p + "Fee per hour [$]", k, hours > 0 ? whole.Sum(x => x.Fee) / hours : 0);
            _f.Put(p + "Net fee per hour [$]", k, hours > 0 ? whole.Sum(x => x.Fee - x.Sub) / hours : 0);
            if (median) _f.Put(p + "Median fee per hour [$]", k, Median(whole.Where(x => x.Production >= 50).Select(x => x.Fee / x.Production)));
            _f.Put(p + "Jobs with no rate [n]", k, (double)(jobs.Count - whole.Count));
        }
        foreach (var g in shown.GroupBy(x => BandOf(x.Fee))) Rates(Bands, g.Key, g.ToList(), median: true);
        foreach (var g in shown.GroupBy(x => TypeOf(x.J.W1), StringComparer.Ordinal)) Rates(Types, g.Key, g.ToList(), median: true);
        foreach (var g in shown.Where(x => x.J.M.Open.HasValue).GroupBy(x => x.J.M.Open!.Value.Year))
            Rates(Years, g.Key.ToString(CultureInfo.InvariantCulture), g.ToList(), median: false);
    }
}
