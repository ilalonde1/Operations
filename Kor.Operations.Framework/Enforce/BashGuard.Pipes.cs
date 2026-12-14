using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

public static partial class BashGuard
{
    // ---- a publish/deploy script piped --------------------------------------------------------------------------------

    public const string PublishReason =
        "A publish/deploy script piped without reading its exit code: the pipe's result replaces the script's, so a failed deploy " +
        "reads as a successful one (2026-10-19: eight green build lines from publish.ps1 that never reached the share, reported as " +
        "published). Assign it instead - `$out = .\\build\\publish.ps1 2>&1` - then check $LASTEXITCODE and print what you need " +
        "from $out. Or run it unpiped.";

    private static readonly Regex PublishScript = new(
        @"\A(?:\.\s+)?[""']?(?:[A-Za-z]:)?[^\s'"";|&]*\b(?:publish|deploy)[A-Za-z0-9._-]*\.ps1\b" +
        @"|\A[""']?(?:[^\s""']*[\\/])?(?:pwsh|powershell)(?:\.exe)?[""']?\s(?:[^|]*?\s)?-(?:File|FilePath)\s+[""']?(?:[A-Za-z]:)?[^\s'"";|&]*\b(?:publish|deploy)[A-Za-z0-9._-]*\.ps1\b",
        I, Rx);
    private static readonly Regex SubShellCommand = new(
        @"\A[""']?(?:[^\s""']*[\\/])?(?<sh>bash|sh|pwsh|powershell)(?:\.exe)?[""']?(?:\s+-(?!c\b|Command\b)\w+(?:\s+(?!-)[^\s""']+)?)*\s+(?:-c|-Command)\s+(?<arg>[\s\S]+)\z",
        I, Rx);

    /// <summary>
    /// KEPT WHOLE (judged 2 R / 1 W since 21 Nov; the wrong one, 16115, was a kor record whose quoted text named a deploy).
    /// CHECKS: a top-level piece whose program is a publish*/deploy*.ps1 (by path, &amp;, or .), or pwsh/powershell -File one,
    /// followed by a single | - also inside a pwsh -Command / bash -c string. ALLOWS: any command that mentions pipefail or
    /// $LASTEXITCODE (as before); the name as an argument to a reader; a mention in quotes (16115 now passes).
    /// DOES NOT: see a run through a variable or Invoke-Expression; a wrapper not named publish*/deploy*; a script that exits 0 on
    /// failure. SAME-CLASS MISS: `$s = '.\publish.ps1'; &amp; $s | tail` - the name is nowhere near the pipe.
    /// </summary>
    internal static Refusal? PublishPipe(string command, Shell shell, List<Piece> pieces, int depth = 0)
    {
        if (Regex.IsMatch(command, "pipefail|LASTEXITCODE", I, Rx)) return null;
        foreach (var p in pieces)
        {
            var head = p.Head;
            if (p.After == "|" && PublishScript.IsMatch(head)) return Refuse(PublishReason, head);
            if (depth < 2 && SubShellCommand.Match(head) is { Success: true } sub)
            {
                var inner = CommandSegments.InnerCommand(sub.Groups["arg"].Value.Trim(), "-c", sub.Groups["sh"].Value);
                var sh = sub.Groups["sh"].Value.ToLowerInvariant() is "pwsh" or "powershell" ? Shell.PowerShell : Shell.Bash;
                if (inner is not null && PublishPipe(inner, sh, Pieces(inner, sh), depth + 1) is { } r) return r;
            }
        }
        return null;
    }

    // ---- a dotnet build/test/publish piped into a filter that hides a failure --------------------------------------------

    public const string PipedReason =
        "A dotnet build/test/publish piped without pipefail: the pipe's exit code replaces the build's (2026-10-14: four CS0104 " +
        "errors reported as a green build; tests and PNGs then ran on stale binaries). Narrowed 14 Dec: refused only because this " +
        "pipe, run over a failed build's or test's output, lets no failure line through (an error CS, Build FAILED, Error(s), " +
        "Failed!, [FAIL], an Assert or a stack line), so a failure would read as quiet success. Prefix the command with `set -o " +
        "pipefail &&`, read ${PIPESTATUS[0]} in the very next command (PowerShell: $LASTEXITCODE), filter for the outcome " +
        "(grep -E \"error|Build succeeded|Passed!|Failed!\", tail), or do not pipe it.";

