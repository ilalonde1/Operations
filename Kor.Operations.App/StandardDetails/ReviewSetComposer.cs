#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace Kor.Operations.StandardDetails;

/// <summary>One detail in a review set: its identity, what the catalog says about it, and its stored PDF (or null).</summary>
internal sealed record ReviewSetItem(
    string DetailNumber,
    string Title,
    string Discipline,
    string Kind,
    string Status,
    byte[]? Pdf,
    DateTime? CapturedAtUtc = null)
{
    internal bool IsSheet => Kind == "sheet";
}

/// <param name="Cover">False for what a person ticked: no cover or index and no footer, each stored drawing as Open PDF gives it.
/// Open PDF asks Revit for a drawing that is not stored; a set never does, and gives a placeholder page.</param>
internal sealed record ReviewSetSpec(
    string Title,
    string FilterLabel,
    string AuthorLabel,
    DateTime GeneratedUtc,
    IReadOnlyList<ReviewSetItem> Items,
    TimeZoneInfo? Zone = null,
    bool Cover = true)
{
    /// <summary>The generated time as the pages print it (this PC's zone unless a test passes one).</summary>
    internal DateTime GeneratedLocal => StandardDetailsWindow.LocalTime(GeneratedUtc, Zone);
}

/// <summary>
/// Assembles the details an engineer has on screen into ONE PDF for Bluebeam markup: a cover page
/// with the index, then a page per detail carrying its stored vector art under a header strip that
/// names it. Built on demand from the current store, so it is never a package to keep track of:
/// every engineer who clicks gets the set as it is right now, and nothing is written anywhere but a
/// temp file that Bluebeam opens.
///
/// A detail with no stored PDF gets a placeholder page so the set is still complete and the gap is
/// visible. The stamp on every page says what this is: a review set, not the governed master.
/// </summary>
internal static class ReviewSetComposer
{
    private const string Source = "KOR Standard Details";
    private const double PointsPerMillimeter = 72.0 / 25.4;
    private const double FooterPt = 15;
    private const double MinPageWidthPt = 216; // 3 in: room for the number beside "n of N", and for the footer line
    private const double LetterWidthPt = 792;   // 11 in, landscape
    private const double LetterHeightPt = 612;  // 8.5 in
    private static readonly XPen BandRule = new(XColor.FromArgb(255, 200, 206, 212), 0.6);

    internal static byte[] Build(ReviewSetSpec spec) => BuildWithReport(spec).Pdf;

    internal static PdfCompositionResult BuildWithReport(ReviewSetSpec spec)
    {
        if (spec.Items.Count == 0)
        {
            throw new InvalidOperationException("A review set needs at least one detail.");
        }

        if (!spec.Cover) return BuildWithoutCover(spec);

        var issues = new List<PdfArtIssue>();
        var checkedItems = new List<ReviewSetItem>();
        foreach (var item in spec.Items)
        {
            try
            {
                if (item.Pdf is not { Length: > 0 }) throw new InvalidDataException("No stored PDF");
                checkedItems.Add(item with { Pdf = CapturedDetailPdf.Normalize(item.Pdf) });
            }
            catch (Exception ex)
            {
                issues.Add(new PdfArtIssue(item.DetailNumber, ex.Message));
                checkedItems.Add(item with { Pdf = null });
            }
        }
        spec = spec with { Items = checkedItems };
        using var document = new PdfDocument();
        document.Info.Title = spec.Title;
        document.Info.Author = spec.AuthorLabel;

        DrawCoverAndIndex(document, spec);

        var ordinal = 0;
        foreach (var item in spec.Items)
        {
            ordinal++;
            DrawDetailPage(document, spec, item, ordinal, issues, spec.Zone);
        }

        using var ms = new MemoryStream();
        document.Save(ms, closeStream: false);
        return new PdfCompositionResult(ms.ToArray(), issues);
    }

