using Kor.Operations.Framework.Proof;

namespace Kor.Operations.Framework.Cli;

public static partial class Program
{
    // Parse original argv so repeated --repo values survive without changing other verbs' option semantics.
    private static int EphemeralReadsVerb(string[] args, TextWriter output, TextWriter error)
    {
        try
        {
            var directories = new List<string>();
            var owed = false;
            for (var i = 1; i < args.Length; i++)
            {
                if (args[i] == "--owed") owed = true;
                else if (args[i] == "--repo" && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    directories.Add(args[++i]);
                else throw new ArgumentException("ephemeral-reads accepts [--repo DIR]... [--owed]");
            }
            var repos = directories.Count == 0 ? EphemeralReadScan.DefaultRepos(Environment.CurrentDirectory)
                : directories.Select(EphemeralReadScan.Identify).Distinct().ToArray();
            var failed = false;
            var unreadable = false;
            foreach (var repo in repos)
            {
                try
                {
                    var result = EphemeralReadScan.Scan(repo);
                    output.WriteLine(result.Summary);
                    var hits = EphemeralReadScan.Unallowlisted(result);
                    foreach (var hit in hits) output.WriteLine(hit);
                    var stale = EphemeralReadScan.StaleAllowances(result);
                    foreach (var entry in stale) output.WriteLine(entry);
                    failed |= hits.Count > 0 || stale.Count > 0;
                    if (owed)
                        foreach (var entry in EphemeralReadScan.Allowlist.Where(a => a.Repo == repo.Name && a.Kind == "owed"))
                        {
                            var count = result.Hits.Count(h => h.Path == entry.Path && h.Rule == entry.Rule);
                            if (count > 0)
                                output.WriteLine($"OWED {entry.Repo}:{entry.Path} rule {entry.Rule}: {count} hit(s); {entry.Owner}; {entry.Reason}");
                        }
                }
                catch (Exception e)
                {
                    error.WriteLine($"{repo.Name}: could not scan {repo.Reference}: {e.Message}");
                    unreadable = true;
                }
            }
            return unreadable ? 2 : failed ? 1 : 0;
        }
        catch (Exception e)
        {
            error.WriteLine($"ephemeral-reads: {e.Message}");
            return 2;
        }
    }
}