    private static readonly Regex PipefailOn = new(@"(?:^|[;&|({\n]|\b(?:do|then|else)\b)\s*set\s+-[A-Za-z]*o\s+pipefail\b", RegexOptions.Multiline | RegexOptions.CultureInvariant, Rx);
    private static readonly Regex PipefailOff = new(@"(?:^|[;&|({\n]|\b(?:do|then|else)\b)\s*set\s+\+o\s+pipefail\b", RegexOptions.Multiline | RegexOptions.CultureInvariant, Rx);

    /// <summary>
    /// NARROWED 14 Dec (judged 2 R / 34 W since 21 Nov). The rights: 17119 `dotnet build ... | grep -i warning | ... | head`
    /// (a failed build prints no warning line and reads as 'no warnings') and 9009 `dotnet test -v q ... | grep -A6 "Error
    /// Message"` (at -v q there is no Error Message block - measured 14 Dec - so a failure prints nothing). The wrongs: filters that print the
    /// outcome (grep -E "error|Build succeeded", "Passed!|Failed!", tail, Select-Object -Last), diagnostic reads whose filter
    /// passes the Assert / stack / Error Message lines, PowerShell commands reading $LASTEXITCODE, a loop that set pipefail after
    /// `do`, --help.
    /// CHECKS: a top-level dotnet build|test|publish piece followed by a single |, and the rest of its pipeline.
    /// ALLOWS: --help/-h/-?/--list-tests; bash `set -[x]o pipefail` earlier in the command (after ; &amp;&amp; ( { newline do then
    /// else) not undone by set +o pipefail; a PIPESTATUS read, not in single quotes, in the piece right after the pipeline;
    /// PowerShell $LASTEXITCODE anywhere after the build; and a pipe that, SIMULATED over a canned failed output (a failed build;
    /// for dotnet test also a failed test, and a failed build unless --no-build), lets at least one failure line through in
    /// some scenario - grep/Select-String patterns run as regexes (BRE \| \( converted, -i -v -E -F -w -x -o -A -B -C -m -c -q),
    /// head/tail/Select-Object -First/-Last/-Skip counted, cut/sort/uniq/tee/sed (not -n)/Out-String/Format-*/ForEach-Object
    /// passed through. Anything else (awk, wc, sed -n, a file argument to grep) counts as hiding.
    /// DOES NOT: run the build or read its real output (dotnet's output varies by verbosity and version; the canned one has the
    /// summary lines too, so -v q filters for Error(s) pass); see a build through a variable, alias or bash -c string; follow
    /// shell control flow (a pipefail set in a branch never taken still counts).
    /// SAME-CLASS MISS: `dotnet test X | grep -E "Passed!|Failed!"` without --no-build passes, though a compile failure prints
    /// neither line - judged wrong 9 times: an absent summary reads as absent, not as success.
    /// </summary>
    internal static Refusal? PipedBuild(string command, Shell shell, List<Piece> pieces)
    {
        var neutral = ShellText.Neutralise(command, shell).Neutral;
        for (var k = 0; k < pieces.Count; k++)
        {
            var p = pieces[k];
            if (p.After != "|" || !IsDotnet(p.Head, out var verb)) continue;
            if (Regex.IsMatch(p.Head, @"(?:^|\s)(?:--help|-h|-\?|--list-tests)(?=\s|\z)", RegexOptions.None, Rx)) continue;
            var filters = new List<Piece>();
            var j = k + 1;
            for (; j < pieces.Count; j++)
            {
                filters.Add(pieces[j]);
                if (pieces[j].After != "|") break;
            }
            if (shell == Shell.PowerShell)
            {
                if (Regex.IsMatch(command[p.Start..], @"\$LASTEXITCODE\b", I, Rx)) continue;
            }
            else
            {
                var prior = neutral[..Math.Min(p.Start, neutral.Length)];
                var on = PipefailOn.Matches(prior).Select(m => m.Index + m.Length).DefaultIfEmpty(-1).Max();
                var off = PipefailOff.Matches(prior).Select(m => m.Index + m.Length).DefaultIfEmpty(-1).Max();
                if (on > off && !ClosedScope(prior, on)) continue;
                // the element the build is in its pipeline (printf x | dotnet build | tail: element 1)
                var index = 0;
                for (var b = k - 1; b >= 0 && pieces[b].After == "|"; b--) index++;
                if (j + 1 < pieces.Count && ReadsPipestatus(pieces[j + 1].Text, index)) continue;
            }
            if (FailureShows(verb, p.Head, filters.Select(f => f.Head).ToList(), shell)) continue;
            return Refuse(PipedReason, p.Head + " | " + string.Join(" | ", filters.Select(f => f.Head)));
        }
        return null;
    }

