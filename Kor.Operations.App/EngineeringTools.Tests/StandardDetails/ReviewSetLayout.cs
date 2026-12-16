using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Kor.Operations.StandardDetails;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Reads a FINISHED list PDF and names every place its own words are rough (row 9677, 15 Dec walk: titles cut or run into
/// "n of 28", the cover's columns overlapping, the footer printed over the drawing).
///
/// COVERS, on every page: a letter of ours outside the page; two letters of ours overlapping by more than a quarter of the
/// smaller (less is kerning); a letter of ours inside the drawing's rectangle as built (read off the page's own content stream); a detail number or title not there in
/// full, on its page or in the index. Our letters are read from a twin of the set with blank drawings of the same sizes,
/// since a drawing's own words may lawfully overlap.
/// DOES NOT COVER: whether it looks good (StandardDetailsLiveRenderTests renders pages to look at), colours, the header
/// rule and band, or anything inside the drawing. A stored PDF that cannot be read throws here
/// (the composer gives it a placeholder page: ReviewSetComposerTests). A same-class fault it would NOT catch: a title printed too small to read.
/// </summary>
internal static class ReviewSetLayout
{
    internal static List<string> Faults(ReviewSetSpec spec)
    {
        var sizes = spec.Items.Select(x => ArtSize(x.Pdf)).ToList();
        var twin = spec with
        {
            Items = spec.Items.Select((x, i) => x with { Pdf = sizes[i] is { } s ? BlankPdf(s.Width, s.Height) : null }).ToList(),
        };
        var real = ReviewSetComposer.BuildWithReport(spec).Pdf;
        var faults = new List<string>();
        using var words = UglyToad.PdfPig.PdfDocument.Open(ReviewSetComposer.Build(twin));
        using var built = PdfReader.Open(new MemoryStream(real), PdfDocumentOpenMode.Modify);
        if (words.NumberOfPages != built.PageCount) return new List<string> { $"the twin has {words.NumberOfPages} pages, the set {built.PageCount}" };

        var coverPages = built.PageCount - spec.Items.Count;
        var index = new StringBuilder();
        for (var p = 0; p < built.PageCount; p++)
        {
            var page = words.GetPage(p + 1);
            var name = p < coverPages ? $"cover {p + 1}" : spec.Items[p - coverPages].DetailNumber;
            var letters = page.Letters.Where(l => !string.IsNullOrWhiteSpace(l.Value) && l.GlyphRectangle.Width > 0).ToList();
            var text = Bare(string.Concat(page.Letters.Select(l => l.Value)));
            var outside = letters.Count(l => l.GlyphRectangle.Left < 0 || l.GlyphRectangle.Bottom < 0
                                             || l.GlyphRectangle.Right > page.Width || l.GlyphRectangle.Top > page.Height);
            if (outside > 0) faults.Add($"{name}: {outside} letter(s) outside the page");
            var collided = Collisions(letters.Select(l => Box(l.GlyphRectangle)).ToList());
            if (collided > 0) faults.Add($"{name}: {collided} pair(s) of letters on top of each other");
            if (p < coverPages) { index.Append(text); continue; }

            var item = spec.Items[p - coverPages];
            if (!text.Contains(Bare(item.DetailNumber)) || !text.Contains(Bare(item.Title))) faults.Add($"{name}: number or title not in full on its page");
            if (sizes[p - coverPages] is null) continue;
            var drawing = DrawingOn(built.Pages[p]);
            if (drawing is not { } art) { faults.Add($"{name}: no drawing on its page"); continue; }
            var over = letters.Count(l => Area(XRect.Intersect(Box(l.GlyphRectangle), art)) > 0.01);
            if (over > 0) faults.Add($"{name}: {over} letter(s) over the drawing");
            if (art.Left < -0.01 || art.Top < -0.01 || art.Right > page.Width + 0.01 || art.Bottom > page.Height + 0.01) faults.Add($"{name}: the drawing leaves the page");
        }

        var all = index.ToString();
        faults.AddRange(spec.Items.Where(x => !all.Contains(Bare(x.DetailNumber) + Bare(x.Title))).Select(x => $"index: {x.DetailNumber} not listed in full"));
        return faults;
    }

    /// <summary>One page of a PDF as its own one-page PDF, for CapturedDetailPdf's renderer.</summary>
    internal static byte[] SinglePage(byte[] pdf, int index)
    {
        using var source = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import);
        using var single = new PdfDocument();
        single.AddPage(source.Pages[index]);
        using var ms = new MemoryStream();
        single.Save(ms, closeStream: false);
        return ms.ToArray();
    }

    internal static XSize? ArtSize(byte[]? pdf)
    {
        if (pdf is not { Length: > 0 }) return null;
        using var form = XPdfForm.FromStream(new MemoryStream(CapturedDetailPdf.Normalize(pdf)));
        return new XSize(form.PointWidth, form.PointHeight);
    }

    internal static byte[] BlankPdf(double widthPt, double heightPt)
    {
        using var doc = new PdfDocument();
        var page = doc.AddPage();
        page.Width = XUnit.FromPoint(widthPt);
        page.Height = XUnit.FromPoint(heightPt);
        using (XGraphics.FromPdfPage(page)) { }
        using var ms = new MemoryStream();
        doc.Save(ms, closeStream: false);
        return ms.ToArray();
    }

    // In content order a wrapped title is still one run of letters once the blanks are out.
    private static string Bare(string text) => Regex.Replace(text, @"\s+", "");

    // PdfPig's rectangles, bottom-left origin, as XRect (Top is then the LOWER edge; only overlaps are asked of it).
    private static XRect Box(UglyToad.PdfPig.Core.PdfRectangle r) => new(new XPoint(r.Left, r.Bottom), new XPoint(r.Right, r.Top));

    private static double Area(XRect r) => r.IsEmpty ? 0 : r.Width * r.Height;

    // Neighbouring letters of one word may touch by a hair (kerning): a collision covers a quarter of the smaller letter.
    private static int Collisions(List<XRect> boxes)
    {
        var sorted = boxes.OrderBy(b => b.Left).ToList();
        var found = 0;
        for (var i = 0; i < sorted.Count; i++)
            for (var j = i + 1; j < sorted.Count && sorted[j].Left < sorted[i].Right; j++)
                if (Area(XRect.Intersect(sorted[i], sorted[j])) > 0.25 * Math.Min(Area(sorted[i]), Area(sorted[j]))) found++;
        return found;
    }

    /// <summary>The rectangle the drawing really lands in: its form's box through every cm in force at its Do.</summary>
    private static XRect? DrawingOn(PdfPage page)
    {
        var content = Encoding.Latin1.GetString(page.Contents.CreateSingleContent().Stream.UnfilteredValue);
        var forms = page.Elements.GetDictionary("/Resources")?.Elements.GetDictionary("/XObject");
        var current = XMatrix.Identity;
        var saved = new Stack<XMatrix>();
        const string Number = @"[-+]?[0-9]*\.?[0-9]+";
        foreach (Match m in Regex.Matches(content, @"\((?:\\.|[^\\)])*\)|(?<![^\s])(?:(?<cm>(?:" + Number + @"\s+){6})cm|(?<save>q)|(?<restore>Q)|(?<form>/\S+)\s+Do)(?![^\s])"))
        {
            if (m.Groups["save"].Success) saved.Push(current);
            else if (m.Groups["restore"].Success) current = saved.Pop();
            else if (m.Groups["cm"].Success)
            {
                var n = Regex.Matches(m.Groups["cm"].Value, Number).Select(x => double.Parse(x.Value, CultureInfo.InvariantCulture)).ToArray();
                current = XMatrix.Multiply(new XMatrix(n[0], n[1], n[2], n[3], n[4], n[5]), current);
            }
            else if (m.Groups["form"].Success)
            {
                var box = forms?.Elements.GetDictionary(m.Groups["form"].Value)?.Elements.GetRectangle("/BBox");
                if (box is null) return null;
                return new XRect(current.Transform(new XPoint(box.X1, box.Y1)), current.Transform(new XPoint(box.X2, box.Y2)));
            }
        }

        return null;
    }
}
