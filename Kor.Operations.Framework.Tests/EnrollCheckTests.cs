using System.Text.Json.Nodes;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enroll;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Board row 1209 (mistake 139), kor enroll-check, on COPIES of the real files: this repo's .claude/settings.json and its
/// .git/hooks shims (read as git resolves the hooks path). Covers: the real copies pass; removing ANY ONE kor hook entry
/// of the real settings - each of them, enumerated from the file, not a list written here - fails, and the finding names
/// that hook (event, verb, and the start part or its memory or records page); a board entry with --tag in place of
/// --owner passes and one with neither fails; a narrowed matcher, a dropped --hook and a wrong --module
/// each fail naming it; a git hook file deleted, its capture-git line removed or commented out each fail naming it;
/// a push that would meet no review gate, or two, fails, and a server that does not answer is "could not check"; the session rule (ran, none
/// started) fails and the other three cases pass; the live session counts read brain.Event; the verb's hook mode prints
/// ONE line and exits 0 on a failing repo, and its plain mode exits 1.
/// Does NOT cover: settings.local.json or user settings; that kor.exe at the hook path is the installed build; a hook
/// entry present but disabled by a matcher no tool name matches other than the ones listed.
/// </summary>
public class EnrollCheckTests
{
    private static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Path.Exists(Path.Combine(d.FullName, ".git"))) d = d.Parent;
        Assert.NotNull(d);
        return d!.FullName;
    }

    private static string RawSettings() => File.ReadAllText(Path.Combine(RepoRoot(), ".claude", "settings.json"));

    /// <summary>The repo's live settings with a one PreToolUse entry (kor pretool, BRIEF-ONE-PROCESS) put back as its separate lines,
    /// so every test below removes or changes ONE check's hook as it always has; TheRealSettingsPass also reads the file as it is.</summary>
    private static string RealSettings() => PreToolEntry.Split(RawSettings());

    // Add an extra start to a good settings file: required hooks remain intact, so exactly one new finding is owed.
    // Validation reads arguments only; these cases must never execute a start or write a session record.
    [Theory]
    [InlineData("--part board --ownr Framework", "--ownr")]
    [InlineData("--part all", "--part")]
    public void AnInvalidExtraStartIsOneFinding(string tail, string badOption)
    {
        var baseline = EnrollCheck.SettingsFindings(RealSettings(), This.Module);
        var settings = Mutate(r => r["hooks"]!["SessionStart"]![0]!["hooks"]!.AsArray().Add(new JsonObject
        {
            ["type"] = "command",
            ["command"] = $"kor.exe start --module {This.Module} {tail} --hook"
        }));
        var findings = EnrollCheck.SettingsFindings(settings, This.Module);
        Assert.Equal(baseline.Count + 1, findings.Count);
        var added = Assert.Single(findings.Except(baseline));
        Assert.StartsWith("SessionStart kor start ", added);
        Assert.Contains(badOption, added);
    }

    [Fact]
    public void AValidExtraStartIsNamedAsExtra()
    {
        var baseline = EnrollCheck.SettingsFindings(RealSettings(), This.Module);
        var settings = Mutate(r => r["hooks"]!["SessionStart"]![0]!["hooks"]!.AsArray().Add(new JsonObject
        {
            ["type"] = "command",
            ["command"] = $"kor.exe start --module {This.Module} --part board --owner Framework --hook"
        }));
        Assert.StartsWith("extra SessionStart kor start --part board", Assert.Single(EnrollCheck.SettingsFindings(settings, This.Module).Except(baseline)));
    }

    [Theory]
    [InlineData("memory")]
    [InlineData("records")]
    public void InvalidPageCountsReturnFindingsWithoutRunningStart(string part)
    {
        var settings = System.Text.Json.JsonSerializer.Serialize(new { hooks = new { SessionStart = new[] { new { hooks = new[]
        {
            new { type = "command", command = $"kor.exe start --module M --part {part} --pages -1 --hook" }
        } } } } });
        Assert.Contains($"SessionStart kor start --part {part}: --page 1 --pages -1: need 1 <= page <= pages",
                        EnrollCheck.SettingsFindings(settings, "M"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void MemoryPagesMustAllUseTheSameIndexMode(bool first, bool second)
    {
        string Settings(bool a, bool b) => System.Text.Json.JsonSerializer.Serialize(new
        {
            hooks = new { SessionStart = new[] { new { hooks = new[]
            {
                new { type = "command", command = "kor.exe start --module zz --part memory --page 1 --pages 2 --hook" + (a ? " --index" : "") },
                new { type = "command", command = "kor.exe start --module zz --part memory --page 2 --pages 2 --hook" + (b ? " --index" : "") },
            } } } },
        });
        var baseline = EnrollCheck.SettingsFindings(Settings(false, false), "zz");
        var findings = EnrollCheck.SettingsFindings(Settings(first, second), "zz");
        if (first == second) Assert.Equal(baseline, findings);
        else
        {
            Assert.Equal(baseline.Count + 1, findings.Count);
            Assert.Equal("SessionStart kor start --part memory entries mix --index and no --index (pages come from different texts)",
                         Assert.Single(findings.Except(baseline)));
        }
        Assert.DoesNotContain(baseline, f => f.Contains("--index", StringComparison.Ordinal));
    }

    private static KorRepo This => RepoFor(RepoRoot());

    private static KorRepo RepoFor(string dir)
    {
        var module = Git.ModuleOf(dir);
        var repo = EnrollCheck.Repos.SingleOrDefault(r => string.Equals(r.Module, module, StringComparison.OrdinalIgnoreCase));
        Assert.True(repo is not null, $"No enrolled KOR repo for '{dir}' (module '{module}').");
        return repo!;
    }

    /// <summary>The test resolver must fail, never skip, for an unenrolled folder with or without Git metadata.
    /// Does not cover damaged linked-worktree metadata; Git.ModuleOf owns that resolution.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnenrolledFolderFailsLoudly(bool gitRepo)
    {
        var dir = Path.Combine(Path.GetTempPath(), "kor-unenrolled-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            if (gitRepo) Assert.NotNull(Git.Run(dir, "init", "-q"));
            var error = Assert.Throws<Xunit.Sdk.TrueException>(() => RepoFor(dir));
            Assert.Contains("No enrolled KOR repo", error.Message);
            Assert.Contains(dir, error.Message);
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>(description, settings JSON with that one kor hook removed) for every kor hook entry in the real file.</summary>
    public static IEnumerable<object[]> EachKorHookRemoved()
    {
        var root = JsonNode.Parse(RealSettings())!;
        var hooks = root["hooks"]!.AsObject();
        foreach (var (ev, groups) in hooks.ToList())
            for (var g = 0; g < groups!.AsArray().Count; g++)
            {
                var hs = groups[g]!["hooks"]!.AsArray();
                for (var h = 0; h < hs.Count; h++)
                {
                    var cmd = hs[h]!["command"]?.GetValue<string>() ?? "";
                    if (!cmd.Contains("kor.exe")) continue;
                    var copy = JsonNode.Parse(root.ToJsonString())!;
                    copy["hooks"]![ev]![g]!["hooks"]!.AsArray().RemoveAt(h);
                    yield return new object[] { $"{ev}: {cmd[(cmd.IndexOf("kor.exe") + 8)..]}", copy.ToJsonString() };
                }
            }
    }

    [Fact]
    public void TheRealSettingsPass()
    {
        Assert.Empty(EnrollCheck.SettingsFindings(RawSettings(), This.Module));
        // put back as separate lines, the same checks are found, and the only fault is that they are separate
        Assert.All(EnrollCheck.SettingsFindings(RealSettings(), This.Module), f => Assert.Contains("separate kor line(s), one process each", f));
    }

    /// <summary>The real settings carry no kor context hook until install, so the removal theory below never reaches G5's three
    /// requirements (review row 514). These do, on a file that holds only them: other requirements' findings are not looked at.</summary>
    private static string ContextSettings(string preMatcher = "*", string module = "M", string pre = "--hook", string prompt = "--hook", bool stop = true)
    {
        string Group(string? matcher, string flag) => "{" + (matcher is null ? "" : $"\"matcher\":\"{matcher}\",") +
            $"\"hooks\":[{{\"type\":\"command\",\"command\":\"kor.exe context --module {module} {flag}\"}}]}}";
        var stopHook = stop ? "," + "\"Stop\":[" + Group(null, "--hook") + "]" : "";
        return "{\"hooks\":{\"PreToolUse\":[" + Group(preMatcher, pre) + "],\"UserPromptSubmit\":[" + Group(null, prompt) + "]" + stopHook + "}}";
    }

    private static List<string> ContextFindings(string settings) =>
        EnrollCheck.SettingsFindings(settings, "M").Where(f => f.Contains("row 1474", StringComparison.Ordinal)).ToList();

    [Fact]
    public void G5sThreeHooksPassWhenAllAreWired() => Assert.Empty(ContextFindings(ContextSettings()));

    [Fact]
    public void AMissingG5HookIsAFinding()
    {
        Assert.Contains(ContextFindings(ContextSettings(stop: false)), f => f.StartsWith("missing Stop", StringComparison.Ordinal));
        var noPrompt = ContextSettings().Replace("kor.exe context --module M --hook\"}]}],\"Stop", "kor.exe state --module M --hook\"}]}],\"Stop");
        Assert.Contains(ContextFindings(noPrompt), f => f.StartsWith("missing UserPromptSubmit", StringComparison.Ordinal));
    }

    [Fact]
    public void ANarrowedG5MatcherIsAFinding() =>
        Assert.Contains(ContextFindings(ContextSettings(preMatcher: "Bash")), f => f.Contains("does not cover", StringComparison.Ordinal));

    [Fact]
    public void AWrongModuleOnG5sHooksIsAFinding() =>
        Assert.Equal(3, ContextFindings(ContextSettings(module: "Other")).Count(f => f.Contains("names --module Other", StringComparison.Ordinal)));

    [Fact]
    public void AG5HookWithoutHookFlagIsAFinding() =>
        Assert.Contains(ContextFindings(ContextSettings(pre: "")), f => f.Contains("has no --hook", StringComparison.Ordinal));

    /// <summary>Row 1893 (RESET step 1): the small start drops the records pages at start; kor recall --hook on UserPromptSubmit brings
    /// the matching records at the moment of acting. Without recall, no records pages is a finding; a partial set is one either way.</summary>
    private static List<string> RecordsFindings(string recordsPages, bool recall)
    {
        var start = "{\"hooks\":[" + string.Join(",", recordsPages.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => $"{{\"type\":\"command\",\"command\":\"kor.exe start --module M --part records --page {p} --pages 4 --hook\"}}")) + "]}";
        var prompt = recall ? ",\"UserPromptSubmit\":[{\"hooks\":[{\"type\":\"command\",\"command\":\"kor.exe recall --hook\"}]}]" : "";
        return EnrollCheck.SettingsFindings("{\"hooks\":{\"SessionStart\":[" + start + "]" + prompt + "}}", "M")
            .Where(f => f.Contains("--part records", StringComparison.Ordinal)).ToList();
    }

    [Fact]
    public void RecordsNeedAllFourPagesOrNewestWithRecallAndRecallAloneIsAFinding()
    {
        // 1 Dec (row 2092 start-page): recall alone is no longer enough - the records need the --newest summary with it
        Assert.Contains(RecordsFindings("", recall: true), f => f.Contains("--part records --newest", StringComparison.Ordinal));
        Assert.Empty(RecordsFindings("1,2,3,4", recall: false));                           // the old start
        Assert.Contains(RecordsFindings("", recall: false), f => f.Contains("kor recall --hook", StringComparison.Ordinal));
        Assert.Contains(RecordsFindings("1,2,4", recall: true), f => f.Contains("--page 3 of 4", StringComparison.Ordinal));
        Assert.Contains(RecordsFindings("1,3", recall: false), f => f.Contains("--page 2,4 of 4", StringComparison.Ordinal));
    }

    [Fact]
    public void EveryKorHookIsEnumerated()
    {
        // the real file holds 4 memory pages, 4 records pages, record, state, board, capture-start, enroll-check, capture-tool
        // x2 or x3, capture-check, capture-compact, capture-end, enforce, fresh: at least 20 - an enumeration that found few would
        // make the theory below pass by testing nothing
        Assert.True(EachKorHookRemoved().Count() >= 20, $"only {EachKorHookRemoved().Count()} kor hooks found");
    }

    [Theory]
    [MemberData(nameof(EachKorHookRemoved))]
    public void RemovingAnyOneKorHookFailsNamingIt(string removed, string settings)
    {
        var findings = EnrollCheck.SettingsFindings(settings, This.Module);
        Assert.NotEmpty(findings);
        var ev = removed[..removed.IndexOf(':')];
        var args = EnrollCheck.SplitArgs(removed[(removed.IndexOf(':') + 1)..]);
        var text = string.Join(" | ", findings);
        Assert.Contains(ev, text);
        Assert.Contains(args[0], text);   // the verb
        var part = args.IndexOf("--part") is var i and >= 0 ? args[i + 1] : null;
        if (part is not null) Assert.Contains($"--part {part}", text);
        if (args.IndexOf("--page") is var p and >= 0) Assert.Contains($"--page {args[p + 1]}", text);
    }

    private static string Mutate(Action<JsonNode> change)
    {
        var root = JsonNode.Parse(RealSettings())!;
        change(root);
        return root.ToJsonString();
    }

    private static IEnumerable<JsonNode> KorHooks(JsonNode root, string ev, string verb) =>
        root["hooks"]![ev]!.AsArray().SelectMany(g => g!["hooks"]!.AsArray())
            .Where(h => (h!["command"]?.GetValue<string>() ?? "").Contains($"kor.exe {verb}"))!;

    /// <summary>The plan-review findings of the real settings with every plan-review hook removed, read as one module's.</summary>
    private static List<string> FindingsWithoutPlanReview(string module)
    {
        var s = Mutate(r =>
        {
            foreach (var h in KorHooks(r, "PreToolUse", "plan-review").ToList()) h.Parent!.AsArray().Remove(h);
        });
        Assert.DoesNotContain("plan-review", s);   // the mutation took
        return EnrollCheck.SettingsFindings(s, module).Where(f => f.Contains("plan-review", StringComparison.Ordinal)).ToList();
    }

    [Theory]
    [InlineData("Framework")]
    [InlineData("Operations")]
    [InlineData("KOR.Drafter")]
    [InlineData("KOR.RevitTools")]
    [InlineData("NetworkOps")]
    [InlineData("KOR Inspections Bookings")]
    [InlineData("KOR Website")]
    [InlineData("StandardDetails")]
    public void ARemovedPlanReviewHookIsAFindingInEveryRepo(string module) =>
        Assert.StartsWith("missing PreToolUse", Assert.Single(FindingsWithoutPlanReview(module)));

    [Fact]
    public void ANarrowedMatcherFailsNamingTheToolLeftOut()
    {
        var s = Mutate(r =>
        {
            foreach (var g in r["hooks"]!["PostToolUse"]!.AsArray())
                if (g!["hooks"]!.AsArray().Any(h => (h!["command"]?.GetValue<string>() ?? "").Contains("capture-tool")))
                    g["matcher"] = "Bash";
        });
        Assert.Contains(EnrollCheck.SettingsFindings(s, This.Module), f => f.Contains("PostToolUse") && f.Contains("does not cover PowerShell"));
    }

    // 3 Nov (one product owner, tag-filtered board): a board entry with --tag and no --owner is a board; one with neither is not
    [Theory]
    [InlineData(" --tag \"Revit Tools\"", false)]
    [InlineData("", true)]
    public void ABoardEntryNeedsAnOwnerOrATag(string replacement, bool fails)
    {
        var s = Mutate(r =>
        {
            foreach (var h in KorHooks(r, "SessionStart", "start"))
            {
                var c = h!["command"]!.GetValue<string>();
                if (c.Contains("--part board"))
                    h["command"] = System.Text.RegularExpressions.Regex.Replace(c, @" --owner (""[^""]*""|\S+)", "")
                                       .Replace(" --no-helpers", "").Replace(" --hook", replacement + " --hook");
            }
        });
        Assert.DoesNotContain("--owner", s);   // the mutation took: the board entry has no owner left
        Assert.Equal(replacement.Length > 0, s.Contains("--tag"));
        var findings = EnrollCheck.SettingsFindings(s, This.Module);
        Assert.Equal(fails, findings.Any(f => f.StartsWith("missing SessionStart kor start --part board --owner")));
        if (!fails) Assert.Contains(findings, f => f.Contains("--part board --page 1 has the arguments"));   // a board, but not the listed one
    }

    [Fact]
    public void ADroppedHookFlagFailsNamingIt()
    {
        var s = Mutate(r =>
        {
            foreach (var h in KorHooks(r, "Stop", "capture-check"))
                h["command"] = h["command"]!.GetValue<string>().Replace(" --hook", "");
        });
        Assert.Contains(EnrollCheck.SettingsFindings(s, This.Module), f => f.Contains("Stop kor capture-check has no --hook"));
    }

    // row 1393: the Stop capture-check reads the ending turn off the transcript - an entry left at the old 15 s fails, naming it
    [Theory]
    [InlineData(15, true)]
    [InlineData(29, true)]
    [InlineData(30, false)]
    [InlineData(null, false)]   // not set: Claude Code's default, 60 s
    public void AStopCheckTimeoutUnder30SecondsFailsNamingIt(int? timeout, bool fails)
    {
        var s = Mutate(r =>
        {
            foreach (var h in KorHooks(r, "Stop", "capture-check"))
                if (timeout is { } t) h["timeout"] = t; else h.AsObject().Remove("timeout");
        });
        var findings = EnrollCheck.SettingsFindings(s, This.Module);
        Assert.Equal(fails, findings.Any(f => f.Contains("Stop kor capture-check has a timeout of") && f.Contains("under 30 s") && f.Contains("row 1393")));
    }

    [Fact]
    public void AWrongModuleFailsNamingIt()
    {
        var s = Mutate(r =>
        {
            foreach (var h in KorHooks(r, "PreToolUse", "enforce"))
                h["command"] = "C:/KOR-Operations/kor/kor.exe enforce --module \"SomewhereElse\" --hook";
        });
        Assert.Contains(EnrollCheck.SettingsFindings(s, This.Module), f => f.Contains("enforce names --module SomewhereElse"));
    }

    [Fact]
    public void NoSettingsFileFails() =>
        Assert.Equal(new[] { "no .claude/settings.json" }, EnrollCheck.SettingsFindings(null, This.Module));

    // ---- git hooks ----------------------------------------------------------------------------------------------------
    private static string CopyRealHooks()
    {
        var real = EnrollCheck.HooksDir(RepoRoot());
        Assert.NotNull(real);
        var dir = Path.Combine(Path.GetTempPath(), "kor-enroll-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        foreach (var h in EnrollCheck.GitCaptureHooks.Append("pre-push"))
            File.Copy(Path.Combine(real!, h), Path.Combine(dir, h));
        return dir;
    }

    private static void Rewrite(string dir, string hook, Func<string, bool> dropLine, Func<string, string>? change = null)
    {
        var p = Path.Combine(dir, hook);
        var lines = File.ReadAllLines(p).Where(l => !dropLine(l)).Select(l => change is null ? l : change(l)).ToArray();
        File.WriteAllLines(p, lines);
    }

    [Fact]
    public void TheRealGitHooksPass()
    {
        var dir = CopyRealHooks();
        try { Assert.Empty(EnrollCheck.GitHookFindings(dir, EnrollCheck.PushUrls(RepoRoot()))); }
        finally { Directory.Delete(dir, true); }
    }

    public static IEnumerable<object[]> GitHooks() => EnrollCheck.GitCaptureHooks.Append("pre-push").Select(h => new object[] { h });

    [Theory]
    [MemberData(nameof(GitHooks))]
    public void AGitHookWithoutItsCaptureLineFailsNamingIt(string hook)
    {
        foreach (var how in new[] { "deleted", "line removed", "line commented out" })
        {
            var dir = CopyRealHooks();
            try
            {
                if (how == "deleted") File.Delete(Path.Combine(dir, hook));
                else if (how == "line removed") Rewrite(dir, hook, l => l.Contains("capture-git"));
                else Rewrite(dir, hook, _ => false, l => l.Contains("capture-git") && !l.TrimStart().StartsWith('#') ? "# " + l : l);
                var findings = EnrollCheck.GitHookFindings(dir, EnrollCheck.PushUrls(RepoRoot()));
                Assert.True(findings.Any(f => f.Contains($"hooks/{hook}")), $"{hook} {how}: {string.Join(" | ", findings)}");
                Assert.DoesNotContain(findings, f => EnrollCheck.GitCaptureHooks.Append("pre-push").Where(h => h != hook).Any(o => f.Contains($"hooks/{o} ")));
            }
            finally { Directory.Delete(dir, true); }
        }
    }

    private const string GitHub = "git@github.com:x/y.git";
    private const string Local = "python -I \"C:/VIsual Studio Projects/Framework/tools/git_hooks/pre_push_review.py\"\nrc=$?\nkor.exe capture-git pre-push --result \"$rc\" --hook\nexit $rc\n";
    private const string Records = "kor.exe capture-git pre-push --hook\nexit 0\n";
    private const string Gate = "exec python -I \"C:/VIsual Studio Projects/Framework/tools/git_hooks/pre_receive_review.py\"\n";

    /// <summary>One gate a push: the shim, the server's pre-receive (null = none there), the remotes ("server" = a bare repo folder,
    /// "down" = a host that is not there) and what the findings say, one each (null = no finding).</summary>
    [Theory]
    [InlineData(Local, null, GitHub, null)]
    [InlineData(Records, null, GitHub, "no longer runs its guard|does not end with exit $rc")]
    [InlineData(Local + "exit 0\n", null, GitHub, "does not end with exit $rc")]   // review row 285
    [InlineData(Records, null, "", "no longer runs its guard|does not end with exit $rc")]
    [InlineData(Records, Gate, "server", null)]
    [InlineData(Records, null, "server", "gate is missing")]
    [InlineData(Records, "# " + Gate, "server", "does not run")]
    [InlineData(Records, null, "down", "could not check")]
    [InlineData(Local, Gate, "server", "does more than record|does not end with exit 0")]
    [InlineData(Records, Gate, "server " + GitHub, "no longer runs its guard|does not end with exit $rc")]
    [InlineData(Local, Gate, "server " + GitHub, null)]
    public void APushMeetsOneGate(string shim, string? gate, string remotes, string? says)
    {
        var dir = CopyRealHooks();
        try
        {
            File.WriteAllText(Path.Combine(dir, "pre-push"), shim);
            var server = Directory.CreateDirectory(Path.Combine(dir, "bare.git", "hooks")).Parent!.FullName;
            if (gate is not null) File.WriteAllText(Path.Combine(server, "hooks", "pre-receive"), gate);
            var urls = remotes.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(r => r == "server" ? server : r == "down" ? "//kor-no-such-host.invalid/git/x.git" : r).ToArray();
            var findings = EnrollCheck.GitHookFindings(dir, urls);
            var want = says?.Split('|') ?? Array.Empty<string>();
            Assert.True(findings.Count == want.Length && want.All(w => findings.Any(f => f.Contains(w))), string.Join(" | ", findings));
        }
        finally { Directory.Delete(dir, true); }
    }

    // ---- sessions -----------------------------------------------------------------------------------------------------
    [Theory]
    [InlineData(3, 0, true)]
    [InlineData(0, 0, false)]
    [InlineData(3, 1, false)]
    [InlineData(0, 2, false)]
    public void TheSessionRuleFailsOnlyWhenSessionsRanAndNoneStarted(int ran, int started, bool fails) =>
        Assert.Equal(fails, EnrollCheck.SessionFinding(ran, started, 7) is not null);

    [Fact]
    public void TheLiveSessionCountsReadBrainEvent()
    {
        // Operations wired capture-start and capture-end on 3 Nov (c8f9b4c9): both were written there that day (a
        // session-end at 11:18:47 -07:00, read 3 Nov) - so both halves of the count are checked against brain.Event
        // (review row 285: `ran >= 0` could not fail)
        var (ran, started) = EnrollCheck.SessionCounts("Operations", 7);
        Assert.True(started > 0, $"Operations: {started} session-start in 7 days");
        Assert.True(ran > 0, $"Operations: {ran} session(s) with a session-end or compact in 7 days");
        var (ran0, started0) = EnrollCheck.SessionCounts("no-such-module-" + Guid.NewGuid().ToString("N")[..6], 7);
        Assert.Equal((0, 0), (ran0, started0));
    }

    // ---- the verb -----------------------------------------------------------------------------------------------------
    [Fact]
    public void HookModePrintsOneLineAndExitsZeroOnAFailingRepo()
    {
        // a scratch git repo named like a KOR repo, with no settings and no hooks: every check fails
        var parent = Path.Combine(Path.GetTempPath(), "kor-enroll-verb-" + Guid.NewGuid().ToString("N")[..8]);
        var dir = Path.Combine(parent, "NetworkOps");
        Directory.CreateDirectory(dir);
        try
        {
            Assert.NotNull(Git.Run(dir, "init", "-q"));
            var output = new StringWriter(); var error = new StringWriter();
            var log = Path.Combine(parent, "hook.log");
            Assert.Equal(0, Program.Run(new[] { "enroll-check", "--hook", "--dir", dir }, () => null, output, error, log));
            var lines = output.ToString().ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
            Assert.Single(lines);
            Assert.StartsWith("kor enroll-check: FAIL - NetworkOps: no .claude/settings.json", lines[0]);
            Assert.Contains("no .git/hooks/post-commit", lines[0]);
            // plain mode: exit 1 FROM A FINDING - Program.Run also returns 1 on a caught exception, so the verdict line is
            // read and the error writer must stay empty (review row 288)
            output = new StringWriter();
            Assert.Equal(1, Program.Run(new[] { "enroll-check", "--dir", dir }, () => null, output, error, log));
            Assert.StartsWith("kor enroll-check: FAIL - NetworkOps: no .claude/settings.json", output.ToString());
            Assert.Equal("", error.ToString());
        }
        finally { try { Directory.Delete(parent, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
