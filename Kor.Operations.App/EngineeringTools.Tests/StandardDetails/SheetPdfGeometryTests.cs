using System;
using System.IO;
using System.Text;
using Kor.Operations.StandardDetails;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>Where a drawing lands on a composed sheet's PDF page, on the print with no Project # (an office standard sheet's own print:
/// no strips, no panel, no layout refusal). Until 22 Dec this was also the one-off "personal" PDF, which is gone: every sheet an engineer
/// makes names its job. Does not cover a job sheet's page (CustomPdfSheetComposerTests).</summary>
public class SheetPdfGeometryTests
{
    [Theory]
    [InlineData(-653.22, -293.10, 155)]
    [InlineData(-326.22, -149.94, 90)]
    [InlineData(120, 240, 180)]
    [InlineData(0, 0, 120)]
    public void ScaledDrawingStaysInsideItsCanvasRectangle(double originX,double originY,double widthMm)
    {
        using var drawing=new PdfDocument();var page=drawing.AddPage();
        page.Width=XUnit.FromPoint(400);page.Height=XUnit.FromPoint(200);
        using(var gfx=XGraphics.FromPdfPage(page))
            gfx.DrawString("ORIGINMARK",new XFont("Arial",18),XBrushes.Black,new XPoint(20,45));
        var art=page.Contents.CreateSingleContent().Stream.Value;
        page.Contents.Elements.Clear();
        using var content=new MemoryStream();
        content.Write(Encoding.ASCII.GetBytes(FormattableString.Invariant($"q\n1 0 0 1 {originX:R} {originY:R} cm\n")));
        content.Write(art);content.Write(Encoding.ASCII.GetBytes("\nQ\n"));
        page.Contents.AppendContent().CreateStream(content.ToArray());
        page.MediaBox=new PdfRectangle(new XRect(originX,originY,400,200));page.CropBox=page.MediaBox;
        using var captured=new MemoryStream();drawing.Save(captured,closeStream:false);
        var spec=new CustomSheetSpec(914.4,609.6,null,"Geometry","test",DateTime.UtcNow,
            new[]{new CustomSheetPlacementSpec("KOR-D-TEST",captured.ToArray(),195,20,widthMm,widthMm/2)});
        using var output=UglyToad.PdfPig.PdfDocument.Open(CustomPdfSheetComposer.Build(spec));
        var word=Assert.Single(output.GetPage(1).GetWords(),x=>x.Text=="ORIGINMARK");
        const double pt=72.0/25.4;
        Assert.InRange(word.BoundingBox.Left,195*pt,(195+widthMm)*pt);
        Assert.InRange(word.BoundingBox.Right,195*pt,(195+widthMm)*pt);
        Assert.InRange(word.BoundingBox.Bottom,(609.6-20-widthMm/2)*pt,(609.6-20)*pt);
        Assert.InRange(word.BoundingBox.Top,(609.6-20-widthMm/2)*pt,(609.6-20)*pt);
    }

    [Fact]
    public void ExistingOverlappingLayoutStillExports()
    {
        var spec=new CustomSheetSpec(914.4,609.6,null,"Overlap","test",DateTime.UtcNow,new[]{
            new CustomSheetPlacementSpec("KOR-D-A",null,20,20,100,100),
            new CustomSheetPlacementSpec("KOR-D-B",null,90,90,100,100)});
        using var output = UglyToad.PdfPig.PdfDocument.Open(CustomPdfSheetComposer.Build(spec));
        Assert.Equal(1, output.NumberOfPages);
        Assert.Contains("KOR-D-A", output.GetPage(1).Text);
        Assert.Contains("KOR-D-B", output.GetPage(1).Text);
    }

    [Fact]
    public void PlacementAtCanvasBottomStillExports()
    {
        var spec = new CustomSheetSpec(914.4, 609.6, null, "Canvas edge", "test", DateTime.UtcNow,
            new[] { new CustomSheetPlacementSpec("KOR-D-EDGE", null, 20, 509.6, 100, 100) });
        using var output = UglyToad.PdfPig.PdfDocument.Open(CustomPdfSheetComposer.Build(spec));
        Assert.Contains("KOR-D-EDGE", output.GetPage(1).Text);
    }
}
