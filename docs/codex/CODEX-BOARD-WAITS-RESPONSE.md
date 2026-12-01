# CODEX-BOARD-WAITS — response, 30 Nov 2026

Implemented on `board-waits`, only in `C:\VIsual Studio Projects\Operations-board-waits`. Live board reads now check literal dependencies in `BlockedOn` and show UNBLOCKED / WAIT AS PROSE immediately below the source header. There is no table, migration, lane_row change, install, push, or persistent settings/hook change. Production reads are SELECT-only; the tests' own writes roll back.

Goal: expose mechanically met board waits. Done-when: the cases fail before the change, pass after it, and the built executable shows the requested blocks and acceptable timing. Budget: the brief's approximately 40 minutes, scoped Board*/Start* tests, read-only live probes.

The three commits are:

| Commit | Contents |
|---|---|
| A `0a0e8742` | Cases first: 25 assertion failures, zero passes, against unchanged production code. |
| B `31916574` | Parser, evaluation, read/render wiring, bounded repository lookup, and four additional integration/edge cases. |
| C | This response-only commit, directly after B; its hash is supplied in the final hand-back. |

The incoming branch also contained `a0b8e7c8`, the brief-only commit. `git diff --quiet 267bfdba 0a0e8742 -- Kor.Operations.Framework Kor.Operations.Framework.Cli` returned 0: commit A's production code is identical to the specified baseline. Local commits used `git write-tree`, `git commit-tree`, and `git update-ref`; the installed post-commit hook calls `kor capture-git` and would write `brain.Event`, contrary to this brief. No hook or configuration was edited.

I searched `Kor.Operations.Framework`, its Board*/Start* tests, `tools/`, and `docs/codex/` for board waits, unblocked handling, timing examples, and existing Git/repository helpers. I also read the existing commitment schema in the Drafter migration source to verify `ClosedAtUtc`. Reused `BoardState`/`BoardRender`, `Git.Exec`, the `CopiesCheck` ancestor-exit convention, and `RepoLocator.Find`. `FreshnessReport.RepoDirs` is an output of record freshness, not a globally available map: the board builds the same leaf-to-directory map through that existing resolver, only for requested repositories. It never runs or writes record freshness.

The parser decisions are explicit:

| Input | Targets / decision |
|---|---|
| `row 1390 (v6 after ...)` | 1390 |
| `rows 1600 and 1599` | 1600, 1599 |
| `row 2087 (port g4 ...) ... rows 2099/2110` | 2087, 2099, 2110. Slash is a list separator; checking only 2099 could falsely report completion. |
| `The next FileSync deploy (with row 8519, ...)` | 8519. Kept as a literal **with mention**, not proof that the text expresses a wait. |
| `Ian says the password manager is ready` | None; WAIT AS PROSE. |
| `row #1000` on row 1000 | None; self references are removed. Other references in the same list survive. |
| `git:KOR.Drafter:abcdef123@origin/develop` | Explicit repo, 7–40 hexadecimal SHA, safe named ref. |
| `git:abcdef1@main` / `commit abcdef1 on main` | Not targets: there is no owner-to-repository map. The rewrite header explicitly requires `git:<repo>:<sha>@<ref>`. |

Row numbers require at least three digits and a valid Int32. Matching is case-insensitive for row/rows; duplicates collapse; comma, slash, ampersand and `and` separate row lists. Git refs accept ASCII letters/digits/underscore with internal dots, slashes and hyphens; revision expressions and unsafe/invalid ref forms are not interpreted.

A target row is met only for `done` or `dropped`. All named targets must be met. The single extra `WHERE Id IN (...)` SELECT reads only Id, State and ClosedAtUtc on the existing board transaction. Missing dates print `date unknown`. Missing rows and failed reads remain unknown. Git uses the existing runner: exit 0 met, exit 1 unmet, timeout/start failure/other exits unknown. Repeated Git targets are read once per board read. No Git target means no Git lookup or process from this feature.

The existing eight-second board deadline includes connection time; the wait work reserves 250 ms for rendering, caps each Git process at the lesser of one second and the remaining time, and also bounds Git fallback during repository discovery. The SQL command timeout comes from remaining time. The pre-existing outer StartPart timeout/fallback remains in effect.

