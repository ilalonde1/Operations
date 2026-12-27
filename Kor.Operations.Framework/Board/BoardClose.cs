using System.Globalization;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.Board;

/// <summary>
/// D9 rule 3 (Ian 26 Dec #164099: "done means a pointer a machine checks", building on the proof-to-close work, which was
/// parked as overbuild - #141059, #141060 - and is NOT rebuilt here: no migration, no prove verb, no event kind). Two parts,
/// one file, shared by kor enforce and kor plan-review:
/// THE CLOSE DETECTOR (<see cref="InSql"/>, <see cref="InCommand"/>): a board write that sets oversight.Commitment.State to
/// 'done' or 'dropped' - UPDATE [db.]oversight.Commitment SET, the alias form (UPDATE a SET ... FROM|JOIN oversight.Commitment
/// a), MERGE ... oversight.Commitment ... UPDATE SET - read on <see cref="SqlText.Neutralise"/>'s copy, so "State='done'"
/// quoted INSIDE an Evidence literal or a comment is data, never a close; an N'' prefix or [State] / a.State is read. In a
/// command also: lane_row.py report N --state done, and kor_task.py accept N.
/// THE POINTER CHECK (<see cref="Judge"/>): a close to 'done' is refused unless its Evidence names at least one pointer of a
/// checkable kind that RESOLVES, and every pointer it names exists. Kinds: a git commit (hex 7-40 with a digit and a letter
/// a-f, only when LABELLED - commit(s), sha(s), branch, repo, HEAD, origin, develop, main, a KOR repo's name, or a version
/// 'N.N.N+' straight before it - in its clause, or continuing a list of such shas; never straight after session,
/// transcript, subagent, agent, seed or 'replay of'), looked up in the repo named in its clause first, then every KOR
/// checkout beside it and the fs01 bare repos; a brain record (#N, record N): it must be LIVE (current or stale, not
/// retired, not superseded) when used as proof, and need only exist when cited as history (a superseded/withdrawn/retired
/// word beside it, or its successor cited in the same Evidence); an oversight.Review row (review(s) [rows] N, kor_review
/// row N; lists and ranges); a board row (row(s) N); an oversight.GuardRefusal (GuardRefusal #N, as W7 reads it).
/// The Evidence judged is the text the close writes; a close that writes no Evidence text is judged on the row's stored
/// Evidence. Dropped rows and Evidence-only updates pass. A git, fs01 or SQL read that fails or times out is "could not
/// check", never "does not exist" - and (lead's ruling 27 Dec, rule 4) it never refuses: the close passes with a one-line warning naming it.
/// DOES NOT CHECK: that a pointer is about THIS row or proves its DoneWhen (kor plan-review's close review asks that); a
/// sha's labelled repo when it exists in another; an unlabelled hex; times (board_time does); an INSERT that creates a row
/// already done; a close through any other client (SSMS, sqlcmd -Q, kor.exe, a script that builds the SQL).
/// SAME-CLASS MISS: a close citing one real but unrelated commit passes ("Operations develop bf22e5c2" on any row).
/// </summary>
public static class BoardClose
{
    private static readonly TimeSpan T = TimeSpan.FromSeconds(2);
    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>One close: the route (sql, lane_row, kor_task), the state it sets, the row ids its WHERE pins (none when it
    /// pins none it can read), the Evidence text it writes (empty = it writes none) and where it starts in its text.</summary>
    public sealed record Close(string Route, string State, IReadOnlyList<int> Rows, IReadOnlyList<string> Evidence, int At);

    private const string Target = @"(?:\[?\w+\]?\.)?\[?oversight\]?\.\[?Commitment\]?";
    private static readonly Regex UpdateDirect = new(@"\bUPDATE\s+(?:TOP\s*\(\s*\d+\s*\)\s*(?:PERCENT\s+)?)?" + Target + @"\s+(?:WITH\s*\([^)]*\)\s*)?SET\b", I, T);
    private static readonly Regex UpdateAlias = new(@"\bUPDATE\s+(?:TOP\s*\(\s*\d+\s*\)\s*)?\[?(?<a>\w+)\]?\s+SET\b", I, T);
    private const string FromAlias = @"\b(?:FROM|JOIN)\s+" + Target + @"\s+(?:AS\s+)?\[?{0}\]?(?!\w)";
    private static readonly Regex MergeRe = new(@"\bMERGE\s+(?:TOP\s*\(\s*\d+\s*\)\s*)?(?:INTO\s+)?" + Target + @"(?!\w)", I, T);
    private static readonly Regex MergeSet = new(@"\bUPDATE\s+SET\b", I, T);
    private static readonly Regex StateAssign = new(@"(?<![\w.\]])(?:\[?\w+\]?\.)?\[?State\]?\s*=\s*N?'", I, T);
    private static readonly Regex ClauseEnd = new(@"\b(?:WHERE|FROM|WHEN|OUTPUT|UPDATE|SELECT|INSERT|DELETE|MERGE|GO|COMMIT|IF|BEGIN|END|OPTION)\b|;", I, T);
    private static readonly Regex WhereEnd = new(@";|\b(?:UPDATE|SELECT|INSERT|DELETE|MERGE|GO|COMMIT|IF|BEGIN|END|ROLLBACK|THROW|DECLARE|SET)\b", I, T);
    private static readonly Regex IdEq = new(@"(?<![\w.])(?:\[?\w+\]?\.)?\[?Id\]?\s*=\s*(\d{1,9})\b", I, T);
    private static readonly Regex IdIn = new(@"(?<![\w.])(?:\[?\w+\]?\.)?\[?Id\]?\s+IN\s*\(\s*(\d{1,9}(?:\s*,\s*\d{1,9})*)\s*\)", I, T);
    private static readonly Regex LaneRowRe = new(@"\blane_row\.py\b[^\n;&|]*?\breport\s+(?<row>\d{1,9})\b(?<rest>[^\n]*)", I, T);
    private static readonly Regex StateDoneArg = new(@"--state(?:\s+|=)[""']?(?<s>done|dropped)\b", I, T);
    private static readonly Regex KorTaskAccept = new(@"\bkor_task\.py\b[^\n;&|]*?\baccept\s+(?<row>\d{1,9})\b", I, T);

    /// <summary>Every close in a SQL text, in order (the shared detector; kor plan-review's close review uses it too).</summary>
    public static List<Close> InSql(string? sql)
    {
        var found = new List<Close>();
        if (string.IsNullOrEmpty(sql) || sql.IndexOf("commitment", StringComparison.OrdinalIgnoreCase) < 0) return found;
        var n = SqlText.Neutralise(sql).Neutral;
        var sets = new List<(int Update, int Set)>();
        foreach (Match m in UpdateDirect.Matches(n)) sets.Add((m.Index, m.Index + m.Length));
        foreach (Match m in UpdateAlias.Matches(n))
        {
            var a = m.Groups["a"].Value;
            if (a.Equals("oversight", StringComparison.OrdinalIgnoreCase) || a.Equals("Commitment", StringComparison.OrdinalIgnoreCase)
                || a.Equals("TOP", StringComparison.OrdinalIgnoreCase)) continue;
            var stmtEnd = StatementEnd(n, m.Index + m.Length);
            if (Regex.IsMatch(n[(m.Index + m.Length)..stmtEnd], string.Format(CultureInfo.InvariantCulture, FromAlias, Regex.Escape(a)), I, T))
                sets.Add((m.Index, m.Index + m.Length));
        }
        foreach (Match m in MergeRe.Matches(n))
        {
            var stmtEnd = StatementEnd(n, m.Index + m.Length);
            foreach (Match u in MergeSet.Matches(n[..stmtEnd], m.Index + m.Length)) sets.Add((m.Index, u.Index + u.Length));
        }
        foreach (var (update, set) in sets.Distinct().OrderBy(s => s.Set))
        {
            var end = ClauseEndAt(n, set);
            string? state = null;
            foreach (Match s in StateAssign.Matches(n[..end], set))
            {
                var open = s.Index + s.Length - 1;
                var close = n.IndexOf('\'', open + 1);
                if (close < 0) continue;
                var value = sql[(open + 1)..close].Trim().ToLowerInvariant();
                if (value is "done" or "dropped") state = value;
            }
            if (state is null) continue;
            var rows = RowsOf(n, end);
            // the Evidence this statement writes: the board time guard's own reader, given this statement alone
            var statement = "UPDATE oversight.Commitment SET " + sql[set..end];
            found.Add(new Close("sql", state, rows, BoardTimeGuard.EvidenceTexts(statement).Where(e => e.Trim().Length > 1 || e.Trim().Any(char.IsLetterOrDigit)).ToList(), update));
        }
        return found;
    }

    /// <summary>True when the SQL text closes a board row (done or dropped).</summary>
    public static bool IsClose(string? sql) => InSql(sql).Count > 0;

    private static int StatementEnd(string n, int from)
    {
        var semi = n.IndexOf(';', from);
        var go = Regex.Match(n[from..], @"^\s*GO\s*$", RegexOptions.Multiline | I, T);
        var ends = new[] { semi, go.Success ? from + go.Index : -1 }.Where(x => x >= 0).ToList();
        return ends.Count == 0 ? n.Length : ends.Min();
    }

    /// <summary>The SET clause's end: the first clause keyword or ';' at bracket depth 0 (literals are already blanked).</summary>
    private static int ClauseEndAt(string n, int from)
    {
        var depth = 0;
        for (var i = from; i < n.Length; i++)
        {
            var c = n[i];
            if (c == '(') depth++;
            else if (c == ')') depth = Math.Max(0, depth - 1);
            else if (depth == 0 && (c == ';' || (char.IsLetter(c) && (i == 0 || !(char.IsLetterOrDigit(n[i - 1]) || n[i - 1] is '_' or '.' or '@' or '['))))
                && ClauseEnd.Match(n, i) is { Success: true } m && m.Index == i)
                return i;
        }
        return n.Length;
    }

    /// <summary>The Id = N / Id IN (...) pins of the WHERE right after a SET clause (none when there is no WHERE there).</summary>
    private static List<int> RowsOf(string n, int end)
    {
        var w = Regex.Match(n[end..], @"\A\s*(?:FROM\s+[^;]*?)?\bWHERE\b", I | RegexOptions.Singleline, T);
        if (!w.Success) return new List<int>();
        var from = end + w.Index + w.Length;
        var stop = WhereEnd.Match(n, from) is { Success: true } e ? e.Index : n.Length;
        var where = n[from..stop];
        var rows = new List<int>();
        foreach (Match m in IdEq.Matches(where)) rows.Add(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
        foreach (Match m in IdIn.Matches(where))
            rows.AddRange(m.Groups[1].Value.Split(',').Select(x => int.Parse(x.Trim(), CultureInfo.InvariantCulture)));
        return rows.Distinct().ToList();
    }

    /// <summary>Every close a Bash / PowerShell command makes: inline SQL in its text, each oq.py -i file it runs (read by
    /// <paramref name="oq"/>, default <see cref="BoardTimeGuard.OqSqlTexts"/> - the resolver kor plan-review uses), lane_row.py
    /// report --state done|dropped (its --evidence / --evidence-file), and kor_task.py accept N (judged on the stored Evidence).</summary>
    public static List<Close> InCommand(string? command, string? cwd = null, Func<string, string?, List<string>>? oq = null)
    {
        var found = new List<Close>();
        if (string.IsNullOrEmpty(command)) return found;
        var low = command.ToLowerInvariant();
        if (!new[] { "commitment", "lane_row", "kor_task", "oq.py", "oqwide.py" }.Any(w => low.Contains(w, StringComparison.Ordinal))) return found;
        found.AddRange(InSql(command));
        if (low.Contains("oq.py", StringComparison.Ordinal) || low.Contains("oqwide.py", StringComparison.Ordinal))
            foreach (var text in (oq ?? BoardTimeGuard.OqSqlTexts)(command, cwd)) found.AddRange(InSql(text));
        foreach (Match m in LaneRowRe.Matches(command))
        {
            if (StateDoneArg.Match(m.Groups["rest"].Value) is not { Success: true } s) continue;
            List<string> ev;
            try { ev = BoardTimeGuard.EvidenceTexts(command[m.Index..], cwd).Take(1).ToList(); }
            catch (BoardTimeGuard.Unreadable) { ev = new List<string>(); }   // board_time refuses an unreadable --evidence-file first
            found.Add(new Close("lane_row", s.Groups["s"].Value.ToLowerInvariant(), new[] { int.Parse(m.Groups["row"].Value, CultureInfo.InvariantCulture) }, ev, m.Index));
        }
        foreach (Match m in KorTaskAccept.Matches(command))
            found.Add(new Close("kor_task", "done", new[] { int.Parse(m.Groups["row"].Value, CultureInfo.InvariantCulture) }, Array.Empty<string>(), m.Index));
        return found;
    }

    // ---- pointers ---------------------------------------------------------------------------------------------------------

    public enum Kind { Commit, Record, Review, Row, Refusal }

    /// <summary>One pointer named in Evidence: its kind, id (a sha in lowercase, else the number), the repo its clause names
    /// (commits), whether it is cited as history (records), and the text it was read from.</summary>
    public sealed record Pointer(Kind Kind, string Id, string? Repo, bool History, string Token);

    /// <summary>The KOR repos a commit's clause may name (folder names beside the Operations checkout, fs01 bare repo names).</summary>
    public static readonly string[] Repos = { "Operations", "Framework", "KOR.Drafter", "KOR.RevitTools", "NetworkOps", "StandardDetails", "IanBrain",
                                              "KOR Inspections Bookings", "KOR Website" };

    private static readonly Regex Hex = new(@"(?<![0-9A-Za-z_./-])[0-9a-fA-F]{7,40}(?![0-9A-Za-z_-])", RegexOptions.CultureInvariant, T);
    private static readonly Regex Label = new(@"\b(?:commits?|shas?|branch(?:es)?|repos?|HEAD|origin(?:/[\w./-]+)?|develop|main|master|"
        + string.Join("|", Repos.Select(r => Regex.Escape(r).Replace(@"\ ", @"\s"))) + @")(?![\w])", I, T);
    private static readonly Regex Version = new(@"\d+\.\d+\.\d+\+\z", RegexOptions.CultureInvariant, T);
    private static readonly Regex NotASha = new(@"\b(?:sessions?|transcripts?|subagents?|agents?|seeds?|replay\s+of|of)\s*[:#]?\s*\z", I, T);
    private static readonly Regex ListGap = new(@"\A(?:\s*(?:\([^()\n]{0,80}\))?\s*(?:,|\+|/|&|\band\b)?)*\s*\z", I, T);
    private static readonly Regex RecordRe = new(@"(?<![\w#])(?:(?<w>GuardRefusals?|mistakes?|issues?|jobs?|tickets?|PR|rows?|reviews?)\s*)?#\s?(?<a>\d{3,7})(?:\s*[-–]\s*#?\s?(?<b>\d{3,7}))?\b|\brecords?\s+(?<a>\d{3,7})\b", I, T);
    private static readonly Regex ReviewRe = new(@"(?:\breviews?|\bkor_review)(?:\s+rows?)?\s+(?<list>\d{3,6}(?:\s*(?:-|–|/|,|\band\b)\s*\d{3,6})*)", I, T);
    private static readonly Regex RowRe = new(@"(?<!review\s|reviews\s|kor_review\s|GuardRefusal\s)\b(?:board\s+)?rows?\s+(?<list>\d{3,6}(?:\s*(?:-|–|/|,|\band\b)\s*\d{3,6})*)", I, T);
    private static readonly Regex RefusalRe = new(@"\bGuardRefusals?(?:\s+rows?)?\s*#?\s*(?<list>\d{3,7}(?:\s*(?:-|–|/|,|\band\b)\s*#?\d{3,7})*)", I, T);
    private static readonly Regex HistoryBefore = new(@"\b(?:superseded|supersedes|withdrawn|withdrew|retired|replaced|restated|restates|stale|old)\b[^.;\n]{0,25}\z", I, T);
    private static readonly Regex HistoryAfter = new(@"\A[^.;\n]{0,12}\b(?:superseded|withdrawn|retired|replaced|restated)\b", I, T);
    private static readonly char[] ClauseMarks = { '\n', ';', '(', ')', '|', '"' };

    /// <summary>The clause before position <paramref name="at"/>: back to a newline, ';', '(', ')', '|', a double quote or a
    /// sentence's '. ', at most 120 characters.</summary>
    private static string ClauseBefore(string text, int at)
    {
        var from = Math.Max(0, at - 120);
        var s = text[from..at];
        var cut = s.LastIndexOfAny(ClauseMarks);
        var dot = s.LastIndexOf(". ", StringComparison.Ordinal);
        return s[(Math.Max(cut, dot) + 1)..];
    }

    private static IEnumerable<int> Numbers(string list)
    {
        var parts = Regex.Matches(list, @"\d+|-|–", RegexOptions.CultureInvariant, T).Select(m => m.Value).ToList();
        for (var i = 0; i < parts.Count; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var a)) continue;
            if (i + 2 < parts.Count && parts[i + 1] is "-" or "–" && int.TryParse(parts[i + 2], NumberStyles.None, CultureInfo.InvariantCulture, out var b)
                && b > a && b - a <= 50)
            {
                for (var k = a; k <= b; k++) yield return k;
                i += 2;
            }
            else yield return a;
        }
    }

