using Kor.Operations.Framework.Loop;
using Xunit;
using M = Kor.Operations.Framework.Loop.LoopMachine;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Two real loops of 29 Dec 2026, as data, through the same state machine: where the tool would have stopped them, and the judging of
/// each stop. A stop is cured the way the refusal asks, so that the next one shows, and the loop goes on as it did.
/// SOURCES: the clip loop's own log (LOOP-CLIP.md), Framework lanes/2026-12-29/CLOCK.md, the CODEX-CLIP and CODEX-PART-B answers' first
/// lines and file times, the product repo's commit times. A right count is the sum over the log's six sets. NOT KNOWN, and so held at
/// the last count: the score of the clip's mends after 13:24; all of part B's, which had none; the minutes of the whole runs.
/// A rule is not loosened to let an old loop pass. DOES NOT COVER: tries nobody wrote down.
/// </summary>
public class LoopReplayTests(Xunit.Abstractions.ITestOutputHelper said)
{
    private sealed record Real(string At, string Verb, LoopStep Step, string? Stop = null, string? Judged = null, params (string Verb, LoopStep Step)[] Cure);
    private const string H = "score";
    private static DateTimeOffset At(string t) => new DateTimeOffset(2026, 12, 29, 0, 0, 0, TimeSpan.FromHours(-7)) + TimeSpan.Parse(t);
    private static LoopStep Try(string changed, int right, int of) => new() { Changed = changed, Score = new(right, of), ScoreHash = H };
    private static LoopStep Hold(params string[] cases) => new() { Says = "HOLD", Cases = cases };
    private static readonly LoopStep Lead = new() { Role = "coordinator", Because = "the lead's ruling" }, Attack = new() { Answer = "Codex" };
    private static LoopStep Opening(string kind, int right, int of, string pass) => new()
        { Kind = kind, Command = "score", ScoreHash = H, Score = new(right, of), Jobs = new[] { "one", "two" }, Pass = pass, SetAside = new string('a', 64) };

    private static readonly Real[] Clip =
    {
        new("00:47", M.Open, Opening("a fill shown through a clip is kept by its whole box", 0, 193, "95%") with { SetAside = null }, "set one job aside",
            "RIGHT: the job was picked at 01:48, after eight tries", (M.Open, Opening("a fill shown through a clip is kept by its whole box", 0, 193, "95%"))),
        new("00:49", M.Kept, Try("1: a clip of one ring", 123, 193), "Codex attacks the score",
            "RIGHT: Codex first looked at 12:49 and said NO: 9 of 48 walls it sampled were the wrong material, which the score could not see; five hours of mending followed",
            (M.Attack, Attack), (M.Kept, Try("1: a clip of one ring", 123, 193))),
        new("00:51", M.Kept, Try("2: every ring of the clip", 176, 193)),
        new("00:56", M.Undone, Try("3: a ring that is a wall", 175, 193)),
        new("00:58", M.Kept, Try("4: judged by its four main corners", 175, 193), "it scored 175 of 193 and what is kept scored 176",
            "RIGHT: it made 31077 p17:338 wrong, and that one is still wrong in the last list (t10full-31077.txt)", (M.Undone, Try("4", 175, 193))),
        new("01:04", M.Undone, Try("5: a ring thinner than the thinnest wall", 168, 193)),
        new("01:06", M.Kept, Try("6: a shorter ring beside a wall", 170, 193), "it scored 170 of 193 and what is kept scored 176",
            "RIGHT: half of the failed try 5 was left in, so the code stood six under its best until 01:11", (M.Undone, Try("6", 170, 193))),
        new("01:08", M.Undone, Try("7: a ring that is a column", 170, 193)),
        new("01:11", M.Kept, Try("8: each pier linked to its own ring", 179, 193)),
        new("01:58", M.Undone, Try("9: a wall ring as its true rectangle", 174, 193), "the clock ran out",
            "RIGHT by the limit: 1 h 11 min after it was opened. It costs a ruling: try 10, four minutes later, was a good one", (M.RuleIn, Lead), (M.Undone, Try("9: a wall ring as its true rectangle", 174, 193))),
        new("02:02", M.Kept, Try("10: a rectangle to the middle of each mitred end", 180, 193)),
        new("02:36", M.Prove, new() { SetAside = new string('a', 64), Score = new(5, 5) }),   // under the mark, which the ruling lifts
        new("13:24", M.Codex, Hold("ended clip", "W and W*", "dogleg", "wood walls")),
        new("15:18", M.Kept, Try("the mends of 13:42 to 15:18", 180, 193) with { Missing = new[] { "dogleg" } }, "are not in the score",
            "RIGHT: Codex's second round, 26 min, found the dogleg of its first still neither mended nor marked", (M.Kept, Try("the mends", 180, 193))),
        new("16:30", M.Codex, Hold("437 sq ft on L4", "painted opening", "overlapping rings", "95% overlap")),
        new("16:38", M.Whole, new() { Because = "the jobs it touches" }),
        new("17:18", M.Kept, Try("the floor rules come out", 180, 193), "no more case by case",
            "RIGHT: two more HOLDs followed, at 18:50 and 19:05, both on a report that falls silent about floor left out", (M.Places, new() { TestName = "every place" }), (M.Kept, Try("the floor rules come out", 180, 193))),
        new("17:27", M.Whole, new(), "needs its reason", "RIGHT: five rounds, about 97 min, where the clock's own page says one", (M.Whole, new() { Because = "said" })),
        new("18:14", M.Kept, Try("floor left out is said", 180, 193)),
        new("18:50", M.Codex, Hold("two floors over one gap")),
        new("18:51", M.RuleIn, Lead),
        new("18:55", M.Kept, Try("measured against the floors joined", 180, 193)),
        new("19:05", M.Codex, Hold("a 26 sq ft strip")),
    };

