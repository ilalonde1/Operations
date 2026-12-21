# Financials class check C1 - every drill-down adds up to the figure it opens from

Worker fin-c1 for the Operations lead (e5a06044), board row 10469 (parent 10464). Brief:
`C:\VIsual Studio Projects\Framework\lanes\2026-12-21\BRIEF-FIN-CLASS-C1-DRILL-SUMS.md`; common rules `_fin-class-common.txt`.
Branch fin-class-c1 at ac2c6e1e; old-code twin Operations-fin-c1-old at 8961314d.

## Progress (one line per step; times read off `date`)

- 21 Dec 10:46-10:48 step 1 read: brief, common rules, RESPONSE rows D43 D61 D63 D65 D72 D75 D76 D81 D84 D85 D86 D88, the five fix ledgers, the 7 existing tests named in the brief and Executive ReconciliationTests. 0 of ~12 drill entry points done. ~110 min to done.
- 21 Dec 10:48-10:52 step 2 enumerated the entry points in code: 4 detail windows (Window types named *Detail*/*Drill* in Financials+PMTools), 2 P&L double-click handlers (GlProfitLossView), 17 Executive (card, rows) pairs, 3 Partner grids + the 60-month chart, 2 Staff drills. 0 of 28 checked yet. ~85 min to done.
- 21 Dec 10:52-11:01 step 3 wrote ClassChecks/DrillSumsToParentTests.cs (offline 14 facts + live class of 3); new: 17 of 17 green (live ones no-op without the variable); old (copy, one adapter line x2): 9 failed of 17, RED on D72 D81 D85 D61 D63 D65. 26 of 28 entry points checked offline or live-ready. ~45 min to done.
- 21 Dec 11:01-11:10 step 4 live runs (5, read-only): Billed 141 lines and D84 green; GL found NEW INSTANCE N1 (all-orgs drill), held as a known-failure list; Financials fast suite 380 of 380. Counts corrected from step 2: 20 Executive pairs (asserted by the test), 34 drills in all, 32 of 34 checked. ~5 min to done.

## The check

`Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/ClassChecks/DrillSumsToParentTests.cs`: offline class
`DrillSumsToParentTests` (14 facts) and live class `DrillSumsToParentLiveTests` (3 facts, `[Trait("Kind","Live")]`,
`KOR_FINANCIALS_RENDER_LIVE=1`, per-test CancellationTokenSource timeout, read-only through the app's services).

Relations (NOT ALL ARE SUMS): **Sum** - rows add up to the figure, to the cent, in the figure's currency; **Count** - as
many rows as the figure says; **Members** - the burn alert lists the one project that fires it (D65); **Share** - each
share's base is the grid's own total (D85, D88; not a sum); **Period** - the drill reads the parent's period (D43 staff
drills; D84 Billed reconciliation, live; not a sum); **Disclosed** - rows and figure are at different as-of dates by
design (Executive cash history, AR trend rows): only that the card says so is checked.

Compares (through production code): Executive AR / AR over 60 (tile and alert) / backlog / billings / cash accounts /
utilization hours / revenue and billing trend rows against their figures; GL P&L section and grand-total drill
(GlProfitLossView.BuildContributorRows over GlProfitLossService's own AddSectionTotals/AddGrandTotals); each Partner
header against its expanded projects in all three grids (total, last two months, YoY, each month); each Partner chart
month against the source rows; discipline and team shares; the fee breakdown's hourly rows and hours; the staff drills'
window and week bucketing. LIVE: every Billed and GL P&L line against its month drill for the last closed month, all orgs
and CAD / USA / BCC; the Billed reconciliation's months.

Does NOT compare: the Deltek SQL behind the Executive figures and their detail lists (a second read can drift; the
synthetic data feeds both from one input); the fee breakdown's tie to the Overview row (window reads Deltek; only its own
hourly total and the hours are checked); the staff drills' SQL and the project share base `_staff.PeriodHrs` (read in
code); the card view models and MetricDetailVm (read in code: ExecutiveSummaryViewModel.cs:460-470, 512-513, 592-596 pass
the lists through unchanged); the intermediate P&L "period breakdown" windows (built from the clicked row's own cells,
GlProfitLossView.xaml.cs:378-386, 595-612: read in code); flipped-sign GL, other GL tables, months other than the last
closed one; WPF rendering.

Same-class faults it would NOT catch: a second Deltek read for an Executive drill filtering differently from the figure's
read; a USD row converted at another rate in the Partner chart than in the grid (chart fixture is CAD only); a drill that
agrees in the last closed month and not in an older (re-posted) one; a drill opened from a control outside the
enumeration (not a *Detail*/*Drill* window, a GlProfitLossView double-click, an Executive card or a Partner grid - e.g. a
new double-click in HistoricalAnalyticsWindow).