    /// <summary>The pointers an Evidence text names, each once, in order.</summary>
    public static List<Pointer> Pointers(string? evidence)
    {
        var text = evidence ?? "";
        var found = new List<Pointer>();
        void Add(Pointer p) { if (!found.Any(f => f.Kind == p.Kind && f.Id == p.Id)) found.Add(p); }
        // commits: labelled in their clause, or continuing a list of labelled ones
        (int End, bool Sha, string? Repo)? last = null;
        foreach (Match m in Hex.Matches(text))
        {
            var v = m.Value;
            if (!v.Any(char.IsDigit) || !v.Any(c => c is >= 'a' and <= 'f' or >= 'A' and <= 'F')) { last = null; continue; }
            var before = text[Math.Max(0, m.Index - 80)..m.Index];
            bool sha;
            string? repo;
            if (last is { } l && ListGap.IsMatch(text[l.End..m.Index])) { sha = l.Sha; repo = l.Repo; }
            else
            {
                var clause = ClauseBefore(text, m.Index);
                sha = !NotASha.IsMatch(before) && (Label.IsMatch(clause) || Version.IsMatch(before));
                repo = Repos.FirstOrDefault(r => Regex.IsMatch(clause, @"(?<![\w.])" + Regex.Escape(r) + @"(?![\w])", I, T))
                       ?? (Version.IsMatch(before) ? "Operations" : null);   // kor's version carries its Operations commit
            }
            last = (m.Index + m.Length, sha, repo);
            var rest = text.AsSpan(m.Index + m.Length);
            if (sha && !rest.StartsWith("...", StringComparison.Ordinal) && !rest.StartsWith("…", StringComparison.Ordinal))   // a stub is no pointer
                Add(new Pointer(Kind.Commit, v.ToLowerInvariant(), repo, false, v));
        }
        var refusalSpans = new List<(int From, int To)>();
        foreach (Match m in RefusalRe.Matches(text))
        {
            refusalSpans.Add((m.Index, m.Index + m.Length));
            foreach (var n in Numbers(m.Groups["list"].Value)) Add(new Pointer(Kind.Refusal, n.ToString(CultureInfo.InvariantCulture), null, false, m.Value));
        }
        foreach (Match m in ReviewRe.Matches(text))
            foreach (var n in Numbers(m.Groups["list"].Value)) Add(new Pointer(Kind.Review, n.ToString(CultureInfo.InvariantCulture), null, false, m.Value));
        foreach (Match m in RowRe.Matches(text))
        {
            var pre = text[Math.Max(0, m.Index - 30)..m.Index];
            if (Regex.IsMatch(pre, @"(?:\breviews?|kor_review|GuardRefusal)\s*\z", I, T)) continue;
            foreach (var n in Numbers(m.Groups["list"].Value)) Add(new Pointer(Kind.Row, n.ToString(CultureInfo.InvariantCulture), null, false, m.Value));
        }
        foreach (Match m in RecordRe.Matches(text))
        {
            // GuardRefusal(s) #N, row #N, review #N, mistake #N, issue / job / ticket / PR #N: not a record pointer here; nor the
            // later ids of a refusal list ('GuardRefusal #16659, #16660': the review of 1d4714b9, row 7270)
            if (m.Groups["w"].Success || refusalSpans.Any(s => m.Index >= s.From && m.Index < s.To)) continue;
            var a = int.Parse(m.Groups["a"].Value, CultureInfo.InvariantCulture);
            var ids = m.Groups["b"].Success && int.Parse(m.Groups["b"].Value, CultureInfo.InvariantCulture) is var b && b > a && b - a <= 50
                ? Enumerable.Range(a, b - a + 1) : new[] { a };
            var history = HistoryBefore.IsMatch(text[Math.Max(0, m.Index - 40)..m.Index]) || HistoryAfter.IsMatch(text[(m.Index + m.Length)..Math.Min(text.Length, m.Index + m.Length + 30)]);
            foreach (var id in ids) Add(new Pointer(Kind.Record, id.ToString(CultureInfo.InvariantCulture), null, history, m.Value));
        }
        return found;
    }

