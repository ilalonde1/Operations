using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Records;
using Kor.Operations.Framework.Stall;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// G1, the stall guard (board row 1308). Covers: the seed's shape (NetworkOps 7b3e2b20 - a mailbox refused through Graph
/// twice, the first with exit 0, then the SAME mailbox through Outlook MAPI) is refused, naming both failures, and the
/// mailbox's other routes and other mailboxes are not; a diagnosis naming the target after the second failure clears it
/// (and one made before it, or a decision, does not); a success in between re-opens; failures older than the window do
/// not count; a result not yet on disk counts for nothing (the lag case allows); a bare 403 in data, a grep line, a
/// phrase the command searched for and "moved to the background" are not failures; the exit class needs the same error
/// line, is re-opened by an edit, and a changed python -c script is another family; the empty class is the identical
/// query; an MCP tool's error twice on one host is refused on that host; the hook verb (live KorStandards, rolled back)
/// denies with the JSON Claude Code reads and logs one oversight.GuardRefusal row, and allows once a finding naming the
/// target is in brain.Memory.
/// Does NOT cover: a real transcript (the 30-day replay does, kor stall --replay); the hook's wiring (EnrollCheckTests).
/// </summary>
[Collection(LiveDb.Name)]
public class StallTests
{
    // A bare drive in sqlcmd's input-file error is not a refusal on every resource the command mentions.
    // Covers corrected file arguments, inline queries and a diagnosis plus that query; not arbitrary client errors.
    // Same-class miss: a different client's malformed path still falls back to the command's resources.
    [Theory]
    [InlineData("python -I tools/SqlQuery/oq.py -q \"SELECT 1\"")]
    [InlineData("python -I tools/SqlQuery/oq.py -i one.sql")]
    [InlineData("kor record --module Operations --kind finding --says fixed; python -I tools/SqlQuery/oq.py -q \"SELECT 1\"")]
    public void SqlcmdBareDriveInputFailureDoesNotStallACorrectedCommand(string retry)
    {
        const string cd = "cd \"C:/work/Operations\" && ";
        const string failed = cd + "python -I tools/SqlQuery/oq.py -i \"C:/tmp/one.sql\"";
        const string error = "Sqlcmd: Error: Error occurred while opening or operating on file C: (Reason: Access is denied).";
        var history = new[] { Call("Bash", failed, error, 0), Call("Bash", failed, error, 1) };
        Assert.False(StallGuard.Decide(Call("Bash", cd + retry, null, 2), history, NoDiagnosis, T0.AddMinutes(2)).Refuse);
        Assert.True(StallGuard.Decide(Call("Bash", failed, null, 2), history, NoDiagnosis, T0.AddMinutes(2)).Refuse);
    }

    private static readonly DateTimeOffset T0 = new(2026, 11, 3, 19, 25, 0, TimeSpan.Zero);
    private int _line;

    private StallCall Call(string tool, string text, string? output, int minutes, bool error = false) =>
        new(++_line, T0.AddMinutes(minutes), $"id{_line}", tool, text, output, error, output is null ? null : T0.AddMinutes(minutes).AddSeconds(20));

    private const string Forbidden = "jmarkulin [marrokal] ERROR Response status code does not indicate success: Forbidden (Forbidden).\n" +
                                     "jdesroches [marrokal] ERROR Response status code does not indicate success: Forbidden (Forbidden).";

    private static string? NoDiagnosis(StallTarget t, DateTimeOffset a) => null;

    /// <summary>The seed's shape: Graph on four mailboxes (two refused, exit 0), a read, Graph on the two again (exit 5).</summary>
    private List<StallCall> Seed() => new()
    {
        Call("PowerShell", "& pwsh -NoProfile -File \"C:/t/g.ps1\" -BoxList \"contact,carmstrong,jmarkulin,jdesroches\"",
             "== contact [marrokal]: 0 total\n== carmstrong [30113]: 2 total\n" + Forbidden, 0),
        Call("PowerShell", "Get-Content \"C:/t/tasks/x.output\"; date", "November 3, 2026 12:25:56 PM", 1),
        Call("PowerShell", "date; & pwsh -NoProfile -File \"C:/t/g.ps1\" -BoxList \"jmarkulin,jdesroches\"",
             "Exit code 5\nNovember 3, 2026 12:34:00 PM\n" + Forbidden, 9, error: true),
    };

    private const string Outlook = "$o=New-Object -ComObject Outlook.Application; $ns=$o.GetNamespace(\"MAPI\")\n" +
                                   "foreach($u in 'jmarkulin','jdesroches'){ $rc=$ns.CreateRecipient(\"$u@korstructural.com\") }";

