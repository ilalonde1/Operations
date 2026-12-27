using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.Recall;

/// <summary>
/// Board row 9680 (plan item C8): the recall hook judged FROM WHAT HAPPENED. <see cref="Read"/> walks one Claude Code transcript as the
/// hook saw it - each prompt (UserPromptSubmit, the user message's own text) and each Bash/PowerShell/Write/Agent/SendMessage call
/// (PreToolUse, <see cref="BrainRecall.MomentText"/> of the call's input: a command's description AND command, as the live hook reads it)
/// - and the injections the hook actually made: every <c>hook_additional_context</c> attachment that carries the recall head
/// (<see cref="BrainRecall.HookHead"/>) or a job fix list, one <see cref="Logged"/> per record or board row it showed, joined to its call
/// by toolUseID (PreToolUse) or to the user message just before it (UserPromptSubmit, whose attachment id is the hook's own).
/// No re-ranking: the logged refs are what the session was shown.
/// WHAT IT DOES NOT READ: a sidechain line (a helper's transcript is its own file); the hook_success copy of the same PreToolUse
/// injection (Claude Code writes both; counting both would double every PreToolUse ref); an injection whose call is not in the file.
/// Same-class miss: an attachment format Claude Code changes later would read as no injection, so <see cref="Unjoined"/> and the
/// attachment count are reported beside the joined count.
/// </summary>
public static class RecallReplayLog
{
    public static readonly string[] HookTools = { "Bash", "PowerShell", "Write", "Agent", "SendMessage" };

    public sealed record Moment(string Session, string File, int Line, DateTime Ts, string Event, string Tool, string Key, string Text, string JobText);

    public sealed record Logged(string Session, string File, int Line, DateTime Ts, string Event, string Tool, string Key, string Call, string Ref, string Shown, string Source);

    public sealed record Transcript(List<Moment> Moments, List<Logged> Logged, int Attachments, int Unjoined);

    private static readonly Regex RefLine = new(@"^- (record #\d+|board row \d+) \[", RegexOptions.CultureInvariant);
    public const string JobHead = "JOB FIX LIST (kor recall";

