using System.Globalization;
using System.Text.Json;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Lanes;

/// <summary>
/// Covers explicit start/exit history and the latest start per (case-sensitive lane name, row), read only from events.
/// Does not observe lanes started by hand without kor lane start: they are invisible. A launcher killed before exit
/// leaves RUNNING forever; show prints age, with no reaping. A brief SHA proves which brief, not that it was read.
/// Same-class miss: a reused name pairs exit with the newest start; an older start without an exit is hidden.
/// </summary>
public sealed class LaneCommand(ILaneStore? store = null, Func<DateTimeOffset>? clock = null)
{
    public const string Help = """
        kor lane start --name L --row N --brief PATH --cwd DIR [--model M]
        kor lane exit --name L --row N --rc RC [--json PATH]
        kor lane show [--row N] [--running]
        Start requires a tracked, committed brief unchanged from HEAD and an existing row that is not done/dropped.
        Writes a gate event and appends Evidence in one Board-login transaction. Exit also records missing starts.
        Exit 0: recorded/show/help; 2: invalid input or uncommitted brief/closed start row; 1: database/I/O/git error.
        Show reads brain.Event, prints age, and does not reap: a launcher killed before exit stays RUNNING forever.
        A lane started by hand without kor lane start is invisible. The brief SHA does not prove the lane read it.
        Same-class miss: a reused name pairs exit with the newest start on that row, hiding an older unexited start.
        """;

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private DateTimeOffset Now => (clock ?? (() => DateTimeOffset.Now))();

    // With an injected store, the caller owns the unit (tests pass OpenRolledBack). Production commits only after
    // the entire operation succeeds, and prints the acknowledgement only after the commit returns.
    private T Use<T>(bool read, Func<ILaneStore, T> work)
    {
        if (store is not null) return work(store);
        if (read) return BrainDb.Read(KorStandardsConnection.Login.Board, db => work(new SqlLaneStore(db)));
        using var own = BrainDb.Open(KorStandardsConnection.Login.Board);
        var result = work(new SqlLaneStore(own));
        own.Commit();
        return result;
    }

