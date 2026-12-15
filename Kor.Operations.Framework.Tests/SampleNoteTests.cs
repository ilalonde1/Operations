using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): <see cref="SampleNote"/>, the C# port of claude_bash_sample_guard.py and
/// claude_grep_sample_guard.py, run as the hook runs it (kor capture-tool --only sample --hook, and --hook alone).
/// COVERS: the 28 cases of the bash test (13 noted, 14 silent, 1 with no tool_response; 4 went silent on 15 Dec, #156654; that one gains the event and tool name every
/// hook payload carries) and the 16 checks of the grep test, the two origins among them; Python's search window, splitlines and
/// case; which cuts are of a search or list (#156654), groups, loops and quoted words among them; a failed call; --only sample touching no database and writing no event; a full capture recording what it did, with the note
/// as one JSON object beside it; the note standing when the capture throws, and out before a database that does not answer;
/// WholeGate's cut patterns unchanged by the shared list.
/// DOES NOT COVER: the installed kor.exe under the real settings; Claude Code showing the note to the model; a hook killed at its
/// timeout (what Claude Code does with text already printed). Same-class fault it would miss: a matcher that never reaches kor.
/// </summary>
[Collection(LiveDb.Name)]
public sealed class SampleNoteTests
{
    private static readonly string Module = $"zz-test-sample-{Guid.NewGuid().ToString("N")[..8]}";
    private static readonly string[] Alone = { "capture-tool", "--only", "sample", "--hook" };

    private static string Lines(int n) => string.Join("\n", Enumerable.Range(1, n).Select(i => $"line {i}"));

    private static string Payload(string tool, object input, object? response, string evt = "PostToolUse", string? error = null)
    {
        var p = new Dictionary<string, object?>
        {
            ["hook_event_name"] = evt, ["session_id"] = "zz-test-sample", ["cwd"] = AppContext.BaseDirectory,
            ["transcript_path"] = "C:/zz/none.jsonl", ["tool_name"] = tool, ["tool_input"] = input,
        };
        if (response is not null) p["tool_response"] = response;
        if (error is not null) p["error"] = error;
        return JsonSerializer.Serialize(p);
    }

    private static string Bash(string command, string stdout, string tool = "Bash") =>
        Payload(tool, new { command }, new { stdout, stderr = "", interrupted = false });

