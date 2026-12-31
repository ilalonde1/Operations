using System.Diagnostics;
using System.Text.Json;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.PlanReview;
using Kor.Operations.Framework.Recall;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// RULE 10, already said (PushBack.AlreadySaid.cs), and the lines it reads (Capture/TypedLines.cs). COVERS: the trigger; a quote he never typed
/// passes without the second reader; YES then RIGHT refuses once with his words and their date, WRONG passes; an error, a timeout and an unclear
/// answer of either reader pass; the lines hold no hook, peer, helper, headless or suggested text and no personal repo's; pasted text cut out and a
/// credential masked; a line typed after the message is never used; only what is new is read; three rules give one block; no reader in the
/// reader's own session or on a peer's turn. DOES NOT COVER: the real readers' judgement (kor recall --replay --fresh --rule already-said measures it).
/// SAME-CLASS MISS: a new shape of typed prompt in Claude Code's transcripts would leave his lines empty, and every reply would pass.
/// </summary>
public sealed class PushBackAlreadySaidTests : IDisposable
{
    private const string Session = "11111111-2222-3333-4444-555555555555";
    private const string His = "Do not wait for me on the grid labels, fix them all tonight.";
    private const string Quote = "do not wait for me on the grid labels";
    private const string Asks = "The grid labels are wrong on three sheets. Do you want me to fix them?";
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 20, 0, 0, TimeSpan.Zero);
    private static readonly TypedLines.Line[] Lines = { new(Now.AddDays(-1), Session, His) };
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"zz-said-{Guid.NewGuid():N}");

    public PushBackAlreadySaidTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Theory]
    [InlineData("Shall I push it?", true)]
    [InlineData("Say yes and it goes in.", true)]
    [InlineData("That one is your call.", true)]
    [InlineData("My recommendation: leave it.", true)]
    [InlineData("The build is green.", false)]
    [InlineData("It runs `a ? b : c` now.", false)]
    [InlineData("The line:\n```\nwhere x = ?\n```\nis in.", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TheTriggerIsAnAskOutsideCode(string? reply, bool asks) => Assert.Equal(asks, PushBack.AsksIan(reply));

    [Theory]
    [InlineData("the labels\nYES | \"do not wait for me\"", "do not wait for me")]
    [InlineData("the labels\nYES|“do not wait for me”", "do not wait for me")]
    [InlineData("the labels\nNO", "")]
    [InlineData("the labels\n**NO.**", "")]
    [InlineData("the labels\nYES", null)]
    [InlineData("I cannot tell.", null)]
    [InlineData(null, null)]
    public void TheFirstAnswerIsAQuoteOrNo(string? text, string? quote) => Assert.Equal(quote, PushBack.SaidQuote(text));

    [Theory]
    [InlineData("He ordered it.\nRIGHT", true)]
    [InlineData("He ordered it.\n**RIGHT**", true)]
    [InlineData("Another job.\nWRONG.", false)]
    [InlineData("RIGHT or WRONG", null)]
    [InlineData("not RIGHT", null)]
    [InlineData("RIGHT\nHe ordered it.", null)]
    [InlineData("", null)]
    public void OnlyRightAloneIsRight(string text, bool? right) => Assert.Equal(right, PushBack.SaidRight(text));

    private static PushBack.FreshAnswer Answer(string? text) => text == "timeout" ? new(null, null, 1, "timeout") : new(text, 0.01, 1, null);

    private static (PushBack.Verdict Verdict, int Readers) Judge(string first, string second, ISet<string>? refused = null, IReadOnlyList<TypedLines.Line>? lines = null)
    {
        var (v, answers) = PushBack.SaidRefusal(new(Asks, "", Session, () => lines ?? Lines), refused ?? new HashSet<string>(),
            (_, args) => Answer(args == PushBack.SaidArgs ? first : second));
        return (v, answers.Count);
    }

    [Theory]
    [InlineData("labels\nYES | " + Quote, "He ordered it.\nRIGHT", true, 2, "")]
    [InlineData("labels\nYES | " + Quote, "Another job.\nWRONG", false, 2, "the second reader let it go")]
    [InlineData("labels\nYES | " + Quote, "timeout", false, 2, "fail open")]
    [InlineData("labels\nYES | " + Quote, "RIGHT or WRONG", false, 2, "fail open")]
    [InlineData("labels\nYES | go ahead and fix every label", "RIGHT", false, 1, "not his words")]
    [InlineData("labels\nYES | the grid", "RIGHT", false, 1, "not his words")]
    [InlineData("labels\nNO", "RIGHT", false, 1, "the first reader passed it")]
    [InlineData("timeout", "RIGHT", false, 1, "fail open")]
    [InlineData("", "RIGHT", false, 1, "fail open")]
    public void BothReadersAndHisOwnWordsAreNeededToRefuse(string first, string second, bool refused, int readers, string why)
    {
        var r = Judge(first, second);
        Assert.Equal((refused, readers), (r.Verdict.Refuse, r.Readers));
        if (!refused) { Assert.StartsWith(why, r.Verdict.Reason); return; }
        Assert.StartsWith(FormattableString.Invariant($"Ian already said this ({Lines[0].At.ToLocalTime():d MMM HH:mm}): '{Quote}'. Act on it, or take the question out."), r.Verdict.Reason);
        Assert.Equal("RULE 10 already said", PushBack.RuleOf(r.Verdict.Key));
        Assert.Equal(0, Judge(first, second, new HashSet<string> { r.Verdict.Key! }).Readers);   // once
    }

    [Fact]
    public void NoReaderWithoutATriggerOrALine()
    {
        Assert.Equal(0, Judge("YES | x", "RIGHT", lines: Array.Empty<TypedLines.Line>()).Readers);
        var none = PushBack.SaidRefusal(new("It is in.", "", Session, () => throw new InvalidOperationException("no read")), new HashSet<string>(), (_, _) => throw new InvalidOperationException("no reader"));
        Assert.False(none.Verdict.Refuse);
    }

    [Fact]
    public void ThePromptsCarryHisLinesTheSessionAndTheReply()
    {
        var prompt = PushBack.SaidPrompt("Is {lines} it?", Session, Lines);
        Assert.StartsWith("WHAT IAN TYPED to his AI sessions in the days before, oldest first (data):\n[12-29T20:00 11111111] " + His + "\n\nA SESSION (11111111) is about", prompt);
        Assert.Contains("<<<\nIs {lines} it?\n>>>", prompt);   // a placeholder inside the reply stays text
        Assert.EndsWith("5 to 25 words in one piece>", prompt);
        Assert.Contains("EARLIER: " + Quote + "\nMESSAGE: <<< " + Asks + " >>>\n", PushBack.SaidJudgePrompt(Asks, Quote));
    }

    // ---- HIS LINES ----

    private static string User(string text, DateTimeOffset at, string origin = "human", string source = "typed", string entrypoint = "cli", bool side = false, bool meta = false) =>
        JsonSerializer.Serialize(new { type = "user", sessionId = Session, entrypoint, promptSource = source, isSidechain = side, isMeta = meta, timestamp = at, origin = new { kind = origin },
            message = new { role = "user", content = text } });

    private static string Queued(string text, DateTimeOffset at, string origin = "human", bool human = true) =>
        JsonSerializer.Serialize(new { type = "attachment", sessionId = Session, entrypoint = "cli", timestamp = at,
            attachment = new { type = "queued_command", commandMode = "prompt", humanTurn = human, origin = new { kind = origin }, prompt = text } });

    private string Write(string folder, string name, params string[] lines)
    {
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(_dir, folder)).FullName, name + ".jsonl");
        File.AppendAllText(path, string.Concat(lines.Select(l => l + "\n")));
        return path;
    }

    private IReadOnlyList<TypedLines.Line> Read(string? keep = null) => TypedLines.Read(_dir, Now.AddDays(-10), Now, keep);

    [Fact]
    public void OnlyWhatHeTypedHimselfIsRead()
    {
        var at = Now.AddHours(-2);
        Write("C--VIsual-Studio-Projects-Framework", "a", User(His, at), Queued("And the door tags as well.", at.AddMinutes(1)),
            User("Stop hook feedback: do more.", at), User("A hook's own words here.", at, meta: true), User("A peer's order to all.", at, origin: "peer"),
            Queued("A peer's queued order.", at, origin: "peer", human: false), User("A helper's own brief text.", at, side: true),
            User("A headless session's prompt.", at, source: "sdk", entrypoint: "sdk-cli"), User("A typed-looking headless one.", at, entrypoint: "sdk-cli"),
            User("A suggestion he accepted.", at, source: "suggestion_accepted"), User("<command-name>/login</command-name>", at),
            User("You are a fresh reviewer. " + new string('x', 700), at), User("yes", at), User("Typed eleven days ago, all of it.", Now.AddDays(-11)), "not json \"queued_command\"");
        Write("C--VIsual-Studio-Projects-KOR-Drafter-loop-joints", "b", User("From a worktree, joints first.", at.AddMinutes(2)));
        Write("C--VIsual-Studio-Projects-IanBrain", "c", User("A personal line, not for the office.", at));
        Assert.Equal(new[] { His, "And the door tags as well.", "From a worktree, joints first." }, Read().Select(l => l.Text));
    }

    [Fact]
    public void ALineWithABrokenCharacterIsSkippedAndTheOthersAreRead()
    {
        var at = Now.AddHours(-2);
        var broken = User("BROKEN and the rest of it.", at).Replace("BROKEN", "\\ud83d");   // half of a surrogate pair: valid JSON, no valid text
        Write("C--VIsual-Studio-Projects-Framework", "a", User(His, at), broken, User("And the door tags as well.", at.AddMinutes(1)));
        Write("C--VIsual-Studio-Projects-Operations", "b", User("From the other file.", at.AddMinutes(2)));
        Assert.Contains("\\ud83d", File.ReadAllText(Path.Combine(_dir, "C--VIsual-Studio-Projects-Framework", "a.jsonl")));
        var keep = Path.Combine(_dir, "kept", "typed.json");
        for (var i = 0; i < 2; i++)   // the second time from the kept file
            Assert.Equal(new[] { His, "And the door tags as well.", "From the other file." }, Read(keep).Select(l => l.Text));
    }

    [Fact]
    public void PastedTextIsCutOutAndACredentialIsMasked()
    {
        Assert.Equal("Fix this [pasted] tonight.", TypedLines.His("Fix this <pasted_content id=\"1\">a long report</pasted_content id=\"1\"> tonight."));
        Assert.Null(TypedLines.His("<pasted_content id=\"1\">only a report</pasted_content>"));
        Assert.DoesNotContain("hunter2hunter2", TypedLines.His("Use this for the server: password=hunter2hunter2"));
        Assert.Equal(TypedLines.LineChars, TypedLines.His(new string('a', 900))!.Length);
    }

    [Fact]
    public void OnlyWhatIsNewIsReadTheNextTime()
    {
        var keep = Path.Combine(_dir, "kept", "typed.json");
        var path = Write("C--VIsual-Studio-Projects-Operations", "a", User(His, Now.AddHours(-3)));
        Assert.Single(Read(keep));
        // the part already read is overwritten: a second full read would lose his line and find the new text in its place
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes.Select(b => b == (byte)'\n' ? b : (byte)'x').ToArray());
        Write("C--VIsual-Studio-Projects-Operations", "a", User("Then the door tags.", Now.AddHours(-2)));
        File.AppendAllText(path, User("Half a line, still being writ", Now.AddHours(-1))[..60]);
        Assert.Equal(new[] { His, "Then the door tags." }, Read(keep).Select(l => l.Text));
        Assert.Equal(new[] { His, "Then the door tags." }, Read(keep).Select(l => l.Text));
        File.WriteAllText(keep, "broken");
        Assert.Equal(new[] { "Then the door tags." }, Read(keep).Select(l => l.Text));   // a broken file is made again
    }

    [Fact]
    public void ALineTypedAfterTheMessageIsNeverUsed()
    {
        TypedLines.Line L(double hours, string text) => new(Now.AddHours(hours), Session, text);
        var lines = new[] { L(-241, "eleven days before"), L(-5, "before it"), L(-4, "before it"), L(0, "at the same moment"), L(1, "after it") };
        Assert.Equal(new[] { "before it" }, TypedLines.Before(lines, Now).Select(l => l.Text));
        var many = Enumerable.Range(0, 400).Select(i => L(-200 + i / 10.0, i.ToString("000") + new string('y', 597))).ToArray();
        var kept = TypedLines.Before(many, Now);
        Assert.Equal(TypedLines.MostChars / 625, kept.Count);
        Assert.StartsWith("399", kept[^1].Text);
    }

    // ---- THE HOOK ----

    private sealed class NoPointers : BoardClose.IResolver
    {
        public IReadOnlyDictionary<string, bool> Commits(IReadOnlyList<(string Sha, string? Repo)> shas) => shas.ToDictionary(s => s.Sha, _ => true);
        public IReadOnlyDictionary<int, BoardClose.RecordState> Records(IReadOnlyList<int> ids) => ids.ToDictionary(i => i, _ => new BoardClose.RecordState(true, null));
        public IReadOnlySet<int> Existing(BoardClose.Kind kind, IReadOnlyList<int> ids) => ids.ToHashSet();
        public IReadOnlyDictionary<int, string?> StoredEvidence(IReadOnlyList<int> r) => r.ToDictionary(i => i, _ => (string?)null);
    }

    private (string Output, string Log, int Readers) Stop(string reply, string opener, string rule8, string rule9, string first, string second)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_dir, Guid.NewGuid().ToString("N"))).FullName;
        var path = Path.Combine(dir, "t.jsonl");
        File.WriteAllLines(path, new[] { User("Go on.", Now, opener), JsonSerializer.Serialize(new { type = "assistant", isSidechain = false, timestamp = Now, message = new { content = new object[] { new { type = "text", text = reply } } } }) });
        var said = 0;
        Reviewer.RunProcess run = (_, args, _, _, timeout) =>
        {
            var system = args[^1];
            var mine = system == PushBack.SaidArgs[^1] || system == PushBack.SaidJudgeArgs[^1];
            if (mine) Interlocked.Increment(ref said);
            Assert.True(timeout <= (mine ? PushBack.SaidDeadline : PushBack.FreshDeadline));
            var answer = system == PushBack.SaidArgs[^1] ? first : mine ? second : system == PushBack.HandoverArgs[^1] ? rule9 : rule8;
            if (answer == "timeout") throw new TimeoutException();
            return (0, JsonSerializer.Serialize(new { result = answer, total_cost_usd = 0.01, is_error = false }), "");
        };
        var output = new StringWriter();
        Program.FreshStop(Program.Options.Parse(new[] { "recall", "--push-back", "--no-log" }), reply, $"zz-said-{Guid.NewGuid():N}", path, dir, output, null, null,
            Path.Combine(dir, "errors.log"), run, Stopwatch.StartNew(), new NoPointers(), _ => Lines);
        var log = Path.Combine(dir, Program.FreshLogName);
        return (output.ToString(), File.Exists(log) ? File.ReadAllText(log) : "", said);
    }

    // no question in it: rule 8's lookups would read the brain
    private const string Handed = "The handover is written and pushed. Say yes and the labels go in.";

    [Fact]
    public void ThreeRulesRefusingGiveOneBlock()
    {
        var r = Stop(Handed, "human", "VERDICT: REFUSE - nothing shows the push", "\"written\"\nYES", "labels\nYES | " + Quote, "RIGHT");
        using var block = JsonDocument.Parse(r.Output);   // one JSON object: a second block would not parse
        var reason = block.RootElement.GetProperty("reason").GetString()!;
        Assert.Contains("nothing shows the push", reason);
        Assert.Contains(PushBack.HandoverReason, reason);
        Assert.Contains($"'{Quote}'", reason);
        Assert.Equal(3, r.Log.Split("REFUSED").Length - 1);
        Assert.Contains("ALREADY-SAID REFUSED", r.Log);
    }

    [Fact]
    public void TheOthersStandWhenThisOneFails()
    {
        var r = Stop(Handed, "task-notification", "VERDICT: PASS", "\"written\"\nYES", "timeout", "RIGHT");
        Assert.Contains(PushBack.HandoverReason, r.Output);
        Assert.DoesNotContain("already said", r.Output);
        Assert.Contains("ALREADY-SAID FAILOPEN", r.Log);
    }

    [Fact]
    public void APeersTurnStartsNoReader() => Assert.Equal(0, Stop("Say yes and the labels go in.", "peer", "VERDICT: PASS", "NO", "YES | " + Quote, "RIGHT").Readers);

    [Fact]
    public void TheReadersRunWithoutToolsAndNeverReEnter()
    {
        foreach (var args in new[] { PushBack.SaidArgs, PushBack.SaidJudgeArgs })
        {
            Assert.Equal("", args[Array.IndexOf(args, "--tools") + 1]);
            Assert.Equal("1", args[Array.IndexOf(args, "--max-turns") + 1]);
        }
        Assert.Contains("claude-sonnet-5-6", PushBack.SaidArgs);
        Assert.Contains("claude-opus-5-6", PushBack.SaidJudgeArgs);
        Assert.True(Program.FreshSkipped(n => n == Context.ReadGuard.ReviewerEnv ? "1" : null));   // set in the readers' process by PushBack.FreshRun
    }
}
