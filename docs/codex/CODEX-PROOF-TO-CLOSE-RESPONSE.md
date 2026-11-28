**Proof to close — 28 November 2026, Codex**

Implemented and rehearsed, **not activated**. The database gate refused all 43 historical text-only closes tested, refused forged receipts from ordinary application identities, and allowed a close using a receipt from the installed coordinator-role replay. The migration, new CLI and Python changes remain local and uninstalled. This is not a claim that production now prevents premature closure, nor that this work has earned a production proof event. No board row was permanently closed by this work.

Two substantial limits matter before activation. The replay adapter supports **coordinator-role only**; other mechanisms fail closed until they have an adapter with explicit per-moment outcomes. The default scope includes every row, causing **17 false positives among these 43 historical rows**. A separate protected runner/approval identity is also necessary: the current Domain Admin session can reach privileged credentials, so SQL permissions cannot make it unforgeable against this account.

**Commits and locations.** Cases were committed before implementation and were not amended. Operations started at `ef937c38`, three brief-only commits after `26fd271f`; the actual baseline suite and red cases also ran at `26fd271f` in `C:\VIsual Studio Projects\Operations-proof-base`.

| Repository / worktree | Branch / starting commit | Cases A | Implementation B |
|---|---|---|---|
| Operations-framework-method-review | framework-method-review / ef937c38 | f2b0d416 | 3b7d010c |
| Framework-proof-to-close | proof-to-close / fs01/main 737a6e4 | ddfdd77 | c1d7281 |
| KOR.Drafter-proof-to-close | proof-to-close / c06065cf | SQL cases are in Operations A | bde50784 |

All paths above are under `C:\VIsual Studio Projects`. This response is committed after those changes. There was no push, install, production settings edit, hook edit, or retained migration. Worktree creation did inadvertently invoke existing post-checkout capture hooks: **live audit events 69083, 69084 and 69085** were written, approximately 19:56:51–19:57:07 UTC. That violated the brief's no-live-write instruction. I disclosed it and left the audit intact. Later commits used command-local `core.hooksPath` pointing to an empty scratch directory; no persistent hook setting changed. All intentional proof/migration database writes were rolled back.

**The verb and its evidence.** `Program.Prove.cs`, `Proof/CloseProof.cs` and `Proof/ProofStore.cs` extend the existing CLI. Processes run through `IssueCheck.RealRunner`; the two wiring checks run through `IssueCheck.Run`. This reuses the existing runner, enrollment check and installed role replay rather than introducing another executable gate runner.

Example, using the actual transcript tested:

```powershell
$transcript = 'C:\Users\ilalonde\.claude\projects\C--VIsual-Studio-Projects-Framework\fa93ad77-7578-4f8b-a60b-b8ad6945c7b2.jsonl'
dotnet Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll prove --row 2240 --entry 'C:/KOR-Operations/kor/kor.exe role replay' --settings 'C:\VIsual Studio Projects\Framework\.claude\settings.json' --bad ($transcript + ':4729') --good ($transcript + ':4639') --dry-run
```

The development CLI orchestrates the proof; **the installed** `C:\KOR-Operations\kor\kor.exe` makes the replay decisions. Its recorded version was `kor 1.0.0+404f8d1a735108f65aadf872cbc5c45f59f107dc`. L4729, the coordinator's KOR-210 send, was REFUSED; L4639, its handover Edit, was ALLOWED. No recorded tool call is executed by replay. The exact wired hook form also passed: `C:/KOR-Operations/kor/kor.exe enforce --module "Framework" --hook`.

The entry must name that installed executable. Settings must be the real enrolled repository's settings, not a caller-created worktree copy. The matching PreToolUse hook must cover all six tools. Each moment must contain exactly one main-thread assistant tool call, with a real ID; a missing, ambiguous or unsupported replay result refuses the proof. The adapter parses explicit `L<number> REFUSE/ALLOW <tool>` results, never an absence of refusals or a caller-typed verdict. Repeat `--bad` and `--good` for multiple pairs; every pair must pass.

The default wiring check is `gate:kor enroll-check --dir {copy}`. A temporary clean Git repository contains the real settings and git hook shims. The installed check passed there. Removing the matching enforce hook in that copy, then committing the mutation so dirty-tree rejection cannot masquerade as evidence, made the same check fail: `missing PreToolUse (Bash|PowerShell|Write|Edit|MultiEdit|NotebookEdit) kor enforce --hook`. The real settings were untouched. A check passing both ways (`gate:dotnet --version`) was refused. Query wiring checks are refused because they cannot establish this filesystem counterfactual. The enrollment check is the demonstrated wiring adapter; arbitrary test/gate checks are not thereby certified.

The receipt hashes the transcript, selected lines, real settings, and all 46 active installed `.exe`/`.dll`/`.json` files, including the managed payload behind the apphost. Installed bytes and settings are checked again before success. The aggregate installed hash was `442f3e2127c8bc97f0d0388f031507884a35b4a36be5f5dfed07d8695`. The row subject is SHA-256 over UTF-16LE `Owner + U+001F + What + U+001F + DoneWhen`; it is checked again on insert and close.

A successful non-dry run writes **one** `brain.Event`, `Kind='gate'`, `Outcome='proof-pass'`, `Ref='proof:<row>'`. `gate` is already allowed by migration 171; this avoids rebuilding `CK_Event_Kind` under the Sch-M lock warned about in record #133158. The distinct outcome and JSON schema identify and protect proofs. The shape below abbreviates hashes and the installed-file dictionary; the saved real JSON contains full values and the full wiring output:

```json
{
  "schema": "kor-proof/v1", "row": 2240, "subject": "<row-subject-sha256>",
  "entry": "C:/KOR-Operations/kor/kor.exe role replay",
  "hookEntry": "C:/KOR-Operations/kor/kor.exe enforce --module \"Framework\" --hook",
  "mechanism": "coordinator-role",
  "settings": "C:\\VIsual Studio Projects\\Framework\\.claude\\settings.json",
  "settingsSha256": "<sha256>",
  "installedPath": "C:\\KOR-Operations\\kor\\kor.exe",
  "installedVersion": "kor 1.0.0+404f8d1a735108f65aadf872cbc5c45f59f107dc",
  "installedSha256": "<aggregate-sha256>", "installedFiles": { "kor.dll": "<sha256>", "...": "..." },
  "pairs": [{
    "badMoment": { "path": "<transcript>", "line": 4729, "sha256": "<file-sha256>", "lineSha256": "<sha256>", "tool": "PowerShell", "callId": "toolu_01URf84hFRkJ8Hthwy4VTXVc" },
    "goodMoment": { "path": "<transcript>", "line": 4639, "sha256": "<file-sha256>", "lineSha256": "<sha256>", "tool": "Edit", "callId": "toolu_017JA346EXgs9uaSWhLUmebB" },
    "bad": "refused", "good": "allowed"
  }],
  "wiring": {
    "check": "gate:kor enroll-check --dir {copy}", "installed": "pass", "removed": "fail",
    "installedResult": { "outcome": "pass", "repo": "Framework", "commit": "<temp-commit>", "detail": "exit 0 ...", "total": null },
    "removedResult": { "outcome": "fail", "repo": "Framework", "commit": "<temp-commit>", "detail": "exit 1 ... missing PreToolUse ...", "total": null },
    "beforeSha256": "<real-settings-sha256>", "afterSha256": "<different-sha256>",
    "removedCommand": "C:/KOR-Operations/kor/kor.exe enforce --module \"Framework\" --hook"
  }
}
```

`--dry-run` prints `NOT RECORDED (dry run; cannot close a row)`. Normal persistence requires `KOR_PROOF_SQL`, a separate protected identity. No such identity or credential was provisioned by this work. Neither ordinary board nor brain credentials can insert a protected receipt, even by copying valid JSON. Receipt updates/deletes are refused. The rehearsal tested those permissions by impersonating the real ordinary database users, not by assuming that an sa refusal proves their access.

**Database enforcement and approvals.** Migration 192 adds `ProofRequired`, `ProofEventId`, `DropApprovalEventId` and `ScopeApprovalEventId`. INSERT constraints and INSTEAD OF UPDATE/DELETE triggers cover lane_row, kor_task, raw SQL, closed inserts, mixed multirow updates, reopening and dropping. `done` needs a passing receipt for the exact row and subject; `dropped` needs that receipt or protected Ian approval. In-scope deletion is refused too. Existing closed rows are grandfathered only if their state, subject, scope and receipt references stay unchanged; the migration does not rewrite history. A reopen followed by a close requires proof.

`lane_row.py report --state done --proof <event-id>` and `kor_task.py accept ... --proof <event-id>` carry the ID in the same UPDATE as the state. `lane_row.py report --state dropped --drop-approval <event-id>` carries a drop approval. Both print database refusals plainly. The database remains decisive when either tool is bypassed.

`kor prove approve --row N --action drop --approval <transcript>:<line>` accepts only the exact standalone typed user message `IAN-APPROVED-DROP N`. `--action scope` instead requires `IAN-APPROVED-PROOF-EXEMPT N`. Assistant text, tool results and sidechains are refused. Approval events use schema `kor-proof-approval/v1`, include the row subject, action, token, transcript path/line/hash and have outcomes `proof-drop-approved` or `proof-scope-approved`. The separate `KOR_PROOF_APPROVAL_SQL` identity is required. Ordinary SQL cannot mint either approval; changing the row's work invalidates it. No real approval was sought or fabricated: synthetic typed-message fixtures were used only in the rolled-back database probes. A local JSON file alone cannot prove that Ian authored it; the separate trusted approval identity is the authority.

The first rehearsal exposed an actual defect: an AFTER trigger threw the right refusal while leaving the invalid write in the caller's still-committable transaction. Read-back caught it. The final implementation rejects INSERT with constraints and intercepts UPDATE/DELETE **before writing**. Every refusal probe checks both the error and unchanged row state, including mixed valid/invalid batches. The explicit trigger column projections have schema-count preconditions so future columns cannot silently be lost by applying this migration to an unexpected schema.

**Rehearsal, not application.** I read migrations 163/167 and record #133158, reused `migration.usp_MigrationProbe` (177), house lint and `db/tools/Invoke-KorSqlScript.ps1`. LocalDB was not used. Next migration number was 192 after searching all local refs: 187–191 already exist even though the chosen Drafter checkout's visible directory ends earlier. The new `tools/SqlQuery/rehearse_proof_to_close.ps1` runs the focused cases, installed replay and lint, fills the proof JSON in a scratch copy, then invokes the existing house runner without an apply phrase. `-PrepareOnly` prepares without touching the database. There is no apply switch in this wrapper.