    [Fact]
    public void TheSameMailboxByAnotherRouteIsRefusedAtTheThirdAttempt()
    {
        var h = Seed();
        var d = StallGuard.Decide(Call("PowerShell", Outlook, null, 9), h, NoDiagnosis, T0.AddMinutes(9.2));
        Assert.True(d.Refuse);
        Assert.Equal("jmarkulin", d.Target!.Name);
        Assert.Equal("refused", d.Second!.Class);
        Assert.Contains("line 1", d.Reason);   // both failures named
        Assert.Contains("line 3", d.Reason);
        Assert.Contains("Forbidden", d.Reason);
        // the first failure carried exit code 0: it was read from the output
        Assert.NotNull(StallGuard.Classify(h[0]));
    }

    [Fact]
    public void AnotherMailboxAndTheSecondAttemptAreAllowed()
    {
        var h = Seed();
        Assert.False(StallGuard.Decide(Call("PowerShell", "& pwsh -File \"C:/t/g.ps1\" -BoxList \"contact\"", null, 10), h, NoDiagnosis, T0.AddMinutes(10)).Refuse);
        // after ONE failure the retry is allowed (seed :305 - the first Forbidden had not happened yet)
        Assert.False(StallGuard.Decide(Call("PowerShell", Outlook, null, 2), h.Take(2).ToList(), NoDiagnosis, T0.AddMinutes(2)).Refuse);
    }

    [Fact]
    public void TheRecordAndTextAboutTheTargetAreNotAttemptsOnIt()
    {
        var h = Seed();
        Assert.False(StallGuard.Decide(Call("PowerShell", "C:/KOR-Operations/kor/kor.exe record --module NetworkOps --kind finding --name x --says \"Graph refuses jmarkulin\" --source query:SELECT 1", null, 10),
                                       h, NoDiagnosis, T0.AddMinutes(10)).Refuse);
        Assert.False(StallGuard.Decide(Call("Bash", "python -I \"C:/f/tools/kor_brain.py\" note --lane NetworkOps --name x --kind feedback --description \"jmarkulin is refused\"", null, 10),
                                       h, NoDiagnosis, T0.AddMinutes(10)).Refuse);
        Assert.False(StallGuard.Decide(Call("Bash", "git commit -m \"g.ps1: jmarkulin needs the grant\" && grep -n jmarkulin notes.md", null, 10),
                                       h, NoDiagnosis, T0.AddMinutes(10)).Refuse);
    }

    [Fact]
    public void ADiagnosisNamingTheTargetAfterTheSecondFailureClearsIt()
    {
        var h = Seed();
        var second = h[2].ResultAt!.Value;
        // a finding naming jmarkulin made one minute after the second failure (so after the first, too)
        string? Diag(StallTarget t, DateTimeOffset after) => t.Name == "jmarkulin" && second.AddMinutes(1) > after ? "brain.Memory #1 (finding)" : null;
        var d = StallGuard.Decide(Call("PowerShell", "Graph again on jmarkulin@korstructural.com", null, 20), h, Diag, T0.AddMinutes(20));
        Assert.False(d.Refuse);
        Assert.Contains("brain.Memory #1", d.ClearedBy);
        // only jdesroches named: still refused on that mailbox
        Assert.True(StallGuard.Decide(Call("PowerShell", "Outlook on 'jdesroches'", null, 20), h, Diag, T0.AddMinutes(20)).Refuse);
    }

    [Fact]
    public void TheReplaysDiagnosisNeedsAKindThatDiagnosesAndTheName()
    {
        var h = Seed();
        h.Add(Call("Write", "C:/t/lesson.md", "File created", 10) with { Content = "Graph refused jmarkulin until the grant propagates." });
        h.Add(Call("PowerShell", "python -I \"C:/f/tools/kor_brain.py\" note --lane NetworkOps --name x --kind decision --body-file \"C:/t/lesson.md\"", "('1', 'NULL')", 11));
        var next = Call("PowerShell", Outlook, null, 12);
        // a decision is not a diagnosis
        Assert.True(StallGuard.Decide(next, h, (t, a) => StallGuard.DiagnosedInTranscript(h, t, a), next.At!.Value).Refuse);
        h.Add(Call("PowerShell", "python -I \"C:/f/tools/kor_brain.py\" note --lane NetworkOps --name y --kind feedback --body-file \"C:/t/lesson.md\"", "('2', 'NULL')", 12));
        var later = Call("PowerShell", "Outlook on 'jmarkulin'", null, 13);
        var d = StallGuard.Decide(later, h, (t, a) => StallGuard.DiagnosedInTranscript(h, t, a), later.At!.Value);
        Assert.False(d.Refuse);
        Assert.Contains("--kind feedback", d.ClearedBy);
    }