Unknown checks appear on their row under UNBLOCKED, explicitly marked `unblocked NOT confirmed`, and are excluded from its count. This resolves the brief's requirement to show failures there without declaring an unknown wait met. The two blocks together share the 3,000-character `OwedMax` cap. COMPACT retains both counts and waiter ids; unknown diagnostics retain their reason. Counts survive truncation, which has an explicit omitted-entry notice. Top blocks participate in the width ladder, and the owed/guards/plan tail retains its budget deduction. Every board row remains in the compact listing; as before, an impossible budget smaller than the complete minimum listing can be exceeded rather than lose rows.

The tag-only path adds no owner metadata. Named target rows contribute only id, state and date, never Owner or What. The source row's existing prose is still its own text; this feature does not remove names that someone explicitly wrote into that text.

Validation used Debug and no piped dotnet commands. No full solution/project suite or `kor testdiff` ran.

```powershell
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --filter "FullyQualifiedName~Kor.Operations.Framework.Tests.BoardWait" --logger "trx;LogFileName=board-waits-red.trx"
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --filter "FullyQualifiedName~Kor.Operations.Framework.Tests.BoardWait" --logger "trx;LogFileName=board-waits-green.trx"
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --filter "FullyQualifiedName~Kor.Operations.Framework.Tests.Board|FullyQualifiedName~Kor.Operations.Framework.Tests.Start" --logger "trx;LogFileName=board-start-final.trx"
dotnet build Kor.Operations.Framework.Cli/Kor.Operations.Framework.Cli.csproj -c Debug -nologo
```

| Gate | Result |
|---|---|
| A against baseline | **25 failed, 0 passed.** The reflection adapter makes the missing new API assertion-red while still compiling; the live case independently fails because WAIT AS PROSE is absent. |
| Original cases after B | **25 passed.** Includes parser examples, done/dropped/all-target evaluation, prose and self reference, real Git ancestry/non-ancestry, injected timeout/non-1 exit/start failure, missing row/repo, cap/COMPACT, top+tail budgeting, privacy, and live row 2471. |
| Complete new BoardWait classes | **29 passed, 0 failed.** Four extra cases cover mixed row/Git waits and deduplication, owner-tag filtering of results, uncommitted targets visible through the same transaction, and bounded repository-discovery timeout. |
| Final permitted Board*/Start* subset | **286 passed, 2 failed, 288 total.** Both failures reproduce with unchanged baseline product binaries; none is a new failure. |
| Final CLI build | **0 warnings, 0 errors.** The built Framework DLL contains the UTF-16 bytes for both headers and the repo-qualified syntax; final executable probes below confirm behavior. |

The two baseline failures are `StartSplitLiveTests.LiveTheSidePartsPrintSessionStartJsonWithinBudgetAndWriteNothing` (no `LEGACY MEMORY (` heading within the four live pages) and `StartLiveTests.LiveFrameworksStartIsWithinTwiceItsStepZeroBudget` (record-part median **6.88 s baseline / 6.66 s final**, threshold 2.82 s). The latter measures `ModuleState.Load` plus `StartRender.Record`, not this board part.

For comparison I copied the Debug test output into the ignored proof directory and restored the saved baseline Framework/CLI DLLs there. Running only the two affected class names gave **22 passed, those same 2 failed, 24 total**:

```powershell
dotnet vstest Kor.Operations.Framework.Cli/bin/board-waits-proof/baseline-tests/Kor.Operations.Framework.Tests.dll "/TestCaseFilter:FullyQualifiedName~Kor.Operations.Framework.Tests.StartLiveTests|FullyQualifiedName~Kor.Operations.Framework.Tests.StartSplitLiveTests" "/Logger:trx;LogFileName=board-waits-baseline-start.trx"
```

An earlier comparison attempt exposed an overload mismatch in the copied test harness; preserving the original Load/LoadTagged entry points and rebuilding the tests removed it. The final baseline comparison above has only the two actual existing failures. The initial implementation run also caught a namespace/type collision and an oversized-row-number list boundary; both were corrected before the passing gate.

