using System.Text;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.PlanReview;

namespace Kor.Operations.Framework.Enforce;

/// <summary>The Evidence a command writes to oversight.Commitment, as far as the command text shows it (the Python's
/// evidence_texts, _base, _read, oq_sql_texts and judge_command).</summary>
public static partial class BoardTimeGuard
{
    /// <summary>An --evidence-file the guard cannot read: refused, never read as empty (review row 647).</summary>
    public sealed class Unreadable(string path) : Exception(path)
    {
        public string Path { get; } = path;
    }

    private static readonly Regex LitRe = new(@"N?'((?:[^']|'')*)'", C, T);

    private static List<string> Literals(string sql) => LitRe.Matches(sql).Select(m => m.Groups[1].Value.Replace("''", "'")).ToList();

    /// <summary>Split on commas outside quotes and parentheses.</summary>
    private static List<string> SplitTop(string s)
    {
        var parts = new List<string>();
        var cur = new StringBuilder();
        int depth = 0;
        var q = false;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (q)
            {
                cur.Append(c);
                if (c == '\'')
                {
                    if (i + 1 < s.Length && s[i + 1] == '\'') { cur.Append('\''); i++; }
                    else q = false;
                }
            }
            else if (c == '\'') { q = true; cur.Append(c); }
            else if (c == '(') { depth++; cur.Append(c); }
            else if (c == ')') { depth--; cur.Append(c); }
            else if (c == ',' && depth == 0) { parts.Add(cur.ToString()); cur.Clear(); }
            else cur.Append(c);
        }
        parts.Add(cur.ToString());
        return parts;
    }

    /// <summary>Index of the ')' closing the '(' at s[start], quotes respected; -1 if none.</summary>
    private static int CloseParen(string s, int start)
    {
        int depth = 0;
        var q = false;
        for (var i = start; i < s.Length; i++)
        {
            var c = s[i];
            if (q)
            {
                if (c == '\'')
                {
                    if (i + 1 < s.Length && s[i + 1] == '\'') i++;
                    else q = false;
                }
            }
            else if (c == '\'') q = true;
            else if (c == '(') depth++;
            else if (c == ')')
            {
                depth--;
                if (depth == 0) return i;
            }
        }
        return -1;
    }

    // review row 647: a database-qualified name ('KorStandards.oversight.Commitment') and the alias form ('UPDATE c SET ... FROM
    // oversight.Commitment c') passed unchecked
    private static readonly Regex UpdateRe = new(@"\bUPDATE\s+(?:\[?\w+\]?\.)?\[?oversight\]?\.\[?Commitment\]?\s+SET\b", I, T);
    private static readonly Regex AliasRe = new(@"\bUPDATE\s+\[?(?<a>\w+)\]?\s+SET\b", I, T);
    private const string FromAlias = @"\b(?:FROM|JOIN)\s+(?:\[?\w+\]?\.)?\[?oversight\]?\.\[?Commitment\]?\s+(?:AS\s+)?\[?{0}\]?\b";
    private static readonly Regex EndRe = new(@"\G(?:\bWHERE\b|\bFROM\b|;)", I, T);
    private static readonly Regex InsertRe = new(@"\bINSERT\s+(?:INTO\s+)?(?:\[?\w+\]?\.)?(?:\[?oversight\]?\.)\[?Commitment\]?\s*\(", I, T);
    private static readonly Regex ValuesRe = new(@"\G\s*VALUES\s*\(", I, T);
    private static readonly Regex CdRe = new(@"\bcd\s+(?:""([^""]+)""|'([^']+)'|([^\s;&|]+))", C, T);

    // row 9673: lane_row.py report writes the same Evidence column (8 Dec, row 9674's '14:3x' at 14:21 is the case)
    private static readonly Regex TaskRe = new(@"(?:kor_task|lane_row)\.py\b.*?--evidence(?<file>-file)?(?:\s+|=)(?<q>[""'])(?<v>.*?)\k<q>", I | RegexOptions.Singleline, T);
    private static readonly Regex TaskBareRe = new(@"(?:kor_task|lane_row)\.py\b.*?--evidence-file(?:\s+|=)(?<v>[^\s""']+)", I | RegexOptions.Singleline, T);

    /// <summary>The SET clause from start to the first WHERE, FROM or ';' OUTSIDE quotes, and (WHERE/FROM) outside brackets: a
    /// subquery's FROM does not end it (review row 661).</summary>
    private static string SetClause(string s, int start)
    {
        var q = false;
        var depth = 0;
        for (var i = start; i < s.Length; i++)
        {
            var c = s[i];
            if (q)
            {
                if (c == '\'')
                {
                    if (i + 1 < s.Length && s[i + 1] == '\'') i++;
                    else q = false;
                }
            }
            else if (c == '\'') q = true;
            else if (c == '(') depth++;
            else if (c == ')') depth = Math.Max(0, depth - 1);
            else if (EndRe.IsMatch(s, i) && (c == ';' || (depth == 0 && (i == 0 || !(char.IsLetterOrDigit(s[i - 1]) || s[i - 1] == '_')))))
                return s[start..i];
        }
        return s[start..];
    }

    private static List<string> EvidenceAssigns(string clause)
    {
        var output = new List<string>();
        foreach (var assign in SplitTop(clause))
        {
            var eq = assign.IndexOf('=');
            if (eq < 0) continue;
            var name = Py.Strip(assign[..eq]).Split('.')[^1].Trim('[', ']');
            var expr = assign[(eq + 1)..];
            if (name.ToLowerInvariant() == "evidence" && expr.Length > 0)
                output.AddRange(Literals(expr));
        }
        return output;
    }

    /// <summary>The Evidence text(s) a command writes to oversight.Commitment, as far as the command text shows them. Throws
    /// <see cref="Unreadable"/> for an --evidence-file it cannot open.</summary>
    public static List<string> EvidenceTexts(string command, string? cwd = null)
    {
        var found = new List<string>();
        foreach (Match m in UpdateRe.Matches(command)) found.AddRange(EvidenceAssigns(SetClause(command, m.Index + m.Length)));
        foreach (Match m in AliasRe.Matches(command))
        {
            var a = m.Groups["a"].Value;
            var after = command[(m.Index + m.Length)..];
            if (a.ToLowerInvariant() is "oversight" or "commitment"
                || !Regex.IsMatch(after, string.Format(System.Globalization.CultureInfo.InvariantCulture, FromAlias, Regex.Escape(a)), I, T))
                continue;
            found.AddRange(EvidenceAssigns(SetClause(command, m.Index + m.Length)));
        }
        foreach (Match m in InsertRe.Matches(command))
        {
            var openCols = m.Index + m.Length - 1;
            var closeCols = CloseParen(command, openCols);
            if (closeCols < 0) continue;
            var cols = command[(openCols + 1)..closeCols].Split(',').Select(c => Py.Strip(c).Trim('[', ']').ToLowerInvariant()).ToList();
            if (!cols.Contains("evidence")) continue;
            var v = ValuesRe.Match(command, closeCols + 1);
            if (!v.Success) continue;
            var openVals = v.Index + v.Length - 1;
            var closeVals = CloseParen(command, openVals);
            if (closeVals < 0) continue;
            var vals = SplitTop(command[(openVals + 1)..closeVals]);
            var i = cols.IndexOf("evidence");
            if (i < vals.Count) found.AddRange(Literals(vals[i]));
        }
        foreach (Match m in TaskRe.Matches(command))
            found.Add(m.Groups["file"].Success ? Read(m.Groups["v"].Value, Base(command, m.Index, cwd)) : m.Groups["v"].Value);
        foreach (Match m in TaskBareRe.Matches(command))
            found.Add(Read(m.Groups["v"].Value, Base(command, m.Index, cwd)));
        return found.Where(f => f.Length > 0).ToList();
    }

    /// <summary>os.path.join(base, p) on Windows for the paths met here: p itself when it is absolute (or carries a drive).</summary>
    private static string Join(string b, string p)
    {
        if (Oq.PyIsAbs(p) || (p.Length >= 2 && p[1] == ':')) return p;
        if (b.Length == 0) return p;
        return b.EndsWith('/') || b.EndsWith('\\') ? b + p : b + "\\" + p;
    }

    /// <summary>A Git Bash drive path '/c/x/y' is 'C:/x/y' on Windows (review row 661: it opened as C:\c\x\y).</summary>
    private static string Native(string p)
    {
        var m = Regex.Match(p, "^/([A-Za-z])(/|$)(.*)", RegexOptions.Singleline | C, T);
        return m.Success ? $"{char.ToUpperInvariant(m.Groups[1].Value[0])}:/{m.Groups[3].Value}" : p;
    }

    /// <summary>The folder a relative --evidence-file is read from: the payload's cwd (else this process's), then every plain
    /// 'cd X' before it in the command.</summary>
    private static string Base(string command, int upto, string? cwd)
    {
        var b = string.IsNullOrEmpty(cwd) ? Environment.CurrentDirectory : cwd;
        foreach (Match c in CdRe.Matches(command[..upto]))
        {
            var p = Native(new[] { c.Groups[1], c.Groups[2], c.Groups[3] }.First(g => g.Success && g.Value.Length > 0).Value);
            b = Join(b, p);
        }
        return b;
    }

    private static string Read(string path, string? b = null)
    {
        var full = Oq.PyIsAbs(path) || string.IsNullOrEmpty(b) ? path : Join(b, path);
        try { return Py.ReadText(full); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new Unreadable(full);
        }
    }

    /// <summary>Row 9673: the text of every .sql file the command runs through oq.py -i, resolved exactly as kor plan-review
    /// resolves it (<see cref="Oq.InputTexts"/>, one resolver). An input that cannot be resolved or read is NOT judged (fail open);
    /// the texts read before it still are. Any other fault in the resolver judges none.</summary>
    public static List<string> OqSqlTexts(string command, string? cwd)
    {
        var texts = new List<string>();
        if (!command.ToLowerInvariant().Contains("oq.py", StringComparison.Ordinal)) return texts;
        try
        {
            foreach (var t in Oq.InputTexts(command, string.IsNullOrEmpty(cwd) ? Environment.CurrentDirectory : cwd)) texts.Add(t);
        }
        catch (InputNotChecked) { }   // the texts read before it are judged (the Python got them in kor's 'texts' beside 'error')
        catch (Exception e) when (e is not OutOfMemoryException) { return new List<string>(); }   // a resolver fault judges none
        return texts;
    }

    /// <summary>The Evidence refusal for a Bash / PowerShell command, or null. <paramref name="oq"/> stands in for
    /// <see cref="OqSqlTexts"/> (tests).</summary>
    public static string? JudgeCommand(string command, DateTime now, string? cwd = null, Func<string, string?, List<string>>? oq = null)
    {
        var low = (command ?? "").ToLowerInvariant();
        if (!new[] { "commitment", "kor_task", "lane_row", "oq.py" }.Any(w => low.Contains(w, StringComparison.Ordinal))) return null;
        List<string> texts;
        try
        {
            texts = EvidenceTexts(command!, cwd);
            List<string> bodies;
            try { bodies = (oq ?? OqSqlTexts)(command!, cwd); }
            catch (Exception e) when (e is not (OutOfMemoryException or Unreadable)) { bodies = new List<string>(); }   // a resolver fault judges no body; the inline Evidence still is
            texts.AddRange(bodies.SelectMany(body => EvidenceTexts(body)));
        }
        catch (Unreadable e)
        {
            return $"BOARD TIME GUARD (row 1966): the --evidence-file '{e.Path}' cannot be read, so its times cannot be checked. " +
                   "Give a path that exists (absolute, or relative to the folder the command runs in).";
        }
        var bad = texts.SelectMany(t => LaterThan(t, now)).ToList();
        if (bad.Count == 0) return null;
        return $"BOARD TIME GUARD (row 1966, mistake #142): this write puts a time on the board that has not happened yet - {Listed(bad)}; " +
               $"now is {Hm(now)}. Ian, 9 Nov: \"Guessing is VERBOTEN HERE\". A time in Evidence is read off `date` in the SAME " +
               "command that writes it (NOW=$(date \"+%-d %b %H:%M\") ... '$NOW'), and a row is closed only after the thing its " +
               "evidence cites exists. A bare time from an earlier day: put its date on it.";
    }
}