    /// <summary>A PIPESTATUS read of the build's own element (or all of them), not in single quotes: $PIPESTATUS is element 0.</summary>
    private static bool ReadsPipestatus(string piece, int index)
    {
        var mask = SingleQuoted(piece, Shell.Bash);
        foreach (Match m in Regex.Matches(piece, @"\$PIPESTATUS\b(?!\w)|\$\{PIPESTATUS(?:\[(?<i>\d+|[@*])\])?\}", RegexOptions.None, Rx))
        {
            if (mask[m.Index]) continue;
            var e = m.Groups["i"].Success ? m.Groups["i"].Value : "0";
            if (e is "@" or "*" || int.Parse(e, System.Globalization.CultureInfo.InvariantCulture) == index) return true;
        }
        return false;
    }

    /// <summary>Whether the set at <paramref name="at"/> sits in a ( ) group closed before the build: `(set -o pipefail); ...`.</summary>
    private static bool ClosedScope(string prior, int at)
    {
        var depth = 0;
        for (var i = at; i < prior.Length; i++)
        {
            if (prior[i] == '(') depth++;
            else if (prior[i] == ')' && --depth < 0) return true;
        }
        return false;
    }

    /// <summary>A canned output line, and whether it only appears when the build or test failed.</summary>
    internal sealed record Line(string Text, bool Failure);

    internal static readonly Line[] FailedBuild =
    {
        new("  Determining projects to restore...", false),
        new("  All projects are up-to-date for restore.", false),
        new("  Kor.Lib -> C:\\src\\Kor.Lib\\bin\\Debug\\net8.0\\Kor.Lib.dll", false),
        new("C:\\src\\Kor.App\\Thing.cs(12,5): error CS0104: 'Path' is an ambiguous reference between 'System.IO.Path' and 'Kor.Path' [C:\\src\\Kor.App\\Kor.App.csproj]", true),
        new("", false),
        new("Build FAILED.", true),
        new("", false),
        new("C:\\src\\Kor.App\\Thing.cs(12,5): error CS0104: 'Path' is an ambiguous reference between 'System.IO.Path' and 'Kor.Path' [C:\\src\\Kor.App\\Kor.App.csproj]", true),
        new("    0 Warning(s)", false),
        new("    1 Error(s)", true),
        new("", false),
        new("Time Elapsed 00:00:02.15", false),
    };

    internal static readonly Line[] FailedTest =
    {
        new("  Determining projects to restore...", false),
        new("  All projects are up-to-date for restore.", false),
        new("  Kor.App.Tests -> C:\\src\\Kor.App.Tests\\bin\\Debug\\net8.0\\Kor.App.Tests.dll", false),
        new("Test run for C:\\src\\Kor.App.Tests\\bin\\Debug\\net8.0\\Kor.App.Tests.dll (.NETCoreApp,Version=v8.0)", false),
        new("VSTest version 17.11.1 (x64)", false),
        new("", false),
        new("Starting test execution, please wait...", false),
        new("A total of 1 test files matched the specified pattern.", false),
        new("[xUnit.net 00:00:00.61]     Kor.App.Tests.ThingTests.ItWorks [FAIL]", true),
        new("  Failed Kor.App.Tests.ThingTests.ItWorks [12 ms]", true),
        new("  Error Message:", true),
        new("   Assert.Equal() Failure: Values differ", true),
        new("Expected: 1", true),
        new("Actual:   2", true),
        new("  Stack Trace:", true),
        new("     at Kor.App.Tests.ThingTests.ItWorks() in C:\\src\\Kor.App.Tests\\ThingTests.cs:line 12", true),
        new("   at System.RuntimeMethodHandle.InvokeMethod(Object target, Void** arguments, Signature sig, Boolean isConstructor)", true),
        new("", false),
        new("Failed!  - Failed:     1, Passed:    10, Skipped:     0, Total:    11, Duration: 2 s - Kor.App.Tests.dll (net8.0)", true),
    };

