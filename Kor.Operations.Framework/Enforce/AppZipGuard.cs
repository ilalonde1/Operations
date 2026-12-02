using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// Board row 1215 (feedback app_zip_is_ians_call, lesson #118994, record #132590 the-app-zip-is-ians-call): the firm-wide
/// Operations app zip (V&lt;N&gt;.zip on \\KOR-FS01\Library\11 IT\_Applications\Newerforma\New) is Ian's call, never a
/// session's. A call that BUILDS or SENDS one is refused unless Ian typed <see cref="Approval"/> V&lt;N&gt; for THAT version,
/// as the first word of a line, in this session, within <see cref="Window"/>. One approval lifts one version: a consent
/// for V35 does not lift V36. It runs inside kor enforce in every enrolled repo, beside <see cref="DrafterPythonGuard"/>.
///
/// COVERS (Bash and PowerShell, on the segments kor enforce reads, so also inside bash -c, pwsh -Command and a script the
/// command runs): tools/deploy-newerforma-app.ps1 run in command position - by its path, after &amp;, dot-sourced, or as
/// pwsh/powershell -File - in any mode (-StageOnly builds the zip; -SkipPublish sends it); its version from -Version N,
/// -Version:N or the first bare number. The port of Operations tools/claude_bash_guard.py rule 9's command-position match,
/// narrowed to this one script. A copy or move (cp, mv, copy, move, xcopy, robocopy, Copy-Item, Move-Item) whose destination
/// is in the share's \Newerforma\New folder and that carries a V&lt;N&gt;.zip (as its source or its destination name). A
/// Compress-Archive whose destination (-DestinationPath, an abbreviation such as -Dest, or the second positional word) is a
/// V&lt;N&gt;.zip. [IO.Compression.ZipFile]::CreateFromDirectory naming a V&lt;N&gt;.zip on its line, outside quotes, in the
/// command or anywhere in a script the command runs (read whole).
///
/// PASSES: reading the share (Get-ChildItem, ZipFile::OpenRead, Get-FileHash, ls), a V&lt;N&gt;.provenance.txt copied to it,
/// other zips and other publish/deploy scripts (publish-opportunities.ps1, deploy-networkops-service.ps1), a mention in
/// quotes, a commit message or a heredoc body, and reading or parsing the script (sed, awk, Parser::ParseFile).
///
/// DOES NOT COVER (the same-class fault it misses first): A ZIP SENT BY A PROGRAM THE SESSION RUNS - python's shutil.copy in a
/// heredoc or python -c (the 11 Nov V31 send, session 148862fb, did exactly that), a .ps1 other than this one that copies
/// the zip, a share path held in a variable ($new = '\\KOR-FS01\...'; Copy-Item x $new), robocopy /E of a folder holding the
/// zip, a zip named other than V&lt;N&gt;.zip. A session outside the enrolled repos runs no kor enforce. The lift is Ian's typed
/// line in brain.Event (ApprovalStore), so a relayed brief or a peer message does not lift; a holder of the brain's INSERT
/// rights could forge one. FAILS OPEN on a call it cannot read (a parse fault allows); an unreadable approval does NOT lift.
/// </summary>
public static class AppZipGuard
{
    public const string GuardName = "kor-app-zip";
    public const string RuleName = "the app zip is Ian's call (row 1215, record #132590)";
    public const string Approval = "IAN-APPROVED-APP-ZIP";
    public static readonly TimeSpan Window = TimeSpan.FromHours(12);
    public const string Script = "deploy-newerforma-app.ps1";

    /// <param name="Version">the V&lt;N&gt; number, or null when the call does not say it (then no approval can lift it).</param>
    /// <param name="How">what in the call builds or sends the zip.</param>
    public sealed record Refusal(int? Version, string How);

