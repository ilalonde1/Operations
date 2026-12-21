# Financials second review, round 3 - fin-r3k: Analytics, Performance Summary, Staff Utilization, Partner Financials, their server tools

Board row 10464. Branch fin-r3k from 2e865a55. 54 items: LEDGER-3 section 1 items 1-55 except 38 (fin-r3h) and 39 (fin-r3j), plus item 56 (the
lead's addition, Ian's ruling #157883).

- **Read at**: every item was read in the code at 2e865a55 before it was changed.
- **Failed before**: "yes" = the named test was run on the old code and seen to fail (11 of 12 in AnalyticsSecondReviewTests at 14:48, 20 in the
  two other files at 14:56). "new property" = the test could not compile before the fix. "read in code" = no offline test; not claimed as tested.
- **Minutes**: worked in batches, so not split per item; 14:44 to the DONE time below, all items.
- **Test files**: A = PMTools/AnalyticsSecondReviewTests.cs, S = PMTools/AnalyticsScreenSecondReviewTests.cs, P = Financials/PartnerFinancialsSecondReviewTests.cs.
- **Files**: EAS EmployeeAnalyticsService, PAS ProjectAnalyticsService, EPS EmployeePerformanceService, PMS PmPerformanceService, VM / Win
  HistoricalAnalyticsViewModel.cs / Window.xaml, PF PartnerFinancialsViewModel.

## Moves a person's grade or a PM / DM score (one commit each)

| Item | Verdict | Fix | Test (failed before) | Searched |
|---|---|---|---|---|
| 1 linked leaver graded | FIXED 6772f0fd | EAS.MarkGradable: gradable when the current ID is active (LoadEmployeeIds), no longer because a link exists | A.ALinkedPersonWhoHasLeft_IsNotGraded (yes); a guard for a current ID with no time yet (passed before too) | LoadEmployeeIds reused |
| 2 future-dated job hours | FIXED dc9599c6; **NEEDS FinancialsService.cs (owner r3h or lead)** | PAS labour subquery: the bound EAS already has | A.JobHours_... (yes, source text) | EAS's bound reused. Read at HEAD: four job queries on tkDetail in FinancialsService.cs (from about lines 820, 853, 887, 1874) have no such bound, so until they do the Overview and Analytics can differ by future-dated lines |
| 3 AR part of the PM / DM score | FIXED 77de2a3b | PAS: AR netted per (job, invoice), then only invoices owed are summed: open debit and debit over 90 days past due; PMS uses them. Shown AR balances stay net | A.ArScore_... and A.ArQuery_... (yes, both) | GROUP BY WBS1, Invoice with MAX(date): the convention of ArAgingRule and CollectionsRepository |
| 10 /ask does not apply approved links | **NEEDS (lead)** | none, per the brief: the server has no KorTransmittals connection setting (McpOptions holds one SqlConnectionString). Program.cs does derive a second database from it for the BD tools (InitialCatalog = KorOpportunitiesDb, comment: mcp_app has read access); the same could serve here once that login may read dbo.EmployeeIdentityLink. Not checked: that grant | - | McpOptions.cs, Program.cs, every SqlConnection in Kor.Operations.Mcp |
| 12 /ask ranks all jobs | FIXED 60a46cd2 | Both tools rank HistoricalProjectRow.HasHoursAndFee, the screen's default filter (the screen now reads the same property); totalFeeBilledWithUnposted added | A.ManagerTools_... (yes, source text, both tools) | the filter was inline in VM.ApplyFilter; made one property |

## Analytics services and the server

| Item | Verdict | Fix | Test (failed before) |
|---|---|---|---|
| 4 trust box | FIXED 20936c3f | GradeTrust.ShortPoints ends with MeasuredOn | S.TheShortTrustPoints_... (yes); GradeReviewSheetTests count 4 changed to 5 |
| 5 Firm Bill% 0% | FIXED ac185ec7, 20936c3f | nullable, shown as a dash | YearTrendServiceTests (pinned 0, now null; type changed) |
| 6 bill before the open date | FIXED ac185ec7 | the first-bill search starts at the opening month | A.ABillBeforeTheJobOpened_... (yes) |
| 7 future hours in the trend | FIXED 523d9e44 | same bound in the quarterly query | A.QuarterlyHours_... (yes, source text) |
| 8 net-negative jobs | FIXED aa8909a1 | they stay in the working, so the credited fee drops with the hours; not counted as a project; the written reasons use jobs with hours left | A.AJobWithNetNegativeHours_... (yes: 60,000, now 50,000) |
| 9 old name | FIXED ac185ec7 | the name on the current ID | A.ALinkedPerson_ShowsTheName... (yes) |
| 11 months to first bill in /ask | FIXED 60a46cd2 | both tools load and attach the timeline | as item 12 |
| 13 last 12 weeks | FIXED 523d9e44 | 84 dates ending today, one company row per ID | A.TwelveWeeks_... (yes, source text) |
| 14 "since 2020" | FIXED f49f0e3c | replaced by the shared period sentence (item 56) | A.ThePeriodRule_... |
| 15 "last 12 months" | FIXED 8243b97c | the last 4 calendar quarters, the current part-quarter counted as one | wording |
| 16 "utilization" | FIXED 8243b97c | says it is billable %, not the Staff window's Utilization %, and to say which is given | wording |
| ProjectDetailTool line (LEDGER-2) | FIXED 8243b97c | the peer-budget words removed | wording |

## Analytics and Performance Summary screen (all in 20936c3f)

| Item | Verdict | Fix | Test (failed before) |
|---|---|---|---|
| 17 red rows | FIXED | P25NetFeePerHr from the existing net list; the row binds it | S.RedRows_... (yes, source text) |
| 18 saved-grade texts | FIXED | each saved grade is the 24-month grade as it stood in that quarter | read in code (needs the app database) |
| 19 budget texts | FIXED; **Definitions.PmTools.cs is fin-r3j's** | Win, Help, Definitions.Historical: the formula is the default, peers only in peer mode; the fee band is ±15% / ±30% | S.BudgetTexts_... (yes) |
| 20 typical error ±0% | FIXED | nullable; "No closed job here to measure"; the AI text already said unavailable | S.TheTypicalError_... (yes) |
| 21 previous person's figures | FIXED | cleared before the read when the person changes | read in code |
| 22 late read clears a project | FIXED | the project is cleared before the read, not after | read in code |
| 23 "this year" split | FIXED | hours over the whole life of the jobs opened that year | S.TheYearDetail_... (yes) |
| 24 unmeasured 1.00 | FIXED (the tool in 8243b97c) | a dash with the reason; the tool gives null | S.AnUnmeasuredValue_... (yes) |
| 25 "not enough hours" | FIXED | loading, failed and too few are three texts | S.AFailedQuarterlyRead_... (yes) |
| 26 hidden totals to the AI | FIXED | not sent on Performance Summary | S.OnPerformanceSummary_... (yes) |
| 27 0% / 0% and $0 | FIXED | a dash in the cards, the project detail, the Fee Bands and Construction Type details and their median columns | S.AMedianWithNoSample_... (yes) |
| 28 velocity | FIXED | both tooltips say posted billing only | S.BillingVelocity_... (yes) |
| 29 "Margin / Cost" | FIXED | "Margin uses the posted figure" | wording |
| 30 "FEE EARNED PER HOUR" | FIXED | "PROJECT FEE PER HOUR"; the tooltip says billed or not | wording |
| 31 filter tooltips | FIXED | all filters named; the count's tooltip covers managers | wording |
| 32 n/a tooltips | FIXED | point to the person's own reason | wording |
| 33 "half are above" | FIXED | "the middle figure (median)" | S.Typical_... (yes) |
| 34 DM Summary help | FIXED | says DMs are scored on drafting hours | wording |
| 35 margin with incomplete cost | FIXED | amber italic with the reason; a negative margin stays red | read in code; drawn on a fixture |
| 36 "0 hrs" delta | FIXED | a dash with no estimated job | S.BillingVelocity_... (yes, same test) |
| 37 review sheet date | FIXED | the period ends when the data was read; the file name keeps the time written | read in code |
| 40 failed grade save | FIXED | shown in the window's status line; no connection counts as a failure | read in code |

## Staff Utilization (1802d8c4) and Partner Financials (dad3285b)

| Item | Verdict | Fix | Test (failed before) |
|---|---|---|---|
| 41 no-time staff | FIXED | billable % and cost per hour blank; the AI gets n/a | S.AStaffMemberWithNoTime_..., S.AllHoursNonBillable_... (yes) |
| 42 "N projects" | FIXED | "jobs and overhead codes" | S.StaffTexts_... (yes) |
| 43, 44 definitions | FIXED | a normal workload, all work counted; special overtime named | S.StaffTexts_... (yes) |
| 45 blank utilization | FIXED | shows the status (No time / On leave) | S.AStaffMemberWithNoTime_... (yes) |
| 46 search erases the error | FIXED | the error is kept until a load succeeds | read in code |
| 47 "press Refresh" | FIXED | "pick X again to retry" after a failed switch | S.StaffTexts_... (yes, source text) |
| 48 YTD from 2 January | FIXED | the period is taken as of the load date | S.TheYearToDate_... (yes) |
| 49 +4 / -4 | FIXED | kept when the billable part is not zero | S.StaffTexts_... (yes, source text) |
| 50 no bill yet this year | FIXED | zero compared months, and the page says so | P.BeforeTheYearsFirstBill_... (yes: -1200, now 0) |
| 51 project count | FIXED | jobs billed in the selected year | P.TheProjectCount_... (yes) |
| 52 sparkline | FIXED | to the last billed month; a finished year keeps all 12 | P.TheLinePlots_... (new property) |
| 53 trend mark | FIXED | blank before June; ±5% stated | P.BeforeJune_... (yes) |
| 54 cancelled load | FIXED | the failed-load rollback, now one method for both | P.ACancelledSwitch_... (yes) |
| 55 YoY % | FIXED | a dash when the prior is not positive | P.AChangeFromANegativeYear_... (yes) |

## Item 56 - the period of a grade, wording only (Ian #157883, "keep the whole-job rate") - FIXED f49f0e3c

One sentence, EmployeePerformanceService.PeriodRule, shown on the Performance Summary box, the Help legend, the Value tooltip, the working, the
review sheet and the tool's description and methodology; the /ask prompt is one literal, so it repeats the words and the test holds it to them. No
existing constant said it (searched: 24 month, ReviewWindowMonths, review period, since 2020). GradeReasoning's "whole team's result, last 24
months" now says over each job's life. The comments in ContributionModel, EmployeePerformanceService, EmployeeSummaryRow and GradeTrust are corrected.
The Win grade tooltips that say 24 months are about the person's hours and stay.
Tests: A.ThePeriodRule_...; A.Scores_UseTheJobsWholeLifeRate_AndHaveNotMoved pins three people's scores and parts, read off a run BEFORE the wording
change (A 75, B 65, C 76) and equal after it. That is one fixture, not the live grades.

## For the lead

- Still open: item 2's other half (FinancialsService.cs), item 10, item 19's Definitions.PmTools.cs.
- Pinned texts or counts changed in existing tests: AnalyticsAuditW2Tests (the AR formula words, fixture debits, nullable typical error),
  GradeReviewSheetTests (Period, 5 short points), PmPerformanceServiceTests (fixture debits), YearTrendServiceTests (null for no time records).
- Existing behaviour, not in my list: AskService's `get_utilization` line says its numbers match the Staff window; not checked.
- Checked beyond the tests: the changed SQL ran against live Deltek, read-only (LiveEmployeeSummaryHasOneRowPerPerson, LiveTrendAndConsistency, both
  passed: 10,019 project rows, 20 people). The before / after effect on live grades and PM / DM scores was NOT measured; that is the lead's step.
  Analytics (Projects, Fee Bands, YoY, Performance Summary) and Partner Financials were drawn on fixture data and looked at with a throwaway test,
  not committed. Staff Utilization and Help were not drawn.
- `kor context` asked for `kor state` several times; the common rules forbid it, so it was not run. No guard refused a step.

DONE Mon 21 Dec 2026 15:09: 54 of 54 items with a verdict; 53 fixed, 1 NEEDS (item 10, /ask approved links: the server has no KorTransmittals setting), and items 2 and 19 also need another worker's file (FinancialsService.cs, Definitions.PmTools.cs); commits 6772f0fd..20936c3f plus the ledger; App 792 of 792, Mcp 129 of 129
