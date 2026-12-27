using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// D9 E worker GA (Framework lanes/2026-12-27/BRIEF-D9E-GA.md): item 3's R5 same-session test by the session's OWN transcript
/// (FD's report: the lead and its in-process workers carry one Claude-Session trailer), and item 4's third-review cap (two
/// distinct 'changes' reviewer sessions on a branch line, then a DECISION to the lead).
/// Faked git, board and transcript (the R5 FakeRepo above: A approved 10 min ago, on this branch and its upstream; B unpushed).
/// COMPARES: R5's rule (refused / allowed) and the decision text it returns. DOES NOT COMPARE: the hook's logging of the
/// decision row (Program.CommitProof), a real reflog after a real rebase (the line's rev-list is faked).
/// SAME-CLASS FAULT IT WOULD MISS: a 'changes' session on a commit the faked rev-list leaves out of the line.
/// </summary>
public sealed partial class CommitProofGuardTests
{
    private static TurnCapture.ToolCall Call(string command, string cwd, DateTimeOffset started, DateTimeOffset? completed, bool background = false) =>
        new(1, "toolu_ga", "Bash", command, cwd, background, "", false, null) { StartedAt = started, CompletedAt = completed };

    /// <summary>A's commit 15 minutes before now, in checkout Operations-w1 of repo Operations.</summary>
    private static FakeRepo Committed()
    {
        var repo = new FakeRepo();
        repo.Git["log -1 --format=%cI " + A] = At.AddMinutes(-15).ToString("yyyy-MM-ddTHH:mm:ssK", System.Globalization.CultureInfo.InvariantCulture);
        repo.Git["rev-parse --show-toplevel"] = "C:/x/Operations-w1";
        return repo;
    }

    private string? R5With(FakeRepo repo, params TurnCapture.ToolCall[] calls) =>
        CommitProofGuard.ReviewOnce("Bash", Quoted, $"{_t}/a", repo.World with { ShellCalls = _ => calls })?.Refusal?.Rule[..2];

    [Fact]
    public void D9Ga_R5_OneSessionIsTheTranscriptThatRanTheParentsCommit()
    {
        var t = At.AddMinutes(-15);
        var commit = "cd \"/c/x/Operations-w1\" && git commit -q -m \"piece 1\"";
        // MustRefuse: this session's own call was running when git stamped the parent (the per-commit cycle)
        Assert.Equal("R5", R5With(Committed(), Call(commit, "C:/x/Operations-w1", t.AddSeconds(-5), t.AddSeconds(3))));
        Assert.Equal("R5", R5With(Committed(), Call("git commit -q -m x && git log --oneline -1", "C:\\x\\Operations-w1", t.AddSeconds(-2), t.AddSeconds(1))));
        Assert.Equal("R5", R5With(Committed(), Call(commit, "C:/x", t.AddSeconds(-5), null, background: true)));   // still running
        // MustAllow (FD's report, the lead's case): same trailer on both, but this transcript did not make the parent
        var shared = Committed();
        shared.Git[TrailerFmt + A] = Lead;
        shared.Git[TrailerFmt + B] = Lead;
        Assert.Null(R5With(shared, Call(commit, "C:/x/Operations-w1", t.AddMinutes(8), t.AddMinutes(8).AddSeconds(4))));   // a later commit of its own
        Assert.Null(R5With(shared, Call(commit.Replace("w1", "w2"), "C:/x/Operations-w2", t.AddSeconds(-5), t.AddSeconds(3))));   // another checkout
        Assert.Null(R5With(shared));                                                                                             // no commit call at all
        Assert.Null(R5With(shared, Call("git status && cat notes.txt", "C:/x/Operations-w1", t.AddSeconds(-5), t.AddSeconds(3))));
        // the repo's main folder name counts too (a review run from the main checkout)
        Assert.Equal("R5", R5With(Committed(), Call("cd \"/c/x/Operations\" && git commit -q -m y", "C:/x", t.AddSeconds(-5), t.AddSeconds(3))));
        // no transcript, or no commit time: the trailers decide, as before (both empty here: one line)
        Assert.Equal("R5", R5(Quoted, Committed()));
        var noTime = new FakeRepo();
        Assert.Equal("R5", R5With(noTime));
        noTime.Git[TrailerFmt + A] = Fe;
        Assert.Null(R5With(noTime));
    }

