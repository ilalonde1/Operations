# Financials before partner release

20 December 2026 · Operations `8961314dc0801f122c60ab047b72387550e49d4e` · Static review for Ian

## 1. Defects

**Hold partner release on the affected paths.** The highest risks are figures under the wrong scope, decisions about individual staff based on inconsistent records, and invoice histories changed or misrepresented during recovery. A clean snapshot on a single day would miss several of these cases. The examples are deliberately small so the failure can be isolated.

| Release decision | Where to start |
|---|---|
| Keep the selected scope attached to the numbers, also after cancellation or partial failure. | D01, D03, D55 |
| Reconcile Analytics with issued amounts and establish the identity and period behind each grade before using it in a review. | D17, D28–D30 |
| Preserve recovery history, fail visibly on read errors and prove an invoice has at most one current owner. | D46–D49 |
| Tie the all-entity P&L drill back to its displayed amount. | D75 |

**106 grouped findings** · 12 BLOCKER · 72 MAJOR · 22 MINOR. A blocker can materially misrepresent money or individual performance, or compromise recovery records. Major means a consequential wrong result, omission or unreliable operation. Minor covers narrower cases, wording and assurance gaps. The ranking is my judgment. A row can group closely related symptoms and tests. These counts are not a count of affected live records.

**What was checked.** 190 of 190 files in the brief’s measured C# and XAML set, totaling 2,471,623 bytes. Financials 68 of 68, named PMTools files 13 of 13, Business 37 of 37, Collections views 6 of 6, test files 66 of 66. The paths exist. The measured set omits the requested client at `Kor.Operations.App/Services/CollectionsClient.cs` and downstream files, including StaffUtilizationWindow.xaml.cs:124 StaffHoursDetailWindow.xaml.cs:211. The inventory below includes 34 additional inputs, bringing the review set to 224 of 224 inventoried source, project, fixture and supporting files. It includes incidental PM test helpers checked for reachability. PMTools/Inspections production code was excluded. The four large XAML files were searched and sampled by range as requested. Earlier documents were checked separately, 5 of 5. Additional point checks outside the inventory, such as the alert rules, MCP registration and home access fallback, are cited where used.

**How to read the evidence.** All Operations code references below use the pinned commit. The file inventory resolves short names. Line numbers are one-based. After context compaction I compared the retained full texts and selected large-markup lines with a second extraction from the pin and checked the line ranges. That check establishes source continuity. It cannot guarantee complete defect discovery. The tests below are proposed red cases, never executed. Conditional inputs, such as two company rows for one employee, are hypotheses about the data. A static counterexample shows what the code would do if that input occurs. The final section lists what remains unverified.

### Opening, scope and Overview

| ID · severity | Input and visible result | Smallest fix | Pre-fix test | Source |
|---|---|---|---|---|
| **D01** BLOCKER | Select All active while a hot-list load is pending. The handler changes scope and cancels the load. The replacement returns immediately at the busy guard. Empty or old rows now sit under the new scope. A switch failing before row replacement retains the old rows. A completion racing cancellation can even persist the old counts under the new scope. | Capture scope and options per request, cancel and await or queue the latest, commit one matching result and revert or mark stale on error. | Pause A, request B, complete A last, then fail a switch back. Assert rows, label, trend key and enabled retry always agree. | FinancialsWindow.xaml.cs:73–102 FinancialsViewModel.cs:379–386,607–627,668–721,831–836 FinancialsWindow.xaml:213–227,328–330 |
| **D02** MAJOR | On first paint a delayed request shows real-looking zeros and no projects. An empty hot list also returns zeros. A loading hint or error is separate from those values. There is no distinct loaded-empty state. | Bind the data surface to an explicit loading, empty, failed or ready state. Name the empty scope and offer All active. | Hold the first task open, then return empty and then throw on retry. Assert three distinct messages and no numeric KPIs before success. | FinancialsViewModel.cs:37,429,621–635,685–698 FinancialsWindow.xaml.cs:49–58 FinancialsWindow.xaml:178–204,360–368,593,645,889 FinancialsService.cs:305–321 |
| **D03** BLOCKER | Open Executive Summary more than five minutes after All active loaded. The standalone call supplies no snapshot and defaults both lookups to Watchlist while the caption still says All Active. Within five minutes a different scope or a failed result can also win the unkeyed cache. A concurrent forced refresh can be dropped. | Pass the committed snapshot, weekly points and scope every time. Key reuse by scope and snapshot version, bypass failures and accept the newest load. | Two scopes with 1 and 3 projects, revisit before and after TTL and overlap refresh. Expect 3 throughout All active. | FinancialsWindow.xaml.cs:148–157 ExecutiveSummaryViewModel.cs:144–159 ExecutiveSummaryService.cs:32,54–83,92–104,143–149 FinancialsService.cs:83–98 FinancialsViewModel.cs:675–681 |
| **D04** MAJOR | A minute-long load is timestamped at start. An optional peer or history query failing can discard even a usable target-rate Overview. A cached snapshot has no age limit within this service instance. | Timestamp successful completion, skip peer query in target mode, isolate optional panels and expire stale snapshots. | Delay and break peers with target mode on. Assert rows still render and the timestamp reflects completion. Advance clock and assert reload. | FinancialsService.cs:87–98,244,289–291,326–344 FinancialsViewModel.cs:635,675–686 FinancialsWindow.xaml:200–204 |
| **D05** MAJOR | Start with UseTargetRateBudget false or switch the radio before recalculating. The mode pill describes the draft setting, potentially the opposite of the rows. Enter 0 for either rate and both budgets collapse. A nonpositive target silently uses the configured fallback. | Initialize from options, validate three positive finite values, show applied mode from the committed snapshot and mark pending changes. | Load peer mode, edit without applying, submit zero and fail a reload. Assert stable labels and hours until a valid commit. | FinancialsViewModel.cs:47,390–396,577–582 FinancialsWindow.xaml:282–288,314–330,525–543 FinancialsWindow.xaml.cs:73–84 FinancialsService.cs:361–363,398–419,1607–1610 |
| **D06** MAJOR | If LaborCode admits distinct strings, source groups 10 and 010 with 2 and 3 hours normalize to one dictionary key and overwrite. An unlisted code such as 90 drops entirely from “all labor codes” and cost. | Accumulate normalized keys, track other hours and cost, or label the exact subset. | Supply those groups plus 4 hours at code 90. Expect 5 engineering and 9 total, with matching costs. | FinancialsService.cs:807–822,840–856,1629–1636,374–390 LaborCodes.cs:12–19 FinancialsWindow.xaml:1141–1142 |
| **D07** MAJOR | Zero budget, 20 engineering hours and zero billed yield 0% burn, no positive gap and a Watch instead of an unbudgeted warning. With zero hours the row can look Healthy. | Use an explicit missing-budget state and exclude undefined percentages from healthy counts. | Zero budget with 0 and 20 hours should never report measurable 0% burn or healthy delivery. | DeliveryConfidenceCalculator.cs:27–34,42–66,78–83 UtilizationRow.cs:35–40,60 DraftUtilizationRow.cs:35–40,60 |
| **D08** MAJOR | Two critical jobs CAD 100 and US 100 at 1.36 show exposure 200 beside headline fees 236. | Apply the snapshot FX at aggregation and label CAD. | Assert critical exposure 236 with no change to row currency. | FinancialsViewModel.cs:776–805 UtilizationRow.cs:61 FinancialsHeadlineCalculator.cs:28–31 FinancialsWindow.xaml:800–806 |
| **D09** MAJOR | Fee 100, posted 40, pending 20 shows 60% but either workbook writes 40%. A background task also enumerates a live WPF collection view while the user can filter or refresh. | Capture visible rows on the dispatcher and export the displayed percentage from that snapshot. | Change filter mid-export and check both sheets against the original visible rows and 60%. | FinancialsWindow.xaml.cs:286–289,338–362,373–397 UtilizationRow.cs:62–63 DraftUtilizationRow.cs:62–63 FinancialsWindow.xaml:1402–1403,1531–1532 |
| **D10** MAJOR | Remove a hot-list job successfully. Row membership, count and fees remain until a refresh. Two rapid clicks also allow the older completion to overwrite newer state. | Disable that row while pending, invalidate and reload the affected scope on confirmation, reconcile timeout. | Remove one of two jobs and reverse completion order on a double click. Assert one request at a time and the actual count and fees. | FinancialsWindow.xaml:925–937 FinancialsWindow.xaml.cs:489–497 HotlistToggle.cs:54–85 FinancialsViewModel.cs:726–738 FinancialsService.cs:87–88 |

### Clients and Revenue Forecast

| ID · severity | Input and visible result | Smallest fix | Pre-fix test | Source |
|---|---|---|---|---|
| **D11** MAJOR | Job transferred from A to B with open invoices of 900 and 100 assigns all 1,000 to the latest client B. The project owner and the debtor can differ. | Attribute receivables by invoice client, keeping fee attribution separate, or explicitly present project-owner exposure. | Two clients on one WBS1 must reconcile to A 900 and B 100 in debtor reporting. | FinancialsService.cs:1181–1205,1231–1246,1284–1287 |
| **D12** MAJOR | Case lookup failure and genuinely empty cases are indistinguishable. A 100 legal invoice becomes regular AR. A matched 100 with an unrelated −60 credit is capped to 40. | Carry lookup status through, show unknown on failure, preserve signed components or label the capped net split. | Compare failure, empty and matched with credit. Require unknown, 0 and gross 100 respectively with net 40. | FinancialsService.cs:256–284,1238–1246,1848 FinancialsWindow.xaml:1967–1971 ExecutiveSummaryService.cs:119–129 |
| **D13** MAJOR | A credit-only client with zero fee, zero billed and −500 balance disappears from the list and totals. A client with only pending billing can vanish too. | Retain nonzero signed balances and pending activity. | Roll up a credit-only client and a pending-only client, assert both survive. | FinancialsService.cs:1314–1317 FinancialsViewModel.cs:95–106 |
| **D14** MAJOR | Hot list contains 100 backlog, another active project 900. “All currently active” and runway use 100 while the pace is firm-wide. The tooltip also infers inadequate backlog from a falling forecast that never uses backlog. | Load all active for the firm metric or label scoped backlog over firm pace. Remove the unsupported diagnosis. | Toggle scope and assert firm backlog stays 1,000 or both labels change. Vary backlog alone and verify projected billings stay fixed. | FinancialsViewModel.cs:43,648,261–264,342 FinancialsWindow.xaml:2220,2343–2347,2377,2440–2444 |
| **D15** MAJOR | Ten 100s and ten 300s give an upper middle of 300 instead of median 200. A trailing 100 is falsely marked partial at 120 instead of passing at 80, changing trailing totals and pace. | Use the existing median routine for the reference too. | Use those twenty months followed by four 100s and expect no partial flags. | FinancialsViewModel.cs:197–217,246–254,351–358 FinancialsWindow.xaml:2474 |
| **D16** MINOR | A missing calendar mapping for a non-YYYYMM period or invalid latest period can silently drop history or generate zero “actual” months. Label accepts 000001 and constructs year zero, which throws. | Validate the year and report unmapped periods or a fallback date on the chart. | Exercise 000001, adjustment period 202613 and a failed calendar lookup. Require a safe label and visible uncertainty. | FinancialsService.cs:1339–1355,1385–1405,1410–1459 PrSummaryPeriod.cs:12–13,20–27 |

### Analytics & Insights and manager grades

| ID · severity | Input and visible result | Smallest fix | Pre-fix test | Source |
|---|---|---|---|---|
| **D17** BLOCKER | Invoice 1,000, posted zero, paid 800 this period. Analytics infers only 200 pending from positive open balances. Overview uses issued invoices. Full payment erases the job from the positive-billing fit and can move peer medians, credits and grades. | Use the same signed invoice ledger basis and posting bridge in both loaders. Keep AR separate. | Hold issued and posted fixed at 1,000 and 0 while varying receipts 0, 800, 1,000. Assert invariant billings, band and credited value. | ProjectAnalyticsService.cs:140–161,228 FinancialsService.cs:645–665 EmployeePerformanceService.cs:86–96 ContributionModel.cs:42–43 |
| **D18** MAJOR | US 18,500 at 1.36 and target 185 gives 100 combined hours on Overview and 136 in Analytics before peers. With three peers Analytics overrides the formula even in target mode. Peer pools also compare raw contract fee versus converted total. | Use the same currency, fee and estimator policy or distinguish a retrospective benchmark explicitly and show both sources. | One US job with zero then three peers under each mode. Reconcile hours for the same named basis. | FinancialsService.cs:369–371,398–418,1671–1677 ProjectAnalyticsService.cs:191–199,242,304–335 HistoricalAnalyticsService.cs:26–28 |
| **D19** MAJOR | A former employee’s 100 hours can cost zero. Non-folded leavers are omitted and folded source IDs may have no active rate. Project hours still include leavers. Margin also uses posted only alongside inclusive Billed. | Load costs separately from the grade roster, flag missing historical rates and label the posting basis. | Add an inactive worker at 50/h and a pending invoice. Assert 5,000 cost or an explicit incomplete status, and an unambiguous margin. | EmployeeAnalyticsService.cs:70–77,182–217 HistoricalAnalyticsViewModel.cs:671–694 AnalyticsModels.cs:162–164 HistoricalAnalyticsWindow.xaml:507–515,527–529 |
| **D20** MAJOR | PM and DM grid show 60% for 40 posted plus 20 pending on 100. Detail shows 40%. | Bind the detail to WeightedPctBilledWithUnposted. | Assert grid and both detail captions equal 60%. | HistoricalAnalyticsWindow.xaml:624,694 HistoricalAnalyticsViewModel.cs:310 PmPerformanceSummaryRow.cs:18–20 |
| **D21** MAJOR | January opening includes July in “first 6 months”, skips credits and drops the fee of an unbilled project with no timeline. January first billing displays a dash. | Use six half-open posting months, net corrections, include eligible zero-billed fees and reserve null for missing first bill. | Two 100 jobs opening Jan 1, first has Jan 50, Feb −10 and July 60, second none. Expect 20% and zero months for the first. | PmPerformanceService.cs:63–92 DmPerformanceService.cs:23 HistoricalAnalyticsViewModel.cs:319–320 |
| **D22** MAJOR | Perfect zero error receives 50 while a 1-hour miss beats a 10-hour miss and scores 100. Two equal positive rates both get zero. Opposite errors cancel before scoring. Missing budgets count healthy. Draft-only jobs are dropped from drafting deltas. DM delivery uses engineering. | Distinguish missing estimates, calculate per-job absolute error before averaging, rank ties together at midpoint and use separate eligible cohorts. State or agree the DM measure. | Use 0, 1, 10 errors, two tied rates, ±100 errors, a draft-only overrun and an unbudgeted project. Require monotone ranks, neutral ties and explicit exclusions. | PmPerformanceService.cs:16–19,38–41 DmPerformanceService.cs:16–19,38–41 PerformanceScoring.cs:12–33 PmPerformanceSummaryRow.cs:61–63 HistoricalAnalyticsViewModel.cs:335–341 |
| **D23** MAJOR | Current 200 with aged credit −100 yields 200/100 AR management. Net negative AR with aged debt gets 100 automatically. | Use a defined debit and credit policy, cap components at 100 and mark no exposure separately. | Assert every component and grade stays in range for mixed credits, no debt and net credit. | PmPerformanceService.cs:41 DmPerformanceService.cs:41 PerformanceScoring.cs:37–41 HistoricalAnalyticsViewModel.cs:342 |
| **D24** MAJOR | Estimate 100 and actual 60 passes at 60% of estimate. Estimate is 67% above actual, outside what the card promises. Typical error is 40% of estimate. Zero comparable jobs also displays 0% accuracy. | Describe actual relative to estimate throughout and render an empty sample as unavailable. | Boundary cases 50, 60, 150, 151 against 100 and an empty cohort. Assert denominator, median and text. | HistoricalAnalyticsWindow.xaml:315–322,894,971 HistoricalAnalyticsViewModel.cs:510,535,841–856 HistoricalAnalyticsHelpWindow.xaml:214 |
| **D25** MINOR | The “Every job” preset can include a 10-hour job, a negative net job, a blank type and a missing year. Positive-only medians omit losses and small jobs. Type and year groups omit unknowns without reconciling counts. | Show eligible count and exclusions, retain signed net returns and add unknown buckets. | Use one of each and assert reported sample sizes, signed median and grouped count reconciliation. | HistoricalAnalyticsViewModel.cs:780–795,812–826,935–936 HistoricalAnalyticsWindow.xaml:302–304 HistoricalAnalyticsViewModel.FilterBar.cs:27 YearTrendService.cs:11–13 |
| **D26** MINOR | Clear all reapplies Has Hours + Fee with no chip. Year before picks 2023 when 2026 and 2023 are the only years, or all years when only one exists. The loaded visible count does not follow later filters. | Say Reset defaults, show the default, use explicit prior-year labels and bind the status count. | Check zero-fee row, gapped years and a search returning one job. | HistoricalAnalyticsViewModel.FilterBar.cs:43–46,76–77,110–123 HistoricalAnalyticsWindow.xaml:263 HistoricalAnalyticsWindow.xaml.cs:86 HistoricalAnalyticsViewModel.cs:700–716,762–763 |
| **D27** MINOR | A 25% median error is formatted as 0 hrs in the AI context. Switching to people can mix the employee distribution with project aggregates. | Emit P0, mark cohort and separate the person and project contexts. | Inspect context for ratio .25 in both views. | AnalyticsAiService.cs:34–35 HistoricalAnalyticsViewModel.cs:848–856,1095–1104,260–270 |

### Performance Summary and review sheet

| ID · severity | Input and visible result | Smallest fix | Pre-fix test | Source |
|---|---|---|---|---|
| **D28** BLOCKER | Two people with identical recent records can differ because a large five-year-old job enters the value component weighted at 0.60. The legend promises two measures over 24 months. The fit has no 2020 lower bound either. | State the separate time windows in the legend, Help and PDF, or explicitly refit on recent data if that is the intended rule. Revalidate before changing the model. | Keep 24 months fixed and add a pre-2020 outlier. Assert the declared windows and resulting inputs. | HistoricalAnalyticsViewModel.cs:169–175,182–184,433 EmployeeAnalyticsService.cs:43,51–52,60–61,70–77 EmployeePerformanceService.cs:108–122,210–215 ContributionModel.cs:37–43,60–63 PerformanceScoring.cs:117–123 |
| **D29** BLOCKER | One active and one unrelated terminated namesake combine into a single scored person. A real name change or multiple active IDs can lose the earlier period. Missing company status counts as active. A single excluded ID removes the whole person. | Resolve through an approved ID crosswalk, surface ambiguous candidates and show source IDs and dates. Use names as review hints. | Two unrelated namesakes must stay separate. Verified renamed IDs must combine. Include unknown status and exclusion cases. | EmployeeAnalyticsService.cs:32–43,70–77,88–96,117–120 EmployeeIdentity.cs:28–44 EmployeePerformanceService.cs:217–234 EmployeeIdentityTests.cs:16–35,60–85 |
| **D30** BLOCKER | Two qualifying EMCompany rows for one ID double 300 hours to 600 and can award a grade. Separately a 100-hour active contributor alongside 900 hours from an unmatched leaver becomes 100% of the modeled team. The 1,000 hours still drive the job rate. | Join one status and hire record per ID. Build teams from all contributors before restricting display, or preserve an unknown share. | Duplicate company row must not change 300 hours or eligibility. Include the leaver and require a 10% modeled share. | EmployeeAnalyticsService.cs:59–77,117–120 EmployeeIdentityTests.cs:85 ContributionModel.cs:37–43,60–63 ProjectAnalyticsService.cs:101–117 EmployeePerformanceService.cs:86–96,186–190 |
| **D31** MAJOR | 490 recent hours plus 20 future hours crosses the 500-hour gate. The trend caps quarter number but accepts future entries within this quarter. Negative production on a separate job is dropped before totaling. | Bound transactions through the as-of day and sum signed adjustments before role and eligibility decisions. | Future hours and a −20 correction against 510 must not create eligibility. | EmployeeAnalyticsService.cs:43,60–68,249–251 EmployeePerformanceService.cs:120–131,186–190 EmployeeTrend.cs:61–76 |
| **D32** MAJOR | 80 project hours and 20 leave give recent 100% and career 80% despite “same measure”. | Accumulate lifetime leave and remove it from the career denominator or label the distinct basis. | One-period career with leave and BD must reconcile. | EmployeePerformanceService.cs:130–131,180–183,227 HistoricalAnalyticsViewModel.cs:428–438 |
| **D33** MAJOR | 500 hours on unbilled work with no fitted team can still earn a grade. Missing effect and both bounds default to 1, giving a zero-width “likely range”. An absent band can print 1.00× typical. A former engineer with career hours and no recent production is called Inspector. | Mark unsupported effect, band and range as unavailable, suppress unsupported grades or distinguish imputed values, and use “No recent production”. | One eligible-hours worker with no billed sample and one inactive producer should show no measured certainty or inferred occupation. | EmployeePerformanceService.cs:151–158,187–214,232 PerformanceScoring.cs:103–124 GradeReviewSheet.cs:25–27,60–62 GradeTrust.cs:27–30 |
| **D34** MAJOR | Select A then B while A’s history is slow. A can replace B’s metrics after the B title and export selection are set. Changing views does not cancel the old completion. | Guard publication with a selection generation and current view. Clear old metrics on selection. | Complete B before A and switch views mid-load. Assert title, evidence and PDF subject always match. | HistoricalAnalyticsViewModel.cs:362–380,487 HistoricalAnalyticsWindow.xaml.cs:50–58,126–130,155–161 |
| **D35** MAJOR | “Latest Quarter” claims quarter-only hours and calls the grid cumulative career. Each filter pass can upsert the same mixed-window grade at quarter start, including deletes for ungraded people. Two saved rows could be nonconsecutive. Trajectory can disagree with the separate billable trend. | Label as dated rolling snapshots, version the rule, remove quarter-only claims and write once per data refresh outside filtering. | Change filters ten times and provide two snapshots six months apart. Assert one save and accurate dates and basis. | HistoricalAnalyticsViewModel.cs:379–409,468,755,1086–1092,1110–1127 EmployeeScoreSnapshotStore.cs:30–57 EmployeeTrend.cs:75–91 |
| **D36** MINOR | A quarterly query exception leaves Help saying loading. A snapshot failure silently drops one part of detail. | Publish separate failed, insufficient and complete states with retry. | Throw each provider independently and check terminal text. | HistoricalAnalyticsWindow.xaml.cs:89–99 HistoricalAnalyticsViewModel.cs:585–597,413 EmployeeSummaryRow.cs:62–66 |
| **D37** MAJOR | Two people with the same printable name or two reruns on one day target the same confidential PDF path. A successful second render overwrites the first. | Add a unique identifier and revision, avoid silent replacement and show the destination before opening. | Generate twice for two names that sanitize identically and assert separate paths. | HistoricalAnalyticsWindow.xaml.cs:155–169 GradeReviewSheet.cs:70–75,97–100 HtmlBriefPdfGenerator.cs:406–415 |
| **D38** MINOR | The sheet promises a full in-app list after eight jobs but detail stops at 25. No-grade sheets still print trust claims. ACTIVE is printed as closed in working lines. | Offer all rows or state both limits, omit grade claims when ungraded, use ProjectStatus. | Render 26 jobs including ACTIVE and an ungraded person. | GradeReviewSheet.cs:33–37,60–65 HistoricalAnalyticsViewModel.cs:470–475 ProjectStatus.cs:12–15 |
| **D39** MINOR | One point on the role-relative billable index alone moves the raw score 0.4, on the value index 0.6. The displayed equation rounds inputs first. A raw job index below ⅓ is floored in the fit but the working only describes the upper cap. | Explain weights, rounding and the distinct descriptive and fitted indices. | Show 100.49 and 100.51, plus a 0.1× job. Check the equation against the actual raw score and fitted cap. | HistoricalAnalyticsViewModel.cs:445,473 PerformanceScoring.cs:86–91 GradeReasoning.cs:89–98 ContributionModel.cs:61–63 |

