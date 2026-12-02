using System.Data;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enroll;
using Kor.Operations.Framework.Records;
using Kor.Operations.Framework.Start;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Resume budget/selection/isolation contract: whole and overflowing side pages, split record pointers under 245 stale
/// and 205 unverifiable ids, shared result-set selection including transcript compaction, CLI cache and paired wiring.
/// Round-one bytes are hashed on the EXISTING StartTests/StartSplitTests fixtures (only clock stamps normalized).
/// No DB writes, hook edits or installed execution. Does not prove SQL candidate acquisition or concurrent snapshots;
/// a resume longer than 9,900 is still cut, now with the whole page to itself. Missing hooks cannot emit warnings.
/// </summary>
public class StartResumeTests
{
    private static readonly DateTimeOffset Now = new(2031, 2, 3, 4, 5, 0, TimeSpan.Zero);
    private static readonly BindingFlags Hidden = BindingFlags.Static | BindingFlags.NonPublic;
    private static string Body(int length) => string.Join("\n", Enumerable.Range(0, length / 100)
        .Select(i => $"resume line {i:D3} " + new string('r', 83))) + "\n" + new string('z', length % 100);
    private static ModuleState State(int length = 2775)
    {
        var row = new ResumeRow(91, Body(length), "lead", Now, "session-A", false, true);
        return new ModuleState("zz", Now, new FreshnessReport(Array.Empty<Checked>(), new Dictionary<string, string?>(), false),
            Array.Empty<StartRecord>(), Array.Empty<StartRecord>(), Array.Empty<StartRecord>(),
            new ResumeChoice(row, "fixture choice", new[] { row with { Id = 90, Session = "other" } }),
            new StoredEvent(71, Now, "zz", "session-end", null, null, null, "exit", null, "lead", "other"),
            Array.Empty<StoredEvent>(), Array.Empty<string>());
    }
    private static StartSide Side(ModuleState s)
    {
        var side = new StartSide(s.Module, s.ReadAt, s.Records, s.Handover);
        var resume = typeof(StartSide).GetProperty("Resume");
        Assert.NotNull(resume);
        resume!.SetValue(side, s.Resume);
        var end = typeof(StartSide).GetProperty("LastSessionEnd");
        Assert.NotNull(end);
        end!.SetValue(side, s.LastSessionEnd);
        return side;
    }
    private static string Resume(StartSide side, int? budget = 9900)
    {
        var method = typeof(StartRender).GetMethod("Resume");
        Assert.NotNull(method);
        return (string)method!.Invoke(null, new object?[] { side, budget })!;
    }
    private static string Record(ModuleState s, bool split, bool resumePart, int? budget = 9900)
    {
        var method = typeof(StartRender).GetMethods().SingleOrDefault(m => m.Name == "Record" && m.GetParameters().Length == 5);
        Assert.NotNull(method);
        return (string)method!.Invoke(null, new object?[] { s, budget, split, "kor", resumePart })!;
    }
    [Fact]
    public void Resume2775IsWholeWithEndAndOtherResumes()
    {
        var s = State();
        Assert.Equal(2775, s.Resume.Chosen!.ResumeBlock.Length);
        var text = Resume(Side(s));
        Assert.StartsWith("KNOWN AT START - RESUME - module 'zz'", text);
        Assert.Contains(s.Resume.Chosen.ResumeBlock, text);
        Assert.Contains("LAST SESSION END: event #71", text);
        Assert.Contains("- LaneState #90 ", text);
        Assert.DoesNotContain("cut", text);
        Assert.DoesNotContain("NEAR FULL", text);
    }
    [Theory]
    [InlineData(9950)]
    [InlineData(8800)]
    public void ResumeHookCapsWholeLinesWithModuleCommandAndWarns(int length)
    {
        var s = State(length);
        var whole = Resume(Side(s), null);
        var text = Resume(Side(s));
        Assert.Contains(s.Resume.Chosen!.ResumeBlock.Trim(), whole);
        Assert.DoesNotContain("NEAR FULL", whole);
        Assert.InRange(text.Length, 1, 9900);
        Assert.Contains("START PART NEAR FULL: the RESUME section is", text);
        if (length == 9950)
        {
            Assert.Contains("... [resume cut", text);
            Assert.Contains("kor start --module \"zz\" --text", text);
        }
        foreach (var line in text.Split('\n').Where(l => l.StartsWith("resume line ")))
            Assert.Contains(line, s.Resume.Chosen.ResumeBlock.Split('\n'));
    }
    [Fact]
    public void SplitRecordPointerKeepsEveryIdUnderTheReportedFloorPressure()
    {
        var rows = Enumerable.Range(100000, 450).Select((id, i) => new Checked(id, "zz", "stale-" + id,
            "finding", "git", "Framework", "docs/HANDOVER.md", new string('a', 40), new string('b', 40),
            i < 245 ? Verdict.Stale : Verdict.Unverifiable, "changed")).ToArray();
        var s = State() with {
            Fresh = new FreshnessReport(rows, new Dictionary<string, string?>(), false),
            Records = new[] { new StartRecord(5, "zz", ModuleState.FiveQuestionsName, "reference", "five", "1. Where are we?",
                "current", "session", null, null, null, "fixture citation " + new string('q', 1800), null, null, null) }
        };
        var before = StartRender.Record(s, 9900, true, "kor");
        Assert.Contains("resume cut at 1500", before);
        var text = Record(s, true, true);
        var pointer = Assert.Single(text.Split('\n'), l => l.StartsWith("RESUME:"));
        Assert.Contains("LaneState #91 (written", pointer);
        Assert.Contains("by lead, session session-A)", pointer);
        Assert.Contains("'KNOWN AT START - RESUME'", pointer);
        Assert.EndsWith("all: kor start --module \"zz\" --part resume --text", pointer);
        Assert.Contains("'KNOWN AT START - RESUME'", text.Split('\n').Single(l => l.StartsWith("STATE NOW,")));
        Assert.DoesNotContain("resume line", text);
        Assert.DoesNotContain("LAST SESSION END", text);
        Assert.DoesNotContain("Other recent resumes", text);
        foreach (var row in rows) Assert.Contains("#" + row.Id, text);
        Assert.InRange(text.Length, 1, 9900);
    }
    [Fact]
    public void NoChosenResumeExplainsWhyAndTextIgnoresResumePart()
    {
        var s = State();
        Assert.Equal(StartRender.Record(s, null, false, "kor"), Record(s, false, true, null));
        Assert.Contains(s.Resume.Chosen!.ResumeBlock, Record(s, false, true, null));
        s = s with { Resume = new ResumeChoice(null, "none eligible", Array.Empty<ResumeRow>()) };
        Assert.Contains("RESUME: none eligible", Record(s, true, true));
        Assert.DoesNotContain("LAST SESSION END", Record(s, true, true));
    }
    [Theory]
    [InlineData("startup", false, 3)]
    [InlineData("compact", false, 2)]
    [InlineData("compact", true, 0)]
    public void SharedReadChoosesTheSameResumeForRecordAndSide(string source, bool transcript, int expected)
    {
        var path = Path.Combine(Path.GetTempPath(), "kor-resume-" + Guid.NewGuid().ToString("N") + ".jsonl");
        try
        {
            var at = DateTimeOffset.Now;
            if (transcript) File.WriteAllText(path, JsonSerializer.Serialize(new { isCompactSummary = true,
                timestamp = at.AddMinutes(1), message = new { content = "NEWEST TRANSCRIPT" } }));
            var start = new ModuleState.Start("own", source, transcript ? path : null);
            var candidates = new[] {
                new ResumeRow(4, "idle", "compaction idle", at, "idle", true, false),
                new ResumeRow(3, "newer worker", "state", at.AddSeconds(-1), "worker", false, true),
                new ResumeRow(2, "own compact", "compaction own", at.AddSeconds(-2), "own", true, true),
                new ResumeRow(1, "older", "lead", at.AddDays(-1), "lead", false, true) };
            var table = new DataTable();
            foreach (var type in new[] { typeof(int), typeof(string), typeof(string), typeof(DateTimeOffset), typeof(string), typeof(int), typeof(int) })
                table.Columns.Add("c" + table.Columns.Count, type);
            foreach (var r in candidates) table.Rows.Add(r.Id, r.ResumeBlock, r.WrittenBy, r.WrittenAtUtc, r.Session, r.IsCompaction ? 1 : 0, r.SessionDidWork ? 1 : 0);
            using var reader = table.CreateDataReader();
            var method = typeof(ModuleState).GetMethod("ReadResume", Hidden);
            Assert.NotNull(method);
            var chosen = (ResumeChoice)method!.Invoke(null, new object?[] { reader, start })!;
            var recordChoice = ModuleState.ChooseResume(candidates, start, transcript ? ModuleState.NewestCompactSummary(path) : null);
            Assert.Equal(expected, chosen.Chosen!.Id);
            Assert.Equal(recordChoice.Chosen, chosen.Chosen);
            Assert.Equal(recordChoice.Others, chosen.Others);
            var state = State() with { Resume = chosen };
            Assert.Contains(chosen.Chosen.ResumeBlock, Resume(Side(state)));
            Assert.Contains(chosen.Chosen.ResumeBlock, StartRender.Record(state, null, false, "kor"));
        }
        finally { File.Delete(path); }
    }
    private static string Cli(string cache, string session, Func<StartSide> read, TimeSpan? deadline = null)
    {
        var method = typeof(Program).GetMethod("StartVerb", Hidden)!;
        var o = Program.Options.Parse(new[] { "start", "--module", "zz", "--part", "resume", "--cache-dir", cache });
        var output = new StringWriter();
        method.Invoke(null, new object?[] { o, (Func<string?>)(() => JsonSerializer.Serialize(new { session_id = session, source = "resume" })),
            output, true, null, Path.Combine(cache, "errors.log"), read, null, deadline });
        using var json = JsonDocument.Parse(output.ToString());
        return json.RootElement.GetProperty("hookSpecificOutput").GetProperty("additionalContext").GetString()!;
    }
    [Theory]
    [InlineData("A", "B")]
    [InlineData("a/b", "a?b")]
    public void LateResumeCacheNeverCrossesSessions(string a, string b)
    {
        var cache = Path.Combine(Path.GetTempPath(), "kor-resume-" + Guid.NewGuid().ToString("N"));
        try
        {
            StartSide For(string name) { var s = State(); return Side(s with { Resume = s.Resume with {
                Chosen = s.Resume.Chosen! with { ResumeBlock = "UNIQUE-" + name, Session = name }, Others = Array.Empty<ResumeRow>() } }); }
            var sideA = For(a);
            Cli(cache, a, () => sideA);
            var missing = Cli(cache, b, () => throw new IOException("offline"));
            Assert.Contains("No cached render", missing);
            Assert.DoesNotContain("UNIQUE-" + a, missing);
            var sideB = For(b);
            var liveB = Cli(cache, b, () => sideB);
            using var release = new ManualResetEventSlim();
            using var finished = new ManualResetEventSlim();
            try
            {
                var late = Cli(cache, b, () => { release.Wait(); finished.Set(); return sideB; }, TimeSpan.FromMilliseconds(20));
                Assert.Contains("PART LATE", late);
                Assert.EndsWith(liveB, late);
                Assert.DoesNotContain("UNIQUE-" + a, late);
            }
            finally { release.Set(); Assert.True(finished.Wait(TimeSpan.FromSeconds(10))); }
        }
        finally { if (Directory.Exists(cache)) Directory.Delete(cache, true); }
    }

