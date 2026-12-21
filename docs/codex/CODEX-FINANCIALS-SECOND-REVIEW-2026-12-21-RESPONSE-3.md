# Financials second review · Part 3 · 21 December 2026

**Hold the grade release.** Two engineers can move from 75 each to 73 and 77 when only old hours change (D28, section 2). Losing access to the approved ID list can also change or delete a saved grade (D29/D35). The review sheet still overwrites a person's previous export for the day (D37). These are code paths at `a9f54ef8`. The examples use constructed inputs. I did not inspect anyone’s records.

## 1. Verdicts

**39 of 106 findings, 39 of 39 assigned.** 9 FIXED, 30 PARTLY, 0 NOT FIXED. The partial verdicts include 5 where the remaining gap is test evidence for the specific original fault (D30, D32, D45, D98, D103). The three BLOCKER rows are D28–D30. D30 retains the original severity in the table. I found the production correction there. The two remaining release blockers concern D28 and D29.

I compared `8961314d` with `a9f54ef8`. The diff has 177 files, 13,937 insertions and 3,173 deletions. I read relevant code or record passages in **99 of 177** changed files (84 code, config, SQL or tests and 15 documents). For reproducibility, these are positions 1, 4, 10, 13–14, 16, 24–25, 27–28, 30, 34–35, 40, 44, 46–48, 53, 56, 58–62, 68–102, 105, 112–124, 127, 132, 146–150, 155–161, 164–166, 168–172 and 174–176 in the one-based `git diff --name-only 8961314d a9f54ef8` list. Unchanged dependencies are extra. The count includes targeted searches of large XAML and cross-area files.

The supplied brief identifies the fixed commit. Its committed copy still has a placeholder at `CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21.md:16`. I used the supplied pin. I checked the original cases in `CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-RESPONSE.md:53–62,68–79,85–90,131–134,172–175,183–185` against `-LEDGER.md:49–73,88`, `-LEDGER-W2.md:9–26`, `-LEDGER-W3.md:16–21,30–37` and later changes including `CODEX-FINANCIALS-R2-E.md:9–16` and `CODEX-FINANCIALS-R2-G.md:27–31,43`. I disagree with the blanket closure at `-LEDGER.md:88` for this area.

All file references below are at the fixed pin unless explicitly marked old. Test results are **static predictions**, comparing the named assertion in isolation to the old implementation. I ran zero tests. I did not count compiler errors caused by new APIs as failing assertions. “Adapter” means the test needs a compatible fixture or entry point to demonstrate the old behavior. The severity column tracks the original risk. Section 2 rates remaining and new risks separately.

### File references

| Reference | File |
|---|---|
| VM, View, Window, Help, Filters | `HistoricalAnalyticsViewModel.cs`, `HistoricalAnalyticsWindow.xaml`, `HistoricalAnalyticsWindow.xaml.cs`, `HistoricalAnalyticsHelpWindow.xaml`, `HistoricalAnalyticsViewModel.FilterBar.cs` |
| Projects, Employees, Grades, Fit, Scoring | `ProjectAnalyticsService.cs`, `EmployeeAnalyticsService.cs`, `EmployeePerformanceService.cs`, `ContributionModel.cs`, `PerformanceScoring.cs` |
| Managers, ManagerRow, PM tool, DM tool | `PmPerformanceService.cs`, `PmPerformanceSummaryRow.cs`, `PmPerformanceTool.cs`, `DmPerformanceTool.cs` |
| Staff, Period, Hours, Weeks, Calendar | `StaffUtilizationWindow.xaml.cs`, `StaffUtilizationPeriod.cs`, `StaffHoursDetailWindow.xaml.cs`, `ProjectWeekDrillDownWindow.xaml.cs`, `CalendarHeatmapPanel.xaml.cs` |
| Partner, Partner view | `PartnerFinancialsViewModel.cs`, `PartnerFinancialsView.xaml` |
| W2, Grade tests, Staff tests, Partner tests, Live | `AnalyticsAuditW2Tests.cs`, `GradeAuditFixesTests.cs`, `StaffUtilizationAuditFixesTests.cs`, `PartnerFinancialsAuditFixesTests.cs`, `HistoricalEmployeeSummaryLiveTests.cs` |

### Analytics & Insights

| ID | Severity | Verdict and fixed evidence | Would the named check fail on the old code? |
|---|---|---|---|
| D18 | MAJOR | **PARTLY**. The later ruling is implemented for target rate. Both call `AnalyticsThresholds.cs:74–79` via `FinancialsService.cs:420–443,1796` and Projects:196–205,310. Peer populations and descriptions still differ. See section 4. | `OneDefinitionPerMetricTests.cs:519–529` would get 999 instead of 100 in target mode. Its helper test at 512–516 needs the new method. The fake ignores the pool. |
| D19 | MAJOR | **PARTLY**. Former staff rates and source IDs are used, and Margin says posted (Employees:237–265, VM:770–795, View:513–538). Missing-rate hours can cancel, leaving an unmarked margin. | W2:36–44 rejects the old active-only SQL. Lines 58–81 need the new flags. Supplying a leaver's rate directly already costed that person on the old VM. |
| D20 | MAJOR | **FIXED**. Grid and detail use the same inclusive ratio for both roles (ManagerRow:16–21, VM:348, View:641,711). | Yes. W2:87–97 expects 60% on 40 posted plus 20 pending against 100. Old detail gave 40%. |
| D21 | MAJOR | **PARTLY**. Signed six posting months, fees without a timeline and zero versus missing first bill work in the app (Managers:93–127, VM:357–358). Both tools still lack timelines. A positive pre-open period also masks a valid later first bill at Managers:105–113. | Yes. W2:160–177 expects 20% and a distinct missing month. Old results were 110% and zero. Both cases inject timelines or their absence directly. |
| D22 | MAJOR | **FIXED** for the reported arithmetic. Separate positive-actual cohorts, absolute per-job errors, ties, zero, no budget and drafting selection flow through Managers:23–25,35–38,57–66,79, `DmPerformanceService.cs:9–10`, ManagerRow:57–61 and Scoring:13–52. | Yes. W2:183–235 gets 0 instead of 50 on ties, 0 instead of −30 on the drafting-only delta and reversed DM delivery. W2:241–267 and `PerformanceScoringTests.cs:33–49,154–155` need the new fields. Old ranking skipped zero and cancelled opposite errors. |
| D23 | MAJOR | **PARTLY**. Per-job floors and component clamps fix the two examples (Managers:26–32,67–68, Scoring:48–52). Within-job credits still cancel other overdue invoices before the floors (Projects:125–139). | W2:273–292 would see 200 and 100 instead of 100 and 0 on the old score. The new exposure assertion needs an adapter. W2:522–547 rejects old words only. |
| D24 | MAJOR | **PARTLY**. Correct denominator and empty accuracy dash in cards, band and type (VM:942–963,582,610, View:320–328,911–924,1001–1014, Help:218). Typical error still shows ±0% for zero comparable jobs because Scoring:162–165 returns zero. | W2:303–329 rejects old wording and the zero accuracy value, with an adapter for the new count. No assertion covers the empty error caption. |
| D25 | MINOR | **FIXED** for the original cases. Signed net return for jobs with a fee and 50+ hours, sample count, blank type bucket and explicit omitted-year count (VM:881–895,914,927,1044,1086–1092, Filters:58–63, View:315). | Yes. W2:355–370 would count two type jobs instead of three. The median in W2:340–351 was 150 instead of 100, with a new sample property. |
| D26 | MINOR | **FIXED**. Defaults and live count are visible, the prior year is calendar subtraction even across a gap, and the footer reports only the load count (Filters:58–71,120–159, View:234–237,266, Window:107). | Yes. W2:383–399 and `HistoricalFilterBarTests.cs:249–260` distinguish 2025 from old 2023 or All. The new note needs an adapter. |
| D27 | MINOR | **PARTLY**. Ratio and distribution cohort are named. In people mode the hidden project filter still controls the surrounding portfolio and “Projects on screen” text (`AnalyticsAiService.cs:28–40`, VM:275–289,1204–1218, View:277–279). | Yes. W2:405–417 catches old “0 hrs” and missing cohort names. It supplies no employees and never checks the rest of the people context. |

