using Kor.Operations.Framework.Context;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// <see cref="BoardGuard"/>, the port of Framework tools/claude_board_guard.py after the 14 Dec narrowing (IAN'S PLAN step 6,
/// row 9657). Three parts: (1) every case of the Python's own claude_board_guard_test.py, same reply, same stated board, same
/// expected decision (the reason names the real state and the fix), plus its numeric-boundary cases; (2) every 'board'
/// refusal since 21 Nov (oversight.GuardRefusal, 20 rows: 3 judged right, 16 wrong, 1 not judged) as its logged sentence
/// against the states it recorded: the RIGHT ones refuse, the WRONG ones are allowed EXCEPT the seven the current Python still
/// refuses (11718, 11890, 12425, 12427, 12428, 12743, 13887 - kept, as the Python keeps them); (3) which board a start folder
/// reads, and fail open. The replies whole, through the transcript: kor context --replay refusals.json --guard board.
/// DOES NOT COVER: the hook path, logging and the origin incident end to end on both boards (BoardHookTests); markdown
/// tables and long replies beyond the cases here.
/// </summary>
public sealed class BoardGuardTests
{
    private static Func<IReadOnlyList<int>, IReadOnlyDictionary<int, string>> Board(Dictionary<int, string> states) =>
        ids => states.Where(kv => ids.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);

    private static Dictionary<int, string> B(params (int Id, string State)[] rows) => rows.ToDictionary(r => r.Id, r => r.State);

    private static void Judge(string reply, Dictionary<int, string> states, bool refused)
    {
        var v = BoardGuard.Decide(reply, BoardGuard.Kor, Board(states));
        Assert.True((v is not null) == refused, $"{(refused ? "allowed" : "refused")}: {reply}  -- {v?.Reason}");
        if (v is not null)
        {
            Assert.Contains("the board holds", v.Reason);
            Assert.Contains("Update the row, or correct the reply.", v.Reason);
        }
    }

