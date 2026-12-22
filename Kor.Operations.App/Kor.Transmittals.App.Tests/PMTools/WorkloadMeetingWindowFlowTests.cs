#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ClosedXML.Excel;
using Kor.Operations.App.PMTools;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Row 8528: the Workload Meeting window's export and reload decisions (WorkloadMeetingWindowFlow), which the
/// code-behind now only wires to its dialogs, MessageBox and dispatcher. The window itself is not built here: its
/// constructor needs AppServices (AppAiContextBuilder, AppAiService).
/// Covers: the filter warning before a meeting export (which filters, and none means no question); the default
/// file name and date label; the meeting rows by job (case, first wins); export-then-open order (opened only
/// after the workbook was written, through the real ExportMeeting; a failed write opens nothing and reports);
/// a saved workbook that will not open says where it is; the scroll offset is read BEFORE the reload and put
/// back only by a reload that completed.
/// Does NOT cover: the SaveFileDialog and MessageBox themselves, that ShellOpen really starts Excel, or that
/// the restore queued at DispatcherPriority.Loaded lands after the rebuilt groups have laid out (that needs the
/// real window's layout). A same-class fault it would miss: the window passing the wrong ScrollViewer, or a
/// filter the toolbar adds that the window does not pass to ActiveExportFilters.
/// </summary>
public sealed class WorkloadMeetingWindowFlowTests
{
    [Fact]
    public void NoFilterOn_ExportsWithoutAsking()
    {
        var active = WorkloadMeetingWindowFlow.ActiveExportFilters(false, "All", "all", false, "  ");
        Assert.Empty(active);
        Assert.Null(WorkloadMeetingWindowFlow.ExportFilterWarning(active));
        Assert.Empty(WorkloadMeetingWindowFlow.ActiveExportFilters(false, null, null, false, null));
    }

    [Fact]
    public void EveryFilterOn_IsListedInTheQuestion_InToolbarOrder()
    {
        var active = WorkloadMeetingWindowFlow.ActiveExportFilters(true, "CD", "Concrete", true, "Tower");
        Assert.Equal(new[]
        {
            "Scope: Watchlist only (default)", "Phase: CD", "Construction Type: Concrete", "My Projects Only", "Search: \"Tower\"",
        }, active);
        var warning = WorkloadMeetingWindowFlow.ExportFilterWarning(active);
        Assert.Equal("The export will only include projects matching your current filters:\n\n  Scope: Watchlist only (default)\n  Phase: CD\n"
                   + "  Construction Type: Concrete\n  My Projects Only\n  Search: \"Tower\"\n\nContinue?", warning);
    }

    [Fact]
    public void FileNameAndDateLabel_ComeFromTheMeetingDate()
    {
        var date = new DateTime(2026, 11, 30);
        Assert.Equal("WorkloadMeeting_20261130.xlsx", WorkloadMeetingWindowFlow.MeetingExportFileName(date));
        Assert.Equal(date.ToString("MMM d, yyyy"), WorkloadMeetingWindowFlow.MeetingDateLabel(date));
    }

    [Fact]
    public void PriorityByWbs1_IgnoresCase_AndTheFirstRowWins()
    {
        var byWbs1 = WorkloadMeetingWindowFlow.PriorityByWbs1(new[]
        {
            new WorkloadMeetingProjectRow { Wbs1 = "31251-01", Priority = 1, Notes = "first" },
            new WorkloadMeetingProjectRow { Wbs1 = "31251-01".ToUpperInvariant(), Priority = 3, Notes = "second" },
            new WorkloadMeetingProjectRow { Wbs1 = "31184-01", Priority = 0, Notes = "a P0 note" },
        });
        Assert.Equal(2, byWbs1.Count);
        Assert.Equal("first", byWbs1["31251-01"].Notes);
        Assert.Equal(0, byWbs1["31184-01"].Priority);
    }

    [Fact]
    public async Task ExportThenOpen_OpensTheWrittenMeetingWorkbook_OnlyAfterItIsWritten()
    {
        var dir = Directory.CreateTempSubdirectory("pmtools-meeting-open-").FullName;
        try
        {
            var path = Path.Combine(dir, WorkloadMeetingWindowFlow.MeetingExportFileName(new DateTime(2026, 11, 30)));
            var priority = WorkloadMeetingWindowFlow.PriorityByWbs1(new[] { new WorkloadMeetingProjectRow { Wbs1 = "31251-01", Priority = 1, Notes = "P1 note" } });
            var opened = new List<string>();
            Exception? failed = null;

            await WorkloadMeetingWindowFlow.ExportThenOpenAsync(
                () => Task.Run(() => PmToolsExportService.ExportMeeting(path, "Nov 30, 2026", new List<PmGroupViewModel>(), priority, "overall", "All active jobs: 1.")),
                () => { Assert.True(File.Exists(path), "opened before the workbook was written"); opened.Add(path); },
                ex => failed = ex);

            Assert.Null(failed);
            Assert.Equal(new[] { path }, opened);
            using var wb = new XLWorkbook(path);   // what was opened is a workbook, read back
            Assert.NotEmpty(wb.Worksheets);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task ExportThenOpen_AFailedWriteReports_AndOpensNothing()
    {
        var opened = 0;
        Exception? failed = null;
        await WorkloadMeetingWindowFlow.ExportThenOpenAsync(
            () => Task.Run(() => throw new IOException("the file is open in Excel")),
            () => opened++,
            ex => failed = ex);
        Assert.Equal(0, opened);
        Assert.Equal("the file is open in Excel", Assert.IsType<IOException>(failed).Message);
    }

    [Fact]
    public void OpenSavedWorkbook_SaysNothingWhenItOpens_AndWhereItIsWhenItDoesNot()
    {
        var opened = new List<string>();
        Assert.Null(WorkloadMeetingWindowFlow.OpenSavedWorkbook(@"C:\exports\m.xlsx", opened.Add));
        Assert.Equal(new[] { @"C:\exports\m.xlsx" }, opened);

        var message = WorkloadMeetingWindowFlow.OpenSavedWorkbook(@"C:\exports\m.xlsx",
            _ => throw new System.ComponentModel.Win32Exception("No application is associated with the specified file"));
        Assert.Equal("Saved to:\nC:\\exports\\m.xlsx\n\nIt could not be opened:\nNo application is associated with the specified file", message);
    }

    [Fact]
    public async Task Reload_PutsBackTheOffsetReadBeforeIt_OnlyWhenItCompleted()
    {
        double offset = 420;
        var restored = new List<double>();

        // The rebuild resets the scroll to the top; the offset put back is the one from before.
        Assert.True(await WorkloadMeetingWindowFlow.ReloadKeepingScrollAsync(() => offset,
            () => { offset = 0; return Task.FromResult(true); }, restored.Add));
        Assert.Equal(new[] { 420d }, restored);

        // Superseded by a newer reload: that one restores, this one leaves the scroll alone.
        offset = 300;
        Assert.False(await WorkloadMeetingWindowFlow.ReloadKeepingScrollAsync(() => offset,
            () => { offset = 0; return Task.FromResult(false); }, restored.Add));
        Assert.Equal(new[] { 420d }, restored);
    }
}
