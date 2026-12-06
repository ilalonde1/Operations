# DCC decision fields — response, 2026-12-05

> Historical implementation log. Sections describe their own round, not current behavior. Round 3 superseded Round 1: nightly `TargetsSql` now uses APN notice expiry and backfill uses the shared Playwright extractor, not plain HTTP. Round 4 removes the hit-list mode; see `CODEX-DCC-DECISION-FIELDS-4-RESPONSE.md` for current list/filter behavior. Historical test and deployment claims below were not rerun by Round 4.

Implemented all six code changes in worktree `Operations-dcc-9663`, branch `dcc-9663`. The implementation is uncommitted because this session cannot write the worktree's shared Git index. The two requested Data test runs are **not green**: both have the same seven Chromium launch failures reproduced on the original code. No migration, backfill, award import, push, installation or deployment was performed.

**Commits:** none. Starting HEAD remains `9918ad06`. The attempted plain `git add` failed with `Unable to create 'C:/VIsual Studio Projects/Operations/.git/worktrees/Operations-dcc-9663/index.lock': Permission denied`. That Git directory is outside this session's writable worktree. No hook bypass or alternate commit mechanism was used.

**Prior art checked:** searched the repository's tools, docs, models, scraping, ingestion, award storage and existing App list before adding code. Reused `MerxDccScraper`, `MerxDccLiveDetailExtractor`, `LiveDetailResult`, `PostingText`, `PublishedClock`, `LiveOppDetailEnrichmentJob.PersistAsync`, `SqlOpportunityStore`, and the existing Opportunities view. Checked `tools/MerxProbe` and the three existing award scrapers; DCC awards use `IAwardProvider` → `AwardIngestionService` → `SqlOpportunityAwardStore`, including its existing relevance-gated `CanonicalOrgResolver`. There is no separate award persistence pipeline or AI parsing service.

The resulting behavior is:

- APNs have `IsAdvanceNotice`, `NoticeExpiryUtc` and `AnticipatedPostingText`. Their expiry is no longer a submission deadline. Month, season, fiscal-quarter and multi-step posting text stays as source text rather than an invented date. Real RFP closings remain deadlines, including Gagetown's January 22, 2027 closing.
- Full descriptions are cleaned with `PostingText`, retained in `PostingDescription`, and preferred in the App's detail views. The browser extractor expands MERX's description before reading the DOM.
- Deterministic rules extract CAD estimates and range text, regions and base-name province fallbacks, delivery model, security and consultant route. Unknown estimates stay null. Decision fields use fill-only updates; APN deadline repair explicitly moves the old date to notice expiry and clears the false bid deadline.
- `dcc-backfill` selects every `MERXDCC-%` opportunity, irrespective of status, deadline or prior enrichment, and calls the same extractor/persistence path. At Round 1, nightly `TargetsSql` was unchanged; superseded by Round 3 item 2 below. Missing URLs/pages are counted as failures; a partial failure exits nonzero. Connection strings are not logged.
- `DccAwardsScraper` reads the actual PDF table by coordinates, including rows continued across page boundaries. `ExternalReference` is the contract number, so the existing source/reference upsert is idempotent. It rejects empty/stale reports and changed page geometry. It preserves unpublished values as empty/null. Worker registration and source type 24 are included; Worker version is 1.1.3.
- The existing list now has a visible “DCC hit list” checkbox. It selects open, undismissed DCC rows except `NotApplicable`, orders by route then descending value, and displays name, value, route, province, delivery model, security, anticipated posting/closing and contact. APNs explicitly say “Notice expires”. Toggling back restores the ordinary column behavior.

**Source checks and fixtures:** saved 151 public MERX posting fragments and seven listing fragments with URLs and SHA-256 provenance in `Kor.Opportunities.Data.Tests/Fixtures/Dcc/manifest.json`. The public listing contained 38 construction Source List/QRT titles, rather than the brief's 37; all 38 are tested, with consultant source lists tested separately. This does not verify the brief's live-database counts of 113/53 or zero DCC awards. The original five-page DCC PDF has 117 contracts dated November 5–December 4, 2026, matching that part of the brief. Contract 87514 publishes neither an award amount nor a contractor. Fixture provenance and limits are in [Fixtures/Dcc/README.md](../../Kor.Opportunities.Data.Tests/Fixtures/Dcc/README.md).