### Performance Summary and review sheets

| ID | Severity | Verdict and fixed evidence | Would the named check fail on the old code? |
|---|---|---|---|
| D28 | BLOCKER | **PARTLY**. Team weights are recent. Targets, positive-billing eligibility and fee-band medians still use all dates (Fit:46–53,70–73, Grades:86–110, Projects:96–119,140–166). | Grade tests:31–43 needs the new fixture flag at 21–27. Old A had two jobs and B one. The test computes one contaminated median for both, so it cannot prove independence from old work. |
| D29 | BLOCKER | **PARTLY**. The app applies approved pairs only. Missing status still qualifies, links can revive inactive people, and the tool omits approved pairs (Employees:25–26,76–85,100–106,124–135, `EmployeePerformanceTool.cs:57–65`). | No loader gate. `EmployeeIdentityTests.cs:85–118,138–175` tests suggestions or supplies already combined IDs. It even requires whole-person exclusion for one excluded alias. |
| D30 | BLOCKER | **PARTLY — gate**. One company aggregate per ID, former colleagues in teams and gradability after fitting address the two mechanisms (Employees:79–90,124–136, Grades:108–115, Fit:46–53,73). | Grade tests:47–59 needs `IsGradable`, supplies the leaver itself and checks membership without checking the 300/1,500 share. The old builder would also return the leaver if given that input (old Grades:232–239). `OneRowPerKeyLiveTests.cs:212–237` could catch multiplied hours only with suitable data and compares IDs returned by the loader. Add duplicate-company input and assert the actual exposure. |
| D31 | MAJOR | **PARTLY**. Employees:88 bounds the main read. Grades:124–126,191 clamps each discipline separately. The quarterly and job denominators still admit future time (Employees:295–301, Projects:116–118). | Grade tests:63–69 would get 510 instead of 490 with an adapter. It checks a same-discipline correction. `EmployeeTrendTests.cs:63–78` covers a later quarter and misses tomorrow within this one. |
| D32 | MAJOR | **PARTLY — gate**. Career leave is removed, with matching BD weight (Employees:73–75,119, Grades:131–135,187–188,237). | Grade tests:73–82 sets new `LeaveHrs`, absent at old `AnalyticsModels.cs:50`. The corresponding old 80/100 was 80%. An old-compatible check needs to exercise the denominator from source hours. |
| D33 | MAJOR | **PARTLY**. No estimate now blocks a grade, and the role is neutral (Grades:195–200). Defaults still look measured in detail, evidence and MCP (Grades:155–156,220–225, VM:492,544, `GradeReviewSheet.cs:60–61`, `EmployeePerformanceTool.cs:99–101`). | Grade tests:86–92 would get Inspector with an adapter. No test there covers 500 unbilled hours, a missing band or the displayed interval. |
| D34 | MAJOR | **PARTLY**. Success and failure check the person. Old metrics remain under the new title while waiting and a late handler can clear a selected project (VM:405–426,468,559, Window:50–58,152–156). | No test named in `-LEDGER.md:67`. Complete A after selecting a project, and inspect B before B's read returns. |
| D35 | MAJOR | **PARTLY**. One write per grade build replaces filter writes (VM:1203–1211,1231–1248). Quarter-only and career claims remain, with unversioned upserts and deletes (VM:422–454, `EmployeeScoreSnapshotStore.cs:34–57`). | No gate at `-LEDGER.md:68`. Count writes across filters and load nonconsecutive snapshots from different model versions. |
| D36 | MINOR | **PARTLY**. Both failures now have a message (Window:120–124, VM:457–471,661–673). The person still gets an insufficient-hours explanation on a failed read (`EmployeeSummaryRow.cs:62–71`, VM:503). | W2:423–432 fails on old omission if the host lacks a connection or the read throws. It does not force a failure and can fail on a healthy connection. |
| D37 | MAJOR | **PARTLY**. ID separates namesakes. `GradeReviewSheet.cs:71–76,100–105` formats `DateTime.Today` as HHmm, always 0000. `HtmlBriefPdfGenerator.cs:406–415` overwrites. | `GradeReviewSheetTests.cs:78–85` changes the signature and supplies 09:05 directly. It never calls the clock or exports twice. |
| D38 | MINOR | **FIXED**. Ungraded HTML exits before trust, the eight-job note gives the remainder, and the working line uses `ProjectStatus.cs:12–15` (`GradeReviewSheet.cs:33–37,60–66`, VM:542–547). The status appeared in detail only. | Yes. `GradeReviewSheetTests.cs:89–100` rejects the old trust heading. The 26-job and ACTIVE cases are code inspection only. |
| D39 | MINOR | **PARTLY**. Weights and fit floor are stated (VM:506–507,545, Fit:35,72). VM:188,197–200 still shows rounded inputs and an apparently exact result. | W2:438–462 rejects old text. Swapping 100.49 and 100.51 leaves both displayed inputs at 100.5 and raw at 75.5, yet Scoring:97–102 yields 76 versus 75. Show more precision near a cutoff and mark approximate values. |

