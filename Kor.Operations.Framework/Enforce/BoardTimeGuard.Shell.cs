using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.PlanReview;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// COMMIT MESSAGE MODE (row 2044) and HANDOVER MODE (row 9673), ported from the Python's small non-executing shell lexer.
/// Commit: every direct git commit (git -C dir / -c k=v allowed): each -m / --message (--message=, attached -m, -am), -F - with a
/// heredoc, -m "$(cat &lt;&lt;'EOF' ... EOF)", PowerShell here-strings, -F / --file (--file=) read from the preceding cd /
/// Set-Location, else the payload cwd, with git -C applied; an unreadable message file ALLOWS. Only later_than(commit) is used.
/// Handover: text ADDED to a file whose NAME holds 'handover' and ends .md - Write: lines not already on disk; Edit / MultiEdit:
/// lines of new_string not in old_string; a command writing one ('&gt;' / '&gt;&gt;', sed -i, cp / mv / Copy-Item onto it, echo /
/// printf / tee / Set-Content / Add-Content / Out-File naming it): its heredoc bodies, the sed script with s/// patterns and
/// /regex/ addresses blanked, and the echo-family verb's words.
/// DOES NOT (the Python's list): a script building its own message; the editor; --amend with no new message; aliases, functions,
/// dynamic paths; a substitution other than cat's inline heredoc; a handover whose name lacks 'handover'; a write by a script or
/// Set-Content -Value $var. SAME-CLASS MISS: t='22:45'; git commit -m "Handover $t" at 22:35 passes.
/// </summary>
public static partial class BoardTimeGuard
{
    /// <summary>A lexer token: "word", "op" or "heredoc", its unquoted text and its offset.</summary>
    public sealed record Tok(string Kind, string Value, int At);

    private sealed class ShellParseError(string message) : Exception(message);

    private static string SubstitutionText(List<Tok> tokens) =>
        tokens.Count > 0 && tokens[0].Kind == "word" && tokens[0].Value == "cat"
            ? string.Concat(tokens.Where(t => t.Kind == "heredoc").Select(t => t.Value)) : "";

    /// <summary>Literal parts of an expandable here-string/heredoc, without executing its substitutions.</summary>
    private static string ExpandSubstitutions(string text, string tool)
    {
        var output = new StringBuilder();
        var escape = tool == "PowerShell" ? '`' : '\\';
        var i = 0;
        while (i < text.Length)
        {
            if (text[i] == escape && i + 1 < text.Length) { output.Append(text, i, 2); i += 2; }
            else if (string.CompareOrdinal(text, i, "$(", 0, 2) == 0)
            {
                var (inner, next) = ShellTokens(text, tool, i + 2, substitution: true);
                output.Append(SubstitutionText(inner));
                i = next;
            }
            else { output.Append(text[i]); i++; }
        }
        return output.ToString();
    }

    private static readonly Regex NewlineStart = new(@"\A\r?\n", C, T);

