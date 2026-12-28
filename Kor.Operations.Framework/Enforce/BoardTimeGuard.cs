using System.Globalization;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.PlanReview;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// IAN'S PLAN step 6 (row 9657, Ian's yes to the keep-or-cut list #154294: board_time KEEP-PORT whole, 37 right / 20 wrong):
/// Framework tools/board_time_guard.py (board row 1966, mistake #142) ported whole. Ian, 9 Nov 2026, after row 1965 was closed
/// at 13:33 with evidence stamped "13:5x": "Guessing is VERBOTEN HERE". A time written on the board, in a commit message, in a
/// handover or in a message to another session is read off the clock in the same command; a time later than the moment of
/// writing is, by construction, not read off anything.
///
/// WHERE IT RUNS: kor enforce --hook (Bash | PowerShell | Write | Edit | MultiEdit) and kor plan-review --hook (SendMessage); kor
/// enforce also judges a SendMessage it is given (on the settings list of 27 Dec, HookList, every KOR repo has kor plan-review, so none routes one to it). Refusals
/// are logged to oversight.GuardRefusal under Guard 'board_time' (<see cref="GuardName"/>), Rule = the reason's first line up
/// to 200 characters, as the Python's guard_log.record did. Audit: <c>kor board-time audit [--owner NAME]</c>.
///
/// THE INPUT SHAPES (the Python header, each kept):
///   Evidence of oversight.Commitment (<see cref="JudgeCommand"/>): UPDATE [db.]oversight.Commitment SET ... Evidence = expr;
///   the alias form (UPDATE a SET a.Evidence = ... FROM|JOIN oversight.Commitment a); INSERT ... (cols) VALUES (vals) by the
///   Evidence column's position; kor_task.py / lane_row.py --evidence "TEXT" | --evidence-file F (a relative F from the last
///   plain 'cd X' before it, else the payload's cwd; a file that cannot be read is REFUSED - fail closed, review row 647);
///   oq.py -i FILE.sql read by <see cref="PlanReview.Oq.InputTexts"/> (the code kor plan-review runs, called in-process) and the
///   three SQL shapes judged inside it - an input that cannot be resolved or read is NOT judged (fail OPEN: kor plan-review
///   refuses an unreadable INSERT file on its own), the bodies read before it still are.
///   A git commit's message (<see cref="JudgeCommit"/>, row 2044), a handover file's ADDED text (<see cref="HandoverCommandText"/>,
///   <see cref="HandoverEditText"/>, row 9673), a SendMessage's text and the ids in it against this session's own transcript
///   (<see cref="JudgeMessage"/>, mistakes 32-34), and W7: a Framework control row set to done only on a real refusal
///   (<see cref="JudgeClose"/>, reads the board; an unreadable board REFUSES).
///
/// THE GRAMMAR (the Python header's 78-row table; BoardTimeGuardTests carries it as data, G01-G78). Every time is returned as
/// its EARLIEST moment, naive local. CLOCK H:MM[:SS]; a trailing ':' before whitespace or the end is punctuation; 12-hour
/// am/pm on any non-ISO clock (hour 0 or above 12 with am/pm is not a time); a window 13:5x / 13:xx = its earliest minute; a
/// bare time is TODAY (the audit skips it); D Mon [YYYY] [at] CLOCK and Mon D[, YYYY] CLOCK (no year: this year, or last year
/// when this year's date is more than 300 days ahead); ISO T (a sign after T is ALWAYS a zone) and ISO space (Z and +HH:MM are
/// zones; -HH:MM only with seconds; ':SS +HH:MM' is SQL datetimeoffset text); a RANGE '-', en/em dash, ' to ', '/' adjacent on
/// both sides or spaced on both - its end on the start's date and zone, the next day when earlier, both ends judged; a signed
/// clock is never read bare; numeric dates are not read (their time is bare); a ':' after a letter or '.' is no time.
/// A minute's grace for an EXACT time; NONE for a window (row 9673). A time announced as ahead (next / reset(s) / due /
/// scheduled / expire(s) / planned within 60 characters before it on its line), quoted ("..", “..”, `..`, '..'), followed by
/// denied/refused/flagged/rejected, or after "write (" passes. Message mode adds order words (by, before, at, ...) vetoed by a
/// happened word; an undated time more than 2 h ahead in a message is read as yesterday's. Commit/handover mode keeps the
/// order words, vetoed also by a completion word right after the time, and reads bare times as today.
///
/// DIFFERS FROM THE PYTHON (stated, none found by the replay): text positions are UTF-16 units, not code points (an emoji
/// before a time shifts the 80/60/25-character windows by one); \s and str.isspace differ on U+001C-U+001F; a non-ASCII digit
/// is not a number here. Everything else is meant to be equal; the differential replay (lanes/2026-12-14/board-time-port) and
/// BoardTimeGuardTests measure it.
/// WHAT IT DOES NOT (the Python's list, unchanged): a guess dressed as an example or as ahead; a wrong PAST time; 'cd' parsing
/// for --evidence-file is plain (no pushd, subshell or variable); an --evidence-file or oq.py -i file the same command writes
/// first is read before it exists; times in What / DoneWhen / Budget / BlockedOn / DueLocal; Evidence built in a variable;
/// writes through any other client (SSMS, kor.exe, sqlcmd -i, standards_db.py); a ratio '1:50' is read as a clock; an
/// uppercase or under-7-character id; a transcript that cannot be read (the id check is skipped).
/// SAME-CLASS FAULTS IT WOULD NOT CATCH: "closed 13:20" written at 13:34 when the work ended 13:31 (wrong but past); "done at
/// about half past one" (no digits); a guessed DATE with no time ("closed 10 Nov").
/// </summary>
public static partial class BoardTimeGuard
{
    public const string GuardName = "board_time";

    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan MessageBareAhead = TimeSpan.FromHours(2);
    private static readonly TimeSpan T = TimeSpan.FromSeconds(2);
    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const RegexOptions C = RegexOptions.CultureInvariant;

