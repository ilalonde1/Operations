using System.Text.Json;
using System.Xml.Linq;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// The release check (Ian, 31 Dec 2026): what stops a release, in what order, what Codex is given and asked, what may be marked, and the package's record.
/// COMPARES: verdicts, printed reasons, the rows recorded and the steps called, in throwaway git repos with stand-ins for the reviews, the
/// tests, Codex and the database. DOES NOT COMPARE: a real Codex run, a real test run, the SQL, or a release script's own lines.
/// A same-class fault it would NOT catch: a release script that names the wrong app of the list.
/// </summary>
public sealed class ReleaseCheckTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("kor-release-check").FullName;
    private readonly string _repo;
    private readonly List<StoredEvent> _events = new();
    private readonly List<string> _ran = new();
    private readonly StringWriter _said = new();
    private readonly ReleaseApps.App _app = new("bookings", "KOR Inspections Bookings", "develop", new[] { "src" }, new[] { "tests/T/T.csproj" }, "release-answers.json", new[] { "App.dll" });
    private string _codex = "GO", _question = "", _product = "";
    private string? _testsWhy;
    private bool _approved = true, _reads = true;
    private ApprovalStore.Approval? _word;

    public ReleaseCheckTests()
    {
        _repo = Directory.CreateDirectory(Path.Combine(_root, "KOR Inspections Bookings")).FullName;
        Git("init -q");
        Commit("src/one.cs", "one");
    }

    public void Dispose()
    {
        foreach (var f in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    private string Git(string arguments)
    {
        var r = Kor.Operations.Framework.Capture.Git.Exec(_repo, TimeSpan.FromSeconds(30), arguments.Split(' '));
        Assert.True(r.Ok, $"git {arguments}: {r.Stderr}");
        return r.Stdout!.Trim();
    }

    private string Commit(string file, string text)
    {
        var path = Path.Combine(_repo, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        Git("add -A");
        Git("-c user.name=test -c user.email=test@example.invalid -c commit.gpgsign=false commit -q --no-verify -m " + Path.GetFileName(file));
        return Git("rev-parse HEAD");
    }

    private ReleaseCheck.World World => new(
        (_, shas) => _approved ? shas.ToDictionary(s => s, _ => "approve") : new Dictionary<string, string>(),
        (_, _, _) => { _ran.Add("tests"); return new(_testsWhy, "T 3 passed, 0 failed"); },
        (a, repo, work) => { _ran.Add("answers"); return ReleaseCheck.RunAnswers(a, repo, work); },
        (_, _) => throw new InvalidOperationException("this app has no Deltek proof"),
        work =>
        {
            _ran.Add("codex");
            _question = File.ReadAllText(Path.Combine(work, "question.md"));
            _product = File.ReadAllText(Path.Combine(work, "product.diff"));
            return new(_codex.Length == 0 ? null : _reads ? _codex + "\nREAD " + _product.Trim().Split(' ')[^1] : _codex, "a stand-in with no answer", 1.5, work);
        },
        _ => _events,
        e => _events.Insert(0, new(_events.Count + 1, DateTimeOffset.UtcNow, e.Module, e.Kind, e.Repo, e.Commit, e.Ref, e.Outcome, e.Detail, e.Actor)),
        _ => _word, Path.Combine(_root, "work"));

    private ReleaseGate.Verdict Gate(params string[] marks) { _ran.Clear(); return ReleaseCheck.Gate(new(_repo, App: _app, Marks: marks), World, _said); }
    private static void Refuses(ReleaseGate.Verdict v, string reason) { Assert.False(v.Pass); Assert.Contains(v.Reasons, r => r.Contains(reason, StringComparison.Ordinal)); }

    [Fact]
    public void APassNamesWhatIsMissing_StandsForThatCommitAlone_AndCodexIsNotAskedTwice()
    {
        var v = Gate();
        Assert.True(v.Pass, _said.ToString());
        Assert.Equal(new[] { "tests", "answers", "codex" }, _ran);
        Assert.Contains(ReleaseCheck.NoAnswers, v.Lines[0].Split('\n')[0]);
        Assert.Contains("+one", _product);
        Assert.Contains("over the last 30 days", _question);
        Assert.True(Gate().Pass);
        Assert.Empty(_ran);

        File.WriteAllText(Path.Combine(_repo, "src/one.cs"), "changed after the pass");
        Refuses(Gate(), "changes that are not in the commit");
        Assert.Empty(_ran);
        Commit("src/two.cs", "two");
        Assert.True(Gate().Pass);
        Assert.Contains("since the pass at", _question);
        Assert.DoesNotContain("+one", _product);      // only what changed since the commit that passed
        _events[0] = _events[0] with { AtUtc = DateTimeOffset.UtcNow.AddHours(-25) };
        Assert.True(Gate().Pass);                     // a day later the tests run again; Codex has read all of it
        Assert.Equal(new[] { "tests", "answers" }, _ran);
    }

    [Fact]
    public void EachStepStopsTheOnesAfterIt()
    {
        _approved = false;
        Refuses(Gate(), "is not approved in oversight.Review");
        Assert.Empty(_ran);
        _approved = true;
        _testsWhy = "T: NEW FAILURES";
        Refuses(Gate(), "NEW FAILURES");
        Assert.Equal(new[] { "tests" }, _ran);
        _testsWhy = null;
        _codex = "";
        Refuses(Gate(), "no answer from Codex: a stand-in with no answer");
        _reads = false;
        foreach (var unread in new[] { "GO", "HOLD\nDANGER | a.cs:1 | something | somewhere" })
        {
            _codex = unread;
            Refuses(Gate(), "did not read the changes to their end");   // 31 Dec: its sandbox could open no file
        }
        Assert.Empty(_events);
    }

    [Fact]
    public void AHoldStopsUntilTheDangerIsFixed_AndCodexThenReadsTheDifferenceAndWhatItSaid()
    {
        Assert.True(Gate().Pass);
        Commit("src/two.cs", "two");
        _codex = "HOLD\nDANGER | src/two.cs:1 | says two | any\n- NOTE | src/two.cs:2 | odd word | none\nNot read: nothing.";
        Refuses(Gate(), "finding 1, DANGER: src/two.cs:1");
        Refuses(Gate("2 | the word is the client's own"), "finding 1, DANGER");
        Assert.Empty(_ran);                                   // the answer on this commit stands, and so do its tests
        Refuses(Gate("1 | we can live with this one"), "is a DANGER");
        Commit("src/two.cs", "three");
        _codex = "**GO**";
        Assert.True(Gate().Pass);
        Assert.Contains("since its HOLD at", _question);
        Assert.Contains("DANGER | src/two.cs:1 | says two", _question);
        Assert.Contains("-two", _product);
    }

    [Theory]
    [InlineData("GO", true)]
    [InlineData("## GO.", true)]
    [InlineData("GO, but look at this", false)]
    [InlineData("I read it all.\nGO", false)]
    [InlineData("", false)]
    [InlineData("HOLD", false)]
    [InlineData("HOLD\nit is wrong somewhere", false)]
    [InlineData("GO\nNOTE | a.cs:1 | small | none", true)]
    [InlineData("GO\nREAD ab12\nNOT READ | nothing", true)]
    [InlineData("GO\n**DANGER** | a.cs:1 | wrong feet | 12", false)]
    [InlineData("HOLD\n1. NOTE | a.cs:1 | small | none", false)]
    public void OnlyAPlainGoWithNoDangerPasses(string answer, bool passes) => Assert.Equal(passes, ReleaseCheck.Judge(answer, Array.Empty<string>(), 1, "since x").Why.Count == 0);

    [Fact]
    public void ANoteIsMarkedByNumberOrWords_WithAReason_WhichThePassPrints()
    {
        const string hold = "HOLD\nNOTE | a.cs:1 | small | none\nNOTE | b.cs:9 | other | none";
        ReleaseCheck.CodexResult J(params string[] marks) => ReleaseCheck.Judge(hold, marks, 1, "since x");
        Assert.Single(J("1 | nobody reads this column").Why);
        var both = J("1 | nobody reads this column", "b.cs:9 | removed in the next release");
        Assert.Empty(both.Why);
        Assert.Contains(both.Lines, l => l.Contains("MARKED: nobody reads this column", StringComparison.Ordinal));
        Assert.Contains("names 2 of", J(".cs | both of them together").Why[0]);
        Assert.Contains("names 0 of", J("3 | there is no third one").Why[0]);
        Assert.Contains("is not \"finding |", J("1 | no").Why[0]);
    }

    [Fact]
    public void IansTypedLineLiftsIt_AndIsRecorded_AndIsNoPassForCodexToReadFrom()
    {
        _approved = false;
        _word = new(7, DateTimeOffset.UtcNow, "s", "IAN-APPROVED-RELEASE bookings");
        Assert.True(Gate().Pass);
        Assert.Empty(_ran);
        Assert.Equal(ReleaseCheck.Lifted, Assert.Single(_events).Outcome);
        Assert.Contains("LIFTED by Ian's typed", _said.ToString());
        _word = null;
        _approved = true;
        Commit("src/two.cs", "two");
        Assert.True(Gate().Pass);
        Assert.Contains("over the last 30 days", _question);
    }

    [Fact]
    public void ARealAnswerThatIsMissed_AndAFileThatCannotBeRead_Refuse()
    {
        void Answers(object o) => Commit("release-answers.json", JsonSerializer.Serialize(o));
        Answers(new { cases = new[] { new { run = new[] { "git", "--version" }, right = "git version 0", source = "a hand count" } } });
        Refuses(Gate(), "real answer 1 of 1 is wrong");
        Assert.Equal(new[] { "tests", "answers" }, _ran);
        Answers(new { cases = new[] { new { run = new[] { "git", "--version" }, right = "git version 0", source = "" } } });
        Refuses(Gate(), "or its source");
        Commit("release-answers.json", "{");
        Refuses(Gate(), "cannot be read");
        Commit("src/say.txt", "42");
        Answers(new { cases = new[] { new { run = new[] { "git", "show", "HEAD~1:src/say.txt" }, right = "42", source = "a hand count" } } });
        var v = Gate();
        Assert.True(v.Pass, _said.ToString());
        Assert.Contains("1 of 1 real answers right", v.Lines[0]);
    }

    [Fact]
    public void APackageShipsOnlyAsItWasRecorded()
    {
        var package = Path.Combine(_root, "B9");
        Directory.CreateDirectory(Path.Combine(package, "sub"));
        void Built() { File.WriteAllText(Path.Combine(package, "App.dll"), "the dll"); File.WriteAllText(Path.Combine(package, "sub", "a.txt"), "a"); }
        var request = new ReleaseGate.Request(_repo, package, App: _app);
        int Stamp() => ReleaseCheck.Stamp(request, World, _said);
        int Check(string? zip = null) => ReleaseCheck.Check(request with { PackageZip = zip }, World, _said);
        Built();
        Assert.Equal(1, Stamp());                                       // no pass
        Assert.Equal(1, Check());                                       // no record
        Assert.True(Gate().Pass);
        File.SetLastWriteTimeUtc(Path.Combine(package, "App.dll"), DateTime.UtcNow.AddHours(-1));
        Assert.Equal(1, Stamp());                                       // built before the pass, and it names no commit
        Built();
        File.SetLastWriteTimeUtc(Path.Combine(package, "App.dll"), DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(0, Stamp());
        Assert.Equal(0, Check());
        Assert.True(ReleaseCheck.Gate(request with { SkipPublish = true }, World, _said).Pass);

        var zip = package + ".zip";
        System.IO.Compression.ZipFile.CreateFromDirectory(package, zip, System.IO.Compression.CompressionLevel.Fastest, includeBaseDirectory: true);
        Assert.Equal(0, Check(zip));
        File.WriteAllText(Path.Combine(package, "sub", "a.txt"), "b");
        Assert.Equal(1, Check());                                       // a file that is not the main dll counts too
        Refuses(ReleaseCheck.Gate(request with { SkipPublish = true }, World, _said), "changed or gone");
        Built();
        File.WriteAllText(Path.Combine(package, "extra.dll"), "x");
        Assert.Equal(1, Check());
        File.Delete(Path.Combine(package, "extra.dll"));
        Assert.Equal(0, Check());
        _events[0] = _events[0] with { AtUtc = DateTimeOffset.UtcNow.AddHours(-25) };
        Assert.Equal(1, Check());                                       // a day old
        _word = new(7, DateTimeOffset.UtcNow, "s", "IAN-APPROVED-RELEASE bookings");
        Assert.Equal(0, Check());
        _word = null;
        Commit("src/two.cs", "two");
        Assert.True(Gate().Pass);
        Refuses(ReleaseCheck.Gate(request with { SkipPublish = true }, World, _said), "the package was built from");
        Directory.Delete(package, recursive: true);
        Assert.Equal(1, Check(zip));                                    // H3: the folder gone, an old zip and the record beside it
    }

    /// <summary>A real dll says its commit: one built from another commit is never stamped, however new the file is.</summary>
    [Fact]
    public void AStaleBuildIsNotStamped()
    {
        Assert.True(Gate().Pass);
        var app = _app with { Main = new[] { "kor.dll" }, ByHand = true };
        var package = Directory.CreateDirectory(Path.Combine(_root, "B10")).FullName;
        File.Copy(typeof(ReleaseCheck).Assembly.Location, Path.Combine(package, "kor.dll"));
        File.SetLastWriteTimeUtc(Path.Combine(package, "kor.dll"), DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(1, ReleaseCheck.Stamp(new(_repo, package, App: app), World, _said));
        Assert.Matches("kor.dll (was built from|does not say which commit)", _said.ToString());
    }

    /// <summary>What signing changes in a dll does not change its hash; one byte of code does, and so does anything put after the signature.</summary>
    [Fact]
    public void SigningDoesNotChangeTheHash_AndAChangedByteDoes()
    {
        var plain = File.ReadAllBytes(typeof(ReleaseCheck).Assembly.Location).Concat(new byte[] { 1, 2, 3 }).ToArray();
        var pe = BitConverter.ToInt32(plain, 0x3c);
        var optional = pe + 24;
        var pointer = optional + (BitConverter.ToUInt16(plain, optional) == 0x20b ? 112 : 96) + 32;
        var end = (plain.Length + 7) / 8 * 8;
        var signature = Enumerable.Repeat((byte)0xAA, 64).ToArray();
        byte[] Signed(params byte[] after)
        {
            var b = plain.Concat(new byte[end - plain.Length]).Concat(signature).Concat(after).ToArray();
            BitConverter.GetBytes(end).CopyTo(b, pointer);
            BitConverter.GetBytes(signature.Length).CopyTo(b, pointer + 4);
            BitConverter.GetBytes(12345).CopyTo(b, optional + 64);
            return b;
        }
        var hash = ReleaseCheck.HashWithoutSignature(plain);
        Assert.Equal(hash, ReleaseCheck.HashWithoutSignature(Signed()));
        Assert.NotEqual(hash, ReleaseCheck.HashWithoutSignature(Signed(9)));
        plain[plain.Length / 2] ^= 1;
        Assert.NotEqual(hash, ReleaseCheck.HashWithoutSignature(Signed()));
    }

    /// <summary>Each Operations app's product paths hold every project its own references, and every path and test project on the list exists.</summary>
    [Fact]
    public void TheListHoldsWhatEachOperationsAppIsMadeOf()
    {
        var top = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(top, "Kor.Operations.Framework.Cli"))) top = Path.GetDirectoryName(top)!;
        foreach (var app in ReleaseApps.All.Where(a => a.Repo == "Operations"))
        {
            foreach (var path in app.Product.Select(p => p.Replace(":(exclude)", "")).Concat(app.Tests)) Assert.True(Path.Exists(Path.Combine(top, path)), $"{app.Name}: {path}");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Walk(string project)
            {
                if (!seen.Add(Path.GetDirectoryName(Path.GetRelativePath(top, project))!.Replace('\\', '/'))) return;
                foreach (var r in XDocument.Load(project).Descendants().Where(e => e.Name.LocalName == "ProjectReference"))
                    Walk(Path.GetFullPath(((string)r.Attribute("Include")!).Replace('\\', '/'), Path.GetDirectoryName(project)!));
            }
            Walk(Directory.GetFiles(Path.Combine(top, app.Product[0]), "*.csproj").Single());
            Assert.Empty(seen.Except(app.Product, StringComparer.OrdinalIgnoreCase));
        }
    }
}
