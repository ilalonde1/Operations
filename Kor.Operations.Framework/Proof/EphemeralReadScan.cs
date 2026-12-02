using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Proof;

/// <summary>
/// FORBIDDEN in tracked source (C#, Python, PowerShell; not docs/, not tests, not work/, not .claude/worktrees, not obj/bin):
/// 1. a path into a Claude session scratchpad: \claude\&lt;16 hex&gt;\&lt;uuid&gt;\scratchpad (either slash, any case) or the text
///    scratch&#112;ad joined into a path with TEMP/GetTempPath;
/// 2. Ian's prompt record: claude&#45;asked;
/// 3. Claude transcripts: .claude&#47;projects / .claude&#92;projects / "&#46;claude", "projects" (any form that builds that
///    folder), and reading a file named by a hook's transcript&#95;path.
/// NOT covered: ordinary temp files a process writes and reads back itself (GetTempPath, tempfile.mkstemp,
/// %TEMP%\kor-drawings caches, staging folders) - they are scratch, not state; a path built from pieces the regex cannot
/// see (e.g. read from config); a run path that reads state from any OTHER ephemeral place (a Desktop file, a share
/// scratch folder). Same-class miss: a Desktop approval file authorizing a publish.
/// Compares lexical hits, including comments and hook-key references, to per-file/per-rule expected counts, not
/// data-flow-proven reads. TEMP and scratch&#112;ad co-occurrence is conservative and can flag prose/word lists.
/// One grep with three context lines per repo covers ordinary multiline joins, not arbitrary separated expressions.
/// One ls-files at the same resolved main-line SHA counts eligible tracked paths; binary contents are skipped by -I.
/// TEST EXCLUSION: any path segment ending .Tests or Tests (a test project), a tests/ or test/ folder,
/// files named test_*.py, *_test.py, *Tests.cs, *.Tests.ps1; plus docs/, work/, .claude/, obj/, bin/.
/// </summary>
public static class EphemeralReadScan
{
    public sealed record Repo(string Name, string Directory, string Reference);
    public sealed record Hit(string Repo, string Path, int Line, int Rule, string Text)
    {
        public override string ToString() => $"{Repo}:{Path}:{Line} rule {Rule}: {Text}";
    }
    public sealed record Allow(string Repo, string Path, int Rule, int Count, string Kind, string Reason, string Owner);
    public sealed record Result(Repo Repository, string Sha, int ScannedFiles, int SourceFiles, IReadOnlyList<Hit> Hits)
    {
        public string Summary => $"{Repository.Name}: {Repository.Reference} {Sha}; {ScannedFiles} of {SourceFiles} source files scanned; "
            + string.Join(", ", Enumerable.Range(1, 3).Select(rule => $"rule {rule}: {Hits.Count(h => h.Rule == rule)}"));
    }

