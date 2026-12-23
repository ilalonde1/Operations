# KOR Financials: the secondary figures, one by one (board row 10574)

22 December 2026. Base: branch `fin-r23-assume` at 893b589d.

## What this is

Row 10574 names 14 groups of smaller figures: details behind a total, averages, dates and lists. On 22 December they were
compared with live Deltek for the first time: 319 comparisons, all now in the standing comparison
(`docs/KOR-Financials-Deltek-Proof-2026-12-21.md`, "The secondary figures"). That list of figures was made by eye, so a figure
could have been missed. This document replaces the list made by eye with one made from the program: every figure the 14
groups' screens show, each beside the comparison that proves it, or marked NOT COMPARED.

## How the list was made

- Every `{Binding ...}` that puts something on the screen was taken from the screen files, with its file and line
  (attributes Text, Binding, Header, Content, ToolTip, Value, Points, and the parts of a multi-part rule): 1,039 of them in 13
  files. 190 of the 1,039 are on parts of those files outside the 14 groups (the Executive Summary's main tiles, the P&L
  tables, the Staff Utilization grid, the partner grids, and the Fee Bands, Construction Type and YoY Trend tabs of
  Analytics). Those parts are the headline screens of the KPI dictionary, which the release block holds already; they were not walked here.
- Figures a screen makes in code, with no binding to name them, were added by reading the code: the lines of the Analytics
  details panels, the subtotals of the project page, the P&L drill lists and three status lines. 85 items.
- Each item was matched to the app side of the proof (`AppFigures*.cs`): the property the proof reads, and the group it is
  filed under in `proof-groups.txt`.

Four outcomes:

| Outcome | Meaning |
|---|---|
| Compared | The proof reads this property, or the number this text formats, and compares it with Deltek in the group named. |
| Made from compared figures | The screen itself makes the item from figures that are each compared: two shares joined in one text, a count of the rows listed under it, a colour set from a compared figure and a fixed limit, a figure the page repeats from the job's row. The item itself is not read by the proof. Counted apart, not as compared. |
| NOT COMPARED | A figure with no comparison at the base (893b589d). Part (b) below says what was done with each. |
| Not a figure | Words, a switch, a search box, the row's key (a job number, a month, a name that the comparison is keyed on), a notice about the read. Listed so that the walk can be checked; not counted. |

A figure counted here is one binding or one made-in-code item of one screen, whatever the number of rows it has. So these
counts are not the 319: one comparison group often serves several screen items, and several groups can serve one.

## What this list does not cover

- Whether the right label sits above a figure. The proof reads view models, not the XAML; this list ties each binding to its
  comparison by the property's name and was not checked by looking at the running screens.
- The workbooks, the emailed workload report, the printed review sheet and the inspections PDF, which are built from the same rows.
- A screen opened on a filter or a date range other than the one it opens on.
- The 190 bindings outside the 14 groups, and Collections and Compensation, which are paused and off the screens.
- A same-class fault it would miss: a figure drawn by a control this walk did not read as a binding (a chart drawn in code
  outside the files named, a converter that changes a figure on its way to the screen).

## X of Y, by group (at the base, before part (b))

| Group | Figures | Compared | Made from compared figures | Not compared | Not a figure (listed, not counted) |
|---|---:|---:|---:|---:|---:|
| Analytics, top cards | 15 | 14 | 1 | 0 | 13 |
| Analytics, project list and details | 61 | 55 | 6 | 0 | 4 |
| Analytics, PM and DM lists | 35 | 35 | 0 | 0 | 9 |
| Analytics, people | 39 | 34 | 4 | 1 | 7 |
| Overview | 74 | 57 | 10 | 7 | 20 |
| Overview, project page | 44 | 31 | 9 | 4 | 10 |
| Executive, detail tables | 68 | 49 | 17 | 2 | 20 |
| Clients | 51 | 45 | 2 | 4 | 11 |
| Revenue Forecast | 14 | 13 | 0 | 1 | 6 |
| P&L drill lists | 12 | 10 | 0 | 2 | 3 |
| Partner Financials, year over year | 13 | 13 | 0 | 0 | 7 |
| Staff Utilization, calendar and the weeks of one job | 26 | 19 | 6 | 1 | 9 |
| Workload Meeting | 62 | 51 | 8 | 3 | 50 |
| Inspections | 19 | 18 | 1 | 0 | 8 |
| **All 14** | **533** | **444** | **64** | **25** | **177** |

Compared: 444 of 533. Made on screen from compared figures: 64. Not compared at the base: 25.

## Part (b): the 25 items not compared at the base, and what was done with each

| Outcome | Items |
|---|---:|
| A comparison written on both sides and registered in `proof-groups.txt`. **Not yet run live** | 20 |
| Made from a figure now compared (the project page repeats the job row's two colours) | 2 |
| A stated reason, **for Ian to accept or refuse** (not among the 27 accepted) | 3 |
| Left with nothing | 0 |
| **All** | **25** |

So after this branch: 444 compared, 20 with a comparison that has not yet run live, 66 made on screen from compared figures,
3 on a stated reason, of 533. The 20 are not counted as proved: the live comparison could not start on this base, so their
first live run is the release gate's. A figure that differs there is a finding to read, not a fault of the gate.

The comparisons are in `AppFigures.Prove3.cs` (the app's side: the screens' own rows, view models and service calls) and
`Independent.Prove3.cs` (worked from the raw rows by the written rule), 22 groups. The reasons are in `ScreenFigureReasons.cs`,
filed by screen file and binding because these figures have no dictionary key.

| Binding or item | Where | Outcome | Comparison group added, or the reason |
|---|---|---|---|
| `WatchlistCountDisplay`, `AllActiveCountDisplay` | FinancialsWindow.xaml:223, 235 | Comparison added | `1 Overview / {scope} / scope buttons, jobs counted [n]` |
| `LaborCodeNote` | FinancialsWindow.xaml:511 | Comparison added | `1 Overview / {scope} / labour code warning, shown or not [n]`. Whether the warning shows is compared; the amounts it then names are not |
| `HealthStatus` | FinancialsWindow.xaml:950-959 | Comparison added | `1 Overview / {scope} / grid row colour, delivery risk [n]` |
| `MultiplierTier` | FinancialsWindow.xaml:1060-1078 | Comparison added | `1 Overview / {scope} / grid Multiplier colour [n]` |
| `MarginTier` | FinancialsWindow.xaml:1108-1158 | Comparison added | `1 Overview / {scope} / grid Margin colour [n]` |
| `MultiplierTier`, `MarginTier` | ProjectFinancialDetailWindow.xaml:290-375 | Made from compared | The page repeats the job row's two colours (xaml.cs:830-831), compared in the two groups above |
| `FxRateNote` | FinancialsWindow.xaml:505 | Reason, for Ian | It says in words which US dollar rate the Overview uses. Deltek does not hold the rate: it is a KOR setting, and the proof's own side reads KOR's rate tables itself |
| `CurrencyNote` | ProjectFinancialDetailWindow.xaml:211 | Reason, for Ian | It says in words the rate a US job's amounts were converted at. The same reason |
| the job's US dollars by year | ProjectFinancialDetailWindow.xaml.cs:52 | Comparison added | `1 Overview / project page / US dollars by year [$]` and `... in CAD [$]` |
| `FxSplitText` | MetricDetailWindow.xaml:52 | Comparison added | `2 Executive / {scope} / detail billings, US dollars by year [$]` and `... in CAD [$]` |
| `BudgetBurnSummaryText` | MetricDetailWindow.xaml:908 | Comparison added | `2 Executive / {scope} / detail budget burn line share [%1]` and `detail budget burn line [n]` |
| `ClientsLeftOutNote` | FinancialsWindow.xaml:1677 | Comparison added | `4 Clients / clients not listed [n]` (the clients, their projects, their active projects) |
| `ClientName`, `SelectedClient.ClientName` | FinancialsWindow.xaml:1837, 2103 | Comparison added | `4 Clients / grid Client name [n]` |
| `SelectedClientFxSplit` | FinancialsWindow.xaml:2106 | Comparison added | `4 Clients / client's US dollars by year [$]` and `... in CAD [$]` |
| `ForecastHistoryNote` | FinancialsWindow.xaml:2270 | Reason, for Ian | A notice about the read (the accounting calendar not read, a period on no month, no month with a client invoice). What it warns of is compared: the chart's months and amounts |
| drill list, Date | GlProfitLossService.cs:186 | Comparison added | `3 Billed P&L / {org} / drill latest date [n]`, `3 GL P&L / {org} / drill latest date [n]` |
| drill list, entries not yet posted | GlProfitLossService.cs:212 | Comparison added | `3 GL P&L / {org} / drill not yet posted, entries [n]` |
| `TotalHrs` of the weeks list | StaffHoursDetailWindow.xaml:250 | Comparison added | `8 Staff hours detail / 12 weeks / week Total [h]` |
| `ConfidenceLevel`, `DeliveryRisk` | WorkloadMeetingWindow.xaml:879-888, 1345-1377, 1361 | Comparison added | `8 Workload Meeting / {scope} / job Delivery Risk [n]` |
| `BudgetTooltip` | WorkloadMeetingWindow.xaml:1131, 1217 | Comparison added | `8 Workload Meeting / {scope} / job budget tooltip, how the budget was made [n]` |
| people details, the drafting share | HistoricalAnalyticsViewModel.cs:544 | Comparison added | `9 Analytics / Performance Summary / Draft share [r]` |

What the new comparisons do not cover, and a fault each would miss:

- The three sets of US dollars by year compare the years and their Canadian value, not the sentence the screen writes them in.
- The labour code warning is compared as shown or not shown, not the hours and cost it names when it shows.
- The colours are compared as the word behind them (Critical, AtRisk, Healthy, NoData), not the colour the XAML paints for the word.
- The budget tooltip is read as which of its three sentences it shows (made from similar jobs, by the target fee per hour, or by the formula) and held to the target fee per hour, which is right while that is the setting in force. The number of similar jobs a tooltip would name is not compared. If that
  setting changes, this comparison must change with it.
- A client's US dollars are read once for each listed client, one after another: one Deltek read per listed client in a live run (the Total Clients tile read 1,137 on 22 December, FinancialsService.cs:2067). How long that takes has not been measured; the live run prints the seconds of its part, "Clients, US dollars by year", and that part can be taken out on its own.

One comparison can be taken out without the others: delete its `Put` line on each side and its line in `proof-groups.txt`
(and in `Prove3OfflineTests.Added`).

## Part (c): is the all-period sum of account 1205 the account's balance?

**Yes, on the read of 22 December 2026, 22:10.** The Executive caption says the books hold an allowance for doubtful accounts
(`ExecutiveSummaryService.cs:82-84`). Both sides of the comparison add up Deltek's posted general ledger summary (GLSummary)
for account 1205 over every period: the app in `ExecutiveSummaryDeltekLoader.cs:330`, the proof's own side in
`Independent.Money.cs:146`, compared in the group `2 Executive / firm-wide / Allowance for doubtful accounts [$]`
(`proof-groups.txt:79`). Because both sides add the same rows, a match could not show whether that sum is the balance. The rows
themselves show it (`docs/fin-review-evidence/row10574-account-1205-2026-12-22.txt`, the 16,412 rows of that read):

- **The table carries the opening balances.** Period 201812 holds 70 balance sheet rows worth 94.3 million in absolute
  amount, and 38 equity accounts begin there: the books as they were loaded into Deltek. Account 1205 opens there at 250,000.
  Monthly entries follow from 201901. Before 201812 the whole table has 4 balance sheet rows, none on account 1205.
- **No period stands outside the months.** All 99 periods end in 01 to 12; there is no period 00 or 13, so no separate
  opening or year-end closing period is added twice or left out.
- **Account 1205 has 13 rows and no reversal pair.** Each December carries one adjustment (2018 to 2025), with three small
  entries in 2025. The running Canadian balance after the December 2025 entry is exactly 1,000,000.00: that entry
  (251,733.66) is the amount that brings the running sum to a round figure, so the accounting team's own entry treats the
  running sum as the balance. The US company holds 209,166.21 US dollars (two entries, December 2024 and December 2025).
- **The whole table adds up to 0.00**, as a ledger of balanced entries must.

So the figure in the caption is 1,000,000.00 Canadian dollars plus 209,166.21 US dollars at the US dollar rate in use, as of that
read. No figure moves and no code changed for this part.

What this does not show: that the accounting team's balance sheet reports the same figure (an entry made outside Deltek, or one
not yet posted, would not be in this table), and whether the allowance is enough. Both are for the accounting team.

## Every figure, by group, as at the base

### Analytics, top cards: 14 of 15 compared

| Binding or item | Where (file:line; T text, B grid column or trigger, V tooltip or value, M part of a rule, P points of a line) | Outcome | Proof group, or what it is |
|---|---|---|---|
| `Name` | HistoricalAnalyticsWindow.xaml:117V,123T | Not a figure | name and description of a saved view |
| `Description` | HistoricalAnalyticsWindow.xaml:124T | Not a figure | name and description of a saved view |
| `GradesUseEveryJobText` | HistoricalAnalyticsWindow.xaml:149T | Not a figure | words: a label, a notice or the wording of a rule |
| `Label` | HistoricalAnalyticsWindow.xaml:160C | Not a figure | a quick pick, the search box or a filter chip |
| `Tip` | HistoricalAnalyticsWindow.xaml:160T | Not a figure | a quick pick, the search box or a filter chip |
| `SearchText` | HistoricalAnalyticsWindow.xaml:183T | Not a figure | a quick pick, the search box or a filter chip |
| `Text` | HistoricalAnalyticsWindow.xaml:191B,251T | Not a figure | a quick pick, the search box or a filter chip |
| `FilterCountText` | HistoricalAnalyticsWindow.xaml:234T | Compared | 9 Analytics / project totals / Projects shown [n]; top cards / Projects loaded [n]; top cards / Projects shown with no open date [n] |
| `DefaultFilterNote` | HistoricalAnalyticsWindow.xaml:237T | Not a figure | words: a label, a notice or the wording of a rule |
| `DataStateMessage` | HistoricalAnalyticsWindow.xaml:276T | Not a figure | words: a label, a notice or the wording of a rule |
| `KpiCountLabel` | HistoricalAnalyticsWindow.xaml:286T | Not a figure | words: a label, a notice or the wording of a rule |
| `KpiCount` | HistoricalAnalyticsWindow.xaml:288T | Compared | 9 Analytics / project totals / Projects shown [n]; top cards / PMs shown [n]; top cards / DMs shown [n]; Performance Summary / Employees shown [n] |
| `KpiCountUnit` | HistoricalAnalyticsWindow.xaml:289T | Not a figure | words: a label, a notice or the wording of a rule |
| `TotalFee` | HistoricalAnalyticsWindow.xaml:290T | Compared | 9 Analytics / project totals / Total Fee [$] |
| `ShownSplitText` | HistoricalAnalyticsWindow.xaml:299T | Made from compared figures | two compared shares joined in one text: project totals / Eng share [r] and top cards / Draft share [r] |
| `P25FeePerHr` | HistoricalAnalyticsWindow.xaml:307T | Compared | 9 Analytics / top cards / Fee per hour, low [$] |
| `MedianFeePerHr` | HistoricalAnalyticsWindow.xaml:309T | Compared | 9 Analytics / project totals / Median fee per hour [$] |
| `P75FeePerHr` | HistoricalAnalyticsWindow.xaml:311T | Compared | 9 Analytics / top cards / Fee per hour, high [$] |
| `FeePerHrSample` | HistoricalAnalyticsWindow.xaml:313T | Compared | 9 Analytics / project totals / Median fee per hour, jobs in the sample [n] |
| `UnratedText` | HistoricalAnalyticsWindow.xaml:314T | Compared | 9 Analytics / top cards / Jobs left out of the rates [n] |
| `RateNote` | HistoricalAnalyticsWindow.xaml:314T | Not a figure | words: a label, a notice or the wording of a rule |
| `BudgetAccuracyCardTooltip` | HistoricalAnalyticsWindow.xaml:319T | Not a figure | words: a label, a notice or the wording of a rule |
| `BudgetAccuracyPct` | HistoricalAnalyticsWindow.xaml:324T | Compared | 9 Analytics / project totals / Budget accuracy, KOR method [r]; top cards / Closed jobs the accuracy is measured on [n] |
| `TypicalErrorText` | HistoricalAnalyticsWindow.xaml:327T | Compared | 9 Analytics / project totals / Typical error, KOR method [r] |
| `FirmBillablePct` | HistoricalAnalyticsWindow.xaml:338T | Compared | 9 Analytics / project totals / Firm billable % [r] |
| `TotalSubCost` | HistoricalAnalyticsWindow.xaml:342T | Compared | 9 Analytics / project totals / Total sub cost [$] |
| `TotalArOutstanding` | HistoricalAnalyticsWindow.xaml:346T | Compared | 9 Analytics / project totals / Total AR outstanding [$] |
| `ExcludedCount` | HistoricalAnalyticsWindow.xaml:357T | Compared | 9 Analytics / top cards / Projects hidden by filter [n] |

