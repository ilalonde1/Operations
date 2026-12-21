# Financials round 3 - worker fin-r3j (Overview, Clients, Forecast, detail, Collections, PM Tools export), 21 Dec 2026

Board row 10464. Brief: Framework lanes/2026-12-21/BRIEF-FIN-R3-J-OVERVIEW.md. Started 14:44 (`date`). "Read at" is the code at 2e865a55.

| Item | Verdict | Read at | Fix | Test (failed before) | Searched | Min |
|---|---|---|---|---|---|---|
| 1 R7a/D09 | FIXED | PmToolsExportService.cs:37, :43, :206 | the four workbooks write `PercentBilledWithUnposted` | PmToolsExportTests.PercentBilledAndBilledPerHour... yes, "60%" expected, "40%" read, 4 of 4 workbooks. The golden dumps eng/draft held 0% (posted share never set in the fixture); changed on purpose to 97/88/25% | the `...WithUnposted` members already on the three row types | 6 |
| 1 R7b | FIXED | PmToolsExportService.cs:68, :219 | `BilledPerHoursWithUnposted` | same test (the % assert stopped it first, so this half was not seen red on its own) | same | - |
| 1 R7c | FIXED | PmProjectRow.cs:278-280 | the three per-hour figures times `fx`, like Fee | AUsaJobsPerHourFigures_AreInCad_LikeItsFee: yes, 204 expected, 150 read | OrgFx.IsUsaOrg, already in the method | 2 |
| 1 Extra: PmProjectRow budget tooltip | FIXED | PmProjectRow.cs:120 | names the method from `BudgetSource` (target rate / fewer than 3 similar jobs / similar jobs) | TheBudgetTooltip_NamesTheMethodThatBuiltTheBudget: yes, 2 of 3 cases | BudgetSources (FinancialsService.cs:24) | 2 |
| 2 D09 | FIXED | FinancialsWindow.xaml.cs:390, :425 | both worksheets write `PercentBilledWithUnposted` | read in code (written inside the click handler) | the grid's own binding | 1 |
| 2 R4f | FIXED | :77 | the three rate boxes are named and `Validation.GetHasError` refuses the recalculation | read in code (needs the window) | CollectionsCaseWindow's check | 2 |
| 2 R4c | FIXED | :87-90 | the view model keeps the rates and method the rows were built with and puts them back in the shared options when the newest load fails or is cancelled; the message says so | R4c_AFailedRecalculate...: yes, 185 expected, 250 read (a DSN that does not exist) | `_appliedTargetRateBudget` extended | 6 |
| 2 R2b-d | FIXED | :234-239 | `CollectionsWindow.CaseSaved`; the Financials window reloads when that window closes after a save | read in code | OpenClientCollectionsBtn_Click does the same reload | 2 |
| 2 L3 item 39 | FIXED | :87-94 | after a good Recalculate, if an Analytics window is open, a message says to close and reopen it | read in code | - | 2 |
| 3 S5 forecast | FIXED | FinancialsViewModel.cs:340 | the two tiles name their months ("projected, Oct 2026 to Dec 2026"); tooltips and Core.cs say "after the latest month in the billing history" | Forecast_TilesNameTheMonthsTheyCover: yes (no such text) | - | 4 |
| 3 R5d | FIXED | :105 | sums `LifetimeBilledWithUnposted` | Clients_Headline...: yes, 170 / 150 | ClientRollupRow member | 1 |
| 3 D08 | FIXED | :943 | USA rows times the snapshot's rate | D08_RiskExposure...: yes, 236 / 200 | OrgFx | 2 |
| 3 R14a, R14b, R14d | FIXED | :1056, :1058, :1106 (and :1155, the selected row) | the AI is told the percentage counts both, which list it is given, and each job's currency | AiContext_Says...: yes (stopped at "unbilled posted"; the other two asserts were not seen red on their own) | ShownScopeKey, OrgFx | 5 |
| 3 R5a | FIXED | :100 | counts clients with a project; the list header says "and N with open AR but no project of their own" | Clients_Headline...: asserted after R5d's line, so not seen red on its own | RollUpClients: a row with ProjectCount 0 holds only another client's job's AR | 2 |
| 3 R3g | FIXED | :754 | "Last refreshed" is notified with the rows | read in code | - | 1 |
| 3 R3a | FIXED | :451 | before any load, the scope is the one picked; with nothing loaded the summary's scope line is left out instead of "0 projects" | R3a_AfterAFailedFirstLoad...: yes, AllActive / Watchlist (the line itself: read in code) | - | 3 |
| 4 S5 :2371, :426, :2240 | FIXED | FinancialsWindow.xaml, Core.cs:173 | backlog is said not to feed the forecast | text | the code reads no backlog in the projection | 3 |
| 4 S5 :2307 | FIXED | :2307 | Core.cs's own "under 40% of the median" wording | text | Core.cs:175 | 1 |
| 4 R13h, S5 :309 | FIXED | :303, :309 | ±15% then ±30%; the split and the target come from the boxes. OverviewBarAndAnalyticsNameTests pinned both wrong sentences: changed | text | PeerBudgetEstimator.cs:49 | 3 |
| 4 D18 | FIXED | :1353, :1483 | default method named first | text | the :1148 text | 1 |
| 4 R4g | FIXED | :545, :558 | bound to `IsAppliedTargetRateBudget` | looked at (overview.png) | existing property | 1 |
| 4 R4b | FIXED | :1571, :2201 | tiles hidden until a load has finished, `DataStateMessage` shown instead; no "0 clients" | looked at (clients-not-loaded.png, forecast-not-loaded.png) | TotalsVisibility, DataStateMessage | 5 |
| 4 R6f | FIXED | :1679 | new `ClientsOutstanding90PlusInCollectionsDisplay` | R6f_...: yes (no such text) | its three siblings | 1 |
| 4 R13e | FIXED | :2564 | the month and its amount in the tooltip | text | the bar above it | 1 |
| 4 S5 :1590 | FIXED | :1590 | "every client project, active and closed" | text | - | 1 |
| 5 D07a, D07b | FIXED in my files, NEEDS WorkloadMeetingWindow.xaml (lead) | DeliveryConfidenceCalculator.cs:37-38 | `DeliveryConfidenceLevel.NoBudget`: "No budget", no colour, outside the counts and their total, "N with no budget (not rated)" beside them on the Overview, PM Capacity, the morning brief's PM lines and the AI context | D07_... (6 cases): yes, all | `LevelOf`, `RiskOf`, `PortfolioHealthCounts`, each extended | 25 |
| 6 R10a | FIXED | ProjectFinancialDetailWindow.xaml.cs:403, :502 | the row carries every WBS3 its hours came from; both reads use them | R10a_...: yes (row held one WBS3); the two Deltek reads: read in code, not run | - | 6 |
| 6 R11b | FIXED | :807 | needs the badge's own 15-point gap | R11b_...(60, 50): yes | DeliveryGapThreshold | 1 |
| 6 R11a | FIXED | :145-146 | the target is divided by the rate for a USA job | R11a_...: yes (no conversion existed) | OrgFx, the option FinancialsService uses | 3 |
| 6 R10e, R10f | FIXED | :917, :918 | tested for not zero | R10ef_...: yes, "$0" read; the hours half was asserted after it | - | 1 |
| 6 R10g | FIXED | :341 | a note beside the total when hourly billing nets below zero | R10g_...: yes (nothing said) | - | 3 |
| 7 R8b | FIXED | ArAgingRule.cs:62, :176 | client totals per client and currency | R8b_... not run before the fix | CollectionsRepository has the same InvoiceAmounts, left alone | 25 |
| 7 R8a | FIXED | :133-134 | "original face value not in the ledger", "currency not in the ledger" | R8a_... not run before the fix (the text was built inside the reader loop) | - | 4 |
| 8 S5 | FIXED | CollectionsCaseViewModel.cs:102 | "CL00439 (name not found)" once the lookup is over | S5_...: yes, "(loading…)" read | - | 2 |
| 8 R8f | FIXED | CollectionsCaseWindow.xaml:355 | "Paid / credited" | text | - | 1 |
| 8 R2b-a | FIXED | CollectionsViewModel.cs:233-239 | the tick goes back to the list shown | R2ba_...: yes | - | 2 |
| 9 D18 | FIXED | Definitions.PmTools.cs:73, :113 | both methods, default first | text | Core.cs:93 | 2 |
| 9 R15a | FIXED | FinancialsWindow.xaml:1860, :1908, :1957 | Client_Multiplier, Client_Margin, Client_Profit in Definitions.Core.cs | text | Client_PercentBilled beside them | 4 |
| 9 R15b, R15c | FIXED | Definitions.Portfolio.cs:130, :133, :149 | "before supplier invoices"; every supplier invoice booked to the job | text | - | 2 |
| 9 Extra: inspection hours in Fee/Hours | FIXED | FinancialsWindow.xaml:1155, Definitions.PmTools.cs:208-211 | engineering and drafting hours only | text | FinancialsService.cs:450 | 1 |

