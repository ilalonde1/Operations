using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

public static partial class BashGuard
{
    // ---- a wait loop with no time limit (row 9645) ---------------------------------------------------------------------

    public const string WaitReason =
        "A wait loop with no time limit (an until/while loop that sleeps, with no timeout, counter or $SECONDS bound). It waits " +
        "forever when the line it watches for never comes: row 9645, 3 Dec, a lead sat 68 minutes unable to read messages on " +
        "phrases the driver never wrote. Bound it: `timeout 1800 bash -c 'until grep -q DONE f; do sleep 30; done'`, or a counter " +
        "in the condition (`n=0; until grep -q DONE f || [ $n -ge 60 ]; do sleep 30; n=$((n+1)); done`), or a $SECONDS check " +
        "(`SECONDS=0; ... [ $SECONDS -gt 1800 ] && break`). Better still: start the work itself with run_in_background and wait " +
        "for its completion notification instead of polling.";

    /// <summary>
    /// ROW 9645 (C# route: a brain.Check pattern sees one ';'/newline segment at a time, so it can never see a loop and its
    /// sleep together).
    /// CHECKS: a Bash command (top level, a ( ) group, a $( ), a backgrounded `... &amp;`, and the string of a bash/sh -c up to
    /// two levels deep, nohup or not) holding an until/while loop - its keywords found at command position on
    /// <see cref="ShellText.Neutralise"/>'s copy, so a loop inside quotes, a heredoc body or a comment is data - whose condition
    /// or body runs `sleep` at command position, with NO time bound. A bound is: the bash -c it runs in started under
    /// `timeout N`; `SECONDS`, `EPOCHSECONDS` or `date +%s` in its condition or body; or a counter - a variable compared
    /// (-ge/-gt/-le/-lt/-eq, $((++v)) -gt N, or &lt; &gt; &lt;= &gt;= == in (( ))) in the condition, or in the body when the body can break/exit/return,
    /// AND incremented in the loop (v=$((v+1)), ((v++)), ((v+=n)), let v++, $((v++)), v=$(expr $v + 1)). A for/select loop
    /// is never checked (its list or (( )) is its bound). A `while read` loop is an input loop, not a wait: allowed.
    /// DOES NOT: run on the PowerShell tool (`while (-not (Test-Path f)) { Start-Sleep 5 }` is the same hang and passes); read
    /// the Bash tool's own timeout parameter (a foreground call is cut at 10 minutes, but the 3 Dec loop had timeout 600000 and
    /// was still the incident - the refusal is about the command, which outlives a background run); see a loop in a script
    /// file it runs, through eval, or in a bash -c string that is not one quoted word; judge whether the bound is sane
    /// (`timeout 86400` or `[ $n -ge 100000 ]` passes); check that the counter really moves toward its limit (`n=$((n-1))`
    /// compared with -ge passes); see `tail -f log | while read l; ...` (an endless input, allowed as an input loop).
    /// SAME-CLASS MISS: `until grep -q DONE f || [ $n -ge 9999999 ]; do sleep 30; n=$((n+1)); done` - bounded on paper,
    /// a hang in practice; and the PowerShell form above.
    /// </summary>
    internal static Refusal? WaitLoop(string command, Shell shell, List<Piece> pieces, int depth = 0)
    {
        if (shell != Shell.Bash) return null;
        var neutral = ShellText.Neutralise(command, Shell.Bash).Neutral;
        var words = CommandWords(neutral);
        foreach (var loop in Loops(words))
        {
            if (loop.Kind is not ("while" or "until")) continue;
            if (!words.Any(w => w.Word == "sleep" && w.At > loop.CondStart && w.At < loop.End)) continue;
            var cond = command[loop.CondStart..loop.DoAt];
            var body = command[loop.BodyStart..loop.End];
            if (loop.Kind == "while" && InputLoop.IsMatch(cond)) continue;
            if (Bounded(cond, body)) continue;
            var text = command[loop.Start..Math.Min(command.Length, loop.End + 4)];
            return Refuse(WaitReason, text.Length <= 400 ? text : text[..400]);
        }
        if (depth >= 2) return null;
        foreach (var p in pieces)
        {
            if (SubShellCommand.Match(p.Head) is not { Success: true } sub) continue;
            var sh = sub.Groups["sh"].Value.ToLowerInvariant();
            if (sh is not ("bash" or "sh")) continue;
            if (HeadPrefix.Match(p.Text).Value is var prefix && TimeoutPrefix.IsMatch(prefix)) continue;   // timeout N bash -c '...'
            var inner = CommandSegments.InnerCommand(FirstWord(sub.Groups["arg"].Value.Trim()), "-c", sh);
            if (inner is not null && WaitLoop(inner, Shell.Bash, Pieces(inner, Shell.Bash), depth + 1) is { } r) return r;
        }
        return null;
    }

