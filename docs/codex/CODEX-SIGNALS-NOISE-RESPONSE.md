# Signals noise — completed 6 December 2026

Implemented on `signals-noise`, based on `c9754b41`. No commit, database connection, migration execution, push, publish or deployment. The Worker command is ready for the lead's database dry run and subsequent application.

## Evidence checked before changing code

Searched `tools/`, `docs/`, the source providers, ingestion service, relevance gate, email adapters, Worker command dispatch, tests and schema directory. Read migration 337 and `OpportunityHubSelection.cs`. The Signals segment does select Application/Other, and migration 337 maps these two source names to Other.

Two claims in the brief needed qualification:

- BC Gov RSS already passes through `StructuralRelevanceGate` at `IngestionService.cs:133`. It does not accept literally every news release; its broad building/consultancy vocabulary admits many irrelevant releases, and it explicitly accepts bridges. The fix adds source-specific criteria at this same gate, without changing other sources' vocabulary.
- `GenericEmailFormatAdapter` already refused APC digests, closed/amended/awarded/cancelled notices, bidder lists, account messages and test RFPs. The enhancements newsletter was missing. This existing matcher is extended and reused, not replaced with a second classifier.

The local evidence is `tools/ScoringDiff/evidence/after/rows.csv`, whose accompanying summary is dated 2026-10-09. It contains **77 BC Gov rows with their exported Description fields**, and **99 mailbox rows**. The mailbox rows comprise 79 digests and 20 status/bidder/account/test messages; they do not establish a real production lead in this mailbox. These are historical saved counts, not verification of the brief's live 82/36 counts.

## Changed files

| File:line | Change |
|---|---|
| `Kor.Opportunities.Core/Ingestion/StructuralRelevanceGate.cs:9` | Makes the existing gate partial; its original evaluation and vocabulary are unchanged. |
| `Kor.Opportunities.Core/Ingestion/StructuralRelevanceGate.Signals.cs:15` | Source-specific keyword/regex tables and `EvaluateForSource` at line 51; both intake and cleanup call this entry point. |
| `Kor.Opportunities.Core/Ingestion/EmailAdapters/GenericEmailFormatAdapter.cs:49` | Shares the existing portal-mail matcher through `PortalNoticeReason`; line 222 adds newsletter/enhancements and forwarded/separator variants, retaining existing exclusions. |
| `Kor.Opportunities.Data/Ingestion/IngestionService.cs:133` | Calls the source-aware gate at the existing rejection point, before observation/opportunity persistence; existing rejection logging and candidate acknowledgement remain in place. |
| `Kor.Opportunities.Data/Ingestion/SignalsCleanup.cs:14` | CLI argument handling, dry run, row decisions, counts, apply orchestration and credential-safe errors; shared decision at line 91. |
| `Kor.Opportunities.Data/Ingestion/SqlSignalsCleanupStore.cs:11` | Reads undismissed rows by actual observation/source membership, taking the latest observation per source. Line 26 contains the conditional dismissal UPDATE; line 66 binds its parameters. |
| `Kor.Opportunities.Worker/Program.cs:98` | Dispatches `signals-cleanup` before host/service/logging initialization. |
| `Kor.Opportunities.Worker/Kor.Opportunities.Worker.csproj:11` | Worker version 1.1.3 → 1.1.4; built DLL FileVersion checked as 1.1.4.0. |
| `Kor.Opportunities.Data.Tests/Fixtures/bcgov-signals-20261206.json:1` | 77 exact saved titles/descriptions plus five brief-only titles; explicit provenance and null descriptions where unavailable. |
| `Kor.Opportunities.Data.Tests/Kor.Opportunities.Data.Tests.csproj:9` | Embeds the offline fixture. |
| `Kor.Opportunities.Data.Tests/SignalsNoiseTests.cs:13` | Fixture replay, mailbox parser/rule parity, positive and adversarial controls, and unchanged other-source evaluation. |
| `Kor.Opportunities.Data.Tests/SignalsIntakeTests.cs:16` | Runs the real ingestion service against the fixture with fake stores; checks accepted storage attempts, recorded rejects and rejection acknowledgements. |
| `Kor.Opportunities.Data.Tests/SignalsCleanupTests.cs:29` | Exercises production command orchestration with a fake store: dry run, apply, rerun, concurrent-change response, cross-source preservation, argument validation and credential-safe errors. |

## Rules as implemented

Rules are case-insensitive, deterministic and local. There is no AI/LLM call. Source names must match `BCGovNewsRss` or `BdAlertsMailbox`; other sources continue to use the original gate.

For BC Gov, HTML/entities and whitespace are normalized, including common Unicode hyphens. Rules run in this order:

