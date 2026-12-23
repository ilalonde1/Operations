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

internal static class CustomPdfSheetComposer
{
    private const double PointsPerMillimeter = 72.0 / 25.4;

    /// <summary>What a sheet with no Project # is told, by the save, by Find sets and by Create PDF sheet alike.</summary>
    internal const string ProjectNumberFirst = "Enter the Project # first.";

    internal static byte[] Build(CustomSheetSpec spec)
        => BuildWithReport(spec).Pdf;

    internal static PdfCompositionResult BuildWithReport(CustomSheetSpec spec)
        => BuildSetWithReport(new[] { spec });

    /// <summary>
    /// ONE PDF of several sheets, in the order given: each sheet page followed by its own instruction pages (row 9666, the
    /// project set's combined handoff). Every sheet is checked before any page is drawn, so a bad sheet refuses the whole set.
    /// Art issues name the sheet they came from when there is more than one sheet.
    /// </summary>
    internal static PdfCompositionResult BuildSetWithReport(IReadOnlyList<CustomSheetSpec> sheets)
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
            var issues = AppendSheet(document, spec);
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

    private static List<PdfArtIssue> AppendSheet(PdfDocument document, CustomSheetSpec spec)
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
            var drawn = new List<(CustomSheetPlacementSpec Placement, XRect Whole, XRect Art)>(spec.Placements.Count);
            foreach (var placement in spec.Placements)
            {
                var whole = new XRect(ToPoints(placement.LeftMm), ToPoints(placement.TopMm), ToPoints(placement.WidthMm), ToPoints(placement.HeightMm));
                drawn.Add((placement, whole, DrawDrawing(gfx, placement, whole, issues, projectHandoff)));
            }

