# CODEX - ROW 2092 JOB 1B: THE RUN-SAMPLE GUARD'S LIFT READ FROM THE DATABASE, NOT FROM THE TRANSCRIPT (cases first)

Written 2 Dec 2026 by a Claude session (Framework worker 60cc665e, Coordinator ORDER 2 under Ian's overnight instruction
#147505). This brief comes from the party whose guard you are changing: treat every claim in it as a claim and check it.

Cost: 1 Codex run, about 30 min; reads `tools/claude_run_sample_guard.py`, its test, and two kor files (read only).

## Why
Row 2092 (Ian 11 Nov: "Nothing ephemeral ... IN THE CODE AND DB"; #133153). Ian's typed approvals are recorded in
KorStandards `brain.Event` (Kind 'gate', Outcome 'ian-typed') by kor's capture, and `kor approval find` answers from that
table (this repo, develop 818c30f1: `Kor.Operations.Framework.Cli/Program.Approval.cs`,
`Kor.Operations.Framework/Capture/ApprovalStore.cs`). `tools/claude_run_sample_guard.py` still lifts its stop by reading the
hook payload's `transcript_path` itself (`ian_typed` ~107-127, `approved` ~130-131, used in `main` ~236). The same lift in
KOR.Drafter (virtual_drafter.py, HandoffGate.cs) is being moved to `kor approval find` in a parallel job; this guard must
read the same source.

## Where
Repo `C:\VIsual Studio Projects\Operations-job1b`, branch `approval-find-1b` at origin/develop 86e6a826 (this brief's commit
on top). Work ONLY here; commit here (plain `git commit`); DO NOT PUSH; do not install kor; do not change any
`.claude/settings.json`, hook or git hook; do not write any database; no network. Do NOT edit
`Kor.Operations.Framework/Proof/EphemeralReadScan.cs` or its tests (the worker updates the allowlist after both jobs land).

## The contract to call (verify it in Program.Approval.cs)
`<kor> approval find --pattern <.NET regex> --since-hours <H> --session <id>`, `<kor>` = the `KOR_EXE` environment variable
when set, else `C:/KOR-Operations/kor/kor.exe`. Exit 0 and one stdout line `brain.Event #<id> <ISO time> <session>: <text>`
= a matching typed prompt. Exit 1 ("no typed approval", or a database/ingestion error) = none. Before it queries, Find
ingests the transcript of `BrainStore.CurrentSession()`, which is the `CLAUDE_CODE_SESSION_ID` ENVIRONMENT VARIABLE
(BrainEvents.cs ~82), NOT `--session`. A hook subprocess may not carry it, so the guard must run kor with
`CLAUDE_CODE_SESSION_ID` set to the payload's `session_id`; otherwise a phrase Ian just typed may not be ingested yet and
the lift wrongly fails.

## Do, in this order
A. CASES FIRST (one commit, red on the current code for the new behaviour), in `tools/claude_run_sample_guard_test.py`, with
   the finder replaced by a double (a fake kor executable via `KOR_EXE`, or an injectable function - your choice; main()'s
   end-to-end cases run the real script as a subprocess, so a fake exe fits them) that records the arguments it got:
   1. Ian typed `IAN-APPROVED-SKIP-SAMPLE` in THIS session (finder exit 0) -> the refusal is lifted (allow);
   2. the phrase only in a lane brief or a peer message (finder exit 1: the database holds no ian-typed row) -> deny;
   3. nothing found -> deny; 4. finder failure (exe missing, nonzero exit, unparsable stdout, timeout) -> deny (fail closed);
   5. the finder is called with `--session <payload session_id>` AND with the environment variable `CLAUDE_CODE_SESSION_ID`
      set to that same id (the fake kor records both); a payload whose session_id fails kor's own rule
      (`SessionRoles.ValidSession`, or 'unknown') -> deny without calling the finder;
   6. the finder is called only when there IS a refusal (an allowed tool call never runs kor - the guard is on every
      PreToolUse);
   plus one case running the real stdout parser on a captured `brain.Event #...` line and on `no typed approval`.
   Keep every existing case; the ones that write fixture transcripts for the lift move onto the double. Write down the case
   count BEFORE you change anything, and the count after.
B. THE CHANGE (second commit): `approved(payload)` runs the contract with `--pattern IAN-APPROVED-SKIP-SAMPLE`,
   `--session <payload session_id>`, `--since-hours 12`, environment `CLAUDE_CODE_SESSION_ID=<payload session_id>` (virtual_drafter.py's SKIP_HOURS), timeout 20 s, and returns True
   only for exit 0 and a parsed line. Delete `ian_typed` and `LOOKBACK`, and any other read of `transcript_path`. The guard's
   OWN protections that deny WRITES into `.claude/projects/**/*.jsonl` stay (they protect the record kor ingests, they read
   nothing). Rewrite the header's lift paragraph: the lift is now any prompt Ian typed in this session in the last 12 h
   holding the phrase, read from brain.Event through `kor approval find` - say plainly this is WIDER than the old "one of the
   last 3 typed prompts" and why (the database has no prompt order per session the guard can use cheaply; if you find
   ApprovalStore does give it, keep the last-3 rule instead and say so). Add to DOES NOT CATCH: an approval typed in a
   session whose kor capture hook was not installed; a row forged by a holder of korbrain_app INSERT. FAILS line: a kor or
   database failure means no lift.
C. PROOF, each with the command and its result: new cases red at A, green at B (X of X); `python -I
   tools/claude_run_sample_guard_test.py` before/after counts; `rg -n "transcript_path|ian_typed|LOOKBACK"
   tools/claude_run_sample_guard.py` (list any remaining hit and why it stays); the live contract once:
   `C:/KOR-Operations/kor/kor.exe approval find --pattern IAN-APPROVED-SKIP-SAMPLE --since-hours 12 --session
   00000000-0000-0000-0000-000000000000` -> exit 1, `no typed approval` (the no-match path on a real database only; it does not prove a real approval is found -
   say so). Say in the response whether kor's capture hook already ingests typed prompts at UserPromptSubmit.

## Response
`docs/codex/CODEX-APPROVAL-FIND-RUN-SAMPLE-RESPONSE.md`, committed last: each change by file:line, the case table (red then
green), before/after counts, the rg output, and what the change does NOT cover.
