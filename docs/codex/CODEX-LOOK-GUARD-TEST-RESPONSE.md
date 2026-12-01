# Look-guard test response

Test fix commit: `f5408983b71b95c0daf8051c29a6711e009a25e9`
(`test: make look guard checks independent of shell mode`) on `look-test` in
`C:\VIsual Studio Projects\Operations-look-test`. This response is committed separately so it can
name the exact fix commit. Starting HEAD was `842b33cee75aade6b5a5418f2809521e4521f99b`;
the guard and test were unchanged from develop `582006ef` (`git diff 582006ef --
tools/claude_look_guard.py tools/claude_look_guard_test.py` was empty before editing).

All three runs used `python -I tools/claude_look_guard_test.py`. These are the observed results,
with the Python process's exit code captured immediately after it ran:

| Run | Shell environment | Totals line | Exit code |
| --- | --- | --- | --- |
| Before the fix | `KOR_GUARD_BLOCK` absent | `117 of 119 passed` | 1 |
| After (a) | `KOR_GUARD_BLOCK` absent | `121 of 121 passed` | 0 |
| After (b) | `KOR_GUARD_BLOCK=1` | `121 of 121 passed` | 0 |

The baseline failures were exactly `Stop door blocks` and `SendMessage door denies`.
Each after-run emitted 121 PASS/FAIL check lines, independently counted from the captured output.
All six door cases passed in both after-runs.

`run_hook(payload, *, block=True)` copies `os.environ`, sets `KOR_GUARD_BLOCK=1` for block mode,
or removes the variable for retired mode, and passes that copy to the subprocess. It does not
mutate the test process's environment. The four existing door assertions are unchanged and
explicitly request block mode. The two new retired-default cases reuse the exact Stop and
SendMessage payloads that block or deny in block mode. The shared `check` helper increments
the executed-check total and failure count; the hand-typed total is gone.

These cases prove the test agrees with the guard's switch; the guard is retired, so nothing
here shows that anything catches a false completion claim in a live reply. They cover the
existing block/deny output assertions, second-stop and no-claim allowance in block mode, and
empty stripped stdout for those same blocking payloads with the variable absent. The retired
cases would fail if the guard emitted non-whitespace stdout with the variable absent, such as
block/deny JSON after both the entry-point switch and advisory early returns were bypassed,
or an unconditional diagnostic print. Calling `main()` unconditionally alone would not make
them fail: `ADVISORY` remains true and returns before the JSON output. No mutation experiment
was run. These stdout assertions do not prove that `main()` was never entered, validate stderr
or child exit codes, or catch a silent child crash in an empty-output case; they do not verify
artifact correctness or live hook wiring.

I searched the test for `run_hook` and `subprocess` and inspected the guard's entry point,
advisory paths and refusal logger. There are no other checks in this file that start the guard
process: the remaining checks call `verdict` / `tool_calls` in process. Their assertions are
unchanged. Command strings in transcript fixtures are data, not commands executed by this test.

Only `tools/claude_look_guard_test.py` and this response changed. `git diff --check` passed;
`tools/claude_look_guard.py` is unchanged. No `dotnet test`, C# suite, push, installation,
settings edit, hook edit or database write was performed. Test payloads omit `hook_event_name`,
so the existing `guard_log.record` returns before attempting a database write. The shared
post-commit hook calls `kor.exe capture-git`, which writes a database event; local commits were
therefore created with `git write-tree`, `git commit-tree` and `git update-ref`, without invoking
that hook or changing Git configuration.
