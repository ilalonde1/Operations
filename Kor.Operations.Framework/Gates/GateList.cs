using System.Text;
using System.Text.Json;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Enroll;

namespace Kor.Operations.Framework.Gates;

/// <summary>Everything kor gates joins, already read (the Cli reads; <see cref="GateList.Build"/> only joins).</summary>
/// <param name="Repos">the enrolled repos whose settings and git hooks were read</param>
/// <param name="ScriptNames">a script path's logged guard names (<see cref="GateCatalog.ScriptGuardNames"/>), or null when
/// its source could not be read</param>
/// <param name="RepoDirs">each repo's folder, for a script under $(git rev-parse --show-toplevel)</param>
/// <param name="NamesEver">every guard name in oversight.GuardRefusal, any age</param>
/// <param name="Repo">--repo: only this repo's gates and refusals; null = all</param>
public sealed record GateInputs(
    IReadOnlyList<string> Repos, IReadOnlyList<HookLine> Hooks, Func<string, IReadOnlyList<string>?> ScriptNames,
    IReadOnlyDictionary<string, string> RepoDirs, IReadOnlyList<LiveCheck> Checks, IReadOnlyList<CompiledGuard> Compiled,
    IReadOnlyList<RefusalRow> Refusals, IReadOnlySet<string> NamesEver, DateTimeOffset Since, int Days, string? Repo);

/// <summary>One gate row: where it comes from (Sources: h settings hook, g git hook, k live check, c compiled guard name,
/// r refused in the window), what carries it, when it fires, in which repos, and its refusals in the window.</summary>
/// <param name="Verdict">Ian's rule 4 (26 Dec, #164099) read off the window's judged refusals (<see cref="GateList.VerdictOf"/>):
/// null, <see cref="GateList.FlaggedForCut"/>, <see cref="GateList.AlreadyUnwired"/> or <see cref="GateList.UnjudgedOnly"/>;
/// <paramref name="VerdictText"/> carries the counts beside it.</param>
public sealed record Gate(string Name, string Sources, IReadOnlyList<string> Carriers, IReadOnlyList<string> Fires,
                          IReadOnlyList<string> Repos, int Refusals, int Right, int Wrong, int Unjudged,
                          bool Unmapped, bool LogsNothing, int? CheckId, string? Compiled, IReadOnlyList<string> Notes,
                          string? Verdict = null, string? VerdictText = null);

public sealed record GateTotals(int Gates, int LiveRepos, int Refusals, int Right, int Wrong, int Unjudged, int Unmapped, int LogsNothing,
                                int FlaggedForCut = 0);

public sealed record GateReport(IReadOnlyList<Gate> Gates, GateTotals Totals, int Days, DateTimeOffset Since, string? Repo,
                                IReadOnlyList<string> SourceLines);

/// <summary>
/// kor gates (Framework row 9657, IAN'S PLAN step 6): one row per gate from FIVE sources joined on the guard name - settings
/// hooks, git hooks, brain.vw_LiveCheck, the guard constants compiled into kor, and oversight.GuardRefusal over the window.
/// Rules: every refusal in the window lands on exactly one row (the totals are the rows' sum); kor-enforce's refusals are
/// split per check by GuardRefusal.Rule ("brain.Check #N"), a rule naming no live check gets its own row, said, and one
/// that names no check at all lands on "kor-enforce (rule names no check)"; a guard name no other source knows is a row
/// marked unmapped, never dropped; a gate with no GuardRefusal call, or whose name has no row ever, is marked logs nothing;
/// a wired gate whose judged refusals in the window are more than a third wrong is printed FLAGGED FOR CUT (Ian's rule 4,
/// <see cref="VerdictOf"/>) - it flags, it never cuts.
/// DOES NOT: judge a refusal; see a gate that is neither wired, compiled nor logged; split any guard but kor-enforce by
/// rule (bash's rules are one row). The --repo filter counts a refusal by its Repo column, so rows logged from a worktree
/// (Repo 'agent-...' or 'Operations-x') or with no Repo are counted only without --repo.
/// SAME-CLASS FAULT IT WOULD MISS: a gate whose script logs under a name it builds at run time shows as "logs nothing" while
/// its refusals show as a separate unmapped row.
/// </summary>
public static class GateList
{
    public const string Unattributed = "kor-enforce (rule names no check)";

