# CODEX - Financials third review, PART 1 of 3 (22 Dec 2026)

Read the whole brief first: the file docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22.md beside this one (the brief and this part are read from this folder; the CODE and the documents they review are pinned to the commit the brief calls FIXED and are read only with git show / git grep / git diff, as the brief says). Do exactly what it says for PART 1 only. Read-only. Write only docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22-RESPONSE-1.md, five sections as the brief's Output says, "Not checked" last.

Your area: Executive Summary and the P&L (Billed and Posted, the shared presenter PnlPresenterParts.cs, the drills), Cash, AR, Revenue, Backlog, firm health, the utilization services; the US dollar rate rule (FxRates, FxYearSplit, FxRateStore, 017_FxRates.sql, the FileSync job, BankOfCanadaValet); the assumptions file FinancialCaveats.cs; the MCP Financials tools other than the people tools; the records RESPONSE-1, LEDGER-1, R3-H, R3-I and the 20 Dec ledger.

Your tasks: 0 (your share of the 81 left over: 24: D55 to D70, D75, D77 to D81, D83 and D84, which is every finding of your second review's part 1 except D76 and D82), 1, 2 and 4 for your area. Task 3: write "task 3: part 2".

## What this part asks you to read (measured at the pin, with git ls-tree -r -l)
131 of the 307 changed files in scope are yours: 1859870 bytes (4 of the 131 were deleted and have no bytes: read their removal in the diff).
10 of the 131 changed first after 2fbbc96a (board row 10707): Kor.Operations.App/App.xaml (the rest of the app shell is out of scope; this file's one changed line is a tooltip on a Financials figure), Financials/PercentText.cs (the percent text rule: every part's screens call it, and it is listed here only), the five RowViewModels Backlog, Billings, BudgetBurn, DeliveryRisk and ProjectDrilldown, and the tests LayoutAndFormatsRow10707Tests, MarksBeforePartnersTests and PartnerPlainWordsRow10707Tests (listed here by name; they cover screens of all three parts).
24 of the 131 changed after 2d6be56b, a commit this brief named before (the second look's wording and format fixes and the last fixes of 23 Dec, row 10707); none is new on this list since then. 7 of the 24 changed in the 8 commits after 892d6389 (the last 4 of the 8, the proof and the release gate, touch none of this list): Kor.Operations.Business/FxRates.cs and FxYearSplit.cs, Kor.Operations.Mcp/Tools/RevenueTimelineTool.cs and the tests FxEverywhereTests, FxYearSplitTests, LayoutAndFormatsRow10707Tests and WordsAndLabelsRow10571Tests. FxRates.cs holds the new case g of the rate rule (an amount of no year): the brief's task 1 says what to check.
5 of the 131 came from part 2's list when this brief was moved to the pin, so that part 2 can hold the proof's 3 new files under the limit. They are tests, listed here by name and not by content, and none changed after 2fbbc96a: FinancialCalculationTests.cs (11,382 bytes), Financials/ClientJobsAndGlTableTests.cs (6,988), Financials/FinancialsSharedAuditFixesTests.cs (8,456), Financials/MetricDefinitions/MetricDefinitionsAiContextTests.cs (6,183) and Financials/MetricDefinitions/ToolDefinitionDriftTests.cs (8,299), 41,308 bytes together. Where one of them holds a fix of part 2's screens, judge only that the test holds what its name says; part 2 reads it as an extra if a finding needs it.
One thing of the last 3 commits is yours though no file of yours changed in them: the GL P&L line that no posting run explains (Kor.Operations.Business/GlProfitLossService.cs, on this list, and the GL P&L view). The brief's task 1 says what to check.
One extra is asked of you, not on this list and not counted: tools/MorningBrief/MorningFacts.cs is out of scope (a development tool), and one commit of the second look changed the share it writes for a job with no fee. Read only its change, with `git diff 2fbbc96a <FIXED> -- tools/MorningBrief/MorningFacts.cs`, against the percent text rule.
Total asked: 1859870 bytes, which leaves 22,426 under the limit. The second review's smallest measured part was 1,882,296 bytes (the brief says how that was measured). Not counted: the brief and this file, and docs/codex/CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-RESPONSE.md, which did not change (read only the findings of your share in it). Anything else you open is extra: name it in your response.

Bytes, then path:

- 2540 Kor.Operations.App/App.xaml
- 3479 Kor.Operations.App/Financials/ArWording.cs
- 34049 Kor.Operations.App/Financials/BilledFinancialsPresenter.cs
- 1225 Kor.Operations.App/Financials/BoolToActualLabelConverter.cs
- 28630 Kor.Operations.App/Financials/ExecutiveSummaryDeltekLoader.cs
- 91326 Kor.Operations.App/Financials/ExecutiveSummaryService.cs
- 23384 Kor.Operations.App/Financials/ExecutiveSummaryView.xaml
- 5592 Kor.Operations.App/Financials/ExecutiveSummaryView.xaml.cs
- 30299 Kor.Operations.App/Financials/ExecutiveSummaryViewModel.cs
- 3082 Kor.Operations.App/Financials/FinancialPostingPeriodLabels.cs
- 29010 Kor.Operations.App/Financials/GlProfitLossPresenter.cs
- 33395 Kor.Operations.App/Financials/GlProfitLossView.xaml
- 46348 Kor.Operations.App/Financials/GlProfitLossView.xaml.cs
- 5776 Kor.Operations.App/Financials/Loaders/GlPnlT12moLoader.cs
- 24780 Kor.Operations.App/Financials/Loaders/RevenueLoader.cs
- 3281 Kor.Operations.App/Financials/MetricDefinitions/Definitions.Alerts.cs
- 8393 Kor.Operations.App/Financials/MetricDefinitions/Definitions.BilledPnL.cs
- 22469 Kor.Operations.App/Financials/MetricDefinitions/Definitions.Executive.cs
- 16871 Kor.Operations.App/Financials/MetricDefinitions/Definitions.GlPnL.cs
- 51874 Kor.Operations.App/Financials/MetricDetailVm.cs
- 89270 Kor.Operations.App/Financials/MetricDetailWindow.xaml
- 7513 Kor.Operations.App/Financials/MetricDetailWindow.xaml.cs
- 3458 Kor.Operations.App/Financials/PercentText.cs
- 40216 Kor.Operations.App/Financials/PnlPresenterParts.cs
- 1711 Kor.Operations.App/Financials/PortfolioHealthCounts.cs
- 2638 Kor.Operations.App/Financials/PortfolioTrendPoint.cs
- 1496 Kor.Operations.App/Financials/RowViewModels/BacklogRowVm.cs
- 1413 Kor.Operations.App/Financials/RowViewModels/BillingsRowVm.cs
- 1034 Kor.Operations.App/Financials/RowViewModels/BudgetBurnRowVm.cs
- 1101 Kor.Operations.App/Financials/RowViewModels/DeliveryRiskRowVm.cs
- 1456 Kor.Operations.App/Financials/RowViewModels/ProjectDrilldownRowVm.cs
- 1690 Kor.Operations.App/Financials/RowViewModels/TrendPayerRowVm.cs
- 1228 Kor.Operations.App/Financials/RowViewModels/UtilizationRowVm.cs
- deleted Kor.Operations.App/Financials/RowViewModels/WipUnbilledRowVm.cs
- 11382 Kor.Operations.App/Kor.Transmittals.App.Tests/FinancialCalculationTests.cs
- 1647 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/ArRunningBalanceTests.cs
- 15529 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/AssumptionsNotConfirmedTests.cs
- 1180 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/BilledDrillCurrencyTests.cs
- 5602 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/CashPeriodLiveTests.cs
- 6988 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/ClientJobsAndGlTableTests.cs
- 32898 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/CodexDataQuestionsLiveTests.cs
- 3236 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/AlertPathParityTests.cs
- deleted Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/AlignedFlagTests.cs
- 1653 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/EmptyScopeTests.cs
- 16804 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/ExecutiveAuditW4Tests.cs
- 9146 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/ExecutiveSecondReviewTests.cs
- 8099 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/Integration/LoaderIntegrationTests.cs
- 2744 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/PostingLagTierTests.cs
- 7387 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/ReconciliationTests.cs
- 1587 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/ScopeKindTests.cs
- 4078 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/SyntheticDeltekData.cs
- 2133 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/ThresholdParityTests.cs
- 8456 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FinancialsSharedAuditFixesTests.cs
- 690 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FixedFxRatesSource.cs
- 12929 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FourthReviewFixesTests.cs
- 17965 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FxEverywhereTests.cs
- 17563 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FxRatesTests.cs
- 9630 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FxReviewFindingsTests.cs
- 6008 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FxSecondReviewTests.cs
- 10859 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FxYearSplitTests.cs
- 4686 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/LastPassWordsTests.cs
- 50492 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/LayoutAndFormatsRow10707Tests.cs
- 18898 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/LedgerClosingTests.cs
- 7032 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/LeftoversGlMonthTests.cs
- 6140 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/LeftoversRereadAndScopeTests.cs
- 14841 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/MarksBeforePartnersTests.cs
- 6183 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/MetricDefinitions/MetricDefinitionsAiContextTests.cs
- 8299 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/MetricDefinitions/ToolDefinitionDriftTests.cs
- 8972 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/NoEarnedButUnbilledFigureTests.cs
- 11840 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/PartnerPlainWordsRow10707Tests.cs
- 7553 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/PnlAuditW4Tests.cs
- 15379 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/PnlLabelsAndDrillsTests.cs
- 38231 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/PnlPresenterDifferentialTests.cs
- 9417 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/RateRuleEverywhereTests.cs
- 4116 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/RateRuleLastPlacesTests.cs
- 8941 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Round2AccountantA3Tests.cs
- 25246 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Round2AccountantTests.cs
- 34801 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Round3WordsTests.cs
- 49460 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/SecondReviewFixesTests.cs
- deleted Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/WipFinancialsSignConventionTests.cs
- 7307 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/WordingLeftovers22DecTests.cs
- 62401 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/WordsAndLabelsRow10571Tests.cs
- 25038 Kor.Operations.Business/ArFinancialsService.cs
- 11218 Kor.Operations.Business/BacklogService.cs
- 48103 Kor.Operations.Business/BilledFinancialsService.cs
- 7600 Kor.Operations.Business/BillingSql.cs
- 32577 Kor.Operations.Business/CashFinancialsService.cs
- 15777 Kor.Operations.Business/FinancialCaveats.cs
- 12914 Kor.Operations.Business/FirmHealthService.cs
- 5509 Kor.Operations.Business/FxRateStore.cs
- 27264 Kor.Operations.Business/FxRates.cs
- 5894 Kor.Operations.Business/FxYearSplit.cs
- 78561 Kor.Operations.Business/GlProfitLossService.cs
- 1957 Kor.Operations.Business/LedgerSql.cs
- 1866 Kor.Operations.Business/PnlMonths.cs
- 3847 Kor.Operations.Business/PrSummaryPeriod.cs
- 10235 Kor.Operations.Business/RecentBilledService.cs
- 13260 Kor.Operations.Business/UtilizationService.cs
- deleted Kor.Operations.Business/WipFinancialsService.cs
- 5069 Kor.Operations.Core/Fx/BankOfCanadaValet.cs
- 8972 Kor.Operations.Data/SqlFinancialPortfolioSnapshotStore.cs
- 18300 Kor.Operations.FileSync.Service.Tests/FxDailyRatesTests.cs
- 9640 Kor.Operations.FileSync.Service/Jobs/FxDailyRates/FxDailyRatesFetcher.cs
- 1785 Kor.Operations.FileSync.Service/Jobs/FxDailyRates/FxDailyRatesJob.cs
- 7655 Kor.Operations.FileSync.Service/Jobs/FxDailyRates/FxDailyRatesRunner.cs
- 6921 Kor.Operations.FileSync.Service/Program.cs
- 3186 Kor.Operations.FileSync.Service/Scheduling/FileSyncSchedulingCatalog.cs
- 4436 Kor.Operations.FileSync.Service/Scheduling/QuartzInstaller.cs
- 3039 Kor.Operations.Mcp.Tests/Tools/CashAndArAnswerTests.cs
- 11088 Kor.Operations.Mcp.Tests/Tools/PnLToolAnswerTests.cs
- 7057 Kor.Operations.Mcp/Tools/ArTool.cs
- 7327 Kor.Operations.Mcp/Tools/AtRiskProjectsTool.cs
- 5638 Kor.Operations.Mcp/Tools/BacklogTool.cs
- 9274 Kor.Operations.Mcp/Tools/BilledPnLTool.cs
- 7527 Kor.Operations.Mcp/Tools/CashTool.cs
- 4326 Kor.Operations.Mcp/Tools/EarnedVsInvoicedTool.cs
- 4774 Kor.Operations.Mcp/Tools/FirmHealthTool.cs
- 13567 Kor.Operations.Mcp/Tools/GlPnLTool.cs
- 3220 Kor.Operations.Mcp/Tools/PnLToolRules.cs
- 8359 Kor.Operations.Mcp/Tools/ProjectDetailTool.cs
- 6525 Kor.Operations.Mcp/Tools/ProjectYoYTrendTool.cs
- 5402 Kor.Operations.Mcp/Tools/RevenueTimelineTool.cs
- 4487 Kor.Operations.Mcp/Tools/UtilizationTool.cs
- 2317 Kor.Operations.Mcp/Tools/WipTool.cs
- 1144 db/KorTransmittals/016_McpReadsEmployeeIdentityLinks.sql
- 8860 db/KorTransmittals/017_FxRates.sql
- 9082 docs/codex/CODEX-FINANCIALS-R3-H.md
- 10129 docs/codex/CODEX-FINANCIALS-R3-I.md
- 12681 docs/codex/CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-LEDGER-1.md
- 59510 docs/codex/CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-RESPONSE-1.md
- 50498 docs/codex/CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-LEDGER.md
