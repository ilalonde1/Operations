# CODEX-BOARD-FRESHNESS - a board row re-tests its own wait; and the budget guard warns on SQL it cannot read

Written 28 Nov 2026 by the Framework coordinator (session 5151ee2a) on Ian's go ("OK", 28 Nov, after the row 1262 case) and his
"3 yes" (#140666: the budget guard warns instead of refusing uninspectable SQL). Worktree: `C:\VIsual Studio Projects\Operations-board-freshness`,
branch `board-freshness`, at Operations develop 3b020e9f. Two parts, one brief; do Part A first, then Part B.

## Why (read this, it is the case)
Board row 1262 sat `blocked` 26 days on the text "the 3 Nov 21:00 Kor-FS01 Veeam backup finishing". Any nightly backup since
met it (Veeam on KOR-BK01 shows Success every night); nobody re-tested it, and on 27 Nov a session read the stale text and asked
Ian instead of checking. On 28 Nov all 34 open Framework rows were re-checked live: 0 could close on their text, 6 had waited on a
condition already met (one since 19 Nov), 11 overstated the work owed, and 24 of 34 had not been touched for 14+ days. The board
keeps every condition as prose (`BlockedOn`, or "after row N" inside What/Budget), so nothing ever re-tests it. Brain records already
have this (`Kor.Operations.Framework/Records/Freshness.cs`: a record goes STALE when its cited git source changes, and session start
lists it). The board has nothing like it: `Kor.Operations.Framework/Start/BoardState.cs` only loads and prints rows.

EXTEND, DO NOT BUILD PARALLEL (Ian 21 Nov). The re-test lives in `BoardState.cs` (load) and `BoardRender` in the same file (print);
the storage is one additive migration on `oversight.Commitment`'s side. No new verb unless the existing `kor start --part board`
cannot carry it; no new Python.

## Part A - every wait is a check, and session start runs it

A1. STORAGE (migration, written NOT applied - Ian applies as sa). Migrations live in KOR.Drafter `db/`; find the next free number
across `git ls-remote`/the fs01 branches, not only the checked-out one (189 and 191 exist on other branches); read `db/163` and
`db/167` for the house form and the probe style. Add `oversight.CommitmentWait` (Id, CommitmentId FK, Kind, Target, AddedBy,
AddedAtUtc, and the last evaluation: MetAtUtc / CheckedAtUtc / Outcome text). Kinds, each with a CHECK on its Target shape:
- `row`  - Target = another Commitment Id. Met when that row's State is done or dropped (MetAt = its ClosedAtUtc).
- `git`  - Target = `<repo leaf>:<sha>@<remote ref>` e.g. `Operations:e90eb62a@origin/develop`. Met when the sha is an ancestor of
           that ref (`git merge-base --is-ancestor`, read through `Capture/Git.cs` `Git.Exec`). ONLY exit 0 = met and exit 1 =
           unmet; everything else - a timeout, a missing repo, ref or sha, a failed start, any other exit - is "could not check",
           never "not met" (board row 1521's class).
- `ian`  - Target = one exact question for Ian. Never met by a machine; listed in an "ASKED OF IAN" block at session start with
           the row and the days it has waited.
No free-text or command kind: a wait that is none of these three is written as `ian` or as a `row` that owns the check.

A2. EVALUATE AT SESSION START (the board part, inside its existing time budget; a wait that cannot be evaluated in time is shown
"not checked this start", never as met or unmet). Write MetAtUtc/CheckedAtUtc/Outcome back ONLY from `kor start`'s write phase,
as Freshness does (`write: false` read phase, `Write` after) - read its header first.

A3. SHOW IT, at the TOP of the board part, before the rows:
- `UNBLOCKED (n)`: each row that has AT LEAST ONE wait and every wait met, with the date the last one was met ("row 1793: row
  1569 done 19 Nov"). A row with no waits is never UNBLOCKED. A row with met waits but BlockedOn prose still set shows in
  UNBLOCKED with "BlockedOn text still set - clear or convert it", and also in WAIT AS PROSE.
- `UNTESTED (n)`: each open/blocked/doing row with no UpdatedAtUtc (else RecordedAtUtc) in the last 7 days, oldest first, with its
  idle days. The line tells the session to re-test the row against the live system, not its text.
- `WAIT AS PROSE (n)`: a row whose BlockedOn is set, or whose What/Budget holds a wait phrase - "after row N", "next after row
  N", "blocked on", "starts after", "waits for" (NOT a bare "once" or "after": too common in ordinary text; add a GREEN case
  "run the suite once") - and that has NO CommitmentWait row. One line each.
- `ASKED OF IAN (n)`: every open `ian` wait, oldest first.
Each block keeps its room inside the 9,900-char budget the way the owed block does (BoardRender.Rows' tail), with a cap like
OwedMax (3000 chars for the four together): past the cap a block lists its first rows, then "... +k more" naming the full-board
command - it never hides its count. COMPACT mode still lists these blocks' counts and row ids. Size the cap on the biggest real
board (Operations, 91 open rows on 28 Nov), not Framework's.
TAG-ONLY BOARD (BoardState.LoadTagged, the confidentiality wall): the blocks list only the tagged rows shown, and a wait's detail
(a `row` wait's target, an `ian` question) never names or describes a row of another owner that the tagged board does not show.

A4. WRITING A WAIT: extend Framework `tools/lane_row.py report` with `--wait row:N|git:R:SHA@REF|ian:"question"` (repeatable)
and `--clear-wait <id>`. WORKTREES: Framework changes go in a Framework worktree from fs01 main, the migration in a KOR.Drafter
worktree from fs01 standard-details-rendered-image-store (never the shared KOR.Drafter checkout); name both in the response.

A5. CASES (red first, committed alone as `board freshness A: cases (codex)`; then the change). Build them from these real rows,
read live (oq.py SELECT only):
- row 1793: Budget "Next after row 1569"; 1569 closed 19 Nov 17:33 UTC -> `row:1569` met -> UNBLOCKED since 19 Nov.
- row 2072: "After row 2070 is staffed" -> this is NOT a state; it is `ian` or a different row - show it under WAIT AS PROSE until
  rewritten (a case that a prose-only wait is listed, never guessed met).
- row 1933: real blocker is Ian's go on a written brief -> `ian:"go on CODEX-RUN-OWNER.md?"` -> listed under ASKED OF IAN.
- row 2206: BlockedOn "Virtual Drafter row 2242" -> `row:2242` (open) -> stays blocked, not UNBLOCKED.
- row 2418 (open, recorded 27 Nov) -> not in UNTESTED (1 day); row 1216 (idle 25 days on 28 Nov) -> in UNTESTED.
- a git wait whose sha is on the ref -> met; a sha not on it -> unmet; a git timeout (inject through Git.Exec) -> "could not
  check", never unmet and never met.
- the four blocks keep their room when 34 rows push the board into COMPACT.
The coordinator HOLDS BACK further real rows (not named here) and checks them on the built kor.

## Part B - the budget guard warns on SQL it cannot read (Ian 28 Nov "3 yes", #140666)

`Kor.Operations.Framework/Enforce/SqlWriteCutGuard.Budget.cs` refuses on four cannot-inspect paths: :52 ("SQL input is
missing"), :58 ("SQL input file cannot be inspected"), :64 ("SQL input is not literal") and :72 ("SQL inspection failed"). All
four become WARN. The scan must NOT return early on a warning: it goes on through the rest of the command's inputs, so a later
READABLE Budget write in the same command is still refused (a case for exactly that: one unreadable input, then a literal Budget
UPDATE -> refused). Real use since 23 Nov: 5 of 5 real refusals wrong, 0 real catches (GuardRefusal 11705 a brain.Memory lane
move from a .sql file; 11723 and 11724 read-only Deltek INFORMATION_SCHEMA reads) - read those three rows and their transcripts'
commands as your cases. Change: an input it cannot inspect is ALLOWED with a warning (additionalContext) that says it could not
check for a Budget write, names the input, and says how to make it inspectable (a literal path to a readable .sql). Nothing else
changes: a Budget write it CAN read (e.g. a literal `UPDATE oversight.Commitment SET Budget = N'x' WHERE Id = 2318`) is still
refused without Ian's IAN-APPROVED-BUDGET line; a new-row INSERT budget is still allowed. A warning writes NO GuardRefusal row.
Cases first (red on 3b020e9f), committed alone, then the change; the existing Budget tests stay green.

## Proof, limits, hand-back
- Proofs one at a time (record #138092): the new/changed tests, then the full `Kor.Operations.Framework.Tests` ONCE, then
  `kor testdiff` against the base run you make at 3b020e9f (failing by name before and after - expect the 6 of 1,713 known red).
- Must not: push, install kor, apply the migration, write any database (SELECT only, or one rolled-back rehearsal of the
  migration if the house rule allows it - say when and how long), change settings or hooks, edit outside the worktree(s).
- This is a check-building row: when proof-to-close (CODEX-PROOF-TO-CLOSE.md, in flight) ships, the coordinator closes it only
  through that rule. Write the bad/good pairs so `kor prove` can replay them: the installed board part on the held-back rows.
- Hand back `docs/codex/CODEX-BOARD-FRESHNESS-RESPONSE.md` in this worktree: commits, the migration file and number, each case
  red-then-green, the suite and testdiff lines, what you did NOT cover and one same-class fault this would still miss.
