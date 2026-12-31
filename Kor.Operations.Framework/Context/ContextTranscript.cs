using System.Text;
using System.Text.Json;

namespace Kor.Operations.Framework.Context;

/// <summary>
/// How full a session is, read back from the TAIL of its own transcript (board row 1474): the newest real assistant line's
/// message.usage, input + cache read + cache creation (what the request sent) + output (the next request re-sends it), or the
/// postTokens of a compact_boundary after it. A main transcript's sidechain lines are skipped.
/// DOES NOT COVER: a result not yet on disk; a last <see cref="MaxScan"/> with no usage at all, which reads as 0.
/// </summary>
public static class ContextTranscript
{
    /// <summary>The read starts with the last 2 MB and widens to <see cref="MaxScan"/> only when the tail held no usage at all.</summary>
    public const long FirstScan = 2L << 20;
    public const long MaxScan = 16L << 20;

    /// <summary>The session's context in tokens; 0 = no transcript, or no request in it yet.</summary>
    public static long TokensOf(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return 0;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var len = fs.Length;
        for (var take = Math.Min(len, FirstScan); ; take = Math.Min(len, take * 8))
            // a partial tail with no usage (one huge tool result) must not read as a fresh session (review row 514)
            if (Newest(Tail(fs, len, take)) is { } tokens) return tokens;
            else if (take >= len || take >= MaxScan) return 0;
    }

    private static List<string> Tail(FileStream fs, long len, long take)
    {
        fs.Seek(len - take, SeekOrigin.Begin);
        var buf = new byte[take];
        fs.ReadExactly(buf, 0, (int)take);
        var lines = Encoding.UTF8.GetString(buf).Split('\n').ToList();
        if (take < len) lines.RemoveAt(0);   // a partial first line
        return lines;
    }

    private static long? Newest(IReadOnlyList<string> lines)
    {
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            var raw = lines[i];
            if (!raw.Contains("\"compact_boundary\"", StringComparison.Ordinal) && !raw.Contains("\"type\":\"assistant\"", StringComparison.Ordinal)) continue;
            try
            {
                using var doc = JsonDocument.Parse(raw);
                var d = doc.RootElement;
                if (d.ValueKind != JsonValueKind.Object || d.TryGetProperty("isSidechain", out var sc) && sc.ValueKind == JsonValueKind.True) continue;
                if (S(d, "type") == "system" && S(d, "subtype") == "compact_boundary")
                    return d.TryGetProperty("compactMetadata", out var cm) && cm.ValueKind == JsonValueKind.Object ? N(cm, "postTokens") : 0;
                if (S(d, "type") == "assistant" && d.TryGetProperty("message", out var m) && Usage(m) is > 0 and var used) return used;
            }
            catch (JsonException) { /* a line being written */ }
        }
        return null;
    }

    /// <summary>input + cache read + cache creation + output tokens of an assistant message (0 = none).</summary>
    private static long Usage(JsonElement message)
    {
        if (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object) return 0;
        var input = N(u, "input_tokens") + N(u, "cache_read_input_tokens") + N(u, "cache_creation_input_tokens");
        return input == 0 ? 0 : input + N(u, "output_tokens");
    }

    private static long N(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;

    private static string? S(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