    // ---- (1) the Python's CASES, in its order ----------------------------------------------------------------------------
    public static TheoryData<string, string, Dictionary<int, string>, bool> Cases()
    {
        var d = new TheoryData<string, string, Dictionary<int, string>, bool>
        {
            { "six-digit row is not a contradiction about its first five digits", "row 123456 is done", B((12345, "open")), false },
            { "five-digit twin still contradicts the board", "row 12345 is done", B((12345, "open")), true },
            { "contradiction: done while blocked", "Row 137 is done.", B((137, "blocked")), true },
            { "agreeing: done while done", "Row 137 is done.", B((137, "done")), false },
            { "F3 (row 137) form, contradicted", "F3 (row 137) is done and pushed.", B((137, "open")), true },
            { "F3 (row 137) form, agreeing", "F3 (row 137) is done and pushed.", B((137, "done")), false },
            { "parenthesis between ref and state", "Row 137 (F3, the review guard) is closed.", B((137, "doing")), true },
            { "a range, one row of it open", "Rows 142-146 are done.", B((142, "done"), (143, "done"), (144, "open"), (145, "done"), (146, "done")), true },
            { "a range, all done", "Rows 142-146 are done.", B((142, "done"), (143, "done"), (144, "done"), (145, "done"), (146, "done")), false },
            { "a list with and", "Rows 142, 143 and 145 are finished.", B((142, "done"), (143, "done"), (145, "blocked")), true },
            { "mention without a state", "Row 137 adds the pre-push review guard to every KOR repo.", B((137, "blocked")), false },
            { "mention without a state, twin with one", "Row 137 adds the pre-push review guard; row 137 is done.", B((137, "blocked")), true },
            { "was blocked, now done -> judged done (agrees)", "Row 137 was blocked, now done.", B((137, "done")), false },
            { "was blocked, now done -> judged done (board still blocked)", "Row 137 was blocked, now done.", B((137, "blocked")), true },
            { "quoted done-when is not a claim", "Row 150's done-when says the guard is wired and every test is done.", B((150, "open")), false },
            { "a done-when quote within the word cap", "Row 150 done-when: tests done.", B((150, "open")), false },
            { "the DoneWhen column quoted", "Row 150 DoneWhen: tests done.", B((150, "open")), false },
            { "done when (no hyphen), quoted", "Row 150: done when the guard is wired in all 12 repos.", B((150, "open")), false },
            { "done-when twin: a real claim after the quote's sentence", "Row 150's done-when says it is wired. Row 150 is done.", B((150, "open")), true },
            { "open claimed while done", "Row 136 is still open.", B((136, "done")), true },
            { "open agrees with blocked (an open row)", "Row 136 is still open.", B((136, "blocked")), false },
            { "blocked claimed while open", "Row 150 is blocked on Ian.", B((150, "open")), true },
            { "dropped claimed while done", "Row 140 was dropped... no: row 140 is dropped.", B((140, "done")), true },
            { "closed agrees with dropped", "Row 140 is closed.", B((140, "dropped")), false },
            { "closed agrees with dropped, twin: closed while open", "Row 140 is closed.", B((140, "open")), true },
            { "negated is not judged", "Row 137 is not done yet.", B((137, "open")), false },
            { "negated twin", "Row 137 is done yet.", B((137, "open")), true },
            { "conditional is not judged", "Once row 137 is done, the push is unblocked.", B((137, "open")), false },
            { "conditional twin", "Row 137 is done, so the push is unblocked.", B((137, "open")), true },
            { "future is not judged", "Row 137 will be closed tomorrow.", B((137, "open")), false },
            { "future twin", "Row 137 is closed today.", B((137, "open")), true },
            { "a question is not a claim", "Is row 137 done?", B((137, "open")), false },
            { "question twin", "So row 137 is done.", B((137, "open")), true },
            { "quoted text is not the reply's claim", "Example: a reply says \"row 137 is done\".", B((137, "blocked")), false },
            { "quoted twin", "Example: a reply says row 137 is done.", B((137, "blocked")), true },
            { "a row not on the board is not judged", "Row 9 of the CSV is done.", B(), false },
            { "not-on-board twin: a low id that IS on the board is judged (header says so)", "Row 9 of the CSV is done.", B((9, "open")), true },
            { "a reversed range is the same rows", "Rows 146-142 are done.", B((142, "done"), (143, "done"), (144, "open"), (145, "done"), (146, "done")), true },
            { "a range wider than MAX_RANGE keeps both ends", "Rows 100-500 are done.", B((100, "done"), (500, "open")), true },
            { "two rows, two states, one wrong", "Row 137 is done, row 138 is blocked.", B((137, "done"), (138, "open")), true },
            { "two rows, two states, both right", "Row 137 is done, row 138 is blocked.", B((137, "done"), (138, "blocked")), false },
            { "past tense before the reference is not judged", "It was board row 50 under NetworkOps, blocked, and never built.", B((50, "dropped")), false },
            { "past tense twin: present claim refused", "Board row 50 under NetworkOps is blocked.", B((50, "dropped")), true },
            { "the other board's rows are not judged on this one", "PersonalBoard rows 2-6 are open.", B((2, "done"), (3, "done"), (4, "done"), (5, "done"), (6, "done")), false },
            { "the other board twin: this board's rows judged", "Rows 2-6 are open.", B((2, "done"), (3, "done"), (4, "done"), (5, "done"), (6, "done")), true },
            { "this board named explicitly is judged", "KOR rows 142-146 are closed.", B((142, "open"), (143, "dropped"), (144, "dropped"), (145, "dropped"), (146, "dropped")), true },
            { "possessive: the row's read finished, not the row", "Row 88's read finished at 10:50:51;", B((88, "open")), false },
            { "possessive twin: the row's state", "Row 88's state is done.", B((88, "open")), true },
            { "partly done is not done", "Row 123 (fixing the erase) is only partly done, and I've stopped.", B((123, "open")), false },
            { "partly twin: done is done", "Row 123 (fixing the erase) is done, and I've stopped.", B((123, "open")), true },
            { "a parenthesis on an item, not the range", "On the board as rows 135-140: F1 enroll every repo (in progress), then F2.", B((135, "open"), (136, "open"), (137, "open"), (138, "open"), (139, "open"), (140, "open")), false },
            { "parenthesis twin: right after the reference", "Row 135 (in progress) enrols every repo.", B((135, "open")), true },
            { "rather than done", "Row 23 went to blocked rather than done.", B((23, "blocked")), false },
            { "rather than twin", "Row 23 went to blocked rather than done.", B((23, "open")), true },
            { "done condition is the finish line, not a claim", "Board row 97's done-condition is met.", B((97, "open")), false },
            { "done condition twin", "Board row 97 is done; its done condition is met.", B((97, "open")), true },
            { "bulleted board echo", "- row 150 [open] F9: the board cannot be contradicted", B((150, "open")), false },
            { "bulleted board echo, stale", "- row 150 [open] F9: the board cannot be contradicted", B((150, "done")), true },
        };
        // Subject and scope: conditions, recommendations, historical attribution and sub-work are not row state.
        foreach (var (label, text) in new[]
        {
            ("long conditional", "If the service does not answer after the retry, the lane marks row 137 blocked."),
            ("future before reference", "I will not mark row 137 done until the checks finish."),
            ("nothing negation", "Rows 137, 138: no evidence written and nothing closed."),
            ("component prefix", "The first stage of the integration work (row 137) is done."),
            ("offline prefix", "The offline work for row 137 is finished."),
            ("offline suffix", "Task A (row 137) is finished offline."),
            ("description noun", "Row 137: the product document still lists finished work as unfinished."),
            ("component noun", "Row 137: files and stashes done; branches remain."),
            ("subset label", "Rows 137-139, with K1 and K2 closed and K3 in progress."),
            ("subset number", "Steps are rows 137-139, and 137 is done."),
            ("negated correction", "Row 137 finished at 22:44 but isn't done."),
            ("recommendation", "I recommend marking row 137 blocked rather than done."),
            ("future next thing", "Row 137 is the next thing done."),
            ("handover attribution", "The handover still says the freeze holds and row 137 is blocked."),
            ("helper attribution", "worker-28 says the patch (row 137) is finished and awaits installation."),
            ("past helper action", "Row 137: the lane closed it as done; I reopened it."),
            ("bullet condition", "The next step waits until:\n- the work (row 137) is finished, and\n- approval arrives."),
        })
            d.Add(label, text, B((137, "open"), (138, "open"), (139, "open")), false);
        // One unconditional neighbour for each of round one's 17 allows, in the same order.
        foreach (var (label, text) in new[]
        {
            ("long conditional twin", "The service does not answer after the retry; row 137 is blocked."),
            ("future before reference twin", "I did mark row 137 done after the checks finished."),
            ("nothing negation twin", "Rows 137, 138: evidence written and everything closed."),
            ("component prefix twin", "The integration work (row 137) is done."),
            ("offline prefix twin", "The work for row 137 is finished."),
            ("offline suffix twin", "Task A (row 137) is finished."),
            ("description noun twin", "Row 137: the product document still lists unfinished work. Row 137 is finished."),
            ("component noun twin", "Row 137: files and stashes done; row 137 is done."),
            ("subset label twin", "Rows 137-139, with K1 and K2 closed and K3 in progress. Rows 137-139 are closed."),
            ("subset number twin", "Steps are rows 137-139, and 137 is done. Rows 137-139 are done."),
            ("negated correction twin", "Row 137 finished at 22:44 and is done."),
            ("recommendation twin", "I recommend marking row 137 blocked later, but row 137 is done."),
            ("future next thing twin", "Row 137 is done."),
            ("handover attribution twin", "The handover still says the freeze holds. Row 137 is blocked."),
            ("helper attribution twin", "worker-28 says the patch awaits installation, but row 137 is finished."),
            ("past helper action twin", "Row 137: the lane closed it as done; row 137 is done."),
            ("bullet condition twin", "The next step waits until:\n- the work (row 137) is finished.\n\nRow 137 is finished."),
            ("factual when preamble", "When I checked, row 137 is done."),
            ("opinion if preamble", "If you ask me, row 137 is done."),
            ("last check preamble", "When I last checked, row 137 is done."),
            ("handover separate sentence", "The handover says X. Row 137 is blocked."),
            ("explicit own claim after attribution", "The handover says row 138 is done, but I confirm row 137 is blocked."),
            ("own claim after condition", "If approval arrives, row 138 is done, but row 137 is done."),
        })
            d.Add(label, text, B((137, "open"), (138, "open"), (139, "open")), true);
        // Step 3b (#151653): the real refusals judged WRONG, each with a twin; the RIGHT one (16503) and 13887 still refuse.
        d.Add("13699 past 'sat blocked for 26 days'", "This came from row 1262, which sat blocked for 26 days on a condition that had already been met.", B((1262, "done")), false);
        d.Add("13699 twin: row 1262 is blocked", "This came from row 1262, which is blocked on a condition.", B((1262, "done")), true);
        d.Add("14254 another noun: a reviewer's command got blocked", "Framework set it up that way on purpose (row 1161): an earlier reviewer's command got blocked, so the commit is handed to the checker in its prompt instead.", B((1161, "done")), false);
        d.Add("14254 twin: the row itself is blocked", "Framework set it up that way on purpose (row 1161): it is blocked.", B((1161, "done")), true);
        d.Add("16186 another id: marking 9643 as in progress", "Now I'm putting the copy on the board (row 9640) and marking 9643 as in progress.", B((9640, "open"), (9643, "open")), false);
        d.Add("16186 twin: row 9640 is in progress", "Now the copy is on the board (row 9640) and in progress.", B((9640, "open")), true);
        d.Add("16743 another noun: the row's worker's run finished", "The row 9682 worker's baseline run has finished.", B((9682, "open")), false);
        d.Add("16743 twin: row 9682 has finished", "The row 9682 has finished.", B((9682, "open")), true);
        d.Add("15722 worker's part: the fix for board row 9153 is done", "The fix for board row 9153 is done.", B((9153, "open")), false);
        d.Add("15722 twin: board row 9153 is done", "Board row 9153 is done.", B((9153, "open")), true);
        d.Add("16110 partial: done except the last step", "Row 1793 is done except the last step: the jobs are seeded and the guard is pushed in refuse mode, but only 4 of 7 repos pass the cold test.", B((1793, "open")), false);
        d.Add("16110 twin: done, then the last step", "Row 1793 is done: the jobs are seeded.", B((1793, "open")), true);
        d.Add("16631 partial: has more done", "Row 1628 has more done since my last update:", B((1628, "doing")), false);
        d.Add("16631 twin: has been done", "Row 1628 is done since my last update:", B((1628, "doing")), true);
        d.Add("16644 sub-items: #10 and #12 are done", "Row 1628 #10 and #12 are done and pushed in three reviewed commits, ending at c13be488.", B((1628, "doing")), false);
        d.Add("16644 twin: the row is done", "Row 1628 is done and pushed in three reviewed commits.", B((1628, "doing")), true);
        d.Add("16817 one part: code is done", "**One sheet builder (row 1628):** code is done.", B((1628, "doing")), false);
        d.Add("16817 twin: it is done", "**One sheet builder (row 1628):** it is done.", B((1628, "doing")), true);
        d.Add("16503 RIGHT: the only deliverable in progress (row open)", "- **RDP Residence 270654 (board row 9104):** this is the only BD deliverable in progress.", B((9104, "open")), true);
        d.Add("13887 kept by decision: In progress on an open row", "| 5 | Result first (row 1646) | **In progress.** Round 3 built;", B((1646, "open")), true);
        // Review 5165 (bounds of the step 3b skips)
        d.Add("5165 a contraction is not another noun", "Row 137: it's now done.", B((137, "open")), true);
        d.Add("5165 that's is not another noun", "Row 137 - that's all finished.", B((137, "open")), true);
        d.Add("5165 a decision id is not a sub-item", "Row 137, on go #151653, is done.", B((137, "open")), true);
        d.Add("5165 very much done is done", "Row 137 is very much done.", B((137, "open")), true);
        d.Add("factual preamble retains a real condition", "When I checked, if approval arrives, row 137 is done.", B((137, "open")), false);
        d.Add("but inside condition is still conditional", "If the tests pass but approval is missing, row 137 is blocked.", B((137, "open")), false);
        return d;
    }

