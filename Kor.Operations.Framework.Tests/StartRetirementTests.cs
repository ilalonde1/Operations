using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enroll;
using Kor.Operations.Framework.Records;
using Kor.Operations.Framework.Start;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Row 2196 B: differential pins captured before the cut, plus refusal cases red before it.
/// Covers the exact kept renders for one synthetic side, and public CLI exit codes/messages without a DB read.
/// Does not prove every live lane, hook delivery order or long-content branches; existing budget tests cover those.
/// The records summary referral is the later start-page change to the record golden. A very long newest-name list
/// could still need compaction that this short fixture never exercises.
/// Invalid-part messages include the later RESUME side part; kept-render bytes remain unchanged.
/// </summary>
public class StartRetirementTests
{
    [Theory]
    [InlineData("record")]
    [InlineData("state")]
    [InlineData("memory-index")]
    [InlineData("records")]
    public void KeptPartIsByteForByteThePreRetirementRender(string part)
    {
        // Same hand-built side as MemoryWithoutIndexIsByteForByteThePreIndexRender, with a fixed handover.
        var side = StartSplitTests.IndexSide() with
        {
            Handover = new HandoverState("Framework", "docs/HANDOVER.md", new string('c', 40), new string('b', 40),
                "## STATE NOW\n- Keep the current work.", false, null),
        };
        var state = new ModuleState(side.Module, side.ReadAt,
            new FreshnessReport(Array.Empty<Checked>(), new Dictionary<string, string?> { ["Framework"] = new string('c', 40) }, true),
            side.Records, Array.Empty<StartRecord>(), side.Office,
            new ResumeChoice(new ResumeRow(9, "RESUME-START\nThe next step stays here.", "lead", side.ReadAt, "s1", false, true),
                "fixture", Array.Empty<ResumeRow>()), null, Array.Empty<Kor.Operations.Framework.Capture.StoredEvent>(), Array.Empty<string>())
        { Handover = side.Handover };
        var actual = part switch
        {
            "record" => StartRender.Record(state, StartRender.HookBudget, split: true, "kor"),
            "state" => StartRender.State(side, StartRender.HookBudget),
            "memory-index" => StartRender.Memory(side, 1, 1, StartRender.HookBudget, "kor", index: true),
            "records" => StartRender.RecordsPage(side, 1, 1, StartRender.HookBudget, "kor"),
            _ => throw new ArgumentException(part),
        };
        var expected = part switch
        {
            "record" => """
                Everything a session started here knows at start is on this page and its KNOWN AT START parts (STATE NOW, RECORDS, MEMORY) and THE BOARD. Anything not on them was NOT read - answer 'not checked', never a value. A command written as text runs nothing and returns nothing: never write a tool call or its result yourself - a result you did not receive from a real tool call is invented.
                KNOWN AT START - module 'zz' (KorStandards brain, read 2031-02-03 04:05). Ids: record #N = brain.Memory, resume LaneState #N = brain.LaneState, event #N = brain.Event. A record's body: "kor" memory --module "zz"; this page uncut: kor start --module "zz" --text.
                HEAD: Framework ccccccc | freshness: 0 current, 0 stale, 0 unverifiable | open issues: 0 | resolutions in history: 0
                FIVE QUESTIONS: no _five-questions record in this module - read its handover (docs/HANDOVER.md) for them.
                STATE NOW, the RECORDS (decisions, lessons, findings, dead ends), OFFICE LESSONS and LEGACY MEMORY are not on this part: each is a session-start part of its own beside it (blocks headed 'KNOWN AT START - STATE NOW', 'KNOWN AT START - RECORDS, page N of M' and 'KNOWN AT START - MEMORY, page N of M'). A part not in your context was not read - answer what it would hold 'not checked'; all of it: kor start --module "zz" --text.
                RESUME - LaneState #9, written 2031-02-03 04:05 by lead (session s1); chosen: fixture:
                RESUME-START
                The next step stays here.
                OPEN ISSUES: none.
                STALE: none - every source-cited record read matches HEAD.
                RECORDS (current): 0 decisions, 1 lessons, 0 findings, 0 dead ends, 0 other - on the session-start part 'KNOWN AT START - RECORDS, newest N per kind' beside this one; all: kor start --module "zz" --part records --text
                LAST EVENTS: none recorded for this module.
                """,
            "state" => """
                KNOWN AT START - STATE NOW - module 'zz' (a session-start part beside the record part 'KNOWN AT START' and THE BOARD; read 2031-02-03 04:05).
                STATE NOW - the module's current state, from its handover at HEAD (Framework:docs/HANDOVER.md@ccccccc blob bbbbbbb):
                ## STATE NOW
                - Keep the current work.
                """,
            "memory-index" => """
                KNOWN AT START - MEMORY, page 1 of 1 - module 'zz' (a session-start part beside the record part 'KNOWN AT START' and THE BOARD; read 2031-02-03 04:05).
                This is an index - an Office decision is whole; every other record is its id and name. One record's body: python -I "C:/VIsual Studio Projects/Framework/tools/kor_brain.py" show --lane "zz" --name <name> (Office lines: --lane Office). Records for a task: "kor" recall --module "zz" "<task in plain words>". New memories go into the DB (kor record --module "zz" ..., or as this repo's CLAUDE.md says), never into a memory file.
                OFFICE DECISIONS (2, whole, newest first):
                - record #91008 [decision] decision-new - description of decision-new
                - record #91001 [decision] decision-old - description of decision-old
                OFFICE LESSONS WITH A LIVE brain.Check (2, newest first):
                - #91009 checked-new
                - #91002 checked-old
                OFFICE LESSONS WITH NO brain.Check (2, newest first):
                - #91010 unchecked-new
                - #91003 unchecked-old
                OTHER OFFICE RECORDS (2, newest first):
                - #91011 [reference] reference-new
                - #91004 [finding] finding-old
                LEGACY MEMORY (2 rows imported from the file memories - weigh them below every sourced record; ids and names):
                - #92003 import-new [STALE]
                - #92001 import-old
                """,
            "records" => """
                KNOWN AT START - RECORDS, page 1 of 1 - module 'zz' (a session-start part beside the record part 'KNOWN AT START' and THE BOARD; read 2031-02-03 04:05).
                The module's current sourced records (brain.Memory), newest first in each kind. A record's body: "kor" memory --module "zz". Listed by their stored status: this start's freshness check is on the record part, and a record its STALE section names is stale here too.
                LESSONS (1, current, newest first):
                - record #92002 [lesson] rec-lesson-92002 - desc 92002 dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd (Framework:docs/X.md@aaaaaaa)
                DECISIONS: none current.
                FINDINGS: none current.
                DEAD ENDS: none current.
                OTHER: none current.
                """,
            _ => throw new ArgumentException(part),
        };
        Assert.Equal(expected.ReplaceLineEndings("\n"), actual);
    }

