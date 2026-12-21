#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Kor.Operations.Financials.Loaders;
using Xunit;
using T = Kor.Operations.Tests.Financials.Executive.ExecutiveSummaryTestSupport;

namespace Kor.Operations.Tests.Financials.Executive;

/// <summary>
/// Codex second review of 21 Dec, Executive Summary (row 10464, fin-r3h). Compares: the detail window's summary lines, sort
/// and copied text; which AR projects are left out; what the five-minute cache keeps and what a cancelled load does; the
/// banner lines and tile reasons after a failed read; the utilization row's figures; the closed-month rule on a month's
/// last day. Does NOT compare: the Deltek SQL, the XAML headers and bindings, the alert window's value line (read in code).
/// Same-class fault it would miss: a new list on the detail window that the copied text does not carry - except through
/// <see cref="EveryListTheDetailShows_IsInTheCopiedText"/>, whose lists are written out by hand.
/// </summary>
public sealed class ExecutiveSecondReviewTests
{
    private static string C0(double v) => v.ToString("C0", CultureInfo.CurrentCulture);

    [Fact]
    public void E9_BillingsDetail_CountsUnpostedInvoices_LikeItsTile()
    {
        var vm = new MetricDetailVm(MetricKind.Kpi, "Billings To Date", C0(110), "", "", billingsRows: new[]
        {
            new KpiBillingsRow("P1", "One", "PM", 30, 0, 100, 0.3, 0),
            new KpiBillingsRow("P2", "Two", "PM", 20, 60, 100, 0.2, 0),
        });
        Assert.Contains("Total billed " + C0(110), vm.BillingsSummaryText, StringComparison.Ordinal);
        Assert.Equal(new[] { "P2", "P1" }, vm.PagedBillingsRows.Select(r => r.Wbs1));
    }

    [Fact]
    public void EveryListTheDetailShows_IsInTheCopiedText()
    {
        var text = new MetricDetailVm(MetricKind.Kpi, "X", "", "", "",
            arInvoiceRows: new[] { new KpiArInvoiceRow("P1", "One", "PM", "INV-7", "C1", "Client A", null, new DateTime(2026, 9, 1), 111, 1234) },
            billingsRows: new[] { new KpiBillingsRow("P2", "Two", "PM", 20, 60, 100, 0.2, 0.5) },
            budgetBurnRows: new[] { new KpiBudgetBurnRow("P3", "Three", "PM", 90, 100, 0.9, 10) },
            deliveryRiskRows: new[] { new KpiDeliveryRiskRow("P4", "Four", "PM", "Critical", "Over budget", 1.2, -20) },
            utilizationRows: new[] { new KpiUtilizationRow("P5", "Five", "PM", 30, 10, 40, 0.75) }).ToClipboardText();
        foreach (var expected in new[] { "INV-7", "Client A", C0(1234), "P2 Two", C0(80), "P3 Three", "P4 Four", "Critical", "P5 Five" })
            Assert.Contains(expected, text, StringComparison.Ordinal);
    }

    [Fact]
    public void E11_AUsdBankBalance_IsCopiedAndSentToAsk_AsUsd()
    {
        var kpi = T.Kpi(T.Build(deltek: SyntheticDeltekData.Default(cashCad: 100, cashUsa: 500)), "Cash Position");
        var copied = new MetricDetailVm(MetricKind.Kpi, kpi.Title, kpi.ValueText, kpi.SubText, "", cashAccountRows: kpi.CashAccountRows, cashHistoryRows: kpi.CashHistoryRows).ToClipboardText();
        Assert.Contains("1170.00 (USA): " + C0(500) + " USD", copied, StringComparison.Ordinal);
        Assert.Contains("1110.00 (CAD): " + C0(100) + " CAD", copied, StringComparison.Ordinal);

        var vm = NewViewModel();
        vm.Kpis.Add(new KpiCardVm(kpi));
        Assert.Contains("(USA): " + C0(500) + " USD", ((Kor.Operations.Services.IAiContextProvider)vm).BuildContext(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, -100, 0, 0, 100, 0, false)] // 100 is over 60 days although the project nets to zero
    [InlineData(0, -100, 0, 0, 0, 100, false)] // the debit has no date at all
    [InlineData(0, 0.001, 0, 0, 0, 0, true)]
    [InlineData(50, 50, 0, 0, 0, 0, false)]
    public void E6_AProjectIsLeftOut_OnlyWhenEveryAgeBucketIsZero(double total, double current, double d31, double d61, double d90, double undated, bool leftOut)
        => Assert.Equal(leftOut, ArFinancialsService.HasNoOpenAmount(total, current, d31, d61, d90, undated));

    [Fact]
    public void E2_OnlyAWholeBuildIsCached()
    {
        var snap = SyntheticSnapshot.WithProjects(("P001", "One", 100, 20, 10, 100, "CAD"));
        var trend = new[] { new PortfolioTrendPoint(new DateTime(2026, 12, 14), 1, 0, 0, 1) };
        var deltek = SyntheticDeltekData.Default();
        Assert.True(ExecutiveSummaryService.CanCache(snap, trend, deltek));
        Assert.False(ExecutiveSummaryService.CanCache(snap, trend, null));
        Assert.False(ExecutiveSummaryService.CanCache(snap, Array.Empty<PortfolioTrendPoint>(), deltek));
        Assert.False(ExecutiveSummaryService.CanCache(null, trend, deltek));
    }

    /// <summary>A cancelled load used to come back as a page of "Data unavailable" and be kept for five minutes.</summary>
    [Fact]
    public async Task E2_ACancelledLoad_IsCancelled_NotDataUnavailable()
    {
        var loader = new ExecutiveSummaryDeltekLoader(new Kor.Operations.App.Options.DeltekOdbcOptions(), new Kor.Operations.App.Options.FinancialsOptions());
        var service = new ExecutiveSummaryService(
            (FinancialsService)RuntimeHelpers.GetUninitializedObject(typeof(FinancialsService)),
            (SqlFinancialPortfolioSnapshotStore)RuntimeHelpers.GetUninitializedObject(typeof(SqlFinancialPortfolioSnapshotStore)),
            loader);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetExecutiveSummaryAsync(
            forceRefresh: true, SyntheticSnapshot.Empty(), new[] { new PortfolioTrendPoint(new DateTime(2026, 12, 14), 1, 0, 0, 1) },
            Array.Empty<UtilizationRow>(), new CancellationToken(canceled: true)));
    }

