using System.Diagnostics;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Loop;
using Kor.Operations.Framework.Start;
using Xunit;
using M = Kor.Operations.Framework.Loop.LoopMachine;

namespace Kor.Operations.Framework.Tests;

/// <summary>The loops in memory, with a clock and a role the test sets. Nothing reaches brain.Event.</summary>
internal sealed class MemoryLoops : ILoopStore
{
    public DateTimeOffset Now = new(2030, 5, 6, 8, 0, 0, TimeSpan.Zero);
    public string? Role = "coordinator";
    private readonly Dictionary<string, (string Module, List<LoopEvent> Events)> _loops = new();
    public (LoopState? Loop, DateTimeOffset Now) Find(string id) => (_loops.TryGetValue(id, out var l) ? M.Read(id, l.Module, l.Events) : null, Now);
    public (IReadOnlyList<LoopState> Loops, IReadOnlyList<string> Unread, DateTimeOffset Now) Open(string? module) =>
        (_loops.Keys.Select(id => Find(id).Loop!).Where(l => l.Closed is null && (module is null or "Framework" || l.Module == module)).ToList(), Array.Empty<string>(), Now);
    public string? Take(string id, string module, string verb, LoopStep step)
    {
        if (M.Refuses(Find(id).Loop, verb, step, Now) is { } why) return why;
        if (!_loops.TryGetValue(id, out var l)) _loops[id] = l = (module, new());
        l.Events.Add(new(Now, verb, LoopStep.Parse(step.ToJson())));   // through the JSON, as brain.Event keeps it
        return null;
    }
    public string? RoleOf(string? session) => Role;
}

/// <summary>
/// Every refusal, each beside the same step without the fault, which is let through: a rule that refuses nothing fails here, and so
/// does one that refuses too much. DOES NOT COVER: files, git and scores (LoopVerbTests), whether a rule is wise (LoopReplayTests).
/// </summary>
public class LoopTests
{
    private static readonly DateTimeOffset T0 = new(2030, 5, 6, 8, 0, 0, TimeSpan.Zero);
    private static readonly string Aside = new('a', 64);
    private static readonly LoopStep Opening = new() { Kind = "a credit note is added to the total", Command = "score.cmd", ScoreHash = "h1", Score = new(10, 20), Jobs = new[] { "May", "June" }, Pass = "95%", SetAside = Aside };
    private static LoopStep Tried(int right, int of = 20) => new() { Changed = "the sign of a note", ScoreHash = "h1", Score = new(right, of) };
    private static readonly LoopStep Go = new() { Says = "GO" }, Hold = new() { Says = "HOLD", Cases = new[] { "two notes on one bill" } }, Because = new() { Because = "the first ran on old inputs" };
    private static readonly LoopStep Ruling = new() { Role = "coordinator", Because = "nothing left in it could mislead anyone" }, Proof = new() { SetAside = Aside, Score = new(5, 5) };
    private static readonly LoopStep GoesIn = new() { Doubts = Array.Empty<string>(), Score = new(20, 20), ScoreHash = "h1" };

    /// <summary>Steps a minute apart, each of which must be let through, and the state after them.</summary>
    private static (LoopState? State, DateTimeOffset Now) Walk((string Verb, LoopStep Step)[] steps)
    {
        LoopState? s = null;
        var now = T0;
        foreach (var (verb, step) in steps)
        {
            Assert.True(M.Refuses(s, verb, step, now) is null, $"{verb}: {M.Refuses(s, verb, step, now)}");
            s = M.After(s, "credit", "KOR.Financials", new(now, verb, step));
            now += TimeSpan.FromMinutes(1);
        }
        return (s, now);
    }
    private static (string, LoopStep)[] Ready(params (string, LoopStep)[] more) => more.Prepend((M.Attack, new LoopStep { Answer = "A" })).Prepend((M.Open, Opening)).ToArray();
    private static (string, LoopStep)[] Passed(params (string, LoopStep)[] more) => Ready(more.Prepend((M.Prove, Proof)).Prepend((M.Kept, Tried(20))).ToArray());

    private static void Refused(string says, string verb, LoopStep bad, LoopStep good, params (string, LoopStep)[] before)
    {
        var (s, now) = Walk(before);
        Assert.Contains(says, M.Refuses(s, verb, bad, now) ?? "(let through)");
        Assert.Null(M.Refuses(s, verb, good, now));
    }