**Tests added:** 65 Data cases: `DccDecisionFieldsTests` (59), `DccDecisionPersistenceTests` (4), and `DccAwardsScraperTests` (2). These cover the answer-key postings including APN_ER26BD; actual listing APN dates; anticipated periods/steps; full descriptions; estimates/ranges/refusal rules; all specified base fallbacks; source-list exclusions; security variants; SQL reader ordinals for both SELECT and OUTPUT; fill-only/backfill SQL predicates; the actual hit-list predicate/comparer; and the saved PDF's counts, values, wrapped rows and stable contract keys. SQL predicate tests are source-contract checks, not proof of SQL execution. One App render test was added; it also checks sorting, checkbox visibility, all eight visible columns, and switching the filter off/on. The render test advances expired fixture dates solely to keep the layout test stable after the saved postings expire; parser tests assert their original dates.

**Final validation:** commands below ran from the worktree root in `cmd.exe`, unpiped, in Debug. The two database environment variables were cleared only for each test process so the existing integration tests could not use a live connection.

| Run | Passed | Failed | Skipped | Total | Exit |
| --- | ---: | ---: | ---: | ---: | ---: |
| Data, unfiltered | 496 | 7 | 10 | 513 | 1 |
| Data, `Speed!=Slow` | 496 | 7 | 10 | 513 | 1 |
| App, selected opportunity regressions and DCC render | 38 | 0 | 0 | 38 | 0 |
| Original HEAD, seven APC browser tests | 0 | 7 | 0 | 7 | 1 |

```bat
set "KOR_OPPORTUNITIES_OPPORTUNITIESDB=" && set "KOR_DOCTRINE_TEST_DB=" && dotnet test Kor.Opportunities.Data.Tests\Kor.Opportunities.Data.Tests.csproj -c Debug --no-restore --logger "trx;LogFileName=dcc-full.trx" --results-directory .dcc-work\test-results --nologo -m:1

set "KOR_OPPORTUNITIES_OPPORTUNITIESDB=" && set "KOR_DOCTRINE_TEST_DB=" && dotnet test Kor.Opportunities.Data.Tests\Kor.Opportunities.Data.Tests.csproj -c Debug --no-restore --filter "Speed!=Slow" --logger "trx;LogFileName=dcc-fast.trx" --results-directory .dcc-work\test-results --nologo -m:1

set "KOR_OPPORTUNITIES_OPPORTUNITIESDB=" && set "KOR_DOCTRINE_TEST_DB=" && dotnet test Kor.Operations.App\Kor.Transmittals.App.Tests\Kor.Operations.App.Tests.csproj -c Debug --no-restore --filter "FullyQualifiedName~Dcc_hit_list|FullyQualifiedName~OpportunityHubTests|FullyQualifiedName~OpportunityDetailRegressionTests" --logger "trx;LogFileName=dcc-app.trx" --results-directory .dcc-work\test-results --nologo -m:1

dotnet build Kor.Opportunities.Worker\Kor.Opportunities.Worker.csproj -c Debug --no-restore --nologo -m:1

dotnet Kor.Opportunities.Worker\bin\Debug\net8.0-windows\Kor.Opportunities.Worker.dll dcc-backfill --help
```

Worker build: zero warnings/errors, exit 0. CLI help: usage printed, exit 0. An earlier focused Data run with `--filter "FullyQualifiedName~Dcc"` passed 72/72, zero skipped; all those tests also passed in both final Data runs. `git diff --check` passed. The complete solution and unfiltered App suite were not built/tested, as required by AGENTS.md. The WPF hit-list render was opened and visually inspected: [reviewed PNG](CODEX-DCC-DECISION-FIELDS-hit-list.png).

Restore initially stalled on unavailable NuGet/audit access. Existing installed packages were restored successfully with the following commands; no package installation was needed. PdfPig uses 0.1.9, matching the App's existing version.

```bat
dotnet restore Kor.Opportunities.Data.Tests\Kor.Opportunities.Data.Tests.csproj --source "%USERPROFILE%\.nuget\packages" --disable-parallel -p:NuGetAudit=false -m:1
dotnet restore Kor.Operations.App\Kor.Transmittals.App.Tests\Kor.Operations.App.Tests.csproj --source "%USERPROFILE%\.nuget\packages" --disable-parallel -p:NuGetAudit=false -m:1
```

