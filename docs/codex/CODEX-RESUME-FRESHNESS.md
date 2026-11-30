# CODEX-RESUME-FRESHNESS - the Stop ask also says when this session's resume is stale

Worktree: `C:\VIsual Studio Projects\Operations-resume-freshness`, branch `resume-freshness` at Operations develop
7713e44b. Work ONLY in this worktree. Commit there; do not push, do not install kor, do not change settings or hooks.
Database: SELECT only; tests only inside `BrainDb.OpenRolledBack()` (as K4Tests.cs - nothing is committed). Expected
size: one BrainStore query, one constant, a few lines in `Check` and `Reason`, one test file. About 30 minutes.

## Why (board row 1560; Ian 3 Nov)
"the resume could be 45 mins old if it hadn't been written to? How do you keep this stuff up to date??? A prompt on
close???" A session saves its resume with `kor state`; nothing asks for it between saves, so a session that dies
leaves its successor a resume as old as its last voluntary save.

## What exists - change it in place, build nothing parallel
- `Kor.Operations.Framework/Capture/SessionCapture.cs`. `Check` (line 73) decides the Stop ask; `Reason` (lines
  188-237) builds its text: the turn part (header lines 194-195), `if (commits.Count == 0) return` (222), the commit
  part (header 223). ONE block per turn: the once-per-turn return is lines 115-118.
- "The turn produced work" is already one condition: line 129, `commits.Count == 0 && reasons.Count == 0` -> no ask.
  `reasons` = `TurnCapture.Evaluate` (TurnCapture.cs line 460: failed-run, run-outcome, failed-gate-seen, ian-decision,
  diagnosis), EMPTIED at line 121 when the turn already wrote a `record` event; `commits` = lines 125-128.
- `stop_hook_active`: lines 83-84 (no transcript: allowed, no DB call) and 93-94 (no turn read: allowed). No session
  id: line 86. Tests inject through `Check`'s optional parameters (lines 70-76).
- `kor state`: `Kor.Operations.Framework.Cli/Program.cs` `State` (line 452). WrittenBy is `"<user> kor state"`, or
  ends `BrainStore.TestStateWrittenBy` with `--test` (line 463); Session = CLAUDE_CODE_SESSION_ID. The insert is
  `BrainEvents.cs` lines 142-153; `WrittenAtUtc` defaults to SYSDATETIMEOFFSET (KOR.Drafter db/162, line 65).
  `BrainStore.IsTestState` is `BrainEvents.cs` line 39. TWO other writers set this Session too: a compaction
  (`ClaudeCapture.cs` line 127, WrittenBy `"compaction <id>"`) and Framework `tools/kor_brain.py state` (WrittenBy
  `"<user> kor-brain"`, line 186; the insert at 316-324) - a real save, which Operations' own CLAUDE.md still names.
- The clock trap: `Start/ModuleState.cs` lines 236-238 (this PC's clock against KOR-APP01's shifts a window).
- Faults: `Check` logs NOTHING. A throw leaves `CaptureCheck` (`Program.Knowledge.cs` line 35) and is caught in
  `Program.cs` lines 95-97 -> `HookFailure` (104) -> `LogHookError` (507): logged, exit 0, no ask at all.
  `CaptureCheck` is not passed `hookErrorLog` (`Program.cs` line 63; `capture-compact` on line 55 is).
- Subagents: Claude Code fires SubagentStop for them, not wired (`TurnCapture.cs` line 62); `HookInput`
  (`ClaudeCapture.cs` lines 16-19) has no agent field. A `claude -p` turn is never asked (`TurnCapture.cs` line 465).

## The change
1. ONE MORE LINE in the block `Reason` already builds - never a second block, a second hook or a second capture-ask.
   It is added only when the block is due anyway (line 129 false: a commit to ask about, or a turn reason left after
   line 121). A turn with no ask stays silent however old the resume is.
2. A SAVE is a `brain.LaneState` row with `Session = @s` that is not a test row (WrittenBy NOT LIKE
   `'%' + TestStateWrittenBy`) and not a compaction (NOT LIKE `'compaction %'`): `kor state` and `kor_brain.py state`
   both count. Stale = the newest save is older than the threshold; or there is no save and this session's OLDEST
   `session-start` event (`brain.Event`, Session = @s) is older than it. No save and no such event -> silent.
3. Ages are computed IN THE QUERY: `DATEDIFF(second, WrittenAtUtc, SYSDATETIMEOFFSET())` (the same on AtUtc);
   `DateTimeOffset.UtcNow` never enters the comparison. One new BrainStore method, one round trip, returning the age
   and which of the two it measured; it runs only when the block is due, BEFORE the capture-ask insert (line 150).
4. The line: the age in whole minutes and the command, e.g.
   `kor capture-check: your resume was last saved 16 min ago - save it: C:/KOR-Operations/kor/kor.exe state --module "<M>" --file <file>`
   (M = `module`, line 87; with no save yet: "never saved, session started N min ago"). It appears ONCE even when
   both parts of the block are present.
5. Cleared by a newer save (2) of this session - nothing else. Nothing new is refused: the once-per-turn return
   (115-118) and both `stop_hook_active` returns behave exactly as today, so stopping again is allowed.
