#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;

namespace Kor.Operations.StandardDetails;

/// <summary>One tool: a detail and the one-page PDF it places (the page Open PDF gives, with its number and title strip).</summary>
internal sealed record BluebeamTool(string DetailNumber, string Title, byte[] Page)
{
    /// <summary>What the Tool Chest shows and a search finds: "KOR-D-01287 TITLE".</summary>
    internal string Name => string.IsNullOrWhiteSpace(Title) ? DetailNumber.Trim() : $"{DetailNumber.Trim()} {Title.Trim()}";
}

internal sealed record BluebeamToolReadBack(string Name, string Type, string Subject, string Raw, int Index, double Width, double Height,
    int ResourceCount, string AppearanceContent, IReadOnlyList<string> UnresolvedPointers);

internal sealed record BluebeamToolSetReadBack(string Title, IReadOnlyList<BluebeamToolReadBack> Tools);

/// <summary>
/// Writes and reads a Bluebeam Revu tool set (.btx) holding one snapshot tool per detail. Nothing here is guessed from documentation
/// (Bluebeam publishes none for the file); the layout is copied from Bluebeam's own files, read on 16 Dec 2026 (Revu 21.9 on KOR-302N,
/// lanes/2026-12-16/toolchest-trial/BTX-FORMAT.md):
/// - the file: UTF-8 with BOM, CRLF, two-space indent, root BluebeamRevuToolSet Version="1", a packed Title, one ToolChestItem
///   Version="1" per tool (every stock .btx in Revu's profile folder);
/// - a packed value: zlib (RFC 1950, header 78 9C) written as lower-case hex (Title, ID, Data, Raw of every stock .btx);
/// - a tool: its PDF objects as Resources (ID = 16 capital letters, Data = the object, a reference written /BBObjPtr_ID), then Name,
///   Type, Raw (the annotation dictionary), X, Y, Index, Mode - the "Single Door" snapshot tool of the stock Design Symbols.btx:
///   Type AnnotationBRXStamp, Mode drawing, X/Y 0, Raw /TmpScaleX../IT/StampSnapshot/AP&lt;&lt;/N ptr&gt;&gt;/Rotation 0/Subj(..)/Subtype/Stamp/
///   Rect[0 0 w h]/F 4/C[1 0 0]/BS&lt;&lt;/W 0/S/S/Type/Border&gt;&gt;, its stamp form wrapping the drawing as a nested form named /BBA1;
/// - a stream object: dictionary, "\nstream\n", the bytes, "\nendstream" (the trial's own snapshot, KOR Standard Details TRIAL.btx).
/// Ours differ from a snapshot made by hand in three ways, on purpose: the Subject is the detail's number and title (a hand snapshot
/// says "Snapshot", which no search finds), the scale is 1 with Rect the page's size (a hand snapshot keeps the zoom it was taken at,
/// 1.97 in the trial), and the IDs are derived from the detail number so the same details write the same bytes.
/// </summary>
internal static class BluebeamToolSetFile
{
    private const string StampType = "Bluebeam.PDF.Annotations.AnnotationBRXStamp";
    private const string Crlf = "\r\n";
    private static readonly Regex PointerPattern = new("BBObjPtr_([A-Z]{16})", RegexOptions.CultureInvariant);

    internal static void Write(Stream output, string setTitle, IReadOnlyList<BluebeamTool> tools)
    {
        var ordered = tools.OrderBy(t => t.DetailNumber.Trim(), StringComparer.Ordinal).ToList();
        var usedIds = new HashSet<string>(StringComparer.Ordinal);
        var text = new StringBuilder();
        text.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>").Append(Crlf);
        text.Append("<BluebeamRevuToolSet Version=\"1\">").Append(Crlf);
        text.Append("  <Title>").Append(Pack(Encoding.UTF8.GetBytes(setTitle))).Append("</Title>").Append(Crlf);
        for (var i = 0; i < ordered.Count; i++)
        {
            AppendTool(text, ordered[i], i, usedIds);
        }

        text.Append("</BluebeamRevuToolSet>");
        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetPreamble().Concat(Encoding.UTF8.GetBytes(text.ToString())).ToArray();
        output.Write(bytes, 0, bytes.Length);
    }

