using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.Capture;

/// <summary>
/// What a session's start and Stop record by themselves (K4, Framework docs/KNOWLEDGE-IDE-SPEC-K4-K7.md; board row 1393). Nothing is
/// printed and nothing is held: the asks that a Stop made until 31 Dec are cut (Ian, #168665: "saving by itself, stopping nobody").
/// <list type="bullet">
/// <item><see cref="Start"/> (SessionStart): a 'session-start' event - Session, Repo/Commit = HEAD of cwd, Ref = source.</item>
/// <item><see cref="RecordBackgroundRuns"/> (Stop): the background runs whose task-notification started the ending turn, one event each,
/// once per task (their Detail carries "task").</item>
/// </list>
/// Does not cover: a session killed before its Stop.
/// </summary>
public static class SessionCapture
{
    public static BrainEvent Start(ClaudeCapture.HookInput h, string? moduleOverride)
    {
        var module = ClaudeCapture.ModuleOf(h, moduleOverride);
        // The module is shared with the main checkout; Repo/Commit below identify this worktree's source.
        string? repo = null, commit = null;
        if (!string.IsNullOrWhiteSpace(h.Cwd) && Directory.Exists(h.Cwd))
        {
            var lines = Git.Run(h.Cwd, TimeSpan.FromSeconds(3), "rev-parse", "--show-toplevel", "HEAD")?.Split('\n');
            if (lines is { Length: >= 2 }) { repo = Git.Leaf(lines[0].Trim()); commit = lines[1].Trim().ToLowerInvariant(); }
        }
        var detail = JsonSerializer.Serialize(new { source = h.Source, cwd = h.Cwd, transcript = h.TranscriptPath }, GitCapture.Json);
        return new BrainEvent(module, "session-start", repo, commit, h.Source ?? "unknown", null, detail,
                              ClaudeCapture.ActorOf(h), h.SessionId);
    }

    // letters and digits only: the id goes into a LIKE pattern (BrainStore.BackgroundRunRecorded), where '_' and '%' are
    // wildcards (review row 364); Claude Code's task ids seen on 3 Nov (bejfd9sc5, a423a5a8af8efba64) are all of this form
    private static readonly Regex TaskId = new("^[A-Za-z0-9]{1,64}$", RegexOptions.CultureInvariant);

    /// <returns>the ids of the events written; none opens no database.</returns>
    public static IReadOnlyList<int> RecordBackgroundRuns(ClaudeCapture.HookInput h, string? moduleOverride, BrainDb? db = null)
    {
        if (BrainStore.Clip(h.SessionId, 64) is not { } session || TurnCapture.LastTurn(h.TranscriptPath) is not { Notifications.Count: > 0 } turn)
            return Array.Empty<int>();
        // a missing or repeated tool_use id must not throw (review row 364: it would lose the whole Stop check)
        var known = turn.Tools.Where(t => t.Id.Length > 0).GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        var missing = turn.Notifications.Select(n => n.ToolUseId).OfType<string>().Where(id => !known.ContainsKey(id)).ToList();
        foreach (var (id, call) in TurnCapture.FindLaunches(h.TranscriptPath!, missing)) known[id] = call;
        var runs = TurnCapture.BackgroundRuns(turn, known).Where(r => TaskId.IsMatch(r.Note.TaskId)).ToList();
        if (runs.Count == 0) return Array.Empty<int>();
        return BrainDb.Use(db, d =>
        {
            var ids = new List<int>();
            foreach (var r in runs)
                if (!BrainStore.BackgroundRunRecorded(session, r.Note.TaskId, d) && BackgroundEvent(h, r, moduleOverride) is { } e) ids.Add(BrainStore.Insert(e, d));
            return ids;
        });
    }

    /// <summary>A background run's event: the K3 event for its command and output, plus the task it came from.</summary>
    private static BrainEvent? BackgroundEvent(ClaudeCapture.HookInput h, TurnCapture.Run r, string? moduleOverride)
    {
        var exit = r.Note.ExitCode;   // only what the notification's summary said (review row 364)
        var synthetic = h with
        {
            ToolName = r.Call.Name, Command = r.Call.Command, Cwd = r.Call.Cwd ?? h.Cwd,
            // Tool() is used for WHERE the run is cited (source, repo, commit, module) - kind comes from the command alone;
            // the outcome and the output's lines are the classifier's reading of the full output (r.Event), copied below
            Output = "", Error = exit is { } x && x != 0 ? $"Exit code {x}" : null, BackgroundTaskId = null,
        };
        var e = ClaudeCapture.Tool(synthetic, moduleOverride);
        if (e is null) return null;
        var d = System.Text.Json.Nodes.JsonNode.Parse(e.Detail ?? "{}")!.AsObject();
        var full = System.Text.Json.Nodes.JsonNode.Parse(r.Event.Detail)!.AsObject();
        foreach (var k in full.Select(p => p.Key).ToList()) d[k] = full[k]!.DeepClone();
        d["task"] = r.Note.TaskId;
        d["background"] = true;
        d["notification_status"] = r.Note.Status;
        d["exit_code"] = exit;
        return e with { Outcome = r.Event.Outcome, Ref = r.Event.Ref, Detail = d.ToJsonString(GitCapture.Json) };
    }
}
