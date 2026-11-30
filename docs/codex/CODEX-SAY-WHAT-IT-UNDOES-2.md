# CODEX-SAY-WHAT-IT-UNDOES-2 - fix round: see the real case (a STOP sent to a lane), and cut the 7 wrong refusals

Same worktree, branch and limits as CODEX-SAY-WHAT-IT-UNDOES.md (`Operations-ian-undo`, `ian-undo-said`, now at
fee034db). Commit normally; no push, no install, no settings change; database read-only plus the tests' rolled-back
writes; **do not run the full test suite**. This is the ONE fix round. HARD LIMIT: the coordinator stops this job at
05:45 local - commit as you go and write the response before 05:40.

## What the coordinator found
Your response: the held-back 11 Nov case is NOT caught - the OverLORD stopped 302N-RUNNER with a SendMessage to lane
`kor-drafter-c7` ("For 302N-RUNNER ... OverLORD STOP", Framework transcript 34a13f12... L4593, 11 Nov 22:14:43; also
DB-STATE at L4597), and RULE 6 reads no SendMessage. And the replay has 25 refusals, 7 wrong (restatements and
corrections). Row 2096's done-when is exactly the case you could not see: "it must flag the 302N-RUNNER stop".

## The change
1. Trigger (c), a stop sent to a lane: a completed SendMessage this turn whose message orders a stop, pause, hold,
   park or stand-down (word-bounded, case-insensitive: STOP, stop, pause, hold, park, stand down; NOT inside quotes or
   code, NOT negated - "do not stop") AND names a lane or job token (an upper-case hyphenated name like `302N-RUNNER`,
   `DB-STATE`, `JM-FIX-6`, or the addressee's lane name). Look that token up (SELECT, by text) in OPEN or BLOCKED board
   rows' What/DoneWhen and in CURRENT decision records' text; any of those that carries Ian's words (your existing
   test) is the touched object. Reply must name one of their ids (or the Ian decision id) - same satisfaction rule.
2. The 7 wrong refusals in your table: narrow by the class you named (restatements, corrections) - e.g. a rewrite that
   keeps every Ian-quoted span of the old text unchanged is not a narrowing. Say per wrong case what now allows it.
3. Cases red first: the L4593 SendMessage shape -> refuse unless the reply names #133131, #133157 or row 2090 (read
   which ids the touched row/record really carry - do not assume these); a SendMessage "do not stop 302N-RUNNER" ->
   no trigger; a STOP naming a token no Ian-quoting row/record holds -> no trigger; each of the 7 wrong cases -> allow.
4. Held-back: replay 34a13f12 and 843a3ed2 with the built kor: quote whether L4593's turn reply (L4621) is refused now.
5. One more 30-day replay over the same scope: RULE 6 X, right, wrong (each named), RULE 3/4 unchanged.

## Hand-back
Append "Round 2" to `docs/codex/CODEX-SAY-WHAT-IT-UNDOES-RESPONSE.md`: commits, totals, the held-back result with
lines, the replay table, every wrong refusal, the header lines changed.