    private static readonly Real[] PartB =
    {
        new("15:21", M.Open, new() { Kind = "a file, folder or record is taken for another" }, "at least 2 jobs",
            "RIGHT: it had no score, no pass mark and no job set aside; four rounds of Codex were its only score", (M.Open, Opening("a file, folder or record is taken for another", 0, 10, "100%"))),
        new("15:21", M.Kept, Try("F01, F09", 2, 10), "Codex attacks the score",
            "RIGHT: Codex's first round found F02 to F05 still silent by inputs nobody had asked for before the mend", (M.Attack, Attack), (M.Kept, Try("F01, F09", 2, 10))),
        new("15:31", M.Kept, Try("F02", 3, 10)), new("15:33", M.Kept, Try("F03", 4, 10)), new("15:34", M.Kept, Try("F04", 5, 10)), new("15:35", M.Kept, Try("F05", 6, 10)),
        new("15:36", M.Kept, Try("F10", 7, 10)), new("15:39", M.Kept, Try("F11, F14", 9, 10)), new("15:53", M.Kept, Try("F08", 10, 10)),
        new("16:30", M.Codex, Hold("F02", "F03", "F04", "F05"), "the clock ran out",
            "RIGHT: 1 h 09 min after it was opened; three more rounds of Codex followed, and the lead ruled only at 18:12", (M.RuleIn, Lead), (M.Codex, Hold("F02", "F03", "F04", "F05"))),
        new("16:51", M.Kept, Try("the kind and not the case", 10, 10)),
        new("17:08", M.Codex, Hold("F03 wrong document", "F03 later read", "F05 two runs")),
        new("17:16", M.Kept, Try("F03 to F05 again, by kind", 10, 10), "no more case by case",
            "RIGHT: the third HOLD, 17:33, found the same two kinds the second had", (M.Places, new() { TestName = "every place" }), (M.Kept, Try("F03 to F05 again", 10, 10))),
        new("17:33", M.Codex, Hold("wrong starting document", "same union")),
        new("17:42", M.Kept, Try("only what it opened itself", 10, 10)),
        new("18:10", M.Codex, Hold("reuse")),
        new("18:12", M.RuleIn, Lead),
        new("18:41", M.Kept, Try("reuse is refused", 10, 10)),
        new("18:42", M.In, new() { Doubts = new[] { "reuse is refused | the refusal's own words" }, Score = new(10, 10), ScoreHash = H }),   // ruled in at 18:12; the minute it went in is not known
    };

    private static List<string> Replay(Real[] loop)
    {
        LoopState? s = null;
        var stops = new List<string>();
        foreach (var r in loop)
        {
            var why = M.Refuses(s, r.Verb, r.Step, At(r.At));
            if (why is not null) stops.Add($"{r.At} {r.Verb}: {why}");
            Assert.True(r.Stop is null ? why is null : why?.Contains(r.Stop) == true, $"{r.At} {r.Verb}: {why ?? "let through"}");
            Assert.True(r.Stop is null || r.Judged!.StartsWith("RIGHT"), "a good step is refused: " + r.At);
            foreach (var (verb, step) in r.Stop is null ? new[] { (r.Verb, r.Step) } : r.Cure)
            {
                Assert.Null(M.Refuses(s, verb, step, At(r.At)));
                s = M.After(s, "replay", "m", new(At(r.At), verb, step));
            }
        }
        return stops;
    }

    [Fact] public void TheClipLoopIsStoppedEightTimes() => Assert.Equal(8, Replay(Clip).Count);
    /// <summary>What kor loop show prints for the clip loop as it stood after its eighth try, its stops cured.</summary>
    [Fact]
    public void ShowPrintsTheClipLoop()
    {
        var store = new MemoryLoops();
        foreach (var r in Clip.TakeWhile(r => r.At != "01:58"))
            foreach (var (verb, step) in r.Stop is null ? new[] { (r.Verb, r.Step) } : r.Cure)
            {
                store.Now = At(r.At);
                Assert.Null(store.Take("clip", "KOR.Drafter", verb, step));
            }
        store.Now = At("01:15");
        var (o, e) = (new StringWriter(), new StringWriter());
        Assert.Equal(0, new LoopCommand(store).Run(new[] { "show" }, o, e, null, "."));
        said.WriteLine(o.ToString());
        Assert.Contains("score: 179 of 193; pass mark 95%, that is 184\n", o.ToString());
        Assert.Contains("8 tries, 3 kept", o.ToString());
        Assert.Contains("time left: 0 h 32 min", o.ToString());
    }

    [Fact] public void PartBIsStoppedFourTimes() => Assert.Equal(4, Replay(PartB).Count);
}
