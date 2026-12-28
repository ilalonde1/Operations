using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Proof;

namespace Kor.Operations.Framework.Records;

/// <summary>
/// K5b through capture-tool: a test run the session made anyway is evidence for the issues it names.
/// <list type="bullet">
/// <item>A PASSING <c>dotnet test ... --filter FullyQualifiedName=&lt;fqn&gt;</c> that ran at least one test, in a clean
/// tree, is a 'pass' check event of every open test-kind issue whose check names that fqn in that repo -> resolved.</item>
/// <item>A FAILING run, in a clean tree, names its failed tests ("Failed &lt;fqn&gt; [..]"): each RESOLVED test-kind issue
/// whose fqn is among them gets a 'fail' check event -> a linked regression.</item>
/// <item>In a tree with uncommitted tracked changes either run is recorded as 'dirty' and changes nothing: the code that
/// ran is not the commit the event would cite (OverLORD, 3 Nov - fail event #27272).</item>
/// <item>When git cannot read the folder the run was in, nothing is recorded ("not recorded (no commit to cite)"), as
/// IssueCheck does: no commit is confirmed, so there is nothing to cite (review rows 181, 184).</item>
/// </list>
/// Not covered: a pass of a wider filter (or none) never resolves - only the exact fqn filter is the issue's own check; a
/// failing run whose output does not list the failed test by name (a crash, a build error) opens no regression; a pass or
/// fail in a dirty tree opens and resolves nothing (it is recorded as dirty).
/// <para>THE RUN'S RESULT (BRIEF-RUN-GATE item 1c, 27 Dec: 2 runs of about 660 since 20 Dec were stored, both by hand with kor testrun
/// record, because nothing else called it): <see cref="Store"/> writes a finished run to brain.TestRun by itself, so the run gate has
/// something to read. It needs the TRX file the command's OWN logger wrote (--logger trx): with none, nothing is stored. The tree must
/// be clean at the same commit before the run (kor enforce kept it in the run's record) and after it. NOT STORED, each with its
/// reason: a dirty tree, a tree that moved, a run the gate cannot match (<see cref="BashGuard.TestCall.Unmatched"/>), a TRX older than
/// the run or of another project, a background run that has not finished (it is stored on the session's next command after its TRX
/// is there; never, when no command follows in 24 hours or the tree has moved by then; one Claude Code moved to the background counts as
/// one), a run stopped by its time limit. A share or database fault puts the run back for the next command, three tries in all (a try that failed at the
/// database leaves its copy of the TRX on the share, with no row). A TRX is a run's own only when it was written after the run started and
/// before the next dotnet run was let into that tree. DOES NOT SEE a run started there outside a guarded session, or inside a script.
/// SAME-CLASS MISS: a file another session changed and put back while the tests ran.</para>
/// </summary>
public static class TestRunIssues
{
    private static readonly Regex Filter = new(
        @"--filter\s+(?:""|')?\s*FullyQualifiedName\s*=\s*(?<fqn>[A-Za-z_][\w.`+]*)\s*(?:""|')?(?=\s|$)", RegexOptions.CultureInvariant);

