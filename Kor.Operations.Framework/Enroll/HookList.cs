using System.Text.Json;
using System.Text.Json.Nodes;
using static Kor.Operations.Framework.Enroll.EnrollCheck;

namespace Kor.Operations.Framework.Enroll;

/// <summary>
/// THE ONE LIST of the kor hook lines in the KOR repos' .claude/settings.json (IAN'S PLAN item 1, row 2138; Framework
/// lanes/2026-12-27/BRIEF-ONE-SETTINGS.md): <see cref="Hooks"/> says each line once, <see cref="Repos"/> says what a repo has of its
/// own and WHY. Started from the live files of 27 Dec; no check was added or dropped to make the repos alike. A line changed since is named in its repo's Why.
/// WHO READS IT: <c>kor pretool --rewrite DIR [--write]</c> makes a repo's kor lines from it (<see cref="Rewrite"/>), and
/// <c>kor enroll-check</c> fails when the file differs from what it makes, naming the difference (<see cref="Differences"/>).
/// TO CHANGE A LINE: change it here, INSTALL kor (the installed kor carries the list), then run the rewrite in each repo. A hand
/// edit of a settings file is a finding at that repo's next session start.
/// COMPARED, for every hook event: which kor lines there are (one missing, one extra), the program, the arguments in order, the
/// matcher, the time limit (none = Claude Code's 60 s), --hook, the one entry's own time limit and the order of its checks.
/// NOT COMPARED: quoting, the statusMessage, how lines are grouped, any other field of a hook ("if", "async"), the statusLine, and a line
/// that is not kor's. The crash notice's text is a note, not a finding (<see cref="Notes"/>).
/// SAME-CLASS MISS: a hook in settings.local.json or in the user's settings, which no one here reads.
/// </summary>
public static class HookList
{
    public const string Program = "C:/KOR-Operations/kor/kor.exe";
    public const int MemoryPages = 4;
    public const int BoardPages = 3;

    /// <summary>What one repo has of its own. Every Why is the reason it is not as the others'.</summary>
    /// <param name="Board">the arguments that name its rows on the board.</param>
    /// <param name="Docs">what its sessions must read before any other tool; empty = no start-docs line.</param>
    /// <param name="Checks">its per-call checks, in the order their reasons are printed.</param>
    /// <param name="EnforceWhen">the tools kor enforce runs on.</param>
    /// <param name="ShellCapture">the matchers of its capture-tool lines for the shells.</param>
    /// <param name="Owed">a check it lacks and is asked for: a finding until it is on, and the rewrite never adds it.</param>
    public sealed record RepoHooks(string Module, string[] Board, string[] Docs, string[] Checks, string EnforceWhen, string[] ShellCapture,
                                   (string Verb, string Why)[] Owed, params string[] Why);

    private const string Edits = "Bash|PowerShell|Write|Edit|MultiEdit|NotebookEdit";
    private const string EditsAndMessages = Edits + "|SendMessage";
    private const string HasNoPlanReview = "no plan-review: row 9679 wired it only where plan_review_guard.py had run (Framework, Operations, KOR.Drafter)";
    private const string MessagesToEnforce = "enforce also runs on SendMessage: with no plan-review line, that is how board_time sees a message (14 Dec, IAN'S PLAN step 6)";

    private static readonly string[] HandoverDocs = { "docs/HANDOVER.md#STATE NOW", "docs/HANDOVER.md#Five questions" };
    private static readonly string[] BothShells = { "Bash|PowerShell" };
    private static readonly string[] FiveChecks = { "enforce", "stall", "context", "start-docs", "recall" };
    private static readonly (string, string)[] Nothing = Array.Empty<(string, string)>();

