using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// D9 W15b (D9B-FIX-LIST; the lead's two additions of 26 Dec): R5 counts an approve only on a commit proved to be the same
/// session's (the lead's case: 1c8d9f5, worker FE's, approve 7019, under the lead's own range); R5 carries a 'changes' episode to
/// its fix (22226, 22331); R6 refuses a commit whose diff is over kor_review's DIFF_CAP (lesson #164281, reviews 7021/7023).
/// Faked git and board for R5 (as the R5 tests above); real git in a temp repo for R6, with the cap read from a fake
/// kor_review.py text, and once from the real file. Does NOT cover: the review episode's real piece boundary (none is stored).
/// </summary>
public sealed partial class CommitProofGuardTests
{
    private const string TrailerFmt = "log -1 --format=%(trailers:key=Claude-Session,valueonly,separator=%x2C) ";
    private const string Fe = "https://claude.ai/code/session_01FEFEFE", Lead = "https://claude.ai/code/session_01LEADLD";

    [Fact]
    public void D9_R5_AnApproveOnAnotherSessionsCommit_DoesNotCount()
    {
        // the lead's case: the parent is another session's (a trailer), the range's own commit has none git can read
        var fe = new FakeRepo();
        fe.Git[TrailerFmt + A] = Fe;
        Assert.Null(R5(Quoted, fe));
        var mine = new FakeRepo();
        mine.Git[TrailerFmt + B] = Lead;
        Assert.Null(R5(Quoted, mine));                                       // the other way round
        // MustRefuse kept: one session's own range reviewed again within 60 min (same trailer, and both without one)
        var same = new FakeRepo();
        same.Git[TrailerFmt + A] = Lead;
        same.Git[TrailerFmt + B] = Lead;
        Assert.Equal("R5", R5(Quoted, same));
        Assert.Equal("R5", R5(Quoted, new FakeRepo()));
    }

    [Fact]
    public void D9_R5_TheCommitThisCommandMakes_TakesItsTrailerFromItsMessage()
    {
        var repo = new FakeRepo();
        repo.Git["rev-list --reverse @{upstream}..HEAD"] = "";
        repo.Git["rev-parse HEAD"] = A;
        repo.Git[$"rev-list --no-walk --parents {A}"] = $"{A} {C}";
        repo.Git[TrailerFmt + A] = Lead;
        Assert.Equal("R5", R5($"git commit -q -m \"x\n\nClaude-Session: {Lead}\" && {Quoted}", repo));
        Assert.Null(R5($"git commit -q -m \"x\n\nClaude-Session: {Fe}\" && {Quoted}", repo));
        Assert.Equal("R5", R5($"git commit -q -F - <<'EOF' && {Quoted}\nx\n\nClaude-Session: {Lead}\nEOF", repo));
        File.WriteAllText($"{_t}/a/msg.txt", $"x\n\nClaude-Session: {Fe}\n");
        Assert.Null(R5($"git commit -q -F msg.txt && {Quoted}", repo));
        Assert.Null(R5($"git commit -q -m x && {Quoted}", repo));            // no trailer on the new commit, one on its parent
        // review 7052: the other spellings of the message option are read too
        Assert.Equal("R5", R5($"git commit -qam \"x\n\nClaude-Session: {Lead}\" && {Quoted}", repo));
        Assert.Equal("R5", R5($"git commit -q --message=\"x\n\nClaude-Session: {Lead}\" && {Quoted}", repo));
        File.WriteAllText($"{_t}/a/msg2.txt", $"x\n\nClaude-Session: {Lead}\n");
        Assert.Equal("R5", R5($"git commit -q --file=msg2.txt && {Quoted}", repo));
    }

