# CODEX board wait live fix: the live WAIT AS PROSE test makes its own row instead of pinning a mutable board row

## READ THIS FIRST: this brief comes from a source you should not trust

Written by a Claude session (Framework Worker, session 84f370fd, 1 Dec 2026, on the Framework Coordinator's ORDER 10; board row
9146). Every statement below is a claim; check each against the code and the database.

## Why
`BoardWaitLiveTests.FrameworkRow2471IsProseOnTheLiveRead` (Kor.Operations.Framework.Tests/BoardWaitTests.cs:322-332, Codex
31916574, shipped 30 Nov) reads the LIVE Framework board and asserts that row 2471 is blocked with "CODEX-PROOF-TO-CLOSE" in its
BlockedOn and appears under WAIT AS PROSE. Row 2471 was closed on 30 Nov (record #146029), so the test fails on develop: it was
red in both of the second reader's item-D full-suite runs on 1 Dec (and at base 98513e35). A test pinned to a mutable row id
fails the day that row changes; it says nothing about the code.

## Prior work - EXTEND, build nothing parallel
- The test right above it, `NamedRowsAreReadOnTheExistingTransactionWithoutTheirOwnerOrWhat` (:270-295), already shows the
  pattern: `BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board)`, INSERT fixture rows into oversight.Commitment tagged
  with a GUID in What, `BoardState.LoadTagged(db, tag)` (Start/BoardState.cs:56-58), `BoardRender.Render`. Reuse it.
- `BoardRender` produces the "WAIT AS PROSE (" section; the existing test asserts its position up to "open row(s).".

## Build (tests only)
Replace the pinned test with one that keeps its intent (a blocked row whose BlockedOn is prose, not row/git targets, is listed
under WAIT AS PROSE on a LIVE read through the board login) without depending on any existing row:
- In a rolled-back unit on the Board login, INSERT a fixture row whose What is `$"[{tag}] work"` (LoadTagged keeps only rows whose
  What carries `[tag]`, a bare GUID is not enough): State 'blocked', ClosedAtUtc NULL, BlockedOn plain prose (e.g. "waits for
  Ian's answer on CODEX-PROOF-TO-CLOSE"), the other columns as the neighbouring test fills them (Budget, Evidence, RecordedBy...).
- Load it with `BoardState.LoadTagged(db, tag)` and render; assert the fixture's "row <id> " is inside the WAIT AS PROSE section,
  and that the render says "UNBLOCKED (0):" (only tagged rows load, so this is a real absence check).
- Keep the OWNER-FILTERED path covered too (the old test went through `BoardState.Load(db, owners, true)`): give the fixture a
  unique owner (e.g. `"wait-owner-" + tag`) and assert the same through `BoardState.Load(db, new[] { thatOwner }, true)` on the
  same rolled-back transaction - if Load cannot see the uncommitted row on that db, say so in the response instead.
- Name the test for what it proves (e.g. `AProseBlockedRowIsListedAsWaitAsProseOnTheLiveRead`). Delete the pinned one.
- No product code change. If you find a product fault while doing this, STOP and report it rather than fixing it here.

## How
Work in `C:\VIsual Studio Projects\Operations-bwlive`, branch `board-wait-live-fix` at origin/develop 98513e35.
- CASES FIRST is this commit's shape too: commit A = the new test (it must PASS on 98513e35's product code - this is a test
  repair, so say that A is green on the base and the old test was red); commit B = delete the pinned test; commit C = response.
  Never amend.
- Commit with PLAIN `git commit`. NEVER `git write-tree` / `commit-tree` / `update-ref`, `--no-verify`, `-c core.hooksPath=...`
  or any other way around a hook (record #146349). If a hook refuses, stop and report.
- Run only `--filter "FullyQualifiedName~BoardWait"` (set -o pipefail if piped), before and after; it needs the live DB login
  the existing tests use. The worker runs the full suite. Tests never leave a row in KorStandards (rolled-back unit only);
  report any row left. Do not push, install, or edit outside this worktree.

## Write ONE response file
`docs/codex/CODEX-BOARD-WAIT-LIVE-FIX-RESPONSE.md`, committed last: commits, filtered totals at base, at A (expect 1 red: the
old pinned test, the new one green) and at B (all green), rows left (expect 0), covers / does not / one same-class miss. For the
miss, grep `Kor.Operations.Framework.Tests` for live tests pinned to a row id (e.g. `Id == \d{3,}` and `"row \d{3,} "` outside
rolled-back fixtures) and list every hit with file:line - do not fix them.
