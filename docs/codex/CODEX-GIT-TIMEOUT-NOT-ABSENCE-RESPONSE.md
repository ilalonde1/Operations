# Git timeout is unknown, never absence — row 1521

Work stayed in `C:\VIsual Studio Projects\Operations-git-timeout`, branch `git-timeout`.
No full suite, solution build, push, installation, settings/hook changes, or direct database writes.
Live tests used their own rolled-back transactions; commits ran the installed hooks normally.

Commits:

- A: `b486da35` — cases first, red: 39 failed / 2 passed / 41 total.
- B: `fc685062` — implementation, stable K4 citations, and the capture integration fix.
- C: this response commit, `docs: record git timeout audit and red-green proof`.

The starting HEAD was `9a8992a1`, not `07c8c6cf`: its two intervening commits changed only the supplied brief.
`git diff --stat 07c8c6cf..9a8992a1` reported that one Markdown file. The production behavior tested red was
therefore exactly the `07c8c6cf` behavior. A adds only the tests, an internal execution-context-local
`Git.TestRunner` override, and capture of the stderr already being drained. No decision branch was fixed in A.
`git diff --name-only 07c8c6cf..b486da35 -- Kor.Operations.Framework Kor.Operations.Framework.Cli` names only
`Capture/Git.cs`; its changes are those mechanical test facilities.

I searched the Framework/CLI git callers, existing K4/Freshness/Start/CopiesCheck tests, `docs/codex` timeout briefs,
and `tools` git/verification tooling. The reusable facilities were `TempRepo`, `BrainDb.OpenRolledBack`,
the existing `Git.Result`/`Exec` runner, `InternalsVisibleTo`, and `tools/verify_built_strings.py`.

**Behavior and the three outcomes**

`At`, `BlobAt`, `Verify`, and `TopLevel` now use `Exec` directly or through its checked helpers.
The refusal remains `RecordRefusedException`. For example:

```text
could not check a.md at <commit> in <repo>: git timed out after 5 s - nothing is claimed about the file; run it again
```

Other unknown outcomes identify `failed (exit X)`, `could not start or complete`, or an invalid answer with exit 0.
The refusal does not echo arbitrary stderr, so fatal diagnostics cannot introduce an absence claim into it.

The three-way protocol is **SHA / null / RecordRefusedException**, preserving `BlobAt`'s existing API and the
required refusal type. SHA means present, null means confirmed non-file, and the exception means unknown.
The boolean adapter `Program.TrackedIn` now catches only `Relative`'s path-validation refusal; it propagates
git's unknown outcome through `SplitGitSource`. A timed-out suffix probe cannot reinterpret `a.md@sha` as a
literal filename at HEAD. Tests cover its top-level, blob, and type branches separately.

The internal `AsyncLocal` runner override returns an injected `Git.Result` only for the selected argv;
every other command runs real git. A scoped test helper restores the previous override. It is not an environment
variable, config switch, or process-wide runner replacement. Timeout cases inject `Expired=true` independently
at each branch and assert that the branch was reached. `CopiesCheckTests` also exercises real `Exec` expiry.

Only these negative signatures are accepted by source validation, all established with real git in temporary repos:

| Command | Confirmed negative answer |
|---|---|
| `rev-parse --verify --quiet <spec>` | Exit 1, empty stdout **and** stderr, not expired; proven for missing commit and missing path. |
| `rev-parse --show-toplevel` | Exit 128, empty stdout, exact stderr `fatal: not a git repository (or any of the parent directories): .git`. |
| `rev-parse --show-toplevel` in a bare repo | Exit 128, empty stdout, exact stderr `fatal: this operation must be run in a work tree`. |
| `cat-file -t <sha>` | Successful `tree`, `commit`, or `tag` means not a file; the real root-tree control proves the directory case. Other errors are unknown. |
| `ls-files --error-unmatch -- <path>` | Exit 1, empty stdout, exact two-line pathspec diagnostic ending `Did you forget to 'git add'?`. |

The child git process uses `LC_ALL=C` for these exact diagnostic comparisons; no persistent settings change.
Exit 128 by itself is never absence. Dubious ownership, bad object/tree diagnostics, start failure, exit 1 with
error stderr, and malformed successful output all have regression cases. A present file still returns the
same source; a genuinely missing file still says `is not tracked`.

**Audit: 15 of 33 qualified `Git.Run` call sites changed**