The seven final failures are all `AlbertaPurchasingScraperTests`, failing during browser initialization with `spawn EPERM`: `LiveCards_TakeTheBuyerAndSummaryFromTheCard_NotTheSourceName`, `LiveCards_UseClosingFieldAndMountainDaylightOrStandardTime`, `MissingDeadline_ReachesRunErrorSummaryWithoutFailingRun`, three `MissingDeadline_RetainsBothRowsAndReportsReference` cases (`bad-date`, `missing-card`, `missing-field`), and `SearchApi_GivesEveryOpenPostingWithItsBuyer_InTheCardScrapesForms`. The original Core/Data/Data.Tests and root build props were extracted from HEAD into a temporary directory with `git archive`; no checkout/reset was performed. This command reproduced all seven failures, and the two final failure-name sets were compared programmatically with this baseline and matched exactly:

```bat
set "KOR_OPPORTUNITIES_OPPORTUNITIESDB=" && set "KOR_DOCTRINE_TEST_DB=" && dotnet test .dcc-work\baseline\Kor.Opportunities.Data.Tests\Kor.Opportunities.Data.Tests.csproj -c Debug --no-restore --filter "FullyQualifiedName~AlbertaPurchasingScraperTests" --logger "trx;LogFileName=dcc-baseline-apc.trx" --results-directory .dcc-work\test-results --nologo -m:1
```

The ten final skips are eight database-dependent tests and two existing disabled SQL-parser tests. An earlier exploratory full run inherited `KOR_OPPORTUNITIES_OPPORTUNITIESDB` before it was cleared: 459 passed, 15 failed, 2 skipped (476 total at that stage). Its eight additional failures occurred when opening SQL connections because encryption was unsupported, before database writes. No successful database operation was observed. Subsequent runs explicitly cleared both variables; no live database contents were changed by this work.

**Migration:** [390_DccDecisionFields.sql](../../Kor.Opportunities.Data/Schema/390_DccDecisionFields.sql), the next number after existing migration 389. It adds eight columns, widens `ProjectProvince` for multiple regions, and seeds the disabled `DCC_Awards` source with a 24-hour cadence. It has not been executed. Apply it before running the updated Worker or App. The award source must be enabled after the updated Worker is deployed; then the existing source scheduler/trigger path can ingest it. No DCC award rows are claimed to be loaded during this session.

**Backfill usage:** the built DLL path and `--help` dispatch above were exercised. The database-taking form below is documentation only and was deliberately not run. In PowerShell at the worktree root, supply the intended connection string through an already configured process environment variable; it is passed as one argument and never printed by this command:

```powershell
dotnet .\Kor.Opportunities.Worker\bin\Debug\net8.0-windows\Kor.Opportunities.Worker.dll dcc-backfill --db $env:KOR_OPPORTUNITIES_OPPORTUNITIESDB
```

This writes to the chosen database and requires migration 390 first. It prints per-key results and selected/succeeded/failed counts; reruns preserve populated decision fields. The command does not apply schema changes, start the Worker host, or enable the award source.

**Remaining limits:** plain Git commits could not be created because index writes are denied; the required broad green test results could not be obtained because Chromium cannot launch, including on original code. Live SQL execution, database backfill, canonical organization resolution against real records, and persisted award-import idempotence were not exercised because the brief forbids live database writes. PDF parsing/keys, SQL source predicates and data-reader mapping were tested offline, with those limits stated above. Migration application, source activation and deployment remain operator work explicitly excluded by the brief. Temporary downloads, the baseline extraction and test output were removed after recording these results; the saved fixtures and reviewed PNG remain in the worktree.

## Round 2

Completed the seven findings in `CODEX-DCC-DECISION-FIELDS-2.md` on branch `dcc-9663`. Changes are left in the working tree for the lead to commit. No database connection, backfill execution, push or deploy was performed. The brief's live-row counts and deployment history were not independently checked; verification used the saved fixtures and local code. Prior art checked: the existing DCC parser, enrichment/backfill, fixture tests, Worker-accessible App tests, and WPF render harness, plus DCC references under `tools/` and `docs/`.