    [Fact]
    public void E2_AFailedGlOrFirmHealthRead_IsNamedOnTheBanner_Once()
    {
        var none = Array.Empty<string>();
        var both = ExecutiveSummaryDeltekLoader.NotLoadedMessages(FirmHealthResult.Empty, GlPnlT12moLoadResult.Empty, none);
        Assert.Contains(both, m => m.StartsWith("Net Multiplier / DSO:", StringComparison.Ordinal));
        Assert.Contains(both, m => m.StartsWith("GL Net Income:", StringComparison.Ordinal));
        Assert.Empty(ExecutiveSummaryDeltekLoader.NotLoadedMessages(
            FirmHealthResult.Empty with { DataLoaded = true }, GlPnlT12moLoadResult.Empty with { DataLoaded = true }, none));
        Assert.Empty(ExecutiveSummaryDeltekLoader.NotLoadedMessages(
            FirmHealthResult.Empty, GlPnlT12moLoadResult.Empty, new[] { "Net Multiplier / DSO: OdbcException: x", "GL Net Income: OdbcException: x" }));
    }

    [Fact]
    public void S51_ATileWithNoFigure_SaysWhy_InItsTooltipAndInTheCopiedSummary()
    {
        var kpi = T.Kpi(T.Build(deltek: SyntheticDeltekData.Default() with { CashLoaded = false }), "Cash Position");
        var card = new KpiCardVm(kpi);
        Assert.Contains(kpi.StatusMessage, card.ValueToolTip, StringComparison.Ordinal);
        Assert.Equal("5", new KpiCardVm(new ExecutiveKpi("A", "5", "", "")).ValueToolTip);

        var vm = NewViewModel();
        vm.Kpis.Add(card);
        Assert.Contains(kpi.StatusMessage, vm.BuildMarkdownSummary(), StringComparison.Ordinal);
    }

    [Fact]
    public void S54_Liquidity_SaysWhenItsCashIsGlOnly()
    {
        var gl = T.Kpi(T.Build(deltek: SyntheticDeltekData.Default() with { CashOverlayLoaded = false }), "Liquidity (Cash + AR)");
        Assert.Contains("GL ONLY", gl.SubText, StringComparison.Ordinal);
        Assert.DoesNotContain("GL ONLY", T.Kpi(T.Build(deltek: SyntheticDeltekData.Default()), "Liquidity (Cash + AR)").SubText, StringComparison.Ordinal);
    }

    [Fact]
    public void E4_NegativeNonBillableTime_KeepsItsSign_AndACorrectionsOnlyProjectHasNoPercentage()
    {
        Assert.Equal(-2.0, new UtilizationProjectRow("P1", 5, 3).NonBillableHours);
        object? correctionsOnly = new UtilizationProjectRow("P1", -2, -2).UtilizationPct;
        Assert.Null(correctionsOnly);
        Assert.Equal(0.75, new UtilizationProjectRow("P1", 30, 40).UtilizationPct);
        Assert.Equal("—", new UtilizationRowVm("P1", "", "", -2, 0, -2, 0).UtilizationPctText);
        Assert.Equal(0.75.ToString("P1", CultureInfo.CurrentCulture), new UtilizationRowVm("P1", "", "", 30, 10, 40, 0.75).UtilizationPctText);
    }

    [Fact]
    public void E7_OnTheLastDayOfAMonth_ThatMonthIsStillOpen()
    {
        var pr = new Dictionary<string, PrAgg>
        {
            ["202611"] = new("202611", 10, 10, 0, 0, 0, 0),
            ["202612"] = new("202612", 20, 20, 0, 0, 0, 0),
        };
        string Latest(DateTime today) => RevenueLoader.BuildSeries(pr, new Dictionary<string, CalRow>(), points: 12, today).Periods[^1].Period;
        Assert.Equal("202611", Latest(new DateTime(2026, 12, 31)));
        Assert.Equal("202612", Latest(new DateTime(2027, 1, 1)));
    }

    private static ExecutiveSummaryViewModel NewViewModel()
        => new((ExecutiveSummaryService)RuntimeHelpers.GetUninitializedObject(typeof(ExecutiveSummaryService)));
}