    /// <summary>Small non-executing lexer: tokens and the end offset. Heredoc bodies are data; substitutions are opaque except
    /// cat's inline heredoc. Not a shell evaluator.</summary>
    public static (List<Tok> Tokens, int End) ShellTokens(string command, string tool, int start = 0, bool substitution = false)
    {
        var tokens = new List<Tok>();
        var pending = new List<(string Delimiter, bool Tabs, bool Expand, int Slot)>();
        int i = start, depth = 0;
        var ps = tool == "PowerShell";
        var escape = ps ? '`' : '\\';
        while (i < command.Length)
        {
            var c = command[i];
            if (c is ' ' or '\t' or '\r') { i++; continue; }
            if (c == '#')
            {
                var e = command.IndexOf('\n', i);
                i = e < 0 ? command.Length : e;
                continue;
            }
            if (c == '\n')
            {
                var newline = i;
                i++;
                foreach (var (delimiter, tabs, expand, slot) in pending)
                {
                    var bodyStart = i;
                    var closed = false;
                    while (i < command.Length)
                    {
                        var end = command.IndexOf('\n', i);
                        end = end < 0 ? command.Length : end;
                        var line = command[i..end].TrimEnd('\r');
                        if ((tabs ? line.TrimStart('\t') : line) == delimiter)
                        {
                            var body = command[bodyStart..i];
                            if (tabs) body = string.Join("\n", body.Split('\n').Select(l => l.TrimStart('\t')));
                            if (expand) body = ExpandSubstitutions(body, tool);
                            // The body belongs beside its redirection, even with "&& another command" on that line.
                            tokens[slot] = new Tok("heredoc", body, bodyStart);
                            i = Math.Min(end + 1, command.Length);
                            closed = true;
                            break;
                        }
                        i = Math.Min(end + 1, command.Length);
                    }
                    if (!closed) throw new ShellParseError("unterminated heredoc");
                }
                pending.Clear();
                tokens.Add(new Tok("op", "\n", newline));
                continue;
            }
            if (";&|<>()".Contains(c))
            {
                if (c == ')' && substitution && depth == 0) return (tokens, i + 1);
                depth += c == '(' ? 1 : c == ')' ? -1 : 0;
                var op = new[] { "<<-", "<<", ">>", "&&", "||" }.FirstOrDefault(o => string.CompareOrdinal(command, i, o, 0, o.Length) == 0) ?? c.ToString();
                tokens.Add(new Tok("op", op, i));
                i += op.Length;
                continue;
            }
            var begin = i;
            char? quote = null;
            var value = new StringBuilder();
            // PowerShell here-strings have line-delimited closing quotes, not ordinary quote escaping.
            if (ps && i + 1 < command.Length && command[i] == '@' && command[i + 1] is '\'' or '"' && NewlineStart.Match(command[(i + 2)..]) is { Success: true } opening)
            {
                var q = command[i + 1];
                var bodyStart = i + 2 + opening.Length;
                var rest = command[bodyStart..];
                var close = Regex.Match(rest, "(?m)^" + Regex.Escape(q + "@") + @"(?=\s|;|$)", C, T);
                if (!close.Success) throw new ShellParseError("unterminated here-string");
                var body = rest[..close.Index].TrimEnd('\r', '\n');
                if (q == '"') body = ExpandSubstitutions(body, tool);
                tokens.Add(new Tok("word", body, begin));
                i = bodyStart + close.Index + close.Length;
                continue;
            }
            while (i < command.Length)
            {
                c = command[i];
                if (quote is null && (Py.IsSpace(c) || ";&|<>()".Contains(c))) break;
                if (c == quote)
                {
                    if (ps && quote == '\'' && i + 1 < command.Length && command[i + 1] == '\'') { value.Append('\''); i += 2; continue; }
                    quote = null;
                    i++;
                }
                else if (quote is null && c is '"' or '\'') { quote = c; i++; }
                else if (c == escape && quote != '\'' && i + 1 < command.Length)
                {
                    var nxt = command[i + 1];
                    if (!ps && quote == '"' && !"$`\"\\\n".Contains(nxt)) { value.Append(c); i++; }
                    else
                    {
                        if (nxt != '\n') value.Append(nxt);
                        i += 2;
                    }
                }
                else if (quote != '\'' && string.CompareOrdinal(command, i, "$(", 0, 2) == 0)
                {
                    var (inner, next) = ShellTokens(command, tool, i + 2, substitution: true);
                    // Keep literal heredoc text, including typed times, inside $(cat <<EOF).
                    value.Append(SubstitutionText(inner));
                    i = next;
                }
                else { value.Append(c); i++; }
            }
            if (quote is not null) throw new ShellParseError("unterminated quote");
            var word = value.ToString();
            if (tokens.Count > 0 && tokens[^1].Kind == "op" && tokens[^1].Value is "<<" or "<<-")
            {
                var raw = command[begin..i];
                var expand = !raw.Any(ch => ch is '\'' or '"' or '\\');
                pending.Add((word, tokens[^1].Value == "<<-", expand, tokens.Count + 1));
                tokens.Add(new Tok("word", word, begin));
                tokens.Add(new Tok("heredoc", "", begin));
            }
            else tokens.Add(new Tok("word", word, begin));
        }
        if (substitution || pending.Count > 0) throw new ShellParseError("unterminated substitution or heredoc");
        return (tokens, i);
    }

    private static readonly HashSet<string> CommandOps = new(StringComparer.Ordinal) { ";", "\n", "&&", "||", "|", "&", "(", ")" };

    /// <summary>The command lists of a shell text: tokens split on ; newline &amp;&amp; || | &amp; ( ).</summary>
    public static IEnumerable<List<Tok>> ShellCommands(string command, string tool)
    {
        var words = new List<Tok>();
        foreach (var token in ShellTokens(command, tool).Tokens)
        {
            if (token.Kind == "op" && CommandOps.Contains(token.Value))
            {
                if (words.Count > 0) yield return words;
                words = new List<Tok>();
            }
            else words.Add(token);
        }
        if (words.Count > 0) yield return words;
    }

