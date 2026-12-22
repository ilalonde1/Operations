# Financials adversarial round 1, 21 Dec 2026 (row 10464, #158115)

Code tested: 2b78a111. Reviewers: A = hostile accountant (done), P = sceptical partner (done), B = breaker (done). Checked = by the lead in the raw Deltek copy.
Raw evidence is in the lead's scratchpad\evidence. One fix batch follows; then round 2 with fresh reviewers.

| # | From | Severity | Fault | Right | Fix |
|---|---|---|---|---|---|
| 1 | A, checked | WRONG | All-orgs GL net income and the Net Income tile count US profit twice: account 4500 is the dividend from KOR's own US company (US side in 2450) | Tile 1,220,725 to 845,532; GL All orgs Dec 25-Nov 26 801,547 to 414,955 | Leave 4500 out of All-orgs figures, shown as its own named line; CAD view keeps it |
| 2 | A and P, checked | WRONG | Sub Cost: apDetail.Amount is already CAD and US jobs are multiplied by 1.36 again; rebilled consultants count twice; client refunds (2005.01, 14 rows, 62,253) count as cost; labelled "subconsultant" but mostly legal and travel | Active 700,755 to 638,164 by the ledger; 30996-01 41,434 to 1,966 | Supplier cost from the ledgers' expense accounts in the job's currency; label "Supplier costs" |
| 3 | A | WRONG | Executive Revenue (Earned) and Unbilled gap: Deltek Revenue = Billed on 46,017 of 46,025 rows | No earned figure exists | Take both off the Executive Summary and trends; correct /ask and dictionary texts |
| 4 | A and P | WRONG | Partner YoY: December has 5 invoice lines, so all of 2025 is compared | Firm -1,085,037 to -688,116; Jim -53,641, Markulin -266,257, Conor -24,438; Rory Up; streaks blank | Compare through the last COMPLETE month, and say which |
| 5 | A | MISLEADS | Net Income tile's 12 months include the unfinished month | | 12 complete months, stated |
| 6 | A | MISLEADS | Liquidity caption "typically settle within 30-60 days": 71% of AR is over 60 days | | State the real share; name the doubtful-accounts allowance 1,284,466 |
| 7 | P | WRONG | Overview grid and project detail show USD jobs with a plain dollar sign (28 active jobs); grid adds to 31.64M, header 32.94M | | CAD everywhere, as Workload Meeting and Analytics |
| 8 | P | WRONG | Fee band read before overage: 60058-24 billed 181,297 but is in "0-25K"; 18 of 792 window jobs | | Band on Total Fee; report every grade that moves |
| 9 | P | WRONG | Analytics timeline "Fee Billed" shows earned, not invoices (54 active jobs) | 31113-02 14,675 to 10,000 | Use the invoices |
| 10 | P | MISLEADS | PM Estimation counts unspent hours on running jobs as error; the "estimate" is a fee formula | Omar 64 to about 71 on closed jobs only | IAN TO RULE |
| 11 | P | MISLEADS | PM dollars per hour credits fees never billed | Markulin 337 to 188 | IAN TO RULE (staff grades already use billed) |
| 12 | P | MISLEADS | "Margin" has opposite signs on Overview and Analytics for 71 of 368 jobs | | One definition (labour, suppliers, overhead) or a different name in Analytics |
| 13 | P | MISLEADS | Grade summary says "jobs earn about the typical rate": that is the person's estimated effect; 5 of 9 are more than 10% off | | Say what the figure is |
| 14 | P | MISLEADS | Partner Financials includes internal STAFF and PRTNR recharges (Daler Singh); credits every year to today's principal without saying so | | Client jobs only; state the attribution |
| 15 | P | MINOR | Billable % 82% and 68% on two screens; "running low (-693 left)" when 37% over; "Billed 0% past the fixed fee" | | Wording |
| 16 | A | MINOR | Net Service Revenue includes about 45,700 of reimbursables; 1.36 against about 1.43 in late 2026 timesheets | | State it |

| 17 | B | WRONG | Billed P&L margin on negative revenue: Dec 2026 CAD shows 7,321.4% on a loss; % Rev column and export too (PnlPresenterParts.cs:166) | blank | No margin or % of revenue when revenue is zero or less |
| 18 | B | WRONG | PM Capacity "Active Projects 60, Fee Remaining 3,185,236" is the hot list only; the window does not say so | 781 and 13,820,083 | State the scope in the window and exports |
| 19 | B | WRONG | Workload Meeting, Drafters grouping: a failed read lists every job under "(No drafting hours in 4 weeks)" (WorkloadMeetingWindow.xaml.cs:241) | | Say it could not be read |
| 20 | B | WRONG | Workload Meeting email: a failed deadlines read drafts "no deadline in Deltek" and asks PMs to enter one (:354) | | Do not draft it; say why |
| 21 | B | WRONG | PM Tools and Meeting: after a failed switch to All Active the button says All Active over hot-list rows; Export loses its warning (PmToolsViewModel.cs:574) | | Put the button back, as Financials does |
| 22 | B | MISLEADS | Workload Meeting, Watchlist: at least 30 of 75 prioritised jobs show a number as the name and no PM; Deltek has both | | Read name and PM for every prioritised job |
| 23 | B | MISLEADS | Executive: 5-9 s after a scope switch it says All Active over hot-list figures (FinancialsViewModel.cs:776) | | Clear or label figures until the new scope is in |
| 24 | B | MISLEADS | PM and DM Summary: jobs with no manager are dropped without a note (DM 432 of 2,239 jobs) | | A line for jobs with no manager, not graded |
| 25 | B | MISLEADS | Project detail: a failed fee read is only logged; the breakdown looks as if there were no extras (ProjectFinancialDetailWindow.xaml.cs:253) | | Say it could not be read |
| 26 | B | MISLEADS | Workload Meeting: a past meeting that fails to load shows its date over the previous meeting's notes | | Clear them |
| 27 | B | MINOR | Analytics shows $0 and 0% after a failed load; Partner totals $0 before the first load; "Team-Days Remaining" and Partner INFO cut off; PM Tools exports state no currency or scope | | Dash, widths, headings |

Breaker's grid: 37 of 84 cells tried, 29 not reached, 18 not applicable. Round 2 owes: failed reads on Overview, Clients and Forecast; empty results; a scope change during a load on Overview, Billed and GL P&L, Clients, Forecast, Partner, PM Capacity, Staff and Analytics; filters on Clients, Forecast, PM Capacity and Staff; staff hours detail and the P&L drill windows.

Held up: Total Fee on 781 of 781 active jobs; billed to date; GL P&L by account; partner billings 324 of 324 months; client receivables 154 of 154; receivables 12,163 of 12,229 invoices since 2019 (66, net 86,499, open in the ledger only: for Daler).
Not reached: 11 of the 14 proof items; moved-job dates (Deltek does not keep them).
