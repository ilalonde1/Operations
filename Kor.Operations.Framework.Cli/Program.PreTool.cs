using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enroll;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// <c>kor pretool --check VERB ... --when M --within S ... --hook</c>: the one PreToolUse entry (<see cref="PreToolEntry"/> holds the
/// rules, what it covers and what it does not). <c>kor pretool --line-for DIR</c>: the kor lines the one list gives a repo.
/// </summary>
public static partial class Program
{
    private static int PreToolVerb(Options o, Func<string?> stdin, TextWriter output, TextWriter error, bool hook, string hookErrorLog,
                                   BrainDb? db, BrainDb? board)
    {
        if (o.Get("--line-for") is { } repoDir) return PreToolLineFor(repoDir, output);
        if (o.Get("--rewrite") is { } rewriteDir) return PreToolRewrite(rewriteDir, o.Get("--write") is not null, output);
        if (db is not null || board is not null)
            throw new ArgumentException("pretool runs each check on its own unit of work: pass none (a test gives each check its own through PreToolRun)");
        List<PreToolEntry.Check> checks;
        try { checks = PreToolEntry.Parse(o.Arguments); }
        catch (ArgumentException e) { throw new ArgumentException("the settings line cannot be read, fix it: " + e.Message); }
        var ev = PreToolEntry.EventOf(o.Arguments);
        var raw = stdin();
        // an input that names no tool fires no check: said (HookFailure), never a silent pass of all six
        if (hook && ev == PreToolEntry.ToolEvent && PreToolToolOf(raw) is null) throw new ArgumentException("the hook input names no tool");
        // the checks decide by the input's own event: a line for another one would run them all and say nothing
        if (hook && ev != PreToolEntry.ToolEvent && PreToolInput(raw, "hook_event_name") is var called && called != ev)
            throw new ArgumentException($"the line is for {ev} and the hook input is for {called ?? "no event"}");
        var results = PreToolRun(checks, raw, hookErrorLog, null, waitOut: false, ev);
        return PreToolSay(results, output, error, hook, hookErrorLog, ev);
    }

    /// <summary>The installed kor as this hook (Main): everything it says is held and written once, as the last act, and the process
    /// then ends itself with 0. The settings line's crash notice prints on any non-zero exit and Claude Code reads two JSON objects as a
    /// parse failure, so a refusal already written must never be followed by one: a check left running over its limit cannot
    /// crash the process after the write, because nothing runs after it. A crash before the write prints nothing but the notice.</summary>
    private static int PreToolMain(string[] args)
    {
        var said = new StringWriter();
        var code = Run(args, ReadStdin, said, Console.Error, DefaultHookErrorLog);
        Console.Out.Write(said.ToString());
        Console.Out.Flush();
        if (OperatingSystem.IsWindows()) TerminateProcess(GetCurrentProcess(), (uint)code);
        return code;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);

    /// <summary>The tool a PreToolUse input names; null when it is not a JSON object with a tool_name (no check fires then: each
    /// separate check allowed such an input).</summary>
    internal static string? PreToolToolOf(string? raw) => PreToolInput(raw, "tool_name");