    private static List<string> Args(List<Tok> words) => words.Where(w => w.Kind == "word").Select(w => w.Value).ToList();

    /// <summary>Commit mode's location: the payload cwd, then every actual cd / Set-Location before <paramref name="upto"/>
    /// (never a quoted echo/grep mention).</summary>
    private static string ShellBase(string command, int upto, string? cwd, string tool)
    {
        var b = string.IsNullOrEmpty(cwd) ? Environment.CurrentDirectory : cwd;
        foreach (var words in ShellCommands(command, tool))
        {
            if (words[0].At >= upto) break;
            var args = Args(words);
            if (args.Count > 0 && args[0].ToLowerInvariant() is "cd" or "set-location")
            {
                var paths = args.Skip(1).Where(a => a.ToLowerInvariant() is not ("--" or "-path" or "-literalpath")).ToList();
                if (paths.Count == 1 && !paths[0].Contains('$')) b = Join(b, Native(paths[0]));
            }
        }
        return b;
    }

    /// <summary>One direct git commit: its message texts, the message files named, and those that could not be read.</summary>
    public sealed record Commit(List<string> Texts, List<string> Files, List<string> Unreadable);

    private static readonly Regex ShortMessage = new(@"\A-[aevqns]*([mF])(.*)\z", RegexOptions.Singleline | C, T);
    private static readonly HashSet<string> GlobalValued = new(StringComparer.Ordinal) { "-C", "-c", "--git-dir", "--work-tree", "--namespace", "--config-env" };
    private static readonly HashSet<string> CommitValued = new(StringComparer.Ordinal)
    {
        "-C", "-c", "--reuse-message", "--reedit-message", "--author", "--date", "--cleanup", "-t", "--template", "--fixup", "--squash",
        "--pathspec-from-file",
    };

    /// <summary>One record per direct git commit in the command. readFiles=false names message files without reading them.</summary>
    public static List<Commit> CommitMessages(string? command, string? cwd = null, string tool = "Bash", bool readFiles = true)
    {
        var commits = new List<Commit>();
        command ??= "";
        foreach (var words in ShellCommands(command, tool))
        {
            var args = Args(words);
            if (args.Count == 0 || args[0].Replace('\\', '/').Split('/')[^1].ToLowerInvariant() is not ("git" or "git.exe")) continue;
            var b = ShellBase(command, words[0].At, cwd, tool);
            var i = 1;
            while (i < args.Count && args[i].StartsWith('-'))
            {
                var option = args[i];
                if (GlobalValued.Contains(option))
                {
                    if (i + 1 >= args.Count) break;
                    if (option == "-C") b = Join(b, Native(args[i + 1]));
                    i += 2;
                }
                else
                {
                    if (option.StartsWith("-C", StringComparison.Ordinal)) b = Join(b, Native(option[2..]));
                    i++;
                }
            }
            if (i >= args.Count || args[i] != "commit") continue;
            var entry = new Commit(new(), new(), new());
            commits.Add(entry);
            i++;
            while (i < args.Count && args[i] != "--")
            {
                var option = args[i];
                string? attached = null, mode = null;
                var key = option.Split('=', 2)[0];
                if (key is "--message" or "--file")
                {
                    mode = option.StartsWith("--message", StringComparison.Ordinal) ? "m" : "F";
                    if (option.Contains('=')) attached = option.Split('=', 2)[1];
                }
                else if (ShortMessage.Match(option) is { Success: true } sm)
                {
                    mode = sm.Groups[1].Value;
                    attached = sm.Groups[2].Value.Length > 0 ? sm.Groups[2].Value : null;
                }
                if (mode is not null)
                {
                    if (attached is null)
                    {
                        i++;
                        if (i >= args.Count) break;
                        attached = args[i];
                    }
                    if (mode == "m") entry.Texts.Add(attached);
                    else if (attached == "-") entry.Texts.AddRange(words.Where(w => w.Kind == "heredoc").Select(w => w.Value));
                    else
                    {
                        var path = Join(b, Native(attached));
                        entry.Files.Add(path);
                        if (readFiles)
                        {
                            try { entry.Texts.Add(Read(path)); }
                            catch (Unreadable) { entry.Unreadable.Add(path); }
                        }
                    }
                }
                else if (CommitValued.Contains(option)) i++;
                i++;
            }
        }
        return commits;
    }

