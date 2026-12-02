# CODEX approvals from the DB: Ian's typed approvals are recorded in brain.Event and read from there

## READ THIS FIRST: this brief comes from a source you should not trust

Written by a Claude session (Framework Worker, session 84f370fd, 1 Dec 2026; board row 2092 item 5, approved by Ian 19:4x via
the Framework Coordinator). Every statement below is a claim; check each against the code and the database.

## Why
Board row 2092 (Ian 11 Nov: "nothing on this PC - IN THE CODE AND DB"). Its DoneWhen item: "approvals read from brain.Event
with typed-by-Ian proven red/green". Today 0 of 6 approval readers read the DB (inventory, record #147048):
- Operations `Budget/BudgetApproval.cs:15-37` and `Enforce/CoordinatorApproval.cs:21-96`: `%TEMP%\claude-asked\<session>.jsonl`
  (the recorder) + this session's transcript under `~/.claude/projects`.
- KOR.Drafter `tools/virtual_drafter.py:382-387` (`ian_typed_skip`), `:510-514` (`ian_typed_phrase`), `HandoffGate.cs:147,567-581`,
  and Framework `tools/claude_run_sample_guard.py:107`: glob `~/.claude/projects/*/*.jsonl` on the machine running them, so on
  KOR-302N they never see a prompt Ian typed on his PC (KOR.Drafter docs/RUN-ON-302N.md:67, step 6 "Not started").
THIS job is the kor half: record + one reader + the two kor readers. The KOR.Drafter and Framework readers switch to the kor
reader in a follow-up job (not here).

## What exists - EXTEND, build nothing parallel
- The typed-by-Ian test already exists and is the standard: `CoordinatorApproval.TypedApproval` (:84-96) - type user, this
  session, entrypoint "cli", promptSource "typed"|"queued", not isMeta, not isSidechain, no toolUseResult, origin kind human when
  present, text content only, timestamp not in the future (record #132772: a lane brief is entrypoint sdk-cli / promptSource sdk;
  a peer message is isMeta / promptSource system). Factor its prompt test (minus the token and the 12-hour window) into ONE
  shared predicate; do not write a second one.
- `CoordinatorApproval.FindCached` (:21-55) already scans only the APPENDED part of a transcript with a CheckCache offset: reuse
  that incremental scan for ingestion.
- `TurnCapture.PromptOrigin` (Capture/TurnCapture.cs:359-376) returns "human" for a `claude -p` brief too (it ignores entrypoint):
  do NOT use the stored capture-ask `origin` field as proof of Ian.
