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
    bool KeptAsSaved = false);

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
            foreach (var placement in spec.Placements)
            {
                DrawPlacement(gfx, placement, issues, spec.ProjectNumber is not null);
            }

            if (spec.ProjectNumber is not null)
                DrawProjectPanel(gfx, spec);
            else
                DrawFooter(gfx, spec, page.Width.Point, page.Height.Point);
        }

        if (spec.ProjectNumber is not null)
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

    private static void DrawPlacement(XGraphics gfx, CustomSheetPlacementSpec placement, List<PdfArtIssue> issues, bool projectHandoff)
    {
        var box = new XRect(
            ToPoints(placement.LeftMm),
            ToPoints(placement.TopMm),
            ToPoints(placement.WidthMm),
            ToPoints(placement.HeightMm));

        if (projectHandoff)
        {
            gfx.DrawString(placement.DetailNumber, new XFont("Arial", 12, XFontStyleEx.Bold), XBrushes.Black,
                new XRect(box.X, box.Y, box.Width, 18), XStringFormats.TopLeft);
            if (!string.IsNullOrWhiteSpace(placement.Instructions))
                gfx.DrawString("Project changes: see instructions", new XFont("Arial", 8), XBrushes.Black,
                    new XRect(box.X, box.Y + 16, box.Width, 12), XStringFormats.TopLeft);
            box = new XRect(box.X, box.Y + 30, box.Width, Math.Max(1, box.Height - 30));
        }

        if (placement.DetailPdf is { Length: > 0 })
        {
            try
            {
                using var stream = new MemoryStream(CapturedDetailPdf.Normalize(placement.DetailPdf));
                using var form = XPdfForm.FromStream(stream);
                var target = FitToBox(form, box);
                gfx.DrawImage(form, target);
                return;
            }
            catch (Exception ex)
            {
                issues.Add(new PdfArtIssue(placement.DetailNumber, ex.Message));
            }
        }
        else issues.Add(new PdfArtIssue(placement.DetailNumber, "No stored PDF"));

        DrawPlaceholder(gfx, placement.DetailNumber, box);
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
            foreach (var line in WrapText(gfx, $"{spec.ProjectNumber}  |  {spec.SheetName}", bodyFont, width))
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
                Paragraph(placement.DetailNumber + " — " + placement.Title, true);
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

    private static void DrawPlaceholder(XGraphics gfx, string detailNumber, XRect box)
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
