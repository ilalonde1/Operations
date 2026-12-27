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
/// DOES NOT COVER: that six real checks give the same answers in one process as alone (kor pretool --replay does that, on real
/// calls), or the timing. SAME-CLASS MISS: a race between two real checks that no test input here triggers.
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
        if (one is null)
        {
            text = PreToolEntry.Split(text);   // already switched: its separate form is what the entry is compared against
            one = PreToolEntry.Rewrite(text, out line)!;
        }
        Assert.Contains(" pretool --check ", line);
        // a kor line that is none of the six stays its own line, and beside the one entry it is a finding
        var left = EnrollCheck.KorCalls(one).Calls.Where(c => c.Event == "PreToolUse" && c.Entry is null).Select(c => $"PreToolUse kor {c.Verb} is a separate line").ToList();
        var found = EnrollCheck.SettingsFindings(one, module);
        Assert.Equal(EnrollCheck.SettingsFindings(text, module), found.Where(f => !left.Any(f.StartsWith)));
        Assert.All(left, l => Assert.Contains(found, f => f.StartsWith(l)));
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
