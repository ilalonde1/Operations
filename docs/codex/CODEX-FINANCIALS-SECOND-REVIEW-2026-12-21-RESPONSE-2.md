# Financials second review · Part 2 · 21 December 2026

**Hold V42 for the Collections write path.** A partner can clear paid invoices with Select None, then Resolve. The repository deletes the case's invoice history in the same transaction that resolves it. See D48 and R1 (CollectionsCaseViewModel.cs:48–64,384–392, CollectionsRepository.cs:269–271,337–360). I would also require a matching app and MCP version, a single committed scope for Overview and Summary, and reconciliation of the signed receivables split before relying on the figures.

## 1. Every verdict

Reviewed **41 of 106 findings, 41 of 41 assigned**. Compared `8961314d` with **`a9f54ef8`**. Read relevant code, tests, bindings and records in **111 of 177 changed files** (targeted reads, including shared boundaries), plus unchanged dependencies. The diff totals match the handoff, +13,937 / −3,173. The checked-out revision is different. All source locations below refer to the fixed Git object unless explicitly marked BEFORE. Examples are constructed inputs, never observations of live data.

The comparison is against `CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-RESPONSE.md` lines 26–35, 41–46, 52, 96–104, 155–166, 181–182 and 186. The corresponding `-LEDGER.md` lines 18–27, 34–45, 79 and `-LEDGER-W1.md` lines 11–28 cover **37 of 41**. D06–D09 are missing across the five ledgers. The main ledger skips them in the scope list at line 34. All 37 recorded findings in this part are confirmations, including D101 with a data qualification. There are no assigned NOT A FAULT or DECISION verdicts to contest. The other ledger scopes are at W2:5, W3:3 and W4:3–4. The assertion that all blockers are fixed (main ledger line 88) fails in this area. Of **7 assigned blockers**, only D17 fully closes its original numerical fault. The seven-partner claim in CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21.md:13 also conflicts with App.config:120.

**14 of 41 FIXED, 23 of 41 PARTLY, 4 of 41 NOT FIXED.** Original severities total 7 BLOCKER, 28 MAJOR and 6 MINOR. Severity is the impact of the original finding. Section 2 rates the remaining risks separately. FIXED applies to the reported behavior within its stated scope. I compared each cited test's assertions with BEFORE by inspection. **Zero tests run** under the read-only, no-build brief. “New API” means simply copying the test back would fail to compile or bind. Each counterexample describes the expected result with the old logic exposed to that test. It is weaker evidence than an observed failing assertion. “Inspection” means the ledger gives no behavioral test for that claim.

Short references used throughout are S = FinancialsService.cs, V = FinancialsViewModel.cs, W = FinancialsWindow.xaml, C = FinancialsWindow.xaml.cs, P = ProjectFinancialDetailWindow.xaml.cs, PX = ProjectFinancialDetailWindow.xaml, CV = CollectionsCaseViewModel.cs, I = CollectionsInvoicePicker.cs, R = CollectionsRepository.cs. Test references below use the stem of the named .cs file.

### Overview, Clients, Forecast and the billing bridge

| ID | Severity | Verdict | Fixed code and remaining failure | Test against BEFORE |
|---|---|---|---|---|
| D01 | BLOCKER | PARTLY | The newest request owns base rows and a failed switch can revert. Buttons change first, the trend helper can publish or clear after supersession and counts come from live rows after an await. C:99–115, W:215–236, V:722–746,797–823,860–867,979–1027. | Inspection. BEFORE V:607–610 dropped the replacement while busy. See R3. |
| D02 | MAJOR | FIXED | Overview hides totals until success and names loading, failure and a loaded empty scope. V:502–519,741–743,871–879, W:476,490–502. Other tabs in R4. | FinancialsScopeAuditFixesTests:43–49, new API. Old totals showed zero. Only initial VM state is asserted, with no failure, retry or rendered binding. |
| D03 | BLOCKER | PARTLY | Caller supplies scope and snapshot, Summary requests are versioned. Scope caption, trend and snapshot still change separately. An old trend can be cached for the new snapshot, as can a failed supplement. C:160–172, V:450–452,743–746,797–812,835–844, ExecutiveSummaryViewModel.cs:118–125,164–188, ExecutiveSummaryService.cs:74–79,89–120,136–160. | Inspection. BEFORE omitted the snapshot and reused one cache across scopes. |
| D04 | MAJOR | PARTLY | Completion timestamps, target-mode peer skip and 15-minute scope/mode reuse are present. Failure of history, clients or the separate max-period read still loses the whole load. Rate inputs and request order are outside the cache key. S:99–120,308–311,325–344,361–366,525. | Inspection. BEFORE timed from start, always read peers and had no age limit. |
| D05 | MAJOR | PARTLY | Options initialize the mode, the Now line follows applied mode and valid bound numbers must be finite and positive. The pill still follows draft mode. Invalid text can leave the previous bound number, and a failed load leaves changed shared options. V:455–463,683–690,744–745, W:258,314–327,545,558, C:77–97. | FinancialsScopeAuditFixesTests:33–40, new predicate. Old UI accepted invalid rates. The valid 185 case already worked. No binding or rollback exercise. |
| D06 | MAJOR | NOT FIXED | Raw groups 10 and 010 with 2 and 3 hours can overwrite on normalization. Code 90 with 4 hours is outside the listed totals. Expect 5 and 9 if the label promises all codes. S:396–412,450–451,499,853–868,886–902,1815–1822,2188–2189, LaborCodes.cs:12–19, W:1156–1157, Definitions.PmTools.cs:218–223. | No verdict or gate. Actual code domain needs data. |
| D07 | MAJOR | NOT FIXED | Zero budgets still produce zero burn. Zero work can look healthy, 20 engineering hours with no billing can be Watch. DeliveryConfidenceCalculator.cs:35–44,52,64,76–92,115–118, UtilizationRow.cs:40–45,101, DraftUtilizationRow.cs:53, W:1149–1152. | No verdict or gate. Both zero-budget fixtures still fail. |
| D08 | MAJOR | NOT FIXED | Critical fees sum row currency. CAD 100 and USD 100 at 1.36 give exposure 200 against headline CAD 236. V:937–944,966,1086, UtilizationRow.cs:102, FinancialsHeadlineCalculator.cs:26–31, W:815–821, Definitions.Portfolio.cs:30–34. | No verdict or gate. Same mismatch on both revisions. |
| D09 | MAJOR | NOT FIXED | With 40 posted and 20 pending on 100, both grids show 60% and both worksheets write 40%. Background export still reads mutable views. W:1417,1546, C:314,366,390,401,425. | No verdict or gate. Change a filter during export to exercise the second risk. |
| D10 | MAJOR | PARTLY | Confirmed writes trigger reload, double-click protection belongs to a row object. Refresh replaces it and timeout leaves an optimistic tick pending. HotlistToggle.cs:31–32,59–65,75–96, C:522–533, V:737–740, W:935–948. | Inspection. BEFORE had neither pending guard nor confirmed reload. HotlistToggleTests:26–55,69–95 checks single calls, leaving that gap. |
| D11 | MAJOR | FIXED | AR follows invoice debtor, with blank debtor assigned to owner. Fees, activity and job count stay on one owner. Owner still means latest AR client with PR fallback. S:1159,1248–1264,1313–1335,1388–1465. | FinancialsClientsAuditFixesTests:43–73, new rollup. Old owner B received 1,000 instead of A 900 and B 100. Tests supply the owner. |
| D12 | MAJOR | PARTLY | Failed lookup can now be unknown and 100 in a case beside −60 regular remains 100. Aged collections still renders $0 on failure, signed cases can vanish and separate reads can disagree. S:278–302,1377–1385,1413–1418,2061–2073, V:112–127, W:1672–1679, ExecutiveSummaryService.cs:172–185,370–386. | FinancialsClientsAuditFixesTests:77–111, new rollup. BEFORE failed lookup became known and capped 100 at 40. A genuine empty set already gave zero. UnknownIsNotCleanTests:25–57 covers Summary and the shared provider, missing the aged binding. |
| D13 | MAJOR | FIXED | Signed credit-only and pending-only clients above the rounding floor survive. A net-zero split is a different omission in R6. S:1483–1495. | FinancialsClientsAuditFixesTests:115–123, new rollup. The old positive-only filter dropped −500 and pending-only 250. |
| D14 | MAJOR | PARTLY | Hot-list backlog is named and its runway suppressed. Projection uses history alone. The tab, backlog help and dictionary still imply backlog drives the forecast. All-active with no pace can read 0.0 months. V:185–194,283–290,340–364,768, W:426,2240,2363–2378,2397–2411,2464, Definitions.Core.cs:173. | FinancialsForecastAuditFixesTests:76–80, new helper. BEFORE 1,000 / 100 gave 10 in both scopes. Only hot-list expectation fails. |
| D15 | MAJOR | FIXED | The reference now uses the same median routine. Ten 100s and ten 300s give 200, threshold 80. V:372–411. | FinancialsForecastAuditFixesTests:19–39, new helper. Old threshold 120 flagged the trailing 100s. Genuine low-month control would pass. |
| D16 | MINOR | PARTLY | Year zero is safe and there is a calendar/fallback note. Blank periods still skip the note. A mapped 202613 can enter December but fail the separate end-date parse, excluding December when fallback is November. PrSummaryPeriod.cs:12–13,16–41, S:1520–1539,1562–1582,1593–1661, W:2222. | FinancialsForecastAuditFixesTests:42–73. Old Label threw on 000001, parser/note assertions use new API. No joined-calendar or window-end exercise. |
| D17 | BLOCKER | FIXED | Analytics and Overview both use invoice transactions on the same five revenue prefixes less posted by project and period, keeping positive gaps. With 1,000 issued and zero posted, receipts 0, 800 and 1,000 now leave 1,000 pending. ProjectAnalyticsService.cs:141–167,234, S:690–713,1191–1214. | Inspection. Old open-balance basis gave 1,000, 200 and 0. Main ledger:79 cites live totals only. No assertion proves downstream grades. |

