#nullable enable
using System;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// The third Codex review of Financials, package 5 (23 Dec 2026): the rows left open after commit ec95812e, one test or
/// more a row; docs/fin-review-evidence/third-review-package-5-2026-12-23.txt names each beside its row.
/// COMPARES: what each test's name says, on a built input. No test here reads Deltek or any database.
/// DOES NOT COMPARE: what a screen draws (the XAML is read as text where a row is about a binding or a header); whether
/// Deltek holds the input a row describes (the ledger marks those "not checked").
/// A same-class fault it would NOT catch: the same mistake on a screen that is not one of the PM Tools ones named here.
/// </summary>
public sealed class ThirdReviewPackage5RowsTests
{
    // ── Class K8: the one "has unposted billing" rule ──
    [Theory]
    [InlineData(20.0, true)]
    [InlineData(-20.0, true)]      // a pending credit counts: the fault of the nine inline copies
    [InlineData(0.0041, true)]
    [InlineData(-0.0041, true)]
    [InlineData(0.004, false)]     // the floor itself is not an amount
    [InlineData(-0.004, false)]
    [InlineData(0.0, false)]
    public void UnpostedBilling_Has_CountsAnAmountInEitherDirection_AboveTheFloor(double unposted, bool has)
    {
        Assert.Equal(has, UnpostedBilling.Has(unposted));
        Assert.Equal(has, UnpostedBilling.Has((double?)unposted));
        Assert.Equal(has, UnpostedBilling.Has((decimal)unposted));
        Assert.False(UnpostedBilling.Has((double?)null));
        Assert.Equal(0.004, AnalyticsThresholds.RoundingDollarFloor);   // the floor is the shared one, not a new literal
    }

    // ── Row 3-16, the PM row: 100 posted and a credit of 20 pending on a fee of 100 ──
    [Fact]
    public void UnpostedCredit_IsMarkedOnThePmRow()
    {
        var row = PmProjectRow.FromProject(new FinancialsProjectRow { Wbs1 = "1", Org = "CAD", Fee = 100, FeeBilled = 100, UnpostedFeeBilled = -20 }, 1.36);
        Assert.Equal(0.8, row.PercentBilledWithUnposted, 6);
        Assert.True(row.HasUnpostedBilling);   // the mark, and the "unposted" words of the AI context, follow this
    }
}
