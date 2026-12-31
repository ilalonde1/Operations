using Kor.Operations.Framework.Recall;
using Xunit;
using Entry = Kor.Operations.Framework.Recall.BrainRecall.Entry;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// 30 Dec: <c>kor recall</c> by hand takes unchanged records from the index file (<see cref="BrainRecall.Current"/>). Each case saves a file, changes
/// the made-up store and asserts that <see cref="BrainRecall.Merge"/> equals a whole build of the changed store: docs in order, lengths,
/// average, every score to the last bit, every hit. No database.
/// COMPARES: a record written, edited without a date, retired; the newest copy retired; an as-of moment before the newest copy; a board row opened,
/// closed or edited; the refusals to use a file. DOES NOT COMPARE: the SQL - that the hash reads every indexed column, and the live filter.
/// SAME-CLASS FAULT IT WOULD MISS: a column added to the index and not to RowHash (an edit of it alone would stay invisible until the next rebuild).
/// </summary>
public class RecallCurrentTests
{
    private const string Query = "beam schedule thickness wall 31218 holdown\nthe wall schedule";
    private static readonly HashSet<string> Terms = BrainRecall.QueryWords(Query);

    private static Entry Rec(int id, string name, string desc, string body, string lane = "Framework", string kind = "finding") =>
        new(new BrainRecall.Doc($"#{id}", id, false, kind, lane, name, desc, "", new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(-7))),
            $"{name}\n{desc}\n{body}", new BrainRecall.LiveRow(id, $"{lane}|{kind}|{name}|{desc}|{body}", BrainRecall.CopyKey(name, desc)));

    private static (BrainRecall.Doc, string) Row(int id, string what, string owner = "Framework", string state = "open") =>
        (new BrainRecall.Doc($"board row {id}", id, true, state, owner, "", what, "", null), what);

    // newest id first, as the database gives them; 40 is the newest copy of 10
    private static List<Entry> Store() => new()
    {
        Rec(50, "wall-thickness", "The wall thickness is read off the schedule", "wall wall thickness 31218"),
        Rec(40, "beam-copy", "One beam schedule, copied", "beam schedule beam", lane: "Drafter"),
        Rec(30, "holdown", "A holdown sits at each wall end", "holdown wall"),
        Rec(20, "unrelated", "Nothing of the kind", "lunch menu"),
        Rec(10, "beam-copy", "One beam schedule, copied", "beam schedule beam"),
    };

    private static List<(BrainRecall.Doc, string)> Board() => new() { Row(30, "Ian: the wall schedule for 31218"), Row(7, "beam thickness", "Drafter") };

    private static BrainRecall.Index FromFile(List<Entry> store, List<(BrainRecall.Doc, string)> board)
    {
        var path = Path.Combine(Path.GetTempPath(), $"kor-recall-current-{Guid.NewGuid():N}.txt");
        try
        {
            BrainRecall.Save(BrainRecall.Whole(store, board, keepRows: true), path);
            return BrainRecall.Load(path, Terms, rows: true)!;
        }
        finally { File.Delete(path); }
    }

    private static int Same(List<Entry> now, List<(BrainRecall.Doc, string)> boardNow)
    {
        var got = BrainRecall.Merge(FromFile(Store(), Board()), now.Select(e => (e.Row.Id, e.Row.Hash)).ToList(),
                                    ids => now.Where(e => ids.Contains(e.Row.Id)).ToList(), () => boardNow, Terms, out var read);
        var want = BrainRecall.Whole(now, boardNow, keepRows: false);
        Assert.NotNull(got);
        Assert.Equal(want.Docs, got!.Docs);
        Assert.Equal(want.Len, got.Len);
        Assert.Equal(want.AvgLen, got.AvgLen);
        static List<(string, double, string)> Flat(List<BrainRecall.Ranked> r) => r.Select(x => (x.Doc.Ref, x.Score, string.Join(",", x.Hit))).ToList();
        var ranked = Flat(BrainRecall.Rank(Query, want));
        Assert.NotEmpty(ranked);
        Assert.Equal(ranked, Flat(BrainRecall.Rank(Query, got)));
        return read;
    }

    [Fact] public void Nothing_changed_reads_nothing() => Assert.Equal(0, Same(Store(), Board()));

    [Fact]
    public void A_record_written_a_second_ago_is_there()
    {
        var now = Store();
        now.Insert(0, Rec(60, "new", "The beam wall", "beam wall"));
        Assert.Equal(1, Same(now, Board()));
    }

    [Fact]
    public void A_record_retired_or_superseded_is_gone()
    {
        var now = Store();
        now.RemoveAll(e => e.Row.Id == 50);
        Assert.Equal(0, Same(now, Board()));
    }

    [Fact]
    public void An_edit_that_moves_no_date_is_seen()
    {
        var now = Store();
        now[2] = Rec(30, "holdown", "A holdown sits at each wall end", "holdown holdown beam");
        Assert.Equal(1, Same(now, Board()));
    }

    [Fact]
    public void The_newest_copy_retired_brings_the_older_one_back()
    {
        var now = Store();
        now.RemoveAll(e => e.Row.Id == 40);
        Assert.Equal(1, Same(now, Board()));
    }

    [Fact]
    public void A_newer_copy_hides_the_one_in_the_file()
    {
        var now = Store();
        now.Insert(0, Rec(60, "holdown", "A holdown sits at each wall end", "holdown wall", lane: "Drafter"));
        Assert.Equal(1, Same(now, Board()));
    }

    [Fact]
    public void An_as_of_moment_before_the_newest_copy_shows_the_older_one() =>   // the database's filter leaves out ids over 35
        Assert.Equal(1, Same(Store().Where(e => e.Row.Id <= 35).ToList(), Board().Take(1).ToList()));

    [Fact]
    public void A_board_row_closed_opened_or_edited_is_seen()
    {
        Assert.Equal(0, Same(Store(), Board().Skip(1).ToList()));
        Assert.Equal(0, Same(Store(), Board().Append(Row(90, "a wall schedule")).ToList()));
        Assert.Equal(0, Same(Store(), new() { Row(30, "Ian: the beam for 31218", state: "blocked"), Board()[1] }));
        Assert.Equal(0, Same(Store(), new()));
    }

    [Fact]
    public void A_record_that_changed_between_the_two_reads_asks_for_a_whole_build()
    {
        var now = Store();
        now.Insert(0, Rec(60, "new", "The beam wall", "beam wall"));
        var live = now.Select(e => (e.Row.Id, e.Row.Hash)).ToList();
        Assert.Null(BrainRecall.Merge(FromFile(Store(), Board()), live, _ => new(), Board, Terms, out _));
        Assert.Null(BrainRecall.Merge(FromFile(Store(), Board()), live, _ => new() { Rec(60, "new", "The beam wall", "other") }, Board, Terms, out _));
    }

    [Fact]
    public void A_file_of_another_build_or_cut_short_or_of_the_old_format_gives_no_rows_and_still_serves_the_hook()
    {
        var path = Path.Combine(Path.GetTempPath(), $"kor-recall-current-{Guid.NewGuid():N}.txt");
        try
        {
            BrainRecall.Save(BrainRecall.Whole(Store(), Board(), keepRows: true), path);
            var text = File.ReadAllText(path);
            Assert.Equal(5, BrainRecall.Load(path, Terms, rows: true)!.Rows!.Count);
            var terms = BrainRecall.Load(path, null)!.Postings.Count;
            foreach (var other in new[]
                     {
                         text.Replace("ROWS\t" + BrainRecall.Stamp, "ROWS\tanother"),
                         text.Replace("END", ""),
                         text[..text.IndexOf("ROWS\t", StringComparison.Ordinal)].Replace("KOR-RECALL-INDEX 2", "KOR-RECALL-INDEX 1"),
                     })
            {
                Assert.NotEqual(text, other);
                File.WriteAllText(path, other);
                var ix = BrainRecall.Load(path, null, rows: true)!;
                Assert.Null(ix.Rows);
                Assert.Equal((4 + 2, terms), (ix.Docs.Count, ix.Postings.Count));
            }
        }
        finally { File.Delete(path); }
    }
}
