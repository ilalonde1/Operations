# Financials second review - lead's ledger, part 2 (Overview, Clients, Forecast, detail, Collections), 21 Dec 2026

Source: CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-RESPONSE-2.md. A read-only helper checked every claim against dd893fd0. Its verdicts are
claims until the worker who fixes an item has read the code. CLEANUP items wait until after V42 (Ian, #157880).

**Scope:** I read HEAD dd893fd0. Sections 4 and 5 hold 9 and 11 rows, not the 11 and 12 you gave. Repeats across blocks are counted once. Likelihoods are my judgement; I read no live data.

`% Billed` has the same posted-only fault in both PM Tools exports and both Financials worksheets.

## 1. WRONG + TRUE, most harmful first in each file
Each fix touches only the group's file unless another is named.

**PMTools/PmToolsExportService.cs**
- R7a/D09 | :37, :43, :206 (`p.PercentBilled, p.PercentBilledText`) | Sheet says 40%, screen 60%; the same row's Unbilled includes unposted | common | use the `...WithUnposted` members
- R7b (Ian) | :68, :219 (`project.BilledPerHours`) | Billed/Hrs is posted-only | common | `BilledPerHoursWithUnposted`

**PMTools/PmProjectRow.cs**
- R7c | :278-280 (`FeePerHours = p.FeePerHours`, but :257 has `* fx`) | USA job: fee in CAD, per-hour in USD, on screen and in the export | occasional | multiply all three by `fx`

**FinancialsWindow.xaml.cs**
- D09 | :390, :425 (`r.PercentBilled`) | Both worksheets write 40% where the grid shows 60% | common | `PercentBilledWithUnposted`
- R4f | :77 tests only the VM values | Type "abc" as a rate: Recalculate silently uses the old number | rare | check `Validation.GetHasError`, as CollectionsCaseWindow does; + FinancialsWindow.xaml (names)
- R4c | :87-90 set shared options before the load | After a failed Recalculate, old budgets stay but project detail uses the new target | rare | restore the old values on failure; + FinancialsViewModel.cs (report success)
- R2b-d | :234-239 (`win.Show()`) | A case saved from the Collections window leaves the Clients AR split old | occasional | refresh on that window's close if a case was saved; + CollectionsWindow.xaml.cs

**FinancialsViewModel.cs**
- S5 Forecast | :340 (`lastActualMonth.AddMonths(i)`); XAML:2426 "next 3 calendar months" | Posted through September, viewed in December: "Next 3" is Oct-Dec | common | show the month span on the tile; + FinancialsWindow.xaml, Definitions.Core.cs
- R5d | :105 (`c.LifetimeBilled`) | Clients "Billed" headline omits pending billing that each client's detail includes | common | sum `LifetimeBilledWithUnposted`
- D08 | :943 (`riskExposureFee += r.Fee`) | Critical CAD 100 + USD 100 shows 200, headline 236 | occasional | apply `LastSnapshot.UsdToCadRate` for USA rows
- R14a | :1056 (`unbilled posted`) | AI is told an all-in percentage is posted-only | common | fix the words
- R14b | :1058 (`Active Portfolio:`) | AI is told the default hot list is the active portfolio | common | use `ShownScopeLabel`
- R14d | :1106 (`Fee: ${r.TotalFee}`) | AI gets unlabelled USD beside CAD totals | occasional | append the currency
- R5a | :100 (`ClientRows.Count`) | AR-only debtors (0 projects) count as clients and lower repeat % | occasional | count `ProjectCount > 0`
- R3g | :754 sets the time, notified only at :816 | New rows under the old "Last refreshed"; new scope highlighted over old rows. "Loading..." shows | common, brief | notify at :754; leave the highlight
- R3a | :451 (null scope becomes Watchlist) | First load fails with All active picked: Summary reads "Watchlist 0 projects" over loaded data | rare | fall back to `TrendScope`; set the count from the result

**FinancialsWindow.xaml**
- S5 | :2371 "New wins beyond this aren't included in the forecast" | Contradicts :2267, :2430 and the code | common | reword
- S5 | :426, :2240 list backlog as a forecast input | It is not used | common | reword; + Definitions.Core.cs:173
- S5 | :2307 "Excludes the current in-progress month" | Only a below-40% test exists | occasional | reuse the Core.cs:175 wording
- R13h | :303 "fee ±50%" | Code uses ±15%, then ±30% | occasional | use the shared definition; + OverviewBarAndAnalyticsNameTests.cs:159
- S5 | :309 "58%/42% split. Target = portfolio median" | Split follows the editable rates; target is a setting | occasional | reword; + same test, :161
- D18 | :1353, :1483 "peer-based median or formula fallback" | Default is target rate for every job | common | reuse the :1148 text
- R4g | :545, :558 (`IsTargetRateBudgetMode`) | Pill changes before Recalculate | occasional | bind `IsAppliedTargetRateBudget`
- R4b | Clients and Forecast tiles have no loaded gate (:1571, :2201) | $0 and 0 clients before, or after a failed, first load | occasional | reuse `TotalsVisibility` and `DataStateMessage`
- R6f | :1679 binds the raw 90+ amount | "90+: $0" beneath "unknown" | occasional (lookup down) | add the missing Display property; + FinancialsViewModel.cs
- R13e | :2564 fixed tooltip | Negative bar shows no amount though :2501 promises it | rare | add Revenue
- S5 | :1590 "every project ever invoiced" | Never-invoiced jobs are included | common, minor | reword

**DeliveryConfidenceCalculator.cs (D07)**
- D07a | :37-38 (`hoursBudgeted <= 0.0 ? 0.0`) | No fee, 20 eng hours: "Watch, engineering hours running low (-20 left)", 0% used | occasional | add a no-budget result before the gap test
- D07b | same | No fee, drafting-only or no hours: green "On track", counted healthy | occasional | same fix. DeliveryConfidenceCalculatorTests.cs:135 pins it. Ian must pick the label; excluding these jobs from counts also touches PortfolioHealthCounts.cs and FinancialsViewModel.cs

**ProjectFinancialDetailWindow.xaml.cs**
- R10a | :403 exact WBS3, but :298 sums the tasks | Phase shows 13 h, expands to 3 | occasional | carry the contributing WBS3 keys into both drill queries (:403, :502)
- R11b | :807 (`PercentHoursSpent > PercentBilledWithUnposted`) | "Burn Risk" beside "No active delivery risks detected" | common | require `DeliveryGapThreshold`
- R11a | :145-146 CAD target against native fee/hr | USD 150/h (CAD 204) flagged red under 185 | occasional | divide the target by FX for USA jobs
- R10e | :917 (`Fee > 0 ? Fee : Revenue`) | A -50 fixed credit shows $0 | rare | test `Fee != 0`
- R10f | :918 (`Hours > 0`) | Negative hours are blank but in the subtotal | rare | `!= 0`
- R10g | :341 clamps hourly | Fixed 1,000 + hourly -50 totals 1,000 | rare | add a note beside the total

**PartnerFinancialsViewModel.cs**
- D73 | :502 (`lastIdx >= 0 && ...`) | Each January before the first invoice: "All of 2027 compared with all of 2026", a full-year drop | occasional, next in about 2 weeks | drop `lastIdx >= 0`; guard `MonthAbbr[-1]` in :506

**Kor.Operations.Mcp/Alerts/Rules/Cash/ArAgingRule.cs**
- R8b | :62, :176 | Client's CAD and USD invoices summed and labelled one currency | occasional | group ClientAR by currency
- R8a | :133-134 (null becomes `0m`) | "original face value 0", blank currency | rare | keep null, say "not in the ledger"

**Collections views**
- S5 | CollectionsCaseViewModel.cs:102 | Failed name lookup leaves "(loading…)" for good | rare | show the client ID once loaded
- R8f | CollectionsCaseWindow.xaml:355; InvoicePickerRow.cs:43 (`original - outstanding`) | Credits and write-offs show as "Paid" | occasional | rename the column "Paid / credited"
- R2b-a | CollectionsViewModel.cs:233-239 | Failed filter leaves "Active only" ticked over All rows; the header is right | rare | restore the tick without reloading

**Definitions and MCP text**
- R15a | FinancialsWindow.xaml:1860, :1908, :1957 use project definitions | Text says time codes 10-60; code sums `PRSummaryMain.LaborCost` (FinancialsService.cs:1233) | common | add client entries beside `Client_PercentBilled`; + Definitions.Portfolio.cs
- R15b | Definitions.Portfolio.cs:133 "directly into positive Net Margin" | False with subconsultant cost: billed 300, labour 100, subs 50 gives -15 | occasional | add "before subconsultants"
- R15c | Definitions.Portfolio.cs:130, :149 "subconsultant cost" | It is all AP on the job | occasional | say so
- D18 | Definitions.PmTools.cs:73, :113; Definitions.Historical.cs:103, :114 | Peer-first wording under the target-rate default | common | reuse Core.cs:93
- D18 | HistoricalAnalyticsWindow.xaml:1378-1380, :1441 | "peer-based", ±50% | common | same
- D18 | HistoricalAnalyticsHelpWindow.xaml:92 | Says listed peers set the budget | common | add "in peer mode"
- Org-NULL | Definitions.BilledPnL.cs, Revenue and Expenses entries | Says TransDate and pr.Org; code uses Period and ledger Org, and omits blank Org | occasional | reword
- Org-NULL | BilledPnLTool.cs methodology | Does not state the blank-Org exclusion | occasional | one sentence
- D76 | FinancialMetricDefinitions.cs:284-285 "Net = Revenue − Expenses" | AI context omits Other Income | occasional | correct both notes, add Other Income
- S5 | Definitions.Executive.cs:116 `PRSummaryMain.Billed` | Code uses BilledFee, else Revenue | rare | correct
- Grades | EmployeePerformanceTool.cs:46, :121 "since 2020" | Model uses the last 24 months | common in AI answers | correct
- Grades | EmployeePerformanceTool.cs:58 calls the no-links overload | AI grade differs from the app for anyone with an approved earlier ID | occasional | pass the approved links; the MCP needs access to that table
- D18 | ProjectDetailTool.cs:130-131 "or peer-budget estimator" | MCP registers none | rare | delete

**Services**
- D18 | FinancialsService.cs:1886 (`pr.Fee > 0`) | Peer mode only: hourly-only closed jobs are peers in Analytics, not Overview | rare | filter on total fee after :1919
- R3c | ExecutiveSummaryService.cs:85-88 | Summary opened during the first load caches an empty trend, up to 5 min | rare | do not cache an empty trend

**Extra, not in Codex, not counted:**
- Fee/Hours help says inspection hours are included (FinancialsWindow.xaml:1155, Definitions.PmTools.cs:208-211). Code uses eng + draft (FinancialsService.cs:450).
- PmProjectRow.cs:120 says "Formula fallback (<3 peers found)" in target mode.

## 2. DATA
- D06a: does any tkDetail.LaborCode group into two spellings of one number ("10", "010")? If so, FinancialsService.cs:868 and :902 overwrite.
- D06b: hours and cost on codes outside 10-80, or null?
- R5c: open AR on WBS1s the Clients query excludes (letters, 9x, 99x) or with no master?
- R7e: jobs with a negative unposted invoice period, dropped by `> 0`?
- R9e: can MAX(Period) be a month-13 period?
- R10h: X headers whose fee differs from their tasks' sum?
- D73: LedgerAR rows whose Org differs from PR.Org?
- Org-NULL: non-PP rows with blank Org, and their amount?
- Grades: whole-project billing against 24-month hours. The code does this; is it what Ian wants?
- Hot list: does a change really sync in about 5 seconds?

## 3. Count
Blocks read: 38 of 38 (D 4, R 14, section 4 9, section 5 11). Claims read 134 of 134: **TRUE-WRONG 56, TRUE-CLEANUP 27, TRUE-EDGE 33, FALSE 8, DATA 10.**

**EDGE, and what limits it**
- R2b: a second case for a client is refused by the unique index (409); stale search results still name the right client.
- R3: only closing the window cancels the newest load; null-snapshot reuse is same-scope.
- R4: every Recalculate forces a reload; overlapping loads are cancelled; pending hot-list rows say so.
- R6 (6): seconds-apart reads, time-of-day dates, exact offsets, negative-only cases, 25-cent balances, two debtors on one invoice.
- R8: partial batch after a mid-read error; two unknown currencies.
- R9: history always returns 24 rows; zero pace, blank periods and duplicate blank-key masters are contrived.
- R10: NULL and blank WBS together; leading spaces in Category.
- R12: checked-in rates are well formed; the source name is unreadable only on a broken connection.
- R13 (4): needs under a year of ledger history, or months with none.
- D09, R14: millisecond races.
- S5: owner wording, a weak last month, undated timesheets, "paid or closed" note.

**CLEANUP**
- R2b: Cancel is blocked while loading.
- R3: a failed supplement stays cached.
- R4, R9: one failed side read rejects the load.
- R6-R10, R12, D18: duplicated SQL, factory, message and peer code.
- R9: gross and net backlog differ, but this is disclosed.
- R10: the unlisted line cannot expand; a fee-read failure is silent.
- R13: alias search and category.
- R14: unknown-split reason is missing; hot list is read first.
- D73: the final FX rate is not shown.
- S5: CAD, Legal $ and Days basis unlabelled; "cash visibility"; namesakes; "Technical Query".

## 4. FALSE
- R3f, second weekly grouping: gone; FinancialsViewModel.cs:1002 is `rows.TakeLast(12)`.
- R5b, owner policy not explicit: FinancialsService.cs:1259 "AR's most recent ClientID wins, fall back to PR.ClientID".
- R8e, locked rows inflate the count: CollectionsInvoicePicker.cs:44 `IsChecked = isMember`; Select All skips disabled rows.
- S5, grid 90+ should exclude legal cases: FinancialsWindow.xaml:2007 says "Open AR aged more than 90 days"; only the card says "(ACTIVE)".
- S5, age anchor not named: same line, "past due/invoice date".
- Access, D22, shared presenters: Codex reports a match, so there is no fault. App.config:120 lists the three names.

## 5. Not checked
- Live data, deployed table definitions, and the deployed MCP version.
- D22 scoring and the shared presenters: Codex's "matches" was not re-verified.
- HomeWindow tile code.
- Whether other tests pin the texts above, beyond the ones named.
- How often KOR phases carry hours on tasks (sets R10a's real frequency).
