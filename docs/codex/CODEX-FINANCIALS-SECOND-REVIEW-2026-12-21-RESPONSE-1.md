# Financials second review · Part 1 · 21 December 2026

## 1. Every verdict

**Hold V42 for this area.** The new direct-labor query has an undeclared alias and one missing parameter (E3). Opening Both before Posted can reverse the GL sign (P1). A superseded initialization can place GL figures under Billed headings (P2). Failed AR still appears as real zero in detail and copy (E1). The blanket closure in the lead ledger at line 88 is unsafe.

**26 of 106 findings reviewed, 26 of 26 assigned.** Of these, **2 of 26 FIXED**, **23 of 26 PARTLY**, **1 of 26 NOT FIXED**. Three PARTLY verdicts are for evidence alone (D69, D75, D83). Their reported code paths appear corrected. Severities reflect release impact, including escalation of D57 and D84. D76's original decision is resolved in §4.

Compared `8961314d` (old) with `a9f54ef8` (fixed). The diff matches the handoff, 177 files, +13,937 / −3,173. Read relevant code, tests, XAML ranges or records in **76 of 177 changed files**, plus unchanged dependencies. This counts a file once even for a targeted read. One-based positions in `git diff --name-only 8961314d a9f54ef8` were 1–2, 4–5, 7–19, 21–23, 26, 31–33, 36–37, 40, 42–48, 50–53, 56, 63–66, 79, 93–94, 124–130, 132–137, 154, 158–165, 167–170, 173–176. Cross-area samples were for class checks or shared paths only.

All line references are at `a9f54ef8` unless marked old. Original evidence is in `docs/codex/CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-RESPONSE.md` lines 110–125 and 140–149. The corresponding `-LEDGER.md` lines 80,86 cover D55 and D75. **W4** is `-LEDGER-W4.md` lines 20–34 and 47–55 in finding order. **R2-G** is `docs/codex/CODEX-FINANCIALS-R2-G.md`.

**How to read the tests.** FIXED requires both correction of the original fault and an old-code assertion failure. **RED** predicts a behavioral failure from the isolated named test against old logic. **API** means a new helper, field or signature prevents the test compiling unchanged against old code. That alone earns no behavioral credit. **None** means no gate named. No tests were run and no red/green outcome is certified. The last column cites the individual test bodies, including where they test less than the claim.

| Citation | File key |
|---|---|
| `Kor.Operations.Business/` | A = ArFinancialsService.cs, B = BilledFinancialsService.cs, C = CashFinancialsService.cs, F = FirmHealthService.cs, G = GlProfitLossService.cs, U = UtilizationService.cs, W = WipFinancialsService.cs |
| `Kor.Operations.App/Financials/` | E = ExecutiveSummaryService.cs, L = ExecutiveSummaryDeltekLoader.cs, EV = ExecutiveSummaryViewModel.cs, FV = FinancialsViewModel.cs, R = Loaders/RevenueLoader.cs, GT = Loaders/GlPnlT12moLoader.cs |
| Same folder | M = MetricDetailVm.cs, MX = MetricDetailWindow.xaml, MC = MetricDetailWindow.xaml.cs, BP = BilledFinancialsPresenter.cs, GLP = GlProfitLossPresenter.cs, V = GlProfitLossView.xaml.cs, X = GlProfitLossView.xaml, Parts = PnlPresenterParts.cs. Definition and row files are in MetricDefinitions and RowViewModels. |
| Data and MCP | H = Kor.Operations.Data/SqlFinancialPortfolioSnapshotStore.cs, Tool = Kor.Operations.Mcp/Tools/BilledPnLTool.cs |
| `Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/` | T = Executive/ExecutiveAuditW4Tests.cs, P = PnlAuditW4Tests.cs. The golden files are in PnlPresenterGolden. TestSkips.cs is one folder above Financials. |
| Its `ClassChecks/` folder | C1 = DrillSumsToParentTests.cs, C2 = OneDefinitionPerMetricTests.cs, C3 = FailedReadClassTests.cs, C4R = OneRowPerKeyQueryRegistryTests.cs, C4L = OneRowPerKeyLiveTests.cs |

### Executive Summary and services · 16 of 16

| Finding and severity | Verdict and code evidence | Test against old code |
|---|---|---|
| D55 BLOCKER | PARTLY. L:211–220,263–282,296–310 and E:234–235,287–290,325,405,729,1273–1277 protect all five KPIs and the alert. The banner, trend rows, ratios and copy still assert zero on failure. See E1. | FailedReadIsUnavailableTests.cs:14–39 **API**. Old L:182–186,218–222 substituted Empty. C3:119–121 separately rejects a missing flag by reflection. |
| D56 MAJOR | PARTLY. R:67–84,119–156, L:223–235,252–261,303–307 and E:820–831,861–873,918–924 carry primary and secondary failures. BacklogService.cs:58–74,116–124 and RecentBilledService.cs:53–71 propagate failures. Breakdown loss can manufacture a credit-risk list. Cancellation still reaches the cache. See E1–E2. | T:26–48 **API**. Injects three flags. No failed lookup, partial query or cancellation path. |
| D57 BLOCKER | **NOT FIXED.** F:74–91,117–122,140–151 fixes the billed interval. The new labor command cannot execute, so even otherwise valid DSO is unavailable. See E3. | T:50–58 **API**. The date helper returns Dec 2025 through Nov 2026 for Dec 20. Neither SQL text nor parameters tested. |
| D58 MAJOR | PARTLY. U:54–74,81–89,105–128,143,162–194,214–217 bounds both queries to yesterday inclusive, avoids repeated employment rows, keeps blank and signed time. E:829–844 reports detail loss. Service and display still disagree on corrections. See E4. | T:61–67 **API**, date helper only. Old U:82,95,118,147,190 had a lower bound and dropped rows. |
| D59 MAJOR | PARTLY. E:237–280 fixes the displayed history, negative BCC and cash caption. C:489,507,515 and L:397 retain mixed-unit totals. See E5. | T:70–76 **RED**. Old E:207,223 gives 190 where the test expects 226 and hides −10 BCC. |
| D60 MAJOR | PARTLY. C:77–104,120–130,170–181,199–210 adds exact matching and tomorrow's cutoff. Exceptions are flagged, skipped money is not. See E5. | T:79–92 **API**. Old C:152,174 used the first prefix. No assertion on completeness or boundary times. |
| D61 MAJOR | PARTLY. A:374–399 buckets before grouping. E:1133–1139,1285–1294 uses aged amounts and names offsets. A project netting to zero still loses its aged dollars. Undated is dropped again downstream. See E6. | T:95–114 **RED** against old E:1037–1039,1178–1188. ArInvoicePhaseGroupingTests.cs:46–57 **RED**, old A:364–380 merged 70 and 30 into 100 aged. |
| D62 MAJOR | PARTLY. R:468–526,548–578 fills interior gaps and removes future-only points. E:1004–1008 checks empty scope. No closed point in a populated scope still becomes $0. Recent billing still skips months. See E7. | T:116–132 **API** for as-of date. Old R:436,485 used observed periods. T:133–138 **RED** on empty scope, old E:923–924. |
| D63 MAJOR | PARTLY. R:403–414, L:439–458, E:883–908,1037–1049 and MX:1328 address truncation, naming, basis text and billed-only rows. AR-only projects still vanish in two lists. The basis text vanishes on opening detail. See E1, E8. | T:140–152 **RED**, old E:814 omitted P002. Tests one of four problems. |
| D64 MAJOR | PARTLY. E:976–999 guards the headline. M:635–637 prioritizes some affected rows. M:263–287 and TrendPayerRowVm.cs:40–43 still show zero or negative exposure. See E8. | T:154–161 **RED** on status text, old E:856–858,911. |
| D65 MAJOR | PARTLY. E:1202–1221,1339–1351 now includes drafting and pending invoices like FinancialsHeadlineCalculator.cs:28–34,47–51 and FinancialsService.cs:2029. The result is presented as engineering and a subset as the portfolio. See E9. | T:163–174 **RED**. Old E:1102,1115 omits the example. No pending amount in the test. |
| D66 MAJOR | PARTLY. H:86–100,163–173 updates the day and picks the last day of each week. E:1078–1080 dates the data. Two reducers, different limits and stale writes remain. See E10. | T:176–188 **API**. It searches for UPDATE and feeds three dates to a helper. No second write or two consumers. |
| D67 MAJOR | PARTLY. MC:161–197 retries All Active after a miss and gives messages. A failed first lookup still skips the second. Neither is the selected snapshot or a fetch by ID. See E11. | W4:31 **none**. |
| D68 MINOR | PARTLY. M:704–720,754–805 adds both billing bases, AR projects, backlog and all trend rows. MC:26–37 handles contention. Other visible breakdowns and warnings silently disappear. See E1, E9, E11. | W4:32 **none**. |
| D69 MAJOR | PARTLY on evidence only. L:134–147,186–187,224,286,466, R:52–54,213,290 and GT:45–53,176 pass each resolved catalog down. No remaining cross-instance state found here. | T:190–199 **API**. Old L:118–119,394 shared the value. Capture the commands from A after constructing B and blank, then assert A's catalog on both. |
| D70 MAJOR | PARTLY. W:36–65,98–138,141–157,457–462 separates null from empty scoped rows and signals the named read failures. E:38 and L:239–242 skip the hidden tile. A missing usable period still returns a successful zero. See E2, E13. | W4:34 **none**. C3:343–367 probes total connection failure only. |