    [Fact]
    public void ARecordBeforeTheFailuresOrNamingAnotherWordDoesNotClear()
    {
        // a feedback note naming jmarkulin made BEFORE the first failure (review row 407: the 'after' was never exercised)
        var h = new List<StallCall>
        {
            Call("Write", "C:/t/old.md", "File created", -10) with { Content = "jmarkulin's mailbox needs a FullAccess grant." },
            Call("Bash", "python -I kor_brain.py note --kind feedback --body-file \"C:/t/old.md\"", "('1', 'NULL')", -9),
        };
        h.AddRange(Seed());
        var next = Call("PowerShell", Outlook, null, 12);
        Assert.True(StallGuard.Decide(next, h, (t, a) => StallGuard.DiagnosedInTranscript(h, t, a), next.At!.Value).Refuse);
        // a whole word: "running" is no diagnosis of the family "netops run"
        var fam = new List<StallCall>
        {
            Call("Bash", "netops run --script a.ps1", "Exit code 4\nSIGN-IN NEEDED", 0, true),
            Call("Bash", "netops run --script a.ps1", "Exit code 4\nSIGN-IN NEEDED", 1, true),
            Call("Bash", "python -I kor_brain.py note --kind finding --description \"netops running still\"", "('2', 'NULL')", 2),
        };
        var again = Call("Bash", "netops run --script a.ps1", null, 3);
        Assert.True(StallGuard.Decide(again, fam, (t, a) => StallGuard.DiagnosedInTranscript(fam, t, a), again.At!.Value).Refuse);
        // a kor record is not an EDIT either: it does not re-open the family by being made (review row 414)
        var viaKor = fam.Append(Call("Bash", "kor record --module Operations --kind finding --name y --says \"netops running still\" --source query:SELECT 1", "recorded #9", 3)).ToList();
        var again2 = Call("Bash", "netops run --script a.ps1", null, 3);
        Assert.True(StallGuard.Decide(again2, viaKor, (t, a) => StallGuard.DiagnosedInTranscript(viaKor, t, a), again2.At!.Value).Refuse);
        fam.Add(Call("Bash", "python -I kor_brain.py note --kind finding --description \"netops run needs Ian's sign-in (exit 4)\"", "('3', 'NULL')", 3));
        var after = Call("Bash", "netops run --script a.ps1", null, 4);
        Assert.False(StallGuard.Decide(after, fam, (t, a) => StallGuard.DiagnosedInTranscript(fam, t, a), after.At!.Value).Refuse);
    }

    [Fact]
    public void ARecordBetweenTheTwoFailuresResetsTheCount()
    {
        // failure, a finding naming jmarkulin, failure: only one failure since the record - the next attempt is allowed
        var s = Seed();
        var h = new List<StallCall>
        {
            s[0], s[1],
            // the names are in the body file, so the record itself is no attempt on the mailboxes (a success would also re-open)
            Call("Write", "C:/t/why.md", "File created", 4) with { Content = "jmarkulin and jdesroches: the grant is 1 minute old." },
            Call("Bash", "python -I kor_brain.py note --kind finding --body-file \"C:/t/why.md\"", "('4', 'NULL')", 5),
        };
        h.Add(s[2] with { Line = ++_line });
        var next = Call("PowerShell", Outlook, null, 12);
        Assert.False(StallGuard.Decide(next, h, (t, a) => StallGuard.DiagnosedInTranscript(h, t, a), next.At!.Value).Refuse);
    }

    [Fact]
    public void ARecordChainedToARetryIsStillARetry()
    {
        var h = Seed();
        var d = StallGuard.Decide(Call("PowerShell", "kor record --module NetworkOps --kind finding --name x --says \"y\" --source query:SELECT 1; " + Outlook, null, 10),
                                  h, NoDiagnosis, T0.AddMinutes(10));
        Assert.True(d.Refuse);
        // a record chained with a step that does not touch the mailbox is not a retry (review row 414)
        Assert.False(StallGuard.Decide(Call("Bash", "python -I kor_brain.py note --kind finding --description \"jmarkulin refused\" && python -I kor_brain.py show --name x", null, 10),
                                       h, NoDiagnosis, T0.AddMinutes(10)).Refuse);
        // a record piped into a filter is still only a record (seed :446)
        Assert.False(StallGuard.Decide(Call("PowerShell", "python -I \"C:/f/kor_brain.py\" note --kind feedback --description \"jmarkulin\" 2>&1 | Select-Object -Last 5", null, 10),
                                       h, NoDiagnosis, T0.AddMinutes(10)).Refuse);
    }