    private static readonly Regex ZipName = new(@"(?:^|[\\/])V(\d{1,4})\.zip\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ZipInText = new(@"(?<![A-Za-z0-9])V(\d{1,4})\.zip\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly string[] Copies = { "cp", "mv", "copy", "move", "xcopy", "robocopy", "copy-item", "cpi", "move-item", "mi" };
    private static readonly string[] Shells = { "pwsh", "powershell" };

    /// <summary>The refusal for this call, or null. Never throws for a call it cannot read (FAILS OPEN).</summary>
    public static Refusal? Decide(string tool, string input, string? cwd = null)
    {
        if (tool is not ("Bash" or "PowerShell") || string.IsNullOrWhiteSpace(input)) return null;
        try
        {
            var dir = cwd is not null && Directory.Exists(cwd) ? cwd : null;
            var shell = tool == "PowerShell" ? Shell.PowerShell : Shell.Bash;
            if (CreateFromDirectory(input, shell) is { } zipped) return zipped;
            var scripts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var seg in CommandSegments.Of(input, shell, dir))
            {
                // review 4582: a script the command runs (Origin 'script <path>') is searched WHOLE for CreateFromDirectory -
                // its segments split the call at '(' as the command does. Read again here, under the same
                // CommandSegments.MaxScriptBytes cap (review 4583); a larger script is not searched.
                if (seg.Origin.StartsWith("script ", StringComparison.Ordinal) && scripts.Add(seg.Origin)
                    && new FileInfo(seg.Origin[7..]) is { Exists: true } f && f.Length <= CommandSegments.MaxScriptBytes
                    && CreateFromDirectory(File.ReadAllText(f.FullName), seg.Shell) is { } inScript)
                    return inScript;
                var (words, _) = DrafterPythonGuard.Parse(seg.Text, seg.Shell);
                // dot-sourcing ('. .\tools\deploy-newerforma-app.ps1') runs the script too (review 4582). A leading '&'
                // never reaches here: ShellText splits a PowerShell segment at it.
                if (words.Count > 1 && words[0] == ".") words.RemoveAt(0);
                if (words.Count == 0) continue;
                if (OfSegment(words, seg.Text) is { } r) return r;
            }
            return null;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException or RegexMatchTimeoutException) { return null; }
    }

    internal static Refusal? OfSegment(List<string> words, string text)
    {
        var prog = Leaf(words[0]);
        if (prog.Equals(Script, StringComparison.OrdinalIgnoreCase))
            return new Refusal(VersionOf(words.Skip(1).ToList()), $"runs {Script} `{Clip(text)}`");
        if (Shells.Contains(StripExe(prog)))
        {
            for (var i = 1; i + 1 < words.Count; i++)
                if (words[i].Equals("-File", StringComparison.OrdinalIgnoreCase) || words[i].Equals("-f", StringComparison.OrdinalIgnoreCase))
                    return Leaf(words[i + 1]).Equals(Script, StringComparison.OrdinalIgnoreCase)
                        ? new Refusal(VersionOf(words.Skip(i + 2).ToList()), $"runs {Script} `{Clip(text)}`")
                        : null;
            return null;
        }
        var p = StripExe(prog);
        if (Copies.Contains(p))
        {
            var args = Args(words);
            if (args.Count < 2) return null;
            var dest = Flag(words, "-destination") ?? (p == "robocopy" ? args[1] : args[^1]);
            if (!InShare(dest)) return null;
            var zip = ZipName.Match(dest.TrimEnd('\\', '/'));
            if (!zip.Success)
                zip = args.Where(a => !ReferenceEquals(a, dest)).Select(a => ZipName.Match(a)).FirstOrDefault(m => m.Success)
                      ?? Match.Empty;
            if (!zip.Success && p == "robocopy")
                zip = args.Skip(2).Select(a => Regex.Match(a, @"\AV(\d{1,4})\.zip\z", RegexOptions.IgnoreCase)).FirstOrDefault(m => m.Success) ?? Match.Empty;
            return zip.Success ? new Refusal(int.Parse(zip.Groups[1].Value), $"copies the zip to the share `{Clip(text)}`") : null;
        }
        if (p == "compress-archive")
        {
            // review 4582: -DestinationPath, an abbreviation of 3+ characters (-De, -Dest), or the second positional word
            string? to = null;
            for (var i = 1; i + 1 < words.Count && to is null; i++)
                if (words[i].Length > 2 && "-destinationpath".StartsWith(words[i].ToLowerInvariant(), StringComparison.Ordinal)) to = words[i + 1];
            to ??= Args(words).Skip(1).FirstOrDefault();
            if (to is not null && ZipName.Match(to) is { Success: true } built)
                return new Refusal(int.Parse(built.Groups[1].Value), $"builds the zip `{Clip(text)}`");
        }
        return null;
    }

