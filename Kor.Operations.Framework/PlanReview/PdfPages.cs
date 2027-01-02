using System.Security.Cryptography;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// THE PAGES OF A PDF, off its own page tree: how many there are, and a hash of what each holds (its drawing, fonts, pictures and markups, followed through the file), so that a page that did not
/// change is known again in a later issue of the same PDF, wherever its objects stand in the file.
/// Errs to the safe side: a page whose font or picture was merely packed anew counts as changed and is read again. DOES NOT COVER: whether two pages look the same.
/// </summary>
internal static class PdfPages
{
    private const int Deepest = 400;   // a file whose objects hang deeper than this is broken, or made to be

    /// <summary>One hash a page, in order. Throws <see cref="IOException"/> when the PDF cannot be opened or holds no page.</summary>
    internal static List<string> Hashes(string path) => Opened(path, pdf =>
    {
        var known = new Dictionary<IndirectReference, string>();
        var pages = new List<string>();
        Walk(pdf, pdf.Structure.Catalog.CatalogDictionary.Data["Pages"], new(), known, pages, 0);
        return pages.Count > 0 ? pages : throw new IOException("it holds no page");
    });

    /// <summary>The words of these pages, each page's in lines; a page without any, or not reached within <paramref name="within"/>, is not there.</summary>
    internal static Dictionary<int, List<string>> Words(string path, IEnumerable<int> pages, TimeSpan within) => Opened(path, pdf =>
    {
        var (clock, said) = (System.Diagnostics.Stopwatch.StartNew(), new Dictionary<int, List<string>>());
        foreach (var page in pages.TakeWhile(_ => clock.Elapsed < within))
            if (pdf.GetPage(page).GetWords().Select(w => w.Text).Chunk(25).Select(w => string.Join(' ', w)).ToList() is { Count: > 0 } lines) said[page] = lines;
        return said;
    });

    private static T Opened<T>(string path, Func<PdfDocument, T> use)
    {
        try
        {
            byte[] whole;   // off the disk in one go: the library goes back and forth in it
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) file.ReadExactly(whole = new byte[file.Length]);
            using var pdf = PdfDocument.Open(whole);
            return use(pdf);
        }
        catch (Exception e) when (e is not (OutOfMemoryException or IOException or UnauthorizedAccessException)) { throw new IOException($"it cannot be opened as a PDF ({e.Message.Split('\n')[0].Trim()})", e); }   // the library throws many kinds
    }

    private static IToken Followed(PdfDocument pdf, IToken token)
    {
        for (var i = 0; token is IndirectReferenceToken r && i < Deepest; i++) token = pdf.Structure.GetObject(r.Data).Data;
        return token;
    }

    /// <param name="handedDown">what a page takes from the nodes above it when it does not say it itself.</param>
    private static void Walk(PdfDocument pdf, IToken node, Dictionary<string, IToken> handedDown, Dictionary<IndirectReference, string> known, List<string> pages, int deep)
    {
        if (deep > Deepest) throw new IOException("its page tree has no end");
        if (Followed(pdf, node) is not DictionaryToken n) throw new IOException("its page tree is broken");
        if (n.Data.TryGetValue("Kids", out var kids) && Followed(pdf, kids) is ArrayToken a)
        {
            handedDown = new(handedDown);
            foreach (var name in new[] { "Resources", "MediaBox", "CropBox", "Rotate" }) if (n.Data.TryGetValue(name, out var v)) handedDown[name] = v;
            foreach (var kid in a.Data) Walk(pdf, kid, handedDown, known, pages, deep + 1);
            return;
        }
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var whole = new Dictionary<string, IToken>(handedDown);
        foreach (var (name, v) in n.Data) whole[name] = v;
        Add(pdf, new DictionaryToken(whole.ToDictionary(k => NameToken.Create(k.Key), k => k.Value)), hash, known, [], 0);
        pages.Add(Text(hash));
    }

    private static string Text(IncrementalHash hash) => Convert.ToHexString(hash.GetHashAndReset())[..32];

    /// <summary>What says nothing of how the page looks, or leads back up to the whole document.</summary>
    private static readonly HashSet<string> Aside = ["Parent", "P", "Metadata", "LastModified", "PieceInfo", "StructParents", "StructParent"];

    private static void Add(PdfDocument pdf, IToken token, IncrementalHash hash, Dictionary<IndirectReference, string> known, HashSet<IndirectReference> open, int deep)
    {
        if (deep > Deepest) throw new IOException("its objects hang together without end");
        void Say(string s) => hash.AppendData(Encoding.UTF8.GetBytes(s + "\n"));
        switch (token)
        {
            case IndirectReferenceToken r:
                if (!known.TryGetValue(r.Data, out var said))
                {
                    if (!open.Add(r.Data)) { Say("(round)"); return; }
                    var to = Followed(pdf, token);
                    if (to is DictionaryToken d && d.Data.TryGetValue("Type", out var type) && Followed(pdf, type) is NameToken { Data: "Page" or "Pages" or "Catalog" }) said = "(a page)";   // a link to another page is not its content
                    else
                    {
                        using var its = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        Add(pdf, to, its, known, open, deep + 1);
                        said = Text(its);
                    }
                    known[r.Data] = said;
                    open.Remove(r.Data);
                }
                Say(said);
                return;
            case StreamToken s:
                Add(pdf, s.StreamDictionary, hash, known, open, deep + 1);
                hash.AppendData(s.Data.Span);
                return;
            case DictionaryToken d:
                Say("<<");
                foreach (var (name, v) in d.Data.Where(k => !Aside.Contains(k.Key)).OrderBy(k => k.Key, StringComparer.Ordinal)) { Say(name); Add(pdf, v, hash, known, open, deep + 1); }
                Say(">>");
                return;
            case ArrayToken a:
                Say("[");
                foreach (var v in a.Data) Add(pdf, v, hash, known, open, deep + 1);
                Say("]");
                return;
            default:
                Say(token.ToString()!);
                return;
        }
    }
}