### Billed and posted P&L · 10 of 10

| Finding and severity | Verdict and code evidence | Test against old code |
|---|---|---|
| D75 BLOCKER | PARTLY on evidence only. The reported rows are corrected. B:261–272,307–339,455–458,494–514,542–567,620–625,789–796 use trimmed org, IN only for revenue, AP/EX/Misc otherwise and the parent rate only on combined USA. V:407–415 supplies applied org. | BilledDrillCurrencyTests.cs:13–25 **API** only. Old B:452–455,506–534 had neither helper nor FX in the drill. Assert the composed source UNION and amounts on a fixed USD fixture. |
| D76 MAJOR | FIXED in arithmetic. W4:47's pending decision is superseded. B:400–425,504–514 give +10 on a −10 credit, −10 on a +10 debit. Net 70 or 50 on 100 less 40. See §4 for the missing bridge on the cards. | P:111–143. **RED** in isolation for BuildLines (old B:397–422 returns −10 and 50), **API** for drill theory. |
| D77 MAJOR | PARTLY. G:443–465,336–385 and BP:313–338 require complete YTD/TTM and leave missing prior blank. Trends still take the last displayed columns. Drills restore zeros. See P3. | P:33–54 **API**, window only. Old G:355–378 would sum a partial window and synthesize prior zero. |
| D78 MAJOR | PARTLY. BP:93–124,162–173,185–189, GLP:117–159,197–207,230–235, V:407–415,711–723 protect exports and drills and clear invalid loads. The pickers and Ask can still mislabel old data. Both misses immediate filtering on the second grid. See P2, P4. | W4:49 **none**. PnlPresenterDifferentialTests.cs:78–105,124–140 test chart clearing, empty cards and sort. They omit pending edits. |
| D79 BLOCKER | PARTLY. V:81–82,166–175,251–257,331–337,505–507 adds the handler, expansion, posted error and two save flows. First-use signs and joint completion are wrong. See P1–P2. | W4:50 **none**. Separate presenter fixtures never switch the view (PnlPresenterDifferentialTests.cs:243–280). |
| D80 BLOCKER | PARTLY. BP:87–91,117–147,155–159 and GLP:112–115,152–194 reject overtaken builds within a presenter. A cancelled initialization can issue a fresh build and overwrite the active grid. See P2. | W4:51 **none**. |
| D81 MAJOR | PARTLY. G:293–306,720–724,876–884 and V:563–580 fix the Fees example, exclude unclassified net contributors and collapse same-group overlaps. Missing/ambiguous mappings still produce valid-looking totals. See P5. | W4:52 **none**. Later C1:189–215,521–545 checks Fees on synthetic Current. A line-to-drill match cannot prove unique grand-total membership. |
| D82 MAJOR | FIXED for signed cards and Executive GL. BP:519–525, GLP:556–563, Parts:119–127, GT:219–224 preserve reversals. The magnitude chart is labelled (X:281, Parts:512–513). See §5 for remaining sign text and Ask. | P:67–72 **RED** in isolation, old BP:905 returns +100. Billed only. |
| D83 MINOR | PARTLY on evidence only. Both workbooks are corrected. Parts:207–213,269–275 and BP:247–250 preserve null through the write. | P:56–64 **API**, tests only the writer. Old BP:249–254 substituted zero upstream. Feed a blank comparison through each exporter. |
| D84 MAJOR | PARTLY. B:132–142,354–377 and BP:529–545 cover and label the selected months including a GL-only correction. The global maximum capped at the end is no proof of billing in that month. Report dates still disagree across outputs. See P6. | P:75–102 **RED** in isolation, old BP:909 says November. It constructs its own reconciliation and cannot test its SQL. |

## 2. Regressions and duplicates

### Executive Summary and shared services

**E1 BLOCKER · a failed read still looks like zero in detail and copy (D55–56, D63–64).** Fail AR with a valid 100 billed. E:883–904,949–952,976–1000 says the AR column is unfilled, yet a missed lookup supplies 0. The inverse happens in the AR trend after a billing breakdown failure (E:1009–1049). ExecutiveSummaryView.xaml.cs:53–62 passes status. M:334–347,379–381,868–876 suppresses it for all four trends. MX:26–32,97–149 has no direct status binding. M:263–287,652–660, TrendPayerRowVm.cs:35–43 and M:687–703,754–771 render or copy the missing dollars as $0 and display 0% exposure. Carry per-field availability through one row builder, including derived amounts and sorting. Render blanks with the reason and copy the same status, even with no detail rows.

There are two more ways to invent a conclusion. L:269–272,344–348,374–375 appends a “$0” diagnosis for failed Empty and even a genuine negative balance. EV:75–78,384–386 propagates warnings. Test for a successful near-zero by absolute value. R:108–132 sets the same flag for a missing name lookup with usable rows and a missing amounts query with empty rows. E:970–974,997–999 can report **every debtor** as having no positive billing after the latter. L:385–394 also swallows a failed AR projection. Split naming from amount availability. Gate rankings, counts and ratios on the inputs, and retain usable keys when only names failed.

**E2 MAJOR · cancellation and incomplete results (D56, D70).** Cancel after a snapshot is available. GT:87–90 and DeltekSchemaValidator.cs:184–189 catch cancellation like a read failure. E:89–105,108–126,136–159 can catch a cancelled load and cache a partial result for the same scope and snapshot (E:34,76–79). This path can bypass the new cancellation handling. Propagate cancellation through wrappers, check the token before caching and avoid caching failed parts. A schema or history failure needs its own reason.