### Staff Utilization and Partner Financials

| ID | Severity | Verdict and fixed evidence | Would the named check fail on the old code? |
|---|---|---|---|
| D40 | MAJOR | **PARTLY**. Correct rolling dates and one company row in Staff (Period:44–53,76–78, Staff:189–194,256–262,291–297). YTD days freeze when the window opens (Staff:47,125). MCP still reads from day −84 without an end and joins raw company rows (Employees:194–204). | Yes. `StaffUtilizationPeriodTests.cs:17–24,56–63` would see Sep 25 and 351 days. Staff tests:32–51 needs new helpers and searches SQL text. |
| D41 | MAJOR | **PARTLY**. Roster, leave, real jobs, four-week trend and no-time utilization are handled (Staff:252–272,341–354,378–382). Billability and cost still show measured zero for missing time. | Staff tests:55–116 needs the extracted query and row builder. Old all-leave was High and four weeks always flat. The roster assertion inspects 40 characters of SQL without checking the returned people. |
| D42 | MAJOR | **PARTLY**. Version checks and local catches handle the specified load races (Staff:121–163, Hours:61–66, Weeks:55–60, Calendar:49–55). Search can erase the failure and Refresh can retry the restored period instead (Staff:69–72,98–102,138–148,226–233). | No gate named at `-LEDGER-W3.md:18`. Force the two completions in reverse order, then type after failure and retry. |
| D43 | MAJOR | **FIXED** for dates, gaps, partial weeks and decimal labels. Both drills use the parent's bounds and one weekly builder (Hours:79–96,124–147,176–199,245–290, Weeks:39,67–69,83–108). | `StaffHoursDrillAuditFixesTests.cs:22–69` needs new or exposed methods. `DrillSumsToParentTests.cs:357–385` would fail its explicit old missing-bound and missing-builder assertions. Old labels were 12 wk and literal 1. Neither executes both queries. |
| D44 | MAJOR | **PARTLY**. Calendar:41–43,76–95,110–124 keeps negative hours, labels the range and reads billable labor. A zero-net reclassification is discarded. `CalendarHeatmapModels.cs:139–145` clamps the percentage itself. | `CalendarHeatmapAuditFixesTests.cs:19–36` supplies billable hours and calls new `Fill`. Old classification fails the example by inspection. The test bypasses the reader. |
| D45 | MINOR | **PARTLY — gate**. Search refreshes the view and snapshots its rows (Staff:69–72,216–233, `StaffUtilizationWindow.AiContext.cs:28–47,64–69`). | Staff tests:104–108 passes one visible row and ten loaded to a new formatter. It never filters the window and would stay green if the caller passed every row again. |
| D71 | MAJOR | **PARTLY**. Dynamic years, no-activity sentinel, latest success and error rollback work (Partner:347–366,409–454,494–498,534–541,720–728). Newest cancellation still exits without rollback. | Partner tests:30–87 needs the clock/load constructor. Old year list ended at 2026, empty returned December and a second request was dropped. `FinancialAsOfLabelTests.cs:35–48` now pins 2026, resolving the `-LEDGER-W3.md:35–37` warning. |
| D72 | MAJOR | **FIXED** for five-year membership, same-name chart arithmetic and cross-month net-zero jobs (Partner:570–587,632–657). | Partner tests:91–124 needs the constructor. `DrillSumsToParentTests.cs:269–294,548–552` uses the original constructor. Old March counted 1,400 instead of 700 and the departed partner lost 300. |
| D73 | MAJOR | **PARTLY**. Signed dollar deltas, nonnegative widths and matched periods work for a billed year (Partner:113–135,148–171,502–523,574–584,611–625,656–675). Empty current years and hidden rates remain. | Partner tests:128–186 needs an adapter. Old zero-prior text was a dash and the March case included 900 extra prior dollars. The completed-year expectation already held. No two-rate or empty-current-year comparison assertion. |
| D74 | MINOR | **FIXED** for gapped streaks, calendar month basis and toggles (Partner:116–131,151,180–200, `Definitions.BillingManager.cs:85,124`, Partner view:39–57,201,262,306). | Yes. Partner tests:206–211 rejects the old two literal plus signs. `OneDefinitionPerMetricTests.cs:324–341` would catch January and March as two versus one. See section 5 for the new short-series wording. |

### Test gates and remaining findings

| ID | Severity | Verdict and fixed evidence | Would the named check fail on the old code? |
|---|---|---|---|
| D97 | MAJOR | **PARTLY**. Twelve opt-in facts now declare skips, two require a person, eight reports have sample checks, and YoY requires two years (`TestSkips.cs:21–41`, Live:31,79–93,319–334,699–714, `HistoricalYoYTrendLiveTests.cs:25–47`). Predictive results can still have zero pairs. | W2:588–608 rejects the old ordinary facts and no report markers. Its source scan only requires a call somewhere in each report. No predictive coefficient or final pair count is asserted. |
| D98 | MINOR | **PARTLY — gate**. Live:38–43,61–69 now checks distinct IDs, owners and no unauthorized folds. `EmployeeIdentityTests.cs:154–181` checks three people, 100/200/120 hours. | The old name assertion would reject the fixture's two namesakes. The new fixture itself already passes the old builder because E3 is supplied as canonical. No positive test traverses the approved-link loader. |
| D99 | MINOR | **PARTLY**. `OverviewBarAndAnalyticsNameTests.cs:84–121` detects literal hides on 15 handlers only. Contrary to `-LEDGER-W2.md:25`, the fixed tree does execute the inner invoice SQL when enabled (`OneRowPerKeyLiveTests.cs:74–108`). | A literal collapse would fail. A collapsed parent or bound hide passes. Old SQL lacks the extracted method. A qualifying duplicate would fail on sampled data, but three clients and zero returned invoices can pass. `CollectionsSqlShapeTests.cs:18–33` and `OneRowPerKeyQueryRegistryTests.cs:57` leave the outer join text-only. |
| D100 | MINOR | **PARTLY**. Six dynamic skips, propagated creation failures and a failing hold timeout replace green returns (`WorkloadMeetingStoreGuardTests.cs:47–66,126–129,152–155,171–174,187–190,203–206,230–233`, `WorkloadMeetingPendingNotesTests.cs:60–68`). Every SQL error opening master still becomes absence. | Old unavailable tests returned success. `TestSkipsTests.cs:39–59` needs the new bus and injects messages. It never exercises actual discovery or an unrelated open error. A null optional hold at line 63 is normal. |
| D103 | MINOR | **PARTLY — gate**. Six grouped cells now render dashes, all five summary details use one helper, and the rounding caveat is present (View:885–890,979–984,1095–1100, VM:192–193,353,485,577,605,631). | W2:468–516 depends on new properties and `SplitText`. With lines 479–480 removed, line 478 would see 0% / 0%. The isolated binding scan would reject six old raw bindings. It does not render the card or a project. |
| D104 | MAJOR | **PARTLY**. Insufficient cohorts or nonpositive medians suppress grades, with a reason (Scoring:114–143,160, VM:480). The half-above guarantee remains at VM:169,553. | Yes. `PerformanceScoringTests.cs:53–78` would get a graded singleton scoring 75. It has no zero-median or tie explanation check. |
| D105 | MINOR | **FIXED**. All seven cards have Help entries under an unnumbered heading (Filters:27–33, Help:133–144,168–174). | Yes. W2:553–563 rejects FOUR and requires Construction Type, absent before. |