    /// <summary>dotnet test -v q, as measured 14 Dec (a failing Fact, SDK 8, VSTest 17.11.2): the [FAIL] line and the summary,
    /// no Error Message / Assert / stack block. So `-v q ... | grep -A6 "Error Message"` (9009, judged right) shows nothing,
    /// while the same grep at default verbosity (16650, 17065, judged wrong) shows the failure.</summary>
    internal static readonly Line[] FailedTestQuiet =
    {
        new("Test run for C:\\src\\Kor.App.Tests\\bin\\Debug\\net8.0\\Kor.App.Tests.dll (.NETCoreApp,Version=v8.0)", false),
        new("A total of 1 test files matched the specified pattern.", false),
        new("[xUnit.net 00:00:02.50]     Kor.App.Tests.ThingTests.ItWorks [FAIL]", true),
        new("", false),
        new("Failed!  - Failed:     1, Passed:    10, Skipped:     0, Total:    11, Duration: 2 s - Kor.App.Tests.dll (net8.0)", true),
    };

    private static readonly Regex QuietRun = new(@"(?:^|\s)(?:-v|--verbosity)[\s:=]+q(?:uiet)?\b", I, Rx);
    private static readonly Regex ConsoleDetail = new(@"--logger\s+[""']?console;verbosity=(?:n|normal|d|detailed|diag|diagnostic)\b", I, Rx);

    /// <summary>Whether some canned failed output, run through the filters, still shows a failure line.</summary>
    internal static bool FailureShows(string verb, string call, IReadOnlyList<string> filters, Shell shell)
    {
        var scenarios = new List<Line[]>();
        if (verb == "test")
        {
            scenarios.Add(QuietRun.IsMatch(call) && !ConsoleDetail.IsMatch(call) ? FailedTestQuiet : FailedTest);
            if (!Regex.IsMatch(call, @"--no-build\b", RegexOptions.None, Rx)) scenarios.Add(FailedBuild);
        }
        else scenarios.Add(FailedBuild);
        foreach (var lines in scenarios)
        {
            List<Line>? cur = lines.ToList();
            foreach (var f in filters)
            {
                cur = Filter(cur, f, shell);
                if (cur is null) break;
            }
            if (cur is not null && cur.Any(l => l.Failure)) return true;
        }
        return false;
    }

    /// <summary>One filter over the lines; null = it hides everything we can model (unknown program, a count, a file read).</summary>
    internal static List<Line>? Filter(List<Line> lines, string filter, Shell shell)
    {
        var w = Words(filter, shell);
        if (w.Count == 0) return null;
        var prog = Program(w[0]);
        switch (prog)
        {
            case "grep" or "egrep" or "fgrep": return Grep(lines, w, prog);
            case "select-string" or "sls": return SelectString(lines, w);
            case "head": return Take(lines, w, first: true);
            case "tail": return Take(lines, w, first: false);
            case "select-object" or "select":
            {
                List<Line>? r = lines;
                for (var k = 1; k < w.Count; k++)
                {
                    var o = w[k].ToLowerInvariant();
                    if (k + 1 >= w.Count || !int.TryParse(w[k + 1], out var n)) continue;
                    if (o == "-first") r = r.Take(n).ToList();
                    else if (o == "-last") r = r.Skip(Math.Max(0, r.Count - n)).ToList();
                    else if (o == "-skip") r = r.Skip(n).ToList();
                }
                return r;
            }
            case "sed" when !w.Skip(1).Any(x => Regex.IsMatch(x, @"\A-[A-Za-z]*n[A-Za-z]*\z", RegexOptions.None, Rx)): return lines;
            case "cut" or "sort" or "uniq" or "tee" or "tr" or "cat" or "out-string" or "out-host" or "write-output" or "tee-object"
                or "format-table" or "ft" or "format-list" or "fl" or "foreach-object" or "%" or "set-variable" or "out-default" or "where-object" or "?":
                return lines;
            default: return null;
        }
    }

