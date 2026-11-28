# CODEX-PROOF-TO-CLOSE-2 - round 2: scope only check rows, a generic replay adapter, the two holes, and Ian's activation steps

Written 28 Nov 2026 by the Framework coordinator (session 5151ee2a) on Ian's "A!!!" (28 Nov). Same worktrees and branches as
round 1: Operations `Operations-framework-method-review` (framework-method-review, HEAD 63c3c944), Framework
`Framework-proof-to-close` (proof-to-close, c1d7281), KOR.Drafter `KOR.Drafter-proof-to-close` (proof-to-close, bde50784).
Read `CODEX-PROOF-TO-CLOSE.md` and your `CODEX-PROOF-TO-CLOSE-RESPONSE.md` first; this round changes only what is below.
The coordinator read your response whole (637 lines) and agrees with your own limits; these are the fixes Ian chose.

GOAL: proof-to-close can be switched on without jamming the board. DONE WHEN: items 1-5 below built cases-first, each case
red-then-green, full Framework.Tests once + testdiff NO NEW FAILURES against round 1's final.trx, the response written.
BUDGET: one Codex session; Codex effort unbounded (Ian 23 Nov); at most 4 rolled-back DDL rehearsals of under 2 s each; one full
suite run; reads only the files named here and in round 1's brief.

Before any worktree command, use the command-local empty `core.hooksPath` you used later in round 1, from the FIRST command:
round 1's worktree creation wrote live audit events 69083-69085 through the post-checkout capture hooks.

1. SCOPE = CHECK ROWS ONLY (your 43-row audit: 17 false positives - deliveries, decisions, deletions, session-start
   observations such as 1195/1197, and a rerun of existing tests such as 2189).
   - A row declares its kind when it is created: a new NOT NULL column (e.g. `RowKind` 'check' | 'work', no default) on
     `oversight.Commitment`. 'check' = builds, changes, narrows, retires or wires a guard, gate, hook, test or check. Only
     'check' rows need a proof to close (done or dropped). 'work' rows close as today.
   - Evasion control, since a session could declare 'work' for check work: (a) changing 'check' -> 'work' needs Ian's
     protected scope approval (your existing IAN-APPROVED-PROOF-EXEMPT route); (b) the session-start board part lists
     "WORK ROWS THAT NAME A CHECK" - a 'work' row whose What/DoneWhen holds guard/gate/hook/test/check/refuse/wire words -
     a flag, never a refusal (no classifier decides scope); (c) `kor_review` flags a commit that changes a guard/hook/test
     file whose message cites a 'work' row. Say which of (a)-(c) you built and how each is tested.
   - The migration backfills open rows: you write a reviewed classification of every open row of every owner (SELECT only;
     one line each: id, owner, kind, one-phrase reason) to `docs/codex/CODEX-PROOF-TO-CLOSE-2-ROWKIND.md`; the migration
     reads it as a VALUES list. Rows you cannot classify default to 'check'. CALIBRATION, done blind: classify the 43 closed
     rows of round 1 FROM THEIR What/DoneWhen ONLY, without opening your round-1 table, in a separate list in the same file;
     then compare with the round-1 judgments and report agreement X of 43 with every disagreement named. The same method is
     what you then use on the open rows.
