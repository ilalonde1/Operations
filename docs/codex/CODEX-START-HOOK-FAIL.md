# CODEX-START-HOOK-FAIL - a start page that fails says so, never vanishes

Worktree: `C:\VIsual Studio Projects\Operations-start-hook-fail`, branch `start-hook-fail` at Operations develop 267bfdba.
Work ONLY in this worktree. Commit there; do not push, do not install kor, do not change settings or hooks, do not
write any database (SELECT only; the tests' own rolled-back writes are allowed). About 30 minutes.
Ian 30 Nov ("I need all that fixed"); Framework coordinator framework-c0.

## Why
Reproduced by the coordinator on the installed kor 1.0.0+4d912970, 30 Nov 19:3x:
`echo '{}' | kor start --module Framework --part board --ownr Framework --hook` exits 0 and prints NOTHING (0 bytes on
stdout and stderr). The same with `--text` prints `kor: unknown option '--ownr'` and exits 1. Every repo's SessionStart
runs several `kor start ... --hook` lines (Framework 13); a typo or bad option in any of them drops that page from
every session's start with no sign that anything is missing.

## What exists - change it in place, build nothing parallel
- `Kor.Operations.Framework.Cli/Program.cs:93-108`: in hook mode every exception goes to `HookFailure`, which logs it and
  prints a line ONLY for `fresh` (105) and `enroll-check` (107) - row 1209: "a silent hook reads as a pass". `start` was
  never given that line.
- `Program.Start.cs:30-57`: `StartVerb` validates its options and throws ArgumentException (unknown option 33-34, bad
  --part 37-38, --plan/--index/--page rules 39-57). It prints SessionStart JSON through `HookJson` (line 28) and the
  verb's own output type - find it there.
- `Kor.Operations.Framework/Enroll/EnrollCheck.cs` (the LIBRARY - it cannot see the CLI's `internal Options`,
  `Program.cs:133`): `KorCall` (91, `Has(flag)` 99), `SplitArgs` (176), `KorCalls(settingsJson)` (193) already parse every
  wired kor line of a settings.json; `SettingsFindings(settingsJson, module)` (239) turns them into findings (called at
  348). It does not check that a wired `kor start` line's options are valid. Its tests: `EnrollCheckTests.cs` (line 55
  calls `SettingsFindings` directly).
- HookFailure's existing tests: `FreshnessTests.cs:394-402`, `DeadlockRetryTests.cs:91` - must stay green unchanged.

## The change
1. EXTEND `HookFailure` - no second failure path: for `start` in hook mode, print a valid SessionStart hook JSON whose
   additionalContext is one line: `!! kor start --part <part> FAILED - <OneLine(reason)> (logged). This start page is
   MISSING from this session.` Build it with the same JSON type/options the start verb uses; never hand-build JSON.
   Exit 0 stays (a hook must not block a session start).
2. Move StartVerb's option checks (33-57) into ONE method in the LIBRARY, taking plain arguments (the list after the
   verb) plus the hook flag, returning null or a reason. StartVerb calls it first and throws the reason; it must
   reproduce exactly how `Options` treats unknown `--x` words, `--owner`, and whole-number options - add cases that
   compare old and new on the same argument lists. EXTEND `SettingsFindings`: for each `KorCall` with Verb `start`
   (from the existing `KorCalls`/`SplitArgs` - no new tokenizer), call the method with `call.Has("--hook")`; a reason
   becomes a finding starting "SessionStart kor start ..." like the existing findings, naming the bad option, so that
   repo is NOT enrolled. Enroll-check never RUNS a start.
3. Header comments: what each now does and does NOT do.

## Cases first (commit A), then the change (commit B), then the response (commit C)
Commit A alone, red at 267bfdba (say how many are red):
- hook-mode start with `--ownr` -> SessionStart JSON containing "FAILED" and "MISSING", exit 0; with `--part bogus` -> same;
- a valid hook-mode start -> output byte-identical to before for one fixture;
- `fresh` and `enroll-check` hook failures -> unchanged lines;
- in `EnrollCheckTests.cs`, `SettingsFindings` on a settings.json whose start line has `--ownr` -> one finding naming the
  option; `--part all` with `--hook` -> a finding; a good settings.json -> unchanged findings.
No existing test should need changing; if one does, list it in the response with the reason.

## Proof and hand-back
- Run ONLY the Start*, EnrollCheck*, Freshness* and DeadlockRetry* test classes of `Kor.Operations.Framework.Tests` (filter on class
  names; find HookFailure's tests by name). Do NOT run the whole project and do NOT run `kor testdiff`: another job may be
  running on this PC; the coordinator runs the full suite alone afterwards. Do not pipe a dotnet command.
- Built-exe probes, quoted exactly: `echo '{}' | <built kor> start --module Framework --part board --ownr Framework --hook`;
  `<built kor> enroll-check` on the real enrolled repos (expect still ok; if a live start line IS bad, report it by file
  and line and change nothing).
- Time: the median of 20 `enroll-check` runs before and after (built exes); if it adds over 0.1 s, say so plainly.
- Hand back `docs/codex/CODEX-START-HOOK-FAIL-RESPONSE.md`: commits A/B/C; each case red-then-green; test counts; probes;
  timing; and, in its own section, what this covers, what it does not, and one same-class fault it would still miss
  (office rule 11). Start from: a start line that parses but whose database read fails prints the line only at session
  start; a hook entry that never runs kor at all (a mistyped path to kor.exe) is unseen by both.
