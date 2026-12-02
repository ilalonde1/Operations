using System.Data;
using Microsoft.Data.SqlClient;

namespace Kor.Operations.Framework.Start;

/// <summary>One row of oversight.vw_Board as board_render.py selects it (DueLocal through CONVERT(nvarchar(30), .., 120)).</summary>
public sealed record BoardRow(int Id, string? Owner, string? State, string? Flag, string? What, string? DoneWhen, string? DueLocal,
                              string? BlockedOn, string? Budget);

/// <summary>One row of oversight.vw_MistakeOwed (HoursOpen decimal(9,1), read as Python's float of its JSON).</summary>
public sealed record OwedRow(int Id, string? What, string? State, double? HoursOpen, string? Flag);

/// <summary>One row of oversight.vw_GuardWeek with a wrong refusal.</summary>
public sealed record GuardRow(string? Guard, int? Refusals, int? JudgedWrong);

/// <summary>What the board part renders. A null owed/guards status means "not read" (the lead is not Framework).</summary>
public sealed record BoardState(IReadOnlyList<string> Owners, IReadOnlyList<BoardRow> Rows, bool OwedApplies,
                                IReadOnlyList<OwedRow> Owed, string OwedStatus, IReadOnlyList<GuardRow> Guards, string GuardsStatus)
{
    public const string OwedLead = "Framework";

    /// <summary>The --tag this board was filtered by (null = the whole board), and the owners' open rows before it.</summary>
    public string? Tag { get; init; }

    public int OpenBeforeTag { get; init; }

    public IReadOnlyList<string> PlanLines { get; init; } = Array.Empty<string>();

    /// <summary>Null on historical render-only snapshots; live board reads always evaluate their BlockedOn waits.</summary>
    public IReadOnlyList<BoardWait>? Waits { get; init; }

    /// <summary>
    /// The lead, 3 Nov (ONE owner for the product: Revit Tools' rows re-owned to 'Virtual Drafter' with "[was Revit Tools] "
    /// before What; a new RevitTools row carries "[Revit Tools]"): a row is TAGGED T when its What starts with "[was T]"
    /// or holds "[T]" anywhere (ordinal, case-sensitive).
    /// </summary>
    public static bool Tagged(string? what, string tag) =>
        what is not null && (what.StartsWith($"[was {tag}]", StringComparison.Ordinal) || what.Contains($"[{tag}]", StringComparison.Ordinal));

    /// <summary>The same board with only the rows tagged <paramref name="tag"/>; the owners' full open count kept beside it.</summary>
    public BoardState FilterByTag(string tag) =>
        this with
        {
            Rows = Rows.Where(r => Tagged(r.What, tag)).ToList(), Tag = tag, OpenBeforeTag = Rows.Count,
            Waits = Waits?.Where(w => Rows.Any(r => r.Id == w.Id && Tagged(r.What, tag))).ToArray(),
        };

    /// <summary>
    /// The lead, 3 Nov ("one product owner, tag-filtered board"): <c>kor start --part board --tag T</c> with NO --owner -
    /// every OPEN row of ANY owner tagged T (<see cref="Tagged"/>), and nothing else: no owner list and no count of anyone's
    /// other rows, so a session behind a confidentiality wall never reads another owner's name from the board part (Owners
    /// is empty; <see cref="BoardRender.Rows"/> names no owner when it is). One board read (vw_Board holds only the rows
    /// still to do), ORDER BY What then Id; CHARINDEX narrows it in SQL, <see cref="Tagged"/> decides. The selected rows'
    /// named wait targets share one additional state/date read on this connection.
    /// </summary>
    public static BoardState LoadTagged(BrainDb db, string tag) => LoadTagged(db, tag, null, null);

    public static BoardState LoadTagged(BrainDb db, string tag, Func<TimeSpan>? remaining, string? fromDir)
    {
        remaining ??= WaitBudget();
        var rows = new List<BoardRow>();
        using (var c = db.Command(
                   "SELECT Id, Owner, State, Flag, What, DoneWhen, CONVERT(nvarchar(30), DueLocal, 120) AS DueLocal, BlockedOn, Budget " +
                   "FROM oversight.vw_Board WHERE CHARINDEX(@t, What) > 0 ORDER BY What, Id", 120))
        {
            c.Parameters.Add("@t", SqlDbType.NVarChar, 200).Value = tag;
            using var r = c.ExecuteReader();
            while (r.Read())
                rows.Add(new BoardRow(r.GetInt32(0), S(r, 1), S(r, 2), S(r, 3), S(r, 4), S(r, 5), S(r, 6), S(r, 7), S(r, 8)));
        }
        return BoardWaits.Read(db, TagOnly(rows, tag), remaining, fromDir);
    }

    /// <summary>The tag-only board over these rows: the tagged ones kept, no owners, no count of the untagged.</summary>
    public static BoardState TagOnly(IEnumerable<BoardRow> rows, string tag) =>
        new BoardState(Array.Empty<string>(), rows.Where(r => Tagged(r.What, tag)).ToList(), false, Array.Empty<OwedRow>(), "live",
                       Array.Empty<GuardRow>(), "live") { Tag = tag };

    /// <summary>
    /// F6: each owner also brings its '&lt;owner&gt; helper' rows, added after the owners, once each; an owner already
    /// named '... helper' gets none. board_render.with_helpers.
    /// </summary>
    public static IReadOnlyList<string> WithHelpers(IEnumerable<string> owners)
    {
        var list = Distinct(owners);
        return Distinct(list.Concat(list.Where(o => !o.EndsWith(" helper", StringComparison.Ordinal)).Select(o => $"{o} helper")));
    }

    public static List<string> Distinct(IEnumerable<string> owners)
    {
        var out_ = new List<string>();
        foreach (var o in owners) if (!out_.Contains(o, StringComparer.Ordinal)) out_.Add(o);
        return out_;
    }

    /// <summary>
    /// ONE opportunities_app unit of work (the caller's, never committed - it only reads): the board rows for every owner
    /// (one read per owner, each ORDER BY What, as board_render), then - when Framework is one of the GIVEN owners - the
    /// owed mistakes and the guards' week, each its own read so one failing is said loudly without losing the board.
    /// Named wait targets are then read together, on this same unit of work.
    /// </summary>
    public static BoardState Load(BrainDb db, IReadOnlyList<string> givenOwners, bool withHelpers) =>
        Load(db, givenOwners, withHelpers, null, null);

    public static BoardState Load(BrainDb db, IReadOnlyList<string> givenOwners, bool withHelpers,
                                  Func<TimeSpan>? remaining, string? fromDir)
    {
        remaining ??= WaitBudget();
        var given = Distinct(givenOwners);
        var owedApplies = given.Contains(OwedLead, StringComparer.Ordinal);
        var owners = withHelpers ? WithHelpers(given) : given;
        var rows = new List<BoardRow>();
        foreach (var o in owners)
        {
            using var c = db.Command(
                "SELECT Id, Owner, State, Flag, What, DoneWhen, CONVERT(nvarchar(30), DueLocal, 120) AS DueLocal, BlockedOn, Budget " +
                "FROM oversight.vw_Board WHERE Owner = @o ORDER BY What", 120);
            c.Parameters.Add("@o", SqlDbType.NVarChar, 120).Value = o;
            using var r = c.ExecuteReader();
            while (r.Read())
                rows.Add(new BoardRow(r.GetInt32(0), S(r, 1), S(r, 2), S(r, 3), S(r, 4), S(r, 5), S(r, 6), S(r, 7), S(r, 8)));
        }
        IReadOnlyList<OwedRow> owed = Array.Empty<OwedRow>();
        IReadOnlyList<GuardRow> guards = Array.Empty<GuardRow>();
        string owedStatus = "live", guardsStatus = "live";
        if (owedApplies)
        {
            (owed, owedStatus) = Guarded(db, () =>
            {
                using var c = db.Command("SELECT Id, What, State, HoursOpen, Flag FROM oversight.vw_MistakeOwed ORDER BY HoursOpen DESC, Id", 120);
                using var r = c.ExecuteReader();
                var l = new List<OwedRow>();
                while (r.Read())
                    l.Add(new OwedRow(r.GetInt32(0), S(r, 1), S(r, 2), r.IsDBNull(3) ? null : Hours(r.GetDecimal(3)), S(r, 4)));
                return (IReadOnlyList<OwedRow>)l;
            });
            (guards, guardsStatus) = Guarded(db, () =>
            {
                using var c = db.Command("SELECT Guard, Refusals, JudgedWrong FROM oversight.vw_GuardWeek WHERE JudgedWrong > 0 " +
                                         "ORDER BY JudgedWrong DESC, Guard", 120);
                using var r = c.ExecuteReader();
                var l = new List<GuardRow>();
                while (r.Read()) l.Add(new GuardRow(S(r, 0), r.IsDBNull(1) ? null : r.GetInt32(1), r.IsDBNull(2) ? null : r.GetInt32(2)));
                return (IReadOnlyList<GuardRow>)l;
            });
        }
        return BoardWaits.Read(db, new BoardState(owners, rows, owedApplies, owed, owedStatus, guards, guardsStatus), remaining, fromDir);
    }

    private static Func<TimeSpan> WaitBudget()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        return () => StartPart.Deadline - TimeSpan.FromMilliseconds(250) - clock.Elapsed;
    }

    /// <summary>A read that may fail on its own: its rows, or none and "UNREADABLE: &lt;first line of the reason, 200&gt;".</summary>
    private static (IReadOnlyList<T>, string) Guarded<T>(BrainDb db, Func<IReadOnlyList<T>> read)
    {
        try { return (read(), "live"); }
        // as board_render.load_owed: ANY failure of this one read is said on its own line, never the whole board (review row 196)
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return (Array.Empty<T>(), "UNREADABLE: " + Reason(e));
        }
    }

    /// <summary>board_render's reason: the exception's first line, at most 200 characters.</summary>
    public static string Reason(Exception e)
    {
        var m = string.IsNullOrEmpty(e.Message) ? e.GetType().Name : e.Message;
        var first = m.Split('\n')[0].TrimEnd('\r');
        return PyText.Head(first, 200);
    }

    private static string? S(SqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    /// <summary>As Python reads it: FOR JSON writes the decimal's text and json.loads parses that text to a float.</summary>
    public static double Hours(decimal d) =>
        double.Parse(d.ToString(System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// board_render.py's rows, owed_block and guards_line (Framework tools/board_render.py, 2 Nov), with the kor full-board
/// command in COMPACT. Historical snapshots without Waits retain that golden text. Live reads add the two wait blocks
/// immediately below the board's source header; their full/compact forms participate in the existing width ladder.
/// The 9,900 budget, "None" for a missing value and hours in Python's <c>:g</c> remain board_render's.
/// Explicit pages pack whole rows before narrowing, with the prefix first and owed/guards/plans last. Unpaged calls
/// keep their old text. Does not prove hook wiring or SQL completeness. A single full row longer than a page cannot
/// stay whole at that width: it forces COMPACT; even width-zero rows or an oversized tail can exceed all wired pages.
/// </summary>
public static class BoardRender
{
    public const int OwedWhat = 160;
    public const int OwedMax = 3000;
    public const string Where = "KorStandards oversight.vw_Board";

    public static string FullBoardCommand(string module, IReadOnlyList<string> givenOwners, bool noHelpers, string? tag = null) =>
        givenOwners.Count == 0 && tag is not null
            ? $"C:/KOR-Operations/kor/kor.exe start --module \"{module}\" --part board --tag \"{tag}\" --text"   // tag-only: no owner
            : $"C:/KOR-Operations/kor/kor.exe start --module \"{module}\" --part board " +
              string.Join(" ", givenOwners.Select(o => $"--owner \"{o}\"")) + (noHelpers ? " --no-helpers" : "") +
              (tag is null ? "" : $" --tag \"{tag}\"") + " --text";

    /// <summary>
    /// The board part's cache name (StartCache.PathFor's part). Review row 311: the cache is what a late or unreadable board
    /// shows, so a tag-only board keeps a cache of its own - one keyed on "board" alone would serve the last owner-filtered
    /// render, owner names and all, through the confidentiality wall. The untagged board keeps "board" (unchanged).
    /// </summary>
    public static string CachePart(string? tag, bool tagOnly, IReadOnlyList<string>? plans = null) =>
        CachePart(tag, tagOnly, plans, null, 1);

    public static string CachePart(string? tag, bool tagOnly, IReadOnlyList<string>? plans, int? page, int pages)
    {
        var part = tag is null ? "board" : tagOnly ? $"board-tagonly-{tag}" : $"board-owners-tag-{tag}";
        if (plans is { Count: > 0 })
        {
            // JSON preserves order and boundaries; the digest survives StartCache's filename sanitizing intact.
            var bytes = System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(plans));
            part += "-plans-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        }
        return page is null ? part : part + $"-page{page}of{pages}";
    }

    /// <summary>
    /// What a late or unreadable board tells the session to do by hand. Tag-only (review row 311): the TAGGED rows only -
    /// never "read vw_Board", which is every owner's rows.
    /// </summary>
    public static string ByHand(string? tag, bool tagOnly, string fullBoardCommand) =>
        tagOnly && tag is not null
            ? $"read the rows tagged [{tag}] by hand: {fullBoardCommand}, or (oq.py) SELECT Id, State, What, DoneWhen, Budget " +
              $"FROM oversight.vw_Board WHERE What LIKE N'[[]was {tag.Replace("'", "''")}]%' OR CHARINDEX(N'[{tag.Replace("'", "''")}]', What) > 0"
            : "read the board by hand (Operations tools/SqlQuery/oq.py: oversight.vw_Board)";

    /// <summary>The whole board part: wait blocks and rows, then the owed/guards/plan tail, which keeps its room.</summary>
    public static string Render(BoardState s, DateTime now, int? budget, string fullBoardCommand, int? page = null, int pages = 1,
                                bool warn = false)
    {
        string? tail = null;
        if (s.OwedApplies)
        {
            tail = OwedBlock(s.Owed, s.OwedStatus);
            var g = GuardsLine(s.Guards, s.GuardsStatus);
            tail = g is not null ? tail + "\n" + g : tail;
        }
        if (s.PlanLines.Count > 0)
            tail = (tail is null ? "" : tail + "\n") + string.Join("\n", s.PlanLines);
        var text = Rows(s.Owners, s.Rows, "live", budget, tail, now, fullBoardCommand, s.Tag, s.OpenBeforeTag, s.Waits, page, pages);
        return warn ? StartRender.NearFull(text, "board", page ?? 1, pages, budget,
            text.Contains("\nCOMPACT (", StringComparison.Ordinal) || text.Contains("board continues past page", StringComparison.Ordinal)) : text;
    }

    public static string Rows(IReadOnlyList<string> owners, IReadOnlyList<BoardRow> rows, string status, int? budget, string? tail,
                              DateTime now, string fullBoardCommand, string? tag = null, int openBeforeTag = 0,
                              IReadOnlyList<BoardWait>? waits = null, int? page = null, int pages = 1)
    {
        if (page is not null && (page < 1 || pages < page)) throw new ArgumentException($"--page {page} is not within 1..{pages}");
        if (page is null && !string.IsNullOrEmpty(tail))
        {
            var head = Rows(owners, rows, status, budget is null ? null : budget - PyText.Len(tail) - 1, null, now, fullBoardCommand,
                            tag, openBeforeTag, waits);
            return head + "\n" + tail;
        }
        var stamp = now.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var multi = owners.Count > 1;
        // tag-only (no owners): the head line names the tag and the count of tagged rows, and NOTHING about any owner
        var headLine = owners.Count == 0 && tag is not null
            ? $"THE BOARD (source of truth) - {Where}, the open rows tagged [{tag}] (What starting \"[was {tag}]\" or holding " +
              $"\"[{tag}]\"): {rows.Count}, read {stamp}. A new row for this work carries [{tag}] in What."
            : multi
            ? $"THE BOARD (source of truth) - {Where}, Owners " + string.Join(", ", owners.Select(o => $"'{o}'")) +
              $" (every one of them this lead's), read {stamp}"
            : $"THE BOARD (source of truth) - {Where}, Owner '{owners[0]}', read {stamp}";
        // --tag: said in the head line, with the owners' full count, so the filtered list is never read as the whole product
        if (tag is not null && owners.Count > 0)
            headLine += $" - FILTERED to the rows tagged [{tag}] (What starting \"[was {tag}]\" or holding \"[{tag}]\"): " +
                        $"{rows.Count} of the {openBeforeTag} open row(s) of " + (multi ? "these owners" : "this owner") +
                        "; the rest are the same product's, on the unfiltered board";
        if (status != "live")
            headLine = $"!! BOARD {status} !! Read the board by hand (oq.py) before any work.\n" + headLine;
        List<string> Prefix(bool compact)
        {
            var prefix = new List<string> { headLine };
            if (waits is not null) prefix.Add(BoardWaits.Render(waits, compact));
            prefix.Add(
            $"{rows.Count} open row(s). THE GOAL IS NONE (Ian, 2 Nov): this is YOUR board - add every new item as a row, " +
            "cross a row off (done, with evidence) the moment it is finished, and change a row on the board, never " +
            "only in chat. A new row needs What (goal), DoneWhen and Budget (time, runs, what it may read) - the " +
            "board refuses one without a Budget (F2, 2 Nov).");
            if (multi)
                prefix.Add("Per owner: " + string.Join("; ", owners.Select(o => $"'{o}' {rows.Count(r => r.Owner == o)}")));
            return prefix;
        }
        // Both full and compact prefixes participate in the width ladder's budget, as the tail does above.
        var lines = Prefix(compact: false);
        var entries = new List<string>();
        foreach (var r in rows)
        {
            var flag = PyText.Truthy(r.Flag) ? $" {r.Flag}" : "";
            var who = multi ? $" (Owner: {(PyText.Truthy(r.Owner) ? r.Owner : "?")})" : "";
            var entry = new List<string> { $"- row {r.Id} [{PyText.Str(r.State)}{flag}]{who} {PyText.Str(r.What)}",
                $"    done when: {PyText.Str(r.DoneWhen)}" };
            if (PyText.Truthy(r.Budget)) entry.Add($"    budget: {r.Budget}");
            if (PyText.Truthy(r.BlockedOn)) entry.Add($"    blocked on: {r.BlockedOn}");
            if (PyText.Truthy(r.DueLocal)) entry.Add($"    due: {r.DueLocal}");
            entries.Add(string.Join("\n", entry));
        }
        lines.AddRange(entries);
        var full = string.Join("\n", lines);
        string CompactRow(BoardRow r, int width)
        {
            var flag = PyText.Truthy(r.Flag) ? $" {r.Flag}" : "";
            var who = multi ? $" (Owner: {(PyText.Truthy(r.Owner) ? r.Owner : "?")})" : "";
            var what = r.What ?? "";
            what = PyText.Len(what) <= width ? what : PyText.RStrip(PyText.Head(what, width)) + "...";
            return PyText.RStrip($"- row {r.Id} [{PyText.Str(r.State)}{flag}]{who} {what}");
        }
        if (page is { } requested)
        {
            var limit = budget ?? StartRender.HookBudget;
            // One declared page retains the established ladder and wording, with only the required page suffix added.
            if (pages == 1)
            {
                var single = Rows(owners, rows, status, limit, tail, now, fullBoardCommand, tag, openBeforeTag, waits);
                // Reserve the warning and suffix before the row ladder, so appending them cannot cut the tail.
                if (single.Length + 400 > limit)
                    single = Rows(owners, rows, status, limit - 400, tail, now, fullBoardCommand, tag, openBeforeTag, waits);
                var first = single.Split('\n').ToList();
                var header = status == "live" ? 0 : 1;
                first[header] += " - page 1 of 1";
                return string.Join("\n", first);
            }
            // Head room also leaves space for a last-wired-page warning without splitting its final row.
            var cap = limit - 400;
            var label = owners.Count == 0 && tag is not null ? $"the open rows tagged [{tag}]"
                : (multi ? "Owners " + string.Join(", ", owners.Select(o => $"'{o}'")) : $"Owner '{owners[0]}'") +
                  (tag is null ? "" : $" - FILTERED to the rows tagged [{tag}]");
            var statusLine = status == "live" ? "" : $"!! BOARD {status} !! Read the board by hand (oq.py) before any work.\n";
            string Continued(int n, int count) => statusLine + $"THE BOARD (continued), page {n} of {count} - {label}";
            (List<List<string>> Pages, bool Oversized) Pack(int width)
            {
                var compact = width != int.MaxValue;
                var compactLine = $"COMPACT ({PyText.Len(full)} chars would not fit {pages} session-start pages): done-when, blocked-on and due " +
                    $"are left out and titles cut to {width} chars. The full board: {fullBoardCommand}";
                var packed = new List<List<string>> { Prefix(compact) };
                if (compact) packed[0].Add(compactLine);
                var current = packed[0];
                var length = string.Join("\n", current).Length;
                var oversized = length > cap;
                void Add(string block)
                {
                    if (length + 1 + block.Length > cap)
                    {
                        current = new List<string> { Continued(packed.Count + 1, pages) };
                        if (compact) current.Add(compactLine);
                        packed.Add(current);
                        length = string.Join("\n", current).Length;
                    }
                    current.Add(block);
                    length += 1 + block.Length;
                    if (length > cap) oversized = true;
                }
                foreach (var entry in compact ? rows.Select(r => CompactRow(r, width)) : entries) Add(entry);
                if (!string.IsNullOrEmpty(tail)) Add(tail);
                return (packed, oversized);
            }
            var packed = Pack(int.MaxValue);
            foreach (var width in new[] { 160, 120, 90, 60, 40, 20, 0 })
            {
                if (packed.Pages.Count <= pages && !packed.Oversized) break;
                packed = Pack(width);
            }
            if (requested > packed.Pages.Count) return "";
            var shown = Math.Min(pages, packed.Pages.Count);
            var blocks = packed.Pages[requested - 1];
            if (requested == 1) blocks[0] += $" - page 1 of {shown}";
            else blocks[0] = Continued(requested, shown);
            if (requested == pages && packed.Pages.Count > pages)
            {
                // The width-zero floor itself exceeds the wired pages. Keep the tail and explicitly name the loss.
                var note = $"... [board continues past page {pages} of the session start - {fullBoardCommand}]";
                var end = string.IsNullOrEmpty(tail) ? note : tail + "\n" + note;
                while (blocks.Count > 1 && string.Join("\n", blocks).Length + 1 + end.Length > cap) blocks.RemoveAt(blocks.Count - 1);
                blocks.Add(end);
            }
            return string.Join("\n", blocks);
        }
        if (budget is null || PyText.Len(full) <= budget) return full;
        var text = full;
        foreach (var width in new[] { 160, 120, 90, 60, 40, 20, 0 })
        {
            var shortLines = Prefix(compact: true);
            shortLines.Add($"COMPACT ({PyText.Len(full)} chars would not fit the session-start limit): done-when, blocked-on and due " +
                           $"are left out and titles cut to {width} chars. The full board: {fullBoardCommand}");
            foreach (var r in rows)
            {
                shortLines.Add(CompactRow(r, width));
            }
            text = string.Join("\n", shortLines);
            if (PyText.Len(text) <= budget) break;
        }
        return text;   // at width 0 every row is still listed, even if that alone is over the budget
    }

    public static string OwedBlock(IReadOnlyList<OwedRow> rows, string status)
    {
        if (status != "live")
            return $"!! IAN-CAUGHT MISTAKES OWED: {status} !! Read oversight.vw_MistakeOwed by hand (oq.py) - " +
                   "every Ian-caught mistake needs a mechanical mitigation within a day.";
        if (rows.Count == 0)
            return "IAN-CAUGHT MISTAKES OWED: 0 - every mistake Ian caught has a mitigation recorded done.";
        var hours = rows.Select(r => r.HoursOpen ?? 0.0).ToList();
        var lines = new List<string>
        {
            $"IAN-CAUGHT MISTAKES OWED: {rows.Count} (oldest {PyText.G(hours.Max())} hours) - each needs a mechanical mitigation " +
            "(hook, check, guard) with MitigationRef set and State 'done' within 24 h; Framework owns making it happen.",
        };
        var size = PyText.Len(lines[0]);
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var h = hours[i];
            var what = PyText.Squash(r.What ?? "");
            what = PyText.Len(what) <= OwedWhat ? what : PyText.RStrip(PyText.Head(what, OwedWhat)) + "...";
            var flag = h > 24 ? $"OVERDUE {PyText.G(h)} h" : $"{PyText.G(h)} h";
            var line = $"- mistake {r.Id} [{flag}, {PyText.Str(r.State)}] {what}";
            if (size + 1 + PyText.Len(line) + 120 > OwedMax)
            {
                lines.Add($"... +{rows.Count - i} more - SELECT Id, HoursOpen, What FROM oversight.vw_MistakeOwed (oq.py)");
                break;
            }
            lines.Add(line);
            size += 1 + PyText.Len(line);
        }
        return string.Join("\n", lines);
    }

    public static string? GuardsLine(IReadOnlyList<GuardRow> rows, string status)
    {
        if (status != "live") return $"!! GUARDS (7 days): {status} !! python -I tools/guard_log.py week";
        if (rows.Count == 0) return null;
        return "GUARDS (7 days): " + string.Join(", ", rows.Select(r => $"{PyText.Str(r.Guard)} {PyText.Str(r.Refusals)}/{PyText.Str(r.JudgedWrong)}"))
               + " (refusals/judged wrong; HOW-WE-BUILD 7: fix or trim a guard that costs more than it catches). "
               + "python -I tools/guard_log.py week | recent | judge <id> right|wrong";
    }
}