Counted with `git grep -n 'Git\.Run(' 07c8c6cf -- Kor.Operations.Framework Kor.Operations.Framework.Cli`.
The final search has 18 remaining calls. Line numbers below identify the original caller at `07c8c6cf`;
the final column identifies the changed code. `F` means `Kor.Operations.Framework/`; `CLI` means
`Kor.Operations.Framework.Cli/`.

| Original caller | Why changed / timeout case | Final location |
|---|---|---|
| F `Records/RecordStore.cs:80`, `At` commit | Null falsely said not a commit; `EachTimeoutIsUnknown(At,commit)`. | `RecordStore.cs:84` |
| F `Records/RecordStore.cs:110`, `BlobAt` rev-parse | Null falsely said not tracked upstream; At/Verify/BlobAt blob cases. | `RecordStore.cs:116` |
| F `Records/RecordStore.cs:112`, `BlobAt` cat-file | Failed type read became non-file; At/Verify/BlobAt type cases. | `RecordStore.cs:118` |
| F `Records/RecordStore.cs:126`, `Verify` commit | Null falsely said not a commit; Verify commit case. | `RecordStore.cs:138` |
| F `Start/HandoverState.cs:51`, blob | Null said not in HEAD; `HandoverDoesNotClaimMissingOrDirty(blob)`. | `HandoverState.cs:57` |
| F `Start/HandoverState.cs:53`, cat-file blob | Already reported unreadable; now retains timeout/exit/context consistently; handover type case. | `HandoverState.cs:59` |
| F `Start/HandoverState.cs:56`, hash-object | Null marked a readable handover dirty; handover hash-object case. | `HandoverState.cs:61` |
| F `Enroll/EnrollCheck.cs:342`, hooks path | Null printed no hooks folder/not a repo; `EnrollmentDoesNotClaimHooksMissing`. | `EnrollCheck.cs:342` |
| F `Records/IssueCheck.cs:183`, HEAD | Null made query checks say repo not on this machine; query rev-parse case. | `IssueCheck.cs:187` |
| F `Records/IssueCheck.cs:184`, status | Same false missing-repo claim; query status case. | `IssueCheck.cs:190` |
| CLI `Program.Knowledge.cs:234`, lesson ls-files | Null falsely said not tracked; `LessonCheckDoesNotClaimUntracked`. | `Program.Knowledge.cs:234` |
| CLI `Program.Knowledge.cs:248`, source HEAD | Null skipped dirty validation and permitted a record; record-head case. | `Program.Knowledge.cs:255` |
| CLI `Program.Knowledge.cs:249`, source status | Null was treated as clean and permitted a record; record-status case. | `Program.Knowledge.cs:258` |
| CLI `Program.Knowledge.cs:342`, issue status | Null was treated as clean and permitted an issue; issue-status case. | `Program.Knowledge.cs:351` |
| CLI `Program.Knowledge.cs:403`, HEAD message | Null printed HEAD names no issue; `CommitCheckDoesNotClaimHeadNamesNoIssues`. | `Program.Knowledge.cs:413` |

The 18 unchanged qualified callers, with original lines:

| Caller | Null behavior retained |
|---|---|
| F `Capture/ClaudeCapture.cs:95` | Best-effort repo/commit capture; omit unavailable metadata. |
| F `Capture/SessionCapture.cs:48` | Best-effort repo/commit capture. |
| F `Capture/GitCapture.cs:60`, user.name | Optional author fallback. |
| F `Capture/GitCapture.cs:77`, log | Partial capture metadata. |
| F `Capture/GitCapture.cs:86`, parent diff-tree | Capture whatever paths were obtained. |
| F `Capture/GitCapture.cs:87`, root diff-tree | Same best-effort capture. |
| F `Capture/GitCapture.cs:103`, HEAD | Optional merge capture metadata. |
| F `Capture/GitCapture.cs:104`, ORIG_HEAD | Optional merge capture metadata. |
| F `Capture/GitCapture.cs:107`, diff-tree | Best-effort merge path summary. |
| F `Capture/GitCapture.cs:108`, subject | Optional merge subject. |
| F `Capture/GitCapture.cs:124`, HEAD | Optional checkout metadata. |
| F `Capture/GitCapture.cs:126`, branch | Optional checkout branch. |
| F `Records/Freshness.cs:77`, hash-object | Returns null HeadTree, becomes Unverifiable and is not written stale. |
| F `Records/Freshness.cs:209`, ls-tree | Returns null HeadTree, same Unverifiable/no-write behavior. |
| F `Enforce/CoordinatorRoleGuard.Paths.cs:89`, status | Refuses cleanup eligibility; no absence/staleness claim. |
| F `Enforce/CoordinatorRoleGuard.Paths.cs:91`, HEAD | Refuses cleanup eligibility. |
| F `Enforce/CoordinatorRoleGuard.Paths.cs:93`, remote branches | Refuses cleanup eligibility. |
| F `Enforce/CoordinatorRoleGuard.Paths.cs:106`, worktree check | Refuses cleanup eligibility. |

