using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kor.Operations.Framework.Board;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// The plan-review store, the SAME files plan_review_guard.py wrote (so its history stays good): %TEMP%\claude-plan-reviews
/// (or PLAN_REVIEW_DIR) holds &lt;sha256 of the whitespace-collapsed text&gt;.txt per review (<see cref="BoardReview"/>'s
/// TextSha / StoreDirectory / StoredVerdict, already the C# reader) and review-ledger.json, the per-session ledger
/// {session: {key: entry}} - keys an absolute normalized review target (one completed review per target per session,
/// row 2138) or 'job:&lt;5 digits&gt;' (Rule B). The ledger is read and written under the same OS byte lock on
/// review-ledger.json.lock that the Python's msvcrt.locking took, and replaced atomically.
/// Without CLAUDE_CODE_SESSION_ID there is no ledger. DOES NOT COVER: a review in another session, a path renamed between
/// reviews, simultaneous reviews started before either completed (a completed-review ledger, not an in-flight lock).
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

    /// <summary>session_ledger: this session's entry under <paramref name="key"/>; with <paramref name="value"/>, recorded when
    /// none is yet. Returns the EARLIER entry (null when none, and always null with no session id).</summary>
    public static JsonObject? Ledger(string key, JsonObject? value = null)
    {
        var session = Session();
        if (session is null) return null;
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
            var earlier = entries[key] as JsonObject;
            if (value is not null && earlier is null)
            {
                entries[key] = value;
                var temp = Path.Combine(dir, "review-ledger-" + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    File.WriteAllText(temp, ledger.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n", new UTF8Encoding(false));
                    File.Move(temp, file, overwrite: true);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            return earlier?.DeepClone().AsObject();
        }
        finally { lockFile.Unlock(0, 1); }
    }

    /// <summary>completed_review: the first completed review of this target in this session (recorded with <paramref name="completed"/>).</summary>
    public static JsonObject? CompletedReview(string path, JsonObject? completed = null) => Ledger(Target(path), completed);

    /// <summary>job_ledger: {job: earlier entry}; with <paramref name="entry"/>, recorded for every job that has none.</summary>
    public static Dictionary<string, ReviewRules.JobEntry?> JobLedger(IEnumerable<string> jobs, ReviewRules.JobEntry? entry = null)
    {
        var out_ = new Dictionary<string, ReviewRules.JobEntry?>(StringComparer.Ordinal);
        foreach (var job in jobs)
        {
            var v = entry is null ? null : new JsonObject { ["description"] = entry.Description, ["sha"] = entry.Sha, ["at"] = entry.At };
            var e = Ledger("job:" + job, v);
            out_[job] = e is null ? null : new ReviewRules.JobEntry(e["description"]?.ToString(), e["sha"]?.ToString(), e["at"]?.ToString());
        }
        return out_;
    }

    // ---- row 10368: is this order's job brief GO'd? ------------------------------------------------------------------
    // D9 F1.1 (26 Dec): .txt briefs too - 7 of the 13 wrong Agent refusals named a GO-*.txt brief
    private static readonly System.Text.RegularExpressions.Regex BriefEnd = new(@"\.(?:md|txt)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));
    private const string PathStops = "\"'`<>|*?\r\n\t(),;";

    /// <summary>One brief file a text names: its full path, its current text and that text's stored verdict (GO, CHANGE or null).</summary>
    public sealed record NamedBrief(string Path, string Text, string? Verdict);

    /// <summary>D9 F1.1, the ONE resolver of a named brief (the SendMessage follow-up and the Agent launch both use it): every
    /// existing .md/.txt file <paramref name="text"/> names (absolute, or relative to <paramref name="cwd"/>), first named
    /// first, each once, with its current text and verdict (<paramref name="verdict"/>, default the stored one). DOES NOT
    /// COVER: a path with a character in <see cref="PathStops"/>; a file changed between this read and the helper's (the
    /// helper is not bound to the bytes read here).</summary>
    public static IEnumerable<NamedBrief> NamedBriefs(string? text, string? cwd, Func<string, string?>? verdict = null)
    {
        verdict ??= StoredVerdict;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Text.RegularExpressions.Match m in BriefEnd.Matches(text ?? ""))
        {
            var end = m.Index + m.Length;
            var first = end;
            while (first > 0 && end - first < 260 && PathStops.IndexOf(text![first - 1]) < 0) first--;
            // candidates start after each space (nearest first), then at the run's start
            var starts = new List<int>();
            for (var i = end - 1; i > first; i--) if (text![i - 1] == ' ') starts.Add(i);
            starts.Add(first);
            foreach (var from in starts)
            {
                var candidate = text![from..end].Trim();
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
    }

    /// <summary>go_brief_of: what shows the job brief of an order to <paramref name="to"/> holds a stored GO, or null:
    /// (1) <paramref name="to"/> is a helper id this session's transcript launched (the Agent call whose result names
    /// 'agentId: &lt;to&gt;') and that call's prompt holds a GO; (2) the message names an existing .md or .txt file
    /// (<see cref="NamedBriefs"/>) whose text holds a GO. DOES NOT COVER: a helper launched in an earlier (compacted or
    /// resumed) transcript; a brief edited after its GO (its new text has none). A GO'd brief named but unrelated to the
    /// order passes it - the order's other limits bound that.</summary>
    public static string? GoBriefOf(string to, string message, string? transcript, string? cwd)
    {
        if (Plan.OrderText.HelperId.IsMatch(to) && !string.IsNullOrEmpty(transcript) && File.Exists(transcript)
            && HelperPrompt(to, transcript) is { } prompt && StoredVerdict(prompt) == "GO")
            return "helper " + to + " launched on a GO'd brief";
        return NamedBriefs(message, cwd).FirstOrDefault(b => b.Verdict == "GO") is { } brief ? "brief " + brief.Path : null;
    }

    /// <summary>The prompt of the Agent/Task call whose tool result names 'agentId: &lt;helper&gt;' in this transcript, or null.</summary>
    public static string? HelperPrompt(string helper, string transcript)
    {
        var prompts = new Dictionary<string, string>(StringComparer.Ordinal);
        string? useId = null;
        using var stream = new FileStream(transcript, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, new UTF8Encoding(false));
        var marker = "agentId: " + helper;
        while (reader.ReadLine() is { } line)
        {
            var isUse = line.Contains("\"tool_use\"", StringComparison.Ordinal) && (line.Contains("\"name\":\"Agent\"", StringComparison.Ordinal) || line.Contains("\"name\":\"Task\"", StringComparison.Ordinal));
            var isResult = useId is null && line.Contains(marker, StringComparison.Ordinal) && line.Contains("\"tool_result\"", StringComparison.Ordinal);
            if (!isUse && !isResult) continue;
            JsonNode? node;
            try { node = JsonNode.Parse(line); } catch (JsonException) { continue; }
            if (node?["message"]?["content"] is not JsonArray content) continue;
            foreach (var c in content)
            {
                var type = c?["type"]?.GetValue<string>();
                if (type == "tool_use" && c?["name"]?.GetValue<string>() is "Agent" or "Task" && c?["id"]?.GetValue<string>() is { } id
                    && c["input"]?["prompt"] is JsonValue p && p.TryGetValue<string>(out var prompt))
                    prompts[id] = prompt;
                // only the result of an Agent/Task call seen before it: a Bash or grep result echoing the text is not a launch
                else if (isResult && type == "tool_result" && c?["tool_use_id"]?.GetValue<string>() is { } rid && prompts.ContainsKey(rid)
                         && c.ToJsonString().Contains(marker, StringComparison.Ordinal))
                    useId = rid;
            }
            if (useId is not null && prompts.TryGetValue(useId, out var found)) return found;
        }
        return useId is not null && prompts.TryGetValue(useId, out var last) ? last : null;
    }

    public static string AcceptStep(string path) => $"kor plan-review accept \"{path}\" --because \"<what was changed, in at least 8 words>\"";
}
