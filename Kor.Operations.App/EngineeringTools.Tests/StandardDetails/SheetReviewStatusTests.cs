#nullable enable
using System.IO;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// F07 (audit 18 Dec), the app half (db 209 is the database half): a sheet's status is its ReviewStatus, never IsPlaceable; a rejected
/// detail or sheet says so on screen and on its Open PDF page.
/// COVERS: the label of a sheet row for each ReviewStatus (an approved sheet with IsPlaceable 0 reads Approved, not Held); a detail's
/// label is unchanged; Open PDF's page of a rejected sheet and of a rejected detail carries REJECTED across it, and an approved one
/// does not.
/// DOES NOT COVER: the SQL read of ReviewStatus (needs db 209 live: a release gate), the list's binding of the words.
/// A same-class fault it would NOT catch: a Make PDF set of picks (ReviewSetComposer) - its pages carry the status in the strip only.
/// </summary>
public sealed class SheetReviewStatusTests
{
    private static PaletteDetailRow Sheet(string? reviewStatus, string confidence = "human-confirmed")
        => new("KOR-D-02001", "D1.01 TYPICAL", "", "sheet", true, "Concrete", confidence, IsPlaceable: false, VariantsDiverge: false, 1, null, reviewStatus);

    [Theory]
    [InlineData("Approved", "Approved")]
    [InlineData("Held", "Held")]
    [InlineData("Rejected", "Rejected")]
    [InlineData("Pending", "Pending")]
    [InlineData(null, "Pending")]
    public void A_sheet_reads_its_own_review_status_never_IsPlaceable(string? reviewStatus, string label)
        => Assert.Equal(label, StandardDetailsWindow.DetailStatusLabel(Sheet(reviewStatus)));

    [Fact]
    public void A_detail_still_reads_its_confidence_and_placeability()
    {
        Assert.Equal("Approved", StandardDetailsWindow.DetailStatusLabel(new PaletteDetailRow("KOR-D-00001", "T", "", "typical", false, "", "human-confirmed", true, false, 1)));
        Assert.Equal("Rejected", StandardDetailsWindow.DetailStatusLabel(new PaletteDetailRow("KOR-D-00001", "T", "", "typical", false, "", "rejected", false, false, 1)));
    }

    private static byte[] OnePage()
    {
        using var doc = new PdfSharp.Pdf.PdfDocument();
        var page = doc.AddPage();
        page.Width = PdfSharp.Drawing.XUnit.FromPoint(600);
        page.Height = PdfSharp.Drawing.XUnit.FromPoint(400);
        using (var gfx = PdfSharp.Drawing.XGraphics.FromPdfPage(page))
            gfx.DrawRectangle(PdfSharp.Drawing.XBrushes.Black, 10, 10, 50, 20);
        using var ms = new MemoryStream();
        doc.Save(ms, closeStream: false);
        return ms.ToArray();
    }

    private static string TextOf(byte[] pdf)
    {
        using var doc = UglyToad.PdfPig.PdfDocument.Open(pdf);
        return doc.GetPage(1).Text;
    }

    [Theory]
    [InlineData("Rejected", true)]
    [InlineData("Rejected: not a standard", true)]
    [InlineData("Approved", false)]
    [InlineData("", false)]
    public void Open_PDF_of_a_sheet_is_marked_rejected_only_when_it_is(string status, bool marked)
    {
        var item = new ReviewSetItem("KOR-D-02001", "D1.01 TYPICAL", "Concrete", "sheet", status, null);
        var text = TextOf(StandardDetailsSheetComposer.OwnPage(item, isSheet: true, OnePage(), null));
        Assert.Equal(marked, text.Contains("REJECTED"));
    }

    [Fact]
    public void Open_PDF_of_a_rejected_detail_is_marked_rejected()
    {
        var item = new ReviewSetItem("KOR-D-00001", "TYPICAL", "Concrete", "typical", "Rejected: not a standard", null);
        Assert.Contains("REJECTED", TextOf(StandardDetailsSheetComposer.OwnPage(item, isSheet: false, OnePage(), null)));
    }
}
