using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Start;

namespace Kor.Operations.Framework.Enroll;

/// <summary>A KOR repo the framework enrols: its folder (beside the others) and its brain module (= the folder's leaf, as
/// ClaudeCapture.ModuleOf names it).</summary>
public sealed record KorRepo(string Folder)
{
    public string Module => Folder;
}

/// <summary>
/// <c>kor enroll-check</c> (Framework board row 1209, mistake 139: capture was wired only in Framework while "all repos" was
/// claimed). Three checks per repo, each naming what is wrong:
/// <list type="number">
/// <item>.claude/settings.json holds the kor hook lines THE ONE LIST gives this repo (<see cref="HookList"/>, which says what is
/// compared and what is not): none missing, none extra, none different. First the rules that say why a fault matters
/// (<see cref="SettingsFindings"/>: a hook missing, without --hook, naming another module, not reaching a tool, cut off too early,
/// a start option kor start would refuse, a page or half of a pair missing, a separate line beside the one entry), then every other
/// difference from the list. No start is ever run. A crash notice that is missing or old is a note (<see cref="HookList.Notes"/>).</item>
/// <item>The git hooks (git's own hooks path, so core.hooksPath is honoured): post-commit, post-merge and post-checkout
/// each call <c>kor capture-git &lt;that hook&gt;</c>, and so does pre-push. A push meets ONE review gate (Ian, 30 Dec 2026), found
/// from the remotes: a server on a file path (fs01) runs it in its own pre-receive hook, and the local pre-push only records; any
/// other remote (GitHub), or no remote, needs it in the local pre-push, which exits with its result. Comment lines never count.</item>
/// <item>brain.Event: a module where a session RAN in the last N days (a session-end or compact event with a session id:
/// both are written by lane-level hooks, so the session was in this repo) but no session-start was written in those days
/// fails - capture-start is not reaching the DB there. N = 7 by default: the measure on 3 Nov was 46 of 46 Framework
/// sessions that ended had a start, and 5 modules had their first start that day, so any shorter window would pass a
/// module idle since its last start and a longer one would hide a break for a week more.</item>
/// </list>
/// What it does NOT check: that kor.exe at the hook's path is the installed version, or that a hook actually ran (only
/// the session check reads what was BUILT, and only for session-start); hooks that are not kor's (the Python
/// guards); settings.local.json or user settings, which could add or shadow a hook; a guard line that runs but whose
/// exit code is thrown away by something other than the shim's last line; a push to an address that is no remote of the repo
/// (from an fs01 repo it meets no gate); a server whose core.hooksPath points away from the hook read here. Same-class fault it
/// would miss: a hook switched off by a field no one compares ("if"). A database read failing at start is reported only then.
/// </summary>
public static class EnrollCheck
{
    public const int DefaultDays = 7;

    private const string ReviewGuard = "Framework/tools/git_hooks/pre_push_review.py";
    private const string ServerGate = "Framework/tools/git_hooks/pre_receive_review.py";

    /// <summary>The time a server gets to show its pre-receive hook: the session start hook has 30 s for everything.</summary>
    private static readonly TimeSpan ServerLimit = TimeSpan.FromSeconds(5);

    /// <summary>The eight KOR repos (KOR Website added 9 Nov 2026, row 1980; StandardDetails 20 Dec 2026, Ian #157544; as Framework
    /// tools/framework_selftest.py FOLDERS).</summary>
    public static readonly IReadOnlyList<KorRepo> Repos = new[]
    {
        "Framework", "Operations", "KOR.Drafter", "KOR.RevitTools", "NetworkOps", "KOR Inspections Bookings", "KOR Website", "StandardDetails",
    }.Select(f => new KorRepo(f)).ToList();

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

    /// <summary>A kor call found in a settings hook: the event, its matcher, the verb and the parsed options.</summary>
    /// <param name="Timeout">the entry's "timeout" in seconds; null = not set (Claude Code's default, 60 s).</param>
    /// <param name="Entry">which one-entry line (kor pretool) of the file runs this check, counted from 1; null = a line of its own.</param>
    public sealed record KorCall(string Event, string? Matcher, string Verb, IReadOnlyList<string> Args, int? Timeout = null, int? Entry = null, Wiring? Wire = null)
    {
        public string? Opt(string name)
        {
            var i = Args.ToList().IndexOf(name);
            return i >= 0 && i + 1 < Args.Count ? Args[i + 1] : null;
        }