For WIP a null or unusable maximum still yields “n/a”, zero and DataLoaded true (W:67–74,141–153). A detection query failure can instead escape even in the tolerant overload (W:39–50,77–95,161–220). Distinguish no usable period, no generation, and failure. Apply the caller's error policy to both detection reads. Assert all three stages with fake results, including an empty project list and independent firm totals (W:98–138).

**E3 BLOCKER · new broken labor SQL (D57).** Any successful first read reaches F:184–215. Old F:176–191 declared the join and had one date marker. The only aliases now declared are `t` and `pr`. Line 209 still tests `ec.Status` after removing the EMCompany join. Lines 201–202 now need two date parameters and line 212 adds only `since`. Either error suffices. Remove line 209 and append `endExclusive` as the second ODBC DateTime. Assert the generated command's aliases, parameter sequence and both boundaries. W4:21 explicitly claims the status clause was removed.

F:86–91,255 logs and returns Empty, bypassing L:275–283's failure message. E:646–647,671–672,729–731 consequently loses Net Multiplier, Labor Margin and DSO. Preserve the reason and compute DSO whenever AR and billings succeed, independent of labor. F:48–56,105–110 also supplies literal AR 0 on the standalone path. Require AR there or mark DSO unavailable.

**E4 MAJOR · signed time is defined twice (D58).** For 5 billable hours and −2 nonbillable, E:836 shows −2, U:256 shows 0. A negative-only correction is shown at 0% (U:257, UtilizationRowVm.cs:28–31). E:823 calls net nonpositive hours “No timesheet hours”. Preserve signed hours on the service row, make the ratio nullable on a nonpositive denominator and distinguish adjustments from no records. U:105–128,143,162–181 evaluates the date and labor rules twice. A refresh spanning midnight can select two populations. Capture one window and derive totals from one grouped read, or share the predicate and parameters.

**E5 MAJOR · cash can silently lose or gain activity (D59–60).** With CAD 1110.00 and 1110.10, a 1110 receipt is now logged and discarded while OverlayLoaded stays true. With only 1110.00, even a *different full key* 1110.10 is assigned to it (C:77–104,120–130,199–210). Restrict prefix fallback to genuinely short codes. Report skipped count and amounts by currency as incomplete, including on Liquidity (E:255–266,292–318). Posted GL still takes the first company for an account/org key (C:277–307,346–372). Resolve that ambiguity once for both paths.

A Nov 30 noon entry qualifies after the Nov 30 midnight cutoff and may already be posted. A Dec GL row on Dec 20 makes the lower limit Dec 31, so no December overlay qualifies (C:62–67,170–181,254–262,375–386). Use the first instant after a confirmed close and an explicit as-of. A missing bank list already returns zero (C:56–60). Flag missing mapping or close. Replace the raw totals at C:489,507,515 with the same rate-aware calculation as E:273 and C:102–112. L:309 repeats this conversion for the overlay. For 100 CAD and 100 USD at 1.36 the two answers are 200 and 236.

**E6 MAJOR · the new offset warning can itself be false (D61).** One project with +100 at day 91 and −100 current gives firm aged 100 (A:135–141), but A:260–261 drops the project before A:356–357. L:399–402 sends both totals. E:408–427,447 shows 100 with no project and a 100 invoice. E:1279–1294 can claim overdue credits offset it even though all aged money is debit. Blank WBS also survives only in the firm query (A:238–240,328–329). Keep nonzero buckets and an unassigned key, derive alert and KPI from one aged set. Share the projection between E:408–443 and E:1133–1157.

A:218–219,258,275,374–398 recognizes undated balances yet E:332–341,1452–1461, M:92–104,783–785 and ArInvoiceRowVm.cs:45–47 lose that bucket or show day 0. Preserve “undated” to output. With two phases in different buckets, retain a bucket label and distinguish bucket rows from a count of invoices.

**E7 MAJOR · three meanings of latest period (D62).** On Dec 20 a scope with Jan and Apr only ends in Apr even with firm postings to Nov. E:1038–1042 calls Apr the last closed month. A scope with only next January has a successful empty series, zero flows, aligned revenue and $0 AR (R:67–101,511–526, E:918–939,1004–1008). RecentBilledService.cs:105–130 takes three observed periods before the current month, so it skips holes and excludes month-end today where R:521 includes it. Lines 143–152 also re-admit placeholder projects excluded when selecting periods. R:210–218 admits future invoices into “real-time”.

Use one agreed close, bound the overlay, carry balances through the close and distinguish no closed data from known zero activity. Apply the same scope to selection and amounts. R:472,479–491,571–576 computes running AR before discarding invalid dates and duplicates parsing. `000001` can throw and an invalid intervening period can affect later balances. Preserve the explicit opening period 0 (R:451–465). Validate other keys first with PrSummaryPeriod.cs:30–42.

**E8 MAJOR · real debt disappears from the new union (D63–64).** Give A 500 current AR and no activity, B 100 billed and no AR. L:376–382,439–458 and E:976–980 give 500% overall. E:883–889 omits A, so M:265–275 gives 0% and no high exposure. The AR view keeps A but has no matching B billing (E:1017–1036). For A alone with AR 500 and billing 0 or −100, M:280–287 and TrendPayerRowVm.cs:42–43 give 0% or −500%. A lone billed-only row can even be called “Top unbilled” with a negative gap (E:933–947). Use the union of all three keys, the same scope totals and one positive-denominator rule. Rank only positive gaps. R:428–444 takes the last PR name with blank WBS2. Require blank WBS3 too, as at R:292, and detect repeated masters.

**E9 MAJOR · the header disagrees with its rows (D65, D68).** For 10 engineering and 80 drafting on budgets of 50 each, the corrected 90/100 appears under Eng Hrs and Eng Budget (E:1202–1215, MX:1026–1035). M:185–193 calls the filtered subset “Portfolio burn”. Label combined hours and the listed subset. For 20 posted and 60 pending the Billings To Date tile and detail row show 80 (E:595–624, MX:915–932) while the detail total and top-five calculation use 20 (M:165–172,529). Sum, sort and rank by the displayed inclusive field.

**E10 MAJOR · refreshed history can still disagree (D66).** H:163–173 and FV:996–1010 now both reduce to weeks. An inclusive 84-day read spanning 13 Mondays leaves 13 points for E:115–120 and 12 for FV. Return the same last 12 from one reducer. H:86–100 has a check-then-insert race between PCs. Serialize by scope/day and guard against an older observation completing last.

FV:724–746,756–758,798–812,989–1026 captures scope before the await but reads mutable UtilizationRows after schema setup. If a Watchlist request resumes after All Active has populated those rows, it can submit All Active counts under Watchlist **if its token is still valid**. FinancialsWindow.xaml.cs:99–114 cancels the preceding UI request and H:119–135 passes the token through, so persistence in that sequence is conditional. The stale catch can still clear the newer trend before the version check. Capture counts with scope, return data locally, apply or clear only for the current version, and distinguish a failed history read from empty history.

**E11 MAJOR for drill, MINOR for copy (D67–68).** ExecutiveSummaryView.xaml.cs:39,62,113 and MC:161–197 use a fresh lookup. An active row excluded by the base predicate, a closed debtor or a hot-list exception cannot be resolved by this fallback (FinancialsService.cs:101–117,581–588). Use the originating row or a keyed query with an explicit reason when unavailable. M:687–805 still omits invoice, Billings To Date, burn, utilization and delivery lists without a count or warning. Include visible rows or name omissions and provide counts. Include account currency (MX:315–319 versus M:743–751).