D76 (not built yet): the live P&L invariant compares each line with its drill through the same service, so it holds
under either Other Income sign as long as the parent and the drill flip together; the lead's D76 change must keep it green.

## Members enumerated (from the code; a new one fails the list tests)

- Detail windows: Window types in Kor.Operations.Financials / Kor.Operations.PMTools named *Detail* or *Drill* = 4
  (MetricDetailWindow, ProjectFinancialDetailWindow, StaffHoursDetailWindow, ProjectWeekDrillDownWindow).
- P&L: GlProfitLossView *_MouseDoubleClick = 2 handlers, 5 drills (Billed line->periods, Billed month->transactions,
  GL total->contributors, GL line->periods, GL month->transactions).
- Executive: (card, list) pairs ExecutiveSummaryService.Build fills for a fixture that fills them all = 20; MetricDetailVm
  *Rows parameters = the 12 lists the cards carry (asserted equal both ways).
- Partner: grids of PartnerFinancialsFlatRow = 3 (Combined, CAD, USD) + the 60-month chart.
- Project detail (from the Overview row): discipline shares, team shares, fee breakdown = 3.
- Staff: StaffHoursDetail (weeks + projects), ProjectWeekDrillDown = 2.
Total 34 drills; 32 of 34 checked (offline or live). Not checked by a test: the 2 intermediate P&L "period breakdown"
lists (rows are the clicked row's own cells; read in code).
- Not enumerated because hidden: the WIP tile (`HideUnbilledEarned = true`, ExecutiveSummaryService.cs:38) builds no list;
  if it is shown, `EveryExecutiveDetailList_IsInTheTable` fails until its list is given a relation.

Offline (14 facts): Executive 20 pairs, GL totals, Partner headers and chart, D85, D88, D86, D43 x2 + the 4 list tests.
Live (3 facts): Billed month drill, GL month drill, D84 reconciliation months. Not covered: see "Does NOT compare".

## RED on the old code (8961314d; the same file copied in; the only difference, an old-code adapter, is 2 lines:
`LiveReport.RequireSample(..)` -> `Assert.True(checkedLines >= 5, ..)` because LiveReport (D97) is not in the old code)

21 Dec 11:01: `Failed!  - Failed: 9, Passed: 8, Skipped: 0, Total: 17`. Behavioural reds, each naming its finding:
- `D72 Apr 23: chart 0.00, source rows 300.00` ... `D72 Mar 26: chart 1,400.00, source rows 700.00` (5 chart months);
  `CombinedRows 'Pat Smith' month 1: header 100.00, projects 0.00` (net-zero project dropped; 4 partner drills)
- `D81 GrandTotal 'Summary / Total Revenue': figure 1,520.00, drill rows 1,020.00` (3 of 9 GL total drills)
- `D85 ... Eng: 60.0% shown, 50.0% of the grid's 120.0 h` (3 shares)
- `Alert|AR > 60 Days|ArOutstandingRows [Sum] D61: figure 70.00, rows 100.00`
- `Trend|Revenue (Earned) (latest 1 / 3 periods)|TrendPayerRows [Sum] D63: figure 20,130.00, rows 20,080.00 invoiced`
- `Alert|Billing Lagging Burn|BudgetBurnRows [Members] D65: the alert fired on the portfolio of P001 alone but lists 0 rows`
- Disclosed (text only): D59 cash history, D63 AR trend rows not said.
By absence of the shared rule (old code computes inline / in Deltek; NOT a behavioural red): D43 x2 (no PeriodEnd, no
ByWeek), D86 (no ClassifyFeeElements), D88 (no TeamShares). The live half was not run on the old code.
Old worktree left clean (`git status --short` 0 lines, 11:01).

## GREEN on the new code (fin-class-c1 at ac2c6e1e + this file)

- 21 Dec 10:57 offline: `Passed! - Failed: 0, Passed: 17, Total: 17` (live 3 no-op without the variable).
- 21 Dec 11:09 live, KOR_FINANCIALS_RENDER_LIVE=1, read-only: 3 of 3 passed. `LIVE Billed P&L 202611, 4 org choices: 141
  lines drilled, 0 do not add up`; `LIVE Billed reconciliation for 202609-202611: 202609-202611`; `LIVE GL P&L table 1500 -
  Income Statement Grouped Expenses, 4 org choices: 37 lines drilled, 9 do not add up` - all 9 are N1 below (listed as
  KNOWN, not failed on); CAD / USA at 202611 and BCC at 202204 (its latest GL month) all add up.
- 21 Dec 11:10 `FullyQualifiedName~Financials&Speed!=Slow`: `Passed! - Failed: 0, Passed: 380, Total: 380`.