1. **`bcgov-statement`**: refuse a headline containing statement(s), sworn in, appointment(s), appoint/appoints/appointed or parental leave.
2. **`bcgov-transport`**: refuse headline terms bridge(s), overpass, highway(s), SkyTrain, tunnel, roadwork, road work/crossing/closure, lane closure/reduction, traffic pattern/flow, inspection station, water main/watermain, sewer, pipeline or culvert. Also refuse these in the summary when the headline has no capital-project pattern. A bare road in a building's street address is not an exclusion.
3. **`bcgov-policy-advice`**: refuse headline terms policy/policies, guidelines, vaccination/immunization, health advice, access zones, PST, SOGI, licensing bylaws, winter weather, CT scanner(s), 3D-printed splints, rare genetic diseases, cancelled/canceled.
4. **`bcgov-program`**: refuse programme/program, training seats, certification, funding applications, new funding, partnership or emergency-response coordination when there is no physical-work evidence. Funding-programme headlines and operating-purpose headlines (new nurses/doctors/staff/jobs, recruitment, staffing, school year, new term) are refused. A funding-programme summary without a headline capital-project pattern is refused. Services/treatments/therapy headlines need physical-work evidence.
5. **`bcgov-no-building-project`**: require a building asset and capital announcement in the headline or summary. Building assets are buildings, schools/classrooms (including Elementary/Secondary name forms), hospitals, care homes/centres/facilities, health/medical/treatment/renal facilities, housing/homes/shelters/apartments/residences/dormitories, community/recreation/cultural/aquatic/childcare centres, museums, libraries, theatres, arenas, gymnasiums, courthouses, fire halls/stations, police stations, campuses and municipal halls. One pattern is new/first/expanded/replacement before an asset. Other patterns pair construction/building, renovation, redevelopment, replacement, expansion, upgrades, retrofit, revitalization, planning/plans, additions or capital-project wording before or after an asset. These pairs have at most 100 intervening characters and cannot cross `. ! ? ;` after whitespace normalization. Alternatively, a headline asset plus explicit physical work in the summary qualifies. Physical-work evidence is construction/constructing/built/renovated/renovation/redevelopment/retrofit/seismic/building permits.
6. **`bcgov-structural`**: even after the capital rule passes, the unchanged `StructuralRelevanceGate.Evaluate` must pass. Its industrial/trade exclusions cannot be overridden.

For mailbox mail, the existing subject matcher supplies the reason:

| Rule | Refused mail |
|---|---|
| `apc-digest` | Notification of New Postings, including APC daily digests. |
| `apc-closed` | APC Opportunity `<id>` Closed; also RE/FW/FWD and separator variants. |
| `apc-newsletter` | Upcoming Enhancements … APC; APC … newsletter/enhancements. |
| `mailbox-portal-notice` | Existing amended/awarded/cancelled notices, bidder/prequalified lists, APC/account messages and Test RFP subjects. |

Everything else still goes through the structural gate. Worker registration at `Program.cs:882` uses the generic adapter for all senders: it retains actual RFP/invitation mail with an HTTPS posting URL, subject (or first body line) as title, a Company line/subject prefix as buyer and a 500-character cleaned body snippet. Tests preserve a direct hospital design RFP, a prime-consultant RFP mentioning an APC posting ID, and an APC-labelled school-design posting. Those are synthetic preservation controls, not claimed live mailbox contents. No mailbox was accessed.

The Graph provider's existing handling of parser-null messages is unchanged: it leaves them unread for later polling. Candidate-level rejections still invoke the existing rejection acknowledgement. This change does not claim to fix repeated polling of adapter-rejected portal mail.

## Cleanup behavior

`signals-cleanup --db <conn> [--apply]` requires an explicit connection; help and invalid arguments return before constructing a store. Default is read-only. Each selected opportunity prints KEEP or WOULD DISMISS, ID, source names, current title and reason, followed by total/keep/would-dismiss/dismissed/changed counts.

Selection is based on `OpportunityObservations` joined to `OpportunitySources`, never key prefixes or UI kind. Rules evaluate the latest observation's title, description and buyer per source, matching the intake inputs. The current opportunity title is printed for identification. Opportunities with any other source membership, or a passing observation from either targeted source, are kept to protect merged/cross-posted leads.

With `--apply`, each refusal conditionally updates **only** `DismissedAtUtc` (UTC), `DismissedBy='signals-cleanup'`, and `DismissedReason` (named rule/reason, at most 1,000 characters). It never deletes. The UPDATE rechecks undismissed state, RowVersion, latest observation ID and source membership. A failed concurrency check prints SKIP CHANGED and returns exit 3. Other exits: 0 success/help, 1 execution failure, 2 invalid arguments. Applies commit per row; an interruption can leave earlier reported dismissals applied, and rerunning handles the remaining undismissed rows.

Undo is clearing those three fields for reviewed IDs whose DismissedBy is `signals-cleanup`. No rollback or apply was run. No migration is needed because migration 284 already supplies the dismissal columns.

## Validation actually run