### Collections and AR alerts

| ID | Severity | Verdict | Fixed code and remaining failure | Test against BEFORE |
|---|---|---|---|---|
| D46 | BLOCKER | PARTLY | Read failures propagate, detail 404 stays distinct, null dates survive, failed editor loads block saving. Invalid client ID still returns an empty success, and valid JSON missing keys or members is trusted. R:58–75,103–106,113–132,282–325,370–381, Kor.Operations.Mcp/Program.cs:335–355,375–385, CollectionsClient.cs:107–155, CV:291–325,340–343, McpDtos.cs:42–86. | CollectionsAuditFixesTests:30–57 use a new injection point. Old 500, malformed JSON and failed detail reads returned defaults. True empty and 404 cases already passed. No partial payload or server-loop test. |
| D47 | BLOCKER | PARTLY | Invoice keys precede the IN join, missing IN survives and original is nullable. Paid still means original less balance, including credits and write-offs. R:124–128,149–171, InvoicePickerRow.cs:40–43, CollectionsCaseWindow.xaml:347–363. | CollectionsSqlShapeTests:18–25 and CollectionsAuditFixesTests:117–121 use new SQL exposure and nullable data. Old two-phase 100 doubled to 200, unmatched rows disappeared. No receipt fixture. |
| D48 | BLOCKER | PARTLY | Paid members start locked and checked, Resolve needs no selection. Select None clears even locked members. The empty list can now be committed. I:21–56,64–67, CV:36–54,63–64,384–392, R:269–271,337–360. | CollectionsAuditFixesTests:67–85 use new picker. Old paid links vanished. Both tests save the initial selection and miss R1. |
| D49 | BLOCKER | PARTLY | The query returns one active owner and submission filters locked rows. First duplicate wins even when the next one is locked, and existing membership overrides a conflict. A resolved link can still block a new selection under the supplied unique key. R:181–187, I:28–45,64–67, Kor.Operations.Mcp/Sql/CreateCollectionsCaseInvoiceTable.sql:13–21. | CollectionsAuditFixesTests:89–102 and CollectionsSqlShapeTests:29–33 use new APIs. Old checked lock was sent and SQL fanned out if duplicates existed. New duplicate test checks count only. |
| D50 | MAJOR | FIXED | CAD and USD have separate subtotals. Missing currencies are still pooled as “?” (R8). I:70–82. | CollectionsAuditFixesTests:106–113, new picker. Old mixed selection read $200. |
| D51 | MAJOR | PARTLY | Captured filter and latest successful rows/header agree. Fail Active after All and the checkbox remains Active above retained All rows. Staleness is disclosed for a nonempty list. CollectionsViewModel.cs:39–46,205–243, CollectionsWindow.xaml:65–81. | Inspection. BEFORE dropped the second request. |
| D52 | MAJOR | PARTLY | Typing clears the pick. Clients captures identity, aborts on lookup failure and forces refresh. Standalone New Case bypasses that lookup and saves there refresh only the case list. CollectionsViewModel.cs:100–112, C:234–239,245–277, CollectionsWindow.xaml.cs:25–34,48–57. | Inspection. BEFORE could open A under B's name and leave the split stale even via Clients. |
| D53 | MAJOR | PARTLY | Lien date, validation and confirmation precede published status. After a committed PUT with lost reply the app asserts failure and retains old status. An ordinary Save can write that old status back. CV:143–149,336–340,354–406, R:245–271. | Inspection. Old validation failure alone left the proposed badge. Simulate loss after commit separately. |
| D54 | MAJOR | FIXED | Invalid legal amount blocks submission. Cancel and window close are guarded through save, successful close follows busy reset. CV:63–70,346–349,379–417, CollectionsCaseWindow.xaml.cs:18–19, CollectionsCaseWindow.xaml:148–151,207–215. | Inspection. Old Cancel could close mid-write and invalid text could save the last amount. Guard also affects initial read. |
| D106 | MAJOR | FIXED | Both alert branches exclude any active link without joining balances to links. ArAgingRule.cs:67–74,109–115. The original mixed-link example requires a different deployed constraint from CreateCollectionsCaseInvoiceTable.sql:13–21. | CollectionsSqlShapeTests:37–41 reads source. BEFORE contains the forbidden resolved OR and lacks the two absence tests. This test detects the text change even where the fixture cannot exist. |

### Project detail, shared metrics and configuration