## 2. Regressions, missed paths and duplicates

Two changes can affect published grades. The new team weights mix recent time with lifetime job results (D28). A failed list read can trigger a snapshot with the earlier IDs missing (D29/D35). The other entries include remaining gaps in existing paths.

### Grade inputs and history

* **BLOCKER · D28/D31.** Consider two engineers on separate jobs in the same fee band, each with 1,000 recent hours, $100,000 billed, identical billability and no teammates. Both start at 75. Add 1,000 older hours to A's job only. The all-time rates become $50 and $100 and their median $75. With weight 1 and penalty 8 the two fitted effects become `(2/3)^(1/9)` and `(4/3)^(1/9)`. Relative to their median this rounds to 73 and 77. Future hours can change the very same denominator. Even an entirely old job can move the median. Use one as-of date for the labor, billing and benchmark populations, build period-specific job inputs, and retain lifetime totals separately. Test invariance after inserting an old job, old hours on a current job and tomorrow's hours (Projects:96–119,140–166, Grades:86–110, Fit:28,46–53,70–83,111–112, Scoring:89–102,114–116,145–151).
* **BLOCKER · D29/D35.** With a comparable peer and a fitted job, an approved 300+300 pair can clear 500. If the link query alone fails on the next load, the current 300 becomes ungraded. A successful snapshot write then deletes that person's saved row for the same quarter. The failure message is appended only to a matching suggestion. A renamed person may see no warning at all. Distinguish unavailable, unconfigured and successfully empty lists, warn at grid level, and suppress snapshot writes on an unresolved roster. Supply the same validated list and exclusion policy to every grade consumer (Window:72–103, `EmployeeIdentityLinkStore.cs:24–40`, VM:516–528,681–685,1203–1248, `EmployeeScoreSnapshotStore.cs:28–48`).
* **MAJOR · D29/D30.** A terminated source pointing to a now-terminated target still passes `approvedLinks.ContainsKey`. Missing company and null status also qualify. A→B→C splits at B, and the displayed name comes from the first unordered source row. Validate active terminal IDs independently of time, reject chains and cycles, display the current name and ID, keep other contributors in teams only. Confirm whether one excluded old ID should still remove the person. The migration enforces only one destination per source and no self-pair (`015_EmployeeIdentityLinks.sql:30–39`, Employees:76–90,100–106,124–135, Grades:112–119,204,228–244, `App.config:212`).
* **MAJOR · D31.** 510 engineering hours plus −20 drafting hours become 510 eligible hours. With −20 engineering on a separate job the denominator is correctly 490 but the working still credits 510. A +60/−20 correction across approved aliases on one job can pass a 50-hour team minimum at 60. Sum signed hours by canonical person and job before testing positivity. Apply the 500 test to signed production and reconcile the credited fee to the same hours. Bound the quarterly read before grouping, since a quarter index cannot remove tomorrow (Grades:124–126,147–162,191–200,214, Fit:46–52, `EmployeeSummaryRow.cs:42–43`, Employees:285–301, `EmployeeTrend.cs:61–76`).
* **MAJOR · D34–D36.** Select B during a slow read while A's metrics are visible. The title, local AI context and PDF selection change immediately. A late employee handler also sets `SelectedRow = null` even after a view switch. Clear evidence synchronously and guard both continuations with a selection generation and view. Give snapshots an actual as-of date, model and roster version. The formula check accepts old and new fits with the same weights. Two saves six months apart are described as two individual quarters, and a save failure is log-only (VM:405–449,468,559,1231–1248,1293–1300, Window:50–58,152–156,181–187, `EmployeeScoreSnapshotStore.cs:44–57,91–95,116–120`).
* **MAJOR · D37.** Export twice for one ID and date. Both target the same path. Use the load date for the printed period and a unique revision for the output, with exclusive creation or a retry on collision. Exercise two concurrent writes in the export test (`GradeReviewSheet.cs:28,71–76,100–105`, `HtmlBriefPdfGenerator.cs:406–415`, Window:183–195).

### Analytics, staff and partner totals

