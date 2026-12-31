using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.Capture;

/// <summary>
/// What Ian typed himself in every KOR session on this PC, for the already-said question (PushBack.AlreadySaid.cs). COVERS: the main transcripts in
/// the folders of the KOR repos and their worktrees (<see cref="PlanReview.Reviewer.SearchRepos"/>); a prompt counts as his only by
/// <see cref="ApprovalPrompt.Typed"/> (the approval store's own test: typed or queued by a human at an interactive session), so a hook's, a
/// peer's, a helper's and a headless session's text never does. Pasted blocks are cut out, credentials masked, each line cut to <see cref="LineChars"/>.
/// KEPT READY: a file beside the recall index holds the last days' lines and how far each transcript was read, so a call reads only what is new;
/// a missing or unreadable file is read again whole. It is never proof of an approval: that is <see cref="ApprovalStore"/>'s, from the database.
/// DOES NOT COVER: a prompt with a picture in it; what he typed on another PC, in a personal repo or in the console; a suggestion he accepted
/// instead of typing; text he pasted without Claude Code marking it as pasted (one that opens as a brief does, over
/// <see cref="LineChars"/> characters, is left out). SAME-CLASS MISS: a short order he pasted from another window counts as typed.
/// </summary>
public static class TypedLines
{
    public const int Days = 10;
    public const int LineChars = 600;
    public const int MostChars = 90_000;
    private const int MinChars = 8;

    public sealed record Line(DateTimeOffset At, string Session, string Text);

    private sealed record Kept(Dictionary<string, long> Read, List<Line> Lines);

    private static readonly Regex Pasted = new(@"<pasted_content[\s\S]*?(</pasted_content[^>]*>|$)", RegexOptions.CultureInvariant);
    private static readonly Regex NotHis = new(@"^(<|Stop hook|This session is being|\[Request|Caveat)", RegexOptions.CultureInvariant);
    private static readonly Regex Brief = new(@"^(You are |Serves:|Base directory|A working session)", RegexOptions.CultureInvariant);

    /// <summary>A repo's transcripts are in its own folder's name with every other character a dash; its worktrees' folders start with it.</summary>
    public static bool KorFolder(string name) => PlanReview.Reviewer.SearchRepos.Any(r =>
    {
        var folder = Regex.Replace(Path.Combine(PlanReview.Reviewer.SearchRoot, r), "[^A-Za-z0-9]", "-");
        return name.Equals(folder, StringComparison.OrdinalIgnoreCase) || name.StartsWith(folder + "-", StringComparison.OrdinalIgnoreCase);
    });

