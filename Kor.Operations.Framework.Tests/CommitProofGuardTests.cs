using System.Text.Json;
using System.Text.Json.Nodes;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): <see cref="CommitProofGuard"/>. No command is run, each is text for the guard.
/// COVERS: every case of Framework tools/commit_proof_guard_test.py, the changed ones named; the 86 real refusals of 11 Nov to
/// 14 Dec with the verdict each was judged (Fixtures/commit-proof/judged.jsonl: full commands off the transcripts, heredoc bodies
/// and messages over 200 characters cut to their first line, `pwd=` written `pwd` in one so the secret guard passes it); each
/// narrowing both ways, on two folders holding a .git; the kor enforce wiring, its row, --no-log and (row 10824) every module; R3's
/// exit gates and review-APPROVE gate with their near misses; R4 in a main checkout, a worktree (.git file) and a missing folder;
/// the 15-25 Dec replay's 3 wrong R3 refusals and 9 R4 worktree range reviews (Fixtures/commit-proof/r3-wrong-replay.jsonl,
/// r4-worktree-replay.jsonl).
/// DOES NOT COVER: the installed kor.exe under the real settings; a command whose folder is built at run time in both steps.
/// Same-class fault it would miss: a new failing step (say `cargo test`) that STEP_FAILS never listed.
/// </summary>
[Collection(LiveDb.Name)]
public sealed partial class CommitProofGuardTests : IDisposable
{
    private const string Session = "zz-test-commit-proof";
    private readonly string _t = Directory.CreateTempSubdirectory("commitproof-").FullName.Replace('\\', '/');

    public CommitProofGuardTests()
    {
        foreach (var d in new[] { "a/.git", "a/tools", "b/.git", "sd griffin-ui/.git" }) Directory.CreateDirectory($"{_t}/{d}");
    }