* **MAJOR · D18.** Two ordinary closed peers plus one zero-contract hourly-only peer, each with 50+ hours and comparable CAD totals, can produce three candidates in Analytics versus two on Overview. Overview rejects `pr.Fee = 0` before adding hourly revenue. A blank-WBS2, nonblank-WBS3 PR sibling can also duplicate an Analytics project even after the custom-fields join was fixed. Qualify the PR master on both keys, use positive combined fee after conversion, normalize missing status consistently and use WBS1 to break ties at eight (Projects:87–95,171–186,313–344, `FinancialsService.cs:1884–1890,1913–1921`, `PeerBudgetEstimator.cs:101–108`).
* **MAJOR · D19.** Two people with no rate and +40/−40 hours on one project clear the new warning even if their actual rates differ. A negative rate is flagged as uncosted yet still reduces total cost. Count absolute unrated hours by source, skip invalid rates in cost and mark the margin incomplete too. Label costs derived from today's maximum provisional rate as estimates (Employees:237–265, VM:776–795, `AnalyticsModels.cs:171–177`, View:513–540).
* **MAJOR · D20–D22.** Both MCP tools call only `LoadProjectRowsSync`. A job with 50 billed at opening on a fee of 100 can yield null first month and 0% within six months, versus month 0 and 50% in the app. Both expose posted-only `totalFeeBilled`. Load and attach the timeline as `HistoricalAnalyticsService.cs:40–50` does, expose explicitly named posted and inclusive fields and start the first-positive search at opening. The tools also rank all rows while the app defaults to positive fee and hours. Label or parameterize the cohort before promising equal scores (PM tool and DM tool:30–36,46–79, Projects:248–252,286–301, Managers:93–127, VM:22,808–817,844–853, `AskService.cs:1017–1018`).
* **MAJOR · D23.** One job with separate 100-day invoices +100 and −100 gets zero aged debit, no exposure and 100 points. Put those same balances on different jobs and it scores zero. The tools promise credits never offset an aged debt. Net phase rows by invoice first, then sum positive exposure, or explicitly agree and label a per-job net policy. Expose the two scoring amounts to reconcile to net AR (Projects:125–139, Managers:26–32,67–68, VM:364–365,381–382, both tools:89–91, `AskService.cs:1017`).
* **MAJOR · D40–D42/D45.** Refresh a YTD window a day later and it starts January 2. Build YTD from the load date. Staff now lists people without time but gives them 0% Low billability and $0 per billable hour. A search returning only No time produces 0% average utilization despite zero measured workers. Use nullable ratios and sample counts. Retain the load error separately from the search count, and keep the failed request for Retry (Staff:47,69–72,125–148,226–233,331–354, Period:44,76–78, `StaffUtilizationWindow.AiContext.cs:54–69,83–90`).
* **MAJOR · D43/D44.** A −2-hour project in a −2-hour period gets −200% because the fallback denominator is 1. A same-job change of +4 billable and −4 admin disappears from the calendar. With +8 billable and −2 overhead the parent shows 133%, the calendar 100% alongside 8 of 6. Retain nonzero components, make undefined shares unavailable and constrain only pixel widths. Keep net hours in the tooltip (Hours:136–157, Weeks:69, Calendar:76–90,110–124, `CalendarHeatmapModels.cs:139–155`, Staff:347).
* **MAJOR · D71/D73.** A year selection immediately changes the FX state over the previous rows. A subsequent parent refresh can supersede it, then be cancelled by another scope request. The empty cancellation catch leaves the picker and rate out of step until another success. Stage year, rate and rows together. Roll back the newest cancelled request just like a failed one (Partner:354–366,409–454,526–530, `FinancialsViewModel.cs:812–823`, `FinancialsWindow.xaml.cs:68–70,92–104`). For an empty current year use no comparable months, as detailed in section 4.
* **MAJOR · D97–D100.** Two people with role names can satisfy the predictive sample check with no eligible test pairs. `Spearman` then returns 0. The holdout uses all-time medians, five training years and billable time without BD credit. A partial-name search can pool namesakes. Require a minimum on each final pair set and variation, split benchmarks by time, run the actual production method and select by ID (Live:279–301,328–334,437–447,464–489,726–747,779–784, Grades:131–135). For D99 require a returned multi-phase invoice and exercise the outer query and rendered launcher. For D100 limit skips to recognized absence and inject a login or other unexpected failure (`OneRowPerKeyLiveTests.cs:76–108`, `OverviewBarAndAnalyticsNameTests.cs:100–121`, `WorkloadMeetingStoreGuardTests.cs:47–60`).

### Duplicate rules

| Severity | Where the copies diverge or could diverge | Smallest consolidation |
|---|---|---|
| MAJOR | Newly repeated invoice-source account prefixes and positive gaps in Projects:140–166 and `FinancialsService.cs:694–711,1196–1211`. A newly included revenue prefix can reach Partner through `BilledFinancialsService.cs:182–207` alone. | Share the invoice predicate and period-gap builder. Keep caller-specific scope outside it. |
| MAJOR | The separate peer search in VM:1119–1174 still uses its own thresholds, tiers and case-sensitive self-exclusion, alongside `PeerBudgetEstimator.cs:49–108`. The combined role rate is calculated at Projects:33–35 and `FinancialsService.cs:383–385`. | Return selected peer IDs with the estimate and reuse one rate/split builder. |
| MAJOR | Real-job and billable predicates are copied in Calendar:78–80, Staff:245–247,270–272, Employees:58–71,188–200,289–299 and Projects:111–117. Weekly reads already disagree on dates and status. The two staff week readers repeat date parsing (Hours:187–199, Weeks:96–108). | Share the work predicate, bounded date parameters, roster and day reader. Pass an optional project filter. |
| MINOR | New identical share properties in `ConstructionTypeSummaryRow.cs:14–16`, `FeeBandSummaryRow.cs:14–16` and `YearTrendRow.cs:17–21`, plus VM:192–193. Accuracy templates repeat at View:911–929,1001–1019. The same sample rule remains at VM:944–953,1007–1011,1052–1056. | Return nullable production shares and one accuracy result, with a shared cell template. Use the fee bands in Grades:71–83 instead of VM:980–997. Negative fee currently falls out of the grid but goes into the first grade band. |
| MINOR | New manager field projections and method text repeat across PM tool and DM tool:55–91, `AskService.cs:1017–1018` and VM:334–341,377–382. Scoring:9–13 still defaults to engineering if a caller omits the selector. | Default to ManagerRow:60–61, project the shared fields once and generate the explanation from the same role, thresholds and sample counts. |
| MINOR | Partner:108–135,145–171 duplicates delta and neutral rules. Partner:515,710–711 repeats conversion. Partner:269,279–281,407 uses different zero conventions. | Share a signed comparison result and one rate factor for grid, detail and charts. |

## 3. The four class checks

task 3: part 1

## 4. Ian’s rulings

**5 of 5 Part 3 requirements traced**, counting period and identity separately (`CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21.md:25–30`). The P&L and Other Income decisions are outside Part 3.

