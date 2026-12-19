#nullable enable
using System;
using System.Linq;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Board row 10364 (X8): Jim, 18 Dec 2026, "I'd like to be able to set the period and not just have it defaulted
/// to 12 weeks". The default must stay exactly the old window (84 days, divided by 12), so the screen opens as
/// it always has.
/// </summary>
public sealed class StaffUtilizationPeriodTests
{
    [Fact]
    public void TheDefaultIsTheOldWindow_84DaysAndTwelveWeeks()
    {
        var p = StaffUtilizationPeriod.Weeks12;
        Assert.Equal(84, p.Days);
        Assert.Equal(12.0, p.Weeks, 9);
        Assert.Equal("12-Wk", p.ShortLabel);
        Assert.Equal(new DateTime(2026, 9, 25), p.StartFrom(new DateTime(2026, 12, 18, 15, 30, 0)));
    }

    [Fact]
    public void TheOptionsHoldTheDefaultItself_SoThePickerCanSelectIt()
    {
        var options = StaffUtilizationPeriod.Options(new DateTime(2026, 12, 18));
        Assert.Contains(options, o => ReferenceEquals(o, StaffUtilizationPeriod.Weeks12));
        Assert.Equal(new[] { 28, 56, 84, 182, 364 }, options.Take(5).Select(o => o.Days));
    }

    [Fact]
    public void EveryOptionIsAtLeastFourWeeks_SoThe4WkAvgIsNeverCutShort()
    {
        foreach (var day in new[] { new DateTime(2026, 1, 1), new DateTime(2026, 1, 29), new DateTime(2026, 12, 31) })
            Assert.All(StaffUtilizationPeriod.Options(day), o => Assert.True(o.Days >= StaffUtilizationPeriod.MinDays, $"{o.Label} on {day:d}"));
    }

    [Fact]
    public void YearToDateAppearsOnceTheYearIsFourWeeksOld()
    {
        Assert.DoesNotContain(StaffUtilizationPeriod.Options(new DateTime(2027, 1, 20)), o => o.ShortLabel == "YTD");

        var ytd = Assert.Single(StaffUtilizationPeriod.Options(new DateTime(2026, 12, 18)), o => o.ShortLabel == "YTD");
        Assert.Equal(351, ytd.Days);              // 1 Jan to 18 Dec 2026
        Assert.Equal(351 / 7.0, ytd.Weeks, 9);
        Assert.Equal(new DateTime(2026, 1, 1), ytd.StartFrom(new DateTime(2026, 12, 18)));
    }
}
