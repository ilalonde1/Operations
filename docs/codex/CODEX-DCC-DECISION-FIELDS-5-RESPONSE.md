# DCC decision fields 5 — response

Committed by the lead as 440378e9.

Completed on 2026-12-06 in `C:\VIsual Studio Projects\Operations-dcc-9663`, branch `dcc-9663`. Actual starting HEAD was `3b53cedb`, not the brief's `41adf3a5`: the intervening commit adds the DCC meeting HTML/PDF. The supplied round-5 brief was the only pre-existing untracked file. Changes were uncommitted at the original handoff. No database access, commit, push, publish or deploy was performed during that session; the brief's deployment/review-board claims were not independently checked.

Goal: resolve the ten supplied minors. Done when each has a recorded outcome, the requested Debug tests/builds pass, the 1366×768 ordinary-list render has been opened, and this response exists. Scope/budget: one local session, existing fixtures and harnesses, focused regression checks followed by the four requested project checks; no live services or full-solution run.

Prior art searched: `docs/codex`, `tools`, the Opportunities/Hub/Grab code and their existing tests. Read both previous round-4 artifacts, reused `DccOpportunityListTests`, `BdScreensRenderTests` and the saved local DCC corpus. Ran and opened the baseline ordinary-list render before changing production code.

## Each of the ten minors

| # | Finding | Outcome and file:line |
| --- | --- | --- |
| 1 | Numeric value loses currency | Fixed at `Kor.Operations.App/Opportunities/OpportunityRowView.cs:103`. Numeric fallback keeps CAD bare (`$1.2M`), identifies USD (`US$1.2M`), and uses the code for other currencies (`EUR 1.2M`). Currency codes are trimmed and normalized. Published value text still takes precedence and is retained verbatim. |
| 2 | Rounded values cross a unit boundary incorrectly | Fixed by `CompactMoney` at `Kor.Operations.App/Opportunities/OpportunityRowView.cs:108`. Unit selection uses the displayed rounding precision, promoting through K/M/B. `999,960` now displays `$1M`; `999,960,000` displays `$1B`. Unscaled values retain up to two decimals; compact values retain one. |
| 3 | Header sort survives a segment change | Fixed at `Kor.Operations.App/Opportunities/OpportunitiesViewModel.cs:87`. `SetHubSegment` clears header sorting when the segment changes, including the deep-link path at `:1041`. Refresh then reinstates the segment comparer. Same-segment filter refresh still preserves a chosen header sort. `Kor.Operations.App/Opportunities/OpportunitiesView.xaml.cs:38` clears the stale column arrows when the segment order resumes; the next Value click starts descending again. |
| 4 | Work-size normalization re-enters filtering | Fixed at `Kor.Operations.App/BusinessDevelopment/Workspace/OpportunitiesHubView.xaml.cs:85`. Selecting Defence from Smaller-only normalizes the selection under `_updating` before configuring either view model. `UpdateHeader` no longer changes the selection. The guard is restored in `finally`. Behavioral tests observe exactly one registry refresh, and exactly one Grab refresh when Grab is active. |
| 5 | Non-Defence Bids says “All work” | Restored **All tenders** for ordinary Bids, retaining **All work** for Defence and the other segments (`Kor.Operations.App/BusinessDevelopment/Workspace/OpportunitiesHubView.xaml.cs:145`). |
| 6 | Default hub column order/set changed without explanation | Deliberately retained the round-4 layout. For every hub user the ordinary order is **Filed / posted, Repeat, Name, Buyer, Status, Value, Route, Security, Posting / closing**. Province, Delivery model and Contact remain available through **More → Show admin tools** (`Kor.Operations.App/Opportunities/OpportunitiesView.xaml.cs:47`; column definitions in `Kor.Operations.App/Opportunities/OpportunitiesView.xaml:202`, `:266`). The 1366-wide render shows all seven fixture rows and readable wrapped decision fields without horizontal scrolling. Restoring those three columns at their declared widths would add 410 pixels; retaining this compact default protects room for the ordinary decision fields. This response explicitly records the effect on all hub users. No further column order or visibility change was needed. |
| 7 | View's HubChanged lambda keeps old views alive | Replaced the strong lambda subscription with a named handler registered through WPF `WeakEventManager<OpportunitiesViewModel, EventArgs>` (`Kor.Operations.App/Opportunities/OpportunitiesView.xaml.cs:34`). The view model's event no longer strongly owns that view. The existing source/segment render checks and new sort-arrow check exercise handler delivery. No heap/lifetime profiling is claimed. |
| 8 | Contractor-only rule duplicated as a magic string | Centralized in `OpportunityHubSelection.IsContractorsOnly`, beside `MatchesSourceWork` (`Kor.Operations.App/BusinessDevelopment/Workspace/OpportunityHubSelection.cs:25`). Used by source/work filtering, both hidden-row counts (`BazaarViewModel.cs:70`, `Kor.Operations.App/Opportunities/OpportunitiesViewModel.cs:69`) and the route label (`OpportunityRowView.cs:125`). A search of Workspace and Opportunities now finds one `NotApplicable` literal, in the helper. |
| 9 | Separate `.txt` Codex review input | Deleted `docs/codex/CODEX-DCC-DECISION-FIELDS-4-review-minors.txt` after appending its **25 lines verbatim, in original order**, under **Review minors (input)** at the end of `docs/codex/CODEX-DCC-DECISION-FIELDS-4-RESPONSE.md:119`. Compared all 25 lines against HEAD after the move. Updated the round-4 brief's reference at `docs/codex/CODEX-DCC-DECISION-FIELDS-4.md:27` to point to that section. |
| 10 | Round-4 handoff still reads as uncommitted | Added the requested line **Committed by the lead as 41adf3a5.** at `docs/codex/CODEX-DCC-DECISION-FIELDS-4-RESPONSE.md:3`. Reworded the original header as historical handoff state, preserving its actual starting HEAD and separating that session's actions from the later commit. Verified that `41adf3a5` contains the response. |

