using System.Text.Json;
using System.Text.Json.Nodes;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enroll;
using Kor.Operations.Framework.Gates;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// kor pretool, the one PreToolUse entry (Framework lanes/2026-12-27/BRIEF-ONE-PROCESS.md). COVERS: the line's groups and its
/// refusals; Claude Code's matcher rule (exact lists, "*", unanchored regex); the merge (deny over ask over allow with every deny's
/// reason, every additionalContext joined, the one updatedInput, plain text not merged); a check that throws or overruns its own
/// limit leaves the others deciding, through the stub runner AND through kor's dispatcher with real verbs; enroll-check and kor
/// gates read the one entry as the checks it runs, on every enrolled repo's live settings that is on this machine; the rewrite keeps
/// the rest of a settings file.
/// DOES NOT COVER: that six real checks give the same answers in one process as alone (kor pretool --replay does that, on real
/// calls), or the timing. SAME-CLASS MISS: a race between two real checks that no test input here triggers.
/// </summary>
public class PreToolEntryTests
{
    private static PreToolEntry.Check C(string verb, string when, int within = 10, params string[] args) => new(verb, args, when, within);

    [Fact]
    public void ALineParsesIntoItsGroupsInOrder()
    {
        var checks = PreToolEntry.Parse(EnrollCheck.SplitArgs(
            "--check enforce --module \"KOR Website\" --when \"Bash|Write\" --within 15 --check start-docs --doc \"docs/HANDOVER.md#IAN'S PLAN\" --doc x.md --when \"*\" --within 10 --hook"));
        Assert.Equal(new[] { "enforce", "start-docs" }, checks.Select(c => c.Verb));
        Assert.Equal(new[] { "--module", "KOR Website" }, checks[0].Args);
        Assert.Equal("Bash|Write", checks[0].When);
        Assert.Equal(15, checks[0].WithinSeconds);
        Assert.Equal(new[] { "start-docs", "--doc", "docs/HANDOVER.md#IAN'S PLAN", "--doc", "x.md", "--hook" }, checks[1].HookArgs);
    }

    [Theory]
    [InlineData("--check enforce --within 15", "no --when")]
    [InlineData("--check enforce --when Bash", "no --within")]
    [InlineData("--check enforce --when Bash --within 0", "--within takes")]
    [InlineData("--check capture-tool --when Bash --within 5", "not one of")]
    [InlineData("--module X --check enforce --when Bash --within 5", "before the first --check")]
    [InlineData("--hook", "at least one --check")]
    public void ABrokenLineIsRefusedNamingWhy(string line, string why) =>
        Assert.Contains(why, Assert.Throws<ArgumentException>(() => PreToolEntry.Parse(EnrollCheck.SplitArgs(line))).Message);

    [Theory]
    [InlineData("*", "Anything", true)]
    [InlineData("", "Anything", true)]
    [InlineData("Bash|PowerShell|Write", "Write", true)]
    [InlineData("Bash|PowerShell|Write", "TodoWrite", false)]   // an exact list, not a regex
    [InlineData("Bash|PowerShell", "BashX", false)]
    [InlineData("Bash, Read", "Read", true)]
    [InlineData("Bash|PowerShell|WebFetch|mcp__.*", "mcp__networkops__networkops_run", true)]
    [InlineData("Bash|PowerShell|WebFetch|mcp__.*", "WebFetch", true)]
    [InlineData("Bash|PowerShell|WebFetch|mcp__.*", "Read", false)]
    [InlineData("Edit.*", "NotebookEdit", true)]                 // a regex is unanchored (the docs' own example)
    public void MatchersFireAsClaudeCodeFiresThem(string matcher, string tool, bool fires) =>
        Assert.Equal(fires, PreToolEntry.Fires(matcher, tool));