| ID | Severity | Verdict | Fixed code and remaining failure | Test against BEFORE |
|---|---|---|---|---|
| D85 | MAJOR | FIXED | Discipline shares use represented hours, burn still uses production. P:787–805,825–832. | ProjectDetailAuditFixesTests:22–31. Old private VM divided 60/40/20 by 100, summing to 120%. New shares use 120. |
| D86 | MAJOR | PARTLY | Signed ordinary and X hourly work, parent and unlisted time now enter classification. Phase drill, fixed credits and displayed subtotals still fail reconciliation. P:145–167,207–235,276–341,403–412,917–918, S:787–801. | ProjectDetailAuditFixesTests:35–71, new classifier. Old hourly 200 versus 650. Test asserts 13 on phase, never drills it. |
| D87 | MAJOR | PARTLY | Confidence summary and pending-billing driver are present. Target comes from shared options and is compared with raw job currency. The independent burn warning can still have no driver. P:145,807–820,842–889,938–939, PX:798,869–873. | ProjectDetailAuditFixesTests:75–95 use exposed VM/rate. Old Critical fixture lacked a driver, 90+20 missed overbilling and 200/h stayed clear at target 250. No USD or failed-recalculation case. |
| D88 | MAJOR | FIXED | Employee ID groups, same-read total and success-only loaded flag with retry. P:610–616,647–678. Namesakes remain visually identical at PX:848–850. | ProjectDetailAuditFixesTests:99–103, new TeamShares. Old stale denominator could fail the sum. Two pre-separated rows cannot test old SQL grouping or failed-load retry. |
| D89 | MAJOR | PARTLY | Guards against concurrent reads, temporary results, coalescing and signed groups improve the drill. Category trim differs, undated days still format year 1 and fee-load failure is log-only. P:245–247,376–446,482–576,1017–1024, PX:92–95. | Inspection. ProjectFinancialDetailWindowRenderTests:39–71,89–91 checks inspections/layout. The original SQL and double-click faults could pass it. |
| D90 | MAJOR | PARTLY | A scalar 1,36 is rejected. A table value `2025:1,36` installs 1 for 2025 and rejects only 36. Missing rates silently default. OrgFx.cs:24–48,63–85, V:525–534, W:476,495–500. | OrgFxAuditFixesTests:16–54. Old scalar 1,36 and 1,360 parsed as 136 and 1,360. New warning/table API checks the rejected fragment and explicitly allows blank. Neither it nor PartnerFinancialsFxConfigWarningTests:24–47 asserts that 1 was excluded. |
| D91 | MINOR | PARTLY | Failed probes return unknown and retry, successes expire by source/catalog. Source lookup exceptions share a literal fallback key and can reuse another database's clean result. DeltekSchemaValidator.cs:107–133,184–189, ExecutiveSummaryDeltekLoader.cs:186–196, ExecutiveSummaryViewModel.cs:62–68. | FinancialsSharedAuditFixesTests:20–46, new probe. Old cache would run once and report clean. UnknownIsNotCleanTests:61–78 does not isolate two unreadable identities. |
| D92 | MINOR | FIXED | Merged series explicitly name High Confidence or Watch, At Risk, Critical. PortfolioHealthCounts.cs:15–28, PortfolioTrendPoint.cs:16–22, Definitions.Portfolio.cs:47. | FinancialsSharedAuditFixesTests:50–61. Old Healthy and Watch tooltip assertions would fail for one of each tier. |
| D93 | MINOR | PARTLY | Fills interior gaps and carries known status. Period 0 still occupies a month slot, trailing gaps to last close remain and a full year with negligible billings is called short history. ImpactHistory.cs:79–107, MorningImpact.cs:156–174. | FinancialsSharedAuditFixesTests:65–84. Old June gap gave 12 rows instead of 13. DsoKnown is new. MorningImpactDsoKnownTests:20–31 does not settle non-months. |
| D94 | MINOR | FIXED | Signed chart scale and partial labels now reach chart and table. V:168–176, W:20–22,2552–2573,2610, RevenueBarHeightConverter.cs:20–27, BoolToActualLabelConverter.cs:19–23. | FinancialsSharedAuditFixesTests:88–101, new scale and negative mode. Old −50 drew zero height and partial read Actual. No hover exercise. |
| D95 | MAJOR | FIXED | All categories are generated. Duplicate display names are removed from reverse lookup and Backlog has distinct keys. FinancialMetricDictionaryWindow.xaml.cs:29–52,73–88, FinancialMetricDefinitions.cs:30–48,193–214. Alias search remains in R13. | FinancialsSharedAuditFixesTests:105–119, new helper. Old fixed choices omitted categories and duplicate names fail uniqueness. The final test has no synthetic ambiguous name to exercise removal. |
| D96 | MAJOR | PARTLY | Scope, current month, cumulative AR and peer definitions improved. Overview still teaches ±50%, Forecast infers backlog adequacy and promises a current-month exclusion, and Executive backlog names the wrong posted field. W:303,309,2307, Definitions.Core.cs:93,173–175,201, Definitions.Executive.cs:115–116,124–137,248–253,271–279, RevenueLoader.cs:284–286,456–472, S:705. | FinancialsSharedAuditFixesTests:123–150 catches old words. The 40%-away peer and 100−20 = 80 checks already passed. OverviewBarAndAnalyticsNameTests:159–161 protects stale copy. |
| D101 | MAJOR | PARTLY | Full master keys and one-row guard protect the base list. Ties are arbitrary, true duplicate masters still multiply joined aggregates and other reads omit WBS3. S:571–589,617–635,1044–1046,1552–1555,1868–1892, P:84–91, ProjectAnalyticsService.cs:182. | FinancialsScopeAuditFixesTests:20–30, new guard. Old 100+100+50 gave 250 instead of 150. No joined forecast fixture. Main ledger:44's production uniqueness remains unverified. |
| D102 | MINOR | FIXED | Nullable counts distinguish zero from unknown and a hot-list read clears stale All active. V:51–53,446–447,886–900, W:222,234. | Inspection. Old empty list showed blank while the previous 12 could persist. |

## 2. Regressions, duplicates and missed paths

The examples in section 1 also serve as inputs here. The findings distinguish newly reachable failures from inherited gaps.

### Collections writes and reads

**R1 · BLOCKER · Newly reachable destructive Resolve, D48/D53.** Open a case with one settled invoice. Select None, then Resolve and confirm (CollectionsCaseWindow.xaml:251–256,271–280). The member starts disabled and checked. None unchecks every row, All restores only enabled rows, Resolve ignores selection, and the picker requires a check even for existing members (CV:36–54,63–64,384–392, I:48–67). PUT maps absent invoices to empty, updates by ID alone, then deletes everything and inserts the submitted list (Kor.Operations.Mcp/Program.cs:387–392, R:243–271,337–360). BEFORE CV:60–61 required selection. The current confirmation mentions a status change but gives no warning about removing links (CV:459–464). Even a note-only save reattributes unchanged links to the latest editor and resets AddedAt (CreateCollectionsCaseInvoiceTable.sql:13–15). Two editors can also overwrite each other. Make Resolve status-only on the server, change only enabled rows in bulk actions, preserve locked members independently of ticks and apply explicit link differences against a checked version. Reject stale or missing cases. Re-read after an ambiguous write before enabling retry (CollectionsClient.cs:68–104, CV:404–410). Verify link IDs, dates and authors survive all three actions, including after payment.

