#nullable enable
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.Mcp.Tests.Analytics;

/// <summary>
/// Board row 10364 (Jim, 18 Dec 2026: "Mark is second behind JM tells me that this is not right"). One person can
/// hold two Deltek IDs; Employee Summary must show one row per person. The shapes below are the two read live on
/// 18 Dec (Mark Bakhtavar P0011 terminated + E0062 active; Jeremy Atkinson P0015 terminated + C0062 active), with
/// the IDs as data in the test, never in the code.
/// </summary>
public sealed class EmployeeIdentityTests
{
    [Fact]
    public void AnInactiveIdFoldsIntoTheOneActiveIdWithTheSameName()
    {
        var map = EmployeeIdentity.BuildAliasMap(
        [
            new("E0062", "Mark", "Bakhtavar", IsActive: true),
            new("P0011", "Mark", "Bakhtavar", IsActive: false),
            new("C0062", "Jeremy", "Atkinson", IsActive: true),
            new("P0015", "Jeremy", "Atkinson", IsActive: false),
            new("P0002", "John", "Markulin", IsActive: true),
        ]);

        Assert.Equal(2, map.Count);
        Assert.Equal("E0062", map["P0011"]);
        Assert.Equal("C0062", map["p0015"]); // IDs compare case-insensitively
        Assert.False(map.ContainsKey("P0002"));
        Assert.False(map.ContainsKey("E0062"));
    }

    [Fact]
    public void NamesMatchTrimmedAndIgnoringCase()
    {
        var map = EmployeeIdentity.BuildAliasMap(
        [
            new("E1", " mark ", "BAKHTAVAR", IsActive: true),
            new("P1", "Mark", "Bakhtavar ", IsActive: false),
        ]);

        Assert.Equal("E1", Assert.Single(map).Value);
    }

    [Fact]
    public void ALeaverWithNoActiveIdIsNotFolded()
    {
        // Freddy Pina's shape on 18 Dec: two IDs, both terminated.
        var map = EmployeeIdentity.BuildAliasMap(
        [
            new("C0001", "Freddy", "Pina", IsActive: false),
            new("C0005", "Freddy", "Pina", IsActive: false),
        ]);

        Assert.Empty(map);
    }

    [Fact]
    public void TwoActiveIdsUnderOneNameAreAmbiguousAndNothingFolds()
    {
        var map = EmployeeIdentity.BuildAliasMap(
        [
            new("E1", "Sam", "Lee", IsActive: true),
            new("E2", "Sam", "Lee", IsActive: true),
            new("P1", "Sam", "Lee", IsActive: false),
        ]);

        Assert.Empty(map);
    }

    [Fact]
    public void ABlankNameNeverMatches()
    {
        var map = EmployeeIdentity.BuildAliasMap(
        [
            new("E1", "", "Accountants", IsActive: true),
            new("A1", "", "Accountants", IsActive: false),
        ]);

        Assert.Empty(map);
    }

    [Fact]
    public void AnIdActiveInAnyCompanyRowCountsAsActive()
    {
        // EMCompany can carry one row per company; the same ID may come back twice.
        var map = EmployeeIdentity.BuildAliasMap(
        [
            new("E1", "Ana", "Ruiz", IsActive: true),
            new("E1", "Ana", "Ruiz", IsActive: false),
            new("P1", "Ana", "Ruiz", IsActive: false),
        ]);

        Assert.Equal("E1", Assert.Single(map).Value);
        Assert.Equal("P1", Assert.Single(map).Key);
    }

    [Fact]
    public void FoldedHoursMakeOnePersonWithBothIdsAndTheEarliestHireDate()
    {
        // Mark's shape: years as partner P0011 (hired 1999), months as employee E0062 (hired Aug 2026), one
        // project worked under both IDs. The loader gives the folded rows EmployeeId = E0062, Source = P0011.
        var rows = EmployeePerformanceService.Build(
            [Project("P1", fee: 10_000, engHrs: 300), Project("P2", fee: 4_000, engHrs: 50)],
            [
                Hours("E0062", "E0062", "P1", engHrs: 50, hire: new DateTime(2026, 8, 3)),
                Hours("E0062", "P0011", "P1", engHrs: 250, hire: new DateTime(1999, 5, 1)),
                Hours("E0062", "P0011", "P2", engHrs: 50, hire: new DateTime(1999, 5, 1)),
                Hours("E0099", "E0099", "P2", engHrs: 0, hire: new DateTime(2020, 1, 1), totalHrs: 1),
            ],
            []);

        var mark = Assert.Single(rows, r => r.EmployeeId == "E0062");
        Assert.Equal(new DateTime(1999, 5, 1), mark.HireDate);
        Assert.Equal(new[] { "E0062", "P0011" }, mark.DeltekIds);
        Assert.Equal(2, mark.ProjectCount);
        Assert.Equal(350.0, mark.TotalEngHrs, 6);
        // P1 counted once in the average although it has a row under each ID: (10,000 + 4,000) / 2.
        Assert.Equal(7_000.0, mark.AvgProjectFee, 6);
        // All of P1's 300 production hours are his: the whole fee; P2 is 50 of 50: the whole fee.
        Assert.Equal(14_000.0, mark.AttributedFee, 6);
    }