2. A GENERIC REPLAY ADAPTER (round 1 replays coordinator-role only). Replay ANY hook command the settings file wires, on a
   transcript moment: rebuild that moment's hook input (tool_name, tool_input, session_id, cwd, a transcript copy cut at that
   line), run the INSTALLED hook command as settings call it, read its decision (PreToolUse deny/allow; Stop block/allow). Rules:
   - isolation: a scratch TEMP/LOCALAPPDATA, and NO GuardRefusal row written. Do not rely on omitting `hook_event_name`: kor
     dispatches on it (Program.Whole.cs:48-56 - without it kor whole always allows). Read guard_log.record and the kor
     refusal writers and use or add a real no-log switch for replay; say which;
   - a guard whose decision reads live state it cannot replay (process lists, live DB rows, the clock) is REFUSED by the
     adapter unless the receipt carries the fixture it ran with. NOTE the bash guard reads the live Win32_Process list for any
     dotnet build/test/publish that passes its rules (claude_bash_guard.py:899-901), so a rule-8 GOOD case needs its process
     fixture (e.g. KOR_GUARD_PROCS) recorded in the receipt. Say which guards are supported and which are not;
   - the receipt's `mechanism` names the GUARD, not only the command: several guards share one command (kor whole runs inside
     `kor context --hook`, Program.Whole.cs:10-11; coordinator-role runs inside `kor enforce --hook`). Use the hook command +
     its settings line + the guard/rule identity read from the decision (e.g. the refusal's rule id), and match on all three.
   Prove it on at least: the bash guard (Operations tools/claude_bash_guard.py) with a rule-8 pipefail pair, `kor whole`
   (a W3 board-close pair from a real transcript), and coordinator-role (your round-1 pair, unchanged).
3. THE TWO HOLES YOU NAMED.
   - Relevance: a 'check' row names its mechanism at creation (a column holding the hook command or a path the settings
     wire); a proof closes the row only if its receipt's mechanism matches it. Changing the named mechanism re-opens the
     proof requirement, and CHANGING a 'check' row's named mechanism after creation needs Ian's protected scope approval (the
     same route as check -> work), so a session cannot rename row 2240's mechanism to coordinator-role and then prove the
     unrelated pair. Case: your row-2240 rehearsal must now be REFUSED, both as-is and after an unapproved mechanism rename.
   - Remove-after-proof: the close route re-verifies. The DATABASE enforces the age bound: a close is refused when the proof
     event's AtUtc is more than 24 h before the close, on every route including raw SQL; it applies to drops by proof too
     (state whether protected drop/scope approvals also expire, and why). On top, `lane_row.py`/`kor_task.py` re-run the
     receipt's installed-bytes and settings hash check at close and refuse on a mismatch; say plainly that raw SQL with a
     receipt under 24 h old still skips the re-hash.
4. LESSONS: keep round 1's rule (a lesson's check is a passing proof), but a lesson may cite a 'work' row's CLOSED state only
   as context, never as its check. Re-run `kor prove replay-lessons` and report X of Y again.
5. ACTIVATION STEPS FOR IAN, as numbered exact steps (he does them by hand, as sa): create the two SQL logins and map them to
   `kor_proof_runner` / `kor_proof_approver`; where their passwords live so that a Claude session (which today runs as a
   Domain Admin on this PC) cannot read them - if no such place exists on this PC today, say so plainly and give the
   smallest real option (e.g. a different machine or account that holds the runner); apply migration 192 (renumber if
   needed) with the phrase; read-back queries. Nothing in this brief applies them.

6. ROUND-1 REVIEW FINDINGS (reviews 3928-3930, all APPROVE with MINORs) - fix each, with a case where it is code:
   - INSTALL ORDER (the one that matters): LessonCheck now goes only through ProofStore.Lesson, which refuses whenever the
     ProofEventId column is missing (RequireSchema) - so installing this kor BEFORE the migration blocks every
     `kor record --kind lesson`. Either keep the old check until the schema exists (stating the window) or make the activation
     steps install the migration first; say which, and add it to item 5's steps.
   - ProofStore.cs:31 `int.Parse` on `row:99999999999` throws OverflowException, not a refusal - use TryParse.
   - ProofStore.cs:17 RowSubject `GetString` on a NULL DoneWhen throws; refuse plainly (SQL HASHBYTES gives NULL too).
   - ProofToCloseCasesTests.cs:52-57 asserts only the word "wiring" and passed at baseline - assert the exact "did not FAIL
     with the mechanism removed" refusal so it can fail.
   - ProofToCloseCasesTests.cs:13-15 theory cases read a private transcript, the installed payload and live rows 2138/2096/2240:
     mark them Live (as the repo's other live tests are) so they do not run as plain unit tests on another machine.
   - CloseProof.cs:96-104 double GetFullPath and a case-sensitive sourceDir re-check beside an OrdinalIgnoreCase one - make it one
     case-insensitive check.
   - Your response's "aggregate installed hash" 442f3e21...d8695 is 57 hex characters, not a SHA-256: give the real value.
Cases first, committed alone (`proof to close round 2: cases (codex)`), red on round 1's HEADs; then the change; then
`CODEX-PROOF-TO-CLOSE-2-RESPONSE.md`. Same limits as round 1: no push, install, settings/hook change, or retained database
write; DDL rehearsal only rolled back, one short transaction per attempt, times stated. Full Framework.Tests once at the end +
`kor testdiff` against your round-1 final.trx. State what is still not covered and one same-class fault this still misses.
The coordinator holds back further real moments and rows (not named here) for the check.
