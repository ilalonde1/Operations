using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

/// <summary>A process as the W8 snapshot sees it (Win32_Process): id, name, command line, UTC creation time (null = unknown).</summary>
public sealed record Proc(string Pid, string Name, string Line, string? Created);

public static partial class BashGuard
{
    // ---- W8: the tree a build is for is busy -----------------------------------------------------------------------------

    private static readonly string[] BusyNames = { "testhost.exe", "dotnet.exe" };
    private static readonly Regex BusyDotnet = new(@"\b(?:test|build|publish|vstest\.console\.dll)\b", I, Rx);
    private static readonly Regex LeadingCd = new(@"\A\s*(?:cd|Set-Location|sl|pushd)\s+(?:-Path\s+)?(?:""([^""]+)""|'([^']+)'|([^\s;&]+))\s*(?:&&|;)", I, Rx);
    private static readonly Regex BuildPath = new(@"dotnet(?:\.exe)?\s+(?:build|test|publish)\s+(?:""([^""]+)""|'([^']+)'|([^\s;&|-][^\s;&|]*))", I, Rx);

    /// <summary>
    /// KEPT WHOLE (W8, 19 Nov; 18 of 18 right on 21 Nov, 26 unjudged since). CHECKS: a dotnet build|test|publish in command
    /// position; the tree it is FOR (the project path it names, else a leading cd, else the hook's cwd, walked up to its git
    /// root - a worktree's .git file counts); refuses while a testhost.exe, or a dotnet build/test/publish (not an MSBuild node),
    /// whose command line names that root and one of the tree's own project folders is alive, or KOR.Drafter's test slot file
    /// is held. The refusal names each run's owner session and promised end from the run records (<see cref="RunRecords"/>).
    /// DOES NOT: see an MSBuild node-reuse server, a build run by path through a variable, or another session's EDITS in the
    /// same tree. SAME-CLASS MISS: a second session editing files where a first one builds - nothing here sees it.
    /// </summary>
    internal static Refusal? TreeBusy(string command, Shell shell, List<Piece> pieces, Context ctx)
    {
        if (!pieces.Any(p => IsDotnet(p.Head, out _))) return null;
        var root = BuildRoot(command, shell, ctx.Cwd);
        if (root is null) return null;
        var owners = new List<string>();
        var why = BusyIn(root, ctx.Runs, owners);
        if (why.Count == 0) return null;
        var reason = $"W8: the tree you are building ({root}) is busy - a build or test from it is still running and holds its output lock " +
                     "(this would fail with MSB3027, or test the wrong binaries). It may be ANOTHER session's: do not kill it; ask that " +
                     "session (ListAgents / SendMessage) or wait. " + string.Join(" | ", why);
        return Refuse(reason, "owner session " + string.Join(", ", (owners.Count > 0 ? owners : new List<string> { "unknown" }).Distinct()) + "; " + command);
    }

    /// <summary>The git root (lower case, backslashes) of the tree this build is FOR.</summary>
    internal static string? BuildRoot(string command, Shell shell, string? cwd)
    {
        var cmd = LiteralBuildPaths(command);
        var b = cwd ?? Environment.CurrentDirectory;
        if (LeadingCd.Match(cmd) is { Success: true } cd) b = Combine(b, Win(First(cd)));
        if (BuildPath.Match(cmd) is { Success: true } m)
        {
            var p = Win(First(m));
            return LowerRoot(Combine(b, p)) ?? LowerRoot(b);
        }
        return LowerRoot(b);
    }

    private static string First(Match m) => m.Groups.Values.Skip(1).First(g => g.Success).Value;

    private static string Combine(string b, string p)
    {
        try { return Path.GetFullPath(Path.Combine(Win(b), p)); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return p; }
    }

    private static string? LowerRoot(string p) => GitRoot(p)?.ToLowerInvariant().Replace('/', '\\').TrimEnd('\\');

