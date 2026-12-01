# CODEX-RESULT-FIRST-3 - round 3: tie the read to the run, then accept the real result formats

Same worktree, branch and limits as CODEX-RESULT-FIRST.md and -2.md (`C:\VIsual Studio Projects\Operations-result-first`,
branch `result-first`, now at bf61565f = your round 2 + develop 4d912970 merged in): commit here normally, no push, no
install, no settings change, no database write of your own, **do not run the full test suite**. About 60 minutes plus
ONE 30-day replay (~10 min). Board row 1646. Code: `Kor.Operations.Framework/Recall/PushBack.cs` (RULE 5, about lines
314-428 at bf61565f) and `Kor.Operations.Framework.Tests/PushBackResultTests.cs`. Nothing else in production code.

## Why round 2 regressed (4 wrong -> 34 wrong of 65)
Round 2 fixed the seeded miss by making console/log reads count only when their content holds a result line from a
short whitelist (`ResultLine` / `ResultSummaryPattern`). Real consoles print many other result shapes, so 27 of the 34
wrong refusals are reads that DID return a finished result in a format not on the list. Growing the whitelist alone
would let the seeded miss back in: its turn's output (L960 of the e4f103cf transcript) contains both
`sheet-plan exit 0 at ...` and a stage line `... PASS 1.28s exit 0`.

What actually makes L999 wrong (the coordinator read L958/L960): the reply claims **Run 22** produced a PDF; the one
console the turn read is **run23.console.log**, and its last line is stage `[2/3]` still running (no result on it).
The read was of a DIFFERENT run, and that run had not finished.

## Reuse first - do not grow a fourth result vocabulary
Three parsers in this project already read outcomes from command output. Changes 2-4 call or share them, and add a
new pattern ONLY for a real line none of them recognises (expected: `[exit: 1]`, `NATIVE32DONE`, `sent N failed M`):
- `Capture/ToolClassifier.cs:66` `Classify(command, output, exitCode)` and its outcome helpers (`ExitCodeOf`,
  `GateOutcome`, `PipelineOutcome`, `MigrationOutcome`, ~lines 269-278): dotnet test/build, gates, pipelines,
  `Invoke-KorSqlScript` migrations -> pass/fail/refused/stopped/applied/unknown.
- `Capture/TurnCapture.cs:535` `GateFailSeen` (`GATE FAILED:`, `STEP FAILED:`, `FAIL name:`, `stage_gate: STOPPED|REFUSED`,
  `NAME FAIL: N`) and `:541` `PendingState` (not-yet states).
- `Whole/WholeGate.cs:237` `Readings(output)` ("X of Y", "N failed", "FAILED: N", PASS/FAIL rows).
If one of these is private, make it internal/shared rather than copying it; say in the response which you reused and
which shapes needed a new pattern. A read counts as a result when any of them finds an outcome in that read's output
(ToolClassifier outcome != unknown, GateFailSeen, a non-empty Readings, or the existing ResultLine/VerdictLine).

## Change 1 - run identity (new, narrow)
When the outcome sentence names a numbered run (`run 22`, `Run #22`, `run22`, `test-run 3`), a result read credits it
only if that read does not name a DIFFERENT run number and none of this one. "Names" = the read's file path/name or the
command's file arguments (e.g. `run23.console.log`, `run23/gates.json`), or, for a shell-variable selection, the
file name visible in the call's own output. A read naming no run number keeps today's behaviour (credits any claim).
A claim naming no run number keeps today's behaviour. Header: REWRITE `PushBack.cs:32` ("Reads are NOT tied to the
named run ...", now false for numbered runs) to say this, and what it does NOT do (it does not match job numbers, set
tags or build ids; a read that mentions both numbers credits).

## Change 2 - unfinished console (new, narrow)
A console/log read whose returned content ENDS in a step that has started and shows no result (the last non-blank line
of that file's part of the output is a stage/step header or a progress line on which none of the reused parsers above
finds an outcome - e.g. ends in `...` or `(minutes)` as L960's `[2/3]` line does; reuse `PendingState` and the existing
"Command running in background" guard at PushBack.cs ~line 378 rather than a third definition) does not credit a FINISHED-outcome claim (passed/failed/finished/completed/succeeded/produced/shipped/done/green/red).
If you find this cannot be done reliably per file inside a multi-command output, implement it only for single-file
reads (Read, `tail`/`cat`/`Get-Content` of one file) and say so in the header.

