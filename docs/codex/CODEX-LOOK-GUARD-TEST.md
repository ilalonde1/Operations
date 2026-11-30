# CODEX-LOOK-GUARD-TEST - two look-guard test cases expect blocking while the guard is retired by default

Worktree: `C:\VIsual Studio Projects\Operations-look-test`, branch `look-test` at Operations develop 582006ef.
Work ONLY in this worktree. Commit there; do not push, do not install anything, do not change settings or hooks, do
not write any database. Change the TEST only - `tools/claude_look_guard.py` must not change. About 10 minutes.
Do not run the C# test suite; it is not involved.

## Why (board row 2461; item 9 of Ian's 15 issues - tests)
`python -I tools/claude_look_guard_test.py` prints `117 of 119 passed` and exits 1. The two failures are
"Stop door blocks" (test line 476) and "SendMessage door denies" (line 481). Cause (record #140935, and read in the
code): the look guard went log-only on 17 Nov and was RETIRED on 19 Nov - `tools/claude_look_guard.py` lines 876-879
call `main()` only when `KOR_GUARD_BLOCK` is "1", so by default the hook does nothing and prints nothing. The test's
`run_hook` (lines 404-406) starts the guard with NO environment change, so the four door cases (lines 472-483) run the
retired hook: the two that expect a block or a deny fail, and the two that expect empty output ("Stop door allows the
second stop", "SendMessage door allows a message with no claim") pass for the wrong reason - a retired hook is always
empty, so they cannot fail. With `KOR_GUARD_BLOCK=1` set for the whole run the file prints 119 of 119. The guard is
right; the test is wrong. A red test everyone calls "just the mode" hides the next real failure.

## The change
1. `run_hook` gains a parameter for the guard process's environment (e.g. `block=True`) and builds that subprocess's
   env itself: a copy of `os.environ` with `KOR_GUARD_BLOCK` set to "1", or REMOVED, as asked. It never mutates this
   process's own `os.environ`, so the result does not depend on how the file was started.
2. The four existing door cases run with the block mode ON: "Stop door blocks", "Stop door allows the second stop (no
   loop)", "SendMessage door denies", "SendMessage door allows a message with no claim". Their assertions stay as they
   are. The two "allows" cases can now fail if the block path wrongly blocks.
3. Two new cases pin the RETIRED default: the same Stop payload that blocks in block mode, and the same SendMessage
   payload that is denied in block mode, each run with the variable ABSENT -> empty stdout. Name them so the reader
   sees the mode ("retired by default: Stop prints nothing", "... SendMessage prints nothing").
4. The totals line (test line 486) is a sum with hand-typed counts (`+ 3 + 4 ... + 1`). Replace it with a counter that
   every check increments (one small helper used by the checks, or a counted wrapper around the existing prints) so
   the total is what ran. Do not hand-edit `+ 4` to `+ 6`. Keep the output line's form `N of M passed`.
5. If any other check in the file starts the guard process and depends on the mode, say so in the response; do not
   change what it asserts.

## Proof and hand-back
- ONE commit is fine here: the red is the current `117 of 119 passed`, exit 1, on develop - quote it from your own run.
- After the change run `python -I tools/claude_look_guard_test.py` twice and report the totals line and exit code of
  each: (a) with `KOR_GUARD_BLOCK` unset in your shell, (b) with `KOR_GUARD_BLOCK=1` set in your shell. Both must print
  `121 of 121 passed` and exit 0 - the file must be green however it is started.
- `git diff --stat` holds only `tools/claude_look_guard_test.py` and the response file. (No mutation proof is asked:
  with the variable absent `main()` returns early in its advisory branch - guard line 869 - so calling it
  unconditionally would not make the retired-default cases fail. Say in the response what WOULD make them fail.)
- Hand back `docs/codex/CODEX-LOOK-GUARD-TEST-RESPONSE.md`: the commit, the before line, both after runs, and one
  paragraph on what these cases cover and what they do not (start from: they prove the test agrees
  with the guard's switch; the guard is retired, so nothing here shows that anything catches a false completion claim
  in a live reply).