    [Fact]
    public void ASuccessInBetweenReopensAndOldFailuresExpire()
    {
        var h = Seed();
        h.Add(Call("PowerShell", "& pwsh -File \"C:/t/g.ps1\" -BoxList \"jmarkulin\"", "== jmarkulin [marrokal]: 3 total", 30));
        // jmarkulin worked; jdesroches has not: the Outlook call names both, so it is still refused - on jdesroches
        var d = StallGuard.Decide(Call("PowerShell", Outlook, null, 31), h, NoDiagnosis, T0.AddMinutes(31));
        Assert.True(d.Refuse);
        Assert.Equal("jdesroches", d.Target!.Name);
        Assert.False(StallGuard.Decide(Call("PowerShell", "Outlook on 'jmarkulin'", null, 31), h, NoDiagnosis, T0.AddMinutes(31)).Refuse);
        var old = Seed();
        Assert.False(StallGuard.Decide(Call("PowerShell", Outlook, null, 200), old, NoDiagnosis, T0.AddMinutes(200)).Refuse);
    }

    [Fact]
    public void AMessageFromIanOrAPeerSinceTheSecondFailureReopens()
    {
        var h = Seed();
        h.Add(new StallCall(++_line, T0.AddMinutes(12), "p", StallTranscript.Prompt, "human", "", false, T0.AddMinutes(12)));
        Assert.False(StallGuard.Decide(Call("PowerShell", Outlook, null, 13), h, NoDiagnosis, T0.AddMinutes(13)).Refuse);
        // a prompt BEFORE the second failure does not
        var s = Seed();
        var before = new List<StallCall>
        {
            s[0], s[1],
            new(s[1].Line + 1, T0.AddMinutes(8), "p", StallTranscript.Prompt, "human", "", false, T0.AddMinutes(8)),   // "check now"
            s[2] with { Line = s[1].Line + 2 },
        };
        Assert.True(StallGuard.Decide(Call("PowerShell", Outlook, null, 13), before, NoDiagnosis, T0.AddMinutes(13)).Refuse);
    }

    [Fact]
    public void AResultNotYetOnDiskCountsForNothing()
    {
        var h = Seed();
        h[2] = h[2] with { Output = null, ResultAt = null, IsError = false };   // the transcript lags: the second result is missing
        Assert.False(StallGuard.Decide(Call("PowerShell", Outlook, null, 9), h, NoDiagnosis, T0.AddMinutes(9.2)).Refuse);
    }

    [Theory]
    [InlineData("grep -n Forbidden src/Client.cs", "12:    case HttpStatusCode.Forbidden: // 403 Forbidden")]          // searched for
    [InlineData("sed -n 1,40p src/Client.cs", "  // a 403 (Forbidden) from Graph means the grant is not live yet")] // a reader's data
    [InlineData("python -I report.py", "rows: 401, 403, 404 in 3 sheets")]                                           // bare numbers
    [InlineData("dotnet test x", "Command did not complete within its 240s timeout and was moved to the background (ID: b1).")]
    public void DataIsNotAFailure(string command, string output) =>
        Assert.Null(StallGuard.Classify(Call("Bash", command, output, 0)));

    // 27 Dec: words a command PRINTED taken as its own failure (record #166617; the refusal of 19:51:35). Covers: the two real
    // commands, a git show, a stored note, a real program beside a read; and that a read's own error, a program's refusal at exit 0,
    // a failing command that also prints source, and its evidence line are kept. DOES NOT COVER: a script that prints stored text.
    private const string Catch = "catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* stays open: it only asks again */ }";

