#nullable enable
using System.Linq;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// The PM sections of the Workload Meeting (spec docs/KOR-PMTools-Redesign-Spec-2026-11-26.md):
/// R9 totals over prioritised jobs only, R10's prioritised-unbilled order key, R14 grouping by
/// drafting manager.
///
/// Covers: which rows count as prioritised; the per-group prioritised fee / unbilled and their
/// in-place recompute after a priority changes; the group key for PM and drafting-manager
/// grouping, including a blank drafting manager; placeholder groups last in all five sort modes
/// (OrderGroups); the priority sort key and palette; one BuildPmGroups rebuild on the real view
/// model keeping the open sections open (row 2437).
/// Does NOT cover: the window's filters, the button wiring, the re-sort after load, or the scroll
/// offset WorkloadMeetingWindow.ReloadAsync puts back (UI only). A same-class fault it would miss:
/// a future rebuild path that replaces PmGroups without going through BuildPmGroups.
/// </summary>
public sealed class WorkloadMeetingGroupTests
{
    private static PmProjectRow Row(string wbs1, string pm, string dm, double fee, double billed, int priority)
    {
        var r = PmProjectRow.FromProject(new FinancialsProjectRow
        {
            Wbs1 = wbs1, Name = wbs1, Pm = pm, DraftingManager = dm, Fee = fee, FeeBilled = billed,
        }, 1.36);
        r.MeetingPriority = priority;
        return r;
    }

    [Fact]
    public void Group_TotalsPrioritisedJobsOnly_AndRecomputesInPlace()
    {
        var a = Row("A", "Conor", "Serban", fee: 100_000, billed: 40_000, priority: 1);
        var b = Row("B", "Conor", "Serban", fee: 50_000, billed: 10_000, priority: 0);
        var c = Row("C", "Conor", "", fee: 20_000, billed: 5_000, priority: 5);

        var g = new PmGroupViewModel("Conor", new[] { a, b, c });

        Assert.Equal(3, g.ProjectCount);
        Assert.Equal(170_000, g.TotalFee);
        Assert.Equal(2, g.PrioritisedCount);
        Assert.Equal(120_000, g.PrioritisedFee);
        Assert.Equal(75_000, g.PrioritisedUnbilled);   // (100k-40k) + (20k-5k)

        b.MeetingPriority = 2;
        g.RecomputePrioritised();
        Assert.Equal(3, g.PrioritisedCount);
        Assert.Equal(115_000, g.PrioritisedUnbilled);
        Assert.StartsWith("Prioritised: 3", g.PrioritisedSummary);
    }

    [Fact]
    public void Group_WithNoPriorities_SaysSo()
    {
        var g = new PmGroupViewModel("Jason", new[] { Row("X", "Jason", "Mark", 10_000, 0, 0) });
        Assert.Equal(0, g.PrioritisedCount);
        Assert.Equal("No prioritised jobs", g.PrioritisedSummary);
    }

    [Fact]
    public void GroupKey_ByPm_OrByDraftingManager_WithBlankLabelled()
    {
        var withDm = Row("A", " Conor Murtagh ", " Serban Acosti ", 1, 0, 1);
        var noDm = Row("B", "Conor Murtagh", "  ", 1, 0, 1);

        Assert.Equal("Conor Murtagh", PmToolsViewModel.GroupKey(withDm, byDraftingManager: false));
        Assert.Equal("Serban Acosti", PmToolsViewModel.GroupKey(withDm, byDraftingManager: true));
        Assert.Equal(PmToolsViewModel.NoDraftingManagerLabel, PmToolsViewModel.GroupKey(noDm, byDraftingManager: true));
    }

