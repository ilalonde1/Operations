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
/// dump taken from the writers BEFORE the change (WORKBOOKS_BEFORE_D11, built from 71225036). Changed since, on purpose
/// (row 10464): % Billed in eng.txt and draft.txt is the all-in share the screens show (it held the unset posted share, 0%). And (third
/// review, 3-13a) every percent cell is the share as a number under the format 0%, and a share of nothing a plain dash. A group with jobs on Watch says how many (3-31d; it said Healthy).
/// Also the P0 rule in the meeting export (T06/C07): a Priority 0 job keeps its note but gets no
/// priority cell.
/// Covers: ExportUtilization (engineering and drafting), ExportPmGroups, ExportMeeting.
/// Does NOT cover: column widths or the autofilter (AdjustToContents depends on the machine's fonts),
/// or opening the file after save (ShellOpen). A same-class fault it would miss: a column the fixture
/// rows leave at zero or blank, where two writers could differ without showing.
/// </summary>
public sealed class PmToolsExportTests
{
    /// <summary>Round 1, 27: the line under the title. It is not in the dumps taken before it existed (row 2 is left out of the
    /// comparison); EveryWorkbook_SaysItsScopeAndItsCurrency reads it.</summary>
    private const string Basis = "Deltek hot list only: 3 jobs, not every active job. Amounts in CAD; US jobs converted at 1.36 CAD per USD.";
    private static readonly System.Text.RegularExpressions.Regex BasisRow = new("^[A-N]2 ");

