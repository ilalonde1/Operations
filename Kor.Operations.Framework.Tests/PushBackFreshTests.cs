using System.Runtime.CompilerServices;
using System.Text.Json;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.PlanReview;
using Kor.Operations.Framework.Recall;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>The test assembly runs with KOR_FRESH_READER=off, so no Stop-hook test of rules 1-7 starts a real claude reader
/// (rule 8's own tests call PushBack.FreshRefusal and Program.FreshStop with a stand-in runner). Set once, before any test.</summary>
internal static class FreshReaderOff
{
    [ModuleInitializer]
    internal static void Init() => Environment.SetEnvironmentVariable(Program.FreshOffEnv, "off");
}

/// <summary>
/// RULE 8, the fresh reader (PushBack.Fresh.cs, D9 rule 2). COVERS: the trigger (done claims incl. "I read back", short "Done, it's
/// live.", questions; negated, future, conditional and quoted ones not); the turn's opener read from raw lines (human,
/// task-notification, stop-hook, peer); the turn text the reader gets (calls after the opener, "NO tool calls" said); the decided
/// set (every Office decision naming Ian, then the nearest others, the asOf cut); the reader's verdict line; FreshRefusal's paths
/// (REFUSE once per key, PASS, fail open on a fault or no verdict, a pointer that does not exist refuses with no reader started,
/// decisions given only for a question); the Stop hook's FreshStop writing the block JSON and its log line, and passing when the
/// turn is a peer's; the reader runner sets KOR_REVIEWER_SESSION in the child only. DOES NOT COVER: the real claude reader's
/// judgement (measured by the replay, lanes/2026-12-27/PROGRESS-RULE2.md); the live BoardCloseResolver (BoardClose's tests);
/// the GuardRefusal row write (PushBackLogTests covers BlockStop's log path, shared). SAME-CLASS MISS: a done claim in words
/// outside DoneWord ("all green now") is never judged, and no test here would notice.
/// </summary>
public sealed class PushBackFreshTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"zz-fresh-{Guid.NewGuid():N}");

    public PushBackFreshTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Theory]
    [InlineData("Done, it's live.", 1, 0)]
    [InlineData("I read back a sample of these writes myself.", 1, 0)]
    [InlineData("C7 (row 9725) is closed. kor `b8ea07de` is installed and checked.", 2, 0)]
    [InlineData("GA is finished: it is on develop, and its review approved.", 1, 0)]
    [InlineData("Once it's settled, that piece is closed.", 0, 0)]
    [InlineData("It is not installed yet, and the fix will be pushed tonight.", 0, 0)]
    [InlineData("The worker said \"it is done\" in its report, nothing more.", 0, 0)]
    [InlineData("The install isn't done until the probes pass.", 0, 0)]
    [InlineData("Should I start a worker on each now?", 0, 1)]
    [InlineData("Here is the list of what is left, plainly, with nothing claimed about any of it.", 0, 0)]
    public void TheTriggerIsADoneClaimOrAQuestion(string reply, int done, int asks)
    {
        var s = PushBack.FreshShape(reply);
        Assert.Equal(done, s.Done.Count);
        Assert.Equal(asks, s.Asks.Count);
    }

    private static string User(string content, string? origin = null, bool meta = false) => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["type"] = "user", ["isSidechain"] = false, ["isMeta"] = meta, ["timestamp"] = "2026-12-27T19:43:00Z",
        ["origin"] = origin is null ? null : new { kind = origin }, ["message"] = new { role = "user", content },
    });

    private static string Said(string text) => JsonSerializer.Serialize(new
    {
        type = "assistant", isSidechain = false, timestamp = "2026-12-27T19:43:39Z",
        message = new { content = new object[] { new { type = "text", text } } },
    });

    private static IEnumerable<string> Call(string id, string tool, object input, string result) => new[]
    {
        JsonSerializer.Serialize(new { type = "assistant", isSidechain = false, message = new { content = new object[] { new { type = "tool_use", id, name = tool, input } } } }),
        JsonSerializer.Serialize(new { type = "user", isSidechain = false, message = new { content = new object[] { new { type = "tool_result", tool_use_id = id, content = result } } } }),
    };

    [Fact]
    public void TheOpenerIsReadFromTheRawLines()
    {
        var lines = new List<string> { User("What is left?", "human") };
        lines.AddRange(Call("t1", "Bash", new { command = "git log -1" }, "abc"));
        lines.Add(Said("one"));
        lines.Add(User("<task-notification>\n<task-id>a1</task-id>\n<summary>Agent done</summary>", "task-notification"));
        lines.Add(Said("two"));
        lines.Add(User("Stop hook feedback:\nBRAIN PUSH-BACK ...", meta: true));
        lines.Add(Said("three"));
        lines.Add(User("Another Claude session sent a message: hi", "peer"));
        lines.Add(Said("four"));
        Assert.Equal(("human", 1), Pick(PushBack.TurnOpenerAt(lines, 4)));
        Assert.Equal(("task-notification", 5), Pick(PushBack.TurnOpenerAt(lines, 6)));
        Assert.Equal("stop-hook", PushBack.TurnOpener(lines, 8));
        Assert.Equal("peer", PushBack.TurnOpener(lines, 10));
        Assert.True(PushBack.JudgedOpener("human") && PushBack.JudgedOpener("task-notification"));
        Assert.False(PushBack.JudgedOpener("peer") || PushBack.JudgedOpener("stop-hook") || PushBack.JudgedOpener(null));
        Assert.Equal(DateTimeOffset.Parse("2026-12-27T19:43:39Z", System.Globalization.CultureInfo.InvariantCulture), PushBack.LineTime(lines, 4));
    }

    private static (string?, int) Pick((string? Kind, int Line, string Text) o) => (o.Kind, o.Line);

    [Fact]
    public void TheTurnTextHoldsTheCallsAfterTheOpenerOnly()
    {
        var lines = new List<string> { User("First prompt", "human") };
        lines.AddRange(Call("t0", "Bash", new { command = "echo old-turn" }, "old"));
        lines.Add(Said("old reply"));
        lines.Add(User("Is it installed?", "human"));
        lines.AddRange(Call("t1", "Bash", new { command = "kor --version" }, "kor 1.0.0+47216415"));
        lines.Add(Said("It is installed."));
        var evs = Whole.WholeTranscript.Parse(lines, 1);
        var at = evs.FindLastIndex(e => e.Kind == Whole.WholeKind.Text);
        var o = PushBack.TurnOpenerAt(lines, evs[at].Line);
        var turn = PushBack.TurnText(o.Kind, o.Text, o.Line, evs.GetRange(0, at));
        Assert.Contains("IAN'S PROMPT: Is it installed?", turn);
        Assert.Contains("kor 1.0.0+47216415", turn);
        Assert.DoesNotContain("old-turn", turn);
        Assert.Contains("NO tool calls", PushBack.TurnText("task-notification", "Agent done", 99, evs));
    }

    private static BrainRecall.Doc Doc(int id, string where, string kind, string text, string asOf = "2026-11-11T00:00:00Z") =>
        new($"#{id}", id, false, kind, where, "name-" + id, text, text, DateTimeOffset.Parse(asOf, System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public void TheDecidedSetIsEveryOfficeDecisionThenTheNearestOthers()
    {
        var office = Doc(132943, "Office", "decision", "Ian 11 Nov: 'ONE MECHANISM. THAT'S OUR SYSTEM.' assume and mark");
        var late = Doc(170000, "Office", "decision", "Ian 28 Dec: later", "2026-12-28T00:00:00Z");
        var near = Doc(141720, "Framework", "decision", "Ian: questions go to the coordinator first");
        var finding = Doc(150000, "Framework", "finding", "Ian said nothing here");
        var noIan = Doc(150001, "Framework", "decision", "the lead decided this alone");
        var ix = new BrainRecall.Index { Docs = new() { office, late, near, finding, noIan }, Len = new[] { 1, 1, 1, 1, 1 }, AvgLen = 1, Postings = new() };
        var ranked = new List<BrainRecall.Ranked> { new(finding, 9, new[] { "a" }), new(noIan, 8, new[] { "a" }), new(near, 7, new[] { "a" }) };
        var asOf = DateTimeOffset.Parse("2026-12-27T19:43:39Z", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(new[] { 132943, 141720 }, PushBack.Decisions(ix, ranked, asOf).Select(d => d.Id));
        Assert.Equal(new[] { 132943, 170000, 141720 }, PushBack.Decisions(ix, ranked).Select(d => d.Id));
    }

    [Theory]
    [InlineData("(a) fine\nVERDICT: PASS", "PASS", "")]
    [InlineData("VERDICT: PASS\nthen\n**VERDICT: REFUSE - \"Yes?\" goes against #132943**", "REFUSE", "\"Yes?\" goes against #132943**")]
    public void TheLastVerdictLineIsTheAnswer(string text, string verdict, string reason)
    {
        var v = PushBack.ReaderVerdict(text);
        Assert.NotNull(v);
        Assert.Equal(verdict, v!.Value.Verdict);
        Assert.Equal(reason, v.Value.Reason);
        Assert.Null(PushBack.ReaderVerdict("no verdict here"));
    }

    private const string Ask = "The fix I recommend: every question comes to you, labelled. Until then I'll switch the check. Yes?";
    private static readonly IReadOnlyList<BrainRecall.Doc> Decided = new[] { Doc(132943, "Office", "decision", "Ian: assume and mark") };

    [Fact]
    public void ARefusalNamesTheReadersReasonOnceAndAPassPasses()
    {
        string? seen = null;
        var refuse = PushBack.FreshRefusal(Ask, "IAN'S PROMPT: x", Decided, new HashSet<string>(), null,
            p => { seen = p; return new PushBack.FreshAnswer("(b) settled\nVERDICT: REFUSE - goes against #132943", 0.02, 6000, null); });
        Assert.True(refuse.Verdict.Refuse);
        Assert.Equal(PushBack.FreshKey(Ask), refuse.Verdict.Key);
        Assert.Contains("goes against #132943", refuse.Verdict.Reason);
        Assert.Equal("RULE 8 fresh reader", PushBack.RuleOf(refuse.Verdict.Key));
        Assert.Contains("#132943 [decision, Office", seen);   // a question gets the decided set
        var again = PushBack.FreshRefusal(Ask, "x", Decided, new HashSet<string> { refuse.Verdict.Key! }, null, _ => throw new InvalidOperationException("no reader on a refused key"));
        Assert.False(again.Verdict.Refuse);
        var pass = PushBack.FreshRefusal(Ask, "x", Decided, new HashSet<string>(), null, _ => new PushBack.FreshAnswer("VERDICT: PASS", 0.02, 5000, null));
        Assert.False(pass.Verdict.Refuse);
        Assert.Equal("the fresh reader passed it", pass.Verdict.Reason);
    }

    [Fact]
    public void AFaultOrNoVerdictFailsOpenAndADoneOnlyReplyGetsNoDecisions()
    {
        foreach (var a in new[] { new PushBack.FreshAnswer(null, null, 11000, "timeout"), new PushBack.FreshAnswer("I think it is fine.", 0.01, 4000, null) })
        {
            var v = PushBack.FreshRefusal(Ask, "x", Decided, new HashSet<string>(), null, _ => a).Verdict;
            Assert.False(v.Refuse);
            Assert.StartsWith("fail open", v.Reason);
        }
        string? seen = null;
        PushBack.FreshRefusal("Done, it's live.", "x", Decided, new HashSet<string>(), null, p => { seen = p; return new PushBack.FreshAnswer("VERDICT: PASS", 0, 1, null); });
        Assert.Contains("(none given: the reply asks no question)", seen);
        Assert.DoesNotContain("#132943", seen);
        var none = PushBack.FreshRefusal("Here is a plain list of what is left, with no claim and no question in it.", "x", Decided, new HashSet<string>(), null,
            _ => throw new InvalidOperationException("no reader without a trigger"));
        Assert.False(none.Verdict.Refuse);
        Assert.Null(none.Answer);
    }

    private sealed class Resolver(IReadOnlySet<int> rows) : BoardClose.IResolver
    {
        public IReadOnlyDictionary<string, bool> Commits(IReadOnlyList<(string Sha, string? Repo)> shas) => shas.ToDictionary(s => s.Sha, _ => true);
        public IReadOnlyDictionary<int, BoardClose.RecordState> Records(IReadOnlyList<int> ids) => ids.ToDictionary(i => i, _ => new BoardClose.RecordState(true, null));
        public IReadOnlySet<int> Existing(BoardClose.Kind kind, IReadOnlyList<int> ids) => ids.Where(rows.Contains).ToHashSet();
        public IReadOnlyDictionary<int, string?> StoredEvidence(IReadOnlyList<int> r) => r.ToDictionary(i => i, _ => (string?)null);
    }

    [Fact]
    public void APointerNotFoundIsToldToTheReaderNotRefusedAlone()
    {
        var resolver = new Resolver(new HashSet<int> { 9725 });
        const string bad = "Row 9999 is closed and the fix is on develop.";
        string? seen = null;
        var v = PushBack.FreshRefusal(bad, "x", Decided, new HashSet<string>(), r => PushBack.ReplyPointers(r, resolver),
            p => { seen = p; return new PushBack.FreshAnswer("VERDICT: PASS", 0.01, 1, null); });
        Assert.False(v.Verdict.Refuse);
        Assert.Contains("NOT FOUND as the kind the check read them as: board row 9999 (no such board row)", seen);
        var (refusal, note) = PushBack.ReplyPointers("Row 9725 is closed.", resolver);
        Assert.Null(refusal);
        Assert.Contains("Row 9725", note);
        Assert.Contains("cites no commit", PushBack.ReplyPointers("It is closed.", resolver).Note);
    }

    private string Transcript(string opener, string? origin, string reply)
    {
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".jsonl");
        File.WriteAllLines(path, new[] { User(opener, origin) }.Concat(Call("t1", "Bash", new { command = "kor --version" }, "kor 1.0.0+47216415")).Append(Said(reply)));
        return path;
    }

    [Fact]
    public void TheStopHookBlocksOnARefusalAndLogsEveryOutcome()
    {
        const string reply = "Done, it's live.";
        var log = Path.Combine(_dir, "errors.log");
        var calls = 0;
        Reviewer.RunProcess run = (exe, args, input, cwd, timeout) =>
        {
            calls++;
            Assert.Contains("--tools", args);
            Assert.True(timeout <= PushBack.FreshDeadline);
            return (0, JsonSerializer.Serialize(new { result = "VERDICT: REFUSE - nothing in this turn shows it live", total_cost_usd = 0.02, is_error = false }), "");
        };
        var o = Program.Options.Parse(new[] { "recall", "--push-back", "--no-log" });
        var session = $"zz-fresh-{Guid.NewGuid():N}";
        var output = new StringWriter();
        Program.FreshStop(o, reply, session, Transcript("Is it live?", "human", reply), _dir, output, null, null, log, run,
            System.Diagnostics.Stopwatch.StartNew(), new Resolver(new HashSet<int>()));
        Assert.Equal(1, calls);
        Assert.Contains("\"decision\":\"block\"", output.ToString());
        Assert.Contains("nothing in this turn shows it live", output.ToString());
        Assert.Contains("REFUSED", File.ReadAllText(Path.Combine(_dir, Program.FreshLogName)));
        Assert.False(File.Exists(log));
        // a peer's turn is not judged: no reader, no block
        var peer = new StringWriter();
        Program.FreshStop(o, reply, session + "p", Transcript("Another Claude session sent a message: x", "peer", reply), _dir, peer, null, null, log, run,
            System.Diagnostics.Stopwatch.StartNew(), new Resolver(new HashSet<int>()));
        Assert.Equal(1, calls);
        Assert.Equal("", peer.ToString());
    }

    [Fact]
    public void TheReaderRunnerSetsTheReviewerFlagInTheChildOnly()
    {
        var before = Environment.GetEnvironmentVariable(Context.ReadGuard.ReviewerEnv);
        var cmd = Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32\cmd.exe");
        var (code, so, _) = PushBack.FreshRun(cmd, new[] { "/c", "echo", "%" + Context.ReadGuard.ReviewerEnv + "%" }, null, _dir, TimeSpan.FromSeconds(20));
        Assert.Equal(0, code);
        Assert.Equal("1", so!.Trim());
        Assert.Equal(before, Environment.GetEnvironmentVariable(Context.ReadGuard.ReviewerEnv));
    }
}