    /// <summary>The page Open PDF gives, for one item after another. Art that is missing or cannot be read gets a placeholder page.</summary>
    private static PdfCompositionResult BuildWithoutCover(ReviewSetSpec spec)
    {
        var issues = new List<PdfArtIssue>();
        using var document = new PdfDocument();
        document.Info.Title = spec.Title;
        document.Info.Author = Source;
        foreach (var item in spec.Items)
        {
            var before = document.PageCount;
            try
            {
                if (item.Pdf is not { Length: > 0 }) throw new InvalidDataException("No stored PDF");
                if (item.IsSheet)
                {
                    // Its own page, not drawn onto another: it keeps its size, and everything in it.
                    using var stored = PdfReader.Open(new MemoryStream(item.Pdf), PdfDocumentOpenMode.Import);
                    if (stored.PageCount == 0) throw new InvalidDataException("The stored PDF has no page");
                    foreach (var page in stored.Pages) document.AddPage(page);
                    continue;
                }

                DrawDetailPage(document, null, item with { Pdf = CapturedDetailPdf.Normalize(item.Pdf) }, 0, issues, spec.Zone);
            }
            catch (Exception ex)
            {
                while (document.PageCount > before) document.Pages.RemoveAt(document.PageCount - 1);
                issues.Add(new PdfArtIssue(item.DetailNumber, ex.Message));
                DrawDetailPage(document, null, item with { Pdf = null }, 0, issues, spec.Zone);
            }
        }

        using var ms = new MemoryStream();
        document.Save(ms, closeStream: false);
        return new PdfCompositionResult(ms.ToArray(), issues);
    }

    /// <summary>One detail's own PDF: the same page the review set gives it, without the set's count and footer, so a page on its
    /// own still says which detail it is and where it came from (Jim, 16 Dec). Unreadable art throws: there is no set to keep whole.</summary>
    internal static byte[] BuildSingle(ReviewSetItem item, TimeZoneInfo? zone = null)
    {
        using var document = new PdfDocument();
        document.Info.Title = $"{item.DetailNumber} {item.Title}";
        document.Info.Author = Source;
        var issues = new List<PdfArtIssue>();
        DrawDetailPage(document, null, item with { Pdf = CapturedDetailPdf.Normalize(item.Pdf ?? throw new InvalidDataException("No stored PDF")) }, 0, issues, zone);
        if (issues.Count > 0) throw new InvalidDataException(issues[0].Reason);
        using var ms = new MemoryStream();
        document.Save(ms, closeStream: false);
        return ms.ToArray();
    }

    // The index runs down two columns that cannot meet: a title wraps inside its own column. Page 1 also carries the review
    // block, so its index stops above it.
    private const double IndexTop = 66, IndexBottom = LetterHeightPt - 30, ReviewBlockTop = 430;
    private const double IndexColumnWidth = (LetterWidthPt - 80 - 16) / 2, IndexTitleLeft = 100, IndexLineHeight = 11;

    private sealed record IndexRow(int Ordinal, ReviewSetItem Item, IReadOnlyList<string> Title)
    {
        internal double Height => (Title.Count * IndexLineHeight) + 2;
    }

