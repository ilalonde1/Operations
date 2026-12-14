using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Context;
using Kor.Operations.Framework.Stall;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// <see cref="BoardGuard"/> (IAN'S PLAN step 6, row 9657; the rules and what they miss are its header), ported from Framework
/// tools/claude_board_guard.py. It runs INSIDE <c>kor context --hook</c> on Stop, FIRST - before the handover block, the
/// whole-source gate and the promise check - because in every KOR folder's settings the Python's Stop entry runs before
/// kor context; when more than one blocks, the one block JSON carries every reason, the board's first. The personal folders
/// run it alone: <c>kor context --only board --no-log --hook</c>. Every block is a row in oversight.GuardRefusal (Guard
/// 'board') except under --no-log or for a personal session. Fails OPEN.
/// <c>kor context --replay &lt;refusals.json&gt; --guard board</c>: each logged 'board' refusal (the GuardRefusal rows FOR JSON:
/// Id, Guard, Session, At, Judgement, Matched) re-judged as the Python's claude_board_guard_test.py --replay re-judges it - the
/// session's last main-chain text at or before At, against the states the refusal itself recorded. Reads only.
/// </summary>
public static partial class Program
{
    /// <summary>The board verdict for a Stop, logged when it blocks (unless <paramref name="noLog"/> or personal); null to let it
    /// stop. Any fault allows, logged to the hook error file.</summary>
    private static BoardGuard.Verdict? BoardRefusal(Options o, string? path, bool stopActive, string? session, string? cwd, bool noLog,
                                                    BrainDb? board, string hookErrorLog,
                                                    Func<string, IReadOnlyList<int>, IReadOnlyDictionary<int, string>>? reader = null)
    {
        try
        {
            var v = BoardGuard.DecideStop(path, stopActive, cwd, reader);
            if (v is null) return null;
            // row 9587: a personal session writes nothing to KorStandards (the board read is personal, or the cwd is a personal repo)
            if (!noLog && v.Board != BoardGuard.Personal && !BoardGuard.IsPersonalRepo(cwd))
            {
                try
                {
                    var repo = cwd is not null && Directory.Exists(cwd) && Git.TopLevelFast(cwd) is { } top ? Git.ModuleOf(top) : null;
                    if (board is not null) StallStore.LogGuardRefusal(board, BoardGuard.GuardName, v.Rule, session, repo, v.Reason);
                    else BrainDb.Use3s(KorStandardsConnection.Login.Board, b => StallStore.LogGuardRefusal(b, BoardGuard.GuardName, v.Rule, session, repo, v.Reason));
                }
                catch (Exception e) when (e is not OutOfMemoryException) { LogHookError(hookErrorLog, o, e); }   // logging never changes the block
            }
            return v;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { LogHookError(hookErrorLog, o, e); return null; }
    }

    /// <summary><c>kor context --only board [--no-log] --hook</c>: the board check alone, on Stop of a main session; every other
    /// event and every other kor context rule is skipped (nothing is read for them, no spend line).</summary>
    private static int BoardOnly(Options o, string? ev, string? path, bool sub, bool stopActive, string? session, string? cwd, TextWriter output,
                                 bool hook, BrainDb? board, string hookErrorLog)
    {
        if (ev != "Stop" || sub) { if (!hook) output.WriteLine($"allow: --only board judges a main session's Stop, not {(sub ? "a subagent's " : "")}{ev ?? "-"}"); return 0; }
        var v = BoardRefusal(o, path, stopActive, session, cwd, o.Get("--no-log") is not null, board, hookErrorLog);
        if (v is not null) output.WriteLine(hook ? WholeJson("Stop", v.Reason) : $"block (board, {v.Board}): {v.Reason}");
        else if (!hook) output.WriteLine("let it stop: the reply does not contradict the board (or the board could not be read)");
        return 0;
    }

    private static readonly Regex HeldState = new(@"row (\d+): the reply says \w+; the board holds (\w+)", RegexOptions.CultureInvariant);

    /// <summary>The differential: the Python test's replay(), in C#. One line per refusal and one summary line.</summary>
    private static int BoardReplay(string refusalsJson, TextWriter output)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(refusalsJson));
        int rows = 0, kept = 0;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (Str(r, "Guard") != "board") continue;
            rows++;
            var id = r.GetProperty("Id").ToString();
            var judgement = Str(r, "Judgement") ?? "None";
            var states = new Dictionary<int, string>();
            foreach (Match m in HeldState.Matches(Str(r, "Matched") ?? "")) states[int.Parse(m.Groups[1].Value)] = m.Groups[2].Value;
            var path = Str(r, "Session") is { } s ? TranscriptOf(s) : null;
            var text = path is null ? null : BoardGuard.LastAssistantTextOrNull(path, Str(r, "At") ?? "");
            if (text is null) { output.WriteLine($"{id} {judgement}: transcript text not found - not replayed"); continue; }
            var bad = BoardGuard.Contradictions(text, states, BoardGuard.Kor);
            if (bad.Count > 0) kept++;
            output.WriteLine($"{id} {judgement}: {(bad.Count > 0 ? "STILL REFUSED" : "released")} [{string.Join(", ", bad.Select(b => $"({b.Id}, '{b.Claimed}', '{b.State}')"))}]");
        }
        output.WriteLine($"replay: {rows} board refusals; still refused {kept}, released {rows - kept}");
        return 0;
    }
}