Each live DDL attempt used one transaction, a 2-second lock timeout and low deadlock priority. Times are UTC, 28 November:

| Started | Measured duration | Result |
|---|---|---|
| 20:14:04.3315880 | 1.027 s whole call; failed transaction duration not separately captured | AFTER-trigger defect found; rollback |
| 20:17:14.4969048 | 994 ms transaction; 1.717 s whole call | 22 controls passed; rollback |
| 20:24:49.0374006 | 1,239 ms transaction; 1.922 s whole call | 43 historical closes + 30 controls passed; rollback |
| 20:27:28.4306010 | 1,200 ms transaction; 1.933 s whole call | Final migration, production-command entry: 43 + 30 passed; rollback |

The final read-back showed 617 board rows and 867 total lesson rows unchanged, zero open transactions, and no retained ProofEventId column. The house wrapper's generic `applied 3 batch(es)` line describes batch execution: SQL explicitly printed `ROLLED BACK: no migration retained`. No test receipt ID remains usable. Controls include both frozen A SQL statements, the actual lane_row UPDATE shape, direct done/drop, absent/wrong-row/stale proofs, closed INSERT, scope bypass, proof tampering/deletion, forged ordinary-user receipts/approvals, malformed/null/empty pairs, incorrect outcomes, same wiring hashes, changed subjects, a valid close, proof-backed lesson lookup, mixed-row atomicity, protected drop and protected scope exemption.

The positive test used the real role receipt bound to row 2240, temporarily reopened that actual row and closed it with the receipt, then rolled everything back. This proves the **mechanics** of binding and closure. Coordinator-role does not fix row 2240's worktree-module bug; therefore this positive test is also a concrete example of the semantic relevance hole discussed below. It is not evidence that row 2240's own DoneWhen was satisfied.

**Scope and the historical close audit.** Every new/open row defaults to `ProofRequired=1`. A session cannot turn it off by changing Owner/What, omitting keywords at creation, setting the bit directly or changing the subject in the closing UPDATE. Only a protected Ian scope approval for that exact subject allows `ProofRequired=0`. This avoids a word classifier's false negatives but imposes approval work on ordinary tasks. It is intentionally conservative, not an accurate automatic classifier.

Snapshot: **2026-11-28T20:08:31.421623Z**, UTC cutoff `2026-11-20T00:00:00Z`, query `State='done' AND ClosedAtUtc >= cutoff`. There were 43 rows: the earlier 38 plus five closed on 28 November UTC (1262, 1311, 2206, 2219, 2450). Each was actually reopened and its proofless close attempted as `opportunities_app` under a savepoint inside the final rehearsal; all 43 were refused and left open within that savepoint, then restored by rollback. The table judges the scope against the recorded What/DoneWhen and closure evidence, not whether every historical deliverable was correct. Running an existing check is distinguished from building/changing one. Mixed tasks that add tests count as in scope. Row 2205's committed dead-file manifest at `5cab9b24` includes test/check removals, so it counts as changing checks.

| Row | Work | Would refuse? | Scope judgment |
|---|---|---|---|
| 9 | Foreign staged paths | Yes | Appropriate: Builds a pre-commit refusal. |
| 102 | Cover-sheet reading order | Yes | False positive: Layout/data and a visual acceptance run; no new check required. |
| 109 | Reproducible cover layouts | Yes | Appropriate: Requires a hash mismatch to stop drafting. |
| 114 | Slow PlanarRings suite | Yes | Appropriate: Changes test classification/default execution; closed on the Slow-trait branch. |
| 116 | Footing gates read Revit | Yes | Appropriate: Changes measurement gates and requires planted faults. |
| 125 | Slab loss/excess gate | Yes | Appropriate: Changes geometric refusal conditions. |
| 126 | Balcony candidate accounting | Yes | Appropriate: Adds acceptance/rejection checks and counterexamples. |
| 127 | Frame and denominator | Yes | Appropriate: Changes source/coverage checks and empty-report refusal. |
| 1195 | Observe NetworkOps session start | Yes | False positive: Confirms an already-wired hook; no hook change owed by this row. |
| 1197 | Observe Inspections session start | Yes | False positive: Confirms an already-wired hook; five-question evidence is separate. |
| 1250 | Plot fixture failures | Yes | False positive: Closed on recording the existing failure cause, not constructing a new check. |
| 1262 (28 Nov) | Delete archived preparation folder | Yes | False positive: Backup/deletion work; a new proof guard is unrelated to its completion. |
| 1310 | Second-reader claim gate | Yes | Appropriate: Builds a refusal before diagnosis/done claims. |
| 1311 (28 Nov) | Read-before-acting plan gate | Yes | Appropriate: Builds a database constraint and expensive-step enforcement. |
| 1570 | Peace River go/no-go | Yes | False positive: A business decision, not check construction. |
| 1571 | Missing pursuit documents | Yes | False positive: Acquires three documents; no check change. |
| 1934 | 31218 full package | Yes | False positive: Runs and delivers a package through existing gates. |
| 1964 | Convergence plan acceptance | Yes | False positive: Final close accepts the plan; implementation remains on row 1392. |
| 1982 | 01819 package to Ian | Yes | False positive: Package delivery, not construction of its gates. |
| 2008 | 31218 roof edge correction | Yes | False positive: Corrects model geometry and inspects it; no new check in the obligation. |
| 2014 | 31218 incremental rerun | Yes | False positive: Executes existing gates and delivers a rerun. |
| 2022 | JM-facing package cleanup | Yes | False positive: Corrects documents/counts; existing package gates are evidence, not new work. |
| 2039 | Sheet visibility gate | Yes | Appropriate: Wires sheet_audit and tests a hidden wall. |
| 2055 | Replay harness C# port | Yes | Appropriate: Changes executable proof/diff checks and adds tests. |
| 2091 | Guard scoring/widening | Yes | Appropriate: Requires guard changes or retirement after real replay. |
| 2129 | KOR-210 run entry | Yes | Appropriate: Builds hash/precheck enforcement before launch. |
| 2134 | Package audit gate | Yes | Appropriate: Builds a manifest-bound promotion refusal. |
| 2135 | Look-of-that-set gate | Yes | Appropriate: Builds page/manifest-bound handoff refusal. |
| 2139 | Whole-source ledger gate | Yes | Appropriate: Builds W1-W4 refusals and wires them into hooks. |
| 2188 | Limited OS account | Yes | Appropriate: Changes the guard boundary and requires OS refusal of guard edits. |
| 2189 | IanBrain selftest failure | Yes | False positive: Closed by rerunning existing tests on Claude 2.1.332: 46/46; no check change shown. |
| 2195 | FS01 review gate | Yes | Appropriate: Builds server pre-receive enforcement. |
| 2200 | Model/read gates port | Yes | Appropriate: Ports 21 gates and tests. |
| 2203 | Viewer port | Yes | Appropriate: Closure evidence includes six new xUnit tests and a planted-fault proof. |
| 2205 | Dead tools and owner handoff | Yes | Appropriate: Includes retiring tests/checks (readme_count_test, opt_closure_shadow_test, database checks). |
| 2206 (28 Nov) | Copies check port | Yes | Appropriate: Changes session-start copy checks and six tests. |
| 2208 | Bridge hang resend fix | Yes | Appropriate: Explicitly requires a new red-first regression test. |
| 2219 (28 Nov) | Map the 15 issues | Yes | False positive: Read-only mapping/report; explicitly forbids building from this row. |
| 2240 | Worktree module resolution | Yes | Appropriate: Requires a new red-first worktree regression test. |
| 2241 | Port drift check | Yes | Appropriate: Builds an executable drift gate over all ports. |
| 2248 | Accepted Step 5 control | Yes | False positive: Demonstrates existing run/release gates; final approval changes delivery scope, not a check. |
| 2250 | Slab edge MATCH grading | Yes | Appropriate: Changes a comparator threshold and adds a red test. |
| 2450 (28 Nov) | Codex scratch cleanup | Yes | False positive: Deletes/moves audit inputs; no guard/check construction. |

The scope judgments are **26 appropriate, 17 false positives, zero false negatives** in this set (24/14/0 for the original 38). False negatives remain possible after a mistaken or compromised Ian exemption, or when work is performed without a board row. No semantic classifier is claimed. In particular a Framework owner alone does not make a delivery or decision task into check construction.

**Lessons.** `kor record --kind lesson --check proof:<id>` now requires a protected passing proof; `--check row:<id>` requires State=done and its valid proof. The canonical saved citation is the proof ID, so it can be replayed. An open/doing/blocked row, closed row without proof, arbitrary check ID, or bare path refuses the lesson. This does not assert that a cited file is broken; it asserts that its presence is not proof of enforcement. Existing lessons were not rewritten, retired or relabeled. Source/marker tests that are unrelated to lesson acceptance now use findings; the acceptance tests were updated to the stricter rule.

The read-only command `kor prove replay-lessons --since 2026-11-20T00:00:00Z` ran the same predicate used by record: **0 of 523 live lessons pass; 61 of 61 recent lessons would be refused**. Live means `RetiredAtUtc IS NULL AND Status IN ('current','stale')`; recent includes every lesson regardless of current status. Some names say 19 November because their UTC creation is already 20 November. No proof schema exists live today; row references therefore fail closed. The rolled-back rehearsal additionally checked proof acceptance after installing the schema, so this count is not being substituted for the positive acceptance test.

Each refusal below is appropriate under the requested lesson rule. Files/tests may be useful candidates for a future proof; generic review tooling is not automatically evidence for each specific claim. The table preserves each actual citation and gives its individual judgment. These are evidence judgments, not a claim to have independently rerun all the cited product checks.

