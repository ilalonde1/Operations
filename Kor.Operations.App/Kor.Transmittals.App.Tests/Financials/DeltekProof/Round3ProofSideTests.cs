#nullable enable
using Xunit;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>Round 3 (21 Dec 2026), the proof's own side, offline: rules the raw-table side must apply as the screen states them.</summary>
public sealed class Round3ProofSideTests
{
    // C7: E0062, hired 3 August 2026, over 52 weeks at 21 Dec: about 20 weeks employed, 700 hours, no leave.
    [Fact]
    public void StaffStatus_CountsAvailabilityFromTheHireDate()
    {
        var (_, status) = Independent.StaffArrowAndStatus(days: 364, any: true, fourWeekAverage: 35, hours: 700, leave: 0, weeks: 20, weekHours: 35);
        Assert.Equal("High", status);   // 700 / (37.5 x 20) = 93%; over all 52 weeks it read 36% "Low"
    }

    [Fact]
    public void StaffStatus_ANewHireWithLessThanAWeek_IsNewHire_NotOnLeave()
    {
        var (_, status) = Independent.StaffArrowAndStatus(days: 84, any: true, fourWeekAverage: 5, hours: 20, leave: 0, weeks: 0.6, weekHours: 20);
        Assert.Equal("New hire", status);
        Assert.Equal("On leave", Independent.StaffArrowAndStatus(84, true, 5, 400, 430, 12, 20).Status);
    }

    [Theory]
    [InlineData(84, 12.0, 0.0, null)]     // no time in the last 7 days: the week's timesheet is not in, no arrow
    [InlineData(84, 3.0, 30.0, null)]     // hired inside the 4 weeks: no arrow
    [InlineData(28, 4.0, 30.0, null)]     // the period is the 4 weeks
    [InlineData(84, 12.0, 30.0, -1.0)]    // 20 a week against 30: down
    public void TrendArrow_IsNotDrawnWhenTheLastWeekIsEmptyOrThePersonIsNew(int days, double weeks, double weekHours, double? expected)
        => Assert.Equal(expected, Independent.StaffArrowAndStatus(days, true, fourWeekAverage: 20, hours: 30 * weeks, leave: 0, weeks, weekHours).Arrow);
}