    private sealed class Acc
    {
        public required string Name;
        public readonly SortedSet<char> Sources = new();
        public readonly SortedSet<string> Carriers = new(StringComparer.Ordinal);
        public readonly SortedDictionary<string, SortedSet<string>> Fires = new(StringComparer.Ordinal);
        public readonly SortedSet<string> Repos = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Notes = new();
        public bool Logs, Unmapped;
        public int Refusals, Right, Wrong, Unjudged;
        public int? CheckId;
        public string? Compiled;

        public void Fire(string ev, string? matcher)
        {
            if (!Fires.TryGetValue(ev, out var m)) Fires[ev] = m = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var part in (matcher ?? "*").Split('|')) m.Add(part.Length == 0 ? "*" : part);
        }
    }

    public static GateReport Build(GateInputs x)
    {
        var gates = new Dictionary<string, Acc>(StringComparer.OrdinalIgnoreCase);
        Acc Get(string name) => gates.TryGetValue(name, out var a) ? a : gates[name] = new Acc { Name = name };

        // (a) settings hooks and (e) git hooks
        var enforceRepos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // repo -> its enforce --module
        var enforceFires = new List<(string Repo, string Event, string? Matcher)>();
        var wiredCarriers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var h in x.Hooks)
        {
            var (carrier, script) = GateCatalog.CarrierOf(h.Command, x.RepoDirs.GetValueOrDefault(h.Repo));
            wiredCarriers.Add(carrier);
            var names = script is null ? null : x.ScriptNames(script);
            if (carrier == "kor enforce")
            {
                var args = EnrollCheckArgs(h.Command);
                var i = args.IndexOf("--module");
                enforceRepos[h.Repo] = i >= 0 && i + 1 < args.Count ? args[i + 1] : h.Repo;
                enforceFires.Add((h.Repo, h.Event, h.Matcher));
            }
            foreach (var g in GateCatalog.GatesOf(carrier, names))
            {
                if (g.Name == CheckStore.Guard) continue;   // its refusals are split per check below
                var a = Get(g.Name);
                a.Sources.Add(h.Source == "git" ? 'g' : 'h');
                a.Carriers.Add(carrier);
                a.Fire(h.Event, h.Matcher);
                a.Repos.Add(h.Repo);
                a.Logs |= g.Logs;
                if (script is not null && names is null && !a.Notes.Contains("script source not read: " + script))
                    a.Notes.Add("script source not read: " + script);
            }
        }

        // (c) compiled guard names
        foreach (var c in x.Compiled)
        {
            if (c.Name == CheckStore.Guard) continue;
            var a = Get(c.Name);
            a.Sources.Add('c');
            a.Compiled = c.File;
            a.Logs = true;
            var verbs = GateCatalog.KorVerbGates.Where(v => v.Value.Any(g => g.Name == c.Name)).Select(v => v.Key).ToList();
            if (verbs.Count == 0) a.Notes.Add($"compiled in {c.Type} but no kor verb in GateCatalog.KorVerbGates carries it");
            foreach (var v in verbs.Where(v => GateCatalog.ByHand.Contains(v) && !wiredCarriers.Contains(v)))
            {
                a.Carriers.Add(v + " (by hand)");
                if (!a.Sources.Contains('h') && !a.Sources.Contains('g')) a.Notes.Add($"not a hook: runs when {v} is run");
            }
        }

        // (b) live checks: each its own gate, carried by kor enforce where its module reaches
        foreach (var k in x.Checks.OrderBy(k => k.Id))
        {
            var a = Get(CheckStore.RuleName(k.Id));
            a.Sources.Add('k');
            a.CheckId = k.Id;
            a.Logs = true;
            a.Carriers.Add("kor enforce");
            foreach (var (repo, module) in enforceRepos)
                if (k.Module.Equals("Office", StringComparison.OrdinalIgnoreCase) || k.Module.Equals(module, StringComparison.OrdinalIgnoreCase))
                {
                    a.Repos.Add(repo);
                    foreach (var f in enforceFires.Where(f => f.Repo == repo && EnrollCheck.Covers(f.Matcher, k.Tool)))
                        a.Fire(f.Event, k.Tool);
                }
            a.Notes.Add($"{k.Module} {k.Tool}: {Clip(k.Pattern, 90)}");
        }

        // (d) refusals in the window
        foreach (var r in x.Refusals.Where(r => GuardLog.Counted(r, x.Since)
                                              && (x.Repo is null || string.Equals(r.Repo, x.Repo, StringComparison.OrdinalIgnoreCase))))
        {
            Acc a;
            if (string.Equals(r.Guard, CheckStore.Guard, StringComparison.OrdinalIgnoreCase))
            {
                if (CheckIdOf(r.Rule) is { } id)
                {
                    var name = CheckStore.RuleName(id);
                    if (!gates.ContainsKey(name))
                    {
                        a = Get(name);
                        a.CheckId = id;
                        a.Carriers.Add("kor enforce");
                        a.Notes.Add($"no live check #{id} (retired or removed): its refusals stay on this row");
                    }
                    a = gates[name];
                }
                else
                {
                    a = Get(Unattributed);
                    a.Carriers.Add("kor enforce");
                    var why = $"Rule '{Clip(r.Rule ?? "(none)", 60)}' names no brain.Check: not attributable to one check";
                    if (!a.Notes.Contains(why)) a.Notes.Add(why);
                }
            }
            else
            {
                if (!gates.ContainsKey(r.Guard))
                {
                    a = Get(r.Guard);
                    a.Unmapped = true;
                    a.Notes.Add("unmapped: no settings hook, git hook, live check or compiled guard carries this name");
                }
                a = gates[r.Guard];
            }
            a.Sources.Add('r');
            a.Logs = true;
            a.Refusals++;
            switch (r.Judgement)
            {
                case "right": a.Right++; break;
                case "wrong": a.Wrong++; break;
                default: a.Unjudged++; break;
            }
        }

        // logs nothing: no GuardRefusal call on any path, or a name with no row ever
        foreach (var a in gates.Values.Where(a => a.CheckId is null && a.Name != Unattributed))
        {
            if (!a.Logs) a.Notes.Add("logs nothing: no GuardRefusal call");
            else if (!x.NamesEver.Contains(a.Name)) a.Notes.Add($"logs nothing: 0 GuardRefusal rows ever as '{a.Name}'");
        }

        var rows = gates.Values
            .Where(a => x.Repo is null || a.Repos.Contains(x.Repo) || a.Refusals > 0)
            .OrderBy(a => a.Unmapped ? 2 : a.CheckId is not null || a.Name == Unattributed ? 1 : 0)
            .ThenBy(a => a.CheckId ?? int.MaxValue)
            .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .Select(a => (a, v: VerdictOf(a.Right, a.Wrong, a.Unjudged, Wired(a))))   // one call per row (review 7179)
            .Select(t => new Gate(t.a.Name, new string(t.a.Sources.ToArray()), t.a.Carriers.ToList(),
                                  t.a.Fires.Select(f => $"{f.Key}[{string.Join("|", f.Value)}]").ToList(),
                                  (x.Repo is null ? t.a.Repos : t.a.Repos.Where(r => r.Equals(x.Repo, StringComparison.OrdinalIgnoreCase))).ToList(),
                                  t.a.Refusals, t.a.Right, t.a.Wrong, t.a.Unjudged, t.a.Unmapped,
                                  t.a.Notes.Any(n => n.StartsWith("logs nothing", StringComparison.Ordinal)), t.a.CheckId, t.a.Compiled, t.a.Notes.ToList(),
                                  t.v.Verdict, t.v.Text))
            .ToList();
        var totals = new GateTotals(rows.Count, rows.SelectMany(g => g.Repos).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                                    rows.Sum(g => g.Refusals), rows.Sum(g => g.Right), rows.Sum(g => g.Wrong), rows.Sum(g => g.Unjudged),
                                    rows.Count(g => g.Unmapped), rows.Count(g => g.LogsNothing), rows.Count(g => g.Verdict == FlaggedForCut));
        var counted = x.Refusals.Count(r => GuardLog.Counted(r, x.Since));
        var test = x.Refusals.Count(r => r.RefusedAt >= x.Since && (GuardLog.IsTest(r.Guard) || GuardLog.IsTest(r.Repo)));
        var sources = new List<string>
        {
            $"settings hooks: {x.Hooks.Count(h => h.Source == "settings")} command lines in {x.Hooks.Where(h => h.Source == "settings").Select(h => h.Repo).Distinct().Count()} of {x.Repos.Count} repos",
            $"git hooks: {x.Hooks.Count(h => h.Source == "git")} lines that run a .py or kor, in {x.Hooks.Where(h => h.Source == "git").Select(h => h.Repo).Distinct().Count()} of {x.Repos.Count} repos",
            $"brain.vw_LiveCheck: {x.Checks.Count} live checks",
            $"compiled guard names: {x.Compiled.Count} distinct (const Guard / *GuardName in kor)",
            $"oversight.GuardRefusal: {counted} rows in the window ({test} test rows left out)" +
            (x.Repo is null ? "" : $", {x.Refusals.Count(r => GuardLog.Counted(r, x.Since) && string.Equals(r.Repo, x.Repo, StringComparison.OrdinalIgnoreCase))} with Repo = {x.Repo}"),
        };
        return new GateReport(rows, totals, x.Days, x.Since, x.Repo, sources);
    }

    public const string FlaggedForCut = "FLAGGED FOR CUT";
    public const string AlreadyUnwired = "already unwired";
    public const string UnjudgedOnly = "unjudged";

    // still runs: a settings or git hook carries it, it is a live brain.Check, or a by-hand verb runs it. A gate known only
    // by its refusals (unmapped), a retired check, or a compiled name nothing runs is already unwired.
    private static bool Wired(Acc a) =>
        a.Sources.Contains('h') || a.Sources.Contains('g') || a.Sources.Contains('k') || a.Carriers.Any(c => c.EndsWith(" (by hand)", StringComparison.Ordinal));

    /// <summary>
    /// Ian's rule 4 (26 Dec 2026, #164099): a gate whose JUDGED refusals in the window are more than a third wrong is flagged
    /// for cut - wrong / (right + wrong) &gt; 1/3, computed integer-safe as 3 * wrong &gt; right + wrong, never divided by all
    /// refusals (unjudged ones count for neither side). Exactly one third is not flagged. A gate no longer wired that would
    /// be flagged says "already unwired" instead. A gate with refusals but none judged says "unjudged" - never flagged.
    /// Text carries the counts beside the verdict ("wrong 1 of 1 judged, 12 unjudged"); a gate with every refusal judged and
    /// under the line gets no verdict, and so does one with no refusals. It FLAGS: nothing here cuts or unwires anything.
    /// DOES NOT: weigh how many refusals were judged (1 wrong of 1 judged flags), or look outside the --days window.
    /// </summary>
    public static (string? Verdict, string? Text) VerdictOf(int right, int wrong, int unjudged, bool wired)
    {
        var judged = right + wrong;
        var counts = $"wrong {wrong} of {judged} judged, {unjudged} unjudged";
        if (judged == 0) return unjudged == 0 ? (null, null) : (UnjudgedOnly, $"{UnjudgedOnly}: {counts}");
        if (3 * wrong > judged) return wired ? (FlaggedForCut, $"{FlaggedForCut}: {counts}") : (AlreadyUnwired, $"{AlreadyUnwired}: {counts}");
        return unjudged == 0 ? (null, null) : (null, counts);
    }

    /// <summary>The check id in a kor-enforce Rule ("brain.Check #N", CheckStore.RuleName), or null.</summary>
    public static int? CheckIdOf(string? rule)
    {
        const string prefix = "brain.Check #";
        return rule is not null && rule.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(rule[prefix.Length..], out var id) ? id : null;
    }

    /// <summary>vw_GuardWeek against the rows kor gates counted for the same 7 days, per guard (all repos): "agrees for X of
    /// Y guards", or each guard that differs. A row landing between the two reads, or exactly at the edge, can differ.</summary>
    public static string WeekAgreement(IReadOnlyList<GuardWeekRow> view, IReadOnlyList<RefusalRow> rows, DateTimeOffset since)
    {
        var mine = rows.Where(r => GuardLog.Counted(r, since)).GroupBy(r => r.Guard, StringComparer.OrdinalIgnoreCase)
                       .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var theirs = view.Where(v => v.Guard is not null).ToDictionary(v => v.Guard!, v => v.Refusals ?? 0, StringComparer.OrdinalIgnoreCase);
        var names = mine.Keys.Union(theirs.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        var differ = names.Where(n => mine.GetValueOrDefault(n) != theirs.GetValueOrDefault(n)).ToList();
        return differ.Count == 0
            ? $"{GuardLog.WeekView}: agrees for {names.Count} of {names.Count} guards"
            : $"{GuardLog.WeekView}: agrees for {names.Count - differ.Count} of {names.Count} guards; differs: " +
              string.Join(", ", differ.Select(n => $"{n} view {theirs.GetValueOrDefault(n)} vs {mine.GetValueOrDefault(n)}"));
    }

    public static string RepoLetters(IEnumerable<string> repos) =>
        new(repos.Select(r => GateCatalog.RepoLetters.TryGetValue(r, out var c) ? c : '?').OrderBy(c => "FODRNBWS?".IndexOf(c)).ToArray());

    /// <summary>The text form: header, sources, legend, one line per gate, the totals line, then any extra lines.</summary>
    public static List<string> Text(GateReport rep, IEnumerable<string>? extra = null)
    {
        var l = new List<string>
        {
            $"kor gates - every gate and its refusals in the last {rep.Days} day(s), since {rep.Since.ToLocalTime():yyyy-MM-dd HH:mm zzz}" +
            (rep.Repo is null ? "" : $", repo {rep.Repo} only"),
        };
        l.AddRange(rep.SourceLines.Select(s => "  source " + s));
        l.Add("  repos: " + string.Join(", ", GateCatalog.RepoLetters.Select(kv => $"{kv.Value} {kv.Key}")) +
              "   SRC: h settings hook, g git hook, k live check, c compiled guard name, r refused in window");
        var w = rep.Gates.Select(g => g.Name.Length).Append(4).Max();
        l.Add($"{"GATE".PadRight(w)} {"REF",5} {"RIGHT",5} {"WRONG",5} {"UNJ",5}  {"REPOS",-7}  {"SRC",-5}  CARRIER | FIRES | [compiled in] | NOTES");
        foreach (var g in rep.Gates)
        {
            var notes = g.Notes.Count == 0 ? "" : " | " + string.Join("; ", g.Notes);
            var fires = g.Fires.Count == 0 ? "-" : string.Join(" ", g.Fires);
            var verdict = g.VerdictText is null ? "" : " | " + g.VerdictText;
            l.Add($"{g.Name.PadRight(w)} {g.Refusals,5} {g.Right,5} {g.Wrong,5} {g.Unjudged,5}  {RepoLetters(g.Repos),-7}  {g.Sources,-5}  " +
                  $"{(g.Carriers.Count == 0 ? "-" : string.Join(", ", g.Carriers))} | {fires}{(g.Compiled is null ? "" : " | " + g.Compiled)}{verdict}{notes}");
        }
        var t = rep.Totals;
        l.Add($"gates {t.Gates}, live in {t.LiveRepos} repos, refusals {t.Refusals} (right {t.Right}, wrong {t.Wrong}, unjudged {t.Unjudged}); " +
              $"unmapped {t.Unmapped}; logs nothing {t.LogsNothing}");
        var flagged = rep.Gates.Where(g => g.Verdict == FlaggedForCut).ToList();
        l.Add(flagged.Count == 0
            ? $"{FlaggedForCut}: 0 of {rep.Gates.Count} gates (rule 4: judged refusals in the window more than a third wrong)"
            : $"{FlaggedForCut}: {flagged.Count} of {rep.Gates.Count} gates (rule 4: judged refusals in the window more than a third wrong) - " +
              string.Join(", ", flagged.Select(g => $"{g.Name} ({g.Wrong} of {g.Right + g.Wrong})")) + "; flagged, not cut");
        if (extra is not null) l.AddRange(extra);
        return l;
    }

    public static string Json(GateReport rep, IEnumerable<string>? extra = null) =>
        JsonSerializer.Serialize(new
        {
            days = rep.Days, since = rep.Since, repo = rep.Repo, sources = rep.SourceLines, gates = rep.Gates, totals = rep.Totals,
            checks = extra?.ToList() ?? new List<string>(),
        }, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    private static List<string> EnrollCheckArgs(string command)
    {
        var i = command.IndexOf(" enforce", StringComparison.Ordinal);
        return i < 0 ? new List<string>() : EnrollCheck.SplitArgs(command[i..]);
    }

    private static string Clip(string s, int n)
    {
        var one = s.ReplaceLineEndings(" ");
        return one.Length <= n ? one : one[..(n - 3)] + "...";
    }
}
