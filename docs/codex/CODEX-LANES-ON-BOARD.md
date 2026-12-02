# CODEX-LANES-ON-BOARD - a lane's launch and exit live in the DB, not in a text file (board row 2092 job 3)

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Framework Worker 2, session 91f2ac3d, 1 Dec 2026; board row 2092's plan, approved through
the Framework Coordinator, record #147049). Every statement below is a claim: check each against the code and the
database before you rely on it.

Worktree: `C:\VIsual Studio Projects\Operations-lanes`, branch `lanes-on-board` at origin/develop 09f31815. Work ONLY
here. Commit here; do not push, do not install kor, do not change any `.claude/settings.json`, hook, git hook or any file
outside this worktree (the Framework launcher and lane_row.py that will call these verbs are NOT yours - read them, do
not edit them). Database: SELECT freely; writes only inside a rolled-back unit of work in tests - never leave a row.

Cost: 1 Codex run, about 40 min; reads this worktree, two Framework files (read-only) and KorStandards (rolled-back
writes in tests).

## Why
Row 2092 (Ian 11 Nov 22:1x: "nothing ephemeral ... IN THE CODE AND DB"; record #133155: the lane log lived only in a Temp
scratchpad). Today (read 1 Dec 20:3x):
- Lanes (headless `claude -p` helpers) are launched by `C:\VIsual Studio Projects\Framework\lanes\2026-11-19\launch.sh`
  (usage `<name> <brief> <cwd> <row>`): it appends free-text lines to `started.txt` in its own folder - `"<name> preflight
  passed <date> row=<N>"` (:17), `"<name>-<model> started <date> ..."` (:20), `"<name>-<model> exit <rc> at <date>"` (:25).
- `Framework\tools\lane_row.py` `board` (:114-138) reads lanes from a HARD-CODED Temp path of one old session
  (:37-38, `%TEMP%\claude\5102428d...\2f566642...\scratchpad\lanes\started.txt` - that file does not exist) with a pattern
  `^<lane> row=<N> launched` (:95) that the current launcher never writes (1 of 77 lines of lanes/2026-11-19/started.txt
  contains " launched"). So "which lanes are running, on which row, from which brief" is answered by nothing.
- `lane_row.py report` (:45-70) appends a free-text line to a board row's Evidence; no brief path or sha is recorded
  anywhere. Nothing writes a lane's start or exit to brain.Event (searched: `lane-started`, `lane-exited`, `brain.Event`
  in Framework, Operations, KOR.Drafter - none).

## What exists - follow it, build nothing parallel
- Board writes: `Kor.Operations.Framework/Board/BoardAddStore.cs` and `Program.Board.cs` (~52:
  `BrainDb.Open(KorStandardsConnection.Login.Board)`) - the login and unit that may write `oversight.Commitment`.
- Events: `Capture/BrainEvents.cs` `BrainStore.Insert(e, db)` on the caller's unit (Kind 'gate' allowed; Outcome <= 20
  chars; Detail JSON masked); `BrainStore.CurrentSession()`. Other 'gate' writers to copy the shape of:
  `Budget/BudgetStore.cs` ~69, `Enforce/SessionRoles.cs` ~69/84.
- Verb model: `Program.TestBaseline.cs` + `Proof/ITestBaselineStore.cs` / `SqlTestBaselineStore.cs` + pure and live tests
  (`TestBaselineCases.cs`, `TestBaselineLiveTests.cs`).
- NO migration: brain.Event and oversight.Commitment as they are.
- No C# code appends to Evidence today; the only writer is `Framework\tools\lane_row.py` `report` (:53-54, the
  CASE/NCHAR(10) append). Build that append ONCE as a public method on the board store (beside `BoardAddStore`), used by
  `kor lane`, so lane_row.py report can later call kor instead of keeping its own copy.
- The guards check `UPDATE oversight.Commitment SET Evidence` commands (`WholeGateTests.cs` ~555, `BudgetStopTests.cs`
  ~207): confirm kor's own Evidence UPDATE is not refused when launch.sh runs `kor lane start` from inside a session.

