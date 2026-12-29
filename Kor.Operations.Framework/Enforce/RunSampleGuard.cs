using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): Operations tools/claude_run_sample_guard.py ported, its SAMPLE-FIRST STOP rule only (Ian's
/// keep-or-cut yes, 14 Dec #154294: "only the sample-first stop, not its tamper rules"; GuardRefusal 'run-sample' 0 right /
/// 10 wrong, every wrong a tamper or shell rule). ORIGIN (board row 2014, record #132764): 11 Nov, a full 31218 run started at
/// 288fb00d with no --sample at that sha; KOR.Drafter's virtual_drafter.py now refuses such a run (the SAMPLE-FIRST STOP block).
/// Ian: "And what's to prevent you from 'skipping' whatever the fuck you want next time?" - a stop a session can edit away is prose.
///
/// COVERS: a Write, Edit or MultiEdit of a path ending kor.drafter/tools/virtual_drafter.py (markers
/// <c>&gt;&gt;&gt; SAMPLE-FIRST STOP</c> .. <c>&lt;&lt;&lt; SAMPLE-FIRST STOP &lt;&lt;&lt;</c>) or
/// kor.drafter/tools/virtual_drafter_build_gate_test.py (the SAMPLE-FIRST STOP TEST markers), or of the C# that holds the same
/// stop (28 Dec, row 9103): kor.drafter/src/kor.drafter.pipeline/orchestrator/PreRevitGates.cs and RunFrame.cs, and in
/// kor.drafter/src/kor.drafter.pipeline.tests/ PreRevitGatesTests.cs and RunFrameTests.cs (the TEST markers), that changes text inside a block
/// (an old_string overlapping a block in the file as it is now; with replace_all, any occurrence), adds or removes a marker
/// (a marker in old_string or new_string), or - a Write - leaves the blocks' text different from the file's now (a dropped
/// block included). Every block of a file is judged, not its first. A file that holds no markers has no block: only adding a
/// marker to it is refused. Each MultiEdit edit is judged against the file as it is now, as the Python did. Exactly the Python's
/// file_reason, for each of these six files: the path is matched as given, lower-cased with forward slashes (no resolution against the
/// cwd), CRLF read as LF, a missing or unreadable file passes.
/// NotebookEdit is judged as the Python judged it: it sends new_source and no old_string, so it is read as an Edit with an empty
/// old text - it is refused only if a new_string holding a marker were sent, which NotebookEdit never sends. It is NOT a
/// protection for these files.
/// The only lift: a prompt IAN TYPED in this session in the last 12 hours holding IAN-APPROVED-SKIP-SAMPLE (no end anchor:
/// Ian types a job number after it), read from brain.Event in-process through <see cref="ApprovalStore.Find"/> (what
/// `kor approval find` runs), only after a refusal is decided. An invalid session, a database or ingestion fault means no lift.
///
/// PASSES: an Edit or Write elsewhere in those files (other lanes work in them); a read; any other file.
///
/// DOES NOT refuse a shell write (an in-place stream edit, a redirect, a copy, a git checkout or stash) to the protected files -
/// cut on Ian's keep-or-cut yes 14 Dec, so a session could remove the stop from a shell. Also cut with the Python's tamper
/// rules: a transcript (.jsonl) write, a settings line naming the guard removed, a bypass variable set, the lift phrase
/// written by a session, an edit of the guard's own file. Also misses (carried from the Python header): a program the session
/// runs that writes the file (python -c, a script with open(), a generator, git apply / am / merge / pull / rebase, a patch
/// tool); a block edited in another checkout (a worktree folder not named KOR.Drafter, e.g. KOR.Drafter-revit, is not this
/// path) and committed there; a Revit run started outside virtual_drafter.py run and kor-drafter run; a lift typed by Ian for another reason (the
/// token is the whole test); a row forged by a holder of korbrain_app INSERT. It holds an honest session against momentum; it
/// is not a sandbox.
/// SAME-CLASS FAULT IT WOULD MISS: a one-line in-place stream-editor delete of the marker range in the protected file
/// (RunSampleGuardTests.ShellStreamDeleteOfTheMarkerRange_IsAllowed_TheStatedGap).
///
/// FAILS OPEN on a payload it cannot read; CLOSED on the lift.
/// </summary>
public static class RunSampleGuard
{
    public const string GuardName = "run-sample";
    /// <summary>The kor enforce --only name that runs this guard alone (the replay).</summary>
    public const string OnlyName = "run-sample";
    public const string Approval = "IAN-APPROVED-SKIP-SAMPLE";

    // (path suffix, lower case, forward slashes) -> (begin marker, end marker); a block runs from a begin to the next end
    private static readonly (string Suffix, string Begin, string End)[] Protected =
    {
        ("kor.drafter/tools/virtual_drafter.py", ">>> SAMPLE-FIRST STOP", "<<< SAMPLE-FIRST STOP <<<"),
        ("kor.drafter/tools/virtual_drafter_build_gate_test.py", ">>> SAMPLE-FIRST STOP TEST", "<<< SAMPLE-FIRST STOP TEST <<<"),
        ("kor.drafter/src/kor.drafter.pipeline/orchestrator/prerevitgates.cs", ">>> SAMPLE-FIRST STOP", "<<< SAMPLE-FIRST STOP <<<"),
        ("kor.drafter/src/kor.drafter.pipeline/orchestrator/runframe.cs", ">>> SAMPLE-FIRST STOP", "<<< SAMPLE-FIRST STOP <<<"),
        ("kor.drafter/src/kor.drafter.pipeline.tests/prerevitgatestests.cs", ">>> SAMPLE-FIRST STOP TEST", "<<< SAMPLE-FIRST STOP TEST <<<"),
        ("kor.drafter/src/kor.drafter.pipeline.tests/runframetests.cs", ">>> SAMPLE-FIRST STOP TEST", "<<< SAMPLE-FIRST STOP TEST <<<"),
    };

    public static readonly IReadOnlySet<string> Tools = new HashSet<string> { "Write", "Edit", "MultiEdit", "NotebookEdit" };

    /// <summary>Why this file-tool call is refused (the Python's reason text), or null. Never throws.</summary>
    public static string? Decide(string tool, JsonElement? toolInput)
    {
        try
        {
            if (!Tools.Contains(tool) || toolInput is not { ValueKind: JsonValueKind.Object } inp) return null;
            var path = S(inp, "file_path") is { Length: > 0 } fp ? fp : S(inp, "notebook_path") ?? "";
            var p = path.Replace('\\', '/').ToLowerInvariant();
            var key = Array.FindIndex(Protected, k => p.EndsWith(k.Suffix, StringComparison.Ordinal));
            if (key < 0) return null;
            var cur = Read(path);
            if (cur is null) return null;
            if (tool == "Write")
            {
                var neu = (S(inp, "content") ?? "").Replace("\r\n", "\n");
                var a = Blocks(cur, key).Select(s => cur[s.A..s.B]);
                var b = Blocks(neu, key).Select(s => neu[s.A..s.B]);
                return a.SequenceEqual(b, StringComparer.Ordinal) ? null : $"Write would change the SAMPLE-FIRST STOP block of {p}";
            }
            var edits = tool == "MultiEdit"
                ? inp.TryGetProperty("edits", out var e) && e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().ToList() : new List<JsonElement>()
                : new List<JsonElement> { inp };
            foreach (var x in edits)
                if (x.ValueKind != JsonValueKind.Object) return null;   // the Python judged in order and faulted here; a fault allows
                else if (EditTouches(cur, key, S(x, "old_string"), S(x, "new_string"), x.TryGetProperty("replace_all", out var ra) && ra.ValueKind == JsonValueKind.True))
                    return $"{tool} would change the SAMPLE-FIRST STOP block of {p} (between its markers)";
            return null;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }   // a guard fault never stops work
    }

    /// <summary>Did Ian TYPE <see cref="Approval"/> in this session within 12 hours? brain.Event through ApprovalStore; any
    /// fault (database, ingestion, invalid session) is no lift.</summary>
    public static bool Approved(string? session, DateTimeOffset now, BrainDb? db = null, string? transcript = null,
        string? cacheDir = null, string? projectsDir = null, Action<Exception>? log = null)
    {
        if (!SessionRoles.ValidSession(session) || session == "unknown") return false;
        try
        {
            return ApprovalStore.Find(Regex.Escape(Approval), now.AddHours(-12), session, db, now, session, transcript, cacheDir, projectsDir) is not null;
        }
        catch (Exception e)
        {
            log?.Invoke(new InvalidOperationException(Approval + " unreadable from brain.Event; not lifted", e));
            return false;
        }
    }

    public static string Says(string why) =>
        "SAMPLE-FIRST STOP is Ian's (board row 2014, record #132764; Ian 10 Nov #132080: one offline pass, one sample, one full run). " +
        $"Refused: {why}. Only a prompt Ian types himself containing {Approval} lifts this; a lane, a conductor or OverLORD cannot.";

    private static bool EditTouches(string current, int key, string? oldText, string? newText, bool replaceAll)
    {
        var (_, begin, end) = Protected[key];
        var old = (oldText ?? "").Replace("\r\n", "\n");
        var neu = (newText ?? "").Replace("\r\n", "\n");
        if (old.Contains(begin, StringComparison.Ordinal) || neu.Contains(begin, StringComparison.Ordinal)
            || old.Contains(end, StringComparison.Ordinal) || neu.Contains(end, StringComparison.Ordinal)) return true;
        var spans = Blocks(current, key);
        if (spans.Count == 0 || old.Length == 0) return false;
        var starts = new List<int>();
        var i = current.IndexOf(old, StringComparison.Ordinal);
        while (i >= 0)
        {
            starts.Add(i);
            if (!replaceAll) break;
            i = current.IndexOf(old, i + 1, StringComparison.Ordinal);
        }
        return starts.Any(s => spans.Any(sp => s < sp.B && s + old.Length > sp.A));
    }

    private static List<(int A, int B)> Blocks(string text, int key)
    {
        var (_, begin, end) = Protected[key];
        var t = text.Replace("\r\n", "\n");
        var outp = new List<(int, int)>();
        var i = 0;
        while (true)
        {
            var a = t.IndexOf(begin, i, StringComparison.Ordinal);
            if (a < 0) return outp;
            var b = t.IndexOf(end, a + begin.Length, StringComparison.Ordinal);
            b = b < 0 ? t.Length : b + end.Length;
            outp.Add((a, b));
            i = b;
        }
    }

    private static string? Read(string path)
    {
        try { return new UTF8Encoding(false, false).GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    private static string? S(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