All commands were unpiped and scoped to these projects in Debug.

| Check | Result |
|---|---|
| Initial `dotnet test Kor.Opportunities.Data.Tests -c Debug --filter FullyQualifiedName~SignalsNoiseTests -nologo`, before production changes | **52 failed / 33 passed / 85 total**. The initial corpus test called the original `Evaluate`, as intake then did; the mailbox test exposed the newsletter leak. After adding the source-aware entry point, the test was switched to that entry point. |
| First focused rerun | 84 passed / 1 failed: school-name forms Elementary/Secondary were missing. Fixed the vocabulary, preserving the fixture labels. |
| Focused noise/cleanup tests after that fix | 212 passed / 0 failed. |
| First complete Data suite after intake tests | 739 passed / 2 skipped / 0 failed. |
| Final `dotnet test Kor.Opportunities.Data.Tests -c Debug -nologo`, after four additional non-capital controls | **743 passed / 2 skipped / 0 failed; 745 total**, approximately 10 seconds test execution. |
| `dotnet build Kor.Opportunities.Worker -c Debug -nologo` | **Succeeded, 0 warnings, 0 errors**, 4.56 seconds. |
| `dotnet Kor.Opportunities.Worker/bin/Debug/net8.0-windows/Kor.Opportunities.Worker.dll signals-cleanup --help` | Exit **0**, expected usage, dry-run/apply/undo behavior displayed from the built binary. |
| Same built Worker with `signals-cleanup --apply` and no DB argument | Worker process exit **2**, usage only. No database access. |
| Offline replay by loading the built Core DLL and evaluating the fixture | **24 KEEP / 58 REFUSE / 82 total**; complete decisions below. |
| Built Worker DLL FileVersion | **1.1.4.0**. |
| `git diff --check` | Passed. |

The two skipped Doctrine store tests require `KOR_DOCTRINE_TEST_DB` pointing to a migrated disposable database (`DoctrineTrackRecordTests.cs:269`). No App view changed; no App or full-solution build/test was run.

## Limits and handoff

- The fixture is **not a verified copy of the 82 live undismissed BC Gov rows on 6 Dec**. It combines 77 saved database titles/descriptions with the five newer titles supplied only by the brief: lane closures, attorney-general statement, SOGI, cabinet and winter shelter spaces. Their descriptions are null, not fabricated, and truncated titles retain the brief's ellipses. It covers every title family shown in the brief; the saved museum title ends in “heritages,” where the brief says “heritage.”
- Neither SQL SELECT nor UPDATE was executed against a database. Fake-store tests establish command/rule behavior, not SQL Server schema, permissions or locking behavior. The lead's actual dry run must establish current counts and review current descriptions before applying.
- The rules use supplied title/summary text, not linked articles. A building described only in the article can be missed; unfamiliar wording or misleading summaries remain limits of keyword classification. The fixture explicitly keeps openings, milestone announcements and the school-capital roundup, as building announcements within this brief's scope.
- No live data was changed, no deployment performed and no commit created. This response and all code remain in the requested worktree for the lead.

Process: one session; three focused test runs, two full Data runs and one Worker build. No external model API or sub-agent used. Token/dollar cost and exact session duration were not measured. The useful review finding was the pre-existing mailbox filter: extending and sharing it avoids divergence between intake and cleanup.

## Complete fixture decisions

Generated from the built Core DLL, using each fixture row's saved description where available. “Brief only” means the description is unavailable. KEEP means the capital-project criteria **and** ordinary structural gate passed. Refusal identifiers refer to the rules above. These are offline decisions, not counts of actual live dismissals.