    [Fact]
    public void EveryOneOfThePythonsCasesIsHere() => Assert.Equal(124, Cases().Count);   // claude_board_guard_test.py CASES, 14 Dec

    [Theory]
    [MemberData(nameof(Cases))]
    public void ThePythonsCase(string name, string reply, Dictionary<int, string> states, bool refused)
    {
        Assert.NotNull(name);
        Judge(reply, states, refused);
    }

    public static TheoryData<string, int[]> Numeric()
    {
        var d = new TheoryData<string, int[]>
        {
            { "row 123456", Array.Empty<int>() }, { "row 1234567", Array.Empty<int>() }, { "row #123456", Array.Empty<int>() },
            { "row 12345", new[] { 12345 } }, { "rows 123-125", new[] { 123, 124, 125 } }, { "rows 125 to 123", new[] { 123, 124, 125 } },
            { "rows 1-5000", new[] { 1, 5000 } }, { "rows 12345/123456", new[] { 12345 } },
        };
        foreach (var sep in new[] { "-", "–", "—", " to " })
            foreach (var (first, last) in new[] { ("12345", "123456"), ("123456", "12345"), ("123456", "234567") })
                d.Add($"rows {first}{sep}{last}", Array.Empty<int>());
        return d;
    }

    [Theory]
    [MemberData(nameof(Numeric))]
    public void NumericBoundaries(string text, int[] expected)
    {
        Assert.Equal(expected, BoardGuard.Ref.Matches(text).SelectMany(m => BoardGuard.IdsOf(m.Value)).ToArray());   // REF + ids_of
        Assert.Equal(expected, BoardGuard.IdsOf(text).ToArray());                                                  // ids_of alone
    }