**R2 · BLOCKER · Remaining incomplete success, D46/D49.** A client ID outside the accepted character set yields HTTP success with no AR. A response with header invoiceCount 2 and an empty invoices array is accepted. Header and lines are themselves separate reads (R:103–109,282–325, CV:291–315, McpDtos.cs:42–66). An active-invoices response of `[{}]` can become a blank pair, miss every match and publish known zero (CollectionsClient.cs:147–155, McpDtos.cs:81–86, FinancialsModule.cs:36–46, S:278–302,1094–1103). Return an explicit invalid-ID error, read consistent detail, validate IDs, distinct keys, membership and counts before publishing or enabling writes. A successful empty array from the old error-swallowing server remains indistinguishable from genuine empty. The nullable amount/date contract also changes what older clients can read (McpDtos.cs:68–77 on both revisions, CollectionsTypes.cs:43–52, R:113–132, main ledger:18,31–32). Check both version pairings before rollout.

**R2a · BLOCKER · Selection conflicts, D49.** The supplied schema permits one lifetime link per invoice and one active case per client (CreateCollectionsCaseInvoiceTable.sql:16–21, CreateCollectionsCaseTable.sql:22–24). Resolve an unpaid invoice and open another case. The active-only lookup offers it again, but the unique key rejects it. POST maps duplicates to 409, PUT has no equivalent handling (R:181–187, Kor.Operations.Mcp/Program.cs:359–372,387–392). With a duplicate response ordered free then locked, the new first-row filter hides the lock (I:28–45). Honor the documented lifetime rule in the picker, identify the prior case, reject ambiguous ownership, normalize keys consistently and return the same explicit conflict on either write. Verify deployed DDL before inferring that multiple links actually occur. Disable editing for locked rows as well as pointer hit testing (CollectionsCaseWindow.xaml:66–78,315–331).

**R2b · MAJOR · D51/D52 entry paths.** On a failed filter change, put the checkbox back to the last successful filter or hide stale rows until retry. Clear old search results as soon as input changes. The old choices otherwise persist through the debounce and can survive a failed search (CollectionsViewModel.cs:100–112,158–195,205–243). Share Clients' active-case lookup with standalone New Case and publish one case-changed notification to refresh both financial splits (C:234–239,245–277, CollectionsWindow.xaml.cs:25–34,48–57). Distinguish loading from submitting so an initial slow read remains cancellable (CV:63–70,256–265, CollectionsCaseWindow.xaml.cs:18–19).

### Overview and Clients

**R3 · BLOCKER · New overlap with mutable trend state, D01/D03.** Start a hot-list read, suspend it at schema initialization, switch to All active and let that finish first. If cancellation reaches the old helper it can clear the new chart. If a provider completes despite cancellation it can consume new rows under the old key. The version check is outside the helper, after its mutations. Same-day writes can replace counts (V:797–799,979–1027, SqlFinancialPortfolioSnapshotStore.cs:84–100). Opening Summary just after V:743–746 passes a new snapshot with the previous series. Even an empty supplied array prevents reload. Cache reuse ignores series changes, accepts a null caller snapshot and can retain a failed supplement for five minutes (C:160–172, ExecutiveSummaryService.cs:34,74–79,108–120,136–160). A first failed All active load has no committed scope. The fallback passes the requested scope and live arrays, whereas reopening Summary defaults to Watchlist. A cancellation also passes no rollback explanation (V:445,450–452,820–844,861–867). Capture counts, options and scope before awaits, gate each publication including failure by version, and publish caption, time, rows and trend as one consistent result or show trend pending. Retry incomplete supplements. Drop the second Monday/week grouping in V:999–1010. The store already calls LastPerWeek at SqlFinancialPortfolioSnapshotStore.cs:161–173. Retain just the 12-week limit.

**R4 · MAJOR · Incomplete loading and option isolation, D02/D04/D05/D10.** Break the history query with a valid project list. Both snapshot paths still await it, and Clients and Forecast are reachable with initial numeric defaults (S:325–344,361–366, V:100–126,156–163,568–575, W:1571,1630,1665,2201,2317,2440). Give each supplemental read a success/error state, retain dated last-good values and hide uninitialized cards. Recalculate with changed rates, fail, then open detail or a cached drill. The singleton is mutated before success. Mode can be read at peer selection, per project, cache insertion and display at different times (FinancialsModule.cs:16–30, C:77–97, S:101–120,308–311,383–385,420–443, V:744, P:145, MetricDetailWindow.xaml.cs:181–191). Capture all rates and mode once, include them in cache identity, publish only on success, block WPF conversion errors, bind both pills to applied state. Keep pending hot-list writes by WBS1 across row replacement and reconcile timeout before a second send (HotlistToggle.cs:59–65,93–96, V:737–740).

**R5 · MAJOR · New debtor rows change relationship counts, D11/D13.** A transferred job can give A one visible receivable row, zero projects and no tenure, yet increase the client denominator. If B has two projects and is the only repeat client, adding AR-only A changes repeat share from 100% to 50% with no new engagement (S:1420–1465, V:100–103, W:1630–1633,2063–2064,2141). Separate debtor-only records from relationship statistics or label the denominator. Use an explicit owner policy where latest invoice client and PR differ (S:1159,1252–1264). An AR row without an eligible PR master is absent from this project-driven rollup, even though firm-wide AR includes it (S:1264–1267,1355–1358,1388–1395, ArFinancialsService.cs:134–143). Retain unmatched balances in an identified reconciliation row. A pending-only client newly retained can still contribute zero to billed headline while detail shows 250 (V:105, W:1648,1845,2095,2163, S:2054,2103). Use the same pending-inclusive measure or explicitly label posted-only.

**R6 · MAJOR · Duplicate AR reads and incomplete signed split, D11–D13.** The case subtotal and full invoice balance use separate AR scans and independent FX and aging calculations. A payment between reads can turn 100 in collections and 40 net into fictitious −60 regular. One path compares elapsed time, the other calendar dates (S:1034–1064,1100–1113,1313–1335,1397–1418). A debtor with a matched +100 and unrelated −100, both recent, no fee or billing, drops out entirely. A negative-only case can be hidden by positive visibility tests. Even +0.25 clears the row floor but misses the headline threshold of 0.50 (AnalyticsThresholds.cs:89, S:2065, V:116). A failed lookup still prints a numeric 90+ amount beneath unknown (S:1483–1495,2061–2073, V:112–127, W:1672–1679). Read signed phase rows once, derive both parts with one dated FX and age rule, retain nonzero components, and use one known/amount formatter for every level (S:2036–2038,2068–2073, V:120–126). Share the case result with Summary where dates coincide. It separately obtains case keys and groups invoice phases by age with first-row identity, losing a second debtor on the same key and bucket (ExecutiveSummaryService.cs:134–142,376–386, ArFinancialsService.cs:78–103,366–398).

**R7 · MAJOR · Remaining arithmetic and export gaps, D06–D09/D17.** Accumulate normalized hours and cost before building rows. Report unmapped codes separately and preserve the narrower direct-labor definition (S:853–868,886–902,2188–2189). Represent absent budgets explicitly and exclude them from measurable confidence counts (DeliveryConfidenceCalculator.cs:35–44,76–92, PortfolioHealthCounts.cs:15–28). Reuse the headline FX basis for critical exposure including copied text (V:943,1086, FinancialsHeadlineCalculator.cs:26–31). Freeze visible rows on the dispatcher and share pending-inclusive export values. The same mismatch exists in PM Tools (PmToolsExportService.cs:37,43,68,206,219, WorkloadMeetingWindow.xaml:1049,1063,1307, C:314,366,390,401,425). For a US project, PM Tools converts fees and billings but copies the per-hour figures unchanged (PmProjectRow.cs:257–263,278–280, S:498–499). Use one row currency for both. The D17 change brings a fourth implementation into alignment for invoice-minus-posted SQL (ProjectAnalyticsService.cs:141–167, S:690–713,1191–1214, BacklogService.cs:218–245). Extract one parameterized fragment. A separate −100 invoice period is excluded by the positive-gap filter. Document that policy and test credit periods independently of receipts.