| Saved opportunity ID | Title | Decision | Rule |
|---|---|---|---|
| 12050 | Minister’s statement on North Saanich adviser | REFUSE | bcgov-statement |
| 12051 | Revitalizing Nelson’s Civic Theatre supports jobs, expands opportunities for arts, tourism | KEEP | capital project + structural |
| 12129 | Optimizing BC Hydro assets, increasing electricity capacity by 7% | REFUSE | bcgov-no-building-project |
| 12150 | Keeping Inga Lake accessible for public, anglers | REFUSE | bcgov-no-building-project |
| 12175 | Canada and British Columbia forge new partnership to accelerate homebuilding, lower costs and build new local infrastructure | REFUSE | bcgov-program |
| 12227 | Building a stronger B.C. with young climate leaders | REFUSE | bcgov-program |
| 12231 | Premier’s mission supports good-paying jobs, new opportunities for people in B.C. | REFUSE | bcgov-no-building-project |
| 12349 | Building more affordable seniors’ housing in Coquitlam | KEEP | capital project + structural |
| 12357 | Energy-efficiency upgrades will help lower costs for households with lower incomes | REFUSE | bcgov-program |
| 12358 | Opening first student housing at Capilano University in North Vancouver | KEEP | capital project + structural |
| 12367 | Building more classrooms quicker for B.C. students | KEEP | capital project + structural |
| 12523 | Temporary lane reduction planned for Clearbrook Road over Highway 1 | REFUSE | bcgov-transport |
| 12549 | Adding trades training certification for B.C. crane operators | REFUSE | bcgov-program |
| 12550 | Minister of infrastructure beginning parental leave | REFUSE | bcgov-statement |
| 12568 | Minister’s statement about new licensing bylaws approved by College of Physicians and Surgeons of BC | REFUSE | bcgov-statement |
| 12569 | Construction continues on Fraser River Tunnel Project with federal partnership | REFUSE | bcgov-transport |
| 12570 | Building a stronger food network in the Kootenays | REFUSE | bcgov-no-building-project |
| 12606 | Improved emergency care services at Royal Inland Hospital | REFUSE | bcgov-program |
| 12628 | Bringing more in-person legal services to survivors of family violence | REFUSE | bcgov-program |
| 22652 | Protecting new wetland habitat in Omineca region | REFUSE | bcgov-no-building-project |
| 22677 | BC Children’s Hospital’s centre for health complexity reaches 50% construction milestone | KEEP | capital project + structural |
| 22689 | Adding involuntary care facilities in Surrey, Prince George | KEEP | capital project + structural |
| 22835 | Training workers to support major projects in Nechako region | REFUSE | bcgov-no-building-project |
| 22912 | Building stronger tourism economy in the Kootenays | REFUSE | bcgov-no-building-project |
| 23027 | Building new supportive homes, shelter for people in Courtenay | KEEP | capital project + structural |
| 23034 | Providing funding through BC Parks Licence Plate Program | REFUSE | bcgov-program |
| 23035 | Tripling public charging network by 2035 | REFUSE | bcgov-no-building-project |
| 23036 | Strengthening emergency operations centres in B.C. | REFUSE | bcgov-program |
| 23153 | Getting hands-on carpentry training in Williams Lake | REFUSE | bcgov-no-building-project |
| 23154 | Expanding skilled-trades training seats in Nanaimo | REFUSE | bcgov-program |
| 23165 | Evacuation contingency protocols in place for Highway 99 Soo River Bridge construction site | REFUSE | bcgov-transport |
| 23176 | New CT scanner project underway at Kootenay Lake Hospital | REFUSE | bcgov-policy-advice |
| 23200 | Expanding skilled-trades training in Surrey | REFUSE | bcgov-program |
| 23201 | Improving access to care through new renal facility | KEEP | capital project + structural |
| 23313 | B.C.’s future doctors start classes at SFU Stephens Family School of Medicine | KEEP | capital project + structural |
| 23382 | Highway 99 overnight closures planned in Delta Aug. 10, 11 | REFUSE | bcgov-transport |
| 23388 | Protecting people in B.C., building on B.C.’s strengths | REFUSE | bcgov-no-building-project |
| 23435 | Improving traffic flow, safety with Keating Cross Road Overpass completion | REFUSE | bcgov-transport |
| 23496 | Bridge replacement planned for Marion Main Forest Service Road on Vancouver Island | REFUSE | bcgov-transport |
| 23591 | Highway 99 northbound overnight closures planned in Delta | REFUSE | bcgov-transport |
| 23655 | Campuses made safer with updated overdose prevention guidelines | REFUSE | bcgov-policy-advice |
| 23656 | Supporting students in Coquitlam School District | KEEP | capital project + structural |
| 23702 | B.C., First Nations Fisheries Council strengthen collaboration | REFUSE | bcgov-no-building-project |
| 23728 | Minister’s, provincial health officer’s statements on back-to-school vaccinations | REFUSE | bcgov-statement |
| 23729 | Building a stronger tourism economy in northern B.C. | REFUSE | bcgov-no-building-project |
| 23742 | Upgrading spaces for post-secondary students in Burnaby | KEEP | capital project + structural |
| 23776 | Opening more child care spaces in schools | REFUSE | bcgov-program |
| 23813 | Marking 250 school capital projects in B.C. since 2017 | KEEP | capital project + structural |
| 23835 | Opening new shelter with supports in Kamloops | KEEP | capital project + structural |
| 23871 | Minister’s, adviser’s statements on Downtown Eastside contract extension | REFUSE | bcgov-statement |
| 23872 | Minister’s, mayor’s, MLA’s statements on recovery-oriented housing in Nanaimo | REFUSE | bcgov-statement |
| 23873 | Expanding skilled-trades training seats in the Lower Mainland | REFUSE | bcgov-program |
| 25453 | Beginning construction on mental-health, substance-use treatment facility in Surrey | KEEP | capital project + structural |
| 28002 | Access zones in place to protect students, staff this school year | REFUSE | bcgov-policy-advice |
| 28003 | Minister’s statement on returning to school | REFUSE | bcgov-statement |
| 28014 | 23 new and improved B.C. schools opening, including two in Maple Ridge | KEEP | capital project + structural |
| 28074 | Traffic-pattern change planned for Highway 11 interchange | REFUSE | bcgov-transport |
| 39104 | 23 new, improved schools opening in B.C., including one in North Vancouver | KEEP | capital project + structural |
| 39127 | Powering Metro Vancouver’s first net-zero-emission school | KEEP | capital project + structural |
| 39136 | Building wildfire resilience throughout B.C. | REFUSE | bcgov-program |
| 39230 | Advancing patient care with 3D-printed splints | REFUSE | bcgov-policy-advice |
| 39231 | Province names SkyTrain extension in honour of former premier Dave Barrett | REFUSE | bcgov-transport |
| 39308 | 23 new, improved schools opening in B.C., including one in Langley | KEEP | capital project + structural |
| 39321 | Construction begins on new Peardonville Road crossing of Highway 1 | REFUSE | bcgov-transport |
| 39347 | B.C. pauses PST expansion to professional services amid ongoing trade uncertainty | REFUSE | bcgov-policy-advice |
| 39348 | Improving health care for people in Surrey | REFUSE | bcgov-no-building-project |
| 39349 | Upgrading Agassiz-Rosedale Bridge to improve safety, reliability and service life | REFUSE | bcgov-transport |
| 39374 | Starting construction on new Pitt Meadows Secondary school | KEEP | capital project + structural |
| 39375 | Province, Surrey advance planning for museum honouring Canadians of South Asian heritages | KEEP | capital project + structural |
| 39386 | Advancing treatment for children with rare genetic diseases | REFUSE | bcgov-policy-advice |
| 39400 | Moving forward on renewed plan to redevelop Burnaby Hospital | KEEP | capital project + structural |
| 39401 | New urgent and primary care centre coming to Sooke | KEEP | capital project + structural |
| 39402 | Construction starting on long-term care home in Lantzville | KEEP | capital project + structural |
| 39416 | Langley Launcher arrives home as SkyTrain project advances | REFUSE | bcgov-transport |
| 39417 | Beginning construction on new Red Rock Inspection Station | REFUSE | bcgov-transport |
| 39440 | 23 new, improved schools opening in B.C., including two in Richmond | KEEP | capital project + structural |
| 39762 | Traffic-pattern change planned for Highway 11 at Highway 1 | REFUSE | bcgov-transport |
| Brief only | Nighttime lane closures, delays expected on Coquitlam River Bridge | REFUSE | bcgov-transport |
| Brief only | Attorney general's statement on Supreme Court of Canada decision in English Montreal ... | REFUSE | bcgov-statement |
| Brief only | SOGI 123 material removed from government resources ... | REFUSE | bcgov-policy-advice |
| Brief only | New cabinet sworn in ... | REFUSE | bcgov-statement |
| Brief only | Shelter spaces opening for people in need during winter weather | REFUSE | bcgov-policy-advice |