    [Fact]
    public void AResumeCacheWithNoSessionIsOneFileNotANewOneEveryCall()
    {
        // review 4443: a Guid per call wrote a never-reused cache file every time
        var a = StartCache.ResumePathFor("C:/cache", "Framework", null, hook: false);
        Assert.Equal(a, StartCache.ResumePathFor("C:/cache", "Framework", null, hook: false));
        Assert.NotEqual(a, StartCache.ResumePathFor("C:/cache", "Framework", "session-a", hook: false));
        Assert.NotEqual(StartCache.ResumePathFor("C:/cache", "Framework", "session-a", hook: true),
                        StartCache.ResumePathFor("C:/cache", "Framework", "session-b", hook: true));
    }

    [Fact]
    public void ResumeOptionsAreScopedAndNotPaged()
    {
        Assert.Null(StartOptions.Validate(new[] { "--module", "zz", "--part", "record", "--resume-part" }, true));
        Assert.Null(StartOptions.Validate(new[] { "--module", "zz", "--part", "record", "--resume-part", "--text" }, false));
        Assert.Equal("--resume-part belongs to --part record", StartOptions.Validate(new[] { "--module", "zz", "--part", "board", "--resume-part" }, true));
        Assert.Equal("--page and --pages belong to --part memory, records or board", StartOptions.Validate(new[] { "--module", "zz", "--part", "resume", "--page", "2" }, true));
    }
    [Theory]
    [InlineData(true, false, "the resume is on no part")]
    [InlineData(false, true, "printed twice")]
    [InlineData(true, true, null)]
    [InlineData(false, false, null)]
    public void EnrollmentRequiresTheResumePair(bool flag, bool side, string? expected)
    {
        string Settings(bool f, bool s) => JsonSerializer.Serialize(new { hooks = new { SessionStart = new[] { new { hooks =
            new[] { "kor start --module zz --part record --hook" + (f ? " --resume-part" : ""),
                s ? "kor start --module zz --part resume --hook" : "echo no-side" }
                .Select(c => new { type = "command", command = c }) } } } });
        var baseline = EnrollCheck.SettingsFindings(Settings(false, false), "zz");
        var findings = EnrollCheck.SettingsFindings(Settings(flag, side), "zz");
        if (expected is null) Assert.Equal(baseline, findings);
        else { Assert.Equal(baseline.Count + 1, findings.Count); Assert.Contains(expected, Assert.Single(findings.Except(baseline))); }
    }
    internal static IEnumerable<(string Key, ModuleState State)> ExistingFixtures()
    {
        var big = typeof(StartTests).GetMethod("BigState", Hidden)!;
        foreach (var args in new[] { new[] { 0, 0, 1150, 3000 }, new[] { 25, 30, 1150, 12000 },
            new[] { 150, 120, 1150, 12000 }, new[] { 400, 300, 1150, 12000 }, new[] { 3, 2, 1150, 2000 } })
            yield return ("StartTests-" + string.Join("-", args), (ModuleState)big.Invoke(null, args.Cast<object>().ToArray())!);
        object Call(string name, params object?[] args) => typeof(StartSplitTests).GetMethod(name, Hidden)!.Invoke(null, args)!;
        var handover = Call("Handover", Call("LongSection", 100));
        var legacy = (StartRecord)Call("Legacy", 7, ModuleState.IndexName, Call("Index", 150));
        yield return ("StartSplitTests-state-legacy", (ModuleState)Call("State", handover, new[] { legacy }));
        yield return ("StartSplitTests-records", (ModuleState)Call("State", Call("Handover", Call("LongSection", 5)), Call("ManySourced", 40, 300)));
    }
    internal static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        Regex.Replace(text, @"\d{4}-\d\d-\d\d \d\d:\d\d", "<stamp>"))));
    [Fact]
    public void WithoutResumePartExistingFixturesAreByteIdenticalToRoundOne()
    {
        var expected = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "start-resume-round-one.json")))!;
        foreach (var (key, s) in ExistingFixtures())
            foreach (var mode in new[] { "split", "hook", "text" })
                Assert.Equal(expected[key + "-" + mode], Hash(StartRender.Record(s, mode == "text" ? null : 9900, mode == "split", "kor")));
    }
}