    /// <summary>Row 2435: whatever the sort, the "nobody" groups (no PM, no drafting manager, no
    /// drafting hours) follow every named group, even when they carry the most fee, risk or unbilled
    /// or sort first by name ("(" before letters).</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void OrderGroups_PlaceholderGroupsLast_InEverySortMode(int sortMode)
    {
        var big = Row("BIG", "", "", fee: 900_000, billed: 0, priority: 1);
        var rows = new[]
        {
            (PmToolsViewModel.GroupKey(big, byDraftingManager: false), big),
            (PmToolsViewModel.NoDraftingManagerLabel, Row("DM0", "", "", 800_000, 0, 1)),
            (PmToolsViewModel.NoRecentDrafterLabel, Row("DR0", "", "", 700_000, 0, 1)),
            ("Adam Able", Row("A1", "Adam Able", "", 10_000, 0, 1)),
            ("Zed Zulu", Row("Z1", "Zed Zulu", "", 20_000, 0, 1)),
        };
        var grouped = rows.GroupBy(x => x.Item1, x => x.Item2, System.StringComparer.OrdinalIgnoreCase).ToList();

        var keys = PmToolsViewModel.OrderGroups(grouped, sortMode).Select(g => g.Key).ToList();

        Assert.Equal(PmToolsViewModel.NoPmLabel, PmToolsViewModel.GroupKey(big, byDraftingManager: false));
        Assert.Equal(new[] { false, false, true, true, true }, keys.Select(PmToolsViewModel.IsPlaceholderKey));
    }

    /// <summary>Row 2437: BuildPmGroups (every scope/filter/sort/refresh) keeps the sections that were
    /// open open and leaves the rest closed; here through a sort change on the real view model, which
    /// also shows the no-PM group last end to end.</summary>
    [Fact]
    public void Rebuild_KeepsOpenSectionsOpen_AndPutsNoPmLast()
    {
        var vm = new PmToolsViewModel(new FinancialsService(
            new Kor.Operations.App.Options.DeltekOdbcOptions(), new Kor.Operations.App.Options.FinancialsOptions()));
        vm.ProjectRows.ReplaceAll(new[]
        {
            Row("A1", "Adam Able", "", 10_000, 0, 1),
            Row("Z1", "Zed Zulu", "", 20_000, 0, 1),
            Row("N1", "", "", 900_000, 0, 1),
        });
        vm.RebuildPmGroups();
        Assert.Equal(new[] { "Zed Zulu", "Adam Able", PmToolsViewModel.NoPmLabel }, vm.PmGroups.Select(g => g.PmName));
        Assert.All(vm.PmGroups, g => Assert.False(g.IsExpanded));

        vm.PmGroups.Single(g => g.PmName == "Adam Able").IsExpanded = true;
        vm.PmGroupSortMode = 1;   // by name: a rebuild

        Assert.Equal(new[] { "Adam Able", "Zed Zulu", PmToolsViewModel.NoPmLabel }, vm.PmGroups.Select(g => g.PmName));
        Assert.Equal(new[] { true, false, false }, vm.PmGroups.Select(g => g.IsExpanded));
    }

    /// <summary>C02 (row 2451): the open sections are kept per grouping mode, not rebuilt from the groups
    /// shown - PM -> drafting manager -> PM, and a filter where an open PM has no rows and back, both find
    /// the section open again; a drafting manager with an open PM's name does not inherit it.</summary>
    [Fact]
    public void OpenSections_SurviveAGroupingRoundTrip_AndAGroupWithNoRows()
    {
        var vm = new PmToolsViewModel(new FinancialsService(
            new Kor.Operations.App.Options.DeltekOdbcOptions(), new Kor.Operations.App.Options.FinancialsOptions()));
        var a1 = Row("A1", "Adam Able", "Zed Zulu", 10_000, 0, 1);
        var z1 = Row("Z1", "Zed Zulu", "Mark", 20_000, 0, 1);
        vm.ProjectRows.ReplaceAll(new[] { a1, z1 });
        vm.RebuildPmGroups();
        vm.PmGroups.Single(g => g.PmName == "Zed Zulu").IsExpanded = true;

        vm.GroupByDraftingManager = true;                     // a drafting manager also called Zed Zulu
        Assert.All(vm.PmGroups, g => Assert.False(g.IsExpanded));
        vm.GroupByDraftingManager = false;                    // back to PM
        Assert.True(vm.PmGroups.Single(g => g.PmName == "Zed Zulu").IsExpanded);

        vm.SelectedPhase = "CD";                              // no row has a phase: every group hidden
        Assert.Empty(vm.PmGroups);
        vm.SelectedPhase = "All";
        Assert.True(vm.PmGroups.Single(g => g.PmName == "Zed Zulu").IsExpanded);
        Assert.False(vm.PmGroups.Single(g => g.PmName == "Adam Able").IsExpanded);

        vm.CollapseAllSections();                             // a new window opens
        vm.GroupByDraftingManager = true;
        vm.GroupByDraftingManager = false;
        Assert.All(vm.PmGroups, g => Assert.False(g.IsExpanded));
    }

