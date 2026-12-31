using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Board;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// The plan-review store, the SAME files plan_review_guard.py wrote (so its history stays good): %TEMP%\claude-plan-reviews
/// (or PLAN_REVIEW_DIR) holds &lt;sha256 of the whitespace-collapsed text&gt;.txt per review (<see cref="BoardReview"/>'s
/// TextSha / StoreDirectory / StoredVerdict, already the C# reader) and review-ledger.json, the per-session ledger
/// {session: {target: entry}} - the last completed review of each absolute normalized review target, which is what lets
/// accept certify an edited text. The ledger is read and written under the same OS byte lock on
/// review-ledger.json.lock that the Python's msvcrt.locking took, and replaced atomically.
/// Without CLAUDE_CODE_SESSION_ID there is no ledger. DOES NOT COVER: a review in another session, a path renamed between
/// reviews, two reviews of one target at once (the last to finish is the one kept).
/// </summary>
public static class ReviewStore
{
    public static string Directory_() => BoardReview.StoreDirectory();

    public static string ReviewFile(string text) => Path.GetFullPath(Path.Combine(BoardReview.StoreDirectory(), BoardReview.TextSha(text) + ".txt"));

    /// <summary>stored_verdict: GO / CHANGE from the LAST standalone verdict line of the text's review file, else null.</summary>
    public static string? StoredVerdict(string text) => BoardReview.StoredVerdict(text) is { Length: > 0 } v ? v : null;

    public static string? Session() => Environment.GetEnvironmentVariable("CLAUDE_CODE_SESSION_ID") is { Length: > 0 } s ? s : null;

    /// <summary>os.path.normcase(os.path.abspath(path)) on Windows.</summary>
    public static string Target(string path) => Path.GetFullPath(path).Replace('/', '\\').ToLowerInvariant();

