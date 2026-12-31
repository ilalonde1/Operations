using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// The ways a shell command cuts its output, one list for its two readers: <see cref="SampleNote"/> takes Pattern as it is, case
/// as typed; <see cref="Whole.WholeGate"/> ignores case, appends NotFromLine (tail -n +N drops no end, so it is no cut there) and
/// adds cut -c and Get-Content limits of its own. How each decides that a cut kept everything stays separate, on purpose.
/// </summary>
internal static class OutputCuts
{
    internal static readonly (string Pattern, string NotFromLine, string How)[] All =
    {
        (@"\|\s*head\b", "", "head"),
        (@"\|\s*tail\b", @"(?!\s+-n\s*\+)(?!\s+\+)", "tail"),
        (@"(?:^|[;&|]\s*)head\s+-", "", "head"),
        (@"(?:^|[;&|]\s*)tail\s+-", @"(?!n\s*\+)", "tail"),
        (@"grep\b[^|;]*\s-\w*m\s*\d+", "", "grep -m"),
        (@"sed\s+-n\s+['""]?\d+\s*,\s*\d+p", "", "sed -n range"),
        (@"Select-Object\s+-First\b", "", "Select-Object -First"),
    };
}

/// <summary>
/// IAN'S PLAN step 6 (row 9657): Operations tools/claude_bash_sample_guard.py and claude_grep_sample_guard.py ported whole (the
/// keep-or-cut list, #154294), into kor capture-tool. A note on a PostToolUse result that was cut, in the text the claim gets
/// written from; never a refusal. CLAUDE.md rule 12: a truncated command cannot support a claim about the whole.
///
/// ORIGINS. Bash: 2026-09-01, <c>grep -oE "implied thickness..." report.txt | head -5</c> was read as "all 37 measure 3.1-3.4 in"
/// (five outlines were 4.3 in); the command as it ran had its grep -c in ANOTHER pipeline (row 2139). Grep: 2026-10-27, 15 of 65
/// lines shown, "nothing in the service implements an amend" (oversight.Mistake 76).
///
/// COVERS. Bash, where the cut is of a search or list: head, tail, grep -m, sed -n ranges and Select-Object -First, unless the
/// cut's own pipeline counts its population
/// (wc -l, uniq -c, grep -c, Measure-Object) or the output proves the cut dropped nothing: the last stage of its pipeline, not
/// redirected or captured, its limit readable (head/tail -N, -n N or bare; sed -n '1,Np'; Select-Object -First N), and fewer lines
/// printed than that (row 2010). No tool_response: every such cut is noted. Grep: every result whose appliedLimit is set, in every
/// output mode, given or by default; in the text form, the line "[Showing results with pagination = limit: N]".
///
/// ONLY A CUT SEARCH OR LIST (Ian's yes of 15 Dec, #156654): a Bash cut is noted when its own stage, or a stage before it in its
/// pipeline, is a search or a list (<see cref="IsSearch"/>: grep, rg, find, ls, diff, comm, sort, uniq, sqlcmd, Get-ChildItem,
/// Select-String; git grep, log, ls-files, status, diff, branch, worktree list, show --stat; kor recall, events, memory, start), or is
/// a ( ), { } or loop that holds one. NO LONGER COVERED, on purpose: a page of a file (sed -n 1,60p f, head -40 f, cat f | head), and
/// the end of a build, test, push, commit, review or other tool run. NOT SEEN, the same class: a program's own list cut by head
/// (takeoff ... | head, kor approval find | head); SQL through a .py (oq.py ... | head); a search kept in a variable or a file and then
/// cut (x=$(grep ...); echo "$x" | head), or run by a function, alias or script; a search with backticks in its arguments; a
/// powershell -Command "..." followed by a redirect; fgrep, git stash list, git tag and git reflog, which the rule does not name.
/// Noted though it lists nothing: git branch -D x | tail, git diff --stat | tail -1.
///
/// DOES NOT COVER. A failed call (PostToolUseFailure). PowerShell and Glob. Bash: a cut whose limit cannot be read (tail -n +N, grep
/// -m, a sed window not from line 1, head -c) or that another stage follows is noted even when nothing was cut, and so is a
/// tail -1 that reads a test's own "X of Y passed"; a cut made by other means (awk, cut -c, Get-Content) is not seen. Grep: a
/// complete search in the wrong place or with the wrong word (the absence-claim guard's business); an offset that skips the start;
/// a cut inside one long line; a result saved to a file for its size.
///
/// SAME-CLASS FAULTS IT WOULD MISS: a Bash cut whose kept lines END in blank lines the tool trims from stdout (head -5 keeping three
/// lines and two blanks reads as three, so a cut sixth goes unnoted); a Glob listing cut at its own cap.
///
/// Made from the payload alone: no database, no file. A payload it cannot read gives no note. DIFFERENCES FROM THE PYTHON, on
/// purpose: it answers only to hook_event_name PostToolUse, and the Bash note only to tool_name Bash (the settings' matcher did that);
/// stdin is read as UTF-8, where the Python read it in the PC's code page: a U+2028, U+2029 or U+0085 in the output, which splitlines
/// breaks on, is a line here and was none there (0 of 11,285 replayed calls differed).
/// </summary>
public static class SampleNote
{
    /// <summary>The kor capture-tool --only name that makes the note alone.</summary>
    public const string OnlyName = "sample";