### Analytics, project list and details: 55 of 61 compared

| Binding or item | Where (file:line; T text, B grid column or trigger, V tooltip or value, M part of a rule, P points of a line) | Outcome | Proof group, or what it is |
|---|---|---|---|
| `SubPctOfFee` | HistoricalAnalyticsWindow.xaml:442M | Made from compared figures | a row colour the screen sets when a compared figure (every job, Sub % of fee [r]) is above a fixed 40% |
| `NetFeePerHr` | HistoricalAnalyticsWindow.xaml:451M | Compared | 9 Analytics / top cards / row marked Low earning rate [n]; top cards / Net fee per hour, limit of the red rows [$] |
| `DataContext.P25NetFeePerHr` | HistoricalAnalyticsWindow.xaml:452M | Compared | 9 Analytics / top cards / row marked Low earning rate [n]; top cards / Net fee per hour, limit of the red rows [$] |
| `HoursIncomplete` | HistoricalAnalyticsWindow.xaml:454M | Compared | 9 Analytics / top cards / row marked Low earning rate [n]; top cards / Net fee per hour, limit of the red rows [$] |
| `TotalEngDraft` | HistoricalAnalyticsWindow.xaml:455M | Compared | 9 Analytics / top cards / row marked Low earning rate [n]; top cards / Net fee per hour, limit of the red rows [$] |
| `Ar90Plus` | HistoricalAnalyticsWindow.xaml:463M | Made from compared figures | red text the screen sets when a compared figure (every job, AR 90+ [$]) is above 0 |
| `Wbs1` | HistoricalAnalyticsWindow.xaml:484B | Not a figure | the job number: the row's key in every comparison |
| `Name` | HistoricalAnalyticsWindow.xaml:489B,1237T,1526B | Compared | 9 Analytics / project totals / every job, Project Name [n] |
| `Pm` | HistoricalAnalyticsWindow.xaml:494B,1240T | Compared | 9 Analytics / project totals / every job, Project Manager [n] |
| `Phase` | HistoricalAnalyticsWindow.xaml:499B,1247T | Compared | 9 Analytics / project totals / every job, Phase [n] |
| `ConstructionType` | HistoricalAnalyticsWindow.xaml:504B,1257T | Compared | 9 Analytics / project totals / every job, Type [n] |
| `TotalFee` | HistoricalAnalyticsWindow.xaml:509B,1283T,1527B | Compared | 9 Analytics / project totals / every job, Total Fee [$] |
| `TotalCost` | HistoricalAnalyticsWindow.xaml:515B | Compared | 9 Analytics / project totals / every job, Cost [$] |
| `CostNote` | HistoricalAnalyticsWindow.xaml:521V | Made from compared figures | a tooltip of three compared figures: every job, Labour cost [$], Sub cost [$] and Cost, overhead part [$] |
| `Margin` | HistoricalAnalyticsWindow.xaml:525B | Compared | 9 Analytics / project totals / every job, Margin [$] |
| `IsMarginNegative` | HistoricalAnalyticsWindow.xaml:532B | Made from compared figures | red text when a compared figure (every job, Margin [$]) is below 0 |
| `PercentBilledWithUnposted` | HistoricalAnalyticsWindow.xaml:540B,1285T | Compared | 9 Analytics / project totals / every job, % Billed [r] |
| `EngPct` | HistoricalAnalyticsWindow.xaml:553B | Compared | 9 Analytics / project totals / every job, Eng share [r] |
| `FeePerHr` | HistoricalAnalyticsWindow.xaml:559B,1313T,1318M,1536B | Compared | 9 Analytics / project totals / every job, Fee per hour [$] |
| `DataContext.FeePerHrComparisonTooltip` | HistoricalAnalyticsWindow.xaml:561V,1312T | Compared | 9 Analytics / top cards / vs Fee per hour, median [$] |
| `HoursIncomplete` | HistoricalAnalyticsWindow.xaml:563B,569B | Made from compared figures | chooses the tooltip of a job left out of the rates; the count is compared (top cards / Jobs left out of the rates [n]) and such a job's rate is compared as none |
| `RateReason` | HistoricalAnalyticsWindow.xaml:563V,569V,1313T,1325T | Not a figure | words: a label, a notice or the wording of a rule |
| `NetFeePerHr` | HistoricalAnalyticsWindow.xaml:565B,1325T,1330M | Compared | 9 Analytics / project totals / every job, Net fee per hour [$] |
| `SubPctOfFee` | HistoricalAnalyticsWindow.xaml:571B,1299T,1304M | Compared | 9 Analytics / project totals / every job, Sub % of fee [r] |
| `DurationDisplay` | HistoricalAnalyticsWindow.xaml:577B,1253T | Compared | 9 Analytics / project totals / every job, Duration [r] |
| `Status` | HistoricalAnalyticsWindow.xaml:583B,1250T | Compared | 9 Analytics / project totals / every job, Status [n] |
| `Wbs1` | HistoricalAnalyticsWindow.xaml:1236T,1525B | Not a figure | the job number: the row's key (in the list of similar jobs: 9 Analytics / similar jobs / jobs listed [n]) |
| `DraftingManager` | HistoricalAnalyticsWindow.xaml:1244T | Compared | 9 Analytics / project totals / every job, Drafting Manager [n] |
| `ProjectCategory` | HistoricalAnalyticsWindow.xaml:1260T | Compared | 9 Analytics / project totals / every job, Category [n] |
| `DraftingType` | HistoricalAnalyticsWindow.xaml:1263T | Compared | 9 Analytics / project totals / every job, Drafting [n] |
| `SubCost` | HistoricalAnalyticsWindow.xaml:1297T | Compared | 9 Analytics / project totals / every job, Sub cost [$] |
| `DataContext.AvgSubPct` | HistoricalAnalyticsWindow.xaml:1301T,1304M | Compared | 9 Analytics / top cards / vs Supplier %, median [r] |
| `NetFee` | HistoricalAnalyticsWindow.xaml:1311T | Compared | 9 Analytics / project totals / every job, Net Fee [$] |
| `DataContext.FeePerHrComparisonRate` | HistoricalAnalyticsWindow.xaml:1315T,1318M | Compared | 9 Analytics / top cards / vs Fee per hour, median [$] |
| `DataContext.AvgNetFeePerHr` | HistoricalAnalyticsWindow.xaml:1327T,1330M | Compared | 9 Analytics / top cards / vs Net $ per hour, median [$] |
| `EngHrs` | HistoricalAnalyticsWindow.xaml:1356T,1530B | Compared | 9 Analytics / project totals / every job, Eng hours [h] |
| `DraftHrs` | HistoricalAnalyticsWindow.xaml:1358T,1533B | Compared | 9 Analytics / project totals / every job, Draft hours [h] |
| `SplitText` | HistoricalAnalyticsWindow.xaml:1360T | Made from compared figures | two compared shares joined in one text: every job, Eng share [r] and every job, Draft share [r] |
| `DataContext.AvgEngPct` | HistoricalAnalyticsWindow.xaml:1362T | Compared | 9 Analytics / top cards / vs Eng share, median [r] |
| `InspHrs` | HistoricalAnalyticsWindow.xaml:1365T | Compared | 9 Analytics / project totals / every job, Insp hours [h] |
| `TotalInspections` | HistoricalAnalyticsWindow.xaml:1367T | Compared | 9 Analytics / project totals / every job, # Insp [n] |
| `LastMonthInspections` | HistoricalAnalyticsWindow.xaml:1369T | Compared | 9 Analytics / project totals / every job, # Insp last month [n] |
| `DocPrepHrs` | HistoricalAnalyticsWindow.xaml:1371T | Compared | 9 Analytics / project totals / every job, Doc prep hours [h] |
| `GenHrs` | HistoricalAnalyticsWindow.xaml:1373T | Compared | 9 Analytics / project totals / every job, General hours [h] |
| `AdminHrs` | HistoricalAnalyticsWindow.xaml:1375T | Compared | 9 Analytics / project totals / every job, Admin hours [h] |
| `NonBillHrs` | HistoricalAnalyticsWindow.xaml:1377T | Compared | 9 Analytics / project totals / every job, Non-billable hours [h] |
| `TotalAllHrs` | HistoricalAnalyticsWindow.xaml:1380T | Compared | 9 Analytics / project totals / every job, All hours [h] |
| `BudgetPeerCount` | HistoricalAnalyticsWindow.xaml:1400M | Compared | 9 Analytics / project totals / every job, Peers Used [n] |
| `EstEngBudget` | HistoricalAnalyticsWindow.xaml:1404T | Compared | 9 Analytics / project totals / every job, Eng Budget, KOR method [h] |
| `EstDraftBudget` | HistoricalAnalyticsWindow.xaml:1406T | Compared | 9 Analytics / project totals / every job, Draft Budget, KOR method [h] |
| `EngBudgetDelta` | HistoricalAnalyticsWindow.xaml:1410T | Compared | 9 Analytics / project totals / every job, Eng Budget less hours [h] |
| `DraftBudgetDelta` | HistoricalAnalyticsWindow.xaml:1414T | Compared | 9 Analytics / project totals / every job, Draft Budget less hours [h] |
| `ArTotal` | HistoricalAnalyticsWindow.xaml:1432T | Compared | 9 Analytics / project totals / every job, AR [$] |
| `ArCurrent` | HistoricalAnalyticsWindow.xaml:1434T | Compared | 9 Analytics / project totals / every job, AR 0-30 [$] |
| `Ar31To60` | HistoricalAnalyticsWindow.xaml:1436T | Compared | 9 Analytics / project totals / every job, AR 31-60 [$] |
| `Ar61To90` | HistoricalAnalyticsWindow.xaml:1438T | Compared | 9 Analytics / project totals / every job, AR 61-90 [$] |
| `Ar90Plus` | HistoricalAnalyticsWindow.xaml:1440T | Compared | 9 Analytics / project totals / every job, AR 90+ [$] |
| `DataContext.PeerCount` | HistoricalAnalyticsWindow.xaml:1450T,1469B | Compared | 9 Analytics / similar jobs / Peers [n] |
| `DataContext.PeerMedianEngHrs` | HistoricalAnalyticsWindow.xaml:1490T | Compared | 9 Analytics / similar jobs / Peer Median Eng Hrs [h] |
| `DataContext.PeerMedianDraftHrs` | HistoricalAnalyticsWindow.xaml:1494T | Compared | 9 Analytics / similar jobs / Peer Median Draft Hrs [h] |
| `DataContext.PeerMedianTotalHrs` | HistoricalAnalyticsWindow.xaml:1497T | Compared | 9 Analytics / similar jobs / Peer Median Total [h] |
| `DataContext.PeerMedianFeePerHr` | HistoricalAnalyticsWindow.xaml:1500T | Compared | 9 Analytics / similar jobs / Peer Median $ per hour [$] |
| `UnpostedFeeBilled` | HistoricalAnalyticsWindow.xaml:1548T | Compared | 9 Analytics / project totals / every job, Invoices in months not posted [$] |
| `Period` | HistoricalAnalyticsWindow.xaml:1576B | Not a figure | the month: the row's key |
| `Billed` | HistoricalAnalyticsWindow.xaml:1578B | Compared | 9 Analytics / project totals / every job, invoices by month [$] |

### Analytics, PM and DM lists: 35 of 35 compared

