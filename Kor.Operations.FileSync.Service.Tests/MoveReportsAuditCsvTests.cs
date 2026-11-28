#nullable enable
using System.IO;
using System.Linq;
using System.Text;
using Kor.Operations.FileSync.Service.Jobs.MoveReportsToEor;
using Xunit;

namespace Kor.Operations.FileSync.Service.Tests;

/// <summary>
/// N4 (row 2451): the month's Move_Reports_Audit_MM-yyyy.csv keeps every run's rows. It has one fixed
/// name per month and was rewritten whole by each run, so a second run in a month erased the first
/// run's rows - files that had already moved and would never be listed again, so PM Tools ->
/// Inspections under-counted the reports issued.
/// Covers: two runs into one file - one header line first (the Inspections reader takes the first
/// record as the header and finds columns by name), both runs' rows after it, one UTF-8 BOM at most.
/// Does NOT cover: the runner's move itself, or the Inspections reader (in the app; this test project
/// cannot reference it). A same-class fault it would miss: two runs writing at the same instant.
/// </summary>
public sealed class MoveReportsAuditCsvTests
{
    private static ReportMoveResult Moved(string file) =>
        new(ReportMoveStatus.Moved, "31251-01 Tower", file, "Jim", "_FIELD REVIEWS TO INITIAL/Jim/" + file, null);

    [Fact]
    public void ASecondRunInTheMonth_AppendsItsRows_UnderTheOneHeader()
    {
        var dir = Directory.CreateTempSubdirectory("move-reports-audit-").FullName;
        try
        {
            var path = Path.Combine(dir, "Move_Reports_Audit_11-2026.csv");
            MoveReportsToEorRunner.WriteAuditCsv(path, new[] { Moved("31251-01 CRM 2026-11-02 Report 01.pdf") }, isShadow: false);
            MoveReportsToEorRunner.WriteAuditCsv(path, new[] { Moved("31251-01 CRM 2026-11-20 Report 02.pdf"), Moved("31251-01 CRM 2026-11-21 Report 03.pdf") }, isShadow: false);

            var lines = File.ReadAllLines(path, Encoding.UTF8);
            Assert.Equal(MoveReportsToEorRunner.AuditCsvHeader, lines[0]);
            Assert.Equal(1, lines.Count(l => l == MoveReportsToEorRunner.AuditCsvHeader));
            Assert.Equal(4, lines.Length);
            Assert.Contains("Report 01.pdf", lines[1]);   // the first run's row survived
            Assert.Contains("Report 03.pdf", lines[3]);

            var bytes = File.ReadAllBytes(path);
            var bom = Encoding.UTF8.GetPreamble();
            var boms = Enumerable.Range(0, bytes.Length - 2).Count(i => bytes[i] == bom[0] && bytes[i + 1] == bom[1] && bytes[i + 2] == bom[2]);
            Assert.True(boms <= 1, $"{boms} UTF-8 preambles in the file");
        }
        finally { Directory.Delete(dir, true); }
    }
}