    private static string? PreToolInput(string? raw, string name)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try
        {
            using var d = JsonDocument.Parse(raw);
            return d.RootElement.ValueKind == JsonValueKind.Object ? Str(d.RootElement, name) : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Every check that fires, at once, each through kor's own dispatcher in hook mode with the same stdin. <paramref name="dbs"/>
    /// gives each check its own (brain, board) units of work and is called once per check (null: each opens its own, as the installed
    /// kor does); they are disposed when the check returns. With dbs given every check is waited out.</summary>
    internal static List<PreToolEntry.Result> PreToolRun(IReadOnlyList<PreToolEntry.Check> checks, string? raw, string hookErrorLog,
                                                         Func<PreToolEntry.Check, (BrainDb? Db, BrainDb? Board)>? dbs, bool waitOut, string ev = PreToolEntry.ToolEvent)
    {
        var tool = ev == PreToolEntry.ToolEvent ? PreToolToolOf(raw) : ev;   // the other events have no matcher: every check fires
        return PreToolEntry.RunAll(checks, tool, c =>
        {
            var so = new StringWriter();
            var se = new StringWriter();
            var (d, b) = dbs?.Invoke(c) ?? (null, null);
            try { Run(c.HookArgs, () => raw, so, se, hookErrorLog, d, b); }
            finally { d?.Dispose(); b?.Dispose(); }
            return (so.ToString(), se.ToString());
        }, waitOut || dbs is not null);
    }

    internal static int PreToolSay(List<PreToolEntry.Result> results, TextWriter output, TextWriter error, bool hook, string hookErrorLog,
                                   string ev = PreToolEntry.ToolEvent)
    {
        foreach (var r in results.Where(r => r.TimedOut))
            LogHookLine(hookErrorLog, Options.Parse(new[] { PreToolEntry.Verb }), $"{r.Check.Verb} over its {r.Check.WithinSeconds} s limit - not waited for, its output dropped");
        var notes = new List<string>();
        var merged = PreToolEntry.Merge(results.Where(r => !r.TimedOut).Select(r => r.Output), notes, ev);
        foreach (var r in results.Where(r => r.Error.Length > 0)) error.Write(r.Error);
        foreach (var n in notes) error.WriteLine("kor pretool: " + n);
        if (!hook)
        {
            foreach (var r in results)
                output.WriteLine($"{r.Check.Verb}: {r.Ms} ms{(r.TimedOut ? $", OVER {r.Check.WithinSeconds} s - dropped" : "")}{(r.Output.Trim().Length > 0 ? ": " + r.Output.Trim() : ", nothing said")}");
            output.WriteLine(merged is null ? "merged: nothing said" : "merged: " + merged);
            return 0;
        }
        if (results.Count > 0 && results.All(r => r.TimedOut)) output.WriteLine(PreToolNoCheckRan($"every check that fired ({string.Join(", ", results.Select(r => r.Check.Verb))}) ran over its time limit", ev));
        if (merged is not null) output.WriteLine(merged);
        return 0;
    }

    /// <summary>The output that says no kor check ran at this event, and why.</summary>
    internal static string PreToolNoCheckRan(string why, string ev = PreToolEntry.ToolEvent) =>
        PreToolEntry.NoticeJson(ev, ev == PreToolEntry.ToolEvent
            ? $"kor pretool: COULD NOT RUN - {why} (logged). NO per-call kor check ({string.Join(", ", PreToolEntry.Verbs)}) ran on this call."
            : $"kor pretool: COULD NOT RUN - {why} (logged). NO kor check ({string.Join(", ", PreToolEntry.VerbsAt[ev])}) ran at this {ev}.");

    /// <summary>The repo's separate kor lines at an event, in settings order (a one entry already there read as its checks), and the
    /// one-entry line for them, without its crash notice.</summary>
    internal static (List<EnrollCheck.KorCall> Lines, string Program, string Line) PreToolLinesOf(string settingsJson, string ev = PreToolEntry.ToolEvent)
    {
        var (calls, unreadable) = EnrollCheck.KorCalls(settingsJson);
        if (unreadable is not null) throw new ArgumentException(unreadable);
        var lines = calls.Where(c => c.Event == ev && PreToolEntry.VerbsAt[ev].Contains(c.Verb) && c.Has("--hook")).ToList();
        if (lines.Count == 0) throw new ArgumentException($"no separate {ev} kor line of " + string.Join(", ", PreToolEntry.VerbsAt[ev]));
        return (lines, HookList.Program, PreToolEntry.LineFor(HookList.Program, lines.Select(c => (c.Matcher, c.Verb, (IReadOnlyList<string>)c.Args, c.Timeout)), ev));
    }

    /// <summary>The module a repo folder is on the settings list: by its folder's name, or, for a worktree, its main checkout's.</summary>
    private static HookList.RepoHooks ListedRepo(string repoDir) =>
        HookList.RepoOf(EnrollCheck.RepoOf(Path.GetFullPath(repoDir))?.Module ?? Git.ModuleOf(repoDir) ?? "")
        ?? throw new ArgumentException($"pretool: {repoDir} is not a repo on the settings list ({string.Join(", ", HookList.Repos.Select(r => r.Module))})");

    /// <summary><c>kor pretool --line-for DIR</c>: every kor hook line the one list gives this repo, and why it is not as the others'.</summary>
    private static int PreToolLineFor(string repoDir, TextWriter output)
    {
        var repo = ListedRepo(repoDir);
        foreach (var why in repo.Why) output.WriteLine($"{repo.Module}: {why}");
        var made = JsonNode.Parse(HookList.Rewrite("{}", repo.Module, out _)!)!["hooks"]!.AsObject();
        foreach (var (ev, groups) in made)
            foreach (var g in groups!.AsArray())
                foreach (var h in g!["hooks"]!.AsArray())
                    output.WriteLine($"{ev} [{g["matcher"]?.GetValue<string>() ?? "-"}] {h!["timeout"]} s: {h["command"]!.GetValue<string>()}");
        return 0;
    }

    /// <summary><c>kor pretool --rewrite DIR [--write]</c>: the repo's .claude/settings.json with its kor lines as the one list makes
    /// them (<see cref="HookList.Rewrite"/>); every other line stays. Says first whether the file's own text survives a read and
    /// re-write unchanged (if not, the rewrite would also reformat it - refused with --write). Without --write it prints the new
    /// text and changes nothing. Exit 1 when there is nothing to rewrite or the round trip is not exact.</summary>
    private static int PreToolRewrite(string repoDir, bool write, TextWriter output)
    {
        var path = Path.Combine(repoDir, ".claude", "settings.json");
        var text = File.ReadAllText(path, new UTF8Encoding(false));
        var eol = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string Norm(string t) => t.ReplaceLineEndings("\n").TrimEnd('\n');
        var round = PreToolEntry.Indented(JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!);
        var exact = Norm(round) == Norm(text);
        output.WriteLine($"{path}: read and re-written unchanged {(exact ? "EXACTLY" : "NOT exactly (the rewrite would reformat other lines)")}");
        var rewritten = HookList.Rewrite(text, ListedRepo(repoDir).Module, out var line);
        if (rewritten is null) { output.WriteLine("nothing to rewrite: its kor lines are what the one settings list makes"); return 1; }
        var final = Norm(rewritten).Replace("\n", eol) + (text.EndsWith('\n') ? eol : "");
        if (!write) { output.WriteLine(final); return exact ? 0 : 1; }
        if (!exact) { output.WriteLine("refused: --write would reformat the file"); return 1; }
        File.WriteAllText(path, final, new UTF8Encoding(false));
        output.WriteLine($"written: {line}");
        return 0;
    }
}