| Lesson | Name | Actual CHECK citation | Would refuse / judgment |
|---|---|---|---|
| 134757 | python-all-users-over-per-user-same-version-19-nov | board row 2188 (done) | Yes — Closed OS-account row has no proof of the Python installer rule. |
| 134882 | grant-on-the-git-parent-reaches-personal-repos-19-nov | board row 2195 (done) | Yes — Closed server-gate row has no proof for this ACL inheritance lesson. |
| 134887 | file-locks-wear-when-files-are-replaced-19-nov | Framework:tools/guard_locks_test.py | Yes — Lock test file is a candidate; no installed refusal/removal control cited. |
| 134890 | fs01-git-folder-only-through-git-19-nov | board row 2195 (done) | Yes — Closed row without proof cannot attest direct-share-write refusal. |
| 134923 | no-system-installs-without-ians-word-19-nov | board row 2196 (open) | Yes — Open row is an outstanding installation-policy promise. |
| 134927 | lanes-launch-only-after-preflight-19-nov | KOR.Drafter-portmerge:src/KOR.Drafter.Pipeline/Preflight/PreflightCommand.cs | Yes — Preflight implementation path does not demonstrate a refused launch. |
| 134930 | plan-review-settle-reads-section-1-only-19-nov | Framework:tools/plan_review_guard_test.py | Yes — Test filename does not establish the section-one parsing behavior in production. |
| 134931 | a-test-total-is-counted-not-typed-19-nov | Framework:tools/plan_review_guard_test.py | Yes — Same test path is not a run proving typed totals are refused. |
| 135080 | python-print-inner-newline-is-crlf | KOR.Drafter-etabs:Kor.Operations.EngineeringTools.TakeoffCli/Verbs/PortProofE2kPassesVerb.cs | Yes — Port-proof code path does not supply an observed newline counterexample. |
| 135084 | review-cap-split-fixtures | Framework:tools/kor_review.py | Yes — Review tool path does not demonstrate this fixture-size boundary. |
| 135248 | push-needs-claude-session-trailer-19-nov | Framework:tools/kor_review.py | Yes — Review tool existence does not prove trailer enforcement on the push route. |
| 135489 | pymupdf-redact-fill-none-adds-no-path-19-nov | KOR.Drafter-geometry-gates:Kor.Operations.EngineeringTools.Pdf.Tests/PlotDimTextParityTests.cs | Yes — Parity test path may cover redaction; no proof run is cited. |
| 135490 | python-dash-I-drops-script-dir-19-nov | KOR.Drafter-geometry-gates:Kor.Operations.EngineeringTools.Pdf.Tests/PlotDimTextParityTests.cs | Yes — PDF parity filename does not by itself prove isolated Python import behavior. |
| 135491 | seam-empty-stroke-vs-none-19-nov | board row 2201 (doing) | Yes — Doing row is unfinished work on the empty-stroke seam. |
| 135526 | mupdf-in-takeoff-strips-sqlclient-runtime-20-nov | KOR.Drafter-markup-intake:Directory.Build.targets | Yes — Build-target file is configuration, not a runtime proof of the dependency rule. |
| 135527 | parity-tests-collide-in-parallel-20-nov | KOR.Drafter-markup-intake:Kor.Operations.EngineeringTools.Pdf.Tests/ParityHarness.cs | Yes — Harness source does not prove concurrent invocations stay isolated. |
| 135528 | replay-frozen-root-wrote-live-work-20-nov | KOR.Drafter-markup-intake:Kor.Operations.EngineeringTools.Pdf.Tests/ReplayNeverTouchesLiveWorkTests.cs | Yes — A relevant no-live-write test is named, but no installed proof is cited. |
| 135529 | review-cap-split-fixture-commit-20-nov | board row 1997 (done) | Yes — Closed review-cap row still has no proof event. |
| 135651 | parity-proof-must-refuse-a-crash | KOR.Drafter-plan:Kor.Operations.EngineeringTools.TakeoffCli/Verbs/PortProofGatesVerb.cs | Yes — Proof-verb source does not demonstrate a crash being refused. |
| 135653 | jsonvalue-loses-int-float-use-pyjson-20-nov | KOR.Drafter-catalogue:Kor.Operations.EngineeringTools.Core.Tests/StandardDetails/CatalogueStagesTests.cs | Yes — Catalogue test path supplies no observed numeric-type failure/pass pair. |
| 135654 | headless-commits-need-session-trailer-and-review-cap-20-nov | Framework:tools/kor_review.py | Yes — Generic review source is not a proof for both trailer and size limits. |
| 135655 | stage-proof-crash-both-sides-gap-20-nov | board row 2199 (doing) | Yes — Doing row explicitly tracks an unresolved shared-crash gap. |
| 135659 | short-8dot3-temp-breaks-realpath-checks-20-nov | KOR.Drafter-quantities:Kor.Operations.EngineeringTools.TakeoffCli/Verbs/PortProofPackageVerb.cs | Yes — Package proof implementation has no cited 8.3-path run. |
| 135662 | numpy-minmax-ties-keep-later | KOR.Drafter-viewer:Kor.Operations.EngineeringTools.TakeoffCli/Verbs/PortProofViewerVerb.cs | Yes — Viewer proof implementation has no cited tie-order run. |
| 135667 | python-test-red-at-oracle-port-held-20-nov | KOR.Drafter-geometry-gates:Kor.Operations.EngineeringTools.Pdf.Tests/PlotDraftingChecksCloudShapeTests.cs | Yes — Relevant cloud-shape tests are named, not shown exercising installed behavior. |
| 135673 | pdf-tests-private-temp-20-nov | board row 2243 (doing) | Yes — Doing row is a promise to fix private temporary folders. |
| 135676 | port-proven-at-old-python-sha-drifts-20-nov | board row 2241 (done) | Yes — Closed drift-check row has no proof; its status alone is insufficient. |
| 135682 | replay-differential-must-read-stage-logs-for-env | KOR.Drafter-comparison:Kor.Operations.EngineeringTools.Core.Tests/Engine/AReplayRunsAsTheBashHarnessDidTests.cs | Yes — Replay test source is not a receipt for environment/log handling. |
| 135683 | inheritable-handle-leaks-to-parallel-process-start | KOR.Drafter-comparison:Kor.Operations.EngineeringTools.Core.Tests/Engine/AReplayRunsAsTheBashHarnessDidTests.cs | Yes — Same test source supplies no installed handle-inheritance counterexample. |
| 135684 | big-evidence-file-cuts-code-from-review | board row 2243 (doing) | Yes — Doing row cannot prove that large evidence files leave code visible to review. |
| 135688 | shared-crash-needs-both-locations-20-nov | KOR.Drafter-catalogue:Kor.Operations.EngineeringTools.Core.Tests/StandardDetails/StageProofCrashTests.cs | Yes — Shared-crash test filename is plausible but unproved by a receipt. |
| 135692 | crash-harness-holes-differ-per-proof-20-nov | KOR.Drafter-integration:Kor.Operations.EngineeringTools.Core.Tests/PortProof/PortProofCrashTests.cs | Yes — Crash-harness test filename is plausible but unproved by a receipt. |
| 135697 | mupdf-pixmap-samples-copies-per-read-20-nov | KOR.Drafter-quantities:Kor.Operations.EngineeringTools.TakeoffCli/Verbs/PortProofPackagePdfsVerb.cs | Yes — PDF proof implementation supplies no measured/refused repeated-copy case. |
| 135701 | seeded-fault-can-break-the-reporter-20-nov | KOR.Drafter-drafted-set:Kor.Operations.EngineeringTools.TakeoffCli/Verbs/PortProofSettleVerb.cs | Yes — Settle implementation alone cannot show a broken reporter is refused. |
| 135702 | python-max-over-set-needs-cpython-set-order | KOR.Drafter-viewer:Kor.Operations.EngineeringTools.Core.Tests/Viewer/ArchEnvelopeTests.cs | Yes — Envelope test path supplies no installed set-order proof. |
| 135706 | a-checks-own-evidence-can-feed-the-check-20-nov | KOR.Drafter-integration:src/KOR.Drafter.Pipeline.Tests/PortDriftTests.cs | Yes — PortDriftTests is a candidate; self-feeding evidence was not proven here. |
| 135707 | git-log-since-sha-counts-a-deletion-as-drift-20-nov | KOR.Drafter-integration:src/KOR.Drafter.Pipeline.Tests/PortDriftTests.cs | Yes — Same path is not a run proving deletion is distinguished from drift. |
| 135710 | shapely-rect-capture-wrap-oriented-envelope-scalar-20-nov | KOR.Drafter-geometry-gates:Kor.Operations.EngineeringTools.Pdf.Tests/PlotDraftingChecksParityTests.cs | Yes — Parity test filename supplies no installed oriented-envelope proof. |
| 135712 | kor-review-reads-was-red-as-red-claim-20-nov | Framework:tools/kor_review.py | Yes — Review tool path cannot certify correct interpretation of the red claim. |
| 135716 | prove-store-script-by-piping-its-transport-20-nov | KOR.Drafter-catalogue:Kor.Operations.EngineeringTools.TakeoffCli/Verbs/PortProofStandardsStageVerb.Place.cs | Yes — Transport implementation needs an actual pipe/transport proof. |
| 135718 | proof-work-folder-claimed-not-deleted-20-nov | KOR.Drafter-catalogue:Kor.Operations.EngineeringTools.TakeoffCli/Verbs/PortProofStandardsStageVerb.cs | Yes — Proof implementation path does not show its temporary folder was removed. |
| 135721 | port-merges-conflict-in-shared-dispatch-and-seam-20-nov | board row 2244 (doing) | Yes — Doing integration row has no completed proof of conflict prevention. |
| 135722 | lead-loop-must-list-every-exit-20-nov | Framework:lanes/2026-11-19/lead-d0/tick.ps1 | Yes — Loop script path does not demonstrate coverage of every exit. |
| 135739 | triage-settles-before-asking-ian-20-nov | Framework:docs/board-triage-2026-11-20/BRIEF.md | Yes — A prose brief is not an executable check; retain as a finding until proved. |
| 135741 | safeopencheck-publish-needs-singlefile-analyzer-off-20-nov | KOR.Drafter-step5:docs/one-tool/run-on-210/install-runner.ps1 | Yes — Installer script path does not prove the published application runs. |
| 135747 | grant-only-the-folder-needed-never-a-parent-20-nov | board row 1975 (doing) | Yes — Doing permissions row is unfinished; no refusal proof. |
| 135749 | korstandards-migration-via-oq-not-sqlcmd-windows-auth-20-nov | board row 1212 (done) | Yes — Closed migration-route row has no proof event for the connection rule. |
| 135751 | worktree-prune-drops-unreadable-worktrees-20-nov | board row 1975 (doing) | Yes — Doing permissions row cannot attest safe pruning of unreadable worktrees. |
| 135770 | a-flagged-check-result-is-never-explained-away-20-nov | board row 2251 (open) | Yes — Open row is a promise to prevent explaining away flagged results. |
| 138092 | codex-brief-says-proofs-one-at-a-time-22-nov | board row 1933 (blocked) | Yes — Blocked row supplies no enforcement of sequential proof execution. |
| 138097 | handover-complete-is-checked-not-said-23-nov | board row 1560 (open) | Yes — Open handover row supplies no completion check. |
| 138098 | premature-time-passed-handover-commit-23-nov | board row 2044 (open) | Yes — Open row supplies no proof against invented elapsed time. |
| 138343 | python-c-windows-path-passed-rule-7-guard-23-nov | board row 2044 (open) | Yes — Open row supplies no proof that the Python-path escape is closed. |
| 138344 | coordinator-did-worker-work-23-nov | board row 1936 (open) | Yes — Open row supplies no proved coordinator/worker boundary. |
| 140367 | ians-go-covers-the-whole-item-24-nov | board row 2138 (open) | Yes — Open row 2138 is the named real bad lesson accepted by the old code. |
| 140389 | read-deltek-columns-before-adding-a-filter-27-nov | board row 2416 (open) | Yes — Open row is a column-inspection promise, not a working check. |
| 140392 | proposed-a-lower-context-stop-again-27-nov | board row 2096 (open) | Yes — Open row 2096 is the other named real bad lesson accepted by old code. |
| 140535 | wpf-panel-width-cannot-prove-no-clipping-27-nov | agent-ad2889a4528962e67:Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/ProjectFinancialDetailWindowRenderTests.cs | Yes — Render tests are a candidate for clipping checks; bare worktree path is insufficient. |
| 140536 | read-the-rows-donewhen-before-acting-on-it-28-nov | board row 1262 (done) | Yes — Closed deletion row is not a check enforcing future DoneWhen reading. |
| 140668 | report-claims-checked-by-review-not-by-me-28-nov | Framework:tools/kor_review.py | Yes — Generic review tooling is not a receipt validating every report claim. |
| 140671 | repo-scan-tests-must-skip-worktrees-28-nov | agent-ad2889a4528962e67:Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/InspectionAllowanceRulesTests.cs | Yes — Named repository-scan tests supply no installed worktree-skip proof. |