Inside `Git.cs`, there were **two additional git queries** using unqualified `Run`: `TopLevel:111` (changed to
checked `Exec`, final lines 120–131), and `HeadFast:218` (retained, final line 263). `HeadFast`'s null means unreadable:
Freshness returns an unverifiable tree, Handover reports it could not read HEAD, and start summaries retain unknown
metadata. There is also one unqualified forwarding invocation at old line 14, not a separate git query. The two
`Run` declarations and `Task.Run` are not additional git calls.

Other propagation changes: `Program.TrackedIn` (final lines 343–352), the Handover read boundary, and
`TestRunIssues.Evidence` (final lines 79–92). The latter converts a refusal back into its existing error result with
no commit: capture neither records evidence nor opens a regression. K4's source and memory read-back tests now
capture one `GitSource` at their start, cite its fixed commit explicitly, and compare against that same source.

**Red then green, case by case**

These are the red run's actual messages (temporary directory prefixes shortened to `<temp>` only).
All cases in this table fail at A and pass at B. Source checks at B assert `could not check`, timeout duration,
path/revision context, and absence of the three prohibited absence phrases.

| Timeout case | Red observation |
|---|---|
| At / top | `<temp>\kor-zz-repo-0d55e847 is not inside a git work tree` |
| At / commit | `'74006e74c8a400b318186c9920766b642c23ead6' is not a commit in kor-zz-repo-514267bd` |
| At / blob | `a.md is not tracked at 23c14a22c9 in kor-zz-repo-f4e62849 - commit it, then cite the commit` |
| At / type | `a.md is not tracked at 66fd26bda0 in kor-zz-repo-38d83a9a - commit it, then cite the commit` |
| Verify / top | `<temp>/kor-zz-repo-1bc1511e is not inside a git work tree` |
| Verify / commit | `1c8103975a2bc89651e775bb30ed11f6447c6c9c is not a commit in kor-zz-repo-00c234dc` |
| Verify / blob | `a.md is not tracked at dd34f6b46c in kor-zz-repo-70e993e1` |
| Verify / type | `a.md is not tracked at 93cb4819ca in kor-zz-repo-2bce9c12` |
| BlobAt / blob | `BlobAt returned: null`; no refusal. |
| BlobAt / type | `BlobAt returned: null`; no refusal. |
| Handover / blob | `Why=a.md is not in HEAD a1865d4; Dirty=False` |
| Handover / cat-file blob | `Why=git could not read blob d28714c; Dirty=False` (unknown, but lacked the requested detail). |
| Handover / hash-object | `Why=null; Dirty=True` |
| Lesson / ls-files | `--check a.md is not tracked by git in <temp>/kor-zz-repo-751d8591: commit the check, then cite it` |
| Enrollment / hooks | `no git hooks folder (not a git repo)` |
| Query check / HEAD | `the repo of lane kor-zz-repo-3fce7096 is not on this machine (a check event cites a commit)` |
| Query check / status | `the repo of lane kor-zz-repo-41e29ed3 is not on this machine (a check event cites a commit)` |
| Commit check / log | Exit 0: `kor check: HEAD names no #issue` |
| Record / HEAD | Exit 0: `recorded brain.Memory #143560: zz-git-timeout finding record-head` (rolled back). |
| Record / status | Exit 0: `recorded brain.Memory #143561: zz-git-timeout finding record-status` (rolled back). |
| Issue / status | Exit 0: `recorded issue #143562: zz-git-timeout issue - check source: a.md; record event #79535` (rolled back). |
| Suffix / top | `parsed: (a.md@5d264fcd6cfddb89b6c70f0afbac975864e9d39e, HEAD)` |
| Suffix / blob | `parsed: (a.md@5634e1852fb25346ab68bbfbd6a8b39d8cfa52c9, HEAD)` |
| Suffix / type | `parsed: (a.md@25ff74fbc163699cc7e43308b3ab5c9787baeac4, HEAD)` |

The remaining 15 red cases also pass at B: fatal exit 128 at top/commit/blob/type (4); could-not-start at those four
branches (4); exit 1 with error stderr at commit/blob (2); malformed success at top/commit/blob/type (4); and a real
nonexistent working directory (1). The two real-git control tests pass both before and after. They establish present
source/Verify behavior, absent path/revision behavior, directory-not-file behavior, and nonrepo/bare-repo signatures.

