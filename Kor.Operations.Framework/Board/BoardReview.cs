using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.Board;

/// <summary>Compatibility with Framework/tools/plan_review_guard.py: text_sha, store_dir and the LAST verdict.</summary>
public static class BoardReview
{
    // Python str.isspace(), explicitly including U+001C..U+001F (not .NET whitespace).
    private static readonly char[] PythonWhitespace =
        "\u0009\u000a\u000b\u000c\u000d\u001c\u001d\u001e\u001f\u0020\u0085\u00a0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200a\u2028\u2029\u202f\u205f\u3000".ToCharArray();
    private static readonly UTF8Encoding Utf8 = new(false, true);
    // VERDICT's optional bold, period, dash explanation and CR before $. Python re.IGNORECASE also folds
    // dotted/dotless I into ASCII I, unlike .NET CultureInvariant; spell out that one differing letter.
    private static readonly Regex Verdict = new(
        @"^[ \t]*(?:\*\*)?VERD[Iiİı]CT:[ \t]*(GO|CHANGE)\.?(?:\*\*)?(?:[ \t]*[-–—][^\r\n]*?)?(?:\*\*)?\.?[ \t]*\r?$",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);

    public static string TextSha(string text) => Convert.ToHexString(SHA256.HashData(Utf8.GetBytes(
        string.Join(" ", text.Split(PythonWhitespace, StringSplitOptions.RemoveEmptyEntries))))).ToLowerInvariant();

    public static string StoreDirectory()
    {
        var configured = Environment.GetEnvironmentVariable("PLAN_REVIEW_DIR");
        var path = !string.IsNullOrEmpty(configured) ? configured : Path.Combine(TemporaryDirectory(), "claude-plan-reviews");
        Directory.CreateDirectory(path);
        return path;
    }

    public static string ReviewPath(string text) => Path.Combine(StoreDirectory(), TextSha(text) + ".txt");

    public static string StoredVerdict(string text)
    {
        var path = ReviewPath(text);
        if (!File.Exists(path)) return "";
        // Python encoding='utf-8' preserves a BOM; StreamReader/File.ReadAllText would silently remove it.
        var content = Utf8.GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n").Replace('\r', '\n');
        var matches = Verdict.Matches(content);
        return matches.Count == 0 ? "" : matches[^1].Groups[1].Value.ToUpperInvariant();
    }

    /// <summary>Python tempfile's candidate order and writable-file probe, rather than .NET's TMP-first order.</summary>
    public static string TemporaryDirectory()
    {
        var candidates = new List<string>();
        foreach (var name in new[] { "TMPDIR", "TEMP", "TMP" })
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value) candidates.Add(value);
        if (OperatingSystem.IsWindows())
        {
            var profile = Environment.GetEnvironmentVariable("USERPROFILE");
            if (string.IsNullOrEmpty(profile))
                profile = (Environment.GetEnvironmentVariable("HOMEDRIVE") ?? "") + (Environment.GetEnvironmentVariable("HOMEPATH") ?? "");
            candidates.Add(Path.Combine(string.IsNullOrEmpty(profile) ? "~" : profile, @"AppData\Local\Temp"));
            candidates.Add(Environment.ExpandEnvironmentVariables(@"%SYSTEMROOT%\Temp"));
            candidates.AddRange([@"c:\temp", @"c:\tmp", @"\temp", @"\tmp"]);
        }
        else candidates.AddRange(["/tmp", "/var/tmp", "/usr/tmp"]);
        candidates.Add(Environment.CurrentDirectory);
        foreach (var candidate in candidates)
        {
            try
            {
                var dir = Path.GetFullPath(candidate);
                var probe = Path.Combine(dir, "kor-temp-probe-" + Guid.NewGuid().ToString("N"));
                using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
                    stream.WriteByte(1);
                return dir;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { /* Like tempfile: an absent/unwritable candidate is not selected. Try the next one. */ }
        }
        throw new IOException("No usable temporary directory for the plan-review store");
    }
}