    // ---- resolution ---------------------------------------------------------------------------------------------------------

    /// <summary>What a brain record lookup found: it exists, it is live (current or stale, not retired), and its successor.</summary>
    public sealed record RecordState(bool Live, int? SupersededBy);

    /// <summary>The lookups the check makes; tests pass stand-ins. Each returns, per asked id, true / false (exists or not), or
    /// throws <see cref="CouldNotCheck"/> for the whole batch.</summary>
    public interface IResolver
    {
        /// <summary>Per sha: true = a commit in some KOR repo, false = in none of the repos read; a missing key = could not check.</summary>
        IReadOnlyDictionary<string, bool> Commits(IReadOnlyList<(string Sha, string? Repo)> shas);
        /// <summary>Per record id: its state, or absent from the map when there is no such record.</summary>
        IReadOnlyDictionary<int, RecordState> Records(IReadOnlyList<int> ids);
        /// <summary>The ids that exist in oversight.Review / oversight.Commitment / oversight.GuardRefusal.</summary>
        IReadOnlySet<int> Existing(Kind kind, IReadOnlyList<int> ids);
        /// <summary>Per board row: its stored Evidence (null text = none).</summary>
        IReadOnlyDictionary<int, string?> StoredEvidence(IReadOnlyList<int> rows);
    }

