using System.Diagnostics;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Records;

namespace Kor.Operations.Framework.Start;

public sealed record BoardWaitTarget(int? RowId, string? Repo = null, string? Sha = null, string? Ref = null);
public sealed record BoardWait(int Id, string? Prose, bool Met, IReadOnlyList<string> Evidence, IReadOnlyList<string> Unknown);

/// <summary>
/// Rechecks literal row references and git:repo:sha@ref in BlockedOn only; every named target must be met. Reads the
/// referenced rows together on the board's existing connection; git uses Freshness's RepoLocator and Git.Exec's
/// timeout/exit distinction (as CopiesCheck does). No owner-to-repo map exists: a repo is mandatory, never guessed.
/// Does NOT interpret prose, waits in What/Budget (1793's "Next after row 1569"), or whether a closed row delivered.
/// Same-class miss: "with row 8519" can be incidental rather than a dependency, yet a closed 8519 triggers the hint.
/// These are review hints, never state changes. Unknown checks are visible and never counted as unblocked.
/// </summary>
public static partial class BoardWaits
{
    [GeneratedRegex(@"\brows?\s+#?(?<id>[0-9]{3,})(?!\w)(?:\s*(?:and\s+|[,/&]\s*)#?(?<id>[0-9]{3,})(?!\w))*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RowPattern();

    [GeneratedRegex(@"\bgit:(?<repo>[A-Za-z0-9_][A-Za-z0-9_.-]*):(?<sha>[0-9a-fA-F]{7,40})@(?<ref>[^\s,;)\]]+)", RegexOptions.CultureInvariant)]
    private static partial Regex GitPattern();

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_./-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex RefPattern();

    /// <summary>Literal mentions, including "with row N"; list separators and, comma, slash and ampersand. No self edge.</summary>
    public static IReadOnlyList<BoardWaitTarget> Parse(string? text, int self)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<BoardWaitTarget>();
        var targets = new List<BoardWaitTarget>();
        foreach (Match match in RowPattern().Matches(text))
        {
            if (!int.TryParse(match.Groups["id"].Captures[0].Value, out _)) continue;
            foreach (System.Text.RegularExpressions.Capture capture in match.Groups["id"].Captures)
                if (int.TryParse(capture.Value, out var id) && id != self)
                    targets.Add(new BoardWaitTarget(id));
        }
        foreach (Match match in GitPattern().Matches(text))
        {
            var repo = match.Groups["repo"].Value;
            var reference = match.Groups["ref"].Value;
            if (!RefPattern().IsMatch(reference) || reference.Contains("..", StringComparison.Ordinal) ||
                reference.Contains("//", StringComparison.Ordinal) || reference.EndsWith('/') || reference.EndsWith('.') ||
                reference.Split('/').Any(p => p.StartsWith('.') || p.EndsWith(".lock", StringComparison.Ordinal))) continue;
            targets.Add(new BoardWaitTarget(null, repo, match.Groups["sha"].Value.ToLowerInvariant(), reference));
        }
        return targets.Distinct().ToArray();
    }

    /// <summary>Read-only, one WHERE Id IN SELECT, only Id/State/ClosedAtUtc; no target's Owner or What is read.</summary>
    internal static BoardState Read(BrainDb db, BoardState state, Func<TimeSpan> remaining, string? fromDir)
    {
        var parsed = state.Rows.Select(r => (Row: r, Targets: Parse(r.BlockedOn, r.Id))).ToArray();
        var ids = parsed.SelectMany(p => p.Targets).Where(t => t.RowId.HasValue).Select(t => t.RowId!.Value).Distinct().ToArray();
        var rows = new Dictionary<int, (string State, string? Date)>();
        string? rowError = null;
        if (ids.Length > 0)
        {
            var left = remaining();
            if (left < TimeSpan.FromSeconds(1)) rowError = "deadline reached";
            else
            {
                try
                {
                    // Ids are parsed Int32s, rendered invariantly: no raw BlockedOn text enters SQL; no parameter-count cap.
                    using var c = db.Command("SELECT Id, State, CONVERT(nvarchar(10), ClosedAtUtc, 23) " +
                        "FROM oversight.Commitment WHERE Id IN (" + string.Join(",", ids.Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture))) + ")",
                        Math.Max(1, (int)Math.Floor(left.TotalSeconds)));
                    using var r = c.ExecuteReader();
                    while (r.Read()) rows[r.GetInt32(0)] = (r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2));
                }
                catch (Exception e) when (e is not OutOfMemoryException && !BrainDb.IsSnapshotRefused(e) && !BrainDb.IsDeadlock(e))
                {
                    // Do not leak SQL diagnostics (or another owner's text) into the tag-only board.
                    rowError = "row read failed";
                }
            }
        }
        // FreshnessReport.RepoDirs is an output of record freshness, not a shared map. Populate the same repo-leaf map
        // through its existing resolver; never run record freshness (which can write), and never resolve without a target.
        var dirs = new Dictionary<string, string>(StringComparer.Ordinal);
        var repoErrors = new Dictionary<string, string>(StringComparer.Ordinal);
        string? discoveryError = null;
        string? Top(string path)
        {
            if (Git.RepositoryFiles(path) is { } files) return files.Top;
            var left = remaining();
            if (left < TimeSpan.FromMilliseconds(50)) return null;
            var read = Git.Exec(path, left < TimeSpan.FromSeconds(1) ? left : TimeSpan.FromSeconds(1),
                                "rev-parse", "--show-toplevel");
            if (!read.Ok)
            {
                discoveryError = read.Expired ? "repo discovery timeout" : read.ExitCode is null
                    ? "repo discovery: git did not run" : $"repo discovery exit {read.ExitCode}";
                return null;
            }
            var top = read.Stdout!.Trim();
            return string.IsNullOrEmpty(top) ? null : top;
        }
        foreach (var repo in parsed.SelectMany(p => p.Targets).Select(t => t.Repo).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            if (remaining() < TimeSpan.FromMilliseconds(50)) break;
            discoveryError = null;
            if (RepoLocator.Find(repo, fromDir, Top) is { } dir) dirs[repo] = dir;
            else repoErrors[repo] = discoveryError ?? "repo not found";
        }
        return Evaluate(state, parsed, rows, dirs, remaining, rowError, repoErrors);
    }

    /// <summary>Evaluation over supplied row states/repo directories; the only effect is bounded, requested git reads.</summary>
    public static BoardState Check(BoardState state, IReadOnlyDictionary<int, (string State, string? Date)> rows,
                                   IReadOnlyDictionary<string, string> repoDirs, TimeSpan budget)
    {
        var clock = Stopwatch.StartNew();
        return Evaluate(state, state.Rows.Select(r => (Row: r, Targets: Parse(r.BlockedOn, r.Id))).ToArray(),
                        rows, repoDirs, () => budget - clock.Elapsed, null);
    }

    private static BoardState Evaluate(BoardState state, IEnumerable<(BoardRow Row, IReadOnlyList<BoardWaitTarget> Targets)> parsed,
        IReadOnlyDictionary<int, (string State, string? Date)> rows, IReadOnlyDictionary<string, string> repoDirs,
        Func<TimeSpan> remaining, string? rowError, IReadOnlyDictionary<string, string>? repoErrors = null)
    {
        var waits = new List<BoardWait>();
        var gitResults = new Dictionary<BoardWaitTarget, (bool Met, string? Error)>();
        foreach (var (row, targets) in parsed)
        {
            if (string.IsNullOrWhiteSpace(row.BlockedOn)) continue;
            if (targets.Count == 0)
            {
                waits.Add(new BoardWait(row.Id, row.BlockedOn, false, Array.Empty<string>(), Array.Empty<string>()));
                continue;
            }
            var allMet = true;
            var evidence = new List<string>();
            var unknown = new List<string>();
            foreach (var target in targets)
            {
                if (target.RowId is { } id)
                {
                    if (rowError is not null || !rows.TryGetValue(id, out var found))
                    {
                        allMet = false;
                        unknown.Add($"row {id}: could not check - {rowError ?? "not found"}");
                    }
                    else if (found.State is "done" or "dropped")
                        evidence.Add($"row {id} ({id} {found.State} {found.Date ?? "date unknown"})");
                    else allMet = false;
                }
                else
                {
                    if (!gitResults.TryGetValue(target, out var result))
                    {
                        var left = remaining();
                        if (left < TimeSpan.FromMilliseconds(50)) result = (false, "deadline reached");
                        else if (!repoDirs.TryGetValue(target.Repo!, out var dir))
                            result = (false, repoErrors?.GetValueOrDefault(target.Repo!) ?? "repo not found");
                        else
                        {
                            var read = Git.Exec(dir, left < TimeSpan.FromSeconds(1) ? left : TimeSpan.FromSeconds(1),
                                                "merge-base", "--is-ancestor", target.Sha!, target.Ref!);
                            result = read switch
                            {
                                { Expired: true } => (false, "timeout"),
                                { ExitCode: 0 } => (true, null),
                                { ExitCode: 1 } => (false, null),
                                { ExitCode: null } => (false, "git did not run"),
                                _ => (false, $"exit {read.ExitCode}"),
                            };
                        }
                        gitResults[target] = result;
                    }
                    allMet &= result.Met;
                    if (result.Error is { } error) unknown.Add($"git: could not check - {error}");
                    else if (result.Met) evidence.Add($"git:{target.Repo}:{target.Sha}@{target.Ref} (ancestor)");
                }
            }
            waits.Add(new BoardWait(row.Id, null, allMet, evidence, unknown));
        }
        return state with { Waits = waits };
    }

    /// <summary>The two blocks together share OwedMax; omitted entries are counted, never silently cut mid-row.</summary>
    internal static string Render(IReadOnlyList<BoardWait> waits, bool compact)
    {
        var met = waits.Where(w => w.Met).ToArray();
        var unknown = waits.Where(w => w.Unknown.Count > 0).ToArray();
        var prose = waits.Where(w => w.Prose is not null).ToArray();
        var first = $"UNBLOCKED ({met.Length}):" + (compact ? "" : " a row this board waits on is done - start it or rewrite its blocked-on");
        var second = $"WAIT AS PROSE ({prose.Length}):" + (compact ? "" : " blocked on text nothing can check - rewrite it as row N or git:<repo>:<sha>@<ref>");
        var firstLines = new List<string>();
        if (compact) firstLines.AddRange(met.Select(w => $"  {w.Id}"));
        else firstLines.AddRange(met.Select(w => $"  row {w.Id} waits on " + string.Join(" and ", w.Evidence)));
        // An unknown is attached to its row under UNBLOCKED, but is explicitly unconfirmed and excluded from the count.
        firstLines.AddRange(unknown.Select(w => $"  row {w.Id} (" + string.Join("; ", w.Unknown) + ") - unblocked NOT confirmed"));
        var secondLines = compact
            ? prose.Select(w => $"  {w.Id}").ToArray()
            : prose.Select(w => $"  row {w.Id} {Clip(w.Prose!)}").ToArray();
        var room = BoardRender.OwedMax - PyText.Len(first) - PyText.Len(second) - 1;
        // Each side reserves half; unused room from the first is available to the second.
        var a = Capped(firstLines, room / 2, unknown.Length);
        var b = Capped(secondLines, room - PyText.Len(a), 0);
        return first + a + "\n" + second + b;
    }

    private static string Clip(string text)
    {
        text = PyText.Squash(text);
        return PyText.Len(text) <= 80 ? text : PyText.Head(text, 80) + "...";
    }

    private static string Capped(IReadOnlyList<string> lines, int room, int unknown)
    {
        var output = "";
        for (var i = 0; i < lines.Count; i++)
        {
            var note = $"\n  ... +{lines.Count - i} more entries ({unknown} could-not-check rows in this block); see board rows below";
            if (PyText.Len(output) + 1 + PyText.Len(lines[i]) + (i == lines.Count - 1 ? 0 : PyText.Len(note)) > room)
                return output + note;
            output += "\n" + lines[i];
        }
        return output;
    }
}