The three APC examples in the brief use the same shared matcher at intake and cleanup:

| Title | Decision | Rule |
|---|---|---|
| APC - Notification of New Postings for KOR Structural AB - daily | REFUSE | apc-digest |
| APC Opportunity AB-2026-06999 Closed | REFUSE | apc-closed |
| Upcoming Enhancements to E-submission in APC | REFUSE | apc-newsletter |

## Round 2

Completed 6 December 2026 in the same `signals-noise` worktree, without committing. Read both briefs and the Round 1 response, then searched the lifecycle store and its callers, ingestion/provider/dispatcher code, cleanup tests, news stores, Worker registrations, schema scripts, and saved source evidence under `docs/` and `tools/`. The Round 1 claims about a standalone dismissal UPDATE and undo by clearing fields are superseded by this section.

**1. Cleanup now reuses the audited opportunity lifecycle SQL.**

| File:line | Implementation and evidence |
|---|---|
| `Kor.Opportunities.Data/MajorProjects/SqlPursuitLifecycleStore.cs:223` | Extracts the existing dismissal transaction opening and transition body into shared constant fragments. `DismissOpportunitySql` at line 254 composes those same fragments for the existing human action. The UPDATE, lifecycle guards, audit and commit behavior remain the existing implementation. |
| `Kor.Opportunities.Data/MajorProjects/SqlPursuitLifecycleStore.cs:229` | The shared body requires `Status = 1` (New), `OwnerStaffId IS NULL`, and no existing dismissal. It stamps dismissal and update metadata, inserts `OppDismiss` into `OpportunityAssignmentLog`, and commits together; a guard failure rolls back and returns 0. |
| `Kor.Opportunities.Data/Ingestion/SqlSignalsCleanupStore.cs:31` | Cleanup composes those shared fragments around its snapshot guard. It still checks RowVersion, latest observation ID and source membership. Opportunity update locks and observation/source range locks (`HOLDLOCK`) keep the checks inside the same transaction as dismissal and audit. A failed snapshot guard rolls back and returns 0 before the shared UPDATE. |
| `Kor.Opportunities.Data/Ingestion/SqlSignalsCleanupStore.cs:76` | Reads the lifecycle's scalar result, since `SET NOCOUNT ON` makes affected-row counts unsuitable. The actual command binds `@me` to `signals-cleanup` and `@reason` to the intake rule/reason at lines 93–94. |
| `Kor.Opportunities.Data/Ingestion/SignalsCleanup.cs:92` | Dry run and apply both KEEP rows outside the unowned New pool. The SELECT now reads status/owner at `SqlSignalsCleanupStore.cs:13`; apply still rechecks the SQL guards. Existing dry-run default, cross-source protection, output counts and exits remain: 0 success/help, 1 execution failure, 2 invalid arguments, 3 changed row/lifecycle conflict (`SignalsCleanup.cs:67`). |
| `Kor.Opportunities.Data/MajorProjects/SqlPursuitLifecycleStore.cs:256` | Existing `RestoreOpportunitySql` clears dismissal fields, stamps update metadata and writes `OppRestore` in one transaction. `RestoreOpportunityAsync` at line 314 remains the undo API. Cleanup help at `SignalsCleanup.cs:116` now directs reviewed IDs through that API. Directly clearing fields would bypass its audit and is no longer the undo guidance. |