## Regression checks

Added **28 cases** within the existing round-4 filter:

- `DccOpportunityListTests.cs:89`: 14 cases around each K/M/B threshold, including just below promotion, the rounding boundary, the unit boundary and just above it; explicitly includes `999960`.
- `DccOpportunityListTests.cs:101`: 5 currency cases covering CAD, USD, EUR and trimmed/lowercase codes.
- `DccOpportunityListTests.cs:159`: 6 cases covering Value and ordinary Name sorting before changing to each of Signals, Bids and Mine. Assert actual row order and removal of header sort descriptions.
- `BdScreensRenderTests.cs:81`: 2 real-control cases selecting Defence from Smaller-only, with Grab off/on; assert a single refresh and synchronized selection/filter state.
- `BdScreensRenderTests.cs:107`: 1 real-control case for ordinary/Defence labels, clearing sort arrows on a segment change, the segment hint and the next Value click's direction.

Also extended the existing Grab test (`DccOpportunityListTests.cs:242`) to assert its contractor-only hidden count, and changed the ordinary render's numeric fixture to USD so the new currency marker is visible. Existing tests still cover published text, unknown fields, saved route wording, numeric sort reversal, same-segment sort preservation and Defence eligibility.

Before production changes, the focused regression run produced **28 passed / 17 failed / 45 total**. Its failures were 6 segment-sort cases, 5 rounding cases, 3 currency cases, both re-entrancy cases and the Bids-label case. After the fixes, the focused run including both ordinary render sizes passed **47/47**. The sort-arrow assertions, which follow the label assertion, were reached in the passing runs; no independent failing-before claim is made for them.

These checks use local fixtures, mocked stores and WPF controls. They do not validate live SQL, real window input routing, deployed behavior, arbitrary DPI/font settings, future source wording or garbage-collection timing.

## Final render inspected

Opened with the image reader after the final App test run:

`C:\Users\ilalonde\AppData\Local\Temp\kor-bd-screens\dcc-ordinary-1366x768.png`

Observed: the Bids filter reads **All tenders**; the non-DCC numeric fixture reads **US$1.2B**. All nine ordinary headers and all seven mixed rows fit. Long names, regional budgets, route descriptions and anticipated-posting text wrap visibly; notice expiry and anticipated posting remain distinct. No clipped text or horizontal scrolling was visible. The existing render gate also checks realized text dimensions and scroll extent.

The final App run also generated the existing 1920×1080 and Grab/selected-detail images. Only the required final 1366×768 ordinary image was visually inspected in this round. Images remain in the temp folder, outside the repository. These are themed WPF fixture renders at 96 DPI, without showing windows or running their Loaded service calls.

## Final commands and measured results

Run unpiped from the worktree root, in Debug. Each test invocation cleared these process-local variables first, without reading or printing their values:

```powershell
$env:KOR_OPPORTUNITIES_OPPORTUNITIESDB = $null
$env:KOR_DOCTRINE_TEST_DB = $null
$env:KOR_HUB_VERIFY_DB = $null
```

```powershell
dotnet test Kor.Opportunities.Data.Tests -c Debug --logger 'trx;LogFileName=dcc-round5-data-final-standard.trx' --results-directory "$env:TEMP/kor-dcc-round5" --nologo
dotnet test Kor.Operations.App/Kor.Transmittals.App.Tests/Kor.Operations.App.Tests.csproj -c Debug -p:OutputPath=bin/dcc-round5/ --filter 'FullyQualifiedName~Dcc|FullyQualifiedName~OpportunityHub|FullyQualifiedName~OpportunityDetailRegression|FullyQualifiedName~Bazaar|FullyQualifiedName~LiveOppDetailEnrichment|FullyQualifiedName~BdScreensRender' --logger 'trx;LogFileName=dcc-round5-app-final.trx' --results-directory "$env:TEMP/kor-dcc-round5" --nologo
dotnet build Kor.Operations.App/Kor.Operations.App.csproj -c Debug -p:OutputPath=bin/dcc-round5/ --nologo
dotnet build Kor.Opportunities.Worker/Kor.Opportunities.Worker.csproj -c Debug --nologo
```