    private static void AppendTool(StringBuilder text, BluebeamTool tool, int index, HashSet<string> usedIds)
    {
        var seed = tool.DetailNumber.Trim();
        var page = PageObjects.Read(tool.Page, reference => NewId(seed, $"obj {reference.ObjectNumber} {reference.Generation}", usedIds));
        var stampId = NewId(seed, "stamp", usedIds);
        var pageFormId = NewId(seed, "page", usedIds);
        var name = NewId(seed, "name", usedIds);

        var (x0, y0, x1, y1) = page.Box;
        var width = x1 - x0;
        var height = y1 - y0;

        // The stamp form, as the stock snapshot's: a clip to the box, then the drawing as the nested form /BBA1.
        var stampContent = Latin1($"q {Num(x0)} {Num(y1)} m {Num(x0)} {Num(y0)} l {Num(x1)} {Num(y0)} l {Num(x1)} {Num(y1)} l h W* n q 1 0 0 1 0 0 cm /BBA1 Do Q Q");
        var stamp = StreamObject(
            $"<</Length {stampContent.Length}/FormType 1/Subtype/Form/Type/XObject/Resources<</ProcSet[/PDF/Text]/XObject<</BBA1/BBObjPtr_{pageFormId}>>>>"
            + $"/Matrix[1 0 0 1 {Num(-x0)} {Num(-y0)}]/BBox[{Num(x0)} {Num(y0)} {Num(x1)} {Num(y1)}]>>",
            stampContent);
        var drawing = Deflate(page.Content);
        var pageForm = StreamObject(
            $"<</Length {drawing.Length}/Type/XObject/Subtype/Form/BBox[{Num(x0)} {Num(y0)} {Num(x1)} {Num(y1)}]/Resources{page.Resources}/Filter/FlateDecode>>",
            drawing);

        text.Append("  <ToolChestItem Version=\"1\">").Append(Crlf);
        AppendResource(text, stampId, stamp);
        AppendResource(text, pageFormId, pageForm);
        foreach (var (id, data) in page.Objects)
        {
            AppendResource(text, id, data);
        }

        var raw = $"<</TmpScaleX 1/TmpScaleY 1/TmpBorderIndicator true/IT/StampSnapshot/AP<</N/BBObjPtr_{stampId}>>/Rotation 0/Subj{PdfText(tool.Name)}"
            + $"/Subtype/Stamp/Rect[0 0 {Num(width)} {Num(height)}]/F 4/C[1 0 0]/BS<</W 0/S/S/Type/Border>>>>";
        text.Append("    <Name>").Append(name).Append("</Name>").Append(Crlf);
        text.Append("    <Type>").Append(StampType).Append("</Type>").Append(Crlf);
        text.Append("    <Raw>").Append(Pack(Latin1(raw))).Append("</Raw>").Append(Crlf);
        text.Append("    <X>0</X>").Append(Crlf);
        text.Append("    <Y>0</Y>").Append(Crlf);
        text.Append("    <Index>").Append(index.ToString(CultureInfo.InvariantCulture)).Append("</Index>").Append(Crlf);
        text.Append("    <Mode>drawing</Mode>").Append(Crlf);
        text.Append("  </ToolChestItem>").Append(Crlf);
    }

    private static void AppendResource(StringBuilder text, string id, byte[] data)
    {
        text.Append("    <Resources>").Append(Crlf);
        text.Append("      <ID>").Append(Pack(Latin1(id))).Append("</ID>").Append(Crlf);
        text.Append("      <Data>").Append(Pack(data)).Append("</Data>").Append(Crlf);
        text.Append("    </Resources>").Append(Crlf);
    }

    private static byte[] StreamObject(string dictionary, byte[] content)
        => Latin1(dictionary + "\nstream\n").Concat(content).Concat(Latin1("\nendstream")).ToArray();

