#nullable enable
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.Mcp.Tests.Analytics;

/// <summary>
/// EmployeeTrend (Ian 20 Dec #157085): billable time, last 4 quarters vs the 4 before, against the role's typical, called a
/// change only outside the odd-vs-even-quarter noise band. COVERS: the billable % definition (leave out, BD at half), the
/// band, the three labels, too little data. DOES NOT COVER: the live quarterly query or the screen; a same-class fault it
/// would NOT catch: a quarter mis-numbered by the SQL (DATEPART) would shift both halves alike here.
/// </summary>
public sealed class EmployeeTrendTests
{
    // 2025 Q1 .. 2026 Q4: the last 8 quarters; 2026 is "recent".
    private static readonly (int Y, int Q)[] Quarters = { (2025, 1), (2025, 2), (2025, 3), (2025, 4), (2026, 1), (2026, 2), (2026, 3), (2026, 4) };

    private static QuarterlyEmployeeHours Q(string id, int y, int q, double billable, double total = 480, string wbs1 = "31000-01") =>
        new() { EmployeeId = id, Year = y, Quarter = q, Wbs1 = wbs1, BillableHrs = billable, TotalHrs = total, EngHrs = billable };

    private static EmployeeSummaryRow Person(string id) => new() { EmployeeId = id, EmployeeName = id, GradeRole = "Engineering", DeltekIds = new[] { id } };

    /// <summary>Five people steady at their own level with a small odd/even-quarter wobble, and one (E6) whose share
    /// rises from 0.92 to 0.99, staying above all the others so the typical does not move.</summary>
    private static (List<EmployeeSummaryRow> Rows, List<QuarterlyEmployeeHours> Hours) Firm()
    {
        var rows = new List<EmployeeSummaryRow>();
        var hours = new List<QuarterlyEmployeeHours>();
        var bases = new[] { 0.70, 0.74, 0.78, 0.82, 0.86 };
        for (var i = 0; i < bases.Length; i++)
        {
            var id = $"E{i + 1}";
            rows.Add(Person(id));
            foreach (var (y, q) in Quarters)
                // ±0.01 by odd/even quarter, opposite for alternate people so the typical itself does not wobble
                hours.Add(Q(id, y, q, 480 * (bases[i] + ((y * 4 + q - 1) % 2 == 1 ? 0.01 : -0.01) * (i % 2 == 0 ? 1 : -1))));
        }
        rows.Add(Person("E6"));
        foreach (var (y, q) in Quarters) hours.Add(Q("E6", y, q, 480 * (y == 2026 ? 0.99 : 0.92)));
        return (rows, hours);
    }

    [Fact]
    public void AChangeBeyondTheNoiseBandIsCalledAndTheRestAreSteady()
    {
        var (rows, hours) = Firm();

        var band = EmployeeTrend.Apply(rows, hours);

        Assert.NotNull(band);
        Assert.InRange(band!.Value, 2.0, 3.5);                        // the ±0.01 wobble, as points of a ~0.80 typical
        var e6 = rows.Single(r => r.EmployeeId == "E6");
        Assert.Equal(EmployeeTrend.Improving, e6.BillableTrend);
        Assert.Equal(0.92 / 0.80 * 100, e6.BillableEarlierVsTypical!.Value, 6);
        Assert.Equal(0.99 / 0.80 * 100, e6.BillableRecentVsTypical!.Value, 6);
        Assert.All(rows.Where(r => r.EmployeeId != "E6"), r => Assert.Equal(EmployeeTrend.Steady, r.BillableTrend));
        Assert.Contains("bigger than the normal wobble", e6.BillableTrendExplained);
        Assert.StartsWith("Billable time against the typical engineer (100 = typical): 115 in the 4 quarters before (Q1 2025 to Q4 2025), 124 in the last 4 quarters (Q1 2026 to Q4 2026, the last one so far).", e6.BillableTrendExplained);   // 3-25 (third review)
        Assert.StartsWith("Improving: 115", e6.BillableTrendDisplay);
    }

    [Fact]
    public void AFutureDatedQuarterDoesNotMoveTheWindow()
    {
        // review 5798: the window ends at today's quarter even if a time entry is dated later.
        var (rows, hours) = Firm();
        hours.Add(Q("E1", 2027, 3, 480));   // a stray future entry
        var asOf = new DateTime(2026, 12, 20);

        var band = EmployeeTrend.Apply(rows, hours, asOf);
        var withoutStray = Firm();
        var bandClean = EmployeeTrend.Apply(withoutStray.Rows, withoutStray.Hours, asOf);

        Assert.Equal(bandClean, band);
        Assert.Equal(EmployeeTrend.Improving, rows.Single(r => r.EmployeeId == "E6").BillableTrend);
    }

    [Fact]
    public void AFallBeyondTheBandIsSlipping()
    {
        var (rows, hours) = Firm();
        hours.RemoveAll(h => h.EmployeeId == "E6");
        foreach (var (y, q) in Quarters) hours.Add(Q("E6", y, q, 480 * (y == 2026 ? 0.90 : 0.99)));

        EmployeeTrend.Apply(rows, hours);

        Assert.Equal(EmployeeTrend.Slipping, rows.Single(r => r.EmployeeId == "E6").BillableTrend);
    }

    [Fact]
    public void BillablePercentLeavesLeaveOutAndCountsBdAtHalf()
    {
        var rows = new[]
        {
            Q("E1", 2026, 1, billable: 300, total: 300),                       // project time
            Q("E1", 2026, 1, billable: 0, total: 100, wbs1: "99999-10"),       // BD: counts at half
            Q("E1", 2026, 1, billable: 0, total: 80, wbs1: "99999-03"),        // leave: not available time
            Q("E1", 2026, 1, billable: 0, total: 100, wbs1: "99999-02"),       // other overhead: available, not billable
        };

        Assert.Equal((300 + 0.5 * 100) / 500.0, EmployeeTrend.BillablePct(rows)!.Value, 9);
        Assert.Null(EmployeeTrend.BillablePct(new[] { Q("E1", 2026, 1, 100, 200) }));   // under 300 available hours
    }

    [Fact]
    public void NoTrendWithoutAYearOnEachSideOrForAPersonWithoutAGrade()
    {
        var (rows, hours) = Firm();
        hours.RemoveAll(h => h.EmployeeId == "E3" && h.Year == 2025);   // E3: no earlier year
        rows.Single(r => r.EmployeeId == "E2").HasGrade = false;

        EmployeeTrend.Apply(rows, hours);

        var e3 = rows.Single(r => r.EmployeeId == "E3");
        Assert.Equal("", e3.BillableTrend);
        Assert.Equal("—", e3.BillableTrendDisplay);
        Assert.Equal("", rows.Single(r => r.EmployeeId == "E2").BillableTrend);
        Assert.Null(EmployeeTrend.Apply(rows, new List<QuarterlyEmployeeHours>()));
    }
}
