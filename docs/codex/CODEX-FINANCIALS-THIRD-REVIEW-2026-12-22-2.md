# CODEX - Financials third review, PART 2 of 3 (22 Dec 2026)

Read the whole brief first: the file docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22.md beside this one (the brief and this part are read from this folder; the CODE and the documents they review are pinned to the commit the brief calls FIXED and are read only with git show / git grep / git diff, as the brief says). Do exactly what it says for PART 2 only. Read-only. Write only docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22-RESPONSE-2.md, five sections as the brief's Output says, "Not checked" last.

Your area: the Financials Overview, Clients, Revenue Forecast, the project page, the KPI Dictionary definitions of those screens, D06 (labour codes); the proof: the two documents and the comparison's code in Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof; the records RESPONSE-2, LEDGER-2 and R3-J.

Your tasks: 0 (your share of the 81 left over: 27: the 23 you called PARTLY and D06 to D09 in your second review's part 2; D46 to D49 and D51 to D53 are Collections, so PAUSED may apply as the brief says), 1, 2 and 4 for your area. Task 3 (the proof's claims) is yours alone.

## What this part asks you to read (measured at the pin, with git ls-tree -r -l)
81 of the 304 changed files in scope are yours: 1801979 bytes (0 of the 81 were deleted and have no bytes: read their removal in the diff).
1 of the 81 changed first after 2fbbc96a (board row 10707): Kor.Operations.App/Financials/FinancialMetricDictionaryWindow.xaml (the KPI Dictionary window, with the closed "Technical detail" part).
16 of the 81 changed after 2d6be56b, a commit this brief named before (the second look's wording and format fixes and the last fixes of 23 Dec, row 10707); none is new on this list since then. 6 of the 16 changed in the 5 commits after 892d6389. 4 of the 6 are the last commit's, test code of the proof only: DeltekProof/DeltekProofLiveTests.cs, ProofRegistry.cs, ProofRegistryTests.cs and Prove1Raw.cs (a new may-be-empty case and a second read of the saved grades: the brief's task 3 says what to check). The other 2: Kor.Operations.App/Financials/FinancialsWindow.xaml (the Clients detail card scrolls at laptop height) and DeltekProof/Independent.Fx.cs, where the proof's own side now states case g of the rate rule (an amount of no year): the brief's tasks 1 and 3 say what to check. Three of the 16 are the proof's independent side, Independent.Prove1.cs, .Prove2.cs and .Prove3.cs: the brief's task 1 says what changed in them and what to check for task 3. One more is Kor.Operations.App/Financials/FinancialsWindow.xaml.cs, where a workbook now writes a dash for no budget and for no fee.
You also read two files on part 1's list: docs/codex/CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-LEDGER.md (50,498 bytes; only the rows of your findings) and Kor.Operations.Business/FinancialCaveats.cs (15,777 bytes; for task 4).
Total asked: 1868254 bytes (1801979 and the two files above, measured again at the pin and unchanged). The second review's smallest measured part was 1,882,296 bytes (the brief says how that was measured). Not counted: the brief and this file, and docs/codex/CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-RESPONSE.md, which did not change (read only the findings of your share in it). Anything else you open is extra: name it in your response.

Bytes, then path:

- 7261 Kor.Operations.App/Financials/DeliveryConfidenceCalculator.cs
- 9237 Kor.Operations.App/Financials/DeltekSchemaValidator.cs
- 4600 Kor.Operations.App/Financials/DraftUtilizationRow.cs
- 15018 Kor.Operations.App/Financials/FinancialMetricDefinitions.cs
- 8746 Kor.Operations.App/Financials/FinancialMetricDictionaryWindow.xaml
- 12438 Kor.Operations.App/Financials/FinancialsHeadlineCalculator.cs
- 145118 Kor.Operations.App/Financials/FinancialsService.cs
- 78739 Kor.Operations.App/Financials/FinancialsViewModel.cs
- 225185 Kor.Operations.App/Financials/FinancialsWindow.xaml
- 25479 Kor.Operations.App/Financials/FinancialsWindow.xaml.cs
- 6231 Kor.Operations.App/Financials/HotlistToggle.cs
- 5208 Kor.Operations.App/Financials/JobActivity.cs
- 15662 Kor.Operations.App/Financials/MetricDefinitions/Definitions.BillingManager.cs
- 26867 Kor.Operations.App/Financials/MetricDefinitions/Definitions.Core.cs
- 10689 Kor.Operations.App/Financials/MetricDefinitions/Definitions.Portfolio.cs
- 67428 Kor.Operations.App/Financials/ProjectFinancialDetailWindow.xaml
- 59876 Kor.Operations.App/Financials/ProjectFinancialDetailWindow.xaml.cs
- 9230 Kor.Operations.App/Financials/UtilizationRow.cs
- 6459 Kor.Operations.App/Financials/WatchlistSyncClient.cs
- 6509 Kor.Operations.App/GridHeadingTooltip.cs
- 6390 Kor.Operations.App/Kor.Transmittals.App.Tests/DeliveryConfidenceCalculatorTests.cs
- 11382 Kor.Operations.App/Kor.Transmittals.App.Tests/FinancialCalculationTests.cs
- 6988 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/ClientJobsAndGlTableTests.cs
- 4504 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/AddedCasesOfflineTests.cs
- 3216 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/AnalyticsTablesProofOfflineTests.cs
- 9746 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/AppFigures.Details.cs
- 18245 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/AppFigures.Prove1.cs
- 43878 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/AppFigures.Prove2.cs
- 9720 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/AppFigures.Prove3.cs
- 1650 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/AppFigures.TableRates.cs
- 3242 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/AppFigures.Tables.cs
- 48569 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/AppFigures.cs
- 8209 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/DalerDeckTests.cs
- 16747 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/DeltekProofLiveTests.cs
- 10994 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/DeltekProofResult.cs
- 5500 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/FxBeforeAfterReport.cs
- 11686 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Details.cs
- 11490 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Fx.cs
- 43114 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Money.cs
- 21447 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.People.cs
- 45520 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Prove1.cs
- 49141 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Prove2.cs
- 8972 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Prove3.cs
- 18891 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Quality.cs
- 2022 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.TableRates.cs
- 5825 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Tables.cs
- 30894 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.cs
- 29154 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/ProofRegistry.cs
- 19044 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/ProofRegistryTests.cs
- 4544 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Prove1OfflineTests.cs
- 3997 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Prove1Raw.cs
- 6667 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Prove2Raw.cs
- 10171 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Prove3OfflineTests.cs
- 5843 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/R2LeavingDateProbeTests.cs
- 3690 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/RatesBeforeAfterReport.cs
- 12474 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/RawDeltek.cs
- 1764 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Round3ProofSideTests.cs
- 2053 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/ScreenFigureReasons.cs
- 43394 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/proof-groups.txt
- 16272 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProofFixesTests.cs
- 1963 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FinancialAsOfLabelTests.cs
- 4717 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FinancialsForecastAuditFixesTests.cs
- 6660 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FinancialsLaborCodeAuditFixesTests.cs
- 15816 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FinancialsR3OverviewTests.cs
- 8456 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FinancialsSharedAuditFixesTests.cs
- 12115 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FinancialsWindowRenderTests.cs
- 6183 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/MetricDefinitions/MetricDefinitionsAiContextTests.cs
- 3579 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/MetricDefinitions/PmToolsMethodologyKeysTests.cs
- 8299 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/MetricDefinitions/ToolDefinitionDriftTests.cs
- 13428 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/OverviewBarAndAnalyticsNameTests.cs
- 5165 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/ProjectDetailAuditFixesTests.cs
- 10085 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/ProjectFinancialDetailWindowRenderTests.cs
- 12070 Kor.Operations.App/Services/FirmContextProvider.cs
- 346 Kor.Operations.Business/DeliveryConfidenceLevel.cs
- 6671 Kor.Operations.Business/JobCostSql.cs
- 7607 Kor.Operations.Business/SharedOptions.cs
- 113167 docs/KOR-Financials-Deltek-Proof-2026-12-21.md
- 121041 docs/KOR-Financials-Secondary-Figures-One-By-One-2026-12-22.md
- 10437 docs/codex/CODEX-FINANCIALS-R3-J.md
- 13561 docs/codex/CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-LEDGER-2.md
- 57584 docs/codex/CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-RESPONSE-2.md
