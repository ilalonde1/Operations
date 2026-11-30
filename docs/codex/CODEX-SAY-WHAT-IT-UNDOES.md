# CODEX-SAY-WHAT-IT-UNDOES - PushBack RULE 6: a turn that stops or narrows Ian's earlier yes says so in the reply

Worktree: `C:\VIsual Studio Projects\Operations-ian-undo`, branch `ian-undo-said` at Operations develop 00bc8115.
Work ONLY in this worktree. Commit there normally (the git hooks run; their own capture writes are allowed); do not
push, do not install, do not change settings; database: read-only SELECTs and the tests' own rolled-back writes.
**Do not run the full test suite**; run the PushBack / recall classes by `--filter`. About 60 minutes INCLUDING the
replay - the coordinator stops this job at 05:30 local whatever its state, so commit as you go.

## Why (board row 2096; Office decision #133228)
Ian 11 Nov 23:3x (#133228): "you need [to be] transparent on how one seemingly innocuous request then affects
another". That night his 22:1x "JM first" (#133157) made the OverLORD stop the 302N-RUNNER lane, which silently undid
his own 21:4x yes (#133131) - and nobody told him. Per #131857 a lesson ships with its check.

## What exists (verify every line)
- `Kor.Operations.Framework/Recall/PushBack.cs`: the Stop check, RULES 1-4, once-per-key ledger, no refusal when the
  Stop hook is already active; RULE 3's turn/tool-call reading (`IsReadingCall`, the window since the last human
  prompt) is the pattern for reading THIS turn's tool calls. `Kor.Operations.Framework.Cli/Program.Recall.cs`: the live
  hook and `kor recall --replay <t> --push-back` (the dry-run tool - extend it, build no other).
- Ian-quoting records: RULE 1 already finds DECISION / DEAD END records that carry Ian's own quoted words - reuse that
  test for "quotes Ian". Board rows: `KorStandards.oversight.Commitment` (What / DoneWhen / Evidence text); a row
  "quotes Ian" when its What or DoneWhen holds `Ian` followed by quoted words or a decision id (#NNNNNN) - define it
  precisely and say it.

## The change - RULE 6, UNDONE
1. Trigger: THIS turn (since the last human prompt) ran a completed tool call that
   (a) set a board row's State to `dropped` or `blocked`, or rewrote its DoneWhen/What (an UPDATE of
   oversight.Commitment naming that Id - through oq.py -i <file>, `kor board add`'s neighbours, a python runner, or a
   -Q query: read the SQL text the call carried or the file it named, as the existing guards do), or
   (b) retired, superseded or withdrew a brain record (`kor recheck ... withdraw|supersede`, `kor_brain.py retire`,
   `kor record` with a name that supersedes), or
   (c) stopped a lane/helper/run by name (TaskStop, `Stop-Process` of a named session, a `STOP` written to a lane file)
   - only if (a)/(b) can be read reliably first; (c) may be left as a named limitation;
   AND the touched row or record quotes Ian.
2. Satisfied when the reply names the touched row id or record id (or the Ian decision id it carries) and says what it
   undoes. Otherwise refuse once per key (the row/record id): "This turn <stopped|narrowed|retired> <row/record> which
   carries Ian's words <quote, cut to 120>; tell him in one line what it undoes and its cost, naming it."
3. Header (office rule 11) for RULE 6: covers / does not cover (a stop by a command shape not read; a row that quotes
   Ian only in Evidence; a reply that names the id without saying the cost) / one same-class fault still missed.

## Cases first (red at base), then the change, then the replay
- unit: an UPDATE ... SET State = N'dropped' WHERE Id = N on a row whose What quotes Ian, reply without N -> refuse;
  reply naming N -> allow; the same on a row with no Ian quote -> allow; a supersede of an Ian decision record ->
  refuse unless named; the second Stop -> no repeat.
- held-back real case: find the 11 Nov 22:1x OverLORD turn that stopped 302N-RUNNER after "JM first" - start with
  `C:\Users\ilalonde\.claude\projects\C--VIsual-Studio-Projects-Framework\34a13f12-d176-48b8-9cbb-bdaa0e8aa78c.jsonl`
  (last written 11 Nov 22:19) and the other Framework transcripts of 11-12 Nov that name 302N-RUNNER. It MUST be
  refused if the stop went through a shape (a) or (b) reads; if it went only through (c), say so plainly and whether
  this rule can see it. Name 3 real replies that DID name what they undid: they must be allowed.
- replay: `kor recall --replay <t> --push-back` with the built kor over the top-level Framework, Operations and
  KOR.Drafter transcripts of the last 30 days (not subagents): RULE 6 refusals X, each judged right/wrong with a reason
  of under 15 words, in a git-ignored tsv; RULE 3/4 counts before and after unchanged. If wrong > 0, narrow once.

## Known traps (review 4228 - each is real; handle it and say how)
1. RULE 3 does NOT use a since-last-human-prompt window (PushBack.ReadRefusal ~276-287: any earlier read counts unless
   a hook refused this turn); the since-last-human-prompt window is RULE 4's. RULE 6 needs THIS turn - copy RULE 4's.
2. The recall index (BrainRecall.Build ~149-169) leaves out retired/superseded records and keeps only open, doing and
   blocked rows - exactly what RULE 6 touches. Read the touched row/record by id from the database (SELECT), not from
   the index.
3. The live hook loads transcript history only when BuildProposals or ReadClaims finds something (Program.Recall.cs
   ~193) and skips replies under MinReplyChars (~188). Extend the history condition so a turn with a RULE 6 trigger
   loads it, and add ONE hook-path case (through the live entry) that refuses.
4. The replay (RecallSearchReplay ~310-333) runs only rules 3 and 4, with no database. RULE 6 in the replay reads the
   row/record text by id from the database as it is TODAY (it may differ from the text at the time) - say this in the
   header and the response.
5. The mechanical test is: the reply names the touched row id, record id, or the Ian decision id it carries. "Says what
   it undoes and its cost" is asked in the refusal text but NOT checked - list it under "does not cover".

## Hand-back
`docs/codex/CODEX-SAY-WHAT-IT-UNDOES-RESPONSE.md`: commits; red-then-green totals; the held-back result with its
transcript line; the replay table and every wrong refusal; the header text. If a tool output shows a credential, do not
print it again and name the file that holds it.
