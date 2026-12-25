using System.Text.Json.Nodes;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Row 9645: <see cref="BashGuard.WaitLoop"/> through <see cref="BashGuard.Decide"/>.
/// COVERS: the 3 Dec incident verbatim from its transcript and the row's own wording of it; a backgrounded loop (`&amp;`, nohup
/// bash -c, a ( ) group); a near miss (the condition compares one variable, the body moves another); real bounded loops from
/// the transcripts since 18 Dec (three counters, a timeout N bash -c, a $SECONDS break) in Fixtures/bash-guard/wait-loops.jsonl;
/// a for loop with sleep, a while-read loop, a loop with no sleep, mentions (echo, git commit -m, a heredoc body), the
/// PowerShell tool.
/// DOES NOT: run the hook end to end (the replay does); cover the PowerShell loop form (the rule does not look at it).
/// SAME-CLASS FAULT IT WOULD MISS: a loop bounded by a limit so large it is no bound (`[ $n -ge 9999999 ]`) - it passes.
/// </summary>
public sealed class BashGuardWaitLoopTests
{
    private static BashGuard.Refusal? D(string cmd, string tool = "Bash") => BashGuard.Decide(tool, cmd, new BashGuard.Context(null, "s1", null));

    public static IEnumerable<object[]> Fixture() =>
        File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "bash-guard", "wait-loops.jsonl"))
            .Where(l => l.TrimStart().StartsWith('{'))
            .Select(l => JsonNode.Parse(l)!.AsObject())
            .Select(j => new object[] { j["expect"]!.ToString(), j["source"]!.ToString(), j["command"]!.ToString() });

    [Theory]
    [MemberData(nameof(Fixture))]
    public void RealTranscriptCommands(string expect, string source, string command)
    {
        var r = D(command);
        if (expect == "refuse")
        {
            Assert.NotNull(r);
            Assert.Equal(BashGuard.RuleOf(BashGuard.WaitReason), r!.Rule);
        }
        else Assert.True(r is null, $"{source}: refused by '{r?.Rule}'");
    }

    [Fact]
    public void TheFixtureHoldsTheIncidentAndThreeRealBoundedLoops()
    {
        var rows = Fixture().ToList();
        Assert.Contains(rows, r => (string)r[0] == "refuse" && ((string)r[2]).Contains("STATE-302N-V2.txt", StringComparison.Ordinal));
        Assert.True(rows.Count(r => (string)r[0] == "allow") >= 3);
    }

    [Theory]
    // the row's own wording of the 3 Dec command
    [InlineData("until grep -qi 'DONE REPORT|v2.1 saved|lock freed after full|freed.*full|STOPPED' STATE-302N-V2.txt; do sleep 30; done")]
    // backgrounded, nohup, a sub-shell group
    [InlineData("until grep -q DONE out.txt; do sleep 30; done &")]
    [InlineData("nohup bash -c 'until grep -q DONE out.txt; do sleep 30; done; echo ok > flag' > /dev/null 2>&1 &")]
    [InlineData("( while ! [ -f done.flag ]; do sleep 5; done; notify ) &")]
    [InlineData("while true; do\n  grep -q DONE out.txt && break\n  sleep 30\ndone")]
    [InlineData("until mkdir \"$L\" 2>/dev/null; do sleep 8; done; trap 'rmdir \"$L\"' EXIT; echo held")]
    // near miss: a bound that names another variable
    [InlineData("n=0; until grep -q DONE out.txt || [ $t -ge 30 ]; do sleep 10; n=$((n+1)); done")]
    // near miss: a counter compared but never moved
    [InlineData("n=0; until grep -q DONE out.txt || [ $n -ge 30 ]; do sleep 10; done")]
    // a timeout on the condition's grep is not a bound on the loop
    [InlineData("until timeout 5 grep -q DONE out.txt; do sleep 10; done")]
    public void UnboundedWaitLoopsAreRefused(string command)
    {
        var r = D(command);
        Assert.NotNull(r);
        Assert.Equal(BashGuard.RuleOf(BashGuard.WaitReason), r!.Rule);
        Assert.Contains("timeout 1800 bash -c", r.Reason, StringComparison.Ordinal);
        Assert.Contains("run_in_background", r.Reason, StringComparison.Ordinal);
        Assert.Contains("9645", r.Reason, StringComparison.Ordinal);
    }

    [Theory]
    // for loops are bounded by their list
    [InlineData("for i in $(seq 1 60); do grep -q DONE out.txt && break; sleep 30; done")]
    [InlineData("for ((i=0; i<60; i++)); do grep -q DONE out.txt && break; sleep 30; done")]
    // the bounded forms the refusal names
    [InlineData("timeout 1800 bash -c 'until grep -q DONE f; do sleep 30; done'")]
    [InlineData("n=0; until grep -q DONE f || [ $n -ge 60 ]; do sleep 30; n=$((n+1)); done")]
    [InlineData("SECONDS=0; until grep -q DONE f; do sleep 30; [ $SECONDS -gt 1800 ] && break; done")]
    // dry run #121 (judged wrong on the first cut): the counter moved and compared in one $((++k))
    [InlineData("until [ -s out.txt ]; do sleep 2; [ $((++k)) -gt 45 ] && break; done; date +%T")]
    [InlineData("i=0; while (( i < 60 )); do grep -q DONE f && break; sleep 30; ((i++)); done")]
    [InlineData("end=$(( $(date +%s) + 600 )); while [ $(date +%s) -lt $end ]; do sleep 60; done")]
    // an input loop, a loop with no sleep, a loop that is data
    [InlineData("git log --format=%H | while read h; do git show --stat $h; sleep 1; done")]
    [InlineData("while grep -q x f; do sed -i 1d f; done")]
    [InlineData("echo \"until grep -q DONE f; do sleep 30; done\"")]
    [InlineData("git commit -m \"refuse: until grep -q DONE f; do sleep 30; done\"")]
    [InlineData("cat > w.sh <<'EOF'\nuntil grep -q DONE f; do sleep 30; done\nEOF\necho written")]
    [InlineData("grep -rn 'until .*sleep' docs/")]
    public void BoundedOrNonWaitLoopsAreAllowed(string command)
    {
        var r = D(command);
        Assert.True(r is null, $"refused by '{r?.Rule}': {r?.Matched}");
    }

    [Fact]
    public void ThePowerShellToolIsNotLookedAt() =>
        Assert.Null(D("until grep -q DONE f; do sleep 30; done", "PowerShell"));
}