| Requirement | Result across paths |
|---|---|
| D18 · MAJOR | **Partial.** 18,500 USD × 1.36 ÷ 185 = 136 combined hours on both target paths. Overview passes the applied options when opening Analytics (`FinancialsWindow.xaml.cs:85–94,231–232`, Window:15–21, Projects:196–205, `AnalyticsThresholds.cs:74–79`). Recalculation does not reload an already open Analytics window. Peer mode diverges as in section 2. `Definitions.Core.cs:93` and Help:61 describe both modes. `Definitions.Historical.cs:100–117`, `Definitions.PmTools.cs:73–75,113–115`, View:1378–1398,1450–1452 and Help:92 still present peers as the source. MCP builds defaults without a peer delegate (`Program.cs` in Kor.Operations.Mcp:43–49,83–85, `SharedOptions.cs:14–16,39`, Projects:310–311). Expose the actual mode, CAD fee and rates. |
| D22 · MAJOR | **Scoring implemented.** The two discipline-specific parts use drafting for DMs in the builder, detail and tool. Revenue efficiency remains total fee over combined production and AR is shared (Managers:35–38,60–79, ManagerRow:30,57–61, VM:329–341,377–382, DM tool:46–47,84–91, `AskService.cs:1018`). Help:141 says only grouping changes. The “50 means none” statement at VM:377 is false for one healthy of two. Zero actual hours enter delivery but are excluded from estimation at Managers:23–25,37–38. Show both denominators and describe the distinction. |
| D73 · MAJOR | **Partial.** With March as the latest billed month of the current year, the three grids, their expanded projects, growth chart and YoY use January–March. Finished years use twelve months (Partner:502–523,573–584,619–624,687–695). With no current activity `lastIdx = -1` selects all twelve instead. Prior $1,200 becomes a $1,200 decline before any new bill. Show “No comparable billing yet” and suppress deltas. The selected rate applies to combined totals and history, USD stays native (Partner:515–517,650,692–711). `App.config:60,64` supplies 1.378457 for 2026 and 1.3985 for 2025. The only numeric tooltip sits on a provisional-only border, hidden for both (Partner:387,701–707, Partner view:82–95, `OrgFx.cs:77–84,96–99`). Always show the rate and period beside the comparison. `Definitions.BillingManager.cs:46,176,202` should distinguish combined from native tabs. |
| D28 · BLOCKER | **Partial.** Both personal time inputs use recent hours. The job rate and reference set do not. The screen, detail, reasoning and sheet assert 24 months (VM:170–185,492,550–553, `GradeReasoning.cs:39–41,69–73`, `GradeReviewSheet.cs:25–29,54–61`). `EmployeePerformanceTool.cs:43–46,119–125` still says since 2020. `AskService.cs:1019` calls four calendar quarters including the current partial one “last 12 months” (`EmployeeTrend.cs:61–76`). Use the bounded inputs in section 2 and publish one period description. |
| D29 · BLOCKER | **Partial.** Names suggest only in the app (Window:95–103, Employees:100–106,146–150, `EmployeeIdentity.cs:25–44`). The sheet uses that app row but omits link status (Window:183–187, `GradeReviewSheet.cs:20–37`). `EmployeePerformanceTool.cs:57–65`, `EmployeePerformanceCalibrator.cs:18–23` and Live:38,708 call the empty-map path at Employees:25–26 or `HistoricalAnalyticsService.cs:37–43`. Thus a 600-hour approved app grade can be a 300-hour no-grade via `/ask` despite `AskService.cs:1019` promising parity. Use the same approved roster everywhere and disclose when unavailable. |

## 5. What a partner sees

### Analytics & Insights

| Screen | What can mislead and the smallest correction |
|---|---|
| Filters and cards · MINOR | A missing 2025 can appear as a chip without an item in the Opened picker (Filters:125–148, VM:745–755, View:179). Add the missing selection temporarily. “Hidden” blames Data even after a search (VM:723,826–845, View:356–359). Say “all filters”. The projects tooltip remains when the count switches to managers (VM:211–233, View:280–288). Bind it to the count unit. |
| Projects · MAJOR | Red compares **net** $/h to **gross** P25 (View:362–364,449–456, VM:892–894,914–922, Help:41). Four identical jobs at $100 gross and $80 net can all be flagged below the bottom quarter. Compute a signed net percentile over the same eligible jobs. “Fee earned” uses contract fee plus hourly extras, even on an unbilled job (`AnalyticsModels.cs:136–143,186–188`, View:305–315). Label it fee per production hour and state CAD (Projects:196–199,216–218). |
| Project detail and Help · MAJOR | Target mode can show zero peers used, eight similar jobs and a recommendation saying those jobs set the budget. The detail still says ±50% (View:1378–1398,1450–1452), Help says ±15/30% and fixed $185, 474 and 655 (Help:61–92,110). Show loaded assumptions and distinguish reference jobs from those used. The billing note implies posted fee controls cost (View:1523–1529). Only margin uses that fee (VM:776–795, `AnalyticsModels.cs:176`). |
| PM Summary and DM Summary · MAJOR | Two IDs sharing a name combine into one scored manager (Projects:211,238,356–359, Managers:17–20). Group by the IDs already selected at Projects:53,81. Show job counts alongside neutral components and distinguish signed deltas with no sample from perfect estimates (VM:334–340,377–382). Posted billing velocity next to inclusive % billed needs a “posted” caption (VM:348,356–358, Projects:260–265). |
| Fee Bands and Construction Type · MINOR | With one fee-only job, grouped split cells are dashes but the portfolio split and project detail say 0% / 0%. The rate card shows three $0s and “0 jobs”, and typical error shows ±0% (View:297–299,309–328,1350–1352, VM:907–922,961–963). Apply the same no-sample rule to the cards and the project. Show the median sample in grouped detail too (VM:574–583,1014–1032,1057–1072). |
| YoY Trend · MAJOR | A job opened in 2024 with only 2026 labor contributes that labor to the 2024 split described as “this year”. Firm Billable % beside it uses actual transaction year, with zero for missing data (`YearTrendService.cs:11–23,30–39`, `FirmAnalyticsService.cs:36–48`, VM:618–636). Label lifetime results by opening cohort separately from firm calendar-year results. Mark missing firm data unavailable. |
| Analytics AI · MAJOR | Switching from one filtered project to people can send that project's totals alongside all employees and a selected person's evidence (`AnalyticsAiService.cs:28–40,69–77`, VM:1204–1218,1281–1300). Build people context separately and identify the role, time window and population. |

### Performance Summary, trust and export

