using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enroll;
using Kor.Operations.Framework.Spend;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// <c>kor pretool --check VERB ... --when M --within S ... --hook</c>: the one PreToolUse entry (<see cref="PreToolEntry"/> holds the
/// rules, what it covers and what it does not). <c>kor pretool --replay</c>: its differential harness (rule 11), every replayed call
/// through the separate checks and through the one entry, each side on its own rolled-back databases, its own cache dir, its own
/// session id and its own copy of the transcript cut at the call. <c>kor pretool --timing</c>: the same calls as real processes,
/// six at once (as Claude Code starts them) against one. <c>kor pretool --line-for DIR</c>: the kor lines the one list gives a repo.
/// The replay and the timing cover PreToolUse alone; Stop and UserPromptSubmit are held by PreToolEntryTests.
/// </summary>
public static partial class Program
{
    private static int PreToolVerb(Options o, Func<string?> stdin, TextWriter output, TextWriter error, bool hook, string hookErrorLog,
                                   BrainDb? db, BrainDb? board)
    {
        if (o.Get("--replay") is { } replay) return o.Get("--gaps") is not null ? PreToolGaps(replay, o, output) : PreToolReplayOnItsOwnIndex(replay, o, output);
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
        foreach (var why in repo.Why.Concat(repo.Owed.Select(o => $"owes {o.Verb}: {o.Why}"))) output.WriteLine($"{repo.Module}: {why}");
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

    // ---- the differential replay (item 3)---------------------------------------------------------------------------------

    /// <summary>The replay points KOR_RECALL_INDEX at its own file; the process gets its own value back after.</summary>
    private static int PreToolReplayOnItsOwnIndex(string spec, Options o, TextWriter output)
    {
        var was = Environment.GetEnvironmentVariable("KOR_RECALL_INDEX");
        try { return PreToolReplay(spec, o, output); }
        finally { Environment.SetEnvironmentVariable("KOR_RECALL_INDEX", was); }
    }

    private sealed record ReplayCall(int Line, string Id, string Tool, string Input, string? Cwd, DateTimeOffset At);

    /// <summary>The main-chain tool calls of a transcript, with the line each tool_use is on (1-based) and its whole input.</summary>
    private static List<ReplayCall> ReplayCalls(IReadOnlyList<string> lines)
    {
        var calls = new List<ReplayCall>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < lines.Count; i++)
        {
            if (!lines[i].Contains("\"tool_use\"", StringComparison.Ordinal)) continue;
            try
            {
                using var d = JsonDocument.Parse(lines[i]);
                var r = d.RootElement;
                if (r.ValueKind != JsonValueKind.Object || Str(r, "type") != "assistant") continue;
                if (r.TryGetProperty("isSidechain", out var sc) && sc.ValueKind == JsonValueKind.True) continue;
                if (!DateTimeOffset.TryParse(Str(r, "timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)) continue;
                if (!r.TryGetProperty("message", out var m) || m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("content", out var c) || c.ValueKind != JsonValueKind.Array) continue;
                foreach (var b in c.EnumerateArray())
                {
                    if (b.ValueKind != JsonValueKind.Object || Str(b, "type") != "tool_use" || Str(b, "id") is not { } id || Str(b, "name") is not { } name) continue;
                    if (!b.TryGetProperty("input", out var input) || !seen.Add(id)) continue;
                    calls.Add(new ReplayCall(i + 1, id, name, input.GetRawText(), Str(r, "cwd"), at));
                }
            }
            catch (JsonException) { }
        }
        return calls;
    }

    private static string? SessionOfLines(IReadOnlyList<string> lines)
    {
        foreach (var l in lines.Take(200))
        {
            if (!l.Contains("\"sessionId\"", StringComparison.Ordinal)) continue;
            try { using var d = JsonDocument.Parse(l); if (Str(d.RootElement, "sessionId") is { Length: > 0 } s) return s; }
            catch (JsonException) { }
        }
        return null;
    }

    /// <summary>
    /// <c>kor pretool --replay @list.txt|file|dir --cache-dir D [--since ISO] [--until ISO] [--per-file N (15)] [--max N (330)]
    /// [--repos-root R] [--docs-read] [--allowed N] [--timing] [--out F.jsonl]</c>. For each transcript: its repo's CURRENT separate PreToolUse kor lines (settings.json under
    /// the repo root its cwd is in), N calls in the window evenly spread over the file. Each call runs twice:
    /// A = each firing check alone, in settings order, through the dispatcher (the separate commands); B = the one entry
    /// (<see cref="PreToolRun"/>, concurrent). Each side has its own session id (onep-a-/onep-b-), its own transcript copy - the
    /// file up to and including the call's tool_use line, every "sessionId" rewritten to the side's - its own --cache-dir and
    /// hook-error log, and every check but recall its own rolled-back brain and board units of work. Recall runs on its LIVE read path
    /// (27 Dec: handed rolled-back READ COMMITTED connections it was a deadlock victim; the live path reads SNAPSHOT and retries): it
    /// reads an index file, here the replay's own (KOR_RECALL_INDEX), rebuilt between calls so both sides read the same one. On every
    /// tenth call that index is deleted and the entry runs once more on a spare side, so recall builds from the database beside the
    /// other checks; that run is not compared, only its hook errors count. A row with any hook error, or an entry check over its own
    /// limit, fails. Each row is written as it finishes. One text is masked, the age number of the spend line's stored reading
    /// (<see cref="MaskSpendAge"/>: read off the clock, and the sides run one after the other); such rows are counted. Compared, after the side's session id, transcript path and cache dir
    /// are put back to one token: every check's raw output (A against B, byte for byte), and the merged decision, every deny reason
    /// and every additionalContext of A inside B's one output.
    /// COMPARES: per check stdout; the merged decision; reasons and contexts present. DOES NOT COMPARE: database rows a check writes
    /// (both roll back), files a check writes outside --cache-dir, timing (see --timing), the real session's role and markers (the
    /// fake ids have none, so a role-gated guard is judged as for an unknown session on both sides), recall's detached index
    /// rebuild (its own process, live). NOT FROZEN: a usage reading stored between the two sides shows as a difference. SAME-CLASS MISS: a race between
    /// two checks that this replay's calls never trigger, or one that only shows when a check opens its own connection (live).
    /// </summary>
    private static int PreToolReplay(string spec, Options o, TextWriter output)
    {
        var cache = o.Get("--cache-dir") ?? throw new ArgumentException("pretool --replay needs --cache-dir D (each side gets its own folder under it)");
        DateTimeOffset? since = o.Get("--since") is { } s ? DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal) : null;
        DateTimeOffset? until = o.Get("--until") is { } u ? DateTimeOffset.Parse(u, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal) : null;
        var perFile = o.Int("--per-file") ?? 15;
        var max = o.Int("--max") ?? 330;
        var root = o.Get("--repos-root") ?? @"C:\VIsual Studio Projects";
        var timing = o.Get("--timing") is not null;
        // --docs-read: this run's own session ids start with start-docs' .open marker, so the ALLOWED path is replayed; --allowed N: stop after N allowed calls
        var docsRead = o.Get("--docs-read") is not null;
        var allowedMax = o.Int("--allowed") ?? int.MaxValue;
        var allowed = 0;
        // --tools Bash,Write,...: only calls of these tools (the reviewer sessions are mostly Grep and Read, where two checks fire)
        var tools = o.Get("--tools")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
        var outPath = o.Get("--out");
        using var outFile = outPath is null ? null : new StreamWriter(outPath, false, new UTF8Encoding(false)) { AutoFlush = true };
        // this run's own ids, logs and recall index: a ledger, marker or log line of an earlier run never reaches it
        var run = DateTime.UtcNow.ToString("MMddHHmmss", CultureInfo.InvariantCulture);
        Directory.CreateDirectory(cache);
        Environment.SetEnvironmentVariable("KOR_RECALL_INDEX", Path.Combine(cache, $"recall-index-{run}.bin"));
        int masked = 0, hookErrorRows = 0, cold = 0;
        long coldRecallMax = 0;
        int calls = 0, same = 0, differ = 0, checkRuns = 0, checkSame = 0, denies = 0, contexts = 0, longest = 0;
        var byTool = new Dictionary<string, int>(StringComparer.Ordinal);
        var timeRows = new List<(string Tool, long Old, long New)>();   // Tool: the repo's folder and the tool
        var settingsOf = new Dictionary<string, (List<EnrollCheck.KorCall> Lines, string Program, string Line)?>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in ReplayFiles(spec))
        {
            if (calls >= max || allowed >= allowedMax) break;
            var lines = Whole.WholeTranscript.ReadLines(file).ToList();
            var real = SessionOfLines(lines);
            var all = ReplayCalls(lines).Where(c => (since is null || c.At >= since) && (until is null || c.At < until) && c.Cwd is not null
                                                    && (tools is null || tools.Contains(c.Tool))).ToList();
            if (real is null || all.Count == 0) continue;
            var repo = RepoDirOf(all[0].Cwd!, root);
            if (repo is null) continue;
            if (!settingsOf.TryGetValue(repo, out var wired))
            {
                var sp = Path.Combine(repo, ".claude", "settings.json");
                try { wired = File.Exists(sp) ? PreToolLinesOf(File.ReadAllText(sp)) : null; }
                catch (ArgumentException) { wired = null; }
                settingsOf[repo] = wired;
            }
            if (wired is null) continue;
            var picked = Enumerable.Range(0, Math.Min(perFile, all.Count)).Select(k => all[(int)((long)k * all.Count / Math.Min(perFile, all.Count))]).ToList();
            var tag = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(file)))[..8].ToLowerInvariant();
            var sides = new[] { "a", "b", "c" }.Select(x => new ReplaySide(x, $"onep-{x}-{tag}-{run}", Path.Combine(cache, x))).ToArray();
            foreach (var side in sides) { Directory.CreateDirectory(side.Dir); File.WriteAllText(side.Transcript, ""); side.StartErrors(run); if (docsRead) ReplayMarkDocsRead(side); }
            var written = 0;
            foreach (var call in picked)
            {
                if (calls >= max || allowed >= allowedMax) break;
                // the transcript as the hook would find it: every line up to and including the call's tool_use
                foreach (var side in sides)
                    File.AppendAllLines(side.Transcript, lines.Skip(written).Take(call.Line - written).Select(l => l.Replace($"\"sessionId\":\"{real}\"", $"\"sessionId\":\"{side.Session}\"", StringComparison.Ordinal)), new UTF8Encoding(false));
                written = call.Line;
                var a = sides[0]; var b = sides[1]; var spare = sides[2];   // spare: timing and cold runs, never compared
                ReplayFreezeInputs();
                var checksA = wired.Value.Lines.Select(l => new PreToolEntry.Check(l.Verb, l.Args.Where(x => x != "--hook").Concat(new[] { "--cache-dir", a.Dir }).ToList(), string.IsNullOrEmpty(l.Matcher) ? "*" : l.Matcher, l.Timeout ?? EnrollCheck.DefaultHookTimeout)).ToList();
                var checksB = PreToolEntry.Parse(EnrollCheck.SplitArgs(wired.Value.Line[(wired.Value.Program.Length + 1)..]).Skip(1).ToList())
                    .Select(c => c with { Args = c.Args.Concat(new[] { "--cache-dir", b.Dir }).ToList() }).ToList();
                var rawA = Payload(a, call);
                var rawB = Payload(b, call);
                Func<PreToolEntry.Check, (BrainDb?, BrainDb?)> dbs = c => c.Verb == "recall" ? (null, null) : (BrainDb.OpenRolledBack(KorStandardsConnection.Login.Brain), BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board));
                // A: the separate commands, one after another, as six processes would each see the call
                var outA = new List<(string Verb, string Output)>();
                foreach (var c in checksA.Where(c => PreToolEntry.Fires(c.When, call.Tool)))
                {
                    var so = new StringWriter(); var se = new StringWriter();
                    var (d, bd) = dbs(c);
                    try { Run(c.HookArgs, () => rawA, so, se, a.Log(run), d, bd); }
                    finally { d?.Dispose(); bd?.Dispose(); }
                    outA.Add((c.Verb, so.ToString()));
                }
                // B: the one entry
                var resB = PreToolRun(checksB, rawB, b.Log(run), dbs, waitOut: true);
                var checksSpare = checksB.Select(c => c with { Args = c.Args.Take(c.Args.Count - 1).Append(spare.Dir).ToList() }).ToList();
                if (calls % 10 == 0 && resB.Any(r => r.Check.Verb == "recall"))
                {
                    File.Delete(IndexPath);
                    cold++;
                    var resCold = PreToolRun(checksSpare, Payload(spare, call), spare.Log(run), dbs, waitOut: true);
                    coldRecallMax = Math.Max(coldRecallMax, resCold.First(r => r.Check.Verb == "recall").Ms);
                }
                var mergedB = PreToolEntry.Merge(resB.Select(r => r.Output));
                string N(string t, ReplaySide side) => MaskSpendAge(Raw(t, side));
                string Raw(string t, ReplaySide side) => t.Replace(side.Session, "<session>").Replace(JsonEncodedText.Encode(side.Transcript).ToString(), "<transcript>")
                    .Replace(side.Transcript, "<transcript>").Replace(JsonEncodedText.Encode(side.Dir).ToString(), "<cache>").Replace(side.Dir, "<cache>");
                var diffs = new List<string>();
                var hookErrors = sides.SelectMany(x => x.TakeErrors(run)).ToList();
                if (hookErrors.Count > 0) hookErrorRows++;
                diffs.AddRange(hookErrors.Select(e => "hook error, side " + e));
                diffs.AddRange(resB.Where(r => r.TimedOut).Select(r => $"{r.Check.Verb}: {r.Ms} ms in the one entry, over its {r.Check.WithinSeconds} s limit"));
                var rowMasked = false;
                if (outA.Count != resB.Count || !outA.Select(x => x.Verb).SequenceEqual(resB.Select(r => r.Check.Verb)))
                    diffs.Add($"fired: A {string.Join(",", outA.Select(x => x.Verb))} vs B {string.Join(",", resB.Select(r => r.Check.Verb))}");
                else
                    for (var k = 0; k < outA.Count; k++)
                    {
                        checkRuns++;
                        if (N(outA[k].Output, a) == N(resB[k].Output, b))
                        {
                            checkSame++;
                            rowMasked |= Raw(outA[k].Output, a) != Raw(resB[k].Output, b);
                        }
                        else diffs.Add($"{outA[k].Verb}: A {Clip(N(outA[k].Output, a).Trim(), 400)} | B {Clip(N(resB[k].Output, b).Trim(), 400)}");
                    }
                // the merged output against an independent reading of A: any deny -> deny, every reason and context inside
                var saidA = outA.Select(x => PreToolEntry.Said(x.Output)?["hookSpecificOutput"] as JsonObject).Where(h => h is not null).ToList();
                var one = mergedB is null ? null : PreToolEntry.Said(mergedB)?["hookSpecificOutput"] as JsonObject;
                var denyA = saidA.Any(h => h!["permissionDecision"]?.ToString() == "deny");
                var denyB = one?["permissionDecision"]?.ToString() == "deny";
                if (denyA != denyB) diffs.Add($"merged decision: A {(denyA ? "deny" : "no deny")} vs B {(denyB ? "deny" : "no deny")}");
                var reasonB = N(one?["permissionDecisionReason"]?.ToString() ?? "", b);
                var contextB = N(one?["additionalContext"]?.ToString() ?? "", b);
                foreach (var h in saidA)
                {
                    if (h!["permissionDecision"]?.ToString() == "deny" && h["permissionDecisionReason"]?.ToString() is { } why && !reasonB.Contains(N(why, a), StringComparison.Ordinal))
                        diffs.Add("merged: a deny reason of A is not in B's");
                    if (h["additionalContext"]?.ToString() is { Length: > 0 } ctx && !contextB.Contains(N(ctx, a), StringComparison.Ordinal))
                        diffs.Add("merged: an additionalContext of A is not in B's");
                    if (h["updatedInput"] is { } ui && one?["updatedInput"]?.ToJsonString() != ui.ToJsonString())
                        diffs.Add("merged: A's updatedInput is not B's");
                }
                calls++;
                byTool[call.Tool] = byTool.GetValueOrDefault(call.Tool) + 1;
                if (denyB) denies++;
                if (contextB.Length > 0) contexts++;
                longest = Math.Max(longest, one?["additionalContext"]?.ToString().Length ?? 0);
                if (rowMasked) masked++;
                if (diffs.Count == 0) same++; else differ++;
                if (!denyA && !denyB) allowed++;
                // timing: real processes, only for a call both sides allowed (a deny would write a live refusal row)
                long? oldMs = null, newMs = null;
                var newFirst = allowed % 2 == 0;
                if (timing && !denyA && !denyB && call.Tool is "Bash" or "Read")
                {
                    // on the spare side, so nothing a timed process remembers reaches a compared one; which goes first alternates
                    var rawSpare = Payload(spare, call);
                    if (newFirst) newMs = TimeNew(wired.Value.Line, spare.Dir, rawSpare);
                    oldMs = TimeOld(checksSpare, call.Tool, rawSpare);
                    newMs ??= TimeNew(wired.Value.Line, spare.Dir, rawSpare);
                    timeRows.Add(($"{Path.GetFileName(repo)} {call.Tool}", oldMs.Value, newMs.Value));
                }
                var row = JsonSerializer.Serialize(new
                {
                    transcript = file, line = call.Line, tool = call.Tool, at = call.At, fired = outA.Select(x => x.Verb), same = diffs.Count == 0, masked = rowMasked, diffs,
                    deny = denyB, contextChars = one?["additionalContext"]?.ToString().Length ?? 0, msB = resB.Select(r => r.Ms), oldMs, newMs, newFirst,
                });
                outFile?.WriteLine(row);
                if (diffs.Count > 0) output.WriteLine(row);
            }
            foreach (var side in sides) { try { File.Delete(side.Transcript); File.Delete(LedgerPath(side.Session)); } catch (IOException) { } }
        }
        output.WriteLine($"kor pretool --replay: {calls} call(s) ({string.Join(", ", byTool.OrderByDescending(x => x.Value).Select(x => $"{x.Key} {x.Value}"))}); " +
                         $"{same} of {calls} identical, {differ} differ; check outputs identical {checkSame} of {checkRuns}; {denies} deny, {contexts} with additionalContext, longest joined context {longest} chars");
        output.WriteLine($"spend-line age masked in {masked} of {calls} row(s); {hookErrorRows} row(s) with a hook error; {cold} cold run(s) (recall building from the database beside the others), slowest recall {coldRecallMax} ms");
        foreach (var g in timeRows.GroupBy(t => t.Tool))
            output.WriteLine($"timing {g.Key}, allowed: {g.Count()} call(s); separate checks at once median {Median(g.Select(t => t.Old))}, 90th {P90(g.Select(t => t.Old))} ms; one entry median {Median(g.Select(t => t.New))}, 90th {P90(g.Select(t => t.New))} ms; saved per call, median {Median(g.Select(t => t.Old - t.New))} ms");
        return differ == 0 ? 0 : 1;
    }

    /// <summary><c>kor pretool --replay SPEC --gaps [--since ISO] [--until ISO]</c>: what a tool call cost in REAL sessions - per tool,
    /// the time from the transcript line holding a lone tool_use (one call in its message) to the line holding its tool_result:
    /// the PreToolUse hooks, the tool itself and the PostToolUse hooks. Median, 25th and 75th percentile, and the count. Reads only.
    /// DOES NOT separate the hooks from the tool (a Read or Glob is near-pure hook time; a Bash call adds its command).</summary>
    private static int PreToolGaps(string spec, Options o, TextWriter output)
    {
        DateTimeOffset? since = o.Get("--since") is { } s ? DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal) : null;
        DateTimeOffset? until = o.Get("--until") is { } u ? DateTimeOffset.Parse(u, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal) : null;
        var gaps = new Dictionary<string, List<long>>(StringComparer.Ordinal);
        foreach (var file in ReplayFiles(spec))
        {
            var lines = Whole.WholeTranscript.ReadLines(file).ToList();
            var calls = ReplayCalls(lines).Where(c => (since is null || c.At >= since) && (until is null || c.At < until)).ToList();
            var lone = calls.GroupBy(c => c.Line).Where(g => g.Count() == 1).ToDictionary(g => g.First().Id, g => g.First(), StringComparer.Ordinal);
            for (var i = 0; i < lines.Count; i++)
            {
                if (!lines[i].Contains("\"tool_result\"", StringComparison.Ordinal)) continue;
                try
                {
                    using var d = JsonDocument.Parse(lines[i]);
                    var r = d.RootElement;
                    if (r.ValueKind != JsonValueKind.Object || !DateTimeOffset.TryParse(Str(r, "timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)) continue;
                    if (!r.TryGetProperty("message", out var m) || m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("content", out var c) || c.ValueKind != JsonValueKind.Array) continue;
                    foreach (var b in c.EnumerateArray())
                        if (b.ValueKind == JsonValueKind.Object && Str(b, "type") == "tool_result" && Str(b, "tool_use_id") is { } id && lone.Remove(id, out var call))
                        {
                            if (!gaps.TryGetValue(call.Tool, out var list)) gaps[call.Tool] = list = new List<long>();
                            list.Add((long)(at - call.At).TotalMilliseconds);
                        }
                }
                catch (JsonException) { }
            }
        }
        foreach (var (tool, list) in gaps.OrderByDescending(g => g.Value.Count))
        {
            var sorted = list.OrderBy(x => x).ToList();
            long P(double q) => sorted[Math.Min(sorted.Count - 1, (int)(q * sorted.Count))];
            output.WriteLine($"{tool}: {sorted.Count} call(s), median {Median(sorted)} ms, 25th {P(0.25)} ms, 75th {P(0.75)} ms");
        }
        return 0;
    }

    private static readonly System.Text.RegularExpressions.Regex SpendAge = new(
        @"(\[kor spend\] this PC since [^\r\n""]*?; REAL: [0-9.]+% of the weekly limit, )(?:\d+ h \d+ min|\d+ min|\d+ days)(?= old as stored, from Claude Code)");

    /// <summary>The age NUMBER of the stored usage reading in the spend line (SpendMeter.RealText) as '#'; its unit and every other
    /// word stay.</summary>
    internal static string MaskSpendAge(string text) =>
        SpendAge.Replace(text, m => m.Groups[1].Value + System.Text.RegularExpressions.Regex.Replace(m.Value[m.Groups[1].Length..], @"\d+", "#"));

    /// <summary>start-docs' .open marker for one of this run's own ids, in the side's own cache dir: a live session's marker is never written.</summary>
    private static void ReplayMarkDocsRead(ReplaySide side)
    {
        var marker = Start.StartDocs.OpenMarker(side.Dir, side.Session);
        Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
        File.WriteAllText(marker, "kor pretool --replay --docs-read");
    }

    /// <summary>Before a call: the replay's recall index and the shared token count are made young enough that neither side refreshes
    /// them (a refresh between the sides is a changed input, not a difference of the entry).</summary>
    private static void ReplayFreezeInputs()
    {
        if (!File.Exists(IndexPath) || DateTime.UtcNow - File.GetLastWriteTimeUtc(IndexPath) > IndexFreshFor - TimeSpan.FromMinutes(4))
            RecallRebuild(TextWriter.Null, null, null);
        var spend = Path.Combine(SpendMeter.DefaultCacheDir, "spend-cache.bin");
        var age = File.Exists(spend) ? DateTime.UtcNow - File.GetLastWriteTimeUtc(spend) : SpendMeter.ScanEvery;
        if (age < SpendMeter.ScanEvery - TimeSpan.FromSeconds(15)) return;
        if (age < SpendMeter.ScanEvery) Thread.Sleep(SpendMeter.ScanEvery - age + TimeSpan.FromSeconds(1));
        SpendMeter.Count(SpendMeter.DefaultProjectsRoot, SpendMeter.DefaultCacheDir, DateTimeOffset.Now, null, TimeSpan.FromSeconds(30));
    }

    private sealed record ReplaySide(string Name, string Session, string Dir)
    {
        private int _errorsRead;

        public string Log(string run) => Path.Combine(Path.GetDirectoryName(Dir)!, $"hook-errors-{Name}-{run}.log");

        /// <summary>The hook-error lines this run logged on this side's file since the last call, each with the side's name. A side is
        /// one transcript's; the file is the run's, so a new side starts at the file's end.</summary>
        public List<string> TakeErrors(string run)
        {
            if (!File.Exists(Log(run))) return new List<string>();
            var fresh = File.ReadAllLines(Log(run)).Skip(_errorsRead).ToList();
            _errorsRead += fresh.Count;
            return fresh.Select(l => $"{Name}: {l}").ToList();
        }

        public void StartErrors(string run) => TakeErrors(run);

        public string Transcript => Path.Combine(Dir, Session + ".jsonl");
    }

    private static string Payload(ReplaySide side, ReplayCall call)
    {
        var o = new JsonObject
        {
            ["session_id"] = side.Session, ["transcript_path"] = side.Transcript, ["cwd"] = call.Cwd, ["permission_mode"] = "default",
            ["hook_event_name"] = "PreToolUse", ["tool_name"] = call.Tool, ["tool_input"] = JsonNode.Parse(call.Input), ["tool_use_id"] = call.Id,
        };
        return o.ToJsonString();
    }

    private static string? RepoDirOf(string cwd, string root)
    {
        var full = Path.GetFullPath(cwd).TrimEnd('\\', '/');
        var top = Path.GetFullPath(root).TrimEnd('\\', '/');
        if (!full.StartsWith(top + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return null;
        var first = full[(top.Length + 1)..].Split(Path.DirectorySeparatorChar)[0];
        var dir = Path.Combine(top, first);
        return Directory.Exists(dir) ? dir : null;
    }

    /// <summary>The 90th percentile, nearest rank.</summary>
    private static long P90(IEnumerable<long> xs)
    {
        var s = xs.OrderBy(x => x).ToList();
        return s.Count == 0 ? 0 : s[(int)Math.Ceiling(0.9 * s.Count) - 1];
    }

    private static long Median(IEnumerable<long> xs)
    {
        var s = xs.OrderBy(x => x).ToList();
        return s.Count == 0 ? 0 : s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }

    private static string PreToolKorExe => Environment.ProcessPath ?? throw new InvalidOperationException("no process path");

    /// <summary>Wall-clock of the firing checks as separate kor processes started at once, each fed the same stdin.</summary>
    private static long TimeOld(IReadOnlyList<PreToolEntry.Check> checks, string tool, string raw)
    {
        var clock = Stopwatch.StartNew();
        var ps = checks.Where(c => PreToolEntry.Fires(c.When, tool)).Select(c => StartKor(c.HookArgs, raw)).ToList();
        foreach (var p in ps) { p.WaitForExit(); p.Dispose(); }
        return clock.ElapsedMilliseconds;
    }

    private static long TimeNew(string line, string cacheDir, string raw)
    {
        var args = EnrollCheck.SplitArgs(line[(line.IndexOf(" pretool ", StringComparison.Ordinal) + 1)..]);
        // every group gets the side's --cache-dir, as in the replay
        var clock = Stopwatch.StartNew();
        using var p = StartKor(InsertCacheDir(args, cacheDir), raw);
        p.WaitForExit();
        return clock.ElapsedMilliseconds;
    }

    private static string[] InsertCacheDir(List<string> args, string cacheDir)
    {
        var o = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == "--when" && o.Count > 0) { o.Add("--cache-dir"); o.Add(cacheDir); }
            o.Add(args[i]);
        }
        return o.ToArray();
    }

    private static Process StartKor(IEnumerable<string> args, string stdin)
    {
        var psi = new ProcessStartInfo(PreToolKorExe) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        var p = Process.Start(psi)!;
        p.StandardInput.Write(stdin);
        p.StandardInput.Close();
        p.OutputDataReceived += (_, _) => { };
        p.ErrorDataReceived += (_, _) => { };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        return p;
    }
}