**Filtered verification**

Final Debug class-filtered run: **288 passed / 0 failed / 0 skipped / 288 total**, 1 minute 39 seconds.

Before: 247 passed / 0 failed. A: 2 passed / 39 failed. The first targeted green run: 41 passed / 0 failed.
The first combined run: 287 passed / 1 failed, specifically
`K5bTests.LiveAFailWhereGitCannotReadRecordsNothingAndOpensNothing`; this caught the capture adapter's uncaught
refusal and led to the `TestRunIssues.Evidence` fix. The final combined result is recorded above.

| Class | Existing baseline passed/total | A passed/failed | B passed/total |
|---|---:|---:|---:|
| CopiesCheckTests | 25/25 | — | 25/25 |
| EnrollCheckTests | 56/56 | — | 56/56 |
| FreshnessTests | 32/32 | — | 32/32 |
| K4Tests | 21/21 | — | 21/21 |
| K5bTests | 25/25 | — | 25/25 |
| ResumeFreshnessTests | 41/41 | — | 41/41 |
| StartAgeTests | 38/38 | — | 38/38 |
| StartStateTests | 9/9 | — | 9/9 |
| RecordStoreGitTests | new | 2/25 | 27/27 |
| GitCallerTimeoutTests | new | 0/14 | 14/14 |

`ResumeFreshnessTests` is included because the explicit `~FreshnessTests` filter matches it too. No unfiltered
test command was used. Each command built only the Framework test project and its Framework/CLI references in Debug.

Commands run (PowerShell; none was piped):

```powershell
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter 'FullyQualifiedName~K4Tests|FullyQualifiedName~FreshnessTests|FullyQualifiedName~StartStateTests|FullyQualifiedName~StartAgeTests|FullyQualifiedName~K5bTests|FullyQualifiedName~EnrollCheckTests|FullyQualifiedName~CopiesCheckTests' --logger 'trx;LogFileName=git-timeout-before.trx' --results-directory TestResults/git-timeout -nologo
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter 'FullyQualifiedName~RecordStoreGitTests|FullyQualifiedName~GitCallerTimeoutTests' --logger 'trx;LogFileName=git-timeout-red.trx' --results-directory TestResults/git-timeout -nologo > TestResults/git-timeout/red.log; exit $LASTEXITCODE
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter 'FullyQualifiedName~RecordStoreGitTests|FullyQualifiedName~GitCallerTimeoutTests' --logger 'trx;LogFileName=git-timeout-green.trx' --results-directory TestResults/git-timeout -nologo
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter 'FullyQualifiedName~K4Tests|FullyQualifiedName~FreshnessTests|FullyQualifiedName~StartStateTests|FullyQualifiedName~StartAgeTests|FullyQualifiedName~K5bTests|FullyQualifiedName~EnrollCheckTests|FullyQualifiedName~CopiesCheckTests|FullyQualifiedName~RecordStoreGitTests|FullyQualifiedName~GitCallerTimeoutTests' --logger 'trx;LogFileName=git-timeout-final.trx' --results-directory TestResults/git-timeout -nologo
python tools/verify_built_strings.py Kor.Operations.Framework/bin/Debug/net8.0-windows/Kor.Operations.Framework.dll -s 'could not check ' -s 'timed out after ' -s 'failed (exit ' -s ' - nothing is claimed about the file; run it again'
git diff --check
git diff --stat 07c8c6cf..HEAD
```

The first combined run used the final filter with `git-timeout-after.trx`. The initial red run was also run without
redirection; after adding malformed-output/top-level controls and improving null-result logging it was rerun as
shown. The handover cat-file predicate in B was narrowed to the original `cat-file blob` call explicitly.
TRX files and the red log remain under ignored `TestResults/git-timeout/`.

Built artifact proof: `verify_built_strings.py` read **1,110,016 bytes** from the final Debug Framework DLL and
found all four UTF-16LE literal fragments, including the complete fixed suffix. The path, revision, repository,
duration/exit are interpolated, so the compiled literals are checked as fragments rather than inventing one
contiguous full message literal. Exit 0: `RESULT: all strings present in every file`.

**Header text and limits**

`Capture/Git.cs` (class header and `Run` header):

