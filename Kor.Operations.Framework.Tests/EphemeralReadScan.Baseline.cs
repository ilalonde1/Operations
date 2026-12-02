using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Proof;

// Commit A's executable baseline probe; promoted to the production library in commit B.
// Compares pinned tracked source, including comments, to per-file/per-rule expected counts.
// Does not infer data flow, config-built paths or state in other ephemeral locations.
// Same-class miss: reading a Desktop approval file to authorize a publish.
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

    public static IReadOnlyList<Allow> Allowlist { get; } = Array.Empty<Allow>();

    private const string SessionPath = @"claude[\\/]+[0-9a-f]{16}[\\/]+[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}[\\/]+scratchpad";
    private const string TempToken = @"(\bTEMP\b|GetTempPath[ \t]*\(\)|gettempdir[ \t]*\(\))";
    private const string PathText = @"[^;\r\n]*(\r?\n[ \t]+[^;\r\n]*){0,3}";
    public const string Rule1Pattern = SessionPath + "|" + TempToken + PathText + @"\bscratchpad\b"
        + @"|\bscratchpad\b[^;\r\n]*" + TempToken;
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