    private static readonly Regex TimeoutPrefix = new(@"(?:\A|\s)timeout(?:\s+-\S+)*\s+\d", RegexOptions.CultureInvariant, Rx);
    private static readonly Regex InputLoop = new(@"\A\s*(?:[A-Za-z_]\w*=\S*\s+)*read\b", RegexOptions.CultureInvariant, Rx);
    private static readonly Regex TimeBound = new(@"\bSECONDS\b|\bEPOCHSECONDS\b|\bdate\s+[""']?\+%s", RegexOptions.CultureInvariant, Rx);
    private static readonly Regex CanLeave = new(@"\b(?:break|exit|return)\b", RegexOptions.CultureInvariant, Rx);
    private static readonly Regex[] Compared =
    {
        new(@"\$\{?(?<v>[A-Za-z_]\w*)\}?[""']?\s+-(?:ge|gt|le|lt|eq)\b", RegexOptions.CultureInvariant, Rx),
        new(@"-(?:ge|gt|le|lt|eq)\s+[""']?\$\{?(?<v>[A-Za-z_]\w*)", RegexOptions.CultureInvariant, Rx),
        // [ $((++k)) -gt 45 ] (dry run #121, missed by the first cut)
        new(@"\$\(\(\s*(?:\+\+|--)?\s*\$?(?<v>[A-Za-z_]\w*)\s*(?:\+\+|--)?\s*\)\)[""']?\s+-(?:ge|gt|le|lt|eq)\b", RegexOptions.CultureInvariant, Rx),
        new(@"\(\(\s*\$?(?<v>[A-Za-z_]\w*)\s*(?:<=|>=|==|<|>)", RegexOptions.CultureInvariant, Rx),
        new(@"(?:<=|>=|==|<|>)\s*\$?(?<v>[A-Za-z_]\w*)\s*\)\)", RegexOptions.CultureInvariant, Rx),
    };
    private static readonly Regex[] Incremented =
    {
        new(@"\b(?<v>[A-Za-z_]\w*)=\$\(\([^)]*\b\k<v>\b", RegexOptions.CultureInvariant, Rx),
        new(@"\b(?<v>[A-Za-z_]\w*)=\$\(\s*expr\s+\$\k<v>\b", RegexOptions.CultureInvariant, Rx),
        new(@"\(\(\s*(?<v>[A-Za-z_]\w*)\s*(?:\+\+|--|\+=|-=)", RegexOptions.CultureInvariant, Rx),
        new(@"\(\(\s*(?:\+\+|--)(?<v>[A-Za-z_]\w*)", RegexOptions.CultureInvariant, Rx),
        new(@"\blet\s+[""']?(?<v>[A-Za-z_]\w*)(?:\+\+|--|\+=|-=|=)", RegexOptions.CultureInvariant, Rx),
    };