    private static void DrawCoverAndIndex(PdfDocument document, ReviewSetSpec spec)
    {
        var titleFont = new XFont("Arial", 20, XFontStyleEx.Bold);
        var subFont = new XFont("Arial", 10.5, XFontStyleEx.Regular);
        var lineFont = new XFont("Arial", 9, XFontStyleEx.Regular);
        var numFont = new XFont("Arial", 9, XFontStyleEx.Bold);
        var ink = new XSolidBrush(XColor.FromArgb(255, 34, 40, 46));
        var grey = new XSolidBrush(XColor.FromArgb(255, 108, 117, 128));

        Queue<IndexRow>? rows = null;
        for (var p = 0; rows is null || rows.Count > 0; p++)
        {
            var page = document.AddPage();
            page.Width = XUnit.FromPoint(LetterWidthPt);
            page.Height = XUnit.FromPoint(LetterHeightPt);
            using var gfx = XGraphics.FromPdfPage(page);
            rows ??= new Queue<IndexRow>(spec.Items.Select((item, i) => new IndexRow(i + 1, item, CustomPdfSheetComposer.WrapText(gfx,
                item.Title + (item.Pdf is { Length: > 0 } ? "" : " (no stored PDF)"), lineFont, IndexColumnWidth - IndexTitleLeft))));

            var y = 40.0;
            void Write(string text, XFont font, XBrush brush, double lineHeight)
            {
                foreach (var line in CustomPdfSheetComposer.WrapText(gfx, text, font, LetterWidthPt - 80))
                {
                    gfx.DrawString(line, font, brush, new XPoint(40, y), XStringFormats.TopLeft);
                    y += lineHeight;
                }
            }

            if (p == 0)
            {
                Write(spec.Title, titleFont, ink, 32);
                // A pasted search can be any length; the index must keep its room on this page.
                Write($"{spec.Items.Count} detail(s) — {Truncate(spec.FilterLabel, 300)} — generated {spec.GeneratedLocal:yyyy-MM-dd HH:mm} by {spec.AuthorLabel}", subFont, grey, 18);
                Write("Review set from the current KOR Standard Details store. Mark up in Bluebeam; record decisions in the app. Not the governed master.", subFont, grey, 18);
                y += 12;
            }
            else
            {
                gfx.DrawString($"{spec.Title} — index (continued)", subFont, grey, new XPoint(40, y), XStringFormats.TopLeft);
                y = IndexTop;
            }

            DrawIndexColumns(gfx, rows, y, p == 0 ? ReviewBlockTop - 18 : IndexBottom, lineFont, numFont, ink, grey);

            if (p == 0)
            {
                gfx.DrawString("CURRENT-CONTENT REVIEW", numFont, ink, new XPoint(40, ReviewBlockTop));
                gfx.DrawString("Confirm the listed drawings are current, or mark corrections. Return this annotated copy for action.", lineFont, grey, new XPoint(40, 447));
                for (var reviewer = 0; reviewer < 3; reviewer++)
                    gfx.DrawString("Reviewer: ____________________   Date: __________   Current: Yes / No   Initials: ______", lineFont, ink, new XPoint(40, 471 + reviewer * 30));
                gfx.DrawString("Outstanding corrections / responsible person: __________________________________________________", lineFont, ink, new XPoint(40, 558));
                gfx.DrawString("Record final catalogue decisions with Approve / Reject. Retain this annotated copy with the review correspondence.", lineFont, grey, new XPoint(40, 580));
            }
            DrawFooter(gfx, spec, LetterWidthPt, LetterHeightPt);
        }
    }

    /// <summary>Takes off the queue, and draws, as many rows as two columns hold between top and bottom. When everything left
    /// fits, the columns are evened out. A column always takes at least one row, so the index always ends.</summary>
    private static void DrawIndexColumns(XGraphics gfx, Queue<IndexRow> rows, double top, double bottom, XFont lineFont, XFont numFont, XBrush ink, XBrush grey)
    {
        var room = bottom - top;
        var left = rows.Sum(r => r.Height);
        var firstColumn = room;
        var taken = 0.0;
        foreach (var row in rows)
        {
            taken += row.Height;
            if (taken < left / 2) continue;
            if (taken <= room) firstColumn = taken; // the rest is at most half of it, so it fits too
            break;
        }

        for (var column = 0; column < 2; column++)
        {
            var x = 40 + (column * (IndexColumnWidth + 16));
            var y = top;
            var limit = top + (column == 0 ? firstColumn : room) + 0.001;
            while (rows.Count > 0 && (y == top || y + rows.Peek().Height <= limit))
            {
                var row = rows.Dequeue();
                gfx.DrawString($"{row.Ordinal}.", lineFont, grey, new XPoint(x + 20, y), XStringFormats.TopRight);
                gfx.DrawString(row.Item.DetailNumber, numFont, ink, new XPoint(x + 24, y), XStringFormats.TopLeft);
                for (var i = 0; i < row.Title.Count; i++)
                    gfx.DrawString(row.Title[i], lineFont, ink, new XPoint(x + IndexTitleLeft, y + (i * IndexLineHeight)), XStringFormats.TopLeft);
                y += row.Height;
            }
        }
    }

