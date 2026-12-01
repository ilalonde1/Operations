# CODEX-RESULT-FIRST-4 - round 4: credit only the claimed run's own result

Same worktree, branch and limits as rounds 1-3 (`C:\VIsual Studio Projects\Operations-result-first`, branch
`result-first`, now at 065c1368 = your round 3, pushed): commit here normally, no push, no install, no settings change,
no database write of your own, **do not run the full test suite**. About 45 minutes plus ONE 30-day replay. Board row
1646; Ian's go 30 Nov 20:4x. Code: `Kor.Operations.Framework/Recall/PushBack.cs` (RULE 5) and
`Kor.Operations.Framework.Tests/PushBackResultTests.cs`. Nothing else in production code.

## What a second reader found in round 3 (not shipped)
Seed L999 refused (by run identity), 418/418, your 25 refusals = 20 right / 1 wrong / 4 arguable. But:
1. **Lost catches.** Every refusal round 3 newly allowed was a REAL catch. Your own table (RESPONSE.md lines 395-416)
   names the mechanisms. The ones named here:
   - 9fb2ac02 L716: credit from a git-summary ratio ("differ on 6 of 16") inside a COMPOUND call whose other parts read
     holder/started text - compound output was not attributed to its commands.
   - b1682c8f L2586: credit from inline Python printing a run.json step `"exit": 0` read ~30 minutes before the build
     ended - a step of a run in progress is not the run's result.
   - ffc6389e L1067: credit from a helper lane's `omarfix8-opus exit 0` in a compound launch/started.txt call - another
     process's exit, not the claimed run's.
   - 32f94af3 L56465: credit from `Find-WedgedClaudeProcess.ps1` printing `exit=5` - a process-inspection script.
   - eb9075b2 L124697: credit from inline Python printing gate PASS lines of a DIFFERENT run (v5) while the claim is
     about "this morning's run".
   Two more lost catches of the same class are held back by the coordinator.
2. **Unfinished console never fires on a real Read.** A Read tool_result prefixes every line with its number and a tab
   and ends with an empty numbered line (b1682c8f L890 ends `"...done.\n12\t"`). Your last-non-blank-line test and the
   `^\s*\[\d+/\d+\]` anchor see `12\t`. Strip the Read line-number prefix (`^\s*\d+\t`) before any line test, and add
   test cases in the REAL numbered form.
3. **Missed claim shapes** (d7b531a4, Framework): L970 "Test suites: 210 of 210, 41 of 41 and 11 of 11 pass" and L1775
   "149 of 149 pass ... Full suite, live: 47 failed" - no test/testdiff call in either turn; the counts came from a
   helper's notification. Neither shape matches the claim regex. One more of this class is held back.
4. Risk from reading: the negative-subject exemption `no(\s+\w+){0,3}$` also exempts "no doubt the build passed".

## The rule for round 4: provenance, per command
A result credits a claim only when it comes from THE CLAIMED RUN'S OWN RESULT, judged per command, not per call:
- Split a Bash/PowerShell call into its commands (`;`, `&&`, `||`, newlines, pipelines stay one command) and attribute
  each part of the output to the command that printed it where the output allows (echo separators, file headers);
  where it cannot be attributed, a result counts only if EVERY command in the call is a result source.
- Result sources: a read of a result file (gate/console/log/trx/verdict/-last/response, as today) whose content holds
  an outcome and does not end unfinished; or the command that ran the work itself (dotnet test/build, kor testdiff,
  kor_review, unittest/pytest, *_status.sh, a .ps1 or python whose own name or arguments name a run/test/gate/check/
  build/deploy/sql runner).
- NEVER a result source: git commands; reads of `.jsonl` transcripts; brain/record reads (kor_brain.py, kor memory,
  kor recall, kor start); holder/lock/started/status-of-a-lane text files; process inspection (Get-Process, tasklist,
  Get-CimInstance Win32_Process, any script named *Process* / *Wedged* / *Find-*); listings; a helper's or peer's
  notification or message.
- A run.json/step list whose steps are not all finished (any step without an exit, or a later stage started) is an
  unfinished result - it does not credit a FINISHED claim.
- Keep round 3's run-number identity; extend it to a NAMED run where the read names a different run label (v4 vs v5,
  run29 vs run30) and not this one.

REUSE, do not write new splitters in PushBack.cs: split a call's commands with `Capture/ShellText.cs`
`CommandSegments.Split(command, shell)` (line ~189; a small ShellText.cs edit is allowed if needed to keep a pipeline's
stages together - say which side gives way and keep its existing callers' tests green); strip Read line numbers with
the pattern of `Stall/StallGuard.cs:162` `DataLine` (share it, do not copy it). Quote the RULE 5 header both before and
after the change in the response.

## Must hold
- "No doubt the build passed." (no read this turn) is REFUSED - red case first; the negative-subject exemption must not
  cover "no doubt", "no question", "no surprise".
- Seed e4f103cf L999 refused; L1004, L1205 allowed (quote the built exe's replay output).
- The 5 named lost catches above refused again; the 2 named missed claims (d7b531a4 L970, L1775) refused.
- Round 2's wrong refusals that round 3 removed stay allowed: list any of round 3's 40 removed refusals that come back,
  each with its reason.

## Proof and hand-back
- Red cases first (commit A, red at 065c1368), each built from the real transcript lines (shorten paths, no secrets),
  including Read results in the real numbered form. Then the change (commit B). Filtered classes green with totals:
  `dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter "FullyQualifiedName~PushBack|FullyQualifiedName~RecallTests" -nologo`
- ONE 30-day replay over the same frozen scope (`obj/result-first-round2-evidence/scope.json`): RULE 3/4 unchanged;
  write every RULE 5 refusal to `obj/result-first-round4-evidence/refusals.tsv` in round 3's format; transitions against
  round 3 (added / removed by transcript:line). Do NOT judge them - a second reader will.
- Stop timing as before (median of 20, before 065c1368, after your B).
- Append "## Round 4" to `docs/codex/CODEX-RESULT-FIRST-RESPONSE.md` (changes with code lines, commits, totals, the
  must-hold outputs, transitions, timing, the RULE 5 header quoted whole). Commit it (commit C).
- Credentials: never print a secret seen in a tool output; name the file instead.
