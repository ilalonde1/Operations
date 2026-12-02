using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Proof;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// FORBIDDEN in tracked source (C#, Python, PowerShell; not docs/, not tests, not work/, not .claude/worktrees, not obj/bin):
/// 1. a path into a Claude session scratchpad: \claude\&lt;16 hex&gt;\&lt;uuid&gt;\scratchpad (either slash, any case) or the text
///    scratchpad joined into a path with TEMP/GetTempPath;
/// 2. Ian's prompt record: claude-asked;
/// 3. Claude transcripts: .claude/projects / .claude\projects / ".claude", "projects" (any form that builds that
///    folder), and reading a file named by a hook's transcript_path.
/// NOT covered: ordinary temp files a process writes and reads back itself (GetTempPath, tempfile.mkstemp,
/// %TEMP%\kor-drawings caches, staging folders) - they are scratch, not state; a path built from pieces the regex cannot
/// see (e.g. read from config); a run path that reads state from any OTHER ephemeral place (a Desktop file, a share
/// scratch folder). Same-class miss: a Desktop approval file authorizing a publish.
/// Compares lexical hits (including comments and hook-key references, not data-flow-proven reads) against exact
/// per-file/per-rule counts at each resolved main-line SHA, never the sibling working tree. Three context lines
/// cover ordinary multiline joins, not arbitrarily separated pieces. This does not prove the run path is safe.
/// TEST EXCLUSION: any path segment ending .Tests or Tests (a test project), a tests/ or test/ folder,
/// files named test_*.py, *_test.py, *Tests.cs, *.Tests.ps1; plus docs/, work/, .claude/, obj/, bin/.
/// </summary>
public sealed class EphemeralReadGuardTests(ITestOutputHelper output)
{
    internal static string Root => Git.TopLevelFast(AppContext.BaseDirectory) ?? throw new InvalidOperationException("Operations checkout not found");
    private static readonly Lazy<IReadOnlyList<EphemeralReadScan.Repo>> Repos = new(() => EphemeralReadScan.DefaultRepos(Root));
    private static readonly Lazy<Dictionary<string, EphemeralReadScan.Result>> Scans = new(() => Repos.Value
        .Where(r => r.Name == "Operations" || Directory.Exists(r.Directory)).ToDictionary(r => r.Name, EphemeralReadScan.Scan));

    [Fact]
    public void NoRunPathReadsAScratchpadApprovalsFileOrTranscript() => Check("Operations");

    [SiblingRepoFact("Framework")]
    public void Framework_NoRunPathReadsAScratchpadApprovalsFileOrTranscript() => Check("Framework");

    [SiblingRepoFact("KOR.Drafter")]
    public void Drafter_NoRunPathReadsAScratchpadApprovalsFileOrTranscript() => Check("KOR.Drafter");

    private void Check(string name)
    {
        var result = Scans.Value[name];
        output.WriteLine(result.Summary);
        output.WriteLine(string.Join("\n", result.Hits.Select(h => h.ToString())));
        if (name == "Operations") Assert.True(result.ScannedFiles > 300, result.Summary);
        Assert.Empty(EphemeralReadScan.Unallowlisted(result).Select(h => h.ToString()));
    }

    [Fact]
    public void EveryAllowlistedFileStillHasItsHit()
    {
        foreach (var result in Scans.Value.Values)
        {
            output.WriteLine(result.Summary);
            Assert.Empty(EphemeralReadScan.StaleAllowances(result));
        }
    }

    [Fact]
    public void AllowancesHaveReasonsOwnersKindsAndUniqueKeys()
    {
        Assert.All(EphemeralReadScan.Allowlist, a =>
        {
            Assert.True(a.Count > 0);
            Assert.InRange(a.Rule, 1, 3);
            Assert.True(a.Reason.Length >= 20, a.Path);
            Assert.Contains(a.Kind, new[] { "support", "owed" });
            if (a.Kind == "owed") Assert.Contains("2092", a.Owner);
        });
        Assert.Equal(EphemeralReadScan.Allowlist.Count,
            EphemeralReadScan.Allowlist.Select(a => (a.Repo, a.Path, a.Rule)).Distinct().Count());
    }
}

public sealed class SiblingRepoFactAttribute : FactAttribute
{
    public SiblingRepoFactAttribute(string repo)
    {
        var folder = Path.Combine(Directory.GetParent(EphemeralReadGuardTests.Root)!.FullName, repo);
        if (!Directory.Exists(folder)) Skip = $"Sibling repo not present: {folder}; no scan was performed.";
    }
}
