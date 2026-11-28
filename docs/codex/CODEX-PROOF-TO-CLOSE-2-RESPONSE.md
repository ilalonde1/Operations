# Proof to close, round two

The local implementation is built, but **the brief's DONE WHEN is not met and this is not ready to activate**. Declared scope, protected scope changes, mechanism binding, database expiry and Python close-time rehashing are implemented. The generic hook runner refuses the currently installed hooks because they lack its no-log/fixture protocol. No install is authorized. Development executions are evidence about the proposed code, not installed-hook proofs. The required installed three-guard demonstration and a complete real W3 board-close pair remain outstanding.

The same three worktrees were used. Nothing was pushed, installed, or changed in production settings. Three short DDL rehearsals rolled back; no proof event was retained. No new worktree was created. The first read-only `git status` did not have the requested command-local hook override; subsequent worktree commands and commits used `git -c core.hooksPath=`. No checkout/capture hook was invoked for that initial status.

Implementation commits: Operations **5f6cad21**, Framework **5111022**, Drafter **666249d2**. This response is committed separately, last.

Prior art: I searched the named `tools`, `docs/codex`, proof/record code and Drafter migration tooling. The existing IssueCheck process runner, role/whole decision functions, house migration probe and rehearsal wrapper were extended. The round-one response already identified broad scope, missing relevance, stale proofs and the privileged-account boundary; this work does not claim to have discovered those anew.

**Scope and calibration.** [The classification](CODEX-PROOF-TO-CLOSE-2-ROWKIND.md) contains all 258 open rows across all 10 owners at 2026-11-28T21:56:28Z: 129 work and 129 check. The migration embeds the same reviewed VALUES list; preparation checks exact agreement. Subject hashes prevent a changed obligation from inheriting a reviewed work classification. Changed/unlisted rows conservatively become check. Existing checks receive `legacy-unbound:<id>` until Ian authorizes their actual mechanism; these 129 checks are not automatically ready to close.

Calibration agreed on **42 of 43** historical rows. The sole disagreement was **2203**: What/DoneWhen described a viewer port and existing suite run, so the blind classification was work; round one's check judgment used closure Evidence mentioning six new tests. The brief disclosed 1195, 1197 and 2189, and introductory round-one prose mentioned 2205. The judgment table was withheld until classification, but this was not a fully concealed experiment.

`RowKind` is NOT NULL, constrained to check/work, with **no default**. New check rows must have a nonblank `Mechanism`. `kor_task issue` now requires `--kind`; check also requires `--mechanism`. Other SQL writers must supply these fields explicitly. Work rows close as before. Check done/dropped transitions require a relevant fresh proof, except a protected drop approval. Existing closed rows are grandfathered rather than retroactively reopened.

All three evasion controls were built:

| Control | Implementation | Evidence |
|---|---|---|
| Check to work needs protected approval | SQL trigger validates approval subject, old mechanism and exact target; old proof must be cleared | Unauthorized downgrade refused; authorized downgrade and subsequent work closure passed in rehearsal |
| Board flag, advisory only | `WORK ROWS THAT NAME A CHECK` for declared work with check-related words in What/DoneWhen | New board-render case failed before implementation and passes afterward |
| Commit review flag | `kor_review` adds `WORK ROW CHECK CHANGE` when a cited work row accompanies guard/hook/test/check/gate path changes | Mocked positive and ordinary-delivery negative cases failed before implementation and pass afterward |

The review flag reads messages in the supplied git-show text. Combined review ranges without those messages can miss the citation. Neither advisory is a semantic classifier. A task initially declared work can later grow check work, as 2203 illustrates.

**Replay protocol and receipt.** `kor prove` takes `--settings`, `--setting /hooks/<event>/<group>/hooks/<hook>`, `--guard`, `--fixture`, and equal nonempty `--bad`/`--good` moment lists. It reads the installed command from that settings entry, checks its matcher, and reconstructs `hook_event_name`, tool name/input, session, cwd and a transcript copy ending at the chosen line. Ambiguous multi-tool lines and sidechain moments refuse. Recorded tools themselves are never executed.

