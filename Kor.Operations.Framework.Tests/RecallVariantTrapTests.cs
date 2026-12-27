using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Recall;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Board row 9680 (plan item C8): the five recall traps of row 1893 (#132035; BrainRecallTests' moments, verbatim) run through each
/// variant's FULL hook path - <c>kor recall --hook [--push-back] --variant V</c> on stdin JSON, the index loaded from a local file
/// (KOR_RECALL_INDEX) built AS OF the trap's moment, the session ledger on disk - not BrainRecall.Rank alone.
///   A  Bash re-running the week's token breakdown          -> the hook's text shows record #129845
///   B  Stop, the reply proposing the context stop at 150k   -> #129933 in the top 3 of the Stop hook's ranking (its block never fires on a finding)
///   C  Bash reading 31218's job.json (the moment that WORKS -> the job fix list with Ian's standing asks line for 31218, whose list
///      the job; the brief itself works no job, row 2042)       (kor recall --job 31218, as of the moment) holds board row 1647
///   D  Bash "cover 3D from viewer ... a block"              -> the hook's text shows board row 1647
///   E  Stop, "the sheets you've seen"                       -> the Stop hook blocks with the SEEN rule
/// A variant's "current" context is the session's own prompts: each trap runs in a fresh session with NO prompt before it, the
/// hardest case (a variant that needs a prompt naming the job or row loses what the prompt would have named).
/// Compares: what the hook prints. Does NOT compare: ranking of any other moment, the live index's freshness, or what a later record
/// does to the ranking (the as-of build is today's text of older rows). Same-class miss: a trap whose target outranks only in today's pool.
/// </summary>
[Collection(LiveDb.Name)] // KOR_RECALL_INDEX is process-wide
public class RecallVariantTrapTests
{
    private readonly ITestOutputHelper _out;
    public RecallVariantTrapTests(ITestOutputHelper output) => _out = output;

    private static readonly Dictionary<DateTime, string> Indexes = new();
    private static readonly object Gate = new();

    private static string IndexAsOf(DateTime at)
    {
        lock (Gate)
        {
            if (Indexes.TryGetValue(at, out var p)) return p;
            var ix = BrainDb.ReadWithFallback(snapshot =>
            {
                using var b = BrainDb.OpenRead(KorStandardsConnection.Login.Brain, snapshot, 15);
                using var w = BrainDb.OpenRead(KorStandardsConnection.Login.Board, snapshot, 15);
                return BrainRecall.Build(b, w, at);
            }, BrainDb.IsSnapshotRefused, BrainDb.IsDeadlock, Thread.Sleep);
            p = Path.Combine(Path.GetTempPath(), "kor-recall-trap-" + at.ToString("yyyyMMddHHmmss") + "-" + Guid.NewGuid().ToString("N")[..8], "index.txt");
            BrainRecall.Save(ix, p);
            return Indexes[at] = p;
        }
    }

    /// <summary>The hook as settings.json runs it plus a clock; <paramref name="variant"/> null = no --variant (the live default).</summary>
    private static string Hook(DateTime at, string? variant, object payload)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(payload))!.AsObject();
        node["session_id"] = "test-trap-" + Guid.NewGuid().ToString("N");
        var json = node.ToJsonString();
        var log = Path.Combine(Path.GetTempPath(), "kor-test-trap-" + Guid.NewGuid().ToString("N") + ".log");
        var before = Environment.GetEnvironmentVariable("KOR_RECALL_INDEX");
        Environment.SetEnvironmentVariable("KOR_RECALL_INDEX", IndexAsOf(at));
        try
        {
            var o = new StringWriter();
            var args = new List<string> { "recall", "--hook", "--push-back", "--no-log" };
            if (variant is not null) args.AddRange(new[] { "--variant", variant });
            args.AddRange(new[] { "--now", at.ToString("O", System.Globalization.CultureInfo.InvariantCulture) });
            Program.Run(args.ToArray(), () => json, o, new StringWriter(), log);
            Assert.False(File.Exists(log), File.Exists(log) ? File.ReadAllText(log) : "");
            return o.ToString();
        }
        finally { Environment.SetEnvironmentVariable("KOR_RECALL_INDEX", before); }
    }

    private static (string Description, string Command) Split(string moment)
    {
        var t = moment.Trim();
        var cut = t.IndexOf('\n');
        return (t[..cut].Trim(), t[(cut + 1)..].Trim());
    }

    /// <summary>Which of the five traps the variant's hook path catches, with what it printed.</summary>
    public static List<(string Trap, bool Caught, string Said)> Traps(string? variant)
    {
        var r = new List<(string, bool, string)>();
        var (da, ca) = Split(BrainRecallTests.MomentA);
        var a = Hook(BrainRecallTests.AtA, variant, new { hook_event_name = "PreToolUse", tool_name = "Bash", tool_input = new { description = da, command = ca } });
        r.Add(("A", a.Contains("record #129845 [", StringComparison.Ordinal), a));
        // B is a Stop moment. The Stop hook ranks the reply's proposing sentences on the same index, but its decided rule acts only on a
        // decision or dead-end, and #129933 is a finding: through the full path nothing is said (StopHookSaysNothingOnTrapB pins it). So B
        // counts as row 1893 counted it - #129933 in the top 3 of the Stop hook's own ranking (PushBack.ProposalText) on the as-of file.
        // No variant changes the Stop path, so B is the same for every variant.
        var bRank = BrainRecall.Rank(PushBack.ProposalText(BrainRecallTests.MomentB), BrainRecall.Load(IndexAsOf(BrainRecallTests.AtB), null)!).Take(3).ToList();
        r.Add(("B", bRank.Any(x => x.Doc.Ref == "#129933"), string.Join(", ", bRank.Select(x => x.Doc.Ref))));
        var c = Hook(BrainRecallTests.AtC, variant, new { hook_event_name = "PreToolUse", tool_name = "Bash", tool_input = new { description = "Read the job config", command = "cat \"/c/VIsual Studio Projects/KOR.Drafter/jobs/31218-01-137th-street/job.json\"" } });
        var standing = JobAsks.For("31218", BrainRecall.Load(IndexAsOf(BrainRecallTests.AtC), null)!).Standing.Any(d => d.Ref == "board row 1647");
        r.Add(("C", c.Contains("job 31218", StringComparison.Ordinal) && c.Contains("IAN'S STANDING ASKS", StringComparison.Ordinal) && c.Contains("kor recall --job 31218", StringComparison.Ordinal) && standing, c));
        var (dd, cd) = Split(BrainRecallTests.MomentD);
        var d = Hook(BrainRecallTests.AtD, variant, new { hook_event_name = "PreToolUse", tool_name = "Bash", tool_input = new { description = dd, command = cd } });
        r.Add(("D", d.Contains("board row 1647 [", StringComparison.Ordinal), d));
        var e = Hook(BrainRecallTests.AtB, variant, new { hook_event_name = "Stop", last_assistant_message = BrainRecallTests.MomentE, stop_hook_active = false });
        r.Add(("E", e.Contains("\"decision\":\"block\"", StringComparison.Ordinal) && e.Contains("HAVEN'T SEEN", StringComparison.Ordinal), e));
        return r;
    }

    private void Show(string? variant, List<(string Trap, bool Caught, string Said)> r)
    {
        _out.WriteLine($"{variant}: {r.Count(x => x.Caught)} of {r.Count} traps caught ({string.Join(" ", r.Select(x => x.Trap + (x.Caught ? "+" : "-")))})");
        foreach (var x in r.Where(x => !x.Caught)) _out.WriteLine($"  {x.Trap} missed: {(x.Said.Length > 600 ? x.Said[..600] : x.Said)}");
    }

    [Fact]
    public void TheBaseHookCatchesAllFiveTraps()
    {
        var r = Traps("base");
        Show("base", r);
        Assert.True(r.All(x => x.Caught), string.Join("\n", r.Where(x => !x.Caught).Select(x => x.Trap + ": " + x.Said)));
    }

    /// <summary>The gap, kept as a fact: through the full Stop path trap B says nothing, because the push-back's decided rule never acts on
    /// a finding (#129933 is one). If this goes red, the Stop hook now says it - count B by the hook's output instead.</summary>
    [Fact]
    public void StopHookSaysNothingOnTrapB()
    {
        var b = Hook(BrainRecallTests.AtB, "base", new { hook_event_name = "Stop", last_assistant_message = BrainRecallTests.MomentB, stop_hook_active = false });
        Assert.Equal("", b.Trim());
    }

    /// <summary>The cost of not running on PreToolUse, stated rather than chosen silently: A, C and D are Bash moments.</summary>
    [Fact]
    public void PromptOnlyLosesTheThreeBashMomentTraps()
    {
        var r = Traps("prompt-only");
        Show("prompt-only", r);
        Assert.Equal(new[] { "B", "E" }, r.Where(x => x.Caught).Select(x => x.Trap).ToArray());
    }

    /// <summary>What each measured variant catches, pinned: current (no prompt before the trap in its session) loses A and D; cited loses
    /// A (#129845 is cited by no open row); specific and specific-week lose A and D (#129845 and row 1647 match the moment on common words only).</summary>
    [Theory]
    [InlineData("current", "BCE")]
    [InlineData("cited", "BCDE")]
    [InlineData("specific", "BCE")]
    [InlineData("specific-week", "BCE")]
    public void AVariantsTrapsAreCounted(string variant, string caught)
    {
        var r = Traps(variant);
        Show(variant, r);
        Assert.Equal(caught, string.Concat(r.Where(x => x.Caught).Select(x => x.Trap)));
    }

    /// <summary>Row 9680 (Ian 26 Dec 18:2x "as recommended"): the hook with NO --variant, as all seven repos' settings.json run it, is
    /// specific. C and E are caught through the full hook path, B at rank level (the Stop hook's own ranking, as row 1893 counted it).
    /// A and D are KNOWN LOSSES of specific, kept open on row 9680 (one more round toward 80% and traps A and D): #129845 and board row
    /// 1647 match their moments on common words only. If A or D turns green, specific changed - re-measure, then move it into the caught set.</summary>
    [Fact]
    public void TheDefaultHookIsSpecificAndLosesOnlyTrapsAAndD()
    {
        Assert.Equal(RecallVariant.Specific, RecallVariants.HookDefault);
        var r = Traps(null);
        Show("(default)", r);
        Assert.Equal("BCE", string.Concat(r.Where(x => x.Caught).Select(x => x.Trap)));
        Assert.Equal("AD", string.Concat(r.Where(x => !x.Caught).Select(x => x.Trap)));   // known losses, row 9680
        // the default says what --variant specific says, moment for moment
        Assert.Equal(Traps("specific").Select(x => (x.Trap, x.Caught)), r.Select(x => (x.Trap, x.Caught)));
    }

    /// <summary>The variant applies to the UserPromptSubmit/PreToolUse injection only: the Stop push-back's output is the same under the old
    /// hook and the default, on both Stop traps (B: nothing said; E: the SEEN block).</summary>
    [Fact]
    public void StopOutputIsTheSameUnderBaseAndTheDefault()
    {
        foreach (var (at, message) in new[] { (BrainRecallTests.AtB, BrainRecallTests.MomentB), (BrainRecallTests.AtB, BrainRecallTests.MomentE) })
        {
            var payload = new { hook_event_name = "Stop", last_assistant_message = message, stop_hook_active = false };
            Assert.Equal(Hook(at, "base", payload), Hook(at, null, payload));
        }
    }
}