    [Fact]
    public void AnUnfoldedPersonKeepsOneIdAndTheirOwnHireDate()
    {
        var rows = EmployeePerformanceService.Build(
            [Project("P1", fee: 1_000, engHrs: 10)],
            [Hours("P0002", "P0002", "P1", engHrs: 10, hire: new DateTime(1998, 11, 1))],
            []);

        var row = Assert.Single(rows);
        Assert.Equal(new[] { "P0002" }, row.DeltekIds);
        Assert.Equal(new DateTime(1998, 11, 1), row.HireDate);
    }

    [Fact]
    public void APersonIsExcludedWhenAnyOfTheirIdsIsOnTheExcludedList()
    {
        // Review 5701: the list names Deltek IDs; a folded-in old ID on it still excludes the person.
        var rows = EmployeePerformanceService.Build(
            [Project("P1", fee: 1_000, engHrs: 20)],
            [
                Hours("E1", "E1", "P1", engHrs: 10, hire: new DateTime(2026, 8, 3)),
                Hours("E1", "OLD1", "P1", engHrs: 10, hire: new DateTime(1999, 5, 1)),
            ],
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "OLD1" });

        Assert.Empty(rows);
    }

    [Fact]
    public void TwoActiveNamesakesStayTwoPeople_AndAConfirmedPairIsOne_WithExactHours()
    {
        // D98 (Codex 20 Dec): the live check asserted one row per NAME, which two real active namesakes would fail. People
        // are Deltek IDs (or an approved pair, which the loader has already given one EmployeeId): two namesakes stay two,
        // with their own hours, and an approved pair is one person with both IDs and the sum of their hours.
        var rows = EmployeePerformanceService.Build(
            [Project("P1", fee: 10_000, engHrs: 300), Project("P2", fee: 5_000, engHrs: 120)],
            [
                Namesake("E1", "P1", engHrs: 100),
                Namesake("E2", "P1", engHrs: 200),
                Hours("E3", "E3", "P2", engHrs: 50, hire: new DateTime(2024, 1, 1)),
                Hours("E3", "OLD3", "P2", engHrs: 70, hire: new DateTime(2010, 1, 1)),
            ],
            []);

        Assert.Equal(3, rows.Count);
        Assert.Equal(2, rows.Select(r => r.EmployeeName).Distinct().Count());   // so a one-row-per-name check would fail here
        Assert.Equal(100.0, Assert.Single(rows, r => r.EmployeeId == "E1").TotalEngHrs, 6);
        Assert.Equal(200.0, Assert.Single(rows, r => r.EmployeeId == "E2").TotalEngHrs, 6);
        var pair = Assert.Single(rows, r => r.EmployeeId == "E3");
        Assert.Equal(120.0, pair.TotalEngHrs, 6);
        Assert.Equal(new[] { "E3", "OLD3" }, pair.DeltekIds);
    }

    private static EmployeeProjectHours Namesake(string id, string wbs1, double engHrs) => new()
    {
        EmployeeId = id, SourceEmployeeId = id, EmployeeName = "Alex Smith", Wbs1 = wbs1,
        EngHrs = engHrs, TotalHrs = engHrs, RecentEngHrs = engHrs, RecentTotalHrs = engHrs, HireDate = new DateTime(2020, 1, 1),
    };

    [Fact]
    public void RowsWithNoSourceIdStillCarryTheirOwnId()
    {
        // Callers that build hours without SourceEmployeeId (older tests, the MCP smoke) keep working.
        var rows = EmployeePerformanceService.Build(
            [Project("P1", fee: 1_000, engHrs: 10)],
            [new EmployeeProjectHours { EmployeeId = "E1", EmployeeName = "E1", Wbs1 = "P1", EngHrs = 10, TotalHrs = 10 }],
            []);

        Assert.Equal(new[] { "E1" }, Assert.Single(rows).DeltekIds);
    }

    private static HistoricalProjectRow Project(string wbs1, double fee, double engHrs)
        => new() { Wbs1 = wbs1, Fee = fee, FeeBilled = fee, EngHrs = engHrs, EstEngBudget = 0, ConstructionType = "Tower" };

    private static EmployeeProjectHours Hours(string person, string source, string wbs1, double engHrs, DateTime hire, double? totalHrs = null)
        => new()
        {
            EmployeeId = person,
            SourceEmployeeId = source,
            EmployeeName = person,
            Wbs1 = wbs1,
            EngHrs = engHrs,
            TotalHrs = totalHrs ?? engHrs,
            RecentEngHrs = engHrs,
            RecentTotalHrs = totalHrs ?? engHrs,
            HireDate = hire,
        };
}
