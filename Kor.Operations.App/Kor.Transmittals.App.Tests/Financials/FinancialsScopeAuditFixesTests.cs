#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using AppFin = Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Codex whole audit of 20 Dec, area 2 (D02, D05, D101). Compares: one row per project after the base read, the rate
/// check before Recalculate, and what the window shows before its first load. Does NOT compare: the request ordering
/// of RefreshAsync (D01/D03; read in code, a sealed Deltek-backed service with no fake), or the live Deltek joins
/// (D101 read live: 841 of 841 active masters and 10,116 of 10,116 custom-field rows are one per job today). Same-class
/// fault it would miss: a duplicate project row that enters after the base read, in a per-project dictionary.
/// </summary>
public sealed class FinancialsScopeAuditFixesTests
{
    [Fact]
    public void D101_TwoMasterRowsForOneProject_CountOnce()
    {
        var rows = new List<AppFin.FinancialsService.ProjectBaseRow>
        {
            new() { Wbs1 = "31000", Fee = 100 },
            new() { Wbs1 = "31000", Fee = 100 },
            new() { Wbs1 = "31001", Fee = 50 },
        };
        var kept = AppFin.FinancialsService.KeepOneRowPerProject(rows);
        Assert.Equal(new[] { "31000", "31001" }, kept.Select(r => r.Wbs1).ToArray());
        Assert.Equal(150, kept.Sum(r => r.Fee));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    [InlineData(185, true)]
    public void D05_OnlyAPositiveRate_IsUsedToRecalculate(double rate, bool usable)
        => Assert.Equal(usable, AppFin.FinancialsWindow.IsUsableRate(rate));

    [Fact]
    public void D02_BeforeTheFirstLoad_NoTotalsAreShown_AndTheWindowSaysSo()
    {
        var vm = (AppFin.FinancialsViewModel)System.Runtime.CompilerServices.RuntimeHelpers
            .GetUninitializedObject(typeof(AppFin.FinancialsViewModel));
        Assert.Equal(Visibility.Collapsed, vm.TotalsVisibility);
        Assert.False(string.IsNullOrEmpty(vm.DataStateMessage));
        Assert.Equal(Visibility.Visible, vm.DataStateVisibility);
    }
}
