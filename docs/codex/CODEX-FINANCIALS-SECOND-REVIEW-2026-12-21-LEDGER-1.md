# Financials second review - lead's ledger, part 1 (Executive Summary and P&L), 21 Dec 2026

Source: CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-RESPONSE-1.md. A read-only helper checked every claim against dd893fd0. Its verdicts are
claims until the worker who fixes an item has read the code. CLEANUP items wait until after V42 (Ian, #157880).

Triage at HEAD dd893fd0, all by code reading; nothing was changed or run. C = common, O = occasional, R = rare; likelihoods are my judgement. Unless a "Files" note says otherwise, a fix touches only the file it is listed under. "§5.n" is the nth bullet of section 5.

## 1. WRONG + TRUE, most harmful first in each file

**MetricDetailVm.cs**
- E9 | :166-167, sort :536 | The Billings To Date detail says "Total billed" and top 5 on posted money only, while the tile and rows include unposted: `Sum(r => r.FeeBilled)`. Posted 20 plus pending 60 shows 20 under a tile of 80 | C | use `FeeBilledWithUnposted` in all three places.
- E11 | :713-810 | Copy summary silently leaves out the invoice, Billings, burn, utilization and delivery lists (no block for them) | O | add those blocks.
- E11/§5.4 | :756 `"- {0} {1} ({2}): {3:C0}"`; ExecutiveSummaryViewModel.cs:292 | A USD bank balance is copied, or sent to Ask, as plain "$" | O | add `Currency`. Files: both.
- §5.9 | :213 | "Portfolio utilization" on a firmwide list | C | "Firmwide utilization".
- E9 | :192 | "Portfolio burn" covers only the listed lagging projects | O | "Burn of listed projects".
- §5.5 | :103 | "60+" is really 61 days and over (`aged61 + aged90`) | C, trivial | "Over 60".

**ExecutiveSummaryView.xaml.cs**
- §5.2 | :104 `valueText: "Triggered"` | Every alert opens as "Triggered", including "No open AR over 60 days" and the never-sourced Backlog Declining | C | pass an empty string (the value line then hides itself).

**MetricDetailWindow.xaml**
- E9 | :1031, :1034 | "Eng Hrs" and "Eng Budget" hold engineering + drafting (ExecutiveSummaryService.cs:1218-1219) | O (only when the lagging-burn alert fires) | rename to "Eng + Draft".
- §5.10 | :1040 against :1239, :1242 | "Remaining Hrs" and "% Used" are combined in burn but engineering-only in Delivery Risk, whose rating uses combined hours | C | "Eng % Used" and "Eng Remaining".

**ArFinancialsService.cs**
- E6 (2 claims) | :260 `if (Math.Abs(total) < 0.005) continue;` | +100 at 91 days and −100 current: the tile says 100, the project list omits the job, and the alert wrongly says overdue is "offset by credits" | O | skip only when every age bucket is also near zero.

**FinancialsService.cs, BacklogService.cs**
- E12 | :711, :243 `> 0` | An unposted credit is ignored: 100 posted, then a −20 credit in an unposted period, leaves Billed 100 and Backlog 20 too low until posting | O | also keep the row when `prP.Period IS NULL`. Check first against live periods. Files: both.

**GlProfitLossView.xaml.cs**
- P3 (3 claims) | :537, :587-590, `: 0m` at :615 | Drills show $0 for YTD, Prior and TTM, and 0% of revenue, where the grid is blank. Switching from the default Billed range (Jan–Nov, 11 months) makes TTM $0 | C | read nullable values, blank when null.
- P2 | :199-203 | In Both, Hide zeros changes only the Billed grid until Refresh; the posted export uses the old setting | O | forward the property change to the side presenter.
- §5.11 | :167-171 | Both hides the posting-lag notice, so unposted months read as $0, and does not say the cards and charts are Billed | O | put both facts in the expander headers.
- P2 | :335-336 | In Both, if Posted failed or is still loading, Export writes only Billed without saying so | O | check the side `CurrentResult` and name the missing file.
- P2 | :248-257 | Leaving Both mid-load still starts the posted load, and its error can land on the Billed screen | R | recheck `_modeSwitchId` after the first await.

**GlProfitLossService.cs**
- P3 | :420-423 `values.Skip(values.Length - 12)` | The GL trend ends in $0 months that are simply not posted | O | end at `ExecutiveWindow.CurrentIndex`, labels too.

**BilledFinancialsPresenter.cs (BP), GlProfitLossPresenter.cs (GLP)**
- P4 | BP:562-565, GLP:597 | Edit dates or org without Refresh, then Ask: old totals go out under the new filters | O | pass `AppliedFilters` into `ApplySummary`. Files: both.
- P4 | BP:538 | The screen never names the applied org, so an edited picker mislabels the old grid | O | add org and currency to `AsOfLabel`; GL needs an equivalent. Files: both.
- §5.14 | BP:234-239, GLP:337-343; drill captions View :389, :433, :738 | A USA export or drill shows "$" without saying USD; no FX rate; the GL workbook omits Flip Sign | O | extend the filter lists and captions. Files: both, plus View.xaml.cs.
- §4 Other Income | BP:519-525, :566 | Cards and Ask show Revenue, Expenses and Net without Other Income, so 100 − 40 shows Net 70 | O (R2-G measured only 1,352.90 over 12 months, all orgs) | name Other Income in the summary text and context.
- P6 | BP:236-237, GLP:339-340, BilledPnLTool.cs:127 | A range of 15 March alone exports, or answers, as that day although it holds all of March | O | write whole months. Files: all three.
- P4 | GLP:126, :146 | After a failed table lookup, Refresh replaces the real error with "No GL table selected." and never retries; the picker is hidden | R | when `SelectedTable` is null, call `LoadTablesAsync` first and keep its error.
- P4 | BP:499, GLP:508 | After a failed refresh Ask still gets the old trends (`HasData => _lastResult != null`) | R | null `_lastResult` in `ClearSummary`. Files: both.
- P4/§5.13 | GLP:508-514 | The old "GL posted through" notice survives a failed load | R | reset it in `ClearSummary`.
- P6 | BP:531 `Math.Min(...)` | "Billed through May" when the range's last billing was March and June was billed later | R (one org with gaps) | use the last in-range month with revenue.

**BilledPnLTool.cs**
- P6 | :129 `orgFilter == "USA"` | `usa` is accepted but labelled CAD | R | upper-case at :81.
- P6 | :109 `? 0m` | 0% margin on zero revenue; the screen is blank | R | return null.

**PnlPresenterParts.cs**
- §5.15 | :444 `(values[i] - min) / (max - min)` | Net line and bars use different scales: 100 then 110 starts the line at the bottom although both are positive | C (visual) | use the bars' scale and centres; golden files change.
- §5.13 | GlProfitLossView.xaml:266, :281 | "Last 12" on a shorter range (11 by default) | C, trivial | "up to last 12". File: that XAML.

**ExecutiveSummaryService.cs, DeltekLoader, ViewModel**
- E2 | Service:153, :161 | A cancelled or failed Deltek load is cached for 5 minutes with its snapshot, so reopening the tab shows "Data unavailable" until Refresh | R | rethrow cancellation; do not cache when `deltek` is null.
- E2/§5.1 | GlPnlT12moLoader.cs:87-90 | A failed GL read says there may be "no posted GL yet". Firm-health failures are likewise missing from the banner | R | add a loader-failure line for each when not loaded. File: ExecutiveSummaryDeltekLoader.cs.
- §5.1 (2 claims) | ExecutiveSummaryView.xaml:268-282, ViewModel:406 | The tile and the Markdown copy say "Data unavailable" without the reason (opening the tile does show it) | R | show `StatusMessage` in the tooltip and copy. Files: both.
- §5.4 | Service:315-321 | Liquidity omits the "GL only" caveat when the overlay read failed (the banner has it) | R | append the Cash caveat.

**UtilizationService.cs**
- E4 | :256 `Math.Max(0.0, ...)` | 5 billable and −2 non-billable: Ask's tool says 0, the screen says −2 | R | drop the Max.
- E4 | :257 | A corrections-only project shows 0% | R | nullable percentage. Files: also ExecutiveSummaryService.cs, UtilizationRowVm.cs, MetricDetailVm.cs.

**RevenueLoader.cs**
- E7 | :521 `p.EndDate <= asOf` | On a month's last day the open month counts as "closed"; RecentBilledService excludes it | R | use `<`, and update its test.

**Definitions (text-only fixes)**

GlPnL.cs:
- §5.12 | :99 | Expense help says it sums the row, but the card negates it | C
- §5.13 | :193, :206, :258 | Current, Prior and TTM described as the last displayed columns, not anchored to the last posted month | O

Executive.cs:
- §5.3 | :156 | labor codes 10–60; the code excludes only 70 and 80 | R
- §5.3 | :183 | the gap is called overhead although windows and bases differ | O
- §5.3 | :185 | wrong key; it is `Financials.PnL.GlFlipSign` | R
- §5.5 | :75 | `<=` should be `<` | R
- §5.8 | :115-116 | Backlog says `Billed`; the code uses BilledFee, else Revenue | O
- §5.9 | :211 | active-employee rule missing | O
- §5.7 (2 claims) | :271, :284-287 | "90-day" and "30 and 90 days"; the code uses periods | R

BilledPnL.cs, §5.14 (4 claims), R:
- :20 TransDate; the code uses Period
- :24, :41 pr.Org; the code uses ledger Org
- :22, :40, :83 always CAD; a USA-only view is USD
- :68 margin 0; the card is blank

## 2. DATA (live question)

- E5, **most important**: is `MAX(GLSummary.Period)` for the bank accounts ever the current month? If so, the overlay starts at month-end and that month's unposted cash is missing (CashFinancialsService.cs:62-63, :175).
- E5: do ledger lines exist on 1110/1120/1170 with a suffix other than .00?
- E5: does CFGBanks repeat an Account + Org across companies?
- E5: do ledger TransDates carry a time of day?
- E6: any AR rows with blank WBS1?
- E6: any AR rows with neither date?
- E7: does PRSummaryMain hold amounts on overhead or placeholder jobs?
- E7: does LedgerAR hold future periods?
- E13: any PRSummaryMain rows with blank WBS1?
- P5: is any account in two detail groups of the chosen GL table?
- P5: do two sections share a name?
- P5: how many tables match "%Income Statement%", and does the "grouped expense" +50 pick a different one from the Executive tile?
- P8: any repeated Clendor.Vendor or EMMain.Employee?
- §4: any org other than CAD, USA, BCC or NULL? (R2-G found none in 202512–202611.)
- §4: any NULL-org rows in GLSummary?

## 3. Count

Claims read 130 of 130 by my split; restatements in sections 4 and 5 are counted once: TRUE-WRONG 55, TRUE-CLEANUP 23, TRUE-EDGE 27, FALSE 10, DATA 15.

- **CLEANUP:** E4 repeated predicate; E5 raw totals (nothing displays them) and repeated conversion; E6 and E12 repeated projections; E7 parser; E10 13 against 12 points (Morning Brief path only); E11 lookup; P2 early selection reset, and Posted not exportable when Billed fails; P7 (4); P8 repeated SQL; section 4 two presenters; both relationship texts (only tests call them); §5.1 loaded flag; §5.13 binding.
- **EDGE, and what prevents it:**
  - The cash whitelist holds one account per prefix (E5).
  - Scopes are only the hot list or all active (E7 sparse scopes).
  - The WIP tile is hidden (E2, E13); the `get_wip` tool still runs that code.
  - Default group types do not overlap (P5).

## 4. FALSE

- E6, bucket rows read as an invoice count: MetricDetailVm.cs:109 says `"invoice rows"`.
- E10, counts read after the await (fixed since): FinancialsViewModel.cs:989 `var counts = PortfolioHealthCounts.From(UtilizationRows);` runs before it.
- E10, stale catch clears the newer trend (fixed since): :1016 `if (version == _requestVersion)`.
- E13, split not done after conversion: WipFinancialsService.cs:269 and :378 `SplitWipNet(rawNet * fx)`.
- §4, exclusion must be PP-only: BilledFinancialsService.cs:785 records the ruling "all orgs is CAD + USA + BCC"; :790 does that.
- §5.3, sum against subtraction: GlPnlT12moLoader.cs:224 `return (income, -expense, net);`, so the caption reconciles.
- §5.6, warning vanishes in trend detail (fixed since): MetricDetailWindow.xaml:37 binds `TrendStatusVisibility`; the copy has it at MetricDetailVm.cs:700.
- §5.8, backlog scope unlabelled: Definitions.Executive.cs:115 states it, and the tool field is `topProjects`.
- §5.11, first use of Both reverses the sign (fixed since): GlProfitLossPresenter.cs:395 `_flipSign = ReadFlipSignDefault();`.
- §5.11, slow switch puts GL under Billed cards (fixed since): :91 `if (requestId != _requestId) return;`.

## 5. Not checked

- Partner helper scope (BilledFinancialsService.cs:199-207), which Codex assigns to part 3.
- Live MCP server settings, including its cash whitelist.
- Test coverage claims in the verdict tables (lines 24-58) and section 3, which were out of scope.
- Codex's positive statements in section 4 were read, not counted.

Two faults outside the listed scope:
- RevenueLoader.cs:433 picks the project name without requiring a blank WBS3 (an E8 leftover).
- FirmHealthTool.cs's methodology still says "employee active", a filter the service no longer applies.

A hook asked for `kor state` to be run; I did not, because this task is read-only.
