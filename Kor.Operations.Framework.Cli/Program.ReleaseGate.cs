using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Kor.Operations.Framework.Records;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// <c>kor release-gate</c> (row 10473; Ian, 21 Dec: "I want this to be unimpeachable data. It HAS to be."): the Operations app and the
/// MCP server are not released while any Financials figure is unproved against live Deltek. It runs the live Deltek proof
/// (DeltekProofLiveTests) for the commit being released, reads the result file that run wrote, prints the counts and returns 0 only
/// when <see cref="ReleaseGate.Judge"/> finds nothing. The release scripts call it, from the release worktree's own source, and stop
/// on a non-zero exit; they hold no rule of their own.
/// <c>kor release-gate stamp --package DIR</c> is the second call, after a publish: it records the proved commit beside the package.
/// COVERS: the live variable, the tree being clean, the proof's own exit code and failed tests, the result file being this run's and
/// this commit's, the US dollar rates each side read, how the read was settled, every metric and every case held to its own counts and to
/// the proof's two checked-in lists (proof-groups.txt, proof-metrics.txt), and with --skip-publish the package's record.
/// Deltek is in use all day (Ian, 23 Dec), so a table that moved is printed and is no reason by itself: a case it moved under was read
/// again until the app equalled one unmoving Deltek figure, and a case that never did is refused by name (the proof's Settlement.cs).
/// A package already proved is proved once: --skip-publish on a clean tree at the commit of the package's record, with the recorded dll in the
/// folder and the zip and a record under a day old, passes on that record, and a package that fails its record is refused at once (Ian, 24 Dec:
/// V43 was staged with the proof and shipped with the same proof again, twelve minutes for nothing).
/// DOES NOT COVER: what the proof itself does not compare (see DeltekProofLiveTests); a release done by hand without these steps;
/// a package's other files (the record holds the hash of Kor.Operations.App.dll only).
/// A same-class fault it would NOT catch: sources edited and put back between the gate and the publish (the stamp sees a clean tree).
/// </summary>
public static partial class Program
{
    private static int ReleaseGateVerb(string[] args, TextWriter output, TextWriter error)
    {
        ReleaseGate.Request request;
        try { request = ReleaseGate.Request.Parse(args); }
        catch (ArgumentException e) { error.WriteLine($"release-gate: {e.Message}"); error.WriteLine("usage: " + ReleaseGate.Usage); return 2; }
        return request.Stamp
            ? ReleaseGate.Stamp(request, output)
            : ReleaseGate.Gate(request, Environment.GetEnvironmentVariable, ReleaseGate.RunProof, output).Pass ? 0 : 1;
    }
}

internal static class ReleaseGate
{
    internal const string Usage = "kor release-gate [--repo DIR] [--package DIR [--package-zip FILE] [--skip-publish]]   (0 = every Financials figure is proved for this commit; anything else refuses)\n"
        + "       kor release-gate stamp --package DIR [--repo DIR]   (after a publish: records the proved commit beside the package)";

