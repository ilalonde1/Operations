using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Records;

namespace Kor.Operations.Framework.Loop;

/// <summary>
/// kor loop: the verbs. Each gathers the facts of its step (the score by running it, Codex's word off the first line of its
/// answer) and hands them to <see cref="LoopMachine.Refuses"/>, which alone decides; a step it refuses is not kept, but for a try that
/// scored lower, which is on record as undone.
/// WHO RULES IS NOT PROVED: rule goes by the role on record for the session (a handover's event, else its start folder), which a session can write itself.
/// DOES NOT COVER: work done without the verbs. Nothing here stops a push. THE SEAM for a push check is the last step
/// itself: brain.Event Ref 'loop:ID', Outcome 'in', with the commit that went in.
/// </summary>
public sealed class LoopCommand(ILoopStore store)
{
    public const string Help = """
        kor loop show   [--module M] [--id ID]
        kor loop open   --id ID --kind "ONE kind of mistake" --command "score's command" --jobs A,B --pass 95% --set-aside SHA256 [--score-file F] [--module M] [--dir D]
        kor loop attack --id ID --answer FILE [--case "..."]...   (what the score would miss, by Codex or any other outside reader)
        kor loop try    --id ID --changed "one thing" [--undone] [--score-changed "why"] [--dir D]   (runs the score; kept unless it is lower or you say --undone)
        kor loop codex  --id ID --answer CODEX-X-RESPONSE.md [--case "..."]...   (advice: GO or HOLD is read from the file, its cases join the score)
        kor loop places --id ID --test-name NAME   (the test over every place this kind can happen)
        kor loop whole  --id ID --because "which jobs the change touches, and why those"   (a round of whole runs, before it is started)
        kor loop prove  --id ID --file PATH --command "score's command for it"   (the job set aside, once)
        kor loop set-aside --id ID --hash SHA256   (another job, when a try was kept after the last one was opened)
        kor loop rule   --id ID --in|--stop --because "..."   (the Framework lead)
        kor loop in     --id ID --doubt "what | where it is marked"...|--no-doubt [--score-changed "why"] [--dir D]
        The score's command prints one line "SCORE X of Y" and names each job and case. It has 5 minutes: give the call 6.
        Exit 0: on record or shown; 1: refused; 2: wrong use.
        """;

    private static readonly Dictionary<string, string[]> Options = new()
    {
        ["show"] = new[] { "--module", "--id" },
        ["open"] = new[] { "--id", "--kind", "--command", "--jobs", "--pass", "--set-aside", "--score-file", "--module", "--dir" },
        ["attack"] = new[] { "--id", "--answer", "--case" }, ["codex"] = new[] { "--id", "--answer", "--case" },
        ["try"] = new[] { "--id", "--changed", "--undone", "--score-changed", "--dir" }, ["places"] = new[] { "--id", "--test-name" },
        ["whole"] = new[] { "--id", "--because" }, ["prove"] = new[] { "--id", "--file", "--command", "--dir" },
        ["set-aside"] = new[] { "--id", "--hash" },
        ["rule"] = new[] { "--id", "--in", "--stop", "--because" }, ["in"] = new[] { "--id", "--doubt", "--no-doubt", "--score-changed", "--dir" },
    };
    private static readonly string[] Flags = { "--undone", "--in", "--stop", "--no-doubt" };

    private sealed class Refused(string why) : Exception(why);

    public int Run(string[] args, TextWriter output, TextWriter error, string? session, string cwd)
    {
        try
        {
            if (args.Length == 0 || args.Contains("--help")) { output.WriteLine(Help); return 0; }
            output.WriteLine(Take(args[0], Given(args), session, cwd));
            return 0;
        }
        catch (Refused e) { output.WriteLine("refused: " + e.Message); return 1; }
        catch (ArgumentException e) { error.WriteLine("kor loop: " + e.Message + "; see kor loop --help"); return 2; }
    }