    public static readonly IReadOnlyList<RepoHooks> Repos = new[]
    {
        new RepoHooks("Framework",
            new[] { "--owner", "Framework", "--plan", "docs/RESET-PLAN.md#Steps, in order", "--plan", "docs/HANDOVER.md#IAN'S PLAN" },
            new[] { "docs/HANDOVER.md#IAN'S PLAN", "docs/HANDOVER.md#STATE NOW", "docs/HANDOVER.md#Five questions", "docs/BUILD-PLAN.md" },
            new[] { "enforce", "stall", "plan-review", "context", "start-docs", "recall" }, Edits, new[] { "Bash", "PowerShell" }, Nothing,
            "its board pages carry the plan's steps, and its docs are the plan and BUILD-PLAN.md too: IAN'S PLAN is kept in this repo",
            "capture-tool is two lines, Bash and PowerShell, as first wired on 3 Nov: the same calls, one process a call"),
        new RepoHooks("Operations", new[] { "--owner", "Operations" }, HandoverDocs,
            new[] { "plan-review", "enforce", "stall", "context", "start-docs", "recall" }, Edits, BothShells, Nothing,
            "plan-review is first, where its Python guard's line was: the order only sets the order of the reasons"),
        new RepoHooks("KOR.Drafter", new[] { "--owner", "Virtual Drafter" }, Array.Empty<string>(),
            new[] { "plan-review", "enforce", "context", "recall", "stall" }, Edits, BothShells,
            new[] { ("start-docs", "row 2166: turning it on is the Framework lead's call") },
            "its rows on the board are Virtual Drafter's",
            "the checks stand in the order they were wired: the order only sets the order of the reasons"),
        new RepoHooks("KOR.RevitTools", new[] { "--tag", "Revit Tools" }, HandoverDocs, FiveChecks, EditsAndMessages, BothShells, Nothing,
            "its rows are the ones tagged Revit Tools: one product owner, a tag-filtered board (3 Nov)", HasNoPlanReview, MessagesToEnforce),
        new RepoHooks("NetworkOps", new[] { "--owner", "NetworkOps" }, HandoverDocs, FiveChecks, EditsAndMessages, BothShells, Nothing,
            HasNoPlanReview, MessagesToEnforce),
        new RepoHooks("KOR Inspections Bookings", new[] { "--owner", "Inspections Bookings" }, HandoverDocs, FiveChecks, EditsAndMessages, BothShells, Nothing,
            HasNoPlanReview, MessagesToEnforce),
        new RepoHooks("KOR Website", new[] { "--owner", "KOR Website" }, HandoverDocs, FiveChecks, EditsAndMessages, BothShells, Nothing,
            HasNoPlanReview, MessagesToEnforce + ". A CHANGE, the Framework lead's ruling of 27 Dec: the live file left SendMessage out, for no recorded reason, and differs until the rewrite is run there"),
        new RepoHooks("StandardDetails", new[] { "--owner", "Standard Details" }, HandoverDocs, FiveChecks, EditsAndMessages, BothShells, Nothing,
            HasNoPlanReview, MessagesToEnforce),
    };

    /// <summary>One kor hook, said once: what every repo is asked for and, by <see cref="Make"/>, the lines a listed repo gets.</summary>
    /// <param name="Fits">is this call the hook, among those of its event and verb.</param>
    /// <param name="Make">a repo's lines: matcher, arguments after the verb (without --hook) and time limit; none = the repo has no such line.</param>
    /// <param name="Says">the statusMessage a new line gets.</param>
    /// <param name="Tools">the tools its matcher must reach; null = its event has no matcher that matters.</param>
    /// <param name="Asked">asked of a module that is not on <see cref="Repos"/> too.</param>
    /// <param name="Paired">half of a pair: EnrollCheck.SettingsFindings has the rule for the pair, and it is not asked for alone.</param>
    public sealed record Hook(string Name, string Event, string Verb, Func<KorCall, bool> Fits, Func<RepoHooks, IEnumerable<Line>> Make, string Says,
                              string[]? Tools = null, int? MinTimeout = null, bool Asked = true, bool Paired = false)
    {
        /// <summary>Its lines' <see cref="KeyOf"/>, the same in every repo that has it.</summary>
        public string Key => Repos.SelectMany(Make).Select(l => KeyOf(new KorCall(Event, l.Matcher, Verb, l.Args, l.Timeout))).First();

        /// <summary>Is this repo asked for it: it has such a line, or it owes one. <paramref name="repo"/> null = a module not listed.</summary>
        public bool AskedOf(RepoHooks? repo) => !Paired && (repo is null ? Asked : Make(repo).Any() || repo.Owed.Any(o => o.Verb == Verb) && Event == PreToolEntry.ToolEvent);
    }

    public sealed record Line(string? Matcher, string[] Args, int Timeout);

    private static readonly string[] Shells = { "Bash", "PowerShell" };