* **BLOCKER.** A person with a newly approved or missing earlier ID can have different grades on screen and in `/ask`. The grid shows only the name, so namesakes are hard to distinguish (View:790–797, VM:516–528, `AskService.cs:1019`). Show an ID, source-list state and review dates on the grid and PDF. The printed date currently advances even if the loaded evidence does not (`GradeReviewSheet.cs:28,73–75`).
* **MAJOR.** “n/a = under 500” fails for 600 hours with no estimate or a singleton (View:797,815, Grades:197–200, Scoring:121–131). A missing estimate still displays 1.00 (1.00–1.00). A graded worker with another, unbenchmarked job can get “1.00 × typical” on that job in the sheet. Carry nulls and show the actual reason (VM:480,492,544–545, `GradeReviewSheet.cs:60–61`). Ties invalidate “half above” (VM:169,553). Explain a median without promising equal headcounts.
* **MAJOR.** The trust box asserts stability and prediction using results from an earlier fit. Help and the PDF carry the qualification, the short box omits it (`GradeTrust.cs:28–44`, View:379–388, Help:158–160, `GradeReviewSheet.cs:66`). Withhold those claims pending remeasurement. `GradeReviewSheetTests.cs:104–111` pins old numbers as text. It does not validate the model.
* **MAJOR.** “Latest Quarter” and “Trajectory” can contradict the billable trend. The saved history is rolling, can skip quarters, and may load before the current save completes (VM:422–454,534–537,1231–1248). Show actual snapshot dates and distinguish grade changes from billability. Use a separate unavailable state when the read fails. Remove internal review numbers from partner explanations (VM:518,545,549).

### Staff Utilization and drills

* **MAJOR.** A person with 150 hours entirely in admin over four weeks is High utilization with 0% Billable. The dictionary describes Normal as a healthy billable workload although utilization counts all work (Staff:341–347,378–382, `Definitions.StaffUtilization.cs:113–118,135–143`). Label capacity separately from billable share. `AskService.cs:1020` directs utilization questions to a different last-12-week billable ratio (`EmployeeUtilizationTool.cs:45–68,80–83`, Employees:187–204). Align dates, eligibility and names. “This Week” is rolling seven days (`StaffUtilizationWindow.xaml:200`, Period:50).
* **MINOR.** One real job and one vacation code can produce “Projects 1” and a footer counting two projects. A null utilization gives an empty caption (Hours:69–96,114–128, Staff:272). Say “jobs and overhead codes” and show the status. The OT drill includes special overtime while its formula omits it (Hours:113,173–174, Weeks:81, `StaffHoursDetailWindow.xaml:157–162,235–240`, `Definitions.StaffUtilization.cs:172–177`). The trend still includes leave (Staff:341–354). Spell that out or use worked hours consistently.

### Partner Financials

* **MAJOR.** A job billed only last December can appear in a March comparison with every visible figure blank or zero yet increase this year's project count. The membership test uses the full prior year while dollars use matched months (Partner:123,573–584, `Definitions.BillingManager.cs:16,29–34`). Label the count as two-year activity or show the applicable prior months. Disambiguate duplicate labels on grids and growth bars just as on history segments (Partner:559,584,620,636–652, Partner view:205–215,265–268,309–312).
* **MAJOR.** A +500 partner and a −200 partner make a 500-high stack with a net 300 tooltip. Credit-only months have no segment. Sparklines still plot future unbilled months as zero (Partner:492,573,582,656–675, Partner view:233,285,329,429–451, `BillingManagerConverters.cs:18–30`). Identify positive-only stacks and net credits visibly, or draw credits below zero. End the current sparkline at the last billed month.
* **MINOR.** Before June the dictionary says no arrow, but the grid prints `->`, also the flat signal. The formula omits the ±5% band. A prior −100 and current +100 gives +200 alongside −200% (Partner:191–200,268–281, Partner view:237,361–365, `Definitions.BillingManager.cs:85–86`). Show insufficient history and suppress percentage growth on nonpositive bases. Label the one rate and window on each comparison as in section 4.

### Not checked

No builds, tests, rendering, app runs, network, SQL, Deltek, other PCs or shares. No live counts, actual grade changes, deployed migration, approved identities, measured reliability, timing of callbacks, rendered automation peers, skip counts or PDF files were verified. The brief's seven-person rollout is intent. `App.config:120` lists three explicit members, which does not establish effective access. Provisioning belongs to Part 2. No separate Analytics, Staff or Partner export was identified in the reviewed window handlers beyond the grade sheet (Window:138–211, Staff:67–118, `PartnerFinancialsView.xaml.cs:11–20`).

These are **unexecuted** read-only checks. Run each against its indicated database only. They measure exposure to the code paths. Approval decisions and predictive validity require separate evidence.

**KorTransmittals** · Check the list before reading it, then inspect destinations and snapshot gaps (`EmployeeIdentityLinkStore.cs:31–40`, `EmployeeScoreSnapshotStore.cs:91–95`). Compare current IDs to the Deltek roster separately. A human approval record is needed to establish intent.

```sql
SELECT OBJECT_ID(N'dbo.EmployeeIdentityLink', N'U') AS LinkTable;
IF OBJECT_ID(N'dbo.EmployeeIdentityLink', N'U') IS NOT NULL
    SELECT a.OldEmployeeId, a.CurrentEmployeeId, a.ApprovedBy, a.ApprovedAtUtc,
           b.CurrentEmployeeId AS NextId
    FROM dbo.EmployeeIdentityLink a
    LEFT JOIN dbo.EmployeeIdentityLink b ON b.OldEmployeeId = a.CurrentEmployeeId;
SELECT EmployeeId, SnapshotDate, ProductivityScore,
       LAG(SnapshotDate) OVER (PARTITION BY EmployeeId ORDER BY SnapshotDate) AS PriorDate
FROM dbo.EmployeeScoreSnapshots;
```

**Deltek** · Check company multiplicity, missing or inactive status, rates, future dates and old time on jobs with current hours (Employees:48–90,237–246,295–301, Projects:102–119). For exact grade impact, replay both implementations on the same frozen inputs with the same approved links and compare by canonical ID, role and grade. A stored score alone cannot identify the model version.

