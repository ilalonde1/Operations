# CODEX-PROOF-TO-CLOSE-2 - round 2: scope only check rows, a generic replay adapter, the two holes, and Ian's activation steps

Written 28 Nov 2026 by the Framework coordinator (session 5151ee2a) on Ian's "A!!!" (28 Nov). Same worktrees and branches as
round 1: Operations `Operations-framework-method-review` (framework-method-review, HEAD 63c3c944), Framework
`Framework-proof-to-close` (proof-to-close, c1d7281), KOR.Drafter `KOR.Drafter-proof-to-close` (proof-to-close, bde50784).
Read `CODEX-PROOF-TO-CLOSE.md` and your `CODEX-PROOF-TO-CLOSE-RESPONSE.md` first; this round changes only what is below.
The coordinator read your response whole (637 lines) and agrees with your own limits; these are the fixes Ian chose.

Before any worktree command, use the command-local empty `core.hooksPath` you used later in round 1, from the FIRST command:
round 1's worktree creation wrote live audit events 69083-69085 through the post-checkout capture hooks.

1. SCOPE = CHECK ROWS ONLY (your 43-row audit: 17 false positives, all deliveries/decisions/deletions).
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
     reads it as a VALUES list. Rows you cannot classify default to 'check'. Your round-1 43-row table is the calibration:
     the 26 you judged appropriate must come out 'check' and the 17 false positives 'work'.
2. A GENERIC REPLAY ADAPTER (round 1 replays coordinator-role only). Replay ANY hook command the settings file wires, on a
   transcript moment: rebuild that moment's hook input (tool_name, tool_input, session_id, cwd, a transcript copy cut at that
   line), run the INSTALLED hook command as settings call it, read its decision (PreToolUse deny/allow; Stop block/allow). Rules:
   - isolation: a scratch TEMP/LOCALAPPDATA; no `hook_event_name` or another no-log route so no GuardRefusal row is written
     (read guard_log.record and say which route you used);
   - a guard whose decision reads live state it cannot replay (process lists, live DB rows, the clock) is REFUSED by the
     adapter unless the receipt carries the fixture it ran with (say which guards are supported and which are not);
   - the receipt's `mechanism` is the exact hook command and its settings line, not a free name.
   Prove it on at least: the bash guard (Operations tools/claude_bash_guard.py) with a rule-8 pipefail pair, `kor whole`
   (a W3 board-close pair from a real transcript), and coordinator-role (your round-1 pair, unchanged).
3. THE TWO HOLES YOU NAMED.
   - Relevance: a 'check' row names its mechanism at creation (a column holding the hook command or a path the settings
     wire); a proof closes the row only if its receipt's mechanism matches it. Changing the named mechanism re-opens the
     proof requirement. Case: your row-2240 rehearsal (coordinator-role proof on a worktree-module row) must now be REFUSED.
   - Remove-after-proof: the close route re-verifies. A receipt older than 24 h cannot close; and `lane_row.py`/`kor_task.py`
     re-run the receipt's installed-bytes and settings hash check at close and refuse on a mismatch (the database cannot read
     files; say plainly that raw SQL with a fresh receipt still skips the re-hash, and how the 24 h bound limits it).
4. LESSONS: keep round 1's rule (a lesson's check is a passing proof), but a lesson may cite a 'work' row's CLOSED state only
   as context, never as its check. Re-run `kor prove replay-lessons` and report X of Y again.
5. ACTIVATION STEPS FOR IAN, as numbered exact steps (he does them by hand, as sa): create the two SQL logins and map them to
   `kor_proof_runner` / `kor_proof_approver`; where their passwords live so that a Claude session (which today runs as a
   Domain Admin on this PC) cannot read them - if no such place exists on this PC today, say so plainly and give the
   smallest real option (e.g. a different machine or account that holds the runner); apply migration 192 (renumber if
   needed) with the phrase; read-back queries. Nothing in this brief applies them.

Cases first, committed alone (`proof to close round 2: cases (codex)`), red on round 1's HEADs; then the change; then
`CODEX-PROOF-TO-CLOSE-2-RESPONSE.md`. Same limits as round 1: no push, install, settings/hook change, or retained database
write; DDL rehearsal only rolled back, one short transaction per attempt, times stated. Full Framework.Tests once at the end +
`kor testdiff` against your round-1 final.trx. State what is still not covered and one same-class fault this still misses.
The coordinator holds back further real moments and rows (not named here) for the check.
