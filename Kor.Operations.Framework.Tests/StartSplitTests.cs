using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Records;
using Kor.Operations.Framework.Start;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Board row 1198 (3 Nov), PURE: the hook's start split into parts, each under Claude Code's per-hook 10,000-char cap
/// (each hook's additionalContext is measured on its own - hooks docs, read 3 Nov). The record part leaves STATE NOW,
/// OFFICE LESSONS and LEGACY MEMORY to parts of their own and names them; the STATE NOW part carries the section whole
/// (KOR.Drafter's section, 7,330 chars - 7,465 with its citation line - cut at 3,000 before); the MEMORY part's pages carry office + legacy, every line once, in
/// order, split at whole lines; a page past the content is empty; content past the last wired page is cut with a note;
/// a credential value in the legacy index is masked.
/// Does NOT cover: the SQL read (StartSplitLiveTests); whether Claude Code orders the parts as wired (it need not - each
/// part names itself); the settings.json wiring (proved by real sessions). Same-class miss: a part whose hook entry is
/// missing from a repo's settings.json is silently absent - the record part's line names the parts, but cannot see them.
/// Near-full notes are tested only on wired hook pages; the warning cannot fire for a hook that was never wired.
/// </summary>
public class StartSplitTests
{
    private static HandoverState Handover(string section) =>
        new("Framework", "docs/HANDOVER.md", new string('c', 40), "6a28024" + new string('0', 33), section, false, null);

    private static string LongSection(int lines) =>
        "# STATE NOW - x\n" + string.Join("\n", Enumerable.Range(0, lines).Select(i => $"- state line {i:D3} " + new string('s', 60)));

    private static StartRecord Legacy(int id, string name, string? body = null) =>
        new(id, "zz", name, "reference", $"legacy {name} " + new string('l', 100), body, "current", null, null, null, null, null, null, null, null);

    private static List<StartRecord> Office() => Enumerable.Range(0, 30).Select(i => new StartRecord(80_000 + i, "Office", $"office-{i}",
        "feedback", $"office lesson {i} " + new string('o', 80), null, "current", null, null, null, null, null, null, null, null)).ToList();

    private static string Index(int lines) =>
        "# Memory Index\n" + string.Join("\n", Enumerable.Range(0, lines).Select(i => $"- [entry {i:D4}](feedback_entry_{i}.md) - " + new string('m', 120)));

    private static StartSide Side(string? section, IReadOnlyList<StartRecord> records, IReadOnlyList<StartRecord>? office = null) =>
        new("zz", DateTimeOffset.Now, records, section is null ? null : Handover(section)) { Office = office ?? Office() };

    private static ModuleState State(HandoverState h, IReadOnlyList<StartRecord> legacy)
    {
        var records = new List<StartRecord>
        {
            new(1, "zz", ModuleState.FiveQuestionsName, "reference", "five", "1. Where do things stand?", "current",
                "git", "Framework", new string('a', 40), "docs/HANDOVER.md", null, null, null, null),
        };
        records.AddRange(legacy);
        var fresh = new FreshnessReport(new List<Checked>(), new Dictionary<string, string?> { ["Framework"] = new string('c', 40) }, true);
        var resume = new ResumeRow(9, "RESUME-START the resume", "lead", DateTimeOffset.Now, "s1", false, false);
        return new ModuleState("zz", DateTimeOffset.Now, fresh, records, Array.Empty<StartRecord>(), Office(),
                               new ResumeChoice(resume, "test", Array.Empty<ResumeRow>()), null, Array.Empty<StoredEvent>(), Array.Empty<string>())
        { Handover = h };
    }

    [Fact]
    public void TheSplitRecordPartLeavesStateOfficeAndLegacyToTheirPartsAndNamesThem()
    {
        var section = LongSection(100);
        var s = State(Handover(section), new[] { Legacy(7, ModuleState.IndexName, Index(150)) });
        var split = StartRender.Record(s, StartRender.HookBudget, split: true, "kor");
        Assert.Equal(StartRender.NotReadLine, split.Split('\n')[0]);
        Assert.Contains(StartRender.PartsLine("zz"), split);
        Assert.DoesNotContain("state line 000", split);
        Assert.DoesNotContain("OFFICE LESSONS (", split);
        Assert.DoesNotContain("LEGACY MEMORY (", split);
        Assert.Contains("RESUME-START the resume", split);
        Assert.True(split.Length <= StartRender.HookBudget, $"{split.Length}");
        // the one page (--text) still carries every section, STATE NOW whole
        var page = StartRender.Record(s, null, "kor");
        Assert.Contains(section, page);
        Assert.Contains("OFFICE LESSONS (", page);
        Assert.Contains("LEGACY MEMORY (", page);
        // the one page under a budget still caps STATE NOW at Cap (3,000)
        Assert.Contains($"... [STATE NOW cut at {HandoverState.Cap} of {section.Length} chars", StartRender.Record(s, StartRender.HookBudget, "kor"));
    }

    // ---- the RECORDS pages (the lead, 3 Nov: KOR.Drafter's 107 harvested records were one count line) ----

