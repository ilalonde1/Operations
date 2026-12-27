using System.Globalization;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.Board;

/// <summary>
/// The live lookups of <see cref="BoardClose"/>'s pointer check. Commits: ONE <c>git cat-file --batch-check</c> per object
/// store (row 9605's form) - the checkout of the repo the clause names, then every other KOR checkout under
/// <see cref="Root"/>, then (only for shas still unfound) every bare repo under \\KOR-FS01\git in parallel, held to one 6 s
/// deadline (about 1.6 s each, 27 Dec; kor enforce's hook line has 15 s);
/// "missing" in every store read = does not exist; a store that failed or timed out while a sha is still unfound = could not
/// check. Records: brain.Memory as korbrain_app; Review / Commitment / GuardRefusal ids and stored Evidence: oversight.* as the
/// Board login - each a read-only, rolled-back unit of work, 3 s to connect, 10 s a command; a SQL fault = could not check.
/// </summary>
public sealed class BoardCloseResolver : BoardClose.IResolver
{
    public const string Root = @"C:\VIsual Studio Projects";
    public const string Fs01Git = @"\\KOR-FS01\git";
    private static readonly TimeSpan GitTime = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Fs01Deadline = TimeSpan.FromSeconds(6);

    private readonly string _root;
    private readonly string? _fs01;

    /// <param name="root">where the KOR checkouts sit side by side</param>
    /// <param name="fs01">the fs01 bare-repo folder; null reads no fs01 store</param>
    public BoardCloseResolver(string root = Root, string? fs01 = Fs01Git)
    {
        _root = root;
        _fs01 = fs01;
    }

    public IReadOnlyDictionary<string, bool> Commits(IReadOnlyList<(string Sha, string? Repo)> shas)
    {
        var found = new Dictionary<string, bool>(StringComparer.Ordinal);
        var todo = shas.Select(s => s.Sha).Distinct().ToList();
        var failed = false;
        var local = new List<string>();
        foreach (var repo in shas.Select(s => s.Repo).Where(r => r is not null).Distinct().Concat(BoardClose.Repos))
        {
            var dir = Path.Combine(_root, repo!);
            if (!local.Contains(dir, StringComparer.OrdinalIgnoreCase) && (Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git"))))
                local.Add(dir);
        }
        foreach (var dir in local)
        {
            if (todo.Count == 0) break;
            failed |= !Batch(dir, null, todo, found);
        }
        if (todo.Count > 0 && _fs01 is not null)
        {
            List<string> bare;
            try { bare = Directory.EnumerateDirectories(_fs01, "*.git").OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { bare = new(); failed = true; }
            // in parallel, all held to one deadline: kor enforce's hook line has 15 s, and one bare repo costs about 1.6 s
            var asked = todo.ToList();
            var tasks = bare.Select(gitDir => Task.Run(() =>
            {
                var mine = asked.ToList();
                var hits = new Dictionary<string, bool>(StringComparer.Ordinal);
                return (Ok: Batch(Path.GetTempPath(), gitDir, mine, hits), Hits: hits);
            })).ToArray();
            var all = Task.WhenAll(tasks);
            if (!all.Wait(Fs01Deadline)) failed = true;
            foreach (var t in tasks.Where(t => t.IsCompletedSuccessfully))
            {
                if (!t.Result.Ok) failed = true;
                foreach (var sha in t.Result.Hits.Keys) { found[sha] = true; todo.Remove(sha); }
            }
        }
        if (!failed) foreach (var sha in todo) found[sha] = false;   // missing in every store read
        return found;
    }

    /// <summary>One batch-check: each sha found as a commit leaves <paramref name="todo"/>. False when the read failed.</summary>
    private static bool Batch(string dir, string? gitDir, List<string> todo, Dictionary<string, bool> found)
    {
        var input = string.Join("\n", todo.Select(s => s + "^{commit}")) + "\n";
        var args = gitDir is null ? new[] { "cat-file", "--batch-check" } : new[] { "--git-dir=" + gitDir, "cat-file", "--batch-check" };
        Git.Result r;
        try { r = Git.ExecInput(dir, GitTime, input, args); }
        catch (Exception e) when (e is not OutOfMemoryException) { return false; }
        if (!r.Ok) return false;
        var lines = r.Stdout!.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
        if (lines.Count != todo.Count) return false;
        var asked = todo.ToList();
        for (var i = 0; i < asked.Count; i++)
        {
            var parts = lines[i].Split(' ');
            if (parts.Length >= 2 && parts[1] == "commit") { found[asked[i]] = true; todo.Remove(asked[i]); }
            else if (!lines[i].EndsWith(" missing", StringComparison.Ordinal) && !lines[i].EndsWith(" ambiguous", StringComparison.Ordinal)) return false;
        }
        return true;
    }

    private static string Ids(IEnumerable<int> ids) => string.Join(",", ids.Distinct().Select(i => i.ToString(CultureInfo.InvariantCulture)));

    private static IReadOnlyList<IReadOnlyDictionary<string, object?>> Read(KorStandardsConnection.Login login, string select)
    {
        try
        {
            using var db = BrainDb.OpenRead(login, snapshot: false, connectTimeoutSeconds: 3);
            return BoardTimeGuard.ReadRows(db, select, 10);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            throw new BoardClose.CouldNotCheck($"{login} read failed: {e.GetType().Name}");
        }
    }

    private static int IdOf(IReadOnlyDictionary<string, object?> row) => Convert.ToInt32(row["Id"], CultureInfo.InvariantCulture);

    public IReadOnlyDictionary<int, BoardClose.RecordState> Records(IReadOnlyList<int> ids) =>
        Read(KorStandardsConnection.Login.Brain, $"SELECT Id, Status, RetiredAtUtc, SupersededBy FROM brain.Memory WHERE Id IN ({Ids(ids)})")
            .ToDictionary(IdOf, r => new BoardClose.RecordState(r["RetiredAtUtc"] is null && r["Status"]?.ToString() != "superseded",
                                                                 r["SupersededBy"] is null ? null : Convert.ToInt32(r["SupersededBy"], CultureInfo.InvariantCulture)));

    public IReadOnlySet<int> Existing(BoardClose.Kind kind, IReadOnlyList<int> ids)
    {
        var table = kind switch
        {
            BoardClose.Kind.Review => "oversight.Review",
            BoardClose.Kind.Row => "oversight.Commitment",
            BoardClose.Kind.Refusal => "oversight.GuardRefusal",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        return Read(KorStandardsConnection.Login.Board, $"SELECT Id FROM {table} WHERE Id IN ({Ids(ids)})").Select(IdOf).ToHashSet();
    }

    public IReadOnlyDictionary<int, string?> StoredEvidence(IReadOnlyList<int> rows) =>
        Read(KorStandardsConnection.Login.Board, $"SELECT Id, Evidence FROM oversight.Commitment WHERE Id IN ({Ids(rows)})")
            .ToDictionary(IdOf, r => r["Evidence"]?.ToString());
}
