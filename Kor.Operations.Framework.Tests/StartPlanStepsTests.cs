using System.Reflection;
using System.Runtime.ExceptionServices;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Start;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>Pure plan parsing, board tails, cache identities and option validation on invented data. Reflection keeps
/// the original test-first contract executable against its base. Does not prove live row existence or installed hooks;
/// a missing plan hook can still omit the entire tail without these tests noticing.</summary>
public class StartPlanStepsTests
{
    private const string Spec = "docs/sample.md#Steps";
    private static readonly DateTime Now = new(2026, 1, 2, 3, 4, 0);
    private const string Advice = "A step with no row is worked by nobody: add its row to the board, or name the row in the step.";

    private static object Call(Type type, string method, params object?[] args)
    {
        var m = type.GetMethods().SingleOrDefault(x => x.Name == method && x.GetParameters().Length == args.Length);
        Assert.True(m is not null, $"Missing {type.Name}.{method}/{args.Length}");
        try { return m!.Invoke(null, args)!; }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    }

    private static IReadOnlyList<string> Load(string[] specs, Func<string, string>? reader,
        Func<IReadOnlyList<int>, IReadOnlySet<int>>? query = null, string? dir = null)
    {
        var type = typeof(BoardState).Assembly.GetType("Kor.Operations.Framework.Start.PlanSteps");
        Assert.True(type is not null, "Missing PlanSteps reader");
        return (IReadOnlyList<string>)Call(type!, "Load", specs, dir,
            query ?? (_ => new HashSet<int>()), reader);
    }

    private static IReadOnlyList<string> Lines(string markdown, params int[] exists) =>
        Load(new[] { Spec }, _ => markdown, _ => exists.ToHashSet());

    private static BoardState State(string owner = "Sample") => new(new[] { owner },
        new[] { new BoardRow(7, owner, "open", null, "sample work", "sample proof", null, null, "1 hour") },
        owner == "Framework", Array.Empty<OwedRow>(), "live", Array.Empty<GuardRow>(), "live");

    private static BoardState WithLines(BoardState state, IReadOnlyList<string> lines)
    {
        var property = typeof(BoardState).GetProperty("PlanLines");
        Assert.True(property is not null, "Missing BoardState.PlanLines");
        property!.SetValue(state, lines);
        return state;
    }

    [Fact]
    public void SixStepsListExactlyTheThreeUnrepresentedUnfinishedSteps()
    {
        var lines = Lines("""
            ## Steps, in order
            1. **Existing** row 10
            2. **Either** rows 11, 12
            3. **Missing** row 13
            4. **Unassigned**
            5. **Finished** DONE
            4a. **Extra**
            """, 10, 12);
        Assert.Equal($"PLAN STEPS WITH NO BOARD ROW - docs/sample.md \"Steps, in order\": 3 \"Missing\", 4 \"Unassigned\", 4a \"Extra\" (3 of 6 steps). {Advice}", Assert.Single(lines));
    }

    [Fact]
    public void ThirdLineAndCommaAndAndNamesAreOneQueryAcrossAllPlans()
    {
        var calls = 0;
        var lines = Load(new[] { Spec, "docs/second.md#Steps" }, path => path == "docs/sample.md"
            ? "## Steps\n1. **Third**\ncontinuation\nrows 10, 11 and 12\n2. **Other numbers** review 22 #123456"
            : "## Steps\n1. **Second** Rows 12, 14", ids =>
            {
                calls++;
                Assert.Equal(new[] { 10, 11, 12, 14 }, ids.Order().ToArray());
                return new HashSet<int> { 11, 14 };
            });
        Assert.Equal(1, calls);
        Assert.Contains("2 \"Other numbers\" (1 of 2 steps)", Assert.Single(lines));
    }

    [Theory]
    [InlineData("arrow 5")]
    [InlineData("narrow 12")]
    public void RowMustBeAWholeWord(string text)
    {
        Assert.Contains("1 \"Visible\"", Assert.Single(Lines($"## Steps\n1. **Visible** {text}", 5, 12)));
    }

    [Fact]
    public void HeadingPrefixSelectsOnlyItsOwnSection()
    {
        var line = Assert.Single(Load(new[] { "docs/sample.md#Chosen first" }, _ =>
            "## Other\n1. **Wrong before**\n## Chosen first words\n1. **Right**\n### Detail\nmore\n## Next\n1. **Wrong after**"));
        Assert.Contains("\"Chosen first words\": 1 \"Right\" (1 of 1 steps)", line);
        Assert.DoesNotContain("Wrong", line);
    }