    [Theory]
    [InlineData("cd \"C:/w/Operations-onep\"; cat Cli/Program.StartDocs.cs | cut -c1-230; F=$(ls Framework/*/StartDocs.cs); echo \"$F\"; grep -v \"^using\" $F | cut -c1-260 | head -150", Catch)]
    [InlineData("cd \"C:/w/Operations-pkgcopy/Framework\" && sed -n 480,796p Enforce/AskedGuard.cs; cat Enforce/Rules.cs Enforce/CoordinatorApproval.cs", Catch)]
    // GuardRefusal 29825, 27 Dec 20:05, 'operations-pkgcopy' (records #167078, #167079): an edit and a build that printed source,
    // then a git grep and two reads
    [InlineData("node ed.js; cd \"C:/w/Operations-pkgcopy\" && dotnet build -v q; sed -n 40,60p Framework/Enforce/PackageCopyGuard.cs",
                "    0 Error(s)\ncatch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Answer(null, $\"{full} cannot be read\"); }")]
    [InlineData("cd \"C:/w/Operations-pkgcopy\" && git grep -n \"OpenRolledBack\" -- Tests/KorInstallGuardTests.cs | head; sed -n 1,40p Cli/Program.Enforce.cs; sed -n 150,200p Tests/AppZipGuardTests.cs",
                "try { Directory.Delete(_root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }")]
    // 27 Dec 20:14 and 20:18, 'scratchpad': saved replay lines that quote other commands' errors
    [InlineData("for l in 863 303; do grep -E \"line:$l\" \"C:/t/scratchpad/dropped.jsonl\" | cut -c1-420; done",
                "\"evidence\":\"Sqlcmd: Error: Error occurred while opening or operating on file C: (Reason: Access is denied).")]
    [InlineData("C:/t/scratchpad/kor-new/kor.exe stall --replay C:/t/list.txt > C:/t/f.jsonl; grep failure C:/t/f.jsonl | sort | uniq -c",
                "      1 \"cls\":\"refused\"\t\"evidence\":\"| Response status code does not indicate success: 401 (Unauthorized).")]
    [InlineData("cd C:/w/Operations && git show HEAD:Framework/Start/StartDocs.cs", Catch)]
    [InlineData("cd C:/w/Operations && git show HEAD:docs/notes.md", "The share said Access is denied on 3 Nov.")]
    [InlineData("python -I C:/w/tools/kor_brain.py show --lane Operations --name gaps", "- SamGov 1 failed (06:00): HTTP 401. The list left this one out.")]
    [InlineData("cd C:/w/Operations; sed -n 1,9p notes.md; dotnet build -v q", "The share said Access is denied on 3 Nov.\n    0 Error(s)")]
    [InlineData("python -I gen.py", Catch)]
    public void TextACommandPrintedIsNotItsFailure(string command, string output) =>
        Assert.Null(StallGuard.Classify(Call("Bash", command, output, 0)));

    [Theory]
    [InlineData("cd C:/w && cat //KOR-FS01/E$/a.txt", "Exit code 1\ncat: //KOR-FS01/E$/a.txt: Permission denied", true, "refused")]
    [InlineData("ls //KOR-FS01/E$; cat a.txt", "ls: cannot open directory '//KOR-FS01/E$': Permission denied\ntext", false, "refused")]
    [InlineData("git fetch origin; git show HEAD:a.cs", "Exit code 128\n" + Catch + "\nfatal: unable to access: Permission denied", true, "refused")]
    // the four real ones the first cut of this fix lost (replay 13-27 Dec), beside a read or a heredoc at exit 0
    [InlineData("sed -n 1,40p README.md | cut -c1-200; python -I tools/SqlQuery/oq.py -d KorTransmittals -Q \"SELECT 1\"", "text\nSqlcmd: Error: Microsoft ODBC Driver 17 for SQL Server : Login failed for user 'opportunities_app'..", false, "refused")]
    [InlineData("cat > gtok.sh <<'EOF'\necho token\nEOF\nbash gtok.sh", "{\"error\":{\"code\":\"ErrorAccessDenied\",\"message\":\"Access is denied. Check credentials and try again.\"}}", false, "refused")]
    [InlineData("cat notes.md; bash gtok.sh", "{\"error\":{\"code\":\"ErrorAccessDenied\",\"message\":\"Access is denied. Check credentials and try again.\"}}", false, "refused")]
    [InlineData("date; pwsh -File g.ps1", "jmarkulin ERROR Response status code does not indicate success: Forbidden (Forbidden).", false, "refused")]
    [InlineData("pwsh -File g.ps1 | tail -5", "jmarkulin ERROR Response status code does not indicate success: Forbidden (Forbidden).", false, "refused")]
    [InlineData("sed -n 1,40p src/Client.cs; python -I g.py KOR-FS01", "Exit code 5\n" + Catch + "\nKOR-FS01: Access is denied.", true, "refused")]
    [InlineData("sed -n 1,40p src/Client.cs; dotnet build App", "Exit code 1\n" + Catch + "\nApp.cs(3,1): error CS1002: ; expected", true, "exit")]
    public void ACommandsOwnFailureIsKeptBesideWhatItPrints(string command, string output, bool error, string cls)
    {
        var f = StallGuard.Classify(Call("Bash", command, output, 0, error));
        Assert.NotNull(f);
        Assert.Equal(cls, f.Class);
        Assert.DoesNotContain("catch", f.Evidence);   // the evidence is the failure, not the printed source
    }