**E12 MAJOR · parallel billing rules.** E:545–571 and 1174–1194 construct the same backlog twice. R:284,353 and RecentBilledService.cs:147 repeat the earned fallback. FinancialsService.cs:649–653,696–711 and BacklogService.cs:230–243 independently use that earned expression as posted billing and retain only positive invoice gaps. A 100 posted amount and later 20 credit can leave lifetime “billed” at 100 versus 80 in the ledger. R:215, F:146 and the two overlays hard-code five prefixes while B:255–266 uses configured prefixes and an org rule. A changed prefix or NULL-org invoice can split them. Share the projections, eligible-ledger predicate and posted basis. Define signed corrections explicitly and name intentional scope differences. These include pre-existing copies left in place by the changes.

**E13 MAJOR · WIP can still disagree with its own detail.** W:161–168,180–207,216–220 probes any Unbilled value or the three highest observed periods, even future or placeholder rows, while W:147 and PrSummaryPeriod.cs:12–13 select the maximum differently. Three future zero rows can suppress real historical activity. W:248–274 includes an unassigned balance the second query discards at W:366–367. W:313–356,380 overwrites the same WBS1 under a second currency bucket. Use one validated period and eligible population for detection and calculation. Split signed net after conversion per project, keeping an unassigned row. Where scope is firmwide, sum the same grouped rows.

### P&L

**P1 BLOCKER · new sign reversal on first use.** Start with the shipped true setting (App.config:218, Services/AppConfigKeys.cs:12, CompositionModules/CompositionHelpers.cs:79). Go Billed → Both without visiting Posted. Only the side presenter initializes (V:276–285, GLP:74–89,516–521). V:195–203 now copies false from the uninitialized primary field (GLP:366,381–384) onto it. Old V:154–177 did not copy this field. A raw −100 credit and +40 expense give **−60** posted net in Both and **+60** after visiting Posted. The sign flows through G:750–756,919–922, V:711–723 and GLP:327–335. Initialize one shared sign from options before either view loads. Test both navigation orders including a user override.

**P2 BLOCKER · stale writes and partial pairs.** Delay the first Posted table lookup, switch back to Billed and let it finish, then release the lookup. V:118–138 cancels the old presenter, but GLP:88–102 awaits an uncancellable lookup and starts a fresh request at 110–115. It binds the shared grid and canvases at 155–159,312–315 before the view checks its switch number (V:49–79,132–134). Billed cards and handler can sit over GL rows. A Both refresh can also start its second load after cancellation and forward an obsolete error (V:238–265). Window_Loaded resets an early selection at V:100–113. Carry one generation through initialization, both awaits, errors, command state and binding. Initialize metadata separately and commit only the current result.

In Both the Billed VM alone drives Refresh and Export (V:162, X:117–127). BP:124,146–147 re-enables them before V:249 finishes. Fail Posted and the new two-file command still offers just Billed, since GLP:225–227 silently returns. Fail Billed and a valid Posted result cannot be exported. A refresh between saves can mix snapshots (V:331–337). Hide zeros changes the first grid immediately but only copies to the second at refresh (BP:52–55, GLP:55–58, V:199–203,240–249). Bind one shared filter and busy state, capture both snapshots together and either require two successes or name the available export.

**P3 MAJOR · missing comparisons reappear as money.** Select June alone. The GL detail subtitle shows YTD $0. Contributors show $0 for prior/YTD/TTM and 0% on no revenue (V:536–540,584–590,614–615,768–776). Carry nullable values to formatting. For 14 displayed months with only 12 posted, G:410–432 and B:441–445,815–826 still chart months 3–14, unlike TTM. For a Billed range wholly after the last invoice G:446–454 falls back to its last column. Use one explicit effective period, show gaps for unavailable periods and label any intentional calendar series separately.

**P4 MAJOR · applied scope stops short of the screen and Ask.** Load CAD, edit to USA, then ask or refresh with reversed dates. V:84–92 registers both VMs, BP:499–506,515–517,550–571 and GLP:496–502,524–527,576–590 keep a separate result, read mutable dates/org and retain HasData on clear. GL also keeps the old posting watermark (GLP:472–478,566–571). The Billed context quotes the raw FX option even when the parser falls back (BP:562–565, OrgFx.cs:18,24–38). Bind labels and context to the active applied snapshot including effective rate. Clear it on failure and mark edits pending. Retry table discovery after failure too. GLP:96–106,117–137 replaces the actual error with “No GL table selected”, V:276–285 marks initialization done and X:73–79 hides the picker.

**P5 MAJOR · mapping checks can still accept zero or double counts.** With headings but no parent details G:657–680 assigns null parents. G:172–195 skips every line and still makes zero totals at 289–306. GT:75–85,177–224 likewise reports success on an empty join. Two different detail groups covering one account still count it twice. A group type in both option sets is counted twice in Net, tagged Expense only, and counted once as income in Executive (G:293–306, GT:209–215). Same-name sections at different sorts subtotal separately but combine by name in the drill and grid grouping (G:244–251, V:569–571, Parts:51). Reject missing, repeated or conflicting membership, carry the section ID, and use the same validated table and mapping for both screens. GLP:284–309 awards grouped expenses 50 extra points, unlike GT:135–152. Two Income Statement tables can therefore be picked differently.

**P6 MAJOR · periods and currency.** For March 15 alone B:802–812 reads March. BP:236–238, GLP:330–334 and Tool:42–44,91–96,127 label only March 15. A range with last actual billing in March and the next in June can say “Billed through May” (B:715–731, BP:529–538). Tool:81–89,129 accepts `usa` but labels it CAD. Tool:109 gives 0 margin at zero revenue where Parts:122–127 leaves blank. Return effective months, actual in-range activity and global freshness separately. Normalize org once and share the nullable margin rule.

**P7 MINOR · duplicate rules remain.** New same-group membership SQL was copied into G:720–724 and GT:177–181 alongside the drill at G:876–884. A range-bound change must hit all three. G:336–406 and BP:305–360 still independently write comparisons, percentages and zero flags around one window. B:122–127,409–411 and Tool:98–109 compute net three times. G:489–503,562–569 and B:802–826 duplicate month and label construction. Extract one membership expression and one period/column implementation, and sum the existing Net Income row for trend and tool. See §4 for presenter duplication.

**P8 MAJOR · duplicate enrichment can multiply a drill.** B:585–617 and G:834–836,854–875 repeat the invoice-owner lookup, joins and document grouping. ROW_NUMBER limits AR, but a repeated Clendor.Vendor or EMMain.Employee still turns one 100 transaction into 200. B:607–616 also groups across orgs and projects, so reused document numbers can merge. Use one lookup per key and retain org and project in detail. Check Q2 before estimating the impact.

## 3. The four class checks

**4 of 4 can fail. 0 of 4 establishes the whole class.** These are static assessments. The live facts use TestSkips.cs:21–28. The counts below describe the registry. No live queries ran. Keep the known-fault sets empty and add the missed cases as failing examples. The historical lists in CODEX-FINANCIALS-CLASS-CHECK-C2.md:57–60, CODEX-FINANCIALS-CLASS-CHECK-C3.md:91 and CODEX-FINANCIALS-CLASS-CHECK-C4.md:51 have since changed. The inventories below follow the test code.