    private static Dictionary<string, List<string>> Given(string[] args)
    {
        if (!Options.TryGetValue(args[0], out var allowed)) throw new ArgumentException($"no step called {args[0]}");
        var given = new Dictionary<string, List<string>>();
        for (var i = 1; i < args.Length; i++)
        {
            var key = args[i];
            if (key == "--score") throw new Refused("a score is never typed in: the tool runs the score's command and reads \"SCORE X of Y\" off its output");
            if (!allowed.Contains(key)) throw new ArgumentException($"{args[0]} takes no {key}");
            if (given.ContainsKey(key) && key is not ("--case" or "--doubt")) throw new ArgumentException($"{key} is given twice");
            var value = Flags.Contains(key) ? "" : ++i < args.Length && !args[i].StartsWith("--", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(args[i])
                ? args[i].Trim() : throw new ArgumentException($"{key} needs a value");
            (given.TryGetValue(key, out var l) ? l : given[key] = new()).Add(value);
        }
        return given;
    }

    /// <summary>What the answer's first line says: GO, HOLD (NO is one), or its words when it is neither.</summary>
    private static string Says(string file)
    {
        var first = Regex.Replace(File.ReadLines(file).FirstOrDefault() ?? "", @"\A[\s#*]+|[\s*.]+\z", "");
        return first == "NO" ? "HOLD" : first.Length > 40 ? first[..40] + "..." : first;
    }

    private string Take(string verb, Dictionary<string, List<string>> given, string? session, string cwd)
    {
        string? Get(string key) => given.TryGetValue(key, out var v) ? v[0] : null;
        string Need(string key) => Get(key) ?? throw new ArgumentException($"{verb} needs {key}");

        if (verb == "show" && Get("--id") is null)
        {
            var open = store.Open(Get("--module"));
            return open.Loops.Count + open.Unread.Count == 0 ? "no open loop" : string.Join("\n", open.Loops.Select(l => LoopMachine.Block(l, open.Now)).Concat(open.Unread));
        }
        var id = Need("--id");
        if (!Regex.IsMatch(id, @"\A[a-z0-9][a-z0-9-]{1,39}\z")) throw new ArgumentException("--id is 2 to 40 small letters, digits and hyphens");
        var (s, now) = store.Find(id);
        if (verb == "show") return s is null ? throw new Refused($"there is no loop {id}") : LoopMachine.Block(s, now);

        var dir = Path.GetFullPath(Get("--dir") ?? s?.Opened.Dir ?? cwd, cwd);
        if (!Directory.Exists(dir)) throw new ArgumentException($"the folder {dir} is not there");
        switch (verb)
        {
            case "open":
                var step = new LoopStep
                {
                    Kind = Get("--kind"), Command = Need("--command"), Dir = dir, Pass = Get("--pass"), SetAside = Get("--set-aside")?.ToLowerInvariant(),
                    Jobs = Get("--jobs")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                };
                Judge(LoopMachine.Open, step);
                step = Scored(step with { ScoreFile = ScoreFile(step.Command, Get("--score-file")) }, step.Command, step.Jobs!);
                return Keep(LoopMachine.Open, step, $"loop {id} is open: SCORE {step.Score}, pass mark {step.Pass}") + "\n" + LoopMachine.LimitSaid;
            case "attack":
                Judge(LoopMachine.Attack, new());
                return Keep(LoopMachine.Attack, Answer(anyName: true), "the attack is on record");
            case "try":
                step = Now(new() { Changed = Get("--changed") });
                Judge(LoopMachine.Undone, step);
                step = Scored(step, s!.Opened.Command!, s.Owed);
                Judge(LoopMachine.Undone, step);
                var lower = step.Score!.Right < s.Score.Right;
                Keep(lower || Get("--undone") is not null ? LoopMachine.Undone : LoopMachine.Kept, step, "");
                return lower && Get("--undone") is null ? throw new Refused(LoopMachine.Lower(step.Score, s.Score) + ": undo it in the code. The try is on record as undone")
                    : Said($"SCORE {step.Score}, it was {LoopMachine.Over(s.Score, step.Score)}: {(Get("--undone") is null ? "kept" : "undone")}");
            case "codex":
                Judge(LoopMachine.Codex, new() { Says = "GO" });
                step = Answer();
                var says = Says(step.Answer!);
                return Keep(LoopMachine.Codex, step with { Says = says }, $"Codex says {says}");
            case "places": return Keep(LoopMachine.Places, new() { TestName = Get("--test-name") }, "the test over every place is on record");
            case "whole": return Keep(LoopMachine.Whole, new() { Because = Get("--because") }, "a round of whole runs is on record");
            case "set-aside": return Keep(LoopMachine.SetAside, new() { SetAside = Need("--hash").ToLowerInvariant() }, "another job is set aside, unopened");
            case "prove":
                var file = Path.GetFullPath(Need("--file"), cwd);
                step = new() { SetAside = File.Exists(file) ? Freshness.FileSha256(file) : throw new ArgumentException("--file is not there") };
                Judge(LoopMachine.Prove, step);
                ScoreFile(Need("--command"), null);
                step = Scored(step, Need("--command"), Array.Empty<string>());   // neither its name nor its command is kept
                return Keep(LoopMachine.Prove, step, $"the job set aside scored {step.Score}");
            case "rule":
                if (given.ContainsKey("--in") == given.ContainsKey("--stop")) throw new ArgumentException("rule is --in or --stop");
                return Keep(given.ContainsKey("--in") ? LoopMachine.RuleIn : LoopMachine.RuleStop, new() { Because = Get("--because"), Role = store.RoleOf(session) },
                    "ruled, by a session on record as coordinator (that it is the Framework lead is not proved)");
            default:
                if (given.ContainsKey("--doubt") && given.ContainsKey("--no-doubt")) throw new ArgumentException("in is --doubt or --no-doubt");
                step = Now(new() { Doubts = given.TryGetValue("--doubt", out var doubts) ? doubts.ToArray() : given.ContainsKey("--no-doubt") ? Array.Empty<string>() : null });
                Judge(LoopMachine.In, step);
                step = Scored(step, s!.Opened.Command!, Array.Empty<string>());
                return Keep(LoopMachine.In, step with { Commit = BrainStore.Sha(Git.Run(dir, "rev-parse", "HEAD")) }, $"loop {id} went in: SCORE {step.Score}, {s.Tries} tries, {s.WholeRuns} whole runs");
        }

        // before anything slow: is the step refused as far as is known?
        void Judge(string step, LoopStep d) { if (LoopMachine.Refuses(s, step, d, now) is { } why) throw new Refused(why); }

        string Keep(string step, LoopStep d, string said) => store.Take(id, Get("--module") ?? Git.ModuleOf(dir) ?? "unknown", step, d) is { } why ? throw new Refused(why) : Said(said);

        string Said(string said)
        {
            var (after, at) = store.Find(id);
            return $"{said}. Next: {LoopMachine.Next(after!, at).Next}";
        }

        string ScoreFile(string command, string? named)
        {
            var own = LoopScore.FileOf(command, dir) ?? throw new Refused("the score's command names no file that is there: the tool runs a score from a script or a program on disk, not from words typed in the command");
            if (named is null) return own;
            named = Path.GetFullPath(named, dir);
            return File.Exists(named) ? named : throw new ArgumentException($"--score-file {named} is not there");
        }

        // the score's file as it is now, for a loop that is there; in another --dir it is the same file under that folder
        LoopStep Now(LoopStep d)
        {
            if (s is null) return d;
            var was = s.Opened.ScoreFile!;
            var inside = Path.GetRelativePath(s.Opened.Dir!, was);
            var file = inside.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(inside) ? was : Path.Combine(dir, inside);
            return d with { ScoreHash = File.Exists(file) ? LoopScore.Hash(file) : throw new Refused($"the score's file {file} is not there"), ScoreWhy = Get("--score-changed") };
        }

        LoopStep Scored(LoopStep d, string command, string[] names)
        {
            var ran = LoopScore.Run(command, dir);
            if (ran.Score is null) throw new Refused(ran.Why!);
            var missing = names.Where(n => !ran.Output.Contains(n, StringComparison.OrdinalIgnoreCase)).ToArray();
            return d with { Score = ran.Score, ScoreHash = d.ScoreHash ?? (d.ScoreFile is null ? null : LoopScore.Hash(d.ScoreFile)), Missing = missing.Length == 0 ? null : missing };
        }

        // an attack is any outside reader's; the word GO or HOLD is Codex's, so its answer keeps Codex's file name
        LoopStep Answer(bool anyName = false)
        {
            var file = Path.GetFullPath(Need("--answer"), cwd);
            if (!File.Exists(file)) throw new ArgumentException($"{file} is not there");
            if (new FileInfo(file).Length == 0 || !anyName && !Regex.IsMatch(Path.GetFileName(file), @"\ACODEX-.+-RESPONSE\.md\z", RegexOptions.IgnoreCase))
                throw new Refused(anyName ? "the attack's answer is a file with something in it" : "Codex's answer is a file called CODEX-...-RESPONSE.md, with something in it");
            return new() { Answer = file, Cases = given.TryGetValue("--case", out var c) ? c.ToArray() : null };
        }
    }
}
