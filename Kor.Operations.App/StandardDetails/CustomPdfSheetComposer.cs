#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Kor.Operations.StandardDetails;

internal sealed record CustomSheetPlacementSpec(
    string DetailNumber,
    byte[]? DetailPdf,
    double LeftMm,
    double TopMm,
    double WidthMm,
    double HeightMm,
    string Title = "",
    string Instructions = "",
    string Source = "",
    // Griffin 1.2 (row 10472): a job's copy of an office sheet keeps the master's viewport boxes, and 43 of the 61 live office sheets
    // have boxes that overlap where the sheet is blank (21 Dec). Two placements both still where they were saved (or copied) are not
    // refused for overlapping each other; one moved or added is checked against every other as before. Edges are always checked.
    bool KeptAsSaved = false,
    // Row 10472 (Ian 22 Dec #159021, Griffin 3.3 / 3.4): the detail's number on its JOB sheet (1..N in the list's order; null on an office
    // sheet, which is not numbered) and the title the engineer gave it for this job ("" = the master's Title). The master is never renamed.
    int? SheetDetailNumber = null,
    string JobTitle = "")
{
    /// <summary>The title printed for this detail: the job's own when it has one, else the master's.</summary>
    internal string ShownTitle => JobSheetTitle.Shown(Title, JobTitle);
}

internal sealed record CustomSheetSpec(
    double SheetWidthMm,
    double SheetHeightMm,
    string? SheetNumber,
    string? SheetName,
    string AuthorLabel,
    DateTime GeneratedUtc,
    IReadOnlyList<CustomSheetPlacementSpec> Placements,
    string? ProjectNumber = null,
    string ProjectInstructions = "",
    // false for an OFFICE standard sheet (row 9666): its viewports sit where the published master has them - some overlap,
    // some cross the top edge - and the handoff must print them as they are, not refuse them. Its page is the shell plus
    // the 185 mm panel beside it, so the panel never covers a viewport.
    bool CheckLayout = true,
    TimeZoneInfo? Zone = null)
{
    /// <summary>The generated time as the pages print it (this PC's zone unless a test passes one).</summary>
    internal DateTime GeneratedLocal => StandardDetailsWindow.LocalTime(GeneratedUtc, Zone);
}
/// <summary>One piece of text a detail prints on its sheet page, and the rectangle it takes (points, y down from the page's top): its
/// measured width by its font's full height, ascent to descent - a little more than the ink. Roles: "number" (the KOR number), "note"
/// (the pointer to typed changes), "marker-number", "sheet-number" and "title" (a marker with a circle), "marker" (a marker printed as
/// one plain line), "placeholder" (a placeholder's own words).</summary>
internal sealed record PrintedText(string Role, string Text, XRect Box);

/// <summary>What one detail printed on its sheet page, as the composer laid it out and painted it: its box, the drawing as fitted (or
/// the placeholder's box), the marker's circle when it has one, and every text. The short-box table test reads this.</summary>
internal sealed record DetailLayout(string DetailNumber, XRect Whole, XRect Art, bool Placeholder, XRect? Circle, IReadOnlyList<PrintedText> Texts);

internal static class CustomPdfSheetComposer
{
    private const double PointsPerMillimeter = 72.0 / 25.4;

    /// <summary>What a sheet with no Project # is told, by the save, by Find sets and by Create PDF sheet alike.</summary>
    internal const string ProjectNumberFirst = "Enter the Project # first.";

    internal static byte[] Build(CustomSheetSpec spec)
        => BuildWithReport(spec).Pdf;

    internal static PdfCompositionResult BuildWithReport(CustomSheetSpec spec)
        => BuildSetWithReport(new[] { spec });

    /// <summary>One sheet's PDF and, beside it, what each of its details printed on the sheet page (in the placements' order).</summary>
    internal static (PdfCompositionResult Result, IReadOnlyList<DetailLayout> Layouts) BuildWithLayout(CustomSheetSpec spec)
    {
        var layouts = new List<DetailLayout>();
        return (BuildSet(new[] { spec }, layouts), layouts);
    }

    /// <summary>
    /// ONE PDF of several sheets, in the order given: each sheet page followed by its own instruction pages (row 9666, the
    /// project set's combined handoff). Every sheet is checked before any page is drawn, so a bad sheet refuses the whole set.
    /// Art issues name the sheet they came from when there is more than one sheet.
    /// </summary>
    internal static PdfCompositionResult BuildSetWithReport(IReadOnlyList<CustomSheetSpec> sheets)
        => BuildSet(sheets, null);

    private static PdfCompositionResult BuildSet(IReadOnlyList<CustomSheetSpec> sheets, List<DetailLayout>? layouts)
    {
        if (sheets is null || sheets.Count == 0) throw new ArgumentException("A combined PDF needs at least one sheet.", nameof(sheets));
        foreach (var spec in sheets)
        {
            if (!double.IsFinite(spec.SheetWidthMm) || !double.IsFinite(spec.SheetHeightMm) || spec.SheetWidthMm <= 0 || spec.SheetHeightMm <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sheets), "Sheet dimensions must be positive.");
            }

