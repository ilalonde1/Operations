# CODEX-CONTEXT-REWARN - the context warning repeats until the session has saved its state

Worktree: `C:\VIsual Studio Projects\Operations-context-rewarn`, branch `context-rewarn` at Operations develop 7713e44b.
Work ONLY in this worktree. Commit there; do not push, do not install kor, do not change settings or hooks, do not
write any database. Expected size: one new field on the transcript reading, one condition, one short text, tests in
one file. About 20-30 minutes.

## Why (board row 1808; item 4 of Ian's 15 issues - memory and context)
At each warning line (300k, then every 100k) the context guard tells the session to run `kor state` and carry on. It
says so ONCE per line and never checks it was done: a session that ignores the warning loses everything since its
last save when it crashes or restarts. Row 1808: "Refusing nothing, make the warning repeat on each tool call until a
kor state newer than the crossed line is read off the transcript."

## What exists - change it in place, build nothing parallel
- `Kor.Operations.Framework/Context/ContextGuard.cs`: `ShouldWarn(tokens, ceiling, lastWarned)` (line 183) is true
  only on a first warning, a fallen reading, or a NEW line crossed. `Decide` (line 237) calls it at `ContextLevel.Warn`.
  `WarnMarker` (line 144) is the text the hook finds its own last warning by. `WarnText` (line 192).
- `Kor.Operations.Framework/Context/ContextTranscript.cs`: `Read` walks the transcript newest to oldest. At WARN it
  stops at the newest marker line (an `attachment` line holding `WarnMarker`, lines 98-105). At STOP it already knows a
  successful `kor state`: a Bash or PowerShell tool_use matching the `KorState` regex (line 192) whose tool_result is
  not an error and contains `brain.LaneState` (line 178). `ContextReading` carries `LastWarned` and `HandoverWritten`.
- `Kor.Operations.Framework.Cli/Program.Context.cs`: line 144 (the UserPromptSubmit / hook path) and lines 303-308
  (the replay, which keeps `LastWarned` in memory) both call `ShouldWarn`.
- Tests: `Kor.Operations.Framework.Tests/ContextTests.cs` (21 tests).

## The change
1. `ContextTranscript.Read`, at WARN: while walking back to the newest warning marker, note whether a successful
   `kor state` (the SAME test as line 178 - reuse it, do not write a second detector) lies AFTER that marker. Carry it
   on `ContextReading` as a new field, e.g. `StateSavedSinceWarn` (default false; true also when there is no marker).
   The walk still ends at the marker or at a compaction, as today - do not widen what is read.
2. `ShouldWarn` gains that fact: it is ALSO true when a last warning exists and no `kor state` has succeeded since it.
   Every existing caller passes it (Decide, Program.Context.cs:144, the replay at :303-308, which tracks it in memory
   the same way it tracks `LastWarned`).
3. A REPEAT says less than the first warning: one line that still STARTS with `WarnMarker` and the token count (so the
   reader finds it as the newest marker), then "state not saved since the warning at <N>: run `kor state --module <M>
   --file <file>` now." No handover paragraph. The first warning at each new line keeps today's full text.
4. The repeat is NOT said on the tool call that IS the save: when the call being judged is itself a Bash/PowerShell
   `kor state` (the `KorState` regex on its text), say nothing.
5. NOTHING is refused below STOP - `ContextDecision.Refuse` stays false at WARN in every path. STOP behaviour, the
   Stop-event block, the handover rules and subagent handling are unchanged.
6. Order of events that must hold: warn at 300k -> any tool call -> short repeat -> ... -> `kor state` succeeds ->
   silent on every later call until the 400k line -> full warning -> repeats again until the next `kor state`. A
   `kor state` that FAILED (error result, or no `brain.LaneState` in its output) does not silence it. A `kor state`
   saved BEFORE the newest warning does not silence it. A reply or tool result that merely QUOTES the marker or the
   words "kor state" changes nothing (the marker test and the tool_use test already guard this - keep them).

7. Corrections to the line references above (review 4113): the successful-`kor state` test is ContextTranscript.cs
   line 177 (178 is the SendMessage check). Only Program.Context.cs:144 calls `ShouldWarn` directly; the replay calls
   `ContextGuard.Decide` at :304. Today's reader at WARN skips tool results and never looks at tool uses (`wantResult`
   at :111 and the tool-use scan at :172 apply only before the reading is found or at STOP; :102-106 and :180 end or
   skip the walk) - those gates must open at WARN for the lines newer than the marker, and only those.
8. `ShouldWarn`'s new parameter has NO default: every caller, the existing direct call in ContextTests.cs:146
   included, passes it explicitly (that one test edit is allowed). A caller must not be able to leave the fact out.
9. Update ContextGuard.cs's header where it becomes wrong: lines 76-77 ("said once per line crossed") and 100-101
   ("does not check that its state was saved"), with what it now checks, what it does not, and the same-class miss.

## Cases first (commit A), then the change (commit B), then the response (commit C)
Commit A alone, red at 7713e44b (say how many are red), in ContextTests' existing style (its transcript-line
builders): the six sequences of point 6; the repeat's text starts with `WarnMarker` and is the short form; the first
warning at a new line is the full form; point 4 (the save call itself is silent); a failed `kor state` and a quoted
one do not silence; a compaction between the warning and now resets as today; a subagent reading behaves as today;
`Refuse` is false in every WARN case; the replay path gives the same answers as the live path on one sequence.
No existing test may change except one that asserts "WARN already said" for a session that has NOT saved - list each
one you change in the response, with the reason.

## Proof and hand-back
- `ContextTests`, then the full `Kor.Operations.Framework.Tests` ONCE with a trx, then `kor testdiff` against a base
  run you make at 7713e44b. The database must be REACHABLE for both runs (the last job ran offline and its suite
  numbers proved nothing): a live base is 47 failed results, 44 failing names. Use `set -o pipefail` or do not pipe a
  dotnet command.
- Timing: the hook runs on every tool call. Give the median of 20 runs of `kor context --hook` on one WARN-level
  transcript before and after (Release); it must not grow by more than a few ms.
- Hand back `docs/codex/CODEX-CONTEXT-REWARN-RESPONSE.md`: commits A/B/C; each case red-then-green; suite and testdiff
  lines; the timing; every existing test you changed; and, in its own section, what this covers, what it does not, and
  one same-class fault it would still miss (office rule 11). Start from: a session can run `kor state` with an empty
  or stale file and silence the warning - the guard checks that a save happened, never what was saved.