    public static IReadOnlyList<Allow> Allowlist { get; } = Array.AsReadOnly(new[]
    {
        new Allow("Operations", "Kor.Operations.Framework.Cli/Program.Context.cs", 3, 1, "owed", "Context meter also gates PreToolUse; the meter exemption does not clearly cover those decisions.", "row 2092 job 6 context follow-up"),
        new Allow("Operations", "Kor.Operations.Framework.Cli/Program.Enforce.cs", 3, 1, "owed", "Role enforcement falls back to the local transcript for the session origin.", "row 2092 job 1 role origin"),
        new Allow("Operations", "Kor.Operations.Framework.Cli/Program.Recall.cs", 3, 1, "support", "Stop guard reads its own session to check repeated proposals and claims.", "Stop guard"),
        new Allow("Operations", "Kor.Operations.Framework.Cli/Program.Role.cs", 3, 1, "owed", "Role assignment searches local project transcripts for the session origin.", "row 2092 job 1 role origin"),
        new Allow("Operations", "Kor.Operations.Framework.Cli/Program.Stall.cs", 3, 1, "support", "Stall detection reads the current session's progress and tool results.", "stall check"),
        new Allow("Operations", "Kor.Operations.Framework.Cli/Program.Start.cs", 3, 1, "support", "Session start recovers its own latest compact summary before capture finishes.", "compact summary"),
        new Allow("Operations", "Kor.Operations.Framework.Cli/Program.Whole.cs", 3, 1, "support", "Stop guard checks the ending session's evidence against its own transcript.", "Stop guard"),
        new Allow("Operations", "Kor.Operations.Framework/Budget/BudgetApproval.cs", 2, 2, "owed", "Budget decisions read the local prompt recorder, including its documented contract.", "row 2092 job 1 approvals-from-db"),
        new Allow("Operations", "Kor.Operations.Framework/Budget/BudgetApproval.cs", 3, 1, "owed", "Budget approval falls back to searching local project transcripts.", "row 2092 job 1 approvals-from-db"),
        new Allow("Operations", "Kor.Operations.Framework/Capture/ClaudeCapture.cs", 3, 2, "support", "Hook payload parsing supplies the transcript to database capture.", "capture/ingest"),
        new Allow("Operations", "Kor.Operations.Framework/Capture/SessionCapture.cs", 3, 2, "support", "Session capture ingests the ending turn into durable records.", "capture/ingest"),
        new Allow("Operations", "Kor.Operations.Framework/Capture/TurnCapture.cs", 3, 1, "support", "Turn capture ingests the current session's ending assistant turn.", "capture/ingest"),
        new Allow("Operations", "Kor.Operations.Framework/Context/ContextGuard.cs", 1, 1, "support", "Comment describes path recognition; this hit does not read scratch state.", "lexical false positive"),
        new Allow("Operations", "Kor.Operations.Framework/Enforce/CoordinatorApproval.cs", 2, 2, "owed", "Coordinator permission reads the machine-local prompt record.", "row 2092 job 1 approvals-from-db"),
        new Allow("Operations", "Kor.Operations.Framework/Enforce/CoordinatorRoleGuard.cs", 3, 1, "support", "Examines hook path metadata for subagent identity without opening that file.", "metadata only"),
        new Allow("Operations", "Kor.Operations.Framework/Enforce/DrafterPythonGuard.cs", 2, 1, "owed", "Python permission reads the machine-local prompt record.", "row 2092 job 1 approvals-from-db"),
        new Allow("Operations", "Kor.Operations.Framework/Recall/BrainRecall.cs", 1, 1, "support", "Search stop-word vocabulary contains both tokens; no file is read.", "lexical false positive"),
        new Allow("Operations", "Kor.Operations.Framework/Spend/SpendMeter.cs", 3, 2, "support", "Spend meter sums transcript usage and documents its local scope.", "spend meter"),
        new Allow("Operations", "Kor.Operations.Framework/Stall/StallTranscript.cs", 3, 1, "support", "Stall check resolves its own session or subagent transcript.", "stall check"),
        new Allow("Operations", "Kor.Operations.Framework/Start/ModuleState.cs", 3, 3, "support", "Recognizes imported memory citations and reads the session's compact summary.", "capture/compact summary"),
        new Allow("Operations", "tools/claude_absence_guard.py", 3, 2, "support", "Stop guard checks absence claims in its own session transcript.", "Stop guard"),
        new Allow("Operations", "tools/claude_api_guard.py", 2, 1, "owed", "API permission reads approval from the local prompt recorder.", "row 2092 job 1 approvals-from-db"),
        new Allow("Operations", "tools/claude_asked_guard.py", 2, 1, "owed", "Remote-action permission reads the local prompt recorder.", "row 2092 job 1 approvals-from-db"),
        new Allow("Operations", "tools/claude_instrument_guard.py", 3, 2, "support", "Stop guard reads its own session to check instrumentation evidence.", "Stop guard"),
        new Allow("Operations", "tools/claude_look_guard.py", 3, 2, "support", "Stop guard checks its own session's evidence that output was viewed.", "Stop guard"),
        new Allow("Operations", "tools/claude_prompt_recorder.py", 2, 1, "owed", "Maintains the local prompt state consumed by permission guards.", "row 2092 job 1 approvals-from-db"),
        new Allow("Operations", "tools/claude_run_sample_guard.py", 3, 5, "owed", "PreToolUse lifts execution restrictions from typed approval in a local transcript.", "row 2092 job 1 approvals-from-db"),
        new Allow("Framework", "tools/board_time_guard.py", 3, 7, "owed", "PreToolUse permits messages based on identifiers present in a local transcript.", "row 2092 job 6 message guard follow-up"),
        new Allow("Framework", "tools/claude_board_guard.py", 3, 2, "support", "Stop guard reads its own session for board evidence.", "Stop guard"),
        new Allow("Framework", "tools/claude_promise_guard.py", 3, 2, "support", "Stop guard checks promises in the current session's transcript.", "Stop guard"),
        new Allow("Framework", "tools/commit_scope_guard.py", 3, 8, "owed", "PreToolUse gates commits and attributes dirty files using local session transcripts.", "row 2092 job 6 commit guard follow-up"),
        new Allow("Framework", "tools/kor_brain_import.py", 3, 1, "support", "Documents the memory source ingested into durable brain records.", "capture/ingest"),
        new Allow("Framework", "tools/kor_handover.py", 1, 1, "support", "Historical provenance prose; the hit does not construct or read a scratch path.", "lexical false positive"),
        new Allow("Framework", "tools/kor_review.py", 3, 2, "owed", "Reparse creates review verdicts from local transcripts; a capture-only exemption is uncertain.", "row 2092 job 6 review reparse follow-up"),
        new Allow("Framework", "tools/lane_row.py", 1, 1, "owed", "Lane heartbeat reads a fixed old session's started file even if that file is gone.", "row 2092 job 3 lanes"),
        new Allow("Framework", "tools/scorecard.py", 3, 1, "support", "Process scorecard meters local transcript spend and session statistics.", "spend meter"),
        new Allow("KOR.Drafter", "Kor.Operations.EngineeringTools.Core/Review/HandoffGate.cs", 3, 1, "owed", "Handoff approval searches local transcripts for Ian's typed authorization.", "row 2092 job 1b HandoffGate/virtual_drafter"),
        new Allow("KOR.Drafter", "Kor.Operations.EngineeringTools.TakeoffCli/Verbs/HandoffGateVerb.cs", 3, 1, "owed", "Builds the local transcript root passed to the handoff approval gate.", "row 2092 job 1b HandoffGate/virtual_drafter"),
        new Allow("KOR.Drafter", "tools/catalogue/runs/2026-10-27-scratchpad-archive/cadtest/run-c2r.ps1", 1, 1, "owed", "Archived runner stages bridge inputs in a fixed session path; retirement is not established.", "row 2092 job 6 archived runner follow-up"),
        new Allow("KOR.Drafter", "tools/virtual_drafter.py", 3, 2, "owed", "Run and ship approvals are found by searching machine-local transcripts.", "row 2092 job 1b HandoffGate/virtual_drafter")
    });