    public void Dispose()
    {
        foreach (var f in Directory.EnumerateFiles(_t, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);   // git's read-only objects
        Directory.Delete(_t, true);
    }

    private string? Rule(string command, string tool = "Bash") =>
        CommitProofGuard.Decide(tool, command.Replace("{T}", _t), $"{_t}/a")?.Rule[..2];

    // ---- the Python test's cases ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("R3", "dotnet test X.csproj; git commit -m \"ok\" -- a.cs")]                                  // 124986
    [InlineData("R3", "python -I tools/x_test.py\ngit commit -m \"x\" -- tools/x.py")]
    [InlineData("R3", "dotnet test X && echo ok; git commit -m \"x\" -- a.cs")]
    [InlineData("R4", "python -I tools/kor_review.py review HEAD")]                                           // 131680
    [InlineData("R4", "python -I \"C:/x/tools/kor_review.py\" review HEAD~1..HEAD")]
    [InlineData("R4", "python -I tools/kor_review.py review 1234abc..HEAD --per-commit")]
    public void PythonRedCases_StayRefused(string rule, string command) => Assert.Equal(rule, Rule(command));

    /// <summary>Red in the Python, allowed on purpose: a lone git add (131733), the slot take (kor machine take now), R1 and R2.</summary>
    [Theory]
    [InlineData("git commit -m \"new\" -- a b; git add -N .")]
    [InlineData("( set -C; echo me > slot ) ; dotnet build; rm -f slot")]
    [InlineData("( set -C; echo me > \"$S\" ) && echo took; dotnet build -v q; dotnet test; rm -f \"$S\"")]
    [InlineData("( set -C; echo me > \"$S\" ) && { dotnet test X; }; rm -f \"$S\"")]
    [InlineData("( set -C; echo me > \"$S\" ) && echo SLOT TAKEN; set -o pipefail; dotnet test X | tail -3; rm -f \"$S\"")]
    [InlineData("git commit -m \"add a case for the view prefix\"")]
    [InlineData("git commit -m \"no-red:\" -- tests/a_test.py")]
    [InlineData("git commit -m \"colour fix\" -- tests/a_test.py")]
    [InlineData("git commit -q -F - -- tests/a_test.py <<'EOF'\nprefix case\nEOF")]
    [InlineData("git commit -m \"census fixture plus the reader\"")]
    public void PythonRedCases_OfTheDroppedRules_NowPass(string command) => Assert.Null(Rule(command));

    [Theory]
    [InlineData("dotnet test X.csproj && git commit -m \"ok\" -- a.cs")]
    [InlineData("( set -C; echo me > slot ) && dotnet build && rm -f slot")]
    [InlineData("git commit -m \"a; dotnet test; b\" -- a.cs")]
    [InlineData("cd /x; git commit -m \"y\" -- a")]
    [InlineData("git commit -m \"y\" -- a; git log -1 --format=%H")]
    [InlineData("git status --short tools/a_test.py; git commit -m \"y\" -- tools/a.py")]
    [InlineData("git commit -q -F - -- a.py <<'EOF'\nfix\ngit add was wrong here\ndotnet test\ngit commit\nEOF\ngit log -1")]
    [InlineData("( set -C; echo me > \"$S\" ) && { set -o pipefail; dotnet test X | tail -5; rm -f \"$S\"; }")]
    [InlineData("( set -C; echo me > \"$S\" ) || { echo held; cat \"$S\"; exit 1; }; dotnet test X; rm -f \"$S\"")]
    [InlineData("( set -C; echo me > \"$S\" ) && echo TAKEN || { echo HELD; exit 1; }; dotnet test X; rm -f \"$S\"")]
    [InlineData("if ( set -C; echo me > \"$S\" ) 2>/dev/null; then dotnet test; rm -f \"$S\"; fi")]
    [InlineData("python -I tools/kor_review.py review be51ea7c")]
    [InlineData("python -I tools/kor_review.py review")]
    [InlineData("python -I tools/kor_review.py verdicts HEAD")]
    [InlineData("git commit -m \"ran python -I tools/kor_review.py review HEAD by mistake\" -- a")]
    public void PythonGreenCases_StayAllowed(string command) => Assert.Null(Rule(command));

    // ---- the 86 real refusals ------------------------------------------------------------------------------------------------

    [Fact]
    public void TheJudgedRefusals_TheRightOfR3AndR4StayRefused_EveryOtherPasses()
    {
        var rows = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "commit-proof", "judged.jsonl"))
            .Select(l => JsonNode.Parse(l)!.AsObject().ToDictionary(p => p.Key, p => p.Value!.ToString())).ToList();
        Assert.Equal(86, rows.Count);
        int Count(string rule, string verdict) => rows.Count(r => r["rule"] == rule && r["verdict"] == verdict);
        Assert.Equal((52, 14, 5, 13), (Count("R3", "right"), Count("R3", "wrong"), Count("R4", "right"), rows.Count(r => r["rule"] is "R1" or "R2")));
        var off = new List<string>();
        foreach (var r in rows)
        {
            // the one 'unclear' stays refused: its push waits on a grep of the review's output, not on the commit
            var want = r["rule"] is "R3" or "R4" && r["verdict"] is "right" or "unclear" ? r["rule"] : null;
            var got = CommitProofGuard.Decide(r["tool"], r["command"], r["cwd"])?.Rule[..2];
            if (got != want) off.Add($"{r["at"]} {r["session"]} {r["rule"]} {r["verdict"]} ({r["shape"]}): {got ?? "allowed"}");
        }
        Assert.True(off.Count == 0, $"{rows.Count - off.Count} of {rows.Count} as judged; not: {string.Join("\n", off)}");
    }

    /// <summary>14 Dec 22:02, session 826c8c46: a failed commit, then a push of what was there.</summary>
    [Fact]
    public void Origin_CommitThenPush_IsRefused_AndJoinedItPasses()
    {
        Assert.Equal("R3", Rule("git add docs/a.md && git commit -q -m \"x\"; git log --oneline -1; git push fs01 main"));
        Assert.Null(Rule("git add docs/a.md && git commit -q -m \"x\" && git log --oneline -1 && git push fs01 main"));
        var said = CommitProofGuard.Says(CommitProofGuard.Decide("Bash", "git commit -m x; git push", _t)!);
        Assert.Contains("`git push` comes after `git commit -m x`", said);
        Assert.Contains("Join them with &&", said);
    }

    // ---- each narrowing, both ways -------------------------------------------------------------------------------------------

    [Theory]
    // the same repo root, through cd, pushd, a variable and git -C
    [InlineData(true, "cd {T}/a/tools; python x_test.py; cd ..; git commit -m x -- y")]
    [InlineData(true, "git commit -m x; git -C {T}/a push")]
    [InlineData(true, "R={T}/b; cd \"$R\"; git commit -m x; git -C \"{T}/b\" push")]
    [InlineData(false, "git commit -m x; git -C {T}/b push")]
    [InlineData(false, "git commit -m x; cd {T}/b && git push")]
    [InlineData(false, "R={T}/b; git commit -m x; cd \"$R\" && git add . && git commit -m y")]
    [InlineData(false, "git -C \"{T}/b\" commit -m \"$(git log -1)\"; git push")]
    // after a commit: an add that a later commit picks up without its own paths
    [InlineData(true, "git commit -m x; git add b && git commit -m y")]
    [InlineData(true, "git commit -m x; git add b && git commit -q -F - <<'EOF' 2>&1 | tail -1\nbody\nEOF")]
    [InlineData(false, "git commit -m x; git add b && git commit -m y -- b")]
    [InlineData(false, "git commit -m x; git add b && git commit -m \"$(cat <<'EOF'\nit's \"y\"\nEOF\n)\" -- b")]
    [InlineData(false, "git commit -m x; git add b")]
    [InlineData(false, "git commit -m x; git commit -m y")]
    [InlineData(false, "dotnet build X; git add b")]
    // the step's own failure exits, or the newline only continues the line
    [InlineData(false, "dotnet test X || exit 1; git commit -m x")]
    [InlineData(false, "dotnet test X > o.txt || { cat o.txt; exit 1; }; git commit -m x")]
    [InlineData(true, "dotnet test X || echo bad; git commit -m x")]
    [InlineData(false, "dotnet test X &&\n  git commit -m x")]
    [InlineData(false, "git commit -m \"$(cat <<'EOF'\na; b\nEOF\n)\" && git push")]
    // an if, or [ ], on the result
    [InlineData(false, "dotnet test X; if [ $? -eq 0 ]; then git add a && git commit -m x; fi")]
    [InlineData(false, "dotnet test X; rc=$?; [ $rc = 0 ] && git commit -m x")]
    [InlineData(false, "dotnet test X > \"$S/o.txt\" 2>&1; if grep -q Passed \"$S/o.txt\"; then git add a && git commit -m x; fi")]
    [InlineData(true, "dotnet test X; if [ -f y ]; then git add a && git commit -m x; fi")]
    [InlineData(true, "dotnet test X; if [ $? -eq 0 ]; then echo ok; fi; git commit -m x")]
    [InlineData(true, "dotnet test X; echo \"exit $?\" && git commit -m x")]
    [InlineData(true, "dotnet test X 2>/dev/null; if ls y 2>/dev/null; then git add a && git commit -m x; fi")]
    [InlineData(false, "dotnet test X; if [ $? -ne 0 ]; then echo bad; else git add a && git commit -m x; fi")]
    // a later test or build, joined with && and its own exit code
    [InlineData(false, "python x_test.py; python x_test.py && git commit -m x")]
    [InlineData(true, "python x_test.py; python x_test.py | tail -1 && git commit -m x")]
    [InlineData(true, "git commit -m x; dotnet test X && git push")]   // a passing test says nothing of the commit
    // R4
    [InlineData(false, "python -I tools/kor_review.py review --shas $(git rev-parse --short HEAD)")]
    public void TheNarrowings(bool refused, string command) => Assert.Equal(refused, Rule(command) is not null);

    /// <summary>Review 5445: a quoted "exit" is no exit, and >>/dev/null is no output file a later if can read.</summary>
    [Theory]
    [InlineData("dotnet test X || echo \"exit $?\"; git commit -m x")]
    [InlineData("dotnet test X >>/dev/null; if ls y 2>/dev/null; then git add a && git commit -m x; fi")]
    public void WhatOnlyLooksLikeAGate_IsRefused(string command) => Assert.Equal("R3", Rule(command));

    [Theory]
    [InlineData(true, "git commit -m 'x' 2>&1 | Select-Object -Last 1; git push")]
    [InlineData(true, "Set-Location '{T}/b'; dotnet build X; Set-Location '{T}/b'; git push")]
    [InlineData(false, "git commit -m x; Set-Location '{T}/b'; git push")]
    [InlineData(false, "dotnet test X; if ($LASTEXITCODE -eq 0) { git commit -m x; git push }")]
    [InlineData(false, "git commit -m @'\na; git push\n'@ && git push")]
    public void PowerShell(bool refused, string command) => Assert.Equal(refused, Rule(command, "PowerShell") is not null);

    // ---- row 10824: R3's exit gates and the review's APPROVE; R4 in a shared main checkout only -----------------------------------

    [Theory]
    // allowed: the step's status kept by the very next step, then a gate on it that exits when it is not 0
    [InlineData(false, "dotnet test X > o.txt 2>&1; t=$?; echo \"TEST EXIT $t\"; date; if [ $t -ne 0 ]; then grep -E '^ Failed' o.txt | cut -c1-200; exit 1; fi; unset TMP; cd ..; git push")]
    [InlineData(false, "dotnet build X > b.log 2>&1; b=$?; echo \"BUILD EXIT $b\"; [ $b -ne 0 ] && exit 1; date; git commit -m x")]
    [InlineData(false, "dotnet test X; t=$?; (( t != 0 )) && exit 2; git commit -m x")]
    [InlineData(false, "dotnet test X; t=$?; [ \"$t\" -eq 0 ] || exit 1; git commit -m x")]
    [InlineData(false, "set -o pipefail; dotnet test X | tail -3; t=${PIPESTATUS[0]}; if [ $t -ne 0 ]; then exit 1; fi; git commit -m x")]
    [InlineData(false, "dotnet test X; if [ $? -ne 0 ]; then echo bad; exit 1; fi; git commit -m x")]
    [InlineData(false, "git commit -m x; c=$?; if [ $c -ne 0 ]\nthen\n  exit 1\nfi\ngit push")]
    // still refused: the near misses
    [InlineData(true, "dotnet test X; t=$?; if [ $t -ne 0 ]; then echo bad; fi; git commit -m x")]                  // the if-block does not exit
    [InlineData(true, "dotnet test X; echo done; t=$?; if [ $t -ne 0 ]; then exit 1; fi; git commit -m x")]         // x kept from another step
    [InlineData(true, "dotnet test X; t=$?; t=0; if [ $t -ne 0 ]; then exit 1; fi; git commit -m x")]               // x set again
    [InlineData(true, "dotnet test X | tail -3; t=$?; if [ $t -ne 0 ]; then exit 1; fi; git commit -m x")]          // $? after a pipe is tail's
    [InlineData(true, "dotnet test X; t=$?; if [ $t -eq 0 ]; then exit 1; fi; git commit -m x")]                    // it exits on a pass
    [InlineData(true, "dotnet test X; t=$?; [ $t -ne 0 ] && echo bad; git commit -m x")]
    [InlineData(true, "dotnet test X; t=$?; if [ $t -ne 0 ]; then echo a; else exit 1; fi; git commit -m x")]      // the exit is in else
    [InlineData(true, "dotnet test X; t=$?; if [ $t -ne 0 ]; then echo a || exit 1; fi; git commit -m x")]         // an exit only after ||
    [InlineData(true, "dotnet test X; t=$?; git commit -m x; if [ $t -ne 0 ]; then exit 1; fi")]                    // the gate comes after
    [InlineData(true, "dotnet test X; t=$?; if [ $t -ne 0 ]; then if [ -f y ]; then exit 1; fi; fi; git commit -m x")]   // the exit is nested
    // a push behind grep -q APPROVE in the file a kor_review after the commit wrote
    [InlineData(false, "git commit -q -F m.txt 2>&1 | tail -1\npython -I tools/kor_review.py review > $P/r.txt 2>&1; grep -oE \" (APPROVE|CHANGES) \" $P/r.txt; grep -q \" APPROVE \" $P/r.txt && git push fs01 HEAD:x > $P/p.txt 2>&1; echo \"push $?\"")]
    [InlineData(false, "git commit -m x; python -I tools/kor_review.py review 2>&1 | tee \"$S/r.txt\"; grep -qE 'APPROVE' \"$S/r.txt\" && git push")]
    [InlineData(true, "git commit -m x; python -I tools/kor_review.py review > r.txt 2>&1; grep -q APPROVE other.txt && git push")]   // another file
    [InlineData(true, "git commit -m x; echo APPROVE > r.txt; grep -q APPROVE r.txt && git push")]                                       // no review wrote it
    [InlineData(true, "git commit -m x; python -I tools/kor_review.py review > r.txt 2>&1; grep APPROVE r.txt && git push")]           // no -q
    [InlineData(true, "git commit -m x; python -I tools/kor_review.py review > r.txt 2>&1; grep -q CHANGES r.txt && git push")]        // not APPROVE
    [InlineData(true, "python -I tools/kor_review.py review > r.txt 2>&1; git commit -m x; grep -q APPROVE r.txt && git push")]       // the review came first
    [InlineData(true, "dotnet test X; python ... kor_review.py review > r.txt; grep -q APPROVE r.txt && git push")]                   // review 6904: after a test, not a commit
    [InlineData(true, "dotnet test X; python -I tools/kor_review.py review > r.txt 2>&1; grep -q APPROVE r.txt && git push")]
    [InlineData(false, "git commit -q -m x; python -I tools/kor_review.py review > r.txt 2>&1; grep -q APPROVE r.txt && git push")]  // the commit-first shape (KOR.Drafter #10)
    public void R3_AGateThatExitsOnTheFailure_OrTheReviewsApprove_Passes(bool refused, string command) => Assert.Equal(refused, Rule(command) is not null);

    [Theory]
    [InlineData(false, "dotnet test X; $t = $LASTEXITCODE; if ($t -ne 0) { Write-Host bad; exit 1 }; git commit -m x")]
    [InlineData(false, "dotnet test X; if ($LASTEXITCODE -ne 0) { exit 1 }; git commit -m x")]
    // KNOWN MISS from before row 10824: PowerShell has no fi, so an if on the result before the commit is read as gating it,
    // whatever its block does
    [InlineData(false, "dotnet test X; $t = $LASTEXITCODE; if ($t -ne 0) { Write-Host bad }; git commit -m x")]
    public void R3_PowerShellsExitGate(bool refused, string command) => Assert.Equal(refused, Rule(command, "PowerShell") is not null);

    /// <summary>The 3 wrong R3 refusals of the 15-25 Dec replay (StandardDetails 22 Dec 18:18 and 19:27: the if-exit gate; KOR.Drafter
    /// 15 Dec 21:30: the push behind grep -q APPROVE): Fixtures/commit-proof/r3-wrong-replay.jsonl, commands and folders off the
    /// transcripts. All three pass now.</summary>
    [Fact]
    public void R3_TheReplaysThreeWrongRefusals_NowPass()
    {
        var rows = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "commit-proof", "r3-wrong-replay.jsonl"))
            .Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
        Assert.Equal(3, rows.Count);
        foreach (var r in rows)
            Assert.True(CommitProofGuard.Decide(r["tool"]!.ToString(), r["command"]!.ToString(), r["cwd"]!.ToString()) is null, $"{r["id"]} still refused");
    }

    [Fact]
    public void R4_OnlyInASharedMainCheckout_AWorktreeOrAMissingFolderPasses()
    {
        Directory.CreateDirectory($"{_t}/w/tools");
        File.WriteAllText($"{_t}/w/.git", "gitdir: C:/x/.git/worktrees/w");
        const string review = "python -I tools/kor_review.py review HEAD~3..HEAD";
        Assert.Equal("R4", Rule(review));                                      // {T}/a holds a .git folder
        Assert.Equal("R4", Rule("cd {T}/a/tools && " + review));
        Assert.Null(Rule("cd {T}/w && " + review));                            // a worktree: its .git is a file
        Assert.Null(Rule("cd \"{T}/w/tools\"; " + review));
        Assert.Null(Rule("cd {T}/gone && " + review));                         // a folder that does not exist (a removed worktree)
        Assert.Null(Rule("cd {T} && " + review));                              // under no git root
        Assert.Null(Rule(review + " --repo-root {T}/w"));                      // --repo-root, as R5 reads it
        Assert.Equal("R4", Rule("cd {T}/w && " + review + " --repo-root {T}/a"));
        Assert.True(BashGuard.SharedCheckout($"{_t}/a"));
        Assert.False(BashGuard.SharedCheckout($"{_t}/w/tools"));
        Assert.False(BashGuard.SharedCheckout($"{_t}/gone"));
        Assert.False(BashGuard.SharedCheckout(null));
        // through the seam: the folder asked is the review's, and the answer is the seam's
        var asked = new List<string?>();
        var world = new CommitProofGuard.ReviewWorld((_, _) => null, _ => Array.Empty<IReadOnlyDictionary<string, object?>>(), () => At, d => { asked.Add(d); return true; });
        Assert.Equal("R4", CommitProofGuard.Decide("Bash", $"cd {_t}/w && {review}", $"{_t}/a", world)?.Rule[..2]);
        Assert.Equal($"{_t}/w", Assert.Single(asked)?.Replace('\\', '/'));
    }

    /// <summary>The 9 R4 would-refusals of the 15-25 Dec replay (Operations 21-24 Dec, all workers' range reviews in their own
    /// worktrees, judged 0 of 9 right): Fixtures/commit-proof/r4-worktree-replay.jsonl, commands off the transcripts. Allowed with
    /// the seam saying "not a shared checkout" (the live disk agrees today: the 9 folders are gone); the same commands with the seam
    /// saying "shared" are still R4 - the narrowing, not a matcher change, is what lets them pass.</summary>
    [Fact]
    public void R4_TheReplaysNineWorktreeRangeReviews_Pass_AndInASharedCheckoutStayRefused()
    {
        var rows = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "commit-proof", "r4-worktree-replay.jsonl"))
            .Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
        Assert.Equal(9, rows.Count);
        CommitProofGuard.ReviewWorld World(bool shared) => new((_, _) => null, _ => Array.Empty<IReadOnlyDictionary<string, object?>>(), () => At, _ => shared);
        foreach (var r in rows)
        {
            var (tool, command, cwd) = (r["tool"]!.ToString(), r["command"]!.ToString(), r["cwd"]!.ToString());
            Assert.True(CommitProofGuard.Decide(tool, command, cwd, World(false)) is null, $"{r["id"]} refused in a worktree");
            Assert.True(CommitProofGuard.Decide(tool, command, cwd, World(true))?.Rule.StartsWith("R4", StringComparison.Ordinal) == true, $"{r["id"]} not R4 when shared");
        }
    }

    // ---- through kor enforce ---------------------------------------------------------------------------------------------------

    private (string Output, int Logged) Enforce(string command, bool live, string module, params string[] extra)
    {
        using var db = BrainDb.OpenRolledBack();
        using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["hook_event_name"] = live ? "PreToolUse" : null, ["session_id"] = Session, ["cwd"] = $"{_t}/a", ["tool_name"] = "Bash", ["tool_input"] = new { command },
        });
        var output = new StringWriter();
        var args = new[] { "enforce", "--module", module, "--hook", "--cache-dir", $"{_t}/cache" }.Concat(extra).ToArray();
        Assert.Equal(0, Program.Run(args, () => payload, output, new StringWriter(), $"{_t}/hook.log", db, board));
        using var c = board.Command($"SELECT COUNT(*) FROM oversight.GuardRefusal WHERE Guard = N'commit-proof' AND [Session] = N'{Session}'");
        return (output.ToString().Trim(), Convert.ToInt32(c.ExecuteScalar()));
    }

    // ---- R5 ONE REVIEW PER RANGE (row 10474) ---------------------------------------------------------------------------------

    private const string Quoted = "python -I \"C:/VIsual Studio Projects/Framework/tools/kor_review.py\" review";
    private static readonly string A = new('a', 40), B = new('b', 40), C = new('c', 40);
    private static readonly DateTimeOffset At = new(2026, 12, 21, 19, 0, 0, TimeSpan.Zero);

    /// <summary>A fake repo for R5: A (the parent, on this branch and its upstream) then B (unpushed); A approved 10 min ago.</summary>
    private sealed class FakeRepo
    {
        public readonly Dictionary<string, string?> Git = new()
        {
            ["rev-parse --path-format=absolute --git-common-dir"] = "C:/x/Operations/.git",
            ["rev-parse --symbolic-full-name @{upstream}"] = "refs/remotes/origin/sd-x",
            ["rev-list --reverse @{upstream}..HEAD"] = B,
            [$"rev-list --no-walk --parents {B}"] = $"{B} {A}",
            ["symbolic-ref -q HEAD"] = "refs/heads/sd-x",
            ["rev-parse HEAD"] = B,
            [$"for-each-ref --contains {A} --format=%(refname) refs/heads refs/remotes"] = "refs/heads/sd-x\nrefs/remotes/origin/sd-x\nrefs/remotes/origin/HEAD",
            [$"log -1 --format=%(trailers:key=Claude-Session,valueonly,separator=%x2C) {A}"] = "",
            [$"log -1 --format=%(trailers:key=Claude-Session,valueonly,separator=%x2C) {B}"] = "",
        };
        public readonly List<(string Sha, string Verdict, DateTimeOffset At)> Rows = new() { (A, "approve", At.AddMinutes(-10)) };
        public readonly List<string> Dirs = new();
        public readonly List<string> Selects = new();

        public CommitProofGuard.ReviewWorld World => new(
            (dir, args) => { Dirs.Add(dir.Replace('\\', '/')); return Git.TryGetValue(string.Join(' ', args), out var v) ? v : null; },
            select =>
            {
                Selects.Add(select);
                return Rows.Where(r => select.Contains($"'{r.Sha}'")).Select((r, i) => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
                    { ["Id"] = 6000 + i, ["Sha"] = r.Sha, ["Verdict"] = r.Verdict, ["RecordedAtUtc"] = r.At }).ToList();
            },
            () => At);
    }

    private CommitProofGuard.Once? Once(string command, FakeRepo repo, string tool = "Bash") =>
        CommitProofGuard.ReviewOnce(tool, command.Replace("{T}", _t), $"{_t}/a", repo.World);

    private string? R5(string command, FakeRepo? repo = null) => Once(command, repo ?? new FakeRepo())?.Refusal?.Rule[..2];

    [Theory]
    [InlineData(Quoted)]                                                                          // the form pre_push_review prints
    [InlineData(Quoted + " 2>&1 | tail -30")]
    [InlineData("cd \"{T}/sd griffin-ui\" && " + Quoted + " 2>&1 | grep -E \"APPROVE|CHANGES\"")]
    [InlineData("python -I tools/kor_review.py review --per-commit")]
    [InlineData("timeout 580 " + Quoted + " 2>&1 | tail -8")]
    [InlineData("git commit -q -m x && " + Quoted + " | tail -5; git push -q origin sd-x")]
    public void R5_AReviewAfterTheParentsApprove_IsRefused(string command)
    {
        var r = Once(command, new FakeRepo())!.Refusal!;
        Assert.Equal(CommitProofGuard.OnceRule, r.Rule);
        Assert.Contains("#133805", r.Why);
        Assert.Contains("One kor_review over the whole unpushed range, once, before push", r.Why);
        Assert.Contains($"{B[..10]}'s parent {A[..10]}", r.Why);
        Assert.Contains("10 min ago", r.Why);
    }

    [Fact]
    public void R5_TheUnpushedRangeReviewedCommitByCommit_IsRefused()
    {
        // A is unpushed too (no upstream): A approved, B pending - the per-commit cycle inside one unpushed range
        var repo = new FakeRepo();
        repo.Git["rev-parse --symbolic-full-name @{upstream}"] = null;
        repo.Git["rev-list --reverse HEAD --not --remotes"] = $"{A}\n{B}";
        repo.Git[$"rev-list --no-walk --parents {A} {B}"] = $"{A} {C}\n{B} {A}";
        repo.Git[$"for-each-ref --contains {A} --format=%(refname) refs/heads refs/remotes"] = "refs/heads/sd-x";
        Assert.Equal("R5", R5(Quoted, repo));
    }

    [Fact]
    public void R5_ShasPieceAndAgain_AreResolvedAsKorReviewDoes()
    {
        var repo = new FakeRepo();
        repo.Git[$"rev-parse --verify --quiet {B[..7]}^{{commit}}"] = B;
        repo.Git[$"rev-list --reverse --first-parent --no-merges {A[..7]}..{B[..7]}"] = B;
        Assert.Equal("R5", R5($"{Quoted} --shas {B[..7]}", repo));
        Assert.Equal("R5", R5($"{Quoted} --piece {A[..7]}..{B[..7]} --all-sessions", repo));
        repo.Git[$"rev-list --reverse {A[..7]}..{B[..7]}"] = B;
        Assert.Equal("R5", R5($"{Quoted} {A[..7]}..{B[..7]}", repo));
        // B already approved: nothing to review (allowed); with --again it is reviewed again, after its parent's approve (refused)
        repo.Rows.Add((B, "approve", At.AddMinutes(-2)));
        Assert.Null(R5(Quoted, repo));
        Assert.Equal("R5", R5(Quoted + " --again", repo));
    }

    [Fact]
    public void R5_TheFolderIsTheRepoRootOrWhereTheStepRuns()
    {
        var repo = new FakeRepo();
        R5($"{Quoted} --repo-root \"{{T}}/b\"", repo);
        Assert.All(repo.Dirs, d => Assert.Equal($"{_t}/b", d));
        repo.Dirs.Clear();
        R5($"cd \"{{T}}/b\" && {Quoted}", repo);
        Assert.All(repo.Dirs, d => Assert.Equal($"{_t}/b", d));
        Assert.Contains("Repo = N'Operations'", repo.Selects[0]);   // the main checkout's folder name, as kor_review's repo_name()
    }

    [Fact]
    public void R5_Allowed_AfterChanges_FirstOfBranch_OldApprove_AnotherSession_NoReview()
    {
        var changes = new FakeRepo();
        changes.Rows.Add((B, "changes", At.AddMinutes(-3)));
        Assert.Null(R5(Quoted, changes));                                           // a re-review after 'changes'
        var first = new FakeRepo();
        first.Git[$"for-each-ref --contains {A} --format=%(refname) refs/heads refs/remotes"] = "refs/heads/sd-x\nrefs/remotes/origin/develop";
        Assert.Null(R5(Quoted, first));                                             // the branch's first commit: its parent is develop's
        var old = new FakeRepo();
        old.Rows[0] = (A, "approve", At.AddMinutes(-CommitProofGuard.OnceMinutes - 1));
        Assert.Null(R5(Quoted, old));                                               // an approve older than N
        var parentChanges = new FakeRepo();
        parentChanges.Rows[0] = (A, "changes", At.AddMinutes(-5));
        Assert.Null(R5(Quoted, parentChanges));                                     // the parent's newest is not an approve
        var other = new FakeRepo();
        other.Git[$"log -1 --format=%(trailers:key=Claude-Session,valueonly,separator=%x2C) {A}"] = "session_01AAA";
        other.Git[$"log -1 --format=%(trailers:key=Claude-Session,valueonly,separator=%x2C) {B}"] = "session_01BBB";
        Assert.Null(R5(Quoted, other));                                             // two sessions' commits
        Assert.Null(R5("python -I tools/kor_review.py verdicts"));
        Assert.Null(R5("git commit -m \"kor_review.py review per commit is dumb\" -- a"));
        var empty = new FakeRepo();
        empty.Git["rev-list --reverse @{upstream}..HEAD"] = "";
        Assert.Null(R5(Quoted, empty));
    }

    [Fact]
    public void R5_TheOverride_NeedsEightWords_AndIsReturnedToBeLogged()
    {
        const string why = "a new piece the lead asked for after the push";
        var bash = Once($"{CommitProofGuard.OverrideVar}=\"{why}\" {Quoted} 2>&1 | tail -5", new FakeRepo())!;
        Assert.Null(bash.Refusal);
        Assert.Equal(why, bash.Override);
        var ps = Once($"$env:{CommitProofGuard.OverrideVar} = '{why}'; {Quoted}", new FakeRepo(), "PowerShell")!;
        Assert.Equal(why, ps.Override);
        var shortOne = Once($"{CommitProofGuard.OverrideVar}=\"just because\" {Quoted}", new FakeRepo())!;
        Assert.Null(shortOne.Override);
        Assert.Contains("holds 2 word(s); it needs at least 8", shortOne.Refusal!.Why);
    }

    [Fact]
    public void R5_AGitFailure_Throws_SoTheCallerLogsAndAllows()
    {
        var repo = new FakeRepo();
        repo.Git[$"for-each-ref --contains {A} --format=%(refname) refs/heads refs/remotes"] = null;
        Assert.Throws<InvalidOperationException>(() => Once(Quoted, repo));
        Assert.Throws<InvalidOperationException>(() => Once("cd /no/such/folder && " + Quoted, new FakeRepo()));
    }

    /// <summary>The regex fix also widens R4 to the quoted path (with spaces) and to `timeout N` in front.</summary>
    [Theory]
    [InlineData("R4", Quoted + " HEAD")]
    [InlineData("R4", "timeout 580 " + Quoted + " HEAD~2..HEAD")]
    [InlineData("R4", "python -I 'C:/VIsual Studio Projects/Framework/tools/kor_review.py' review HEAD")]
    [InlineData(null, Quoted + " be51ea7c")]
    [InlineData(null, "python -I \"C:/VIsual Studio Projects/Framework/tools/kor_review.py\" verdicts HEAD")]
    public void R4_ReadsTheQuotedPath(string? rule, string command) => Assert.Equal(rule, Rule(command));

    /// <summary>The judged replay (row 10474 item 4): the 23 kor_review review commands of the 21 Dec sd-griffin-* workers, each with
    /// what R5 read at that moment (the parent's newest verdict and its age off oversight.Review 6076-6163, the parent's other refs off
    /// the transcripts' pushes and rebases) and the judgement. Git and the board are faked from those rows: today's branches were
    /// squashed and rebased since, so the real git state of the moment cannot be read back.</summary>
    [Fact]
    public void R5_TheGriffinReplay_RefusesTheFourteenPerCommitCycles_AsJudged()
    {
        var rows = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "commit-proof", "r5-griffin.jsonl"))
            .Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
        Assert.Equal(23, rows.Count);
        var off = new List<string>();
        foreach (var r in rows)
        {
            var repo = new FakeRepo();
            repo.Rows.Clear();
            var minutes = (double?)r["parentApprovedMinAgo"];
            if (minutes is { } m) repo.Rows.Add((A, "approve", At.AddMinutes(-m)));
            if ((string?)r["firstVerdict"] is { } fv) repo.Rows.Add((B, fv, At.AddMinutes(-5)));
            if ((bool)r["otherLine"]!)
                repo.Git[$"for-each-ref --contains {A} --format=%(refname) refs/heads refs/remotes"] = "refs/heads/sd-x\nrefs/remotes/origin/develop";
            var command = (string)r["command"]!;
            if (command.StartsWith("git commit", StringComparison.Ordinal))
            {
                // the hook's moment: the command's own commit is not made yet. A per-commit cycle's parent A is HEAD (pushed: nothing
                // unpushed; unpushed: A alone, approved); otherwise B (already in the range, not approved) is HEAD
                var cycle = (string)r["class"]! is "pushed-parent" or "unpushed-parent";
                repo.Git["rev-parse HEAD"] = cycle ? A : B;
                repo.Git["rev-list --reverse @{upstream}..HEAD"] = (string)r["class"]! == "pushed-parent" ? "" : cycle ? A : B;
                repo.Git[$"rev-list --no-walk --parents {A}"] = $"{A} {C}";
            }
            var got = R5(command, repo) is not null;
            if (got != (bool)r["refuse"]!) off.Add($"#{r["n"]} {r["at"]} {r["class"]}: {(got ? "refused" : "allowed")}");
        }
        Assert.True(off.Count == 0, string.Join("\n", off));
        Assert.Equal((14, 9), (rows.Count(r => (bool)r["refuse"]!), rows.Count(r => !(bool)r["refuse"]!)));
        Assert.Equal(23, rows.Count(r => (string?)r["judged"] == "right"));
    }

    [Fact]
    public void ThroughTheHook_R5_AndSinceRow10824R3AndR4_FireInEveryModule()
    {
        Program.CommitProofWorld.Value = new FakeRepo().World;
        try
        {
            foreach (var module in new[] { "Operations", "StandardDetails", "Framework" })
            {
                var (output, logged) = Enforce(Quoted + " 2>&1 | tail -30", true, module, "--only", "commit-proof");
                using var j = JsonDocument.Parse(output);
                Assert.StartsWith("COMMIT PROOF GUARD (row 2033): R5 ONE REVIEW PER RANGE",
                    j.RootElement.GetProperty("hookSpecificOutput").GetProperty("permissionDecisionReason").GetString());
                Assert.Equal(1, logged);
            }
            foreach (var module in new[] { "Operations", "StandardDetails", "KOR.Drafter", "Framework" })
            {
                Assert.Contains(": R3 NO STEP AFTER A FAILURE", Enforce("dotnet test X; git commit -m x -- y", true, module, "--only", "commit-proof").Output);
                Assert.Contains(": R4 REVIEW YOUR OWN SHA", Enforce("python -I tools/kor_review.py review HEAD~1", true, module, "--only", "commit-proof").Output);   // {T}/a: a main checkout
            }
            // the whole hook, not only --only: R5 denies there too
            Assert.Contains("R5 ONE REVIEW PER RANGE", Enforce(Quoted, true, "Operations").Output);
            // the override is allowed and logged as its own row
            var (allowed, rows) = Enforce($"{CommitProofGuard.OverrideVar}=\"a new piece the lead asked for after the push\" {Quoted}", true, "Operations", "--only", "commit-proof");
            Assert.Equal(("", 1), (allowed, rows));
        }
        finally { Program.CommitProofWorld.Value = null; }
        // a git or board failure allows (logged in the hook error log)
        Program.CommitProofWorld.Value = new CommitProofGuard.ReviewWorld((_, _) => null, _ => throw new InvalidOperationException("no board"), () => At);
        try { Assert.Equal(("", 0), Enforce(Quoted, true, "Operations", "--only", "commit-proof")); }
        finally { Program.CommitProofWorld.Value = null; }
        Assert.Contains("R5: git", File.ReadAllText($"{_t}/hook.log"));
    }

    /// <summary>Real git and the real board read (rolled back): A committed on main and approved a minute ago. The hook runs BEFORE
    /// the command, so `git commit ... &amp;&amp; review` is judged while B does not exist yet (review 6176): with A unpushed, then pushed;
    /// then B committed and reviewed on its own; then allowed once develop holds A.</summary>
    [Fact]
    public void R5_OnRealGitAndTheBoard_RefusesOnItsOwnLine_BeforeTheCommitExists_AllowsOnceDevelopHoldsTheParent()
    {
        var root = $"{_t}/r5-{Guid.NewGuid().ToString("N")[..12]}";
        var remote = $"{_t}/remote-{Guid.NewGuid().ToString("N")[..8]}.git";
        Directory.CreateDirectory(root);
        string Git(params string[] args)
        {
            var r = Kor.Operations.Framework.Capture.Git.Exec(root, TimeSpan.FromSeconds(20), args);
            Assert.True(r.Ok, $"git {string.Join(' ', args)}: {r.Stderr}");
            return r.Stdout!.Trim();
        }
        Git("init", "-q", "-b", "main");
        Git("-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "--allow-empty", "-m", "A");
        var a = Git("rev-parse", "HEAD");
        using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        using (var c = board.Command($"INSERT oversight.Review (Repo, Sha, ReviewerSession, Verdict, Summary, RecordedBy, RecordedAtUtc) "
                                     + $"VALUES (N'{Path.GetFileName(root)}', '{a}', N'zz-test-r5', N'approve', N'test', N'zz-test', DATEADD(minute, -1, SYSDATETIMEOFFSET()))"))
            c.ExecuteNonQuery();
        var world = CommitProofGuard.ReviewWorld.Live(s => BoardTimeGuard.ReadRows(board, s));
        string? Judge(string command) => CommitProofGuard.ReviewOnce("Bash", command, root, world)!.Refusal?.Rule;
        var chained = "git add -A && git commit -q -m \"B\" && " + Quoted + " 2>&1 | tail -8";
        Assert.Equal(CommitProofGuard.OnceRule, Judge(chained));                            // A unpushed and approved: the range holds no pending commit yet
        Assert.Null(Judge("git commit -q -m \"B\" -- x && " + Quoted + " --shas " + a[..10]));   // --shas names only A, approved: nothing to review
        Git("init", "-q", "--bare", remote);
        Git("remote", "add", "origin", remote);
        Git("push", "-q", "-u", "origin", "main");
        Assert.Equal(CommitProofGuard.OnceRule, Judge(chained));                            // A pushed: the range is empty until B is made
        Assert.Null(Judge(Quoted));                                                         // nothing unpushed, no commit coming
        Git("-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "--allow-empty", "-m", "B");
        Assert.Equal(CommitProofGuard.OnceRule, Judge(Quoted));                             // B made, reviewed on its own
        Git("branch", "develop", a);
        Assert.Null(Judge(Quoted));                                                         // A is develop's: B is a branch's first commit
        Assert.Null(Judge(chained));
    }

    [Fact]
    public void R5_TheOverride_QuotedInACommitMessage_LiftsNothing()
    {
        var command = $"git commit -q -m \"{CommitProofGuard.OverrideVar}=\\\"a new piece the lead asked for after the push\\\"\" && {Quoted}";
        var once = Once(command, new FakeRepo())!;
        Assert.Null(once.Override);
        Assert.Equal(CommitProofGuard.OnceRule, once.Refusal?.Rule);
    }

    // ---- fix round 2 (row 10474, 21 Dec 21:52 brief) ------------------------------------------------------------------------

    /// <summary>Item 1: the upstream is this line only when it is the branch's own copy on the remote. A worker branch made with
    /// `git worktree add -b X origin/develop` tracks origin/develop: develop's tip, approved 5 min ago, is another line.</summary>
    [Fact]
    public void R5_UpstreamIsThisLine_OnlyWhenItIsTheBranchsOwnRemoteCopy()
    {
        FakeRepo Branch(string own, string upstream)
        {
            var repo = new FakeRepo();
            repo.Rows[0] = (A, "approve", At.AddMinutes(-5));
            repo.Git["symbolic-ref -q HEAD"] = "refs/heads/" + own;
            repo.Git["rev-parse --symbolic-full-name @{upstream}"] = upstream;
            repo.Git[$"for-each-ref --contains {A} --format=%(refname) refs/heads refs/remotes"] = $"refs/heads/{own}\n{upstream}";
            return repo;
        }
        Assert.Null(R5(Quoted, Branch("row-x", "refs/remotes/origin/develop")));                       // the round-1 false refusal
        Assert.Null(R5("git commit -q -m x && " + Quoted, Branch("row-x", "refs/remotes/origin/develop")));
        Assert.Equal("R5", R5(Quoted, Branch("row-x", "refs/remotes/origin/row-x")));                  // its own copy: still this line
        Assert.Equal("R5", R5(Quoted, Branch("sd/row-x", "refs/remotes/origin/sd/row-x")));            // a name with a slash
        Assert.Null(R5(Quoted, Branch("row-x", "refs/remotes/origin/sd/row-x")));                      // a same-suffix other branch
        Assert.Null(R5(Quoted, Branch("row-x", "refs/heads/develop")));                                // a local branch as upstream
    }

    /// <summary>Item 1's KNOWN MISS (named in the header): develop tracking origin/develop - another worker's approved tip, pulled
    /// within N minutes, is this line's, so the first review after it is refused.</summary>
    [Fact]
    public void R5_KnownMiss_DevelopTrackingOriginDevelop_TakesAnotherWorkersTipAsItsOwnLine()
    {
        var repo = new FakeRepo();
        repo.Rows[0] = (A, "approve", At.AddMinutes(-5));
        repo.Git["symbolic-ref -q HEAD"] = "refs/heads/develop";
        repo.Git["rev-parse --symbolic-full-name @{upstream}"] = "refs/remotes/origin/develop";
        repo.Git[$"for-each-ref --contains {A} --format=%(refname) refs/heads refs/remotes"] = "refs/heads/develop\nrefs/remotes/origin/develop";
        Assert.Equal("R5", R5(Quoted, repo));
    }

    /// <summary>Item 1 on real git: the exact case (worktree add -b X origin/develop, develop's tip approved 5 min ago) is allowed; once
    /// X's own commit is pushed to origin/X and approved, the next commit's review is refused.</summary>
    [Fact]
    public void R5_OnRealGit_AWorktreeBranchOffOriginDevelop_IsAllowed_ItsOwnPushedLineIsNot()
    {
        var root = $"{_t}/r5wt-{Guid.NewGuid().ToString("N")[..12]}";
        var wt = $"{_t}/wt-{Guid.NewGuid().ToString("N")[..8]}";
        var remote = $"{_t}/remote-{Guid.NewGuid().ToString("N")[..8]}.git";
        Directory.CreateDirectory(root);
        string Git(string at, params string[] args)
        {
            var r = Kor.Operations.Framework.Capture.Git.Exec(at, TimeSpan.FromSeconds(20), args);
            Assert.True(r.Ok, $"git {string.Join(' ', args)}: {r.Stderr}");
            return r.Stdout!.Trim();
        }
        Git(root, "init", "-q", "-b", "tmp");
        Git(root, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "--allow-empty", "-m", "A");
        var a = Git(root, "rev-parse", "HEAD");
        Git(root, "init", "-q", "--bare", remote);
        Git(root, "remote", "add", "origin", remote);
        Git(root, "push", "-q", "origin", "tmp:develop");
        Git(root, "fetch", "-q", "origin");
        Git(root, "worktree", "add", "-q", "-b", "row-x", wt, "origin/develop");
        Git(root, "checkout", "-q", "--detach");
        Git(root, "branch", "-q", "-D", "tmp");                                                       // no local branch holds A but row-x
        Assert.Equal("refs/remotes/origin/develop", Git(wt, "rev-parse", "--symbolic-full-name", "@{upstream}"));
        using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        void Approve(string sha, int minutesAgo)
        {
            using var c = board.Command($"INSERT oversight.Review (Repo, Sha, ReviewerSession, Verdict, Summary, RecordedBy, RecordedAtUtc) "
                                        + $"VALUES (N'{Path.GetFileName(root)}', '{sha}', N'zz-test-r5', N'approve', N'test', N'zz-test', DATEADD(minute, -{minutesAgo}, SYSDATETIMEOFFSET()))");
            c.ExecuteNonQuery();
        }
        Approve(a, 5);
        var world = CommitProofGuard.ReviewWorld.Live(s => BoardTimeGuard.ReadRows(board, s));
        string? Judge(string command) => CommitProofGuard.ReviewOnce("Bash", command, wt, world)!.Refusal?.Rule;
        var chained = "git add -A && git commit -q -m \"B\" && " + Quoted + " 2>&1 | tail -8";
        Assert.Null(Judge(chained));                                                                  // the first review on row-x
        Git(wt, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "--allow-empty", "-m", "B");
        Assert.Null(Judge(Quoted));
        Git(wt, "push", "-q", "-u", "origin", "row-x");
        Approve(Git(wt, "rev-parse", "HEAD"), 2);
        Assert.Equal("refs/remotes/origin/row-x", Git(wt, "rev-parse", "--symbolic-full-name", "@{upstream}"));
        Assert.Equal(CommitProofGuard.OnceRule, Judge(chained));                                      // B on row-x's own copy: this line
    }

    /// <summary>Item 2: `git -C &lt;dir&gt; commit` earlier in the command commits in &lt;dir&gt;. A pushed state: nothing unpushed, HEAD = A
    /// approved 10 min ago, so only the coming commit can be judged.</summary>
    [Fact]
    public void R5_GitDashCCommit_IsFollowedToItsRepo_AndAnotherRepoChangesNothing()
    {
        FakeRepo Pushed()
        {
            var repo = new FakeRepo();
            repo.Git["rev-list --reverse @{upstream}..HEAD"] = "";
            repo.Git["rev-parse HEAD"] = A;
            return repo;
        }
        Assert.Equal("R5", R5($"git -C \"{{T}}/b\" commit -q -m x && {Quoted} --repo-root \"{{T}}/b\"", Pushed()));   // the same repo
        Assert.Equal("R5", R5($"cd \"{{T}}/b\" && git -C . commit -q -m x && {Quoted}", Pushed()));
        Assert.Null(R5($"git -C \"{{T}}/b\" commit -q -m x && {Quoted}", Pushed()));                 // a commit in b, the review in a
        Assert.Null(R5($"git -C \"{{T}}/a\" commit -q -m x && {Quoted} --repo-root \"{{T}}/b\"", Pushed()));
    }

    /// <summary>Item 3: a `git commit --amend` as the command's first commit replaces HEAD, so the coming commit's parent is HEAD~1;
    /// after a plain commit an amend amends the command's own commit, and the parent stays HEAD.</summary>
    [Fact]
    public void R5_AnAmend_IsJudgedAgainstTheAmendedCommitsParent()
    {
        FakeRepo Amending(int parentMinutesAgo)
        {
            // HEAD = B approved 3 min ago; its parent A (HEAD~1) approved parentMinutesAgo
            var repo = new FakeRepo();
            repo.Rows[0] = (A, "approve", At.AddMinutes(-parentMinutesAgo));
            repo.Rows.Add((B, "approve", At.AddMinutes(-3)));
            repo.Git["rev-parse --verify --quiet HEAD~1"] = A;
            repo.Git[$"for-each-ref --contains {B} --format=%(refname) refs/heads refs/remotes"] = "refs/heads/sd-x";
            return repo;
        }
        Assert.Null(R5("git commit --amend --no-edit && " + Quoted, Amending(90)));                    // HEAD~1's approve is old
        Assert.Equal("R5", R5("git commit --amend --no-edit && " + Quoted, Amending(10)));             // HEAD~1 approved 10 min ago
        Assert.Equal("R5", R5("git commit -q -m x && git commit --amend --no-edit && " + Quoted, Amending(90)));   // parent HEAD = B
        var root = Amending(90);
        root.Git["rev-parse --verify --quiet HEAD~1"] = null;                                          // a root commit amended
        Assert.Null(R5("git commit --amend --no-edit && " + Quoted, root));
    }

    /// <summary>Item 4: the override is returned (and logged) only when R5 would have refused; with git or the board failing the
    /// command is allowed and the failure logged, never an override row.</summary>
    [Fact]
    public void R5_TheOverride_IsLoggedOnlyWhenR5WouldHaveRefused()
    {
        const string why = "a new piece the lead asked for after the push";
        var old = new FakeRepo();
        old.Rows[0] = (A, "approve", At.AddMinutes(-CommitProofGuard.OnceMinutes - 1));
        var once = Once($"{CommitProofGuard.OverrideVar}=\"{why}\" {Quoted}", old)!;
        Assert.Equal((null, null), (once.Refusal, once.Override));
        Assert.Equal(why, Once($"{CommitProofGuard.OverrideVar}=\"{why}\" {Quoted}", new FakeRepo())!.Override);
        Program.CommitProofWorld.Value = old.World;
        try { Assert.Equal(("", 0), Enforce($"{CommitProofGuard.OverrideVar}=\"{why}\" {Quoted}", true, "Operations", "--only", "commit-proof")); }
        finally { Program.CommitProofWorld.Value = null; }
        Program.CommitProofWorld.Value = new CommitProofGuard.ReviewWorld((_, _) => null, _ => throw new InvalidOperationException("no board"), () => At);
        try { Assert.Equal(("", 0), Enforce($"{CommitProofGuard.OverrideVar}=\"{why}\" {Quoted}", true, "Operations", "--only", "commit-proof")); }
        finally { Program.CommitProofWorld.Value = null; }
        Assert.Contains("R5: git", File.ReadAllText($"{_t}/hook.log"));
    }

    [Fact]
    public void ThroughTheHook_ItDeniesAndLogsOnce_InEveryModule()
    {
        const string bad = "dotnet test X; git commit -m x -- y";
        string[] only = { "--only", "commit-proof" };
        foreach (var extra in new[] { only, Array.Empty<string>() })
        {
            var (output, logged) = Enforce(bad, true, "Framework", extra);
            using var j = JsonDocument.Parse(output);
            var said = j.RootElement.GetProperty("hookSpecificOutput");
            Assert.Equal("deny", said.GetProperty("permissionDecision").GetString());
            Assert.StartsWith("COMMIT PROOF GUARD (row 2033): R3", said.GetProperty("permissionDecisionReason").GetString());
            Assert.Equal(1, logged);
        }
        Assert.Equal(("", 0), Enforce("dotnet test X && git commit -m x -- y", true, "Framework", only));
        Assert.Equal(1, Enforce(bad, true, "Operations", only).Logged);   // every module since row 10824
        Assert.Equal(("", 0), Enforce("echo 'unclosed; dotnet test X; git commit", true, "Framework", only));   // a fault allows
        Assert.Equal(0, Enforce(bad, true, "Framework", "--only", "commit-proof", "--no-log").Logged);
        var (stands, none) = Enforce(bad, false, "Framework", only);
        Assert.Contains("deny", stands);
        Assert.Equal(0, none);
    }
}