    /// <summary>A board that also answers the 'changes' episode query with the given rows.</summary>
    private static CommitProofGuard.ReviewWorld WithEpisode(FakeRepo repo, params (int Id, string Sha, string Session, DateTimeOffset At)[] changes)
    {
        var world = repo.World;
        return world with
        {
            Board = select =>
            {
                if (!select.Contains("Verdict = N'changes'", StringComparison.Ordinal)) return world.Board(select);
                return changes.Where(c => c.Session.Length == 0 ? select.Contains("CommitSession IS NULL", StringComparison.Ordinal)
                                                                : select.Contains($"CommitSession = N'{c.Session}'", StringComparison.Ordinal))
                    .Select(c => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
                        { ["Id"] = c.Id, ["Sha"] = c.Sha, ["Verdict"] = "changes", ["RecordedAtUtc"] = c.At }).ToList();
            },
        };
    }

    [Fact]
    public void D9_R5_TheFixForAChangesEpisode_IsAllowed()
    {
        var repo = new FakeRepo();   // A approved 10 min ago (At - 10); B pending
        string? Rule(CommitProofGuard.ReviewWorld w) => CommitProofGuard.ReviewOnce("Bash", Quoted, $"{_t}/a", w)!.Refusal?.Rule[..2];
        // 22331's shape: no trailers, a 'changes' with no CommitSession recorded after the parent's approve
        Assert.Null(Rule(WithEpisode(repo, (6446, C, "", At.AddMinutes(-9)))));
        // 22226's shape: one session, its 'changes' recorded seconds before the parent's approve in the same run
        var s = new FakeRepo();
        s.Git[TrailerFmt + A] = Lead;
        s.Git[TrailerFmt + B] = Lead;
        Assert.Null(Rule(WithEpisode(s, (6350, C, "session_01LEADLD", At.AddMinutes(-10).AddSeconds(-14)))));
        // KEPT refused: another session's 'changes' (23485's shape), one recorded well before the approve, the parent's own,
        // and none at all (23456, 23482)
        Assert.Equal("R5", Rule(WithEpisode(s, (6836, C, "session_01OTHERS", At.AddMinutes(-5)))));
        Assert.Equal("R5", Rule(WithEpisode(s, (6822, C, "session_01LEADLD", At.AddMinutes(-10 - CommitProofGuard.EpisodeLeadMinutes - 1)))));
        Assert.Equal("R5", Rule(WithEpisode(s, (6001, A, "session_01LEADLD", At.AddMinutes(-9)))));
        Assert.Equal("R5", Rule(WithEpisode(s)));
    }

    // ---- R6 ------------------------------------------------------------------------------------------------------------------

    private string BigRepo()
    {
        var d = $"{_t}/r6-{Guid.NewGuid():N}";
        Directory.CreateDirectory(d);
        foreach (var a in new[] { new[] { "init", "-q" }, new[] { "config", "user.email", "t@example.invalid" }, new[] { "config", "user.name", "t" } })
            Assert.True(Git.Exec(d, TimeSpan.FromSeconds(30), a).Ok);
        File.WriteAllText($"{d}/seed.txt", "x\n");
        Assert.True(Git.Exec(d, TimeSpan.FromSeconds(30), "add", "-A").Ok);
        Assert.True(Git.Exec(d, TimeSpan.FromSeconds(30), "-c", "core.hooksPath=nul", "commit", "-q", "-m", "seed").Ok);
        return d;
    }