    private const string SessionPath = @"claude[\\/]+[0-9a-f]{16}[\\/]+[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}[\\/]+scratchpad";
    private const string TempToken = @"(\bTEMP\b|GetTempPath[ \t]*\(\)|gettempdir[ \t]*\(\))";
    private const string PathText = @"[^;\r\n]*?(\r?\n[ \t]+[^;\r\n]*?){0,3}?";
    private const string ScratchWord = @"\bscratch" + @"pad\b";
    public const string Rule1Pattern = SessionPath + "|" + TempToken + PathText + ScratchWord
        + "|" + ScratchWord + @"[^;\r\n]*" + TempToken;
    public const string Rule2Pattern = "claude" + "-asked";
    public const string Rule3Pattern = """[.]claude[\\/]+projects|[.]claude["']([\s,+/\\()]|["'][\\/]+["']|Path[.](Alt)?DirectorySeparatorChar|os[.](path[.])?sep)*["']projects|transcript_""" + "path";
    // Broad candidate selection plus three context lines preserves ordinary multiline path joins.
    public const string CandidatePattern = "scratchpad|" + Rule2Pattern + "|[.]claude|transcript_" + "path";
    private static readonly Regex[] Rules = new[] { Rule1Pattern, Rule2Pattern, Rule3Pattern }
        .Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1))).ToArray();
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static readonly string[] Extensions = { ".cs", ".py", ".ps1", ".psm1" };
    internal static readonly string[] Pathspecs = Extensions.Select(e => ":(glob,icase)**/*" + e)
        .Concat(new[] { "**/*Tests/**", "**/test/**", "**/tests/**", "**/test_*.py", "**/*_test.py", "**/*Tests.cs",
            "**/*.Tests.ps1", "**/docs/**", "**/work/**", "**/.claude/**", "**/obj/**", "**/bin/**" }
            .Select(p => ":(exclude,glob,icase)" + p)).ToArray();

    public static bool IsSourcePath(string path) => Extensions.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    public static bool IsScannedPath(string path)
    {
        var parts = path.Replace('\\', '/').Split('/');
        if (!IsSourcePath(path) || parts.SkipLast(1).Any(p => p.EndsWith("Tests", StringComparison.OrdinalIgnoreCase)
            || new[] { "test", "docs", "work", ".claude", "obj", "bin" }.Contains(p, StringComparer.OrdinalIgnoreCase))) return false;
        var file = parts[^1];
        return !(file.EndsWith("Tests.cs", StringComparison.OrdinalIgnoreCase)
            || file.EndsWith(".Tests.ps1", StringComparison.OrdinalIgnoreCase)
            || file.EndsWith(".py", StringComparison.OrdinalIgnoreCase) && (file.StartsWith("test_", StringComparison.OrdinalIgnoreCase)
                || file.EndsWith("_test.py", StringComparison.OrdinalIgnoreCase)));
    }

    public static IReadOnlyList<Hit> FindHits(string repo, string path, string source)
    {
        var lines = source.ReplaceLineEndings("\n").Split('\n');
        var normalized = string.Join("\n", lines);
        var hits = new List<Hit>();
        for (var rule = 0; rule < Rules.Length; rule++)
            foreach (var line in Rules[rule].Matches(normalized).Select(m => 1 + normalized.AsSpan(0, m.Index).Count('\n')).Distinct())
                hits.Add(new Hit(repo, path, line, rule + 1, Clip(lines[line - 1])));
        return hits.OrderBy(h => h.Line).ThenBy(h => h.Rule).ToArray();
    }

    private static string Clip(string text) => text.Length <= 240 ? text.Trim() : text[..237].Trim() + "...";

    public static Result Scan(Repo repo)
    {
        var sha = Git.VerifiedSha(repo.Directory, repo.Reference + "^{commit}", "source scan", repo.Reference, Timeout)
            ?? throw new InvalidOperationException($"{repo.Name}: cannot resolve main-line ref {repo.Reference}");
        var files = Git.FilesAt(repo.Directory, sha, Timeout);
        var scanned = files.Where(IsScannedPath).ToHashSet(StringComparer.Ordinal);
        var args = new[] { "grep", "-n", "-I", "-i", "--null", "--full-name", "--no-color", "-C", "3", "-E", CandidatePattern, sha, "--" }
            .Concat(Pathspecs).ToArray();
        var grep = Git.Exec(repo.Directory, Timeout, args);
        if (!(grep.Ok && grep.Stdout!.Length > 0)
            && grep is not { Expired: false, ExitCode: 1, Stdout: "", Stderr: "" })
            throw Git.CouldNotCheck(repo.Directory, "source scan", repo.Reference, grep, Timeout);
        var byFile = new Dictionary<string, SortedDictionary<int, string>>(StringComparer.Ordinal);
        foreach (var row in (grep.Stdout ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (row == "--") continue; // git grep's context separator
            var parts = row.Split('\0', 3);
            if (parts.Length != 3 || !parts[0].StartsWith(sha + ":", StringComparison.Ordinal)
                || !int.TryParse(parts[1], out var line) || line < 1)
                throw new InvalidOperationException($"{repo.Name}: malformed git grep output at {sha}");
            var path = parts[0][(sha.Length + 1)..];
            if (!scanned.Contains(path)) throw new InvalidOperationException($"{repo.Name}: grep/list scope mismatch: {path}");
            if (!byFile.TryGetValue(path, out var rows)) byFile[path] = rows = new();
            rows[line] = parts[2].TrimEnd('\r');
        }
        var hits = new List<Hit>();
        foreach (var (path, rows) in byFile)
        {
            // A gap is a barrier, not whitespace: do not invent a multiline path between distant excerpts.
            var source = Enumerable.Range(1, rows.Keys.Max()).Select(n => rows.GetValueOrDefault(n, ";"));
            hits.AddRange(FindHits(repo.Name, path, string.Join("\n", source)));
        }
        return new(repo, sha, scanned.Count, files.Count(IsSourcePath), hits.OrderBy(h => h.Path, StringComparer.Ordinal).ThenBy(h => h.Line).ThenBy(h => h.Rule).ToArray());
    }

    public static IReadOnlyList<Hit> Unallowlisted(Result result, IReadOnlyList<Allow>? allowlist = null)
    {
        var entries = allowlist ?? Allowlist;
        // A count mismatch exposes the whole group; there is no arbitrary choice of which new line to hide.
        return result.Hits.GroupBy(h => (h.Repo, h.Path, h.Rule))
            .Where(g => !entries.Any(a => (a.Repo, a.Path, a.Rule) == g.Key && a.Count == g.Count()))
            .SelectMany(g => g).ToArray();
    }

    public static IReadOnlyList<string> StaleAllowances(Result result, IReadOnlyList<Allow>? allowlist = null) =>
        (allowlist ?? Allowlist).Where(a => a.Repo == result.Repository.Name)
        .Where(a => result.Hits.Count(h => h.Path == a.Path && h.Rule == a.Rule) < a.Count)
        .Select(a => $"{a.Repo}:{a.Path} rule {a.Rule}: expected {a.Count}, found {result.Hits.Count(h => h.Path == a.Path && h.Rule == a.Rule)}; remove it from the list or reduce its count.").ToArray();

    public static Repo Identify(string directory)
    {
        if (!Directory.Exists(directory)) throw new InvalidOperationException($"Cannot read repo: {directory}");
        var top = Git.TopLevelFast(directory) ?? throw new InvalidOperationException($"Cannot locate repo: {directory}");
        var module = Git.ModuleOf(top);
        return module switch
        {
            "Operations" or "Kor.Operations" => new("Operations", top, "origin/develop"),
            "Framework" => new("Framework", top, "fs01/main"),
            "KOR.Drafter" => new("KOR.Drafter", top, "fs01/standard-details-rendered-image-store"),
            _ => throw new InvalidOperationException($"Unknown repo {module}: {directory}")
        };
    }

    public static IReadOnlyList<Repo> DefaultRepos(string fromDirectory)
    {
        var operations = Identify(fromDirectory);
        if (operations.Name != "Operations") throw new InvalidOperationException("Run from the Operations checkout or provide --repo DIR.");
        var parent = Directory.GetParent(operations.Directory)!.FullName;
        return new[] { operations, new Repo("Framework", System.IO.Path.Combine(parent, "Framework"), "fs01/main"),
            new Repo("KOR.Drafter", System.IO.Path.Combine(parent, "KOR.Drafter"), "fs01/standard-details-rendered-image-store") };
    }
}
