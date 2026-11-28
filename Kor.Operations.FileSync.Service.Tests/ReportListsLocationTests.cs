#nullable enable
using System.Collections.Generic;
using Kor.Operations.Core;
using Kor.Operations.FileSync.Service.Jobs.MoveReportsToEor;
using Kor.Operations.FileSync.Service.Jobs.MoveReportsToToSend;
using Xunit;

namespace Kor.Operations.FileSync.Service.Tests;

/// <summary>
/// Review D12 (27 Nov 2026): the reports-list folder the writer uses and the folder PM Tools → Inspections reads
/// come from one contract, <see cref="ReportListsLocation"/>.
/// Covers: both report-move jobs default to it, the MoveReportsToEor knob the app reads is the one the writer
/// reads, and the job name the app looks the knob up under is the writer's. Does NOT cover: the app's knob read
/// against a live FileSync.JobKnobs table. A same-class fault it would NOT catch: someone setting the knob on
/// MoveReportsToToSend only, which moves the ToSend lists but not the ones Inspections counts.
/// </summary>
public sealed class ReportListsLocationTests
{
    [Fact]
    public void Both_report_moves_default_to_the_one_shared_folder()
    {
        var none = new Dictionary<string, string?>();
        Assert.Equal(ReportListsLocation.DefaultFolder, MoveReportsToEorOptions.FromKnobs(none).AuditLogDir);
        Assert.Equal(ReportListsLocation.DefaultFolder, MoveReportsToToSendOptions.FromKnobs(none).AuditLogDir);
    }

    [Fact]
    public void The_knob_the_app_reads_is_the_knob_the_writer_reads()
    {
        var knobs = new Dictionary<string, string?> { [ReportListsLocation.KnobName] = @"\\server\elsewhere" };
        var writer = MoveReportsToEorOptions.FromKnobs(knobs).AuditLogDir;
        Assert.Equal(@"\\server\elsewhere", writer);
        Assert.Equal(writer, ReportListsLocation.Resolve(knobs[ReportListsLocation.KnobName]));
        Assert.Equal(ReportListsLocation.DefaultFolder, ReportListsLocation.Resolve("  "));
        Assert.Equal(MoveReportsToEorRunner.Name, ReportListsLocation.WriterJobName);
    }
}
