using System.Globalization;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.Board;

/// <summary>
/// The live lookups of <see cref="BoardClose"/>'s pointer check. Commits: ONE <c>git cat-file --batch-check</c> per object
/// store (row 9605's form) - the checkout of the repo the clause names, then every other KOR checkout under
/// <see cref="Root"/>, then (only for shas still unfound) every bare repo under \\KOR-FS01\git in parallel, held to one 5 s
/// deadline (about 1.6 s each, 27 Dec), the checkouts too in parallel under 3 s - kor enforce's hook line has 15 s;
/// "missing" in every store read = does not exist; a store that failed or timed out while a sha is still unfound = could not
/// check. Records: brain.Memory as korbrain_app; Review / Commitment / GuardRefusal ids and stored Evidence: oversight.* as the
/// Board login - each a read-only, rolled-back unit of work, 3 s to connect, 10 s a command; a SQL fault = could not check.
/// </summary>
public sealed class BoardCloseResolver : BoardClose.IResolver
{
    public const string Root = @"C:\VIsual Studio Projects";
    public const string Fs01Git = @"\\KOR-FS01\git";
    private static readonly TimeSpan GitTime = TimeSpan.FromSeconds(5);

    private readonly string _root;
    private readonly string? _fs01;
    private readonly TimeSpan _localDeadline, _fs01Deadline;

    /// <param name="root">where the KOR checkouts sit side by side</param>
    /// <param name="fs01">the fs01 bare-repo folder; null reads no fs01 store</param>
    /// <param name="localDeadline">all local checkouts, read in parallel (default 3 s)</param>
    /// <param name="fs01Deadline">all fs01 bare repos and their listing, in parallel (default 5 s): with the local 3 s the
    /// git part never passes 8 s of kor enforce's 15 s hook line (review row 7270)</param>
    public BoardCloseResolver(string root = Root, string? fs01 = Fs01Git, TimeSpan? localDeadline = null, TimeSpan? fs01Deadline = null)
    {
        _root = root;
        _fs01 = fs01;
        _localDeadline = localDeadline ?? TimeSpan.FromSeconds(3);
        _fs01Deadline = fs01Deadline ?? TimeSpan.FromSeconds(5);
    }

    /// <summary>A sha is true when some store holds it as a commit, false when every store read answered "missing", and
    /// absent (could not check) when a store failed, ran out of time, or answered "ambiguous" (a short sha naming several
    /// objects: give a longer one) - never "does not exist" on those.</summary>
    public IReadOnlyDictionary<string, bool> Commits(IReadOnlyList<(string Sha, string? Repo)> shas)
    {
        var found = new Dictionary<string, bool>(StringComparer.Ordinal);
        var todo = shas.Select(s => s.Sha).Distinct().ToList();
        var unsure = new HashSet<string>(StringComparer.Ordinal);
        var failed = false;
        var local = new List<string>();
        foreach (var repo in shas.Select(s => s.Repo).Where(r => r is not null).Distinct().Concat(BoardClose.Repos))
        {
            var dir = Path.Combine(_root, repo!);
            if (!local.Contains(dir, StringComparer.OrdinalIgnoreCase) && (Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git"))))
                local.Add(dir);
        }
        failed |= !Stage(() => local.Select(d => (d, (string?)null)).ToList(), _localDeadline, todo, found, unsure);
        if (todo.Count > 0 && _fs01 is not null)
            failed |= !Stage(() => Directory.EnumerateDirectories(_fs01, "*.git").Select(g => (Path.GetTempPath(), (string?)g)).ToList(),
                             _fs01Deadline, todo, found, unsure);
        if (!failed) foreach (var sha in todo.Where(s => !unsure.Contains(s))) found[sha] = false;   // missing in every store read
        return found;
    }

    /// <summary>The stores <paramref name="stores"/> lists, each one batch-check, in parallel, all (the listing included) held
    /// to <paramref name="deadline"/>. Every store that answered in time counts, even when another misses the deadline (review
    /// row 7274: a commit found in the named checkout was lost to one slow store). False when the listing or any store failed
    /// or did not finish in time.</summary>
    private static bool Stage(Func<List<(string Dir, string? GitDir)>> stores, TimeSpan deadline, List<string> todo,
                              Dictionary<string, bool> found, HashSet<string> unsure)
    {
        var asked = todo.ToList();
        var answers = new System.Collections.Concurrent.ConcurrentQueue<(bool Ok, List<string> Hits, List<string> Ambiguous)>();
        var work = Task.Run(() =>
        {
            var tasks = stores().Select(s => Task.Run(() => answers.Enqueue(Batch(s.Dir, s.GitDir, asked)))).ToArray();
            Task.WaitAll(tasks);
        });
        var ok = true;
        try { ok = work.Wait(deadline); }
        catch (AggregateException) { ok = false; }   // the listing failed (fs01 not reachable)
        var answered = answers.ToArray();
        foreach (var (readOk, hits, _) in answered)
        {
            ok &= readOk;
            foreach (var sha in hits) { found[sha] = true; todo.Remove(sha); unsure.Remove(sha); }
        }
        foreach (var sha in answered.SelectMany(a => a.Ambiguous).Where(s => !found.ContainsKey(s))) unsure.Add(sha);
        return ok;
    }

    /// <summary>One batch-check: (read ok, the shas found as commits, the shas git called ambiguous).</summary>
    private static (bool Ok, List<string> Hits, List<string> Ambiguous) Batch(string dir, string? gitDir, List<string> asked)
    {
        var hits = new List<string>();
        var ambiguous = new List<string>();
        var input = string.Join("\n", asked.Select(s => s + "^{commit}")) + "\n";
        var args = gitDir is null ? new[] { "cat-file", "--batch-check" } : new[] { "--git-dir=" + gitDir, "cat-file", "--batch-check" };
        Git.Result r;
        try { r = Git.ExecInput(dir, GitTime, input, args); }
        catch (Exception e) when (e is not OutOfMemoryException) { return (false, hits, ambiguous); }
        if (!r.Ok) return (false, hits, ambiguous);
        var lines = r.Stdout!.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
        if (lines.Count != asked.Count) return (false, hits, ambiguous);
        for (var i = 0; i < asked.Count; i++)
        {
            var parts = lines[i].Split(' ');
            if (parts.Length >= 2 && parts[1] == "commit") hits.Add(asked[i]);
            else if (lines[i].EndsWith(" ambiguous", StringComparison.Ordinal)) ambiguous.Add(asked[i]);
            else if (!lines[i].EndsWith(" missing", StringComparison.Ordinal)) return (false, hits, ambiguous);
        }
        return (true, hits, ambiguous);
    }

    private static string Ids(IEnumerable<int> ids) => string.Join(",", ids.Distinct().Select(i => i.ToString(CultureInfo.InvariantCulture)));

    private static IReadOnlyList<IReadOnlyDictionary<string, object?>> Read(KorStandardsConnection.Login login, string select)
    {
        try
        {
            using var db = BrainDb.OpenRead(login, snapshot: false, connectTimeoutSeconds: 3);
            return BoardEvidenceStore.ReadRows(db, select);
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
