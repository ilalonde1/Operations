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
/// ALSO: each of the six bad in nine ways leaves the other five deciding; an entry that ran no check says so; a second per-call kor line
/// beside the one entry is an enroll finding; the six real checks answer alike alone and together on three inputs.
/// STOP AND UserPromptSubmit (BRIEF-RUN-GATE item 3): the same bad-check cases on their checks; every block reason kept; the event
/// name; the real checks alike alone and together. THE CRASH NOTICE (item 2): read off, and only when harmless; through Git Bash and
/// the built kor.exe, a refusal comes out as the one JSON object, and a kor that is missing or dies says so.
/// DOES NOT COVER: that six real checks give the same answers in one process as alone (kor pretool --replay does that, on real
/// calls), or the timing; what Claude Code then does with the output. SAME-CLASS MISS: a race between two real checks that no test
/// input here triggers.
/// </summary>
[Collection(LiveDb.Name)]   // rolled-back live transactions, and KOR_RECALL_INDEX is changed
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

    /// <summary>Each of the six checks in turn is the bad one, in each way it can be bad; one other refuses, the rest warn.</summary>
    public static IEnumerable<object[]> EachCheckBadInEachWay() =>
        from verb in PreToolEntry.Verbs
        from way in new[] { "crash", "hang", "plain text", "cut JSON", "unknown decision", "decision not a word", "output not an object", "a key twice", "JSON null" }
        select new object[] { verb, way };

    [Theory]
    [MemberData(nameof(EachCheckBadInEachWay))]
    public void OneBadCheckLeavesTheOtherFiveDeciding(string bad, string way)
    {
        using var released = new ManualResetEventSlim();
        var refuses = PreToolEntry.Verbs.Last(v => v != bad);
        (string, string) Bad()
        {
            switch (way)
            {
                case "crash": throw new InvalidOperationException("boom");
                case "hang": released.Wait(TimeSpan.FromSeconds(30)); return (Deny("too late"), "");
                case "plain text": return ("something went wrong", "");
                case "cut JSON": return (Deny("cut")[..40], "");
                case "unknown decision": return ("{\"hookSpecificOutput\":{\"hookEventName\":\"PreToolUse\",\"permissionDecision\":\"block\"}}", "");
                case "decision not a word": return ("{\"hookSpecificOutput\":{\"permissionDecision\":7}}", "");
                case "output not an object": return ("{\"hookSpecificOutput\":\"deny\"}", "");
                case "a key twice": return ("{\"hookSpecificOutput\":{\"permissionDecision\":\"allow\",\"permissionDecision\":\"allow\"}}", "");
                case "JSON null": return ("null", "");
                default: throw new ArgumentException(way);
            }
        }
        try
        {
            var checks = PreToolEntry.Verbs.Select(v => C(v, "*", v == bad && way == "hang" ? 1 : 20)).ToArray();
            var results = PreToolEntry.RunAll(checks, "Bash", c => c.Verb == bad ? Bad() : c.Verb == refuses ? (Deny("refused by " + refuses), "") : (Context("warned by " + c.Verb), ""));
            var o = new StringWriter();
            Assert.Equal(0, Program.PreToolSay(results, o, new StringWriter(), hook: true, Path.Combine(Path.GetTempPath(), "kor-test-hook-errors.log")));
            var h = JsonNode.Parse(o.ToString())!["hookSpecificOutput"]!;
            Assert.Equal("deny", h["permissionDecision"]!.GetValue<string>());
            Assert.Equal("refused by " + refuses, h["permissionDecisionReason"]!.GetValue<string>());
            Assert.Equal(string.Join("\n\n", PreToolEntry.Verbs.Where(v => v != bad && v != refuses).Select(v => "warned by " + v)), h["additionalContext"]!.GetValue<string>());
        }
        finally { released.Set(); }
    }

    // ---- Stop and UserPromptSubmit (BRIEF-RUN-GATE item 3) ----------------------------------------------------------------

    private static string Block(string why) => JsonSerializer.Serialize(new { decision = "block", reason = why });
    private static string PromptContext(string text) => JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "UserPromptSubmit", additionalContext = text } });
    private static string Kor(string line) => "C:/KOR-Operations/kor/kor.exe " + line;
    private static string TestLog => Path.Combine(Path.GetTempPath(), "kor-test-hook-errors.log");

    public static IEnumerable<object[]> EachOtherEventsCheckBadInEachWay() =>
        from ev in new[] { "Stop", "UserPromptSubmit" }
        from verb in PreToolEntry.VerbsAt[ev]
        from way in new[] { "crash", "hang", "plain text", "cut JSON", "another decision", "decision not a word", "a key twice", "JSON null", "a bare notice" }
        select new object[] { ev, verb, way };

    /// <summary>One check is bad; every other one speaks, and all of them are heard: each block with its reason at Stop, each context
    /// at the prompt, under the event's own name.</summary>
    [Theory]
    [MemberData(nameof(EachOtherEventsCheckBadInEachWay))]
    public void AtStopAndAtThePromptOneBadCheckLeavesTheOthersDeciding(string ev, string bad, string way)
    {
        using var released = new ManualResetEventSlim();
        string Good(string verb) => ev == "Stop" ? Block("blocked by " + verb) : PromptContext("said by " + verb);
        (string, string) Bad()
        {
            switch (way)
            {
                case "crash": throw new InvalidOperationException("boom");
                case "hang": released.Wait(TimeSpan.FromSeconds(30)); return (Good("too late"), "");
                case "plain text": return ("something went wrong", "");
                case "cut JSON": return (Good("cut")[..30], "");
                case "another decision": return ("{\"decision\":\"approve\",\"reason\":\"let it stop\"}", "");
                case "decision not a word": return ("{\"decision\":7,\"reason\":7}", "");
                case "a key twice": return ("{\"decision\":\"block\",\"decision\":\"block\"}", "");
                case "JSON null": return ("null", "");
                case "a bare notice": return ("{\"systemMessage\":\"by the way\"}", "");
                default: throw new ArgumentException(way);
            }
        }
        try
        {
            var checks = PreToolEntry.VerbsAt[ev].Select(v => C(v, "*", v == bad && way == "hang" ? 1 : 20)).ToArray();
            var results = PreToolEntry.RunAll(checks, ev, c => c.Verb == bad ? Bad() : (Good(c.Verb), ""));
            var o = new StringWriter();
            Assert.Equal(0, Program.PreToolSay(results, o, new StringWriter(), hook: true, TestLog, ev));
            var said = JsonNode.Parse(o.ToString())!;   // one JSON object
            var others = PreToolEntry.VerbsAt[ev].Where(v => v != bad).ToList();
            if (ev == "Stop")
            {
                Assert.Equal("block", said["decision"]!.GetValue<string>());
                Assert.Equal(string.Join("\n\n", others.Select(v => "blocked by " + v)), said["reason"]!.GetValue<string>());
                Assert.Null(said["hookSpecificOutput"]);
            }
            else
            {
                Assert.Null(said["decision"]);
                Assert.Equal("UserPromptSubmit", said["hookSpecificOutput"]!["hookEventName"]!.GetValue<string>());
                var context = said["hookSpecificOutput"]!["additionalContext"]!.GetValue<string>();
                Assert.All(others, v => Assert.Contains("said by " + v, context));
                // Claude Code adds a prompt hook's plain text to the context, so it is kept, not lost
                Assert.Equal(way is "plain text", context.Contains("something went wrong", StringComparison.Ordinal));
                Assert.Equal(way is "JSON null", context.Contains("null", StringComparison.Ordinal));
            }
        }
        finally { released.Set(); }
    }

    [Fact]
    public void AtStopNobodyBlockingSaysNothingAndContinueFalseStands()
    {
        Assert.Null(PreToolEntry.Merge(new[] { "", " " }, null, "Stop"));
        var m = JsonNode.Parse(PreToolEntry.Merge(new[] { "{\"continue\":true}", Block("write it down"), "{\"continue\":false,\"stopReason\":\"enough\"}" }, null, "Stop")!)!;
        Assert.Equal("block", m["decision"]!.GetValue<string>());
        Assert.Equal("write it down", m["reason"]!.GetValue<string>());
        Assert.False(m["continue"]!.GetValue<bool>());
        Assert.Equal("enough", m["stopReason"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("--event Stop --check capture-check --within 30 --check context --module X --within 10 --check recall --push-back --within 15 --hook", "Stop", 3)]
    [InlineData("--event UserPromptSubmit --check context --module X --within 10 --check recall --within 15 --hook", "UserPromptSubmit", 2)]
    public void AnotherEventsLineParsesEachCheckWithItsOwnLimit(string line, string ev, int n)
    {
        var args = EnrollCheck.SplitArgs(line);
        Assert.Equal(ev, PreToolEntry.EventOf(args));
        var checks = PreToolEntry.Parse(args);
        Assert.Equal(n, checks.Count);
        Assert.Equal(15, checks[^1].WithinSeconds);   // the reply reader's own 11 s run inside recall's 15
        Assert.All(checks, c => Assert.Equal("*", c.When));
    }

    [Theory]
    [InlineData("--event Stop --check enforce --within 15", "not one of capture-check")]
    [InlineData("--event UserPromptSubmit --check capture-check --within 15", "not one of context")]
    [InlineData("--check capture-check --when Bash --within 15", "not one of enforce")]
    [InlineData("--event SubagentStop --check context --within 15", "--event 'SubagentStop'")]
    [InlineData("--event Stop --check context --when \"*\" --within 15", "has no matcher")]
    [InlineData("--event Stop --check context", "no --within")]
    [InlineData("--check context --when \"*\" --within 5 --event Stop", "before the first --check")]
    [InlineData("--check context --when \"*\" --within 5 --hook || exit 2", "'||'")]
    [InlineData("--check context --when \"*\" --within 5 --hook ; ls", "';'")]
    public void ALineForTheWrongEventOrWithATailIsRefused(string line, string why) =>
        Assert.Contains(why, Assert.Throws<ArgumentException>(() => PreToolEntry.Parse(EnrollCheck.SplitArgs(line))).Message);

    [Theory]
    [InlineData("Stop", "{\"hook_event_name\":\"UserPromptSubmit\",\"session_id\":\"x\"}", "for UserPromptSubmit")]
    [InlineData("Stop", "", "for no event")]
    [InlineData("UserPromptSubmit", "{\"hook_event_name\":\"Stop\"}", "for Stop")]
    public void AnInputForAnotherEventSaysNoCheckRan(string ev, string raw, string why)
    {
        var o = new StringWriter();
        Assert.Equal(0, Program.Run(new[] { "pretool", "--event", ev, "--check", "context", "--within", "5", "--hook" }, () => raw, o, new StringWriter(), TestLog));
        var said = JsonNode.Parse(o.ToString())!;
        var text = (ev == "Stop" ? said["systemMessage"] : said["hookSpecificOutput"]!["additionalContext"])!.GetValue<string>();
        Assert.Contains("COULD NOT RUN", text);
        Assert.Contains(why, text);
        Assert.Contains("ran at this " + ev, text);
        Assert.Null(said["decision"]);
    }

    /// <summary>The real checks of each event on one input, alone and then at once in this process, answer alike. COVERS a reply that
    /// ends a turn with nothing owed and one that asks to be blocked by push-back (a question of its own), and a prompt.</summary>
    [Theory]
    [InlineData("Stop", "All 12 tests pass. Nothing else is open.")]
    [InlineData("Stop", "I built a new tool for this: tools/scan.ps1, a brand new corpus walker, because no such tool exists. Should I also build a second one for the drawings, or is there no need? I have not looked for an existing one anywhere in the repository, and I propose that we write a third script as well.")]
    [InlineData("UserPromptSubmit", "please rebuild the recall index with snapshot isolation and a deadlock retry for the kor recall hook")]
    public void TheRealChecksAtStopAndPromptAnswerTheSameTogetherAsAlone(string ev, string text)
    {
        var dir = Path.Combine(Path.GetTempPath(), "pretool-" + Guid.NewGuid().ToString("N"));
        try
        {
            (List<PreToolEntry.Check> Checks, string Input, string Log, string Session) Side(string name)
            {
                var d = Path.Combine(dir, name);
                Directory.CreateDirectory(d);
                var session = name + Path.GetFileName(dir);
                var transcript = Path.Combine(d, "t.jsonl");
                File.WriteAllText(transcript, "{\"type\":\"user\",\"sessionId\":\"" + session + "\",\"message\":{\"content\":\"hi\"}}\n");
                var input = JsonSerializer.Serialize(new { session_id = session, transcript_path = transcript, cwd = dir, hook_event_name = ev, prompt = text, last_assistant_message = text });
                var checks = PreToolEntry.VerbsAt[ev].Select(v => new PreToolEntry.Check(v, (v switch
                {
                    "context" => new[] { "--module", "Framework", "--spend-root", "off" },
                    "recall" => ev == "Stop" ? new[] { "--push-back", "--no-log" } : Array.Empty<string>(),
                    _ => new[] { "--module", "Framework" },
                }).Concat(new[] { "--cache-dir", d }).ToList(), "*", 60)).ToList();
                return (checks, input, Path.Combine(d, "hook-errors.log"), session);
            }
            static (BrainDb?, BrainDb?) Dbs(PreToolEntry.Check c) => c.Verb == "recall" ? (null, null)
                : (BrainDb.OpenRolledBack(KorStandardsConnection.Login.Brain), BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board));
            string Plain(string output, string name) => output.Replace(name + Path.GetFileName(dir), "<session>")
                .Replace(JsonEncodedText.Encode(Path.Combine(dir, name)).ToString(), "<dir>").Replace(Path.Combine(dir, name), "<dir>");
            var a = Side("a-"); var b = Side("b-");
            var alone = a.Checks.Select(c => Plain(Assert.Single(Program.PreToolRun(new[] { c }, a.Input, a.Log, Dbs, waitOut: true, ev)).Output, "a-")).ToList();
            var together = Program.PreToolRun(b.Checks, b.Input, b.Log, Dbs, waitOut: true, ev);
            Assert.Equal(PreToolEntry.VerbsAt[ev], together.Select(r => r.Check.Verb));
            Assert.Equal(alone, together.Select(r => Plain(r.Output, "b-")));
            if (text.Contains("brand new", StringComparison.Ordinal)) Assert.Contains(alone, x => x.Contains("\"block\"", StringComparison.Ordinal));   // the run was real: push-back blocked
            foreach (var log in new[] { a.Log, b.Log }) Assert.False(File.Exists(log), File.Exists(log) ? File.ReadAllText(log) : "");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    // ---- the crash notice (BRIEF-RUN-GATE item 2) -------------------------------------------------------------------------

    private const string OneLine = "pretool --check enforce --module X --when \"*\" --within 15 --check stall --when \"*\" --within 15 --hook";

    [Fact]
    public void TheCrashNoticeIsReadOffAndOnlyAHarmlessOne()
    {
        foreach (var (ev, line) in new[] { ("PreToolUse", Kor(OneLine)), ("Stop", Kor("pretool --event Stop --check context --within 10 --hook")),
                                           ("UserPromptSubmit", Kor("pretool --event UserPromptSubmit --check context --within 10 --hook")) })
        {
            var with = line + PreToolEntry.Notice(ev);
            Assert.Equal(line, PreToolEntry.CutNotice(with));
            Assert.Equal(PreToolEntry.Expand(line), PreToolEntry.Expand(with, ev));
            Assert.Null(PreToolEntry.Expand(with, ev == "Stop" ? "PreToolUse" : "Stop"));   // wired on another event
            var notice = JsonNode.Parse(PreToolEntry.Notice(ev)[" || echo '".Length..^1])!;
            Assert.DoesNotContain("ecision", notice.ToJsonString());
        }
        foreach (var tail in new[]
        {
            " || exit 2", " || true", " || echo ok", " ; echo '{\"systemMessage\":\"x\"}'", " && echo '{\"systemMessage\":\"x\"}'",
            " || echo '{\"hookSpecificOutput\":{\"hookEventName\":\"PreToolUse\",\"permissionDecision\":\"allow\"}}'",
            " || echo '{\"hookSpecificOutput\":{\"hookEventName\":\"PreToolUse\",\"additionalContext\":\"x\",\"permissionDecision\":\"allow\"}}'",
            " || echo '{\"hookSpecificOutput\":{\"hookEventName\":\"Stop\",\"additionalContext\":\"x\"}}'",
            " || echo '{\"systemMessage\":\"x\",\"continue\":false}'", " || echo '{\"systemMessage\":\"x\"}' ; ls",
        })
        {
            Assert.Null(PreToolEntry.Expand(Kor(OneLine) + tail));
            var settings = JsonSerializer.Serialize(new { hooks = new { PreToolUse = new[] { new { matcher = "*", hooks = new[] { new { type = "command", command = Kor(OneLine) + tail, timeout = 20 } } } } } });
            Assert.Contains(EnrollCheck.SettingsFindings(settings, "X"), f => f.StartsWith("missing PreToolUse", StringComparison.Ordinal) && f.Contains("kor enforce"));
        }
    }

    [Fact]
    public void AOneEntryWithoutTheNoticeGetsItOnceAndNothingElseChanges()
    {
        var bare = JsonSerializer.Serialize(new { hooks = new { PreToolUse = new[] { new { matcher = "*", hooks = new[] { new { type = "command", command = Kor(OneLine), timeout = 20 } } } } } });
        var with = PreToolEntry.Rewrite(bare, out var line)!;
        Assert.Equal(Kor(OneLine) + PreToolEntry.Notice("PreToolUse"), line);
        Assert.Equal(JsonNode.Parse(bare.Replace(JsonEncodedText.Encode(Kor(OneLine)).ToString(), JsonEncodedText.Encode(line!).ToString()))!.ToJsonString(), JsonNode.Parse(with)!.ToJsonString());
        Assert.Null(PreToolEntry.Rewrite(with, out _));
        static string Calls(string s) => string.Join("\n", EnrollCheck.KorCalls(s).Calls.Select(c => $"{c.Event}|{c.Matcher}|{c.Verb}|{string.Join(" ", c.Args)}|{c.Timeout}|{c.Entry}"));
        Assert.Equal(Calls(bare), Calls(with));
    }

    /// <summary>The settings line itself, through Git Bash and the built kor.exe - what Claude Code runs. A refusal is the one JSON
    /// object on stdout and exit 0, also when another check is left hanging; a kor.exe that is missing, and a program that dies
    /// with nothing said, give the notice and no decision. The last case is why kor writes once and ends itself: a program that
    /// died AFTER its refusal would put two objects there, and Claude Code would read neither.</summary>
    [Fact]
    public void ThroughTheShellARefusalStaysARefusalAndADeadKorSaysSo()
    {
        const string bash = @"C:\Program Files\Git\bin\bash.exe";
        var kor = Path.Combine(AppContext.BaseDirectory, "kor.exe");
        Assert.True(File.Exists(bash), bash);
        Assert.True(File.Exists(kor), kor);
        var dir = Path.Combine(Path.GetTempPath(), "pretool-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var input = JsonSerializer.Serialize(new { session_id = "pretool-shell-test", cwd = dir, hook_event_name = "PreToolUse", tool_name = "Bash", tool_input = new { command = "git status" } });
            (int Exit, string Out) Shell(string command, string? stdin = null)
            {
                var psi = new System.Diagnostics.ProcessStartInfo(bash) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
                psi.ArgumentList.Add("-c"); psi.ArgumentList.Add(command);
                using var p = System.Diagnostics.Process.Start(psi)!;
                var o = p.StandardOutput.ReadToEndAsync(); _ = p.StandardError.ReadToEndAsync();
                p.StandardInput.Write(stdin ?? input); p.StandardInput.Close();
                Assert.True(p.WaitForExit(60000), "the line did not end");
                return (p.ExitCode, o.Result);
            }
            string Exe(string path) => "\"" + path.Replace('\\', '/') + "\"";
            const string refuse = " pretool --check enforce --when \"*\" --module Framework --within 15 --hook";
            // enforce's piped-build rule refuses (--no-log: no live refusal row)
            var piped = JsonSerializer.Serialize(new { session_id = "pretool-shell-test", cwd = dir, hook_event_name = "PreToolUse", tool_name = "Bash", tool_input = new { command = "dotnet build x.csproj | tail -3" } });
            var line = Exe(kor) + refuse.Replace("--when", "--no-log --only bash --when") + PreToolEntry.Notice("PreToolUse");
            Assert.Single(PreToolEntry.Expand(line, "PreToolUse")!);
            var (exit, said) = Shell(line, piped);
            Assert.Equal(0, exit);
            Assert.Equal("deny", JsonNode.Parse(said)!["hookSpecificOutput"]!["permissionDecision"]!.GetValue<string>());
            Assert.DoesNotContain("CRASHED", said);
            // nothing to say: nothing said, no notice
            Assert.Equal((0, ""), Shell(line));
            // a line kor cannot read: its own words, not the notice
            var broken = Shell(Exe(kor) + " pretool --check enforce --hook" + PreToolEntry.Notice("PreToolUse"));
            Assert.Contains("COULD NOT RUN", JsonNode.Parse(broken.Out)!["hookSpecificOutput"]!["additionalContext"]!.GetValue<string>());
            // kor is not there; a program that dies with nothing said
            foreach (var ev in PreToolEntry.VerbsAt.Keys)
                foreach (var dead in new[] { Exe(Path.Combine(dir, "kor.exe")), "sh -c 'exit 139' #" })
                {
                    var tail = PreToolEntry.Notice(ev);
                    var (e, o) = Shell(dead.EndsWith('#') ? dead[..^1] + tail : dead + refuse + tail);
                    Assert.Equal(0, e);
                    var n = JsonNode.Parse(o)!;   // one object
                    Assert.Contains("CRASHED OR DID NOT START", (ev == "Stop" ? n["systemMessage"] : n["hookSpecificOutput"]!["additionalContext"])!.GetValue<string>());
                    Assert.DoesNotContain("ecision", o);
                }
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    /// <summary>The six real checks on one input, each alone and then all at once in this process, give the same outputs: the
    /// dispatcher's own path, rolled-back databases (recall reads its index file, as live). COVERS one allowed-looking command, one
    /// refused one and one that is not Bash; a race these three never trigger is the replay's to find.</summary>
    [Theory]
    [InlineData("Bash", "{\"command\":\"git status\",\"description\":\"Show status\"}")]
    [InlineData("Bash", "{\"command\":\"python -c \\\"print(1)\\\"\",\"description\":\"Print\"}")]
    [InlineData("Write", "{\"file_path\":\"C:/nowhere/onep-note.txt\",\"content\":\"recall index rebuild deadlock snapshot\"}")]
    public void TheSixRealChecksAnswerTheSameTogetherAsAlone(string tool, string toolInput)
    {
        var dir = Path.Combine(Path.GetTempPath(), "pretool-" + Guid.NewGuid().ToString("N"));
        try
        {
            (List<PreToolEntry.Check> Checks, string Input, string Log) Side(string name)
            {
                var d = Path.Combine(dir, name);
                Directory.CreateDirectory(d);
                var transcript = Path.Combine(d, "t.jsonl");
                File.WriteAllText(transcript, "{\"type\":\"user\",\"sessionId\":\"" + name + Path.GetFileName(dir) + "\",\"message\":{\"content\":\"hi\"}}\n");
                var input = JsonSerializer.Serialize(new { session_id = name + Path.GetFileName(dir), transcript_path = transcript, cwd = dir, hook_event_name = "PreToolUse",
                                                           tool_name = tool, tool_input = JsonNode.Parse(toolInput) });
                var checks = PreToolEntry.Verbs.Select(v => new PreToolEntry.Check(v, (v switch
                {
                    "start-docs" => new[] { "--doc", "missing.md" },
                    "context" => new[] { "--module", "Framework", "--spend-root", "off" },   // the spend line reads the clock
                    "enforce" or "stall" => new[] { "--module", "Framework" },
                    _ => Array.Empty<string>(),
                }).Concat(new[] { "--cache-dir", d }).ToList(), "*", 60)).ToList();
                return (checks, input, Path.Combine(d, "hook-errors.log"));
            }
            static (BrainDb?, BrainDb?) Dbs(PreToolEntry.Check c) => c.Verb == "recall" ? (null, null)
                : (BrainDb.OpenRolledBack(KorStandardsConnection.Login.Brain), BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board));
            string Plain(string output, string name) => output.Replace(name + Path.GetFileName(dir), "<session>")
                .Replace(JsonEncodedText.Encode(Path.Combine(dir, name)).ToString(), "<dir>").Replace(Path.Combine(dir, name), "<dir>");
            var a = Side("a-"); var b = Side("b-");
            var alone = a.Checks.Select(c => Plain(Assert.Single(Program.PreToolRun(new[] { c }, a.Input, a.Log, Dbs, waitOut: true)).Output, "a-")).ToList();
            var together = Program.PreToolRun(b.Checks, b.Input, b.Log, Dbs, waitOut: true).Select(r => Plain(r.Output, "b-")).ToList();
            Assert.Equal(6, together.Count);
            Assert.Equal(alone, together);
            Assert.Contains(alone, x => x.Contains("missing.md (NOT FOUND"));   // the run was real: start-docs refused
            foreach (var log in new[] { a.Log, b.Log }) Assert.False(File.Exists(log), File.Exists(log) ? File.ReadAllText(log) : "");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    /// <summary>Review 7304's blocker: the hanging check comes FIRST and has the LONGER limit (plan-review 20 s before enforce 15 s in
    /// Operations' line). A check that answered inside its own limit counts, however long the entry then waits for another; one that
    /// came back after its own limit does not, although it is there by the time it is looked at.</summary>
    [Fact]
    public void AnAnswerInsideItsOwnLimitCountsWhenAnEarlierCheckHangsLonger()
    {
        using var released = new ManualResetEventSlim();
        try
        {
            var checks = new[] { C("plan-review", "*", 4), C("enforce", "*", 1), C("stall", "*", 1) };
            var results = PreToolEntry.RunAll(checks, "Bash", c =>
            {
                if (c.Verb == "plan-review") released.Wait(TimeSpan.FromSeconds(30));
                if (c.Verb == "stall") Thread.Sleep(2000);
                return (Deny("refused by " + c.Verb), "");
            });
            Assert.Equal(new[] { true, false, true }, results.Select(r => r.TimedOut));
            var o = new StringWriter();
            Program.PreToolSay(results, o, new StringWriter(), hook: true, Path.Combine(Path.GetTempPath(), "kor-test-hook-errors.log"));
            var h = JsonNode.Parse(o.ToString())!["hookSpecificOutput"]!;
            Assert.Equal("deny", h["permissionDecision"]!.GetValue<string>());
            Assert.Equal("refused by enforce", h["permissionDecisionReason"]!.GetValue<string>());
        }
        finally { released.Set(); }
    }

    [Fact]
    public void WhenEveryCheckRunsOverTheSessionIsToldNoCheckRan()
    {
        PreToolEntry.Result R(string verb, bool over) => new(C(verb, "*", 1), over ? "" : Context("warned"), "", over, 1000);
        string Say(params PreToolEntry.Result[] rs)
        {
            var o = new StringWriter();
            Program.PreToolSay(rs.ToList(), o, new StringWriter(), hook: true, Path.Combine(Path.GetTempPath(), "kor-test-hook-errors.log"));
            return o.ToString();
        }
        var said = JsonNode.Parse(Say(R("enforce", true), R("stall", true)))!["hookSpecificOutput"]!["additionalContext"]!.GetValue<string>();
        Assert.Contains("NO per-call kor check", said);
        Assert.Contains("enforce, stall", said);
        Assert.DoesNotContain("NO per-call kor check", Say(R("enforce", true), R("stall", false)));
        Assert.Equal("", Say());   // no check's matcher fired: nothing was owed
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"session_id\":\"x\"}")]
    public void AnInputNamingNoToolSaysNoCheckRan(string? raw)
    {
        var o = new StringWriter();
        Assert.Equal(0, Program.Run(new[] { "pretool", "--check", "stall", "--when", "*", "--within", "5", "--hook" }, () => raw, o, new StringWriter(),
                                    Path.Combine(Path.GetTempPath(), "kor-test-hook-errors.log")));
        Assert.Contains("NO per-call kor check", JsonNode.Parse(o.ToString())!["hookSpecificOutput"]!["additionalContext"]!.GetValue<string>());
    }

    /// <summary>The replay's --docs-read and --allowed on a repo of its own that wires start-docs alone: without the marker each
    /// call is refused, with it each is allowed, and --allowed N stops at N. The marker is under the replay's cache dir only.</summary>
    [Fact]
    public void TheReplaysDocsReadMarkerAndAllowedCountDoWhatTheySay()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pretool-" + Guid.NewGuid().ToString("N"));
        var repo = Path.Combine(dir, "repos", "Fake");
        Directory.CreateDirectory(Path.Combine(repo, ".claude"));
        try
        {
            File.WriteAllText(Path.Combine(repo, ".claude", "settings.json"), JsonSerializer.Serialize(new { hooks = new { PreToolUse = new[] {
                new { matcher = "*", hooks = new[] { new { type = "command", command = "C:/KOR-Operations/kor/kor.exe start-docs --doc unread.md --hook", timeout = 10 } } } } } }));
            File.WriteAllText(Path.Combine(repo, "unread.md"), "one line\n");
            var transcript = Path.Combine(dir, "t.jsonl");
            File.WriteAllLines(transcript, Enumerable.Range(1, 3).Select(i => JsonSerializer.Serialize(new { type = "assistant", sessionId = "pretool-replay-test", cwd = repo,
                timestamp = $"2026-12-27T10:00:0{i}Z", message = new { content = new[] { new { type = "tool_use", id = "toolu_" + i, name = "Bash", input = new { command = "ls" } } } } })));
            (string Said, string Cache) Replay(string name, params string[] more)
            {
                var cache = Path.Combine(dir, name);
                var o = new StringWriter(); var e = new StringWriter();
                Assert.True(0 == Program.Run(new[] { "pretool", "--replay", transcript, "--cache-dir", cache, "--repos-root", Path.Combine(dir, "repos") }.Concat(more).ToArray(), o, e), o + e.ToString());
                return (o.ToString(), cache);
            }
            Assert.Contains("3 of 3 identical, 0 differ; check outputs identical 3 of 3; 3 deny", Replay("plain").Said);
            var read = Replay("read", "--docs-read");
            Assert.Contains("3 of 3 identical, 0 differ; check outputs identical 3 of 3; 0 deny", read.Said);
            var markers = Directory.GetFiles(read.Cache, "*.open", SearchOption.AllDirectories);
            Assert.Equal(3, markers.Length);   // sides a, b and the spare
            Assert.All(markers, m => Assert.StartsWith("onep-", Path.GetFileName(m)));
            Assert.Contains("2 of 2 identical", Replay("two", "--docs-read", "--allowed", "2").Said);
            Assert.Contains("3 of 3 identical", Replay("denied", "--allowed", "2").Said);   // a refused call is not an allowed one
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void BesideTheOneEntryASecondPerCallLineIsAFindingByName()
    {
        const string Kor = "C:/KOR-Operations/kor/kor.exe ";
        string Settings(params string[] commands) => JsonSerializer.Serialize(new { hooks = new { PreToolUse = commands.Select(c =>
            new { matcher = "*", hooks = new[] { new { type = "command", command = c, timeout = 10 } } }) } });
        List<string> New(params string[] commands) => EnrollCheck.SettingsFindings(Settings(commands), "Framework").Where(f => f.Contains("one entry") || f.Contains("one-entry")).ToList();
        const string One = Kor + "pretool --check enforce --when \"*\" --within 10 --check stall --when \"*\" --within 10 --hook";
        Assert.Empty(New(One));
        Assert.Empty(New(Kor + "enforce --hook", Kor + "stall --hook", Kor + "recall --hook"));   // not yet switched: as before
        Assert.Empty(New(One, "python -I tools/kor_handover.py"));                               // not a kor line
        Assert.Contains("PreToolUse kor recall is a separate line", Assert.Single(New(One, Kor + "recall --hook")));
        Assert.Contains("PreToolUse kor stall is a separate line", Assert.Single(New(Kor + "stall --hook", One)));   // before it, and a check it already runs
        Assert.Contains("PreToolUse kor repeat is a separate line", Assert.Single(New(One, Kor + "repeat --hook")));  // a verb that is none of the six
        Assert.Contains("2 one-entry lines", Assert.Single(New(One, One)));
        // the same at Stop, and an entry wired on an event that is not its own carries nothing there
        string At(string ev, params string[] commands) => Settings(commands).Replace("\"PreToolUse\"", "\"" + ev + "\"");
        const string Stop = Kor + "pretool --event Stop --check capture-check --within 30 --check context --within 10 --hook";
        Assert.Contains(EnrollCheck.SettingsFindings(At("Stop", Stop, Kor + "recall --push-back --hook"), "Framework"), f => f.StartsWith("Stop kor recall is a separate line"));
        Assert.DoesNotContain(EnrollCheck.SettingsFindings(At("Stop", Stop), "Framework"), f => f.StartsWith("missing Stop kor capture-check"));
        Assert.Contains(EnrollCheck.SettingsFindings(At("Stop", One), "Framework"), f => f.StartsWith("missing Stop kor capture-check"));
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
        var live = File.ReadAllText(path);
        var module = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(path)))!;
        var text = PreToolEntry.Split(live);   // an event already switched: its separate form is what the entry is compared against
        var one = PreToolEntry.Rewrite(text, out var line)!;
        // the live file as it stands today, some events switched and some not, ends at the same calls
        static IEnumerable<string> Sorted(string s) => EnrollCheck.KorCalls(s).Calls.Select(c => $"{c.Event} {c.Matcher ?? "*"} {c.Verb} {string.Join(" ", c.Args.Order())} {c.Timeout} {c.Entry is not null}").Order();
        Assert.Equal(Sorted(one), Sorted(PreToolEntry.Rewrite(live, out _) ?? live));
        Assert.Contains(" pretool --check ", line);
        Assert.Contains(" pretool --event Stop --check capture-check ", line);
        Assert.Contains(" pretool --event UserPromptSubmit --check ", line);
        Assert.Equal(3, PreToolEntry.VerbsAt.Keys.Count(ev => line!.Contains(PreToolEntry.Notice(ev), StringComparison.Ordinal)));
        Assert.Equal(PreToolEntry.VerbsAt.Keys.Order(), EnrollCheck.KorCalls(one).Calls.Where(c => c.Entry is not null).Select(c => c.Event).Distinct().Order());
        // a kor line that is none of the entry's checks stays its own line, and beside the one entry it is a finding
        var left = EnrollCheck.KorCalls(one).Calls.Where(c => PreToolEntry.VerbsAt.ContainsKey(c.Event) && c.Entry is null).Select(c => $"{c.Event} kor {c.Verb} is a separate line").ToList();
        var found = EnrollCheck.SettingsFindings(one, module);
        Assert.Equal(EnrollCheck.SettingsFindings(text, module), found.Where(f => !left.Any(f.StartsWith)));
        Assert.All(left, l => Assert.Contains(found, f => f.StartsWith(l)));
        string Key(HookLine h) => $"{h.Event} {h.Matcher ?? "*"} {GateCatalog.CarrierOf(h.Command, null).Key}";
        var before = GateCatalog.SettingsHooks(module, text).Where(h => PreToolEntry.VerbsAt.ContainsKey(h.Event)).Select(Key).OrderBy(k => k).ToList();
        var after = GateCatalog.SettingsHooks(module, one).Where(h => PreToolEntry.VerbsAt.ContainsKey(h.Event)).Select(Key).OrderBy(k => k).ToList();
        Assert.Equal(before, after);
        // the rest of the file is kept: every other event's hooks, byte for byte as JSON
        var a = JsonNode.Parse(text)!; var b = JsonNode.Parse(one)!;
        foreach (var ev in a["hooks"]!.AsObject().Select(p => p.Key).Where(k => !PreToolEntry.VerbsAt.ContainsKey(k)))
            Assert.Equal(a["hooks"]![ev]!.ToJsonString(), b["hooks"]![ev]!.ToJsonString());
        Assert.Equal(a.AsObject().Select(p => p.Key), b.AsObject().Select(p => p.Key));
        // and back: Split gives the same separate calls - verb, matcher, arguments, time limit - in the same order
        string Call(EnrollCheck.KorCall c) => $"{c.Event}|{c.Matcher ?? "*"}|{c.Verb}|{string.Join(" ", c.Args.Where(a => a != "--hook"))}|{c.Has("--hook")}|{c.Timeout ?? EnrollCheck.DefaultHookTimeout}";   // --hook is a flag: its place says nothing
        Assert.Equal(EnrollCheck.KorCalls(text).Calls.Select(Call), EnrollCheck.KorCalls(PreToolEntry.Split(one)).Calls.Select(Call));
        Assert.Equal(text, PreToolEntry.Split(text));   // no one entry: untouched
    }

    [Fact]
    public void DroppingOneGroupFromTheOneEntryIsAnEnrollFindingNamingIt()
    {
        var path = Path.Combine(@"C:\VIsual Studio Projects", "Framework", ".claude", "settings.json");
        // with no Framework checkout beside this one, a line of its own: the test never passes without checking
        var text = File.Exists(path) ? File.ReadAllText(path) : "{\"hooks\":{\"PreToolUse\":[{\"matcher\":\"*\",\"hooks\":[{\"type\":\"command\",\"command\":\"C:/KOR-Operations/kor/kor.exe pretool --check enforce --when \\\"*\\\" --within 15 --check stall --when \\\"*\\\" --within 15 --hook\"}]}]}}";
        var one = PreToolEntry.Rewrite(text, out _) ?? text;
        var root = JsonNode.Parse(one)!;
        var entry = root["hooks"]!["PreToolUse"]!.AsArray().SelectMany(g => g!["hooks"]!.AsArray()).First(h => h!["command"]!.GetValue<string>().Contains(" pretool "))!;
        var cmd = entry["command"]!.GetValue<string>();
        var cut = System.Text.RegularExpressions.Regex.Replace(cmd, @" --check stall .*? --within \d+", "");
        Assert.NotEqual(cmd, cut);
        entry["command"] = cut;
        Assert.Contains(EnrollCheck.SettingsFindings(root.ToJsonString(), "Framework"), f => f.Contains("kor stall"));
    }
}