    /// <summary>A lookup that failed or timed out: the pointer is reported "could not check", never "does not exist".</summary>
    public sealed class CouldNotCheck(string message) : Exception(message);

    /// <summary>One close's verdict: null = allowed; else the reason (its first line names rule 3). LEAD'S RULING 27 Dec (Ian
    /// #164099 rule 4, a guard must not refuse legitimate work): a pointer that COULD NOT BE CHECKED (a timeout, a deadline,
    /// an ambiguous short sha, a store or the database unreachable) never refuses - the close passes and
    /// <paramref name="warn"/> gets one line naming it. Only a pointer read as definitely absent (or a record not current)
    /// refuses, and a close needs at least one pointer that resolves or could not be checked.</summary>
    public static string? Judge(Close close, IResolver resolve, Action<string>? warn = null)
    {
        if (close.State != "done") return null;   // dropped passes the pointer check (kor plan-review's close review still reads it)
        var texts = close.Evidence.Where(e => e.Trim().Length > 0).ToList();
        var source = "the Evidence this close writes";
        if (texts.Count == 0)
        {
            if (close.Rows.Count == 0)
                return Refuse(close, "it writes no Evidence text and pins no row by Id, so there is no Evidence to read a pointer from", new());
            try { texts = resolve.StoredEvidence(close.Rows).Values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!).ToList(); }
            catch (CouldNotCheck e)
            {
                warn?.Invoke($"BOARD CLOSE PROOF (rule 3): row {string.Join(", ", close.Rows)}'s stored Evidence could not be read ({e.Message}); its pointers were NOT checked - the close passes.");
                return null;
            }
            source = $"row {string.Join(", ", close.Rows)}'s stored Evidence (this close writes none)";
        }
        // a close citing its own row ("row 9725 closed") points at nothing: that row is not counted, nor checked
        var ps = Pointers(string.Join("\n", texts))
            .Where(p => !(p.Kind == Kind.Row && close.Rows.Contains(int.Parse(p.Id, CultureInfo.InvariantCulture)))).ToList();
        if (ps.Count == 0)
            return Refuse(close, $"{source} names no pointer a machine can check", new());
        var bad = new List<string>();
        var unknown = new List<string>();
        var resolved = 0;
        var shas = ps.Where(p => p.Kind == Kind.Commit).Select(p => (p.Id, p.Repo)).ToList();
        if (shas.Count > 0)
        {
            IReadOnlyDictionary<string, bool>? c = null;
            try { c = resolve.Commits(shas); }
            catch (CouldNotCheck e) { unknown.Add($"commits {string.Join(", ", shas.Select(s => s.Id))} ({e.Message})"); }
            foreach (var (sha, repo) in c is null ? new() : shas)
            {
                if (!c!.TryGetValue(sha, out var ok)) unknown.Add($"commit {sha} (a store timed out or failed, or the short sha is ambiguous - a longer one settles it)");
                else if (ok) resolved++;
                else bad.Add($"commit {sha} (in {(repo is null ? "no KOR repo" : repo + " or any other KOR repo")})");
            }
        }
        var recIds = ps.Where(p => p.Kind == Kind.Record).Select(p => int.Parse(p.Id, CultureInfo.InvariantCulture)).ToList();
        if (recIds.Count > 0)
        {
            try
            {
                var r = resolve.Records(recIds);
                foreach (var p in ps.Where(p => p.Kind == Kind.Record))
                {
                    var id = int.Parse(p.Id, CultureInfo.InvariantCulture);
                    if (!r.TryGetValue(id, out var st)) bad.Add($"record #{id} (no such record)");
                    else if (st.Live) resolved++;
                    else if (p.History || st.SupersededBy is { } by && recIds.Contains(by)) { }   // cited as history: it exists
                    else bad.Add($"record #{id} (not current{(st.SupersededBy is { } s ? $": superseded by #{s} - cite that one" : ": retired")})");
                }
            }
            catch (CouldNotCheck e) { unknown.Add($"records {string.Join(", ", recIds.Select(i => "#" + i))} ({e.Message})"); }
        }
        foreach (var kind in new[] { Kind.Review, Kind.Row, Kind.Refusal })
        {
            var ids = ps.Where(p => p.Kind == kind).Select(p => int.Parse(p.Id, CultureInfo.InvariantCulture)).ToList();
            if (ids.Count == 0) continue;
            try
            {
                var have = resolve.Existing(kind, ids);
                foreach (var id in ids)
                    if (have.Contains(id)) resolved++;
                    else bad.Add($"{Name(kind)} {id} (no such {Name(kind)})");
            }
            catch (CouldNotCheck e) { unknown.Add($"{Name(kind)} {string.Join(", ", ids)} ({e.Message})"); }
        }
        if (bad.Count > 0) return Refuse(close, "it names pointers that do not exist: " + string.Join("; ", bad), ps);
        if (resolved == 0 && unknown.Count == 0) return Refuse(close, "none of its pointers resolves", ps);
        if (unknown.Count > 0)
            warn?.Invoke($"BOARD CLOSE PROOF (rule 3): row {string.Join(", ", close.Rows)} closes; NOT checked (nothing is claimed about them): {string.Join("; ", unknown)}.");
        return null;
    }

    private static string Name(Kind k) => k switch { Kind.Review => "oversight.Review row", Kind.Row => "board row", Kind.Refusal => "GuardRefusal", _ => k.ToString() };

    private static string Refuse(Close close, string why, List<Pointer> ps) =>
        $"BOARD CLOSE PROOF (D9 rule 3, Ian #164099): this {close.Route} close of row {(close.Rows.Count == 0 ? "?" : string.Join(", ", close.Rows))} to " +
        $"'{close.State}' is refused because {why}. Done means a pointer a machine checks: name at least one in the Evidence - a commit " +
        "labelled with its repo or branch ('Operations develop 1a2b3c4d'), a current brain record (#N), an oversight.Review row " +
        "('review 7260'), a board row ('row 9657') or 'GuardRefusal #N' - and only pointers that exist. A record cited as history " +
        "('#N superseded by #M') need only exist." + (ps.Count > 0 ? $" Pointers read: {string.Join(", ", ps.Select(p => p.Kind + " " + p.Id))}." : "");

    /// <summary>Every refusal for a command's closes (null = allow): <see cref="InCommand"/>, then <see cref="Judge"/> on each;
    /// a pointer that could not be checked goes to <paramref name="warn"/>, one line per close.</summary>
    public static string? JudgeCommand(string? command, IResolver resolve, string? cwd = null, Func<string, string?, List<string>>? oq = null,
                                       Action<string>? warn = null)
    {
        var reasons = InCommand(command, cwd, oq).Select(c => Judge(c, resolve, warn)).Where(r => r is not null).ToList();
        return reasons.Count == 0 ? null : string.Join("\n", reasons);
    }
}
