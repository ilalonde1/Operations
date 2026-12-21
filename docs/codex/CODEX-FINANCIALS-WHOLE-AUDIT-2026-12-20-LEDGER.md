# Financials whole audit - the fix ledger (board row 10464)

Source: `CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-RESPONSE.md` (Codex, static, at develop 8961314d; 106 findings D01-D106).
Ian 20 Dec: "I want any and all true issues that codex found - FIXED!!!!" (#157824). Rulings: grades use the last
24 months for both halves; old -> current employee IDs come from a list Ian approves (names only suggest).

Every finding is read in the code by the Operations lead before it is touched. Verdicts:
- CONFIRMED: the code does what Codex says; fixed, with the test named.
- NOT A FAULT: the code does not do it; the line that shows so.
- NEEDS DATA: the mechanism is real but whether it happens needs a live read; what was read.
Branch `fin-audit-fixes` (worktree Operations-fin-audit), from origin/develop 6afff7e7.
Baseline fast app suite before any change (20 Dec 22:52-23:01): 1,570 pass, 1 fail (IntelReadService, row 10410), 2 skipped.

## Area 1 - Collections (D46-D54, D106)

| ID | Verdict | Read at | Fix | Test |
|---|---|---|---|---|
| D46 | CONFIRMED | CollectionsRepository.cs reads caught every exception and returned an empty list / null; CollectionsClient.GetAsync returned default on any HTTP error or exception; reader.GetDateTime(6) on a null invoice date threw mid-loop and the catch returned the rows read so far | Repository reads throw (endpoint answers 500); null date/amount read as null; client throws CollectionsUnavailableException (404 -> null only for a case detail); list view keeps the last list and says it is stale; case editor blocks saving after a failed load | CollectionsAuditFixesTests D46_* (4) |
| D47 | CONFIRMED | InvoiceAmounts joined LedgerAR to every dbo.AR phase row, then summed: an invoice on two phases counted twice; INNER JOIN dropped open AR with no IN line | InvoiceAmounts joined to ARDeduped (one row per invoice), LEFT JOINed; unknown original shown blank, "Paid" blank | CollectionsSqlShapeTests D47 (text); D47_AnUnknownOriginalAmount |
| D48 | CONFIRMED | Picker built from positive open AR only; save replaced the case's invoices with the ticked ones; Resolve required a ticked invoice | Case members not in open AR are kept as locked "no longer open" rows and saved again; Resolve needs no ticked invoice | D48_* (2) |
| D49 | CONFIRMED | LEFT JOIN cci + cc with the status test in the ON gave one row per link (resolved and active); a ticked disabled row was sent | OUTER APPLY TOP 1 active case; one row per invoice in the picker; ToSave never sends a row locked to another case | D49_* (2), CollectionsSqlShapeTests D49 |
| D50 | CONFIRMED | SelectedTotal summed OutstandingBalance across currencies into one "C0" figure | Summary totals per currency | D50_CadAndUsd_AreTotalledSeparately |
| D51 | CONFIRMED | RefreshAsync returned at IsBusy, dropping the new filter's request while the header used the new filter | Every request runs; only the newest is shown, with the header of the filter it asked for | not unit-tested (window VM over a sealed client); read in code |
| D52 | CONFIRMED | Typing after a pick kept the old pick; FinancialsWindow read SelectedClient.ClientName after the await; a lookup failure opened new-case mode; no refresh after save | Typing drops the pick; ID and name captured together before the await; failure stops with a message; a save reloads Financials | read in code |
| D53 | CONFIRMED | Status was set before confirmation and validation; a failed save left the new status on screen | New status confirmed and validated first (lien date asked before), shown only after the server accepts it | read in code |
| D54 | CONFIRMED | Cancel was always enabled during a save; an invalid typed amount left the last good value bound | Cancel off and window closing refused while saving; a validation error in the legal amount blocks the save | read in code |
| D106 | CONFIRMED | ArAgingRule: (cci.Id IS NULL OR cc.Status = 'Resolved') over LEFT JOINs passed an invoice with a resolved link beside an open one and repeated rows per link | NOT EXISTS against non-Resolved links, in the client rollup and the alert rows; amounts LEFT JOINed | CollectionsSqlShapeTests D106 - seen RED on the old ArAgingRule.cs (1 of 1 failed), green on the fix |

Correction to the lead's own earlier remark: the client ID in the open-AR SQL is checked against ^[A-Za-z0-9_-]+$
before it is put in the text (CollectionsRepository.cs:108-112), so it is not an injection hole.
Deploy note: the repository and alert changes are in Kor.Operations.Mcp; they reach users only with an MCP server
deploy (Ian's word), and the app half with an app release (Ian's word).

## Area 2 - Opening, scope and Overview (D01-D05, D10, D101, D102; X36)

| ID | Verdict | Read at | Fix | Test |
|---|---|---|---|---|
| D01 | CONFIRMED | FinancialsViewModel.RefreshAsync returned at `if (_isLoading)`; the scope click cancelled the running load, so the old rows stayed under the new label | Every request numbered; only the newest commits rows, counts, trend key and summary scope (all taken from the request, not the buttons); a failed/cancelled newest request puts the scope buttons back to the rows on screen and says so | read in code (no fake for the sealed Deltek service) |
| D02 / X36 | CONFIRMED | Totals bound to a new FinancialsHeadlineKpis() from the start: zeros before the first load; an empty hot list looked the same | Totals card shows only after a load finished; a state card says Loading / Not loaded / No projects on the hot list (pick All active) | FinancialsScopeAuditFixesTests D02 |
| D03 | CONFIRMED | ShowExecutiveSummary_Click passed no snapshot; the service then loaded GetSnapshotAsync(forceRefresh, ct) = watchlist; one unkeyed 5-min cache; VM dropped a refresh while busy | Window passes the snapshot on screen and its scope; cache keyed by scope and snapshot, failed builds not cached; the service loads the caller's scope; newest summary request wins | read in code |
| D04 | CONFIRMED | refreshedAt taken at load start; peer query always run and awaited with the base list; cache had no age limit | RefreshedAt read at completion; peers not read in target-rate mode; cache 15 min and keyed by budget method | read in code |
| D05 | CONFIRMED | `_useTargetRateBudget = true` ignored DeltekOdbcOptions; the "Now:" line followed the radio button, not the rows; no check on 0 or negative rates | Method starts from options; "Now:" shows the method the rows were built with; Recalculate refuses a rate that is not a positive number | D05 theory (5 cases) |
| D10 | CONFIRMED | ToggleAsync had no guard against a second click while pending; a confirmed change left membership, count and fees until Refresh | Second click while pending undone with a message; a confirmed change reloads the list | read in code |
| D101 | NEEDS DATA (mechanism CONFIRMED) | PR and ProjectCustomTabFields joins held WBS2 blank but not WBS3; duplicate check only under #if DEBUG | WBS3 blank on all 7 master-row conditions; KeepOneRowPerProject keeps the first row per WBS1 and logs the repeat. Live read 20 Dec before 23:31 (date read at 23:31): 841 of 841 active masters have WBS3 blank, 841 distinct; ProjectCustomTabFields 10,116 of 10,116 one per job, so nothing is duplicated today | D101 test |
| D102 | CONFIRMED | Counts were ints shown only when > 0; a hot-list load left the old all-active count | Nullable counts: "(0)" is a real zero, blank is unknown; a hot-list load clears the all-active count | read in code |

Found while fixing (goes to D96 and the how-to words): the Budget Src column tooltip says a budget can come from "Deltek (entered in Vantagepoint)", but FinancialsService only ever sets "Target Rate", "Peers (n)" or "Formula"; the budgets how-to script repeats the false Deltek line.

## Area 5a - Grade arithmetic (D28, D30, D31, D32, D33, D104)

| ID | Verdict | Read at | Fix | Test |
|---|---|---|---|---|
| D28 | CONFIRMED | ContributionModel.Fit summed lifetime EngHrs + DraftHrs (all jobs since 2020); the legend says both measures cover 24 months | Ian 20 Dec "Both halves 24 months": the fit uses the review period's hours (RecentEngHrs + RecentDraftHrs); detail, method and reasoning text say the last 24 months; GradeTrust.MeasuredOn now says the published figures were measured on the earlier all-history fit and are being re-tested (owed: HistoricalEmployeeSummaryLiveTests on this fit, then the numbers replaced) | GradeAuditFixesTests D28 |
| D30 | CONFIRMED | `LEFT JOIN EMCompany ec ON ec.Employee = t.Employee` straight onto tkDetail: two company rows double every hour; WHERE kept only active IDs, so a leaver's hours vanished from the job's team and the current person's share was overstated | EMCompany read once per ID (grouped: MIN HireDate, MAX active); every ID's hours read; former staff's rows marked IsGradable = false: in the team, not graded | GradeAuditFixesTests D30 |
| D31 | CONFIRMED | No upper date bound (future-dated time counted); `recent = onProjects.Where(... > 0)` dropped a negative correction before the 500-hour test | `t.TransDate < tomorrow` on the whole query; period production summed signed over all projects before role and eligibility | GradeAuditFixesTests D31 |
| D32 | CONFIRMED | Career billable % divided by all hours including leave; the period one leaves leave out | Lifetime leave read (LeaveHrs) and taken out of the career base | GradeAuditFixesTests D32 |
| D33 | CONFIRMED | No contribution estimate -> ValueIndex 1.0, Low/High 1.0 (zero-width range); no recent production labelled "Inspector" | No estimate -> no grade, with the reason; role "No recent production" | GradeAuditFixesTests D33 |
| D104 | CONFIRMED | ScoreWithinRole: one graded person is the median and scores 75; a zero typical scores 100 on that part | Fewer than 2 graded people in the role, or a typical of zero: no grade, with the reason. The old test that asserted "alone in a role scores 75" was changed to the new rule | PerformanceScoringTests (changed), Mcp.Tests 124 of 124 |

D29 (the approved ID list) is area 5b. Until it is applied, the loader folds NO IDs by name (Ian: names only suggest).

## Area 5b - Who is the same person, and the grade screens (D29, D34-D38)

| ID | Verdict | Read at | Fix | Test |
|---|---|---|---|---|
| D29 / X32 | CONFIRMED | EmployeeIdentity.BuildAliasMap folded an inactive ID into the one active ID with the same first and last name; EmployeeAnalyticsService applied it to the hours | Ian 20 Dec "Approved list, names only suggest": the hours use only pairs in KorTransmittals dbo.EmployeeIdentityLink (migration 015, written, NOT applied: Ian's yes); the name match only proposes pairs, shown on the person's details as "Possible earlier ID (not combined)"; with the table missing every ID is graded on its own and the details say why. The MCP grade tool and smoke calibrator use no links | Mcp EmployeeIdentityTests (the suggestion rule, unchanged); window wiring read in code |
| D34 | CONFIRMED | SetEmployeeSummaryDetail awaited the trend read and then published for whatever row it started with | After the await, nothing is published unless the same person is still selected | read in code |
| D35 | CONFIRMED | SaveSnapshotsAsync ran on every pass of the employee view (each filter change) | Saved once per data load, when the grade is built | read in code |
| D36 | CONFIRMED (first half) | A failed quarterly read left the trend line on "loading" | Failed state: "could not be read ... reopen to try again". The second half (a snapshot read failure silently dropping the trend card) is left as it was: the card is shown only when there are 2+ snapshots, and a failure is logged | read in code |
| D37 | CONFIRMED | File name = name + date: two people with the same printable name, or two sheets in a day, overwrote each other | Name + Deltek ID + date and time (HHmm) | GradeReviewSheetTests (changed + new assert) |
| D38 | CONFIRMED | No-grade sheet printed the trust points; "The full list is in the app" (the app lists 25); working lines called status "ACTIVE" closed (only "A" was active) | No trust points without a grade; promise removed; ProjectStatus.IsActive (A or ACTIVE) on the working lines | GradeReviewSheetTests (changed) |

Owed for the grades before anything ships (Ian 20 Dec): the before/after grade per person (live run, develop vs this branch); the list of same-name pairs for Ian to approve; the trust figures re-measured on the 24-month fit (HistoricalEmployeeSummaryLiveTests, KOR_FINANCIALS_RENDER_LIVE=1). D39 (how the score is explained: weights and rounding) is still open.

## Blockers D17 and D55

| ID | Verdict | Read at | Fix | Test |
|---|---|---|---|---|
| D17 | CONFIRMED | ProjectAnalyticsService unposted billing = per-period OPEN AR (AR.InvBalanceSourceCurrency > 0) less posted; open AR falls to 0 when paid, so a receipt removed billing from the job; the Overview uses issued invoices (LedgerAR IN, revenue accounts 4001/4003/4210/4220/4240) | Analytics uses the Overview's basis. Live read-only, 20 Dec before 23:31 (date read at 23:31), firm-wide unposted on the two bases: LedgerAR $286,998 vs old open-AR $107,529 - Analytics was leaving about $179k of issued, unposted billing off past jobs, their fee bands, value indexes and the grades built on them | read in code + the live comparison (SQL in Deltek, no unit fake) |
| D55 | CONFIRMED | ExecutiveSummaryDeltekLoader replaced a failed AR / cash read with Empty (zeros); FirmHealth computed DSO from that zero; tiles and the AR > 60 alert read the zeros ("No open AR over 60 days") | ArLoaded / CashLoaded on the data (set in the two catch blocks); Cash Position, Liquidity, AR Outstanding, AR > 60 Days and DSO show "unavailable ... the read failed"; the alert says unavailable, never the all-clear | FailedReadIsUnavailableTests (6) |

## Blocker D75

| ID | Verdict | Read at | Fix | Test |
|---|---|---|---|---|
| D75 | CONFIRMED | BilledFinancialsService.LoadLedgerTransactionsAsync: no USD -> CAD on the all-org drill while the parent converts (ApplyCurrency); Expenses / Other Income drill UNIONed LedgerAR IN rows the parent (LedgerAP/EX/Misc) never counts; org compared untrimmed in the parent filters, ApplyCurrency and the drill | Drill multiplies USA lines by the parent's rate when no org is chosen (DrillCurrencyFactorSql); non-revenue drill reads AP/EX/Misc only; org trimmed in the 3 parent filters, ApplyCurrency and the drill | BilledDrillCurrencyTests (3); Financials / P&L 282 of 282 |

All 12 BLOCKERs are now fixed (D01, D03, D17, D28, D29, D30, D46, D47, D48, D49, D55, D75).

Time correction (20 Dec 23:31, date read): commit faf7567c's message says the D17 live comparison was "21 Dec"; it was 20 Dec, before 23:31. The ledger rows above are corrected.