The process gets scratch TEMP/TMP/LOCALAPPDATA, `KOR_PROOF_REPLAY=1`, a fixture file and invalid nonempty database connection overrides. The proposed kor dispatch enters replay before live cache, DB, clock or logging paths. The proposed bash denial path and `guard_log.record` honor the no-log switch. Unsupported state refuses rather than falling through to a live hook. The adapter uses the existing IssueCheck runner; wiring runs in a scratch git copy, must pass with the selected command and fail when that exact hook entry is removed.

Supported profiles are deliberately limited:

| Profile | Fixture / restrictions | Observed development execution |
|---|---|---|
| `bash/rule-8` | Recorded process list, including GOOD; absent scratch build slot | Piped dotnet command denied; adding `set -o pipefail &&` allowed; process fixture `[]` |
| `coordinator-role` | Role, start folder, clock marker, explicitly empty live-check list; approval replay unsupported | Original `fa93ad77-7578-4f8b-a60b-b8ad6945c7b2` L4729 denied and unchanged L4639 handover edit allowed |
| `kor-whole/W3` inside `kor context --hook` | Compact settings, clock marker, recorded SQL-file contents when needed; live file-size reads refused | Real `e7287342-6067-4ac2-818a-e923a9744797` L3058 board close denied W3 and W1 |

Unknown guards, other commands, nonempty live DB checks, active coordinator approvals and unsupported state are refused. PreToolUse deny/allow and Stop block/empty allow are parsed; error/ask output cannot become allow. Stop dispatch is implemented but has no installed end-to-end proof. Fixtures are caller-supplied evidence, not authenticated historical snapshots; the clock marker is not a general virtual clock for arbitrary hooks.

The installed kor capability query returns usage instead of `kor-hook-replay/v1`; the installed bash script has its process-fixture support but lacks `KOR_PROOF_REPLAY`. The adapter therefore refuses them before invoking their hook path. I did not substitute the development executable and call it installed. The W3 candidate at L4172 has two tool calls, so the adapter refuses that ambiguous moment; no passing real W3 pair was established. The pipefail pair is synthetic. `development-replay.json` explicitly labels all executions DEVELOPMENT.

The v2 receipt contains row and subject hash, installed command/version/files, settings path/hash and JSON pointer, guard identity, full fixture, per-moment input/transcript/fixture hashes and output decisions, paired outcomes, and both wiring results. Its mechanism is the exact concatenation:

```text
<installed command> LF <absolute settings path>#<JSON pointer> LF <guard identity>
```

All three components must match the check row. `ProofStore` also rehashes before insertion. Persistence remains a protected `brain.Event` with Kind `gate`, Outcome `proof-pass`, Ref `proof:<row>` and JSON Detail; no new Event kind is introduced. Legacy role-only v1 receipts remain diagnostic and cannot be inserted as new close proofs.

**Relevance, freshness and lessons.** Migration 192 checks receipt row, obligation hash and exact mechanism, including command/settings-entry/guard consistency. Row 2240 rejects another row's proof, a same-row receipt naming the unrelated role mechanism, and an unapproved rename. An approved rename clears the old proof and requires a new one. Check deletion is refused as another escape route.

Every database close route, including raw SQL and proof-backed drops, rejects events older than 24 hours or dated in the future. Protected drop and scope approvals also expire after 24 hours: authority to perform a future transition should not remain reusable indefinitely. An already authorized downgrade does not revert when its approval ages. Lessons use the valid bound proof predicate, not the close-time freshness predicate, so an established lesson does not expire merely because a day passes.

`lane_row.report` and `kor_task.accept` rehash all receipt file entries and the settings immediately before their UPDATE. The latter does so after the acceptance judgment. Missing/changed files refuse closure. **Raw SQL with a proof under 24 hours old still skips the filesystem rehash.** The database cannot attest to local executable bytes. There is also a check/use interval between Python's rehash and the database update.

