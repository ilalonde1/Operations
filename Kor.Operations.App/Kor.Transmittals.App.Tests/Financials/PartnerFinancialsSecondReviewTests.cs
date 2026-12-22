#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Xunit;
using Row = Kor.Operations.Financials.BilledFinancialsService.PartnerBilledRevenueRow;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Codex second review of 21 Dec (row 10464, fin-r3k) on Partner Financials. COMPARES, on fixed rows and a fake load: a year
/// with nothing billed yet, the project count, the months the sparkline plots, the trend mark before June, a cancelled
/// load, and the change % from a negative year. DOES NOT COMPARE: the LedgerAR query or how WPF draws the line.
/// A same-class fault it would NOT catch: a new figure that compares part of a year with all of another.
/// </summary>
public sealed class PartnerFinancialsSecondReviewTests
{
    private static Row R(string wbs1, int period, decimal amount) => new("E1", "Pat", wbs1, "Project " + wbs1, period, "CAD", amount);

    private static PartnerFinancialsViewModel Vm(DateTime today, Func<int, int, CancellationToken, Task<IReadOnlyList<Row>>>? load = null)
        => new(new BilledFinancialsService(new DeltekOdbcOptions(), new FinancialsOptions()), new FinancialsOptions(),
            load ?? ((_, _, _) => Task.FromResult<IReadOnlyList<Row>>(Array.Empty<Row>())), () => today);

    [Fact]
    public void BeforeTheYearsFirstBill_NothingIsCompared_SoNoDeclineShows()
    {
        var vm = Vm(new DateTime(2027, 1, 5));
        vm.ApplyRows(Enumerable.Range(1, 12).Select(m => R("1", 202600 + m, 100m)).ToArray(), 2027);
        Assert.Equal(0.0, vm.CombinedRows.Single(r => r.IsHeader).YoyDelta, 6);
        Assert.Equal(0.0, vm.YoyLastYearTotal, 6);
        Assert.Contains("Nothing is billed in a complete month of 2027 yet", vm.YoyBasisText, StringComparison.Ordinal);
    }

    [Fact]
    public void AFinishedYearWithNothingBilled_IsStillComparedInFull()
    {
        var vm = Vm(new DateTime(2027, 1, 5));
        vm.ApplyRows(new[] { R("1", 202503, 100m) }, 2026);
        Assert.Equal(-100.0, vm.CombinedRows.Single(r => r.IsHeader).YoyDelta, 6);
    }

    [Fact]
    public void TheProjectCount_IsTheSelectedYears()
    {
        var vm = Vm(new DateTime(2026, 6, 1));
        vm.ApplyRows(new[] { R("1", 202603, 100m), R("2", 202503, 100m) }, 2026);
        Assert.StartsWith("1 project |", vm.CombinedRows.Single(r => r.IsHeader).InfoText, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLinePlotsToTheLastBilledMonth_OfAYearStillBeingBilled()
    {
        var rows = new[] { R("1", 202601, 100m), R("1", 202603, 100m) };
        var vm = Vm(new DateTime(2026, 6, 1));
        vm.ApplyRows(rows, 2026);
        Assert.Equal(3, vm.CombinedRows.Single(r => r.IsHeader).PlottedMonths.Length);
        vm = Vm(new DateTime(2027, 6, 1));
        vm.ApplyRows(rows, 2026);
        Assert.Equal(12, vm.CombinedRows.Single(r => r.IsHeader).PlottedMonths.Length);   // finished: its empty months are real
    }

    [Fact]
    public void BeforeJune_ThereIsNoTrendArrow()
    {
        var vm = Vm(new DateTime(2026, 7, 1));
        vm.ApplyRows(new[] { R("1", 202603, 100m) }, 2026);
        Assert.Equal("", vm.CombinedRows.Single(r => r.IsHeader).TrendArrow);
        vm.ApplyRows(Enumerable.Range(1, 6).Select(m => R("1", 202600 + m, 100m)).ToArray(), 2026);
        Assert.Equal("->", vm.CombinedRows.Single(r => r.IsHeader).TrendArrow);   // June: six months, flat
    }

    [Fact]
    public async Task ACancelledSwitch_GoesBackToTheYearShown()
    {
        var vm = Vm(new DateTime(2026, 6, 1), (_, max, _) => max / 100 == 2025
            ? Task.FromCanceled<IReadOnlyList<Row>>(new CancellationToken(canceled: true))
            : Task.FromResult<IReadOnlyList<Row>>(new[] { R("1", 202603, 600m) }));
        await vm.RefreshAsync(CancellationToken.None);
        vm.SelectedYear = 2025;
        Assert.Equal(2026, vm.SelectedYear);
    }

    [Fact]
    public void AChangeFromANegativeYear_HasNoPercent()
    {
        Assert.Equal("-", new PartnerFinancialsYoyRow("Jan", -100, 100).ChangePercentText);
        Assert.NotEqual("-", new PartnerFinancialsYoyRow("Jan", 100, 150).ChangePercentText);
    }
}