    /// <summary>A time found: its text and the earliest naive-local moment it can mean.</summary>
    public sealed record Found(string Token, DateTime At);

    private static readonly string[] Months = { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };

    /// <summary>CLOCK: H:MM or HH:MM (H 0-23), minutes 00-59 or a window 'Mx' / 'xx', optional :SS. An ISO clock may carry
    /// fractional seconds after :SS; any other clock may carry am/pm ('1:34 pm', '1:34pm', '1:34 p.m.').</summary>
    private static string Clock(string p, bool iso = false)
    {
        var c = $@"(?<{p}h>[01]?\d|2[0-3]):(?<{p}m>[0-5]\d|[0-5]x|xx)(?::(?<{p}s>[0-5]\d)";
        return iso ? c + $@"(?<{p}f>\.\d{{1,7}})?)?" : c + $@")?(?:[ \t]*(?<{p}ap>[ap])\.?m\.?(?!\w))?";
    }

    private static string Mon(string p) => $@"(?<{p}mon>jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\.?";

    private static string IsoDate(string p) => $@"(?<{p}y>\d{{4}})-(?<{p}mo>\d{{2}})-(?<{p}d>\d{{2}})";

    private static readonly string Start =
        // ISO with T: after a T a sign is ALWAYS a zone ("Z" | +-HH:MM | +-HHMM); an ISO range is written with '/'
        IsoDate("t") + "T" + Clock("t", iso: true) + @"(?<tz>Z|[+-]\d{2}:?\d{2})?"
        // ISO with a space: Z or +HH:MM = zone; -HH:MM = zone ONLY when seconds are present (else it is a range end); with
        // seconds, ONE space then a sign and HH:MM is SQL Server's datetimeoffset text - a zone (live row 137)
        + "|" + IsoDate("s") + " " + Clock("s", iso: true)
        + @"(?<sz>Z|\+\d{2}:\d{2}|(?(ss)(?:-\d{2}:\d{2}| [+-]\d{2}:\d{2})|(?!)))?"
        // D Mon[,] [YYYY][,] [at] CLOCK
        + "|" + @"(?<ad>\d{1,2})\s+" + Mon("a") + @"(?:,?\s+(?<ay>\d{4}))?,?\s+(?:at\s+)?" + Clock("a")
        // Mon D[,] [YYYY][,] [at] CLOCK
        + "|" + Mon("b") + @"\s+(?<bd>\d{1,2})(?:,?\s+(?<by>\d{4}))?,?\s+(?:at\s+)?" + Clock("b")
        // BARE CLOCK - never straight after a sign: '-07:00' / '+07:00' is an offset, not a time of day
        + "|" + @"(?<![+\-])" + Clock("c");

    // a range mark is adjacent on BOTH sides ('13:00-14:00') or spaced on BOTH sides ('13:00 - 14:00', '13:00 to 14:00'): a
    // lopsided ' -14:00' is a signed offset (row 137's '19:36:37 -07:00'), not a range end
    private static readonly string Range = @"(?:(?:-|–|—|/)|[ \t]+(?:-|–|—|/|to)[ \t]+)(?<end>" + Clock("e") + ")";