    private static FinancialsProjectRow Project(string wbs1, string pm, double fee, double billed, double engBudget, double engHrs,
                                                double draftBudget, double draftHrs) => new()
    {
        Wbs1 = wbs1, Name = "Name " + wbs1, Pm = pm, DraftingManager = "DM " + pm, Phase = "CD", ConstructionType = "Concrete",
        ProjectCategory = "Res", DraftingType = "RV", Fee = fee, FeeBilled = billed, EngBudget = engBudget, EngHrs = engHrs,
        DraftBudget = draftBudget, DraftHrs = draftHrs, InspHrs = 3, FeePerHours = 150, BilledPerHours = 90, BilledPerHoursWithUnposted = 90,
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
        PmToolsExportService.ExportUtilization(paths["eng"], "Engineering", true, Projects.Select(UtilizationRow.FromProject).ToList(), null, 1.36, Basis);
        PmToolsExportService.ExportUtilization(paths["draft"], "Drafting", false, null, Projects.Select(DraftUtilizationRow.FromProject).ToList(), 1.36, Basis);
        PmToolsExportService.ExportPmGroups(paths["groups"], groups, Basis);
        PmToolsExportService.ExportMeeting(paths["meeting"], "Nov 30, 2026", groups, priority, "overall", Basis);
        // The title row carries today's date; take it out of the comparison.
        return paths.ToDictionary(kv => kv.Key, kv => string.Join("\n", Dump(kv.Value).Split('\n').Where(l => !l.StartsWith("A1 ") && !BasisRow.IsMatch(l))));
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

    /// <summary>Ian 21 Dec (#157877): the export shows what the screens show, unposted invoices included, in all four
    /// workbooks. COVERS the % Billed and Billed/Hrs cells of one job; NOT the italic/amber marking the screens add.</summary>
    [Theory]
    [InlineData("eng")]
    [InlineData("draft")]
    [InlineData("groups")]
    [InlineData("meeting")]
    public void PercentBilledAndBilledPerHour_IncludeUnpostedInvoices_LikeTheScreens(string workbook)
    {
        var job = Project("31300-01", "Conor", 100_000, 40_000, 100, 60, 50, 20);
        job.UnpostedFeeBilled = 20_000;
        job.PercentBilled = 0.4;
        job.BilledPerHours = 400;
        job.BilledPerHoursWithUnposted = 600;
        var path = Path.Combine(Path.GetTempPath(), $"pmtools-unposted-{Guid.NewGuid():N}.xlsx");
        try
        {
            var groups = new[] { new PmGroupViewModel("Conor", new[] { PmProjectRow.FromProject(job, 1.36) }) };
            switch (workbook)
            {
                case "eng": PmToolsExportService.ExportUtilization(path, "Engineering", true, new[] { UtilizationRow.FromProject(job) }, null, 1.36, Basis); break;
                case "draft": PmToolsExportService.ExportUtilization(path, "Drafting", false, null, new[] { DraftUtilizationRow.FromProject(job) }, 1.36, Basis); break;
                case "groups": PmToolsExportService.ExportPmGroups(path, groups, Basis); break;
                default: PmToolsExportService.ExportMeeting(path, "Dec 21, 2026", groups, new Dictionary<string, WorkloadMeetingProjectRow>(), null, Basis); break;
            }
            using var wb = new XLWorkbook(path);
            var ws = wb.Worksheet(1);
            var row = ws.CellsUsed().Single(c => c.GetString() == "31300-01").Address.RowNumber;
            int Col(string header) => ws.Row(3).CellsUsed().Single(c => c.GetString() == header).Address.ColumnNumber;
            Assert.Equal(0.6, ws.Cell(row, Col("% Billed")).GetDouble(), 6);   // a number since the third review, 3-13a
            Assert.Equal(600, ws.Cell(row, Col("Billed/Hrs (CAD)")).GetDouble(), 6);
        }
        finally { File.Delete(path); }
    }

    /// <summary>A USA job's fee and its two per-hour figures are in one currency on the PM Tools row (it feeds the screen
    /// and the PM-group and meeting workbooks).</summary>
    [Fact]
    public void AUsaJobsPerHourFigures_AreInCad_LikeItsFee()
    {
        var job = Project("90001-01", "Conor", 100_000, 40_000, 100, 60, 50, 20);
        job.Org = "USA";
        var row = PmProjectRow.FromProject(job, 1.36);
        Assert.Equal(136_000, row.Fee, 6);
        Assert.Equal(150 * 1.36, row.FeePerHours, 6);
        Assert.Equal(90 * 1.36, row.BilledPerHours, 6);
        Assert.Equal(90 * 1.36, row.BilledPerHoursWithUnposted, 6);
    }

    /// <summary>Row 10464: the capacity export wrote a USA job's dollars in unlabelled USD while the PM-group export wrote
    /// CAD. COVERS the Fee, Fee/Hrs and Billed/Hrs cells of both disciplines against the PM-group sheet; NOT the rate itself.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheCapacityExport_WritesAUsaJobInCad_LikeThePmGroupExport(bool engineering)
    {
        var job = Project("90001-01", "Conor", 100_000, 40_000, 100, 60, 50, 20);
        job.Org = "USA";
        var dir = Directory.CreateTempSubdirectory("pmtools-export-").FullName;
        try
        {
            var (capacity, groups) = (Path.Combine(dir, "capacity.xlsx"), Path.Combine(dir, "groups.xlsx"));
            if (engineering) PmToolsExportService.ExportUtilization(capacity, "Engineering", true, new[] { UtilizationRow.FromProject(job) }, null, 1.36, Basis);
            else PmToolsExportService.ExportUtilization(capacity, "Drafting", false, null, new[] { DraftUtilizationRow.FromProject(job) }, 1.36, Basis);
            PmToolsExportService.ExportPmGroups(groups, new[] { new PmGroupViewModel("Conor", new[] { PmProjectRow.FromProject(job, 1.36) }) }, Basis);

            double Cell(string path, string header)
            {
                using var wb = new XLWorkbook(path);
                var ws = wb.Worksheet(1);
                var row = ws.CellsUsed().Single(c => c.GetString() == "90001-01").Address.RowNumber;
                return ws.Cell(row, ws.Row(3).CellsUsed().Single(c => c.GetString() == header).Address.ColumnNumber).GetDouble();
            }
            Assert.Equal(136_000, Cell(capacity, "Fee (CAD)"), 6);
            foreach (var header in new[] { "Fee (CAD)", "Fee/Hrs (CAD)", "Billed/Hrs (CAD)" })
                Assert.Equal(Cell(groups, header), Cell(capacity, header), 6);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("Target Rate", 0, "target")]
    [InlineData("Formula", 0, "fewer than 3")]
    [InlineData("Peers (4)", 4, "median of 4")]
    public void TheBudgetTooltip_NamesTheMethodThatBuiltTheBudget(string source, int peers, string says)
    {
        var job = Project("31301-01", "Conor", 100_000, 40_000, 100, 60, 50, 20);
        job.BudgetSource = source;
        job.BudgetPeerCount = peers;
        var tip = PmProjectRow.FromProject(job, 1.36).BudgetTooltip;
        Assert.Contains(says, tip, StringComparison.Ordinal);
        Assert.Equal(source == "Formula", tip.Contains("fewer than 3", StringComparison.Ordinal));
    }
}