    private static readonly string[] KindOrder = { "decision", "lesson", "finding", "dead-end", "reference" };

    private static StartRecord Sourced(int id, string kind, int descLength = 300) =>
        new(id, "zz", $"rec-{kind}-{id}", kind, $"desc {id} " + new string('d', descLength), null, "current",
            "git", "Framework", new string('a', 40), "docs/X.md", null, null, null, null);

    private static List<StartRecord> ManySourced(int n, int descLength = 300) =>
        Enumerable.Range(0, n).Select(i => Sourced(200_000 + i, KindOrder[i % KindOrder.Length], descLength)).ToList();

    private static List<int> EntryIds(string page) =>
        page.Split('\n').Select(l => System.Text.RegularExpressions.Regex.Match(l, @"^- (?:record )?#(\d+)"))
            .Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).ToList();

    [Theory]
    [InlineData(20)]    // fits whole: full descriptions
    [InlineData(153)]   // KOR.Drafter's count on 3 Nov: the ladder cuts descriptions until all fit
    public void RecordsPagesCarryEveryRecordOnceInKindOrderNewestFirstEachWithinTheBudget(int n)
    {
        var records = ManySourced(n);
        records.Add(Legacy(9, "imported-file-memory"));                                                       // never on these pages
        records.Add(Sourced(10, "resolution"));
        records.Add(Sourced(11, "decision") with { Status = "superseded" });
        var side = Side(null, records);
        var pages = Enumerable.Range(1, 4).Select(p => StartRender.RecordsPage(side, p, 4, StartRender.HookBudget, "kor")).ToList();
        Assert.All(pages.Where(p => p.Length > 0), p => Assert.True(p.Length <= StartRender.HookBudget, $"{p.Length}"));
        Assert.StartsWith("KNOWN AT START - RECORDS, page 1 of ", pages[0]);
        var ids = pages.SelectMany(EntryIds).ToList();
        var want = records.Take(n).OrderBy(r => Array.IndexOf(KindOrder, r.Kind)).ThenByDescending(r => r.Id).Select(r => r.Id).ToList();
        Assert.Equal(want, ids);                                                                              // every one, once, in order
        Assert.DoesNotContain("past page", string.Concat(pages));
        if (n == 20) Assert.Contains(new string('d', 300), pages[0]);                                       // room: descriptions whole
        else Assert.Contains("Descriptions are cut to", pages[0]);
        Assert.Equal("", StartRender.RecordsPage(side, 10, 10, StartRender.HookBudget, "kor"));                       // past the content: nothing
        var all = StartRender.RecordsPage(side, 1, 1, null, "kor");                                                  // --text: every record whole
        Assert.Equal(want, EntryIds(all));
        Assert.Contains(new string('d', 300), all);
    }

    [Fact]
    public void WhenEvenIdsAndNamesDoNotFitTheLastPageSaysHowManyAreLeftAndHowToReadThem()
    {
        var side = Side(null, ManySourced(3000));
        var pages = Enumerable.Range(1, 4).Select(p => StartRender.RecordsPage(side, p, 4, StartRender.HookBudget, "kor")).ToList();
        Assert.All(pages, p => Assert.True(p.Length <= StartRender.HookBudget, $"{p.Length}"));
        var shown = pages.SelectMany(EntryIds).ToList();
        Assert.Equal(shown.Count, shown.Distinct().Count());
        var last = pages[3].Split('\n')[^1];
        Assert.Equal($"... [{3000 - shown.Count} record(s) of 3000 are past page 4 of the session start - not read here: " +
                     "kor start --module \"zz\" --part records --text for all]", last);
        Assert.Contains("Only ids and names here", pages[0]);
    }

    /// <summary>
    /// Review row 340: a group's "none current." line counted toward the page total, so it could spill onto a page of its
    /// own - and past the wired pages that narrowed every description down the ladder, or at the last rung printed
    /// "0 record(s) ... past page 4". Decisions only (the four other groups empty), every count from 1 to 400: no page is
    /// "none current." lines alone, and no page says "0 record(s)".
    /// </summary>
    [Fact]
    public void ANoneCurrentLineNeverOpensAPageOfItsOwn()
    {
        for (var n = 1; n <= 400; n++)
        {
            var side = Side(null, Enumerable.Range(0, n).Select(i => Sourced(300_000 + i, "decision", 280)).ToList());
            foreach (var wired in new[] { 1, 2, 3, 4 })
                for (var p = 1; p <= wired; p++)
                {
                    var page = StartRender.RecordsPage(side, p, wired, StartRender.HookBudget, "kor");
                    Assert.DoesNotContain("... [0 record(s)", page);
                    if (page.Length == 0 || p == 1) continue;
                    var body = page.Split('\n').Skip(1).Where(l => l.Length > 0).ToList();
                    Assert.False(body.Count > 0 && body.All(l => l.EndsWith(": none current.", StringComparison.Ordinal)),
                                 $"n={n} wired={wired} page {p} holds only 'none current.' lines");
                }
        }
        // and when they fit they are still printed (review row 344: a change that always dropped them would pass the above)
        var one = Side(null, new List<StartRecord> { Sourced(300_000, "decision", 280) });
        var first = StartRender.RecordsPage(one, 1, 4, StartRender.HookBudget, "kor");
        Assert.Contains("LESSONS: none current.", first);
        Assert.Contains("DEAD ENDS: none current.", first);
    }

    [Fact]
    public void TheSplitRecordPartNamesTheRecordsPagesInsteadOfListingThem()
    {
        var s = State(Handover(LongSection(5)), ManySourced(40)) ;
        var split = StartRender.Record(s, StartRender.HookBudget, split: true, "kor");
        Assert.Contains("RECORDS (current): 8 decisions, 8 lessons, 8 findings, 8 dead ends, 8 other - on the session-start part " +
                        "'KNOWN AT START - RECORDS, newest N per kind' beside this one", split);
        Assert.DoesNotContain(EntryIds(split), id => id >= 200_000);
        Assert.Contains("the RECORDS (decisions, lessons, findings, dead ends)", StartRender.PartsLine("zz"));
        Assert.Equal(40, EntryIds(StartRender.Record(s, null, "kor")).Count(id => id >= 200_000));                   // --text: all on the one page
    }

    [Fact]
    public void TheStatePartCarriesAStateNowOverTheOldCapWhole()
    {
        var section = LongSection(95);   // ~7,300 chars, KOR.Drafter's size on 3 Nov
        Assert.InRange(section.Length, 7000, 8000);
        var text = StartRender.State(Side(section, Array.Empty<StartRecord>()), StartRender.HookBudget);
        Assert.StartsWith("KNOWN AT START - STATE NOW - module 'zz'", text);
        Assert.Contains("STATE NOW - the module's current state, from its handover at HEAD (Framework:docs/HANDOVER.md@ccccccc blob 6a28024):\n" + section, text);
        Assert.True(text.Length <= StartRender.HookBudget, $"{text.Length}");
    }

    [Fact]
    public void AStatePartOverTheBudgetIsCutAtWholeLinesWithWhereTheRestIs()
    {
        var section = LongSection(200);   // ~15,000
        var text = StartRender.State(Side(section, Array.Empty<StartRecord>()), StartRender.HookBudget);
        Assert.True(text.Length <= StartRender.HookBudget, $"{text.Length}");
        var lines = text.Split('\n');
        Assert.StartsWith($"... [STATE NOW cut at ", lines[^2]);
        Assert.Contains("the rest: git show HEAD:docs/HANDOVER.md]", lines[^2]);
        Assert.StartsWith("!! START PART NEAR FULL:", lines[^1]);
        Assert.All(lines.Where(l => l.StartsWith("- state line", StringComparison.Ordinal)), l => Assert.Matches(@"^- state line \d{3} s{60}$", l));
    }

    [Fact]
    public void AStatePartWithNoHandoverSectionSaysNotRead()
    {
        var side = new StartSide("zz", DateTimeOffset.Now, Array.Empty<StartRecord>(),
                                 new HandoverState("zz", "docs/HANDOVER.md", null, null, null, false, "repo zz is not on this machine beside this folder"));
        Assert.Contains("STATE NOW: not read - repo zz is not on this machine", StartRender.State(side, StartRender.HookBudget));
    }

    private static string Body(string page) => page.Length == 0 ? "" : page[(page.IndexOf('\n') + 1)..];

    // These reflection bridges let commit A run against the unchanged assembly: missing index support is a
    // failed assertion, not a compile error. They also keep the CLI refusal cases from reaching a database at base.
    internal static StartRecord WithLiveCheck(StartRecord row, bool? value)
    {
        typeof(StartRecord).GetProperty("HasLiveCheck")?.SetValue(row, value);
        return row;
    }

    internal static string MemoryIndex(StartSide side, int page = 1, int pages = 1, int? budget = null)
    {
        var render = typeof(StartRender).GetMethod("Memory", new[] { typeof(StartSide), typeof(int), typeof(int),
            typeof(int?), typeof(string), typeof(bool) });
        Assert.NotNull(render);
        return (string)render!.Invoke(null, new object?[] { side, page, pages, budget, "kor", true })!;
    }

    internal static StartSide IndexSide()
    {
        StartRecord Row(int id, string name, string kind) => new(id, "Office", name, kind,
            $"description of {name}", null, "current", null, null, null, null, null, null, null, null);
        return new StartSide("zz", new DateTimeOffset(new DateTime(2031, 2, 3, 4, 5, 0, DateTimeKind.Local)), new[]
        {
            Legacy(92000, ModuleState.IndexName, "# Memory Index\n- [old](import-old.md) - curated body"),
            Legacy(92001, "import-old"),
            Legacy(92003, "import-new") with { Status = "stale", SourceKind = "file", SourceRef = "C:/Users/x/.claude/projects/zz/memory/import-new.md" },
            Sourced(92002, "lesson"),
        }, null)
        {
            Office = new[]
            {
                Row(91001, "decision-old", "decision"),
                WithLiveCheck(Row(91002, "checked-old", "lesson"), true),
                WithLiveCheck(Row(91003, "unchecked-old", "lesson"), false),
                Row(91004, "finding-old", "finding"),
                Row(91008, "decision-new", "decision"),
                WithLiveCheck(Row(91009, "checked-new", "lesson"), true),
                WithLiveCheck(Row(91010, "unchecked-new", "lesson"), false),
                Row(91011, "reference-new", "reference"),
            },
        };
    }

    /// <summary>Compares synthetic memory rows, groups, descriptions, ids, ordering and paging, plus the exact old
    /// render below. Does not prove SQL/view semantics or installed hook wiring. Same-class miss: an incorrect live
    /// check-to-memory join can label a real lesson wrongly while these hand-built check flags remain correct.</summary>
    [Fact]
    public void MemoryIndexCarriesEveryRowOnceInFiveGroupsNewestFirstWithOnlyDecisionsWhole()
    {
        var side = IndexSide();
        var text = MemoryIndex(side);
        Assert.StartsWith("KNOWN AT START - MEMORY - module 'zz'", text);
        var intro = text.Split('\n')[1];
        Assert.Contains("This is an index", intro);
        Assert.Contains("Office decision", intro);
        Assert.Contains("id and name", intro);
        Assert.Contains("kor_brain.py\" show --lane \"zz\" --name <name>", intro);
        Assert.Contains("Office", intro);
        Assert.Contains("\"kor\" recall --module \"zz\" \"<task in plain words>\"", intro);
        Assert.Contains("New memories go into the DB (kor record --module \"zz\" ..., or as this repo's CLAUDE.md says), never into a memory file.", intro);
        Assert.Contains("OFFICE DECISIONS (2, whole, newest first):\n- record #91008 [decision] decision-new - description of decision-new\n- record #91001 [decision] decision-old - description of decision-old", text);
        Assert.Contains("OFFICE LESSONS WITH A LIVE brain.Check (2, newest first):\n- #91009 checked-new\n- #91002 checked-old", text);
        Assert.Contains("OFFICE LESSONS WITH NO brain.Check (2, newest first):\n- #91010 unchecked-new\n- #91003 unchecked-old", text);
        Assert.Contains("OTHER OFFICE RECORDS (2, newest first):\n- #91011 [reference] reference-new\n- #91004 [finding] finding-old", text);
        Assert.Contains("LEGACY MEMORY (2 rows imported from the file memories - weigh them below every sourced record; ids and names):\n- #92003 import-new [STALE]\n- #92001 import-old", text);
        Assert.Equal(new[] { 91008, 91001, 91009, 91002, 91010, 91003, 91011, 91004, 92003, 92001 }, EntryIds(text));
        foreach (var row in side.Office.Where(r => r.Kind != "decision").Concat(side.Records))
            Assert.DoesNotContain(row.Description, text);
        Assert.DoesNotContain("curated body", text);
    }

    [Fact]
    public void MemoryIndexPagesKeepWholeLinesInOrderAndLastWiredPageNamesTheCut()
    {
        var side = IndexSide();
        const int budget = 1200; // the introduction and every decision line fit a chunk; several chunks are needed
        var whole = Body(MemoryIndex(side)).Split('\n');
        var pages = Enumerable.Range(1, 10).Select(p => MemoryIndex(side, p, 10, budget)).Where(p => p.Length > 0).ToList();
        Assert.True(pages.Count > 1);
        Assert.All(pages, p => Assert.InRange(p.Length, 1, budget));
        Assert.Equal(whole, pages.SelectMany(p => Body(p).Split('\n')));
        for (var p = 1; p <= pages.Count; p++)
            Assert.StartsWith($"KNOWN AT START - MEMORY, page {p} of {pages.Count}", pages[p - 1]);
        Assert.Equal("", MemoryIndex(side, 10, 10, budget));
        var cut = MemoryIndex(side, 1, 1, budget);
        Assert.InRange(cut.Length, 1, budget);
        Assert.Matches(@"\.\.\. \[memory continues past page 1 of the session start \(\d+ more page\(s\)\) - kor start --module ""zz"" --part memory --index --text for all\]", cut);
        Assert.StartsWith("!! START PART NEAR FULL:", cut.Split('\n')[^1]);
        Assert.All(Body(cut).Split('\n').SkipLast(2), line => Assert.Contains(line, whole));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MemoryIndexUnknownChecksUseOneLessonsGroup(bool mixed)
    {
        var side = IndexSide();
        side = side with { Office = side.Office.Select(r => WithLiveCheck(r, mixed && r.Id == 91002 ? true : null)).ToList() };
        var text = MemoryIndex(side);
        Assert.Contains("OFFICE LESSONS (4, checks not read, newest first):\n- #91010 unchecked-new\n- #91009 checked-new\n- #91003 unchecked-old\n- #91002 checked-old", text);
        Assert.DoesNotContain("WITH A LIVE brain.Check", text);
        Assert.DoesNotContain("WITH NO brain.Check", text);
    }

    [Fact]
    public void MemoryIndexOmitsOfficeIndexAndPrintsEmptyGroups()
    {
        var side = IndexSide() with { Records = Array.Empty<StartRecord>(), Office = new[] { Legacy(93000, ModuleState.IndexName, "hidden office index") with { Lane = "Office" } } };
        var text = MemoryIndex(side);
        Assert.Contains("OFFICE DECISIONS: none.", text);
        Assert.Contains("OFFICE LESSONS WITH A LIVE brain.Check: none.", text);
        Assert.Contains("OFFICE LESSONS WITH NO brain.Check: none.", text);
        Assert.Contains("OTHER OFFICE RECORDS: none.", text);
        Assert.Contains("LEGACY MEMORY: none - this lane has no imported file memory.", text);
        Assert.DoesNotContain("93000", text);
        Assert.DoesNotContain("hidden office index", text);
        var populated = IndexSide();
        Assert.Equal(MemoryIndex(populated), MemoryIndex(populated with { Office = populated.Office.Concat(side.Office).ToList() }));
    }

    [Fact]
    public void MemoryIndexMasksNamesAndDecisionDescriptions()
    {
        var side = IndexSide();
        side = side with
        {
            Office = side.Office.Select(r => r with { Name = r.Name + " Password=Zx9vQ2mT;", Description = r.Description + " Password=Yz8uP3nS;" }).ToList(),
            Records = side.Records.Select(r => r with { Name = r.Name + " Password=Xw7tO4pR;" }).ToList(),
        };
        var text = MemoryIndex(side);
        Assert.DoesNotContain("Zx9vQ2mT", text);
        Assert.DoesNotContain("Yz8uP3nS", text);
        Assert.DoesNotContain("Xw7tO4pR", text);
        Assert.Contains("decision-new Password=[REDACTED len=8]; - description of decision-new Password=[REDACTED len=8];", text);
        Assert.Contains("checked-old Password=[REDACTED len=8];", text);
        Assert.Contains("import-new Password=[REDACTED len=8]; [STALE]", text);
    }

    [Theory]
    [InlineData("records")]
    [InlineData("state")]
    [InlineData("record")]
    [InlineData("board")]
    [InlineData("all")]
    public void MemoryIndexFlagIsRefusedOnEveryOtherPartBeforeAnyRead(string part)
    {
        var args = new[] { "start", "--module", "zz", "--part", part, "--index" };
        Assert.Equal("1", Program.Options.Parse(args).Get("--index"));
        var output = new StringWriter();
        var error = new StringWriter();
        var log = Path.Combine(Path.GetTempPath(), $"kor-index-{Guid.NewGuid():N}.log");
        try
        {
            Assert.Equal(1, Program.Run(args, () => null, output, error, log));
            Assert.Equal("", output.ToString());
            Assert.Contains("--index belongs to --part memory", error.ToString());
            Assert.Equal(0, Program.Run(args.Append("--hook").ToArray(), () => "{}", output, error, log));
            using var json = JsonDocument.Parse(output.ToString());
            Assert.Contains("MISSING", json.RootElement.GetProperty("hookSpecificOutput").GetProperty("additionalContext").GetString());
            Assert.Contains("--index belongs to --part memory", File.ReadAllText(log));
        }
        finally { File.Delete(log); }
    }

    /// <summary>Golden captured/checked against unchanged Memory before commit A: both text and hook-budget renders.
    /// Compares every byte of this fixture, not SQL, hook JSON, or other module data. Same-class miss: a branch used
    /// only by a much larger legacy index could change while this small golden remains identical.</summary>
    [Fact]
    public void MemoryWithoutIndexIsByteForByteThePreIndexRender()
    {
        var side = IndexSide();
        const string expected = """
            KNOWN AT START - MEMORY - module 'zz' (a session-start part beside the record part 'KNOWN AT START' and THE BOARD; read 2031-02-03 04:05).
            This is the module's memory, from the DB. A '[title](file.md)' line below names the record whose name is that file's stem: python -I "C:/VIsual Studio Projects/Framework/tools/kor_brain.py" show --lane "zz" --name <stem> (Office lines: --lane Office). New memories go into the DB (kor record --module "zz" ..., or as this repo's CLAUDE.md says), never into a memory file.
            OFFICE LESSONS (lane 'Office') - every KOR lead gets these, the same day they are learned. They bind here too. Body: "kor" memory --module Office.
            - record #91001 [decision] decision-old - description of decision-old
            - record #91002 [lesson] checked-old - description of checked-old
            - record #91003 [lesson] unchecked-old - description of unchecked-old
            - record #91004 [finding] finding-old - description of finding-old
            - record #91008 [decision] decision-new - description of decision-new
            - record #91009 [lesson] checked-new - description of checked-new
            - record #91010 [lesson] unchecked-new - description of unchecked-new
            - record #91011 [reference] reference-new - description of reference-new
            LEGACY MEMORY (2 rows imported from the file memories - weigh them below every sourced record above; a row imported with its file's SHA-256 goes stale when the file changes, one imported before 168 has no source)
            STALE - the memory file changed since it was imported (read the file, or re-import the lane) (1): import-new
            The lane's curated index, record #92000:
            # Memory Index
            - [old](import-old.md) - curated body
            Imported, not named in the index (1): import-new
            """;
        Assert.Equal(expected.ReplaceLineEndings("\n"), StartRender.Memory(side, 1, 1, null, "kor"));
        Assert.Equal(expected.ReplaceLineEndings("\n").Replace("- MEMORY -", "- MEMORY, page 1 of 1 -"),
                     StartRender.Memory(side, 1, 1, StartRender.HookBudget, "kor"));
    }

    [Fact]
    public void MemoryPagesCarryEveryLineOnceInOrderEachWithinTheBudget()
    {
        var side = Side(null, new[] { Legacy(7, ModuleState.IndexName, Index(120)), Legacy(8, "feedback_one") });   // ~23,500 with office
        var whole = StartRender.Memory(side, 1, 1, null, "kor");
        var wholeBody = Body(whole).Split('\n');
        Assert.True(Body(whole).Length > 2 * StartRender.HookBudget, $"{Body(whole).Length}");
        var pages = Enumerable.Range(1, 4).Select(p => StartRender.Memory(side, p, 4, StartRender.HookBudget, "kor")).ToList();
        Assert.All(pages, p => Assert.True(p.Length <= StartRender.HookBudget, $"{p.Length}"));
        Assert.Equal("", pages[3]);                                                   // past the content: nothing
        Assert.StartsWith("KNOWN AT START - MEMORY, page 1 of 3 - module 'zz'", pages[0]);
        Assert.StartsWith("KNOWN AT START - MEMORY, page 3 of 3 - module 'zz'", pages[2]);
        var joined = pages.Where(p => p.Length > 0).SelectMany(p => Body(p).Split('\n')).ToList();
        Assert.Equal(wholeBody, joined);                                              // every line, once, in order
        Assert.Contains("OFFICE LESSONS (", pages[0]);
        Assert.Contains("never into a memory file", pages[0]);
        Assert.Contains(joined, l => l.StartsWith("- [entry 0119]", StringComparison.Ordinal));
    }

    [Fact]
    public void MemoryPastTheLastWiredPageIsCutThereWithANote()
    {
        var side = Side(null, new[] { Legacy(7, ModuleState.IndexName, Index(400)) });   // ~55,000
        var last = StartRender.Memory(side, 2, 2, StartRender.HookBudget, "kor");
        Assert.True(last.Length <= StartRender.HookBudget, $"{last.Length}");
        Assert.StartsWith("KNOWN AT START - MEMORY, page 2 of 2", last);
        Assert.Matches(@"\.\.\. \[memory continues past page 2 of the session start \(\d+ more page\(s\)\) - kor start --module ""zz"" --part memory --text for all\]", last);
        var lines = last.Split('\n');
        Assert.Matches(@"^- \[entry \d{4}\]\(feedback_entry_\d+\.md\) - m{120}$", lines[^3]);   // the cut is at a whole line (review row 247)
        Assert.StartsWith("!! START PART NEAR FULL:", lines[^1]);
    }

    [Fact]
    public void ALaneWithNoLegacySaysSoOnPageOneAndPrintsNothingAfter()
    {
        var side = Side(null, Array.Empty<StartRecord>(), Array.Empty<StartRecord>());
        Assert.Contains("LEGACY MEMORY: none - this lane has no imported file memory.", StartRender.Memory(side, 1, 4, StartRender.HookBudget, "kor"));
        Assert.Equal("", StartRender.Memory(side, 2, 4, StartRender.HookBudget, "kor"));
        Assert.Throws<ArgumentException>(() => StartRender.Memory(side, 5, 4, StartRender.HookBudget, "kor"));
    }

    [Fact]
    public void ACredentialValueInTheLegacyIndexIsMaskedOnTheMemoryPart()
    {
        // synthetic value (SecretGuardTests' own sample), never a real one
        var side = Side(null, new[] { Legacy(7, ModuleState.IndexName, "# Memory Index\n- the db: Server=srv;Database=db;User Id=u;Password=Zx9vQ2mT;") });
        var page = StartRender.Memory(side, 1, 4, StartRender.HookBudget, "kor");
        Assert.DoesNotContain("Zx9vQ2mT", page);
        Assert.Contains("[REDACTED len=8]", page);
    }

    [Fact]
    public void ChunksAreWholeLinesAndNeverOverTheMax()
    {
        var text = "a\n" + new string('b', 25) + "\nccc\n" + string.Join("\n", Enumerable.Range(0, 30).Select(i => $"line {i}"));
        var chunks = StartRender.Chunk(text, 10);
        Assert.All(chunks, c => Assert.True(c.Length <= 10, c));
        Assert.Equal(text.Replace("\n", ""), string.Concat(chunks).Replace("\n", ""));
        Assert.Contains("line 29", chunks);
    }
}

