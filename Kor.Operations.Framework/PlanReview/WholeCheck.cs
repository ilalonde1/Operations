using System.Globalization;
using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// Rule C (row 9681, Ian 9 Dec 18:5x: "You need to make sure Framework understands this work"), the file half, ported from
/// plan_review_guard.py's whole_check_missing, has_check_list, whole_check_path, read_whole_check and newest_file. A text
/// naming a 5-digit job that has a check list (KOR.Drafter jobs\&lt;job&gt;*\review\_internal\ANALYSABILITY-CHECKS.md), that
/// ORDERS a fix (<see cref="ReviewRules.FixPhrase"/>) and names an analysis model must carry 'Whole check:' naming a
/// WHOLE-CHECK-&lt;sha8&gt;.md that exists, is of a job the text names, is newer than the newest file under its models
/// folder, and 'Fixes:' naming at least one FAIL/CANNOT RUN check id from it and none that PASSED.
/// DOES NOT COVER (the Python's): a fix without a 5-digit job; a fix verb not at a clause head or another verb; a model
/// outside the result's models folder; an mtime kept while bytes changed; KOR.Drafter elsewhere than <see cref="Drafter"/>
/// (a fixed path); whether the Fixes: ids are the ones the steps fix. The models folder is walked uncapped.
/// SAME-CLASS MISS: a fresh whole check cited while the writers it re-runs changed after the check.
/// </summary>
public static class WholeCheck
{
    public const string Drafter = @"C:\VIsual Studio Projects\KOR.Drafter";
    private static readonly TimeSpan T = TimeSpan.FromSeconds(2);
    private const RegexOptions IM = RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant;
    private static readonly Regex WholeCheckLine = new(@"^[ \t]*(?:[-*#]+[ \t]*)?Whole check:[ \t]*([^\r\n]*)", IM, T);
    private static readonly Regex WholeCheckFile = new(@"[`""']?([^`""'\r\n]*?WHOLE-CHECK-[0-9A-Fa-f]{8}\.md)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, T);
    private static readonly Regex FixesLine = new(@"^[ \t]*(?:[-*#]+[ \t]*)?Fixes:[ \t]*([^\r\n]*)", IM, T);
    private static readonly Regex Title = new(@"^# WHOLE CHECK (\S+) ([0-9a-f]{8}) - (PASS|FAIL)\b", RegexOptions.CultureInvariant, T);
    private static readonly Regex Models = new(@"^- models `([^`]+)`", RegexOptions.CultureInvariant, T);
    private static readonly Regex Row = new(@"^\|\s*([^|]+?)\s*\|.*\|\s*\*\*(PASS|FAIL|CANNOT RUN)\*\*\s*\|", RegexOptions.CultureInvariant, T);
    private static readonly Regex Token = new(@"[A-Za-z0-9]+", RegexOptions.CultureInvariant, T);

    /// <summary>The KOR.Drafter checkout read for check lists and bare result names (tests may point it elsewhere).</summary>
    public static string DrafterRoot { get; set; } = Drafter;

    public sealed record Result(string Job, string Sha8, string? Models, Dictionary<string, string> Checks);

    private static IEnumerable<string> JobFolders(string job)
    {
        var jobs = Path.Combine(DrafterRoot, "jobs");
        if (!Directory.Exists(jobs)) return Array.Empty<string>();
        try { return Directory.EnumerateDirectories(jobs, job + "*").OrderBy(d => d, StringComparer.Ordinal).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }

    /// <summary>has_check_list: jobs\&lt;job&gt;*\review\_internal\ANALYSABILITY-CHECKS.md exists.</summary>
    public static bool HasCheckList(string job) =>
        JobFolders(job).Any(d => File.Exists(Path.Combine(d, "review", "_internal", "ANALYSABILITY-CHECKS.md")));

    /// <summary>read_whole_check: the table up to '## Every failure' (an id on two rows keeps its worst), or null when the
    /// first line is not the title.</summary>
    public static Result? Read(string path)
    {
        string? job = null, sha8 = null, models = null;
        var checks = new Dictionary<string, string>(StringComparer.Ordinal);
        var i = 0;
        foreach (var raw in Py.ReadText(path).Split('\n'))
        {
            var line = raw;
            if (i++ == 0)
            {
                var m = Title.Match(line);
                if (!m.Success) return null;
                job = m.Groups[1].Value; sha8 = m.Groups[2].Value;
            }
            else if (line.StartsWith("## Every failure", StringComparison.Ordinal)) break;
            else if (Models.Match(line) is { Success: true } mm && models is null) models = mm.Groups[1].Value;
            else if (Row.Match(line) is { Success: true } r)
            {
                var (id, result) = (r.Groups[1].Value, r.Groups[2].Value);
                if (!checks.TryGetValue(id, out var was) || was == "PASS") checks[id] = result;
            }
        }
        return job is null ? null : new Result(job, sha8!, models, checks);
    }

    private static bool IsAbs(string p) => Oq.PyIsAbs(p);

    /// <summary>whole_check_path: an absolute path as written, else the bare name under each job's review\_internal.</summary>
    public static string? FindResult(string name, IEnumerable<string> jobs)
    {
        if (IsAbs(name)) return File.Exists(name) ? name : null;
        var leaf = Path.GetFileName(name.Replace('/', '\\'));
        foreach (var job in jobs)
            foreach (var d in JobFolders(job))
            {
                var hit = Path.Combine(d, "review", "_internal", leaf);
                if (File.Exists(hit)) return hit;
            }
        return null;
    }

    /// <summary>newest_file: (mtime, path) of the newest file under folder, hidden and system files included.</summary>
    public static (DateTime Time, string Path)? Newest(string folder)
    {
        (DateTime, string)? best = null;
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        foreach (var p in Directory.EnumerateFiles(folder, "*", opts))
        {
            DateTime t;
            try { t = File.GetLastWriteTimeUtc(p); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            if (best is null || t > best.Value.Item1) best = (t, p);
        }
        return best;
    }

    private static string Local(DateTime utc) => utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>whole_check_missing: (job, phrase, what is missing), else null.</summary>
    public static (string Job, string Phrase, string Missing)? Missing(string? text)
    {
        text ??= "";
        var jobs = ReviewRules.FixJobs(text).Where(HasCheckList).ToList();
        var phrase = jobs.Count > 0 && ReviewRules.AnalysisModel.IsMatch(text) ? ReviewRules.FixPhrase(text) : null;
        if (phrase is null) return null;
        jobs.AddRange(ReviewRules.JobNumbers(text).Where(j => !jobs.Contains(j)));
        var job = jobs[0];
        var line = WholeCheckLine.Match(text);
        if (!line.Success) return (job, phrase, "it has no 'Whole check:' line");
        var named = WholeCheckFile.Match(line.Groups[1].Value);
        if (!named.Success) return (job, phrase, "its 'Whole check:' line names no WHOLE-CHECK-<sha8>.md file");
        var name = Py.Strip(named.Groups[1].Value);
        var path = FindResult(name, jobs);
        if (path is null) return (job, phrase, $"the whole-check file it names ({name}) does not exist");
        var result = Read(path);
        if (result is null) return (job, phrase, $"{path} is not a whole-check result (its first line is not '# WHOLE CHECK <job> <sha8> - ...')");
        if (!jobs.Contains(Py.Head(result.Job, 5))) return (job, phrase, $"{path} is the whole check of job {result.Job}, not of {string.Join(", ", jobs)}");
        var leaf = Path.GetFileName(path);
        if (string.IsNullOrEmpty(result.Models) || !Directory.Exists(result.Models))
            return (job, phrase, $"the models folder in {leaf}'s Inputs ({result.Models ?? "None"}) does not exist");
        var newest = Newest(result.Models);
        if (newest is null) return (job, phrase, $"the models folder in {leaf}'s Inputs ({result.Models}) holds no file");
        var mine = File.GetLastWriteTimeUtc(path);
        if (mine <= newest.Value.Time)
            return (job, phrase, $"{leaf} ({Local(mine)}) is older than the model {newest.Value.Path} ({Local(newest.Value.Time)}): the models changed after the check");
        var fixes = FixesLine.Match(text);
        var failed = result.Checks.Where(kv => kv.Value != "PASS").Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (!fixes.Success)
            return (job, phrase, $"it has no 'Fixes:' line naming which of {leaf}'s failed checks ({(failed.Count > 0 ? string.Join(", ", failed) : "none")}) it fixes");
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var k in result.Checks.Keys) ids[k.ToLowerInvariant()] = k;
        var cited = Token.Matches(fixes.Groups[1].Value).Select(t => t.Value.ToLowerInvariant()).Where(ids.ContainsKey).Select(t => ids[t]).ToList();
        var passed = cited.Where(c => result.Checks[c] == "PASS").Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList();
        if (passed.Count > 0) return (job, phrase, $"its 'Fixes:' line names checks that PASSED in {leaf}: {string.Join(", ", passed)}");
        if (cited.Count == 0)
            return (job, phrase, $"its 'Fixes:' line names none of {leaf}'s failed checks ({(failed.Count > 0 ? string.Join(", ", failed) : "none")})");
        return null;
    }
}