    [Fact]
    public void TwoReadsOfTheSameSourceDoNotStallTheThird()
    {
        const string cd = "cd \"C:/w/Operations-pkgcopy/Kor.Operations.Framework\" && ";
        var h = new[] { Call("Bash", cd + "sed -n 200,409p Enforce/A.cs; cat Enforce/B.cs", Catch, 0), Call("Bash", cd + "sed -n 1,199p Enforce/A.cs; cat Enforce/C.cs", Catch, 1) };
        Assert.False(StallGuard.Decide(Call("Bash", cd + "cat Enforce/Rules.cs", null, 2), h, NoDiagnosis, T0.AddMinutes(2)).Refuse);
    }

    [Theory]
    [InlineData("curl -s https://x.example.com/api", "HTTP/1.1 401 Unauthorized", "refused")]
    [InlineData("Test-Path '\\\\192.168.1.18\\C$'", "System error 5 has occurred.\nAccess is denied.", "refused")]
    [InlineData("ssh KOR-FS01 hostname", "ssh: connect to host KOR-FS01 port 22: Connection timed out", "timeout")]
    // a time or date leading a status line is not a grep line number (review row 412)
    [InlineData("python -I g.py jmarkulin", "12:34:56 jmarkulin ERROR Response status code does not indicate success: Forbidden (Forbidden).", "refused")]
    [InlineData("python -I g.py jmarkulin", "2026-11-03 12:34:56,001 ERROR Access is denied: \\\\KOR-FS01\\E$", "refused")]
    public void RefusalsAndTimeoutsAreReadFromTheOutput(string command, string output, string cls) =>
        Assert.Equal(cls, StallGuard.Classify(Call("Bash", command, output, 0))!.Class);

    [Fact]
    public void TheExitClassNeedsTheSameErrorAndIsReopenedByAnEdit()
    {
        const string fail = "Exit code 1\nTraceback (most recent call last):\n  File \"x.py\", line 4\nKeyError: 'gates'";
        var h = new List<StallCall>
        {
            Call("Bash", "python -I tools/check_x.py run.json", fail, 0, true),
            Call("Bash", "python -I tools/check_x.py run.json --verbose", fail, 1, true),
        };
        var next = Call("Bash", "python -I tools/check_x.py run.json", null, 2);
        var d = StallGuard.Decide(next, h, NoDiagnosis, T0.AddMinutes(2));
        Assert.True(d.Refuse);
        Assert.Equal("family", d.Target!.Kind);
        Assert.Contains("KeyError", d.Second!.Evidence);
        // an edit after the second failure: the fix loop is work
        var edited = h.Append(Call("Edit", "C:/r/tools/check_x.py", "updated", 2)).ToList();
        Assert.False(StallGuard.Decide(next, edited, NoDiagnosis, T0.AddMinutes(3)).Refuse);
        // a different error the second time: progress
        var moved = new List<StallCall> { h[0], h[1] with { Output = "Exit code 1\nTraceback (most recent call last):\nValueError: x" } };
        Assert.False(StallGuard.Decide(next, moved, NoDiagnosis, T0.AddMinutes(2)).Refuse);
        // grep exit 1 is a report, not a failure
        Assert.Null(StallGuard.Classify(Call("Bash", "grep -c foo a.txt", "Exit code 1\n0", 0, true)));
    }

    [Fact]
    public void AChangedInlineScriptIsAnotherFamily()
    {
        const string fail = "Exit code 1\nTraceback (most recent call last):\nUnicodeEncodeError: 'charmap' codec can't encode character";
        var h = new List<StallCall>
        {
            Call("Bash", "python -I -c \"print(t)\" a.pdf", fail, 0, true),
            Call("Bash", "PYTHONIOENCODING=utf-8 python -I -c \"print(t)\" a.pdf", fail, 1, true),
        };
        Assert.True(StallGuard.Decide(Call("Bash", "python -I -c \"print(t)\" a.pdf", null, 2), h, NoDiagnosis, T0.AddMinutes(2)).Refuse);
        Assert.False(StallGuard.Decide(Call("Bash", "python -I -c \"import sys; sys.stdout.reconfigure(encoding='utf-8'); print(t)\" a.pdf", null, 2),
                                       h, NoDiagnosis, T0.AddMinutes(2)).Refuse);
    }