    // A colon before whitespace/end is punctuation, not :SS; it is left outside the clock token (G69-G78).
    private static readonly Regex TimeRe = new(@"(?<![\w:.])(?<start>" + Start + ")(?:" + Range + @")?(?!\w|:(?!\s|$))", I, T);

    // NOT READ: an ISO date-time followed by am/pm ("2026-11-09 1:34 pm") - an ISO clock is 24-hour; the token is skipped
    private static readonly Regex TwelveRe = new(@"\G[ \t]*[ap]\.?m\.?(?!\w)", I, T);

    private sealed class NotATime : Exception;

    /// <summary>24-hour hour of h with an optional am/pm. With am/pm an hour of 0 or above 12 is not a time.</summary>
    private static int Hour(int h, string? ap)
    {
        if (string.IsNullOrEmpty(ap)) return h;
        if (h == 0 || h > 12) throw new NotATime();
        return h % 12 + (ap.Equals("p", StringComparison.OrdinalIgnoreCase) ? 12 : 0);
    }

    private static int Minute(string text)
    {
        var t = text.ToLowerInvariant();
        if (t == "xx") return 0;
        if (t.EndsWith('x')) return Num(t[..1]) * 10;
        return Num(t);
    }

    private static int Num(string s) => int.Parse(s, NumberStyles.None, CultureInfo.InvariantCulture);

    private static int YearFor(int month, int day, DateTime now)
    {
        var y = now.Year;
        if (day >= 1 && day <= DateTime.DaysInMonth(y, month) && new DateTime(y, month, day) - now > TimeSpan.FromDays(300)) y--;
        return y;
    }

    /// <summary>A zone's offset: 'Z' = UTC, else sign HH[:]MM; the Python's datetime.timezone refuses |offset| &gt;= 24 h.</summary>
    private static TimeSpan Zone(string z)
    {
        z = z.Trim().ToUpperInvariant();   // SQL datetimeoffset text carries one space before its sign
        if (z == "Z") return TimeSpan.Zero;
        var off = TimeSpan.FromHours(Num(z[1..3])) + TimeSpan.FromMinutes(Num(z[^2..]));
        if (off >= TimeSpan.FromHours(24)) throw new NotATime();
        return z[0] == '+' ? off : -off;
    }

