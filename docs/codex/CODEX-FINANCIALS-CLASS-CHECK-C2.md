# Financials class check C2: each metric has one definition, shared by the screen and the KPI Dictionary

Worker fin-c2 for the Operations lead (e5a06044), board row 10469 (parent 10464). Brief:
`C:\VIsual Studio Projects\Framework\lanes\2026-12-21\BRIEF-FIN-CLASS-C2-ONE-DEFINITION.md`; common rules `_fin-class-common.txt`.
New code: this worktree, branch fin-class-c2 at ac2c6e1e. Old code: `Operations-fin-c2-old` at 8961314d.

## Progress (one line per step; times read off `date`)

- 10:46 start. Read brief, common rules, RESPONSE rows D17 D18 D20 D22 D24 D74 D77 D86 D87 D92 D95 D96, the ledger rows for each (LEDGER, W1-W4). 0 of 2 parts done; about 110 min to done.
- 10:54 wrote ClassChecks/OneDefinitionPerMetricTests.cs (7 checks, 1 skipped for D18); first build and run next. About 80 min to done.
- 10:59 first run on new: 7 of 9 green, 1 skipped (D18); copy detector found 33 names (record members, converters, interface members among them), literal-tooltip check 11 columns of 416. Tightened the detector, classified 25 names, listed the 11 columns. About 55 min to done.
- 11:00 GREEN on new: 9 of 9, 1 skipped (D18). Next: the same file on the old code. About 40 min to done.
- 11:03 RED on old (8961314d): 6 of 9 fail, naming D96, D74, D77, D22, D87, D20 (lines in RED below); file deleted from the old worktree, git status clean. Next: new-code rerun and the Financials fast filter. About 25 min to done.
- 11:03 GREEN on new after the old-code adapter (reflection to the detail view model): FullyQualifiedName~Financials&Speed!=Slow 375 of 375 passed, 1 skipped (D18); the test dll (bin/Debug) is newer than the source (11:02:41). About 10 min to done (ledger, commit).

## The check

`Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/ClassChecks/OneDefinitionPerMetricTests.cs`, 10 cases (9 run, 1 skipped).

What it compares (each runs production code unless marked "source"):

