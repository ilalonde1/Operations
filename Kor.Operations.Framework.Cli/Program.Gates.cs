using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Enroll;
using Kor.Operations.Framework.Gates;
using Kor.Operations.Framework.Launch;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// <c>kor gates [--repo R] [--days N] [--root D] [--text]</c> (Framework row 9657, IAN'S PLAN step 6 first piece): every gate
/// from five sources - each enrolled repo's .claude/settings.json hooks and git hooks (<see cref="EnrollCheck.Repos"/>, under
/// --root, default <see cref="LaunchMenu.DefaultRoot"/>), brain.vw_LiveCheck (Brain login), the guard-name constants compiled
/// into this kor, and oversight.GuardRefusal over the last N days (Board login; one SNAPSHOT read, never committed) - joined
/// by <see cref="GateList.Build"/>. With the 7-day default and no --repo it also checks its own counts against
/// oversight.vw_GuardWeek (<see cref="GuardLog.Week"/>, the board's query). Read-only: it writes nothing anywhere.
/// JSON by default; --text prints the table. A repo folder that is absent is said in the sources, never skipped silently.
/// </summary>
public static partial class Program
{
    private static int GatesVerb(Options o, TextWriter output, BrainDb? db, BrainDb? board)
    {
        var days = o.Get("--days") is null ? 7
            : o.Int("--days") is int n && n > 0 ? n : throw new ArgumentException($"--days takes a whole number above 0, not '{o.Get("--days")}'");
        string? repo = null;
        if (o.Get("--repo") is { } given)
            repo = EnrollCheck.Repos.FirstOrDefault(r => r.Folder.Equals(given, StringComparison.OrdinalIgnoreCase))?.Folder
                   ?? throw new ArgumentException($"--repo is one of {string.Join(", ", EnrollCheck.Repos.Select(r => r.Folder))}, not '{given}'");
        var root = o.Get("--root") ?? LaunchMenu.DefaultRoot;

        var (repos, dirs, hooks, absent) = ReadWiring(root);
        var scripts = new Dictionary<string, IReadOnlyList<string>?>(StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<string>? Names(string path)
        {
            if (!scripts.TryGetValue(path, out var v))
                scripts[path] = v = File.Exists(path) ? GateCatalog.ScriptGuardNames(File.ReadAllText(path)) : null;
            return v;
        }

        var checks = (db is not null ? CheckStore.Live(db) : BrainDb.Read(KorStandardsConnection.Login.Brain, CheckStore.Live)).Select(s => s.Check).ToList();
        var now = DateTimeOffset.UtcNow;
        var since = GuardLog.WindowStart(now, days);
        var weekly = days == 7 && repo is null;
        (IReadOnlyList<RefusalRow> Rows, IReadOnlySet<string> Ever, IReadOnlyList<GuardWeekRow>? Week) ReadLog(BrainDb b) =>
            (GuardLog.Since(b, since), GuardLog.NamesEver(b), weekly ? GuardLog.Week(b, wrongOnly: false) : null);
        var log = board is not null ? ReadLog(board) : BrainDb.Read(KorStandardsConnection.Login.Board, ReadLog);
        var compiled = GateCatalog.Compiled(typeof(CheckStore).Assembly, typeof(Program).Assembly);

        var report = GateList.Build(new GateInputs(repos, hooks, Names, dirs, checks, compiled, log.Rows, log.Ever, since, days, repo));
        var extra = new List<string>();
        if (absent.Count > 0) extra.Add($"absent under {root}: {string.Join(", ", absent)} (their hooks were not read)");
        if (log.Week is not null) extra.Add(GateList.WeekAgreement(log.Week, log.Rows, since));
        if (o.Get("--text") is not null) foreach (var l in GateList.Text(report, extra)) output.WriteLine(l);
        else output.WriteLine(GateList.Json(report, extra));
        return 0;
    }

    /// <summary>The enrolled repos found under <paramref name="root"/>, their folders, every settings and git hook line, and
    /// the repos that are absent. A settings file that is not JSON throws (named), never read as "no hooks".</summary>
    internal static (List<string> Repos, Dictionary<string, string> Dirs, List<HookLine> Hooks, List<string> Absent) ReadWiring(string root)
    {
        var repos = new List<string>();
        var dirs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var hooks = new List<HookLine>();
        var absent = new List<string>();
        foreach (var r in EnrollCheck.Repos)
        {
            var dir = Path.Combine(root, r.Folder);
            if (!Directory.Exists(dir)) { absent.Add(r.Folder); continue; }
            repos.Add(r.Folder);
            dirs[r.Folder] = dir;
            var settings = Path.Combine(dir, ".claude", "settings.json");
            try { hooks.AddRange(GateCatalog.SettingsHooks(r.Folder, File.Exists(settings) ? File.ReadAllText(settings) : null)); }
            catch (System.Text.Json.JsonException e) { throw new InvalidOperationException($"{settings} is not JSON: {e.Message}", e); }
            var hooksDir = EnrollCheck.HooksDir(dir);
            if (hooksDir is not null && Directory.Exists(hooksDir))
                hooks.AddRange(GateCatalog.GitHooks(r.Folder, Directory.EnumerateFiles(hooksDir)
                    .Where(f => GateCatalog.GitHookNames.Contains(Path.GetFileName(f)))
                    .Select(f => (Path.GetFileName(f), File.ReadAllText(f)))));
        }
        return (repos, dirs, hooks, absent);
    }
}
