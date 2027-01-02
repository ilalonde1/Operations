using System.Globalization;
using System.Text;
using System.Text.Json;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// WHAT REALLY CAME BACK to a session, or to a helper of it: the results of its Read calls, off its own transcripts and nothing else (item 2, Ian, 1 Jan 2027). Kept as read-&lt;session&gt;.json: how far
/// each transcript was looked through, where in it each result stands, and by its content's hash each thing seen whole (<see cref="Sources.Thing"/>), when and from where. All but <see cref="Kept.Mine"/>
/// can be made again from the transcripts, so a damaged file is.
/// COUNTS FOR NOTHING: a call that failed; lines the tool cut off (the result says how many came); what a shell printed; what a session says it read.
/// DOES NOT COVER: what the session's memory has lost since. SAME-CLASS MISS: a PDF or picture put in the place of one of the same size with an older date, after the other was read.
/// </summary>
internal static class WhatWasRead
{
    /// <param name="File">the transcript, and where in it the line stands.</param>
    /// <param name="Type">text, pdf (all its pages), parts (some pages), or what else the tool calls it.</param>
    /// <param name="First">the first line or page, <paramref name="Count"/> how many came (of a whole PDF or a picture 1, when it was in the result).</param>
    internal sealed record Came(DateTimeOffset At, string File, long Offset, int Length, string Path, string Type, int First, int Count, long Size);

    /// <param name="Print">its kept words were opened, not the thing itself.</param>
    internal sealed record Seen(DateTimeOffset At, string Where, bool Print = false);

    /// <param name="Asked">the Read calls whose result has not been seen yet: call id to path. A picture's result does not name its file.</param>
    /// <param name="Mine">files this session has changed since it read them whole, or made; in small letters.</param>
    internal sealed record Kept(Dictionary<string, long> Upto, Dictionary<string, string> Asked, List<Came> Came, Dictionary<string, Seen> Seen, HashSet<string> Mine);

    internal static string FileOf(string session) => SessionFile.Path_("read", session);

    private static Kept Whole(Kept? k) => k is { Upto: not null, Asked: not null, Came: not null, Seen: not null, Mine: not null } ? k : new([], [], [], [], []);

    /// <summary>What came back up to now, with whatever <paramref name="use"/> adds to it kept; it gives back whether it added anything.</summary>
    internal static void Use(string session, string? transcript, Func<Kept, bool> use) => SessionFile.Change<Kept>(FileOf(session), held =>
    {
        var kept = Whole(held);
        var added = false;
        foreach (var file in Transcripts(session, transcript)) added |= LookThrough(file, kept);
        return use(kept) || added ? kept : null;
    }, overDamage: true);

    internal static Kept Of(string session)
    {
        try { return Whole(SessionFile.Read<Kept>(FileOf(session))); } catch (IOException) { return Whole(null); }
    }

    /// <summary>The things other sessions have read, by their content.</summary>
    internal static Dictionary<string, (DateTimeOffset At, string Session)> ByOthers(string session)
    {
        var all = new Dictionary<string, (DateTimeOffset, string)>();
        foreach (var file in SessionFile.All("read", "", ".json").Where(f => !f.Equals(FileOf(session), StringComparison.OrdinalIgnoreCase)))
            try { foreach (var (hash, seen) in Whole(SessionFile.Read<Kept>(file)).Seen.Where(s => !s.Value.Print)) all[hash] = (seen.At, Path.GetFileNameWithoutExtension(file)["read-".Length..]); }
            catch (IOException) { }   // one that cannot be read has read nothing
        return all;
    }

    // ---- the transcripts --------------------------------------------------------------------------------------------------------------

    internal static readonly string Projects = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");

    /// <summary>The session's own, and its helpers' (a folder of its name beside it). <paramref name="own"/> null = look for it: a command is not told where it stands.</summary>
    private static IEnumerable<string> Transcripts(string session, string? own)
    {
        own ??= Directory.Exists(Projects) ? Directory.EnumerateDirectories(Projects).Select(d => Path.Combine(d, session + ".jsonl")).FirstOrDefault(File.Exists) : null;
        if (own is null || !File.Exists(own)) return [];
        own = Path.GetFullPath(own);   // one name for it, however it was given
        var helpers = Path.Combine(Path.GetDirectoryName(own)!, session, "subagents");
        return Directory.Exists(helpers) ? Directory.GetFiles(helpers, "*.jsonl", SearchOption.AllDirectories).Prepend(own) : [own];
    }