    /// <summary>The same step after two pasts: refused after the first, let through after the second.</summary>
    private static void RefusedAfter(string says, string verb, LoopStep step, (string, LoopStep)[] bad, (string, LoopStep)[] good)
    {
        var (s, now) = Walk(bad);
        Assert.Contains(says, M.Refuses(s, verb, step, now) ?? "(let through)");
        (s, now) = Walk(good);
        Assert.Null(M.Refuses(s, verb, step, now));
    }

    [Fact] public void OpenNeedsTheKind() => Refused("ONE kind", M.Open, Opening with { Kind = null }, Opening);
    [Fact] public void OpenNeedsTwoJobs() => Refused("at least 2 jobs", M.Open, Opening with { Jobs = new[] { "May", "may" } }, Opening);
    [Fact] public void OpenNeedsTheJobsInTheOutput() => Refused("does not name the job", M.Open, Opening with { Missing = new[] { "June" } }, Opening);
    [Theory] [InlineData(null)] [InlineData("good enough")] [InlineData("0%")] [InlineData("120%")] [InlineData("21 of 20")]
    public void OpenNeedsAPassMark(string? pass) => Refused("pass mark", M.Open, Opening with { Pass = pass }, Opening with { Pass = "20 of 20" });
    [Theory] [InlineData(null)] [InlineData("April 2030.xlsx")]
    public void OpenNeedsAJobSetAsideByItsHash(string? aside) => Refused("never its name", M.Open, Opening with { SetAside = aside }, Opening);
    [Fact] public void OneIdIsOneLoop() => RefusedAfter("there already", M.Open, Opening, Ready(), Array.Empty<(string, LoopStep)>());

    [Fact] public void NoTryBeforeCodexAttacksTheScore() => RefusedAfter("Codex attacks the score before", M.Kept, Tried(12), new[] { (M.Open, Opening) }, Ready());
    [Fact] public void ATrySaysWhatChanged() => Refused("say what changed", M.Kept, Tried(12) with { Changed = null }, Tried(12), Ready());
    [Fact] public void ALowerScoreIsNotKept()
    {
        Refused("it scored 9 of 20 and what is kept scored 10 of 20", M.Kept, Tried(9), Tried(10), Ready());
        Assert.Null(M.Refuses(Walk(Ready()).State, M.Undone, Tried(9), T0));
    }
    [Fact] public void AChangedScoreSaysWhy() => Refused("say why it changed", M.Kept, Tried(12) with { ScoreHash = "h2" }, Tried(12) with { ScoreHash = "h2", ScoreWhy = "a case of Codex's" }, Ready());

    [Fact] public void AnAnswerIsGoOrHold() => Refused("begins GO or HOLD", M.Codex, new() { Says = "GO, but" }, Go, Passed());
    [Fact] public void AHoldNamesItsCases() => Refused("cases join the score", M.Codex, Hold with { Cases = null }, Hold, Passed());
    [Fact] public void AHoldsCasesAreInTheScoreBeforeATryCounts()
    {
        Refused("are not in the score", M.Kept, Tried(20, 21) with { Missing = Hold.Cases }, Tried(20, 21), Passed((M.Codex, Hold)));
        Assert.Equal(Hold.Cases, Walk(Passed((M.Codex, Hold))).State!.Owed);
        Assert.Empty(Walk(Passed((M.Codex, Hold), (M.Undone, Tried(20, 21)))).State!.Owed);
    }
    [Fact] public void TheSecondHoldAsksForTheTestOverEveryPlace()
    {
        var once = Passed((M.Codex, Hold));
        var twice = Passed((M.Codex, Hold), (M.Kept, Tried(20)), (M.Codex, Hold));
        RefusedAfter("no more case by case", M.Kept, Tried(20), twice, once);
        RefusedAfter("no more case by case", M.Kept, Tried(20), twice, twice.Append((M.Places, new LoopStep { TestName = "EveryBill" })).ToArray());
        Refused("name the test", M.Places, new(), new() { TestName = "EveryBill" }, twice);
    }
    [Fact] public void AWholeRoundNamesTheJobsTheChangeTouches() => Refused("only the jobs the change touches", M.Whole, new(), Because, Passed());
    [Fact] public void ASecondWholeRoundNeedsAReason() => Refused("needs its reason", M.Whole, new(), Because, Passed((M.Whole, new() { Because = "the jobs it touches" })));

