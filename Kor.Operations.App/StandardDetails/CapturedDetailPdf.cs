#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace Kor.Operations.StandardDetails;

internal sealed record PdfArtIssue(string DetailNumber, string Reason);
internal sealed record PdfCompositionResult(byte[] Pdf, IReadOnlyList<PdfArtIssue> ArtIssues);

internal static class CapturedDetailPdf
{
    // Generate the preview from the exact vector PDF that will be stored with it.
    internal static async Task<(byte[] Png, int Width, int Height)> RenderPreviewAsync(byte[] bytes)
    {
        var normalized = Normalize(bytes);
        using var input = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        using (var writer = new Windows.Storage.Streams.DataWriter(input))
        {
            writer.WriteBytes(normalized);
            await writer.StoreAsync();
            writer.DetachStream();
        }
        input.Seek(0);
        var document = await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(input);
        using var page = document.GetPage(0);
        var ratio = 2400.0 / Math.Max(page.Size.Width, page.Size.Height);
        var width = Math.Max(1, (int)Math.Round(page.Size.Width * ratio));
        var height = Math.Max(1, (int)Math.Round(page.Size.Height * ratio));
        using var output = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(output, new Windows.Data.Pdf.PdfPageRenderOptions
        {
            DestinationWidth = (uint)width,
            DestinationHeight = (uint)height,
            BitmapEncoderId = Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId,
        });
        output.Seek(0);
        using var reader = new Windows.Storage.Streams.DataReader(output);
        await reader.LoadAsync((uint)output.Size);
        var png = new byte[output.Size];
        reader.ReadBytes(png);
        return (png, width, height);
    }

    internal static byte[] Normalize(byte[] bytes)
    {
        using var input = new MemoryStream(bytes);
        using var document = PdfReader.Open(input, PdfDocumentOpenMode.Modify);
        if (document.PageCount != 1) throw new InvalidDataException("A detail must contain exactly one drawing page.");
        var page = document.Pages[0];
        var box = page.CropBox;
        if (box.Width <= 0 || box.Height <= 0) box = page.MediaBox;
        if (!double.IsFinite(box.X1) || !double.IsFinite(box.Y1) || !double.IsFinite(box.Width) || !double.IsFinite(box.Height)
            || box.Width <= 0 || box.Height <= 0)
            throw new InvalidDataException("The captured drawing has invalid page bounds.");
        // Translate decoded content with its page box; Revit PDFs can have negative origins.
        var art = page.Contents.CreateSingleContent().Stream.Value;
        using var stream = new MemoryStream();
        stream.Write(Encoding.ASCII.GetBytes(FormattableString.Invariant($"q\n1 0 0 1 {-box.X1:R} {-box.Y1:R} cm\n")));
        stream.Write(art);
        stream.Write(Encoding.ASCII.GetBytes("\nQ\n"));
        page.Contents.Elements.Clear();
        page.Contents.AppendContent().CreateStream(stream.ToArray());
        var normalized = new PdfRectangle(new PdfSharp.Drawing.XRect(0, 0, box.Width, box.Height));
        page.MediaBox = normalized;
        page.CropBox = normalized;
        page.TrimBox = normalized;
        page.BleedBox = normalized;
        page.ArtBox = normalized;
        using var output = new MemoryStream();
        document.Save(output, closeStream: false);
        return output.ToArray();
    }
}