Final built-executable probes ran at approximately **21:55 -07:00, 30 Nov**. `$exe` was the worktree's `Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.exe`; each command used a separate temporary `--cache-dir` under the ignored `Kor.Operations.Framework.Cli/bin/board-waits-proof/` directory. These are the two new blocks only, copied from actual output:

```powershell
$exe = Join-Path (Get-Location) 'Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.exe'
& $exe start --module Framework --part board --owner Framework --text --cache-dir 'Kor.Operations.Framework.Cli/bin/board-waits-proof/final-probe-Framework'
& $exe start --module Framework --part board --owner Operations --text --cache-dir 'Kor.Operations.Framework.Cli/bin/board-waits-proof/final-probe-Operations'
& $exe start --module Framework --part board --owner "Virtual Drafter" --text --cache-dir 'Kor.Operations.Framework.Cli/bin/board-waits-proof/final-probe-Virtual-Drafter'
```

Framework:

```text
UNBLOCKED (0): a row this board waits on is done - start it or rewrite its blocked-on
WAIT AS PROSE (4): blocked on text nothing can check - rewrite it as row N or git:<repo>:<sha>@<ref>
  row 2471 Ian runs Codex on it after CODEX-PROOF-TO-CLOSE returns (both touch lane_row.py)...
  row 2318 Items 1-10 of the 15-issues plan (Framework docs/HANDOVER.md IAN'S PLAN), in Ian...
  row 1646 PARKED 30 Nov by framework-c0 under the per-item budget (one build + one fix rou...
  row 1208 Ian says the password manager is ready (asked 28 Nov: not yet, #140666).
```

Operations:

```text
UNBLOCKED (0): a row this board waits on is done - start it or rewrite its blocked-on
WAIT AS PROSE (29): blocked on text nothing can check - rewrite it as row N or git:<repo>:<sha>@<ref>
  row 8532 Ian raises it with Jim (told 29 Nov 19:1x). Nothing to build until Jim answers.
  row 2443 Ian 27 Nov 20:2x: "3 - hold A8, Jim presses the button Monday". Two Monday 05:00...
  row 1583 Ian: how he wants this raised with the leads
  row 1612 Ian 20 Nov 11:4x: park until BD resumes
  row 1572 Ian: yes or no on the fix
  row 1575 Ian 20 Nov 11:4x: park until BD resumes
  row 1642 Ian 20 Nov 11:4x: park until BD resumes
  row 1638 Ian 20 Nov 11:4x: park until BD resumes
  row 1622 Ian: yes to dropping these three
  row 1617 Ian: when
  row 1641 Ian 20 Nov 11:4x: park until BD resumes
  row 1595 Ian: who holds the renewal
  row 1576 Ian 20 Nov 11:4x: park until BD resumes
  row 1605 Ian: which option
  row 1578 Ian 20 Nov 11:4x: park until BD resumes
  row 1602 Ian: name the RFP
  row 1620 Ian 20 Nov 11:4x: park until BD resumes
  row 1634 Ian: send the brief to Conor
  row 1603 Ian 20 Nov 11:4x: park until BD resumes
  row 1616 Ian: is the plan page enough
  row 1632 Ian or Conor: open the file; Ian: standing route
  row 1597 Ian: archive
  row 1618 Ian 20 Nov 11:4x: park until BD resumes
  row 1611 Ian 20 Nov 11:4x: park until BD resumes
  row 1586 Ian 20 Nov 11:4x: park until BD resumes
  row 1604 Ian 20 Nov 11:4x: park until BD resumes
  row 1577 Ian 20 Nov 11:4x: park until BD resumes
  row 1613 Ian 20 Nov 11:4x: park until BD resumes
  row 1573 Tue 1 Dec: no new BDALERTS row after Mon 30 Nov's digest (about 00:00 UTC 1 Dec)...
```

Virtual Drafter:

