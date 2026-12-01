using System.Text;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.Start;

namespace Kor.Operations.Framework.Cli;

public static partial class Program
{
    // Covers board add input, field limits, Python-compatible exact-text review, and atomic Board-login insert/read-back.
    // Does not judge whether this is a good row (the reviewer does), or guard rows written through raw SQL.
    // Same-class miss: an incorrect or forged GO in the shared review store still authorizes a bad row.
    private const string BoardAddUsage = "kor board add --owner O --what W --done-when D --budget B [--state open|blocked] [--blocked-on X] [--evidence E] [--recorded-by R] [--file F]";

    private static int BoardVerb(string[] args, TextWriter output, TextWriter error, BrainDb? board)
    {
        args = args.Where(a => a != "--hook").ToArray();
        if (args is ["board", "--help"] or ["board", "add", "--help"])
        {
            output.WriteLine(BoardAddUsage);
            output.WriteLine("Use --file F instead of field flags for UTF-8 Key: value blocks (no BOM). Known keys: Owner, What, DoneWhen, Budget, State, BlockedOn, Evidence, RecordedBy.");
            output.WriteLine("Keys start at column 1, once each. Other Word: lines continue the value; value lines cannot start with known keys, even indented.");
            output.WriteLine("State defaults to open; RecordedBy defaults to <module-or-folder> session <first 8 of CLAUDE_CODE_SESSION_ID> (unknown if absent).");
            output.WriteLine("Requires the last stored verdict for the exact text to be GO. Exit 0 added/help; 1 database/I/O error; 2 invalid input; 3 review needed.");
            return 0;
        }
        BoardAddRequest request;
        try
        {
            if (args.Length < 2 || args[1] != "add") throw new ArgumentException("expected board add; " + BoardAddUsage);
            request = BoardAddRequest.Parse(args[2..]);
        }
        catch (ArgumentException e)
        {
            error.WriteLine("kor board add: " + e.Message);
            return 2;
        }
        var verdict = BoardReview.StoredVerdict(request.CanonicalText);
        if (verdict != "GO")
        {
            var sha = BoardReview.TextSha(request.CanonicalText);
            var file = Path.Combine(BoardReview.TemporaryDirectory(), "kor-board-add-" + sha[..12] + ".txt");
            File.WriteAllText(file, request.CanonicalText, new UTF8Encoding(false));
            output.WriteLine($"kor board add: {(verdict == "CHANGE" ? "CHANGE" : "no GO review")}; review file: {BoardReview.ReviewPath(request.CanonicalText)}");
            output.WriteLine($"python -I \"C:/VIsual Studio Projects/Framework/tools/plan_review_guard.py\" review \"{file}\"");
            output.WriteLine($"kor board add --file \"{file}\"");
            return 3;
        }
        AddedBoardRow added;
        if (board is not null) added = BoardAddStore.Add(board, request);
        else
        {
            using var own = BrainDb.Open(KorStandardsConnection.Login.Board);
            added = BoardAddStore.Add(own, request);
            own.Commit();
        }
        output.WriteLine($"board row {added.Id} added (Owner: {added.Owner}) [{added.State}] {PyText.Head(PyText.Squash(added.What), 120)}");
        return 0;
    }
}
