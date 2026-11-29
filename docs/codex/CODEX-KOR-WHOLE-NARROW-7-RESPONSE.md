# kor whole round 7 response

Completed the two requested changes, 12 cases in one new test file, and this response. Local commits: `d8dba6c1` (A, cases alone), `cb9c3840` (B, gate changes); this response is committed last. A was not amended after B began.

Start clock reading: **2026-11-29 23:41:27 UTC**, after reading the brief. End clock reading: **2026-11-29 23:47:56 UTC**, at response finalization before its commit (6 minutes 29 seconds between readings). TEMP/TMP stayed unchanged. No full-suite run, push, installation, deployment, live database write, or other-machine operation.

Before adding cases I searched the permitted WholeGate test files for review handling, holes, result rereads and brief handling, and listed the existing whole briefs/responses in `docs/codex`. Existing prior art was `WholeLedger.Add`, `WithoutReviewQuotes`, the transcript's result provenance, and round 6.2's named-record renewal. The fix uses those paths. Production reads stayed within WholeGate.cs, WholeTranscript.cs and Program.Whole.cs; direct transcript inspection was confined to the specified ranges and their calls/results. The first 1,390 lines were copied inside this worktree for the replay verb.

Change 1: `Kor.Operations.Framework/Whole/WholeGate.cs:1206` snapshots holes from earlier calls, compares their keys after whitespace collapse/trim with ordinal case-insensitive equality, and reuses a matching flag. Undischarged holes renew their call window. Original line/key, brief provenance, accounting and discharge remain intact. Numeric failures still use the existing add/supersede rules. Two identical failing runs still create **two flags**; accounting for the first does not account for the second. Named-record cuts retain round 6.2 behavior.

Unequal clipped keys remain separate, even when one is a prefix of another. I checked the printed-key window and the brief's 160-character clipping and pinned this boundary in a case. Equal brief/printed keys reuse the brief flag. This does not add prefix, substring or semantic matching, or deduplicate new brief writes or repetitions originating within one call.

Change 2: `WholeGate.cs:663` recognizes bare, single-quoted and double-quoted `plan_review_guard.py` paths. At `WholeGate.cs:688`, review processing removes the single-quoted words in the bounded `SETTLED BY THE GUARD: the answer says '...' about its own search,` form. It preserves current findings outside that quotation, including later text on the same line. The reviewer's own unchecked-source sentence remains a hole. CHECKS / ALLOWS / DOES NOT CATCH are updated at `WholeGate.cs:72` and `WholeGate.cs:136`.

Cases are in `Kor.Operations.Framework.Tests/WholeGateRound7Tests.cs`. The final cases-only version was run against production code identical to `6b8ce89f`, before B started:

| Case / source line | Cases | Base | Fixed |
|---|---:|---|---|
| Actual L929/L933 and L1368/L1375 commands/results, parsed with original call lines; one hole, then disclosure (`:48`) | 1 | FAIL: two flags | PASS |
| Third print after NOT CHECKED or NOT OPENED accounting (`:65`) | 2 | FAIL: W1 returns | PASS |
| Case/whitespace equality; earlier-call boundary and repeated lines in reread (`:81`) | 1 | FAIL: two flags | PASS |
| Expired window, new turn, renewed open hole; later opening survives reread (`:95`) | 1 | FAIL: two flags | PASS |
| Different unchecked sentence in reread remains a fresh hole (`:119`) | 1 | FAIL: three instead of two | PASS |
| Repeated failing count stays fresh (`:132`) | 1 | PASS | PASS |
| Repeated named-record cuts and subsequent whole read (`:147`) | 1 | PASS | PASS |
| Equal brief key reused; unequal clipped prefix stays separate (`:161`) | 1 | FAIL: equal key duplicated | PASS |
| Plan guard's attributed clauses, current findings, settle quotation, reviewer hole and changed-file rerun; three path quoting variants (`:186`) | 3 | FAIL: quoted document deficit counted | PASS |

Thus **10 of 10 cases asserting new behavior were red**, and **2 of 2 compatibility cases were green**, on the base. The first test draft mistakenly used NOT CHECKED for a brief-written hole; reading `BriefHole` showed that brief writes use the narrower out-of-scope vocabulary. I corrected the fixture to OUT OF SCOPE and reran before committing A. No gate change was made to accommodate that fixture.