    [Fact]
    public void AtTheLimitOnlyARulingWorks()
    {
        var (s, _) = Walk(Passed((M.Codex, Go)));
        var limit = T0 + TimeSpan.FromHours(1);   // from open, whenever the first try was
        var steps = new (string Verb, LoopStep Step)[] { (M.Attack, new()), (M.Kept, Tried(20)), (M.Undone, Tried(20)), (M.Codex, Go), (M.Places, new() { TestName = "T" }), (M.Whole, new() { Because = "the jobs it touches" }), (M.In, GoesIn) };
        foreach (var (verb, step) in steps)
        {
            Assert.Null(M.Refuses(s, verb, step, limit.AddSeconds(-1)));
            Assert.Contains("no time is left: the clock ran out", M.Refuses(s, verb, step, limit) ?? verb);
        }
        Assert.Null(M.Refuses(s, M.RuleIn, Ruling, limit));
        s = M.After(s, "credit", "x", new(limit, M.RuleIn, Ruling));
        foreach (var (verb, step) in steps) Assert.Null(M.Refuses(s, verb, step, limit.AddHours(9)));
        // preparation counts: a loop with no try yet is past it too
        Assert.Contains("the clock ran out", M.Refuses(Walk(new[] { (M.Open, Opening) }).State, M.Attack, new(), limit));
    }
    [Theory] [InlineData("worker")] [InlineData(null)]
    public void OnlyTheLeadRules(string? role) => Refused("only the Framework lead", M.RuleIn, Ruling with { Role = role }, Ruling, Ready());
    [Fact] public void ARulingSaysWhy() => Refused("a ruling says why", M.RuleStop, Ruling with { Because = null }, Ruling, Ready());
    [Fact] public void AStoppedLoopIsOver() => RefusedAfter("the lead stopped it", M.Kept, Tried(12), Ready((M.RuleStop, Ruling)), Ready());

    [Fact] public void OnlyTheJobSetAsideProves() => Refused("not the job that was set aside", M.Prove, Proof with { SetAside = new string('b', 64) }, Proof, Ready((M.Kept, Tried(20))));
    [Fact] public void TheJobSetAsideIsOpenedOnce() => RefusedAfter("opened once", M.Prove, Proof, Passed(), Ready((M.Kept, Tried(20))));
    [Fact] public void TheJobSetAsideWaitsForThePassMark() => RefusedAfter("stays unopened", M.Prove, Proof, Ready((M.Kept, Tried(18))), Ready((M.Kept, Tried(19))));

    [Fact] public void CodexsWordIsAdviceAndNeverHoldsIn()
    {
        foreach (var past in new[] { Passed(), Passed((M.Codex, Go)), Passed((M.Codex, Hold)), Passed((M.Codex, Hold), (M.Undone, Tried(20)), (M.Codex, Hold)) })
        {
            var (s, now) = Walk(past);
            Assert.Null(M.Refuses(s, M.In, GoesIn with { Doubts = new[] { "two notes on one bill | the bill's last line" } }, now));
        }
    }
    [Fact] public void InListsItsDoubts()
    {
        var marked = new[] { "one bill of 20 is wrong | the bill's last line" };
        Refused("say every doubt", M.In, GoesIn with { Doubts = null }, GoesIn, Passed());
        Refused("where it is marked", M.In, GoesIn with { Doubts = new[] { "one bill is wrong" } }, GoesIn with { Doubts = marked }, Passed());
        Refused("the score is 19 of 20", M.In, GoesIn with { Score = new(19, 20) }, GoesIn with { Score = new(19, 20), Doubts = marked }, Ready((M.Kept, Tried(19)), (M.Prove, Proof)));
        Refused("does not carry \"two notes on one bill\"", M.In, GoesIn, GoesIn with { Doubts = marked }, Passed((M.Codex, Hold)));
    }
    private static readonly string[] Marked = { "some are wrong | the bill's last line" };
    [Fact]
    public void InJudgesTheScoreItHasJustRun()
    {
        Refused("the score is 20 of 25 and the pass mark 95%", M.In, GoesIn with { Score = new(20, 25), Doubts = Marked }, GoesIn with { Score = new(24, 25), Doubts = Marked }, Passed());
        Refused("there is doubt left: the score is 20 of 21", M.In, GoesIn with { Score = new(20, 21) }, GoesIn with { Score = new(21, 21) }, Passed());
        Refused("it scored 24 of 25 and what is kept scored 25 of 25", M.In, GoesIn with { Score = new(24, 25), Doubts = Marked }, GoesIn with { Score = new(25, 25) }, Ready((M.Kept, Tried(25, 25)), (M.Prove, Proof)));
        var (s, now) = Walk(Ready((M.Kept, Tried(20)), (M.Prove, Proof), (M.Undone, Tried(20, 25))));
        Assert.Null(M.Refuses(s, M.In, GoesIn with { Score = new(25, 25) }, now));   // the last run counts, not the count on record
    }

