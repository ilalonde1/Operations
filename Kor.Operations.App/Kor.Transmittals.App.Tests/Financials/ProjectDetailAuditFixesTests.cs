#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kor.Operations.Financials;
using Xunit;
using Vm = Kor.Operations.Financials.ProjectFinancialDetailWindow.ProjectFinancialDetailVm;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Codex whole audit of 20 Dec, project detail (D85-D88), worker fin-w1. Compares: discipline shares against the hours
/// in the grid, the fee breakdown's totals against the Overview's hourly rule, the risk drivers against the badge and
/// the Overbilled test, the rate highlight against the committed target, and team shares against their own total.
/// Does NOT compare: the Deltek reads in the window (no fake; D89's coalescing, signed sums, single in-flight read and
/// shown errors are read in code), or the XAML. Same-class fault it would miss: a task whose WBS2 differs from its
/// phase only by case or spaces in Deltek is counted as "not listed" rather than in its phase.
/// </summary>
public sealed class ProjectDetailAuditFixesTests
{
    /// <summary>Row 10464: an undated timesheet line showed as day "01", "Mon Jan 01, 0001" in its tooltip.</summary>
    [Fact]
    public void AnUndatedTimesheetLine_SaysNoDate()
    {
        var undated = new TimesheetDayEntry { Date = null, Hours = 2 };
        Assert.Equal("no date", undated.DisplayDay);
        Assert.StartsWith("No date", undated.Tooltip, System.StringComparison.Ordinal);
        Assert.Equal("07", new TimesheetDayEntry { Date = new System.DateTime(2026, 12, 7) }.DisplayDay);
    }

    [Fact]
    public void D85_DisciplineShares_AreOfTheHoursInTheGrid()
    {
        var vm = new Vm(new FinancialsProjectRow { EngHrs = 60, DraftHrs = 40, InspHrs = 20 });

        var share = vm.Disciplines.ToDictionary(d => d.Discipline, d => d.PercentOfTotal);
        Assert.Equal(0.5, share["Eng"], 6);
        Assert.Equal(1.0 / 3, share["Draft"], 6);
        Assert.Equal(1.0 / 6, share["Insp"], 6);
        Assert.Equal(1.0, vm.Disciplines.Sum(d => d.PercentOfTotal), 6);
        Assert.Equal(100, vm.HoursSpent); // budget burn stays production-only
    }

    [Fact]
    public void D86_XAndOrdinaryTasks_ACredit_AndParentHours_TieToTheOverview()
    {
        var pr = new List<(string Wbs2, string Wbs3, string ChargeType, string RevMethod, double Fee, string Name)>
        {
            ("1.PD", "", "", "", 1_000, "Phase"),
            ("1.PD", "01", "", "", 0, "Phase task"),
            ("2.CA", "05", "", "", 0, "Ordinary hourly task"),
            ("X.1", "", "", "", 300, "X header with fee"),
            ("X.1", "01", "", "", 0, "X task, no fee"),
            ("X.2", "01", "", "", 0, "X hourly"),
            ("X.2", "02", "", "", 0, "X credit"),
        };
        var rev = new Dictionary<(string, string), double>
        {
            [("2.CA", "05")] = 500,
            [("X.2", "01")] = 200,
            [("X.2", "02")] = -50,
        };
        var hrs = new Dictionary<(string, string), double>
        {
            [("1.PD", "")] = 3,
            [("1.PD", "01")] = 10,
            [("X.2", "01")] = 5,
            [("", "")] = 7,          // charged to the job itself
        };

        var c = ProjectFinancialDetailWindow.ClassifyFeeElements(pr, rev, hrs, 185);

        // The Overview's rule: every fee-0 task with billings, signed: 500 + 200 - 50.
        Assert.Equal(650, c.OverviewHourly);
        Assert.Equal(3, c.Hourly.Count);
        Assert.Equal(13, c.Initial.Single().Hours);
        Assert.Equal(300, c.FixedExtras.Single().Fee);
        Assert.Equal(7, c.Absorbed.Single(a => a.Wbs2 == "").Hours);
        // Every hour read is somewhere in the breakdown.
        var shown = c.Initial.Concat(c.FixedExtras).Concat(c.Absorbed).Concat(c.Hourly).Sum(x => x.Hours);
        Assert.Equal(hrs.Values.Sum(), shown);
    }

    [Fact]
    public void D87_ACriticalBadge_AlwaysListsItsDriver()
    {
        var vm = new Vm(new FinancialsProjectRow { Fee = 1_000, EngHrs = 20, EngBudget = 100, DraftHrs = 100, DraftBudget = 100 });
        Assert.Equal("Critical", vm.DeliveryConfidence);
        Assert.NotEmpty(vm.RiskDrivers);
        Assert.Equal(System.Windows.Visibility.Collapsed, vm.NoRiskDriversVisibility);
    }

    [Fact]
    public void D87_PendingBillingOverTheFee_IsADriver_LikeTheBadge()
    {
        var vm = new Vm(new FinancialsProjectRow { Fee = 100, FeeBilled = 90, UnpostedFeeBilled = 20 });
        Assert.Equal(System.Windows.Visibility.Visible, vm.OverbilledVisibility);
        Assert.Contains(vm.RiskDrivers, d => d.Contains("more than the total project fee", StringComparison.Ordinal));
    }

    [Fact]
    public void D87_TheRateHighlight_UsesTheCommittedTarget()
    {
        var row = new FeeBreakdownRow { Fee = 2_000, Hours = 10, TargetRate = 250 };
        Assert.True(row.IsBelowTarget); // 200/h under a 250 target
    }

    [Fact]
    public void D88_TwoPeopleWithOneName_StayTwoRows_AndTheSharesMake100Percent()
    {
        var rows = ProjectFinancialDetailWindow.TeamShares(new[] { ("Pat Lee", 60.0), ("Pat Lee", 40.0) });
        Assert.Equal(2, rows.Count);
        Assert.Equal(1.0, rows.Sum(r => r.PercentOfProject), 6);
    }
}