    /// <summary>What the hook prints, read as Claude Code reads it: nothing, or ONE JSON object whose note comes back.</summary>
    private static string? Run(string? payload, string[]? args = null, BrainDb? db = null, string? log = null)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var own = log ?? Path.Combine(Path.GetTempPath(), $"kor-sample-test-{Guid.NewGuid():N}.log");
        Assert.Equal(0, Program.Run(args ?? Alone, () => payload, output, error, own, db));
        if (log is null) { Assert.True(!File.Exists(own) || args is not null, "the note alone writes no file"); File.Delete(own); }
        Assert.Equal("", error.ToString());
        if (output.ToString().Length == 0) return null;
        using var j = JsonDocument.Parse(output.ToString());
        var said = j.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal("PostToolUse", said.GetProperty("hookEventName").GetString());
        return said.GetProperty("additionalContext").GetString();
    }

    private static string? Note(string command, string stdout) => Run(Bash(command, stdout));

    private static string BashText(string how) =>
        $"TRUNCATED OUTPUT ({how}). This is a SAMPLE, not the population.\n"
        + "Do not write \"all\", \"every\", \"none\", \"only\", or a range/distribution from it, and do not close a finding on it.\n"
        + "To make a claim about the whole, re-run so the command counts it:  ... | wc -l   or   ... | sort | uniq -c\n"
        + "Then state it as X of Y.";

    // ---- claude_bash_sample_guard_test.py: 13 NOTICE, 14 SILENT, 1 without a tool_response ---------------------------------

    public static TheoryData<string, string, string> Noted() => new()
    {
        { "grep -oE \"implied thickness [0-9.]+ in\" report.txt | head -5", Lines(5), "head" },   // ORIGIN, 2026-09-01
        { "git log --oneline | head", Lines(10), "head" },
        { "grep -n x a.py | head -20 | cut -c1-100", Lines(4), "head" },
        { "grep -n x a.py | head -3 > top.txt; echo ok", "ok", "head" },
        { "Get-ChildItem | Select-Object -First 5", Lines(5), "Select-Object -First" },
        { "grep -m 3 x a.txt", Lines(3), "grep -m" },
        { "for f in $(ls | head -5); do grep -n x $f; done", Lines(2), "head" },
        { "x=$(git log --oneline | head -3); echo $x", Lines(1), "head" },
        { "n=`ls | head -5`; echo $n", Lines(1), "head" },
        { "git log --oneline | head -5 >&2", "", "head" },
        { "git log --oneline | head -5 &> f.txt", "", "head" },
        // ORIGIN as it ran (row 2139, Operations 6b3b880f L10557): the grep -c is in another pipeline
        { "grep -oE \"JBP_V-WALL[^:]*: outline\" \"$SP/r.txt\" | head -5; echo \"--- count ---\"; grep -c \"could not be resolved\" \"$SP/r.txt\"",
          Lines(5) + "\n--- count ---\n37", "head" },
        { "ls | head -3 && ls | wc -l", Lines(4), "head" },
    };

    [Theory]
    [MemberData(nameof(Noted))]
    public void BashTest_ACutThatMayHaveDroppedLines_IsNoted(string command, string stdout, string how) =>
        Assert.Equal(BashText(how), Note(command, stdout));

    public static TheoryData<string, string> Silent() => new()
    {
        { "git log -1 --format=%H | head -1", "" },
        { "python -I tools/board_render.py --text 2>&1 | head -5", Lines(3) },
        { "grep -n x e2k_columns.py | head -20", Lines(10) },
        { "grep -n a f.py | head; grep -n b g.py", Lines(5) },
        { "sed -n 1,80p short.py", Lines(40) },
        { "Get-ChildItem | Select-Object -First 5", Lines(2) },
        { "dotnet test x 2>&1 | head -50", Lines(12) },
        { "grep -c x f | head -5", Lines(5) },
        { "ls | wc -l", Lines(1) },
        { "echo hi", Lines(1) },
        // noted until 15 Dec (#156654): a page of a file, the end of a run
        { "dotnet test x 2>&1 | tail -n 3", Lines(3) },
        { "sed -n 1,80p tools/guard_log.py", Lines(80) },
        { "sed -n 40,80p tools/guard_log.py", Lines(10) },
        { "tail -n +2 x.csv", Lines(2) },
    };

    [Theory]
    [MemberData(nameof(Silent))]
    public void BashTest_AWholeOrCountedOutput_IsSilent(string command, string stdout) => Assert.Null(Note(command, stdout));

    [Fact]
    public void BashTest_NoToolResponse_EveryCutIsNoted() =>
        Assert.Equal(BashText("head"), Run(Payload("Bash", new { command = "git log | head -1" }, null)));

    [Fact]
    public void TheBashTestsCasesAreAllHere() => Assert.Equal(28, Noted().Count + Silent().Count + 1);

    // ---- which cuts matter: a cut search or list (Ian's yes, 15 Dec, #156654) ------------------------------------------------------

    [Theory]
    [InlineData("grep -oE \"implied thickness [0-9.]+ in\" report.txt | head -5")]   // ORIGIN, 2026-09-01
    [InlineData("rg x src | head -5")]
    [InlineData("find . -name '*.cs' | head -5")]
    [InlineData("ls -la /c/x | tail -5")]
    [InlineData("git log --oneline | head -5")]
    [InlineData("git -C \"C:/VIsual Studio Projects/Framework\" log --oneline | head -5")]
    [InlineData("git --no-pager diff --name-only | head -5")]
    [InlineData("git worktree list | head -5")]
    [InlineData("git show --stat HEAD | head -5")]
    [InlineData("sqlcmd -S x -Q \"SELECT 1\" | head -5")]
    [InlineData("/c/KOR-Operations/kor/kor.exe recall \"x y\" | head -5")]
    [InlineData("K=/c/KOR-Operations/kor/kor.exe; \"$K\" recall x | head -5")]
    [InlineData("dotnet test x 2>&1 | grep Failed | head -5")]
    [InlineData("timeout 60 grep -rn x . | head -5")]
    [InlineData("git ls-files | xargs -0 grep -l x | head -5")]
    [InlineData("cat names.txt | xargs -n 1 grep -l x | head -5")]
    [InlineData("grep x $(cat names.txt) | head -5")]
    [InlineData("cat f | grep x |\n  head -5")]
    [InlineData("ls | sed -n 1,5p")]
    [InlineData("grep -m 5 x a.txt")]
    [InlineData("powershell -Command \"gci C:/x | Select-Object -First 5\"")]
    [InlineData("echo \"$(ls | head -5)\"")]
    // a group or a loop that holds a search
    [InlineData("for f in a b; do grep -n x $f; done | head -5")]
    [InlineData("(grep a f; grep b f) | head -5")]
    [InlineData("{ grep a f; grep b f; } | head -5")]
    [InlineData("for f in a b; do if [ -f $f ]; then grep x $f; fi; cat $f; done 2>/dev/null | head -5")]
    public void ACutSearchOrList_IsNoted(string command) => Assert.NotNull(Note(command, Lines(5)));

    [Theory]
    [InlineData("sed -n 1,5p file.cs")]
    [InlineData("cat file | head -5")]
    [InlineData("head -5 file")]
    [InlineData("cd x && head -5 file")]
    [InlineData("dotnet test x 2>&1 | tail -5")]
    [InlineData("git push 2>&1 | tail -1")]
    [InlineData("git commit -m \"grep x -m 5\" | tail -1")]
    [InlineData("git show HEAD:a.cs | sed -n 1,5p")]
    [InlineData("python x_test.py | tail -1")]
    [InlineData("python kor_review.py review $(git log -1 --format=%H) | tail -1")]
    [InlineData("python x.py `git log -1 --format=%H` | tail -1")]
    [InlineData("ls; dotnet build x | tail -5")]           // the list is in another pipeline
    [InlineData("grep -c x f\ncat f | head -5")]
    [InlineData("for f in a b; do cat $f; done | head -5")]
    [InlineData("ls; (cat a; cat b) | head -5")]
    [InlineData("ls && { cat a | head -5; }")]
    // a search word in quotes or a path is no search
    [InlineData("cat find-list.txt | head -5")]
    [InlineData("cat \"a grep | sort.txt\" | head -5")]
    [InlineData("echo 'ls; grep x' | head -5")]
    [InlineData("python tools/ls/find.py | head -5")]
    public void ACutPageOfAFile_OrTheEndOfARun_IsSilent(string command) => Assert.Null(Note(command, Lines(5)));

    // review 5477: the $( ) a loop runs over, or one inside a group, changes nothing that the group holds (a list that only feeds a
    // loop of cat leaves pages to cut); xargs options with a value
    [Theory]
    [InlineData("for f in $(ls); do grep -n x $f; done | head -5", true)]
    [InlineData("for f in $(ls); do cat $f; done | head -5", false)]
    [InlineData("(echo $(ls); cat x) | head -5", false)]
    [InlineData("cat names.txt | xargs -I % grep -l x % | head -5", true)]
    [InlineData("cat names.txt | xargs -d '\\n' grep -l x | head -5", true)]
    public void ASubstitutionInALoopOrGroup_AndXargsOptions_AreReadPast(string command, bool noted) =>
        Assert.Equal(noted, Note(command, Lines(5)) is not null);

    // ---- Python's own readings --------------------------------------------------------------------------------------------------

    [Fact]
    public void TheSearchWindowEndsTheString_SoALimitCutShortByItIsReadAsPythonReadsIt()
    {
        // pat.search(cmd, start, start + 40): $ matches at start + 40, whatever the command holds after it
        string Cut(int spaces) => "ls |" + new string(' ', spaces) + "head -c 5";
        Assert.Null(Note(Cut(35), Lines(3)));        // the window ends right after "head": a bare head, 10 lines
        Assert.NotNull(Note(Cut(35), Lines(10)));
        Assert.Null(Note(Cut(34), Lines(3)));        // after "head "
        Assert.NotNull(Note(Cut(33), Lines(3)));     // the "-" is inside it: the limit cannot be read
        Assert.NotNull(Note(Cut(36), Lines(3)));     // "hea"
    }

    [Theory]
    [InlineData("a\rb\r", 2)]
    [InlineData("a\fb", 2)]
    [InlineData("a\vb\u2028c", 3)]
    [InlineData("a\u0085b\u001cc\u001dd\u001ee\u2029f", 6)]
    [InlineData("a\r\nb\r\n", 2)]
    [InlineData("a\n\nb\n", 3)]
    [InlineData("\n", 1)]
    [InlineData("", 0)]
    public void PrintedLinesAreCountedAsSplitlinesCountsThem(string stdout, int lines)
    {
        Assert.Null(Note($"ls | head -{lines + 1}", stdout));
        if (lines > 0) Assert.NotNull(Note($"ls | head -{lines}", stdout));
    }

    [Theory]
    [InlineData("ls | sed -n '1,9p'", 8, false)]
    [InlineData("ls | sed -n '1,9p'", 9, true)]
    [InlineData("gci | Select-Object -First 9", 8, false)]
    [InlineData("gci | Select-Object -First 9", 9, true)]
    [InlineData("ls | HEAD -5", 5, false)]                       // case as typed, as the Python
    [InlineData("gci | select-object -first 5", 5, false)]
    [InlineData("ls | head -99999999999999999999", 5, false)]    // a limit past int
    [InlineData("ls | COUNT x | head -5", 5, false)]             // its counts ignore case
    public void OtherLimitsAndCase(string command, int printed, bool noted) => Assert.Equal(noted, Note(command, Lines(printed)) is not null);

    [Fact]
    public void OnlyStdoutIsRead_AndAnUnpairedSurrogateIsStillText()
    {
        Assert.Null(Run(Payload("Bash", new { command = "ls | head -3" }, new { stdout = Lines(2), stderr = Lines(9) })));
        Assert.NotNull(Run(Payload("Bash", new { command = "ls | head -3" }, new { stdout = (string?)null })));   // no stdout to count: noted
        // a long output cut inside an emoji: JSON carries half a pair, which System.Text.Json will not read as a string
        var split = Bash("ls | head -2", "MARK").Replace("MARK", "a\\n\\ud83d");
        Assert.Equal(BashText("head"), Run(split));
        Assert.Null(Run(split.Replace("head -2", "head -3")));
    }

    // ---- claude_grep_sample_guard_test.py: 16 checks ------------------------------------------------------------------------------

    private static string Grep(object? response) => Payload("Grep", new { pattern = "(?i)amend|retire|supersed", head_limit = 15 }, response);

    private static string GrepText(string limit, string shown, string total) =>
        $"TRUNCATED GREP RESULT (head_limit {limit}): showing {shown} of {total}. This is a SAMPLE, not the population.\n"
        + "Do not write \"all\", \"every\", \"none\", \"only\", \"there is no\", or a range/distribution from it, and do not close a finding on it.\n"
        + "To make a claim about the whole: re-run with head_limit 0, or output_mode \"count\" / \"files_with_matches\" with head_limit 0, then state it as X of Y.";

    [Fact]
    public void GrepTest_Checks1To3And14_TheOrigin15Of65_IsNotedWithItsNumbers() =>   // ORIGIN, 2026-10-27 (Mistake 76)
        Assert.Equal(GrepText("15", "15 lines", "65 lines"), Run(Grep(new { mode = "content", numFiles = 0, filenames = Array.Empty<string>(),
            numLines = 15, totalLines = 65, appliedLimit = 15, content = "NetworkOpsStore.cs:59: ... retire ..." })));

    [Fact]
    public void GrepTest_Checks4To8_EachOtherCutIsNoted()
    {
        Assert.Equal(GrepText("250", "250 lines", "392 lines"), Run(Grep(new { mode = "content", numLines = 250, totalLines = 392, appliedLimit = 250, content = "x" })));
        Assert.Equal(GrepText("15", "the first 15", "an unknown total"), Run(Grep("...RetiredUtc IS NULL;\");\n\n[Showing results with pagination = limit: 15]")));
        Assert.Null(Run(Grep("a.cs:1: x\nb.cs:2: y")));
        Assert.Equal(GrepText("40", "40 files", "41 files"), Run(Grep(new { mode = "files_with_matches", numFiles = 40, totalFiles = 41, appliedLimit = 40 })));
        Assert.Equal(GrepText("20", "20 files", "an unknown total"), Run(Grep(new { mode = "files_with_matches", numFiles = 20, appliedLimit = 20 })));
    }

    [Fact]
    public void GrepTest_Checks9To13And15And16_AWholeResult_AnotherTool_OrABadPayload_IsSilent()
    {
        Assert.Null(Run(Grep(new { mode = "content", numLines = 40, totalLines = 40, content = "x" })));
        Assert.Null(Run(Grep(new { mode = "files_with_matches", numFiles = 2 })));
        Assert.Null(Run(Grep(new { mode = "content", numLines = 15, totalLines = 15, appliedLimit = 15, content = "x" })));
        Assert.Null(Run(Payload("Bash", new { command = "grep x" }, new { mode = "content", numLines = 15, totalLines = 65, appliedLimit = 15 })));
        Assert.Null(Run(Grep(null)));
        Assert.Null(Run(Grep(new { mode = "content", numLines = 3, content = "x" })));
        foreach (var bad in new[] { "not json", "[1]", "{}", "", null }) Assert.Null(Run(bad));
    }

    [Fact]
    public void Grep_TheOtherShapesThePythonReads()
    {
        Assert.Equal(GrepText("5", "the first 5 entries", "an unknown total"), Run(Grep(new { mode = "count", appliedLimit = 5 })));
        Assert.Equal(GrepText("5", "5 lines", "9 lines"), Run(Grep(new { numLines = 5, totalLines = 9, appliedLimit = 5 })));   // no mode: content
        Assert.Equal(GrepText("7", "the first 7", "an unknown total"), Run(Grep(new[] { new { type = "text", text = "x\n[Showing results with pagination = limit: 7]" } })));
        Assert.Null(Run(Grep(new { mode = "content", numLines = 5, totalLines = 9, appliedLimit = (int?)null })));
    }

    // ---- which calls it answers ------------------------------------------------------------------------------------------------------

    [Fact]
    public void AFailedCall_PowerShell_AndAnUnknownOnlyName_PrintNothing()
    {
        var failed = Payload("Bash", new { command = "ls x | head -5" }, null, "PostToolUseFailure", "Exit code 2");
        Assert.Null(Run(failed));
        Assert.Null(Run(failed, new[] { "capture-tool", "--hook" }));
        Assert.Null(Run(Bash("gci | Select-Object -First 5", Lines(5), "PowerShell")));
        Assert.Null(Run(Bash("gci | Select-Object -First 5", Lines(5), "PowerShell"), new[] { "capture-tool", "--hook" }));
        // a full capture answers a Bash payload only: the Grep matcher runs --only sample
        Assert.Null(Run(Grep(new { mode = "content", numLines = 15, totalLines = 65, appliedLimit = 15 }), new[] { "capture-tool", "--hook" }));
        Assert.Null(Run(Bash("ls | head -5", Lines(5)), new[] { "capture-tool", "--only", "bash", "--hook" }));
    }

    // ---- beside the capture --------------------------------------------------------------------------------------------------------------

    private const string BuildOut = "Build succeeded.\n    0 Warning(s)\n    0 Error(s)\n\nTime Elapsed 00:00:09.16";
    private const string Build = "dotnet build Kor.Operations.Framework.Cli 2>&1 | grep -v warning | tail -5";
    private static string[] Full => new[] { "capture-tool", "--module", Module, "--hook" };
    private static List<StoredEvent> Events(BrainDb db) => BrainStore.Last(Module, 50, null, db).ToList();

    [Fact]
    public void AFullCapture_RecordsWhatItDid_WithTheNoteAsOneObject_AndAFailedCallIsStillRecorded()
    {
        using var db = BrainDb.OpenRolledBack();
        Assert.Null(Run(Bash(Build.Replace(" | tail -5", ""), BuildOut), Full, db));
        Assert.Equal(BashText("tail"), Run(Bash(Build, BuildOut), Full, db));
        Assert.Null(Run(Payload("Bash", new { command = Build }, null, "PostToolUseFailure", "Exit code 1\nBuild FAILED.\n    1 Error(s)"), Full, db));
        var rows = Events(db).OrderBy(e => e.Id).ToList();
        Assert.Equal(new[] { "build", "build", "build" }, rows.Select(r => r.Kind));
        Assert.Equal(rows[0].Outcome, rows[1].Outcome);
        Assert.Equal("fail", rows[2].Outcome);
    }

    [Fact]
    public void TheNoteAlone_OrAnUnknownName_WritesNoEvent_AndOpensNoDatabase()
    {
        using var db = BrainDb.OpenRolledBack();
        Assert.NotNull(Run(Bash(Build, BuildOut), new[] { "capture-tool", "--only", "sample", "--module", Module, "--hook" }, db));
        Assert.Null(Run(Bash(Build, BuildOut), new[] { "capture-tool", "--only", "smaple", "--module", Module, "--hook" }, db));
        Assert.Empty(Events(db));
        var closed = BrainDb.OpenRolledBack();
        closed.Dispose();   // any use of it throws, and a hook-mode throw is logged: Run asserts there is no log (args left out)
        Assert.NotNull(Run(Bash(Build, BuildOut), db: closed));
    }

    [Fact]
    public void WhenTheCaptureThrows_TheNoteIsStillPrinted_AndTheFailureLogged()
    {
        var db = BrainDb.OpenRolledBack();
        db.Dispose();
        var log = Path.Combine(Path.GetTempPath(), $"kor-sample-test-{Guid.NewGuid():N}.log");
        Assert.Equal(BashText("tail"), Run(Bash(Build, BuildOut), Full, db, log));
        Assert.Single(File.ReadAllLines(log));
        File.Delete(log);
    }

    [Fact]
    public async Task TheNoteIsOutBeforeADatabaseThatNeverAnswers()
    {
        // a server that accepts and stays silent; the process is killed once the note is read, so it logs nothing to the real hook log
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var start = new ProcessStartInfo("dotnet", new[] { Path.Combine(AppContext.BaseDirectory, "kor.dll") }.Concat(Full))
            { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.Environment["KORBRAIN_SQL"] = $"Server=127.0.0.1,{((IPEndPoint)silent.LocalEndpoint).Port};Database=x;User Id=x;Password=x;";
        using var p = Process.Start(start)!;
        try
        {
            p.StandardInput.Write(Bash(Build, BuildOut));
            p.StandardInput.Close();
            var wait = TimeSpan.FromSeconds(12);
            Assert.Contains("TRUNCATED OUTPUT (tail)", await p.StandardOutput.ReadLineAsync().WaitAsync(wait));
            using var reached = await silent.AcceptTcpClientAsync().WaitAsync(wait);   // the capture went on to its database, and waits there
            Assert.False(p.HasExited);
        }
        finally { p.Kill(true); }
    }

    [Theory]
    [InlineData("capture-tool --hook", false)]
    [InlineData("capture-tool --only sample --hook", true)]   // it records nothing
    public void EnrollCheck_TakesTheNoteAloneForNoCaptureHook(string verb, bool missing)
    {
        var settings = JsonSerializer.Serialize(new { hooks = new { PostToolUse = new[] { new { matcher = "Bash|PowerShell",
            hooks = new[] { new { type = "command", command = "C:/KOR-Operations/kor/kor.exe " + verb } } } } } });
        Assert.Equal(missing, Enroll.EnrollCheck.SettingsFindings(settings, "X").Any(f => f.StartsWith("missing PostToolUse (Bash|PowerShell) kor capture-tool")));
    }

    // ---- the shared list ----------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void WholeGatesCutPatterns_AreWhatTheyWereBeforeTheListWasShared()
    {
        var before = new (string, string)[]
        {
            (@"\|\s*head\b", "head"), (@"\|\s*tail\b(?!\s+-n\s*\+)(?!\s+\+)", "tail"), (@"(?:^|[;&|]\s*)head\s+-", "head"),
            (@"(?:^|[;&|]\s*)tail\s+-(?!n\s*\+)", "tail"), (@"grep\b[^|;]*\s-\w*m\s*\d+", "grep -m"),
            (@"sed\s+-n\s+['""]?\d+\s*,\s*\d+p", "sed -n range"), (@"Select-Object\s+-First\b", "Select-Object -First"),
            (@"\bcut\s+-c", "cut -c"), (@"\b(?:Get-Content|gc)\b[^;|\r\n]*\s-(?:Tail|TotalCount)\b", "Get-Content limit"),
        };
        Assert.Equal(before, Whole.WholeGate.Cuts.Select(c => (c.Re.ToString(), c.How)));
        Assert.All(Whole.WholeGate.Cuts, c => Assert.True(c.Re.Options.HasFlag(RegexOptions.IgnoreCase)));
    }
}
