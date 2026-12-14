using System.Text;
using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>A literal oq.py -i input exists, but its contents cannot safely be established before execution.</summary>
public sealed class InputNotChecked(string message) : Exception(message);

/// <summary>
/// The oq.py -i preflight of plan_review_guard.py, ported line for line: segments() (commit_scope_guard's quote-aware split),
/// shell_words, command_index, script_index, data_arguments, literal_path, heredoc_bodies, _expand, _oq_input_texts,
/// sql_code and the board filter. A Bash/PowerShell command running oq.py -i &lt;file&gt; where the file inserts into
/// oversight.Commitment (a new board row) needs a GO review of the file's text.
/// CHECKS literal oq.py (by leaf name) followed by -i at any position in a shell segment, regardless of prefix wrappers.
/// Quoted command arguments are scanned recursively, except known data arguments of echo/printf/cat/Write-Output/
/// Write-Host/Get-Content/type, kor/git/grep/rg/findstr/Select-String and Python -c. Tracks literal cd/Set-Location
/// (-Path/-LiteralPath), cd /d, pushd/popd and the payload cwd; a variable set to a literal by the same command; a .sql the
/// same command writes with echo/printf &gt; or &gt;&gt;; a heredoc body is blanked unless it feeds a shell or python.
/// DOES NOT CATCH aliases, generated commands/SQL, substitutions, functions or control flow; a path in a variable set any
/// other way; a file written by anything else (cat &gt; f.sql &lt;&lt;EOF is not credited). Unknown path expressions refuse.
/// SAME-CLASS MISS: kor/git/grep run with an argument that IS a command (git -c alias.x='!python oq.py -i f' x) is data.
/// </summary>
public static class Oq
{
    private static readonly TimeSpan T = TimeSpan.FromSeconds(2);
    private const RegexOptions C = RegexOptions.CultureInvariant;
    private static readonly Regex Heredoc = new(@"<<-?[ \t]*(['""]?)([A-Za-z_][A-Za-z0-9_]*)\1[^\n]*\n", C, T);
    private const string RunnerWord = @"(?:bash|sh|zsh|pwsh|powershell|cmd|python(?:\d+(?:\.\d+)?)?|py)(?:\.exe)?";
    private static readonly Regex RunnerFull = new(@"\A" + RunnerWord + @"\z", C, T);
    private static readonly Regex RunnerPipe = new(@"\|[ \t]*(?:\S*[\\/])?" + RunnerWord + @"\b", C, T);
    private static readonly Regex Python = new(@"\A(?:python(?:\d+(?:\.\d+)?)?|py)(?:\.exe)?\z", C, T);
    private static readonly Regex Assign = new(@"^(?:export[ \t]+)?([A-Za-z_][A-Za-z0-9_]*)=(.*)$", C, T);
    private static readonly Regex EnvAssign = new(@"^[A-Za-z_][A-Za-z0-9_]*=", C, T);
    private static readonly Regex Duration = new(@"\A\d+(?:\.\d+)?[smhd]?\z", C, T);
    private static readonly Regex VarRef = new(@"\$\{?([A-Za-z_][A-Za-z0-9_]*)\}?", C, T);
    private static readonly Regex Unresolvable = new(@"[$%*?`]|^~", C, T);
    private static readonly Regex Word = new(@"\A\w+\z", C, T);
    private static readonly string[] DataVerbs = { "echo", "printf", "cat", "write-output", "write-host", "get-content", "type",
        "kor", "kor.exe", "git", "git.exe", "grep", "egrep", "rg", "rg.exe", "findstr", "select-string" };
    private static readonly string[] Shells = { "pwsh", "pwsh.exe", "powershell", "powershell.exe", "bash", "sh", "zsh" };
    private static readonly HashSet<string> KnownSwitches = new(StringComparer.Ordinal) { "-c", "-lc", "-command", "-noprofile", "-nologo", "-noninteractive" };