### AR alerts, Forecast, detail and common code

**R8 · MAJOR · New silent zero and repeated SQL, D47/D50/D106.** An aged 30,000 balance with no IN now survives the alert LEFT JOIN. It is printed with blank currency and original face value 0 (ArAgingRule.cs:99,133–135,182–186). CAD 100 and USD 100 for one client can still be summed and labeled in a single invoice's currency. An exception after one alert can leave a partial batch even though the log says zero (ArAgingRule.cs:59–64,175–179,190–204). Preserve nullable face and currency, subtotal per known currency, report a failed batch explicitly. Unknown picker currencies also cannot safely be added as “?” and locked checks can inflate the selection count (I:64–82). Share the eligibility predicate. An original 100 reduced by a 20 credit shows Paid 20 without any receipt (InvoicePickerRow.cs:40–43). Label the difference as reductions or derive receipts. Move the two active-link exclusions to one eligible-invoices CTE (ArAgingRule.cs:67–74,109–115). CollectionsSqlShapeTests:39–41 currently requires exactly two copies. Assert both consumers use the filtered source instead. Share invoice-key and amount logic with R:149–169 while preserving the different client scopes.

**R9 · MAJOR · Forecast and master joins, D14/D16/D101.** With balances +100 and −20, Forecast shows 100 and Overview 80. Summary also uses signed totals (V:283–290, FinancialsHeadlineCalculator.cs:47, ExecutiveSummaryService.cs:548–576). Distinguish gross positive backlog from net or reuse a common measure. Compute scoped backlog once before the history branches. It is repeated at V:253–257,283–287 and set to zero for empty history at V:220–233. Keep no-pace runway nullable and require positive pace (V:187–194,364). Resolve the end month with the same calendar as the rows, count blank periods as unmapped and avoid a second max-period probe that can abort the fallback (S:1562–1582,1593–1661,1664–1684,361–366). Two blank-key masters double a 100 revenue group before the base-list guard can run. Use a common master selection with full WBS2/WBS3, explicit tie diagnostics and a unique join input for forecast, AR, peers and detail (S:571–589,617–635,1044–1046,1552–1555,1868–1892, P:84–91, ProjectAnalyticsService.cs:182).

**R10 · MAJOR · New phase drill and signed display mismatch, D86/D89.** The test's 3 phase hours plus 10 task hours now show 13. Expanding asks for the phase's exact blank WBS3 and returns only 3 (ProjectDetailAuditFixesTests:53–68, PX:506–511, P:297–301,403–412). The unlisted bucket cannot expand (P:336–338,363–365). Carry the contributing keys down both drill levels. Normalize before grouping so null and blank do not overwrite in dictionaries, and trim Category in SQL as in the reader (P:100–114,123–140,405,423,502). A fixed extra −50 displays $0, negative hours disappear, and fixed 1,000 plus hourly −50 can visibly total 1,000 because only the grand total clamps hourly. X header and child fee rules differ (P:159–167,207–235,311–324,340–341,917–918, PX:587,590, S:787–801). Use explicit row kind for signed displays and show any adjustment. Share classification across the repeated hourly queries (S:741–750,1215–1225, ProjectAnalyticsService.cs:176–180) and expose fee-read failure with retry (P:245–247). Detail still builds the Deltek connection factory independently four times (P:40–44,383–387,488–492,593–598). Use the factory registered at FinancialsModule.cs:21,56–62 to keep all drills on the same connection settings.

**R11 · MAJOR · D87 rate unit and driver gap.** USD 150/h at 1.36 is CAD 204/h. Detail compares 150 with CAD 185 and flags it. A ten-point burn lead can trigger the warning while confidence is high and no driver is listed (P:145,807–820,842–889,938–939, PX:869–873, AnalyticsThresholds.cs:24,35, DeliveryConfidenceCalculator.cs:52–92). Use the row snapshot's CAD target and FX. Explain any positive gap shown as a warning, or align it with the confidence thresholds.

**R12 · MAJOR · D90 rate and D91 cache fallback.** A malformed decimal-comma table can silently convert USD 100 to CAD 100 while warning only about “36”. Reject ambiguous adjacent tokens as a unit and display the actual fallback wherever used (OrgFx.cs:45–48,63–85, V:525–534, PartnerFinancialsViewModel.cs:701–711). The checked-in scalar and table values themselves are well formed (App.config:60,64,76). For an unreadable source name, bypass schema caching. Keep one constructor for the failure message now built at DeltekSchemaValidator.cs:184–189 and ExecutiveSummaryDeltekLoader.cs:191–196. The latter and ExecutiveSummaryViewModel.cs:62–68 do handle unknown, superseding W1:23's handoff.

**R13 · MINOR · Remaining calendar and lookup gaps, D93–D96.** Eleven real months plus period 0 can satisfy the row count. A recent period with month 0 also fails DateTime construction (ImpactHistory.cs:79–107, MorningImpact.cs:156–174). Separate opening adjustments from calendar slots, fill through last close and give a distinct reason for no positive invoicing. A negative bar's own tooltip omits the promised exact amount (W:2501,2564). Reuse the signed value tooltip. After definition folding, searching Hist_Fee fails even though direct lookup resolves it. Filtering only the surviving category can also hide the originating entry (FinancialMetricDefinitions.cs:30–48, FinancialMetricDictionaryWindow.xaml.cs:73–88, FinancialMetricDictionaryWindow.xaml:41). Index aliases and source categories against the one definition. Remove independent literal help and its incorrect text assertion at W:303,309 and OverviewBarAndAnalyticsNameTests:159–161.

**R14 · MAJOR · D03/D08/D12/D96 context and metadata.** With fee 100, posted 40 and pending 20, the app's Financials context describes 40% unbilled as posted though posted alone implies 60%. It calls both scopes Active Portfolio, omits the reason when the split is unknown and emits raw project dollars beside converted totals. Its worker still copies several mutable collections independently, then reads live summary properties (V:1050–1086,1110–1119,1179–1184, FinancialsHeadlineCalculator.cs:26–31,47–48). Build context from the same committed snapshot, with scope, date, units and split state. Pass these to drills too. A detail click otherwise tries a hot-list read first regardless of the originating scope (MetricDetailWindow.xaml.cs:181–191).

**R15 · MAJOR · D96 client profitability definitions.** Clients uses project definitions for lifetime multiplier, margin and profit (W:1858–1861,1906–1909,1954–1958). The client denominator comes from PRSummaryMain.LaborCost, while the tooltip specifies time codes 10–60 (S:1233–1243,2078–2096,2188–2189, Definitions.Portfolio.cs:119–121). Its claim that exceeding labor break-even guarantees positive margin fails with subcontract costs. At billed 300, labor 100, overhead 165 and sub cost 50, multiplier is 3 and profit is −15 (Definitions.Portfolio.cs:133–136). Share the arithmetic, specify the actual cost source, and account for the all-AP proxy when explaining break-even.

## 3. The four class checks

task 3: part 1

## 4. Ian's rulings

