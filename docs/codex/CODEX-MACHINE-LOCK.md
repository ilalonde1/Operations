# CODEX-MACHINE-LOCK - kor machine take / free / show over brain.MachineLock (board row 2092 job 2)

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Framework Worker 2, session 91f2ac3d, 1 Dec 2026; board row 2092's plan, approved through
the Framework Coordinator, record #147049). Every statement below is a claim: check each against the code and the
database before you rely on it.

Worktree: `C:\VIsual Studio Projects\Operations-machine-lock`, branch `machine-lock` at origin/develop 09f31815. Work
ONLY here. Commit here; do not push, do not install kor, do not change any `.claude/settings.json`, hook, git hook or any
file outside this worktree (the two KOR.Drafter scripts that will call these verbs are NOT yours). Database: SELECT
freely; writes only inside a rolled-back unit of work in tests (`BrainDb` rolled-back mode, as the baseline tests do) -
never leave a row, never take a machine for real.

Cost: 1 Codex run, about 40 min; reads only this worktree and KorStandards (rolled-back writes in tests).

## Why
Row 2092 (Ian 11 Nov 22:1x: "nothing ephemeral ... IN THE CODE AND DB"). The KOR-210 machine lock was one text file in a
Temp scratchpad on Ian's PC (KOR.Drafter `docs/one-tool/run-on-210/send-set.ps1:28`, `fetch-set.ps1:11`); read 1 Dec
20:10 it no longer exists, so send-set refuses every run, and no other machine could ever read it. Migration 195
(KOR.Drafter db/, applied 1 Dec 20:2x, record #147186) added `brain.MachineLock`: one row per machine (seeded KOR-210 and
KOR-302N, both free), Holder NULL = free, CHECK CK_MachineLock_Whole (a row is wholly free or wholly held: Holder,
HolderSession, Purpose, TakenAtUtc, TakenBy all NULL or all set and non-empty), korbrain_app has SELECT/INSERT/UPDATE and
no DELETE. Record #133929: freeing then re-sending lost the slot to another poller in the gap - a take must be ONE
statement. Read `db/195_AMachineIsHeldInTheDb.sql` on fs01 KOR.Drafter main line 86655b1d for the exact table.

## What exists - follow it, build nothing parallel
- The model to copy: `kor baseline` / `kor testrun` (item D): `Kor.Operations.Framework/Proof/ITestBaselineStore.cs`
  (an interface over the tables), `SqlTestBaselineStore.cs` (BrainDb SQL), `TestBaselineService.cs` (the rules),
  `Kor.Operations.Framework.Cli/Program.TestBaseline.cs` (the verb), tests `TestBaselineCases.cs` (pure, in-memory store)
  and `TestBaselineLiveTests.cs` (live, rolled back). Dispatch: `Program.cs` ~84 (`"baseline" => BaselineVerb(...)`); add
  `"machine"` to the --hook exclusion list at ~47 and to the error-text verbs at ~100, as baseline and testrun are.
- `BrainStore.Insert(e, db)` runs on the caller's `BrainDb` unit (`BrainDb.Use(db, ...)`, BrainEvents.cs ~100-110), so the
  take/free UPDATE and its event commit together - confirm it in a case.
- Events: `Capture/BrainEvents.cs` `BrainStore.Insert` on the caller's `BrainDb` (Kind "gate" is allowed; Outcome is
  clipped to 20 chars; Detail JSON is masked). Session: `BrainStore.CurrentSession()` (CLAUDE_CODE_SESSION_ID).

## Build
1. `IMachineLockStore` + `SqlMachineLockStore` + an in-memory one for tests, and `MachineLockService`, beside the baseline
   ones (namespace and folder as you judge fits - say why).
2. `kor machine take --machine M --holder H --purpose P [--wait-seconds N]`
   - ONE statement: `UPDATE brain.MachineLock SET Holder=@h, HolderSession=@s, Purpose=@p, TakenAtUtc=SYSDATETIMEOFFSET(),
     TakenBy=@by OUTPUT ... WHERE Machine=@m AND Holder IS NULL`. 1 row = taken: print `TAKEN: <M> by <H> for <P>` exit 0.
     0 rows: read the row; print `HELD: <M> by <H> (<session>) for <P> since <HH:mm> (<n> min)` exit 4 (send-set's own
     "held" exit code); an unknown machine: exit 2 `no machine <M> in brain.MachineLock`.
   - HolderSession = the current session; outside a session `terminal:<Environment.UserName>`. TakenBy =
     `Environment.UserName` (never empty - the CHECK refuses empty).
   - `--wait-seconds N`: retry the same one-statement take every 15 s until taken or N elapsed (then exit 4 as above). No
     free-then-take anywhere.
   - In the SAME unit of work as a successful take: one brain.Event Kind 'gate', Outcome 'machine-take', Ref `machine <M>`,
     Session, Detail JSON {machine, holder, purpose, session}. Commit both or neither.