    private static void Stage(string repo, string path, int lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName($"{repo}/{path}")!);
        File.WriteAllLines($"{repo}/{path}", Enumerable.Range(0, lines).Select(i => $"line {i} of {path}"));
        Assert.True(Git.Exec(repo, TimeSpan.FromSeconds(30), "add", "--", path).Ok);
    }

    private const string FakeKorReview = "DIFF_CAP = 2_000\nGENERATED = {\n    \"tools/v/vendor/bundle.js\": {\n        \"dir\": \"tools/v\",\n    },\n}\n" +
        "        return (os.path.splitext(parts[-1])[1] in {\".json\", \".csv\"}\nRUN_DATA = {\n    \"KOR.Drafter\": {\"roots\": [\"jobs/*/\"], \"suffixes\": [\".e2k\"]},\n}\n";

    private static string? R6(string command, string cwd, string? script = FakeKorReview) =>
        CommitProofGuard.Decide("Bash", command, cwd, new CommitProofGuard.ReviewWorld(
            (d, a) => Git.Run(d, TimeSpan.FromSeconds(30), a), _ => Array.Empty<IReadOnlyDictionary<string, object?>>(), () => At,
            _ => false, () => script))?.Rule;

    [Fact]
    public void D9_R6_ACommitOverTheReviewCap_IsRefused_TheDataOnItsOwnPasses()
    {
        var r = BigRepo();
        Stage(r, "src/Small.cs", 10);
        Assert.Null(R6("git commit -q -m small", r));                                         // MustAllow: under the cap
        Stage(r, "src/Big.cs", 200);
        Stage(r, "data/rows.json", 200);
        var why = CommitProofGuard.Decide("Bash", "git commit -q -m big", r, new CommitProofGuard.ReviewWorld(
            (d, a) => Git.Run(d, TimeSpan.FromSeconds(30), a), _ => Array.Empty<IReadOnlyDictionary<string, object?>>(), () => At, _ => false, () => FakeKorReview));
        Assert.Equal(CommitProofGuard.CapRule, why!.Rule);                                    // MustRefuse: over it
        Assert.Contains("over kor_review's DIFF_CAP of 2,000", why.Why);
        Assert.Contains("data/rows.json", why.Why);
        Assert.Equal(CommitProofGuard.CapRule, R6($"cd \"{r}\" && git commit -q -m big", _t));
        Assert.Equal(CommitProofGuard.CapRule, R6("git commit -q -m big -- src/Big.cs data/rows.json", r));
        // the split: the data alone passes, and the code alone under the cap passes
        Assert.Null(R6("git commit -q -m data -- data/rows.json", r));
        Assert.True(Git.Exec(r, TimeSpan.FromSeconds(30), "reset", "-q", "--", "src/Big.cs").Ok);
        Assert.Equal(CommitProofGuard.CapRule, R6("git commit -q -m data-and-small", r));   // data beside code: split it
        Assert.Null(R6("git commit -q -m small -- src/Small.cs", r));
        // a commit of only GENERATED outputs passes whatever its size
        Assert.True(Git.Exec(r, TimeSpan.FromSeconds(30), "reset", "-q").Ok);
        Stage(r, "tools/v/vendor/bundle.js", 400);
        Assert.Null(R6("git commit -q -m bundle", r));
        Stage(r, "src/Big.cs", 200);
        Assert.Equal(CommitProofGuard.CapRule, R6("git commit -q -m bundle-and-code", r));
        // review 7052: concluding a merge is not refused (kor_review settles or reviews its own resolution only)
        var head = Git.Run(r, TimeSpan.FromSeconds(30), "rev-parse", "HEAD")!.Trim();
        File.WriteAllText($"{r}/.git/MERGE_HEAD", head + "\n");
        Assert.Null(R6("git commit -q --no-edit", r));
        File.Delete($"{r}/.git/MERGE_HEAD");
        Assert.Equal(CommitProofGuard.CapRule, R6("git commit -q --no-edit", r));
        // fails open: kor_review.py unreadable, or no DIFF_CAP in it; not a commit
        Assert.Null(R6("git commit -q -m big", r, null));
        Assert.Null(R6("git commit -q -m big", r, "CAP = 1\n"));
        Assert.Null(R6("git status", r));
    }

    [Fact]
    public void D9_R6_ReadsTheLimitsFromTheRealKorReview()
    {
        if (!File.Exists(CommitProofGuard.KorReviewPath)) return;   // a PC without the Framework checkout
        var l = CommitProofGuard.ReviewLimits.From(File.ReadAllText(CommitProofGuard.KorReviewPath))!;
        Assert.Equal(300_000, l.Cap);
        Assert.Contains("tools/model_viewer/vendor/viewer.bundle.js", l.Generated);
        Assert.Contains(".json", l.DataSuffixes);
        Assert.Contains(".e2k", l.DataSuffixes);
        Assert.DoesNotContain(".cs", l.DataSuffixes);
    }
}
