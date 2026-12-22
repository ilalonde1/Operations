using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.PlanReview;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// SENDMESSAGE MODE (10 Nov, mistakes 32, 33, 34 - times and a run id written to another session without reading them): a
/// message is refused when (a) its text carries a clock time later than now (message reading: bare = today, order words,
/// an undated time more than 2 h ahead read as yesterday's) or (b) it carries a commit / run id (7-40 lowercase hex, a digit
/// and a letter a-f, standing alone; or a 4-6 character stub before '...' / '…') that appears NOWHERE in what this session was
/// GIVEN: the user, attachment and system lines of its own transcript (the transcript the hook payload names) and, when the hook fires
/// inside a subagent (agent_id), that subagent's own transcript (&lt;session&gt;/subagents/agent-&lt;id&gt;.jsonl) - never a
/// sibling's. Its own assistant text does not count. The transcript is read only when the message holds a candidate id.
/// NOT CAUGHT: a wrong PAST time; a real id attached to the wrong thing; an uppercase or short id without '...'; a transcript
/// that cannot be read (the id check is skipped - fail open). SAME-CLASS MISS: an id a subagent read on a hook that carried no
/// agent_id is refused (wrongly).
/// W7 (Framework lanes/2026-11-19/PLAN-W1-W9-CHECKS.md check 5): an UPDATE setting State to 'done' on a Framework / Framework
/// helper row whose What names a guard, gate or hook is refused unless the row's Evidence (stored, or written by the same
/// command) cites "GuardRefusal #N" that exists from a live session (Session set, Guard not zz-test). Reads the rows the
/// UPDATE's own WHERE selects in a read-only, rolled-back unit of work; a board that cannot be read REFUSES. DOES NOT CHECK that
/// the cited refusal is this control's; a close by INSERT or the alias form. SAME-CLASS MISS: a What that never says
/// guard/gate/hook.
/// </summary>
public static partial class BoardTimeGuard
{
    private static readonly Regex HexId = new(@"(?<![0-9A-Za-z_])[0-9a-f]{7,40}(?![0-9A-Za-z_])|(?<![0-9A-Za-z_])[0-9a-f]{4,6}(?=\.\.\.|…)", C, T);
    private static readonly Regex AgentIdRe = new(@"\A[A-Za-z0-9_-]{1,64}\z", C, T);

    /// <summary>The sending subagent's own transcript when the hook fired inside one (Claude Code puts agent_id in the hook
    /// input then; the payload's transcript stays the main session's). Null when there is none.</summary>
    public static string? SenderTranscript(string? transcriptPath, string? agentId)
    {
        if (string.IsNullOrEmpty(transcriptPath) || string.IsNullOrEmpty(agentId) || !AgentIdRe.IsMatch(agentId)) return null;
        var dot = transcriptPath.LastIndexOf('.');
        var sep = Math.Max(transcriptPath.LastIndexOf('/'), transcriptPath.LastIndexOf('\\'));
        var stem = dot > sep + 1 ? transcriptPath[..dot] : transcriptPath;   // os.path.splitext
        var p = Path.Combine(stem, "subagents", $"agent-{agentId}.jsonl");
        return File.Exists(p) ? p : null;
    }