/// <summary>
/// Board row 1198, LIVE (rolled back): the side parts through the CLI on a real module (KOR.RevitTools: a legacy index
/// over one page, a STATE NOW). Covers: the JSON is SessionStart's, each part within 9,900; a page past the content prints
/// nothing; --page outside --pages and --page on another part are refused; the parts write nothing (the module's
/// brain.Memory and brain.Event counts equal before and after, read on their own connection).
/// Does NOT cover: another module's content (the 6 modules of 3 Nov are measured by the cold test; KOR Website, added 9 Nov, passed its own cold kor start-proof 9 Nov: 6 of 6, 12 of 12 pages, session def864eb).
/// Same-class miss: a valid board page option can still refer to a page whose hook was never installed.
/// </summary>
[Collection(LiveDb.Name)]
public class StartSplitLiveTests
{
    private const string Module = "KOR.RevitTools";

    private static string RepoDir()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Path.Exists(Path.Combine(d.FullName, ".git"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("the test is not running inside the Operations checkout");
    }

    private static (long Memory, long Events) Counts() => BrainDb.Read(KorStandardsConnection.Login.Brain, d =>
    {
        using var c = d.Command("SELECT (SELECT COUNT_BIG(*) FROM brain.Memory WHERE Lane = @m), (SELECT COUNT_BIG(*) FROM brain.Event WHERE Module = @m);", 30);
        c.Parameters.Add("@m", System.Data.SqlDbType.NVarChar, 60).Value = Module;
        using var r = c.ExecuteReader();
        r.Read();
        return (r.GetInt64(0), r.GetInt64(1));
    });

    private static (int Exit, string Out) Run(BrainDb db, params string[] args)
    {
        var output = new StringWriter();
        var cache = Path.Combine(Path.GetTempPath(), $"kor-1198-cache-{Guid.NewGuid():N}");
        var stdin = JsonSerializer.Serialize(new { session_id = "k1198", source = "startup", cwd = RepoDir() });
        var exit = Program.Run(new[] { "start", "--module", Module }.Concat(args).Concat(new[] { "--hook", "--cache-dir", cache }).ToArray(),
                               () => stdin, output, new StringWriter(), Path.Combine(Path.GetTempPath(), $"kor-1198-{Guid.NewGuid():N}.log"), db);
        return (exit, output.ToString());
    }

    private static string Context(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var h = doc.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal("SessionStart", h.GetProperty("hookEventName").GetString());
        return h.GetProperty("additionalContext").GetString()!;
    }

    [Fact]
    public void LiveTheSidePartsPrintSessionStartJsonWithinBudgetAndWriteNothing()
    {
        var before = Counts();
        using (var db = BrainDb.OpenRolledBack())
        {
            var state = Run(db, "--part", "state");
            Assert.Equal(0, state.Exit);
            var st = Context(state.Out);
            Assert.StartsWith($"KNOWN AT START - STATE NOW - module '{Module}'", st);
            Assert.Contains("STATE NOW - the module's current state, from its handover at HEAD (KOR.RevitTools:docs/HANDOVER.md@", st);
            Assert.True(st.Length <= StartRender.HookBudget);
            // The memory pages exactly as the settings wire them: every KOR repo's .claude/settings.json calls
            // --part memory --index --page N --pages 4 (24 of 24 wired memory pages, read 2 Dec). Without --index the live
            // Office records alone fill pages 1-4 and the legacy heading falls past page 4 (row 2196, 2 Dec) - that measured
            // a page budget nobody wires. With --index this goes red when a real session start loses its legacy memory.
            var p1 = Run(db, "--part", "memory", "--index", "--page", "1", "--pages", "4");
            var p2 = Run(db, "--part", "memory", "--index", "--page", "2", "--pages", "4");
            var p3 = Run(db, "--part", "memory", "--index", "--page", "3", "--pages", "4");
            // 3 Nov 12:53-12:55: 41 Office lessons were added and the lane's memory grew past 4 pages, so where the legacy
            // heading lands and whether page 4 is empty are the live data's, not the code's. The heading is on one of the
            // wired pages; "past the content prints nothing" is proved on a page no live lane reaches (20 of 20).
            var p4 = Run(db, "--part", "memory", "--index", "--page", "4", "--pages", "4");
            var past = Run(db, "--part", "memory", "--page", "20", "--pages", "20");
            Assert.Equal((0, 0, 0, 0, 0), (p1.Exit, p2.Exit, p3.Exit, p4.Exit, past.Exit));
            var c1 = Context(p1.Out);
            Assert.StartsWith($"KNOWN AT START - MEMORY, page 1 of ", c1);
            var wired = new[] { p1, p2, p3, p4 }.Where(p => p.Out.Length > 0).Select(p => Context(p.Out)).ToList();
            Assert.Contains("LEGACY MEMORY (", string.Concat(wired));
            Assert.All(wired, c => Assert.True(c.Length <= StartRender.HookBudget));
            Assert.Equal("", past.Out);                                                // past the content: nothing printed
            var r1 = Run(db, "--part", "records", "--page", "1", "--pages", "4");
            var rPast = Run(db, "--part", "records", "--page", "20", "--pages", "20");
            Assert.Equal((0, 0), (r1.Exit, rPast.Exit));
            var rc1 = Context(r1.Out);
            Assert.StartsWith("KNOWN AT START - RECORDS, page 1 of ", rc1);
            Assert.True(rc1.Length <= StartRender.HookBudget, $"{rc1.Length}");
            Assert.Equal("", rPast.Out);
            var rec = Context(Run(db, "--part", "record").Out);
            Assert.Contains("--part records --text", rec);                                // the record part names the records pages
            Assert.DoesNotContain("- record #", rec.Split("LAST EVENTS")[0].Split("RECORDS (current)")[^1]);
            Assert.Contains(StartRender.PartsLine(Module), rec);
            Assert.DoesNotContain("LEGACY MEMORY (", rec);
        }
        Assert.Equal(before, Counts());
    }

    /// <summary>
    /// The red test for row 1198 on the real handovers: the STATE NOW part holds the section as `git show HEAD:path` gives
    /// it (read here with git itself, not through kor), whole, for each KOR module. Before 1198 KOR.Drafter's was cut at
    /// 3,000 of 7,330 chars and this failed.
    /// </summary>
    [Theory]
    [InlineData("KOR.Drafter")]
    [InlineData("Framework")]
    [InlineData("Operations")]
    [InlineData("NetworkOps")]
    [InlineData("KOR.RevitTools")]
    [InlineData("KOR Inspections Bookings")]
    [InlineData("StandardDetails")]
    public void LiveTheStatePartHoldsTheHandoversStateNowWholeAsGitShowsIt(string module)
    {
        var dir = RepoLocator.Find(module, RepoDir());
        Assert.NotNull(dir);
        using var db = BrainDb.OpenRolledBack();
        var output = new StringWriter();
        var stdin = JsonSerializer.Serialize(new { session_id = "k1198", source = "startup", cwd = dir });
        Assert.Equal(0, Program.Run(new[] { "start", "--module", module, "--part", "state", "--hook", "--cache-dir",
                                            Path.Combine(Path.GetTempPath(), $"kor-1198-cache-{Guid.NewGuid():N}") },
                                    () => stdin, output, new StringWriter(), Path.Combine(Path.GetTempPath(), $"kor-1198-{Guid.NewGuid():N}.log"), db));
        var text = Context(output.ToString());
        Assert.True(text.Length <= StartRender.HookBudget, $"{text.Length}");
        var cite = System.Text.RegularExpressions.Regex.Match(text, $@"from its handover at HEAD \({System.Text.RegularExpressions.Regex.Escape(module)}:(?<p>[^@]+)@");
        Assert.True(cite.Success, text[..Math.Min(400, text.Length)]);
        var psi = new System.Diagnostics.ProcessStartInfo("git", $"show HEAD:{cite.Groups["p"].Value}")
        {
            WorkingDirectory = dir!, RedirectStandardOutput = true, UseShellExecute = false, StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        using var p = System.Diagnostics.Process.Start(psi)!;
        var file = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        var section = HandoverState.StateNow(file);
        Assert.NotNull(section);
        Assert.DoesNotContain("[STATE NOW cut at", text);
        Assert.Contains(SecretGuard.Mask(section)!, text);
    }

    /// <summary>Review row 247: the board part through the CLI hook path (an empty-page check placed before the board
    /// block threw on it, and a hook failure is silent). THE BOARD must arrive, within budget.</summary>
    [Fact]
    public void LiveTheBoardHookStillPrintsTheBoard()
    {
        using var db = BrainDb.OpenRolledBack();
        var r = Run(db, "--part", "board", "--owner", "Revit Tools");
        Assert.Equal(0, r.Exit);
        var text = Context(r.Out);
        Assert.StartsWith("THE BOARD", text);
        Assert.True(text.Length <= StartRender.HookBudget, $"{text.Length}");
    }

    [Theory]
    [InlineData("--part", "memory", "--page", "3", "--pages", "2")]
    [InlineData("--part", "state", "--page", "1")]
    [InlineData("--part", "memory", "--page", "x")]
    [InlineData("--part", "nonsense")]
    [InlineData("--part", "records", "--page", "5", "--pages", "4")]
    [InlineData("--part", "record", "--page", "1")]
    public void LiveABadPartOrPageIsRefused(params string[] args)
    {
        // without --hook (a hook-mode failure is logged and exits 0 by design, review row 146)
        using var db = BrainDb.OpenRolledBack();
        var error = new StringWriter();
        Assert.Equal(1, Program.Run(new[] { "start", "--module", Module, "--text" }.Concat(args).ToArray(), () => null, new StringWriter(), error,
                                    Path.Combine(Path.GetTempPath(), $"kor-1198-{Guid.NewGuid():N}.log"), db));
        Assert.StartsWith("kor: ", error.ToString());
    }
}