    // every work tool: the matcher must reach them all; one MCP tool's name stands for them
    private static readonly string[] AllTools = { "Bash", "PowerShell", "Read", "Write", "Edit", "MultiEdit", "Grep", "Glob", "Agent",
                                                  "WebFetch", "WebSearch", "SendMessage", "NotebookEdit", "mcp__networkops__networkops_run" };

    private static Func<RepoHooks, IEnumerable<Line>> All(int timeout, params string[] args) => _ => new[] { new Line(null, args, timeout) };

    private static Func<RepoHooks, IEnumerable<Line>> Start(params string[] args) =>
        r => new[] { new Line(null, new[] { "--module", r.Module }.Concat(args).ToArray(), 30) };

    private static Func<RepoHooks, IEnumerable<Line>> Pages(int pages, Func<RepoHooks, IEnumerable<string>> args) =>
        r => Enumerable.Range(1, pages).Select(p => new Line(null, new[] { "--module", r.Module }.Concat(args(r)).Concat(new[] { "--page", $"{p}", "--pages", $"{pages}" }).ToArray(), 30));

    private static Func<RepoHooks, IEnumerable<Line>> PerCall(string verb, int timeout, Func<RepoHooks, string> when, Func<RepoHooks, string[]> args) =>
        r => r.Checks.Contains(verb) ? new[] { new Line(when(r), args(r), timeout) } : Array.Empty<Line>();

    private static string[] Module(RepoHooks r) => new[] { "--module", r.Module };
    private static readonly Func<KorCall, bool> Any = _ => true;
    private static Func<KorCall, bool> Part(string part) => c => c.Opt("--part") == part;