Tests at `Kor.Opportunities.Data.Tests/SignalsCleanupTests.cs:19` check the compiled SQL's transaction, lifecycle guards, audit and snapshot checks. Line 43 checks the actual unopened command's SQL and parameters, including equality with the fragments used by the human action. Line 82 exercises six owned/non-New cases in both dry run and apply; line 98 checks audited-restore help. The existing dry-run, apply, rerun, conflict and exit-code tests remain. These are offline SQL-contract and orchestration checks, not execution against SQL Server.

**2. Feed refresh preserves dismissal.**

`Kor.Opportunities.Data/Ingestion/IngestionService.cs:290` refreshes an existing opportunity when the observation is a duplicate. Line 349 does the same when a new observation resolves to an existing opportunity. Both call `RefreshExistingAsync` at line 372. Its record copy at line 407 preserves `DismissedAtUtc`, `DismissedBy` and `DismissedReason`; it changes scoring and feed-owned/backfilled fields, then calls the store at line 432. The SQL UPDATE in `Kor.Opportunities.Data/Opportunities/SqlOpportunityStore.cs:426` does not assign any dismissal column and requires the expected RowVersion at line 453. A concurrent update is handled at `IngestionService.cs:435`, without restoring the row. No production refresh behavior needed changing; its preservation contract now has a comment.

Added `ResentItemRefreshesExistingOpportunityWithoutRestoringDismissal` at `Kor.Opportunities.Data.Tests/SignalsIntakeTests.cs:24`: four cases cover BC Gov and mailbox sources, each through duplicate-observation and new-observation refresh. They start with a dismissed existing row, send an accepted building candidate, assert exactly one existing-row update, verify buyer/province/score actually refresh, and assert all three dismissal fields and RowVersion survive. A rejected candidate cannot mask this test by returning before refresh. All four already passed against Round 1 production code, confirming preservation rather than claiming a new refresh fix. Database persistence is established by code inspection here, not by an integration test run.

**3. The news aggregator is a separate path, and its classifier uses an LLM.**

The BC Gov Opportunities intake is the RSS provider: historical source evidence lists `BCGovNewsRss` as type 3 at `docs/BD-Module-GapAnalysis-2026-06-21.md:142`; Worker registers `RssOpportunityProvider` at `Kor.Opportunities.Worker/Program.cs:705`. Its source type is RSS at `Kor.Opportunities.Data/Ingestion/Providers/RssOpportunityProvider.cs:27`, and it produces opportunity candidates at line 143. `IngestionDispatcher.cs:99` selects by source type and calls `IngestionService` at line 112. The existing source-specific rule runs at `IngestionService.cs:133` before observation/opportunity persistence.

`NewsFeedPollService` and `NewsMentionClassifier` do **not** write those Opportunity rows. Worker registers them separately at `Program.cs:392` and `Program.cs:411`, using `INewsStore`. The poller reads active news feeds at `Kor.Opportunities.Data/Awards/NewsFeedPollService.cs:40` and inserts articles at line 94. `SqlNewsStore.cs:28` reads `opportunities.NewsFeed`; line 58 writes `opportunities.NewsArticle`. The classifier reads pending articles at `NewsMentionClassifier.cs:97`, resolves organizations, and records mentions at line 147; `SqlNewsStore.cs:159` writes `opportunities.NewsArticleOrgMention`.