### Staff Utilization and its drill-downs

| ID · severity | Input and visible result | Smallest fix | Pre-fix test | Source |
|---|---|---|---|---|
| **D40** MAJOR | “This Week” can include eight calendar dates. Four weeks includes 29 dates and 12 includes 85, plus future entries. YTD divides by days excluding today while accepting today. Multiple active company rows also multiply time and cost. | Freeze an as-of date, use [tomorrow − N, tomorrow) or completed periods consistently and one eligibility row per employee. | One hour per date including tomorrow and a duplicate active company row must yield 7, 28, 84 and the actual YTD day count. | StaffUtilizationPeriod.cs:36–38,53–63 StaffUtilizationWindow.xaml.cs:159–163,183–202,218–223 StaffUtilizationWindow.xaml:193–198 |
| **D41** MAJOR | A worker with no entries vanishes. A leave-only week can read High. Leave codes count as projects. At four weeks both averages are identical so the trend is always flat. | Start with the roster, differentiate missing time, show logged load separately from availability, count actual jobs and suppress or rebase four-week trend. | Include no-time, all-leave and recently ramped rows. Require an unknown state, zero real jobs for leave and a meaningful comparison. | StaffUtilizationWindow.xaml.cs:187–193,218–227,249–251 StaffUtilizationWindow.xaml:372–391 Definitions.StaffUtilization.cs:16–19,124–127 |
| **D42** MAJOR | Initial or manual ODBC failure escapes async void. A slow failed 8-week request after a successful 26-week request restores the wrong labels. Two failures can roll back to a never-loaded choice. | Guard errors and success by the same version, retain last successful selection, handle window and drill failures locally. | Complete 26 then fail 8, also throw on first load and refresh. Assert correct headers, retained rows and a retry. | StaffUtilizationWindow.xaml.cs:58,70–89,105–109,130–145,258–266 StaffHoursDetailWindow.xaml.cs:32–61 ProjectWeekDrillDownWindow.xaml.cs:30–51 CalendarHeatmapPanel.xaml.cs:37–62 |
| **D43** MAJOR | Select four weeks with 10 hours and another 90 in prior weeks. Project detail drills to 12 weeks, labeling the four-week total as 12. Weekly totals omit empty weeks and compare partial weeks with 37.5. The average format 0.1 uses a literal 1. | Pass both boundaries and label down, mark partial weeks, include gaps and format 0.0. | Reconcile the 10 hours through both levels with a missing week and an average of 37.5. | StaffHoursDetailWindow.xaml.cs:38,68–70,104,154,187–201,211 ProjectWeekDrillDownWindow.xaml.cs:37,56,70–79 |
| **D44** MAJOR | Calendar treats only 99999 prefixes as overhead and drops negative project totals. Admin on a real job counts as billable there. A +8 and −2 correction on separate jobs shows 8 instead of 6. | Aggregate signed hours and billable hours with the parent predicate and label the independent calendar range. | Reconcile a day of admin, 99-prefix codes and signed corrections against the parent. | CalendarHeatmapPanel.xaml.cs:39,54–62,82–83,136–147 CalendarHeatmapModels.cs:14 CalendarHeatmapPanel.xaml:148–155 StaffUtilizationWindow.xaml.cs:163–168 |
| **D45** MINOR | Search for one person in a team of ten. AI “headcount in view” still reports ten. | Snapshot the filtered rows on the UI thread or call it all loaded staff. | Compare a one-row filter with the context. | StaffUtilizationWindow.AiContext.cs:39–57 StaffUtilizationWindow.xaml.cs:269–283 |

### Collections and case editor

| ID · severity | Input and visible result | Smallest fix | Pre-fix test | Source |
|---|---|---|---|---|
| **D46** BLOCKER | HTTP 500, bad JSON or a failed backend read can become freshly loaded zero cases, “not found”, no open AR or an empty exclusion set. Null invoice date can abort the backend loop and return only earlier rows. | Propagate typed failures including partial reads through the endpoint and client. Keep last successful data visibly stale, block writes against incomplete lists. | Inject those faults and a real empty response. Only the latter may publish a fresh empty list. | CollectionsClient.cs:30–50,91–119 CollectionsViewModel.cs:198–219 CollectionsCaseViewModel.cs:285–289,305–325 CollectionsCaseWindow.xaml:306 FinancialsModule.cs:36–46 CollectionsRepository.cs:67–78,168–185 |
| **D47** BLOCKER | Two AR phases totaling 100 and one IN amount of −100 join twice in InvoiceAmounts. Original displays 200 and Paid 100 even though nothing was paid. Open AR lacking a matching IN disappears via inner join. | Join once to distinct invoice keys, left join amounts and show missing amounts as unknown. Distinguish credits from receipts. | Two-phase unpaid invoice must show original 100, outstanding 100, paid 0. Preserve a second unmatched open invoice. | CollectionsRepository.cs:120–143 InvoicePickerRow.cs:25–37 CollectionsCaseWindow.xaml:346–362 |
| **D48** BLOCKER | Paying the last invoice removes it from the positive-open picker. Resolve requires a checked invoice so a paid case cannot be closed. If just one of two is paid, saving a note can delete that historical association. | Merge case membership with open invoices using read-only paid lines. Resolve by case ID and preserve membership absent an explicit edit. | Settle one then both invoices, save notes, resolve and verify original references remain. | CollectionsCaseViewModel.cs:60–61,282–318,372–382 CollectionsRepository.cs:143,267,331–362 CollectionsCaseWindow.xaml:251–255 |
| **D49** BLOCKER | One resolved and one current case for the same key yield both an unlocked and locked row. A checked disabled line still enters the request. Hit testing alone does not enforce exclusivity. | Join only deduplicated active memberships, reject conflicts and duplicates transactionally and validate checked rows at submit. | Seed resolved plus active links and submit conflicting selections from two editors. Expect one row and at most one active owner. | CollectionsRepository.cs:149–157,341–362 CollectionsCaseViewModel.cs:310–317,372–374 CollectionsCaseWindow.xaml:66–76,318–331 InvoicePickerRow.cs:39–48 |
| **D50** MAJOR | Select CAD 100 and USD 100. The summary says $200 with no currency or conversion. | Subtotal per currency, with any CAD equivalent labeled and dated. | Mixed selection must show both denominations. | CollectionsCaseViewModel.cs:189–198 InvoicePickerRow.cs:25–27 CollectionsCaseWindow.xaml:346–362 |
| **D51** MAJOR | Toggle Active only during an all-cases load. Busy guard drops the new request and header uses the new filter over old data. | Capture selection, queue latest and commit rows with its header. | Delay All and select Active. Assert no resolved rows under Active. | CollectionsViewModel.cs:39–46,187–215 CollectionsWindow.xaml:80–81 |
| **D52** MAJOR | Pick A then type B. Before replacement results arrive New Case can still open A. From Clients the async lookup captures A’s ID but reads the name after the await, when B or null may be selected. Lookup failure also opens new-case mode. A save here does not refresh the parent's split. | Clear stale picks on input, capture ID and name together, require a successful lookup, refresh both splits after save. | Change selection while each task is paused, fail lookup, then save a valid case. Assert correct identity and updated balances. | CollectionsViewModel.cs:95–128,148–175 CollectionsWindow.xaml.cs:26–34 FinancialsWindow.xaml.cs:226–250 |
| **D53** MAJOR | Mark Lien from Open. Expiry is hidden until the status has already changed locally. A missing date or failed PUT leaves a badge that looks committed. Plain Save can retry an uncommitted transition without the status prompt. | Collect proposed values first, validate and confirm before sending, publish only on success or mark draft clearly. | Cancel date entry or fail each status update. Badge must reflect server state. | CollectionsCaseViewModel.cs:137–139,342–365,377–398 CollectionsCaseWindow.xaml:153–158,213–235 |
| **D54** MAJOR | Cancel during a delayed save closes the dialog as unsuccessful while an uncancelled write continues. A bad numeric edit can also leave the previously bound legal amount eligible for Save. | Block closure during commit, report the outcome once, gate submission on field validation. | Delay POST, attempt cancel and type invalid money. Assert no hidden commit or stale amount. | CollectionsCaseViewModel.cs:60–66,368–398 CollectionsCaseWindow.xaml.cs:26–29 CollectionsCaseWindow.xaml:149,208–214 |

### Executive Summary, metric detail and shared services

| ID · severity | Input and visible result | Smallest fix | Pre-fix test | Source |
|---|---|---|---|---|
| **D55** BLOCKER | Throw during AR with positive billings. Even with a failure banner, AR can show zero, liquidity becomes cash alone, DSO becomes zero and the alert says no open old AR. Cash failure likewise leaves a numeric liquidity tile. | Track source availability through dependent KPIs, alerts and exports. Suppress numbers and all-clear messages until prerequisites succeeded. | Fail cash and AR independently with positive other inputs and assert unavailable on every dependent output. | ExecutiveSummaryDeltekLoader.cs:181–244,326–351 ExecutiveSummaryService.cs:198–217,236–240,270–272,658–673,1172–1188 ExecutiveSummaryView.xaml:142–143 ExecutiveSummaryViewModel.cs:64–69 |
| **D56** MAJOR | Fail PR aggregation and two artificial zeros can be declared “aligned”. A failed real-time query still leaves the since period set. BacklogService reports DataLoaded true even if posted lookup failed, turning a 100 fee billed 80 into 100 remaining. Detail failures can silently clear rows. | Return explicit component failures, never convert cancellation into empty data and distinguish unavailable from legitimate empty periods. Preserve RecentBilled’s unsuccessful flag. | Fault each dependency separately. Require no aligned zero, no false live overlay and no successful partial backlog. | RevenueLoader.cs:53–66,80–83,90–109,117–129 ExecutiveSummaryService.cs:786–805,856–874,923–924 BacklogService.cs:51–80,123–131 RecentBilledService.cs:54–68 UtilizationService.cs:52–68 |
| **D57** MAJOR | On Dec 20 the “12 months” include prior December through current December and future entries. A leaver's historical direct labor vanishes, while their billing stays. Duplicate active employment rows multiply cost. | Use the same bounded 12 periods for revenue and labor, include historical contributors once, show dates. | 13 equal monthly postings, a future row and one former worker. Assert exactly 12 months and unchanged historical cost on termination. | FirmHealthService.cs:71–106,124–132,176–190 ExecutiveSummaryService.cs:576–615,658–665 |
| **D58** MAJOR | 30 days permits 31 dates and future time. Firm denominator includes blank WBS and signed corrections the drill omits. Detail failure and no detail look alike. | Use one bounded time population, show unassigned and adjustments, report failed breakdowns. | One hour per date plus blank project and negative-only correction. Assert drill hours equal headline inputs. | UtilizationService.cs:82–101,118,146–155,189–193 ExecutiveSummaryService.cs:747–776 |
| **D59** MAJOR | CAD 100 plus USD 100 at 1.36 shows 236 on the tile but history Total 200. Account balances may include an overlay while history does not. The period caption suggests GL only. Negative BCC is dropped from the breakdown. | Use CAD-equivalent history and disclose posted balance, overlay, currency and cutoffs separately, including negative buckets. | Reconcile two currencies, BCC −10 and a separate later receipt through tile and clipboard. | CashFinancialsService.cs:76–109,451–468,486–488 ExecutiveSummaryService.cs:200–230 MetricDetailVm.cs:718–745 |
| **D60** MAJOR | Two bank accounts with the same first four characters and org send the entire overlay to the first account. A future entry passes the lower bound, and overlay failure looks like no activity. | Match unique full keys or flag ambiguous prefixes, bound through as-of, disclose GL-only mode. | Two similar account numbers, a future dated line and one failed ledger. Assert allocation, cutoff and warning. | CashFinancialsService.cs:83–95,115–127,147–155,174–185,229–237 |
| **D61** MAJOR | One invoice with 70 due 91 days ago and 30 due yesterday puts 70 in aged GL-independent AR totals but 100 in aged invoice detail. Alert project rows carry the whole 100. A net credit can yield “No open AR” despite an overdue debit. Undated lines have no aging bucket. | Apply the same phase aging predicate before grouping all three paths. Report unknown dates and distinguish net from open debits. | Mixed-age phases, offsetting credit and null dates must reconcile invoice, project, alert and KPI. | ArFinancialsService.cs:135–141,205–213,364–380 ExecutiveSummaryService.cs:344–384,1018–1043,1178–1188 |
| **D62** MAJOR | A scoped job with January and April only skips February and March. A future-only history is treated as closed. Empty scope can show $0 on the AR trend. “30d/90d” actually describes available periods. RecentBilled takes the top three without a calendar close check. | Anchor once to validated closed periods, fill true gaps with zero flow and carried balances, mark empty scope unavailable. Use period labels consistently. | Sparse, future-only, overhead-only latest and empty fixtures must share one closed calendar. | RevenueLoader.cs:74–87,424–485 RecentBilledService.cs:102–120 ExecutiveSummaryService.cs:786–805,843–848,910–914,921–960 |
| **D63** MAJOR | “Payer / Client” is PR.Name, a project. The AR series ends at period close but detail uses current AR. Only top 250 AR projects feed cross-lookups. The 251st can show zero AR. A project with zero revenue but billing also vanishes from the earned-gap list. | Call it Project or join real debtors. Label current and period-end separately. Build a complete union by key before sorting and paging. | Use 251 debtors, a subsequent receipt and a billed-only project. Reconcile all columns and timestamps. | RevenueLoader.cs:362–378,396–412 ExecutiveSummaryDeltekLoader.cs:369–388 ExecutiveSummaryService.cs:806–849,876–919,933–960 MetricDetailWindow.xaml:1328 |
| **D64** MAJOR | AR 500 with zero last-three billing displays 0% exposure. A negative denominator can yield a negative risk ratio. Both are excluded from top risk. | Return unavailable for nonpositive bases and separately flag AR without recent billing. | Zero and credit-only billing must not imply low exposure. | ExecutiveSummaryService.cs:856–858,904–914 MetricDetailVm.cs:631–635 |
| **D65** MAJOR | Burn alert compares combined hours and inclusive billing. Its breakdown uses engineering alone and posted only. A 50/50 budget with 10 engineering and 80 drafting hours, 20% billed, can trigger an empty list. | Use the same combined and inclusive inputs for contributors, distinguish a portfolio-wide trigger from individual thresholds. | Assert the example appears with 90% burn and a fully pending-billed job is excluded. | ExecutiveSummaryService.cs:1099–1119,1160–1166,1227–1235 FinancialsHeadlineCalculator.cs:33–34,47–51 |
| **D66** MAJOR | First refresh records two critical projects. A same-day refresh after a change still charts two but drills into one. Standalone reload uses raw daily rows while the parent collapses weeks. | Upsert or label first-of-day history, use a common weekly reducer and date the current drill. | Change counts twice in a day with two weeks of history and compare both load paths. | FinancialsViewModel.cs:831–859 SqlFinancialPortfolioSnapshotStore.cs:85–99 ExecutiveSummaryService.cs:99–104,963–990 |
| **D67** MAJOR | Double-click an All active job outside the hot list or a closed firm-wide debtor. The newly resolved transient service loads its default hot list. Missing rows and exceptions silently do nothing. | Pass the selected snapshot or fetch the project by ID with explicit eligibility and feedback. | Open hot, non-hot, closed and failed lookups from a metric detail. | ExecutiveSummaryView.xaml.cs:29–39,61–62,109–113 MetricDetailWindow.xaml.cs:152–176 FinancialsService.cs:83,554–560 MetricDetailWindow.xaml:200,472,580,789,900,1316 |
| **D68** MINOR | Copy summary sends posted-only billed percentage, no AR or backlog breakdown and only 25 payer rows without a truncation note. A busy clipboard exception escapes. | Copy visible basis and identify omissions and counts, offer all rows, handle clipboard contention. | Compare a pending-billed row and 26 payers, an AR drill and a locked clipboard. | MetricDetailWindow.xaml:229,1265–1328 MetricDetailVm.cs:701–715,718–765 MetricDetailWindow.xaml.cs:26–29 |
| **D69** MAJOR | Construct loaders for catalogs A and B then use A. Static catalog can point to B for trends and GL while the other services still use A. Blank options can inherit a prior override. | Pass the resolved catalog as an immutable instance argument. | Build two loaders and inspect generated command sources in reverse order. | ExecutiveSummaryDeltekLoader.cs:118–119,392–394 RevenueLoader.cs:259,399 GlPnlT12moLoader.cs:172 DeltekCatalogValidator.cs:1–24 |
| **D70** MAJOR | An empty scoped WIP request means unrestricted query, and a failed max-period or project query can return successful zero. The WPF tile is currently hidden, so this is a shared-service defect. | Separate explicit firm-wide from empty, propagate failures, avoid the unused load while hidden. | Empty scope with nonzero firm WIP and failed max/project reads should yield empty scoped rows and distinct failure status. | WipFinancialsService.cs:36–63,87–120,123–138,275–284 ExecutiveSummaryService.cs:400–401 ExecutiveSummaryDeltekLoader.cs:199–205 |

### Partner Financials

| ID · severity | Input and visible result | Smallest fix | Pre-fix test | Source |
|---|---|---|---|---|
| **D71** MAJOR | January 2027 cannot be selected. An empty year announces December as last activity. Change 2024 to 2026 in flight and the second load is dropped, with 2024 data interpreted using 2026 labels. | Generate years from data and today, use nullable last activity and commit by requested year and version. | Simulate Jan 2027, no activity, fast switches and a failed switch. | PartnerFinancialsViewModel.cs:307–335,372–392,427–432,607–615 PartnerFinancialsView.xaml:81–94 |
| **D72** MAJOR | The 60-month chart iterates groups surviving the last two annual totals. A partner active only three years ago disappears. Two IDs with one display label can each receive the same combined history. A +100/−100 year can hide an active project. | Group full history by stable ID before filtering annual grids, preserve monthly activity even at net zero. | Use a departed partner, same-name IDs and net-zero project. Assert every month's chart total equals the source. | PartnerFinancialsViewModel.cs:466–495,534–561,623–629 PartnerFinancialsView.xaml:417 |
| **D73** MAJOR | June YTD is compared with the entire prior year. Future months look like declines. Zero prior hides a real dollar increase despite a growth bar. Credits can yield negative WPF width or a positive minimum stack. Both years use the selected year’s FX by design. | Label full-year vs YTD or align comparable months, show signed deltas even from zero and draw credits around zero. State constant FX. | Identical first halves, no prior billing, negative month and two different FX years. Check deltas and nonnegative dimensions. | PartnerFinancialsViewModel.cs:108–129,141–166,275–277,427–441,516–529,561,575–599 Definitions.BillingManager.cs:59,176,215 PartnerFinancialsView.xaml:339–353,380–406 |
| **D74** MINOR | January and March only show header streak 2 versus project streak 1. Trend compares consecutive calendar months despite “active months”. CAD and USD expanders remain + when expanded. | Label active months versus streak, state calendar windows and bind all toggles to expansion. | Expand a gapped series across all tabs and check caption and glyph. | PartnerFinancialsViewModel.cs:114–127,147–164,176–196 Definitions.BillingManager.cs:85 PartnerFinancialsView.xaml:242,252,284–286,296,328–330 |

### P&L Report

| ID · severity | Input and visible result | Smallest fix | Pre-fix test | Source |
|---|---|---|---|---|
| **D75** BLOCKER | All-org billed USD 100 at 1.36 contributes CAD 136 but the drill returns raw 100. Non-revenue drill also unions IN entries absent from the three expense ledgers. Org “USA ” misses the untrimmed currency check. | Use the identical section source set, trimmed org, sign and FX on parent and transactions. | For all and single orgs sum detail with one US line, padded org and an AR entry on an expense account. Require equality. | BilledFinancialsService.cs:106–114,307–319,418–423,452–455,487–534,549–552,603–612 GlProfitLossView.xaml.cs:365–375 |
| **D76** MAJOR | A credit of −10 on an Other Income account is added raw. For 100 revenue and 40 costs the implementation gives 50, dictionary 60 and a credit-positive convention 70. Whether production rows use this polarity needs ledger evidence. | Agree the sign with accounting, normalize once for grid, trend and drill, include Other Income explicitly in definition and summary. | Use matched positive and negative test journals with a known income-statement result and reconcile each output. | BilledFinancialsService.cs:113–126,307–319,397–408 Definitions.BilledPnL.cs:46–54 |
| **D77** MAJOR | With 14 displayed months, only 12 posted, Current clamps to month 12 while TTM drops months 1–2 and includes two empty columns. A June-only range calls one month YTD and TTM and assumes zero prior. Billed defaults to fiscal year so this is routine. | Load complete comparison windows ending at the effective current month or label partial sums and leave unavailable prior and changes blank. | 14 months at 10, two unposted, and one-month selections. Expect 120 full TTM or explicit partial coverage. | GlProfitLossService.cs:327–378,408–430 BilledFinancialsPresenter.cs:71–81,443–476 BilledFinancialsService.cs:438–442 Definitions.GlPnL.cs:189–206,235–258 |
| **D78** MAJOR | Change Org or dates without refreshing, then export or drill. Old results are labeled or queried with new filters. Hide zeros changes export but the grid filter is only set on bind. Invalid range leaves old numbers behind. | Attach applied filters to the result, disable actions while dirty or invalid and refresh the zero filter immediately. | Load CAD, edit to USA, reverse dates and toggle zeros. Assert consistent captions, cell set and drill arguments. | BilledFinancialsPresenter.cs:84–115,160–171,365,787–796 GlProfitLossPresenter.cs:111–149,207–220,305,843–850 GlProfitLossView.xaml.cs:367–375,671–676 |
| **D79** MAJOR | Both starts with both grids collapsed. Summary and export enablement use Billed, but Export writes only posted. Errors from the second presenter can be hidden and sign inversion does not follow the posted selection. The second grid lacks the primary drill handler. | Bind both states, expand the pair, synchronize sign, expose both errors and export two named sheets or explicitly name the one exported. | Select Both after changing sign, fail posted and retry. Assert visible error, correct export availability, consistent signs, both sheets and drill. | GlProfitLossView.xaml.cs:47–79,105–115,139–151,154–176,219–229,287–301 GlProfitLossView.xaml:121–127,145–146,400–410 |
| **D80** MAJOR | Rapid switches can leave initialization and two independent presenters writing one grid and charts. An earlier completion can replace a newer mode or re-enable commands. | Serialize mode initialization, cancel superseded work across presenters, apply only the active request. | Complete a delayed Billed after Posted. Assert grid columns, captions and handlers all belong to Posted. | GlProfitLossView.xaml.cs:47–77,95–115,232–249 BilledFinancialsPresenter.cs:84–115,130–132 GlProfitLossPresenter.cs:111–149,164–166 |
| **D81** MAJOR | A revenue group named “Fees” contributes to the total by type but disappears from the name-based drill. Unclassified lines enter the net drill. Overlapping account ranges can multiply the aggregate while the drill uses EXISTS. No-parent fallback assigns type 0 and can show zero totals despite detail. | Reuse the actual group membership for contributors, validate ambiguous or missing mappings and deduplicate account-to-group matches before aggregation. | Map Fees as income, an unrelated group and two overlapping ranges. Reconcile grand totals, transactions and Executive GL. | GlProfitLossService.cs:172–195,287–292,677–688,833–840 GlProfitLossView.xaml.cs:518–535 GlPnlT12moLoader.cs:172–185 |
| **D82** MAJOR | A net −100 revenue adjustment is displayed as positive 100 while net and margin keep the sign. A net expense reversal looks like spend. Executive caption can claim revenue minus expenses equals a net that cannot be reproduced from its magnitudes. | Normalize display by section convention and retain reversals. Distinguish magnitude-only charts. | Credit-only and expense-reversal months, both sign settings. Assert signed arithmetic across cards and grid. | BilledFinancialsPresenter.cs:532–533,897–913 GlProfitLossPresenter.cs:363–364,986–996 GlPnlT12moLoader.cs:200–217 ExecutiveSummaryService.cs:639–649 |
| **D83** MINOR | Zero prior or revenue leaves undefined percentages in the grid, exported as 0%. | Keep nullable percentages through workbook generation. | Zero denominator must give blank cells in both workbooks. | BilledFinancialsPresenter.cs:248–254,307–313,473–478 GlProfitLossPresenter.cs:476–483 GlProfitLossService.cs:374–381 |
| **D84** MINOR | A one-day date range includes the whole month. Reconciliation ends at the last billed month and can exclude a later GL-only correction in the selected range. A historical report can say Billed through a later global maximum. | Display effective month range and reconciliation cutoffs, compare like periods and separate source freshness. | A mid-March single day and a March–May range with last invoice April and May GL adjustment must disclose the actual windows. | BilledFinancialsService.cs:129–142,354–377 BilledFinancialsPresenter.cs:909–913 GlProfitLossService.cs:454–468 BilledFinancialsService.cs:761–770 |

