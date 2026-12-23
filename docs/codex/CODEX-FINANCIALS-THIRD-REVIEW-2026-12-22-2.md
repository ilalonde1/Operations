# CODEX - Financials third review, PART 2 of 3 (22 Dec 2026)

Read the whole brief first: the file docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22.md beside this one (the brief and this part are read from this folder; the CODE and the documents they review are pinned to the commit the brief calls FIXED and are read only with git show / git grep / git diff, as the brief says). Do exactly what it says for PART 2 only. Read-only. Write only docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22-RESPONSE-2.md, five sections as the brief's Output says, "Not checked" last.

Your area: the Financials Overview, Clients, Revenue Forecast, the project page, the KPI Dictionary definitions of those screens, D06 (labour codes); the proof: the two documents and the comparison's code in Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof; the records RESPONSE-2, LEDGER-2 and R3-J.

Your tasks: 0 (your share of the 81 left over: 27: the 23 you called PARTLY and D06 to D09 in your second review's part 2; D46 to D49 and D51 to D53 are Collections, so PAUSED may apply as the brief says), 1, 2 and 4 for your area. Task 3 (the proof's claims) is yours alone.

## What this part asks you to read (measured at the pin, with git ls-tree -r -l)
79 of the 307 changed files in scope are yours: 1811961 bytes (0 of the 79 were deleted and have no bytes: read their removal in the diff).
4 of the 79 changed first after 2fbbc96a (board row 10707): Kor.Operations.App/Financials/FinancialMetricDictionaryWindow.xaml (the KPI Dictionary window, with the closed "Technical detail" part) and 3 files that are new in the last 3 commits, in the DeltekProof folder: Settlement.cs (9,902 bytes, the settling rules), SettlementTests.cs (21,504) and GlTiesTests.cs (3,951).
25 of the 79 changed after 2d6be56b, a commit this brief named before (the second look's wording and format fixes and the last fixes of 23 Dec, row 10707); 3 of the 25 are the new files above. 17 of the 25 changed in the 8 commits after 892d6389. 15 of the 17 changed in the 4 commits after 5d680377. One of the 15 changed in 43a4345a alone, DeltekProof/ProofRegistry.cs (a new may-be-empty case). The other 14 changed in the last 3 commits, after 43a4345a (the proof and the release gate: the brief's task 3 says what to check): the 3 new files; in the same folder AppFigures.cs, AppFigures.Prove2.cs, DeltekProofLiveTests.cs, DeltekProofResult.cs, Independent.Prove2.cs, Independent.Prove3.cs, ProofRegistryTests.cs, Prove1Raw.cs, RawDeltek.cs and proof-groups.txt; and docs/KOR-Financials-Deltek-Proof-2026-12-21.md, the proof document, whose new section "How the release check reads a Deltek that is in use" is a claim to check. The other 2 of the 17: Kor.Operations.App/Financials/FinancialsWindow.xaml (the Clients detail card scrolls at laptop height) and DeltekProof/Independent.Fx.cs, where the proof's own side now states case g of the rate rule (an amount of no year): the brief's tasks 1 and 3 say what to check. Three of the 25 are the proof's independent side, Independent.Prove1.cs, .Prove2.cs and .Prove3.cs: the brief's task 1 says what changed in them and what to check for task 3. One more is Kor.Operations.App/Financials/FinancialsWindow.xaml.cs, where a workbook now writes a dash for no budget and for no fee.
One extra is asked of you for task 3, not on this list and not counted: Kor.Operations.Framework.Cli/Program.ReleaseGate.cs (37,000 bytes at the pin), the release gate. It is out of scope by the brief's reasons (a development tool) and the last 3 commits changed it. Read its change with `git diff 43a4345a <FIXED> -- Kor.Operations.Framework.Cli/Program.ReleaseGate.cs`, and at the pin `JudgeSettlement` and what it calls. Whole, it would take this part 32,940 bytes past the limit.
5 test files that were on this list are now on part 1's, to make room for the 3 new files (none of the 5 changed after 2fbbc96a): FinancialCalculationTests.cs, Financials/ClientJobsAndGlTableTests.cs, Financials/FinancialsSharedAuditFixesTests.cs, Financials/MetricDefinitions/MetricDefinitionsAiContextTests.cs and Financials/MetricDefinitions/ToolDefinitionDriftTests.cs, 41,308 bytes together. If a finding of yours needs one, read it and count it as extra.
You also read two files on part 1's list: docs/codex/CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-LEDGER.md (50,498 bytes; only the rows of your findings) and Kor.Operations.Business/FinancialCaveats.cs (15,777 bytes; for task 4).
Total asked: 1878236 bytes (1811961 and the two files above, measured again at the pin and unchanged), which leaves 4,060 under the limit. The second review's smallest measured part was 1,882,296 bytes (the brief says how that was measured). Not counted: the brief and this file, and docs/codex/CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-RESPONSE.md, which did not change (read only the findings of your share in it). Anything else you open is extra: name it in your response.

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
- 4504 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/AddedCasesOfflineTests.cs
- 3216 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/AnalyticsTablesProofOfflineTests.cs
- 9746 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/AppFigures.Details.cs
- 18245 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/AppFigures.Prove1.cs
- 44435 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/AppFigures.Prove2.cs
- 9720 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/AppFigures.Prove3.cs
- 1650 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/AppFigures.TableRates.cs
- 3242 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/AppFigures.Tables.cs
- 52420 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/AppFigures.cs
- 8209 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/DalerDeckTests.cs
- 22401 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/DeltekProofLiveTests.cs
- 14303 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/DeltekProofResult.cs
- 5500 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/FxBeforeAfterReport.cs
- 3951 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/GlTiesTests.cs
- 11686 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Details.cs
- 11490 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Fx.cs
- 43114 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Money.cs
- 21447 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.People.cs
- 45520 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Prove1.cs
- 49336 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Prove2.cs
- 10942 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Prove3.cs
- 18891 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Quality.cs
- 2022 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.TableRates.cs
- 5825 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Tables.cs
- 30894 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.cs
- 29154 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/ProofRegistry.cs
- 17246 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/ProofRegistryTests.cs
- 4544 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Prove1OfflineTests.cs
- 2373 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Prove1Raw.cs
- 6667 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Prove2Raw.cs
- 10171 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Prove3OfflineTests.cs
- 5843 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/R2LeavingDateProbeTests.cs
- 3690 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/RatesBeforeAfterReport.cs
- 14499 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/RawDeltek.cs
- 1764 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Round3ProofSideTests.cs
- 2053 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/ScreenFigureReasons.cs
- 9902 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Settlement.cs
- 21504 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/SettlementTests.cs
- 43465 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/proof-groups.txt
- 16272 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProofFixesTests.cs
- 1963 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FinancialAsOfLabelTests.cs
- 4717 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FinancialsForecastAuditFixesTests.cs
- 6660 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FinancialsLaborCodeAuditFixesTests.cs
- 15816 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FinancialsR3OverviewTests.cs
- 12115 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/FinancialsWindowRenderTests.cs
- 3579 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/MetricDefinitions/PmToolsMethodologyKeysTests.cs
- 13428 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/OverviewBarAndAnalyticsNameTests.cs
- 5165 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/ProjectDetailAuditFixesTests.cs
- 10085 Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/ProjectFinancialDetailWindowRenderTests.cs
- 12070 Kor.Operations.App/Services/FirmContextProvider.cs
- 346 Kor.Operations.Business/DeliveryConfidenceLevel.cs
- 6671 Kor.Operations.Business/JobCostSql.cs
- 7607 Kor.Operations.Business/SharedOptions.cs
- 114890 docs/KOR-Financials-Deltek-Proof-2026-12-21.md
- 121041 docs/KOR-Financials-Secondary-Figures-One-By-One-2026-12-22.md
- 10437 docs/codex/CODEX-FINANCIALS-R3-J.md
- 13561 docs/codex/CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-LEDGER-2.md
- 57584 docs/codex/CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-RESPONSE-2.md
