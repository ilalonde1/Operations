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
/// narrowing both ways, on two folders holding a .git; the kor enforce wiring, its row, --no-log and the Framework-only scope.
/// DOES NOT COVER: the installed kor.exe under the real settings; a command whose folder is built at run time in both steps.
/// Same-class fault it would miss: a new failing step (say `cargo test`) that STEP_FAILS never listed.
/// </summary>
[Collection(LiveDb.Name)]
public sealed class CommitProofGuardTests : IDisposable
{
    private const string Session = "zz-test-commit-proof";
    private readonly string _t = Directory.CreateTempSubdirectory("commitproof-").FullName.Replace('\\', '/');

    public CommitProofGuardTests()
    {
        foreach (var d in new[] { "a/.git", "a/tools", "b/.git" }) Directory.CreateDirectory($"{_t}/{d}");
    }

    public void Dispose() => Directory.Delete(_t, true);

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

    [Fact]
    public void ThroughTheHook_ItDeniesAndLogsOnce_InFrameworkOnly()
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
        Assert.Equal(("", 0), Enforce(bad, true, "Operations", only));
        Assert.Equal(("", 0), Enforce("echo 'unclosed; dotnet test X; git commit", true, "Framework", only));   // a fault allows
        Assert.Equal(0, Enforce(bad, true, "Framework", "--only", "commit-proof", "--no-log").Logged);
        var (stands, none) = Enforce(bad, false, "Framework", only);
        Assert.Contains("deny", stands);
        Assert.Equal(0, none);
    }
}