### Project detail, configuration and dictionary

| ID · severity | Input and visible result | Smallest fix | Pre-fix test | Source |
|---|---|---|---|---|
| **D85** MAJOR | 60 engineering, 40 drafting and 20 inspection hours render 60%, 40%, 20% of total, summing to 120%. | Divide discipline shares by the hours represented in the grid. Keep production-only budget burn. | Assert 50%, 33⅓%, 16⅔% and unchanged 100 production hours. | ProjectFinancialDetailWindow.xaml.cs:700–715,739–745 ProjectFinancialDetailWindow.xaml:809–821 |
| **D86** MAJOR | A non-X zero-fee task with 500 billings counts in Overview but vanishes from Total Value. Non-X child hours and direct parent charges can vanish too. X header fixed fees and leaf fees use different rules. Negative hourly amounts can be omitted. | Share a signed project breakdown, preserve unmatched and parent hours, reconcile to the snapshot. | Combine X and ordinary tasks, a credit and parent-only hours. Assert both totals tie to Overview. | FinancialsService.cs:695–704,742–755 ProjectFinancialDetailWindow.xaml.cs:156–220,264–277 ProjectFinancialDetailWindow.xaml:240–243 |
| **D87** MAJOR | 20/100 engineering and 100/100 drafting, no billing, gives Critical at 60% burn but no listed driver. 90 posted plus 20 pending on 100 flags overbilling yet the specific driver tests posted only. A 200/h job stays unflagged after setting target 250. | Generate drivers from the displayed rule and committed target. Avoid an all-clear when risk is present. | Use these three fixtures and check badges, text and rate highlighting together. | ProjectFinancialDetailWindow.xaml.cs:717–734,755–789,828–842 ProjectFinancialDetailWindow.xaml:798–800 AnalyticsThresholds.cs:35,60 |
| **D88** MAJOR | Two workers with identical names merge. Team percentages use a possibly older, subset total against fresh all-code time. A failed first load permanently sets loaded. | Group by verified ID, use the same total and mark loaded only on success. | Two namesakes and an extra code, then fail once and reopen. Expect two rows, 100% and a retry. | ProjectFinancialDetailWindow.xaml.cs:28–35,534–572,581–591 ProjectFinancialDetailWindow.xaml:829–840 |
| **D89** MAJOR | Null category becomes empty then fails equality against NULL. DBNull time can abort the raw detail. Errors log without feedback. Two fast clicks before IsDetailLoaded can append the same employees or months twice. Negative employee corrections disappear. | Coalesce consistently, use signed groups, load once into temporary lists and display errors with retry. | Null and signed rows, a failed read and concurrent clicks should produce a single reconciled set. | ProjectFinancialDetailWindow.xaml.cs:72–80,295–297,321–333,358–389,417–457,487–501 |
| **D90** MAJOR | A localized 1,36 can be accepted as invariant thousands-grouped 136 before culture fallback. The year table also splits on commas. Bad text silently falls back. | Use one documented decimal syntax without grouping, validate finite positive values and visibly flag fallback. | Test 1.36, 1,36, malformed year entries and missing config. Never silently convert USD 100 to CAD 13,600. | OrgFx.cs:24–33,42–65 FinancialsService.cs:79 CashFinancialsService.cs:52 |
| **D91** MINOR | A transient schema read failure is cached as clean by catalog, even across connections. | Evict failed checks and expose unknown validation status. Key successful validation by source and catalog with expiry. | Fail initial validation then supply a missing column and assert a new probe. | DeltekSchemaValidator.cs:99–107,158–163 ExecutiveSummaryDeltekLoader.cs:163–166 |
| **D92** MINOR | A Watch becomes Healthy and At Risk becomes Watch in the stored three-bucket series. Labels do not explain the mapping. The visible critical-only trend is unaffected. | Name the merged buckets explicitly or persist four tiers with versioned history. | Persist one of each and assert the names describe the grouping. | PortfolioHealthCounts.cs:17–28 PortfolioTrendPoint.cs:15–17 FinancialsViewModel.cs:780–794,832–859 |
| **D93** MINOR | ImpactHistory indexes twelve available rows. A missing calendar month can pull in the thirteenth month and an insufficient run rate shows zero days. | Fill the calendar first and mark insufficient coverage. | Skip a month in a 13-month series with a large first invoice. Confirm it leaves the last twelve calendar months. | ImpactHistory.cs:68–89 |
| **D94** MINOR | A negative actual month renders like zero. A partial month is called Actual in the table despite a distinct chart legend. | Use a signed axis and three consistent labels. | Check negative, partial, complete and forecast months. | RevenueBarHeightConverter.cs:19–23 BoolToActualLabelConverter.cs:12 FinancialsWindow.xaml:2470–2478,2574–2576 |
| **D95** MAJOR | Financial excludes Billed P&L and Forecast. PM excludes Analytics and Staff. Searching a duplicate label through reverse lookup takes the first definition. A partner can get the wrong scope or no result. | Generate categories from entries, make umbrella filters inclusive, use a stable key or disambiguate duplicates. | Search each category and both Backlog and Billable % meanings. Require distinct, reachable results. | FinancialMetricDictionaryWindow.xaml:27–38,121–150 FinancialMetricDictionaryWindow.xaml.cs:36–61 FinancialMetricDefinitions.cs:172–185 Definitions.BilledPnL.cs:12 Definitions.Core.cs:167 Definitions.Historical.cs:13 Definitions.StaffUtilization.cs:13 |
| **D96** MAJOR | Dictionary says entered Deltek budget first, peers ±50%, forecast always excludes the current month, backlog firm-wide, billed and aged trend watchlist only, AR monthly sum, exposure firm-wide. The app instead selects a mode, uses ±15 then ±30, a heuristic, current scope and cumulative AR. | Correct each entry and expose scope and time basis in the same definition used by the tile. Separate firm service definitions. | Two scopes, a peer 40% away, a high current month and AR movements +100/−20. Require current definitions and 80 ending AR. | Definitions.Core.cs:93,175,197–202 Definitions.Executive.cs:115,124–137,248–253,271–279 Definitions.Historical.cs:115–129 HistoricalAnalyticsHelpWindow.xaml:75 PeerBudgetEstimator.cs:49–59 FinancialsService.cs:398–419 RevenueLoader.cs:424–439 ExecutiveSummaryService.cs:513,856–858 |

### Test gates

| ID · severity | Input and visible result | Smallest fix | Pre-fix test | Source |
|---|---|---|---|---|
| **D97** MAJOR | Without the opt-in these facts return successfully before checking anything. Even enabled, the BD, region, evidence, reliability, person, adjusted, predictive and workload reports contain no result assertions. An empty grouping can also pass a loop. | Mark unavailable runs skipped, separate reports from tests and add fixed small counterexamples with minimum sample assertions. | Disable the flag and check skipped count, then change a known coefficient or return zero cohorts and require a failing assertion. | HistoricalEmployeeSummaryLiveTests.cs:31–34,73–76,108–111,163–166,218–221,309–313,345–348,410–413,488–491,564–567,686–690 HistoricalYoYTrendLiveTests.cs:25–28,45 |
| **D98** MINOR | Two legitimate active namesakes fail the live uniqueness check. With no folds its second assertion passes vacuously. | Check distinct canonical IDs against an independently identified set with a known alias. | Supply two active namesakes and a third, confirmed pair. Require three people and the exact hours. | HistoricalEmployeeSummaryLiveTests.cs:59–63 EmployeeIdentityTests.cs:60–85 EmployeeIdentity.cs:28–44 |
| **D99** MINOR | A change that multiplies an invoice by joining phases or hides a correctly named button can keep every relevant string and pass the source checks. The separate accumulator tests start after SQL. | Retain the narrow checks and add row cardinality fixtures and rendered automation peer checks. | Mutate the join to return two copies of a single IN and collapse the launcher. Each new check must fail. | ArBalanceAggregationSourceTests.cs:35–57 InCollectionsPhaseBalanceTests.cs:27–30,63–66 OverviewBarAndAnalyticsNameTests.cs:38–50,73 CollectionsRepository.cs:120–143 |
| **D100** MINOR | In the requested PM test directory, a missing LocalDB or guard handle can also return green. These are workload tests, outside the partner workflow. | Report unavailable prerequisites as skips and fail an unexpected acquisition error. | Disable the fixture and verify skip counts. Inject an unrelated SQL error and require failure. | WorkloadMeetingPendingNotesTests.cs:63 WorkloadMeetingStoreGuardTests.cs:44–52,64,90–92,122,148,167,183,199,226 |

### Additional boundary and consistency checks

| ID · severity | Input and visible result | Smallest fix | Pre-fix test | Source |
|---|---|---|---|---|
| **D101** MAJOR | If two custom-field records share a WBS1 and blank WBS2, one active 100-fee master can return twice and repeat its hours and fee. Distinct query keys do not make the base rows unique. A second blank-WBS2 PR row can also multiply forecast revenue. | Constrain all master joins to the full master key and detect duplicate master records before totaling. | Feed two qualifying child records for one master. Expect one project, one fee and a diagnostic for ambiguity. | FinancialsService.cs:289–295,365–376,544–560,568–573,1364–1370 FinancialsHeadlineCalculator.cs:28–51 |
| **D102** MINOR | After 12 active jobs are counted, a later hot-list refresh cannot update that 12. Zero and never-loaded also have the same blank suffix. | Invalidate the other count on scope-specific refresh and distinguish zero from unknown. | Load 12 active, then an empty hot list with a changed active population. Require explicit zero and no stale 12. | FinancialsViewModel.cs:387–388,726–739 FinancialsWindow.xaml:220,232 |
| **D103** MINOR | A construction type with fees but zero production shows 0% and 0% while its tooltip promises 100%. Rounded components need not sum exactly even with hours. | Display a dash for an undefined share and qualify rounding. | Use Every job with a fee-only type and check both cells, detail and tooltip. | HistoricalAnalyticsWindow.xaml:949–959 HistoricalAnalyticsViewModel.cs:958–960,530 |
| **D104** MAJOR | The sole eligible person in a role with positive measures defines both medians and receives exactly 75 regardless of absolute level. When a median is zero, the same component is scored as typical for everyone. The “half above” guarantee also fails on ties. | Show comparator count, ties and unavailable benchmarks. Suppress comparative claims when there is no independent comparator or positive denominator. | Run one eligible person, a tied cohort and a zero-median cohort. Require an explicit insufficient-comparison state instead of an unconditional typical claim. | PerformanceScoring.cs:103–125 HistoricalAnalyticsViewModel.cs:167–168,180–184 GradeTrust.cs:23–30 |
| **D105** MINOR | Open Help beside the seven cards. It announces four view modes. | Generate the heading or remove the number. | Compare the displayed number and help entries with the view list. | HistoricalAnalyticsHelpWindow.xaml:132–159 HistoricalAnalyticsViewModel.FilterBar.cs:27–33 HistoricalAnalyticsWindow.xaml:109–117 |
| **D106** MAJOR | An invoice with one resolved link and one open link satisfies the alert condition via the resolved row despite the promised exclusion. Multiple resolved links can repeat the outstanding amount in grouping. | Use a single absence check against non-resolved links in each alert branch. | One 30,000 invoice aged 100 days, two resolved links and then one open link. Expect 30,000 once, then no alert contribution. | CollectionsRepository.cs:149–157 ArAgingRule.cs:66–72,107–113 CollectionsCaseWindow.xaml:96–107 |

### Earlier findings checked after the independent review

These are dispositions only. “Open” means the mechanism is still present. It says nothing about the size of a live discrepancy. Past amounts, installations, identities, runner results and dates were not taken as current evidence.

| Earlier reference | Status at the pin | Evidence |
|---|---|---|
| July forensic audit F1, C1–2, lines 90–136,450–451 | Sign fixed. Different revenue bases remain. Historical magnitude and activation unknown. | WipFinancialsService.cs:66–76,219,290,323 RevenueLoader.cs:253–254,472 WipFinancialsSignConventionTests.cs:1–30 |
| F2, 137–172 | First-phase loss fixed. | FinancialsService.cs:1014–1048 ArFinancialsService.cs:345–380 |
| F3, 173–184 | Pending overlay fixed. Signed vs clamped overage still differs. | ExecutiveSummaryService.cs:492,727,1069,1084 |
| F4, 188–226 | Separate table scoring and possible Org difference remain. Which tables win is data-dependent. | GlPnlT12moLoader.cs:114–146,169–184 GlProfitLossPresenter.cs:87,267–280 App.config:71,218 |
| F5, C5, 230–247,454 | Scope difference remains. Old count and cost unknown. | BacklogService.cs:147–152 FinancialsService.cs:554–560 |
| F6, C4, 248–262,453 | Still shared in WPF. Separate MCP setup. | FinancialsModule.cs:19 FinancialsWindow.xaml.cs:75–81 Kor.Operations.Mcp/Program.cs:51–70 |
| F7, C3, 263–276,452 | Obsolete CFO path, no production FromProject call. Definition mismatch remains. | FinancialsHeadlineCalculator.cs:33–34 DeliveryConfidenceCalculator.cs:27–34 ProjectFinancialDetailWindow.xaml.cs:700–734 Definitions.Core.cs:109–120 |
| F8, C6, 280–291,460 | Formula and prose drift remain, including Executive Backlog, Forecast, hours and billing terminology. Text gate insufficient. | Definitions.Core.cs:42–54,109–120,150–161,167–202 Definitions.Executive.cs:115–116 BacklogService.cs:182 FinancialsViewModel.cs:261–264 ToolDefinitionDriftTests.cs:1–45 |
| F9, 295–307 | Different billed measures remain. Former report superseded. Principal remains the basis for Partner. | FinancialsService.cs:537,553,604 RecentBilledService.cs:138–139 PartnerFinancialsViewModel.cs:381 BilledFinancialsService.cs:191–218 |
| F10–11, 311–325 | Both open. | ExecutiveSummaryDeltekLoader.cs:118–119,392–394 FinancialsModule.cs:24–51 FinancialsService.cs:83–98 ExecutiveSummaryService.cs:60–83 |
| F12a–c, 333–335 | Different divisors and thresholds remain. Missing COALESCE also present in siblings, no independent loss established from nullable SUM. | BacklogService.cs:182,287–288 MathHelpers.cs:7–11 FinancialsViewModel.cs:107 FinancialsService.cs:604,1116,1825 AnalyticsThresholds.cs:75 |
| F12d–g, 336–339 | Reflection claim obsolete. Lazy capture remains, disposed-connection outcome unproved. Withdrawn date claim now a different DateTime path. Scoped payer path fixed, utilization still firmwide. | ProjectFinancialDetailWindow.xaml.cs:700–734 DeltekSchemaValidator.cs:90–107 FinancialsService.cs:1536–1539 InspectionDaysSql.cs:49–56 ExecutiveSummaryDeltekLoader.cs:369–388 ExecutiveSummaryService.cs:747–776,933–960 ReconciliationTests.cs:133–137 |
| F13, C7–8, 461–487 | Five keys wired. Partial success still possible on tolerant paths. | Kor.Operations.Mcp/Program.cs:66–70 BacklogService.cs:51–80,131 WipFinancialsService.cs:87–120 |
| August module §5.1–2, lines 167–251 and §9 | Exact lag and Revenue Generation setting unknown. Posting labels exist. Residual switch and ON wording remain. | FinancialPostingPeriodLabels.cs:1–20 FinancialsService.cs:1464–1474 WipFinancialsService.cs:66–76,142–152 WipTool.cs:40–41,84–85 |
| §5.3–5.5, 252–299 | Mixed rates remain. Org mismatch possible, deployed value unknown. Whitelist wiring fixed. Partial success open as above. | App.config:60,64,71,76 PartnerFinancialsViewModel.cs:591–599 FinancialsService.cs:78–79 Kor.Operations.Mcp/Program.cs:61,66–70 BilledFinancialsService.cs:106–114 |
| §5.6–7, 300–426 | Home failure fallback fixed. Deployment secrets, ACLs and rotation unknown. | HomeWindow.xaml.cs:314–325 HomeTileVisibilityState.cs:22–24. Deployment allegation only in 04-financials-deltek.md:361–426 |
| §5.8–9, 427–461 | Calendar fallback remains, occupancy unknown. Cache, catalog, scorer and scope as F4, F10–12. Environment claims unconfirmed. | RevenueLoader.cs:424–439 FinancialsService.cs:1385–1416 DeltekSchemaValidator.cs:90–107 GlPnlT12moLoader.cs:132–146 GlProfitLossPresenter.cs:277 |
| §7, §9, 478–501,539–558 | Integration aliases fixed. Live coverage still conditional, no general current-period gate found in listed tests. Historical seed still names the user setting. Deployment and business actions unknown. | IntegrationFixture.cs:56–62 LoaderIntegrationTests.cs:43–55,145–156 HistoricalEmployeeSummaryLiveTests.cs:34 HistoricalYoYTrendLiveTests.cs:28 20260807_filesync_kormapsync.sql:36 |
| October phase brief lines 19–64 and response sites 1–5, lines 5–35 | All five balance changes present. Separate original-amount join issue remains. Two rules plus repository. | FinancialsService.cs:1014–1048 CollectionsRepository.cs:120–143 ArAgingRule.cs:41 WrittenOffInvoicePaidRule.cs:34 ArFinancialsService.cs:345–380 ArBalanceAggregationSourceTests.cs:35–57 ArInvoicePhaseGroupingTests.cs:35–81 InCollectionsPhaseBalanceTests.cs:27–66 |
| Posted-period brief parts 1–3, lines 11–132 | Prefix exclusions at all four sites and cumulative AR present. Scope key and morning write present. Request propagation still vulnerable. Deployment history unknown. | PrSummaryPeriod.cs:12–27 FinancialsService.cs:1416,1472 DeltekClientContextService.cs:307 WipFinancialsService.cs:129 RevenueLoader.cs:439,478 SqlFinancialPortfolioSnapshotStore.cs:66–99 MorningFacts.cs:256–266 ExecutiveSummaryViewModel.cs:144–159 ExecutiveSummaryService.cs:92–104 |

### Source inventory and repeatability

Each entry gives the path under its group, number of lines in the blob and first ten characters of its Git object ID. Ranges indicates targeted large markup. The other entries were loaded in full for source searches and targeted inspection. For example, use `git show 8961314d:Kor.Operations.App/Financials/FinancialsWindow.xaml` with line selection, or `git grep -n WeightedDraftPct 8961314d -- Kor.Operations.App/PMTools`. The IDs identify the source used, not the correctness of a conclusion.

**Kor.Operations.App/Financials** · 44 of 44

- BilledFinancialsPresenter.cs (1017, b321bc3272) · BillingManagerConverters.cs (78, 5b12bc1e56) · BoolToActualLabelConverter.cs (17, 2157bcc030) · DeliveryConfidenceCalculator.cs (112, 4cd89f7b6d)
- DeltekSchemaDumper.cs (161, 38e3f3171b) · DeltekSchemaValidator.cs (166, 0669e4dd97) · DisplayTerms.cs (12, a9588234b2) · DraftUtilizationRow.cs (79, f4c66c1c13)
- ExecutiveSummaryDeltekLoader.cs (448, 87b0b3e323) · ExecutiveSummaryService.cs (1435, 061d77e7d9) · ExecutiveSummaryView.xaml (414, 494b63383e) · ExecutiveSummaryView.xaml.cs (120, 265b0c7fe2)
- ExecutiveSummaryViewModel.cs (597, 7669a3ca09) · FactRow.cs (14, 3eb4981ce7) · FinancialMetricDefinitions.cs (275, 205a256fe9) · FinancialMetricDictionaryWindow.xaml (166, 2746378c9c)
- FinancialMetricDictionaryWindow.xaml.cs (83, 6e34e3183f) · FinancialMetricTooltipExtension.cs (15, 8e00a1695b) · FinancialPostingPeriodLabels.cs (64, 075b4b8ed4) · FinancialsHeadlineCalculator.cs (90, 6a48b91f32)
- FinancialsService.cs (2101, 7da52dc8ea) · FinancialsViewModel.cs (1071, 473dea2136) · FinancialsWindow.xaml (2584, f19ff77419 · ranges) · FinancialsWindow.xaml.cs (500, de5b841dfc)
- GlProfitLossPresenter.cs (1074, 093dd2e389) · GlProfitLossView.xaml (496, ec8f336b4a) · GlProfitLossView.xaml.cs (755, 7889d5dbb6) · HotlistToggle.cs (103, 335537a436)
- MetricDetailVm.cs (1022, 5b01265b1b) · MetricDetailWindow.xaml (1407, ea1b2b53c6 · ranges) · MetricDetailWindow.xaml.cs (195, 3d68ce0687) · PaginatedGrid.cs (154, 3b7d4b3da8)
- PartnerFinancialsView.xaml (455, 33ad0a3f91) · PartnerFinancialsView.xaml.cs (23, 84fe7bc337) · PartnerFinancialsViewModel.cs (641, b4ea3eb78f) · PercentToStarGridLengthConverter.cs (28, e6b12885d0)
- PortfolioHealthCounts.cs (31, 6628c7dfb8) · PortfolioTrendPoint.cs (29, bd681c7707) · ProjectDeadline.cs (62, 8e03570014) · ProjectFinancialDetailWindow.xaml (885, f3433d20d1 · ranges)
- ProjectFinancialDetailWindow.xaml.cs (927, c537726db4) · RevenueBarHeightConverter.cs (29, 8d28da9682) · UtilizationRow.cs (79, 827a4e91af) · WatchlistSyncClient.cs (150, f5f2e06c8c)

**Kor.Operations.App/Financials/Loaders** · 2 of 2

- GlPnlT12moLoader.cs (242, 580ec799d6) · RevenueLoader.cs (507, 2a542206a5)

**Kor.Operations.App/Financials/MetricDefinitions** · 11 of 11

- Definitions.Alerts.cs (63, 1b5534d7de) · Definitions.Bd.cs (328, c1c102561f) · Definitions.BilledPnL.cs (85, 686b6ba445) · Definitions.BillingManager.cs (232, fab981f8e9)
- Definitions.Core.cs (314, a89f439fe1) · Definitions.Executive.cs (295, 6d27c483ff) · Definitions.GlPnL.cs (288, 688f293bbb) · Definitions.Historical.cs (312, be298a003f)
- Definitions.PmTools.cs (239, 46e4411969) · Definitions.Portfolio.cs (153, 426dda619b) · Definitions.StaffUtilization.cs (200, 310575d2d8)

**Kor.Operations.App/Financials/RowViewModels** · 11 of 11

