# DCC decision fields 4 — response

Committed by the lead as 41adf3a5.

Completed on 2026-12-06 in `C:\VIsual Studio Projects\Operations-dcc-9663`, branch `dcc-9663`, starting HEAD `414c65d2`. Changes were uncommitted at the original handoff. The brief and review-minors file were already untracked when work began; the review input is now preserved at the end of this response. No database access, migration, fixture refetch, push, publish or deploy was performed during that work. Deployment/backfill claims in the brief were not independently verified.

## Result and implementation

DCC postings use the ordinary Opportunities columns in Signals, Bids and Mine. The existing kind picker now includes **Defence (DCC)**; choosing it shows open DCC work across segments, including unknown routes. **Contractors only** requires **All work**. Search, province, status and tier remain additional filters. Grab retains its existing unclaimed/New/undismissed eligibility rules.

Prior art checked: searched `docs/codex`, `tools`, the existing Opportunities/Hub/Grab views, ingestion and DCC tests. Reused the local saved corpus, `OpportunityHubSelection`, `PublishedClock`, the ordinary grid and `BdScreensRenderTests`. Ran and opened the old hit-list render before changing code. The final validation commands below cover Data, App regressions/renders, App build and Worker build.

| Change | File:line |
| --- | --- |
| Removed checkbox, saved/restored-filter state, route comparer and column swap; deleted `DccHitList.cs` and its linked Data test compilation and obsolete tests. | `Kor.Operations.App/Opportunities/OpportunitiesViewModel.cs:74`, `Kor.Operations.App/Opportunities/OpportunitiesView.xaml.cs:40`, `Kor.Opportunities.Data.Tests/Kor.Opportunities.Data.Tests.csproj:8` |
| Published value text takes precedence; numeric fallback uses compact invariant dollars. Routes read “Bid direct”, “Join a design-build team”, “Through a contractor”, “Contractors only”. Unknowns are blank. APNs display notice expiry plus anticipated posting. | `Kor.Operations.App/Opportunities/OpportunityRowView.cs:103` |
| Value, Route and Security remain visible in the ordinary grid. Existing ordinary columns remain; supporting/admin columns remain available through More. Wrapped cells and adjusted widths fit the requested sizes. | `Kor.Operations.App/Opportunities/OpportunitiesView.xaml:202`, `:266`; `Kor.Operations.App/Opportunities/OpportunitiesView.xaml.cs:44` |
| Value-header clicks sort the numeric `Model.EstimatedValue` descending first, ascending on the next click; stable ID tie-break. User sorting survives filter refresh. Both grids use this handler. | `Kor.Operations.App/Opportunities/OpportunityGridSorting.cs:10`, `Kor.Operations.App/Opportunities/OpportunitiesViewModel.cs:88` |
| Exposed the existing kind/work ComboBoxes, added Defence (DCC), kept the source choice across segment buttons, and retained All work. Shared source eligibility checks status, dismissal and APN/bid expiry. Deep links reveal rows outside the chosen source. | `Kor.Operations.App/BusinessDevelopment/Workspace/OpportunitiesHubView.xaml:42`, `OpportunitiesHubView.xaml.cs:60`; `OpportunityHubSelection.cs:18`; `Kor.Operations.App/Opportunities/OpportunitiesViewModel.cs:1036`, `:1087` |
| Grab displays the same decision fields and numeric sorting, with the shared source/work filter and existing availability rules. | `Kor.Operations.App/BusinessDevelopment/Workspace/BazaarView.xaml:84`, `BazaarView.xaml.cs:36`, `BazaarViewModel.cs:49` |
| At narrow widths the selected-record panel moves beneath the list so selecting a row does not force horizontal scrolling. | `Kor.Operations.App/Opportunities/OpportunitiesView.xaml:177`, `OpportunitiesView.xaml.cs:60` |
| Removed script/style/template/noscript elements before fallback parsing; normalized DCC PCT/ABT clock labels. | `Kor.Opportunities.Data/Ingestion/Scraping/MerxDccLiveDetailExtractor.Decisions.cs:24`, `:40` |
| Province refresh now trims/limits incoming values just like inserts, fills blank values, and preserves populated values. Refresh has an internal, compile-time test seam. | `Kor.Opportunities.Data/Ingestion/IngestionService.cs:358`, `:371`, `:414` |
| Singleton awards scraper obtains/disposes a factory client per fetch; registration documents the existing scheduler/poller route. | `Kor.Opportunities.Data/Ingestion/Scraping/DccAwardsScraper.cs:14`, `Kor.Opportunities.Worker/Program.cs:812` |