    public static readonly IReadOnlyList<Hook> Hooks = new[]
    {
        new Hook("SessionStart kor start --part record", "SessionStart", "start", Part("record"), Start("--part", "record", "--resume-part"),
                 "Reading what this module knows: five questions, open issues, stale records, decisions"),
        new Hook("SessionStart kor start --part resume", "SessionStart", "start", Part("resume"), Start("--part", "resume"),
                 "Reading this module's RESUME whole, on a part of its own", Paired: true),
        new Hook("SessionStart kor start --part state", "SessionStart", "start", Part("state"), Start("--part", "state"),
                 "Reading the module's STATE NOW from its handover at HEAD"),
        new Hook("SessionStart kor start --part memory --page 1", "SessionStart", "start", Part("memory"), Pages(MemoryPages, _ => new[] { "--part", "memory", "--index" }),
                 "Reading a page of this module's memory as an index"),
        // the --newest summary is half of a pair with kor recall at the prompt (1 Dec, row 2092): EnrollCheck.SettingsFindings holds the pair
        new Hook("SessionStart kor start --part records --newest", "SessionStart", "start", Part("records"), Start("--part", "records", "--newest", "10"),
                 "Reading this module's records: per kind its count and the newest 10; the rest by kor recall", Paired: true),
        // --tag T alone is a board too (3 Nov: one product owner, tag-filtered board)
        new Hook("SessionStart kor start --part board --owner ... (or --tag ...)", "SessionStart", "start",
                 c => c.Opt("--part") == "board" && (c.Opt("--owner") is not null || c.Opt("--tag") is not null),
                 Pages(BoardPages, r => new[] { "--part", "board" }.Concat(r.Board)), "Reading a page of this lead's rows off the board (the source of truth)"),
        new Hook("SessionStart kor capture-start", "SessionStart", "capture-start", Any, All(15), "Marking this session's start, so a commit made in it is captured"),
        new Hook("SessionStart kor enroll-check", "SessionStart", "enroll-check", Any, All(30), "Is this repo still wired as the one settings list says"),
        new Hook("FileChanged kor fresh --file-changed", "FileChanged", "fresh", c => c.Has("--file-changed"), All(15, "--file-changed"),
                 "Marking the records a changed file makes stale"),

        // the per-call checks, each repo's in its own order (RepoHooks.Checks)
        new Hook("PreToolUse (Bash|PowerShell|Write|Edit|MultiEdit|NotebookEdit) kor enforce", PreToolEntry.ToolEvent, "enforce", Any,
                 PerCall("enforce", 15, r => r.EnforceWhen, Module), "", Edits.Split('|')),
        // G1 (row 1308): a target that failed twice in a row is refused at the third attempt
        new Hook("PreToolUse (Bash|PowerShell|WebFetch|mcp__.*) kor stall (G1 stall guard, row 1308)", PreToolEntry.ToolEvent, "stall", Any,
                 PerCall("stall", 15, _ => "Bash|PowerShell|WebFetch|mcp__.*", Module), "", new[] { "Bash", "PowerShell", "WebFetch", "mcp__networkops__networkops_run" }),
        // --only runs one part of the check, so it is not the whole hook
        new Hook("PreToolUse (Agent|Bash|PowerShell|SendMessage) kor plan-review (row 9679)", PreToolEntry.ToolEvent, "plan-review", c => c.Opt("--only") is null,
                 PerCall("plan-review", 20, _ => "Agent|Bash|PowerShell|SendMessage", _ => Array.Empty<string>()), "",
                 new[] { "Agent", "Bash", "PowerShell", "SendMessage" }, Asked: false),
        // G5 (row 1474): WARN and STOP on every tool, the same on each prompt, and the Stop block that asks for the handover - all three
        new Hook("PreToolUse (*) kor context (G5 context cliff, row 1474)", PreToolEntry.ToolEvent, "context", Any,
                 PerCall("context", 10, _ => "*", Module), "", AllTools),
        // W1/W6 (Framework lanes/2026-11-19/PLAN-W1-W9-CHECKS.md check 1): no work tool until the start routine's docs are read
        new Hook("PreToolUse (*) kor start-docs --doc ... (W1/W6, the start routine's docs read first)", PreToolEntry.ToolEvent, "start-docs", c => c.Opt("--doc") is not null,
                 PerCall("start-docs", 10, _ => "*", r => r.Docs.SelectMany(d => new[] { "--doc", d }).ToArray()), "", AllTools),
        // row 1893 (the brain): the records nearest the act, before it
        new Hook("PreToolUse (Bash|PowerShell|Write|Agent|SendMessage) kor recall (row 1893)", PreToolEntry.ToolEvent, "recall", c => !c.Has("--push-back"),
                 PerCall("recall", 15, _ => "Bash|PowerShell|Write|Agent|SendMessage", _ => Array.Empty<string>()), "",
                 new[] { "Bash", "PowerShell", "Write", "Agent", "SendMessage" }),

        // row 1393: it reads the ending turn off the transcript (1.15 s warm on a 789 MB one), so a cold read must not be cut off
        new Hook("Stop kor capture-check", "Stop", "capture-check", Any, All(StopCheckMinTimeout), "", MinTimeout: StopCheckMinTimeout),
        new Hook("Stop kor context (G5 context cliff, row 1474)", "Stop", "context", Any, r => new[] { new Line(null, Module(r), 10) }, ""),
        new Hook("Stop kor recall --push-back (row 1893, push back on Ian's decisions)", "Stop", "recall", c => c.Has("--push-back"), All(15, "--push-back"), ""),
        new Hook("UserPromptSubmit kor context (G5 context cliff, row 1474)", "UserPromptSubmit", "context", Any, r => new[] { new Line(null, Module(r), 10) }, ""),
        new Hook("UserPromptSubmit kor recall", "UserPromptSubmit", "recall", c => !c.Has("--push-back"), All(15), "", Paired: true),

        // the Grep entry (IAN'S PLAN step 6): --only sample makes the cut-output note alone and records nothing
        new Hook("PostToolUse (Grep) kor capture-tool --only sample", "PostToolUse", "capture-tool", c => c.Opt("--only") == "sample",
                 _ => new[] { new Line("Grep", new[] { "--only", "sample" }, 20) }, "Marking a truncated search as a sample", new[] { "Grep" }),
        new Hook("PostToolUse (Bash|PowerShell) kor capture-tool", "PostToolUse", "capture-tool", c => c.Opt("--only") is null,
                 r => r.ShellCapture.Select(m => new Line(m, Array.Empty<string>(), 15)), "Recording a test, build, migration or gate result", Shells),
        new Hook("PostToolUseFailure (Bash|PowerShell) kor capture-tool", "PostToolUseFailure", "capture-tool", c => c.Opt("--only") is null,
                 _ => new[] { new Line("Bash|PowerShell", Array.Empty<string>(), 15) }, "Recording a failed test, build, migration or gate", Shells),
        new Hook("PostCompact kor capture-compact", "PostCompact", "capture-compact", Any, All(15), "Storing the compaction summary as this lane's resume"),
        new Hook("SessionEnd kor capture-end", "SessionEnd", "capture-end", Any, All(10), "Marking this session's end"),
    };

