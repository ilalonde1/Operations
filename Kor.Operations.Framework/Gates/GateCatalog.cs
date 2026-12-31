using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Budget;
using Kor.Operations.Framework.Context;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Enroll;
using Kor.Operations.Framework.Launch;
using Kor.Operations.Framework.Recall;
using Kor.Operations.Framework.Stall;
using Kor.Operations.Framework.Start;
using Kor.Operations.Framework.Whole;

namespace Kor.Operations.Framework.Gates;

/// <summary>One hook command line as wired: in a repo's .claude/settings.json (Source "settings": event, matcher) or in its
/// git hooks folder (Source "git": event "git &lt;hook&gt;", no matcher).</summary>
public sealed record HookLine(string Repo, string Source, string Event, string? Matcher, string Command);

/// <summary>A gate a carrier runs: its name (the oversight.GuardRefusal guard name when <paramref name="Logs"/>), else
/// the carrier's own key.</summary>
public sealed record GateName(string Name, bool Logs);

/// <summary>A guard-name constant compiled into kor: its value, the declaring type and the source file it lives in.</summary>
public sealed record CompiledGuard(string Name, string Type, string File);

/// <summary>
/// What kor gates joins (Framework row 9657, IAN'S PLAN step 6): where every gate comes from, read off what is BUILT.
/// <list type="bullet">
/// <item>Hook lines: every command in the enrolled repos' .claude/settings.json (<see cref="SettingsHooks"/>) and every
/// code line of their git hooks that runs a .py or kor (<see cref="GitHooks"/>; only git's own hook names - a
/// pre-push.bak never runs).</item>
/// <item>A carrier per line (<see cref="CarrierOf"/>): "kor &lt;verb&gt;" (recall --push-back apart), a script's file name
/// with its sub-command, or the program and its sub-command.</item>
/// <item>The gates a carrier runs (<see cref="GatesOf"/>): for kor, <see cref="KorVerbGates"/> (the guard constants each
/// verb logs under; other verbs are one gate that logs nothing); for a script, the names its source passes to
/// guard_log.record (<see cref="ScriptGuardNames"/>), else one gate that logs nothing.</item>
/// <item>Compiled guards (<see cref="Compiled"/>): every const string named Guard or *GuardName in the given assemblies.</item>
/// </list>
/// DOES NOT: run a hook, or prove one fires (a matcher can be wired and never match); read settings.local.json or the user
/// settings (0 hooks on 3 Dec per GATES-INVENTORY.md, not re-checked here) or the statusLine; read a script's name from
/// anything but a literal (guard_log.record(name) with a variable, or a name built at run time, is not seen); list the
/// fs01 bare repos' pre-receive hooks (kor enroll-check reads those).
/// SAME-CLASS FAULT IT WOULD MISS: a new kor verb that logs a refusal under a new constant but is left out of
/// <see cref="KorVerbGates"/> shows as compiled with no carrier (GatesTests fails on that), while a new verb logging under
/// an EXISTING constant would be mapped to the old verb only.
/// </summary>
public static class GateCatalog
{
    /// <summary>The gates each kor verb runs that log to oversight.GuardRefusal (and the ones in it that log nothing), by
    /// the guard constants themselves. "kor enforce" holds CheckStore.Guard: its refusals are split per brain.Check.
    /// "kor budget" and "kor launch" are run by hand, not by a hook.</summary>
    public static readonly IReadOnlyDictionary<string, GateName[]> KorVerbGates = new Dictionary<string, GateName[]>(StringComparer.Ordinal)
    {
        ["kor enforce"] = new[]
        {
            new GateName(DrafterPythonGuard.GuardName, true), new GateName(DrafterPythonGuard.EnrolledGuardName, true),
            new GateName(AppZipGuard.GuardName, true), new GateName(NetopsScratchGuard.GuardName, true),
            new GateName(BudgetStore.GuardName, true), new GateName(SqlWriteCutGuard.PinGuardName, true),
            new GateName(SqlWriteCutGuard.GuardName, true), new GateName(CoordinatorRoleGuard.GuardName, true),
            new GateName(BashGuard.GuardName, true),   // IAN'S PLAN step 6: claude_bash_guard.py's kept rules, logged as 'bash'
            new GateName(BoardTimeGuard.GuardName, true),   // IAN'S PLAN step 6: board_time_guard.py ported whole, logged as 'board_time'
            new GateName(CommitScopeGuard.GuardName, true),   // IAN'S PLAN step 6: commit_scope_guard.py ported, narrowed, logged as 'commit_scope'
            new GateName(SqlSchemaGuard.GuardName, true),   // IAN'S PLAN step 6: claude_sql_schema_guard.py ported, narrowed to SQL that runs, logged as 'sql_schema'
            new GateName(RunSampleGuard.GuardName, true),   // IAN'S PLAN step 6: claude_run_sample_guard.py's SAMPLE-FIRST STOP rule, logged as 'run-sample'
            new GateName(AskedGuard.GuardName, true),   // IAN'S PLAN step 6: claude_asked_guard.py ported (all five remote-action rules), logged as 'asked'
            new GateName(KorInstallGuard.GuardName, true),   // IAN'S PLAN step 6: a kor install from a checkout that would lose the checks, logged as 'kor-install'
            new GateName(CommitProofGuard.GuardName, true),   // IAN'S PLAN step 6: commit_proof_guard.py's R3 and R4, Framework sessions only; row 10474's R5 (one review per range) in every module; logged as 'commit-proof'
            new GateName(PackageCopyGuard.GuardName, true),   // row 2136: a job package copied out with no gate pass, logged as 'kor-package-copy'
            new GateName(CheckStore.Guard, true),
        },
        ["kor stall"] = new[] { new GateName(StallStore.Guard, true) },
        // the promise and board checks it carried on Stop are cut (D9, Ian 26 Dec #164098)
        ["kor context"] = new[] { new GateName(ContextGuard.GuardName, true), new GateName(ReadGuard.GuardName, true), new GateName(WholeGate.GuardName, true) },
        ["kor whole"] = new[] { new GateName(WholeGate.GuardName, true) },
        ["kor start-docs"] = new[] { new GateName(StartDocs.GuardName, true) },
        // kor repeat (row 1998) is cut (D9, Ian 26 Dec #164098): its verb and Operations' settings line are gone (Framework's goes with the install)
        // capture-check blocks a turn until its findings are recorded, logged as 'capture-check' since D9 item (d) (it logged
        // nothing before); the absence claim guard it ran is cut (D9, #164098)
        ["kor capture-check"] = new[] { new GateName(Capture.SessionCapture.GuardName, true) },
        // push-back (RULE 2-4, RULE 7, row 2318, RULE 8, RULE 9 and RULE 10; rule 1 cut 27 Dec) refuses once per key; since D9 W8.3 each refusal is logged (record #151939 had it logging nothing)
        ["kor recall --push-back"] = new[] { new GateName(PushBack.GuardName, true), new GateName(PushBack.FreshGuardName, true), new GateName(PushBack.HandoverGuardName, true), new GateName(PushBack.SaidGuardName, true) },
        ["kor budget"] = new[] { new GateName(BudgetStore.GuardName, true) },
        ["kor launch"] = new[] { new GateName(LaunchMenu.GuardName, true) },
        // IAN'S PLAN step 6: the plan review hook (the port of plan_review_guard.py, which logged as plan_review) and item 6's
        // plan step (row 9657) inside it
        ["kor plan-review"] = new[] { new GateName(PlanReview.PlanReviewGate.GuardName, true), new GateName(Plan.PlanStepGate.GuardName, true),
                                      new GateName(BoardTimeGuard.GuardName, true) },   // a SendMessage's times and ids (board_time_guard.py's message mode)
    };