    internal const string LiveVariable = "KOR_FINANCIALS_RENDER_LIVE";
    /// <summary>The test seam. An environment variable, so no argument of a release script reaches it; whatever its value, the gate refuses.</summary>
    internal const string SeamVariable = "KOR_RELEASE_GATE_SEAM";
    internal const string SeamDifference = "made-up-difference", SeamUnreachable = "deltek-unreachable";
    /// <summary>The result file's format: 2 says how each case was settled; 3 (third Codex review, 23 Dec) also says which US dollar rates
    /// each side read, and the gate holds every case to its own counts. An older one is refused.</summary>
    internal const int ResultSchema = 3;
    /// <summary>The words for the rates a side read: KOR's stored tables, or the constants of the settings (a failed read, or no tables).</summary>
    internal const string StoredRates = "stored";
    /// <summary>The proof's two checked-in lists, from the release worktree's root.</summary>
    internal const string GroupListFile = @"Kor.Operations.App\Kor.Transmittals.App.Tests\Financials\DeltekProof\proof-groups.txt",
        MetricListFile = @"Kor.Operations.App\Kor.Transmittals.App.Tests\Financials\DeltekProof\proof-metrics.txt";
    /// <summary>How a metric is filed in proof-metrics.txt, and the status the result must then give it.</summary>
    internal static readonly IReadOnlyDictionary<string, string> FiledAs = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["proof"] = "proved", ["reason"] = "has a reason", ["being removed"] = "being removed",
    };
    /// <summary>How a case was settled, in the proof's words (Settlement): by the first read, or by reading it again up to MostReadAgain times.</summary>
    internal const string FirstRead = "first read", ReadAgain = "read again", NotSettled = "not settled", NotReadAgain = "not read again";
    internal const int MostReadAgain = 3;
    /// <summary>
    /// A case the proof COMPARED and found empty on both sides today (the proof's DeltekProofResult.NoneOnEitherSide). It passes only
    /// with appRows 0, deltekRows 0 and the proof's words for what was compared; it is printed on every run with 0 = 0. It is not
    /// "not reached", which is a comparison that never ran and always refuses.
    /// </summary>
    internal const string NoneOnEitherSide = "none on either side";
    /// <summary>How old a package's record may be and still stand for the proof. Older: Deltek is read again. Counted from the stamp, which may
    /// follow the proof by up to two hours.</summary>
    internal static readonly TimeSpan RecordStands = TimeSpan.FromHours(24);
    internal const string AppDll = "Kor.Operations.App.dll", AppExe = "Kor.Operations.App.exe";
    internal const string ProofProject = @"Kor.Operations.App\Kor.Transmittals.App.Tests\Kor.Operations.App.Tests.csproj";
    internal const string ProofFilter = "FullyQualifiedName~Kor.Operations.App.Tests.Financials.DeltekProof.DeltekProofLiveTests";

    /// <summary>
    /// The ONLY cases that may differ: Collections is paused (Ian, 21 Dec), and these two read the INSTALLED MCP server, which is
    /// not the commit being released. Printed on every run with what each did. A name here excuses nothing else.
    /// </summary>
    internal static readonly IReadOnlyList<string> PausedCollectionsCases = new[]
    {
        "7 Collections / installed server / Original [$]",
        "7 Collections / installed server / Outstanding [$]",
    };
    /// <summary>The one test that may fail, by its whole name, once, and only when the cases above are what its message lists.</summary>
    internal const string PausedCollectionsTest = "Kor.Operations.App.Tests.Financials.DeltekProof.DeltekProofLiveTests.S7_Collections";
    /// <summary>The two counts KOR keeps outside Deltek (ProofRegistry.NotKeptInDeltek): the only cases that may say "cannot be proved".</summary>
    internal static readonly IReadOnlyList<string> NotKeptInDeltek = new[]
    {
        "7 Collections / cases / active cases, not in Deltek [n]",
        "7 Collections / cases / all cases, not in Deltek [n]",
    };
    /// <summary>The three groups that may be empty on both sides (ProofRegistry.MayBeEmpty): the only cases that may say "none on either side".</summary>
    internal static readonly IReadOnlyList<string> MayBeEmpty = new[]
    {
        "9 Analytics / Performance Summary / working, time corrections [h]",
        "9 Analytics / Performance Summary / Possible earlier ID [n]",
        "9 Analytics / Performance Summary / saved grades, first to last, KOR rows [n]",
    };
    internal const string DiffersAssert = "figures differ from Deltek";

    internal sealed record Request(string Repo, string? Package, string? PackageZip, bool SkipPublish, bool Stamp)
    {
        internal static Request Parse(string[] args)
        {
            string? repo = null, package = null, zip = null;
            bool skip = false, stamp = false;
            for (var i = 1; i < args.Length; i++)
            {
                string Value() => i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
                switch (args[i])
                {
                    case "stamp" when i == 1: stamp = true; break;
                    case "--repo": repo = Value(); break;
                    case "--package": package = Value(); break;
                    case "--package-zip": zip = Value(); break;
                    case "--skip-publish": skip = true; break;
                    default: throw new ArgumentException($"unknown argument '{args[i]}'");
                }
            }
            if (stamp && package is null) throw new ArgumentException("stamp needs --package DIR");
            if ((zip is not null || skip) && package is null) throw new ArgumentException("--package-zip and --skip-publish need --package DIR");
            return new Request(Path.GetFullPath(repo ?? Environment.CurrentDirectory), package is null ? null : Path.GetFullPath(package), zip is null ? null : Path.GetFullPath(zip), skip, stamp);
        }

        /// <summary>The record of what was proved, beside the package (never inside it: the package is what ships).</summary>
        internal string? RecordPath => Package is null ? null : Package.TrimEnd('\\', '/') + ".proved.json";
        /// <summary>A package that is to be shipped as it is, not published again. Whether it is THERE is judged, never assumed: a missing one refuses (H3).</summary>
        internal bool Reuses => SkipPublish && Package is not null;
        internal string PassPath => Path.Combine(Repo, "TestResults", "release-gate", "passed.json");
    }

    /// <summary>What one run of the proof left: its exit code, its tests by outcome, and the result file's text (null: none from this run).</summary>
    internal sealed record ProofOutcome(int ExitCode, int Passed, int Skipped, IReadOnlyList<(string Test, string Message)> Failed, string? ResultJson, DateTimeOffset Started, string Log);

    /// <summary>The package being reused: its folder, whether the app's exe is in it, its record's text (null: none) and the hashes of the app's dll in the folder and in the zip (null: not there).</summary>
    internal sealed record PackageFacts(string Folder, bool HasExe, string RecordPath, string? RecordJson, string? FolderDllSha256, bool HasZip, string? ZipDllSha256);

    /// <summary>The proof's two checked-in lists, read from the release worktree: every figure group as a pattern with how many groups it
    /// stands for (proof-groups.txt), and every metric key with how it is filed (proof-metrics.txt: proof, reason or being removed).</summary>
    internal sealed record ProofLists(IReadOnlyDictionary<string, int> Groups, IReadOnlyDictionary<string, string> Metrics);

    internal sealed record Facts(string Commit, string DirtyFiles, string? Live, string? Seam, ProofOutcome? Proof, PackageFacts? Reused, ProofLists? Lists = null);

    /// <summary>Commit is the release commit the verdict is about.</summary>
    internal sealed record Verdict(bool Pass, IReadOnlyList<string> Reasons, IReadOnlyList<string> Lines, string Commit);

    /// <summary>
    /// The one place the rule lives. Every reason found is listed; an empty list is the only pass. A proof that did not run, a file
    /// that cannot be read and a field that is missing are each a reason: nothing here reads an absence as a pass.
    /// </summary>
    internal static Verdict Judge(Facts f)
    {
        var why = new List<string>();
        var lines = new List<string>();
        if (f.Seam is not null) why.Add($"the test seam is set ({SeamVariable}={f.Seam}): its proof outcome is made up, and a seam run never passes");
        if (f.Live != "1") why.Add($"{LiveVariable} is not 1, so the live Deltek proof did not run (this gate never sets it)");
        if (f.Commit.Length == 0) why.Add("the release commit could not be read from git");
        if (f.DirtyFiles.Length > 0) why.Add($"the release worktree has uncommitted changes, so the commit is not what would ship: {OneLineOf(f.DirtyFiles)}");

        if (f.Proof is null)
        {
            why.Add("the proof did not run");
            lines.Add("metrics: not counted, the proof did not run (so the metrics being removed are not known either)");
            foreach (var name in PausedCollectionsCases) lines.Add($"  allowed to differ | {name} | in this run: the proof did not run");
        }
        else JudgeProof(f, f.Proof, why, lines);

        if (f.Reused is { } p) JudgePackage(f, p, why, lines);
        return new Verdict(why.Count == 0, why, lines, f.Commit);
    }

    private static void JudgeProof(Facts f, ProofOutcome run, List<string> why, List<string> lines)
    {
        if (run.Skipped > 0) why.Add($"{run.Skipped} proof tests were skipped");
        if (run.Passed + run.Failed.Count == 0) why.Add($"no proof test ran (exit code {run.ExitCode})");
        if (run.ResultJson is null) { why.Add($"the proof left no result file in this run (exit code {run.ExitCode})"); return; }

        JsonElement root;
        try { root = JsonDocument.Parse(run.ResultJson).RootElement.Clone(); }
        catch (JsonException e) { why.Add($"the result file is not readable: {e.Message}"); return; }
        if (root.ValueKind != JsonValueKind.Object) { why.Add("the result file is not readable: it is not a JSON object"); return; }
        string Text(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

        if (Text("source") != "live") why.Add($"the result's source is '{Text("source")}', not live");
        if (!root.TryGetProperty("dirty", out var dirty) || dirty.ValueKind != JsonValueKind.False) why.Add("the result says the proof was built from sources with uncommitted changes (dirty is not false)");
        if (f.Commit.Length == 0 || !string.Equals(Text("commit"), f.Commit, StringComparison.OrdinalIgnoreCase)) why.Add($"the result is of commit '{Text("commit")}', not the release commit {f.Commit}");
        var floor = run.Started.AddSeconds(-1);
        if (!DateTimeOffset.TryParse(Text("startedAt"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var started)) why.Add($"the result's startedAt '{Text("startedAt")}' is not a time");
        else if (started < floor) why.Add($"the result file is not from this run: it started {started:yyyy-MM-dd HH:mm:ss}, this run {run.Started:yyyy-MM-dd HH:mm:ss}");
        if (Whole(root, "schema") != ResultSchema) why.Add($"the result file's format is {Shown(Whole(root, "schema"))}, not {ResultSchema}: it does not say how the read was settled");
        if (!root.TryGetProperty("partsNotReached", out var parts) || parts.ValueKind != JsonValueKind.Array) why.Add("the result has no partsNotReached list");
        else if (parts.GetArrayLength() > 0) why.Add($"{parts.GetArrayLength()} parts of the app were not reached: {string.Join("; ", parts.EnumerateArray().Select(x => x.ToString()))}");

        var metrics = Rows(root, "metrics").Select(m => (Key: Field(m, "key"), Status: Field(m, "status"), Why: Field(m, "why"))).ToList();
        var cases = Rows(root, "cases").Select(c => (Group: Field(c, "group"), Result: Field(c, "result"), Why: Field(c, "why"), App: Whole(c, "appRows"), Deltek: Whole(c, "deltekRows"), SettledBy: Field(c, "settledBy"), Rounds: Whole(c, "rounds"), Pattern: Field(c, "pattern"), RowsOff: Whole(c, "rowsOff"))).ToList();
        JudgeLists(f.Lists is null ? null : f.Lists with { Groups = ListedOn(f.Lists.Groups, started == default ? run.Started : started) }, cases.Select(c => (c.Group, c.Pattern)).ToList(), metrics.Select(m => (m.Key, m.Status)).ToList(), why);
        JudgeRates(root, why, lines);
        JudgeSettlement(root, cases.Select(c => (c.Group, c.Result, c.Why, c.SettledBy, c.Rounds)).ToList(), why, lines);
        int M(string status) => metrics.Count(m => m.Status == status);
        int C(string result) => cases.Count(c => c.Result == result);

        // The counts printed are counted here from the rows; the file's own counts must agree, or the file is not trusted.
        lines.Add($"metrics, {metrics.Count}: proved {M("proved")}, with a stated reason {M("has a reason")}, differs {M("differs")}, not reached {M("not reached")}, cannot be proved {M("cannot be proved")}, being removed {M("being removed")}");
        foreach (var (status, name) in new[] { ("differs", "differs"), ("not reached", "notReached"), ("cannot be proved", "cannotBeProved"), ("proved", "proved"), ("has a reason", "withReason"), ("being removed", "beingRemoved") })
            if (Count(root, "metricCounts", name) != M(status)) why.Add($"the result's metricCounts.{name} ({Count(root, "metricCounts", name)?.ToString(CultureInfo.InvariantCulture) ?? "missing"}) is not its metrics counted ({M(status)})");
        foreach (var (result, name) in new[] { ("differs", "differs"), ("not reached", "notReached"), ("cannot be proved", "cannotBeProved"), ("matched", "matched"), (NoneOnEitherSide, "noneOnEitherSide") })
            if (Count(root, "caseCounts", name) != C(result)) why.Add($"the result's caseCounts.{name} ({Count(root, "caseCounts", name)?.ToString(CultureInfo.InvariantCulture) ?? "missing"}) is not its cases counted ({C(result)})");

        foreach (var m in metrics.Where(m => m.Status == "has a reason")) lines.Add($"  with a stated reason | {m.Key} | {m.Why}");
        foreach (var m in metrics.Where(m => m.Status == "being removed")) lines.Add($"  being removed | {m.Key}");
        var known = new[] { "proved", "has a reason", "being removed" };
        foreach (var m in metrics.Where(m => !known.Contains(m.Status)))
        {
            lines.Add($"  {m.Status} | {m.Key} | {m.Why}");
            why.Add($"metric {m.Key}: {(m.Status.Length == 0 ? "no status" : m.Status)}");
        }
        if (M("proved") == 0) why.Add("no metric is proved");

        lines.Add($"cases, {cases.Count}: matched {C("matched")}, differs {C("differs")}, not reached {C("not reached")}, cannot be proved {C("cannot be proved")}, none on either side {C(NoneOnEitherSide)}");
        foreach (var c in cases.Where(c => c.Result == "cannot be proved")) lines.Add($"  cannot be proved (no metric rests on it) | {c.Group} | {c.Why}");
        foreach (var name in PausedCollectionsCases)
            lines.Add($"  allowed to differ | {name} | in this run: {cases.Where(c => c.Group == name).Select(c => c.Result).DefaultIfEmpty("not in the result").First()}");
        foreach (var c in cases.Where(c => c.Result is not ("matched" or "cannot be proved" or NoneOnEitherSide) && !(c.Result == "differs" && PausedCollectionsCases.Contains(c.Group, StringComparer.Ordinal))))
        {
            lines.Add($"  {c.Result} | {c.Group} | {c.Why}");
            why.Add($"case {c.Group}: {(c.Result.Length == 0 ? "no result" : c.Result)}{(c.SettledBy == NotSettled ? ", " + c.Why : "")}");
        }
        foreach (var c in cases.Where(c => c.Result == NoneOnEitherSide))
        {
            lines.Add($"  {NoneOnEitherSide}, app {Shown(c.App)} = Deltek {Shown(c.Deltek)} | {c.Group} | {c.Why}");
            if (!MayBeEmpty.Contains(c.Group, StringComparer.Ordinal)) why.Add($"case {c.Group}: says {NoneOnEitherSide}, and it is not one of the {MayBeEmpty.Count} groups that may be empty");
            if (c.App != 0 || c.Deltek != 0) why.Add($"case {c.Group}: says {NoneOnEitherSide}, with rows app {Shown(c.App)}, Deltek {Shown(c.Deltek)}");
            else if (c.Why.Trim().Length == 0) why.Add($"case {c.Group}: says {NoneOnEitherSide} and not what was compared");
        }
        if (C("matched") == 0) why.Add("no case matched");
        foreach (var c in cases.Where(c => c.Result == "cannot be proved" && !NotKeptInDeltek.Contains(c.Group, StringComparer.Ordinal)))
            why.Add($"case {c.Group}: cannot be proved, and it is not one of the {NotKeptInDeltek.Count} counts KOR keeps outside Deltek");
        // A case is held to its own counts: a result word beside rows that contradict it is no comparison.
        foreach (var c in cases)
        {
            if (c.App < 0 || c.Deltek < 0 || c.RowsOff < 0 || c.Rounds < 0) why.Add($"case {c.Group}: a count below zero (app rows {Shown(c.App)}, Deltek rows {Shown(c.Deltek)}, rows off {Shown(c.RowsOff)}, reads {Shown(c.Rounds)})");
            if (c.Result != "matched") continue;
            if (c.RowsOff != 0) why.Add($"case {c.Group}: matched, with {Shown(c.RowsOff)} rows off");
            if (c.App is not > 0 || c.App != c.Deltek) why.Add($"case {c.Group}: matched, with rows app {Shown(c.App)}, Deltek {Shown(c.Deltek)}");
        }

        // The proof's own verdict: exit code 0, or the one paused Collections test failing on the named cases and nothing else.
        var pausedDiffer = cases.Where(c => c.Result == "differs" && PausedCollectionsCases.Contains(c.Group, StringComparer.Ordinal)).Select(c => c.Group).ToList();
        var pausedFailures = run.Failed.Count(x => x.Test == PausedCollectionsTest);
        foreach (var (test, message) in run.Failed)
        {
            var excused = test == PausedCollectionsTest && pausedFailures == 1 && pausedDiffer.Count > 0 && ListsOnly(message, pausedDiffer);
            lines.Add($"  proof test failed{(excused ? " (allowed: the paused Collections cases)" : "")} | {test} | {OneLineOf(message)}");
            if (!excused) why.Add($"proof test {test} failed");
        }
        if (run.ExitCode != 0 && run.Failed.Count == 0) why.Add($"the proof run ended with exit code {run.ExitCode} and no failed test to explain it");
        if (run.ExitCode == 0 && run.Failed.Count > 0) why.Add("the proof run ended with exit code 0 and failed tests: its results are not consistent");
    }

    /// <summary>True when a failed comparison's message says how many figures differ and names those cases and no other: "2 of 7 figures
    /// differ from Deltek:" and a line for each, which starts with the case's name.</summary>
    private static bool ListsOnly(string message, IReadOnlyCollection<string> cases)
    {
        var said = message.ReplaceLineEndings("\n").Trim().Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (said.Count < 2 || !said[0].Contains(DiffersAssert, StringComparison.Ordinal) || !int.TryParse(said[0].Split(' ')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return false;
        var named = said.Skip(1).Select(l => cases.FirstOrDefault(c => l == c || l.StartsWith(c + ":", StringComparison.Ordinal))).ToList();
        return named.All(c => c is not null) && named.Distinct(StringComparer.Ordinal).Count() == named.Count && named.Count == n && n == cases.Count;
    }

    /// <summary>The checked-in list on the day the proof ran. The list says six staff periods; the app offers Year to date only from the year's 28th
    /// day, so from 1 to 27 January each of those groups stands for one fewer. Exact on every day: six in early January, or five later, refuses.</summary>
    internal static IReadOnlyDictionary<string, int> ListedOn(IReadOnlyDictionary<string, int> groups, DateTimeOffset ran)
        => ran.DayOfYear >= 28 ? groups
            : groups.ToDictionary(g => g.Key, g => g.Key.StartsWith("8 Staff Utilization / {period} / ", StringComparison.Ordinal) ? g.Value - 1 : g.Value, StringComparer.Ordinal);

    /// <summary>The result's groups and metrics against the two checked-in lists, both ways, and each of them once.</summary>
    private static void JudgeLists(ProofLists? lists, IReadOnlyList<(string Group, string Pattern)> cases, IReadOnlyList<(string Key, string Status)> metrics, List<string> why)
    {
        foreach (var g in cases.GroupBy(c => c.Group, StringComparer.Ordinal).Where(g => g.Count() > 1)) why.Add($"case {g.Key} is in the result {g.Count()} times");
        foreach (var m in metrics.GroupBy(m => m.Key, StringComparer.OrdinalIgnoreCase).Where(m => m.Count() > 1)) why.Add($"metric {m.Key} is in the result {m.Count()} times");
        if (lists is null || lists.Groups.Count == 0 || lists.Metrics.Count == 0)
        {
            why.Add($"the proof's checked-in lists could not be read ({GroupListFile}, {MetricListFile}), so nothing says what the run had to compare");
            return;
        }
        var ran = cases.GroupBy(c => c.Pattern, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        foreach (var p in lists.Groups.Keys.Union(ran.Keys, StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal))
            if (lists.Groups.GetValueOrDefault(p) is var listed && ran.GetValueOrDefault(p) is var held && listed != held) why.Add($"group {p}: the checked-in list has {listed}, the result {held}");
        foreach (var (key, filed) in lists.Metrics)
        {
            var status = metrics.Where(m => m.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Select(m => m.Status).FirstOrDefault();
            if (status is null) why.Add($"metric {key} is on the checked-in list and not in the result");
            else if (FiledAs.Values.Contains(status, StringComparer.Ordinal) && FiledAs.GetValueOrDefault(filed) != status) why.Add($"metric {key} is filed on the checked-in list as {filed}, and the result says '{status}'");
        }
        foreach (var m in metrics.Where(m => !lists.Metrics.Keys.Contains(m.Key, StringComparer.OrdinalIgnoreCase))) why.Add($"metric {m.Key} is not on the checked-in list");
    }

    /// <summary>The US dollar rates each side read. A read that failed leaves the constants of the settings, and constants on both sides agree:
    /// only the stored rates, with days, on both sides pass.</summary>
    private static void JudgeRates(JsonElement root, List<string> why, List<string> lines)
    {
        if (!root.TryGetProperty("rates", out var r) || r.ValueKind != JsonValueKind.Object
            || !r.TryGetProperty("app", out var app) || app.ValueKind != JsonValueKind.Object || !r.TryGetProperty("proof", out var proof) || proof.ValueKind != JsonValueKind.Object)
        {
            why.Add("the result does not say which US dollar rates each side read");
            return;
        }
        static string Said(JsonElement s) => $"{Shown(Whole(s, "days"))} days, {Shown(Whole(s, "finals"))} final";
        static bool Stored(JsonElement s) => Field(s, "source") == StoredRates && Whole(s, "days") is > 0 && Whole(s, "finals") is >= 0;
        lines.Add($"US dollar rates: the app's side '{Field(app, "source")}' ({Said(app)}), the proof's side '{Field(proof, "source")}' ({Said(proof)})");
        if (!Stored(app) || !Stored(proof))
            why.Add($"the US dollar rates were not the stored ones on both sides: the app's side '{Field(app, "source")}', the proof's side '{Field(proof, "source")}' ({Said(app)}; {Said(proof)})");
    }

    /// <summary>
    /// How the read was settled: every table that moved, every case read again and how many times are printed; refused are a file that does
    /// not say, a case left unsettled, and a case that passes without the read that settled it. The paused Collections cases are read once.
    /// </summary>
    private static void JudgeSettlement(JsonElement root, IReadOnlyList<(string Group, string Result, string Why, string SettledBy, int? Rounds)> cases, List<string> why, List<string> lines)
    {
        static string More(int n) => n == 0 ? "the first read" : $"read {n} again";
        if (!root.TryGetProperty("settlement", out var s) || s.ValueKind != JsonValueKind.Object) why.Add("the result does not say how the read was settled");
        else
        {
            var reads = Rows(s, "reads").ToList();
            if (Whole(s, "maxRounds") != MostReadAgain) why.Add($"the result's settlement.maxRounds ({Shown(Whole(s, "maxRounds"))}) is not the gate's ({MostReadAgain})");
            if (reads.Count is 0 or > MostReadAgain + 1 || reads.Where((r, i) => Whole(r, "round") != i || Whole(r, "casesRead") is null || Whole(r, "casesLeft") is null || !r.TryGetProperty("tablesMoved", out var t) || t.ValueKind != JsonValueKind.Array).Any())
                why.Add($"the result does not say how the read was settled: its list of reads is not the first read and up to {MostReadAgain} more, each with the tables that moved");
            else
            {
                int By(string how) => cases.Count(c => c.SettledBy == how);
                lines.Add($"reads: the first and {reads.Count - 1} more; cases settled by the first read {By(FirstRead)}, read again and settled {By(ReadAgain)}, not settled {By(NotSettled)}");
                for (var i = 0; i < reads.Count; i++)
                {
                    var moved = Rows(reads[i], "tablesMoved").Select(x => x.ToString()).ToList();
                    lines.Add($"  tables that moved during {More(i)}: {(moved.Count == 0 ? "none" : string.Join("; ", moved))}");
                }
                foreach (var c in cases.Where(c => c.SettledBy == ReadAgain)) lines.Add($"  read again {Shown(c.Rounds)} time{(c.Rounds == 1 ? "" : "s")} | {c.Group} | {c.Why}");
                foreach (var (how, name) in new[] { (ReadAgain, "readAgain"), (NotSettled, "notSettled") })
                    if (Whole(s, name) != By(how)) why.Add($"the result's settlement.{name} ({Shown(Whole(s, name))}) is not its cases counted ({By(how)})");
                // The reads must follow from each other and from the cases: a read that held nothing settled nothing.
                var (held, still) = (reads.Select(r => Whole(r, "casesRead")!.Value).ToList(), reads.Select(r => Whole(r, "casesLeft")!.Value).ToList());
                for (var i = 0; i < reads.Count; i++)
                {
                    if (held[i] < 0 || still[i] < 0) why.Add($"{More(i)}: a count below zero (cases read {held[i]}, left {still[i]})");
                    if (i > 0 && held[i] != still[i - 1]) why.Add($"{More(i)} says it read {held[i]} cases, and the read before left {still[i - 1]}");
                    if (i > 0 && cases.Count(c => c.SettledBy == ReadAgain && c.Rounds == i) is var here && here > held[i]) why.Add($"{here} cases say {More(i)} settled them, and that read held {held[i]}");
                }
                if (held[0] > cases.Count) why.Add($"the first read says it held {held[0]} cases, and the result holds {cases.Count}");
                if (By(FirstRead) + By(NotReadAgain) is var once && once > held[0] - still[0]) why.Add($"{once} cases say the first read settled them or that they are read once, and the first read held {held[0]} and left {still[0]}");
                if (Whole(reads[^1], "casesLeft") is > 0 and var left) why.Add($"{left} cases were left unsettled by the last read");
                foreach (var c in cases.Where(c => c.SettledBy == ReadAgain && !(c.Rounds >= 1 && c.Rounds < reads.Count))) why.Add($"case {c.Group}: says it was read again {Shown(c.Rounds)} times, and the result holds {reads.Count - 1} reads again");
            }
        }
        foreach (var c in cases.Where(c => c.Result is "matched" or NoneOnEitherSide && !(c.SettledBy == ReadAgain || (c.SettledBy == FirstRead && c.Rounds == 0))))
            why.Add($"case {c.Group}: {c.Result}, and the result does not say which read settled it ('{c.SettledBy}', {Shown(c.Rounds)})");

        // A GL line Deltek itself does not tie: both sides worked it out, so it is no reason to refuse, and nobody may miss it.
        if (!root.TryGetProperty("unexplainedLines", out var u) || u.ValueKind != JsonValueKind.Array) why.Add("the result has no unexplainedLines list");
        else
        {
            lines.Add($"GL lines whose ledger rows do not add up to the posted line at any posting run, in Deltek itself: {u.GetArrayLength()}");
            foreach (var l in u.EnumerateArray()) lines.Add($"  not explained by posting order | {l}");
        }
    }

    private static void JudgePackage(Facts f, PackageFacts p, List<string> why, List<string> lines)
    {
        lines.Add($"package reused, not published again: its record is {p.RecordPath}");
        if (!p.HasExe) why.Add($"the package to be reused is not there: no {AppExe} in {p.Folder} (publish again; an old zip beside it is not a substitute)");
        if (p.RecordJson is null) { why.Add($"the package being reused has no record of the commit it was published from ({p.RecordPath})"); return; }
        string commit = "", sha = "";
        var dirty = true;
        try
        {
            var r = JsonDocument.Parse(p.RecordJson).RootElement;
            commit = r.TryGetProperty("commit", out var c) ? c.GetString() ?? "" : "";
            sha = r.TryGetProperty("appDllSha256", out var s) ? s.GetString() ?? "" : "";
            dirty = !r.TryGetProperty("dirty", out var d) || d.ValueKind != JsonValueKind.False;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { why.Add($"the package's record is not readable: {e.Message}"); return; }
        lines.Add($"  package record: commit {commit}, dirty {dirty.ToString().ToLowerInvariant()}");
        if (f.Commit.Length == 0 || !string.Equals(commit, f.Commit, StringComparison.OrdinalIgnoreCase)) why.Add($"the package being reused was published from commit '{commit}', not the commit proved here, {f.Commit}");
        if (dirty) why.Add("the package's record does not say it was published from a clean tree");
        if (sha.Length == 0 || !string.Equals(sha, p.FolderDllSha256, StringComparison.OrdinalIgnoreCase)) why.Add($"the {AppDll} in the package folder is not the one its record was written for");
        if (p.HasZip && (sha.Length == 0 || !string.Equals(sha, p.ZipDllSha256, StringComparison.OrdinalIgnoreCase))) why.Add($"the {AppDll} in the package zip is not the one its record was written for");
    }

    private static IEnumerable<JsonElement> Rows(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : Enumerable.Empty<JsonElement>();
    private static string Field(JsonElement row, string name) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    private static int? Whole(JsonElement row, string name) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;
    private static string Shown(int? n) => n?.ToString(CultureInfo.InvariantCulture) ?? "not stated";
    private static int? Count(JsonElement root, string group, string name) =>
        root.TryGetProperty(group, out var g) && g.ValueKind == JsonValueKind.Object && g.TryGetProperty(name, out var v) && v.TryGetInt32(out var n) ? n : null;
    private static string OneLineOf(string s)
    {
        var t = s.ReplaceLineEndings(" ").Trim();
        return t.Length <= 400 ? t : t[..397] + "...";
    }

    /// <summary>
    /// The gate: gathers the facts, judges them, prints. On a refusal it writes nothing outside TestResults. On a pass it removes the
    /// package's old record (a new publish follows) and leaves the pass that <see cref="Stamp"/> needs. A package passed on its own record
    /// leaves no pass, keeps its record, and needs no live variable: nothing is read from Deltek.
    /// </summary>
    internal static Verdict Gate(Request request, Func<string, string?> env, Func<Request, Func<string, string?>, ProofOutcome> runProof, TextWriter output)
    {
        var commit = Git(request.Repo, "rev-parse HEAD").Trim();
        var dirty = Git(request.Repo, "status --porcelain").Trim();
        var live = env(LiveVariable);
        var seam = env(SeamVariable) is { Length: > 0 } s ? s : null;
        output.WriteLine($"kor release-gate: release commit {commit}, worktree {request.Repo}");

        if (seam is null && commit.Length > 0 && dirty.Length == 0 && ReadPackage(request) is { } package
            && JudgeRecord(new Facts(commit, dirty, live, null, null, package)) is { } onRecord)
        {
            foreach (var l in onRecord.Lines) output.WriteLine(l);
            if (!onRecord.Pass) Refuse(request, onRecord, output);
            return onRecord;
        }

        ProofOutcome? proof = null;
        if (seam is not null)
        {
            output.WriteLine($"TEST SEAM {SeamVariable}={seam}: the proof is NOT run and its outcome below is made up. A seam run always refuses.");
            proof = SeamOutcome(seam, commit);
        }
        else if (live == "1" && commit.Length > 0 && dirty.Length == 0)
        {
            output.WriteLine($"running the live Deltek proof ({ProofFilter}); about twelve minutes, and up to three more reads of what Deltek moved under");
            proof = runProof(request, env);
            output.WriteLine($"proof run: exit code {proof.ExitCode}, {proof.Passed} passed, {proof.Failed.Count} failed, {proof.Skipped} skipped; its output: {proof.Log}");
        }

        var verdict = Judge(new Facts(commit, dirty, live, seam, proof, ReadPackage(request), ReadLists(request.Repo)));
        foreach (var l in verdict.Lines) output.WriteLine(l);
        if (verdict.Pass)
        {
            if (request.Package is not null && !request.Reuses && File.Exists(request.RecordPath)) File.Delete(request.RecordPath!);
            Directory.CreateDirectory(Path.GetDirectoryName(request.PassPath)!);
            File.WriteAllText(request.PassPath, JsonSerializer.Serialize(new { commit, at = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture) }));
            output.WriteLine($"PASSED: every Financials figure is proved against live Deltek for {commit}.");
        }
        else Refuse(request, verdict, output);
        return verdict;
    }

    private static void Refuse(Request request, Verdict verdict, TextWriter output)
    {
        if (File.Exists(request.PassPath)) File.Delete(request.PassPath);
        output.WriteLine($"REFUSED, {verdict.Reasons.Count} reason(s). Nothing may be released from this commit:");
        foreach (var r in verdict.Reasons) output.WriteLine($"  - {r}");
    }

    /// <summary>
    /// The verdict on a package shipped as it is, from its record alone. The record is written only by <see cref="Stamp"/>, after a pass, so it
    /// is that pass. Refused at once when the package is not the recorded one; null (run the proof) when the record has no time, a time to
    /// come, or is older than <see cref="RecordStands"/>.
    /// </summary>
    private static Verdict? JudgeRecord(Facts f)
    {
        var (why, lines) = (new List<string>(), new List<string>());
        JudgePackage(f, f.Reused!, why, lines);
        if (why.Count > 0) return new Verdict(false, why, lines, f.Commit);
        var root = JsonDocument.Parse(f.Reused!.RecordJson!).RootElement;
        if (!DateTimeOffset.TryParse(Field(root, "stampedAt"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) return null;
        var age = DateTimeOffset.Now - at;
        if (age < TimeSpan.Zero || age > RecordStands) return null;
        lines.Add($"PASSED on the package's record: this commit and this {AppDll} were proved against live Deltek before the package was stamped, {at:yyyy-MM-dd HH:mm}. The proof is not run again.");
        return new Verdict(true, why, lines, f.Commit);
    }

    /// <summary>The proof's two checked-in lists, from the release worktree; null when either is not there or has a line that is not "x | y".</summary>
    internal static ProofLists? ReadLists(string repo)
    {
        static List<string[]>? Read(string path) => !File.Exists(path) ? null
            : File.ReadAllLines(path).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split(" | ", 2)).ToList();
        if (Read(Path.Combine(repo, GroupListFile)) is not { } groups || Read(Path.Combine(repo, MetricListFile)) is not { } metrics) return null;
        if (groups.Concat(metrics).Any(l => l.Length != 2) || groups.Any(l => !int.TryParse(l[0], NumberStyles.None, CultureInfo.InvariantCulture, out _)) || metrics.Any(l => !FiledAs.ContainsKey(l[0]))) return null;
        if (groups.Select(l => l[1].Trim()).Distinct(StringComparer.Ordinal).Count() != groups.Count || metrics.Select(l => l[1].Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != metrics.Count) return null;
        return new ProofLists(groups.ToDictionary(l => l[1].Trim(), l => int.Parse(l[0], CultureInfo.InvariantCulture), StringComparer.Ordinal), metrics.ToDictionary(l => l[1].Trim(), l => l[0], StringComparer.Ordinal));
    }

    /// <summary>The package a request reuses, as it is on disk; null when the request reuses none.</summary>
    internal static PackageFacts? ReadPackage(Request request)
    {
        if (!request.Reuses) return null;
        var record = request.RecordPath!;
        var zipThere = request.PackageZip is not null && File.Exists(request.PackageZip);
        return new PackageFacts(request.Package!, File.Exists(Path.Combine(request.Package!, AppExe)), record, File.Exists(record) ? File.ReadAllText(record) : null, Sha256(Path.Combine(request.Package!, AppDll)), zipThere, zipThere ? ZipSha256(request.PackageZip!) : null);
    }

    /// <summary>
    /// After a publish: writes the record beside the package, only when the gate passed for the commit the tree is still at, clean.
    /// The pass is used once.
    /// </summary>
    internal static int Stamp(Request request, TextWriter output)
    {
        var commit = Git(request.Repo, "rev-parse HEAD").Trim();
        var dirty = Git(request.Repo, "status --porcelain").Trim();
        var why = new List<string>();
        string passed = "";
        var at = DateTimeOffset.MinValue;
        if (!File.Exists(request.PassPath)) why.Add("the gate has not passed in this worktree (no pass to stamp from)");
        else
        {
            try
            {
                var p = JsonDocument.Parse(File.ReadAllText(request.PassPath)).RootElement;
                passed = p.GetProperty("commit").GetString() ?? "";
                at = DateTimeOffset.Parse(p.GetProperty("at").GetString() ?? "", CultureInfo.InvariantCulture);
            }
            catch (Exception e) when (e is JsonException or FormatException or KeyNotFoundException or InvalidOperationException) { why.Add($"the gate's pass is not readable: {e.Message}"); }
            if (why.Count == 0 && (commit.Length == 0 || passed != commit)) why.Add($"the gate passed for commit '{passed}', and the tree is now at {commit}");
            if (why.Count == 0 && DateTimeOffset.Now - at > TimeSpan.FromHours(2)) why.Add($"the gate's pass is from {at:yyyy-MM-dd HH:mm}, more than two hours ago");
        }
        if (dirty.Length > 0) why.Add($"the worktree has uncommitted changes: {OneLineOf(dirty)}");
        var sha = Sha256(Path.Combine(request.Package!, AppDll));
        if (sha is null) why.Add($"no {AppDll} in {request.Package}");
        if (File.Exists(request.PassPath)) File.Delete(request.PassPath);
        if (why.Count > 0)
        {
            output.WriteLine($"kor release-gate stamp: REFUSED, {why.Count} reason(s). The package has no record and may not be shipped:");
            foreach (var r in why) output.WriteLine($"  - {r}");
            return 1;
        }
        File.WriteAllText(request.RecordPath!, JsonSerializer.Serialize(new { commit, dirty = false, appDllSha256 = sha, stampedAt = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture) }, new JsonSerializerOptions { WriteIndented = true }));
        output.WriteLine($"kor release-gate stamp: {request.RecordPath} records commit {commit}, clean, {AppDll} {sha}");
        return 0;
    }

    /// <summary>
    /// Runs the proof in its own process. The live variable is passed on as it is (never set here), KOR_PROOF_CACHE is cleared so
    /// nothing is replayed, and the old result file is deleted first, so a file found afterwards is this run's.
    /// </summary>
    internal static ProofOutcome RunProof(Request request, Func<string, string?> env)
    {
        var work = Path.Combine(request.Repo, "TestResults", "release-gate");
        Directory.CreateDirectory(work);
        var result = env("KOR_PROOF_RESULT") is { Length: > 0 } named ? named : Path.Combine(request.Repo, "TestResults", "deltek-proof-result.json");
        var trx = Path.Combine(work, "proof.trx");
        var log = Path.Combine(work, "proof-run.log");
        foreach (var old in new[] { result, result + ".part", trx, log }) if (File.Exists(old)) File.Delete(old);

        var started = DateTimeOffset.Now;
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = request.Repo, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "test", Path.Combine(request.Repo, ProofProject), "--filter", ProofFilter, "--logger", "trx;LogFileName=proof.trx", "--results-directory", work, "--nologo" }) start.ArgumentList.Add(a);
        start.Environment.Remove("KOR_PROOF_CACHE");
        start.Environment.Remove(SeamVariable);
        start.Environment["KOR_PROOF_RESULT"] = result;
        int exit;
        using (var p = Process.Start(start)!)
        using (var file = new StreamWriter(log))
        {
            var errors = p.StandardError.ReadToEndAsync();
            file.Write(p.StandardOutput.ReadToEnd());
            file.Write(errors.GetAwaiter().GetResult());
            p.WaitForExit();
            exit = p.ExitCode;
        }
        var (passed, skipped, failed) = File.Exists(trx) ? ReadTrx(File.ReadAllText(trx)) : (0, 0, new List<(string, string)>());
        return new ProofOutcome(exit, passed, skipped, failed, File.Exists(result) ? File.ReadAllText(result) : null, started, log);
    }

    internal static (int Passed, int Skipped, List<(string Test, string Message)> Failed) ReadTrx(string xml)
    {
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        var results = XDocument.Parse(xml).Descendants(ns + "UnitTestResult").ToList();
        string Outcome(XElement r) => (string?)r.Attribute("outcome") ?? "";
        var failed = results.Where(r => Outcome(r) is not ("Passed" or "NotExecuted"))
            .Select(r => ((string?)r.Attribute("testName") ?? "", r.Descendants(ns + "Message").FirstOrDefault()?.Value ?? Outcome(r))).ToList();
        return (results.Count(r => Outcome(r) == "Passed"), results.Count(r => Outcome(r) == "NotExecuted"), failed);
    }

    /// <summary>
    /// A made-up outcome for showing a refusal without a live read. Both go through <see cref="Judge"/>, which refuses any seam run
    /// first, whatever the outcome says.
    /// </summary>
    internal static ProofOutcome SeamOutcome(string seam, string commit)
    {
        var unreachable = seam == SeamUnreachable;
        var status = unreachable ? "not reached" : "differs";
        const string group = "0 Made up / a figure that does not exist [$]";
        var json = JsonSerializer.Serialize(new
        {
            schema = ResultSchema, source = "live", commit, dirty = false,
            startedAt = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
            deltekReadOn = "",
            settlement = unreachable ? null : new { maxRounds = MostReadAgain, reads = new[] { new { round = 0, tablesMoved = Array.Empty<string>(), casesRead = 2, casesLeft = 0 } }, readAgain = 0, notSettled = 0 },
            rates = new { app = new { source = "made up", days = 0, finals = 0 }, proof = new { source = "made up", days = 0, finals = 0 } },
            partsNotReached = Array.Empty<string>(), unexplainedLines = Array.Empty<string>(),
            caseCounts = new { all = 2, matched = unreachable ? 0 : 1, differs = unreachable ? 0 : 1, cannotBeProved = 0, notReached = unreachable ? 2 : 0, noneOnEitherSide = 0 },
            metricCounts = new { all = 2, proved = unreachable ? 0 : 1, matchedInReplayOnly = 0, differs = unreachable ? 0 : 1, notReached = unreachable ? 2 : 0, cannotBeProved = 0, withReason = 0, beingRemoved = 0 },
            cases = new[]
            {
                new { group, pattern = group, result = status, appRows = 1, deltekRows = 1, rowsOff = unreachable ? 0 : 1, settledBy = unreachable ? "" : FirstRead, rounds = 0, why = unreachable ? "1 of 1 groups were not compared in this run" : "" },
                new { group = "0 Made up / a second figure [$]", pattern = "0 Made up / a second figure [$]", result = unreachable ? "not reached" : "matched", appRows = 1, deltekRows = 1, rowsOff = 0, settledBy = unreachable ? "" : FirstRead, rounds = 0, why = "" },
            },
            metrics = new[]
            {
                new { key = "MadeUp_Metric", status, why = group },
                new { key = "MadeUp_Second", status = unreachable ? "not reached" : "proved", why = "" },
            },
        });
        var failed = new List<(string, string)> { unreachable
            ? ("S1_Overview", "System.Data.Odbc.OdbcException : ERROR [08001] the Deltek server was not found or was not accessible (made up by the test seam)")
            : ("S0_MadeUp", $"1 of 2 {DiffersAssert}: {group} (made up by the test seam)") };
        return new ProofOutcome(1, unreachable ? 0 : 1, 0, failed, json, DateTimeOffset.Now.AddSeconds(-1), "(none: test seam)");
    }

    /// <summary>The shared file hash (<see cref="Freshness.FileSha256"/>), in the upper case the package records are written in; null when the file is not there.</summary>
    internal static string? Sha256(string path) => File.Exists(path) ? Freshness.FileSha256(path).ToUpperInvariant() : null;

    /// <summary>The app's dll as the zip holds it: at the root, or under the one V&lt;N&gt;/ wrapper folder.</summary>
    internal static string? ZipSha256(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var entries = zip.Entries.Where(e => e.FullName == AppDll || (e.FullName.EndsWith("/" + AppDll, StringComparison.Ordinal) && e.FullName.Count(ch => ch == '/') == 1)).ToList();
        if (entries.Count != 1) return null;
        using var s = entries[0].Open();
        return Convert.ToHexString(SHA256.HashData(s));
    }

    /// <summary>How long one git read may take. A status of this worktree reads some 8,500 files.</summary>
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(60);

    /// <summary>git's answer, through the one runner with a time limit. When git gives none: "" for the commit, which the caller treats
    /// as a reason to refuse, and for the status the words of what happened, which refuse as an unclean tree does.</summary>
    private static string Git(string repo, string arguments)
    {
        var r = Capture.Git.Exec(repo, GitTimeout, arguments.Split(' '));
        if (r.Ok) return r.Stdout!;
        if (!arguments.StartsWith("status", StringComparison.Ordinal)) return "";
        return r.Expired ? $"git {arguments} did not answer in {GitTimeout.TotalSeconds:0} seconds"
            : r.ExitCode is null ? $"git {arguments} could not be run"
            : $"git {arguments} failed, exit {r.ExitCode}";
    }
}