    [Fact]
    public void TheEmptyClassIsTheIdenticalQuery()
    {
        var h = new List<StallCall>
        {
            Call("Bash", "grep -rn \"zzz\" docs/", "(Bash completed with no output)", 0),
            Call("Bash", "grep -rn \"zzz\" docs/", "(Bash completed with no output)", 1),
        };
        Assert.True(StallGuard.Decide(Call("Bash", "grep -rn \"zzz\" docs/", null, 2), h, NoDiagnosis, T0.AddMinutes(2)).Refuse);
        Assert.False(StallGuard.Decide(Call("Bash", "grep -rn \"yyy\" docs/", null, 2), h, NoDiagnosis, T0.AddMinutes(2)).Refuse);
        // a mutating command's silence is not an empty result
        Assert.Null(StallGuard.Classify(Call("Bash", "git add a.txt", "(Bash completed with no output)", 0)));
    }

    [Fact]
    public void AnMcpToolsErrorTwiceOnOneHostIsRefusedOnThatHost()
    {
        var h = new List<StallCall>
        {
            Call("mcp__networkops__networkops_run_fix", "{\"host\":\"KOR-302N\",\"fixId\":\"run-command\",\"param\":\"a\"}", "An error occurred invoking 'networkops_run_fix'.", 0, true),
            Call("mcp__networkops__networkops_run_fix", "{\"host\":\"KOR-302N\",\"fixId\":\"run-command\",\"param\":\"b\"}", "An error occurred invoking 'networkops_run_fix'.", 1, true),
        };
        var d = StallGuard.Decide(Call("mcp__networkops__networkops_device", "{\"host\":\"KOR-302N\"}", null, 2), h, NoDiagnosis, T0.AddMinutes(2));
        Assert.True(d.Refuse);
        Assert.Equal("mcp__networkops|kor-302n", d.Target!.Key);
        Assert.False(StallGuard.Decide(Call("mcp__networkops__networkops_device", "{\"host\":\"KOR-210\"}", null, 2), h, NoDiagnosis, T0.AddMinutes(2)).Refuse);
        // the same host by another route (an admin-share copy) is not the failing route
        Assert.False(StallGuard.Decide(Call("PowerShell", "Copy-Item x '\\\\KOR-302N\\C$\\KOR.Drafter\\tasks'", null, 2), h, NoDiagnosis, T0.AddMinutes(2)).Refuse);
        // a host named only in the purpose text is not what the call acts on (c6cb3844:23614 named KOR-210 that way)
        var other = h.Select(x => x with { Text = x.Text.Replace("KOR-302N", "KOR-999").Replace("\"param\"", "\"purpose\":\"so KOR-302N can be given\",\"param\"") }).ToList();
        Assert.False(StallGuard.Decide(Call("mcp__networkops__networkops_device", "{\"host\":\"KOR-302N\"}", null, 2), other, NoDiagnosis, T0.AddMinutes(2)).Refuse);
    }

    [Fact]
    public void ATimeoutIsTheCommandsAndAReportedFieldIsNotATimeout()
    {
        var h = new List<StallCall>
        {
            Call("Bash", "netops run --script a.ps1 --hosts KOR-BK01", "=== KOR-BK01 [Failed] -- Timeout: no result after 90 s\nOperation timed out", 0),
            Call("Bash", "netops run --script a.ps1 --hosts KOR-BK01", "=== KOR-BK01 [Failed] -- Timeout: no result after 60 s\nOperation timed out", 1),
        };
        Assert.True(StallGuard.Decide(Call("Bash", "netops run --script a.ps1 --hosts KOR-BK01", null, 2), h, NoDiagnosis, T0.AddMinutes(2)).Refuse);
        // the script with the hanging step removed is a fix, not a retry (570463ed:8404)
        Assert.False(StallGuard.Decide(Call("Bash", "netops run --script b.ps1 --hosts KOR-BK01", null, 2), h, NoDiagnosis, T0.AddMinutes(2)).Refuse);
        // a search's own summary field (2b3d2fa7:361)
        Assert.Null(StallGuard.Classify(Call("Bash", "netops run --script s.ps1 --hosts KOR-FS01", "\"directories read: 64928; timed out: True; hits: 1\",", 0)));
    }