| Binding or item | Where (file:line; T text, B grid column or trigger, V tooltip or value, M part of a rule, P points of a line) | Outcome | Proof group, or what it is |
|---|---|---|---|
| `details: Projects` | HistoricalAnalyticsViewModel.cs:389 | Compared | 9 Analytics / PM Summary / Projects [n]; DM Summary / Projects [n] |
| `details: Total Fee` | HistoricalAnalyticsViewModel.cs:390 | Compared | 9 Analytics / PM Summary / Total Fee [$]; DM Summary / Total Fee [$] |
| `details: % Billed` | HistoricalAnalyticsViewModel.cs:392 | Compared | 9 Analytics / PM Summary / % Billed [r]; DM Summary / % Billed [r] |
| `details: Engineering Hours` | HistoricalAnalyticsViewModel.cs:395 | Compared | 9 Analytics / PM Summary / Eng hours [h]; DM Summary / Eng hours [h] |
| `details: Drafting Hours` | HistoricalAnalyticsViewModel.cs:396 | Compared | 9 Analytics / PM Summary / Draft hours [h]; DM Summary / Draft hours [h] |
| `details: Eng / Draft Split` | HistoricalAnalyticsViewModel.cs:397 | Compared | 9 Analytics / PM Summary / E% [r] and Draft share [r]; DM Summary / E% [r] and Draft share [r] |
| `details: Fee Per Hour` | HistoricalAnalyticsViewModel.cs:398 | Compared | 9 Analytics / PM Summary / Fee per hour [$]; DM Summary / Fee per hour [$]; Jobs left out of the rates [n] |
| `details: Billed Per Hour` | HistoricalAnalyticsViewModel.cs:399 | Compared | 9 Analytics / PM Summary / Billed per hour [$]; DM Summary / Billed per hour [$] |
| `details: Avg Months to First Bill` | HistoricalAnalyticsViewModel.cs:403 | Compared | 9 Analytics / PM Summary / Avg months to first bill [r]; DM Summary / Avg months to first bill [r] |
| `details: % Billed Within 6 Months` | HistoricalAnalyticsViewModel.cs:404 | Compared | 9 Analytics / PM Summary / % billed within 6 months [r]; DM Summary / % billed within 6 months [r] |
| `details: Supplier %` | HistoricalAnalyticsViewModel.cs:407 | Compared | 9 Analytics / PM Summary / Sub % of fee [r]; DM Summary / Sub % of fee [r] |
| `details: Internal Fee/Hr` | HistoricalAnalyticsViewModel.cs:408 | Compared | 9 Analytics / PM Summary / Internal fee per hour [$]; DM Summary / Internal fee per hour [$] |
| `details: Supplier Costs` | HistoricalAnalyticsViewModel.cs:409 | Compared | 9 Analytics / PM Summary / Supplier costs [$]; DM Summary / Supplier costs [$] |
| `details: AR Outstanding` | HistoricalAnalyticsViewModel.cs:410 | Compared | 9 Analytics / PM Summary / AR outstanding [$]; DM Summary / AR outstanding [$] |
| `details: AR 90+ Days` | HistoricalAnalyticsViewModel.cs:411 | Compared | 9 Analytics / PM Summary / AR 90+ [$]; DM Summary / AR 90+ [$] |
| `details: Unique Clients` | HistoricalAnalyticsViewModel.cs:414 | Compared | 9 Analytics / PM Summary / Unique clients [n]; DM Summary / Unique clients [n] |
| `details: Repeat Clients` | HistoricalAnalyticsViewModel.cs:415 | Compared | 9 Analytics / PM Summary / Repeat clients [n]; DM Summary / Repeat clients [n] |
| `details: Repeat Rate` | HistoricalAnalyticsViewModel.cs:416 | Compared | 9 Analytics / PM Summary / Repeat rate [r]; DM Summary / Repeat rate [r] |
| `details: Avg Eng Delta` | HistoricalAnalyticsViewModel.cs:376 | Compared | 9 Analytics / PM Summary / Avg Eng Delta, KOR method [h]; DM Summary / Avg Eng Delta, KOR method [h] |
| `details: Avg Draft Delta` | HistoricalAnalyticsViewModel.cs:377 | Compared | 9 Analytics / PM Summary / Avg Draft Delta, KOR method [h]; DM Summary / Avg Draft Delta, KOR method [h] |
| `details: Eng or Draft Estimate Error (percent, hours a job, jobs)` | HistoricalAnalyticsViewModel.cs:381 | Compared | 9 Analytics / PM Summary and DM Summary / Estimate error, % of hours estimated, KOR method [r]; Estimate error, hours a job, KOR method [h]; Estimate error, jobs it is over [n] |
| `details: JOBS MANAGED GRADE (the letter)` | HistoricalAnalyticsViewModel.cs:426 | Compared | 9 Analytics / PM Summary / Grade letter, KOR method [n]; DM Summary / Grade letter, KOR method [n] |
| `details: Delivery Health` | HistoricalAnalyticsViewModel.cs:430 | Compared | 9 Analytics / PM Summary / Score part Delivery, KOR method [r]; DM Summary / Score part Delivery, KOR method [r] |
| `details: Estimation Accuracy` | HistoricalAnalyticsViewModel.cs:431 | Compared | 9 Analytics / PM Summary / Score part Estimation, KOR method [r]; DM Summary / Score part Estimation, KOR method [r] |
| `details: Revenue Efficiency` | HistoricalAnalyticsViewModel.cs:432 | Compared | 9 Analytics / PM Summary / Score part Revenue, KOR method [r]; DM Summary / Score part Revenue, KOR method [r] |
| `details: AR Management` | HistoricalAnalyticsViewModel.cs:434 | Compared | 9 Analytics / PM Summary / Score part AR, KOR method [r]; Owed anything, so AR is scored [n] (and the same for DM Summary) |
| `Pm` | HistoricalAnalyticsWindow.xaml:626B,696B | Not a figure | the manager's name: the row's key in every comparison of the two lists |
| `ProjectCount` | HistoricalAnalyticsWindow.xaml:628B,698B | Compared | 9 Analytics / PM Summary / Projects [n]; DM Summary / Projects [n] |
| `TotalFee` | HistoricalAnalyticsWindow.xaml:632B,702B | Compared | 9 Analytics / PM Summary / Total Fee [$]; DM Summary / Total Fee [$] |
| `WeightedPctBilledWithUnposted` | HistoricalAnalyticsWindow.xaml:636B,706B | Compared | 9 Analytics / PM Summary / % Billed [r]; DM Summary / % Billed [r] |
| `TotalEngHrs` | HistoricalAnalyticsWindow.xaml:644B,714B | Compared | 9 Analytics / PM Summary / Eng hours [h]; DM Summary / Eng hours [h] |
| `TotalDraftHrs` | HistoricalAnalyticsWindow.xaml:648B,718B | Compared | 9 Analytics / PM Summary / Draft hours [h]; DM Summary / Draft hours [h] |
| `EngPct` | HistoricalAnalyticsWindow.xaml:652B,722B | Compared | 9 Analytics / PM Summary / E% [r]; DM Summary / E% [r] |
| `AvgFeePerHr` | HistoricalAnalyticsWindow.xaml:656B,726B | Compared | 9 Analytics / PM Summary / Fee per hour [$]; DM Summary / Fee per hour [$] |
| `SubPctOfFee` | HistoricalAnalyticsWindow.xaml:660B,730B | Compared | 9 Analytics / PM Summary / Sub % of fee [r]; DM Summary / Sub % of fee [r] |
| `TotalAr90Plus` | HistoricalAnalyticsWindow.xaml:664B,734B | Compared | 9 Analytics / PM Summary / AR 90+ [$]; DM Summary / AR 90+ [$] |
| `DetailTitle` | HistoricalAnalyticsWindow.xaml:1163T | Not a figure | words: a label, a notice or the wording of a rule |
| `DetailSubtitle` | HistoricalAnalyticsWindow.xaml:1164T | Not a figure | words: a label, a notice or the wording of a rule |
| `Tooltip` | HistoricalAnalyticsWindow.xaml:1175T,1211T | Not a figure | the details panel itself: its lines are made in code and are listed one by one under "Made in code" |
| `Label` | HistoricalAnalyticsWindow.xaml:1181T,1195T,1210T | Not a figure | the details panel itself: its lines are made in code and are listed one by one under "Made in code" |
| `Value` | HistoricalAnalyticsWindow.xaml:1182T | Not a figure | the details panel itself: its lines are made in code and are listed one by one under "Made in code" |
| `IsHeader` | HistoricalAnalyticsWindow.xaml:1189B | Not a figure | the details panel itself: its lines are made in code and are listed one by one under "Made in code" |
| `IsExplanation` | HistoricalAnalyticsWindow.xaml:1202B | Not a figure | the details panel itself: its lines are made in code and are listed one by one under "Made in code" |
| `Lead` | HistoricalAnalyticsWindow.xaml:1208T,1215B | Not a figure | the details panel itself: its lines are made in code and are listed one by one under "Made in code" |

### Analytics, people: 34 of 39 compared

| Binding or item | Where (file:line; T text, B grid column or trigger, V tooltip or value, M part of a rule, P points of a line) | Outcome | Proof group, or what it is |
|---|---|---|---|
| `details: Tenure` | HistoricalAnalyticsViewModel.cs:536 | Compared | 9 Analytics / Performance Summary / Tenure, years [2dp] |
| `details: Compared with (role and how many are graded)` | HistoricalAnalyticsViewModel.cs:539 | Compared | 9 Analytics / Performance Summary / Role [n]; Graded people in the role [n] |
| `details: Deltek IDs` | HistoricalAnalyticsViewModel.cs:581 | Compared | 9 Analytics / approved ID links [n] |
| `details: Possible earlier ID` | HistoricalAnalyticsViewModel.cs:591 | Compared | 9 Analytics / Performance Summary / Possible earlier ID [n] |
| `details: Projects Worked On` | HistoricalAnalyticsViewModel.cs:542 | Compared | 9 Analytics / Performance Summary / Projects [n] |
| `details: Production Hours` | HistoricalAnalyticsViewModel.cs:543 | Made from compared figures | the sum of two compared figures: Performance Summary / Eng hours, 24 months [h] and Draft hours, 24 months [h] |
| `details: Eng / Draft Split, the engineering share` | HistoricalAnalyticsViewModel.cs:544 | Compared | 9 Analytics / Performance Summary / Eng share [r] |
| `details: Eng / Draft Split, the drafting share` | HistoricalAnalyticsViewModel.cs:544 | **NOT COMPARED** | the drafting share of a person's production hours |
| `details: All Hours (incl. leave)` | HistoricalAnalyticsViewModel.cs:545 | Compared | 9 Analytics / Performance Summary / All hours incl. leave [h] |
| `details: Available Hours (and the leave in its tooltip)` | HistoricalAnalyticsViewModel.cs:546 | Compared | 9 Analytics / Performance Summary / Available hours [h]; Leave hours [h] |
| `details: Billable %` | HistoricalAnalyticsViewModel.cs:547 | Compared | 9 Analytics / Performance Summary / Billable % [r]; Billable hours incl. half BD [h]; BD hours [h] |
| `details: Billed Fee Credited` | HistoricalAnalyticsViewModel.cs:548 | Compared | 9 Analytics / Performance Summary / Fee credited [$] |
| `details: Billed Fee Per Hour` | HistoricalAnalyticsViewModel.cs:549 | Compared | 9 Analytics / Performance Summary / Billed fee per hour [$] |
| `details: Average Project Fee` | HistoricalAnalyticsViewModel.cs:550 | Compared | 9 Analytics / Performance Summary / Average project fee [$] |
| `details: Value (Own Effect), its range, hours and plain average` | HistoricalAnalyticsViewModel.cs:551 | Compared | 9 Analytics / Performance Summary / Value index, KOR method [r]; Value range, low and high [r]; Value, projects' worth of hours [r]; Value, plain average [r] |
| `details: whole history, Production Hours` | HistoricalAnalyticsViewModel.cs:556 | Compared | 9 Analytics / Performance Summary / Whole history, production hours [h] |
| `details: whole history, Billed Fee Per Hour` | HistoricalAnalyticsViewModel.cs:557 | Compared | 9 Analytics / Performance Summary / Whole history, billed fee per hour [$] |
| `details: whole history, Billable %` | HistoricalAnalyticsViewModel.cs:558 | Compared | 9 Analytics / Performance Summary / Whole history, billable % [r] |
| `details: whole history, Projects` | HistoricalAnalyticsViewModel.cs:559 | Compared | 9 Analytics / Performance Summary / Whole history, projects [n] |
| `details: OWN WORK GRADE (score and letter)` | HistoricalAnalyticsViewModel.cs:561 | Compared | 9 Analytics / Performance Summary / Score, KOR method [n]; Grade letter, KOR method [n] |
| `details: Billable vs Typical` | HistoricalAnalyticsViewModel.cs:562 | Compared | 9 Analytics / Performance Summary / Billable vs typical, KOR method [r] |
| `details: Value vs Typical` | HistoricalAnalyticsViewModel.cs:563 | Compared | 9 Analytics / Performance Summary / Value vs typical, KOR method [r] |
| `details: Billable Time Trend` | HistoricalAnalyticsViewModel.cs:564 | Compared | 9 Analytics / Performance Summary / Trend word, KOR method [n]; Trend, last 4 quarters [r]; Trend, 4 quarters before [r] |
| `details: How the Score Is Made` | HistoricalAnalyticsViewModel.cs:570 | Made from compared figures | the score's sum written out from three compared figures: Billable vs typical, Value vs typical and Score, KOR method |
| `details: Primary Type` | HistoricalAnalyticsViewModel.cs:574 | Compared | 9 Analytics / Performance Summary / Primary type [n] |
| `details: Peer Median Fee/Hr (and the number of peers)` | HistoricalAnalyticsViewModel.cs:575 | Compared | 9 Analytics / Performance Summary / Peer median fee per hour [$]; Peers of the same type [n] |
| `details: vs Peers` | HistoricalAnalyticsViewModel.cs:576 | Compared | 9 Analytics / Performance Summary / vs Peers [r] |
| `details: saved grades (Latest Quarter, Trajectory, Recent Quarters, Status)` | HistoricalAnalyticsViewModel.cs:495 | Compared | 9 Analytics / Performance Summary / saved grades as shown, KOR rows [n]; saved grades, first to last, KOR rows [n] |
| `details: the working, a line for each project` | HistoricalAnalyticsViewModel.cs:611 | Compared | 9 Analytics / Performance Summary / working, hours on the job [h]; working, job billed per hour [$]; working, times typical [r]; working, typical billed per hour by job size [$] |
| `details: the working, "and more" (projects and hours past the first 25)` | HistoricalAnalyticsViewModel.cs:614 | Made from compared figures | a count and a sum of the compared lines of the working (working, hours on the job [h]) |
| `details: Not counted as projects` | HistoricalAnalyticsViewModel.cs:616 | Compared | 9 Analytics / Performance Summary / working, time corrections [h] |
| `details: the written reasons, actions and trend sentence` | HistoricalAnalyticsViewModel.cs:599 | Made from compared figures | sentences written from compared figures (the proof compares their inputs, not the sentences: AppFigures.Prove1.cs:21) |
| `GradeTrustHeading` | HistoricalAnalyticsWindow.xaml:378T | Not a figure | words: a label, a notice or the wording of a rule |
| `(the item itself)` | HistoricalAnalyticsWindow.xaml:383T | Not a figure | words: the points of the method |
| `GradePlainTypical` | HistoricalAnalyticsWindow.xaml:393T | Not a figure | words: a label, a notice or the wording of a rule |
| `GradePlainMeasures` | HistoricalAnalyticsWindow.xaml:395T | Not a figure | words: a label, a notice or the wording of a rule |
| `GradePlainNext` | HistoricalAnalyticsWindow.xaml:397T | Not a figure | words: a label, a notice or the wording of a rule |
| `GradePlainTrend` | HistoricalAnalyticsWindow.xaml:399T | Compared | 9 Analytics / Performance Summary / Trend wobble, KOR method [r] |
| `ProductivityGrade` | HistoricalAnalyticsWindow.xaml:757B,758B,759B,760B,761B,762B,763B,764B,765B,766B,767B,768B,769B,790B | Compared | 9 Analytics / Performance Summary / Grade letter, KOR method [n] |
| `EmployeeName` | HistoricalAnalyticsWindow.xaml:785B | Compared | 9 Analytics / Performance Summary / Name [n] |
| `GradeTooltip` | HistoricalAnalyticsWindow.xaml:798V | Not a figure | words: a label, a notice or the wording of a rule |
| `Reasoning` | HistoricalAnalyticsWindow.xaml:801B | Not a figure | words: a label, a notice or the wording of a rule |
| `ScoreDisplay` | HistoricalAnalyticsWindow.xaml:808B | Compared | 9 Analytics / Performance Summary / Score, KOR method [n] |
| `GradeRole` | HistoricalAnalyticsWindow.xaml:819B | Compared | 9 Analytics / Performance Summary / Role [n] |
| `BillablePct` | HistoricalAnalyticsWindow.xaml:824B | Compared | 9 Analytics / Performance Summary / Billable % [r] |
| `ProjectCount` | HistoricalAnalyticsWindow.xaml:830B | Compared | 9 Analytics / Performance Summary / Projects [n] |

### Overview: 57 of 74 compared

