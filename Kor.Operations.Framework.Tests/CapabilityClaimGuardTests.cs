using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Records;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Board row 9725 (plan item C7): kor record refuses a capability/absence claim with no git: source, and kor recheck
/// supersede --by points a non-git record at its successor. LIVE tests run in <see cref="BrainDb.OpenRolledBack"/> (never
/// committed), lane zz-test-c7-&lt;time&gt;.
/// Covers: MustRefuse = #151047's text as a new run-sourced record, and as the restate of a live name (the old one stays
/// live); MustAllow = #151597's text under its git source (KOR.Drafter BridgeExec.Structure.cs) and three real git-sourced
/// records read from brain.Memory (#160225, #158120, #156706 - each makes a claim the rule would refuse from a run); a
/// decision and a query: source are allowed; the excuses (a condition clause, a quoted phrase, "yet", a claim described not
/// made - AbsenceClaimGuard's, kept as this rule's library when D9 cut its Stop rule); supersede --by on a run-sourced
/// record, and its refusals (itself, another lane, a stale successor, a git-sourced record, an issue, --by with confirm or
/// withdraw); the refusal masks a credential; kor record-claims lists a run-sourced claim and not a git-sourced one.
/// Does NOT cover: claims phrased without the guard's words (CapabilityClaimGuard's summary lists them); whether the cited
/// git file is the code the claim is about. Same-class miss: a record written by a writer other than kor record (a direct
/// INSERT, kor issue) is not read here at all.
/// </summary>
[Collection(LiveDb.Name)]
public class CapabilityClaimGuardTests
{
    private static readonly string Lane = $"zz-test-c7-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}";

    private const string Text151047 =
        "30816 pass 3 scoped, nothing built: P1-L1 ramp is curved (6 grades on arcs, A3.03) and P2 plate slopes on fold lines (A3.02) - " +
        "newfloor slopes one flat plane only; no bridge verb cuts a wall opening; P3 SOG zone boundaries are not drawn; townhouse TH levels " +
        "move 139 member-storeys. Ramps = own board row (full source in architect CAD).";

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

    // ---- the rule (no database) ----------------------------------------------------------------------------------------
    [Fact]
    public void The151047TextIsAClaimAndARunSourceIsRefused()
    {
        var h = CapabilityClaimGuard.Claim(Text151047);
        Assert.NotNull(h);
        Assert.Equal("only", h!.Class);
        Assert.Contains("slopes one flat plane only", h.Phrase);
        Assert.NotNull(CapabilityClaimGuard.Refusal("finding", "run", Text151047));
        Assert.NotNull(CapabilityClaimGuard.Refusal("lesson", "run", Text151047));
        Assert.NotNull(CapabilityClaimGuard.Refusal("finding", null, Text151047));
        // the no-verb half alone is also a claim
        Assert.Equal("no-verb", CapabilityClaimGuard.Claim("no bridge verb cuts a wall opening")!.Class);
    }

    [Fact]
    public void ADecisionAGitSourceAndAQuerySourceAreAllowed()
    {
        Assert.Null(CapabilityClaimGuard.Refusal("decision", "run", Text151047));   // Ian's words
        Assert.Null(CapabilityClaimGuard.Refusal("finding", "git", Text151047));
        Assert.Null(CapabilityClaimGuard.Refusal("finding", "query", "there is no row 9999 in oversight.Commitment"));   // a SELECT proves it
    }

    [Theory]
    [InlineData("the bridge cannot cut a wall opening", "cannot")]
    [InlineData("slope arrows are not supported by newfloor", "support")]
    [InlineData("kor has no verb for that", "no-verb")]
    [InlineData("the extractor reads page 1 only", "only")]
    [InlineData("the reader only accepts DXF", "only")]
    [InlineData("the ramps command does not exist", "absence")]
    [InlineData("there is no ramp verb in the bridge", "absence")]
    // AbsenceClaimGuard kept as this rule's library (D9 W6 cut its Stop rule): its pins, from the cut AbsenceClaimGuardTests
    [InlineData("`Kor.Foo.cs` doesn't exist.", "absence")]                           // a backticked NAME is no quote of the phrase
    [InlineData("I found that the verb does not exist.", "absence")]                 // a plain 'that' is no description
    [InlineData("A check refuses a claim that a file is gone, but the tool is missing.", "absence")]   // 'but' ends the description
    public void EachClassIsAClaim(string text, string cls) => Assert.Equal(cls, CapabilityClaimGuard.Claim(text)?.Class);

