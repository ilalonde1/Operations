using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.PlanReview;
using Kor.Operations.Framework.Stall;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): Framework tools/commit_scope_guard.py ported (<see cref="CommitScopeGuard"/>), narrowed to the
/// committing agent's own transcript.
///   kor enforce --hook        Bash | PowerShell: the commit refusal; Write | Edit | MultiEdit | NotebookEdit: the first-edit
///                             warning (joined to the allow context, so a call another guard denies spends no first-edit check)
///   kor commit-scope emit &lt;refusals.json&gt; --out DIR [--projects-dir D]   per oversight.GuardRefusal row (FOR JSON: Id, Session,
///                             Judgement, Matched, At) the refused call found in its session's transcripts (the one whose result
///                             carries the refusal), rebuilt as a replayable case under DIR/&lt;Id&gt;: a git repo holding the
///                             refusal's listed paths staged, the transcripts cut at the call's time, and one hook payload line
///                             (no hook_event_name, so neither guard logs) with the command pointed at that repo
///   kor commit-scope decide &lt;hooks.jsonl&gt;     one line per payload: id | judgement | allow/deny | the reason's head
/// --only commit-scope (kor enforce) runs this guard alone; --no-log writes no row; --dirty-state-dir D moves the first-edit
/// records (tests). A refusal is logged as the Python's guard_log did: only for a payload carrying hook_event_name, Guard
/// 'commit_scope', Rule = the reason's first line, Repo = the cwd's repo folder, nothing for a personal repo.
/// </summary>
public static partial class Program
{
    /// <summary>The commit refusal on one Bash / PowerShell call: true when it answered (deny). A fault in deciding is logged
    /// and allows.</summary>
    private static bool CommitScopeRefusal(Options o, string tool, string input, string? cwd, string? session, string? transcript, string? agent,
        string? toolUseId, string? hookEvent, TextWriter output, bool hook, BrainDb? board, Action<Exception> log)
    {
        if (tool is not ("Bash" or "PowerShell")) return false;
        CommitScopeGuard.Refusal? r;
        try { r = CommitScopeGuard.Decide(new CommitScopeGuard.Call(input, Rules.ShellOf(tool), cwd, transcript, session, agent, toolUseId)); }
        catch (Exception e) when (e is not OutOfMemoryException) { log(e); return false; }
        if (r is null) return false;
        if (o.Get("--no-log") is null && !string.IsNullOrEmpty(hookEvent))
            LogCwdGuardRefusal(CommitScopeGuard.GuardName, r.Rule, r.Matched, session, cwd, board, log);
        output.WriteLine(hook
            ? JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "deny", permissionDecisionReason = r.Reason } })
            : "deny: " + r.Reason);
        return true;
    }

    /// <summary>The first-edit warning for a file tool, or null (never throws).</summary>
    private static string? CommitScopeWarning(Options o, string tool, JsonElement? toolInput, string? cwd, string? session, string? transcript, string? toolUseId)
    {
        if (!CommitScopeGuard.TouchTools.Contains(tool) || toolInput is not { ValueKind: JsonValueKind.Object } ti) return null;
        var path = Str(ti, "file_path") ?? Str(ti, "notebook_path");
        var store = o.Get("--dirty-state-dir") is { } d ? new CommitScopeGuard.Store(d, DateTimeOffset.UtcNow) : CommitScopeGuard.Store.Default(DateTimeOffset.UtcNow);
        return CommitScopeGuard.DirtyWarning(path, cwd, session, transcript, toolUseId, store);
    }

    private static int CommitScopeVerb(Options o, TextWriter output, TextWriter error) => o.Positional.ElementAtOrDefault(1) switch
    {
        "emit" => CommitScopeEmit(o.Positional.ElementAtOrDefault(2) ?? throw new ArgumentException("commit-scope emit needs <refusals.json>"),
                                  o.Get("--out") ?? throw new ArgumentException("commit-scope emit needs --out DIR"), o.Get("--projects-dir"), output, error),
        "decide" => CommitScopeDecide(o.Positional.ElementAtOrDefault(2) ?? throw new ArgumentException("commit-scope decide needs <hooks.jsonl>"), output),
        _ => throw new ArgumentException("commit-scope takes emit <refusals.json> --out DIR [--projects-dir D] or decide <hooks.jsonl>"),
    };

    private static int CommitScopeDecide(string file, TextWriter output)
    {
        int n = 0, denied = 0;
        foreach (var line in File.ReadLines(file))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            var p = doc.RootElement;
            var id = p.TryGetProperty("refusal_id", out var rid) ? rid.ToString() : "-";
            var judged = Str(p, "judgement") ?? "-";
            if (Str(p, "skip") is { } skip) { output.WriteLine($"{id} | {judged} | skipped | {skip}"); continue; }
            var tool = Str(p, "tool_name") ?? "";
            var command = p.TryGetProperty("tool_input", out var ti) && ti.ValueKind == JsonValueKind.Object ? Str(ti, "command") ?? "" : "";
            string? why;
            try
            {
                why = CommitScopeGuard.Decide(new CommitScopeGuard.Call(command, Rules.ShellOf(tool), Str(p, "cwd"), Str(p, "transcript_path"),
                                                                        Str(p, "session_id"), Str(p, "agent_id"), Str(p, "tool_use_id")))?.Reason;
            }
            catch (Exception e) when (e is not OutOfMemoryException) { why = "ERROR " + e.GetType().Name + ": " + e.Message; }
            n++;
            if (why is not null) denied++;
            output.WriteLine($"{id} | {judged} | {(why is null ? "allow" : "deny")} | {Py.Head(Py.Collapse(why ?? ""), 200)}");
        }
        output.WriteLine($"decide: {n} payload(s), {denied} denied");
        return 0;
    }

    private static readonly Regex CarriedLine = new(@"^(?<top>.+?): (?<k>\d+) of (?<n>\d+) carried path\(s\) never named by this session: (?<paths>.*)$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static int CommitScopeEmit(string refusalsJson, string outDir, string? projectsDir, TextWriter output, TextWriter error)
    {
        var projects = projectsDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");
        var rows = JsonNode.Parse(File.ReadAllText(refusalsJson))!.AsArray().OfType<JsonObject>()
            .Where(r => r["Guard"]?.ToString() == CommitScopeGuard.GuardName).ToList();
        int found = 0;
        foreach (var r in rows)
        {
            var id = r["Id"]?.ToString() ?? "?";
            JsonObject Skip(string why) => new() { ["refusal_id"] = r["Id"]?.DeepClone(), ["judgement"] = r["Judgement"]?.DeepClone(), ["skip"] = why };
            var session = r["Session"]?.ToString() ?? "";
            var at = DateTimeOffset.Parse(r["At"]?.ToString() ?? "", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
            var main = session.Length == 0 || !Directory.Exists(projects) ? null
                : Directory.EnumerateDirectories(projects).Select(d => Path.Combine(d, session + ".jsonl")).FirstOrDefault(File.Exists);
            if (main is null) { output.WriteLine(Skip("transcript not found").ToJsonString()); continue; }
            var head = Py.Collapse(Py.Head(r["Matched"]?.ToString() ?? "", 150));
            (string File, StallCall Call)? hit = null;
            foreach (var f in CommitScopeGuard.Family(main))
                foreach (var c in StallTranscript.ReadAll(f))
                {
                    if (c.Tool is not ("Bash" or "PowerShell") || c.At is null || c.Output?.Contains("COMMIT SCOPE GUARD", StringComparison.Ordinal) != true) continue;
                    if (head.Length == 0 || !Py.Collapse(c.Text).StartsWith(head, StringComparison.Ordinal)) continue;
                    if (Math.Abs((c.At.Value - at).TotalMinutes) > 5) continue;
                    if (hit is null || Math.Abs((c.At.Value - at).Ticks) < Math.Abs((hit.Value.Call.At!.Value - at).Ticks)) hit = (f, c);
                }
            if (hit is not { } h) { output.WriteLine(Skip("refused call not found in the session's transcripts").ToJsonString()); continue; }
            var problems = CarriedLine.Matches(h.Call.Output!).ToList();
            if (problems.Count == 0) { output.WriteLine(Skip("the refusal lists no carried paths").ToJsonString()); continue; }
            var caseDir = Path.Combine(outDir, id);
            if (Directory.Exists(caseDir)) Directory.Delete(caseDir, true);
            Directory.CreateDirectory(caseDir);
            var command = h.Call.Text;
            var cwd = CwdOf(h.File, h.Call.Line);
            string? newCwd = null;
            var partial = false;
            for (var k = 0; k < problems.Count; k++)
            {
                var m = problems[k];
                var top = m.Groups["top"].Value.Trim();
                var listed = m.Groups["paths"].Value;
                var more = Regex.Match(listed, @" \.\.\. \(\+\d+ more\)$");
                if (more.Success) { partial = true; listed = listed[..more.Index]; }
                var repo = Path.Combine(caseDir, $"repo{k}").Replace('\\', '/');
                FixtureRepo(repo, listed.Split(", ", StringSplitOptions.RemoveEmptyEntries));
                command = Repoint(command, top, repo);
                if (cwd is not null && Repoint(cwd, top, repo) is { } moved && moved != cwd) newCwd = moved;
                newCwd ??= repo;
            }
            var transcript = CutTranscripts(main, caseDir, h.Call.At!.Value);
            var agent = string.Equals(h.File, main, StringComparison.OrdinalIgnoreCase) ? null : Path.GetFileNameWithoutExtension(h.File)["agent-".Length..];
            output.WriteLine(new JsonObject
            {
                ["refusal_id"] = r["Id"]?.DeepClone(), ["judgement"] = r["Judgement"]?.DeepClone(), ["partial"] = partial,
                ["tool_name"] = h.Call.Tool, ["tool_input"] = new JsonObject { ["command"] = command }, ["cwd"] = newCwd,
                ["session_id"] = session, ["transcript_path"] = transcript, ["agent_id"] = agent, ["tool_use_id"] = h.Call.Id,
            }.ToJsonString());
            found++;
        }
        error.WriteLine($"emit: {found} of {rows.Count} commit_scope refusal(s) found in their session's transcripts");
        return 0;
    }

    /// <summary>The cwd field of a transcript line (1-based), or null.</summary>
    private static string? CwdOf(string file, int line)
    {
        var text = File.ReadLines(file).Skip(line - 1).FirstOrDefault();
        if (text is null) return null;
        try { using var d = JsonDocument.Parse(text); return Str(d.RootElement, "cwd"); }
        catch (JsonException) { return null; }
    }

    /// <summary>Every spelling of <paramref name="top"/> (C:/x, C:\x, /c/x, any case) in <paramref name="text"/> pointed at
    /// <paramref name="repo"/>, only where the path ends there (a quote, a slash, a space, a separator, the end).</summary>
    private static string Repoint(string text, string top, string repo)
    {
        var t = top.Replace('\\', '/').TrimEnd('/');
        var forms = new List<string> { t, t.Replace('/', '\\') };
        if (Regex.Match(t, @"^([A-Za-z]):(/.*)$") is { Success: true } m) forms.Add("/" + m.Groups[1].Value.ToLowerInvariant() + m.Groups[2].Value);
        foreach (var f in forms)
            text = Regex.Replace(text, Regex.Escape(f) + @"(?=$|[""'/\\\s;&|)])", repo.Replace("$", "$$"), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return text;
    }

    /// <summary>A fresh repo with one base commit and every listed path staged as a new file.</summary>
    private static void FixtureRepo(string repo, IEnumerable<string> paths)
    {
        Directory.CreateDirectory(repo);
        var t = TimeSpan.FromSeconds(30);
        void G(params string[] a)
        {
            var res = Git.Exec(repo, t, a);
            if (!res.Ok) throw new InvalidOperationException($"git {string.Join(" ", a)} failed in {repo}: {res.Stderr}");
        }
        G("init", "-q");
        G("config", "user.email", "replay@example.invalid");
        G("config", "user.name", "replay");
        File.WriteAllText(Path.Combine(repo, ".replay-base"), "base\n");
        G("add", ".replay-base");
        var hooks = Path.Combine(repo, ".git", "empty-hooks");
        Directory.CreateDirectory(hooks);
        G("-c", "core.hooksPath=" + hooks, "commit", "-q", "-m", "base");
        foreach (var p in paths.Select(x => x.Trim()).Where(x => x.Length > 0))
        {
            var full = Path.Combine(repo, p);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, "replay\n");
            G("add", "--", p);
        }
    }

    /// <summary>The session's transcripts (main and its helpers') copied under caseDir/projects/p/, each cut to the lines
    /// written at or before <paramref name="until"/>; returns the copied main transcript.</summary>
    private static string CutTranscripts(string main, string caseDir, DateTimeOffset until)
    {
        var copyMain = Path.Combine(caseDir, "projects", "p", Path.GetFileName(main));
        foreach (var f in CommitScopeGuard.Family(main))
        {
            var dest = f == main ? copyMain : Path.Combine(Path.ChangeExtension(copyMain, null)!, "subagents", Path.GetFileName(f));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using var w = new StreamWriter(dest);
            foreach (var l in File.ReadLines(f))
            {
                DateTimeOffset? ts = null;
                try
                {
                    using var d = JsonDocument.Parse(l);
                    if (d.RootElement.ValueKind == JsonValueKind.Object && Str(d.RootElement, "timestamp") is { } s
                        && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var v)) ts = v;
                }
                catch (JsonException) { }
                if (ts is null || ts <= until) w.WriteLine(l);
            }
        }
        return copyMain;
    }
}
