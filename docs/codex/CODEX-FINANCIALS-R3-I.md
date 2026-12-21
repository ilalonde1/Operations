# Financials round 3, worker fin-r3i - the Billed and Posted P&L

Board row 10464. Brief: Framework/lanes/2026-12-21/BRIEF-FIN-R3-I-PNL.md. Branch fin-r3i from 2e865a55. Started 14:44, code committed 14:58
(21 Dec 2026, off `date`); minutes were not measured per item. "Test" names are in the App test project; T1 = PnlLabelsAndDrillsTests.
Commits: aa7abb09 (trend), 7258c2c2 (net line), 9aa196ed (screens, drills, exports, Ask), 38639219 (MCP tool), 8cf4fcfe (wording).

Searched before writing (whole repo or the App / Business / Mcp projects): "USD", "CAD per USD", "FxNote", "BasisText" for an existing currency
label (none for the P&L); OrgFx (IsUsaOrg, ParseUsdToCadRate), PrSummaryPeriod.Label, FinancialPostingPeriodLabels and
GlProfitLossService.ExecutiveWindow exist and are used. New shared text went into PnlPresenterParts, once for both screens.

| # | Item | Verdict | Read at (2e865a55) | Fix | Test (failed before) |
|---|---|---|---|---|---|
| 1 | P3 posted drills show $0 / 0% where the grid is blank | FIXED | GlProfitLossView.xaml.cs:537, 583-590, 614 | ReadNullable; blank Prior, YTD, TTM, % rev; caption leaves YTD out | T1.ThePostedBreakdown_LeavesBlank... (yes: "[$0] [$0] [$0] [0.0%]"); caption read in code |
| 1 | P2 Hide zeros in Both | FIXED | :199-203 | the Billed box's change goes to the posted side at once | read in code (WPF) |
| 1 | 5.11 Both hides the posted notice, cards not said to be Billed | FIXED | :162-171 | both facts in the two headers | read in code |
| 1 | P2 Export in Both writes only Billed in silence | FIXED | :331-338 | message names the missing workbook before the Billed export | read in code |
| 1 | P2 leaving Both during a load | FIXED | :238-266 | switch number rechecked after each await | read in code |
| 2 | P3 posted trend ends in unposted $0 months | FIXED | GlProfitLossService.cs:201-204, 410-433 | TrendMonths ends at ExecutiveWindow's Current, labels too | PnlAuditW4Tests.ThePostedTrend_EndsAtTheLastPostedMonth (yes, on the old rule: (2, 14) for (0, 12)) |
| 3 | P4 Ask sends old totals under edited filters | FIXED | BilledFinancialsPresenter.cs:562-565, GlProfitLossPresenter.cs:597 | ApplySummary takes the org the result was built with; months from the result | T1.TheBilledAskText..., T1.ThePostedAskText... (yes) |
| 3 | P4 org and currency not on the screen | FIXED | BP:538; GL had no label | AsOfLabel on both screens | same two tests (yes) |
| 3 | P4 Ask keeps old trends after a failed load | FIXED | BP:499, GLP:508 | ClearSummary drops the result | T1.AClear_LeavesNothingForAsk... (yes) |
| 3 | P4/5.13 old "GL posted through" after a failed load | FIXED | GLP:508-514 | reset in ClearSummary | same test (written with the item; the run stopped at its first assertion, on the Billed side) |
| 3 | P4 failed table lookup never retried | FIXED | GLP:87-93, 143-148 | RefreshAsync looks it up when none is held, keeps its error; the first load uses the same path | T1.APostedRefresh_AfterAFailedTableLookup... (yes) |
| 4 | 5.14 currency, FX rate, Flip Sign on exports and drills | FIXED | BP:234-239, GLP:337-343, View :389, :433, :525, :539, :738 | workbook row 2 and all 5 drill captions | T1.TheBilledWorkbook..., T1.ThePostedWorkbook... (yes); captions read in code |
| 5 | Other Income missing from the Billed cards and Ask | FIXED | BP:519-525, 566 | "includes Other Income $10" under Net Income (hidden when it rounds to $0); always in Ask | T1.OtherIncome_IsNamed... (yes) |
| 6 | P6 one-day range exported as that day | FIXED | BP:236-237, GLP:339-340, BilledPnLTool.cs:127 | whole months in the workbook, its file name, Ask and the tool | the two workbook tests (yes); file name and tool read in code |
| 6 | P6 "billed through" names an unbilled month | FIXED | BP:529-532 | the last month in the range with revenue | T1.BilledThrough... (yes) |
| 6 | P6 tool: 'usa' labelled CAD | FIXED | BilledPnLTool.cs:81, 129 | upper-cased; OrgFx.IsUsaOrg | read in code (needs live Deltek) |
| 6 | P6 tool: 0% margin on no revenue | FIXED | BilledPnLTool.cs:109 | null, same $0.01 floor as the card | read in code |
| 7 | 5.15 net line on another scale than its bars | FIXED | PnlPresenterParts.cs:420-475 | one NetScale for line and bars | PnlPresenterDifferentialTests.TheNetLine_RunsThroughTheEndOfEachBar (yes) |
| 7 | 5.13 "Last 12" on shorter ranges | FIXED | GlProfitLossView.xaml:266, 281 | "up to last 12" | wording |
| 8 | 5.12 expense help against the card's sign | FIXED | Definitions.GlPnL.cs:99 | says the posted card turns the sign | wording |
| 8 | 5.13 Current, Prior, TTM described as last columns | FIXED | :193, 206, 258 | tied to the last posted / billed month; blank rules | wording |
| 8 | 5.14 Billed texts: TransDate, pr.Org, always CAD, margin 0 | FIXED | Definitions.BilledPnL.cs:20-83 | Period, ledger Org, USA view in USD, margin blank | wording |
| 8 | Org-NULL, Revenue and Expenses definitions | FIXED | same | blank Org left out of all orgs, as OrgPredicateSql does | wording |
| 8 | Org-NULL, tool methodology | FIXED | BilledPnLTool.cs:135-141 | same, with Period and currency | wording |
| 8 | D76 "Net = Revenue - Expenses" | FIXED | FinancialMetricDefinitions.cs:284-285 | both notes include Other Income | wording |