1. **Security:** `Kor.Opportunities.Data/Ingestion/Scraping/MerxDccLiveDetailExtractor.Decisions.cs:142` returns `Per project list` for the attached-project-list statement. FSC levels require a contract-specific anticipated-security statement; sponsorship options cannot override a stated DOS requirement. The saved `APN_WA255006` uses the equivalent wording “anticipated industrial security requirements of this project will be at FSC Secret”; that explicit requirement remains supported. `Kor.Opportunities.Data.Tests/DccDecisionFieldsTests.cs:65` checks all **158 saved HTML fixtures** for unsupported FSC Secret labels; `:83` checks all **31 saved descriptions** containing both the quoted sponsorship boilerplate and attached-list statement. This is a fixture count, not the brief's count of live database rows. `:96` adds two precedence cases using the saved Edmonton description.
2. **Repair mode:** `Kor.Opportunities.Worker/Program.cs:81` parses `dcc-backfill --db <connection-string> [--repair]` (also accepts `--repair` before `--db`); `Kor.Opportunities.Worker/Services/LiveOppDetailEnrichmentJob.cs:346` passes the mode to persistence. The actual command builder at `:251` overwrites all ten requested decision fields in repair mode, including null/false values. Both portal/key validation and the repair SQL restrict it to MERXDCC. Default/nightly decision updates remain fill-only. APN bid-deadline clearing remains in place. Tests at `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/OpportunityDetailRegressionTests.Dcc.cs:26` cover four saved postings, all ten typed parameters, nulls, false APN state and overwrite predicates; `:65` rejects other sources; `:71` checks default fill-only commands; `:128` and `:145` cover valid and invalid CLI arguments without opening a connection.
3. **Amended expiry:** `Kor.Opportunities.Worker/Services/LiveOppDetailEnrichmentJob.cs:314` uses `COALESCE(@expiry,NoticeExpiryUtc,SubmissionDeadlineUtc)` in default/nightly enrichment. A newly extracted date wins; missing dates retain the previous expiry or legacy bid deadline. The two cases at `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/OpportunityDetailRegressionTests.Dcc.cs:96` inspect commands built from amended/missing expiry variants of the saved Edmonton extraction. Explicit repair uses the fresh expiry directly, including null.
4. **Render output:** `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/BdScreensRenderTests.cs:123` writes to `%TEMP%/kor-bd-screens/dcc-hit-list.png` and asserts the output exists and is nonempty. `.gitignore:54` ignores `.dcc-work/`. The rendered image was opened for inspection; its SHA-256 matches the inspected pre-fix render, preserving the displayed layout.
5. **Filter restoration:** `Kor.Operations.App/Opportunities/OpportunitiesViewModel.cs:418` snapshots Status, Tier, Province and PrimeConsultant on entry and restores them on exit. The extended render test at `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/BdScreensRenderTests.cs:107` verifies clearing, restoration, repeated toggles, null/false values, and restoration of the visible row set.
6. **Persistence test seam:** removed `BackfillHasNoNightlyEligibilityFiltersAndPersistenceRemainsFillOnly` from `Kor.Opportunities.Data.Tests/DccDecisionPersistenceTests.cs`. Its source-file substring assertions are replaced by calls to the command builder actually used by `PersistAsync`. The new tests' comment at `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/OpportunityDetailRegressionTests.Dcc.cs:16` states the limits: SQL/parameters and branching are checked, but SQL is not executed; schema compatibility, affected rows and trigger behavior are unproven. Selector assertions at `:112` inspect compiled SQL constants, not source files.
7. **Regional estimates:** `Kor.Opportunities.Data/Ingestion/Scraping/MerxDccLiveDetailExtractor.Decisions.cs:71` retains regional labels and all three amounts in `EstimatedValueText`: `Zone 1 – Central: $7.5M; Zone 2 – Atlantic: $3.75M; Zone 3 – Western/Pacific: $6.25M`. `EstimatedValue` remains null. The existing saved `APN_ER26BD` test at `Kor.Opportunities.Data.Tests/DccDecisionFieldsTests.cs:53` now asserts the complete text as well as the null scalar.

**Tests added/extended:** four new Data cases (the two whole-corpus checks and two security-precedence cases), the existing point-cloud assertion extended, and the old source-text test removed. Eighteen App cases added in `OpportunityDetailRegressionTests.Dcc.cs`, with the existing DCC render test extended. The App project references and builds the changed Worker.

