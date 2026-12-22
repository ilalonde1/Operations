#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using Kor.Operations.StandardDetails;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Row 9677 data cleanup (Ian 21 Dec, record #158138 "do whatever cleans this up"; the Standard Details lead's OK 21 Dec 20:3x):
/// position-only moves of 20 boxes on 8 office standard sheets (21 field changes), each clearing a PRINTED collision seen on the 18 Dec publish's sheet PDFs
/// (a NORTH arrow over notes or a schedule, a title over a column line, a note under the frame border). It drives the composer's
/// own office save path without the window: the set's stored placements as loaded (KorStandardsReadRepository.LoadProjectSetContentAsync),
/// every field kept but the one moved, the composer's office check (CustomPdfSheetComposer.CheckProjectLayout office: true, a moved
/// box checked against the shell's edges, the others kept as stored), then KorStandardsPromoterRepository.SaveSetAndSheetAsync
/// (detail.SaveProjectSheet with the sheet's row version, as Update in set sends it). It WRITES KorStandards and never runs in a
/// normal run: KOR_SD_9677_MOVES=plan prints what it would do; =apply saves; =check only reads back. Every target's stored Left/Top
/// must equal its recorded OLD value (or already its NEW value) before anything is saved, else nothing is saved.
/// COVERS: =check asserts the 21 changed fields read back at their new value; =apply checks every sheet before the first save and
/// sends every other field of every placement as loaded. It does NOT itself compare the untouched fields and placements after the
/// save: that was a before/after diff of all office placements outside this test (21 Dec 20:3x, 580 of 600 identical, 20 differing
/// only in Left or Top; progress file lanes/2026-12-21/PROGRESS-SD-9677-DATA.md). DOES NOT COVER: the MASTER (moved only by the next publish), the printed result (rendered and looked at
/// separately), the composer window itself. A same-class fault it would NOT catch: a move that clears the stored box but lands the
/// printed content on something that is not a catalogue viewport (the NORTH arrow, a sheet line) - only the render shows that.
/// </summary>
public sealed class OfficeSheetCleanup9677Tests
{
    private readonly ITestOutputHelper _out;
    public OfficeSheetCleanup9677Tests(ITestOutputHelper output) => _out = output;

    private const string Variable = "KOR_SD_9677_MOVES";
    private const string ChangedBy = "row 9677 cleanup (sd-9677-data worker, 21 Dec 2026; Ian #158138)";

    /// <summary>Sheet, detail, the field moved, OLD (stored 21 Dec 20:2x) and NEW, in mm (Left grows right, Top grows down).</summary>
    internal static readonly (string Sheet, string Detail, char Field, decimal Old, decimal New)[] Moves =
    {
        ("D1.09", "KOR-D-01096", 'L', 265.04m, 258.04m),
        ("DL1.06", "KOR-D-01313", 'L', 443.52m, 439.52m),
        ("1EL1.03", "KOR-D-01375", 'T', 518.08m, 513.08m),
        ("DL1.11", "KOR-D-01444", 'L', 649.92m, 641.92m),
        ("DL1.13", "KOR-D-01261", 'L', 496.72m, 482.72m),
        // Its stored top is 0.66 mm above the shell's top edge; the composer checks a MOVED box against the edges (0.5 mm), so the
        // same save must also bring it onto the sheet (Top +0.66 mm), as a user moving it in the composer would have to (21 Dec 20:3x).
        ("DL1.13", "KOR-D-01261", 'T', -0.66m, 0.00m),
        ("DL1.13", "KOR-D-01262", 'L', 487.83m, 473.83m),
        ("DL1.13", "KOR-D-01263", 'L', 487.89m, 473.89m),
        ("DL1.13", "KOR-D-01264", 'L', 487.90m, 473.90m),
        ("1EL1.12", "KOR-D-01261", 'L', 649.17m, 635.17m),
        ("1EL1.12", "KOR-D-01262", 'L', 640.44m, 626.44m),
        ("1EL1.12", "KOR-D-01263", 'L', 640.87m, 626.87m),
        ("1EL1.12", "KOR-D-01264", 'L', 641.13m, 627.13m),
        ("1EL1.12", "KOR-D-01265", 'L', 339.47m, 324.47m),
        ("1EL1.12", "KOR-D-01266", 'L', 339.49m, 324.49m),
        ("DL1.12", "KOR-D-01203", 'T', 0.03m, 22.03m),
        ("DL1.12", "KOR-D-01204", 'T', 101.72m, 123.72m),
        ("DL1.12", "KOR-D-01255", 'T', 229.97m, 251.97m),
        ("DL1.12", "KOR-D-01358", 'T', 327.27m, 349.27m),
        ("DL1.15", "KOR-D-01360", 'T', -1.32m, 16.68m),
        // First moved 131.89 -> 149.89 (20:32, 3e8d124a); its title then sat ~1.3 mm above detail 12's top text, so on the lead's OK
        // (20:4x) set to 147.39 (+15.5 from the original). OLD here is the value the first move left; rollback to 131.89 is in the progress file.
        ("DL1.15", "KOR-D-01381", 'T', 149.89m, 147.39m),
    };