    private static List<Line>? Take(List<Line> lines, List<string> w, bool first)
    {
        var n = 10;
        var from = -1;
        for (var k = 1; k < w.Count; k++)
        {
            var a = w[k];
            Match m;
            if ((m = Regex.Match(a, @"\A-(\d+)\z", RegexOptions.None, Rx)).Success) n = int.Parse(m.Groups[1].Value);
            else if ((m = Regex.Match(a, @"\A-n(\+?)(\d+)\z", RegexOptions.None, Rx)).Success) { if (m.Groups[1].Value == "+") from = int.Parse(m.Groups[2].Value); else n = int.Parse(m.Groups[2].Value); }
            else if (a is "-n" or "--lines" && k + 1 < w.Count && Regex.Match(w[k + 1], @"\A(\+?)(\d+)\z", RegexOptions.None, Rx) is { Success: true } v)
            {
                if (v.Groups[1].Value == "+") from = int.Parse(v.Groups[2].Value); else n = int.Parse(v.Groups[2].Value);
                k++;
            }
            else if (!a.StartsWith('-')) return null;   // a file argument: it reads the file, not the pipe
        }
        if (!first && from >= 1) return lines.Skip(from - 1).ToList();
        return first ? lines.Take(n).ToList() : lines.Skip(Math.Max(0, lines.Count - n)).ToList();
    }

    private static List<Line>? Grep(List<Line> lines, List<string> w, string prog)
    {
        bool ere = prog == "egrep", fixedStr = prog == "fgrep", icase = false, invert = false, word = false, whole = false, perl = false;
        int after = 0, before = 0, max = int.MaxValue;
        var patterns = new List<string>();
        var operands = new List<string>();
        for (var k = 1; k < w.Count; k++)
        {
            var a = w[k];
            if (a == "--") { operands.AddRange(w.Skip(k + 1)); break; }
            if (a.StartsWith("--", StringComparison.Ordinal))
            {
                var (name, val) = a.Contains('=') ? (a[..a.IndexOf('=')], a[(a.IndexOf('=') + 1)..]) : (a, (string?)null);
                switch (name)
                {
                    case "--ignore-case": icase = true; break;
                    case "--invert-match": invert = true; break;
                    case "--extended-regexp": ere = true; break;
                    case "--fixed-strings": fixedStr = true; break;
                    case "--perl-regexp": perl = true; break;
                    case "--word-regexp": word = true; break;
                    case "--line-regexp": whole = true; break;
                    case "--count" or "--quiet" or "--silent" or "--files-with-matches" or "--files-without-match": return null;
                    case "--regexp": patterns.Add(val ?? (k + 1 < w.Count ? w[++k] : "")); break;
                    case "--after-context": after = int.TryParse(val, out var x1) ? x1 : 0; break;
                    case "--before-context": before = int.TryParse(val, out var x2) ? x2 : 0; break;
                    case "--context": after = before = int.TryParse(val, out var x3) ? x3 : 0; break;
                    case "--max-count": max = int.TryParse(val, out var x4) ? x4 : max; break;
                }
                continue;
            }
            if (a.Length > 1 && a[0] == '-' && !char.IsDigit(a[1]))
            {
                for (var c = 1; c < a.Length; c++)
                {
                    var ch = a[c];
                    string Rest() { var r = a[(c + 1)..]; c = a.Length; return r.Length > 0 ? r : (k + 1 < w.Count ? w[++k] : ""); }
                    switch (ch)
                    {
                        case 'i': icase = true; break;
                        case 'v': invert = true; break;
                        case 'E': ere = true; break;
                        case 'F': fixedStr = true; break;
                        case 'P': perl = true; break;
                        case 'w': word = true; break;
                        case 'x': whole = true; break;
                        case 'c' or 'q' or 'l' or 'L': return null;
                        case 'e': patterns.Add(Rest()); break;
                        case 'A': after = int.TryParse(Rest(), out var v1) ? v1 : 0; break;
                        case 'B': before = int.TryParse(Rest(), out var v2) ? v2 : 0; break;
                        case 'C': after = before = int.TryParse(Rest(), out var v3) ? v3 : 0; break;
                        case 'm': max = int.TryParse(Rest(), out var v4) ? v4 : max; break;
                        case 'f': return null;
                    }
                }
                continue;
            }
            if (a.Length > 1 && a[0] == '-') { after = before = int.TryParse(a[1..], out var v5) ? v5 : 0; continue; }   // -5 = -C 5
            operands.Add(a);
        }
        if (patterns.Count == 0)
        {
            if (operands.Count == 0) return null;
            patterns.Add(operands[0]);
            operands.RemoveAt(0);
        }
        if (operands.Count > 0) return null;   // files: grep reads them, not the pipe
        var rx = new List<Regex>();
        foreach (var p in patterns.SelectMany(p => p.Split('\n')))
        {
            var net = fixedStr ? Regex.Escape(p) : perl || ere ? Posix(p) : Bre(p);
            if (word) net = @"(?<!\w)(?:" + net + @")(?!\w)";
            if (whole) net = @"\A(?:" + net + @")\z";
            try { rx.Add(new Regex(net, (icase ? RegexOptions.IgnoreCase : RegexOptions.None) | RegexOptions.CultureInvariant, Rx)); }
            catch (ArgumentException) { return null; }
        }
        return Keep(lines, l => rx.Any(r => r.IsMatch(l.Text)) != invert, before, after, max);
    }