### C1 · Drill sums to parent — MAJOR

- Reflection enumerates four named windows in two namespaces matching Detail/Drill, two named mouse handlers, matching `*Rows` parameters/properties and three partner grids (C1:57–116). A new matching name or a missing list fails. A different gesture, a reused handler on the wrong grid, or an unbound window can pass.
- There are 20 manual Executive comparisons (11 KPI, 4 trend, 5 alert) against populated synthetic lists, with different contracts for sums, membership, counts and disclosures (C1:127–183,391–403,442–485). A 70 aged parent with 100 in the alert list can fail. Other fixtures check GL contributors, project and staff rows and partner totals (C1:189–386,521–545). The 251-project fixture checks invoicing and omits **AR on those rows** (C1:143–150). E8 passes. So does E9's posted-only detail header because C1:137 checks DTOs. C1:19–50 admits SQL, empty lists, VM and rendering limits, but does not flag the missing secondary sums.
- Four live facts check nonzero Billed month drills, twelve months of all versus three orgs, nonzero GL drills in the latest active month per org, and reconciliation boundary properties (C1:587–612,620–672,674–724,727–739). They can reject a cent mismatch. Matching a wrong sign on both sides, a zero parent with a nonzero drill, or correct range metadata with a shortened query passes. C1:555–568 admits sign, table and period limits. It still calls D76 pending. C1:695 treats **any** InvalidOperationException as no postings, including G:189–190's mapping error. Five lines pooled over orgs can still pass (C1:611,723). Check exact failure reasons and require coverage per intended org, including zero controls and both signs.
- **No failures held.** N1 is no longer excused (C1:563–564,711–724). Keep the discovery inventories as change detectors. The CashHistoryRows and AR TrendPayerRows disclosure exceptions are appropriate for distinct dates (C1:129–131,148–150), but require the disclosure in the actual window and copy. Keep count and membership contracts where a sum would be meaningless (C1:138–139,151–158).

### C2 · One definition per metric — MAJOR

- A missing recognized key, duplicate display name, new exact-header literal or removed required shared call can fail (C2:57–92,130–140,178–203,419–456). It scans XAML, matching C# strings for families with at least three keys, and selected columns. WithUnposted, period, budget, risk and other semantic comparisons are targeted examples (C2:206–367,459–492). IL discovery groups matching method names of at least 120 bytes with exclusions, then checks prescribed calls even in smaller bodies (C2:419–452,532–554,573–610). Calling one helper and ignoring its result passes. A valid GL key on a Billed card, conflicting relationship text and three different inline net formulas pass (§4, P7). C2:19–50 admits description, exact-name, template and inline gaps.
- **No duplicate names held.** C2:28's eight is stale (C2:90–92). **Ten literal exceptions remain** at C2:145–160. FinancialsWindow.xaml retains Drafting Manager, Opened, Phase and Project # (967–972,1350,1480,2153–2160). PMTools/HistoricalAnalyticsWindow.xaml retains Drafting Manager, Project Manager, Phase, Project #, Project Name and Status (482–499,588–590,631–632,701–702). Allow identity, date and navigation help only. Move any manager aggregation claims into definitions. Scope each exception by grid, binding and text. A file/header pair currently excuses another instance or changed text (C2:191–203).
- **15 classified names, 0 marked KnownCopy** (C2:377–417). Keep the eight required-call contracts for ComputeExecutiveColumns, Build (PM/DM only), FromProject, MatchesUtilizationFilters, BuildUtilizationPmOptions, BindGrid, ApplySummary and PrepareWorkbook. Strengthen the first and last three with result comparisons. Keep distinct Apply, BuildSummary, Compute, Load, LoadCore and other Build only for the listed types and meanings. A future same-name copy should require review. Retire broad CreateConnection and GetDate exceptions by sharing equivalent implementations or listing the actual differences. The constant at C2:411 imposes no check.

### C3 · Failed read — MAJOR

- The first half pairs 11 manual guards with reflected properties, perturbs a rich fixture to real zero and then failed zero, and discovers affected outputs by comparing Executive objects. A missing flag, unchanged all-clear or absent failure text can fail (C3:48–98,116–170,180–212,293–315). “Visible” includes any StatusMessage. No binding is required. It therefore accepts E1. A member unchanged by the sample data can escape discovery. C3:19–41 explicitly admits those limits.
- The second half reflects eligible App and Business methods by namespace, visibility, constructor, connection and result shape. It invokes them on a closed connection or missing DSN (C3:342–367,402–427,466–510,541–557). A successful-looking result without the expected false flags can fail. An InvalidOperationException containing “onnection” can pass (C3:523–529). A bad second command after a good first one, including E3, cannot be distinguished from a well-handled outage. C3:359–367 admits that. Add staged read failures, successful command validation and assertions on detail and copy.
- **Both KnownNewInstances sets are empty** (C3:176–178,388–390). Keep the hidden WipDataLoaded exemption only while E:38 hides it (C3:85–89). Keep CashUsdToCadRate, ArFirmwideUsdToCadRate, SchemaDriftMessages, LoaderFailureMessages and CollectionsSplitUnknownReason outside numeric zeroing as configuration and diagnostics (C3:100–108). Test the diagnostics separately. Keep RevenueLoadResult.RealtimeLoaded as NotAttempted only after no series period (C3:373–376, R:140–148). Keep DeltekSchemaValidator.ValidateAsync as OtherSignal, but require exactly one failed-check message as documented. C3:379–384 checks only the first prefix.

### C4 · One row per key — MAJOR

- C4R:11–48,203–220,265–295 scans five folders for command patterns and compares enclosing method names to a manual file/method registry. A new unfiled method or obsolete entry can fail. **100 of 100 filed entries** divide into 14 LIVE, 54 NOTREACHED and 32 NOKEY (C4R:55–68,72–125,128–159). These are coverage labels. A second query inside a filed method needs no entry. The D11 synthetic roll-up can fail independently (C4R:163–200). The summary admits filing, helper and method-boundary gaps. Keep genuinely scalar queries in NOKEY, but give their amounts and command shapes separate checks, especially F:192–215 filed at C4R:141–142. Retain explicit NOTREACHED labels until actually exercised. Prioritize GT.LoadAggregates, R.LoadPayerByWbs1, R.LoadPrAmountByProjectForPeriods, R.LoadPrSummaryByPeriod, R.TryLoadCalendar, C.LoadBankAccounts, C.LoadCashHistory and C.LoadUnpostedCashOverlay (C4R:87–91,116–118). C1 never calls the Executive GL aggregate even though C4R:87 refers its sums to C1 (C1:521–545,674–709).
- **KnownMasterJoinsWithoutWbs3 is empty** (C4R:223–262). Keep it empty. The test looks for specific case-sensitive JOIN text, then merely the substring WBS3. A comment suffices. R:428–444 uses FROM and misses the restriction entirely. The summary does not disclose that precise hole. Test master selection regardless of SQL spelling and assert one deterministic master per WBS1.
- Five conditional facts sample invoice, WBS1, client, employee and GL keys and some independent totals (C4L:54–108,111–159,162–208,211–237,240–262). Repeated invoice/bucket keys and excess hours can fail. A missing project escapes a comparison driven by returned rows. Either native or converted amount within 0.50 passes (C4L:48,128–138). Empty picker results or failed utilization/backlog lists can pass uniqueness (C4L:85–108,141–152). A duplicate account across groups passes section/group uniqueness (P5). C4L:23–42 admits wrong keys and unchecked amounts, incompletely describes missing rows and vacuous samples. Compare keys both directions, require loaded status and validate the expected currency.
- The separate fingerprint fact returns success without live opt-in or a path and creates a baseline on first use. Only a later comparison can fail. It sorts arrays, including ordered series, and does not exercise FirmHealth (C4L:265–351). The summary admits order and data dependence. Report skip or baseline creation distinctly and preserve chronological order for time series.