    [Fact]
    public void The_move_list_is_21_field_changes_on_20_boxes_on_8_sheets()
    {
        Assert.Equal(21, Moves.Length);
        Assert.Equal(20, Moves.Select(m => (m.Sheet, m.Detail)).Distinct().Count());
        Assert.Equal(8, Moves.Select(m => m.Sheet).Distinct().Count());
        Assert.Equal(Moves.Length, Moves.Select(m => (m.Sheet, m.Detail, m.Field)).Distinct().Count());
        Assert.All(Moves, m => Assert.Contains(m.Field, new[] { 'L', 'T' }));
        Assert.All(Moves, m => Assert.True(m.Old != m.New && Math.Abs(m.New - m.Old) <= 22m, $"{m.Sheet} {m.Detail}"));
    }

    [GatedFact]
    public async Task Move_the_20_boxes_through_the_office_save()
    {
        var mode = Environment.GetEnvironmentVariable(Variable)!.Trim().ToLowerInvariant();
        if (mode == "render") return;
        Assert.True(mode is "plan" or "apply" or "check", $"{Variable} must be plan, apply, check or render; it is '{mode}'. Nothing saved.");
        var reader = new KorStandardsReadRepository(Conn("KorStandardsDb"));
        var sets = await reader.LoadProjectSetsAsync(ProjectSetAccess.OfficeJobNumber, ProjectSetAccess.OfficeOwner);

        // Read every sheet first; refuse before any save if a target is neither at OLD nor at NEW.
        var work = new List<(ProjectSetRow Set, ProjectSheetRow Sheet, List<ProjectPlacementRow> Rows)>();
        foreach (var sheetNumber in Moves.Select(m => m.Sheet).Distinct())
        {
            var found = new List<(ProjectSetRow, ProjectSheetRow, List<ProjectPlacementRow>)>();
            foreach (var set in sets)
            {
                var content = await reader.LoadProjectSetContentAsync(set.Id);
                foreach (var sh in content.Sheets.Where(s => string.Equals(s.SheetNumber?.Trim(), sheetNumber, StringComparison.OrdinalIgnoreCase)))
                    found.Add((set, sh, content.PlacementsOf(sh.Id).ToList()));
            }

            Assert.True(found.Count == 1, $"{sheetNumber}: {found.Count} office sheets carry this number, expected 1. Nothing saved.");
            work.Add(found[0]);
        }

        var states = new List<string>();
        foreach (var m in Moves)
        {
            var rows = work.Single(w => w.Sheet.SheetNumber!.Trim() == m.Sheet).Rows.Where(r => r.DetailNumber == m.Detail).ToList();
            Assert.True(rows.Count == 1, $"{m.Sheet} {m.Detail}: {rows.Count} placements, expected 1. Nothing saved.");
            var now = (decimal)(m.Field == 'L' ? rows[0].LeftMm : rows[0].TopMm);
            var state = Math.Abs(now - m.Old) <= 0.005m ? "OLD" : Math.Abs(now - m.New) <= 0.005m ? "NEW" : "OTHER";
            _out.WriteLine($"{m.Sheet} {m.Detail} {(m.Field == 'L' ? "Left" : "Top")} stored {now.ToString(CultureInfo.InvariantCulture)} = {state} (old {m.Old}, new {m.New})");
            Assert.True(state != "OTHER", $"{m.Sheet} {m.Detail}: stored {now} is neither the recorded old {m.Old} nor the new {m.New}. Nothing saved.");
            states.Add(state);
        }

        if (mode == "check")
        {
            Assert.All(states, s => Assert.Equal("NEW", s));
            _out.WriteLine($"CHECK: {states.Count(s => s == "NEW")} of {Moves.Length} boxes at the new position.");
            return;
        }

        // Build and check EVERY sheet before the first save (review 6164): a refusal on a later sheet leaves nothing saved.
        var checkedSheets = new List<(ProjectSetRow Set, ProjectSheetRow Sheet, int Rows, List<ProjectPlacementPayload> Payload)>();
        foreach (var (set, sheet, rows) in work)
        {
            var sheetNumber = sheet.SheetNumber!.Trim();
            var moved = new bool[rows.Count];
            var payload = new List<ProjectPlacementPayload>();
            for (var i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                var left = ProjectSetPayload.Mm(r.LeftMm);
                var top = ProjectSetPayload.Mm(r.TopMm);
                foreach (var move in Moves.Where(m => m.Sheet == sheetNumber && m.Detail == r.DetailNumber))
                {
                    if (move.Field == 'L') left = move.New; else top = move.New;
                    moved[i] = true;
                }

                var instructions = r.Instructions?.Trim();
                payload.Add(new ProjectPlacementPayload(r.DetailNumber, left, top, ProjectSetPayload.Mm(r.WidthMm), ProjectSetPayload.Mm(r.HeightMm),
                    string.IsNullOrEmpty(instructions) ? null : instructions, r.OccurrenceId, r.Scale,
                    ProjectSetPayload.Mm(r.LabelOffsetXmm), ProjectSetPayload.Mm(r.LabelOffsetYmm), ProjectSetPayload.Mm(r.LabelLineMm), r.ViewportType));
            }

            // The composer's own office check (SheetComposerWindow, Update in set): a moved box against the shell's edges only.
            CustomPdfSheetComposer.CheckProjectLayout(new CustomSheetSpec(sheet.WidthMm, sheet.HeightMm, sheetNumber, sheet.SheetName, ChangedBy, DateTime.UtcNow,
                    payload.Select(p => new CustomSheetPlacementSpec(p.DetailNumber, null, (double)p.LeftMm, (double)p.TopMm, (double)p.WidthMm, (double)p.HeightMm)).ToList(),
                    ProjectSetAccess.OfficeJobNumber),
                office: true, keptAsStored: i => !moved[i]);
            checkedSheets.Add((set, sheet, rows.Count, payload));
        }

        var promoter = new KorStandardsPromoterRepository(Conn("KorStandardsPromoterDb"));
        foreach (var (set, sheet, rowCount, payload) in checkedSheets)
        {
            var sheetNumber = sheet.SheetNumber!.Trim();
            var toMove = Moves.Count(m => m.Sheet == sheetNumber);
            var already = Moves.Where(m => m.Sheet == sheetNumber).Select(m => states[Array.IndexOf(Moves, m)]).Count(s => s == "NEW");
            _out.WriteLine($"{mode.ToUpperInvariant()} set {set.Id} '{set.Name}' sheet {sheet.Id} {sheetNumber}: {rowCount} placements, {toMove} moved ({already} already at new), check passed");
            if (mode != "apply" || already == toMove) continue;

            var saved = await promoter.SaveSetAndSheetAsync(null, set.Id,
                new ProjectSheetSave(sheet.Id, sheet.SheetName, sheet.SheetNumber, sheet.WidthMm, sheet.HeightMm, payload, sheet.RowVersion), ChangedBy);
            Assert.True(saved.Ok, $"{sheetNumber}: {saved.Message}");
            _out.WriteLine($"SAVED {sheetNumber}: {saved.Message}");
        }
    }