```text
Runs git as a child process (argv, no shell) with a hard timeout. A git that fails, exits non-zero or overruns gives
null from Run - suitable only for best-effort capture, never evidence of absence. Source checks use Exec and
verb-specific exit/stdout/stderr signatures; timeout, start failure, other errors and malformed output refuse as
"could not check". Covers the process/output deadline, not the truth of git's answer or filesystem-only probes.
Same-class miss: a git that answers wrongly but in time with a plausible success/absence signature is still believed.

Best effort only: null means unknown, NOT absent. Use Exec for absence/staleness decisions.
```

The added git-specific `RecordStore` header (its existing writer/transaction header is retained):

```text
Git coverage: At/BlobAt/Verify distinguish confirmed absence from timeout, start failure, fatal errors and malformed
answers at top-level, commit, blob and type reads. BlobAt returns SHA / null (confirmed non-file) / throws
RecordRefusedException (unknown); boolean callers must propagate that third outcome. Does not prove the content's
meaning or guard external writers. Same-class miss: a git that answers wrongly but in time is still believed.
```

A git that answers **wrongly but in time is still believed** when its answer matches the accepted shape. The
change does not validate semantic truth, handle SHA-256 repositories (the existing source contract is 40-hex),
fix filesystem-only `File.Exists`/metadata probes, or make multi-command working-tree reads atomic. Best-effort
capture summaries can still be partial. Unknown failures are deliberately not retried automatically. Tests inject
runner outcomes to prove each caller's interpretation; they do not reproduce a loaded machine's exact scheduling.

**Diff from the requested base**

`git diff --stat 07c8c6cf..HEAD`, measured at B (`fc685062`), before adding this response-only C commit:

```text
 Kor.Operations.Framework.Cli/Program.Knowledge.cs  |  22 ++-
 Kor.Operations.Framework.Cli/Program.cs            |   7 +-
 .../GitCallerTimeoutTests.cs                       | 139 +++++++++++++++++
 Kor.Operations.Framework.Tests/K4Tests.cs          |  12 +-
 .../RecordStoreGitTests.cs                         | 166 +++++++++++++++++++++
 Kor.Operations.Framework/Capture/Git.cs            |  57 ++++++-
 Kor.Operations.Framework/Enroll/EnrollCheck.cs     |   7 +-
 Kor.Operations.Framework/Records/IssueCheck.cs     |  23 +--
 Kor.Operations.Framework/Records/RecordStore.cs    |  26 +++-
 Kor.Operations.Framework/Records/TestRunIssues.cs  |   7 +-
 Kor.Operations.Framework/Start/HandoverState.cs    |  15 +-
 docs/codex/CODEX-GIT-TIMEOUT-NOT-ABSENCE.md        |  70 +++++++++
 12 files changed, 508 insertions(+), 43 deletions(-)
```

The 70-line brief predates this work. C adds only this response; the final `07c8c6cf..HEAD` stat is also run after C.

## Round 2

Restored `TopLevel(dir)` and `TopLevelFast` to their base best-effort contract. The three-way API is explicitly
named `TopLevelChecked(dir, path, rev)`: folder / null for confirmed absence / `RecordRefusedException` for unknown.
This section supersedes round 1's description of `TopLevel` and its exact-string non-repo signatures.

Work stayed in the requested worktree and branch. Starting HEAD was `210285de`, the supplied round-2 brief commit
on top of `0f9ad751`. No full suite, solution build, push, install, persistent settings/hook changes, or direct DB
writes. Live tests used their existing rolled-back transactions; commits ran the installed hooks normally.

- A2: `e6ed034e` — tests first, unchanged production code: 20 failed / 21 passed / 41 selected.
- B2: `300dbcf9` — restore discovery, name the checked API, preserve checked callers, repair non-repo hooks lookup.
- C2: this response commit, `docs: append round 2 git discovery audit and proof`.

Goal: restore discovery compatibility without reviving source-validation false absence. Done when the requested
callers and genuine non-repos are covered, regressions fail before the fix, the expanded filtered run passes,
and the caller audit is complete. Budget: one fix round, approximately 40 minutes, local source/artifacts and the
requested filtered tests only. I searched the timeout response, Framework/CLI `TopLevel`/`TopLevelFast` callers,
capture/freshness/enrollment tests and `tools` verification tooling; reused `TempRepo`, `GitFault`,
`BrainDb.OpenRolledBack`, and `verify_built_strings.py`.

**Coordinator baseline, read before changes**

`obj/gt-live.log` and `obj/coord/gt-live.trx`: 2,287 passed / 5 failed / 2,292 total, 5 m 52 s, Release.
The supplied failures were:

- `StartPagesLiveTests.TheLanesWholeMemoryIsOnThePagesAndWithinTheWiring(Framework, Framework)`: needs 49 pages; 40 wired.
- The same test for `(KOR.Drafter, KOR.Drafter)`: needs 88 pages; 40 wired.
- `FileMemoryLiveTests.LiveEveryImportedMemoryIsOnTheMemoryPartOnceAndGoesStaleWhenItsFileChanges`: missing `LEGACY MEMORY (4 rows imported from the f...` in output.
- `StartSplitLiveTests.LiveTheSidePartsPrintSessionStartJsonWithinBudgetAndWriteNothing`: missing `LEGACY MEMORY (` in output.
- `StartLiveTests.LiveFrameworksStartIsWithinTwiceItsStepZeroBudget`: median 3.99 s.

These are the recorded pre-round-2 failures. Those full-suite classes were not rerun or claimed fixed.

**Behavior and compatibility**

`TopLevel` again uses the base `Run` / trim / empty-to-null behavior. `TopLevelFast`'s implementation is unchanged;
its fallback inherits that null contract. The checked form accepts a completed exit 128 with empty stdout and
stderr **containing** `not a git repository`, ordinal case-insensitive. Mount-point wording and capitalization
variants are tested. The same exit/stdout guards and containment preserve `this operation must be run in a work tree`
for bare repos. `LC_ALL=C` remains scoped to the child process. There is no filesystem-absence shortcut: a timeout
stays unknown even in a directory with no `.git` up its parent chain.

`HooksDir` applies the shared non-repo predicate to its own `rev-parse --git-path hooks` result. A real non-repo
returns null again, so `GitHookFindings` returns exactly `no git hooks folder (not a git repo)`. Timeout, start
failure, other fatal exits and empty successes still refuse. Successful bare-repo hooks lookup does not need a
work tree and is not routed through `--show-toplevel`. `RepoLocator`'s header now explains best-effort discovery and
that null is not proof of absence. `MalformedSuccessIsUnknown` now asserts `fault.Hits > 0` for every branch.

Compatibility detail verified against base source: `GitCapture.Build` and `CommitAt` already throw
`InvalidOperationException("<dir> is not inside a git work tree")` on null at `07c8c6cf`. The CLI hook catches that,
logs it, and exits 0 with empty stdout/stderr. Tests preserve both layers; no exception escapes the hook.
Freshness skips non-repo file checks and leaves missing-repo records Unverifiable/unwritten, including the
diagnostic's second `TopLevel` call. Capture and Freshness implementation files are unchanged.

**TopLevel audit: 6 of 22 external call sites use Checked; 16 retain best effort**

Both commands enumerate 22 external sites:

```powershell
git grep -n -E 'Git\.TopLevel(Fast)?\(' 07c8c6cf -- Kor.Operations.Framework Kor.Operations.Framework.Cli
rg -n 'Git\.TopLevel(Checked|Fast)?\(' Kor.Operations.Framework Kor.Operations.Framework.Cli --glob '*.cs'
```

There is also **one internal call**, `TopLevelFast` -> `TopLevel`: **23 of 23 callers audited, 6 checked / 17 best
effort** including that fallback. Declarations are not calls. Round 1's forwarding `TopLevel(dir)` -> three-argument
overload is removed, not an additional base caller. Locations below are B2 lines; F = Framework, CLI = Framework.Cli.

