#nullable enable
using System;
using System.Linq;
using Kor.Operations.App.PMTools;
using Kor.Operations.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Row 8516 (Jim 29 Nov): the drafting manager beside the PM in the "Due in the next N weeks" list.
///
/// Covers: the meeting VM's one top-list row builder (RefreshPriorityProjects) carries the drafting
/// manager from the window's lookup onto the row both lists show, keeps it when the builder runs again
/// with no lookup (as it does after a priority save), and leaves it empty when the lookup has none.
/// Does NOT cover: the XAML column that shows it, nor the window's lookup itself (the grid rows by
/// WBS1). A same-class fault it would miss: the column bound to the wrong property, because no screen
/// is rendered here.
/// </summary>
public sealed class WorkloadMeetingTopListNamesTests
{
    private static WorkloadMeetingPanelViewModel Panel()
    {
        var store = new Mock<IWorkloadMeetingStore>();
        var vm = new WorkloadMeetingPanelViewModel(store.Object, "jim@example.test", NullLogger<WorkloadMeetingPanelViewModel>.Instance);
        var meeting = new WorkloadMeeting { Id = Guid.NewGuid(), MeetingDate = new DateTime(2026, 11, 30) };
        vm.Meetings.Add(meeting);
        vm.SelectedMeeting = meeting;
        vm.CurrentProjects.Add(new WorkloadMeetingProject { MeetingId = meeting.Id, Wbs1 = "31251-01", Priority = 1 });
        vm.CurrentProjects.Add(new WorkloadMeetingProject { MeetingId = meeting.Id, Wbs1 = "31184-01", Priority = 2 });
        return vm;
    }

    [Fact]
    public void TheTopListRow_CarriesTheDraftingManager_BesideThePm()
    {
        var vm = Panel();
        try
        {
            vm.RefreshPriorityProjects(wbs1 => wbs1 == "31251-01"
                ? ("9839 138 St Surrey", "Conor Murtagh", "Serban Acosti")
                : ("7788 Cambie St Vancouver", "Jason Stuart", null));

            var withDm = Assert.Single(vm.PriorityProjects, r => r.Wbs1 == "31251-01");
            Assert.Equal("Conor Murtagh", withDm.PmName);
            Assert.Equal("Serban Acosti", withDm.DraftingManagerName);
            var shown = Assert.Single(vm.NoDeadlineProjects, r => r.Wbs1 == "31251-01");   // no deadlines loaded here
            Assert.Equal("Serban Acosti", shown.DraftingManagerName);

            var withoutDm = Assert.Single(vm.PriorityProjects, r => r.Wbs1 == "31184-01");
            Assert.Equal("", withoutDm.DraftingManagerName);
        }
        finally { vm.Dispose(); }
    }

    [Fact]
    public void ARebuildWithNoLookup_KeepsTheDraftingManager()
    {
        var vm = Panel();
        try
        {
            vm.RefreshPriorityProjects(_ => ("A job", "Conor Murtagh", "Serban Acosti"));
            vm.RefreshPriorityProjects();   // what the VM does itself after a save

            Assert.All(vm.PriorityProjects, r => Assert.Equal("Serban Acosti", r.DraftingManagerName));
            Assert.All(vm.PriorityProjects, r => Assert.Equal("Conor Murtagh", r.PmName));
        }
        finally { vm.Dispose(); }
    }
}