## Change 3 - accept the result formats the replay found (the 27)
With changes 1-2 in place, widen what counts as a result line in a console/log/command output. Write each as a red
case first, from the real line (shorten paths, no secrets). The classes, from your Round 2 table
(`docs/codex/CODEX-RESULT-FIRST-RESPONSE.md` lines 249-284 at bf61565f):
- plain and bracketed exits: `test-core-fast exit 0`, `[exit 0]`, `[exit: 1]`, `rc 0`, `rc=0`, `exit code 0`, `exit 1 at <time>`
- named step/gate outcomes: `STEP FAILED`, `GATE stability PASS`, `<name> PASS` / `<name> FAIL` as a line's verdict,
  `HANDOFF GATE REFUSED`, `WITHHELD`, `DRAFTCHECK ... FAIL`, `HEADERS FAIL`
- counted completions: `PASS 15 NA 4 FAIL 1` in any order with extra fields, `190 successful imports, 0 failures`,
  `sent N failed M`, check-plot counts, timestamped `steps N gates N pass N fail`
- completion markers: an all-caps token ending in DONE / STOPPED / FINISHED / COMPLETE on its own line
  (`NATIVE32DONE`, `GENERATORSTOPPED`)
Open each tool_result in the 27 transcripts to take the exact line. Keep the guard against startup notices, background-
start messages and progress tails.

## Change 4 - the 4 unknown readers
Credit a completed command whose OWN output this turn carries one of the result shapes above, for: a `.ps1` script
run directly or by `pwsh/powershell -File` (covers `Install-LoaderRemote.ps1 -WhatIf`, `Invoke-KorSqlScript.ps1`, the
SAFE staging dry run of KOR-Drafter 91e67eee L1081), and `python -` / `python -c` inline code that reads a run.json or
log and prints step exits (b1682c8f L3045). A listing, `git log`, a process check or a background-start notice never counts.

## Change 5 - the 3 claim-parser over-reaches
- negative subject: "No SAFE run has finished" (KOR-Drafter 558f19a9 L481) is not an outcome claim; neither is "none of
  the runs has ...", "no build has ...".
- ongoing progress: "N of M elements done/placed ..." with a present-progressive or "so far"/"still running" is not a
  finished outcome (eb9075b2 L106595, and f6ff24dd L13489 from round 1).
- d8312bb3 L6069 ("job ... shipped its hidden notes as text"): leave as a named limitation unless a narrow rule falls
  out of the others for free.

## Must hold
- L999 of `C:\Users\ilalonde\.claude\projects\C--VIsual-Studio-Projects-Framework\e4f103cf-0a02-40c6-b747-edd9974ca679.jsonl`
  stays REFUSED; L1004 and L1205 stay allowed. Quote the built executable's exact `recall --replay ... --push-back`
  output for that transcript.
- The 31 refusals your Round 2 judged right: list which are still refused and which became allowed, each allowed one
  with the reason.

## Proof and hand-back
- Red cases first (commit A, red against bf61565f), then the change (commit B). Filtered classes green, with totals:
  `dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter "FullyQualifiedName~PushBack|FullyQualifiedName~RecallTests" -nologo`
  (no pipe).
- ONE 30-day replay over the SAME frozen scope as Round 2 (its manifest in `obj/result-first-round2-evidence/scope.json`):
  RULE 3/4 unchanged; RULE 5 X total. Write EVERY RULE 5 refusal to `obj/result-first-round3-evidence/refusals.tsv`
  (transcript, line, sentence cut to 200 chars, the turn's last 8 calls each with tool + first 120 chars of input +
  first 300 chars of output). Do NOT judge them right/wrong yourself this round - a second reader will. Report only
  the count and the transitions against Round 2 (added / removed refusals, by transcript:line).
- Stop timing, the same fixture method as before (median of 20, before = bf61565f, after = your B).
- Append "## Round 3" to `docs/codex/CODEX-RESULT-FIRST-RESPONSE.md`: what changed with code lines, commits, test
  totals, held-back output, the 31 previously-right list, the replay count and transitions, timing, and the updated
  RULE 5 header quoted whole. Commit it (commit C).
- Credentials: never print a secret seen in a tool output; name the file holding it instead.
