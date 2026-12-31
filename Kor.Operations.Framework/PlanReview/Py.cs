using System.Text;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>The few Python built-ins whose .NET look-alikes differ: str.split() whitespace, s[:n] in code points.</summary>
public static class Py
{
    /// <summary>Python str.isspace(), U+001C..U+001F included (not .NET whitespace).</summary>
    public static readonly char[] Whitespace =
        "\u0009\u000a\u000b\u000c\u000d\u001c\u001d\u001e\u001f\u0020\u0085\u00a0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200a\u2028\u2029\u202f\u205f\u3000".ToCharArray();

    /// <summary>" ".join(s.split())</summary>
    public static string Collapse(string? s) => string.Join(" ", (s ?? "").Split(Whitespace, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>s.split() as a list</summary>
    public static string[] Split(string? s) => (s ?? "").Split(Whitespace, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>s[:n] by code points.</summary>
    public static string Head(string? s, int n)
    {
        s ??= "";
        int i = 0, k = 0;
        while (i < s.Length && k < n)
        {
            i += char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? 2 : 1;
            k++;
        }
        return s[..i];
    }

    /// <summary>Python open(encoding='utf-8', errors='replace').read(): the BOM kept, universal newlines.</summary>
    public static string ReadText(string path) =>
        new UTF8Encoding(false, false).GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n").Replace('\r', '\n');
}