The clock review found a real defect beyond the original description of minor 8: **19 of 151** saved closing fields used `PCT` and parsed as null. `EverySavedClosingDateSurvivesDetailParsing` was run before the clock fix and failed, listing those 19 files. After normalizing PCT to Pacific time, all 151 closings parse. ABT continues to use Mountain time, including the saved Manitoba anomaly. The interior-BC NPP source-list test pins July 17, 2028 at 14:00, offset −07:00; it does not substitute the preferred 2025 response date.

## All 25 review minors

Numbers follow the supplied review file's order. Fixture paths below are under `Kor.Opportunities.Data.Tests/Fixtures/Dcc/`. Existing HTML/PDF bytes were preserved. Where original HTML is absent, annotations describe the saved capture without claiming independent proof of the publisher's original page.

| # | Review commit / issue | Outcome |
| ---: | --- | --- |
| 1 | `244b69b148` — repeated Winnipeg notice | Annotated `manifest.json:611` as verbatim repeated captured text; retained both copies. Existing repeated-heading test passed (`DccFixtureProvenanceTests.cs:49`). |
| 2 | `244b69b148` — manifest not reviewed with 24 fixtures | No missing-file repair needed in current HEAD. Inventory/hash test checks every one of the 158 HTML files against the manifest, including these captures (`DccFixtureProvenanceTests.cs:14`). |
| 3 | `244b69b148` — Shilo ABT in Manitoba | Annotated `manifest.json:648`; kept the source label. Test pins MB location and the published Mountain-clock instant (`DccFixtureProvenanceTests.cs:98`). |
| 4 | `69145ba302` — Stephen/Sarah contact mismatch | Annotated `manifest.json:741`. The structured email is actually `PCO@dcc-cdc.gc.ca`; Sarah's email is in the body. Test pins structured precedence and retained conflicting body text; it does not infer a person's identity. |
| 5 | `69145ba302` — missing fields, multiple locations, uneven filenames | Annotated missing-field and double-underscore cases (`manifest.json:92`, `:120`, `:274`, `:411`). Tests preserve absent Project Type, combine MB/YT/NT/NU, and resolve filenames through manifest `fixture`. No renaming or invented fields. |
| 6 | `69145ba302` — fixture-only commit/manifest coverage unreviewed | Current inventory gate verifies all HTML files and hashes; missing-field cases have parser assertions. No missing historical fixture was found by this gate. |
| 7 | `deb50285fd` — KN27SL01 lacks Project Type | Annotated `manifest.json:293`; test verifies title-driven APN classification without that field (`DccFixtureProvenanceTests.cs:60`). |
| 8 | `deb50285fd` — 2028–2029 closings versus 2025 prose | Annotated `manifest.json:1310`, preserved both dates, and pinned the published 2028 closing. Also fixed the PCT parsing gap with a failing-before/final-passing 151-posting gate. This NPP source list is not classified as an APN. |
| 9 | `deb50285fd` — standalone period | Annotated `manifest.json:1291`; parser test pins the retained standalone period. No text “repair”. |
| 10 | `b5d72abda3` — Valcartier/Montreal mismatch | Annotated `manifest.json:686`. Test retains the contradictory body heading and structured QC location/title. Parser province input remains structured regions/job location/title, not the description heading. |
| 11 | `b5d72abda3` — NPP versus APN title | Annotated `manifest.json:538`, `:676`; two tests verify APN title wins, expiry is populated and bid deadline is null (`DccFixtureProvenanceTests.cs:70`). |
| 12 | `1437b4fc41` — README round references/uncheckable claims | Rewrote `README.md:1` as a standalone inventory, provenance-limit and test guide. Removed dependency on a separate round response and undocumented trimming measurements. |
| 13 | `1437b4fc41` — TT200006/TT200002 mismatch | Annotated `manifest.json:64`, documented it in README and pinned the description's differing identifier. Filename remains unchanged. |
| 14 | `1437b4fc41` — PDF “original” lacks hash | Added PDF entry at `manifest.json:1438`, current byte hash, recorded source URLs/date and explicit absence of a download-time hash. Removed the unsupported original-download claim from README. |
| 15 | `76b770295a` — listing hashes cannot prove original pages | No hash reconstruction attempted. Existing null download hashes/reconstructed-URL notes remain; README explicitly distinguishes original pages, prior fragments and current artifacts. Inventory tests enforce those limitations. |
| 16 | `76b770295a` — PDF manifest entry absent | Confirmed missing in starting manifest; added it. Inventory now covers 158 HTML files plus one PDF, with the PDF's current SHA-256 checked. |
| 17 | `76b770295a` — number-to-filename assumptions | Data fixture loader now resolves the manifest's `fixture` field (`DccDecisionFieldsTests.cs:9`); new App helper does the same (`DccOpportunityListTests.cs:27`). Numbers are never converted into filenames. |
| 18 | `414c65d20a` — script/style fallback contamination | Fixed by removing non-page-text elements before all field/fallback reads (`MerxDccLiveDetailExtractor.Decisions.cs:24`). Two synthetic full-page cases cover login/error content and a wrapped saved posting (`DccDecisionFieldsTests.cs:21`). No live-page claim. |
| 19 | `414c65d20a` — province fill normalization/doc comment | Fixed trim/50-character bound, blank handling and comment. Five cases run against both DCC and APC keys, including populated-value preservation (`OpportunityDetailRegressionTests.DccRound3.cs:128`). |
| 20 | `414c65d20a` — singleton HttpClient/scheduler ambiguity | Factory client now created and disposed per fetch; regression exercises two fetches and disposal on failure. Existing scheduler route verified in code: `OpportunitySourceCronScheduler.cs:118` includes enabled `QuartzManaged=0` sources, then `IngestionTriggerPollerBackgroundService.cs:139` dispatches supported award types. Seed remains disabled. No scheduler/database execution was claimed. |
| 21 | `414c65d20a` — expiry `<` became `<=` for all rows | No code change needed. Equality is correctly closed for both real bid deadlines and APN expiries, consistent with open selectors using `> now`. Existing SQL-contract and −1/0/+1 expiry boundary tests passed. `DataRetirementJob.cs:38` retains `<=`; this is not a live SQL execution test. |
| 22 | `414c65d20a` — accidental alphabetical/unclassified route priority | Removed the hit-list comparer entirely. Unknown routes remain eligible but blank; segment sort or an explicit header click controls order. Numeric Value sorting has a behavioral test. |
| 23 | `414c65d20a` — reflection refresh test/null dependencies | `RefreshExistingAsync` is internal and called directly. Tests supply mocks for every service dependency (`OpportunityDetailRegressionTests.DccRound3.cs:108`); rename errors now fail compilation. |
| 24 | `414c65d20a` — dangling XAML terminators/double spaces | Cleaned grid definitions and Header attribute spacing in `OpportunitiesView.xaml:200`. |
| 25 | `414c65d20a` — stale earlier response statements | Added an explicit historical/superseded notice to `docs/codex/CODEX-DCC-DECISION-FIELDS-RESPONSE.md:3` and corrected the old unchanged-TargetsSql sentence. It points to the Round 3 Playwright/expiry changes and this current response. |