## 4. Ian’s rulings

Three instructions apply here (review brief, lines 25–30). The credit convention is implemented in the numbers. The other two instructions are partial. D18, D22, D73, grade periods and approved earlier employee IDs are allocated to part 3.

### Other Income credit increases income (#157838, D76) — MAJOR disclosure gap

- **Service, grid, trend and workbook agree.** On 100 revenue, 40 expenses and a 7970 credit stored as −10, B:400–425 makes Other Income +10 and Net 70. The trend adds it (B:122–127). BP:283–302,519–525 uses those rows, BP:231–240 and Parts:189–217,262–275 export them. The detail-line drill passes the section and applied org and sums the same signed amounts (V:350–375,409–415,428–434, B:504–514,542–567,585,644). A debit reverses the effect. Billed total rows do not open a contributor list (V:357–360).
- **Dictionary and MCP arithmetic agree.** Definitions.BilledPnL.cs:43–56 and Tool:91–109,130–141 describe credit-positive income. Tool sums section totals and recomputes net. P:111–143 exercises polarity with a credit and the SQL sign with three section names. C1:598–606 checks agreement only.
- **The explanation still loses 10.** X:210–252 uses GL keys for all four cards. BP:562–567 shows 100, 40, 70 without the +10 in Ask. FinancialMetricDefinitions.cs:144–170,282–285 appends two relationships saying Net = Revenue − Expenses to the correct rule. Name Other Income on the Billed summary, use the Billed keys, fix both relationships and include that line in context. Tool:135–141 hard-codes default accounts despite B:99–105 reading options. Generate the explanation from applied rules.

### All orgs and NULL-org PP (#157864) — MAJOR scope difference

- **The requested exclusion works.** B:265,318,367,542,722,764,789–796 uses one predicate on all five reads plus the ledger drill. It feeds grid, cards, reconciliation, trends, export and Tool:91–109. A NULL-org PP debit cannot enter the combined expense line.
- **The exclusion is broader.** No transaction-type test distinguishes PP. A NULL-org non-PP debit, invoice or posted correction also vanishes. A blank org or a fourth code is still combined although X:90–93 offers only three individual orgs. G:814–852 filters NULL ledger orgs for the GL drill. GL range existence, maximum, parent and Executive GL do not filter GLSummary the same way (G:511–523,540–544,707–727, GT:94–104,172–190). An actual posted NULL row can therefore appear on GL but disappear from the reconciliation and drill. A leading-space org can also pass B's trimmed equality but miss G:709,814. B:199–207's separate partner helper keys FX from PR and has no ledger-org guard. Its partner reporting policy belongs to part 3.
- R2-G:11,13–22 reports only PP in the NULL ledger population for one interval. That cannot establish a permanent invariant or cover GLSummary. C1:620–672 compares three orgs against combined and would miss a non-PP NULL dropped on both sides. Confirm the intended universe with Q1 below. Implement PP-only exclusion unless the wider exclusion is explicitly intended, detect unexpected codes, and state the effective scope in BP:535–545,562–567, Definitions.BilledPnL.cs:20–24,40–41,81–84, exports and Tool:44,135–141.

### One presenter, net bars at 0.55 (#157864) — MAJOR incomplete consolidation

**Opacity is correct in both modes.** Parts:325,378,411–417,474–492 sets positive and negative fill opacity to 0.55. Rectangle opacity remains 1. The pinned golden samples agree (billed.txt:62–65, gl.txt:58–61). PnlPresenterDifferentialTests.cs:54–90,124–140,243–280 checks isolated rendering, clears and sorting.

**The presenter is still two implementations.** Grid, summary formatting, trend text, workbook generation and chart rendering are shared (Parts:42–71,119–160,189–275,401–417, BP:253–258,524–525, GLP:312–315,561–562). Refresh, cancellation, validation, error text, clear, export dialogs and enablement remain parallel (BP:85–223, GLP:110–207,223–269). For example, complete a Billed export after an invalid refresh. BP:221–223 re-enables Export unconditionally with no result, while GLP:267–269,424–427,510–513 tracks exporting separately. P1–P4 and P7 show the consequences. Use one presenter with source-specific loaders, columns and metadata, one applied result per source and one coordinator for Both. Test transitions and workbook contents as well as isolated snapshots.

## 5. What a partner sees

### Executive Summary · first open and copy

- **BLOCKER.** Three unexplained missing KPIs after an otherwise successful refresh (E3). E:1398–1399 puts the reason in StatusMessage. EV:460–468 keeps it but ExecutiveSummaryView.xaml:260–282 shows only title, value and inline note. EV:400–407 also omits the reason from the Markdown summary. E:1096–1100 treats any non-null supplement as loaded. Display the source-specific reason at the point of use and include it in the copy.
- **MAJOR.** Every alert opens as “Triggered”, including “No open AR”, no projects over budget, an unavailable read and an unsourced backlog trend (ExecutiveSummaryView.xaml.cs:94–113, E:1273–1300,1314–1330). Render triggered, clear, unavailable and unsourced from explicit state.
- **MAJOR.** The firm-health explanation calls Labor Margin / DLC the multiplier. With 300 service revenue and 100 labor that gives 2 while the service computes 3 (FinancialMetricDefinitions.cs:261–272, F:96–106). The margin-to-GL difference also mixes billing and GL dates and bases. F:117–122 ends last month while GT:53–65 ends at the latest GL period. Show both windows and avoid attributing the entire difference to overhead. Definitions.Executive.cs:156,183–186 lists a labor whitelist where F:203 excludes two codes, and names a different FlipSign key from App.config:218. Explain the signed ledger sum versus the subtraction of displayed expenses (GT:219–224, E:710–716).

### Cash, liquidity and AR detail

- **MAJOR.** The overlay failure caveat is on Cash and in the banner, absent on Liquidity (E:255–266,292–318, L:296). The history heading promises the last 12 months but C:325–343 takes 12 observed periods (MX:331). Definitions.Executive.cs:21–29 assumes a closed month. Show the actual closing date, as-of and omissions (E5). Account currency present in MX:315–319 is missing in both M:743–751 and EV:287–292.
- **MAJOR.** Exactly day 60 qualifies under the dictionary formula (Definitions.Executive.cs:74–75) but fails A:136–137 and E:427. M:103 says “60+”. Use “over 60” consistently, with a separate undated balance. Show today's aged debits, credits and net on the same basis (E6). The AR project jump can fail even for a valid firm debtor (E11).

### Revenue, Billings, Backlog and trend details

- **BLOCKER.** The AR failure warning and today's-versus-period-end distinction disappear on opening or copying trend detail (E1). Put the source dates, scope, missing fields and CAD basis above the list. For no closed point, suppress both $0 and the Aligned badge (E7, EV:511–518).
- **MAJOR.** Collection Exposure and Unbilled Gap still say 90 days and 30/90 days (Definitions.Executive.cs:271,278,284–292), unlike the period-based definitions at 216–240 and E:925–931,961–965. Show the exact months used, the open-AR as-of and unavailable ratios. Reconcile rows to the headline (E8).
- **MAJOR.** The backlog formula says SUM(Billed) while the snapshot uses BilledFee with Revenue fallback. Invoiced trends do use Billed (Definitions.Executive.cs:115–116, FinancialsService.cs:649–653, R:284–285). Billings To Date includes pending amounts in the tile and rows but its summary drops them (E9). BacklogService.cs:116–124,140–145 takes active masters and returns a top 50. FinancialsService.cs:581–588 additionally excludes overhead prefixes and optionally requires Watchlist. Label those differences, the lifetime basis and any top list.