        public bool Has(string flag) => Args.Contains(flag);
    }

    /// <summary>How a call is written in the file, beside what it runs: the program, the hook's own time limit (null = none set) and,
    /// for the one entry, the crash notice after it ("" = none).</summary>
    public sealed record Wiring(string Program, int? EntryTimeout, string? Notice);

    public const int RecordsPages = 4;

    /// <summary>Row 1393: the Stop capture-check's least timeout, in seconds.</summary>
    public const int StopCheckMinTimeout = 30;

    /// <summary>Claude Code's timeout for a command hook that sets none, in seconds.</summary>
    public const int DefaultHookTimeout = 60;

    // kor.exe (or a bare kor) as the program, then its arguments
    internal static readonly Regex KorProgram = new(@"(?:^|[\s""'/\\])kor(?:\.exe)?[""']?\s+(.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
    private static readonly Regex KorVerb = new(@"\A-{0,2}[a-z][a-z0-9-]*\z", RegexOptions.CultureInvariant);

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
                        var line = PreToolEntry.CutNotice(cmd.GetString()!);   // its crash notice is no argument
                        var notice = cmd.GetString()![line.Length..];
                        var km = KorProgram.Match(line);
                        if (!km.Success) continue;
                        var args = SplitArgs(km.Groups[1].Value);
                        // a verb is lower-case: ".../KOR Website/tools/x.py" is a path, not kor with an argument
                        if (args.Count == 0 || !KorVerb.IsMatch(args[0])) continue;
                        var program = line[..km.Groups[1].Index].TrimEnd();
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
                                                                          Math.Min(g.WithinSeconds, timeout ?? DefaultHookTimeout), entry, new Wiring(program, timeout, notice))));
                            continue;
                        }
                        calls.Add(new KorCall(ev.Name, matcher, args[0], args.Skip(1).ToList(), timeout, Wire: new Wiring(program, timeout, null)));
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

    /// <summary>What is wrong with the kor hooks of a settings.json, by name; [] = it is what the one list makes. The rules hold for any
    /// module; the comparison with the list for the modules on it. Static: no start is run and no database read.</summary>
    public static List<string> SettingsFindings(string? settingsJson, string module)
    {
        var (calls, unreadable) = KorCalls(settingsJson);
        if (unreadable is not null) return new List<string> { unreadable };
        var findings = new List<string>();
        var named = new HashSet<string>(StringComparer.Ordinal);   // the lines (HookList.KeyOf) a rule has already found fault with
        void Say(string finding, string line) { findings.Add(finding); named.Add(line); }
        var repo = HookList.RepoOf(module);
        var validStarts = new List<KorCall>();
        foreach (var call in calls.Where(c => c.Verb == "start"))
            if (StartOptions.Validate(call.Args, call.Has("--hook")) is { } reason)
                Say($"SessionStart kor start --part {call.Opt("--part") ?? "all"}: {reason}", HookList.KeyOf(call));
            else validStarts.Add(call);
        foreach (var need in HookList.Hooks)
        {
            if (!need.AskedOf(repo)) continue;
            var fit = calls.Where(c => c.Event == need.Event && c.Verb == need.Verb && need.Fits(c)).ToList();
            var key = need.Key;
            if (fit.Count == 0) { Say($"missing {need.Name} --hook" + (repo?.Owed.FirstOrDefault(o => o.Verb == need.Verb) is { Why: { } why } && need.Event == PreToolEntry.ToolEvent ? $" ({why})" : ""), key); continue; }
            var hooked = fit.Where(c => c.Has("--hook")).ToList();
            if (hooked.Count == 0) { Say($"{need.Name} has no --hook (a failure would fail the session)", key); continue; }
            var wrong = hooked.Where(c => c.Opt("--module") is { } m && m != module).Select(c => c.Opt("--module")).Distinct().ToList();
            if (wrong.Count > 0) Say($"{need.Name} names --module {string.Join(", ", wrong)}, not {module}", key);
            if (need.MinTimeout is { } min && hooked.All(c => (c.Timeout ?? DefaultHookTimeout) < min))
                Say($"{need.Name} has a timeout of {hooked.Max(c => c.Timeout ?? DefaultHookTimeout)} s, under {min} s - it reads the " +
                             "turn from the transcript and asks for the turn's findings (row 1393); a hook cut off by its timeout asks nothing", key);
            var uncovered = (need.Tools ?? Array.Empty<string>()).Where(t => !hooked.Any(c => Covers(c.Matcher, t))).ToList();
            if (uncovered.Count > 0) Say($"{need.Name} does not cover {string.Join(", ", uncovered)}", key);
        }
        // Ian, 27 Dec (#166622, no needless processes): once a repo has the one entry at an event, that event's checks may not grow back
        // one line at a time. An event with no entry at all is a difference from the list, below.
        foreach (var at in PreToolEntry.VerbsAt.Keys)
        {
            var perCall = calls.Where(c => c.Event == at).ToList();
            if (!perCall.Any(c => c.Entry is not null)) continue;
            foreach (var c in perCall.Where(c => c.Entry is null))
                Say($"{at} kor {c.Verb} is a separate line beside the one entry (kor pretool): one more process on every call it matches - make it a --check group of that entry, or drop it", HookList.KeyOf(c));
            if (perCall.Select(c => c.Entry).Where(e => e is not null).Distinct().Count() is > 1 and var n)
                Say($"{at} has {n} one-entry lines (kor pretool): one process each - put their --check groups on one", at);
        }
        // Invalid starts already have a finding; their page counts must not reach Enumerable.Range below.
        var starts = validStarts.Where(c => c.Event == "SessionStart" && c.Has("--hook")).ToList();
        foreach (var lane in starts.Where(c => c.Opt("--part") is "record" or "resume").GroupBy(c => c.Opt("--module")))
        {
            var record = lane.Where(c => c.Opt("--part") == "record").ToList();
            var resume = lane.Any(c => c.Opt("--part") == "resume");
            if (record.Any(c => c.Has("--resume-part")) && !resume)
                Say($"SessionStart kor start --module {lane.Key} --part record --resume-part has no --part resume --hook: the resume is on no part", "SessionStart kor start --part resume");
            else if (resume && record.Any(c => !c.Has("--resume-part")))
                Say($"SessionStart kor start --module {lane.Key} --part resume has a record hook without --resume-part: the resume is printed twice", "SessionStart kor start --part record");
        }
        // memory pages: every page 1..M of the M the valid hooks declare
        var mem = validStarts.Where(c => c.Event == "SessionStart" && c.Opt("--part") == "memory" && c.Has("--hook")).ToList();
        var declared = mem.Select(c => int.TryParse(c.Opt("--pages"), out var n) ? n : 1).DefaultIfEmpty(0).Max();
        var pages = mem.Select(c => int.TryParse(c.Opt("--page"), out var p) ? p : 1).ToHashSet();
        var lost = Enumerable.Range(1, declared).Where(p => !pages.Contains(p)).ToList();
        if (lost.Count > 0) Say($"missing SessionStart kor start --part memory --page {string.Join(",", lost)} of {declared}", "SessionStart kor start --part memory");
        if (mem.Any(c => c.Has("--index")) && mem.Any(c => !c.Has("--index")))
            Say("SessionStart kor start --part memory entries mix --index and no --index (pages come from different texts)", "SessionStart kor start --part memory");
        var board = validStarts.Where(c => c.Event == "SessionStart" && c.Opt("--part") == "board" && c.Has("--hook")
            && (c.Has("--page") || c.Has("--pages"))).ToList();
        var boardDeclared = board.Select(c => int.TryParse(c.Opt("--pages"), out var n) ? n : 1).DefaultIfEmpty(0).Max();
        var boardPages = board.Select(c => int.TryParse(c.Opt("--page"), out var p) ? p : 1).ToHashSet();
        var boardLost = Enumerable.Range(1, boardDeclared).Where(p => !boardPages.Contains(p)).ToList();
        if (boardLost.Count > 0) Say($"missing SessionStart kor start --part board --page {string.Join(",", boardLost)} of {boardDeclared}", "SessionStart kor start --part board");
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
            Say($"missing SessionStart kor start --part records --newest 10 --hook (with UserPromptSubmit kor recall --hook; " +
                         $"or every page --part records --page 1..{RecordsPages} --pages {RecordsPages} --hook)", "SessionStart kor start --part records");
        if (recDeclared == 0 && newest && !recall)
            Say("missing UserPromptSubmit kor recall --hook: SessionStart kor start --part records --newest lists only the newest " +
                         "records per kind and sends the rest to kor recall (the hook brings only fresh, specific ones; an older record needs a kor recall run)", "UserPromptSubmit kor recall");
        var recLost = Enumerable.Range(1, recDeclared).Where(p => !recPages.Contains(p)).ToList();
        if (newest && recPaged.Any(c => c.Has("--page") || c.Has("--pages")))
            Say("SessionStart kor start --part records entries mix --newest and --page/--pages (choose one records start)", "SessionStart kor start --part records");
        else if (recLost.Count > 0) Say($"missing SessionStart kor start --part records --page {string.Join(",", recLost)} of {recDeclared}", "SessionStart kor start --part records");
        // the differences the list alone sees; a line a rule above has named is not named twice
        if (repo is not null) findings.AddRange(HookList.Differences(calls, repo).Where(d => !named.Contains(d.Key)).Select(d => d.Text));
        return findings;
    }

    /// <summary>Non-comment lines of a hook script.</summary>
    private static List<string> CodeLines(string text) =>
        text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();

    private static bool CallsCaptureGit(IEnumerable<string> lines, string hook) =>
        lines.Any(l => KorProgram.Match(l) is { Success: true } m && SplitArgs(m.Groups[1].Value) is var a
                       && a.Count >= 2 && a[0] == "capture-git" && a[1] == hook && a.Contains("--hook"));

    private static bool Runs(IEnumerable<string> lines, string script) =>
        lines.Any(l => l.Replace('\\', '/').Contains(script, StringComparison.OrdinalIgnoreCase));

    /// <summary>What is wrong with a repo's git hooks in <paramref name="hooksDir"/>, given where it pushes; [] = all there.</summary>
    public static List<string> GitHookFindings(string? hooksDir, IReadOnlyList<string> pushUrls)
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
            var servers = pushUrls.Where(Path.IsPathRooted).ToList();
            findings.AddRange(servers.Select(ServerGateFinding).OfType<string>());
            var recordsOnly = servers.Count > 0 && servers.Count == pushUrls.Count;
            if (recordsOnly && lines.FirstOrDefault(l => l.Contains(".py") || l.Contains("--result")) is { } more)
                findings.Add($".git/hooks/pre-push does more than record, and the server is the gate: {more}");
            if (!recordsOnly && !Runs(lines, ReviewGuard)) findings.Add($".git/hooks/pre-push no longer runs its guard {ReviewGuard}");
            // its LAST code line (review row 285: "contains" let `exit $rc` then `exit 0` through)
            var end = recordsOnly ? "exit 0" : "exit $rc";
            if (lines.LastOrDefault() != end) findings.Add($".git/hooks/pre-push does not end with {end}");
        }
        return findings;
    }

    /// <summary>What is wrong with the review gate of the bare repo at <paramref name="bare"/>; null = it is there. A server that
    /// does not answer is "could not check", never "missing".</summary>
    private static string? ServerGateFinding(string bare)
    {
        var path = Path.Combine(bare, "hooks", "pre-receive");
        try
        {
            var read = Task.Run(() => File.ReadAllText(path));
            if (!read.Wait(ServerLimit)) return $"could not check the server's gate {path}: no answer in {ServerLimit.TotalSeconds:0} s";
            return Runs(CodeLines(read.Result), ServerGate) ? null : $"the server's gate {path} does not run {ServerGate}";
        }
        catch (AggregateException e)
        {
            return e.InnerException is FileNotFoundException or DirectoryNotFoundException
                ? $"the server's gate is missing: {path}" : $"could not check the server's gate {path}: {e.InnerException?.Message}";
        }
    }

    /// <summary>Every address the repo's remotes push to, as git resolves them.</summary>
    public static List<string> PushUrls(string repoDir)
    {
        var result = Git.Exec(repoDir, Git.DefaultTimeout, "remote", "-v");
        if (Git.NotARepository(result)) return new List<string>();
        if (!result.Ok) throw Git.CouldNotCheck(repoDir, "remotes", "HEAD", result, Git.DefaultTimeout);
        return Regex.Matches(result.Stdout ?? "", @"^[^\t]+\t(.+) \(push\)\r?$", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();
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
        findings.AddRange(GitHookFindings(HooksDir(repoDir), PushUrls(repoDir)));
        var (ran, started) = sessions(repo.Module);
        if (SessionFinding(ran, started, days) is { } s) findings.Add(s);
        return findings;
    }

    /// <summary>The repo of this table a folder is, by its leaf name; null = not one of the eight.</summary>
    public static KorRepo? RepoOf(string dir) =>
        Git.Leaf(dir) is { } leaf ? Repos.FirstOrDefault(r => string.Equals(r.Folder, leaf, StringComparison.OrdinalIgnoreCase)) : null;
}