    private static (int Exit, string Out, string Error) Run(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        return (Program.Run(args, output, error), output.ToString(), error.ToString());
    }

    [Fact]
    public void PagesPartIsRefusedLikeAnUnknownPart()
    {
        // --index stops the old pages implementation before any database access in commit A.
        var result = Run("start", "--module", "zz", "--part", "pages", "--index");
        Assert.Equal((1, "", "kor: --part is record, resume, state, memory, records, board or all, not 'pages'" + Environment.NewLine), result);
        var unknown = Run("start", "--module", "zz", "--part", "unknown-part", "--index");
        Assert.Equal(result, unknown with { Error = unknown.Error.Replace("unknown-part", "pages", StringComparison.Ordinal) });
    }

    [Theory]
    [InlineData("--pages-wired")]
    [InlineData("--unknown-start-option")]
    public void RemovedOrUnknownStartOptionIsRefusedBeforeAnyRead(string option)
    {
        // Base silently ignores unknown options; --index on state safely stops it there.
        var result = Run("start", "--module", "zz", "--part", "state", option, "40", "--index");
        Assert.Equal((1, "", $"kor: unknown option '{option}'" + Environment.NewLine), result);
    }

    [Theory]
    [InlineData("start-gate")]
    [InlineData("start-proof")]
    [InlineData("read")]
    public void RetiredVerbIsUnknownInPlainAndHookModes(string verb)
    {
        var unknown = Run("unknown-verb");
        Assert.Equal(2, unknown.Exit);
        Assert.Equal("", unknown.Out);
        Assert.StartsWith("usage: kor --version | kor ping [--hook]" + Environment.NewLine, unknown.Error);
        Assert.Equal(unknown, Run(verb));
        var hook = Run("unknown-verb", "--hook");
        Assert.Equal(0, hook.Exit);
        Assert.Equal("", hook.Error);
        Assert.StartsWith("kor: unknown verb 'unknown-verb' - ", hook.Out);
        Assert.Equal((0, hook.Out.Replace("unknown-verb", verb, StringComparison.Ordinal), ""), Run(verb, "--hook"));
    }

    [Fact]
    public void HelpNamesNoneOfTheRetiredSurface()
    {
        var help = Run("--help");
        Assert.Equal(2, help.Exit); // the existing help/usage exit code
        Assert.Equal("", help.Out);
        Assert.StartsWith("usage: kor --version | kor ping [--hook]" + Environment.NewLine, help.Error);
        foreach (var removed in new[] { "kor read ", "start-gate", "start-proof", "--pages-wired", "|pages|" })
            Assert.DoesNotContain(removed, help.Error);
    }

    [Fact]
    public void EnrollReportsRetiredPagesAsAnInvalidStart()
    {
        // The retired part is still refused by start, and the shared validation now reports that refusal at enrollment.
        var settings = JsonSerializer.Serialize(new { hooks = new { SessionStart = new[] { new { hooks = new[]
        {
            new { type = "command", command = "kor.exe start --module zz --part pages --page 2 --pages 3 --hook" },
        } } } } });
        var baseline = EnrollCheck.SettingsFindings("{\"hooks\":{}}", "zz");
        var findings = EnrollCheck.SettingsFindings(settings, "zz");
        Assert.Equal(baseline.Count + 1, findings.Count);
        Assert.Equal("SessionStart kor start --part pages: --part is record, resume, state, memory, records, board or all, not 'pages'",
                     Assert.Single(findings.Except(baseline)));
    }
}
