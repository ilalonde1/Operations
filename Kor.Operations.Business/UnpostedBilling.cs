#nullable enable
using System;

namespace Kor.Operations.Financials;

/// <summary>
/// THE ONE TEST for "this figure holds billing that is not posted yet" (third review, class K8).
/// It was written inline in nine places, each for a positive amount only, so a pending CREDIT lowered a figure while no
/// mark and no words said so. The amount counts in either direction: the test is on its absolute value, against the
/// floor every other dollar comparison uses (<see cref="AnalyticsThresholds.RoundingDollarFloor"/>).
/// OneDefinitionPerMetricTests reads the IL of every member named HasUnposted* and refuses one that works the answer out without
/// this, except the copies it lists as open.
/// </summary>
public static class UnpostedBilling
{
    /// <summary>True when <paramref name="unposted"/> is an amount, positive (a pending invoice) or negative (a pending credit).</summary>
    public static bool Has(double unposted) => Math.Abs(unposted) > AnalyticsThresholds.RoundingDollarFloor;

    /// <summary>The same for a decimal amount.</summary>
    public static bool Has(decimal unposted) => Has((double)unposted);

    /// <summary>The same for an amount that may be missing: none is no unposted billing.</summary>
    public static bool Has(double? unposted) => unposted is { } v && Has(v);
}