    /// <summary>The refs a hook's additionalContext showed, in order, each with its line and its source: "brain" under the recall head,
    /// "job" under a job fix list. A part with neither head shows nothing (another hook's text).</summary>
    public static List<(string Ref, string Shown, string Source)> RefsIn(string additionalContext)
    {
        var said = new List<(string, string, string)>();
        string? source = null;
        foreach (var raw in (additionalContext ?? "").Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith(BrainRecall.HookHead[..30], StringComparison.Ordinal)) { source = "brain"; continue; }
            if (line.StartsWith(JobHead, StringComparison.Ordinal)) { source = "job"; continue; }
            if (line.StartsWith("IAN'S STANDING ASKS", StringComparison.Ordinal)) continue;
            if (!line.StartsWith("- ", StringComparison.Ordinal)) { if (!line.StartsWith(" ", StringComparison.Ordinal)) source = null; continue; }
            var m = RefLine.Match(line);
            if (source is not null && m.Success) said.Add((m.Groups[1].Value, line, source));
        }
        return said;
    }

    private static string? S(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>The text a UserPromptSubmit hook is given: a string content as it is, or the text blocks of an array joined.</summary>
    private static string PromptText(JsonElement content) =>
        content.ValueKind == JsonValueKind.String ? content.GetString() ?? ""
        : content.ValueKind == JsonValueKind.Array
            ? string.Join("\n", content.EnumerateArray().Where(b => S(b, "type") == "text").Select(b => S(b, "text") ?? ""))
            : "";

    private static bool IsToolResult(JsonElement content) =>
        content.ValueKind == JsonValueKind.Array && content.EnumerateArray().Any(b => S(b, "type") == "tool_result");

    public static Transcript Read(string path)
    {
        var moments = new List<Moment>();
        var pending = new List<(int Line, DateTime Ts, string Event, string Key, string Text)>();
        var calls = new Dictionary<string, Moment>(StringComparer.Ordinal);
        var session = Path.GetFileNameWithoutExtension(path);
        var file = path;
        Moment? lastPrompt = null;
        var attachments = 0;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var rd = new StreamReader(fs, new UTF8Encoding(false));
        var no = 0;
        var promptAt = new Dictionary<int, Moment>();
        for (string? raw; (raw = rd.ReadLine()) is not null;)
        {
            no++;
            var isAttach = raw.Contains("\"hook_additional_context\"", StringComparison.Ordinal);
            if (!isAttach && !raw.Contains("\"type\":\"user\"", StringComparison.Ordinal) && !raw.Contains("\"type\":\"assistant\"", StringComparison.Ordinal)) continue;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(raw); } catch (JsonException) { continue; }
            using (doc)
            {
                var d = doc.RootElement;
                if (d.ValueKind != JsonValueKind.Object) continue;
                if (d.TryGetProperty("isSidechain", out var sc) && sc.ValueKind == JsonValueKind.True) continue;
                var ts = DateTime.TryParse(S(d, "timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t : DateTime.MinValue;
                session = S(d, "sessionId") ?? session;
                var type = S(d, "type");
                if (type == "attachment" && d.TryGetProperty("attachment", out var a) && S(a, "type") == "hook_additional_context")
                {
                    if (!a.TryGetProperty("content", out var c) || c.ValueKind != JsonValueKind.Array) continue;
                    var text = string.Join("\n", c.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()));
                    if (RefsIn(text).Count == 0) continue;
                    attachments++;
                    var ev = S(a, "hookEvent") ?? "";
                    var key = ev == "UserPromptSubmit" ? (lastPrompt?.Key ?? "") : S(a, "toolUseID") ?? "";
                    pending.Add((no, ts, ev, key, text));
                    continue;
                }
                if (!d.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object || !msg.TryGetProperty("content", out var content)) continue;
                if (type == "user" && !IsToolResult(content))
                {
                    if (d.TryGetProperty("isMeta", out var im) && im.ValueKind == JsonValueKind.True) continue;
                    if (d.TryGetProperty("isCompactSummary", out var ic) && ic.ValueKind == JsonValueKind.True) continue;
                    var said = PromptText(content);
                    if (said.Trim().Length == 0) continue;
                    var m = new Moment(session, file, no, ts, "UserPromptSubmit", "", $"prompt:{session}:{no}", said, said);
                    moments.Add(m);
                    lastPrompt = m;
                    continue;
                }
                if (type != "assistant" || content.ValueKind != JsonValueKind.Array) continue;
                foreach (var b in content.EnumerateArray())
                {
                    if (S(b, "type") != "tool_use") continue;
                    var id = S(b, "id") ?? "";
                    var name = S(b, "name") ?? "";
                    if (id.Length == 0 || calls.ContainsKey(id) || !HookTools.Contains(name)) continue;
                    var input = b.TryGetProperty("input", out var inp) ? inp : default;
                    var text = BrainRecall.MomentText(name, input) ?? "";
                    var job = name == "Write" ? S(input, "file_path") ?? text : text;
                    var m = new Moment(session, file, no, ts, "PreToolUse", name, id, text, job);
                    calls[id] = m;
                    moments.Add(m);
                }
            }
        }
        var byKey = moments.ToDictionary(m => m.Key, StringComparer.Ordinal);
        var logged = new List<Logged>();
        var unjoined = 0;
        foreach (var (line, ts, ev, key, text) in pending)
        {
            if (!byKey.TryGetValue(key, out var m)) { unjoined++; continue; }
            foreach (var (r, shown, source) in RefsIn(text))
                logged.Add(new Logged(m.Session, file, line, ts, ev, m.Tool, m.Key, m.Text, r, shown, source));
        }
        return new Transcript(moments.Select(m => m with { Session = session }).ToList(), logged.Select(l => l with { Session = session }).ToList(), attachments, unjoined);
    }

    /// <summary>Several transcripts read as one population, each call once (review 6965: a tool_use id or prompt key in two transcripts - a
    /// copied or forked session - made the replay's by-key map throw). The first transcript that holds a key keeps its moment and its logged
    /// refs; a later transcript's moment with the same key, and the refs logged against it there, are dropped and counted.
    /// A TOOL CALL's key is its tool_use id, so a copy and a fork share it and are merged. A PROMPT's key is prompt:{session}:{line}
    /// (<see cref="Read"/>), so it repeats only in an exact copy (same sessionId, same lines): a fork written under a new sessionId, or with
    /// its lines shifted, keeps its copied prompts and their logged refs as new moments - counted twice - while its tool calls merge
    /// (review 6975; RecallReplayLogTests.AForkMergesItsToolCallsButCountsItsCopiedPromptsTwice pins it).
    /// Same-class miss: a copy whose keys differ (a re-run that drew new ids) is two calls, as it would have been two hook moments.</summary>
    public static (List<Moment> Moments, List<Logged> Logged, int Repeated) Merge(IEnumerable<Transcript> reads)
    {
        var owner = new Dictionary<string, string>(StringComparer.Ordinal);
        var moments = new List<Moment>();
        var logged = new List<Logged>();
        var repeated = 0;
        foreach (var t in reads)
        {
            foreach (var m in t.Moments)
            {
                if (owner.TryAdd(m.Key, m.File)) moments.Add(m);
                else repeated++;
            }
            logged.AddRange(t.Logged.Where(l => owner.TryGetValue(l.Key, out var f) && f == l.File));
        }
        return (moments, logged, repeated);
    }

    /// <summary>A fixed-seed sample of <paramref name="n"/> (all when fewer), and a split BY SESSION: sessions in a seeded order go to
    /// "held-back" until it holds at least half the sample, the rest to "tuning". Returns (item, split).</summary>
    public static List<(T Item, string Split)> SampleSplit<T>(IReadOnlyList<T> population, Func<T, string> session, int n, int seed)
    {
        var rng = new Random(seed);
        var order = Enumerable.Range(0, population.Count).OrderBy(_ => rng.Next()).Take(n).OrderBy(i => i).ToList();
        var sample = order.Select(i => population[i]).ToList();
        var sessions = sample.Select(session).Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToList();
        var rs = new Random(seed + 1);
        sessions = sessions.OrderBy(_ => rs.Next()).ToList();
        var held = new HashSet<string>(StringComparer.Ordinal);
        var count = sample.GroupBy(session).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var inHeld = 0;
        foreach (var s in sessions)
        {
            if (inHeld * 2 >= sample.Count) break;
            held.Add(s);
            inHeld += count[s];
        }
        return sample.Select(x => (x, held.Contains(session(x)) ? "held-back" : "tuning")).ToList();
    }

    /// <summary>The Wilson 95% interval of x of n, in percent.</summary>
    public static (double Lo, double Hi) Wilson(int x, int n)
    {
        if (n == 0) return (0, 100);
        const double z = 1.96;
        var p = (double)x / n;
        var den = 1 + z * z / n;
        var mid = (p + z * z / (2 * n)) / den;
        var half = z * Math.Sqrt(p * (1 - p) / n + z * z / (4.0 * n * n)) / den;
        return (100 * Math.Max(0, mid - half), 100 * Math.Min(1, mid + half));
    }
}