**Final requested runs:** executed from the worktree root in PowerShell, unpiped, Debug. Both database environment variables were cleared in each test process. Commands and final counts:

```powershell
$env:KOR_OPPORTUNITIES_OPPORTUNITIESDB = $null
$env:KOR_DOCTRINE_TEST_DB = $null
dotnet test Kor.Opportunities.Data.Tests -c Debug --no-restore --logger 'trx;LogFileName=dcc-round2-data.trx' --results-directory "$env:TEMP/kor-dcc-round2" --nologo -m:1

$env:KOR_OPPORTUNITIES_OPPORTUNITIESDB = $null
$env:KOR_DOCTRINE_TEST_DB = $null
dotnet test Kor.Operations.App/Kor.Transmittals.App.Tests/Kor.Operations.App.Tests.csproj -c Debug --no-restore --filter 'FullyQualifiedName~Dcc_hit_list|FullyQualifiedName~OpportunityHubTests|FullyQualifiedName~OpportunityDetailRegressionTests' --logger 'trx;LogFileName=dcc-round2-app.trx' --results-directory "$env:TEMP/kor-dcc-round2" --nologo -m:1
```

| Run | Passed | Failed | Skipped | Total | Exit |
| --- | ---: | ---: | ---: | ---: | ---: |
| Data, unfiltered | 506 | 0 | 10 | 516 | 0 |
| App, unchanged Round 1 filter | 56 | 0 | 0 | 56 | 0 |

The ten Data skips are eight database-dependent tests and the two existing disabled SQL-parser tests. The seven APC browser failures reported in Round 1 did **not** recur in this session. TRX results remain under `%TEMP%/kor-dcc-round2`.

**Failure evidence and iteration:** before implementation, `dotnet test Kor.Opportunities.Data.Tests -c Debug --no-restore --filter 'FullyQualifiedName~DccDecisionFieldsTests' --logger 'trx;LogFileName=dcc-round2-before-data.trx' --results-directory "$env:TEMP/kor-dcc-round2" --nologo -m:1` gave 59 passed / 4 failed. These exposed unsupported FSC labels, missing point-cloud text, DOS being overridden, and an incorrect initial assumption that the saved boilerplate count was 36. After correcting that count to the measured 31, the pre-fix command with filter `FullyQualifiedName~EverySavedBaseProgramBoilerplate` and log `dcc-round2-before-base.trx` gave 0 passed / 1 failed on the actual labels. The pre-fix App command with filter `FullyQualifiedName~Dcc_hit_list` and log `dcc-round2-before-app.trx` gave 0 passed / 1 failed on restoring `StatusFilter`. These focused commands used the same project paths, Debug/no-restore flags, temp results directory and cleared database variables as above. The first full Data run after implementation gave 505 passed / 1 failed / 10 skipped: the existing WA255006 answer-key test caught the equivalent explicit security wording. Supporting that saved wording, and reflecting it in the corpus invariant, produced the final green run shown above.

Also ran `dotnet Kor.Opportunities.Worker/bin/Debug/net8.0-windows/Kor.Opportunities.Worker.dll dcc-backfill --help`: exit 0, new repair usage printed. `git diff --check` passed. No full-solution or unfiltered App run was performed. Actual repair writes and persisted expiry replacement remain untested because the brief forbids database access.

## Round 3

Addressed findings 1–10 from `CODEX-DCC-DECISION-FIELDS-3.md` on `dcc-9663`. Work is uncommitted for the lead. No database connection (including LocalDB), backfill execution, push or deploy was performed. Migration 391 is prepared, **not applied**. The brief's live migration/backfill claims were not independently checked. Prior art searched: DCC references in `tools/` and `docs/codex/`, `MerxProbe`, the saved fixture/parser tests, ingestion refresh, enrichment/backfill, the hub/default selector, deadline predicates throughout the code and schema, and existing retirement/reporting queries.

