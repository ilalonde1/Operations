using System.Globalization;
using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.Board;

/// <summary>
/// D9 rule 3 (Ian 26 Dec #164099: "done means a pointer a machine checks"): THE POINTER CHECK (<see cref="Judge"/>) the push-back
/// runs on a reply that says done. The detector of a board close in SQL, and the close review that read it, were cut on 31 Dec
/// (Ian, #168665); the class kept its name. A text passes when it names at least one pointer of a
/// checkable kind that RESOLVES, and every pointer it names exists. Kinds: a git commit (hex 7-40 with a digit and a letter
/// a-f, only when LABELLED - commit(s), sha(s), branch, repo, HEAD, origin, develop, main, a KOR repo's name, or a version
/// 'N.N.N+' straight before it - in its clause, or continuing a list of such shas; never straight after session,
/// transcript, subagent, agent, seed or 'replay of'), looked up in the repo named in its clause first, then every KOR
/// checkout beside it and the fs01 bare repos; a brain record (#N, record N): it must be LIVE (current or stale, not
/// retired, not superseded) when used as proof, and need only exist when cited as history (a superseded/withdrawn/retired
/// word beside it, or its successor cited in the same Evidence); an oversight.Review row (review(s) [rows] N, kor_review
/// row N; lists and ranges); a board row (row(s) N); an oversight.GuardRefusal (GuardRefusal #N, as W7 reads it).
/// A git, fs01 or SQL read that fails or times out is "could not
/// check", never "does not exist" - and (lead's ruling 27 Dec, rule 4) it never refuses: it is named in a one-line warning.
/// DOES NOT CHECK: that a pointer is about the claim or proves it; a sha's labelled repo when it exists in another; an unlabelled hex; times.
/// SAME-CLASS MISS: a reply citing one real but unrelated commit passes ("Operations develop bf22e5c2" on any claim).
/// </summary>
public static class BoardClose
{
    private static readonly TimeSpan T = TimeSpan.FromSeconds(2);
    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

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
    }

    /// <summary>A lookup that failed or timed out: the pointer is reported "could not check", never "does not exist".</summary>
    public sealed class CouldNotCheck(string message) : Exception(message);

    /// <summary>One text's verdict: null = its pointers stand; else what is wrong with them. LEAD'S RULING 27 Dec (Ian
    /// #164099 rule 4, a guard must not refuse legitimate work): a pointer that COULD NOT BE CHECKED (a timeout, a deadline,
    /// an ambiguous short sha, a store or the database unreachable) is never "does not exist" - <paramref name="warn"/> gets one
    /// line naming it. Only a pointer read as definitely absent (or a record not current) is wrong, and a text needs at
    /// least one pointer that resolves or could not be checked.</summary>
    public static string? Judge(string text, IResolver resolve, Action<string>? warn = null)
    {
        var ps = Pointers(text);
        if (ps.Count == 0) return "it names no pointer a machine can check";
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
        if (bad.Count > 0) return "it names pointers that do not exist: " + string.Join("; ", bad);
        if (resolved == 0 && unknown.Count == 0) return "none of its pointers resolves";
        if (unknown.Count > 0)
            warn?.Invoke($"NOT checked (nothing is claimed about them): {string.Join("; ", unknown)}.");
        return null;
    }

    private static string Name(Kind k) => k switch { Kind.Review => "oversight.Review row", Kind.Row => "board row", Kind.Refusal => "GuardRefusal", _ => k.ToString() };
}
