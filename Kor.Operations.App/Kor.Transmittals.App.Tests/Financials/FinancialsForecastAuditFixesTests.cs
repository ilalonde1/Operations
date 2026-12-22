#nullable enable
using System;
using System.Linq;
using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Codex whole audit of 20 Dec, Revenue Forecast (D14, D15, D16), worker fin-w1. Compares: the partial-month flags
/// against the true median, the runway only when the backlog is firm-wide, and the period label for bad periods. Does
/// NOT compare: the forecast months themselves (RecomputeForecast runs inside the window VM; the forecast reads no
/// backlog, read in code) or the card text in XAML. Same-class fault it would miss: a month posted late beyond the
/// last four, which is never checked for partial.
/// </summary>
public sealed class FinancialsForecastAuditFixesTests
{
    [Fact]
    public void D15_TenHundredsAndTenThreeHundreds_ThenFourHundreds_NoMonthIsPartial()
    {
        var start = new DateTime(2024, 1, 1);
        var values = Enumerable.Repeat(100.0, 10).Concat(Enumerable.Repeat(300.0, 10)).Concat(Enumerable.Repeat(100.0, 4)).ToList();
        var months = values.Select((v, i) => new RevenueMonthRow { MonthStart = start.AddMonths(i), Revenue = v, IsActual = true }).ToList();

        FinancialsViewModel.MarkPartialMonths(months);

        Assert.DoesNotContain(months, m => m.IsPartial);
    }

    [Fact]
    public void D15_AGenuinelyLowLastMonth_IsStillPartial()
    {
        var start = new DateTime(2024, 1, 1);
        var values = Enumerable.Repeat(200.0, 20).Concat(new[] { 200.0, 200.0, 200.0, 50.0 }).ToList();
        var months = values.Select((v, i) => new RevenueMonthRow { MonthStart = start.AddMonths(i), Revenue = v, IsActual = true }).ToList();

        FinancialsViewModel.MarkPartialMonths(months);

        Assert.Equal(new[] { 23 }, months.Select((m, i) => (m, i)).Where(x => x.m.IsPartial).Select(x => x.i).ToArray());
    }

    [Theory]
    [InlineData("000001", "000001")]
    [InlineData("202613", "202613")]
    [InlineData(" 202609 ", null)]
    public void D16_ABadPeriod_GetsASafeLabel_AndIsNotAMonth(string period, string? expectedLabel)
    {
        var label = PrSummaryPeriod.Label(period); // "000001" used to throw (year 0)
        if (expectedLabel is null)
        {
            Assert.True(PrSummaryPeriod.TryParse(period, out var m));
            Assert.Equal(new DateTime(2026, 9, 1), m);
        }
        else
        {
            Assert.Equal(expectedLabel, label);
            Assert.False(PrSummaryPeriod.TryParse(period, out _));
        }
    }

    [Fact]
    public void D16_TheHistoryNote_SaysWhatWasNotPlaced()
    {
        Assert.Null(FinancialsService.RevenueHistoryNote(true, new System.Collections.Generic.Dictionary<string, double>(), null));

        var note = FinancialsService.RevenueHistoryNote(
            calendarRead: false,
            new System.Collections.Generic.Dictionary<string, double> { ["202613"] = 1_234 },
            fallbackEnd: new DateTime(2026, 11, 1));
        Assert.NotNull(note);
        Assert.Contains("calendar could not be read", note);
        Assert.Contains("202613", note);
        Assert.Contains("no month with a client invoice was found", note);
    }

    /// <summary>Row 10464: period 0 is Deltek's opening balance, not a missing month; a real unplaced period still warns.</summary>
    [Fact]
    public void TheOpeningBalancePeriod_IsNotReportedAsMissing()
    {
        var only0 = new System.Collections.Generic.Dictionary<string, double> { ["0"] = 1_078_105 };
        Assert.Null(FinancialsService.RevenueHistoryNote(true, only0, null));

        var both = new System.Collections.Generic.Dictionary<string, double> { ["0"] = 1_078_105, ["202613"] = 5 };
        var note = FinancialsService.RevenueHistoryNote(true, both, null);
        Assert.Contains("1 period(s)", note);
        Assert.Contains("202613", note);
        Assert.DoesNotContain("078", note);
    }

    /// <summary>Row 10464: the Forecast's backlog counts an over-billed job as zero and the Overview's does not; the tile says so.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheBacklogTile_SaysOverBilledJobsCountAsZero(bool firmWide)
    {
        var vm = FinancialsR3OverviewTests.NewVm(out _);
        typeof(FinancialsViewModel).GetProperty("ForecastBacklogIsFirmWide")!.SetValue(vm, firmWide);
        Assert.Contains("over-billed jobs count as zero", vm.ForecastBacklogNote, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, 10.0)]
    [InlineData(false, null)]
    public void D14_Runway_IsFirmBacklogOverFirmPace_AndNotShownForTheHotList(bool firmWide, double? expected)
        => Assert.Equal(expected, FinancialsViewModel.MonthsOfRunway(1_000, 100, firmWide));
}