    /// <param name="spec">The set the page belongs to, or null for a detail on its own.</param>
    private static void DrawDetailPage(PdfDocument document, ReviewSetSpec? spec, ReviewSetItem item, int ordinal, List<PdfArtIssue> issues, TimeZoneInfo? zone)
    {
        XPdfForm? form = null;
        MemoryStream? stream = null;
        if (item.Pdf is { Length: > 0 })
        {
            try
            {
                stream = new MemoryStream(item.Pdf);
                form = XPdfForm.FromStream(stream);
                if (form.PointWidth <= 0 || form.PointHeight <= 0)
                {
                    form.Dispose();
                    form = null;
                }
            }
            catch (Exception ex)
            {
                issues.Add(new PdfArtIssue(item.DetailNumber, ex.Message));
                form?.Dispose();
                form = null;
            }
        }

        var artWidth = form?.PointWidth ?? LetterWidthPt;
        var artHeight = form?.PointHeight ?? 400;
        var pageWidth = Math.Max(artWidth, MinPageWidthPt);

        var footer = spec is null ? 0 : FooterPt;

        // Three bands that share nothing: the header as tall as its title needs, the drawing at its own size, the footer.
        (double Height, Action<XGraphics> Draw) header;
        using (var measure = XGraphics.CreateMeasureContext(new XSize(pageWidth, LetterHeightPt), XGraphicsUnit.Point, XPageDirection.Downwards))
        {
            header = Header(measure, item, spec is null ? "" : $"{ordinal} of {spec.Items.Count}", pageWidth, zone);
        }

        var page = document.AddPage();
        page.Width = XUnit.FromPoint(pageWidth);
        page.Height = XUnit.FromPoint(header.Height + artHeight + footer);

        using (var gfx = XGraphics.FromPdfPage(page))
        {
            // In a set the strip heads the page; on its own a detail carries it right underneath, where one
            // Bluebeam snapshot takes both (Griffin, 16 Dec: "printed at the bottom"; measured: within half an inch of the linework on 619 of 631).
            var artTop = spec is null ? 0 : header.Height;
            var strip = gfx.Save();
            if (spec is null) gfx.TranslateTransform(0, artHeight);
            header.Draw(gfx);
            gfx.Restore(strip);
            if (spec is null) gfx.DrawLine(BandRule, 0, artHeight + 0.5, pageWidth, artHeight + 0.5);
            var box = new XRect((pageWidth - artWidth) / 2, artTop, artWidth, artHeight);
            if (form is not null)
            {
                gfx.DrawImage(form, box);
            }
            else
            {
                DrawPlaceholder(gfx, item, box);
            }

            if (spec is not null) DrawFooter(gfx, spec, pageWidth, page.Height.Point);
        }

        form?.Dispose();
        stream?.Dispose();
    }

