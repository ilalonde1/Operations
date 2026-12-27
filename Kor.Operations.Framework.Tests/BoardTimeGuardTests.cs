using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// <see cref="BoardTimeGuard"/>, the port of Framework tools/board_time_guard.py whole (IAN'S PLAN step 6, row 9657). Four parts:
/// (1) THE GRAMMAR, the Python header's table as data (board_time_guard_test.py GRAMMAR, G01-G78): times(), the audit's reading
/// (bare=false), the hook's verdict, and commit mode's reading of the same text; (2) the Python's own test cases, section by
/// section (1-15, message mode 13, commit mode C01-C76, W7 and its 3b cases, row 9673's cases) with the Python's expectation;
/// (3) every judged board_time refusal since 21 Nov whose call was found in its transcript (Fixtures/board-time/judged.jsonl,
/// written by kor board-time emit: 52 of 59 - the 4 W7 rows are part 2's 3b cases, 3 rows' .sql files changed since): each RIGHT
/// one refuses; each WRONG one is listed with the C# verdict, which equals the Python's replay (14 released, 4 kept); (4) the
/// audit's reading of closed rows.
/// The fixture's SendMessage rows carry "given": the ids of the message that the real transcripts held (main and the sending
/// subagent's own, cut at the refusal) - written into a one-line transcript here, so the id check is decided as it was.
/// DOES NOT COVER: the hook path, its logging and the origin incidents end to end (BoardTimeHookTests); the live audit's N of M
/// (the DONE report, by hand); the Python's logging differential (guard_log mocks: the C# logs through Stall.StallStore).
/// </summary>
public sealed class BoardTimeGuardTests
{
    private const string U = "UPDATE oversight.Commitment SET Evidence=N'{0}' WHERE Id=9";

    private static DateTime At(int hh, int mm, int ss = 0, int day = 9, int month = 11, int year = 2026) => new(year, month, day, hh, mm, ss);

    private static DateTime D(int h, int mi, int s = 0, int d = 9, int mo = 11, int y = 2026) => new(y, mo, d, h, mi, s);

    /// <summary>The naive LOCAL datetime of a wall time written in zone off (how a zoned token must come back).</summary>
    private static DateTime Z(int y, int mo, int d, int h, int mi, int s = 0, string off = "+00:00")
    {
        var o = TimeSpan.FromHours(int.Parse(off[1..3])) + TimeSpan.FromMinutes(int.Parse(off[^2..]));
        var local = new DateTimeOffset(y, mo, d, h, mi, s, off[0] == '+' ? o : -o).ToLocalTime().DateTime;
        return DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
    }