    /// <summary>Carriers no hook runs: shown as "not a hook" when only a compiled constant names their gate.</summary>
    public static readonly IReadOnlySet<string> ByHand = new HashSet<string>(StringComparer.Ordinal) { "kor budget", "kor launch" };

    /// <summary>One letter per enrolled repo, as GATES-INVENTORY.md writes them (F O D R N B W), and S for StandardDetails (20 Dec 2026).</summary>
    public static readonly IReadOnlyDictionary<string, char> RepoLetters = new Dictionary<string, char>(StringComparer.OrdinalIgnoreCase)
    {
        ["Framework"] = 'F', ["Operations"] = 'O', ["KOR.Drafter"] = 'D', ["KOR.RevitTools"] = 'R', ["NetworkOps"] = 'N',
        ["KOR Inspections Bookings"] = 'B', ["KOR Website"] = 'W', ["StandardDetails"] = 'S',
    };

    public static IReadOnlyList<string> RepoNames => EnrollCheck.Repos.Select(r => r.Folder).ToList();

    /// <summary>git's own hook names: only these files run (a pre-push.bak-... or *.sample never does).</summary>
    public static readonly IReadOnlySet<string> GitHookNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "applypatch-msg", "pre-applypatch", "post-applypatch", "pre-commit", "pre-merge-commit", "prepare-commit-msg", "commit-msg",
        "post-commit", "pre-rebase", "post-checkout", "post-merge", "pre-push", "pre-receive", "update", "proc-receive",
        "post-receive", "post-update", "reference-transaction", "push-to-checkout", "pre-auto-gc", "post-rewrite",
        "sendemail-validate", "fsmonitor-watchman", "post-index-change",
    };

    /// <summary>Every hook command in a settings.json; null text = no file. Throws on a file that is not JSON (said, never
    /// skipped silently).</summary>
    public static List<HookLine> SettingsHooks(string repo, string? settingsJson)
    {
        var lines = new List<HookLine>();
        if (settingsJson is null) return lines;
        using var doc = JsonDocument.Parse(settingsJson, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("hooks", out var hooks) || hooks.ValueKind != JsonValueKind.Object)
            return lines;
        foreach (var ev in hooks.EnumerateObject())
        {
            if (ev.Value.ValueKind != JsonValueKind.Array) continue;
            foreach (var group in ev.Value.EnumerateArray())
            {
                if (group.ValueKind != JsonValueKind.Object) continue;
                var matcher = group.TryGetProperty("matcher", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
                if (!group.TryGetProperty("hooks", out var hs) || hs.ValueKind != JsonValueKind.Array) continue;
                foreach (var h in hs.EnumerateArray())
                    if (h.ValueKind == JsonValueKind.Object && h.TryGetProperty("command", out var cmd) && cmd.ValueKind == JsonValueKind.String)
                    {
                        // the one entry (BRIEF-ONE-PROCESS): one line per check it runs, each with its own matcher (PreToolUse), so
                        // every gate keeps its carrier ("kor enforce", ...); a pretool line that does not parse stays as written
                        if (Enroll.PreToolEntry.Expand(cmd.GetString()!, ev.Name) is { } checks)
                            lines.AddRange(checks.Select(c => new HookLine(repo, "settings", ev.Name, ev.Name == Enroll.PreToolEntry.ToolEvent ? c.Matcher : null, c.Command)));
                        else
                            lines.Add(new HookLine(repo, "settings", ev.Name, string.IsNullOrEmpty(matcher) ? null : matcher, cmd.GetString()!));
                    }
            }
        }
        return lines;
    }

    /// <summary>Every code line of the repo's git hooks (git's own names only) that runs a .py or kor; comments never count.</summary>
    public static List<HookLine> GitHooks(string repo, IEnumerable<(string Hook, string Text)> files)
    {
        var lines = new List<HookLine>();
        foreach (var (hook, text) in files.Where(f => GitHookNames.Contains(f.Hook)).OrderBy(f => f.Hook, StringComparer.Ordinal))
            foreach (var l in text.ReplaceLineEndings("\n").Split('\n').Select(x => x.Trim()))
                if (l.Length > 0 && !l.StartsWith('#') && (ScriptPath.IsMatch(l) || KorProgram.IsMatch(l)))
                    lines.Add(new HookLine(repo, "git", "git " + hook, null, l));
        return lines;
    }

    // a .py by absolute path, or under the repo's top: $(git rev-parse --show-toplevel)/... in a git hook,
    // $CLAUDE_PROJECT_DIR/... (or ${CLAUDE_PROJECT_DIR}/...) in a settings hook
    private static readonly Regex ScriptPath = new(
        @"(?<p>(?:[A-Za-z]:[/\\]|(?<top>\$\(git rev-parse --show-toplevel\)/|\$\{?CLAUDE_PROJECT_DIR\}?/))[^""'\r\n]*?\.py)(?![\w.])", RegexOptions.IgnoreCase);

    // kor.exe (or a bare kor) as the program, then its arguments (EnrollCheck's rule)
    private static Regex KorProgram => Enroll.EnrollCheck.KorProgram;

    private static readonly Regex SubCommand = new(@"^[a-z][a-z0-9-]*$");

    /// <summary>The carrier of a command line and the script it runs (null when it runs none): "kor &lt;verb&gt;"
    /// ("kor recall --push-back" apart from "kor recall"), "&lt;file&gt;.py [sub-command]", or "&lt;program&gt; [sub-command]".
    /// A script path under $(git rev-parse --show-toplevel) or $CLAUDE_PROJECT_DIR is resolved against <paramref name="repoDir"/>.</summary>
    public static (string Key, string? Script) CarrierOf(string command, string? repoDir)
    {
        var sm = ScriptPath.Match(command);
        if (sm.Success)
        {
            var path = sm.Groups["p"].Value;
            if (sm.Groups["top"].Success && repoDir is not null)
                path = Path.Combine(repoDir, path[sm.Groups["top"].Length..]);
            var rest = EnrollCheck.SplitArgs(command[(sm.Index + sm.Length)..].TrimStart('"', '\''));
            var sub = rest.FirstOrDefault(a => SubCommand.IsMatch(a));
            var name = Path.GetFileName(path.Replace('\\', '/'));
            return (sub is null ? name : $"{name} {sub}", path);
        }
        var km = KorProgram.Match(command);
        if (km.Success)
        {
            var args = EnrollCheck.SplitArgs(km.Groups[1].Value);
            if (args.Count > 0)
                return (args[0] == "recall" && args.Contains("--push-back") ? "kor recall --push-back" : "kor " + args[0], null);
        }
        var words = EnrollCheck.SplitArgs(command);
        if (words.Count == 0) return ("(empty command)", null);
        var program = Path.GetFileName(words[0].Replace('\\', '/'));
        var subc = words.Skip(1).FirstOrDefault(a => SubCommand.IsMatch(a));
        return (subc is null ? program : $"{program} {subc}", null);
    }

    private static readonly Regex RecordCall = new(@"guard_log\.record\(\s*[""']([^""']+)[""']");
    private static readonly Regex GuardKeyword = new(@"\bguard\s*=\s*[""']([^""']+)[""']");

    /// <summary>The guard names a Python hook script logs under: every literal first argument of guard_log.record(...) and
    /// every literal guard="..." keyword (pre_receive_review passes its name that way). In order of first appearance.</summary>
    public static List<string> ScriptGuardNames(string scriptText) =>
        RecordCall.Matches(scriptText).Concat(GuardKeyword.Matches(scriptText))
            .OrderBy(m => m.Index).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>The gates a carrier runs. A kor verb: <see cref="KorVerbGates"/>, else one gate named by the carrier that
    /// logs nothing. A script: one gate per name its source logs under; none (or no readable source) = one gate named by
    /// the carrier that logs nothing.</summary>
    public static IReadOnlyList<GateName> GatesOf(string carrier, IReadOnlyList<string>? scriptNames)
    {
        if (KorVerbGates.TryGetValue(carrier, out var known)) return known;
        if (scriptNames is { Count: > 0 }) return scriptNames.Select(n => new GateName(n, true)).ToList();
        return new[] { new GateName(carrier, false) };
    }

    /// <summary>Every const string field named Guard or ending in GuardName, in every type (nested and non-public too) of
    /// the given assemblies; one row per distinct value, the first declaring type kept (a Program alias of a library
    /// constant names the library type, which comes first).</summary>
    public static List<CompiledGuard> Compiled(params Assembly[] assemblies)
    {
        var found = new List<CompiledGuard>();
        foreach (var a in assemblies)
            foreach (var t in a.GetTypes().OrderBy(t => t.FullName, StringComparer.Ordinal))
                foreach (var f in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (f.IsLiteral && f.FieldType == typeof(string) && (f.Name == "Guard" || f.Name.EndsWith("GuardName", StringComparison.Ordinal))
                        && f.GetRawConstantValue() is string v)
                        found.Add(new CompiledGuard(v, t.FullName ?? t.Name, FileOf(t)));
        return found.GroupBy(g => g.Name, StringComparer.Ordinal).Select(g => g.First()).ToList();
    }

    /// <summary>The source file a type lives in, by the repo's convention: the folder is the namespace under the project,
    /// the file the type's name; partial Program is in Program.*.cs.</summary>
    public static string FileOf(Type t)
    {
        var project = t.Assembly.GetName().Name ?? "";
        var ns = t.Namespace ?? "";
        var folder = ns.StartsWith(project, StringComparison.Ordinal) ? ns[project.Length..].TrimStart('.').Replace('.', '/') : ns.Replace('.', '/');
        var top = t;
        while (top.DeclaringType is not null) top = top.DeclaringType;
        var file = top.Name == "Program" ? "Program.*.cs" : top.Name + ".cs";
        return string.Join("/", new[] { project, folder, file }.Where(s => s.Length > 0));
    }
}
