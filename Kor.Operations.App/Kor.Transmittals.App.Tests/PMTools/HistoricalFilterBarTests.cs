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
        Job("26001", "Alpha Tower",  "A", 2026, fee: 50_000, eng: 80, pm: "Alice", dm: "Dana", construction: "Concrete", category: "Residential", drafting: "Revit"),
        Job("26002", "Beta House",   "C", 2026, fee: 10_000, eng: 40, pm: "Bob"),
        Job("25001", "Gamma Mall",   "C", 2025, fee: 30_000, eng: 70, pm: "Alice"),
        Job("25002", "Delta No Fee", "A", 2025, fee: 0,      eng: 20, pm: "Bob"),
        Job("24001", "Echo No Hours","C", 2024, fee: 40_000, eng: 0,  pm: "Alice"),
    };

    private static HistoricalProjectRow Job(string wbs1, string name, string status, int year, double fee, double eng, string pm,
                                            string dm = "", string construction = "", string category = "", string drafting = "") => new()
    {
        Wbs1 = wbs1, Name = name, Status = status, OpenDate = new DateTime(year, 3, 1),
        Fee = fee, EngHrs = eng, DraftHrs = eng > 0 ? 10 : 0, Pm = pm,
        DraftingManager = dm, ConstructionType = construction, ProjectCategory = category, DraftingType = drafting,
    };

    /// <summary>The keys the per-pick theory below covers; a new quick pick must be added there too.</summary>
    private static readonly string[] PicksCovered = { "active", "closed", "thisyear", "lastyear", "fee25k", "everything" };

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
    public void EveryQuickPickOnTheBarIsHandledAndCoveredByTheTheory()
    {
        // The bar's picks are exactly the ones the theory above checks row by row and tag by tag (review 5782).
        Assert.Equal(PicksCovered.OrderBy(k => k), Loaded().QuickPicks.Select(p => p.Key).OrderBy(k => k));

        // A pick with no case in ApplyQuickPick would leave every other filter as it was when clicked.
        foreach (var pick in Loaded().QuickPicks)
        {
            var vm = Loaded();
            vm.SelectedPm = "Bob";
            vm.SelectedDraftingMgr = "Dana";
            vm.SearchText = "x";
            vm.ApplyQuickPick(pick.Key);
            Assert.DoesNotContain(Chips(vm), c => c.StartsWith("PM:") || c.StartsWith("Drafting Mgr:") || c.StartsWith("Search:"));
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
    [InlineData("year", "Year: 2026")]
    [InlineData("pm", "PM: Alice")]
    [InlineData("dm", "Drafting Mgr: Dana")]
    [InlineData("construction", "Construction: Concrete")]
    [InlineData("category", "Category: Residential")]
    [InlineData("drafting", "Drafting: Revit")]
    [InlineData("search", "Search: \"Tower\"")]
    public void EachTagKeyClearsItsOwnFilter(string key, string chip)
    {
        var vm = Loaded();
        var unfiltered = vm.FilterCountText;
        switch (key)
        {
            case "status": vm.SelectedStatus = "Active"; break;
            case "data": vm.SelectedHoursFilter = "All"; break;
            case "year": vm.SelectedYear = "2026"; break;
            case "pm": vm.SelectedPm = "Alice"; break;
            case "dm": vm.SelectedDraftingMgr = "Dana"; break;
            case "construction": vm.SelectedConstructionType = "Concrete"; break;
            case "category": vm.SelectedProjectCategory = "Residential"; break;
            case "drafting": vm.SelectedDraftingType = "Revit"; break;
            case "search": vm.SearchText = " Tower "; break;
        }
        Assert.Equal(new[] { chip }, Chips(vm));
        Assert.NotEqual(unfiltered, vm.FilterCountText);   // the filter really narrowed (or widened) the list (review 5783)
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
    public void PerformanceSummaryHidesTheProjectFiltersAndSaysWhereToStart()
    {
        // Ian 20 Dec, "idiot proof": the grades use every job, so the project filters are hidden on that view only.
        var vm = Loaded();
        var changed = new List<string>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName ?? "");
        Assert.True(vm.ShowProjectFilters);
        Assert.StartsWith("Click a row", vm.EmptyDetailText);

        foreach (var card in vm.ViewCards)
        {
            vm.ViewMode = card.Name;
            Assert.Equal(card.Name != HistoricalAnalyticsViewModel.PerformanceSummaryView, vm.ShowProjectFilters);
        }
        Assert.Contains(nameof(HistoricalAnalyticsViewModel.ShowProjectFilters), changed);

        vm.ViewMode = HistoricalAnalyticsViewModel.PerformanceSummaryView;
        Assert.Contains("person's name", vm.EmptyDetailText);
        Assert.Contains($"{PerformanceScoring.TypicalScore:0} = typical", vm.GradePlainTypical);
        Assert.Contains($"({PerformanceScoring.BillableWeight * 100:0}% of the score)", vm.GradePlainMeasures);   // "40%", any culture
        Assert.Contains($"({PerformanceScoring.EfficiencyWeight * 100:0}%)", vm.GradePlainMeasures);
        Assert.Contains(nameof(HistoricalAnalyticsViewModel.EmptyDetailText), changed);
        Assert.Contains($"last {EmployeePerformanceService.ReviewWindowMonths} months", vm.GradesUseEveryJobText);
    }

    [Fact]
    public void GradeWeightsReadTheSameInAFrenchCulture()
    {
        // review 5794: '{x:P0}' prints "40 %" under fr-FR; the plain lines must say "40%" on every PC.
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("fr-FR");
            var vm = Loaded();
            Assert.Contains("(40% of the score)", vm.GradePlainMeasures);
            Assert.Contains("(60%)", vm.GradePlainMeasures);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void YearBeforeIsTheCalendarYearBeforeEvenWithOneYearOnRecord()
    {
        // D26 (Codex 20 Dec, round 2): "Year before" is the latest year on record minus one, whatever is on record. With
        // one year it used to fall back to every year, so the pick showed the whole list under a "Year before" label.
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(new List<HistoricalProjectRow> { Job("26001", "Only", "A", 2026, 50_000, 80, "Alice") });

        vm.ApplyQuickPick("lastyear");

        Assert.Equal("2025", vm.SelectedYear);
        Assert.Contains("Year: 2025", vm.ActiveFilterChips.Select(c => c.Text));
        Assert.Equal("0 of 1 projects shown", vm.FilterCountText);
        // Row 10464: the Opened list can show the year picked, and a reload keeps it.
        Assert.Equal(new[] { "All", "2026", "2025" }, vm.YearOptions);
        vm.SetRows(new List<HistoricalProjectRow> { Job("26001", "Only", "A", 2026, 50_000, 80, "Alice") });
        Assert.Equal("2025", vm.SelectedYear);
        Assert.Contains("2025", vm.YearOptions);
    }
}