## Tests and renders

Added/extended tests:

- `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/DccOpportunityListTests.cs:70`: six numeric-format cases, four saved-route cases, blank values/published range and regional text, numeric descending/ascending sorting with nulls and filter refresh, three segment/filter cases, deep-link reveal, and Grab availability/All work behavior. **17 cases**.
- `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/BdScreensRenderTests.cs:69`: **two size cases** replace the obsolete mode/snapshot tests. They exercise the actual kind picker/segment buttons, unchanged columns across source-filtered segments, mixed normal rows, Grab and selected-detail layouts. The render gate checks horizontal scroll extent and realized text dimensions (`:134`).
- `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/OpportunityDetailRegressionTests.DccRound3.cs:96`: direct refresh invocation with complete mocks; five additional province cases at `:128`.
- `Kor.Opportunities.Data.Tests/DccDecisionFieldsTests.cs:21`: two script/style contamination cases.
- `Kor.Opportunities.Data.Tests/DccFixtureProvenanceTests.cs:14`: expanded inventory/PDF hash check; missing-type, NPP-title, preserved-quirk and 151-closing tests.
- `Kor.Opportunities.Data.Tests/DccAwardsScraperTests.cs:9`: factory-client lifetime/disposal test. Existing saved-PDF 117-row and freshness tests remain.

Opened and visually inspected these final ordinary-list images after the full App run:

1. `C:\Users\ilalonde\AppData\Local\Temp\kor-bd-screens\dcc-ordinary-1366x768.png` — five saved DCC postings mixed with two non-DCC rows, all seven rows visible. All nine headers (Filed / posted, Repeat, Name, Buyer, Status, Value, Route, Security, Posting / closing) and values fit without clipped text or horizontal scrolling. The three-zone budget, two-stage anticipated posting and long names wrap fully. Unknown decision fields are blank. The numeric non-DCC example shows `$1.2B`; source-published estimate text is retained exactly.
2. `C:\Users\ilalonde\AppData\Local\Temp\kor-bd-screens\dcc-ordinary-1920x1080.png` — the same seven mixed rows and nine complete headers/values, with more title space. No clipped text or horizontal scrolling; expiry and anticipated posting remain distinct and readable.

Also opened `dcc-grab-1366x768.png` and `dcc-selected-1366x768.png` in that same temp folder. Grab includes all decision columns; long values wrap and the list scrolls vertically. At 1366, the detail pane sits below the grid and the columns still fit horizontally; fewer rows fit vertically. The harness also generated the corresponding 1920-sized auxiliary images, but those two auxiliary images were not visually inspected. No new render was written into the repository.

These are WPF views rendered with the real themes and mocked stores at 96 DPI, without opening windows or running Loaded service calls. Saved expired dates are moved forward only for stable UI/filter fixtures; parser tests use the original dates. No live database, deployed window chrome, other DPI settings, or original unsaved source pages are certified.

## Commands and measured outcomes

All commands were unpiped from the worktree root, in Debug. Test processes had `KOR_OPPORTUNITIES_OPPORTUNITIESDB`, `KOR_DOCTRINE_TEST_DB` and (for the final full runs) `KOR_HUB_VERIFY_DB` cleared locally, without printing their contents. The skips are the existing database/SQL-gated tests.

```powershell
$env:KOR_OPPORTUNITIES_OPPORTUNITIESDB = $null
$env:KOR_DOCTRINE_TEST_DB = $null
$env:KOR_HUB_VERIFY_DB = $null
dotnet test Kor.Opportunities.Data.Tests -c Debug --logger 'trx;LogFileName=dcc-round4-data-final.trx' --results-directory "$env:TEMP/kor-dcc-round4" --nologo
dotnet test Kor.Operations.App/Kor.Transmittals.App.Tests/Kor.Operations.App.Tests.csproj -c Debug --filter 'FullyQualifiedName~Dcc|FullyQualifiedName~OpportunityHub|FullyQualifiedName~OpportunityDetailRegression|FullyQualifiedName~Bazaar|FullyQualifiedName~LiveOppDetailEnrichment|FullyQualifiedName~BdScreensRender' --logger 'trx;LogFileName=dcc-round4-app.trx' --results-directory "$env:TEMP/kor-dcc-round4" --nologo
dotnet build Kor.Operations.App/Kor.Operations.App.csproj -c Debug --nologo
dotnet build Kor.Opportunities.Worker/Kor.Opportunities.Worker.csproj -c Debug --nologo
```

| Final run | Passed | Failed | Skipped | Total | Exit |
| --- | ---: | ---: | ---: | ---: | ---: |
| Data, unfiltered | 517 | 0 | 10 | 527 | 0 |
| App, exact requested filter | 105 | 0 | 2 | 107 | 0 |
| App build | — | 0 errors | 0 warnings | — | 0 |
| Worker build | — | 0 errors | 0 warnings | — | 0 |

Earlier measured iterations (not hidden or represented as final passes):

| Command/run | Result |
| --- | --- |
| `dotnet test Kor.Operations.App/Kor.Transmittals.App.Tests/Kor.Operations.App.Tests.csproj -c Debug --filter FullyQualifiedName~BdScreensRenderTests.Dcc_hit_list --nologo` before changes | 1 passed, 0 failed, 0 skipped. Old render opened. |
| `dotnet test Kor.Opportunities.Data.Tests -c Debug --filter FullyQualifiedName~Dcc --nologo` | 83 passed, 2 failed, 0 skipped / 85. New test assumptions about AR26SLME and the QRT closing were corrected from saved files. |
| Scoped App iteration command below | Four invocations: two compile-only failures (missing qualification/using, fixed); then 16 passed / 2 failed / 18 due to the never-shown harness's `IsVisible` assertion; then 18 passed / 0 failed / 18 after correcting that assertion. No skipped cases. |
| Full Data command above, with `LogFileName=dcc-round4-data.trx` | 515 passed, 1 failed, 10 skipped / 526; exposed the unparsed PCT closing. |
| `dotnet test Kor.Opportunities.Data.Tests -c Debug --filter FullyQualifiedName~EverySavedClosingDate --nologo` before the PCT fix | 0 passed, 1 failed / 1; listed all 19 PCT failures. The gate passes in the final unfiltered Data run. |

