using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Enroll;
using Kor.Operations.Framework.Records;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// <c>kor enforce --run-gate-replay PROJECTS-DIR --since ISO [--until ISO] [--out F.jsonl]</c>: the run gate (BashGuard.RunGate.cs)
/// over every dotnet test call in the transcripts under a folder (subagents too), in one process, reads only. Each call is read by
/// the gate's own parser; the store it is judged against is rebuilt from the same transcripts, as if every finished, clean, matched
/// run had been stored: commit = the brain.Event of the run, else the tree's last event before it; clean = no edit, write or
/// writing shell command in that tree, by any session, since the last commit event there; finished = a total in its output, or a
/// pass/fail event of the background run.
/// COUNTS: calls that ran, matched, would be refused as already answered; whole runs, would be asked for a question; runs that
/// wrote a TRX. ESTIMATES, not facts: the clean state (a file left changed before the last commit is not seen, nor an edit made
/// outside a transcript), a removed worktree's project name (taken from the command). DOES NOT COVER: tests a script starts.
/// SAME-CLASS MISS: two runs whose difference lies outside the tree (a share, a database, an environment set at session start).
/// </summary>
public static partial class Program
{
    private sealed record RunRow(string Id, string File, int Line, DateTimeOffset At, string Session, string Tool, string Command, string? Cwd, bool Background, string? Said)
    {
        public DateTimeOffset? EndedAt { get; set; }
        public string? Output { get; set; }
        public bool Refused { get; set; }
        public string? Task { get; set; }
        /// <summary>The total a later output in the same transcript gives for this run (its output went to a file, or to the background).</summary>
        public string? Later { get; set; }
    }

