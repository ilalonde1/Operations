# CODEX-RUN-OWNER-2 - round 2 (the plan's one fix round): no cost on ordinary calls, no fail-open, no orphan records

Written 28 Nov 2026 by the Framework coordinator (session 5151ee2a). Same worktree and branch as round 1
(`C:\VIsual Studio Projects\Operations-run-owner`, branch `run-owner`, HEAD 3c67ddb0). Read `CODEX-RUN-OWNER.md` and your own
`CODEX-RUN-OWNER-RESPONSE.md` first. Round 1 passed the coordinator's held-back case (20 Nov W8, session 5750502b: the built guard
names "owner session 5750502b ... it is your own run"; the live guard names nobody) and its suites (bash 310/310 re-run). Reviews
3922-3924 APPROVE with MINORs. It is NOT shipped, for the measured fault in item 1.

1. COST ON EVERY CALL (measured by the coordinator, real CIM, isolated LOCALAPPDATA, 5 calls each): a plain `git status` hook call
   takes 58 ms with no run record and **1,667 ms while one record exists** (live guard: 58 ms either way). Every Bash/PowerShell
   call in every session pays it for as long as any record lives (up to 24 h). Required: a call that is not a build/test/publish
   and whose session owns NO live record does no process query at all (read the record files only - their session ids - which is
   cheap). The overrun warning needs a process query only for the owner's own calls, and then at most once per run per 30 min
   (the warning cadence already exists - query no more often than it can warn). A build/test/publish call keeps today's query.
   Proof: the same timing on the built guard - ordinary call with another session's record present within 20 ms of the no-record
   median; state the owner-call cost too.
2. FAIL-OPEN ON STDERR (review 3923): `processes()` now treats ANY stderr text as an unavailable snapshot, and W8 then allows the
   build. Before, only an exception/failed run did. A harmless PowerShell warning must not switch off the busy-tree refusal:
   unavailable = non-zero exit, timeout, exception or unparseable stdout; stderr with a zero exit and parseable stdout is used.
   Case: stdout holds a busy testhost, stderr holds a warning line -> W8 still refuses.
3. ORPHAN RECORDS (review 3923): a build/test with no project path (a solution build from a repo root) gets a record that
   `run_targets` can never match or prune. Either target the tree root for it (so it matches any process in that tree) or do not
   write a record; say which and why. Case for each.
4. Leave `literal_build_paths` as is (its widening is intended); add ONE case of a command that sets an absolute `$var` path and
   builds from it in ANOTHER tree than cwd, showing W8 now checks that tree.
Cases first (red on 3c67ddb0), committed alone as `run owner round 2: cases (codex)`; then the change; then
`CODEX-RUN-OWNER-2-RESPONSE.md` with the timing table, the cases red-then-green, bash suite X of Y, and what is still not covered.
Same limits as round 1: no push, install, settings or hook change, database write, or touching another session's process; do
not delete `.run-owner-checks/` (the coordinator removes it at ship). The coordinator holds back further timing and replay cases.