Also corrected in the same texts, not in the review: MoM % and % of Revenue were described with an absolute divisor the code does not use; the date range
said only months found in GLSummary are shown (every month in the range is); the Org text did not say what (All) or USA is in.

## Golden text changes (PnlPresenterGolden)
- billed.txt, 7258c2c2: 3 Polyline lines (net line on the bars' scale). 9aa196ed, 14 lines: 3 AsOfLabel (org, currency), 9 Ask lines (org and
  currency; range from the result, "whole months"; Other Income), 2 workbook row 2 (Currency).
- gl.txt, 7258c2c2: 3 Polyline lines. 9aa196ed: 3 Ask range lines became 6 (org line, range line), 2 workbook row 2 (Flip Sign, Currency).
- Existing tests changed: ApplySummary's new org argument in FinancialAsOfLabelTests, PnlAuditW4Tests, PnlPresenterDifferentialTests; the
  as-of label's expected words in BilledAsOfLabel_HasNoLeadingSpace_WhenNothingIsBilled.

## Left for others
- GlPnLTool.cs's same three faults: given to this worker by the lead, fixed as item 26 below.
- Noted, not changed: the Billed trend still ends at the range's last month. Its expenses can be real after the last billed month, and the review
  lists only the posted trend.

Not checked: nothing here was seen in the running app (no app start) and no live Deltek read was made. The headers in Both can be long; how they
look at a narrow window was not seen. A hook asked for `kor state`; not run, the common rules forbid it. No guard refused a step.

DONE 21 Dec 2026 14:58: 25 of 25 items with a verdict; 25 fixed; commits aa7abb09..8cf4fcfe; App 767 of 767, Mcp 129 of 129

## Item 26, added by the lead: get_gl_pnl, and one copy for both P&L tools
| # | Item | Verdict | Read at | Fix | Test (failed before) |
|---|---|---|---|---|---|
| 26 | get_gl_pnl: 'usa' labelled CAD; margin 0 on no revenue; period is the days asked for | FIXED (861a389f) | GlPnLTool.cs:82, 139, 179-181 | new PnLToolRules (org check and spelling, currency, margin, whole-month period); both tools call it and keep no copy | Mcp.Tests PnLToolAnswerTests, 14 cases over both tools: 4 failed before, all get_gl_pnl; the get_billed_pnl cases passed (fixed in 38639219) |

- Searched: KORUSA, ToUpperInvariant, IsUsaOrg, the month-end arithmetic and margin across Kor.Operations.Mcp: no shared helper; the org check was
  written out in these two tools only. OrgFx.IsUsaOrg is reused.
- How it is tested: the services are sealed and open Deltek, so they cannot be faked. Each tool got an internal constructor that takes its read
  as a delegate; the public one passes the service's method. The tests call the real public tool method and read its JSON. The three get_billed_pnl
  items above marked "read in code" are now covered by these tests. Not covered: the GL table lookup when no table is given.
- NEW, not changed (outside the three faults): get_gl_pnl's description and methodology say "expenses positive", but it reads with flipSign: true, and
  a flipped GL expense (a debit) is negative, so totals.expenses comes back negative (net = revenue + expenses). Read in code, not on live data.
  Either the words or the sign is wrong; the lead's call.

DONE 21 Dec 2026 15:03: 26 of 26 items with a verdict; 26 fixed; commits aa7abb09..861a389f; App 767 of 767 (at 8cf4fcfe; after item 26 only ToolDefinitionDrift re-run, 52 of 52), Mcp 143 of 143

## Item 27, added by the lead: get_gl_pnl's expenses
| # | Item | Verdict | Read at | Fix | Test (failed before) |
|---|---|---|---|---|---|
| 27 | get_gl_pnl says expenses are positive and returns them negative | FIXED (a9037882) | GlPnLTool.cs:117, 122-147, 164-171 | totals.expenses and topExpenseAccounts are positive spend, a credit negative; net and margin unchanged; "Net = Revenue - Expenses" in the methodology | PnLToolAnswerTests.Expenses_ArePositiveSpend..., both tools (yes for get_gl_pnl: -380 for 380) |

- No per-period expense series exists in this answer, so none was changed.
- Ranking: by size without sign, unchanged and the same as get_billed_pnl; spends of 300 and 100 and a credit of 20 come back in that order. A credit
  larger than every spend would still be listed first, in both tools.
- AskService.cs (fin-r3k's, not touched): line 1016 says "revenue positive, expenses positive", which is now true. Nothing to change.
- Kor.Operations.Mcp.Smoke GlPnLCadCalibrator takes the absolute value, so its expected figure is unchanged; the smoke run was not made.
- My own fault, found while reading AskService.cs:1015: that text passes no org only when the screen says "all orgs", and 9aa196ed had changed the
  words to "All (CAD, USA, BCC)". Fixed in 1cf6c1dc, "Org filter: all orgs (CAD, USA, BCC)"; the new assertion in T1.OtherIncome_IsNamed... failed before.

DONE 21 Dec 2026 15:07: 27 of 27 items with a verdict; 27 fixed; commits aa7abb09..1cf6c1dc; App 767 of 767, Mcp 145 of 145
