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

    // ---- a dotnet build/test/publish piped without pipefail (office rule 13) -----------------------------------------------

    public const string PipedReason =
        "A dotnet build/test/publish piped without pipefail: the pipe's exit code replaces the build's (2026-10-14: four CS0104 " +
        "errors reported as a green build; tests and PNGs then ran on stale binaries). Office rule 13. Prefix the command with " +
        "`set -o pipefail &&`, read ${PIPESTATUS[0]} in the very next command (PowerShell: $LASTEXITCODE), or do not pipe it.";

    private static readonly Regex PipefailOn = new(@"(?:^|[;&|({\n]|\b(?:do|then|else)\b)\s*set\s+-[A-Za-z]*o\s+pipefail\b", RegexOptions.Multiline | RegexOptions.CultureInvariant, Rx);
    private static readonly Regex PipefailOff = new(@"(?:^|[;&|({\n]|\b(?:do|then|else)\b)\s*set\s+\+o\s+pipefail\b", RegexOptions.Multiline | RegexOptions.CultureInvariant, Rx);

    /// <summary>
    /// OFFICE RULE 13, as claude_bash_guard.py's PipedBuild (rule 8). Restored 14 Dec (#154578): a port narrowing that let a
    /// filter which "shows the outcome" through also let the rule's own incident through (`dotnet build X 2>&amp;1 | tail -30`,
    /// 14 Oct). Whatever the filter prints, the exit code the caller sees is the filter's, so only the exit code is credited.
    /// CHECKS: a top-level dotnet build|test|publish piece followed by a single |.
    /// ALLOWS: --help/-h/-?/--list-tests (no build or test runs); bash `set -[x]o pipefail` earlier in the command (after ;
    /// &amp;&amp; ( { newline do then else) not undone by set +o pipefail and not in a ( ) group closed before the build; a
    /// PIPESTATUS read of the build's own element, not in single quotes, in the piece right after the pipeline; PowerShell
    /// $LASTEXITCODE anywhere after the build.
    /// DOES NOT: check that a status read is acted on; see a build through a variable, alias or bash -c / pwsh -Command string;
    /// follow shell control flow (a pipefail set in a branch never taken still counts).
    /// SAME-CLASS MISS: `D=dotnet; $D build X | tail -30` - the build is not in command position by name.
    /// </summary>
    internal static Refusal? PipedBuild(string command, Shell shell, List<Piece> pieces)
    {
        var neutral = ShellText.Neutralise(command, shell).Neutral;
        for (var k = 0; k < pieces.Count; k++)
        {
            var p = pieces[k];
            if (p.After != "|" || !IsDotnet(p.Head, out _)) continue;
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
}