- ArInvoiceRowVm.cs (50, 8b49a6e00a) · ArOutstandingRowVm.cs (42, d7345f853f) · BacklogRowVm.cs (42, 8e51adc551) · BillingsRowVm.cs (40, 54dad42955)
- BudgetBurnRowVm.cs (33, 6dd1f5bc1b) · CashHistoryRowVm.cs (46, 1e04c1b302) · DeliveryRiskRowVm.cs (33, 7cd3f5585f) · ProjectDrilldownRowVm.cs (36, bc456e3afe)
- TrendPayerRowVm.cs (45, 22414235fe) · UtilizationRowVm.cs (33, a79dc0154f) · WipUnbilledRowVm.cs (36, d58239f545)

**Kor.Operations.App/Kor.Transmittals.App.Tests/Financials** · 14 of 14

- ArBalanceAggregationSourceTests.cs (103, a0cb2c28fc) · ArInvoicePhaseGroupingTests.cs (111, b97aae04c5) · ArRunningBalanceTests.cs (47, cf60d92569) · FinancialAsOfLabelTests.cs (49, cfc5728ccf)
- FinancialsViewModelDrillDownTests.cs (145, f8848450c4) · InCollectionsPhaseBalanceTests.cs (69, 2c5713da50) · InspectionAllowanceRulesTests.cs (146, 203776a8a8) · InspectionDaysSqlTests.cs (50, e2b3ca8925)
- OrgFxTests.cs (43, c699d99dde) · OverviewBarAndAnalyticsNameTests.cs (167, 76a050ea9e) · PortfolioTrendScopeTests.cs (76, 5582c8cd1e) · PrSummaryPeriodSourceTests.cs (90, c41f9a350c)
- ProjectFinancialDetailWindowRenderTests.cs (164, 9bd6c9a129) · WipFinancialsSignConventionTests.cs (46, 84f5e96539)

**Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive** · 13 of 13

- AlertPathParityTests.cs (77, 2d1382734c) · AlignedFlagTests.cs (34, 27c1258d8d) · EmptyScopeTests.cs (49, 0fb473d099) · ExecutiveSummaryAiContextDefinitionsTests.cs (65, c7a6589831)
- ExecutiveSummaryTestSupport.cs (29, f1f5f30681) · ExecutiveSummaryTrendAwarenessTests.cs (105, 7a33a08ab6) · FxPlumbingTests.cs (27, 21aff93985) · PostingLagTierTests.cs (65, 9b6ada9b99)
- ReconciliationTests.cs (150, f56a0daf27) · ScopeKindTests.cs (49, 7effb110d3) · SyntheticDeltekData.cs (109, 0b8d656a16) · SyntheticSnapshot.cs (48, 0d5b0acc28)
- ThresholdParityTests.cs (54, bc052d9c6d)

**Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/Integration** · 2 of 2

- IntegrationFixture.cs (82, 507bc1b417) · LoaderIntegrationTests.cs (178, 648a7c1a35)

**Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/MetricDefinitions** · 6 of 6

- BdMethodologyKeysTests.cs (73, 517ac797e2) · HistoricalMethodologyKeysTests.cs (49, 5989b6ede3) · MetricDefinitionsAiContextTests.cs (148, 3802446005) · MetricDefinitionsBlockHelperTests.cs (86, cc1c3725f9)
- PmToolsMethodologyKeysTests.cs (58, e4c37ba63d) · ToolDefinitionDriftTests.cs (180, 7f05cdff64)

**Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools** · 23 of 23

- AnalyticsAiServiceTrimTests.cs (76, 8892d671dc) · GradeReviewSheetTests.cs (109, 9ce99d5a45) · HistoricalAnalyticsTooltipTests.cs (43, 135a038c56) · HistoricalEmployeeSummaryLiveTests.cs (774, 2c524c6754)
- HistoricalFilterBarTests.cs (260, eac82e2b07) · HistoricalYoYTrendLiveTests.cs (76, 91fcaf6819) · HotlistToggleTests.cs (97, 8726003f58) · InspectionCountRulesTests.cs (500, c0f76044ba)
- InspectionTooltipSourceTests.cs (29, 687ba6f059) · InspectionsAuditFixTests.cs (345, a1749c28f5) · InspectionsWindowRenderTests.cs (222, faf373e5c0) · PmToolsExportTests.cs (113, 3fc60932c2)
- PmToolsReloadTests.cs (179, c8ae7de226) · StaffUtilizationPeriodTests.cs (64, 20ee988927) · UiThread.cs (48, 908b934bcf) · WorkloadMeetingDueListTests.cs (157, 1a3f79460d)
- WorkloadMeetingGroupTests.cs (290, 136a088afe) · WorkloadMeetingNotesWithoutPriorityTests.cs (111, 0da8f002e0) · WorkloadMeetingPendingNotesTests.cs (319, d99f67ee95) · WorkloadMeetingReportTests.cs (179, 1089cd2e93)
- WorkloadMeetingStoreGuardTests.cs (277, f883198996) · WorkloadMeetingTopListNamesTests.cs (72, a6d530da9f) · WorkloadMeetingWindowFlowTests.cs (140, 052b4b017d)

**Kor.Operations.App/PMTools** · 13 of 13

- GradeReviewSheet.cs (109, 6e6489a920) · HistoricalAnalyticsHelpWindow.xaml (226, 17a7d80493) · HistoricalAnalyticsHelpWindow.xaml.cs (15, b2c870b410) · HistoricalAnalyticsService.cs (73, 2db8119250)
- HistoricalAnalyticsTooltipText.cs (11, c3ed6aa2a3) · HistoricalAnalyticsViewModel.FilterBar.cs (146, 3c9b0de9d1) · HistoricalAnalyticsViewModel.cs (1185, 1e101d6ef2) · HistoricalAnalyticsWindow.xaml (1544, d6636a5169 · ranges)
- HistoricalAnalyticsWindow.xaml.cs (194, 178dcbafae) · StaffUtilizationPeriod.cs (67, 1a5cf661db) · StaffUtilizationWindow.AiContext.cs (102, 8a64357148) · StaffUtilizationWindow.xaml (399, 0ae7a07009)
- StaffUtilizationWindow.xaml.cs (312, 2989df4b49)

**Kor.Operations.App/Views** · 6 of 6

- CollectionsCaseViewModel.cs (460, 9f89398e04) · CollectionsCaseWindow.xaml (383, ae4c20006f) · CollectionsCaseWindow.xaml.cs (31, 8c59e7b7b1) · CollectionsViewModel.cs (226, 88976621a9)
- CollectionsWindow.xaml (193, e190e2a188) · CollectionsWindow.xaml.cs (60, 8ab2f48845)

**Kor.Operations.Business** · 16 of 16

- AnalyticsThresholds.cs (105, 06150f9123) · ArFinancialsService.cs (485, 24de04ba1c) · BacklogService.cs (328, 00d7c1dda9) · BilledFinancialsService.cs (890, 69d23048cf)
- CashFinancialsService.cs (490, d214a059f4) · DeliveryConfidenceLevel.cs (11, 1f37ac9794) · DeltekCatalogValidator.cs (25, 83ed41c667) · FirmHealthService.cs (233, 47d943b3c7)
- GlProfitLossService.cs (908, 5b4b467b83) · ImpactHistory.cs (111, 6d41e8390e) · OrgFx.cs (78, af7229d1f3) · PrSummaryPeriod.cs (30, f348a3f4c5)
- RecentBilledService.cs (198, a0075f96ed) · SharedOptions.cs (108, 09a7aaace8) · UtilizationService.cs (245, 2b3a314394) · WipFinancialsService.cs (453, 4ff724e006)

**Kor.Operations.Business/Analytics** · 21 of 21

- AnalyticsModels.cs (193, 7b8e87445e) · ContributionModel.cs (106, b9797b18a8) · DmPerformanceService.cs (54, 95dad2bae8) · EmployeeAnalyticsService.cs (301, 641c179525)
- EmployeeIdentity.cs (48, f2bb5d2915) · EmployeePerformanceService.cs (241, f63c8db32f) · EmployeeSummaryRow.cs (206, 21a96c8649) · EmployeeTrend.cs (95, dbd42fa41e)
- FirmAnalyticsService.cs (88, 325ecc7d83) · GradeReasoning.cs (202, a8404e6e7f) · GradeTrust.cs (44, fe5cc85349) · InspectionAllowanceRules.cs (70, 7e00a06179)
- InspectionDaysSql.cs (58, 9a089a15ca) · LaborCodes.cs (20, a3d4787a45) · PerformanceScoring.cs (139, 0a33ef00e5) · PmPerformanceService.cs (95, 674d245110)
- PmPerformanceSummaryRow.cs (96, 589672e5d7) · ProjectAnalyticsService.cs (362, 20e69d290b) · ProjectStatus.cs (17, 4d7dfb800b) · YearTrendRow.cs (37, 9b6c02c618)
- YearTrendService.cs (46, 6ad5decbab)

**Kor.Operations.Mcp.Tests/Analytics** · 8 of 8

- DmPerformanceServiceTests.cs (28, c2919746fc) · EmployeeIdentityTests.cs (181, 4a56115a78) · EmployeePerformanceServiceTests.cs (261, ccdf9b92bc) · EmployeeTrendTests.cs (120, 1ad968b611)
- GradeSynopsisTests.cs (170, 3f30d0640c) · PerformanceScoringTests.cs (149, 42151ba89f) · PmPerformanceServiceTests.cs (99, a6e31b0197) · YearTrendServiceTests.cs (167, 3e4f836051)

**Supplement · Kor.Operations.App/BusinessDevelopment/Briefs** · 1 of 1

- HtmlBriefPdfGenerator.cs (672, 89427e967d)

**Supplement · Kor.Operations.App/CompositionModules** · 2 of 2

- FinancialsModule.cs (63, 2773c803ba) · AppModule.cs (225, 008c98b485)

**Supplement · Kor.Operations.App/Crm** · 1 of 1

- DeltekLookupService.cs (433, b6307ae370)

**Supplement · Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/Fixtures/WORKBOOKS_BEFORE_D11** · 4 of 4

- draft.txt (61, db4ec864fd) · eng.txt (61, 972df47ad8) · groups.txt (140, dfebc7c8db) · meeting.txt (131, 1c008887af)

**Supplement · Kor.Operations.App/PMTools** · 17 of 17

- AnalyticsAiService.cs (94, a60001885d) · BulkObservableCollection.cs (29, f9c63d812f) · CalendarHeatmapModels.cs (133, c90edc1e4b) · CalendarHeatmapPanel.xaml (226, fd128ec9bc)
- CalendarHeatmapPanel.xaml.cs (206, f84f6694a8) · ComparisonBrushConverter.cs (39, 56a3519db5) · ComparisonConverters.cs (35, d8fc8a4654) · ConstructionTypeSummaryRow.cs (19, 4a8b604aa9)
- DetailMetric.cs (32, 4c86963baa) · EmployeeScoreSnapshotStore.cs (135, d08c3ef516) · FeeBandSummaryRow.cs (21, 44baaf613f) · LatestWinsRunner.cs (68, 3f05523a87)
- PmToolsWindowHeader.cs (29, 3ed72cf892) · ProjectWeekDrillDownWindow.xaml (117, 6201256e2e) · ProjectWeekDrillDownWindow.xaml.cs (125, 90ab24592e) · StaffHoursDetailWindow.xaml (295, 065ef56908)
- StaffHoursDetailWindow.xaml.cs (244, ca83e1ff8b)

**Supplement · Kor.Operations.App/PMTools/SQL** · 1 of 1

- EmployeeScoreSnapshots.sql (27, 6c85887632)

**Supplement · Kor.Operations.App/Services** · 2 of 2

- CollectionsClient.cs (135, 357d97bf6f) · McpDtos.cs (101, 44763c8670)

**Supplement · Kor.Operations.App/Shared** · 1 of 1

- PeerBudgetEstimator.cs (120, e04bc31a14)

**Supplement · Kor.Operations.App/Views** · 1 of 1

- InvoicePickerRow.cs (50, d35e433dd2)

**Supplement · Kor.Operations.Business** · 1 of 1

- Kor.Operations.Business.csproj (29, 8fd38e2c4a)

**Supplement · Kor.Operations.Core** · 1 of 1

- MathHelpers.cs (12, f6a404897b)

**Supplement · Kor.Operations.Data** · 1 of 1

- SqlFinancialPortfolioSnapshotStore.cs (159, 16ae04103b)

**Supplement · Kor.Operations.Mcp/Collections** · 1 of 1

- CollectionsRepository.cs (416, 242db6ae1a)

## 2. Clean-up for partners

### Screen copy and controls

| Screen and location | Current wording or interaction | Smallest useful change |
|---|---|---|
| Overview bar FinancialsWindow.xaml:162–204 FinancialsWindow.xaml.cs:40–41,66–70,116–135 | Tools, Dump Deltek Schema, Refresh, Last refreshed | Keep the dump Debug-only and out of recording instructions. Say “Refresh project data”, show completion, source period and stale status separately. |
| Scope and launchers FinancialsWindow.xaml:211–234,384–460 FinancialsService.cs:554–560 FinancialsViewModel.cs:456–467 | Every active job, every project, past jobs, last 12 weeks, AR under lien… | Say “Eligible active projects”. Mark which sections follow the selector. Use “Current and former projects”, “Staff hours by period” and “Collections cases”. Visually distinguish six views from three new windows. |
| Budget assumptions FinancialsWindow.xaml:244–250,274–330,1132–1133 FinancialsService.cs:398–419,1607–1610 FinancialsWindow.xaml.cs:73–84 | Down arrow, Method, Budget Estimation, Fee per engineering hour, Budget Src, Recalculate | Make arrow reflect state. Show draft vs applied method, CAD or source currency per hour, inverse split, three-peer minimum and fallback. Use “Recalculate project hours” with a session-scope warning. Replace Deltek-first legend with actual three row values. |
| 1 · Overview totals FinancialsWindow.xaml:509–519,557–729 FinancialsHeadlineCalculator.cs:28–51 | Money, Hours, Remaining work, lifetime, Team-Days | State currency, included jobs, posted plus pending, production hours only and hours per team-day in headings. Distinguish negative remaining from zero work. |
| Overview grid FinancialsWindow.xaml:917–929,967–997,1045,1096,1117–1142 FinancialsWindow.xaml.cs:474,489–497 | Hotlist, Mult, Margin, Profit, Draft%, Eng%, Fee/Hours, tooltip promises sync in about five seconds | Use “Hot list · edits Deltek”, pending/saved/failed feedback, “Fee multiplier”, “Estimated project margin/profit”, “Draft/Eng budget used” and explicit rate denominator. Add Open project beside double-click. |
| Overview health and capacity FinancialsWindow.xaml:767–806,1176–1276,1281,1411 FinancialsViewModel.cs:498–504 FinancialsWindow.xaml.cs:263–289 | Watch, At Risk, Engineering/Drafting Capacity Risk, Export to Excel | Match the trend legend to the four underlying levels. State CAD basis. Label this “Project hours vs budget” to distinguish it from staff load. Identify selected discipline, filters and exported billing basis on the button and sheet. |
| 2 · Executive Summary ExecutiveSummaryView.xaml:106–117,230–265,306–337,391–406 ExecutiveSummaryService.cs:576–615,641,676–699 | Last updated, Copy Summary, Details, Trends, Alerts | Add scope, as-of and coverage to copy. Use “Open [metric] details”. Separate labor margin from GL net income, identify GL definition and Org, and show source failure in every affected card. |
| Metric details MetricDetailWindow.xaml:97–156,243–253,261–354,421–559,635–738,849–960,1063–1166,1265–1404 MetricDetailVm.cs:701–765 | Data Points, Prev/Next, Payer Breakdown, Technical Query, Copy summary | Put metric, scope, currency and window above each breakdown. Name pagers by table. Separate phase aging and invoice balance. Use “Project” when only project name is available. State whether copy includes rows and which billing basis. Hide empty technical sections. |
| 3 · P&L Report GlProfitLossView.xaml:55–127,211–289,305–310,398–403 GlProfitLossView.xaml.cs:219–249,365–375 | Billed, Posted (GL), Both, Org, Flip Sign, Hide zeros, hidden table, Range, Last 12 | Explain invoice vs posted ledger, entity codes and currency. Show selected GL table read-only. Label the sign affected and actual period endpoints. Show both grids when Both is chosen. Identify export contents before saving. |
| P&L drill GlProfitLossView.xaml.cs:518–535,575–644 | Line Item Details, Close | Include basis, account group, period, Org, FX and subtotal in the title area. Offer the same drill on the second grid. |
| 4 · Partner Financials PartnerFinancialsView.xaml:87–129,174,197–202,247–252,291–296,335–347,369–417 PartnerFinancialsViewModel.cs:355,427–441,591–599 | INFO, +, LY, CY, YoY, 60-Month Billing History | Say “Principal at time of query”, label row expansion by partner, use actual years and comparable months, expose the conversion year and native currency. Mark months with no postings distinctly. |
| 5 · Clients FinancialsWindow.xaml:1571–1584,1648–1703,1967–1971,2032–2034,2090–2116 FinancialsWindow.xaml.cs:226–250 | Lifetime, Active AR, In Collections, Cold, Top Client, Open Collections Case | Define included projects, cold threshold and ranking metric inline. Use “Outside cases” and “In unresolved cases”. Distinguish unavailable case data. Name the selected client on the case action and say create or edit. |
| 6 · Revenue Forecast FinancialsWindow.xaml:427,2202–2250,2296–2298,2356–2358,2383–2391,2446–2481 FinancialsViewModel.cs:250–264,316–342 | Billed, actual, partial, methodology says uncapped, tooltip says tapers to zero | Use “Posted fee history and projection”, display included months and partial rule. Mark backlog/runway with project scope and steady-state projection as uncapped. Remove taper claim. |
| Analytics & Insights · view picker and filters HistoricalAnalyticsViewModel.FilterBar.cs:27–46,110–123 HistoricalAnalyticsWindow.xaml:109–117,154–185,209–263 | VIEW, Quick picks, Data, Opened, Who?, ×, Clear all | Show the default inclusion rule and matching counts. Use “Opening year”, “Project manager”, “Drafting manager”, “Remove [filter]” and “Restore defaults” for reset. Keep filters visibly inapplicable on grades. |
| Analytics cards HistoricalAnalyticsWindow.xaml:292–363 HistoricalAnalyticsViewModel.cs:620–624,780–825,841–856 | Engineering vs Drafting, Fee Earned, low/typical/high, Accuracy ±50%, firm billable alongside filtered numbers | Identify median shares vs weighted mix. Say “Fee per production hour · 25th / median / 75th percentile”, show qualifying n per card and “Actual hours 50–150% of estimate”. Badge firm-wide data. Show no sample separately from 0%. |
| Analytics 1 · Projects HistoricalAnalyticsWindow.xaml:409–410,486,507–559,1215–1258,1284–1355,1369–1441,1492–1494 | PM, Eng%, Sub%, Net Fee, Est, Total (all codes), 90+ and peer estimates | Add Draft% beside Eng%. Say “Subconsultant cost / fee”, “Contract fee less subs”, “Hours by included code”, “Over 90 days” where strictly greater. Mark peer vs fallback and timeline period. |
| Analytics 2 · PM Summary HistoricalAnalyticsWindow.xaml:580–581,624,648–652 HistoricalAnalyticsViewModel.cs:310–342 PmPerformanceService.cs:63–92 | PM, billed %, Sub%, AR 90+, first six months | Expand manager and measures. Align posted vs pending with the side panel. Explain the first-window endpoints and missing sample behavior. |
| Analytics 3 · DM Summary HistoricalAnalyticsWindow.xaml:660,694,718–722 DmPerformanceService.cs:10–41 | DM and parallel manager columns | Say “Drafting manager”. Share the same header definitions and show unassigned rows and sample size. Explain why manager and employee grades are different. |
| Analytics 4 · Performance Summary HistoricalAnalyticsWindow.xaml:373–393,730–732,796,1088–1106 HistoricalAnalyticsViewModel.cs:168–184,433–487 PerformanceScoring.cs:82–124 | Score, Typical, How to read the grades, spaced DETAILS | Display role, qualifying hours, evidence window for each component, baseline, comparator count and interval near the grade. Label point score vs band. Replace spaced text with “Details”. Explain unavailable grades in the row. |
| Trust box GradeTrust.cs:22–39 HistoricalAnalyticsHelpWindow.xaml:143–159 | Why you can trust this grade, “not luck”, “It predicts” | Use “Historical checks · 19 Dec 2026”. Label samples, measured associations and limitations. Remove guarantees and distinguish individual uncertainty from cohort evidence. |
| Review sheet HistoricalAnalyticsWindow.xaml:1090–1092 HistoricalAnalyticsWindow.xaml.cs:155–169 GradeReviewSheet.cs:20–75,97–100 | Review sheet (PDF) saves and opens automatically | Say “Save and open [person]’s review PDF”. Show destination, revision, period and whether evidence is abbreviated. Remove page-count and full-list promises until verified. |
| Analytics 5 · Fee Bands HistoricalAnalyticsWindow.xaml:828–894 HistoricalAnalyticsViewModel.cs:873–924 | Fee Band, Eng%, Draft%, Sub%, AR | State currency and boundaries, excluded fee cases, weighted labor split vs cost percentage, and count of comparable budgets. |
| Analytics 6 · Construction Type HistoricalAnalyticsWindow.xaml:909–971 HistoricalAnalyticsViewModel.cs:935–963 | Eng%, Draft%, Sub% look like one split | Group two production shares together, use “Sub fees / fee” with aggregation indicated and separate it visually. |
| Analytics 7 · YoY Trend HistoricalAnalyticsWindow.xaml:986–1060 YearTrendService.cs:11–40 | YoY, Fee Active and mix percentages | Say “Lifetime results by project opening year”. Mark open cohorts as incomplete and explain fee-weighted active share. |
| Analytics Help HistoricalAnalyticsHelpWindow.xaml:12–22,59–90,132–159,174–182,203–218 PeerBudgetEstimator.cs:49–59,102–108 HistoricalAnalyticsViewModel.FilterBar.cs:27–33 | THE FOUR VIEW MODES, every number, peer tolerance, glossary Billable % | List seven views. Describe tiered ±15% then ±30% matching, minimum sample, grade windows and separate billability denominators. Replace unsupported medians and broad claims. |
| Staff Utilization StaffUtilizationWindow.xaml:103–144,153–198,284–329,372–391 StaffUtilizationWindow.xaml.cs:159–167,218–251 | This Week, 4-Wk Avg, Trend, Cost / Billable Hr, High | Provide exact dates, weekly target and ±10% comparison, currency and time-code rule. Say “Reported workload” and mark staff absent from time records. |
| Staff detail StaffHoursDetailWindow.xaml:110–112,148–186,201–203,264,281 CalendarHeatmapPanel.xaml:50–76,158 ProjectWeekDrillDownWindow.xaml:63–99 StaffHoursDetailWindow.xaml.cs:187–201 | By Project, By Week, Calendar, Reg, Ovt, vs 37.5, month arrows | Carry the chosen dates and employee through all views. Expand overtime, explain special overtime, show partial weeks and month names on arrow buttons. |
| Collections CollectionsWindow.xaml:75–90,135–154,168–188 CollectionsViewModel.cs:204–215 | Active only, New Case, ClientID, LegalAmount, OpenedBy, LastUpdatedAt | Say “Unresolved only”, show count and state, client name with ID and “Case amount [currency]”. Space headings and add explicit Edit selected case. Separate zero cases and service failure. |
| Collections editor CollectionsCaseWindow.xaml:91–107,146–172,206–275,306–362 CollectionsCaseViewModel.cs:331–398 | Legal $, Mark Lien, Write Off, Resolve, Select All, no open AR | Label case-status saves and financial side effects precisely. Clarify that recording a status does not itself post a Deltek adjustment. Identify selected currency, locked links, paid history, due vs invoice age, and the alert exclusion rule. |
| KPI Dictionary FinancialMetricDictionaryWindow.xaml:27–48,89–150 FinancialMetricDictionaryWindow.xaml.cs:55–70 FinancialMetricDefinitions.cs:172–185 | All / Financial / PM, Technical Query above Formula, duplicate display names | Offer actual categories including Analytics, Staff, Executive and P&L. Label formula as formula. Search hint should match the four fields. Qualify repeated names with category and stable key. |
| Project detail ProjectFinancialDetailWindow.xaml:209–273,380–445,463–504,563–759,777–878 ProjectFinancialDetailWindow.xaml.cs:534–572,700–789 | PM, Sub/AP, Multiplier, Tracked Work, $/Hr, Discipline, No active delivery risks | Use the same scope, currency and pending split as Overview. Explain X task types, billed vs contracted rate and inspection-day basis. Rename percentages by denominator. Add expand hints and distinguish missing risk drivers from low risk. |

