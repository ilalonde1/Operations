using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.Enroll;

/// <summary>
/// IAN'S PLAN item 1 (issue 12, cost; Framework lanes/2026-12-27/BRIEF-ONE-PROCESS.md): <c>kor pretool</c>, ONE PreToolUse
/// entry that runs the repo's per-tool-call kor checks in one process instead of one kor start each. Its arguments are the old
/// lines themselves, one group per check: <c>--check VERB [the verb's own arguments] --when MATCHER --within SECONDS</c>, e.g.
/// <c>kor pretool --check enforce --module Framework --when "Bash|PowerShell|Write|Edit|MultiEdit|NotebookEdit" --within 15
/// --check start-docs --doc docs/BUILD-PLAN.md --when "*" --within 10 --hook</c>. So each repo keeps its own set of checks, each
/// check its own matcher (<see cref="Fires"/>, Claude Code's rule), its own arguments and its own time limit.
/// The checks whose matcher fires run CONCURRENTLY (Claude Code runs matching hooks in parallel, code.claude.com/docs/en/hooks),
/// each through kor's own dispatcher with the same stdin, so each logs under its own guard name and its own verb in the hook log.
/// A check that throws is the dispatcher's hook failure (logged, nothing said); a check over its own limit is not waited for and
/// its output is dropped, as Claude Code drops a timed-out hook's - either way the others still decide.
/// The outputs are combined as Claude Code combines several hooks' (<see cref="Merge"/>): deny &gt; defer &gt; ask &gt; allow, every
/// deny's reason kept in check order; every additionalContext kept, joined in check order; updatedInput from the one check that
/// gives it. DOES NOT COVER: a check's own correctness (each is its own verb, unchanged); a hook that is not kor (kor_handover.py
/// stays its own entry); Claude Code's 10,000-character cap on ONE hook's additionalContext, which the joined text now shares
/// (separate hooks each had their own). SAME-CLASS MISS: a check that is correct alone but not thread-safe beside another in
/// the same process - only the differential replay (kor pretool --replay) looks for that, on the calls it replays.
/// NOT TOLD TO THE SESSION: a fault that kills the whole process (a stack overflow, out of memory), with nothing left to say it; a
/// check that faulted or ran over while another came back (logged, as its own hook's was). When the line cannot be read, the input
/// names no tool, or every fired check ran over its limit, the session is told that no check ran.
/// </summary>
public static class PreToolEntry
{
    public const string Verb = "pretool";

    /// <summary>The per-tool-call checks this entry may carry: the six PreToolUse kor verbs of 27 Dec.</summary>
    public static readonly IReadOnlyList<string> Verbs = new[] { "enforce", "stall", "plan-review", "context", "start-docs", "recall" };

    /// <param name="Args">the verb's own arguments, without --hook.</param>
    /// <param name="When">the Claude Code matcher this check had as its own entry ("*" = every tool).</param>
    public sealed record Check(string Verb, IReadOnlyList<string> Args, string When, int WithinSeconds)
    {
        public string[] HookArgs => new[] { Verb }.Concat(Args).Append("--hook").ToArray();
    }