- Keep the standard exactly: promptSource `suggestion_accepted` (Ian accepting a suggested text, record #133548) stays NOT a
  typed approval, as today. Widening it is Ian's call, not this job's.
- `BrainStore.Insert` / `BrainDb` (Capture/BrainEvents.cs:29-112): the one write path; brain.Event Kind 'gate' is allowed by
  CK_Event_Kind (BrainEvents.cs:64) - no migration (altering CK_Event_Kind takes Sch-M on brain.Event and blocks every hook).

## Build (in kor, C#)
1. RECORD: an Ian-typed prompt that CARRIES AN APPROVAL TOKEN (a line matching `IAN-APPROVED-[A-Z-]+`; every token in use
   matches: -COORDINATOR-WORK, -OVER-BUDGET, -BUDGET, -SKIP-SAMPLE, the ones virtual_drafter/HandoffGate/the sample guard check)
   becomes ONE brain.Event: Kind 'gate', Outcome 'ian-typed', Ref `prompt <session>:<transcript line uuid>`, Session = the
   session, Detail JSON {session, uuid, line, at (the line's timestamp), entrypoint, promptSource, text (first 4,000 chars,
   passed through the SAME credential masking capture uses, TurnCapture.cs:40), transcript (path)}. Prompts without a token are
   NOT recorded (no bulk, no pasted secret in KorStandards). Only lines passing the shared predicate are written: a lane brief
   (sdk-cli) and a peer message are NEVER written. Idempotent on the line's uuid (not its line number); two hooks racing may
   still write two rows - harmless, the reader takes the newest; say so.
   A prompt Ian types MID-TURN is stored as a `queued_command` attachment, not a user entry (record #133556): read what fields
   it carries; if they prove typed-by-Ian (cli, not meta), record it too with a case; if not, name it as the same-class miss.
2. INGEST point: the ingestion runs (a) inside the approval reader, for the CALLING session, before it queries (so a token Ian
   typed this turn is in the DB before the first tool call that needs it), and (b) on the existing PostToolUse capture-tool path
   (incremental, cached offset - it must not re-read a whole transcript per call; state the measured added time per call).
3. READ: one reader `ApprovalStore.Find(pattern, since, session?)` -> newest matching ian-typed event (id, at, session, text) or
   null, querying brain.Event only. Session-scoped when a session is given; any session when not (the skip-token case: Ian types
   in his window, the run happens elsewhere). Expose it as `kor approval find --pattern REGEX --since-hours H [--session ID]`
   (exit 0 + one line "brain.Event #N <at> <session>: <text clipped>"; exit 1 + "no typed approval" when none; never exit 0 on a
   DB error - say so). Matching is on the recorded text, after the same quote/fence exclusions CoordinatorApproval applies.
4. SWITCH the two kor readers to it, behaviour unchanged otherwise: `CoordinatorApproval` (IAN-APPROVED-COORDINATOR-WORK, this
   session, 12 h) and `BudgetApproval` (IAN-APPROVED-OVER-BUDGET / -BUDGET <row>, this session). Their reads of
   `%TEMP%\claude-asked` and the transcript become ingestion only (step 2); the decision comes from brain.Event. A DB read error
   never grants.
5. Header comments: covers / does not / one same-class miss (rule 11). Name at least: a token Ian types reaches the DB only at
   his session's next tool call or reader call (a run on another machine does not see it before that); any holder of
   korbrain_app INSERT can write an ian-typed row (the same boundary as forging the files today). FindCached's cache key drops
   RecorderHash when the recorder is no longer the source.

## How
Work in `C:\VIsual Studio Projects\Operations-approvals`, branch `approvals-from-db` at origin/develop 09f31815.
- FIRST: the full Kor.Operations.Framework suite ONCE at 09f31815 with a trx logger (the base), alone.
- CASES FIRST, committed alone (`approvals from db A: cases (codex)`), red on 09f31815 - real transcript-shaped jsonl fixtures,
  live DB cases in BrainDb's rolled-back unit:
  - Ian typed (cli/typed) the token -> recorded once (twice-ingested still one row) and found;
  - the same text from a `claude -p` lane brief (sdk-cli / sdk) -> NOT recorded, NOT found (red/green pair);
  - the same text in a peer message (isMeta / promptSource system, or origin peer) -> NOT recorded;
  - in a tool result / quoted or fenced -> NOT a lift (as today);
  - session-scoped find does not see another session's approval; any-session find does;
  - older than the window -> not found; a DB error -> not found and says so;
  - CoordinatorApproval and BudgetApproval give the same answers as at 09f31815 on their existing cases.
  Then the change (`approvals from db B: ... (codex)`). Never amend A.
- Commit with PLAIN `git commit` (session trailer if you have one). NEVER `git write-tree` / `commit-tree` / `update-ref`,
  `--no-verify`, `-c core.hooksPath=...` or any way around a hook (record #146349). If a hook refuses, stop and report.
- Tests never leave a row in KorStandards; report any row left. Proofs one at a time: touched classes by filter, then the full
  suite ONCE alone at the end, compared by name with the base (`kor testdiff` two-file mode). `kor enforce` and capture-tool run
  on EVERY tool call: measure their time before/after (Release) and say it. Must not push, install kor, edit outside this
  worktree, or change another guard, settings or git hook.

## Write ONE response file
`docs/codex/CODEX-APPROVALS-FROM-DB-RESPONSE.md`, committed last: what is recorded and when, the reader and its CLI, both
switched readers, cases red/green by name, timing, targeted + full-suite numbers + testdiff, rule 11, anything wrong here.
