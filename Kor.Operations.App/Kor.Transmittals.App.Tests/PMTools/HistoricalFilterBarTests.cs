#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// The Historical filter bar's view model (HistoricalAnalyticsViewModel.FilterBar.cs): quick picks, removable tags,
/// Clear all and the "N of M projects shown" count. Before 20 Dec only an on-screen run checked it.
/// COVERS: which rows each quick pick leaves, the tags each state shows, removing one tag, Clear all, the count text.
/// DOES NOT COVER: the XAML bindings (that a click reaches these methods), the view cards, the grading or any summary
/// view's numbers. A same-class fault it would NOT catch: a tag button bound to the wrong key in the window.
/// </summary>
public sealed class HistoricalFilterBarTests
{
    // Five jobs: three with hours and a fee (the default view), one with no fee, one with no hours.
    private static List<HistoricalProjectRow> Jobs() => new()
    {
        Job("26001", "Alpha Tower",  "A", 2026, fee: 50_000, eng: 80, pm: "Alice"),
        Job("26002", "Beta House",   "C", 2026, fee: 10_000, eng: 40, pm: "Bob"),
        Job("25001", "Gamma Mall",   "C", 2025, fee: 30_000, eng: 70, pm: "Alice"),
        Job("25002", "Delta No Fee", "A", 2025, fee: 0,      eng: 20, pm: "Bob"),
        Job("24001", "Echo No Hours","C", 2024, fee: 40_000, eng: 0,  pm: "Alice"),
    };

    private static HistoricalProjectRow Job(string wbs1, string name, string status, int year, double fee, double eng, string pm) => new()
    {
        Wbs1 = wbs1, Name = name, Status = status, OpenDate = new DateTime(year, 3, 1),
        Fee = fee, EngHrs = eng, DraftHrs = eng > 0 ? 10 : 0, Pm = pm,
    };

