using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Records;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// kor recheck N supersede --by M (row 9725): a run-sourced record pointed at its current successor in the same lane, on the real
/// brain in one rolled-back unit of work. COVERS: the old record superseded, retired and out of Recent; the refusals (itself, another
/// lane, a stale or missing successor, --by with confirm or withdraw, a git-sourced record). DOES NOT COVER: supersede --body-file.
/// SAME-CLASS MISS: a successor that is current but about something else.
/// </summary>
[Collection(LiveDb.Name)]
public class RecheckSupersedeByTests
{
    private static readonly string Lane = $"zz-test-c7-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}";

    private static string RepoDir()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Path.Exists(Path.Combine(d.FullName, ".git"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("the test is not running inside the Operations checkout");
    }

    private static (int Code, string Out, string Err) Run(BrainDb db, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var code = Program.Run(args, () => null, output, error, Path.Combine(Path.GetTempPath(), $"kor-c7-{Guid.NewGuid():N}.log"), db);
        return (code, output.ToString(), error.ToString());
    }

    private static int RunEvent(BrainDb db) =>
        BrainStore.Insert(new BrainEvent(Lane, "test", "Operations", Git.Run(RepoDir(), "rev-parse", "HEAD")!.Trim(), "dotnet test", "pass", null, "c7-test"), db);

    private static int RunRecord(BrainDb db, string name, string lane, string kind = "finding") =>
        RecordStore.Insert(db, new NewRecord(lane, name, kind, $"c7 {name}", $"c7 body {name}", "c7-test", SourceKind: "run", SourceRef: "brain.Event #1"));

    [Fact]
    public void LiveSupersedeByPointsARunSourcedRecordAtItsCurrentSuccessor()
    {
        using var db = BrainDb.OpenRolledBack();
        var old = RunRecord(db, "c7-old", Lane);
        var next = RunRecord(db, "c7-next", Lane);
        var (code, o, e) = Run(db, "recheck", old.ToString(), "supersede", "--by", next.ToString(), "--because", "c7 test: corrected by its successor");
        Assert.True(code == 0, e);
        Assert.Contains($"#{old} superseded by #{next}", o);
        var r = RecordStore.Get(db, old)!;
        Assert.Equal(("superseded", (int?)next), (r.Status, r.SupersededBy));
        Assert.NotNull(r.RetiredAtUtc);
        Assert.False(r.Live);
        Assert.True(RecordStore.Get(db, next)!.Live);
        Assert.DoesNotContain(RecordStore.Recent(db, Lane, 50), x => x.Id == old);
    }

    [Fact]
    public void LiveSupersedeByRefusesWhatItMustNot()
    {
        using var db = BrainDb.OpenRolledBack();
        var old = RunRecord(db, "c7-r-old", Lane);
        var other = RunRecord(db, "c7-r-other", Lane + "-x");
        var stale = RunRecord(db, "c7-r-stale", Lane);
        using (var c = db.Command($"UPDATE brain.Memory SET Status = N'stale' WHERE Id = {stale}")) c.ExecuteNonQuery();
        string Refused(params string[] extra)
        {
            var (code, _, e) = Run(db, new[] { "recheck", old.ToString() }.Concat(extra).Concat(new[] { "--because", "c7 test refusal" }).ToArray());
            Assert.Equal(1, code);
            return e;
        }
        Assert.Contains("by itself", Refused("supersede", "--by", old.ToString()));
        Assert.Contains("same lane", Refused("supersede", "--by", other.ToString()));
        Assert.Contains("must be current", Refused("supersede", "--by", stale.ToString()));
        Assert.Contains("no such record", Refused("supersede", "--by", "2000000000"));
        Assert.Contains("--by goes with supersede", Refused("confirm", "--by", stale.ToString()));
        // row 9725 review: withdraw --by dropped the successor silently - now refused, and the record stays live
        Assert.Contains("--by goes with supersede, not withdraw", Refused("withdraw", "--by", stale.ToString()));
        Assert.True(RecordStore.Get(db, old)!.Live);   // nothing changed
        // a git-sourced record goes through HEAD, not --by
        var fw = RepoLocator.Find("Framework", RepoDir())!;
        var git = RecordStore.Insert(db, new NewRecord(Lane, "c7-r-git", "finding", "c7 git", "c7 git body", "c7-test", RecordStore.AtHead(fw, "docs/KNOWLEDGE-IDE.md")));
        var (gc, _, ge) = Run(db, "recheck", git.ToString(), "supersede", "--by", old.ToString(), "--because", "c7 test refusal");
        Assert.Equal(1, gc);
        Assert.Contains("is git-sourced", ge);
        // the non-git refusal of confirm now names --by
        var (cc, _, ce) = Run(db, "recheck", old.ToString(), "confirm", "--because", "c7 test refusal");
        Assert.Equal(1, cc);
        Assert.Contains("supersede --by", ce);
    }
}
