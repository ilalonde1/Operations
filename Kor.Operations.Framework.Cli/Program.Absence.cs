using System.Globalization;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Stall;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// <see cref="AbsenceClaimGuard"/> (#150931, row 9657 part c; the rules and what they miss are its header). It runs INSIDE
/// <c>kor capture-check --hook</c>, the Stop path every enrolled repo already wires, so no settings line is added - the same
/// choice WholeGate made for kor context. The turn is read once and given to both checks; when both block, the one block JSON
/// carries both reasons. Every block is a row in oversight.GuardRefusal (Guard 'absence'). Fails OPEN: a fault allows, logged.
/// <c>kor capture-check --absence-replay &lt;rows.tsv&gt; [--judged j.txt]</c>: each logged 'absence-log' row (id, session,
/// repo, at, rule, judgement, matched - tab separated) re-decided on its own transcript turn. Reads only.
/// <c>kor capture-check --absence-dump &lt;transcript.jsonl&gt; --line N</c>: the turn holding line N, its calls and reply.
/// </summary>
public static partial class Program
{
    /// <summary>The absence verdict for the hook's turn; logged when it blocks. Null on any fault (logged) - fails open.</summary>
    internal static AbsenceClaimGuard.Verdict? AbsenceVerdict(ClaudeCapture.HookInput h, TurnCapture.Turn? turn, Options o, string hookErrorLog,
                                                              Func<string, string?>? env = null, BrainDb? board = null, bool log = true)
    {
        try
        {
            var v = AbsenceClaimGuard.Decide(turn, h.StopHookActive, env ?? Environment.GetEnvironmentVariable);
            if (!v.Block || (!log && board is null)) return v;
            try
            {
                var repo = h.Cwd is not null && Directory.Exists(h.Cwd) && Git.TopLevelFast(h.Cwd) is { } top ? Git.ModuleOf(top) : null;
                var rule = $"#150931 ({(v.Claim!.Kind == AbsenceClaimGuard.Kind.Session ? "S" : "F")}) {v.Claim.Phrase}";
                var matched = BrainStore.Clip(v.Claim.Sentence, 400) ?? "";
                if (board is not null) StallStore.LogGuardRefusal(board, AbsenceClaimGuard.GuardName, rule, h.SessionId, repo, matched);
                else BrainDb.Use3s(KorStandardsConnection.Login.Board, b => StallStore.LogGuardRefusal(b, AbsenceClaimGuard.GuardName, rule, h.SessionId, repo, matched));
            }
            catch (Exception e) when (e is not OutOfMemoryException) { LogHookError(hookErrorLog, o, e); }   // logging never changes the block
            return v;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { LogHookError(hookErrorLog, o, e); return null; }
    }

    private static int AbsenceReplay(string rowsFile, string? judgedFile, TextWriter output)
    {
        var judged = new Dictionary<string, (string J, string Note)>(StringComparer.Ordinal);
        if (judgedFile is not null)
            foreach (var l in File.ReadAllLines(judgedFile))
                if (l.Split('|', 3) is { Length: 3 } p) judged[p[0].Trim()] = (p[1].Trim(), p[2].Trim());
        var rows = File.ReadAllLines(rowsFile).Select(l => l.Split('\t')).Where(p => p.Length >= 7 && int.TryParse(p[0], out _)).ToList();
        var cache = new Dictionary<string, (List<string> Lines, List<(int Line, DateTimeOffset? At, string Text)> Texts)>(StringComparer.Ordinal);
        int found = 0, block = 0, right = 0, wrong = 0, unjudged = 0, notFound = 0;
        foreach (var p in rows)
        {
            var (id, session, matched) = (p[0], p[1], p[6]);
            DateTimeOffset? at = DateTimeOffset.TryParse(p[3], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var a0) ? a0 : null;
            var path = TranscriptOf(session);
            if (path is null) { notFound++; output.WriteLine($"{id}\tNO-TRANSCRIPT\t{session}"); continue; }
            if (!cache.TryGetValue(path, out var tx)) cache[path] = tx = ReadTexts(path);
            var hit = TurnAtStop(tx.Lines, tx.Texts, matched, at);
            if (hit is null) { notFound++; output.WriteLine($"{id}\tNO-TURN\t{Path.GetFileName(path)}\t{Head(matched, 120)}"); continue; }
            found++;
            var v = AbsenceClaimGuard.Decide(hit, false, _ => null);
            var j = judged.TryGetValue(id, out var jj) ? jj.J : "-";
            if (v.Block)
            {
                block++;
                if (j == "right") right++; else if (j == "wrong") wrong++; else unjudged++;
            }
            output.WriteLine($"{id}\t{(v.Block ? "BLOCK" : "allow")}\tjudged:{j}\t{Path.GetFileName(path)} L{hit.Start.Line}-{hit.EndLine}\t" +
                             (v.Claim is { } c ? $"{c.Kind} '{c.Phrase}' keys[{string.Join(",", c.Keys.Take(6))}] | {Head(c.Sentence, 200)}" : v.Why) +
                             // an allowed claim names the call that proved it
                             (v.Block ? "" : string.Concat(AbsenceClaimGuard.Claims(hit.FinalReply).Select(c =>
                                 $" || {c.Kind} '{c.Phrase}' proved by " + (AbsenceClaimGuard.Artifact(c, hit.Tools) is { } a ? $"L{a.Line} {a.Name} {Head(a.Input ?? "", 90)}" : "-")))));
        }
        output.WriteLine($"absence replay: {rows.Count} rows; {found} turns found, {notFound} not found; would block {block} of {found} " +
                         $"(judged right {right}, judged wrong {wrong}, unjudged {unjudged})");
        return 0;
    }

    /// <summary>The transcript's lines and each assistant line's text (squashed), with its time.</summary>
    private static (List<string> Lines, List<(int Line, DateTimeOffset? At, string Text)> Texts) ReadTexts(string path)
    {
        var lines = new List<string>();
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var r = new StreamReader(fs))
            for (string? l; (l = r.ReadLine()) is not null;) lines.Add(l);
        var texts = new List<(int, DateTimeOffset?, string)>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (!lines[i].Contains("\"type\":\"assistant\"") || !lines[i].Contains("\"text\"")) continue;
            try
            {
                using var d = System.Text.Json.JsonDocument.Parse(lines[i]);
                var root = d.RootElement;
                if (!root.TryGetProperty("message", out var m) || !m.TryGetProperty("content", out var c) || c.ValueKind != System.Text.Json.JsonValueKind.Array) continue;
                var sb = new System.Text.StringBuilder();
                foreach (var b in c.EnumerateArray())
                    if (b.TryGetProperty("type", out var bt) && bt.GetString() == "text" && b.TryGetProperty("text", out var t)) sb.Append(t.GetString()).Append('\n');
                if (sb.Length == 0) continue;
                DateTimeOffset? at = root.TryGetProperty("timestamp", out var ts) && DateTimeOffset.TryParse(ts.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var x) ? x : null;
                texts.Add((i + 1, at, AbsenceClaimGuard.Squash(sb.ToString())));
            }
            catch (System.Text.Json.JsonException) { }
        }
        return (lines, texts);
    }

    /// <summary>
    /// The turn as the Stop that logged the row saw it: the assistant line holding the logged window (whitespace squashed; the
    /// latest such line at or before the row's time), then the transcript CUT after that line, and its last turn - what
    /// LastTurn read at that moment (a turn can stop, be woken by a line that is not a prompt, and go on: 16308).
    /// </summary>
    internal static TurnCapture.Turn? TurnAtStop(List<string> lines, List<(int Line, DateTimeOffset? At, string Text)> texts, string matched, DateTimeOffset? at)
    {
        var m = AbsenceClaimGuard.Squash(matched).Replace("[redacted]", "");
        var probes = new List<string>();
        foreach (var (s, n) in new[] { (m.Length / 2 - 40, 80), (0, 60), (Math.Max(0, m.Length - 60), 60), (m.Length / 2 - 20, 40) })
            if (s >= 0 && s + n <= m.Length) probes.Add(m.Substring(s, n));
        if (probes.Count == 0) probes.Add(m);
        foreach (var probe in probes)
        {
            var cands = texts.Where(t => t.Text.Contains(probe, StringComparison.Ordinal)).ToList();
            if (cands.Count == 0) continue;
            var pick = cands.Where(c => at is null || c.At is null || c.At <= at.Value.AddSeconds(5)).DefaultIfEmpty(cands[0]).Last();
            var turns = TurnCapture.TurnsOf(lines.Take(pick.Line).ToList());
            return turns.Count > 0 ? turns[^1] : null;
        }
        return null;
    }

    internal static string? TranscriptOf(string session)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");
        if (!Directory.Exists(root)) return null;
        foreach (var d in Directory.EnumerateDirectories(root))
        {
            var f = Path.Combine(d, session + ".jsonl");
            if (File.Exists(f)) return f;
        }
        return null;
    }

    private static int AbsenceDump(string path, int line, TextWriter output)
    {
        // the transcript as a Stop at that line saw it
        var t = TurnCapture.TurnsOf(ReadTexts(path).Lines.Take(line).ToList()).LastOrDefault();
        if (t is null) { output.WriteLine("no turn"); return 1; }
        output.WriteLine($"turn L{t.Start.Line}-L{t.EndLine} {t.Start.At:O} origin {t.Start.Origin}; first stop L{t.FirstStopLine?.ToString(CultureInfo.InvariantCulture) ?? "-"}");
        output.WriteLine("PROMPT: " + Head(t.Start.Text, 400));
        foreach (var c in t.Tools) output.WriteLine($"  L{c.Line} {c.Name}: {Head(c.Input ?? "", 300)}{(c.IsError ? " [error]" : "")} => {Head(c.Output ?? "", 200)}");
        if (t.FirstStopReply is { Length: > 0 } fs) output.WriteLine("FIRST-STOP REPLY: " + fs);
        output.WriteLine("REPLY: " + t.FinalReply);
        var v = AbsenceClaimGuard.Decide(t.AtFirstStop(), false, _ => null);
        output.WriteLine($"VERDICT (first stop): {(v.Block ? "BLOCK" : "allow")} - {v.Why}");
        foreach (var c in AbsenceClaimGuard.Claims(t.AtFirstStop().FinalReply))
            output.WriteLine($"  claim {c.Kind} '{c.Phrase}' names[{string.Join(", ", c.Names)}] keys[{string.Join(", ", c.Keys)}] artifact: " +
                             (AbsenceClaimGuard.Artifact(c, t.AtFirstStop().Tools) is { } a ? $"L{a.Line} {a.Name}" : "NONE"));
        return 0;
    }
}