| Binding or item | Where (file:line; T text, B grid column or trigger, V tooltip or value, M part of a rule, P points of a line) | Outcome | Proof group, or what it is |
|---|---|---|---|
| `Tag` | FinancialsWindow.xaml:105B | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `IsRefreshing` | FinancialsWindow.xaml:187B | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `LastRefreshedDisplay` | FinancialsWindow.xaml:204T | Not a figure | the time of the read |
| `StatusHint` | FinancialsWindow.xaml:206T | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `WatchlistCountDisplay` | FinancialsWindow.xaml:223T | **NOT COMPARED** | the number of jobs on each of the two scope buttons |
| `AllActiveCountDisplay` | FinancialsWindow.xaml:235T | **NOT COMPARED** | the number of jobs on each of the two scope buttons |
| `IsAppliedTargetRateBudget` | FinancialsWindow.xaml:259B,561B,574B | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `EngRate` | FinancialsWindow.xaml:317T | Compared | 1 Overview / {scope} / budget rates, KOR settings [$] |
| `DraftRate` | FinancialsWindow.xaml:321T | Compared | 1 Overview / {scope} / budget rates, KOR settings [$] |
| `CombinedRate` | FinancialsWindow.xaml:323T | Compared | 1 Overview / {scope} / budget rates, KOR settings [$] |
| `TargetBilling` | FinancialsWindow.xaml:328T | Compared | 1 Overview / {scope} / budget rates, KOR settings [$] |
| `PostingLagBanner` | FinancialsWindow.xaml:358T | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `ErrorMessage` | FinancialsWindow.xaml:371T | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `DataStateMessage` | FinancialsWindow.xaml:493T | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `FxConfigWarning` | FinancialsWindow.xaml:499T | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `FxRateNote` | FinancialsWindow.xaml:505T | **NOT COMPARED** | the US dollar rate in use, in words |
| `LaborCodeNote` | FinancialsWindow.xaml:511T | **NOT COMPARED** | a warning with the hours and cost on a labour code no column holds; shown only when Deltek has any |
| `Headline.Projects` | FinancialsWindow.xaml:552T | Compared | 1 Overview / {scope} / Projects [n] |
| `Headline.ProjectsSplitText` | FinancialsWindow.xaml:585T | Compared | 1 Overview / {scope} / Projects won [n]; Projects in pursuit [n]; Projects overhead [n]; Projects promotional [n] |
| `IsMouseOver` | FinancialsWindow.xaml:594B,614B,646B,666B,686B,706B,726B,751B,771B | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `Headline.TotalFees` | FinancialsWindow.xaml:605T | Compared | 1 Overview / {scope} / Total Fees [$] |
| `Headline.TotalFeeBilledWithUnposted` | FinancialsWindow.xaml:625T | Compared | 1 Overview / {scope} / Total Fee Billed [$] |
| `Headline.HasUnpostedBilling` | FinancialsWindow.xaml:629B | Made from compared figures | a mark shown when two compared figures differ: Total Fee Billed [$] and Total Fee Billed, posted part [$] |
| `Headline.HoursSpent` | FinancialsWindow.xaml:657T | Compared | 1 Overview / {scope} / Hours Spent [h] |
| `Headline.HoursBudgeted` | FinancialsWindow.xaml:677T | Compared | 1 Overview / {scope} / Hours Budgeted [h] |
| `Headline.TotalUnbilled` | FinancialsWindow.xaml:697T | Compared | 1 Overview / {scope} / Total Unbilled [$] |
| `Headline.PercentFeeUnbilled` | FinancialsWindow.xaml:717T | Compared | 1 Overview / {scope} / % Fee Unbilled [r] |
| `Headline.HoursLeftText` | FinancialsWindow.xaml:739T | Compared | 1 Overview / {scope} / Hours left [h] |
| `Headline.HoursOverText` | FinancialsWindow.xaml:740T | Compared | 1 Overview / {scope} / Hours over [h] |
| `Headline.HoursLeftOverNote` | FinancialsWindow.xaml:742T | Compared | 1 Overview / {scope} / Jobs with hours left [n]; Jobs over their hours [n]; Jobs with no hours budget [n] |
| `Headline.PercentHoursSpent` | FinancialsWindow.xaml:762T | Compared | 1 Overview / {scope} / % Hours Spent [r] |
| `Headline.TeamDaysText` | FinancialsWindow.xaml:782T | Compared | 1 Overview / {scope} / Team Days Remaining [h] |
| `Headline.TeamDaysNote` | FinancialsWindow.xaml:784T | Compared | 1 Overview / {scope} / Production headcount, 12 weeks [n] |
| `PortfolioNoBudgetNote` | FinancialsWindow.xaml:818T,822B | Compared | 1 Overview / {scope} / Jobs with no budget, not rated [n] |
| `PortfolioRiskExposureFee` | FinancialsWindow.xaml:855T | Compared | 1 Overview / {scope} / Risk Exposure fee [$] |
| `PortfolioCriticalCount` | FinancialsWindow.xaml:874T,880T | Compared | 1 Overview / {scope} / Critical count [n] |
| `PortfolioAtRiskCount` | FinancialsWindow.xaml:887T,893T | Compared | 1 Overview / {scope} / At Risk count [n] |
| `PortfolioWatchCount` | FinancialsWindow.xaml:900T,906T | Compared | 1 Overview / {scope} / Watch count [n] |
| `PortfolioHighConfidenceCount` | FinancialsWindow.xaml:914T,920T | Compared | 1 Overview / {scope} / High Confidence count [n] |
| `HealthStatus` | FinancialsWindow.xaml:950B,953B,956B,959B | **NOT COMPARED** | the colour of a job's row in the grid, by its delivery risk |
| `HotlistSyncError` | FinancialsWindow.xaml:978T | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `IsHotlistSyncing` | FinancialsWindow.xaml:982B | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `HasHotlistError` | FinancialsWindow.xaml:986B | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `Wbs1` | FinancialsWindow.xaml:997B | Not a figure | the job number: the row's key in every comparison |
| `Name` | FinancialsWindow.xaml:999B | Compared | 1 Overview / {scope} / grid Name [n] |
| `Phase` | FinancialsWindow.xaml:1001B | Compared | 1 Overview / {scope} / grid Phase [n] |
| `Pm` | FinancialsWindow.xaml:1003B | Compared | 1 Overview / {scope} / grid Project Manager [n] |
| `DraftingManager` | FinancialsWindow.xaml:1005B | Compared | 1 Overview / {scope} / grid Drafting Manager [n] |
| `ConstructionType` | FinancialsWindow.xaml:1007B | Compared | 1 Overview / {scope} / grid Construction Type [n] |
| `ProjectCategory` | FinancialsWindow.xaml:1009B | Compared | 1 Overview / {scope} / grid Category [n] |
| `DraftingType` | FinancialsWindow.xaml:1011B | Compared | 1 Overview / {scope} / grid Drafting Type [n] |
| `TotalFeeCad` | FinancialsWindow.xaml:1014B | Compared | 1 Overview / {scope} / grid Total Fee [$] |
| `FeeBilledCad` | FinancialsWindow.xaml:1017B | Compared | 1 Overview / {scope} / grid Fee Billed [$] |
| `SupplierCostCad` | FinancialsWindow.xaml:1023B | Compared | 1 Overview / {scope} / grid Supplier Costs [$] |
| `PercentBilledWithUnposted` | FinancialsWindow.xaml:1026B | Compared | 1 Overview / {scope} / grid % Billed [r] |
| `MultiplierTier` | FinancialsWindow.xaml:1060B,1063B,1066B,1078B | **NOT COMPARED** | the colour of the Multiplier cell in the grid |
| `Multiplier` | FinancialsWindow.xaml:1076V | Compared | 1 Overview / {scope} / grid Multiplier [r] |
| `MarginTier` | FinancialsWindow.xaml:1108B,1111B,1114B,1126B,1154B,1158B | **NOT COMPARED** | the colour of the Margin cell in the grid |
| `Margin` | FinancialsWindow.xaml:1124V | Compared | 1 Overview / {scope} / grid Margin [r] |
| `ProfitCad` | FinancialsWindow.xaml:1141B | Compared | 1 Overview / {scope} / grid Profit [$] |
| `EngHrs` | FinancialsWindow.xaml:1166B | Compared | 1 Overview / {scope} / grid Eng hours [h] |
| `DraftHrs` | FinancialsWindow.xaml:1168B | Compared | 1 Overview / {scope} / grid Draft hours [h] |
| `InspHrs` | FinancialsWindow.xaml:1170B | Compared | 1 Overview / {scope} / grid Insp hours [h] |
| `TotalInspections` | FinancialsWindow.xaml:1172B | Compared | 1 Overview / {scope} / grid # Insp [n] |
| `LastMonthInspections` | FinancialsWindow.xaml:1174B | Compared | 1 Overview / {scope} / grid # Insp last month [n] |
| `DraftBudget` | FinancialsWindow.xaml:1177B | Compared | 1 Overview / {scope} / grid Draft Budget [h] |
| `EngBudget` | FinancialsWindow.xaml:1179B | Compared | 1 Overview / {scope} / grid Eng Budget [h] |
| `BudgetSource` | FinancialsWindow.xaml:1181B | Compared | 1 Overview / {scope} / grid Budget Src [n] |
| `DraftPercent` | FinancialsWindow.xaml:1183B | Compared | 1 Overview / {scope} / grid Draft % [r] |
| `EngPercent` | FinancialsWindow.xaml:1185B | Compared | 1 Overview / {scope} / grid Eng % [r] |
| `FeePerHoursCad` | FinancialsWindow.xaml:1188B | Compared | 1 Overview / {scope} / grid Fee/Hours [$] |
| `BilledPerHoursCad` | FinancialsWindow.xaml:1190B | Compared | 1 Overview / {scope} / grid Billed/Hours [$] |
| `CapacityRiskTitle` | FinancialsWindow.xaml:1225T | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `CapacityRiskSubtitle` | FinancialsWindow.xaml:1226T | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `IsEngineeringCapacitySelected` | FinancialsWindow.xaml:1254B,1354B | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `IsDraftingCapacitySelected` | FinancialsWindow.xaml:1274B,1485B | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `UtilizationSearchText` | FinancialsWindow.xaml:1319T | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `RiskStatus` | FinancialsWindow.xaml:1369B,1372B,1375B,1500B,1503B,1506B | Compared | 1 Overview / {scope} / capacity Eng risk status [n]; capacity Draft risk status [n] |
| `ProjectName` | FinancialsWindow.xaml:1382B,1513B | Made from compared figures | the capacity list repeats the job's row (UtilizationRow.FromProject): the same figure is compared in the grid's group (grid Name, Project Manager, Phase, Eng Budget, Eng hours, Draft Budget, Draft hours, Total Fee, % Billed) |
| `Pm` | FinancialsWindow.xaml:1384B,1515B | Made from compared figures | the capacity list repeats the job's row (UtilizationRow.FromProject): the same figure is compared in the grid's group (grid Name, Project Manager, Phase, Eng Budget, Eng hours, Draft Budget, Draft hours, Total Fee, % Billed) |
| `Phase` | FinancialsWindow.xaml:1386B,1517B | Made from compared figures | the capacity list repeats the job's row (UtilizationRow.FromProject): the same figure is compared in the grid's group (grid Name, Project Manager, Phase, Eng Budget, Eng hours, Draft Budget, Draft hours, Total Fee, % Billed) |
| `EngBudget` | FinancialsWindow.xaml:1388B | Made from compared figures | the capacity list repeats the job's row (UtilizationRow.FromProject): the same figure is compared in the grid's group (grid Name, Project Manager, Phase, Eng Budget, Eng hours, Draft Budget, Draft hours, Total Fee, % Billed) |
| `EngHours` | FinancialsWindow.xaml:1390B | Made from compared figures | the capacity list repeats the job's row (UtilizationRow.FromProject): the same figure is compared in the grid's group (grid Name, Project Manager, Phase, Eng Budget, Eng hours, Draft Budget, Draft hours, Total Fee, % Billed) |
| `RemainingEngText` | FinancialsWindow.xaml:1392B | Compared | 1 Overview / {scope} / capacity Eng remaining [h] |
| `PercentEngUsedText` | FinancialsWindow.xaml:1394B | Compared | 1 Overview / {scope} / capacity Eng % used [r] |
| `DeliveryConfidenceTooltip` | FinancialsWindow.xaml:1400T,1531T | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `ConfidenceLevel` | FinancialsWindow.xaml:1406B,1409B,1412B,1415B,1428B,1432B,1436B,1440B,1537B,1540B,1543B,1546B,1559B,1563B,1567B,1571B | Compared | 1 Overview / {scope} / capacity Delivery Risk level [n] |
| `ConfidenceDisplay` | FinancialsWindow.xaml:1423T,1554T | Compared | 1 Overview / {scope} / capacity Delivery Risk level [n] |
| `FeeCad` | FinancialsWindow.xaml:1451B,1582B | Made from compared figures | the capacity list repeats the job's row (UtilizationRow.FromProject): the same figure is compared in the grid's group (grid Name, Project Manager, Phase, Eng Budget, Eng hours, Draft Budget, Draft hours, Total Fee, % Billed) |
| `PercentBilledWithUnposted` | FinancialsWindow.xaml:1453B,1583B | Made from compared figures | the capacity list repeats the job's row (UtilizationRow.FromProject): the same figure is compared in the grid's group (grid Name, Project Manager, Phase, Eng Budget, Eng hours, Draft Budget, Draft hours, Total Fee, % Billed) |
| `DraftBudget` | FinancialsWindow.xaml:1519B | Made from compared figures | the capacity list repeats the job's row (UtilizationRow.FromProject): the same figure is compared in the grid's group (grid Name, Project Manager, Phase, Eng Budget, Eng hours, Draft Budget, Draft hours, Total Fee, % Billed) |
| `DraftHours` | FinancialsWindow.xaml:1521B | Made from compared figures | the capacity list repeats the job's row (UtilizationRow.FromProject): the same figure is compared in the grid's group (grid Name, Project Manager, Phase, Eng Budget, Eng hours, Draft Budget, Draft hours, Total Fee, % Billed) |
| `RemainingDraftText` | FinancialsWindow.xaml:1523B | Compared | 1 Overview / {scope} / capacity Draft remaining [h] |
| `PercentDraftUsedText` | FinancialsWindow.xaml:1525B | Compared | 1 Overview / {scope} / capacity Draft % used [r] |

### Overview, project page: 31 of 44 compared

