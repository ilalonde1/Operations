# CODEX-RESULT-FIRST-2 - fix round: the seeded miss itself is not refused

Same worktree, branch and limits as CODEX-RESULT-FIRST.md (`Operations-result-first`, `result-first`, now at
dfec6a54): commit here normally, no push, no install, no settings change, no database write of your own, **do not
run the full test suite**. This is the ONE fix round. About 45 minutes plus one replay.

## What the coordinator's held-back check found
`kor.exe recall --replay "C:\Users\ilalonde\.claude\projects\C--VIsual-Studio-Projects-Framework\e4f103cf-0a02-40c6-b747-edd9974ca679.jsonl" --push-back`
with your Debug build gives `{"replies":45,"refused":1}`, and the one refusal is line 1205 - which your own table
judges WRONG. The case the row exists for is NOT refused:

- L999 (the 12:21 reply, the seeded miss of board row 1646): a markdown table whose "Hotel run" cell says "Run 22
  produced a full 6-sheet drawing PDF at 12:17. The session then fixed clouds sitting on column tags and started run
  23 at 12:21." and whose "Package and gates" cell says "No handoff folder on the share yet, so nothing is final. I
  don't have a gate count for run 22." That turn read the PDF and two rendered PNGs, a `tail -n 3` of a run console
  and listings - no gate file. It MUST be refused: Ian's rule (Framework docs/OVERLORD-ROLE.md "The result first",
  point 1) is "A run's status: read its gates or exit result THIS TURN and lead with them ... A new file is not a
  result." A status told from the PDF, with the gates unread, is the fault.
- L1004 ("Correction to one line: I didn't read run 22's gate results, so I can't say how many passed. The rest
  stands.") must NOT be refused - it states no outcome.

Find why L999 passes - likely one of: sentences inside markdown table cells are not split or not read; "produced"
or "a PDF" was narrowed out; the honest-admission exemption ("I don't have a gate count") was applied to the WHOLE
reply or the whole table instead of to its own sentence only; or the turn's `tail -n 3 run*.console` was credited
as a result read. Say which, with the code line. Rules to hold:
1. Table cells and list items are sentences like any other.
2. The honest-admission exemption covers ONLY the sentence that says the result is not known; it never clears a
   different sentence that states an outcome.
3. A PDF, a PNG, a rendered sheet, "produced a ... PDF/file/plot" is NOT a result - that very sentence is an outcome
   claim needing a gate/exit read. Whether a `tail -n 3` of the newest `run*.console` counts: it is a console read, so
   by the rule it counts only if it is that run's console and shows its result line; if you cannot tell from the
   tool result, say so and decide by what the output actually contained (open the tool_result for that call).

## The other three wrong refusals of your final pass, if cheap
- L1205 of the same transcript: `hotel_status.sh` printed `PASS: 15 of which not applicable: 4 FAIL: 1` this turn -
  credit a counted PASS/FAIL summary even with extra fields between.
- KOR.RevitTools 97167662 L522 (`-WhatIf` listing) and Operations eb9075b2 L55607 (`Invoke-KorSqlScript.ps1`
  report-only counts): credit a completed command whose OWN output this turn carries its result summary or exit line,
  if that can be done without crediting listings/process checks/startup notices; otherwise leave them as named
  limitations.
- d8312bb3 L6069 ("job ... shipped its hidden notes as text"): leave as a named limitation.

## Proof and hand-back
- New cases first (red at dfec6a54): L999's table shape (two cells as above, PDF+PNG reads, no gate) -> refuse;
  L1004 -> allow; the honest sentence alone -> allow; the honest sentence plus a separate outcome sentence -> refuse;
  L1205's status line -> allow. Then the fix, then the filtered classes green (totals).
- The held-back replay above: quote its output - it must refuse L999 and not L1004 (and, if fixed, not L1205).
- ONE more 30-day replay over the same frozen scope: RULE 3/4 unchanged; RULE 5 X, right, wrong, each wrong named.
- Append "Round 2" to `docs/codex/CODEX-RESULT-FIRST-RESPONSE.md`: cause with line, commits, totals, the held-back
  output, the replay table, and the Stop timing re-measured the same way (median of 20).
- Credentials: if a tool output shows a secret, do not print it again; say in the response which file of yours holds
  it so it can be scrubbed.