    [Theory]
    [InlineData("if the bridge cannot cut it, the run stops")]          // a condition
    [InlineData("the brief said \"newfloor cannot slope\" and was wrong")] // quoted
    [InlineData("the ramps verb does not exist yet")]                     // yet
    [InlineData("426 of 426 tests pass at 6c7a2aeb; the build is green")] // no claim
    [InlineData("Ian approved only the first two")]                       // a bare "only" with no capability verb
    [InlineData("It read only the first 40 lines of one unrelated doc")]  // what a session read (sweep #140523)
    [InlineData("Read-only check 4 Nov 09:4x.")]                          // a hyphen (sweep #124887)
    [InlineData("Worker job is dry-run only.")]                           // a hyphen (sweep #118338)
    [InlineData("I cannot see Anthropic's account records")]             // a person (sweep #118365)
    [InlineData("We can't have a wall")]                                  // a person (sweep #118299)
    // AbsenceClaimGuard.Excused, kept as this rule's library (D9 W6): described not made (17654), curly-quoted
    [InlineData("A new check blocks a reply saying a named file doesn't exist.")]
    [InlineData("It refused a reply saying the verb is missing, or that the file tools/kor_x.py is missing.")]
    [InlineData("The old note said \u201cthe file does not exist\u201d at 16:25.")]
    public void ExcusedOrNoClaim(string text) => Assert.Null(CapabilityClaimGuard.Claim(text));

    // ---- kor record (live, rolled back) --------------------------------------------------------------------------------
    [Fact]
    public void LiveMustRefuse151047AsANewRunSourcedRecord()
    {
        using var db = BrainDb.OpenRolledBack();
        var ev = RunEvent(db);
        var (code, _, e) = Run(db, "record", "--module", Lane, "--kind", "finding", "--name", "c7-151047", "--says", Text151047, "--source", $"run:{ev}");
        Assert.Equal(1, code);
        Assert.Contains("board row 9725", e);
        Assert.Contains("--source git:", e);   // says how to comply
        Assert.Null(RecordStore.LiveByName(db, Lane, "c7-151047"));
    }

    [Fact]
    public void LiveMustRefuseTheClaimOnTheRestatePathAndKeepTheOldRecord()
    {
        using var db = BrainDb.OpenRolledBack();
        var ev = RunEvent(db);
        var (c1, o1, e1) = Run(db, "record", "--module", Lane, "--kind", "finding", "--name", "c7-restate", "--says", "426 of 426 pass", "--source", $"run:{ev}");
        Assert.True(c1 == 0, e1);
        var first = int.Parse(Regex.Match(o1, @"brain\.Memory #(\d+)").Groups[1].Value);
        var (c2, _, e2) = Run(db, "record", "--module", Lane, "--kind", "finding", "--name", "c7-restate", "--says", "newfloor slopes one flat plane only", "--source", $"run:{ev}");
        Assert.Equal(1, c2);
        Assert.Contains("board row 9725", e2);
        Assert.Equal(first, RecordStore.LiveByName(db, Lane, "c7-restate")!.Id);
    }

    [Fact]
    public void LiveADecisionWithARunSourceIsWritten()
    {
        using var db = BrainDb.OpenRolledBack();
        var ev = RunEvent(db);
        var (code, _, e) = Run(db, "record", "--module", Lane, "--kind", "decision", "--name", "c7-decision", "--says", "Ian: the bridge cannot cut openings, do not try", "--source", $"run:{ev}");
        Assert.True(code == 0, e);
    }