The classifier **does call Anthropic**: endpoint/default model at `Kor.Opportunities.Data/Awards/NewsMentionClassifier.cs:22`, request construction at line 219, HTTP send at line 226. Worker supplies its key/model through options and environment fallback at `Program.cs:417`. Per the brief, this LLM path and its registrations were left unchanged for Ian's decision. No classifier, news polling job or external model call was run. Live news-feed configuration and runtime activation were not inspected.

**Validation actually run in Round 2:**

Builds/tests were unpiped, in Debug, and scoped to the requested projects. The shell had `KOR_OPPORTUNITIES_OPPORTUNITIESDB` configured. Before each test command, its child PowerShell process cleared that variable and `KOR_DOCTRINE_TEST_DB`; no connection-string value was printed or saved. This preserves the brief's no-database scope even for tests that otherwise use the live database.

| Check | Result |
|---|---|
| Initial focused test build | Compile failure in the new test: used nonexistent `OpportunityCandidate.ExternalId`. Corrected to the existing `ExternalReference`; no production fix had been made. |
| `dotnet test Kor.Opportunities.Data.Tests -c Debug --filter 'FullyQualifiedName~SignalsCleanupTests\|FullyQualifiedName~SignalsIntakeTests' -nologo`, before the production fix | **1 failed / 19 passed / 0 skipped / 20 total**. The new cleanup SQL-contract test failed because the standalone UPDATE had no `BEGIN TRANSACTION`; the four dismissal-preservation cases passed. |
| Same focused command after the fix and remaining tests | **28 passed / 0 failed / 0 skipped**. |
| `dotnet test Kor.Opportunities.Data.Tests -c Debug -nologo` | Run twice, the second after the final help wording correction: **748 passed / 10 skipped / 0 failed; 758 total** on each run, about 10 seconds test execution. |
| `dotnet build Kor.Opportunities.Worker -c Debug -nologo` | **Succeeded, 0 warnings, 0 errors**, 4.15 seconds. |
| `dotnet Kor.Opportunities.Worker/bin/Debug/net8.0-windows/Kor.Opportunities.Worker.dll signals-cleanup --help` | Exit **0**. Built output displayed audited dismissal, lifecycle-conflict handling and the existing `RestoreOpportunityAsync` undo guidance. |
| Same built Worker with `signals-cleanup --apply` and no `--db` | Explicitly captured Worker exit **2**, usage only; no store constructed. |
| `git diff --check` | Passed. |

There are 13 added offline test cases. The 10 skips are six pursuit-lifecycle integration cases, two SQL/database checks and two Doctrine store cases. Compared with Round 1's reported totals, eight more database-dependent cases are skipped because the live connection variable was cleared. SQL syntax/schema/permissions, actual audit insertion/restore, and concurrent locking were **not executed against a database**. No cleanup database dry run, apply, restore, migration, publish, deployment, commit or push was performed. Round 1 changes remain intact; Round 2 changes only the shared lifecycle SQL, cleanup store/command, ingestion contract comment, two test files and this appended section. One session, no sub-agents or external model APIs; token/dollar cost was not measured.

## Round 3

Completed 6 December 2026 on `signals-noise`, starting at `40c3b96c`, without committing. The goal was to hide Won/Lost signals by default while preserving explicit status choices, ownership and bid history. Completion required the requested filtered App tests, an App Debug build, and this evidence record. Work used local code, mocked stores and saved render fixtures; no database, publish, push or deployment.

Read the Round 3 brief and repository guidance, then searched `tools/`, `docs/`, the hub predicate and its callers, status filtering, Grab eligibility and existing App tests. Confirmed the original predicate checked kind/dismissal but not status, the list's status filter starts null, and `OpportunityStatus.Lost` is 7. The brief's live dismissal counts, 74 remaining rows, deployment state and attribution to DataRetirementJob were **not independently verified**: that would require the prohibited database/live inspection.

**Implementation and regression coverage:**

