# CODEX - Financials third review, PART 3 of 3 (22 Dec 2026)

Read the whole brief first: the file docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22.md beside this one (the brief and this part are read from this folder; the CODE and the documents they review are pinned to the commit the brief calls FIXED and are read only with git show / git grep / git diff, as the brief says). Do exactly what it says for PART 3 only. Read-only. Write only docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22-RESPONSE-3.md, five sections as the brief's Output says, "Not checked" last.

Your area: Analytics & Insights, the grades (Performance Summary, the review sheet) and the three grading rules, the PM and DM scores, Staff Utilization, Workload Meeting, the PM Tools exports, Partner Financials; the MCP tools PmPerformance, DmPerformance, EmployeePerformance and FirmUtilizationByYear, and the /ask text in Kor.Operations.Mcp/Ai/AskService.cs; the records RESPONSE-3, LEDGER-3 and R3-K.

Your tasks: 0 (your share of the 81 left over: 30: the 30 you called PARTLY in your second review's part 3), 1, 2 and 4 for your area. Task 3: write "task 3: part 2".

## What this part asks you to read (measured at the pin, with git ls-tree -r -l)
97 of the 307 changed files in scope are yours: 1810258 bytes (1 of the 97 was deleted and has no bytes: read its removal in the diff).
4 of the 97 were not on this list at the first pin: Kor.Operations.Business/Analytics/ProjectStatus.cs and the test SmallFaultsRow10707Tests changed first after 2fbbc96a (board row 10707); Kor.Operations.App/PMTools/EmployeeIdentityLinkStore.cs is the deleted one: it moved to Kor.Operations.Business/Analytics (also on this list), and at the pin git diff shows the move as a deletion and an addition, where at the first pin it showed one rename. The fourth is Kor.Operations.App/PMTools/DetailMetric.cs (1,555 bytes), which changed first on 23 Dec in the second look's fixes (row 10707: a row of the Analytics detail panel with nothing to say has no tooltip).
10 more of the 97 changed after 2d6be56b, a commit this brief named before (the same fixes and the last fixes of 23 Dec). 1 of the 10 changed in the 8 commits after 892d6389 (the last 4 of the 8, the proof and the release gate, touch none of this list): Kor.Operations.App/PMTools/HistoricalAnalyticsWindow.xaml. Among them: Kor.Operations.App/Financials/PartnerFinancialsViewModel.cs, where the year-over-year difference is now the difference of the two figures as shown (the brief's task 1 says what to check), and Kor.Operations.App/PMTools/PmToolsExportService.cs, where the workbooks now write a dash for no budget and for no fee.
You also read two files on part 1's list: docs/codex/CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-LEDGER.md (50,498 bytes; only the rows of your findings) and Kor.Operations.Business/FinancialCaveats.cs (15,777 bytes; for task 4).
Total asked: 1876533 bytes (1810258 and the two files above, measured again at the pin and unchanged), which leaves 5,763 under the limit; no test file had to be left out. The second review's smallest measured part was 1,882,296 bytes (the brief says how that was measured). Not counted: the brief and this file, and docs/codex/CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-RESPONSE.md, which did not change (read only the findings of your share in it). Anything else you open is extra: name it in your response.

Bytes, then path:

- 19558 Kor.Operations.App/Financials/MetricDefinitions/Definitions.Historical.cs
- 18964 Kor.Operations.App/Financials/MetricDefinitions/Definitions.PmTools.cs
- 18560 Kor.Operations.App/Financials/MetricDefinitions/Definitions.StaffUtilization.cs
- 36563 Kor.Operations.App/Financials/PartnerFinancialsView.xaml
- 44956 Kor.Operations.App/Financials/PartnerFinancialsViewModel.cs
- 22424 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/AdversarialRound1FiguresTests.cs
- 8793 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/CodeReviewFiguresTests.cs
- 11663 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/LiveComparisonAnalyticsFixesTests.cs
- 16771 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/LiveComparisonD2Tests.cs
- 2477 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/LiveComparisonPre2019PeersTests.cs
- 4269 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/PartnerFinancialsSecondReviewTests.cs
- 24165 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Round2BreakerFixTests.cs
- 5165 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Round2PartnerP7Tests.cs
- 20659 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Round2PartnerTests.cs
- 11497 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Round3RulesTests.cs
- 18068 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/RulesBehindFiguresTests.cs
- 18299 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/AdversarialRound1StateTests.cs
- 32033 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/AnalyticsAuditW2Tests.cs
- 11696 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/AnalyticsScreenSecondReviewTests.cs
- 10982 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/AnalyticsSecondReviewTests.cs
- 2736 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/CalendarHeatmapAuditFixesTests.cs
- 6651 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/CodeReviewStateTests.cs
- 8614 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/GradeReviewSheetTests.cs
- 83092 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/HistoricalEmployeeSummaryLiveTests.cs
- 12282 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/HistoricalFilterBarTests.cs
- 4713 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/HotlistToggleTests.cs
- 2634 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/ManagerScoreRulingTests.cs
- 2221 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/MeetingJobNamesLiveTests.cs
- 2472 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/PmDmScoresLiveTests.cs
- 12048 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/PmToolsExportTests.cs
- 10429 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/PmToolsReloadTests.cs
- 30161 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/SmallFaultsRow10707Tests.cs
- 5229 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/StaffUtilizationAuditFixesTests.cs
- 5634 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/WorkloadMeetingNotesWithoutPriorityTests.cs
- 6908 Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/WorkloadMeetingWindowFlowTests.cs
- 7474 Kor.Operations.App/PMTools/AnalyticsAiService.cs
- 6355 Kor.Operations.App/PMTools/CalendarHeatmapModels.cs
- 8636 Kor.Operations.App/PMTools/CalendarHeatmapPanel.xaml.cs
- 1997 Kor.Operations.App/PMTools/ComparisonConverters.cs
- 1369 Kor.Operations.App/PMTools/ConstructionTypeSummaryRow.cs
- 1555 Kor.Operations.App/PMTools/DetailMetric.cs
- deleted Kor.Operations.App/PMTools/EmployeeIdentityLinkStore.cs
- 1459 Kor.Operations.App/PMTools/FeeBandSummaryRow.cs
- 9607 Kor.Operations.App/PMTools/GradeReviewSheet.cs
- 27059 Kor.Operations.App/PMTools/HistoricalAnalyticsHelpWindow.xaml
- 10702 Kor.Operations.App/PMTools/HistoricalAnalyticsViewModel.FilterBar.cs
- 96304 Kor.Operations.App/PMTools/HistoricalAnalyticsViewModel.cs
- 154627 Kor.Operations.App/PMTools/HistoricalAnalyticsWindow.xaml
- 14658 Kor.Operations.App/PMTools/HistoricalAnalyticsWindow.xaml.cs
- 3921 Kor.Operations.App/PMTools/MeetingJobNames.cs
- 60247 Kor.Operations.App/PMTools/PmCapacityWindow.xaml
- 5562 Kor.Operations.App/PMTools/PmCapacityWindow.xaml.cs
- 4884 Kor.Operations.App/PMTools/PmGroupViewModel.cs
- 17169 Kor.Operations.App/PMTools/PmProjectRow.cs
- 24781 Kor.Operations.App/PMTools/PmToolsExportService.cs
- 53275 Kor.Operations.App/PMTools/PmToolsViewModel.cs
- 14714 Kor.Operations.App/PMTools/StaffHoursDetailWindow.xaml.cs
- 4617 Kor.Operations.App/PMTools/StaffUtilizationPeriod.cs
- 6406 Kor.Operations.App/PMTools/StaffUtilizationWindow.AiContext.cs
- 24889 Kor.Operations.App/PMTools/StaffUtilizationWindow.xaml
- 25248 Kor.Operations.App/PMTools/StaffUtilizationWindow.xaml.cs
- 67038 Kor.Operations.App/PMTools/WorkloadMeetingPanelViewModel.cs
- 9705 Kor.Operations.App/PMTools/WorkloadMeetingReport.cs
- 136842 Kor.Operations.App/PMTools/WorkloadMeetingWindow.xaml
- 39783 Kor.Operations.App/PMTools/WorkloadMeetingWindow.xaml.cs
- 6467 Kor.Operations.App/PMTools/WorkloadMeetingWindowFlow.cs
- 6780 Kor.Operations.App/Shared/PeerBudgetEstimator.cs
- 15916 Kor.Operations.Business/Analytics/AnalyticsModels.cs
- 6697 Kor.Operations.Business/Analytics/ContributionModel.cs
- 2512 Kor.Operations.Business/Analytics/DeliveryGapRule.cs
- 18246 Kor.Operations.Business/Analytics/EmployeeAnalyticsService.cs
- 3551 Kor.Operations.Business/Analytics/EmployeeIdentityLinkStore.cs
- 19744 Kor.Operations.Business/Analytics/EmployeePerformanceService.cs
- 13963 Kor.Operations.Business/Analytics/EmployeeSummaryRow.cs
- 16724 Kor.Operations.Business/Analytics/GradeReasoning.cs
- 4707 Kor.Operations.Business/Analytics/GradeTrust.cs
- 9714 Kor.Operations.Business/Analytics/PerformanceScoring.cs
- 10391 Kor.Operations.Business/Analytics/PmPerformanceService.cs
- 9606 Kor.Operations.Business/Analytics/PmPerformanceSummaryRow.cs
- 18789 Kor.Operations.Business/Analytics/ProjectAnalyticsService.cs
- 1248 Kor.Operations.Business/Analytics/ProjectStatus.cs
- 4295 Kor.Operations.Business/Analytics/YearTrendRow.cs
- 6161 Kor.Operations.Business/Analytics/YearTrendService.cs
- 5266 Kor.Operations.Business/AnalyticsThresholds.cs
- 10393 Kor.Operations.Mcp.Tests/Analytics/GradeSynopsisTests.cs
- 7634 Kor.Operations.Mcp.Tests/Analytics/PerformanceScoringTests.cs
- 3276 Kor.Operations.Mcp.Tests/Analytics/PmPerformanceServiceTests.cs
- 10479 Kor.Operations.Mcp.Tests/Analytics/YearTrendServiceTests.cs
- 1773 Kor.Operations.Mcp.Tests/Tools/EmployeeIdentityLinksInAskTests.cs
- 90839 Kor.Operations.Mcp/Ai/AskService.cs
- 9171 Kor.Operations.Mcp/Tools/DmPerformanceTool.cs
- 10978 Kor.Operations.Mcp/Tools/EmployeePerformanceTool.cs
- 4362 Kor.Operations.Mcp/Tools/FirmUtilizationByYearTool.cs
- 9071 Kor.Operations.Mcp/Tools/PmPerformanceTool.cs
- 11747 docs/codex/CODEX-FINANCIALS-R3-K.md
- 15089 docs/codex/CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-LEDGER-3.md
- 50400 docs/codex/CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-RESPONSE-3.md