These are Part 2 checks of configuration, visible definitions, the inputs and the paths sharing those figures. Adjacent owners' entire features and gates are outside these 41 verdicts.

| Ruling | Finding at the pin |
|---|---|
| Access #157867 | **Matches, 3 of 3**. Kor.Operations.App/App.config:120 lists ilalonde, jdesroches and jmarkulin at korstructural.com. The Home tile uses the user email or fallback and the group lookup, with no wildcard here (HomeWindow.xaml.cs:239–250, SecurityGroupAccess.cs:17–47). The brief's seven-person opening claim does not describe this configuration. This verifies the tile configuration only. |
| D18 #157839 | **MAJOR, formula matches, other paths diverge.** Both use CAD conversion before target division (AnalyticsThresholds.cs:74–79, S:420–443,1796, ProjectAnalyticsService.cs:196–205). A closed job with zero fixed fee, positive hourly revenue and 50 production hours can be an Analytics peer but fails Overview's fixed-fee filter before the hourly read (S:1884–1890,1912–1916, ProjectAnalyticsService.cs:310–322). Share the total-fee peer pool and return the actual chosen keys to the drill. HistoricalAnalyticsViewModel.cs:1119–1175 repeats PeerBudgetEstimator.cs:49–108. ProjectDetailTool.cs:110–114,129–131 mentions peers although Kor.Operations.Mcp/Program.cs:83–85 supplies no estimator and ProjectAnalyticsService.cs:20–28,310–311 bypasses it. Detail rate highlighting needs R11. |
| D18 wording and exports | **MAJOR.** W:303,309,1353,1483 and HistoricalAnalyticsWindow.xaml:1378–1393,1441 still suggest ±50%, peers first or a fixed split. Definitions.Historical.cs:103–117 and Definitions.PmTools.cs:73–76,113–116 repeat peer-first wording even in target mode. HistoricalAnalyticsHelpWindow.xaml:61–86 gets the two modes and ±15/30 bands right, but line 92 implies the displayed peers always set the estimate. Use one applied-mode description, actual rates, role share and CAD unit. Exported utilization figures use the row data, with the billing mismatch in D09 (C:364–391,401–426). |
| D22 #157839 | **Matches on the checked scoring and tool paths.** Drafting managers select drafting budget, hours and absolute estimation error (DmPerformanceService.cs:10, PmPerformanceService.cs:35–38,64,78, PmPerformanceSummaryRow.cs:60–61, DmPerformanceTool.cs:84–90). No separate DM ranking formula was identified on the Part 2 screens. |
| D73 #157839 | **MAJOR, one rate used but incompletely stated.** Both amounts use the selected year's rate. January through the last billed month is paired only when the selected year is current/future and last index is 0–10. A year with no billed month falls through to full-year comparison (PartnerFinancialsViewModel.cs:502–507,515,690–711). The comparison caption is present. The numeric rate tooltip is on the provisional-only container, so a final rate loses that disclosure (PartnerFinancialsView.xaml:89–95,355–356, PartnerFinancialsViewModel.cs:385–387, Definitions.BillingManager.cs:46–47). Always show both dates and FX. The existing no-billing label (PartnerFinancialsViewModel.cs:494–497) should also govern the YoY comparison. A partner total can differ from Billed P&L even in the same months because one path buckets by project Org, the other by ledger Org (BilledFinancialsService.cs:190–207,261–265). |
| D76 #157838 | **MAJOR text mismatch.** Other Income credits raise net on the line, drill, export source and MCP. A credit of 10 adds 10 (BilledFinancialsService.cs:397–411,503–514, BilledFinancialsPresenter.cs:233–239, Definitions.BilledPnL.cs:49–56, BilledPnLTool.cs:107–109,137–141). The relationship metadata still defines net as revenue less expenses twice, omitting Other Income (FinancialMetricDefinitions.cs:282–286). Derive the relationship and tool formula from the same definition. |
| Org-NULL payroll #157864 | **MAJOR scope disclosure.** All-orgs excludes every null Org, including PP, on totals and drill. It accepts every non-null Org. The rule is broader than a PP exception (BilledFinancialsService.cs:261–265,318,367,541–542,789–796). Dictionary text instead names TransDate and project Org. The actual predicate uses ledger Period and ledger Org. MCP describes combined firm-wide data without the exclusion (Definitions.BilledPnL.cs:20–24,36–41, BilledPnLTool.cs:44,137–141). State the actual scope and quantify non-PP nulls before treating the broader rule as equivalent. |
| Shared presenters #157864 | **Matches for the common rendering, charts and export operations.** Both presenters call the same grid, chart and workbook helpers. Positive and negative net bars use 0.55. Separate adapters still assemble their own data and filters (BilledFinancialsPresenter.cs:48,233–258, GlProfitLossPresenter.cs:52,314–335, PnlPresenterParts.cs:378,474–475). |
| Grades and earlier IDs #157824 | **MAJOR boundary mismatch.** Both own hours and team weights use recent hours. The value being explained still uses whole-project billed/hour and all-project band medians. A job begun long before the window can carry old performance into a recent grade (EmployeeAnalyticsService.cs:48,65–73,88, EmployeePerformanceService.cs:35,86–110,131–135, ContributionModel.cs:46–53). Identify that distinction or restrict the outcome window too. The app reads explicit ID links, with no default rows in migration 015 (EmployeeIdentityLinkStore.cs:32–40, 015_EmployeeIdentityLinks.sql:30–48). MCP calls the empty-map overload and still describes efficiency as since 2020 (EmployeePerformanceTool.cs:46,58,121, EmployeeAnalyticsService.cs:25–26,100). Supply the approved map consistently and state the two windows. Code cannot establish Ian's approval of the live rows. |

## 5. What a partner sees