```text
UNBLOCKED (0): a row this board waits on is done - start it or rewrite its blocked-on
WAIT AS PROSE (11): blocked on text nothing can check - rewrite it as row N or git:<repo>:<sha>@<ref>
  row 2090 Paused 11 Nov 22:20 BCDT by OverLORD (Ian 22:1x: JM package first). 302N-RUNNER ...
  row 2084 Ian: open Revit with the Drafter Bridge loaded and a document active on KOR-302N...
  row 2198 lead: OK pushing local merge b2053418 (fs01/port-g5b into port-g2, review 2453 A...
  row 2201 context limit: a fresh g5b-2 session continues from docs/port-need-evidence/port...
  row 2202 lead: (a) merge_pdfs - MuPDF insert_pdf keeps 201 of 268 annots of Jim's markup ...
  row 2070 Ian STOP 16:36 (#133507)
  row 2007 (RESET-6b 23:55) OverLORD look at the regenerated pictures; then Omar or JM uses...
  row 53 after the WallNetwork gate (board 52) is judged; KorStandards reads wait for the...
  row 54 ee's call on the order; KorStandards reads wait for the window to end
  row 67 Virtual Drafter deferred it on KOR-302N while Halifax runs 9 and 10 are live. Th...
  row 19 1.0.57 on 302N
```

The commands include helper rows, as the normal board does. Counting the complete captured outputs gives:

| Owner | Open rows | Nonempty BlockedOn | WAIT AS PROSE | Has row targets | UNBLOCKED |
|---|---:|---:|---:|---:|---:|
| Framework | 10 | 4 | 4 | 0 | 0 |
| Operations | 74 | 32 | 29 | 3 | 0 |
| Virtual Drafter | 115 | 14 | 11 | 3 | 0 |
| Total | 199 | 50 | 44 | 6 | 0 |

Row **2471** is present in WAIT AS PROSE as requested. All 44 prose entries fit the respective full-text top blocks in these probes. The 29-entry Operations block is substantial; this is the noise count for the coordinator to judge. These observations do not imply that none of the prose conditions has been met. The quoted blocks were checked against captured output, ignoring only line-ending differences.

Timing used saved baseline and final Debug executables, the Framework board command above, one unmeasured warmup per version, **20 measured launches per version**, alternating before/after and after/before. Each launch had a fresh temporary cache directory; output was captured and checked for a live board, with the new headers checked on the final version. No build or test ran during this comparison. Wall time includes process startup, connection/read, render, and cache write.

| Version | Median | Min–max |
|---|---:|---:|
| Before | 611.2471 ms | 558.6101–731.7479 ms |
| After | 618.52345 ms | 572.3900–758.4492 ms |
| Increase | **7.27635 ms (0.00728 s)** | **Below 0.15 s** |

The initial pre-edit 20-run median was 644.0686 ms; the paired comparison above controls drift better. Ordered-by-run samples, rounded here to three decimals, are retained for review:

```text
before ms: 625.685, 610.485, 637.867, 665.602, 656.444, 620.610, 601.855, 608.436, 731.748, 626.246, 612.009, 596.837, 558.610, 635.307, 581.013, 600.647, 565.336, 612.479, 607.342, 603.482
after ms:  584.398, 712.894, 758.449, 649.404, 689.149, 640.924, 617.989, 649.928, 751.553, 626.161, 617.497, 619.058, 576.819, 588.465, 577.074, 584.281, 611.592, 572.390, 598.016, 628.018
```

Coverage is literal dependency detection, current row status/Git ancestry, honest unknowns, same-connection read-only evaluation, and render/privacy/budget behavior. It does **not** check prose meaning, waits in What or Budget (including row 1793's “Next after row 1569”), whether a done/dropped row actually delivered, whether a Git change was deployed, or remote freshness beyond the locally available ref. A same-class fault it still misses is an incidental “with row 8519” mention being treated as a dependency; similarly, an unmet prose condition alongside a completed row reference is not understood. The new code and test headers state these limits.

Scorecard: one session; zero full-suite runs, installs, pushes, or retained database writes; 25 required cases proved red then green, four additional cases green; checks caught the implementation/compiler and comparison-harness issues before hand-back. No user decision was needed. Token/dollar cost is not exposed by this environment. Review focused on the single target SELECT, timeout paths including discovery, header counts versus unknowns, compact row retention, and the baseline failure comparison.