    /// <summary>local_dt written in UTC with the format (so a zoned row is ahead/behind by a known amount on any machine).</summary>
    private static string UtcIso(DateTime local, string fmt) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local).ToString(fmt, System.Globalization.CultureInfo.InvariantCulture);

    private static JsonElement Input(object o) => JsonDocument.Parse(JsonSerializer.Serialize(o)).RootElement.Clone();

    internal static BoardTimeGuard.Refusal? Hook(string command, DateTime now, string tool = "Bash", string? cwd = null, BoardTimeGuard.BoardReader? board = null,
                                                 Func<string, string?, List<string>>? oq = null) =>
        BoardTimeGuard.Decide(tool, Input(new { command }), new BoardTimeGuard.Context(now, cwd, Board: board ?? BoardTimeGuard.NoBoard, Oq: oq));

    private static bool Denied(BoardTimeGuard.Refusal? r) => r is not null;

    private static BoardTimeGuard.Refusal? Msg(string text, DateTime now, string? transcript = null, string? agent = null) =>
        BoardTimeGuard.Decide("SendMessage", Input(new { to = "operations-ee", message = text }), new BoardTimeGuard.Context(now, TranscriptPath: transcript, AgentId: agent));

    private static BoardTimeGuard.Refusal? Tool(string tool, object input, DateTime now) =>
        BoardTimeGuard.Decide(tool, Input(input), new BoardTimeGuard.Context(now, Board: BoardTimeGuard.NoBoard));

    private static string Sql(string s) => s.Replace("'", "''");

    // ---- (1) THE GRAMMAR, one row per form -------------------------------------------------------------------------------

    public sealed record G(string Id, string Form, string Text, DateTime Now, (string Tok, DateTime At)[] Want, string? Verdict, (string Tok, DateTime At)[]? WantAudit);

    private static readonly DateTime N = At(13, 30);
    private static readonly string U20 = UtcIso(D(13, 50), "yyyy-MM-dd'T'HH:mm:ss'Z'");        // 20 min after N, in UTC
    private static readonly string P20 = UtcIso(D(13, 10), "yyyy-MM-dd'T'HH:mm:ss'+00:00'");   // 20 min before N
    private static readonly (string, DateTime)[] None = Array.Empty<(string, DateTime)>();

    private static (string, DateTime)[] W(params (string, DateTime)[] w) => w;

    public static readonly G[] Grammar =
    {
        // -- CLOCK
        new("G01", "bare H:MM", "ran 13:34", N, W(("13:34", D(13, 34))), "deny", None),
        new("G02", "bare H:MM, one-digit hour", "ran 9:05", N, W(("9:05", D(9, 5))), "allow", None),
        new("G03", "bare with :SS (seconds kept)", "ran 13:34:22", D(13, 40), W(("13:34:22", D(13, 34, 22))), "allow", None),
        new("G04", "window Mx = earliest minute", "closed 13:5x", At(13, 33), W(("13:5x", D(13, 50))), "deny", None),
        new("G05", "window xx = minute 00", "closed 13:xx", At(12, 10), W(("13:xx", D(13, 0))), "deny", None),
        // -- DATED
        new("G06", "D Mon HH:MM", "closed 9 Nov 13:34", N, W(("9 Nov 13:34", D(13, 34))), "deny", null),
        new("G07", "D Mon, HH:MM", "closed 9 Nov, 13:34", N, W(("9 Nov, 13:34", D(13, 34))), "deny", null),
        new("G08", "D Mon YYYY HH:MM", "ran 8 Nov 2026 21:40", At(9, 0), W(("8 Nov 2026 21:40", D(21, 40, d: 8))), "allow", null),
        new("G09", "D Mon at HH:MM", "ran 8 Nov at 21:40", At(9, 0), W(("8 Nov at 21:40", D(21, 40, d: 8))), "allow", null),
        new("G10", "D Month YYYY at HH:MM", "ran 8 November 2026 at 21:40", At(9, 0), W(("8 November 2026 at 21:40", D(21, 40, d: 8))), "allow", null),
        new("G11", "Mon D HH:MM", "closed Nov 9 13:34", N, W(("Nov 9 13:34", D(13, 34))), "deny", null),
        new("G12", "Mon D, YYYY HH:MM", "ran Nov 8, 2026 21:40", At(9, 0), W(("Nov 8, 2026 21:40", D(21, 40, d: 8))), "allow", null),
        new("G13", "no year: last year when > 300 days ahead", "done 30 Dec 10:00", D(9, 0, d: 2, mo: 1, y: 2027),
            W(("30 Dec 10:00", D(10, 0, d: 30, mo: 12, y: 2026))), "allow", null),
        new("G14", "a written year is used as is", "done 9 Nov 2025 13:34", N, W(("9 Nov 2025 13:34", D(13, 34, y: 2025))), "allow", null),
        new("G15", "the audit's own output form (0-padded day)", "closed 09 Nov 2026 13:5x", At(13, 33), W(("09 Nov 2026 13:5x", D(13, 50))), "deny", null),
        // -- ISO with T
        new("G16", "ISO T, no zone = local", "closed 2026-11-09T13:34", N, W(("2026-11-09T13:34", D(13, 34))), "deny", null),
        new("G17", "ISO T :SS Z", "closed " + U20, N, W((U20, D(13, 50))), "deny", null),
        new("G18", "ISO T :SS +HH:MM", "closed " + P20, N, W((P20, D(13, 10))), "allow", null),
        new("G19", "ISO T -HH:MM", "closed 2026-11-09T05:34-08:00", N, W(("2026-11-09T05:34-08:00", Z(2026, 11, 9, 5, 34, off: "-08:00"))), null, null),
        new("G20", "ISO T +HHMM", "closed 2026-11-09T21:34:00+0000", N, W(("2026-11-09T21:34:00+0000", Z(2026, 11, 9, 21, 34))), null, null),
        new("G21", "ISO T -HHMM", "closed 2026-11-09T05:34:00-0800", N, W(("2026-11-09T05:34:00-0800", Z(2026, 11, 9, 5, 34, off: "-08:00"))), null, null),
        new("G22", "ISO T: a sign after T is ALWAYS a zone", "ran 2026-11-09T09:00-10:30", N, W(("2026-11-09T09:00-10:30", Z(2026, 11, 9, 9, 0, off: "-10:30"))), null, null),
        // -- ISO with a SPACE
        new("G23", "ISO space, no zone = local", "closed 2026-11-09 13:34", N, W(("2026-11-09 13:34", D(13, 34))), "deny", null),
        new("G24", "ISO space Z", "closed 2026-11-09 21:34Z", N, W(("2026-11-09 21:34Z", Z(2026, 11, 9, 21, 34))), null, null),
        new("G25", "ISO space +HH:MM, no seconds = zone", "closed 2026-11-09 21:34+00:00", N, W(("2026-11-09 21:34+00:00", Z(2026, 11, 9, 21, 34))), null, null),
        new("G26", "ISO space :SS +HH:MM", "closed 2026-11-09 21:34:00+00:00", N, W(("2026-11-09 21:34:00+00:00", Z(2026, 11, 9, 21, 34))), null, null),
        new("G27", "ISO space :SS -HH:MM = zone", "closed 2026-11-09 05:34:00-08:00", N, W(("2026-11-09 05:34:00-08:00", Z(2026, 11, 9, 5, 34, off: "-08:00"))), null, null),
        new("G28", "ISO space HH:MM-HH:MM, no seconds = RANGE", "ran 2026-11-09 09:00-10:30", At(10, 45), W(("2026-11-09 09:00", D(9, 0)), ("10:30", D(10, 30))), "allow", null),
        new("G29", "ISO space range: the end is judged", "ran 2026-11-09 09:00-11:30", At(10, 45), W(("2026-11-09 09:00", D(9, 0)), ("11:30", D(11, 30))), "deny", null),
        new("G30", "ISO space range on an EARLIER day", "ran 2026-11-08 22:00-23:30", At(10, 45), W(("2026-11-08 22:00", D(22, 0, d: 8)), ("23:30", D(23, 30, d: 8))), "allow", null),
        // -- RANGES
        new("G31", "range '-' after a dated time", "ran 8 Nov 13:00-14:00", At(9, 0), W(("8 Nov 13:00", D(13, 0, d: 8)), ("14:00", D(14, 0, d: 8))), "allow", null),
        new("G32", "range '-' with spaces; the end judged", "ran 9 Nov 13:00 - 14:00", N, W(("9 Nov 13:00", D(13, 0)), ("14:00", D(14, 0))), "deny", null),
        new("G33", "range en dash", "ran 8 Nov 13:00–14:00", At(9, 0), W(("8 Nov 13:00", D(13, 0, d: 8)), ("14:00", D(14, 0, d: 8))), "allow", null),
        new("G34", "range em dash", "ran 8 Nov 13:00—14:00", At(9, 0), W(("8 Nov 13:00", D(13, 0, d: 8)), ("14:00", D(14, 0, d: 8))), "allow", null),
        new("G35", "range ' to '", "ran 8 Nov 13:00 to 14:00", At(9, 0), W(("8 Nov 13:00", D(13, 0, d: 8)), ("14:00", D(14, 0, d: 8))), "allow", null),
        new("G36", "range '/' (ISO interval) after T", "ran 2026-11-09T09:00/10:30", At(10, 45), W(("2026-11-09T09:00", D(9, 0)), ("10:30", D(10, 30))), "allow", null),
        new("G37", "range end in the start's zone", "ran 2026-11-09T20:00:00Z/21:30", N, W(("2026-11-09T20:00:00Z", Z(2026, 11, 9, 20, 0)), ("21:30", Z(2026, 11, 9, 21, 30))), null, null),
        new("G38", "range end earlier than start = NEXT day", "ran 8 Nov 22:00-01:30", At(2, 0), W(("8 Nov 22:00", D(22, 0, d: 8)), ("01:30", D(1, 30, d: 9))), "allow", null),
        new("G39", "next-day end, judged", "ran 8 Nov 22:00-01:30", At(1, 0), W(("8 Nov 22:00", D(22, 0, d: 8)), ("01:30", D(1, 30, d: 9))), "deny", null),
        new("G40", "range after a bare time: both today; audit skips both", "ran 09:00-10:30", At(10, 45), W(("09:00", D(9, 0)), ("10:30", D(10, 30))), "allow", None),
        new("G41", "range end window", "ran 9 Nov 13:00-13:5x", At(13, 33), W(("9 Nov 13:00", D(13, 0)), ("13:5x", D(13, 50))), "deny", null),
        new("G47", "SQL datetimeoffset ':SS -HH:MM' = zone (live row 137)", "CUTOFF = 2026-11-02 19:36:37 -07:00 x", N,
            W(("2026-11-02 19:36:37 -07:00", Z(2026, 11, 2, 19, 36, 37, off: "-07:00"))), null, null),
        new("G48", "lopsided mark ' -HH:MM': start only", "ran 9 Nov 13:00 -14:00", N, W(("9 Nov 13:00", D(13, 0))), "allow", null),
        // -- NOT READ / 12-hour
        new("G42", "12-hour 'h:mm pm' bare", "ran 1:34 pm", At(0, 30), W(("1:34 pm", D(13, 34))), "deny", None),
        new("G43", "12-hour range, suffix on the end only: both a.m.", "ran 1:00-2:30 a.m.", At(0, 30), W(("1:00", D(1, 0)), ("2:30 a.m.", D(2, 30))), "deny", None),
        new("G44", "numeric date: the time is read BARE", "ran 09/11 13:34", N, W(("13:34", D(13, 34))), "deny", None),
        new("G45", "written-out time: not read", "done at about half past one", N, None, "allow", None),
        new("G46", "file:line is not a time", "E2kShellBuilder.cs:23-24 read", At(0, 30), None, "allow", None),
        new("G49", "signed clock '+HH:MM' alone: not read", "offset x +23:00 y", N, None, "allow", None),
        new("G50", "a ':' after '.': not read", "build v1.2:30 ok", At(0, 30), None, "allow", None),
        new("G51", "month word 'Sept.'", "ran 9 Sept. 13:34", N, W(("9 Sept. 13:34", D(13, 34, d: 9, mo: 9))), "allow", null),
        new("G52", "12-hour 'h:mmpm' (no space)", "ran 1:34pm", N, W(("1:34pm", D(13, 34))), "deny", None),
        new("G53", "12-hour 'h:mm p.m.'", "ran 1:34 p.m. ok", D(13, 40), W(("1:34 p.m.", D(13, 34))), "allow", None),
        new("G54", "12-hour 'hh:mm PM'", "closed 11:50 PM", N, W(("11:50 PM", D(23, 50))), "deny", None),
        new("G55", "12:05 am = 00:05", "ran 12:05 am", N, W(("12:05 am", D(0, 5))), "allow", None),
        new("G56", "12:30 pm = 12:30", "ran 12:30 pm", N, W(("12:30 pm", D(12, 30))), "allow", None),
        new("G57", "dated 12-hour", "ran 8 Nov 11:50 pm", At(9, 0), W(("8 Nov 11:50 pm", D(23, 50, d: 8))), "allow", null),
        new("G58", "dated Mon D 12-hour", "closed Nov 9 at 1:34 pm", N, W(("Nov 9 at 1:34 pm", D(13, 34))), "deny", null),
        new("G59", "range 'a-b am': both am", "ran 10:00-11:30 am", At(11, 0), W(("10:00", D(10, 0)), ("11:30 am", D(11, 30))), "deny", None),
        new("G60", "range 'a am - b': the end takes the start's", "ran 9 Nov 10:00 am - 11:30", At(11, 45), W(("9 Nov 10:00 am", D(10, 0)), ("11:30", D(11, 30))), "allow", null),
        new("G61", "range 'a-b pm', start would pass the end: start is am", "ran 9 Nov 11:00-1:30 pm", At(13, 45), W(("9 Nov 11:00", D(11, 0)), ("1:30 pm", D(13, 30))), "allow", null),
        new("G62", "hour above 12 with pm: not a time", "ran 13:34 pm", At(0, 30), None, "allow", None),
        new("G63", "hour 0 with am: not a time", "ran 0:30 am", N, None, "allow", None),
        // -- SQL datetimeoffset and fractional seconds
        new("G64", "SQL datetimeoffset with fraction", "at 2026-11-02 19:36:37.1234567 -07:00 x", N,
            W(("2026-11-02 19:36:37.1234567 -07:00", Z(2026, 11, 2, 19, 36, 37, off: "-07:00").AddTicks(1234560))), null, null),
        new("G65", "SQL datetimeoffset ' +HH:MM'", "at 2026-11-09 21:34:00 +00:00 x", N, W(("2026-11-09 21:34:00 +00:00", Z(2026, 11, 9, 21, 34))), null, null),
        new("G66", "ISO T fraction + Z", "at 2026-11-09T21:34:00.123Z x", N, W(("2026-11-09T21:34:00.123Z", Z(2026, 11, 9, 21, 34).AddTicks(1230000))), null, null),
        new("G67", "ISO space fraction, no zone", "at 2026-11-09 13:34:00.5 x", N, W(("2026-11-09 13:34:00.5", D(13, 34).AddTicks(5000000))), "deny", null),
        new("G68", "space then a sign with NO seconds: not a zone", "ran 2026-11-09 09:00 -10:30", At(9, 30), W(("2026-11-09 09:00", D(9, 0))), "allow", null),
        // -- ROUND 2: a trailing colon
        new("G69", "dated clock followed by colon and space", "Handover 9 Nov 13:34: probe", N, W(("9 Nov 13:34", D(13, 34))), "deny", null),
        new("G70", "dated clock followed by colon at end", "Handover 9 Nov 13:34:", N, W(("9 Nov 13:34", D(13, 34))), "deny", null),
        new("G71", "bare clock followed by colon and space", "ran 13:34: done", N, W(("13:34", D(13, 34))), "deny", None),
        new("G72", "bare clock followed by colon at end", "ran 13:34:", N, W(("13:34", D(13, 34))), "deny", None),
        new("G73", "colon before newline is punctuation", "Handover 9 Nov 13:34:\nprobe", N, W(("9 Nov 13:34", D(13, 34))), "deny", null),
        new("G74", "seconds before punctuation are kept", "ran 9 Nov 13:34:22: done", N, W(("9 Nov 13:34:22", D(13, 34, 22))), "deny", null),
        new("G75", "one-digit seconds are not punctuation", "ran 13:34:2 done", N, None, "allow", None),
        new("G76", "colon before adjacent text is not punctuation", "ran 13:34:probe", N, None, "allow", None),
        new("G77", "range end followed by colon", "ran 9 Nov 13:00-13:34: done", N, W(("9 Nov 13:00", D(13, 0)), ("13:34", D(13, 34))), "deny", null),
        new("G78", "ISO clock followed by colon and tab", "ran 2026-11-09T13:34:\tdone", N, W(("2026-11-09T13:34", D(13, 34))), "deny", null),
    };

    public static TheoryData<string> GrammarIds()
    {
        var t = new TheoryData<string>();
        foreach (var g in Grammar) t.Add(g.Id);
        return t;
    }

    private static string Show(IEnumerable<(string, DateTime)> x) => string.Join("; ", x.Select(p => $"{p.Item1}={p.Item2:yyyy-MM-dd HH:mm:ss.fffffff}"));

    [Theory, MemberData(nameof(GrammarIds))]
    public void GrammarRow(string id)
    {
        var g = Grammar.Single(x => x.Id == id);
        var got = BoardTimeGuard.Times(g.Text, g.Now).Select(f => (f.Token, f.At)).ToList();
        Assert.True(got.SequenceEqual(g.Want), $"{id} times(): got {Show(got)} want {Show(g.Want)}");
        var wantA = g.WantAudit ?? g.Want;
        var gotA = BoardTimeGuard.Times(g.Text, g.Now, bare: false).Select(f => (f.Token, f.At)).ToList();
        Assert.True(gotA.SequenceEqual(wantA), $"{id} audit: got {Show(gotA)} want {Show(wantA)}");
        var verdict = g.Verdict ?? (g.Want.Length > 0 && g.Want.Max(w => w.At) - N > BoardTimeGuard.Grace ? "deny" : "allow");
        var r = Hook(string.Format(U, Sql(g.Text)), g.Now);
        Assert.True(verdict == "deny" ? r is not null : r is null, $"{id} hook {verdict}: {r?.Reason}");
        // commit mode on the same text: deny exactly when later_than(commit=True) has something
        var c = Hook("git commit -F - <<'GRAMMAR'\n" + g.Text + "\nGRAMMAR", g.Now);
        Assert.Equal(BoardTimeGuard.LaterThan(g.Text, g.Now, commit: true).Count > 0, c is not null);
    }

    [Fact]
    public void TheGrammarHasItsSeventyEightRows()
    {
        Assert.Equal(78, Grammar.Length);
        Assert.Equal(78, Grammar.Select(g => g.Id).Distinct().Count());
    }

    // ---- (2) the Python's own cases --------------------------------------------------------------------------------------

    // 1. THE REAL FAULT: row 1965 closed at 13:33 with evidence stamped 13:5x
    private const string Real = """cd "C:/VIsual Studio Projects/Operations" && python -I tools/SqlQuery/oq.py -q "USE KorStandards; UPDATE oversight.Commitment SET State=N'done', ClosedAtUtc=SYSDATETIMEOFFSET(), UpdatedAtUtc=SYSDATETIMEOFFSET(), Evidence=N'9 Nov 13:5x step-1 report in chat. PDFs local, sha256 equal (a2103a1f...). E2kShellBuilder.cs:156-158 KOR-DEFAULT-CONCRETE; FirmDefaults.cs:17-24 C30.' WHERE Id=1965 AND What LIKE N'[[]01819-01 step 1]%'; SELECT @@ROWCOUNT n;" """;

    [Fact]
    public void S01_TheRealFaultAndItsFix()
    {
        var r = Hook(Real, At(13, 33, 22));
        Assert.NotNull(r);
        Assert.Contains("13:5x", r!.Reason);
        Assert.Contains("date", r.Reason);
        Assert.Null(Hook(Real.Replace("9 Nov 13:5x step-1 report in chat.", "Step-1 report written in chat, closed $NOW (date)."), At(13, 34, 22)));
        var exp = Real.Replace("9 Nov 13:5x", "closed 9 Nov 13:34 (date)");
        Assert.Null(Hook(exp, At(13, 34, 22)));
        Assert.NotNull(Hook(exp, At(13, 32, 0)));
        Assert.Null(Hook(exp, At(13, 33, 30)));   // within the minute's grace
    }

    [Fact]
    public void S03_S04_WindowsAndBareTimes()
    {
        const string w = "UPDATE oversight.Commitment SET Evidence=N'Ian, 9 Nov 13:4x, said yes' WHERE Id=1";
        Assert.Null(Hook(w, At(13, 45)));
        Assert.NotNull(Hook(w, At(13, 33)));
        Assert.NotNull(Hook(w.Replace("13:4x", "13:xx"), At(12, 10)));
        const string b = "UPDATE oversight.Commitment SET State=N'done', Evidence=N'run ended 21:40, 8 of 8 gates' WHERE Id=2";
        Assert.NotNull(Hook(b, At(9, 0)));
        Assert.Null(Hook(b.Replace("21:40", "8 Nov 21:40"), At(9, 0)));
        Assert.Null(Hook(b.Replace("21:40", "08:15"), At(9, 0)));
    }

    [Theory]
    [InlineData("2026-11-09 13:50")]
    [InlineData("2026-11-09T13:50")]
    [InlineData("Nov 9 13:50")]
    [InlineData("9 Nov, 13:50")]
    [InlineData("9 November 13:50")]
    [InlineData("13:50:05")]
    public void S05_DateForms(string form)
    {
        var e = $"UPDATE oversight.Commitment SET Evidence=N'closed {form}' WHERE Id=3";
        Assert.NotNull(Hook(e, At(13, 30)));
        Assert.Null(Hook(e, At(13, 55)));
    }

    [Fact]
    public void S06_S07_YearBoundaryOnlyEvidenceAndNotTimes()
    {
        Assert.Null(Hook("UPDATE oversight.Commitment SET Evidence=N'done 30 Dec 10:00' WHERE Id=4", At(9, 0, day: 2, month: 1, year: 2027)));
        const string other = "UPDATE oversight.Commitment SET DueLocal=N'9 Nov 18:00', What = What + N' due 18:00' , Evidence=N'claimed 9 Nov 13:00' WHERE Id=5";
        Assert.Null(Hook(other, At(13, 30)));
        Assert.NotNull(Hook(other.Replace("13:00", "14:00"), At(13, 30)));
        Assert.Null(Hook("UPDATE oversight.Commitment SET Evidence=N'E2kShellBuilder.cs:23-24 read' WHERE Id=6", At(0, 30)));
        Assert.NotNull(Hook("UPDATE oversight.Commitment SET Evidence=N'at 1:50 scale' WHERE Id=6", At(0, 30)));   // STATED LIMIT
        Assert.NotNull(Hook("UPDATE oversight.Commitment SET Evidence=N'a; b WHERE c, closed 9 Nov 14:00' WHERE Id=6", At(13, 0)));
    }

    [Fact]
    public void S07b_TimesAnnouncedAsAhead()
    {
        var a61 = "UPDATE oversight.Commitment SET Evidence=N'Veeam: 6 of 6 BK01 jobs enabled, read 22:38; next runs Kor-VMs-New 28 Oct 20:00, Kor-FS01 21:00; SureBackup stays open' WHERE Id=61";
        Assert.NotNull(Hook(a61, At(1, 58, day: 28, month: 10)));
        a61 = a61.Replace("read 22:38", "read 27 Oct 22:38");
        Assert.Null(Hook(a61, At(1, 58, day: 28, month: 10)));
        Assert.NotNull(Hook(a61.Replace("next runs", "ran"), At(1, 58, day: 28, month: 10)));
        const string a1892 = "UPDATE oversight.Commitment SET Evidence=N'87 percent, resets 9 Nov 12:00. kor spend read back' WHERE Id=1892";
        Assert.Null(Hook(a1892, At(0, 37, day: 6)));
        Assert.NotNull(Hook(a1892.Replace("resets", "stored"), At(0, 37, day: 6)));
        Assert.NotNull(Hook("UPDATE oversight.Commitment SET Evidence=N'next: v4\nCLOSED 9 Nov 13:5x' WHERE Id=7", At(13, 33)));
    }

    public static TheoryData<int, string, DateTime> AuditInstances => new()
    {
        { 34, "CLOSED 28 Oct 11:xx by operations-e6 (read-only)", At(10, 35, day: 28, month: 10) },
        { 113, "| CLOSED 30 Oct 18:5x on measurement, no fix", At(18, 44, day: 30, month: 10) },
        { 136, "|| LIVE 2 Nov 19:3x on Ian's yes: 163 applied as sa", At(19, 16, day: 2) },
        { 1158, "RETURNED by the F10 helper at 2026-11-02 20:4x BCDT", At(20, 37, day: 2) },
        { 1393, "3 Nov 20:4x DONE (lead read at the source)", At(20, 36, day: 3) },
    };

    [Theory, MemberData(nameof(AuditInstances))]
    public void S07c_TheFirstAuditsFiveRealInstancesAreDenied(int id, string ev, DateTime close) =>
        Assert.NotNull(Hook($"UPDATE oversight.Commitment SET Evidence=N'{Sql(ev)}' WHERE Id={id}", close));

    private const string Ev1966 = "Built and committed 9 Nov 14:02 (date): Framework c45ec7b, tools/board_time_guard.py + board_time_guard_test.py " +
        "(own files only). Tests 59 of 59; the allow-all stand-in fails 30 of 59. RED on row 1965's 13:33 write (9 Nov " +
        "13:5x); GREEN on the 13:34 close written from date. --hook driven through stdin at 14:02: 9 Nov 23:5x denied, " +
        "the date-read time allowed. Live --audit: 5 of 202 closed rows carry a dated time after their close (rows 34, " +
        "113, 136, 1158, 1393), all the same class as mistake #142; 2 more (61, 1892) were true future times, now " +
        "passed by the ahead words. NOT installed: the hook wiring is the next row, blocked on 31218 v3's hand-off (D12).";

    [Fact]
    public void S07d_QuotedExamples()
    {
        var sql1966 = "UPDATE oversight.Commitment SET Evidence=N'" + Sql(Ev1966) + "' WHERE Id=1966";
        Assert.Null(Hook(sql1966, At(14, 2, 37)));
        Assert.Empty(BoardTimeGuard.AuditRows(new[] { new BoardTimeGuard.ClosedRow(1966, Ev1966, At(14, 2, 37)) }).Bad);
        Assert.NotNull(Hook(sql1966.Replace("9 Nov 23:5x denied", "closed 9 Nov 23:5x"), At(14, 2, 37)));
        foreach (var q in new[] { "\"9 Nov 23:5x\"", "“9 Nov 23:5x”", "`9 Nov 23:5x`", "'9 Nov 23:5x'" })
            Assert.Null(Hook("UPDATE oversight.Commitment SET Evidence=N'the test input " + Sql(q) + " is the case' WHERE Id=8", At(14, 2)));
        Assert.NotNull(Hook("UPDATE oversight.Commitment SET Evidence=N'row 1965''s close 9 Nov 23:5x, it''s done' WHERE Id=8", At(14, 2)));
    }

    [Fact]
    public void S08_Insert()
    {
        const string ins = "INSERT oversight.Commitment(Owner,What,DoneWhen,State,Evidence,RecordedBy) VALUES (N'X', N'due 9 Nov 23:00', N'd', N'done', N'finished 9 Nov 13:10', N'me')";
        Assert.Null(Hook(ins, At(13, 30)));
        Assert.NotNull(Hook(ins.Replace("13:10", "13:59"), At(13, 30)));
        Assert.Null(Hook("INSERT INTO oversight.Commitment (Owner,What) VALUES (N'X', N'Ian, 9 Nov 13:5x: do it')", At(13, 30)));
    }

    [Fact]
    public void S09_S13_KorTaskEvidenceInlineAndFromAFile()
    {
        Assert.NotNull(Hook("""python -I tools/kor_task.py return 12 --evidence "built, tests 14 of 14 at 9 Nov 15:00" """, At(13, 30)));
        Assert.Null(Hook("""python -I tools/kor_task.py return 12 --evidence "built, tests 14 of 14 at 9 Nov 13:00" """, At(13, 30)));
        var d = Directory.CreateTempSubdirectory("bt-ev-").FullName;
        try
        {
            var f = Path.Combine(d, "ev.txt");
            File.WriteAllText(f, "closed 9 Nov 16:20");
            Assert.NotNull(Hook($"""python -I tools/kor_task.py return 12 --evidence-file "{f}" """, At(13, 30)));
            Assert.Null(Hook($"""python -I tools/kor_task.py return 12 --evidence-file "{f}" """, At(16, 30)));
            // 647-5: relative after cd, from the payload cwd, a Git Bash path, and an unreadable file is refused
            var rel = $"""cd "{d}" && python -I tools/kor_task.py return 12 --evidence-file ev.txt""";
            Assert.NotNull(Hook(rel, At(13, 30)));
            Assert.NotNull(Hook("python -I tools/kor_task.py return 12 --evidence-file ev.txt", At(13, 30), cwd: d));
            Assert.Null(Hook(rel, At(16, 30)));
            var gb = "/" + char.ToLowerInvariant(d[0]) + d[2..].Replace('\\', '/');
            var o = Hook($"""cd "{gb}" && python -I tools/kor_task.py return 12 --evidence-file ev.txt""", At(13, 30));
            Assert.True(o is not null && o.Reason.Contains("not happened yet"), o?.Reason);
            var gone = Hook("python -I tools/kor_task.py return 12 --evidence-file missing.txt", At(13, 30), cwd: d);
            Assert.True(gone is not null && gone.Reason.Contains("cannot be read"), gone?.Reason);   // fail CLOSED
        }
        finally { Directory.Delete(d, true); }
    }

    [Fact]
    public void S10_WhatTheGuardLeavesAlone()
    {
        Assert.Null(Hook("echo 'meeting 9 Nov 18:00'", At(13, 30)));
        Assert.Null(Hook("SELECT * FROM oversight.Commitment WHERE Evidence LIKE '%18:00%'", At(13, 30)));
        Assert.Null(Tool("Write", new { file_path = "x.cs", content = Real }, At(13, 33)));
        Assert.NotNull(Hook(Real, At(13, 33), tool: "PowerShell"));
        Assert.Null(Tool("Read", new { file_path = "x 23:59" }, At(1, 0)));
    }

    [Fact]
    public void S11_AuditJudgesDatedTimesAgainstTheClose()
    {
        var close = BoardTimeGuard.LocalOf(new DateTimeOffset(2026, 11, 9, 20, 33, 0, TimeSpan.Zero));
        var (bad, judged) = BoardTimeGuard.AuditRows(new[]
        {
            new BoardTimeGuard.ClosedRow(1965, "9 Nov 13:5x step-1 report in chat", close),
            new BoardTimeGuard.ClosedRow(7, "closed 9 Nov 13:20", close),
            new BoardTimeGuard.ClosedRow(8, "run ended 23:59", close),
            new BoardTimeGuard.ClosedRow(9, "x", null),
        });
        Assert.Equal(3, judged);
        Assert.Equal(close < D(13, 49), bad.Any(b => b.Id == 1965));
        Assert.Equal(close < D(13, 19), bad.Any(b => b.Id == 7));
        Assert.DoesNotContain(bad, b => b.Id == 8);
        Assert.Equal(new[] { 10 }, BoardTimeGuard.AuditRows(new[] { new BoardTimeGuard.ClosedRow(10, "closed 9 Nov 13:5x", At(13, 33)) }).Bad.Select(b => b.Id));
        Assert.Equal(new[] { 11 }, BoardTimeGuard.AuditRows(new[] { new BoardTimeGuard.ClosedRow(11, "closed 9 Nov 2026 13:5x", At(13, 33)) }).Bad.Select(b => b.Id));
    }

    [Fact]
    public void S13_ReviewRows647And648()
    {
        foreach (var form in new[] { "8 Nov 2026 21:40", "8 Nov at 21:40", "8 Nov 2026, 21:40", "Nov 8, 2026 21:40", "8 November 2026 at 21:40" })
            Assert.Null(Hook(string.Format(U, "ran " + form), At(9, 0)));
        foreach (var form in new[] { "9 Nov 2026 13:50", "9 Nov at 13:50", "Nov 9, 2026 13:50" })
            Assert.NotNull(Hook(string.Format(U, "closed " + form), At(13, 30)));
        var zAhead = UtcIso(D(13, 50), "yyyy-MM-dd'T'HH:mm:ss'Z'");
        var zPast = UtcIso(D(13, 10), "yyyy-MM-dd'T'HH:mm:ss'Z'");
        Assert.NotNull(Hook(string.Format(U, "closed " + zAhead), At(13, 30)));
        Assert.Null(Hook(string.Format(U, "closed " + zPast), At(13, 30)));
        Assert.Null(Hook(string.Format(U, "closed " + UtcIso(D(13, 10), "yyyy-MM-dd'T'HH:mm:ss'+00:00'")), At(13, 30)));
        Assert.NotNull(Hook(string.Format(U, "closed " + UtcIso(D(13, 50), "yyyy-MM-dd'T'HH:mm:ss'+00:00'")), At(13, 30)));
        Assert.NotNull(Hook("UPDATE KorStandards.oversight.Commitment SET Evidence=N'closed 9 Nov 13:5x' WHERE Id=1", At(13, 33)));
        Assert.NotNull(Hook("UPDATE c SET c.Evidence=N'closed 9 Nov 13:5x' FROM oversight.Commitment c WHERE c.Id=1", At(13, 33)));
        Assert.Null(Hook("UPDATE c SET c.Evidence=N'closed 9 Nov 13:2x' FROM oversight.Commitment c WHERE c.Id=1", At(13, 33)));
        Assert.NotNull(Hook(string.Format(U, "ran until 9 Nov 13:5x"), At(13, 33)));
        Assert.Null(Hook(string.Format(U, "next run 9 Nov 13:5x"), At(13, 33)));
        Assert.Null(Hook(string.Format(U, "RED on row 1965''s 13:33 write (9 Nov 23:5x)"), At(14, 2)));
        Assert.NotNull(Hook(string.Format(U, "RED on row 1965''s 13:33 close 9 Nov 23:5x"), At(14, 2)));
        Assert.NotNull(Hook(string.Format(U, "closed 9 Nov 23:5x; blocked on Ian"), At(14, 2)));
        Assert.NotNull(Hook(string.Format(U, "done 9 Nov 23:5x, blocked on v3"), At(14, 2)));
        Assert.Null(Hook(string.Format(U, "hook: 9 Nov 23:5x denied"), At(14, 2)));
    }

    [Fact]
    public void S14_S15_ReviewRows661And663()
    {
        Assert.Null(Hook(string.Format(U, "ran 2026-11-09 09:00-10:30"), At(10, 45)));
        Assert.NotNull(Hook(string.Format(U, "ran 2026-11-09 09:00-11:30"), At(10, 45)));
        Assert.NotNull(Hook(string.Format(U, "closed " + UtcIso(D(13, 50), "yyyy-MM-dd HH:mm'Z'")), At(13, 30)));
        Assert.Null(Hook(string.Format(U, "closed " + UtcIso(D(13, 10), "yyyy-MM-dd HH:mm:ss'+00:00'")), At(13, 30)));
        Assert.NotNull(Hook(string.Format(U, "closed " + UtcIso(D(13, 50), "yyyy-MM-dd HH:mm:ss'+00:00'")), At(13, 30)));
        Assert.Null(Hook(string.Format(U, "ran 2026-11-08 22:00-23:30"), At(10, 45)));
        Assert.NotNull(Hook("UPDATE oversight.Commitment SET Evidence = (SELECT TOP 1 x FROM t) + N' closed 9 Nov 13:5x' WHERE Id=1", At(13, 33)));
        Assert.NotNull(Hook("UPDATE c SET c.Evidence=N'closed 9 Nov 13:5x' FROM dbo.X x JOIN oversight.Commitment c ON c.Id=x.Id", At(13, 33)));
    }

    // 13. SENDMESSAGE MODE: mistakes 32, 33, 34 as their own cases
    private static string MessageTranscript()
    {
        var f = Path.Combine(Path.GetTempPath(), $"bt-msg-{Guid.NewGuid():N}.jsonl");
        File.WriteAllLines(f, new[]
        {
            JsonSerializer.Serialize(new { type = "user", message = new { content = "brief: verify commit e597ed9 at fs01" } }),
            JsonSerializer.Serialize(new { type = "user", message = new { content = new object[] { new { type = "tool_result", content = "8acd14bc gate run 185 started\nTue Nov 10 22:42:10 BCDT 2026" } } } }),
            JsonSerializer.Serialize(new { type = "assistant", message = new { content = new object[] { new { type = "text", text = "the run is 58cf01ab" } } } }),
        });
        return f;
    }

    [Fact]
    public void S13_MessageMode()
    {
        var tr = MessageTranscript();
        try
        {
            Assert.Null(Msg("gate start 00:12, 57 sets", At(0, 11, 5, day: 27, month: 10), tr));   // STATED LIMIT: inside the grace
            Assert.NotNull(Msg("step 2 done 02:19", At(2, 12, day: 27, month: 10), tr));
            Assert.NotNull(Msg("gate start 04:12", At(3, 40, day: 27, month: 10), tr));
            Assert.NotNull(Msg("clock read 10:34, gate green", At(10, 32, 54, day: 27, month: 10), tr));
            Assert.NotNull(Msg("step-185 gate's run id is 58cf01ab", At(3, 40, day: 27, month: 10), tr));
            Assert.NotNull(Msg("Wrote the step-185 gate's run id: 58cf...", At(3, 40, day: 27, month: 10), tr));
            Assert.Null(Msg("step-185 gate run 8acd... is green", At(3, 40, day: 27, month: 10), tr));
            Assert.Null(Msg("run 8acd14bc started 22:42; commit e597ed9 verified", At(22, 42, 30, day: 10), tr));
            Assert.Null(Msg("done 21:40; next heartbeat 23:13; Ian's 'by 23:5x' quoted", At(22, 42, day: 10), tr));
            Assert.Null(Msg("start the suite at 12:15; finish before 01:47; stop by 18:10 (about 01:35)", At(10, 20, day: 10), tr));
            Assert.NotNull(Msg("row 1965 done at 23:5x", At(23, 33, day: 9), tr));
            Assert.Null(Msg("deadbeef 1234567 facade", At(22, 42, day: 10), tr));
            Assert.Null(Msg("run 0123abcd", At(22, 42, day: 10), Path.Combine(Path.GetTempPath(), "bt-missing-" + Guid.NewGuid().ToString("N") + ".jsonl")));
            Assert.Null(Msg("06:59", At(2, 40, day: 30), tr));   // C68: a bare time beyond two hours in a message stays exempt
        }
        finally { File.Delete(tr); }
    }

    // 14. COMMIT MODE (row 2044)
    public sealed record C(string Id, string Name, string Tool, string Command, DateTime Now, string? Token, DateTime? After);

    private static readonly DateTime Early = At(22, 35, day: 29);
    private static readonly DateTime Late = At(23, 0, day: 29);
    private static readonly DateTime ProbeNow = At(2, 40, day: 30);
    private static readonly DateTime ProbeLate = At(23, 0, day: 30);
    private static readonly DateTime OldNow = At(16, 52, 47, day: 28);
    private static readonly DateTime OldLate = At(23, 55, day: 28);
    private const string OldItems = "Handover 28 Nov: review 3964's gaps - 22:12 items 6 and 8 out of date on run-owner; what of OWED/OPEN is still open; the rule for older blocks (re-check before acting)";

    public static readonly C[] CommitCases = BuildCommitCases();

    private static C[] BuildCommitCases()
    {
        var c = new List<C>
        {
            new("C01", "lesson 131657", "Bash", "git commit -m \"Handover 22:58 off date; checks complete\"", At(22, 56, 48, day: 29), "22:58", Late),
            new("C02", "lesson 138098", "Bash", "git commit -m 'Handover 12:4x'", At(12, 30, 53, day: 23), "12:4x", At(12, 50, day: 23)),
            new("C03", "stdin heredoc", "Bash", "git commit -F - <<'EOF'\nHandover 29 Nov 22:45\nEOF", Early, "29 Nov 22:45", Late),
            new("C04", "file from cwd", "Bash", "git commit -F msg.txt", Early, "29 Nov 22:45", Late),
            new("C05", "git -C", "Bash", "git -C \"repo with spaces\" commit -m \"Handover 22:45\"", Early, "22:45", Late),
            new("C06", "cat substitution heredoc", "Bash", "git commit -m \"$(cat <<'EOF'\nHandover 22:45\nEOF\n)\"", Early, "22:45", Late),
            new("C07", "combined flags", "Bash", "git commit -am \"Handover 22:45\"", Early, "22:45", Late),
            new("C08", "PowerShell here-string", "PowerShell", "git commit -m @'\nHandover 22:45\n'@", Early, "22:45", Late),
            new("C09", "long message equals", "Bash", "git commit --message=\"Handover 22:45\"", Early, "22:45", Late),
            new("C10", "all message paragraphs", "Bash", "git commit -m \"Summary\" -m \"Handover 22:45\"", Early, "22:45", Late),
            new("C11", "git -c", "Bash", "git -c user.name=Example commit -m \"Handover 22:45\"", Early, "22:45", Late),
            new("C12", "cd file", "Bash", "cd \"repo with spaces\" && git commit --file=nested.txt", Early, "29 Nov 22:45", Late),
            new("C13", "Set-Location file", "PowerShell", "Set-Location -LiteralPath \"repo with spaces\"; git commit -F nested.txt", Early, "29 Nov 22:45", Late),
            new("C14", "git -C file", "Bash", "git -C \"repo with spaces\" commit -F nested.txt", Early, "29 Nov 22:45", Late),
            new("C15", "multiple commands", "Bash", "git status; git commit -m \"Handover 22:45\"", Early, "22:45", Late),
            new("C16", "PowerShell ordinary message", "PowerShell", "git commit -m \"Handover 22:45\"", Early, "22:45", Late),
            new("C17", "date substitution", "Bash", "git commit -m \"Handover $(date +%H:%M)\"", Early, null, null),
            new("C18", "date variable", "Bash", "t=$(date +%H:%M); git commit -m \"Handover $t\"", Early, null, null),
            new("C19", "plan before", "Bash", "git commit -m \"finish before 06:30\"", At(6, 0, day: 29), null, null),
            new("C20", "plan by", "Bash", "git commit -m \"finish by 18:10\"", At(17, 30, day: 29), null, null),
            new("C21", "dated past", "Bash", "git commit -m \"Handover 28 Nov 23:55\"", Early, null, null),
            new("C22", "echo mention", "Bash", "echo \"git commit -m Handover 22:45\"", Early, null, null),
            new("C23", "grep pattern", "Bash", "grep 'git commit -m \"Handover 22:45\"' transcript", Early, null, null),
            new("C24", "PowerShell mention", "PowerShell", "Write-Output 'git commit -m \"Handover 22:45\"'", Early, null, null),
            new("C25", "editor", "Bash", "git commit", Early, null, null),
            new("C26", "amend without message", "Bash", "git commit --amend --no-edit", Early, null, null),
            new("C27", "unreadable file", "Bash", "git commit -F missing.txt", Early, null, null),
            new("C28", "no hex-id judgement", "Bash", "git commit -m \"run 58cf01ab complete\"", Early, null, null),
            new("C29", "literal beside date substitution", "Bash", "git commit -m \"$(date +%H:%M) Handover 22:45\"", Early, "22:45", Late),
            new("C30", "comment mention", "Bash", "# git commit -m \"Handover 22:45\"\necho ok", Early, null, null),
            new("C31", "file created at execution is unreadable", "Bash", "echo \"Handover 22:45\" > missing.txt && git commit -F missing.txt", Early, null, null),
            new("C32", "long file separated", "PowerShell", "git commit --file msg.txt", Early, "29 Nov 22:45", Late),
            new("C33", "amend with new message", "Bash", "git commit --amend -m \"Handover 22:45\"", Early, "22:45", Late),
            new("C34", "bare heredoc delimiter", "Bash", "git commit -F - <<EOF\nHandover 22:45\nEOF", Early, "22:45", Late),
            new("C35", "tab-stripped heredoc", "Bash", "git commit -F - <<-EOF\n\tHandover 22:45\n\tEOF", Early, "22:45", Late),
            new("C36", "PowerShell expandable here-string", "PowerShell", "git commit -m @\"\nHandover 22:45\n\"@", Early, "22:45", Late),
            new("C37", "heredoc content is data", "Bash", "cat <<'EOF'\ngit commit -m \"Handover 22:45\"\nEOF", Early, null, null),
            new("C38", "pathspec after double dash", "Bash", "git commit -- -m \"Handover 22:45\"", Early, null, null),
            new("C39", "typed date format is not output", "Bash", "git commit -m \"Handover $(date +22:45)\"", Early, null, null),
            new("C40", "PowerShell date variable", "PowerShell", "$t=Get-Date -Format HH:mm; git commit -m \"Handover $t\"", Early, null, null),
            new("C41", "attached short message", "Bash", "git commit -m\"Handover 22:45\"", Early, "22:45", Late),
            new("C42", "long message separated", "Bash", "git commit --message \"Handover 22:45\"", Early, "22:45", Late),
            new("C43", "quoted example retained", "Bash", "git commit -m \"example '22:45'\"", Early, null, null),
            new("C44", "minute grace retained", "Bash", "git commit -m \"Handover 22:36\"", Early, null, null),
            new("C45", "commit bare time means today even beyond two hours", "Bash", "git commit -m \"Handover 23:45\"", At(20, 0, day: 29), "23:45", At(23, 50, day: 29)),
            new("C46", "heredoc belongs to commit before chained command", "Bash", "git commit -q -F - <<'EOF' && git status\nHandover 22:45\nEOF", Early, "22:45", Late),
            new("C47", "earlier heredoc is not a truncated command", "Bash", "cat <<'EOF' && git commit -m 'Handover 22:45'\nplain data\nEOF", Early, "22:45", Late),
            new("C48", "PowerShell date substitution in here-string", "PowerShell", "git commit -m @\"\nHandover $(Get-Date 22:45)\n\"@", Early, null, null),
            new("C49", "date substitution in expandable heredoc", "Bash", "git commit -F - <<EOF\nHandover $(date -d 22:45)\nEOF", Early, null, null),
            new("C50", "quoted heredoc does not expand date", "Bash", "git commit -F - <<'EOF'\nHandover $(date 22:45)\nEOF", Early, "22:45", Late),
            new("C51", "heredoc after pathspec", "Bash", "git commit -F - -- docs/HANDOVER.md <<'EOF' && git status\nHandover 22:45\nEOF", Early, "22:45", Late),
            new("C52", "two heredocs in one command list", "Bash", "cat <<'DATA' && git commit -F - <<'MSG'\nnot the message\nDATA\nHandover 22:45\nMSG", Early, "22:45", Late),
            new("C53", "typed text beside PowerShell substitution", "PowerShell", "git commit -m @\"\n$(Get-Date) Handover 22:45\n\"@", Early, "22:45", Late),
            new("C54", "echo cd mention does not change file base", "Bash", "echo \"cd missing\"; git commit -F msg.txt", Early, "29 Nov 22:45", Late),
        };
        var round2 = new (string Id, string Name, string Text, string? Token, DateTime Now, DateTime? After)[]
        {
            ("C55", "bare clock alone", "06:59", "06:59", ProbeNow, ProbeLate),
            ("C56", "ran bare clock", "ran 06:59", "06:59", ProbeNow, ProbeLate),
            ("C57", "at clock done is a report", "at 06:59 done", "06:59", ProbeNow, ProbeLate),
            ("C58", "lesson 131657 bare words", "22:58 off date", "22:58", ProbeNow, ProbeLate),
            ("C59", "dated clock alone", "30 Nov 06:59", "30 Nov 06:59", ProbeNow, ProbeLate),
            ("C60", "handover without colon", "Handover 30 Nov 06:59 probe", "30 Nov 06:59", ProbeNow, ProbeLate),
            ("C61", "live handover subject with colon", "Handover 30 Nov 06:59: probe", "30 Nov 06:59", ProbeNow, ProbeLate),
            ("C62", "plan before", "before 06:30", null, ProbeNow, null),
            ("C63", "plan by", "by 18:10", null, ProbeNow, null),
            ("C64", "plan start suite", "start the suite at 06:59", null, ProbeNow, null),
            ("C65", "plan start suite original example", "start the suite at 12:15", null, ProbeNow, null),
            ("C66", "plan about", "(about 01:35)", null, At(0, 0, day: 30), null),
            ("C67", "real past handover subject", "Handover 29 Nov 23:17: row 1475 shipped", null, ProbeNow, null),
            ("C70", "replay older block item reference", OldItems, null, OldNow, null),
            ("C71", "completed event is not an older label", "ran 22:12 items 6 and 8 out of date; older blocks", "22:12", OldNow, OldLate),
            ("C72", "item numbers alone do not establish an older label", "Handover: 22:12 items 6 and 8 out of date", "22:12", OldNow, OldLate),
            ("C73", "explicitly dated time is still judged", "Handover: 28 Nov 22:12 items 6 and 8 out of date; older blocks", "28 Nov 22:12", OldNow, OldLate),
            ("C74", "old label does not exempt next line's claim", OldItems + "\nran 23:50", "23:50", OldNow, OldLate),
            ("C75", "off date is not an old item reference", "Handover: 22:58 off date; older blocks", "22:58", OldNow, OldLate),
            ("C76", "old label does not exempt same line's claim", OldItems + "; ran 23:50", "23:50", OldNow, OldLate),
        };
        foreach (var r in round2)
            foreach (var tool in new[] { "Bash", "PowerShell" })
                c.Add(new C(r.Id + " " + tool, r.Name, tool, "git commit -m \"" + r.Text + "\"", r.Now, r.Token, r.After));
        c.Add(new C("C69", "same-command date variable before subject colon", "Bash", "t=$(date +%H:%M); git commit -m \"Handover 30 Nov $t: x\"", ProbeNow, null, null));
        return c.ToArray();
    }

    public static TheoryData<string> CommitIds()
    {
        var t = new TheoryData<string>();
        foreach (var c in CommitCases) t.Add(c.Id);
        return t;
    }

    [Theory, MemberData(nameof(CommitIds))]
    public void S14_CommitMode(string id)
    {
        var c = CommitCases.Single(x => x.Id == id);
        var dir = Directory.CreateTempSubdirectory("commit-time-").FullName;
        try
        {
            var sub = Path.Combine(dir, "repo with spaces");
            Directory.CreateDirectory(sub);
            File.WriteAllText(Path.Combine(dir, "msg.txt"), "Handover 29 Nov 22:45");
            File.WriteAllText(Path.Combine(sub, "nested.txt"), "Handover 29 Nov 22:45");
            var r = Hook(c.Command, c.Now, c.Tool, cwd: dir);
            if (c.Token is null) Assert.True(r is null, $"{id} {c.Name} should allow: {r?.Reason}");
            else
            {
                Assert.True(r is not null, $"{id} {c.Name} should deny");
                Assert.Contains(c.Token, r!.Reason);
                Assert.Contains(c.Now.ToString("HH:mm:ss"), r.Reason);
                Assert.Contains("date", r.Reason);
                Assert.Contains("same command", r.Reason, StringComparison.OrdinalIgnoreCase);
            }
            if (c.After is { } after) Assert.Null(Hook(c.Command, after, c.Tool, cwd: dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    // W7 (PLAN-W1-W9-CHECKS check 5): a Framework control row closes only on a real, live refusal
    private static BoardTimeGuard.BoardReader Fake(Dictionary<string, List<Dictionary<string, object?>>> table) => select =>
    {
        var rows = table.FirstOrDefault(kv => select.Contains(kv.Key, StringComparison.Ordinal)).Value ?? new();
        var ids = Regex.Matches(select, @"\bId\s*(?:=\s*(\d+)|IN\s*\(([\d,\s]+)\))", RegexOptions.IgnoreCase)
            .SelectMany(m => Regex.Matches(m.Value[2..], @"\d+").Select(x => int.Parse(x.Value))).ToHashSet();
        return rows.Where(r => ids.Count == 0 || ids.Contains(Convert.ToInt32(r["Id"]))).Select(r => (IReadOnlyDictionary<string, object?>)r).ToList();
    };

    private static Dictionary<string, object?> Row(int id, string owner, string what, string ev) => new() { ["Id"] = id, ["Owner"] = owner, ["What"] = what, ["Evidence"] = ev };

    private static readonly BoardTimeGuard.BoardReader W7Board = Fake(new()
    {
        ["FROM oversight.Commitment"] = new() { Row(140, "Framework", "[order 7] F6 Work through the board (the swarm)", "built"), Row(2091, "Framework", "[guards scored] every guard scored on real transcripts", "built, tested") },
        ["FROM oversight.GuardRefusal"] = new() { new() { ["Id"] = 5591 } },
    });

    private const string Close = """python -I oq.py -q "USE KorStandards; UPDATE oversight.Commitment SET State = N'done', Evidence = N'{0}' WHERE Id = 2091" """;

    [Fact]
    public void W7_AControlRowClosesOnlyOnALiveRefusal()
    {
        var r = BoardTimeGuard.JudgeClose(string.Format(Close, "built and tested"), W7Board);
        Assert.True(r is not null && r.Contains("W7 CLOSE GUARD") && r.Contains("2091"), r);
        Assert.Null(BoardTimeGuard.JudgeClose(string.Format(Close, "caught live: GuardRefusal #5591"), W7Board));
        r = BoardTimeGuard.JudgeClose(string.Format(Close, "GuardRefusal #7"), W7Board);
        Assert.True(r is not null && r.Contains("Cited [7]"), r);
        Assert.Null(BoardTimeGuard.JudgeClose(string.Format(Close, "done").Replace("Id = 2091", "Id = 140"), W7Board));
        Assert.Null(BoardTimeGuard.JudgeClose("UPDATE oversight.Commitment SET Evidence = N'x' WHERE Id = 2091", W7Board));
        r = BoardTimeGuard.JudgeClose(string.Format(Close, "x"), _ => throw new IOException("board gone"));
        Assert.True(r is not null && r.Contains("could not be read"), r);   // never fails open
        const string twoline = "python -c \"print(1)\" && oq.py -q \"UPDATE oversight.Commitment SET State = N'done' WHERE Id = 140\"\necho next; rm x";
        Assert.Null(BoardTimeGuard.JudgeClose(twoline, W7Board));
        Assert.NotNull(Hook(string.Format(Close, "built"), At(12, 0), board: W7Board));
    }

    private const string R16609 = """cd "/c/VIsual Studio Projects/Operations/tools/SqlQuery" && export OQ_ENV=KOR_ENGINEERINGTOOLS_STANDARDSDB && python -I oqwide.py -q "UPDATE oversight.Commitment SET Evidence = CONCAT(Evidence, CASE WHEN Evidence IS NULL THEN N'' ELSE NCHAR(10) END, N'8 Dec 18:5x DONE (Framework coordinator, checked): {0} Duration-at-Stop runs only where claude_promise_guard is wired: Framework only; KOR.Drafter wiring is the Drafter lead''s call.'), State = N'done', ClosedAtUtc = SYSUTCDATETIME(), UpdatedAtUtc = SYSUTCDATETIME() WHERE Id=9673" 2>&1 && python -I oqwide.py -q "SET NOCOUNT ON; SELECT State, ClosedAtUtc FROM oversight.Commitment WHERE Id=9673" 2>&1""";
    private const string R16610 = """cd "/c/VIsual Studio Projects/Operations/tools/SqlQuery" && export OQ_ENV=KOR_ENGINEERINGTOOLS_STANDARDSDB && python -I oqwide.py -q "UPDATE oversight.Commitment SET State = N'done', ClosedAtUtc = SYSUTCDATETIME() WHERE Id = 9673" 2>&1 | tail -n 1; python -I oqwide.py -q "SET NOCOUNT ON; SELECT State, ClosedAtUtc, RIGHT(Evidence,120) FROM oversight.Commitment WHERE Id = 9673" 2>&1""";
    private const string RW7Shape = """NOW=$(date "+%-d %b %H:%M"); cd "/c/VIsual Studio Projects/Operations/tools/SqlQuery" && export OQ_ENV=KOR_ENGINEERINGTOOLS_STANDARDSDB && python -I oqwide.py -q "UPDATE oversight.Commitment SET Evidence = CONCAT(Evidence, NCHAR(10), N'$NOW DONE (Framework coordinator): {1}'), State = N'done', ClosedAtUtc = SYSUTCDATETIME() WHERE Id = {0}" 2>&1""";

    /// <summary>The fake board, but like SQL Server: a WHERE that is not 'Id = N' raises (16609's live read did).</summary>
    private static readonly BoardTimeGuard.BoardReader SqlServerBoard = select =>
    {
        var w = Regex.Match(select, @"WHERE \((.*)\)$");
        if (select.Contains("oversight.Commitment") && w.Success && !Regex.IsMatch(w.Groups[1].Value, @"\A\s*Id\s*=\s*\d+\s*\z"))
            throw new InvalidOperationException("Incorrect syntax near 'is'");
        return Fake(new()
        {
            ["FROM oversight.Commitment"] = new() { Row(9673, "Framework", "duration guard at Stop", "built"), Row(9641, "Framework", "kor recall hook", "built"), Row(9723, "Framework", "runner gate", "part 1 verified") },
            ["FROM oversight.GuardRefusal"] = new() { new() { ["Id"] = 16659 } },
        })(select);
    };

    [Fact]
    public void W7_Step3bCases()
    {
        Assert.Null(BoardTimeGuard.JudgeClose(R16609.Replace("{0}", "caught live: GuardRefusal #16659."), SqlServerBoard));   // 16609 judged wrong: released
        var r = BoardTimeGuard.JudgeClose(R16609.Replace("{0}", "reviews approve."), SqlServerBoard);
        Assert.True(r is not null && r.Contains("W7 CLOSE GUARD (") && !r.Contains("could not be read"), r);
        r = BoardTimeGuard.JudgeClose(R16610, SqlServerBoard);   // 16610 right
        Assert.True(r is not null && r.Contains("9673"), r);
        foreach (var (id, ev) in new[] { (9641, "the kor recall call decoded"), (9723, "part 1 verified 12 Dec; part 2 placed on the owners'' boards") })   // 17163, 17172 right
        {
            r = BoardTimeGuard.JudgeClose(RW7Shape.Replace("{0}", id.ToString()).Replace("{1}", ev), SqlServerBoard);
            Assert.True(r is not null && r.Contains(id.ToString()), r);
        }
        const string odd = """python -I oqwide.py -q "UPDATE oversight.Commitment SET State = N'done', Evidence = N'lead's call' WHERE Id = 9673" && echo 'closed'""";
        Assert.NotNull(BoardTimeGuard.JudgeClose(odd, SqlServerBoard));   // review 5170: never fails open
    }

    [Fact]
    public void Step3b_ASubagentsOwnTranscriptHoldsItsIds()
    {
        var dir = Directory.CreateTempSubdirectory("id-3b-").FullName;
        try
        {
            var main = Path.Combine(dir, "728c1e67.jsonl");
            File.WriteAllText(main, JsonSerializer.Serialize(new { type = "user", message = new { content = "go" } }) + "\n");
            Directory.CreateDirectory(Path.Combine(dir, "728c1e67", "subagents"));
            foreach (var (aid, output) in new[] { ("a8a5c0db171cfeb87", "Updating 2c228fee..f42e0a98\nFast-forward"), ("abother", "nothing here") })
                File.WriteAllText(Path.Combine(dir, "728c1e67", "subagents", $"agent-{aid}.jsonl"),
                    JsonSerializer.Serialize(new { type = "user", message = new { content = new object[] { new { type = "tool_result", tool_use_id = "t1", content = output } } } }) + "\n");
            const string m16166 = "go: sample rerun - main KOR.Drafter is at f42e0a98 (merge10)";
            var now = At(3, 2, day: 3, month: 12);
            Assert.Null(Msg(m16166, now, main, "a8a5c0db171cfeb87"));
            Assert.NotNull(Msg(m16166, now, main));
            Assert.NotNull(Msg(m16166, now, main, "abother"));
            File.WriteAllText(Path.Combine(dir, "x.jsonl"), JsonSerializer.Serialize(new { type = "user", message = new { content = "f42e0a98" } }) + "\n");
            Assert.NotNull(Msg(m16166, now, main, "../../../x"));   // review 5170: a path in agent_id is not followed
        }
        finally { Directory.Delete(dir, true); }
    }

    // ROW 9673: an oq.py -i .sql body, handover text, lane_row.py evidence
    private const string SqlReal = "SET NOCOUNT ON;\nUPDATE KorStandards.oversight.Commitment\nSET Evidence = N'8 Dec {0} (lead a2ba61d5, Ian overnight authority #151104). BUILT: bridge sheetlayout (read/check/apply; one transaction, read back, roll back) KOR.Drafter fs01 fd687d00 = 1.0.77'\nWHERE Id = 9670;\n";
    private const string HoRel = "docs/LEAD-HANDOVER-2026-11-02.md";
    private const string C2Head = "# LATEST (supersedes everything below) - 8 Dec 2026 {0} (date read {1}), lead \"Virtual Drafter\" (session a2ba61d5)\n## STATE: STANDARD DETAILS phase 4 (row 9670) BUILT AND PROVEN on 302N copies; the ONE real office publish waits for Ian's word.\n";
    private const string OldBody = "# LATEST - 7 Dec 2026 22:4x (date read 22:47)\n- restarted 23:40, proof run 3 refused as planned\n";
    private const string OldLine = "- restarted 23:40, proof run 3 refused as planned\n";

    [Fact]
    public void Row9673_OqInputBodyHandoverAndLaneRow()
    {
        var d = Directory.CreateTempSubdirectory("row9673-").FullName;
        try
        {
            var bad = Path.Combine(d, "row-9670-evidence.sql");
            var ok = Path.Combine(d, "row-9670-evidence-ok.sql");
            File.WriteAllText(bad, string.Format(SqlReal, "01:3x"));
            File.WriteAllText(ok, string.Format(SqlReal, "01:2x"));
            const string oqI = """cd "/c/VIsual Studio Projects/Operations" && python -I tools/SqlQuery/oq.py --wide -i "{0}" 2>&1""";
            var c1 = At(1, 29, 9, day: 8, month: 12);
            Assert.NotNull(Hook(string.Format(oqI, bad.Replace('\\', '/')), c1));
            Assert.Null(Hook(string.Format(oqI, ok.Replace('\\', '/')), c1));
            Assert.NotNull(Hook($"""cd "{d}" && python -I oq.py -i row-9670-evidence.sql""", c1));
            Assert.Null(Hook($"""python -I oq.py -i "{Path.Combine(d, "missing.sql")}" """, c1));   // fail OPEN
            File.WriteAllText(Path.Combine(d, "select.sql"), "SELECT Id FROM oversight.Commitment WHERE What LIKE N'%23:5x%';\n");
            Assert.Null(Hook($"""python -I oq.py -i "{Path.Combine(d, "select.sql")}" """, c1));

            var c2 = "cd \"/c/VIsual Studio Projects/KOR.Drafter\" && date \"+%d %b %Y %H:%M\" && cat > /tmp/latest.md <<'EOF'\n" + C2Head
                     + "EOF\n{{ cat /tmp/latest.md; echo; cat " + HoRel + "; }} > /tmp/handover.md && cp /tmp/handover.md " + HoRel + " && head -3 " + HoRel;
            var t2 = At(1, 29, 40, day: 8, month: 12);
            Assert.NotNull(Hook(string.Format(c2, "01:3x", "01:31"), t2));
            Assert.Null(Hook(string.Format(c2, "01:2x", "01:29"), t2));
            Assert.Null(Hook("cd \"/c/VIsual Studio Projects/KOR.Drafter\" && sed -i '1s/8 Dec 2026 01:3x (date read 01:31)/8 Dec 2026 01:2x (date read 01:29)/' " + HoRel + " && head -1 " + HoRel, t2));
            Assert.Null(Hook(string.Format(c2, "01:3x", "01:31").Replace(HoRel, "docs/NOTES.md").Replace("/tmp/handover.md", "/tmp/all.md"), t2));
            var how = Path.Combine(d, "LEAD-HANDOVER-2026-11-02.md");
            File.WriteAllText(how, OldBody);
            Assert.NotNull(Tool("Write", new { file_path = how, content = string.Format(C2Head, "01:3x", "01:31") + OldBody }, t2));
            Assert.Null(Tool("Write", new { file_path = how, content = string.Format(C2Head, "01:2x", "01:29") + OldBody }, t2));
            Assert.Null(Tool("Write", new { file_path = Path.Combine(d, "notes.md"), content = string.Format(C2Head, "01:3x", "01:31") }, t2));

            const string c3 = "cd \"/c/VIsual Studio Projects/KOR.Drafter\" && date +%H:%M && sed -i '/^## NEXT, in order$/i - UPDATE 8 Dec {0}: step 1 below is DONE - KOR.Drafter fs01 1e1d8ecd (1b7e1ac1 bridge 1.0.78 minors + this handover, reviews 4898/4899);\\\\n  Operations GitHub standard-details-sheet-build 5962e6b3' " + HoRel + " && sed -n '/UPDATE 8 Dec {0}/,+2p' " + HoRel;
            var t3 = At(1, 39, 42, day: 8, month: 12);
            Assert.NotNull(Hook(string.Format(c3, "01:4x"), t3));
            Assert.Null(Hook(string.Format(c3, "01:3x (date read 01:39)"), t3));
            var refusedEdit = Tool("Edit", new { file_path = how, old_string = OldLine, new_string = OldLine + "- UPDATE 8 Dec 01:4x: step 1 below is DONE\n" }, t3);
            Assert.NotNull(refusedEdit);
            Assert.True(refusedEdit!.Matched.Contains("LEAD-HANDOVER") && refusedEdit.Matched.Contains("01:4x"), refusedEdit.Matched);   // review 4959: the log names file and text
            Assert.Null(Tool("Edit", new { file_path = how, old_string = OldLine, new_string = OldLine + "- UPDATE 8 Dec 01:3x (date read 01:39): step 1 DONE\n" }, t3));
            Assert.NotNull(Hook($"Add-Content -Path {HoRel} -Value '- UPDATE 8 Dec 01:4x: step 1 DONE'", t3, tool: "PowerShell"));
            Assert.NotNull(Hook($"echo '- UPDATE 8 Dec 01:4x: step 1 DONE' >> {HoRel}", t3));
            Assert.Null(Hook($"grep -n 'UPDATE 8 Dec 01:4x' {HoRel}", t3));

            const string lane = """python -I "C:/VIsual Studio Projects/Framework/tools/lane_row.py" report 9674 --lane "Virtual Drafter" --evidence "8 Dec {0} outbox broken down: 400 s between replies, 3 of 3 requests" """;
            var t4 = At(14, 21, 0, day: 8, month: 12);
            Assert.NotNull(Hook(string.Format(lane, "14:3x"), t4));
            Assert.Null(Hook(string.Format(lane, "14:2x"), t4));
            var laneEv = Path.Combine(d, "ev.txt");
            File.WriteAllText(laneEv, "8 Dec 14:3x publish timed from the outbox\n");
            Assert.NotNull(Hook($"""python -I tools/lane_row.py report 9674 --lane X --evidence-file "{laneEv}" """, t4));

            // review 4959 minors: the window's 0 s boundary in every mode; an oq path fault keeps the inline checks
            var edge = At(1, 29, 59, day: 8, month: 12);
            Assert.Null(Hook("git commit -m \"handover 8 Dec 01:2x done\"", edge));
            Assert.NotNull(Hook("git commit -m \"handover 8 Dec 01:3x done\"", edge));
            Assert.Null(BoardTimeGuard.JudgeMessage("finished 8 Dec 01:2x", edge));
            Assert.NotNull(BoardTimeGuard.JudgeMessage("finished 8 Dec 01:3x", edge));
            Assert.Null(Hook("UPDATE oversight.Commitment SET Evidence=N'closed 8 Dec 01:30' WHERE Id=1", edge));
            Assert.NotNull(Hook("python -I oq.py -i x.sql; python -I oq.py -q \"UPDATE oversight.Commitment SET Evidence=N'closed 8 Dec 01:3x' WHERE Id=1\"", c1,
                                oq: (_, _) => throw new InvalidOperationException("kor failed")));
        }
        finally { Directory.Delete(d, true); }
    }

    // ---- (3) every judged refusal found in its transcript --------------------------------------------------------------

    private static string FixturePath => Path.Combine(AppContext.BaseDirectory, "Fixtures", "board-time", "judged.jsonl");

    /// <summary>The C# verdict of each judged-WRONG refusal: equal to the Python's replay (14 released, 4 kept refused - not
    /// fixed here, a whole port), and 17652 (the Python's replay never found an Edit), decided here from the Edit made before
    /// the refusal.</summary>
    public static readonly IReadOnlyDictionary<int, bool> WrongStillRefused = new Dictionary<int, bool>
    {
        [15352] = true, [16536] = true, [16539] = true, [17100] = true,   // kept: bare or ranged times the Python refuses too
        [16166] = false, [16167] = false, [16169] = false, [16171] = false, [16172] = false, [16174] = false, [16175] = false,
        [16176] = false, [16388] = false, [16389] = false, [16390] = false, [16392] = false, [16439] = false, [16440] = false,   // the sender's own transcript held the id (step 3b)
        [17652] = true,   // a bare '23:52' added to a handover reads as tonight (the Python's rule: date it) - judged wrong, still refused
    };

    public static TheoryData<int> JudgedIds()
    {
        var t = new TheoryData<int>();
        foreach (var l in File.ReadLines(FixturePath).Where(l => l.Length > 0)) t.Add(JsonDocument.Parse(l).RootElement.GetProperty("id").GetInt32());
        return t;
    }

    [Theory, MemberData(nameof(JudgedIds))]
    public void AJudgedRefusalIsDecidedAsJudged(int id)
    {
        var line = File.ReadLines(FixturePath).Select(l => JsonDocument.Parse(l).RootElement.Clone()).Single(e => e.GetProperty("id").GetInt32() == id);
        var tool = line.GetProperty("tool_name").GetString()!;
        var now = DateTime.Parse(line.GetProperty("now").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        var judgement = line.GetProperty("judgement").ValueKind == JsonValueKind.String ? line.GetProperty("judgement").GetString() : null;
        string? transcript = null;
        try
        {
            if (tool == "SendMessage")
            {
                transcript = Path.Combine(Path.GetTempPath(), $"bt-judged-{id}-{Guid.NewGuid():N}.jsonl");
                var given = string.Join(" ", line.GetProperty("given").EnumerateArray().Select(g => g.GetString()));
                File.WriteAllText(transcript, JsonSerializer.Serialize(new { type = "user", message = new { content = "given: " + given } }) + "\n");
            }
            var r = BoardTimeGuard.Decide(tool, line.GetProperty("tool_input"),
                new BoardTimeGuard.Context(now, TranscriptPath: transcript, Board: BoardTimeGuard.NoBoard, Oq: (_, _) => new List<string>()));
            if (judgement == "wrong")
                Assert.True(WrongStillRefused[id] == (r is not null), $"{id} judged wrong: the C# {(r is null ? "allows" : "refuses")} - {r?.Reason}");
            else Assert.True(r is not null, $"{id} judged {judgement ?? "(unjudged)"} is allowed");
        }
        finally { if (transcript is not null) File.Delete(transcript); }
    }

    [Fact]
    public void TheFixtureHoldsEveryReplayableRefusal()
    {
        var lines = File.ReadLines(FixturePath).Where(l => l.Length > 0).Select(l => JsonDocument.Parse(l).RootElement.Clone()).ToList();
        Assert.Equal(52, lines.Count);
        Assert.Equal(19, lines.Count(l => l.GetProperty("judgement").ValueKind == JsonValueKind.String && l.GetProperty("judgement").GetString() == "wrong"));
        Assert.All(WrongStillRefused.Keys, k => Assert.Contains(lines, l => l.GetProperty("id").GetInt32() == k));
    }

    // ---- D9 W16 (D9B-FIX-LIST; Codex response 5 F5.9, F5.10) ------------------------------------------------------------------

    [Fact]
    public void D9_ARecurrenceAndAWindowExample_AreNotStamps_ARealStampStillIs()
    {
        var at1112 = new DateTime(2026, 12, 22, 11, 12, 39);
        // F5.9 MustAllow, 22327's fragment (commit mode)
        Assert.Empty(BoardTimeGuard.LaterThan("FxDailyRates, every day 15:00 on the FileSync scheduler", at1112, commit: true));
        Assert.Empty(BoardTimeGuard.LaterThan("runs every day at 15:00", at1112, commit: true));
        // a recurrence followed by a separate completion claim: only the recurrence is exempt
        Assert.Single(BoardTimeGuard.LaterThan("FxDailyRates, every day 15:00 on the scheduler; closed 14:50 today", at1112, commit: true));
        Assert.Single(BoardTimeGuard.LaterThan("every day 15:00 done", at1112, commit: true));            // vetoed by a happened word
        // F5.10 MustAllow, 24410's clause as re-cut whole from its transcript (message mode, 26 Dec 14:1x)
        var at1413 = new DateTime(2026, 12, 26, 14, 13, 0);
        Assert.Empty(BoardTimeGuard.LaterThan("- Times: read off `date`; a minute window like 14:5x that has not started is refused on the board and in handovers; an earlier", at1413, message: true));
        Assert.Empty(BoardTimeGuard.LaterThan("a minute window like 14:5x", new DateTime(2026, 12, 26, 13, 33, 0), commit: true));
        // MustRefuse kept: the header seed, 20810's literal handover stamp, a window like ... that a happened word follows
        Assert.Single(BoardTimeGuard.LaterThan("ran until 13:5x", new DateTime(2026, 12, 26, 13, 33, 0), commit: true));
        Assert.NotEmpty(BoardTimeGuard.LaterThan("HANDOVER STATE NOW 20 Dec 18:3x: next is row 10373 (Analytics & Insights rename + Overview bar, #157098), then Ian's look (10365)",
            new DateTime(2026, 12, 20, 18, 29, 0), commit: true));
        Assert.Single(BoardTimeGuard.LaterThan("a window like 14:5x closed", at1413, commit: true));
        Assert.Single(BoardTimeGuard.LaterThan("each weekday 15:00 on the scheduler", at1112, commit: true));   // the stated same-class miss
    }
}