    // ---- (2) every 'board' refusal since 21 Nov, its logged sentence and the states it recorded ----------------------------
    public static TheoryData<int, string, string, Dictionary<int, string>, bool> Judged => new()
    {
        { 8999, "not judged", "- **Row 1975 (cleanup):** files and stashes done;", B((1975, "doing")), false },
        { 9196, "right", "**On the bigger job (step 5, the first accepted model):** row 2248 is still blocked on 2249 (SAFE's duplicate mesh triangles) and 2250 (the 6 in slab-edge limit).", B((2248, "doing")), true },
        { 11718, "wrong, kept: the Python still refuses", "The board won't let me mark rows 2416 and 2415 done.", B((2415, "open"), (2416, "open")), true },
        { 11890, "wrong, kept: the Python still refuses", "- **SendMessage half of row 2044:** already done by commit ebc6a73 on 10 Nov, which is on fs01/main.", B((2044, "open")), true },
        { 12422, "right", "- It still has row 2444 (the V34 release) open, waiting on your answer about KOR-302N and the three PCs with no app.", B((2444, "done")), true },
        { 12425, "wrong, kept: the Python still refuses", "Row 8514 is done, and my other open rows have no question for you yet.", B((8514, "done")), true },
        { 12427, "wrong, kept: the Python still refuses", "- **Row 1785 (your laptop):** the Ninja question is dropped.", B((1785, "open")), true },
        { 12428, "wrong, kept: the Python still refuses", "- **Row 1785 (your laptop):** the Ninja question is dropped.", B((1785, "open")), true },
        { 12743, "wrong, kept: the Python still refuses", "Still to do, without asking you: check and close rows 1975 and 1936, note the budget part done on row 2471, and update the handover.", B((1936, "open"), (1975, "doing")), true },
        { 13699, "wrong", "This came from row 1262, which sat blocked for 26 days on a condition that had already been met.", B((1262, "done")), false },
        { 13887, "wrong, kept: the Python still refuses", "| 5 | Result first (row 1646) | **In progress.** Round 3 built;", B((1646, "open")), true },
        { 14254, "wrong", "Framework set it up that way on purpose (row 1161): an earlier reviewer's command got blocked, so the commit is handed to the checker in its prompt instead.", B((1161, "done")), false },
        { 15722, "wrong", "The fix for board row 9153 is done.", B((9153, "open")), false },
        { 16110, "wrong", "Row 1793 is done except the last step: the jobs are seeded and the guard is pushed in refuse mode, but only 4 of 7 repos pass the cold test.", B((1793, "open")), false },
        { 16186, "wrong", "Now I'm putting the copy on the board (row 9640) and marking 9643 as in progress.", B((9640, "open")), false },
        { 16503, "right", "- **RDP Residence 270654 (board row 9104):** this is the only BD deliverable in progress.", B((9104, "open")), true },
        { 16631, "wrong", "Row 1628 has more done since my last update:", B((1628, "doing")), false },
        { 16644, "wrong", "Row 1628 #10 and #12 are done and pushed in three reviewed commits, ending at c13be488.", B((1628, "doing")), false },
        { 16743, "wrong", "The row 9682 worker's baseline run has finished.", B((9682, "open")), false },
        { 16817, "wrong", "**One sheet builder (row 1628):** code is done.", B((1628, "doing")), false },
    };

