using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): Operations tools/claude_asked_guard.py ported, all five remote-action rules (Ian's
/// keep-or-cut yes, 14 Dec #154294, and his typed yes the same day to keep the remote-process rule, to let reads pass and to
/// let copies that only fetch files pass).
/// ORIGIN: 2026-09-09, asked to check three PCs and get them ready, a session created services on a colleague's PC, started
/// remote processes and copied an event log off it, none of it asked for. "I will stop" did not stop it.
/// EVIDENCE since 21 Nov (the coordinator's count of real refusals, in the port's brief): 6 remote-process, 5 of them process
/// starts on KOR-FS01 and 1 a GetOwner read; about 8 copies, 1 of them a push onto KOR-302N and the rest fetches to this PC;
/// 3 deletes; 1 service stop; 0 event logs. brain.Check #968/#969 do not cover the remote-process rule: they need a literal
/// -ComputerName KOR-nnn, and the origin used $h and a CIM session.
///
/// COVERS (Bash and PowerShell commands; patterns and verbs exactly the Python's): event logs or crash dumps off a remote
/// machine; create/start/stop/delete/config/failure of a service on a remote host; a process on a remote host; copy, extract
/// or move with a c$/admin$ path; delete on a c$/admin$ share. Refused unless one of the rule's verbs is in the last
/// <see cref="Lookback"/> prompts IAN TYPED in this session (<see cref="ApprovalPrompt.Typed"/>). No readable transcript, or a
/// fault reading it: refused. The transcript is opened only when a rule still stands after the passes below.
///
/// PASSES, beyond what the Python let pass, each proved on the command or refused as before:
/// - mention: the text only names the action - a heredoc / here-string body, a comment, a quoted string on its own or assigned,
///   or the arguments of a program that only prints, searches, commits or writes text (<see cref="Carrier"/>). Only when every
///   command present is one of those or on the short <see cref="Harmless"/> list (a program not known here could run the text,
///   so it refuses: a real mention beside a build or a script is still refused), and never when it writes to an
///   admin share.
/// - fetch: Copy-Item, cp or robocopy whose destination is literal and on this PC (a variable counts only when the same command
///   assigns it once, to a literal). Move-Item, xcopy, Expand-Archive, robocopy /MOV /MOVE /MIR /PURGE, an unknown option, or a
///   destination that cannot be read: refused. A fetched event log is still refused by the event-log rule.
/// - read method: Invoke-CimMethod or Invoke-WmiMethod whose literal method name starts with Get.
/// - D9 W10 (26 Dec): literal data at the place it matched - an action name inside a quoted literal (no $( )) that is the
///   value of an assignment whose EVERY later use is a proven data position (an operand of -match/-like/-replace/-split, a
///   hashtable value, a grep pattern: review 7160, positive - `timeout 60 $c`, `if $c` and wmic ... $c refuse), or the operand
///   itself, and when also nothing outside quotes in the command could run a stored string (iex, Invoke-Command/-CimMethod,
///   a shell, a script, &amp;, ScriptBlock, -ArgumentList ...): 20821
///   ($pat = '(copy-item|robocopy|invoke-cimmethod)') and 21037 (a probe's $swap fixture). A fetch destination held in a
///   PowerShell variable assigned more than once resolves from the last top-level assignment before the copy (23104: $o=$_
///   in an earlier Where-Object block); a use inside a loop with a later assignment, or a $script:/$global: one, still
///   cannot be read.
/// Anything inside a nested shell string (pwsh -Command "...") is judged as the Python judged it: none of these passes
/// apply there.
///
/// DOES NOT COVER: anything local; reads (a c$ listing, a CIM query); a script that itself copies to c$ (only its name is on the
/// command line); text the Python skipped as a read segment (a find -exec copy); a share path held in a variable; a service
/// changed through Get-Service/Set-Service, schtasks /S, netops or kor. The verb match is crude: "don't fix it" counts as "fix".
/// "go" lifts nothing (#120552): the verb must be in the last three prompts - or (row 10366) on an earlier typed line that names
/// a release token the command also names, until that release is recorded shipped or withdrawn (<see cref="ReleaseApprovals"/>). A verb typed beside a pasted screenshot is not
/// seen (an all-text prompt only), so it refuses. A helper is judged on the parent session's transcript, which is the one its
/// payload names (record #133689) and the one that holds Ian's prompts.
/// SAME-CLASS FAULT IT WOULD MISS: <c>$d = '\\KOR-204\c$\Newerforma'; Remove-Item "$d\*" -Recurse</c> - no share path follows
/// the verb on its own line segment, so no rule matches (AskedGuardTests.AShareHeldInAVariable_IsAllowed_TheStatedGap).
/// </summary>
public static class AskedGuard
{
    public const string GuardName = "asked";
    /// <summary>The kor enforce --only name (joins bash: the personal folders' line runs both).</summary>
    public const string OnlyName = "asked";
    public const int Lookback = 3;

    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Share = @"(?:\\\\|//)[\w.-]+[\\/](?:c|admin)\$";

    private enum Kind { EventLog, Service, Process, Copy, Delete }
    private sealed record Rule(Kind Kind, string Name, Regex Pattern, string[] Verbs);

    private static readonly Rule[] Rules =
    {
        new(Kind.EventLog, "pull event logs or crash dumps off a remote machine",
            new(Share + @"[^\n]*(?:\.evtx|winevt|CrashDumps|Minidump)|(?:\.evtx|winevt|CrashDumps)[^\n]*" + Share, Opt),
            new[] { "log", "event", "crash", "dump", "diagnose", "diagnostic", "investigate", "why" }),
        new(Kind.Service, "create, start, stop or delete a service on a remote host",
            new(@"\bsc(?:\.exe)?\s+(?:\\\\|//)[\w.-]+\s+(?:create|start|stop|delete|config|failure)\b", Opt),
            new[] { "service", "start", "stop", "restart", "install", "deploy", "remediate", "fix", "kill" }),
        new(Kind.Process, "execute a process on a remote host",
            new(@"\bInvoke-CimMethod\b|\bInvoke-Command\b|\bEnter-PSSession\b|\bInvoke-WmiMethod\b|\bpsexec\b", Opt),
            new[] { "run", "execute", "remote", "restart", "install", "deploy", "remediate", "fix", "kill", "purge" }),
        new(Kind.Copy, "copy, extract or move files onto a remote admin share",
            new(@"\b(?:robocopy|Copy-Item|xcopy|Expand-Archive|Move-Item|cp)\b[^\n]*" + Share, Opt),
            new[] { "copy", "deploy", "install", "push", "stage", "unzip", "extract", "replace", "ready", "pull", "log" }),
        new(Kind.Delete, "delete files on a remote admin share",
            new(@"\b(?:Remove-Item|rm|del|rmdir)\b[^\n]*" + Share, Opt),
            new[] { "remove", "delete", "wipe", "clean", "uninstall", "deploy", "ready" }),
    };

    // the Python's READ_SEGMENT and its separators, as they are: they decide what a rule is matched on, so a command the Python
    // allowed stays allowed. What RUNS is then read with CommandSegments.
    private static readonly Regex ReadSegment = new(
        @"^\s*(?:sudo\s+)?(?:cat|bat|less|more|head|tail|grep|rg|sed|awk|wc|file|stat|diff|ls|find|" +
        @"tasklist|python|py|Get-\w+|Select-String|Select-Object|Where-Object|Measure-Object|Test-Path|Test-NetConnection|" +
        @"Resolve-DnsName|type)\b", Opt);
    private static readonly Regex PythonSeparator = new(@"&&|\|\||[;|\n]", RegexOptions.CultureInvariant);

    /// <summary>The rules a command still breaks before any prompt is read, and the passes used ("mention", "fetch", "read method").</summary>
    public sealed record Finding(IReadOnlyList<int> Standing, IReadOnlyList<string> Passes);

    /// <summary>The refusal's text, or null. A fault in here refuses when a rule matched; nothing is thrown.</summary>
    public static string? Decide(string tool, string? command, string? session, string? transcript, string? cwd, DateTimeOffset now,
        Action<Exception>? log, out IReadOnlyList<string> passes)
    {
        passes = Array.Empty<string>();
        if (tool is not ("Bash" or "PowerShell") || string.IsNullOrEmpty(command)) return null;
        var found = Judge(tool, command, cwd, log);
        passes = found.Passes;
        if (found.Standing.Count == 0) return null;
        IReadOnlyList<string>? prompts;
        try { prompts = RecentPrompts(session, transcript, now); }
        catch (Exception e) when (e is not OutOfMemoryException) { log?.Invoke(e); prompts = null; }
        if (prompts is null)
            return $"NOT ASKED (no record of any user message this session). This command would {Rules[found.Standing[0]].Name}. Ask the user first, then act.";
        var text = string.Join("\n", prompts).ToLowerInvariant();
        IReadOnlyList<ReleaseApproval>? releases = null;
        foreach (var i in found.Standing)
        {
            if (Says(text, Rules[i].Verbs)) continue;
            // row 10366: past the last three prompts, a typed line naming a release that this command also names still lifts
            try { releases ??= ReleaseApprovals(session, transcript, now); }
            catch (Exception e) when (e is not OutOfMemoryException) { log?.Invoke(e); releases = Array.Empty<ReleaseApproval>(); }
            if (ReleaseLift(releases, Rules[i].Verbs, command) is not null) continue;
            return $"NOT ASKED. This command would {Rules[i].Name}, and none of the last {prompts.Count} user messages says {string.Join(", ", Rules[i].Verbs)}. " +
                   "Ask the user first, then act. (An earlier typed line that says one of those words and names this release - a V<N>, " +
                   "a build such as 1.0.88 or a hash of 8+ characters that this command also names - holds until the release is recorded " +
                   "shipped or Ian withdraws it.)";
        }
        return null;
    }

    private static bool Says(string lowered, IEnumerable<string> verbs) =>
        verbs.Any(v => Regex.IsMatch(lowered, @"\b" + Regex.Escape(v) + @"\b", RegexOptions.CultureInvariant));

    // ---- row 10366: an approval lasts for its release ------------------------------------------------------------------
    // Lesson of 18 Dec (#157001): in the V41 release Ian's typed copy line fell out of the last-three-prompts window while the
    // release ran, and he had to type it again (#156996, "this is tedious"). A typed line that says one of a rule's verbs AND
    // names a release token now lifts that rule, for a command that names the same token, for the rest of the session - until
    // the session records a release shipped (a kor record whose --name says shipped, released or release-done: it ends EVERY
    // release approval typed before it, since a retyped line need not name the V<N>) or Ian types a withdrawal (withdraw, revoke,
    // cancel) naming one of the approving prompt's tokens, or naming none (then all of them end).
    // COVERS: V<N> (V41 matches V41, never V410 or V41a), a dotted build (1.0.88 matches 1.0.88 and 1.0.88.0, never 1.0.88.1,
    // 1.0.89 or 1.0.880), a hex hash of 8 to 40 characters with a letter and a digit (f85cce83 matches the full F85CCE83... hash,
    // case ignored); the last ReleaseTail bytes of the transcript. STRICTER THAN IT NEEDS TO BE (stated, review 5835): a prompt
    // with withdraw/revoke/cancel on ANY line is a withdrawal and approves nothing ('copy V42, cancel the old task' withdraws
    // V42); a record --name holding shipped/released anywhere ('unreleased') ends every open approval.
    // DOES NOT COVER: a command that does the release's step without naming any of its tokens (it stays refused - the line must
    // be typed again, as before); a ship record made in a helper's own transcript (only the judged transcript is read); a token
    // named only inside a variable the command builds; two releases at once (the first one's ship record ends the second's
    // approvals too - stricter, Ian retypes). THE WIDENING IAN DECIDES: the token is the only tie between his line and the command,
    // so any command of the same rule that NAMES the token (even in a comment or an echo beside a different copy) is lifted while
    // the release is open - where before only the last three prompts lifted. SAME-CLASS FAULT IT WOULD MISS: two releases that
    // share a token (one build number reused) - the earlier approval would lift the later release's step until a ship record or
    // withdrawal.

    /// <summary>One typed approval line naming a release, from <see cref="ReleaseApprovals"/>.</summary>
    public sealed record ReleaseApproval(string Line, IReadOnlyList<string> Tokens);

    /// <summary>How much of the transcript's end <see cref="ReleaseApprovals"/> reads (twice RecentPrompts' 32 MB).</summary>
    public const long ReleaseTail = 64L << 20;

    private const RegexOptions Ci = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    public static readonly Regex ReleaseToken = new(
        @"(?<![\w.])(?:[Vv]\d{1,4}(?!\w)|\d{1,4}\.\d{1,4}\.\d{1,5}(?:\.\d{1,5})?(?![\w])|(?=[0-9A-Fa-f]{0,39}[A-Fa-f])(?=[0-9A-Fa-f]{0,39}\d)[0-9A-Fa-f]{8,40}(?![\w]))",
        RegexOptions.CultureInvariant);
    private static readonly Regex Withdrawal = new(@"\b(?:withdraw|withdrawn|withdrawing|revoke|revoked|cancel|cancelled|canceled)\b", Ci);
    private static readonly Regex ShipName = new(@"--name[ \t=]+[""']?(?<n>[^\s""']+)", Ci);
    private static readonly Regex Shipped = new(@"shipped|released|release-done", Ci);

    /// <summary>Every release token a text names, in order, each once (case kept as typed).</summary>
    public static IReadOnlyList<string> Tokens(string text) =>
        ReleaseToken.Matches(text).Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>True when <paramref name="text"/> names <paramref name="token"/>: a V&lt;N&gt; as a whole word, a build as itself
    /// or followed by .N, a hash as the start of a hex run.</summary>
    public static bool Names(string text, string token)
    {
        string pattern;
        if (token[0] is 'V' or 'v' && token.Skip(1).All(char.IsAsciiDigit)) pattern = @"(?<![A-Za-z0-9])" + Regex.Escape(token) + @"(?![A-Za-z0-9])";
        // review 5835: a three-part build also names its .0 form (1.0.88.0), never another fourth part (1.0.88.1)
        else if (token.Contains('.')) pattern = @"(?<![\d.])" + Regex.Escape(token) + (token.Count(c => c == '.') == 2 ? @"(?:\.0)?" : "") + @"(?![\d.]\d|\d)";
        else pattern = @"(?<![0-9A-Fa-f])" + Regex.Escape(token) + @"[0-9A-Fa-f]*(?![0-9A-Za-z])";
        return Regex.IsMatch(text, pattern, Ci);
    }

    /// <summary>The release approvals still standing in this session at <paramref name="now"/>, oldest first: every line of a
    /// prompt Ian typed (<see cref="ApprovalPrompt.Typed"/>) that names a release token, less those whose prompt a later ship
    /// record or withdrawal ended. Reads the whole transcript (only when a rule stood past the last three prompts); none when
    /// there is no transcript.</summary>
    public static IReadOnlyList<ReleaseApproval> ReleaseApprovals(string? session, string? transcript, DateTimeOffset now)
    {
        var open = new List<(ReleaseApproval Line, IReadOnlyList<string> Release)>();
        if (string.IsNullOrEmpty(session) || string.IsNullOrEmpty(transcript) || !File.Exists(transcript)) return Array.Empty<ReleaseApproval>();
        using var f = new FileStream(transcript, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        // review 5835: the last ReleaseTail bytes only (the V41 session was 10 MB whole); an approval typed before them lifts nothing
        var cut = f.Length > ReleaseTail;
        if (cut) f.Seek(f.Length - ReleaseTail, SeekOrigin.Begin);
        using var reader = new StreamReader(f, Encoding.UTF8);
        if (cut) reader.ReadLine();   // the tail's first line may be cut
        while (reader.ReadLine() is { } line)
        {
            var prompt = line.Contains("\"user\"", StringComparison.Ordinal) || line.Contains("queued_command", StringComparison.Ordinal);
            var record = line.Contains("\"tool_use\"", StringComparison.Ordinal) && line.Contains("record", StringComparison.Ordinal);
            if (!prompt && !record) continue;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(line); }
            catch (JsonException) { continue; }   // a half-written line is neither
            using (doc)
            {
                var root = doc.RootElement;
                if (prompt && ApprovalPrompt.Typed(root, session, now, out _, out var text, out _))
                {
                    var lines = ApprovalPrompt.Lines(text).ToList();
                    // a withdrawal first: "withdraw V41" ends V41's approvals, it is not one
                    if (lines.Any(l => Withdrawal.IsMatch(l)))
                    {
                        // naming nothing ("cancel that") withdraws every release approval so far
                        var named = lines.Where(l => Withdrawal.IsMatch(l)).SelectMany(Tokens).ToList();
                        open.RemoveAll(o => named.Count == 0 || o.Release.Any(t => named.Any(n => n.Equals(t, StringComparison.OrdinalIgnoreCase))));
                        continue;
                    }
                    var release = Tokens(text);
                    foreach (var l in lines)
                        if (Tokens(l) is { Count: > 0 } tokens) open.Add((new ReleaseApproval(l, tokens), release));
                }
                else if (record && ShipRecordTokens(root, session, now) is not null)
                    open.Clear();   // a release shipped: every release approval typed before it ends (a retyped line names no V<N>)
            }
        }
        return open.Select(o => o.Line).ToList();
    }

    /// <summary>The --name of a kor record this session ran at or before <paramref name="now"/> that says shipped, released or
    /// release-done; null otherwise.</summary>
    private static string? ShipRecordTokens(JsonElement root, string session, DateTimeOffset now)
    {
        if (ApprovalPrompt.S(root, "type") != "assistant" || ApprovalPrompt.S(root, "sessionId") != session) return null;
        if (!DateTimeOffset.TryParse(ApprovalPrompt.S(root, "timestamp") ?? "",System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var at) || at > now) return null;
        if (!root.TryGetProperty("message", out var m) || !m.TryGetProperty("content", out var c) || c.ValueKind != JsonValueKind.Array) return null;
        foreach (var part in c.EnumerateArray())
        {
            if (ApprovalPrompt.S(part, "type") != "tool_use" || !part.TryGetProperty("input", out var input)) continue;
            var command = ApprovalPrompt.S(input, "command") ?? "";
            if (!Regex.IsMatch(command, @"\bkor(?:\.exe)?[""']?\s+record\b", Ci)) continue;
            if (ShipName.Match(command) is { Success: true } n && Shipped.IsMatch(n.Groups["n"].Value)) return n.Groups["n"].Value;
        }
        return null;
    }

    /// <summary>The standing approval line that lifts a rule with these verbs for this command, or null.</summary>
    public static string? ReleaseLift(IReadOnlyList<ReleaseApproval> approvals, IReadOnlyList<string> verbs, string command)
    {
        for (var i = approvals.Count - 1; i >= 0; i--)
        {
            var a = approvals[i];
            if (Says(a.Line.ToLowerInvariant(), verbs) && a.Tokens.Any(t => Names(command, t))) return a.Line;
        }
        return null;
    }

    public static Finding Judge(string tool, string command, string? cwd, Action<Exception>? log = null)
    {
        var (acting, at) = Acting(command);
        var standing = new List<int>();
        var passes = new List<string>();
        Reading? reading = null;
        for (var i = 0; i < Rules.Length; i++)
        {
            var stands = false;
            var used = new List<string>();
            // every place the rule matches from, not only the first: one fetch must not carry a push behind it
            for (var m = Rules[i].Pattern.Match(acting); m.Success && !stands; m = Rules[i].Pattern.Match(acting, m.Index + 1))
            {
                string? pass = null;
                try { pass = (reading ??= new Reading(tool, command, cwd)).Pass(Rules[i].Kind, at[m.Index]); }
                catch (Exception e) when (e is not OutOfMemoryException) { log?.Invoke(e); }   // unread = not excused
                if (pass is null) stands = true; else used.Add(pass);
            }
            if (stands) standing.Add(i);
            else passes.AddRange(used);
        }
        return new(standing, passes.Distinct().ToList());
    }

    /// <summary>The Python's acting text (its segments that are not reads, joined by a newline) and, per character, its place in
    /// the command.</summary>
    private static (string Text, int[] At) Acting(string command)
    {
        var sb = new StringBuilder();
        var at = new List<int>();
        void Segment(int a, int b)
        {
            var s = command[a..b];
            if (string.IsNullOrWhiteSpace(s) || ReadSegment.IsMatch(s)) return;
            if (sb.Length > 0) { sb.Append('\n'); at.Add(a); }
            sb.Append(s);
            at.AddRange(Enumerable.Range(a, b - a));
        }
        var start = 0;
        foreach (Match m in PythonSeparator.Matches(command)) { Segment(start, m.Index); start = m.Index + m.Length; }
        Segment(start, command.Length);
        return (sb.ToString(), at.ToArray());
    }

    /// <summary>The last <see cref="Lookback"/> prompts Ian typed in this session, oldest first; null when there is no
    /// transcript to read. The file's tail only (4 MB, then 32 MB), as the Python. A prompt typed mid-turn that is there both as
    /// an attachment and as a user entry counts once.</summary>
    public static IReadOnlyList<string>? RecentPrompts(string? session, string? transcript, DateTimeOffset now) =>
        RecentTyped(session, transcript, now, Lookback)?.Select(p => p.Text).ToList();

    /// <summary>How much of a transcript's end is read for his messages.</summary>
    internal const long MostRead = 32L << 20;

    /// <summary>The last <paramref name="want"/> of them, each with the time he sent it.</summary>
    internal static IReadOnlyList<(DateTimeOffset At, string Text)>? RecentTyped(string? session, string? transcript, DateTimeOffset now, int want)
    {
        if (string.IsNullOrEmpty(session) || string.IsNullOrEmpty(transcript) || !File.Exists(transcript)) return null;
        using var f = new FileStream(transcript, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var size = f.Length;
        var prompts = new List<(DateTimeOffset At, string Text, bool MidTurn)>();
        foreach (var window in new[] { 4L << 20, MostRead })
        {
            var start = Math.Max(0, size - window);
            var bytes = new byte[size - start];
            f.Seek(start, SeekOrigin.Begin);
            f.ReadExactly(bytes);
            var lines = Encoding.UTF8.GetString(bytes).Split('\n').Skip(start > 0 ? 1 : 0);   // a tail's first line may be cut
            prompts.Clear();
            foreach (var line in lines)
            {
                if (!line.Contains("\"user\"", StringComparison.Ordinal) && !line.Contains("queued_command", StringComparison.Ordinal)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    if (!ApprovalPrompt.Typed(doc.RootElement, session, now, out var at, out var text, out _)) continue;
                    var midTurn = ApprovalPrompt.S(doc.RootElement, "type") == "attachment";
                    if (prompts.Count > 0 && prompts[^1].Text == text && prompts[^1].MidTurn != midTurn) continue;
                    prompts.Add((at, text, midTurn));
                }
                catch (JsonException) { }   // a half-written line is no prompt
            }
            if (prompts.Count >= want || start == 0) break;
        }
        return prompts.TakeLast(want).Select(p => (p.At, p.Text)).ToList();
    }

    // ---- the passes ---------------------------------------------------------------------------------------------------

    // the programs whose arguments are only text to them
    private const string Kor = @"(?:(?:""[^""]*[\\/]|'[^']*[\\/]|\S*[\\/])?kor(?:\.exe)?[""']?)";
    private static readonly Regex Carrier = new(
        @"\A(?:" + Kor + @"\s+(?:record|recall)|git(?:\s+-C\s+(?:""[^""]*""|'[^']*'|\S+))?\s+(?:commit|tag|notes|log|grep|show|diff)|echo|printf|" +
        @"Write-(?:Host|Output|Warning|Verbose|Information|Error)|cat|bat|less|more|head|tail|grep|rg|sed|wc|file|stat|diff|ls|" +
        @"Get-\w+|Select-String|Select-Object|Where-Object|Measure-Object|Test-Path|type|" +
        @"Set-Content|Add-Content|Out-File|Tee-Object|tee|New-Item)(?=\s|\z)", Opt);
    // the event-log rule matches on a PATH, so Get-Content of it, or a variable holding it, is the pull and not a mention of it
    private static readonly Regex Prints = new(@"\A(?:" + Kor + @"|git|echo|printf|Write-\w+)\s", Opt);
    private static readonly Regex Writer = new(@"\A(?:Set-Content|Add-Content|Out-File|Tee-Object|tee|New-Item)\b", Opt);
    private static readonly Regex OnlyAString = new(
        @"\A(?:(?:\$(?:\w+:)?\w+\s*=\s*|[A-Za-z_]\w*=)?(?:'[^']*'|""[^""`$]*""))\z", RegexOptions.CultureInvariant);
    private static readonly Regex Redirected = new(@">{1,2}\s*[""']?" + Share, Opt);
    private static readonly Regex ShareWord = new(@"\A" + Share, Opt);

    // The other commands that may stand beside a mention: none of them runs text. A LIST OF WHAT IS SAFE, not of what runs: a
    // runner can be assigned ($r = iex $c), wrapped (timeout 60 bash x) or a file with no extension, so anything not here refuses.
    private static readonly Regex Harmless = new(
        @"\A(?:(?:cd|chdir|pushd|popd|Set-Location|Push-Location|Pop-Location|mkdir|date|sleep|Start-Sleep|true|sort|uniq|cut|tr|Out-Null|Out-String|Sort-Object|Format-\w+)(?=\s|\z)" +
        @"|git(?:\s+-C\s+(?:""[^""]*""|'[^']*'|\S+))?\s+(?:add|status|push|fetch|rev-parse|branch)(?=\s|\z)|[A-Za-z_]\w*=[^\s""'$`]*\z|[^\w$&.]*\z)", Opt);
    // and these words outside quotes, wherever they stand
    private static readonly Regex RunsText = new(
        @"\bxargs\b|\bscriptblock\b|\.Invoke\w*\(|\bInvokeScript\b|\bCommandLine\b|(?<![&>\d])&\s*(?:[$({]|""[^""]*\$)", Opt);

    /// <summary>One command read once: what is data in it, where its commands start and end, and whether anything in it could run
    /// text.</summary>
    private sealed class Reading
    {
        private readonly string _text, _neutral;
        private readonly Shell _shell;
        private readonly string? _cwd;
        private readonly bool _proved, _runsText, _writesToShare, _literalBodies;
        private readonly IReadOnlyList<CommandSegment> _segments;
        private readonly List<(int A, int B, bool Prints)> _carried = new();

        public Reading(string tool, string command, string? cwd)
        {
            _shell = tool == "PowerShell" ? Shell.PowerShell : Shell.Bash;
            _cwd = cwd;
            _text = command.Replace('\r', ' ');
            var r = ShellText.Neutralise(command, _shell);
            _neutral = r.Neutral;
            _proved = r.Unproved is null;
            _segments = CommandSegments.Of(command, _shell, readScripts: false);
            // a body that expands $( ) can run a command from inside the text
            _literalBodies = _shell == Shell.PowerShell ? !Regex.IsMatch(_text, @"@""[ \t]*\n")
                : !Regex.IsMatch(_text, @"<<-?[ \t]*[A-Za-z_]");
            _runsText = RunsText.IsMatch(_neutral) || !_segments.All(s => Named(s) is var n && (Carrier.IsMatch(n) || OnlyAString.IsMatch(n) || Harmless.IsMatch(n) || ClosesABody(n)));
            _writesToShare = _segments.Any(s => Redirected.IsMatch(s.Text)
                || (Writer.IsMatch(s.Text) && CommandSegments.Words(s.Text).Any(w => ShareWord.IsMatch(w))));
            var from = 0;
            foreach (var s in _segments.Where(s => s.Depth == 0))
            {
                var a = _text.IndexOf(s.Text, from, StringComparison.Ordinal);
                if (a < 0) continue;   // a line continuation was joined: the segment's place is unknown, so it excuses nothing
                from = a + s.Text.Length;
                var named = Named(s);
                if (Carrier.IsMatch(named) || OnlyAString.IsMatch(named)) _carried.Add((a, from, Prints.IsMatch(named)));
            }
        }

        /// <summary>The segment with its program's name put in when bash runs it from a variable the command assigned ("$K" record).</summary>
        private string Named(CommandSegment s)
        {
            if (s.Shell != Shell.Bash || Regex.Match(s.Text, @"\A""?\$\{?(?<n>\w+)\}?""?(?=\s)") is not { Success: true } m) return s.Text;
            return Literal(m.Groups["n"].Value, _text.Length, 1) is { } v ? $"\"{v}\"{s.Text[m.Length..]}" : s.Text;
        }

        /// <summary>A heredoc's closing word, which the split leaves as a segment: as many of them as bodies it opens, so that
        /// <c>cat &lt;&lt;'BASH' | BASH</c> is not read as one.</summary>
        private bool ClosesABody(string segment) => _shell == Shell.Bash && Regex.IsMatch(segment, @"\A\w+\z")
            && Regex.Matches(_text, $@"<<-?[ \t]*\\?([""']?){segment}\1(?!\w)", RegexOptions.CultureInvariant).Count == _segments.Count(s => s.Text == segment);

        /// <summary>Why the rule does not stand at this place in the command, or null when it does.</summary>
        public string? Pass(Kind kind, int at)
        {
            if (!_proved || _writesToShare) return null;
            if (!_runsText && (InBody(at) || _carried.Any(c => at >= c.A && at < c.B && (c.Prints || kind != Kind.EventLog)))) return "mention";
            if (kind != Kind.EventLog && LiteralData(at)) return "mention";
            if (kind is not (Kind.Copy or Kind.Process) || !CommandStartsAt(at)) return null;
            var words = Statement(at);
            if (words is null) return null;
            return kind == Kind.Process ? IsGetRead(words) ? "read method" : null : IsFetch(words, at) ? "fetch" : null;
        }

        // D9 W10 (F6.1/F6.2, 20821 21037): what could run a stored string, anywhere OUTSIDE quotes in the command. When none is
        // there, an action name inside a quoted literal that is assigned or used as a regex/like operand is data.
        private static readonly Regex Evaluates = new(
            @"(?<![\w$-])(?:iex|Invoke-Expression|Invoke-Command|Invoke-CimMethod|Invoke-WmiMethod|Start-Process|Start-Job|Register-\w+|eval|source|exec|bash|sh|zsh|pwsh|powershell|cmd|wsl|psexec|xargs|ScriptBlock|AddScript|NewScriptBlock|CommandLine)(?:\.exe)?(?![\w-])" +
            @"|-(?:Command|EncodedCommand|ArgumentList|Arguments|ScriptBlock|FilePath)\b|\.Invoke\w*\(|\.(?:ps1|psm1|sh|bash|cmd|bat)\b|(?<![&>\d])&(?!&)|(?<![\w-])\.\s+[$""'\w]|`", Opt);

        private List<(int A, int B, bool Code)>? _quotes;
        private bool? _evaluates;

        /// <summary>The top-level quoted strings: [A, B) with the quotes, and whether text inside can run (a "..." with $( ) or a
        /// bash backtick). Heredoc and here-string bodies are skipped (they are already data).</summary>
        private List<(int A, int B, bool Code)> Quotes()
        {
            if (_quotes is not null) return _quotes;
            var list = new List<(int, int, bool)>();
            var c = _text.ToCharArray();
            ToolClassifier.BlankHeredocs(c);
            var t = new string(c);
            var ps = _shell == Shell.PowerShell;
            for (var i = 0; i < t.Length; i++)
            {
                var ch = t[i];
                if ((ps && ch == '`') || (!ps && ch == '\\')) { i++; continue; }
                if (ch == '#' && (i == 0 || char.IsWhiteSpace(t[i - 1]))) { while (i < t.Length && t[i] != '\n') i++; continue; }
                if (ch is not ('\'' or '"')) continue;
                var j = i + 1;
                var code = false;
                for (; j < t.Length; j++)
                {
                    if (ch == '\'' && t[j] == '\'') { if (ps && j + 1 < t.Length && t[j + 1] == '\'') { j++; continue; } break; }
                    if (ch == '"')
                    {
                        if ((ps && t[j] == '`') || (!ps && t[j] == '\\')) { j++; continue; }
                        if (ps && t[j] == '"' && j + 1 < t.Length && t[j + 1] == '"') { j++; continue; }
                        if (t[j] == '"') break;
                        if (t[j] == '$' && j + 1 < t.Length && t[j + 1] == '(') code = true;
                        if (!ps && t[j] == '`') code = true;
                    }
                }
                if (j >= t.Length) { list.Clear(); _quotes = list; return list; }   // never closed: nothing is proved data
                list.Add((i, j + 1, code));
                i = j;
            }
            return _quotes = list;
        }

        /// <summary>Is the action name at this place inside a quoted literal that is only data: the whole value of an assignment
        /// ($pat = '...', x='...') or the right side of -match / -like / -replace / -split, with no $( ) in it, and nothing
        /// outside quotes anywhere in the command that could run a stored string (<see cref="Evaluates"/>; a bash segment run
        /// from a variable counts too). Same-class miss kept: a function the command defines that runs its argument through a
        /// .NET call this list does not name.</summary>
        private bool LiteralData(int at)
        {
            var q = Quotes().FirstOrDefault(s => at > s.A && at < s.B - 1);
            if (q == default || q.Code) return false;
            var i = q.A - 1;
            while (i >= 0 && _text[i] is ' ' or '\t') i--;
            var before = _text[..(i + 1)];
            var operand = Regex.IsMatch(before, @"-(?:[ic])?(?:not)?(?:match|like|replace|split)\z", Opt);
            var a = _shell == Shell.PowerShell
                ? Regex.Match(before, @"(?:\A|[;\n{(]|\|)\s*\$(?<n>\w+)\s*=\z", Opt)
                : Regex.Match(before, @"(?:\A|[;\n&|(]|\b(?:then|do|else))\s*(?:export\s+|local\s+)?(?<n>[A-Za-z_]\w*)=\z", RegexOptions.CultureInvariant);
            if (!(_shell == Shell.PowerShell && operand) && !a.Success) return false;
            // review 7160 (rule 11: a denylist of runners always misses the next wrapper - `timeout 60 $c`, `if $c`, wmic ... $c):
            // POSITIVE now - every use of the assigned variable must be a proven data position, as well as no runner anywhere
            if (a.Success && !OnlyDataUses(a.Groups["n"].Value, a.Index, q.B)) return false;
            if (_evaluates is null)
            {
                var outside = _text.ToCharArray();
                foreach (var s in Quotes()) for (var k = s.A; k < s.B; k++) if (outside[k] != '\n') outside[k] = ' ';
                var o = new string(outside);
                _evaluates = Evaluates.IsMatch(o)
                    || (_shell == Shell.Bash && _segments.Any(s => Regex.IsMatch(s.Text, @"\A""?\$")));
            }
            return _evaluates == false;
        }

        /// <summary>Review 7160: is every use of $name after its assignment (outside single quotes) one that only reads it as text -
        /// the operand of -match / -notmatch / -like / -replace / -split (either side), a hashtable value (@{k=$name}), or bash
        /// `grep [-flags] [-e] "$name"` / `[[ x =~ $name ]]`? Any other use (an argument, a command word, inside "..." handed on)
        /// is not proved data. Same-class miss: a hashtable whose value is later run (& $h.c) - the runner list still refuses it.</summary>
        private bool OnlyDataUses(string name, int skipFrom, int skipTo)
        {
            var n = Regex.Escape(name);
            var sq = Quotes().Where(s => _text[s.A] == '\'').ToList();
            var opts = _shell == Shell.PowerShell ? Opt : RegexOptions.CultureInvariant;
            var op = @"-(?:[ic])?(?:not)?(?:match|like|replace|split)";
            // ${name} as a pair only: `@{c=$swap}`'s closing brace is the hashtable's, not part of the variable (21037)
            // review 7219: the WHOLE command (a function body before the assignment runs after it), every spelling: ${name...}
            // with a modifier (${c:0}, ${c[@]}, ${c%x}) is a use this cannot read, so not data; bash indirection refuses outright
            if (_shell == Shell.Bash && Regex.IsMatch(_text, @"\$\{!|\b(?:declare|local|typeset)\s+-\w*n", RegexOptions.CultureInvariant)) return false;
            foreach (Match u in Regex.Matches(_text, @"\$(?:\{" + n + @"(?<mod>[^}]*)\}|" + n + @"\b)", opts))
            {
                var at = u.Index;
                if (at >= skipFrom && at < skipTo) continue;   // the assignment itself
                if (sq.Any(s => at > s.A && at < s.B)) continue;   // '$name' is text
                if (u.Groups["mod"].Value.Length > 0) return false;
                var pre = _text[..at];
                var post = _text[(at + u.Length)..];
                var data = _shell == Shell.PowerShell
                    ? Regex.IsMatch(pre, op + @"\s*\z", Opt) || Regex.IsMatch(post, @"\A\s*" + op + @"\b", Opt)
                      || (Regex.IsMatch(pre, @"[;{]\s*\w+\s*=\s*\z", Opt) && Regex.IsMatch(post, @"\A\s*[;}]", Opt))
                    : Regex.IsMatch(pre, @"\bgrep(?:\s+-[A-Za-z]+)*(?:\s+-e)?\s+""?\z", RegexOptions.CultureInvariant)
                      || Regex.IsMatch(pre, @"\[\[[^\n]*=~\s*""?\z", RegexOptions.CultureInvariant);
                if (!data) return false;
            }
            return true;
        }

        /// <summary>In a heredoc, here-string or comment: the letters there are blanked in the neutral copy (an escaped character
        /// blanks one letter, never a run of them).</summary>
        private bool InBody(int at)
        {
            var i = at;
            while (i + 1 < _text.Length && !(char.IsLetterOrDigit(_text[i]) && char.IsLetterOrDigit(_text[i + 1]))) i++;
            if (i + 1 >= _text.Length) return false;
            for (; i < _text.Length && char.IsLetterOrDigit(_text[i]); i++) if (_neutral[i] != ' ') return false;
            if (_literalBodies) return true;
            var a = at;
            while (a > 0 && char.IsWhiteSpace(_neutral[a - 1])) a--;
            return !_text[a..at].Contains("$(", StringComparison.Ordinal) && !(_shell == Shell.Bash && _text[a..at].Contains('`'));
        }

        /// <summary>The word here is a command's own name: before it, outside quotes, is the start, a separator, an assignment or a
        /// loop keyword.</summary>
        private bool CommandStartsAt(int at)
        {
            if (_neutral[at] != _text[at]) return false;
            var i = at - 1;
            while (i >= 0 && _neutral[i] is ' ' or '\t' && _text[i] is ' ' or '\t') i--;
            if (i < 0 || _neutral[i] is ';' or '|' or '&' or '(' or '{' or '\n') return true;
            if (_shell == Shell.PowerShell) return _neutral[i] == '=';
            return Regex.IsMatch(_neutral[..(i + 1)], @"(?:\A|[\s;])(?:do|then|else)\z", RegexOptions.CultureInvariant);
        }

        /// <summary>Where the statement at this place ends: the first separator outside its own brackets.</summary>
        private int End(int at)
        {
            var depth = 0;
            for (var i = at; i < _neutral.Length; i++)
            {
                var ch = _neutral[i];
                if (ch is '(' or '{') depth++;
                else if (ch is ')' or '}') { if (--depth < 0) return i; }
                else if (depth == 0 && ch is ';' or '|' or '&' or '\n') return i;
            }
            return _neutral.Length;
        }

        /// <summary>The statement's words, quotes removed; null when an escape in it could move a word's edge.</summary>
        private List<string>? Statement(int at)
        {
            var s = _text[at..End(at)];
            s = Regex.Replace(s, _shell == Shell.PowerShell ? @"`[ \t]?\n" : @"\\[ \t]?\n", " ");
            if (_shell == Shell.PowerShell ? s.Contains('`') : Regex.IsMatch(s, @"\\[\s""']|\$'")) return null;
            return CommandSegments.Words(s);
        }

        private static readonly Regex MethodParameter = new(@"\A-(?:MethodName|Name)(?::(?<v>.*))?\z", Opt);

        /// <summary>One method name, literal, starting with Get; a splat could carry another one.</summary>
        private static bool IsGetRead(List<string> words)
        {
            if (words.Any(w => Regex.IsMatch(w, @"\A@\w"))) return false;
            if (!words[0].Equals("Invoke-CimMethod", StringComparison.OrdinalIgnoreCase) && !words[0].Equals("Invoke-WmiMethod", StringComparison.OrdinalIgnoreCase)) return false;
            var names = new List<string>();
            for (var i = 1; i < words.Count; i++)
                if (MethodParameter.Match(words[i]) is { Success: true } m)
                    names.Add(m.Groups["v"].Success ? m.Groups["v"].Value : words.ElementAtOrDefault(i + 1) ?? "");
            return names.Count == 1 && Regex.IsMatch(names[0], @"\AGet\w*\z", Opt);
        }

        private bool IsFetch(List<string> words, int at)
        {
            if (!DropRedirects(words, at)) return false;
            var verb = words[0].ToLowerInvariant();
            var destination = verb switch
            {
                "robocopy" or "robocopy.exe" => RobocopyDestination(words),
                "copy-item" when _shell == Shell.PowerShell => CopyItemDestination(words),
                "cp" => _shell == Shell.PowerShell ? CopyItemDestination(words) : CpDestination(words),
                _ => null,
            };
            return destination is not null && OnThisPc(destination, at);
        }

        private static readonly Regex Redirect = new(@"\A(?:\d|\*)?>{1,2}(?<t>.*)\z", RegexOptions.CultureInvariant);

        private bool DropRedirects(List<string> words, int at)
        {
            for (var i = words.Count - 1; i > 0; i--)
            {
                if (Redirect.Match(words[i]) is not { Success: true } m)
                {
                    if (words[i].Contains('>')) return false;
                    continue;
                }
                var target = m.Groups["t"].Value;
                var next = target.Length == 0 && i + 1 < words.Count;
                if (next) target = words[i + 1];
                // an empty target is 2>&1: the & ended the statement
                if (target.Length > 0 && !target.Equals("$null", StringComparison.OrdinalIgnoreCase) && target != "/dev/null" && !OnThisPc(target, at)) return false;
                words.RemoveRange(i, next ? 2 : 1);
            }
            return true;
        }

        private static readonly Regex RobocopyOption = new(
            @"\A/(?:E|S|Z|B|J|ZB|V|X|L|XO|XN|XC|XX|XL|IS|IT|XF|XD|XJ|FFT|TEE|NP|NS|NC|NFL|NDL|NJH|NJS|ETA|BYTES|(?:R|W|MT|LEV|COPY|DCOPY):\w+|MT|COPYALL)\z", Opt);

        /// <summary>robocopy source destination [files] [options]: the second word, whatever comes after it.</summary>
        private static string? RobocopyDestination(List<string> words)
        {
            if (words.Count < 3) return null;
            static bool Option(string w) => w.StartsWith('-') || (w.StartsWith('/') && !ShareWord.IsMatch(w));
            if (Option(words[1]) || words[2].StartsWith('-') || RobocopyOption.IsMatch(words[2].Replace("//", "/"))) return null;
            foreach (var w in words.Skip(3).Where(Option))
                if (!RobocopyOption.IsMatch(w.StartsWith("//", StringComparison.Ordinal) ? w[1..] : w)) return null;
            return words[2];
        }

        /// <summary>GNU cp [options] source... destination: the last word. -t / --target-directory puts it elsewhere: not read.</summary>
        private static string? CpDestination(List<string> words)
        {
            if (words.Skip(1).Any(w => w.StartsWith('-') && !Regex.IsMatch(w, @"\A-[rRafpvnuidLPHT]+\z", RegexOptions.CultureInvariant))) return null;
            var paths = words.Skip(1).Where(w => !w.StartsWith('-')).ToList();
            return paths.Count >= 2 ? paths[^1] : null;
        }

        private static readonly string[] Switches = { "Container", "Force", "Recurse", "PassThru", "WhatIf", "Confirm", "Verbose", "Debug" };
        private static readonly string[] Valued = { "Path", "LiteralPath", "Destination", "Filter", "Include", "Exclude", "ErrorAction", "WarningAction", "InformationAction", "ProgressAction" };
        // these can move the copy or are not read here; they are listed so that a shortened name is not mistaken for another
        private static readonly string[] NotRead = { "Credential", "FromSession", "ToSession", "ErrorVariable", "WarningVariable", "InformationVariable", "OutVariable", "OutBuffer", "PipelineVariable" };

        /// <summary>Copy-Item [-Path] source [-Destination] destination: named anywhere, or the second unnamed word (the first when
        /// the source is named).</summary>
        private static string? CopyItemDestination(List<string> words)
        {
            string? destination = null;
            var sourceNamed = false;
            var unnamed = new List<string>();
            for (var i = 1; i < words.Count; i++)
            {
                var w = words[i];
                if (!w.StartsWith('-'))
                {
                    while (w.EndsWith(',') && i + 1 < words.Count) w += words[++i];   // 'a', 'b'
                    unnamed.Add(w);
                    continue;
                }
                var colon = w.IndexOf(':');
                var name = colon < 0 ? w[1..] : w[1..colon];
                name = name.ToLowerInvariant() switch { "ea" => "ErrorAction", "wa" => "WarningAction", "infa" => "InformationAction", "lp" or "pspath" => "LiteralPath", _ => name };
                var all = Switches.Concat(Valued).Concat(NotRead).ToList();
                var full = all.Where(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
                if (full.Count == 0) full = all.Where(n => name.Length > 0 && n.StartsWith(name, StringComparison.OrdinalIgnoreCase)).ToList();
                if (full.Count != 1 || NotRead.Contains(full[0])) return null;
                if (Switches.Contains(full[0])) continue;
                var value = colon >= 0 && colon + 1 < w.Length ? w[(colon + 1)..] : i + 1 < words.Count ? words[++i] : null;
                if (value is null) return null;
                while (value.EndsWith(',') && i + 1 < words.Count) value += words[++i];
                if (full[0] == "Destination") { if (destination is not null) return null; destination = value; }
                else if (full[0] is "Path" or "LiteralPath") sourceNamed = true;
            }
            var left = unnamed.Count - (sourceNamed ? 0 : 1);
            if (destination is not null) return left <= 0 ? destination : null;
            return left == 1 ? unnamed[^1] : null;
        }

        /// <summary>A literal path on a drive of this PC, or a relative one when the command stays on this PC. Anything that cannot
        /// be read as one is not.</summary>
        private bool OnThisPc(string path, int at, bool relative = true)
        {
            var p = Resolve(path, at, 0);
            if (p is null || p.Length == 0 || p.IndexOfAny(new[] { '$', '%', '*', '?', '"', '\'', '`', '<', '>', '|', '(', ')', '{', '}', '\n' }) >= 0) return false;
            if (Regex.Match(p, @"\A([A-Za-z]):[\\/]") is { Success: true } d) return LocalDrive(d.Groups[1].Value[0]);
            if (p.Contains(':')) return false;
            if (_shell == Shell.Bash && Regex.Match(p, @"\A/([A-Za-z])(?:/|\z)") is { Success: true } g) return LocalDrive(g.Groups[1].Value[0]);
            if (_shell == Shell.Bash && Regex.IsMatch(p, @"\A/tmp(?:/|\z)")) return true;
            if (!relative || p[0] is '/' or '\\' or '~' or '-') return false;
            return _cwd is not null && Regex.Match(_cwd, @"\A(?:/?)([A-Za-z])(?::[\\/]|/)") is { Success: true } c && LocalDrive(c.Groups[1].Value[0]) && StaysHere();
        }

        private static readonly Regex MovesFolder = new(@"\A(?:cd|chdir|sl|pushd|popd|Set-Location|Push-Location|Pop-Location)(?=\s|\z)", Opt);

        private bool StaysHere()
        {
            foreach (var s in _segments.Where(s => MovesFolder.IsMatch(s.Text)))
            {
                var words = CommandSegments.Words(s.Text).Skip(1).Where(w => !w.Equals("-Path", StringComparison.OrdinalIgnoreCase) && !w.Equals("-LiteralPath", StringComparison.OrdinalIgnoreCase)).ToList();
                if (words.Count != 1) return false;
                var w0 = words[0];
                // a folder under the local one it was in, or a local folder named in full
                if (!OnThisPc(w0, _text.Length, relative: false) && !Regex.IsMatch(w0, @"\A(?:\.{1,2}[\\/])*(?:\w[\w .\\/-]*|\.{1,2})?\z")) return false;
            }
            return true;
        }

        private static bool LocalDrive(char letter)
        {
            try { return new DriveInfo(letter.ToString()).DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Ram; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
        }

        /// <summary>The path with each variable this same command assigned ONCE, before this place, to a literal put in; null when
        /// one is not such a variable ($env:TEMP, a loop variable, a value worked out by a command).</summary>
        private string? Resolve(string value, int before, int depth)
        {
            if (depth > 5) return null;
            string? failed = null;
            var s = Regex.Replace(value, @"\$(?:\{(?<n>\w+)\}|(?<n>[A-Za-z_]\w*)(?!:\w))", m =>
            {
                var v = Literal(m.Groups["n"].Value, before, depth + 1);
                if (v is null) failed = m.Value;
                return v ?? "";
            }, RegexOptions.CultureInvariant);
            return failed is null ? s : null;
        }

        /// <summary>How many ( { are open at this place, on the neutral copy (quoted and body brackets are blanked there).</summary>
        private int Depth(int at)
        {
            var d = 0;
            for (var i = 0; i < at && i < _neutral.Length; i++)
                if (_neutral[i] is '(' or '{') d++;
                else if (_neutral[i] is ')' or '}') d--;
            return d;
        }

        private string? Literal(string name, int before, int depth)
        {
            var ps = _shell == Shell.PowerShell;
            var opt = RegexOptions.CultureInvariant | (ps ? RegexOptions.IgnoreCase : RegexOptions.None);
            var n = Regex.Escape(name);
            var assigned = Regex.Matches(_text, ps ? $@"\$(?:\w+:)?{n}\s*(?:[-+*/%]|\?\?)?=(?!=)" : $@"(?<![\w$-]){n}\+?=", opt)
                .Where(m => !(_neutral[m.Index] == ' ' && _text[m.Index] != ' ')).ToList();   // in a heredoc/here-string body: data
            Match a;
            if (!ps || assigned.Count == 1)
            {
                if (assigned.Count != 1 || assigned[0].Index >= before) return null;
                a = assigned[0];
            }
            else
            {
                // D9 W10 (F6.3, 23104): PowerShell, more than one assignment - the LAST one before the use reaches it when that one
                // is a top-level statement (no block around it), no assignment carries a scope ($script:x set by a function), and,
                // when the use sits inside a block (a loop), no assignment comes after it (the next pass would see that one)
                var prior = assigned.Where(m => m.Index < before).ToList();
                if (prior.Count == 0 || assigned.Any(m => m.Value.Contains(':'))) return null;
                a = prior[^1];
                if (Depth(a.Index) != 0 || (assigned.Count > prior.Count && Depth(Math.Min(before, _neutral.Length)) != 0)) return null;
            }
            if (Regex.IsMatch(_text, ps
                    ? $@"\$\{{?{n}\}}?\s*,[^;\n]*=|foreach\s*\(\s*\$\{{?{n}\b|\$\{{{n}\}}\s*=|\[ref\]\s*\$\{{?{n}\b|\bparam\s*\([^)]*\${n}\b|\b(?:Set|New|Clear|Remove)-Variable\b|\b[sn]v\b|-(?:ov|ev|wv|iv|pv|\w*Variable)\s+[""']?\+?{n}\b"
                    : $@"\b(?:for|select|read|unset|declare|local|export|typeset|mapfile|readarray|getopts|printf\s+-v)\b[^;\n]*\b{n}\b", opt)) return null;
            if (_segments.Any(s => Regex.IsMatch(s.Text, @"\A(?:\.|source|eval|iex|Invoke-Expression)\s", Opt))) return null;
            if (a.Value.TrimEnd()[^2] is '+' or '-' or '*' or '/' or '%' or '?') return null;
            var i = a.Index - 1;
            while (i >= 0 && _neutral[i] is ' ' or '\t') i--;
            if (_neutral[a.Index] != _text[a.Index] || (i >= 0 && _neutral[i] is not (';' or '\n' or '&' or '{'))) return null;
            var from = a.Index + a.Length;
            var raw = _text[from..End(from)].Trim();
            var literal = Regex.Match(raw, ps ? @"\A(?:'(?<q>[^']*)'|""(?<d>[^""`]*)"")\z" : @"\A(?:'(?<q>[^']*)'|""(?<d>[^""`]*)""|(?<d>[^\s""'`$()\\]+))\z", RegexOptions.CultureInvariant);
            if (!literal.Success) return null;
            if (literal.Groups["q"].Success) return literal.Groups["q"].Value;
            return Resolve(literal.Groups["d"].Value, a.Index, depth);
        }
    }

}
