using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.Capture;

/// <summary>
/// The TURNS of a session, read off its transcript (board row 1393): the Stop capture-check records the background runs whose result
/// started the ending turn, and the push-back (kor recall) reads who opened it.
///
/// A TURN is everything from the newest PROMPT to the reply that ends it. A prompt is a user line that is not a tool
/// result, not Claude Code's own meta text ("Stop hook feedback", images, skills, reminders), not a compaction summary:
/// Ian's message (origin human, or no origin on an older/`claude -p` line), a peer's cross-session message (origin peer -
/// isMeta on the line, so it is recognised by its origin), a background task's notification (origin task-notification),
/// or a slash command. A "Stop hook feedback" line is NOT a prompt: the turn it continues stays the same turn.
///
/// Does NOT cover: subagent turns (Claude Code fires SubagentStop, not Stop, for them - not wired). It asks for nothing since 31 Dec
/// (Ian, #168665: "saving by itself, stopping nobody").
/// </summary>
public static class TurnCapture
{
    // ---- the transcript ------------------------------------------------------------------------------------------------
    public sealed record Prompt(int Line, DateTimeOffset? At, string Origin, string? PeerName, string Text);

    public sealed record ToolCall(int Line, string Id, string Name, string? Command, string? Cwd);

    public sealed record Notification(int Line, string TaskId, string? ToolUseId, string Status, int? ExitCode, string? OutputFile,
                                      string Summary);

    public sealed record Turn(Prompt Start, IReadOnlyList<ToolCall> Tools, IReadOnlyList<Notification> Notifications, string FinalReply)
    {
        /// <summary>The time of the turn's last line.</summary>
        public DateTimeOffset? EndAt { get; init; }

        /// <summary>The line and time of the turn's first "Stop hook feedback", or null when no Stop hook blocked in it.</summary>
        public int? FirstStopLine { get; init; }
        public DateTimeOffset? FirstStopAt { get; init; }
    }

    /// <summary>The turns of transcript lines already read (line 1 = lines[0]) - a replay that cuts the transcript at the
    /// moment a Stop saw it (#150931: its last turn is what LastTurn read then).</summary>
    public static List<Turn> TurnsOf(IReadOnlyList<string> lines) => Build(lines as List<string> ?? lines.ToList(), 1);

    /// <summary>Every turn of a transcript, in order (the replay). A missing or unreadable file is no turns.</summary>
    public static List<Turn> Turns(string path)
    {
        if (!File.Exists(path)) return new List<Turn>();
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(fs, new UTF8Encoding(false));
        var lines = new List<string>();
        for (string? l; (l = r.ReadLine()) is not null;) lines.Add(l);
        return Build(lines, 1);
    }