    /// <summary>The text this session was GIVEN: the user, attachment and system lines of the main transcript and the sending
    /// subagent's own. <paramref name="until"/> (ISO UTC, replay only) skips lines stamped later. Null when the main transcript
    /// cannot be read; an unreadable subagent file adds nothing.</summary>
    public static string? GivenText(string? transcriptPath, string? agentId = null, string? until = null)
    {
        if (string.IsNullOrEmpty(transcriptPath)) return null;
        var parts = new StringBuilder();
        var paths = new List<string> { transcriptPath };
        if (SenderTranscript(transcriptPath, agentId) is { } sub) paths.Add(sub);
        foreach (var path in paths)
        {
            IEnumerable<string> lines;
            try { lines = File.ReadLines(path, new UTF8Encoding(false, false)).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                if (path == transcriptPath) return null;
                continue;
            }
            foreach (var line in lines)
            {
                JsonElement obj;
                try { using var doc = JsonDocument.Parse(line); obj = doc.RootElement.Clone(); }
                catch (JsonException) { continue; }
                if (obj.ValueKind != JsonValueKind.Object) throw new FormatException("a transcript line is not an object");   // the Python's AttributeError
                if (until is not null)
                {
                    var ts = obj.TryGetProperty("timestamp", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
                    if (string.CompareOrdinal(ts, until) > 0) continue;
                }
                var type = obj.TryGetProperty("type", out var ty) && ty.ValueKind == JsonValueKind.String ? ty.GetString() : null;
                if (type is "user" or "attachment" or "system") parts.Append(line).Append('\n');
            }
        }
        return parts.ToString();
    }

    private static readonly Regex HasDigit = new("[0-9]", C, T);
    private static readonly Regex HasHexLetter = new("[a-f]", C, T);

    /// <summary>The candidate ids of a message: hex runs with a digit and a letter, each once, in order.</summary>
    private static List<string> CandidateIds(string? message)
    {
        var output = new List<string>();
        foreach (Match m in HexId.Matches(message ?? ""))
            if (HasDigit.IsMatch(m.Value) && HasHexLetter.IsMatch(m.Value) && !output.Contains(m.Value)) output.Add(m.Value);
        return output;
    }

    /// <summary>Hex ids in the message (7-40 chars, a digit and a letter) that the given text does not contain.</summary>
    public static List<string> UnreadIds(string? message, string given) =>
        CandidateIds(message).Where(t => !given.Contains(t, StringComparison.Ordinal)).ToList();

    /// <summary>The SendMessage refusal, or null.</summary>
    public static string? JudgeMessage(string? message, DateTime now, string? transcriptPath = null, string? agentId = null, string? until = null)
    {
        var bad = LaterThan(message ?? "", now, message: true);
        var reasons = new List<string>();
        if (bad.Count > 0) reasons.Add($"it carries a time that has not happened yet - {Listed(bad)}; now is {Hm(now)}");
        if (CandidateIds(message).Count > 0 && GivenText(transcriptPath, agentId, until) is { } given)
        {
            var ids = UnreadIds(message, given);
            if (ids.Count > 0)
                reasons.Add("it carries an id this session was never given (no user turn or tool result holds it): " + string.Join(", ", ids.Select(t => $"'{t}'")));
        }
        if (reasons.Count == 0) return null;
        return "BOARD TIME GUARD, message mode (mistakes 32, 33, 34): this SendMessage is refused because " + string.Join("; and ", reasons) +
               ". Read the clock (`date`) or the id (git log, the run's output) in a tool call first and copy it from that output. " +
               "A time announced as ahead ('next', 'due', 'resets') or quoted passes.";
    }

    // ---- W7 -----------------------------------------------------------------------------------------------------------------

    private static readonly Regex CloseRe = new(@"\bState\s*=\s*N?'done'", I, T);
    private static readonly Regex WhereRe = new(@"\bWHERE\b(?<w>[^;""\n]*)", I, T);
    private static readonly Regex ControlRe = new(@"\b(?:guards?|gates?|hooks?)\b", I, T);
    private static readonly Regex RefusalIdRe = new(@"\bGuardRefusal\s*#?\s*(\d+)", I, T);
    private static readonly Regex SqlLiteral = new("'(?:[^']|'')*'", C, T);
    private static readonly string[] ControlOwners = { "Framework", "Framework helper" };

    /// <summary>Rows of a SELECT against the board: each row a column -> value map (Id an int, text a string, NULL null).</summary>
    public delegate IReadOnlyList<IReadOnlyDictionary<string, object?>> BoardReader(string select);

    /// <summary>The live board reader: the SELECT in a read-only unit of work (rolled back) as the Board login, 3 s to connect.</summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> ReadBoard(string select) => ReadBoard(select, 10);

    /// <summary><see cref="ReadBoard(string)"/> with its own command timeout (the audit reads every closed row: 120 s).</summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> ReadBoard(string select, int commandTimeoutSeconds)
    {
        using var db = BrainDb.OpenRead(KorStandardsConnection.Login.Board, snapshot: false, connectTimeoutSeconds: commandTimeoutSeconds > 10 ? 15 : 3);
        return ReadRows(db, select, commandTimeoutSeconds);
    }

    /// <summary>The SELECT's rows on an open connection (its transaction: a test's rolled-back rows are seen). Row 10474's R5 reads the
    /// caller's board through it.</summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> ReadRows(BrainDb db, string select, int commandTimeoutSeconds = 10)
    {
        using var c = db.Command(select, commandTimeoutSeconds);
        using var r = c.ExecuteReader();
        var rows = new List<IReadOnlyDictionary<string, object?>>();
        while (r.Read())
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (var i = 0; i < r.FieldCount; i++) row[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }

    private static string? Text(IReadOnlyDictionary<string, object?> row, string name) => row.TryGetValue(name, out var v) ? v?.ToString() : null;

    /// <summary>None (allow) or the W7 refusal for an UPDATE that sets a Framework control row to done without a real refusal.</summary>
    public static string? JudgeClose(string? command, BoardReader board, string? cwd = null)
    {
        command ??= "";
        var update = UpdateRe.Match(command);
        if (!update.Success || !CloseRe.IsMatch(command)) return null;
        var tail = command[(update.Index + update.Length)..];
        // 16609 (step 3b): the WHERE is found outside string literals; the literals' text is blanked (quotes kept) to find the
        // clause and its end; the clause itself is taken from the original text.
        var masked = SqlLiteral.Replace(tail, q => "'" + new string(' ', q.Length - 2) + "'");
        var m = WhereRe.Match(masked);
        if (!m.Success || Py.Strip(m.Groups["w"].Value).Length == 0)
        {
            // review 5170: an unbalanced quote (a shell apostrophe) can blank the real WHERE; then judge the unmasked text
            m = WhereRe.Match(tail);
        }
        if (!m.Success || Py.Strip(m.Groups["w"].Value).Length == 0) return null;   // no WHERE: not a single-row close
        var where = Py.Strip(tail.Substring(m.Groups["w"].Index, m.Groups["w"].Length));
        var cited = new SortedSet<int>();
        HashSet<int> real = new();
        List<IReadOnlyDictionary<string, object?>> controls;
        try
        {
            var rows = board($"SELECT Id, Owner, What, Evidence FROM oversight.Commitment WHERE ({where})");
            controls = rows.Where(r => ControlOwners.Contains(Text(r, "Owner")) && ControlRe.IsMatch(Text(r, "What") ?? "")).ToList();
            if (controls.Count == 0) return null;
            var added = string.Join(" ", EvidenceTexts(command, cwd));
            foreach (var r in controls)
                foreach (Match id in RefusalIdRe.Matches((Text(r, "Evidence") ?? "") + " " + added))
                    if (int.TryParse(id.Groups[1].Value, out var n)) cited.Add(n);
            if (cited.Count > 0)
            {
                var ids = string.Join(",", cited);
                real = board($"SELECT Id FROM oversight.GuardRefusal WHERE Id IN ({ids}) AND [Session] IS NOT NULL AND Guard NOT LIKE N'zz-test%'")
                    .Select(r => Convert.ToInt32(r["Id"], System.Globalization.CultureInfo.InvariantCulture)).ToHashSet();
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)   // the hook fails open on an exception; this check must not
        {
            return $"W7 CLOSE GUARD: this command sets a board row to done and the rows it selects could not be read to check it ({e.GetType().Name}: " +
                   $"the board, or a WHERE this guard cut wrongly - WHERE ({(where.Length > 80 ? where[..80] : where)})). Write the close as its own " +
                   "one-line UPDATE ... WHERE Id = N; a control row closes only on a real refusal it can see.";
        }
        if (real.Count > 0) return null;
        var rowIds = string.Join(", ", controls.Select(r => Text(r, "Id")));
        return $"W7 CLOSE GUARD (Framework lanes/2026-11-19/PLAN-W1-W9-CHECKS.md check 5): row(s) {rowIds} name a guard, gate or hook, and a " +
               "control is done only when it has FIRED on a real session - 18 Nov, F1-F7 stood done while 0 of 208 controls were enforced. " +
               "Put 'GuardRefusal #N' in the Evidence: a refusal it made in a live session (python -I tools/guard_log.py recent --guard <name>)." +
               (cited.Count > 0 ? $" Cited [{string.Join(", ", cited)}], none of them a live refusal in oversight.GuardRefusal." : "");
    }
}
