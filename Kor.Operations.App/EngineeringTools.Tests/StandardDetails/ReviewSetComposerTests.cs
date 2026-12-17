#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Kor.Operations.StandardDetails;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Locks the shape of the on-demand review set: cover/index pages, then exactly one page per detail,
/// each detail page sized to its own stored art plus the header strip; a detail with no stored PDF or
/// a corrupt one still gets a page (placeholder) so the set stays complete and the gap is visible.
///
/// COVERS: page count for small and index-spilling sets; per-page size follows the art; missing and corrupt art degrade to a
/// page, not a throw; an empty set is refused; the printed dates; titles, cover columns and footer each in their own space
/// (ReviewSetLayout).
/// DOES NOT COVER (no rasteriser here): that it looks good. StandardDetailsLiveRenderTests renders the real lists to LOOK at.
/// A same-class fault it would NOT catch: two items with the same DetailNumber, which produce two
/// identical pages and a duplicated index line.
/// </summary>
public sealed class ReviewSetComposerTests
{
    private static byte[] SyntheticPdf(double widthPt, double heightPt)
    {
        using var doc = new PdfDocument();
        var page = doc.AddPage();
        page.Width = XUnit.FromPoint(widthPt);
        page.Height = XUnit.FromPoint(heightPt);
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            gfx.DrawRectangle(new XSolidBrush(XColor.FromArgb(255, 200, 220, 240)), 0, 0, widthPt, heightPt);
        }