1. **Listing amendments win.** `Kor.Opportunities.Data/Ingestion/IngestionService.cs:412` now uses `candidate.NoticeExpiryUtc ?? existing.NoticeExpiryUtc`. This shared refresh runs on duplicate and new observations and has no `DetailEnrichedAtUtc` eligibility gate. A fresh earlier date wins too; missing dates retain the stored expiry. `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/OpportunityDetailRegressionTests.DccRound3.cs:94` adds three cases using the saved Edmonton extraction, checking earlier/later/missing dates, null APN bid deadline and preserved enriched description on the object passed to the store. These are not SQL write tests.
2. **APN open/closed readers.** `Kor.Opportunities.Core/Models/Opportunity.cs:66` adds `OpenUntilUtc`, selecting notice expiry for APNs and bid deadline otherwise. `Kor.Operations.App/BusinessDevelopment/Workspace/OpportunityHubSelection.cs:53` uses it for ordering and open/closed grouping; `BazaarOpportunitySelector.cs:32` uses it for default eligibility, with sorting at `:19` and `:24`. `Kor.Opportunities.Worker/Services/LiveOppDetailEnrichmentJob.cs:150` applies the same choice to eligibility and ordering. `Kor.Opportunities.Worker/Services/DataRetirementJob.cs:28` closes unowned New APNs on expiry, with an accurate notice-expiry reason; `:41` prevents a future-dated APN from being aged out merely because its bid deadline is null. `Kor.Opportunities.Data/Schema/391_DccNoticeExpiry.sql:7` updates `PrimePipeline`, retaining migration 346's currency columns, dismissal/status filters and MPI arm. The hub retains its existing closed group; expiry does not hide that history. Tests in `OpportunityDetailRegressionTests.DccRound3.cs:28`, `:133`, `:147` cover four SQL reader contracts, hub grouping and three default-selector boundary cases. The existing enrichment-target assertion was updated in `LiveOppDetailEnrichmentTargetsTests.cs:24`. SQL tests inspect text; they do not execute the queries.
3. **DCC-only decision persistence.** `Kor.Opportunities.Worker/Services/LiveOppDetailEnrichmentJob.cs:252` returns no default decision commands unless both portal and key identify MERXDCC; explicit repair still rejects mismatches. Five tests at `OpportunityDetailRegressionTests.DccRound3.cs:125` cover BC Bid, Bids & Tenders, APC and both portal/key mismatch directions. Existing DCC fill-only and repair tests still pass.
4. **Singleton awards provider.** `Kor.Opportunities.Worker/Program.cs:812` registers a named HTTP client with the existing 120-second timeout, a singleton fully qualified `DccAwardsScraper`, and a singleton fully qualified `IAwardProvider` alias to the same instance. The Worker build passed; no award ingestion was run.
5. **Persistence-test limits.** Headers at `Kor.Opportunities.Data.Tests/DccDecisionPersistenceTests.cs:10` and `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/OpportunityDetailRegressionTests.Dcc.cs:7` explicitly exclude SQL execution, schema compatibility, affected rows, stored values, triggers and concurrency. The Data suite also describes its actual in-memory reader-ordinal and hit-list coverage. No local database was added.
6. **Snapshot contacts removed.** `docs/codex/CODEX-DCC-DECISION-FIELDS-snapshot-before-backfill.txt:1` retains the same 113 rows in the requested order: Id, OpportunityKey, ProjectProvince, EstimatedValue, SubmissionDeadlineUtc, Discipline, DetailEnrichedAtUtc, Status. Columns are tab-separated. An in-memory comparison against `git show HEAD:<path>` verified all eight retained values in all 113 rows; contact values were neither printed nor copied into a new artifact.
7. **Shared extraction path.** `Kor.Opportunities.Worker/Services/LiveOppDetailEnrichmentJob.cs:363` replaces plain HTTP backfill fetching with the same Playwright extractor used nightly; `:392` supplies the backfill extraction seam and rejects empty descriptions. Four browser cases at `OpportunityDetailRegressionTests.DccRound3.cs:63` serve saved Edmonton and point-cloud fixtures through local routes, compare every `LiveDetailResult` property against the static parse and between nightly/backfill, and repeat with a synthetic collapsed description restored by the actual read-more click. The collapsed variants show that parsing unexpanded HTML can differ. Tests use anonymous extraction, no external requests or SQL; authenticated document/plan-holder behavior and future live MERX changes are outside their coverage.
8. **Trimmed fixtures and provenance.** All 158 HTML fixtures were reduced: 151 posting description/field fragments and seven minimal listing tables. A temporary differential harness in ignored `.dcc-work/FixtureCheck.csproj` compared all serialized `LiveDetailResult` fields before/after for all 151 postings (including entire descriptions and contacts), and preserved the listing test fields on all seven tables/151 rows. It passed. `Kor.Opportunities.Data.Tests/Fixtures/Dcc/manifest.json:1` retains all 151 original posting URLs and original download hashes unchanged, adds retrieval dates, and records new fragment hashes. Round 1 had no listing manifest entries or original listing-page hashes: the seven added entries explicitly leave those hashes unknown, mark URLs as reconstructed, and retain pre-trim fragment hashes separately. No fragment hash is represented as an original-page hash. `.gitattributes:9` pins fixture text to LF so byte hashes survive Windows checkouts. The new inventory/hash test is `Kor.Opportunities.Data.Tests/DccFixtureProvenanceTests.cs:14`.
9. **Filenames.** Renamed the two fixtures to `SL24SL01_CN83687.html` and `TRS18081_73944-Step-1.html` and updated the manifest. Existing tests locate these by prefix; the provenance test pins the exact new names. Removed only the two stale generated copies from the Data test output directory before testing, to avoid duplicate prefix matches on an incremental build.
10. **Fixture documentation.** `Kor.Opportunities.Data.Tests/Fixtures/Dcc/README.md:9` explains the duplicated Winnipeg description and public MERX contact provenance. `DccFixtureProvenanceTests.cs:42` asserts that both repeated headings remain twice. The README also describes trimming, hash limits and the size exception.