    [Fact]
    public void FeeSplit_EarnedAndCost_GiveJimsRatios()
    {
        // 31170-01 shape from the Deltek findings: original 111k, billed 127k = 114% of original.
        var r = PmProjectRow.FromProject(new FinancialsProjectRow
        {
            Wbs1 = "31170-01", Fee = 131_000, ExtraFee = 20_000, FeeBilled = 126_540,
            EarnedFee = 140_000, EngLaborCost = 30_000, DraftLaborCost = 14_000,
        }, 1.36);

        Assert.Equal(111_000, r.OriginalFee);
        Assert.Equal("114%", r.PercentBilledOfOriginalText);
        Assert.Equal(44_000, r.LaborCost);
        Assert.Equal(126_540 / 140_000.0, r.BilledToEarned, 6);
        Assert.Equal(126_540 / 44_000.0, r.BilledToCost, 6);
    }

    [Fact]
    public void BilledToEarnedText_IsADash_WhenNothingIsEarned()
    {
        var r = PmProjectRow.FromProject(new FinancialsProjectRow
        {
            Wbs1 = "X1", Fee = 50_000, FeeBilled = 10_000, EngLaborCost = 12_000,
        }, 1.36);
        Assert.Equal("-", r.BilledToEarnedText);   // no earned recorded
    }

    [Fact]
    public void UsaProject_MoneyIsConvertedLikeFee()
    {
        var r = PmProjectRow.FromProject(new FinancialsProjectRow
        {
            Wbs1 = "31195-01", Org = "USA", Fee = 100_000, ExtraFee = 10_000, EarnedFee = 20_000, EngLaborCost = 10_000,
        }, 1.36);
        Assert.Equal(136_000, r.Fee, 6);
        Assert.Equal(13_600, r.ExtraFee, 6);
        Assert.Equal(27_200, r.EarnedFee, 6);
        Assert.Equal(13_600, r.LaborCost, 6);
    }

