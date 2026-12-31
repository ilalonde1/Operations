using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Board;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// D9 rule 3's pointer check (Ian 26 Dec #164099), <see cref="BoardClose"/>, on a text: which words are a pointer and of which kind, the
/// verdict, and the names in it. The close detector's and the close review's tests went with them (31 Dec, #168665); the cases kept
/// here give the check the same evidence texts, without the SQL around them.
/// DOES NOT: read the live board, brain or git (a stand-in resolver answers);
/// judge a reviewer's answer. SAME-CLASS MISS: a sha the stand-in calls real.
/// </summary>
[Collection(LiveDb.Name)]   // one class at a time: three cases hold a clock to a deadline
public sealed class BoardCloseTests
{
    /// <summary>A stand-in: these commits exist, these records (live or superseded), these ids; anything else does not.</summary>
    private sealed class Fake : BoardClose.IResolver
    {
        public HashSet<string> Commits = new();
        public Dictionary<int, BoardClose.RecordState> Records = new();
        public HashSet<int> Reviews = new(), Rows = new(), Refusals = new();
        public bool All;   // every pointer exists and every record is live
        public bool Down;  // every lookup fails

        IReadOnlyDictionary<string, bool> BoardClose.IResolver.Commits(IReadOnlyList<(string Sha, string? Repo)> shas)
        {
            if (Down) throw new BoardClose.CouldNotCheck("git timed out after 5 s");
            return shas.ToDictionary(s => s.Sha, s => All || Commits.Any(c => c.StartsWith(s.Sha, StringComparison.Ordinal)));
        }

        IReadOnlyDictionary<int, BoardClose.RecordState> BoardClose.IResolver.Records(IReadOnlyList<int> ids)
        {
            if (Down) throw new BoardClose.CouldNotCheck("Brain read failed: SqlException");
            return All ? ids.Distinct().ToDictionary(i => i, i => Records.TryGetValue(i, out var r) ? r : new BoardClose.RecordState(true, null))
                       : ids.Where(Records.ContainsKey).Distinct().ToDictionary(i => i, i => Records[i]);
        }

        IReadOnlySet<int> BoardClose.IResolver.Existing(BoardClose.Kind kind, IReadOnlyList<int> ids)
        {
            if (Down) throw new BoardClose.CouldNotCheck("Board read failed: SqlException");
            var have = kind switch { BoardClose.Kind.Review => Reviews, BoardClose.Kind.Row => Rows, _ => Refusals };
            return ids.Where(i => All || have.Contains(i)).ToHashSet();
        }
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
    public void MustRefuse_ATextCitingAShaThatDoesNotExistNamesIt()
    {
        var f = new Fake { Commits = { "1a2b3c4d" }, Reviews = { 7260 } };
        var why = BoardClose.Judge("Operations develop 1a2b3c4d and deadbee1; review 7260", f);
        Assert.NotNull(why);
        Assert.Contains("commit deadbee1", why);
        Assert.DoesNotContain("1a2b3c4d (", why);
    }

    [Fact]
    public void MustRefuse_ATextWithNoPointer()
    {
        var why = BoardClose.Judge("built and tested, all green (session e40d5064)", new Fake { All = true });
        Assert.Contains("names no pointer a machine can check", why);
    }

    [Fact]
    public void ALookupThatFailsNeverRefusesItPassesWithAWarningNamingIt()
    {
        // lead's ruling 27 Dec (rule 4): "could not check" never refuses; it is said in one line
        string? warned = null;
        Assert.Null(BoardClose.Judge("Operations develop 1a2b3c4d; review 7260", new Fake { Down = true }, warn: w => warned = w));
        Assert.Contains("NOT checked", warned);
        Assert.Contains("1a2b3c4d", warned);
        Assert.Contains("7260", warned);
        // a definitely-absent pointer still refuses beside one that could not be checked
        Assert.Contains("do not exist", BoardClose.Judge("Operations develop 1a2b3c4d; GuardRefusal #5591", new PartlyDown()));
    }

    /// <summary>git cannot be read; the GuardRefusal table answers that nothing exists.</summary>
    private sealed class PartlyDown : BoardClose.IResolver
    {
        public IReadOnlyDictionary<string, bool> Commits(IReadOnlyList<(string Sha, string? Repo)> shas) => throw new BoardClose.CouldNotCheck("git timed out");
        public IReadOnlyDictionary<int, BoardClose.RecordState> Records(IReadOnlyList<int> ids) => new Dictionary<int, BoardClose.RecordState>();
        public IReadOnlySet<int> Existing(BoardClose.Kind kind, IReadOnlyList<int> ids) => new HashSet<int>();
    }

    [Fact]
    public void ARecordUsedAsProofMustBeCurrentOneCitedAsHistoryNeedOnlyExist()
    {
        var f = new Fake { Records = { [151047] = new(false, 162464), [162464] = new(true, null) } };
        Assert.Contains("superseded by #162464", BoardClose.Judge("proof: #151047", f));
        Assert.Null(BoardClose.Judge("#151047 superseded by #162464", f));
        Assert.Null(BoardClose.Judge("#151047 text refused live; its successor #162464 current", f));
        Assert.Contains("no such record", BoardClose.Judge("proof: #999999", f));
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
        Assert.Null(BoardClose.Judge("caught live: GuardRefusal #16659, #16660", f));
        Assert.Null(BoardClose.Judge("GuardRefusal #16659; see issue #1234", f));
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
            Assert.Null(BoardClose.Judge("Operations develop abc1234", new Delegating(r), warn: w => warned = w));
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
            Assert.Null(BoardClose.Judge("Operations develop 1a2b3c4d, beef123", new Delegating(r), warn: w => warned = w));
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
    }
}