| Screen | Severity | What can mislead and what should appear |
|---|---|---|
| Home and Overview | BLOCKER | Three configured identities have the tile. During a switch the highlighted scope can precede the data and the refresh timestamp can lag the rows. Summary can inherit a previous trend. Show the last committed scope and time until the replacement is ready (App.config:120, W:215–236, C:99–115,160–172, V:743–754,797–818). |
| Budget assumptions and project grid | MAJOR | Now can disagree with Similar past jobs or Fee ÷ target rate. The configured 185 is editable, never recomputed here as a portfolio median. Equal role rates yield 50/50 despite fixed 58/42 wording. Show draft and applied values separately (W:258,303–327,545–561, V:455–463,683–690, S:383–385, AnalyticsThresholds.cs:74–79). |
| Portfolio and utilization | MAJOR | A missing budget can look healthy. A plain $ mixes source fees in critical exposure beside CAD-equivalent totals. Worksheet percentages can fall from 60% to 40% with no explanation. Mark the unit, show missing budget and export the percentage on screen (W:572–608,815–821,1149–1157,1417,1546, V:937–944, C:387–390,422–425). The hot-list header promises about five seconds even when the change is pending (W:935–948, HotlistToggle.cs:93–96). |
| Clients | MAJOR | Unknown legal AR can sit over $0 aged legal AR while detail shows unknown. A positive-only rule also hides credits. The lifetime billed card can disagree with the selected client. The two grid 90+ columns include legal cases, while the active card excludes them (W:1663–1668,2004–2007,2118–2124,2191–2192). A debtor-only project is listed under zero projects and the wording asserts current ownership inferred from invoice order. Label AR-only history, use the same posting basis and name the age anchor and read time (W:1590,1644–1648,1672–1679,2063–2066,2093–2097,2118–2124,2141, S:1252–1264,1446–1465,2065–2073). |
| Revenue Forecast | MAJOR | The tab and methodology imply backlog is a forecast input. One tooltip excludes new wins and another assumes them. Trailing 12 promises the current month is excluded, although a high current month survives. With September as the latest posting in December, Next 3 starts in October. Show the exact historical and forecast spans, CAD basis and gross/net distinction (W:426,2240,2267,2307,2371,2426–2434,2464, V:268–290,340–364,384–400, S:1593–1646). Fee billing alone does not establish cash timing. |
| Forecast chart | MINOR | A genuinely weak or negative month at the end of the series can be called still being posted. This is a four-month heuristic that stops at the first normal month. Mark it estimated and show the signed hover value (V:384–400, W:2245,2501,2564,2610–2611). |
| Project detail | MAJOR | A phase can lose ten hours on expansion. The green/red rate comparison lacks a consistent currency, credit rows can read zero and a second independent burn warning can coexist with no listed risk. State the hour set and currency, show signed values and reconcile the drill (P:297–301,403–412,807–820,917–939, PX:506–511,587–590,869–873). |
| Team and timesheet detail | MINOR | Namesakes have no visible discriminator. No date can expand to day 01 with a January 0001 tooltip. Carry a nullable date through display and add a stable employee identifier (PX:92–95,848–850, P:547–555,647–678,1017–1024). |
| Collections case | BLOCKER | A disabled paid line says it stays on the case, yet Select None can erase it on Resolve. Absence from positive open AR alone does not prove payment or closure. The failure message can claim the old status after a successful server commit (I:21,48–67, CV:48–64,384–406, R:169–171,269–271). Show confirmed membership and an unconfirmed-write state. |
| Collections list and aging alert | MAJOR | Active only can sit above an All list. A failed name lookup can leave “loading…” permanently. Paid can include credits, Legal $ has no currency, and Days measures invoice age while Clients uses due date first. Blank original in the picker can be zero in the alert. Label date basis and currency, and say why an amount is unavailable (CollectionsWindow.xaml:65–81,168–184, CV:98,271–284, CollectionsCaseWindow.xaml:146–151,307,347–371, R:124–128,166–167, S:1324–1331, ArAgingRule.cs:133–135,185). |
| KPI Dictionary and linked help | MAJOR | Technical Query displays Formula, sometimes pseudocode using PRSummaryMain.Billed instead of BilledFee with Revenue fallback. Alias keys may produce no search result. The Billed/Hours header identified as outstanding at CODEX-FINANCIALS-R2-G.md:45 now uses the shared definition. The workbook still uses posted-only Billed/Hours (FinancialMetricDictionaryWindow.xaml:41,122–138, Definitions.Executive.cs:115–116, S:705, W:1156–1157, Definitions.PmTools.cs:218–223, PmToolsExportService.cs:68,219). |

### Not checked

- This was a static review for Ian. No builds, tests, UI runs, live SQL, Deltek, network, share, deployment or external records. I cannot certify app/server versions, rendered output, actual timing, occurrence in live data, the old red/green runs, directory identity or approval history. The other 65 of 106 findings and the class-check review belong to the other parts. The pinned CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21.md still has a placeholder at line 16. The supplied handoff sets the SHA and split.
- **111 of 177** includes targeted reads at shared boundaries. For reproducibility, the one-based entries in `git diff --name-only 8961314d a9f54ef8` were 1–17, 20, 22–42, 49, 52–60, 62, 67–68, 86, 89–96, 103–116, 119–122, 124–127, 131–133, 137, 146, 151–157, 162–177. The other 66 files were outside this part's reads. I did not count unchanged dependencies or repeat reads of BEFORE. For the December 20 scope I followed the paths for these findings, including targeted XAML reads (CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20.md:19–34).
- The following are **unexecuted read-only checks**. They test whether the examples have live counterparts. Historical dollar amounts in the ledgers require the same dated snapshot. A current query cannot reconstruct deleted memberships or determine whether a partner approved an identity link.

**MCP database.** Verify the actual uniqueness rule, duplicate ownership and cases with no surviving history (CreateCollectionsCaseInvoiceTable.sql:13–21, R:282–294,337–360). A zero count identifies a review candidate. Proof of loss requires earlier audit records.

```sql
SELECT i.name, i.is_unique, i.is_disabled, i.filter_definition,
       k.key_ordinal, c.name AS key_column
FROM sys.indexes i
JOIN sys.index_columns k ON k.object_id=i.object_id AND k.index_id=i.index_id
JOIN sys.columns c ON c.object_id=k.object_id AND c.column_id=k.column_id
WHERE i.object_id=OBJECT_ID(N'Mcp.CollectionsCaseInvoice') AND k.key_ordinal>0
ORDER BY i.name,k.key_ordinal;

SELECT x.WBS1,x.InvoiceNumber,COUNT(*) AS links,
       SUM(CASE WHEN c.Status<>N'Resolved' THEN 1 ELSE 0 END) AS active_links
FROM Mcp.CollectionsCaseInvoice x JOIN Mcp.CollectionsCase c ON c.Id=x.CaseId
GROUP BY x.WBS1,x.InvoiceNumber HAVING COUNT(*)>1;

SELECT c.Id,c.Status,c.LastUpdatedAt
FROM Mcp.CollectionsCase c
WHERE NOT EXISTS (SELECT 1 FROM Mcp.CollectionsCaseInvoice x WHERE x.CaseId=c.Id);
```

**MCP database with its Deltek link.** Count still-open resolved links that can be offered again, missing IN amounts, debtor collisions and net-zero case splits (R:149–187, ArAgingRule.cs:36–52, S:1388–1418,1483–1495). The second result is per client and job in source units, before cross-job netting.

```sql
WITH a AS (
  SELECT WBS1,Invoice,SUM(InvBalanceSourceCurrency) AS balance,
         COUNT(DISTINCT ClientID) AS debtors,COUNT(*) AS phases
  FROM [DELTEK_VP].[C0000052267P_1_KOR00000000].dbo.AR
  GROUP BY WBS1,Invoice
), f AS (
  SELECT WBS1,Invoice,ABS(SUM(Amount)) AS face,COUNT(DISTINCT TransactionCurrencyCode) AS currencies
  FROM [DELTEK_VP].[C0000052267P_1_KOR00000000].dbo.LedgerAR
  WHERE TransType='IN' GROUP BY WBS1,Invoice
)
SELECT a.*,f.face,f.currencies,c.Status
FROM a LEFT JOIN f ON f.WBS1=a.WBS1 AND f.Invoice=a.Invoice
LEFT JOIN Mcp.CollectionsCaseInvoice x ON x.WBS1=a.WBS1 AND x.InvoiceNumber=a.Invoice
LEFT JOIN Mcp.CollectionsCase c ON c.Id=x.CaseId
WHERE a.balance>0 AND (c.Status=N'Resolved' OR f.face IS NULL OR f.currencies<>1
                       OR a.debtors>1 OR a.phases>1);

WITH active_keys AS (
  SELECT DISTINCT x.WBS1,x.InvoiceNumber
  FROM Mcp.CollectionsCaseInvoice x JOIN Mcp.CollectionsCase c ON c.Id=x.CaseId
  WHERE c.Status<>N'Resolved'
), split AS (
  SELECT a.ClientID,a.WBS1,SUM(a.InvBalanceSourceCurrency) AS net,
         SUM(CASE WHEN k.WBS1 IS NULL THEN 0 ELSE a.InvBalanceSourceCurrency END) AS on_case
  FROM [DELTEK_VP].[C0000052267P_1_KOR00000000].dbo.AR a
  LEFT JOIN active_keys k ON k.WBS1=a.WBS1 AND k.InvoiceNumber=a.Invoice
  WHERE ABS(a.InvBalanceSourceCurrency)>0.004 GROUP BY a.ClientID,a.WBS1
)
SELECT * FROM split WHERE on_case<0 OR (ABS(net)<=0.004 AND ABS(on_case)>0.004);
```