| Final run | Passed | Failed | Skipped | Total | Exit |
| --- | ---: | ---: | ---: | ---: | ---: |
| Data, unfiltered | 517 | 0 | 10 | 527 | 0 |
| App, exact round-4 filter | 133 | 0 | 2 | 135 | 0 |
| App build | — | 0 errors | 0 warnings | — | 0 |
| Worker build | — | 0 errors | 0 warnings | — | 0 |

The 12 skipped cases are existing database-gated tests. Counts were checked against console output and individual TRX result outcomes. The final App binary at `Kor.Operations.App/bin/dcc-round5/Kor.Operations.App.dll` contains the UTF-16 byte sequences for `US$` and `All tenders`. This check searches bytes without assuming alignment; an initial whole-file UTF-16 decode missed the latter because of alignment and was replaced with the byte check.

### Earlier runs and environment adjustments

A running `Kor.Operations.App` (PID 32760) held DLLs in the default App output directory. It was left running. App validation therefore uses the per-project `bin/dcc-round5/` output override above, still with Debug compilation and the normal compiler-sharing setting. No project configuration was changed for this workaround.

The following commands were also run, with the same three cleared test variables:

```powershell
# Initial baseline attempt: failed during build because DLLs were locked; no tests ran.
dotnet test Kor.Operations.App/Kor.Transmittals.App.Tests/Kor.Operations.App.Tests.csproj -c Debug --filter 'FullyQualifiedName~BdScreensRenderTests.Dcc_ordinary' --logger 'trx;LogFileName=dcc-round5-before-render.trx' --results-directory "$env:TEMP/kor-dcc-round5" --nologo

# External artifacts folder: built, but both fixture renders could not locate the repository root.
dotnet test Kor.Operations.App/Kor.Transmittals.App.Tests/Kor.Operations.App.Tests.csproj -c Debug --artifacts-path "$env:TEMP/kor-dcc-round5/artifacts" --filter 'FullyQualifiedName~BdScreensRenderTests.Dcc_ordinary' --logger 'trx;LogFileName=dcc-round5-before-render.trx' --results-directory "$env:TEMP/kor-dcc-round5" --nologo

# Baseline render with artifacts inside ignored bin: 2 passed; 1366 image opened before production edits.
dotnet test Kor.Operations.App/Kor.Transmittals.App.Tests/Kor.Operations.App.Tests.csproj -c Debug --artifacts-path bin/dcc-round5 --filter 'FullyQualifiedName~BdScreensRenderTests.Dcc_ordinary' --logger 'trx;LogFileName=dcc-round5-before-render-local.trx' --results-directory "$env:TEMP/kor-dcc-round5" --nologo

# New checks against pre-fix production code: 28 passed, 17 failed, no skips.
dotnet test Kor.Operations.App/Kor.Transmittals.App.Tests/Kor.Operations.App.Tests.csproj -c Debug --artifacts-path bin/dcc-round5 --filter 'FullyQualifiedName~DccOpportunityList|FullyQualifiedName~BdScreensRenderTests.Dcc_source|FullyQualifiedName~BdScreensRenderTests.Dcc_hub' --logger 'trx;LogFileName=dcc-round5-red.trx' --results-directory "$env:TEMP/kor-dcc-round5" --nologo

# Focused post-fix checks plus renders: 47 passed, no failures or skips.
dotnet test Kor.Operations.App/Kor.Transmittals.App.Tests/Kor.Operations.App.Tests.csproj -c Debug --artifacts-path bin/dcc-round5 --filter 'FullyQualifiedName~DccOpportunityList|FullyQualifiedName~BdScreensRenderTests.Dcc_' --logger 'trx;LogFileName=dcc-round5-focused.trx' --results-directory "$env:TEMP/kor-dcc-round5" --nologo

# Shared artifacts directory misidentified as source root by Data source-contract tests:
# 511 passed, 6 failed, 10 skipped, total 527. Superseded by the final standard-output run above.
dotnet test Kor.Opportunities.Data.Tests -c Debug --artifacts-path bin/dcc-round5 --logger 'trx;LogFileName=dcc-round5-data-final.trx' --results-directory "$env:TEMP/kor-dcc-round5" --nologo
```

The six Data failures were source-path failures: the canonical-FK registry check, two known-consumer cases, the Quartz schedule registry check, the ingestion timestamp-source check and the SQL union-column parity check. Their root finders stopped at generated project-name directories under the artifacts folder. Running Data from its standard output and App from separate per-project outputs resolves that environment issue without altering tests or application behavior.

`git diff --check` passed. Final `git status --short` contains the scoped App/helper/test changes, round-4 documentation consolidation, this response and the supplied round-5 brief. Data/Worker source, saved HTML/PDF fixture bytes and the meeting artifacts were not edited. No full-solution build or unfiltered App suite was run.

Process record: one session; token/dollar cost unavailable; 8 test invocations (one stopped at build), 2 explicit requested builds, 3 successful runs of the two-size ordinary render cases. The new gates caught 17 pre-fix failures without user intervention. Most avoidable cost was output-layout experimentation: next time isolate App output per project from the outset, preserving the source-discovery assumptions in existing tests. No permission/decision round trip was needed.