    private static int RunGateReplay(string root, Options o, TextWriter output)
    {
        DateTimeOffset Time(string name, DateTimeOffset none) => o.Get(name) is { } s ? DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal) : none;
        var since = Time("--since", DateTimeOffset.UtcNow.AddDays(-7));
        var until = Time("--until", DateTimeOffset.MaxValue);
        var rows = new List<RunRow>();
        var writes = new List<(DateTimeOffset At, string Path)>();   // a file edited, or the folder a writing command ran in
        var files = Directory.EnumerateFiles(root, "*.jsonl", SearchOption.AllDirectories).Where(f => File.GetLastWriteTimeUtc(f) >= since.UtcDateTime).ToList();
        foreach (var file in files) ReadRuns(file, since, until, rows, writes);
        writes.Sort((a, b) => a.At.CompareTo(b.At));
        var events = BrainDb.Read(KorStandardsConnection.Login.Brain, d =>
        {
            using var c = d.Command("SELECT Id,Kind,Repo,[Commit],Outcome,Session,AtUtc,Ref,CASE WHEN Kind='test' THEN Detail END FROM brain.Event WHERE AtUtc>=@s AND (Kind='test' OR (Repo IS NOT NULL AND [Commit] IS NOT NULL)) ORDER BY AtUtc,Id", 60);
            c.Parameters.Add("@s", System.Data.SqlDbType.DateTimeOffset).Value = since.AddDays(-1);
            using var r = c.ExecuteReader();
            var list = new List<(int Id, string Kind, string? Repo, string? Commit, string? Outcome, string? Session, DateTimeOffset At, string Detail)>();
            while (r.Read())
                list.Add((r.GetInt32(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4),
                    r.IsDBNull(5) ? null : r.GetString(5), r.GetDateTimeOffset(6), r.IsDBNull(8) ? "" : r.GetString(8)));
            return list;
        });
        var stored = new List<(RunRow Row, string Repo, string Sha, string Project, string? Filter, string Total)>();
        int ran = 0, matched = 0, clean = 0, finished = 0, answered = 0, whole = 0, asked = 0, trx = 0, background = 0;
        var unmatched = new Dictionary<string, int>(StringComparer.Ordinal);
        using var outFile = o.Get("--out") is { } path ? new StreamWriter(path, false, new UTF8Encoding(false)) : null;
        foreach (var r in rows.Where(r => !r.Refused).OrderBy(r => r.At))
        {
            var shell = r.Tool == "PowerShell" ? Shell.PowerShell : Shell.Bash;
            var calls = BashGuard.TestCalls(r.Command, shell, r.Cwd, ReplayProve);
            if (calls.Count == 0) continue;
            ran++;
            if (r.Background || r.Task is not null) background++;
            if (r.Output?.Contains(".trx", StringComparison.OrdinalIgnoreCase) == true || calls.Any(c => c.TrxNames.Count > 0)) trx++;
            var isWhole = calls.Any(c => c.Whole);
            var ask = isWhole && !r.Command.Contains("FULL_SUITE=1", StringComparison.Ordinal);
            if (isWhole) whole++;
            if (ask) asked++;
            var call = calls.Count == 1 ? calls[0] : calls[0] with { Unmatched = "the command holds more than one dotnet test" };
            string? sha = null, dirty = null, total = null;
            (RunRow Row, string Repo, string Sha, string Project, string? Filter, string Total)? prior = null;
            if (call.Unmatched is { } why) { var k = Regex.Replace(why, @":.*|\(.*", "", RegexOptions.Singleline).Trim(); unmatched[k] = unmatched.GetValueOrDefault(k) + 1; }
            else
            {
                matched++;
                var leaf = Git.Leaf(call.Top!.Replace('\\', '/'))!;
                var end = r.EndedAt ?? r.At;
                var own = events.LastOrDefault(e => e.Kind == "test" && e.Session == r.Session && e.Repo == leaf && Math.Abs((e.At - end).TotalSeconds) < 20);
                sha = own.Commit ?? events.LastOrDefault(e => e.Repo == leaf && e.Commit is not null && e.At <= r.At).Commit;
                var lastCommit = events.LastOrDefault(e => e.Repo == leaf && e.Kind is "commit" or "merge" or "checkout" && e.Repo == leaf && e.At <= r.At).At;
                var top = Slashes(call.Top) + "/";
                var w = writes.LastOrDefault(x => x.At > lastCommit && x.At < (r.EndedAt ?? r.At) && (Slashes(x.Path) + "/").StartsWith(top, StringComparison.OrdinalIgnoreCase));
                dirty = w.Path is null ? null : $"{w.At:MM-dd HH:mm:ss} {w.Path}";
                total = TestRunIssues.Total(r.Output)?.ToString(CultureInfo.InvariantCulture);
                total ??= r.Later;
                if (total is null && r.Task is { } task && events.FirstOrDefault(e => e.Kind == "test" && e.Session == r.Session && e.Detail.Contains(task, StringComparison.Ordinal)) is { Outcome: "pass" or "fail" } done) total = "event " + done.Id;
                if (dirty is null && sha is not null)
                {
                    clean++;
                    prior = stored.Where(s => s.Repo == call.Repo && s.Sha == sha && s.Project.Equals(call.Project, StringComparison.OrdinalIgnoreCase) && s.Filter == call.Filter
                        && (s.Row.EndedAt ?? s.Row.At) <= r.At).Select(s => ((RunRow, string, string, string, string?, string)?)s).LastOrDefault();
                    if (total is not null) { finished++; stored.Add((r, call.Repo!, sha, call.Project!, call.Filter, total)); }
                }
            }
            if (prior is not null) answered++;
            outFile?.WriteLine(JsonSerializer.Serialize(new
            {
                r.Id, file = r.File, r.Line, at = r.At, call.Repo, call.Top, call.Project, call.Filter, whole = isWhole, asked = ask, unmatched = call.Unmatched, sha, dirty, total,
                background = r.Background || r.Task is not null, answered = prior is { } p ? $"{p.Row.File} line {p.Row.Line}, {p.Row.At:MM-dd HH:mm}, total {p.Total}" : null,
                priorAt = prior?.Row.At, command = Clip(r.Command, 700), said = Clip(r.Said ?? "", 500), output = prior is null ? null : Clip(Tail2(r.Output), 500), priorOutput = prior is null ? null : Clip(Tail2(prior.Value.Row.Output), 500),
            }));
        }
        output.WriteLine($"run gate replay: {files.Count} transcript(s) written since {since:u}; {ran} dotnet test call(s) ran ({background} in the background, {trx} with a TRX logger); {matched} of {ran} matched by commit, project and filter; " +
                         $"{clean} of {matched} in a tree read as clean; {finished} of {clean} finished with a total");
        output.WriteLine($"1a ALREADY ANSWERED: {answered} of {ran} would be refused");
        output.WriteLine($"1b NO QUESTION: {asked} of {whole} whole run(s) would be asked");
        output.WriteLine("not matched: " + string.Join("; ", unmatched.OrderByDescending(u => u.Value).Select(u => $"{u.Key} {u.Value}")));
        return 0;
    }

    private static string Tail2(string? s) => s is null ? "" : s.Length <= 500 ? s : s[^500..];

    private static string Slashes(string p) => p.Replace('\\', '/').TrimEnd('/');

    private static readonly Regex TreeRoot = new(@"\A(?<top>.*?/(?:VIsual Studio Projects|wt|worktrees)/[^/]+(?:/\.claude/worktrees/[^/]+)?)(?=/|\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The gate's own proof with every folder taken as there (a removed worktree): the project from the path's last part, the tree from
    /// its git root when it still stands, else from where this PC keeps its trees.</summary>
    private static BashGuard.Proved ReplayProve(string command, Shell shell, string? cwd)
    {
        static BashGuard.Proved No(string why) => new(null, null, null, null, why);
        if (ToolClassifier.Classify(command, "", 0) is not { Kind: "test" } t) return No("the command is not read as a test run");
        static bool Project(string p) => Regex.IsMatch(p, @"\.(?:csproj|sln)\z", RegexOptions.IgnoreCase);
        // an option's value (a filter, a verbosity) is no folder of tests
        var probe = new SourceResolver.Probe(p => !Project(p), Project, p => Path.GetFileName(p.TrimEnd('\\', '/')) is var leaf && leaf.Contains("Test", StringComparison.OrdinalIgnoreCase) && leaf.IndexOfAny(new[] { '~', '=', '|', ';', '&' }) < 0, null);
        var source = SourceResolver.Resolve(command, shell == Shell.PowerShell ? "powershell" : "bash", cwd, t, probe);
        if (source.Path is not { } path) return No("its folder or project is not proved: " + source.Why);
        if (path.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)) return No("a solution, not one project");
        var dir = Project(path) ? Path.GetDirectoryName(path)! : path;
        var name = Project(path) ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(path.TrimEnd('\\', '/'));
        if (!name.Contains("Test", StringComparison.OrdinalIgnoreCase)) return No("no test project named");
        var top = (Directory.Exists(dir) ? Git.TopLevelFast(dir) : null) ?? (TreeRoot.Match(Slashes(dir)) is { Success: true } m ? m.Groups["top"].Value : null);
        if (top is null) return No("it is in no git tree");
        var repo = Directory.Exists(top) ? Git.ModuleOf(top) : EnrollCheck.Repos.OrderByDescending(x => x.Folder.Length).FirstOrDefault(x => Git.Leaf(Slashes(top))!.StartsWith(x.Folder, StringComparison.OrdinalIgnoreCase)
            || top.Contains("/" + x.Folder + "/", StringComparison.OrdinalIgnoreCase))?.Folder ?? Git.Leaf(Slashes(top));
        return new(top, repo, name, dir, null);
    }

    private static readonly Regex ShellWrites = new(@"\bsed\s+(?:-\w+\s+)*-i|\bperl\b|Set-Content|Out-File|Add-Content|\bcp\s|\bmv\s|\brm\s|Copy-Item|Move-Item|Remove-Item|\bgit\s+(?:apply|am|stash|cherry-pick|merge|checkout|restore|reset|rebase|revert)\b|\bpatch\b|<<", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex RunSummary = new(@"(?:Passed|Failed)!\s+- Failed:\s*\d+, Passed:\s*\d+, Skipped:\s*\d+, Total:\s*(?<n>\d+)[^\r\n]*?- (?<p>[\w.]+)\.dll", RegexOptions.CultureInvariant);

    private static void ReadRuns(string file, DateTimeOffset since, DateTimeOffset until, List<RunRow> rows, List<(DateTimeOffset, string)> writes)
    {
        var open = new Dictionary<string, RunRow>(StringComparer.Ordinal);
        var no = 0;
        string? said = null;
        var mine = new List<RunRow>();
        foreach (var line in Start.StartGate.ReadLines(file))
        {
            no++;
            var use = line.Contains("\"tool_use\"", StringComparison.Ordinal);
            var result = (open.Count > 0 || line.Contains("Total:", StringComparison.Ordinal)) && line.Contains("\"tool_result\"", StringComparison.Ordinal);
            if (result && mine.Count > 0)
                foreach (Match s in RunSummary.Matches(line))
                    if (mine.LastOrDefault(x => x.Command.Contains(s.Groups["p"].Value, StringComparison.OrdinalIgnoreCase)) is { } of && of.EndedAt is not null) of.Later ??= s.Groups["n"].Value + " (read later)";
            var text = !use && !result && line.Contains("\"type\":\"assistant\"", StringComparison.Ordinal);
            if (!use && !result && !text) continue;
            try
            {
                using var d = JsonDocument.Parse(line);
                var r = d.RootElement;
                if (r.ValueKind != JsonValueKind.Object || !DateTimeOffset.TryParse(Str(r, "timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)) continue;
                if (!r.TryGetProperty("message", out var m) || m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("content", out var c) || c.ValueKind != JsonValueKind.Array) continue;
                foreach (var b in c.EnumerateArray())
                {
                    if (b.ValueKind != JsonValueKind.Object) continue;
                    switch (Str(b, "type"))
                    {
                        case "text": said = Str(b, "text"); break;
                        case "tool_use" when at >= since && at < until && b.TryGetProperty("input", out var input) && input.ValueKind == JsonValueKind.Object:
                        {
                            var name = Str(b, "name");
                            var cwd = Str(r, "cwd");
                            if ((Str(input, "file_path") ?? Str(input, "notebook_path")) is { } edited && name is "Edit" or "Write" or "MultiEdit" or "NotebookEdit") { writes.Add((at, edited)); break; }
                            if (name is not ("Bash" or "PowerShell") || Str(input, "command") is not { } cmd) break;
                            if (ShellWrites.IsMatch(cmd))
                                foreach (var at1 in Regex.Matches(cmd, @"(?:\bcd|Set-Location|\bgit\s+-C)\s+(?:""(?<p>[^""]+)""|'(?<p>[^']+)'|(?<p>[^\s;&]+))").Select(x => Regex.Replace(x.Groups["p"].Value, @"\A/([A-Za-z])/", v => v.Groups[1].Value.ToUpperInvariant() + ":/")).DefaultIfEmpty(cwd ?? "")) writes.Add((at, at1));
                            if (cmd.Contains("dotnet", StringComparison.OrdinalIgnoreCase) && cmd.Contains("test", StringComparison.OrdinalIgnoreCase) && Str(b, "id") is { } id && !open.ContainsKey(id))
                            {
                                var row = new RunRow(id, file, no, at, Str(r, "sessionId") ?? "", name!, cmd, cwd, input.TryGetProperty("run_in_background", out var bg) && bg.ValueKind == JsonValueKind.True, said);
                                open[id] = row;
                                rows.Add(row);
                                mine.Add(row);
                            }
                            break;
                        }
                        case "tool_result" when Str(b, "tool_use_id") is { } rid && open.Remove(rid, out var done):
                        {
                            done.EndedAt = at;
                            var body = !b.TryGetProperty("content", out var rc) ? "" : rc.ValueKind == JsonValueKind.String ? rc.GetString()! : string.Join("\n", rc.ValueKind == JsonValueKind.Array ? rc.EnumerateArray().Select(x => Str(x, "text") ?? "") : Array.Empty<string>());
                            done.Output = body;
                            done.Refused = ToolClassifier.IsHookRefusal(body) || body.Contains("hook error:", StringComparison.Ordinal) && body.Length < 6000 && !body.Contains("Total", StringComparison.Ordinal);
                            if (Regex.Match(body, @"running in (?:the )?background with ID: (?<t>\w+)", RegexOptions.IgnoreCase) is { Success: true } bgm) done.Task = bgm.Groups["t"].Value;
                            break;
                        }
                    }
                }
            }
            catch (JsonException) { }
        }
        foreach (var never in open.Values) never.Refused = true;   // no result: it never came back in this transcript
    }
}
