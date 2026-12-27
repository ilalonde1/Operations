using System.Text;
using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.PlanReview;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// D9 rules 3 and 2 for board closes (Ian 26 Dec #164099): <see cref="BoardClose"/> (the one close detector and the pointer
/// check, kor enforce) and <see cref="CloseReview"/> (a close's oq.py -i file owes a GO; its review runs the pointer check
/// first). MustRefuse: a close citing a sha that does not exist; a close with no pointer. MustAllow: the real closes of rows
/// 2251, 9725, 9680 (Framework lanes/2026-12-26, copied to Fixtures/board-close 27 Dec, sha256-equal at the copy; git may change line ends) as written.
/// COMPARES: what is a close (done/dropped, N'' prefix, alias, MERGE, lane_row, kor_task), which text is a pointer and of
/// which kind, the verdict and the names in a refusal, the hook's slot, the gate's GO and the review's exit and spend.
/// DOES NOT: read the live board, brain or git (a stand-in resolver answers; kor board-time close-check is the live replay,
/// and BoardTimeHookTests runs one live close); judge a reviewer's answer. SAME-CLASS MISS: a sha the stand-in calls real.
/// </summary>
[Collection(LiveDb.Name)]
public sealed class BoardCloseTests : IDisposable
{
    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "board-close");
    private readonly string _store = Path.Combine(Path.GetTempPath(), "board-close-" + Guid.NewGuid().ToString("N"));
    private readonly string? _oldStore = Environment.GetEnvironmentVariable("PLAN_REVIEW_DIR");
    private readonly string? _oldSession = Environment.GetEnvironmentVariable("CLAUDE_CODE_SESSION_ID");

    public BoardCloseTests()
    {
        Directory.CreateDirectory(_store);
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _store);
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _oldStore);
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", _oldSession);
        try { Directory.Delete(_store, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>A stand-in: these commits exist, these records (live or superseded), these ids; anything else does not.</summary>
    private sealed class Fake : BoardClose.IResolver
    {
        public HashSet<string> Commits = new();
        public Dictionary<int, BoardClose.RecordState> Records = new();
        public HashSet<int> Reviews = new(), Rows = new(), Refusals = new();
        public Dictionary<int, string?> Stored = new();
        public bool All;   // every pointer exists and every record is live
        public bool Down;  // every lookup fails
        public int Calls;

        IReadOnlyDictionary<string, bool> BoardClose.IResolver.Commits(IReadOnlyList<(string Sha, string? Repo)> shas)
        {
            Calls++;
            if (Down) throw new BoardClose.CouldNotCheck("git timed out after 5 s");
            return shas.ToDictionary(s => s.Sha, s => All || Commits.Any(c => c.StartsWith(s.Sha, StringComparison.Ordinal)));
        }

        IReadOnlyDictionary<int, BoardClose.RecordState> BoardClose.IResolver.Records(IReadOnlyList<int> ids)
        {
            Calls++;
            if (Down) throw new BoardClose.CouldNotCheck("Brain read failed: SqlException");
            return All ? ids.Distinct().ToDictionary(i => i, i => Records.TryGetValue(i, out var r) ? r : new BoardClose.RecordState(true, null))
                       : ids.Where(Records.ContainsKey).Distinct().ToDictionary(i => i, i => Records[i]);
        }

        IReadOnlySet<int> BoardClose.IResolver.Existing(BoardClose.Kind kind, IReadOnlyList<int> ids)
        {
            Calls++;
            if (Down) throw new BoardClose.CouldNotCheck("Board read failed: SqlException");
            var have = kind switch { BoardClose.Kind.Review => Reviews, BoardClose.Kind.Row => Rows, _ => Refusals };
            return ids.Where(i => All || have.Contains(i)).ToHashSet();
        }

        IReadOnlyDictionary<int, string?> BoardClose.IResolver.StoredEvidence(IReadOnlyList<int> rows)
        {
            Calls++;
            return rows.Where(Stored.ContainsKey).ToDictionary(r => r, r => Stored[r]);
        }
    }

    private static string Close(string evidence, int id = 2091, string state = "done") =>
        $"UPDATE KorStandards.oversight.Commitment SET State = N'{state}', Evidence = CONCAT(ISNULL(Evidence + N' | ', N''), N'{evidence.Replace("'", "''")}'), " +
        $"ClosedAtUtc = SYSDATETIMEOFFSET() WHERE Id = {id} AND State = N'open';";

    // ---- the detector --------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("UPDATE oversight.Commitment SET State = N'done' WHERE Id = 5", "done", 5)]
    [InlineData("UPDATE KorStandards.oversight.Commitment SET State='dropped', BlockedOn = NULL WHERE Id = 6;", "dropped", 6)]
    [InlineData("update [oversight].[Commitment] set [State] = 'Done' where Id=7", "done", 7)]
    [InlineData("UPDATE c SET c.State = N'done' FROM oversight.Commitment c WHERE c.Id = 8", "done", 8)]
    [InlineData("MERGE oversight.Commitment AS t USING (SELECT 9 AS Id) s ON t.Id = s.Id WHEN MATCHED THEN UPDATE SET State = N'done';", "done", 0)]
    [InlineData("UPDATE oversight.Commitment SET State = N'done' WHERE Id IN (10, 11)", "done", 10)]
    public void TheDetectorReadsEveryCloseShape(string sql, string state, int row)
    {
        var c = Assert.Single(BoardClose.InSql(sql));
        Assert.Equal(state, c.State);
        if (row > 0) Assert.Contains(row, c.Rows);
    }

    [Theory]
    // the ruling's case: "State='done'" inside the Evidence text is data (Neutralise blanks it), the State is not changed
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'next: SET State=''done'' after the run' WHERE Id = 5")]
    [InlineData("-- UPDATE oversight.Commitment SET State = 'done' WHERE Id = 5\nSELECT 1")]
    [InlineData("/* State = N'done' */ UPDATE oversight.Commitment SET Evidence = N'x' WHERE Id = 5")]
    [InlineData("UPDATE oversight.Commitment SET Evidence = N'x' WHERE Id = 5 AND State = N'done'")]   // an Evidence-only update on a done row
    [InlineData("UPDATE oversight.Commitment SET State = N'doing' WHERE Id = 5")]
    [InlineData("UPDATE oversight.CommitmentWait SET State = 'done' WHERE Row = 5")]
    [InlineData("SELECT Id FROM oversight.Commitment WHERE State = N'done'")]
    public void EvidenceTextCommentsAndOtherStatesAreNotACloseSoTheyPass(string sql)
    {
        Assert.Empty(BoardClose.InSql(sql));
        Assert.Null(BoardClose.JudgeCommand($"python -I oq.py -q \"{sql}\"", new Fake()));
    }

    [Fact]
    public void ACloseFileWithTwoUpdatesIsTwoClosesEachWithItsOwnEvidence()
    {
        var closes = BoardClose.InSql(Close("Operations develop 1a2b3c4d", 1) + "\n" + Close("no pointer here", 2));
        Assert.Equal(new[] { 1, 2 }, closes.Select(c => c.Rows.Single()));
        var f = new Fake { Commits = { "1a2b3c4d" } };
        Assert.Null(BoardClose.Judge(closes[0], f));
        Assert.Contains("names no pointer", BoardClose.Judge(closes[1], f));
    }

    [Fact]
    public void LaneRowAndKorTaskClosesAreRead()
    {
        var lane = BoardClose.InCommand("python -I tools/lane_row.py report 9657 --lane GB --state done --evidence \"built; Operations develop 1a2b3c4d\"");
        var c = Assert.Single(lane);
        Assert.Equal(("lane_row", "done", 9657), (c.Route, c.State, c.Rows.Single()));
        Assert.Contains(c.Evidence, e => e.Contains("1a2b3c4d", StringComparison.Ordinal));
        Assert.Empty(BoardClose.InCommand("python -I tools/lane_row.py report 9657 --lane GB --state doing --evidence \"x\""));
        var task = Assert.Single(BoardClose.InCommand("python -I tools/kor_task.py accept 4242 --repo-root ."));
        Assert.Equal(("kor_task", 4242), (task.Route, task.Rows.Single()));
        // kor_task's close writes the judge's text: the pointer check reads the row's stored Evidence
        var f = new Fake { Stored = { [4242] = "RETURNED by h: review 7260 approve" }, Reviews = { 7260 } };
        Assert.Null(BoardClose.Judge(task, f));
        f.Stored[4242] = "RETURNED by h: it works";
        Assert.Contains("stored Evidence", BoardClose.Judge(task, f));
    }

    // ---- the pointers ----------------------------------------------------------------------------------------------------

    [Fact]
    public void APointerIsReadOnlyWhereItIsLabelled()
    {
        string Kinds(string t) => string.Join(" ", BoardClose.Pointers(t).Select(p => $"{p.Kind}:{p.Id}"));
        Assert.Equal("Commit:bae3d332 Commit:4b601b33 Commit:ffb6598e", Kinds("Operations origin/develop bae3d332, 4b601b33, ffb6598e"));
        Assert.Equal("Commit:ffb6598e", Kinds("kor 1.0.0+ffb6598e installed"));
        Assert.Equal("Commit:4c2cd762 Commit:1af6f531 Commit:4dcdc94f", Kinds("commits 4c2cd762 (fixture), 1af6f531 (bridge 1.0.71) on HEAD 4dcdc94f"));
        Assert.Equal("Commit:135ec1a2", Kinds("branch origin recall-noise-r2 135ec1a2"));
        // never after session / transcript / subagent / 'replay of'; a stub is no pointer; unlabelled hex is no pointer
        Assert.Equal("", Kinds("by the Framework lead (session e40d5064)"));
        Assert.Equal("", Kinds("REPLAY of e7287342 (kor stall --replay)"));
        Assert.Equal("", Kinds("Operations: transcript abc1234f, subagent abe8a1df"));
        Assert.Equal("", Kinds("Operations sha256 equal a2103a1f... and the 43ffaf60 command"));
        Assert.Equal("", Kinds("Operations develop 3bdb44be-1b34-4b16"));   // a uuid's piece
        Assert.Equal("Review:6940 Review:6941 Review:6942 Review:6904 Review:6905", Kinds("reviews 6940-6942 approve; reviews 6904/6905"));
        Assert.Equal("Review:7260", Kinds("kor_review row 7260 APPROVE"));
        Assert.Equal("Row:9717 Row:3966 Row:3967", Kinds("row 9717; board rows 3966-3967"));
        Assert.Equal("Refusal:5591 Record:162172", Kinds("GuardRefusal #5591; finding #162172"));
        Assert.Equal("Record:162498 Record:162499 Record:162500", Kinds("recorded same-lane #162498-#162500"));
        var h = BoardClose.Pointers("#151047 superseded by #162464");
        Assert.Equal(new[] { "151047", "162464" }, h.Select(p => p.Id));
    }

    // ---- MustRefuse / MustAllow ------------------------------------------------------------------------------------------

    [Fact]
    public void MustRefuse_ACloseCitingAShaThatDoesNotExistNamesIt()
    {
        var f = new Fake { Commits = { "1a2b3c4d" }, Reviews = { 7260 } };
        var why = BoardClose.JudgeCommand("python -I oq.py -q \"" + Close("Operations develop 1a2b3c4d and deadbee1; review 7260") + "\"", f);
        Assert.NotNull(why);
        Assert.StartsWith("BOARD CLOSE PROOF", why);
        Assert.Contains("commit deadbee1", why);
        Assert.DoesNotContain("1a2b3c4d (", why);
    }

    [Fact]
    public void MustRefuse_ACloseWithNoPointer()
    {
        var why = BoardClose.JudgeCommand("python -I oq.py -q \"" + Close("built and tested, all green (session e40d5064)") + "\"", new Fake { All = true });
        Assert.Contains("names no pointer a machine can check", why);
        // its own row is no pointer either
        Assert.Contains("names no pointer", BoardClose.JudgeCommand(Close("row 2091 is done", 2091), new Fake { All = true }));
    }

    [Fact]
    public void ALookupThatFailsNeverRefusesItPassesWithAWarningNamingIt()
    {
        // lead's ruling 27 Dec (rule 4): "could not check" never refuses; it is said in one line
        string? warned = null;
        Assert.Null(BoardClose.JudgeCommand(Close("Operations develop 1a2b3c4d; review 7260"), new Fake { Down = true }, warn: w => warned = w));
        Assert.Contains("NOT checked", warned);
        Assert.Contains("1a2b3c4d", warned);
        Assert.Contains("7260", warned);
        // a definitely-absent pointer still refuses beside one that could not be checked
        Assert.Contains("do not exist", BoardClose.JudgeCommand(Close("Operations develop 1a2b3c4d; GuardRefusal #5591"), new PartlyDown()));
    }

    /// <summary>git cannot be read; the GuardRefusal table answers that nothing exists.</summary>
    private sealed class PartlyDown : BoardClose.IResolver
    {
        public IReadOnlyDictionary<string, bool> Commits(IReadOnlyList<(string Sha, string? Repo)> shas) => throw new BoardClose.CouldNotCheck("git timed out");
        public IReadOnlyDictionary<int, BoardClose.RecordState> Records(IReadOnlyList<int> ids) => new Dictionary<int, BoardClose.RecordState>();
        public IReadOnlySet<int> Existing(BoardClose.Kind kind, IReadOnlyList<int> ids) => new HashSet<int>();
        public IReadOnlyDictionary<int, string?> StoredEvidence(IReadOnlyList<int> rows) => new Dictionary<int, string?>();
    }

    [Fact]
    public void ARecordUsedAsProofMustBeCurrentOneCitedAsHistoryNeedOnlyExist()
    {
        var f = new Fake { Records = { [151047] = new(false, 162464), [162464] = new(true, null) } };
        Assert.Contains("superseded by #162464", BoardClose.JudgeCommand(Close("proof: #151047"), f));
        Assert.Null(BoardClose.JudgeCommand(Close("#151047 superseded by #162464"), f));
        Assert.Null(BoardClose.JudgeCommand(Close("#151047 text refused live; its successor #162464 current"), f));
        Assert.Contains("no such record", BoardClose.JudgeCommand(Close("proof: #999999"), f));
    }

    [Fact]
    public void DroppedRowsAndEvidenceOnlyUpdatesPass()
    {
        var f = new Fake();
        Assert.Null(BoardClose.JudgeCommand(Close("not wanted any more", state: "dropped"), f));
        Assert.Null(BoardClose.JudgeCommand("UPDATE oversight.Commitment SET Evidence = N'no pointer' WHERE Id = 1", f));
        Assert.Equal(0, f.Calls);
    }

    [Theory]
    [InlineData("CLOSE-ROW-2251.sql", 2251)]
    [InlineData("CLOSE-ROW-9725.sql", 9725)]
    [InlineData("CLOSE-ROW-9680.sql", 9680)]
    public void MustAllow_TodaysRealClosesAsWritten(string file, int row)
    {
        var text = File.ReadAllText(Path.Combine(Fixtures, file));
        var c = Assert.Single(BoardClose.InSql(text));
        Assert.Equal(("done", row), (c.State, c.Rows.Single()));
        // the records as the brain held them 27 Dec (read with oq.py): 151047 and 151597 superseded by 162464; 162172, 162488 stale (live)
        var f = new Fake { All = true, Records = { [151047] = new(false, 162464), [151597] = new(false, 162464) } };
        Assert.Null(BoardClose.Judge(c, f));
        // and through the hook's command reader, as the lead runs them
        Assert.Null(BoardClose.JudgeCommand($"python -I oq.py -i \"{Path.Combine(Fixtures, file)}\"", f, oq: (_, _) => new List<string> { text }));
    }

    // ---- the hook's slot ---------------------------------------------------------------------------------------------------

    [Fact]
    public void KorEnforceRunsItBesideW7AndTheReplayBoardSwitchesItOff()
    {
        using var input = JsonDocument.Parse(JsonSerializer.Serialize(new { command = "python -I oq.py -q \"" + Close("Operations develop deadbee1") + "\"" }));
        var empty = (BoardTimeGuard.BoardReader)(_ => Array.Empty<IReadOnlyDictionary<string, object?>>());
        var r = BoardTimeGuard.Decide("Bash", input.RootElement, new BoardTimeGuard.Context(DateTime.Now, Board: empty, Oq: (_, _) => new(), Close: new Fake()));
        Assert.NotNull(r);
        Assert.StartsWith("BOARD CLOSE PROOF", r!.Rule);
        Assert.Null(BoardTimeGuard.Decide("Bash", input.RootElement, new BoardTimeGuard.Context(DateTime.Now, Board: BoardTimeGuard.NoBoard, Oq: (_, _) => new(), Close: new Fake())));
    }

    // ---- rule 2: the close review ------------------------------------------------------------------------------------------

    private static JsonElement Bash(string command, string cwd) =>
        JsonDocument.Parse(JsonSerializer.Serialize(new { tool_name = "Bash", cwd, tool_input = new { command } })).RootElement.Clone();

    [Fact]
    public void ACloseFileOwesAGoAndAnEvidenceOnlyFileDoesNot()
    {
        var file = Path.Combine(_store, "close.sql");
        var text = Close("Operations develop 1a2b3c4d");
        File.WriteAllText(file, text);
        var cmd = $"python -I tools/SqlQuery/oq.py -i \"{file}\"";
        var d = PlanReviewGate.Decide(Bash(cmd, _store), new PlanReviewGate.Lookups { Verdict = _ => null, Ledger = false });
        Assert.StartsWith("BOARD CLOSE REVIEW", d.Reason);
        Assert.Contains("row 2091 to 'done'", d.Reason);
        Assert.Null(PlanReviewGate.Decide(Bash(cmd, _store), new PlanReviewGate.Lookups { Verdict = t => t == text ? "GO" : null, Ledger = false }).Reason);
        Assert.Contains("said CHANGE", PlanReviewGate.Decide(Bash(cmd, _store), new PlanReviewGate.Lookups { Verdict = _ => "CHANGE", Ledger = false }).Reason);
        File.WriteAllText(file, Close("not wanted", state: "dropped"));   // a drop owes the review too
        Assert.StartsWith("BOARD CLOSE REVIEW", PlanReviewGate.Decide(Bash(cmd, _store), new PlanReviewGate.Lookups { Verdict = _ => null, Ledger = false }).Reason);
        File.WriteAllText(file, "UPDATE oversight.Commitment SET Evidence = N'x' WHERE Id = 2091;");
        Assert.Null(PlanReviewGate.Decide(Bash(cmd, _store), new PlanReviewGate.Lookups { Verdict = _ => null, Ledger = false }).Reason);
    }

    [Fact]
    public void TheReviewChecksPointersFirstAndSpendsNothingWhenTheyFail()
    {
        var file = Path.Combine(_store, "close-bad.sql");
        File.WriteAllText(file, Close("Operations develop deadbee1"));
        var started = 0;
        Reviewer.RunProcess run = (_, _, _, _, _) => { started++; return (0, "(1) met\nVERDICT: GO", ""); };
        var o = new StringWriter();
        Assert.Equal(5, Reviewer.Review(file, "Framework", o, "kor.exe", run, close: new Fake(), board: _ => Array.Empty<IReadOnlyDictionary<string, object?>>()));
        Assert.Equal(0, started);
        Assert.Contains("commit deadbee1", o.ToString());
        Assert.Contains("no reviewer was started", o.ToString());
    }

    [Fact]
    public void TheReviewAsksWhetherTheEvidenceProvesTheRowsDoneWhen()
    {
        var file = Path.Combine(_store, "close-good.sql");
        var text = Close("Operations develop 1a2b3c4d");
        File.WriteAllText(file, text);
        string? prompt = null;
        Reviewer.RunProcess run = (_, _, input, _, _) => { prompt = input; return (0, "(1) part a met by 1a2b3c4d\nVERDICT: GO", ""); };
        IReadOnlyList<IReadOnlyDictionary<string, object?>> Board(string _) => new[]
        {
            (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?> { ["Id"] = 2091, ["State"] = "open", ["What"] = "[x] build y", ["DoneWhen"] = "y refuses z live" },
        };
        var o = new StringWriter();
        Assert.Equal(0, Reviewer.Review(file, "Framework", o, "kor.exe", run, close: new Fake { Commits = { "1a2b3c4d" } }, board: Board));
        Assert.Contains("does the Evidence it writes PROVE each row's", prompt);
        Assert.Contains("DoneWhen: y refuses z live", prompt);
        Assert.Contains("Operations develop 1a2b3c4d", prompt);
        Assert.Equal("GO", ReviewStore.StoredVerdict(text));
    }

    // ---- the lead's ruling after review row 7270: no false refusal, the hook's 15 s holds ----------------------------------

    [Fact]
    public void ARefusalListAndIssueOrJobNumbersAreNotReadAsRecords()
    {
        string Kinds(string t) => string.Join(" ", BoardClose.Pointers(t).Select(p => $"{p.Kind}:{p.Id}"));
        Assert.Equal("Refusal:16659 Refusal:16660", Kinds("caught live: GuardRefusal #16659, #16660"));
        Assert.Equal("Refusal:5591", Kinds("GuardRefusals #5591"));
        Assert.Equal("", Kinds("issue #1234 and job #782 and ticket #55555"));
        var f = new Fake { Refusals = { 16659, 16660 } };   // no brain record has either id
        Assert.Null(BoardClose.JudgeCommand(Close("caught live: GuardRefusal #16659, #16660"), f));
        Assert.Null(BoardClose.JudgeCommand(Close("GuardRefusal #16659; see issue #1234"), f));
    }

    private static string FakeCheckout()
    {
        var root = Directory.CreateTempSubdirectory("board-close-git-").FullName;
        Directory.CreateDirectory(Path.Combine(root, "Operations", ".git"));
        return root;
    }

    [Fact]
    public void AnAmbiguousShortShaIsCouldNotCheckNeverDoesNotExist()
    {
        var root = FakeCheckout();
        Git.TestRunner.Value = (_, _, _) => new Git.Result(0, "abc1234^{commit} ambiguous\n", false);
        try
        {
            var r = new BoardCloseResolver(root, fs01: null);
            Assert.False(r.Commits(new[] { ("abc1234", (string?)"Operations") }).ContainsKey("abc1234"));
            string? warned = null;
            Assert.Null(BoardClose.JudgeCommand(Close("Operations develop abc1234"), new Delegating(r), warn: w => warned = w));
            Assert.Contains("commit abc1234", warned);
            Assert.Contains("a longer one settles it", warned);
            Git.TestRunner.Value = (_, _, _) => new Git.Result(0, "abc1234^{commit} missing\n", false);
            Assert.False(new BoardCloseResolver(root, fs01: null).Commits(new[] { ("abc1234", (string?)"Operations") })["abc1234"]);
        }
        finally { Git.TestRunner.Value = null; Directory.Delete(root, true); }
    }

    [Fact]
    public void ASlowCheckoutIsHeldToTheDeadlineAndIsCouldNotCheck()
    {
        var root = FakeCheckout();
        Git.TestRunner.Value = (_, _, _) => { Thread.Sleep(3000); return new Git.Result(0, "abc1234^{commit} missing\n", false); };
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var c = new BoardCloseResolver(root, fs01: null, localDeadline: TimeSpan.FromMilliseconds(300)).Commits(new[] { ("abc1234", (string?)null) });
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"took {sw.Elapsed}");
            Assert.Empty(c);   // could not check, not "missing"
        }
        finally { Git.TestRunner.Value = null; try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void ASlowStoreBesideAFastOneKeepsTheFastOnesCommitAndThePassWarnsOnlyForTheRest()
    {
        var root = FakeCheckout();
        Directory.CreateDirectory(Path.Combine(root, "Framework", ".git"));
        Git.TestRunner.Value = (dir, _, _) =>
        {
            if (dir.EndsWith("Framework", StringComparison.Ordinal)) { Thread.Sleep(3000); return new Git.Result(0, "x missing\ny missing\n", false); }
            return new Git.Result(0, "1a2b3c4d5e6f7a8b9c0d1a2b3c4d5e6f7a8b9c0d commit 300\nbeef123^{commit} missing\n", false);
        };
        try
        {
            var r = new BoardCloseResolver(root, fs01: null, localDeadline: TimeSpan.FromMilliseconds(500));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var c = r.Commits(new[] { ("1a2b3c4d", (string?)"Operations"), ("beef123", (string?)"Operations") });
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"took {sw.Elapsed}");
            Assert.True(c["1a2b3c4d"]);                 // found in the fast store: kept although the slow one missed the deadline
            Assert.False(c.ContainsKey("beef123"));     // the slow store may hold it: could not check, not "does not exist"
            string? warned = null;
            Assert.Null(BoardClose.JudgeCommand(Close("Operations develop 1a2b3c4d, beef123"), new Delegating(r), warn: w => warned = w));
            Assert.Contains("commit beef123", warned);
            Assert.DoesNotContain("1a2b3c4d", warned);
        }
        finally { Git.TestRunner.Value = null; try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    /// <summary>The live resolver's Commits, everything else a stand-in that answers nothing exists.</summary>
    private sealed class Delegating(BoardCloseResolver live) : BoardClose.IResolver
    {
        public IReadOnlyDictionary<string, bool> Commits(IReadOnlyList<(string Sha, string? Repo)> shas) => live.Commits(shas);
        public IReadOnlyDictionary<int, BoardClose.RecordState> Records(IReadOnlyList<int> ids) => new Dictionary<int, BoardClose.RecordState>();
        public IReadOnlySet<int> Existing(BoardClose.Kind kind, IReadOnlyList<int> ids) => new HashSet<int>();
        public IReadOnlyDictionary<int, string?> StoredEvidence(IReadOnlyList<int> rows) => new Dictionary<int, string?>();
    }

    [Fact]
    public void ABriefThatQuotesACloseGetsThePlanReviewNotTheCloseReview()
    {
        var file = Path.Combine(_store, "BRIEF-X.md");
        File.WriteAllText(file, "Brief. Cost: 1 h. Step 2 runs:\n" + Close("Operations develop deadbee1") + "\n");
        string? prompt = null;
        Reviewer.RunProcess run = (exe, _, input, _, _) => { if (exe != "kor.exe") prompt = input; return (0, "(1) none\nVERDICT: GO", ""); };
        var o = new StringWriter();
        Assert.Equal(0, Reviewer.Review(file, "Framework", o, "kor.exe", run, prior: _ => "", close: new Fake(), board: _ => throw new InvalidOperationException("no board read")));
        Assert.Contains("a helper brief, a board row or a plan", prompt);
        Assert.DoesNotContain("no reviewer was started", o.ToString());
    }
}