    /// <summary>
    /// The strip above (in a set) or under (on its own) a drawing, measured before the page is made so the page can be tall enough for it. A title that fits on
    /// the number's own line, clear of "n of N", goes there; a longer one goes below them over the page's whole width, on as
    /// many lines as it needs. Height is what the strip takes; Draw draws it.
    /// </summary>
    private static (double Height, Action<XGraphics> Draw) Header(XGraphics measure, ReviewSetItem item, string count, double widthPt, TimeZoneInfo? zone)
    {
        var numFont = new XFont("Arial", 12, XFontStyleEx.Bold);
        var titleFont = new XFont("Arial", 10, XFontStyleEx.Regular);
        var metaFont = new XFont("Arial", 8, XFontStyleEx.Regular);
        var drawn = item is { Pdf: not null, CapturedAtUtc: { } captured } ? "drawing " + StandardDetailsWindow.CaptureCaption(captured, zone) : "";
        var meta = string.Join("  ·  ", new[] { Source, drawn, item.Discipline, item.Kind, item.Status }.Where(x => !string.IsNullOrWhiteSpace(x)));

        var beside = Math.Max(120, 10 + measure.MeasureString(item.DetailNumber, numFont).Width + 12);
        var besideWidth = widthPt - 10 - measure.MeasureString(count, metaFont).Width - 12 - beside;
        var fitsBeside = measure.MeasureString(item.Title, titleFont).Width <= besideWidth && measure.MeasureString(meta, metaFont).Width <= besideWidth;
        var textLeft = fitsBeside ? beside : 10;
        var textTop = fitsBeside ? 6.0 : 22;
        var titleLines = fitsBeside ? new[] { item.Title } : CustomPdfSheetComposer.WrapText(measure, item.Title, titleFont, widthPt - 20);
        var metaLines = fitsBeside ? new[] { meta } : CustomPdfSheetComposer.WrapText(measure, meta, metaFont, widthPt - 20);
        var metaTop = textTop + (titleLines.Count * 13) + 1;
        var height = metaTop + (metaLines.Count * 10) + 4;

        return (height, gfx =>
        {
            gfx.DrawRectangle(new XSolidBrush(XColor.FromArgb(255, 238, 241, 244)), 0, 0, widthPt, height);
            gfx.DrawLine(BandRule, 0, height - 0.5, widthPt, height - 0.5);
            var ink = new XSolidBrush(XColor.FromArgb(255, 34, 40, 46));
            var grey = new XSolidBrush(XColor.FromArgb(255, 108, 117, 128));
            gfx.DrawString(item.DetailNumber, numFont, ink, new XPoint(10, 5), XStringFormats.TopLeft);
            gfx.DrawString(count, metaFont, grey, new XPoint(widthPt - 10, 8), XStringFormats.TopRight);
            for (var i = 0; i < titleLines.Count; i++) gfx.DrawString(titleLines[i], titleFont, ink, new XPoint(textLeft, textTop + (i * 13)), XStringFormats.TopLeft);
            for (var i = 0; i < metaLines.Count; i++) gfx.DrawString(metaLines[i], metaFont, grey, new XPoint(textLeft, metaTop + (i * 10)), XStringFormats.TopLeft);
        });
    }

    private static void DrawPlaceholder(XGraphics gfx, ReviewSetItem item, XRect box)
    {
        var pen = new XPen(XColor.FromArgb(180, 145, 153, 163), 0.8);
        var brush = new XSolidBrush(XColor.FromArgb(245, 248, 250, 252));
        gfx.DrawRectangle(pen, brush, new XRect(box.X + 20, box.Y + 20, Math.Max(0, box.Width - 40), Math.Max(0, box.Height - 40)));
        var font = new XFont("Arial", 12, XFontStyleEx.Bold);
        var note = new XFont("Arial", 9.5, XFontStyleEx.Regular);
        var ink = new XSolidBrush(XColor.FromArgb(255, 76, 86, 96));
        gfx.DrawString(item.DetailNumber, font, ink, new XRect(box.X, box.Y + (box.Height / 2) - 16, box.Width, 16), XStringFormats.Center);
        gfx.DrawString("no PDF captured for this detail yet", note, ink, new XRect(box.X, box.Y + (box.Height / 2) + 2, box.Width, 14), XStringFormats.Center);
    }

    /// <summary>The line in the page's last FooterPt points, which no drawing enters.</summary>
    private static void DrawFooter(XGraphics gfx, ReviewSetSpec spec, double widthPt, double heightPt)
    {
        var font = new XFont("Arial", 6.5, XFontStyleEx.Regular);
        var brush = new XSolidBrush(XColor.FromArgb(255, 120, 128, 138));
        gfx.DrawLine(BandRule, 0, heightPt - FooterPt + 0.5, widthPt, heightPt - FooterPt + 0.5);
        // A narrow detail page cannot carry the full line; it keeps the part that matters.
        var text = $"REVIEW SET — {spec.Title} — generated {spec.GeneratedLocal:yyyy-MM-dd} by {spec.AuthorLabel} from the KOR Standard Details store. Not the governed master.";
        if (gfx.MeasureString(text, font).Width > widthPt - 16) text = $"REVIEW SET — not the governed master — {spec.GeneratedLocal:yyyy-MM-dd}";
        gfx.DrawString(text, font, brush, new XRect(8, heightPt - FooterPt + 1, widthPt - 16, FooterPt - 1), XStringFormats.CenterLeft);
    }

    private static string Truncate(string value, int max)
        => string.IsNullOrEmpty(value) || value.Length <= max ? value : value[..(max - 1)] + "…";

    internal static double ToPoints(double millimeters) => millimeters * PointsPerMillimeter;
}
