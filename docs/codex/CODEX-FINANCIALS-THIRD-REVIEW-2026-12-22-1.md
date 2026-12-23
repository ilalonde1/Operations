# CODEX - Financials third review, PART 1 of 3 (22 Dec 2026)

Read the whole brief first: the file docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22.md beside this one (the brief and this part are read from this folder; the CODE and the documents they review are pinned to the commit the brief calls FIXED and are read only with git show / git grep / git diff, as the brief says). Do exactly what it says for PART 1 only. Read-only. Write only docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22-RESPONSE-1.md, five sections as the brief's Output says, "Not checked" last.

Your area: Executive Summary and the P&L (Billed and Posted, the shared presenter PnlPresenterParts.cs, the drills), Cash, AR, Revenue, Backlog, firm health, the utilization services; the US dollar rate rule (FxRates, FxYearSplit, FxRateStore, 017_FxRates.sql, the FileSync job, BankOfCanadaValet); the assumptions file FinancialCaveats.cs; the MCP Financials tools other than the people tools; the records RESPONSE-1, LEDGER-1, R3-H, R3-I and the 20 Dec ledger.

Your tasks: 0 (your share of the 81 left over: 24: D55 to D70, D75, D77 to D81, D83 and D84, which is every finding of your second review's part 1 except D76 and D82), 1, 2 and 4 for your area. Task 3: write "task 3: part 2".

## What this part asks you to read (measured at the first pin, with git ls-tree -r -l)
116 of the 289 changed files in scope are yours: 1673949 bytes (4 of the 116 were deleted and have no bytes: read their removal in the diff).
Total asked: 1673949 bytes. The second review's smallest measured part was 1,882,296 bytes (the brief says how that was measured). Not counted: the brief and this file, and docs/codex/CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-RESPONSE.md, which did not change (read only the findings of your share in it). Anything else you open is extra: name it in your response.

Bytes, then path:

- 3479 Kor.Operations.App/Financials/ArWording.cs
- 33690 Kor.Operations.App/Financials/BilledFinancialsPresenter.cs
- 1225 Kor.Operations.App/Financials/BoolToActualLabelConverter.cs
- 28540 Kor.Operations.App/Financials/ExecutiveSummaryDeltekLoader.cs
- 90234 Kor.Operations.App/Financials/ExecutiveSummaryService.cs
- 23392 Kor.Operations.App/Financials/ExecutiveSummaryView.xaml
- 5584 Kor.Operations.App/Financials/ExecutiveSummaryView.xaml.cs
- 29893 Kor.Operations.App/Financials/ExecutiveSummaryViewModel.cs
- 3098 Kor.Operations.App/Financials/FinancialPostingPeriodLabels.cs
- 28392 Kor.Operations.App/Financials/GlProfitLossPresenter.cs
- 33373 Kor.Operations.App/Financials/GlProfitLossView.xaml
- 44560 Kor.Operations.App/Financials/GlProfitLossView.xaml.cs
- 5776 Kor.Operations.App/Financials/Loaders/GlPnlT12moLoader.cs
- 24780 Kor.Operations.App/Financials/Loaders/RevenueLoader.cs
- 3263 Kor.Operations.App/Financials/MetricDefinitions/Definitions.Alerts.cs
- 8563 Kor.Operations.App/Financials/MetricDefinitions/Definitions.BilledPnL.cs
- 21672 Kor.Operations.App/Financials/MetricDefinitions/Definitions.Executive.cs
- 16083 Kor.Operations.App/Financials/MetricDefinitions/Definitions.GlPnL.cs
- 49036 Kor.Operations.App/Financials/MetricDetailVm.cs
- 89243 Kor.Operations.App/Financials/MetricDetailWindow.xaml
- 7513 Kor.Operations.App/Financials/MetricDetailWindow.xaml.cs
- 39015 Kor.Operations.App/Financials/PnlPresenterParts.cs
- 1711 Kor.Operations.App/Financials/PortfolioHealthCounts.cs
- 2638 Kor.Operations.App/Financials/PortfolioTrendPoint.cs
- 1690 Kor.Operations.App/Financials/RowViewModels/TrendPayerRowVm.cs
- 1228 Kor.Operations.App/Financials/RowViewModels/UtilizationRowVm.cs
- deleted Kor.Operations.App/Financials/RowViewModels/WipUnbilledRowVm.cs
- 1647 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/ArRunningBalanceTests.cs
- 15537 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/AssumptionsNotConfirmedTests.cs
- 1180 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/BilledDrillCurrencyTests.cs
- 5602 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/CashPeriodLiveTests.cs
- 32898 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/CodexDataQuestionsLiveTests.cs
- 3236 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/AlertPathParityTests.cs
- deleted Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/AlignedFlagTests.cs
- 1653 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/EmptyScopeTests.cs
- 16647 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/ExecutiveAuditW4Tests.cs
- 9146 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/ExecutiveSecondReviewTests.cs
- 8099 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/Integration/LoaderIntegrationTests.cs
- 2744 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/PostingLagTierTests.cs
- 7387 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/ReconciliationTests.cs
- 1587 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/ScopeKindTests.cs
- 4078 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/SyntheticDeltekData.cs
- 2133 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Executive/ThresholdParityTests.cs
- 690 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FixedFxRatesSource.cs
- 12928 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FourthReviewFixesTests.cs
- 12586 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FxEverywhereTests.cs
- 17654 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FxRatesTests.cs
- 9855 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FxReviewFindingsTests.cs
- 6008 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FxSecondReviewTests.cs
- 10665 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FxYearSplitTests.cs
- 4686 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/LastPassWordsTests.cs
- 18898 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/LedgerClosingTests.cs
- 7032 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/LeftoversGlMonthTests.cs
- 6113 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/LeftoversRereadAndScopeTests.cs
- 8972 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/NoEarnedButUnbilledFigureTests.cs
- 7553 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/PnlAuditW4Tests.cs
- 15282 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/PnlLabelsAndDrillsTests.cs
- 37688 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/PnlPresenterDifferentialTests.cs
- 9417 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/RateRuleEverywhereTests.cs
- 4116 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/RateRuleLastPlacesTests.cs
- 8941 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Round2AccountantA3Tests.cs
- 25237 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Round2AccountantTests.cs
- 34801 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Round3WordsTests.cs
- 49429 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/SecondReviewFixesTests.cs
- deleted Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/WipFinancialsSignConventionTests.cs
- 7302 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/WordingLeftovers22DecTests.cs
- 29935 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/WordsAndLabelsRow10571Tests.cs
- 25038 Kor.Operations.Business/ArFinancialsService.cs
- 11218 Kor.Operations.Business/BacklogService.cs
- 48103 Kor.Operations.Business/BilledFinancialsService.cs
- 7600 Kor.Operations.Business/BillingSql.cs
- 32577 Kor.Operations.Business/CashFinancialsService.cs
- 15316 Kor.Operations.Business/FinancialCaveats.cs
- 12914 Kor.Operations.Business/FirmHealthService.cs
- 5538 Kor.Operations.Business/FxRateStore.cs
- 24800 Kor.Operations.Business/FxRates.cs
- 4890 Kor.Operations.Business/FxYearSplit.cs
- 76128 Kor.Operations.Business/GlProfitLossService.cs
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
- 7434 Kor.Operations.Mcp/Tools/CashTool.cs
- 4326 Kor.Operations.Mcp/Tools/EarnedVsInvoicedTool.cs
- 4774 Kor.Operations.Mcp/Tools/FirmHealthTool.cs
- 13567 Kor.Operations.Mcp/Tools/GlPnLTool.cs
- 3220 Kor.Operations.Mcp/Tools/PnLToolRules.cs
- 8359 Kor.Operations.Mcp/Tools/ProjectDetailTool.cs
- 6525 Kor.Operations.Mcp/Tools/ProjectYoYTrendTool.cs
- 5329 Kor.Operations.Mcp/Tools/RevenueTimelineTool.cs
- 4487 Kor.Operations.Mcp/Tools/UtilizationTool.cs
- 2317 Kor.Operations.Mcp/Tools/WipTool.cs
- 1144 db/KorTransmittals/016_McpReadsEmployeeIdentityLinks.sql
- 8860 db/KorTransmittals/017_FxRates.sql
- 9082 docs/codex/CODEX-FINANCIALS-R3-H.md
- 10129 docs/codex/CODEX-FINANCIALS-R3-I.md
- 12681 docs/codex/CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-LEDGER-1.md
- 59510 docs/codex/CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-RESPONSE-1.md
- 50498 docs/codex/CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-LEDGER.md