| Binding or item | Where (file:line; T text, B grid column or trigger, V tooltip or value, M part of a rule, P points of a line) | Outcome | Proof group, or what it is |
|---|---|---|---|
| `fee breakdown: subtotal of each section and the fixed fee total, in dollars` | ProjectFinancialDetailWindow.xaml.cs:192 | Compared | 1 Overview / project page / subtotals, dollars [$0] |
| `fee breakdown: subtotal of each section and the totals, in hours` | ProjectFinancialDetailWindow.xaml.cs:193 | Compared | 1 Overview / project page / subtotals, hours [h] |
| `fee breakdown: dollars per hour of the fixed fee total and of the total project value` | ProjectFinancialDetailWindow.xaml.cs:220 | Compared | 1 Overview / project page / totals, dollars per hour [$0] |
| `fee breakdown: the total project value, and the note when it differs from the Overview` | ProjectFinancialDetailWindow.xaml.cs:233 | Compared | 1 Overview / project page / subtotals, dollars [$0]; pages whose total differs from the Overview [n] |
| `fee breakdown: the closed card's summary (hourly revenue, its hours, the total, the parts in words)` | ProjectFinancialDetailWindow.xaml.cs:248 | Made from compared figures | the same totals written a second time on the closed card (the variables of xaml.cs:229-233, compared as subtotals) |
| `the job's US dollars billed, by the year invoiced` | ProjectFinancialDetailWindow.xaml.cs:52 | **NOT COMPARED** | the US dollars billed on this job, by the year invoiced |
| `health marks: Burn Risk, Over Budget, Billed past the original fee` | ProjectFinancialDetailWindow.xaml.cs (BurnRiskVisibility, OverBudgetVisibility, OverbilledVisibility) | Compared | 1 Overview / {scope} / detail Burn Risk flag [n]; detail Over Budget flag [n]; detail Billed past the original fee flag [n] |
| `could not be read: the fee breakdown's error line` | ProjectFinancialDetailWindow.xaml.cs:277 | Compared | 1 Overview / project page / pages whose breakdown could not be read [n] |
| `Employee` | ProjectFinancialDetailWindow.xaml:52T | Not a figure | the row's key: the person, the labour category, the month, the day, the job, the fee line or the discipline |
| `DisplayDetail` | ProjectFinancialDetailWindow.xaml:55T | Not a figure | the row's key: the person, the labour category, the month, the day, the job, the fee line or the discipline |
| `DisplayHours` | ProjectFinancialDetailWindow.xaml:58T,98T,538T,598T,657T,730T | Compared | 1 Overview / project page / fee line hours [h]; person hours [h]; person day hours [h] |
| `MonthLabel` | ProjectFinancialDetailWindow.xaml:76T | Not a figure | the row's key: the person, the labour category, the month, the day, the job, the fee line or the discipline |
| `DisplayTotal` | ProjectFinancialDetailWindow.xaml:78T | Compared | 1 Overview / project page / person month hours [h] |
| `Tooltip` | ProjectFinancialDetailWindow.xaml:92T | Compared | 1 Overview / project page / person day overtime [h] |
| `DisplayDay` | ProjectFinancialDetailWindow.xaml:95T | Not a figure | the row's key: the person, the labour category, the month, the day, the job, the fee line or the discipline |
| `ProjectName` | ProjectFinancialDetailWindow.xaml:127T | Compared | 1 Overview / {scope} / grid Name [n] |
| `Wbs1` | ProjectFinancialDetailWindow.xaml:131T | Not a figure | the row's key: the person, the labour category, the month, the day, the job, the fee line or the discipline |
| `DeliveryConfidenceTooltip` | ProjectFinancialDetailWindow.xaml:147T | Not a figure | words: the wording of a rule |
| `ConfidenceLevel` | ProjectFinancialDetailWindow.xaml:152B,155B,158B,161B,173B,176B,179B,182B | Compared | 1 Overview / {scope} / capacity Delivery Risk level [n] |
| `DeliveryConfidence` | ProjectFinancialDetailWindow.xaml:189T | Compared | 1 Overview / {scope} / capacity Delivery Risk level [n] |
| `DeliveryConfidenceSummary` | ProjectFinancialDetailWindow.xaml:192T | Compared | 1 Overview / {scope} / detail Risk Drivers listed [n] |
| `CurrencyNote` | ProjectFinancialDetailWindow.xaml:211T | **NOT COMPARED** | the US dollar rate a US job's amounts were converted at, in words |
| `Pm` | ProjectFinancialDetailWindow.xaml:219T | Compared | 1 Overview / {scope} / grid Project Manager [n] |
| `Phase` | ProjectFinancialDetailWindow.xaml:223T | Compared | 1 Overview / {scope} / grid Phase [n] |
| `FixedFee` | ProjectFinancialDetailWindow.xaml:232T | Compared | 1 Overview / {scope} / page Fixed Fee [$] |
| `FeeBilledWithUnposted` | ProjectFinancialDetailWindow.xaml:255T | Made from compared figures | the page repeats the row's figure (ProjectFinancialDetailWindow.xaml.cs:822): compared in 1 Overview / {scope} / grid Fee Billed [$] |
| `SubconsultantCost` | ProjectFinancialDetailWindow.xaml:262T | Made from compared figures | the page repeats the row's figure (xaml.cs:823): compared in 1 Overview / {scope} / grid Supplier Costs [$] |
| `PercentBilledWithUnposted` | ProjectFinancialDetailWindow.xaml:271T | Made from compared figures | the page repeats the row's figure (xaml.cs:825): compared in 1 Overview / {scope} / grid % Billed [r] |
| `MultiplierTier` | ProjectFinancialDetailWindow.xaml:290B,293B,296B,308B | **NOT COMPARED** | the colour of the Multiplier and Margin figures on the page (the row's own, xaml.cs:830-831) |
| `Multiplier` | ProjectFinancialDetailWindow.xaml:306V | Made from compared figures | the page repeats the row's figure (xaml.cs:827): compared in 1 Overview / {scope} / grid Multiplier [r] |
| `MarginTier` | ProjectFinancialDetailWindow.xaml:332B,335B,338B,350B,372B,375B | **NOT COMPARED** | the colour of the Multiplier and Margin figures on the page (the row's own, xaml.cs:830-831) |
| `Margin` | ProjectFinancialDetailWindow.xaml:348V | Made from compared figures | the page repeats the row's figure (xaml.cs:828): compared in 1 Overview / {scope} / grid Margin [r] |
| `ProfitDollars` | ProjectFinancialDetailWindow.xaml:368T | Made from compared figures | the page repeats the row's figure (xaml.cs:829): compared in 1 Overview / {scope} / grid Profit [$] |
| `HoursSpent` | ProjectFinancialDetailWindow.xaml:391T | Compared | 1 Overview / {scope} / page Hours Spent [h] |
| `HoursBudgeted` | ProjectFinancialDetailWindow.xaml:400T | Compared | 1 Overview / {scope} / page Hours Budgeted [h] |
| `HoursRemainingText` | ProjectFinancialDetailWindow.xaml:409T | Compared | 1 Overview / {scope} / page Hours Remaining [h] |
| `PercentHoursSpentText` | ProjectFinancialDetailWindow.xaml:418T | Compared | 1 Overview / {scope} / page % Hours Spent [r] |
| `BacklogDollars` | ProjectFinancialDetailWindow.xaml:428T | Compared | 1 Overview / {scope} / page Backlog [$] |
| `BacklogPercent` | ProjectFinancialDetailWindow.xaml:433T | Compared | 1 Overview / {scope} / page Backlog % [r] |
| `TotalInspections` | ProjectFinancialDetailWindow.xaml:438T | Made from compared figures | the page repeats the row's figure (xaml.cs:808): compared in 1 Overview / {scope} / grid # Insp [n] |
| `LastMonthInspections` | ProjectFinancialDetailWindow.xaml:443T | Made from compared figures | the page repeats the row's figure (xaml.cs:809): compared in 1 Overview / {scope} / grid # Insp last month [n] |
| `InspectionsIncludedText` | ProjectFinancialDetailWindow.xaml:448T | Compared | 1 Overview / {scope} / detail Inspections included [n] |
| `InspectionsLeftText` | ProjectFinancialDetailWindow.xaml:453T | Compared | 1 Overview / {scope} / detail Inspections left [n] |
| `Name` | ProjectFinancialDetailWindow.xaml:532T,592T,652T,724T | Not a figure | the row's key: the person, the labour category, the month, the day, the job, the fee line or the discipline |
| `DisplayAmount` | ProjectFinancialDetailWindow.xaml:535T,595T,727T | Compared | 1 Overview / project page / fee line amount [$] |
| `DisplayFeePerHour` | ProjectFinancialDetailWindow.xaml:542T,602T | Compared | 1 Overview / project page / fee line dollars per hour [$] |
| `RateReason` | ProjectFinancialDetailWindow.xaml:542T,602T | Not a figure | words: the wording of a rule |
| `(the item itself)` | ProjectFinancialDetailWindow.xaml:800T | Compared | 1 Overview / {scope} / detail Risk Drivers listed [n] |
| `Discipline` | ProjectFinancialDetailWindow.xaml:827B | Not a figure | the row's key: the person, the labour category, the month, the day, the job, the fee line or the discipline |
| `Hours` | ProjectFinancialDetailWindow.xaml:828B | Compared | 1 Overview / {scope} / page discipline hours [h] |
| `PercentOfTotal` | ProjectFinancialDetailWindow.xaml:829B | Compared | 1 Overview / {scope} / page discipline share [r] |
| `EmployeeName` | ProjectFinancialDetailWindow.xaml:856B | Not a figure | the row's key: the person, the labour category, the month, the day, the job, the fee line or the discipline |
| `TotalHours` | ProjectFinancialDetailWindow.xaml:857B | Compared | 1 Overview / project page / team hours [h] |
| `PercentOfProject` | ProjectFinancialDetailWindow.xaml:858B | Compared | 1 Overview / project page / team share [r] |

### Executive, detail tables: 49 of 68 compared

| Binding or item | Where (file:line; T text, B grid column or trigger, V tooltip or value, M part of a rule, P points of a line) | Outcome | Proof group, or what it is |
|---|---|---|---|
| `Title` | MetricDetailWindow.xaml:27T | Not a figure | a title, the written definition, the query text or the page counter of a table |
| `ValueText` | MetricDetailWindow.xaml:29T | Compared | the tile's own figure as shown, e.g. 2 Executive / firm-wide / Cash Position as shown [$0]; {scope} / Backlog as shown [$0]; Billings To Date as shown [$0] |
| `KindLabel` | MetricDetailWindow.xaml:39B,67T | Not a figure | a title, the written definition, the query text or the page counter of a table |
| `StatusMessage` | MetricDetailWindow.xaml:46T | Made from compared figures | the tile's sentence under the figure: its figures are compared (e.g. detail top collection risk [$0], detail open AR with no billing in 3 periods [$0], Allowance for doubtful accounts [$]); the sentence is not read whole |
| `FxSplitText` | MetricDetailWindow.xaml:52T | **NOT COMPARED** | the US dollars billed on the jobs of the Billings table, by the year invoiced |
| `TrendHint` | MetricDetailWindow.xaml:88T | Compared | 2 Executive / {scope} / detail trend lines, lowest, highest and points [$0] |
| `TrendPoints` | MetricDetailWindow.xaml:98P | Compared | 2 Executive / {scope} / Invoiced trend [$]; AR trend [$]; detail critical trend [n] |
| `TrendStats` | MetricDetailWindow.xaml:106T | Compared | 2 Executive / {scope} / detail trend lines, lowest, highest and points [$0] |
| `Definition` | MetricDetailWindow.xaml:131T | Not a figure | a title, the written definition, the query text or the page counter of a table |
| `(the item itself)` | MetricDetailWindow.xaml:152T | Not a figure | a title, the written definition, the query text or the page counter of a table |
| `Key` | MetricDetailWindow.xaml:170T | Made from compared figures | the four facts of a trend (points, lowest, highest, latest), made from the same series as the compared trend lines (detail trend lines, lowest, highest and points [$0]) |
| `Value` | MetricDetailWindow.xaml:174T | Made from compared figures | the four facts of a trend (points, lowest, highest, latest), made from the same series as the compared trend lines (detail trend lines, lowest, highest and points [$0]) |
| `ProjectDrilldownCountText` | MetricDetailWindow.xaml:200T | Made from compared figures | the number of rows in the table under it; each row is compared (and for two tables the count itself: detail delivery risk, rows listed [n]; detail critical trend, jobs listed [n]) |
| `Wbs1` | MetricDetailWindow.xaml:238B,510B,618B,724B,835B,946B,1049B,1152B,1252B | Not a figure | the row's key: the job, invoice, account, company or month |
| `ProjectName` | MetricDetailWindow.xaml:239B,725B,836B,947B,1050B,1153B,1253B | Made from compared figures | the job's name and PM beside its row: the same job's name and PM are compared in 1 Overview / {scope} / grid Name [n] and grid Project Manager [n] |
| `Pm` | MetricDetailWindow.xaml:240B,726B,837B,948B,1051B,1154B,1254B | Made from compared figures | the job's name and PM beside its row: the same job's name and PM are compared in 1 Overview / {scope} / grid Name [n] and grid Project Manager [n] |
| `OverByHoursText` | MetricDetailWindow.xaml:241B | Compared | 2 Executive / {scope} / Over budget by job, hours over [h] |
| `PercentEngUsedText` | MetricDetailWindow.xaml:248B | Compared | 2 Executive / {scope} / detail over budget, engineering used [r] |
| `PercentBilledWithUnpostedText` | MetricDetailWindow.xaml:255B,740B,848B | Compared | 2 Executive / {scope} / detail over budget, % billed [r]; detail backlog, % billed [r]; detail billings, % billed [r] |
| `ProjectPageText` | MetricDetailWindow.xaml:274T | Not a figure | a title, the written definition, the query text or the page counter of a table |
| `CashAccountsCountText` | MetricDetailWindow.xaml:304T | Made from compared figures | the number of rows in the table under it; each row is compared (and for two tables the count itself: detail delivery risk, rows listed [n]; detail critical trend, jobs listed [n]) |
| `Company` | MetricDetailWindow.xaml:341B | Not a figure | the row's key: the job, invoice, account, company or month |
| `Account` | MetricDetailWindow.xaml:342B | Not a figure | the row's key: the job, invoice, account, company or month |
| `Org` | MetricDetailWindow.xaml:343B | Not a figure | the row's key: the job, invoice, account, company or month |
| `Currency` | MetricDetailWindow.xaml:344B | Compared | 2 Executive / firm-wide / detail cash by account, currency [n] |
| `BalanceText` | MetricDetailWindow.xaml:345B,630B | Compared | 2 Executive / firm-wide / Cash by account [$]; detail invoice, balance [$] |
| `CashHistoryCountText` | MetricDetailWindow.xaml:375T | Made from compared figures | the number of rows in the table under it; each row is compared (and for two tables the count itself: detail delivery risk, rows listed [n]; detail critical trend, jobs listed [n]) |
| `PeriodText` | MetricDetailWindow.xaml:412B | Not a figure | the row's key: the job, invoice, account, company or month |
| `TotalText` | MetricDetailWindow.xaml:413B,513B | Compared | 2 Executive / firm-wide / Cash month-ends [$]; AR by job, total [$] |
| `CadText` | MetricDetailWindow.xaml:420B | Compared | 2 Executive / firm-wide / detail cash month-ends, CAD column [$] |
| `UsaText` | MetricDetailWindow.xaml:427B | Compared | 2 Executive / firm-wide / detail cash month-ends, USA column [$] |
| `BccText` | MetricDetailWindow.xaml:434B | Compared | 2 Executive / firm-wide / detail cash month-ends, BCC column [$] |
| `ArOutstandingCountText` | MetricDetailWindow.xaml:466T | Made from compared figures | the number of rows in the table under it; each row is compared (and for two tables the count itself: detail delivery risk, rows listed [n]; detail critical trend, jobs listed [n]) |
| `ArAgingSummaryText` | MetricDetailWindow.xaml:472T | Compared | 2 Executive / firm-wide / detail AR summary line [$0]; detail AR summary line share [%1] |
| `ProjectName` | MetricDetailWindow.xaml:511B,619B | Compared | 2 Executive / firm-wide / detail AR by job, name [n] |
| `Pm` | MetricDetailWindow.xaml:512B,620B | Compared | 2 Executive / firm-wide / detail AR by job, PM [n] |
| `CurrentText` | MetricDetailWindow.xaml:518B | Compared | 2 Executive / firm-wide / AR by job, 0-30 [$] |
| `Aged31To60Text` | MetricDetailWindow.xaml:523B | Compared | 2 Executive / firm-wide / AR by job, 31-60 [$] |
| `Aged61To90Text` | MetricDetailWindow.xaml:528B | Compared | 2 Executive / firm-wide / AR by job, 61-90 [$] |
| `Aged90PlusText` | MetricDetailWindow.xaml:533B | Compared | 2 Executive / firm-wide / AR by job, 90+ [$] |
| `OldestDateText` | MetricDetailWindow.xaml:538B | Compared | 2 Executive / firm-wide / detail AR by job, oldest invoice date [n] |
| `ArPageText` | MetricDetailWindow.xaml:551T | Not a figure | a title, the written definition, the query text or the page counter of a table |
| `ArInvoiceCountText` | MetricDetailWindow.xaml:580T | Made from compared figures | the number of rows in the table under it; each row is compared (and for two tables the count itself: detail delivery risk, rows listed [n]; detail critical trend, jobs listed [n]) |
| `Invoice` | MetricDetailWindow.xaml:621B | Not a figure | the row's key: the job, invoice, account, company or month |
| `ClientDisplay` | MetricDetailWindow.xaml:622B | Compared | 2 Executive / firm-wide / detail invoice, client [n] |
| `InvoiceDateText` | MetricDetailWindow.xaml:623B | Compared | 2 Executive / firm-wide / detail invoice, invoice date [n] |
| `DueDateText` | MetricDetailWindow.xaml:624B | Compared | 2 Executive / firm-wide / detail invoice, due date [n] |
| `DaysPastDueText` | MetricDetailWindow.xaml:625B | Compared | 2 Executive / firm-wide / detail invoice, age in days [n] |
| `ArInvoicePageText` | MetricDetailWindow.xaml:647T | Not a figure | a title, the written definition, the query text or the page counter of a table |
| `BacklogCountText` | MetricDetailWindow.xaml:680T | Made from compared figures | the number of rows in the table under it; each row is compared (and for two tables the count itself: detail delivery risk, rows listed [n]; detail critical trend, jobs listed [n]) |
| `BacklogSummaryText` | MetricDetailWindow.xaml:686T | Compared | 2 Executive / {scope} / detail backlog line [$0]; detail backlog line share [%1] |
| `FeeText` | MetricDetailWindow.xaml:727B,845B | Compared | 2 Executive / {scope} / detail backlog, Fee [$]; detail billings, Fee [$] |
| `BilledWithUnpostedText` | MetricDetailWindow.xaml:730B | Compared | 2 Executive / {scope} / detail backlog, Billed [$] |
| `BacklogText` | MetricDetailWindow.xaml:737B | Compared | 2 Executive / {scope} / Backlog by job [$] |
| `BacklogPageText` | MetricDetailWindow.xaml:759T | Not a figure | a title, the written definition, the query text or the page counter of a table |
| `BillingsCountText` | MetricDetailWindow.xaml:791T | Made from compared figures | the number of rows in the table under it; each row is compared (and for two tables the count itself: detail delivery risk, rows listed [n]; detail critical trend, jobs listed [n]) |
| `BillingsSummaryText` | MetricDetailWindow.xaml:797T | Compared | 2 Executive / {scope} / detail billings line [$0]; detail billings line share [%1] |
| `FeeBilledWithUnpostedText` | MetricDetailWindow.xaml:838B | Compared | 2 Executive / {scope} / Billings by job [$] |
| `ContributionText` | MetricDetailWindow.xaml:855B | Compared | 2 Executive / {scope} / Billings by job, share [r] |
| `BillingsPageText` | MetricDetailWindow.xaml:870T | Not a figure | a title, the written definition, the query text or the page counter of a table |
| `BudgetBurnCountText` | MetricDetailWindow.xaml:902T | Made from compared figures | the number of rows in the table under it; each row is compared (and for two tables the count itself: detail delivery risk, rows listed [n]; detail critical trend, jobs listed [n]) |
| `BudgetBurnSummaryText` | MetricDetailWindow.xaml:908T | **NOT COMPARED** | the line above the budget burn table: the burn of the listed projects and how many are over budget |
| `EngHoursText` | MetricDetailWindow.xaml:949B | Compared | 2 Executive / {scope} / detail budget burn, Hours [h] |
| `EngBudgetText` | MetricDetailWindow.xaml:952B | Compared | 2 Executive / {scope} / detail budget burn, Budget [h] |
| `PercentUsedText` | MetricDetailWindow.xaml:955B,1157B | Compared | 2 Executive / {scope} / detail budget burn, % used [r]; detail delivery risk, engineering used [r] |
| `RemainingHoursText` | MetricDetailWindow.xaml:958B,1160B | Compared | 2 Executive / {scope} / detail budget burn, Remaining [h]; detail delivery risk, engineering hours remaining [h] |
| `BudgetBurnPageText` | MetricDetailWindow.xaml:973T | Not a figure | a title, the written definition, the query text or the page counter of a table |
| `UtilizationCountText` | MetricDetailWindow.xaml:1005T | Made from compared figures | the number of rows in the table under it; each row is compared (and for two tables the count itself: detail delivery risk, rows listed [n]; detail critical trend, jobs listed [n]) |
| `UtilizationSummaryText` | MetricDetailWindow.xaml:1011T | Compared | 2 Executive / firm-wide / detail utilization line, hours [h]; detail utilization line, share [%1] |
| `BillableHoursText` | MetricDetailWindow.xaml:1052B | Compared | 2 Executive / firm-wide / Utilization by job, billable [h] |
| `NonBillableHoursText` | MetricDetailWindow.xaml:1055B | Compared | 2 Executive / firm-wide / detail utilization by job, non-billable [h] |
| `TotalHoursText` | MetricDetailWindow.xaml:1058B | Compared | 2 Executive / firm-wide / Utilization by job, total [h] |
| `UtilizationPctText` | MetricDetailWindow.xaml:1061B | Compared | 2 Executive / firm-wide / detail utilization by job, % [r] |
| `UtilizationPageText` | MetricDetailWindow.xaml:1076T | Not a figure | a title, the written definition, the query text or the page counter of a table |
| `DeliveryRiskCountText` | MetricDetailWindow.xaml:1108T | Made from compared figures | the number of rows in the table under it; each row is compared (and for two tables the count itself: detail delivery risk, rows listed [n]; detail critical trend, jobs listed [n]) |
| `DeliveryRiskSummaryText` | MetricDetailWindow.xaml:1114T | Compared | 2 Executive / {scope} / detail delivery risk line [n] |
| `DeliveryRiskText` | MetricDetailWindow.xaml:1155B | Compared | 2 Executive / {scope} / detail delivery risk, level [n] |
| `BudgetStatusText` | MetricDetailWindow.xaml:1156B | Compared | 2 Executive / {scope} / detail delivery risk, budget status [n] |
| `DeliveryRiskPageText` | MetricDetailWindow.xaml:1175T | Not a figure | a title, the written definition, the query text or the page counter of a table |
| `TrendPayerCountText` | MetricDetailWindow.xaml:1207T | Made from compared figures | the number of rows in the table under it; each row is compared (and for two tables the count itself: detail delivery risk, rows listed [n]; detail critical trend, jobs listed [n]) |
| `TrendPayerSummaryText` | MetricDetailWindow.xaml:1213T | Compared | 2 Executive / {scope} / detail invoiced trend line [$0] and share [%1]; detail AR trend line [$0] and share [%1] |
| `PayerName` | MetricDetailWindow.xaml:1251B | Compared | 2 Executive / {scope} / detail invoiced trend rows, Deltek name [n]; detail AR trend rows, Deltek name [n] |
| `AmountText` | MetricDetailWindow.xaml:1255B | Made from compared figures | the Trend Amount column repeats the row's invoiced amount (invoiced trend) or its AR (AR trend), both compared in the columns beside it |
| `BilledText` | MetricDetailWindow.xaml:1258B | Compared | 2 Executive / {scope} / detail invoiced trend rows, invoiced [$]; detail AR trend rows, invoiced [$] |
| `ArVsBilledText` | MetricDetailWindow.xaml:1261B | Compared | 2 Executive / {scope} / detail invoiced trend rows, AR/Invoiced [%1]; detail AR trend rows, AR/Invoiced [%1] |
| `ArOutstandingText` | MetricDetailWindow.xaml:1264B | Compared | 2 Executive / {scope} / detail invoiced trend rows, AR [$]; detail AR trend rows, AR [$] |
| `TrendPayerPageText` | MetricDetailWindow.xaml:1279T | Not a figure | a title, the written definition, the query text or the page counter of a table |
| `TechnicalQueryText` | MetricDetailWindow.xaml:1294T | Not a figure | a title, the written definition, the query text or the page counter of a table |

### Clients: 45 of 51 compared

| Binding or item | Where (file:line; T text, B grid column or trigger, V tooltip or value, M part of a rule, P points of a line) | Outcome | Proof group, or what it is |
|---|---|---|---|
| `ClientCountDisplay` | FinancialsWindow.xaml:1626T | Made from compared figures | a count of the clients listed after the search box: with no search it is two compared figures (4 Clients / Clients [n] and Clients with open AR and no project [n]) |
| `ClientSearchText` | FinancialsWindow.xaml:1634T | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `DataStateMessage` | FinancialsWindow.xaml:1652T | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `ClientsTotalCount` | FinancialsWindow.xaml:1671T | Compared | 4 Clients / Clients [n] |
| `ClientsRepeatCount` | FinancialsWindow.xaml:1673T | Compared | 4 Clients / Repeat clients [n] |
| `ClientsRepeatPercent` | FinancialsWindow.xaml:1674T | Compared | 4 Clients / Repeat clients % [r] |
| `ClientsWithValuedJobCount` | FinancialsWindow.xaml:1674T | Compared | 4 Clients / Clients with a fee or a billing [n] |
| `ClientsLeftOutNote` | FinancialsWindow.xaml:1677T | **NOT COMPARED** | the clients with a project that are not listed, with their projects and active projects |
| `ClientsLifetimeFee` | FinancialsWindow.xaml:1689T | Compared | 4 Clients / Lifetime Fee [$] |
| `ClientsLifetimeBilled` | FinancialsWindow.xaml:1692T | Compared | 4 Clients / Lifetime Billed [$] |
| `ClientsOutstandingRegularDisplay` | FinancialsWindow.xaml:1709T | Compared | 4 Clients / Outstanding AR [$] |
| `ClientsOutstanding90PlusRegularDisplay` | FinancialsWindow.xaml:1712T | Compared | 4 Clients / Outstanding AR 90+ [$] |
| `ClientsOutstandingInCollectionsDisplay` | FinancialsWindow.xaml:1720T | Not a figure | not on the screen: Collections is paused (PausedFeatures.cs:16) and its block and column are hidden |
| `ClientsOutstanding90PlusInCollectionsDisplay` | FinancialsWindow.xaml:1723T | Not a figure | not on the screen: Collections is paused (PausedFeatures.cs:16) and its block and column are hidden |
| `ClientsAtRiskCount` | FinancialsWindow.xaml:1738T | Compared | 4 Clients / Clients at AR risk [n] |
| `ClientsColdCount` | FinancialsWindow.xaml:1751T | Compared | 4 Clients / Cold clients [n] |
| `TopClientName` | FinancialsWindow.xaml:1763T | Compared | 4 Clients / Top client name [n] |
| `TopClientFee` | FinancialsWindow.xaml:1766T | Compared | 4 Clients / Top client fee [$] |
| `TopClientPercentOfTotal` | FinancialsWindow.xaml:1768T | Compared | 4 Clients / Top client % of total [r] |
| `HasArRisk` | FinancialsWindow.xaml:1803B | Compared | 4 Clients / grid AR RISK mark [n] |
| `IsCold` | FinancialsWindow.xaml:1806B | Compared | 4 Clients / grid COLD mark [n] |
| `ClientName` | FinancialsWindow.xaml:1837T,1837T | **NOT COMPARED** | the client's name in the list and above the opened client |
| `ProjectCount` | FinancialsWindow.xaml:1842B | Compared | 4 Clients / grid Projects [n] |
| `ActiveProjectCount` | FinancialsWindow.xaml:1849B | Compared | 4 Clients / grid Active projects [n] |
| `TenureDisplay` | FinancialsWindow.xaml:1856B | Compared | 4 Clients / grid Tenure, years [2dp]; grid Tenure start [d] |
| `LastActivityDisplay` | FinancialsWindow.xaml:1863B | Compared | 4 Clients / grid Last Activity [n] |
| `LifetimeFee` | FinancialsWindow.xaml:1870B | Compared | 4 Clients / grid Lifetime Fee [$] |
| `AvgFeePerProject` | FinancialsWindow.xaml:1883B | Compared | 4 Clients / grid Average fee [$] |
| `PercentBilledWithUnposted` | FinancialsWindow.xaml:1890B | Compared | 4 Clients / grid % Billed [r] |
| `LifetimeMultiplierTier` | FinancialsWindow.xaml:1920B,1923B,1926B,1938B | Compared | 4 Clients / grid Multiplier colour [n] |
| `LifetimeMultiplier` | FinancialsWindow.xaml:1936V | Compared | 4 Clients / grid Multiplier [r] |
| `LifetimeMarginTier` | FinancialsWindow.xaml:1968B,1971B,1974B,1986B,2012B,2016B | Compared | 4 Clients / grid Margin colour [n] |
| `LifetimeMargin` | FinancialsWindow.xaml:1984V | Compared | 4 Clients / grid Margin [r] |
| `LifetimeProfitDollars` | FinancialsWindow.xaml:1999B | Compared | 4 Clients / grid Profit [$] |
| `OutstandingRegularDisplay` | FinancialsWindow.xaml:2024B | Compared | 4 Clients / grid Outstanding [$] |
| `OutstandingInCollectionsDisplay` | FinancialsWindow.xaml:2031B,2225B | Not a figure | not on the screen: Collections is paused (PausedFeatures.cs:16) and its block and column are hidden |
| `HasCollectionsExposure` | FinancialsWindow.xaml:2041B,2231B | Not a figure | not on the screen: Collections is paused (PausedFeatures.cs:16) and its block and column are hidden |
| `Outstanding90Plus` | FinancialsWindow.xaml:2049B | Compared | 4 Clients / grid 90+ AR column [$]; grid Outstanding 90+ [$] |
| `SelectedClientHasValue` | FinancialsWindow.xaml:2085B | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `SelectedClient.ClientName` | FinancialsWindow.xaml:2103T | **NOT COMPARED** | the client's name in the list and above the opened client |
| `SelectedClientFxSplit` | FinancialsWindow.xaml:2106T | **NOT COMPARED** | the opened client's US dollars billed, by the year invoiced |
| `SelectedClient.ClientId` | FinancialsWindow.xaml:2109T | Not a figure | the client's Deltek number: the row's key in every comparison |
| `SelectedClient.ProjectCount` | FinancialsWindow.xaml:2111T | Compared | 4 Clients / grid Projects [n] |
| `SelectedClient.ActiveProjectCount` | FinancialsWindow.xaml:2112T | Compared | 4 Clients / grid Active projects [n] |
| `SelectedClient.TenureDisplay` | FinancialsWindow.xaml:2114T | Compared | 4 Clients / grid Tenure, years [2dp]; grid Tenure start [d] |
| `SelectedClient.LifetimeFee` | FinancialsWindow.xaml:2135T | Compared | 4 Clients / grid Lifetime Fee [$] |
| `SelectedClient.LifetimeBilledWithUnposted` | FinancialsWindow.xaml:2143T | Compared | 4 Clients / grid Billed [$] |
| `SelectedClient.PercentBilledWithUnposted` | FinancialsWindow.xaml:2145T | Compared | 4 Clients / grid % Billed [r] |
| `SelectedClient.OutstandingRegularDisplay` | FinancialsWindow.xaml:2155T | Compared | 4 Clients / grid Outstanding [$] |
| `SelectedClient.OutstandingInCollectionsDisplay` | FinancialsWindow.xaml:2159T | Not a figure | not on the screen: Collections is paused (PausedFeatures.cs:16) and its block and column are hidden |
| `SelectedClient.Outstanding90PlusRegularDisplay` | FinancialsWindow.xaml:2168T | Compared | 4 Clients / grid Outstanding 90+ [$] |
| `SelectedClient.Outstanding90PlusInCollectionsDisplay` | FinancialsWindow.xaml:2172T | Not a figure | not on the screen: Collections is paused (PausedFeatures.cs:16) and its block and column are hidden |
| `IsActive` | FinancialsWindow.xaml:2194B | Made from compared figures | a style for an active job; the count of them is compared (4 Clients / grid Active projects [n]) |
| `Wbs1` | FinancialsWindow.xaml:2201B | Not a figure | the job number: the row's key in every comparison |
| `Name` | FinancialsWindow.xaml:2203B | Compared | 4 Clients / client's jobs, Name [n] |
| `OpenDate` | FinancialsWindow.xaml:2205B | Compared | 4 Clients / client's jobs, Opened [n] |
| `Phase` | FinancialsWindow.xaml:2207B | Compared | 4 Clients / client's jobs, Phase [n] |
| `TotalFee` | FinancialsWindow.xaml:2209B | Compared | 4 Clients / client's jobs, Total Fee [$] |
| `FeeBilledWithUnposted` | FinancialsWindow.xaml:2211B | Compared | 4 Clients / client's jobs, Billed [$] |
| `PercentBilledWithUnposted` | FinancialsWindow.xaml:2217B | Compared | 4 Clients / client's jobs, % Billed [r] |
| `OutstandingRegularDisplay` | FinancialsWindow.xaml:2223B | Compared | 4 Clients / client's jobs, Outstanding [$] |
| `Outstanding90Plus` | FinancialsWindow.xaml:2239B | Compared | 4 Clients / client's jobs, 90+ [$] |

### Revenue Forecast: 13 of 14 compared

| Binding or item | Where (file:line; T text, B grid column or trigger, V tooltip or value, M part of a rule, P points of a line) | Outcome | Proof group, or what it is |
|---|---|---|---|
| `ForecastHistoryNote` | FinancialsWindow.xaml:2270T | **NOT COMPARED** | a warning with the billing the history could not place in a month; shown only when there is any |
| `ForecastBaselineDisplay` | FinancialsWindow.xaml:2277T | Compared | 5 Forecast / {scope} / Baseline pace, KOR method, as shown [$0]; Trend a month, KOR method, as shown [$0] |
| `DataStateMessage` | FinancialsWindow.xaml:2332T | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `ForecastTrailing12` | FinancialsWindow.xaml:2369T | Compared | 5 Forecast / {scope} / Trailing 12 months [$] |
| `ForecastTrailing3` | FinancialsWindow.xaml:2399T | Compared | 5 Forecast / {scope} / Trailing 3 months [$] |
| `ForecastBacklogTitle` | FinancialsWindow.xaml:2428T | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `ForecastBacklog` | FinancialsWindow.xaml:2429T | Compared | 5 Forecast / {scope} / Backlog [$] |
| `ForecastBacklogNote` | FinancialsWindow.xaml:2430T | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `ForecastMonthsOfBacklogDisplay` | FinancialsWindow.xaml:2462T | Compared | 5 Forecast / {scope} / Months of runway, KOR method [r] |
| `ForecastRunwayNote` | FinancialsWindow.xaml:2463T | Compared | 5 Forecast / {scope} / Backlog on jobs idle 6 months [$]; Idle share of the backlog as shown [2dp] |
| `ForecastNext3` | FinancialsWindow.xaml:2492T | Compared | 5 Forecast / {scope} / Next 3 months, KOR method [$] |
| `ForecastNext3Span` | FinancialsWindow.xaml:2493T | Compared | 5 Forecast / {scope} / months named on the forecast tiles [n] |
| `ForecastNext12` | FinancialsWindow.xaml:2525T | Compared | 5 Forecast / {scope} / Next 12 months, KOR method [$] |
| `ForecastNext12Span` | FinancialsWindow.xaml:2526T | Compared | 5 Forecast / {scope} / months named on the forecast tiles [n] |
| `Label` | FinancialsWindow.xaml:2576T,2619T,2632T,2665B | Not a figure | the month under a bar: the row's key |
| `Revenue` | FinancialsWindow.xaml:2577T,2606M,2620T,2626M,2667B | Compared | 5 Forecast / {scope} / chart, months billed [$]; chart, months projected, KOR method [$] |
| `Converter={StaticResource` | FinancialsWindow.xaml:2579T,2669B | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |
| `IsActual` | FinancialsWindow.xaml:2593B,2658B | Compared | 5 Forecast / {scope} / chart, months billed [$]; chart, months projected, KOR method [$] |
| `IsPartial` | FinancialsWindow.xaml:2597B | Compared | 5 Forecast / {scope} / chart, month marked partial [n] |
| `DataContext.ForecastChartMaxValue` | FinancialsWindow.xaml:2607M,2627M | Not a figure | words, a switch, a search box, a notice about the read, or the scale of a chart |

### P&L drill lists: 10 of 12 compared

| Binding or item | Where (file:line; T text, B grid column or trigger, V tooltip or value, M part of a rule, P points of a line) | Outcome | Proof group, or what it is |
|---|---|---|---|
| `a line's months (Period, Amount)` | GlProfitLossView.xaml.cs:881 | Compared | 3 GL P&L / {org} / lines by month [$]; 3 Billed P&L / {org} / Revenue, Expenses and Other Income by account and month [$] |
| `a total's contributing lines (Line Item, Current)` | GlProfitLossView.xaml.cs:859 | Compared | 3 GL P&L / {org} / drill contributing lines listed [n]; drill contributing lines, Current [$] |
| `a total's contributing lines (Prior, YTD, TTM, % Rev)` | GlProfitLossView.xaml.cs:864 | Compared | 3 GL P&L / {org} / column Prior [$]; column YTD [$]; column TTM [$]; column PctOfRevenue [r] (the list repeats the table's own cells) |
| `entries of a month: Source, DocumentNo, Account, TransType` | GlProfitLossService.cs:183 | Not a figure | the row's key: the ledger, the document, the account and the kind of entry (the key of drill by document [$]) |
| `entries of a month: Amount` | GlProfitLossService.cs:192 | Compared | 3 GL P&L / {org} / drill by document [$]; drill total [$]; 3 Billed P&L / {org} / drill by document [$]; drill total [$] |
| `entries of a month: Entries` | GlProfitLossService.cs:193 | Compared | 3 GL P&L / {org} / drill entries [n]; 3 Billed P&L / {org} / drill entries [n] |
| `entries of a month: Counterparty` | GlProfitLossService.cs:188 | Compared | 3 GL P&L / {org} / drill counterparty [n]; 3 Billed P&L / {org} / drill counterparty [n] |
| `entries of a month: Date` | GlProfitLossService.cs:186 | **NOT COMPARED** | the date of each listed entry (the latest date of the entries it groups) |
| `entries of a month: Description` | GlProfitLossService.cs:191 | Not a figure | the note typed on the entry in Deltek, shown as typed: free text, not a figure |
| `entries of a month: Period` | GlProfitLossService.cs:185 | Not a figure | the month opened: the row's key |
| `entries of a month: Posted (the mark "not yet in the posted GL")` | GlProfitLossService.cs:200 | Compared | 3 GL P&L / {org} / drill not yet posted [$]; drill posted line [$]; drill lines not explained by posting order [n] |
| `under the title: the number of grouped entries and their total` | GlProfitLossView.xaml.cs:480 | Compared | 3 Billed P&L / {org} / drill rows listed [n]; drill total [$]; 3 GL P&L / {org} / drill rows listed [n]; drill total [$] |
| `under the title: the posted line, what is not yet posted, and in how many entries` | GlProfitLossService.cs:209 | Compared | 3 GL P&L / {org} / drill posted line [$]; drill not yet posted [$] |
| `under the title: the number of entries not yet in the posted GL` | GlProfitLossService.cs:212 | **NOT COMPARED** | how many listed entries are marked as not yet in the posted GL |
| `under the title of a line's months: Current and YTD` | GlProfitLossView.xaml.cs:587 | Compared | 3 GL P&L / {org} / column Current [$]; column YTD [$] |

### Partner Financials, year over year: 13 of 13 compared

| Binding or item | Where (file:line; T text, B grid column or trigger, V tooltip or value, M part of a rule, P points of a line) | Outcome | Proof group, or what it is |
|---|---|---|---|
| `AsOfLabel` | PartnerFinancialsView.xaml:101T | Not a figure | words, the time of the read, or the row's key (a month or a partner) |
| `LastMoPeriodLabel` | PartnerFinancialsView.xaml:104T | Compared | 6 Partner / {year} / months named above the columns [n] |
| `YoyBasisText` | PartnerFinancialsView.xaml:106T,361T | Not a figure | words, the time of the read, or the row's key (a month or a partner) |
| `FxConfigWarning` | PartnerFinancialsView.xaml:109T | Not a figure | words, the time of the read, or the row's key (a month or a partner) |
| `DataContext.LastMoPeriodLabel` | PartnerFinancialsView.xaml:249T | Compared | 6 Partner / {year} / months named above the columns [n] |
| `DataContext.TwoMoAgoPeriodLabel` | PartnerFinancialsView.xaml:254T | Compared | 6 Partner / {year} / months named above the columns [n] |
| `YoyLastYearTotal` | PartnerFinancialsView.xaml:355T | Compared | 6 Partner / {year} / YoY last year total [$] |
| `YoyCurrentYearTotal` | PartnerFinancialsView.xaml:357T | Compared | 6 Partner / {year} / YoY this year total [$] |
| `YoyDifferenceTotalText` | PartnerFinancialsView.xaml:359T | Compared | 6 Partner / {year} / YoY difference, total as shown [$0] |
| `Month` | PartnerFinancialsView.xaml:366B | Not a figure | words, the time of the read, or the row's key (a month or a partner) |
| `LastYear` | PartnerFinancialsView.xaml:367B | Compared | 6 Partner / {year} / YoY last year by month [$] |
| `CurrentYear` | PartnerFinancialsView.xaml:368B | Compared | 6 Partner / {year} / YoY this year by month [$]; YoY months compared [n] |
| `DifferenceText` | PartnerFinancialsView.xaml:369B | Compared | 6 Partner / {year} / YoY DIFF by month as shown [$0] |
| `ChangePercentText` | PartnerFinancialsView.xaml:370B | Compared | 6 Partner / {year} / YoY CHANGE by month as shown [2dp] |
| `PartnerName` | PartnerFinancialsView.xaml:396T,419T | Not a figure | words, the time of the read, or the row's key (a month or a partner) |
| `TotalBilled` | PartnerFinancialsView.xaml:398T | Compared | 6 Partner / {year} / chart, billed by partner [$] |
| `YoyDeltaText` | PartnerFinancialsView.xaml:423T | Compared | 6 Partner / {year} / growth chart by partner as shown [$0] |
| `Tooltip` | PartnerFinancialsView.xaml:443T,456T | Compared | 6 Partner / {year} / 60-month chart, by partner as shown [$0]; 60-month chart totals [$] |
| `MonthLabel` | PartnerFinancialsView.xaml:462T | Not a figure | words, the time of the read, or the row's key (a month or a partner) |
| `YearLabel` | PartnerFinancialsView.xaml:463T | Not a figure | words, the time of the read, or the row's key (a month or a partner) |

### Staff Utilization, calendar and the weeks of one job: 19 of 26 compared

| Binding or item | Where (file:line; T text, B grid column or trigger, V tooltip or value, M part of a rule, P points of a line) | Outcome | Proof group, or what it is |
|---|---|---|---|
| `calendar: the range note and the month's name` | CalendarHeatmapPanel.xaml.cs:43 | Not a figure | words: the dates the calendar covers |
| `hours detail: the status line (jobs and overhead codes listed, weeks shown)` | StaffHoursDetailWindow.xaml.cs:71 | Made from compared figures | a count of the rows listed: each row is compared (job Regular [h]; weeks listed [n]) |
| `weeks of one job: the line under the name (total hours, share of total)` | ProjectWeekDrillDownWindow.xaml.cs:69 | Compared | 8 Staff hours detail / 12 weeks / job Total [h]; job % of total [r]; job Phase [n] |
| `weeks of one job: the status line (weeks shown)` | ProjectWeekDrillDownWindow.xaml.cs:64 | Made from compared figures | a count of the rows listed: each row is compared (one job's weeks, Total [h]) |
| `IsWeekend` | CalendarHeatmapPanel.xaml:100B | Not a figure | a style, or the day of the month (the cell's key) |
| `HasOverhead` | CalendarHeatmapPanel.xaml:103B | Compared | 8 Staff Utilization / calendar / day job is overhead [n] |
| `IsOutsideMonth` | CalendarHeatmapPanel.xaml:106B | Not a figure | a style, or the day of the month (the cell's key) |
| `DayLabel` | CalendarHeatmapPanel.xaml:121T | Not a figure | a style, or the day of the month (the cell's key) |
| `TotalHours` | CalendarHeatmapPanel.xaml:126T | Compared | 8 Staff Utilization / calendar / day hours [h] |
| `IsEmpty` | CalendarHeatmapPanel.xaml:134B,147B,169B | Not a figure | a style, or the day of the month (the cell's key) |
| `BillablePctLabel` | CalendarHeatmapPanel.xaml:157T,161T | Compared | 8 Staff Utilization / calendar / day billable % [r] |
| `TooltipText` | CalendarHeatmapPanel.xaml:182T | Made from compared figures | the jobs of a day and their hours, written in a tooltip or a short label: each is compared (calendar / day hours by job [h], day billable hours [h]) |
| `IsOverhead` | CalendarHeatmapPanel.xaml:191B | Compared | 8 Staff Utilization / calendar / day job is overhead [n] |
| `ShortLabel` | CalendarHeatmapPanel.xaml:198T | Made from compared figures | the jobs of a day and their hours, written in a tooltip or a short label: each is compared (calendar / day hours by job [h], day billable hours [h]) |
| `OverflowLabel` | CalendarHeatmapPanel.xaml:209T,219B | Compared | 8 Staff Utilization / calendar / day jobs behind '+N more' [n] |
| `OverflowTooltip` | CalendarHeatmapPanel.xaml:210T | Made from compared figures | the jobs of a day and their hours, written in a tooltip or a short label: each is compared (calendar / day hours by job [h], day billable hours [h]) |
| `HasOvertime` | ProjectWeekDrillDownWindow.xaml:20B | Not a figure | a style, or the week (the row's key) |
| `WeekLabel` | ProjectWeekDrillDownWindow.xaml:76B | Not a figure | a style, or the week (the row's key) |
| `RegHrs` | ProjectWeekDrillDownWindow.xaml:82B | Compared | 8 Staff hours detail / 12 weeks / one job's weeks, Regular [h] |
| `OvtHrs` | ProjectWeekDrillDownWindow.xaml:88B | Compared | 8 Staff hours detail / 12 weeks / one job's weeks, Overtime [h] |
| `TotalHrs` | ProjectWeekDrillDownWindow.xaml:97B | Compared | 8 Staff hours detail / 12 weeks / one job's weeks, Total [h] |
| `HasOvertime` | StaffHoursDetailWindow.xaml:45B,67B | Not a figure | a style, or the job number (the row's key) |
| `VsTargetStatus` | StaffHoursDetailWindow.xaml:56B,59B | Made from compared figures | a colour set from a compared figure (week vs 37.5 Target [h]) |
| `ProjectName` | StaffHoursDetailWindow.xaml:127B | Compared | 8 Staff hours detail / 12 weeks / job Name [n] |
| `Wbs1` | StaffHoursDetailWindow.xaml:133B | Not a figure | a style, or the job number (the row's key) |
| `Phase` | StaffHoursDetailWindow.xaml:139B | Compared | 8 Staff hours detail / 12 weeks / job Phase [n] |
| `RegHrs` | StaffHoursDetailWindow.xaml:145B | Compared | 8 Staff hours detail / 12 weeks / job Regular [h] |
| `OvtHrs` | StaffHoursDetailWindow.xaml:157B | Compared | 8 Staff hours detail / 12 weeks / job Overtime [h] |
| `TotalHrs` | StaffHoursDetailWindow.xaml:172B | Compared | 8 Staff hours detail / 12 weeks / job Total [h] |
| `PctOfTotal` | StaffHoursDetailWindow.xaml:183B | Compared | 8 Staff hours detail / 12 weeks / job % of total [r] |
| `WeekLabel` | StaffHoursDetailWindow.xaml:217B | Compared | 8 Staff hours detail / 12 weeks / weeks listed [n] |
| `RegHrs` | StaffHoursDetailWindow.xaml:229B | Compared | 8 Staff hours detail / 12 weeks / week Regular [h] |
| `OvtHrs` | StaffHoursDetailWindow.xaml:235B | Compared | 8 Staff hours detail / 12 weeks / week Overtime [h] |
| `TotalHrs` | StaffHoursDetailWindow.xaml:250B | **NOT COMPARED** | the Total column of the weeks list |
| `VsTargetDisplay` | StaffHoursDetailWindow.xaml:261B | Compared | 8 Staff hours detail / 12 weeks / week vs 37.5 Target [h] |

### Workload Meeting: 51 of 62 compared

| Binding or item | Where (file:line; T text, B grid column or trigger, V tooltip or value, M part of a rule, P points of a line) | Outcome | Proof group, or what it is |
|---|---|---|---|
| `LastRefreshedDisplay` | WorkloadMeetingWindow.xaml:100T | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `StalenessWarning` | WorkloadMeetingWindow.xaml:101T | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `StatusHint` | WorkloadMeetingWindow.xaml:107T | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `ErrorMessage` | WorkloadMeetingWindow.xaml:140T | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `MyProjectsWarning` | WorkloadMeetingWindow.xaml:150T | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `MeetingHeading` | WorkloadMeetingWindow.xaml:182T | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `MeetingDate` | WorkloadMeetingWindow.xaml:205T | Not a figure | typed into the meeting by staff and kept in KOR's own database; the proof never reads the notes |
| `ActivityText` | WorkloadMeetingWindow.xaml:239T | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `MeetingError` | WorkloadMeetingWindow.xaml:242T | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `IsCurrentMeeting` | WorkloadMeetingWindow.xaml:253B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `MeetingModeToggleLabel` | WorkloadMeetingWindow.xaml:279C | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `IsMeetingMode` | WorkloadMeetingWindow.xaml:286B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `SelectedMeeting` | WorkloadMeetingWindow.xaml:302B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `MeetingNotes` | WorkloadMeetingWindow.xaml:316T,839T | Not a figure | typed into the meeting by staff and kept in KOR's own database; the proof never reads the notes |
| `Label` | WorkloadMeetingWindow.xaml:388T,940T | Compared | 8 Workload Meeting / top list / jobs at each priority [n] |
| `LaterThanWindowText` | WorkloadMeetingWindow.xaml:397T | Compared | 8 Workload Meeting / top list / due later [n] |
| `DeadlinesError` | WorkloadMeetingWindow.xaml:404T | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `JobNamesError` | WorkloadMeetingWindow.xaml:407T | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `ShowNoPrioritiesYet` | WorkloadMeetingWindow.xaml:417B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `NextDeadline.DateText` | WorkloadMeetingWindow.xaml:445T | Compared | 8 Workload Meeting / top list / due in the window, date [n] |
| `PriorityLabel` | WorkloadMeetingWindow.xaml:451T | Compared | 8 Workload Meeting / top list / jobs at each priority [n]; {scope} / job Priority [n] |
| `Wbs1` | WorkloadMeetingWindow.xaml:456T,994B | Not a figure | the job number: the row's key in every comparison |
| `ProjectName` | WorkloadMeetingWindow.xaml:457T | Compared | 8 Workload Meeting / top list / job name [n] |
| `PmName` | WorkloadMeetingWindow.xaml:461T | Compared | 8 Workload Meeting / top list / job PM [n] |
| `DraftingManagerName` | WorkloadMeetingWindow.xaml:466T | Compared | 8 Workload Meeting / top list / job drafting manager [n] |
| `NextDeadline.What` | WorkloadMeetingWindow.xaml:471T,1008T | Compared | 8 Workload Meeting / {scope} / job Next Due deliverable [n] |
| `PastNotCompletedText` | WorkloadMeetingWindow.xaml:474T | Compared | 8 Workload Meeting / {scope} / job past, not completed [n] |
| `PastNotCompletedCount` | WorkloadMeetingWindow.xaml:480B,1013T | Compared | 8 Workload Meeting / {scope} / job past, not completed [n] |
| `Notes` | WorkloadMeetingWindow.xaml:490T | Not a figure | typed into the meeting by staff and kept in KOR's own database; the proof never reads the notes |
| `ShowNothingDue` | WorkloadMeetingWindow.xaml:530B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `NoDeadlineTitle` | WorkloadMeetingWindow.xaml:545T | Compared | 8 Workload Meeting / top list / no deadline, count as shown [n]; no deadline, jobs [n] |
| `NoDeadlineNote` | WorkloadMeetingWindow.xaml:547T | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `IsPhaseAll` | WorkloadMeetingWindow.xaml:592B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `IsPhaseSD` | WorkloadMeetingWindow.xaml:595B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `IsPhasDD` | WorkloadMeetingWindow.xaml:598B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `IsPhaseCD` | WorkloadMeetingWindow.xaml:601B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `IsPhaseCA` | WorkloadMeetingWindow.xaml:604B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `IsSortPrioritisedUnbilled` | WorkloadMeetingWindow.xaml:612B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `IsSortFee` | WorkloadMeetingWindow.xaml:615B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `IsSortUnbilled` | WorkloadMeetingWindow.xaml:618B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `IsSortName` | WorkloadMeetingWindow.xaml:621B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `IsSortAtRisk` | WorkloadMeetingWindow.xaml:624B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `IsWatchlistOnly` | WorkloadMeetingWindow.xaml:631B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `IsAllActive` | WorkloadMeetingWindow.xaml:635B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `EngRate` | WorkloadMeetingWindow.xaml:652T | Compared | 8 Workload Meeting / {scope} / budget rates, KOR settings [$] |
| `DraftRate` | WorkloadMeetingWindow.xaml:656T | Compared | 8 Workload Meeting / {scope} / budget rates, KOR settings [$] |
| `CombinedRate` | WorkloadMeetingWindow.xaml:660T | Compared | 8 Workload Meeting / {scope} / budget rates, KOR settings [$] |
| `TargetBilling` | WorkloadMeetingWindow.xaml:664T | Compared | 8 Workload Meeting / {scope} / budget rates, KOR settings [$] |
| `ProjectSearchText` | WorkloadMeetingWindow.xaml:683T | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `IsGroupByPm` | WorkloadMeetingWindow.xaml:689B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `GroupByDraftingManager` | WorkloadMeetingWindow.xaml:693B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `GroupByDrafter` | WorkloadMeetingWindow.xaml:697B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `DataStateMessage` | WorkloadMeetingWindow.xaml:700T | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `ExpandIcon` | WorkloadMeetingWindow.xaml:729T | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `PmName` | WorkloadMeetingWindow.xaml:735T | Not a figure | the name of the group (a PM, a drafting manager or a drafter): the key of the group's comparisons |
| `ProjectCount` | WorkloadMeetingWindow.xaml:736T | Compared | 8 Workload Meeting / {scope} / PM group jobs [n]; drafting manager group jobs [n]; drafter group jobs [n] |
| `PrioritisedSummary` | WorkloadMeetingWindow.xaml:741T | Compared | 8 Workload Meeting / {scope} / PM group prioritised jobs [n]; PM group prioritised fee [$]; PM group prioritised unbilled [$] |
| `TotalFee` | WorkloadMeetingWindow.xaml:748T | Compared | 8 Workload Meeting / {scope} / PM group fee [$]; drafting manager group fee [$] |
| `TotalUnbilled` | WorkloadMeetingWindow.xaml:752T | Compared | 8 Workload Meeting / {scope} / PM group unbilled [$]; drafter group unbilled [$] |
| `TotalEngHrs` | WorkloadMeetingWindow.xaml:757T | Compared | 8 Workload Meeting / {scope} / PM group eng hours [h] |
| `TotalEngBudget` | WorkloadMeetingWindow.xaml:759T | Compared | 8 Workload Meeting / {scope} / PM group eng budget [h] |
| `TotalDraftHrs` | WorkloadMeetingWindow.xaml:765T | Compared | 8 Workload Meeting / {scope} / PM group draft hours [h] |
| `TotalDraftBudget` | WorkloadMeetingWindow.xaml:767T | Compared | 8 Workload Meeting / {scope} / PM group draft budget [h] |
| `NothingRated` | WorkloadMeetingWindow.xaml:779B,794B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `AtRiskOrCriticalCount` | WorkloadMeetingWindow.xaml:782B,798B,799V | Compared | 8 Workload Meeting / {scope} / PM group at risk or critical [n] |
| `MeetingPanel.IsCurrentMeeting` | WorkloadMeetingWindow.xaml:853V | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `MeetingPriority` | WorkloadMeetingWindow.xaml:857B,968B | Compared | 8 Workload Meeting / {scope} / job Priority [n] |
| `MeetingPanel.AllowsNotesWithoutPriority` | WorkloadMeetingWindow.xaml:858B,969B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `MeetingPriorityColorHex` | WorkloadMeetingWindow.xaml:876V | Made from compared figures | the colour of a compared figure (job Priority [n]) |
| `ConfidenceLevel` | WorkloadMeetingWindow.xaml:879B,882B,885B,888B,1345B,1348B,1351B,1354B,1366B,1369B,1373B,1377B | **NOT COMPARED** | the delivery risk of each job in the list, as a word and a colour |
| `Source.HotlistSyncError` | WorkloadMeetingWindow.xaml:908T | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `Source.IsHotlistSyncing` | WorkloadMeetingWindow.xaml:912B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `Source.HasHotlistError` | WorkloadMeetingWindow.xaml:916B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `HasMeetingNotes` | WorkloadMeetingWindow.xaml:982B | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `Name` | WorkloadMeetingWindow.xaml:995B | Made from compared figures | the list repeats the job's name and PM (PmProjectRow, from the Overview's row): compared in 1 Overview / {scope} / grid Name [n] and grid Project Manager [n] |
| `NextDeadlineTooltip` | WorkloadMeetingWindow.xaml:1001T | Made from compared figures | a tooltip of two compared figures (job Next Due date [n], job Next Due deliverable [n]) |
| `NextDeadline.DateText` | WorkloadMeetingWindow.xaml:1007T | Compared | 8 Workload Meeting / {scope} / job Next Due date [n] |
| `Phase` | WorkloadMeetingWindow.xaml:1019B | Compared | 8 Workload Meeting / {scope} / job Phase [n] |
| `DraftingSoftware` | WorkloadMeetingWindow.xaml:1021B | Compared | 8 Workload Meeting / {scope} / job CAD/Revit [n] |
| `Fee` | WorkloadMeetingWindow.xaml:1022B | Compared | 8 Workload Meeting / {scope} / job Fee [$] |
| `OriginalFee` | WorkloadMeetingWindow.xaml:1032B | Compared | 8 Workload Meeting / {scope} / job Original fee [$] |
| `ExtraFee` | WorkloadMeetingWindow.xaml:1036B | Compared | 8 Workload Meeting / {scope} / job Extra fee [$] |
| `EarnedFee` | WorkloadMeetingWindow.xaml:1040B | Compared | 8 Workload Meeting / {scope} / job Earned [$] |
| `LaborCost` | WorkloadMeetingWindow.xaml:1044B | Compared | 8 Workload Meeting / {scope} / job Labour cost [$] |
| `PercentBilledOfOriginalText` | WorkloadMeetingWindow.xaml:1048B | Compared | 8 Workload Meeting / {scope} / job % of Orig [r] |
| `BilledToEarnedText` | WorkloadMeetingWindow.xaml:1052B | Compared | 8 Workload Meeting / {scope} / job Billed / earned [r] |
| `BilledToCostText` | WorkloadMeetingWindow.xaml:1056B | Compared | 8 Workload Meeting / {scope} / job Billed / cost [r] |
| `PercentBilledWithUnpostedText` | WorkloadMeetingWindow.xaml:1074T | Compared | 8 Workload Meeting / {scope} / job % billed [r] |
| `PercentBilledWithUnpostedBarColor` | WorkloadMeetingWindow.xaml:1079V | Made from compared figures | a colour or a mark set from a compared figure (job % billed [r], job Eng remaining [h], job Draft remaining [h]) |
| `HasUnpostedBilling` | WorkloadMeetingWindow.xaml:1081B | Made from compared figures | a colour or a mark set from a compared figure (job % billed [r], job Eng remaining [h], job Draft remaining [h]) |
| `Pm` | WorkloadMeetingWindow.xaml:1094B | Made from compared figures | the list repeats the job's name and PM (PmProjectRow, from the Overview's row): compared in 1 Overview / {scope} / grid Name [n] and grid Project Manager [n] |
| `DraftingManager` | WorkloadMeetingWindow.xaml:1104B | Compared | 8 Workload Meeting / {scope} / job Drafting Mgr [n] |
| `EngHrs` | WorkloadMeetingWindow.xaml:1112B | Compared | 8 Workload Meeting / {scope} / job Eng hours [h] |
| `EngBudgetDisplay` | WorkloadMeetingWindow.xaml:1131T | Compared | 8 Workload Meeting / {scope} / job Eng budget [h] |
| `BudgetTooltip` | WorkloadMeetingWindow.xaml:1131T,1217T | **NOT COMPARED** | the tooltip of a job's hours budget: how the budget was made, with the number of similar jobs when it was made from them |
| `IsEngBudgetEstimated` | WorkloadMeetingWindow.xaml:1137B | Not a figure | a mark that the budget is an estimate: the same for every job (PmProjectRow.cs:278), KOR keeps no hours budget in Deltek |
| `EngPercentText` | WorkloadMeetingWindow.xaml:1162T | Compared | 8 Workload Meeting / {scope} / job Eng % [r] |
| `RemainingEngText` | WorkloadMeetingWindow.xaml:1180T | Compared | 8 Workload Meeting / {scope} / job Eng remaining [h] |
| `IsEngOverBudget` | WorkloadMeetingWindow.xaml:1187B | Made from compared figures | a colour or a mark set from a compared figure (job % billed [r], job Eng remaining [h], job Draft remaining [h]) |
| `DraftHrs` | WorkloadMeetingWindow.xaml:1198B | Compared | 8 Workload Meeting / {scope} / job Draft hours [h] |
| `DraftBudgetDisplay` | WorkloadMeetingWindow.xaml:1217T | Compared | 8 Workload Meeting / {scope} / job Draft budget [h] |
| `IsDraftBudgetEstimated` | WorkloadMeetingWindow.xaml:1223B | Not a figure | a mark that the budget is an estimate: the same for every job (PmProjectRow.cs:278), KOR keeps no hours budget in Deltek |
| `DraftPercentText` | WorkloadMeetingWindow.xaml:1248T | Compared | 8 Workload Meeting / {scope} / job Draft % [r] |
| `RemainingDraftText` | WorkloadMeetingWindow.xaml:1266T | Compared | 8 Workload Meeting / {scope} / job Draft remaining [h] |
| `IsDraftOverBudget` | WorkloadMeetingWindow.xaml:1273B | Made from compared figures | a colour or a mark set from a compared figure (job % billed [r], job Eng remaining [h], job Draft remaining [h]) |
| `InspHrs` | WorkloadMeetingWindow.xaml:1284B | Compared | 8 Workload Meeting / {scope} / job Insp hours [h] |
| `TotalInspections` | WorkloadMeetingWindow.xaml:1293B | Compared | 8 Workload Meeting / {scope} / job # Insp [n] |
| `LastMonthInspections` | WorkloadMeetingWindow.xaml:1301B | Compared | 8 Workload Meeting / {scope} / job # Insp last month [n] |
| `FeePerHours` | WorkloadMeetingWindow.xaml:1309B | Compared | 8 Workload Meeting / {scope} / job Fee per hour [$] |
| `BilledPerHoursWithUnposted` | WorkloadMeetingWindow.xaml:1318B | Compared | 8 Workload Meeting / {scope} / job Billed per hour [$] |
| `DeliveryRiskTooltip` | WorkloadMeetingWindow.xaml:1339T | Not a figure | words, a switch, a search box, the time of the read or a notice about it |
| `DeliveryRisk` | WorkloadMeetingWindow.xaml:1361T | **NOT COMPARED** | the delivery risk of each job in the list, as a word and a colour |

### Inspections: 18 of 19 compared

| Binding or item | Where (file:line; T text, B grid column or trigger, V tooltip or value, M part of a rule, P points of a line) | Outcome | Proof group, or what it is |
|---|---|---|---|
| `Status` | InspectionsWindow.xaml:69T | Not a figure | words, a notice about the read, or the row's key (a month or a job) |
| `UnavailableBanner` | InspectionsWindow.xaml:77T | Not a figure | words, a notice about the read, or the row's key (a month or a job) |
| `BookingsTotalText` | InspectionsWindow.xaml:86T | Compared | 8 Inspections / default range / Bookings [n] |
| `Source={x:Static` | InspectionsWindow.xaml:88T,98T,108T | Not a figure | words, a notice about the read, or the row's key (a month or a job) |
| `BookingsNote` | InspectionsWindow.xaml:90T | Not a figure | words, a notice about the read, or the row's key (a month or a job) |
| `DaysChargedTotalText` | InspectionsWindow.xaml:96T | Compared | 8 Inspections / default range / Days charged [n] |
| `DaysChargedNote` | InspectionsWindow.xaml:100T | Not a figure | words, a notice about the read, or the row's key (a month or a job) |
| `ReportsTotalText` | InspectionsWindow.xaml:106T | Compared | 8 Inspections / default range / Reports [n] |
| `ReportsNote` | InspectionsWindow.xaml:110T | Made from compared figures | names the months that have no reports list; such a month's Reports is compared as none (month Reports [n]) |
| `OverAllowanceText` | InspectionsWindow.xaml:114T | Compared | 8 Inspections / default range / Jobs over their allowance [n] |
| `Tooltip` | InspectionsWindow.xaml:149T | Compared | 8 Inspections / default range / month Bookings [n]; month Days charged [n]; month Reports [n] |
| `ValueText` | InspectionsWindow.xaml:150T | Compared | 8 Inspections / default range / month Bookings [n]; month Days charged [n]; month Reports [n] |
| `Label` | InspectionsWindow.xaml:158T | Not a figure | words, a notice about the read, or the row's key (a month or a job) |
| `MonthLabel` | InspectionsWindow.xaml:171B | Not a figure | words, a notice about the read, or the row's key (a month or a job) |
| `Bookings` | InspectionsWindow.xaml:172B | Compared | 8 Inspections / default range / month Bookings [n] |
| `DaysCharged` | InspectionsWindow.xaml:173B | Compared | 8 Inspections / default range / month Days charged [n] |
| `ReportsText` | InspectionsWindow.xaml:174B | Compared | 8 Inspections / default range / month Reports [n] |
| `Project` | InspectionsWindow.xaml:186B | Not a figure | words, a notice about the read, or the row's key (a month or a job) |
| `Name` | InspectionsWindow.xaml:187B | Compared | 8 Inspections / default range / project Name [n] |
| `Bookings` | InspectionsWindow.xaml:188B | Compared | 8 Inspections / default range / project Bookings [n] |
| `DaysCharged` | InspectionsWindow.xaml:189B | Compared | 8 Inspections / default range / project Days charged [n] |
| `Reports` | InspectionsWindow.xaml:190B | Compared | 8 Inspections / default range / project Reports [n] |
| `Gap` | InspectionsWindow.xaml:191B | Compared | 8 Inspections / default range / project Gap [n] |
| `IncludedText` | InspectionsWindow.xaml:199B | Compared | 8 Inspections / default range / project Included [h] |
| `UsedText` | InspectionsWindow.xaml:206B | Compared | 8 Inspections / default range / project Used to date [n] |
| `LeftText` | InspectionsWindow.xaml:213B | Compared | 8 Inspections / default range / project Left [h] |
| `Flag` | InspectionsWindow.xaml:220B | Compared | 8 Inspections / default range / project Flag [n]; Projects flagged [n] |
