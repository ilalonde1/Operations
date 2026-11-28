#nullable enable
using System;
using System.Linq;
using System.Threading;
using Kor.Operations.App.PMTools;
using Kor.Operations.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Row 2440 (Jim 27 Nov 45:22): a meeting note on a job with no priority.
///
/// Covers: the meeting VM's grid-notes path for a job that has no meeting row, on both schemas the
/// app must run against - with migration 013's 0-5 CHECK the job joins the meeting's rows at
/// Priority 0 (and stays out of the P1-P5 top list and chips); on the old 1-5 CHECK the note is
/// refused with the message and nothing is added. Also that a blank note on such a job adds nothing.
/// Does NOT cover: the SQL itself (the MERGE that inserts the P0 row, the clear that keeps it, the
/// carry-forward filter) - no database is reachable from this run (no LocalDB by office rule, no
/// writes to the live KorTransmittals); nor the window's dialog suppression. A same-class fault it
/// would miss: a MERGE that inserts the row at Priority 1, because the store is mocked here.
/// </summary>
public sealed class WorkloadMeetingNotesWithoutPriorityTests
{
    private static (WorkloadMeetingPanelViewModel Vm, Guid MeetingId) Panel(bool allowsNotesWithoutPriority)
    {
        var store = new Mock<IWorkloadMeetingStore>();
        store.SetupGet(s => s.AllowsNotesWithoutPriority).Returns(allowsNotesWithoutPriority);
        var vm = new WorkloadMeetingPanelViewModel(store.Object, "jim@example.test", NullLogger<WorkloadMeetingPanelViewModel>.Instance);
        var meeting = new WorkloadMeeting { Id = Guid.NewGuid(), MeetingDate = new DateTime(2026, 11, 30) };
        vm.Meetings.Add(meeting);
        vm.SelectedMeeting = meeting;   // the latest meeting, so it is editable
        vm.CurrentProjects.Add(new WorkloadMeetingProject { MeetingId = meeting.Id, Wbs1 = "31251-01", Priority = 1 });
        return (vm, meeting.Id);
    }

    [Fact]
    public void WithMigration013_ANoteOnAnUnprioritisedJob_JoinsTheMeetingAtP0()
    {
        var (vm, meetingId) = Panel(allowsNotesWithoutPriority: true);
        try
        {
            vm.QueueProjectNotesSaveFromUi("31184-01", "check the transfer slab with Jim");

            var added = Assert.Single(vm.CurrentProjects, p => p.Wbs1 == "31184-01");
            Assert.Equal(0, added.Priority);
            Assert.Equal(meetingId, added.MeetingId);
            Assert.Equal("check the transfer slab with Jim", added.Notes);
            Assert.Null(vm.MeetingError);
            Assert.DoesNotContain(vm.PriorityChips, c => c.Priority == 0);   // chips stay P1-P5
        }
        finally { vm.Dispose(); }
    }

    [Fact]
    public void WithMigration013_ABlankNoteOnAnUnprioritisedJob_AddsNothing()
    {
        var (vm, _) = Panel(allowsNotesWithoutPriority: true);
        try
        {
            vm.QueueProjectNotesSaveFromUi("31184-01", "   ");
            Assert.DoesNotContain(vm.CurrentProjects, p => p.Wbs1 == "31184-01");
        }
        finally { vm.Dispose(); }
    }

    [Fact]
    public void OnTheOld1To5Check_ANoteOnAnUnprioritisedJob_IsRefusedWithTheMessage()
    {
        var (vm, _) = Panel(allowsNotesWithoutPriority: false);
        try
        {
            vm.QueueProjectNotesSaveFromUi("31184-01", "check the transfer slab with Jim");

            Assert.DoesNotContain(vm.CurrentProjects, p => p.Wbs1 == "31184-01");
            Assert.Equal(WorkloadMeetingPanelViewModel.NotesNeedPriorityMessage, vm.MeetingError);
            Assert.Contains("migration 013", vm.MeetingError);
        }
        finally { vm.Dispose(); }
    }
}