    /// <summary>
    /// The LAST turn of a transcript (the Stop hook): the last <see cref="HistoryBytes"/> (4 MB) are read, then more in
    /// chunks until the last turn's prompt is in, so a 100 MB transcript costs only its tail. Null when no prompt is found within
    /// <paramref name="maxBytes"/>.
    /// </summary>
    public static Turn? LastTurn(string? path, long maxBytes = 64L << 20)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var len = fs.Length;
        long take = Math.Min(len, HistoryBytes);
        while (true)
        {
            var whole = take >= len;
            var all = Tail(fs, len, take, whole);
            // line numbers: exact when the whole file was read; else counted back from the end (-1 = the last line)
            var turns = Build(all, whole ? 1 : -1);
            if (whole || turns.Count > 0 || take >= maxBytes) return turns.Count > 0 ? turns[^1] : null;
            take = Math.Min(len, take * 4);
        }
    }

    public const long HistoryBytes = 4L << 20;

    private static List<string> Tail(FileStream fs, long len, long take, bool whole)
    {
        fs.Seek(len - take, SeekOrigin.Begin);
        var buf = new byte[take];
        fs.ReadExactly(buf, 0, (int)take);
        var all = Encoding.UTF8.GetString(buf).Split('\n').ToList();
        if (!whole) all.RemoveAt(0);   // a partial first line
        if (all.Count > 0 && all[^1].Trim().Length == 0) all.RemoveAt(all.Count - 1);
        return all;
    }

    /// <summary>
    /// The tool calls (by id) of a transcript whose ids are in <paramref name="ids"/> - a background launch can be hours of
    /// lines before the notification that ends it. One forward pass, parsing only the lines that hold one of the ids.
    /// </summary>
    public static Dictionary<string, ToolCall> FindLaunches(string path, IReadOnlyCollection<string> ids)
    {
        var found = new Dictionary<string, ToolCall>();
        if (ids.Count == 0 || !File.Exists(path)) return found;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(fs, new UTF8Encoding(false));
        var no = 0;
        for (string? l; (l = r.ReadLine()) is not null;)
        {
            no++;
            if (!l.Contains("\"tool_use\"") || !ids.Any(id => l.Contains(id, StringComparison.Ordinal))) continue;
            foreach (var t in Build(new List<string> { FakePrompt, l }, no - 1).SelectMany(t => t.Tools))
                if (ids.Contains(t.Id)) found[t.Id] = t;
        }
        return found;
    }

    // a prompt line placed before a lone assistant line, so Build reads its tool calls
    internal const string FakePrompt = "{\"type\":\"user\",\"origin\":{\"kind\":\"human\"},\"message\":{\"role\":\"user\",\"content\":\"x\"}}";

    private sealed class Pending
    {
        public Prompt? Start;
        public readonly List<ToolCall> Tools = new();
        public readonly List<Notification> Notes = new();
        public readonly StringBuilder Reply = new();
        public DateTimeOffset? EndAt;
        public int? FirstStop;
        public DateTimeOffset? FirstStopAt;
    }

    private static readonly Regex NoteBlock = new(@"<task-notification>.*?(?:</task-notification>|\z)", RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex NoteTag = new(@"<(?<t>task-id|tool-use-id|output-file|status|summary)>(?<v>.*?)</\k<t>>", RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex ExitIn = new(@"exit code (?<n>-?\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <param name="firstLineNo">the 1-based number of lines[0]; a negative number = unknown (numbered -N from the end).</param>
    private static List<Turn> Build(List<string> lines, int firstLineNo)
    {
        var turns = new List<Turn>();
        var p = new Pending();
        bool? sidechainMode = null;
        void Close()
        {
            if (p.Start is not null)
                turns.Add(new Turn(p.Start, p.Tools.ToList(), p.Notes.ToList(), p.Reply.ToString().Trim())
                          { FirstStopLine = p.FirstStop, EndAt = p.EndAt, FirstStopAt = p.FirstStopAt });
        }
        for (var i = 0; i < lines.Count; i++)
        {
            var no = firstLineNo > 0 ? firstLineNo + i : i - lines.Count;
            var raw = lines[i];
            if (raw.Length == 0 || !(raw.Contains("\"type\":\"user\"") || raw.Contains("\"type\":\"assistant\""))) continue;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(raw); } catch (JsonException) { continue; }
            using (doc)
            {
                var d = doc.RootElement;
                var type = S(d, "type");
                if (type is not ("user" or "assistant")) continue;
                var side = d.TryGetProperty("isSidechain", out var sc) && sc.ValueKind == JsonValueKind.True;
                sidechainMode ??= side;
                if (side != sidechainMode) continue;
                if (!d.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object) continue;
                msg.TryGetProperty("content", out var content);
                DateTimeOffset? at = DateTimeOffset.TryParse(S(d, "timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var ts) ? ts : null;
                if (type == "assistant")
                {
                    if (p.Start is null) continue;
                    if (content.ValueKind != JsonValueKind.Array) continue;
                    foreach (var b in content.EnumerateArray())
                    {
                        var bt = S(b, "type");
                        if (bt == "text") p.Reply.Append(S(b, "text")).Append('\n');
                        else if (bt == "tool_use")
                        {
                            // a reply is the text AFTER the last tool call
                            p.Reply.Clear();
                            var input = b.TryGetProperty("input", out var inp) && inp.ValueKind == JsonValueKind.Object ? inp : default;
                            var cmd = input.ValueKind == JsonValueKind.Object ? S(input, "command") : null;
                            p.Tools.Add(new ToolCall(no, S(b, "id") ?? "", S(b, "name") ?? "", cmd, S(d, "cwd")));
                        }
                    }
                    p.EndAt = at;
                    continue;
                }
                // user
                if (content.ValueKind == JsonValueKind.Array && content.GetArrayLength() > 0
                    && content.EnumerateArray().Any(b => S(b, "type") == "tool_result"))
                {
                    p.EndAt = at;
                    continue;
                }
                var text = Text(content);
                var origin = d.TryGetProperty("origin", out var o) && o.ValueKind == JsonValueKind.Object ? S(o, "kind") : null;
                var meta = d.TryGetProperty("isMeta", out var im) && im.ValueKind == JsonValueKind.True;
                var compact = d.TryGetProperty("isCompactSummary", out var ic) && ic.ValueKind == JsonValueKind.True;
                var kind = PromptOrigin(origin, meta, compact, text);
                // a subagent's transcript (every line a sidechain): its prompt is the PARENT session's words, never Ian's
                // (dry run 3 Nov: 412 of 567 subagent turns read as Ian's decisions before this)
                if (sidechainMode == true && kind == "human") kind = "agent";
                if (kind is null)
                {
                    p.EndAt = at;
                    // Claude Code's own text inside the turn (Stop hook feedback, images, reminders). After Stop-hook feedback
                    // the reply that follows is the turn's reply, not the one the hook answered.
                    if (text.TrimStart().StartsWith("Stop hook feedback", StringComparison.Ordinal))
                    {
                        if (p.FirstStop is null) { p.FirstStop = no; p.FirstStopAt = at; }
                        p.Reply.Clear();
                    }
                    continue;
                }
                Close();
                p = new Pending { EndAt = at };
                var peer = kind == "peer" && o.ValueKind == JsonValueKind.Object ? S(o, "name") : null;
                p.Start = new Prompt(no, at, kind, peer, text);
                if (kind == "task-notification")
                    // one message can carry several notifications (seen in 3 of 522 transcripts): each block is its own
                    foreach (Match block in NoteBlock.Matches(text))
                    {
                        var tags = NoteTag.Matches(block.Value).GroupBy(m => m.Groups["t"].Value)
                                          .ToDictionary(g => g.Key, g => g.First().Groups["v"].Value.Trim());
                        var summary = tags.GetValueOrDefault("summary") ?? "";
                        int? exit = ExitIn.Match(summary) is { Success: true } em && int.TryParse(em.Groups["n"].Value, out var n) ? n : null;
                        p.Notes.Add(new Notification(no, tags.GetValueOrDefault("task-id") ?? "", tags.GetValueOrDefault("tool-use-id"),
                                                     tags.GetValueOrDefault("status") ?? "", exit, tags.GetValueOrDefault("output-file"), summary));
                    }
            }
        }
        Close();
        return turns;
    }

    /// <summary>The prompt's origin, or null when the line is not a prompt (Claude Code's own text inside a turn).</summary>
    internal static string? PromptOrigin(string? origin, bool meta, bool compact, string text)
    {
        if (compact) return null;
        switch (origin)
        {
            case "human": return "human";
            case "peer": return "peer";
            case "task-notification": return "task-notification";
            case not null: return meta ? null : origin;
        }
        var t = text.TrimStart();
        if (t.StartsWith("<task-notification>", StringComparison.Ordinal)) return "task-notification";
        if (t.StartsWith("Another Claude session sent a message", StringComparison.Ordinal) || t.StartsWith("<cross-session-message", StringComparison.Ordinal)) return "peer";
        if (meta) return null;
        if (t.StartsWith("<command-name>", StringComparison.Ordinal) || t.StartsWith("<local-command", StringComparison.Ordinal)) return "command";
        if (t.StartsWith("[Request interrupted", StringComparison.Ordinal)) return null;
        return "human";
    }

    private static string? S(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string Text(JsonElement c)
    {
        if (c.ValueKind == JsonValueKind.String) return c.GetString() ?? "";
        if (c.ValueKind != JsonValueKind.Array) return "";
        var sb = new StringBuilder();
        foreach (var b in c.EnumerateArray())
            if (b.ValueKind == JsonValueKind.Object && S(b, "text") is { } t) sb.Append(t).Append('\n');
            else if (b.ValueKind == JsonValueKind.String) sb.Append(b.GetString()).Append('\n');
        return sb.ToString();
    }

    // ---- background runs ----------------------------------------------------------------------------------------------
    /// <summary>A recognised run whose result arrived in the turn: its event shape, its launch and the notification that ended it.</summary>
    public sealed record Run(ToolClassifier.ToolEvent Event, ToolCall Call, Notification Note);

    /// <summary>
    /// Background runs whose result arrived in this turn: the turn's task-notification names the tool_use; its command is
    /// found in <paramref name="launches"/> (every tool call of the transcript read so far, by id), its output read from the
    /// notification's output file - and, when that is empty and the command sent its stdout to a file ("&gt; f", "&gt;&gt; f"),
    /// that file's last 256 KB. Exit code from the notification's summary.
    /// </summary>
    public static List<Run> BackgroundRuns(Turn t, IReadOnlyDictionary<string, ToolCall> launches, Func<string, string?>? read = null)
    {
        read ??= TailOf;
        var runs = new List<Run>();
        foreach (var n in t.Notifications)
        {
            if (n.ToolUseId is null || !launches.TryGetValue(n.ToolUseId, out var call) || call.Command is null) continue;
            if (ToolClassifier.Classify(call.Command, "", 0) is null) continue;   // not a recognised run: nothing read
            var output = n.OutputFile is { } f ? read(f) ?? "" : "";
            if (output.Trim().Length == 0 && RedirectTarget(call.Command, call.Cwd) is { } target) output = read(target) ?? "";
            // the exit code is only what the summary SAYS (review row 364: none was invented); a run that did not finish
            // on its own (killed, stopped - not completed nor failed) is no run outcome
            if (n.ExitCode is null && n.Status is not ("completed" or "failed")) continue;
            var e = ToolClassifier.Classify(call.Command, output, n.ExitCode);
            // a notification that SAYS failed and gives NO exit code is a failure (review row 370) - the status, not an invented
            // code. With a code, the classifier decides exactly as for a foreground run (ToolClassifier's outcome rules): a
            // test, build or stage_gate run reads the output's own verdict first, because the code may be a LATER step's
            // (`dotnet test ...; grep x` exits 1 after "Passed!"); a virtual_drafter run, a *_check.py and a migration let a
            // non-zero code beat their pass marker (review rows 375, 376)
            if (e is not null && n.ExitCode is null && n.Status == "failed" && !Bad.Contains(e.Outcome)) e = e with { Outcome = "fail" };
            if (e is not null) runs.Add(new Run(e, call, n));
        }
        return runs;
    }

    private static readonly Regex Redirect = new(@"(?<![0-9&])>>?\s*(?<f>""[^""]+""|'[^']+'|[^\s;&|<>()]+)", RegexOptions.CultureInvariant);

    /// <summary>The file a command sent its stdout to (the last "&gt; f" in it), absolute against its cwd; null if none.</summary>
    internal static string? RedirectTarget(string command, string? cwd)
    {
        var neutral = ToolClassifier.Neutralise(command);
        var m = Redirect.Matches(neutral).LastOrDefault();
        if (m is null) return null;
        var f = command.Substring(m.Groups["f"].Index, m.Groups["f"].Length).Trim('"', '\'');
        if (f.StartsWith("/dev/", StringComparison.Ordinal) || f.Contains('$') || f.Contains('%')) return null;
        f = Regex.Replace(f, @"^/([a-zA-Z])/", x => x.Groups[1].Value.ToUpperInvariant() + ":/");
        // a cd at the start of the command ("cd X && ...") is where a relative target lands
        var cd = Regex.Match(command, @"^\s*cd\s+(?<d>""[^""]+""|'[^']+'|\S+)\s*&&");
        var dir = cd.Success ? Regex.Replace(cd.Groups["d"].Value.Trim('"', '\''), @"^/([a-zA-Z])/", x => x.Groups[1].Value.ToUpperInvariant() + ":/") : cwd;
        try { return Path.IsPathRooted(f) ? Path.GetFullPath(f) : dir is null ? null : Path.GetFullPath(Path.Combine(dir, f)); }
        catch (Exception) { return null; }
    }

    /// <summary>The last 256 KB of a file as text, or null.</summary>
    internal static string? TailOf(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var take = (int)Math.Min(fs.Length, 256 * 1024);
            fs.Seek(fs.Length - take, SeekOrigin.Begin);
            var buf = new byte[take];
            fs.ReadExactly(buf, 0, take);
            return Encoding.UTF8.GetString(buf);
        }
        catch (Exception) { return null; }
    }

    private static readonly string[] Bad = { "fail", "refused", "stopped", "invalid" };
}
