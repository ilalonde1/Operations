using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Context;
using Kor.Operations.Framework.Stall;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// <see cref="PromiseGuard"/> (IAN'S PLAN step 6, row 9657; the rules and what they miss are its header), ported from Framework
/// tools/claude_promise_guard.py. It runs INSIDE <c>kor context --hook</c> on Stop, after the whole-source gate; when both block,
/// the one block JSON carries both reasons. Every block is a row in oversight.GuardRefusal (Guard 'promise'). Fails OPEN.
/// <c>kor context --replay &lt;rows.tsv&gt; --guard promise [--port] [-v]</c>: each logged 'promise' refusal (Id, Judgement, At UTC,
/// Session, Kind, Matched - tab separated) re-judged on its own transcript, cut where the refusal saw it; --port judges with the
/// Python's rule exactly (no narrowing), the differential. Reads only.
/// </summary>
public static partial class Program
{
    /// <summary>The promise verdict for a Stop, logged when it blocks; null to let it stop. Any fault allows, logged.</summary>
    private static PromiseGuard.Verdict? PromiseRefusal(Options o, string path, bool stopActive, string? session, string? cwd, BrainDb? board, string hookErrorLog,
                                                       Func<string, string?>? env = null)
    {
        try
        {
            var v = PromiseGuard.DecideStop(path, stopActive, env ?? Environment.GetEnvironmentVariable);
            if (v is null) return null;
            try
            {
                var repo = cwd is not null && Directory.Exists(cwd) && Git.TopLevelFast(cwd) is { } top ? Git.ModuleOf(top) : null;
                var matched = BrainStore.Clip(v.Reason, 400) ?? "";
                if (board is not null) StallStore.LogGuardRefusal(board, PromiseGuard.GuardName, v.Rule, session, repo, matched);
                else BrainDb.Use3s(KorStandardsConnection.Login.Board, b => StallStore.LogGuardRefusal(b, PromiseGuard.GuardName, v.Rule, session, repo, matched));
            }
            catch (Exception e) when (e is not OutOfMemoryException) { LogHookError(hookErrorLog, o, e); }   // logging never changes the block
            return v;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { LogHookError(hookErrorLog, o, e); return null; }
    }

    private static readonly Regex QuotedPhrase = new("\\(\"(.+?)\"\\)", RegexOptions.CultureInvariant);

    private static string NormPhrase(string s) =>
        Regex.Replace(s.Replace('’', '\'').Replace('–', '-').Replace('—', '-'), @"\s+", " ").Trim();

    private static int PromiseReplay(string rowsFile, bool port, bool verbose, TextWriter output)
    {
        var rows = File.ReadAllLines(rowsFile).Select(l => l.Split('\t')).Where(p => p.Length >= 6 && int.TryParse(p[0], out _)).ToList();
        var cache = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var tally = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var p in rows)
        {
            var (id, judgement, kind, matched) = (p[0], p[1], p[4], p[5]);
            var at = DateTimeOffset.Parse(p[2], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
            void Count(string state) { var k = $"{kind} {judgement} {state}"; tally[k] = tally.GetValueOrDefault(k) + 1; }
            var path = TranscriptOf(p[3]);
            if (path is null) { Count("not found"); output.WriteLine($"{id}\t{judgement}\t{kind}\tNO-TRANSCRIPT"); continue; }
            if (!cache.TryGetValue(path, out var lines))
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var rd = new StreamReader(fs);
                cache[path] = lines = new List<string>();
                for (string? l; (l = rd.ReadLine()) is not null;) lines.Add(l);
            }
            var want = QuotedPhrase.Match(matched) is { Success: true } q ? NormPhrase(q.Groups[1].Value) : null;
            // the refused reply: the last main-chain text at or before the refusal time whose raw rule matches the logged phrase
            // (the live hook can read the transcript before the turn's last text is written to it: 16854)
            int? stop = null;
            var cands = new List<(int Line, string Text)>();
            for (var i = 0; i < lines.Count && want is not null; i++)
            {
                if (!lines[i].Contains("\"type\":\"assistant\"", StringComparison.Ordinal) || !lines[i].Contains("\"text\"", StringComparison.Ordinal)) continue;
                try
                {
                    using var d = JsonDocument.Parse(lines[i]);
                    var e = d.RootElement;
                    if (e.TryGetProperty("isSidechain", out var sc) && sc.ValueKind == JsonValueKind.True) continue;
                    if (e.TryGetProperty("timestamp", out var ts) && DateTimeOffset.TryParse(ts.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) && t > at) continue;
                    var text = string.Join("\n", PromiseGuard.Texts(e.GetProperty("message").GetProperty("content")));
                    if (text.Length == 0) continue;
                    var norm = NormPhrase(text);
                    if (norm.Contains(want, StringComparison.Ordinal) || NormPhrase(PromiseGuard.BodyText(text)).Contains(want, StringComparison.Ordinal)
                        || NormPhrase(PromiseGuard.TailText(text)).Contains(want, StringComparison.Ordinal))
                        cands.Add((i + 1, text));
                }
                catch (Exception x) when (x is JsonException or KeyNotFoundException or InvalidOperationException) { }
            }
            // as the Python replay's --base: the latest candidate the un-narrowed rule, on the text alone, refuses on that phrase
            // (17044: a later text holds the phrase in a sentence the rule passes); else the latest candidate
            foreach (var (line, text) in Enumerable.Reverse(cands))
                if ((PromiseGuard.PromiseIn(text) ?? PromiseGuard.UnmeasuredDuration(text, null, narrow: false)) is { } bm && NormPhrase(bm.Value) == want)
                { stop = line; break; }
            stop ??= cands.Count > 0 ? cands[^1].Line : null;
            if (stop is null) { Count("not found"); output.WriteLine($"{id}\t{judgement}\t{kind}\tTEXT-NOT-FOUND\t{want}"); continue; }
            var (final, ctx) = PromiseGuard.SessionContext(lines, 1, at, stop);
            var v = PromiseGuard.Decide(final, ctx, narrow: !port);
            var state = v is null ? "released" : NormPhrase(v.Phrase) == want ? "still refused" : "refused on another phrase";
            Count(state);
            // refused: the phrase that refuses now, in its sentence; released: the logged phrase in its sentence (what let it go)
            var shown = v is null ? $"released | {SentenceOf(final, want ?? "")}" : $"{v.Rule}: {v.Phrase} | {SentenceOf(final, v.Phrase)}";
            output.WriteLine($"{id}\t{judgement}\t{kind}\t{state}\t{want}\t{shown}" +
                             (verbose ? $"\tL{stop} after=[{string.Join(",", ctx.ToolsAfter)}] launched={ctx.Launched} reviewer={ctx.Reviewer}" : ""));
        }
        output.WriteLine($"promise replay{(port ? " (--port: the Python's rule, no narrowing)" : "")}: {rows.Count} rows; " +
                         string.Join("; ", tally.Select(k => $"{k.Key} {k.Value}")));
        return 0;
    }

    private static string SentenceOf(string text, string phrase)
    {
        var flat = Regex.Replace(PromiseGuard.BodyText(text), @"\s+", " ");
        var i = flat.IndexOf(phrase, StringComparison.Ordinal);
        if (i < 0) return "";
        var s = Math.Max(0, i - 140);
        return flat[s..Math.Min(flat.Length, i + phrase.Length + 60)];
    }
}