### KPI Dictionary collisions

The 11 definition files contain 201 keyed entries in the static scan. Eight display names repeat. FinancialMetricDefinitions.cs:172–185 keeps the first key for a label. Navigate by key and show the category as a qualifier. The following are the two declaration sites for each collision.

| Label | Locations |
|---|---|
| Backlog | Definitions.Core.cs:153 Definitions.Executive.cs:108 |
| % Billed | Definitions.Core.cs:249 Definitions.Historical.cs:63 |
| Delivery Risk | Definitions.Core.cs:303 Definitions.PmTools.cs:158 |
| AR Outstanding | Definitions.Executive.cs:50 Definitions.Historical.cs:183 |
| Project Manager | Definitions.Historical.cs:26,156 |
| Fee | Definitions.Historical.cs:56 Definitions.PmTools.cs:181 |
| Inspection Hours | Definitions.Historical.cs:237 Definitions.PmTools.cs:149 |
| Billable % | Definitions.Historical.cs:307 Definitions.StaffUtilization.cs:110 |

### Terminology to keep consistent

| Distinction | Use across screens |
|---|---|
| Fee, earned, invoiced and collected | “Contract fee”, “posted fee or revenue fallback”, “invoice ledger”, “outstanding AR” and “pending above posted” are separate amounts. Show FX date and native/CAD totals. FinancialsService.cs:604,645–665 ProjectAnalyticsService.cs:140–159 BilledFinancialsService.cs:191–218 RecentBilledService.cs:138–139 |
| Backlog and unbilled | Mark signed portfolio remainder, zero-floored project runway and accounting WIP separately. FinancialsHeadlineCalculator.cs:28–51 FinancialsViewModel.cs:261–264 WipFinancialsService.cs:219,323 |
| Eng%, Draft%, Sub% | Label budget used in Overview and share of production hours in Analytics. Sub% uses money. FinancialsWindow.xaml:1134–1136 HistoricalAnalyticsWindow.xaml:949–957 HistoricalAnalyticsViewModel.cs:958–960 |
| Billable %, utilization and delivery | Specify project time, available time after leave, weekly capacity or project burn. They have different denominators. StaffUtilizationWindow.xaml.cs:218–223 EmployeePerformanceService.cs:120–131 HistoricalAnalyticsViewModel.cs:620–624 DeliveryConfidenceCalculator.cs:27–34 Definitions.StaffUtilization.cs:16–19 |
| Typical and average | Use median, ratio of totals or arithmetic mean as implemented. Show population and minimums. HistoricalAnalyticsViewModel.cs:780–825,935–963 PerformanceScoring.cs:103–124 YearTrendService.cs:11–40 |

### UI Automation inventory

The static gap is the absence of an explicit name or ID on the element. This list uses the file heading and the opening line of each element. Templates are listed once for every instance they generate. A literal button caption, menu header or TextBlock can still be a usable WPF name. A bound caption can vary and the same Prev/Next or + can occur many times. An x:Name is an ID candidate. A text descendant is not a reliable name for its button. The recorder’s actual peer tree, off-screen state and header virtualization require a running build.

The index includes the text and containers around headings and cards so a recorder can find the exact source location. For a literal, keep the visible text and add an ID where it repeats. For a bound or nested title, give the actionable parent a stable ID and its own spoken name. For a row action, bind the name to action plus project, invoice or employee. Name data grids by measure and scope. For a passive Border or Grid, put the ID on its heading or focusable child. Plain layout elements may have no peer, so the container lists are a conservative inventory, not a count of unreachable controls. Named elements, styles, column definitions and decorative geometry are outside this gap list.

An action identified below by a handler such as HelpBtn_Click has no direct literal caption on the button. The handler is a source locator only. Opening lines for controls in the index may precede the line carrying the script’s name or ID.

**Highest priority recording gaps**

- ExecutiveSummaryView.xaml:238–265,316–337,401–406 has three repeating button templates. Bind the parent name to metric and scope. At FinancialsWindow.xaml:175–190,926–929 label Refresh and each Hot list edit independently of style and tooltip.
- MetricDetailWindow.xaml:179–253,451–626,665–1370 needs per-table IDs and unique page actions. PartnerFinancialsView.xaml:129–174,248–296,347 needs names for grids and partner toggles. GlProfitLossView.xaml.cs:575–644 creates a grid, title, subtitle and Close button in code. Give Line Item Details a named grid and title.
- ProjectFinancialDetailWindow.xaml:41,457,511,571,632,705 uses pointer handlers on content. Provide keyboard-invokable expand controls for fee, phase and employee rows. At HistoricalAnalyticsWindow.xaml:96–101 label the Help button itself. HistoricalAnalyticsWindow.xaml:109–117 already supplies a View name and item names.
- GlProfitLossView.xaml:64,70,77–84 and CollectionsCaseWindow.xaml:156 need From, To, GL table, Org and Lien expiry labels. The hidden table selector is not a recording target. StaffUtilizationWindow.xaml:137,153 CalendarHeatmapPanel.xaml:50–60 already have IDs. Associate them with speech-friendly names. Give the repeating headers in StaffUtilizationWindow.xaml:180–329 stable IDs independent of their TextBlock children.

#### FinancialsWindow.xaml

**Overview bar**

- Actions and selectors — 162 MenuItem Tools · 167 MenuItem KPI Dictionary · 175 Button RefreshBtn_Click · 192 Button Close
- Card and layout candidates — Grid 134 · Border 153, 209
- Text with a literal fallback — 200 Last refreshed: · 211 Which projects? · 222 Only the jobs on the Deltek hot list · 234 Every active job, on the hot list o…
- Variable, styled or inline text — TextBlock 201, 203, 218, 230

**Budget and status**

- Actions and selectors — 328 Button Recalculate
- Card and layout candidates — Border 242, 271, 279, 285, 348, 361 · Grid 373
- Text with a literal fallback — 244 How are hours budgets set? · 250 Budget assumptions ▾ · 274 Each project's hours budget is set … · 278 Method: · 299 Budget Estimation · 306 These rates feed the formula only. … · 311 Fee per engineering hour $ · 315 Fee per drafting hour $ · 322 Target fee per hour $
- Variable, styled or inline text — TextBlock 251, 300, 303, 319, 355, 368

**Navigation**

- Card and layout candidates — Border 432 · ScrollViewer 468 · Grid 472, 474
- Text with a literal fallback — 384 VIEW · 389 Overview · 390 Every project's fee, hours and bill… · 396 Executive Summary · 397 Revenue, billings, AR and delivery · 403 P&L Report · 404 Revenue, expenses and net income · 410 Partner Financials · 411 Billings by partner, year over year · 418 Clients · 419 Fee, billings, AR and history per c… · 426 Revenue Forecast · 427 24 months billed, 12 months ahead · 433 OPEN IN ITS OWN WINDOW · 441 Staff Utilization ↗ · 442 Each person's hours, last 12 weeks · 450 Analytics & Insights ↗ · 451 Past jobs, trends and staff grades · 459 Collections ↗ · 460 AR under lien, foreclosure or write…

**Overview**

- Actions and selectors — 926 CheckBox HotlistCheckbox_Click
- Card and layout candidates — ScrollViewer 482 · Border 487, 508, 511, 514, 523, 569, 589, 621, 641, 661, 681, 701, 721, 741, 751, 768, 802, 821, 835, 848, 861, 888, 981, 998, 1046, 1097, 1161 · Grid 490, 753, 759, 810, 881, 1162, 1169
- Text with a literal fallback — 509 Money · 512 Hours · 515 Remaining work · 519 Projects · 557 Total Fees (lifetime) · 577 Total Fee Billed (lifetime) · 609 Hours Spent · 629 Hours Budgeted · 649 Total Unbilled (lifetime) · 669 % Fee Unbilled · 689 Hours Remaining · 709 % Hours Spent · 729 Team-Days Remaining · 767 Portfolio Delivery Health · 774 Shows how many projects are financi… · 781 Critical · 785 At Risk · 789 Watch · 793 High Confidence · 801 Portfolio Risk Exposure · 980 % Billed · 997 Mult · 1045 Margin · 1096 Profit
- Variable, styled or inline text — TextBlock 521, 536, 570, 573, 590, 593, 622, 625, 642, 645, 662, 665, 682, 685, 702, 705, 722, 725, 742, 745, 771, 803, 806, 825, 826, 831, 838, 839, 844, 851, 852, 857, 865, 866, 871, 982, 999, 1024, 1047, 1072, 1098

**Capacity**

- Actions and selectors — 1196 Button Engineering · 1216 Button Drafting · 1250 ComboBox UtilizationPmOptions (bound) · 1258 ComboBox UtilizationRiskOptions (bound) · 1266 TextBox UtilizationSearchText (bound) · 1273 Button Export to Excel
- Card and layout candidates — Border 1183, 1214 · Grid 1189, 1238, 1543, 1546, 1549
- Text with a literal fallback — 1249 PM · 1257 Risk · 1265 Search
- Variable, styled or inline text — TextBlock 1176, 1177, 1372, 1502

**Clients**

- Actions and selectors — 1581 TextBox ClientSearchText (bound) · 1584 Button Open Collections Case
- Data and repeated items — 2116 DataGrid SelectedClient.Projects (bound)
- Card and layout candidates — Grid 1556, 1565, 1598, 1717, 2012, 2057 · Border 1564, 1608, 1623, 1638, 1656, 1671, 1684, 1697, 1725, 1768, 1773, 1847, 1895, 1944, 2011, 2040, 2068, 2075, 2087, 2100
- Text with a literal fallback — 1571 Client Lifetime Analytics · 1579 Search: · 1614 TOTAL CLIENTS · 1629 LIFETIME FEE · 1648 ACTIVE AR · 1659 IN COLLECTIONS · 1677 AT RISK CLIENTS · 1680 significant aged AR · 1690 COLD CLIENTS · 1693 re-engage candidates · 1703 TOP CLIENT · 1763 ⭐ · 1771 AR RISK · 1776 COLD · 1846 Mult · 1894 Margin · 1943 Profit · 2031 👤 · 2032 Select a client · 2034 View their full project history and… · 2071 LIFETIME FEE · 2078 LIFETIME BILLED · 2090 ACTIVE AR · 2103 90+ AGED AR (ACTIVE)
- Variable, styled or inline text — TextBlock 1573, 1615, 1616, 1630, 1631, 1650, 1651, 1661, 1662, 1679, 1692, 1704, 1706, 1767, 1848, 1873, 1896, 1921, 1945, 2043, 2045, 2072, 2079, 2092, 2093, 2105, 2106

**Forecast**

