using System.Text.Json.Nodes;
using Kor.Operations.Framework.Enroll;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// The one settings list (<see cref="HookList"/>, BRIEF-ONE-SETTINGS item 2). COVERS: the live file of every enrolled repo on this PC is
/// what the list makes, but for the start-docs KOR.Drafter owes and the plan-review five repos get; a file made from nothing is it too; each kind of difference the
/// summary says is compared is a finding that names the line, and the rewrite puts it right and leaves every other line as it was;
/// Operations' file of before 27 Dec (its cut `repeat` line) fails by name. DOES NOT COVER: that Claude Code runs the lines; what the
/// summary says is not compared. SAME-CLASS MISS: a fault in the list itself that the live files share.
/// </summary>
public class HookListTests
{
    public static IEnumerable<object[]> Listed() => HookList.Repos.Select(r => new object[] { r.Module });
    private static readonly string[] GetPlanReview = { "KOR.RevitTools", "NetworkOps", "KOR Inspections Bookings", "KOR Website", "StandardDetails" };
    public static IEnumerable<object[]> TheFive() => GetPlanReview.Select(m => new object[] { m });

    private static string Live(string module) => Path.Combine(@"C:\VIsual Studio Projects", module, ".claude", "settings.json");
    private static string Made(string module) => HookList.Rewrite("{}", module, out _)!;
    private static string Before27Dec() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "operations-settings-cb0e6eb6d.json"));

    /// <summary>What a file says beside kor: each hook that is not kor's with its event and matcher, and every key outside hooks.</summary>
    private static List<string> NotKors(string settings)
    {
        var root = JsonNode.Parse(settings)!.AsObject();
        var other = root.Where(p => p.Key != "hooks").Select(p => p.Key + p.Value?.ToJsonString()).ToList();
        foreach (var (ev, groups) in root["hooks"]!.AsObject())
            foreach (var g in groups!.AsArray())
                other.AddRange(g!["hooks"]!.AsArray().Where(h => !h!["command"]!.GetValue<string>().Contains("kor.exe")).Select(h => $"{ev} {g["matcher"]} {h!.ToJsonString()}"));
        return other;
    }

    /// <summary>Every rule's refusal waits for the already-said readers, so a Stop line that cuts the recall check off sooner loses them all.</summary>
    [Theory]
    [MemberData(nameof(Listed))]
    public void TheStopLineOutlastsTheAlreadySaidReaders(string module)
    {
        var stop = EnrollCheck.KorCalls(Made(module)).Calls.Single(c => c.Event == "Stop" && c.Verb == "recall");
        Assert.Equal(30, stop.Timeout);
        Assert.True(stop.Timeout >= Recall.PushBack.SaidDeadline.TotalSeconds + 5);
        Assert.Equal(35, stop.Wire!.EntryTimeout);
    }

    [Fact]
    public void TheListAndTheEnrolledReposAreTheSame() =>
        Assert.Equal(EnrollCheck.Repos.Select(r => r.Module).Order(), HookList.Repos.Select(r => r.Module).Order());

    [Theory]
    [MemberData(nameof(Listed))]
    public void TheLiveFileIsWhatTheListMakes(string module)
    {
        if (!File.Exists(Live(module))) return;   // no checkout of it on this PC
        var live = File.ReadAllText(Live(module));
        var findings = EnrollCheck.SettingsFindings(live, module);
        if (module == "KOR.Drafter") Assert.Contains("kor start-docs", Assert.Single(findings));
        // the five that get plan-review (a change of 27 Dec): a difference until the rewrite is run there, and only that one
        else if (GetPlanReview.Contains(module) && findings.Count > 0)
        {
            Assert.All(findings, f => Assert.True(f.StartsWith("missing PreToolUse") && f.Contains("kor plan-review") || f.StartsWith("PreToolUse kor enforce has the matcher") || f.StartsWith("PreToolUse kor pretool has a time limit of 20 s, the list 25 s"), f));
            Assert.Contains(findings, f => f.StartsWith("missing PreToolUse") && f.Contains("kor plan-review"));
            Assert.Empty(EnrollCheck.SettingsFindings(HookList.Rewrite(live, module, out _), module));
            return;
        }
        else Assert.Empty(findings);
        // the rewrite of a file that is right changes the crash notice at most
        var again = HookList.Rewrite(live, module, out _);
        if (again is null) return;
        Assert.Equal(NotKors(live), NotKors(again));
        Assert.Empty(HookList.Notes(EnrollCheck.KorCalls(again).Calls));
        static string Bare(string s) => System.Text.RegularExpressions.Regex.Replace(JsonNode.Parse(s)!.ToJsonString(), @" \|\| echo [^}]*\}+", "");
        Assert.Equal(Bare(live), Bare(again));
    }

    [Theory]
    [MemberData(nameof(Listed))]
    public void AFileMadeFromNothingPassesEveryRuleAndIsNotMadeAgain(string module)
    {
        var made = Made(module);
        var findings = EnrollCheck.SettingsFindings(made, module);
        Assert.Equal(HookList.RepoOf(module)!.Owed.Length, findings.Count);
        Assert.Empty(HookList.Notes(EnrollCheck.KorCalls(made).Calls));
        Assert.Null(HookList.Rewrite(made, module, out _));
        // three entries, one process each, and the notice names this repo's own checks
        Assert.Equal(3, EnrollCheck.KorCalls(made).Calls.Where(c => c.Entry is not null).Select(c => c.Entry).Distinct().Count());
        Assert.Contains("stall, plan-review, context", made);
    }

    [Fact]
    public void OperationsFileOfBefore27DecFailsByNameAndIsPutRight()
    {
        var old = Before27Dec();
        var findings = EnrollCheck.SettingsFindings(old, "Operations");
        Assert.Contains(findings, f => f.StartsWith("extra PreToolUse kor repeat", StringComparison.Ordinal));
        Assert.Contains(findings, f => f.StartsWith("PreToolUse has 7 separate kor line(s)", StringComparison.Ordinal));
        var now = HookList.Rewrite(old, "Operations", out var changed)!;
        Assert.Contains("taken out: ", changed);
        Assert.Contains("kor repeat", changed);
        Assert.Empty(EnrollCheck.SettingsFindings(now, "Operations"));
        Assert.Equal(NotKors(old), NotKors(now));
    }

    private static JsonObject HookOf(JsonNode root, string ev, string part) =>
        root["hooks"]![ev]!.AsArray().SelectMany(g => g!["hooks"]!.AsArray()).First(h => h!["command"]!.GetValue<string>().Contains(part))!.AsObject();

    private static void Say(JsonObject hook, string from, string to)
    {
        var was = hook["command"]!.GetValue<string>();
        Assert.Contains(from, was);
        hook["command"] = was.Replace(from, to);
    }

    [Theory]
    [InlineData("an extra verb", "extra FileChanged kor repeat")]
    [InlineData("an extra event", "extra Notification kor ping")]
    [InlineData("an extra board page", "extra SessionStart kor start --part board --page 1")]
    [InlineData("a second identical line", "extra SessionEnd kor capture-end")]
    [InlineData("a page's time limit", "SessionStart kor start --part memory --page 2 has a time limit of 5 s, the list 30 s")]
    [InlineData("another owner", "SessionStart kor start --part board --page 2 has the arguments")]
    [InlineData("a wider matcher", "PostToolUse kor capture-tool --only sample has the matcher Grep|Glob, the list Grep")]
    [InlineData("another kor", "SessionEnd kor capture-end runs C:/other/kor.exe")]
    [InlineData("the enforce matcher", "PreToolUse kor enforce has the matcher Bash|PowerShell|Write|Edit|MultiEdit|NotebookEdit|SendMessage")]
    [InlineData("another doc", "PreToolUse kor start-docs has the arguments")]
    [InlineData("the entry's own limit", "Stop kor pretool has a time limit of 90 s, the list 35 s")]
    [InlineData("the entry's order", "UserPromptSubmit kor pretool runs recall, context, the list's order is context, recall")]
    [InlineData("a line of its own beside the entry", "Stop kor context is a separate line beside the one entry")]
    [InlineData("a second entry", "Stop has 2 one-entry lines")]
    [InlineData("the event dropped", "missing PostCompact kor capture-compact")]
    [InlineData("a page dropped", "missing SessionStart kor start --part memory --page 4")]
    public void EveryKindOfDifferenceIsNamedAndPutRight(string way, string named)
    {
        const string module = "Operations";
        var root = JsonNode.Parse(Made(module))!;
        // two lines that are not kor's, one in a group with a kor line, one whose path only looks like kor with an argument
        root["hooks"]!["SessionStart"]![0]!["hooks"]!.AsArray().Insert(1, new JsonObject { ["type"] = "command", ["command"] = "python -I \"C:/VIsual Studio Projects/KOR Website/tools/x.py\" check", ["timeout"] = 7 });
        root["hooks"]!["SessionEnd"]!.AsArray().Add(JsonNode.Parse("{\"matcher\":\"clear\",\"hooks\":[{\"type\":\"command\",\"command\":\"netops.exe bye\",\"async\":true}]}"));
        Assert.Empty(EnrollCheck.SettingsFindings(root.ToJsonString(), module));
        JsonObject Line(string args) => new() { ["type"] = "command", ["command"] = $"{HookList.Program} {args} --hook", ["timeout"] = 10 };
        void Add(string ev, JsonObject hook)
        {
            if (root["hooks"]![ev] is null) root["hooks"]![ev] = new JsonArray();
            root["hooks"]![ev]!.AsArray().Add(new JsonObject { ["hooks"] = new JsonArray(hook) });
        }
        switch (way)
        {
            case "an extra verb": Add("FileChanged", Line("repeat")); break;
            case "an extra event": Add("Notification", Line("ping")); break;
            case "an extra board page": Add("SessionStart", Line("start --module Operations --part board --owner Framework --page 1 --pages 3")); break;
            case "a second identical line": Add("SessionEnd", Line("capture-end")); break;
            case "a page's time limit": HookOf(root, "SessionStart", "--index --page 2")["timeout"] = 5; break;
            case "another owner": Say(HookOf(root, "SessionStart", "--part board --owner Operations --page 2"), "--owner Operations", "--owner Framework"); break;
            case "a wider matcher": root["hooks"]!["PostToolUse"]!.AsArray().First(g => g!["matcher"]!.GetValue<string>() == "Grep")!["matcher"] = "Grep|Glob"; break;
            case "another kor": Say(HookOf(root, "SessionEnd", "capture-end"), HookList.Program, "C:/other/kor.exe"); break;
            case "the enforce matcher": Say(HookOf(root, "PreToolUse", "pretool"), "|NotebookEdit\"", "|NotebookEdit|SendMessage\""); break;
            case "another doc": Say(HookOf(root, "PreToolUse", "pretool"), "#Five questions", "#Six questions"); break;
            case "the entry's own limit": HookOf(root, "Stop", "pretool")["timeout"] = 90; break;
            case "the entry's order": Say(HookOf(root, "UserPromptSubmit", "pretool"), "--check context --module Operations --within 10 --check recall --within 15", "--check recall --within 15 --check context --module Operations --within 10"); break;
            case "a line of its own beside the entry": Add("Stop", Line("context --module Operations")); break;
            case "a second entry": Add("Stop", Line("pretool --event Stop --check context --module Operations --within 10")); break;
            case "the event dropped": root["hooks"]!.AsObject().Remove("PostCompact"); break;
            case "a page dropped": { var h = HookOf(root, "SessionStart", "--index --page 4"); h.Parent!.AsArray().Remove(h); break; }
            default: throw new ArgumentException(way);
        }
        var text = root.ToJsonString();
        Assert.Contains(EnrollCheck.SettingsFindings(text, module), f => f.StartsWith(named, StringComparison.Ordinal));
        var right = HookList.Rewrite(text, module, out var changed)!;
        Assert.False(string.IsNullOrEmpty(changed));
        Assert.Empty(EnrollCheck.SettingsFindings(right, module));
        Assert.Equal(NotKors(text), NotKors(right));
        Assert.Null(HookList.Rewrite(right, module, out _));
    }

    [Fact]
    public void AnOldOrMissingCrashNoticeIsNamedAndNeverAFinding()
    {
        var own = PreToolEntry.Notice("PreToolUse", HookList.RepoOf("KOR.Drafter")!.Checks);
        foreach (var (instead, said) in new[] { (PreToolEntry.Notice("PreToolUse"), "not this repo's own"), ("", "missing") })
        {
            var root = JsonNode.Parse(Made("KOR.Drafter"))!;
            Say(HookOf(root, "PreToolUse", "pretool"), own, instead);
            var text = root.ToJsonString();
            Assert.Contains("kor start-docs", Assert.Single(EnrollCheck.SettingsFindings(text, "KOR.Drafter")));   // the one it owes, nothing about the notice
            Assert.Contains(said, Assert.Single(HookList.Notes(EnrollCheck.KorCalls(text).Calls)));
            Assert.Equal(JsonNode.Parse(Made("KOR.Drafter"))!.ToJsonString(), JsonNode.Parse(HookList.Rewrite(text, "KOR.Drafter", out _)!)!.ToJsonString());
        }
        Assert.DoesNotContain("start-docs", own);
    }

    [Fact]
    public void ARepoThatIsNotListedIsRefused() =>
        Assert.Contains("not on the settings list", Assert.Throws<ArgumentException>(() => HookList.Rewrite("{}", "Michael Li", out _)).Message);

    // ---- plan review in the five repos (BRIEF-MEND-EVERYWHERE item 1) --------------------------------------------------------

    private const string Brief = "Serves: a repo with no IAN'S PLAN and no job checks.\nCost: 1) 20 minutes at most (an estimate, not measured); 2) 0 runs.\n" +
        "Scope, counted: 2 items. Progress: one line per item (item, X of 2, minutes to done) in PROGRESS.md.\nFix the ETABS model of job 99999: 1) the two walls; 2) their loads.";

    /// <summary>The hook's own path (kor plan-review --hook) in a repo with none of the files its rules read elsewhere: IAN'S PLAN (the plan
    /// step judges Framework alone) and a job's check list (Rule C). An unreviewed brief gets as far as the last rule and is refused for its
    /// review only; the same brief with a GO passes. DOES NOT COVER a paid reviewer's answer, nor a session's own hook run.</summary>
    [Theory]
    [MemberData(nameof(TheFive))]
    public void InEachOfTheFiveABriefOwesItsReviewAndNothingElse(string module)
    {
        var parent = Path.Combine(Path.GetTempPath(), "plan-review-five-" + Guid.NewGuid().ToString("N"));
        var dir = Path.Combine(parent, module);
        Directory.CreateDirectory(dir);
        try
        {
            Assert.NotNull(Capture.Git.Run(dir, "init", "-q"));
            var payload = System.Text.Json.JsonSerializer.Serialize(new { hook_event_name = "PreToolUse", session_id = Guid.NewGuid().ToString(), cwd = dir, tool_name = "Agent",
                                                                         tool_input = new { subagent_type = "general-purpose", description = "zz", prompt = Brief } });
            var (o, e, log) = (new StringWriter(), new StringWriter(), Path.Combine(parent, "hook.log"));
            Assert.Equal(0, Cli.Program.Run(new[] { "plan-review", "--hook", "--no-log", "--project-dir", dir, "--cache-dir", parent }, () => payload, o, e, log));
            Assert.Contains("has not been reviewed by a fresh second reader", o.ToString());
            Assert.False(File.Exists(log), File.Exists(log) ? File.ReadAllText(log) : "");   // no rule faulted on a file that is not there
            using var doc = System.Text.Json.JsonDocument.Parse(payload);
            Assert.Null(PlanReview.PlanReviewGate.Decide(doc.RootElement, new PlanReview.PlanReviewGate.Lookups { Verdict = _ => "GO", Ledger = false }).Reason);
        }
        finally { try { Directory.Delete(parent, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    /// <summary>The plan step judges Framework's sessions alone: no other repo's folder is its root.</summary>
    [Fact]
    public void ThePlanStepIsFrameworksAlone()
    {
        foreach (var r in HookList.Repos.Where(r => Directory.Exists(Path.Combine(@"C:\VIsual Studio Projects", r.Module))))
            Assert.Equal(r.Module == "Framework", Plan.PlanStepGate.FrameworkRoot(Path.Combine(@"C:\VIsual Studio Projects", r.Module)) is not null);
    }
}
