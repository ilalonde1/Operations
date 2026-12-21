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
        Assert.Contains("latest posted period could not be read", note);
    }

    [Theory]
    [InlineData(true, 10.0)]
    [InlineData(false, null)]
    public void D14_Runway_IsFirmBacklogOverFirmPace_AndNotShownForTheHotList(bool firmWide, double? expected)
        => Assert.Equal(expected, FinancialsViewModel.MonthsOfRunway(1_000, 100, firmWide));
}