    /// <summary>His lines since <paramref name="since"/>, oldest first. <paramref name="keep"/> is the file kept between calls; null reads
    /// everything and keeps nothing (a replay).</summary>
    public static IReadOnlyList<Line> Read(string projects, DateTimeOffset since, DateTimeOffset now, string? keep)
    {
        var kept = Load(keep);
        var files = new DirectoryInfo(projects).EnumerateDirectories().Where(d => KorFolder(d.Name))
            .SelectMany(d => d.EnumerateFiles("*.jsonl", SearchOption.TopDirectoryOnly)).Where(f => f.LastWriteTimeUtc >= since.UtcDateTime).ToList();
        var read = new ConcurrentDictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var found = new ConcurrentBag<Line>();
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 6 }, f =>
        {
            var from = kept.Read.GetValueOrDefault(f.FullName);
            if (from == f.Length) { read[f.FullName] = from; return; }
            try { read[f.FullName] = ReadNew(f.FullName, from, now, found.Add); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { read[f.FullName] = from; }   // tried again next call
        });
        var lines = kept.Lines.Concat(found).Where(l => l.At >= since).Distinct().OrderBy(l => l.At).ThenBy(l => l.Session, StringComparer.Ordinal).ToList();
        if (keep is not null) Save(keep, new Kept(new Dictionary<string, long>(read), lines));
        return lines;
    }

    /// <summary>What he had typed before <paramref name="at"/>, in the <see cref="Days"/> days before it, oldest first, at most the last
    /// <see cref="MostChars"/> characters; a line said again within the last six is given once.</summary>
    public static IReadOnlyList<Line> Before(IReadOnlyList<Line> lines, DateTimeOffset at)
    {
        var once = new List<Line>();
        foreach (var l in lines.Where(l => l.At < at && l.At > at.AddDays(-Days)))
            if (!once.TakeLast(6).Any(x => x.Text == l.Text)) once.Add(l);
        var chars = 0;
        var from = once.Count;
        while (from > 0 && (chars += once[from - 1].Text.Length + 25) <= MostChars) from--;
        return once.GetRange(from, once.Count - from);
    }

    /// <summary>The whole lines after byte <paramref name="from"/> (0 when the file is now shorter); returns where the next read starts.</summary>
    private static long ReadNew(string path, long from, DateTimeOffset now, Action<Line> add)
    {
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        if (from > s.Length) from = 0;
        s.Seek(from, SeekOrigin.Begin);
        var buffer = new byte[1 << 20];
        var held = 0;
        for (int n; (n = s.Read(buffer, held, buffer.Length - held)) > 0;)
        {
            held += n;
            var start = 0;
            for (int end; (end = buffer.AsSpan(start, held - start).IndexOf((byte)'\n')) >= 0; start += end + 1)
                if (Of(buffer.AsMemory(start, end), now) is { } line) add(line);
            from += start;
            held -= start;
            buffer.AsSpan(start, held).CopyTo(buffer);
            if (held == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
        }
        return from;
    }

    private static Line? Of(ReadOnlyMemory<byte> raw, DateTimeOffset now)
    {
        var bytes = raw.Span;
        // one marker of the two shapes ApprovalPrompt.Typed takes; inside a quoted transcript the quotes are escaped, so it does not match
        if (bytes.IndexOf("\"promptSource\":\"typed\""u8) < 0 && bytes.IndexOf("\"promptSource\":\"queued\""u8) < 0 && bytes.IndexOf("\"queued_command\""u8) < 0) return null;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var session = ApprovalPrompt.S(doc.RootElement, "sessionId");
            return session is not null && ApprovalPrompt.Typed(doc.RootElement, session, now, out var at, out var text, out _) && His(text) is { } his
                ? new Line(at, session, his) : null;
        }
        // InvalidOperationException: valid JSON whose text is not (half of a surrogate pair); that line is skipped, the rest are read
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>His own words in a typed prompt; null when none are left.</summary>
    internal static string? His(string text)
    {
        text = text.Trim();
        if (NotHis.IsMatch(text) || text.Length > LineChars && Brief.IsMatch(text)) return null;
        text = Pasted.Replace(text, "[pasted]");
        if (text.Replace("[pasted]", "").Trim().Length < MinChars) return null;
        text = Redact.Text(SecretGuard.Mask(text))!;   // before the cut, so no part of a credential is left
        return text.Length <= LineChars ? text : text[..LineChars];
    }

    private static Kept Load(string? keep)
    {
        try
        {
            if (keep is not null && File.Exists(keep) && JsonSerializer.Deserialize<Kept>(File.ReadAllBytes(keep)) is { Read: not null, Lines: not null } kept)
                return kept with { Read = new Dictionary<string, long>(kept.Read, StringComparer.OrdinalIgnoreCase) };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return new Kept(new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase), new List<Line>());
    }

    // Written whole and moved into place. Two sessions at once: the later one stays, and what the other read is read again next time.
    private static void Save(string keep, Kept kept)
    {
        var part = $"{keep}.{Environment.ProcessId}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(keep)!);
            File.WriteAllBytes(part, JsonSerializer.SerializeToUtf8Bytes(kept));
            File.Move(part, keep, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { try { File.Delete(part); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { } }
    }
}
