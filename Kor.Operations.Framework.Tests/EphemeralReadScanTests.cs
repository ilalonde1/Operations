using Kor.Operations.Framework.Proof;
using Xunit;

namespace Kor.Operations.Framework.Tests;

public sealed class EphemeralReadScanTests
{
    [Theory]
    [InlineData(@"$env:TEMP\claude\5102428d3890278f\2f566642-1e4d-4808-be83-8d9f24e86ab7\scratchpad\x", 1)]
    [InlineData(@"/claude/5102428D3890278F/2F566642-1E4D-4808-BE83-8D9F24E86AB7/SCRATCHPAD/x", 1)]
    [InlineData("""Path.Combine(Path.GetTempPath(), "scratchpad", "state.json")""", 1)]
    [InlineData("os.path.join(os.environ['TEMP'], 'claude', '5102428d3890278f',\n    'scratchpad', 'started.txt')", 1)]
    [InlineData("""os.path.join(home, "claude-asked", session)""", 2)]
    [InlineData("""read("CLAUDE-ASKED")""", 2)]
    [InlineData("""read("~/.claude/projects/x.jsonl")""", 3)]
    [InlineData(@"read('~\.claude\projects\x.jsonl')", 3)]
    [InlineData("""Path.Combine(home, ".claude", "projects")""", 3)]
    [InlineData("Path.Combine(home,\n    \".claude\",\n    \"projects\")", 3)]
    [InlineData("""Path.home() / ".claude" / "projects" """, 3)]
    [InlineData("""home + ".claude" + "/" + "projects" """, 3)]
    [InlineData("""Join-Path $HOME ".claude/projects" """, 3)]
    [InlineData("""File.ReadAllText(payload["transcript_path"])""", 3)]
    [InlineData("""# read ~/.claude/projects/session.jsonl""", 3)]
    public void DetectorFindsLiteralFormsIncludingComments(string source, int rule) =>
        Assert.Contains(EphemeralReadScan.FindHits("fixture", "source.cs", source), h => h.Rule == rule);

    [Theory]
    [InlineData("""Path.Combine(Path.GetTempPath(), "own-scratch.tmp")""")]
    [InlineData("tempfile.mkstemp()")]
    [InlineData(@"$cache = '$env:TEMP\kor-drawings'")]
    [InlineData("""Path.Combine(home, ".claude", "settings.json")""")]
    [InlineData("scratchpad is only a word")]
    public void OrdinaryScratchAndUnrelatedSettingsAreNotStateHits(string source) =>
        Assert.Empty(EphemeralReadScan.FindHits("fixture", "source.cs", source));

    [Fact]
    public void CountsOncePerLineAndRuleAndClipsTheText()
    {
        var hits = EphemeralReadScan.FindHits("repo", "a.py", "\n# claude-asked claude-asked " + new string('x', 400) + "\ntranscript_path\n");
        Assert.Equal(new[] { (2, 2), (3, 3) }, hits.Select(h => (h.Line, h.Rule)));
        Assert.All(hits, h => Assert.True(h.Text.Length <= 240));
    }

    [Fact]
    public void MultilinePathDetectionDoesNotSwallowAnotherReaderOnTheNextLine()
    {
        const string source = "    first = os.path.join(os.environ['TEMP'],\n        'scratchpad', 'first')\n"
            + "    second = os.path.join(os.environ['TEMP'], 'scratchpad', 'second')\n";
        var hits = EphemeralReadScan.FindHits("repo", "a.py", source);
        Assert.Equal(new[] { (1, 1), (3, 1) }, hits.Select(h => (h.Line, h.Rule)));
    }

    [Theory]
    [InlineData("Thing.Tests/A.cs")]
    [InlineData("nested/WidgetTests/A.cs")]
    [InlineData("tests/a.psm1")]
    [InlineData("nested/test/a.py")]
    [InlineData("test_root.py")]
    [InlineData("tools/unit_test.py")]
    [InlineData("tools/ThingTests.cs")]
    [InlineData("tools/Thing.Tests.ps1")]
    [InlineData("docs/run.ps1")]
    [InlineData("nested/docs/run.ps1")]
    [InlineData("work/a.cs")]
    [InlineData(".claude/worktrees/a.cs")]
    [InlineData("x/obj/a.cs")]
    [InlineData("x/bin/a.py")]
    public void ExcludesExactlyTheRequestedTestAndNonSourcePaths(string path) => Assert.False(EphemeralReadScan.IsScannedPath(path));

    [Theory]
    [InlineData("src/a.cs")]
    [InlineData("tools/guard.psm1")]
    [InlineData("lanes/run.ps1")]
    [InlineData("src/Testable/a.py")]
    public void IncludesProductionSource(string path) => Assert.True(EphemeralReadScan.IsScannedPath(path));

    [Fact]
    public void AnExtraHitInAnAllowlistedFileIsNotHiddenAndADeletedHitIsStale()
    {
        var entry = new EphemeralReadScan.Allow("repo", "a.cs", 2, 1, "owed", "A fixture decision reads local prompts", "row 2092 job 1");
        var hit = new EphemeralReadScan.Hit("repo", "a.cs", 10, 2, "claude-asked");
        var repo = new EphemeralReadScan.Repo("repo", ".", "pinned");
        var result = new EphemeralReadScan.Result(repo, new string('a', 40), 1, 1, new[] { hit });
        Assert.Empty(EphemeralReadScan.Unallowlisted(result, new[] { entry }));
        Assert.Equal(2, EphemeralReadScan.Unallowlisted(result with { Hits = new[] { hit, hit with { Line = 11 } } }, new[] { entry }).Count);
        Assert.Contains("remove it from the list", Assert.Single(EphemeralReadScan.StaleAllowances(result with { Hits = Array.Empty<EphemeralReadScan.Hit>() }, new[] { entry })));
    }
}
