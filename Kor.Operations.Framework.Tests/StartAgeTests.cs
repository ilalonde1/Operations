using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Records;
using Kor.Operations.Framework.Start;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// STATE NOW age: decision timestamps, lane/status boundaries, clock allowance, all three renderers and their cuts,
/// real git file history, and SQL timestamps/view exclusions in a rolled-back zz-test lane.
/// Does not judge contradiction, cache freshness, or the truth of a handover. Same-class miss: recommitting an
/// unchanged STATE NOW alongside an unrelated edit to its handover makes an older decision disappear from the line.
/// </summary>
[Collection(LiveDb.Name)]
public class StartAgeTests
{
    private const string Lane = "zz-test-age";
    private const string Older = "STATE NOW is older than decision";
    private const string Unknown = "STATE NOW's age could not be checked";
    private static readonly DateTimeOffset CommitAt = new(2026, 1, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly ResumeChoice Resume = new(null, "test", Array.Empty<ResumeRow>());

    // Allow this test-only commit to compile on the unchanged baseline. Missing init properties leave the fixture
    // unchanged there; the rendered-output assertions fail, rather than a build failure standing in for a red case.
    private static T Init<T>(T value, string property, object? data) where T : class
    {
        typeof(T).GetProperty(property)?.SetValue(value, data);
        return value;
    }

    private static DateTimeOffset? TimeOf<T>(T value, string property) where T : class =>
        (DateTimeOffset?)typeof(T).GetProperty(property)?.GetValue(value);

    private static HandoverState Handover(DateTimeOffset? at = null, string? why = null, bool asked = true) =>
        Init(Init(new HandoverState("sample-repo", "docs/HANDOVER.md", new string('a', 40), new string('b', 40),
            "## STATE NOW\n- sample state", true, null), "LastChangedAt", asked && why is null ? at ?? CommitAt : null), "AgeWhy", why);

    private static StartRecord Decision(int id = 11, int minutes = 3, string status = "current", string kind = "decision", string lane = Lane) =>
        Init(new StartRecord(id, lane, $"sample-{id}", kind, "sample description", null, status,
            "session", null, null, null, "sample source", null, null, null), "CreatedAtUtc", CommitAt.AddMinutes(minutes));

    private static StartSide Side(HandoverState? h, params StartRecord[] records) => new(Lane, CommitAt, records, h);

    private static ModuleState State(StartSide side) => new(side.Module, side.ReadAt,
        new FreshnessReport(Array.Empty<Checked>(), new Dictionary<string, string?>(), true), side.Records,
        Array.Empty<StartRecord>(), side.Office, Resume, null, Array.Empty<StoredEvent>(), Array.Empty<string>()) { Handover = side.Handover };

    private static string Render(StartSide side, string renderer) => renderer switch
    {
        "state" => StartRender.State(side, null),
        "record" => StartRender.Record(State(side), null, "kor"),
        _ => StartRender.PagesBody(side, Resume, null, "kor"),
    };

    private static string Stamp(DateTimeOffset t) => t.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    private static string Expected(int id = 11, int minutes = 3) =>
        $"{Older} #{id} sample-{id} ({Stamp(CommitAt.AddMinutes(minutes))}): that decision wins where they differ - read it.";

    private static void UnderHeading(string text, string line)
    {
        var lines = text.Split('\n');
        var heading = Array.FindIndex(lines, l => l.StartsWith("STATE NOW - the module's current state", StringComparison.Ordinal));
        Assert.True(heading >= 0);
        Assert.Equal(line, lines[heading + 1]);
        Assert.Equal("the handover has uncommitted changes - commit them to show them here", lines[heading + 2]);
    }

    [Theory]
    [InlineData("state")]
    [InlineData("record")]
    [InlineData("pages")]
    public void NewerDecisionIsNamedDirectlyUnderTheHeadingInEveryRenderer(string renderer) =>
        UnderHeading(Render(Side(Handover(), Decision()), renderer), Expected());

    [Theory]
    [InlineData("state")]
    [InlineData("record")]
    [InlineData("pages")]
    public void NewerStaleDecisionStillGivesTheAgeLine(string renderer) =>
        UnderHeading(Render(Side(Handover(), Decision(status: "stale")), renderer), Expected());

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void OnlyMoreThanTwoMinutesIsKnownToBeNewer(int minutes, bool newer)
    {
        var text = Render(Side(Handover(), Decision(minutes: minutes)), "state");
        if (newer) Assert.Contains(Expected(minutes: minutes), text);
        else Assert.DoesNotContain(Older, text);
    }

    [Fact]
    public void OneTickBeyondTheAllowanceCounts()
    {
        var r = Init(Decision(), "CreatedAtUtc", CommitAt.AddMinutes(2).AddTicks(1));
        Assert.Contains(Expected(minutes: 2), Render(Side(Handover(), r), "state"));
    }

    [Fact]
    public void TheSameInstantWithAnotherOffsetIsNotNewer()
    {
        var r = Init(Decision(), "CreatedAtUtc", CommitAt.ToOffset(TimeSpan.FromHours(9)));
        Assert.DoesNotContain(Older, Render(Side(Handover(), r), "state"));
    }

    [Theory]
    [InlineData("finding", "current")]
    [InlineData("lesson", "current")]
    [InlineData("reference", "current")]
    [InlineData("decision", "retired")]
    [InlineData("decision", "superseded")]
    public void NonDecisionsAndWithdrawnDecisionsDoNotGiveTheLine(string kind, string status) =>
        Assert.DoesNotContain(Older, Render(Side(Handover(), Decision(kind: kind, status: status)), "state"));

    [Fact]
    public void NoDecisionsOrAnUndatedDecisionGivesNoLine()
    {
        Assert.DoesNotContain(Older, Render(Side(Handover()), "state"));
        Assert.DoesNotContain(Older, Render(Side(Handover(), Init(Decision(), "CreatedAtUtc", null)), "state"));
    }

    [Theory]
    [InlineData("state")]
    [InlineData("record")]
    [InlineData("pages")]
    public void OfficeListAndAnotherLaneAreExcluded(string renderer)
    {
        // Even a misfiled same-lane row in Office is excluded: list membership matters too.
        var side = Side(Handover(), Decision(lane: "another-lane")) with { Office = new[] { Decision(), Decision(12, lane: "Office") } };
        Assert.DoesNotContain(Older, Render(side, renderer));
    }

    [Fact]
    public void ThreeNewerDecisionsNameTheNewestTimeThenTheOtherIds()
    {
        var side = Side(Handover(), Decision(90, 4), Decision(5, 10), Decision(60, 7));
        var line = $"{Older} #5 sample-5 ({Stamp(CommitAt.AddMinutes(10))}) and 2 more: #60, #90: that decision wins where they differ - read it.";
        UnderHeading(Render(side, "state"), line);
    }

    [Fact]
    public void SevenNewerDecisionsKeepTheTrueCountAndOnlyFiveIdsUnder400Characters()
    {
        var rows = Enumerable.Range(1, 7).Select(i => Decision(100 - i, i + 3) with { Name = new string('n', 120) }).ToArray();
        var text = Render(Side(Handover(), rows), "state");
        var line = Assert.Single(text.Split('\n'), l => l.StartsWith(Older, StringComparison.Ordinal));
        Assert.StartsWith($"{Older} #93 {new string('n', 120)} ({Stamp(CommitAt.AddMinutes(10))}) and 6 more: #94, #95, #96, #97:", line);
        Assert.Equal(5, Regex.Matches(line, @"#\d+").Count);
        Assert.True(line.Length < 400, $"{line.Length} chars");
    }

    [Theory]
    [InlineData("timed out")]
    [InlineData("failed")]
    [InlineData("no output")]
    [InlineData("unparseable")]
    public void UnreadableCommitTimeSaysWhyInEveryRenderer(string why)
    {
        foreach (var renderer in new[] { "state", "record", "pages" })
        {
            var text = Render(Side(Handover(why: why), Decision()), renderer);
            UnderHeading(text, $"{Unknown} ({why}): a newer decision in this lane may overrule it.");
            Assert.DoesNotContain(Older, text);
            Assert.Equal(1, text.Split('\n').Count(l => l.StartsWith(Unknown, StringComparison.Ordinal)));
        }
    }

    [Theory]
    [InlineData("state")]
    [InlineData("record")]
    [InlineData("pages")]
    public void NotAskedOrNoSectionHasNoAgeLine(string renderer)
    {
        foreach (var h in new[] { Handover(asked: false), Handover() with { Section = null }, Handover(why: "failed") with { Section = null }, null })
        {
            var text = Render(Side(h, Decision()), renderer);
            Assert.DoesNotContain(Older, text);
            Assert.DoesNotContain(Unknown, text);
        }
    }

    private static string LongSection => "## STATE NOW\n" + string.Join("\n", Enumerable.Repeat(new string('s', 74), 200));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StateCutKeepsTheAgeLineAndEndsWithTheCutNote(bool unknown)
    {
        var side = Side(Handover(why: unknown ? "timed out" : null) with { Section = LongSection }, Decision());
        var text = StartRender.State(side, StartRender.HookBudget);
        Assert.True(text.Length <= StartRender.HookBudget, $"{text.Length} chars");
        Assert.Contains(unknown ? Unknown : Expected(), text);
        Assert.StartsWith("... [STATE NOW cut at", text.Split('\n')[^1]);
    }

    [Fact]
    public void RecordWithEverySectionAtItsFloorStillKeepsTheAgeLine()
    {
        var side = Side(Handover() with { Section = LongSection }, Decision());
        var five = Decision(1, kind: "reference") with { Name = ModuleState.FiveQuestionsName, Body = new string('q', 15000) };
        var s = State(side) with
        {
            Records = side.Records.Append(five).ToArray(),
            OpenIssues = Enumerable.Range(10000, 1100).Select(i => Decision(i, kind: "issue")).ToArray(),
            Resume = new ResumeChoice(new ResumeRow(8, new string('r', 4000), "test", CommitAt, null, false, false), "test", Array.Empty<ResumeRow>()),
        };
        var text = StartRender.Record(s, StartRender.HookBudget, "kor");
        Assert.Equal(StartRender.HookBudget, text.Length);
        Assert.Contains(Expected(), text);
        Assert.Contains("[STATE NOW cut at the session-start limit", text);
        Assert.EndsWith("... [cut at the session-start limit: every section is at its floor - kor start --text for all]", text);
    }

    [Fact]
    public void PageOneKeepsTheAgeLineAsLineTwoOfTheFirstBlock()
    {
        var side = Side(Handover() with { Section = LongSection }, Decision());
        var pages = StartRender.BuildPages(side, Resume, null, "kor");
        Assert.True(pages.Pages.Count > 1);
        UnderHeading(pages.Pages[0], Expected());
        Assert.Equal(Expected(), pages.Pages[0].Split('\n')[1]);
        Assert.True(pages.Pages[0].Length <= StartRender.PageRoom);
    }

    [Theory]
    [InlineData("docs/HANDOVER.md", false)]
    [InlineData("docs/LEAD-HANDOVER-x.md", true)]
    public void GitReadsTheHandoversCommitterTimeNotHeadOrAuthorTime(string path, bool cited)
    {
        var root = Path.Combine(Path.GetTempPath(), $"kor-age-{Guid.NewGuid():N}");
        var repo = Path.Combine(root, "sample-repo");
        var noHooks = Path.Combine(root, "no-hooks");
        Directory.CreateDirectory(Path.Combine(repo, "docs"));
        Directory.CreateDirectory(noHooks);
        string G(string? date, params string[] args)
        {
            var psi = new ProcessStartInfo("git") { WorkingDirectory = repo, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in new[] { "-c", $"core.hooksPath={noHooks}", "-c", "commit.gpgsign=false", "-c", "user.name=age-test", "-c", "user.email=age@test" }.Concat(args))
                psi.ArgumentList.Add(a);
            if (date is not null) psi.Environment["GIT_COMMITTER_DATE"] = date;
            using var p = Process.Start(psi)!;
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(20000)) { p.Kill(entireProcessTree: true); Assert.Fail("throwaway git timed out"); }
            Assert.True(p.ExitCode == 0, stderr.GetAwaiter().GetResult());
            return stdout.GetAwaiter().GetResult().Trim();
        }
        try
        {
            G(null, "init", "-q", "-b", "main");
            File.WriteAllText(Path.Combine(repo, path), "## STATE NOW\n- sample state");
            G(null, "add", "--", path);
            G("2026-01-02T04:00:00-08:00", "commit", "-qm", "handover", "--date=2025-01-01T00:00:00Z");
            File.WriteAllText(Path.Combine(repo, "other.txt"), "unrelated");
            G(null, "add", "other.txt");
            G("2026-01-03T12:00:00Z", "commit", "-qm", "unrelated");
            var five = cited ? Decision(kind: "reference") with { Name = ModuleState.FiveQuestionsName, SourceKind = "git", SourceRepo = "sample-repo", SourcePath = path } : null;
            var h = HandoverState.Read(five, "sample-repo", repo);
            Assert.Equal(path, h.Path);
            Assert.Equal("## STATE NOW\n- sample state", h.Section);
            Assert.Equal(G(null, "rev-parse", "HEAD"), h.Commit);
            Assert.Equal(CommitAt, TimeOf(h, "LastChangedAt"));
        }
        finally
        {
            foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LiveViewExcludesWithdrawnDecisionsAndCarriesTheDatabaseTimeThroughBothReads()
    {
        using var db = BrainDb.OpenRolledBack();
        var lane = $"zz-test-age-{Guid.NewGuid():N}";
        NewRecord New(string name, string kind = "decision") => new(lane, name, kind, "sample description", "sample body", "age-test", SourceKind: "session", SourceRef: "age-test");
        var old = RecordStore.Insert(db, New("sample-replaced"));
        var replacement = RecordStore.Supersede(db, old, New("sample-replacement", "reference"), "age-test", "test replacement");
        var retired = RecordStore.Insert(db, New("sample-retired"));
        RecordStore.Withdraw(db, retired, "age-test", "test withdrawal");
        var h = Handover();
        var before = ModuleState.ReadSide(db, lane, null, handover: false) with { Handover = h };
        Assert.DoesNotContain(before.Records, r => r.Id == old || r.Id == retired);
        Assert.Contains(before.Records, r => r.Id == replacement);
        Assert.DoesNotContain(Older, StartRender.State(before, null));
        var live = RecordStore.Insert(db, New("sample-live"));
        var issue = RecordStore.InsertIssue(db, New("sample-open", "issue") with { CheckKind = "test", CheckRef = "sample/x.csproj|Sample.Check" });
        var at = RecordStore.Get(db, live)!.CreatedAtUtc!.Value;
        Assert.True(at > CommitAt.AddMinutes(2));
        var side = ModuleState.ReadSide(db, lane, null, handover: false) with { Handover = h };
        var state = ModuleState.Read(db, lane, new ModuleState.Start(null, "startup")) with { Handover = h };
        Assert.Contains(state.OpenIssues, r => r.Id == issue && r.CheckRef == "sample/x.csproj|Sample.Check");
        foreach (var rows in new[] { side.Records, state.Records })
            Assert.Equal(at, TimeOf(Assert.Single(rows, r => r.Id == live), "CreatedAtUtc"));
        var expected = $"{Older} #{live} sample-live ({Stamp(at)}): that decision wins where they differ - read it.";
        Assert.Contains(expected, StartRender.State(side, null));
        Assert.Contains(expected, StartRender.Record(state, null, "kor"));
    }
}