### Utilization, burn and delivery risk

- **MAJOR.** M:202–214 says “Portfolio utilization” for the firmwide timesheet set at E:820–844. Definitions.Executive.cs:211–212 omits the employment rule at U:88–89. State the precise 30 dates, signed corrections and eligibility (E4).
- **MAJOR.** The same “Remaining Hrs” heading means combined hours in burn and engineering alone in delivery (MX:1026–1035,1232–1237, E:1202–1214,1063–1070). DeliveryConfidenceCalculator.cs:32–44 compares combined burn with inclusive billing, but UtilizationRow.cs:81–101 supplies only engineering for the adjoining % Used. Show both inputs to the risk decision. A single weekly point counts as loaded yet says “Portfolio trend unavailable” (E:1055–1056,1098). State that two weeks are needed and separate that case from a failed store read (E10).

### Billed, Posted and Both · screen, detail, export and Ask

- **BLOCKER.** First use of Both can reverse earnings, and a slow switch can put a GL grid under Billed cards (P1–P2). Both hides Flip Sign, displays Billed summaries and charts, and hides the posted lag panel (V:162–175,307–320). Identify each basis and display both applied periods, sign and load states before enabling actions.
- **MAJOR.** Net appears not to add up on Billed (§4). Posted expense help says to sum the expense row (Definitions.GlPnL.cs:95–99) but the card negates it (GLP:556–562, Parts:125). The sizes-only chart is labelled (X:281), yet Ask gets absolute GL series and a direction. A change from −10 to −20 can be called rising (G:201–203, GLP:599–601, Parts:131–160). Use signed amounts in text and reserve magnitudes for the labelled chart.
- **MAJOR.** Current, Prior and TTM are described as the last displayed columns (Definitions.GlPnL.cs:189–206,254–258). G:443–465 can anchor earlier. The drill restores zeros for unavailable comparisons and “Last 12” can be a single month (P3, X:266–281). Use effective period labels and blanks throughout. The stale GL watermark can survive a failed refresh because GLP:496–502 clears only four strings and V:154,171 writes visibility directly over X:164's binding.
- **MAJOR.** Definitions.BilledPnL.cs:20–24,40–41,66–69,81–84 says TransDate, PR org, converted CAD and a zero margin when revenue is zero. The code uses Period, ledger org, single-USA native USD and blank card margin (B:106–107,261–266,455–458, Parts:122–127). Tool:34–44 promises matching totals but returns the requested day boundaries, mutable default methodology and a different margin rule (P6). BP:234–239, GLP:324–335 and V:389–394,431–434,475–497,736–739 omit currency and effective FX from export or drill captions. The GL workbook omits Flip Sign. Include applied months, currency, rate, org, table where relevant and sign on every portable output.
- **MINOR.** The net line spans min to max while the bars use a zero midpoint. With 100 and 110 the first line point is near the bottom, below the bar baseline, though both are positive (Parts:420–445,467–490). Use a common vertical scale and center points over the matching bars.

## Not checked

**80 of 106 findings and 101 of 177 diff files were outside this part's reads.** This review gives no verdict on parts 2 or 3, the access list, actual deployments, employee approvals or records outside the supplied review. I ran no builds, tests, application or database reads and accessed no network, share or other machine. I could inspect the pinned source, test assertions and saved text. Actual driver errors, UI scheduling, workbook files, clipboard behavior, deployed options, data populations and prior workers' run claims remain unverified. A delayed fake table lookup, failure after a successful first read, two overlapping scope changes and both mode orders would distinguish the timing cases in E2–E3, E10 and P1–P4.

The following are **unexecuted, read-only** checks for the relevant Deltek catalog. Bind the two inclusive YYYYMM periods (@lo, @hi), statement number (@tableNo), review date (@asOf), first day of the month (@monthStart), first day after the confirmed cash close (@nextDay) and a selected project (@job) as appropriate. Compare with the active account and bank configuration. The historical R2-G claim uses 202512–202611.

### Q1 · What would be removed in addition to PP, and do the GL and ledger populations match?

Inspect by account with the configured inclusions and exclusions (B:99–107,261–266,307–319,363–368, G:707–727,814–852). Also compare the returned account-period activity with the date claims in P6. These are native signed amounts before conversion.

```sql
WITH src AS (
  SELECT 'AR' AS src, Period, Account, Org, TransType, Amount FROM dbo.LedgerAR
  UNION ALL SELECT 'AP', Period, Account, Org, TransType, Amount FROM dbo.LedgerAP
  UNION ALL SELECT 'EX', Period, Account, Org, TransType, Amount FROM dbo.LedgerEX
  UNION ALL SELECT 'Misc', Period, Account, Org, TransType, Amount FROM dbo.LedgerMisc
  UNION ALL SELECT 'GL', Period, Account, Org, NULL, Amount FROM dbo.GLSummary
)
SELECT src, Period, Account, Org, TransType, COUNT_BIG(*) AS n, SUM(Amount) AS native_amount
FROM src
WHERE Period BETWEEN @lo AND @hi AND
 (Org IS NULL OR UPPER(LTRIM(RTRIM(Org))) NOT IN ('CAD','USA','BCC')
  OR DATALENGTH(Org) <> DATALENGTH(LTRIM(RTRIM(Org)))
  OR (src='AR' AND TransType='IN' AND LEFT(LTRIM(Account),4)
      IN ('4001','4003','4210','4220','4240'))
  OR LEFT(LTRIM(Account),4)='7970')
GROUP BY src, Period, Account, Org, TransType
ORDER BY src, Account, Period
```

### Q2 · Are posted accounts missing, repeated or assigned to multiple parents? Can lookups repeat?

Check the statement selected by each path (G:594–600,626–636,720–724, GT:108–132,177–190). Review uncovered accounts against the intended income statement, since balance-sheet accounts may legitimately be outside it. The second query tests the additional lookup keys in P8 and the master selection in E8.

