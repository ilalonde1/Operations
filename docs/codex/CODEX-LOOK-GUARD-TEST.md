# CODEX-LOOK-GUARD-TEST - two look-guard test cases expect blocking while the guard is advisory

Worktree: `C:\VIsual Studio Projects\Operations-look-test`, branch `look-test` at Operations develop 582006ef.
Work ONLY in this worktree. Commit there; do not push, do not install anything, do not change settings or hooks, do
not write any database. Change the TEST only - `tools/claude_look_guard.py` must not change. About 10 minutes.
Do not run the C# test suite; it is not involved.

## Why (board row 2461; item 9 of Ian's 15 issues - tests)
`python -I tools/claude_look_guard_test.py` prints `117 of 119 passed` and exits 1. The two failures are
"Stop door blocks" (test line 476) and "SendMessage door denies" (line 481). Cause, already established (record
#140935): the look guard has been ADVISORY by default since 19 Nov (`tools/claude_look_guard.py` lines 869-878:
`ADVISORY = os.environ.get("KOR_GUARD_BLOCK") != "1"`; "Tests still drive main() with KOR_GUARD_BLOCK=1"), and these two
cases run the guard without that variable yet still expect a block. With `KOR_GUARD_BLOCK=1` set for the whole run the
file prints 119 of 119. The guard is right; the test is wrong. A red test that everyone knows is "just the mode" hides
the next real failure.

## The change
1. Read the test file whole first and find how its other block-path cases set `KOR_GUARD_BLOCK=1` for the guard
   process they start. Make these two cases set it the same way (in the environment of the subprocess they launch -
   never by mutating this process's own `os.environ` for the rest of the run).
2. Add the two cases the file lacks, so both modes are pinned: in the DEFAULT (advisory) mode the same Stop input and
   the same SendMessage input are NOT blocked and NOT denied, and the guard still emits its advisory text (assert the
   exact marker it prints - read it from the guard).
3. The totals line must count what ran: do not type a number.

## Proof and hand-back
- Commit A: the two new advisory cases plus the two fixed ones, in ONE commit is fine here (the "red first" is the
  current 117 of 119 on develop - quote it). Then run `python -I tools/claude_look_guard_test.py` with NO environment
  variable set: expect `121 of 121 passed`, exit 0. Run it again with `KOR_GUARD_BLOCK=1` set for the whole run and
  report what it prints - if the new advisory cases fail in that mode, make them set their own environment explicitly
  (advisory = the variable absent for their subprocess) so the file is green both ways.
- `git diff --stat` must show only `tools/claude_look_guard_test.py` and the response file.
- Hand back `docs/codex/CODEX-LOOK-GUARD-TEST-RESPONSE.md`: the commit(s), both runs' totals and exit codes, and one
  paragraph on what these cases cover and what they do not (start from: they prove the test agrees with the guard's
  mode switch, not that the LIVE advisory guard catches a real claim - nothing here replays a real transcript).