## NEW INSTANCES (found on the new code; not fixed here - the lead fixes on row 10464)

**N1 - GL P&L month drill, all orgs, does not add up to the line.** GlProfitLossService.cs:809 (`whereOrg` is empty when no
org is chosen) and 832-848 (the drill reads LedgerAR/AP/EX/Misc with no org test), against the line from GLSummary
(LoadAmountsByGroupAndPeriod, 687-759). Live 21 Dec 11:08, table 1500, period 202611, 9 all-org lines (of 37 lines checked over the 4 org choices; the all-org count alone was not printed)
there; for every one the three single-org drills (CAD + USA + BCC) add up to the line exactly and the all-orgs drill is
larger, e.g. `Salaries & Benefits (group 41): line 154,749.95, drill 309,499.90 [AP 309,499.90; CAD+USA+BCC drills
154,749.95]`, `Rental (group 39): line 35,946.09, drill 73,689.48`, `Office (group 37): line 5,972.74, drill 8,902.14 [AR
-24,020.66, Misc 23,833.66, ...]`. So the all-orgs drill takes ledger rows whose Org is none of CAD / USA / BCC (which
Org value: NOT CHECKED - the drill row has no Org column). Failing assert, when the filter is removed:
`N of 37 GL P&L lines do not equal their month drill (D81 class)`. Held visible as a known-failure list in
`LiveGlPnl_EveryLineEqualsItsMonthDrill` (all-orgs failures printed as `KNOWN NEW INSTANCE N1 (row 10464)`; any
single-org failure still fails). New instances: 1.

Also seen, not a drill fault (for the lead): with a one-month read of 202611 the GL service refused with "GL is posted
through 2022-06" (11:01) while the five-year read reports MaxPostedPeriod 202612 for all orgs / CAD / USA and 202206 for
BCC (11:07); the hint names the BCC-like maximum. Not investigated.

## Searches made (before any new type or helper)

- `grep -rn "MouseDoubleClick|DoubleClick|Drill"` in Kor.Operations.App/Financials, /PMTools and Kor.Operations.Business:
  94 lines in 18 files; the drill openers are GlProfitLossView (2 handlers + ShowDrilldownWindow), ExecutiveSummaryView (3
  card clicks -> MetricDetailWindow), FinancialsWindow and MetricDetailWindow (-> ProjectFinancialDetailWindow),
  StaffUtilizationWindow -> StaffHoursDetailWindow -> ProjectWeekDrillDownWindow (`grep "new \w+Window("`: 5 openers).
- Existing fixtures reused, not copied: SyntheticDeltekData.Default (+ `with`), the ExecutiveSummaryService.Build entry
  ExecutiveSummaryTestSupport wraps (called directly because the support passes `trend: null`), InspectionsWindowRenderTests
  .BuiltAppServices and LiveReport.RequireSample for the live half, the GL service's own DefaultIncome/ExpenseGroupTypes,
  AddSectionTotals, AddGrandTotals and the presenter's PickBestDefaultTable (by reflection). No new helper type.
- Existing point tests (ReconciliationTests, ExecutiveAuditW4Tests D61/D63/D65, ProjectDetailAuditFixesTests D85/D86/D88,
  PartnerFinancialsAuditFixesTests D72, StaffHoursDrillAuditFixesTests D43, PnlAuditW4Tests D84, BilledDrillCurrencyTests
  D75) left as they are: the class check walks every member and reaches members the fixes added by reflection so the
  same file compiles on the old code; the D86 / D72 / D85 inputs are the same shapes as those tests' (Codex's examples).
- `grep -rliE "sum.?of.?rows|SumOfRows|adds? up|drill.*(sum|total)|reconcil"` over the test project (11:11): 8 files;
  the drill-sum ones are ReconciliationTests (7 point facts on Executive tiles), PnlAuditW4Tests, StaffHoursDrillAuditFixesTests;
  LoaderIntegrationTests reconciles a loader to a deck, not a drill. No enumerating check existed.

DONE 21 Dec 2026 11:11: DrillSumsToParentTests (class check C1, every drill-down adds up to the figure it opens from); 32 of 34 drill members checked (offline 14 facts over 4 detail windows, 20 Executive card lists, GL totals, 3 Partner grids + chart, D85 D86 D88 D43; live 3 facts: Billed and GL month drills, D84); red on old: D72 (chart month 0.00 vs source 300.00), D81, D85, D61, D63, D65; green on new 17 of 17 (live 3 of 3 with KOR_FINANCIALS_RENDER_LIVE=1; Financials fast suite 380 of 380); new instances 1 (N1: all-orgs GL month drill, GlProfitLossService.cs:809, held as a known-failure list for row 10464); commits ab692542..(this ledger commit), not pushed.
