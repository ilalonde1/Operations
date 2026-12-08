using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// The composer canvas draws an office sheet where the database has it, and every detail's number stays readable.
///
/// The data is office sheet D1.05 (Concrete tower - D, office set 1010) as detail.vw_ProjectSetDetails held it on 8 Dec 2026
/// (read-only query, 12 rows). Its stored boxes overlap each other where the printed sheet is blank: a Revit viewport's box
/// is bigger than its drawing (01321's box runs 18 mm into 01315's; 01288's into 01423's, 01315's and 01438's). The canvas
/// used to draw each detail as an opaque white card in placement order, so a later card hid an earlier one's number and
/// drawing (the 8 Dec walk, 09b-canvas.png). The cause was the drawing, not the data and not the frame conversion.
///
/// Covers: the stored-to-canvas conversion for all 12 (top-left from the title block's corner, held by the centre, drawn at
/// px-per-mm) both in millimetres and in pixels; and, on a rendered bitmap, that every detail's number tag is dark ink,
/// i.e. nothing drawn later covers it. Writes composer-d105-canvas.png to look at.
/// Does not cover: the captured art (no database here: placeholders), a job sheet's clamping, or dragging.
/// A same-class fault it would NOT catch: a drawing that covers another's drawing (not its tag) with an opaque white image
/// background; the captured PNGs are RGBA, and whether their background is transparent is not checked here.
/// </summary>
[Trait("Speed", "Slow")]
[Collection("One WPF Application per test process")]
public sealed class SheetComposerCanvasTests
{
    // detail.vw_ProjectSetDetails, ProjectSetId 1010, SheetNumber D1.05, 914.40 x 609.60, read 8 Dec 2026 12:3x.
    private static readonly (string Number, double Left, double Top, double Width, double Height)[] D105 =
    {
        ("KOR-D-01315", 436.08, 8.41, 189.80, 218.99),
        ("KOR-D-01374", 618.73, 8.41, 204.80, 362.72),
        ("KOR-D-01321", 253.41, 8.47, 201.01, 158.72),
        ("KOR-D-01422", 70.76, 8.65, 177.78, 143.71),
        ("KOR-D-01288", 233.54, 150.13, 244.54, 233.39),
        ("KOR-D-01423", 70.76, 156.42, 204.79, 124.33),
        ("KOR-D-01438", 436.08, 249.32, 197.20, 178.78),
        ("KOR-D-01404", 78.24, 278.28, 180.65, 146.68),
        ("KOR-D-01406", 253.41, 359.68, 178.24, 84.37),
        ("KOR-D-01403", 618.73, 379.36, 198.42, 101.38),
        ("KOR-D-01405", 70.76, 424.51, 204.79, 151.33),
        ("KOR-D-01319", 436.08, 443.36, 199.88, 118.21),
    };

    [Fact]
    public void Office_sheet_D105_is_drawn_where_stored_and_every_number_stays_readable()
    {
        var outputDirectory = Path.Combine(Path.GetTempPath(), "kor-intake-screens");
        Directory.CreateDirectory(outputDirectory);
        Exception? failure = null;
        var placements = new List<(string DetailNumber, Rect Mm, Rect Px)>();
        var pxPerMm = 0.0;
        var covered = new List<string>();
        var layers = "";

        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application();
                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });

                var catalogue = new KorStandardsReadRepository("Server=.;Database=x;Integrated Security=true;");
                var promoter = new KorStandardsPromoterRepository("Server=.;Database=x;Integrated Security=true;");
                var window = new SheetComposerWindow(catalogue, null, canPublish: true, projectSetWriter: promoter, canContribute: true,
                    actorIdentity: "test");
                var set = new ProjectSetRow(1010, "office", "office", "Concrete tower - D", "", 11);
                var sheet = new ProjectSheetRow(1, 5, "TYPICAL DETAILS", "D1.05", 914.4, 609.6, D105.Length);
                var stored = D105.Select((d, i) => new ProjectPlacementRow(sheet.Id, i + 1, d.Number, d.Number, "", d.Left, d.Top, d.Width, d.Height,
                    null, 96, null, null, null, null, null)).ToList();

                // Laid out at the window's design size first, so the drawing area has its real size and px-per-mm.
                var root = (FrameworkElement)window.Content;
                Arrange(root, new Size(window.Width, window.Height));
                window.ShowSheetOnCanvas(set, sheet, stored, new Dictionary<string, BitmapSource?>());
                Arrange(root, new Size(window.Width, window.Height));

                placements.AddRange(window.CanvasPlacements());
                pxPerMm = window.CanvasPixelsPerMm;
                layers = string.Join(",", window.SheetCanvas.Children.OfType<FrameworkElement>().Select(x => x.Name).Where(x => x.StartsWith("Placement", StringComparison.Ordinal)));

                var canvas = window.SheetCanvas;
                // Through a VisualBrush: RenderTargetBitmap.Render(canvas) would carry the canvas's offset inside its parent.
                var width = Math.Ceiling(canvas.ActualWidth);
                var height = Math.Ceiling(canvas.ActualHeight);
                var drawing = new DrawingVisual();
                using (var context = drawing.RenderOpen())
                {
                    context.DrawRectangle(new VisualBrush(canvas) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                        null, new Rect(0, 0, canvas.ActualWidth, canvas.ActualHeight));
                }

                var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(drawing);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = File.Create(Path.Combine(outputDirectory, "composer-d105-canvas.png"))) encoder.Save(stream);

                // The number tag sits at each box's top-left: 4 px in from the corner it must be the tag's dark ink, not a card
                // drawn over it (white) and not the paper.
                var pixel = new byte[4];
                foreach (var p in placements)
                {
                    var x = (int)Math.Round(p.Px.Left + 4);
                    var y = (int)Math.Round(p.Px.Top + 4);
                    bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
                    var (b, g, r) = (pixel[0], pixel[1], pixel[2]);
                    if (r > 120 || g > 120 || b > 120) covered.Add($"{p.DetailNumber} at ({x},{y}) is #{r:X2}{g:X2}{b:X2}");
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(2)), "Rendering the composer canvas did not finish within two minutes.");
        Assert.True(failure is null, $"The composer canvas failed to build or render: {failure}");

        Assert.Equal(D105.Length, placements.Count);
        Assert.True(pxPerMm > 0.3, $"The drawing area was not laid out ({pxPerMm:0.###} px/mm).");
        foreach (var d in D105)
        {
            var p = placements.Single(x => x.DetailNumber == d.Number);
            // Held in sheet mm from the title block's corner, exactly as stored (an office sheet is never clamped).
            Assert.Equal(d.Left, p.Mm.Left, 2);
            Assert.Equal(d.Top, p.Mm.Top, 2);
            Assert.Equal(d.Width, p.Mm.Width, 2);
            Assert.Equal(d.Height, p.Mm.Height, 2);
            // Drawn at that box, scaled.
            Assert.Equal(d.Left * pxPerMm, p.Px.Left, 1);
            Assert.Equal(d.Top * pxPerMm, p.Px.Top, 1);
            Assert.Equal(d.Width * pxPerMm, p.Px.Width, 1);
            Assert.Equal(d.Height * pxPerMm, p.Px.Height, 1);
        }

        Assert.Equal("PlacementArt,PlacementItems,PlacementLabels", layers); // drawings, then frames, then numbers on top
        Assert.True(covered.Count == 0, "Number tags covered: " + string.Join("; ", covered));
    }

    private static void Arrange(FrameworkElement root, Size size)
    {
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
    }
}