    private static List<Line>? SelectString(List<Line> lines, List<string> w)
    {
        var patterns = new List<string>();
        bool not = false, simple = false, cs = false;
        int before = 0, after = 0;
        for (var k = 1; k < w.Count; k++)
        {
            var a = w[k];
            var o = a.ToLowerInvariant();
            if (o == "-notmatch") not = true;
            else if (o == "-simplematch") simple = true;
            else if (o == "-casesensitive") cs = true;
            else if (o is "-path" or "-literalpath") return null;
            else if (o == "-context" && k + 1 < w.Count)
            {
                var c = w[++k].Split(',').Select(x => int.TryParse(x.Trim(), out var n) ? n : 0).ToArray();
                before = c[0]; after = c.Length > 1 ? c[1] : c[0];
            }
            else if (o == "-pattern" && k + 1 < w.Count) patterns.AddRange(SplitList(w[++k]));
            else if (o.StartsWith('-')) { }
            else patterns.AddRange(SplitList(a));
        }
        if (patterns.Count == 0) return null;
        var rx = new List<Regex>();
        foreach (var p in patterns)
        {
            try { rx.Add(new Regex(simple ? Regex.Escape(p) : p, (cs ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant, Rx)); }
            catch (ArgumentException) { return null; }
        }
        return Keep(lines, l => rx.Any(r => r.IsMatch(l.Text)) != not, before, after, int.MaxValue);
    }

    private static IEnumerable<string> SplitList(string s) => s.Split(',').Select(x => x.Trim().Trim('\'', '"')).Where(x => x.Length > 0);

    private static List<Line> Keep(List<Line> lines, Func<Line, bool> hit, int before, int after, int max)
    {
        var keep = new bool[lines.Count];
        var hits = 0;
        for (var i = 0; i < lines.Count && hits < max; i++)
        {
            if (!hit(lines[i])) continue;
            hits++;
            for (var j = Math.Max(0, i - before); j <= Math.Min(lines.Count - 1, i + after); j++) keep[j] = true;
        }
        return lines.Where((_, i) => keep[i]).ToList();
    }

    /// <summary>A POSIX ERE as .NET: bracket classes ([[:space:]]) translated; the rest is close enough.</summary>
    private static string Posix(string p) =>
        p.Replace("[:space:]", @"\s").Replace("[:digit:]", @"\d").Replace("[:alpha:]", "a-zA-Z").Replace("[:alnum:]", "a-zA-Z0-9")
         .Replace("[:upper:]", "A-Z").Replace("[:lower:]", "a-z").Replace("[:punct:]", @"!-/:-@\[-`{-~");

    /// <summary>A GNU BRE as .NET: \| \( \) \{ \} \+ \? are the operators, their bare forms literal.</summary>
    private static string Bre(string p)
    {
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < p.Length; i++)
        {
            var ch = p[i];
            if (ch == '\\' && i + 1 < p.Length)
            {
                var n = p[++i];
                sb.Append(n is '|' or '(' or ')' or '{' or '}' or '+' or '?' ? n.ToString() : "\\" + n);
            }
            else if (ch is '|' or '(' or ')' or '{' or '}' or '+' or '?') sb.Append('\\').Append(ch);
            else sb.Append(ch);
        }
        return Posix(sb.ToString());
    }
}
