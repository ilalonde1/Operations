using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Context;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// Board row 1793 (Ian 5 Nov 15:2x: "Should not have to search for old scripts"; 6 Nov 16:4x: "Either we use an existing
/// tool or we ADD a new tool to the knowledge store (db)"): a fleet job run from a script that is not kept is the job done
/// once and lost - in September the KOR Tools machine check ran from a scratchpad script nobody kept, so on 5 Nov it was
/// written again. `netops run --script X` (through APP01 or --direct) whose X is in the session's scratchpad or the
/// temp folder is answered with the fix: keep the script in its module (tools/NetworkOpsMaint, the module's own tools)
/// or use the job's command (kor jobs list), then run it from there. It runs inside kor enforce in every enrolled repo,
/// beside <see cref="AppZipGuard"/>.
///
/// COVERS (Bash and PowerShell, on the segments kor enforce reads, so also inside bash -c, pwsh -Command and a script the
/// command runs): netops / netops.exe in command position, verb run, its --script (or --script=) value, when that value -
/// after the same command's own assignments are put in ($S, ${S}, $s in PowerShell; S=... in bash, $s = '...' in
/// PowerShell), $env:TEMP / $TEMP / $TMP, and $(cygpath -w|-m|-u X) taken as X - is under the hook's scratchpad_dir,
/// Claude Code's temp tree, or the temp folder (Path.GetTempPath, the 8.3 short form included).
///
/// PASSES: a script kept anywhere else (tools/NetworkOpsMaint, a repo's tools/, a job folder), every other netops verb
/// (check, fix, knowledge, copy...), a mention in quotes, a commit message or a heredoc body.
///
/// DOES NOT COVER: a variable assigned in an EARLIER tool call ($S set three calls back), a path built at run time
/// (Join-Path, string concatenation), a script copied out of the scratchpad into an untracked work folder
/// (C:\KOR.Drafter-work, a repo's ignored work/) and run from there, and a scratchpad script run on the dev PC itself.
/// SAME-CLASS MISS: `pwsh -File` of a scratchpad script on the dev PC passes - the job is done once and lost exactly the
/// same way, but no netops is in it (the CoordinatorRoleGuard.cs:178 wording: the guard does not judge what a script is
/// for). A session outside the enrolled repos runs no kor enforce. FAILS OPEN on a call it cannot read.
///
/// KNOWN FALSE REFUSAL (none in the replay): a KEPT template copied into the scratchpad at run time with a secret or a
/// payload put in (session 041ad0a7 did this with an inline template and a password, 2 Dec replay L1916-L1941) is refused
/// although the job is kept. If it appears, the template's own run verb is the fix, not a narrower match here.
///
/// REPLAY (2 Dec, every real Bash/PowerShell `netops ... run ... --script` call in this PC's transcripts, 1,203 calls,
/// through a worktree build of kor enforce with both KorStandards connections dead): 749 refused, each judged by an
/// independent read of its --script value - 749 right (scratchpad or temp), 0 wrong, 0 mentions; 0 not-kept scripts
/// allowed among the calls whose variable is set in the same command; 25 allowed whose variable was set in an earlier
/// call (DOES NOT COVER).
/// </summary>
public static class NetopsScratchGuard
{
    public const string GuardName = "kor-netops-scratch";
    public const string RuleName = "a fleet job's script is kept in its module (row 1793)";

    /// <summary>When true the guard refuses; when false it warns (hook additionalContext). Chosen from the replay of 2 Dec
    /// (every real netops run --script call in this PC's transcripts through kor enforce): 0 of its findings judged wrong,
    /// so it refuses, as the row's rule says (REFUSE only on 0 wrong, else WARN). Set false to drop back to a warning.</summary>
    public static readonly bool Refuses = true;

    /// <param name="Script">the --script value as resolved (the path the guard judged).</param>
    /// <param name="Where">scratchpad or temp.</param>
    public sealed record Finding(string Script, string Where, string How);