    /// <summary>Adds the Read results that stand after where it stopped last time; a line still being written waits for the next time.</summary>
    private static bool LookThrough(string file, Kept kept)
    {
        using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        var from = kept.Upto.GetValueOrDefault(file);
        if (f.Length == from) return false;
        if (f.Length < from) { from = 0; kept.Came.RemoveAll(c => c.File == file); }   // another file by that name
        var buffer = new byte[(int)Math.Min(f.Length - from, 4 << 20) + 1];
        var held = 0;
        for (f.Seek(from, SeekOrigin.Begin); ;)
        {
            if (held == buffer.Length) Array.Resize(ref buffer, checked(buffer.Length * 2));
            var got = f.Read(buffer, held, buffer.Length - held);
            if (got == 0) break;
            held += got;
            var at = 0;
            for (int n; (n = buffer.AsSpan(at, held - at).IndexOf((byte)'\n')) >= 0; at += n + 1)
                if (buffer.AsSpan(at, n) is var line && (line.IndexOf("\"name\":\"Read\""u8) >= 0 || line.IndexOf("\"toolUseResult\":{"u8) >= 0 && line.IndexOf("\"file\":{"u8) >= 0)) Take(buffer.AsMemory(at, n), file, from + at, kept);
            buffer.AsSpan(at, held - at).CopyTo(buffer);
            (from, held) = (from + at, held - at);
        }
        kept.Upto[file] = from;
        return true;
    }

    private static void Take(ReadOnlyMemory<byte> line, string file, long offset, Kept kept)
    {
        try
        {
            using var d = JsonDocument.Parse(line);
            foreach (var call in Parts(d.RootElement).Where(c => S(d.RootElement, "type") == "assistant" && S(c, "type") == "tool_use" && S(c, "name") == "Read"))   // other lines repeat old calls
                if (S(call, "id") is { } asked && call.TryGetProperty("input", out var input) && S(input, "file_path") is { } named) kept.Asked[asked] = named;
            if (Result(d.RootElement) is not { } r || Parts(d.RootElement).Select(c => S(c, "tool_use_id")).FirstOrDefault(i => i is not null) is not { } id || !kept.Asked.Remove(id, out var path)) return;
            path = S(r.File, "filePath") ?? path;
            if (!Path.IsPathFullyQualified(path) || !DateTimeOffset.TryParse(S(d.RootElement, "timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)) return;
            var type = S(r.All, "type") ?? "";
            kept.Came.Add(new(at, file, offset, line.Length, Path.GetFullPath(path), type, (int)(type == "text" ? N(r.File, "startLine") : N(r.All, "firstPage")), type is "pdf" or "image" ? S(r.File, "base64") is { Length: > 0 } ? 1 : 0 : (int)N(r.File, type == "text" ? "numLines" : "count"), N(r.File, "originalSize")));
        }
        catch (Exception e) when (e is JsonException or ArgumentException) { }   // a broken line, or a path no file can have
    }

    private static IEnumerable<JsonElement> Parts(JsonElement line) =>
        line.ValueKind == JsonValueKind.Object && line.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.Object && m.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.Array ? c.EnumerateArray().ToList() : [];

    /// <summary>A Read's result: other tools name a file too, but not in a part called file.</summary>
    private static (JsonElement All, JsonElement File)? Result(JsonElement line) =>
        S(line, "type") == "user" && line.TryGetProperty("toolUseResult", out var all) && all.ValueKind == JsonValueKind.Object && all.TryGetProperty("file", out var f) && f.ValueKind == JsonValueKind.Object ? (all, f) : null;

    private static string? S(JsonElement o, string name) => ApprovalPrompt.S(o, name);
    private static long N(JsonElement o, string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;

    // ---- what it shows ----------------------------------------------------------------------------------------------------------------

    /// <summary>Which of these lines (the file's, as it is now) came back just so.</summary>
    internal static bool[] Lines(string[] now, IEnumerable<Came> came)
    {
        var seen = new bool[now.Length];
        foreach (var c in came.Where(c => c.Type == "text"))
        {
            if (TextAt(c)?.Split('\n') is not { } lines) continue;
            for (var i = 0; i < Math.Min(lines.Length, c.Count) && c.First - 1 + i < now.Length; i++)
                if (c.First - 1 + i is >= 0 and var k && lines[i].TrimStart('\uFEFF').TrimEnd('\r') == now[k]) seen[k] = true;
        }
        return seen;
    }

    private static string? TextAt(Came c)
    {
        try
        {
            using var f = new FileStream(c.File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            f.Seek(c.Offset, SeekOrigin.Begin);
            var line = new byte[c.Length];
            f.ReadExactly(line);
            using var d = JsonDocument.Parse(line);
            return Result(d.RootElement) is { } r ? S(r.File, "content") : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }   // the transcript is gone or another: nothing came back that can be shown
    }

    /// <summary>The picture (page 0), or this page of the PDF, came back while it was as it is now.</summary>
    internal static bool Shown(FileInfo now, int page, IEnumerable<Came> came) => came.Any(c =>
        c.Count > 0 && c.Size == now.Length && c.At.UtcDateTime >= now.LastWriteTimeUtc && (c.Type == "parts" ? page >= c.First && page < c.First + c.Count : c.Type == (page > 0 ? "pdf" : "image")));
}