    /// <summary>The commit-message refusal, or null.</summary>
    public static string? JudgeCommit(string command, DateTime now, string? cwd = null, string tool = "Bash")
    {
        var bad = CommitMessages(command, cwd, tool).SelectMany(c => c.Texts).SelectMany(t => LaterThan(t, now, commit: true)).ToList();
        if (bad.Count == 0) return null;
        return $"BOARD TIME GUARD, commit message mode (row 2044, mistake #142): git commit carries a time that has not happened yet - {Listed(bad)}; " +
               $"now is {now.ToString("dd MMM yyyy HH:mm:ss", CultureInfo.InvariantCulture)}. Take the time from date in the same command " +
               "(t=$(date +%H:%M); git commit -m \"... $t ...\"), or write the time already read.";
    }

    // ---- row 9673: text ADDED to a handover file ------------------------------------------------------------------------------
    private static readonly Regex HandoverNameRe = new(@"handover[^/\\\s""']*\.md$", I, T);
    private static readonly Regex HandoverInCmdRe = new(@"handover[^/\\\s""';|&<>]*\.md\b", I, T);
    private static readonly string[] ContentVerbs = { "echo", "printf", "set-content", "add-content", "out-file", "tee", "write-output" };
    private static readonly string[] CopyVerbs = { "cp", "mv", "copy-item", "move-item", "copy", "move" };

    public static bool IsHandover(string? path) => HandoverNameRe.IsMatch((path ?? "").Replace('\\', '/').Split('/')[^1]);

