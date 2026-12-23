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
    ///
    /// A JOB sheet's page (22 Dec, the tests from "row 10472" down): the KOR number over each drawing and the marker under it, by the
    /// rectangles of their words and the order the page's letters are painted in; one table test runs office print / job sheet x tall /
    /// short box x stored drawing / none. Each of those tests names what it compares and what it does not. None of them reads pixels:
    /// the PDFs they write (%TEMP%\custompdf_*.pdf) are rendered (pdftoppm) and looked at when the page's look changes.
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
        /// 17th is 17:00 on the 16th, Pacific Standard Time. Covers the project panel, the instruction pages, the footer of a sheet with no Project # (an office sheet's own print), both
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
                File.WriteAllBytes(Path.Combine(Path.GetTempPath(), $"custompdf_date_{project ?? "office"}.pdf"), bytes);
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
        /// job's own, else the master's), over it the KOR number at the fitted drawing's left edge (ledger row 17; until then the box's); on the instruction pages number, KOR number and title per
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
                var fitted = Fitted(leftMm, 20, 200, 120, 400, 200, numbered: true); // 17 pt in from the box's left: the box is wider than the drawing
                Assert.True(Math.Abs(reference.Left - fitted.Left) < 3, $"{kor} is not at its fitted drawing's left ({reference.Left:0} pt, the drawing {fitted.Left:0} pt)");
                Assert.True(fitted.Left - (leftMm * PtPerMm) > 10, "the case is wrong: the drawing fills its box's width, so it cannot tell the drawing's edge from the box's");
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

        /// <summary>Ian 22 Dec (Griffin 3.1): every sheet an engineer makes names its job, so the one-off PDF is gone. The print with no
        /// Project # is an office standard sheet's own, which carries nothing for a drafter: words typed for one are refused there with the
        /// save's own message - never left out without a word (the fault item 6 of the rulings closed) - and it has no instruction pages.
        /// DOES NOT: prove the window never asks for such a print (ComposeGuideWindowTests does: Create PDF sheet refuses first).</summary>
        [Theory]
        [InlineData("Use 25 MPa throughout.", "")]
        [InlineData("", "Bars to suit the schedule.")]
        public void Words_for_the_drafter_on_a_sheet_with_no_project_number_are_refused_not_dropped(string general, string note)
        {
            var refused = Assert.Throws<InvalidOperationException>(() => CustomPdfSheetComposer.Build(RulingsSheet(null, general, note)));
            Assert.Equal("Enter the Project # first.", refused.Message);
            Assert.Equal(CustomPdfSheetComposer.ProjectNumberFirst, refused.Message);
            Assert.False(CustomPdfSheetComposer.PrintsInstructionPages(RulingsSheet(null)));
            Assert.True(CustomPdfSheetComposer.PrintsInstructionPages(RulingsSheet("31180-01")));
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

            // A numbered detail is on a JOB's sheet, so this one names its job (ledger row 19: it had no Project #, a sheet the window
            // can no longer make - and one that would print the marker with no KOR number over the drawing).
            var small = new CustomSheetSpec(SheetWidthMm, SheetHeightMm, "", "Small", "Ian", DateTime.UtcNow, new[]
            {
                new CustomSheetPlacementSpec("KOR-D-01004", SyntheticDetailPdf(400, 200, XColors.LightGray, "ARTONE"), 20, 20, 60, 20, "TYPICAL FOOTING", SheetDetailNumber: 1),
            }, "31180-01");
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
            var drawn = string.Concat(pdf.GetPage(1).Letters.Select(l => l.Value)).Replace(" ", ""); // a short box's marker is one line: "7  MARKERTITLE"
            var placeholder = drawn.IndexOf("captured", StringComparison.Ordinal);
            Assert.True(placeholder >= 0, "the placeholder's words are not on the page");
            Assert.True(drawn.IndexOf("MARKERTITLE", StringComparison.Ordinal) > placeholder, "the marker's title is drawn before the placeholder that covers it");
            Assert.True(drawn.LastIndexOf("KOR-D-01004", StringComparison.Ordinal) > placeholder, "the KOR number is drawn before the placeholder that covers it");
            Assert.True(drawn.IndexOf("7MARKERTITLE", StringComparison.Ordinal) > placeholder, "the marker's number is drawn before the placeholder that covers it");
        }

        // ---------------------------------------------------------------- cleanup before V42 (ledger rows 15, 16, 17, 19)

        private static readonly DateTime Fixed = new(2026, 12, 22, 20, 0, 0, DateTimeKind.Utc);

        private static byte[] Dump(string name, byte[] pdf)
        {
            File.WriteAllBytes(Path.Combine(Path.GetTempPath(), name), pdf); // rendered and looked at: a test cannot judge a page's look
            return pdf;
        }

        private static string DrawnOrder(UglyToad.PdfPig.Content.Page page) => string.Concat(page.Letters.Select(l => l.Value));

        /// <summary>The one word with this text in the sheet's drawing area - left of a job sheet's 185 mm panel, whose own words
        /// ("Project", "instructions") would otherwise be counted with a detail's.</summary>
        private static UglyToad.PdfPig.Content.Word Drawn(UglyToad.PdfPig.Content.Page page, string text)
            => Assert.Single(page.GetWords(), w => w.Text == text && w.BoundingBox.Left < (SheetWidthMm - 185) * PtPerMm);

        /// <summary>Where the composer fits a drawing of the given size in a placement's box: page points, y DOWN from the top as the
        /// composer lays out. Worked out here, not asked of the composer, so a wrong fit there is not copied. Not for a drawing within 2 %
        /// of its box's shape (the composer stretches that one to the box).</summary>
        private static XRect Fitted(double leftMm, double topMm, double widthMm, double heightMm, double artWidth, double artHeight, bool numbered, bool referenced = true, bool pointed = false)
        {
            var box = CustomPdfSheetComposer.ArtBox(new XRect(leftMm * PtPerMm, topMm * PtPerMm, widthMm * PtPerMm, heightMm * PtPerMm), numbered, referenced, pointed);
            var scale = Math.Min(box.Width / artWidth, box.Height / artHeight);
            return new XRect(box.X + ((box.Width - (artWidth * scale)) / 2), box.Y + ((box.Height - (artHeight * scale)) / 2), artWidth * scale, artHeight * scale);
        }

        /// <summary>A word's rectangle with y DOWN from the top of the sheet page (PdfPig's y grows upward).</summary>
        private static XRect Down(UglyToad.PdfPig.Core.PdfRectangle r)
            => new(r.Left, (SheetHeightMm * PtPerMm) - r.Top, r.Width, r.Height);

        private static bool Overlap(XRect a, XRect b)
            => a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

        /// <summary>Ledger row 15 (reviews 6428-6432): a job's copy of an office sheet keeps the master's boxes, and they may overlap. Each
        /// detail was painted whole in turn, so a LATER detail's drawing (or its nearly opaque placeholder) went over an EARLIER detail's
        /// marker or KOR number. Now every drawing is painted first, then every number and marker.
        /// COMPARES: that the case is a real cover (detail 1's marker title lies inside detail 2's drawing, detail 2's inside detail 3's
        /// placeholder - by rectangle), and the order the page's letters are painted in: the last letter of any drawing or placeholder
        /// comes before the first letter of any KOR number, marker number or marker title. Covered text is still extracted, so its
        /// presence alone proves nothing.
        /// DOES NOT: read the order of the marker's circle and line (not letters; they are painted with the marker's letters, in one
        /// routine), look at the page (custompdf_overlap.pdf is rendered and looked at), or cover an office sheet's own print (no numbers).
        /// Same-class fault it would miss: one detail's KOR number or marker printed over ANOTHER detail's number or marker (both are
        /// labels, painted in list order), and a label under the white project panel.</summary>
        [Fact]
        public void Every_drawing_on_a_sheet_is_painted_before_any_KOR_number_or_marker()
        {
            var spec = new CustomSheetSpec(SheetWidthMm, SheetHeightMm, "", "Overlap", "Ian", Fixed, new[]
            {
                new CustomSheetPlacementSpec("KOR-D-01004", SyntheticDetailPdf(400, 200, XColors.LightGray, "ARTONE"), 20, 20, 200, 120,
                    "TYPICAL FOOTING", KeptAsSaved: true, SheetDetailNumber: 1, JobTitle: "TITLEONE"),
                new CustomSheetPlacementSpec("KOR-D-01009", SyntheticDetailPdf(400, 200, XColors.Gray, "ARTTWO"), 20, 105, 200, 120,
                    "TYPICAL SLAB EDGE", KeptAsSaved: true, SheetDetailNumber: 2, JobTitle: "TITLETWO"),
                new CustomSheetPlacementSpec("KOR-D-01012", null, 20, 200, 200, 120,
                    "TYPICAL WALL", KeptAsSaved: true, SheetDetailNumber: 3, JobTitle: "TITLETHREE"),
            }, "31180-01");
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(Dump("custompdf_overlap.pdf", CustomPdfSheetComposer.Build(spec)));
            var sheet = pdf.GetPage(1);

            // The case covers: an earlier detail's marker lies inside a later detail's drawing.
            var second = Fitted(20, 105, 200, 120, 400, 200, numbered: true);
            var third = CustomPdfSheetComposer.ArtBox(new XRect(20 * PtPerMm, 200 * PtPerMm, 200 * PtPerMm, 120 * PtPerMm), numbered: true);
            Assert.True(Overlap(Down(Word(sheet, "TITLEONE").BoundingBox), second), "the case is wrong: detail 2's drawing does not lie over detail 1's marker");
            Assert.True(Overlap(Down(Word(sheet, "TITLETWO").BoundingBox), third), "the case is wrong: detail 3's placeholder does not lie over detail 2's marker");

            var drawn = DrawnOrder(sheet);
            var lastDrawing = new[] { "ARTONE", "ARTTWO", "captured" }.Max(art => drawn.LastIndexOf(art, StringComparison.Ordinal));
            Assert.All(new[] { "ARTONE", "ARTTWO", "captured" }, art => Assert.True(drawn.Contains(art, StringComparison.Ordinal), $"{art} is not on the page"));
            foreach (var label in new[] { "KOR-D-01004", "KOR-D-01009", "1TITLEONE", "2TITLETWO", "3TITLETHREE" })
            {
                var at = drawn.IndexOf(label, StringComparison.Ordinal);
                Assert.True(at >= 0, $"{label} is not on the page");
                Assert.True(at > lastDrawing, $"{label} is painted before a drawing that can cover it (letter {at}, the last drawing ends at {lastDrawing})");
            }

            // The third detail's KOR number is printed twice: in its placeholder, and over it as every detail's is.
            Assert.True(drawn.LastIndexOf("KOR-D-01012", StringComparison.Ordinal) > lastDrawing, "KOR-D-01012 over its placeholder is painted before a drawing that can cover it");
        }

        /// <summary>Ledger row 17 (rulings minor 8, cold look B12): the KOR number printed at its BOX's top left corner, however the drawing
        /// was fitted - 45 mm above a wide drawing in a tall box, far left of a tall drawing in a wide box - while the marker under the
        /// drawing already followed the fitted drawing. Now the number sits over the drawing as fitted, at its left edge, as the marker
        /// sits under it; in a box too narrow for that it stays inside the box.
        /// COMPARES: the number's left edge against the fitted drawing's left (worked out here), how far its foot is above the drawing's
        /// top, that "Project changes: see instructions" starts where the number does, and that both stay inside the box's width.
        /// DOES NOT: judge the look (custompdf_fitted_*.pdf are rendered and looked at); a drawing within 2 % of its box's shape.
        /// Same-class fault it would miss: a captured drawing with blank paper round its linework - the edge is the drawing's page, not its ink.</summary>
        [Theory]
        [InlineData("wide", 400, 100, 100, 120)]  // a wide drawing in a tall box: blank above and below it
        [InlineData("tall", 100, 400, 200, 60)]   // a tall drawing in a wide box: blank left and right of it
        [InlineData("narrow", 100, 400, 45, 60)]  // the same in the narrowest box: no room for the number right of the drawing's left edge
        public void The_KOR_number_sits_over_the_fitted_drawing_at_its_left_edge(string name, double artWidth, double artHeight, double widthMm, double heightMm)
        {
            var spec = new CustomSheetSpec(SheetWidthMm, SheetHeightMm, "", "Fitted", "Ian", Fixed, new[]
            {
                new CustomSheetPlacementSpec("KOR-D-01004", SyntheticDetailPdf(artWidth, artHeight, XColors.LightGray, "ART"), 20, 20, widthMm, heightMm,
                    "TYPICAL FOOTING", "Bars to suit.", SheetDetailNumber: 1),
            }, "31180-01");
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(Dump($"custompdf_fitted_{name}.pdf", CustomPdfSheetComposer.Build(spec)));
            var sheet = pdf.GetPage(1);
            var art = Fitted(20, 20, widthMm, heightMm, artWidth, artHeight, numbered: true, pointed: true);
            var number = Down(Drawn(sheet, "KOR-D-01004").BoundingBox);
            var note = Down(Drawn(sheet, "Project").BoundingBox);
            var noteEnd = Down(Drawn(sheet, "instructions").BoundingBox);
            var boxLeft = 20 * PtPerMm;
            var boxRight = (20 + widthMm) * PtPerMm;

            Assert.True(number.Left >= boxLeft - 1 && noteEnd.Right <= boxRight + 1 && number.Right <= boxRight + 1,
                $"the number or its note leaves the box's width: number {number.Left:0}-{number.Right:0}, note to {noteEnd.Right:0}, box {boxLeft:0}-{boxRight:0}");
            Assert.True(Math.Abs(note.Left - number.Left) < 2, $"the note starts {note.Left - number.Left:0.#} pt from the number's left");
            if (name != "narrow")
                Assert.True(Math.Abs(number.Left - art.Left) < 3, $"the number is {number.Left - art.Left:0.#} pt from the fitted drawing's left edge");
            else
                Assert.True(number.Left < art.Left, "in the narrowest box the number should start left of the drawing to stay inside the box");

            // Over the drawing, no further than the strip kept for it (in a short box the strip gives way and the number prints on the drawing's top).
            var above = art.Top - number.Bottom;
            Assert.True(above < CustomPdfSheetComposer.ReferenceStripPt, $"the number's foot is {above:0.#} pt above the fitted drawing: it is not at the drawing's edge");
            Assert.True(number.Top >= (20 * PtPerMm) - 1, "the number is above its detail's box");
        }

        /// <summary>Ledger row 19 (review 6433, scorecard section 6): ONE table for the sheet page - an office standard sheet's own print or
        /// a job's sheet x a tall box or a short one (20 mm: the labels close up and the marker is one plain line) x a stored drawing or none.
        /// COMPARES, per case: the page count and the art report; the drawing (or its placeholder) inside its detail's box and not
        /// vanished; on a JOB sheet the KOR number over the drawing and the marker's number and title under it - each inside the box,
        /// painted after the drawing, the title clear of the number - and the detail's line on the instruction pages, with
        /// "DRAWING UNAVAILABLE" only where there is no drawing; on an OFFICE print no KOR number over the drawing, no marker, one page, the footer.
        /// DOES NOT: a detail with typed changes or a job title, two details, a drawing that is not 2:1, a corrupt stored PDF (the
        /// tests above), or a job's copy of an office sheet (CheckLayout off: ProjectSetTests). Looks at no page.
        /// Same-class fault it would miss: a label that is inside its box and painted last but in the wrong place within it.</summary>
        [Theory]
        [InlineData(false, 120, true)]
        [InlineData(false, 120, false)]
        [InlineData(false, 20, true)]
        [InlineData(false, 20, false)]
        [InlineData(true, 120, true)]
        [InlineData(true, 120, false)]
        [InlineData(true, 20, true)]
        [InlineData(true, 20, false)]
        public void The_sheet_page_holds_for_an_office_print_and_a_job_sheet_in_a_tall_and_a_short_box_with_and_without_a_drawing(bool job, double heightMm, bool stored)
        {
            var spec = new CustomSheetSpec(SheetWidthMm, SheetHeightMm, "", "Table", "Ian", Fixed, new[]
            {
                new CustomSheetPlacementSpec("KOR-D-01004", stored ? SyntheticDetailPdf(400, 200, XColors.LightGray, "ARTONE") : null, 20, 20, 60, heightMm,
                    "TYPICAL FOOTING", SheetDetailNumber: job ? 1 : null),
            }, job ? "31180-01" : null);
            var result = CustomPdfSheetComposer.BuildWithReport(spec);
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(Dump(FormattableString.Invariant($"custompdf_table_{(job ? "job" : "office")}_{heightMm}_{(stored ? "drawing" : "none")}.pdf"), result.Pdf));
            var sheet = pdf.GetPage(1);
            var box = new XRect(20 * PtPerMm, 20 * PtPerMm, 60 * PtPerMm, heightMm * PtPerMm);
            bool Inside(XRect inner, XRect outer) => inner.Left >= outer.Left - 1 && inner.Right <= outer.Right + 1 && inner.Top >= outer.Top - 1 && inner.Bottom <= outer.Bottom + 1;

            Assert.Equal(job ? 2 : 1, pdf.NumberOfPages);
            if (stored) Assert.Empty(result.ArtIssues);
            else Assert.Equal(new PdfArtIssue("KOR-D-01004", "No stored PDF"), Assert.Single(result.ArtIssues));

            // The drawing, or its placeholder: inside the room the page gives it, and still there.
            var room = stored ? Fitted(20, 20, 60, heightMm, 400, 200, numbered: job, referenced: job) : CustomPdfSheetComposer.ArtBox(box, numbered: job, referenced: job);
            var drawing = Down(Drawn(sheet, stored ? "ARTONE" : "captured").BoundingBox);
            Assert.True(Inside(room, box), "the drawing's room leaves its detail's box");
            Assert.True(Inside(drawing, room), $"the drawing's own words are outside the room it was fitted in ({drawing} in {room})");
            Assert.True(drawing.Height > 1.5, $"the drawing is {drawing.Height:0.##} pt high: it has vanished");
            var kept = CustomPdfSheetComposer.ArtBox(box, numbered: job, referenced: job).Height / box.Height;
            Assert.True(kept >= CustomPdfSheetComposer.LeastDrawingShare - 0.0001, $"the drawing is given {kept:0.##} of its box's height");

            var numbers = sheet.GetWords().Where(w => w.Text == "KOR-D-01004").Select(w => Down(w.BoundingBox)).OrderBy(r => r.Top).ToList();
            // Over the drawing on a job sheet; in a placeholder's middle too.
            Assert.Equal((job ? 1 : 0) + (stored ? 0 : 1), numbers.Count);
            var words = sheet.GetWords().Select(w => w.Text).ToList();
            if (!job)
            {
                Assert.DoesNotContain("TYPICAL", words); // no marker: a title is printed only in one
                Assert.Contains("UNCONTROLLED WORKING COPY", string.Join(" ", words));
                return;
            }

            var order = DrawnOrder(sheet);
            var lastDrawing = order.LastIndexOf(stored ? "ARTONE" : "captured", StringComparison.Ordinal);
            Assert.True(order.LastIndexOf("KOR-D-01004", StringComparison.Ordinal) > lastDrawing, "the KOR number is painted before the drawing");
            Assert.True(order.Replace(" ", "").IndexOf("1TYPICAL", StringComparison.Ordinal) > lastDrawing, "the marker's number and title are painted before the drawing");
            var number = numbers[0];
            var title = new[] { "TYPICAL", "FOOTING" }.Select(w => Down(Drawn(sheet, w).BoundingBox)).ToList();
            var marker = Assert.Single(sheet.GetWords(), w => w.Text == "1" && Inside(Down(w.BoundingBox), box));
            Assert.True(Inside(number, box), $"the KOR number leaves its detail's box ({number} in {box})");
            // At the box's top, or - where the box is taller than the fitted drawing needs - one strip over the drawing (ledger row 17).
            var numberTop = Math.Max(box.Top, room.Top - CustomPdfSheetComposer.ReferenceStripPt);
            Assert.True(Math.Abs(number.Top - numberTop) < 6, $"the KOR number is {number.Top - numberTop:0.#} pt from its place over the fitted drawing");
            Assert.All(title, t => Assert.True(Inside(t, box), $"the marker's title leaves its detail's box ({t} in {box})"));
            Assert.All(title, t => Assert.True(t.Top >= number.Bottom, $"the marker's title is printed into the KOR number ({t.Top:0.#} against {number.Bottom:0.#})"));
            Assert.True(Down(marker.BoundingBox).Right < title[0].Left, "the marker's number is not left of its title");
            Assert.True(title[^1].Bottom > room.Top + (room.Height / 2), "the marker's title does not end in the lower half of the drawing's room or under it"); // it may take two lines
            Assert.True(number.Top < room.Top + (room.Height / 2), "the KOR number is not in the upper half of the drawing's room or over it");

            var pages = string.Join(" ", Enumerable.Range(2, pdf.NumberOfPages - 1).SelectMany(n => pdf.GetPage(n).GetWords()).Select(w => w.Text));
            Assert.Contains("1. KOR-D-01004 — TYPICAL FOOTING", pages);
            Assert.Equal(!stored, pages.Contains("DRAWING UNAVAILABLE: No stored PDF", StringComparison.Ordinal));
        }

        // ---------------------------------------------------------------- the short-box table (the lead, 22 Dec; reviews 6603, 6612)

        public static IEnumerable<object[]> BoxCells()
        {
            foreach (var height in new[] { 10, 12, 15, 18, 19, 19.5, 20, 22.5, 26, 40 })
                foreach (var width in new[] { 45.0, 60, 75, 80, 120 })
                    foreach (var changes in new[] { true, false })
                        foreach (var stored in new[] { true, false })
                            yield return new object[] { height, width, changes, stored };
        }

        private static readonly string[] Notes = { "Project changes: see instructions", "see instructions", "see instr." };

        private static bool Cross(XRect a, XRect b)
            => a.Left < b.Right - 0.05 && b.Left < a.Right - 0.05 && a.Top < b.Bottom - 0.05 && b.Top < a.Bottom - 0.05;

        private static bool Within(XRect inner, XRect outer)
            => inner.Left >= outer.Left - 0.05 && inner.Right <= outer.Right + 0.05 && inner.Top >= outer.Top - 0.05 && inner.Bottom <= outer.Bottom + 0.05;

        private static (PdfCompositionResult Result, DetailLayout Layout) Cell(double heightMm, double widthMm, bool changes, bool stored, string? dump = null)
        {
            var built = CustomPdfSheetComposer.BuildWithLayout(new CustomSheetSpec(SheetWidthMm, SheetHeightMm, "SK-01", "Table", "Ian", Fixed, new[]
            {
                new CustomSheetPlacementSpec("KOR-D-01004", stored ? SyntheticDetailPdf(400, 200, XColors.LightGray, "ART") : null, 20, 20, widthMm, heightMm,
                    "TYPICAL FOOTING", changes ? "Bars to suit." : "", SheetDetailNumber: 3, JobTitle: "FOOTING ALONG GRIDLINE ALPHA BESIDE STAIRWELL"),
            }, "31180-01"));
            if (dump is not null) Dump(dump, built.Result.Pdf);
            return (built.Result, Assert.Single(built.Layouts));
        }

        /// <summary>
        /// THE TABLE for a numbered detail on a job's sheet: box heights 10 to 40 mm x widths 45 to 120 mm x typed changes or none x a
        /// stored drawing or none = 200 cells. Read from the composer's OWN layout record of what it printed (not from text extraction):
        /// 1. everything the detail prints - drawing or placeholder, each text, the marker's circle - is inside its box;
        /// 2. the KOR number is printed once, whole, and its rectangle meets no other text, not the circle and not the drawing;
        /// 3. the marker is there - a circle with the detail's number and the sheet number in it and the title beside it, or one plain
        ///    line that starts with the number and carries the sheet number - and no other text lies on it;
        /// 4. the note for typed changes, where printed, is one of the three wordings, and there is none without typed changes;
        /// 5. no two texts of the detail meet;
        /// and the drawing or placeholder is under no label (a placeholder's own words are inside it).
        /// A text's rectangle is its font's full height (ascent to descent) by its measured width: a little more than its ink.
        /// DOES NOT: prove the record is what the page shows (the next test does, for a sample of cells); judge legibility or look (the
        /// contact sheet is rendered and looked at); two details whose BOXES overlap (a job's copy of an office sheet: one detail's
        /// label may then lie on another's drawing, the paint-order test above); a drawing that is not 2:1; a KOR number wider than its box.
        /// Same-class fault it would miss: the marker's line (under the title) is not in the record; a text clipped by nothing but
        /// printed in a size too small to read.
        /// </summary>
        [Theory]
        [MemberData(nameof(BoxCells))]
        public void In_every_box_a_details_number_note_marker_and_drawing_stay_in_the_box_and_off_each_other(double heightMm, double widthMm, bool changes, bool stored)
        {
            var (_, layout) = Cell(heightMm, widthMm, changes, stored);
            var faults = new List<string>();
            var labels = layout.Texts.Where(t => t.Role != "placeholder").ToList();
            string Name(PrintedText t) => $"{t.Role} \"{t.Text}\"";

            // 1. inside the box
            if (!Within(layout.Art, layout.Whole) || layout.Art.Height <= 0.5 || layout.Art.Width <= 0.5) faults.Add($"the drawing {layout.Art} is not inside the box {layout.Whole}, or is nothing");
            foreach (var t in layout.Texts.Where(t => !Within(t.Box, layout.Whole))) faults.Add($"{Name(t)} leaves the box ({t.Box} in {layout.Whole})");
            if (layout.Circle is { } ring && !Within(ring, layout.Whole)) faults.Add($"the circle leaves the box ({ring})");

            // 2. the KOR number
            var numbers = labels.Where(t => t.Role == "number").ToList();
            if (numbers.Count != 1 || numbers[0].Text != "KOR-D-01004") faults.Add($"the KOR number is printed {numbers.Count} times, or not whole: {string.Join(", ", numbers.Select(Name))}");
            foreach (var number in numbers)
            {
                foreach (var t in layout.Texts.Where(t => !ReferenceEquals(t, number) && Cross(t.Box, number.Box))) faults.Add($"the KOR number meets {Name(t)}");
                if (layout.Circle is { } c && Cross(c, number.Box)) faults.Add("the KOR number meets the circle");
                if (Cross(layout.Art, number.Box)) faults.Add("the KOR number is on the drawing");
            }

            // 3. the marker
            var plain = labels.Where(t => t.Role == "marker").ToList();
            if (layout.Circle is { } circle)
            {
                if (plain.Count != 0) faults.Add("a circle AND a plain marker line");
                if (labels.Count(t => t.Role == "marker-number" && t.Text == "3" && Within(t.Box, circle)) != 1) faults.Add("the circle does not hold the detail's number");
                if (labels.Count(t => t.Role == "sheet-number" && t.Text == "SK-01" && Within(t.Box, circle)) != 1) faults.Add("the circle does not hold the sheet number");
                if (!labels.Any(t => t.Role == "title" && t.Text.StartsWith("FOOTING", StringComparison.Ordinal))) faults.Add("the marker has no title");
                foreach (var t in layout.Texts.Where(t => t.Role is not ("marker-number" or "sheet-number") && Cross(t.Box, circle))) faults.Add($"the circle meets {Name(t)}");
                if (Cross(layout.Art, circle)) faults.Add("the circle is on the drawing");
            }
            else if (plain.Count != 1 || !plain[0].Text.StartsWith("3", StringComparison.Ordinal) || !plain[0].Text.Contains("SK-01", StringComparison.Ordinal))
                faults.Add($"no marker: no circle, and the plain line is {string.Join(", ", plain.Select(Name))}");

            // 4. the note
            var notes = labels.Where(t => t.Role == "note").ToList();
            if (notes.Count > (changes ? 1 : 0)) faults.Add($"{notes.Count} notes for a detail with{(changes ? "" : " no")} typed changes");
            foreach (var n in notes.Where(n => !Notes.Contains(n.Text))) faults.Add($"the note says \"{n.Text}\"");

            // 5. no two texts meet; the drawing is under no label; a placeholder's words are inside it
            for (var i = 0; i < layout.Texts.Count; i++)
                for (var j = i + 1; j < layout.Texts.Count; j++)
                    if (Cross(layout.Texts[i].Box, layout.Texts[j].Box)) faults.Add($"{Name(layout.Texts[i])} meets {Name(layout.Texts[j])}");
            foreach (var t in labels.Where(t => Cross(t.Box, layout.Art))) faults.Add($"{Name(t)} is on the {(layout.Placeholder ? "placeholder" : "drawing")}");
            foreach (var t in layout.Texts.Where(t => t.Role == "placeholder" && !Within(t.Box, layout.Art))) faults.Add($"{Name(t)} is outside its placeholder");
            if (layout.Placeholder == stored) faults.Add(stored ? "a stored drawing printed as a placeholder" : "no placeholder for a detail with no drawing");

            Assert.True(faults.Count == 0, $"{heightMm} x {widthMm} mm, {(changes ? "changes" : "no changes")}, {(stored ? "drawing" : "no drawing")}: {string.Join("; ", faults.Distinct())}");
        }

        /// <summary>What the table's rules cost the drawing: it keeps 0.6 of its box's height (review 6421) down to the box where the
        /// KOR number's line and a one-line marker need more than the other 0.4 - 53 pt, 18.8 mm. Under that the labels' least wins
        /// (the KOR number is always whole, and no label is printed on the drawing), and the drawing has what is left: at 10 mm, a quarter.
        /// DOES NOT: an unnumbered detail, or a box under the labels' least itself (7.5 mm), where the drawing is 1 pt.</summary>
        [Theory]
        [InlineData(10)]
        [InlineData(15)]
        [InlineData(18)]
        [InlineData(19)]
        [InlineData(22.5)]
        [InlineData(40)]
        public void A_numbered_details_drawing_keeps_its_share_until_the_labels_least_needs_more(double heightMm)
        {
            var box = new XRect(0, 0, 60 * PtPerMm, heightMm * PtPerMm);
            var drawing = CustomPdfSheetComposer.ArtBox(box, numbered: true).Height;
            var share = box.Height * CustomPdfSheetComposer.LeastDrawingShare;
            Assert.Equal(Math.Min(share, box.Height - CustomPdfSheetComposer.LeastLabelsPt), drawing, 6);
            Assert.Equal(heightMm >= 19, Math.Abs(drawing - share) < 0.000001);
        }

        /// <summary>The table above reads the composer's layout record; this holds the record to the PAGE. For a sample of the table's
        /// cells (every width at 12, 18, 19.5, 22.5 and 40 mm, with typed changes, with and without a drawing) every word the page
        /// carries in the detail's box lies inside a recorded text's rectangle that has that word, and every recorded text's first word
        /// is on the page inside its rectangle. The PDFs are the contact sheet's cells (custompdf_cell_*.pdf).
        /// DOES NOT: the circle or the drawing's rectangle (not text); the cells outside the sample.</summary>
        [Theory]
        [InlineData(12)]
        [InlineData(18)]
        [InlineData(19.5)]
        [InlineData(22.5)]
        [InlineData(40)]
        public void The_layout_record_is_what_the_page_shows(double heightMm)
        {
            foreach (var widthMm in new[] { 45.0, 60, 75, 80, 120 })
                foreach (var stored in new[] { true, false })
                {
                    var (result, layout) = Cell(heightMm, widthMm, changes: true, stored, FormattableString.Invariant($"custompdf_cell_{heightMm}_{widthMm}_{(stored ? "drawing" : "none")}.pdf"));
                    using var pdf = UglyToad.PdfPig.PdfDocument.Open(result.Pdf);
                    var cell = FormattableString.Invariant($"{heightMm} x {widthMm} mm, {(stored ? "drawing" : "no drawing")}");
                    var words = pdf.GetPage(1).GetWords().Where(w => w.BoundingBox.Left < (SheetWidthMm - 185) * PtPerMm && w.Text != "ART")
                        .Select(w => (w.Text, Box: Down(w.BoundingBox))).ToList();
                    bool Holds(XRect outer, XRect ink) => ink.Left >= outer.Left - 0.6 && ink.Right <= outer.Right + 0.6 && ink.Top >= outer.Top - 0.6 && ink.Bottom <= outer.Bottom + 0.6;
                    foreach (var word in words)
                        Assert.True(layout.Texts.Any(t => t.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(word.Text) && Holds(t.Box, word.Box)),
                            $"{cell}: the page prints \"{word.Text}\" at {word.Box}, which no recorded text holds");
                    foreach (var text in layout.Texts)
                    {
                        var first = text.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
                        Assert.True(words.Any(w => w.Text == first && Holds(text.Box, w.Box)), $"{cell}: the record has {text.Role} \"{text.Text}\" at {text.Box}, and the page does not print it there");
                    }
                }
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