**Deltek catalog.** Test D06/D101 master and labor assumptions and the D11 multi-client population (S:571–589,853–868,886–902,1252–1264,1313–1318). Distinct raw code forms matter only where the column actually preserves them.

```sql
WITH keys_by_source AS (
  SELECT 'PR' AS src,WBS1,WBS2,WBS3 FROM dbo.PR
  UNION ALL SELECT 'Custom',WBS1,WBS2,WBS3 FROM dbo.ProjectCustomTabFields
)
SELECT src,WBS1,COUNT(*) AS blank_phase_rows,
       SUM(CASE WHEN NULLIF(LTRIM(RTRIM(WBS3)),'') IS NULL THEN 1 ELSE 0 END) AS masters
FROM keys_by_source WHERE NULLIF(LTRIM(RTRIM(WBS2)),'') IS NULL
GROUP BY src,WBS1 HAVING COUNT(*)>1 OR MAX(NULLIF(LTRIM(RTRIM(WBS3)),'')) IS NOT NULL;

WITH t AS (
  SELECT WBS1,LTRIM(RTRIM(CONVERT(varchar(64),LaborCode))) AS raw_code,
         COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0) AS hours,
         COALESCE(RegAmt,0)+COALESCE(OvtAmt,0)+COALESCE(SpecialOvtAmt,0) AS cost
  FROM dbo.tkDetail WHERE COALESCE(LineItemApprovalStatus,'')<>'R'
)
SELECT WBS1,TRY_CONVERT(int,raw_code) AS code,COUNT(DISTINCT raw_code) AS forms,
       SUM(hours) AS hours,SUM(cost) AS cost
FROM t GROUP BY WBS1,TRY_CONVERT(int,raw_code)
HAVING COUNT(DISTINCT raw_code)>1 OR TRY_CONVERT(int,raw_code) IS NULL
    OR TRY_CONVERT(int,raw_code) NOT IN (10,20,30,40,50,60,70,80);

SELECT WBS1,COUNT(DISTINCT ClientID) AS debtors,SUM(InvBalanceSourceCurrency) AS balance
FROM dbo.AR WHERE ABS(InvBalanceSourceCurrency)>0.004
GROUP BY WBS1 HAVING COUNT(DISTINCT ClientID)>1;

SELECT a.WBS1,a.ClientID,SUM(a.InvBalanceSourceCurrency) AS unmatched_balance
FROM dbo.AR a
WHERE ABS(a.InvBalanceSourceCurrency)>0.004 AND NOT EXISTS (
  SELECT 1 FROM dbo.PR p WHERE p.WBS1=a.WBS1
    AND NULLIF(LTRIM(RTRIM(p.WBS2)),'') IS NULL AND NULLIF(LTRIM(RTRIM(p.WBS3)),'') IS NULL
    AND p.WBS1 NOT LIKE '[A-Z]%' AND p.WBS1 NOT LIKE '9[A-Z]%' AND p.WBS1 NOT LIKE '99%'
)
GROUP BY a.WBS1,a.ClientID;
```

**Deltek catalog.** Compare D17 bases by project in job currency, identify adjustment periods for D16/D93 and quantify the organization exclusion (S:690–713,1524,1593–1646, BEFORE ProjectAnalyticsService.cs:140–161, ImpactHistory.cs:35–42, BilledFinancialsService.cs:261–265,307–319,549–566). Sum positive gaps separately before comparing. Check any non-PP rows against the effective P&L account list.

```sql
WITH movements AS (
  SELECT WBS1,Period,-Amount AS issued,0 AS outstanding,0 AS posted,1 AS issued_row
  FROM dbo.LedgerAR WHERE TransType='IN'
    AND LEFT(LTRIM(RTRIM(Account)),4) IN ('4001','4003','4210','4220','4240')
  UNION ALL SELECT WBS1,Period,0,InvBalanceSourceCurrency,0,0
  FROM dbo.AR WHERE InvBalanceSourceCurrency>0
  UNION ALL SELECT WBS1,Period,0,0,CASE WHEN BilledFee<>0 THEN BilledFee ELSE COALESCE(Revenue,0) END,0
  FROM dbo.PRSummaryMain
), gaps AS (
  SELECT WBS1,Period,SUM(issued)-SUM(posted) AS new_gap,SUM(outstanding)-SUM(posted) AS old_gap,
         MAX(issued_row) AS has_invoice,
         MAX(CASE WHEN outstanding>0 THEN 1 ELSE 0 END) AS has_open
  FROM movements GROUP BY WBS1,Period
)
SELECT WBS1,SUM(CASE WHEN has_invoice=1 AND new_gap>0 THEN new_gap ELSE 0 END) AS issued_basis,
       SUM(CASE WHEN has_open=1 AND old_gap>0 THEN old_gap ELSE 0 END) AS open_basis
FROM gaps GROUP BY WBS1;

WITH periods AS (
  SELECT 'PR' AS src,Period FROM dbo.PRSummaryMain GROUP BY Period
  UNION ALL SELECT 'AR',Period FROM dbo.LedgerAR GROUP BY Period
)
SELECT p.src,p.Period,c.StartDate
FROM periods p LEFT JOIN dbo.CFGAcctngCalendarData c ON c.Period=p.Period
WHERE c.StartDate IS NULL OR TRY_CONVERT(int,p.Period) IS NULL
   OR TRY_CONVERT(int,p.Period)%100 NOT BETWEEN 1 AND 12
   OR TRY_CONVERT(int,p.Period)/100 NOT BETWEEN 1990 AND 2100
ORDER BY p.src,p.Period;

WITH unassigned AS (
  SELECT 'AR' AS src,Period,TransType,Account,Amount FROM dbo.LedgerAR WHERE Org IS NULL AND TransType='IN'
  UNION ALL SELECT 'AP',Period,TransType,Account,Amount FROM dbo.LedgerAP WHERE Org IS NULL
  UNION ALL SELECT 'EX',Period,TransType,Account,Amount FROM dbo.LedgerEX WHERE Org IS NULL
  UNION ALL SELECT 'Misc',Period,TransType,Account,Amount FROM dbo.LedgerMisc WHERE Org IS NULL
)
SELECT src,Period,TransType,Account,COUNT(*) AS lines,SUM(Amount) AS ledger_amount
FROM unassigned GROUP BY src,Period,TransType,Account;
```

**KorTransmittals.** Compare the recorded approvals with Ian's actual list (015_EmployeeIdentityLinks.sql:30–38, EmployeeIdentityLinkStore.cs:32–40). Names alone cannot establish a match.

```sql
SELECT OldEmployeeId,CurrentEmployeeId,ApprovedBy,ApprovedAtUtc
FROM dbo.EmployeeIdentityLink ORDER BY OldEmployeeId;
```