    [Fact]
    public void IndentationAndYearAtLineStartFollowTheLiteralStepGrammar()
    {
        var line = Assert.Single(Lines("## Steps\n 1. **One**\nprose 2026. is not a step\n2026. **Year at line start**\n   2a. **Three spaces**\n    3. four spaces is continuation"));
        Assert.Contains("1 \"One\", 2026 \"Year at line start\", 2a \"Three spaces\" (3 of 3 steps)", line);
    }

    [Fact]
    public void DoneIsUppercaseWholeWordAndOnlyOnFirstLine()
    {
        var line = Assert.Single(Lines("## Steps\n1. **Hidden** DONE\n2. **Lower** done\n3. **Undone** undone\n4. **Condition** done-when\n5. **Later**\nDONE\n6. **Prefix** UNDONE"));
        Assert.DoesNotContain("Hidden", line);
        Assert.Contains("2 \"Lower\", 3 \"Undone\", 4 \"Condition\", 5 \"Later\", 6 \"Prefix\" (5 of 6 steps)", line);
    }

    [Fact]
    public void TitleUsesFirstBoldRunAnywhereElseFirstSixtyCharacters()
    {
        var plain = new string('x', 75);
        var line = Assert.Single(Lines($"## Steps\n1. preamble\n**First bold** and **Second bold**\n2. {plain}"));
        Assert.Contains($"1 \"First bold\", 2 \"{new string('x', 60)}\"", line);
        Assert.DoesNotContain("Second bold", line);
    }

