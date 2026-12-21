#nullable enable
using System.Collections.Generic;
using System.Globalization;
using ClosedXML.Excel;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.Tests.Financials;

/// <summary>
/// Codex whole audit of 20 Dec, worker 4, P&amp;L side (D77, D82-D84). Compares: the shared comparison-window rule
/// (Current / Prior / YTD / TTM), the blank workbook cell for a missing comparison, and the Billed summary cards'
/// sign and labels. Does NOT compare: the presenters' grid binding, mode switching and drill (WPF; read in code), the
/// GL SQL (Deltek; read in code). Same-class fault it would miss: a third P&amp;L surface computing its own windows.
/// </summary>
public sealed class PnlAuditW4Tests
{
    private static int[] Months(int fromYyyymm, int count)
    {
        var list = new List<int>();
        var y = fromYyyymm / 100;
        var m = fromYyyymm % 100;
        for (var i = 0; i < count; i++)
        {
            list.Add((y * 100) + m);
            m++;
            if (m > 12) { m = 1; y++; }
        }
        return list.ToArray();
    }

    [Fact]
    public void D77_Ttm_IsTheTwelveMonthsEndingAtCurrent_NotTheLastTwelveShown()
    {
        // 14 months shown, 12 posted: Current is month 12 and TTM is months 1-12 (it used to be months 3-14).
        var periods = Months(202501, 14);
        var w = GlProfitLossService.ExecutiveWindow(periods, lastPostedPeriod: periods[11], fyStartMonth: 1);
        Assert.Equal(11, w.CurrentIndex);
        Assert.Equal(Enumerable(0, 12), w.TtmIndexes);
    }

    [Fact]
    public void D77_AOneMonthRange_HasNoPriorNoTtm_AndNoYtdUnlessItIsTheYearStart()
    {
        var june = new[] { 202606 };
        var w = GlProfitLossService.ExecutiveWindow(june, lastPostedPeriod: null, fyStartMonth: 1);
        Assert.Equal(-1, w.PriorIndex);
        Assert.Null(w.TtmIndexes);
        Assert.Null(w.YtdIndexes);

        var january = GlProfitLossService.ExecutiveWindow(new[] { 202601 }, null, fyStartMonth: 1);
        Assert.Equal(new[] { 0 }, january.YtdIndexes);
    }

    [Fact]
    public void D83_AMissingComparison_IsABlankCell_NotZero()
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("t");
        BilledFinancialsPresenter.SetNullable(ws.Cell(1, 1), null);
        BilledFinancialsPresenter.SetNullable(ws.Cell(1, 2), 0.25m);
        Assert.True(ws.Cell(1, 1).IsEmpty());
        Assert.Equal(0.25, ws.Cell(1, 2).GetDouble(), 6);
    }

    [Fact]
    public void D82_ANetNegativeRevenueMonth_IsShownNegative()
    {
        var vm = Summarised(revenue: -100m, expenses: 40m, net: -140m, periods: new[] { 202605 }, maxBilled: 202605);
        Assert.NotEqual(100m.ToString("C0", CultureInfo.CurrentCulture), vm.SummaryRevenue);
        Assert.Equal((-100m).ToString("C0", CultureInfo.CurrentCulture), vm.SummaryRevenue);
    }

    [Fact]
    public void D84_BilledThrough_IsCappedAtTheRange_AndTheMonthsAreNamed()
    {
        var vm = Summarised(revenue: 100m, expenses: 25m, net: 75m, periods: new[] { 202603, 202604, 202605 }, maxBilled: 202611);
        Assert.Contains("Billed through May 2026", vm.AsOfLabel);
        Assert.Contains("Whole months", vm.AsOfLabel);
    }

    private static BilledFinancialsViewModel Summarised(decimal revenue, decimal expenses, decimal net, int[] periods, int maxBilled)
    {
        var vm = new BilledFinancialsViewModel(new FinancialsOptions());
        var last = periods[^1];
        vm.ApplySummary(new BilledFinancialsResult(
            Periods: periods,
            PeriodColumnNames: System.Array.ConvertAll(periods, p => p.ToString(CultureInfo.InvariantCulture)),
            Lines:
            [
                new BilledLine("Revenue", "Total Revenue", "GrandTotal", 0, 0, new Dictionary<int, decimal> { [last] = revenue }),
                new BilledLine("Expenses", "Total Expenses", "GrandTotal", 1, 0, new Dictionary<int, decimal> { [last] = expenses }),
                new BilledLine("Net", "Net Income", "GrandTotal", 2, 0, new Dictionary<int, decimal> { [last] = net }),
            ],
            NetIncomeTrendValues: [],
            RevenueTrendValues: [],
            ExpenseTrendValues: [],
            TrendLabels: [],
            MaxBilledPeriod: maxBilled,
            Reconciliation: new BilledPostedReconciliation(revenue, revenue, 0m, maxBilled)));
        return vm;
    }

    private static int[] Enumerable(int start, int count) => System.Linq.Enumerable.Range(start, count).ToArray();
}