        using var ms = new MemoryStream();
        doc.Save(ms, closeStream: false);
        return ms.ToArray();
    }

    private static ReviewSetItem Item(string number, byte[]? pdf, string title = "A DETAIL")
        => new(number, title, "Concrete", "typical", "Approved", pdf, new DateTime(2026, 12, 9, 18, 0, 0, DateTimeKind.Utc));

    private static ReviewSetSpec Spec(params ReviewSetItem[] items)
        => new("Standard Details — Concrete", "Concrete · typical · all", "tester", new DateTime(2026, 9, 8, 0, 0, 0, DateTimeKind.Utc), items);

    [Fact]
    public void One_cover_page_then_one_page_per_detail_sized_to_its_art()
    {
        var bytes = ReviewSetComposer.Build(Spec(
            Item("KOR-D-00001", SyntheticPdf(400, 300)),
            Item("KOR-D-00002", SyntheticPdf(600, 200))));

        using var doc = PdfReader.Open(new MemoryStream(bytes), PdfDocumentOpenMode.Import);
        Assert.Equal(3, doc.PageCount);
        Assert.Equal(400, doc.Pages[1].Width.Point, 1);
        Assert.Equal(50 + 300 + 15, doc.Pages[1].Height.Point, 1);
        Assert.Equal(600, doc.Pages[2].Width.Point, 1);
        Assert.Equal(34 + 200 + 15, doc.Pages[2].Height.Point, 1);

        File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "reviewset_verify.pdf"), bytes);
    }

    [Fact]
    public void Missing_and_corrupt_art_still_get_a_page()
    {
        var result = ReviewSetComposer.BuildWithReport(Spec(
            Item("KOR-D-00001", null),
            Item("KOR-D-00002", new byte[] { 1, 2, 3, 4, 5 }),
            Item("KOR-D-00003", SyntheticPdf(300, 300))));

        Assert.Equal(new[] { "KOR-D-00001", "KOR-D-00002" }, System.Linq.Enumerable.Select(result.ArtIssues, x => x.DetailNumber));
        using var doc = PdfReader.Open(new MemoryStream(result.Pdf), PdfDocumentOpenMode.Import);
        Assert.Equal(4, doc.PageCount);
    }

    [Fact]
    public void A_long_set_spills_its_index_onto_more_cover_pages()
    {
        var items = new List<ReviewSetItem>();
        for (var i = 1; i <= 80; i++)
        {
            items.Add(Item($"KOR-D-{i:00000}", null));
        }

        var bytes = ReviewSetComposer.Build(Spec(items.ToArray()));
        using var doc = PdfReader.Open(new MemoryStream(bytes), PdfDocumentOpenMode.Import);

        Assert.Equal(2 + 80, doc.PageCount); // 22 one-line rows a column above the review block, the rest on the second page
    }

    /// <summary>01:00 UTC on 17 Dec is 17:00 on the 16th, Pacific Standard Time: the cover and every page's footer say so.</summary>
    [Fact]
    public void The_dates_are_the_users_own()
    {
        var spec = Spec(Item("KOR-D-00001", SyntheticPdf(400, 300)), Item("KOR-D-00002", SyntheticPdf(800, 300))) with
        {
            GeneratedUtc = new DateTime(2026, 12, 17, 1, 0, 0, DateTimeKind.Utc),
            Zone = TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time"),
        };
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(ReviewSetComposer.Build(spec));
        foreach (var page in pdf.GetPages())
        {
            Assert.Contains("2026-12-16", page.Text);
            Assert.DoesNotContain("2026-12-17", page.Text);
        }

        var cover = string.Join(" ", pdf.GetPage(1).GetWords());
        Assert.Contains("generated 2026-12-16 17:00 by tester", cover);
    }

    /// <summary>The shapes the real catalogue has, at their worst: a page narrower than its title, a wide one, a title longer
    /// than any page, no drawing, and enough rows to spill the index (ReviewSetLayout says what is and is not checked; the real
    /// catalogue is StandardDetailsLiveRenderTests.The_list_PDF_is_clean_on_the_real_catalogue).</summary>
    [Fact]
    public void Titles_cover_columns_and_footer_keep_their_own_space()
    {
        const string Long = "TYPICAL STEEL BEAM TO STEEL  COLUMN CONNECTION DETAIL UNO";
        var longest = string.Join(" ", System.Linq.Enumerable.Repeat(Long, 4));
        var items = new List<ReviewSetItem>
        {
            Item("KOR-D-00001", SyntheticPdf(60, 300), Long), Item("KOR-D-00002", SyntheticPdf(250, 200), Long),
            Item("KOR-D-00003", SyntheticPdf(250, 200), longest), Item("KOR-D-00004", SyntheticPdf(1400, 300), longest),
            Item("KOR-D-00005", null, longest), Item("KOR-D-00006", SyntheticPdf(560, 30), Long),
        };
        for (var i = 7; i <= 90; i++) items.Add(Item($"KOR-D-{i:00000}", SyntheticPdf(300, 100), i % 3 == 0 ? Long : "STEP"));
        var faults = ReviewSetLayout.Faults(Spec(items.ToArray()));
        Assert.True(faults.Count == 0, $"{faults.Count} fault(s): {string.Join("; ", System.Linq.Enumerable.Take(faults, 20))}");
    }

    /// <summary>Jim, 16 Dec (5-077, 5-078): a detail's own PDF must say which detail it is and where it came from. The strip is
    /// under the drawing, never on it, and the page is the drawing's own size plus the strip.</summary>
    [Theory]
    [InlineData(400, "A DETAIL")]
    [InlineData(60, "TYPICAL STEEL BEAM TO STEEL COLUMN CONNECTION DETAIL UNO")]
    public void A_details_own_pdf_says_its_number_title_source_and_date_under_the_drawing(double width, string title)
    {
        var item = Item("KOR-D-00001", ReviewSetLayout.BlankPdf(width, 300), title) with { CapturedAtUtc = new DateTime(2026, 12, 10, 1, 0, 0, DateTimeKind.Utc) };
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(ReviewSetComposer.BuildSingle(item, TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time")));
        var page = Assert.Single(pdf.GetPages());
        var words = string.Join(" ", page.GetWords());
        Assert.Contains("KOR-D-00001", words);
        Assert.Contains(title, words);
        Assert.Contains("KOR Standard Details", words);
        Assert.Contains("drawing captured 9 Dec 2026", words);
        Assert.DoesNotContain("REVIEW SET", words);
        Assert.DoesNotContain("1 of 1", words);
        Assert.All(page.Letters, letter => Assert.True(letter.GlyphRectangle.Top <= page.Height - 300 && letter.GlyphRectangle.Bottom >= 0, $"'{letter.Value}' is on the drawing or off the page"));
    }

    [Fact]
    public void A_sheet_opens_as_it_is_stored_and_a_page_without_a_drawing_gives_no_drawing_date()
    {
        var art = SyntheticPdf(400, 300);
        Assert.Same(art, StandardDetailsSheetComposer.OwnPage(Item("KOR-D-01632", null), isSheet: true, art, null));
        Assert.NotSame(art, StandardDetailsSheetComposer.OwnPage(Item("KOR-D-00001", null), isSheet: false, art, null));

        using var pdf = UglyToad.PdfPig.PdfDocument.Open(ReviewSetComposer.Build(Spec(Item("KOR-D-00001", null), Item("KOR-D-00002", art))));
        Assert.DoesNotContain("drawing captured", string.Join(" ", pdf.GetPage(2).GetWords()));
        Assert.Contains("drawing captured", string.Join(" ", pdf.GetPage(3).GetWords()));
    }

    [Fact]
    public void A_details_own_pdf_needs_readable_art()
        => Assert.ThrowsAny<Exception>(() => ReviewSetComposer.BuildSingle(Item("KOR-D-00001", new byte[] { 1, 2, 3 })));

    [Fact]
    public void An_empty_set_is_refused()
    {
        Assert.Throws<InvalidOperationException>(() => ReviewSetComposer.Build(Spec()));
    }
}