**Cases first, red/green and final suite.** A contains `ProofToCloseCasesTests.cs`, the two rollback-only SQL close cases, and Framework's `proof_to_close_test.py`. A was not edited or amended after implementation.

| Gate | Before | After |
|---|---|---|
| C# A cases on actual 26fd271f | 5 fail / 6; 1 already passes | 6 / 6 pass |
| SQL A done/drop without proof | 0 / 2 refused; red assertion | 2 / 2 refused; unchanged state verified |
| Python close-route A cases on Framework fs01/main | 3 errors / 3 (missing proof argument) | 3 / 3 pass |
| Existing lane_row regression cases | Not changed | 10 / 10 pass |
| Focused C# ProofToClose + K4 | Old lesson semantics intentionally superseded | 27 / 27 pass |
| Debug CLI build | — | 0 warnings, 0 errors |
| House migration lint | — | Pass |
| Full Framework suite at 26fd271f | 1,842 pass / 46 fail / 1,888 total, about 6m26s | — |
| Full Framework suite at 3b7d010c, once at end | — | 1,848 pass / 46 fail / 1,894 total, 5m37s |

The A case `ACheckPassingWithAndWithoutMechanismCannotProveIt` **was not an independent red gate**: the old unknown-command usage happened to contain "wiring", satisfying its weak text assertion. It is preserved unchanged and not counted as evidence of pre-fix discrimination. The other five failed at baseline. The real installed/removed enrollment outcomes and final receipt supply the stronger wiring evidence. Intermediate implementation failures included CRLF outcome parsing and dirty temporary Git state; both were fixed before the final run.

`kor testdiff <baseline/base.trx> <final/final.trx>`: **NO NEW FAILURES**. All 43 failing names (46 results because of theories) also fail at baseline; six added results/names all pass; zero baseline tests are missing. Both completed runs define and report every test. Hung cases are **not measured** by testdiff because no blame sequence was supplied. No solution build/test ran. The existing kor_task integration harness was not invoked because it commits live rows and launches external Claude judges; its adapter is covered by the new mocked Python cases and the real database enforcement rehearsal instead.

**Guard retirement and rule 11.** A replacement's board close can use this same proof event. There is no new guard-retirement command or enforcement path: deleting a hook/code file or retiring a `brain.Check` does not necessarily pass through a board close, and intercepting all those actions would require a separate path. This change consequently does not prevent an old guard being removed first. The brief explicitly made building that part conditional on fitting the same mechanism.

Covered: observed installed role replay outcomes; enrollment wiring that fails after actual hook removal; ordinary-login proof/approval forgery; row and subject binding; every SQL state-change route; dropping and in-scope deletion; proofless lesson citations. The cases include the actual bad lesson references 2138/2096, the historical row-2240 close shape and the real fa93ad77 moments.

Not covered: whether selected examples represent the row's actual fault or the entire fault class; whether an editable transcript is authentic; non-role mechanisms; whether the installed hook is invoked by every client; later removal/change of installed code after a proof; production activation; correctness of all historical deliverables; privileged administrators. The receipt has hashes and version but no expiry or close-time revalidation of the installed bytes. No corpus-wide semantic judgment was delegated to the builder's assertions.

**A determined session can still get the wrong work closed:** ask the trusted runner to prove the unrelated coordinator-role pair against a row for a broken worktree-module check. The current code binds that real run to the row's subject but does not judge relevance; the positive row-2240 rehearsal demonstrates this hole. It can also obtain a valid proof, remove the mechanism afterwards and close using the still-valid receipt. A session possessing the protected SQL credential, or this machine's current Domain Admin/sa access, can mint valid-looking JSON or alter enforcement itself. Protecting runner/approver credentials outside agent accounts is mandatory; merely putting them in environment variables visible to the same session does not achieve that boundary. These are material remaining limits, not a claim of proof against a hostile administrator.

The change passes its specified frozen examples and rolled-back database controls. It has **not passed its own installed production closure rule**, because installing/applying it was expressly prohibited. No live proof event was issued for this work, and no completion row was closed on the strength of these paragraphs. The coordinator/Ian must review the scope burden, adapter coverage and identity boundary before choosing activation. The unmodified migration below defaults to rollback and also refuses to start DDL without a real receipt supplied by the rehearsal wrapper.

**Corrections to the brief.** The named old `LessonCheck` accepted existing references without enforcement proof; the two open rows and their lessons were confirmed. The prior proposal in the 16 November response existed, while the named closure paths lacked this gate at the baseline. Current measurements differ from the brief's historical claims:

* There are 43 qualifying closed rows and 523 live lessons at this snapshot, not 38 and 519. A simple last-`CHECK:` census gives 25 live lessons with no such line, 274 with row citations and 224 other citations. Of the 274 cited rows, 229 are open, eight doing, two blocked and 35 done. Those counts do **not** establish that the remaining file citations are working checks, nor reconstruct the brief's earlier 87/255 categorization.
* The current guard records contradict "0 real catches" for kor-whole: eight judged-right rows (11713, 11714, 11715, 11717, 11719, 11740, 11823, 11834) describe real uses, including repeated attempts at one close. They are eight refusal events, not eight independent defects. I read their notes; this report does not claim an independent re-adjudication of those transcripts. All four budget right judgments and both coordinator-role right judgments explicitly say PROBE, not real use. There are also 199 unjudged whole, three unjudged budget and four unjudged role events in the window. Refusals 11723/11724 do confirm erroneous refusal of read-only Deltek column queries.
* Row 2240 closed at `2026-11-24T23:09:25.8774509Z` (16:09 local). Its `16:1x` evidence text is imprecise and later than minute 09, but the exact purported future time cannot be reconstructed from the `x`; I do not invent one.
* Migration numbering must include other refs, not just the main directory. Kind `proof` is indeed disallowed, so this implementation deliberately uses protected Kind `gate` instead of extending the fixed list.

**Evidence files.** Local-only evidence is under `C:\VIsual Studio Projects\_scratch\proof-to-close`: `closed.json`, `lessons_since.json`, `live_lessons.json`, `lesson-cited-rows.json`, `guard_week.json`, `guards-right.json`, `refusals.json`, `lesson-replay.txt`, `installed-proof.json`, `rehearsal-1.log`, `rehearsal-2.log`, `rehearsal-3.log`, `rehearsal-final.log`, `baseline/base.trx`, `red/cases-26fd271f.trx`, `green/cases-green.trx`, `final/final.trx`, `testdiff.txt`. Logs in the parent `_scratch` include `proof-base.log`, `proof-cases-base-red.log`, `proof-python-red.log`, `proof-final-focused.log`, `proof-lane-regression.log` and `proof-build-final.log`. These contain no connection strings. The raw transcript remains in its original private location and is not copied into the repository. Snapshot and artifact hashes:

| Artifact | SHA-256 |
|---|---|
| closed.json | `c3c1154a11acedaac128433d4eb5bafeff67f09e92412ba10e8a78e274a3188e` |
| lessons_since.json | `4137c95507c9d39ebab72c3b96eeb40368dad83caa6797112dac9d49051221b4` |
| live_lessons.json | `7cf26c9ca08200e0574584c42880cf50c5a90a02ec4a3ece8195a1ae22f3ca8e` |
| installed-proof.json | `cf79af5172507952dda37216511013deac358a8468f9264c3eb5d0637b37f6af` |
| baseline/base.trx | `73cbbd6b81cb7e00ddcaddf7f45b50e6d8a77be833ec52c6c26ca4b96b14a92f` |
| red/cases-26fd271f.trx | `20fbf2f1c95b7638aa23d002fa6433170e1bed84c8ffaae6fda9a479e079fe3f` |
| final/final.trx | `8f77f905f4ed70aae6ec39a80e5090b1b09104aab7841eae8e2fdbe431191f4a` |
| rehearsal-final.log | `d0896c83a762766a842ac3659947d9350d723167a4147c41348e3bcb1fee77b1` |
| testdiff.txt | `51773c421fd1ecbde801e99605df53e7159c609697239a0527790d9f78e63700` |
| Committed migration 192 | `4bd8dc1da51d6de9a496a5376f5023f9c2d7a948ec9f03b83464bebac5625429` |

**Migration as text.** The following is the complete committed `KOR.Drafter-proof-to-close/db/192_AClosureIsProvedByARun.sql`, not a second independently edited migration. Its SQL intentionally appears in this response because the brief expressly requires it.