    /// <summary>Review 7279: through kor enforce, an in-process worker (agent_id) is judged on ITS OWN transcript
    /// (&lt;session&gt;/subagents/agent-&lt;id&gt;.jsonl), not the lead's transcript_path.</summary>
    [Fact]
    public void D9Ga_R5_ThroughTheHook_AWorkersOwnTranscriptIsRead()
    {
        var t = At.AddMinutes(-15);
        string Line(object o) => System.Text.Json.JsonSerializer.Serialize(o);
        string Stamp(DateTimeOffset d) => d.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);
        var lead = $"{_t}/{Session}.jsonl";
        File.WriteAllText(lead, Line(new { type = "user", timestamp = Stamp(t.AddMinutes(-30)), origin = new { kind = "human" }, message = new { role = "user", content = "go" } }) + "\n");
        var agent = "a1b2c3d4e5f60718";
        Directory.CreateDirectory($"{_t}/{Session}/subagents");
        File.WriteAllLines($"{_t}/{Session}/subagents/agent-{agent}.jsonl", new[]
        {
            Line(new { type = "user", isSidechain = true, timestamp = Stamp(t.AddMinutes(-5)), message = new { role = "user", content = "your brief" } }),
            Line(new { type = "assistant", isSidechain = true, timestamp = Stamp(t.AddSeconds(-5)), cwd = "C:/x/Operations-w1",
                       message = new { role = "assistant", content = new object[] { new { type = "tool_use", id = "toolu_w1", name = "Bash", input = new { command = "cd \"/c/x/Operations-w1\" && git commit -q -m \"piece 1\"" } } } } }),
            Line(new { type = "user", isSidechain = true, timestamp = Stamp(t.AddSeconds(3)),
                       message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = "toolu_w1", content = "" } } } }),
        });
        var repo = Committed();
        repo.Git[TrailerFmt + A] = Fe;   // the trailers alone would allow: only the transcript proves the parent is this worker's
        string Hook(string? agentId)
        {
            using var db = BrainDb.OpenRolledBack();
            using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
            var payload = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["hook_event_name"] = "PreToolUse", ["session_id"] = Session, ["cwd"] = $"{_t}/a", ["tool_name"] = "Bash", ["tool_input"] = new { command = Quoted },
                ["transcript_path"] = lead, ["agent_id"] = agentId,
            });
            var output = new StringWriter();
            Assert.Equal(0, Program.Run(new[] { "enforce", "--module", "Operations", "--hook", "--cache-dir", $"{_t}/cache", "--only", "commit-proof", "--no-log" },
                () => payload, output, new StringWriter(), $"{_t}/hook.log", db, board));
            return output.ToString();
        }
        Program.CommitProofWorld.Value = repo.World;
        try
        {
            Assert.Contains("R5 ONE REVIEW PER RANGE", Hook(agent));      // MustRefuse: the worker's own commit-by-commit cycle
            Assert.DoesNotContain("R5", Hook(null));                       // the lead: its transcript made no commit (the trailers differ)
            Assert.DoesNotContain("R5", Hook("ffffffffffffffff"));         // no such worker file: the trailers decide (they differ)
        }
        finally { Program.CommitProofWorld.Value = null; }
    }

    private static readonly string Dd = new('d', 40);

    /// <summary>A re-review after 'changes' on B (R5 itself allows it), the line holding A, B and C (C: a rebased-away tip).</summary>
    private static FakeRepo ReReview()
    {
        var repo = new FakeRepo();
        repo.Rows.Clear();
        repo.Rows.Add((A, "approve", At.AddMinutes(-90)));
        repo.Rows.Add((B, "changes", At.AddMinutes(-5)));
        repo.Git["reflog show --format=%H -n 200 refs/heads/sd-x"] = $"{B}\n{C}";
        repo.Git[$"rev-list --since=2026-12-14T19:00:00Z HEAD {B} {C} --not --exclude=sd-x --branches --exclude=origin/sd-x --remotes"] = $"{B}\n{C}\n{A}";
        return repo;
    }

    private static CommitProofGuard.ReviewWorld Capped(FakeRepo repo, (int Id, string Sha, string Verdict, string Session, DateTimeOffset At)[] reviews,
                                                       DateTimeOffset? decision = null)
    {
        var world = repo.World;
        return world with
        {
            Board = select =>
            {
                if (select.Contains("ReviewerSession", StringComparison.Ordinal))
                    return reviews.Select(r => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
                        { ["Id"] = r.Id, ["Sha"] = r.Sha, ["Verdict"] = r.Verdict, ["ReviewerSession"] = r.Session, ["RecordedAtUtc"] = r.At }).ToList();
                if (select.Contains("GuardRefusal", StringComparison.Ordinal))
                    return select.Contains("line Operations:refs/heads/sd-x:", StringComparison.Ordinal)
                        ? new List<IReadOnlyDictionary<string, object?>> { new Dictionary<string, object?> { ["At"] = decision } }
                        : new List<IReadOnlyDictionary<string, object?>>();
                return world.Board(select);
            },
        };
    }

    private const string Decided = "KOR_REVIEW_LEAD_DECISION=\"the lead read both reviews and orders one more round now\" ";

    [Fact]
    public void D9Ga_R5_AThirdReviewAfterTwoChangesSessionsIsTheLeadsDecision()
    {
        var two = new[] { (7046, C, "changes", "891bcf7a-s1", At.AddMinutes(-40)), (7073, B, "changes", "2d3e802e-s2", At.AddMinutes(-5)),
                          (7074, A, "changes", "2d3e802e-s2", At.AddMinutes(-5)) };
        // MustRefuse: two distinct 'changes' sessions (one writes a row per commit), a re-review after 'changes' included
        var once = CommitProofGuard.ReviewOnce("Bash", Quoted, $"{_t}/a", Capped(ReReview(), two))!;
        Assert.Equal(CommitProofGuard.ThirdReviewRule, once.Refusal!.Rule);
        Assert.Contains("891bcf7a (oversight.Review 7046", once.Refusal.Why);
        Assert.Contains("2d3e802e (oversight.Review 7073-7074", once.Refusal.Why);
        Assert.Contains("DECISION to your lead", once.Refusal.Why);
        // R5's own override is no way past it
        Assert.Equal(CommitProofGuard.ThirdReviewRule, CommitProofGuard.ReviewOnce("Bash",
            "KOR_REVIEW_AGAIN_BECAUSE=\"a new piece that really needs its own review right now\" " + Quoted, $"{_t}/a", Capped(ReReview(), two))!.Refusal!.Rule);
        // MustAllow: one 'changes' session (the one re-review); an approve-only session after the first resets it; a session
        // on a commit off the line (another branch's) does not count
        Assert.Null(CommitProofGuard.ReviewOnce("Bash", Quoted, $"{_t}/a", Capped(ReReview(), two[1..]))!.Refusal);
        Assert.Null(CommitProofGuard.ReviewOnce("Bash", Quoted, $"{_t}/a", Capped(ReReview(), two.Append((7060, A, "approve", "f58d01e5-s0", At.AddMinutes(-20))).ToArray()))!.Refusal);
        Assert.Null(CommitProofGuard.ReviewOnce("Bash", Quoted, $"{_t}/a", Capped(ReReview(), new[] { (7040, Dd, "changes", "other-s9", At.AddMinutes(-50)), two[1] }))!.Refusal);
        // the lead's decision: set, it lets the review run and returns the text to log (opening with the line); logged, it resets
        var decided = CommitProofGuard.ReviewOnce("Bash", Decided + Quoted, $"{_t}/a", Capped(ReReview(), two))!;
        Assert.Null(decided.Refusal);
        Assert.StartsWith("line Operations:refs/heads/sd-x: the lead read both reviews", decided.Decision);
        Assert.Null(CommitProofGuard.ReviewOnce("Bash", Quoted, $"{_t}/a", Capped(ReReview(), two, decision: At.AddMinutes(-3)))!.Refusal);
        Assert.Equal(CommitProofGuard.ThirdReviewRule, CommitProofGuard.ReviewOnce("Bash", Quoted, $"{_t}/a", Capped(ReReview(), two, decision: At.AddMinutes(-60)))!.Refusal!.Rule);
        var short_ = CommitProofGuard.ReviewOnce("Bash", "KOR_REVIEW_LEAD_DECISION=\"go again\" " + Quoted, $"{_t}/a", Capped(ReReview(), two))!;
        Assert.Contains("holds 2 word(s)", short_.Refusal!.Why);
        // no decision text when the cap had nothing to say
        Assert.Null(CommitProofGuard.ReviewOnce("Bash", Decided + Quoted, $"{_t}/a", Capped(ReReview(), two[1..]))!.Decision);
        // fails open: the line's git read fails
        var noReflog = ReReview();
        noReflog.Git.Remove("reflog show --format=%H -n 200 refs/heads/sd-x");
        Assert.Null(CommitProofGuard.ReviewOnce("Bash", Quoted, $"{_t}/a", Capped(noReflog, two))!.Refusal);
    }
}