A lesson may describe a closed work row as context, but that state cannot satisfy `--check`. The replay command was rerun read-only: **0 of 523 live lessons pass; 61 of 61 recorded since 20 November refuse**. Schema is still absent in production. No existing lesson was edited. The SQL control independently confirmed that a closed work row does not satisfy the proof predicate.

**Cases and verification.** Evidence is under `C:\VIsual Studio Projects\_scratch\proof-to-close-2`.

| Cases-first commit / evidence | Red | Green |
|---|---|---|
| Operations `63ee4a75`, ten round-two C# cases | 10 failed on round-one implementation, `red/round2-red.trx` | Included in the 19 passing focused cases |
| Framework `f6fb40c`, five Python cases | 5 failed, `red-python.log` | 5 passed; all 8 proof-route tests passed in `python-final.log` |
| Operations `e99c0850`, frozen SQL cases | Rehearsal 1 fails at missing declared scope | Rehearsals 2/3 pass all 11 cases |
| Operations `90c2af07`, observed decision-format cases | 3 failed, `protocol-red.log` | All 3 pass in focused run |
| Existing proof and lane coverage | Not claimed as newly red | 6 previous proof cases plus 13 new C# cases pass; lane tests 10/10 |

The SQL red proves absence of the new schema boundary, **not an independent red run of each downstream behavior**. Four supplemental SQL controls were added after implementation, so their green result is not cases-first evidence. The existing wiring assertion now requires the exact `did not FAIL with the mechanism removed` refusal; it already passed on round one's implementation and is not counted as new red evidence. Thus the brief's requirement that every case be independently red then green is not fully satisfied.

The full Framework.Tests project ran **once**, Debug, unfiltered, in 5 min 34 s: **1,861 passed, 46 failed, 1,907 total**, no skipped cases. Round one had 1,848 passed / 46 failed / 1,894 total. Installed `kor testdiff` returned exit 0, **NO NEW FAILURES**: all 13 new cases pass, no baseline case is missing, and all 43 distinct failing names (46 theory results) also failed in round one. Files: `final/final.trx`, `final-suite.log`, `testdiff.log`. Neither run has a blame sequence, so testdiff cannot independently measure a started-but-unfinished case; both runs completed. A separate direct Python file-hash smoke check accepted unchanged files and refused a changed guard; this supplemental check is green-only evidence.

The live kor_task/kor_review standalone suites were not run because their documented behavior retains test rows and review records and, for kor_task, launches real judge sessions. The isolated proof-route tests use mocks. The original six private-transcript/installed-payload C# cases now carry `[Trait("Category", "Live")]`; use `--filter "Category!=Live"` for a portable unit run. xUnit does not automatically exclude that trait from an unfiltered suite. The required final run is unfiltered.

The overflow citation now uses TryParse and refuses plainly; NULL DoneWhen refuses rather than calling GetString; the duplicate source-path check is one OrdinalIgnoreCase comparison. The corrected aggregate installed hash from the actual round-one receipt is **442f3e2127c8bc97f0d0388f031507884a35b4a36be5f6094e5f5dfed07d8695**, 64 hex characters, installed version `1.0.0+404f8d1a735108f65aadf872cbc5c45f59f107dc`.

**Database rehearsals.** All used the house applier and one short transaction, with default rollback. The wrapper verifies the reviewed VALUES and frozen SQL case text before execution. It adapts the historical v1 role receipt into explicitly synthetic v2 SQL boundary input; this is not a new installed replay attestation. All synthetic rows/events/approvals are inside the rolled-back savepoint, including when Ian eventually applies the schema.

