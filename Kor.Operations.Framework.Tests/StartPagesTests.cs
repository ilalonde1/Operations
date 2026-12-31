using System.Reflection;
using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enroll;
using Kor.Operations.Framework.Records;
using Kor.Operations.Framework.Start;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Start page contracts over synthetic records/boards and the CLI's start dispatch with injected reads: summaries,
/// resume priority, whole-row paging, wired-page warnings, cache isolation and enrollment. No database writes or real
/// hook changes. Does not prove live SQL selection or installed wiring. Same-class misses: a single board row larger
/// than a page cannot stay whole at the full width; a missing hook cannot emit the warning tested here. Oversized
/// newest-ten names are tested, but arbitrarily long module/owner headers are not. The older StartGate cases stay here.
/// </summary>
public class StartPagesTests
{
    private static readonly DateTime Now = new(2031, 2, 3, 4, 5, 0, DateTimeKind.Local);
    private static StartRecord Rec(int id, string kind = "decision", string? name = null) =>
        new(id, "zz", name ?? $"name-{id}", kind, $"description-{id}", null, "current", "git", "Synthetic",
            new string('a', 40), "docs/sample.md", null, null, null, null);
    private static StartSide Side(IEnumerable<StartRecord>? records = null) =>
        new("zz", new DateTimeOffset(Now), records?.ToArray() ?? Array.Empty<StartRecord>(), null);
    private static List<int> Ids(string text) => text.Split('\n')
        .Select(l => System.Text.RegularExpressions.Regex.Match(l, @"^- (?:record )?#(\d+) "))
        .Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).ToList();

    // Reflection makes missing contracts assertion failures on commit A, never compile failures or live DB reads.
    private static string Newest(StartSide side, int n = 10, int? budget = StartRender.HookBudget)
    {
        var method = typeof(StartRender).GetMethod("RecordsNewest");
        Assert.NotNull(method);
        return (string)method!.Invoke(null, new object?[] { side, n, budget, "kor" })!;
    }

    [Fact]
    public void NewestCountsZeroOneTenAndTwentyFiveAndListsOnlyNewestIdsInKindOrder()
    {
        var records = new[] { Rec(101, "lesson") }
            .Concat(Enumerable.Range(201, 10).Select(i => Rec(i, "finding")))
            .Concat(Enumerable.Range(301, 25).Select(i => Rec(i, "dead-end")))
            .Concat(new[] { Rec(401, "reference"), Rec(501) with { SourceKind = null }, Rec(502, "resolution"),
                Rec(503, name: ModuleState.FiveQuestionsName), Rec(504) with { Status = "stale" }, Rec(505) with { Status = "superseded" } });
        var text = Newest(Side(records));
        Assert.StartsWith("KNOWN AT START - RECORDS, newest 10 per kind", text);
        Assert.Contains("DECISIONS: 0 current.", text);
        Assert.Contains("LESSONS (1 current, newest 1):", text);
        Assert.Contains("FINDINGS (10 current, newest 10):", text);
        Assert.Contains("DEAD ENDS (tried, failed - do not repeat) (25 current, newest 10):", text);
        Assert.Contains("OTHER SOURCED RECORDS (1 current, newest 1):", text);
        Assert.Contains("... and 15 more (kor start --module \"zz\" --part records --text)", text);
        Assert.Contains("\"kor\" recall --module \"zz\" \"<task in plain words>\"", text);
        Assert.Contains("\"kor\" memory --module \"zz\"", text);
        Assert.Equal(new[] { 101 }.Concat(Enumerable.Range(201, 10).Reverse())
            .Concat(Enumerable.Range(316, 10).Reverse()).Append(401), Ids(text));
        Assert.DoesNotContain("description-", text);
    }

    [Fact]
    public void NewestMasksNamesAndDropsBottomListsWholeKeepingEveryCount()
    {
        var rows = new[] { "decision", "lesson", "finding", "dead-end", "reference" }
            .SelectMany((kind, k) => Enumerable.Range(1, 25).Select(i => Rec(k * 100 + i, kind,
                $"name-{k}-{i} Password=Zx9vQ2mT; " + new string((char)('a' + k), 200)))).ToArray();
        var text = Newest(Side(rows));
        Assert.InRange(text.Length, 1, StartRender.HookBudget);
        Assert.DoesNotContain("Zx9vQ2mT", text);
        Assert.Equal(5, text.Split('\n').Count(l => l.Contains("25 current")));
        Assert.Contains("lists omitted", text);
        Assert.Contains("- #25 ", text);
        Assert.DoesNotContain("- #425 ", text);
        foreach (var line in text.Split('\n').Where(l => l.StartsWith("- #")))
            Assert.True(line.EndsWith(new string(line[^1], 200)), line);
        // Even one kind's ten names alone can exceed the budget; its count and the omission note still survive.
        var huge = Newest(Side(Enumerable.Range(1, 10).Select(i => Rec(i, name: new string('q', 1200)))));
        Assert.InRange(huge.Length, 1, StartRender.HookBudget);
        Assert.Contains("DECISIONS (10 current", huge);
        Assert.Empty(Ids(huge));
        Assert.Contains("lists omitted", huge);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(25)]
    public void HookMemoryIndexListsNewestTenLegacyRowsWithStaleWhileTextListsAll(int count)
    {
        var side = Side(Enumerable.Range(1, count).Select(i => Rec(i) with
        { SourceKind = null, Status = i == count ? "stale" : "current" }));
        var hook = StartRender.Memory(side, 1, 1, StartRender.HookBudget, "kor", index: true);
        Assert.Contains($"LEGACY MEMORY ({count} rows", hook);
        Assert.Equal(Enumerable.Range(Math.Max(1, count - 9), Math.Min(10, count)).Reverse(), Ids(hook));
        Assert.Contains($"- #{count} name-{count} [STALE]", hook);
        if (count > 10) Assert.Contains("... and 15 more: kor start --module \"zz\" --part memory --index --text", hook);
        var text = StartRender.Memory(side, 1, 1, null, "kor", index: true);
        Assert.Equal(Enumerable.Range(1, count).Reverse(), Ids(text));
        Assert.DoesNotContain("... and", text);
    }

    private static ModuleState ResumeState(int length) => new("zz", new DateTimeOffset(Now),
        new FreshnessReport(Array.Empty<Checked>(), new Dictionary<string, string?>(), true),
        Array.Empty<StartRecord>(), Array.Empty<StartRecord>(), Array.Empty<StartRecord>(),
        new ResumeChoice(new ResumeRow(11, new string('r', length), "synthetic", new DateTimeOffset(Now), "sample-session", false, true),
            "test", new[] { new ResumeRow(12, "other", "other writer", new DateTimeOffset(Now), "other-session", false, true) }),
        null, Array.Empty<StoredEvent>(), Array.Empty<string>());

    /// <summary>Row 1793 (2 Dec, KOR.Drafter's cold test saw only "JOBS: 2 ... (cut for room)"; lesson #132652): a page cut
    /// for room still lists EVERY live job's name and command - only the input/owner tails go.</summary>
    [Fact]
    public void ACutPageStillListsEveryJobsNameAndCommand()
    {
        var jobs = Enumerable.Range(1, 10).Select(i => Kor.Operations.Framework.Jobs.JobStore.Line(70 + i, i % 2 == 0 ? "zz" : "Office",
            $"job number {i}", i == 10 ? null : $"kor sample-verb-{i} --machine M", i == 10 ? 1795 : null, "machine", "Revit Tools")).ToList();
        var state = ResumeState(12000) with
        {
            Records = new[] { Rec(19, name: ModuleState.FiveQuestionsName) with { Body = new string('q', 2500) } },
            JobLines = jobs,
        };
        var text = StartRender.Record(state, StartRender.HookBudget, split: true, "kor");
        Assert.Contains("JOBS (10, cut for room", text);   // the page WAS cut: this is the level-1 form, not the whole one
        foreach (var i in Enumerable.Range(1, 9))
            Assert.Contains($"job number {i}: kor sample-verb-{i} --machine M", text);
        Assert.Contains("job number 10: COMMAND OWED - board row 1795 builds it", text);
        Assert.DoesNotContain("(input machine; owner Revit Tools)", text);
        Assert.Contains("\"kor\" jobs list --module \"zz\"; a new one: \"kor\" jobs add --help", text);   // review 4611: the pointers stay
        // control: with room, the same jobs keep their input/owner tails
        Assert.Contains("(input machine; owner Revit Tools)", StartRender.Record(state with { Resume = ResumeState(10).Resume, Records = Array.Empty<StartRecord>() }, null, split: true, "kor"));
    }

    [Fact]
    public void AResumeWithRoomIsWholeAndKeepsOtherRecentResumes()
    {
        var text = StartRender.Record(ResumeState(3400), StartRender.HookBudget, split: true, "kor");
        Assert.Contains(new string('r', 3400), text);
        Assert.Contains("- LaneState #12 ", text);
        Assert.DoesNotContain("[resume cut", text);
    }

    [Fact]
    public void EveryOtherSectionReachesItsFloorBeforeResumeAndItsFirst1500Survive()
    {
        var state = ResumeState(12000) with
        {
            Records = new[] { Rec(19, name: ModuleState.FiveQuestionsName) with { Body = new string('q', 2500) } },
            Fresh = new FreshnessReport(new[] { new Checked(21, "zz", "stale sample", "finding", "git", "Synthetic",
                "file.cs", new string('a', 40), new string('b', 40), Verdict.Stale, "changed") }, new Dictionary<string, string?>(), true),
            Events = new[] { new StoredEvent(31, new DateTimeOffset(Now), "zz", "commit", "Synthetic", new string('c', 40),
                "sample reference", "pass", null, "sample actor", "sample-session") },
        };
        var text = StartRender.Record(state, StartRender.HookBudget, split: true, "kor");
        Assert.Contains("LAST EVENTS: cut at", text);
        Assert.Contains("ids: #21", text);
        Assert.Contains("[body cut at", text);
        Assert.Contains(new string('r', StartRender.ResumeKeep), text);
        Assert.Contains("[resume cut at 3000", text);
        Assert.Contains("- LaneState #12 ", text);
        var floor = StartRender.Record(state, 4000, split: true, "kor");
        Assert.Contains(new string('r', StartRender.ResumeKeep), floor);
        Assert.InRange(floor.Length, 1, 4000);
    }

    internal static BoardState Board(int count, int width = 600) => new(new[] { "Synthetic", "Synthetic helper" },
        Enumerable.Range(1, count).Select(i => new BoardRow(i, i % 2 == 0 ? "Synthetic" : "Synthetic helper", "open", null,
            $"task-{i} " + new string('t', width), $"finish-{i} " + new string('d', 250), "2031-02-10", $"dependency-{i}", $"budget-{i}")).ToArray(),
        true, new[] { new OwedRow(901, "owed sample", "open", 2, null) }, "live", new[] { new GuardRow("sample guard", 2, 1) }, "live")
        { Waits = Array.Empty<BoardWait>() };

    /// <summary>The board's last line, whatever the page: the guards line of <see cref="Board"/>.</summary>
    private static readonly string Tail = BoardRender.GuardsLine(new[] { new GuardRow("sample guard", 2, 1) }, "live")!;

    private static string BoardPage(BoardState s, int page, int pages, string status = "live")
    {
        var method = typeof(BoardRender).GetMethod("Rows", new[] { typeof(IReadOnlyList<string>), typeof(IReadOnlyList<BoardRow>),
            typeof(string), typeof(int?), typeof(string), typeof(DateTime), typeof(string), typeof(string), typeof(int),
            typeof(IReadOnlyList<BoardWait>), typeof(int?), typeof(int) });
        Assert.NotNull(method);
        var tail = BoardRender.OwedBlock(s.Owed, s.OwedStatus) + "\n" + BoardRender.GuardsLine(s.Guards, s.GuardsStatus);
        return (string)method!.Invoke(null, new object?[] { s.Owners, s.Rows, status, StartRender.HookBudget, tail, Now, "cmd",
            s.Tag, s.OpenBeforeTag, s.Waits, page, pages })!;
    }

    [Fact]
    public void ABoardOfOneRowIsByteIdenticalToTheBaseRenderer()
    {
        const string golden = "THE BOARD (source of truth) - KorStandards oversight.vw_Board, Owner 'Sample', read 2026-01-02 03:04\n" +
            "1 open row(s). THE GOAL IS NONE (Ian, 2 Nov): this is YOUR board - add every new item as a row, cross a row off (done, with evidence) the moment it is finished, and change a row on the board, never only in chat. A new row needs What (goal), DoneWhen and Budget (time, runs, what it may read) - the board refuses one without a Budget (F2, 2 Nov).\n" +
            "- row 7 [open] sample work\n    done when: sample proof\n    budget: 1 hour";
        Assert.Equal(golden, BoardRender.Render(new BoardState(new[] { "Sample" }, new[] { new BoardRow(7, "Sample", "open", null, "sample work", "sample proof", null, null, "1 hour") }, false, Array.Empty<OwedRow>(), "live", Array.Empty<GuardRow>(), "live"),
            new DateTime(2026, 1, 2, 3, 4, 0), null, "cmd"));
    }

    [Fact]
    public void SixteenThousandCharBoardUsesTwoPagesWithEveryFullRowOnceAndTailLast()
    {
        var s = Board(16);
        Assert.InRange(BoardRender.Render(s, Now, null, "cmd").Length, 16000, 18000);
        var one = BoardPage(s, 1, 2);
        var two = BoardPage(s, 2, 2);
        Assert.EndsWith(" - page 1 of 2", one.Split('\n')[0]);
        Assert.StartsWith("THE BOARD (continued), page 2 of 2 - ", two);
        Assert.DoesNotContain("THE BOARD (source of truth)", two);
        Assert.Contains("'Synthetic'", two.Split('\n')[0]);
        Assert.DoesNotContain("IAN-CAUGHT MISTAKES OWED", one);
        Assert.EndsWith(Tail, two);
        Assert.Contains("GUARDS (7 days)", two);
        Assert.Contains("WAIT", one);
        Assert.DoesNotContain("THE GOAL IS NONE", two);
        foreach (var text in new[] { one, two })
        {
            Assert.InRange(text.Length, 1, StartRender.HookBudget);
            Assert.DoesNotContain("COMPACT", text);
        }
        foreach (var row in s.Rows)
        {
            var containing = Assert.Single(new[] { one, two }, p => p.Contains($"- row {row.Id} ["));
            Assert.Contains($"    done when: {row.DoneWhen}", containing);
            Assert.Contains($"    budget: {row.Budget}", containing);
            Assert.Contains($"    blocked on: {row.BlockedOn}", containing);
            Assert.Contains($"    due: {row.DueLocal}", containing);
        }
        Assert.Equal(s.Rows.Count, (one + "\n" + two).Split('\n').Count(l => l.StartsWith("- row ")));
    }

    [Fact]
    public void BoardOnePageKeepsOldCompactBytesExceptPageSuffixAndExtraPagesAreEmpty()
    {
        var s = Board(16);
        var old = BoardRender.Render(s, Now, StartRender.HookBudget, "cmd");
        Assert.Contains("COMPACT", old);
        Assert.Equal(old, BoardPage(s, 1, 1).Replace(" - page 1 of 1", ""));
        var small = Board(1);
        Assert.Equal(BoardRender.Render(small, Now, StartRender.HookBudget, "cmd"),
            BoardPage(small, 1, 2).Replace(" - page 1 of 1", ""));
        Assert.Equal("", BoardPage(small, 2, 2));
    }

    [Fact]
    public void MoreFullBoardPagesThanWiredRunsTheLadderAndKeepsAllRows()
    {
        var s = Board(70);
        var pages = new[] { BoardPage(s, 1, 2), BoardPage(s, 2, 2) };
        Assert.Contains("COMPACT", pages[0]);
        Assert.All(pages, p => Assert.InRange(p.Length, 1, StartRender.HookBudget));
        foreach (var row in s.Rows) Assert.Single(pages.SelectMany(p => p.Split('\n')), l => l.StartsWith($"- row {row.Id} ["));
        Assert.EndsWith(Tail, pages.Last(p => p.Length > 0));
    }

    [Fact]
    public void NonLiveBoardStatusIsFirstOnEveryPageAndTagOnlyContinuedHeadNamesNoOwner()
    {
        var s = Board(16) with { Owners = Array.Empty<string>(), Tag = "sample-tag" };
        foreach (var page in new[] { 1, 2 })
        {
            var text = BoardPage(s, page, 2, "CACHED");
            Assert.StartsWith("!! BOARD CACHED !!", text.Split('\n')[0]);
            Assert.Contains("sample-tag", text.Split('\n')[1]);
            if (page == 2) Assert.StartsWith("THE BOARD (continued)", text.Split('\n')[1]);
            Assert.DoesNotContain("Synthetic", text);
        }
    }

    [Fact]
    public void UnpagedBoardStillMatchesTheExistingSyntheticGoldenIncludingCompactAndUnicode()
    {
        // Reuse the established golden verifier; no new fixture or copy of its serialization rules.
        var golden = new StartTests();
        golden.BoardEdgeCasesEqualBoardRender("text", null);
        golden.BoardEdgeCasesEqualBoardRender("hook", 9900);
        golden.BoardEdgeCasesEqualBoardRender("tight", 3000);
        golden.OwedGuardsAndSingleOwnerEdgesEqualBoardRender();
    }

    [Fact]
    public void OversizedSingleBoardRowCompactsWithoutSplittingAndTailStaysWhole()
    {
        var s = Board(1, 12000);
        var one = BoardPage(s, 1, 2);
        Assert.Contains("COMPACT", one);
        Assert.Equal("", BoardPage(s, 2, 2));
        Assert.Single(one.Split('\n'), l => l.StartsWith("- row 1 ["));
        Assert.EndsWith(Tail, one);
        Assert.InRange(one.Length, 1, StartRender.HookBudget);
    }

    private static string Warn(string text, string part, int page, int pages, bool continues = false, int? budget = StartRender.HookBudget)
    {
        var method = typeof(StartRender).GetMethod("NearFull");
        Assert.NotNull(method);
        return (string)method!.Invoke(null, new object?[] { text, part, page, pages, budget, continues })!;
    }

    [Theory]
    [InlineData("memory")]
    [InlineData("records")]
    [InlineData("board")]
    public void NearFullWarnsOnlyOnLastWiredHookPageAndNeverExceedsBudget(string part)
    {
        var longText = string.Join("\n", Enumerable.Repeat(new string('x', 99), 91)) + "x"; // 9,100
        var warning = Warn(longText, part, 2, 2);
        Assert.EndsWith($"!! START PART NEAR FULL: {part} page 2 of 2 is 9100 of 9,900 chars - wire page 3 (one more {part} page in the one settings list, kor's Enroll/HookList.cs; install kor, then kor pretool --rewrite DIR --write)", warning);
        Assert.Equal(longText, Warn(longText, part, 1, 2));
        Assert.Equal(longText, Warn(longText, part, 2, 2, budget: null));
        Assert.Equal(new string('x', 8000), Warn(new string('x', 8000), part, 2, 2));
        Assert.Contains("START PART NEAR FULL", Warn("short", part, 2, 2, continues: true));
        var nearly = string.Join("\n", Enumerable.Repeat(new string('x', 98), 100));
        var trimmed = Warn(nearly, part, 1, 1);
        Assert.InRange(trimmed.Length, 1, StartRender.HookBudget);
        Assert.Contains("cut at the session-start limit", trimmed);
        Assert.All(trimmed.Split('\n').Where(l => l.StartsWith('x')), l => Assert.Equal(98, l.Length));
        Assert.DoesNotContain("NEAR FULL", Warn(longText, "record", 1, 1));
    }

    private static StartSide LongMemory(int size) => Side(new[] { Rec(81, name: ModuleState.IndexName) with
        { SourceKind = null, Body = string.Join("\n", Enumerable.Repeat(new string('m', 99), size / 100)) } });

    [Fact]
    public void MemoryAndStateRenderersWarnIncludingContentPastTheWiredPage()
    {
        var near = StartRender.Memory(LongMemory(8400), 1, 1, StartRender.HookBudget, "kor");
        Assert.Contains("START PART NEAR FULL: memory", near);
        var past = StartRender.Memory(LongMemory(20000), 1, 1, StartRender.HookBudget, "kor");
        Assert.Contains("memory continues past page 1", past);
        Assert.Contains("START PART NEAR FULL: memory", past);
        Assert.InRange(past.Length, 1, StartRender.HookBudget);
        Assert.DoesNotContain("START PART NEAR FULL", StartRender.Memory(LongMemory(20000), 1, 1, null, "kor"));
        var section = string.Join("\n", Enumerable.Repeat(new string('s', 99), 95));
        var side = Side() with { Handover = new HandoverState("Synthetic", "docs/HANDOVER.md", new string('a', 40),
            new string('b', 40), section, false, null) };
        var state = StartRender.State(side, StartRender.HookBudget);
        Assert.Contains("START PART NEAR FULL: the STATE NOW section is ", state);
        Assert.EndsWith(" chars - shorten it", state);
        Assert.InRange(state.Length, 1, StartRender.HookBudget);
        Assert.DoesNotContain("START PART NEAR FULL", StartRender.State(side, null));
    }

    [Theory]
    [InlineData("board", "--newest", "10", "--newest belongs to --part records")]
    [InlineData("records", "--newest", "0", "--newest needs a whole number >= 1")]
    [InlineData("records", "--newest", "-1", "--newest needs a whole number >= 1")]
    [InlineData("records", "--newest", "x", "--newest takes a whole number")]
    [InlineData("records", "--newest", "1.5", "--newest takes a whole number")]
    public void NewestInvalidOptionsHavePlainMessages(string part, string option, string value, string message) =>
        Assert.StartsWith(message, StartOptions.Validate(new[] { "--module", "zz", "--part", part, option, value }, false));

    [Fact]
    public void BoardPagesAreAcceptedAndNewestCannotMixWithEitherPagingOption()
    {
        Assert.Null(StartOptions.Validate(new[] { "--module", "zz", "--part", "board", "--page", "2", "--pages", "2" }, true));
        Assert.Null(StartOptions.Validate(new[] { "--module", "zz", "--part", "records", "--newest", "10" }, true));
        foreach (var option in new[] { "--page", "--pages" })
            Assert.Equal("--newest cannot be combined with --page or --pages", StartOptions.Validate(
                new[] { "--module", "zz", "--part", "records", "--newest", "10", option, "1" }, true));
        foreach (var part in new[] { "record", "state" })
            Assert.NotNull(StartOptions.Validate(new[] { "--module", "zz", "--part", part, "--page", "1" }, true));
    }

    private static string Settings(params string[] starts) => JsonSerializer.Serialize(new
    { hooks = new { SessionStart = new[] { new { hooks = starts.Select(s => new { type = "command", command = "kor start --module zz --hook " + s }) } } } });

    // the same, with UserPromptSubmit kor recall --hook: the --newest summary is half of a pair (1 Dec, row 2092 start-page)
    private static string SettingsWithRecall(params string[] starts) => JsonSerializer.Serialize(new
    {
        hooks = new
        {
            SessionStart = new[] { new { hooks = starts.Select(s => new { type = "command", command = "kor start --module zz --hook " + s }) } },
            UserPromptSubmit = new[] { new { hooks = new[] { new { type = "command", command = "kor recall --hook" } } } },
        },
    });

    [Fact]
    public void EnrollmentRequiresAllDeclaredBoardPagesAndAcceptsNewestAsRecordsWiring()
    {
        var onlyTwo = EnrollCheck.SettingsFindings(SettingsWithRecall("--part board --owner Synthetic --page 2 --pages 2", "--part records --newest 10"), "zz");
        Assert.Equal(new[] { "missing SessionStart kor start --part board --page 1 of 2" }, onlyTwo.Where(f => f.Contains("--part board")));
        Assert.DoesNotContain(onlyTwo, f => f.Contains("--part records"));
        var complete = EnrollCheck.SettingsFindings(SettingsWithRecall("--part board --owner Synthetic --page 1 --pages 2",
            "--part board --owner Synthetic --page 2 --pages 2", "--part records --newest 10"), "zz");
        Assert.DoesNotContain(complete, f => f.Contains("--part board") || f.Contains("--part records"));
        // --newest without recall is half the pair: a finding naming recall
        var noRecall = EnrollCheck.SettingsFindings(Settings("--part records --newest 10"), "zz");
        Assert.Contains(noRecall, f => f.Contains("kor recall --hook", StringComparison.Ordinal) && f.Contains("--newest", StringComparison.Ordinal));
        var mixed = EnrollCheck.SettingsFindings(Settings("--part records --newest 10", "--part records --page 1 --pages 1"), "zz");
        var finding = Assert.Single(mixed, f => f.Contains("--part records"));
        Assert.Contains("mix", finding);
        Assert.Contains("--newest", finding);
    }

    // Exercises StartVerb, including its render/cache/early-return/JSON path, while supplying only in-memory reads.
    private static string Cli(string cache, string[] args, Func<StartSide>? side = null, Func<BoardState>? board = null,
        bool hook = true, TimeSpan? deadline = null)
    {
        var method = typeof(Program).GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Single(m => m.Name == "StartVerb");
        Assert.Equal(9, method.GetParameters().Length);
        var options = Program.Options.Parse(new[] { "start", "--module", "zz", "--cache-dir", cache }.Concat(args).ToArray());
        var output = new StringWriter();
        Assert.Equal(0, method.Invoke(null, new object?[] { options, (Func<string?>)(() => "{}"), output, hook, null,
            Path.Combine(cache, "errors.log"), side, board, deadline }));
        if (!hook || output.ToString().Length == 0) return output.ToString();
        using var json = JsonDocument.Parse(output.ToString());
        return json.RootElement.GetProperty("hookSpecificOutput").GetProperty("additionalContext").GetString()!;
    }

    [Fact]
    public void CliEmptyBoardPagePrintsNothingAndLatePagesKeepTheirOwnCache()
    {
        var cache = Path.Combine(Path.GetTempPath(), "kor-page-" + Guid.NewGuid().ToString("N"));
        try
        {
            var args = new[] { "--part", "board", "--page", "2", "--pages", "2" };
            Assert.Equal("", Cli(cache, args, board: () => Board(1)));
            var second = Cli(cache, args, board: () => Board(16));
            Cli(cache, new[] { "--part", "board", "--page", "1", "--pages", "2" }, board: () => Board(16));
            var late = Cli(cache, args, board: () => throw new TimeoutException("synthetic unavailable"));
            Assert.Contains("THE BOARD (continued), page 2 of 2", late);
            Assert.DoesNotContain("THE BOARD (source of truth)", late);
            Assert.EndsWith(second, late);
        }
        finally { if (Directory.Exists(cache)) Directory.Delete(cache, true); }
    }

    [Fact]
    public void CliLateNewestUsesSummaryCacheAndCachedNearFullWarningSurvivesExactlyOnce()
    {
        var cache = Path.Combine(Path.GetTempPath(), "kor-page-" + Guid.NewGuid().ToString("N"));
        try
        {
            var side = Side(Enumerable.Range(1, 25).Select(i => Rec(i)));
            var args = new[] { "--part", "records", "--newest", "10" };
            var summary = Cli(cache, args, () => side);
            Cli(cache, new[] { "--part", "records" }, () => side); // old hook cache must not replace the summary
            Cli(cache, new[] { "--part", "records", "--text" }, () => side, hook: false);
            using var release = new ManualResetEventSlim(false);
            using var finished = new ManualResetEventSlim(false);
            try
            {
                var late = Cli(cache, args, () => { release.Wait(); finished.Set(); return side; }, deadline: TimeSpan.FromMilliseconds(20));
                Assert.Contains("PART LATE", late);
                Assert.EndsWith(summary, late);
                Assert.DoesNotContain("- #1 name-1\n", late);
            }
            finally { release.Set(); Assert.True(finished.Wait(TimeSpan.FromSeconds(10))); }
            var memArgs = new[] { "--part", "memory", "--page", "1", "--pages", "1" };
            var warned = Cli(cache, memArgs, () => LongMemory(20000));
            var warning = warned.Split('\n')[^1];
            Assert.StartsWith("!! START PART NEAR FULL:", warning);
            var fallback = Cli(cache, memArgs, () => throw new TimeoutException("synthetic unavailable"));
            Assert.EndsWith(warning, fallback);
            Assert.Single(fallback.Split('\n'), l => l.StartsWith("!! START PART NEAR FULL:"));
            Assert.InRange(fallback.Length, 1, StartRender.HookBudget);
        }
        finally { if (Directory.Exists(cache)) Directory.Delete(cache, true); }
    }

    [Fact]
    public void CliWarnsForRecordsAndBoardOverflowButTextPagesNeverWarn()
    {
        var cache = Path.Combine(Path.GetTempPath(), "kor-page-" + Guid.NewGuid().ToString("N"));
        try
        {
            var recArgs = new[] { "--part", "records", "--page", "1", "--pages", "1" };
            var side = Side(Enumerable.Range(1, 1000).Select(i => Rec(i)));
            var records = Cli(cache, recArgs, () => side);
            Assert.Contains("are past page 1", records);
            Assert.StartsWith("!! START PART NEAR FULL: records", records.Split('\n')[^1]);
            Assert.InRange(records.Length, 1, StartRender.HookBudget);
            Assert.DoesNotContain("START PART NEAR FULL", Cli(cache, recArgs, () => side, hook: false));
            var boardArgs = new[] { "--part", "board", "--page", "2", "--pages", "2" };
            var board = Cli(cache, boardArgs, board: () => Board(70));
            Assert.StartsWith("!! START PART NEAR FULL: board", board.Split('\n')[^1]);
            Assert.Contains(Tail, board);
            Assert.InRange(board.Length, 1, StartRender.HookBudget);
            Assert.DoesNotContain("START PART NEAR FULL", Cli(cache, boardArgs, board: () => Board(70), hook: false));
        }
        finally { if (Directory.Exists(cache)) Directory.Delete(cache, true); }
    }

    [Fact]
    public void ParallelCallsOfOneTurnAreOneRefusal()
    {
        var now = new DateTime(2026, 11, 5, 22, 0, 0);
        Assert.Equal(1, StartGate.NextDenied(0, null, now));
        Assert.Equal(1, StartGate.NextDenied(1, now, now.AddSeconds(1)));
        Assert.Equal(2, StartGate.NextDenied(1, now, now + StartGate.SameRefusal));
    }

    [Fact]
    public void KorStartGateOffLiftsItForASessionWithNoBash()
    {
        Assert.True(StartGate.Lifted(_ => "off"));
        Assert.True(StartGate.Lifted(_ => "OFF"));
        Assert.False(StartGate.Lifted(_ => null));
        Assert.False(StartGate.Lifted(_ => "on"));
    }
}
