# Financials second review - lead's ledger, part 3 (Analytics, grades, Staff, Partner), 21 Dec 2026

Source: CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-RESPONSE-3.md. A read-only helper checked every claim against dd893fd0. Its verdicts are
claims until the worker who fixes an item has read the code. CLEANUP items wait until after V42 (Ian, #157880).

I read all 71 rows and bullets against the working files at HEAD dd893fd0. Nothing was run, so likelihoods are judged from code. Paths are under `C:\VIsual Studio Projects\Operations-fin-audit\`.

Short names:
- **PAS / EAS / EPS** = ProjectAnalyticsService / EmployeeAnalyticsService / EmployeePerformanceService
- **PMS** = PmPerformanceService
- **VM / Win** = HistoricalAnalyticsViewModel.cs / HistoricalAnalyticsWindow.xaml
- **PF** = PartnerFinancialsViewModel.cs
- **Staff** = StaffUtilizationWindow.xaml.cs

## 1. WRONG + TRUE

Format: id | file:line | what the user sees | likelihood | smallest fix (files) | moves a grade?

**Kor.Operations.Business/Analytics**
1. D29 | EAS:127 `|| approvedLinks.ContainsKey(row.SourceEmployeeId)` | A linked person who has left is still graded and shifts the role's typical | rare; next linked leaver | Use the active IDs from the existing `LoadEmployeeIds` (EAS) | **YES**
2. D31 | PAS:117, no TransDate bound | Future-dated hours lower a job's $/h (a code comment counts 6 such lines on 20 Dec) | rare, tiny | Add EAS:88's bound (PAS). FinancialsService.cs has no such bound, so the Overview would then differ | **YES**
3. D23 | PAS:134, summed by WBS1 | +100 and -100 invoices, both 90+ days, on one job score AR 100. VM:382 says "a credit does not offset an overdue debt" | occasional | Net by invoice, add aged-debit and open-debit columns, use them at PMS:31-32. Or keep per-job netting and fix the text (PAS, AnalyticsModels, PMS) | **PM/DM score**
4. Trust box | GradeTrust.cs:39-45 | Short points omit that the figures come from the earlier fit | common | Append `MeasuredOn` (GradeTrust) | no
5. YoY | YearTrendService.cs:38-39 `: 0` | "Firm Bill% 0%" for years with no time records | common if pre-2020 years are listed | Nullable, with a dash (YearTrendService, YearTrendRow, Win:1107, VM:633) | no
6. D21 | PMS:105-113 | A bill before the open date hides the job's later first bill | rare | Start the search at the opening period (PMS) | no
7. D31 | EAS:298 | Future hours in this quarter enter the trend | rare | Same bound (EAS) | trend only
8. D31 | EPS:124 `> 0` | Jobs with net-negative hours leave the credited fee but not the hours, so $/h reads high | rare | Keep nonzero jobs in the working (EPS) | no
9. D29 | EPS:204 `allEntries.First()` | A renamed, linked person can show the old name | rare | Prefer the row whose source ID is the current ID (EPS) | no

**Kor.Operations.Mcp (/ask)**

10. D29 | EmployeePerformanceTool.cs:58 | Approved links are not applied, so /ask can differ from the screen | common once links exist | Move the link store to Business and pass the links (tool, store, Program.cs) | **YES, /ask only**
11. D20-22 | PmPerformanceTool.cs:46-47, DmPerformanceTool.cs:46-47 | No timelines, so months-to-first-bill is null and "within 6 months" is 0 for everyone | common when asked | Call the existing timeline load and attach (both tools) | no
12. D20-22 | same lines | Ranks all rows; the app defaults to jobs with hours and a fee, so scores differ. `totalFeeBilled` is posted only | common when asked | Apply the same filter and add the inclusive figure (both tools) | **PM/DM score, /ask only**
13. D40 | EAS:196,199 | "Last 12 weeks" reads 85 dates plus future ones; two company rows would double hours | common when asked, small | Bound the dates and use one company row per ID (EAS) | no
14. D28 text | EmployeePerformanceTool.cs:46,121 "since 2020" | Wrong period stated | common when asked | "last 24 months" (tool) | no
15. D28 text | AskService.cs:1019 "last 12 months" | It is four calendar quarters including the partial one | occasional | Reword | no
16. Staff | AskService.cs:1020 | Answers "utilization" with billable %, which is not the screen's Utilization % | occasional | Reword | no

**Kor.Operations.App/PMTools: Analytics and Performance Summary**

17. Projects | Win:452-453 `NetFeePerHr` < `P25FeePerHr`; VM:899,928 is gross | Red rows compare net with gross, so too many turn red | common | Take P25 of the existing `netFeePerHrs` and bind it (VM, Win) | no
18. D35 | VM:435 "from that quarter's hours only"; VM:446 "ALL historical data" | Both false: saved grades are the rolling 24-month grade | common from January, when a second quarter exists | Reword (VM) | no
19. D18/detail | Win:1378-1381,1452; Help:92; Definitions.Historical.cs:103,114; Definitions.PmTools.cs:73,113 | Says budgets come from peers; the default is the target-rate formula. "±50%" is also wrong | common | Reword (those files) | no
20. D24 | Win:328 | "Typical error: ±0% ... 0 jobs"; the "Active jobs" quick pick shows it | common | Make `MedianAbsError` nullable (VM, Win, AnalyticsAiService) | no
21. D34 | VM:409, before the await at 422 | New name over the previous person's figures until the read returns | common, brief | Clear `DetailMetrics` before the await (VM) | no
22. D34 | HistoricalAnalyticsWindow.xaml.cs:154-155 | A late read clears a project just selected | rare | Clear `SelectedRow` before the await | no
23. YoY | VM:631 "this year" | The split is lifetime hours of jobs opened that year | common | Reword (VM) | no
24. D33 | VM:492 | An unmeasured person shows "1.00 (1.00–1.00)" | occasional | Dash when `ValueProjects == 0` (VM, tool) | no
25. D36 | VM:503 | "Not enough hours" while the quarterly read is loading or failed | occasional | Use the loaded/failed flags (VM) | no
26. D27/AI | AnalyticsAiService.cs:28-33 | On Performance Summary the AI gets hidden project-filter totals as "on screen" | occasional | Skip that block in the people view | no
27. Fee Bands | Win:297-299,309-313,1350-1352; VM:576,604 | "0% / 0%" and "$0" with no sample | occasional | Use `SplitText` and nullable medians (VM, Win) | no
28. Velocity | VM:357-358 | Posted-only figures beside inclusive % Billed, not labelled | common | Say "posted" (VM) | no
29. Billing note | Win:1527 "Margin / Cost" | Cost does not use the posted fee | occasional | Drop "Cost" (Win) | no
30. Fee label | Win:307 "FEE EARNED PER HOUR" | It is contract fee, billed or not | common | Relabel (Win) | no
31. Filters | Win:357 "your Data filter"; Win:281 "projects shown" on PM/DM counts | Tooltips name the wrong thing | common, minor | Reword (Win) | no
32. n/a | Win:797,815 | "n/a = under 500" is not the only reason | occasional | Point to the reason (Win) | no
33. D104 | VM:169,553 "half of them are above" | False with ties or an odd count | common, minor | Reword (VM) | no
34. D22 | HistoricalAnalyticsHelpWindow.xaml:141 "same as PM Summary" | DMs are scored on drafting hours | common, minor | Reword | no
35. D19 | Win:530-541 | Margin is unmarked when Cost is incomplete | rare | Reuse the `IsCostIncomplete` trigger (Win) | no
36. PM/DM | VM:334-335 | "0 hrs" delta with no comparable job reads as perfect | rare | Dash on a zero job count (VM) | no
37. Sheet date | GradeReviewSheet.cs:73 `DateTime.Now` | "Months to" today even if the data loaded earlier | rare | Pass the load date (sheet, VM, window) | no
38. D18 | FinancialsService.cs:1886 `pr.Fee > 0` | In peer mode only, hourly-only peers count in Analytics but not on the Overview | rare | Filter after hourly fee is added (FinancialsService) | PM/DM score, peer mode
39. D18 | FinancialsWindow.xaml.cs:87-90 | Recalculate leaves an open Analytics window on old budgets | rare | Say "reopen Analytics" | no
40. D35 | VM:1255 | A failed grade save is only logged; Compensation reads that table | rare | Show it in the status line (VM) | no

**Kor.Operations.App/PMTools: Staff**

41. D41 | Staff:347-348,331; AiContext:55 | No-time staff show red 0% Low billable and $0/h; an all-"No time" search gives the AI 0% utilization | common | Nullable values, blank cells (Staff .cs/.xaml, AiContext, StaffHoursDetailWindow) | no
42. Drill | StaffHoursDetailWindow.xaml.cs:71 | Footer counts vacation and overhead codes as projects | common | "jobs and overhead codes" | no
43. Text | Definitions.StaffUtilization.cs:141 | "Healthy billable workload", but utilization counts all work | common | Reword | no
44. Text | same file:176-177 | OT formula omits special overtime, which the drill includes | occasional | Reword | no
45. Drill | StaffHoursDetailWindow.xaml.cs:90 | "Utilization: " blank for no time or leave | occasional | Show the status | no
46. D42 | Staff:72,229 | Typing in search erases the load error, or shows "Loading..." forever after a failed first load | rare | Keep the error separately (Staff) | no
47. D42 | Staff:142,148 | "Press Refresh to try again" reloads the old period | rare | "Pick X again" (Staff) | no
48. D40 | StaffUtilizationPeriod.cs:44,76 | A window left open overnight starts YTD on 2 January | rare | Compute the YTD start from the load date | no
49. D44 | CalendarHeatmapPanel.xaml.cs:111 | A +4 billable / -4 admin change on one job and day vanishes | rare | Also keep nonzero billable | no

**Kor.Operations.App/Financials: Partner**

50. D73 | PF:502 `lastIdx >= 0 &&` | With nothing billed yet this year, the whole prior year shows as a decline | certain each January until the first bill | Treat -1 in the current year as zero compared months and say so (PF) | no
51. Count | PF:584 `projectRows.Count` | "N projects" includes jobs billed only last year; the tooltip says selected year | common | Count rows with a billed month (PF) | no
52. Sparkline | BillingManagerConverters.cs:18-30, PF:573 | Future months plot as zero, a false drop | common early in the year | Plot to the last billed month (PF, PartnerFinancialsView.xaml) | no
53. Trend text | Definitions.BillingManager.cs:85 "no arrow before June" | The grid prints "->"; the ±5% band is unstated | common, minor | Blank arrow and reword (PF, Definitions) | no
54. D71 | PF:427, empty catch | After a cancelled load the picker's year can differ from the rows | rare | Run the existing rollback there (PF) | no
55. YoY % | PF:281 | Prior -100, current +100 shows -200% | rare | Dash when the prior is not positive (PF) | no

**Outside the 71:** the app excludes six IDs from grading (App.config:212). Neither `Kor.Operations.Mcp/appsettings*.json` sets `EmployeeSummaryExcludedIds`, and McpOptions.cs:35 defaults to empty. Unless the server overrides it, /ask grades those people and its typicals differ. Fix the config; it moves /ask grades.

## 2. D28: measuring both ways

**By date or period**
- Billing: `LoadRevenueTimelineSync` (PAS:252) holds posted billing by job and period, using the same rule as lifetime `FeeBilled`. `LoadAsync` already attaches it, converted to CAD.
- Hours: `Recent*Hrs` (EAS:65-73) are 24-month sums per ID and job. They include former staff, so summing them by WBS1 gives a job's 24-month production hours with no new SQL.
- `LoadQuarterlyEmployeeHoursSync` holds hours by quarter.

**Lifetime sums**
- Posted `FeeBilled` (PAS:97) and job hours (PAS:101-119).
- Unposted billing: PAS:141 sums away the `Period` its inner query has. **This is the only missing input.**
- EPS:86-96 (`BilledPerHour`, `BandMedians`, `ProjectIndex`) uses those lifetime figures. ContributionModel weights teams by recent hours (line 47) but takes its target from the lifetime index (line 72).

**Can the live test be extended?** Yes: `LiveEmployeeSummaryHasOneRowPerPerson` (HistoricalEmployeeSummaryLiveTests.cs:32) already loads everything and prints each grade.

**Smallest change**
1. Add one unposted column to PAS, summed for periods from the cutoff month, and one property on `HistoricalProjectRow`.
2. In the test, copy each project row with `FeeBilled`, `UnpostedFeeBilled`, `EngHrs` and `DraftHrs` replaced by 24-month figures. Leave `Fee` alone so fee bands hold.
3. Call `EmployeePerformanceService.Build` twice and print both scores by `EmployeeId`. No grading code is copied.

**Limits**
- Billing is monthly and hours are daily, so the first month is approximate.
- Bills lag hours, so recent work reads low.
- Ignore career and project-health figures in the second run.
- The test applies no approved links.

## 3. DATA (live question)
- D29: does anyone with time have no EMCompany row or a null status? Both count as active.
- D29: does `EmployeeIdentityLink` exist, and how many rows does it hold?
- D18: do any PR rows have a blank WBS2 and a nonblank WBS3?
- D19: which jobs have billable hours with no cost rate?
- PM/DM: do two manager IDs share a name? Grouping by ID, as Codex suggests, would split one person who has two IDs.
- Partner: do two principals share a display name?

## 4. Counts
Claims read **71 of 71** (30 + 14 + 6 + 5 + 16). After merging repeats and splitting multi-part rows: **TRUE-WRONG 55, TRUE-CLEANUP 18, TRUE-EDGE 13, FALSE 6, DATA 6**. D28's value half, D37 and the D29/D35 save fix are outside these.

- **CLEANUP (18):** test evidence for D30, D32, D45, D97, D98, D99, D100, D103; the 6 duplicate-table rows; the Partner FX rate shown only when provisional; delivery and estimation using different job sets; internal review numbers in explanations; no ID on the grid.
- **EDGE (13):**
  - Contrived input: net-negative discipline over 24 months (EPS:125, would move a grade); +60/-20 across linked IDs (ContributionModel:47, would move a grade); A→B→C links (Ian approves the list); D39 rounding at a cutoff; -200% share on a non-positive period; calendar clamp; D19 opposite unrated hours or a negative rate; case-sensitive self-exclusion.
  - Largely prevented by existing code or data: unbenchmarked job at 1.00×; blank year picker; negative fee outside the bands (the default filter hides it); skipped quarters or older-fit snapshots; trend read before the save ends.

## 5. FALSE
- /ask budgets differ for lack of a peer delegate: SharedOptions.cs:39 `UseTargetRateBudget = true`, and PAS:310 returns before peers.
- Cost is not labelled an estimate: Win:515 "Estimated internal labor cost".
- "This Week" hides that it is rolling: StaffUtilizationWindow.xaml:130 "stay the last 7 and 28 days".
- The 60-month chart hides credits: Definitions.BillingManager.cs:163 "Credits are not stacked; the month's tooltip total is the net."
- Partner definitions blur combined and native currency: lines 176 and 202 state each.
- Excluding a person by one old ID is a fault: EPS:243 "Excluded when ANY of the person's Deltek IDs is on the list". Deliberate; changing it is Ian's call.

## 6. Not checked
- Live data, rendering, callback timing, and whether existing tests pin the wording to be changed.
- MCP settings outside the repo's JSON files.
- Codex's predictions of which tests would fail on the old code. I read the cited tests only in part, so the CLEANUP verdicts on test evidence rest on the passages I opened.
- The internals of `HtmlBriefPdfGenerator` and `CompensationService` beyond its snapshot query.