3. `kor machine free --machine M (--purpose P | --session S) | --force --because "<20+ chars>"`
   - `UPDATE ... SET (all five) = NULL WHERE Machine=@m AND Purpose=@p` (or `HolderSession=@s`; with neither and no
     --force, refuse exit 2). 1 row: `FREED: <M>` exit 0 + event Outcome 'machine-free' (Detail: who held it, for what,
     forced false). 0 rows: `NOT FREED: <M> is <free | held by ... for ...>` exit 4, no event.
   - `--force --because`: frees whatever holds it, event Detail forced true + because + the holder it removed. Refuse a
     because shorter than 20 chars.
   - fetch-set.ps1 frees by the set it fetched (today it matches `* set $Tag since *`, fetch-set.ps1:36). The two scripts
     will both build ONE purpose string, `ETABS/SAFE run-on-210 set <Tag>`, so exact `--purpose` match is the key; say in
     the response if you see a better key in the scripts (read them, do not edit them).
4. `kor machine show [--machine M]`: one line per machine, `<M> FREE - <Runs>` or `<M> HELD by <H> (<session>) for <P>
   since <HH:mm> (<n> min) - <Runs>`; exit 0. Any DB error: exit 1 and say it - NEVER print FREE on an error.
5. Header comments on each new class: what it covers, what it does not, one same-class fault it would not catch (rule 11).
   At least: a run started on a machine by hand or by any script that does not call take is not stopped; a holder that dies
   keeps the machine until a --force free (no expiry - by design, say so); two hosts with skewed clocks only affect the
   printed minutes (the time is the DB's).

## Cases first (commit A), then the change (commit B), then the response (commit C)
FIRST: the full `Kor.Operations.Framework.Tests` suite ONCE at 09f31815 with a trx logger (the base), alone, nothing
else running. Commit A alone, red at 09f31815 (say how many and which):
- pure (in-memory store): take free -> TAKEN, exit 0, one event; take held -> HELD line, exit 4, no event, holder
  unchanged; free by matching purpose -> FREED + event; free by a wrong purpose -> NOT FREED exit 4, still held; free
  with neither key -> exit 2; force with a 10-char because -> refused; force with a reason -> freed, event says forced
  and names the removed holder; show on a DB error -> exit 1 and no "FREE"; --wait-seconds takes once freed (fake clock),
  and never frees anything itself.
- live (rolled back, KorStandards): take KOR-302N as the test session -> row wholly held, one 'gate'/'machine-take' event
  in the same unit; a second take on the SAME unit -> 0 rows, holder unchanged; free -> wholly free + 'machine-free' event;
  a take of a machine name not in the table -> exit 2. One live race case: two connections, A takes KOR-302N inside its
  open transaction, B's take with `SET LOCK_TIMEOUT 500` must NOT succeed while A is open - expect error 1222 (B's
  `WHERE Holder IS NULL` waits on A's row lock), and kor must report it as "not taken" (exit 4 or a clear lock-timeout
  line), never as taken; keep A open no more than ~2 s; both rolled back; prove no row and no event survive.
Then commit B. Never amend A. PLAIN `git commit` only; NEVER `git write-tree` / `commit-tree` / `update-ref`,
`--no-verify`, `-c core.hooksPath=...` or any way around a hook (record #146349). If a hook refuses, stop and report it.
Proofs: the touched classes by filter, then the full suite ONCE alone at the end, compared by name with the base
(`kor testdiff` two-file mode). Report any row left in KorStandards (there must be none: read brain.MachineLock - both
free - and count 'machine-%' gate events before and after your runs).

## Write ONE response file
`docs/codex/CODEX-MACHINE-LOCK-RESPONSE.md`, committed last: the verbs and their exits, the cases red/green by name,
targeted + full-suite numbers + testdiff, the before/after DB reads, rule 11 lines, anything wrong in this brief. Say
that send-set/fetch-set run on KOR-1001 (Ian's PC), so they call the installed `C:/KOR-Operations/kor/kor.exe` there -
the script change and the install are later steps, not yours.
