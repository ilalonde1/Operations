using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Start;
using Microsoft.Data.SqlClient;

namespace Kor.Operations.Framework.Context;

/// <summary>
/// The board check, ported from Framework tools/claude_board_guard.py as it stands after the 14 Dec narrowing (IAN'S PLAN
/// step 6, row 9657; Ian's yes to the keep-or-cut list #154294: "board - port the 14 Dec narrowed version"). A reply cannot
/// end while it contradicts the board (Ian 2 Nov: "THE BOARD IS SUPPOSED TO BE THE SOURCE OF TRUTH"). It runs INSIDE
/// <c>kor context --hook</c> on Stop (KOR folders), or alone as <c>kor context --only board --no-log --hook</c> (the personal
/// folders, which run no other kor check). Blocks ONCE: a Stop with stop_hook_active is never judged.
///
/// THE RULE (the Python's, unchanged): when the final reply names a board row ("row 136", "rows 142-146", "rows 142, 143 and
/// 145", "F3 (row 137)") and states a state for it, the row's State is read at the end of the turn and the reply is refused
/// when they disagree:
///     claimed                                  agrees with board State
///     done / finished / complete(d) / crossed off   done
///     closed                                   done, dropped
///     dropped                                  dropped
///     blocked                                  blocked
///     doing / in progress / underway           doing
///     open / reopened                          open, doing, blocked
/// A claim: the state word after the reference in the same sentence (split at . ! ? ; and line breaks), at most
/// <see cref="GapWords"/> words after it (a parenthesis right after the reference skipped), no other reference between, no
/// negation/modal/condition/past between (<see cref="NotAClaim"/>), no condition just before the reference; questions,
/// `code`, ```blocks```, "double" and curly-quoted text, and a done-when mention to the end of its sentence are not claims; the
/// LAST claim per row wins; a reference that names the other board ("PersonalBoard rows 2-6") is not judged. Every skip of the
/// Python is ported as it is, the step 3b ones included (#151653: a simple-past stay, a state owned by another noun or id, a
/// part of the row, a partial).
///
/// WHICH BOARD: the session's START folder (the transcript's first entry with a cwd, else the payload's cwd). If its CLAUDE.md
/// imports PersonalFramework/RULES.md (<see cref="IsPersonal"/>, the port of guard_log.is_personal) the rows are read from
/// PersonalBoard (PERSONALBOARD_SQL, read as PersonalFramework tools/pq.py's conn() reads it: the process environment, then
/// HKCU\Environment); otherwise from KorStandards on the Board login (KOR_ENGINEERINGTOOLS_STANDARDSDB, the variable
/// KOR.Drafter tools/standards_db.py reads). Never a flag alone: personal and KOR ids overlap.
/// FAIL OPEN: if the board cannot be read the reply is allowed. No cache.
/// LOGGING: a block is one oversight.GuardRefusal row, Guard 'board', as the Python's guard_log.record - never for a personal
/// session (row 9587: the board is personal, or the payload's cwd lies in a personal repo) and never under --no-log.
///
/// What it does NOT catch (the Python's header, unchanged): rows named another way ("F3 is done", "#137"); a state before the
/// reference ("Done: row 137"); negated, conditional or past claims; ids not on the board; arbitrary cross-sentence references
/// ("its state is doing"); messages to peers and tool text; a second contradiction after the one block; whether the board
/// itself is true. Every "row N" is taken as a board row ("row 9 of the CSV is done" is judged against board row 9).
/// Same-class misses it now allows (step 3b): "the fix for row 137 is done" when the fix IS the whole row; "row 137 sat open".
/// PORT DIFFERENCES (characters only, no rule): .NET's \w and \b and Python's differ on a few Unicode marks; a transcript line
/// that is valid JSON but not an object is skipped here where the Python would crash (and so allow).
/// </summary>
public static class BoardGuard
{
    public const string GuardName = "board";
    public const string Kor = "kor";
    public const string Personal = "personal";
    public const int GapWords = 6;
    public const int MaxRange = 60;
    public const string PersonalVariable = "PERSONALBOARD_SQL";