| Caller | Form now | Why |
|---|---|---|
| F `Records/RecordStore.cs:82`, At | Checked | Only a confirmed null may say not inside a work tree. |
| F `Records/RecordStore.cs:135`, Verify | Checked | Same source-validation guarantee. |
| CLI `Program.cs:345`, TrackedIn | Checked | Unknown suffix probes must propagate, not become false/untracked. |
| CLI `Program.Knowledge.cs:232`, LessonCheck | Checked | Null otherwise prints `--check ... is not in a git repo`. |
| F `Records/IssueCheck.cs:182`, ModuleDir fallback | Checked | Gate/query checks otherwise print repo not on this machine. |
| CLI `Program.Enroll.cs:23`, EnrollCheckVerb | Checked | Prints not in a repo: keep the genuine negative but refuse unknown. |
| F `Capture/GitCapture.cs:38`, Build | TopLevel | Preserve the base internal failure and silent hook boundary. |
| F `Capture/GitCapture.cs:69`, CommitAt | TopLevel | Same capture compatibility. |
| F `Records/Freshness.cs:66`, CheckPath | TopLevel | Null skips the file check before DB access. |
| F `Records/Freshness.cs:115`, diagnostic | TopLevel | Null uses `the current folder`; record stays Unverifiable/unwritten. |
| F `Records/RepoLocator.cs:20`, current folder | Fast | Best-effort location; null means could not locate. |
| F `Records/RepoLocator.cs:27`, sibling | Fast | Same, including a sibling folder that is not a repo. |
| F `Enroll/EnrollCheck.cs:74`, WorktreeModule | Fast | Optional worktree-name hint; null retains no hint. |
| CLI `Program.Context.cs:83` | Fast | Optional repo metadata for context/refusal logging. |
| CLI `Program.Context.cs:111` | Fast | Optional repo metadata for context/refusal logging. |
| CLI `Program.Enforce.cs:119` | Fast | Optional repo metadata; enforcement verdict stands. |
| CLI `Program.Enforce.cs:153` | Fast | Optional repo metadata; enforcement verdict stands. |
| CLI `Program.Enforce.cs:177` | Fast | Optional repo metadata; enforcement verdict stands. |
| CLI `Program.Repeat.cs:111` | Fast | Optional repo metadata; refusal stands. |
| CLI `Program.Stall.cs:78` | Fast | Optional repo metadata; refusal stands. |
| CLI `Program.Start.cs:303` | Fast | Optional repo metadata in start logging. |
| CLI `Program.Whole.cs:105` | Fast | Optional repo metadata in whole-rule logging. |
| F `Capture/Git.cs:177`, internal fallback | TopLevel | Null on git failure after filesystem discovery cannot answer. |

The first five checked sites preserve round 1's absence protection. Enrollment's entry point is explicitly checked
too because its own null branch prints an absence claim. `HooksDir` is a checked `Exec` caller, not an extra
`TopLevel` caller. Round 1's 15-of-33 qualified `Git.Run` audit remains unchanged.

**Red then green**

The final red artifact ran at A2 with no production changes: 37 new cases plus four strengthened malformed-success
cases. The first red pass was expanded to exercise discovery/capture callers independently, avoiding masked
branches. B2 changes the new tests' three checked calls only to the new API name, without weakening expectations.

| Cases | Red at A2 | Green at B2 |
|---|---|---|
| TopLevel and Fast: timeout, start failure, fatal exit, empty success (8) | Unexpected refusal: `git timed out after 5 s`, `git could not start or complete`, `git failed (exit 128)`, or `git returned an invalid answer (exit 0)`. | Null, no throw; selected fault reached. |
| Checked mount-point/capitalized non-repo diagnostics (2) | `could not check a.md at HEAD ... git failed (exit 128)`. | Confirmed null. |
| Locator root, WorktreeModule, CheckPath timeouts (3) | `could not check work tree at HEAD ... git timed out after 5 s`. | Null / no hint / empty unwritten report. |
| Locator sibling timeout (1) | Same unexpected timeout refusal. | Null. |
| Capture Build and CommitAt timeouts (2) | Expected `InvalidOperationException`, actual `RecordRefusedException`. | Exact base internal exception. |
| Capture CLI timeout (1) | Silent exit 0 already; log had changed refusal instead of base message. | Silent exit 0 and base diagnostic. |
| HooksDir real non-repo and injected variant (2) | `could not check hooks at HEAD ... git failed (exit 128)`. | Null / exact old hooks-folder finding. |
| Freshness session-start timeout (1) | Uncaught timeout refusal during discovery. | Unverifiable; original current status and null CheckedAtUtc retained. |

All **20 red cases** now pass. The other 21 selected cases already passed and remain controls: real non-repos through
discovery/capture/freshness; checked timeout; bare-worktree diagnostic; wrong exit and expired diagnostics staying
unknown; hooks ownership failure; checked lesson/query/enrollment entry points; and four malformed-success branches.
Every injected branch asserts its hit count. The Freshness start timeout asserts at least two hits, covering both
the locator and message-building calls.

**Filtered totals and proof**

Before: **480 passed / 0 failed / 0 skipped**, 1 m 46 s. Focused green: **78 passed / 0 failed / 0 skipped**, 31 s.
Final: **517 passed / 0 failed / 0 skipped**, 1 m 45 s.

| Class | Before passed/total | After passed/total |
|---|---:|---:|
| CaptureTests | 141/141 | 141/141 |
| TurnCaptureTests | 51/51 | 51/51 |
| CopiesCheckTests | 25/25 | 25/25 |
| EnrollCheckTests | 56/56 | 56/56 |
| FreshnessTests | 32/32 | 34/34 |
| ResumeFreshnessTests | 41/41 | 41/41 |
| StartStateTests | 9/9 | 9/9 |
| StartAgeTests | 38/38 | 38/38 |
| K4Tests | 21/21 | 21/21 |
| K5bTests | 25/25 | 25/25 |
| RecordStoreGitTests | 27/27 | 27/27 |
| GitCallerTimeoutTests | 14/14 | 14/14 |
| GitTopLevelTests | new | 35/35 |