    private static HistoricalAnalyticsViewModel Loaded()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(Jobs());
        return vm;
    }

    private static string[] Shown(HistoricalAnalyticsViewModel vm) => vm.Rows.Select(r => r.Wbs1).OrderBy(w => w).ToArray();
    private static string[] Chips(HistoricalAnalyticsViewModel vm) => vm.ActiveFilterChips.Select(c => c.Text).ToArray();

    [Fact]
    public void TheDefaultViewShowsJobsWithHoursAndAFeeAndNoTag()
    {
        var vm = Loaded();

        Assert.Equal(new[] { "25001", "26001", "26002" }, Shown(vm));
        Assert.Empty(vm.ActiveFilterChips);
        Assert.False(vm.HasActiveFilters);
        Assert.Equal("3 of 5 projects shown", vm.FilterCountText);
    }

    [Theory]
    [InlineData("active",     new[] { "26001" },                            new[] { "Status: Active" })]
    [InlineData("closed",     new[] { "25001", "26002" },                   new[] { "Status: Closed" })]
    [InlineData("thisyear",   new[] { "26001", "26002" },                   new[] { "Year: 2026" })]
    [InlineData("lastyear",   new[] { "25001" },                            new[] { "Year: 2025" })]
    [InlineData("fee25k",     new[] { "25001", "26001" },                   new[] { "Data: Fee ≥ $25K + Hours" })]
    [InlineData("everything", new[] { "24001", "25001", "25002", "26001", "26002" }, new[] { "Data: All" })]
    public void EachQuickPickLeavesItsJobsAndShowsItsTag(string key, string[] expectedJobs, string[] expectedChips)
    {
        var vm = Loaded();

        vm.ApplyQuickPick(key);

        Assert.Equal(expectedJobs, Shown(vm));
        Assert.Equal(expectedChips, Chips(vm));
        Assert.True(vm.HasActiveFilters);
        Assert.Equal($"{expectedJobs.Length} of 5 projects shown", vm.FilterCountText);
    }

    [Fact]
    public void EveryQuickPickOnTheBarIsHandled()
    {
        // A pick added to QuickPicks without a case in ApplyQuickPick would do nothing when clicked.
        foreach (var pick in Loaded().QuickPicks)
        {
            var vm = Loaded();
            vm.SelectedPm = "Bob";   // a state every pick must change
            vm.ApplyQuickPick(pick.Key);
            Assert.DoesNotContain("PM: Bob", Chips(vm));
        }
    }

    [Fact]
    public void AQuickPickResetsTheOtherFilters()
    {
        var vm = Loaded();
        vm.SelectedPm = "Alice";
        vm.SearchText = "Gamma";
        Assert.Equal(new[] { "PM: Alice", "Search: \"Gamma\"" }, Chips(vm));

        vm.ApplyQuickPick("closed");

        Assert.Equal("All", vm.SelectedPm);
        Assert.Equal("", vm.SearchText);
        Assert.Equal(new[] { "Status: Closed" }, Chips(vm));
        Assert.Equal(new[] { "25001", "26002" }, Shown(vm));
    }

    [Fact]
    public void RemovingOneTagClearsOnlyThatFilter()
    {
        var vm = Loaded();
        vm.SelectedStatus = "Closed";
        vm.SelectedPm = "Alice";
        vm.SelectedYear = "2025";
        Assert.Equal(new[] { "Status: Closed", "Year: 2025", "PM: Alice" }, Chips(vm));
        Assert.Equal(new[] { "25001" }, Shown(vm));

        vm.ClearFilter("pm");

        Assert.Equal(new[] { "Status: Closed", "Year: 2025" }, Chips(vm));
        Assert.Equal("Closed", vm.SelectedStatus);
        Assert.Equal("2025", vm.SelectedYear);
        Assert.Equal("1 of 5 projects shown", vm.FilterCountText);

        vm.ClearFilter("year");
        Assert.Equal(new[] { "Status: Closed" }, Chips(vm));
        Assert.Equal(new[] { "25001", "26002" }, Shown(vm));
    }

    [Theory]
    [InlineData("status", "Status: Active")]
    [InlineData("data", "Data: All")]
    [InlineData("search", "Search: \"Tower\"")]
    public void EachTagKeyClearsItsOwnFilter(string key, string chip)
    {
        var vm = Loaded();
        if (key == "status") vm.SelectedStatus = "Active";
        if (key == "data") vm.SelectedHoursFilter = "All";
        if (key == "search") vm.SearchText = " Tower ";
        Assert.Equal(new[] { chip }, Chips(vm));
        Assert.Equal(key, vm.ActiveFilterChips.Single().Key);

        vm.ClearFilter(key);

        Assert.Empty(vm.ActiveFilterChips);
        Assert.Equal("3 of 5 projects shown", vm.FilterCountText);
    }

    [Fact]
    public void ClearAllPutsEveryFilterBackToItsDefault()
    {
        var vm = Loaded();
        vm.SelectedStatus = "Active";
        vm.SelectedHoursFilter = "All";
        vm.SelectedYear = "2025";
        vm.SelectedPm = "Bob";
        vm.SearchText = "Delta";
        Assert.Equal(new[] { "25002" }, Shown(vm));
        Assert.Equal(5, vm.ActiveFilterChips.Count);

        vm.ClearAllFilters();

        Assert.Empty(vm.ActiveFilterChips);
        Assert.False(vm.HasActiveFilters);
        Assert.Equal(("All", HistoricalAnalyticsViewModel.DefaultHoursFilter, "All", "All", ""),
                     (vm.SelectedStatus, vm.SelectedHoursFilter, vm.SelectedYear, vm.SelectedPm, vm.SearchText));
        Assert.Equal(new[] { "25001", "26001", "26002" }, Shown(vm));
        Assert.Equal("3 of 5 projects shown", vm.FilterCountText);
    }

    [Fact]
    public void TheCountUsesThousandsSeparators()
    {
        var rows = Enumerable.Range(0, 1_234)
            .Select(i => Job($"J{i:0000}", $"Job {i}", "C", 2025, fee: i < 1_100 ? 20_000 : 0, eng: 10, pm: "Alice"))
            .ToList();
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(rows);

        Assert.Equal("1,100 of 1,234 projects shown", vm.FilterCountText);
    }

    [Fact]
    public void YearPicksFallBackToAllWhenTooFewYearsAreOnRecord()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(new List<HistoricalProjectRow> { Job("26001", "Only", "A", 2026, 50_000, 80, "Alice") });

        vm.ApplyQuickPick("lastyear");

        Assert.Equal("All", vm.SelectedYear);
        Assert.Empty(vm.ActiveFilterChips);
        Assert.Equal("1 of 1 projects shown", vm.FilterCountText);
    }
}
