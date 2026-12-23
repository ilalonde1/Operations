# Financials whole audit - the fix ledger (board row 10464)

Source: `CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-RESPONSE.md` (Codex, static, at develop 8961314d; 106 findings D01-D106).
Ian 20 Dec: "I want any and all true issues that codex found - FIXED!!!!" (#157824). Rulings: grades use the last
24 months for both halves; old -> current employee IDs come from a list Ian approves (names only suggest).

Every finding is read in the code by the Operations lead before it is touched. Verdicts:
- CONFIRMED: the code does what Codex says; fixed, with the test named.
- NOT A FAULT: the code does not do it; the line that shows so.
- NEEDS DATA: the mechanism is real but whether it happens needs a live read; what was read.
Branch `fin-audit-fixes` (worktree Operations-fin-audit), from origin/develop 6afff7e7.
Baseline fast app suite before any change (20 Dec 22:52-23:01): 1,570 pass, 1 fail (IntelReadService, row 10410), 2 skipped.

## Area 1 - Collections (D46-D54, D106)

| ID | Verdict | Read at | Fix | Test |
|---|---|---|---|---|
| D46 | CONFIRMED | CollectionsRepository.cs reads caught every exception and returned an empty list / null; CollectionsClient.GetAsync returned default on any HTTP error or exception; reader.GetDateTime(6) on a null invoice date threw mid-loop and the catch returned the rows read so far | Repository reads throw (endpoint answers 500); null date/amount read as null; client throws CollectionsUnavailableException (404 -> null only for a case detail); list view keeps the last list and says it is stale; case editor blocks saving after a failed load | CollectionsAuditFixesTests D46_* (4) |
| D47 | CONFIRMED | InvoiceAmounts joined LedgerAR to every dbo.AR phase row, then summed: an invoice on two phases counted twice; INNER JOIN dropped open AR with no IN line | InvoiceAmounts joined to ARDeduped (one row per invoice), LEFT JOINed; unknown original shown blank, "Paid" blank | CollectionsSqlShapeTests D47 (text); D47_AnUnknownOriginalAmount |
| D48 | CONFIRMED | Picker built from positive open AR only; save replaced the case's invoices with the ticked ones; Resolve required a ticked invoice | Case members not in open AR are kept as locked "no longer open" rows and saved again; Resolve needs no ticked invoice | D48_* (2) |
| D49 | CONFIRMED | LEFT JOIN cci + cc with the status test in the ON gave one row per link (resolved and active); a ticked disabled row was sent | OUTER APPLY TOP 1 active case; one row per invoice in the picker; ToSave never sends a row locked to another case | D49_* (2), CollectionsSqlShapeTests D49 |
| D50 | CONFIRMED | SelectedTotal summed OutstandingBalance across currencies into one "C0" figure | Summary totals per currency | D50_CadAndUsd_AreTotalledSeparately |
| D51 | CONFIRMED | RefreshAsync returned at IsBusy, dropping the new filter's request while the header used the new filter | Every request runs; only the newest is shown, with the header of the filter it asked for | not unit-tested (window VM over a sealed client); read in code |
| D52 | CONFIRMED | Typing after a pick kept the old pick; FinancialsWindow read SelectedClient.ClientName after the await; a lookup failure opened new-case mode; no refresh after save | Typing drops the pick; ID and name captured together before the await; failure stops with a message; a save reloads Financials | read in code |
| D53 | CONFIRMED | Status was set before confirmation and validation; a failed save left the new status on screen | New status confirmed and validated first (lien date asked before), shown only after the server accepts it | read in code |
| D54 | CONFIRMED | Cancel was always enabled during a save; an invalid typed amount left the last good value bound | Cancel off and window closing refused while saving; a validation error in the legal amount blocks the save | read in code |
| D106 | CONFIRMED | ArAgingRule: (cci.Id IS NULL OR cc.Status = 'Resolved') over LEFT JOINs passed an invoice with a resolved link beside an open one and repeated rows per link | NOT EXISTS against non-Resolved links, in the client rollup and the alert rows; amounts LEFT JOINed | CollectionsSqlShapeTests D106 - seen RED on the old ArAgingRule.cs (1 of 1 failed), green on the fix |

Correction to the lead's own earlier remark: the client ID in the open-AR SQL is checked against ^[A-Za-z0-9_-]+$
before it is put in the text (CollectionsRepository.cs:108-112), so it is not an injection hole.
Deploy note: the repository and alert changes are in Kor.Operations.Mcp; they reach users only with an MCP server
deploy (Ian's word), and the app half with an app release (Ian's word).

## Area 2 - Opening, scope and Overview (D01-D05, D10, D101, D102; X36)

| ID | Verdict | Read at | Fix | Test |
|---|---|---|---|---|
| D01 | CONFIRMED | FinancialsViewModel.RefreshAsync returned at `if (_isLoading)`; the scope click cancelled the running load, so the old rows stayed under the new label | Every request numbered; only the newest commits rows, counts, trend key and summary scope (all taken from the request, not the buttons); a failed/cancelled newest request puts the scope buttons back to the rows on screen and says so | read in code (no fake for the sealed Deltek service) |
| D02 / X36 | CONFIRMED | Totals bound to a new FinancialsHeadlineKpis() from the start: zeros before the first load; an empty hot list looked the same | Totals card shows only after a load finished; a state card says Loading / Not loaded / No projects on the hot list (pick All active) | FinancialsScopeAuditFixesTests D02 |
| D03 | CONFIRMED | ShowExecutiveSummary_Click passed no snapshot; the service then loaded GetSnapshotAsync(forceRefresh, ct) = watchlist; one unkeyed 5-min cache; VM dropped a refresh while busy | Window passes the snapshot on screen and its scope; cache keyed by scope and snapshot, failed builds not cached; the service loads the caller's scope; newest summary request wins | read in code |
| D04 | CONFIRMED | refreshedAt taken at load start; peer query always run and awaited with the base list; cache had no age limit | RefreshedAt read at completion; peers not read in target-rate mode; cache 15 min and keyed by budget method | read in code |
| D05 | CONFIRMED | `_useTargetRateBudget = true` ignored DeltekOdbcOptions; the "Now:" line followed the radio button, not the rows; no check on 0 or negative rates | Method starts from options; "Now:" shows the method the rows were built with; Recalculate refuses a rate that is not a positive number | D05 theory (5 cases) |
| D10 | CONFIRMED | ToggleAsync had no guard against a second click while pending; a confirmed change left membership, count and fees until Refresh | Second click while pending undone with a message; a confirmed change reloads the list | read in code |
| D101 | NEEDS DATA (mechanism CONFIRMED) | PR and ProjectCustomTabFields joins held WBS2 blank but not WBS3; duplicate check only under #if DEBUG | WBS3 blank on all 7 master-row conditions; KeepOneRowPerProject keeps the first row per WBS1 and logs the repeat. Live read 20 Dec before 23:31 (date read at 23:31): 841 of 841 active masters have WBS3 blank, 841 distinct; ProjectCustomTabFields 10,116 of 10,116 one per job, so nothing is duplicated today | D101 test |
| D102 | CONFIRMED | Counts were ints shown only when > 0; a hot-list load left the old all-active count | Nullable counts: "(0)" is a real zero, blank is unknown; a hot-list load clears the all-active count | read in code |

Found while fixing (goes to D96 and the how-to words): the Budget Src column tooltip says a budget can come from "Deltek (entered in Vantagepoint)", but FinancialsService only ever sets "Target Rate", "Peers (n)" or "Formula"; the budgets how-to script repeats the false Deltek line.

## Area 5a - Grade arithmetic (D28, D30, D31, D32, D33, D104)

| ID | Verdict | Read at | Fix | Test |
|---|---|---|---|---|
| D28 | CONFIRMED | ContributionModel.Fit summed lifetime EngHrs + DraftHrs (all jobs since 2020); the legend says both measures cover 24 months | Ian 20 Dec "Both halves 24 months": the fit uses the review period's hours (RecentEngHrs + RecentDraftHrs); detail, method and reasoning text say the last 24 months; GradeTrust.MeasuredOn now says the published figures were measured on the earlier all-history fit and are being re-tested (owed: HistoricalEmployeeSummaryLiveTests on this fit, then the numbers replaced) | GradeAuditFixesTests D28 |
| D30 | CONFIRMED | `LEFT JOIN EMCompany ec ON ec.Employee = t.Employee` straight onto tkDetail: two company rows double every hour; WHERE kept only active IDs, so a leaver's hours vanished from the job's team and the current person's share was overstated | EMCompany read once per ID (grouped: MIN HireDate, MAX active); every ID's hours read; former staff's rows marked IsGradable = false: in the team, not graded | GradeAuditFixesTests D30 |
| D31 | CONFIRMED | No upper date bound (future-dated time counted); `recent = onProjects.Where(... > 0)` dropped a negative correction before the 500-hour test | `t.TransDate < tomorrow` on the whole query; period production summed signed over all projects before role and eligibility | GradeAuditFixesTests D31 |
| D32 | CONFIRMED | Career billable % divided by all hours including leave; the period one leaves leave out | Lifetime leave read (LeaveHrs) and taken out of the career base | GradeAuditFixesTests D32 |
| D33 | CONFIRMED | No contribution estimate -> ValueIndex 1.0, Low/High 1.0 (zero-width range); no recent production labelled "Inspector" | No estimate -> no grade, with the reason; role "No recent production" | GradeAuditFixesTests D33 |
| D104 | CONFIRMED | ScoreWithinRole: one graded person is the median and scores 75; a zero typical scores 100 on that part | Fewer than 2 graded people in the role, or a typical of zero: no grade, with the reason. The old test that asserted "alone in a role scores 75" was changed to the new rule | PerformanceScoringTests (changed), Mcp.Tests 124 of 124 |

D29 (the approved ID list) is area 5b. Until it is applied, the loader folds NO IDs by name (Ian: names only suggest).

## Area 5b - Who is the same person, and the grade screens (D29, D34-D38)

| ID | Verdict | Read at | Fix | Test |
|---|---|---|---|---|
| D29 / X32 | CONFIRMED | EmployeeIdentity.BuildAliasMap folded an inactive ID into the one active ID with the same first and last name; EmployeeAnalyticsService applied it to the hours | Ian 20 Dec "Approved list, names only suggest": the hours use only pairs in KorTransmittals dbo.EmployeeIdentityLink (migration 015, written, NOT applied: Ian's yes); the name match only proposes pairs, shown on the person's details as "Possible earlier ID (not combined)"; with the table missing every ID is graded on its own and the details say why. The MCP grade tool and smoke calibrator use no links | Mcp EmployeeIdentityTests (the suggestion rule, unchanged); window wiring read in code |
| D34 | CONFIRMED | SetEmployeeSummaryDetail awaited the trend read and then published for whatever row it started with | After the await, nothing is published unless the same person is still selected | read in code |
| D35 | CONFIRMED | SaveSnapshotsAsync ran on every pass of the employee view (each filter change) | Saved once per data load, when the grade is built | read in code |
| D36 | CONFIRMED (first half) | A failed quarterly read left the trend line on "loading" | Failed state: "could not be read ... reopen to try again". The second half (a snapshot read failure silently dropping the trend card) is left as it was: the card is shown only when there are 2+ snapshots, and a failure is logged | read in code |
| D37 | CONFIRMED | File name = name + date: two people with the same printable name, or two sheets in a day, overwrote each other | Name + Deltek ID + date and time (HHmm) | GradeReviewSheetTests (changed + new assert) |
| D38 | CONFIRMED | No-grade sheet printed the trust points; "The full list is in the app" (the app lists 25); working lines called status "ACTIVE" closed (only "A" was active) | No trust points without a grade; promise removed; ProjectStatus.IsActive (A or ACTIVE) on the working lines | GradeReviewSheetTests (changed) |

Owed for the grades before anything ships (Ian 20 Dec): the before/after grade per person (live run, develop vs this branch); the list of same-name pairs for Ian to approve; the trust figures re-measured on the 24-month fit (HistoricalEmployeeSummaryLiveTests, KOR_FINANCIALS_RENDER_LIVE=1). D39 (how the score is explained: weights and rounding) is still open.

## Blockers D17 and D55

| ID | Verdict | Read at | Fix | Test |
|---|---|---|---|---|
| D17 | CONFIRMED | ProjectAnalyticsService unposted billing = per-period OPEN AR (AR.InvBalanceSourceCurrency > 0) less posted; open AR falls to 0 when paid, so a receipt removed billing from the job; the Overview uses issued invoices (LedgerAR IN, revenue accounts 4001/4003/4210/4220/4240) | Analytics uses the Overview's basis. Live read-only, 20 Dec before 23:31 (date read at 23:31), firm-wide unposted on the two bases: LedgerAR $286,998 vs old open-AR $107,529 - Analytics was leaving about $179k of issued, unposted billing off past jobs, their fee bands, value indexes and the grades built on them | read in code + the live comparison (SQL in Deltek, no unit fake) |
| D55 | CONFIRMED | ExecutiveSummaryDeltekLoader replaced a failed AR / cash read with Empty (zeros); FirmHealth computed DSO from that zero; tiles and the AR > 60 alert read the zeros ("No open AR over 60 days") | ArLoaded / CashLoaded on the data (set in the two catch blocks); Cash Position, Liquidity, AR Outstanding, AR > 60 Days and DSO show "unavailable ... the read failed"; the alert says unavailable, never the all-clear | FailedReadIsUnavailableTests (6) |

## Blocker D75

| ID | Verdict | Read at | Fix | Test |
|---|---|---|---|---|
| D75 | CONFIRMED | BilledFinancialsService.LoadLedgerTransactionsAsync: no USD -> CAD on the all-org drill while the parent converts (ApplyCurrency); Expenses / Other Income drill UNIONed LedgerAR IN rows the parent (LedgerAP/EX/Misc) never counts; org compared untrimmed in the parent filters, ApplyCurrency and the drill | Drill multiplies USA lines by the parent's rate when no org is chosen (DrillCurrencyFactorSql); non-revenue drill reads AP/EX/Misc only; org trimmed in the 3 parent filters, ApplyCurrency and the drill | BilledDrillCurrencyTests (3); Financials / P&L 282 of 282 |

All 12 BLOCKERs are now fixed (D01, D03, D17, D28, D29, D30, D46, D47, D48, D49, D55, D75).

Time correction (20 Dec 23:31, date read): commit faf7567c's message says the D17 live comparison was "21 Dec"; it was 20 Dec, before 23:31. The ledger rows above are corrected.

## All 106 in one table, read at 9500eb41 (closing pass, 22 Dec 2026)

Why this section exists: the row's done-when says "every one of D01-D106 has a verdict with file:line in a ledger", and it
names this file. Until now the 106 were spread over five files (this one and its parts -W1 to -W4, 102 of 106 between them),
D07 to D09 were only in `CODEX-FINANCIALS-R3-J.md`, D06 was in none, and at most 15 rows gave a line number. Nothing above
this section was changed. The rows above, the parts -W1 to -W4 and R3-J still hold the full "Read at" and "Fix" text of each
finding; the last column says which.

How the lines were read: each line is from `git show 9500eb41:<path>` (origin/develop as pushed on 22 Dec). The words in
brackets are on that line. A script built the table and then read every line back by its number and looked for the words:
106 of 106. The line shows where the fix is in the code at 9500eb41. Two things have changed since: row D06 was fixed
later (2daa3a5a) and its line is of that commit; and the US dollar work (origin/develop af7c9ed9) moved lines in the
Financials files, so the other 105 line numbers are right for 9500eb41 and were not read again after it (the old D06 lines
:862 and :897, for one, are :931 and :966 after that merge). The line does NOT show that a fix is
whole: Codex's second review (`CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-RESPONSE-1` to `-3`) judged the 106 again at
a9f54ef8 and called 25 FIXED, 76 PARTLY and 5 NOT FIXED (the board row's count); what it found left over was worked in
rounds 2 and 3 (`CODEX-FINANCIALS-R2-A` to `-G`, `-R3-H` to `-K`) and is not judged again here.

Verdicts: 104 CONFIRMED (the code did what Codex said; a qualifier such as "live", "mechanism" or a ruling of Ian's is kept
from the row it came from), 2 NEEDS DATA (D06, D101: the mechanism was in the code, and a live read found nothing it acts
on today; both are now guarded in the code, D101 by `KeepOneRowPerProject` and D06 by 2daa3a5a). 0 NOT A FAULT.
Not fixed: 0 of 106 (it was 1, D06, until 2daa3a5a).

Tests: the Test column names the test that holds the fix. "new" is a test written in this pass
(`Kor.Transmittals.App.Tests/Financials/LedgerClosingTests.cs`) for a row that said "read in code", "not unit-tested" or
"none"; what each was run on, and what it does not cover, is in the notes under the table.

| ID | Verdict | file:line at 9500eb41 (words on the line) | Test | Full row in |
|---|---|---|---|---|
| D01 | CONFIRMED, fixed | `Kor.Operations.App/Financials/FinancialsViewModel.cs:808` (`var version = ++_requestVersion;`) | LedgerClosingTests.D01 (new; source text); the failed switch also Round2BreakerFixTests.B8B4, FinancialsR3OverviewTests.R3a | main, area 2 |
| D02 | CONFIRMED, fixed (with X36) | `Kor.Operations.App/Financials/FinancialsViewModel.cs:574` (`public Visibility TotalsVisibility`) | FinancialsScopeAuditFixesTests.D02_BeforeTheFirstLoad_NoTotalsAreShown_AndTheWindowSaysSo | main, area 2 |
| D03 | CONFIRMED, fixed | `Kor.Operations.App/Financials/ExecutiveSummaryService.cs:130` (`&& string.Equals(_cacheScope, trendScope`) | LedgerClosingTests.D03 (new; source text); ExecutiveSecondReviewTests.E2_OnlyAWholeBuildIsCached; Round2BreakerFixTests.B8B4 | main, area 2 |
| D04 | CONFIRMED, fixed | `Kor.Operations.App/Financials/FinancialsService.cs:394` (`RefreshedAt = DateTimeOffset.Now,`) | LedgerClosingTests.D04 (new; source text); Round2BreakerFixTests.B1B5_ACachedSnapshot_IsNotReusedAtOtherRates | main, area 2 |
| D05 | CONFIRMED, fixed | `Kor.Operations.App/Financials/FinancialsWindow.xaml.cs:101` (`internal static bool IsUsableRate`) | FinancialsScopeAuditFixesTests.D05_OnlyAPositiveRate_IsUsedToRecalculate (5 cases); FinancialsR3OverviewTests.R4c | main, area 2 |
| D06 | NEEDS DATA (mechanism CONFIRMED; live 22 Dec 18:09: it does not happen on what Deltek holds today); fixed in 2daa3a5a (see the note under this table) | `Kor.Operations.App/Financials/FinancialsService.cs:1872` at 2daa3a5a (`internal void Add(string wbs1, object? storedCode, double amount)`); the fault was at :862 and :897 at 9500eb41 (`result[(wbs1, laborCode)] = GetDouble(r, 2);`) | FinancialsLaborCodeAuditFixesTests D06_* (5; 3 seen red on the old row handling); CodexDataQuestionsLiveTests.LiveAnswers, questions 2-D06a and 2-D06b (live, opt-in) | this section; SECOND-REVIEW RESPONSE-2:24, LEDGER-2:98-99 |
| D07 | CONFIRMED, fixed in round 3 | `Kor.Operations.App/Financials/DeliveryConfidenceCalculator.cs:28` (`NoBudgetStatus => DeliveryConfidenceLevel.NoBudget,`) | FinancialsR3OverviewTests.D07_NoBudget_IsItsOwnLabel_WithNoColour_AndIsNotCounted, D07_PmTools_NoBudget_IsLeftOutOfTheCountsAndTheOverBudgetJobs, D07_Detail_NoBudget_IsNotOverBudget_AndSaysWhy | R3-J item 5 |
| D08 | CONFIRMED, fixed in round 3 | `Kor.Operations.App/Financials/FinancialsViewModel.cs:1070` (`riskExposureFee += OrgFx.IsUsaOrg(r.Project.Org) ? r.Fee * usdToCad : r.Fee;`) | FinancialsR3OverviewTests.D08_RiskExposure_AddsUsdJobsAtTheUsdToCadRate | R3-J item 3 |
| D09 | CONFIRMED, fixed in round 3 | `Kor.Operations.App/Financials/FinancialsWindow.xaml.cs:413` (`ws.Cell(rowIndex, 10).Value = r.PercentBilledWithUnposted;`) | PmToolsExportTests.PercentBilledAndBilledPerHour_IncludeUnpostedInvoices_LikeTheScreens (4 PM Tools workbooks); LedgerClosingTests.D09 (new; source text; the Overview's 2 worksheets) | R3-J items 1 and 2 |
| D10 | CONFIRMED, fixed | `Kor.Operations.App/Financials/HotlistToggle.cs:59` (`if (row.HotlistSyncState == HotlistSyncState.Pending)`) | HotlistToggleTests.StillPending_KeepsTheTick_AndMarksTheRow (a second click while pending); LedgerClosingTests.D10 (new; source text; the reload after a confirmed change) | main, area 2 |
| D11 | CONFIRMED (live), fixed | `Kor.Operations.App/Financials/FinancialsService.cs:1311` (`internal static List<ClientRollupRow> RollUpClients(`) | FinancialsClientsAuditFixesTests D11_* (2) | W1 |
| D12 | CONFIRMED, fixed (Executive half in round 2) | `Kor.Operations.App/Financials/FinancialsService.cs:1343` (`CollectionsSplitKnown = splitKnown,`) | FinancialsClientsAuditFixesTests D12_* (3); UnknownIsNotCleanTests | W1 |
| D13 | CONFIRMED, fixed | `Kor.Operations.App/Financials/FinancialsService.cs:1463` (`static bool Listed(ClientRollupRow g)`) | FinancialsClientsAuditFixesTests D13_ (1) | W1 |
| D14 | CONFIRMED, fixed | `Kor.Operations.App/Financials/FinancialsViewModel.cs:230` (`internal static double? MonthsOfRunway(`) | FinancialsForecastAuditFixesTests D14 theory (2) | W1 |
| D15 | CONFIRMED, fixed | `Kor.Operations.App/Financials/FinancialsViewModel.cs:280` (`MarkPartialMonths(ordered);`) | FinancialsForecastAuditFixesTests D15_* (2) | W1 |
| D16 | CONFIRMED, fixed | `Kor.Operations.Business/PrSummaryPeriod.cs:57` (`public static bool TryParse(string? period`) | FinancialsForecastAuditFixesTests D16 theory (3) + note (1) | W1 |
| D17 | CONFIRMED, fixed | `Kor.Operations.Business/Analytics/ProjectAnalyticsService.cs:105` (`{BillingSql.BilledPerWbs1(_catalog)}`) | DeltekProofFixesTests.P1_BilledToDate_IsTheInvoices_AndNotDelteksPostedColumns (the shared query); LedgerClosingTests.D17 (new; source text; Analytics reads it) | main, blockers |
| D18 | CONFIRMED; Ian's ruling of 21 Dec built (da34ee54) | `Kor.Operations.Business/AnalyticsThresholds.cs:67` (`public static double TargetRateBudgetHours(`) | OneDefinitionPerMetricTests.TheAnalyticsBudget_AndTheOverviewBudget_CallOneRule, D18_AnalyticsUsesPeers_OnlyInTheOverviewsPeerMode | W2 |
| D19 | CONFIRMED, fixed | `Kor.Operations.Business/Analytics/EmployeeAnalyticsService.cs:245` (`public List<EmployeeRate> LoadEmployeeRatesSync(`) | AnalyticsAuditW2Tests D19_* (3) | W2 |
| D20 | CONFIRMED, fixed | `Kor.Operations.App/PMTools/HistoricalAnalyticsViewModel.cs:392` (`new DetailMetric("% Billed", row.WeightedPctBilledWithUnposted`) | AnalyticsAuditW2Tests D20 (PM, DM) | W2 |
| D21 | CONFIRMED, fixed | `Kor.Operations.Business/Analytics/PmPerformanceService.cs:46` (`ComputeBillingVelocity(rows);`) | AnalyticsAuditW2Tests D21_* (2) | W2 |
| D22 | CONFIRMED, fixed (Ian's ruling built, be5d58ad) | `Kor.Operations.Business/Analytics/PerformanceScoring.cs:9` (`public static void ScorePmDmGroups(`) | AnalyticsAuditW2Tests D22_* (3); PerformanceScoringTests | W2 |
| D23 | CONFIRMED, fixed (tool text in round 2) | `Kor.Operations.Business/Analytics/PmPerformanceService.cs:84` (`ArManagementScore = openDebit > 0`) | AnalyticsAuditW2Tests D23_* (3) | W2 |
| D24 | CONFIRMED, fixed | `Kor.Operations.App/PMTools/HistoricalAnalyticsViewModel.cs:312` (`public int BudgetAccuracySample`) | AnalyticsAuditW2Tests D24_* (2) | W2 |
| D25 | CONFIRMED, fixed | `Kor.Operations.App/PMTools/HistoricalAnalyticsViewModel.cs:334` (`public int FeePerHrSample`) | AnalyticsAuditW2Tests D25_* (2) | W2 |
| D26 | CONFIRMED, fixed (the pinned test changed in round 2) | `Kor.Operations.App/PMTools/HistoricalAnalyticsViewModel.FilterBar.cs:71` (`public string DefaultFilterNote`) | AnalyticsAuditW2Tests D26_* (2); HistoricalFilterBarTests | W2 |
| D27 | CONFIRMED, fixed | `Kor.Operations.App/PMTools/AnalyticsAiService.cs:50` (`typical error {vm.MedianAbsError:P0} of estimate`) | AnalyticsAuditW2Tests D27 | W2 |
| D28 | CONFIRMED, fixed (Ian 21 Dec: the job's rate stays whole-life, #157883) | `Kor.Operations.Business/Analytics/ContributionModel.cs:48` (`h.RecentEngHrs + h.RecentDraftHrs > 0`) | GradeAuditFixesTests D28; AnalyticsSecondReviewTests.ThePeriodRule_IsSaidInTheSameWords_EverywhereAGradeIsExplained | main, area 5a |
| D29 | CONFIRMED, fixed (with X32); migration 015 applied by Ian 21 Dec | `Kor.Operations.Business/Analytics/EmployeeIdentityLinkStore.cs:12` (`dbo.EmployeeIdentityLink (migration 015)`) | EmployeeIdentityTests; EmployeeIdentityLinksInAskTests; AnalyticsAuditW2Tests.Grades_AreNotSaved_WhenTheApprovedIdListCouldNotBeRead | main, area 5b |
| D30 | CONFIRMED, fixed | `Kor.Operations.Business/Analytics/EmployeeAnalyticsService.cs:123` (`return MarkGradable(rows, activeIds);`) | GradeAuditFixesTests D30; AnalyticsSecondReviewTests.ALinkedPersonWhoHasLeft_IsNotGraded | main, area 5a |
| D31 | CONFIRMED, fixed | `Kor.Operations.Business/Analytics/EmployeeAnalyticsService.cs:88` (`AND t.TransDate < DATEADD(day, 1,`) | GradeAuditFixesTests D31 | main, area 5a |
| D32 | CONFIRMED, fixed | `Kor.Operations.Business/Analytics/EmployeePerformanceService.cs:206` (`var careerAll = allEntries.Sum(e => e.TotalHrs) - allEntries.Sum(e => e.LeaveHrs);`) | GradeAuditFixesTests D32 | main, area 5a |
| D33 | CONFIRMED, fixed | `Kor.Operations.Business/Analytics/EmployeePerformanceService.cs:211` (`// D33 (Codex 20 Dec): no production in the period is "No recent production"`) | GradeAuditFixesTests D33 | main, area 5a |
| D34 | CONFIRMED, fixed | `Kor.Operations.App/PMTools/HistoricalAnalyticsViewModel.cs:487` (`if (!ReferenceEquals(SelectedEmployee, row)) return;`) | LedgerClosingTests.D34 (new; source text) | main, area 5b |
| D35 | CONFIRMED, fixed | `Kor.Operations.App/PMTools/HistoricalAnalyticsViewModel.cs:1239` (`if (builtNow && groups.Count > 0`) | LedgerClosingTests.D35 (new; source text); AnalyticsAuditW2Tests.Grades_AreNotSaved_WhenTheApprovedIdListCouldNotBeRead | main, area 5b |
| D36 | CONFIRMED, fixed (both halves) | `Kor.Operations.App/PMTools/HistoricalAnalyticsViewModel.cs:462` (`internal const string SavedQuartersLabel = "Saved quarterly grades";`) | first half: AnalyticsScreenSecondReviewTests.AFailedQuarterlyRead_IsNotCalledTooFewHours, FailedReadClassTests.AFailedQuarterlyRead_ReachesTheDetailsAlreadyOpen; second half: AnalyticsAuditW2Tests D36 | main, area 5b; W2 (D36b) |
| D37 | CONFIRMED, fixed | `Kor.Operations.App/PMTools/GradeReviewSheet.cs:123` (`{asOf:yyyy-MM-dd HHmm}.pdf`) | GradeReviewSheetTests | main, area 5b |
| D38 | CONFIRMED, fixed | `Kor.Operations.App/PMTools/HistoricalAnalyticsViewModel.cs:612` (`(ProjectStatus.IsActive(w.Status) ? "active" : "closed")`) | GradeReviewSheetTests | main, area 5b |
| D39 | CONFIRMED, fixed | `Kor.Operations.App/PMTools/HistoricalAnalyticsViewModel.cs:205` (`internal static string ScoreEquation(`) | AnalyticsAuditW2Tests D39_* (2) | W2 |
| D40 | CONFIRMED, fixed | `Kor.Operations.App/PMTools/StaffUtilizationPeriod.cs:49` (`The window is [StartFrom, EndBefore)`) | StaffUtilizationAuditFixesTests D40_* (2); StaffUtilizationPeriodTests | W3 |
| D41 | CONFIRMED, fixed (the no-time part NEEDS DATA: 0 such people on 20 Dec) | `Kor.Operations.App/PMTools/StaffUtilizationWindow.xaml.cs:368` (`public static StaffUtilizationRow Build(`) | StaffUtilizationAuditFixesTests D41_* (5) | W3 |
| D42 | CONFIRMED, fixed | `Kor.Operations.App/PMTools/StaffUtilizationWindow.xaml.cs:167` (`_shownPeriod = period;`) | LedgerClosingTests.D42 (new; source text); AnalyticsScreenSecondReviewTests.StaffTexts_SayWhatIsCounted (the retry words) | W3 |
| D43 | CONFIRMED, fixed | `Kor.Operations.App/PMTools/ProjectWeekDrillDownWindow.xaml.cs:108` (`return WeekDetailRow.ByWeek(days, startDate, endDate`) | StaffHoursDrillAuditFixesTests (4) | W3 |
| D44 | CONFIRMED, fixed | `Kor.Operations.App/PMTools/CalendarHeatmapModels.cs:127` (`public void Fill(List<DayProjectEntry> entries`) | CalendarHeatmapAuditFixesTests D44 (1) | W3 |
| D45 | CONFIRMED, fixed | `Kor.Operations.App/PMTools/StaffUtilizationWindow.AiContext.cs:38` (`return BuildContextText(_visible, _rows.Count);`) | StaffUtilizationAuditFixesTests D45 (1) | W3 |
| D46 | CONFIRMED, fixed | `Kor.Operations.App/Services/CollectionsClient.cs:19` (`internal sealed class CollectionsUnavailableException`) | CollectionsAuditFixesTests D46_* (4), R2_AnIncompleteAnswer_IsAnError | main, area 1 |
| D47 | CONFIRMED, fixed | `Kor.Operations.Mcp/Collections/CollectionsRepository.cs:153` (`WITH ARDeduped AS (`) | CollectionsSqlShapeTests D47; CollectionsAuditFixesTests.D47_AnUnknownOriginalAmount_IsBlank_NotAPaidFigure | main, area 1 |
| D48 | CONFIRMED, fixed | `Kor.Operations.App/Views/InvoicePickerRow.cs:34` (`D48: already on this case`) | CollectionsAuditFixesTests D48_* (2), R1_SelectNone_NeverTakesAPaidInvoiceOffTheCase | main, area 1 |
| D49 | CONFIRMED, fixed | `Kor.Operations.Mcp/Collections/CollectionsRepository.cs:144` (`D49: one row per invoice.`) | CollectionsAuditFixesTests D49_* (2); CollectionsSqlShapeTests D49 | main, area 1 |
| D50 | CONFIRMED, fixed | `Kor.Operations.App/Views/CollectionsInvoicePicker.cs:73` (`internal static string Summary(`) | CollectionsAuditFixesTests.D50_CadAndUsd_AreTotalledSeparately | main, area 1 |
| D51 | CONFIRMED, fixed | `Kor.Operations.App/Views/CollectionsViewModel.cs:208` (`var version = ++_loadVersion;`) | LedgerClosingTests.D51 (new; source text); FinancialsR3OverviewTests.R2ba_AFailedFilter_PutsTheTickBackToTheListShown | main, area 1 |
| D52 | CONFIRMED, fixed | `Kor.Operations.App/Views/CollectionsViewModel.cs:107` (`_selectedClientCandidate = null;`) | LedgerClosingTests.D52_TypingAnotherNameAfterAPick_DropsThePick (new; runs the view model); the Clients window's half (ID and name captured together, reload after a save): read in code | main, area 1 |
| D53 | CONFIRMED, fixed | `Kor.Operations.App/Views/CollectionsCaseViewModel.cs:411` (`Status = newStatus;`) | LedgerClosingTests.D53 (new; source text) | main, area 1 |
| D54 | CONFIRMED, fixed | `Kor.Operations.App/Views/CollectionsCaseViewModel.cs:74` (`}, _ => !IsBusy);`) | LedgerClosingTests.D54_CancelIsOff_WhileASaveIsRunning (new; runs the view model), D54_TheWindowRefusesToCloseDuringASave_AndABadAmountBlocksIt (new; source text) | main, area 1 |
| D55 | CONFIRMED, fixed | `Kor.Operations.App/Financials/ExecutiveSummaryDeltekLoader.cs:64` (`bool ArLoaded = true,`) | FailedReadIsUnavailableTests (6) | main, blockers |
| D56 | CONFIRMED, fixed | `Kor.Operations.App/Financials/Loaders/RevenueLoader.cs:29` (`bool SeriesLoaded = true,`) | ExecutiveAuditW4Tests D56_* (3) | W4 |
| D57 | CONFIRMED, fixed (the labour query that could not run: fixed after the second review, proven live per the board row) | `Kor.Operations.Business/FirmHealthService.cs:74` (`var window = Trailing12MonthWindow(DateTime.Today);`) | ExecutiveAuditW4Tests.D57_TwelveWholeMonths_OnTwentiethOfDecember | W4 |
| D58 | CONFIRMED, fixed | `Kor.Operations.Business/UtilizationService.cs:81` (`Last30DaysWindow(DateTime today)`) | ExecutiveAuditW4Tests.D58_ThirtyDates_NoFuture; ExecutiveSecondReviewTests.E4_NegativeNonBillableTime_KeepsItsSign_AndACorrectionsOnlyProjectHasNoPercentage | W4 |
| D59 | CONFIRMED, fixed | `Kor.Operations.App/Financials/ExecutiveSummaryService.cs:353` (`// D59 (Codex 20 Dec): CAD-equivalent, like the tile.`) | ExecutiveAuditW4Tests.D59_CashHistoryTotal_IsCadEquivalent_AndANegativeBccIsShown | W4 |
| D60 | CONFIRMED, fixed | `Kor.Operations.Business/CashFinancialsService.cs:121` (`MatchOverlayAccount(`) | ExecutiveAuditW4Tests D60_* (2) | W4 |
| D61 | CONFIRMED, fixed | `Kor.Operations.Business/ArFinancialsService.cs:352` (`AggregateInvoicePhaseRows(invoiceRows, asOf, usdToCadRate)`) | ExecutiveAuditW4Tests D61_* (2); ArInvoicePhaseGroupingTests | W4 |
| D62 | CONFIRMED, fixed | `Kor.Operations.App/Financials/Loaders/RevenueLoader.cs:79` (`series = BuildSeries(prByPeriod, calendar, points: 12);`) | ExecutiveAuditW4Tests D62_* (2) | W4 |
| D63 | CONFIRMED, fixed | `Kor.Operations.App/Financials/ExecutiveSummaryService.cs:886` (`List<TrendPayerRow> PayerRowsByProject(bool withArOnly)`) | ExecutiveAuditW4Tests.D63_ABilledProject_IsInTheBillingsList | W4 |
| D64 | CONFIRMED, fixed | `Kor.Operations.App/Financials/ExecutiveSummaryService.cs:937` (`"not measurable"`) | ExecutiveAuditW4Tests.D64_ArWithNoRecentBilling_IsNotZeroExposure | W4 |
| D65 | CONFIRMED, fixed | `Kor.Operations.App/Financials/ExecutiveSummaryService.cs:1157` (`var laggingBurnRows = rows`) | ExecutiveAuditW4Tests.D65_TheBurnList_UsesTheAlertsInputs | W4 |
| D66 | CONFIRMED, fixed | `Kor.Operations.Data/SqlFinancialPortfolioSnapshotStore.cs:171` (`public static List<SnapshotRow> LastPerWeek(`) | ExecutiveAuditW4Tests.D66_OneSeriesPerWeek_TheLastOfEachWeek_AndTheDayIsUpdated | W4 |
| D67 | CONFIRMED, fixed | `Kor.Operations.App/Financials/MetricDetailWindow.xaml.cs:170` (`watchlistOnly: false));`) | LedgerClosingTests.D67 (new; source text) | W4 |
| D68 | CONFIRMED, fixed | `Kor.Operations.App/Financials/MetricDetailVm.cs:632` (`public string ToClipboardText()`) | ExecutiveSecondReviewTests.EveryListTheDetailShows_IsInTheCopiedText, E11_AUsdBankBalance_IsCopiedAndSentToAsk_AsUsd; the clipboard-busy message: read in code (a message box) | W4 |
| D69 | CONFIRMED, fixed | `Kor.Operations.App/Financials/ExecutiveSummaryDeltekLoader.cs:136` (`_catalog = DeltekCatalogValidator.ResolveCatalog(odbcOptions.Catalog);`) | ExecutiveAuditW4Tests.D69_TwoLoaders_KeepTheirOwnCatalog | W4 |
| D70 | CONFIRMED; the code is gone: WipFinancialsService and the WIP tile were deleted (5508b3d0, 21 Dec), get_wip returns no amount | `Kor.Operations.Mcp/Tools/WipTool.cs:25` (`[McpServerTool(Name = "get_wip")]`) | NoEarnedButUnbilledFigureTests.GetWip_ReturnsNoAmount_ReadsNothing_AndNamesTheToolsThatAnswer, NoTypeOrMember_IsNamedWip | W4 |
| D71 | CONFIRMED, fixed | `Kor.Operations.App/Financials/PartnerFinancialsViewModel.cs:361` (`Years.Add(y);`) | PartnerFinancialsAuditFixesTests D71_* (4) | W3 |
| D72 | CONFIRMED, fixed | `Kor.Operations.App/Financials/PartnerFinancialsViewModel.cs:607` (`.GroupBy(r => (Id: NormalizePartnerId(r)`) | PartnerFinancialsAuditFixesTests D72_* (2) | W3 |
| D73 | CONFIRMED, fixed; Ian's ruling on the basis built (72895eb6) | `Kor.Operations.App/Financials/PartnerFinancialsViewModel.cs:659` (`groups.Max(g => Math.Max(0.0, g.Header.TotalBilled))`) | PartnerFinancialsAuditFixesTests D73_* (2); PartnerFinancialsSecondReviewTests | W3 |
| D74 | CONFIRMED, fixed | `Kor.Operations.App/Financials/PartnerFinancialsViewModel.cs:136` (`ComputeStreak(monthly12, lastMoPeriodIdx),`) | PartnerFinancialsAuditFixesTests D74_* (2) | W3 |
| D75 | CONFIRMED, fixed | `Kor.Operations.Business/BilledFinancialsService.cs:505` (`public static string DrillCurrencyFactorSql(`) | BilledDrillCurrencyTests (3) | main, blockers |
| D76 | CONFIRMED (mechanism, live); Ian's ruling of 21 Dec built (4ddc9b76): an Other Income credit is income | `Kor.Operations.Business/BilledFinancialsService.cs:514` (`D76 (Ian 21 Dec, #157838): Other Income is credit-positive`) | PnlAuditW4Tests.D76_AnOtherIncomeCredit_RaisesNetIncome | W4 |
| D77 | CONFIRMED, fixed | `Kor.Operations.Business/GlProfitLossService.cs:534` (`var window = ExecutiveWindow(periods, maxPostedPeriod, fyStartMonth);`) | PnlAuditW4Tests D77_* (2) | W4 |
| D78 | CONFIRMED, fixed | `Kor.Operations.App/Financials/BilledFinancialsPresenter.cs:66` (`AppliedFilters { get; private set; }`) | PnlLabelsAndDrillsTests.TheBilledAskText_NamesTheFiltersTheNumbersWereBuiltWith_AfterThePickersAreEdited, ThePostedAskText_NamesTheFiltersTheNumbersWereBuiltWith_AfterThePickersAreEdited; PnlPresenterDifferentialTests.AClear_RemovesTheTrendBars_OnBothScreens | W4 |
| D79 | CONFIRMED, fixed | `Kor.Operations.App/Financials/GlProfitLossView.xaml.cs:181` (`PostedExpander.IsExpanded = IsSideBySideMode;`) | LedgerClosingTests.D79 (new; source text); PnlPresenterDifferentialTests.TheGlSign_IsTheConfiguredOne_BeforeTheScreenIsOpened | W4 |
| D80 | CONFIRMED, fixed | `Kor.Operations.App/Financials/GlProfitLossView.xaml.cs:124` (`var switchId = ++_modeSwitchId;`) | LedgerClosingTests.D80 (new; source text); PnlPresenterDifferentialTests.AFirstGlLoad_CancelledDuringTheTableLookup_WritesNothing | W4 |
| D81 | CONFIRMED, fixed | `Kor.Operations.Business/GlProfitLossService.cs:470` (`public const string TotalBucketColumn = "TotalBucket";`) | DrillSumsToParentTests.EveryGlTotal_DrillsToLinesThatAddUpToIt; CodeReviewFiguresTests.AStatementWithNoSections_IsRefused_NotTotalledAsZero | W4 |
| D82 | CONFIRMED, fixed | `Kor.Operations.App/Financials/BilledFinancialsPresenter.cs:589` (`public void ApplySummary(BilledFinancialsResult result, string? org)`) | PnlAuditW4Tests D82 | W4 |
| D83 | CONFIRMED, fixed | `Kor.Operations.App/Financials/BilledFinancialsPresenter.cs:262` (`internal static void SetNullable(IXLCell cell, decimal? value)`) | PnlAuditW4Tests D83 | W4 |
| D84 | CONFIRMED, fixed | `Kor.Operations.App/Financials/BilledFinancialsPresenter.cs:609` (`BilledThrough(BilledThroughInRange(result)),`) | PnlAuditW4Tests D84; PnlLabelsAndDrillsTests.BilledThrough_IsTheLastMonthInTheRangeWithBilling_WhenLaterMonthsAreBilled | W4 |
| D85 | CONFIRMED, fixed | `Kor.Operations.App/Financials/ProjectFinancialDetailWindow.xaml.cs:864` (`Disciplines.Add(new DisciplineRow`) | ProjectDetailAuditFixesTests D85 | W1 |
| D86 | CONFIRMED, fixed | `Kor.Operations.App/Financials/ProjectFinancialDetailWindow.xaml.cs:145` (`var classified = ClassifyFeeElements(`) | ProjectDetailAuditFixesTests D86 (1); FinancialsR3OverviewTests R10a, R10ef, R10g | W1 |
| D87 | CONFIRMED, fixed | `Kor.Operations.App/Financials/ProjectFinancialDetailWindow.xaml.cs:855` (`BuildRiskDrivers(p!, HoursSpent`) | ProjectDetailAuditFixesTests D87 (3); FinancialsR3OverviewTests R11a, R11b | W1 |
| D88 | CONFIRMED, fixed | `Kor.Operations.App/Financials/ProjectFinancialDetailWindow.xaml.cs:675` (`foreach (var row in TeamShares(read))`) | ProjectDetailAuditFixesTests D88 (1) | W1 |
| D89 | CONFIRMED, fixed | `Kor.Operations.App/Financials/ProjectFinancialDetailWindow.xaml.cs:422` (`COALESCE(tk.Category,'') AS Category,`) | LedgerClosingTests.D89 (new; source text) | W1 |
| D90 | CONFIRMED (mechanism; the config is well-formed), fixed | `Kor.Operations.Business/OrgFx.cs:25` (`=> TryParseUsdToCadRate(raw, out var rate) ? rate : fallback;`) | OrgFxAuditFixesTests (12); PartnerFinancialsFxConfigWarningTests | W1 |
| D91 | CONFIRMED, fixed (the banner wording in round 2) | `Kor.Operations.App/Financials/DeltekSchemaValidator.cs:18` (`"(schema check could not run`) | FinancialsSharedAuditFixesTests D91 (1); UnknownIsNotCleanTests | W1 |
| D92 | CONFIRMED, fixed (the naming option) | `Kor.Operations.App/Financials/PortfolioTrendPoint.cs:16` (`public const string HealthyLabel = "High Confidence or Watch";`) | FinancialsSharedAuditFixesTests D92 (1) | W1 |
| D93 | CONFIRMED, fixed | `Kor.Operations.Business/ImpactHistory.cs:20` (`public sealed record ImpactMonth(int Period, double Invoiced, double Collected, double ArEnd, double Dso, bool DsoKnown = true);`) | FinancialsSharedAuditFixesTests D93 (1); MorningImpactDsoKnownTests | W1 |
| D94 | CONFIRMED, fixed | `Kor.Operations.App/Financials/RevenueBarHeightConverter.cs:18` (`public bool Negative`) | FinancialsSharedAuditFixesTests D94 (1) | W1 |
| D95 | CONFIRMED (the lookup has no live caller), fixed | `Kor.Operations.App/Financials/FinancialMetricDictionaryWindow.xaml.cs:29` (`foreach (var cat in CategoryChoices(_allDefinitions))`) | FinancialsSharedAuditFixesTests D95 (1) | W1 |
| D96 | CONFIRMED, fixed (Help and the Overview words in rounds 2 and 3) | `Kor.Operations.App/Financials/MetricDefinitions/Definitions.Core.cs:83` (`d["HoursBudgeted"] = new FinancialMetricDefinition`) | FinancialsSharedAuditFixesTests D96 (1); ToolDefinitionDriftTests | W1 |
| D97 | CONFIRMED, fixed (skipped, not passed, since round 2) | `Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/HistoricalEmployeeSummaryLiveTests.cs:63` (`LiveReport.RequireSample(`) | AnalyticsAuditW2Tests D97_* (2); TestSkipsTests | W2 |
| D98 | CONFIRMED (test-only), fixed | `Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/HistoricalEmployeeSummaryLiveTests.cs:34` (`LiveEmployeeSummaryHasOneRowPerPerson()`) | EmployeeIdentityTests (the fixture of 3 people under 2 names); no red: a test-only finding | W2 |
| D99 | CONFIRMED (gap), part fixed; the SQL-run fixture is NOT DOABLE here (no LocalDB; the Collections tables are on APP01 only: board row, 21 Dec 12:5x) | `Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/OverviewBarAndAnalyticsNameTests.cs:77` (`D99 (Codex 20 Dec): a button can keep its name`) | OverviewBarAndAnalyticsNameTests D99_* (15 + 5); OneRowPerKeyLiveTests (live) | W2 |
| D100 | CONFIRMED, fixed (a finding about test code: the fix is in the tests) | `Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/WorkloadMeetingStoreGuardTests.cs:41` (`D100 (Codex 20 Dec): only "LocalDB is not there"`) | TestSkipsTests.AStandDownIsReportedSkipped_AnyOtherFailureStaysAFailure, StandDownUnless_ThrowsOnlyWhenTheTestCannotRun | W2 |
| D101 | NEEDS DATA (mechanism CONFIRMED; live 20 Dec: 841 of 841 masters one per job); guard built | `Kor.Operations.App/Financials/FinancialsService.cs:689` (`return KeepOneRowPerProject(projects);`) | FinancialsScopeAuditFixesTests.D101_TwoMasterRowsForOneProject_CountOnce | main, area 2 |
| D102 | CONFIRMED, fixed | `Kor.Operations.App/Financials/FinancialsViewModel.cs:491` (`public string WatchlistCountDisplay`) | LedgerClosingTests.D102_ACountOfZeroIsShown_AndACountNobodyReadIsBlank (new; runs the view model's property) | main, area 2 |
| D103 | CONFIRMED, fixed (the grid cells in round 2) | `Kor.Operations.App/PMTools/HistoricalAnalyticsViewModel.cs:201` (`internal static string SplitText(`) | AnalyticsAuditW2Tests D103 | W2 |
| D104 | CONFIRMED, fixed | `Kor.Operations.Business/Analytics/PerformanceScoring.cs:61` (`ScoreWithinRole(groups);`) | PerformanceScoringTests | main, area 5a |
| D105 | CONFIRMED, fixed | `Kor.Operations.App/PMTools/HistoricalAnalyticsHelpWindow.xaml:133` (`Text="THE VIEWS"`) | AnalyticsAuditW2Tests D105 | W2 |
| D106 | CONFIRMED, fixed | `Kor.Operations.Mcp/Alerts/Rules/Cash/ArAgingRule.cs:57` (`D106 (Codex 20 Dec): one NOT EXISTS`) | CollectionsSqlShapeTests D106 | main, area 1 |

Count: 106 of 106 rows, each with a verdict and a file:line: 105 read at 9500eb41, and D06 read at 2daa3a5a.

### D06 (MAJOR): needs data, read live on 22 Dec; fixed later the same day (2daa3a5a)

No verdict for D06 was in any of the five ledgers. Codex's second review called it NOT FIXED and said the "actual code
domain needs data" (`...SECOND-REVIEW-2026-12-21-RESPONSE-2.md:24`; the two questions are `...LEDGER-2.md:98-99`).

Read in the code at 9500eb41 for this pass: the mechanism was there, unchanged. `LoadHoursByLaborSync` and
`LoadCostByLaborSync` group tkDetail by job and stored labour code, turn the code into a number (`TryParseLaborCode`,
FinancialsService.cs:1783) and then ASSIGN, not add (`result[(wbs1, laborCode)] = GetDouble(r, 2);`, :862 and :897). Two
stored spellings of one code on one job ("10" and "010") would leave only the one read last. The row is then built from
the eight named codes only (:457-473, `LaborCodes.cs:12-19`), so hours on any other code are in no column of the Overview.

Read live, read-only, 22 Dec 2026 18:09 (`CodexDataQuestionsLiveTests.LiveAnswers`, questions 2-D06a and 2-D06b, which
read the same table with the same rejected-line rule as the two loaders; output kept in
`docs/fin-review-evidence/row10464-d06-live-2026-12-22.txt`): tkDetail holds 8 labour codes, 10 to 80 in steps of 10, each
under one spelling; 0 jobs have two spellings of one code; 0 jobs have hours on a code outside those eight or on no code.
So neither half happens on what Deltek holds today, and no figure on screen is wrong because of it.

When this section was first written (ec86333c) no guard had been built, and it said so. The fix followed in 2daa3a5a,
on top of the merge with origin/develop af7c9ed9:

- Both loaders put every row through one method, `FinancialsService.LaborByCode.Add` (FinancialsService.cs:1872; called
  at :930 for hours and :963 for cost). A row on one of the eight named codes is ADDED to its job and code, so a second
  spelling adds and cannot replace.
- A row on any other code, on no code, or on a code that is not a number is kept apart with its jobs and its sum, for
  hours and for cost. `FinancialsService.LaborCodeNote` (:1891) turns that into one line, the snapshot carries it
  (`FinancialsSnapshot.LaborCodeNote`) and the Overview shows it under the US dollar note. With nothing kept apart there
  is no line.
- Decided on purpose: hours and cost on an unknown code do NOT join a column, the job's labour cost or the hours under
  Billed/Hr. They are left out, and the line says so and gives the amounts.
- No figure moves today, by the live read above: one spelling per code, and no job on another code or on none.

Tests: `FinancialsLaborCodeAuditFixesTests`, 5. Three were seen red (two spellings; a ninth code; no code or not a
number) against the old row handling moved unchanged into the shared method, since the loaders themselves read Deltek and
no test can drive them; the other two pass in both states. Green after, 27 of 27 with LedgerClosingTests and
OrphanedPublicTypeTests. Output: `docs/fin-review-evidence/row10464-d06-red-green-2026-12-22.txt`.

After the review of 2daa3a5a (review row 6623, approved, two wording notes), in the commit that follows it: the line says
"timesheet lines" where it said "hours or cost", because a code is named even when its lines sum to zero (the sum is over
every job, so a zero can hide a plus and a minus); and it says the cost is "not converted", because it adds jobs in US and
Canadian dollars as stored. A sixth test holds both (`D06_ACodeWhoseLinesSumToZero_IsStillNamed_AndTheNoteClaimsNoHours`);
it was not seen red, being a change of words.

What is NOT covered: the two SQL reads themselves; what the window draws (the line was not looked at on screen, because
nothing in Deltek makes it appear today); and other readers of tkDetail by labour code (the job detail window, PM Tools),
which were not read for this fault. The live answer is of 22 Dec; a later ninth code would now show on the Overview
without the question being run again.

### The rows that named no test

25 rows of the five ledgers said "read in code", "not unit-tested" or "none" in their Test column; D09's two Overview
worksheets (R3-J: "read in code") make 26.

- 8 already had a test, written in a later round and never brought back to the row. The table now names it: D18, D36, D68,
  D70, D76, D78, D81, D100.
- 18 got a new test in this pass, 19 tests in `LedgerClosingTests`: D01, D03, D04, D09, D10, D17, D34, D35, D42, D51, D52,
  D53, D54 (two tests), D67, D79, D80, D89, D102.
- 0 are wording only.

Each new test was run on the PARENT of the commit that fixed its finding, in a scratch worktree with only the test file
added, and failed there. Outputs: `docs/fin-review-evidence/row10464-red-<fix commit>.txt` (each failure with its message).

| Fix commit | Parent the tests were run on | Tests | Result on the parent |
|---|---|---|---|
| eff4e4b7 (Collections, D46-D54) | 6afff7e7 | D51, D52, D53, D54 (2) | 5 of 5 failed |
| 4325fcb5 (scope and Overview, D01-D05, D10, D102) | eff4e4b7 | D01, D03, D04, D10, D102 | 5 of 5 failed |
| 2c364081 (grade screens, D34-D38) | cd9b1a1d | D34, D35 | 2 of 2 failed |
| faf7567c (D17, D55) | 2c364081 | D17 | 1 of 1 failed |
| deae65dd (project detail, D85-D89) | 8b25c2f6 | D89 | 1 of 1 failed |
| c0e64915 (Staff Utilization, D40-D45) | f8e5a4d9 | D42 | 1 of 1 failed |
| 709f4f12 (Executive Summary, D56-D70) | f8e5a4d9 | D67 | 1 of 1 failed |
| 57785afc (P&L, D76-D84) | 709f4f12 | D79, D80 | 2 of 2 failed |
| 382daf14 (round 3, Overview) | e6af2b50 | D09 | 1 of 1 failed |

At the head (9500eb41 plus the test file), 22 Dec: 19 of 19 pass (18:06, `docs/fin-review-evidence/row10464-green-9500eb41.txt`).
The app filter, once, at 18:23: 1,277 of 1,277 pass, 0 skipped (Financials, Executive, PMTools, Analytics, MorningBrief,
Workload and OperatingPlan tests that are not Slow). No production code was changed in this pass.

What these tests are, said plainly:

- 3 run the code: D52 (typing after a pick drops the pick), D54 (Cancel is off while a save runs), D102 (a count of zero
  is shown). They use only members that existed before the fix, which is why they could be run on the parent.
- 16 compare the TEXT of the source file: the line the fix added is there, the line it removed is gone, and, where order
  matters, one comes before the other (D34, D35, D53). They hold the fix against being taken out or reverted. They do not
  drive the window, and they would not see a fault that leaves the guard line in place and moves the write it guards.
- Why text and not behaviour: these are window code-behind, click handlers that open message boxes, SQL sent to Deltek,
  or view models over a sealed Deltek-backed service. A test that runs them needs a seam in production code (a load
  delegate on FinancialsViewModel and ExecutiveSummaryService for D01 and D03, as PartnerFinancialsViewModel got for D71;
  the drill and the mode logic moved out of the windows for D42, D67, D79, D80 and D89; an ordered slow read for D34). That
  change was not this pass's to make. D51 could be run at the head through the HTTP seam the fix itself added, but that
  seam is not in the parent, so such a test cannot be shown failing before the fix. D53's save asks its question in a
  message box, so it cannot be run from a test at all as written.
- Still read in code only, and named so in the table: D52's half in the Clients window (ID and name captured together,
  reload after a save) and D68's clipboard-busy message.

The older rows' test names (W1 to W4 and the areas above) were not run one by one in this pass. Checked by search at
9500eb41: every test class the table names has its file (0 missing), and every method named in full is in its class (1 wrong
name, D63's, corrected here). The whole app suite ran at 9500eb41 on 22 Dec 14:51: 2,340 passed, 1 failed
(IntelReadServiceTests, row 10410), as recorded in `docs/fin-closing-2026-12-22/board-final.sql`; not run again here.
