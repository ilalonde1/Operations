#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ClosedXML.Excel;
using Kor.Operations.App.PMTools;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// D08 / D11 (row 2451): the PM Tools workbooks, read back by opening them (ClosedXML), not by reading
/// the writer. The export's row writers were folded into shared ones; these pin what the three
/// workbooks hold - every used cell's value, number format, font colour, bold and fill - against a
/// dump taken from the writers BEFORE the change (WORKBOOKS_BEFORE_D11, built from 71225036).
/// Also the P0 rule in the meeting export (T06/C07): a Priority 0 job keeps its note but gets no
/// priority cell.
/// Covers: ExportUtilization (engineering and drafting), ExportPmGroups, ExportMeeting.
/// Does NOT cover: column widths or the autofilter (AdjustToContents depends on the machine's fonts),
/// or opening the file after save (ShellOpen). A same-class fault it would miss: a column the fixture
/// rows leave at zero or blank, where two writers could differ without showing.
/// </summary>
public sealed class PmToolsExportTests
{
    private static FinancialsProjectRow Project(string wbs1, string pm, double fee, double billed, double engBudget, double engHrs,
                                                double draftBudget, double draftHrs) => new()
    {
        Wbs1 = wbs1, Name = "Name " + wbs1, Pm = pm, DraftingManager = "DM " + pm, Phase = "CD", ConstructionType = "Concrete",
        ProjectCategory = "Res", DraftingType = "RV", Fee = fee, FeeBilled = billed, EngBudget = engBudget, EngHrs = engHrs,
        DraftBudget = draftBudget, DraftHrs = draftHrs, InspHrs = 3, FeePerHours = 150, BilledPerHours = 90,
    };

    private static readonly FinancialsProjectRow[] Projects =
    {
        Project("31251-01", "Conor", 100_000, 97_000, 100, 120, 50, 20),   // over: red / at risk
        Project("31184-01", "Conor", 50_000, 44_000, 100, 86, 50, 26),     // amber / green
        Project("31206-01", "Rory", 20_000, 5_000, 0, 10, 0, 0),           // grey, no budget
    };

    internal static string Dump(string path)
    {
        using var wb = new XLWorkbook(path);
        var sb = new StringBuilder();
        foreach (var ws in wb.Worksheets)
        {
            sb.AppendLine("## " + ws.Name);
            foreach (var c in ws.CellsUsed(XLCellsUsedOptions.All).OrderBy(c => c.Address.RowNumber).ThenBy(c => c.Address.ColumnNumber))
                sb.AppendLine($"{c.Address} [{c.Value}] fmt={c.Style.NumberFormat.Format} font={c.Style.Font.FontColor} b={c.Style.Font.Bold} i={c.Style.Font.Italic} fill={c.Style.Fill.BackgroundColor} merged={c.IsMerged()}");
        }
        return sb.ToString();
    }

    internal static Dictionary<string, string> BuildAll(string dir)
    {
        var rows = Projects.Select(p => PmProjectRow.FromProject(p, 1.36)).ToList();
        rows[0].MeetingPriority = 1;
        var groups = rows.GroupBy(r => r.Pm).Select(g => new PmGroupViewModel(g.Key, g)).ToList();
        var priority = new Dictionary<string, WorkloadMeetingProjectRow>(StringComparer.OrdinalIgnoreCase)
        {
            ["31251-01"] = new() { Wbs1 = "31251-01", Priority = 1, Notes = "P1 note" },
            ["31184-01"] = new() { Wbs1 = "31184-01", Priority = 0, Notes = "a P0 note" },
        };
        var paths = new Dictionary<string, string>
        {
            ["eng"] = Path.Combine(dir, "eng.xlsx"), ["draft"] = Path.Combine(dir, "draft.xlsx"),
            ["groups"] = Path.Combine(dir, "groups.xlsx"), ["meeting"] = Path.Combine(dir, "meeting.xlsx"),
        };
        PmToolsExportService.ExportUtilization(paths["eng"], "Engineering", true, Projects.Select(UtilizationRow.FromProject).ToList(), null);
        PmToolsExportService.ExportUtilization(paths["draft"], "Drafting", false, null, Projects.Select(DraftUtilizationRow.FromProject).ToList());
        PmToolsExportService.ExportPmGroups(paths["groups"], groups);
        PmToolsExportService.ExportMeeting(paths["meeting"], "Nov 30, 2026", groups, priority, "overall");
        // The title row carries today's date; take it out of the comparison.
        return paths.ToDictionary(kv => kv.Key, kv => string.Join("\n", Dump(kv.Value).Split('\n').Where(l => !l.StartsWith("A1 "))));
    }

    [Fact]
    public void Workbooks_HoldWhatTheyHeldBeforeTheSharedWriters()
    {
        var dir = Directory.CreateTempSubdirectory("pmtools-export-").FullName;
        try
        {
            var now = BuildAll(dir);
            var before = Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", "Kor.Transmittals.App.Tests",
                "PMTools", "Fixtures", "WORKBOOKS_BEFORE_D11");
            foreach (var (name, dump) in now)
                Assert.Equal(File.ReadAllText(Path.Combine(before, name + ".txt")).Replace("\r\n", "\n"), dump.Replace("\r\n", "\n"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void MeetingExport_AP0JobKeepsItsNote_ButHasNoPriorityCell()
    {
        var dir = Directory.CreateTempSubdirectory("pmtools-export-").FullName;
        try
        {
            BuildAll(dir);
            using var wb = new XLWorkbook(Path.Combine(dir, "meeting.xlsx"));
            var ws = wb.Worksheet(1);
            var p0 = ws.CellsUsed().Single(c => c.GetString() == "31184-01").Address.RowNumber;
            var p1 = ws.CellsUsed().Single(c => c.GetString() == "31251-01").Address.RowNumber;
            Assert.Equal("", ws.Cell(p0, 1).GetString());
            Assert.Equal("a P0 note", ws.Cell(p0, 18).GetString());
            Assert.Equal("P1", ws.Cell(p1, 1).GetString());
            Assert.Equal(XLColor.FromHtml(PmToolsViewModel.PriorityColorHex(1)!), ws.Cell(p1, 1).Style.Fill.BackgroundColor);
        }
        finally { Directory.Delete(dir, true); }
    }
}
