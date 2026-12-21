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
