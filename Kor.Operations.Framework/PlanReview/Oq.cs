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
/// DOES NOT CATCH aliases, generated commands/SQL, substitutions, functions or control flow (a for-loop's literal list
/// excepted, row 10368); a path in a variable set any other way; a file written by anything but echo/printf &gt; and (row
/// 10368) cat/tee from a heredoc. An unknown path expression refuses where oq.py runs (row 10368: elsewhere it is text).
/// SAME-CLASS MISS: kor/git/grep run with an argument that IS a command (git -c alias.x='!python oq.py -i f' x) is data.
/// ROW 10368 (Ian #157387, 20 Dec; 38 of 132 plan-review refusals in 7 days were this preflight failing to READ, not a
/// plan fault): (1) a file the same command writes with cat/tee and a heredoc (cat &gt; f.sql &lt;&lt;'EOF') is credited with
/// the heredoc's text; (2) a Git Bash drive path /c/... is C:\...; $(cygpath -w X) is X; (3) a variable the command does not
/// assign is read from the environment ($TEMP, $env:TEMP); a PowerShell $name = 'literal' is an assignment; (4) shell
/// keywords do/then/else/{/time/nohup/! and xargs with its options are skipped to the command they run (do echo "..." and
/// xargs grep "..." are data); a for-loop variable's literal values are each tried for an input naming it; (5) an unresolvable,
/// missing or unreadable input refuses only where oq.py RUNS (the command word of its segment, or the script of a python
/// launcher in it) - an "oq.py -i ..." inside text (a grep pattern, a sentence) is a mention; (6) an input that does not
/// exist yet, named again elsewhere in the command (the command writes it), passes when the command never names
/// Commitment and copies no file; (7) a segment the quote lexer cannot parse is read textually: each "python ... oq.py
/// [--opt] -i &lt;path&gt;" in it is checked, and none means no run. DOES NOT COVER (new): a heredoc written by anything but
/// cat/tee; under (6), a missing input a generator writes that is not on the copy/fetch list and whose output names the
/// table only at run time (python gen.py &gt; o.sql; a variable holding the table name) passes unread; in an unparsable
/// segment, a python launcher with a valued option (python -X utf8 oq.py -i f) is not seen. Under (3) only the
/// <see cref="EnvNames"/> are read from the environment, and never a name the command itself assigns in any form.
/// D9 (26 Dec, part A 22665/22667/22669): (8) a literal cp/Copy-Item SRC DST gives DST the text of SRC (as this command
/// wrote it, else as on disk); (9) a { echo "literal"; cat f; } &gt; out group gives out the members' text when every member
/// is a literal echo or a cat of one known file (a loop, a $ or a printf in it leaves out unknown); (10) a compile-only
/// script (a leading SET NOEXEC ON, <see cref="CompileOnly"/>) inserts no board row. DOES NOT COVER (new): perl/sed/a
/// generator writing the input (21419, 22322 stay refused: not safely knowable before the command runs).
/// D9 GA (27 Dec, review 7143): (11) a file (8)-(9) or a heredoc/echo gave a text, that a LATER step may change by other
/// means (a redirect onto it, or any step naming it whose command is not a reader - sed -i, python gen.py, mv), or a cp -u
/// onto it, is unknown again: an oq.py run of it refuses (<see cref="ChangedUnread"/>); cp -n onto a file that exists keeps
/// the file's text; (12) a group member the lexer cannot read leaves the group's file unknown. DOES NOT COVER (new): a
/// step that changes the file without naming it (a script that writes it by a built name).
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
    // row 10368
    private static readonly Regex PsAssign = new(@"^\$([A-Za-z_][A-Za-z0-9_]*)[ \t]*=[ \t]*(.*)$", C, T);
    private static readonly Regex EnvRef = new(@"\$env:([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.IgnoreCase | C, T);
    private static readonly Regex MsysDrive = new(@"^/([A-Za-z])(?=/|$)", C, T);
    private static readonly Regex Cygpath = new(@"^\$\(cygpath(?:[ \t]+-[A-Za-z]+)*[ \t]+(.+?)\)$", C, T);
    private static readonly Regex AnyAssign = new(@"(?<![\w$])([A-Za-z_][A-Za-z0-9_]*)=|\$([A-Za-z_][A-Za-z0-9_]*)[ \t]*=(?!=)|\bread[ \t]+(?:-\w+[ \t]+)*([A-Za-z_][A-Za-z0-9_]*)|\bfor[ \t]+([A-Za-z_][A-Za-z0-9_]*)[ \t]+in\b", C, T);

    /// <summary>row 10368: every name the command assigns in any form (bash, PowerShell, read, for).</summary>
    public static HashSet<string> AssignedAnyForm(string command) =>
        AnyAssign.Matches(command).Select(m => Enumerable.Range(1, 4).Select(g => m.Groups[g].Value).First(v => v.Length > 0)).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static readonly Regex NamesCommitment = new(@"commitment", RegexOptions.IgnoreCase | C, T);
    private static readonly Regex CopyVerb = new(@"(?<![\w-])(?:cp|copy|copy-item|mv|move|move-item|get-content|gc|type|cat|rsync|robocopy|xcopy" +
                                                 @"|git|curl|wget|invoke-webrequest|iwr|invoke-restmethod|irm|sqlcmd|bcp|scp|ssh)(?![\w-])", RegexOptions.IgnoreCase | C, T);
    /// <summary>row 10368 (3): the variables read from this process's environment when the command does not assign them.</summary>
    public static readonly IReadOnlySet<string> EnvNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "TEMP", "TMP", "USERPROFILE", "HOME", "LOCALAPPDATA", "APPDATA", "PROGRAMDATA" };
    private static readonly Regex TextRun = new(
        @"(?:^|[\s""'(;&|])(?:[^\s""';&|]*[\\/])?(?:python(?:\d+(?:\.\d+)?)?|py)(?:\.exe)?[""']?(?:[ \t]+-[A-Za-z][^\s]*)*[ \t]+" +
        @"(?:""[^""\r\n]*?oq\.py""|'[^'\r\n]*?oq\.py'|[^\s""';&|]*oq\.py)(?:[ \t]+--?[A-Za-z][\w-]*)*?[ \t]+(?-i:-i)[ \t]+(""[^""\r\n]*""|'[^'\r\n]*'|[^\s;&|""']+)",
        RegexOptions.IgnoreCase | C, T);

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
            if (EnvAssign.IsMatch(words[i]) || word is "env" or "command" or "exec" or "do" or "then" or "else" or "{" or "time" or "nohup" or "!") i++;
            else if (word is "xargs" or "xargs.exe")
            {
                // row 10368: xargs runs the command after its own options (xargs -0 grep "...": the pattern is grep's data)
                i++;
                while (i < words.Count && words[i].StartsWith('-'))
                    i += words[i] is "-I" or "-n" or "-P" or "-d" or "-L" or "-s" or "-E" or "-a" && i + 1 < words.Count ? 2 : 1;
            }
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
        if (path is not null && Cygpath.Match(path) is { Success: true } cyg) path = cyg.Groups[1].Value.Trim('"', '\'');
        if (path is not null) path = MsysDrive.Replace(path, m => m.Groups[1].Value.ToUpperInvariant() + ":");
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
    public static string HeredocBodies(string command) => HeredocBodies(command, null);

    /// <summary>row 10368: true when a quote opened on this line text is still open at its end (Segments' quote rules).</summary>
    private static bool InsideQuotes(string line)
    {
        char? q = null;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (q is not null)
            {
                if (ch == '\\' && q == '"' && i + 1 < line.Length) { i++; continue; }
                if (ch == q) q = null;
            }
            else if (ch is '"' or '\'') q = ch;
        }
        return q is not null;
    }

    /// <summary>heredoc_bodies(), and each heredoc's (tag, body) in order into <paramref name="bodies"/> (row 10368: a cat/tee
    /// that writes a file from a heredoc is credited with the body of the heredoc its own &lt;&lt;TAG names).</summary>
    public static string HeredocBodies(string command, List<(string Tag, string Body)>? bodies)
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
            if (bodies is not null && !InsideQuotes(line)) bodies.Add((m.Groups[2].Value, body));
            out_.Append(command, pos, m.Index + m.Length - pos);
            if (RunnerFull.IsMatch(first) || RunnerPipe.IsMatch(m.Value)) out_.Append(body);
            else out_.Append('\n', body.Count(c => c == '\n'));
            pos = end.Index;
        }
        out_.Append(command, pos, command.Length - pos);
        return out_.ToString();
    }

    /// <summary>_expand(): $NAME / ${NAME} replaced by a literal the same command assigned; null when any is not one.</summary>
    public static string? Expand(string word, IReadOnlyDictionary<string, string> assigned, IReadOnlySet<string>? blocked = null)
    {
        // row 10368: $env:NAME (PowerShell) and a $NAME the command does not assign are read from this process's environment,
        // which the hook shares with the shell it guards - only the EnvNames, and never a name the command assigns in any
        // form (blocked: S=$(mktemp), read S, $S = Get-Item ...). Unset stays unresolved.
        string? Env(string n) => EnvNames.Contains(n) && !(blocked?.Contains(n) ?? false) && Environment.GetEnvironmentVariable(n) is { Length: > 0 } e ? e : null;
        if (EnvRef.IsMatch(word))
        {
            if (EnvRef.Matches(word).Any(m => Env(m.Groups[1].Value) is null)) return null;
            word = EnvRef.Replace(word, m => Env(m.Groups[1].Value)!);
        }
        string? Value(string n) => assigned.TryGetValue(n, out var v) ? v : Env(n);
        var names = VarRef.Matches(word).Select(m => m.Groups[1].Value).ToList();
        if (names.Count == 0) return word;
        if (names.Any(n => Value(n) is null)) return null;
        return VarRef.Replace(word, v => Value(v.Groups[1].Value)!);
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
    public static IEnumerable<string> InputTexts(string command, string? here) => Walk(command, here, 0, null, command);

    /// <summary>row 10368 (5): oq.py RUNS here - it is the segment's command word, or the script a python launcher in the
    /// segment runs (time/xargs/custom-launcher python ... oq.py). Anywhere else an "oq.py -i x" is text.</summary>
    public static bool RunPosition(List<string> words, int index, int start) =>
        index == start || Enumerable.Range(start, Math.Max(0, index - start)).Any(p => Python.IsMatch(Leaf(words[p])) && ScriptIndex(words, p) == index);

    /// <summary>row 10368 (6): an input that is not there yet, named again elsewhere in the command (so the command makes it),
    /// in a command that never names Commitment and copies no file - it cannot carry a board row from anywhere.</summary>
    private static bool MadeHereNotABoardRow(string root, string raw, string path)
    {
        if (File.Exists(path) || Directory.Exists(path)) return false;
        var leaf = Path.GetFileName(path);
        int Count(string s) => s.Length == 0 ? 0 : Regex.Matches(root, Regex.Escape(s), RegexOptions.IgnoreCase | C, T).Count;
        return Math.Max(Count(raw), Count(leaf)) >= 2 && !NamesCommitment.IsMatch(root) && !CopyVerb.IsMatch(root);
    }

    /// <summary>row 10368: the input's path for each value of the ONE for-loop variable it names, or null.</summary>
    private static List<string>? LoopPaths(string raw, Dictionary<string, string> assigned, Dictionary<string, List<string>> loops, string? here, IReadOnlySet<string> blocked)
    {
        var names = VarRef.Matches(raw).Select(m => m.Groups[1].Value).Where(loops.ContainsKey).Distinct().ToList();
        if (names.Count != 1) return null;
        var out_ = new List<string>();
        foreach (var value in loops[names[0]])
        {
            var scope = new Dictionary<string, string>(assigned, StringComparer.Ordinal) { [names[0]] = value };
            if (Expand(raw, scope, blocked) is not { } x || LiteralPath(x, here) is not { } p) return null;
            out_.Add(p);
        }
        return out_;
    }

    /// <summary>D9 GA: the oq.py input is a file this command made and a later step changed by means this preflight does not read.</summary>
    private static InputNotChecked ChangedUnread(string path) =>
        new($"PLAN REVIEW: the oq.py -i input {path} is written by this command and then changed by a later step this check cannot read " +
            "(sed -i, a generator, a redirect, cp -u), so its text is not known before the command runs. Write the final file first, " +
            "have it reviewed (kor plan-review review <file>), then run oq.py -i on it in its own call.");

    /// <summary>Steps that only read the files they name (a redirect in them still writes).</summary>
    private static readonly HashSet<string> ReadVerbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "cat", "type", "get-content", "gc", "grep", "egrep", "rg", "findstr", "select-string", "head", "tail", "wc", "ls", "dir",
        "stat", "test", "[", "diff", "cmp", "sha256sum", "md5sum", "file", "less", "more", "echo", "printf", "cut", "sort", "uniq",
        "date", "true", "write-output", "write-host", "cp", "copy-item", "copy", "}", "for",
    };

    private static readonly Regex RedirectWord = new(@"\A(?:\d|&)?>>?(?<p>.*)\z", C, T);

    /// <summary>D9 GA (review 7143's MINOR 4): the paths a step may change: each redirect target, and every path it names
    /// unless its command only reads (<see cref="ReadVerbs"/>; cp's own copy is handled where it is read) or runs oq.py.
    /// DOES NOT SEE: a path the step builds at run time, or a script that writes a file it does not name.</summary>
    private static IEnumerable<string> ChangedHere(List<string> words, Dictionary<string, string> assigned, string? here, IReadOnlySet<string> blocked)
    {
        string? Key(string w) => Expand(w, assigned, blocked) is { } x && x.Length > 0 ? LiteralPath(x, here) : null;
        var start = CommandIndex(words);
        var reads = start >= words.Count || ReadVerbs.Contains(Leaf(words[start])) || words.Any(w => Leaf(w) == "oq.py")
                    || Assign.IsMatch(words[0]);
        for (var i = 0; i < words.Count; i++)
        {
            if (RedirectWord.Match(words[i]) is { Success: true } r)
            {
                var target = r.Groups["p"].Value.Length > 0 ? r.Groups["p"].Value : i + 1 < words.Count ? words[++i] : null;
                if (target is not null && !target.StartsWith('&') && Key(target) is { } k) yield return k;
                continue;
            }
            if (!reads && i >= start && Key(words[i]) is { } m) yield return m;
        }
    }

    private static InputNotChecked Unresolved() =>
        new("PLAN REVIEW: cannot resolve the oq.py -i input path because the working directory or path expression is unknown. " +
            "Use a literal absolute input path or first change to an explicit absolute working directory.");

    /// <summary>row 10368 (7): a segment the quote lexer cannot read - each "python ... oq.py [--opt] -i &lt;path&gt;" in its
    /// text is checked with an absolute path; a relative or unknown path still refuses with the lexer's own words.</summary>
    private static IEnumerable<string> TextualRuns(string seg, string message, Dictionary<string, string> assigned, Dictionary<string, string> made, string root, IReadOnlySet<string> blocked, IReadOnlySet<string> spoiled)
    {
        foreach (Match m in TextRun.Matches(seg))
        {
            var raw = m.Groups[1].Value.Trim('"', '\'');
            var path = Expand(raw, assigned, blocked) is { } x ? LiteralPath(x, null) : null;
            if (path is null) throw new InputNotChecked(message);
            if (spoiled.Contains(path)) throw ChangedUnread(path);
            if (made.TryGetValue(path, out var written)) { yield return written; continue; }
            if (MadeHereNotABoardRow(root, raw, path)) continue;
            yield return ReadInput(path);
        }
    }

    private static IEnumerable<string> Walk(string command, string? here, int depth, Dictionary<string, string>? madeBefore, string root)
    {
        if (!command.ToLowerInvariant().Contains("oq.py", StringComparison.Ordinal) || !command.Contains("-i", StringComparison.Ordinal)) yield break;
        if (depth > 16)
            throw new InputNotChecked("PLAN REVIEW: command nesting around oq.py is too deep to check. Use a direct literal command and an absolute input path.");
        var bodies = new List<(string Tag, string Body)>();
        command = HeredocBodies(command, bodies);
        if (!command.ToLowerInvariant().Contains("oq.py", StringComparison.Ordinal)) yield break;
        var assigned = new Dictionary<string, string>(StringComparer.Ordinal);
        var made = new Dictionary<string, string>(madeBefore ?? new(), StringComparer.Ordinal);
        var stack = new Stack<string?>();
        var loops = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var blocked = AssignedAnyForm(root);
        List<string>? group = null;   // D9 F1.3: the members' text of an open { ...; } group
        var groupOk = false;
        var spoiled = new HashSet<string>(StringComparer.Ordinal);   // D9 GA: made files a later step changed unread
        // an append to a spoiled file stays unknown (its start is not known); a whole write makes it known again
        void Made(string key, string text, bool append = false)
        {
            if (append && spoiled.Contains(key)) return;
            made[key] = text;
            spoiled.Remove(key);
        }
        foreach (var seg in Segments(command))
        {
            List<(string Value, bool Quoted)>? tokens = null;
            string? unparsed = null;
            try { tokens = ShellWords(seg); }
            catch (InputNotChecked e) { unparsed = e.Message; }
            if (tokens is null)
            {
                // D9 GA (review 7143): a group member the lexer cannot read leaves the group's file unknown, as any other does
                if (group is not null) groupOk = false;
                foreach (var t in TextualRuns(seg, unparsed!, assigned, made, root, blocked, spoiled)) yield return t;
                continue;
            }
            var words = tokens.Select(t => t.Value).ToList();
            if (words.Count == 0) continue;
            // D9 GA (review 7143's MINOR 4): a file this command made (cp, a heredoc, an echo, a group) and a LATER step may
            // change by other means (sed -i, python gen.py > it, a redirect) is no longer known: its made text is dropped and
            // an oq.py run of it refuses. A recognised writer below sets it again.
            foreach (var key in ChangedHere(words, assigned, here, blocked).Where(made.ContainsKey).ToList())
            {
                made.Remove(key);
                spoiled.Add(key);
            }
            // D9 F1.3 (part A's 22665): { echo "..."; cat f; } > out - the file holds the group's text, when every member is
            // an echo of literal words (no $, no backquote, no option) or a cat of ONE file this command made or that exists;
            // any other member (a loop, a substitution, a printf) leaves the file unknown, as before
            if (words[0] == "}" && group is not null)
            {
                if (groupOk && words.Count == 3 && words[1] is ">" or ">>" && Expand(words[2], assigned, blocked) is { } gt && LiteralPath(gt, here) is { } gkey)
                    Made(gkey, (words[1] == ">>" ? (made.TryGetValue(gkey, out var gwas) ? gwas : File.Exists(gkey) ? Py.ReadText(gkey) : "") : "") + string.Concat(group), words[1] == ">>");
                group = null;
                continue;
            }
            if (words[0] == "{" || group is not null)
            {
                var member = words[0] == "{" ? words.Skip(1).ToList() : words;
                if (words[0] == "{") { group = new List<string>(); groupOk = true; }
                if (member.Count > 0)
                {
                    if (Leaf(member[0]) is "echo" or "echo.exe" && seg.IndexOfAny(new[] { '$', '`' }) < 0 && !member.Skip(1).Any(w => w.StartsWith('-') || w.StartsWith('>') || w.StartsWith('<')))
                        group!.Add(string.Join(" ", member.Skip(1)) + "\n");
                    else if (Leaf(member[0]) is "cat" or "cat.exe" && member.Count == 2 && Expand(member[1], assigned, blocked) is { } cx && LiteralPath(cx, here) is { } ckey
                             && (made.TryGetValue(ckey, out var ctext) || (File.Exists(ckey) && (ctext = Py.ReadText(ckey)) is not null)))
                        group!.Add(ctext!);
                    else groupOk = false;
                }
            }
            // D9 F1.3 (part A's 22669): cp SRC DST / Copy-Item SRC DST, both literal - DST holds SRC's text (SRC as this
            // command wrote it, else as it is on disk), so an unreviewed insert copied is still read and still refused
            var cps = CommandIndex(words);
            if (cps < words.Count && Leaf(words[cps]) is "cp" or "cp.exe" or "copy-item" or "copy")
            {
                var pos = words.Skip(cps + 1).Where(w => !w.StartsWith('-')).ToList();
                if (pos.Count == 2 && Expand(pos[0], assigned, blocked) is { } s0 && LiteralPath(s0, here) is { } src
                    && Expand(pos[1], assigned, blocked) is { } d0 && LiteralPath(d0, here) is { } dst)
                {
                    if (Directory.Exists(dst)) dst = Path.Combine(dst, Path.GetFileName(src));
                    var opts = words.Skip(cps + 1).Where(w => w.StartsWith('-')).Select(w => w.ToLowerInvariant()).ToList();
                    bool Has(char c, string name) => opts.Contains("--" + name) || opts.Any(o => o.Length > 1 && o[1] != '-' && o.Contains(c));
                    // D9 GA (review 7143): cp -n onto a file that exists copies nothing (the old text stays); -u may or may not
                    // copy, and a spoiled source is not known - the copy is not known either
                    var noClobber = Has('n', "no-clobber") && (made.ContainsKey(dst) || File.Exists(dst));
                    if (Has('u', "update") || spoiled.Contains(src)) { made.Remove(dst); spoiled.Add(dst); }
                    else if (!noClobber && (made.TryGetValue(src, out var stext) || (File.Exists(src) && (stext = Py.ReadText(src)) is not null))) Made(dst, stext!);
                }
            }
            // row 10368: for NAME in a b c - each literal value of the loop variable is tried for an input that names it
            if (words.Count >= 3 && words[0] == "for" && words[2] == "in" && Word.IsMatch(words[1]))
            {
                var values = words.Skip(3).ToList();
                if (values.All(v => !Unresolvable.IsMatch(v))) loops[words[1]] = values; else loops.Remove(words[1]);
                continue;
            }
            var a = words.Count <= 2 && !words[^1].StartsWith('-') ? Assign.Match(string.Join(" ", words)) : null;
            if (a is { Success: true } && (words.Count == 1 || words[0] == "export") && !Regex.IsMatch(a.Groups[2].Value, "[$`]"))
            {
                assigned[a.Groups[1].Value] = a.Groups[2].Value;
                continue;
            }
            // row 10368 (3): PowerShell $name = 'literal' (quoted, no variable, no expression)
            var ps = words.Count <= 3 && tokens[^1].Quoted ? PsAssign.Match(string.Join(" ", words)) : null;
            if (ps is { Success: true } && !Regex.IsMatch(ps.Groups[2].Value, @"[$`]|^[@(\[]"))
            {
                assigned[ps.Groups[1].Value] = ps.Groups[2].Value;
                continue;
            }
            var start = CommandIndex(words);
            // row 10368 (1): cat > f <<'EOF' / cat <<EOF >> f / tee [-a] f <<EOF - the file holds the heredoc's body
            for (var h = 0; h < words.Count; h++)
            {
                if (!words[h].StartsWith("<<", StringComparison.Ordinal) || words[h].StartsWith("<<<", StringComparison.Ordinal)) continue;
                // the tag this <<TAG (or << TAG, <<-TAG) names, matched to the next unclaimed heredoc with that tag; a heredoc
                // whose << sits inside a quoted (nested) command is never claimed here, so it cannot shift another's body
                var tag = words[h].Length > 2 ? words[h][2..].TrimStart('-').Trim() : h + 1 < words.Count ? words[h + 1] : "";
                var claim = bodies.FindIndex(b => b.Tag == tag);
                if (tag.Length == 0 || claim < 0) continue;
                var body = bodies[claim].Body;
                bodies.RemoveRange(0, claim + 1);
                var tool = start < words.Count ? Leaf(words[start]) : "";
                var targets = new List<(string Word, bool Append)>();
                if (tool is "cat" or "cat.exe")
                    for (var r = start + 1; r < words.Count; r++)
                    {
                        if (words[r] is ">" or ">>" && r + 1 < words.Count) targets.Add((words[r + 1], words[r] == ">>"));
                        else if (words[r].StartsWith(">>", StringComparison.Ordinal) && words[r].Length > 2) targets.Add((words[r][2..], true));
                        else if (words[r].StartsWith('>') && words[r].Length > 1 && words[r] != ">>") targets.Add((words[r][1..], false));
                    }
                else if (tool is "tee" or "tee.exe")
                {
                    var append = words.Skip(start + 1).Any(w => w is "-a" or "--append");
                    for (var r = start + 1; r < words.Count; r++)
                        if (!words[r].StartsWith('-') && !words[r].StartsWith("<<", StringComparison.Ordinal) && !(r > 0 && words[r - 1] == "<<"))
                            targets.Add((words[r], append));
                }
                foreach (var (word, append) in targets)
                    if (Expand(word, assigned, blocked) is { } target && LiteralPath(target, here) is { } key)
                        Made(key, append ? (made.TryGetValue(key, out var was) ? was : File.Exists(key) ? Py.ReadText(key) : "") + body : body, append);
            }
            var verb = words[0].ToLowerInvariant();
            if (Leaf(verb) is "echo" or "printf" && words.Any(w => w is ">" or ">>"))
            {
                var i = words.FindLastIndex(w => w is ">" or ">>");
                var target = i + 1 < words.Count ? Expand(words[i + 1], assigned, blocked) : null;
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
                    Made(key, text, words[i] == ">>");
                }
            }
            words = words.Select(w => w.Contains('$') ? Expand(w, assigned, blocked) ?? w : w).ToList();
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
                var runs = RunPosition(words, index, start);
                for (var arg = index + 1; arg < words.Count; arg++)
                {
                    if (words[arg] != "-i") continue;
                    if (arg + 1 == words.Count)
                    {
                        if (!runs) continue;
                        throw new InputNotChecked("PLAN REVIEW: oq.py -i has no input path. Supply a readable absolute file path.");
                    }
                    var raw = tokens[arg + 1].Value;
                    var path = LiteralPath(words[arg + 1], index == direct ? here : null);
                    var paths = path is not null ? new List<string> { path } : LoopPaths(raw, assigned, loops, index == direct ? here : null, blocked);
                    if (paths is null)
                    {
                        if (!runs) continue;
                        throw Unresolved();
                    }
                    foreach (var p in paths)
                    {
                        if (spoiled.Contains(p))
                        {
                            if (!runs) continue;
                            throw ChangedUnread(p);
                        }
                        if (made.TryGetValue(p, out var written)) { yield return written; continue; }
                        if (MadeHereNotABoardRow(root, raw, p)) continue;
                        string text;
                        try { text = ReadInput(p); }
                        catch (InputNotChecked) when (!runs) { continue; }
                        yield return text;
                    }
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
                    foreach (var t in Walk(value, nestedHere, depth + 1, made, root)) yield return t;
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

    /// <summary>oq_board_files: the inputs that INSERT a board row (or cannot be lexed), except a compile-only script
    /// (<see cref="CompileOnly"/>, D9 F1.14).</summary>
    public static IEnumerable<string> BoardFiles(string command, string? cwd)
    {
        foreach (var text in InputTexts(command, cwd ?? Environment.CurrentDirectory))
        {
            var code = SqlCode(text);
            if (code is null || (ReviewRules.BoardInsert.IsMatch(code) && !CompileOnly(text, code))) yield return text;
        }
    }

    private static readonly Regex NoExecLead = new(@"\A[\s;]*SET\s+NOEXEC\s+ON\b", RegexOptions.IgnoreCase | C, T);
    private static readonly Regex NoExecOff = new(@"\bNOEXEC\b(?!\s+ON\b)", RegexOptions.IgnoreCase | C, T);
    private static readonly Regex SqlcmdDirective = new(@"^[ \t]*(?::|!!)", RegexOptions.Multiline | C, T);

    /// <summary>D9 F1.14 (part A's 22667): a compile check of a board script - its FIRST statement is SET NOEXEC ON, no
    /// later NOEXEC that is not ON, and no sqlcmd directive line (:r, :setvar, !! ...), so nothing in it executes. oq.py
    /// hands the file to ONE sqlcmd -i session, where NOEXEC holds across GO batches (tools/SqlQuery/oq.py, read 26 Dec).
    /// <paramref name="code"/> is <see cref="SqlCode"/>'s (comments and strings masked). DOES NOT COVER: a conditional
    /// NOEXEC (IF 1=1 SET NOEXEC ON stays refused); a runner other than one sqlcmd session.</summary>
    public static bool CompileOnly(string text, string code) =>
        NoExecLead.IsMatch(code) && !NoExecOff.IsMatch(code[NoExecLead.Match(code).Length..]) && !SqlcmdDirective.IsMatch(text);
}