    [Fact]
    public void RepresentedOrFinishedPlansAddNoLineAndNoPlansReadNothing()
    {
        Assert.Empty(Lines("## Steps\n1. **Existing** row 10\n2. **Finished** DONE", 10));
        Assert.Empty(Load(Array.Empty<string>(), _ => throw new InvalidOperationException("unexpected file read"),
            _ => throw new InvalidOperationException("unexpected query")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PlanReadsStartNoGitProcessEvenOutsideARepo(bool inRepo)
    {
        var root = Path.Combine(Path.GetTempPath(), "kor-plan-no-git-" + Guid.NewGuid().ToString("N"));
        var docs = Path.Combine(root, "docs");
        Directory.CreateDirectory(docs);
        if (inRepo) Directory.CreateDirectory(Path.Combine(root, ".git"));
        File.WriteAllText(Path.Combine(docs, "sample.md"), "## Steps\n1. **Working tree**");
        var calls = 0;
        var old = Git.TestRunner.Value;
        Git.TestRunner.Value = (_, _, _) => { calls++; return new Git.Result(null, null, true); };
        try
        {
            var line = Assert.Single(Load(new[] { Spec }, null, dir: docs));
            Assert.Equal(0, calls);
            if (inRepo) Assert.Contains("1 \"Working tree\"", line);
            else Assert.Equal($"!! PLAN NOT READ: {Spec} (start folder is not in a repo)", line);
        }
        finally
        {
            Git.TestRunner.Value = old;
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("missing", "file missing")]
    [InlineData("large", "file too large")]
    [InlineData("heading", "heading not found")]
    [InlineData("empty", "no numbered steps")]
    [InlineData("query", "row query failed")]
    public void FailureIsOneShortLineAndLeavesTheBoardIntact(string failure, string why)
    {
        string Read(string _) => failure switch
        {
            "missing" => throw new IOException("file missing"),
            "large" => throw new IOException("file too large"),
            "heading" => "## Other\n1. sample",
            "empty" => "## Steps\njust prose",
            _ => "## Steps\n1. sample row 99"
        };
        var lines = Load(new[] { Spec }, Read, _ => failure == "query"
            ? throw new InvalidOperationException("sample unavailable") : new HashSet<int>());
        var line = Assert.Single(lines);
        Assert.StartsWith($"!! PLAN NOT READ: {Spec} (", line);
        Assert.Contains(why, line);
        Assert.DoesNotContain("at HEAD", line);
        Assert.DoesNotContain('\n', line);
        Assert.True(line.Length < 250);
        var before = BoardRender.Render(State(), Now, null, "cmd");
        Assert.Equal(before + "\n" + line, BoardRender.Render(WithLines(State(), lines), Now, null, "cmd"));
    }

    [Fact]
    public void LongLineKeepsNumbersDropsTitlesFromTheEndAndCountsThem()
    {
        var lines = Lines("## Steps\n" + string.Join("\n", Enumerable.Range(1, 8).Select(n => $"{n}. **Title{n}-{new string('x', 100)}**")));
        var line = Assert.Single(lines);
        Assert.True(line.Length <= 700, line);
        Assert.Contains("1 \"Title1-", line);
        Assert.DoesNotContain("Title8", line);
        Assert.Matches(@"[1-8] titles dropped", line);
        foreach (var n in Enumerable.Range(1, 8)) Assert.Matches($@"(?:: |, ){n}(?: |,| \()", line);
        Assert.Contains("(8 of 8 steps)", line);
    }

    [Theory]
    [InlineData("Sample", false)]
    [InlineData("Framework", false)]
    [InlineData("Framework", true)]
    public void TailIsOrderedAfterGuardsAndSurvivesCompactForAnyOwner(string owner, bool compact)
    {
        var lines = Load(new[] { Spec, "docs/second.md#Steps" }, p => $"## Steps\n1. **{p}**");
        var state = State(owner) with { Guards = new[] { new GuardRow("sample guard", 2, 1) } };
        var text = BoardRender.Render(WithLines(state, lines), Now, compact ? 100 : null, "cmd");
        Assert.EndsWith(string.Join("\n", lines), text);
        Assert.Equal(2, lines.Count);
        if (owner == "Framework") Assert.True(text.IndexOf("GUARDS", StringComparison.Ordinal) < text.IndexOf(lines[0], StringComparison.Ordinal));
        if (compact) Assert.Contains("COMPACT (", text);
    }

    [Fact]
    public void NoPlanIsByteIdenticalToTheBaseRenderer()
    {
        // Pinned before touching the renderer; passes on 4dd413dd.
        const string golden = "THE BOARD (source of truth) - KorStandards oversight.vw_Board, Owner 'Sample', read 2026-01-02 03:04\n" +
            "1 open row(s). THE GOAL IS NONE (Ian, 2 Nov): this is YOUR board - add every new item as a row, cross a row off (done, with evidence) the moment it is finished, and change a row on the board, never only in chat. A new row needs What (goal), DoneWhen and Budget (time, runs, what it may read) - the board refuses one without a Budget (F2, 2 Nov).\n" +
            "- row 7 [open] sample work\n    done when: sample proof\n    budget: 1 hour";
        Assert.Equal(golden, BoardRender.Render(State(), Now, null, "cmd"));
    }

    [Fact]
    public void PlanWiringHasItsOwnCacheIncludingOrderAndPunctuation()
    {
        string Key(params string[] specs) => (string)Call(typeof(BoardRender), "CachePart", null, false, specs);
        Assert.Equal("board", Key());
        var a = Key(Spec);
        var b = Key("docs/other.md#Steps");
        Assert.NotEqual("board", a);
        Assert.NotEqual(a, b);
        Assert.NotEqual(Key(Spec, "docs/other.md#Steps"), Key("docs/other.md#Steps", Spec));
        Assert.NotEqual(Key("docs/a.md#A B"), Key("docs/a.md#A#B"));
        var dir = Path.Combine(Path.GetTempPath(), "kor-plan-cache-" + Guid.NewGuid().ToString("N"));
        var first = StartCache.PathFor(dir, "Sample", a, true);
        try
        {
            StartCache.Save(first, "first wiring plan line");
            var fallback = StartPart.Run(() => throw new IOException("sample offline"), StartCache.PathFor(dir, "Sample", b, true),
                null, TimeSpan.FromSeconds(2), "by hand", () => Now);
            Assert.DoesNotContain("first wiring plan line", fallback.Text);
            Assert.Contains("No cached render", fallback.Text);
        }
        finally { File.Delete(first); if (Directory.Exists(dir)) Directory.Delete(dir); }
    }

    [Theory]
    [InlineData("record")]
    [InlineData("state")]
    [InlineData("memory")]
    [InlineData("records")]
    public void OtherPartsRefusePlansBeforeAnyReadAndPrintNothing(string part)
    {
        var args = new[] { "start", "--module", "Sample", "--part", part, "--plan", Spec };
        Assert.Equal(new[] { Spec }, Program.Options.Parse(args).All("--plan")); // base must not run a writing verb
        var output = new StringWriter();
        var error = new StringWriter();
        Assert.Equal(1, Program.Run(args, output, error));
        Assert.Equal("", output.ToString());
        Assert.Contains("--plan belongs to --part board or all", error.ToString());
    }

    [Fact]
    public void TagOnlyBoardRefusesPlansBeforeReadingTitles()
    {
        var args = new[] { "start", "--module", "Sample", "--part", "board", "--tag", "Sample", "--plan", Spec };
        Assert.Single(Program.Options.Parse(args).All("--plan"));
        var output = new StringWriter();
        var error = new StringWriter();
        Assert.Equal(1, Program.Run(args, output, error));
        Assert.Empty(output.ToString());
        Assert.Contains("--plan needs --owner on a tagged board", error.ToString());
    }

    [Theory]
    [InlineData("board")]
    [InlineData("all")]
    public void BoardAndAllAcceptRepeatedPlansInOrder(string part)
    {
        var args = new[] { "start", "--module", "Sample", "--part", part, "--plan", Spec, "--plan", "docs/second.md#Steps", "--page", "0" };
        var options = Program.Options.Parse(args);
        Assert.Equal(new[] { Spec, "docs/second.md#Steps" }, options.All("--plan"));
        // Deliberately stop at the next validation, before all's record part could write a database.
        var error = new StringWriter();
        Assert.Equal(1, Program.Run(args, new StringWriter(), error));
        Assert.Contains(part == "board" ? "--page 0 --pages 1: need 1 <= page <= pages" : "--page and --pages belong", error.ToString());
        var lines = Load(options.All("--plan").ToArray(), p => $"## Steps\n1. **{p}**");
        Assert.EndsWith(string.Join("\n", lines), BoardRender.Render(WithLines(State(), lines), Now, null, "cmd"));
    }

    [Fact]
    public void ReadsEditedWorkingTreePlanFromStartSubfolder()
    {
        var root = Path.Combine(Path.GetTempPath(), "kor-plan-head-" + Guid.NewGuid().ToString("N"));
        var docs = Path.Combine(root, "docs");
        Directory.CreateDirectory(docs);
        string G(params string[] args) => Git.Run(root, TimeSpan.FromSeconds(20),
            new[] { "-c", "core.hooksPath=" + Path.Combine(root, "no-hooks"), "-c", "commit.gpgsign=false" }.Concat(args).ToArray())
            ?? throw new InvalidOperationException("throwaway git failed");
        try
        {
            G("init", "-q");
            File.WriteAllText(Path.Combine(docs, "sample.md"), "## Steps\n1. **Committed**");
            G("add", "docs/sample.md");
            G("-c", "user.name=Sample", "-c", "user.email=sample@example.invalid", "commit", "-qm", "sample");
            File.WriteAllText(Path.Combine(docs, "sample.md"), "## Steps\n1. **Working tree**");
            var line = Assert.Single(Load(new[] { Spec }, null, dir: docs));
            Assert.Contains("Working tree", line);
            Assert.DoesNotContain("Committed", line);
            Assert.Equal("!! PLAN NOT READ: docs/missing.md#Steps (file missing)",
                Assert.Single(Load(new[] { "docs/missing.md#Steps" }, null, dir: root)));
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData(-1, "file missing")]
    [InlineData(1048577, "file too large")]
    [InlineData(1048576, null)]
    public void WorkingTreeFileReadsHaveAOneMegabyteLimit(int bytes, string? why)
    {
        var root = Path.Combine(Path.GetTempPath(), "kor-plan-size-" + Guid.NewGuid().ToString("N"));
        var docs = Path.Combine(root, "docs");
        Directory.CreateDirectory(docs);
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        try
        {
            if (bytes >= 0)
            {
                var text = "## Steps\n1. **Café**\n";
                text += new string('x', bytes - System.Text.Encoding.UTF8.GetByteCount(text));
                File.WriteAllText(Path.Combine(docs, "sample.md"), text, new System.Text.UTF8Encoding(false));
            }
            var line = Assert.Single(Load(new[] { Spec }, null, dir: docs));
            Assert.DoesNotContain("at HEAD", line);
            if (why is null) Assert.Contains("1 \"Café\" (1 of 1 steps)", line);
            else Assert.Equal($"!! PLAN NOT READ: {Spec} ({why})", line);
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("/docs/sample.md#Steps")]
    [InlineData("C:/docs/sample.md#Steps")]
    [InlineData("../sample.md#Steps")]
    [InlineData("docs/../sample.md#Steps")]
    public void RootedPathsAndParentSegmentsAreRefusedBeforeReading(string spec)
    {
        var calls = 0;
        var line = Assert.Single(Load(new[] { spec }, _ => { calls++; return "## Steps\n1. sample"; }));
        Assert.Equal(0, calls);
        Assert.Equal($"!! PLAN NOT READ: {spec} (expected a repo-relative path#heading)", line);
    }
}