    [Fact]
    public void ASubagentsCallsAreReadFromItsOwnTranscript()
    {
        var dir = Path.Combine(Path.GetTempPath(), "stall-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(dir, "s1", "subagents"));
        try
        {
            var main = Path.Combine(dir, "s1.jsonl");
            var sub = Path.Combine(dir, "s1", "subagents", "agent-a1.jsonl");
            File.WriteAllText(main, "");
            File.WriteAllText(sub, "");
            Assert.Equal(main, StallTranscript.PathFor(main, "s1", null));
            Assert.Equal(sub, StallTranscript.PathFor(main, "s1", "a1"));
            Assert.Null(StallTranscript.PathFor(main, "s1", "a2"));
        }
        finally { Directory.Delete(dir, true); }
    }

    // ---- the hook, against the live KorStandards inside rolled-back transactions ------------------------------------------
    private static string Line(object o) => JsonSerializer.Serialize(o);

    private static string Use(string id, DateTimeOffset at, string command) => Line(new
    {
        type = "assistant", timestamp = at.ToString("O"), isSidechain = false,
        message = new { role = "assistant", content = new object[] { new { type = "tool_use", id, name = "PowerShell", input = new { command } } } },
    });

    private static string Result(string id, DateTimeOffset at, string text, bool error) => Line(new
    {
        type = "user", timestamp = at.ToString("O"), isSidechain = false,
        message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = id, content = text, is_error = error } } },
    });

    [Fact]
    public void LiveTheHookDeniesLogsAndAllowsAfterAFinding()
    {
        var box = "zzstall" + Guid.NewGuid().ToString("N")[..8];
        var now = DateTimeOffset.UtcNow;
        var refusal = $"{box} [x] ERROR Response status code does not indicate success: Forbidden (Forbidden).";
        var file = Path.Combine(Path.GetTempPath(), $"stall-{box}.jsonl");
        File.WriteAllLines(file, new[]
        {
            Use("t1", now.AddMinutes(-6), $"& pwsh -File \"C:/t/g.ps1\" -BoxList \"{box}\""), Result("t1", now.AddMinutes(-6), refusal, false),
            Use("t2", now.AddMinutes(-3), $"& pwsh -File \"C:/t/g.ps1\" -BoxList \"{box}\""), Result("t2", now.AddMinutes(-3), "Exit code 5\n" + refusal, true),
        });
        var input = Line(new
        {
            session_id = "zz-test-stall", transcript_path = file, cwd = Path.GetTempPath(), hook_event_name = "PreToolUse",
            tool_name = "PowerShell", tool_use_id = "t3", tool_input = new { command = $"$rc=$ns.CreateRecipient('{box}@korstructural.com')" },
        });
        var log = Path.Combine(Path.GetTempPath(), $"stall-{box}.log");
        try
        {
            using var db = BrainDb.OpenRolledBack();
            using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
            var output = new StringWriter();
            Assert.Equal(0, Program.Run(new[] { "stall", "--hook" }, () => input, output, new StringWriter(), log, db, board));
            using (var deny = JsonDocument.Parse(output.ToString()))
            {
                var h = deny.RootElement.GetProperty("hookSpecificOutput");
                Assert.Equal("deny", h.GetProperty("permissionDecision").GetString());
                Assert.Contains(box, h.GetProperty("permissionDecisionReason").GetString());
            }
            using (var c = board.Command("SELECT COUNT(*) FROM oversight.GuardRefusal WHERE Guard = N'kor-stall' AND [Session] = N'zz-test-stall' AND [Rule] LIKE @r"))
            {
                c.Parameters.AddWithValue("@r", $"G1 refused {box}%");
                Assert.Equal(1, Convert.ToInt32(c.ExecuteScalar()));
            }
            // a decision naming it does not clear it; a finding does
            RecordStore.Insert(db, new NewRecord("Operations", $"zz-stall-decision-{box}", "decision", $"use OWA for {box}", "x", "zz-test-stall",
                                                 SourceKind: "query", SourceRef: "SELECT 1"));
            output = new StringWriter();
            Program.Run(new[] { "stall", "--hook" }, () => input, output, new StringWriter(), log, db, board);
            Assert.Contains("\"deny\"", output.ToString());
            RecordStore.Insert(db, new NewRecord("Operations", $"zz-stall-finding-{box}", "finding", $"Graph refuses {box} until the grant propagates",
                                                 "Forbidden twice: the FullAccess grant was 10 minutes old.", "zz-test-stall", SourceKind: "query", SourceRef: "SELECT 1"));
            output = new StringWriter();
            Program.Run(new[] { "stall" }, () => input, output, new StringWriter(), log, db, board);
            Assert.StartsWith("allow:", output.ToString());
            Assert.Contains("brain.Memory #", output.ToString());
        }
        finally { File.Delete(file); if (File.Exists(log)) File.Delete(log); }
    }
}