    /// <summary>segments(): split on ; &amp; | and newlines OUTSIDE quotes; blank pieces dropped.</summary>
    public static List<string> Segments(string? command)
    {
        var s = command ?? "";
        var out_ = new List<string>();
        var cur = new StringBuilder();
        char? q = null;
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (q is not null)
            {
                if (ch == '\\' && q == '"' && i + 1 < s.Length) { cur.Append(s, i, 2); i++; continue; }
                if (ch == q) q = null;
                cur.Append(ch);
            }
            else if (ch is '"' or '\'') { q = ch; cur.Append(ch); }
            else if (ch is ';' or '&' or '|' or '\n') { out_.Add(cur.ToString()); cur.Clear(); }
            else cur.Append(ch);
        }
        out_.Add(cur.ToString());
        return out_.Where(x => Py.Strip(x).Length > 0).ToList();
    }

    /// <summary>shell_words(): words with their quote provenance; Windows slashes kept, nothing expanded.</summary>
    public static List<(string Value, bool Quoted)> ShellWords(string segment)
    {
        var out_ = new List<(string, bool)>();
        var value = new StringBuilder();
        char? quote = null;
        bool quoted = false, started = false;
        for (var i = 0; i < segment.Length; i++)
        {
            var ch = segment[i];
            if (quote is not null)
            {
                if (quote == '"' && ch == '\\' && i + 1 < segment.Length && segment[i + 1] == '"') { value.Append('"'); i++; continue; }
                if (ch == quote) quote = null; else value.Append(ch);
            }
            else if (ch is '"' or '\'') { quote = ch; quoted = true; started = true; }
            else if (Py.IsSpace(ch))
            {
                if (started) { out_.Add((value.ToString(), quoted)); value.Clear(); quoted = false; started = false; }
            }
            else { value.Append(ch); started = true; }
        }
        if (quote is not null)
            throw new InputNotChecked("PLAN REVIEW: cannot parse an unclosed command quote around oq.py. Use a complete literal command and an absolute input path.");
        if (started) out_.Add((value.ToString(), quoted));
        return out_;
    }

    public static string Leaf(string path) => path.Replace('\\', '/').Split('/')[^1].ToLowerInvariant();

    private static bool Slice(List<string> w, int at, string want) => at < w.Count && w[at] == want;

    /// <summary>command_index(): skip known cwd-preserving prefixes (allowances only, never to limit detection).</summary>
    public static int CommandIndex(List<string> words)
    {
        var i = 0;
        while (i < words.Count)
        {
            var word = Leaf(words[i]);
            if (EnvAssign.IsMatch(words[i]) || word is "env" or "command" or "exec") i++;
            else if (word == "timeout" && i + 1 < words.Count && Duration.IsMatch(words[i + 1])) i += 2;
            else if (word is "nice" or "sudo" && Slice(words, i + 1, word == "nice" ? "-n" : "-u") && i + 2 < words.Count) i += 3;
            else if (word == "uv" && Slice(words, i + 1, "run")) i += 2;
            else if (word is "cmd" or "cmd.exe" && Slice(words, i + 1, "/c")) i += 2;
            else break;
        }
        return i;
    }

    public static int ScriptIndex(List<string> words, int index)
    {
        if (index < words.Count && Python.IsMatch(Leaf(words[index])))
        {
            index++;
            while (index < words.Count && words[index].StartsWith('-'))
            {
                if (words[index].StartsWith("-c", StringComparison.Ordinal) || words[index].StartsWith("-m", StringComparison.Ordinal)) return words.Count;
                index += words[index] is "-X" or "-W" ? 2 : 1;
            }
        }
        return index;
    }

    public static HashSet<int> DataArguments(List<string> words, int i)
    {
        if (i >= words.Count) return new();
        var verb = Leaf(words[i]);
        if (DataVerbs.Contains(verb)) return Enumerable.Range(i + 1, words.Count - i - 1).ToHashSet();
        if (Python.IsMatch(verb))
        {
            i++;
            while (i < words.Count && words[i].StartsWith('-'))
            {
                if (words[i] == "-c") return Enumerable.Range(i + 1, words.Count - i - 1).ToHashSet();
                if (words[i].StartsWith("-c", StringComparison.Ordinal)) return Enumerable.Range(i, words.Count - i).ToHashSet();
                if (words[i] == "-m") break;
                i += words[i] is "-X" or "-W" ? 2 : 1;
            }
        }
        return new();
    }

    // ntpath (Python 3.12): a drive is 'X:' or a UNC '\\server\share'; absolute = a drive (or none) followed by a slash.
    private static string Drive(string p)
    {
        var n = p.Replace('/', '\\');
        if (n.Length >= 2 && n[1] == ':') return n[..2];
        if (n.StartsWith(@"\\", StringComparison.Ordinal) && !n.StartsWith(@"\\\", StringComparison.Ordinal))
        {
            var server = n.IndexOf('\\', 2);
            if (server < 0) return n;
            var share = n.IndexOf('\\', server + 1);
            if (share == server + 1) return "";
            return share < 0 ? n : n[..share];
        }
        return "";
    }

    /// <summary>os.path.isabs on Windows, Python 3.12.</summary>
    public static bool PyIsAbs(string p)
    {
        var rest = p.Replace('/', '\\')[Drive(p).Length..];
        return rest.StartsWith('\\');
    }

    /// <summary>literal_path(): an absolute normalized path, or null when it cannot be resolved here.</summary>
    public static string? LiteralPath(string? path, string? here)
    {
        if (string.IsNullOrEmpty(path) || path == "-" || Unresolvable.IsMatch(path)) return null;
        var drive = Drive(path);
        if (drive.Length > 0 && !PyIsAbs(path)) return null;
        try
        {
            if (PyIsAbs(path)) return Path.GetFullPath(path);
            return here is not null ? Path.GetFullPath(path, Path.GetFullPath(here)) : null;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    /// <summary>heredoc_bodies(): each heredoc body blanked unless the clause it feeds starts with a shell or python, or the
    /// rest of its line pipes into one. An unterminated heredoc is left as it is (it fails closed).</summary>
    public static string HeredocBodies(string command)
    {
        var out_ = new StringBuilder();
        var pos = 0;
        foreach (Match m in Heredoc.Matches(command))
        {
            if (m.Index < pos) continue;
            var end = new Regex(@"^[ \t]*" + Regex.Escape(m.Groups[2].Value) + @"[ \t]*$", RegexOptions.Multiline | C, T).Match(command, m.Index + m.Length);
            if (!end.Success) break;
            var lineStart = m.Index == 0 ? 0 : command.LastIndexOf('\n', m.Index - 1, m.Index) + 1;
            var line = command[lineStart..m.Index];
            var clause = Regex.Split(line, "[;&|(]")[^1];
            var split = Py.Split(clause);
            var first = split.Length > 0 ? Leaf(split[0]) : "";
            var body = command[(m.Index + m.Length)..end.Index];
            out_.Append(command, pos, m.Index + m.Length - pos);
            if (RunnerFull.IsMatch(first) || RunnerPipe.IsMatch(m.Value)) out_.Append(body);
            else out_.Append('\n', body.Count(c => c == '\n'));
            pos = end.Index;
        }
        out_.Append(command, pos, command.Length - pos);
        return out_.ToString();
    }

    /// <summary>_expand(): $NAME / ${NAME} replaced by a literal the same command assigned; null when any is not one.</summary>
    public static string? Expand(string word, IReadOnlyDictionary<string, string> assigned)
    {
        var names = VarRef.Matches(word).Select(m => m.Groups[1].Value).ToList();
        if (names.Count == 0) return word;
        if (names.Any(n => !assigned.ContainsKey(n))) return null;
        return VarRef.Replace(word, v => assigned[v.Groups[1].Value]);
    }

    private static string ReadInput(string path)
    {
        try { return Py.ReadText(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            var kind = e switch
            {
                FileNotFoundException or DirectoryNotFoundException => "FileNotFoundError",
                UnauthorizedAccessException => "PermissionError",
                _ => "OSError",
            };
            throw new InputNotChecked($"PLAN REVIEW: cannot read oq.py -i input path '{path}' ({kind}). Make the file readable and retry " +
                                      "with an explicit path; its contents must be checked before execution.");
        }
    }

    /// <summary>oq_input_texts: EVERY oq.py -i input's text, unfiltered. Raises <see cref="InputNotChecked"/>.</summary>
    public static IEnumerable<string> InputTexts(string command, string? here) => Walk(command, here, 0, null);


    private static IEnumerable<string> Walk(string command, string? here, int depth, Dictionary<string, string>? madeBefore)
    {
        if (!command.ToLowerInvariant().Contains("oq.py", StringComparison.Ordinal) || !command.Contains("-i", StringComparison.Ordinal)) yield break;
        if (depth > 16)
            throw new InputNotChecked("PLAN REVIEW: command nesting around oq.py is too deep to check. Use a direct literal command and an absolute input path.");
        command = HeredocBodies(command);
        if (!command.ToLowerInvariant().Contains("oq.py", StringComparison.Ordinal)) yield break;
        var assigned = new Dictionary<string, string>(StringComparer.Ordinal);
        var made = new Dictionary<string, string>(madeBefore ?? new(), StringComparer.Ordinal);
        var stack = new Stack<string?>();
        foreach (var seg in Segments(command))
        {
            var tokens = ShellWords(seg);
            var words = tokens.Select(t => t.Value).ToList();
            if (words.Count == 0) continue;
            var a = words.Count <= 2 && !words[^1].StartsWith('-') ? Assign.Match(string.Join(" ", words)) : null;
            if (a is { Success: true } && (words.Count == 1 || words[0] == "export") && !Regex.IsMatch(a.Groups[2].Value, "[$`]"))
            {
                assigned[a.Groups[1].Value] = a.Groups[2].Value;
                continue;
            }
            var start = CommandIndex(words);
            var verb = words[0].ToLowerInvariant();
            if (Leaf(verb) is "echo" or "printf" && words.Any(w => w is ">" or ">>"))
            {
                var i = words.FindLastIndex(w => w is ">" or ">>");
                var target = i + 1 < words.Count ? Expand(words[i + 1], assigned) : null;
                if (target is not null && LiteralPath(target, here) is { } key)
                {
                    var text = string.Join(" ", words.Skip(1).Take(i - 1));
                    if (words[i] == ">>")
                    {
                        string before;
                        if (made.TryGetValue(key, out var m) && m.Length > 0) before = m;
                        else
                        {
                            try { before = Py.ReadText(key); }
                            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { before = ""; }
                        }
                        text = before + "\n" + text;
                    }
                    made[key] = text;
                }
            }
            words = words.Select(w => w.Contains('$') ? Expand(w, assigned) ?? w : w).ToList();
            if (verb is "cd" or "set-location" or "pushd")
            {
                var args = words.Skip(1).ToList();
                if (args.Count > 0 && args[0].ToLowerInvariant() is "-path" or "-literalpath" or "--" or "/d") args = args.Skip(1).ToList();
                if (verb == "pushd") stack.Push(here);
                here = args.Count == 1 ? LiteralPath(args[0], here) : null;
            }
            else if (verb == "popd") here = stack.Count > 0 && words.Count == 1 ? stack.Pop() : null;
            else if (start < words.Count && words[start].ToLowerInvariant() is "cd" or "set-location" or "pushd" or "popd") here = null;
            var data = DataArguments(words, start);
            var direct = ScriptIndex(words, start);
            for (var index = 0; index < words.Count; index++)
            {
                if (Leaf(words[index]) != "oq.py") continue;
                for (var arg = index + 1; arg < words.Count; arg++)
                {
                    if (words[arg] != "-i") continue;
                    if (arg + 1 == words.Count) throw new InputNotChecked("PLAN REVIEW: oq.py -i has no input path. Supply a readable absolute file path.");
                    var path = LiteralPath(words[arg + 1], index == direct ? here : null)
                               ?? throw new InputNotChecked("PLAN REVIEW: cannot resolve the oq.py -i input path because the working " +
                                                            "directory or path expression is unknown. Use a literal absolute input path " +
                                                            "or first change to an explicit absolute working directory.");
                    if (made.TryGetValue(path, out var written)) { yield return written; continue; }
                    yield return ReadInput(path);
                }
            }
            for (var index = 0; index < tokens.Count; index++)
            {
                var (value, quoted) = tokens[index];
                var trailingInput = words.Skip(index + 1).Contains("-i");
                if (quoted && value.ToLowerInvariant().Contains("oq.py", StringComparison.Ordinal) && (!data.Contains(index) || trailingInput))
                {
                    if (trailingInput) value += " " + string.Join(" ", words.Skip(index + 1).Select(w => "'" + w.Replace("'", "'\"'\"'") + "'"));
                    var shell = start < words.Count ? Leaf(words[start]) : "";
                    var switches = words.Skip(start + 1).Take(Math.Max(0, index - start - 1)).Select(w => w.ToLowerInvariant()).ToHashSet();
                    var knownShell = Shells.Contains(shell);
                    var knownSwitches = switches.IsSubsetOf(KnownSwitches);
                    var nestedHere = index == start || (knownShell && knownSwitches) ? here : null;
                    foreach (var t in Walk(value, nestedHere, depth + 1, made)) yield return t;
                }
            }
        }
    }

    /// <summary>sql_code(): SQL data and comments masked in lexical order; null = an unclosed region (review required).</summary>
    public static string? SqlCode(string text)
    {
        var out_ = new StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            if (string.CompareOrdinal(text, i, "--", 0, 2) == 0)
            {
                var end = text.IndexOf('\n', i + 2);
                i = end < 0 ? text.Length : end;
                out_.Append(' ');
            }
            else if (string.CompareOrdinal(text, i, "/*", 0, 2) == 0)
            {
                int depth = 1;
                i += 2;
                while (i < text.Length && depth > 0)
                {
                    if (string.CompareOrdinal(text, i, "/*", 0, 2) == 0) { depth++; i += 2; }
                    else if (string.CompareOrdinal(text, i, "*/", 0, 2) == 0) { depth--; i += 2; }
                    else i++;
                }
                if (depth > 0) return null;
                out_.Append(' ');
            }
            else if (text[i] is '\'' or '"' or '[')
            {
                var opening = text[i];
                var closing = opening == '[' ? ']' : opening;
                i++;
                var value = new StringBuilder();
                var closed = false;
                while (i < text.Length)
                {
                    if (text[i] == closing)
                    {
                        if (i + 1 < text.Length && text[i + 1] == closing) { value.Append(closing); i += 2; continue; }
                        i++;
                        closed = true;
                        break;
                    }
                    value.Append(text[i]);
                    i++;
                }
                if (!closed) return null;
                var identifier = value.ToString();
                out_.Append(opening != '\'' && Word.IsMatch(identifier) ? "[" + identifier + "]" : " ");
            }
            else { out_.Append(text[i]); i++; }
        }
        return out_.ToString();
    }

    /// <summary>oq_board_files: the inputs that INSERT a board row (or cannot be lexed).</summary>
    public static IEnumerable<string> BoardFiles(string command, string? cwd)
    {
        foreach (var text in InputTexts(command, cwd ?? Environment.CurrentDirectory))
        {
            var code = SqlCode(text);
            if (code is null || ReviewRules.BoardInsert.IsMatch(code)) yield return text;
        }
    }
}