    /// <summary>A wall time in a fixed offset, as a naive local DateTime (Python dt.replace(tzinfo=tz).astimezone()).</summary>
    private static DateTime ToLocal(DateTime wall, TimeSpan offset) =>
        DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(wall - offset, DateTimeKind.Utc), TimeZoneInfo.Local), DateTimeKind.Unspecified);

    private static string? G(Match m, string name) => m.Groups[name] is { Success: true } g ? g.Value : null;

    /// <summary>(match, its times) for every time expression in text, per the grammar. A range yields its start and its end (on
    /// the start's date and in its zone; the next day if the end is earlier). bare=false drops a match whose start is bare (and
    /// so its range end too). Datetimes are naive local.</summary>
    private static IEnumerable<(Match M, List<Found> Times)> Scan(string? text, DateTime now, bool bare = true)
    {
        text ??= "";
        var nn = DateTime.SpecifyKind(now, DateTimeKind.Unspecified);
        foreach (Match m in TimeRe.Matches(text))
        {
            var p = "tsabc".First(x => m.Groups[x + "h"].Success).ToString();
            if (p is "t" or "s" && (TwelveRe.IsMatch(text, m.Index + m.Length) || m.Groups["eap"].Success)) continue;
            List<Found> found;
            try
            {
                DateTime day;
                if (p is "t" or "s") day = new DateTime(Num(G(m, p + "y")!), Num(G(m, p + "mo")!), Num(G(m, p + "d")!));
                else if (p is "a" or "b")
                {
                    var mo = Array.IndexOf(Months, G(m, p + "mon")!.ToLowerInvariant()[..3]) + 1;
                    var d = Num(G(m, p + "d")!);
                    day = new DateTime(G(m, p + "y") is { } y ? Num(y) : YearFor(mo, d, nn), mo, d);
                }
                else
                {
                    if (!bare) continue;
                    day = nn.Date;
                }
                var zone = G(m, p + "z");
                TimeSpan? tz = zone is null ? null : Zone(zone);
                var frac = G(m, p + "f");
                var micro = frac is null ? 0 : Num((frac[1..] + "000000")[..6]);
                string? sap = G(m, p + "ap"), eap = G(m, "eap");
                // a range with am/pm on one side only: the other side takes it ('10:00-11:30 am' is both am), except that a
                // start taking the end's suffix may not pass the end ('11:00-1:30 pm' is 11:00 am to 1:30 pm)
                var hasEnd = m.Groups["end"].Success;
                if (hasEnd && eap is not null && sap is null)
                {
                    int sh = Hour(Num(G(m, p + "h")!), eap), eh = Hour(Num(G(m, "eh")!), eap);
                    var startLater = sh > eh || (sh == eh && Minute(G(m, p + "m")!) > Minute(G(m, "em")!));
                    sap = startLater ? (eap.Equals("p", StringComparison.OrdinalIgnoreCase) ? "a" : "p") : eap;
                }
                else if (hasEnd && sap is not null && eap is null) eap = sap;
                var start = day.AddHours(Hour(Num(G(m, p + "h")!), sap)).AddMinutes(Minute(G(m, p + "m")!))
                               .AddSeconds(G(m, p + "s") is { } ss ? Num(ss) : 0).AddTicks(micro * 10L);
                found = new List<Found> { new(G(m, "start")!, start) };
                if (hasEnd)
                {
                    var end = day.AddHours(Hour(Num(G(m, "eh")!), eap)).AddMinutes(Minute(G(m, "em")!))
                                 .AddSeconds(G(m, "es") is { } es ? Num(es) : 0);
                    if (end < start) end = end.AddDays(1);
                    found.Add(new Found(G(m, "end")!, end));
                }
                if (tz is { } off) found = found.Select(f => f with { At = ToLocal(f.At, off) }).ToList();
            }
            catch (Exception e) when (e is NotATime or ArgumentOutOfRangeException or ArgumentException or FormatException or OverflowException)
            {
                continue;
            }
            yield return (m, found);
        }
    }

    /// <summary>Every clock time in text as (token, earliest datetime it can mean), naive local. bare=false skips undated ones.</summary>
    public static List<Found> Times(string? text, DateTime now, bool bare = true) => Scan(text, now, bare).SelectMany(s => s.Times).ToList();

    // 'until' was here and let 'ran until 13:5x' through - mistake #142 itself (review row 647); removed
    private static readonly Regex AheadRe = new(@"\b(next|resets?|due|scheduled|expires?|planned)\b[^\n]{0,60}$", I, T);

    // MESSAGE MODE ONLY (10 Nov, OWED lane): a message to another session is mostly ORDERS, and an order names times ahead. A
    // time is ahead when one of these words stands within 25 characters before it in the same clause - UNLESS a word saying it
    // HAPPENED is also there ("done at 13:5x" is still refused). 'start' is deliberately absent: mistake 32's "gate start 00:12".
    private static readonly Regex MessageAheadRe = new(@"(\b(next|resets?|due|scheduled|expires?|planned|by|before|until|till|after|from|at|"
        + @"around|about|eta|opens?|waits?|waiting|will|tonight|tomorrow|then)\b|~)[^\n.;]{0,25}$|\bthe\s+$", I, T);

    private const string HappenedWords = "done|closed|finished|ended|ran|read|landed|committed|started|stopped|sent|wrote|written|"
                                         + "passed|failed|merged|pushed|accepted|said|asked";

    private static readonly Regex HappenedRe = new(@"\b(" + HappenedWords + @")\b[^\n.;]{0,25}$", I, T);
    private static readonly Regex HappenedAfterRe = new(@"\A[ \t:,-]*(?:" + HappenedWords + @")\b", I, T);

    // Round 2 replay: a bare heading label naming numbered stale items in older handover blocks, not a new clock read.
    private static readonly Regex CommitOldItemsRe = new(@"\G[ \t]+items?[ \t]+\d+(?:[ \t]*(?:,|and)[ \t]*\d+)*[ \t]+"
        + @"(?:are[ \t]+)?out of date\b[^\n]*\bolder blocks?\b", I, T);

    private static readonly Regex WindowTokenRe = new(@":(?:[0-5]x|xx)\b", I, T);
    private static readonly Regex DatedTokenRe = new(@"[A-Za-z]{3}|\d{4}-\d{2}", C, T);

    // A time QUOTED as an example is not a claim of when something happened (row 1966's own evidence, 9 Nov 14:02).
    private static readonly Regex QuotedRe = new("\"[^\"\\n]{1,120}\"|“[^”\\n]{1,120}”|`[^`\\n]{1,120}`|(?<!\\w)'[^'\\n]{1,120}'(?!\\w)", C, T);

    // 'blocked' was here and let 'closed 23:5x; blocked on Ian' through - board wording, not an example (review row 648)
    private static readonly Regex ExampleAfterRe = new(@"\A[\s,;:)]{0,3}(?:was |is |were |are |gets? |got )?(denied|refused|flagged|rejected)\b", I, T);
    private static readonly Regex ExampleBeforeRe = new(@"\bwrite\s*\(\s*$", I, T);

    // D9 W16 (F5.10, 24410 re-cut whole: "a minute window like 14:5x that has not started is refused on the board"): the
    // explanatory construction "a (minute) window like CLOCK", and (F5.9, 22327: "FxDailyRates, every day 15:00 on the FileSync
    // scheduler") a recurrence "every day [at] CLOCK" - each only right before the time, and vetoed by a happened word before or
    // right after it. Same-class misses kept: "each weekday 15:00", "for example, a window starting 14:50".
    private static readonly Regex WindowLikeRe = new(@"\ban?\s+(?:minute\s+)?window\s+like\s*$", I, T);
    private static readonly Regex EveryDayRe = new(@"\bevery\s+day(?:\s+at)?\s*$", I, T);

    /// <summary>The times in text that cannot have happened by <paramref name="now"/> (beyond the minute's grace; a window gets
    /// none), except a time the text itself announces as ahead, quotes, or names as an example. message=true adds the order
    /// words, vetoed by a happened word; commit=true keeps those plan exemptions, also vetoed by a completion word right after
    /// the time, reads bare times as TODAY, and exempts a bare label naming numbered out-of-date items in older blocks.</summary>
    public static List<Found> LaterThan(string? text, DateTime now, bool bare = true, bool message = false, bool commit = false)
    {
        var nn = DateTime.SpecifyKind(now, DateTimeKind.Unspecified);
        var output = new List<Found>();
        text ??= "";
        var quoted = QuotedRe.Matches(text).Select(q => (q.Index, End: q.Index + q.Length)).ToList();
        foreach (var (m, found) in Scan(text, now, bare))
        {
            var from = Math.Max(0, m.Index - 80);
            var before = text[from..m.Index].Split('\n')[^1];
            var end = m.Index + m.Length;
            var after = text[end..Math.Min(text.Length, end + 30)].Split('\n')[0];
            if (AheadRe.IsMatch(before) || ExampleBeforeRe.IsMatch(before) || ExampleAfterRe.IsMatch(after)
                || quoted.Any(q => q.Index <= m.Index && end <= q.End))
                continue;
            if ((WindowLikeRe.IsMatch(before) || EveryDayRe.IsMatch(before)) && !HappenedRe.IsMatch(before) && !HappenedAfterRe.IsMatch(after))
                continue;
            if ((message || commit) && MessageAheadRe.IsMatch(before) && !HappenedRe.IsMatch(before)
                && !(commit && HappenedAfterRe.IsMatch(after)))
                continue;
            if (commit && m.Groups["ch"].Success && !m.Groups["end"].Success && !HappenedRe.IsMatch(before)
                && CommitOldItemsRe.IsMatch(text, end))
                continue;
            foreach (var f in found)
            {
                // row 9673: a minute WINDOW ('01:3x') gets no grace - its earliest minute after the clock's minute is never a clock
                // read (8 Dec: '01:3x' at 01:29:09 and '01:4x' at 01:39:42 were inside the 60 s and passed)
                if (f.At - nn > (WindowTokenRe.IsMatch(f.Token) ? TimeSpan.Zero : Grace))
                {
                    // MESSAGE MODE: an UNDATED time more than 2 h ahead is read as yesterday's (a 01:17 report naming "the 23:41
                    // read" - dry run, 10 Nov). The faults this mode exists for were 1 to 32 minutes ahead.
                    if (message && !commit && f.At - nn > MessageBareAhead && !DatedTokenRe.IsMatch(f.Token)) continue;
                    output.Add(f);
                }
            }
        }
        return output;
    }

    /// <summary>'tok' (means 09 Nov 13:50 at the earliest); ... - the Python's listing.</summary>
    private static string Listed(IEnumerable<Found> bad) =>
        string.Join("; ", bad.Select(b => $"'{b.Token}' (means {b.At.ToString("dd MMM HH:mm", CultureInfo.InvariantCulture)} at the earliest)"));

    private static string Hm(DateTime now) => now.ToString("dd MMM HH:mm", CultureInfo.InvariantCulture);
}