    private static readonly Regex BashAssign = new(@"(?:^|[\s;&|(])([A-Za-z_][A-Za-z0-9_]*)=(""[^""]*""|'[^']*'|[^\s;&|]+)", RegexOptions.CultureInvariant);
    private static readonly Regex PsAssign = new(@"\$([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(""[^""]*""|'[^']*'|[^\s;|]+)", RegexOptions.CultureInvariant);
    private static readonly Regex Cygpath = new(@"\$\(\s*cygpath\s+(?:-[wmu]\s+)*(""[^""]*""|'[^']*'|[^\s)]+)\s*\)", RegexOptions.CultureInvariant);
    private static readonly Regex ScriptFlag = new(@"--script(?:=|\s+)(""[^""]*""|'[^']*'|\$\([^)]*\)\S*|[^\s;|&]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Var = new(@"\$\{?(env:)?([A-Za-z_][A-Za-z0-9_]*)\}?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The finding for this call, or null. Never throws for a call it cannot read (FAILS OPEN).</summary>
    public static Finding? Decide(string tool, string input, string? cwd = null, string? scratchpad = null)
    {
        if (tool is not ("Bash" or "PowerShell") || string.IsNullOrWhiteSpace(input)) return null;
        try
        {
            var dir = cwd is not null && Directory.Exists(cwd) ? cwd : null;
            var shell = tool == "PowerShell" ? Shell.PowerShell : Shell.Bash;
            foreach (var seg in CommandSegments.Of(input, shell, dir))
            {
                var (words, _) = DrafterPythonGuard.Parse(seg.Text, seg.Shell);
                // replay 2 Dec: `$o = netops run ...` (the output kept in a variable) - the assignment is not the program
                if (words.Count > 2 && words[0].StartsWith('$') && words[1] == "=") words.RemoveRange(0, 2);
                if (words.Count > 0 && words[0] is "&" or ".") words.RemoveAt(0);
                Unwrap(words);
                if (words.Count < 2) continue;
                // replay 2 Dec: `$netops = '...\netops.exe'; & $netops run ...` - the program held in a variable the command sets
                var program = words[0].StartsWith('$') ? Resolve(words[0], input, seg.Shell) ?? words[0] : words[0];
                var prog = program.Replace('\\', '/').Split('/')[^1].ToLowerInvariant();
                if (prog is not ("netops" or "netops.exe") || !words[1].Equals("run", StringComparison.OrdinalIgnoreCase)) continue;
                // the value is read off the segment's RAW text: $(cygpath ...) is split off as a segment of its own, so the
                // parsed words lose it; the raw text still holds it
                var raw = seg.Text;
                var m = ScriptFlag.Match(raw);
                if (!m.Success)
                {
                    var at = words.FindIndex(w => w.Equals("--script", StringComparison.OrdinalIgnoreCase));
                    if (at < 0 || at + 1 >= words.Count) continue;
                    if (Judge(words[at + 1], input, seg.Shell, dir, scratchpad, seg.Text) is { } byWord) return byWord;
                    continue;
                }
                if (Judge(Unquote(m.Groups[1].Value), input, seg.Shell, dir, scratchpad, seg.Text) is { } f) return f;
            }
            return null;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException or RegexMatchTimeoutException) { return null; }
    }

    /// <summary>Drops the wrappers that run netops as their argument: timeout [flags] N, time, nohup, env [VAR=x]...</summary>
    internal static void Unwrap(List<string> words)
    {
        for (var guard = 0; guard < 4 && words.Count > 1; guard++)
        {
            var w = words[0].ToLowerInvariant();
            if (w is "time" or "nohup") { words.RemoveAt(0); continue; }
            if (w == "env") { words.RemoveAt(0); while (words.Count > 0 && (words[0].Contains('=') || words[0].StartsWith('-'))) words.RemoveAt(0); continue; }
            if (w == "timeout")
            {
                words.RemoveAt(0);
                while (words.Count > 0 && words[0].StartsWith('-')) words.RemoveAt(0);
                if (words.Count > 0) words.RemoveAt(0);   // the duration
                continue;
            }
            break;
        }
    }

    private static Finding? Judge(string value, string input, Shell shell, string? dir, string? scratchpad, string text)
    {
        var path = Resolve(value, input, shell);
        if (path is null) return null;
        if (!Path.IsPathRooted(path.Replace('/', '\\')) && !path.StartsWith('/') && dir is not null)
            path = Path.Combine(dir, path);
        var where = Where(path, scratchpad);
        return where is null ? null : new Finding(path, where, $"`{Clip(text)}`");
    }

    /// <summary>The script value with the command's own assignments, the temp variables and $(cygpath X) put in; null when
    /// a variable is left that the command does not assign (it cannot be judged, so it passes).</summary>
    internal static string? Resolve(string value, string input, Shell shell)
    {
        var v = Cygpath.Replace(value, c => Unquote(c.Groups[1].Value));
        var vars = new Dictionary<string, string>(shell == Shell.PowerShell ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (Match a in (shell == Shell.PowerShell ? PsAssign : BashAssign).Matches(input))
            vars.TryAdd(a.Groups[1].Value, Cygpath.Replace(Unquote(a.Groups[2].Value), c => Unquote(c.Groups[1].Value)));
        for (var pass = 0; pass < 3 && v.Contains('$'); pass++)
            v = Var.Replace(v, x =>
            {
                var name = x.Groups[2].Value;
                if (x.Groups[1].Success || name.Equals("TEMP", StringComparison.OrdinalIgnoreCase) || name.Equals("TMP", StringComparison.OrdinalIgnoreCase))
                    return vars.TryGetValue(name, out var mine) && !x.Groups[1].Success ? mine
                        : Environment.GetEnvironmentVariable(name) ?? x.Value;
                return vars.TryGetValue(name, out var val) ? val : x.Value;
            });
        return v.Contains('$') ? null : v;
    }

    /// <summary>"scratchpad" or "temp" when the path is in a place nothing keeps; null otherwise.</summary>
    internal static string? Where(string path, string? scratchpad)
    {
        var p = Norm(path);
        // replay 2 Dec: "$S/../wol.ps1" - a '..' is folded away first, so it neither hides nor invents a scratchpad path
        if (p.Contains("/..") || p.Contains("/./"))
        {
            var parts = new List<string>();
            foreach (var part in p.Split('/'))
                if (part == "..") { if (parts.Count > 1) parts.RemoveAt(parts.Count - 1); }
                else if (part != ".") parts.Add(part);
            p = string.Join("/", parts);
        }
        if (ContextGuard.UnderScratchpad(p, scratchpad) || p.Contains("/scratchpad/")) return "scratchpad";
        // any Windows user's temp folder (kor-claude's C:\Users\KOR-CL~1\AppData\Local\Temp as well as this user's)
        if (p.Contains("/appdata/local/temp/")) return "temp";
        foreach (var t in TempRoots())
            if (t.Length > 0 && p.StartsWith(t + "/", StringComparison.Ordinal)) return "temp";
        return null;
    }

    private static IEnumerable<string> TempRoots()
    {
        var temp = Path.GetTempPath();
        yield return Norm(temp);
        string? full = null;
        try { full = Path.GetFullPath(temp); } catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException) { }
        if (full is not null) yield return Norm(full);
        // Git Bash spells C:\Users\x\AppData\Local\Temp as /c/Users/x/AppData/Local/Temp, and /tmp is Git Bash's own temp
        var n = Norm(full ?? temp);
        if (n.Length > 2 && n[1] == ':') yield return "/" + n[0] + n[2..];
        yield return "/tmp";
    }

    private static string Norm(string p)
    {
        var s = p.Trim().Trim('"', '\'').Replace('\\', '/').TrimEnd('/').ToLowerInvariant();
        return Regex.Replace(s, "/{2,}", "/");
    }

    private static string Unquote(string s) =>
        s.Length >= 2 && (s[0] == '"' && s[^1] == '"' || s[0] == '\'' && s[^1] == '\'') ? s[1..^1] : s;

    public static string Says(Finding f) =>
        $"{RuleName}: this runs a fleet script from the {f.Where} ({f.Script}), so the job is done once and lost - in September " +
        "the KOR Tools machine check ran from a scratchpad script nobody kept and was written again on 5 Nov (Ian: \"Should not have to " +
        "search for old scripts\"). First `kor jobs list` (and `netops knowledge --search <words>`): if the job has a command, use it. " +
        "If not, keep the script in its module (Operations tools/NetworkOpsMaint, or the module's own tools/), commit it, run it from " +
        "there, and add the job: kor jobs add --help.";

    private static string Clip(string s)
    {
        var one = s.Split('\n')[0];
        return one.Length <= 160 ? one : one[..157] + "...";
    }
}
