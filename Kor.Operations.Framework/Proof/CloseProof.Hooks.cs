using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kor.Operations.Framework.Enroll;
using Kor.Operations.Framework.Records;

namespace Kor.Operations.Framework.Proof;

public static partial class CloseProof
{
    public static Receipt RunHook(int row, string subject, string settingsPath, string setting, string guard,
        string fixture, IReadOnlyList<string> bad, IReadOnlyList<string> good, string? wiring, TimeSpan timeout)
    {
        if (bad.Count == 0 || bad.Count != good.Count) throw new RecordRefusedException("equal nonempty bad/good lists required");
        settingsPath = Path.GetFullPath(settingsPath);
        if (!EnrollCheck.Repos.Any(r => string.Equals(settingsPath, Path.GetFullPath(Path.Combine(@"C:\VIsual Studio Projects", r.Folder, ".claude", "settings.json")), StringComparison.OrdinalIgnoreCase)))
            throw new RecordRefusedException("settings must name an enrolled installed checkout");
        var original = File.ReadAllText(settingsPath);
        var wired = HookReplay.Wired(original, setting);
        var argv = IssueCheck.SplitArgs(wired.Command);
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        string version;
        if (guard == "bash/rule-8")
        {
            var script = argv.SingleOrDefault(a => a.EndsWith("claude_bash_guard.py", StringComparison.OrdinalIgnoreCase))
                ?? throw new RecordRefusedException("bash profile must name the installed bash guard");
            files.Add(Path.GetFullPath(script), FileHash(script));
            var logger = @"C:\VIsual Studio Projects\Framework\tools\guard_log.py";
            files.Add(logger, FileHash(logger));
            version = "python guard sha256:" + FileHash(script);
        }
        else
        {
            if (!string.Equals(Path.GetFullPath(argv[0]), InstalledKor, StringComparison.OrdinalIgnoreCase))
                throw new RecordRefusedException("entry must name the installed kor executable");
            foreach (var f in InstalledFiles()) files.Add(Path.Combine(Path.GetDirectoryName(InstalledKor)!, f.Key), f.Value);
            version = IssueCheck.RealRunner(InstalledKor, new[] { "--version" }, Path.GetDirectoryName(settingsPath)!, timeout)?.Output.Trim()
                ?? throw new RecordRefusedException("installed version unreadable");
        }
        files.Add(settingsPath, FileHash(settingsPath));
        var observed = new List<(HookReplay.Decision Bad, HookReplay.Decision Good)>();
        var pairs = new List<Pair>();
        foreach (var pair in bad.Zip(good))
        {
            var b = HookReplay.Run(settingsPath, setting, guard, pair.First, fixture, timeout);
            var g = HookReplay.Run(settingsPath, setting, guard, pair.Second, fixture, timeout);
            if (b.Outcome != "refused" || b.Guard != guard || g.Outcome != "allowed")
                throw new RecordRefusedException("bad must be refused by the named guard and good allowed");
            observed.Add((b, g));
            var bp = ParseMoment(pair.First); var gp = ParseMoment(pair.Second);
            Moment Metadata((string Path, int Line) m)
            {
                if (wired.Event != "Stop") return ReadMoment(m.Path, m.Line, File.ReadAllBytes(m.Path));
                var bytes = File.ReadAllBytes(m.Path);
                var line = Encoding.UTF8.GetString(bytes).TrimStart('\ufeff').Split('\n')[m.Line - 1].TrimEnd('\r');
                return new Moment(m.Path, m.Line, Hash(bytes), Hash(Encoding.UTF8.GetBytes(line)), "Stop", "stop:" + m.Line);
            }
            pairs.Add(new Pair(Metadata(bp), Metadata(gp), b.Outcome, g.Outcome));
        }
        var scratch = Path.Combine(Path.GetTempPath(), "kor-proof-wiring-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(scratch, ".claude"));
        try
        {
            var copy = Path.Combine(scratch, ".claude", "settings.json");
            File.WriteAllText(copy, original);
            RunGit(scratch, "init", "-q"); CommitCopy(scratch);
            var command = wiring ?? $"gate:kor prove-wiring --settings {{copy}}/.claude/settings.json --setting {setting} --command-sha {Hash(Encoding.UTF8.GetBytes(wired.Command))}";
            // A custom IssueCheck gate may be used when its literal argv needs quoting beyond SplitArgs.
            var yes = RunWiring(command, scratch, "Framework", timeout);
            if (yes.Outcome != "pass") throw new RecordRefusedException("installed wiring did not pass: " + yes.Detail);
            var root = JsonNode.Parse(original)!;
            var parts = setting.Split('/', StringSplitOptions.RemoveEmptyEntries);
            root["hooks"]![parts[1]]![int.Parse(parts[2])]!["hooks"]!.AsArray().RemoveAt(int.Parse(parts[4]));
            var removed = root.ToJsonString();
            File.WriteAllText(copy, removed); CommitCopy(scratch);
            var no = RunWiring(command, scratch, "Framework", timeout);
            if (no.Outcome != "fail") throw new RecordRefusedException("wiring check did not FAIL with the mechanism removed: " + no.Outcome);
            HookReplay.VerifyFiles(JsonSerializer.Serialize(files));
            return new Receipt("kor-proof/v2", row, subject, wired.Command, wired.Command, HookReplay.Mechanism(wired.Command, settingsPath + "#" + setting, guard), settingsPath,
                FileHash(settingsPath), argv[0], version, PayloadHash(files), files, pairs,
                new Wiring(command, yes.Outcome, no.Outcome, yes, no, FileHash(settingsPath), Hash(Encoding.UTF8.GetBytes(removed)), wired.Command))
                { HookSetting = setting, Guard = guard, Fixture = JsonSerializer.Deserialize<JsonElement>(fixture),
                    ReplayDecisions = observed.Select(p => new { bad = p.Bad, good = p.Good }).ToArray(), FileHashes = files };
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(scratch, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(scratch, true);
        }
    }
}