**Readers checked for finding 2:**

| Reader | Finding / treatment |
| --- | --- |
| `OpportunityHubSelection`, `BazaarOpportunitySelector` | Changed open/closed ordering and default eligibility to APN expiry; behavioral tests added. |
| `DccHitList.Matches`, `OpportunityRowView.DeadlineDisplay` | Already select/display APN expiry separately; existing saved-fixture hit-list tests retained. |
| `LiveOppDetailEnrichmentJob.TargetsSql` | Changed eligibility and ordering; SQL contract test added. Backfill deliberately remains eligible regardless of expiry/status/enrichment stamp. |
| `DataRetirementJob` expiry and stale-row sweeps | Both changed and individually covered by SQL contract cases; existing unowned/New protection retained. |
| `PrimePipeline` (latest definition was migration 346; earlier 47/50/53/331 checked) | Migration 391 adds APN expiry selection; SQL contract case added. Historical one-time expiry migrations were not rewritten or executed. |
| `tools/BdIntegrityCheck/Program.cs:136`, `:215`, `:897`, `:914` | Region/sector live-RFP invariants require a future bid deadline, and clock checks require a nonnull deadline. Null-deadline APNs are already excluded; unchanged, not run against a database. |
| `BdMorningReportJob.cs:156`, `:514`, `:607`; `tools/MorningBrief` | Bid-closing sections require actual future submission deadlines. The owner digest's stale-activity alternative is a CRM follow-up, not an open-listing classification. `tools/MorningBrief` contains no submission/notice deadline predicate. Unchanged. |
| `BdReportPopulationSql`, regional/sector readers in `SqlBriefDataStore`, dashboard/director deadline lists | Live-RFP/deadline lists require actual future submission deadlines; null is not treated as open. Unchanged so APN expiry is not presented as a bid due date. |
| `SqlBdDirectorStore`, `PursuitRfpReview`, pursuit/overwatch/touchstone readers | CRM stage, missing-deadline diagnostics and bid workflow remain distinct from listing expiry; missing bid deadlines are not converted into bid deadlines. Unchanged. |
| `vw_ActionableOpportunities`, opportunity list/hub stores | Ownership/status/dismissal scopes, not deadline classifiers; closed-date history remains available in the hub. Retirement supplies the automatic unowned-New status change. |
| APC/Bids & Tenders document jobs, historical opportunity readers, dedup, scoring, deadline displays/brief generators | Portal-specific jobs do not process DCC; other readers use bid dates for historical identity, scoring or display rather than treating null as open. Unchanged. |

**Fixture character counts:** measured decoded UTF-8 text, including HTML, `manifest.json` and README, excluding the binary PDF. Counts cover the complete folder, not a sample.