            foreach (var (placement, whole, art) in drawn)
            {
                DrawLabels(gfx, placement, whole, art, spec.SheetNumber, projectHandoff);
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

    /// <summary>The strip over a detail's drawing: its KOR number (the master reference the drafter types into KOR Details) and, when it
    /// has a note, the pointer to the instruction pages. On a job's sheet only: an office standard sheet printed by itself keeps its viewports whole.</summary>
    internal const double ReferenceStripPt = 30;

    /// <summary>The strip under a numbered detail for its marker (number in a circle, title on the line).</summary>
    internal const double MarkerStripPt = 44;

    /// <summary>The least share of a detail's box its drawing keeps (review 6421): in a short box the strips give way, and the KOR number
    /// and the marker then print over the drawing's top and bottom edges rather than leave it a sliver.</summary>
    internal const double LeastDrawingShare = 0.6;

    /// <summary>Where the drawing itself goes in a placement's box (points): under the reference strip, and over the marker when the
    /// detail is numbered - but never in less than <see cref="LeastDrawingShare"/> of the box's height. Internal so a test holds the
    /// drawing, the number and the marker apart.</summary>
    internal static XRect ArtBox(XRect box, bool numbered, bool referenced = true)
    {
        var bottom = numbered ? MarkerStripPt : 0;
        var top = referenced ? ReferenceStripPt : 0;
        var most = box.Height * (1 - LeastDrawingShare);
        var give = top + bottom > most && top + bottom > 0 ? most / (top + bottom) : 1;
        return new XRect(box.X, box.Y + (top * give), box.Width, Math.Max(1, box.Height - ((top + bottom) * give)));
    }

    /// <summary>Whether a sheet is followed by instruction pages: a job's always, an office standard sheet's own print never.</summary>
    internal static bool PrintsInstructionPages(CustomSheetSpec spec) => spec.ProjectNumber is not null;

    /// <summary>Paints one placement's drawing - or, where it has none that can be drawn, its placeholder (nearly opaque) - and returns
    /// the rectangle it filled: the drawing as fitted, or the placeholder's box. Its KOR number and marker are NOT painted here:
    /// <see cref="DrawLabels"/> paints them once every drawing of the sheet is down.</summary>
    private static XRect DrawDrawing(XGraphics gfx, CustomSheetPlacementSpec placement, XRect whole, List<PdfArtIssue> issues, bool projectHandoff)
    {
        // The KOR number: on a job's sheet. An office standard sheet printed by itself (no Project #) keeps its viewports whole, as
        // before (cold look 22 Dec).
        var box = ArtBox(whole, placement.SheetDetailNumber is not null, referenced: projectHandoff);

        if (placement.DetailPdf is { Length: > 0 })
        {
            try
            {
                using var stream = new MemoryStream(CapturedDetailPdf.Normalize(placement.DetailPdf));
                using var form = XPdfForm.FromStream(stream);
                var target = FitToBox(form, box);
                gfx.DrawImage(form, target);
                return target;
            }
            catch (Exception ex)
            {
                issues.Add(new PdfArtIssue(placement.DetailNumber, ex.Message));
            }
        }
        else issues.Add(new PdfArtIssue(placement.DetailNumber, "No stored PDF"));

        // On a job's sheet the labels are printed over a short placeholder: its own words go where they leave room (see DrawPlaceholder).
        var labels = projectHandoff ? PlanLabels(gfx, placement, whole, box, projectHandoff) : null;
        DrawPlaceholder(gfx, placement.DetailNumber, box, labels?.ReferenceFoot, labels?.MarkerTop);
        return box;
    }

    private const string Pointer = "Project changes: see instructions";
    private const double MarkerRadiusPt = 13;
    private const double PointerGapPt = 6;

    private static XFont NumberFont() => new("Arial", 12, XFontStyleEx.Bold);

    private static XFont PointerFont() => new("Arial", 8);

    private static XFont TitleFont() => new("Arial", 9.5, XFontStyleEx.Bold);

    /// <summary>How far under a text rectangle's top PDFsharp puts the baseline of a string drawn TopLeft in it.</summary>
    private static double BaselineDrop(XFont font)
        => font.GetHeight() * font.FontFamily.GetCellAscent(font.Style) / (font.FontFamily.GetCellAscent(font.Style) + font.FontFamily.GetCellDescent(font.Style));

    /// <summary>Where a placement's labels go, worked out once and used twice: by the placeholder (painted first, it keeps its own words
    /// out of the labels' way) and by <see cref="DrawLabels"/>. Points, y down.</summary>
    /// <param name="X">Left edge of the KOR number (and of the pointer on its own line).</param>
    /// <param name="Y">Top of the KOR number's line.</param>
    /// <param name="PointerJoined">The pointer is printed on the KOR number's line, after it, not under it.</param>
    /// <param name="ReferenceFoot">The foot of the KOR number and pointer; null where neither is printed.</param>
    /// <param name="MarkerTop">The top of the marker (its circle or its title's first line); null where there is no marker.</param>
    private sealed record LabelPlan(bool Referenced, double X, double Y, bool Pointed, bool PointerJoined, double NumberWidth, double? ReferenceFoot,
        double LineY, XPoint Centre, double TextX, IReadOnlyList<string> Lines, double? MarkerTop);

    /// <summary>
    /// The KOR number sits over the drawing AS FITTED, at its left edge, as the marker sits under it (ledger row 17): a wide drawing in
    /// a tall box has its number just over it, not at the box's top; a tall drawing in a wide box has it at the drawing's left, not the
    /// box's. Never above the box. Where the number or the pointer is wider than the room right of the drawing's left edge, both start
    /// further left, as far as the box's left edge: text wider than the whole box (a pointer in a box under about 45 mm; a joined line
    /// in a box under about 75 mm) runs past its right edge.
    /// In a short box the marker is printed up from the box's foot while the KOR number and its pointer are printed down from its top
    /// (ledger row 16, reviews 6428-6432 and 6603):
    /// - where a second title line would reach them, the title keeps to ONE line;
    /// - where even the least the marker takes - its circle, or one title line - would reach the pointer under the number, the pointer
    ///   moves UP onto the number's line, after it (same size, same words).
    /// A detail with no typed changes has no pointer, and its number does not move.
    /// </summary>
    private static LabelPlan PlanLabels(XGraphics gfx, CustomSheetPlacementSpec placement, XRect whole, XRect art, bool projectHandoff)
    {
        var numbered = placement.SheetDetailNumber is not null;
        // Straight under the drawing as it was fitted (a drawing wider than its box leaves room under it), at the drawing's left.
        var lineY = Math.Min(art.Bottom + MarkerStripPt, whole.Bottom) - MarkerRadiusPt - 3; // never under the detail's own box, however small
        var centre = new XPoint(Math.Max(whole.X, art.X) + MarkerRadiusPt + 1, lineY);
        var textX = centre.X + MarkerRadiusPt + 6;
        var titleFont = TitleFont();
        // The title's lines are printed upward from the marker's line, 12 pt apart; a line's letters reach this far over its baseline.
        var ascent = titleFont.Size * titleFont.FontFamily.GetCellAscent(titleFont.Style) / titleFont.FontFamily.GetEmHeight(titleFont.Style);
        var circleTop = lineY - MarkerRadiusPt - 0.35; // half the 0.7 pt pen

        double x = whole.X, y = whole.Y, numberWidth = 0, right = whole.X;
        var pointed = false;
        var joined = false;
        double? foot = null;
        if (projectHandoff)
        {
            var numberFont = NumberFont();
            var pointerFont = PointerFont();
            pointed = !string.IsNullOrWhiteSpace(placement.Instructions);
            numberWidth = gfx.MeasureString(placement.DetailNumber, numberFont).Width;
            var pointerWidth = pointed ? gfx.MeasureString(Pointer, pointerFont).Width : 0;
            y = Math.Max(whole.Y, art.Y - ReferenceStripPt);
            var under = y + 16 + pointerFont.GetHeight(); // the pointer's foot on its own line under the number
            joined = pointed && numbered && Math.Min(circleTop, lineY - 4 - ascent) < under;
            var widest = joined ? numberWidth + PointerGapPt + pointerWidth : Math.Max(numberWidth, pointerWidth);
            x = Math.Max(whole.X, Math.Min(art.X, whole.Right - widest));
            right = x + widest;
            foot = pointed && !joined ? under : y + numberFont.GetHeight();
        }

        var lines = new List<string>();
        double? markerTop = null;
        if (numbered)
        {
            var textWidth = Math.Max(1, whole.Right - textX);
            lines = WrapText(gfx, placement.ShownTitle.Trim(), titleFont, textWidth).Where(l => l.Length > 0).ToList();
            // One line where a second would reach the KOR number or its pointer - unless the title starts right of them (review 6603).
            var most = foot is { } f && textX < right && lineY - 4 - 12 - ascent < f ? 1 : 2;
            if (lines.Count > most)
            {
                var last = lines[most - 1];
                while (last.Length > 1 && gfx.MeasureString(last + "…", titleFont).Width > textWidth) last = last[..^1];
                lines = lines.Take(most - 1).Append(last.TrimEnd() + "…").ToList();
            }

            markerTop = Math.Min(circleTop, lines.Count == 0 ? circleTop : lineY - 4 - ((lines.Count - 1) * 12) - ascent);
        }

        return new LabelPlan(projectHandoff, x, y, pointed, joined, numberWidth, foot, lineY, centre, textX, lines, markerTop);
    }

    /// <summary>
    /// A placement's KOR number, its pointer to the instruction pages and its marker, painted AFTER every drawing and placeholder of the
    /// sheet: in a short box they print over the drawing's edges, and no drawing - this detail's or a later one's - may paint over them
    /// (review 6424; ledger row 15). Where each goes: <see cref="PlanLabels"/>.
    /// </summary>
    private static void DrawLabels(XGraphics gfx, CustomSheetPlacementSpec placement, XRect whole, XRect art, string? sheetNumber, bool projectHandoff)
    {
        var plan = PlanLabels(gfx, placement, whole, art, projectHandoff);
        if (plan.Referenced)
        {
            var numberFont = NumberFont();
            var width = Math.Max(1, whole.Right - plan.X);
            gfx.DrawString(placement.DetailNumber, numberFont, XBrushes.Black, new XRect(plan.X, plan.Y, width, 18), XStringFormats.TopLeft);
            if (plan.PointerJoined)
                gfx.DrawString(Pointer, PointerFont(), XBrushes.Black, new XPoint(plan.X + plan.NumberWidth + PointerGapPt, plan.Y + BaselineDrop(numberFont)));
            else if (plan.Pointed)
                gfx.DrawString(Pointer, PointerFont(), XBrushes.Black, new XRect(plan.X, plan.Y + 16, width, 12), XStringFormats.TopLeft);
        }

        if (placement.SheetDetailNumber is { } number) DrawDetailMarker(gfx, whole, plan, number, sheetNumber);
    }

    /// <summary>
    /// The detail's marker under its drawing, drawn as the KOR view title on a standard sheet is (read off 1E1.06 in "Your sheets vs the
    /// new file", 26 Oct package: a circle cut by a line that runs on under the title; the detail number in the top half, the sheet
    /// number in the bottom half; the title on the line). Here: this sheet's detail number, the job's sheet number when it has one
    /// (a composed sheet usually has none yet: the half stays empty), and the job's title or the master's. In black, and without the
    /// scale the master prints under the line: this PDF is fitted artwork, not to scale. A title too long for its lines (two; one in a
    /// short box, <see cref="PlanLabels"/>) ends in "…"; the instruction pages carry it whole.
    /// </summary>
    private static void DrawDetailMarker(XGraphics gfx, XRect whole, LabelPlan plan, int number, string? sheetNumber)
    {
        const double radius = MarkerRadiusPt;
        var pen = new XPen(XColors.Black, 0.7);
        var lineY = plan.LineY;
        var centre = plan.Centre;
        gfx.DrawEllipse(pen, centre.X - radius, centre.Y - radius, radius * 2, radius * 2);
        var numberFont = new XFont("Arial", 9, XFontStyleEx.Bold);
        gfx.DrawString(number.ToString(System.Globalization.CultureInfo.InvariantCulture), numberFont, XBrushes.Black,
            new XRect(centre.X - radius, lineY - 12, radius * 2, 11), XStringFormats.Center);
        if (!string.IsNullOrWhiteSpace(sheetNumber))
        {
            var sheetFont = new XFont("Arial", 5.5);
            gfx.DrawString(sheetNumber.Trim(), sheetFont, XBrushes.Black, new XRect(centre.X - radius, lineY + 1.5, radius * 2, 8), XStringFormats.Center);
        }

        var titleFont = TitleFont();
        var lines = plan.Lines;
        var longest = lines.Count == 0 ? 0 : lines.Max(l => gfx.MeasureString(l, titleFont).Width);
        gfx.DrawLine(pen, centre.X - radius, lineY, Math.Min(whole.Right, plan.TextX + longest + 2), lineY);
        for (var i = 0; i < lines.Count; i++)
            gfx.DrawString(lines[i], titleFont, XBrushes.Black, new XPoint(plan.TextX, lineY - 4 - ((lines.Count - 1 - i) * 12)));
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

    /// <summary>The box drawn where a detail has no drawing: its KOR number and "art not captured" at its middle. On a job's sheet the
    /// KOR number and the marker are printed OVER it afterwards, and in a short box they reached its words (review 6603: the title over
    /// "art not captured"). So where the two lines at the middle do not fit between <paramref name="labelsFoot"/> (the foot of the KOR
    /// number and pointer over it) and <paramref name="markerTop"/>, "art not captured" alone is printed between them - the KOR number
    /// is over the box anyway - and where not even that fits, the box is left without words (the instruction pages say DRAWING
    /// UNAVAILABLE). Both null: an office standard sheet's own print, which has no labels - as it always was.</summary>
    private static void DrawPlaceholder(XGraphics gfx, string detailNumber, XRect box, double? labelsFoot = null, double? markerTop = null)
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
        var clearTop = Math.Max(box.Top, labelsFoot ?? box.Top);
        var clearBottom = Math.Min(box.Bottom, markerTop ?? box.Bottom);
        if ((labelsFoot is not null || markerTop is not null) && (titleBox.Top < clearTop || noteBox.Bottom > clearBottom))
        {
            if (clearBottom - clearTop < noteBox.Height) return;
            gfx.DrawString("art not captured", noteFont, noteBrush,
                new XRect(noteBox.X, clearTop + ((clearBottom - clearTop - noteBox.Height) / 2), noteBox.Width, noteBox.Height), XStringFormats.Center);
            return;
        }

        gfx.DrawString(detailNumber, titleFont, textBrush, titleBox, XStringFormats.Center);
        gfx.DrawString("art not captured", noteFont, noteBrush, noteBox, XStringFormats.Center);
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
