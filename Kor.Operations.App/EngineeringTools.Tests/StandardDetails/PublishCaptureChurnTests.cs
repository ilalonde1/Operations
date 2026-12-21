using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Kor.Operations.StandardDetails;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Row 9677 (6), walk 9 Dec: every Publish to Master writes a Pdf and a Png row to detail.GovernanceLog for each of ~573
/// details, with the PDF a few bytes bigger or smaller each time (45212 B -> 45214 B). Is that a real change of the drawing,
/// or Revit exporting the same drawing to different bytes?
///
/// Reads two publishes' Revit exports of the same details (the bridge's exports\standard-details-publish-capture\&lt;stamp&gt;
/// folders, mirrored to %TEMP%\kor-sd-churn\&lt;stamp&gt; first - rule 9, never read per run over the share; or the folder in
/// KOR_SD_CHURN_DIR) and compares, per detail: the raw bytes; the decoded page content (the drawing's operators); every other
/// decoded stream in the file except the XMP /Metadata (fonts, images, forms); the /Info dictionary's CreationDate and ModDate; and the
/// preview the app stores (CapturedDetailPdf.RenderPreviewAsync), for a sample, plus the same file previewed twice.
/// Writes churn.txt beside the mirror. Nothing is written anywhere else; no publish, no database.
///
/// COVERS: whether two exports of one detail differ in what is drawn (content or resources) or only in the wrapper.
/// DOES NOT COVER: a drawing that really changed between the two publishes (it shows as a content difference and is counted
/// as such, not as noise); the sheet captures (standard-details-publish-sheets); why Revit's PDF library varies the bytes.
/// A same-class fault it would NOT catch: two exports whose content streams are equal but whose fonts subset differently
/// in a way that renders the same - counted under "resources differ", which says less than it seems.
/// Passes doing nothing when the mirror is not on this PC.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class PublishCaptureChurnTests
{
    private const int PreviewSample = 40;

    /// <summary>The share of a preview's pixels the previewer (Windows.Data.Pdf) may move on its own between two renders of one PDF.</summary>
    private const double PreviewNoise = 1e-4;

    [Fact]
    public async Task Two_publishes_export_the_same_drawing_to_different_bytes()
    {
        var root = Environment.GetEnvironmentVariable("KOR_SD_CHURN_DIR") ?? Path.Combine(Path.GetTempPath(), "kor-sd-churn");
        if (!Directory.Exists(root)) return;
        var publishes = Directory.GetDirectories(root).OrderBy(x => x, StringComparer.Ordinal).TakeLast(2).ToList();
        if (publishes.Count < 2) return;

        var older = Directory.GetFiles(publishes[0], "*.pdf").ToDictionary(x => Path.GetFileName(x), StringComparer.OrdinalIgnoreCase);
        var newer = Directory.GetFiles(publishes[1], "*.pdf").ToDictionary(x => Path.GetFileName(x), StringComparer.OrdinalIgnoreCase);
        var both = older.Keys.Intersect(newer.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.NotEmpty(both);

        int rawSame = 0, contentSame = 0, resourcesSame = 0, sizeSame = 0, datesDiffer = 0;
        var contentDiffers = new List<string>();
        var resourcesDiffer = new List<string>();
        foreach (var name in both)
        {
            var a = File.ReadAllBytes(older[name]!);
            var b = File.ReadAllBytes(newer[name]!);
            if (a.Length == b.Length) sizeSame++;
            if (a.AsSpan().SequenceEqual(b)) rawSame++;
            var pa = Parts(a);
            var pb = Parts(b);
            if (pa.Content == pb.Content) contentSame++; else contentDiffers.Add(name);
            if (pa.Resources == pb.Resources) resourcesSame++; else resourcesDiffer.Add(name);
            if (pa.Dates != pb.Dates) datesDiffer++;
        }

        // The stored preview, for the first PreviewSample details and every one whose content differs: equal pixels or not.
        var previewed = both.Take(PreviewSample).Concat(contentDiffers).Distinct().ToList();
        int previewSame = 0, twiceSame = 0;
        var previewDiffers = new List<string>();
        var twiceDiffers = new List<string>();
        var differingPngs = new Dictionary<string, (byte[] Older, byte[] Newer)>();
        foreach (var name in previewed)
        {
            var a = await CapturedDetailPdf.RenderPreviewAsync(File.ReadAllBytes(older[name]!));
            var b = await CapturedDetailPdf.RenderPreviewAsync(File.ReadAllBytes(newer[name]!));
            var again = await CapturedDetailPdf.RenderPreviewAsync(File.ReadAllBytes(older[name]!));
            if (a.Png.AsSpan().SequenceEqual(b.Png)) previewSame++; else { previewDiffers.Add(name); differingPngs[name] = (a.Png, b.Png); }
            if (a.Png.AsSpan().SequenceEqual(again.Png)) twiceSame++; else twiceDiffers.Add(name);
        }

        var lines = new List<string>
        {
            $"publishes {Path.GetFileName(publishes[0])} vs {Path.GetFileName(publishes[1])}: {both.Count} details in both",
            $"raw bytes equal {rawSame} of {both.Count}; same length {sizeSame} of {both.Count}; info dates differ {datesDiffer} of {both.Count}",
            $"decoded page content equal {contentSame} of {both.Count}",
            $"other decoded streams (no XMP) equal {resourcesSame} of {both.Count}",
            $"stored preview PNG equal {previewSame} of {previewed.Count} previewed; same PDF previewed twice equal {twiceSame} of {previewed.Count}",
            "content differs: " + string.Join(", ", contentDiffers.Take(50)),
            "resources differ: " + string.Join(", ", resourcesDiffer.Take(50)),
            "preview differs: " + string.Join(", ", previewDiffers.Take(50)),
            "same PDF previewed twice differs: " + string.Join(", ", twiceDiffers.Take(50)),
        };
        // What the first detail whose other streams differ differs in: each stream found on one side only, with its first bytes.
        if (resourcesDiffer.Count > 0)
        {
            var first = resourcesDiffer[0];
            var sa = Streams(File.ReadAllBytes(older[first]!));
            var sb = Streams(File.ReadAllBytes(newer[first]!));
            lines.Add($"{first}: {sa.Count} vs {sb.Count} other streams");
            lines.AddRange(sa.Except(sb).Select(x => "  only older: " + x));
            lines.AddRange(sb.Except(sa).Select(x => "  only newer: " + x));
            // A font stream of the same length on both sides: where its bytes differ (a TrueType 'head' table carries dates).
            var fa = FontStreams(File.ReadAllBytes(older[first]!));
            var fb = FontStreams(File.ReadAllBytes(newer[first]!));
            foreach (var (x, y) in fa.Zip(fb).Where(p => p.First.Length == p.Second.Length))
            {
                var at = Enumerable.Range(0, x.Length).Where(i => x[i] != y[i]).ToList();
                var head = HeadTableRange(x);
                lines.Add($"  font {x.Length} B: {at.Count} bytes differ at {string.Join(",", at.Take(20))}; 'head' table at {head.Offset}..{head.Offset + head.Length}");
            }
        }
        File.WriteAllLines(Path.Combine(root, "churn.txt"), lines);
        // Each preview whose PNG bytes differ: how many decoded pixels differ. The previewer's PNG bytes are not steady (the same
        // PDF previewed twice differed for 1 of 40 on some runs, 21 Dec, and once by 1 pixel of 3,600,000), so the picture is judged
        // by its pixels, with the previewer's own noise allowed: at most 1 in 10,000 pixels (PreviewNoise).
        var pixelsDiffer = new List<string>();
        foreach (var (name, pngs) in differingPngs)
        {
            var (pa, pb) = (Pixels(pngs.Older), Pixels(pngs.Newer));
            var differ = pa.Length == pb.Length ? Enumerable.Range(0, pa.Length / 4).Count(i => !pa.AsSpan(i * 4, 4).SequenceEqual(pb.AsSpan(i * 4, 4))) : -1;
            lines.Add($"  preview {name}: {differ} of {pa.Length / 4} pixels differ");
            if (differ < 0 || differ > pa.Length / 4 * PreviewNoise) pixelsDiffer.Add(name);
        }
        File.WriteAllLines(Path.Combine(root, "churn.txt"), lines);

        // The claim the catalogue history's comment rests on: two publishes' exports draw the same. A red here is either a
        // drawing that really changed between the two mirrored publishes (look at it) or an export that varies the drawing itself.
        Assert.True(contentSame == both.Count, $"decoded page content differs for {both.Count - contentSame} of {both.Count}: "
            + string.Join(", ", contentDiffers.Take(20)) + Environment.NewLine + string.Join(Environment.NewLine, lines));
        // And the stored picture: with the drawing the same, no more preview pixels move than the previewer moves by itself.
        var unexplained = pixelsDiffer.Except(contentDiffers).ToList();
        Assert.True(unexplained.Count == 0, $"preview pixels differ with equal content: {string.Join(", ", unexplained)}"
            + Environment.NewLine + string.Join(Environment.NewLine, lines));
    }

    /// <summary>A capture split into what is drawn and what wraps it: the page's decoded content, every other decoded stream
    /// except XMP metadata (sorted hashes, so object numbering does not matter), and the Info dates.</summary>
    internal static (string Content, string Resources, string Dates) Parts(byte[] pdf)
    {
        using var document = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import);
        var page = document.Pages[0];
        var content = Hash(page.Contents.Elements.Select(x => x is PdfSharp.Pdf.Advanced.PdfReference r ? r.Value : x)
            .OfType<PdfDictionary>().SelectMany(x => x.Stream?.UnfilteredValue ?? Array.Empty<byte>()).ToArray());
        var contentObjects = new HashSet<PdfObject>(page.Contents.Elements.Select(x => x is PdfSharp.Pdf.Advanced.PdfReference r ? r.Value : x).OfType<PdfObject>());
        var others = document.Internals.GetAllObjects().OfType<PdfDictionary>()
            .Where(x => x.Stream is not null && !contentObjects.Contains(x) && x.Elements.GetName("/Type") != "/Metadata")
            .Select(x => Hash(x.Stream!.UnfilteredValue)).OrderBy(x => x, StringComparer.Ordinal);
        var info = document.Info;
        return (content, Hash(System.Text.Encoding.ASCII.GetBytes(string.Join("|", others))),
            info.Elements.GetString("/CreationDate") + "|" + info.Elements.GetString("/ModDate"));
    }

    /// <summary>Every stream in the file but the page content: its /Type, /Subtype, decoded length, hash and first printable bytes.</summary>
    internal static List<string> Streams(byte[] pdf)
    {
        using var document = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import);
        var contentObjects = new HashSet<PdfObject>(document.Pages[0].Contents.Elements.Select(x => x is PdfSharp.Pdf.Advanced.PdfReference r ? r.Value : x).OfType<PdfObject>());
        return document.Internals.GetAllObjects().OfType<PdfDictionary>()
            .Where(x => x.Stream is not null && !contentObjects.Contains(x))
            .Select(x =>
            {
                var bytes = x.Stream!.UnfilteredValue;
                var head = new string(bytes.Take(120).Select(c => c is >= 32 and < 127 ? (char)c : '.').ToArray());
                return $"{x.Elements.GetName("/Type")}{x.Elements.GetName("/Subtype")} {bytes.Length} B {Hash(bytes)} keys[{string.Join(",", x.Elements.Keys)}] {head}";
            })
            .OrderBy(x => x, StringComparer.Ordinal).ToList();
    }

    /// <summary>A PNG's pixels as BGRA32.</summary>
    internal static byte[] Pixels(byte[] png)
    {
        var frame = new System.Windows.Media.Imaging.PngBitmapDecoder(new MemoryStream(png),
            System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
        var bgra = new System.Windows.Media.Imaging.FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        var pixels = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
        bgra.CopyPixels(pixels, bgra.PixelWidth * 4, 0);
        return pixels;
    }

    /// <summary>The decoded embedded TrueType fonts (/Length1 streams), in file order.</summary>
    internal static List<byte[]> FontStreams(byte[] pdf)
    {
        using var document = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import);
        return document.Internals.GetAllObjects().OfType<PdfDictionary>()
            .Where(x => x.Stream is not null && x.Elements.ContainsKey("/Length1")).Select(x => x.Stream!.UnfilteredValue).ToList();
    }

    /// <summary>Where a TrueType font's 'head' table sits (offset, length), from its table directory; (-1, 0) when there is none.</summary>
    internal static (int Offset, int Length) HeadTableRange(byte[] font)
    {
        int U16(int i) => (font[i] << 8) | font[i + 1];
        int U32(int i) => (font[i] << 24) | (font[i + 1] << 16) | (font[i + 2] << 8) | font[i + 3];
        for (var t = 0; t < U16(4); t++)
        {
            var entry = 12 + 16 * t;
            if (font[entry] == 'h' && font[entry + 1] == 'e' && font[entry + 2] == 'a' && font[entry + 3] == 'd') return (U32(entry + 8), U32(entry + 12));
        }
        return (-1, 0);
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..16];
}