    /// <summary>The groups of a pretool line (its arguments after the verb, --hook removed or not). Throws ArgumentException on a
    /// group with no verb, an unknown verb, a missing --when or --within, or arguments before the first --check.</summary>
    public static List<Check> Parse(IReadOnlyList<string> args)
    {
        var checks = new List<Check>();
        string? verb = null, when = null; int? within = null;
        var own = new List<string>();
        void Close()
        {
            if (verb is null) return;
            if (when is null) throw new ArgumentException($"pretool: --check {verb} has no --when MATCHER");
            if (within is null) throw new ArgumentException($"pretool: --check {verb} has no --within SECONDS");
            checks.Add(new Check(verb, own.ToList(), when, within.Value));
        }
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a == "--hook") continue;
            if (a == "--check")
            {
                Close();
                verb = i + 1 < args.Count ? args[++i] : throw new ArgumentException("pretool: --check needs a verb");
                if (!Verbs.Contains(verb)) throw new ArgumentException($"pretool: '{verb}' is not one of {string.Join(", ", Verbs)}");
                when = null; within = null; own.Clear();
                continue;
            }
            if (verb is null) throw new ArgumentException($"pretool: '{a}' comes before the first --check");
            if (a == "--when") { when = i + 1 < args.Count ? args[++i] : throw new ArgumentException("pretool: --when needs a matcher"); continue; }
            if (a == "--within")
            {
                within = i + 1 < args.Count && int.TryParse(args[++i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var s) && s > 0
                    ? s : throw new ArgumentException("pretool: --within takes a whole number of seconds over 0");
                continue;
            }
            own.Add(a);
        }
        Close();
        if (checks.Count == 0) throw new ArgumentException("pretool needs at least one --check VERB ... --when MATCHER --within SECONDS");
        return checks;
    }

    private static readonly Regex ExactList = new(@"^[A-Za-z0-9_\-, |]*$");

    /// <summary>Claude Code's matcher rule (code.claude.com/docs/en/hooks, "Matcher patterns"): "*", "" or none = every tool; only
    /// letters, digits, _, -, spaces, ',' and '|' = a list of exact names split on '|' or ','; anything else = a regular expression,
    /// UNANCHORED (so "mcp__.*" fires on every MCP tool). A pattern .NET cannot compile fires on nothing.</summary>
    public static bool Fires(string? matcher, string tool)
    {
        if (string.IsNullOrEmpty(matcher) || matcher == "*") return true;
        if (ExactList.IsMatch(matcher))
            return matcher.Split('|', ',').Select(s => s.Trim()).Any(s => s.Length > 0 && string.Equals(s, tool, StringComparison.Ordinal));
        try { return Regex.IsMatch(tool, matcher); }
        catch (ArgumentException) { return false; }
    }

    /// <summary>One check's run: what it printed, whether it came back inside its limit, and how long it took.</summary>
    public sealed record Result(Check Check, string Output, string Error, bool TimedOut, long Ms);

    /// <summary>Runs every check whose matcher fires for <paramref name="tool"/>, all at once, each on its own task, and waits for
    /// each at most its own limit from the start (<paramref name="waitOut"/>: wait every one out however long - a test's or a
    /// replay's unit of work must never be left in use). A check that throws comes back with no output and its exception text on
    /// Error (the CLI's runner never throws in hook mode: it logs and says nothing). Results in check order.</summary>
    public static List<Result> RunAll(IReadOnlyList<Check> checks, string? tool, Func<Check, (string Output, string Error)> run,
                                      bool waitOut = false)
    {
        var fired = checks.Where(c => tool is not null && Fires(c.When, tool)).ToList();
        var clock = Stopwatch.StartNew();
        var tasks = fired.Select(c => Task.Run(() =>
        {
            try { var (o, e) = run(c); return (o, e, clock.ElapsedMilliseconds); }
            catch (Exception x) { return ("", $"{x.GetType().Name}: {x.Message}", clock.ElapsedMilliseconds); }
        })).ToList();
        var results = new List<Result>();
        for (var i = 0; i < fired.Count; i++)
        {
            var c = fired[i];
            // a finished check is always looked at: the wait for an earlier one may have outlasted this one's limit, and its answer still
            // counts when it came inside its OWN limit (review 7304: a hanging plan-review, 20 s, threw away enforce's deny, 15 s)
            var left = TimeSpan.FromSeconds(c.WithinSeconds) - clock.Elapsed;
            var done = waitOut ? tasks[i].Wait(Timeout.Infinite) : tasks[i].Wait(left > TimeSpan.Zero ? left : TimeSpan.Zero);
            if (!done) { results.Add(new Result(c, "", "", true, (long)clock.Elapsed.TotalMilliseconds)); continue; }
            var (output, error, ms) = tasks[i].Result;
            results.Add(new Result(c, output, error, ms > c.WithinSeconds * 1000L, ms));
        }
        return results;
    }

    private static readonly string[] Precedence = { "deny", "defer", "ask", "allow" };

    /// <summary>What one hook's stdout said, read as Claude Code reads it: one JSON object (a line or the whole text). Plain
    /// text, or anything that is not one object, is null (Claude Code applies no decision for it).</summary>
    public static JsonObject? Said(string stdout)
    {
        var t = stdout.Trim();
        if (t.Length == 0 || t[0] != '{' || t[^1] != '}') return null;
        try { return JsonNode.Parse(t) is JsonObject o && Whole(o) ? o : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>The one stdout for the entry, from the checks' outputs in check order; null = nothing to say. A decision by
    /// precedence deny &gt; defer &gt; ask &gt; allow with the reasons of that decision joined by a blank line; every
    /// additionalContext joined by a blank line; the first updatedInput (a second is reported on <paramref name="notes"/>);
    /// top-level systemMessage values joined; any other top-level field from the first check that set it. An output that
    /// is not one JSON object is not merged: its text goes to <paramref name="notes"/> (it was plain text to Claude Code). A bad answer
    /// (an unknown decision, a hookSpecificOutput that is no object, a repeated key) is noted and never costs another check's.</summary>
    public static string? Merge(IEnumerable<string> outputs, IList<string>? notes = null)
    {
        string? decision = null;
        var reasons = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var context = new List<string>();
        JsonNode? updated = null;
        var system = new List<string>();
        var top = new JsonObject();
        foreach (var raw in outputs)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            if (Said(raw) is not { } o) { notes?.Add(raw.Trim()); continue; }
            foreach (var (k, v) in o)
            {
                if (k == "hookSpecificOutput" && v is not JsonObject) { notes?.Add("hookSpecificOutput is not an object: " + raw.Trim()); continue; }
                if (v is JsonObject h && k == "hookSpecificOutput")
                {
                    // a word Claude Code does not know decides nothing, and must never outrank a later check's deny
                    if (h["permissionDecision"] is { } pd && (Str(pd) is not { } word || !Precedence.Contains(word))) notes?.Add("not a permissionDecision: " + pd.ToJsonString());
                    else if (Str(h["permissionDecision"]) is { } d)
                    {
                        if (decision is null || Array.IndexOf(Precedence, d) < Array.IndexOf(Precedence, decision)) decision = d;
                        if (!reasons.TryGetValue(d, out var list)) reasons[d] = list = new List<string>();
                        if (Str(h["permissionDecisionReason"]) is { Length: > 0 } why) list.Add(why);
                    }
                    if (Str(h["additionalContext"]) is { Length: > 0 } ctx) context.Add(ctx);
                    if (h["updatedInput"] is { } u)
                    {
                        if (updated is null) updated = u.DeepClone();
                        else notes?.Add("a second updatedInput was dropped: " + u.ToJsonString());
                    }
                    continue;
                }
                if (k == "systemMessage" && Str(v) is { Length: > 0 } sm) { system.Add(sm); continue; }
                if (!top.ContainsKey(k)) top[k] = v?.DeepClone();
            }
        }
        var hso = new JsonObject();
        if (decision is not null)
        {
            hso["permissionDecision"] = decision;
            if (reasons.TryGetValue(decision, out var why) && why.Count > 0) hso["permissionDecisionReason"] = string.Join("\n\n", why);
        }
        if (context.Count > 0) hso["additionalContext"] = string.Join("\n\n", context);
        if (updated is not null) hso["updatedInput"] = updated;
        if (hso.Count > 0)
        {
            var ordered = new JsonObject { ["hookEventName"] = "PreToolUse" };
            foreach (var (k, v) in hso) ordered[k] = v?.DeepClone();
            top["hookSpecificOutput"] = ordered;
        }
        if (system.Count > 0) top["systemMessage"] = string.Join("\n", system);
        return top.Count == 0 ? null : top.ToJsonString(Json);
    }

    /// <summary>Every object in it can be read: JsonNode reports a repeated key only when the object is first looked into.</summary>
    private static bool Whole(JsonNode? n)
    {
        try
        {
            return n switch { JsonObject o => o.All(p => Whole(p.Value)), JsonArray a => a.All(Whole), _ => true };
        }
        catch (ArgumentException) { return false; }
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The pretool line's checks as separate kor command lines (event PreToolUse), each with its own matcher and limit:
    /// what kor enroll-check and kor gates read the one entry as. Null when the command is not a pretool line or does not parse.</summary>
    public static List<(string Matcher, string Command, int Timeout)>? Expand(string command)
    {
        var km = KorProgram.Match(command);
        if (!km.Success) return null;
        var args = EnrollCheck.SplitArgs(km.Groups[1].Value);
        if (args.Count == 0 || args[0] != Verb) return null;
        var program = command[..km.Groups[1].Index].TrimEnd();
        List<Check> checks;
        try { checks = Parse(args.Skip(1).ToList()); }
        catch (ArgumentException) { return null; }
        var hook = args.Contains("--hook");
        return checks.Select(c => (c.When, program + " " + string.Join(" ", new[] { c.Verb }.Concat(c.Args).Select(Quote)) + (hook ? " --hook" : ""),
                                   c.WithinSeconds)).ToList();
    }

    private static Regex KorProgram => EnrollCheck.KorProgram;

    /// <summary>A word for a settings command line (Claude Code runs it in bash): bare when it is safe, else in double quotes
    /// (a word holding a double quote, '$', '`' or '\' is refused: no line of the six holds one).</summary>
    public static string Quote(string word)
    {
        if (word.Length > 0 && word.All(ch => char.IsLetterOrDigit(ch) || "-_./:=@%+,".Contains(ch))) return word;
        if (word.IndexOfAny(new[] { '"', '$', '`', '\\' }) >= 0) throw new ArgumentException($"pretool: cannot quote '{word}' for a settings line");
        return "\"" + word + "\"";
    }

    /// <summary>The entry's own timeout for its checks' limits: the longest + 5 s, so Claude Code never ends it before its last check.</summary>
    public static int EntryTimeout(IEnumerable<int?> limits) => limits.Max(l => l ?? EnrollCheck.DefaultHookTimeout) + 5;

    /// <summary>A settings.json with its separate PreToolUse kor lines of the six verbs replaced by the one entry (matcher "*",
    /// timeout = the longest check limit + 5 s, so the entry outlives every check's own limit), placed where the first of them
    /// was. A group that held other hooks too keeps them; a group left empty goes. Every other part of the file is kept, in
    /// order. Null when there is no separate line to replace (already one entry, or none). The text is 2-space indented, as the
    /// enrolled files are; <paramref name="line"/> is the entry's command.</summary>
    public static string? Rewrite(string settingsJson, out string? line)
    {
        line = null;
        var root = JsonNode.Parse(settingsJson, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
                   ?? throw new ArgumentException("settings.json is not a JSON object");
        if (root["hooks"]?["PreToolUse"] is not JsonArray pre) return null;
        var found = new List<(string? Matcher, string Verb, IReadOnlyList<string> Args, int? Timeout)>();
        int? at = null;
        string? program = null;
        for (var gi = 0; gi < pre.Count; gi++)
        {
            if (pre[gi] is not JsonObject g || g["hooks"] is not JsonArray hs) continue;
            var matcher = Str(g["matcher"]);
            for (var hi = 0; hi < hs.Count; hi++)
            {
                if (hs[hi] is not JsonObject h || Str(h["command"]) is not { } cmd) continue;
                var km = KorProgram.Match(cmd);
                if (!km.Success) continue;
                var args = EnrollCheck.SplitArgs(km.Groups[1].Value);
                if (args.Count == 0 || !Verbs.Contains(args[0]) || !args.Contains("--hook")) continue;
                int? timeout = h["timeout"] is JsonValue tv && tv.TryGetValue<int>(out var t) ? t : null;
                found.Add((matcher, args[0], args.Skip(1).ToList(), timeout));
                program ??= cmd[..km.Groups[1].Index].TrimEnd();
                hs.RemoveAt(hi--);
                at ??= gi;
            }
        }
        if (found.Count == 0) return null;
        for (var gi = pre.Count - 1; gi >= 0; gi--)
            if (pre[gi] is JsonObject g && g["hooks"] is JsonArray { Count: 0 }) { pre.RemoveAt(gi); if (gi < at) at--; }
        line = LineFor(program!, found);
        var entry = new JsonObject
        {
            ["matcher"] = "*",
            ["hooks"] = new JsonArray(new JsonObject
            {
                ["type"] = "command",
                ["command"] = line,
                ["timeout"] = EntryTimeout(found.Select(f => f.Timeout)),
                ["statusMessage"] = $"The per-call kor checks in ONE process, each on its own matcher and time limit: {string.Join(", ", found.Select(f => f.Verb))} (Framework BRIEF-ONE-PROCESS, 27 Dec)",
            }),
        };
        pre.Insert(Math.Clamp(at ?? 0, 0, pre.Count), entry);
        return Indented(root);
    }

    /// <summary>The inverse of <see cref="Rewrite"/>: every one-entry hook in PreToolUse put back as its separate lines, one group per
    /// check with the check's matcher and limit as the group's matcher and timeout, where the entry was. A settings text with no
    /// one entry comes back as it was (not re-written). Tests that mutate a repo's live settings one hook at a time read it so.</summary>
    public static string Split(string settingsJson)
    {
        var root = JsonNode.Parse(settingsJson, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject;
        if (root?["hooks"]?["PreToolUse"] is not JsonArray pre) return settingsJson;
        var any = false;
        for (var gi = 0; gi < pre.Count; gi++)
        {
            if (pre[gi] is not JsonObject g || g["hooks"] is not JsonArray hs) continue;
            for (var hi = 0; hi < hs.Count; hi++)
            {
                if (hs[hi] is not JsonObject h || Str(h["command"]) is not { } cmd || Expand(cmd) is not { } checks) continue;
                any = true;
                hs.RemoveAt(hi--);
                var groups = checks.Select(c => (JsonNode)new JsonObject
                {
                    ["matcher"] = c.Matcher,
                    ["hooks"] = new JsonArray(new JsonObject { ["type"] = "command", ["command"] = c.Command, ["timeout"] = c.Timeout }),
                }).ToList();
                var at = hs.Count == 0 ? gi : gi + 1;
                if (hs.Count == 0) pre.RemoveAt(gi);
                foreach (var (node, k) in groups.Select((n, k) => (n, k))) pre.Insert(at + k, node);
                gi = at + groups.Count - 1;
                break;
            }
        }
        return any ? Indented(root) : settingsJson;
    }

    /// <summary>The settings text as the enrolled files are written: 2-space indent, non-ASCII and quotes as themselves.</summary>
    public static string Indented(JsonNode root) =>
        root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    /// <summary>The one-entry command for a repo's separate PreToolUse kor lines (in their settings order): the same program,
    /// then one --check group per line with its matcher and its timeout (Claude Code's 60 s default where a line set none).</summary>
    public static string LineFor(string program, IEnumerable<(string? Matcher, string Verb, IReadOnlyList<string> Args, int? Timeout)> lines)
    {
        var sb = new StringBuilder(program).Append(' ').Append(Verb);
        foreach (var (m, verb, args, timeout) in lines)
        {
            if (!Verbs.Contains(verb)) throw new ArgumentException($"pretool: '{verb}' is not one of {string.Join(", ", Verbs)}");
            sb.Append(" --check ").Append(verb);
            foreach (var a in args.Where(a => a != "--hook")) sb.Append(' ').Append(Quote(a));
            sb.Append(" --when ").Append(Quote(string.IsNullOrEmpty(m) ? "*" : m)).Append(" --within ")
              .Append((timeout ?? EnrollCheck.DefaultHookTimeout).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        return sb.Append(" --hook").ToString();
    }
}
