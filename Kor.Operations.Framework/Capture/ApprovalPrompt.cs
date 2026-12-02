using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.Capture;

/// <summary>
/// CoordinatorApproval's typed-prompt predicate, shared by ingestion and historical replay. Covers CLI typed/queued
/// text, session, provenance and nonfuture timestamps; no token or age policy here. The observed mid-turn attachment
/// needs commandMode=prompt, humanTurn=true and explicit human origin (record #133556); suggestion_accepted stays out.
/// Does not authenticate the OS user or a forged transcript. Same-class miss: a future Claude attachment shape without
/// these fields is not recorded, even when Ian typed it. capture-ask's origin is deliberately never consulted.
/// </summary>
public static class ApprovalPrompt
{
    public static bool Typed(JsonElement root, string session, DateTimeOffset now,
        out DateTimeOffset at, out string text, out string source)
    {
        at = default; text = ""; source = "";
        if (S(root, "sessionId") != session || S(root, "entrypoint") != "cli"
            || True(root, "isMeta") || True(root, "isSidechain") || NonNull(root, "toolUseResult") || NonHuman(root)) return false;
        JsonElement content;
        if (S(root, "type") == "user")
        {
            source = S(root, "promptSource") ?? "";
            if (source is not ("typed" or "queued") || !root.TryGetProperty("message", out var message)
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

    /// <summary>Row 9490 (4a), Ian 2 Dec 11:1x "You were supposed to be the new coordinator that took over. This was
    /// explicit." A typed prompt that names a session's ROLE is kept as an ian-typed row like an approval, so a later
    /// `kor role set` on that session can see it. An INSTRUCTION, not a mention (review 4523): 'you are / you're /
    /// you’re / you were ... coordinator' within one clause, 'on standby' / 'on stand-by', 'take(s) / took over',
    /// 'successor' (review 4525). 'Tell the
    /// coordinator X' is not kept. The role these name is coordinator. DOES NOT COVER a role given in other words
    /// ('you lead this now'). Same-class miss: 'you're the boss now'.</summary>
    public static readonly Regex RoleWords = new(
        @"\b(?:you(?:['’]re|\s+are|\s+were)\b[^.\n]{0,60}?\bcoordinator\b|on\s+stand-?by\b|(?:takes?|took)\s+over\b|successor\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    public static bool NamesRole(string text) => Lines(text).Any(RoleWords.IsMatch);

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