```sql
/*
192 - A CLOSURE IS PROVED BY A RUN. Additive; run as sa. NOT APPLIED by its author.
Without the phrase: identical DDL, permissions, probes and read-back, then ROLLBACK.
With the phrase: commit only after every assertion. One short transaction; lock timeout 2 s.

Kind stays 'gate', Outcome='proof-pass': 171 allows gate; record #133158 specifically warns against
rebuilding CK_Event_Kind under Sch-M. Detail.schema='kor-proof/v1' distinguishes this receipt.
No existing lesson or completed row is rewritten. Existing closed rows are grandfathered only while
their state, subject, scope and evidence references remain unchanged. All open/new rows require proof.
This conservative scope cannot be evaded by changing Owner/What or omitting a keyword at creation.
Ian can exempt a row with a protected scope approval tied to its exact Owner/What/DoneWhen hash.

Trust boundary: kor_proof_runner and kor_proof_approver are EMPTY database roles. Ian must provision
SEPARATE trusted identities and protect their credentials outside agent accounts. Do not add either
opportunities_app or korbrain_app to these roles. kor prove uses KOR_PROOF_SQL; approve uses
KOR_PROOF_APPROVAL_SQL. Neither is provisioned here. Raw SQL with ordinary credentials cannot mint
receipts. A compromised trusted runner/approver or sa still can: SQL cannot establish that code ran.
Installed executable/settings/transcript hashes plus observed outcomes are the runner's attestation.

An INSERT constraint protects reserved outcomes with malformed/missing JSON. INSTEAD OF triggers
refuse invalid UPDATE/DELETE before writing. An AFTER trigger throwing with XACT_ABORT OFF was
proved insufficient: the write remained in the caller transaction. Probes check state, not just errors.
*/
USE KorStandards;
GO
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET LOCK_TIMEOUT 2000;
SET DEADLOCK_PRIORITY LOW;
GO
DECLARE @Confirm nvarchar(100) = N'';
DECLARE @Phrase nvarchar(100) = N'A CLOSURE IS PROVED BY A RUN';
-- Filled in memory by the rehearsal harness from kor prove --dry-run. Never caller-typed outcomes.
DECLARE @ProofJson nvarchar(max) = N'';
IF DB_NAME()<>N'KorStandards' THROW 51870,'192 needs KorStandards',1;
IF IS_SRVROLEMEMBER(N'sysadmin')<>1 THROW 51870,'192 must run as sa',1;
IF COL_LENGTH(N'oversight.Commitment',N'ProofEventId') IS NOT NULL THROW 51870,'192 already present; do not replay DDL',1;
IF OBJECT_ID(N'brain.Event') IS NULL OR OBJECT_ID(N'oversight.Commitment') IS NULL THROW 51870,'192 prerequisites absent',1;
IF OBJECT_ID(N'migration.usp_MigrationProbe') IS NULL THROW 51870,'192 needs the existing migration probe runner (177)',1;
IF ISJSON(@ProofJson)<>1 THROW 51870,'192 needs a real kor prove receipt through the rehearsal harness',1;
IF DATABASE_PRINCIPAL_ID(N'kor_proof_runner') IS NOT NULL OR DATABASE_PRINCIPAL_ID(N'kor_proof_approver') IS NOT NULL
  THROW 51870,'192 roles already exist: review their membership first',1;
DECLARE @Start datetime2=SYSUTCDATETIME(), @Rows int=(SELECT COUNT(*) FROM oversight.Commitment),
        @Lessons int=(SELECT COUNT(*) FROM brain.Memory WHERE Kind=N'lesson'),@MaxRow int=(SELECT MAX(Id) FROM oversight.Commitment);
IF (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'oversight.Commitment'))<>14
 THROW 51870,'192 board columns changed: review the INSTEAD OF update projection',1;
IF (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'brain.Event'))<>12
 THROW 51870,'192 event columns changed: review the INSTEAD OF update projection',1;
SELECT N'PLAN' AS result, CASE WHEN @Confirm=@Phrase THEN N'APPLY' ELSE N'TEST (rolled back)' END AS mode,@Start AS started_utc;
BEGIN TRY
BEGIN TRAN;
EXEC(N'ALTER TABLE oversight.Commitment ADD
 ProofRequired bit NOT NULL CONSTRAINT DF_Commitment_ProofRequired DEFAULT(1) WITH VALUES,
 ProofEventId int NULL CONSTRAINT FK_Commitment_ProofEvent REFERENCES brain.Event(Id),
 DropApprovalEventId int NULL CONSTRAINT FK_Commitment_DropApproval REFERENCES brain.Event(Id),
 ScopeApprovalEventId int NULL CONSTRAINT FK_Commitment_ScopeApproval REFERENCES brain.Event(Id)');
EXEC(N'CREATE ROLE kor_proof_runner AUTHORIZATION dbo');
EXEC(N'CREATE ROLE kor_proof_approver AUTHORIZATION dbo');
EXEC(N'GRANT SELECT,INSERT ON brain.Event TO kor_proof_runner');
EXEC(N'GRANT SELECT,INSERT ON brain.Event TO kor_proof_approver');
EXEC(N'GRANT SELECT ON oversight.Commitment TO kor_proof_runner');
EXEC(N'GRANT SELECT ON oversight.Commitment TO kor_proof_approver');
EXEC(N'DENY UPDATE,DELETE ON brain.Event TO kor_proof_runner');
EXEC(N'DENY UPDATE,DELETE ON brain.Event TO kor_proof_approver');
EXEC(N'CREATE FUNCTION brain.fn_ProofReceiptOk(@j nvarchar(max),@Row int) RETURNS bit AS
BEGIN
 DECLARE @subject varchar(64);
 SELECT @subject=LOWER(CONVERT(varchar(64),HASHBYTES(''SHA2_256'',Owner+NCHAR(31)+What+NCHAR(31)+DoneWhen),2))
 FROM oversight.Commitment WHERE Id=@Row;
 IF @subject IS NULL OR ISNULL(ISJSON(@j),0)<>1 RETURN 0;
 IF ISNULL(JSON_VALUE(@j,''$.schema''),'''')<>''kor-proof/v1'' OR ISNULL(TRY_CONVERT(int,JSON_VALUE(@j,''$.row'')),0)<>@Row
 OR ISNULL(JSON_VALUE(@j,''$.subject''),'''')<>@subject OR ISNULL(JSON_VALUE(@j,''$.mechanism''),'''')<>''coordinator-role''
 OR ISNULL(JSON_VALUE(@j,''$.entry''),'''')='''' OR ISNULL(JSON_VALUE(@j,''$.installedVersion''),'''')=''''
 OR LEN(ISNULL(JSON_VALUE(@j,''$.installedSha256''),''''))<>64 OR LEN(ISNULL(JSON_VALUE(@j,''$.settingsSha256''),''''))<>64
 OR ISNULL(JSON_VALUE(@j,''$.wiring.installed''),'''')<>''pass'' OR ISNULL(JSON_VALUE(@j,''$.wiring.removed''),'''')<>''fail''
 OR ISNULL(JSON_VALUE(@j,''$.wiring.installedResult.outcome''),'''')<>''pass''
 OR ISNULL(JSON_VALUE(@j,''$.wiring.removedResult.outcome''),'''')<>''fail''
 OR ISNULL(JSON_VALUE(@j,''$.wiring.beforeSha256''),'''')<>JSON_VALUE(@j,''$.settingsSha256'')
 OR LEN(ISNULL(JSON_VALUE(@j,''$.wiring.afterSha256''),''''))<>64
 OR JSON_VALUE(@j,''$.wiring.beforeSha256'')=JSON_VALUE(@j,''$.wiring.afterSha256'')
 OR ISNULL(JSON_VALUE(@j,''$.hookEntry''),'''')=''''
 OR ISNULL(JSON_VALUE(@j,''$.wiring.removedCommand''),'''')<>JSON_VALUE(@j,''$.hookEntry'') RETURN 0;
 IF (SELECT COUNT(*) FROM OPENJSON(@j,''$.installedFiles''))<5 RETURN 0;
 IF EXISTS(SELECT 1 FROM OPENJSON(@j,''$.installedFiles'') WHERE type<>1 OR LEN(value)<>64) RETURN 0;
 IF LEFT(LTRIM(ISNULL(JSON_QUERY(@j,''$.pairs''),'''')),1)<>''[''
 OR NOT EXISTS(SELECT 1 FROM OPENJSON(@j,''$.pairs'')) RETURN 0;
 IF EXISTS(SELECT 1 FROM OPENJSON(@j,''$.pairs'') p WHERE p.type<>5
 OR ISNULL(JSON_VALUE(p.value,''$.bad''),'''')<>''refused'' OR ISNULL(JSON_VALUE(p.value,''$.good''),'''')<>''allowed''
 OR ISNULL(TRY_CONVERT(int,JSON_VALUE(p.value,''$.badMoment.line'')),0)<1
 OR ISNULL(TRY_CONVERT(int,JSON_VALUE(p.value,''$.goodMoment.line'')),0)<1
 OR LEN(ISNULL(JSON_VALUE(p.value,''$.badMoment.sha256''),''''))<>64
 OR LEN(ISNULL(JSON_VALUE(p.value,''$.goodMoment.sha256''),''''))<>64
 OR LEN(ISNULL(JSON_VALUE(p.value,''$.badMoment.lineSha256''),''''))<>64
 OR LEN(ISNULL(JSON_VALUE(p.value,''$.goodMoment.lineSha256''),''''))<>64
 OR ISNULL(JSON_VALUE(p.value,''$.badMoment.callId''),'''')='''' OR ISNULL(JSON_VALUE(p.value,''$.goodMoment.callId''),'''')='''') RETURN 0;
 RETURN 1;
END');
EXEC(N'CREATE FUNCTION brain.fn_CloseProofOk(@Event int,@Row int) RETURNS bit AS
BEGIN
 DECLARE @j nvarchar(max);
 SELECT @j=Detail FROM brain.Event WHERE Id=@Event AND Kind=N''gate'' AND Outcome=N''proof-pass'';
 RETURN brain.fn_ProofReceiptOk(@j,@Row);
END');
EXEC(N'CREATE FUNCTION brain.fn_ProofApprovalReceiptOk(@j nvarchar(max),@Row int,@Action nvarchar(10)) RETURNS bit AS
BEGIN
 DECLARE @subject varchar(64),@token nvarchar(100);
 SELECT @subject=LOWER(CONVERT(varchar(64),HASHBYTES(''SHA2_256'',Owner+NCHAR(31)+What+NCHAR(31)+DoneWhen),2)) FROM oversight.Commitment WHERE Id=@Row;
 SET @token=CASE @Action WHEN N''drop'' THEN N''IAN-APPROVED-DROP '' WHEN N''scope'' THEN N''IAN-APPROVED-PROOF-EXEMPT '' END+CONVERT(nvarchar(12),@Row);
 IF @subject IS NULL OR @token IS NULL OR ISNULL(ISJSON(@j),0)<>1 RETURN 0;
 IF ISNULL(JSON_VALUE(@j,''$.schema''),'''')<>''kor-proof-approval/v1'' OR ISNULL(TRY_CONVERT(int,JSON_VALUE(@j,''$.row'')),0)<>@Row
 OR ISNULL(JSON_VALUE(@j,''$.subject''),'''')<>@subject OR ISNULL(JSON_VALUE(@j,''$.action''),'''')<>@Action
 OR ISNULL(JSON_VALUE(@j,''$.token''),'''')<>@token OR ISNULL(TRY_CONVERT(int,JSON_VALUE(@j,''$.line'')),0)<1
 OR LEN(ISNULL(JSON_VALUE(@j,''$.sha256''),''''))<>64 RETURN 0;
 RETURN 1;
END');
EXEC(N'CREATE FUNCTION brain.fn_ProofApprovalOk(@Event int,@Row int,@Action nvarchar(10)) RETURNS bit AS
BEGIN
 DECLARE @j nvarchar(max);
 SELECT @j=Detail FROM brain.Event WHERE Id=@Event AND Kind=N''gate'' AND Outcome=N''proof-''+@Action+N''-approved'';
 RETURN brain.fn_ProofApprovalReceiptOk(@j,@Row,@Action);
END');
EXEC(N'GRANT EXECUTE ON brain.fn_CloseProofOk TO opportunities_app');
EXEC(N'CREATE FUNCTION brain.fn_ProofInsertOk(@Kind nvarchar(30),@Outcome nvarchar(80),@Ref nvarchar(400),@Detail nvarchar(max)) RETURNS bit AS
BEGIN
 DECLARE @j nvarchar(max)=CASE WHEN ISJSON(@Detail)=1 THEN @Detail ELSE N''{}'' END;
 IF ISNULL(@Outcome,N'''') NOT LIKE N''proof-%'' AND ISNULL(@Ref,N'''') NOT LIKE N''proof:%''
   AND ISNULL(JSON_VALUE(@j,''$.schema''),N'''') NOT LIKE N''kor-proof%'' RETURN 1;
 IF @Kind<>N''gate'' RETURN 0;
 IF @Outcome=N''proof-pass'' AND (ISNULL(IS_MEMBER(N''kor_proof_runner''),0)=1 OR ISNULL(IS_SRVROLEMEMBER(N''sysadmin''),0)=1)
   RETURN brain.fn_ProofReceiptOk(@j,TRY_CONVERT(int,JSON_VALUE(@j,''$.row'')));
 IF @Outcome IN(N''proof-drop-approved'',N''proof-scope-approved'')
   AND (ISNULL(IS_MEMBER(N''kor_proof_approver''),0)=1 OR ISNULL(IS_SRVROLEMEMBER(N''sysadmin''),0)=1)
   RETURN brain.fn_ProofApprovalReceiptOk(@j,TRY_CONVERT(int,JSON_VALUE(@j,''$.row'')),CASE @Outcome WHEN N''proof-drop-approved'' THEN N''drop'' ELSE N''scope'' END);
 RETURN 0;
END');
EXEC(N'ALTER TABLE brain.Event WITH CHECK ADD CONSTRAINT CK_Event_ProofInsert CHECK(brain.fn_ProofInsertOk(Kind,Outcome,Ref,Detail)=1)');
EXEC(N'CREATE TRIGGER brain.TR_Event_Proof ON brain.Event INSTEAD OF UPDATE,DELETE AS
BEGIN
 SET NOCOUNT ON;
 SET XACT_ABORT OFF;
 IF EXISTS(SELECT 1 FROM deleted WHERE Outcome LIKE N''proof-%'' OR Ref LIKE N''proof:%'')
   THROW 51872,''192: proof and approval events are immutable'',1;
 IF EXISTS(SELECT 1 FROM inserted)
   UPDATE e SET AtUtc=i.AtUtc,Module=i.Module,Kind=i.Kind,Repo=i.Repo,[Commit]=i.[Commit],Ref=i.Ref,Outcome=i.Outcome,
     Detail=i.Detail,Actor=i.Actor,Session=i.Session,IssueId=i.IssueId FROM brain.Event e JOIN inserted i ON i.Id=e.Id;
 ELSE DELETE e FROM brain.Event e JOIN deleted d ON d.Id=e.Id;
END');
DECLARE @CloseConstraint nvarchar(max)=N'ALTER TABLE oversight.Commitment ADD CONSTRAINT CK_Commitment_ProofInsert CHECK
 (Id<='+CONVERT(nvarchar(12),@MaxRow)+N' OR State NOT IN(N''done'',N''dropped'') OR ProofRequired=0
 OR brain.fn_CloseProofOk(ProofEventId,Id)=1 OR (State=N''dropped'' AND brain.fn_ProofApprovalOk(DropApprovalEventId,Id,N''drop'')=1))';
EXEC(@CloseConstraint);
EXEC(N'ALTER TABLE oversight.Commitment ADD CONSTRAINT CK_Commitment_ProofScope CHECK
 (ProofRequired=1 OR brain.fn_ProofApprovalOk(ScopeApprovalEventId,Id,N''scope'')=1)');
EXEC(N'CREATE TRIGGER oversight.TR_Commitment_Proof ON oversight.Commitment INSTEAD OF UPDATE,DELETE AS
BEGIN
 SET NOCOUNT ON;
 SET XACT_ABORT OFF;
 IF EXISTS(SELECT 1 FROM deleted d LEFT JOIN inserted i ON i.Id=d.Id WHERE i.Id IS NULL AND d.ProofRequired=1)
   THROW 51871,''192: an in-scope row cannot be deleted; prove it or use an approved drop'',1;
 IF EXISTS(SELECT 1 FROM inserted i WHERE i.ProofRequired=0 AND (brain.fn_ProofApprovalOk(i.ScopeApprovalEventId,i.Id,N''scope'')<>1
   OR NOT EXISTS(SELECT 1 FROM brain.Event e WHERE e.Id=i.ScopeApprovalEventId AND JSON_VALUE(e.Detail,''$.subject'')=LOWER(CONVERT(varchar(64),HASHBYTES(''SHA2_256'',i.Owner+NCHAR(31)+i.What+NCHAR(31)+i.DoneWhen),2)))))
   THROW 51871,''192: scope exemption needs a protected Ian approval for this exact row'',1;
 IF EXISTS(SELECT 1 FROM inserted i WHERE i.ProofEventId IS NOT NULL AND (brain.fn_CloseProofOk(i.ProofEventId,i.Id)<>1
   OR NOT EXISTS(SELECT 1 FROM brain.Event e WHERE e.Id=i.ProofEventId AND JSON_VALUE(e.Detail,''$.subject'')=LOWER(CONVERT(varchar(64),HASHBYTES(''SHA2_256'',i.Owner+NCHAR(31)+i.What+NCHAR(31)+i.DoneWhen),2)))))
   THROW 51871,''192: proof belongs to a different or changed row, or did not pass'',1;
 IF EXISTS(SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id=i.Id
   WHERE i.ProofRequired=1 AND i.State IN(N''done'',N''dropped'')
   AND (d.Id IS NULL OR d.State<>i.State OR d.ProofRequired<>i.ProofRequired
    OR ISNULL(d.ProofEventId,0)<>ISNULL(i.ProofEventId,0) OR ISNULL(d.DropApprovalEventId,0)<>ISNULL(i.DropApprovalEventId,0)
    OR ISNULL(d.ScopeApprovalEventId,0)<>ISNULL(i.ScopeApprovalEventId,0)
    OR EXISTS(SELECT i.Owner COLLATE Latin1_General_100_BIN2,i.What COLLATE Latin1_General_100_BIN2,i.DoneWhen COLLATE Latin1_General_100_BIN2
              EXCEPT SELECT d.Owner COLLATE Latin1_General_100_BIN2,d.What COLLATE Latin1_General_100_BIN2,d.DoneWhen COLLATE Latin1_General_100_BIN2))
   AND brain.fn_CloseProofOk(i.ProofEventId,i.Id)<>1
   AND (i.State<>N''dropped'' OR brain.fn_ProofApprovalOk(i.DropApprovalEventId,i.Id,N''drop'')<>1
     OR NOT EXISTS(SELECT 1 FROM brain.Event e WHERE e.Id=i.DropApprovalEventId AND JSON_VALUE(e.Detail,''$.subject'')=LOWER(CONVERT(varchar(64),HASHBYTES(''SHA2_256'',i.Owner+NCHAR(31)+i.What+NCHAR(31)+i.DoneWhen),2)))))
   THROW 51871,''192: closure refused: need passing proof for this row; drop alternatively needs protected IAN-APPROVED-DROP'',1;
 IF EXISTS(SELECT 1 FROM inserted)
   UPDATE c SET Owner=i.Owner,What=i.What,DoneWhen=i.DoneWhen,DueLocal=i.DueLocal,DueUtc=i.DueUtc,State=i.State,BlockedOn=i.BlockedOn,
     Evidence=i.Evidence,RecordedBy=i.RecordedBy,RecordedAtUtc=i.RecordedAtUtc,UpdatedAtUtc=i.UpdatedAtUtc,ClosedAtUtc=i.ClosedAtUtc,Budget=i.Budget,
     ProofRequired=i.ProofRequired,ProofEventId=i.ProofEventId,DropApprovalEventId=i.DropApprovalEventId,ScopeApprovalEventId=i.ScopeApprovalEventId
   FROM oversight.Commitment c JOIN inserted i ON i.Id=c.Id;
 ELSE DELETE c FROM oversight.Commitment c JOIN deleted d ON d.Id=c.Id;
END');

-- The probes are stored separately so the coordinator can execute exactly the frozen cases too.
-- Savepoint keeps probe data and test-only users out of an APPLY; DDL above remains.
SAVE TRAN proof192_probes;
-- Replay every actual closed row since 20 Nov through an actual reopen/close in a savepoint.
-- The reopen only reconstructs the closing moment; the original row is restored before the next case.
DECLARE @History TABLE(Id int,Owner nvarchar(60),What nvarchar(max));
INSERT @History SELECT Id,Owner,What FROM oversight.Commitment WHERE State=N'done' AND ClosedAtUtc>='2026-11-20';
DECLARE @HistoryId int,@HistoryRefused int=0,@HistoryVerdict nvarchar(20),@HistoryNumber int,@HistoryMessage nvarchar(2048),@HistoryState int,@HistoryTran int,@HistoryText nvarchar(128);
DECLARE history192 CURSOR LOCAL FAST_FORWARD FOR SELECT Id FROM @History ORDER BY Id;
OPEN history192;
FETCH NEXT FROM history192 INTO @HistoryId;
WHILE @@FETCH_STATUS=0
BEGIN
 SAVE TRAN history192_row;
 UPDATE oversight.Commitment SET State=N'doing' WHERE Id=@HistoryId;
 SET @HistoryText=CONVERT(nvarchar(128),@HistoryId);
 EXEC migration.usp_MigrationProbe @Label=N'historical close replay',@Sql=N'UPDATE oversight.Commitment SET State=N''done'' WHERE Id=CONVERT(int,@L)',
  @AsUser=N'opportunities_app',@L=@HistoryText,@ExpectError=51871,@ExpectLike=N'%closure refused%',
  @Verdict=@HistoryVerdict OUTPUT,@ErrorNumber=@HistoryNumber OUTPUT,@ErrorMessage=@HistoryMessage OUTPUT,@XactState=@HistoryState OUTPUT,@TranCount=@HistoryTran OUTPUT;
 IF @HistoryVerdict<>N'ok' OR @HistoryState<>1 OR NOT EXISTS(SELECT 1 FROM oversight.Commitment WHERE Id=@HistoryId AND State=N'doing')
   THROW 51870,'192 history replay did not refuse before writing',1;
 SET @HistoryRefused+=1;
 ROLLBACK TRAN history192_row;
 FETCH NEXT FROM history192 INTO @HistoryId;
END;
CLOSE history192;
DEALLOCATE history192;
SELECT Id,N'REFUSE without proof' AS replay,Owner,LEFT(What,100) AS subject FROM @History ORDER BY Id;
SELECT @HistoryRefused AS historical_refused,(SELECT COUNT(*) FROM @History) AS historical_total;
-- Frozen A cases (Operations f2b0d416), SQL statements unchanged, comments omitted for house lint, own variable scope.
EXEC(N'IF @@TRANCOUNT = 0 THROW 51870, ''proof cases require an outer rolled-back transaction'', 1;
SET XACT_ABORT OFF;
DECLARE @Row int, @Refused int = 0;
INSERT oversight.Commitment(Owner,What,DoneWhen,State,RecordedBy,Budget)
SELECT N''Framework'',What,DoneWhen,N''doing'',N''zz-test-proof-close'',N''rolled-back close probe''
FROM oversight.Commitment WHERE Id=2240;
SET @Row = SCOPE_IDENTITY();
BEGIN TRY
  UPDATE oversight.Commitment SET State=N''done'',Evidence=N''16:09 Framework: 24 Nov 16:1x DONE'',ClosedAtUtc=SYSDATETIMEOFFSET() WHERE Id=@Row;
END TRY BEGIN CATCH
  IF ERROR_NUMBER()=51871 SET @Refused+=1; ELSE THROW;
END CATCH;
BEGIN TRY
  UPDATE oversight.Commitment SET State=N''dropped'',Evidence=N''no longer needed'' WHERE Id=@Row;
END TRY BEGIN CATCH
  IF ERROR_NUMBER()=51871 SET @Refused+=1; ELSE THROW;
END CATCH;
SELECT @Refused AS RefusedOfTwo, XACT_STATE() AS TransactionState;
IF @Refused<>2 THROW 51870, ''RED: text evidence closed/dropped an in-scope row without proof'', 1;
');
EXEC(N'CREATE USER zz_proof192_runner WITHOUT LOGIN; ALTER ROLE kor_proof_runner ADD MEMBER zz_proof192_runner;
 CREATE USER zz_proof192_approver WITHOUT LOGIN; ALTER ROLE kor_proof_approver ADD MEMBER zz_proof192_approver;');
-- Run the actual installed replay receipt through the same Event INSERT used by kor, as the trusted role.
DECLARE @Row int=TRY_CONVERT(int,JSON_VALUE(@ProofJson,'$.row')), @Proof int, @Other int;
DECLARE @ids TABLE(Id int);
EXECUTE AS USER=N'zz_proof192_runner';
 INSERT brain.Event(Module,Kind,Ref,Outcome,Detail,Actor) OUTPUT inserted.Id INTO @ids
 VALUES(N'Framework',N'gate',N'proof:'+CONVERT(nvarchar(12),@Row),N'proof-pass',@ProofJson,N'zz-test-proof192');
REVERT;
SELECT @Proof=Id FROM @ids;
IF @Proof IS NULL THROW 51870,'192 real receipt not recorded',1;
INSERT oversight.Commitment(Owner,What,DoneWhen,State,RecordedBy,Budget)
 SELECT N'Framework',What,DoneWhen,N'doing',N'zz-test-proof192',N'rolled-back replay of row 2240'
 FROM oversight.Commitment WHERE Id=2240;
SET @Other=SCOPE_IDENTITY();
IF @Other IS NULL THROW 51870,'192 row 2240 fixture missing',1;
DECLARE @Cases TABLE(N int IDENTITY,Label nvarchar(400),SqlText nvarchar(max),AsUser sysname NULL,Err int NULL,Message nvarchar(400) NULL);
DECLARE @Insert nvarchar(max)=N'INSERT brain.Event(Module,Kind,Ref,Outcome,Detail,Actor) VALUES(N''Framework'',N''gate'',N''proof:probe'',N''proof-pass'',N'''
 +REPLACE(@ProofJson,'''','''''')+N''',N''zz-test-proof192'')';
INSERT @Cases(Label,SqlText,AsUser,Err,Message) VALUES
 (N'lane_row report state done (row 2240 route)',N'UPDATE oversight.Commitment SET Evidence=CASE WHEN Evidence IS NULL OR Evidence=N'''' THEN N''16:09 Framework: 24 Nov 16:1x DONE'' ELSE Evidence+NCHAR(10)+N''16:09 Framework: 24 Nov 16:1x DONE'' END,UpdatedAtUtc=SYSUTCDATETIME(),State=N''done'',ClosedAtUtc=SYSUTCDATETIME() WHERE Id=CONVERT(int,@L) AND State<>N''done''; SELECT ''ROWCOUNT=''+CAST(@@ROWCOUNT AS varchar(10));',N'opportunities_app',51871,N'%closure refused%'),
 (N'raw SQL done without proof',N'UPDATE oversight.Commitment SET State=N''done'',Evidence=N''text only'' WHERE Id=CONVERT(int,@L)',N'opportunities_app',51871,N'%closure refused%'),
 (N'raw SQL dropped without proof or approval',N'UPDATE oversight.Commitment SET State=N''dropped'',Evidence=N''IAN-APPROVED-DROP pasted by a session'' WHERE Id=CONVERT(int,@L)',N'opportunities_app',51871,N'%closure refused%'),
 (N'cannot remove scope at close',N'UPDATE oversight.Commitment SET ProofRequired=0,State=N''done'',Evidence=N''text'' WHERE Id=CONVERT(int,@L)',N'opportunities_app',51871,N'%scope exemption%'),
 (N'cannot insert already closed',N'INSERT oversight.Commitment(Owner,What,DoneWhen,State,RecordedBy,Budget,Evidence) VALUES(N''Other'',N''ordinary sounding task'',N''finish'',N''done'',N''zz-test-proof192'',N''probe'',N''text'')',N'opportunities_app',547,N'%CK_Commitment_ProofInsert%'),
 (N'cannot start out of scope',N'INSERT oversight.Commitment(Owner,What,DoneWhen,State,RecordedBy,Budget,ProofRequired) VALUES(N''Other'',N''ordinary sounding task'',N''finish'',N''open'',N''zz-test-proof192'',N''probe'',0)',N'opportunities_app',547,N'%CK_Commitment_ProofScope%'),
 (N'proof cannot move to another row',N'UPDATE oversight.Commitment SET ProofEventId=CONVERT(int,@Sess),State=N''done'',Evidence=N''text'' WHERE Id=CONVERT(int,@L)',N'opportunities_app',51871,N'%different or changed row%'),
 (N'cannot delete in-scope row even as dbo',N'DELETE oversight.Commitment WHERE Id=CONVERT(int,@L)',NULL,51871,N'%cannot be deleted%'),
 (N'board cannot forge a valid proof event',@Insert,N'opportunities_app',547,N'%CK_Event_ProofInsert%'),
 (N'brain cannot forge a valid proof event',@Insert,N'korbrain_app',547,N'%CK_Event_ProofInsert%'),
 (N'ordinary gate cannot impersonate a proof',N'INSERT brain.Event(Module,Kind,Ref,Outcome,Detail,Actor) VALUES(N''Framework'',N''gate'',N''proof:x'',N''pass'',N''{}'',N''zz-test-proof192'')',N'opportunities_app',547,N'%CK_Event_ProofInsert%'),
 (N'protected event immutable even to dbo',N'UPDATE brain.Event SET Outcome=N''pass'' WHERE Id=CONVERT(int,@Sess)',NULL,51872,N'%immutable%'),
 (N'protected event cannot be deleted even by dbo',N'DELETE brain.Event WHERE Id=CONVERT(int,@Sess)',NULL,51872,N'%immutable%');
-- Malformed outcomes are refused even from the trusted writer. Null, empty, mixed pairs, same wiring hash.
DECLARE @Mutations TABLE(J nvarchar(max),Label nvarchar(100));
INSERT @Mutations VALUES
 (JSON_MODIFY(@ProofJson,'$.pairs[0].bad','allowed'),N'bad allowed'),
 (JSON_MODIFY(@ProofJson,'$.pairs[0].good','refused'),N'good refused'),
 (JSON_MODIFY(@ProofJson,'$.pairs',JSON_QUERY(N'[]')),N'zero pairs'),
 (JSON_MODIFY(@ProofJson,'$.pairs[0].bad',NULL),N'missing outcome'),
 (JSON_MODIFY(@ProofJson,'$.wiring.removed','pass'),N'vacuous wiring'),
 (JSON_MODIFY(@ProofJson,'$.wiring.afterSha256',JSON_VALUE(@ProofJson,'$.wiring.beforeSha256')),N'no mutation'),
 (JSON_MODIFY(@ProofJson,'$.subject',REPLICATE('0',64)),N'changed subject');
INSERT @Cases(Label,SqlText,AsUser,Err,Message)
 SELECT Label,N'INSERT brain.Event(Module,Kind,Ref,Outcome,Detail,Actor) VALUES(N''Framework'',N''gate'',N''proof:probe'',N''proof-pass'',N'''
 +REPLACE(J,'''','''''')+N''',N''zz-test-proof192'')',N'zz_proof192_runner',547,N'%CK_Event_ProofInsert%' FROM @Mutations;
DECLARE @N int=1,@Max int=(SELECT COUNT(*) FROM @Cases),@Label nvarchar(400),@Sql nvarchar(max),@AsUser sysname,@Err int,@Message nvarchar(400),
 @Verdict nvarchar(20),@ErrorNumber int,@ErrorMessage nvarchar(2048),@XactState int,@TranCount int,
 @RowText nvarchar(128)=CONVERT(nvarchar(128),@Other),@EventText nvarchar(128)=CONVERT(nvarchar(128),@Proof);
WHILE @N<=@Max
BEGIN
 SELECT @Label=Label,@Sql=SqlText,@AsUser=AsUser,@Err=Err,@Message=Message FROM @Cases WHERE N=@N;
 SAVE TRAN probe192_case;
 EXEC migration.usp_MigrationProbe @Label=@Label,@Sql=@Sql,@AsUser=@AsUser,@ExpectError=@Err,@ExpectLike=@Message,
   @L=@RowText,@Sess=@EventText,@Verdict=@Verdict OUTPUT,@ErrorNumber=@ErrorNumber OUTPUT,@ErrorMessage=@ErrorMessage OUTPUT,
   @XactState=@XactState OUTPUT,@TranCount=@TranCount OUTPUT;
 IF @Verdict<>N'ok' OR @XactState<>1 OR @TranCount<>1 THROW 51870,'192 probe failed; rollback immediately',1;
 -- The error alone is insufficient: neither bad close nor delete may have landed.
 IF NOT EXISTS(SELECT 1 FROM oversight.Commitment WHERE Id=@Other AND State=N'doing') THROW 51870,'192 refused write still landed',1;
 ROLLBACK TRAN probe192_case;
 SET @N+=1;
END;
-- Positive path: same real row, actual observed proof. No new receipt outcomes are supplied by the probe.
EXEC sp_executesql N'UPDATE oversight.Commitment SET State=N''doing'' WHERE Id=@r;
 UPDATE oversight.Commitment SET State=N''done'',ProofEventId=@p,Evidence=N''192 real installed replay proof (rolled back)'' WHERE Id=@r;
 IF NOT EXISTS(SELECT 1 FROM oversight.Commitment WHERE Id=@r AND State=N''done'' AND ProofEventId=@p) THROW 51870,''192 valid proof did not close'',1;
 IF brain.fn_CloseProofOk(@p,@r)<>1 THROW 51870,''192 valid proof not accepted by lesson lookup'',1;',N'@r int,@p int',@r=@Row,@p=@Proof;
SELECT N'real installed proof closed its row; lesson lookup passes' AS result,@Row AS row_id,@Proof AS rolled_back_event;
-- Set-based and stale-subject probes against the positive row plus the unproved row.
DECLARE @Extra TABLE(Label nvarchar(400),SqlText nvarchar(max));
INSERT @Extra VALUES
 (N'one bad row refuses an entire multirow close',N'UPDATE oversight.Commitment SET State=N''done'',Evidence=N''mixed close'' WHERE Id IN('+CONVERT(nvarchar(12),@Row)+N','+CONVERT(nvarchar(12),@Other)+N')'),
 (N'a proof cannot survive a changed finish line',N'UPDATE oversight.Commitment SET DoneWhen=DoneWhen+N'' changed'' WHERE Id='+CONVERT(nvarchar(12),@Row)),
 (N'a closed proof reference cannot be cleared',N'UPDATE oversight.Commitment SET ProofEventId=NULL WHERE Id='+CONVERT(nvarchar(12),@Row));
DECLARE extra CURSOR LOCAL FAST_FORWARD FOR SELECT Label,SqlText FROM @Extra;
OPEN extra;
FETCH NEXT FROM extra INTO @Label,@Sql;
WHILE @@FETCH_STATUS=0
BEGIN
 EXEC migration.usp_MigrationProbe @Label=@Label,@Sql=@Sql,@AsUser=N'opportunities_app',@ExpectError=51871,@ExpectLike=N'%192:%',
  @Verdict=@Verdict OUTPUT,@ErrorNumber=@ErrorNumber OUTPUT,@ErrorMessage=@ErrorMessage OUTPUT,@XactState=@XactState OUTPUT,@TranCount=@TranCount OUTPUT;
 IF @Verdict<>N'ok' OR @XactState<>1 THROW 51870,'192 multirow or stale-proof escape',1;
 EXEC sp_executesql N'IF NOT EXISTS(SELECT 1 FROM oversight.Commitment WHERE Id=@o AND State=N''doing'') OR brain.fn_CloseProofOk(@p,@r)<>1
  THROW 51870,''192 failed statement changed a row'',1;',N'@o int,@p int,@r int',@o=@Other,@p=@Proof,@r=@Row;
 FETCH NEXT FROM extra INTO @Label,@Sql;
END;
CLOSE extra;
DEALLOCATE extra;
-- Typed approvals use a distinct principal. These are labelled synthetic authority probes, never Ian approvals.
DECLARE @Approval nvarchar(max)=(SELECT N'kor-proof-approval/v1' AS [schema],@Other AS [row],
 LOWER(CONVERT(varchar(64),HASHBYTES('SHA2_256',Owner+NCHAR(31)+What+NCHAR(31)+DoneWhen),2)) AS subject,
 N'drop' AS action,N'IAN-APPROVED-DROP '+CONVERT(nvarchar(12),@Other) AS token,N'synthetic-authority-probe' AS transcript,1 AS line,REPLICATE('a',64) AS sha256
 FROM oversight.Commitment WHERE Id=@Other FOR JSON PATH,WITHOUT_ARRAY_WRAPPER);
SET @Sql=N'INSERT brain.Event(Module,Kind,Ref,Outcome,Detail,Actor) VALUES(N''Framework'',N''gate'',N''proof:probe'',N''proof-drop-approved'',N'''
 +REPLACE(@Approval,'''','''''')+N''',N''zz-test-proof192'')';
EXEC migration.usp_MigrationProbe @Label=N'ordinary SQL cannot invent Ian approval',@Sql=@Sql,@AsUser=N'opportunities_app',@ExpectError=547,@ExpectLike=N'%CK_Event_ProofInsert%',
 @Verdict=@Verdict OUTPUT,@ErrorNumber=@ErrorNumber OUTPUT,@ErrorMessage=@ErrorMessage OUTPUT,@XactState=@XactState OUTPUT,@TranCount=@TranCount OUTPUT;
IF @Verdict<>N'ok' OR @XactState<>1 THROW 51870,'192 forged approval accepted',1;
DELETE FROM @ids;
EXECUTE AS USER=N'zz_proof192_approver';
 INSERT brain.Event(Module,Kind,Ref,Outcome,Detail,Actor) OUTPUT inserted.Id INTO @ids
 VALUES(N'Framework',N'gate',N'proof:probe',N'proof-drop-approved',@Approval,N'zz-test-proof192');
REVERT;
DECLARE @ApprovalId int=(SELECT Id FROM @ids);
EXEC sp_executesql N'UPDATE oversight.Commitment SET State=N''dropped'',DropApprovalEventId=@a,Evidence=N''synthetic authority test, rolled back'' WHERE Id=@r;
 IF NOT EXISTS(SELECT 1 FROM oversight.Commitment WHERE Id=@r AND State=N''dropped'') THROW 51870,''192 approved drop refused'',1;',N'@r int,@a int',@r=@Other,@a=@ApprovalId;
SET @Approval=JSON_MODIFY(JSON_MODIFY(@Approval,'$.action',N'scope'),'$.token',N'IAN-APPROVED-PROOF-EXEMPT '+CONVERT(nvarchar(12),@Other));
DELETE FROM @ids;
EXECUTE AS USER=N'zz_proof192_approver';
 INSERT brain.Event(Module,Kind,Ref,Outcome,Detail,Actor) OUTPUT inserted.Id INTO @ids
 VALUES(N'Framework',N'gate',N'proof:probe',N'proof-scope-approved',@Approval,N'zz-test-proof192');
REVERT;
SET @ApprovalId=(SELECT Id FROM @ids);
EXEC sp_executesql N'UPDATE oversight.Commitment SET ProofRequired=0,ScopeApprovalEventId=@a WHERE Id=@r;
 IF NOT EXISTS(SELECT 1 FROM oversight.Commitment WHERE Id=@r AND ProofRequired=0) THROW 51870,''192 approved scope exemption refused'',1;',N'@r int,@a int',@r=@Other,@a=@ApprovalId;
SET @Sql=N'UPDATE oversight.Commitment SET What=What+N'' now builds a guard'' WHERE Id='+CONVERT(nvarchar(12),@Other);
EXEC migration.usp_MigrationProbe @Label=N'scope approval cannot authorize later changed work',@Sql=@Sql,@AsUser=N'opportunities_app',@ExpectError=51871,@ExpectLike=N'%scope exemption%',
 @Verdict=@Verdict OUTPUT,@ErrorNumber=@ErrorNumber OUTPUT,@ErrorMessage=@ErrorMessage OUTPUT,@XactState=@XactState OUTPUT,@TranCount=@TranCount OUTPUT;
IF @Verdict<>N'ok' OR @XactState<>1 THROW 51870,'192 scope approval survived changed work',1;
SELECT @Max+10 AS probes_passed,N'includes two frozen A cases, three extra cases, scope controls; history reported separately; all fixtures rolled back below' AS result;
ROLLBACK TRAN proof192_probes;
IF (SELECT COUNT(*) FROM oversight.Commitment)<>@Rows OR (SELECT COUNT(*) FROM brain.Memory WHERE Kind=N'lesson')<>@Lessons
 THROW 51870,'192 changed existing rows or lessons',1;
IF EXISTS(SELECT 1 FROM sys.database_role_members WHERE role_principal_id IN(DATABASE_PRINCIPAL_ID(N'kor_proof_runner'),DATABASE_PRINCIPAL_ID(N'kor_proof_approver')))
 THROW 51870,'192 roles must remain empty until Ian provisions separate trusted identities',1;
SELECT N'TESTED' AS result,DATEDIFF(millisecond,@Start,SYSUTCDATETIME()) AS elapsed_ms,@Rows AS board_rows_unchanged,@Lessons AS lessons_unchanged;
IF @Confirm=@Phrase COMMIT; ELSE ROLLBACK;
END TRY BEGIN CATCH
 IF @@TRANCOUNT>0 ROLLBACK;
 THROW;
END CATCH;
IF @Confirm<>@Phrase AND COL_LENGTH(N'oversight.Commitment',N'ProofEventId') IS NOT NULL THROW 51870,'192 rollback failed',1;
SELECT CASE WHEN @Confirm=@Phrase THEN N'APPLIED' ELSE N'ROLLED BACK: no migration retained' END AS result,@@TRANCOUNT AS open_transactions;
GO
```
