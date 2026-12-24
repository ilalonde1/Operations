#nullable enable
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.Mcp.Tests.Analytics;

/// <summary>
/// The grade as Ian approved it on 19 Dec (row 10365): review period only, billable % on AVAILABLE hours (leave out),
/// value index = billed $/hr vs the typical for the same fee size, pulled toward typical, compared with the typical
/// person of the same role; partners graded like everyone; thin data not graded.
/// </summary>
public sealed class EmployeePerformanceServiceTests
{
    [Fact]
    public void Build_EmptyHours_ReturnsEmpty()
    {
        var rows = Dated.Build([], [], []);

        Assert.Empty(rows);
    }

    [Fact]
    public void Build_FiltersExcludedEmployeeId()
    {
        var rows = Dated.Build(
            [Project("P1", fee: 1000, billed: 1000, prodHrs: 10, constructionType: "Tower")],
            [Hours("EX", "P1", engHrs: 10, totalHrs: 10)],
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "EX" });

        Assert.Empty(rows);
    }

    [Fact]
    public void Build_CreditsBilledFeeByShareOfProductionHours_NotContractFee()
    {
        var rows = Dated.Build(
            [Project("P1", fee: 5000, billed: 1000, prodHrs: 20, constructionType: "Tower")],
            [
                Hours("E1", "P1", engHrs: 10, totalHrs: 10),
                Hours("E2", "P1", draftHrs: 10, totalHrs: 10),
            ],
            []);

        Assert.Equal(2, rows.Count);
        Assert.Equal(500.0, rows.Single(r => r.EmployeeId == "E1").AttributedFee, 6);
        Assert.Equal(500.0, rows.Single(r => r.EmployeeId == "E2").AttributedFee, 6);
    }

    [Fact]
    public void Build_PrimaryConstructionTypeUsesMostProductionHoursInThePeriod()
    {
        var rows = Dated.Build(
            [
                Project("P1", fee: 1000, billed: 1000, prodHrs: 10, constructionType: "Tower"),
                Project("P2", fee: 1000, billed: 1000, prodHrs: 20, constructionType: "Retail"),
            ],
            [
                Hours("E1", "P1", engHrs: 5, totalHrs: 5),
                Hours("E1", "P2", engHrs: 20, totalHrs: 20),
            ],
            []);

        var row = Assert.Single(rows);
        Assert.Equal("Retail", row.PrimaryConstructionType);
    }

    [Fact]
    public void Build_ValueIsTheOwnEffectWithTeammatesHeldConstant_ComparedWithTheRole()
    {
        // Both jobs are $200K (one fee band). P1 bills $100/h, P2 $200/h: the band's typical is $150/h.
        // Each person alone on one job of 600 h (weight 0.6): the ridge estimate is ln(index) x 0.6 / (0.6 + 8).
        var rows = Dated.Build(
            [
                Project("P1", fee: 200_000, billed: 60_000, prodHrs: 600, constructionType: ""),
                Project("P2", fee: 200_000, billed: 120_000, prodHrs: 600, constructionType: ""),
            ],
            [
                Hours("E1", "P1", engHrs: 600, totalHrs: 600),
                Hours("E2", "P2", engHrs: 600, totalHrs: 600),
            ],
            []);

        var e1 = rows.Single(r => r.EmployeeId == "E1");
        var e2 = rows.Single(r => r.EmployeeId == "E2");
        Assert.Equal(100.0 / 150.0, e1.RawValueIndex, 6);
        Assert.Equal(Math.Exp(Math.Log(100.0 / 150.0) * 0.6 / 8.6), e1.ValueIndex, 6);
        Assert.Equal(Math.Exp(Math.Log(200.0 / 150.0) * 0.6 / 8.6), e2.ValueIndex, 6);
        Assert.True(e1.ValueLow < e1.ValueIndex && e1.ValueIndex < e1.ValueHigh);
        var typical = (e1.ValueIndex + e2.ValueIndex) / 2;
        Assert.Equal(e1.ValueIndex / typical * 100, e1.EfficiencyScore, 6);
        Assert.Equal(PerformanceScoring.ScoreFromParts(100, e1.EfficiencyScore), e1.ProductivityScore, 6);
        Assert.Equal("$100K – $250K", e1.Working.Single().FeeBand);
        Assert.Equal(150.0, e1.Working.Single().BandMedianPerHour, 6);
        Assert.Contains("value of their work", e1.Reasoning);
    }

    [Fact]
    public void ContributionModel_SplitsCreditByWhoIsOnWhichJob()
    {
        // A and B share P1 (good); A alone on P2 (good); B alone on P3 (bad). Holding teammates constant, A rates
        // above B: B's share of P1 does not rescue B from P3, and A gets credit for P2.
        var projects = new[]
        {
            Project("P1", fee: 200_000, billed: 120_000, prodHrs: 600, constructionType: ""),
            Project("P2", fee: 200_000, billed: 120_000, prodHrs: 600, constructionType: ""),
            Project("P3", fee: 200_000, billed: 30_000, prodHrs: 600, constructionType: ""),
            Project("P4", fee: 200_000, billed: 90_000, prodHrs: 600, constructionType: ""),
        }.ToDictionary(p => p.Wbs1, StringComparer.OrdinalIgnoreCase);
        var hours = new[]
        {
            Hours("A", "P1", engHrs: 300), Hours("B", "P1", engHrs: 300),
            Hours("A", "P2", engHrs: 600), Hours("B", "P3", engHrs: 600),
        };
        var fit = Dated.Fit(projects, hours);

        Assert.True(fit["A"].Effect > 1.0);
        Assert.True(fit["B"].Effect < fit["A"].Effect);
        Assert.Equal(2, fit["A"].Projects);
        Assert.Equal(1.5, fit["B"].Exposure, 6);
    }

    [Fact]
    public void Build_LeaveIsNotAvailableTime()
    {
        // 600 h on the project, 200 h of vacation, 200 h of general overhead: billable % = 600 / (1000 - 200) = 75%.
        var rows = Dated.Build(
            [Project("P1", fee: 200_000, billed: 90_000, prodHrs: 600, constructionType: "")],
            [
                Hours("E1", "P1", engHrs: 600, totalHrs: 600),
                Overhead("E1", "99999-05", 200, leave: true),
                Overhead("E1", "99999-00", 200, leave: false),
            ],
            []);

        var row = Assert.Single(rows);
        Assert.Equal(200.0, row.LeaveHrs, 6);
        Assert.Equal(800.0, row.TotalAllHrs, 6);
        Assert.Equal(0.75, row.BillablePct, 6);
    }

    /// <summary>Ian 24 Dec 2026 (#161023): the days the office is closed are time off for everyone. They are booked on General Overhead beside
    /// real overhead hours, so part of a row is leave: only that part leaves the available hours and the non-billable list.</summary>
    [Fact]
    public void Build_AnOfficeClosureIsLeave_AndTheRestOfGeneralOverheadIsNot()
    {
        var rows = Dated.Build(
            [Project("P1", fee: 200_000, billed: 90_000, prodHrs: 600, constructionType: "")],
            [
                Hours("E1", "P1", engHrs: 600, totalHrs: 600),
                new EmployeeProjectHours { EmployeeId = "E1", SourceEmployeeId = "E1", EmployeeName = "E1", Wbs1 = "99999-00", TotalHrs = 280, RecentTotalHrs = 280, LeaveHrs = 80, RecentLeaveHrs = 80 },
            ],
            []);

        var row = Assert.Single(rows);
        Assert.Equal(80.0, row.LeaveHrs, 6);
        Assert.Equal(800.0, row.TotalAllHrs, 6);
        Assert.Equal(0.75, row.BillablePct, 6);
        Assert.Equal(200.0, row.NonBillableHrs, 6);
        Assert.Equal(0.75, row.CareerBillablePct, 6);

        // The trend leaves the same hours out.
        var quarter = new[]
        {
            new QuarterlyEmployeeHours { EmployeeId = "E1", Wbs1 = "P1", BillableHrs = 600, TotalHrs = 600 },
            new QuarterlyEmployeeHours { EmployeeId = "E1", Wbs1 = "99999-00", TotalHrs = 280, LeaveHrs = 80 },
            new QuarterlyEmployeeHours { EmployeeId = "E1", Wbs1 = "99999-05", TotalHrs = 50, LeaveHrs = 50 },
        };
        Assert.Equal(0.75, EmployeeTrend.BillablePct(quarter)!.Value, 6);
    }

    [Fact]
    public void OfficeClosures_AreDays_NeverNotes_AndThisWintersIsListed()
    {
        bool Closed(int y, int m, int d) => EmployeePerformanceService.OfficeClosures.Any(c => new DateTime(y, m, d) >= c.First && new DateTime(y, m, d) <= c.Last);
        Assert.True(Closed(2024, 12, 24) && Closed(2024, 12, 31) && Closed(2025, 12, 24) && Closed(2026, 1, 2) && Closed(2026, 12, 31));
        Assert.False(Closed(2024, 12, 23) || Closed(2025, 1, 2) || Closed(2025, 12, 23) || Closed(2026, 1, 5) || Closed(2027, 1, 4));

        var sql = EmployeePerformanceService.IsLeaveSql("t");
        Assert.Contains("t.WBS1 IN ('99999-03', '99999-04', '99999-05', '99999-06', '99999-12')", sql, StringComparison.Ordinal);
        Assert.Contains("t.WBS1 = '99999-00' AND (", sql, StringComparison.Ordinal);
        Assert.Contains("(t.TransDate >= '20251224' AND t.TransDate < '20260103')", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("TransComment", sql, StringComparison.Ordinal);

        // From each 1 December: that winter's closure must be on the list, or its hours would count against everyone.
        var today = DateTime.Today;
        var winter = today.Month == 12 ? today.Year : today.Year - 1;
        Assert.True(winter < 2023 || EmployeePerformanceService.OfficeClosures.Any(c => c.First.Year == winter && c.First.Month == 12),
            $"add the office closure of December {winter} to EmployeePerformanceService.OfficeClosures (and to the proof's own list, Independent.Closed)");
    }

    /// <summary>Ian 19 Dec: BD counts, "but not with the same weight as project work that is directly billable". BD
    /// (99999-10) and marketing (99999-01) hours earn BdCreditWeight (half) of a project hour; other overhead earns none.</summary>
    [Fact]
    public void Build_BdAndMarketingHoursCountAtBdCreditWeight_OtherOverheadDoesNot()
    {
        // 600 project + 100 BD + 50 marketing + 250 general overhead = 1000 available: billable = (600 + 0.5 x 150) / 1000.
        var w = EmployeePerformanceService.BdCreditWeight;   // derived, not pinned: changing the weight needs no test edit (review 5746)
        var rows = Dated.Build(
            [Project("P1", fee: 200_000, billed: 90_000, prodHrs: 600, constructionType: "")],
            [
                Hours("E1", "P1", engHrs: 600, totalHrs: 600),
                Overhead("E1", "99999-10", 100, leave: false),
                Overhead("E1", "99999-01", 50, leave: false),
                Overhead("E1", "99999-00", 250, leave: false),
            ],
            []);

        var row = Assert.Single(rows);
        Assert.Equal(1000.0, row.TotalAllHrs, 6);
        Assert.Equal((600 + w * 150) / 1000, row.BillablePct, 6);
        // The BD rows carry no billable hours of their own (as Deltek's Admin / NonBillable labour codes would leave them);
        // they count anyway, at BdCreditWeight, and are shown apart in full (review 5743).
        Assert.Equal(150.0, row.BdHrs, 6);
        Assert.Equal(600 + w * 150, row.TotalBillableHrs, 6);
        // Where the rest went, for the improvement points: the 250 h of general overhead, by name.
        Assert.Equal(250.0, row.NonBillableHrs, 6);
        Assert.Equal("overhead 99999-00", row.TopNonBillable[0].Code);   // no Deltek name in this fixture
        Assert.Equal("General Overhead (99999-00)", EmployeePerformanceService.OverheadKey("99999-00", false, " General Overhead "));
        Assert.Equal("non-billable time on projects", EmployeePerformanceService.OverheadKey("30847-01", true, "Cambie"));
        Assert.True(EmployeePerformanceService.IsBd(" 99999-10 "));
        Assert.False(EmployeePerformanceService.IsBd("99999-00"));
    }

    [Fact]
    public void Build_PartnersAreGradedLikeEveryone_ThinDataIsNotAndSaysWhy()
    {
        // Ian 19 Dec: "I WANT partners included in the grading" / "Why are we grading them differently?" (#157036).
        var rows = Dated.Build(
            [Project("P1", fee: 200_000, billed: 150_000, prodHrs: 1500, constructionType: "")],
            [
                Hours("P0006", "P1", engHrs: 700, totalHrs: 700),
                Hours("E1", "P1", engHrs: 600, totalHrs: 600),
                Hours("E2", "P1", engHrs: 200, totalHrs: 200),
            ],
            []);

        var partner = rows.Single(r => r.EmployeeId == "P0006");
        Assert.True(partner.HasGrade);
        Assert.Equal("Engineering", partner.GradeRole);   // same group as the staff engineer, by hours
        Assert.Equal("", partner.NoGradeReason);
        var thin = rows.Single(r => r.EmployeeId == "E2");
        Assert.False(thin.HasGrade);
        Assert.Contains("500", thin.NoGradeReason);
        var e1 = rows.Single(r => r.EmployeeId == "E1");
        Assert.True(e1.HasGrade);
        Assert.Equal(2, e1.RoleGroupSize);                // the partner and the staff engineer
        Assert.Equal(2, partner.RoleGroupSize);
        Assert.NotEqual("n/a", partner.ProductivityGrade);
        Assert.InRange(partner.ProductivityScore, 1, 100);   // a real score, not the 0 of "n/a"
        // Two graded engineers: the typical is their midpoint, so each scores the same distance either side of 75
        // (each score is rounded to a whole number, so the pair sums to 150 within 1).
        Assert.InRange(partner.ProductivityScore + e1.ProductivityScore, 149, 151);
    }

    [Fact]
    public void Build_OnlyThePeriodIsGraded_CareerIsShownBeside()
    {
        var rows = Dated.Build(
            [Project("P1", fee: 200_000, billed: 100_000, prodHrs: 1000, constructionType: "")],
            [new EmployeeProjectHours { EmployeeId = "E1", EmployeeName = "E1", Wbs1 = "P1", EngHrs = 1000, TotalHrs = 1000, RecentEngHrs = 0, RecentTotalHrs = 0 }],
            []);

        var row = Assert.Single(rows);
        Assert.False(row.HasGrade);                    // no hours in the review period
        Assert.Equal(1000.0, row.CareerProductionHrs, 6);
        Assert.Equal(100.0, row.CareerFeePerHr, 6);
    }

    private static HistoricalProjectRow Project(string wbs1, double fee, double billed, double prodHrs, string constructionType)
        => new()
        {
            Wbs1 = wbs1,
            Fee = fee,
            FeeBilled = billed,
            EngHrs = prodHrs,
            EstEngBudget = 0,
            ConstructionType = constructionType,
        };

    private static EmployeeProjectHours Hours(
        string employeeId,
        string wbs1,
        double engHrs = 0,
        double draftHrs = 0,
        double totalHrs = 0)
        => new()
        {
            EmployeeId = employeeId,
            EmployeeName = employeeId,
            Wbs1 = wbs1,
            EngHrs = engHrs,
            DraftHrs = draftHrs,
            TotalHrs = totalHrs,
            BillableHrs = totalHrs,
            RecentEngHrs = engHrs,
            RecentDraftHrs = draftHrs,
            RecentTotalHrs = totalHrs,
            RecentBillableHrs = totalHrs,
        };

    private static EmployeeProjectHours Overhead(string employeeId, string wbs1, double hours, bool leave)
        => new()
        {
            EmployeeId = employeeId,
            EmployeeName = employeeId,
            Wbs1 = wbs1,
            TotalHrs = hours,
            RecentTotalHrs = hours,
            RecentLeaveHrs = leave ? hours : 0,
        };
}