            // Every sheet an engineer makes names its job (Ian 22 Dec, Griffin 3.1). The one sheet with no Project # is an office standard
            // sheet printed by itself, which carries nothing typed for a drafter: words typed for one are refused here, not left out of the print.
            if (spec.ProjectNumber is null && (!string.IsNullOrWhiteSpace(spec.ProjectInstructions) || spec.Placements.Any(p => !string.IsNullOrWhiteSpace(p.Instructions))))
                throw new InvalidOperationException(ProjectNumberFirst);
            if (spec.ProjectNumber is not null && spec.CheckLayout) ValidateProjectLayout(spec);
        }

        var all = new List<PdfArtIssue>();
        using var document = new PdfDocument();
        foreach (var spec in sheets)
        {
            var issues = AppendSheet(document, spec, layouts);
            var prefix = sheets.Count > 1 ? $"{SheetLabel(spec)}: " : "";
            all.AddRange(issues.Select(i => i with { DetailNumber = prefix + i.DetailNumber }));
        }

        using var ms = new MemoryStream();
        document.Save(ms, closeStream: false);
        return new PdfCompositionResult(ms.ToArray(), all);
    }

    /// <summary>The same layout check the project PDF applies, for callers that must refuse a layout before storing it.
    /// F21 (audit 18 Dec): an OFFICE sheet (<paramref name="office"/>) is checked for one thing only - a detail moved or resized off the
    /// sheet - and never for overlap (office sheets keep their 510 overlapping pairs, ProjectSets.cs row 9666). Its spec's size is the
    /// SHELL's (the title block), not the composer's paper. A placement <paramref name="keptAsStored"/> says is where and as big as it
    /// was saved is not checked: the live office sheets carry reviewed edge cases (one viewport starts 13 mm above the top edge, 7 Dec)
    /// that the composer must keep, not refuse.</summary>
    internal static void CheckProjectLayout(CustomSheetSpec spec, bool office = false, Func<int, bool>? keptAsStored = null)
    {
        if (office) ValidateOfficeLayout(spec, keptAsStored ?? (_ => false));
        else ValidateProjectLayout(spec, keptAsStored);
    }

    /// <summary>How far past the sheet's edge a moved office box may reach: the bridge's own position tolerance (KOR.Drafter
    /// SheetLayout.ToleranceMm, 0.5 mm, read at 01616440). The bridge has no off-sheet rule of its own - Revit places a viewport anywhere
    /// on or off a sheet - so the edge is the title block's, and this is only the rounding the bridge already forgives.</summary>
    internal const double OfficeEdgeToleranceMm = 0.5;

    private static void ValidateOfficeLayout(CustomSheetSpec spec, Func<int, bool> keptAsStored)
    {
        for (var i = 0; i < spec.Placements.Count; i++)
        {
            if (keptAsStored(i)) continue;
            var p = spec.Placements[i];
            var over = new[]
            {
                ("left", -p.LeftMm), ("top", -p.TopMm),
                ("right", p.LeftMm + p.WidthMm - spec.SheetWidthMm), ("bottom", p.TopMm + p.HeightMm - spec.SheetHeightMm),
            }.Where(x => !double.IsFinite(x.Item2) || x.Item2 > OfficeEdgeToleranceMm).ToList();
            if (!double.IsFinite(p.WidthMm) || !double.IsFinite(p.HeightMm) || p.WidthMm <= 0 || p.HeightMm <= 0 || over.Count > 0)
                throw new InvalidOperationException($"{p.DetailNumber} was moved or resized off the sheet"
                    + (over.Count > 0 ? $" (past its {string.Join(" and ", over.Select(x => $"{x.Item1} edge by {x.Item2:0.#} mm"))})" : "")
                    + ". Move it back onto the sheet, then save. A detail left where it was saved is not checked.");
        }
    }

    private static string SheetLabel(CustomSheetSpec spec)
        => string.Join(" ", new[] { spec.SheetNumber?.Trim(), spec.SheetName?.Trim() }.Where(x => !string.IsNullOrWhiteSpace(x)));

    private static List<PdfArtIssue> AppendSheet(PdfDocument document, CustomSheetSpec spec, List<DetailLayout>? layouts)
    {
        var issues = new List<PdfArtIssue>();
        var page = document.AddPage();
        page.Width = XUnit.FromPoint(ToPoints(spec.SheetWidthMm));
        page.Height = XUnit.FromPoint(ToPoints(spec.SheetHeightMm));

        using (var gfx = XGraphics.FromPdfPage(page))
        {
            DrawSheet(gfx, page.Width.Point, page.Height.Point);

            // EVERY drawing first, then every KOR number and marker (ledger row 15, reviews 6428-6432): a job's copy of an office sheet
            // keeps the master's overlapping boxes, and a detail painted whole in its turn put its drawing over an earlier detail's
            // marker or KOR number. After the labels comes the project panel alone, as before.
            var projectHandoff = spec.ProjectNumber is not null;
            var plans = new List<DetailPlan>(spec.Placements.Count);
            foreach (var placement in spec.Placements)
            {
                var whole = new XRect(ToPoints(placement.LeftMm), ToPoints(placement.TopMm), ToPoints(placement.WidthMm), ToPoints(placement.HeightMm));
                plans.Add(DrawDrawing(gfx, placement, whole, issues, spec.SheetNumber, projectHandoff));
            }

            foreach (var plan in plans)
            {
                DrawLabels(gfx, plan);
                layouts?.Add(plan.Layout);
            }

            if (projectHandoff)
                DrawProjectPanel(gfx, spec);
            else
                DrawFooter(gfx, spec, page.Width.Point, page.Height.Point);
        }

        if (PrintsInstructionPages(spec))
            AddProjectInstructions(document, spec, issues);

        return issues;
    }

    private static void DrawSheet(XGraphics gfx, double widthPt, double heightPt)
    {
        var borderPen = new XPen(XColor.FromArgb(130, 75, 84, 94), 0.75);
        gfx.DrawRectangle(borderPen, 0.5, 0.5, Math.Max(0, widthPt - 1), Math.Max(0, heightPt - 1));
    }

    private static void ValidateProjectLayout(CustomSheetSpec spec, Func<int, bool>? keptAsStored = null)
    {
        var kept = keptAsStored ?? (i => spec.Placements[i].KeptAsSaved);
        for (var i = 0; i < spec.Placements.Count; i++)
        {
            var p = spec.Placements[i];
            if (!double.IsFinite(p.LeftMm) || !double.IsFinite(p.TopMm) || !double.IsFinite(p.WidthMm) || !double.IsFinite(p.HeightMm)
                || p.WidthMm <= 0 || p.HeightMm <= 0 || p.LeftMm < -0.000001 || p.TopMm < -0.000001
                || p.LeftMm + p.WidthMm > spec.SheetWidthMm - 185 + 0.000001
                || p.TopMm + p.HeightMm > spec.SheetHeightMm + 0.000001)
                throw new InvalidOperationException($"{p.DetailNumber} extends outside the drawing area. Move or resize it before creating the project PDF.");
            for (var j = 0; j < i; j++)
                if (spec.Placements[j] is var q && !(kept(i) && kept(j))
                    && p.LeftMm < q.LeftMm + q.WidthMm && p.LeftMm + p.WidthMm > q.LeftMm
                    && p.TopMm < q.TopMm + q.HeightMm && p.TopMm + p.HeightMm > q.TopMm)
                    throw new InvalidOperationException($"{p.DetailNumber} overlaps {q.DetailNumber}. Separate the drawings before creating the project PDF.");
        }
    }

    /// <summary>The strip over a detail's drawing in a box with room: its KOR number (the master reference the drafter types into KOR
    /// Details) and, under it, the pointer to typed changes. On a job's sheet only: an office standard sheet printed by itself keeps its viewports whole.</summary>
    internal const double ReferenceStripPt = 30;

    /// <summary>The strip under a numbered detail in a box with room: its marker (number in a circle, title on the line, two lines of it).</summary>
    internal const double MarkerStripPt = 44;

    /// <summary>The least share of a detail's box its drawing keeps (review 6421), down to the box height where the KOR number's line
    /// and a one-line marker (<see cref="LeastLabelsPt"/>) need more than the rest: the KOR number is always printed whole, and no
    /// label is printed on the drawing.</summary>
    internal const double LeastDrawingShare = 0.6;

    // The heights the labels can be squeezed to (points). Each is the text's full font height plus a hair, so no two rectangles meet.
    private const double NumberLinePt = 14;        // the KOR number alone (12 pt bold), a note after it on the same line
    private const double NoteUnderPt = 26;         // the KOR number with the note under it (8 pt, 16 pt down)
    private const double MarkerRadiusPt = 13;      // the marker's circle at full size
    private const double CircleFullPt = 27.7;      // a full-size circle and one title line
    private const double CircleLeastPt = 19.1;     // the circle at 2/3: its number is 6 pt, the least that reads; under this a plain line
    private const double PlainLeastPt = 7.3;       // the marker as one plain line at 6 pt
    private const double LeastTextPt = 6;
    private const double NoteGapPt = 6;

    /// <summary>The least height a job sheet's labels take in a numbered detail's box: the KOR number's line and a one-line marker.</summary>
    internal const double LeastLabelsPt = NumberLinePt + PlainLeastPt;

    /// <summary>The three wordings of the pointer to a detail's typed changes, longest first: the longest that fits by its measured
    /// width is printed; where none fits, none is - the instruction pages carry the changes.</summary>
    internal static readonly IReadOnlyList<string> NoteWordings = new[] { "Project changes: see instructions", "see instructions", "see instr." };

    /// <summary>
    /// How much of a box's height the labels take: <paramref name="Top"/> over the drawing (KOR number, note) and
    /// <paramref name="Bottom"/> under it (marker). In a box with room: 30 and 44 pt. In a shorter one the two together are held to
    /// 0.4 of the box (but never under what the number and a one-line marker need), the number's strip closes to one line, and the
    /// marker gets the rest - unless the detail has typed changes and there is room for the note under the number AND a full-size circle.
    /// </summary>
    private readonly record struct Strips(double Top, double Bottom);

    private static Strips StripsFor(double boxHeight, bool numbered, bool referenced, bool pointed)
    {
        var full = (referenced ? ReferenceStripPt : 0) + (numbered ? MarkerStripPt : 0);
        var least = (referenced ? NumberLinePt : 0) + (numbered ? PlainLeastPt : 0);
        var allowed = Math.Min(full, Math.Max(boxHeight * (1 - LeastDrawingShare), least));
        if (allowed >= full) return new Strips(referenced ? ReferenceStripPt : 0, numbered ? MarkerStripPt : 0);
        if (!numbered) return new Strips(allowed, 0);
        if (!referenced) return new Strips(0, allowed);
        var top = pointed && allowed - NoteUnderPt >= CircleFullPt ? NoteUnderPt : NumberLinePt;
        return new Strips(top, allowed - top);
    }

    /// <summary>Where the drawing itself goes in a placement's box (points): under the KOR number's strip and over the marker's - and in
    /// no less than <see cref="LeastDrawingShare"/> of the box's height while the labels' least fits in the rest. No label is printed
    /// inside this rectangle. Internal so a test holds the drawing, the number and the marker apart.</summary>
    internal static XRect ArtBox(XRect box, bool numbered, bool referenced = true, bool pointed = false)
    {
        var strips = StripsFor(box.Height, numbered, referenced, pointed);
        return new XRect(box.X, box.Y + strips.Top, box.Width, Math.Max(1, box.Height - strips.Top - strips.Bottom));
    }

    /// <summary>Whether a sheet is followed by instruction pages: a job's always, an office standard sheet's own print never.</summary>
    internal static bool PrintsInstructionPages(CustomSheetSpec spec) => spec.ProjectNumber is not null;

    private static XFont Arial(double size, bool bold = false) => new("Arial", size, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);

    private static double Ascent(XFont font) => font.Size * font.FontFamily.GetCellAscent(font.Style) / font.FontFamily.GetEmHeight(font.Style);

    private static double Descent(XFont font) => font.Size * font.FontFamily.GetCellDescent(font.Style) / font.FontFamily.GetEmHeight(font.Style);

    /// <summary>How far under a rectangle's top PDFsharp puts the baseline of a string drawn TopLeft in it.</summary>
    private static double BaselineDrop(XFont font) => font.GetHeight() * Ascent(font) / (Ascent(font) + Descent(font));

    /// <summary>The baseline PDFsharp gives a string drawn with XStringFormats.Center in a rectangle.</summary>
    private static double CentredBaseline(XFont font, XRect rect)
        => rect.Y + (rect.Height / 2) + (font.GetHeight() * (Ascent(font) - Descent(font)) / (Ascent(font) + Descent(font)) / 2);

    /// <summary>A text as it will be painted: by its left edge and baseline, with the rectangle that goes in the layout record.</summary>
    private sealed record PlannedText(PrintedText Printed, XFont Font, double X, double Baseline);

    private static PlannedText Text(XGraphics gfx, string role, string text, XFont font, double x, double baseline)
        => new(new PrintedText(role, text, new XRect(x, baseline - Ascent(font), gfx.MeasureString(text, font).Width, Ascent(font) + Descent(font))), font, x, baseline);

    private static PlannedText Centred(XGraphics gfx, string role, string text, XFont font, XRect rect)
        => Text(gfx, role, text, font, rect.X + ((rect.Width - gfx.MeasureString(text, font).Width) / 2), CentredBaseline(font, rect));

    /// <summary>One detail on the sheet page: what was painted with its drawing (the drawing or the placeholder, and a placeholder's
    /// own words) and what is painted after every drawing (KOR number, note, marker).</summary>
    private sealed class DetailPlan
    {
        public required DetailLayout Layout { get; init; }
        public List<PlannedText> Labels { get; } = new();
        public XPoint CircleCentre { get; set; }
        public double CircleRadius { get; set; }
        public (double From, double To, double Y)? Line { get; set; }
    }

    /// <summary>Paints one placement's drawing - or, where it has none that can be drawn, its placeholder - and plans its labels, which
    /// <see cref="DrawLabels"/> paints once every drawing of the sheet is down.</summary>
    private static DetailPlan DrawDrawing(XGraphics gfx, CustomSheetPlacementSpec placement, XRect whole, List<PdfArtIssue> issues, string? sheetNumber, bool projectHandoff)
    {
        // The KOR number: on a job's sheet. An office standard sheet printed by itself (no Project #) keeps its viewports whole, as
        // before (cold look 22 Dec).
        var numbered = placement.SheetDetailNumber is not null;
        var pointed = projectHandoff && !string.IsNullOrWhiteSpace(placement.Instructions);
        var strips = StripsFor(whole.Height, numbered, projectHandoff, pointed);
        var box = ArtBox(whole, numbered, referenced: projectHandoff, pointed);

        XRect? fitted = null;
        if (placement.DetailPdf is { Length: > 0 })
        {
            try
            {
                using var stream = new MemoryStream(CapturedDetailPdf.Normalize(placement.DetailPdf));
                using var form = XPdfForm.FromStream(stream);
                var target = FitToBox(form, box);
                gfx.DrawImage(form, target);
                fitted = target;
            }
            catch (Exception ex)
            {
                issues.Add(new PdfArtIssue(placement.DetailNumber, ex.Message));
            }
        }
        else issues.Add(new PdfArtIssue(placement.DetailNumber, "No stored PDF"));

        var texts = new List<PrintedText>();
        if (fitted is null) texts.AddRange(DrawPlaceholder(gfx, placement.DetailNumber, box, fitWords: projectHandoff));
        var art = fitted ?? box;
        var plan = PlanLabels(gfx, placement, whole, art, strips, pointed, sheetNumber, projectHandoff);
        texts.AddRange(plan.Labels.Select(l => l.Printed));
        var detailPlan = new DetailPlan
        {
            Layout = new DetailLayout(placement.DetailNumber, whole, art, fitted is null, plan.Circle, texts),
            CircleCentre = plan.Centre, CircleRadius = plan.Radius, Line = plan.Line,
        };
        detailPlan.Labels.AddRange(plan.Labels);
        return detailPlan;
    }

    /// <summary>The longest of <see cref="NoteWordings"/> no wider than <paramref name="room"/>, with its width; null where none fits.</summary>
    private static (string Text, double Width)? NoteThatFits(XGraphics gfx, XFont font, double room)
    {
        foreach (var wording in NoteWordings)
        {
            var width = gfx.MeasureString(wording, font).Width;
            if (width <= room) return (wording, width);
        }

        return null;
    }

    /// <summary><paramref name="text"/> cut short to end in "…" within <paramref name="room"/>; "" where not even one letter and the "…" fit.</summary>
    private static string CutToFit(XGraphics gfx, string text, XFont font, double room)
    {
        var kept = text;
        while (kept.Length > 0 && gfx.MeasureString(kept.TrimEnd() + "…", font).Width > room) kept = kept[..^1];
        return kept.Length == 0 ? "" : kept.TrimEnd() + "…";
    }

    /// <summary>
    /// Where a job sheet's labels go for one detail (the rules of 22 Dec; the table test holds every one of them over 200 boxes):
    /// 1. Nothing leaves the detail's own box. 2. The KOR number is whole, alone on its rectangle. 3. No label is printed on the drawing,
    /// and none on another label.
    /// THE KOR NUMBER sits over the drawing AS FITTED, at its left edge (ledger row 17): a wide drawing in a tall box has its number
    /// just over it, a tall drawing in a wide box at the drawing's left - moved left only as far as it must to stay in the box.
    /// THE NOTE for typed changes: under the number where the box has the height for that and a full-size marker, else after the
    /// number on its line; in either place the longest of the three wordings that fits the box's width, and none where none fits.
    /// THE MARKER sits under the drawing as fitted, as the KOR view title on a standard sheet is drawn (read off 1E1.06, 26 Oct
    /// package): a circle cut by a line that runs on under the title, the detail's number in its top half, the job's sheet number in
    /// the bottom half (a composed sheet usually has none yet), the title on the line - in black, with no scale under the line (this
    /// PDF is fitted artwork). With 44 pt it is full size with a two-line title; with less, one line; with less than a full circle
    /// needs, the circle and its texts are scaled down together; and where its number would be under 6 pt, the marker is ONE plain
    /// line instead - "3/S1.02  TITLE…" (number, sheet number, title) - never without its sheet number. A title too long for its
    /// lines ends in "…"; the instruction pages carry it whole.
    /// </summary>
    private static (List<PlannedText> Labels, XRect? Circle, XPoint Centre, double Radius, (double From, double To, double Y)? Line) PlanLabels(
        XGraphics gfx, CustomSheetPlacementSpec placement, XRect whole, XRect art, Strips strips, bool pointed, string? sheetNumber, bool projectHandoff)
    {
        var labels = new List<PlannedText>();
        if (projectHandoff)
        {
            // The KOR number: whole, in a smaller size only if the box is narrower than the number itself.
            var numberFont = Arial(12, bold: true);
            var numberWidth = gfx.MeasureString(placement.DetailNumber, numberFont).Width;
            if (numberWidth > whole.Width)
            {
                numberFont = Arial(12 * whole.Width / numberWidth * 0.999, bold: true);
                numberWidth = gfx.MeasureString(placement.DetailNumber, numberFont).Width;
            }

            var noteFont = Arial(8);
            var under = strips.Top >= NoteUnderPt;
            var note = !pointed ? null : NoteThatFits(gfx, noteFont, under ? whole.Width : whole.Width - numberWidth - NoteGapPt);
            var widest = note is not { } n ? numberWidth : under ? Math.Max(numberWidth, n.Width) : numberWidth + NoteGapPt + n.Width;
            var x = Math.Max(whole.X, Math.Min(art.X, whole.Right - widest));
            var y = art.Y - strips.Top;
            var baseline = y + BaselineDrop(numberFont);
            labels.Add(Text(gfx, "number", placement.DetailNumber, numberFont, x, baseline));
            if (note is { } printed)
                labels.Add(under
                    ? Text(gfx, "note", printed.Text, noteFont, x, y + 16 + BaselineDrop(noteFont))
                    : Text(gfx, "note", printed.Text, noteFont, x + numberWidth + NoteGapPt, baseline));
        }

        if (placement.SheetDetailNumber is not { } detail) return (labels, null, default, 0, null);

        var number = detail.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var sheet = string.IsNullOrWhiteSpace(sheetNumber) ? null : sheetNumber.Trim();
        var title = placement.ShownTitle.Trim();
        var left = Math.Max(whole.X, art.X);
        var top = art.Bottom;
        var room = strips.Bottom;
        if (room < CircleLeastPt)
        {
            // One plain line: number, sheet number, title.
            var font = Arial(Math.Clamp((room - 0.6) / ((Ascent(Arial(1, true)) + Descent(Arial(1, true)))), LeastTextPt, 9.5), bold: true);
            var head = sheet is null ? number : number + "/" + sheet;
            var width = whole.Right - left;
            var line = head + "  " + title;
            if (title.Length == 0) line = head;
            else if (gfx.MeasureString(line, font).Width > width)
            {
                var cut = CutToFit(gfx, title, font, width - gfx.MeasureString(head + "  ", font).Width);
                line = cut.Length == 0 ? head : head + "  " + cut;
            }

            labels.Add(Text(gfx, "marker", line, font, left, top + 0.3 + Ascent(font)));
            return (labels, null, default, 0, null);
        }

        // A circle: full size on the line the standard sheet draws it on where there is the full strip, else scaled into what there is.
        var fullStrip = room >= MarkerStripPt;
        var scale = fullStrip ? 1 : Math.Min(1, (room - 1.7) / (MarkerRadiusPt * 2));
        var radius = MarkerRadiusPt * scale;
        var lineY = fullStrip ? top + MarkerStripPt - MarkerRadiusPt - 3 : top + 0.85 + radius;
        var centre = new XPoint(left + radius + 1, lineY);
        var circle = new XRect(centre.X - radius - 0.35, lineY - radius - 0.35, (radius * 2) + 0.7, (radius * 2) + 0.7);
        labels.Add(Centred(gfx, "marker-number", number, Arial(9 * scale, bold: true), new XRect(centre.X - radius, lineY - (12 * scale), radius * 2, 11 * scale)));
        if (sheet is not null)
            labels.Add(Centred(gfx, "sheet-number", sheet, Arial(5.5 * scale), new XRect(centre.X - radius, lineY + (1.5 * scale), radius * 2, 8 * scale)));

        var titleFont = Arial(9.5 * scale, bold: true);
        var textX = centre.X + radius + (6 * scale);
        var textWidth = Math.Max(1, whole.Right - textX);
        var lines = WrapText(gfx, title, titleFont, textWidth).Where(l => l.Length > 0).ToList();
        var most = fullStrip ? 2 : 1; // a second line only where it touches nothing: in the full strip
        // The last line allowed takes as much of the rest of the title as fits, and ends in "…".
        if (lines.Count > most) lines = lines.Take(most - 1).Append(CutToFit(gfx, string.Join(" ", lines.Skip(most - 1)), titleFont, textWidth)).Where(l => l.Length > 0).ToList();
        lines = lines.Where(l => gfx.MeasureString(l, titleFont).Width <= textWidth).ToList();
        for (var i = 0; i < lines.Count; i++)
            labels.Add(Text(gfx, "title", lines[i], titleFont, textX, lineY - (4 * scale) - ((lines.Count - 1 - i) * 12)));
        var longest = lines.Count == 0 ? 0 : lines.Max(l => gfx.MeasureString(l, titleFont).Width);
        return (labels, circle, centre, radius, (centre.X - radius, Math.Min(whole.Right, textX + longest + 2), lineY));
    }

    /// <summary>
    /// A placement's KOR number, its note and its marker, painted AFTER every drawing and placeholder of the sheet, so that no drawing
    /// - this detail's or, on overlapping boxes, a later one's - is painted over them (review 6424; ledger row 15). Where each goes:
    /// <see cref="PlanLabels"/>.
    /// </summary>
    private static void DrawLabels(XGraphics gfx, DetailPlan plan)
    {
        var pen = new XPen(XColors.Black, 0.7);
        if (plan.Layout.Circle is not null)
            gfx.DrawEllipse(pen, plan.CircleCentre.X - plan.CircleRadius, plan.CircleCentre.Y - plan.CircleRadius, plan.CircleRadius * 2, plan.CircleRadius * 2);
        if (plan.Line is { } line) gfx.DrawLine(pen, line.From, line.Y, line.To, line.Y);
        foreach (var label in plan.Labels)
            gfx.DrawString(label.Printed.Text, label.Font, XBrushes.Black, new XPoint(label.X, label.Baseline));
    }

    private static void DrawProjectPanel(XGraphics gfx, CustomSheetSpec spec)
    {
        var left = ToPoints(spec.SheetWidthMm - 185);
        var width = ToPoints(185);
        var height = ToPoints(spec.SheetHeightMm);
        gfx.DrawRectangle(XPens.LightGray, XBrushes.White, left, 0, width, height);
        var x = left + 28;
        var y = 35.0;
        var textWidth = width - 56;
        void Write(string text, double size, bool bold = false)
        {
            var font = new XFont("Arial", size, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);
            foreach (var line in WrapText(gfx, text, font, textWidth))
            {
                gfx.DrawString(line, font, XBrushes.Black, new XPoint(x, y + size));
                y += size * 1.4;
            }
            y += 12;
        }
        Write("KOR STRUCTURAL", 24, true);
        Write("PROJECT DETAIL INSTRUCTIONS", 15, true);
        Write(string.IsNullOrWhiteSpace(spec.ProjectNumber) ? "Project reference not entered" : "PROJECT " + spec.ProjectNumber, 17, true);
        Write(spec.SheetName ?? "Detail sheet", 20, true);
        if (!string.IsNullOrWhiteSpace(spec.SheetNumber)) Write(spec.SheetNumber, 15);
        Write($"Prepared by {spec.AuthorLabel}\n{spec.GeneratedLocal:yyyy-MM-dd}", 14);
        Write($"{spec.Placements.Count} source detail(s)", 14);
        Write("Detail references, source information and requested project changes follow on the instruction pages.", 14);
        Write("Mark up this PDF for the drafter. Project instructions apply to this project only.", 14);
        y = height - 130;
        Write("UNCONTROLLED WORKING COPY", 12, true);
        Write("Fitted artwork; not to drawing scale.", 12);
    }

    private static void AddProjectInstructions(PdfDocument document, CustomSheetSpec spec, IReadOnlyList<PdfArtIssue> issues)
    {
        XGraphics? gfx = null;
        var y = 0.0;
        var pageNumber = 0;
        const double left = 42, width = 511, bottom = 785;
        var bodyFont = new XFont("Arial", 10);
        var headingFont = new XFont("Arial", 12, XFontStyleEx.Bold);
        void NewPage()
        {
            gfx?.Dispose();
            var page = document.AddPage();
            page.Size = PdfSharp.PageSize.A4;
            gfx = XGraphics.FromPdfPage(page);
            pageNumber++;
            gfx.DrawString("KOR STRUCTURAL  |  PROJECT DETAIL INSTRUCTIONS", headingFont, XBrushes.Black, new XPoint(left, 38));
            var headerY = 56.0;
            foreach (var line in WrapText(gfx, string.Join("  |  ", new[] { spec.ProjectNumber, spec.SheetName }.Where(x => !string.IsNullOrWhiteSpace(x))), bodyFont, width))
            {
                gfx.DrawString(line, bodyFont, XBrushes.Black, new XPoint(left, headerY));
                headerY += 14;
            }
            gfx.DrawLine(XPens.LightGray, left, headerY, left + width, headerY);
            gfx.DrawString($"{spec.GeneratedLocal:yyyy-MM-dd}  |  {spec.AuthorLabel}  |  Instructions {pageNumber}",
                bodyFont, XBrushes.Gray, new XPoint(left, 815));
            y = headerY + 22;
        }
        void Paragraph(string text, bool heading = false)
        {
            var font = heading ? headingFont : bodyFont;
            var lines = WrapText(gfx!, text, font, width);
            if (heading && y + 55 > bottom) NewPage();
            foreach (var line in lines)
            {
                if (y + 15 > bottom) NewPage();
                gfx!.DrawString(line, font, XBrushes.Black, new XPoint(left, y));
                y += 15;
            }
            y += heading ? 5 : 10;
        }
        try
        {
            NewPage();
            Paragraph("Project instructions", true);
            Paragraph(string.IsNullOrWhiteSpace(spec.ProjectInstructions)
                ? "Use the detail references below with the engineer's drawing markups. No general instructions entered."
                : spec.ProjectInstructions);
            foreach (var placement in spec.Placements)
            {
                // Sheet detail number, KOR number, title (row 10472): the number is the one in the marker under the drawing; a title the
                // engineer gave for this job is the one printed, and the master's is named under it so the drafter can find the detail by either.
                Paragraph((placement.SheetDetailNumber is { } n ? FormattableString.Invariant($"{n}.  ") : "") + placement.DetailNumber + " — " + placement.ShownTitle, true);
                if (!string.IsNullOrWhiteSpace(placement.JobTitle) && !string.Equals(placement.ShownTitle, placement.Title, StringComparison.Ordinal))
                    Paragraph("Title for this job. Master title: " + placement.Title);
                Paragraph("Requested project changes: " + (string.IsNullOrWhiteSpace(placement.Instructions)
                    ? "No written changes entered. Refer to any drawing markups."
                    : placement.Instructions));
                if (!string.IsNullOrWhiteSpace(placement.Source)) Paragraph("Source: " + placement.Source);
                foreach (var issue in issues.Where(x => x.DetailNumber == placement.DetailNumber))
                    Paragraph("DRAWING UNAVAILABLE: " + issue.Reason);
            }
            Paragraph("Project instructions do not change the approved office standard.");
        }
        finally { gfx?.Dispose(); }
    }

    internal static IReadOnlyList<string> WrapText(XGraphics gfx, string text, XFont font, double width)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = "";
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && gfx.MeasureString(candidate, font).Width > width)
                { lines.Add(line); line = word; }
                else line = candidate;
                while (gfx.MeasureString(line, font).Width > width && line.Length > 1)
                {
                    var length = line.Length - 1;
                    while (length > 1 && gfx.MeasureString(line[..length], font).Width > width) length--;
                    lines.Add(line[..length]);
                    line = line[length..];
                }
            }
            lines.Add(line);
        }
        return lines;
    }

    private static XRect FitToBox(XPdfForm form, XRect box)
    {
        var formWidth = form.PointWidth;
        var formHeight = form.PointHeight;
        if (formWidth <= 0 || formHeight <= 0 || box.Width <= 0 || box.Height <= 0)
        {
            return box;
        }

        var formAspect = formWidth / formHeight;
        var boxAspect = box.Width / box.Height;
        if (Math.Abs(formAspect - boxAspect) / boxAspect <= 0.02)
        {
            return box;
        }

        var width = box.Width;
        var height = width / formAspect;
        if (height > box.Height)
        {
            height = box.Height;
            width = height * formAspect;
        }

        return new XRect(
            box.X + ((box.Width - width) / 2),
            box.Y + ((box.Height - height) / 2),
            width,
            height);
    }

    /// <summary>The box drawn where a detail has no drawing: its KOR number and "art not captured" at its middle. On a job's sheet
    /// (<paramref name="fitWords"/>) the box is what the labels leave, so in a short one the two lines may not fit: then "art not
    /// captured" alone is printed at its middle - the KOR number is over the box anyway - and where not even that fits, the box has no
    /// words (the instruction pages say DRAWING UNAVAILABLE). An office standard sheet's own print: both lines, as it always was.
    /// Returns the words printed, for the layout record.</summary>
    private static List<PrintedText> DrawPlaceholder(XGraphics gfx, string detailNumber, XRect box, bool fitWords)
    {
        var pen = new XPen(XColor.FromArgb(180, 145, 153, 163), 0.8);
        var brush = new XSolidBrush(XColor.FromArgb(245, 248, 250, 252));
        gfx.DrawRectangle(pen, brush, box);

        var titleFont = new XFont("Arial", 11, XFontStyleEx.Bold);
        var noteFont = new XFont("Arial", 8.5, XFontStyleEx.Regular);
        var textBrush = new XSolidBrush(XColor.FromArgb(255, 76, 86, 96));
        var noteBrush = new XSolidBrush(XColor.FromArgb(255, 116, 125, 136));
        var titleBox = new XRect(box.X + 4, box.Y + (box.Height / 2) - 14, Math.Max(0, box.Width - 8), 13);
        var noteBox = new XRect(box.X + 4, box.Y + (box.Height / 2) + 1, Math.Max(0, box.Width - 8), 12);
        const string words = "art not captured";
        var printed = new List<PrintedText>();
        if (fitWords)
        {
            var noteFits = gfx.MeasureString(words, noteFont).Width <= box.Width - 2;
            var both = noteFits && gfx.MeasureString(detailNumber, titleFont).Width <= box.Width - 2 && titleBox.Top >= box.Top && noteBox.Bottom <= box.Bottom;
            if (!both)
            {
                if (!noteFits || box.Height < noteBox.Height) return printed;
                var alone = new XRect(noteBox.X, box.Y + ((box.Height - noteBox.Height) / 2), noteBox.Width, noteBox.Height);
                gfx.DrawString(words, noteFont, noteBrush, alone, XStringFormats.Center);
                printed.Add(Centred(gfx, "placeholder", words, noteFont, alone).Printed);
                return printed;
            }
        }

        gfx.DrawString(detailNumber, titleFont, textBrush, titleBox, XStringFormats.Center);
        gfx.DrawString(words, noteFont, noteBrush, noteBox, XStringFormats.Center);
        printed.Add(Centred(gfx, "placeholder", detailNumber, titleFont, titleBox).Printed);
        printed.Add(Centred(gfx, "placeholder", words, noteFont, noteBox).Printed);
        return printed;
    }

    private static void DrawFooter(XGraphics gfx, CustomSheetSpec spec, double widthPt, double heightPt)
    {
        var footerHeight = ToPoints(10);
        var footerTop = heightPt - footerHeight - ToPoints(3);
        var brush = new XSolidBrush(XColor.FromArgb(255, 92, 101, 112));
        var font = new XFont("Arial", 7.5, XFontStyleEx.Regular);
        var label = BuildFooterLabel(spec);
        var rect = new XRect(ToPoints(8), footerTop, Math.Max(0, widthPt - ToPoints(16)), footerHeight);
        gfx.DrawString(label, font, brush, rect, XStringFormats.CenterLeft);
    }

    private static string BuildFooterLabel(CustomSheetSpec spec)
    {
        var sheetLabel = string.Join(
            " ",
            new[] { spec.SheetNumber?.Trim(), spec.SheetName?.Trim() }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (string.IsNullOrWhiteSpace(sheetLabel))
        {
            sheetLabel = "custom sheet";
        }

        var author = string.IsNullOrWhiteSpace(spec.AuthorLabel) ? Environment.UserName : spec.AuthorLabel.Trim();
        return $"UNCONTROLLED WORKING COPY — {sheetLabel} — generated {spec.GeneratedLocal:yyyy-MM-dd} by {author}. Fitted artwork; not to drawing scale.";
    }

    private static double ToPoints(double millimeters) => millimeters * PointsPerMillimeter;
}