| Attempt | Start UTC, 28 Nov 2026 | Transaction ms | Whole call seconds | Result |
|---|---|---:|---:|---|
| 1 | 22:08:21.933119 | 639 | 1.254 | Expected red: no declared check/work scope; rollback |
| 2 | 22:12:19.924433 | 902 | 1.486 | 11 controls passed; rollback |
| 3 | 22:18:15.243358 | 974 | 1.569 | 11 frozen + 4 supplemental controls passed; rollback |

No fourth attempt was used. The house loader check reported zero refused rows. Read-back found RowKind and ProofEventId absent, zero retained `zz-proof2` events, and zero new GuardRefusal rows for the two replayed real sessions since 21:50 UTC. Each rehearsal reported zero open transactions after rollback; a fresh read-back connection also reported zero.

**Manual activation for Ian — deferred until the outstanding proof and writer-compatibility checks above are resolved.** Nothing below was applied. Paths and applier parameters were inspected on this machine; the new login identities do not yet exist and have not been operationally tested.

1. Establish a real identity boundary first. There is **no secret location on this PC demonstrated safe from the current Domain Admin Claude session**. Its existing sa DPAPI credential file is not such a boundary. The smallest real option is to run Claude under a nonadministrator account with no database administration rights and keep the proof runner and Ian's approval process under separate accounts it cannot access. While Claude remains Domain Admin, use a separate machine/account outside that administrator's control. Keep runner and approver secrets in those accounts' protected stores, injected into their own process environments as `KOR_PROOF_SQL` and `KOR_PROOF_APPROVAL_SQL`; never set them in Claude's environment, machine environment, repository or transcript. If the agent can edit the trusted runner's code, inject its process, or obtain sa, the SQL roles cannot prevent forgery. Restrict trusted code and approval input as well as passwords.

2. As sa in SSMS on `KOR-APP01\SQLEXPRESS`, open Security > Logins > New Login. Create SQL-authenticated `kor_proof_runner_login` and `kor_proof_approver_login`, with different generated passwords entered directly from the isolated protected stores. Keep password policy on; grant neither sysadmin nor db_owner. Do not map either to the ordinary board/brain login. Creating logins first is compatible with the migration, which creates the empty database roles itself.

3. Reconcile the open-row snapshot and every production row-creation caller. Each INSERT must supply RowKind, and check inserts must supply the mechanism. Obtain protected bindings for legacy checks during the controlled activation window. The current reviewed list relieves the 129 ordinary work rows; it does not provide bindings or replay profiles for every historical check. Reserve migration number 192; it is the pending file in this worktree. Stop board writers for the migration/install window.

4. Prepare the reviewed migration file without executing DDL. On this machine, the verified preparation command is:

   ```powershell
   & 'C:\VIsual Studio Projects\Operations-framework-method-review\tools\SqlQuery\rehearse_proof_to_close.ps1' -Receipt 'C:\VIsual Studio Projects\_scratch\proof-to-close\installed-proof.json' -PrepareOnly
   ```

   It produces `C:\VIsual Studio Projects\_scratch\proof-to-close-2\192-prepared-rollback.sql`. Its normalized receipt is only for SQL probes, all rolled back before schema commit. Inspect the generated file and the classification comparison; do not treat that receipt as a production proof.

5. **Apply the migration before installing the CLI.** Ian runs the house applier as sa using its existing protected migration credential route:

   ```powershell
   & 'C:\VIsual Studio Projects\KOR.Drafter-proof-to-close\db\tools\Invoke-KorSqlScript.ps1' -Path 'C:\VIsual Studio Projects\_scratch\proof-to-close-2\192-prepared-rollback.sql' -Database KorStandards -Confirm 'A CLOSURE IS PROVED BY A RUN'
   ```

   This is an APPLY command for Ian, not a command run in this session. Require `APPLIED`, zero open transactions and zero refused loader rows. Without the phrase the file rolls back. A changed schema, pre-existing roles, failed controls or the 1900 ms elapsed check refuse it. The elapsed check detects a slow execution after its operations; it is not a hard SQL execution deadline.

