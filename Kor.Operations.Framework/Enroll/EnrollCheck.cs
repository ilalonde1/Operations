using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Start;

namespace Kor.Operations.Framework.Enroll;

/// <summary>A KOR repo the framework enrols: its folder (beside the others), its brain module (= the folder's leaf, as
/// ClaudeCapture.ModuleOf names it) and the pre-push guard scripts its pre-push shim must keep running.</summary>
public sealed record KorRepo(string Folder, string[] PrePushGuards)
{
    public string Module => Folder;
}

/// <summary>
/// <c>kor enroll-check</c> (Framework board row 1209, mistake 139: capture was wired only in Framework while "all repos" was
/// claimed). Three checks per repo, each naming what is missing:
/// Explicit board pages must be complete, and newest summaries satisfy the existing records-or-small-start choice.
/// An opted-in record must have a RESUME hook in the same module, and a RESUME hook needs its record opted in.
/// These are static settings checks, not proof a hook fires; a disabled matching entry can still hide a near-full page.
/// <list type="number">
/// <item>.claude/settings.json holds every framework hook (<see cref="Required"/>): the kor start parts record, state,
/// memory (pages 1..M, every one), records (pages 1..4, every one - 3 Nov) and board (--owner or --tag); capture-start; capture-tool on PostToolUse AND PostToolUseFailure covering
/// Bash and PowerShell; capture-tool --only sample on PostToolUse covering Grep; capture-check on Stop with a timeout of at least 30 s (row 1393: it reads the ending turn off the
/// transcript - an entry left at the old 15 s fails, naming the timeout); capture-compact; capture-end; kor enforce; kor stall on PreToolUse
/// covering Bash, PowerShell, WebFetch and MCP tools (G1, board row 1308); kor context on PreToolUse covering every tool,
/// on UserPromptSubmit and on Stop (G5, board row 1474); kor fresh --file-changed; kor plan-review on PreToolUse covering
/// Agent, Bash, PowerShell and SendMessage, in the 3 modules of PlanReviewModules only; and this
/// check itself on SessionStart. Each with --hook; a --module, where given, is the repo's module. Every parsed start
/// call also passes StartOptions' shared pre-read option checks, without ever running a start. Once PreToolUse, Stop or
/// UserPromptSubmit holds the one entry (kor pretool), any other kor line at that event is a finding, by name. The entry's crash
/// notice (PreToolEntry.Notice) is accepted, not asked for: a line without one is no finding.</item>
/// <item>The git hooks (git's own hooks path, so core.hooksPath is honoured): post-commit, post-merge and post-checkout
/// each call <c>kor capture-git &lt;that hook&gt;</c>; pre-push calls <c>capture-git pre-push</c>, still runs each of the
/// repo's guards and exits with their result (<c>exit $rc</c>). Comment lines never count.</item>
/// <item>brain.Event: a module where a session RAN in the last N days (a session-end or compact event with a session id:
/// both are written by lane-level hooks, so the session was in this repo) but no session-start was written in those days
/// fails - capture-start is not reaching the DB there. N = 7 by default: the measure on 3 Nov was 46 of 46 Framework
/// sessions that ended had a start, and 5 modules had their first start that day, so any shorter window would pass a
/// module idle since its last start and a longer one would hide a break for a week more.</item>
/// </list>
/// What it does NOT check: that kor.exe at the hook's path is the installed version, or that a hook actually ran (only
/// the session check reads what was BUILT, and only for session-start); hooks outside the framework list (the Python
/// guards); settings.local.json or user settings, which could add or shadow a hook; a guard line that runs but whose
/// exit code is thrown away by something other than the shim's last line. Same-class fault it would miss: a SessionStart
/// hook whose command is right but whose timeout is too short to finish. A database read failing at start is reported
/// only then; a mistyped executable path that never invokes kor is not validated as a start call.
/// </summary>
public static class EnrollCheck
{
    public const int DefaultDays = 7;

    private const string ReviewGuard = "Framework/tools/git_hooks/pre_push_review.py";
    private const string OwnershipGuard = "Operations/tools/git_hooks/pre_push.py";