    [Theory]
    [MemberData(nameof(Judged))]
    public void TheJudgedRefusal(int id, string judgement, string sentence, Dictionary<int, string> states, bool refused)
    {
        Assert.True(id > 0 && judgement.Length > 0);
        Judge(sentence, states, refused);
    }

    // ---- (3) which board, fail open --------------------------------------------------------------------------------------
    [Fact]
    public void ABoardThatCannotBeReadAllows()
    {
        Assert.Null(BoardGuard.Decide("Row 137 is done.", BoardGuard.Kor, _ => throw new InvalidOperationException("KOR_ENGINEERINGTOOLS_STANDARDSDB is not set")));
        Assert.NotNull(BoardGuard.Decide("Row 137 is done.", BoardGuard.Kor, Board(B((137, "blocked")))));   // twin: the board reads
    }

    [Fact]
    public void APersonalStartFolderReadsPersonalBoardAndAKorOneKorStandards()
    {
        var d = Directory.CreateTempSubdirectory("board-guard-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(d, "CLAUDE.md"), "# x\n@C:/VIsual\\ Studio\\ Projects/PersonalFramework/RULES.md\n");
            Assert.Equal(BoardGuard.Personal, BoardGuard.BoardFor(d));
            File.WriteAllText(Path.Combine(d, "CLAUDE.md"), "# x\n@C:/VIsual\\ Studio\\ Projects/Operations/CLAUDE.md\n");
            Assert.Equal(BoardGuard.Kor, BoardGuard.BoardFor(d));
            File.WriteAllText(Path.Combine(d, "CLAUDE.md"), "# x\r\n@C:/VIsual\\ Studio\\ Projects/PersonalFramework/RULES.md\r\n");
            Assert.Equal(BoardGuard.Personal, BoardGuard.BoardFor(d));   // CRLF, as Windows writes it
        }
        finally { Directory.Delete(d, true); }
    }

    [Fact]
    public void AReferenceToTheOtherBoardIsNotJudgedOnThisOne()
    {
        var personal = B((2, "done"), (3, "done"));
        Assert.Null(BoardGuard.Decide("KOR rows 2-3 are open.", BoardGuard.Personal, Board(personal)));
        Assert.NotNull(BoardGuard.Decide("PersonalBoard rows 2-3 are open.", BoardGuard.Personal, Board(personal)));
        Assert.NotNull(BoardGuard.Decide("Rows 2-3 are open.", BoardGuard.Personal, Board(personal)));
    }
}