6. In SSMS as sa, map the two new logins only to their intended roles:

   ```sql
   USE KorStandards;
   CREATE USER kor_proof_runner_login FOR LOGIN kor_proof_runner_login;
   CREATE USER kor_proof_approver_login FOR LOGIN kor_proof_approver_login;
   ALTER ROLE kor_proof_runner ADD MEMBER kor_proof_runner_login;
   ALTER ROLE kor_proof_approver ADD MEMBER kor_proof_approver_login;
   ```

   These roles have SELECT/INSERT on Event and SELECT on Commitment; the protected Event constraint separates proof and approval insertion. Both are denied Event UPDATE/DELETE. Never add `opportunities_app` or `korbrain_app` to either role. The approver must verify Ian's actual approval; an editable transcript alone is not authenticated authority against an administrator.

7. Install the reviewed CLI using the existing `Operations-framework-method-review\tools\install-kor.ps1` after migration success. That inspected installer publishes and hash-checks the payload; it was not run here. Promote the reviewed Framework `guard_log.py`, `kor_review.py`, `lane_row.py`, `kor_task.py` and Operations `claude_bash_guard.py` to their corresponding production `tools` paths, preserving the existing settings commands. This is a coordinated deployment, not a settings edit. Verify installed `kor --proof-replay-capabilities` returns `kor-hook-replay/v1`, then establish the installed bad/good/wiring proofs before reopening check closures. Installing kor first would block every new lesson because `ProofStore.Lesson` requires the migration.

8. Read back as sa, then test under the actual least-privileged identities before resuming writers:

   ```sql
   USE KorStandards;
   SELECT name,is_nullable,default_object_id FROM sys.columns
   WHERE object_id=OBJECT_ID(N'oversight.Commitment')
     AND name IN(N'RowKind',N'Mechanism',N'ProofEventId',N'DropApprovalEventId',N'ScopeApprovalEventId');
   SELECT RowKind,State,COUNT(*) AS Rows FROM oversight.Commitment GROUP BY RowKind,State;
   SELECT Id,Owner,Mechanism FROM oversight.Commitment
   WHERE State NOT IN(N'done',N'dropped') AND RowKind=N'check' AND Mechanism LIKE N'legacy-unbound:%';
   SELECT r.name AS RoleName,m.name AS MemberName
   FROM sys.database_role_members rm JOIN sys.database_principals r ON r.principal_id=rm.role_principal_id
   JOIN sys.database_principals m ON m.principal_id=rm.member_principal_id
   WHERE r.name IN(N'kor_proof_runner',N'kor_proof_approver');
   SELECT name,is_disabled FROM sys.triggers WHERE name LIKE N'%Proof%';
   SELECT name,is_disabled,is_not_trusted FROM sys.check_constraints WHERE name LIKE N'%Proof%' OR name LIKE N'%RowKind%' OR name LIKE N'%Mechanism%';
   SELECT COUNT(*) AS RetainedProbeEvents FROM brain.Event WHERE Actor=N'zz-proof2';
   SELECT @@TRANCOUNT AS OpenTransactions;
   ```

   Expect RowKind nonnullable with default_object_id 0, the intended role membership only, enabled/trusted constraints, zero retained probe events and zero open transactions. Enumerate unresolved mechanism bindings rather than assuming none. Recheck the current ordinary logins cannot insert proof/approval events and that a real installed proof can close only its declared check. Those post-activation exercises have not been run here.

**Remaining coverage and same-class escape.** A work declaration can hide a guard change in a filename without guard/hook/test/check/gate words, or omit the row citation; both advisories can miss it and work closes without proof. Raw SQL can close against an under-24-hour receipt after installed code is removed. A matching declared mechanism does not prove that selected examples represent the row's whole obligation. Caller-supplied fixtures, editable transcripts and a privileged session remain trust boundaries. No generic installed proof event was issued for this change, and no board row was closed on these claims.
