#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kor.Operations.StandardDetails;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails
{
    /// <summary>
    /// Locks the Revit-free "Create PDF sheet" output. The composer stamps captured detail PDFs onto a
    /// page laid out exactly as the on-screen canvas — a mm→pt, top-left-origin mapping that is easy to
    /// get subtly wrong (Y flip, scale, letterbox). These assert the invariants the engineer's eye
    /// depends on.
    ///
    /// COVERS: output is a single page of the requested sheet size (in points); a placement with no art
    /// still yields a page (placeholder path, not a throw); a corrupt PDF byte[] degrades to a
    /// placeholder rather than failing the whole sheet.
    /// DOES NOT COVER (by construction — no rasteriser here): that the stamped vector content lands at
    /// the correct pixels or that letterboxing is centred. That is verified by rendering the emitted
    /// PDF (written to %TEMP%\custompdf_verify.pdf) and LOOKING — a code test cannot see position.
    /// </summary>
    public class CustomPdfSheetComposerTests
    {
        private const double SheetWidthMm = 914.4;   // 36"
        private const double SheetHeightMm = 609.6;  // 24"
        private const double PtPerMm = 72.0 / 25.4;

        private static byte[] SyntheticDetailPdf(double widthPt, double heightPt, XColor fill, string label)
        {
            using var doc = new PdfDocument();
            var page = doc.AddPage();
            page.Width = XUnit.FromPoint(widthPt);
            page.Height = XUnit.FromPoint(heightPt);
            using (var gfx = XGraphics.FromPdfPage(page))
            {
                gfx.DrawRectangle(new XSolidBrush(fill), 0, 0, widthPt, heightPt);
                gfx.DrawString(label, new XFont("Arial", 24, XFontStyleEx.Bold), XBrushes.White,
                    new XRect(0, 0, widthPt, heightPt), XStringFormats.Center);
            }

            using var ms = new MemoryStream();
            doc.Save(ms, closeStream: false);
            return ms.ToArray();
        }

        [Fact]
        public void ProjectPdfCarriesDrawingIdentityAndInstructionsTogether()
        {
            var spec = new CustomSheetSpec(SheetWidthMm, SheetHeightMm, "SK-01", "Foundation review", "Ian", DateTime.UtcNow,
                new[] { new CustomSheetPlacementSpec("KOR-D-01004",
                    SyntheticDetailPdf(400, 200, XColors.LightGray, "SOURCE DRAWING"), 20, 20, 200, 100,
                    "Foundation detail", "Coordinate the project dimensions with the marked plan.", "Master view 123 captured 2026-12-07") },
                "31180-01", "Drafting instructions for this project only.");
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(CustomPdfSheetComposer.Build(spec));
            Assert.Equal(2, pdf.NumberOfPages);
            Assert.Contains("KOR-D-01004", pdf.GetPage(1).Text);
            Assert.Contains("31180-01", pdf.GetPage(1).Text);
            var instructions = pdf.GetPage(2).Text;
            Assert.Contains("KOR-D-01004", instructions);
            Assert.Contains("Coordinate the project dimensions", instructions);
            Assert.Contains("Master view 123 captured 2026-12-07", instructions);
            Assert.Contains("do not change the approved office standard", instructions);
        }

        [Fact]
        public void LongProjectInstructionsContinueAcrossPagesWithoutDroppingTheEnd()
        {
            var instructions = string.Join(" ", Enumerable.Range(1, 900).Select(i => $"Instruction{i:D4}"));
            var spec = new CustomSheetSpec(SheetWidthMm, SheetHeightMm, null, "Review", "Ian", DateTime.UtcNow,
                new[] { new CustomSheetPlacementSpec("KOR-D-01004", null, 20, 20, 200, 100, "Detail", instructions) }, "31180-01");
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(CustomPdfSheetComposer.Build(spec));
            Assert.True(pdf.NumberOfPages > 2);
            var text = string.Join(" ", pdf.GetPages().Skip(1).Select(p => p.Text));
            Assert.Contains("Instruction0001", text);
            Assert.Contains("Instruction0900", text);
        }

        /// <summary>15 Dec walk: after 5 pm in Vancouver the PDFs and their names carried tomorrow's (UTC) date. 01:00 UTC on the
        /// 17th is 17:00 on the 16th, Pacific Standard Time. Covers the project panel, the instruction pages, the personal sheet's footer, both
        /// file names and the capture time in the source text. Not covered: the list PDF
        /// (ReviewSetComposerTests), that the two save dialogs use these names, and the default zone (this PC's).</summary>
        [Fact]
        public void DatesOnAProjectPdfAndInItsNameAreTheUsersOwn()
        {
            var pacific = TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");
            var evening = new DateTime(2026, 12, 17, 1, 0, 0, DateTimeKind.Utc);
            var source = SheetComposerWindow.CaptureSource(evening, pacific);
            CustomSheetSpec Spec(string? project) => new(SheetWidthMm, SheetHeightMm, null, "Review", "Ian", evening,
                new[] { new CustomSheetPlacementSpec("KOR-D-01004", null, 20, 20, 200, 100, "Detail", "", source) }, project, Zone: pacific);

            foreach (var (project, pages) in new[] { ("31180-01", 2), ((string?)null, 1) })
            {
                var bytes = CustomPdfSheetComposer.Build(Spec(project));
                File.WriteAllBytes(Path.Combine(Path.GetTempPath(), $"custompdf_date_{project ?? "personal"}.pdf"), bytes);
                using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
                Assert.Equal(pages, pdf.NumberOfPages);
                foreach (var page in pdf.GetPages())
                {
                    Assert.Contains("2026-12-16", page.Text);
                    Assert.DoesNotContain("2026-12-17", page.Text);
                }
            }

            Assert.Equal("KOR catalogue drawing captured 2026-12-16 17:00", source);
            Assert.Equal("No captured drawing", SheetComposerWindow.CaptureSource(null, pacific));
            Assert.Equal("KOR-Custom-Sheet-20261216-170000.pdf", SheetComposerWindow.CustomSheetFileName(evening, pacific));
            Assert.Equal("31180-01-Typical-details-20261216-1700.pdf", SheetComposerWindow.CombinedPdfFileName("31180-01", "Typical details", evening, pacific));
        }

        [Fact]
        public void ProjectPanelCannotCoverADrawing()
        {
            var spec = new CustomSheetSpec(SheetWidthMm, SheetHeightMm, null, "Review", "Ian", DateTime.UtcNow,
                new[] { new CustomSheetPlacementSpec("KOR-D-01004", null, 720, 20, 200, 100) }, "31180-01");
            Assert.Contains("KOR-D-01004", Assert.Throws<InvalidOperationException>(() => CustomPdfSheetComposer.Build(spec)).Message);
        }

        [Fact]
        public void ProjectDrawingCanReachTheBottomOfTheCanvas()
        {
            var spec = new CustomSheetSpec(SheetWidthMm, SheetHeightMm, null, "Review", "Ian", DateTime.UtcNow,
                new[] { new CustomSheetPlacementSpec("KOR-D-01004", null, 20, SheetHeightMm - 100, 200, 100) }, "31180-01");
            Assert.NotEmpty(CustomPdfSheetComposer.Build(spec));
        }

        [Fact]
        public void Build_ProducesOneSheetSizedPage_AndVisualDump()
        {
            var placements = new List<CustomSheetPlacementSpec>
            {
                // A — aspect-matched (400x300 => 1.333), box 300x225mm at top-left. Should FILL the box.
                new("KOR-D-A", SyntheticDetailPdf(400, 300, XColor.FromArgb(255, 200, 40, 40), "A"),
                    LeftMm: 50, TopMm: 40, WidthMm: 300, HeightMm: 225),
                // B — square art (1.0) in a WIDE 300x150mm box (2.0). Should LETTERBOX, centred.
                new("KOR-D-B", SyntheticDetailPdf(300, 300, XColor.FromArgb(255, 40, 150, 60), "B"),
                    LeftMm: 307, TopMm: 230, WidthMm: 300, HeightMm: 150),
                // C — tall art (0.5) matched box 150x300mm at bottom-right. Should FILL.
                new("KOR-D-C", SyntheticDetailPdf(200, 400, XColor.FromArgb(255, 40, 80, 200), "C"),
                    LeftMm: 645, TopMm: 300, WidthMm: 150, HeightMm: 300),
                // D — no art => placeholder box at bottom-left.
                new("KOR-D-D", null, LeftMm: 100, TopMm: 380, WidthMm: 200, HeightMm: 150),
                // E — corrupt bytes => must degrade to placeholder, not throw.
                new("KOR-D-E", new byte[] { 1, 2, 3, 4, 5 }, LeftMm: 380, TopMm: 430, WidthMm: 180, HeightMm: 130),
            };

            var spec = new CustomSheetSpec(
                SheetWidthMm, SheetHeightMm,
                SheetNumber: "SK-01", SheetName: "Verification",
                AuthorLabel: "verify-harness", GeneratedUtc: new DateTime(2026, 9, 4, 0, 0, 0, DateTimeKind.Utc),
                Placements: placements);

            var bytes = CustomPdfSheetComposer.Build(spec);

            Assert.NotNull(bytes);
            Assert.True(bytes.Length > 0);

            using (var ms = new MemoryStream(bytes))
            using (var reopened = PdfReader.Open(ms, PdfDocumentOpenMode.Import))
            {
                Assert.Equal(1, reopened.PageCount);
                var page = reopened.Pages[0];
                Assert.Equal(SheetWidthMm * PtPerMm, page.Width.Point, 1.0);   // 2592 pt (36")
                Assert.Equal(SheetHeightMm * PtPerMm, page.Height.Point, 1.0); // 1728 pt (24")
            }

            // Visual-verification dump — render this and LOOK; a code test cannot judge placement.
            File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "custompdf_verify.pdf"), bytes);
        }

        // ---------------------------------------------------------------- row 10472: Ian's rulings of 22 Dec (#159021), Griffin 3.3 / 3.4

        private static CustomSheetSpec RulingsSheet(string? project, string general = "", string note = "", bool numbered = true)
            => new(SheetWidthMm, SheetHeightMm, "", "Foundations", "Ian", new DateTime(2026, 12, 22, 20, 0, 0, DateTimeKind.Utc), new[]
            {
                new CustomSheetPlacementSpec("KOR-D-01004", SyntheticDetailPdf(400, 200, XColors.LightGray, "ARTONE"), 20, 20, 200, 120,
                    "TYPICAL FOOTING", note, "captured 2026-12-07", SheetDetailNumber: numbered ? 1 : null, JobTitle: numbered ? "FOOTING AT GRID A" : ""),
                new CustomSheetPlacementSpec("KOR-D-01009", SyntheticDetailPdf(400, 200, XColors.Gray, "ARTTWO"), 240, 20, 200, 120,
                    "TYPICAL SLAB EDGE", "", "captured 2026-12-07", SheetDetailNumber: numbered ? 2 : null),
            }, project, general);

        private static UglyToad.PdfPig.Content.Word Word(UglyToad.PdfPig.Content.Page page, string text)
            => Assert.Single(page.GetWords(), w => w.Text == text);

        /// <summary>COMPARES, on the sheet page of a job PDF: under each drawing its sheet detail number and the title printed for the job (the
        /// job's own, else the master's), over it the KOR number at the top left; on the instruction pages number, KOR number and title per
        /// detail, with the master title named where the job has its own; the right-side panel's words as before.
        /// DOES NOT: judge the marker's look (the render is looked at) or the panel's layout.
        /// Same-class fault it would miss: a number printed for the wrong detail when two details share one box.</summary>
        [Fact]
        public void A_job_pdf_prints_each_details_number_and_job_title_under_it_and_its_KOR_number_over_it()
        {
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(CustomPdfSheetComposer.Build(RulingsSheet("31180-01")));
            var sheet = pdf.GetPage(1);
            foreach (var (kor, art, number, titleWord, leftMm) in new[] { ("KOR-D-01004", "ARTONE", "1", "GRID", 20.0), ("KOR-D-01009", "ARTTWO", "2", "SLAB", 240.0) })
            {
                var drawing = Word(sheet, art).BoundingBox;
                var reference = Word(sheet, kor).BoundingBox;
                var title = Word(sheet, titleWord).BoundingBox;
                var marker = sheet.GetWords().Where(w => w.Text == number && w.BoundingBox.Top < drawing.Bottom && Math.Abs(w.BoundingBox.Left - reference.Left) < 40).ToList();
                Assert.True(reference.Bottom > drawing.Top, $"{kor} is not over its drawing");           // PDF y grows upward
                Assert.True(Math.Abs(reference.Left - (leftMm * PtPerMm)) < 3, $"{kor} is not at its box's left ({reference.Left:0} pt)");
                Assert.True(title.Top < drawing.Bottom, $"the title of {kor} is not under its drawing");
                Assert.True(marker.Count == 1, $"detail {number}: {marker.Count} marker numbers under its drawing");
                Assert.True(marker[0].BoundingBox.Right < title.Left, $"detail {number}: the number is not left of its title");
            }

            Assert.Contains("FOOTING AT GRID A", string.Join(" ", sheet.GetWords().Select(w => w.Text)));
            Assert.DoesNotContain("TYPICAL FOOTING", string.Join(" ", sheet.GetWords().Select(w => w.Text))); // the job's title is the one printed
            Assert.Contains("TYPICAL SLAB EDGE", string.Join(" ", sheet.GetWords().Select(w => w.Text)));     // no job title: the master's
            foreach (var kept in new[] { "KOR STRUCTURAL", "PROJECT DETAIL INSTRUCTIONS", "PROJECT 31180-01", "Prepared by Ian", "UNCONTROLLED WORKING COPY" })
                Assert.Contains(kept, string.Join(" ", sheet.GetWords().Select(w => w.Text)));

            var pages = string.Join(" ", Enumerable.Range(2, pdf.NumberOfPages - 1).SelectMany(n => pdf.GetPage(n).GetWords()).Select(w => w.Text));
            Assert.Contains("1. KOR-D-01004 — FOOTING AT GRID A", pages);
            Assert.Contains("Title for this job. Master title: TYPICAL FOOTING", pages);
            Assert.Contains("2. KOR-D-01009 — TYPICAL SLAB EDGE", pages);
            Assert.True(pages.IndexOf("1. KOR-D-01004", StringComparison.Ordinal) < pages.IndexOf("2. KOR-D-01009", StringComparison.Ordinal));
        }

        /// <summary>Item 6: a one-off PDF sheet (no Project #) prints each detail's KOR number and marker, and what was typed for the drafter
        /// is printed on instruction pages - not left out; with nothing typed it stays one page.</summary>
        [Theory]
        [InlineData("", "", 1)]
        [InlineData("Use 25 MPa throughout.", "", 2)]
        [InlineData("", "Bars to suit the schedule.", 2)]
        public void A_one_off_pdf_prints_the_KOR_numbers_and_never_drops_what_was_typed(string general, string note, int pageCount)
        {
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(CustomPdfSheetComposer.Build(RulingsSheet(null, general, note)));
            Assert.Equal(pageCount, pdf.NumberOfPages);
            var sheet = string.Join(" ", pdf.GetPage(1).GetWords().Select(w => w.Text));
            Assert.Contains("KOR-D-01004", sheet);
            Assert.Contains("KOR-D-01009", sheet);
            Assert.Contains("FOOTING AT GRID A", sheet);
            Assert.DoesNotContain("PROJECT DETAIL INSTRUCTIONS", sheet); // no panel on a one-off sheet, as before
            Assert.Equal(note.Length > 0, sheet.Contains("Project changes: see instructions"));
            if (pageCount == 1) return;
            var pages = string.Join(" ", pdf.GetPage(2).GetWords().Select(w => w.Text));
            if (general.Length > 0) Assert.Contains(general, pages);
            if (note.Length > 0) Assert.Contains("Requested project changes: " + note, pages);
            Assert.Contains("1. KOR-D-01004 — FOOTING AT GRID A", pages);
            Assert.DoesNotContain("null", pages);
        }

        /// <summary>An office standard sheet's details are not numbered: no marker under them, and the drawing keeps the room.</summary>
        [Fact]
        public void A_detail_with_no_sheet_number_has_no_marker()
        {
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(CustomPdfSheetComposer.Build(RulingsSheet("office", numbered: false)));
            var words = pdf.GetPage(1).GetWords().Select(w => w.Text).ToList();
            Assert.DoesNotContain("TYPICAL", words);   // a title is printed only in a marker
            Assert.Contains("KOR-D-01004", words);
            var box = new XRect(0, 0, 300, 200);
            Assert.Equal(200 - CustomPdfSheetComposer.ReferenceStripPt, CustomPdfSheetComposer.ArtBox(box, numbered: false).Height);
            Assert.Equal(200 - CustomPdfSheetComposer.ReferenceStripPt - CustomPdfSheetComposer.MarkerStripPt, CustomPdfSheetComposer.ArtBox(box, numbered: true).Height);
        }

        /// <summary>Cold look 22 Dec: an office standard sheet printed by itself (no project, not numbered) is as it was before row 10472 -
        /// no KOR number strip over a viewport, the drawing in its whole box; and a marker never leaves a small detail's own box.</summary>
        [Fact]
        public void An_office_sheets_own_print_is_unchanged_and_a_marker_stays_in_a_small_box()
        {
            using (var office = UglyToad.PdfPig.PdfDocument.Open(CustomPdfSheetComposer.Build(RulingsSheet(null, numbered: false))))
            {
                Assert.Equal(1, office.NumberOfPages);
                Assert.DoesNotContain("KOR-D-01004", office.GetPage(1).GetWords().Select(w => w.Text));
                Assert.Contains("ARTONE", office.GetPage(1).GetWords().Select(w => w.Text));
            }

            var whole = new XRect(0, 0, 300, 200);
            Assert.Equal(whole, CustomPdfSheetComposer.ArtBox(whole, numbered: false, referenced: false));

            var small = new CustomSheetSpec(SheetWidthMm, SheetHeightMm, "", "Small", "Ian", DateTime.UtcNow, new[]
            {
                new CustomSheetPlacementSpec("KOR-D-01004", SyntheticDetailPdf(400, 200, XColors.LightGray, "ARTONE"), 20, 20, 60, 20, "TYPICAL FOOTING", SheetDetailNumber: 1),
            });
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(CustomPdfSheetComposer.Build(small));
            var title = Word(pdf.GetPage(1), "FOOTING").BoundingBox;
            var boxBottom = (SheetHeightMm - 40) * PtPerMm; // PDF y grows upward: the box is 20 mm down and 20 mm high
            Assert.True(title.Bottom >= boxBottom - 1, $"the marker's title is {boxBottom - title.Bottom:0.#} pt under its detail's box");

            // Review 6421: a short box still shows its drawing - at least 0.6 of the box's height, where a fixed 74 pt of strips left 1 pt.
            // 45 mm wide is the composer's least width; a 2:1 detail is then 22.5 mm (64 pt) high.
            var least = new XRect(0, 0, 45 * PtPerMm, 22.5 * PtPerMm);
            Assert.Equal(least.Height * CustomPdfSheetComposer.LeastDrawingShare, CustomPdfSheetComposer.ArtBox(least, numbered: true).Height, 3);
            Assert.True(CustomPdfSheetComposer.ArtBox(least, numbered: false).Height >= least.Height - CustomPdfSheetComposer.ReferenceStripPt, "a job sheet's short box lost drawing it had before");
            var art = Word(pdf.GetPage(1), "ARTONE").BoundingBox;
            Assert.True(art.Height > 1.5, $"the drawing in a 20 mm box is {art.Height:0.##} pt high: it has vanished");
        }

        /// <summary>Review 6424: where a detail has no stored drawing its placeholder (nearly opaque) is painted FIRST, and the KOR number,
        /// the marker's number and its title after it - in a short box they sit over the placeholder and must not be under it. Read as
        /// the order the page's letters are drawn in (covered text is still extracted, so its presence alone proves nothing).
        /// DOES NOT: measure the fill's opacity or look at the page (the short box is in the pictures looked at).</summary>
        [Theory]
        [InlineData(22.5)]
        [InlineData(120)]
        public void A_placeholder_is_painted_before_the_number_and_the_marker(double heightMm)
        {
            var spec = new CustomSheetSpec(SheetWidthMm, SheetHeightMm, "", "No art", "Ian", DateTime.UtcNow, new[]
            {
                new CustomSheetPlacementSpec("KOR-D-01004", null, 20, 20, 45, heightMm, "TYPICAL FOOTING", SheetDetailNumber: 7, JobTitle: "MARKERTITLE"),
            }, "31180-01");
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(CustomPdfSheetComposer.Build(spec));
            var drawn = string.Concat(pdf.GetPage(1).Letters.Select(l => l.Value));
            var placeholder = drawn.IndexOf("captured", StringComparison.Ordinal);
            Assert.True(placeholder >= 0, "the placeholder's words are not on the page");
            Assert.True(drawn.IndexOf("MARKERTITLE", StringComparison.Ordinal) > placeholder, "the marker's title is drawn before the placeholder that covers it");
            Assert.True(drawn.LastIndexOf("KOR-D-01004", StringComparison.Ordinal) > placeholder, "the KOR number is drawn before the placeholder that covers it");
            Assert.True(drawn.IndexOf("7MARKERTITLE", StringComparison.Ordinal) > placeholder, "the marker's number is drawn before the placeholder that covers it");
        }

        /// <summary>The title rule the list, the save and the PDF share: empty or the master's own words = no job title.</summary>
        [Theory]
        [InlineData("", "TYPICAL FOOTING", null)]
        [InlineData("   ", "TYPICAL FOOTING", null)]
        [InlineData(" TYPICAL FOOTING ", "TYPICAL FOOTING", null)]
        [InlineData("typical footing", "TYPICAL FOOTING", "typical footing")]
        [InlineData("  FOOTING AT GRID A ", "TYPICAL FOOTING", "FOOTING AT GRID A")]
        public void A_job_title_is_kept_only_when_it_differs_from_the_masters(string typed, string master, string? stored)
        {
            Assert.Equal(stored, JobSheetTitle.Stored(typed, master));
            Assert.Equal(stored ?? master, JobSheetTitle.Shown(master, stored));
        }
    }
}