    [Fact]
    public void AnUndoneTryKeepsTheNewCountOfCases()
    {
        var (s, now) = Walk(Ready((M.Kept, Tried(20)), (M.Undone, Tried(18, 24))));
        Assert.Equal(new Score(20, 24), s!.Score);
        Assert.Contains("score: 20 of 24; pass mark 95%, that is 23\n", M.Block(s, now));
        Assert.Contains("scored 19 of 26 and what is kept scored 20 of 26", M.Refuses(s, M.Kept, Tried(19, 26), now));
    }

    [Fact]
    public void ATryKeptAfterTheProofMakesItStaleUntilAnotherJobIsSetAsideAndProved()
    {
        var other = new string('b', 64);
        LoopStep second = new() { SetAside = other }, proved = second with { Score = new(4, 4) };
        var stale = (M.Kept, Tried(20));
        RefusedAfter("before the last kept try", M.In, GoesIn, Passed(stale), Passed((M.Undone, Tried(20))));
        RefusedAfter("has no result yet", M.In, GoesIn, Passed(stale, ("set-aside", second)), Passed(stale, ("set-aside", second), (M.Prove, proved)));
        Refused("opened before", "set-aside", new() { SetAside = Aside }, second, Passed(stale));
        Refused("never its name", "set-aside", new() { SetAside = "May.txt" }, second, Passed(stale));
        RefusedAfter("still stands", "set-aside", second, Passed(), Passed(stale));
        Refused("opened once", M.Prove, Proof, proved, Passed(stale, ("set-aside", second)));
        // a try kept while a job waits unopened spoils nothing; the third job is neither of the two
        var twice = Passed(stale, ("set-aside", second), stale, (M.Prove, proved), stale);
        Refused("opened before", "set-aside", new() { SetAside = Aside }, new() { SetAside = new string('c', 64) }, twice);
        Refused("opened before", "set-aside", second, new() { SetAside = new string('c', 64) }, twice);

        string Said(params (string, LoopStep)[] more) { var (s, now) = Walk(Passed(more)); return M.Block(s!, now); }
        Assert.Contains("job set aside scored 5 of 5\n", Said());
        Assert.Contains("job set aside scored 5 of 5, STALE: a try was kept after it\n", Said(stale));
        Assert.Contains("kor loop set-aside --id credit --hash", Said(stale));
        Assert.Contains("job set aside unopened (job 2)\n", Said(stale, ("set-aside", second)));
    }

    [Fact] public void InNeedsThePassMark() => Refused("it goes in at the mark", M.In, GoesIn with { Score = new(18, 20), Doubts = Marked }, GoesIn, Passed());
    [Fact] public void InNeedsTheJobSetAsidesResult() => RefusedAfter("has no result yet", M.In, GoesIn, Ready((M.Kept, Tried(20))), Passed());
    [Fact] public void AFailedProofDoesNotGoIn() => RefusedAfter("under the pass mark", M.In, GoesIn, Ready((M.Kept, Tried(20)), (M.Prove, Proof with { Score = new(3, 5) })), Passed());
    [Fact] public void ADroppedScoreDoesNotGoIn() => Refused("the score dropped", M.In, GoesIn with { Score = new(19, 20) }, GoesIn, Passed());
    [Fact] public void ARulingTakesItInWithoutTheRestButNeverWithADroppedScore() => Refused("the score dropped", M.In,
        GoesIn with { Score = new(17, 20), Doubts = new[] { "two are wrong | the last line" } }, GoesIn with { Score = new(18, 20), Doubts = new[] { "two are wrong | the last line" } }, Ready((M.Kept, Tried(18)), (M.Codex, Hold), (M.RuleIn, Ruling)));

