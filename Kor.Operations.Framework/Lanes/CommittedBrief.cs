using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Records;

namespace Kor.Operations.Framework.Lanes;

/// <summary>
/// Covers a regular tracked file present in HEAD, an unchanged index entry, and working contents hashed through git's
/// clean filters (including assume-unchanged files). Does not prove the lane read the brief or lock it until launch.
/// Same-class miss: a file changed after this validation but before the launcher opens it is outside this check.
/// </summary>
public sealed record CommittedBrief(string Repo, string Path, string Commit, string Blob)
{
    public static CommittedBrief Read(string file)
    {
        static ArgumentException Uncommitted() => new("commit the brief first: it must be a tracked regular file unchanged from HEAD");
        var full = System.IO.Path.GetFullPath(file);
        if (!File.Exists(full) || (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) throw Uncommitted();
        var top = Git.TopLevelChecked(System.IO.Path.GetDirectoryName(full)!, full, "HEAD") ?? throw Uncommitted();
        var relative = System.IO.Path.GetRelativePath(top, full).Replace('\\', '/');
        var head = Git.VerifiedSha(top, "HEAD^{commit}", relative, "HEAD", Git.DefaultTimeout) ?? throw Uncommitted();
        var blob = RecordStore.BlobAt(top, head, relative) ?? throw Uncommitted();
        var tracked = Git.CheckedOutput(top, relative, head, Git.DefaultTimeout,
            "--literal-pathspecs", "ls-files", "--stage", "-z", "--", relative);
        // Require the ordinary file mode, stage zero and HEAD blob. Also refuses staged deletion/conflicts/symlinks.
        if (tracked != $"100644 {blob} 0\t{relative}\0" && tracked != $"100755 {blob} 0\t{relative}\0") throw Uncommitted();
        var work = Git.CheckedOutput(top, relative, head, Git.DefaultTimeout, "hash-object", "--", relative).Trim();
        if (RecordStore.Lower(work) is null)
            throw Git.CouldNotCheck(top, relative, head, new Git.Result(0, work, false), Git.DefaultTimeout);
        if (work != blob) throw Uncommitted();
        // A concurrent checkout must not turn the cited HEAD into a different one partway through validation.
        if (Git.VerifiedSha(top, "HEAD^{commit}", relative, "HEAD", Git.DefaultTimeout) != head) throw Uncommitted();
        return new(Git.Leaf(top) ?? throw new InvalidOperationException("could not name the brief's repository"), relative, head, blob);
    }
}