    public int Run(string[] args, TextWriter output, TextWriter error, string? session, int callerPid, string machine)
    {
        try
        {
            if (args is ["--help"] or ["start", "--help"] or ["exit", "--help"] or ["show", "--help"])
            { output.WriteLine(Help); return 0; }
            var action = args.FirstOrDefault();
            var allowed = action switch
            {
                "start" => new[] { "--name", "--row", "--brief", "--cwd", "--model" },
                "exit" => new[] { "--name", "--row", "--rc", "--json" },
                "show" => new[] { "--row", "--running" },
                _ => throw new ArgumentException("expected start, exit or show; see kor lane --help")
            };
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 1; i < args.Length; i++)
            {
                var key = args[i];
                if (!allowed.Contains(key) || options.ContainsKey(key)) throw new ArgumentException($"unexpected or repeated option {key}");
                var value = key == "--running" ? "true" : ++i < args.Length && !args[i].StartsWith("--", StringComparison.Ordinal)
                    ? args[i] : throw new ArgumentException($"{key} requires a value");
                if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl)) throw new ArgumentException($"{key} needs a nonempty single-line value");
                options.Add(key, value);
            }
            string Need(string key) => options.TryGetValue(key, out var value) ? value : throw new ArgumentException($"{key} is required");
            int Number(string key) => int.TryParse(Need(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
                ? n : throw new ArgumentException($"{key} must be an integer");
            int? row = options.ContainsKey("--row") ? Number("--row") : null;
            if (row is <= 0) throw new ArgumentException("--row must be positive");
            if (action == "show")
            {
                var lines = Use(true, s => Render(s.ReadEvents(row), options.ContainsKey("--running")));
                foreach (var line in lines) output.WriteLine(line);
                if (lines.Count == 0) output.WriteLine("no lanes" + (options.ContainsKey("--running") ? " running" : ""));
                return 0;
            }
            var name = Need("--name");
            if (name.Length > 200 || name != name.Trim()) throw new ArgumentException("--name must have 1 to 200 characters without surrounding whitespace");
            // Ref is the exact pairing key; never let masking change it silently.
            SecretGuard.Refuse(name, "lane name");
            if (Redact.HasSecretMarker(name)) throw new ArgumentException("lane name contains a secret marker");
            var number = row ?? throw new ArgumentException("--row is required");
            var reference = $"lane {name} row {number}";
            var now = Now;
            if (action == "start")
            {
                var cwd = Path.GetFullPath(Need("--cwd"));
                if (!Directory.Exists(cwd)) throw new ArgumentException("--cwd must be an existing directory");
                var brief = CommittedBrief.Read(Need("--brief"));
                var detail = JsonSerializer.Serialize(new
                {
                    lane = name, row = number, brief, cwd, model = options.GetValueOrDefault("--model"),
                    pid = callerPid, machine, note = session is null ? "launched outside a session" : null
                }, Json);
                var id = Use(false, s =>
                {
                    var state = s.RowState(number);
                    if (state is null || state.Equals("done", StringComparison.OrdinalIgnoreCase) || state.Equals("dropped", StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException($"row {number} does not exist or is done/dropped");
                    return s.Record(new BrainEvent("Framework", "gate", brief.Repo, brief.Commit, reference,
                        "lane-started", detail, "kor lane", session), number,
                        $"{now:HH:mm} lane {name} started from {brief.Repo}:{brief.Path}@{brief.Commit[..7]}");
                });
                output.WriteLine($"LANE STARTED: {name} row {number} event #{id}");
                return 0;
            }
            var rc = Number("--rc");
            var metadata = OutputMetadata(options.GetValueOrDefault("--json"));
            var result = Use(false, s =>
            {
                var exists = s.RowState(number) is not null; // lock also serializes newest-start selection with a new launch
                var started = s.NewestStart(name, number);
                var detail = JsonSerializer.Serialize(new
                {
                    lane = name, row = number, rc, startedEventId = started, output = metadata,
                    note = started is null ? "no start recorded" : null,
                    evidenceNote = exists ? null : "board row missing; event recorded without Evidence"
                }, Json);
                var id = s.Record(new BrainEvent("Framework", "gate", null, null, reference, "lane-exited", detail,
                    "kor lane", session), number, exists ? $"{now:HH:mm} lane {name} exited rc={rc}" : null);
                return (Id: id, Exists: exists);
            });
            output.WriteLine($"LANE EXITED: {name} row {number} event #{result.Id}");
            if (!result.Exists) error.WriteLine($"kor lane: row {number} missing; exit event recorded without Evidence");
            return 0;
        }
        catch (ArgumentException e) { error.WriteLine("kor lane: " + Safe(e.Message)); return 2; }
        catch (Exception e) { error.WriteLine("kor lane: " + Safe(e.Message)); return 1; }
    }

    private static string Safe(string text) => (Redact.Text(SecretGuard.Mask(text)) ?? "error").Replace('\r', ' ').Replace('\n', ' ');

    private sealed record LaneOutput(string Path, long? Size, string? Note);
    private static LaneOutput? OutputMetadata(string? path)
    {
        if (path is null) return null;
        // Output is optional evidence: missing/unreadable output must never discard the exit itself.
        try
        {
            var file = new FileInfo(Path.GetFullPath(path));
            return new(file.FullName, file.Exists ? file.Length : null, file.Exists ? null : "output file missing");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return new(path, null, "output file metadata unavailable"); }
    }

    private sealed record EventDetail(string Lane, int Row, CommittedBrief? Brief, string? Machine, int? Rc, int? StartedEventId);
    private IReadOnlyList<string> Render(IReadOnlyList<StoredEvent> events, bool runningOnly)
    {
        // Build the entire list before printing: a corrupt event is an error, never a successful partial/empty report.
        var parsed = events.Select(e => (Event: e, Detail: JsonSerializer.Deserialize<EventDetail>(e.Detail ?? "", Json)
            ?? throw new InvalidOperationException($"lane event #{e.Id} has no detail"))).ToArray();
        if (parsed.Any(p => string.IsNullOrWhiteSpace(p.Detail.Lane) || p.Detail.Row <= 0))
            throw new InvalidOperationException("lane event has invalid lane/row detail");
        var lines = new List<string>();
        foreach (var group in parsed.GroupBy(p => (p.Detail.Lane, p.Detail.Row)).OrderBy(g => g.Key.Lane, StringComparer.Ordinal).ThenBy(g => g.Key.Row))
        {
            var start = group.Where(p => p.Event.Outcome == "lane-started").OrderByDescending(p => p.Event.Id).FirstOrDefault();
            var exit = group.Where(p => p.Event.Outcome == "lane-exited" && (start.Event is null
                ? p.Detail.StartedEventId is null : p.Detail.StartedEventId == start.Event.Id && p.Event.Id > start.Event.Id))
                .OrderByDescending(p => p.Event.Id).FirstOrDefault();
            if (runningOnly && (start.Event is null || exit.Event is not null)) continue;
            var identity = $"{group.Key.Lane} row {group.Key.Row}";
            if (start.Event is null)
            {
                lines.Add($"{identity} NO START RECORDED exited={exit.Event!.AtUtc:O} rc={exit.Detail.Rc}");
                continue;
            }
            var brief = start.Detail.Brief ?? throw new InvalidOperationException($"lane start #{start.Event.Id} has no brief");
            if (brief.Commit.Length != 40) throw new InvalidOperationException($"lane start #{start.Event.Id} has an invalid commit");
            var age = Math.Max(0, (long)(Now - start.Event.AtUtc).TotalMinutes);
            lines.Add($"{identity} started={start.Event.AtUtc:O} brief={brief.Repo}:{brief.Path}@{brief.Commit[..7]} machine={start.Detail.Machine} "
                + (exit.Event is null ? $"RUNNING age={age}m" : $"exited={exit.Event.AtUtc:O} rc={exit.Detail.Rc}"));
        }
        return lines;
    }
}