    /// <summary>What comes next is never a step the loop would refuse: from open to in by the next line alone, through two HOLDs.</summary>
    [Fact]
    public void WhatComesNextIsLetThrough()
    {
        var steps = Passed((M.Whole, new() { Because = "the jobs it touches" }), (M.Codex, Hold), (M.Kept, Tried(21, 21)), (M.Codex, Hold), (M.Places, new() { TestName = "EveryBill" }), (M.Kept, Tried(22, 22)), ("set-aside", new() { SetAside = new string('b', 64) }), (M.Prove, new() { SetAside = new string('b', 64), Score = new(4, 4) }), (M.In, GoesIn with { Score = new(22, 22) }));
        for (var i = 1; i < steps.Length; i++)
        {
            if (steps[i].Item1 == M.Codex) continue;   // advice: it may come at any time and is never next
            var (s, now) = Walk(steps.Take(i).ToArray());
            Assert.Contains("kor loop " + (steps[i].Item1 == M.Kept ? "try" : steps[i].Item1) + " --id credit", M.Next(s!, now).Next);
        }
    }

    [Fact]
    public void TheStartPageShowsAnOpenLoopInFiveLinesAndIsUnchangedWithoutOne()
    {
        var (s, now) = Walk(Ready((M.Kept, Tried(12))));
        now = now.AddMinutes(30);
        var block = M.Block(s!, now).Split('\n');
        Assert.Equal(5, block.Length);
        Assert.Contains("a credit note is added to the total", block[0]);
        Assert.Contains("12 of 20; pass mark 95%, that is 19", block[1]);
        Assert.Contains("quick tries; 1 tries, 1 kept", block[2]);
        Assert.Contains("time left: 0 h 27 min of 1 h 00 min (opened ", block[3]);
        Assert.Contains("kor loop try --id credit --changed", block[4]);
        Assert.Contains("it ran out at", M.Block(s!, now.AddHours(5)));

        var state = new ModuleState("KOR.Financials", now, new Records.FreshnessReport(Array.Empty<Records.Checked>(), new Dictionary<string, string?>(), false), Array.Empty<StartRecord>(),
            Array.Empty<StartRecord>(), Array.Empty<StartRecord>(), new ResumeChoice(null, "none", Array.Empty<ResumeRow>()), null, Array.Empty<StoredEvent>(), Array.Empty<string>());
        string Page(ModuleState x) => StartRender.Record(x, StartRender.HookBudget, true, "kor.exe", true);
        var with = Page(state with { Loops = new[] { s! } });
        Assert.Contains("\n" + string.Join('\n', block) + "\n", with);
        Assert.Equal(Page(state), string.Join('\n', with.Split('\n').Where(l => !l.StartsWith("OPEN LOOPS") && !block.Contains(l))));
        Assert.Contains("NOT READ - loop x", Page(state with { LoopsUnread = new[] { "loop x: broken" } }));
        var many = Page(state with { Loops = Enumerable.Range(0, 25).Select(i => s! with { Id = $"loop-{i:00}" }).ToArray() });
        Assert.True(many.Length <= StartRender.HookBudget);
        Assert.Equal(25, many.Split('\n').Count(l => l.StartsWith("LOOP loop-")));
    }
}