    /// <summary>KOR_SD_9677_MOVES=render (reads only): the 8 sheets from their STORED layout as the composer's Make PDF of a set
    /// draws them (each detail's stored drawing in its box, office frame), one page each, to KOR_SD_9677_OUT\office-8-sheets.pdf.
    /// Shows where the details now print relative to each other and the sheet; NOT the MASTER's own sheet marks (NORTH arrow,
    /// column lines), which only a publish draws.</summary>
    [GatedFact]
    public async Task Render_the_8_sheets_from_the_stored_layout()
    {
        if (Environment.GetEnvironmentVariable(Variable)!.Trim().ToLowerInvariant() != "render") return;
        var outDir = Environment.GetEnvironmentVariable("KOR_SD_9677_OUT");
        Assert.False(string.IsNullOrWhiteSpace(outDir), "set KOR_SD_9677_OUT to the folder the PDF goes to");
        var reader = new KorStandardsReadRepository(Conn("KorStandardsDb"));
        var sets = await reader.LoadProjectSetsAsync(ProjectSetAccess.OfficeJobNumber, ProjectSetAccess.OfficeOwner);
        var specs = new List<CustomSheetSpec>();
        foreach (var sheetNumber in Moves.Select(m => m.Sheet).Distinct())
        {
            foreach (var set in sets)
            {
                var content = await reader.LoadProjectSetContentAsync(set.Id);
                foreach (var sheet in content.Sheets.Where(s => string.Equals(s.SheetNumber?.Trim(), sheetNumber, StringComparison.OrdinalIgnoreCase)))
                {
                    var placements = new List<CustomSheetPlacementSpec>();
                    foreach (var p in content.PlacementsOf(sheet.Id))
                    {
                        var drawing = await reader.LoadProjectDrawingAsync(p.DetailNumber);
                        placements.Add(new CustomSheetPlacementSpec(p.DetailNumber, drawing?.Pdf is { Length: > 0 } pdf ? pdf : null,
                            p.LeftMm, p.TopMm, p.WidthMm, p.HeightMm, drawing?.Title ?? p.Title, p.Instructions,
                            drawing is null ? "No longer an approved catalogue detail - check before drafting" // as SheetComposerWindow's set PDF
                                : SheetComposerWindow.CaptureSource(drawing.CapturedAtUtc), KeptAsSaved: true));
                    }

                    var frame = new ProjectSheetFrame(sheet.WidthMm, sheet.HeightMm, set.IsOffice);
                    specs.Add(new CustomSheetSpec(frame.PaperWidthMm, frame.PaperHeightMm, sheet.SheetNumber ?? string.Empty, sheet.SheetName,
                        ChangedBy, DateTime.UtcNow, placements, set.JobNumber, set.Instructions, CheckLayout: frame.Clamps));
                    _out.WriteLine($"RENDER {sheetNumber} (set {set.Id}): {placements.Count} placements, {placements.Count(x => x.DetailPdf is null)} without a stored drawing");
                }
            }
        }

        Assert.Equal(8, specs.Count);
        var result = CustomPdfSheetComposer.BuildSetWithReport(specs);
        Directory.CreateDirectory(outDir!);
        var path = Path.Combine(outDir!, "office-8-sheets.pdf");
        await File.WriteAllBytesAsync(path, result.Pdf);
        _out.WriteLine($"WROTE {path} ({result.Pdf.Length} bytes); art issues {result.ArtIssues.Count}: {string.Join("; ", result.ArtIssues.Select(a => a.DetailNumber + " " + a.Reason))}");
    }

    private static string Conn(string name) => SourceAppConfig.ConnectionString(name);

    private sealed class GatedFactAttribute : FactAttribute
    {
        public GatedFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
                Skip = $"Reads (plan, check) or WRITES (apply) KorStandards office sets for row 9677; set {Variable} to run.";
        }
    }
}
