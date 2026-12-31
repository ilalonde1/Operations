using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Proof;

/// <summary>
/// KOR.Drafter's one line is <see cref="Main"/> (Ian 30 Dec, #168611: one folder, one branch, main). The work stood on
/// <see cref="Old"/> while main stayed at a commit of 2 Nov, so where ONE tip is read, main is read only once it holds the old
/// branch's tip, or the old branch is gone; until then the old branch is read. The two names are one line
/// (<see cref="Names"/>): the baseline rows migration 193 seeded under the old name count for main with no migration.
/// <para>Does NOT check: whether the tracking refs are current (<see cref="Ref"/> never fetches), or whether main holds work of
/// its own while it is behind. Same-class miss: any other branch the work moves to is not known here.</para>
/// </summary>
public static class DrafterLine
{
    public const string Repo = "KOR.Drafter";
    public const string Main = "main";
    public const string Old = "standard-details-rendered-image-store";

    /// <summary>Every name of the line <paramref name="line"/>, main first: both for KOR.Drafter's line, else the line alone.</summary>
    public static IReadOnlyList<string> Names(string repo, string line) =>
        string.Equals(repo, Repo, StringComparison.OrdinalIgnoreCase)
        && (string.Equals(line, Main, StringComparison.OrdinalIgnoreCase) || string.Equals(line, Old, StringComparison.OrdinalIgnoreCase))
            ? new[] { Main, Old } : new[] { line };

    /// <summary>Which name to read, from the two tips (null = that branch is not there). <paramref name="isAncestor"/>(a, b) says
    /// whether b holds a, and throws when it cannot tell.</summary>
    public static string Current(string? mainTip, string? oldTip, Func<string, string, bool> isAncestor) =>
        oldTip is null ? Main
        : mainTip is null ? Old
        : mainTip == oldTip || isAncestor(oldTip, mainTip) ? Main : Old;

    /// <summary><c>git merge-base --is-ancestor</c>: exit 0 yes, exit 1 no, anything else throws.</summary>
    public static bool IsAncestor(string dir, string sha, string tip, TimeSpan timeout)
    {
        var r = Git.Exec(dir, timeout, "merge-base", "--is-ancestor", sha, tip);
        if (r.Expired || r.ExitCode is not (0 or 1) || r.Stdout is null)
            throw new InvalidOperationException($"could not check whether {tip} holds {sha} in {dir}; fetch fs01 if either is absent locally");
        return r.ExitCode == 0;
    }

    /// <summary>The fs01 tracking ref to read in the checkout at <paramref name="dir"/>, as last fetched. A folder or a git
    /// that cannot answer throws.</summary>
    public static string Ref(string dir, TimeSpan timeout)
    {
        string? Tip(string name) => Git.VerifiedSha(dir, $"fs01/{name}^{{commit}}", "KOR.Drafter's line", "fs01/" + name, timeout);
        return "fs01/" + Current(Tip(Main), Tip(Old), (a, b) => IsAncestor(dir, a, b, timeout));
    }
}