/// <summary>
/// The verbs with real files, a real git checkout and a real score: a loop of an app that adds up bills, from open to in. The program is a
/// word in a file, the score a script that reads it. The store is in memory. DOES NOT COVER: brain.Event (LoopLiveTests); the installed kor.exe.
/// </summary>
public sealed class LoopVerbTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kor-loop-").FullName;
    private readonly MemoryLoops _loops = new();
    public LoopVerbTests()
    {
        Git("init", "-q"); Git("config", "user.email", "t@example.com"); Git("config", "user.name", "t");
        Put("score.cmd", "@echo May bill, June bill\r\n@type score.txt\r\n");
        Put("score.txt", "SCORE 10 of 20\r\n");
        Put("april.txt", "the job set aside"); Put("april.cmd", "@echo SCORE 5 of 5\r\n");
        Commit();
    }
    public void Dispose()
    {
        foreach (var f in Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(_dir, true);
    }
    private string Git(params string[] args) => Capture.Git.Run(_dir, args)!.Trim();
    private void Put(string name, string text) => File.WriteAllText(Path.Combine(_dir, name), text);
    private void Commit() { Git("add", "-A"); Git("commit", "-q", "-m", "x"); }
    private (int Exit, string Said) Do(string line)
    {
        var (o, e) = (new StringWriter(), new StringWriter());
        var exit = new LoopCommand(_loops).Run(Enroll.EnrollCheck.SplitArgs(line).ToArray(), o, e, "s", _dir);
        return (exit, o.ToString() + e);
    }
    private string Ok(string line) { var (exit, said) = Do(line); Assert.True(exit == 0, line + ": " + said); return said; }
    private void No(string line, string says) { var (exit, said) = Do(line); Assert.Equal(1, exit); Assert.Contains(says, said); }
    private string HashOf(string name) => Records.Freshness.FileSha256(Path.Combine(_dir, name));
    private string Aside => HashOf("april.txt");
    private string Opening => $"open --id credit --kind \"a credit note is added to the total\" --command score.cmd --jobs May,June --pass 95% --set-aside {Aside} --module KOR.Financials";

    [Fact]
    public void ALoopOfAnAppThatReadsNoDrawingsRunsFromOpenToIn()
    {
        var opened = Ok(Opening);
        Assert.Contains("SCORE 10 of 20", opened);
        Assert.Contains("\n1 hour from now, preparation included; start with the cases you have; if it doesn't fit, make it smaller", opened);
        Put("CODEX-A-RESPONSE.md", "Two notes on one bill would pass.");
        Ok("attack --id credit --answer CODEX-A-RESPONSE.md --case \"two notes\"");
        Put("score.txt", "SCORE 12 of 21\r\n");
        No("try --id credit --changed \"a note is taken off\"", "\"two notes\" are not in the score");
        Put("score.cmd", "@echo May bill, June bill, two notes\r\n@type score.txt\r\n");
        No("try --id credit --changed \"a note is taken off\"", "say why it changed");
        Assert.Contains("SCORE 12 of 21, it was 10 of 21: kept", Ok("try --id credit --changed \"a note is taken off\" --score-changed \"Codex's case\""));
        Put("score.txt", "SCORE 11 of 21\r\n");
        No("try --id credit --changed \"tax first\"", "11 of 21 and what is kept scored 12 of 21: undo it in the code. The try is on record as undone");
        Assert.Equal((2, 1), (_loops.Find("credit").Loop!.Tries, _loops.Find("credit").Loop!.Kept));
        Put("score.txt", "SCORE 21 of 21\r\n");
        Ok("try --id credit --changed \"a note carries its own sign\"");
        Commit();
        No("prove --id credit --file score.txt --command april.cmd", "not the job that was set aside");
        Assert.Contains("scored 5 of 5", Ok("prove --id credit --file april.txt --command april.cmd"));
        Ok("whole --id credit --because \"bills with tax, the change is there\"");
        No("whole --id credit", "needs its reason");
        Ok("try --id credit --changed tidied");
        No("in --id credit --no-doubt", "before the last kept try");
        Put("march.txt", "another job");
        Ok("set-aside --id credit --hash " + HashOf("march.txt"));
        No("prove --id credit --file april.txt --command april.cmd", "opened once");
        Ok("prove --id credit --file march.txt --command april.cmd");
        Put("CODEX-B-RESPONSE.md", "# NO\n\nTax is rounded twice.");
        Assert.Contains("Codex says HOLD", Ok("codex --id credit --answer CODEX-B-RESPONSE.md --case \"tax rounded twice\""));
        No("in --id credit --no-doubt", "does not carry");
        No("in --id credit", "say every doubt");
        var block = Ok("show --module KOR.Financials");
        Assert.Contains("Codex HOLD, 1 HOLDs", block);
        Assert.Contains("went in: SCORE 21 of 21, 4 tries, 1 whole runs", Ok("in --id credit --doubt \"tax rounded twice | the bill's last line\""));
        Assert.Contains("no open loop", Ok("show"));
        No("try --id credit --changed more", "is over (it went in)");
    }

    [Theory]
    [InlineData("cmd /c echo SCORE 20 of 20", "names no file")]
    [InlineData("pwsh -Command SCORE score.cmd", "names no file")]
    [InlineData("none.cmd", "names no file")]
    [InlineData("fails.cmd", "failed (exit 3)")]
    [InlineData("silent.cmd", "it printed 0")]
    [InlineData("twice.cmd", "it printed 2")]
    [InlineData("over.cmd", "is not a score")]
    public void TheToolRunsTheScoreItself(string command, string says)
    {
        Put("fails.cmd", "@echo SCORE 20 of 20\r\n@exit /b 3\r\n"); Put("silent.cmd", "@echo May June all good\r\n");
        Put("twice.cmd", "@echo SCORE 1 of 2\r\n@echo SCORE 2 of 2\r\n"); Put("over.cmd", "@echo SCORE 3 of 2\r\n");
        No(Opening + " --score \"20 of 20\"", "never typed in");
        No(Opening.Replace("score.cmd", $"\"{command}\""), says);
        Assert.Contains("no open loop", Ok("show"));   // and nothing was kept
    }

    [Fact]
    public void AScoreThatTakesTooLongIsStopped()
    {
        Put("slow.cmd", "@ping -n 30 127.0.0.1 >nul\r\n@echo SCORE 1 of 1\r\n");
        var clock = Stopwatch.StartNew();
        var slow = LoopScore.Run("slow.cmd", _dir, TimeSpan.FromSeconds(1)).Why;
        foreach (var say in new[] { "was stopped", "saved pieces", "side by side", "open a loop, with its own --id, on a smaller set and run the full set once, at the end", "more than one kind of mistake" })
            Assert.Contains(say, slow);
        Assert.DoesNotContain("each try", slow);   // a try with fewer cases would be counted as a drop
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20));
    }

    /// <summary>The attack is any outside reader's (a real loop of 29 Dec could not put its own on record); GO or HOLD is still read only from Codex's file.</summary>
    [Fact]
    public void AnAttackIsTakenFromAnyFileThatIsThere()
    {
        Ok(Opening);
        Put("P3-SCORE-ATTACK.md", "Two notes on one bill would pass.");
        Put("empty.md", "");
        No("attack --id credit --answer empty.md", "with something in it");
        Assert.Equal(2, Do("attack --id credit --answer none.md").Item1);
        Assert.Contains("the attack is on record", Ok("attack --id credit --answer P3-SCORE-ATTACK.md"));
        No("codex --id credit --answer P3-SCORE-ATTACK.md", "CODEX-...-RESPONSE.md");
        Ok("try --id credit --changed \"a note is taken off\"");
    }

    /// <summary>The program ended, and one it started holds its output open: the wait for that ends too.</summary>
    [Fact]
    public void AScoreWhoseOutputIsHeldOpenIsNotWaitedForForEver()
    {
        Put("held.cmd", "@start /b /d %SystemRoot% ping -n 25 127.0.0.1\r\n@echo SCORE 1 of 1\r\n");
        var clock = Stopwatch.StartNew();
        Assert.Contains("holds its output", LoopScore.Run("held.cmd", _dir, TimeSpan.FromSeconds(3)).Why);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), $"{clock.Elapsed}");
    }

    [Fact]
    public void InWithAnotherNumberOfCasesIsJudgedOnThem()
    {
        Ok(Opening);
        Put("CODEX-A-RESPONSE.md", "Nothing.");
        Ok("attack --id credit --answer CODEX-A-RESPONSE.md");
        Put("score.txt", "SCORE 20 of 20\r\n");
        Ok("try --id credit --changed \"a note is taken off\"");
        Commit();
        Ok("prove --id credit --file april.txt --command april.cmd");
        Put("score.txt", "SCORE 20 of 30\r\n");
        No("in --id credit --no-doubt", "the score is 20 of 30 and the pass mark 95%");
        Put("score.txt", "SCORE 30 of 30\r\n");
        Assert.Contains("SCORE 30 of 30", Ok("in --id credit --no-doubt"));
    }

    [Fact]
    public void ALoopIsToldWhereItStandsPastItsClockAndOnlyTheLeadLetsItGoOn()
    {
        Ok(Opening);
        Put("CODEX-A-RESPONSE.md", "Nothing.");
        Ok("attack --id credit --answer CODEX-A-RESPONSE.md");
        Ok("try --id credit --changed \"a note is taken off\"");
        _loops.Now += TimeSpan.FromHours(5);
        No("try --id credit --changed \"tax first\"", "the clock ran out");
        Assert.Contains("it ran out at", Ok("show --id credit"));
        _loops.Role = "worker";
        No("rule --id credit --in --because \"what is left misleads nobody\"", "only the Framework lead");
        _loops.Role = "coordinator";
        Assert.Contains("is not proved", Ok("rule --id credit --in --because \"what is left misleads nobody\""));
        Ok("in --id credit --doubt \"half are wrong | the bill's last line\"");
    }

    /// <summary>A loop is the same for any app: nothing the tool says names one, or what one of them reads.</summary>
    [Fact]
    public void NoWordNamesAnApp()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Source())!, "..", "Kor.Operations.Framework", "Loop"));
        var words = string.Join("\n", Directory.GetFiles(root, "*.cs").SelectMany(File.ReadAllLines));
        Assert.Contains("kor loop", words);
        words = words.Replace("System.ComponentModel", "");
        foreach (var w in new[] { "draft", "drawing", "engineer", "model", "revit", "etabs", "slab", "building" }) Assert.DoesNotContain(w, words, StringComparison.OrdinalIgnoreCase);
        static string Source([System.Runtime.CompilerServices.CallerFilePath] string p = "") => p;
    }
}