```sql
WITH acct AS (
  SELECT DISTINCT Account FROM dbo.GLSummary WHERE Period BETWEEN @lo AND @hi
), membership AS (
  SELECT DISTINCT a.Account, r.GLGroup
  FROM acct a LEFT JOIN dbo.GLGroupDetail r ON r.TableNo=@tableNo
   AND RIGHT(REPLICATE('0',13)+a.Account,13) BETWEEN
       RIGHT(REPLICATE('0',13)+r.StartAccount,13) AND RIGHT(REPLICATE('0',13)+r.EndAccount,13)
)
SELECT m.Account, COUNT(DISTINCT m.GLGroup) AS detail_groups,
       COUNT(d.GLGroup) AS parent_links, COUNT(h.GLGroup) AS headings,
       COUNT(p.GroupType) AS typed_links
FROM membership m
LEFT JOIN dbo.GLParentDetail d ON d.TableNo=@tableNo AND d.DetailGroupID=m.GLGroup
LEFT JOIN dbo.GLParentHeading h ON h.TableNo=@tableNo AND h.GLGroup=d.GLGroup
LEFT JOIN dbo.GLParentGroup p ON p.Code=d.GLGroup
GROUP BY m.Account
HAVING COUNT(DISTINCT m.GLGroup)<>1 OR COUNT(d.GLGroup)<>1
    OR COUNT(h.GLGroup)<>1 OR COUNT(p.GroupType)<>1

SELECT 'PR' AS source_key, WBS1 AS k, COUNT(*) AS n FROM dbo.PR
WHERE COALESCE(LTRIM(RTRIM(WBS2)),'')='' GROUP BY WBS1 HAVING COUNT(*)>1
UNION ALL SELECT 'Client', ClientID, COUNT(*) FROM dbo.Clendor
WHERE ClientID IS NOT NULL GROUP BY ClientID HAVING COUNT(*)>1
UNION ALL SELECT 'Vendor', Vendor, COUNT(*) FROM dbo.Clendor
WHERE Vendor IS NOT NULL GROUP BY Vendor HAVING COUNT(*)>1
UNION ALL SELECT 'Employee', Employee, COUNT(*) FROM dbo.EMMain
WHERE Employee IS NOT NULL GROUP BY Employee HAVING COUNT(*)>1
```

### Q3 · What open AR is lost from aged projects, and what periods are really available?

Review net-zero, unassigned and undated balances (A:135–141,218–222,260–261,328–329). Inspect the chosen scope's project periods alongside the firm calendar for gaps, placeholder activity and discrepancies between billing bases (R:281–294, RecentBilledService.cs:111–119, W:180–207).

```sql
WITH ar AS (
  SELECT WBS1, InvBalanceSourceCurrency AS bal, COALESCE(DueDate,InvoiceDate) AS anchor
  FROM dbo.AR WHERE ABS(InvBalanceSourceCurrency)>0.004
), totals AS (
  SELECT WBS1, SUM(bal) AS net,
    SUM(CASE WHEN DATEDIFF(day,anchor,@asOf)>60 THEN bal ELSE 0 END) AS aged,
    SUM(CASE WHEN anchor IS NULL THEN ABS(bal) ELSE 0 END) AS undated
  FROM ar GROUP BY WBS1
)
SELECT * FROM totals WHERE (ABS(net)<0.005 AND ABS(aged)>0.004)
  OR undated>0 OR COALESCE(LTRIM(RTRIM(WBS1)),'')=''

SELECT Period, COUNT(*) AS firm_rows,
  SUM(CASE WHEN WBS1=@job THEN 1 ELSE 0 END) AS job_rows,
  SUM(CASE WHEN WBS1=@job THEN Billed ELSE 0 END) AS job_billed,
  SUM(CASE WHEN WBS1=@job THEN CASE WHEN BilledFee<>0 THEN BilledFee ELSE Revenue END ELSE 0 END) AS job_earned,
  SUM(CASE WHEN WBS1=@job THEN AR ELSE 0 END) AS job_ar_change,
  SUM(CASE WHEN WBS1 LIKE '[A-Z]%' OR WBS1 LIKE '9[A-Z]%' OR WBS1 LIKE '99%'
           THEN Billed ELSE 0 END) AS excluded_billed,
  SUM(ABS(COALESCE(Unbilled,0))) AS gross_unbilled
FROM dbo.PRSummaryMain GROUP BY Period ORDER BY Period
```

### Q4 · Which bank amounts are ambiguous or on the boundary?

Restrict banks to the configured whitelist before interpreting the results (C:52–67,120–130,162–181,346–386). Compare the posted maximum for each bank with the confirmed close. The first date covers the boundary day for which the extra time-of-day check matters.

```sql
WITH bank AS (
 SELECT DISTINCT Company, LTRIM(RTRIM(Account)) AS acct, LTRIM(RTRIM(COALESCE(Org,''))) AS org
 FROM dbo.CFGBanks WHERE COALESCE(Account,'')<>''
), activity AS (
 SELECT Account, Org, TransDate, Amount FROM dbo.LedgerAR
 UNION ALL SELECT Account, Org, TransDate, Amount FROM dbo.LedgerAP
 UNION ALL SELECT Account, Org, TransDate, Amount FROM dbo.LedgerEX
 UNION ALL SELECT Account, Org, TransDate, Amount FROM dbo.LedgerMisc
), amounts AS (
 SELECT LTRIM(RTRIM(Account)) AS acct, LTRIM(RTRIM(COALESCE(Org,''))) AS org,
        CASE WHEN TransDate<@nextDay THEN 1 ELSE 0 END AS closing_day, SUM(Amount) AS amt
 FROM activity WHERE TransDate>DATEADD(day,-1,@nextDay) AND TransDate<DATEADD(day,1,@asOf)
 GROUP BY LTRIM(RTRIM(Account)), LTRIM(RTRIM(COALESCE(Org,''))),
          CASE WHEN TransDate<@nextDay THEN 1 ELSE 0 END
)
SELECT a.*, b.exact_keys, b.prefix_keys, g.latest_period
FROM amounts a CROSS APPLY (
 SELECT COUNT(*) AS prefix_keys, COUNT(CASE WHEN acct=a.acct THEN 1 END) AS exact_keys
 FROM bank WHERE org=a.org AND LEFT(acct,4)=LEFT(a.acct,4)
) b OUTER APPLY (
 SELECT MAX(Period) AS latest_period FROM dbo.GLSummary
 WHERE Account=a.acct AND Org=a.org AND Period<=@hi
) g
WHERE EXISTS (SELECT 1 FROM bank WHERE LEFT(acct,4)=LEFT(a.acct,4))
```

### Q5 · What labor and adjustments are involved?

This estimates the affected population without depending on the broken alias (F:192–212, U:88–89,162–181, Kor.Operations.Business/Analytics/LaborCodes.cs:18–19). Compare historic labor by active status and inspect unassigned or negative time over the last 30 completed days. Use the same local date as the application.

```sql
WITH labor AS (
 SELECT t.WBS1, t.TransDate, t.LaborCode,
   COALESCE(t.RegAmt,0)+COALESCE(t.OvtAmt,0)+COALESCE(t.SpecialOvtAmt,0) AS cost,
   COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) AS hrs,
   e.company_rows, e.active_rows
 FROM dbo.tkDetail t CROSS APPLY (
   SELECT COUNT(*) AS company_rows,
          COUNT(CASE WHEN UPPER(COALESCE(Status,'A'))='A' THEN 1 END) AS active_rows
   FROM dbo.EMCompany WHERE Employee=t.Employee
 ) e
 WHERE t.TransDate>=DATEADD(month,-12,@monthStart) AND t.TransDate<@asOf
 AND LTRIM(RTRIM(t.Employee))<>'' AND COALESCE(t.LineItemApprovalStatus,'')<>'R'
)
SELECT WBS1, company_rows, active_rows,
 SUM(CASE WHEN TransDate<@monthStart AND LaborCode NOT IN (70,80)
      AND WBS1 NOT LIKE '[A-Z]%' AND WBS1 NOT LIKE '9[A-Z]%' AND WBS1 NOT LIKE '99%'
      THEN cost ELSE 0 END) AS native_direct_cost,
 SUM(CASE WHEN TransDate>=DATEADD(day,-30,@asOf) AND (company_rows=0 OR active_rows>0)
      THEN hrs ELSE 0 END) AS eligible_30d_hours
FROM labor GROUP BY WBS1, company_rows, active_rows
```
