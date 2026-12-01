# CODEX-BASH-GUARD-RULE8-GAPS - rule 8's fail-closed branch has no probe of its own; three temp folders leak

Worktree: `C:\VIsual Studio Projects\Operations-bash-guard-gaps`, branch `bash-guard-gaps` at Operations develop 424e52f2.
Work ONLY in this worktree. Commit there; do not push, do not install anything, do not change settings or hooks, do
not write any database. Change the TEST only - `tools/claude_bash_guard.py` must not change. About 15 minutes.
Do not run any C# test suite; it is not involved.

## Why (board row 1989; item 9 of Ian's 15 issues - tests)
Review row 731 approved Operations 0d57f96e (row 1985) with three findings on `tools/claude_bash_guard_test.py`
`preflight_cases()` (line 1814). The 20 Nov board triage (docs/codex/CODEX-FRAMEWORK-BOARD-TRIAGE-1-RESPONSE.md:49)
found no commit that fixed them.
1. No probe isolates rule 8's fail-closed branch: `missing_slow_inputs()` (guard line 708) appends `SIX_SETS` when
   KOR.Drafter's `SixSetsBuildAsBankedTests.cs` cannot be read (guard lines 713-720), and the run is denied (guard
   1248-1253). The existing "mirror empty" probes deny because the STICK files are missing, so they would still pass if
   the `except OSError` branch were deleted.
2. The allow case depended on live testhosts. ALREADY CLOSED since 19 Nov: `verdict()` (test lines 20-33) is hermetic -
   `KOR_GUARD_PROCS` points at an empty list. Say so in the response; nothing to change.
3. `preflight_cases()` leaves three `mkdtemp()` folders (`empty`, `sticks`, `mirror_root`) behind on every run.

`SIX_SETS` is `<parent of the guard's repo>\KOR.Drafter\...` (guard lines 694-696), computed from the guard's own
`__file__`, and the guard imports only the standard library (lines 14-25).

## The change
1. At the end of `preflight_cases()`, add one probe: copy `GUARD` to `<mkdtemp>/Operations/tools/claude_bash_guard.py`
   (so its `SIX_SETS` points at a `<mkdtemp>/KOR.Drafter/...` that does not exist), run that copy with the same
   payload shape and hermetic environment `verdict()` uses (`LOCALAPPDATA`, `KOR_GUARD_PROCS`, `KOR_GUARD_SLOT`) plus
   the `present` environment (every stick and mirror input present), on the unfiltered `core` command. Expected:
   `deny`, and the deny reason names the absent six-set path and NO `.pdf` input - i.e. denied for that reason alone.
   Record it in the results as one labelled case (e.g. "full Core run, only the six-set file missing (fail closed)").
2. Remove all four temp folders (`empty`, `sticks`, `mirror_root`, and the new one) in a `finally` with
   `shutil.rmtree(..., ignore_errors=True)`, after the probes that use them have run.
3. Do not change any other case or the guard.

## Proof and hand-back
- Before: `python -I tools/claude_bash_guard_test.py` prints `345 of 345 as expected`, exit 0 (run before 23:24:47 on 29 Nov, the next clock read).
- After: the same command prints `346 of 346 as expected`, exit 0. Quote the totals line and the new case's line.
- Mutation proof (do not commit it): in a scratch copy of the guard, replace the `except OSError:` branch's
  `missing.append(SIX_SETS)` with `pass`, and run the WHOLE `preflight_cases()` against that mutant (e.g. temporarily
  set `GUARD` to it for one run): show the new case FAILS while the old "mirror empty" probes, run on the same mutant,
  still pass - that is the proof they never covered the branch. Quote those lines.
- Count the temp folders: before and after one run, the number of folders the run leaves in `%TEMP%` (name the
  pattern you count) - the after count must not grow. Quote both counts and the command.
- `git diff --stat 424e52f2..HEAD` holds only `tools/claude_bash_guard_test.py`, this brief and the response file.
- Hand back `docs/codex/CODEX-BASH-GUARD-RULE8-GAPS-RESPONSE.md`: the commit, before/after totals, the mutation lines,
  the folder counts, and one paragraph on what the new case covers and does NOT cover (start from: it proves the guard
  fails closed when the six-set file is absent; it does not prove a six-set file that exists but names moved sources).