    /// <summary>The eight KOR repos (KOR Website added 9 Nov 2026, row 1980; StandardDetails 20 Dec 2026, Ian #157544; as Framework tools/framework_selftest.py FOLDERS), with their pre-push guards as wired on
    /// 3 Nov: the review guard everywhere (F3), the ownership guard where a repo had it before F3.</summary>
    public static readonly IReadOnlyList<KorRepo> Repos = new[]
    {
        new KorRepo("Framework", new[] { ReviewGuard }),
        new KorRepo("Operations", new[] { OwnershipGuard, ReviewGuard }),
        new KorRepo("KOR.Drafter", new[] { OwnershipGuard, ReviewGuard }),
        new KorRepo("KOR.RevitTools", new[] { ReviewGuard }),
        new KorRepo("NetworkOps", new[] { ReviewGuard }),
        new KorRepo("KOR Inspections Bookings", new[] { ReviewGuard }),
        new KorRepo("KOR Website", new[] { ReviewGuard }),   // split from Operations 9 Nov 2026 (board row 1980)
        new KorRepo("StandardDetails", new[] { ReviewGuard }),   // start folder 20 Dec 2026 (Ian #157544), guards as NetworkOps'
    };

    /// <summary>
    /// A record's explicit module may not split an enrolled module into worktree lanes. Exact enrollment wins;
    /// the enrolled-name-plus-dash convention also catches deleted worktrees. Other sibling names require actual
    /// git metadata, resolved by Git.ModuleOf, rather than guessing from arbitrary dashes.
    /// </summary>
    public static string? WorktreeModule(string module, string fromDir)
    {
        if (Repos.Any(r => string.Equals(r.Module, module, StringComparison.OrdinalIgnoreCase))) return null;
        var prefix = Repos.OrderByDescending(r => r.Module.Length)
            .FirstOrDefault(r => module.Length > r.Module.Length + 1 && module.StartsWith(r.Module + "-", StringComparison.OrdinalIgnoreCase));
        if (prefix is not null) return prefix.Module;
        // --module is a name, never a path to traverse when inspecting a sibling.
        if (module is "." or ".." || module != Git.Leaf(module) || module.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        var top = Git.TopLevelFast(fromDir);
        var parent = top is null ? null : Path.GetDirectoryName(top);
        if (parent is null) return null;
        var sibling = Path.Combine(parent, module);
        if (!File.Exists(Path.Combine(sibling, ".git"))) return null;
        var main = Git.ModuleOf(sibling);
        return string.Equals(main, module, StringComparison.OrdinalIgnoreCase) ? null
            : Repos.FirstOrDefault(r => string.Equals(r.Module, main, StringComparison.OrdinalIgnoreCase))?.Module;
    }

    public static readonly string[] GitCaptureHooks = { "post-commit", "post-merge", "post-checkout" };

    /// <summary>One framework hook: the settings event, the tools its matcher must cover (none = no matcher needed), the
    /// kor verb and what its arguments must say.</summary>
    /// <param name="Modules">the modules it is asked of; null = every one.</param>
    public sealed record Hook(string Name, string Event, string[] Tools, string Verb, Func<KorCall, bool> Fits, int? MinTimeout = null,
                              string[]? Modules = null);

    /// <summary>A kor call found in a settings hook: the event, its matcher, the verb and the parsed options.</summary>
    /// <param name="Timeout">the entry's "timeout" in seconds; null = not set (Claude Code's default, 60 s).</param>
    /// <param name="Entry">which one-entry line (kor pretool) of the file runs this check, counted from 1; null = a line of its own.</param>
    public sealed record KorCall(string Event, string? Matcher, string Verb, IReadOnlyList<string> Args, int? Timeout = null, int? Entry = null)
    {
        public string? Opt(string name)
        {
            var i = Args.ToList().IndexOf(name);
            return i >= 0 && i + 1 < Args.Count ? Args[i + 1] : null;
        }

        public bool Has(string flag) => Args.Contains(flag);
    }

    private static readonly string[] Shell = { "Bash", "PowerShell" };
    private static readonly string[] EnforceTools = { "Bash", "PowerShell", "Write", "Edit", "MultiEdit", "NotebookEdit" };
    private static readonly string[] RecallTools = { "Bash", "PowerShell", "Write", "Agent", "SendMessage" };

    /// <summary>kor verbs wired in some repos but not yet required of every one, each with the row that rolls it out. The
    /// enroll-check theory (EnrollCheckTests.RemovingAnyOneKorHookFailsNamingIt) skips exactly these.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYetRequired = new Dictionary<string, string>
    {
        // none now: kor repeat --hook (row 1998), the only entry (rollout row 2037), is cut (D9, Ian 26 Dec #164098)
    };

    // declared before Required: static fields initialise in text order (Required reads this)
    private static readonly string[] StallTools = { "Bash", "PowerShell", "WebFetch", "mcp__networkops__networkops_run" };

    // G5 (row 1474): every work tool, so its matcher must reach them all ("*" or none does); an MCP tool's name stands for them
    private static readonly string[] ContextTools = { "Bash", "PowerShell", "Read", "Write", "Edit", "MultiEdit", "Grep", "Glob", "Agent",
                                                     "WebFetch", "WebSearch", "SendMessage", "NotebookEdit", "mcp__networkops__networkops_run" };

    private static readonly string[] PlanReviewTools = { "Agent", "Bash", "PowerShell", "SendMessage" };

    /// <summary>The repos row 9679 wired kor plan-review in; the other four never had it (read 15 Dec), so it is not asked of them.</summary>
    private static readonly string[] PlanReviewModules = { "Framework", "Operations", "KOR.Drafter" };

    public const int RecordsPages = 4;

    /// <summary>Row 1393: the Stop capture-check's least timeout, in seconds.</summary>
    public const int StopCheckMinTimeout = 30;

    /// <summary>Claude Code's timeout for a command hook that sets none, in seconds.</summary>
    public const int DefaultHookTimeout = 60;

    public static readonly IReadOnlyList<Hook> Required = new[]
    {
        new Hook("SessionStart kor start --part record", "SessionStart", Array.Empty<string>(), "start", c => c.Opt("--part") == "record"),
        new Hook("SessionStart kor start --part state", "SessionStart", Array.Empty<string>(), "start", c => c.Opt("--part") == "state"),
        new Hook("SessionStart kor start --part memory --page 1", "SessionStart", Array.Empty<string>(), "start", c => c.Opt("--part") == "memory"),
        // the RECORDS pages (the lead, 3 Nov) are checked after this list: all RecordsPages of them, unless the repo runs the SMALL
        // START (row 1893, RESET step 1, framework-84's ruling 10 Nov): kor recall --hook on UserPromptSubmit brings the records that
        // match at the moment of acting instead of 4 pages at every start. A records --newest summary also wires them. Since 26 Dec
        // (row 9680, RecallVariants.HookDefault = specific) the hook brings a record only when it shares 3+ rare words with the moment
        // AND was written within a day of it, so most records past the newest 10 per kind reach a session only by a kor recall run.
        // --tag T alone is a board too (3 Nov: one product owner, tag-filtered board - the front-door repo's start)
        new Hook("SessionStart kor start --part board --owner ... (or --tag ...)", "SessionStart", Array.Empty<string>(), "start",
                 c => c.Opt("--part") == "board" && (c.Opt("--owner") is not null || c.Opt("--tag") is not null)),
        new Hook("SessionStart kor capture-start", "SessionStart", Array.Empty<string>(), "capture-start", _ => true),
        new Hook("SessionStart kor enroll-check", "SessionStart", Array.Empty<string>(), "enroll-check", _ => true),
        // --only sample makes the cut-output note alone (IAN'S PLAN step 6): it records nothing, so it is not the capture hook
        new Hook("PostToolUse (Bash|PowerShell) kor capture-tool", "PostToolUse", Shell, "capture-tool", c => c.Opt("--only") is null),
        new Hook("PostToolUseFailure (Bash|PowerShell) kor capture-tool", "PostToolUseFailure", Shell, "capture-tool", c => c.Opt("--only") is null),
        // the Grep entry (IAN'S PLAN step 6): dropped, a cut search is no longer marked as a sample and nothing else says so
        new Hook("PostToolUse (Grep) kor capture-tool --only sample", "PostToolUse", new[] { "Grep" }, "capture-tool", c => c.Opt("--only") == "sample"),
        // row 1393: the Stop check reads the ending turn off the transcript (a 4 MB tail; a background run's launch is found
        // by one pass over the file - 1.15 s warm on the 789 MB OverLORD transcript, 3 Nov) before its DB calls: at least
        // 30 s, so a cold read is never cut off (a hook cut off by its timeout is an ask silently lost)
        new Hook("Stop kor capture-check", "Stop", Array.Empty<string>(), "capture-check", _ => true, MinTimeout: StopCheckMinTimeout),
        new Hook("PostCompact kor capture-compact", "PostCompact", Array.Empty<string>(), "capture-compact", _ => true),
        new Hook("SessionEnd kor capture-end", "SessionEnd", Array.Empty<string>(), "capture-end", _ => true),
        new Hook("PreToolUse (Bash|PowerShell|Write|Edit|MultiEdit|NotebookEdit) kor enforce", "PreToolUse", EnforceTools, "enforce", _ => true),
        new Hook("FileChanged kor fresh --file-changed", "FileChanged", Array.Empty<string>(), "fresh", c => c.Has("--file-changed")),
        // G1, the stall guard (board row 1308): a target that failed twice in a row is refused at the third attempt. Its
        // matcher must reach the shells, WebFetch and the MCP tools (an MCP tool's name stands for them all here)
        new Hook("PreToolUse (Bash|PowerShell|WebFetch|mcp__.*) kor stall (G1 stall guard, row 1308)", "PreToolUse", StallTools, "stall", _ => true),
        // G5, the context cliff (board row 1474): WARN and STOP on every tool, the same on each prompt, and the Stop block
        // that asks for the handover - all three, or a session can reach the cliff with no warning
        new Hook("PreToolUse (*) kor context (G5 context cliff, row 1474)", "PreToolUse", ContextTools, "context", _ => true),
        // W1/W6 (Framework lanes/2026-11-19/PLAN-W1-W9-CHECKS.md check 1): no work tool until the start routine's docs are
        // read with the Read tool; every tool, so the same matcher as kor context; at least one --doc
        new Hook("PreToolUse (*) kor start-docs --doc ... (W1/W6, the start routine's docs read first)", "PreToolUse", ContextTools, "start-docs",
                 c => c.Opt("--doc") is not null),
        new Hook("UserPromptSubmit kor context (G5 context cliff, row 1474)", "UserPromptSubmit", Array.Empty<string>(), "context", _ => true),
        // row 1893 (the brain): the records nearest the act, before it - wired in 7 of 7 repos 19 Nov (Framework row 2196 found
        // a repo could drop them unnoticed: enroll-check did not ask for them)
        new Hook("PreToolUse (Bash|PowerShell|Write|Agent|SendMessage) kor recall (row 1893)", "PreToolUse", RecallTools, "recall",
                 c => !c.Has("--push-back")),
        new Hook("Stop kor recall --push-back (row 1893, push back on Ian's decisions)", "Stop", Array.Empty<string>(), "recall",
                 c => c.Has("--push-back")),
        new Hook("Stop kor context (G5 context cliff, row 1474)", "Stop", Array.Empty<string>(), "context", _ => true),
        // --only runs one part of the check, so it is not the whole hook
        new Hook("PreToolUse (Agent|Bash|PowerShell|SendMessage) kor plan-review (row 9679)", "PreToolUse", PlanReviewTools, "plan-review",
                 c => c.Opt("--only") is null, Modules: PlanReviewModules),
    };

    // kor.exe (or a bare kor) as the program, then its arguments
    internal static readonly Regex KorProgram = new(@"(?:^|[\s""'/\\])kor(?:\.exe)?[""']?\s+(.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);

    /// <summary>The arguments of a command line, split on blanks with "..." and '...' kept whole (quotes removed).</summary>
    public static List<string> SplitArgs(string s)
    {
        var args = new List<string>();
        var cur = new System.Text.StringBuilder();
        char? quote = null; var any = false;
        foreach (var ch in s)
        {
            if (quote is not null) { if (ch == quote) quote = null; else cur.Append(ch); continue; }
            if (ch is '"' or '\'') { quote = ch; any = true; continue; }
            if (char.IsWhiteSpace(ch)) { if (any || cur.Length > 0) args.Add(cur.ToString()); cur.Clear(); any = false; continue; }
            cur.Append(ch);
        }
        if (any || cur.Length > 0) args.Add(cur.ToString());
        return args;
    }

    /// <summary>Every kor call in a settings.json, or a single finding when the file cannot be read as settings.</summary>
    public static (List<KorCall> Calls, string? Unreadable) KorCalls(string? settingsJson)
    {
        var calls = new List<KorCall>();
        var entries = 0;
        if (settingsJson is null) return (calls, "no .claude/settings.json");
        JsonDocument doc;
        try { doc = JsonDocument.Parse(settingsJson, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
        catch (JsonException e) { return (calls, $".claude/settings.json is not JSON ({e.Message})"); }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("hooks", out var hooks)
                || hooks.ValueKind != JsonValueKind.Object)
                return (calls, null);
            foreach (var ev in hooks.EnumerateObject())
            {
                if (ev.Value.ValueKind != JsonValueKind.Array) continue;
                foreach (var group in ev.Value.EnumerateArray())
                {
                    if (group.ValueKind != JsonValueKind.Object) continue;
                    var matcher = group.TryGetProperty("matcher", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
                    if (!group.TryGetProperty("hooks", out var hs) || hs.ValueKind != JsonValueKind.Array) continue;
                    foreach (var h in hs.EnumerateArray())
                    {
                        if (h.ValueKind != JsonValueKind.Object || !h.TryGetProperty("command", out var cmd) || cmd.ValueKind != JsonValueKind.String) continue;
                        var km = KorProgram.Match(PreToolEntry.CutNotice(cmd.GetString()!));   // its crash notice is no argument
                        if (!km.Success) continue;
                        var args = SplitArgs(km.Groups[1].Value);
                        if (args.Count == 0) continue;
                        int? timeout = h.TryGetProperty("timeout", out var to) && to.ValueKind == JsonValueKind.Number && to.TryGetInt32(out var n) ? n : null;
                        // the one entry (BRIEF-ONE-PROCESS; Stop and UserPromptSubmit since BRIEF-RUN-GATE) is read as the checks it
                        // runs, each with its own matcher and time limit (the entry's timeout caps them all); a line it cannot read,
                        // or one for another event than it is wired on, stays one 'pretool' call, so every check it was meant to carry
                        // is reported missing
                        if (args[0] == PreToolEntry.Verb && PreToolEntry.EventOf(args) == ev.Name && TryPreTool(args) is { } groups)
                        {
                            var hooked = args.Contains("--hook");
                            var entry = ++entries;
                            calls.AddRange(groups.Select(g => new KorCall(ev.Name, g.When, g.Verb, hooked ? g.Args.Append("--hook").ToList() : g.Args.ToList(),
                                                                          Math.Min(g.WithinSeconds, timeout ?? DefaultHookTimeout), entry)));
                            continue;
                        }
                        calls.Add(new KorCall(ev.Name, matcher, args[0], args.Skip(1).ToList(), timeout));
                    }
                }
            }
        }
        return (calls, null);
    }

    private static List<PreToolEntry.Check>? TryPreTool(List<string> args)
    {
        try { return PreToolEntry.Parse(args.Skip(1).ToList()); }
        catch (ArgumentException) { return null; }
    }

    /// <summary>Does a settings matcher fire for this tool? None, "" or "*" = every tool; otherwise Claude Code's
    /// matcher is a regular expression over the tool name (Bash|PowerShell), anchored here so "Bash" is not "BashX".</summary>
    public static bool Covers(string? matcher, string tool)
    {
        if (string.IsNullOrEmpty(matcher) || matcher == "*") return true;
        try { return Regex.IsMatch(tool, "^(?:" + matcher + ")$"); }
        catch (ArgumentException) { return string.Equals(matcher, tool, StringComparison.Ordinal); }
    }

    /// <summary>Missing framework hooks and invalid parsed start arguments, by name; [] = the static checks pass.
    /// Uses KorCalls/SplitArgs and the CLI's shared validation, pairing resume and record hooks per module.
    /// Does not execute starts or test database reads: a syntactically paired hook can still fail at runtime.</summary>
    public static List<string> SettingsFindings(string? settingsJson, string module)
    {
        var (calls, unreadable) = KorCalls(settingsJson);
        if (unreadable is not null) return new List<string> { unreadable };
        var findings = new List<string>();
        var validStarts = new List<KorCall>();
        foreach (var call in calls.Where(c => c.Verb == "start"))
            if (StartOptions.Validate(call.Args, call.Has("--hook")) is { } reason)
                findings.Add($"SessionStart kor start --part {call.Opt("--part") ?? "all"}: {reason}");
            else validStarts.Add(call);
        foreach (var need in Required)
        {
            if (need.Modules is { } asked && !asked.Contains(module, StringComparer.OrdinalIgnoreCase)) continue;
            var fit = calls.Where(c => c.Event == need.Event && c.Verb == need.Verb && need.Fits(c)).ToList();
            var named = need.Name + " --hook";
            if (fit.Count == 0) { findings.Add($"missing {named}"); continue; }
            var hooked = fit.Where(c => c.Has("--hook")).ToList();
            if (hooked.Count == 0) { findings.Add($"{need.Name} has no --hook (a failure would fail the session)"); continue; }
            var wrong = hooked.Where(c => c.Opt("--module") is { } m && m != module).Select(c => c.Opt("--module")).Distinct().ToList();
            if (wrong.Count > 0) findings.Add($"{need.Name} names --module {string.Join(", ", wrong)}, not {module}");
            if (need.MinTimeout is { } min && hooked.All(c => (c.Timeout ?? DefaultHookTimeout) < min))
                findings.Add($"{need.Name} has a timeout of {hooked.Max(c => c.Timeout ?? DefaultHookTimeout)} s, under {min} s - it reads the " +
                             "turn from the transcript and asks for the turn's findings (row 1393); a hook cut off by its timeout asks nothing");
            var uncovered = need.Tools.Where(t => !hooked.Any(c => Covers(c.Matcher, t))).ToList();
            if (uncovered.Count > 0) findings.Add($"{need.Name} does not cover {string.Join(", ", uncovered)}");
        }
        // Ian, 27 Dec (#166622, no needless processes): once a repo has the one entry at an event, that event's checks may not grow back
        // one line at a time. An event with no entry yet passes with its separate lines.
        foreach (var at in PreToolEntry.VerbsAt.Keys)
        {
            var perCall = calls.Where(c => c.Event == at).ToList();
            if (!perCall.Any(c => c.Entry is not null)) continue;
            foreach (var c in perCall.Where(c => c.Entry is null))
                findings.Add($"{at} kor {c.Verb} is a separate line beside the one entry (kor pretool): one more process on every call it matches - make it a --check group of that entry, or drop it");
            if (perCall.Select(c => c.Entry).Where(e => e is not null).Distinct().Count() is > 1 and var n)
                findings.Add($"{at} has {n} one-entry lines (kor pretool): one process each - put their --check groups on one");
        }
        // Invalid starts already have a finding; their page counts must not reach Enumerable.Range below.
        var starts = validStarts.Where(c => c.Event == "SessionStart" && c.Has("--hook")).ToList();
        foreach (var lane in starts.Where(c => c.Opt("--part") is "record" or "resume").GroupBy(c => c.Opt("--module")))
        {
            var record = lane.Where(c => c.Opt("--part") == "record").ToList();
            var resume = lane.Any(c => c.Opt("--part") == "resume");
            if (record.Any(c => c.Has("--resume-part")) && !resume)
                findings.Add($"SessionStart kor start --module {lane.Key} --part record --resume-part has no --part resume --hook: the resume is on no part");
            else if (resume && record.Any(c => !c.Has("--resume-part")))
                findings.Add($"SessionStart kor start --module {lane.Key} --part resume has a record hook without --resume-part: the resume is printed twice");
        }
        // memory pages: every page 1..M of the M the valid hooks declare
        var mem = validStarts.Where(c => c.Event == "SessionStart" && c.Opt("--part") == "memory" && c.Has("--hook")).ToList();
        var declared = mem.Select(c => int.TryParse(c.Opt("--pages"), out var n) ? n : 1).DefaultIfEmpty(0).Max();
        var pages = mem.Select(c => int.TryParse(c.Opt("--page"), out var p) ? p : 1).ToHashSet();
        var lost = Enumerable.Range(1, declared).Where(p => !pages.Contains(p)).ToList();
        if (lost.Count > 0) findings.Add($"missing SessionStart kor start --part memory --page {string.Join(",", lost)} of {declared}");
        if (mem.Any(c => c.Has("--index")) && mem.Any(c => !c.Has("--index")))
            findings.Add("SessionStart kor start --part memory entries mix --index and no --index (pages come from different texts)");
        var board = validStarts.Where(c => c.Event == "SessionStart" && c.Opt("--part") == "board" && c.Has("--hook")
            && (c.Has("--page") || c.Has("--pages"))).ToList();
        var boardDeclared = board.Select(c => int.TryParse(c.Opt("--pages"), out var n) ? n : 1).DefaultIfEmpty(0).Max();
        var boardPages = board.Select(c => int.TryParse(c.Opt("--page"), out var p) ? p : 1).ToHashSet();
        var boardLost = Enumerable.Range(1, boardDeclared).Where(p => !boardPages.Contains(p)).ToList();
        if (boardLost.Count > 0) findings.Add($"missing SessionStart kor start --part board --page {string.Join(",", boardLost)} of {boardDeclared}");
        // records pages: every page 1..M of the M the hooks declare; with no pages, the --newest summary AND kor recall --hook on
        // UserPromptSubmit (rule below) - without them, the records reach the session nowhere
        var rec = validStarts.Where(c => c.Event == "SessionStart" && c.Opt("--part") == "records" && c.Has("--hook")).ToList();
        var newest = rec.Any(c => c.Has("--newest"));
        var recPaged = rec.Where(c => !c.Has("--newest")).ToList();
        var recDeclared = recPaged.Select(c => int.TryParse(c.Opt("--pages"), out var n) ? n : 1).DefaultIfEmpty(0).Max();
        var recPages = recPaged.Select(c => int.TryParse(c.Opt("--page"), out var p) ? p : 1).ToHashSet();
        var recall = calls.Any(c => c.Event == "UserPromptSubmit" && c.Verb == "recall" && c.Has("--hook"));
        // 1 Dec (row 2092 start-page, all 7 repos wired with --newest + recall): the records reach a session as complete pages,
        // or as the --newest summary TOGETHER with kor recall (the summary lists only the newest N per kind and sends the
        // rest to recall; since 26 Dec the hook brings only fresh, specific ones - row 9680 - so an older record needs a kor recall
        // run, and this check proves the wiring only, not that a record arrives). Recall alone (row 1893's small start) or --newest alone is a finding - each is half of the pair,
        // and removing either one must be caught (EnrollCheckTests.RemovingAnyOneKorHookFailsNamingIt on the live settings).
        if (recDeclared == 0 && !newest)
            findings.Add($"missing SessionStart kor start --part records --newest 10 --hook (with UserPromptSubmit kor recall --hook; " +
                         $"or every page --part records --page 1..{RecordsPages} --pages {RecordsPages} --hook)");
        if (recDeclared == 0 && newest && !recall)
            findings.Add("missing UserPromptSubmit kor recall --hook: SessionStart kor start --part records --newest lists only the newest " +
                         "records per kind and sends the rest to kor recall (the hook brings only fresh, specific ones; an older record needs a kor recall run)");
        var recLost = Enumerable.Range(1, recDeclared).Where(p => !recPages.Contains(p)).ToList();
        if (newest && recPaged.Any(c => c.Has("--page") || c.Has("--pages")))
            findings.Add("SessionStart kor start --part records entries mix --newest and --page/--pages (choose one records start)");
        else if (recLost.Count > 0) findings.Add($"missing SessionStart kor start --part records --page {string.Join(",", recLost)} of {recDeclared}");
        return findings;
    }

    /// <summary>Non-comment lines of a hook script.</summary>
    private static List<string> CodeLines(string text) =>
        text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();

    private static bool CallsCaptureGit(IEnumerable<string> lines, string hook) =>
        lines.Any(l => KorProgram.Match(l) is { Success: true } m && SplitArgs(m.Groups[1].Value) is var a
                       && a.Count >= 2 && a[0] == "capture-git" && a[1] == hook && a.Contains("--hook"));

    /// <summary>What is wrong with a repo's git hooks in <paramref name="hooksDir"/>; [] = all there.</summary>
    public static List<string> GitHookFindings(string? hooksDir, KorRepo repo)
    {
        if (hooksDir is null || !Directory.Exists(hooksDir)) return new List<string> { $"no git hooks folder ({hooksDir ?? "not a git repo"})" };
        var findings = new List<string>();
        foreach (var hook in GitCaptureHooks.Append("pre-push"))
        {
            var path = Path.Combine(hooksDir, hook);
            if (!File.Exists(path)) { findings.Add($"no .git/hooks/{hook}"); continue; }
            var lines = CodeLines(File.ReadAllText(path));
            if (!CallsCaptureGit(lines, hook)) findings.Add($".git/hooks/{hook} does not call kor capture-git {hook} --hook");
            if (hook != "pre-push") continue;
            foreach (var guard in repo.PrePushGuards)
                if (!lines.Any(l => l.Replace('\\', '/').Contains(guard, StringComparison.OrdinalIgnoreCase)))
                    findings.Add($".git/hooks/pre-push no longer runs its guard {guard}");
            // its LAST code line (review row 285: "contains" let `exit $rc` then `exit 0` through)
            if (lines.LastOrDefault() != "exit $rc") findings.Add(".git/hooks/pre-push does not end with its guards' result (exit $rc)");
        }
        return findings;
    }

    /// <summary>The repo's git hooks folder (core.hooksPath honoured); null for a non-repo, refusal when git cannot check.</summary>
    public static string? HooksDir(string repoDir)
    {
        var result = Git.Exec(repoDir, Git.DefaultTimeout, "rev-parse", "--git-path", "hooks");
        if (Git.NotARepository(result)) return null;
        if (!result.Ok || string.IsNullOrWhiteSpace(result.Stdout))
            throw Git.CouldNotCheck(repoDir, "hooks", "HEAD", result, Git.DefaultTimeout);
        var p = result.Stdout.Trim();
        return Path.GetFullPath(Path.IsPathRooted(p) ? p : Path.Combine(repoDir, p));
    }

    /// <summary>Sessions that RAN in the module in the last <paramref name="days"/> days (distinct session ids on its
    /// session-end and compact events), and session-start events written there in the same days.</summary>
    public static (int Ran, int Started) SessionCounts(string module, int days, BrainDb? db = null) =>
        BrainDb.Use(db, d =>
        {
            using var c = d.Command(
                "SELECT (SELECT COUNT(DISTINCT Session) FROM brain.Event WHERE Module = @m AND Kind IN (N'session-end', N'compact') " +
                "AND Session IS NOT NULL AND AtUtc >= DATEADD(day, -@d, SYSDATETIMEOFFSET())), " +
                "(SELECT COUNT(*) FROM brain.Event WHERE Module = @m AND Kind = N'session-start' " +
                "AND AtUtc >= DATEADD(day, -@d, SYSDATETIMEOFFSET()))");
            c.Parameters.Add("@m", System.Data.SqlDbType.NVarChar, 60).Value = module;
            c.Parameters.Add("@d", System.Data.SqlDbType.Int).Value = days;
            using var r = c.ExecuteReader();
            r.Read();
            return (r.GetInt32(0), r.GetInt32(1));
        });

    /// <summary>The session finding, or null: sessions ran and not one session-start was written.</summary>
    public static string? SessionFinding(int ran, int started, int days) =>
        ran > 0 && started == 0
            ? $"{ran} session(s) ran here in {days} days (session-end/compact events) and no session-start was written - capture-start is not reaching brain.Event"
            : null;

    /// <summary>A repo's findings: settings, git hooks, then sessions (read through <paramref name="sessions"/>).</summary>
    public static List<string> Check(string repoDir, KorRepo repo, Func<string, (int Ran, int Started)> sessions, int days)
    {
        var settings = Path.Combine(repoDir, ".claude", "settings.json");
        var findings = SettingsFindings(File.Exists(settings) ? File.ReadAllText(settings) : null, repo.Module);
        findings.AddRange(GitHookFindings(HooksDir(repoDir), repo));
        var (ran, started) = sessions(repo.Module);
        if (SessionFinding(ran, started, days) is { } s) findings.Add(s);
        return findings;
    }

    /// <summary>The repo of this table a folder is, by its leaf name; null = not one of the eight.</summary>
    public static KorRepo? RepoOf(string dir) =>
        Git.Leaf(dir) is { } leaf ? Repos.FirstOrDefault(r => string.Equals(r.Folder, leaf, StringComparison.OrdinalIgnoreCase)) : null;
}