| File:line | Change or evidence |
|---|---|
| `Kor.Operations.App/BusinessDevelopment/Workspace/OpportunityHubSelection.cs:48` | Adds an optional status choice. The Signals branch at line 55 hides Won and Lost for both Application and Other unless the chosen status equals the row's status. Existing kind/dismissal checks and Bids/Mine branches remain intact. |
| `Kor.Operations.App/Opportunities/OpportunitiesViewModel.cs:1104` | Passes `StatusFilter` into the shared predicate. The exact-status filter at line 1109 still applies, so choosing Lost shows Lost only, choosing Won shows Won only, and clearing the choice restores open signals. The small-work count at line 67 uses the same filtering path. |
| `Kor.Operations.App/Opportunities/OpportunitiesViewModel.cs:1055` | Preserves explicit deep-link reveal: opening a closed signal selects its status when needed. Simply clearing the status filter would now leave that selected row hidden. |
| `Kor.Operations.App/BusinessDevelopment/Workspace/BazaarViewModel.cs:66` | Existing Grab caller inherits the shared default. Inspection also found that `BazaarOpportunitySelector.cs:29` already requires New status, so Grab was already excluding Won/Lost; no separate Grab production edit was needed. |
| `Kor.Operations.App/BusinessDevelopment/Workspace/OpportunitiesHubView.xaml.cs:158` | Existing Signals tab count also inherits the new default predicate. No header code change. |
| `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/OpportunityHubStatusTests.cs:21` | Four default-exclusion cases: Won/Lost crossed with Other/Application. |
| `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/OpportunityHubStatusTests.cs:29` | Four cases retain Won/Lost in Bids for Bid/Award kinds, through both the predicate and collection view. |
| `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/OpportunityHubStatusTests.cs:45` | Four Mine cases, one per kind, each checking all five statuses and excluding another owner's Lost row. |
| `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/OpportunityHubStatusTests.cs:66` | Four explicit-status cases exercise default open rows, Won/Lost selection, clearing, New selection, and continued dismissal/kind exclusion in the real collection view. |
| `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/OpportunityHubStatusTests.cs:87` | Small-work count follows the same status choice and reveal behavior. |
| `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/OpportunityHubStatusTests.cs:108` | Four deep-link cases preserve closed-signal reveal through ID/key selection, with conflicting filters initially present. |
| `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/OpportunityHubStatusTests.cs:126` | Two Grab cases retain only unowned, undismissed New signals, for Other/Application. |

There are **23 new offline test cases**. They check the shared predicate, actual view-model collection filtering/counts, ownership, explicit status choices, deep links and Grab eligibility. They do not execute SQL, verify live populations or drive a live window's input routing; a broken Status ComboBox binding could escape these new checks. The existing Defence source-specific behavior is unchanged and covered by the requested Dcc tests.

**Validation actually run:**

Both test commands cleared `KOR_HUB_VERIFY_DB`, `KOR_OPPORTUNITIES_OPPORTUNITIESDB` and `KOR_DOCTRINE_TEST_DB` in their child PowerShell process; no credential values were printed or saved. Commands were unpiped and used Debug.

1. Before changing production code:

   ```powershell
   dotnet test 'Kor.Operations.App/Kor.Transmittals.App.Tests/Kor.Operations.App.Tests.csproj' -c Debug --filter 'FullyQualifiedName~OpportunityHubStatusTests' -nologo
   ```

   **9 failed / 14 passed / 0 skipped / 23 total; exit 1.** Four default-exclusion cases and four collection-view cases showed the closed rows still visible; the small-work count was 3 instead of 1. Bids, Mine, Grab and deep-link preservation cases passed against the pre-fix production code.

2. After the production fix, the requested gate:

   ```powershell
   dotnet test 'Kor.Operations.App/Kor.Transmittals.App.Tests/Kor.Operations.App.Tests.csproj' -c Debug --filter 'FullyQualifiedName~OpportunityHub|FullyQualifiedName~Dcc|FullyQualifiedName~Bazaar|FullyQualifiedName~BdScreensRender' -nologo
   ```

   **143 passed / 2 skipped / 0 failed / 145 total; exit 0**, 31 seconds test execution. All 23 new cases passed. The skips were the two opt-in `OpportunityHubLiveTests`, as required by the no-database scope.

3. I initially ran the brief's shorthand `dotnet build 'Kor.Operations.App' -c Debug -nologo`. It selected `Kor.Operations.App/Kor.Operations.App.sln`, inadvertently building beyond the authorized project scope. It finished with **exit 1, 0 warnings, 1 error**: EmailFilerv2's documented `MSB4019` OfficeTools-target mismatch under dotnet. This was an incorrect build target, not evidence that EmailFilerv2 is broken. The corrected project-only command was:

   ```powershell
   dotnet build 'Kor.Operations.App/Kor.Operations.App.csproj' -c Debug -nologo
   ```

   **Succeeded; exit 0, 0 warnings, 0 errors**, 3.01 seconds. Use the explicit `.csproj` path for this App build; the directory also contains a solution.

4. Opened the freshly generated `%TEMP%/kor-bd-screens/dcc-ordinary-1366x768.png` and `dcc-grab-1366x768.png`. Both display populated grids and their headers. These are existing DCC/Bids fixture renders, not visual proof of live Signals population changes.

5. `git diff --check` passed. Final scope is two production files, one new test file and this appended response. The user-supplied `docs/codex/CODEX-SIGNALS-NOISE-3.md` was already untracked and remains unchanged. No pre-existing application or process was closed.

Process record: one session, no sub-agents, two test runs, two standalone build attempts (one mistakenly selected the solution), no external model calls; token/dollar cost was not measured. The tests reproduced the defect in nine cases before the fix. The process correction is to use the explicit App `.csproj` for builds, even when a brief abbreviates the target to its directory.
