#nullable enable
using System;
using System.Data.Odbc;
using System.Text.RegularExpressions;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// D01 (row 2451): the one "# Insp" days-charged query, shared by FinancialsService and
/// ProjectAnalyticsService. Pinned to the text both used to carry (whitespace aside), keyed per WBS1
/// (never LEFT(WBS1,5): that is the Inspections page's own key, InspectionCountRules), with its three
/// dates in order and as DateTime.
/// Does NOT cover: running it against Deltek. A same-class fault it would miss: a third copy elsewhere.
/// </summary>
public sealed class InspectionDaysSqlTests
{
    private static string Squash(string s) => Regex.Replace(s, @"\s+", " ").Trim();

    [Fact]
    public void IsTheQueryBothServicesCarried_PerWbs1()
    {
        const string before = @"
SELECT WBS1,
    COUNT(DISTINCT TransDate) AS TotalInspections,
    COUNT(DISTINCT CASE WHEN TransDate >= ? AND TransDate < ? THEN TransDate END) AS LastMonthInspections
FROM [Kor].dbo.tkDetail
WHERE LaborCode = 40
  AND COALESCE(LineItemApprovalStatus,'') <> 'R'
  AND RegHrs + OvtHrs + SpecialOvtHrs > 0
  AND TransDate < ?
  AND WBS1 IN (?,?)
GROUP BY WBS1";
        Assert.Equal(Squash(before), Squash(InspectionDaysSql.PerWbs1("Kor", "AND WBS1 IN (?,?)")));
        Assert.DoesNotContain("LEFT(", InspectionDaysSql.PerWbs1("Kor"));
    }

    [Fact]
    public void BindsLastMonthThisMonthTomorrow_AsDateTime()
    {
        using var cmd = new OdbcCommand();
        InspectionDaysSql.AddDateParameters(cmd, new DateTime(2026, 11, 27, 22, 30, 0));
        Assert.Equal(3, cmd.Parameters.Count);
        Assert.Equal(new DateTime(2026, 10, 1), cmd.Parameters[0].Value);
        Assert.Equal(new DateTime(2026, 11, 1), cmd.Parameters[1].Value);
        Assert.Equal(new DateTime(2026, 11, 28), cmd.Parameters[2].Value);
        foreach (OdbcParameter p in cmd.Parameters) Assert.Equal(OdbcType.DateTime, p.OdbcType);
    }
}