    [Fact]
    public void Drafters_AJobUnderEveryRecentDrafter_MostHoursFirst_AndNoneLabelled()
    {
        var map = FinancialsService.GroupDrafters(new[]
        {
            ("31251-01", "Nelson Yu", 6.0), ("31251-01", "Jing Zheng", 20.0), ("31251-01", "Nelson Yu", 1.0),
            ("31184-01", "Lindsay Finnigan", 4.0), ("90000-01", "Zero Hours", 0.0),
        });
        Assert.Equal(new[] { "Jing Zheng", "Nelson Yu" }, map["31251-01"]);
        Assert.False(map.ContainsKey("90000-01"));   // no hours, no drafter

        var shared = Row("31251-01", "Conor", "", 1, 0, 1);
        var nobody = Row("40000-01", "Conor", "", 1, 0, 1);
        Assert.Equal(new[] { "Jing Zheng", "Nelson Yu" }, PmToolsViewModel.DrafterKeys(shared, map).Select(k => k.Key));
        Assert.Equal(new[] { PmToolsViewModel.NoRecentDrafterLabel }, PmToolsViewModel.DrafterKeys(nobody, map).Select(k => k.Key));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    public void IsPrioritised_IsP1ToP5(int priority, bool expected)
    {
        Assert.Equal(expected, PmToolsViewModel.IsPrioritised(Row("A", "p", "d", 1, 0, priority)));
        Assert.Equal(expected, PmToolsViewModel.IsPrioritised(priority));
    }

    /// <summary>Row 2436: sorting the Priority column ascending gives P1..P5, then the blanks.</summary>
    [Fact]
    public void PrioritySortKey_P1First_BlanksLast()
    {
        var rows = new[] { 0, 3, 1, 0, 5, 2 }.Select((p, i) => Row("R" + i, "p", "d", 1, 0, p)).ToList();
        var sorted = rows.OrderBy(r => r.MeetingPrioritySortKey).Select(r => r.MeetingPriority);
        Assert.Equal(new[] { 1, 2, 3, 5, 0, 0 }, sorted);
    }

    /// <summary>Cleanup 3: one palette. The grid stripe, the top-list chip and the toolbar chip read
    /// PmToolsViewModel.PriorityColorHex; no priority is transparent, never grey.</summary>
    [Fact]
    public void PriorityColours_ComeFromOnePalette()
    {
        for (var p = 1; p <= 5; p++)
        {
            var hex = PmToolsViewModel.PriorityColorHex(p);
            Assert.NotNull(hex);
            Assert.Equal(hex, Row("A", "p", "d", 1, 0, p).MeetingPriorityColorHex);
            Assert.Equal(hex, new Kor.Operations.App.PMTools.WorkloadMeetingProjectRow { Priority = p }.PriorityColorHex);
            Assert.Equal(hex, new Kor.Operations.App.PMTools.WorkloadMeetingPriorityChip { Priority = p, Count = 1 }.ColorHex);
        }
        Assert.Null(PmToolsViewModel.PriorityColorHex(0));
        Assert.Equal("Transparent", Row("A", "p", "d", 1, 0, 0).MeetingPriorityColorHex);
        Assert.Equal(5, Enumerable.Range(1, 5).Select(PmToolsViewModel.PriorityColorHex).Distinct().Count());
    }

    /// <summary>T07 / D07 (row 2451): the Priority dropdown is the same descriptor, not its own copy.
    /// Its items are PriorityPalette.Choices in SelectedIndex order (0 = none, then P1-P5), the labels
    /// are the rows' and the report's, and the window's XAML carries no hardcoded P1-P5 item.</summary>
    [Fact]
    public void PriorityDropdown_IsThePalette_NotAHardcodedCopy()
    {
        var choices = Kor.Operations.App.PMTools.PriorityPalette.Choices;
        Assert.Equal(Enumerable.Range(0, 6), choices.Select(c => c.Value));
        for (var p = 1; p <= 5; p++)
        {
            Assert.Equal(PmToolsViewModel.PriorityColorHex(p), choices[p].AccentHex);
            Assert.Equal("P" + p, choices[p].Label);
            Assert.Equal(choices[p].Label, new Kor.Operations.App.PMTools.WorkloadMeetingProjectRow { Priority = p }.PriorityLabel);
        }
        Assert.Equal("", new Kor.Operations.App.PMTools.WorkloadMeetingProjectRow { Priority = 0 }.PriorityLabel);

        var xaml = System.IO.File.ReadAllText(System.IO.Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(),
            "Kor.Operations.App", "PMTools", "WorkloadMeetingWindow.xaml"));
        Assert.Contains("ItemsSource=\"{x:Static pmt:PriorityPalette.Choices}\"", xaml);
        for (var p = 1; p <= 5; p++)
            Assert.DoesNotContain($"Text=\"P{p}\"", xaml);

        // The binding resolves at run time too (x:Static reflects on a public static member).
        UiThread.Run(_ =>
        {
            var combo = (System.Windows.Controls.ComboBox)System.Windows.Markup.XamlReader.Parse(
                "<ComboBox xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
                "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
                "xmlns:pmt=\"clr-namespace:Kor.Operations.App.PMTools;assembly=Kor.Operations.App\" " +
                "ItemsSource=\"{x:Static pmt:PriorityPalette.Choices}\" SelectedIndex=\"1\"/>");
            Assert.Equal(6, combo.Items.Count);
            Assert.Equal("P1", ((Kor.Operations.App.PMTools.PriorityStyle)combo.SelectedItem).Label);
            return System.Threading.Tasks.Task.CompletedTask;
        });
    }
}