    public static RepoHooks? RepoOf(string module) => Repos.FirstOrDefault(r => string.Equals(r.Module, module, StringComparison.OrdinalIgnoreCase));

    /// <summary>The kor lines the list gives a repo, as <see cref="EnrollCheck.KorCalls"/> would read them.</summary>
    public static List<KorCall> CallsOf(RepoHooks repo)
    {
        var calls = Hooks.SelectMany(h => h.Make(repo).Select(l => new KorCall(h.Event, l.Matcher, h.Verb, l.Args.Append("--hook").ToList(), l.Timeout))).ToList();
        // a stable sort: the per-call checks in the repo's own order, everything else as listed
        return calls.Where(c => c.Event != PreToolEntry.ToolEvent)
            .Concat(calls.Where(c => c.Event == PreToolEntry.ToolEvent).OrderBy(c => Array.IndexOf(repo.Checks, c.Verb))).ToList();
    }

    /// <summary>One difference between a file and the list: the event, the line it is about (<see cref="KeyOf"/>) and what to say.</summary>
    public sealed record Difference(string Event, string Key, string Text);

    /// <summary>What a call is, so two readings of one line can be told from two lines: its event, verb and the arguments that name its part.</summary>
    public static string KeyOf(KorCall c) =>
        $"{c.Event} kor {c.Verb}" + string.Concat(new[] { "--part", "--only" }.Where(c.Has).Select(o => $" {o} {c.Opt(o)}")) + (c.Has("--push-back") ? " --push-back" : "");

    private static string PageKeyOf(KorCall c) => KeyOf(c) + (c.Opt("--page") is { } p ? $" --page {p}" : "");

    private static string Matcher(KorCall c) => string.IsNullOrEmpty(c.Matcher) ? "*" : c.Matcher;
    private static IEnumerable<string> Own(KorCall c) => c.Args.Where(a => a != "--hook");
    private static string Text(KorCall c) => string.Join(" ", Own(c).Select(a => a.Any(char.IsWhiteSpace) ? $"\"{a}\"" : a));
    private static bool SameProgram(string? p) => p is not null && string.Equals(p.Trim('"').Replace('\\', '/'), Program, StringComparison.OrdinalIgnoreCase);

    /// <summary>How a live line differs from the listed one; empty = it is that line.</summary>
    private static List<string> Unlike(KorCall live, KorCall want)
    {
        var d = new List<string>();
        if (!SameProgram(live.Wire?.Program)) d.Add($"runs {live.Wire?.Program}, not {Program}");
        if (!Own(live).SequenceEqual(Own(want), StringComparer.Ordinal)) d.Add($"has the arguments '{Text(live)}', the list '{Text(want)}'");
        if (Matcher(live) != Matcher(want)) d.Add($"has the matcher {Matcher(live)}, the list {Matcher(want)}");
        if ((live.Timeout ?? DefaultHookTimeout) != want.Timeout) d.Add($"has a time limit of {live.Timeout ?? DefaultHookTimeout} s, the list {want.Timeout} s");
        if (!live.Has("--hook")) d.Add("has no --hook");
        return d;
    }

