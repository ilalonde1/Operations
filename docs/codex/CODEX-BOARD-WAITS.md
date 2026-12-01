# CODEX-BOARD-WAITS - kor start says when a board wait is met, without a new table

Worktree: `C:\VIsual Studio Projects\Operations-board-waits`, branch `board-waits` at Operations develop 267bfdba.
Work ONLY in this worktree. Commit there; do not push, do not install kor, do not change settings or hooks, do not
write any database (SELECT only; the tests' own rolled-back writes are allowed). About 40 minutes.
Board row 2471 Part A (Ian's 15 issues, item 10: issues 8 + 14). Coordinator framework-c0, 30 Nov.

## Why
Row 1262 sat blocked 26 days on a condition already met (Ian 28 Nov: "OK"). A wait lives only as prose in
`oversight.Commitment.BlockedOn`, which nothing re-checks. Read 30 Nov 21:0x (SELECT on oversight.Commitment, State in
open/blocked/doing): 50 rows have a BlockedOn; 6 of 50 name a row number (99 -> row 1390, 1390 -> 1392, 1599 -> 1600,
1601 -> rows 1600 and 1599, 2204 -> 2087, 2445 -> 8519); 44 are prose only.
The earlier brief (origin board-freshness fe0256a8, CODEX-BOARD-FRESHNESS.md) wanted a new table, oversight.CommitmentWait,
and a migration. THIS ROUND CUTS THAT: no table, no migration, no lane_row change. The waits are read from the
BlockedOn text that exists, on every start.

## What exists - change it in place
- `Kor.Operations.Framework/Start/BoardState.cs`: `LoadTagged` (48) and `Load` (99) SELECT the board rows incl.
  BlockedOn; the renderer prints `blocked on:` at 260; the COMPACT form at 269; `OwedMax = 3000` at 168 is the cap
  pattern for an extra block (its use at ~307). The tag-only wall (a tag-only board shows no owner names) applies.
- `Capture/Git.cs` `Exec` (9-21): exit code and Expired apart, with a timeout; `Git.TestRunner` (30) fakes git in tests,
  so timeout/other-exit cases need no hanging process (a throwaway repo only for met/not met).
- `Enroll/CopiesCheck.cs:251` already runs `merge-base --is-ancestor` and reads its exit: follow it, do not write a second
  version. There is NO owner->repo map (owner names are not repo names; "Virtual Drafter" is KOR.Drafter): accept only
  `git:<repo>:<sha>@<ref>`, resolving <repo> through the existing `Freshness.RepoDirs` (Records/Freshness.cs:15, used at
  Start/StartRender.cs:141). No live BlockedOn names a git target today: skip git entirely when no target asks for it.
- Searched 30 Nov by the coordinator: `rg -il "unblocked|blocked.?on.*met|wait.*met|BlockedOn.*done"` over
  Kor.Operations.Framework *.cs = 0 hits; over Framework tools/ = 1 (a board-guard prose test, unrelated). Nothing exists.

## The change
1. A pure parser: from a BlockedOn text, the checkable targets - `row N` / `rows N and M` / `row #N` (N of 3+ digits) and
   `git:<sha>@<ref>` (7-40 hex, a ref name; also accept `commit <sha> on <ref>` if cheap). Nothing else is a target.
2. Evaluation in the board read, within the board part's existing time budget: a row target is MET when that row's
   State is done or dropped (one extra SELECT for all named ids at once, or join; read-only); a git target is MET when
   `git merge-base --is-ancestor <sha> <ref>` exits 0 in the repo the row's Owner maps to (use the same owner->repo map
   the start part already uses if one exists; if none, accept `git:<repo>:<sha>@<ref>` only and say so). Exit 1 = not
   met; any other exit or a timeout = COULD NOT CHECK. Never write.
3. Two blocks at the TOP of the board part, sharing the `OwedMax` cap and the tag-only wall, each with its count:
   `UNBLOCKED (n): a row this board waits on is done - start it or rewrite its blocked-on` listing `row X waits on row Y
   (Y done <date>)` when EVERY target of its BlockedOn is met; and `WAIT AS PROSE (n): blocked on text nothing can check -
   rewrite it as row N or git:<sha>@<ref>` listing id + 80 chars. A row with some targets met and some not is in neither.
   COULD NOT CHECK goes on the UNBLOCKED line's row as "(git: could not check - <why>)", never silently dropped.
   COMPACT keeps both headers with counts and ids only. The blocks at the TOP need the same budget deduction `Rows`
   makes for the tail at the bottom, or COMPACT drops rows to fit them. A named target row is printed only as id, State
   and date - never its Owner or What (it may be another owner's). A BlockedOn naming its OWN row is not a target. The row
   targets' State comes from ONE `WHERE Id IN (...)` SELECT inside the existing board read, not a second connection.
4. Header comment on the new code: what it checks, what it does NOT (prose meaning; a wait written in the Budget or
   What text, e.g. row 1793's "Next after row 1569"; a row target whose done row did not actually deliver), and one
   same-class fault it would miss.

## Cases first (commit A), then the change (commit B), then the response (commit C)
Commit A alone, red at 267bfdba (say how many are red), pure where possible, in the style of the existing BoardState tests:
- parser: "row 1390 (v6 after ...)" -> [row 1390]; "rows 1600 and 1599" -> [1600, 1599]; "row 2087 (port g4 ...) ... rows
  2099/2110" -> say what you decide and why; "The next FileSync deploy (with row 8519, ...)" -> [8519] - note in the
  response that this is a "with" mention, not a wait, and whether you keep it; "Ian says the password manager is ready" -> [];
- evaluation: all named rows done -> UNBLOCKED; one done one open -> neither block; no target -> WAIT AS PROSE;
- git: met / not met / timeout (a throwaway repo as the existing Start tests build one);
- the cap and COMPACT forms, including the new blocks plus rows just over the budget (no row lost to the top blocks);
  a tag-only board shows no owner names in either block; a BlockedOn naming its own row -> not a target.
- One live read-only case: `kor start --module Framework --part board --owner Framework --text` from the built exe -
  row 2471 appears under WAIT AS PROSE (its BlockedOn names CODEX-PROOF-TO-CLOSE, no row/git target).

## Proof and hand-back
- Run ONLY the Board* and Start* test classes of `Kor.Operations.Framework.Tests` (filter on class names). Do NOT run the
  whole project and do NOT run `kor testdiff`: another job may be running; the coordinator runs the full suite alone.
  Do not pipe a dotnet command.
- Built-exe probe, quoted: the board part for owners Framework, Operations and Virtual Drafter (`--text`), the two new
  blocks only, with counts, and WAIT AS PROSE counted per owner (44 prose rows may read as noise - the coordinator judges).
- Time: median of 20 runs of the Framework board part, before and after (built exes, temp `--cache-dir`). If it adds over
  0.15 s, say so plainly.
- Hand back `docs/codex/CODEX-BOARD-WAITS-RESPONSE.md`: commits A/B/C; cases red-then-green; counts; probe; timing; what
  this covers, what it does not, and one same-class fault it would still miss (office rule 11).
