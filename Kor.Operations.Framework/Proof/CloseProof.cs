using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enroll;
using Kor.Operations.Framework.Records;

namespace Kor.Operations.Framework.Proof;

/// <summary>
/// Runs the installed coordinator-role replay and IssueCheck wiring control. No recorded tool is executed.
/// The adapter is deliberately named: role replay proves coordinator-role, not every rule inside enforce.
/// Unknown adapters and development entry points fail closed. This proves the supplied moments, not their completeness.
/// A separate SQL principal protects the receipt; the developer/board credentials cannot mint one.
/// </summary>
public static partial class CloseProof
{
    public const string InstalledKor = @"C:\KOR-Operations\kor\kor.exe";
    public const string Schema = "kor-proof/v1";
    public sealed record Moment(string Path, int Line, string Sha256, string LineSha256, string Tool, string CallId);
    public sealed record Pair(Moment BadMoment, Moment GoodMoment, string Bad, string Good);
    public sealed record Wiring(string Check, string Installed, string Removed, CheckResult InstalledResult, CheckResult RemovedResult,
        string BeforeSha256, string AfterSha256, string RemovedCommand);
    public sealed record Receipt(string Schema, int Row, string Subject, string Entry, string HookEntry, string Mechanism, string Settings,
        string SettingsSha256, string InstalledPath, string InstalledVersion, string InstalledSha256, IReadOnlyDictionary<string,string> InstalledFiles,
        IReadOnlyList<Pair> Pairs, Wiring Wiring)
    {
        public string? HookSetting { get; init; }
        public string? Guard { get; init; }
        public JsonElement? Fixture { get; init; }
        public object? ReplayDecisions { get; init; }
        public IReadOnlyDictionary<string,string>? FileHashes { get; init; }
    }
    public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    public static string FileHash(string path) => Hash(File.ReadAllBytes(path));
    private static SortedDictionary<string, string> InstalledFiles()
    {
        var dir = Path.GetDirectoryName(InstalledKor)!;
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        // The installed exe is an apphost: kor.dll and Kor.Operations.Framework.dll carry the code.
        // Hash active dependencies too; timestamped .old-* backups are not loaded and are excluded by extension.
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .Where(p => Path.GetExtension(p).ToLowerInvariant() is ".exe" or ".dll" or ".json"))
            files.Add(Path.GetRelativePath(dir, file).Replace('\\', '/'), FileHash(file));
        foreach (var required in new[] { "kor.exe", "kor.dll", "Kor.Operations.Framework.dll", "kor.deps.json", "kor.runtimeconfig.json" })
            if (!files.ContainsKey(required)) throw new RecordRefusedException($"installed payload is missing {required}");
        return files;
    }
    private static string PayloadHash(IReadOnlyDictionary<string, string> files) =>
        Hash(Encoding.UTF8.GetBytes(string.Join("\n", files.Select(f => f.Key + " " + f.Value))));
    public static string Subject(string owner, string what, string doneWhen) => doneWhen is null
        ? throw new RecordRefusedException("row has no DoneWhen; define its finish line before proving it")
        : Hash(Encoding.Unicode.GetBytes(owner + '\u001f' + what + '\u001f' + doneWhen));

    public static (string Path, int Line) ParseMoment(string text)
    {
        var colon = text.LastIndexOf(':');
        if (colon < 1 || !int.TryParse(text[(colon + 1)..], out var line) || line < 1)
            throw new RecordRefusedException("a moment is <transcript.jsonl>:<positive line>");
        var path = Path.GetFullPath(text[..colon]);
        if (!File.Exists(path)) throw new RecordRefusedException($"moment not found: {path}");
        return (path, line);
    }

    private static Moment ReadMoment(string path, int line, byte[] bytes)
    {
        var lines = Encoding.UTF8.GetString(bytes).TrimStart('\ufeff').Split('\n');
        if (line > lines.Length) throw new RecordRefusedException($"no L{line} in {path}");
        using var doc = JsonDocument.Parse(lines[line - 1]);
        var root = doc.RootElement;
        if (root.GetProperty("type").GetString() != "assistant" ||
            root.TryGetProperty("isSidechain", out var side) && side.ValueKind == JsonValueKind.True ||
            root.TryGetProperty("agentId", out var agent) && !string.IsNullOrEmpty(agent.GetString()))
            throw new RecordRefusedException("a role moment must be a main-thread assistant tool call");
        var calls = root.GetProperty("message").GetProperty("content").EnumerateArray()
            .Where(b => b.TryGetProperty("type", out var t) && t.GetString() == "tool_use").ToArray();
        if (calls.Length != 1) throw new RecordRefusedException("a moment must identify exactly one tool call (ambiguous line)");
        var tool = calls[0].GetProperty("name").GetString()!;
        if (!Regex.IsMatch(tool, @"^[A-Za-z0-9_.:-]+$")) throw new RecordRefusedException("invalid replay tool name");
        return new Moment(path, line, Hash(bytes), Hash(Encoding.UTF8.GetBytes(lines[line - 1].TrimEnd('\r'))),
            tool, calls[0].GetProperty("id").GetString()!);
    }

    private static string Outcome(string output, Moment moment)
    {
        var matches = Regex.Matches(output, $@"(?m)^L{moment.Line} (REFUSE|ALLOW) {Regex.Escape(moment.Tool)} \| [^\r\n]*\r?$");
        if (matches.Count != 1) throw new RecordRefusedException($"replay did not give exactly one outcome for L{moment.Line}");
        return matches[0].Groups[1].Value == "REFUSE" ? "refused" : "allowed";
    }

    public static Receipt Run(int row, string subject, string entry, string settingsPath, string adapter,
        IReadOnlyList<string> bad, IReadOnlyList<string> good, string? wiring, TimeSpan timeout)
    {
        if (row < 1 || bad.Count == 0 || bad.Count != good.Count) throw new RecordRefusedException("prove needs equal, nonempty --bad and --good lists");
        var argv = IssueCheck.SplitArgs(entry);
        if (argv.Count == 0 || !Path.IsPathRooted(argv[0]) || !string.Equals(Path.GetFullPath(argv[0]), InstalledKor, StringComparison.OrdinalIgnoreCase))
            throw new RecordRefusedException("entry must name the installed kor executable");
        var hookEntryForm = argv.Count == 5 && argv[1] == "enforce" && argv[2] == "--module" && argv[4] == "--hook";
        var productionEntryForm = argv.Count == 3 && argv[1] == "role" && argv[2] == "replay";
        if (!hookEntryForm && !productionEntryForm)
            throw new RecordRefusedException("entry must be installed kor enforce --module <module> --hook, or installed kor role replay");
        if (adapter != "role") throw new RecordRefusedException("only the installed role replay adapter is supported; other mechanisms are unproved");
        settingsPath = Path.GetFullPath(settingsPath);
        var module = hookEntryForm ? argv[3] : Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(settingsPath)))!;
        var repo = EnrollCheck.Repos.SingleOrDefault(r => r.Module == module)
            ?? throw new RecordRefusedException("entry module is not enrolled");
        var productionSettings = Path.GetFullPath(Path.Combine(@"C:\VIsual Studio Projects", repo.Folder, ".claude", "settings.json"));
        if (!string.Equals(settingsPath, productionSettings, StringComparison.OrdinalIgnoreCase))
            throw new RecordRefusedException("--settings must name the enrolled production checkout, not a caller-created copy or worktree");
        var original = File.ReadAllText(settingsPath);
        var sourceDir = Path.GetDirectoryName(Path.GetDirectoryName(settingsPath))!;
        var hookEntry = hookEntryForm ? entry : WiredRoleEntry(original, module);
        var removed = RemoveEntry(original, hookEntry);
        var installedFiles = InstalledFiles();
        var binaryHash = PayloadHash(installedFiles);
        var version = IssueCheck.RealRunner(InstalledKor, new[] { "--version" }, sourceDir, timeout);
        if (version is not { Exit: 0 } || !version.Value.Output.Trim().StartsWith("kor ", StringComparison.Ordinal))
            throw new RecordRefusedException("installed version could not be read");

        var scratch = Path.Combine(Path.GetTempPath(), "kor-proof-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            var snapshots = new Dictionary<string, (byte[] Bytes, string Output)>(StringComparer.OrdinalIgnoreCase);
            foreach (var moment in bad.Concat(good).Select(ParseMoment))
            {
                if (snapshots.ContainsKey(moment.Path)) continue;
                var bytes = File.ReadAllBytes(moment.Path);
                var copy = Path.Combine(scratch, snapshots.Count + ".jsonl");
                File.WriteAllBytes(copy, bytes);
                var result = IssueCheck.RealRunner(InstalledKor, new[] { "role", "replay", copy }, sourceDir, timeout);
                if (result is not { Exit: 0 } || !result.Value.Output.Contains("role replay:", StringComparison.Ordinal))
                    throw new RecordRefusedException("installed replay failed or timed out; no outcome inferred from its exit code");
                snapshots.Add(moment.Path, (bytes, result.Value.Output));
            }
            var pairs = bad.Zip(good).Select(p =>
            {
                var b = ParseMoment(p.First); var g = ParseMoment(p.Second);
                var bm = ReadMoment(b.Path, b.Line, snapshots[b.Path].Bytes);
                var gm = ReadMoment(g.Path, g.Line, snapshots[g.Path].Bytes);
                return new Pair(bm, gm, Outcome(snapshots[b.Path].Output, bm), Outcome(snapshots[g.Path].Output, gm));
            }).ToList();
            if (pairs.Any(p => p.Bad != "refused" || p.Good != "allowed"))
                throw new RecordRefusedException("proof failed: every bad moment must be refused and every good moment allowed");
            var copyDir = Path.Combine(scratch, repo.Folder);
            Directory.CreateDirectory(Path.Combine(copyDir, ".claude"));
            File.WriteAllText(Path.Combine(copyDir, ".claude", "settings.json"), original);
            RunGit(copyDir, "init", "-q");
            CommitCopy(copyDir);
            var hooks = EnrollCheck.HooksDir(sourceDir) ?? throw new RecordRefusedException("production git hooks cannot be located");
            foreach (var hook in EnrollCheck.GitCaptureHooks.Append("pre-push"))
                File.Copy(Path.Combine(hooks, hook), Path.Combine(copyDir, ".git", "hooks", hook));
            var check = wiring ?? "gate:kor enroll-check --dir {copy}";
            var installed = RunWiring(check, copyDir, module, timeout);
            if (installed.Outcome != "pass") throw new RecordRefusedException("installed wiring did not pass: " + installed.Detail);
            File.WriteAllText(Path.Combine(copyDir, ".claude", "settings.json"), removed);
            CommitCopy(copyDir);
            var without = RunWiring(check, copyDir, module, timeout);
            if (without.Outcome != "fail") throw new RecordRefusedException("wiring check did not FAIL with the mechanism removed: " + without.Outcome);
            if (PayloadHash(InstalledFiles()) != binaryHash || File.ReadAllText(settingsPath) != original)
                throw new RecordRefusedException("installed binary or settings changed during proof; rerun");
            return new Receipt(Schema, row, subject, entry, hookEntry, "coordinator-role", settingsPath, Hash(Encoding.UTF8.GetBytes(original)),
                InstalledKor, version.Value.Output.Trim(), binaryHash, installedFiles, pairs,
                new Wiring(check, installed.Outcome, without.Outcome, installed, without,
                    Hash(Encoding.UTF8.GetBytes(original)), Hash(Encoding.UTF8.GetBytes(removed)), hookEntry));
        }
        finally
        {
            // Only this uniquely-created root is removed; never a caller-supplied path or a production checkout.
            foreach (var file in Directory.EnumerateFiles(scratch, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal); // git object files are read-only on Windows
            Directory.Delete(scratch, recursive: true);
        }
    }

    private static string WiredRoleEntry(string settings, string module)
    {
        using var doc = JsonDocument.Parse(settings);
        var matches = doc.RootElement.GetProperty("hooks").GetProperty("PreToolUse").EnumerateArray()
            .SelectMany(g => g.GetProperty("hooks").EnumerateArray())
            .Where(h => h.TryGetProperty("command", out _)).Select(h => h.GetProperty("command").GetString()!)
            .Where(command =>
            {
                var args = IssueCheck.SplitArgs(command);
                return args.Count == 5 && Path.IsPathRooted(args[0]) && string.Equals(Path.GetFullPath(args[0]), InstalledKor, StringComparison.OrdinalIgnoreCase)
                    && args[1] == "enforce" && args[2] == "--module" && args[3] == module && args[4] == "--hook";
            }).ToList();
        if (matches.Count != 1) throw new RecordRefusedException("production role replay needs exactly one wired installed enforce entry");
        return matches[0];
    }

    public static string RemoveEntry(string settings, string entry)
    {
        var root = JsonNode.Parse(settings) ?? throw new RecordRefusedException("invalid settings");
        var groups = root["hooks"]?["PreToolUse"]?.AsArray() ?? throw new RecordRefusedException("entry is not wired in PreToolUse");
        var found = 0;
        foreach (var group in groups)
        {
            var hooks = group?["hooks"]?.AsArray();
            if (hooks is null) continue;
            foreach (var hook in hooks.ToArray())
                if (hook?["type"]?.GetValue<string>() == "command" && hook["command"]?.GetValue<string>() == entry)
                {
                    if (new[] { "Bash", "PowerShell", "Write", "Edit", "MultiEdit", "NotebookEdit" }
                        .Any(t => !EnrollCheck.Covers(group?["matcher"]?.GetValue<string>(), t)))
                        throw new RecordRefusedException("proof requires the entry's matcher to cover every tool");
                    hooks.Remove(hook); found++;
                }
        }
        if (found != 1) throw new RecordRefusedException("entry must match exactly one installed PreToolUse hook command");
        return root.ToJsonString();
    }

    private static void RunGit(string dir, params string[] args)
    {
        if (Git.Run(dir, new[] { "-c", "core.hooksPath=" + Path.Combine(dir, ".proof-no-hooks"), "-c", "user.name=kor proof",
            "-c", "user.email=proof@invalid", "-c", "commit.gpgsign=false" }.Concat(args).ToArray()) is null)
            throw new RecordRefusedException("cannot prepare wiring copy with git");
    }
    private static void CommitCopy(string dir)
    {
        RunGit(dir, "add", "--", ".claude/settings.json");
        RunGit(dir, "commit", "-q", "-m", "proof wiring snapshot");
    }
    private static CheckResult RunWiring(string check, string dir, string module, TimeSpan timeout)
    {
        var colon = check.IndexOf(':');
        if (colon < 1 || check[..colon] is not ("test" or "gate")) throw new RecordRefusedException("wiring is gate:<argv> or test:<repo/project.csproj|FQN>");
        var issue = new StoredRecord(0, module, "proof-wiring", "issue", "", "", "current", null, null, null, null, null, null, null,
            null, null, null, CheckKind: check[..colon], CheckRef: check[(colon + 1)..].Replace("{copy}", '"' + dir + '"'));
        return IssueCheck.Run(issue, timeout, dir);
    }
}
