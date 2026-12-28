using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Proof;

namespace Kor.Operations.Framework.Records;

/// <summary>
/// The one check between a finished test run and brain.TestRun (<see cref="TestRunIssues.Store"/>; lead's order 27 Dec, office rule 11).
/// THE CLASS: a result stored against code it did not run. Reviews 7343-7347 found two ways in (another commit's binaries under
/// --no-build; a stopped run given the next run's TRX); this holds the property instead of the ways. Stored only when ALL is shown:
/// <list type="number">
/// <item>THE FILE IS THE RUN'S: the command's output or its LogFileName names it (<see cref="TestRunIssues.TrxOf"/>), and the times
/// inside it start and finish within the command - after it was let through, before the next dotnet run in that tree and before now.</item>
/// <item>THE CODE IS THE COMMIT'S: the one test binary the TRX names is this project's, in this tree, and it and every project it
/// references (followed through the csproj files) carry this commit in their version (the SDK writes 1.0.0+sha) and were last
/// written before the tests started.</item>
/// <item>THE TREE STOOD STILL: clean before (kept by kor enforce) and clean now, at the same HEAD.</item>
/// </list>
/// What cannot be read or shown is not stored, and the reason is said. So a project that writes no commit into its version
/// (GenerateAssemblyInfo false: Kor.Operations.App and every test of it) is never stored by itself: kor testrun record, by hand.
/// DOES NOT COVER: a binary built from uncommitted edits at this same commit whose files were put back with their OLD times (the build
/// sees nothing newer, and the version is the commit's); a tree changed and put back while the tests ran; a file git ignores, a share, a
/// database or an environment the tests read; a reference added by a props file or a package. SAME-CLASS MISS: a script inside the
/// command's own time that runs other tests of the same project into the same LogFileName.
/// </summary>
public static class RunProof
{
    private static readonly Regex Version = new(@"\+(?<sha>[0-9a-f]{40})(?:\W|\z)", RegexOptions.CultureInvariant);

    /// <summary>The version text of a built binary, read without loading it.</summary>
    public static string? VersionOf(string file) => FileVersionInfo.GetVersionInfo(file).ProductVersion;

    /// <summary>Why this result is not shown to be this commit's, or null: it is.</summary>
    public static string? Missing(RunRecords.Kept run, BashGuard.TestCall call, string? trx, TreeState? after, Func<string, string?> versionOf, DateTimeOffset now)
    {
        if (!run.Clean) return "the tree was not clean before the run";
        if (trx is null) return "no TRX file is shown to be this command's (--logger \"trx;LogFileName=<a name of its own>.trx\")";
        if (after is null) return "git could not read the tree after the run";
        if (after.Head != run.Head) return "the commit changed while it ran";
        if (!after.Clean) return "the tree changed while it ran";
        var r = TestDiff.ReadTrx(trx);
        if (r.Start is not { } start || r.Finish is not { } finish) return "the TRX does not say when it started and finished";
        if (start < run.Started) return "the TRX started before the command";
        if (finish < start || finish > now) return "the TRX finished outside the command";
        if (run.Until is { } next && finish > next) return "the TRX finished after the next run in this tree was let through: it is that run's";
        if (r.Binary is not { } binary) return "the TRX names no one test binary";
        if (!string.Equals(r.Project, call.Project, StringComparison.OrdinalIgnoreCase)) return $"the TRX is of {r.Project}, the command of {call.Project}";
        if (!Path.GetFullPath(binary).StartsWith(Path.GetFullPath(call.ProjectDir!).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return $"the TRX's binary is not in this tree: {binary}";
        var csproj = Directory.EnumerateFiles(call.ProjectDir!, "*proj").FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(call.Project, StringComparison.OrdinalIgnoreCase));
        if (csproj is null) return "its project file is gone";
        if (Projects(csproj, out var unread) is not { } names) return $"a project reference cannot be followed: {unread}";
        foreach (var name in names)
        {
            var file = name.Equals(call.Project, StringComparison.OrdinalIgnoreCase) ? binary : Path.Combine(Path.GetDirectoryName(binary)!, name + ".dll");
            if (!File.Exists(file)) return $"{name} has no binary beside the tests";
            if (File.GetLastWriteTimeUtc(file) > start.UtcDateTime) return $"{Path.GetFileName(file)} was built after the tests started";
            if (Version.Match(versionOf(file) ?? "") is not { Success: true } v) return $"{Path.GetFileName(file)} does not say which commit it was built from";
            if (v.Groups["sha"].Value != run.Head) return $"{Path.GetFileName(file)} was built from {v.Groups["sha"].Value[..9]}, not {run.Head[..9]}";
        }
        return null;
    }

    /// <summary>The project and all it references, by name; null when a reference is not a plain path to a file that is there.</summary>
    private static List<string>? Projects(string csproj, out string? unread)
    {
        unread = null;
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var next = new Queue<string>(new[] { Path.GetFullPath(csproj) });
        while (next.Count > 0)
        {
            var file = next.Dequeue();
            if (!seen.TryAdd(file, Path.GetFileNameWithoutExtension(file))) continue;
            foreach (var include in XDocument.Load(file).Descendants().Where(e => e.Name.LocalName == "ProjectReference").Select(e => (string?)e.Attribute("Include")).OfType<string>())
            {
                var to = include.IndexOfAny(new[] { '$', '*', ';', '@', '%' }) >= 0 ? null : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, include));
                if (to is null || !File.Exists(to)) { unread = include; return null; }
                next.Enqueue(to);
            }
        }
        return seen.Values.ToList();
    }
}