- Data and repeated items — 2486 ItemsControl ForecastTimeline (bound) · 2551 DataGrid ForecastTimeline (bound)
- Card and layout candidates — Grid 2185, 2195, 2262, 2461, 2494 · Border 2194, 2211, 2272, 2302, 2332, 2362, 2395, 2425, 2460, 2469, 2473, 2477, 2499, 2550 · ScrollViewer 2485
- Text with a literal fallback — 2202 Revenue Forecast · 2203 24 months of historical billings + … · 2217 Forecast Methodology · 2223 1. Partial-month detection · 2224 Recent months with revenue &lt; 40%… · 2228 2. Per-month forecast formula · 2229 forecast[i] = (baseline + slope × i… · 2245 3. Steady-state assumption · 2246 The forecast is NOT capped by curre… · 2250 What's NOT modeled: large lumpy win… · 2255 ? · 2280 Trailing 12 Months · 2296 TRAILING 12 MONTHS · 2298 actual fee billed · 2310 Trailing 3 Months · 2326 TRAILING 3 MONTHS · 2328 recent pace · 2340 Current Backlog · 2356 CURRENT BACKLOG · 2358 unbilled fee · 2370 Months of Runway · 2383 Assumes no new project wins. Add ne… · 2389 MONTHS OF RUNWAY · 2391 months at current pace · 2403 Forecast — Next 3 Months · 2419 FORECAST NEXT 3 MO · 2421 projected · 2433 Forecast — Next 12 Months · 2446 Tapers to zero in late months when … · 2452 FORECAST NEXT 12 MO · 2454 projected · 2467 MONTHLY FEE BILLED · 2471 actual · 2475 partial · 2479 forecast · 2481 (scaled to highest month — hover ba… · 2508 ⚠ Still being posted in Deltek — ex…
- Variable, styled or inline text — TextBlock 2206, 2218, 2232, 2236, 2240, 2281, 2285, 2289, 2297, 2311, 2315, 2319, 2327, 2341, 2345, 2349, 2357, 2371, 2375, 2379, 2390, 2404, 2408, 2412, 2420, 2434, 2438, 2442, 2453, 2503, 2504, 2505, 2538

#### ExecutiveSummaryView.xaml

- Actions and selectors — 108 Button Copy Summary · 238 Button KpiCard_Click · 316 Button TrendCard_Click · 401 Button AlertCard_Click
- Data and repeated items — 230 ItemsControl Kpis (bound) · 313 ItemsControl Trends (bound) · 398 ItemsControl Alerts (bound)
- Card and layout candidates — Grid 39, 97, 244, 291, 299, 317, 365, 384 · Border 124, 136, 148, 187, 229, 252, 298, 329, 342, 366, 383
- Text with a literal fallback — 57 Details · 106 Executive Summary · 117 Last updated: · 306 Trends · 307 Recent revenue, billings, AR, and d… · 391 Alerts · 392 Portfolio signals from current Delt…
- Variable, styled or inline text — TextBlock 118, 119, 120, 131, 143, 169, 208, 260, 265, 268, 275, 325, 337, 350, 356, 357, 403, 404

#### MetricDetailWindow.xaml

- Actions and selectors — 243 Button Prev · 253 Button Next · 520 Button Prev · 530 Button Next · 538 Expander Invoice-Level Detail · 616 Button Prev · 626 Button Next · 720 Button Prev · 730 Button Next · 831 Button Prev · 841 Button Next · 942 Button Prev · 952 Button Next · 1045 Button Prev · 1055 Button Next · 1148 Button Prev · 1158 Button Next · 1247 Button Prev · 1257 Button Next · 1360 Button Prev · 1370 Button Next · 1378 Expander Technical Query · 1380 TextBox TechnicalQueryText (bound) · 1403 Button Copy summary · 1404 Button Close
- Data and repeated items — 115 ItemsControl BulletPoints (bound) · 136 ItemsControl Facts (bound) · 179 DataGrid PagedProjectDrilldownRows (bound) · 283 DataGrid PagedCashAccountRows (bound) · 354 DataGrid PagedCashHistoryRows (bound) · 451 DataGrid PagedArOutstandingRows (bound) · 559 DataGrid PagedArInvoiceRows (bound) · 665 DataGrid PagedWipUnbilledRows (bound) · 768 DataGrid PagedBacklogRows (bound) · 879 DataGrid PagedBillingsRows (bound) · 990 DataGrid PagedBudgetBurnRows (bound) · 1093 DataGrid PagedUtilizationRows (bound) · 1196 DataGrid PagedDeliveryRiskRows (bound) · 1295 DataGrid PagedTrendPayerRows (bound)
- Card and layout candidates — Grid 10, 19, 54, 65, 90, 119, 139, 166, 271, 341, 431, 546, 645, 748, 859, 970, 1073, 1176, 1275 · Border 18, 35, 49, 71, 89, 161, 266, 336, 426, 541, 640, 743, 854, 965, 1068, 1171, 1270, 1379 · ScrollViewer 99
- Text with a literal fallback — 61 Trend · 97 Details · 101 Business Definition · 111 Key Points · 124 • · 135 Data Points · 156 Project Breakdown · 261 Cash Accounts Included · 331 Cash History (Last 12 Months) · 421 AR Aging Breakdown · 635 WIP Project Breakdown · 738 Backlog by Project · 849 Billings by Project · 960 Budget Burn by Project · 1063 Utilization by Project · 1166 Delivery Risk Projects · 1265 Payer Breakdown · 1394 Tip: use Copy summary to paste into…
- Variable, styled or inline text — TextBlock 26, 28, 41, 62, 79, 105, 125, 144, 147, 174, 248, 278, 349, 440, 445, 525, 554, 621, 654, 659, 725, 757, 762, 836, 868, 873, 947, 979, 984, 1050, 1082, 1087, 1153, 1185, 1190, 1252, 1284, 1289, 1365

#### GlProfitLossView.xaml

Generated chart labels and column headers also depend on text or templates at BilledFinancialsPresenter.cs:573,670–689 and GlProfitLossPresenter.cs:424,696–740. Assign each column a stable measure and period and expose the same name in the header peer.

- Actions and selectors — 78 ComboBox Tables (bound) · 84 ComboBox nested content · 100 CheckBox Hide zeros · 104 Button KPI Dictionary · 112 Button Refresh · 120 Button Export to Excel
- Card and layout candidates — Grid 34, 41, 132, 149, 199, 257, 275, 299 · Border 40, 131, 138, 208, 212, 220, 224, 232, 236, 244, 248, 256, 267, 282, 337, 429
- Text with a literal fallback — 55 View: · 63 From: · 69 To: · 83 Org: · 211 Revenue (Range) · 223 Expenses (Range) · 235 Net Income (Range) · 247 Net Margin (Range) · 266 Net Income Trend (Last 12) · 281 Rev vs Exp (Last 12) · 287 Rev · 289 Exp
- Variable, styled or inline text — TextBlock 146, 165, 178, 192, 213, 216, 225, 228, 237, 240, 249, 252, 268, 283, 344, 349, 436, 441

#### PartnerFinancialsView.xaml

- Actions and selectors — 92 ComboBox Years (bound) · 128 TabItem CombinedGridTitle (bound) · 174 Button ToggleBtn_Click · 247 TabItem CadGridTitle (bound) · 252 Button + · 291 TabItem UsdGridTitle (bound) · 296 Button + · 335 TabItem YoY
- Data and repeated items — 129 DataGrid CombinedRows (bound) · 248 DataGrid CadRows (bound) · 292 DataGrid UsdRows (bound) · 347 DataGrid YoyRows (bound) · 370 ItemsControl ChartEntries (bound) · 391 ItemsControl ChartEntries (bound) · 418 ItemsControl MonthBars (bound) · 431 ItemsControl Segments (bound)
- Card and layout candidates — Grid 38, 48, 222, 274, 318, 361, 373, 394, 426 · Border 47, 60, 115, 126, 337, 367, 380, 388, 403, 405, 415, 439, 443 · UniformGrid 421
- Text with a literal fallback — 56 Partner Financials · 87 Year · 106 Loading · 197 PARTNER / PROJECT · 202 INFO · 339 LY Total · 341 CY Total · 343 Difference · 369 Billings by Partner · 390 Year-over-Year Growth · 417 60-Month Billing History by Partner
- Variable, styled or inline text — TextBlock 69, 76, 123, 227, 234, 239, 279, 323, 340, 342, 344, 379, 381, 402, 406, 445, 446

#### HistoricalAnalyticsWindow.xaml

**Navigation**

- Actions and selectors — 96 Button HelpBtn_Click · 104 Button Close
- Card and layout candidates — Grid 77 · Border 87, 147
- Text with a literal fallback — 100 ? · 101 Help · 107 VIEW
- Variable, styled or inline text — TextBlock 149

**Filters**

- Actions and selectors — 160 Button Label (bound) · 173 ComboBox StatusOptions (bound) · 176 ComboBox HoursFilterOptions (bound) · 179 ComboBox YearOptions (bound) · 211 ComboBox PmOptions (bound) · 213 ComboBox DraftingMgrOptions (bound) · 223 ComboBox ConstructionTypeOptions (bound) · 225 ComboBox ProjectCategoryOptions (bound) · 227 ComboBox DraftingTypeOptions (bound) · 263 Button Clear all
- Data and repeated items — 156 ItemsControl QuickPicks (bound) · 238 ItemsControl ActiveFilterChips (bound)
- Card and layout candidates — Border 169, 206, 218, 272 · Grid 181
- Text with a literal fallback — 154 QUICK PICKS · 171 Which projects? · 172 Status: · 175 Data: · 178 Opened: · 185 Search job # or name… · 209 Who? · 210 PM: · 212 Drafting Mgr: · 221 What kind? · 222 Construction: · 224 Category: · 226 Drafting: · 236 narrowed by: · 249 ×
- Variable, styled or inline text — TextBlock 234, 248

**Summary cards**

- Card and layout candidates — Border 277, 289, 301, 314, 356, 359, 371 · Grid 368
- Text with a literal fallback — 292 ENGINEERING vs DRAFTING · 304 FEE EARNED PER HOUR (low / typical … · 317 BUDGET ESTIMATE ACCURACY (±50%) · 320 The median percentage by which esti… · 331 Of all hours logged by the firm, wh… · 335 Money paid to outside firms (geotec… · 339 Total unpaid invoices across visibl… · 350 Projects not shown because of your … · 355 │ · 357 Low earning rate · 360 High subconsultant cost · 362 Red text · 363 = overdue invoices (90+ days)
- Variable, styled or inline text — TextBlock 280, 281, 293, 305, 319

**Grades and trust**

- Data and repeated items — 374 ItemsControl GradeTrustShortPoints (bound)
- Card and layout candidates — Border 384 · Grid 402
- Text with a literal fallback — 377 ✓ · 386 How to read the grades · 387 1. · 389 2. · 391 3. · 393 4.
- Variable, styled or inline text — TextBlock 373, 378, 388, 390, 392, 394

**YoY Trend**

- Card and layout candidates — Border 1078, 1086 · Grid 1079

**Selection details**

- Data and repeated items — 1112 ItemsControl DetailMetrics (bound) · 1441 DataGrid DataContext.SimilarProjects (bound) · 1494 DataGrid RevenueTimeline (bound)
- Card and layout candidates — ScrollViewer 1098 · ContentControl 1115 · Grid 1122, 1219, 1288, 1339, 1373, 1415 · Border 1139, 1152, 1185, 1188, 1192, 1195, 1198, 1201, 1205, 1208, 1214, 1283, 1334, 1368, 1394, 1413, 1478, 1491, 1535
- Text with a literal fallback — 1088 D E T A I L S · 1215 FINANCIAL · 1217 Net Fee and Net $/Hr are the number… · 1228 Total Fee · 1230 % Billed · 1242 Subconsultant Cost · 1244 Subconsultant % · 1258 Fee / Hr · 1284 HOURS · 1286 Top = production hours (eng + draft… · 1301 Engineering · 1303 Drafting · 1305 Eng / Draft Split · 1314 Inspection Hrs · 1316 Total Inspections · 1318 Inspections Last Month · 1320 Doc Prep · 1322 General · 1324 Admin · 1326 Non-Billable · 1329 Total (all codes) · 1335 BUDGET ESTIMATION (peer-based) · 1337 Estimated from median hours of simi… · 1347 Peers Used · 1353 Est Eng Budget · 1355 Est Draft Budget · 1369 ACCOUNTS RECEIVABLE · 1371 Unpaid invoices for this project. 9… · 1381 AR Outstanding · 1383 Current (0-30d) · 1385 31-60 days · 1387 61-90 days · 1389 90+ days · 1396 SIMILAR COMPLETED PROJECTS · 1423 Peer Median Eng Hrs · 1427 Peer Median Draft Hrs · 1431 Peer Median Total · 1434 Peer Median $/Hr · 1492 REVENUE TIMELINE
- Variable, styled or inline text — TextBlock 1110, 1111, 1127, 1128, 1141, 1156, 1182, 1183, 1186, 1190, 1193, 1196, 1199, 1203, 1206, 1209, 1229, 1231, 1243, 1245, 1246, 1254, 1257, 1259, 1260, 1268, 1271, 1272, 1302, 1304, 1306, 1311, 1315, 1317, 1319, 1321, 1323, 1325, 1327, 1330, 1348, 1354, 1356, 1357, 1360, 1361, 1364, 1382, 1384, 1386, 1388, 1390, 1397, 1407, 1425, 1429, 1432, 1435, 1481

#### HistoricalAnalyticsHelpWindow.xaml

- Actions and selectors — 221 Button Close
- Data and repeated items — 159 ItemsControl GradeTrustPoints (bound)
- Card and layout candidates — Border 9, 39, 45, 51, 63 · ScrollViewer 10 · Grid 190
- Text with a literal fallback — 12 How This Tool Works · 13 A plain-English guide to every numb… · 16 WHERE THE DATA COMES FROM · 17 Everything is pulled live from Delt… · 22 THE PROJECT LIST · 23 The left panel shows every project … · 36 ROW COLORS — WHAT THEY MEAN · 59 BUDGET ESTIMATION — HOW ESTIMATED H… · 60 KOR does not budget hours in Deltek… · 65 Priority 1: Peer-Based Median (prim… · 68 The app finds similar completed pro… · 71 Peer matching details · 74 The app finds similar completed pro… · 77 Priority 2: Formula Fallback (last … · 80 Only used when fewer than 3 peers a… · 85 Budgets show in purple in the grids… · 90 SIMILAR COMPLETED PROJECTS — PEER M… · 91 When you click a project in the Pro… · 94 • Closed/inactive (so the hours are… · 97 • Fee within ±50% of the selected p… · 100 • Same construction type + phase wh… · 103 • 50+ production hours (eliminates … · 106 The green box shows the median eng … · 109 "Peers Used: 8" = strong confidence… · 114 CONSTRUCTION TYPE, PROJECT CATEGORY… · 115 Three project classification fields… · 127 All three appear as filter dropdown… · 132 THE FOUR VIEW MODES · 174 DATA QUALITY — WHY SOME PROJECTS AR… · 175 The "Data" filter controls which pr… · 178 $/hr statistics only include projec… · 181 All portfolio comparisons use media… · 184 Budget accuracy is only measured ag… · 189 GLOSSARY · 199 Fee · 200 Total project fee from Deltek. · 201 Net Fee · 202 Fee minus subconsultant costs. What… · 203 $/Hr · 204 Fee ÷ production hours (eng + draft… · 205 Net $/Hr · 206 Net fee ÷ production hours. The rea… · 207 Eng / Draft · 208 Engineering hours vs drafting hours… · 209 Overhead · 210 Hours logged to overhead/admin proj… · 211 Billable % · 212 Hours on real billable projects ÷ t… · 213 Budget Accuracy · 214 Of closed projects with 50+ product… · 215 Eng Δ / Draft Δ · 216 Estimated budget minus actual hours… · 217 P25 / P75 · 218 25th and 75th percentile. P25 = 25%…
- Variable, styled or inline text — TextBlock 40, 46, 52, 118, 121, 124, 133, 136, 139, 142, 146, 149, 152, 156, 162, 166, 169

#### StaffUtilizationWindow.xaml

- Actions and selectors — 143 Button Close
- Card and layout candidates — Grid 88, 110, 363 · Border 109, 152, 181, 197, 210, 223, 236, 249, 262, 275, 288, 301, 317, 330, 346, 362, 371, 374, 377, 382, 385, 388
- Text with a literal fallback — 99 Staff Utilization · 102 Hours per staff member over · 119 Period: · 128 Search employee: · 172 Employee · 180 Trend · 196 This Week · 209 4-Wk Avg · 248 Overtime · 287 Cost / Bill Hr · 300 Billable % · 316 Projects · 329 Utilization % · 345 Status · 369 Utilization: · 372 High ≥ 90% · 375 Normal 60–89% · 378 Low &lt; 60% · 380 Billable %: · 383 Good ≥ 85% · 386 Fair 65–84% · 389 Low &lt; 65% · 391 Target: 37.5 hrs/wk · Trend: ↑ ra…
- Variable, styled or inline text — TextBlock 183, 199, 212, 225, 238, 251, 264, 277, 290, 303, 319, 332, 348

#### StaffHoursDetailWindow.xaml

- Actions and selectors — 97 Button Close · 110 TabItem By Project · 201 TabItem By Week · 281 TabItem Calendar
- Card and layout candidates — Grid 75, 84 · Border 83, 111, 149, 161, 187, 202, 221, 239, 265, 282, 290
- Text with a literal fallback — 129 Project · 135 Project # · 141 Phase · 148 Reg Hrs · 160 Ovt Hrs · 174 Total Hrs · 186 % of Total · 220 Week (Mon – Sun) · 231 Reg Hrs · 238 Ovt Hrs · 252 Total · 264 vs 37.5 Target
- Variable, styled or inline text — TextBlock 151, 163, 189, 223, 241, 267

#### CalendarHeatmapPanel.xaml

- Data and repeated items — 76 ItemsControl CalendarDayCells (bound) · 158 ItemsControl Segments (bound)
- Card and layout candidates — Border 18, 84, 148, 152, 177 · Grid 39, 108 · UniformGrid 66, 79
- Text with a literal fallback — 67 Sun · 68 Mon · 69 Tue · 70 Wed · 71 Thu · 72 Fri · 73 Sat
- Variable, styled or inline text — TextBlock 114, 119, 192, 203

#### ProjectWeekDrillDownWindow.xaml

- Actions and selectors — 52 Button Close
- Card and layout candidates — Grid 28, 36 · Border 35, 62, 111
- Text with a literal fallback — 78 Week (Mon – Sun) · 84 Reg Hrs · 90 Ovt Hrs · 99 Total

#### CollectionsWindow.xaml

- Actions and selectors — 80 CheckBox Active only · 135 Button New Case · 141 Button Refresh
- Data and repeated items — 117 ListBox ClientSearchResults (bound)
- Card and layout candidates — Border 51, 112, 149, 172 · Grid 58, 84
- Text with a literal fallback — 75 Loading... · 90 Search client...
- Variable, styled or inline text — TextBlock 65, 66, 67, 124, 125, 173

#### CollectionsCaseWindow.xaml

- Actions and selectors — 148 TextBox LegalAmount (bound) · 206 Button Cancel · 213 Button Save · 229 Button Mark Lien · 236 Button Mark Foreclosure · 243 Button Write Off · 250 Button Resolve · 269 Button Select All · 275 Button Select None
- Data and repeated items — 314 DataGrid Invoices (bound)
- Card and layout candidates — Border 83, 112, 139, 192, 300 · Grid 119, 163, 199, 261, 305
- Text with a literal fallback — 91 What does this do? · 135 Client · 138 Status · 146 Legal $ (optional) · 153 Lien expires · 162 Notes · 171 Describe the legal action, key cont… · 287 Loading... · 306 No open AR for this client. Either …
- Variable, styled or inline text — TextBlock 94, 136, 143, 280, 294, 336, 337

#### FinancialMetricDictionaryWindow.xaml

- Actions and selectors — 134 Expander Technical Query
- Card and layout candidates — Grid 12, 13, 20, 43 · Border 19, 64, 82, 93, 149
- Variable, styled or inline text — TextBlock 89, 107, 121, 128, 150

#### ProjectFinancialDetailWindow.xaml

- Actions and selectors — 136 Button KPI Dictionary
- Data and repeated items — 64 ItemsControl MonthGroups (bound) · 82 ItemsControl Days (bound) · 539 ItemsControl EmployeeBreakdown (bound) · 599 ItemsControl EmployeeBreakdown (bound) · 653 ItemsControl EmployeeBreakdown (bound) · 726 ItemsControl EmployeeBreakdown (bound) · 785 ItemsControl RiskDrivers (bound) · 810 DataGrid Disciplines (bound)
- Card and layout candidates — Border 39 (EmployeeEntry_DrillDown), 90, 119, 143, 207, 225, 248, 261, 274, 316, 358, 381, 390, 399, 408, 418, 464, 547, 678, 751, 774, 778, 789, 807, 828, 858, 862, 871 · Grid 42, 71, 113, 120, 457 (FeeBreakdown_ToggleClick), 488, 510 (HourlyExtra_DrillDown), 548, 570 (HourlyExtra_DrillDown), 631 (HourlyExtra_DrillDown), 679, 704 (HourlyExtra_DrillDown), 752 · ScrollViewer 202
- Text with a literal fallback — 49 ▶ · 97 : · 130 : · 209 Summary · 215 PM · 219 Phase · 224 Fixed Fee · 232 Hourly Extras · 241 Total Value · 247 Fee Billed · 255 Sub/AP Cost · 260 % Billed · 273 Multiplier · 315 Margin · 357 Profit · 380 Hours Spent · 389 Hours Budgeted · 398 Hours Remaining · 407 % Hours Spent · 417 Backlog · 425 Backlog % · 430 Total Inspections · 435 Inspections Last Month · 440 Inspections Included · 445 Inspections Left · 463 Fee Breakdown · 495 Fee · 497 Hours · 499 $/Hr · 504 INITIAL CONTRACT · 520 ▶ · 555 Subtotal · 580 ▶ · 616 Subtotal · 641 ▶ · 646 — · 670 Subtotal · 671 — · 686 Fixed Fee Total · 713 ▶ · 743 Subtotal · 759 TOTAL PROJECT VALUE · 777 Risk Drivers · 790 ! · 798 No active delivery risks detected. · 809 Discipline Breakdown · 861 Health Indicators · 870 Burn Risk · 877 🔥 Over Budget · 878 Overbilled
- Variable, styled or inline text — TextBlock 52, 54, 57, 76, 78, 95, 98, 127, 129, 131, 189, 192, 216, 220, 226, 229, 249, 252, 256, 262, 265, 275, 297, 317, 339, 359, 362, 382, 385, 391, 394, 400, 403, 409, 412, 419, 422, 427, 432, 437, 524, 526, 529, 533, 584, 586, 589, 593, 644, 648, 716, 718, 721, 781, 792, 865, 874

## 3. The how-to words

**6 of 6 scripts** in `C:\Users\ilalonde\Documents\KOR Demo Videos`. Checked 117 of 117 content entries (53 say, 6 overview, 6 closing, 52 note lines), plus 11 of 11 note headings. **128 of 128** including headings · 50 TRUE · 64 PARTLY · 14 WRONG. Lines identify the original files including their comments. Excerpts omit pause cues and may be shortened. Verdict applies to the entire entry. TRUE means supported as a description of the feature, PARTLY includes unproved real-world assertions and omitted restrictions, WRONG indicates a contradicted rule or result. The highest priority retakes are the Deltek-first budget claim, two-year grading claim, and backlog-driven forecast.

**58 of 58 control references**, 11 of 11 window selectors, 8 of 8 reused clips by step and 1 of 1 typed strings. I found a corresponding declaration, template or caption for 57 control targets. The remaining target is a conditional employee row. An explicit automation name is the strongest name match in the markup. An ID candidate is an x:Name, a named item uses the container binding, and caption, header and text matches can depend on the control peer. “Substring only” fails an exact-title comparison. A leading equals in the two return selectors is interpreted as runner syntax. The runner and realized UI were not tested. “Step exists” confirms the referenced step and intended subject, not an available recording.

### financials-analytics.json

25 of 25 wording entries. 18 of 18 navigation, input or clip entries.

| Line and field | Script excerpt | Verdict | Evidence and recording correction |
|---|---|---|---|
| 17 overview | Analytics and Insights looks back at every past job. Here is how to see which kinds of… | PARTLY | ProjectAnalyticsService.cs:177–181 HistoricalAnalyticsViewModel.FilterBar.cs:27–33 HistoricalAnalyticsViewModel.cs:700–741 Includes active work, excludes overhead and filters jobs. There is no client summary here. |
| 18 closing | That's it. Pick a view, narrow the jobs, and read the cards. Help explains every number. | PARTLY | HistoricalAnalyticsWindow.xaml:151,276 HistoricalAnalyticsHelpWindow.xaml:75,182 PeerBudgetEstimator.cs:49–59 Filters and cards disappear on grades. Help has exceptions and stale rules. |
| 22 note title | The views | TRUE | HistoricalAnalyticsViewModel.FilterBar.cs:27–33 Seven views. |
| 24 note | Projects: every job, one row each. | PARTLY | ProjectAnalyticsService.cs:177–181 HistoricalAnalyticsViewModel.cs:19–31,700–741 One per eligible visible job. |
| 25 note | PM Summary: totals by project manager. DM Summary: totals by drafting manager. | TRUE | PmPerformanceService.cs:10–15 DmPerformanceService.cs:10–15 Manager groups. |
| 26 note | Performance Summary: staff grades and actions. It has its own video. | TRUE | HistoricalAnalyticsViewModel.FilterBar.cs:30 HistoricalAnalyticsViewModel.cs:441–487 Grade, reasons and possible actions. Companion script exists. |
| 27 note | Fee Bands: totals by job size. Construction Type: totals by structural system. YoY Tren… | TRUE | HistoricalAnalyticsViewModel.cs:873–963 YearTrendService.cs:11–40 Year means opening cohort. |
| 31 note title | What the words mean | TRUE | HistoricalAnalyticsWindow.xaml:302–322 Card terms. |
| 33 note | Which projects?, Who? and What kind? narrow the jobs every view and card uses. | WRONG | HistoricalAnalyticsWindow.xaml:151,276,333 HistoricalAnalyticsViewModel.cs:620–624,1088 Grades and firm billability do not follow those filters. |
| 34 note | Fee earned per hour: low, typical and high across the jobs shown; typical is the median… | PARTLY | AnalyticsModels.cs:172 HistoricalAnalyticsViewModel.cs:780–795,812–819 P25, median and P75 of qualifying fee per production hour. Contract fee, no proof of earning. |
| 35 note | Budget estimate accuracy: how often the budget estimate came within plus or minus fifty… | WRONG | HistoricalAnalyticsViewModel.cs:841–856 Actual divided by estimate within 0.5–1.5. Error is the median of absolute relative errors. Only comparable non-active jobs. |
| 36 note | Click a row for its details on the right. | PARTLY | HistoricalAnalyticsWindow.xaml.cs:112–150 HistoricalAnalyticsWindow.xaml:730–732 Depends on view and selection. Projects also has a separate detail action. |
| 37 note | Help (top right) is a plain-English guide to every number. | PARTLY | HistoricalAnalyticsHelpWindow.xaml:75,182,214 HistoricalAnalyticsViewModel.cs:841–856 Guide exists. Drop “every” and correct accuracy. |
| 63 say 1 | Analytics and Insights opens in its own window: every past job, with totals by project… | PARTLY | FinancialsWindow.xaml.cs:158–225 HistoricalAnalyticsViewModel.FilterBar.cs:27–33 ProjectAnalyticsService.cs:177–181 Separate window and groups exist. Scope is eligible current and past work. |
| 72 say 2 | These cards pick how to look at the projects. | TRUE | HistoricalAnalyticsWindow.xaml:109–117 HistoricalAnalyticsViewModel.FilterBar.cs:27–33 View picker. |
| 78 say 3 | Projects: every job, one row each. | PARTLY | HistoricalAnalyticsViewModel.cs:19–31,700–741 One row per filtered job. |
| 85 say 4 | Narrow the jobs by which projects, who ran them, and what kind. | TRUE | HistoricalAnalyticsWindow.xaml:171,209,221 HistoricalAnalyticsViewModel.cs:700–741 Project filters. |
| 98 say 7 | Or search by job number or name. | TRUE | HistoricalAnalyticsWindow.xaml:182–184 HistoricalAnalyticsViewModel.cs:700–741 Job search. |
| 103 say 8 | The cards sum up the jobs shown: the fee earned per hour, and how close the budget esti… | PARTLY | HistoricalAnalyticsViewModel.cs:780–795,841–856 Different qualifying subsets. Fee per hour and estimate accuracy. |
| 109 say 9 | PM Summary: totals by project manager. | TRUE | PmPerformanceService.cs:10–15 PM grouping. |
| 115 say 10 | DM Summary: totals by drafting manager. | TRUE | DmPerformanceService.cs:10–15 DM grouping. |
| 121 say 11 | Fee Bands: totals by job size. | TRUE | HistoricalAnalyticsViewModel.cs:873–924 Fee ranges. |
| 127 say 12 | Construction Type: totals by structural system. | TRUE | HistoricalAnalyticsViewModel.cs:935–963 Structural groups. |
| 133 say 13 | YoY Trend: year by year. | TRUE | YearTrendService.cs:11–40 Opening year, lifetime results. |
| 139 say 14 | What do all these numbers mean? Help is a plain-English guide. | TRUE | HistoricalAnalyticsWindow.xaml:97–101 HistoricalAnalyticsHelpWindow.xaml:4,75 Opens explanatory text. |

| Line · step | Requested target or reference | Match | Evidence |
|---|---|---|---|
| 44 | `windowTitle KOR Operations - Financials` | Exact title | FinancialsWindow.xaml:7 |
| 64 · 1 | `"click": {"name": "Analytics & Insights"}` | Explicit name | FinancialsWindow.xaml:445–450 |
| 65 · 1 | `window Analytics & Insights` | Substring only | HistoricalAnalyticsWindow.xaml:8 |
| 66 · 1 | `"waitFor": {"id": "HistGrid"}` | ID candidate | HistoricalAnalyticsWindow.xaml:409–412 Projects must be visible. |
| 73 · 2 | `"point": {"name": "Projects", "type": "ListItem"}` | Named item | HistoricalAnalyticsWindow.xaml:109–117 HistoricalAnalyticsViewModel.FilterBar.cs:27 |
| 74 · 2 | `"through": {"name": "YoY Trend", "type": "ListItem"}` | Named item | HistoricalAnalyticsWindow.xaml:109–117 HistoricalAnalyticsViewModel.FilterBar.cs:33 |
| 79 · 3 | `"click": {"name": "Projects", "type": "ListItem"}` | Named item | HistoricalAnalyticsWindow.xaml:109–117 HistoricalAnalyticsViewModel.FilterBar.cs:27 |
| 86 · 4 | `"point": {"name": "Which projects?", "type": "Text"}` | Text | HistoricalAnalyticsWindow.xaml:171 |
| 90 · 5 | `"point": {"name": "Who?", "type": "Text"}` | Text | HistoricalAnalyticsWindow.xaml:209 |
| 94 · 6 | `"point": {"name": "What kind?", "type": "Text"}` | Text | HistoricalAnalyticsWindow.xaml:221 |
| 99 · 7 | `"point": {"id": "SearchBox"}` | ID candidate | HistoricalAnalyticsWindow.xaml:182–184 |
| 104 · 8 | `"point": {"name": "FEE EARNED PER HOUR (low / typical / high)", "type": "Text"}` | Text | HistoricalAnalyticsWindow.xaml:304 |
| 110 · 9 | `"click": {"name": "PM Summary", "type": "ListItem"}` | Named item | HistoricalAnalyticsWindow.xaml:109–117 HistoricalAnalyticsViewModel.FilterBar.cs:28 |
| 116 · 10 | `"click": {"name": "DM Summary", "type": "ListItem"}` | Named item | HistoricalAnalyticsWindow.xaml:109–117 HistoricalAnalyticsViewModel.FilterBar.cs:29 |
| 122 · 11 | `"click": {"name": "Fee Bands", "type": "ListItem"}` | Named item | HistoricalAnalyticsWindow.xaml:109–117 HistoricalAnalyticsViewModel.FilterBar.cs:31 |
| 128 · 12 | `"click": {"name": "Construction Type", "type": "ListItem"}` | Named item | HistoricalAnalyticsWindow.xaml:109–117 HistoricalAnalyticsViewModel.FilterBar.cs:32 |
| 134 · 13 | `"click": {"name": "YoY Trend", "type": "ListItem"}` | Named item | HistoricalAnalyticsWindow.xaml:109–117 HistoricalAnalyticsViewModel.FilterBar.cs:33 |
| 140 · 14 | `"point": {"name": "Help", "type": "Text"}` | Text | HistoricalAnalyticsWindow.xaml:96–101 Inside the button. |

### financials-budgets.json

15 of 15 wording entries. 9 of 9 navigation, input or clip entries.

| Line and field | Script excerpt | Verdict | Evidence and recording correction |
|---|---|---|---|
| 17 overview | Every project has an hours budget. Here is how to see where each job stands, and how it… | PARTLY | FinancialsService.cs:398–419,1607–1610 Nonpositive fees can have zero calculated hours. Only eligible jobs appear. |
| 18 closing | That's it. Overview shows where each job stands. Budget assumptions shows how its hours… | PARTLY | FinancialsWindow.xaml:275–330,1132–1133 FinancialsService.cs:398–419 Panel shows settings. Read the row for the applied source. |
| 22 note title | How an hours budget is set | TRUE | FinancialsService.cs:398–419 Methods exist. |
| 24 note | A budget entered in Deltek is used as it is. Otherwise it is set one of two ways: from… | WRONG | FinancialsService.cs:398–419 No entered-budget precedence in this branch. |
| 25 note | Fee divided by target rate is the default. The card under How are hours budgets set? sh… | PARTLY | SharedOptions.cs:39 FinancialsViewModel.cs:47,390–396 FinancialsWindow.xaml.cs:73–84 Default true. Edited mode need not be applied. |
| 26 note | With similar past jobs, the rates are used only for a job with fewer than three similar… | TRUE | FinancialsService.cs:407–419 AnalyticsThresholds.cs:66 Peer cutoff is three in peer mode. |
| 27 note | The target fee per hour is the firm's median fee per hour. The engineering and drafting… | PARTLY | SharedOptions.cs:16 FinancialsService.cs:361–363,1607–1610 Historically calibrated, editable target. Inverse rates split the formula hours. |
| 28 note | Budget Src on each project says where its budget comes from: Deltek (entered in Vantage… | WRONG | FinancialsService.cs:398–419 FinancialsWindow.xaml:1132–1133 Actual labels are Target Rate, Peers (n) and Formula. |
| 29 note | Only Formula budgets change with the target rate. | WRONG | FinancialsService.cs:398–419,1607–1610 Target Rate rows change too. |
| 58 say 1 | Overview lists every project: its fee, hours spent, hours budgeted, and billing. | PARTLY | FinancialsService.cs:554–560 FinancialsWindow.xaml:509–519,1132 Only the selected eligible scope. |
| 64 say 2 | Budget Src says where each budget comes from: entered in Deltek, from similar past jobs… | WRONG | FinancialsService.cs:398–419 No Deltek source here. |
| 70 say 3 | How are hours budgets set? Budget assumptions shows the method, and the rates behind it. | TRUE | FinancialsWindow.xaml:275–330 Method and rates shown. |
| 76 say 4 | Without a Deltek budget, one of two ways: from how long similar past jobs took, or the… | WRONG | FinancialsService.cs:398–419 Remove the Deltek condition. Explain the peer fallback. |
| 82 say 5 | Fee divided by target rate is the default. The target is the firm's median fee per hour. | PARTLY | SharedOptions.cs:16,39 FinancialsService.cs:1607–1610 Default target is a setting, not a live median. |
| 87 say 6 | The engineering and drafting rates split the hours between the two. Change a rate, then… | PARTLY | FinancialsWindow.xaml.cs:73–84 FinancialsService.cs:398–419,1610 Applies to formula and target rows only. |

| Line · step | Requested target or reference | Match | Evidence |
|---|---|---|---|
| 36 | `windowTitle KOR Operations - Financials` | Exact title | FinancialsWindow.xaml:7 |
| 59 · 1 | `"click": {"name": "Overview"}` | Explicit name | FinancialsWindow.xaml:386–389 |
| 65 · 2 | `"point": {"name": "Budget Src", "type": "HeaderItem"}` | Header | FinancialsWindow.xaml:889,1132 May require horizontal scroll. |
| 71 · 3 | `"click": {"name": "Budget assumptions"}` | Explicit name | FinancialsWindow.xaml:245–250 Assumes initially closed. |
| 77 · 4 | `"point": {"name": "From similar past jobs", "type": "RadioButton"}` | Caption | FinancialsWindow.xaml:281 |
| 78 · 4 | `"through": {"name": "Fee ÷ target rate", "type": "RadioButton"}` | Caption | FinancialsWindow.xaml:286 |
| 83 · 5 | `"point": {"name": "Target fee per hour"}` | Explicit name | FinancialsWindow.xaml:322–324 Text box, separate label includes $. |
| 88 · 6 | `"point": {"name": "Recalculate"}` | Caption | FinancialsWindow.xaml:328–330 |
| 92 · 7 | `"click": {"name": "Budget assumptions"}` | Explicit name | FinancialsWindow.xaml:245–250 Toggles again. |

### financials-firm.json

23 of 23 wording entries. 17 of 17 navigation, input or clip entries.

| Line and field | Script excerpt | Verdict | Evidence and recording correction |
|---|---|---|---|
| 16 overview | Financials shows the firm's money, live from Deltek. Here is where to find what we bill… | PARTLY | FinancialsService.cs:83–98,244 ExecutiveSummaryService.cs:60–83 FinancialsViewModel.cs:246–254 Cached snapshots, posted periods and projections. |
| 17 closing | That's the firm at a glance. Pick a view, read the totals, and if a number is unclear,… | PARTLY | FinancialMetricDictionaryWindow.xaml:27–48 FinancialMetricDictionaryWindow.xaml.cs:55–70 Definitions.Core.cs:93 Definitions exist with coverage and accuracy limits. |
| 21 note title | What the words mean | TRUE | FinancialsWindow.xaml:162–227 Terminology used on screen. |
| 23 note | Hot list: only the jobs on the Deltek hot list. This is where the window starts. | TRUE | FinancialsViewModel.cs:43 FinancialsService.cs:554–560 Default among eligible active projects. |
| 24 note | All active: every active job, on the hot list or not. | PARTLY | FinancialsService.cs:554–560 Removes the hot-list test, keeps other restrictions. |
| 25 note | Last refreshed: when the numbers were last read from Deltek. Refresh reads them again. | PARTLY | FinancialsService.cs:244 FinancialsViewModel.cs:635 FinancialsWindow.xaml.cs:66–70 Request start for the snapshot. Does not date every tab. |
| 26 note | Executive Summary: revenue, billings, AR and delivery. | TRUE | ExecutiveSummaryService.cs:329,676–699,784–849,856–874 Measures present, scopes differ. |
| 27 note | P&L Report: revenue, expenses and net income. | TRUE | GlProfitLossView.xaml:121–146 GlProfitLossService.cs:327–378 GL report covers those. |
| 28 note | Partner Financials: billings by partner, year over year. | TRUE | PartnerFinancialsViewModel.cs:427–495 BilledFinancialsService.cs:191–218 Grouped by current principal. |
| 29 note | Clients: fee, billings, AR aging and project history per client. In Collections is AR h… | TRUE | FinancialsWindow.xaml:1967–1971,2161 FinancialsService.cs:1231–1246 Client and project balances with case split when available. |
| 30 note | Revenue Forecast: 24 months billed, and 12 months ahead from the current pace and the a… | WRONG | FinancialsService.cs:1366,1450–1459 FinancialsViewModel.cs:250–264,316–342 Earned proxy history. Backlog is separate from the uncapped forecast. |
| 31 note | KPI Dictionary: what each number means and how it is worked out. Search by name, key, d… | PARTLY | FinancialMetricDictionaryWindow.xaml.cs:55–70 Definitions.Executive.cs:116 Searches display name, key, description and formula. No dedicated query field or universal coverage. |
| 57 say 1 | First, which projects. Hot list shows only the jobs on the Deltek hot list. All active… | PARTLY | FinancialsService.cs:554–560 FinancialsViewModel.cs:648 Eligible active work only. Does not change every page. |
| 63 say 2 | The numbers come from Deltek. This says when they were last read. | PARTLY | FinancialsService.cs:244 FinancialsViewModel.cs:635 Refresh start, not a common read time. |
| 69 say 3 | These cards pick what the window shows. | TRUE | FinancialsWindow.xaml:387–423 Six selectors. |
| 75 say 4 | Overview: every project's fee, hours and billing, with the totals under Money, Hours an… | PARTLY | FinancialsWindow.xaml:509–515 FinancialsService.cs:554–560 Each included project. |
| 81 say 5 | Executive Summary: revenue, billings, AR and delivery. | TRUE | ExecutiveSummaryService.cs:329,676–699,784–874 Mixed-scope measures. |
| 87 say 6 | P and L Report: revenue, expenses and net income. | TRUE | GlProfitLossView.xaml:121–146 GlProfitLossService.cs:327–378 Report content. |
| 93 say 7 | Partner Financials: billings by partner, year over year. | TRUE | PartnerFinancialsViewModel.cs:427–495 BilledFinancialsService.cs:191–218 Principal and comparison. |
| 99 say 8 | Clients: fee, billings, AR aging and project history, per client. | TRUE | FinancialsService.cs:1181–1205,1231–1246 FinancialsWindow.xaml:1967–1971,2161 Breakdown exists. See attribution issue. |
| 105 say 9 | Revenue Forecast: two years billed, and a year ahead, from the current pace and the act… | WRONG | FinancialsService.cs:1366,1450–1459 FinancialsViewModel.cs:316–342 Earned proxy. No backlog cap in headline. |
| 112 say 10 | Not sure what a number means? Tools, then KPI Dictionary. | TRUE | FinancialsWindow.xaml:162–167 Tools menu. |
| 122 say 12 | Search by name, key, definition or query, and it says what the number is and how it is… | PARTLY | FinancialMetricDictionaryWindow.xaml.cs:55–70 Definitions.Executive.cs:116 Say formula. Coverage and some definitions incomplete. |

| Line · step | Requested target or reference | Match | Evidence |
|---|---|---|---|
| 38 | `windowTitle KOR Operations - Financials` | Exact title | FinancialsWindow.xaml:7 |
| 58 · 1 | `"point": {"name": "Hot list"}` | Explicit name | FinancialsWindow.xaml:213–219 |
| 59 · 1 | `"through": {"name": "All active"}` | Explicit name | FinancialsWindow.xaml:225–234 |
| 64 · 2 | `"point": {"name": "Last refreshed:", "type": "Text"}` | Text | FinancialsWindow.xaml:200 |
| 70 · 3 | `"point": {"name": "Overview"}` | Explicit name | FinancialsWindow.xaml:386–389 |
| 71 · 3 | `"through": {"name": "Revenue Forecast"}` | Explicit name | FinancialsWindow.xaml:422–427 |
| 76 · 4 | `"click": {"name": "Overview"}` | Explicit name | FinancialsWindow.xaml:386–389 |
| 82 · 5 | `"click": {"name": "Executive Summary"}` | Explicit name | FinancialsWindow.xaml:393–397 |
| 88 · 6 | `"click": {"name": "P&L Report"}` | Explicit name | FinancialsWindow.xaml:400–404 |
| 94 · 7 | `"click": {"name": "Partner Financials"}` | Explicit name | FinancialsWindow.xaml:407–411 |
| 100 · 8 | `"click": {"name": "Clients"}` | Explicit name | FinancialsWindow.xaml:414–419 |
| 106 · 9 | `"click": {"name": "Revenue Forecast"}` | Explicit name | FinancialsWindow.xaml:422–427 |
| 113 · 10 | `"click": {"name": "Tools", "type": "MenuItem"}` | Caption | FinancialsWindow.xaml:162 |
| 117 · 11 | `"click": {"name": "KPI Dictionary", "type": "MenuItem"}` | Caption | FinancialsWindow.xaml:167 Tools must be open. |
| 118 · 11 | `window KOR Operations - KPI Dictionary` | Exact title | FinancialMetricDictionaryWindow.xaml:4 |
| 123 · 12 | `"click": {"id": "SearchBox"}` | ID candidate | FinancialMetricDictionaryWindow.xaml:48 |
| 124 · 12 | `"type": "billed"` | Keystrokes | FinancialMetricDictionaryWindow.xaml:48 FinancialMetricDictionaryWindow.xaml.cs:63–70 Text input to preceding field. |

### financials-grades.json

26 of 26 wording entries. 11 of 11 navigation, input or clip entries.

| Line and field | Script excerpt | Verdict | Evidence and recording correction |
|---|---|---|---|
| 18 overview | Performance Summary grades each engineer and drafter against the typical person in the… | PARTLY | EmployeePerformanceService.cs:186–214 PerformanceScoring.cs:103–124 Only eligible people. Typical is per measure and role. |
| 19 closing | That's it. Seventy-five is typical for the role. Click a name for the reasons and the a… | PARTLY | PerformanceScoring.cs:82–91 HistoricalAnalyticsViewModel.cs:441–487 Baseline 75. Actions depend on evidence. |
| 23 note title | How a grade is made | TRUE | PerformanceScoring.cs:82–124 Method. |
| 25 note | Each engineer and drafter is compared with the typical person in the same role, enginee… | PARTLY | EmployeePerformanceService.cs:186–214 PerformanceScoring.cs:103–124 Qualified people by dominant role. |
| 26 note | Two things count, over the last 24 months: how much of the person's available time is b… | WRONG | EmployeePerformanceService.cs:108–131 ContributionModel.cs:37–43 PerformanceScoring.cs:82–91,103–124 Recent time, longer job history for adjusted value. Weights apply to deviations, not shares of points. |
| 27 note | 75 is typical for the role, a B. Above 75 is better than typical; below has room to imp… | PARTLY | EmployeeSummaryRow.cs:155–169 PerformanceScoring.cs:123 75 is B. The whole interval decides above or below. |
| 28 note | A person needs at least 500 production hours in that time to get a grade. | TRUE | EmployeePerformanceService.cs:35–40,186–190 Minimum 500 recent engineering plus drafting hours. |
| 29 note | Grades use every job, so the project filters do not apply on this view. | PARTLY | HistoricalAnalyticsViewModel.cs:1088 ContributionModel.cs:37–43 No project filters, still eligibility and team exclusions. |
| 30 note | Every grade shows a likely range. | PARTLY | GradeReasoning.cs:58 GradeReviewSheet.cs:25–26 EmployeePerformanceService.cs:211–214 Range printed in reasons and PDF. Missing estimates can collapse it to a point. |
| 31 note | Trend, in each person's details, compares billable time in the last four quarters with… | PARTLY | EmployeeTrend.cs:67–91 PerformanceScoring.cs:91 Role-relative comparison only when supported. No score weight. |
| 35 note title | Why you can trust this grade | TRUE | GradeTrust.cs:22 Heading, not a validation result. |
| 37 note | It is steady, not luck: measured on alternate quarters, or on two separate halves of a… | PARTLY | GradeTrust.cs:23–30 HistoricalEmployeeSummaryLiveTests.cs:218–221,564–567 Historical statements only. Tests of components cannot guarantee individual rank. |
| 38 note | It predicts: grades from 2020-24 picked out who did better on new jobs in 2025-26. | PARTLY | GradeTrust.cs:28 HistoricalEmployeeSummaryLiveTests.cs:410–413 Reported historical association. Reproduction and independence unverified. |
| 39 note | One rule for everyone, partners included. Location makes no difference. | PARTLY | EmployeePerformanceService.cs:186–214 GradeTrust.cs:29 Common scoring rule. A town-name comparison cannot establish location independence. |
| 40 note | It says how sure it is, and data that failed these tests is not used. The full tests ar… | WRONG | GradeTrust.cs:25–39 HistoricalAnalyticsHelpWindow.xaml:155–159 GradeReviewSheet.cs:33–65 Summaries, no full tests, no runtime validation gate. |
| 44 note title | The review sheet | TRUE | GradeReviewSheet.cs:20–31 Sheet. |
| 46 note | Review sheet (PDF) makes one page for the person selected: the grade in plain words, ho… | PARTLY | HistoricalAnalyticsWindow.xaml.cs:155–169 GradeReviewSheet.cs:20–66,70–75 Selected employee PDF. No page limit guaranteed. Evidence truncated and actions conditional. |
| 47 note | It is saved in Documents, in KOR Review Sheets. | TRUE | HistoricalAnalyticsWindow.xaml.cs:158–169 Documents special folder on success. |
| 71 say 1 | Performance Summary grades each engineer and drafter, from every job. | PARTLY | EmployeePerformanceService.cs:186–214 ContributionModel.cs:37–43 No project filters, but not universal. |
| 80 say 2 | Seventy-five is typical for the person's role, a B. Above that is better than typical;… | PARTLY | EmployeeSummaryRow.cs:155–169 PerformanceScoring.cs:123 B at 75. Distinguish point estimate from band. |
| 85 say 3 | Two things count, over two years: how much of their time is billable, and how much thei… | WRONG | HistoricalAnalyticsViewModel.cs:433 ContributionModel.cs:37–43 EmployeePerformanceService.cs:108–131 Value uses longer history and an adjusted index. |
| 91 say 4 | Why you can trust this grade: it is steady, not luck. It predicts. It is one rule for e… | PARTLY | GradeTrust.cs:22–30 PerformanceScoring.cs:103–124 One comparator per role. Predictive and stability claims are reported, not verified. |
| 96 say 5 | And every grade shows a likely range. | PARTLY | GradeReasoning.cs:58 EmployeePerformanceService.cs:211–214 Displayed range can be degenerate. |
| 102 say 6 | Click a name to see why, and what to do to improve. | TRUE | HistoricalAnalyticsWindow.xaml.cs:126–130 HistoricalAnalyticsViewModel.cs:441–487 Select for reasons and any actions. |
| 108 say 7 | Review sheet makes one page of it, for a review. | PARTLY | GradeReviewSheet.cs:20–75 HistoricalAnalyticsWindow.xaml.cs:155–169 PDF produced on success. Page count unknown. |
| 113 say 8 | The full method, and the tests behind it, are under Help. | PARTLY | HistoricalAnalyticsHelpWindow.xaml:143–159 GradeTrust.cs:25–30 Help summarizes the method and evidence. |

| Line · step | Requested target or reference | Match | Evidence |
|---|---|---|---|
| 54 | `windowTitle Analytics & Insights` | Substring only | HistoricalAnalyticsWindow.xaml:8 |
| 72 · 1 | `"click": {"name": "Performance Summary", "type": "ListItem"}` | Named item | HistoricalAnalyticsWindow.xaml:109–117 HistoricalAnalyticsViewModel.FilterBar.cs:30 HistoricalAnalyticsViewModel.cs:83 |
| 73 · 1 | `"waitFor": {"id": "EmployeeGrid"}` | ID candidate | HistoricalAnalyticsWindow.xaml:730–732 |
| 81 · 2 | `"point": {"name": "How to read the grades", "type": "Text"}` | Text | HistoricalAnalyticsWindow.xaml:386 |
| 86 · 3 | `"point": {"name": "How to read the grades", "type": "Text"}` | Text | HistoricalAnalyticsWindow.xaml:386 |
| 92 · 4 | `"point": {"name": "Why you can trust this grade", "type": "Text"}` | Bound text | HistoricalAnalyticsWindow.xaml:373 HistoricalAnalyticsViewModel.cs:347 GradeTrust.cs:22 |
| 97 · 5 | `"point": {"name": "Why you can trust this grade", "type": "Text"}` | Bound text | HistoricalAnalyticsWindow.xaml:373 HistoricalAnalyticsViewModel.cs:347 GradeTrust.cs:22 |
| 103 · 6 | `"click": {"inside": "EmployeeGrid", "type": "DataItem", "nth": 1}` | Conditional row | HistoricalAnalyticsWindow.xaml:730–732 HistoricalAnalyticsWindow.xaml.cs:126–130 Requires a realized row. Index convention and grading of that person unknown. |
| 109 · 7 | `"point": {"name": "Review sheet (PDF)"}` | Explicit name | HistoricalAnalyticsWindow.xaml:1090–1092 HistoricalAnalyticsViewModel.cs:358 Requires selection. |
| 114 · 8 | `"click": {"name": "Help", "type": "Text"}` | Text | HistoricalAnalyticsWindow.xaml:96–101 Child text exists. Click depends on the parent and runner. |
| 115 · 8 | `window How It Works` | Substring only | HistoricalAnalyticsHelpWindow.xaml:4 |

### financials-overview.json

19 of 19 wording entries. 8 of 8 navigation, input or clip entries.

| Line and field | Script excerpt | Verdict | Evidence and recording correction |
|---|---|---|---|
| 11 overview | Financials shows the firm's money and work, live from Deltek. Here is where to look, an… | PARTLY | FinancialsService.cs:83–98 FinancialsViewModel.cs:250–264 CollectionsClient.cs:30–50 Snapshots, calculations and separate case service. |
| 12 closing | Now watch the video for the part you need. | TRUE | FinancialsWindow.xaml:387–456 Five topic scripts supplied. Filming unverified. |
| 16 note title | Where to look | TRUE | FinancialsWindow.xaml:387–456 Navigation. |
| 18 note | How the firm is doing: Executive Summary, P&L Report, Partner Financials, Clients and R… | PARTLY | FinancialsWindow.xaml:394–423 ExecutiveSummaryService.cs:676–699 FinancialsViewModel.cs:261–264 Views exist. Some results use selected projects. |
| 19 note | Whether a job is on budget, and where its budget comes from: Overview, and Budget assum… | TRUE | FinancialsWindow.xaml:245–250,275–330,1132 FinancialsService.cs:398–419 Overview and settings. See source correction. |
| 20 note | Which kinds of job earn best: Analytics & Insights. | PARTLY | HistoricalAnalyticsViewModel.FilterBar.cs:27–33 AnalyticsModels.cs:172 Contract fee per hour, not realized earnings or profit. |
| 21 note | How each person is graded: Performance Summary, inside Analytics & Insights. | PARTLY | HistoricalAnalyticsViewModel.FilterBar.cs:30 EmployeePerformanceService.cs:186–214 Only eligible staff. |
| 22 note | Who is fully loaded: Staff Utilization. AR under legal recovery: Collections. | PARTLY | StaffUtilizationWindow.xaml.cs:218–251 CollectionsWindow.xaml:168–184 Workload proxy and case register, not forward capacity and open AR. |
| 23 note | What a number means: Tools, KPI Dictionary. | TRUE | FinancialsWindow.xaml:162–167 Menu location. |
| 27 note title | The numbers | TRUE | FinancialsWindow.xaml:200–204,509–519 Totals and time. |
| 29 note | Every number is read from Deltek. Last refreshed says when. The numbers in the videos a… | WRONG | FinancialsService.cs:244 FinancialsViewModel.cs:250–264 CollectionsClient.cs:30–50 EmployeeScoreSnapshotStore.cs:30–57 Multiple sources and derived values. Filming date cannot be established. |
| 37 say 1 | Start with which projects: the hot list, or every active job. | PARTLY | FinancialsService.cs:554–560 Eligible active jobs. |
| 43 say 2 | These views show the firm: revenue, billings, AR, partners, clients, and the forecast. | PARTLY | FinancialsWindow.xaml:387–423 ExecutiveSummaryService.cs:676–699 Mixed scopes. |
| 49 say 3 | Overview shows every job's fee, hours and billing. Budget assumptions shows how its hou… | PARTLY | FinancialsService.cs:398–419,554–560 Eligible scope and calculated budgets. |
| 55 say 4 | Analytics and Insights looks back at every past job, and grades each engineer and draft… | PARTLY | ProjectAnalyticsService.cs:177–181 EmployeePerformanceService.cs:186–214 Some active jobs, exclusions and minimum hours. |
| 60 say 5 | Each grade says why you can trust it. | PARTLY | GradeTrust.cs:22–39 HistoricalAnalyticsViewModel.cs:347,441–487 Shared historical claims and individual reasons are distinct. |
| 66 say 6 | Staff Utilization shows who is fully loaded, and who has room. | PARTLY | StaffUtilizationWindow.xaml.cs:187–193,218–251 Recent recorded load, no future assignments or availability. |
| 71 say 7 | Collections shows the AR under lien, foreclosure or write-off. | PARTLY | CollectionsWindow.xaml:168–184 CollectionsViewModel.cs:24,204–215 Also open and resolved cases. Legal amount, not current AR. |
| 77 say 8 | And if a number is unclear, the KPI Dictionary says what it is and how it is worked out. | PARTLY | FinancialMetricDictionaryWindow.xaml.cs:55–70 Definitions.Executive.cs:116 Definition and formula when present, with known drift. |

| Line · step | Requested target or reference | Match | Evidence |
|---|---|---|---|
| 38 · 1 | `"from": {"script": "financials-firm.json", "step": 1}` | Step exists | Firm 1 FinancialsWindow.xaml:215,227 Scope range. |
| 44 · 2 | `"from": {"script": "financials-firm.json", "step": 3}` | Step exists | Firm 3 FinancialsWindow.xaml:387–423 View range. |
| 50 · 3 | `"from": {"script": "financials-budgets.json", "step": 3}` | Step exists | Budgets 3 FinancialsWindow.xaml:245–250 Budget toggle. |
| 56 · 4 | `"from": {"script": "financials-analytics.json", "step": 2}` | Step exists | Analytics 2 HistoricalAnalyticsWindow.xaml:109–117 HistoricalAnalyticsViewModel.FilterBar.cs:27–33 Picker. |
| 61 · 5 | `"from": {"script": "financials-grades.json", "step": 4}` | Step exists | Grades 4 HistoricalAnalyticsWindow.xaml:373 GradeTrust.cs:22 Trust heading. |
| 67 · 6 | `"from": {"script": "financials-staff-collections.json", "step": 1}` | Step exists | Staff-collections 1 FinancialsWindow.xaml:438 StaffUtilizationWindow.xaml:153 Staff window. |
| 72 · 7 | `"from": {"script": "financials-staff-collections.json", "step": 7}` | Step exists | Staff-collections 7 FinancialsWindow.xaml:456 CollectionsWindow.xaml:154 Cases window. |
| 78 · 8 | `"from": {"script": "financials-firm.json", "step": 12}` | Step exists | Firm 12 FinancialMetricDictionaryWindow.xaml:48 Dictionary search. |

### financials-staff-collections.json

20 of 20 wording entries. 15 of 15 navigation, input or clip entries.

| Line and field | Script excerpt | Verdict | Evidence and recording correction |
|---|---|---|---|
| 19 overview | Two windows of their own. Staff Utilization shows who is fully loaded and who has room.… | PARTLY | FinancialsWindow.xaml:438–456 StaffUtilizationWindow.xaml.cs:218–251 CollectionsWindow.xaml:168–184 Separate windows. Hours are retrospective and cases show legal amounts. |
| 20 closing | That's it. Staff Utilization for who has room; Collections for the AR held apart. | PARTLY | StaffUtilizationWindow.xaml.cs:218–251 FinancialsWindow.xaml:1967–1971 CollectionsWindow.xaml:178 Client split is in Financials. No guaranteed availability. |
| 24 note title | Staff Utilization | TRUE | StaffUtilizationWindow.xaml:6 Title. |
| 26 note | Hours per staff member over the last 12 weeks, against a 37.5 hour week. Pick another p… | PARTLY | StaffUtilizationPeriod.cs:36–42 StaffUtilizationWindow.xaml.cs:29,187–202,221 Twelve-week default and 37.5 target. Inclusive start and missing end. |
| 27 note | Utilization %: the period's average hours per week against 37.5. High is 90% and up, fu… | TRUE | StaffUtilizationWindow.xaml.cs:218–222,249–251 StaffUtilizationWindow.xaml:372–378 Correct bands for unrounded rates. “High” is a load label, not proof of overtime. |
| 28 note | Billable %: the share of the period's hours posted to billable labour codes. Good is 85… | PARTLY | StaffUtilizationWindow.xaml.cs:163–167,222,310 Bands correct. SQL uses labor exclusions and project conditions. |
| 29 note | Trend: up is ramping, across is stable, down is easing. | TRUE | StaffUtilizationWindow.xaml.cs:225–228 StaffUtilizationWindow.xaml:391 Four-week pace vs period average, outside ±10%. |
| 30 note | This Week and 4-Wk Avg always cover the last 7 and 28 days. | WRONG | StaffUtilizationWindow.xaml.cs:159–163,187–199 Includes both endpoints and unbounded later dates. |
| 34 note title | Collections | TRUE | CollectionsWindow.xaml:5 Title. |
| 36 note | AR balances under legal recovery: lien, foreclosure or write-off. They are left out of… | PARTLY | CollectionsWindow.xaml:168–184 ArAgingRule.cs:66–72 Open cases also qualify. Active-only exclusion can leak with another resolved link. |
| 37 note | Active only shows the active cases; untick it for all of them. | TRUE | CollectionsViewModel.cs:24,204–215 CollectionsRepository.cs:39 Active means not resolved. Starts unchecked. |
| 38 note | In the Financials window, the Clients view shows each client's active AR and the AR in… | TRUE | FinancialsWindow.xaml:1967–1971 FinancialsService.cs:1231–1246 Regular and collections columns, subject to successful case lookup. |
| 62 say 1 | Staff Utilization: each person's hours over the last twelve weeks, against a thirty-sev… | PARTLY | StaffUtilizationWindow.xaml.cs:29,187–202,218–223 Default intent only. Missing time and date limits matter. |
| 71 say 2 | Pick how far back the hours reach. | TRUE | StaffUtilizationWindow.xaml:122 StaffUtilizationPeriod.cs:53–63 Period selector. |
| 76 say 3 | Utilization: ninety percent and up is fully loaded. Under sixty, there may be room. | TRUE | StaffUtilizationWindow.xaml.cs:249–251 These are workload bands. Spare time is an inference. |
| 81 say 4 | Billable: the share of their hours on billable work. | PARTLY | StaffUtilizationWindow.xaml.cs:163–167,222 Code-based approximation, not invoiced work. |
| 86 say 5 | The bands are explained at the bottom. | TRUE | StaffUtilizationWindow.xaml:372–391 Legend. |
| 97 say 7 | Collections: AR under lien, foreclosure or write-off, kept out of the regular AR aging… | PARTLY | CollectionsWindow.xaml:168–184 ArAgingRule.cs:66–72 Cases include more states. Exclusion is conditional. |
| 106 say 8 | Each case shows the client, its status, the amount, and who opened and last updated it. | PARTLY | CollectionsWindow.xaml:168–184 ClientID and LegalAmount, plus both actors and dates. Not a client name or current balance. |
| 111 say 9 | Show the active cases only, or all of them. | TRUE | CollectionsWindow.xaml:80–81 CollectionsViewModel.cs:204–215 Intended toggle. Busy race in section 1. |

| Line · step | Requested target or reference | Match | Evidence |
|---|---|---|---|
| 45 | `windowTitle KOR Operations - Financials` | Exact title | FinancialsWindow.xaml:7 |
| 63 · 1 | `"click": {"name": "Staff Utilization"}` | Explicit name | FinancialsWindow.xaml:436–442 |
| 64 · 1 | `window Staff Utilization` | Substring only | StaffUtilizationWindow.xaml:6 |
| 65 · 1 | `"waitFor": {"id": "UtilGrid"}` | ID candidate | StaffUtilizationWindow.xaml:153 |
| 72 · 2 | `"point": {"id": "PeriodBox"}` | ID candidate | StaffUtilizationWindow.xaml:122 |
| 77 · 3 | `"point": {"name": "Utilization %", "type": "Text"}` | Text | StaffUtilizationWindow.xaml:329 Header child may be off-screen. |
| 82 · 4 | `"point": {"name": "Billable %", "type": "Text"}` | Text | StaffUtilizationWindow.xaml:300 Header child may be off-screen. |
| 87 · 5 | `"point": {"name": "Target: 37.5 hrs/wk  ·  Trend: ↑ ramping  → stable  ↓ easing", "type": "Text"}` | Text | StaffUtilizationWindow.xaml:391 Raw spaces agree. Whitespace normalization may differ. |
| 91 · 6 | `"click": {"name": "Close", "type": "Button"}` | Caption | StaffUtilizationWindow.xaml:143–144 |
| 92 · 6 | `window =KOR Operations - Financials` | Exact title | FinancialsWindow.xaml:7 Leading equals treated as an exact-match operator. |
| 98 · 7 | `"click": {"name": "Collections"}` | Explicit name | FinancialsWindow.xaml:454–460 |
| 99 · 7 | `window =Collections` | Exact title | CollectionsWindow.xaml:5 Leading equals treated as an exact-match operator. |
| 100 · 7 | `"waitFor": {"id": "CasesGrid"}` | ID candidate | CollectionsWindow.xaml:154 |
| 107 · 8 | `"point": {"id": "CasesGrid"}` | ID candidate | CollectionsWindow.xaml:154 |
| 112 · 9 | `"point": {"name": "Active only", "type": "CheckBox"}` | Caption | CollectionsWindow.xaml:80–81 |

## 4. The known faults

Checked 4 of 4 items against section 6 of `JIM-CALL-3-ANALYSIS-2026-12-18.md`. The call supplies symptoms. The pin establishes possible paths. The recording, loaded binary and session trace were not supplied as evidence of a particular path.

### X30 · Some grading metrics are wrong

**Specific inconsistencies confirmed.** Ian’s “I know some of them are wrong” at line 209, 41:35, does not name a person, field or expected result. A role baseline of 75 and letter B are consistent with PerformanceScoring.cs:82–91,103–125 and EmployeeSummaryRow.cs:155–169. A score above 75 can still be Typical when the interval reaches 75. The legend skips that distinction at HistoricalAnalyticsViewModel.cs:180–184.

The period claim fails independently. EmployeeAnalyticsService.cs:43,51–52,60–77 computes both all-time and recent hours. EmployeePerformanceService.cs:108–131,186–214 uses recent engineering plus drafting for the 500-hour gate, available time net of leave and half-credit BD for utilization, then imports the longer team fit from ContributionModel.cs:37–43. The UI says two things over 24 months while detail says since 2020 at HistoricalAnalyticsViewModel.cs:169–184,433. The all-time query has neither lower bound. An old assignment can move the value result without a change in the last two years. ProjectAnalyticsService.cs:140–159 also treats positive invoice balances as pending revenue, so a receipt can change the evidence for a job. This is enough to withhold individual rankings pending reconciliation.

**Smallest correction.** State the actual periods, suppress unsupported intervals and use the invoice overlay consistently. If the agreed method is 24 months for both components, restrict both the fit and its comparison data coherently before recomputing. Test identical recent work with one older job, then settle an invoice without changing issued fees. See D17 and D28–D39. Historical validation figures are statements at GradeTrust.cs:23–30, not calculations performed when opening the box.

### X32 · Earlier partner years and 0.4 years of tenure

**Partly addressed, person unresolved.** The call at line 211, 43:01–43:54, says “He was a partner before that.” The brief reverses the apparent order. The code never tests the sequence of roles. A shared trimmed, case-insensitive first and last name with exactly one active ID maps inactive IDs to it at EmployeeIdentity.cs:28–44. EmployeeAnalyticsService.cs:32–43,70–77,88–96,117–120 reads matching old time, retains source IDs and treats absent company status as active. EmployeePerformanceService.cs:217–234 takes the earliest hire among contributed entries and excludes a person if any source ID is excluded. EmployeeSummaryRow.cs:50–52 displays elapsed time since that hire, including gaps. An old ID without qualifying time cannot contribute its earlier hire date through this path.

A changed spelling, two active IDs or an inactive record outside that map can leave only the recent 0.4 years. An unrelated namesake can instead be combined. **Smallest correction.** Confirm the affected IDs with the employee master, apply an authoritative alias and retain all linked employment dates apart from time entry eligibility. Label “Since earliest recorded hire” or compute service intervals if that is the agreed measure. Extend EmployeeIdentityTests.cs:16–35,60–85 with a renamed rehire, namesake, employment gap and old record without time. This does not imply old hours should count toward the recent grade.

### X33 · The missing 41%

**Fixed on the reported grid at this pin.** Line 212, 45:33–46:04, was Construction Type. HistoricalAnalyticsWindow.xaml:949–959 binds Eng%, Draft% and Sub% in that order. HistoricalAnalyticsViewModel.cs:940–960,530 divides the first two totals by combined production and subconsultant cost by fee. For 59 engineering hours, 41 drafting hours and 1 cost on 100 fee, the grid should read 59%, 41%, 1% and detail 59% / 41%. Fee Bands and YoY also have both shares at HistoricalAnalyticsWindow.xaml:868–876,1052–1060. The individual Projects grid still has Eng% and Sub% at HistoricalAnalyticsWindow.xaml:541–559.

**Smallest correction.** Keep the new column. Group the two hours shares and label the money share. Reuse AnalyticsModels.cs:143 on Projects. Test the 59/41/1 fixture and zero production. Column visibility on the filmed build is unknown.

### X36 · First open zeros, reopening populated

**Reproducible display and timing risks, no unique incident cause.** Line 215 records 21:10 and 22:10. There is no statement that a switch, exception or empty watchlist occurred. FinancialsViewModel.cs:37,43 initializes an empty headline and defaults to hot list. FinancialsWindow.xaml.cs:49–58 starts an asynchronous load. FinancialsWindow.xaml:178–204,360–368,593,645,889 can present the initial totals and empty table before completion. FinancialsService.cs:289–321,344 can return a legitimate empty selection or fail while waiting on other data. FinancialsViewModel.cs:689–721 reports an error separately and canceled loads can leave the defaults. In the scope race FinancialsWindow.xaml.cs:87–102 cancels the first request but FinancialsViewModel.cs:607–627 refuses the second. A fresh transient resolution at FinancialsModule.cs:24–51 AppModule.cs:154 gives reopening another opportunity to load.

**Smallest correction.** Show loading placeholders, distinct empty and failure states with retry, then atomically display only the newest completed request. Test delayed opening, zero qualifying projects, canceled switching, thrown dependent query and successful retry in the same window. A current database count cannot diagnose the December session without a contemporaneous trace.

## Not checked

- No builds, test runs, application launches, deployed machines, network shares, Deltek, SQL, web services, log searches or video captures. All examples above are code traces or proposed tests. I could not verify which conditions actually occur, dollars affected, installed versions, driver behavior, UI clipping, accessibility peers, privileges, workbook/PDF rendering or the interaction history for X30–X36. No script’s “filmed on the day” or machine equivalence assertion was used as evidence.
- Coverage is static and selective. The inventory records the paths and revision. It does not represent a manual line-by-line reading of every byte, every branch combination, all framework-generated controls, all dependencies of the application or unrelated PM workflows. Large markup was searched and inspected by ranges. Runtime styles, templates, non-text glyphs, repeated data items and virtualization can change the UI Automation result. To settle the target questions, inspect the loaded automation tree for each state in section 3, including scrolled headers, repeated labels, missing data, employee selection and both Help windows. No live readiness claim follows from a name match.
- Which business convention should prevail needs a decision from the finance and staffing owners. In particular, ledger postings alone cannot settle the intended FX date, fiscal cut-off, comparability of partial years, recovery policy, earned-value definition, or acceptable grade evidence. Data can show a mismatch, not establish employment identity, access authorization or causation. Historical trust statistics require the frozen input, model revision, partitions, exclusion list, date of extraction and a reproducible holdout analysis. See GradeTrust.cs:22–39 HistoricalEmployeeSummaryLiveTests.cs:218–221,410–413,564–567 HistoricalAnalyticsViewModel.cs:1146–1152.

### Read-only checks that would settle the data questions

These are unexecuted query templates, scoped to the authorized catalog. Bind parameters using the driver in use. Use a fixed as-of date and its following midnight, and inclusive accounting-period keys. Preserve signs, original currency and record counts before applying the screen’s conversions. For a historical claim use the corresponding historical snapshot. A query against current records alone cannot establish what a partner saw.

**Q1 · Scope, master duplication and the X36 empty path.** Compare rows and distinct jobs for each state. If the unfiltered master counts differ, examine duplicates separately before reconciling totals. An empty eligible hot list would explain an empty success. Request IDs, cancellation, error and completion times would distinguish the other paths. FinancialsService.cs:289–321,544–560 FinancialsWindow.xaml.cs:49–102

~~~sql
WITH eligible AS (
  SELECT p.WBS1, p.WBS3, p.Org, p.Fee,
         CASE WHEN UPPER(LTRIM(RTRIM(c.CustWatchlist))) IN ('Y','YES','TRUE','1')
              THEN 1 ELSE 0 END AS hot
  FROM dbo.PR p LEFT JOIN dbo.ProjectCustomTabFields c
    ON c.WBS1=p.WBS1 AND LTRIM(RTRIM(COALESCE(c.WBS2,'')))=''
  WHERE LTRIM(RTRIM(COALESCE(p.WBS2,'')))=''
    AND UPPER(LTRIM(RTRIM(p.Status))) IN ('A','ACTIVE')
    AND p.WBS1 NOT LIKE '[A-Z]%' AND p.WBS1 NOT LIKE '9[A-Z]%' AND p.WBS1 NOT LIKE '99%'
)
SELECT hot, Org, COUNT(*) AS joinedRows, COUNT(DISTINCT WBS1) AS jobs, SUM(Fee) AS fee
FROM eligible GROUP BY hot, Org;

SELECT WBS1, COUNT(*) AS n FROM dbo.ProjectCustomTabFields
WHERE LTRIM(RTRIM(COALESCE(WBS2,'')))='' GROUP BY WBS1 HAVING COUNT(*)>1;
SELECT WBS1, COUNT(*) AS n FROM dbo.PR
WHERE LTRIM(RTRIM(COALESCE(WBS2,'')))='' GROUP BY WBS1 HAVING COUNT(*)>1;
~~~

**Q2 · X32, X30, staff and contribution history.** Inspect candidate identities privately, including former spellings. Reconcile raw hours without joining company rows first. Compare earliest hire, active company count, distinct source IDs and excluded IDs. Use the second extract for a complete team on affected jobs, including former staff. For cohort recomputation remove the employee/project restriction in an authorized copy, retaining the same time filters. Compare all history, since 2020, and the bounded recent window, with and without future corrections. Separately total 10/30 engineering, 20 drafting, 70/80 exclusions, leave and half-credit BD using LaborCodes.cs:12–19 EmployeePerformanceService.cs:35–57,108–131 EmployeeAnalyticsService.cs:43–77,117–120,249–253 StaffUtilizationWindow.xaml.cs:159–193. Compare the last 7, 28 and 84 calendar days with the inclusive start used by the window.

~~~sql
SELECT e.Employee, e.FirstName, e.LastName, c.Status, c.HireDate
FROM dbo.EMMain e LEFT JOIN dbo.EMCompany c ON c.Employee=e.Employee
WHERE e.Employee IN (@oldId,@currentId)
   OR (UPPER(LTRIM(RTRIM(e.LastName)))=@surname AND UPPER(LTRIM(RTRIM(e.FirstName)))=@given)
ORDER BY e.Employee,c.HireDate;

SELECT Employee, COUNT(*) AS companyRows,
       SUM(CASE WHEN UPPER(COALESCE(Status,'A'))='A' THEN 1 ELSE 0 END) AS activeRows
FROM dbo.EMCompany GROUP BY Employee HAVING COUNT(*)>1;

SELECT t.Employee,t.WBS1,t.WBS2,t.WBS3,CAST(t.TransDate AS date) AS workDay,t.LaborCode,
       SUM(COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0)) AS hours,
       SUM(COALESCE(t.RegAmt,0)+COALESCE(t.OvtAmt,0)+COALESCE(t.SpecialOvtAmt,0)) AS cost
FROM dbo.tkDetail t
WHERE COALESCE(t.LineItemApprovalStatus,'')<>'R'
  AND (t.Employee IN (@oldId,@currentId) OR t.WBS1=@job)
GROUP BY t.Employee,t.WBS1,t.WBS2,t.WBS3,CAST(t.TransDate AS date),t.LaborCode;
~~~

**Q3 · Invoices, phase aging, debtor assignment and pending fees.** Compare each phase’s due date with earliest grouped due date. Compare the independent IN amount to the amount multiplied by the number of matching AR rows. Check missing IN records, debtors, net credits and currencies. Compare only matching project/period aggregates for pending amounts, before and after payments. The first result can be restricted by invoice for the reported phase example. ArFinancialsService.cs:135–141,204–213,359–380 CollectionsRepository.cs:120–143 FinancialsService.cs:645–665,1181–1205 ProjectAnalyticsService.cs:140–159

~~~sql
SELECT WBS1,Invoice,ClientID,Period,InvoiceDate,DueDate,InvBalanceSourceCurrency,
       DATEDIFF(day,COALESCE(DueDate,InvoiceDate),@asOf) AS ageDays
FROM dbo.AR WHERE WBS1=@job ORDER BY Invoice,ClientID,Period;
SELECT WBS1,Invoice,Period,TransactionCurrencyCode,Org,COUNT(*) AS ledgerRows,
       SUM(-Amount) AS issued,
       SUM(CASE WHEN LEFT(LTRIM(RTRIM(Account)),4) IN ('4001','4003','4210','4220','4240')
                THEN -Amount ELSE 0 END) AS eligibleIssued
FROM dbo.LedgerAR WHERE WBS1=@job AND TransType='IN'
GROUP BY WBS1,Invoice,Period,TransactionCurrencyCode,Org;
SELECT WBS1,Period,SUM(CASE WHEN BilledFee<>0 THEN BilledFee ELSE COALESCE(Revenue,0) END) AS posted,
       SUM(Billed) AS invoiced FROM dbo.PRSummaryMain WHERE WBS1=@job GROUP BY WBS1,Period;
~~~

For the case links, use the separate case database and compare the result with the first query by invoice and job. An unpaid balance is not a prerequisite for a historical link. CollectionsRepository.cs:149–157,340–362 ArAgingRule.cs:66–72,107–113

~~~sql
SELECT i.WBS1,i.InvoiceNumber,c.Id,c.Status
FROM Mcp.CollectionsCaseInvoice i JOIN Mcp.CollectionsCase c ON c.Id=i.CaseId
WHERE i.WBS1=@job ORDER BY i.InvoiceNumber,c.Id;
~~~

**Q4 · Periods, WIP, task hierarchy and ratio denominators.** Compare scoped and unrestricted maxima, valid period keys, opening period 0, calendar holes, signed amounts, frequency of residuals and active vs closed cohorts. Reconstruct cumulative AR before taking the closed window. Compare non-X child fee and direct parent totals with the project view. These queries establish distributions. Confirm the Revenue Generation feature state independently in the accounting settings. PrSummaryPeriod.cs:12–27 RevenueLoader.cs:439–478 WipFinancialsService.cs:142–152,219,323 FinancialsService.cs:1341,1363–1370 ProjectFinancialDetailWindow.xaml.cs:90–111,156–220

~~~sql
SELECT Period,COUNT(*) AS rowsInPeriod,COUNT(DISTINCT WBS1) AS jobs,
       SUM(CASE WHEN WBS1 NOT LIKE '[A-Z]%' AND WBS1 NOT LIKE '9[A-Z]%' AND WBS1 NOT LIKE '99%'
                THEN 1 ELSE 0 END) AS eligible,
       SUM(Revenue) AS revenue,SUM(Billed) AS billed,SUM(BilledFee) AS feeBilled,
       SUM(AR) AS arChange,SUM(Unbilled) AS unbilled,
       SUM(CASE WHEN ABS(COALESCE(Unbilled,0))>0.01 THEN 1 ELSE 0 END) AS residualRows
FROM dbo.PRSummaryMain GROUP BY Period ORDER BY Period;
SELECT Period,StartDate FROM dbo.CFGAcctngCalendarData ORDER BY Period;
SELECT WBS1,WBS2,WBS3,Name,Fee,Status,Org,Principal,OpenDate FROM dbo.PR WHERE WBS1=@job;
SELECT WBS2,WBS3,Period,SUM(CASE WHEN BilledFee<>0 THEN BilledFee ELSE COALESCE(Revenue,0) END) AS effectiveFee
FROM dbo.PRSummaryMain WHERE WBS1=@job GROUP BY WBS2,WBS3,Period;
~~~

**Q5 · GL table, ledger sign, FX, cash, P&L and year boundaries.** Evaluate both table selectors against returned names. Reconcile the chosen account mapping at one row per Org, account and period before any conversion. Check for overlapping accounts, missing parents, untrimmed Org, fiscal gaps, net adjustments and income credits. Compare the ledger outputs with the raw GL amount, and the four-character bank prefixes with the operating whitelist. Apply the chosen annual or flat FX consistently. Current queries cannot establish a finance-approved exchange rate. GlPnlT12moLoader.cs:114–146,168–185 GlProfitLossPresenter.cs:267–280 BilledFinancialsService.cs:191–218,307–319,452–455 CashFinancialsService.cs:133–154,326–341 PartnerFinancialsViewModel.cs:591–599

~~~sql
SELECT TableNo,TableName,FilterOrg,FilterCode FROM dbo.GLTable ORDER BY TableNo;
SELECT Org,Period,Account,SUM(Amount) AS gl FROM dbo.GLSummary
WHERE Period BETWEEN @firstPeriod AND @lastPeriod GROUP BY Org,Period,Account;
SELECT a.Account, COUNT(g.GLGroup) AS matches,COUNT(pg.Code) AS parents
FROM (SELECT DISTINCT Account FROM dbo.GLSummary WHERE Period BETWEEN @firstPeriod AND @lastPeriod) a
LEFT JOIN dbo.GLGroupDetail g ON g.TableNo=@tableNo
 AND RIGHT(REPLICATE('0',13)+a.Account,13) BETWEEN RIGHT(REPLICATE('0',13)+g.StartAccount,13)
                                              AND RIGHT(REPLICATE('0',13)+g.EndAccount,13)
LEFT JOIN dbo.GLParentDetail pd ON pd.TableNo=g.TableNo AND pd.DetailGroupID=g.GLGroup
LEFT JOIN dbo.GLParentGroup pg ON pg.Code=pd.GLGroup
GROUP BY a.Account HAVING COUNT(g.GLGroup)<>1 OR COUNT(pg.Code)<>1;
SELECT Company,Account,Org,LEFT(LTRIM(RTRIM(Account)),4) AS prefix FROM dbo.CFGBanks;
SELECT src,Org,Period,Account,SUM(Amount) AS rawAmount,
       SUM(CASE WHEN TransDate>=@nextMidnight THEN Amount ELSE 0 END) AS futureAmount
FROM (
 SELECT 'AR' AS src,Org,Period,Account,Amount,TransDate FROM dbo.LedgerAR
 UNION ALL SELECT 'AP',Org,Period,Account,Amount,TransDate FROM dbo.LedgerAP
 UNION ALL SELECT 'EX',Org,Period,Account,Amount,TransDate FROM dbo.LedgerEX
 UNION ALL SELECT 'Misc',Org,Period,Account,Amount,TransDate FROM dbo.LedgerMisc
) l WHERE Period BETWEEN @firstPeriod AND @lastPeriod GROUP BY src,Org,Period,Account;
~~~

**Q6 · Stored trends and evidence.** Compare scope keys, dates and counts to the dated UI captures. Missing days and prior values overwritten or skipped require a trace or retained snapshot. The current table alone cannot prove the first-open sequence. SqlFinancialPortfolioSnapshotStore.cs:66–99 FinancialsViewModel.cs:831–859

~~~sql
SELECT SnapshotDate,Scope,HealthyCount,WatchCount,CriticalCount,TotalProjects,CreatedUtc
FROM dbo.FinancialPortfolioSnapshot WHERE SnapshotDate>=@startDay ORDER BY SnapshotDate,Scope;
~~~