    /// <summary>Leading PowerShell literal path assignments ($op = "C:\x";) substituted into double-quoted text (6 Nov L1216).</summary>
    internal static string LiteralBuildPaths(string cmd)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var rest = cmd;
        var assignment = new Regex(@"\A\s*\$([\w]+)\s*=\s*([""'])(.*?)\2\s*;", RegexOptions.Singleline, Rx);
        Match m;
        while ((m = assignment.Match(rest)).Success)
        {
            var value = m.Groups[3].Value;
            if (!value.Any(c => c is '$' or '`' or '\r' or '\n') && Path.IsPathFullyQualified(Win(value))) values[m.Groups[1].Value] = value;
            else values.Remove(m.Groups[1].Value);
            rest = rest[m.Length..];
        }
        return Regex.Replace(rest, @"""[^""\n]*""", q => Regex.Replace(q.Value, @"\$(\w+)", v => values.TryGetValue(v.Groups[1].Value, out var x) ? x : v.Value, RegexOptions.None, Rx), RegexOptions.None, Rx);
    }

    /// <summary>W8's lock scope: the tree's own build/test processes (a suite copy inside the tree takes no lock).</summary>
    internal static List<Proc> BusyProcesses(string? root, IReadOnlyList<Proc>? snapshot)
    {
        var busy = new List<Proc>();
        if (root is null || snapshot is null) return busy;
        foreach (var p in snapshot)
        {
            var text = (p.Line ?? "").ToLowerInvariant().Replace('/', '\\');
            if (!BusyNames.Contains(p.Name.ToLowerInvariant()) || !text.Contains(root + "\\", StringComparison.Ordinal)) continue;
            var after = text[(text.IndexOf(root + "\\", StringComparison.Ordinal) + root.Length + 1)..];
            var first = Regex.Match(after, @"[^\\""\s]+", RegexOptions.None, Rx).Value;
            bool own;
            try { own = first.Length > 0 && Directory.EnumerateFiles(Path.Combine(root, first)).Any(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { own = false; }
            if (!own) continue;
            if (p.Name.Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase) && (text.Contains("/nodemode", StringComparison.Ordinal) || !BusyDotnet.IsMatch(text))) continue;
            busy.Add(p);
        }
        return busy;
    }

    internal static List<string> BusyIn(string? root, RunRecords? runs, List<string>? owners = null)
    {
        var why = new List<string>();
        if (root is null) return why;
        foreach (var p in BusyProcesses(root, runs is not null ? runs.Snapshot() : Processes()))
        {
            var owner = runs is not null ? runs.Describe(p, root, owners) : "owner unknown (started before run records, or outside a guarded session)";
            why.Add($"pid {p.Pid} {p.Name}: {Clip160(p.Line)}; {owner}");
        }
        var slot = Environment.GetEnvironmentVariable("KOR_GUARD_SLOT") is { Length: > 0 } s ? s
            : Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "", "Temp", "kor-drafter-testslot.txt");
        if (Path.GetFileName(root) == "kor.drafter" && File.Exists(slot))
        {
            try { why.Add("KOR.Drafter test slot held: " + Clip160(File.ReadAllText(slot).Trim())); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return why;
    }

    private static string Clip160(string? s) => s is null ? "" : s.Length <= 160 ? s : s[..160];

    /// <summary>The testhost/dotnet processes, or null when the snapshot is unavailable. KOR_GUARD_PROCS = a JSON file of
    /// [pid, name, line(, created)] rows stands in (tests, replay).</summary>
    public static IReadOnlyList<Proc>? Processes()
    {
        if (Environment.GetEnvironmentVariable("KOR_GUARD_PROCS") is { Length: > 0 } fake)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(fake));
                return doc.RootElement.EnumerateArray().Select(r => r.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Null ? null : x.ToString()).ToList())
                          .Select(r => new Proc(r[0] ?? "", r[1] ?? "", r[2] ?? "", r.Count > 3 ? r[3] : null)).ToList();
            }
            catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or ArgumentOutOfRangeException or UnauthorizedAccessException) { return null; }
        }
        try
        {
            var psi = new ProcessStartInfo("powershell", new[] { "-NoProfile", "-NonInteractive", "-Command",
                "@(Get-CimInstance Win32_Process -Filter \"Name='testhost.exe' OR Name='dotnet.exe'\" | " +
                "Select-Object ProcessId,Name,CommandLine,@{Name='CreationDate';Expression={" +
                "if ($_.CreationDate) {$_.CreationDate.ToUniversalTime().ToString('o')}}}) | ConvertTo-Json -Compress -Depth 2" })
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            using var proc = System.Diagnostics.Process.Start(psi)!;
            var outTask = proc.StandardOutput.ReadToEndAsync();
            _ = proc.StandardError.ReadToEndAsync();
            // 10 s, not the Python's 15: kor enforce's hook timeout is 15 s (the Python hook had 20), and a hook that times
            // out allows - better a snapshot that fails (no evidence, W8 allows and says nothing) inside the budget
            if (!proc.WaitForExit(10000)) { try { proc.Kill(true); } catch (InvalidOperationException) { } return null; }
            if (proc.ExitCode != 0) return null;
            return ParseProcs(outTask.Result.Trim());
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or JsonException or IOException) { return null; }
    }

    /// <summary>ConvertTo-Json output: an array, or (one process) a lone object. Malformed = no evidence (throws JsonException).</summary>
    internal static List<Proc> ParseProcs(string json)
    {
        if (json.Length == 0) return new List<Proc>();
        using var doc = JsonDocument.Parse(json);
        var items = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList()
                  : doc.RootElement.ValueKind == JsonValueKind.Object ? new List<JsonElement> { doc.RootElement } : new List<JsonElement>();
        string? S(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : null;
        return items.Where(e => e.ValueKind == JsonValueKind.Object)
                    .Select(e => new Proc(S(e, "ProcessId") ?? "", S(e, "Name") ?? "", S(e, "CommandLine") ?? "", S(e, "CreationDate"))).ToList();
    }

    // ---- rule 7's description fill (not a refusal) -----------------------------------------------------------------------

    public const int LongTimeoutMs = 120_000;
    internal static readonly Regex DurationFirst = new(@"\A\s*~?\s*\d+(?:\s*(?:-|–|to)\s*\d+)?\s*(?:s|sec|secs|seconds|m|min|mins|minutes|h|hr|hours)\b", I, Rx);

    /// <summary>
    /// Rule 7 since 19 Nov (Ian "Go", Framework plan step 3): a call asking for more than two minutes whose description does not
    /// open with a duration gets "up to N min: " (N = the timeout rounded up, a ceiling, not a guess) - the WHOLE tool_input
    /// with only the description changed, for updatedInput. Null = nothing to fill. As claude_bash_guard.py did: the timeout must
    /// be a JSON number; an empty or missing description becomes "command".
    /// </summary>
    public static JsonObject? DescriptionFill(JsonElement toolInput)
    {
        if (toolInput.ValueKind != JsonValueKind.Object || !toolInput.TryGetProperty("timeout", out var t) || t.ValueKind != JsonValueKind.Number) return null;
        var timeout = t.GetDouble();
        if (!(timeout > LongTimeoutMs) || double.IsInfinity(timeout)) return null;
        var desc = toolInput.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() ?? "" : "";
        // a description already opening "up to N min:" is not filled again (the Python filled its own prefix a second time:
        // "up to 10 min: up to 10 min: ...", seen 14 Dec on this port's own suite run)
        if (DurationFirst.IsMatch(desc) || Regex.IsMatch(desc, @"\A\s*up to \d+ min:", RegexOptions.IgnoreCase)) return null;
        var whole = (long)Math.Truncate(timeout);
        var minutes = (whole + 59_999) / 60_000;
        var o = JsonNode.Parse(toolInput.GetRawText())!.AsObject();
        o["description"] = $"up to {minutes} min: {(desc.Length > 0 ? desc : "command")}";
        return o;
    }

    // ---- the discard rule's "the session's own" -------------------------------------------------------------------------

    /// <summary>What this session edited before the current call, read from its own transcript (null = unreadable).</summary>
    internal sealed class Own
    {
        public readonly List<string> Files = new();
        public readonly List<string> Writes = new();

        public bool Contains(string path, string? root, string? dir)
        {
            var p = Norm(path);
            var full = Norm(Combine(dir ?? root ?? "C:/", Win(path)));
            if (Files.Any(f => f == full || f.EndsWith("/" + p.TrimStart('.', '/'), StringComparison.Ordinal))) return true;
            return Writes.Any(w => w.Contains(p.TrimStart('.', '/'), StringComparison.Ordinal));
        }

        internal static string Norm(string s) => s.Replace('\\', '/').ToLowerInvariant();
    }

    private static readonly Regex WriteMarker = new(
        @"\bsed\s+(?:-\w+\s+)*-i|Set-Content|Out-File|Add-Content|(?<![\d&<-])>{1,2}\s*[^\s&]|\bcp\s|\bmv\s|Copy-Item|Move-Item|\bgit\s+(?:apply|am|stash\s+(?:pop|apply)|cherry-pick|merge|checkout\s+[^-\s]\S*\s+--)|\bpatch\b",
        I, Rx);

    internal static Own? OwnPaths(string? transcript, string command)
    {
        if (string.IsNullOrEmpty(transcript) || !File.Exists(transcript)) return null;
        var own = new Own();
        var writeIds = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            using var fs = new FileStream(transcript, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new StreamReader(fs);
            string? line;
            while ((line = r.ReadLine()) is not null)
            {
                // the output of the session's own write command names what it wrote (git apply's "Checking patch <path>", 16425)
                if (writeIds.Count > 0 && line.Contains("\"tool_result\"", StringComparison.Ordinal) && writeIds.Any(id => line.Contains(id, StringComparison.Ordinal)))
                {
                    own.Writes.Add(Own.Norm(line));
                    continue;
                }
                if (!line.Contains("\"tool_use\"", StringComparison.Ordinal)) continue;
                JsonDocument doc;
                try { doc = JsonDocument.Parse(line); }
                catch (JsonException) { continue; }
                using (doc)
                {
                    if (!doc.RootElement.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object
                        || !msg.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) continue;
                    foreach (var c in content.EnumerateArray())
                    {
                        if (c.ValueKind != JsonValueKind.Object || !c.TryGetProperty("type", out var ty) || ty.GetString() != "tool_use") continue;
                        if (!c.TryGetProperty("input", out var input) || input.ValueKind != JsonValueKind.Object) continue;
                        var name = c.TryGetProperty("name", out var n) ? n.GetString() : null;
                        if (name is "Bash" or "PowerShell" && input.TryGetProperty("command", out var cmd) && cmd.ValueKind == JsonValueKind.String)
                        {
                            var s = cmd.GetString()!;
                            if (s == command) return own;   // this call: only what came before it counts
                            if (WriteMarker.IsMatch(s))
                            {
                                own.Writes.Add(Own.Norm(s));
                                if (c.TryGetProperty("id", out var id) && id.GetString() is { Length: > 0 } tid) writeIds.Add(tid);
                            }
                        }
                        else if (name is "Edit" or "Write" or "MultiEdit" or "NotebookEdit"
                                 && (input.TryGetProperty("file_path", out var fp) || input.TryGetProperty("notebook_path", out fp)) && fp.ValueKind == JsonValueKind.String)
                            own.Files.Add(Own.Norm(fp.GetString()!));
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return own;
    }
}

/// <summary>
/// W8's run records under %LOCALAPPDATA%\KOR\runs (the same JSON claude_bash_guard.py wrote, so both read each other's while
/// they overlap): each dotnet build/test/publish the hook lets through is remembered with its owner session, its tree, its
/// project targets and its promised end (the description's leading duration, else the timeout). W8's refusal names the owner
/// from them; and a session whose own run has gone past twice its promise, and still holds its tree, is told so through
/// additionalContext ("your run is overdue, other sessions are blocked") at most once per run per 30 minutes.
/// Never a lock granting permission to run. Unknown or ambiguous matches stay unknown. A record not observed is kept 24 hours;
/// only an observed run with a successful snapshot showing it gone is pruned. No snapshot = no evidence, no pruning, no
/// warning. Every filesystem failure is silent.
/// Since 27 Dec (the run gate) a dotnet test the gate could match also keeps the whole command and the tree as it stood before the run
/// (tool_use_id, head, clean), for the store after it (<see cref="Waiting"/>, Records/TestRunIssues.Store); such a record is moved to an
/// "ended" folder when its run is seen gone, not deleted, and lives 24 hours there too.
/// DOES NOT: attribute a solution-level or root launch (no project target: no record written, unless the run gate read its tree - that record names no project, so W8 attributes nothing by it); see a run started outside a
/// guarded session. SAME-CLASS MISS: a run whose process line names its project by a relative path from another folder.
/// </summary>
public sealed class RunRecords
{
    private readonly string? _session;
    private readonly string? _cwd;
    private readonly double _now;
    private readonly string? _dir;
    private readonly Dictionary<string, JsonObject> _records = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<Proc>? _snapshot;
    private bool _scanned;
    private readonly Func<IReadOnlyList<Proc>?> _processes;

    /// <param name="processes">the process snapshot (null = Win32_Process, or KOR_GUARD_PROCS); tests pass their own.</param>
    /// <param name="dir">the records folder (null = %LOCALAPPDATA%\KOR\runs, read from the environment as the Python did).</param>
    public RunRecords(string? session, string? cwd, DateTimeOffset? now = null, Func<IReadOnlyList<Proc>?>? processes = null, string? dir = null)
    {
        _session = session;
        _cwd = cwd;
        _now = (now ?? DateTimeOffset.UtcNow).ToUnixTimeMilliseconds() / 1000.0;
        _processes = processes ?? BashGuard.Processes;
        var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (dir is null && string.IsNullOrEmpty(local)) return;
        _dir = dir ?? Path.Combine(local!, "KOR", "runs");
        try
        {
            foreach (var path in Directory.EnumerateFiles(_dir, "*.json"))
            {
                try
                {
                    if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject r) continue;
                    if (Str(r, "tree_root") is null || Str(r, "session_id") is null || Str(r, "command") is null) continue;
                    var started = UtcSeconds(Str(r, "started_at_utc"));
                    if (!r.ContainsKey("promised_minutes")) r["promised_minutes"] = null;
                    var promise = r["promised_minutes"];
                    if (started is null || r["targets"] is not JsonArray targets || targets.Any(t => t is not JsonValue v || !v.TryGetValue<string>(out var s) || s.Length == 0)) continue;
                    if (r.ContainsKey("observed_processes") && r["observed_processes"] is not JsonArray) continue;
                    if (promise is not null && (!(promise is JsonValue pv && pv.TryGetValue<double>(out var pm)) || !double.IsFinite(pm) || pm <= 0)) continue;
                    if (_now - started > 86400) { File.Delete(path); continue; }
                    _records[path] = r;
                }
                catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException or FormatException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public IReadOnlyCollection<JsonObject> Records => _records.Values;

    private static string? Str(JsonObject o, string n) => o[n] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static double? Promise(JsonObject o) => o["promised_minutes"] is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;

    internal static double? UtcSeconds(string? value)
    {
        if (value is null || !Regex.IsMatch(value, @"(?:Z|[+-]\d\d:?\d\d)\z")) return null;
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToUnixTimeMilliseconds() / 1000.0 : null;
    }

    internal static string UtcText(double seconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round(seconds * 1000)).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff", CultureInfo.InvariantCulture) + "Z";

    private static bool Write(string path, JsonObject record)
    {
        string? tmp = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            tmp = Path.Combine(Path.GetDirectoryName(path)!, Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(tmp, record.ToJsonString());
            File.Move(tmp, path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        finally
        {
            if (tmp is not null && File.Exists(tmp)) { try { File.Delete(tmp); } catch (IOException) { } }
        }
    }

    /// <summary>Under the record's lock (a sibling .lock folder; stale after 30 min): the saved record, or null (no lock / unreadable).</summary>
    private T Locked<T>(string path, Func<JsonObject?, T> body)
    {
        var lockDir = path + ".lock";
        var acquired = false;
        JsonObject? saved = null;
        try
        {
            if (Directory.Exists(lockDir) && _now - new DateTimeOffset(Directory.GetLastWriteTimeUtc(lockDir)).ToUnixTimeSeconds() > 1800) Directory.Delete(lockDir);
            if (!Directory.Exists(lockDir))
            {
                Directory.CreateDirectory(lockDir);
                acquired = true;
                saved = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        try { return body(saved); }
        finally
        {
            if (acquired) { try { Directory.Delete(lockDir); } catch (IOException) { } }
        }
    }

    private bool Matches(Proc p, JsonObject r)
    {
        var created = UtcSeconds(p.Created);
        if (created is null || created < UtcSeconds(Str(r, "started_at_utc")) - 5) return false;
        var line = p.Line.ToLowerInvariant().Replace('/', '\\');
        return r["targets"]!.AsArray().Select(t => t!.GetValue<string>())
                .Any(t => Regex.IsMatch(line, Regex.Escape(t) + @"(?=[\\\s""']|\z)"));
    }

    public IReadOnlyList<Proc>? Snapshot()
    {
        if (_scanned) return _snapshot;
        _scanned = true;
        _snapshot = _processes();
        if (_snapshot is null) return null;
        foreach (var (path, r) in _records.ToList())
        {
            var busy = BashGuard.BusyProcesses(Str(r, "tree_root"), _snapshot);
            var matching = busy.Where(p => Matches(p, r)).ToList();
            if (matching.Count > 0)
            {
                Locked(path, saved =>
                {
                    if (saved is null) return 0;
                    var observed = new JsonArray(matching.Select(p => (JsonNode)new JsonArray(p.Pid, p.Created)).ToArray());
                    if (saved["observed_processes"]?.ToJsonString() != observed.ToJsonString())
                    {
                        saved["observed_processes"] = observed;
                        Write(path, saved);
                    }
                    foreach (var kv in saved.ToList()) r[kv.Key] = kv.Value?.DeepClone();
                    return 0;
                });
            }
            else if (r["observed_processes"] is JsonArray obs && obs.Count > 0)
            {
                var previous = obs.OfType<JsonArray>().Where(a => a.Count == 2)
                                  .ToDictionary(a => a[0]?.ToString() ?? "", a => UtcSeconds(a[1]?.ToString()), StringComparer.Ordinal);
                var uncertain = _snapshot.Any(p => previous.ContainsKey(p.Pid) && (UtcSeconds(p.Created) is not { } c || c == previous[p.Pid]));
                if (!uncertain)
                {
                    try { if (r["head"] is null) File.Delete(path); else MoveToEnded(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                    _records.Remove(path);
                }
            }
        }
        return _snapshot;
    }

    private const string EndedFolder = "ended";

    private static void MoveToEnded(string path)
    {
        var ended = Path.Combine(Path.GetDirectoryName(path)!, EndedFolder);
        Directory.CreateDirectory(ended);
        foreach (var old in Directory.EnumerateFiles(ended, "*.json").Where(f => DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > TimeSpan.FromHours(24)).ToList()) File.Delete(old);
        File.Move(path, Path.Combine(ended, Path.GetFileName(path)), overwrite: true);
    }

    /// <summary>A test run whose result may still be stored: its call, and the tree it started from.</summary>
    public sealed record Kept(string Path, string ToolUseId, string Tool, string Command, string? Cwd, string Head, bool Clean, DateTimeOffset Started, bool Background, string? Trx, DateTimeOffset? Until = null)
    {
        /// <summary>How often a store is tried; a share that is down must not cost every later command its time.</summary>
        public const int Tries = 3;
        private string Taken => Path + TakenSuffix;

        /// <summary>Takes the record for this process: false when another has it. Each claim counts as a try, written before the store
        /// starts, so one cut off by the hook's time limit counts too.</summary>
        public bool Claim()
        {
            // its time first: a move keeps the old one, and an old claim is taken for one that was cut off
            try { File.SetLastWriteTimeUtc(Path, DateTime.UtcNow); File.Move(Path, Taken); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
            Change(Taken, r => r["tries"] = Tried(r) + 1);
            return true;
        }

        /// <summary>The claimed record goes: its run is stored, or never will be.</summary>
        public void Done()
        {
            try { File.Delete(Taken); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        /// <summary>The store failed on something outside the run (the share, the database): put back, for the session's next command.</summary>
        public void Release(string? trx)
        {
            Change(Taken, r => { r["background"] = true; r["trx"] = trx; });
            try { File.Move(Taken, Path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        /// <summary>A command started in the foreground went to the background: it ends later.</summary>
        public void WentToBackground() => Change(Path, r => r["background"] = true);

        private static void Change(string path, Action<JsonObject> change)
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject r) return;
                change(r);
                Write(path, r);
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>W8 let a new dotnet run into this tree, so every earlier one there is over: a TRX written from now on is not theirs (a
    /// run that was stopped leaves its record and no TRX, and the next run's would be taken for it).</summary>
    private void EndEarlier(string root)
    {
        foreach (var folder in new[] { _dir!, Path.Combine(_dir!, EndedFolder) }.Where(Directory.Exists))
            foreach (var path in Directory.EnumerateFiles(folder, "*.json").ToList())
                try
                {
                    if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject r || r["head"] is null || r["next_run_at_utc"] is not null || Str(r, "tree_root") != root) continue;
                    r["next_run_at_utc"] = UtcText(_now);
                    if (File.Exists(path)) Write(path, r);
                }
                catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
    }

    private const string TakenSuffix = ".taken";
    private static int Tried(JsonObject r) => r["tries"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 0;

    /// <summary>A claim older than any store's time limit is a store that was cut off: its record comes back.</summary>
    private static void TakeBackCutOff(string folder)
    {
        foreach (var taken in Directory.EnumerateFiles(folder, "*.json" + TakenSuffix).ToList())
            try { if (DateTime.UtcNow - File.GetLastWriteTimeUtc(taken) > TimeSpan.FromMinutes(1)) File.Move(taken, taken[..^TakenSuffix.Length]); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The session's kept test runs, running or ended (a session and its helpers share one id).</summary>
    public static List<Kept> Waiting(string? session, string? dir = null)
    {
        var kept = new List<Kept>();
        dir ??= Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } local ? Path.Combine(local, "KOR", "runs") : null;
        if (string.IsNullOrEmpty(session) || dir is null) return kept;
        foreach (var folder in new[] { dir, Path.Combine(dir, EndedFolder) }.Where(Directory.Exists))
        {
            TakeBackCutOff(folder);
            foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
                try
                {
                    var text = File.ReadAllText(path);
                    if (!text.Contains("\"head\"", StringComparison.Ordinal) || JsonNode.Parse(text) is not JsonObject r || Str(r, "session_id") != session) continue;
                    if (Str(r, "head") is not { } head || Str(r, "tool_use_id") is not { } id || Str(r, "whole_command") is not { } command || UtcSeconds(Str(r, "started_at_utc")) is not { } at) continue;
                    if (Tried(r) >= Kept.Tries) { File.Delete(path); continue; }
                    bool B(string n) => r[n] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
                    kept.Add(new Kept(path, id, Str(r, "tool") ?? "Bash", command, Str(r, "start_folder"), head, B("clean"), DateTimeOffset.FromUnixTimeMilliseconds((long)(at * 1000)), B("background"), Str(r, "trx"),
                                      UtcSeconds(Str(r, "next_run_at_utc")) is { } next ? DateTimeOffset.FromUnixTimeMilliseconds((long)(next * 1000)) : null));
                }
                catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        }
        return kept;
    }

    private JsonObject? Owner(Proc p, string root)
    {
        var m = _records.Values.Where(r => Str(r, "tree_root") == root && Matches(p, r)).ToList();
        return m.Count == 1 ? m[0] : null;
    }

    public string Describe(Proc p, string root, List<string>? owners = null)
    {
        var r = Owner(p, root);
        owners?.Add(r is null ? "unknown" : Str(r, "session_id")!);
        if (r is null) return "owner unknown (started before run records, or outside a guarded session)";
        var own = Str(r, "session_id") == _session ? "; it is your own run" : "";
        var promise = Promise(r);
        double? end = promise is { } pm ? UtcSeconds(Str(r, "started_at_utc"))!.Value + pm * 60 : null;
        var until = end is { } e ? $"promised end {UtcText(e)} ({(_now > e ? "passed" : "not yet passed")})" : "promised end unknown";
        return $"owner session {Str(r, "session_id")}{own}; start folder {Str(r, "start_folder") ?? "unknown"}; ran {Str(r, "command")}; started {Str(r, "started_at_utc")}; {until}";
    }

    /// <summary>The promise in minutes and its source: the description's leading duration, else the timeout, else unknown.</summary>
    internal static (double? Minutes, string Source) RunPromise(string? description, double? timeoutMs)
    {
        if (BashGuard.DurationFirst.Match(description ?? "") is { Success: true } d)
        {
            var text = d.Value.ToLowerInvariant();
            var amount = int.Parse(Regex.Matches(text, @"\d+")[^1].Value, CultureInfo.InvariantCulture);
            var unit = Regex.Match(text, @"(seconds|secs|sec|s|minutes|mins|min|m|hours|hr|h)\s*$").Value.Trim();
            var minutes = amount * (unit.StartsWith('h') ? 60 : unit.StartsWith('s') ? 1 / 60.0 : 1);
            if (minutes > 0) return (minutes, "description");
        }
        if (timeoutMs is { } t && double.IsFinite(t) && t > 0) return (t / 60000, "timeout");
        return (null, "unknown");
    }

    /// <summary>Absolute project paths for overlap (lower case, backslashes), beyond the 300-character display command.</summary>
    internal static List<string> RunTargets(string command, string? cwd, string root)
    {
        var cmd = BashGuard.LiteralBuildPaths(command);
        var b = cwd ?? Environment.CurrentDirectory;
        var cd = Regex.Match(cmd, @"\A\s*(?:cd|Set-Location|sl|pushd)\s+(?:-Path\s+)?(?:""([^""]+)""|'([^']+)'|([^\s;&]+))\s*(?:&&|;)", RegexOptions.IgnoreCase);
        if (cd.Success) b = Full(Path.Combine(BashGuard.Win(b), BashGuard.Win(cd.Groups.Values.Skip(1).First(g => g.Success).Value)));
        var targets = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(cmd, @"dotnet(?:\.exe)?\s+(?:build|test|publish)\s+(?:""([^""]+)""|'([^']+)'|([^\s;&|-][^\s;&|]*))", RegexOptions.IgnoreCase))
        {
            var p = BashGuard.Win(m.Groups.Values.Skip(1).First(g => g.Success).Value);
            if (p.Contains('$') || p.Contains('`')) continue;
            p = Full(Path.Combine(BashGuard.Win(b), p)).ToLowerInvariant().Replace('/', '\\');
            if (!p.StartsWith(root + "\\", StringComparison.Ordinal)) continue;
            if (p.EndsWith(".csproj", StringComparison.Ordinal)) p = Path.GetDirectoryName(p)!;
            if (Directory.Exists(p) || p.EndsWith(".dll", StringComparison.Ordinal)) targets.Add(p.TrimEnd('\\'));
        }
        if (targets.Count == 0)
        {
            var bl = Full(b).ToLowerInvariant().Replace('/', '\\');
            try
            {
                if (bl != root && Directory.EnumerateFiles(b).Any(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))) targets.Add(bl.TrimEnd('\\'));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return targets.ToList();
    }

    private static string Full(string p)
    {
        try { return Path.GetFullPath(p); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return p; }
    }

    /// <summary>Remember a dotnet build/test/publish this hook let through (no record without a project target, or the tree a matched
    /// test run starts from).</summary>
    public void Remember(string command, Shell shell, string? description, double? timeoutMs, bool background, string? toolUseId = null, TreeState? before = null)
    {
        var root = BashGuard.BuildRoot(command, shell, _cwd);
        if (root is null || string.IsNullOrEmpty(_session) || _dir is null) return;
        var targets = RunTargets(command, _cwd, root);
        EndEarlier(root);
        if (string.IsNullOrEmpty(toolUseId)) before = null;
        if (targets.Count == 0 && before is null) return;
        var (minutes, source) = RunPromise(description, timeoutMs);
        var r = new JsonObject
        {
            ["version"] = 1, ["session_id"] = _session, ["tree_root"] = root, ["start_folder"] = _cwd,
            ["command"] = command.Length <= 300 ? command : command[..300], ["started_at_utc"] = UtcText(_now),
            ["promised_minutes"] = minutes, ["promise_source"] = source, ["background"] = background,
            ["targets"] = new JsonArray(targets.Select(t => (JsonNode)JsonValue.Create(t)!).ToArray()),
            ["observed_processes"] = new JsonArray(), ["last_checked_at_utc"] = null, ["last_warned_at_utc"] = null,
        };
        if (before is not null)
        {
            r["tool_use_id"] = toolUseId;
            r["tool"] = shell == Shell.PowerShell ? "PowerShell" : "Bash";
            r["whole_command"] = command;
            r["head"] = before.Head;
            r["clean"] = before.Clean;
        }
        Write(Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".json"), r);
    }

    private bool WarningDue(JsonObject r)
    {
        var promise = Promise(r);
        if (Str(r, "session_id") != _session || promise is null) return false;
        if (_now - UtcSeconds(Str(r, "started_at_utc"))!.Value <= promise.Value * 120) return false;
        return new[] { UtcSeconds(Str(r, "last_checked_at_utc")), UtcSeconds(Str(r, "last_warned_at_utc")) }.All(l => l is null || _now - l >= 1800);
    }

    /// <summary>"your ... is overdue" lines for this session's own runs past twice their promise that still hold their tree.</summary>
    public List<string> Warnings()
    {
        var due = new List<(string Path, JsonObject R)>();
        foreach (var (path, r) in _records.ToList())
        {
            if (!WarningDue(r)) continue;
            Locked(path, saved =>
            {
                if (saved is null || !WarningDue(saved)) return 0;
                saved["last_checked_at_utc"] = UtcText(_now);   // claim the query window before the process snapshot
                if (Write(path, saved))
                {
                    foreach (var kv in saved.ToList()) r[kv.Key] = kv.Value?.DeepClone();
                    due.Add((path, r));
                }
                return 0;
            });
        }
        var warnings = new List<string>();
        if (due.Count == 0) return warnings;
        var snapshot = Snapshot();
        foreach (var (path, r) in due)
        {
            if (!_records.ContainsKey(path)) continue;   // the snapshot proved this run finished
            var root = Str(r, "tree_root")!;
            if (!BashGuard.BusyProcesses(root, snapshot).Any(p => ReferenceEquals(Owner(p, root), r))) continue;
            var promise = Promise(r)!.Value;
            var elapsed = (_now - UtcSeconds(Str(r, "started_at_utc"))!.Value) / 60;
            Locked(path, saved =>
            {
                if (saved is null) return 0;
                var last = UtcSeconds(Str(saved, "last_warned_at_utc"));
                if (last is not null && _now - last < 1800) return 0;
                saved["last_warned_at_utc"] = UtcText(_now);
                if (!Write(path, saved)) return 0;
                foreach (var kv in saved.ToList()) r[kv.Key] = kv.Value?.DeepClone();
                warnings.Add($"your {Str(r, "command")} started {Str(r, "started_at_utc")}, promised {PyG(promise)} min, has run {elapsed.ToString("0.0", CultureInfo.InvariantCulture)} min " +
                             $"and still holds {root}; other sessions are blocked: finish, stop it, or say why");
                return 0;
            });
        }
        return warnings;
    }

    /// <summary>Python's {:g}: up to 6 significant digits, no trailing zeros.</summary>
    internal static string PyG(double v) => v.ToString("G6", CultureInfo.InvariantCulture).Replace("E", "e");
}
