using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Records;

namespace Kor.Operations.Framework.Proof;

/// <summary>
/// Explicit recording and reviewed-baseline comparison. The caller encloses all store operations in one BrainDb
/// transaction. Covers file integrity, review state, completeness and ancestry; does not prove test assertions or
/// independently authenticate a supplied session ID. Same-class miss: a caller labels a filtered TRX as a full run.
/// </summary>
public sealed class TestBaselineService(ITestBaselineStore store, Func<DateTimeOffset>? clock = null)
{
    private DateTimeOffset Now() => (clock ?? (() => DateTimeOffset.UtcNow))();

    public static string RequireStore(string? root)
    {
        const string prefix = @"\\KOR-FS01\";
        if (string.IsNullOrWhiteSpace(root) || !root.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || root.Length <= prefix.Length || root.Contains("..", StringComparison.Ordinal)
            || root[prefix.Length..].Split('\\').Any(p => p.Length > 0 && p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            || string.IsNullOrWhiteSpace(root[prefix.Length..].Split('\\')[0]))
            throw new ArgumentException(@"KOR_TEST_STORE must name a share under \\KOR-FS01\");
        return root.TrimEnd('\\');
    }

    private static string Text(string value, string name, int max, int min = 1)
    {
        if (string.IsNullOrWhiteSpace(value) || value.TrimEnd().Length < min || value.Length > max)
            throw new ArgumentException($"{name} must contain {min} to {max} characters");
        return value;
    }

    private static string Component(string value, string name, int max)
    {
        Text(value, name, max);
        var stem = value.Split('.')[0];
        if (value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || value.Contains("..", StringComparison.Ordinal)
            || value.EndsWith('.') || value.EndsWith(' ') || value.StartsWith(' ')
            || new[] { "CON", "PRN", "AUX", "NUL" }.Contains(stem, StringComparer.OrdinalIgnoreCase)
            || stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && char.IsDigit(stem[3]))
            throw new ArgumentException($"{name} must be a single safe path component");
        return value;
    }

    private static string Sha(string sha) => BrainStore.Sha(sha) is { } s && s == sha
        ? s : throw new ArgumentException("sha must be exactly 40 lowercase hexadecimal characters");

    /// <summary>A run recorded by hand (kor testrun record): the run, and each test's outcome.</summary>
    public int Record(string path, string repo, string sha, string project, string? filter, string? sequence,
        string? storeRoot, string session, Func<string, string, string>? copy = null) =>
        RecordRun(path, repo, sha, project, filter, sequence, storeRoot, session, copy, perTest: true);

    /// <summary>The copy delegate is a local test seam; production returns the destination after File.Copy without overwrite.</summary>
    /// <param name="perTest">false (a run stored by itself, TestRunIssues.Store) writes the run and its counts, and leaves brain.TestResult
    /// alone: those rows are the LATEST outcome per name, and a filtered run would take a full run's rows from under kor testdiff.
    /// <see cref="CompareCommit"/> reads such a run's names from its stored TRX.</param>
    public int RecordRun(string path, string repo, string sha, string project, string? filter, string? sequence,
        string? storeRoot, string session, Func<string, string, string>? copy, bool perTest, string? provedSha256 = null)
    {
        var root = RequireStore(storeRoot); // before even reading a file or consulting the store
        Component(repo, "repo", 160);
        Component(project, "project", 200);
        Sha(sha);
        Text(session, "session", 128);
        if (filter is not null) Text(filter, "filter", 800);
        var destination = Path.Combine(root, repo, sha, $"{project}-{Now().UtcDateTime:yyyyMMddTHHmmssZ}.trx");
        Text(destination, "trx path", 800);
        // Parse first to refuse malformed input before copying, then parse the verified copy for the actual DB values.
        var source = TestDiff.ReadTrx(path, sequence);
        foreach (var name in source.Outcomes.Keys) Text(name, "test name", 800);
        var sourceHash = Freshness.FileSha256(path);
        if (provedSha256 is not null && sourceHash != provedSha256) throw new InvalidOperationException("the TRX is not the file that was checked: another run wrote it since");
        var copied = (copy ?? Copy)(path, destination);
        var copiedHash = Freshness.FileSha256(copied);
        if (copiedHash != sourceHash || Freshness.FileSha256(path) != sourceHash)
            throw new IOException("testrun record: copied TRX SHA-256 differs from the source; no database rows written");
        var run = perTest ? TestDiff.ReadTrx(copied, sequence) : source;   // the same bytes by their hash; the second read crosses the network
        foreach (var name in run.Outcomes.Keys) Text(name, "test name", 800);
        var gaps = string.Join("\n", run.Aborts.Select(a => "RUN ABORTED: " + a)
            .Concat(run.Unfinished?.Select(n => "UNFINISHED: " + n) ?? Array.Empty<string>()).Concat(run.Gaps));
        // 193 allows 2,000 characters; retain the refusal and say when the detailed list does not fit.
        if (gaps.Length > 2000) gaps = gaps[..1950] + "\n[remaining gap details in the original run]";
        var id = store.InsertRun(new RecordedTestRun
        {
            Repo = repo, Sha = sha, Project = project, Filter = filter, Results = run.Results,
            Passed = run.PassedResults, Failed = run.FailedResults, NotRun = run.NotRunResults,
            Complete = run.Complete, Gaps = gaps.Length == 0 ? null : gaps, TrxPath = destination,
            TrxSha256 = copiedHash, Session = session, RecordedAtUtc = Now()
        });
        if (!perTest) return id;
        var failed = run.Failed.ToHashSet(StringComparer.Ordinal);
        var notRun = run.NotRun.ToHashSet(StringComparer.Ordinal);
        foreach (var (name, outcome) in run.Outcomes)
            store.UpsertResult(new StoredTestResult
            {
                Repo = repo, Sha = sha, Project = project, TestName = name, RunId = id,
                Outcome = failed.Contains(name) ? "Failed" : notRun.Contains(name) ? "NotRun" : outcome == "Passed" ? "Passed" : "Other"
            });
        return id;
    }

    private static string Copy(string source, string destination)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(source, destination, overwrite: false); // a same-second collision refuses, never replaces evidence
        return destination;
    }

    public int Add(string repo, string line, string project, string test, int row, string reason, string session)
    {
        Text(repo, "repo", 160); Text(line, "line", 200); Text(project, "project", 200);
        Text(test, "test", 800); Text(reason, "reason", 800, 20); Text(session, "session", 128);
        if (row <= 0) throw new ArgumentException("row must be a positive board row ID");
        // the table's unique index holds one live row per test under one name; hold it across the line's names too
        if (DrafterLine.Names(repo, line) is { Count: > 1 } && Rows(repo, line, project, false)
                .FirstOrDefault(r => string.Equals(r.TestName, test, StringComparison.Ordinal)) is { } live)
            throw new InvalidOperationException($"baseline {live.Id} already holds this test on the same line");
        return store.AddBaseline(new TestBaselineRow
        {
            Repo = repo, Line = line, Project = project, TestName = test, BoardRowId = row,
            Reason = reason, AddedSession = session
        });
    }

    public void Review(int id, string session)
    {
        Text(session, "session", 128);
        var row = LiveRow(id);
        if (row.AddedSession == session)
            throw new InvalidOperationException("CK_TestBaseline_Fresh: the adding session cannot review its own baseline row");
        if (row.ReviewedSession is not null) throw new InvalidOperationException($"baseline {id} is already reviewed");
        store.ReviewBaseline(id, session);
    }

    private TestBaselineRow LiveRow(int id)
    {
        var row = store.GetBaseline(id) ?? throw new InvalidOperationException($"baseline {id} does not exist");
        if (row.RetiredAtUtc is not null) throw new InvalidOperationException($"baseline {id} is retired");
        return row;
    }

    public void Retire(int id, string by, string because)
    {
        Text(by, "retired by", 200); Text(because, "because", 800, 20);
        LiveRow(id);
        store.RetireBaseline(id, by, because);
    }

    public IReadOnlyList<string> List(string repo, string line) =>
        Rows(Text(repo, "repo", 160), Text(line, "line", 200), null, false)
            .Select(r => $"{r.Id}: {r.Project} / {OneLine(r.TestName)}; row {r.BoardRowId}; "
                + (r.ReviewedSession is null ? "unreviewed (not counted until reviewed)" : "reviewed")
                + $"; {OneLine(r.Reason)}").ToArray();

    /// <summary>The line's rows under every name it has (<see cref="DrafterLine.Names"/>), each given back under the name asked for.</summary>
    private IReadOnlyList<TestBaselineRow> Rows(string repo, string line, string? project, bool reviewedOnly)
    {
        var names = DrafterLine.Names(repo, line);
        if (names.Count == 1) return store.ListBaselines(repo, line, project, reviewedOnly);
        return names.SelectMany(n => store.ListBaselines(repo, n, project, reviewedOnly)).Select(r => r with { Line = line }).OrderBy(r => r.Id).ToArray();
    }

    public TestDiff.Result CompareFile(string repo, string line, string path, string? project, string? sequence)
    {
        var run = TestDiff.ReadTrx(path, sequence);
        project ??= run.Project ?? throw new ArgumentException("testdiff --line needs --project when the TRX does not identify exactly one test assembly");
        return Compare(repo, line, project, run);
    }

    public TestDiff.Result CompareCommit(string repo, string line, string sha, string project)
    {
        Text(repo, "repo", 160); Text(project, "project", 200); Sha(sha);
        var recorded = store.LatestFullRun(repo, sha, project)
            ?? throw new InvalidOperationException("testdiff --line: no unfiltered TestRun for this repo, sha and project");
        var results = store.ReadResults(repo, sha, project);
        var unread = false;
        if (recorded.Results > 0 && results.All(r => r.RunId != recorded.Id))
        {
            // stored by itself, or every row taken by a later run: its own TRX holds its names and outcomes
            try
            {
                if (Freshness.FileSha256(recorded.TrxPath) != recorded.TrxSha256) throw new InvalidOperationException($"testdiff --line: the stored TRX of TestRun {recorded.Id} is not the one recorded");
                return Compare(repo, line, project, TestDiff.ReadTrx(recorded.TrxPath));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { unread = true; }   // INCOMPLETE below, never green
        }
        // TestResult is latest-by-name, not historical. A filtered rerun can displace the full run's rows. Do not
        // combine generations or silently turn their absence into a green comparison (193 has no historical results).
        var gaps = new List<string>();
        if (unread) gaps.Add($"no result rows of TestRun {recorded.Id}, and its stored TRX could not be read: {recorded.TrxPath}");
        if (!recorded.Complete) gaps.Add(recorded.Gaps ?? "recorded run was incomplete");
        var own = results.Where(r => r.RunId == recorded.Id).Select(r => (r.TestName, r.Outcome == "NotRun" ? "NotExecuted" : r.Outcome)).ToArray();
        if (own.Length < recorded.Results && results.Any(r => r.RunId > recorded.Id))
            gaps.Add("stored full-run results may have been overwritten by a later run; rerun and record the full project");
        var run = new TestDiff.Run(recorded.TrxPath, own, own.Length, gaps, null);
        return Compare(repo, line, project, run);
    }

    private TestDiff.Result Compare(string repo, string line, string project, TestDiff.Run run)
    {
        Text(repo, "repo", 160); Text(line, "line", 200); Text(project, "project", 200);
        var reviewed = Rows(repo, line, project, true);
        var unreviewed = Rows(repo, line, project, false).Where(r => r.ReviewedSession is null).ToArray();
        return TestDiff.CompareBaseline(run, repo, line, project, reviewed, unreviewed);
    }

    public int Landed(string repo, string line, string repoDir)
    {
        Text(repo, "repo", 160); Text(line, "line", 200);
        var branch = "refs/heads/" + line;
        var valid = Git.Exec(repoDir, Git.DefaultTimeout, "check-ref-format", branch);
        if (!valid.Ok) throw new ArgumentException("testrun landed: invalid or unverifiable line");
        // the line under each of its names; one of them must be there, and DrafterLine says which tip is the line's
        var branches = DrafterLine.Names(repo, line).Select(n => "refs/heads/" + n).ToArray();
        var remote = Git.Exec(repoDir, Git.DefaultTimeout, new[] { "ls-remote", "--exit-code", "fs01" }.Concat(branches).ToArray());
        var heads = (remote.Stdout ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim().Split('\t')).Where(p => p.Length == 2 && branches.Contains(p[1])).ToArray();
        if (!remote.Ok || heads.Length == 0 || heads.DistinctBy(p => p[1]).Count() != heads.Length || heads.Any(p => BrainStore.Sha(p[0]) is null))
            throw new InvalidOperationException("testrun landed: could not read the line's fs01 tip");
        string? Tip(string name) => heads.FirstOrDefault(p => p[1] == "refs/heads/" + name) is { } p ? BrainStore.Sha(p[0]) : null;
        bool IsAncestor(string sha, string of) => DrafterLine.IsAncestor(repoDir, sha, of, Git.DefaultTimeout);
        var tip = Tip(branches.Length == 1 ? line : DrafterLine.Current(Tip(DrafterLine.Main), Tip(DrafterLine.Old), IsAncestor))!;
        var landed = store.UnlandedRuns(repo).Where(run => IsAncestor(Sha(run.Sha), tip)).Select(run => run.Id).ToList();
        foreach (var id in landed) store.MarkLanded(id);
        return landed.Count;
    }

    internal static string OneLine(string value) => value.ReplaceLineEndings(" ");
}