## Build
1. `kor lane start --name L --row N --brief PATH --cwd DIR [--model M]` - for the launcher, BEFORE it runs `claude -p`:
   - the brief must be a file tracked and committed in a git repo, unchanged from HEAD (else exit 2 "commit the brief
     first"): record its repo, path relative to the repo, commit sha (40) and blob sha;
   - row N must exist and not be done/dropped (exit 2 otherwise);
   - in ONE unit of work (Login.Board, since it writes oversight; brain.Event on the same connection if that login may
     INSERT it - check; if not, say so and use two units with the event FIRST, and name the gap): a brain.Event Kind
     'gate', Outcome 'lane-started', Ref `lane <L> row <N>`, Session (the launching session; when `CurrentSession()` is
     null - a bash launcher run from a terminal - Session NULL and Detail `launched outside a session`), Detail JSON {lane, row,
     brief: {repo, path, commit, blob}, cwd, model, pid of the caller, machine}; and one line appended to the row's
     Evidence `HH:mm lane <L> started from <repo>:<path>@<commit7> (event #<id>)`.
   - prints `LANE STARTED: <L> row <N> event #<id>` exit 0.
2. `kor lane exit --name L --row N --rc RC [--json PATH]`: event Outcome 'lane-exited', Detail {lane, row, rc, the
   started event id (the newest lane-started for L+N), output file path + size if given}; Evidence line `HH:mm lane <L>
   exited rc=<RC> (event #<id>)`. With no matching lane-started: still record, Detail says `no start recorded`, exit 0
   (an exit must never be lost).
3. `kor lane show [--row N] [--running]`: from brain.Event only - per lane: name, row, started at, brief
   repo:path@commit7, machine, exited at + rc or RUNNING (no exit event). `--running`: only those. A DB error: exit 1
   and say it, never print an empty "no lanes".
4. Header comments (rule 11): covers / does not / one same-class miss. At least: a lane started by hand without `kor lane
   start` is invisible; a lane killed so hard its launcher never runs `kor lane exit` shows RUNNING forever (show prints
   its age so a reader can judge; no reaping here); the brief's sha proves which brief, not that the lane read it; a lane
   name reused on the same row pairs an exit with the NEWEST start, so an older start with no exit is hidden.

## Cases first (commit A), then the change (commit B), then the response (commit C)
FIRST: the full `Kor.Operations.Framework.Tests` suite ONCE at 09f31815 with a trx logger (the base), alone. Commit A
alone, red at 09f31815 (say how many, which):
- pure: start with an uncommitted brief -> exit 2, nothing written; with a modified tracked brief -> exit 2; with a done
  row -> exit 2; a good start -> one event with the brief's repo/path/commit/blob and one Evidence line; exit with no
  start -> recorded, "no start recorded"; show lists RUNNING then exited with rc; show on a DB error -> exit 1, no list.
- live (rolled back, KorStandards): start + exit on an open row in one rolled-back unit -> two gate events and two
  Evidence lines read back, then nothing left after rollback (count 'lane-%' gate events and the row's Evidence length
  before and after your runs).
Then commit B. Never amend A. PLAIN `git commit` only; NEVER `git write-tree` / `commit-tree` / `update-ref`,
`--no-verify`, `-c core.hooksPath=...` or any way around a hook (record #146349). If a hook refuses, stop and report it.
Proofs: touched classes by filter, then the full suite ONCE alone at the end, compared by name with the base
(`kor testdiff` two-file mode).

## Write ONE response file
`docs/codex/CODEX-LANES-ON-BOARD-RESPONSE.md`, committed last: the verbs and exits, which login wrote what (and whether
event + Evidence are one unit), cases red/green by name, targeted + full-suite numbers + testdiff, the before/after DB
reads, rule 11, anything wrong in this brief. Say what launch.sh, launch-detached.ps1 (it wraps launch.sh; lane_row.py
:122 names it) and lane_row.py would call (exact lines) - the edit to them is a later step by the worker, not yours.