    /// <summary>Whether the loop carries a time bound: a clock read, or a counter compared where it can end the loop and moved
    /// in the loop (the same variable: a bound that names another variable is no bound).</summary>
    private static bool Bounded(string cond, string body)
    {
        if (TimeBound.IsMatch(cond) || TimeBound.IsMatch(body)) return true;
        var compared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rx in Compared)
        {
            foreach (Match m in rx.Matches(cond)) compared.Add(m.Groups["v"].Value);
            if (CanLeave.IsMatch(body))
                foreach (Match m in rx.Matches(body)) compared.Add(m.Groups["v"].Value);
        }
        if (compared.Count == 0) return false;
        var loop = cond + "\n" + body;
        return Incremented.Any(rx => rx.Matches(loop).Any(m => compared.Contains(m.Groups["v"].Value)));
    }

    /// <summary>A loop: its keyword, where it starts, its condition (or for-list) from after the keyword to its 'do', its body
    /// from after 'do' to its 'done' (positions in the command).</summary>
    internal sealed record Loop(string Kind, int Start, int CondStart, int DoAt, int BodyStart, int End);

    /// <summary>A word at command position on the neutral copy, and where it starts.</summary>
    internal sealed record CommandWord(string Word, int At);

    // after these words the next word is again a command (do sleep, then sleep, ! grep, nohup x, { x)
    private static readonly HashSet<string> Leads = new(StringComparer.Ordinal)
        { "do", "then", "else", "elif", "if", "while", "until", "!", "time", "nohup", "exec", "command", "builtin", "{", "sudo", "nice", "env" };

    /// <summary>Every word at command position in a neutral bash copy: after the start or a separator (; &amp; | ( ) newline
    /// backtick), after a word that leads a command (do, then, !, nohup ...), after an env assignment, after `timeout [opts] N`.</summary>
    internal static List<CommandWord> CommandWords(string neutral)
    {
        var list = new List<CommandWord>();
        var cmd = true;
        var skip = 0;   // words still to pass after 'timeout' (its options and its duration)
        var i = 0;
        while (i < neutral.Length)
        {
            var ch = neutral[i];
            if (ShellText.IsSeparator(ch, Shell.Bash)) { cmd = true; skip = 0; i++; continue; }
            if (char.IsWhiteSpace(ch)) { i++; continue; }
            var start = i;
            while (i < neutral.Length && !char.IsWhiteSpace(neutral[i]) && !ShellText.IsSeparator(neutral[i], Shell.Bash)) i++;
            var w = neutral[start..i];
            if (skip > 0)
            {
                if (!w.StartsWith('-')) skip = 0;
                if (skip == 0) cmd = true;
                continue;
            }
            if (!cmd) continue;
            list.Add(new CommandWord(w, start));
            if (w == "timeout") { skip = 1; cmd = false; continue; }
            cmd = Leads.Contains(w) || Regex.IsMatch(w, @"\A[A-Za-z_]\w*=", RegexOptions.None, Rx);
        }
        return list;
    }

    /// <summary>The closed loops, innermost first as each 'done' closes it. A loop never closed is not returned.</summary>
    internal static List<Loop> Loops(List<CommandWord> words)
    {
        var done = new List<Loop>();
        var open = new List<(string Kind, int Start, int CondStart, int DoAt, int BodyStart)>();
        foreach (var w in words)
        {
            switch (w.Word)
            {
                case "while" or "until" or "for" or "select":
                    open.Add((w.Word, w.At, w.At + w.Word.Length, -1, -1));
                    break;
                case "do":
                    for (var k = open.Count - 1; k >= 0; k--)
                        if (open[k].DoAt < 0) { open[k] = open[k] with { DoAt = w.At, BodyStart = w.At + 2 }; break; }
                    break;
                case "done":
                    if (open.Count == 0) break;
                    var top = open[^1];
                    open.RemoveAt(open.Count - 1);
                    if (top.DoAt >= 0) done.Add(new Loop(top.Kind, top.Start, top.CondStart, top.DoAt, top.BodyStart, w.At));
                    break;
            }
        }
        return done;
    }

    /// <summary>The first shell word of a -c argument, quotes kept: '...' (no escapes), "..." (backslash escapes), bare.</summary>
    private static string FirstWord(string s)
    {
        char q = '\0';
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (q == '\'') { if (ch == '\'') q = '\0'; continue; }
            if (q == '"') { if (ch == '\\') i++; else if (ch == '"') q = '\0'; continue; }
            if (ch == '\\') { i++; continue; }
            if (ch is '\'' or '"') { q = ch; continue; }
            if (char.IsWhiteSpace(ch)) return s[..i];
        }
        return s;
    }
}