All commands ran in PowerShell without build/test pipelines, building only the Framework tests and Framework/CLI
references in Debug. Evidence is in ignored `TestResults/git-timeout/round2-{before,red,green,final}.trx` and
`round2-red.log`. The final command and red command were:

```powershell
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter 'FullyQualifiedName~GitTopLevelTests|FullyQualifiedName~LiveNonRepoStartIsUnverifiableAndUnwritten|FullyQualifiedName~MalformedSuccessIsUnknown' --logger 'trx;LogFileName=round2-red.trx' --results-directory TestResults/git-timeout -nologo > TestResults/git-timeout/round2-red.log
exit $LASTEXITCODE
# The exit above is in the red command's separate shell invocation (exit 1 expected).
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter 'FullyQualifiedName~K4Tests|FullyQualifiedName~FreshnessTests|FullyQualifiedName~StartStateTests|FullyQualifiedName~StartAgeTests|FullyQualifiedName~K5bTests|FullyQualifiedName~EnrollCheckTests|FullyQualifiedName~CopiesCheckTests|FullyQualifiedName~RecordStoreGitTests|FullyQualifiedName~GitCallerTimeoutTests|FullyQualifiedName~CaptureTests|FullyQualifiedName~GitCapture|FullyQualifiedName~GitTopLevelTests' --logger 'trx;LogFileName=round2-final.trx' --results-directory TestResults/git-timeout -nologo
python tools/verify_built_strings.py Kor.Operations.Framework/bin/Debug/net8.0-windows/Kor.Operations.Framework.dll -s 'could not check ' -s 'timed out after ' -s 'failed (exit ' -s ' - nothing is claimed about the file; run it again' -s 'not a git repository' -s 'this operation must be run in a work tree'
git diff --check
git diff --stat 07c8c6cf..HEAD
git diff 07c8c6cf..HEAD -- Kor.Operations.Framework/Capture/GitCapture.cs Kor.Operations.Framework/Records/Freshness.cs Kor.Operations.Framework/Records/RepoLocator.cs
```

The before command used the final filter minus `|FullyQualifiedName~GitTopLevelTests` and `round2-before.trx`.
The focused green command selected GitTopLevelTests, LiveNonRepoStartIsUnverifiableAndUnwritten, RecordStoreGitTests,
and GitCallerTimeoutTests with `round2-green.trx`; other options were identical. `~CaptureTests` includes both capture
classes; `~FreshnessTests` includes ResumeFreshnessTests. No separate GitCapture test class exists in this checkout.

The built Debug DLL was 1,110,016 bytes; all six UTF-16LE fragments were found, exit 0. Passing tests exercise the
new behavior through that DLL. `git diff --check` passed.

The three-file comparison is **empty for GitCapture.cs and Freshness.cs, comment-only for RepoLocator.cs**.
At B2, `git diff --stat 07c8c6cf..HEAD` reports **18 files changed, 1,058 insertions(+), 48 deletions(-)**, including
both supplied briefs and the existing round-1 response. C2 only appends this section; the stat and three-file diff
are run again after C2. Relative to the round-2 starting HEAD, eight production files change (one comment-only),
and three test files change.

**Covers / does not cover**

Covers the original best-effort API contract and requested non-repo paths; all round-1 source-validation timeout
branches remain protected. The checked form preserves genuine absence across English wording/case variants and
bare repos without treating expiry, start failure, or arbitrary fatal exits as absence. HooksDir's nullable
contract and the missing malformed-success hit assertion are repaired. All TopLevel callers are accounted for.

Does not cover a git that answers **wrongly but in time** with a plausible signature; that answer is still believed.
It does not change filesystem-only discovery, support translated diagnostics from a wrapper that ignores
`LC_ALL=C`, make multi-command reads atomic, or add retries. The base Freshness diagnostic still says the repo is
not on this machine when best-effort discovery returns null, but the verdict remains Unverifiable and is not
persisted as stale/current. RepoLocator's other consumers retain their existing interpretation of null.
Optional logging callers are audited, not individually fault-injected. These tests do not reproduce loaded-machine
scheduling, prove hook installation, or cover the five coordinator full-suite failures. No full suite was run.
