// WHAT COUNTS AS A SOURCE FILE, AND WHOSE IT IS — DEFINED ONCE.
//
// The extractor decides which .cs files exist and which project owns each one. The staleness gate in
// Kor.Operations.App.Tests decides the same thing a second time, so it can tell when the committed
// model no longer matches the tree without paying for Roslyn on every edit.
//
// Those two answers MUST be identical. If the gate counts one file the extractor does not, it
// reports the map stale forever and gets switched off; if it misses one, it passes while the map
// rots — which is the failure it exists to prevent.
//
// They were copy-pasted, and the audit called that out as the most likely place for a real defect in
// the whole commit. It was right within the hour: tightening `IsArchitectureToolPath` in the
// extractor left the gate's copy behind, and the two disagreed immediately.
//
// So this file is SHARED BY Compile Include — the same mechanism `SqlTimeouts.cs` uses, and the one
// the map itself learned to read this week. One definition, compiled into both, with no project
// reference and no Roslyn dragged into a suite that runs on every edit.

using System;
using System.Collections.Generic;
using System.IO;

namespace Kor.Operations.Architecture;

public static class SourceConventions
{
    private const string ToolProject = "Kor.Operations.Architecture";

    /// <summary>The mapper and its tests, and nothing else.
    ///
    /// A bare prefix match would swallow any future project whose name merely begins the same way —
    /// `Kor.Operations.ArchitectureReports` would vanish from the map and from the gate together,
    /// silently, and the gate is the thing that would otherwise have said so. The boundary has to be
    /// real: the name itself, or the name followed by a dot.</summary>
    public static bool IsArchitectureToolPath(string rel)
    {
        int slash = rel.IndexOf('/');
        string first = slash < 0 ? rel : rel[..slash];
        return first.Equals(ToolProject, StringComparison.OrdinalIgnoreCase)
            || first.StartsWith(ToolProject + ".", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Build output, vendored packages, and files a generator wrote. Paths arrive relative
    /// to the repository root with forward slashes.</summary>
    public static bool SkipSource(string rel)
        => rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
        || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
        || rel.Contains("/node_modules/", StringComparison.OrdinalIgnoreCase)
        || rel.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
        || rel.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
        || rel.EndsWith(".designer.cs", StringComparison.OrdinalIgnoreCase);

    private const string OtherCheckouts = ".claude/worktrees";

    /// <summary>ANOTHER CHECKOUT OF THIS REPOSITORY IS NOT THIS REPOSITORY.
    ///
    /// `.claude/worktrees/NAME/` is a whole git worktree of this same repo, made for a Claude
    /// helper; the main checkout carries a dozen or more at a time. Walked, every project, type and
    /// script is found once per checkout: `Cycles` threw on the second `Kor.Operations.Mcp`, and a
    /// `*_wpftmp.csproj` from a build running in one of them vanished between listing and reading.
    ///
    /// ONLY `worktrees` is excluded, not the whole of `.claude/`: `.claude/settings.json` names the
    /// hook scripts under tools/, and that mention is what keeps them off the unreferenced list.
    ///
    /// It is a PATH test. A second checkout anywhere else under the root is not recognised.
    /// Paths arrive relative to the repository root with forward slashes.</summary>
    public static bool IsOtherCheckout(string rel)
        => rel.Equals(OtherCheckouts, StringComparison.OrdinalIgnoreCase)
        || rel.StartsWith(OtherCheckouts + "/", StringComparison.OrdinalIgnoreCase);

    /// <summary>A project file MSBuild writes beside the real one while a WPF project compiles its
    /// XAML (`Name_k3xw0zqf_wpftmp.csproj`) and deletes seconds later. Never a project of this
    /// repo: read, it is a phantom project on the map; gone before the read, it was a crash.</summary>
    public static bool IsTransientProject(string rel)
        => rel.EndsWith("_wpftmp.csproj", StringComparison.OrdinalIgnoreCase);

    /// <summary>EVERY recursive walk of the repository goes through here, so the exclusion above is
    /// applied in one place and the excluded trees are never opened at all. Filtering afterwards
    /// would still list every other checkout's bin/ and obj/ only to throw them away.
    ///
    /// The pattern is still matched by the filesystem, one directory at a time. A directory that
    /// disappears mid-walk (a build cleaning its obj/) is skipped, not fatal. The order is whatever
    /// the filesystem gives: callers sort.</summary>
    public static IEnumerable<string> RepoFiles(string root, string pattern)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            string dir = pending.Pop();

            string[] files;
            string[] subdirs;
            try
            {
                files = Directory.GetFiles(dir, pattern);
                subdirs = Directory.GetDirectories(dir);
            }
            catch (DirectoryNotFoundException) { continue; }

            foreach (string file in files)
                yield return file;

            foreach (string sub in subdirs)
            {
                string rel = Path.GetRelativePath(root, sub).Replace('\\', '/');
                if (!IsOtherCheckout(rel))
                    pending.Push(sub);
            }
        }
    }
}