    private static string Deny(string why) => JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "deny", permissionDecisionReason = why } });
    private static string Context(string text) => JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", additionalContext = text } });

    [Fact]
    public void DenyWinsWithEveryReasonAndEveryContextIsKept()
    {
        var merged = PreToolEntry.Merge(new[] { Context("warn one"), "", Deny("first refusal"), Context("warn two"), Deny("second refusal"),
            JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "allow" } }) })!;
        var h = JsonNode.Parse(merged)!["hookSpecificOutput"]!;
        Assert.Equal("PreToolUse", h["hookEventName"]!.GetValue<string>());
        Assert.Equal("deny", h["permissionDecision"]!.GetValue<string>());
        Assert.Equal("first refusal\n\nsecond refusal", h["permissionDecisionReason"]!.GetValue<string>());
        Assert.Equal("warn one\n\nwarn two", h["additionalContext"]!.GetValue<string>());
    }

    [Fact]
    public void AskBeatsAllowAndTheOneUpdatedInputIsKept()
    {
        var fill = JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", updatedInput = new { command = "ls", description = "List" } } });
        var ask = JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "ask", permissionDecisionReason = "sure?" } });
        var allow = JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PreToolUse", permissionDecision = "allow" } });
        var h = JsonNode.Parse(PreToolEntry.Merge(new[] { allow, fill, ask })!)!["hookSpecificOutput"]!;
        Assert.Equal("ask", h["permissionDecision"]!.GetValue<string>());
        Assert.Equal("sure?", h["permissionDecisionReason"]!.GetValue<string>());
        Assert.Equal("{\"command\":\"ls\",\"description\":\"List\"}", h["updatedInput"]!.ToJsonString());
    }

    [Fact]
    public void NothingSaidIsNothingAndPlainTextIsNotMerged()
    {
        Assert.Null(PreToolEntry.Merge(new[] { "", "  \n" }));
        var notes = new List<string>();
        Assert.Null(PreToolEntry.Merge(new[] { "kor: unknown verb 'x'" }, notes));
        Assert.Equal(new[] { "kor: unknown verb 'x'" }, notes);
        var single = Deny("only one");
        Assert.Equal(JsonNode.Parse(single)!.ToJsonString(), JsonNode.Parse(PreToolEntry.Merge(new[] { single })!)!.ToJsonString());
    }

    [Fact]
    public void AFaultOrAnOverrunInOneCheckLeavesTheOthersDeciding()
    {
        var checks = new[] { C("enforce", "Bash", 1), C("stall", "*", 10), C("context", "*", 10), C("recall", "Read", 10) };
        var results = PreToolEntry.RunAll(checks, "Bash", c => c.Verb switch
        {
            "enforce" => Hang(),
            "stall" => throw new InvalidOperationException("boom"),
            _ => (Deny("context refuses"), ""),
        });
        Assert.Equal(new[] { "enforce", "stall", "context" }, results.Select(r => r.Check.Verb));   // recall's matcher does not fire
        Assert.True(results[0].TimedOut);
        Assert.Contains("boom", results[1].Error);
        Assert.Contains("context refuses", PreToolEntry.Merge(results.Where(r => !r.TimedOut).Select(r => r.Output))!);
        Assert.True(results[0].Ms < 5000, "the entry waited for the check over its limit");

        static (string, string) Hang() { Thread.Sleep(8000); return (Deny("too late"), ""); }
    }

    [Fact]
    public void ChecksRunAtOnceNotOneAfterAnother()
    {
        var checks = Enumerable.Range(0, 4).Select(i => C(PreToolEntry.Verbs[i], "*", 10)).ToArray();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        PreToolEntry.RunAll(checks, "Read", _ => { Thread.Sleep(600); return ("", ""); });
        Assert.True(clock.ElapsedMilliseconds < 1800, $"four 600 ms checks took {clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void ThroughTheDispatcherABrokenCheckLeavesARealRefusalStanding()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pretool-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var transcript = Path.Combine(dir, "t.jsonl");
            File.WriteAllText(transcript, "{\"type\":\"user\",\"sessionId\":\"pretool-test\",\"message\":{\"content\":\"hi\"}}\n");
            var input = JsonSerializer.Serialize(new { session_id = "pretool-test", transcript_path = transcript, cwd = dir, hook_event_name = "PreToolUse",
                                                       tool_name = "Bash", tool_input = new { command = "git status" } });
            var checks = PreToolEntry.Parse(EnrollCheck.SplitArgs(
                $"--check context --ceiling not-a-number --when \"*\" --within 10 --check start-docs --doc missing.md --cache-dir \"{dir}\" --when \"*\" --within 10"));
            var log = Path.Combine(dir, "hook-errors.log");
            var results = Program.PreToolRun(checks, input, log, _ => (null, BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board)), waitOut: true);
            Assert.Equal("", results[0].Output);                                   // context threw: logged, said nothing
            Assert.Contains("context", File.ReadAllText(log));
            var merged = JsonNode.Parse(PreToolEntry.Merge(results.Select(r => r.Output))!)!["hookSpecificOutput"]!;
            Assert.Equal("deny", merged["permissionDecision"]!.GetValue<string>());   // start-docs still refuses
            Assert.Contains("missing.md (NOT FOUND", merged["permissionDecisionReason"]!.GetValue<string>());
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Theory]
    [InlineData("1 min", "2 min", true)]
    [InlineData("1 h 59 min", "2 h 0 min", true)]
    [InlineData("59 min", "1 h 0 min", false)]   // the unit is not masked
    public void TheReplayMasksOnlyTheAgeNumberOfTheSpendLine(string a, string b, bool same)
    {
        string Line(string age, string pct = "88", string stored = "14:28") =>
            $"[kor spend] this PC since Mon 21 Dec 12:00: 6,315M raw tokens; REAL: {pct}% of the weekly limit, {age} old as stored, from Claude Code's status line; an idle session's can be older (stored 27 Dec {stored}).";
        Assert.Equal(same, Program.MaskSpendAge(Line(a)) == Program.MaskSpendAge(Line(b)));
        Assert.NotEqual(Program.MaskSpendAge(Line(a)), Program.MaskSpendAge(Line(a, pct: "89")));
        Assert.NotEqual(Program.MaskSpendAge(Line(a)), Program.MaskSpendAge(Line(a, stored: "14:33")));
        const string other = "a file 3 min old as stored, from Claude Code";
        Assert.Equal(other, Program.MaskSpendAge(other));
    }

    [Fact]
    public void AnUnreadableLineSaysNoCheckRanInsteadOfStayingSilent()
    {
        var o = new StringWriter();
        Assert.Equal(0, Program.Run(new[] { "pretool", "--check", "enforce", "--hook" }, () => "{}", o, new StringWriter(),
                                    Path.Combine(Path.GetTempPath(), "kor-test-hook-errors.log")));
        Assert.Contains("kor pretool: COULD NOT RUN", o.ToString());
        Assert.Contains("NO per-call kor check", o.ToString());
    }

    /// <summary>Every enrolled repo's live settings that is on this machine, as it stands and as the one entry.</summary>
    public static IEnumerable<object[]> LiveSettings() =>
        EnrollCheck.Repos.Select(r => Path.Combine(@"C:\VIsual Studio Projects", r.Folder, ".claude", "settings.json"))
            .Where(File.Exists).Select(p => new object[] { p });

    [Theory]
    [MemberData(nameof(LiveSettings))]
    public void EnrollCheckAndGatesReadTheOneEntryAsTheChecksItRuns(string path)
    {
        var text = File.ReadAllText(path);
        var module = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(path)))!;
        var one = PreToolEntry.Rewrite(text, out var line);
        if (one is null) return;   // already the one entry: nothing to compare against
        Assert.Contains(" pretool --check ", line);
        Assert.Equal(EnrollCheck.SettingsFindings(text, module), EnrollCheck.SettingsFindings(one, module));
        string Key(HookLine h) => $"{h.Event} {h.Matcher ?? "*"} {GateCatalog.CarrierOf(h.Command, null).Key}";
        var before = GateCatalog.SettingsHooks(module, text).Where(h => h.Event == "PreToolUse").Select(Key).OrderBy(k => k).ToList();
        var after = GateCatalog.SettingsHooks(module, one).Where(h => h.Event == "PreToolUse").Select(Key).OrderBy(k => k).ToList();
        Assert.Equal(before, after);
        // the rest of the file is kept: every other event's hooks, byte for byte as JSON
        var a = JsonNode.Parse(text)!; var b = JsonNode.Parse(one)!;
        foreach (var ev in a["hooks"]!.AsObject().Select(p => p.Key).Where(k => k != "PreToolUse"))
            Assert.Equal(a["hooks"]![ev]!.ToJsonString(), b["hooks"]![ev]!.ToJsonString());
        Assert.Equal(a.AsObject().Select(p => p.Key), b.AsObject().Select(p => p.Key));
        // and back: Split gives the same separate calls - verb, matcher, arguments, time limit - in the same order
        string Call(EnrollCheck.KorCall c) => $"{c.Event}|{c.Matcher ?? "*"}|{c.Verb}|{string.Join(" ", c.Args)}|{c.Timeout ?? EnrollCheck.DefaultHookTimeout}";
        Assert.Equal(EnrollCheck.KorCalls(text).Calls.Select(Call), EnrollCheck.KorCalls(PreToolEntry.Split(one)).Calls.Select(Call));
        Assert.Equal(text, PreToolEntry.Split(text));   // no one entry: untouched
    }

    [Fact]
    public void DroppingOneGroupFromTheOneEntryIsAnEnrollFindingNamingIt()
    {
        var path = Path.Combine(@"C:\VIsual Studio Projects", "Framework", ".claude", "settings.json");
        if (!File.Exists(path)) return;
        var one = PreToolEntry.Rewrite(File.ReadAllText(path), out var line);
        if (one is null) one = File.ReadAllText(path);
        var root = JsonNode.Parse(one)!;
        var entry = root["hooks"]!["PreToolUse"]!.AsArray().SelectMany(g => g!["hooks"]!.AsArray()).First(h => h!["command"]!.GetValue<string>().Contains(" pretool "))!;
        var cmd = entry["command"]!.GetValue<string>();
        var cut = System.Text.RegularExpressions.Regex.Replace(cmd, @" --check stall .*? --within \d+", "");
        Assert.NotEqual(cmd, cut);
        entry["command"] = cut;
        Assert.Contains(EnrollCheck.SettingsFindings(root.ToJsonString(), "Framework"), f => f.Contains("kor stall"));
    }
}
