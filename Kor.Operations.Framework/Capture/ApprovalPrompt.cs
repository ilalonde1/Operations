using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.Capture;

/// <summary>
/// The typed-prompt predicate of ingestion. Covers CLI typed/queued
/// text, session, provenance and nonfuture timestamps; no token or age policy here. The observed mid-turn attachment
/// needs commandMode=prompt, humanTurn=true and explicit human origin (record #133556); suggestion_accepted stays out.
/// Does not authenticate the OS user or a forged transcript. Same-class miss: a future Claude attachment shape without
/// these fields is not recorded, even when Ian typed it. capture-ask's origin is deliberately never consulted.
/// </summary>
public static class ApprovalPrompt
{
    public static bool Typed(JsonElement root, string session, DateTimeOffset now,
        out DateTimeOffset at, out string text, out string source, bool headless = false)
    {
        at = default; text = ""; source = "";
        if (S(root, "sessionId") != session || !(S(root, "entrypoint") == "cli" || headless && S(root, "entrypoint") == "sdk-cli")
            || True(root, "isMeta") || True(root, "isSidechain") || NonNull(root, "toolUseResult") || NonHuman(root)) return false;
        JsonElement content;
        if (S(root, "type") == "user")
        {
            source = S(root, "promptSource") ?? "";
            if (!(source is "typed" or "queued" || headless && source == "sdk") || !root.TryGetProperty("message", out var message)
                || S(message, "role") != "user" || !message.TryGetProperty("content", out content)) return false;
        }
        else if (S(root, "type") == "attachment" && root.TryGetProperty("attachment", out var attachment))
        {
            if (S(attachment, "type") != "queued_command" || S(attachment, "commandMode") != "prompt"
                || !True(attachment, "humanTurn") || True(attachment, "isMeta") || True(attachment, "isSidechain")
                || NonNull(attachment, "toolUseResult") || !attachment.TryGetProperty("origin", out var origin)
                || S(origin, "kind") != "human" || S(root, "promptSource") is not (null or "typed" or "queued")
                || S(attachment, "promptSource") is not (null or "typed" or "queued")
                || !attachment.TryGetProperty("prompt", out content)) return false;
            source = "queued"; // observed attachment has no promptSource; explicit human fields above prove it
        }
        else return false;
        if (content.ValueKind == JsonValueKind.String) text = content.GetString()!;
        else if (content.ValueKind == JsonValueKind.Array && content.EnumerateArray().All(c => S(c, "type") == "text"))
            text = string.Join("\n", content.EnumerateArray().Select(c => S(c, "text")));
        else return false;
        return DateTimeOffset.TryParse(S(root, "timestamp"), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out at) && at <= now;
    }

    private static readonly Regex Token = new(@"\AIAN-APPROVED-[A-Z-]+(?:\s+.*)?\z", RegexOptions.CultureInvariant);
    public static bool CarriesToken(string text) => Lines(text).Any(Token.IsMatch);

    /// <summary>The existing trimmed-line/fence policy. Quoted lines cannot satisfy even an unanchored CLI pattern.</summary>
    public static IEnumerable<string> Lines(string text)
    {
        var fenced = false;
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var clean = line.Trim();
            if (clean.StartsWith("```", StringComparison.Ordinal) || clean.StartsWith("~~~", StringComparison.Ordinal))
            { fenced = !fenced; continue; }
            if (!fenced && !clean.StartsWith('>') && !clean.StartsWith('"') && !clean.StartsWith('\'') && !clean.StartsWith('`'))
                yield return clean;
        }
    }

    internal static string? S(JsonElement root, string key) => root.ValueKind == JsonValueKind.Object
        && root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static bool True(JsonElement root, string key) => root.ValueKind == JsonValueKind.Object
        && root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.True;
    private static bool NonNull(JsonElement root, string key) => root.ValueKind == JsonValueKind.Object
        && root.TryGetProperty(key, out var value) && value.ValueKind != JsonValueKind.Null;
    private static bool NonHuman(JsonElement root) => root.ValueKind == JsonValueKind.Object
        && root.TryGetProperty("origin", out var origin) && S(origin, "kind") is { } kind && kind != "human";
}
