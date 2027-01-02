using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.PlanReview;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// No file changes until every source the list names is read or skipped (<see cref="Sources"/>, <see cref="WhatWasRead"/>, <see cref="PdfPages"/>; item 2 of the build plan). COMPARES: what the hook says
/// to a write, on a throwaway repo and a transcript that grows as Claude Code writes it; the count of each kind of source; what is asked for again in a second job and a second session.
/// DOES NOT COMPARE: the real Claude Code (its results were matched once by replaying 1,698 of them), the time it takes, the database behind a record. SAME-CLASS FAULT IT WOULD MISS: a new form of the Read
/// tool's result, which would count for nothing: the lock stays shut.
/// </summary>
[Collection(LiveDb.Name)]
public sealed class SourcesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath().Replace('\\', '/'), "sources-" + Guid.NewGuid().ToString("N"));
    private readonly string? _oldStore = Environment.GetEnvironmentVariable("PLAN_REVIEW_DIR"), _oldSession = Environment.GetEnvironmentVariable("CLAUDE_CODE_SESSION_ID");
    private readonly string _repo;
    private readonly Dictionary<int, string> _records = new() { [12] = "decision a\n\nHe wants it blue.", [13] = "decision b\n\nAnd small." };
    private string _session = "";

    public SourcesTests()
    {
        _repo = Path.Combine(_dir, "box", "r");
        Directory.CreateDirectory(Path.Combine(_repo, "docs"));
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _dir);
        foreach (var n in new[] { "a.md", "b.md", "c.cs" }) Write("docs/" + n, n + " says\nthis\n");
        Write(".gitignore", "out/\n");
        foreach (var args in new string[][] { ["init", "-q"], ["config", "core.autocrlf", "false"], ["add", "-A"], ["-c", "user.name=t", "-c", "user.email=t@t", "commit", "-qm", "start"] }) Assert.True(Git.Exec(_repo, TimeSpan.FromSeconds(30), args).Ok);
        Session("one");
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _oldStore);
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", _oldSession);
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---- a session, as Claude Code writes it ------------------------------------------------------------------------------------------

    private void Session(string name) { Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", _session = name); Says("user", "fix it"); }
    private string T => Path.Combine(_dir, _session + ".jsonl");
    private string P(string name) => Path.GetFullPath(Path.Combine(_repo, name));

    private string Write(string name, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(P(name))!);
        File.WriteAllText(P(name), text);
        return P(name);
    }

    private void Line(object line, string? to = null) { Directory.CreateDirectory(Path.GetDirectoryName(to ?? T)!); File.AppendAllText(to ?? T, JsonSerializer.Serialize(line) + "\n"); Thread.Sleep(2); }

    private void Says(string who, string text) => Line(new { type = who, uuid = Guid.NewGuid().ToString(), promptSource = "typed", entrypoint = "cli", sessionId = _session, timestamp = DateTimeOffset.UtcNow,
        message = new { role = who, content = who == "user" ? (object)text : new[] { new { type = "text", text } } } });

    /// <summary>One Read call and its result.</summary>
    private void Result(string path, object? result, string? to = null, string tool = "Read")
    {
        var id = "toolu_" + Guid.NewGuid().ToString("N");
        Line(new { type = "assistant", sessionId = _session, timestamp = DateTimeOffset.UtcNow, message = new { role = "assistant", content = new[] { new { type = "tool_use", id, name = tool, input = new { file_path = path } } } } }, to);
        Line(new { type = "user", sessionId = _session, timestamp = DateTimeOffset.UtcNow, message = new { role = "user", content = new[] { new { type = "tool_result", tool_use_id = id, content = "x" } } }, toolUseResult = result ?? "Error: File does not exist." }, to);
    }

    private void Read(string name, int from = 1, int count = int.MaxValue, string? to = null)
    {
        var lines = File.ReadAllText(P(name)).ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
        var came = lines.Skip(from - 1).Take(count).ToArray();
        Result(P(name), new { type = "text", file = new { filePath = P(name), content = string.Join('\n', came), numLines = came.Length, startLine = from, totalLines = lines.Length } }, to);
    }

    private void Pages(string name, int first, int count) => Result(P(name), new { type = "parts", file = new { filePath = P(name), originalSize = new FileInfo(P(name)).Length, outputDir = "x", count }, firstPage = first });

    private const string List = "- A page that shows the hours\n- A button that prints it\n- The old page is gone";

    private (int Code, string Said) Put(string sources, string list = List)
    {
        var (file, o) = (Path.Combine(_dir, "BRIEF.md"), new StringWriter());
        File.WriteAllText(file, list + "\n\n" + sources);
        var was = Environment.CurrentDirectory;
        Environment.CurrentDirectory = _repo;
        try { return (JobList.Put(file, o, new(_records.GetValueOrDefault, id => id == 7 ? "State: open" : null)), o.ToString()); }
        finally { Environment.CurrentDirectory = was; }
    }

    /// <summary>The list with these sources, shown to him, and his ok.</summary>
    private string Job(string sources, string list = List)
    {
        var (code, said) = Put(sources, list);
        Assert.True(code == 0, said);
        Says("assistant", list);
        Says("user", "ok");
        return said;
    }

    private string Hook(string what, string tool = "Edit")
    {
        var o = new StringWriter();
        var payload = JsonSerializer.Serialize(new { hook_event_name = "PreToolUse", session_id = _session, tool_use_id = "c", transcript_path = T, cwd = _repo, tool_name = tool, tool_input = tool == "Edit" ? (object)new { file_path = what } : new { command = what, prompt = what } });
        Assert.Equal(0, Cli.Program.Run(["plan-review", "--hook", "--no-log", "--cache-dir", _dir, "--sandbox", Path.Combine(_dir, "box")], () => payload, o, new StringWriter(), Path.Combine(_dir, "errors.log")));
        return o.ToString();
    }

    private const string New = "docs/new.md";
    private void Shut(string left) { var said = Hook(New); Assert.Contains("\"deny\"", said); Assert.Contains(left, said); }
    private string Open(string what = New) { var said = Hook(what); Assert.DoesNotContain("\"deny\"", said); return said; }

    // ---- what is named ----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void AListNamesItsSources()
    {
        Assert.Equal(2, Put("").Code);
        Assert.Contains("no line \\\"Sources:\\\"".Replace("\\", ""), Put("").Said);
        Assert.Contains("Sources: 0, 0 things to read", Put("Sources: none").Said);
        Assert.Contains("Sources: 3, 3 things to read", Put("## Sources:\n- `docs/a.md`\n* docs/b.md - what it says now\n3. #12").Said);
    }

    [Theory]
    [InlineData("docs/gone.md", "docs/gone.md is not there")]
    [InlineData("docs/gone/*.md", "is not there")]
    [InlineData("docs/*.xyz", "holds no file to read")]
    [InlineData("docs/empty.md", "docs/empty.md is empty")]
    [InlineData("#99", "there is no record #99")]
    [InlineData("row 99", "there is no row 99")]
    [InlineData("docs/broken.pdf", "docs/broken.pdf: it cannot be opened as a PDF")]
    [InlineData("docs/half.pdf", "docs/half.pdf: it")]
    [InlineData("docs/three.pdf pages 2-4", "it has 3")]
    [InlineData("docs/a.md pages 1-2", "has no pages")]
    public void WhatCannotBeCountedIsRefusedByName(string source, string why)
    {
        Write("docs/empty.md", "");
        Write("docs/broken.pdf", "%PDF-1.7\nnothing of the kind");
        Pdf("docs/three.pdf", "one", "two", "three");
        File.WriteAllBytes(P("docs/half.pdf"), File.ReadAllBytes(P("docs/three.pdf"))[..400]);
        var (code, said) = Put("Sources:\n- docs/b.md\n- " + source);
        Assert.Equal(2, code);
        Assert.Contains(why, said);
        Shut("has not typed ok");   // nothing was kept
    }

    // ---- what is counted --------------------------------------------------------------------------------------------------------------

    private static string[] Names(string name, string path) => Sources.CountFile(name, path).Things.Select(t => t.Name).ToArray();

    private void Pdf(string name, params string[] pages)
    {
        var b = new PdfDocumentBuilder();
        var font = b.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var text in pages) { var page = b.AddPage(PageSize.A4); if (text.Length > 0) page.AddText(text, 12, new PdfPoint(25, 700), font); }
        File.WriteAllBytes(P(name), b.Build());
    }

    [Fact]
    public void KorCountsPagesFilesAndPartsItself()
    {
        Pdf("docs/five.pdf", "1", "2", "3", "4", "5");
        Assert.Equal(["page 1 of x", "page 2 of x", "page 3 of x", "page 4 of x", "page 5 of x"], Names("x", P("docs/five.pdf")));
        Write("docs/long.txt", string.Concat(Enumerable.Range(1, 2100).Select(i => i + "\n")));
        Assert.Equal(["lines 1-1000 of x", "lines 1001-2000 of x", "lines 2001-2100 of x"], Names("x", P("docs/long.txt")));
        Write("docs/wide.txt", string.Join('\n', Enumerable.Repeat(new string('w', 9_000), 5)));
        Assert.Equal(["lines 1-2 of x", "lines 3-4 of x", "lines 5-5 of x"], Names("x", P("docs/wide.txt")));
        // a folder as it stands: new files too, without what git ignores and empty ones; an ignored folder that is named is counted
        File.Delete(P("docs/five.pdf")); File.Delete(P("docs/long.txt")); File.Delete(P("docs/wide.txt"));
        Write("out/x.txt", "x"); Write("docs/sub/d.md", "x"); Write("docs/sub/none.md", "");
        Assert.Contains("Sources: 1, 4 things to read", Put("Sources: docs").Said);
        Assert.Contains("Sources: 1, 3 things to read", Put("Sources: docs/**/*.md", "- x\n- y\n- s").Said);
        Assert.Contains("Sources: 1, 2 things to read", Put("Sources: docs/?.md", "- x\n- y\n- z").Said);
        Assert.Contains("Sources: 1, 1 things to read", Put("Sources: out", "- x\n- y\n- w").Said);
        Assert.Contains("Sources: 1, 5 things to read", Put("Sources: .", "- x\n- y\n- v").Said);   // and .gitignore
        // named twice is counted once
        Assert.Contains("Sources: 2, 2 things to read", Put("Sources:\ndocs/?.md\ndocs/a.md", "- x\n- y\n- u").Said);
        Pdf("docs/five.pdf", "1", "2", "3", "4", "5");
        Assert.Contains("Sources: 2, 4 things to read", Put("Sources:\ndocs/five.pdf pages 1-3\ndocs/five.pdf p. 3-4", "- x\n- y\n- t").Said);
    }

    // ---- what counts as read ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void AWriteWaitsForTheLastPage()
    {
        Pdf("docs/five.pdf", "1", "2", "3", "4", "5");
        Assert.Contains("Sources: 1, 5 things to read", Job("Sources: docs/five.pdf"));
        Shut("read 0 of 5, skipped 0, left: page 1 of docs/five.pdf");
        Assert.Contains("\"deny\"", Hook("git commit -am x", "Bash"));
        Pages("docs/five.pdf", 1, 3);
        Pages("docs/five.pdf", 5, 1);
        Shut("read 4 of 5, skipped 0, left: page 4 of docs/five.pdf");
        Says("assistant", "I have read all five pages.");
        Shut("read 4 of 5");
        Assert.Equal("", Hook("cat docs/a.md; dotnet test x", "Bash"));
        Pages("docs/five.pdf", 4, 1);
        Assert.Contains("\"systemMessage\":\"read 5 of 5, skipped 0\"", Open());
        Assert.Equal("", Open());   // said once
    }

    [Fact]
    public void OnlyWhatCameBackWholeIsRead()
    {
        Write("docs/long.txt", string.Concat(Enumerable.Range(1, 1500).Select(i => $"line {i}\r\n")));
        Job("Sources: docs/long.txt");
        void Still(string left) => Shut("left: " + left);
        Result(P("docs/long.txt"), null);                                                                     // it failed
        Result(P("docs/long.txt"), new { stdout = File.ReadAllText(P("docs/long.txt")), filePath = P("docs/long.txt") }, tool: "Bash");   // a shell printed it
        Result(P("docs/long.txt"), new { type = "text", file = new { filePath = P("docs/long.txt"), content = File.ReadAllText(P("docs/long.txt")), numLines = 1500, startLine = 1, totalLines = 1500 } }, tool: "Other");   // not the Read tool
        Result(P("docs/long.txt"), new { type = "text", file = new { filePath = P("docs/long.txt"), content = "line 1\nsomething else", numLines = 1500, startLine = 1, totalLines = 1500 } });   // it says 1500 and holds two, one of them another
        Still("lines 1-1000 of docs/long.txt, lines 1001-1500 of docs/long.txt");
        Read("docs/long.txt", 1, 600);
        Read("docs/long.txt", 602, 899);   // cut off: line 601 never came
        Still("lines 1-1000 of docs/long.txt");
        Read("docs/long.txt", 590, 20);
        Open();
    }

    [Fact]
    public void AHelpersReadingCountsAndAnotherSessionsDoesNot()
    {
        Job("Sources:\ndocs/a.md\ndocs/b.md");
        Read("docs/a.md", to: Path.Combine(_dir, _session, "subagents", "agent-1.jsonl"));
        Read("docs/b.md", to: Path.Combine(_dir, "other.jsonl"));
        Shut("read 1 of 2, skipped 0, left: docs/b.md");
        Read("docs/b.md");
        Open();
    }

    [Fact]
    public void APictureIsReadByItsResultThoughThatNamesNoFile()
    {
        File.WriteAllBytes(P("docs/p.png"), [137, 80, 78, 71, 0, 1, 2]);
        File.WriteAllBytes(P("docs/q.msg"), [0, 1, 2]);
        Assert.Contains("cannot open docs/q.msg", Job("Sources:\ndocs/p.png\ndocs/q.msg"));
        Result(P("docs/a.md"), new { type = "image", file = new { base64 = "x", originalSize = 7 } });
        Shut("left: docs/p.png, docs/q.msg");
        Result(P("docs/p.png"), new { type = "image", file = new { base64 = "x", originalSize = 7 } });
        Shut("read 1 of 2, skipped 0, left: docs/q.msg");
    }

    [Fact]
    public void ARecordAndARowAreReadInKorsOwnPrint()
    {
        var said = Job("Sources:\n- #12\n- record 13\n- board row 7");
        var print = Path.GetFullPath(Path.Combine(_dir, "print-one.md"));   // as the Read tool names it, however the store's folder was written
        Assert.Contains(print, said);
        Assert.Contains("He wants it blue.", File.ReadAllText(print));
        Read(print, 1, 4);
        Shut("read 1 of 3, skipped 0, left: record #13, row 7");
        Read(print);
        Open();
    }

    [Fact]
    public void AFileThatChangedSinceItWasReadIsReadAgain()
    {
        Job("Sources: docs/?.md");
        Read("docs/a.md");
        Shut("read 1 of 2");
        Write("docs/a.md", "now it says\nthat\n");
        Shut("read 0 of 2");
        Read("docs/a.md"); Read("docs/b.md");
        File.Delete(P("docs/b.md"));
        Shut("left: docs/b.md");
        Put("Sources: docs/?.md\nskip: docs/b.md - it was taken out meanwhile");
        Open();
    }

    // ---- what is skipped --------------------------------------------------------------------------------------------------------------

    [Fact]
    public void ASkipHasAReasonIsOneThingAndNeverCostsHisOk()
    {
        Pdf("docs/three.pdf", "1", "2", "3");
        Job("Sources: docs/three.pdf");
        Pages("docs/three.pdf", 1, 2);
        Shut("left: page 3 of docs/three.pdf");
        foreach (var (skip, why) in new[] { ("page 3 of three.pdf", "has no reason"), ("page 3 of three.pdf - blank", "has no reason"), ("three.pdf - it is not needed", "name each page"), ("page 4 of three.pdf - it is not needed", "has no page 4"), ("docs/gone.pdf - it is not needed", "nothing that is counted"), ("three.pdf pages 1-3 - they are not needed", "One thing a line") })
        {
            var (code, said) = Put("Sources: docs/three.pdf\n- skip: " + skip);
            Assert.Equal(2, code);
            Assert.Contains(why, said);
        }
        Assert.Contains("his ok stands. Sources: 1, 3 things to read: read 2 of 3, skipped 1", Put("Sources: docs/three.pdf\n- skip: page 3 of three.pdf - only the printer's marks").Said);
        foreach (var way in new[] { "docs/three.pdf page 3", "three.pdf, pages 3", "three.pdf p. 3", "three.pdf pages 3-3", "`page 3 of docs/three.pdf`" }) Assert.Contains("skipped 1", Put($"Sources: docs/three.pdf\n- skip: {way} - only the printer's marks").Said);
        Assert.Contains("read 2 of 3, skipped 1; skipped page 3 of docs/three.pdf: only the printer", Open());
    }

    [Fact]
    public void ASourceIsAddedAndNeverTakenOut()
    {
        Job("Sources:\ndocs/a.md\ndocs/b.md");
        Read("docs/a.md");
        var (code, said) = Put("Sources: docs/a.md");
        Assert.Equal(2, code);
        Assert.Contains("\"docs/b.md\" was named", said);
        Shut("read 1 of 2");
        Put("Sources:\ndocs/a.md\ndocs/b.md\ndocs/c.cs");
        Read("docs/b.md");
        Shut("read 2 of 3, skipped 0, left: docs/c.cs");
        Read("docs/c.cs");
        Open();
    }

    // ---- read once --------------------------------------------------------------------------------------------------------------------

    private const string Done = "- [x] A page that shows the hours: /hours\n- [x] A button that prints it: top right\n- [x] The old page is gone: git log 1a2b";

    [Fact]
    public void ASecondJobAsksOnlyForWhatChanged()
    {
        Pdf("docs/four.pdf", "one", "two", "three", "four");
        Job("Sources:\ndocs/four.pdf\ndocs/a.md");
        Result(P("docs/four.pdf"), new { type = "pdf", file = new { filePath = P("docs/four.pdf"), base64 = "x", originalSize = new FileInfo(P("docs/four.pdf")).Length } });
        Read("docs/a.md");
        Open();
        Assert.NotNull(JobList.End(_session, T, Done));
        Shut("needs its own list");
        Pdf("docs/four.pdf", "one", "two", "THREE", "four");
        const string next = "- x\n- y\n- z";
        Assert.Contains("Sources: 2, 5 things to read: read 4 of 5, skipped 0, left: page 3 of docs/four.pdf", Job("Sources:\ndocs/four.pdf\ndocs/a.md", next));
        Shut("read 4 of 5, skipped 0, left: page 3 of docs/four.pdf");
        Pages("docs/four.pdf", 3, 1);
        Open();
    }

    [Fact]
    public void AnotherSessionOpensWhatWasKeptAndReadsWhatChanged()
    {
        Pdf("docs/four.pdf", "one", "two", "", "four");
        Job("Sources:\ndocs/four.pdf\ndocs/a.md\ndocs/b.md");
        Pages("docs/four.pdf", 1, 4); Read("docs/a.md"); Read("docs/b.md");
        Open();
        Session("two");
        Write("docs/b.md", "another text\n");
        var print = Path.GetFullPath(Path.Combine(_dir, "print-two.md"));
        Assert.Contains(print, Job("Sources:\ndocs/four.pdf\ndocs/a.md\ndocs/b.md"));
        Shut("read 0 of 6");
        Assert.Contains("page 2 of docs/four.pdf, read by session one on", File.ReadAllText(print));
        Assert.DoesNotContain("another text", File.ReadAllText(print));
        Read(print);
        Shut("read 4 of 6, skipped 0 (4 from the words kept of an earlier reading), left: page 3 of docs/four.pdf, docs/b.md");   // a page without words, and the one that changed
        Pages("docs/four.pdf", 3, 1); Read("docs/b.md");
        Open();
    }

    // ---- Codex's cases, 2 Jan ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void AStarIsNoFileAndARecordIsCountedOnceAndALineTooLongIsSkipped()
    {
        Write("docs/_.md", "x\n");
        Assert.Contains("Sources: 1, 3 things to read", Put("Sources: docs/*.md").Said);
        Assert.Contains("Sources: 3, 1 things to read", Put("Sources:\n#12\nrecord 12\nrecord #12 - what he said", "- x\n- y\n- a").Said);
        Write("docs/a.html", "<p>\n<img src=\"" + new string('A', 60_000) + "\">\n");
        Assert.Contains("cannot open docs/a.html", Put("Sources: docs/a.html", "- x\n- y\n- b").Said);
    }

    [Fact]
    public void AResultWithoutItsContentShowsNothing()
    {
        Pdf("docs/two.pdf", "1", "2");
        File.WriteAllBytes(P("docs/p.png"), [137, 80, 78, 71]);
        Write("docs/a.md", "one\n\n");   // its last line is blank
        Job("Sources:\ndocs/two.pdf\ndocs/p.png\ndocs/a.md");
        var size = new FileInfo(P("docs/two.pdf")).Length;
        Result(P("docs/two.pdf"), new { type = "pdf", file = new { filePath = P("docs/two.pdf"), originalSize = size } });
        Result(P("docs/two.pdf"), new { type = "reference", file = new { filePath = P("docs/two.pdf"), base64 = "x", count = 2, originalSize = size } });
        Result(P("docs/two.pdf"), new { type = "parts", file = new { filePath = P("docs/two.pdf"), count = 2, originalSize = size + 1 }, firstPage = 1 });   // another file stood there then
        Result(P("docs/p.png"), new { type = "image", file = new { originalSize = 4 } });
        Result(P("docs/a.md"), new { type = "text", file = new { filePath = P("docs/a.md"), content = "one\n", numLines = 1, startLine = 1, totalLines = 2 } });   // one line came, not two
        Shut("read 0 of 4");
    }

    [Fact]
    public void OnlyThePagesNamedAreAskedForWhenThePdfChanges()
    {
        Pdf("docs/five.pdf", "1", "2", "3", "4", "5");
        Job("Sources: docs/five.pdf pages 1-2");
        Pages("docs/five.pdf", 1, 1);
        Shut("read 1 of 2");
        Pdf("docs/five.pdf", "1", "2", "3", "4", "five");
        Shut("read 1 of 2, skipped 0, left: page 2 of docs/five.pdf");
    }

    [Fact]
    public void AFileEmptiedMeanwhileIsNotRead()
    {
        Job("Sources: docs/?.md");
        Read("docs/b.md"); Read("docs/a.md");
        Write("docs/a.md", "");
        Shut("left: docs/a.md");
    }

    [Fact]
    public void WhatStandsInThePrintIsWhatKorPrinted()
    {
        Job("Sources: #12");
        var print = Path.GetFullPath(Path.Combine(_dir, "print-one.md"));
        File.WriteAllText(print, File.ReadAllText(print).Replace("blue", "red"));
        Read(print);
        Shut("left: record #12");
        Put("Sources: #12");   // printed again
        Read(print);
        Open();
    }

    [Fact]
    public void WhatCannotBeOpenedIsNotReadAndCanStillBeSkipped()
    {
        Job("Sources: docs/b.md");
        Read("docs/b.md");
        Open();
        using (var held = new FileStream(P("docs/a.md"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Assert.Contains("cannot be seen", Hook("docs/a.md"));
        Session("two");
        Job("Sources: docs/b.md");
        Read("docs/b.md", 1, 1);
        Write("docs/b.md", "another\n");
        using (var held = new FileStream(P("docs/b.md"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Shut("cannot be seen");
            Put("Sources: docs/b.md\nskip: docs/b.md - another program holds it");
            Open();
        }
    }

    /// <summary>What markdown puts around a whole line goes, and any other star or underline is the source's own.</summary>
    [Theory]
    [InlineData("**Sources:**\n**/*.cs", "**/*.cs")]
    [InlineData("Sources: **/*.cs", "**/*.cs")]
    [InlineData("**Sources:** **/*.cs", "**/*.cs")]
    [InlineData("**Sources:** docs/**", "docs/**")]
    [InlineData("Sources: __init__.py", "__init__.py")]
    [InlineData("## Sources\n", null)]
    [InlineData("## Sources:\n- docs/*\n***\n---", "docs/*")]
    [InlineData("**Sources: none**", "none")]
    [InlineData("**Sources: docs/a.md**", "docs/a.md")]
    [InlineData("_Sources:_ docs/a.md", "docs/a.md")]
    [InlineData("**Sources**: docs/a.md", "docs/a.md")]
    [InlineData("Sources:\n**docs/a.md**\n- **docs/b.md**\n* _n.md\n_m.md", "docs/a.md|docs/b.md|_n.md|_m.md")]
    [InlineData("Sources:\n*.md\n**/x/**", "*.md|**/x/**")]
    [InlineData("Sources:\n`docs/a.md`\n**skip: docs/b.md - it is not needed**", "docs/a.md", "docs/b.md - it is not needed")]
    public void AStarIsTheSourcesOwnUnlessItMarksTheWholeLine(string text, string? named, string? skipped = null)
    {
        var (list, sources, skips) = Sources.Parts(List + "\n\n" + text);
        Assert.Equal(named is null ? List + "\n\n" + text : List, list);
        Assert.Equal(named, sources is null ? null : string.Join('|', sources));
        Assert.Equal(skipped ?? "", string.Join('|', skips));
    }

    /// <summary>While sources are unread a call that may write is compared after it, and one that could not be looked at is refused, as before his ok.</summary>
    [Fact]
    public void UntilAllIsReadTheLockLooksAsItDoesBeforeHisOk()
    {
        Job("Sources: docs/a.md");
        Shut("left: docs/a.md");
        Assert.Equal("", Hook("git log -1", "Bash"));
        Assert.Single(Directory.GetFiles(_dir, "look-one-c.json"));
        var payload = JsonSerializer.SerializeToElement(new { session_id = _session });
        Assert.Contains("not every source is read", WriteLock.WhenItCannotLook(payload));
        Read("docs/a.md");
        FileStream Held() => new(JobList.FileOf(_session) + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        using (Held()) Assert.Equal("", Open());   // it opens, and the line waits until it can be kept
        Assert.Equal(JobList.State.Ok, JobList.Read(_session, T, headless: true)!.List);
        Assert.NotNull(JobList.Of(_session)!.Line);
        using (Held()) Assert.Null(JobList.Tell(_session));
        Assert.Contains("read 1 of 1", JobList.Tell(_session));
        Assert.Null(JobList.Tell(_session));
        Assert.Null(WriteLock.WhenItCannotLook(payload));
    }

    /// <summary>A source added while a call was looking at the older count: that look opens nothing.</summary>
    [Fact]
    public void ALookAtAnOlderCountOpensNothing()
    {
        Job("Sources: docs/a.md");
        Read("docs/a.md");
        var list = JobList.FileOf(_session);
        var held = JsonSerializer.Deserialize<JobList.Kept>(File.ReadAllText(list))!;
        File.WriteAllText(list, JsonSerializer.Serialize(held with { Counted = held.Counted!.Value.AddSeconds(1) }));
        Shut("counted anew at this moment");
        Assert.Null(JobList.Of(_session)!.Read);
    }

    // ---- a file nobody named ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void AFileThatIsChangedWasReadWhole()
    {
        Job("Sources: none");
        Assert.Contains("has not read that file whole: read 0 of 1, left: a.md", Hook("docs/a.md"));
        Assert.Contains("has not read that file whole", Hook("sed -i s/a/b/ docs/a.md", "Bash"));
        Open("docs/new.md");
        Open("lanes/note.md");
        Read("docs/a.md");
        Open("docs/a.md");
        Write("docs/a.md", "changed by the session itself\n");
        Open("docs/a.md");
        Write("docs/new.md", "x\n");
        Open("docs/new.md");
        Put("Sources: none\nskip: docs/b.md - only its name changes");
        Open("docs/b.md");
        Assert.Contains("\"deny\"", Hook("docs/c.cs"));
    }

    // ---- when something cannot be read ------------------------------------------------------------------------------------------------

    [Fact]
    public void WhatCannotBeReadKeepsItShutAndSaysWhy()
    {
        Job("Sources: docs/a.md");
        Read("docs/a.md");
        var (count, read) = (Path.Combine(_dir, "sources-one.json"), Path.Combine(_dir, "read-one.json"));
        var text = File.ReadAllText(count);
        foreach (var broken in new[] { "", text[..(text.Length / 2)], "{}", text.Replace("\"Of\":\"", "\"Of\":\"0") }) { File.WriteAllText(count, broken); Shut("keep the list again"); }
        File.Delete(count);
        Shut("keep the list again");
        Put("Sources: docs/a.md");
        File.WriteAllText(read, "{\"Upto\":");   // it can be made again from the transcript
        using (var held = new FileStream(read + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) Shut("cannot be seen");
        Open();
    }

    [Fact]
    public void AListKeptBeforeSourcesWereAskedForIsOpenWithHisOk()
    {
        File.WriteAllText(JobList.FileOf(_session), JsonSerializer.Serialize(new { Text = List, At = DateTimeOffset.UtcNow }));
        Shut("has not typed ok");
        Says("assistant", List); Says("user", "ok");
        Open("docs/a.md");
    }

    [Fact]
    public async Task ManyCallsAtOnceLoseNothing()
    {
        Job("Sources: docs/?.md");
        Read("docs/a.md"); Read("docs/b.md");
        var all = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() => JobList.Read(_session, T, headless: true)!.List)));
        Assert.All(all, s => Assert.Equal(JobList.State.Ok, s));
        Assert.Equal(1, Enumerable.Range(0, 3).Count(_ => JobList.Tell(_session) is not null));
    }
}