## What the lead should know

1. **NEEDS Kor.Operations.App/PMTools/WorkloadMeetingWindow.xaml:** its Delivery Risk cell (:1332, :1350) starts green and changes only for
   Critical, At Risk and Watch, so a no-budget job reads "No budget" in green there. Fix: the default becomes Transparent / Text.Secondary and
   HighConfidence gets its own trigger, as in PmCapacityWindow.xaml. The group label (:773-785) also reads "Healthy" for a group whose jobs
   all have no budget.
2. **D07 reaches further than the badge.** The budget status (`RiskOf`) also says "No budget" now; it said "Over budget" or "Healthy". So
   "Projects Over Budget" (Executive Summary, morning brief) and PM Capacity's over-budget counts drop those jobs, and the portfolio trend's
   stored total leaves them out from the first run on: a possible small step against earlier weeks. How many jobs that is: not counted.
3. **ArAgingRule.** Compared live, read-only, 21 Dec, without the two Mcp tables (the login I may use cannot see them): 10 of 10 rows equal the
   old query's in balance, count and totals; all 10 are CAD, so no mixed-currency client was seen live. Old 21 s; joining LedgerAR a second time 76 s;
   window sums over the four-part name past 120 s; as shipped 6 s (limit 60 s). The collections exclusion was run with two stand-in rows and
   dropped the right invoice. **The whole query has not been run against the real Mcp tables.** CollectionsSqlShapeTests' count of 2 NOT EXISTS is now 1.
4. **Fixed beyond the list, same class, same files:** PM Capacity's fixed "Peer Median" pill (default is the target rate), the At Risk segment
   that showed Watch's definition, and the morning brief's "peer-estimated budget".
5. **Commits:** the third one holds many items because they share FinancialsViewModel.cs and FinancialsWindow.xaml; not one per item.
6. **Looked at:** FinancialsWindowRenderTests (new, Speed=Slow) draws 8 pages on fixture rows to %TEMP%\kor-financials-window-screens. I opened the
   Overview, Clients, Forecast, PM Capacity, no-budget detail and the not-loaded Clients and Forecast pages. Not opened: overview-not-loaded.png.
   Tooltips were not drawn.
7. **Guards:** the bash guard refused one piped `dotnet test` without pipefail (rerun with it); plan review refused `oq.py -i` on a file that did
   not exist yet ("cannot read oq.py -i input path"; written first, then run). The context warning asks for `kor state`; not run, per the common rules.

DONE 21 Dec 2026 15:18: 47 of 47 items with a verdict (45 in the ledgers, 2 extras); 47 fixed, 1 of them (D07) also NEEDS WorkloadMeetingWindow.xaml (lead); commits 69ebb53c..382daf14; App 855 of 855, Mcp 131 of 131
