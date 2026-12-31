namespace Kor.Operations.Framework;

/// <summary>kor's existing argument parser, shared by CLI dispatch and start validation. Known valued options consume
/// the next word even when it starts with --; unknown words stay positional; repeated owners keep their order.
/// Does not validate a verb or tokenize shell command text. The enrollment tokenizer remains EnrollCheck.SplitArgs.
/// --resume-part is a flag; StartOptions owns its record-only scope.
/// A known valued option can still consume a following option as its value; verb validation must reject it.</summary>
public sealed record CommandOptions(List<string> Positional, Dictionary<string, string> Named)
{
    private static readonly string[] Valued =
    {
        "--module", "--prompts-dir", "--read-replay", "--dir", "--result", "--last", "--kind", "--because", "--body-file", "--source-path", "--name",
        "--says", "--source", "--cap", "--session", "--description", "--check", "--check-ref", "--issue",
        "--kinds", "--restates", "--timeout", "--part", "--start-source", "--cache-dir", "--page", "--pages", "--newest", "--cutoff",
        "--tool", "--pattern", "--memory", "--hits", "--command", "--path", "--cwd", "--file", "--what", "--days", "--tag",
        "--replay", "--enforce", "--since", "--window-hours", "--auto-compact-window", "--auto-compact-model", "--ceiling", "--spend-root",
        "--budget", "--top", "--as-of", "--floor", "--job", "--since-hours",
        "--base-sequence", "--new-sequence", "--root", "--pick", "--row", "--step", "--ref", "--projects-dir",
        "--repo", "--sha", "--project", "--filter", "--sequence", "--line", "--reason",
        "--machine", "--holder", "--purpose", "--wait-seconds",
        "--input", "--owed-row", "--card", "--id", "--superseded-by",   // kor jobs (row 1793)
        "--judged",                                                      // kor recall --replay --logged (row 9680)
        "--emit-hook", "--project-dir",                                  // kor plan-review plan-step (row 9657)
        "--role", "--only",                                              // kor plan-review (IAN'S PLAN step 6)
        "--emit-bash-replay", "--run-gate-replay",                       // kor enforce bash guard replays (IAN'S PLAN step 6; BRIEF-RUN-GATE)
        "--now",                                                         // kor enforce / plan-review --only board-time, a replay clock (row 9657)
        "--out", "--dirty-state-dir",                                    // kor commit-scope emit; kor enforce's first-edit records (row 9657)
        "--installed-sha",                                               // kor enforce --only kor-install, the installed commit in a replay (row 9657)
        "--by",                                                          // kor recheck <id> supersede --by <id> (row 9725)
        "--variant", "--seed", "--sample", "--from", "--rule", "--cases",                     // kor recall --hook / --replay --logged / --fresh (rows 9680, 9102)
        "--until", "--per-file", "--max", "--repos-root", "--line-for", "--rewrite", "--tools", "--allowed",  // kor pretool --replay / --line-for (BRIEF-ONE-PROCESS)
    };

    /// <summary>Options given more than once, every value kept in order (check-add's examples).</summary>
    private static readonly string[] Repeated = { "--refuse", "--allow", "--doc", "--plan" };

    private static readonly string[] Flags = { "--explain", "--full", "--file-changed", "--resolved", "--commit-hook", "--no-helpers", "--text", "--offsets", "--all", "--never-records", "--push-back", "--proposal", "--rebuild", "--test", "--list", "--dry-run", "--index", "--resume-part", "--force", "--no-log", "--oq", "--timeouts", "--loops", "--w7", "--ledger", "--current", "--logged", "--fresh", "--handover", "--alone", "--timing", "--gaps", "--write", "--docs-read" };

    /// <summary>Every --owner given, in order (kor start --part board: one lead, several board names).</summary>
    public List<string> Owners { get; init; } = new();

    /// <summary>Every value of a repeated option (--refuse, --allow), in order.</summary>
    public Dictionary<string, List<string>> Many { get; init; } = new();

    public List<string> All(string name) => Many.TryGetValue(name, out var v) ? v : new List<string>();

    public static CommandOptions Parse(string[] args)
    {
        var pos = new List<string>();
        var named = new Dictionary<string, string>();
        var owners = new List<string>();
        var many = new Dictionary<string, List<string>>();
        var verbIndex = -1;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--owner" && i + 1 < args.Length) { owners.Add(args[++i]); continue; }
            if (Repeated.Contains(args[i]) && i + 1 < args.Length)
            {
                if (!many.TryGetValue(args[i], out var list)) many[args[i]] = list = new List<string>();
                list.Add(args[++i]);
                continue;
            }
            // --test is a boolean for existing verbs; only baseline add gives it a test-name value.
            if ((Valued.Contains(args[i]) || args[i] == "--test" && pos.Count >= 2 && pos[0] == "baseline" && pos[1] == "add")
                && i + 1 < args.Length) { named[args[i]] = args[++i]; continue; }
            if (Flags.Contains(args[i])) { named[args[i]] = "1"; continue; }
            if (pos.Count == 0) verbIndex = i;
            pos.Add(args[i]);
        }
        return new CommandOptions(pos, named) { Owners = owners, Many = many, Arguments = args.Where((_, i) => i != verbIndex).ToArray() };
    }

    /// <summary>Original tokens with the dispatch verb removed; values and repeated options keep their order.</summary>
    public IReadOnlyList<string> Arguments { get; init; } = Array.Empty<string>();

    public string? Get(string name) => Named.TryGetValue(name, out var v) ? v : null;
    public int? Int(string name) => int.TryParse(Get(name), out var n) ? n : null;
}