| Part | Case | Members, how enumerated | Finding it carries |
|---|---|---|---|
| a | EveryMetricKeyAScreenNames_ResolvesInTheDictionary | 172 key references: 119 `FinancialMetricTooltip Key=` in every app XAML + 53 prefixed key literals in app C# (prefixes = the dictionary's own, used 3+ times), all through `TryGetTooltipText`; 201 definitions | (no Codex finding; keeps a renamed key from falling back to literal text, e.g. MetricDetailVm's title-to-key switch) |
| a | NoTwoDefinitionsShareADisplayName_BeyondTheKnownList | all 201 definitions grouped by display name; 8 shared names are a known list | D95 |
| a | NoGridColumnNamedByTheDictionary_CarriesItsOwnTooltipText | 416 DataGrid columns in every Financials / PMTools XAML; 11 known (5 metrics, 6 identity fields) | D96 class (two texts) |
| a | TheBudgetSourceTooltipAndTheDictionary_NameExactlyTheSourcesTheOverviewWrites | the sources `FinancialsService` writes (source: it needs Deltek), against the Budget Src tooltip and the HoursBudgeted entry | D96 |
| b | EverySummaryGridColumn_ShowsTheSameFigureInTheDetail (PM, DM) | every DataGridTextColumn of the PM and DM summary grids, from the XAML (10 each), bound value through its StringFormat vs the detail panel's figure from `SetPmSummaryDetail`; a new column fails until mapped | D20 |
| b | ThePartnerHeaderStreak_IsTheProjectStreak_ForEveryPatternOfSixMonths | all 63 non-empty patterns of six months, header vs project streak | D74 |
| b | TheDetailBadge_AndItsRiskDrivers_AgreeOverASweep | 96 projects (6 eng x 4 draft x 4 billing): a non-High badge or Overbilled must list a driver | D87 |
| b | EveryMethodDeclaredInTwoMetricTypes_CallsOneSharedRule_OrSaysWhyItDiffers | reflection over every type in Kor.Operations.Financials* / Kor.Operations.PMTools* (App and Business assemblies): 25 method names (IL >= 120 bytes; records' generated members, interface members, overrides, event handlers left out) declared in 2+ types, each classified; 2 shared rules checked in the IL at any size (4 members) | D77, D22 |
| b | TheAnalyticsBudget_CallsTheOverviewsBudgetMethod | SKIPPED "D18 - lead builds Ian's ruling 21 Dec": ProjectAnalyticsService must call FinancialsService.CalcBudget (or the lead renames the rule in this case) | D18 |

Pairs found, and how: D20 grid vs detail (the XAML columns vs `SetPmSummaryDetail`), D74 header vs project streak (`PartnerFinancialsViewModel`), D87 badge vs drivers (`ProjectFinancialDetailVm`), D77 GL vs Billed executive columns and D22 PM vs DM builder (the reflection walk above; it also found the copies under NEW INSTANCES), D18 Overview vs Analytics budget (read: `FinancialsService.CalcBudget` vs the inline formula in `ProjectAnalyticsService` ~L201 and `ApplyPeerBudgetEstimates`).
NOT COVERED, named: D17 (Overview vs Analytics unposted basis: both halves are Deltek SQL, no offline path; the live comparison is in the lead's ledger), D86 (the Overview's hourly rule is SQL, `LoadHourlyRevenueSync`; ProjectDetailAuditFixesTests D86 holds the detail half), D24 and D92 (text vs rule: their own tests in AnalyticsAuditW2Tests and FinancialsSharedAuditFixesTests, not enumerated here).

Does NOT compare: what a description says against the code beyond the budget sources; literal tooltips on columns whose header is not a dictionary display name; template columns of the PM / DM grids; WPF rendering.
Same-class faults it would NOT catch: a tooltip or detail that restates a metric under another name in its own words (the PM grid's "Billed" tooltip still says "Weighted % of fee billed" while the detail says unposted invoices are in it); an inline copy of a formula inside a larger method (D18's Analytics budget is inline in a SQL reader loop, so the copy detector cannot see it by name); two copies under different method names.

Old-code adapter: none beyond one thing, in the same file on both: the project detail view model is reached by reflection (internal on the new code, private on 8961314d).

## RED on old (8961314d), 11:03, 6 of 9 failed, 1 skipped

    D96: Budget Src tooltip does not name 'Target Rate'; HoursBudgeted entry does not name 'Target Rate'; ... Budget Src tooltip offers a Deltek-entered budget, which FinancialsService never writes (sources: Target Rate, Peers, Formula); ...
    D74 class, 42 of 63 month patterns: months 1,3: header 2 mo, project 1 mo; ...
    D77 / D22 class, 25 method names declared in two metric types, 4 shared-rule members: BilledFinancialsPresenter.ComputeExecutiveColumns does not call the shared rule GlProfitLossService.ExecutiveWindow: a second copy of ComputeExecutiveColumns (BilledFinancialsPresenter, GlProfitLossService); ... DmPerformanceService.Build does not call the shared rule PmPerformanceService.BuildBy: a second copy of Build (DmPerformanceService, PmPerformanceService); ...
    D87 class, 20 of 96 projects: eng 0/100 draft 50/100 billed 0+0/100: badge At Risk, no driver listed; ...
    D20 class, PM grid vs detail (10 columns): 'Billed' shows 60%, the detail's '% Billed' shows 40%
    D20 class, DM grid vs detail (10 columns): 'Billed' shows 60%, the detail's '% Billed' shows 40%

Passed on old: key resolution, shared display names (the same 8 on old and new), literal tooltips (the same 11 lists green on old).

## GREEN on new (ac2c6e1e + this file)

11:00 class alone: 9 of 9 passed, 1 skipped (D18). 11:03 FullyQualifiedName~Financials&Speed!=Slow: 375 of 375 passed, 1 skipped.

## NEW INSTANCES (not fixed: the lead, row 10464). Each sits in a known list the test asserts on, so a fix fails it until the entry is removed.

1. Dictionary names shared by two definitions (D95's remainder, the lookup refuses them but the dictionary shows both): "% Billed" (PercentBilled / Hist_PctBilled), "AR Outstanding", "Backlog", "Billable %", "Delivery Risk", "Fee", "Inspection Hours", "Project Manager". Test: NoTwoDefinitionsShareADisplayName_BeyondTheKnownList, KnownSharedDisplayNames. 8 names, one instance.
2. Literal tooltips on columns the dictionary names (two texts for one metric): FinancialsWindow.xaml "% Billed" (PercentBilledWithUnposted; dictionary PercentBilled), "Total Fee" (FinancialsWindow.xaml:980, :1415, :2161, each its own copy of the text; :1415 binds `Fee`, which UtilizationRow fills with TotalFee, so not a wrong figure), "Remaining Drafting Hours" (PmTools_DraftRemaining), "Remaining Engineering Hours" (PmTools_EngRemaining); HistoricalAnalyticsWindow.xaml "Total Fee" (Hist_PM_TotalFee). 5 metric columns; 6 identity-field columns allowed. Test: KnownLiteralTooltipsOnDictionaryColumns.
3. UtilizationRow.FromProject and DraftUtilizationRow.FromProject (Kor.Operations.App/Financials, ~L33 each) each hold the 'At risk' rule (remaining < 15% of budget, literal 0.15) and the confidence mapping. Test: Classified["FromProject"].
4. The utilization scope filter twice: MatchesUtilizationFilters (FinancialsViewModel.cs:1042, PmToolsViewModel.cs:838) and BuildUtilizationPmOptions (FinancialsViewModel.cs:1069, PmToolsViewModel.cs:666). Test: Classified.
5. The Billed and GL P&L presenters are parallel copies, 11 methods (diff -w lines differing, 21 Dec): AppendTrendBlock 0 (identical), RenderLabelGrid 6, MakeLineItemColumn 6, BuildSparklinePoints 11, MakeNumericTemplateColumn 11, BuildExportSnapshot 22, ExportToExcel 24, BindGrid 32, RenderBarsBehindLine 34, RenderRevExpTrend 35, ApplySummary 52 - the place D77 lived. Test: Classified.
6. Not figures, copied: BuildEmployeeDisplay identical in ArFinancialsService / BacklogService / WipFinancialsService; PeriodColumnHeader identical in BilledFinancialsService / GlProfitLossService. Test: Classified.

K = 6 (5 of them bear on a figure or its text).

## Searches made before writing (rule 6)

- Tests already doing part of this, read: Financials/MetricDefinitions/*.cs (6 files; ToolDefinitionDriftTests compares the dictionary with MCP tool sources, not screens), FinancialsSharedAuditFixesTests (D92/D95/D96), AnalyticsAuditW2Tests (D20/D22/D24), PartnerFinancialsAuditFixesTests (D74), ProjectDetailAuditFixesTests (D86/D87), PnlAuditW4Tests (D77). Their point fixtures are extended here into enumerations; nothing copied.
- Helpers: `XamlStaticResourceOrderTests.GetRepoRoot()` used (internal on old and new); grep for an IL call reader in the test project (`GetILAsByteArray`, `ResolveMethod`): none, so the reader is new and lives only in this file.
- Key references: grep of `FinancialMetricTooltip` over Kor.Operations.App XAML (10 files, 119 uses, all `Key=`), `TryGetTooltipText` / `CreateHeaderWithInfo` / quoted key literals in C# (MetricDetailVm.ResolveDefinitionAndQuery, GlProfitLossPresenter).
- Budget sources: grep `BudgetSource\s*=` over App, Business, Mcp: one writer, FinancialsService.cs:500 (old :479).
- No production file edited; no guard refused a step.

DONE 2026-12-21 11:04 (date read): check OneDefinitionPerMetricTests (one metric, one definition); members: 172 of 172 screen keys resolve (of 201 definitions), 201 definitions by display name (8 shared, known), 416 grid columns (11 known literal tooltips), 10 of 10 PM and 10 of 10 DM grid columns vs detail, 63 of 63 streak patterns, 96 of 96 badge/driver projects, 25 of 25 method names declared in two metric types classified (2 shared rules, 4 members in the IL), D18 skipped; red on old 8961314d: 6 of 9 fail naming D96, D74, D77, D22, D87, D20; green on new 9 of 9 (1 skipped, D18), Financials&Speed!=Slow 375 of 375 (1 skipped); new instances K=6 (listed above, row 10464); commits 02239214 and this ledger commit.
