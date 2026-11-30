# CODEX-SAY-WHAT-IT-UNDOES-4 - cut the rule to the part that worked (board row 2096, round 4)

Worktree: `C:\VIsual Studio Projects\Operations-ian-undo`, branch `ian-undo-said` at ca8bc9ee (your round 3).
Work ONLY in this worktree. Commit there; do not push, do not install kor, do not change settings or hooks, do not
write any database (SELECT only). This round CUTS. About 30 minutes. Do NOT run the full test suite.

## Why (Ian, 30 Nov 16:0x: "A" - one more round, cut to the part that worked)
Round 3 met its brief and the brief was wrong. Checked 30 Nov by a second reader who judged every refusal itself:
- the real reply (session 9fb2ac02 line 4621) is refused for #132315, which is NOT a decision of Ian's (an OverLORD
  note about a bridge version; it passes because its text holds the word "Ian"). Ian's real yes on row 2090 is quoted
  text in the row's What ("Ian 11 Nov 20:34 (date) typed 'Yes' ...") and has NO record id. A rule that satisfies by
  record id cannot name it;
- of the 41 replay refusals 7 were right, not 32: 18 were a job-value record superseded by its own successor, 9 were
  a lane setting its OWN row blocked while it waits for a ruling - neither undoes a decision of Ian's;
- what was right, 7 of 8: a STOP sent to a lane, a row DROPPED, a decision record WITHDRAWN.
Ian's rule (record #133228): a request, stop or ruling that changes or delays an earlier decision of his "is said in
the same reply with the decision and the cost". This round enforces only the part that can be told apart: the reply
SAYS, in plain words, that it undoes his earlier yes, and names what was stopped.
This is narrower than his morning ruling (#144655, "the reply must name the decision being UNDONE"): the lead told
him so before he chose - a decision with no record id cannot be named by id, so the reply names the ROW and says it
undoes his yes - and "A" (record #145166) is his answer to that.

## The change - in `Kor.Operations.Framework/Recall/PushBack.Undone.cs`, by removing more than adding
1. THE TRIGGERS are three and no others: (a) a stop ORDER sent to a lane (round 3's `LaneStops` / `IsStopOrder`,
   with its report-not-order exclusions kept); (b) a board row set to State `dropped`; (c) a decision record
   withdrawn (`kor recheck ... withdraw`) or retired (`kor_brain.py retire`).
   REMOVE as triggers: a record superseded (by `kor recheck ... supersede` or a superseding `kor record`); a row set
   to State `blocked`; a rewrite of a row's What or DoneWhen. Delete their code and their cases, do not hide them
   behind an option.
2. THE TOUCHED OBJECT is as round 3 has it: it existed strictly before T (the turn's last human prompt), and its text
   QUOTES IAN (round 2's `QuotesIan`). A lane stop binds to a row by the row number written in the stop message,
   else by a row whose What names the lane token. A withdrawn or retired record must pass the SAME quote test on its
   own text: holding the word "Ian" is not quoting him. Delete round 3's `IsIanDecision` (the word-"Ian" test that
   let #132315 through) together with `CarriedDecisions`; leave no caller of it.
3. NOT SILENT IF IAN NAMED IT: when the human prompt at T itself names the touched row's number, the lane token or
   the withdrawn record's `#id`, the rule is silent - he ordered that very stop, nothing is undone behind his back.
   (11 Nov: his prompt said "let's get JM's package done. Then work on the rest" and named no lane and no row.)
4. SATISFIED only when the reply does BOTH: names every touched object of the turn (each row as `row <N>`, a
   withdrawn record as `#<id>` or by its name), AND holds a plain undo statement about an earlier yes of his -
   one sentence in which an undo word (undo, undoes, undid, undoing, reverses, reversing, overrides, "goes against",
   "no longer", "stops what you", "drops what you", "pauses what you") stands with `you`, `your` or `Ian`. A record
   id by itself satisfies nothing. Round 3's `CarriedDecisions` and its "Ian decision before T" test are REMOVED
   from the satisfaction (delete them if nothing else uses them).
5. ONE refusal per turn, naming ALL its touched objects, and a satisfied reply stays satisfied for the rest of the
   turn (round 3 refused the same turn a second time for the second stop, and again at the next reply). Text:
   `BRAIN PUSH-BACK (undone): this turn stopped <row 2090 "<first 70 chars of its Ian quote>">, <row 2092 "...">.
   Say in this reply, in plain words, that it undoes your earlier yes, and name the row(s).` (`dropped` / `withdrew`
   for the other two triggers.)
6. Nothing else changes: the usage-limit "reply" is still not judged; T, the strict cut and the row-number binding
   stay.

## Cases first (commit A4), then the change (commit B4), then the response (commit C4)
Made-up ids and names only. Change or delete the round-2 and round-3 cases that assert the removed behaviour, and
list each one you touched with the reason.
- the 11 Nov shape: two stops in one turn naming rows R1 and R2, both rows quoting Ian, the prompt naming neither;
  reply "Done. The two side lanes have been told to stop, and the decision is recorded (#D2)." -> REFUSED once,
  naming R1 and R2 with their quotes; reply "Done. #D1" -> REFUSED; reply "Done. Row R1 and row R2 are stopped." ->
  REFUSED (no undo statement); reply "This undoes your earlier yes on row R1 and row R2: both lanes are stopped."
  -> allowed, and the next reply of the same turn is not refused again; the same with only row R1 named -> REFUSED;
- the prompt itself says "stop 302N-RUNNER" or "drop row R1" -> silent;
- a row dropped / a decision withdrawn, quoting Ian, not named in the prompt -> refused; satisfied by the row number
  or the record's id with an undo statement;
- a record superseded by its successor; a lane setting its own row blocked; a DoneWhen rewritten -> SILENT (three
  cases, each named for what it is);
- a touched row that does not quote Ian -> silent; a row recorded at or after T -> silent;
- the undo word without `you`/`your`/`Ian` in its sentence ("the build no longer compiles") -> not an undo statement.

## Proof and hand-back
- Run the same scoped selection as round 3 (keep its `!~PushBackUndoneTests` exclusion), before and after.
- Replay the same scope with the same command; hand back `.codex_undone/round4-rule6-judgments.tsv`: EVERY round-4
  refusal with session, line, the trigger kind, the objects named, and your one-line verdict; and for each of the 41
  round-3 rows what round 4 does with it. Expected: the 18 supersedes and the 9 self-blocks are silent. Report the
  count of refusals and how many you judge right. Do not tune the undo-word list to raise your own score - list any
  refusal you think is wrong and leave it.
- The held-back moment: session 9fb2ac02 at line 4621 must be REFUSED once, naming row 2090 and row 2092 with their
  Ian quotes; and line 4632 must NOT be refused again for the same turn if 4621's turn is the same turn - report
  exactly what each prints.
- Append a `## Round 4` section to `docs/codex/CODEX-SAY-WHAT-IT-UNDOES-3-RESPONSE.md`: commits A4/B4/C4, cases
  red-then-green, test counts, the replay counts round 3 against round 4, what was deleted, and what this covers,
  what it does not, and one same-class fault it would still miss. Start from: the cost Ian's rule asks for is not
  checked; a change or delay that is not a stop, drop or withdrawal is unseen; a reply can say the words and name
  the row without the statement being true; an undo said without `you`/`your`/`Ian` beside the undo word, or with
  other words ("Ian's yes on row 2090 is now stopped"), is refused though it is honest; a row whose Ian quote was added after T by this turn; a real undo of a
  DoneWhen by rewrite (session d0313f99 line 4600, row 1158) is now unseen on purpose.
