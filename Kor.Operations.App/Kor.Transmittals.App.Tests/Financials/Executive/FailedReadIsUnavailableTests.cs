using Xunit;

namespace Kor.Operations.Tests.Financials.Executive;

/// <summary>
/// Codex whole audit of 20 Dec, D55: a failed AR or cash read shows "unavailable" on every tile and alert built on it,
/// never a figure computed from the zeros the failed read leaves behind. Compares: the AR, liquidity, DSO and cash tiles
/// and the AR > 60 alert on synthetic data flagged as not loaded. Does NOT compare: the loader setting the flags (read
/// in code: set in the two catch blocks). Same-class fault it would miss: another tile that reads AR fields without
/// the guard (the five that do were listed from the source on 20 Dec).
/// </summary>
public sealed class FailedReadIsUnavailableTests
{
    [Theory]
    [InlineData("AR Outstanding")]
    [InlineData("AR > 60 Days")]
    [InlineData("Liquidity (Cash + AR)")]
    [InlineData("Days Sales Outstanding")]
    public void D55_AFailedArRead_IsUnavailable_NotZero(string tile)
    {
        var deltek = SyntheticDeltekData.Default() with { ArLoaded = false };
        var result = ExecutiveSummaryTestSupport.Build(deltek: deltek);
        Assert.Contains("failed", ExecutiveSummaryTestSupport.Kpi(result, tile).StatusMessage, System.StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void D55_AFailedArRead_IsNotTheAllClear()
    {
        var deltek = SyntheticDeltekData.Default() with { ArLoaded = false };
        var alert = ExecutiveSummaryTestSupport.Alert(ExecutiveSummaryTestSupport.Build(deltek: deltek), "AR > 60 Days");
        Assert.DoesNotContain("No open AR", alert.Message, System.StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void D55_AFailedCashRead_IsUnavailable_NotZero()
    {
        var deltek = SyntheticDeltekData.Default() with { CashLoaded = false };
        var result = ExecutiveSummaryTestSupport.Build(deltek: deltek);
        Assert.Contains("failed", ExecutiveSummaryTestSupport.Kpi(result, "Cash Position").StatusMessage, System.StringComparison.OrdinalIgnoreCase);
    }
}
