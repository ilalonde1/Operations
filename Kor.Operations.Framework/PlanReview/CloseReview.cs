using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// D9 rule 2 for closes (Ian 26 Dec #164099: a fresh reader at judgement moments, by extending kor plan-review): a board row
/// CLOSE (State done or dropped, <see cref="BoardClose.InSql"/> - the one close detector) run through oq.py -i needs a GO on
/// its SQL file's exact text, as a board INSERT does. <c>kor plan-review review &lt;close.sql&gt;</c> runs the free pointer check
/// (<see cref="BoardClose.Judge"/>) FIRST and spends no reviewer when it refuses (exit 5); then a fresh claude -p reader gets
/// the rows' What and DoneWhen and one question: does the Evidence prove the row's DoneWhen (a drop: why, on whose word).
/// The GO, a CHANGE and accept are the plan review's own (one store, one ledger, <see cref="ReviewStore"/>).
/// DOES NOT COVER: a close run inline (oq.py -q "UPDATE ..."), through lane_row.py --state done or kor_task.py accept (the
/// pointer check reads those; kor_task's own judge reads the last); a reader that says GO on weak evidence; rows its WHERE
/// does not pin by Id (the reader is told none could be read). SAME-CLASS MISS: the same close typed inline instead of
/// saved to a file is never reviewed.
/// </summary>
public static class CloseReview
{
    /// <summary>The oq.py -i inputs of a command that close a board row (the texts kor plan-review's hook reads).</summary>
    public static IEnumerable<string> Files(string command, string? cwd) =>
        Oq.InputTexts(command, cwd ?? Environment.CurrentDirectory).Where(BoardClose.IsClose);

    /// <summary>The hook's refusal for one close file with no GO on its exact text, or null.</summary>
    public static string? Needs(string text, Func<string, string?> verdict)
    {
        var closes = BoardClose.InSql(text);
        if (closes.Count == 0) return null;
        var v = verdict(text);
        if (v == "GO") return null;
        var what = Describe(closes);
        var sha = BoardReview.TextSha(text);
        if (v == "CHANGE")
            return $"BOARD CLOSE REVIEW (D9 rule 2): the fresh reader said CHANGE on this close of {what} (review {sha[..12]}). Fix the Evidence " +
                   $"as it says, then {ReviewStore.AcceptStep("<path>")}. Read: {Path.Combine(ReviewStore.Directory_(), sha + ".txt")}";
        return $"BOARD CLOSE REVIEW (D9 rule 2, Ian #164099): this oq.py -i file closes {what} and no fresh reader has said GO on its exact " +
               "text. Run: kor plan-review review <file> - it checks the Evidence's pointers first (free; nothing is spent when they " +
               "fail), then asks a fresh reader whether the Evidence proves the row's DoneWhen. Run the file after a GO (or an accept).";
    }

    private static string Describe(IEnumerable<BoardClose.Close> closes) =>
        string.Join("; ", closes.GroupBy(c => c.State).Select(g =>
            $"row {string.Join(", ", g.SelectMany(c => c.Rows).Distinct().DefaultIfEmpty(0).Select(r => r == 0 ? "?" : r.ToString(CultureInfo.InvariantCulture)))} to '{g.Key}'"));

    public const string Prompt = """
You are a fresh, independent second reader with no stake in this. A session is about to CLOSE the board row(s) below by
running the SQL at the end (State to done, or to dropped). Your one question: does the Evidence it writes PROVE each row's
DoneWhen - every part of it? For a drop: does it say why the row is no longer wanted, and on whose word?
The guard has ALREADY checked that every pointer in it exists (commits, brain records, review rows, board rows). You may
Read/Grep/Glob (at most 15 reads, ONE repo folder at a time with a glob, never the whole of C:\VIsual Studio Projects) to
see that what a pointer names says what the Evidence claims. Answer in at most 15 lines, bluntly:
(1) per row, each part of its DoneWhen and the Evidence that meets it, or NOT MET;
(2) any claim in the Evidence that nothing backs;
(3) the last line exactly 'VERDICT: GO' when every part is met, or when the Evidence states plainly which part is not met and
on whose word the row closes anyway; else 'VERDICT: CHANGE - <what to add or fix>'. Do not withhold GO for wording.

THE ROWS (as the board holds them now):
{rows}

THE CLOSE:
{text}
""";

    /// <summary>The rows' Id, State, What and DoneWhen as text for the prompt; a read fault is said in the text.</summary>
    public static string Rows(IEnumerable<BoardClose.Close> closes, BoardTimeGuard.BoardReader board)
    {
        var ids = closes.SelectMany(c => c.Rows).Distinct().ToList();
        if (ids.Count == 0) return "(the close pins no row by Id, so no row could be read - judge the Evidence against the WHERE as written)";
        try
        {
            var rows = board($"SELECT Id, State, What, DoneWhen FROM oversight.Commitment WHERE Id IN ({string.Join(",", ids)})");
            if (rows.Count == 0) return $"(no board row {string.Join(", ", ids)} was found)";
            var sb = new StringBuilder();
            foreach (var r in rows)
                sb.Append("row ").Append(r["Id"]).Append(" (").Append(r["State"]).Append(")\n  What: ").Append(r["What"])
                  .Append("\n  DoneWhen: ").Append(r["DoneWhen"] ?? "(none)").Append('\n');
            return sb.ToString();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return $"(the rows could not be read: {e.GetType().Name} - nothing is claimed about their DoneWhen)";
        }
    }

    /// <summary>review() for a close file: 5 when the pointer check refuses (no reviewer started), else the review's own exits
    /// (0 GO, 3 CHANGE, 2 no verdict).</summary>
    public static int Review(string path, string text, List<BoardClose.Close> closes, TextWriter output, Reviewer.RunProcess run,
                             BoardClose.IResolver resolve, BoardTimeGuard.BoardReader board)
    {
        var refusals = closes.Select(c => BoardClose.Judge(c, resolve, output.WriteLine)).Where(r => r is not null).ToList();
        if (refusals.Count > 0)
        {
            foreach (var r in refusals) output.WriteLine(r);
            output.WriteLine("\nrefused before review: the pointer check failed, so no reviewer was started (nothing spent). Fix the Evidence and review again.");
            return 5;
        }
        string outText;
        try
        {
            var prompt = Prompt.Replace("{rows}", Rows(closes, board)).Replace("{text}", text);
            var r = run(Reviewer.ClaudeExe(), Reviewer.ReviewerArgs, prompt, ReviewStore.Directory_(), TimeSpan.FromSeconds(600));
            outText = string.IsNullOrEmpty(r.Out) ? $"(reviewer gave no output; exit {r.Code})" : r.Out;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { outText = $"(reviewer failed: {e.Message})"; }
        var verdict = Reviewer.LastVerdict(outText);
        var reviewFile = ReviewStore.ReviewFile(text);
        File.WriteAllText(reviewFile, outText, new UTF8Encoding(false));
        output.WriteLine(outText);
        output.WriteLine($"\nreview stored: {reviewFile}");
        if (verdict is null) return 2;
        ReviewStore.CompletedReview(path, new JsonObject { ["review_file"] = reviewFile, ["verdict"] = verdict });
        if (verdict == "CHANGE") output.WriteLine($"Next: fix the Evidence, then {ReviewStore.AcceptStep(path)}.");
        return verdict == "GO" ? 0 : 3;
    }
}