6. The threshold is a named constant beside `ClockSlack` (line 61): `ResumeStaleAfter = 15 min`. Its header comment
   carries what you MEASURED (SELECT only): per session, the gaps between consecutive saves (as defined in 2) over the
   last 7 days - sessions counted, median and 90th-percentile gap, and how many gaps exceed 15 minutes (X of Y).
7. If the freshness read fails, the line is dropped and the rest of the ask is unchanged; the fault is logged with
   `LogHookError`. Check cannot log, so carry the fault out on `Decision` and pass `hookErrorLog` to `CaptureCheck`
   the way `capture-compact` gets it. The read shares Check's transaction and runs before the capture-ask insert: a
   real SQL error or timeout must leave that insert working - prove it, or give the read its own connection.
8. Without a session id: line 86, as today. Subagents: nothing to build - Check cannot tell a subagent's input from
   any other, and the exclusion rests ONLY on SubagentStop not being wired (line 62). Add no agent detection.

## Cases first (commit A, red at 7713e44b), then the change (commit B), then the response (commit C)
New test class in `Kor.Operations.Framework.Tests`, in K4Tests.cs's style (live KorStandards, `OpenRolledBack`, a
zz-test module, made-up session ids). Put a LaneState row in the past with an explicit `WrittenAtUtc` (and an Event
with an explicit AtUtc) computed in SQL from SYSDATETIMEOFFSET; if a table refuses that, say so and use a seam on
`Check` like `insertMarker`, keeping ONE case on the real query. Say how many are red at base.
- asks at 16 min with work in the turn (a turn reason); silent on that line at 14 min (the block is still there).
- no work in the turn, resume 60 min old -> allow, no block.
- after a `kor state` by this session -> the block has no stale line; 16 min after that save -> it has it again.
  The same for a `kor_brain.py`-style row (WrittenBy `"<user> kor-brain"`, this Session) 1 min old -> no stale line.
- a commit ask AND a turn reason both due -> ONE block, ONE capture-ask event, the stale line once.
- `stop_hook_active`: no transcript -> no DB call; asked already in the turn -> allowed, though the resume is stale.
- never saved: session-start 16 min ago -> asks ("never saved"); 14 min -> silent; no session-start event -> silent.
- a `kor state --test` row 1 min old, real row 16 min old -> asks; a `compaction` row 1 min old likewise -> asks;
  another session's fresh `kor state` row in the same module does not clear it.
- no session id -> allowed as today. Subagents: no case (see 8); the response states what the exclusion rests on.
- the freshness read fails with a REAL SQL error (not only an injected throw) -> the block is exactly the base text,
  the capture-ask event IS written, and the fault is logged.
`CaptureTests.cs`, `TurnCaptureTests.cs` and `K4Tests.cs` stay green UNCHANGED.

## Proof and hand-back
- The new class with CaptureTests, TurnCaptureTests and K4Tests, then the full `Kor.Operations.Framework.Tests` ONCE with a trx, KorStandards
  REACHABLE (a live base is 47 failed results, 44 failing names), then `kor testdiff <base.trx> <new.trx>` against a
  base run you make at 7713e44b. `set -o pipefail` or do not pipe a dotnet command.
- Timing: the median of 20 `capture-check --hook` runs, before (built at 7713e44b) and after, using the worktree's
  own build and a made-up session id that leads to NO ask - a run that asks COMMITS a capture-ask event, which the
  limits forbid. That path does not reach the new query: time the query itself in a rolled-back test and report it.
- Replay: `kor capture-check --replay <transcript>` (`Program.Knowledge.cs` line 60) reads NO database. Extend it to
  count the new line from the transcript alone - a save command that did not fail (`kor state`: the pattern at
  `Context/ContextTranscript.cs` lines 177 and 192; `kor_brain.py state` too), ages off the transcript's timestamps -
  and replay two real transcripts of your choice: turns, asks today, asks carrying the stale line. Say in the
  response that this is the transcript's clock, not the database's.
- Hand back `docs/codex/CODEX-RESUME-FRESHNESS-RESPONSE.md`: commits A/B/C; each case red-then-green; the suite and
  testdiff lines; both timings; the replay counts; the measured gaps behind the constant; and, in its own section,
  what this covers, what it does not, and one same-class fault it would still miss (office rule 11). Start from: it
  checks that a save HAPPENED, never what was saved - an empty or week-old block re-saved clears it; and a session
  whose turns never raise an ask (plain edits, no failed run, no commit) is never told, however stale its resume.

## Corrections from review 4119 (they bind)
- A `claude -p` turn is not asked for TURN reasons only; the commit ask (`SessionCapture.cs` lines 126-129) still fires
  for it, so such a session can get the stale-resume line. That is intended; add a case for it.
- Do NOT reuse the replay's success test at `ContextTranscript.cs:177` to recognise a save: it needs "brain.LaneState" in
  the command's output, which `kor_brain.py state` does not print. A save is a ROW of this session in `brain.LaneState`
  (not a test row, not a compaction row), read from the database - nothing is inferred from a transcript.
- The freshness read uses the SAME connection and transaction the caller gives `Check` (so a test's rolled-back rows are
  seen); it does not open its own.