```sql
WITH roster AS (
    SELECT Employee, COUNT(*) AS Companies,
           MAX(CASE WHEN UPPER(Status) = 'A' THEN 1 ELSE 0 END) AS Active,
           MAX(ProvCostRate) AS MaxRate
    FROM dbo.EMCompany GROUP BY Employee
)
SELECT t.Employee, r.Companies, r.Active, r.MaxRate,
       SUM(CASE WHEN t.TransDate >= DATEADD(day,1,CAST(GETDATE() AS date))
                THEN 1 ELSE 0 END) AS FutureLines
FROM dbo.tkDetail t LEFT JOIN roster r ON r.Employee = t.Employee
WHERE COALESCE(t.LineItemApprovalStatus,'') <> 'R'
GROUP BY t.Employee, r.Companies, r.Active, r.MaxRate
HAVING COALESCE(r.Companies,0) <> 1 OR COALESCE(r.Active,0) = 0
    OR COALESCE(r.MaxRate,0) <= 0 OR MAX(t.TransDate) >= DATEADD(day,1,CAST(GETDATE() AS date));

SELECT WBS1, MIN(TransDate) AS FirstTime, MAX(TransDate) AS LastTime
FROM dbo.tkDetail
WHERE COALESCE(LineItemApprovalStatus,'') <> 'R'
  AND TransDate < DATEADD(day,1,CAST(GETDATE() AS date))
GROUP BY WBS1
HAVING MIN(TransDate) < DATEADD(month,-24,CAST(GETDATE() AS date))
   AND MAX(TransDate) >= DATEADD(month,-24,CAST(GETDATE() AS date));
```

**Deltek** · Check duplicate project candidates, hourly-only peers and mixed overdue invoice signs (Projects:125–139,171–186, `FinancialsService.cs:1884–1919`). The second query finds candidate fees before the 50-hour and matching filters.

```sql
SELECT WBS1, COUNT(*) AS CandidateRows FROM dbo.PR
WHERE LTRIM(RTRIM(COALESCE(WBS2,''))) = ''
GROUP BY WBS1 HAVING COUNT(*) > 1;

SELECT p.WBS1, SUM(CASE WHEN s.BilledFee <> 0 THEN s.BilledFee ELSE COALESCE(s.Revenue,0) END) AS Hourly
FROM dbo.PR p JOIN dbo.PR d ON d.WBS1 = p.WBS1
JOIN dbo.PRSummaryMain s ON s.WBS1 = d.WBS1 AND s.WBS2 = d.WBS2 AND s.WBS3 = d.WBS3
WHERE COALESCE(p.WBS2,'') = '' AND COALESCE(p.WBS3,'') = '' AND p.Fee = 0
  AND UPPER(LTRIM(RTRIM(p.Status))) NOT IN ('A','ACTIVE')
  AND d.Fee = 0 AND d.WBS2 <> '' AND d.WBS3 <> ''
GROUP BY p.WBS1
HAVING SUM(CASE WHEN s.BilledFee <> 0 THEN s.BilledFee ELSE COALESCE(s.Revenue,0) END) > 0;

WITH aged AS (
    SELECT WBS1, Invoice, SUM(InvBalanceSourceCurrency) AS Balance
    FROM dbo.AR
    WHERE DATEDIFF(day,COALESCE(DueDate,InvoiceDate),CAST(GETDATE() AS date)) > 90
      AND ABS(InvBalanceSourceCurrency) > 0.004
    GROUP BY WBS1, Invoice
)
SELECT WBS1, SUM(Balance) AS NetAged,
       SUM(CASE WHEN Balance > 0 THEN Balance ELSE 0 END) AS DebitAged
FROM aged GROUP BY WBS1 HAVING MIN(Balance) < 0 AND MAX(Balance) > 0;
```

**Deltek** · Which reclassifications vanish from the Staff calendar? This matches the calendar's one-year window, assuming one PR master per job (Calendar:41–43,76–91,110–111, `LaborCodes.cs:18–19`).

```sql
WITH entries AS (
    SELECT Employee, TransDate, WBS1, LaborCode,
           COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0) AS HoursWorked
    FROM dbo.tkDetail
    WHERE TransDate >= DATEADD(day,-364,CAST(GETDATE() AS date))
      AND TransDate < DATEADD(day,1,CAST(GETDATE() AS date))
      AND COALESCE(LineItemApprovalStatus,'') <> 'R'
      AND WBS1 NOT LIKE '[A-Z]%' AND WBS1 NOT LIKE '9[A-Z]%' AND WBS1 NOT LIKE '99%'
)
SELECT Employee, TransDate, WBS1, SUM(HoursWorked) AS TotalHours,
       SUM(CASE WHEN LaborCode NOT IN (70,80) THEN HoursWorked ELSE 0 END) AS Billable
FROM entries GROUP BY Employee, TransDate, WBS1
HAVING ABS(SUM(HoursWorked)) < 0.005
   AND ABS(SUM(CASE WHEN LaborCode NOT IN (70,80) THEN HoursWorked ELSE 0 END)) >= 0.005;
```

**Deltek** · When is there no current billing to compare, and which months contain partner credits? This uses the default account prefixes and the pinned 2026 rate. Substitute the effective settings for a different deployment or year. With prior-year data alone the first result column is null. With neither year present there are no rows (`BilledFinancialsService.cs:39–46,182–207,734–751`, Partner:515–517,644–658,720–728, `App.config:60,64`).

```sql
DECLARE @yr int = 2026, @fx decimal(12,6) = 1.378457;
WITH jobs AS (
    SELECT l.Period, COALESCE(p.Principal,'') AS PartnerId, l.WBS1,
           CASE WHEN UPPER(LTRIM(RTRIM(p.Org))) = 'USA' THEN @fx ELSE 1 END AS Rate,
           SUM(-l.Amount) AS Amount
    FROM dbo.LedgerAR l LEFT JOIN dbo.PR p ON p.WBS1 = l.WBS1
         AND LTRIM(RTRIM(COALESCE(p.WBS2,''))) = ''
         AND LTRIM(RTRIM(COALESCE(p.WBS3,''))) = ''
    WHERE l.Period BETWEEN (@yr-1)*100+1 AND @yr*100+12 AND l.TransType = 'IN'
      AND LEFT(LTRIM(RTRIM(l.Account)),4) IN ('4001','4003','4210','4220','4240')
    GROUP BY l.Period, COALESCE(p.Principal,''), l.WBS1,
             CASE WHEN UPPER(LTRIM(RTRIM(p.Org))) = 'USA' THEN @fx ELSE 1 END
), partners AS (
    SELECT Period, PartnerId, SUM(Amount*Rate) AS NetCad
    FROM jobs GROUP BY Period, PartnerId
)
SELECT (SELECT MAX(Period) FROM jobs WHERE Period >= @yr*100+1 AND ABS(Amount)>0.004)
           AS LastCurrentPeriod,
       Period, SUM(NetCad) AS NetCad, SUM(CASE WHEN NetCad>0 THEN NetCad ELSE 0 END) AS PositiveCad,
       SUM(CASE WHEN NetCad<0 THEN NetCad ELSE 0 END) AS CreditsCad
FROM partners GROUP BY Period ORDER BY Period;
```