| Population | Before | After |
| --- | ---: | ---: |
| HTML files (158) | 2,396,381 | 1,170,904 |
| All text files (160) | 2,475,384 | 1,261,457 |

The final folder is **1,011,457 characters above** the 250,000 target. The 151 original description bodies alone contain 946,715 plain-text characters (`BeautifulSoup` text with whitespace normalization), so preserving the complete descriptions cannot meet that target. They are retained for full-description parsing, whole-corpus security assertions and the duplicated Winnipeg edge case. These measured before counts differ from the review's quoted 2,575,673 characters; no claim is made about the review tool's counting scope.

**Tests added:** 20 App cases (3 listing refresh, 5 portal/key guards, 1 hub ordering, 3 default eligibility, 4 SQL reader contracts, 4 browser extraction comparisons) and 2 Data artifact/provenance cases. Existing persistence and selector assertions were updated. The requested App filter includes every new App case.

**Requested runs:** executed unpiped from the worktree root, Debug, with both database environment variables cleared in each test process:

```powershell
$env:KOR_OPPORTUNITIES_OPPORTUNITIESDB = $null
$env:KOR_DOCTRINE_TEST_DB = $null
dotnet test Kor.Opportunities.Data.Tests -c Debug --no-restore --logger 'trx;LogFileName=dcc-round3-data.trx' --results-directory "$env:TEMP/kor-dcc-round3" --nologo -m:1

$env:KOR_OPPORTUNITIES_OPPORTUNITIESDB = $null
$env:KOR_DOCTRINE_TEST_DB = $null
dotnet test Kor.Operations.App/Kor.Transmittals.App.Tests/Kor.Operations.App.Tests.csproj -c Debug --no-restore --filter 'FullyQualifiedName~Dcc_hit_list|FullyQualifiedName~OpportunityHubTests|FullyQualifiedName~OpportunityDetailRegressionTests' --logger 'trx;LogFileName=dcc-round3-app.trx' --results-directory "$env:TEMP/kor-dcc-round3" --nologo -m:1

dotnet build Kor.Opportunities.Worker/Kor.Opportunities.Worker.csproj -c Debug --no-restore --nologo -m:1
```

| Run | Passed | Failed | Skipped | Total | Exit |
| --- | ---: | ---: | ---: | ---: | ---: |
| Data, unfiltered | 508 | 0 | 10 | 518 | 0 |
| App, unchanged Round 2 filter | 76 | 0 | 0 | 76 | 0 |
| Worker build | — | 0 errors | — | 0 warnings | 0 |

The ten Data skips are database-dependent tests, including the two SQL-parser checks; no database was supplied. TRX files are under `%TEMP%/kor-dcc-round3`.

**Additional runs and limits:**

- Before the behavioral fixes, the same App command with filter `FullyQualifiedName~DccListingRefresh|FullyQualifiedName~DccDecisionCommandsIgnore|FullyQualifiedName~DccHubSort|FullyQualifiedName~DccBazaar` and log `dcc-round3-before.trx` gave **10 failed / 2 passed / 12 total**, exit 1. The first compilation attempt incorrectly assumed `DetailEnrichedAtUtc` was a model property; that test setup was corrected before this measured failure run. No pre-fix failure is claimed for the later SQL-contract or browser-comparison cases.
- The same App command with filter `FullyQualifiedName~LiveOppDetailEnrichmentTargetsTests` and log `dcc-round3-targets.trx` gave **2 passed / 0 failed / 0 skipped**, exit 0.
- `dotnet run --project .dcc-work/FixtureCheck.csproj -c Debug --no-restore --nologo` passed the 151-posting/seven-listing differential. Earlier trimming attempts were rejected by that check because amendment badges affected closing-field selection; final trimming removes the badges as the production parser does. The ignored harness and original fixtures under `%TEMP%/kor-dcc-round3/original-fixtures` remain local review artifacts.
- Opened the freshly generated `%TEMP%/kor-bd-screens/dcc-hit-list.png` and inspected the five rows/eight columns, including separate anticipated-posting and notice-expiry text. No new screenshot was added to the repository.
- `git diff --check` passed. `git status --short` was checked: changes are scoped to this work, plus the user's already-untracked Round 3 brief. No commit, full-solution build, unfiltered App test, SQL execution, publish or deploy was performed. SQL effects, live MERX access and the unapplied migration remain untested.