    /// <summary>The note for this payload, or null. Throws on a payload that cannot be read; <see cref="HookJson"/> does not.</summary>
    /// <param name="grep">also answer a Grep payload (--only sample); without it, Bash alone.</param>
    public static string? Decide(string payload, bool grep)
    {
        using var doc = JsonDocument.Parse(payload);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || Text(Get(root, "hook_event_name")) != "PostToolUse") return null;
        return Text(Get(root, "tool_name")) switch
        {
            "Bash" => Bash(root),
            "Grep" when grep => Grep(Get(root, "tool_response")),
            _ => null,
        };
    }

    // ---- claude_bash_sample_guard.py -----------------------------------------------------------------------------------------

    private const RegexOptions Opt = RegexOptions.CultureInvariant;
    private static readonly (Regex Re, string How)[] Cuts = OutputCuts.All.Select(c => (new Regex(c.Pattern, Opt), c.How)).ToArray();
    // asking for the whole population: a claim about it can stand
    private static readonly Regex Counts = new(@"\bwc\s+-l\b|\buniq\s+-c\b|\bgrep\b[^|;]*\s-\w*c\b|Measure-Object|\bcount\b", Opt | RegexOptions.IgnoreCase);
    // row 2010: the limit a cut keeps, read off the cut itself; Bare is what it keeps with no number
    private static readonly (Regex Re, int? Bare)[] Limits =
    {
        (new(@"\|\s*(?:head|tail)(?:\s+-n)?\s*(?:-(\d+)|(\d+))?(?=\s*(?:$|[|;&)\n]))", Opt), 10),
        (new(@"sed\s+-n\s+['""]?1\s*,\s*(\d+)p", Opt), null),
        (new(@"Select-Object\s+-First\s+(\d+)", Opt), null),
    };
    private static readonly Regex StageEnd = new(@"[;\n)]|&&|\|\|", Opt);
    private static readonly Regex Redirect = new(@"(?<!2)>", Opt);   // every stdout redirect: > f, >> f, >&2, &> f; not 2>&1 or 2>/dev/null
    private static readonly Regex PipelineEnd = new(@";|&&|\|\||\n", Opt);
    /// <summary>How far past the cut's start the Python searches for its limit; its string ends there, so $ matches there.</summary>
    private const int LimitWindow = 40;

    private static string? Bash(JsonElement root)
    {
        var cmd = Get(root, "tool_input") is { ValueKind: JsonValueKind.Object } input ? Text(Get(input, "command")) : null;
        if (string.IsNullOrEmpty(cmd)) return null;
        var printed = PrintedLines(Get(root, "tool_response"));
        // row 2139: a count excuses a cut only in the cut's OWN pipeline
        foreach (var (re, how) in Cuts)
            foreach (Match m in re.Matches(cmd))
                if (!Counts.IsMatch(PipelineAt(cmd, m.Index)) && (printed is not { } lines || !KeptWhole(cmd, m.Index, lines))
                    && CutsASearch(cmd, m.Index))
                    return $"TRUNCATED OUTPUT ({how}). This is a SAMPLE, not the population.\n"
                        + "Do not write \"all\", \"every\", \"none\", \"only\", or a range/distribution from it, and do not close a finding on it.\n"
                        + "To make a claim about the whole, re-run so the command counts it:  ... | wc -l   or   ... | sort | uniq -c\n"
                        + "Then state it as X of Y.";
        return null;
    }

    private static readonly string[] Searches = { "grep", "egrep", "rg", "find", "ls", "diff", "comm", "sort", "uniq", "sqlcmd", "get-childitem", "gci", "select-string", "sls" };
    // the words in front of a piece's first command, the ones that open a loop or group counted in o; and the words that close one
    private static readonly Regex Opens = new(@"\A\s*(?:(?:(?<o>\{|for|while|until|if|case)|do|then|else|!)(?=\s|\z)\s*)*", Opt);
    private static readonly Regex Closes = new(@"\A\s*(?:done|fi|esac|\})(?=[\s<>]|\z)", Opt);

    /// <summary>The cut at <paramref name="cut"/> is in a search's or list's own stage, or a stage before it in its pipeline is one, or
    /// is a group or loop that holds one. An argument's $( ) is no stage.</summary>
    private static bool CutsASearch(string cmd, int cut)
    {
        var at = cut + cmd.Skip(cut).TakeWhile(c => !char.IsLetter(c)).Count();
        var pieces = BashGuard.Pieces(cmd, Shell.Bash);
        var k = pieces.FindLastIndex(p => p.Start <= at);
        var (held, group) = (IsSearch(pieces[k].Text), 0);
        var before = new Stack<bool>();   // what was held to the right of each ) not yet opened
        while (!(held && group == 0) && --k >= 0)
        {
            var (text, sep) = (pieces[k].Text, pieces[k].After);
            if (sep is "\n" or "&" && text.Trim().Length == 0 && k > 0 && pieces[k - 1].After == "|") continue;   // a line break after |, or |&
            if (group == 0 && sep is not ("|" or ")")) return false;
            group += (sep == ")" ? 1 : sep == "(" ? -1 : 0) + (Closes.IsMatch(text) ? 1 : 0) - Opens.Match(text).Groups["o"].Captures.Count;
            group = Math.Max(0, group);
            if (sep == ")") before.Push(held);
            else if (sep == "(" && before.TryPop(out var was) && Regex.IsMatch(text, @"[$<>]\z", Opt)) held = was;   // that was an argument: $( ) or <( )
            held |= IsSearch(text);
        }
        return held;
    }

    /// <summary>The piece runs a search or a list: itself, through xargs, or inside a bash -c or powershell -Command string.</summary>
    private static bool IsSearch(string piece) =>
        CommandSegments.Of(BashGuard.Head(Opens.Replace(piece, "")), Shell.Bash, readScripts: false).Any(s =>
        {
            // xargs is off the front already: its own options and their values are skipped here
            var words = BashGuard.Words(BashGuard.Head(s.Text), s.Shell).SkipWhile(w => w.StartsWith('-') || !w.Any(char.IsLetter) || w == @"\n").ToList();
            var program = words.Count > 0 ? BashGuard.Program(words[0]) : "";
            return Searches.Contains(program)
                || (program == "kor" || program.StartsWith('$')) && words.ElementAtOrDefault(1) is "recall" or "events" or "memory" or "start"
                || program == "git" && (GitVerb(words.Skip(1).ToList()) is "grep" or "log" or "ls-files" or "status" or "diff" or "branch"
                    || words.Contains("worktree") && words.Contains("list") || words.Contains("show") && words.Any(w => w.StartsWith("--stat", StringComparison.Ordinal)));
        });

    /// <summary>The cut at <paramref name="start"/> provably removed nothing: it is the last stage of its pipeline and the command
    /// printed fewer lines than it keeps. One that keeps 5 and printed 5 may have dropped the sixth.</summary>
    private static bool KeptWhole(string cmd, int start, long printed)
    {
        foreach (var (re, bare) in Limits)
        {
            var m = re.Match(cmd, start);
            if (!m.Success || m.Index != start) m = re.Match(cmd[..Math.Min(cmd.Length, start + LimitWindow)], start);
            if (!m.Success || m.Index > start + 2) continue;
            var digits = m.Groups.Cast<Group>().Skip(1).FirstOrDefault(g => g.Length > 0)?.Value;
            if (digits is null && bare is null) return false;
            var end = StageEnd.Match(cmd, m.Index + m.Length);
            var rest = cmd[(m.Index + m.Length)..(end.Success ? end.Index : cmd.Length)];
            // a later stage could filter; a redirect sends the lines where stdout does not count them; a cut closed by ) or inside
            // backticks feeds another command, whose lines are what got printed (review row 1419)
            if (rest.Contains('|') || Redirect.IsMatch(rest) || end.Value == ")" || cmd.AsSpan(0, start).Count('`') % 2 == 1) return false;
            return printed < (digits is null ? bare!.Value : Limit(digits));
        }
        return false;
    }

    /// <summary>A number of any length (past long it keeps more than was printed) in any script's digits, as Python's int reads it.</summary>
    private static long Limit(string digits)
    {
        var n = 0L;
        foreach (var d in digits) n = n > long.MaxValue / 10 - 1 ? n : n * 10 + CharUnicodeInfo.GetDecimalDigitValue(d);
        return n;
    }

    /// <summary>The lines stdout printed, blank ones too; null when the payload has no stdout to count.</summary>
    private static long? PrintedLines(JsonElement? response)
    {
        var text = response is { ValueKind: JsonValueKind.Object } r ? r.TryGetProperty("stdout", out var s) ? s : (JsonElement?)null : response;
        if (text is null) return response is { ValueKind: JsonValueKind.Object } ? 0 : null;
        if (text is { ValueKind: JsonValueKind.Null } || response is { ValueKind: not (JsonValueKind.Object or JsonValueKind.String) }) return null;
        return Text(text) is { } t ? SplitLines(t) : 1;   // stdout that is not text prints as one line
    }

    /// <summary>len(text.splitlines()): a break at \n, \r\n, \r, \v, \f, \x1c-\x1e, \x85, U+2028 or U+2029; the last one adds no line.</summary>
    private static long SplitLines(string text)
    {
        long lines = 0;
        var open = false;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] is not ('\n' or '\r' or '\v' or '\f' or '\x1c' or '\x1d' or '\x1e' or '\x85' or '\u2028' or '\u2029')) { open = true; continue; }
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            lines++;
            open = false;
        }
        return open ? lines + 1 : lines;
    }

    /// <summary>The pipeline (between ; &amp;&amp; || and line breaks) that holds position <paramref name="at"/>.</summary>
    private static string PipelineAt(string cmd, int at)
    {
        var start = 0;
        foreach (Match m in PipelineEnd.Matches(cmd))
        {
            if (m.Index >= at) return cmd[start..m.Index];
            start = m.Index + m.Length;
        }
        return cmd[start..];
    }

    // ---- claude_grep_sample_guard.py -----------------------------------------------------------------------------------------

    // the line the Grep tool appends to a result it cut
    private static readonly Regex Paginated = new(@"\[Showing results with pagination = limit: (\d+)\]", Opt);

    private static string? Grep(JsonElement? response)
    {
        if (response is not { } r) return null;
        if (r.ValueKind is JsonValueKind.String or JsonValueKind.Array)
            return Paginated.Match(Text(r) ?? r.GetRawText()) is { Success: true } m ? GrepNote(m.Groups[1].Value, $"the first {m.Groups[1].Value}", null) : null;
        if (r.ValueKind != JsonValueKind.Object || Get(r, "appliedLimit") is not { } applied) return null;
        var mode = Text(Get(r, "mode")) is { Length: > 0 } named ? named : "content";
        var (unit, shownName, totalName) = mode switch
        {
            "content" => ("lines", "numLines", "totalLines"),
            "files_with_matches" => ("files", "numFiles", "totalFiles"),
            _ => ("entries", "numFiles", "totalFiles"),
        };
        long? shown = Whole(Get(r, shownName)), total = Whole(Get(r, totalName));
        if (total <= shown) return null;   // the limit was reached exactly: nothing was cut
        var limit = Text(applied) ?? applied.GetRawText();
        return GrepNote(limit, shown is { } s ? $"{s} {unit}" : $"the first {limit} {unit}", total is { } t ? $"{t} {unit}" : null);
    }

    private static string GrepNote(string limit, string shown, string? total) =>
        $"TRUNCATED GREP RESULT (head_limit {limit}): showing {shown} of {total ?? "an unknown total"}. This is a SAMPLE, not the population.\n"
        + "Do not write \"all\", \"every\", \"none\", \"only\", \"there is no\", or a range/distribution from it, and do not close a finding on it.\n"
        + "To make a claim about the whole: re-run with head_limit 0, or output_mode \"count\" / \"files_with_matches\" with head_limit 0, then state it as X of Y.";

    // ---- the payload -----------------------------------------------------------------------------------------------------------

    /// <summary>The property, or null when it is absent or JSON null.</summary>
    private static JsonElement? Get(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v : null;

    private static long? Whole(JsonElement? e) => e is { ValueKind: JsonValueKind.Number } n && n.TryGetInt64(out var v) ? v : null;

    /// <summary>A string's text, else null. GetString throws on half a surrogate pair, which an output cut inside an emoji carries; each
    /// such escape is then read as U+FFFD, one character as before.</summary>
    private static string? Text(JsonElement? e)
    {
        if (e is not { ValueKind: JsonValueKind.String } s) return null;
        try { return s.GetString(); }
        catch (InvalidOperationException)
        {
            return JsonSerializer.Deserialize<string>(LoneSurrogate.Replace(s.GetRawText(), m => m.Groups["keep"].Success ? m.Value : @"\ufffd"));
        }
    }

    // an escaped backslash and a whole pair are kept as they stand; any other surrogate escape is half a pair
    private static readonly Regex LoneSurrogate = new(@"(?<keep>\\\\|\\u[dD][89abAB][0-9a-fA-F]{2}\\u[dD][c-fC-F][0-9a-fA-F]{2})|\\u[dD][89a-fA-F][0-9a-fA-F]{2}", Opt);

    /// <summary>The PostToolUse hook JSON carrying the note, or null. Never throws: a note must not cost the capture.</summary>
    public static string? HookJson(string? payload, bool grep)
    {
        try
        {
            return payload is not null && Decide(payload, grep) is { } note
                ? JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PostToolUse", additionalContext = note } })
                : null;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    private static string? GitVerb(List<string> rest)
    {
        for (var i = 0; i < rest.Count; i++)
        {
            if (rest[i] is "-C" or "-c" or "--git-dir" or "--work-tree" or "--namespace") { i++; continue; }
            if (!rest[i].StartsWith('-')) return rest[i];
        }
        return null;
    }
}
