#nullable enable
using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Codex whole audit of 20 Dec, D90 (OrgFx), worker fin-w1. Compares: the rate parser on 1.36, 1,36, malformed and
/// missing values, the year table's rejected entries, and the screen sentence. Does NOT compare: the eighteen callers
/// (they all call the same parser) or the Partner Financials screen (not this worker's file). Same-class fault it would
/// miss: a well-formed but wrong rate (13.6 typed for 1.36) is accepted.
/// </summary>
public sealed class OrgFxAuditFixesTests
{
    [Theory]
    [InlineData("1.36", 1.36)]
    [InlineData(" 1.378457 ", 1.378457)]
    [InlineData("1,36", 1.36)]      // refused, falls back (it used to read as 136)
    [InlineData("1,360", 1.36)]
    [InlineData("-1.2", 1.36)]
    [InlineData("0", 1.36)]
    [InlineData("abc", 1.36)]
    [InlineData("", 1.36)]
    [InlineData(null, 1.36)]
    public void D90_OneRateSyntax_NoGrouping_NeverUsd100AsCad13600(string? raw, double expected)
        => Assert.Equal(expected, OrgFx.ParseUsdToCadRate(raw), 6);

    [Fact]
    public void D90_ARefusedRate_IsSaidOnTheScreen_AndAGoodOneIsNot()
    {
        Assert.Null(OrgFx.RateConfigProblem("Financials.Billed.UsdToCadRate", "1.36"));
        Assert.Null(OrgFx.RateConfigProblem("Financials.Billed.UsdToCadRate", ""));
        Assert.Contains("1,36", OrgFx.RateConfigProblem("Financials.Billed.UsdToCadRate", "1,36"));
    }

    [Fact]
    public void D90_MalformedYearEntries_AreReported_NotDroppedSilently()
    {
        var table = OrgFx.ParseUsdToCadRateTable("2024:~1.3698,2025:1,36;2026:x;abc", out var rejected);
        Assert.Equal(1.3698, table[2024].Rate, 6);
        Assert.True(table[2024].IsProvisional);
        Assert.Contains("36", rejected);
        Assert.Contains("2026:x", rejected);
        Assert.Contains("abc", rejected);
        Assert.False(table.ContainsKey(2026));
    }

    [Fact]
    public void D90_TheConfiguredValuesToday_StillParse()
    {
        var table = OrgFx.ParseUsdToCadRateTable("2024:~1.3698,2025:1.3985,2026:1.378457", out var rejected);
        Assert.Empty(rejected);
        Assert.Equal(3, table.Count);
    }
}