    /// <summary>Every difference between a file's kor calls and the list's for the repo; [] = the file is what the list makes.</summary>
    public static List<Difference> Differences(IReadOnlyList<KorCall> live, RepoHooks repo)
    {
        const string from = " (the one settings list, HookList.cs)";
        var found = new List<Difference>();
        var want = CallsOf(repo);
        foreach (var ev in want.Select(c => c.Event).Concat(live.Select(c => c.Event)).Distinct().ToList())
        {
            var have = live.Where(c => c.Event == ev).ToList();
            var need = want.Where(c => c.Event == ev).ToList();
            var (left, owed) = (have.ToList(), need.ToList());
            foreach (var c in have)
                if (owed.FirstOrDefault(w => Unlike(c, w).Count == 0) is { } same) { left.Remove(c); owed.Remove(same); }
            foreach (var c in left.ToList())
                if (owed.FirstOrDefault(w => PageKeyOf(w) == PageKeyOf(c)) is { } near)
                {
                    found.Add(new Difference(ev, KeyOf(c), $"{PageKeyOf(c)} {string.Join(", ", Unlike(c, near))}{from}"));
                    left.Remove(c); owed.Remove(near);
                }
            found.AddRange(owed.Select(w => new Difference(ev, KeyOf(w), $"missing {PageKeyOf(w)}: '{Text(w)}'{from}")));
            found.AddRange(left.Select(c => new Difference(ev, KeyOf(c), $"extra {PageKeyOf(c)}: '{Text(c)}' is not on the list for {repo.Module}{from}")));

            if (!PreToolEntry.VerbsAt.ContainsKey(ev) || need.Count == 0) continue;
            var inEntry = have.Where(c => c.Entry is not null).ToList();
            if (have.Count > 0 && inEntry.Count == 0)
                found.Add(new Difference(ev, ev, $"{ev} has {have.Count} separate kor line(s), one process each: the list makes them the one entry (kor pretool){from}"));
            if (inEntry.Count == 0) continue;
            var limit = PreToolEntry.EntryTimeout(need.Select(c => c.Timeout));
            if (inEntry.FirstOrDefault(c => (c.Wire?.EntryTimeout ?? DefaultHookTimeout) != limit) is { } off)
                found.Add(new Difference(ev, ev, $"{ev} kor pretool has a time limit of {off.Wire?.EntryTimeout ?? DefaultHookTimeout} s, the list {limit} s{from}"));
            var (runs, listed) = (inEntry.Select(KeyOf).ToList(), need.Select(KeyOf).ToList());
            if (!runs.SequenceEqual(listed) && runs.Order(StringComparer.Ordinal).SequenceEqual(listed.Order(StringComparer.Ordinal)))
                found.Add(new Difference(ev, ev, $"{ev} kor pretool runs {string.Join(", ", inEntry.Select(c => c.Verb))}, the list's order is {string.Join(", ", need.Select(c => c.Verb))}{from}"));
        }
        return found;
    }