    [Fact]
    public void LiveMustAllow151597UnderItsGitSource()
    {
        var drafter = RepoLocator.Find("KOR.Drafter", RepoDir()) ?? throw new InvalidOperationException("KOR.Drafter is not beside this checkout");
        const string path = "src/KOR.Drafter.Bridge/BridgeExec.Structure.cs";
        using var db = BrainDb.OpenRolledBack();
        var text = RecordStore.Get(db, 151597)!.Body;
        Assert.NotNull(CapabilityClaimGuard.Claim(text));   // it would be refused from a run: the allow is the git source
        var last = Git.Run(drafter, "log", "-1", "--format=%H", "--", path)!.Trim();
        var body = WriteTemp(text);
        try
        {
            var (code, _, e) = Run(db, "record", "--module", Lane, "--kind", "finding", "--name", "c7-151597", "--says", "c7: #151597 restated",
                                   "--body-file", body, "--source", $"git:{path}@{last}", "--dir", drafter);
            Assert.True(code == 0, e);
        }
        finally { File.Delete(body); }   // row 9725 review: the temp body was left behind as kor-c7-*.md
    }

    [Fact]
    public void TheRefusalMasksACredentialInTheQuotedSentence()
    {
        // row 9725 review: the refusal printed up to 160 characters of the record before any SecretGuard
        var h = CapabilityClaimGuard.Claim("the password is Vt7#kLm2pQ and the reader cannot open the vault")!;
        Assert.Equal("cannot", h.Class);
        var why = CapabilityClaimGuard.Reason(h, "run");
        Assert.DoesNotContain("Vt7#kLm2pQ", why);
        Assert.Contains("board row 9725", why);
    }

    [Fact]
    public void LiveRecordClaimsListsARefusableRecordAndCountsTheWindow()
    {
        // row 9725's dry run, which had no test (review): a run-sourced claim written in the window is listed with its class;
        // a git-sourced one with the same words is counted but not listed
        using var db = BrainDb.OpenRolledBack();
        var since = DateTimeOffset.UtcNow.AddMinutes(-10).ToString("O");   // slack for the DB clock: other records in the window only add lines
        var bad = RecordStore.Insert(db, new NewRecord(Lane, "c7-claims-run", "finding", "the bridge cannot cut a wall opening", "c7 body", "c7-test",
                                                       SourceKind: "run", SourceRef: "brain.Event #1"));
        var fw = RepoLocator.Find("Framework", RepoDir())!;
        var ok = RecordStore.Insert(db, new NewRecord(Lane, "c7-claims-git", "finding", "the bridge cannot cut a wall opening", "c7 body", "c7-test",
                                                      RecordStore.AtHead(fw, "docs/KNOWLEDGE-IDE.md")));
        var (code, o, e) = Run(db, "record-claims", "--since", since);
        Assert.True(code == 0, e);
        Assert.Contains($"#{bad}\tfinding\t{Lane}\trun\tcannot\t", o);
        Assert.DoesNotContain($"#{ok}\t", o);
        Assert.Matches(@"record-claims: \d+ of \d+ would refuse", o);
    }

    [Theory]
    [InlineData(160225)]
    [InlineData(158120)]
    [InlineData(156706)]
    public void LiveMustAllowRealGitSourcedRecords(int id)
    {
        using var db = BrainDb.OpenRolledBack();
        var r = RecordStore.Get(db, id)!;
        Assert.Equal("git", r.SourceKind);
        var text = r.Description + "\n" + r.Body;
        Assert.NotNull(CapabilityClaimGuard.Claim(text));                 // a claim...
        Assert.NotNull(CapabilityClaimGuard.Refusal(r.Kind, "run", text)); // ...refused from a run...
        Assert.Null(CapabilityClaimGuard.Refusal(r.Kind, r.SourceKind, text)); // ...allowed as it was written
    }

    private static string WriteTemp(string text)
    {
        var f = Path.Combine(Path.GetTempPath(), $"kor-c7-{Guid.NewGuid():N}.md");
        File.WriteAllText(f, text);
        return f;
    }

    // ---- kor recheck supersede --by (live, rolled back) ----------------------------------------------------------------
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
