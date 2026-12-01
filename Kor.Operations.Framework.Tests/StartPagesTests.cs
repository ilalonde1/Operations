using Kor.Operations.Framework.Start;
using Xunit;

namespace Kor.Operations.Framework.Tests;

// Step 5 of the retirement brief keeps shared-helper tests here while StartGate.cs owns the helpers.
public class StartPagesTests
{
    [Fact]
    public void ParallelCallsOfOneTurnAreOneRefusal()
    {
        var now = new DateTime(2026, 11, 5, 22, 0, 0);
        Assert.Equal(1, StartGate.NextDenied(0, null, now));
        Assert.Equal(1, StartGate.NextDenied(1, now, now.AddSeconds(1)));
        Assert.Equal(2, StartGate.NextDenied(1, now, now + StartGate.SameRefusal));
    }

    [Fact]
    public void KorStartGateOffLiftsItForASessionWithNoBash()
    {
        Assert.True(StartGate.Lifted(_ => "off"));
        Assert.True(StartGate.Lifted(_ => "OFF"));
        Assert.False(StartGate.Lifted(_ => null));
        Assert.False(StartGate.Lifted(_ => "on"));
    }
}