    private static readonly Regex FailedLine = new(@"^\s*Failed\s+(?<fqn>[A-Za-z_][\w.`+]*)\s+\[", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly Regex TotalLine = new(@"\bTotal(?: tests)?:\s*(\d+)", RegexOptions.CultureInvariant);

    /// <summary>The fqn of an exact <c>--filter FullyQualifiedName=X</c>, or null.</summary>
    public static string? FilterFqn(string? command) => command is null ? null : Filter.Match(command) is { Success: true } m ? m.Groups["fqn"].Value : null;

    public static IReadOnlyList<string> FailedTests(string? output) =>
        output is null ? Array.Empty<string>() : FailedLine.Matches(output).Select(m => m.Groups["fqn"].Value).Distinct().ToList();

    public static int? Total(string? output) =>
        output is null ? null : TotalLine.Matches(output).Select(m => (int?)int.Parse(m.Groups[1].Value)).LastOrDefault();

    private static readonly Regex ResultsFile = new(@"Results File:\s*(?<p>[^\r\n]+?\.trx)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Stores the results of the session's finished test runs: the call that has just come back (<paramref name="toolUseId"/>), and any
    /// background run whose TRX is there now. One line per run, "stored ..." or "not stored: why"; a background run still going says
    /// nothing and is looked at again on the session's next command.</summary>
    /// <param name="returned">the call <paramref name="toolUseId"/> came back (false: it went to the background).</param>
    /// <param name="write">runs the recording in a unit of work of its own (the CLI's BrainDb.Use; tests an in-memory store).</param>
    public static IReadOnlyList<string> Store(string? session, string? toolUseId, bool returned, string? output, Func<Func<ITestBaselineStore, int>, int> write,
        string? storeRoot, Func<string, TreeState?>? tree = null, string? runsDir = null, Func<string, string, string>? copy = null)
    {
        var said = new List<string>();
        foreach (var run in RunRecords.Waiting(session, runsDir))
        {
            var mine = run.ToolUseId == toolUseId;
            if (mine && !returned) { if (!run.Background) run.WentToBackground(); continue; }
            var calls = BashGuard.TestCalls(run.Command, run.Tool == "PowerShell" ? Shell.PowerShell : Shell.Bash, run.Cwd);
            if (calls is not [{ Unmatched: null } call])
            {
                if (mine && run.Claim()) { run.Done(); said.Add("not stored: " + (calls is [var one] ? one.Unmatched : "not one dotnet test")); }
                continue;
            }
            var trx = run.Trx is { } known && File.Exists(known) ? known : TrxOf(call, mine ? output : null, run.Started, run.Until);
            if (!mine && (!run.Background || trx is null || DateTime.UtcNow - File.GetLastWriteTimeUtc(trx) < TimeSpan.FromSeconds(2))) continue;   // still running, or its logger still writing
            if (!run.Claim()) continue;
            try
            {
                said.Add(One(run, call, trx, session!, write, storeRoot, tree ?? TreeState.Read, copy));
                run.Done();
            }
            catch (Exception e)   // one run's fault never costs another its look
            {
                run.Release(trx);
                said.Add($"not stored yet: {e.GetType().Name}: {e.Message} (tried again on the session's next command, {RunRecords.Kept.Tries} tries in all)");
            }
        }
        return said;
    }

    private static string One(RunRecords.Kept run, BashGuard.TestCall call, string? trx, string session, Func<Func<ITestBaselineStore, int>, int> write,
        string? storeRoot, Func<string, TreeState?> tree, Func<string, string, string>? copy)
    {
        if (!run.Clean) return "not stored: the tree was not clean before the run";
        if (trx is null) return "not stored: the command wrote no TRX file (--logger trx)";
        if (tree(call.Top!) is not { } now) return "not stored: git could not read the tree after the run";
        if (now.Head != run.Head) return "not stored: the commit changed while it ran";
        if (!now.Clean) return "not stored: the tree changed while it ran";
        if (TestDiff.ReadTrx(trx).Project is var project && !string.Equals(project, call.Project, StringComparison.OrdinalIgnoreCase))
            return $"not stored: the TRX is of {project ?? "no one project"}, the command of {call.Project}";
        var id = write(s => new TestBaselineService(s).RecordRun(trx, call.Repo!, run.Head, call.Project!, call.Filter, null, storeRoot, session, copy, perTest: false));
        return $"stored as brain.TestRun {id}: {call.Repo} {run.Head[..9]} {call.Project} {call.Filter ?? "(no filter)"}";
    }

    /// <summary>The TRX the command's own logger wrote since the run started: the one file its output names; else the file its --logger
    /// names; else, for a bare --logger trx, the only new one in its results folder (--results-directory when that is a whole path,
    /// else the project's TestResults). Null when there is none, or more than one.</summary>
    internal static string? TrxOf(BashGuard.TestCall call, string? output, DateTimeOffset started, DateTimeOffset? until = null)
    {
        bool Fresh(string f) => File.Exists(f) && File.GetLastWriteTimeUtc(f) is var at && at >= started.UtcDateTime.AddSeconds(-2) && (until is null || at <= until.Value.UtcDateTime);
        var said = output is null ? new List<string>() : ResultsFile.Matches(output).Select(m => m.Groups["p"].Value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (said.Count > 0) return said.Count == 1 && Fresh(said[0]) ? said[0] : null;
        if (call.TrxNames is not [var logger]) return null;
        var results = call.ResultsDir is { } d ? BashGuard.Win(d) : Path.Combine(call.ProjectDir!, "TestResults");
        if (!Path.IsPathFullyQualified(results)) return null;
        if (Regex.Match(logger, @"(?:\A|;)\s*LogFileName=(?<f>[^;]+)", RegexOptions.IgnoreCase) is { Success: true } named)
            return Path.GetFullPath(Path.Combine(results, BashGuard.Win(named.Groups["f"].Value.Trim()))) is var file && Fresh(file) ? file : null;
        return Directory.Exists(results) && Directory.EnumerateFiles(results, "*.trx").Where(Fresh).Take(2).ToList() is [var only] ? only : null;
    }

    /// <summary>
    /// Maps one recorded test event onto issues. <paramref name="repoDir"/> = the repo the run was proved to run in (for
    /// the dirty check). Returns one line per issue touched.
    /// </summary>
    public static IReadOnlyList<string> Map(BrainDb db, BrainEvent test, string? command, string? output, string? repoDir,
                                            string actor)
    {
        var lines = new List<string>();
        if (test.Kind != "test" || test.Repo is null || test.Commit is null || repoDir is null) return lines;
        var issues = TestIssuesIn(db, test.Repo);
        if (issues.Count == 0) return lines;
        // Row 9605: the folder's HEAD and dirty state are read ONCE for this event (one rev-parse + one status, 0.4-0.5 s a
        // pair) and shared by every issue it touches - between two issues only DB writes happen, never a process in the
        // folder. The first issue reads it (none is read when no issue matches); a failed read is shared as the same error.
        (string? Head, string? Dirty, RecordRefusedException? Error)? read = null;
        CheckResult EvidenceFor(string outcome)
        {
            if (read is null)
            {
                try { var (h, d) = IssueCheck.HeadAndDirty(repoDir); read = (h, d, null); }
                catch (RecordRefusedException e) { read = (null, null, e); }
            }
            return Evidence(read.Value.Head, read.Value.Dirty, read.Value.Error, repoDir, test, command, output, outcome);
        }
        if (test.Outcome == "pass" && FilterFqn(command) is { } fqn && Total(output) is >= 1)
        {
            foreach (var issue in issues.Where(i => i.OpenIssue && IssueCheck.ParseTestRef(i.CheckRef!)?.Fqn == fqn))
            {
                var r = EvidenceFor("pass");
                lines.Add(IssueResolver.CheckAndRecord(db, issue, r, actor, test.Session).Line);
            }
        }
        else if (test.Outcome == "fail")
        {
            var failed = FailedTests(output).ToHashSet(StringComparer.Ordinal);
            foreach (var issue in issues.Where(i => i.Status == "superseded" && failed.Contains(IssueCheck.ParseTestRef(i.CheckRef!)?.Fqn ?? "")))
            {
                // The same rule as a pass and as IssueCheck (3 Nov, OverLORD: fail event #27272 cited a7d73d98 while the
                // test had been broken in an UNCOMMITTED tree - a7d73d98 never held that code): a run in a tree with
                // uncommitted tracked changes is 'dirty', and a dirty event never opens a regression.
                var r = EvidenceFor("fail");
                lines.Add(IssueResolver.CheckAndRecord(db, issue, r, actor, test.Session).Line);
            }
        }
        return lines;
    }

    /// <summary>
    /// What a run in <paramref name="repoDir"/> proves: <paramref name="outcome"/> at the HEAD git reads there, only when the
    /// tree is clean; 'dirty' when it has uncommitted tracked changes; 'error' when git cannot read it (review row 181: a
    /// failed read must never pass for a clean tree) - neither of the last two resolves or regresses anything.
    /// </summary>
    private static CheckResult Evidence(string? head, string? dirty, RecordRefusedException? error, string repoDir, BrainEvent test,
                                        string? command, string? output, string outcome)
    {
        if (error is not null)
            return new CheckResult("error", test.Repo, null, $"capture-tool: {command} - {error.Message}", Total(output));
        if (head is null)
            return new CheckResult("error", test.Repo, null, $"capture-tool: {command} - git could not read {repoDir}: not evidence", Total(output));
        return new CheckResult(dirty is null ? outcome : "dirty", test.Repo, head,
            $"capture-tool: {command}" + (dirty is null ? "" : $" - uncommitted changes, not evidence: {dirty}"), Total(output));
    }

    /// <summary>Test-kind issues checked in this repo: open ones, and resolved ones with no regression yet.</summary>
    private static List<StoredRecord> TestIssuesIn(BrainDb db, string repo)
    {
        using var c = db.Command(
            "SELECT m.Id FROM brain.Memory m WHERE m.Kind = N'issue' AND m.CheckKind = N'test' AND m.RetiredAtUtc IS NULL " +
            "AND m.CheckRef LIKE @r + N'/%' " +
            "AND (m.Status IN (N'current', N'stale') OR (m.Status = N'superseded' " +
            "     AND EXISTS (SELECT 1 FROM brain.Memory r WHERE r.Id = m.SupersededBy AND r.Kind = N'resolution') " +
            "     AND NOT EXISTS (SELECT 1 FROM brain.Memory g WHERE g.RegressionOf = m.Id AND g.Kind = N'issue'))) " +
            "ORDER BY m.Id");   // the lines come out in issue order, never the server's choice
        c.Parameters.Add("@r", System.Data.SqlDbType.NVarChar, 80).Value = repo.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");
        var ids = new List<int>();
        using (var r = c.ExecuteReader()) while (r.Read()) ids.Add(r.GetInt32(0));
        return ids.Select(id => RecordStore.Get(db, id)!).Where(i => IssueCheck.ParseTestRef(i.CheckRef ?? "")?.Repo == repo).ToList();
    }
}
