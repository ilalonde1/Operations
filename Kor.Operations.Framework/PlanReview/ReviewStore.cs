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

    public static string AcceptStep(string path) => $"kor plan-review accept \"{path}\" --because \"<what was changed, in at least 8 words>\"";
}
