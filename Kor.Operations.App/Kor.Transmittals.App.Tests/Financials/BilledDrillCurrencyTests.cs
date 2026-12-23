using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.Tests.Financials;

/// <summary>
/// Codex whole audit of 20 Dec, D75: the P&L drill converts a USA line the way its parent line does. Compares: the
/// currency factor for all orgs and for one org. Does NOT run the drill SQL (Deltek; read in code: AP/EX/Misc only
/// for Expenses and Other Income, trimmed org). Same-class fault it would miss: a parent that converts at another rate.
/// </summary>
public sealed class BilledDrillCurrencyTests
{
    [Fact]
    public void D75_AllOrgs_ConvertsUsaLinesAtTheParentRate_AndTrimsTheOrg()
    {
        var sql = BilledFinancialsService.DrillCurrencyFactorSql(null, Kor.Operations.Financials.FxRates.FixedForTests(1.36), 202612);
        Assert.Contains("'USA' THEN 1.36", sql, System.StringComparison.Ordinal);
        Assert.Contains("LTRIM(RTRIM(", sql, System.StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("CAD")]
    [InlineData("USA")]
    public void D75_OneOrg_IsNotConverted(string org)
        => Assert.Equal("1", BilledFinancialsService.DrillCurrencyFactorSql(org, Kor.Operations.Financials.FxRates.FixedForTests(1.36), 202612));
}