Scoped App iteration command, unpiped (the pipe is inside the quoted test filter):

```powershell
dotnet test Kor.Operations.App/Kor.Transmittals.App.Tests/Kor.Operations.App.Tests.csproj -c Debug --filter 'FullyQualifiedName~DccOpportunityList|FullyQualifiedName~BdScreensRenderTests.Dcc_ordinary' --nologo
```

`git diff --check` passed. Final scope was checked with `git status --short`: the list/filter, related backend review fixes, tests, provenance documentation and this response, plus the two supplied untracked inputs. The existing HTML and PDF fixtures are unmodified. No full-solution build or unfiltered App test was run.

## Review minors (input)

244b69b148:     - MINOR: Kor.Opportunities.Data.Tests/Fixtures/Dcc/APN26_27 Base Program Winnipeg.html:1 - the whole notice body is duplicated in the description text (about 126 lines). This looks like a capture artifact. It is fine as a fixture, but the manifest should say it is verbatim so nobody 'fixes' it.
244b69b148:     - MINOR: Kor.Opportunities.Data.Tests/Fixtures/Dcc/manifest.json - this commit does not include the manifest it cites for provenance. It is present in the working tree and was not read, so I did not check that it lists these 24 files.
244b69b148:     - MINOR: Kor.Opportunities.Data.Tests/Fixtures/Dcc/APN26_27 Base Program Shilo.html:5 - Closing Date says 'PM ABT' for a Manitoba site, where the other Manitoba fixtures say CDT. This is probably the source's own quirk. If it is, keep it as a timezone-parsing edge case and say so in the manifest.
69145ba302:     - MINOR: Kor.Opportunities.Data.Tests/Fixtures/Dcc/APN_OR26SLPA.html - the contact block's email is Sarah.lemay@dcc-cdc.gc.ca while the contact name is Stephen Recoskie. This is verbatim from the source, but a parser that reads contacts from the description text will get a mismatched pair, and a test should not assume the two agree.
69145ba302:     - MINOR: Kor.Opportunities.Data.Tests/Fixtures/Dcc/ - the fixtures are inconsistent. Some have no Project Type field (APN_NP26TSS_88283, AR26SLME_88213), and some have no Job Location. APN_RPOP033__84735 has Location 2 to 4. The filenames are also uneven, for example the double underscore in APN__NPYKCM01 and APN_RPOP033__84735. If these are verbatim captures, that is correct and the parser tests should expect it.
69145ba302:     - MINOR: This commit only adds fixtures. Its tests, and whether manifest.json lists all 24 files, are not in this diff. I checked only three names, not the full list.
deb50285fd:     - MINOR: Kor.Opportunities.Data.Tests/Fixtures/Dcc/KN27SL01.html:1 - this fixture has no 'Project Type' field, unlike the other 46. It looks like a deliberate edge case, but the commit message does not say so. If the parser tests rely on it, name that in the manifest.
deb50285fd:     - MINOR: Kor.Opportunities.Data.Tests/Fixtures/Dcc/ (many files, e.g. CH250003_CN84604.html) - closing dates are 2028-2029 while the text says 'preferably by July 17, 2025'. This is real source data, not a defect. A parser that treats the Closing Date field as a deadline will see far-future dates for source lists.
deb50285fd:     - MINOR: Kor.Opportunities.Data.Tests/Fixtures/Dcc/CH250006_CN84607.html:20 - a stray '.' on its own line, copied from the source. Only matters if a test asserts exact text.
b5d72abda3:     - MINOR: Kor.Opportunities.Data.Tests/Fixtures/Dcc/PROG2627VR.html:12 - the Valcartier notice body is headed 'MONTREAL GARRISON (QC)'. This is probably how DCC posted it, not a capture error, but a parser test must not infer the site from that heading.
b5d72abda3:     - MINOR: Kor.Opportunities.Data.Tests/Fixtures/Dcc/PROG2627BA.html and PROG2627SN.html - the Project Type is 'NPP' although the title says ADVANCE PROCUREMENT NOTICE. This inconsistency is in the DCC source, so the parser tests should not treat Project Type as the sole APN signal.
1437b4fc41:     - MINOR: Kor.Opportunities.Data.Tests/Fixtures/Dcc/README.md:3 - The README talks about 'Round 1' and 'Round 3' and cites a 'Round 3 response' that is not in this repo. It also describes tests and a manifest that this commit does not contain. A reader of the commit alone cannot check these claims.
1437b4fc41:     - MINOR: Kor.Opportunities.Data.Tests/Fixtures/Dcc/TT200006_85462.html:9 - The saved description says project 'TT200002_85462', but the file is named TT200006. This looks like a quirk in the source posting. If so, it is a useful parser edge case that is not noted in the README.
1437b4fc41:     - MINOR: Kor.Opportunities.Data.Tests/Fixtures/Dcc/Recently_Awarded_Contracts-20261205.pdf - The PDF is committed as the original download. The README says the original PDF is kept, but this commit's manifest hunk does not show a hash for it, so the 'original' claim is not provable from this commit.
76b770295a:     - MINOR: Kor.Opportunities.Data.Tests/Fixtures/Dcc/manifest.json (listing entries) - the listing pages have downloadSha256 null and reconstructed URLs. The manifest says so itself, but those hashes cannot prove the listings are unmodified.
76b770295a:     - MINOR: Kor.Opportunities.Data.Tests/Fixtures/Dcc/manifest.json - Recently_Awarded_Contracts-20261205.pdf is in the fixtures folder but I saw no manifest entry for it, so its provenance is not recorded. I did not read the whole 161-file listing or the manifest tail.
76b770295a:     - MINOR: Kor.Opportunities.Data.Tests/Fixtures/Dcc/manifest.json - several manifest numbers have spaces, parentheses, '&' or a trailing '.', so a test that maps number to fixture name must use the 'fixture' field. The loader was not in this diff, so I could not check this.
414c65d20a:     - MINOR: Kor.Opportunities.Data/Ingestion/Scraping/MerxDccLiveDetailExtractor.Decisions.cs ParseHtml - the fallback ParseDetail(PostingText.ToPlain(doc.Body.InnerHtml)) now reads the whole page HTML instead of document.body.innerText. ToPlain (PostingText.cs:55) strips tags but keeps the text inside <script>/<style>. On a live page with no #descriptionText (an error or login page), or for contact fallbacks, script text can be matched by DescriptionRx or the phone/email regexes. Nothing tests this against a full live page; the fixtures are trimmed fragments.
414c65d20a:     - MINOR: Kor.Opportunities.Data/Ingestion/IngestionService.cs:413 - ProjectProvince = existing.ProjectProvince ?? candidate.ProjectProvince now fills province for every provider, not only DCC, without the Trim/Truncate(50) the new-row path uses. A long value is cut silently by the @prov NVarChar(50) parameter. The doc comment does not mention that province is filled now.
414c65d20a:     - MINOR: Kor.Opportunities.Worker/Program.cs:812 - the singleton DccAwardsScraper keeps a single HttpClient from IHttpClientFactory for the life of the process, so the handler is never rotated. The DCC_Awards source is seeded with IsEnabled=0 and QuartzManaged=0, and the diff does not show which scheduler path will run SourceType 24 once it is enabled.
414c65d20a:     - MINOR: Kor.Opportunities.Worker/Services/DataRetirementJob.cs:39 - the expiry test changed from < to <= SYSDATETIMEOFFSET() for every opportunity, not only APNs. The commit message does not mention it (it is harmless at second precision).
414c65d20a:     - MINOR: Kor.Operations.App/Opportunities/DccHitList.cs:16 - rows whose ConsultantRoute is null (unclassified) are included in the hit list and sort under the ordinal string 'Unclassified', between JoinDesignBuildTeam and ViaContractor. That ordering is accidental and nothing states it. The route sort as a whole is alphabetical, not a stated priority.
414c65d20a:     - MINOR: Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/OpportunityDetailRegressionTests.DccRound3.cs:103 - the listing-refresh test reaches the private RefreshExistingAsync by reflection with a string name, so renaming the method breaks the test at run time rather than at compile time. It also builds IngestionService with null! dependencies, which will mask a future dependency on them.
414c65d20a:     - MINOR: Kor.Operations.App/Opportunities/OpportunitiesView.xaml:266-276 - several column definitions end with a dangling '/>' on its own line, and the edits add double spaces after Header= attributes across the grid. Formatting noise only.
414c65d20a:     - MINOR: docs/codex/CODEX-DCC-DECISION-FIELDS-RESPONSE.md - Round 1 says the nightly TargetsSql is unchanged and the backfill uses HttpClient, which Round 3 later reverses. The file is a running log, but those earlier statements are now stale.