Gate-only command, run without a pipeline in Debug:

```powershell
dotnet test 'Kor.Operations.Framework.Tests\Kor.Operations.Framework.Tests.csproj' -c Debug --filter 'FullyQualifiedName~WholeGate' -nologo --logger 'trx;LogFileName=round7-fixed.trx' --results-directory '.codex-whole7\fixed-tests'
```

The base run used the same project/filter with `round7-base.trx` and `base-tests`. Base: **281 passed / 10 failed / 291 total**. Fixed: **291 passed / 0 failed / 291 total**. Existing rounds: **279 of 279 passing in both**; an ordinal name/outcome multiset comparison found **0 differences**. No existing case's verdict changed. The replay Framework DLL also contains the new settle regex's UTF-16 text. `git diff --check` passed.

Replay command, executed once before the fix and once after the Debug rebuild:

```powershell
dotnet 'Kor.Operations.Framework.Cli\bin\Debug\net8.0-windows\kor.dll' whole --replay '.codex-whole7\b29f5df2-first-1390.jsonl'
```

Both executions exited 0. The base production source matches `6b8ce89f`; the new source is B. After verification, the temporary `.codex-whole7` directory was moved inside this worktree to the ignored `Kor.Operations.Framework.Tests/bin/Debug/net8.0-windows/whole-round7-evidence/`. It retains the transcript copy, both replay outputs and both final TRX reports; the commands above record their original execution paths.

| Replay measure | Old | New |
|---|---:|---:|
| Flags/holes | 6 | 5 |
| Door moments | 10 | 10 |
| Refusals | 3 | 2 |
| W1 refusals | 2 | 2 |
| W3 refusals | 2 | 1 |

Every changed replay output line is listed below. The L1093 W1 and L1353 W3+W1 refusal lines are unchanged.

```diff
-REFUSE b29f5df2-first-1390.jsonl L1386 Board (PowerShell) W3: L1368 `PDF renders as one page with the new text. No blocking faults. Not checked: V34.zip on the`
-REPLAY b29f5df2-first-1390.jsonl: 6 flags/holes in the ledger, 10 door moments, 3 refused.
+REPLAY b29f5df2-first-1390.jsonl: 5 flags/holes in the ledger, 10 door moments, 2 refused.
-TOTAL 1 transcripts: 6 flags/holes, 10 door moments, 3 refused; by rule: W1 2, W3 2
+TOTAL 1 transcripts: 5 flags/holes, 10 door moments, 2 refused; by rule: W1 2, W3 1
```

The replay's `Comply` forgives named flags after a refusal. Consequently the original L929 hole is already forgiven when L1368 repeats it; reusing it removes L1386's extra refusal. This does not establish that a live NOT CHECKED line opens a hole: disclosure still lifts W1 only, and an undischarged hole still blocks W3. The cases explicitly pin that distinction.

Rule 11: the class is repeated observations of one text-keyed exclusion creating additional obligations. Cases compare key equality, flag identity/count, accounting/discharge, window renewal, W1/W3 decisions and review quotation boundaries. Controls compare different holes, counts, record cuts and clipped keys. The replay compares aggregate ledger/door/refusal counts and every printed refusal line for this bounded transcript. It does not compare every internal ledger field, execute historical commands, verify reviewer honesty or actual source coverage, test hook/database wiring, or examine the held-back session. A same-class fault still missed is a second reviewer rewording the same exclusion; unequal clipped keys also remain separate. These limits are stated in the test summary and gate comment.

Corrections/clarifications to the brief: the checked-out HEAD was `19938973`, two brief-only commits above `6b8ce89f`; production gate/replay code was unchanged. L929 and L1368 are call locations; their returned outputs are L933 and L1375. Bare quoted `'not checked'` was already suppressed by Readings even without review recognition; the new settle case also quotes `'the source was not checked'`, which exposes the broader quotation fault. The missing plan-guard classification is independently exercised by an attributed document count. The suggested refusal-row IDs were not checked against the database, in accordance with the read bound; the supplied transcript itself shows the three-to-four duplication.