    /// <summary>The LAST completed review of this target in this session, or null (always null with no session id); with
    /// <paramref name="completed"/>, that one is recorded in its place. Returns the one held before.</summary>
    public static JsonObject? CompletedReview(string path, JsonObject? completed = null)
    {
        var session = Session();
        if (session is null) return null;
        var key = Target(path);
        var dir = BoardReview.StoreDirectory();
        var file = Path.Combine(dir, "review-ledger.json");
        using var lockFile = new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        if (lockFile.Length == 0) { lockFile.WriteByte(0); lockFile.Flush(); }
        for (var tries = 0; ; tries++)
        {
            try { lockFile.Lock(0, 1); break; }
            catch (IOException) when (tries < 100) { Thread.Sleep(100); }
        }
        try
        {
            JsonObject ledger = new();
            if (File.Exists(file))
                ledger = JsonNode.Parse(File.ReadAllText(file, new UTF8Encoding(false)))?.AsObject() ?? new JsonObject();
            if (ledger[session] is not JsonObject entries) { entries = new JsonObject(); ledger[session] = entries; }
            var earlier = entries[key]?.DeepClone() as JsonObject;
            if (completed is not null)
            {
                entries[key] = completed;
                var temp = Path.Combine(dir, "review-ledger-" + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    File.WriteAllText(temp, ledger.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n", new UTF8Encoding(false));
                    File.Move(temp, file, overwrite: true);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            return earlier;
        }
        finally { lockFile.Unlock(0, 1); }
    }

    /// <summary>The plans this session had read whose text as it is NOW holds a GO (the reader's or an accept), each with its review file's time.
    /// The ledger is only read: it is replaced whole, never written in place.</summary>
    public static IEnumerable<(DateTimeOffset At, string Text)> PassedIn(string session)
    {
        var file = Path.Combine(BoardReview.StoreDirectory(), "review-ledger.json");
        if (session.Length == 0 || !File.Exists(file)) yield break;
        using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (JsonNode.Parse(s)?[session] is not JsonObject entries) yield break;
        foreach (var (path, _) in entries)
        {
            if (!File.Exists(path)) continue;
            string text;
            try { text = Py.ReadText(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            if (StoredVerdict(text) == "GO") yield return (File.GetLastWriteTimeUtc(ReviewFile(text)), text);
        }
    }

    // ---- the brief a prompt hands over -------------------------------------------------------------------------------
    /// <summary>The prompt designates a brief of its own: 'your brief', 'your whole brief', 'your full brief'.</summary>
    private static readonly Regex BriefPointer = new(@"\byour[ \t]+(?:whole[ \t]+|full[ \t]+|own[ \t]+)?brief\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
    // D9 F1.1 (26 Dec): .txt briefs too - 7 of the 13 wrong Agent refusals named a GO-*.txt brief
    private static readonly Regex BriefEnd = new(@"\.(?:md|txt)\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));
    private const string PathStops = "\"'`<>|*?\r\n\t(),;";

    /// <summary>One brief file a text names: its full path, its current text and that text's stored verdict (GO, CHANGE or null).</summary>
    public sealed record NamedBrief(string Path, string Text, string? Verdict);

    /// <summary>The existing files whose named path ends with the .md/.txt of <paramref name="m"/>: candidates start after
    /// each space before it (nearest first), then at the start of its run of path characters.</summary>
    private static IEnumerable<NamedBrief> BriefsEndingAt(string text, Match m, string? cwd, Func<string, string?> verdict)
    {
        var end = m.Index + m.Length;
        var first = end;
        while (first > 0 && end - first < 260 && PathStops.IndexOf(text[first - 1]) < 0) first--;
        var starts = new List<int>();
        for (var i = end - 1; i > first; i--) if (text[i - 1] == ' ') starts.Add(i);
        starts.Add(first);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var from in starts)
        {
            var candidate = text[from..end].Trim();
            if (candidate.Length <= m.Length) continue;
            string full;
            try { full = Path.IsPathRooted(candidate) || string.IsNullOrEmpty(cwd) ? Path.GetFullPath(candidate) : Path.GetFullPath(candidate, cwd); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (!File.Exists(full) || !seen.Add(full)) continue;
            string body;
            try { body = Py.ReadText(full); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            yield return new NamedBrief(full, body, verdict(body));
        }
    }

    /// <summary>D9 GA item 1 (review 7143's first MINOR; install probe (d), 27 Dec): the ONE file an Agent prompt calls its
    /// brief, whatever its verdict, or null. The pointer is the first 'your brief' (<see cref="BriefPointer"/>);
    /// its file is the first .md/.txt named after it on the same line ('Your brief is X.md', 'Your whole brief, already
    /// reviewed, is the file X.md; notes are Y.md' -> X.md), else the last one named before it on that line ('Read X.md
    /// whole ... It is your full brief.'). Only that file's text and verdict count: another GO'd file named anywhere else in
    /// the prompt ('background: GO-OLD.md') lends nothing, and a pointer whose file does not exist designates none.
    /// DOES NOT COVER: a pointer whose file is on another line ('Your brief:' then the path on the next line); two pointers
    /// (the first decides).</summary>
    public static NamedBrief? DesignatedBrief(string? prompt, string? cwd, Func<string, string?>? verdict = null)
    {
        verdict ??= StoredVerdict;
        if (string.IsNullOrEmpty(prompt) || BriefPointer.Match(prompt) is not { Success: true } p) return null;
        var lineStart = prompt.LastIndexOf('\n', Math.Max(0, p.Index - 1)) + 1;
        if (p.Index == 0) lineStart = 0;
        var lineEnd = prompt.IndexOf('\n', p.Index + p.Length);
        if (lineEnd < 0) lineEnd = prompt.Length;
        var after = BriefEnd.Matches(prompt).FirstOrDefault(m => m.Index >= p.Index + p.Length && m.Index + m.Length <= lineEnd);
        var before = BriefEnd.Matches(prompt).LastOrDefault(m => m.Index >= lineStart && m.Index + m.Length <= p.Index);
        var at = after ?? before;
        // a file named after the pointer is read only from the pointer on (its path cannot start before 'your brief')
        var text = after is not null ? new string('\n', p.Index + p.Length) + prompt[(p.Index + p.Length)..] : prompt;
        return at is null ? null : BriefsEndingAt(text, at, cwd, verdict).FirstOrDefault();
    }

    public static string AcceptStep(string path) => $"kor plan-review accept \"{path}\" --because \"<what was changed, in at least 8 words>\"";
}