    /// <summary>Python str.splitlines().</summary>
    private static List<string> SplitLines(string s)
    {
        var lines = new List<string>();
        var start = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c is '\n' or '\r' or '\v' or '\f' or '\x1c' or '\x1d' or '\x1e' or '\x85' or '\u2028' or '\u2029')
            {
                lines.Add(s[start..i]);
                if (c == '\r' && i + 1 < s.Length && s[i + 1] == '\n') i++;
                start = i + 1;
            }
        }
        if (start < s.Length) lines.Add(s[start..]);
        return lines;
    }

    /// <summary>Lines of new that old does not hold (stripped), joined: untouched older text is never judged.</summary>
    private static string Added(string? old, string? @new)
    {
        var have = SplitLines(old ?? "").Select(Py.Strip).ToHashSet(StringComparer.Ordinal);
        return string.Join("\n", SplitLines(@new ?? "").Where(l => Py.Strip(l).Length > 0 && !have.Contains(Py.Strip(l))));
    }

    private static string? JsonString(System.Text.Json.JsonElement e, string name) =>
        e.ValueKind == System.Text.Json.JsonValueKind.Object && e.TryGetProperty(name, out var v)
            ? v.ValueKind switch
            {
                System.Text.Json.JsonValueKind.String => v.GetString(),
                System.Text.Json.JsonValueKind.Null => null,
                _ => throw new FormatException(name + " is not text"),   // the Python's AttributeError: the hook allows
            }
            : null;

    /// <summary>The text a Write / Edit / MultiEdit adds to a handover file; "" for any other file.</summary>
    public static string HandoverEditText(string tool, System.Text.Json.JsonElement ti)
    {
        var path = JsonString(ti, "file_path") ?? "";
        if (!IsHandover(path)) return "";
        switch (tool)
        {
            case "Write":
                string old;
                try { old = Py.ReadText(path); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { old = ""; }   // a new handover: every line is added
                return Added(old, JsonString(ti, "content") ?? "");
            case "Edit":
                return Added(JsonString(ti, "old_string"), JsonString(ti, "new_string"));
            case "MultiEdit":
                if (!ti.TryGetProperty("edits", out var edits) || edits.ValueKind != System.Text.Json.JsonValueKind.Array) return "";
                return string.Join("\n", edits.EnumerateArray().Where(e => e.ValueKind == System.Text.Json.JsonValueKind.Object)
                    .Select(e => Added(JsonString(e, "old_string"), JsonString(e, "new_string"))));
            default:
                return "";
        }
    }

    private static readonly Regex SedSRe = new(@"(?<![A-Za-z])s([^\w\s\\])((?:\\.|(?!\1).)*)\1", RegexOptions.Singleline | C, T);
    private static readonly Regex SedAddrRe = new(@"(^|[;\n{}!,])(\s*)/((?:\\.|[^/\n])*)/", C, T);

    /// <summary>A sed script with its s/// PATTERNS and /regex/ addresses blanked: what remains is replacement and i/a/c text.</summary>
    private static string SedAdded(string script)
    {
        script = SedSRe.Replace(script, m => "s" + m.Groups[1].Value + new string(' ', m.Groups[2].Length) + m.Groups[1].Value);
        return SedAddrRe.Replace(script, m => m.Groups[1].Value + m.Groups[2].Value + "/" + new string(' ', m.Groups[3].Length) + "/");
    }

    private static (bool InPlace, List<string> Scripts, List<string> Files) SedScripts(List<string> args)
    {
        var inPlace = false;
        var scripts = new List<string>();
        var rest = new List<string>();
        var i = 1;
        while (i < args.Count)
        {
            var a = args[i];
            if (a is "-e" or "--expression" && i + 1 < args.Count) { scripts.Add(args[i + 1]); i += 2; continue; }
            if (a.StartsWith("--expression=", StringComparison.Ordinal)) scripts.Add(a.Split('=', 2)[1]);
            else if (a is "-f" or "--file") { i += 2; continue; }
            else if (a.StartsWith("-i", StringComparison.Ordinal) || a.StartsWith("--in-place", StringComparison.Ordinal)) inPlace = true;
            else if (a.StartsWith('-') && a.Length > 1) inPlace = inPlace || (a[1..].Contains('i') && !a.StartsWith("--", StringComparison.Ordinal));
            else rest.Add(a);
            i++;
        }
        if (scripts.Count == 0 && rest.Count > 0) { scripts = new List<string> { rest[0] }; rest = rest.Skip(1).ToList(); }
        return (inPlace, scripts, rest);
    }

    /// <summary>The text a Bash / PowerShell command adds to a handover file; "" when it writes none (as far as its text shows).</summary>
    public static string HandoverCommandText(string? command, string tool)
    {
        if (!HandoverInCmdRe.IsMatch(command ?? "")) return "";
        var pieces = new List<string>();
        var heredocs = new List<string>();
        var writes = false;
        foreach (var words in ShellCommands(command!, tool))
        {
            var args = Args(words);
            heredocs.AddRange(words.Where(w => w.Kind == "heredoc").Select(w => w.Value));
            if (args.Count == 0) continue;
            var verb = args[0].Replace('\\', '/').Split('/')[^1].ToLowerInvariant();
            var redirected = words.Select((w, j) => (w, j)).Any(x => x.w.Kind == "op" && x.w.Value is ">" or ">>" && x.j + 1 < words.Count
                                                                     && words[x.j + 1].Kind == "word" && IsHandover(words[x.j + 1].Value));
            var names = args.Skip(1).Where(IsHandover).ToList();
            if (verb == "sed")
            {
                var (inPlace, scripts, files) = SedScripts(args);
                if ((inPlace && files.Any(IsHandover)) || redirected)
                {
                    writes = true;
                    pieces.AddRange(scripts.Select(SedAdded));
                }
                continue;
            }
            if (CopyVerbs.Contains(verb) && IsHandover(args[^1])) writes = true;
            else if (ContentVerbs.Contains(verb) && (redirected || names.Count > 0))
            {
                writes = true;
                pieces.AddRange(args.Skip(1).Where(a => !IsHandover(a) && !(a.StartsWith('-') && !a.Contains(' '))));
            }
            else if (redirected) writes = true;
        }
        if (!writes) return "";
        return string.Join("\n", pieces.Concat(heredocs));
    }

    /// <summary>The handover refusal for text a write adds, or null.</summary>
    public static string? JudgeHandover(string? text, DateTime now, string how)
    {
        var bad = string.IsNullOrEmpty(text) ? new List<Found>() : LaterThan(text, now, commit: true);
        if (bad.Count == 0) return null;
        return $"BOARD TIME GUARD, handover mode (row 9673, #151111/#151112): this {how} adds a time to a handover that has not happened yet - {Listed(bad)}; " +
               $"now is {Hm(now)}. A handover stamp is read off `date` in the same command ('date read HH:MM' is the clock's minute, " +
               "never rounded up); a minute window may not start after now. A bare time from an earlier day: put its date on it.";
    }
}