    /// <summary>16 capital letters, as Bluebeam's IDs, derived from the detail and the object so a rewrite gives the same file.</summary>
    private static string NewId(string seed, string what, HashSet<string> used)
    {
        for (var attempt = 0; ; attempt++)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{seed}|{what}|{attempt}"));
            var id = new string(hash.Take(16).Select(b => (char)('A' + (b % 26))).ToArray());
            if (used.Add(id)) return id;
        }
    }

    internal static string Pack(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(data, 0, data.Length);
        }

        return Convert.ToHexString(ms.ToArray()).ToLowerInvariant();
    }

    internal static byte[] Unpack(string hex)
    {
        using var input = new MemoryStream(Convert.FromHexString(hex.Trim()));
        using var z = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        z.CopyTo(output);
        return output.ToArray();
    }

    private static byte[] Deflate(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(data, 0, data.Length);
        }

        return ms.ToArray();
    }

    private static byte[] Latin1(string s) => Encoding.Latin1.GetBytes(s);

    internal static string Num(double v)
    {
        var r = Math.Round(v, 5);
        if (r == 0) return "0";
        return r.ToString("0.#####", CultureInfo.InvariantCulture);
    }

    /// <summary>A PDF text string: literal when plain ASCII (as the stock "Single Door"), else UTF-16BE hex with its BOM (as a stock
    /// Contents is written).</summary>
    internal static string PdfText(string s)
    {
        if (s.All(c => c >= 0x20 && c < 0x7F))
        {
            return "(" + s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)") + ")";
        }

        return "<feff" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(s)).ToLowerInvariant() + ">";
    }

    internal static BluebeamToolSetReadBack Read(string path)
    {
        using var fs = File.OpenRead(path);
        return Read(fs);
    }

    /// <summary>Reads a tool set the way it is laid out (ours or Bluebeam's): every packed value unpacked, every pointer checked.</summary>
    internal static BluebeamToolSetReadBack Read(Stream input)
    {
        var doc = XDocument.Load(input);
        var root = doc.Root ?? throw new InvalidDataException("Empty tool set.");
        if (root.Name.LocalName != "BluebeamRevuToolSet") throw new InvalidDataException($"Not a Bluebeam tool set: <{root.Name.LocalName}>.");
        var title = Encoding.UTF8.GetString(Unpack(root.Element("Title")?.Value ?? throw new InvalidDataException("No Title.")));
        var tools = new List<BluebeamToolReadBack>();
        foreach (var item in root.Elements("ToolChestItem"))
        {
            var resources = item.Elements("Resources").ToDictionary(
                r => Encoding.Latin1.GetString(Unpack(r.Element("ID")!.Value)),
                r => Encoding.Latin1.GetString(Unpack(r.Element("Data")!.Value)),
                StringComparer.Ordinal);
            var raw = Encoding.Latin1.GetString(Unpack(item.Element("Raw")!.Value));
            var unresolved = resources.Values.Append(raw)
                .SelectMany(v => PointerPattern.Matches(v).Select(m => m.Groups[1].Value))
                .Where(id => !resources.ContainsKey(id)).Distinct().ToList();
            var rect = Regex.Match(raw, @"/Rect\[([^\]]*)\]").Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            var ap = Regex.Match(raw, @"/AP<</N/BBObjPtr_([A-Z]{16})>>").Groups[1].Value;
            tools.Add(new BluebeamToolReadBack(
                item.Element("Name")?.Value ?? "",
                item.Element("Type")?.Value ?? "",
                ReadPdfText(raw, "Subj"),
                raw,
                int.TryParse(item.Element("Index")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) ? index : -1,
                rect.Length == 4 ? rect[2] - rect[0] : 0,
                rect.Length == 4 ? rect[3] - rect[1] : 0,
                resources.Count,
                resources.TryGetValue(ap, out var appearance) ? appearance : "",
                unresolved));
        }

        return new BluebeamToolSetReadBack(title, tools);
    }

    private static string ReadPdfText(string dictionary, string key)
    {
        var m = Regex.Match(dictionary, $@"/{key}(\((?:\\.|[^\\)])*\)|<[0-9A-Fa-f]*>)");
        if (!m.Success) return "";
        var v = m.Groups[1].Value;
        if (v.StartsWith('<'))
        {
            var bytes = Convert.FromHexString(v[1..^1]);
            return bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF
                ? Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2)
                : Encoding.Latin1.GetString(bytes);
        }

        return Regex.Replace(v[1..^1], @"\\(.)", "$1");
    }

    /// <summary>
    /// The objects of a one-page PDF as Bluebeam keeps a snapshot's: the page's content (its streams joined, unfiltered), its Resources
    /// written inline, and every indirect object they reach as a resource of its own, a reference "n g R" written /BBObjPtr_ID.
    /// </summary>
    private sealed class PageObjects
    {
        internal (double X0, double Y0, double X1, double Y1) Box { get; private init; }
        internal byte[] Content { get; private init; } = Array.Empty<byte>();
        internal string Resources { get; private init; } = "<<>>";
        internal List<(string Id, byte[] Data)> Objects { get; } = new();

        internal static PageObjects Read(byte[] pdf, Func<IndirectReference, string> newId)
        {
            using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
            if (document.NumberOfPages != 1) throw new InvalidDataException($"A tool is one page; this PDF has {document.NumberOfPages}.");
            var page = document.GetPage(1);
            if (page.Rotation.Value != 0) throw new InvalidDataException($"A rotated page ({page.Rotation.Value}) is not written as a tool.");
            var media = page.MediaBox.Bounds;
            var ids = new Dictionary<IndirectReference, string>();
            var queue = new Queue<IndirectReference>();
            string IdOf(IndirectReference r)
            {
                if (!ids.TryGetValue(r, out var id))
                {
                    id = newId(r);
                    ids[r] = id;
                    queue.Enqueue(r);
                }

                return id;
            }

            IToken Resolve(IToken t) => t is IndirectReferenceToken r ? document.Structure.GetObject(r.Data).Data : t;

            var dictionary = page.Dictionary;
            if (!dictionary.TryGet(NameToken.Resources, out var resourcesToken)) throw new InvalidDataException("The page has no Resources.");
            var resources = new MemoryStream();
            WriteToken(resources, Resolve(resourcesToken), IdOf);

            var content = new MemoryStream();
            if (dictionary.TryGet(NameToken.Contents, out var contentsToken))
            {
                var parts = Resolve(contentsToken) is ArrayToken array ? array.Data.Select(Resolve).ToList() : new List<IToken> { Resolve(contentsToken) };
                foreach (var part in parts)
                {
                    if (part is not StreamToken stream) throw new InvalidDataException("A page content that is not a stream.");
                    var bytes = Unfiltered(stream);
                    content.Write(bytes, 0, bytes.Length);
                    content.WriteByte((byte)'\n');
                }
            }

            var result = new PageObjects
            {
                Box = (media.Left, media.Bottom, media.Right, media.Top),
                Content = content.ToArray(),
                Resources = Encoding.Latin1.GetString(resources.ToArray()),
            };
            while (queue.Count > 0)
            {
                var reference = queue.Dequeue();
                var ms = new MemoryStream();
                WriteToken(ms, document.Structure.GetObject(reference).Data, IdOf);
                result.Objects.Add((ids[reference], ms.ToArray()));
            }

            return result;
        }

        private static byte[] Unfiltered(StreamToken stream)
        {
            stream.StreamDictionary.TryGet(NameToken.Filter, out var filter);
            var name = filter switch
            {
                null => null,
                NameToken n => n.Data,
                ArrayToken { Data.Count: 0 } => null,
                ArrayToken { Data.Count: 1 } a when a.Data[0] is NameToken n1 => n1.Data,
                _ => "several",
            };
            if (name is null) return stream.Data.ToArray();
            if (name != "FlateDecode") throw new InvalidDataException($"A page content filtered /{name} is not written as a tool.");
            using var input = new MemoryStream(stream.Data.ToArray());
            using var z = new ZLibStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            z.CopyTo(output);
            return output.ToArray();
        }

        private static void WriteToken(Stream o, IToken token, Func<IndirectReference, string> idOf)
        {
            switch (token)
            {
                case StreamToken stream:
                    var data = stream.Data.ToArray();
                    var dict = stream.StreamDictionary.Data
                        .Where(kv => kv.Key != NameToken.Length.Data)
                        .ToDictionary(kv => kv.Key, kv => kv.Value);
                    W(o, "<</Length " + data.Length.ToString(CultureInfo.InvariantCulture));
                    WriteEntries(o, dict, idOf);
                    W(o, ">>\nstream\n");
                    o.Write(data, 0, data.Length);
                    W(o, "\nendstream");
                    break;
                case DictionaryToken d:
                    W(o, "<<");
                    WriteEntries(o, d.Data, idOf);
                    W(o, ">>");
                    break;
                case ArrayToken a:
                    W(o, "[");
                    for (var i = 0; i < a.Data.Count; i++)
                    {
                        if (i > 0 && NeedsSpace(a.Data[i])) W(o, " ");
                        WriteToken(o, a.Data[i], idOf);
                    }

                    W(o, "]");
                    break;
                case NameToken n:
                    W(o, "/" + EscapeName(n.Data));
                    break;
                case NumericToken num:
                    W(o, Num((double)num.Data));
                    break;
                case BooleanToken b:
                    W(o, b.Data ? "true" : "false");
                    break;
                case NullToken:
                    W(o, "null");
                    break;
                case IndirectReferenceToken r:
                    W(o, "/BBObjPtr_" + idOf(r.Data));
                    break;
                case HexToken h:
                    W(o, "<" + Convert.ToHexString(h.Bytes.ToArray()).ToLowerInvariant() + ">");
                    break;
                case StringToken s:
                    W(o, "<" + Convert.ToHexString(s.GetBytes()).ToLowerInvariant() + ">");
                    break;
                default:
                    throw new InvalidDataException($"A PDF value of kind {token.GetType().Name} is not written as a tool.");
            }
        }

        private static void WriteEntries(Stream o, IReadOnlyDictionary<string, IToken> entries, Func<IndirectReference, string> idOf)
        {
            foreach (var (key, value) in entries)
            {
                W(o, "/" + EscapeName(key));
                if (NeedsSpace(value)) W(o, " ");
                WriteToken(o, value, idOf);
            }
        }

        private static bool NeedsSpace(IToken t) => t is NumericToken or BooleanToken or NullToken;

        private static string EscapeName(string name)
        {
            var sb = new StringBuilder();
            foreach (var b in Encoding.UTF8.GetBytes(name))
            {
                if (b < 0x21 || b > 0x7E || "#()<>[]{}/%".IndexOf((char)b) >= 0) sb.Append('#').Append(b.ToString("X2", CultureInfo.InvariantCulture));
                else sb.Append((char)b);
            }

            return sb.ToString();
        }

        private static void W(Stream o, string s)
        {
            var bytes = Encoding.Latin1.GetBytes(s);
            o.Write(bytes, 0, bytes.Length);
        }
    }
}
