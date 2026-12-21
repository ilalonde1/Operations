# CODEX - Financials: second review of the audit fixes, before V42 goes to every PC, 21 Dec 2026

WARNING, read first: this brief was written by a Claude session (the Operations lead), a potentially distrusted source (Ian,
18 Nov, #133998). Verify every fact it states against the code before you rely on it; where the brief and the code disagree,
the code wins and you say so.

READ-ONLY. Write nothing but your response file. No builds, no tests that need the network, no Deltek or SQL reads, no app
runs, nothing on any other PC or share. Ian runs you; report to him.

WHY: on 20 Dec you audited Financials (CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-RESPONSE.md, 106 findings D01-D106). Claude
sessions then fixed them, added four standing "class checks", built Ian's rulings, and fixed what the checks found. Ian, 21 Dec:
"I'm going to get another codex review on financials before we publish". The app (V42) then goes to every PC with the app and
Financials opens to all seven partners. This review decides whether the fixes are right and complete.

## Pinned code (read these exact commits)
- FIXED: Operations branch fin-audit-fixes at a9f54ef8 (pinned 21 Dec 13:41; 177 files changed since 8961314d, +13,937 / -3,173 lines).
- BEFORE: 8961314d (the code you audited on 20 Dec).
Read with `git show <sha>:<path>`, search with `git grep <pattern> <sha>`, compare with `git diff 8961314d <sha> -- <path>`.
Never fetch, pull or read the working folder's files directly. Scope: the same files as the 20 Dec audit (its brief,
CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20.md, "Pinned code"), plus every file `git diff --stat 8961314d <sha>` lists. Count the
files you read as X of Y of the diff.

The record of what was done (claims to check, not facts): docs/codex/CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-LEDGER.md and
-LEDGER-W1..W4.md (a verdict per finding), CODEX-FINANCIALS-CLASS-CHECK-C1..C4.md (the class checks), CODEX-FINANCIALS-R2-A..G.md
(round 2). Ian's rulings (verbatim in the brain records named): D76 an Other Income credit counts as income (#157838); D18 the
Analytics budget follows the Overview, USD converted to CAD before dividing by the CAD target rate (#157839); D22 drafting
managers scored on drafting hours (#157839); D73 Partner Financials compares the same months of the prior year, one stated FX
rate (#157839); the Billed P&L all-orgs view leaves out Org-NULL payroll (PP) rows as the GL does, and the Billed and GL P&L
presenters are one implementation with net-trend bars at 0.55 opacity (#157864); grades use the last 24 months for both halves,
and earlier employee IDs combine only through a list Ian approves (#157824).

## Your five tasks
1. EVERY VERDICT. For each of D01-D106: is the ledger's verdict true at the FIXED sha? FIXED - the fault is gone (file:line)
   and the test named would fail on 8961314d; PARTLY - what is left; NOT FIXED; or a NOT A FAULT / DECISION verdict you
   disagree with, and why. Count as X of 106.
2. REGRESSIONS AND DUPLICATES. Every place the fixes made something worse: a number that changed when it should not have, a
   new swallowed exception or silent zero, a new second copy of a rule, formula, query fragment or text (Ian 20-21 Dec: no
   parallel duplicates; "No duplication of code - no regression"), a fix that applied a rule in one path and missed another
   path computing the same figure. Severity, file:line, the input that breaks it, the smallest fix.
3. THE FOUR CLASS CHECKS (Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/ClassChecks/). For each: can it fail?
   Does it enumerate its class from the code, or only a hand-picked list? Name a same-class fault, present or plausible, it
   would NOT catch, and say whether its own summary admits that. Name every known-failure / known-list entry still held and
   whether it should be.
4. IAN'S RULINGS. Each one built exactly as he said, in every path that shows the figure (screen, detail, drill, export,
   KPI Dictionary text, MCP tool text)? Where a path was missed, file:line.
5. WHAT A PARTNER SEES. Anything that would mislead a partner opening Financials for the first time at the FIXED sha:
   a number that disagrees with another screen, a label or tooltip that says what the code does not do, a figure with no
   period or unit, an "unavailable" or "unknown" with no reason. Group by screen as the 20 Dec audit did.

## Output
One file: Operations docs/codex/CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-RESPONSE.md, five sections matching the tasks, every
claim with file:line at the FIXED sha, counts as X of Y, severities BLOCKER / MAJOR / MINOR, and a last section "Not checked"
listing what you could not read or decide from code alone (live-data questions with the query that would settle them).

## The three parts (run one Codex session per part; each reads THIS brief whole, then only its part's area)
The review is split by area because one session cannot read 177 changed files well (Ian 18 Nov, #134013). Each part does
tasks 1, 2, 4 and 5 for its own findings and files; part 1 also does task 3 (the class checks). Each part writes its own
response file; nothing else.
- Part 1, CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-1.md: Executive Summary and the P&L (Billed + GL, the shared presenter
  PnlPresenterParts.cs, the drills), Cash, Revenue, WIP, Backlog, FirmHealth, Utilization services, MCP tools BilledPnL;
  findings D55-D70, D75-D84; and task 3. Response: CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-RESPONSE-1.md.
- Part 2, CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-2.md: the Financials Overview, Clients, Revenue Forecast, project detail,
  Collections (app + Kor.Operations.Mcp/Collections, ArAgingRule), KPI Dictionary and config, the access list in
  Kor.Operations.App/App.config (SecurityGroup.Financials.Members = Ian, Jim DesRoches, John Markulin, Ian 21 Dec #157867);
  findings D01-D17, D46-D54, D85-D96, D101, D102, D106. Response: ...-RESPONSE-2.md.
- Part 3, CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-3.md: Analytics & Insights, the grades (Performance Summary, review
  sheet), PM / DM scoring, Staff Utilization, Partner Financials, the test gates; MCP tools Pm/DmPerformance and the /ask
  prompt text; findings D18-D45, D71-D74, D97-D100, D103-D105. Response: ...-RESPONSE-3.md.
