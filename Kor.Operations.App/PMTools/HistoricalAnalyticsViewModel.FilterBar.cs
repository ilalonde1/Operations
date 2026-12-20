#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace Kor.Operations.PMTools
{
    /// <summary>
    /// The Historical filter bar, made easy to read (Ian 19 Dec: "make this filtering section all a little more intuitive
    /// ... a little more wizardry so people realize there is a plethora of choice", then "Yes - please do the filter bar
    /// work"). Four parts, all over the filters that already exist (no number on screen changes):
    ///  1. the views as cards with a one-line description, not a closed dropdown;
    ///  2. quick picks that set filters in one click;
    ///  3. the filters grouped under plain questions (in the window);
    ///  4. every filter that narrows the list shown as a removable tag, with "Clear all" and a live count.
    /// </summary>
    internal sealed partial class HistoricalAnalyticsViewModel
    {
        /// <summary>One view card: its name (the view mode) and what it shows.</summary>
        public sealed record ViewCard(string Name, string Description);

        /// <summary>The views, in the dropdown's old order, each with what it shows.</summary>
        public IReadOnlyList<ViewCard> ViewCards { get; } = new[]
        {
            new ViewCard("Projects", "Every job, one row each"),
            new ViewCard("PM Summary", "Totals by project manager"),
            new ViewCard("DM Summary", "Totals by drafting manager"),
            new ViewCard(PerformanceSummaryView, "Staff grades and actions"),
            new ViewCard("Fee Bands", "Totals by job size"),
            new ViewCard("Construction Type", "Totals by structural system"),
            new ViewCard("YoY Trend", "Year by year"),
        };

        /// <summary>One quick pick: a button that sets one or more filters.</summary>
        public sealed record QuickPick(string Key, string Label, string Tip);

        public IReadOnlyList<QuickPick> QuickPicks { get; } = new[]
        {
            new QuickPick("active", "Active jobs", "Only jobs that are still active in Deltek"),
            new QuickPick("closed", "Closed jobs", "Only jobs that are closed"),
            new QuickPick("thisyear", "Latest year", "Only jobs opened in the latest year that has any jobs on record (usually this year)"),
            new QuickPick("lastyear", "Year before", "Only jobs opened in the year before the latest year on record"),
            new QuickPick("fee25k", "Fee $25K+", "Only jobs with a fee of $25,000 or more and logged hours"),
            new QuickPick("everything", "Every job", "Clear every filter and include jobs with no hours or no fee"),
        };

        /// <summary>One removable tag for a filter that narrows the list.</summary>
        public sealed record FilterChip(string Key, string Text);

        /// <summary>Every filter currently narrowing the list, as tags (empty when nothing is narrowed beyond the default).</summary>
        public ObservableCollection<FilterChip> ActiveFilterChips { get; } = new();

        public bool HasActiveFilters => ActiveFilterChips.Count > 0;

        /// <summary>"1,183 of 10,019 projects shown".</summary>
        public string FilterCountText =>
            $"{VisibleCount.ToString("N0", CultureInfo.InvariantCulture)} of {LoadedCount.ToString("N0", CultureInfo.InvariantCulture)} projects shown";

        /// <summary>The Data filter's default: the list opens on jobs with hours and a fee, so that is not shown as a tag.</summary>
        public const string DefaultHoursFilter = "Has Hours + Fee";

        /// <summary>The Data filter for fee $25K+ with hours; the option list and the quick pick share it (review 5756).</summary>
        public const string Fee25KHoursFilter = "Fee ≥ $25K + Hours";

        /// <summary>Rebuilds the tags and the count; called at the end of every filter pass.</summary>
        private void RefreshFilterChips()
        {
            var chips = new List<FilterChip>();
            void Add(string key, string label, string value, string unset)
            {
                if (!string.IsNullOrWhiteSpace(value) && !string.Equals(value, unset, StringComparison.Ordinal))
                    chips.Add(new FilterChip(key, $"{label}: {value}"));
            }
            Add("status", "Status", _selectedStatus, "All");
            Add("data", "Data", _selectedHoursFilter, DefaultHoursFilter);
            Add("year", "Year", _selectedYear, "All");
            Add("pm", "PM", _selectedPm, "All");
            Add("dm", "Drafting Mgr", _selectedDraftingMgr, "All");
            Add("construction", "Construction", _selectedConstructionType, "All");
            Add("category", "Category", _selectedProjectCategory, "All");
            Add("drafting", "Drafting", _selectedDraftingType, "All");
            if (!string.IsNullOrWhiteSpace(_searchText)) chips.Add(new FilterChip("search", $"Search: \"{_searchText.Trim()}\""));

            ActiveFilterChips.Clear();
            foreach (var c in chips) ActiveFilterChips.Add(c);
            OnPropertyChanged(nameof(HasActiveFilters));
            OnPropertyChanged(nameof(FilterCountText));
        }

        /// <summary>Removes one tag's filter (back to its default).</summary>
        public void ClearFilter(string key)
        {
            switch (key)
            {
                case "status": SelectedStatus = "All"; break;
                case "data": SelectedHoursFilter = DefaultHoursFilter; break;
                case "year": SelectedYear = "All"; break;
                case "pm": SelectedPm = "All"; break;
                case "dm": SelectedDraftingMgr = "All"; break;
                case "construction": SelectedConstructionType = "All"; break;
                case "category": SelectedProjectCategory = "All"; break;
                case "drafting": SelectedDraftingType = "All"; break;
                case "search": SearchText = ""; break;
            }
        }

        /// <summary>Every filter back to its default, in one filter pass.</summary>
        public void ClearAllFilters() => SetFilters(status: "All", data: DefaultHoursFilter, year: "All");

        /// <summary>Applies a quick pick: the other filters go back to their defaults so the pick means what it says.</summary>
        public void ApplyQuickPick(string key)
        {
            var years = YearOptions.Where(y => y != "All").ToList();   // newest first
            switch (key)
            {
                case "active": SetFilters(status: "Active", data: DefaultHoursFilter, year: "All"); break;
                case "closed": SetFilters(status: "Closed", data: DefaultHoursFilter, year: "All"); break;
                case "thisyear": SetFilters(status: "All", data: DefaultHoursFilter, year: years.Count > 0 ? years[0] : "All"); break;
                case "lastyear": SetFilters(status: "All", data: DefaultHoursFilter, year: years.Count > 1 ? years[1] : "All"); break;
                case "fee25k": SetFilters(status: "All", data: Fee25KHoursFilter, year: "All"); break;
                case "everything": SetFilters(status: "All", data: "All", year: "All"); break;
            }
        }

        /// <summary>Sets status, data and year as given and every other filter to its default, then filters once.</summary>
        private void SetFilters(string status, string data, string year)
        {
            _selectedStatus = status;
            _selectedHoursFilter = HoursFilterOptions.Contains(data) ? data : DefaultHoursFilter;
            _selectedYear = YearOptions.Contains(year) ? year : "All";
            _selectedPm = "All";
            _selectedDraftingMgr = "All";
            _selectedConstructionType = "All";
            _selectedProjectCategory = "All";
            _selectedDraftingType = "All";
            _searchText = "";
            foreach (var p in new[] { nameof(SelectedStatus), nameof(SelectedHoursFilter), nameof(SelectedYear), nameof(SelectedPm),
                                      nameof(SelectedDraftingMgr), nameof(SelectedConstructionType), nameof(SelectedProjectCategory),
                                      nameof(SelectedDraftingType), nameof(SearchText) })
                OnPropertyChanged(p);
            ApplyFilter();
        }
    }
}