    /// <summary>What is named and does not fail: a one entry whose crash notice is missing or is not the one that names this repo's own checks.</summary>
    public static List<string> Notes(IReadOnlyList<KorCall> live) =>
        live.Where(c => c.Entry is not null).GroupBy(c => c.Entry)
            .Where(g => g.First().Wire?.Notice != PreToolEntry.Notice(g.First().Event, g.Select(c => c.Verb)))
            .Select(g => $"{g.First().Event} kor pretool's crash notice is {(string.IsNullOrEmpty(g.First().Wire?.Notice) ? "missing" : "not this repo's own")} (kor pretool --rewrite writes it)").ToList();

    /// <summary>The settings text with the repo's kor lines as the list makes them; null when nothing changes. An event whose kor lines
    /// already are the list's is left as it is but for the crash notice. In any other event the kor lines are made anew, where the
    /// first of them was; one that is already right is kept as written. Every line that is not kor's stays, in its own group.
    /// <paramref name="changed"/> is the changed commands, one a line. A check the repo owes (<see cref="RepoHooks.Owed"/>) is not added.</summary>
    public static string? Rewrite(string settingsJson, string module, out string? changed)
    {
        changed = null;
        var repo = RepoOf(module) ?? throw new ArgumentException($"{module} is not on the settings list ({string.Join(", ", Repos.Select(r => r.Module))})");
        var root = JsonNode.Parse(settingsJson, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
                   ?? throw new ArgumentException("settings.json is not a JSON object");
        var (live, unreadable) = KorCalls(settingsJson);
        if (unreadable is not null) throw new ArgumentException(unreadable);
        if (root["hooks"] is null) root["hooks"] = new JsonObject();
        var hooks = root["hooks"] as JsonObject ?? throw new ArgumentException("settings.json: hooks is not an object");
        var want = CallsOf(repo);
        var said = new List<string>();
        foreach (var ev in Differences(live, repo).Select(d => d.Event).Distinct().ToList())
            RewriteEvent(hooks, ev, want.Where(c => c.Event == ev).ToList(), said);
        foreach (var (ev, node) in hooks)
            foreach (var h in HooksIn(node as JsonArray))
                if (Str(h["command"]) is { } cmd && PreToolEntry.Expand(cmd, ev) is not null)
                {
                    var full = PreToolEntry.CutNotice(cmd).TrimEnd() + PreToolEntry.Notice(ev, CallOf(h, ev).Select(c => c.Verb));
                    if (full == cmd) continue;
                    h["command"] = full;
                    said.Add(full);
                }
        if (said.Count == 0) return null;
        changed = string.Join("\n", said);
        return PreToolEntry.Indented(root);
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static IEnumerable<JsonObject> HooksIn(JsonArray? groups) =>
        (groups ?? new JsonArray()).OfType<JsonObject>().SelectMany(g => (g["hooks"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()).ToList();

    /// <summary>One hook object read as kor calls, by the one parser; empty = it is not kor's.</summary>
    private static List<KorCall> CallOf(JsonObject hook, string ev, string? matcher = null)
    {
        var group = new JsonObject { ["hooks"] = new JsonArray(hook.DeepClone()) };
        if (matcher is not null) group["matcher"] = matcher;
        return KorCalls(new JsonObject { ["hooks"] = new JsonObject { [ev] = new JsonArray(group) } }.ToJsonString()).Calls;
    }

    private static void RewriteEvent(JsonObject hooks, string ev, List<KorCall> want, List<string> said)
    {
        if (hooks[ev] is not JsonArray groups)
        {
            if (hooks[ev] is not null) throw new ArgumentException($"settings.json: hooks.{ev} is not a list");
            hooks[ev] = groups = new JsonArray();
        }
        var kept = new List<(KorCall Call, JsonObject Hook)>();   // the separate lines taken out, to be put back where one is right
        int? at = null;
        for (var gi = 0; gi < groups.Count; gi++)
        {
            if (groups[gi] is not JsonObject g || g["hooks"] is not JsonArray hs) continue;
            for (var hi = 0; hi < hs.Count; hi++)
            {
                if (hs[hi] is not JsonObject h || CallOf(h, ev, Str(g["matcher"])) is not { Count: > 0 } calls) continue;
                if (calls[0].Entry is null) kept.Add((calls[0], h));
                hs.RemoveAt(hi--);
                at ??= gi;
            }
            if (hs.Count > 0 || at is null) continue;
            groups.RemoveAt(gi--);
        }
        var made = new List<JsonObject>();
        if (PreToolEntry.VerbsAt.ContainsKey(ev) && want.Count > 0)
        {
            var line = PreToolEntry.LineFor(Program, want.Select(c => (c.Matcher, c.Verb, (IReadOnlyList<string>)c.Args, c.Timeout)), ev) + PreToolEntry.Notice(ev, want.Select(c => c.Verb));
            var hook = NewHook(line, PreToolEntry.EntryTimeout(want.Select(c => c.Timeout)),
                $"The {(ev == PreToolEntry.ToolEvent ? "per-call" : ev)} kor checks in ONE process, each on its own time limit: {string.Join(", ", want.Select(c => c.Verb))}");
            made.Add(Group(ev == PreToolEntry.ToolEvent ? "*" : null, hook));
            said.Add(line);
        }
        else
            foreach (var w in want)
            {
                JsonObject hook;
                var right = kept.FindIndex(k => Unlike(k.Call, w).Count == 0);
                if (right >= 0) { hook = (JsonObject)kept[right].Hook.DeepClone(); kept.RemoveAt(right); }
                else
                {
                    var command = string.Join(" ", new[] { Program, w.Verb }.Concat(Own(w).Select(PreToolEntry.Quote)).Append("--hook"));
                    hook = NewHook(command, w.Timeout ?? DefaultHookTimeout, Hooks.First(h => h.Event == ev && h.Verb == w.Verb && h.Fits(w)).Says);
                    said.Add(command);
                }
                if (made.Count > 0 && Str(made[^1]["matcher"]) == w.Matcher) ((JsonArray)made[^1]["hooks"]!).Add(hook);
                else made.Add(Group(w.Matcher, hook));
            }
        if (made.Count == 0 && groups.Count == 0) hooks.Remove(ev);
        for (var i = 0; i < made.Count; i++) groups.Insert(Math.Clamp((at ?? groups.Count) + i, 0, groups.Count), made[i]);
        if (want.Count == 0 || kept.Count > 0) said.Add($"{ev}: taken out: {string.Join("; ", kept.Select(k => $"kor {k.Call.Verb} {Text(k.Call)}".TrimEnd()))}");
    }

    private static JsonObject NewHook(string command, int timeout, string says) =>
        new() { ["type"] = "command", ["command"] = command, ["timeout"] = timeout, ["statusMessage"] = says };

    private static JsonObject Group(string? matcher, JsonObject hook)
    {
        var g = new JsonObject();
        if (matcher is not null) g["matcher"] = matcher;
        g["hooks"] = new JsonArray(hook);
        return g;
    }
}