    public static readonly IReadOnlyDictionary<string, string> Boards = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Kor] = "KorStandards oversight.Commitment", [Personal] = "PersonalBoard oversight.Commitment",
    };

    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const RegexOptions C = RegexOptions.CultureInvariant;

    // An id longer than five digits is never read as a shorter one, including either end of a range.
    private const string Num = @"#?\d{1,5}(?!\d)(?!\s*(?:-|–|—|to)\s*\d{6})(?:\s*(?:-|–|—|to)\s*\d{1,5}(?!\d))?";
    public static readonly Regex Ref = new(@"\brows?\s+" + Num + @"(?:\s*(?:,|/|&|\band\b)\s*(?:rows?\s+)?" + Num + @")*", I);
    private static readonly Regex NumWhole = new(@"\A(?:" + Num + @")\z", C);
    private static readonly Regex IdToken = new(@"\d+(?:\s*(?:-|–|—|to)\s*\d+)?", C);
    private static readonly Regex IdDigits = new(@"\d{1,5}(?!\d)", C);
    private static readonly string[] Families = { "done", "closed", "dropped", "blocked", "doing", "open" };
    private static readonly Regex State = new(
        @"\b(?<done>done(?![\s-]+(?:when|condition|criteri(?:a|on)|line)\b)|finished|completed?|crossed\s+off)\b" +
        @"|\b(?<closed>closed)\b" +
        @"|\b(?<dropped>dropped)\b" +
        @"|\b(?<blocked>blocked)\b" +
        @"|\b(?<doing>doing|in[\s-]progress|underway)\b" +
        @"|\b(?<open>open|reopened)\b", I);
    public static readonly IReadOnlyDictionary<string, string[]> Agrees = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["done"] = new[] { "done" }, ["closed"] = new[] { "done", "dropped" }, ["dropped"] = new[] { "dropped" },
        ["blocked"] = new[] { "blocked" }, ["doing"] = new[] { "doing" }, ["open"] = new[] { "open", "doing", "blocked" },
    };
    // Between the reference (or the last state word) and this state word: the claim is not a plain present/perfect claim.
    private static readonly Regex NotAClaim = new(
        @"\b(?:not|nothing|never|no\s+longer|nor|will|would|should|could|can|may|might|must|shall|to\s+be|be|being|once|when" +
        @"|whenever|until|till|if|unless|before|after|needs?|wait(?:s|ing)?|was|were|had|until|yet\s+to|almost|nearly" +
        @"|about\s+to|going\s+to|ready\s+to|soon|hope|expect(?:ed)?|plan(?:ned)?|want(?:ed)?|rather\s+than|instead\s+of" +
        @"|partly|partially|half|mostly|largely)\b|n't\b", I);
    // "Row 88's read finished": the state belongs to the row's read, not the row ("row 88's state is done" is the row's).
    private static readonly Regex Possessive = new(@"^['’]s\s+(?!state\b|status\b)", I);
    private static readonly Regex CondBefore = new(@"\b(?:once|when|whenever|if|unless|until|till|after|before|whether|was|were|had\s+been" +
                                                   @"|used\s+to)\W+(?:\w+\W+){0,2}$", I);
    // The board a reference names, in the few words before it: "PersonalBoard rows 2-6", "KOR rows 142-146".
    private static readonly Regex NamedBoard = new(@"\b(?:(?<personal>PersonalBoard|personal\s+board|personal)|(?<kor>KorStandards|KOR))\W+" +
                                                   @"(?:\w+\W+){0,1}$", I);
    private static readonly Regex DoneWhen = new(@"\b(?:done[\s_-]*when|DoneWhen)\b", I);
    private static readonly Regex Quoted = new("```.*?```|`[^`\\n]*`|\"[^\"\\n]*\"|“[^”\\n]*”", RegexOptions.Singleline | C);
    private static readonly Regex Sentence = new(@"(?<=[.!?;])\s+|\n+", C);
    private static readonly Regex Bullet = new(@"\A\s*(?:[-*]|\d+[.)])\s", C);
    private static readonly Regex ClauseCondition = new(@"\b(?:if|unless|once|until|when|whenever)\b", I);
    private static readonly Regex FactualPreamble = new(@"^\s*(?:when\s+I\s+(?:last\s+)?checked|if\s+you\s+ask\s+me)\s*,\s*", I);
    private static readonly Regex OwnClause = new(@",\s*(?:but|yet|however)\s+(?:(?:I|we)\s+(?:confirm|know|checked|report)\s+)?$", I);
    private static readonly Regex BeforeIntent = new(@"\b(?:will|would|should|recommend|propose)\b[^;.!?]*\b(?:mark|marking|close|closing)\b", I);
    private static readonly Regex PartBefore = new(@"\b(?:(?:first|second|next|offline)\s+(?:stage|part|work)|(?:stage|part)\s+\d+)\b", I);
    private static readonly Regex Attributed = new(@"\b(?:handover\b[^;.!?]*|[\w]+-\w+\s+)says\b", I);
    private static readonly Regex OtherSubject = new(@"\b(?:files?\s+and\s+stashes|product\s+document|the\s+next\s+thing|(?:the|a)\s+(?:lane|helper|worker)\s+(?:closed|marked|reported))\b|\bwith\s+[A-Z]\d+\b|\band\s+\d+\b", I);
    private static readonly Regex Negated = new(@"\b(?:not|nothing|never)\b|n't\b", I);
    private static readonly Regex Offline = new(@"\A\s+offline\b", I);
    private static readonly Regex LeadingParen = new(@"^\s*\([^)]*\)", C);
    private static readonly Regex Word = new(@"[A-Za-z0-9']+", C);
    // Step 3b (#151653): the shapes of the refusals judged wrong in Framework lanes/2026-12-13/step3a/j-board.txt.
    private static readonly Regex PastStay = new(@"(?<!\bhas\s)(?<!\bhave\s)\b(?:sat|stayed|remained|stood|lay)\b", I);
    private static readonly Regex GapPossessive = new(@"\b(?!(?:it|that|there|here|what|who|he|she|let)['’]s\b)\w+['’]s\s+(?!state\b|status\b)\w", I);
    private static readonly Regex GapOtherId = new(@"\b(?:mark(?:s|ed|ing)?|set(?:s|ting)?|mov(?:es|ed|ing))\s+#?\d{2,5}\b", I);
    private static readonly Regex GapPart = new(@"#\d{1,3}(?!\d)|\b(?:code|fix|patch|tests?|sub-?items?)\s+(?:is|are|has|have)\b", I);
    private static readonly Regex PartFor = new(@"\b(?:fix|patch|code|tests?|sub-?items?)\s+(?:for|on|of|in)\s+(?:the\s+|board\s+)*$", I);
    private static readonly Regex ExceptAfter = new(@"\A\s+(?:except|apart\s+from|other\s+than|but\s+for|save\s+for)\b", I);
    private static readonly Regex QuantityBefore = new(@"\b(?:more|some|most|less|little)\s*$", I);
    private static readonly Regex PersonalImport = new(@"^@.*PersonalFramework/RULES\.md\s*$", RegexOptions.Multiline | I);

    public sealed record Claim(string Family, string Excerpt);
    public sealed record Contradiction(int Id, string Claimed, string State, string Excerpt);
    public sealed record Verdict(string Board, IReadOnlyList<Contradiction> Bad, string Reason)
    {
        /// <summary>guard_log.record's Rule: the reason's first line, 200 code points.</summary>
        public string Rule => PyText.Head(Reason.Split('\n')[0], 200);
    }

    /// <summary>'rows 142-146, 148 and row 150' -&gt; [142, 143, 144, 145, 146, 148, 150].</summary>
    public static List<int> IdsOf(string reference)
    {
        var output = new List<int>();
        // Consume whole candidates before Num validation, so a rejected range cannot yield its other end or a suffix.
        foreach (Match token in IdToken.Matches(reference))
        {
            if (!NumWhole.IsMatch(token.Value)) continue;
            var ns = IdDigits.Matches(token.Value).Select(m => PyInt(m.Value)).ToList();
            if (ns.Count == 1) { output.Add(ns[0]); continue; }
            int lo = Math.Min(ns[0], ns[1]), hi = Math.Max(ns[0], ns[1]);
            // a reversed range is the same rows; one wider than MaxRange keeps both ends, never one
            if (hi - lo <= MaxRange) output.AddRange(Enumerable.Range(lo, hi - lo + 1));
            else { output.Add(lo); output.Add(hi); }
        }
        return output;
    }

    /// <summary>Python's int() of a run of \d characters (any Unicode decimal digit).</summary>
    private static int PyInt(string digits)
    {
        var n = 0;
        foreach (var c in digits) n = n * 10 + (int)char.GetNumericValue(c);
        return n;
    }

    private static int Words(string s) => Word.Matches(s).Count;

    private static string Strip(string s)
    {
        int a = 0, b = s.Length;
        while (a < b && PyText.IsSpace(s[a])) a++;
        while (b > a && PyText.IsSpace(s[b - 1])) b--;
        return s[a..b];
    }

    /// <summary>Python's str.splitlines(): every line boundary it knows, no trailing empty line.</summary>
    public static List<string> SplitLines(string s)
    {
        var lines = new List<string>();
        var start = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c is '\n' or '\r' or '\v' or '\f' or '\u001c' or '\u001d' or '\u001e' or '\u0085' or '\u2028' or '\u2029')
            {
                lines.Add(s[start..i]);
                if (c == '\r' && i + 1 < s.Length && s[i + 1] == '\n') i++;
                start = i + 1;
            }
        }
        if (start < s.Length) lines.Add(s[start..]);
        return lines;
    }

    private static string FamilyOf(Match m) => Families.First(f => m.Groups[f].Success);

    /// <summary>{row id: (claimed family, sentence excerpt)} - the LAST claim per row in the reply, for the given board. A
    /// reference that names the OTHER board ("PersonalBoard rows 2-6" in a KOR session) is that board's, not this one's.</summary>
    public static SortedDictionary<int, Claim> Claims(string? text, string board = Kor)
    {
        text = Quoted.Replace(text ?? "", " ");
        // A condition ending in ':' governs its following bullet list, not a later paragraph.
        var conditioned = false;
        var lines = new List<string>();
        foreach (var raw in SplitLines(text))
        {
            var line = raw;
            if (Strip(line).Length == 0) conditioned = false;
            else if (Bullet.IsMatch(line)) { if (conditioned) line = "If " + line; }
            else conditioned = PyText.RStrip(line).EndsWith(':') && ClauseCondition.IsMatch(line);
            lines.Add(line);
        }
        text = string.Join("\n", lines);
        var output = new SortedDictionary<int, Claim>();
        foreach (var whole in Sentence.Split(text))
        {
            var sent = whole;
            if (Strip(sent).Length == 0 || PyText.RStrip(sent).EndsWith('?')) continue;
            var dw = DoneWhen.Match(sent);
            if (dw.Success) sent = sent[..dw.Index];   // a done-when mention and what follows it is the row's finish line, quoted
            var refs = Ref.Matches(sent).ToList();
            if (refs.Count == 0) continue;
            var excerpt = PyText.Head(Strip(sent), 200);
            var lastMark = new Dictionary<int, int>();   // ref index -> end of the last thing seen for it (the ref or a state word)
            foreach (Match st in State.Matches(sent))
            {
                var i = -1;
                for (var k = 0; k < refs.Count; k++) if (refs[k].Index + refs[k].Length <= st.Index) i = k;
                if (i < 0) continue;
                var rf = refs[i];
                var refEnd = rf.Index + rf.Length;
                var stEnd = st.Index + st.Length;
                var family = FamilyOf(st);
                var before = sent[..rf.Index];
                // Scope exemptions apply to this assertion, not an earlier claim in the sentence.
                var own = OwnClause.Match(before);
                before = own.Success ? before[(own.Index + own.Length)..] : FactualPreamble.Replace(before, "");
                var gap = sent[refEnd..st.Index];
                var seg = sent[lastMark.GetValueOrDefault(i, refEnd)..st.Index];
                lastMark[i] = stEnd;
                if (Negated.IsMatch(seg))
                {
                    // "finished ... but isn't done" retracts finished; "blocked, not done" keeps blocked.
                    foreach (var rid in IdsOf(rf.Value))
                        if (output.TryGetValue(rid, out var prev) && prev.Family == family && prev.Excerpt == excerpt)
                            output.Remove(rid);
                    continue;
                }
                var after = sent[stEnd..];
                if (ClauseCondition.IsMatch(before) || BeforeIntent.IsMatch(before) || PartBefore.IsMatch(before)
                    || Attributed.IsMatch(before) || OtherSubject.IsMatch(gap + st.Value) || Offline.IsMatch(after))
                    continue;
                var gapWords = LeadingParen.Replace(gap, " ");   // "row 137 (F3, the guard) is done"
                if (Words(gapWords) > GapWords || Possessive.IsMatch(gap)) continue;
                if (PastStay.IsMatch(seg) || GapPossessive.IsMatch(gapWords) || GapOtherId.IsMatch(gap)
                    || GapPart.IsMatch(gapWords) || PartFor.IsMatch(before) || ExceptAfter.IsMatch(after)
                    || QuantityBefore.IsMatch(sent[..st.Index]))
                    continue;   // step 3b: past, another noun or id, a part of the row, or a partial state
                // a state inside a parenthesis that does not open right after the reference qualifies a nearer noun:
                // "rows 135-140: F1 enroll every repo (in progress), then F2 ..." is F1's state, not the range's
                var opened = gap.LastIndexOf('(');
                if (opened > gap.LastIndexOf(')') && Words(gap[..opened]) > 0) continue;
                if (NotAClaim.IsMatch(seg) || CondBefore.IsMatch(before)) continue;
                var named = NamedBoard.Match(sent[..rf.Index]);
                if (named.Success && (named.Groups[Personal].Success ? Personal : Kor) != board) continue;
                foreach (var rid in IdsOf(rf.Value)) output[rid] = new Claim(family, excerpt);
            }
        }
        return output;
    }

    /// <summary>Every claim the board does not hold. states: {id: State}; an id not in it is not on the board, not judged.</summary>
    public static List<Contradiction> Contradictions(string? text, IReadOnlyDictionary<int, string> states, string board = Kor)
    {
        var bad = new List<Contradiction>();
        foreach (var (rid, claim) in Claims(text, board))
            if (states.TryGetValue(rid, out var st) && !Agrees[claim.Family].Contains(st, StringComparer.Ordinal))
                bad.Add(new Contradiction(rid, claim.Family, st, claim.Excerpt));
        return bad;
    }

    public static string ReasonFor(IReadOnlyList<Contradiction> bad, string board)
    {
        var sb = new StringBuilder();
        sb.Append($"This reply contradicts the board ({Boards[board]}, read at the end of this turn - Ian: \"THE BOARD IS " +
                  "SUPPOSED TO BE THE SOURCE OF TRUTH\"):");
        foreach (var b in bad) sb.Append($"\n- row {b.Id}: the reply says {b.Claimed}; the board holds {b.State}.  (\"{b.Excerpt}\")");
        sb.Append("\nUpdate the row, or correct the reply.");
        return sb.ToString();
    }

    /// <summary>The refusal, or null when the reply may go (no claims, all agree, or the board is unreadable: any exception
    /// from <paramref name="reader"/> allows - fail open).</summary>
    public static Verdict? Decide(string? text, string board, Func<IReadOnlyList<int>, IReadOnlyDictionary<int, string>> reader)
    {
        var claims = Claims(text, board);
        if (claims.Count == 0) return null;
        IReadOnlyDictionary<int, string> states;
        try { states = reader(claims.Keys.ToList()); }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
        var bad = Contradictions(text, states, board);
        return bad.Count == 0 ? null : new Verdict(board, bad, ReasonFor(bad, board));
    }

    // ---- which board ---------------------------------------------------------------------------------------------------

    /// <summary>guard_log.is_personal: &lt;folder&gt;/CLAUDE.md imports PersonalFramework/RULES.md. The folder itself, no walking;
    /// a null folder is the process's current folder, as Python's os.path.join("", "CLAUDE.md").</summary>
    public static bool IsPersonal(string? folder)
    {
        try
        {
            using var rd = new StreamReader(Path.Combine(folder ?? "", "CLAUDE.md"), new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false);
            return PersonalImport.IsMatch(rd.ReadToEnd());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>guard_log.is_personal_repo: a path (not a bare name) whose repo root - or the path itself when no .git is
    /// above it - passes <see cref="IsPersonal"/>.</summary>
    public static bool IsPersonalRepo(string? path)
    {
        if (string.IsNullOrEmpty(path) || !(path.Contains('\\') || path.Contains('/'))) return false;
        try
        {
            var d = Path.GetFullPath(path);
            for (var up = d; up is not null; up = Path.GetDirectoryName(up))
                if (Directory.Exists(Path.Combine(up, ".git")) || File.Exists(Path.Combine(up, ".git"))) return IsPersonal(up);
            return IsPersonal(d);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    public static string BoardFor(string? cwd) => IsPersonal(cwd) ? Personal : Kor;

    // ---- the transcript -----------------------------------------------------------------------------------------------

    private static IEnumerable<JsonElement> Entries(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var rd = new StreamReader(fs, new UTF8Encoding(false));
        for (string? line; (line = rd.ReadLine()) is not null;)
        {
            JsonElement e;
            try { using var doc = JsonDocument.Parse(line); e = doc.RootElement.Clone(); }
            catch (JsonException) { continue; }
            if (e.ValueKind == JsonValueKind.Object) yield return e;
        }
    }

    private static string? S(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>The first transcript entry's cwd (the session's start folder), or null.</summary>
    public static string? StartCwd(string path)
    {
        foreach (var e in Entries(path))
            if (S(e, "cwd") is { Length: > 0 } cwd) return cwd;
        return null;
    }

    /// <summary>An entry's assistant text blocks, or null when it has none (the Python's _texts).</summary>
    public static List<string>? TextsOf(JsonElement e)
    {
        if (!e.TryGetProperty("message", out var m) || m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("content", out var c)
            || c.ValueKind != JsonValueKind.Array) return null;
        var parts = c.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object && S(x, "type") == "text")
                     .Select(x => S(x, "text") ?? "").ToList();
        return parts.Count > 0 ? parts : null;
    }

    private static bool Sidechain(JsonElement e) =>
        e.TryGetProperty("isSidechain", out var sc) && sc.ValueKind is not (JsonValueKind.False or JsonValueKind.Null or JsonValueKind.Undefined)
        && !(sc.ValueKind == JsonValueKind.String && sc.GetString() == "") && !(sc.ValueKind == JsonValueKind.Number && sc.GetDouble() == 0);

    /// <summary>The last main-chain assistant text of the whole transcript ("" when none) - the reply this turn ends on.
    /// <paramref name="until"/> (replay): only entries stamped at or before it, compared as the Python compares, as strings.</summary>
    public static string LastAssistantText(string path, string? until = null) => LastAssistantTextOrNull(path, until) ?? "";

    /// <summary>As <see cref="LastAssistantText"/>, null when no main-chain assistant entry carries a text block.</summary>
    public static string? LastAssistantTextOrNull(string path, string? until = null)
    {
        string? text = null;
        foreach (var e in Entries(path))
        {
            if (S(e, "type") != "assistant" || Sidechain(e)) continue;
            if (until is not null && string.CompareOrdinal(S(e, "timestamp") ?? "", until) > 0) continue;
            if (TextsOf(e) is { } parts) text = string.Join("\n", parts);
        }
        return text;
    }

    // ---- reading the board --------------------------------------------------------------------------------------------

    private static string InList(IReadOnlyList<int> ids) => string.Join(",", ids.OrderBy(i => i).Select(i => i.ToString(CultureInfo.InvariantCulture)));

    private static Dictionary<int, string> ReadStates(SqlCommand c)
    {
        var states = new Dictionary<int, string>();
        using var r = c.ExecuteReader();
        while (r.Read()) states[Convert.ToInt32(r.GetValue(0), CultureInfo.InvariantCulture)] = r.IsDBNull(1) ? "None" : Convert.ToString(r.GetValue(1), CultureInfo.InvariantCulture) ?? "None";
        return states;
    }

    /// <summary>KorStandards oversight.Commitment on the Board login (as the Python's read_kor through standards_db: 15 s login).</summary>
    public static IReadOnlyDictionary<int, string> ReadKor(IReadOnlyList<int> ids) =>
        BrainDb.ReadWithFallback(snapshot =>
        {
            using var db = BrainDb.OpenRead(KorStandardsConnection.Login.Board, snapshot, 15);
            using var c = db.Command($"SELECT Id, State FROM oversight.Commitment WHERE Id IN ({InList(ids)})", 120);
            return ReadStates(c);
        }, BrainDb.IsSnapshotRefused, BrainDb.IsDeadlock, Thread.Sleep);

    /// <summary>PersonalBoard oversight.Commitment as personalboard_app: the connection string PERSONALBOARD_SQL from the
    /// process environment or HKCU\Environment (pq.conn), its own database, 15 s login and 60 s query (read_personal's sqlcmd -l/-t).</summary>
    public static IReadOnlyDictionary<int, string> ReadPersonal(IReadOnlyList<int> ids)
    {
        var raw = KorStandardsConnection.ReadVariable(PersonalVariable) ?? throw new InvalidOperationException($"{PersonalVariable} is not set");
        var b = KorStandardsConnection.Parse(raw);
        b.ConnectTimeout = 15;
        using var cn = new SqlConnection(b.ConnectionString);
        cn.Open();
        using var c = new SqlCommand($"SELECT Id, State FROM oversight.Commitment WHERE Id IN ({InList(ids)})", cn) { CommandTimeout = 60 };
        return ReadStates(c);
    }

    public static IReadOnlyDictionary<int, string> Read(string board, IReadOnlyList<int> ids) =>
        board == Personal ? ReadPersonal(ids) : ReadKor(ids);

    /// <summary>The Stop hook's decision: nothing on a retry (stop_hook_active) or with no transcript; else the board of the
    /// session's start folder (the payload's cwd when the transcript names none) and the last main-chain text, judged.</summary>
    public static Verdict? DecideStop(string? transcript, bool stopActive, string? payloadCwd,
                                      Func<string, IReadOnlyList<int>, IReadOnlyDictionary<int, string>>? reader = null)
    {
        if (stopActive || transcript is null || !File.Exists(transcript)) return null;
        var board = BoardFor(StartCwd(transcript) ?? payloadCwd);
        reader ??= Read;
        return Decide(LastAssistantText(transcript), board, ids => reader(board, ids));
    }
}