    /// <summary>[IO.Compression.ZipFile]::CreateFromDirectory(src, 'x\V&lt;N&gt;.zip', ...): PowerShell splits the call at its
    /// '(' so the method and its arguments are different segments. The method name is found in the NEUTRALISED command
    /// (quoted text blanked: a mention in quotes never counts), then the raw text from there to the end of that line is
    /// searched for a V&lt;N&gt;.zip.</summary>
    internal static Refusal? CreateFromDirectory(string input, Shell shell)
    {
        var neutral = ShellText.Neutralise(input, shell).Neutral;
        var at = neutral.IndexOf("CreateFromDirectory", StringComparison.OrdinalIgnoreCase);
        while (at >= 0)
        {
            var end = input.IndexOf('\n', at);
            var call = input[at..(end < 0 ? input.Length : end)];
            if (ZipInText.Match(call) is { Success: true } made)
                return new Refusal(int.Parse(made.Groups[1].Value), $"builds the zip `{Clip(call)}`");
            at = neutral.IndexOf("CreateFromDirectory", at + 1, StringComparison.OrdinalIgnoreCase);
        }
        return null;
    }

    /// <summary>Row 2092's route: Ian's typed line "IAN-APPROVED-APP-ZIP V&lt;N&gt;" (the V optional) in THIS session within
    /// <see cref="Window"/>, read from brain.Event through <see cref="ApprovalStore"/>. A refusal with no version is never
    /// lifted. A database read failure does not lift.</summary>
    public static bool Approved(Refusal r, string? session, DateTimeOffset now, BrainDb? db = null, string? transcript = null,
        string? cacheDir = null, Action<Exception>? log = null)
    {
        if (r.Version is not { } v || !SessionRoles.ValidSession(session) || session == "unknown") return false;
        try
        {
            return ApprovalStore.Find(Phrase(v), now - Window, session, db, now, session, transcript, cacheDir) is not null;
        }
        catch (Exception e)
        {
            log?.Invoke(new InvalidOperationException($"{Approval} V{v} unreadable from brain.Event; not lifted", e));
            return false;
        }
    }

    /// <summary>The approval pattern for version <paramref name="v"/>: the token opens the line, then V&lt;v&gt; or &lt;v&gt; as
    /// a whole word (V35 does not match V350).</summary>
    public static string Phrase(int v) => "^" + Regex.Escape(Approval) + @"[ \t]+[Vv]?" + v + @"(?:[ \t]|\r?$)";   // reviews 4582/4583: one line only; a CRLF line still lifts

    public static string Says(Refusal r) =>
        $"{RuleName}: this call {r.How}. The firm-wide app zip is Ian's decision, never a session's ('deploy' means the Worker). " +
        (r.Version is { } v
            ? $"It goes ahead only after Ian types, as its own line in this session, {Approval} V{v} (good for V{v} only, {Window.TotalHours:0} h). Ask him in one line."
            : $"The call names no version, so no approval can lift it: name -Version N (or the V<N>.zip) and ask Ian for {Approval} V<N>.");

    private static bool InShare(string path)
    {
        var p = Regex.Replace(path.Replace('\\', '/'), "/{2,}", "/").ToLowerInvariant();
        return p.Contains("/_applications/newerforma/new/") || p.EndsWith("/_applications/newerforma/new", StringComparison.Ordinal);
    }

    private static int? VersionOf(List<string> args)
    {
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a.StartsWith("-Version:", StringComparison.OrdinalIgnoreCase) && int.TryParse(a[9..], out var c)) return c;
            if (a.Equals("-Version", StringComparison.OrdinalIgnoreCase))
                return i + 1 < args.Count && int.TryParse(args[i + 1], out var n) ? n : null;
        }
        foreach (var a in args)
        {
            if (a.StartsWith('-')) continue;
            if (int.TryParse(a, out var n)) return n;
        }
        return null;
    }

    private static string? Flag(List<string> words, string name)
    {
        for (var i = 1; i + 1 < words.Count; i++)
            if (words[i].Equals(name, StringComparison.OrdinalIgnoreCase)) return words[i + 1];
        return null;
    }

    /// <summary>The words after the program that are not flags (-Force, -Path) nor cmd switches (/Y, /R:3). The value after
    /// -Path or -Destination is a path, so it stays.</summary>
    private static List<string> Args(List<string> words) =>
        words.Skip(1).Where(w => w.Length > 0 && !w.StartsWith('-') && !Regex.IsMatch(w, @"\A/[A-Za-z0-9?]+(?::\S*)?\z")).ToList();

    private static string Leaf(string w) => w.Replace('\\', '/').Split('/')[^1];
    private static string StripExe(string leaf) { var l = leaf.ToLowerInvariant(); return l.EndsWith(".exe", StringComparison.Ordinal) ? l[..^4] : l; }

    private static string Clip(string s)
    {
        var one = s.Split('\n')[0];
        return one.Length <= 160 ? one : one[..157] + "...";
    }
}