/// <summary>brain.Event as the loop's store, inside a transaction that is always rolled back: no row is left.</summary>
[Collection(LiveDb.Name)]
public class LoopLiveTests
{
    [Fact]
    public void AnOldOpenLoopIsReadByItsRefAndIsOnTheStartPageOfItsModuleAndOfFramework()
    {
        using var db = BrainDb.OpenRolledBack();
        var (module, id) = ("zz-loop-" + Guid.NewGuid().ToString("N")[..8], "zz-" + Guid.NewGuid().ToString("N")[..8]);
        var store = new SqlLoopStore(db, "loop-test");
        var open = new LoopStep { Kind = "a credit note is added to the total", Command = "score.cmd", ScoreHash = new string('c', 64), Score = new(10, 20), Jobs = new[] { "May", "June" }, Pass = "95%", SetAside = new string('a', 64) };
        Assert.Null(store.Take(id, module, M.Open, open));
        using (var c = db.Command("INSERT brain.Event (Module, Kind, Actor) SELECT TOP (1100) @m, N'gate', N'loop test' FROM sys.all_objects"))
        {
            c.Parameters.AddWithValue("@m", module);
            Assert.Equal(1100, c.ExecuteNonQuery());
        }
        Assert.Contains("there already", store.Take(id, "other", M.Open, open));
        Assert.Contains("Codex attacks", store.Take(id, "other", M.Kept, new() { Changed = "x" }));
        Assert.Contains("password", store.Take(id, module, M.Attack, new() { Answer = "Password=hunter2hunter2" }));
        Assert.Null(store.Take(id, "other", M.Attack, new() { Answer = "A" }));
        var (s, now) = store.Find(id);
        Assert.Equal((module, true, 10), (s!.Module, s.Attacked, s.Score.Right));
        Assert.True((now - DateTimeOffset.Now).Duration() < TimeSpan.FromMinutes(5));

        Assert.Equal(id, Assert.Single(store.Open(module).Loops).Id);
        var clock = Stopwatch.StartNew();
        Assert.Contains(store.Open("Framework").Loops, l => l.Id == id);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"every module's open loops took {clock.Elapsed.TotalSeconds:0.0} s");
        var page = ModuleState.Load(db, module, new ModuleState.Start(null, "startup"));
        Assert.Equal(id, Assert.Single(page.Loops).Id);

        // a step nobody can read names its loop, and the others are still listed, by the verb and on the page
        BrainStore.Insert(new BrainEvent(module, "gate", null, null, "loop:zz-broken", M.Open, "{ not json", "loop test"), db);
        var (o, err) = (new StringWriter(), new StringWriter());
        Assert.Equal(0, new LoopCommand(store).Run(new[] { "show", "--module", module }, o, err, null, "."));
        Assert.Contains("LOOP " + id, o.ToString());
        Assert.Contains("loop zz-broken: brain.Event #", o.ToString());
        page = ModuleState.Load(db, module, new ModuleState.Start(null, "startup"));
        Assert.Equal(id, Assert.Single(page.Loops).Id);
        Assert.Contains("LOOP " + id, StartRender.Record(page, null, "kor.exe"));
        Assert.Contains("loop zz-broken: brain.Event #", StartRender.Record(page, null, "kor.exe"));

        Assert.Null(store.Take(id, module, M.RuleStop, new() { Role = "coordinator", Because = "the test is over" }));
        Assert.Empty(store.Open(module).Loops);
        Assert.Equal("rule-stop", store.Find(id).Loop!.Closed);
    }
}
